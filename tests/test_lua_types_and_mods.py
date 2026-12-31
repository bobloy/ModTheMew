"""Tests for `docs/lua_types/mew.lua` EmmyLua coverage/syntax and packaged Lua mod scripts."""

from __future__ import annotations

import glob
import os
import re
import unittest

from tests.validators import (
    REPO_ROOT,
    extract_documented_mew_namespaces,
    validate_emmylua_meta_file,
    validate_lua_syntax_balance,
)


class TestLuaTypesAndPackagedMods(unittest.TestCase):
    def test_mew_lua_emmylua_annotations_and_type_references_clean(self) -> None:
        mew_lua_path = os.path.join(REPO_ROOT, "docs", "lua_types", "mew.lua")
        self.assertTrue(os.path.isfile(mew_lua_path), f"Missing {mew_lua_path}")
        with open(mew_lua_path, "r", encoding="utf-8") as f:
            mew_lua = f.read()

        report = validate_emmylua_meta_file(mew_lua, label="docs/lua_types/mew.lua")
        self.assertGreaterEqual(len(report["classes"]), 35)
        self.assertGreaterEqual(report["checked_expressions"], 150)

        # Required event payload classes from core combat and campaign specification
        required_event_classes = (
            "BeginTurnEvent",
            "EndTurnEvent",
            "AbilityTriggerEvent",
            "EnqueueActionEvent",
            "ReceiveDamageEvent",
            "ApplyStatusEvent",
            "CharacterDieEvent",
            "NextTurnEvent",
            "RequestActionEvent",
            "CatSpawnedEvent",
        )
        for cls_name in required_event_classes:
            self.assertIn(cls_name, report["classes"], f"Missing EmmyLua @class '{cls_name}'")

    def test_mew_lua_covers_every_documented_namespace_and_phase5_api(self) -> None:
        api_doc_paths = sorted(
            glob.glob(os.path.join(REPO_ROOT, "docs", "api", "*.md"))
        )
        self.assertEqual(len(api_doc_paths), 8, f"Expected 8 lean core docs/api/*.md pages, got {api_doc_paths}")
        self.assertFalse(
            os.path.exists(os.path.join(REPO_ROOT, "docs", "api", "multiplayer.md")),
            "Migrated docs/api/multiplayer.md must not exist in lean ModTheMew",
        )
        doc_text = "\n".join(
            open(p, "r", encoding="utf-8").read() for p in api_doc_paths
        )
        mew_lua_path = os.path.join(REPO_ROOT, "docs", "lua_types", "mew.lua")
        with open(mew_lua_path, "r", encoding="utf-8") as f:
            mew_lua = f.read()

        documented_ns = extract_documented_mew_namespaces(doc_text)
        # Non-vacuous check: docs/api/*.md documents core namespaces (hooks, api, mods, cats, combat, ui, resolver, etc.)
        self.assertGreaterEqual(
            len(documented_ns),
            10,
            f"Expected >= 10 documented mew.* namespaces in docs/api/*.md, got {documented_ns}",
        )

        # Extract `@field <ns> <Class>` declarations inside `@class MewRoot` plus root `function mew.<fn>(` stubs
        mew_root_block = mew_lua.split("---@class MewRoot", 1)[1].split("mew = {}", 1)[0]
        declared_mew_fields = set(re.findall(r"---@field\s+([A-Za-z_][A-Za-z0-9_]*)\b", mew_root_block))
        declared_mew_root_fns = set(re.findall(r"^function\s+mew\.([A-Za-z_][A-Za-z0-9_]*)\s*\(", mew_lua, flags=re.MULTILINE))
        declared_mew_members = declared_mew_fields | declared_mew_root_fns

        missing_ns = sorted(documented_ns - declared_mew_members)
        self.assertEqual(
            missing_ns,
            [],
            f"docs/lua_types/mew.lua is missing documented mew.* namespaces: {missing_ns}",
        )

        # Migrated MP namespaces must NOT remain on MewRoot in lean core
        leaked_mp_ns = sorted(declared_mew_fields & {"vs", "net", "arena", "sync", "lobby", "rng", "menu"})
        self.assertEqual(
            leaked_mp_ns,
            [],
            f"Migrated MP namespaces still declared on MewRoot in docs/lua_types/mew.lua: {leaked_mp_ns}",
        )

        # Verify required core framework members across mew.*, mew.ui.mewui, and mod.*
        required_patterns = [
            r"---@field\s+version\s+string",
            r"---@field\s+json\s+MewJsonApi",
            r"function\s+MewJsonApi\.encode\s*\(",
            r"function\s+MewJsonApi\.decode\s*\(",
            r"---@field\s+classes\s+MewClassesApi",
            r"function\s+MewClassesApi\.scan\s*\(",
            r"function\s+MewClassesApi\.register\s*\(",
            r"function\s+MewClassesApi\.attachHooks\s*\(",
            r"function\s+MewClassesApi\.validateCat\s*\(",
            r"function\s+MewClassesApi\.contentHash\s*\(",
            r"function\s+mew\.log\s*\(",
            r"function\s+MewHooksApi\.on\s*\(",
            r"function\s+MewHooksApi\.prefix\s*\(",
            r"function\s+MewHooksApi\.postfix\s*\(",
            r"function\s+MewHooksApi\.off\s*\(",
            r"function\s+MewHooksApi\.emit\s*\(",
            r"function\s+MewHooksApi\.phase5\s*\(",
            r"function\s+MewHooksApi\.nativeCount\s*\(",
            r"function\s+MewCombatApi\.inspect\s*\(",
            r"function\s+MewCombatApi\.spawnRetiredCat\s*\(",
            r"function\s+MewLiveCatsApi\.applyPrestigeBoost\s*\(",
            r"function\s+MewLiveCatsApi\.clearInjuryStat\s*\(",
            r"function\s+MewGonApi\.append\s*\(",
            r"function\s+MewGonApi\.patch\s*\(",
            r"function\s+MewGonApi\.get\s*\(",
            r"function\s+MewAssetsApi\.appendSwf\s*\(",
            r"function\s+MewCatsApi\.retired\s*\(",
            r"function\s+MewSharedApiRegistry\.register\s*\(",
            r"function\s+MewUiApi\.clickButton\s*\(",
            r"function\s+MewUiApi\.scriptToggle\s*\(",
            r"function\s+MewUiApi\.scriptShow\s*\(",
            r"function\s+MewUiApi\.scriptHide\s*\(",
            r"---@field\s+mewui\s+MewFlashUiBridgeApi",
            r"function\s+MewFlashUiBridgeApi\.setText\s*\(",
            r"---@field\s+id\s+string",
            r"---@field\s+dir\s+string",
            r"---@field\s+config\s+MewModStore",
            r"---@field\s+storage\s+MewModStore",
            r"function\s+mod\.include\s*\(",
        ]
        for pat in required_patterns:
            self.assertRegex(mew_lua, pat, f"Missing required definition matching {pat} in mew.lua")

    def test_negative_emmylua_validator_catches_broken_annotations_and_syntax(self) -> None:
        # Missing ---@meta header
        with self.assertRaisesRegex(ValueError, "first non-empty line must be '---@meta'"):
            validate_emmylua_meta_file("---@class Foo\nFoo = {}\n")

        # Unknown EmmyLua tag
        with self.assertRaisesRegex(ValueError, "unknown EmmyLua tag"):
            validate_emmylua_meta_file("---@meta\n---@bogustag 123\n")

        # Undefined custom type in @param
        with self.assertRaisesRegex(ValueError, "undefined EmmyLua type 'GhostPayload'"):
            validate_emmylua_meta_file(
                "---@meta\n---@param ctx GhostPayload\nfunction handle(ctx) end\n"
            )

        # Undefined parent class in @class inheritance
        with self.assertRaisesRegex(ValueError, "inherits from undefined type 'MissingBase'"):
            validate_emmylua_meta_file("---@meta\n---@class Child : MissingBase\n")

        # Unclosed Lua function block
        with self.assertRaisesRegex(ValueError, "unclosed Lua 'function' block"):
            validate_emmylua_meta_file("---@meta\nfunction broken()\n  local x = 1\n")

    def test_all_packaged_lua_scripts_and_core_framework_contracts(self) -> None:
        lua_files = sorted(
            glob.glob(os.path.join(REPO_ROOT, "mod", "lua_mods", "**", "*.lua"), recursive=True)
        )
        self.assertEqual(len(lua_files), 4, f"Expected 4 core Lua files under mod/lua_mods/, found {lua_files}")
        for path in lua_files:
            with open(path, "r", encoding="utf-8") as f:
                src = f.read()
            validate_lua_syntax_balance(src, label=os.path.relpath(path, REPO_ROOT))

        for mod_id in ("combat_logger", "custom_class_chronomancer", "difficulty_rework_demo"):
            init_path = os.path.join(REPO_ROOT, "mod", "lua_mods", mod_id, "init.lua")
            self.assertTrue(os.path.isfile(init_path), f"Missing retained framework Lua mod: {init_path}")

        self.assertTrue(os.path.isfile(os.path.join(REPO_ROOT, "mod", "lua_mods", "verify_live.lua")))

    def test_lua_sdk_selftest_mod_syntax_and_full_api_coverage(self) -> None:
        selftest_dir = os.path.join(REPO_ROOT, "tests", "lua_sdk_selftest")
        manifest_path = os.path.join(selftest_dir, "mod.json")
        self.assertTrue(os.path.isfile(manifest_path), f"Missing {manifest_path}")

        lua_files = sorted(glob.glob(os.path.join(selftest_dir, "**", "*.lua"), recursive=True))
        self.assertGreaterEqual(len(lua_files), 5, f"Expected >= 5 lua_sdk_selftest files, got {lua_files}")

        combined_lua = ""
        for lf in lua_files:
            src = open(lf, "r", encoding="utf-8").read()
            validate_lua_syntax_balance(src, label=os.path.relpath(lf, REPO_ROOT))
            combined_lua += "\n" + src

        # Extract every public non-underscore member bound on `mew` and its sub-tables in src/LuaEngine.cs
        engine_src = open(os.path.join(REPO_ROOT, "src", "LuaEngine.cs"), "r", encoding="utf-8").read()
        var_to_path = {"mew": "mew"}
        for k, v in re.findall(r'\bmew\["([^"]+)"\]\s*=\s*([a-zA-Z_][a-zA-Z0-9_]*)\s*;', engine_src):
            if v not in ("gameBase", "gameSize") and not v.startswith("("):
                var_to_path[v] = f"mew.{k}"
        for _ in range(3):
            for var, path in list(var_to_path.items()):
                for k, v in re.findall(rf'\b{re.escape(var)}\["([^"]+)"\]\s*=\s*([a-zA-Z_][a-zA-Z0-9_]*)\s*;', engine_src):
                    if v not in var_to_path and f"var {v} = new Table" in engine_src:
                        var_to_path[v] = f"{path}.{k}"

        expected_members: list[str] = []
        for var, path in sorted(var_to_path.items(), key=lambda kv: kv[1]):
            for m in re.finditer(rf'\b{re.escape(var)}\["([^"]+)"\]\s*=', engine_src):
                key = m.group(1)
                if key.startswith("_"):
                    continue
                if f"{path}.{key}" in var_to_path.values():
                    continue
                expected_members.append(f"{path}.{key}")

        self.assertGreaterEqual(len(expected_members), 340, f"Expected >= 340 Lua API members, found {len(expected_members)}")

        missing_from_selftest = []
        for full_name in expected_members:
            member = full_name.rsplit(".", 1)[-1]
            if f'"{member}"' not in combined_lua and f".{member}" not in combined_lua:
                missing_from_selftest.append(full_name)

        self.assertEqual(
            missing_from_selftest,
            [],
            f"tests/lua_sdk_selftest is missing coverage for LuaEngine.cs API(s): {missing_from_selftest}",
        )

    def test_lua_engine_to_mew_lua_full_api_parity_and_polish_bindings(self) -> None:
        engine_src = open(os.path.join(REPO_ROOT, "src", "LuaEngine.cs"), "r", encoding="utf-8").read()
        mew_lua = open(os.path.join(REPO_ROOT, "docs", "lua_types", "mew.lua"), "r", encoding="utf-8").read()
        sdk_src = open(os.path.join(REPO_ROOT, "src", "ModSdkExtensions.cs"), "r", encoding="utf-8").read()

        # 1. Zero stale inventory TODO in LuaEngine.cs; mew.game.inventory wired to BuildInventoryStateTable
        self.assertNotIn("TODO: implement inventory reading", engine_src)
        self.assertIn('game["inventory"]', engine_src)
        self.assertIn('t["butchStorageCount"]', engine_src)
        self.assertIn('t["isV12"]', engine_src)
        self.assertIn('"butchstorage" or "butch_storage"', sdk_src)

        # 2. Extract every public non-underscore member bound in src/LuaEngine.cs
        var_to_path = {"mew": "mew"}
        for k, v in re.findall(r'\bmew\["([^"]+)"\]\s*=\s*([a-zA-Z_][a-zA-Z0-9_]*)\s*;', engine_src):
            if v not in ("gameBase", "gameSize") and not v.startswith("("):
                var_to_path[v] = f"mew.{k}"
        for _ in range(3):
            for var, path in list(var_to_path.items()):
                for k, v in re.findall(rf'\b{re.escape(var)}\["([^"]+)"\]\s*=\s*([a-zA-Z_][a-zA-Z0-9_]*)\s*;', engine_src):
                    if v not in var_to_path and f"var {v} = new Table" in engine_src:
                        var_to_path[v] = f"{path}.{k}"

        cs_members: list[tuple[str, str]] = []
        for var, path in sorted(var_to_path.items(), key=lambda kv: kv[1]):
            for m in re.finditer(rf'\b{re.escape(var)}\["([^"]+)"\]\s*=', engine_src):
                key = m.group(1)
                if key.startswith("_"):
                    continue
                if f"{path}.{key}" in var_to_path.values():
                    continue
                cs_members.append((path, key))

        self.assertGreaterEqual(len(cs_members), 355, f"Expected >= 355 LuaEngine.cs API members, found {len(cs_members)}")

        # 3. Parse @class/@field/function annotations in docs/lua_types/mew.lua and verify 100% coverage
        lua_classes: dict[str, set[tuple[str, str]]] = {}
        cur_cls: str | None = None
        for line in mew_lua.splitlines():
            mc = re.match(r"^---@class\s+([A-Za-z_][A-Za-z0-9_]*)", line)
            if mc:
                cur_cls = mc.group(1)
                lua_classes.setdefault(cur_cls, set())
                continue
            mf = re.match(r"^---@field\s+([A-Za-z_][A-Za-z0-9_]*)\s+([A-Za-z_][A-Za-z0-9_]*)", line)
            if mf and cur_cls:
                lua_classes[cur_cls].add((mf.group(1), mf.group(2)))
            mfn = re.match(r"^function\s+([A-Za-z_][A-Za-z0-9_]*)\.([A-Za-z_][A-Za-z0-9_]*)\s*\(", line)
            if mfn:
                lua_classes.setdefault(mfn.group(1), set()).add((mfn.group(2), "fn"))

        for fn in re.findall(r"^function\s+mew\.([A-Za-z_][A-Za-z0-9_]*)\s*\(", mew_lua, re.MULTILINE):
            lua_classes.setdefault("MewRoot", set()).add((fn, "fn"))

        path_to_cls: dict[str, str] = {"mew": "MewRoot"}
        for _ in range(3):
            for p, cls in list(path_to_cls.items()):
                for fname, ftype in lua_classes.get(cls, set()):
                    if ftype in lua_classes:
                        path_to_cls[f"{p}.{fname}"] = ftype

        missing_stubs: list[str] = []
        for path, key in cs_members:
            cls = path_to_cls.get(path)
            if not cls:
                missing_stubs.append(f"{path}.{key} (unmapped namespace)")
            else:
                names = {n for n, _ in lua_classes.get(cls, set())}
                if key not in names:
                    missing_stubs.append(f"{path}.{key} (missing on {cls})")

        self.assertEqual(
            missing_stubs,
            [],
            f"docs/lua_types/mew.lua missing LuaEngine.cs API stub(s): {missing_stubs}",
        )

        # 4. Explicit checks for v1.2 RTTI/inventory polish stubs
        for pat in (
            r"---@class\s+MewResolverTypeIds",
            r"function\s+MewResolverApi\.isV12\s*\(",
            r"function\s+MewResolverApi\.typeId\s*\(",
            r"function\s+MewResolverApi\.typeIds\s*\(",
            r"function\s+MewGameApi\.inventory\s*\(",
            r"---@field\s+butchStorageCount\s+integer",
            r"---@field\s+isV12\s+boolean",
        ):
            self.assertRegex(mew_lua, pat, f"docs/lua_types/mew.lua missing {pat}")


if __name__ == "__main__":
    unittest.main()
