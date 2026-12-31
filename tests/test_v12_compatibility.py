"""Offline v1.2 Butch Jobs + v1.1 dual-compatibility tests: RTTI Component TypeIDs, dual struct offsets, `-loaddlls` / `modinfo.gon` / `-savefilename` launch guards, and dual-build verifier catalogs."""

from __future__ import annotations

import glob
import os
import pathlib
import re
import tempfile
import unittest

from tests.validators import (
    REPO_ROOT,
    strip_c_csharp_comments_and_strings,
    validate_modinfo_gon,
    validate_pure_crlf,
)

import ghidra_relocate  # loaded via TOOLS_DIR in tests.validators
import run_live_tests  # loaded via TOOLS_DIR in tests.validators
import verify_binary  # loaded via TOOLS_DIR in tests.validators

V11_SHA256 = "4127CD6A792AE528BCA6F65A8873DD61789591937D87656C2B586A5E30EB77EA"
V12_SHA256 = "75FD129BD50CB7FC056530032F8846166795BAED48B3A0A745FC3E1DDB230428"

EXPECTED_RTTI_PROPERTIES: tuple[tuple[str, str, int], ...] = (
    ("TypeIdHouse", ".?AVHouse@glaiel@@", 1094),
    ("TypeIdMainMenu", ".?AVMainMenu@glaiel@@", 1243),
    ("TypeIdMewDirector", ".?AVMewDirector@glaiel@@", 1292),
    ("TypeIdTacticsObject", ".?AVTacticsObject@glaiel@@", 1990),
    ("TypeIdTurnControl", ".?AVTurnControl@glaiel@@", 2133),
    ("TypeIdPassive", ".?AVPassive@glaiel@@", 1414),
    ("TypeIdStatus", ".?AVStatus@glaiel@@", 1838),
    ("TypeIdLevel", ".?AVLevel@glaiel@@", 1214),
    ("TypeIdPauseMenu", ".?AVPauseMenu@glaiel@@", 1460),
)

# Shifted v1.1 Component TypeIDs that must never be passed as raw literals to runtime
# component-lookup helpers or `typeId ==` / `* 0x10` expressions outside resolver/offset definitions.
SHIFTED_V11_TYPEIDS = (1094, 1214, 1243, 1292, 1414, 1460, 1491, 1838, 1990, 2133)

_HARDCODED_TYPEID_EXPR_RE = re.compile(
    r"(?:"
    r"\b(?:FindComponentByTypeId|GetComponentByTypeId|GetSceneComponentList|FindSceneComponent|TryGetComponent)\s*\([^;]*?\b("
    + "|".join(str(t) for t in SHIFTED_V11_TYPEIDS)
    + r")\b"
    r"|\b(?:typeId|tid|compTypeId)\s*[=!]==?\s*("
    + "|".join(str(t) for t in SHIFTED_V11_TYPEIDS)
    + r")\b"
    r"|\b("
    + "|".join(str(t) for t in SHIFTED_V11_TYPEIDS)
    + r")\s*\*\s*(?:0x10|16)\b"
    r")"
)


def _read_text(rel_path: str) -> str:
    full = os.path.join(REPO_ROOT, *rel_path.split("/"))
    with open(full, "r", encoding="utf-8") as f:
        return f.read()


def _parse_int_constants(cs_source: str) -> dict[str, int]:
    stripped = strip_c_csharp_comments_and_strings(cs_source)
    out: dict[str, int] = {}
    for name, raw_val in re.findall(
        r"\b(?:public|private|internal)\s+const\s+int\s+([A-Z0-9_]+)\s*=\s*(0x[0-9A-Fa-f]+|\d+)\s*;",
        stripped,
    ):
        out[name] = int(raw_val, 0)
    return out


def scan_hardcoded_shifted_typeids(source: str, filename: str = "<mem>") -> list[str]:
    """Detect hardcoded shifted v1.1 Component TypeIDs in runtime component lookup expressions."""
    stripped = strip_c_csharp_comments_and_strings(source)
    hits: list[str] = []
    for m in _HARDCODED_TYPEID_EXPR_RE.finditer(stripped):
        tid = next(g for g in m.groups() if g is not None)
        line_no = stripped.count("\n", 0, m.start()) + 1
        snippet = " ".join(m.group(0).split())[:96]
        hits.append(f"{filename}:{line_no} [v1.1 TypeID {tid}] {snippet}")
    return hits


