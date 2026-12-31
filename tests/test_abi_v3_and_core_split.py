"""Tests for Phase C lean-core contract: ABI v3 (MTM_API_VERSION = 3, 79 boot exports incl. OpenGL ImGui overlay & Native SWF UI), deleted MP files/assets, zero MP class references in src/*.cs, and core engine invariants."""

from __future__ import annotations

import glob
import json
import os
import re
import time
import unittest

import pefile

from tests.validators import REPO_ROOT, strip_c_csharp_comments_and_strings

NEW_ABI_V3_EXPORTS = (
    "MTM_EnqueueMainThread",
    "MTM_RegisterTick",
    "MTM_UnregisterTick",
    "MTM_SubscribeEvent",
    "MTM_UnsubscribeEvent",
    "MTM_GetCoreContext",
    "MTM_RegisterMenuAction",
    "MTM_UnregisterMenuAction",
    "MTM_RegisterDevRpcHandler",
    "MTM_UnregisterDevRpcHandler",
    "MTM_CallCoreService",
)

NEW_OVERLAY_EXPORTS = (
    "MTM_OverlayIsAvailable",
    "MTM_OverlayUpsertPanel",
    "MTM_OverlaySetPanelVisible",
    "MTM_OverlayIsPanelVisible",
    "MTM_OverlayRemovePanel",
    "MTM_OverlaySetActionCallback",
    "MTM_OverlayShowToast",
)

ALLOWED_BOOT_SYSTEM_IMPORTS = frozenset({
    "kernel32.dll",
    "user32.dll",
    "opengl32.dll",
    "shell32.dll",
    "imm32.dll",
    "gdi32.dll",
    "advapi32.dll",
})

EXPECTED_73_BOOT_EXPORTS = (
    "MH_CreateHook",
    "MH_DisableHook",
    "MH_EnableHook",
    "MH_Initialize",
    "MH_RemoveHook",
    "MH_Uninitialize",
    "MTM_CallCoreService",
    "MTM_EnqueueMainThread",
    "MTM_EvalLua",
    "MTM_FireCustomEvent",
    "MTM_GetApiVersion",
    "MTM_GetCoreContext",
    "MTM_GetErrorCount",
    "MTM_GetHookCount",
    "MTM_GetHookInfo",
    "MTM_GetHostApi",
    "MTM_GetLastErrorText",
    "MTM_GetPluginCount",
    "MTM_GetSymbolRva",
    "MTM_GetTlsRngStream",
    "MTM_InstallErrorCapture",
    "MTM_InstallHookByName",
    "MTM_InstallHookRaw",
    "MTM_LobbyAddCat",
    "MTM_LobbyClearRoster",
    "MTM_LobbyIsVisible",
    "MTM_LobbySetActionCallback",
    "MTM_LobbySetBanner",
    "MTM_LobbySetLaunchCallback",
    "MTM_LobbySetRefreshCallback",
    "MTM_LobbySetRoomCode",
    "MTM_LobbySetStatus",
    "MTM_LobbySetVisible",
    "MTM_LobbyStart",
    "MTM_LobbyStop",
    "MTM_LobbyToggle",
    "MTM_Log",
    "MTM_NotifyCoreReady",
    "MTM_OverlayIsAvailable",
    "MTM_OverlayIsPanelVisible",
    "MTM_OverlayRemovePanel",
    "MTM_OverlaySetActionCallback",
    "MTM_OverlaySetPanelVisible",
    "MTM_OverlayShowToast",
    "MTM_OverlayUpsertPanel",
    "MTM_RegisterCoreBridge",
    "MTM_RegisterDevRpcHandler",
    "MTM_RegisterMenuAction",
    "MTM_RegisterNativeFn",
    "MTM_RegisterTick",
    "MTM_RemoveHookRaw",
    "MTM_RequestGameQuit",
    "MTM_RequestReloadMods",
    "MTM_ResolveTarget",
    "MTM_SetAutoDismissDialogs",
    "MTM_SubscribeEvent",
    "MTM_SwfIsAvailable",
    "MTM_SwfLoadSwf",
    "MTM_SwfLobbyCommand",
    "MTM_SwfRegisterBridge",
    "MTM_SwfSetTextCapture",
    "MTM_SwfShowConfirm",
    "MTM_UiAppendLog",
    "MTM_UiIsVisible",
    "MTM_UiScriptSetVisible",
    "MTM_UiScriptToggle",
    "MTM_UiSetErrorCount",
    "MTM_UiSetEvalCallback",
    "MTM_UiSetReloadCallback",
    "MTM_UiSetStatus",
    "MTM_UiSetVisible",
    "MTM_UiStart",
    "MTM_UiStop",
    "MTM_UiToggle",
    "MTM_UnregisterDevRpcHandler",
    "MTM_UnregisterMenuAction",
    "MTM_UnregisterTick",
    "MTM_UnsubscribeEvent",
    "MjInit",
)

