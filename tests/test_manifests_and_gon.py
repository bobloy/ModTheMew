"""Tests for Lua `mod.json` manifests, Kahn dependency graph, `description.json`, `modinfo.gon`, and zip verification."""

from __future__ import annotations

import json
import os
import sys
import tempfile
import unittest
import zipfile

from tests.validators import (
    REPO_ROOT,
    kahn_topological_sort_mods,
    validate_lua_mod_manifest,
    validate_mewtator_description,
    validate_modinfo_gon,
)

import package_release  # loaded via TOOLS_DIR in tests.validators


class TestLuaModManifestsAndDependencyGraph(unittest.TestCase):
    def test_live_packaged_lua_mods_and_dependency_graph(self) -> None:
        lua_mods_root = os.path.join(REPO_ROOT, "mod", "lua_mods")
        self.assertTrue(os.path.isdir(lua_mods_root), f"Missing directory: {lua_mods_root}")

        subdirs = sorted(
            d for d in os.listdir(lua_mods_root)
            if os.path.isdir(os.path.join(lua_mods_root, d)) and not d.startswith((".", "_"))
        )
        self.assertGreaterEqual(len(subdirs), 11, f"Expected >= 11 packaged Lua mods, found {subdirs}")
        self.assertIn("custom_class_chronomancer", subdirs)
        self.assertIn("difficulty_rework_demo", subdirs)
        self.assertIn("prestige_gauntlet", subdirs)
        self.assertIn("raid_events", subdirs)
        self.assertIn("tournament_arena", subdirs)
        self.assertIn("vs_roster_api", subdirs)

        manifests: list[dict] = []
        for folder in subdirs:
            mod_dir = os.path.join(lua_mods_root, folder)
            manifest_path = os.path.join(mod_dir, "mod.json")
            self.assertTrue(os.path.isfile(manifest_path), f"Missing mod.json in {mod_dir}")
            with open(manifest_path, "r", encoding="utf-8") as f:
                data = json.load(f)
            validate_lua_mod_manifest(data, mod_dir, expected_id=folder)
            manifests.append(data)

        load_order = kahn_topological_sort_mods(manifests)
        self.assertEqual(len(load_order), len(manifests))
        # vs_roster_api must precede every mod that depends on it
        roster_idx = load_order.index("vs_roster_api")
        for consumer in ("hotseat_vs_rules", "prestige_gauntlet", "raid_events", "vs_turn_guard_demo", "tournament_arena"):
            self.assertLess(roster_idx, load_order.index(consumer))

    def test_negative_manifest_schema_failures(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            init_path = os.path.join(tmp, "init.lua")
            with open(init_path, "w", encoding="utf-8") as f:
                f.write("return true\n")

            good = {
                "id": "demo_mod",
                "title": "Demo Mod",
                "version": "1.2.3",
                "author": "Tester",
                "description": "Valid fixture",
                "entry": "init.lua",
                "dependencies": [],
                "enabled": True,
            }
            validate_lua_mod_manifest(good, tmp, expected_id="demo_mod")

            # Bad SemVer
            bad_ver = dict(good, version="v1.2")
            with self.assertRaisesRegex(ValueError, "invalid SemVer"):
                validate_lua_mod_manifest(bad_ver, tmp)

            # Missing required string field
            no_author = dict(good, author="   ")
            with self.assertRaisesRegex(ValueError, "author"):
                validate_lua_mod_manifest(no_author, tmp)

            # Missing entry script
            bad_entry = dict(good, entry="nonexistent.lua")
            with self.assertRaisesRegex(ValueError, "entry file does not exist"):
                validate_lua_mod_manifest(bad_entry, tmp)

            # Path-traversal entry attempt
            traversal = dict(good, entry="../outside.lua")
            with self.assertRaisesRegex(ValueError, "escapes mod folder"):
                validate_lua_mod_manifest(traversal, tmp)

            # Folder mismatch
            with self.assertRaisesRegex(ValueError, "does not match folder name"):
                validate_lua_mod_manifest(good, tmp, expected_id="other_folder")

    def test_kahn_dependency_graph_cycles_and_missing_deps(self) -> None:
        # Valid diamond DAG: D -> (B, C) -> A
        diamond = [
            {"id": "mod_d", "dependencies": ["mod_b", "mod_c"]},
            {"id": "mod_b", "dependencies": ["mod_a"]},
            {"id": "mod_c", "dependencies": ["mod_a"], "loadAfter": ["mod_b"]},
            {"id": "mod_a", "dependencies": []},
        ]
        order = kahn_topological_sort_mods(diamond)
        self.assertEqual(order, ["mod_a", "mod_b", "mod_c", "mod_d"])

        # Missing dependency
        with self.assertRaisesRegex(ValueError, "missing dependency 'ghost_lib'"):
            kahn_topological_sort_mods([{"id": "consumer", "dependencies": ["ghost_lib"]}])

        # Disabled dependency
        with self.assertRaisesRegex(ValueError, "depends on disabled mod 'base_lib'"):
            kahn_topological_sort_mods([
                {"id": "base_lib", "enabled": False},
                {"id": "consumer", "dependencies": ["base_lib"]},
            ])

        # 2-node cycle
        with self.assertRaisesRegex(ValueError, "Circular dependency"):
            kahn_topological_sort_mods([
                {"id": "alpha", "dependencies": ["beta"]},
                {"id": "beta", "dependencies": ["alpha"]},
            ])

        # 3-node cycle
        with self.assertRaisesRegex(ValueError, "Circular dependency"):
            kahn_topological_sort_mods([
                {"id": "m1", "dependencies": ["m2"]},
                {"id": "m2", "dependencies": ["m3"]},
                {"id": "m3", "dependencies": ["m1"]},
            ])


class TestMewtatorDescriptionAndModinfoGon(unittest.TestCase):
    def test_live_description_json_and_negative_cases(self) -> None:
        desc_path = os.path.join(REPO_ROOT, "mod", "description.json")
        self.assertTrue(os.path.isfile(desc_path), f"Missing {desc_path}")
        with open(desc_path, "r", encoding="utf-8") as f:
            desc = json.load(f)
        validate_mewtator_description(desc)
        self.assertEqual(desc["version"], "0.11.0")

        with self.assertRaisesRegex(ValueError, "invalid SemVer"):
            validate_mewtator_description(dict(desc, version="0.4"))
        with self.assertRaisesRegex(ValueError, "requirements"):
            validate_mewtator_description(dict(desc, requirements="none"))
        with self.assertRaisesRegex(ValueError, "title"):
            validate_mewtator_description(dict(desc, title=""))

    def test_modinfo_gon_validator_positive_and_negative_fixtures(self) -> None:
        valid_gon = """
        // Mewgenics v1.2 Butch Jobs mod manifest
        name "ModTheMew"
        author "Bobloy"
        version "0.4.0"
        requires_version 1.2
        description "Universal Lua & C-ABI modding host"
        loaddll "mods/ModTheMewBoot.dll"
        """
        parsed = validate_modinfo_gon(valid_gon)
        self.assertEqual(parsed["name"], "ModTheMew")
        self.assertEqual(parsed["requires_version"], "1.2")

        valid_multi_ver_gon = """
        name "ModTheMew"
        author "Bobloy"
        version "0.7.0"
        requires_version [1.0 1.1 1.2]
        """
        parsed_multi = validate_modinfo_gon(valid_multi_ver_gon)
        self.assertEqual(parsed_multi["version"], "0.7.0")
        self.assertEqual(parsed_multi["requires_version"], ["1.0", "1.1", "1.2"])

        with self.assertRaisesRegex(ValueError, "requires_version"):
            validate_modinfo_gon('name "ModTheMew"\nauthor "Bobloy"\nversion "0.7.0"\nrequires_version [1.0 1.1]\n')

        # Empty file
        with self.assertRaisesRegex(ValueError, "empty"):
            validate_modinfo_gon("   \n  ")

        # Unclosed quote
        with self.assertRaisesRegex(ValueError, "Unclosed quoted string"):
            validate_modinfo_gon('name "ModTheMew\nauthor "Bobloy"\nversion 0.4.0\nrequires_version 1.2\n')

        # Unbalanced brace
        with self.assertRaisesRegex(ValueError, "Unclosed delimiter"):
            validate_modinfo_gon('modinfo {\n name "ModTheMew"\n author "Bobloy"\n version 0.4.0\n requires_version 1.2\n')

        # Missing requires_version
        with self.assertRaisesRegex(ValueError, "requires_version"):
            validate_modinfo_gon('name "ModTheMew"\nauthor "Bobloy"\nversion "0.4.0"\n')

        # Invalid version format
        with self.assertRaisesRegex(ValueError, "invalid 'version'"):
            validate_modinfo_gon('name "ModTheMew"\nauthor "Bobloy"\nversion "beta"\nrequires_version 1.2\n')

        # Path traversal in loaddll
        with self.assertRaisesRegex(ValueError, "invalid 'loaddll'"):
            validate_modinfo_gon(
                'name "ModTheMew"\nauthor "Bobloy"\nversion "0.4.0"\nrequires_version 1.2\nloaddll "../evil.dll"\n'
            )

    def test_live_modinfo_gon(self) -> None:
        modinfo_path = os.path.join(REPO_ROOT, "mod", "modinfo.gon")
        self.assertTrue(os.path.isfile(modinfo_path), f"Missing required v1.2 manifest: {modinfo_path}")
        with open(modinfo_path, "r", encoding="utf-8") as f:
            text = f.read()
        parsed = validate_modinfo_gon(text)
        self.assertEqual(parsed.get("name"), "ModTheMew")
        self.assertEqual(parsed.get("version"), "0.11.0")
        self.assertEqual(parsed.get("requires_version"), ["1.0", "1.1", "1.2"])

    def test_package_release_verify_zip_rejects_root_dlls_and_sample_artifacts(self) -> None:
        self.assertIn("custom_class_chronomancer", package_release.PACKAGED_EXAMPLES)
        self.assertIn("difficulty_rework_demo", package_release.PACKAGED_EXAMPLES)
        self.assertIn("prestige_gauntlet", package_release.PACKAGED_EXAMPLES)
        self.assertIn("raid_events", package_release.PACKAGED_EXAMPLES)
        self.assertIn("tournament_arena", package_release.PACKAGED_EXAMPLES)

        def write_base_zip(path: str, extra_entry: tuple[str, str]) -> None:
            with zipfile.ZipFile(path, "w") as zf:
                zf.writestr(
                    "ModTheMew/description.json",
                    json.dumps({
                        "title": "ModTheMew",
                        "author": "Bobloy",
                        "version": "0.5.0",
                        "description": "Test",
                        "requirements": [],
                    }),
                )
                zf.writestr("ModTheMew/modinfo.gon", 'name "ModTheMew"\nauthor "Bobloy"\nversion "0.5.0"\nrequires_version 1.2\n')
                zf.writestr("ModTheMew/README.txt", "ok")
                zf.writestr("ModTheMew/mods/ModTheMewBoot.dll", "MZ")
                zf.writestr("ModTheMew/mods/ModTheMew.dll", "MZ")
                zf.writestr("ModTheMew/mods/e_sqlite3.dll", "MZ")
                zf.writestr("ModTheMew/include/modthemew_api.h", "#define MTM_API_VERSION 2\n")
                zf.writestr("ModTheMew/docs/lua_types/mew.lua", "---@meta\nmew = {}\n")
                for sample_dir, req_files in package_release.SAMPLE_PROJECTS.items():
                    for rf in req_files:
                        zf.writestr(f"ModTheMew/samples/{sample_dir}/{rf}", "// sample")
                for ex in package_release.PACKAGED_EXAMPLES:
                    zf.writestr(f"ModTheMew/lua_mods/{ex}/mod.json", '{"id":"x"}')
                    zf.writestr(f"ModTheMew/lua_mods/{ex}/init.lua", "-- ok")
                zf.writestr(extra_entry[0], extra_entry[1])

        with tempfile.TemporaryDirectory() as tmp:
            bad_root = os.path.join(tmp, "bad_root_dll.zip")
            write_base_zip(bad_root, ("ModTheMew/version.dll", "MZ_FORBIDDEN_ROOT_DLL"))
            with self.assertRaisesRegex(RuntimeError, "Disallowed root or non-mods/ DLL"):
                package_release.verify_zip(bad_root)

            bad_sample_dll = os.path.join(tmp, "bad_sample_dll.zip")
            write_base_zip(bad_sample_dll, ("ModTheMew/samples/native_plugin_c/sample_plugin.dll", "MZ_LEAKED"))
            with self.assertRaisesRegex(RuntimeError, "Disallowed root or non-mods/ DLL"):
                package_release.verify_zip(bad_sample_dll)

            bad_sample_obj = os.path.join(tmp, "bad_sample_obj.zip")
            write_base_zip(bad_sample_obj, ("ModTheMew/samples/native_plugin_c/sample_plugin.obj", "COFF_OBJ"))
            with self.assertRaisesRegex(RuntimeError, "Disallowed build artifact"):
                package_release.verify_zip(bad_sample_obj)


if __name__ == "__main__":
    unittest.main()