class TestV12DualCompatibility(unittest.TestCase):
    def test_rtti_component_typeid_api_and_zero_hardcoded_shifted_lookups(self) -> None:
        scanner_cs = _read_text("src/Scanner.cs")
        resolver_cs = _read_text("src/GameResolver.cs")
        offsets_cs = _read_text("src/GameOffsets.cs")

        # 1. Scanner implements MSVC x64 RTTI TypeDescriptor -> CompleteObjectLocator -> vtable[1]
        self.assertIn("TryResolveComponentTypeId", scanner_cs)
        self.assertIn(".data", scanner_cs)
        self.assertIn(".rdata", scanner_cs)

        # 2. GameResolver exposes full RTTI contract + IsV12OrNewer + SceneCreateMainMenuTakesEntity
        self.assertIn("public static int ResolveComponentTypeId(string rttiMangledName, int fallback)", resolver_cs)
        self.assertIn("public static bool IsV12OrNewer { get; private set; }", resolver_cs)
        self.assertIn("public static bool SceneCreateMainMenuTakesEntity { get; private set; }", resolver_cs)
        for prop_name, mangled, fb in EXPECTED_RTTI_PROPERTIES:
            self.assertIn(f"public static int {prop_name} {{ get; private set; }} = {fb};", resolver_cs)
            self.assertIn(mangled, resolver_cs)

        # 3. GameOffsets resolves dynamic Character & PlayerBrain TypeIDs via GameResolver.ResolveComponentTypeId
        self.assertIn(".?AVCharacter@glaiel@@", offsets_cs)
        self.assertIn(".?AVPlayerBrain@glaiel@@", offsets_cs)
        self.assertIn("SceneCharListOffset => TypeIdCharacter * 0x10", offsets_cs)

        # 4. Zero hardcoded shifted v1.1 TypeID lookups across all engine src/*.cs files
        src_cs_files = sorted(glob.glob(os.path.join(REPO_ROOT, "src", "*.cs")))
        self.assertGreaterEqual(len(src_cs_files), 28)
        violations: list[str] = []
        dynamic_consumers = 0
        for fpath in src_cs_files:
            fname = os.path.basename(fpath)
            code = open(fpath, "r", encoding="utf-8").read()
            stripped = strip_c_csharp_comments_and_strings(code)
            if "GameResolver.TypeId" in stripped or "GameOffsets.TypeId" in stripped or "GameOffsets.SceneCharListOffset" in stripped:
                dynamic_consumers += 1
            if fname in ("GameResolver.cs", "GameOffsets.cs"):
                continue
            violations.extend(scan_hardcoded_shifted_typeids(code, filename=f"src/{fname}"))

        self.assertGreaterEqual(dynamic_consumers, 5, "Expected >= 5 engine modules consuming dynamic RTTI TypeIDs")
        self.assertEqual(violations, [], "Hardcoded shifted v1.1 TypeID lookup(s) detected:\n  " + "\n  ".join(violations))

        # 5. Negative self-test: confirm scanner catches hardcoded shifted lookups & ignores comments
        clean_sample = "// Old v1.1 TurnControl TypeID was 2133\nint off = GameResolver.TypeIdTurnControl * 0x10;\n"
        self.assertEqual(scan_hardcoded_shifted_typeids(clean_sample, "Clean.cs"), [])
        bad_sample = (
            "nint tc = FindComponentByTypeId(scene, 2133);\n"
            "if (typeId == 1094) return 0;\n"
            "int off = 1990 * 0x10;\n"
        )
        self.assertEqual(len(scan_hardcoded_shifted_typeids(bad_sample, "Bad.cs")), 3)

    def test_dual_v11_and_v12_struct_offsets_in_game_offsets_and_consumers(self) -> None:
        offsets_cs = _read_text("src/GameOffsets.cs")
        consts = _parse_int_constants(offsets_cs)

        expected_dual_consts = {
            # Inventory (+0x40 shift from butchstorage insertion at 0xF8)
            "INV_BUCKET_BACKPACK": 0x038,
            "INV_BUCKET_STORAGE": 0x078,
            "INV_BUCKET_TRASH": 0x0B8,
            "INV_BUCKET_BUTCHSTORAGE_V12": 0x0F8,
            "INV_BUCKET_EQUIPPED_V11": 0x0F8,
            "INV_BUCKET_EQUIPPED_V12": 0x138,
            "INV_ADV_COINS_V11": 0x148,
            "INV_ADV_COINS_V12": 0x188,
            "INV_ADV_FOOD_V11": 0x14C,
            "INV_ADV_FOOD_V12": 0x18C,
            "INV_ADV_BOXES_V11": 0x150,
            "INV_ADV_BOXES_V12": 0x190,
            "INV_MIN_SIZE_V11": 0x158,
            "INV_MIN_SIZE_V12": 0x198,
            # Level (+0x10 shift)
            "LEVEL_WON_V11": 0x1A8,
            "LEVEL_WON_V12": 0x1B8,
            "LEVEL_LOST_V11": 0x1AA,
            "LEVEL_LOST_V12": 0x1BA,
            "LEVEL_FILENAME_V11": 0x1B0,
            "LEVEL_FILENAME_V12": 0x1C0,
            # MapNode (+0x20 shift)
            "MAPNODE_INDEX_V11": 0x110,
            "MAPNODE_INDEX_V12": 0x130,
            "MAPNODE_TYPE_V11": 0x138,
            "MAPNODE_TYPE_V12": 0x158,
            # SpawnDatabase (v1.2 appended butch_quest tables)
            "SPAWNDB_BUTCH_QUEST_CONFIG_V12": 0x1378,
            "SPAWNDB_BUTCH_QUEST_REWARDS_V12": 0x1428,
            "SPAWNDB_MIN_READ_V11": 0x1380,
            "SPAWNDB_MIN_READ_V12": 0x14E0,
        }
        for name, expected in expected_dual_consts.items():
            self.assertIn(name, consts, f"src/GameOffsets.cs missing constant {name}")
            self.assertEqual(consts[name], expected, f"src/GameOffsets.cs {name}=0x{consts[name]:X}, expected 0x{expected:X}")

        # Verify every runtime accessor branches on GameResolver.IsV12OrNewer
        for prop in (
            "InvBucketButchStorage",
            "InvBucketEquipped",
            "InvAdvCoins",
            "InvAdvFood",
            "InvAdvBoxes",
            "InvMinSize",
            "LevelWon",
            "LevelLost",
            "LevelFilename",
            "MapNodeIndex",
            "MapNodeType",
            "SpawnDbMinReadSize",
        ):
            self.assertRegex(
                offsets_cs,
                rf"public static int {prop}\s*=>\s*GameResolver\.IsV12OrNewer\s*\?",
                f"GameOffsets.{prop} must gate on GameResolver.IsV12OrNewer",
            )

        # Verify consumers wire into GameOffsets / GameResolver.TypeId*
        sdk_cs = _read_text("src/ModSdkExtensions.cs")
        self.assertIn("GameOffsets.InvAdvCoins", sdk_cs)
        self.assertIn("GameOffsets.InvBucketEquipped", sdk_cs)
        self.assertIn("GameResolver.TypeIdTacticsObject", sdk_cs)
        # Regression guard: HouseInventoryInit is Scene::CreateComponent<HouseInventory>(Scene*, Entity*) -> HouseInventory*
        # and FurnitureGridInit is FurnitureGrid::init(int width, int height) -> void on both v1.1 and v1.2.
        self.assertIn("delegate* unmanaged[Cdecl]<nint, nint, nint>)&HouseInventoryInitDetour", sdk_cs)
        self.assertIn("private static nint HouseInventoryInitDetour(nint scene, nint entity)", sdk_cs)
        self.assertIn("delegate* unmanaged[Cdecl]<nint, int, int, void>)&FurnitureGridInitDetour", sdk_cs)
        self.assertIn("private static void FurnitureGridInitDetour(nint thisGrid, int width, int height)", sdk_cs)
        self.assertIn("GameOffsets.SceneCharListOffset", _read_text("src/CombatHooks.cs"))
        self.assertIn("GameResolver.TypeIdTurnControl", _read_text("src/CombatHooks.cs"))
        self.assertIn("GameOffsets.LevelWon", _read_text("src/Phase5Hooks.cs"))
        self.assertIn("GameOffsets.LevelLost", _read_text("src/Phase5Hooks.cs"))
        self.assertIn("GameOffsets.LevelFilename", _read_text("src/Phase5Hooks.cs"))
        self.assertIn("GameOffsets.MapNodeIndex", _read_text("src/Phase5Hooks.cs"))
        self.assertIn("GameOffsets.MapNodeType", _read_text("src/Phase5Hooks.cs"))
        self.assertIn("GameOffsets.SpawnDbMinReadSize", _read_text("src/GonInjector.cs"))
        self.assertIn("GameOffsets.TypeIdPlayerBrain", _read_text("src/CatSpawner.cs"))
        core_cs = _read_text("src/CoreThread.cs")
        self.assertIn("GameResolver.TypeIdHouse", core_cs)
        self.assertIn("public static void SetActiveMewDirector(nint md)", core_cs)
        self.assertIn("public static nint RefreshMewDirector(nint anyComponent)", core_cs)

        menu_cs = _read_text("src/InGameMenu.cs")
        self.assertIn("GameResolver.TypeIdMainMenu", menu_cs)
        self.assertIn("GameResolver.TypeIdHouse", menu_cs)
        self.assertIn("delegate* unmanaged[Cdecl]<nint, nint, void>)&MewDirectorInitDetour", menu_cs)
        self.assertIn("CoreThread.SetActiveMewDirector(thisDir)", menu_cs)
        self.assertIn("CoreThread.RefreshMewDirector(thisHouse)", menu_cs)
        self.assertIn('string.Equals(sceneName, "House"', menu_cs)

        mod_cs = _read_text("src/ModTheMewMod.cs")
        self.assertIn("if (directorPtr != 0 && directorPtr != _capturedDirector)", mod_cs)

        live_cs = _read_text("src/LiveGameState.cs")
        m_abs = re.search(r"public static int GetAbsoluteDay\(\)\s*\{([^}]*)\}", live_cs)
        self.assertIsNotNone(m_abs, "LiveGameState.GetAbsoluteDay not found")
        self.assertIn("CurrentDay", m_abs.group(1))
        self.assertNotIn("PROG_ABSOLUTE_DAY", m_abs.group(1))

    def test_dual_build_tools_recognize_v11_and_v12_and_rtti_classes(self) -> None:
        self.assertIn(V11_SHA256, verify_binary.KNOWN_BUILDS)
        self.assertIn(V12_SHA256, verify_binary.KNOWN_BUILDS)
        self.assertEqual(len(verify_binary.RTTI_COMPONENT_CLASSES), 9)
        self.assertEqual(ghidra_relocate.V11_BUILD_SHA256, V11_SHA256)
        self.assertEqual(ghidra_relocate.V12_BUILD_SHA256, V12_SHA256)
        self.assertIn(V11_SHA256, ghidra_relocate.KNOWN_BUILDS)
        self.assertIn(V12_SHA256, ghidra_relocate.KNOWN_BUILDS)

    def test_v12_modinfo_gon_loaddlls_and_savefilename_launch_guards(self) -> None:
        # 1. Live mod/modinfo.gon has no forbidden #include directive and declares [1.0 1.1 1.2]
        gon_txt = _read_text("mod/modinfo.gon")
        parsed = validate_modinfo_gon(gon_txt)
        self.assertEqual(parsed["requires_version"], ["1.0", "1.1", "1.2"])
        non_comment = "\n".join(
            re.sub(r"//.*$", "", ln) for ln in gon_txt.splitlines()
        )
        self.assertNotIn("#include", non_comment, "v1.2 modinfo.gon forbids #include directives")
        self.assertIn("-loaddlls", gon_txt)

        # 2. Launch-command builder places -savefilename BEFORE -loaddlls <count> <dll> and blocks -dev_mode
        fake_exe = pathlib.Path(r"C:\Games\Mewgenics\Mewgenics.exe")
        cmd = run_live_tests.build_launch_cmd(
            fake_exe,
            save_prefix="v12test",
            loaddlls_args=["-loaddlls", "1", "mods/ModTheMewBoot.dll"],
        )
        self.assertEqual(
            cmd,
            [str(fake_exe), "-savefilename", "v12test", "-loaddlls", "1", "mods/ModTheMewBoot.dll"],
        )
        self.assertLess(cmd.index("-savefilename"), cmd.index("-loaddlls"))

        with self.assertRaises(AssertionError):
            run_live_tests.build_launch_cmd(fake_exe, extra_args=["-dev_mode"])

        # 3. Auto-enforcement of -savefilename v12test on v1.2+ binaries (and none on v1.1)
        with tempfile.TemporaryDirectory() as tmp:
            root = pathlib.Path(tmp)
            v11_exe = root / "v11.exe"
            v12_exe = root / "v12.exe"
            v11_exe.write_bytes(b"MZ" + b"\x00" * 64)
            v12_exe.write_bytes(b"MZ" + b"-savefilename\x00-loaddlls\x00")

            self.assertFalse(run_live_tests.is_v12_or_newer_binary(v11_exe))
            self.assertTrue(run_live_tests.is_v12_or_newer_binary(v12_exe))
            self.assertEqual(run_live_tests.resolve_save_prefix(v11_exe, None), (None, False))
            self.assertEqual(run_live_tests.resolve_save_prefix(v12_exe, None), ("v12test", True))
            self.assertEqual(run_live_tests.resolve_save_prefix(v12_exe, "custom"), ("custom", False))

            # 4. prepare_loaddlls_args stages parent modinfo.gon for flat mods/ModTheMewBoot.dll
            #    and respects existing grandparent modinfo.gon for nested mods/ModTheMew/mods/ModTheMewBoot.dll
            flat_boot = root / "mods" / "ModTheMewBoot.dll"
            flat_boot.parent.mkdir(parents=True, exist_ok=True)
            flat_boot.write_bytes(b"MZ")
            args_flat, staged_flat = run_live_tests.prepare_loaddlls_args(root, [])
            self.assertEqual(args_flat, ["-loaddlls", "1", "mods/ModTheMewBoot.dll"])
            self.assertEqual(staged_flat, [root / "mods" / "modinfo.gon"])
            self.assertTrue((root / "mods" / "modinfo.gon").is_file())
            run_live_tests.cleanup_staged_manifests(staged_flat)
            self.assertFalse((root / "mods" / "modinfo.gon").exists())

            nested_boot = root / "mods" / "ModTheMew" / "mods" / "ModTheMewBoot.dll"
            nested_boot.parent.mkdir(parents=True, exist_ok=True)
            nested_boot.write_bytes(b"MZ")
            (root / "mods" / "ModTheMew" / "modinfo.gon").write_text(gon_txt, encoding="utf-8")
            args_nested, staged_nested = run_live_tests.prepare_loaddlls_args(
                root, ["mods/ModTheMew/mods/ModTheMewBoot.dll"]
            )
            self.assertEqual(args_nested, ["-loaddlls", "1", "mods/ModTheMew/mods/ModTheMewBoot.dll"])
            self.assertEqual(staged_nested, [])

    def test_promoted_mp_aobs_and_aliases_verified_on_v11_and_v12(self) -> None:
        resolver_cs = _read_text("src/GameResolver.cs")
        hooker_cs = _read_text("src/Hooker.cs")
        promoted = (
            ("BrainDrawAbilityAOE", "Brain::DrawAbilityAOE"),
            ("DirectorUpdate", "Director::Update"),
            ("SceneUnlockedUpdate", "Scene::unlocked_update"),
            ("TurnOrderPortraitUpdate", "TurnOrderPortrait::update"),
        )
        for key, alias in promoted:
            self.assertIn(f'"{key}"', resolver_cs)
            self.assertIn(f'"{alias}"', resolver_cs)
            self.assertIn(f"public static nint {key} => GetAddr(\"{key}\");", resolver_cs)

        # Shrink-wrapped prologue `48 85 D2 0F 84` (`test rdx, rdx; je rel32` on Brain::DrawAbilityAOE)
        shrink_wrapped = bytes([0x48, 0x85, 0xD2, 0x0F, 0x84, 0x10, 0x00, 0x00, 0x00])
        self.assertTrue(verify_binary.looks_like_fn_start(shrink_wrapped, 0))
        self.assertTrue(ghidra_relocate.BinaryAnalyzer.looks_like_fn_start(shrink_wrapped, 0))
        self.assertIn("b0 == 0x48 && b1 == 0x85", hooker_cs)

        # Verify promoted signatures uniquely resolve with valid prologues on local v1.1 & v1.2 exes
        _anchors, signatures = verify_binary.parse_resolver_catalog(
            os.path.join(REPO_ROOT, "src", "GameResolver.cs")
        )
        sig_map = dict(signatures)
        for key, _ in promoted:
            self.assertIn(key, sig_map, f"Missing {key} in GameResolver SignatureCatalog")

        exe_candidates = [
            r"C:\Program Files (x86)\Steam\steamapps\common\Mewgenics-v1.1\Mewgenics.exe",
            r"C:\Program Files (x86)\Steam\steamapps\common\Mewgenics\Mewgenics.exe",
        ]
        for exe_path in exe_candidates:
            if not os.path.isfile(exe_path):
                continue
            raw = open(exe_path, "rb").read()
            pe = verify_binary.parse_pe(raw)
            t_va, _t_vs, t_rp, t_rs = pe["sections"][".text"]
            text = raw[t_rp : t_rp + t_rs]
            for key, _ in promoted:
                matched_rvas: list[int] = []
                for sig in sig_map[key]:
                    hits = verify_binary.scan_signature(text, t_va, sig)
                    if len(hits) == 1:
                        matched_rvas.append(hits[0])
                        break
                self.assertEqual(
                    len(matched_rvas),
                    1,
                    f"Promoted AOB '{key}' failed unique resolution on {exe_path}",
                )
                self.assertTrue(
                    verify_binary.looks_like_fn_start(text, matched_rvas[0] - t_va),
                    f"Promoted AOB '{key}' failed prologue check at 0x{matched_rvas[0]:X} on {exe_path}",
                )

    def test_zero_singular_loaddll_typos_across_public_docs_manifests_headers_and_tools(self) -> None:
        singular_re = re.compile(r"(?<![A-Za-z0-9_])-" + "loaddll" + r"\b")
        # Negative & positive self-tests
        self.assertIsNotNone(singular_re.search("-" + 'loaddll "mods/ModTheMewBoot.dll"'))
        self.assertIsNone(singular_re.search('-loaddlls 1 "mods/ModTheMewBoot.dll"'))
        self.assertIsNone(singular_re.search('loaddll "mods/ModTheMewBoot.dll"'))

        scan_rel_paths = [
            "README.md",
            "mod/modinfo.gon",
            "mod/description.json",
            "include/modthemew_api.h",
            "samples/native_plugin_c/README.md",
            "samples/native_plugin_csharp/README.md",
            "src/deploy.bat",
            "tools/package_release.py",
            "tools/verify_v12_readiness.py",
            "docs/index.md",
            "docs/modding_api.md",
            "docs/custom_classes_guide.md",
            "docs/community_mod_compat.md",
        ]
        for pat in (
            os.path.join("docs", "getting_started", "*.md"),
            os.path.join("docs", "guides", "*.md"),
            os.path.join("docs", "api", "*.md"),
        ):
            matches = sorted(glob.glob(os.path.join(REPO_ROOT, pat)))
            self.assertGreater(len(matches), 0, f"Glob matched 0 files: {pat}")
            scan_rel_paths.extend(os.path.relpath(p, REPO_ROOT).replace("\\", "/") for p in matches)

        violations: list[str] = []
        for rel in scan_rel_paths:
            txt = _read_text(rel)
            for lineno, line in enumerate(txt.splitlines(), 1):
                if singular_re.search(line):
                    violations.append(f"{rel}:{lineno}: {line.strip()[:120]}")
        self.assertEqual(
            violations,
            [],
            "Singular -loaddll typo(s) detected (use -loaddlls):\n  " + "\n  ".join(violations),
        )

    def test_v12_files_preserve_pure_crlf(self) -> None:
        for rel in (
            "src/GameOffsets.cs",
            "src/GameResolver.cs",
            "src/Scanner.cs",
            "src/deploy.bat",
            "mod/modinfo.gon",
            "tests/test_v12_compatibility.py",
        ):
            full = os.path.join(REPO_ROOT, *rel.split("/"))
            with open(full, "rb") as fb:
                validate_pure_crlf(fb.read(), label=rel)


if __name__ == "__main__":
    unittest.main()