EXPECTED_66_BOOT_EXPORTS = EXPECTED_73_BOOT_EXPORTS

DECOUPLED_FRAMEWORK_CS_FILES = (
    "LiveGameState.cs",
    "UiAutomation.cs",
    "ModRegistry.cs",
    "GonInjector.cs",
    "ModSdkExtensions.cs",
    "CombatHooks.cs",
    "Phase5Hooks.cs",
    "HudBridge.cs",
)

NEW_CORE_CS_FILES = (
    "CoreThread.cs",
    "CoreCombatUtil.cs",
    "CoreMenuRegistry.cs",
    "CoreServiceDispatcher.cs",
)

DELETED_MP_CLASSES = (
    "SyncEngine",
    "ActionCodec",
    "LobbyBridge",
    "VsArena",
    "MatchmakerClient",
    "VsTransport",
    "SteamP2pTransport",
    "BoardSync",
    "ArenaMapLoader",
)

FORBIDDEN_DECOUPLED_CLASSES = ("InGameMenu", "VsHooks") + DELETED_MP_CLASSES

_DELETED_MP_CLASS_PATTERN = re.compile(
    r"\b(" + "|".join(re.escape(cls) for cls in DELETED_MP_CLASSES) + r")\b"
)

_DECOUPLED_CLASS_PATTERN = re.compile(
    r"\b(" + "|".join(re.escape(cls) for cls in FORBIDDEN_DECOUPLED_CLASSES) + r")\b"
)

DELETED_MP_CS_FILES = (
    "MatchmakerClient.cs",
    "VsTransport.cs",
    "SteamP2pTransport.cs",
    "LobbyBridge.cs",
    "VsArena.cs",
    "BoardSync.cs",
    "ArenaMapLoader.cs",
    "ActionCodec.cs",
    "SyncEngine.cs",
)

DELETED_MP_LUA_MODS = (
    "coop_campaign",
    "hotseat_vs_rules",
    "prestige_gauntlet",
    "raid_events",
    "retired_roster",
    "tournament_arena",
    "vs_roster_api",
    "vs_turn_guard_demo",
)

RETAINED_FRAMEWORK_LUA_MODS = (
    "combat_logger",
    "custom_class_chronomancer",
    "difficulty_rework_demo",
)

DELETED_MP_TESTS = (
    "tests/test_mp_bridge.py",
    "tests/test_coop_campaign.py",
    "tests/test_v080_tournaments_and_raids.py",
    "tests/test_v090_prestige_gauntlet.py",
)

DELETED_MP_DOCS = (
    "docs/coop_guide.md",
    "docs/prestige_gauntlet_design.md",
    "docs/tournaments_and_raids.md",
    "docs/re_board_sync_targets.md",
    "docs/multiplayer_host_ecosystem.md",
    "docs/api/multiplayer.md",
)

CORE_SERVICE_OPS = (
    "core.ping",
    "core.status",
    "core.resolver",
    "catdb.listRetired",
    "catdb.getBlob",
    "catspawner.findAbility",
    "catspawner.findActiveWorld",
    "catspawner.spawnFromBlob",
    "classreg.getDigest",
    "combat.getBoardSnapshot",
    "combat.readAbilityName",
    "hud.showToast",
    "hud.appendLog",
    "cat.getVoice",
    "cat.setVoice",
)


