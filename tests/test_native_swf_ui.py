"""Offline tests for the native Flash/SWF Player UI Engine, InGameMenu hover/idle
animation fixes, NativeSwfLobby, 79-export ModTheMewBoot.dll SWF routing, 16-op
CoreServiceDispatcher, and `mew.ui.swf` Lua API / EmmyLua coverage."""

from __future__ import annotations

import ctypes
import json
import os
import re
import unittest

import pefile

from tests.validators import REPO_ROOT


SWF_6_EXPORTS = (
    "MTM_SwfIsAvailable",
    "MTM_SwfLoadSwf",
    "MTM_SwfShowConfirm",
    "MTM_SwfRegisterBridge",
    "MTM_SwfSetTextCapture",
    "MTM_SwfLobbyCommand",
)

NEW_15_SWF_TARGETS = (
    "SceneCreateRenderCore",
    "SceneCreateCamera",
    "SceneCreateRendererEmpty",
    "RendererInit",
    "RendererFindChild",
    "DisplayObjectContainerFindChild",
    "DisplayObjectContainerFindDirect",
    "DynamicTextBoxSetText",
    "DynamicTextBoxSetColor",
    "MovieClipGotoAndStopInt",
    "MovieClipGotoAndStopStr",
    "CameraGetMouse",
    "ButtonEnable",
    "StdStringDtor",
    "StdWStringDtor",
)

SWF_LUA_METHODS = (
    "available",
    "status",
    "loadSwf",
    "confirm",
    "upsertPanel",
    "showPanel",
    "hidePanel",
    "setPanelVisible",
    "isPanelVisible",
    "removePanel",
    "onPanelAction",
    "toast",
    "openScene",
    "closeScene",
    "addClip",
    "addText",
    "setText",
    "setColor",
    "setPos",
    "setScale",
    "setVisible",
    "gotoFrame",
)


def _read(rel: str) -> str:
    with open(os.path.join(REPO_ROOT, *rel.split("/")), "r", encoding="utf-8") as f:
        return f.read()


