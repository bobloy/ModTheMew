"""Tests for Path A OpenGL wglSwapBuffers + WndProc + Dear ImGui overlay, 73 boot exports, and headless ctypes verification."""

from __future__ import annotations

import json
import os
import re
import subprocess
import sys
import unittest

import pefile

from tests.validators import (
    REPO_ROOT,
    strip_c_csharp_comments_and_strings,
    validate_pure_crlf,
)

OVERLAY_7_EXPORTS = (
    "MTM_OverlayIsAvailable",
    "MTM_OverlayUpsertPanel",
    "MTM_OverlaySetPanelVisible",
    "MTM_OverlayIsPanelVisible",
    "MTM_OverlayRemovePanel",
    "MTM_OverlaySetActionCallback",
    "MTM_OverlayShowToast",
)

EXPECTED_PANEL_LUA_METHODS = frozenset({
    "isAvailable",
    "upsert",
    "show",
    "hide",
    "setVisible",
    "isVisible",
    "remove",
    "onAction",
})

FORBIDDEN_LEGACY_WIN32_UI_RE = re.compile(
    r"\b(WS_OVERLAPPEDWINDOW|CreateWindowEx[AW]?|RegisterClassEx[AW]?|GetAsyncKeyState)\b"
)


def _read_text(rel_path: str) -> str:
    full = os.path.join(REPO_ROOT, *rel_path.split("/"))
    with open(full, "r", encoding="utf-8") as f:
        return f.read()


def _parse_def_exports(def_path: str) -> list[str]:
    exports: list[str] = []
    in_exports = False
    with open(def_path, "r", encoding="utf-8") as f:
        for raw in f:
            line = raw.split(";", 1)[0].strip()
            if not line or line.upper().startswith("LIBRARY"):
                continue
            if line.upper() == "EXPORTS":
                in_exports = True
                continue
            if in_exports:
                exports.append(line.split()[0])
    return exports


def _scan_legacy_win32_ui(source: str, label: str = "<mem>") -> list[str]:
    stripped = strip_c_csharp_comments_and_strings(source)
    hits: list[str] = []
    for m in FORBIDDEN_LEGACY_WIN32_UI_RE.finditer(stripped):
        line_no = stripped.count("\n", 0, m.start()) + 1
        hits.append(f"{label}:{line_no} [{m.group(1)}]")
    return hits