def scan_mp_class_references(
    source: str,
    filename: str = "<mem>",
    *,
    pattern: re.Pattern[str] = _DELETED_MP_CLASS_PATTERN,
) -> list[str]:
    """Return violations for direct MP class identifiers in executable C# code (ignoring comments & plain strings)."""
    stripped = strip_c_csharp_comments_and_strings(source)
    violations: list[str] = []
    for m in pattern.finditer(stripped):
        line_no = stripped.count("\n", 0, m.start()) + 1
        line_start = stripped.rfind("\n", 0, m.start()) + 1
        line_end = stripped.find("\n", m.end())
        if line_end == -1:
            line_end = len(stripped)
        snippet = " ".join(stripped[line_start:line_end].split())[:100]
        violations.append(f"{filename}:{line_no} [{m.group(1)}] {snippet}")
    return violations


def _parse_def_exports(def_path: str) -> list[str]:
    exports: list[str] = []
    in_exports = False
    with open(def_path, "r", encoding="utf-8") as f:
        for raw in f:
            line = raw.split(";", 1)[0].strip()
            if not line:
                continue
            if line.upper().startswith("LIBRARY"):
                continue
            if line.upper() == "EXPORTS":
                in_exports = True
                continue
            if in_exports:
                exports.append(line.split()[0])
    return exports


def _read_pe_exports(dll_path: str) -> set[str]:
    last_err: Exception | None = None
    for _ in range(5):
        try:
            pe = pefile.PE(dll_path, fast_load=True)
            try:
                pe.parse_data_directories(
                    directories=[pefile.DIRECTORY_ENTRY["IMAGE_DIRECTORY_ENTRY_EXPORT"]]
                )
                if not hasattr(pe, "DIRECTORY_ENTRY_EXPORT"):
                    return set()
                return {
                    sym.name.decode("ascii")
                    for sym in pe.DIRECTORY_ENTRY_EXPORT.symbols
                    if sym.name
                }
            finally:
                pe.close()
        except PermissionError as ex:
            last_err = ex
            time.sleep(0.15)
    if last_err is not None:
        raise last_err
    return set()


def _read_pe_imports(dll_path: str) -> tuple[set[str], set[str]]:
    last_err: Exception | None = None
    for _ in range(5):
        try:
            pe = pefile.PE(dll_path, fast_load=True)
            try:
                pe.parse_data_directories(
                    directories=[
                        pefile.DIRECTORY_ENTRY["IMAGE_DIRECTORY_ENTRY_IMPORT"],
                        pefile.DIRECTORY_ENTRY["IMAGE_DIRECTORY_ENTRY_DELAY_IMPORT"],
                    ]
                )
                imports: set[str] = set()
                if hasattr(pe, "DIRECTORY_ENTRY_IMPORT"):
                    imports = {
                        entry.dll.decode("ascii", errors="replace").lower()
                        for entry in pe.DIRECTORY_ENTRY_IMPORT
                        if entry.dll
                    }
                delay_imports: set[str] = set()
                if hasattr(pe, "DIRECTORY_ENTRY_DELAY_IMPORT"):
                    delay_imports = {
                        entry.dll.decode("ascii", errors="replace").lower()
                        for entry in pe.DIRECTORY_ENTRY_DELAY_IMPORT
                        if entry.dll
                    }
                return imports, delay_imports
            finally:
                pe.close()
        except PermissionError as ex:
            last_err = ex
            time.sleep(0.15)
    if last_err is not None:
        raise last_err
    return set(), set()