class TestNativeSwfUiEngine(unittest.TestCase):
    def test_in_game_menu_native_hover_sibling_and_animation_fields(self) -> None:
        src = _read("src/InGameMenu.cs")

        # Must clone hidden _H hover-target siblings (e.g., MainMenu btn_play_H at +56px)
        self.assertIn("FindHoverTargetSibling", src)
        self.assertIn('clipName + "_H"', src)
        self.assertIn("GetOrAllocPermanentAsciiPtr", src)
        self.assertIn("TAG_SWF_UI_BASE", src)
        self.assertIn("NativeSwfUi.TryInvokeButtonById", src)

        # Must copy all verified Button animation, tween, stateframe, and SFX fields
        for token in (
            "BTN_PANEL",
            "BTN_TRIGGER_ON_PRESS",
            "BTN_SEMI_DISABLED",
            "BTN_CENTER_OFFSET_X",
            "BTN_CENTER_OFFSET_Y",
            "BTN_SOUND_PREFIX",
            "BTN_GOTO_AND_PLAY_MODE",
            "BTN_USE_HAND_CURSOR",
            "BTN_AUTONAV",
            "BTN_CACHED_ORIG_MATRIX",
            "BTN_TWEEN_CURVE_HOVER",
            "BTN_TWEEN_CURVE_UNHOVER",
            "BTN_TWEEN_TIME_HOVER",
            "BTN_TWEEN_TIME_UNHOVER",
            "BTN_HOVER_SCALE",
            "BTN_STATEFRAMES",
            "CopyButtonAnimationFields",
        ):
            self.assertIn(token, src, f"src/InGameMenu.cs missing {token}")

        # Must distinguish BTN_TRIGGER_ON_PRESS (0x59) from BTN_SEMI_DISABLED (0x5A)
        self.assertRegex(src, r"BTN_TRIGGER_ON_PRESS\s*=\s*0x59")
        self.assertRegex(src, r"BTN_SEMI_DISABLED\s*=\s*0x5A")

    def test_143_game_resolver_targets_include_all_15_swf_primitives(self) -> None:
        with open(os.path.join(REPO_ROOT, "hook_database.json"), "r", encoding="utf-8") as f:
            db = json.load(f)
        self.assertEqual(db.get("total"), 143)
        self.assertEqual(db.get("passed"), 143)
        hooks = db.get("hooks", {})
        for key in NEW_15_SWF_TARGETS:
            self.assertIn(key, hooks, f"hook_database.json missing SWF target {key}")
            self.assertTrue(hooks[key].get("ok"), f"SWF target {key} is not resolved")

    def test_boot_header_def_and_dll_export_all_6_swf_symbols(self) -> None:
        api_h = _read("include/modthemew_api.h")
        boot_def = _read("src/boot/modthemew_boot.def")
        overlay_cpp = _read("src/boot/modthemew_overlay.cpp")
        boot_dll = os.path.join(REPO_ROOT, "src", "boot", "ModTheMewBoot.dll")

        self.assertIn("MTM_SwfBridge", api_h)
        self.assertIn("MTM_SWF_TEXT_CHAR", api_h)
        self.assertIn("MTM_SwfConfirmCallbackFn", api_h)
        self.assertIn("MTM_SwfTextInputCallbackFn", api_h)

        # Renderer routing: player-facing panels default to SWF unless "renderer": "imgui"
        self.assertIn('root.Has("renderer")', overlay_cpp)
        self.assertIn('rmode != "imgui"', overlay_cpp)
        self.assertIn("if (swfActive && panel.useSwf) continue;", overlay_cpp)
        self.assertIn("IsSwfUiActive", overlay_cpp)
        self.assertIn("g_swfTextCaptureActive", overlay_cpp)

        pe = pefile.PE(boot_dll, fast_load=True)
        try:
            pe.parse_data_directories(directories=[pefile.DIRECTORY_ENTRY["IMAGE_DIRECTORY_ENTRY_EXPORT"]])
            pe_exports = {s.name.decode("ascii") for s in pe.DIRECTORY_ENTRY_EXPORT.symbols if s.name}
        finally:
            pe.close()

        self.assertEqual(len(pe_exports), 79, f"Expected 79 exports in ModTheMewBoot.dll, got {len(pe_exports)}")
        for sym in SWF_6_EXPORTS:
            self.assertIn(sym, api_h, f"Missing {sym} in include/modthemew_api.h")
            self.assertIn(sym, boot_def, f"Missing {sym} in src/boot/modthemew_boot.def")
            self.assertIn(sym, pe_exports, f"Missing {sym} in ModTheMewBoot.dll PE exports")

    def test_headless_boot_dll_swf_lobby_command_and_bridge_routing(self) -> None:
        boot_dll_path = os.path.join(REPO_ROOT, "src", "boot", "ModTheMewBoot.dll")
        dll = ctypes.CDLL(boot_dll_path)

        dll.MTM_SwfIsAvailable.restype = ctypes.c_int
        dll.MTM_SwfLobbyCommand.argtypes = [ctypes.c_char_p, ctypes.c_char_p, ctypes.c_char_p, ctypes.c_int]
        dll.MTM_SwfLobbyCommand.restype = ctypes.c_int
        dll.MTM_LobbyClearRoster.restype = None
        dll.MTM_LobbyAddCat.argtypes = [ctypes.c_ulonglong, ctypes.c_char_p]
        dll.MTM_LobbySetVisible.argtypes = [ctypes.c_int]
        dll.MTM_LobbyIsVisible.restype = ctypes.c_int
        dll.MTM_LobbySetBanner.argtypes = [ctypes.c_char_p, ctypes.c_int]
        dll.MTM_LobbySetStatus.argtypes = [ctypes.c_char_p]
        dll.MTM_LobbySetRoomCode.argtypes = [ctypes.c_char_p]

        # Headless without core bridge registered -> MTM_SwfIsAvailable() == 0
        self.assertEqual(dll.MTM_SwfIsAvailable(), 0)

        # Populate roster & lobby state through the unchanged 13 MTM_Lobby* C-ABI exports
        dll.MTM_LobbyClearRoster()
        dll.MTM_LobbyAddCat(101, b"Mittens [Fighter Lv5]")
        dll.MTM_LobbyAddCat(102, b"Whiskers [Mage Lv6]")
        dll.MTM_LobbySetBanner(b"Match Found!", 3)
        dll.MTM_LobbySetStatus(b"Ready for SWF lobby test")
        dll.MTM_LobbySetRoomCode(b"MEW-42")
        dll.MTM_LobbySetVisible(1)
        self.assertEqual(dll.MTM_LobbyIsVisible(), 1)

        out = ctypes.create_string_buffer(16384)

        # Version token reports "<ver>:1"
        self.assertEqual(dll.MTM_SwfLobbyCommand(b"version", b"", out, len(out)), 0)
        ver_str = out.value.decode("utf-8")
        self.assertRegex(ver_str, r"^\d+:1$", f"Unexpected version token: {ver_str!r}")

        # Set mode, arena, and draft P1/P2 via SWF commands
        self.assertEqual(dll.MTM_SwfLobbyCommand(b"set_mode", b"2", out, len(out)), 0)
        self.assertEqual(dll.MTM_SwfLobbyCommand(b"set_arena", b"1", out, len(out)), 0)
        self.assertEqual(dll.MTM_SwfLobbyCommand(b"draft_p1", b"0", out, len(out)), 0)
        self.assertEqual(dll.MTM_SwfLobbyCommand(b"draft_p2", b"1", out, len(out)), 0)

        # Snapshot returns complete valid JSON with roster, p1, p2, mode, arena, roomCode, banner
        self.assertEqual(dll.MTM_SwfLobbyCommand(b"snapshot", b"", out, len(out)), 0)
        snap = json.loads(out.value.decode("utf-8"))
        self.assertTrue(snap["visible"])
        self.assertEqual(snap["modeIdx"], 2)
        self.assertEqual(snap["arenaIdx"], 1)
        self.assertEqual(snap["bannerKind"], 3)
        self.assertEqual(snap["banner"], "Match Found!")
        self.assertEqual(snap["roomCode"], "MEW-42")
        self.assertEqual(len(snap["roster"]), 2)
        self.assertEqual(len(snap["p1"]), 1)
        self.assertEqual(len(snap["p2"]), 1)
        self.assertEqual(snap["p1"][0]["id"], 101)
        self.assertEqual(snap["p2"][0]["id"], 102)

        # Clean up visibility
        self.assertEqual(dll.MTM_SwfLobbyCommand(b"set_visible", b"0", out, len(out)), 0)
        self.assertEqual(dll.MTM_LobbyIsVisible(), 0)

    def test_native_swf_core_wiring_lua_api_and_emmylua_docs(self) -> None:
        mod_cs = _read("src/ModTheMewMod.cs")
        swf_cs = _read("src/NativeSwfUi.cs")
        lobby_cs = _read("src/NativeSwfLobby.cs")
        lua_cs = _read("src/LuaEngine.cs")
        devrpc_cs = _read("src/DevRpc.cs")
        mew_lua = _read("docs/lua_types/mew.lua")

        # Installed before NotifyBootHostReady so plugins see native SWF bridge immediately
        idx_swf = mod_cs.find("NativeSwfUi.Install();")
        idx_ready = mod_cs.find("CoreBridge.NotifyBootHostReady();")
        self.assertGreater(idx_swf, 0, "ModTheMewMod.cs must call NativeSwfUi.Install()")
        self.assertGreater(idx_ready, idx_swf, "NativeSwfUi.Install() must precede CoreBridge.NotifyBootHostReady()")

        # Core SWF classes & DevRpc verbs exist
        self.assertIn("MTM_SwfRegisterBridge", swf_cs)
        self.assertIn("YesNoPromptOpen", swf_cs)
        self.assertIn("ClearLuaOwnedUi", swf_cs)
        self.assertIn("__mtm_swf_lobby", lobby_cs)
        for verb in ("SWF_UI_STATUS", "SWF_CONFIRM", "SWF_LOAD"):
            self.assertIn(f'"{verb}"', devrpc_cs, f"DevRpc.cs missing {verb}")

        # All 22 mew.ui.swf.* methods bound in LuaEngine.cs and typed in docs/lua_types/mew.lua
        self.assertIn('ui["swf"] = swfTbl;', lua_cs)
        self.assertIn("NativeSwfUi.ClearLuaOwnedUi();", lua_cs)
        self.assertIn("---@class MewUiSwfApi", mew_lua)
        self.assertIn("---@field swf MewUiSwfApi", mew_lua)
        for method in SWF_LUA_METHODS:
            self.assertIn(f'swfTbl["{method}"]', lua_cs, f"LuaEngine.cs missing mew.ui.swf.{method}")
            self.assertIn(f"function MewUiSwfApi.{method}(", mew_lua, f"docs/lua_types/mew.lua missing MewUiSwfApi.{method}")

        # Playtest #5 legibility & Room Chat / PauseMenu Surrender contracts
        self.assertIn("DTB_OUTLINE_RGBA", swf_cs, "NativeSwfUi must suppress auto-white halo on light parchment")
        self.assertIn("GotoAndStopInt(gfx, 0)", swf_cs, "InventoryGridBGBox must stop on 0-indexed frame 0 (frame 1 is RemoveObject)")
        self.assertIn("NAMETAG_CENTER_DX", swf_cs, "NativeSwfUi must horizontally center HouseNametag labels")
        self.assertIn("darkBackdrop: true", swf_cs, "Toasts must use crisp light text on dark charcoal backdrop")
        self.assertIn('case "bottom_right":', swf_cs, "NativeSwfUi must support bottom_right anchor")
        self.assertIn('case "bottom_left":', swf_cs, "NativeSwfUi must support bottom_left anchor")
        self.assertIn("DarkTheme", swf_cs, "NativeSwfUi must support dark theme panels (e.g. Room Chat)")
        self.assertIn('"submitted"', swf_cs, "NativeSwfUi must signal Enter submit on input_text widgets")
        self.assertIn('"open_chat"', lobby_cs, "NativeSwfLobby must expose Chat button (action 'open_chat')")

        menu_cs = _read("src/InGameMenu.cs")
        self.assertIn("ResolvePauseMenuAnchorButton", menu_cs, "InGameMenu must pick lowest visible PauseMenu button")
        self.assertIn('string.Equals(sceneName, "PauseMenu"', menu_cs, "InGameMenu must stack PauseMenu buttons downward cleanly")

    def test_show_confirm_preserves_native_yes_no_prompt_close_and_resume(self) -> None:
        """Regression guard for swf-showconfirm-bug: YesNoPrompt::Open pauses lower scenes
        via Scene+0x4D8=1 and pushes a VirtualMouse cursor stack entry, which are released by
        YesNoPrompt's native onclick (YesNoPrompt::Close -> close-anim finish callback).
        PatchYesNoPromptScene must use TAG_SWF_PASSTHROUGH so native onclick is NOT masked
        and must NEVER short-circuit by calling MarkSceneDestroying(ynpScene) directly on click."""
        menu_cs = _read("src/InGameMenu.cs")
        swf_cs = _read("src/NativeSwfUi.cs")

        # InGameMenu must define pass-through tag and dispatch without masking BTN_ONCLICK_IMPL
        self.assertIn("TAG_SWF_PASSTHROUGH", menu_cs)
        self.assertIn("TryInvokePassThroughButtonById", menu_cs)
        pt_m = re.search(
            r"if\s*\(\s*tagPrefix\s*==\s*TAG_SWF_PASSTHROUGH\s*\)\s*\{([\s\S]*?)return;\s*\}",
            menu_cs,
        )
        self.assertIsNotNone(pt_m, "ButtonClickDetour must handle TAG_SWF_PASSTHROUGH separately")
        assert pt_m is not None
        pt_body = pt_m.group(1)
        self.assertNotIn(
            "*(nint*)(thisBtn + BTN_ONCLICK_IMPL) = 0",
            pt_body,
            "TAG_SWF_PASSTHROUGH must NOT mask native onclick._Impl*",
        )
        self.assertIn("_origButtonClick", pt_body)
        self.assertIn("NativeSwfUi.TryInvokePassThroughButtonById", pt_body)

        # NativeSwfUi must tag YesNoPrompt yes/no buttons with TAG_SWF_PASSTHROUGH and track close/unpause
        self.assertRegex(swf_cs, r"SCENE_PAUSED\s*=\s*0x4D8")
        self.assertIn("TickActiveConfirms()", swf_cs)
        self.assertIn("ResumeYesNoPromptPausedScenes", swf_cs)

        patch_m = re.search(
            r"private static bool PatchYesNoPromptScene\([\s\S]*?\n    \}",
            swf_cs,
        )
        self.assertIsNotNone(patch_m, "PatchYesNoPromptScene not found in NativeSwfUi.cs")
        assert patch_m is not None
        patch_body = patch_m.group(0)
        self.assertIn(
            "InGameMenu.TAG_SWF_PASSTHROUGH",
            patch_body,
            "PatchYesNoPromptScene must use TAG_SWF_PASSTHROUGH on yes/no buttons",
        )
        self.assertNotIn(
            "InGameMenu.TAG_SWF_UI_BASE",
            patch_body,
            "PatchYesNoPromptScene must NOT use masking TAG_SWF_UI_BASE (blocks YesNoPrompt::Close)",
        )
        self.assertNotIn(
            "FireOnce(true); MarkSceneDestroying(ynpScene);",
            patch_body,
            "Yes click must not bypass native YesNoPrompt::Close with raw MarkSceneDestroying",
        )
        self.assertNotIn(
            "FireOnce(false); MarkSceneDestroying(ynpScene);",
            patch_body,
            "No click must not bypass native YesNoPrompt::Close with raw MarkSceneDestroying",
        )


if __name__ == "__main__":
    unittest.main()
