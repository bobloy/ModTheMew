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
        self.assertGreaterEqual(len(api_doc_paths), 8, "Expected generated docs/api/*.md reference pages")
        doc_text = "\n".join(
            open(p, "r", encoding="utf-8").read() for p in api_doc_paths
        )
        mew_lua_path = os.path.join(REPO_ROOT, "docs", "lua_types", "mew.lua")
        with open(mew_lua_path, "r", encoding="utf-8") as f:
            mew_lua = f.read()

        documented_ns = extract_documented_mew_namespaces(doc_text)
        # Non-vacuous check: docs/api/*.md documents hooks, api, mods, cats, combat, rng, sync, net, ui, resolver, etc.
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

        # Verify required v0.5.0 members across mew.*, nested sub-APIs (mew.net.p2p, mew.ui.mewui), and mod.*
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
            r"function\s+MewVsApi\.startMatch\s*\(",
            r"function\s+MewVsApi\.clearArena\s*\(",
            r"function\s+MewVsApi\.isFrozen\s*\(",
            r"function\s+MewVsApi\.isClearedIdle\s*\(",
            r"function\s+MewVsApi\.setHumanP2\s*\(",
            r"function\s+MewVsApi\.setTournamentAi\s*\(",
            r"function\s+MewMenuApi\.openVsArena\s*\(",
            r"function\s+MewMenuApi\.leaveVsArena\s*\(",
            r"function\s+MewMenuApi\.state\s*\(",
            r"---@field\s+houseButtonInjected\s+boolean",
            r"function\s+MewLiveCatsApi\.applyPrestigeBoost\s*\(",
            r"function\s+MewLiveCatsApi\.clearInjuryStat\s*\(",
            r"function\s+MewGonApi\.append\s*\(",
            r"function\s+MewGonApi\.patch\s*\(",
            r"function\s+MewGonApi\.get\s*\(",
            r"function\s+MewAssetsApi\.appendSwf\s*\(",
            r"function\s+MewCatsApi\.retired\s*\(",
            r"function\s+MewRngApi\.hash\s*\(",
            r"function\s+MewSyncApi\.boardHash\s*\(",
            r"function\s+MewSyncApi\.encodeAction\s*\(",
            r"function\s+MewSyncApi\.decodeAction\s*\(",
            r"function\s+MewNetApi\.host\s*\(",
            r"function\s+MewNetApi\.sendCatBlob\s*\(",
            r"---@field\s+p2p\s+MewSteamP2pApi",
            r"function\s+MewSteamP2pApi\.createLobby\s*\(",
            r"---@field\s+matchmaker\s+MewMatchmakerApi",
            r"function\s+MewMatchmakerApi\.quickMatch\s*\(",
            r"function\s+MewMatchmakerApi\.createRoom\s*\(",
            r"function\s+MewMatchmakerApi\.joinRoom\s*\(",
            r"function\s+MewMatchmakerApi\.spectateRoom\s*\(",
            r"function\s+MewMatchmakerApi\.leaveRoom\s*\(",
            r"function\s+MewMatchmakerApi\.isSpectator\s*\(",
            r"function\s+MewMatchmakerApi\.spectatorCount\s*\(",
            r"---@field\s+raids\s+MewRaidsApi",
            r"function\s+MewRaidsApi\.create\s*\(",
            r"function\s+MewRaidsApi\.reportDamage\s*\(",
            r"---@field\s+tournaments\s+MewTournamentsApi",
            r"function\s+MewTournamentsApi\.create\s*\(",
            r"function\s+MewTournamentsApi\.openMatchRoom\s*\(",
            r"function\s+MewTournamentsApi\.reportResult\s*\(",
            r"---@field\s+gauntlet\s+MewGauntletApi",
            r"function\s+MewGauntletApi\.uploadDefender\s*\(",
            r"function\s+MewGauntletApi\.startRun\s*\(",
            r"function\s+MewGauntletApi\.reportStage\s*\(",
            r"function\s+MewSharedApiRegistry\.register\s*\(",
            r"function\s+MewUiApi\.clickButton\s*\(",
            r"function\s+MewUiApi\.scriptToggle\s*\(",
            r"function\s+MewUiApi\.scriptShow\s*\(",
            r"function\s+MewUiApi\.scriptHide\s*\(",
            r"function\s+MewUiApi\.lobbyToggle\s*\(",
            r"function\s+MewUiApi\.lobbyVisible\s*\(",
            r"function\s+MewUiApi\.lobbySetBanner\s*\(",
            r"function\s+MewUiApi\.lobbySetRoomCode\s*\(",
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

    def test_all_packaged_lua_scripts_and_tournament_arena_contract(self) -> None:
        lua_files = sorted(
            glob.glob(os.path.join(REPO_ROOT, "mod", "lua_mods", "**", "*.lua"), recursive=True)
        )
        self.assertGreaterEqual(len(lua_files), 12)
        for path in lua_files:
            with open(path, "r", encoding="utf-8") as f:
                src = f.read()
            validate_lua_syntax_balance(src, label=os.path.relpath(path, REPO_ROOT))

        arena_path = os.path.join(REPO_ROOT, "mod", "lua_mods", "tournament_arena", "init.lua")
        self.assertTrue(os.path.isfile(arena_path))
        with open(arena_path, "r", encoding="utf-8") as f:
            arena_src = f.read()

        self.assertIn('mew.api.get("vs_roster")', arena_src)
        self.assertIn('mew.api.register("tournament_arena"', arena_src)
        for fn_name in ("createBracket", "draftTeams", "create1v1Draft", "startMatch", "checkWinner", "recordResult"):
            self.assertRegex(arena_src, rf"function\s+api\.{fn_name}\s*\(")
        # Verify outside-combat staging fallback is present
        self.assertIn("Outside active combat", arena_src)


if __name__ == "__main__":
    unittest.main()
