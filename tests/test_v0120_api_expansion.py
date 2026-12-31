"""v0.12.0 offline tests: Lean ModTheMew Lua SDK API expansion (10 EventBus hooks, by-val ABI safety, verified offsets, Inventory/Shop/LevelUp/LiveCats/Combat/World Lua parity, CoreService cat voice & board snapshot, zero MP coupling & hygiene)."""

from __future__ import annotations

import glob
import json
import os
import re
import unittest

from tests.test_abi_v3_and_core_split import (
    _DELETED_MP_CLASS_PATTERN,
    scan_mp_class_references,
)
from tests.validators import (
    REPO_ROOT,
    strip_c_csharp_comments_and_strings,
    validate_emmylua_meta_file,
    validate_pure_crlf,
)

NEW_10_EVENTBUS_HOOKS: tuple[tuple[str, str], ...] = (
    ("combat.battleEnd", "CharacterOnBattleEnd"),
    ("combat.waveCleared", "LevelWaveCleared"),
    ("combat.catsDead", "LevelCatsDead"),
    ("adventure.removeCat", "AdventureBoxTryRemoveCat"),
    ("house.save", "HouseSave"),
    ("house.load", "HouseLoad"),
    ("save.open", "SaveOpenOrCreate"),
    ("ui.combatMenuShow", "CombatMenuShow"),
    ("ui.combatMenuHide", "CombatMenuHide"),
    ("ui.yesNoPrompt", "YesNoPromptOpen"),
)

BYVAL_DETOUR_SPECS: tuple[tuple[str, str, str], ...] = (
    ("SaveOpenOrCreateDetour", "_saveOpenOrCreateOrig", "ReadSafeUtf8StdString(filenameStdStr)"),
    ("CombatMenuShowDetour", "_combatMenuShowOrig", "ReadCharName(charPtr)"),
    ("YesNoPromptOpenDetour", "_yesNoPromptOpenOrig", "ReadSafeUtf8StdString(promptKeyStdStr)"),
)

EXPECTED_INVENTORY_METHODS = frozenset({
    "isAvailable",
    "items",
    "count",
    "has",
    "adventureCoins",
    "setAdventureCoins",
    "addAdventureCoins",
    "adventureFood",
    "setAdventureFood",
    "addAdventureFood",
    "adventureBoxes",
    "setAdventureBoxes",
    "state",
})

EXPECTED_SHOP_METHODS = frozenset({
    "isOpen",
    "state",
    "items",
    "setCost",
    "setStock",
    "setCanSteal",
    "setAdvantage",
    "setPickCount",
})

EXPECTED_LEVELUP_METHODS = frozenset({
    "isOpen",
    "state",
    "options",
    "rerolls",
    "setRerolls",
    "maxRerolls",
    "setMaxRerolls",
    "setStatMultiplier",
    "setOptionFullHeal",
})

EXPECTED_NEW_LIVECATS_METHODS = frozenset({
    "list",
    "count",
    "get",
    "byName",
    "retired",
    "party",
    "getVoice",
    "setVoice",
    "setBaseStat",
    "setBonusStat",
    "setLevel",
    "setClass",
    "setName",
    "setLifestage",
    "setFlags",
    "setBreeding",
    "setSpell",
    "setPassive",
    "applyPrestigeBoost",
    "clearInjuryStat",
})

EXPECTED_NEW_COMBAT_METHODS = frozenset({
    "passives",
    "auras",
    "statuses",
    "round",
    "isAmbush",
    "spawnObject",
    "destroyUnit",
    "distance",
    "unitsInLine",
    "emptyTilesNear",
    "setCritChance",
    "setInitiative",
    "setBaseMove",
    "setManaRegen",
    "setHpRegen",
    "setElite",
    "setChampion",
})