class TestAbiV3AndCoreSplit(unittest.TestCase):
    def test_mtm_api_version_3_across_header_boot_and_core_bridge(self) -> None:
        api_h = os.path.join(REPO_ROOT, "include", "modthemew_api.h")
        boot_c = os.path.join(REPO_ROOT, "src", "boot", "modthemew_boot.c")
        core_bridge_cs = os.path.join(REPO_ROOT, "src", "CoreBridge.cs")

        for p in (api_h, boot_c, core_bridge_cs):
            self.assertTrue(os.path.isfile(p), f"Missing required ABI file: {p}")

        with open(api_h, "r", encoding="utf-8") as f:
            api_h_src = f.read()
        m_hdr = re.search(r"^\s*#define\s+MTM_API_VERSION\s+(\d+)\b", api_h_src, re.MULTILINE)
        self.assertIsNotNone(m_hdr, "MTM_API_VERSION macro missing from include/modthemew_api.h")
        self.assertEqual(int(m_hdr.group(1)), 3, "include/modthemew_api.h MTM_API_VERSION must be 3")

        with open(boot_c, "r", encoding="utf-8") as f:
            boot_c_src = f.read()
        self.assertIn('#include "modthemew_api.h"', boot_c_src)
        self.assertIn("MTM_API_VERSION", boot_c_src)
        self.assertRegex(boot_c_src, r"int\s+__cdecl\s+MTM_GetApiVersion\s*\(\s*void\s*\)")
        self.assertNotRegex(boot_c_src, r"#define\s+MTM_API_VERSION\s+2\b")

        with open(core_bridge_cs, "r", encoding="utf-8") as f:
            cb_src = f.read()
        m_cs = re.search(r"\bpublic\s+const\s+int\s+ApiVersion\s*=\s*(\d+)\s*;", cb_src)
        self.assertIsNotNone(m_cs, "CoreBridge.ApiVersion constant missing from src/CoreBridge.cs")
        self.assertEqual(int(m_cs.group(1)), 3, "CoreBridge.ApiVersion must be 3")
        self.assertIn("ExpectedCoreCallbacksSize = 144;", cb_src)
        self.assertIn("ExpectedCoreContextSize = 168;", cb_src)

        for sym in NEW_ABI_V3_EXPORTS:
            self.assertIn(sym, api_h_src, f"Missing {sym} declaration in include/modthemew_api.h")
            self.assertIn(sym, boot_c_src, f"Missing {sym} implementation in src/boot/modthemew_boot.c")
            self.assertIn(f'EntryPoint = "{sym}"', cb_src, f"Missing UnmanagedCallersOnly {sym} in src/CoreBridge.cs")

    def test_73_exports_in_def_and_built_boot_dll_pe_table(self) -> None:
        boot_def = os.path.join(REPO_ROOT, "src", "boot", "modthemew_boot.def")
        boot_dll = os.path.join(REPO_ROOT, "src", "boot", "ModTheMewBoot.dll")
        self.assertTrue(os.path.isfile(boot_def), f"Missing {boot_def}")
        self.assertTrue(os.path.isfile(boot_dll), f"Missing built {boot_dll}")

        def_exports = _parse_def_exports(boot_def)
        self.assertEqual(len(EXPECTED_73_BOOT_EXPORTS), 79)
        self.assertEqual(
            len(def_exports),
            79,
            f"Expected 79 exports in modthemew_boot.def, found {len(def_exports)}",
        )
        self.assertEqual(len(set(def_exports)), 79, "Duplicate exports found in modthemew_boot.def")
        self.assertEqual(
            set(def_exports),
            set(EXPECTED_73_BOOT_EXPORTS),
            f"modthemew_boot.def mismatch: missing={sorted(set(EXPECTED_73_BOOT_EXPORTS) - set(def_exports))}, "
            f"extra={sorted(set(def_exports) - set(EXPECTED_73_BOOT_EXPORTS))}",
        )

        pe_exports = _read_pe_exports(boot_dll)
        self.assertEqual(
            len(pe_exports),
            79,
            f"Expected 79 PE exports in ModTheMewBoot.dll, found {len(pe_exports)}",
        )
        self.assertEqual(
            pe_exports,
            set(EXPECTED_73_BOOT_EXPORTS),
            f"ModTheMewBoot.dll PE export mismatch: missing={sorted(set(EXPECTED_73_BOOT_EXPORTS) - pe_exports)}, "
            f"extra={sorted(pe_exports - set(EXPECTED_73_BOOT_EXPORTS))}",
        )

        imports, delay_imports = _read_pe_imports(boot_dll)
        all_imports = imports | delay_imports
        self.assertNotIn("version.dll", all_imports, "ModTheMewBoot.dll must NEVER import version.dll")
        self.assertIn("opengl32.dll", imports, "ModTheMewBoot.dll Path A overlay expects OPENGL32.dll import")
        unexpected = sorted(all_imports - ALLOWED_BOOT_SYSTEM_IMPORTS)
        self.assertEqual(unexpected, [], f"Unexpected PE import(s) in ModTheMewBoot.dll: {unexpected}")

    def test_zero_deleted_mp_class_references_across_all_src_cs_files(self) -> None:
        src_dir = os.path.join(REPO_ROOT, "src")
        self.assertTrue(os.path.isdir(src_dir), f"Missing {src_dir}")
        all_cs = sorted(glob.glob(os.path.join(src_dir, "*.cs")))
        self.assertGreaterEqual(len(all_cs), 25, f"Expected >= 25 lean core src/*.cs files, found {len(all_cs)}")

        known_core_hits = 0
        mp_violations: list[str] = []
        for fpath in all_cs:
            fname = os.path.basename(fpath)
            with open(fpath, "r", encoding="utf-8") as f:
                code = f.read()
            stripped = strip_c_csharp_comments_and_strings(code)
            if re.search(r"\b(?:ModTheMewCore|GameResolver|CoreThread|CoreCombatUtil|CoreMenuRegistry|CoreServiceDispatcher)\b", stripped):
                known_core_hits += 1
            mp_violations.extend(scan_mp_class_references(code, filename=f"src/{fname}", pattern=_DELETED_MP_CLASS_PATTERN))

        self.assertGreaterEqual(
            known_core_hits,
            15,
            "Sanity check failed: stripped C# source did not match known core symbols across src/*.cs",
        )
        self.assertEqual(
            mp_violations,
            [],
            "Deleted MP class references detected in ModTheMew/src/*.cs:\n  " + "\n  ".join(mp_violations),
        )

        # Also preserve decoupled framework -> InGameMenu/VsHooks isolation
        decoupled_violations: list[str] = []
        for fname in DECOUPLED_FRAMEWORK_CS_FILES + NEW_CORE_CS_FILES:
            fpath = os.path.join(src_dir, fname)
            self.assertTrue(os.path.isfile(fpath), f"Missing expected core/framework file: src/{fname}")
            with open(fpath, "r", encoding="utf-8") as f:
                code = f.read()
            decoupled_violations.extend(
                scan_mp_class_references(code, filename=f"src/{fname}", pattern=_DECOUPLED_CLASS_PATTERN)
            )
        self.assertEqual(
            decoupled_violations,
            [],
            "Direct framework->InGameMenu/VsHooks/MP coupling detected:\n  " + "\n  ".join(decoupled_violations),
        )

    def test_negative_coupling_guard_catches_synthetic_violations_and_ignores_comments(self) -> None:
        clean_code = '''
        // Previously called VsHooks.EnqueueMainThread and SyncEngine.TryGetTile; moved to CoreThread/CoreCombatUtil.
        /* Multi-line comment mentioning InGameMenu, LobbyBridge, VsArena, and MatchmakerClient */
        const string DocNote = "See ActionCodec and ArenaMapLoader in ModTheMew-MP";
        var x = CoreThread.ActiveScene;
        CoreCombatUtil.TryGetTile(ptr, out int tx, out int ty);
        '''
        self.assertEqual(scan_mp_class_references(clean_code, "Clean.cs", pattern=_DECOUPLED_CLASS_PATTERN), [])

        bad_direct = "public static void Tick() { VsHooks.EnqueueMainThread(() => {}); }"
        hits_direct = scan_mp_class_references(bad_direct, "BadDirect.cs", pattern=_DECOUPLED_CLASS_PATTERN)
        self.assertEqual(len(hits_direct), 1)
        self.assertIn("[VsHooks]", hits_direct[0])

        bad_multi = "if (VsArena.CurrentMatch.Active) LobbyBridge.SetVisible(true);"
        hits_multi = scan_mp_class_references(bad_multi, "BadMulti.cs", pattern=_DELETED_MP_CLASS_PATTERN)
        self.assertEqual(len(hits_multi), 2)

        bad_interp = 'string msg = $"state={SyncEngine.LocalTurnLocked} net={MatchmakerClient.DefaultProtocol}";'
        hits_interp = scan_mp_class_references(bad_interp, "BadInterp.cs", pattern=_DELETED_MP_CLASS_PATTERN)
        self.assertEqual(len(hits_interp), 2)

    def test_phase_c_migrated_mp_files_removed_and_lean_core_assets_retained(self) -> None:
        # 1. Exact 9 removed MP C# files MUST NOT exist
        for fname in DELETED_MP_CS_FILES:
            p = os.path.join(REPO_ROOT, "src", fname)
            self.assertFalse(os.path.exists(p), f"Migrated MP C# file must be deleted from lean core: src/{fname}")

        # 2. Matchmaker server, symmetric arenas, and mp_bridge.py MUST NOT exist
        for rel in (
            "server/matchmaker",
            "server",
            "mod/arenas",
            "tools/mp_bridge.py",
        ):
            p = os.path.join(REPO_ROOT, *rel.split("/"))
            self.assertFalse(os.path.exists(p), f"Migrated MP asset must be deleted from lean core: {rel}")

        # 3. Exact 8 migrated MP Lua mods MUST NOT exist
        for mod_id in DELETED_MP_LUA_MODS:
            p = os.path.join(REPO_ROOT, "mod", "lua_mods", mod_id)
            self.assertFalse(os.path.exists(p), f"Migrated MP Lua mod must be deleted from lean core: mod/lua_mods/{mod_id}")

        # 4. Exact 4 migrated MP test files and 6 migrated MP docs MUST NOT exist
        for rel in DELETED_MP_TESTS + DELETED_MP_DOCS:
            p = os.path.join(REPO_ROOT, *rel.split("/"))
            self.assertFalse(os.path.exists(p), f"Migrated MP test/doc must be deleted from lean core: {rel}")

        # 5. Exact 3 retained framework Lua mods + verify_live.lua MUST remain intact
        lua_mods_dir = os.path.join(REPO_ROOT, "mod", "lua_mods")
        actual_mod_dirs = sorted(
            d for d in os.listdir(lua_mods_dir)
            if os.path.isdir(os.path.join(lua_mods_dir, d)) and not d.startswith((".", "_"))
        )
        self.assertEqual(actual_mod_dirs, list(RETAINED_FRAMEWORK_LUA_MODS))
        for mod_id in RETAINED_FRAMEWORK_LUA_MODS:
            mod_dir = os.path.join(lua_mods_dir, mod_id)
            self.assertTrue(os.path.isfile(os.path.join(mod_dir, "mod.json")), f"Missing mod.json for {mod_id}")
            self.assertTrue(os.path.isfile(os.path.join(mod_dir, "init.lua")), f"Missing init.lua for {mod_id}")
        self.assertTrue(os.path.isfile(os.path.join(lua_mods_dir, "verify_live.lua")))

        # 6. All 143 GameResolver targets MUST remain intact
        with open(os.path.join(REPO_ROOT, "hook_database.json"), "r", encoding="utf-8") as f:
            db = json.load(f)
        self.assertEqual(db.get("total"), 143, f"Expected 143 GameResolver targets, got {db.get('total')}")
        self.assertEqual(db.get("passed"), 143, f"Expected 143/143 passing GameResolver targets, got {db.get('passed')}")

    def test_lean_core_engine_invariants_remain_intact(self) -> None:
        def _read_code(rel: str) -> str:
            with open(os.path.join(REPO_ROOT, *rel.split("/")), "r", encoding="utf-8") as f:
                return strip_c_csharp_comments_and_strings(f.read())

        # Invariant 1: CoreThread retains FindMewDirectorAnywhere fallback & 2-frame EnqueueAfterFlush barrier
        core_thread_code = _read_code("src/CoreThread.cs")
        self.assertIn("GameResolver.FindMewDirectorAnywhere", core_thread_code)
        self.assertIn("_afterNextFrameQueue.TryDequeue", core_thread_code)
        self.assertIn("_nextFrameQueue.TryDequeue", core_thread_code)

        # Invariant 2: CombatHooks reads synchronous Scene+0x18 primary before Scene+0x20 fallback
        combat_code = _read_code("src/CombatHooks.cs")
        idx_raw = combat_code.find("*(nint*)(entity + 0x18)")
        idx_cached = combat_code.find("*(nint*)(entity + ENTITY_STATE_BLK)")
        self.assertGreater(idx_raw, 0, "CombatHooks missing synchronous Scene+0x18 primary read")
        self.assertGreater(idx_cached, idx_raw, "CombatHooks must prefer Scene+0x18 before Scene+0x20 fallback")

        # Invariant 3: CoreCombatUtil retains TLS RNG and slot-scan ability lookup helpers for core & ABI v3 services
        combat_util_code = _read_code("src/CoreCombatUtil.cs")
        self.assertIn("TryReadTlsRng", combat_util_code)
        self.assertIn("TryWriteTlsRng", combat_util_code)
        self.assertIn("TryFindAbilityBySlotScan", combat_util_code)

        # Invariant 4: VsHooks keeps lean core hooks only (no legacy MP hooks)
        vshooks_src = open(os.path.join(REPO_ROOT, "src", "VsHooks.cs"), "r", encoding="utf-8").read()
        for core_hook in ("BeginTurn", "EndTurn", "AbilityTrigger", "EnqueueAction", "TurnControlNextTurn", "LevelUpdate", "ButtonSetup", "ButtonUpdate"):
            self.assertIn(f'"{core_hook}"', vshooks_src, f"src/VsHooks.cs missing core hook '{core_hook}'")
        for removed_mp_hook in ("PlayerBrainRequestAction", "SlotUpdateDynamicValue", "BrainUpdateDecision"):
            self.assertNotIn(f'"{removed_mp_hook}"', vshooks_src, f"src/VsHooks.cs still installs migrated MP hook '{removed_mp_hook}'")

        # Invariant 5: LuaEngine strips legacy MP namespaces while keeping core.luaApiReady before ModRegistry.LoadAll
        lua_src = open(os.path.join(REPO_ROOT, "src", "LuaEngine.cs"), "r", encoding="utf-8").read()
        for removed_ns in ('mew["vs"]', 'mew["net"]', 'mew["sync"]', 'mew["rng"]', 'mew["menu"]'):
            self.assertNotIn(removed_ns, lua_src, f"src/LuaEngine.cs still registers migrated MP namespace {removed_ns}")

    def test_mp_extraction_spec_complete_and_core_abi_v3_anchors_intact(self) -> None:
        spec_path = os.path.join(REPO_ROOT, "docs", "mp_extraction_spec.md")
        mkdocs_path = os.path.join(REPO_ROOT, "mkdocs.yml")
        disp_path = os.path.join(REPO_ROOT, "src", "CoreServiceDispatcher.cs")
        guide_path = os.path.join(REPO_ROOT, "docs", "guides", "multiplayer_dev.md")

        self.assertTrue(os.path.isfile(mkdocs_path), f"Missing {mkdocs_path}")
        self.assertTrue(os.path.isfile(disp_path), f"Missing {disp_path}")
        self.assertTrue(os.path.isfile(guide_path), f"Missing {guide_path}")

        with open(mkdocs_path, "r", encoding="utf-8") as f:
            mkdocs_txt = f.read()
        with open(disp_path, "r", encoding="utf-8") as f:
            disp_txt = f.read()
        with open(guide_path, "r", encoding="utf-8") as f:
            guide_txt = f.read()

        # Verify mp_extraction_spec.md is inside exclude_docs block in mkdocs.yml
        m_excl = re.search(r"exclude_docs:\s*\|\s*\n((?:[ \t]+\S.*\n)+)", mkdocs_txt)
        self.assertIsNotNone(m_excl, "exclude_docs block missing in mkdocs.yml")
        excluded = {line.strip() for line in m_excl.group(1).splitlines() if line.strip()}
        self.assertIn("mp_extraction_spec.md", excluded, "mp_extraction_spec.md must be excluded from MkDocs Pages")

        # Verify all CoreService ops remain implemented in CoreServiceDispatcher.cs and documented publicly
        for op in CORE_SERVICE_OPS:
            self.assertIn(f'"{op}"', disp_txt, f"Missing service op {op} in src/CoreServiceDispatcher.cs")
            self.assertIn(op, guide_txt, f"Missing service op {op} in docs/guides/multiplayer_dev.md")

        # When internal extraction spec exists in a local dev checkout, verify full symbol/op parity
        if os.path.isfile(spec_path):
            with open(spec_path, "r", encoding="utf-8") as f:
                spec_txt = f.read()
            for sym in NEW_ABI_V3_EXPORTS + NEW_OVERLAY_EXPORTS:
                self.assertIn(sym, spec_txt, f"Missing ABI v3 / overlay symbol {sym} in docs/mp_extraction_spec.md")
            for op in CORE_SERVICE_OPS:
                self.assertIn(op, spec_txt, f"Missing service op {op} in docs/mp_extraction_spec.md")
            self.assertIn("combat.characterDie", spec_txt)
            self.assertNotIn("combat.characterDied", spec_txt)
            self.assertIn("core.luaApiReady", spec_txt)

        with open(os.path.join(REPO_ROOT, "src", "LuaEngine.cs"), "r", encoding="utf-8") as f:
            lua_src = f.read()
        self.assertIn('EventBus.DispatchNativeOnly(\n            "core.luaApiReady"', lua_src.replace("\r\n", "\n"))
        idx_init = lua_src.find("public static void Init(")
        idx_notify = lua_src.find("CoreBridge.NotifyBootHostReady();", idx_init)
        idx_load_init = lua_src.find("ModRegistry.LoadAll(_lua, _scriptsDir);", idx_init)
        self.assertGreater(idx_notify, idx_init, "LuaEngine.Init must call CoreBridge.NotifyBootHostReady()")
        self.assertGreater(
            idx_load_init,
            idx_notify,
            "LuaEngine.Init must load native plugins (NotifyBootHostReady) BEFORE ModRegistry.LoadAll",
        )

        with open(os.path.join(REPO_ROOT, "mod", "lua_mods", "verify_live.lua"), "r", encoding="utf-8") as f:
            vl_src = f.read()
        self.assertNotIn("tostring(mew.rng.hash())", vl_src)
        self.assertNotIn("tostring(mew.net.status())", vl_src)

        # Verify InGameMenu anchors directly off btn_play / endDayBtn / pb_abandon at slotOffset: 0 with zero hardcoded MP buttons
        with open(os.path.join(REPO_ROOT, "src", "InGameMenu.cs"), "r", encoding="utf-8") as f:
            menu_src = f.read()
        self.assertIn('"btn_play"u8', menu_src)
        self.assertIn("_lastTitleAnchorBtn = btnPlay;", menu_src)
        self.assertIn("_lastHouseAnchorBtn = endDayBtn;", menu_src)
        self.assertIn('"pb_abandon"u8', menu_src)
        self.assertIn("_lastPauseAnchorBtn = anchorBtn;", menu_src)
        self.assertIn('InjectCustomButtonsForScene("MainMenu", scene, btnPlay, slotOffset: 0)', menu_src)
        self.assertIn('InjectCustomButtonsForScene("House", scene, endDayBtn, slotOffset: 0)', menu_src)
        self.assertIn('InjectCustomButtonsForScene("PauseMenu", pauseScene, anchorBtn)', menu_src)
        for removed_tag in ("TAG_VS_OPEN", "TAG_VS_EXIT", "TAG_GAUNTLET_OPEN"):
            self.assertNotIn(removed_tag, menu_src, f"Hardcoded MP button tag '{removed_tag}' still present in src/InGameMenu.cs")

        # Verify TurnControl validation in RefreshFromTurnControl and explicit turnControlPtr / Scene[2133] resolution in spawnFromBlob
        with open(os.path.join(REPO_ROOT, "src", "CombatHooks.cs"), "r", encoding="utf-8") as f:
            combat_hooks_src = f.read()
        self.assertIn("TYPEID_TURN_CONTROL = 2133", combat_hooks_src)
        self.assertIn("public static bool IsValidTurnControl(nint ptr)", combat_hooks_src)
        self.assertIn("public static nint ResolveActiveTurnControl(", combat_hooks_src)
        m_refresh = re.search(
            r"public static int RefreshFromTurnControl\(.*?\)\s*\{(?P<body>.{0,300})",
            combat_hooks_src,
            re.DOTALL,
        )
        self.assertIsNotNone(m_refresh, "RefreshFromTurnControl not found in src/CombatHooks.cs")
        rbody = m_refresh.group("body")
        idx_val = rbody.find("IsValidTurnControl(turnControlPtr)")
        idx_set = rbody.find("_lastTurnControl = turnControlPtr;")
        self.assertGreater(idx_val, 0, "RefreshFromTurnControl must validate turnControlPtr")
        self.assertGreater(idx_set, idx_val, "RefreshFromTurnControl must validate turnControlPtr BEFORE writing _lastTurnControl")

        with open(os.path.join(REPO_ROOT, "src", "CatSpawner.cs"), "r", encoding="utf-8") as f:
            spawner_src = f.read()
        self.assertIn("nint explicitTurnControl = 0", spawner_src)
        self.assertIn("CombatHooks.ResolveActiveTurnControl(explicitTurnControl, explicitWorld)", spawner_src)
        self.assertIn('GetPtr(reqObj, "turnControlPtr"', disp_txt)


if __name__ == "__main__":
    unittest.main()