HEADLESS_CTYPES_PROBE = r"""
import ctypes
from ctypes import wintypes
import json
import os
import sys

dll_path = sys.argv[1]
assert os.environ.get("MODTHEMEW_SKIP_AUTO_BOOT") == "1"

user32 = ctypes.windll.user32
my_pid = os.getpid()

EnumWindowsProc = ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)

def list_visible_own_windows():
    found = []
    @EnumWindowsProc
    def cb(hwnd, lparam):
        if user32.IsWindowVisible(hwnd):
            pid = wintypes.DWORD(0)
            user32.GetWindowThreadProcessId(hwnd, ctypes.byref(pid))
            if pid.value == my_pid:
                buf = ctypes.create_unicode_buffer(256)
                user32.GetWindowTextW(hwnd, buf, 256)
                found.append((int(hwnd), buf.value))
        return True
    user32.EnumWindows(cb, 0)
    return found

assert list_visible_own_windows() == [], f"Unexpected pre-existing windows: {list_visible_own_windows()}"

boot = ctypes.CDLL(dll_path)

# Prototypes for all 7 MTM_Overlay* exports
ACTION_CB = ctypes.CFUNCTYPE(None, ctypes.c_char_p, ctypes.c_char_p, ctypes.c_char_p, ctypes.c_void_p)
boot.MTM_OverlayIsAvailable.argtypes = []
boot.MTM_OverlayIsAvailable.restype = ctypes.c_int
boot.MTM_OverlayUpsertPanel.argtypes = [ctypes.c_char_p, ctypes.c_char_p]
boot.MTM_OverlayUpsertPanel.restype = ctypes.c_int
boot.MTM_OverlaySetPanelVisible.argtypes = [ctypes.c_char_p, ctypes.c_int]
boot.MTM_OverlaySetPanelVisible.restype = ctypes.c_int
boot.MTM_OverlayIsPanelVisible.argtypes = [ctypes.c_char_p]
boot.MTM_OverlayIsPanelVisible.restype = ctypes.c_int
boot.MTM_OverlayRemovePanel.argtypes = [ctypes.c_char_p]
boot.MTM_OverlayRemovePanel.restype = ctypes.c_int
boot.MTM_OverlaySetActionCallback.argtypes = [ctypes.c_char_p, ctypes.c_void_p, ctypes.c_void_p]
boot.MTM_OverlaySetActionCallback.restype = ctypes.c_int
boot.MTM_OverlayShowToast.argtypes = [ctypes.c_char_p, ctypes.c_int, ctypes.c_int]
boot.MTM_OverlayShowToast.restype = ctypes.c_int

# Prototypes for MTM_Lobby* and MTM_Ui*
boot.MTM_LobbyStart.argtypes = []
boot.MTM_LobbyStart.restype = ctypes.c_int
boot.MTM_LobbyStop.argtypes = []
boot.MTM_LobbyStop.restype = None
boot.MTM_LobbySetVisible.argtypes = [ctypes.c_int]
boot.MTM_LobbySetVisible.restype = None
boot.MTM_LobbyToggle.argtypes = []
boot.MTM_LobbyToggle.restype = None
boot.MTM_LobbyIsVisible.argtypes = []
boot.MTM_LobbyIsVisible.restype = ctypes.c_int
boot.MTM_LobbyClearRoster.argtypes = []
boot.MTM_LobbyClearRoster.restype = None
boot.MTM_LobbyAddCat.argtypes = [ctypes.c_ulonglong, ctypes.c_char_p]
boot.MTM_LobbyAddCat.restype = None
boot.MTM_LobbySetStatus.argtypes = [ctypes.c_char_p]
boot.MTM_LobbySetStatus.restype = None
boot.MTM_LobbySetBanner.argtypes = [ctypes.c_char_p, ctypes.c_int]
boot.MTM_LobbySetBanner.restype = None
boot.MTM_LobbySetRoomCode.argtypes = [ctypes.c_char_p]
boot.MTM_LobbySetRoomCode.restype = None

boot.MTM_UiStart.argtypes = []
boot.MTM_UiStart.restype = ctypes.c_int
boot.MTM_UiStop.argtypes = []
boot.MTM_UiStop.restype = None
boot.MTM_UiSetStatus.argtypes = [ctypes.c_char_p]
boot.MTM_UiSetStatus.restype = None
boot.MTM_UiAppendLog.argtypes = [ctypes.c_char_p]
boot.MTM_UiAppendLog.restype = None
boot.MTM_UiSetVisible.argtypes = [ctypes.c_int]
boot.MTM_UiSetVisible.restype = None
boot.MTM_UiToggle.argtypes = []
boot.MTM_UiToggle.restype = None
boot.MTM_UiIsVisible.argtypes = []
boot.MTM_UiIsVisible.restype = ctypes.c_int
boot.MTM_UiSetErrorCount.argtypes = [ctypes.c_int]
boot.MTM_UiSetErrorCount.restype = None
boot.MTM_UiScriptSetVisible.argtypes = [ctypes.c_int]
boot.MTM_UiScriptSetVisible.restype = None
boot.MTM_UiScriptToggle.argtypes = []
boot.MTM_UiScriptToggle.restype = None

# 1. Headless OpenGL context must report unavailable (0)
assert boot.MTM_OverlayIsAvailable() == 0

# 2. Upsert "mp_victory" panel with full contract widgets
victory_spec = {
    "title": "",
    "anchor": "top_center",
    "width": 524,
    "height": 172,
    "visible": True,
    "draggable": False,
    "closable": False,
    "titleBar": False,
    "dimBackground": False,
    "accentKind": 1,
    "widgets": [
        {"type": "heading", "id": "headline", "text": "VICTORY! \u2014 PLAYER 1 WINS!"},
        {"type": "text", "id": "subtitle", "align": "center", "text": "Round 4 | Arena: four_pillars"},
        {"type": "text", "id": "hint", "align": "center", "muted": True, "text": "Click Rematch to play again."},
        {"type": "separator"},
        {
            "type": "row",
            "children": [
                {"type": "button", "id": "rematch", "label": "Rematch", "enabled": True, "accent": True},
                {"type": "button", "id": "lobby", "label": "F9 Lobby", "enabled": True},
                {"type": "button", "id": "leave", "label": "Leave VS", "enabled": True},
                {"type": "button", "id": "close", "label": "Close", "enabled": True},
            ],
        },
    ],
}
assert boot.MTM_OverlayUpsertPanel(b"mp_victory", json.dumps(victory_spec).encode("utf-8")) == 0
assert boot.MTM_OverlayIsPanelVisible(b"mp_victory") == 1

# 3. Hide -> verify invisible -> re-show via upsert with visible:true
assert boot.MTM_OverlaySetPanelVisible(b"mp_victory", 0) == 0
assert boot.MTM_OverlayIsPanelVisible(b"mp_victory") == 0
assert boot.MTM_OverlayUpsertPanel(b"mp_victory", b'{"visible":true}') == 0
assert boot.MTM_OverlayIsPanelVisible(b"mp_victory") == 1

# 4. Action callback registration & detach
@ACTION_CB
def dummy_cb(panel_id, widget_id, payload_json, user_data):
    pass

cb_ptr = ctypes.cast(dummy_cb, ctypes.c_void_p)
assert boot.MTM_OverlaySetActionCallback(b"mp_victory", cb_ptr, None) == 0
assert boot.MTM_OverlaySetActionCallback(b"mp_victory", None, None) == 0

# 5. Exercise optional form widgets (progress, input_text, combo, list, checkbox)
form_spec = {
    "title": "Raid Boss",
    "anchor": "top_right",
    "visible": True,
    "accentKind": 3,
    "widgets": [
        {"type": "progress", "id": "boss_hp", "fraction": 0.65, "overlayText": "650 / 1000"},
        {"type": "input_text", "id": "roomCode", "label": "Room", "value": "HYA7", "maxLen": 16},
        {"type": "combo", "id": "arena", "label": "Arena", "items": ["open_pit", "four_pillars"], "selectedIndex": 1},
        {"type": "list", "id": "roster", "label": "Cats", "items": ["Whiskers", "Mittens"], "selectedIndex": 0, "height": 80},
        {"type": "checkbox", "id": "ready", "label": "Ready", "checked": True},
    ],
}
assert boot.MTM_OverlayUpsertPanel(b"raid_hud", json.dumps(form_spec).encode("utf-8")) == 0
assert boot.MTM_OverlayIsPanelVisible(b"raid_hud") == 1
assert boot.MTM_OverlayRemovePanel(b"raid_hud") == 0
assert boot.MTM_OverlayIsPanelVisible(b"raid_hud") == 0

# 6. Remove mp_victory & check error codes
assert boot.MTM_OverlayRemovePanel(b"mp_victory") == 0
assert boot.MTM_OverlayIsPanelVisible(b"mp_victory") == 0
assert boot.MTM_OverlayRemovePanel(b"mp_victory") == -7
assert boot.MTM_OverlaySetPanelVisible(b"mp_victory", 1) == -7
assert boot.MTM_OverlayUpsertPanel(b"", b"{}") == -1
assert boot.MTM_OverlayUpsertPanel(b"bad", b"not-json") == -1
assert boot.MTM_OverlayShowToast(b"", 1000, 0) == -1
assert boot.MTM_OverlayShowToast(b"Headless Toast", 2500, 3) == 0

# 7. Exercise MTM_Lobby* and MTM_Ui* without spawning any external Win32 window
assert boot.MTM_LobbyStart() == 1
boot.MTM_LobbyClearRoster()
boot.MTM_LobbyAddCat(101, b"Sir Whiskers [Fighter Lv7]")
boot.MTM_LobbySetStatus(b"Ready")
boot.MTM_LobbySetBanner(b"P1 VICTORY", 1)
boot.MTM_LobbySetRoomCode(b"ABCD")
boot.MTM_LobbySetVisible(1)
assert boot.MTM_LobbyIsVisible() == 1
boot.MTM_LobbyToggle()
assert boot.MTM_LobbyIsVisible() == 0
boot.MTM_LobbyStop()

assert boot.MTM_UiStart() == 1
boot.MTM_UiSetStatus(b"ModTheMew Ready")
boot.MTM_UiAppendLog(b"Test log line")
boot.MTM_UiSetErrorCount(0)
boot.MTM_UiSetVisible(1)
assert boot.MTM_UiIsVisible() == 1
boot.MTM_UiScriptSetVisible(1)
boot.MTM_UiScriptToggle()
boot.MTM_UiToggle()
assert boot.MTM_UiIsVisible() == 0
boot.MTM_UiStop()

# 8. Assert ZERO visible Win32 windows were spawned by any overlay/HUD/Lobby export
assert list_visible_own_windows() == [], f"External OS window(s) created: {list_visible_own_windows()}"
print("HEADLESS_CTYPES_OK")
"""