EXPECTED_NEW_WORLD_METHODS = frozenset({
    "nextEventBonus",
    "setNextEventBonus",
    "extraEvents",
    "setExtraEvents",
    "absoluteDay",
    "partyCatIds",
    "actDifficulty",
    "setActDifficulty",
})

ENRICHED_COMBAT_FIELDS = (
    "countAsDead",
    "possiblyReviving",
    "passivesDead",
    "diedToDamage",
    "isSummon",
    "isChampion",
    "isElite",
    "baseMove",
    "initiative",
    "manaRegen",
    "hpRegen",
    "critChance",
    "basicMovesUsed",
    "spellsUsed",
)

ENRICHED_CAT_FIELDS = (
    "voice",
    "voicePitch",
    "libido",
    "sexuality",
    "aggression",
)

BOARD_SNAPSHOT_ADDITIVE_FIELDS = (
    "countAsDead",
    "possiblyReviving",
    "isSummon",
    "isElite",
    "isChampion",
    "baseMove",
    "initiative",
    "critChance",
)


def _read_text(rel_path: str) -> str:
    full = os.path.join(REPO_ROOT, *rel_path.split("/"))
    with open(full, "r", encoding="utf-8") as f:
        return f.read()


def _extract_method_body(code: str, method_name: str) -> str:
    """Extract the balanced `{ ... }` body of a C# method from comment/string-stripped source."""
    m = re.search(rf"\b{re.escape(method_name)}\s*\([^)]*\)\s*\{{", code, re.DOTALL)
    if not m:
        raise AssertionError(f"Method '{method_name}' not found")
    brace_start = m.end() - 1
    depth = 0
    for idx in range(brace_start, len(code)):
        ch = code[idx]
        if ch == "{":
            depth += 1
        elif ch == "}":
            depth -= 1
            if depth == 0:
                return code[brace_start + 1 : idx]
    raise AssertionError(f"Unbalanced braces in method '{method_name}'")


def _check_byval_detour_safety(
    stripped_body: str,
    orig_trampoline_field: str,
    pre_read_expr: str,
    label: str = "<detour>",
) -> list[str]:
    """
    Verify MSVC x64 by-value C++ parameter ABI safety inside a detour body:
      1. The original trampoline is invoked (so callee destroys by-val std::string/vector/function).
      2. Zero `return` statements appear before the original trampoline invocation.
      3. `pre_read_expr` appears strictly BEFORE the original trampoline invocation.
    """
    issues: list[str] = []
    idx_orig = stripped_body.find(orig_trampoline_field)
    if idx_orig == -1:
        return [f"{label}: missing original trampoline invocation '{orig_trampoline_field}'"]

    before_orig = stripped_body[:idx_orig]
    if re.search(r"\breturn\b", before_orig):
        issues.append(
            f"{label}: contains early 'return' before invoking '{orig_trampoline_field}' "
            "(would skip callee destruction of by-value C++ arguments)"
        )
    if re.search(r"\bcanceled\b", before_orig):
        issues.append(f"{label}: must not branch on cancellation before calling '{orig_trampoline_field}'")

    idx_read = stripped_body.find(pre_read_expr)
    if idx_read == -1:
        issues.append(f"{label}: missing required pre-call read '{pre_read_expr}'")
    elif idx_read > idx_orig:
        issues.append(
            f"{label}: reads '{pre_read_expr}' AFTER invoking '{orig_trampoline_field}' "
            "(by-value C++ argument already destroyed by callee)"
        )
    return issues


def _parse_int_constants(cs_source: str) -> dict[str, int]:
    stripped = strip_c_csharp_comments_and_strings(cs_source)
    out: dict[str, int] = {}
    for name, raw_val in re.findall(
        r"\b(?:public|private|internal)\s+const\s+int\s+([A-Z0-9_]+)\s*=\s*(0x[0-9A-Fa-f]+|\d+)\s*;",
        stripped,
    ):
        out[name] = int(raw_val, 0)
    return out


