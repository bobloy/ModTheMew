"""v0.10.0 offline tests: Custom Class Compatibility, Lua Class SDK & Community Mod Coexistence Guards."""

from __future__ import annotations

import json
import os
import unittest

from tests.validators import REPO_ROOT, validate_lua_mod_manifest, validate_lua_syntax_balance


class TestV0100CustomClassesPackageAndGuards(unittest.TestCase):
    def test_sample_chronomancer_lua_class_package_lf_and_opt_in_default(self) -> None:
        cls_dir = os.path.join(REPO_ROOT, "mod", "lua_mods", "custom_class_chronomancer")
        manifest_path = os.path.join(cls_dir, "mod.json")
        init_path = os.path.join(cls_dir, "init.lua")

        for p in (manifest_path, init_path):
            self.assertTrue(os.path.isfile(p), f"Missing custom_class_chronomancer file: {p}")

        with open(manifest_path, "r", encoding="utf-8") as f:
            manifest = json.load(f)
        validate_lua_mod_manifest(manifest, cls_dir, expected_id="custom_class_chronomancer")
        self.assertEqual(manifest["version"], "0.1.0")

        with open(init_path, "rb") as fb:
            raw = fb.read()
        self.assertNotIn(b"\r\n", raw, "custom_class_chronomancer/init.lua must use LF line endings")
        src = raw.decode("utf-8")
        validate_lua_syntax_balance(src, label="mod/lua_mods/custom_class_chronomancer/init.lua")

        self.assertIn("active = false", src, "Sample custom class must default to inactive to keep vanilla pool clean")
        self.assertIn("mew.classes.register(", src)
        self.assertIn("mew.classes.unregister(", src)
        self.assertIn('mew.api.register("chronomancer_class", api)', src)
        for fn_name in ("activate", "deactivate", "status"):
            self.assertRegex(src, rf"function\s+api\.{fn_name}\s*\(")

    def test_csharp_class_registry_spawner_guard_and_guide(self) -> None:
        doc_path = os.path.join(REPO_ROOT, "docs", "custom_classes_guide.md")
        self.assertTrue(os.path.isfile(doc_path), f"Missing {doc_path}")
        with open(doc_path, "r", encoding="utf-8") as f:
            doc = f.read()
        for tok in ("mew.classes.register", "mew.classes.attachHooks", "CONTENT_MISMATCH", "Medic", "Colorless"):
            self.assertIn(tok, doc)

        reg_path = os.path.join(REPO_ROOT, "src", "ClassRegistry.cs")
        self.assertTrue(os.path.isfile(reg_path), f"Missing {reg_path}")
        with open(reg_path, "r", encoding="utf-8") as f:
            reg_src = f.read()
        # Authoritative 14 vanilla keys verified from resources.gpak
        for vanilla in (
            '"Fighter"',
            '"Hunter"',
            '"Mage"',
            '"Medic"',
            '"Tank"',
            '"Thief"',
            '"Colorless"',
            '"Monk"',
            '"Butcher"',
            '"Druid"',
            '"Tinkerer"',
            '"Necromancer"',
            '"Psychic"',
            '"Jester"',
        ):
            self.assertIn(vanilla, reg_src, f"src/ClassRegistry.cs missing vanilla class {vanilla}")
        for sym in ("ScanLiveSpawnDatabase", "ValidateRawCatBlob", "ComputeContentHash", "TryRegisterLuaClass"):
            self.assertIn(sym, reg_src)

        spawner_path = os.path.join(REPO_ROOT, "src", "CatSpawner.cs")
        with open(spawner_path, "r", encoding="utf-8") as f:
            spawner_src = f.read()
        self.assertIn("ClassRegistry.ValidateRawCatBlob", spawner_src)
        self.assertIn("classes.missingModDetected", spawner_src)

    def test_multi_mod_prehooked_scanner_and_hooker_guards(self) -> None:
        """Regression guard for community DLL coexistence (RoomCatList, CSF csf_core.dll, Terminatrix)."""
        with open(os.path.join(REPO_ROOT, "src", "Hooker.cs"), encoding="utf-8") as f:
            hooker_cs = f.read()
        self.assertIn("IsRipZeroJumpStub", hooker_cs)
        self.assertIn("p[0] == 0xFF && p[1] == 0x25", hooker_cs)
        self.assertIn("if (IsRipZeroJumpStub(target)) return true;", hooker_cs)
        self.assertIn("(IsRipZeroJumpStub(target) || IsMewjectorChainSafe(target))", hooker_cs)

        with open(os.path.join(REPO_ROOT, "src", "Scanner.cs"), encoding="utf-8") as f:
            scanner_cs = f.read()
        self.assertIn("GetModuleFileNameW", scanner_cs)
        self.assertIn("TryGetCleanDiskText", scanner_cs)
        self.assertIn("diskStamp != memStamp || diskImgSize != memImgSize", scanner_cs)
        self.assertIn("clean-PE fallback: pre-hooked", scanner_cs)
        self.assertIn("b == 0xE9 || (b == 0xFF && c[2] == 0x25)", scanner_cs)

        compat_doc = os.path.join(REPO_ROOT, "docs", "community_mod_compat.md")
        self.assertTrue(os.path.isfile(compat_doc), "Missing docs/community_mod_compat.md")
        with open(compat_doc, encoding="utf-8") as f:
            doc_txt = f.read()
        for mod_name in ("Sanguinary", "Scratchpost", "RoomCatList", "csf_core.dll", "Combat Speed+", "Collar Crash Fix"):
            self.assertIn(mod_name, doc_txt)


if __name__ == "__main__":
    unittest.main()