class TestOverlayImgui(unittest.TestCase):
    def test_7_overlay_exports_in_header_def_and_pe_with_zero_version_dll(self) -> None:
        api_h = _read_text("include/modthemew_api.h")
        boot_def_path = os.path.join(REPO_ROOT, "src", "boot", "modthemew_boot.def")
        boot_dll_path = os.path.join(REPO_ROOT, "src", "boot", "ModTheMewBoot.dll")

        self.assertTrue(os.path.isfile(boot_def_path), f"Missing {boot_def_path}")
        self.assertTrue(os.path.isfile(boot_dll_path), f"Missing {boot_dll_path}")

        self.assertIn("MTM_OverlayActionCallbackFn", api_h)
        for macro in (
            "MTM_OVERLAY_ACCENT_NONE",
            "MTM_OVERLAY_ACCENT_GOLD",
            "MTM_OVERLAY_ACCENT_CRIMSON",
            "MTM_OVERLAY_ACCENT_BLUE",
            "MTM_TOAST_INFO",
            "MTM_TOAST_ERROR",
            "MTM_TOAST_SUCCESS",
            "MTM_TOAST_ACCENT",
        ):
            self.assertIn(macro, api_h, f"Missing {macro} in include/modthemew_api.h")

        def_exports = _parse_def_exports(boot_def_path)
        self.assertEqual(len(def_exports), 79, f"Expected 79 exports in modthemew_boot.def, got {len(def_exports)}")

        pe = pefile.PE(boot_dll_path, fast_load=True)
        try:
            pe.parse_data_directories(
                directories=[
                    pefile.DIRECTORY_ENTRY["IMAGE_DIRECTORY_ENTRY_EXPORT"],
                    pefile.DIRECTORY_ENTRY["IMAGE_DIRECTORY_ENTRY_IMPORT"],
                    pefile.DIRECTORY_ENTRY["IMAGE_DIRECTORY_ENTRY_DELAY_IMPORT"],
                ]
            )
            pe_exports = {
                sym.name.decode("ascii")
                for sym in pe.DIRECTORY_ENTRY_EXPORT.symbols
                if sym.name
            }
            imports = {
                entry.dll.decode("ascii", errors="replace").lower()
                for entry in getattr(pe, "DIRECTORY_ENTRY_IMPORT", [])
                if entry.dll
            }
            delay_imports = {
                entry.dll.decode("ascii", errors="replace").lower()
                for entry in getattr(pe, "DIRECTORY_ENTRY_DELAY_IMPORT", [])
                if entry.dll
            }
        finally:
            pe.close()

        self.assertEqual(len(pe_exports), 79, f"Expected 79 PE exports in ModTheMewBoot.dll, got {len(pe_exports)}")
        self.assertEqual(pe_exports, set(def_exports))
        self.assertNotIn("version.dll", imports | delay_imports, "ModTheMewBoot.dll must never import version.dll")
        self.assertIn("opengl32.dll", imports, "ModTheMewBoot.dll must import OPENGL32.dll for Path A overlay")

        for sym in OVERLAY_7_EXPORTS:
            self.assertIn(sym, api_h, f"Missing {sym} in include/modthemew_api.h")
            self.assertIn(f'GetProcAddress(hBoot, "{sym}")', api_h, f"Missing inline wrapper for {sym} in include/modthemew_api.h")
            self.assertIn(sym, def_exports, f"Missing {sym} in src/boot/modthemew_boot.def")
            self.assertIn(sym, pe_exports, f"Missing {sym} in ModTheMewBoot.dll PE export table")

    def test_vendored_imgui_mit_license_and_clean_tree(self) -> None:
        imgui_dir = os.path.join(REPO_ROOT, "src", "imgui")
        license_path = os.path.join(imgui_dir, "LICENSE.txt")
        self.assertTrue(os.path.isfile(license_path), f"Missing {license_path}")

        license_txt = _read_text("src/imgui/LICENSE.txt")
        self.assertIn("The MIT License (MIT)", license_txt)
        self.assertIn("Omar Cornut", license_txt)

        for rel in (
            "imgui.h",
            "imgui.cpp",
            "imgui_draw.cpp",
            "imgui_tables.cpp",
            "imgui_widgets.cpp",
            "imgui_internal.h",
            "imconfig.h",
            "backends/imgui_impl_win32.h",
            "backends/imgui_impl_win32.cpp",
            "backends/imgui_impl_opengl3.h",
            "backends/imgui_impl_opengl3.cpp",
            "backends/imgui_impl_opengl3_loader.h",
        ):
            full = os.path.join(imgui_dir, *rel.split("/"))
            self.assertTrue(os.path.isfile(full), f"Missing vendored ImGui file: src/imgui/{rel}")

        self.assertFalse(os.path.exists(os.path.join(imgui_dir, "examples")), "Do not vendor ImGui examples/")
        self.assertFalse(os.path.exists(os.path.join(imgui_dir, "misc")), "Do not vendor ImGui misc/")

    def test_hud_and_lobby_no_external_win32_windows_or_global_key_polling(self) -> None:
        for rel in ("src/boot/modthemew_hud.c", "src/boot/modthemew_lobby.c"):
            src = _read_text(rel)
            hits = _scan_legacy_win32_ui(src, label=rel)
            self.assertEqual(
                hits,
                [],
                f"Legacy external Win32 window / global hotkey polling detected in {rel}: {hits}",
            )

        # Negative self-test: ensure scanner catches synthetic violations while ignoring comments
        clean_code = "// Previously used WS_OVERLAPPEDWINDOW and GetAsyncKeyState(VK_F8)\nint ok = 1;\n"
        self.assertEqual(_scan_legacy_win32_ui(clean_code, "clean.c"), [])
        bad_code = "HWND h = CreateWindowExW(0, L\"X\", L\"Y\", WS_OVERLAPPEDWINDOW, 0,0,1,1,0,0,0,0);\nif (GetAsyncKeyState(VK_F8)) {}\n"
        self.assertEqual(len(_scan_legacy_win32_ui(bad_code, "bad.c")), 3)

    def test_overlay_cpp_gl_state_save_restore_and_wndproc_input_isolation(self) -> None:
        overlay_cpp = _read_text("src/boot/modthemew_overlay.cpp")
        stripped = strip_c_csharp_comments_and_strings(overlay_cpp)

        # Hooks opengl32.dll!wglSwapBuffers (never gdi32!SwapBuffers)
        self.assertIn('"wglSwapBuffers"', overlay_cpp)
        self.assertIn('"opengl32.dll"', overlay_cpp)
        self.assertNotIn('"gdi32.dll"', overlay_cpp)

        # Saves & restores OpenGL FBO, viewport, scissor, SRGB, and PBO state
        for token in (
            "GL_DRAW_FRAMEBUFFER_BINDING",
            "GL_READ_FRAMEBUFFER_BINDING",
            "GL_VIEWPORT",
            "GL_SCISSOR_BOX",
            "GL_SCISSOR_TEST",
            "GL_FRAMEBUFFER_SRGB",
            "GL_PIXEL_UNPACK_BUFFER_BINDING",
            "GL_DRAW_FRAMEBUFFER",
            "GL_READ_FRAMEBUFFER",
            "glViewport(",
            "glScissor(",
            "glEnable(GL_FRAMEBUFFER_SRGB)",
            "glDisable(GL_FRAMEBUFFER_SRGB)",
            "GL_PIXEL_UNPACK_BUFFER",
        ):
            self.assertIn(token, stripped, f"src/boot/modthemew_overlay.cpp missing GL state guard token '{token}'")

        # Ordering: GL restore happens AFTER ImGui_ImplOpenGL3_RenderDrawData and BEFORE o_wglSwapBuffers
        idx_render = stripped.find("ImGui_ImplOpenGL3_RenderDrawData(")
        idx_restore_fbo = stripped.find("pfn_glBindFramebuffer(GL_DRAW_FRAMEBUFFER", idx_render)
        idx_orig_swap = stripped.find("BOOL result = o_wglSwapBuffers(hDc);", idx_restore_fbo)
        idx_dispatch = stripped.find("DispatchPendingPanelActions(", idx_orig_swap)
        self.assertGreater(idx_render, 0)
        self.assertGreater(idx_restore_fbo, idx_render, "FBO restore must occur after ImGui draw")
        self.assertGreater(idx_orig_swap, idx_restore_fbo, "Original wglSwapBuffers must occur after GL state restore")
        self.assertGreater(idx_dispatch, idx_orig_swap, "Panel callbacks must dispatch outside locks after render/swap")

        # Per-window WndProc subclassing + WantCaptureMouse/WantCaptureKeyboard input isolation
        for token in (
            "GWLP_WNDPROC",
            "ImGui_ImplWin32_WndProcHandler",
            "io.WantCaptureMouse",
            "io.WantCaptureKeyboard",
            "g_wantCaptureMouse",
            "g_wantCaptureKeyboard",
            "VK_F8",
            "VK_F9",
            "WM_LBUTTONDOWN",
            "WM_MOUSEWHEEL",
            "WM_KEYDOWN",
            "WM_CHAR",
        ):
            self.assertIn(token, stripped, f"src/boot/modthemew_overlay.cpp missing WndProc/input isolation token '{token}'")

        # Zero global GetAsyncKeyState polling in overlay.cpp too
        self.assertNotIn("GetAsyncKeyState", stripped)

        # Init-order guard: InitThread in modthemew_boot.c must NOT call MTM_OverlayEnsureHookInstalled()
        # before init() (ModTheMew_Init), otherwise Hooker.Init()'s MH_Initialize() sees MH_ERROR_ALREADY_INITIALIZED.
        boot_c_stripped = strip_c_csharp_comments_and_strings(_read_text("src/boot/modthemew_boot.c"))
        idx_notify = boot_c_stripped.find("void __cdecl MTM_NotifyCoreReady(void)")
        idx_init_thread = boot_c_stripped.find("static DWORD WINAPI InitThread(LPVOID param)")
        self.assertGreater(idx_notify, 0)
        self.assertGreater(idx_init_thread, idx_notify)
        notify_slice = boot_c_stripped[idx_notify:idx_init_thread]
        self.assertIn("MTM_OverlayEnsureHookInstalled();", notify_slice)
        init_thread_slice = boot_c_stripped[idx_init_thread:]
        idx_core_init = init_thread_slice.find("init();")
        self.assertGreater(idx_core_init, 0)
        self.assertNotIn(
            "MTM_OverlayEnsureHookInstalled",
            init_thread_slice[:idx_core_init],
            "InitThread must not call MTM_OverlayEnsureHookInstalled() before ModTheMew_Init()",
        )

    def test_headless_ctypes_overlay_lobby_and_hud_zero_external_windows(self) -> None:
        boot_dll = os.path.join(REPO_ROOT, "src", "boot", "ModTheMewBoot.dll")
        self.assertTrue(os.path.isfile(boot_dll), f"Missing built {boot_dll}")

        env = os.environ.copy()
        env["MODTHEMEW_SKIP_AUTO_BOOT"] = "1"
        proc = subprocess.run(
            [sys.executable, "-c", HEADLESS_CTYPES_PROBE, boot_dll],
            cwd=REPO_ROOT,
            env=env,
            capture_output=True,
            text=True,
            timeout=15,
        )
        self.assertEqual(
            proc.returncode,
            0,
            f"Headless ctypes ModTheMewBoot.dll probe failed (rc={proc.returncode}):\n"
            f"STDOUT:\n{proc.stdout}\nSTDERR:\n{proc.stderr}",
        )
        self.assertIn("HEADLESS_CTYPES_OK", proc.stdout)

    def test_lua_overlay_panel_api_devrpc_and_crlf(self) -> None:
        lua_cs = _read_text("src/LuaEngine.cs")
        mew_lua = _read_text("docs/lua_types/mew.lua")
        devrpc_cs = _read_text("src/DevRpc.cs")

        # mew.ui.overlayAvailable in LuaEngine.cs and docs/lua_types/mew.lua
        self.assertIn('ui["overlayAvailable"]', lua_cs)
        self.assertRegex(mew_lua, re.compile(r"^function\s+MewUiApi\.overlayAvailable\s*\(", re.MULTILINE))
        self.assertIn("HudBridge.OverlayClearLuaPanels();", lua_cs)

        # mew.ui.panel exact 1-to-1 parity between LuaEngine.cs and docs/lua_types/mew.lua
        m_var = re.search(r'ui\["panel"\]\s*=\s*(\w+)\s*;', lua_cs)
        self.assertIsNotNone(m_var, 'src/LuaEngine.cs missing ui["panel"] subtable')
        panel_var = m_var.group(1)
        bound_cs = set(re.findall(rf'\b{re.escape(panel_var)}\["([A-Za-z0-9_]+)"\]\s*=', lua_cs))
        doc_lua = set(re.findall(r"^function\s+MewOverlayPanelApi\.([A-Za-z0-9_]+)\s*\(", mew_lua, re.MULTILINE))
        self.assertEqual(bound_cs, EXPECTED_PANEL_LUA_METHODS)
        self.assertEqual(doc_lua, EXPECTED_PANEL_LUA_METHODS)
        self.assertRegex(mew_lua, r"---@field\s+panel\s+MewOverlayPanelApi\b")

        # DevRpc OVERLAY_STATUS & OVERLAY_PANEL + STATUS overlayAvailable
        self.assertIn('"OVERLAY_STATUS"', devrpc_cs)
        self.assertIn('"OVERLAY_PANEL"', devrpc_cs)
        self.assertIn('\\"overlayAvailable\\"', devrpc_cs)

        # Pure CRLF check on this test module and boot overlay sources
        for rel in (
            "tests/test_overlay_imgui.py",
            "tests/test_abi_v3_and_core_split.py",
            "tests/test_hooks_and_static_guards.py",
            "tools/verify_v12_readiness.py",
            "tools/package_release.py",
            "src/boot/modthemew_overlay.h",
            "src/boot/modthemew_overlay.cpp",
            "src/boot/modthemew_hud.c",
            "src/boot/modthemew_lobby.c",
            "src/boot/modthemew_boot.def",
        ):
            full = os.path.join(REPO_ROOT, *rel.split("/"))
            with open(full, "rb") as fb:
                validate_pure_crlf(fb.read(), label=rel)

        spec_full = os.path.join(REPO_ROOT, "docs", "mp_extraction_spec.md")
        if os.path.isfile(spec_full):
            with open(spec_full, "rb") as fb:
                validate_pure_crlf(fb.read(), label="docs/mp_extraction_spec.md")


if __name__ == "__main__":
    unittest.main()