class TestV0120ApiExpansion(unittest.TestCase):
    def test_10_new_eventbus_hooks_installed_emitted_and_documented(self) -> None:
        with open(os.path.join(REPO_ROOT, "hook_database.json"), "r", encoding="utf-8") as f:
            hook_db = json.load(f)
        phase5_src = _read_text("src/Phase5Hooks.cs")
        mew_lua = _read_text("docs/lua_types/mew.lua")
        events_md = _read_text("docs/api/events.md")

        self.assertIn("/26 installed", phase5_src, "Phase5Hooks.Install should report 26 hooks")

        m_alias = re.search(r"---@alias\s+MewEventName([\s\S]*?)\r?\n\r?\n", mew_lua)
        self.assertIsNotNone(m_alias, "MewEventName alias missing from docs/lua_types/mew.lua")
        documented_events = set(re.findall(r'"([^"]+)"', m_alias.group(1)))
        self.assertEqual(
            len(documented_events),
            61,
            f"Expected 61 events in MewEventName (51 + 10 new), got {len(documented_events)}",
        )

        for event_name, target_name in NEW_10_EVENTBUS_HOOKS:
            # 1. Target resolved & verified in hook_database.json
            self.assertIn(target_name, hook_db["hooks"], f"Missing '{target_name}' in hook_database.json")
            self.assertTrue(hook_db["hooks"][target_name]["ok"], f"Target '{target_name}' not ok in hook_database.json")

            # 2. Hook installed in Phase5Hooks.cs via GameResolver.<Target>
            self.assertRegex(
                phase5_src,
                rf'TryInstall\(\s*"{re.escape(target_name)}"\s*,\s*GameResolver\.{re.escape(target_name)}\b',
                f"Phase5Hooks.cs does not install '{target_name}' via GameResolver.{target_name}",
            )

            # 3. Event emitted (prefix & postfix) in Phase5Hooks.cs
            self.assertIn(
                f'DispatchHookPrefix("{event_name}"',
                phase5_src,
                f"Phase5Hooks.cs missing DispatchHookPrefix for '{event_name}'",
            )
            self.assertIn(
                f'DispatchHookPostfix("{event_name}"',
                phase5_src,
                f"Phase5Hooks.cs missing DispatchHookPostfix for '{event_name}'",
            )

            # 4. Event documented in docs/lua_types/mew.lua and docs/api/events.md
            self.assertIn(event_name, documented_events, f"docs/lua_types/mew.lua missing '{event_name}'")
            self.assertIn(
                f"### {event_name} {{: .api-event-heading",
                events_md,
                f"docs/api/events.md missing event heading for '{event_name}'",
            )

    def test_byval_cpp_parameter_safety_in_detours(self) -> None:
        phase5_stripped = strip_c_csharp_comments_and_strings(_read_text("src/Phase5Hooks.cs"))

        for detour_name, orig_field, pre_read_expr in BYVAL_DETOUR_SPECS:
            body = _extract_method_body(phase5_stripped, detour_name)
            issues = _check_byval_detour_safety(body, orig_field, pre_read_expr, label=detour_name)
            self.assertEqual(
                issues,
                [],
                f"By-val C++ parameter safety violation in {detour_name}:\n  " + "\n  ".join(issues),
            )

        # Negative self-tests: confirm the safety guard rejects early returns & post-call reads
        bad_skip = """
            string filename = ReadSafeUtf8StdString(filenameStdStr);
            if (canceled) return;
            ((delegate* unmanaged[Cdecl]<nint, nint, void>)_saveOpenOrCreateOrig)(thisSaveFile, filenameStdStr);
        """
        skip_issues = _check_byval_detour_safety(
            bad_skip, "_saveOpenOrCreateOrig", "ReadSafeUtf8StdString(filenameStdStr)", label="BadSkip"
        )
        self.assertGreaterEqual(len(skip_issues), 1, "Safety checker failed to catch early return before original")

        bad_uaf = """
            ((delegate* unmanaged[Cdecl]<nint, nint, nint, nint, void>)_yesNoPromptOpenOrig)(promptKeyStdStr, onYesFn, onNoFn, parentScene);
            string promptKey = ReadSafeUtf8StdString(promptKeyStdStr);
        """
        uaf_issues = _check_byval_detour_safety(
            bad_uaf, "_yesNoPromptOpenOrig", "ReadSafeUtf8StdString(promptKeyStdStr)", label="BadPostRead"
        )
        self.assertEqual(len(uaf_issues), 1, "Safety checker failed to catch reading by-val arg after original")

    def test_disassembly_proven_offsets_and_safe_std_string_writes(self) -> None:
        live_src = _read_text("src/LiveGameState.cs")
        combat_src = _read_text("src/CombatHooks.cs")
        sdk_src = _read_text("src/ModSdkExtensions.cs")

        live_consts = _parse_int_constants(live_src)
        expected_live_offsets = {
            "PCHAR_VOICE": 0x6C8,
            "PCHAR_VOICE_PITCH": 0x6E8,
            "PCHAR_LIBIDO": 0xBB8,
            "PCHAR_SEXUALITY": 0xBC0,
            "PCHAR_AGGRESSION": 0xBE8,
            "DIR_NEXT_EVENT_BONUS": 0x6D0,
            "DIR_EXTRA_EVENTS": 0x6D4,
            "PROG_ABSOLUTE_DAY": 0x1C,
            "PROG_ACT1_DIFF": 0x410,
            "PROG_ACT2_DIFF": 0x428,
            "PROG_ACT3_DIFF": 0x440,
        }
        for name, expected in expected_live_offsets.items():
            self.assertIn(name, live_consts, f"Missing constant {name} in src/LiveGameState.cs")
            self.assertEqual(
                live_consts[name],
                expected,
                f"src/LiveGameState.cs {name}=0x{live_consts[name]:X}, expected 0x{expected:X}",
            )

        combat_consts = _parse_int_constants(combat_src)
        expected_combat_offsets = {
            "CHAR_IS_SUMMON": 0x488,
            "CHAR_COUNT_AS_DEAD": 0x4C3,
            "CHAR_POSSIBLY_REVIVING": 0x4C4,
            "CHAR_PASSIVES_DEAD": 0x4C5,
            "CHAR_DIED_TO_DAMAGE": 0x4C7,
            "CHAR_BASE_MOVE": 0x5D8,
            "CHAR_INITIATIVE": 0x5DC,
            "CHAR_MANA_REGEN": 0x5E0,
            "CHAR_HP_REGEN": 0x5E4,
            "CHAR_CRIT_CHANCE": 0x624,
            "CHAR_IS_CHAMPION": 0xCDE,
            "CHAR_IS_ELITE": 0xCDF,
            "CHAR_BASIC_MOVES_USED": 0xD3C,
            "CHAR_SPELLS_USED": 0xD44,
            "CHAR_CACHED_PASSIVES": 0xE70,
            "CHAR_CACHED_AURAS": 0xE80,
        }
        for name, expected in expected_combat_offsets.items():
            self.assertIn(name, combat_consts, f"Missing constant {name} in src/CombatHooks.cs")
            self.assertEqual(
                combat_consts[name],
                expected,
                f"src/CombatHooks.cs {name}=0x{combat_consts[name]:X}, expected 0x{expected:X}",
            )

        sdk_consts = _parse_int_constants(sdk_src)
        expected_sdk_offsets = {
            # Inventory buckets & adventure resource scalars
            "INV_BUCKET_BACKPACK": 56,
            "INV_BUCKET_STORAGE": 120,
            "INV_BUCKET_TRASH": 184,
            "INV_BUCKET_EQUIPPED": 248,
            "INV_ADV_COINS": 328,
            "INV_ADV_FOOD": 332,
            "INV_ADV_BOXES": 336,
            # LevelUpScreen
            "LEVELUP_CATDATA": 0xA0,
            "LEVELUP_IS_MULTICLASS": 0xE0,
            "LEVELUP_REROLLS": 0xE4,
            "LEVELUP_MAX_REROLLS": 0xE8,
            "LEVELUP_CHOSEN": 0x318,
            "LEVELUP_STAT_MULT": 0x31C,
            "LEVELUP_OPT_VEC_BEG": 0x360,
            "LEVELUP_OPT_VEC_END": 0x368,
            "LEVELUP_OPT_SIZE": 0xF0,
            "LEVELUP_OPT_DESC": 0x48,
            "LEVELUP_OPT_FULL_HEAL": 0xEC,
            # Shop
            "SHOP_ITEMS_BEG": 0x60,
            "SHOP_ITEMS_END": 0x68,
            "SHOP_CAN_STEAL": 0x78,
            "SHOP_IS_TREASURE": 0x79,
            "SHOP_TREASURE_COMPLETE": 0x7A,
            "SHOP_IS_HOUSE": 0x7B,
            "SHOP_STEAL_COUNT": 0x88,
            "SHOP_ADVANTAGE": 0x90,
            "SHOP_PICK_N": 0x98,
            "SHOPITEM_TITLE": 0x98,
            "SHOPITEM_MANDATORY": 0xB8,
            "SHOPITEM_ALLOW_DUPES": 0xB9,
            # TurnControl round & ambush
            "TURNCTRL_ROUND": 0x158,
            "TURNCTRL_AMBUSH": 0x1A9,
        }
        for name, expected in expected_sdk_offsets.items():
            self.assertIn(name, sdk_consts, f"Missing constant {name} in src/ModSdkExtensions.cs")
            self.assertEqual(
                sdk_consts[name],
                expected,
                f"src/ModSdkExtensions.cs {name}={sdk_consts[name]} (0x{sdk_consts[name]:X}), expected {expected} (0x{expected:X})",
            )

        # Safe live CatData std::string / std::wstring mutation via GameResolver.StdStringAssign & StdWStringAssign
        live_stripped = strip_c_csharp_comments_and_strings(live_src)
        assign_str_body = _extract_method_body(live_stripped, "TryAssignStdString")
        assign_wstr_body = _extract_method_body(live_stripped, "TryAssignStdWString")
        self.assertIn("GameResolver.StdStringAssign", assign_str_body)
        self.assertIn("CoreThread.RunOnMainThreadSync", assign_str_body)
        self.assertIn("GameResolver.StdWStringAssign", assign_wstr_body)
        self.assertIn("CoreThread.RunOnMainThreadSync", assign_wstr_body)

        for method_name in ("TrySetCatVoice", "TrySetCatClass", "TrySetCatSpell", "TrySetCatPassive"):
            mbody = _extract_method_body(live_stripped, method_name)
            self.assertIn("TryAssignStdString(", mbody, f"{method_name} must mutate std::string via TryAssignStdString")
        name_body = _extract_method_body(live_stripped, "TrySetCatName")
        self.assertIn("TryAssignStdWString(", name_body, "TrySetCatName must mutate std::wstring via TryAssignStdWString")

    def test_lua_bindings_and_emmylua_docs_exact_parity(self) -> None:
        lua_cs = _read_text("src/LuaEngine.cs")
        mew_lua = _read_text("docs/lua_types/mew.lua")
        house_doc = _read_text("docs/api/house_and_campaign.md")
        combat_doc = _read_text("docs/api/combat.md")

        # Validate EmmyLua meta file syntax & references
        report = validate_emmylua_meta_file(mew_lua, label="docs/lua_types/mew.lua")
        self.assertGreaterEqual(len(report["classes"]), 110, f"Expected >= 110 EmmyLua classes, got {len(report['classes'])}")

        # Verify MewRoot declares the 3 new namespaces
        mew_root = mew_lua.split("---@class MewRoot", 1)[1].split("mew = {}", 1)[0]
        for ns, cls in (("inventory", "MewInventoryApi"), ("shop", "MewShopApi"), ("levelup", "MewLevelUpApi")):
            self.assertRegex(
                mew_root,
                rf"---@field\s+{ns}\s+{cls}\b",
                f"MewRoot missing @field {ns} {cls} in docs/lua_types/mew.lua",
            )
            self.assertIn(f"`mew.{ns}", house_doc, f"docs/api/house_and_campaign.md missing mew.{ns}")

        # Exact 1-to-1 parity between src/LuaEngine.cs bindings and docs/lua_types/mew.lua functions
        namespace_checks: tuple[tuple[str, str, frozenset[str], bool], ...] = (
            ("inventory", "MewInventoryApi", EXPECTED_INVENTORY_METHODS, True),
            ("shop", "MewShopApi", EXPECTED_SHOP_METHODS, True),
            ("levelup", "MewLevelUpApi", EXPECTED_LEVELUP_METHODS, True),
            ("liveCats", "MewLiveCatsApi", EXPECTED_NEW_LIVECATS_METHODS, True),
            ("combat", "MewCombatApi", EXPECTED_NEW_COMBAT_METHODS, False),
            ("world", "MewWorldApi", EXPECTED_NEW_WORLD_METHODS, False),
        )
        for ns, lua_cls, required_methods, exact_required in namespace_checks:
            m_var = re.search(rf'mew\["{re.escape(ns)}"\]\s*=\s*(\w+)\s*;', lua_cs)
            self.assertIsNotNone(m_var, f'src/LuaEngine.cs missing mew["{ns}"] registration')
            var_name = m_var.group(1)

            bound_cs = set(re.findall(rf'\b{re.escape(var_name)}\["([A-Za-z0-9_]+)"\]\s*=', lua_cs))
            doc_lua = set(re.findall(rf"^function\s+{re.escape(lua_cls)}\.([A-Za-z0-9_]+)\s*\(", mew_lua, re.MULTILINE))

            self.assertEqual(
                bound_cs,
                doc_lua,
                f"Parity mismatch for mew.{ns} ({lua_cls}): "
                f"only_in_cs={sorted(bound_cs - doc_lua)}, only_in_mew_lua={sorted(doc_lua - bound_cs)}",
            )
            if exact_required:
                self.assertEqual(bound_cs, required_methods, f"Unexpected method set on mew.{ns}")
            else:
                missing_req = sorted(required_methods - bound_cs)
                self.assertEqual(missing_req, [], f"Missing new methods on mew.{ns}: {missing_req}")

        # Verify enriched combat inspection & live cat fields in both LuaEngine.cs and mew.lua
        for field in ENRICHED_COMBAT_FIELDS:
            self.assertIn(f'"{field}"', lua_cs, f"src/LuaEngine.cs missing combat field '{field}'")
            self.assertIn(f"---@field {field} ", mew_lua, f"docs/lua_types/mew.lua missing combat field '{field}'")
        self.assertIn('<span class="sig-ns">mew.combat.</span><span class="sig-name">passives</span>', combat_doc)

        for field in ENRICHED_CAT_FIELDS:
            self.assertIn(f'"{field}"', lua_cs, f"src/LuaEngine.cs missing liveCat field '{field}'")
            self.assertIn(f"---@field {field} ", mew_lua, f"docs/lua_types/mew.lua missing liveCat field '{field}'")

    def test_core_service_cat_voice_and_board_snapshot_expansion(self) -> None:
        disp_src = _read_text("src/CoreServiceDispatcher.cs")
        spec_path = os.path.join(REPO_ROOT, "docs", "mp_extraction_spec.md")
        spec_md = _read_text("docs/mp_extraction_spec.md") if os.path.isfile(spec_path) else ""

        # 1. SupportedServices array contains all 18 services including core.status, core.resolver, cat.getVoice, cat.setVoice & native SWF ops
        m_arr = re.search(r"SupportedServices\s*=\s*\{([\s\S]*?)\};", disp_src)
        self.assertIsNotNone(m_arr, "SupportedServices array missing in src/CoreServiceDispatcher.cs")
        services = re.findall(r'"([^"]+)"', m_arr.group(1))
        self.assertEqual(len(services), 18, f"Expected 18 CoreService ops, found {len(services)}: {services}")
        self.assertIn("core.status", services)
        self.assertIn("core.resolver", services)
        self.assertIn("cat.getVoice", services)
        self.assertIn("cat.setVoice", services)
        self.assertIn("swf.status", services)
        self.assertIn("swf.loadSwf", services)
        self.assertIn("swf.showConfirm", services)

        # 2. Dispatch switch, handlers, and SelfTest cover core.status, core.resolver, cat.getVoice & cat.setVoice
        for op, handler in (
            ("core.status", "HandleCoreStatus"),
            ("core.resolver", "HandleCoreResolver"),
        ):
            self.assertIn(f'"{op}"', disp_src)
            self.assertIn(handler, disp_src)
            if spec_md:
                self.assertIn(f"`{op}`", spec_md, f"docs/mp_extraction_spec.md missing `{op}`")
        for field in ("isV12OrNewer", "sceneCreateMainMenuTakesEntity", "typeIds"):
            self.assertIn(f'["{field}"]', disp_src, f"CoreServiceDispatcher.cs missing '{field}' payload field")

        for op, handler, live_call in (
            ("cat.getVoice", "HandleCatGetVoice", "LiveGameState.TryGetCatVoice"),
            ("cat.setVoice", "HandleCatSetVoice", "LiveGameState.TrySetCatVoice"),
        ):
            self.assertIn(f'"{op}"', disp_src)
            self.assertIn(handler, disp_src)
            self.assertIn(live_call, disp_src)
            if spec_md:
                self.assertIn(f"`{op}`", spec_md, f"docs/mp_extraction_spec.md missing `{op}`")

        self.assertIn("SupportedServices.Length != 18", disp_src, "CoreServiceDispatcher.SelfTest must assert 18 services")
        self.assertIn('Call("core.status"', disp_src, "CoreServiceDispatcher.SelfTest missing core.status test")
        self.assertIn('Call("core.resolver"', disp_src, "CoreServiceDispatcher.SelfTest missing core.resolver test")
        self.assertIn('Call("cat.getVoice"', disp_src, "CoreServiceDispatcher.SelfTest missing cat.getVoice test")
        self.assertIn('Call("cat.setVoice"', disp_src, "CoreServiceDispatcher.SelfTest missing cat.setVoice test")

        # 3. combat.getBoardSnapshot includes countAsDead, possiblyReviving, and enriched fields
        disp_stripped = strip_c_csharp_comments_and_strings(disp_src)
        snap_start = disp_src.find("private static int HandleCombatGetBoardSnapshot(")
        snap_end = disp_src.find("private static int HandleCombatReadAbilityName(", snap_start)
        self.assertGreater(snap_start, 0)
        self.assertGreater(snap_end, snap_start)
        snap_slice = disp_src[snap_start:snap_end]
        for field in BOARD_SNAPSHOT_ADDITIVE_FIELDS:
            self.assertIn(f'["{field}"]', snap_slice, f"combat.getBoardSnapshot missing field '{field}'")
        if spec_md:
            self.assertIn("countAsDead", spec_md)
            self.assertIn("possiblyReviving", spec_md)
        self.assertIn("HandleCatGetVoice", disp_stripped)

    def test_zero_mp_coupling_zero_hygiene_violations_and_crlf(self) -> None:
        # 1. Zero deleted MP class references across all src/*.cs
        src_cs_files = sorted(glob.glob(os.path.join(REPO_ROOT, "src", "*.cs")))
        self.assertGreaterEqual(len(src_cs_files), 25)
        violations: list[str] = []
        for fpath in src_cs_files:
            with open(fpath, "r", encoding="utf-8") as f:
                code = f.read()
            violations.extend(
                scan_mp_class_references(
                    code,
                    filename=f"src/{os.path.basename(fpath)}",
                    pattern=_DELETED_MP_CLASS_PATTERN,
                )
            )
        self.assertEqual(violations, [], f"Framework-to-MP coupling detected: {violations}")

        # 2. Zero migrated MP namespaces in LuaEngine.cs and core.luaApiReady preserved
        lua_cs = _read_text("src/LuaEngine.cs")
        for mp_ns in ("vs", "net", "arena", "sync", "lobby", "rng", "menu"):
            self.assertNotIn(f'mew["{mp_ns}"]', lua_cs, f"Migrated MP namespace mew.{mp_ns} leaked into LuaEngine.cs")
        self.assertIn('"core.luaApiReady"', lua_cs)

        # 3. Public copy hygiene across expanded docs & Lua stubs (dynamic denylist tokens)
        tok_pct = "8" + "0%"
        tok_fork = "not a " + "fork"
        forbidden = (
            ("percentage claim", re.compile(re.escape(tok_pct))),
            ("defensive fork disclaimer", re.compile(re.escape(tok_fork), re.IGNORECASE)),
            ("internal decision ID", re.compile(r"\b" + "DEC" + r"-\d{4}\b")),
            ("internal mail ID", re.compile(r"\b" + "MAIL" + r"-\d{4}\b")),
            ("internal milestone label", re.compile(r"\b" + "Phase" + r"\s+\d+\b", re.IGNORECASE)),
            ("internal wave label", re.compile(r"\b" + "Wave" + r"\s+\d+\b", re.IGNORECASE)),
        )
        public_targets = [
            "docs/lua_types/mew.lua",
            "docs/index.md",
            *[
                os.path.relpath(p, REPO_ROOT).replace("\\", "/")
                for p in sorted(glob.glob(os.path.join(REPO_ROOT, "docs", "api", "*.md")))
            ],
        ]
        self.assertGreaterEqual(len(public_targets), 10)
        hygiene_hits: list[str] = []
        for rel in public_targets:
            txt = _read_text(rel)
            for lineno, line in enumerate(txt.splitlines(), 1):
                for label, rx in forbidden:
                    if rx.search(line):
                        hygiene_hits.append(f"{rel}:{lineno} [{label}] {line.strip()[:120]}")
        self.assertEqual(hygiene_hits, [], f"Public copy hygiene violations:\n  " + "\n  ".join(hygiene_hits))

        # 4. Pure CRLF check on modified C# files, mew.lua, and this test file
        crlf_targets = (
            "src/CombatHooks.cs",
            "src/CoreServiceDispatcher.cs",
            "src/LiveGameState.cs",
            "src/LuaEngine.cs",
            "src/ModSdkExtensions.cs",
            "src/Phase5Hooks.cs",
            "docs/lua_types/mew.lua",
            "tests/test_abi_v3_and_core_split.py",
            "tests/test_v0120_api_expansion.py",
        )
        for rel in crlf_targets:
            full = os.path.join(REPO_ROOT, *rel.split("/"))
            with open(full, "rb") as fb:
                validate_pure_crlf(fb.read(), label=rel)
        spec_full = os.path.join(REPO_ROOT, "docs", "mp_extraction_spec.md")
        if os.path.isfile(spec_full):
            with open(spec_full, "rb") as fb:
                validate_pure_crlf(fb.read(), label="docs/mp_extraction_spec.md")


if __name__ == "__main__":
    unittest.main()
