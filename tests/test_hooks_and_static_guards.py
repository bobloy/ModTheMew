"""Tests for 143-target `hook_database.json`, documented AOB signatures, 79 PE exports, `.bat` CRLF, and zero hardcoded RVAs."""

from __future__ import annotations

import copy
import glob
import io
import json
import os
import re
import socket
import struct
import subprocess
import sys
import threading
import time
import unittest
import zlib
from contextlib import redirect_stdout

import pefile

from tests.validators import (
    REPO_ROOT,
    scan_hardcoded_rvas_in_code,
    strip_c_csharp_comments_and_strings,
    validate_hook_database,
    validate_pure_crlf,
)

import ghidra_relocate  # loaded via TOOLS_DIR in tests.validators
import mew_ctl  # loaded via TOOLS_DIR in tests.validators
import run_live_tests  # loaded via TOOLS_DIR in tests.validators

EXPECTED_73_BOOT_EXPORTS = [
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
]

EXPECTED_66_BOOT_EXPORTS = EXPECTED_73_BOOT_EXPORTS
EXPECTED_55_BOOT_EXPORTS = EXPECTED_73_BOOT_EXPORTS
EXPECTED_51_BOOT_EXPORTS = EXPECTED_73_BOOT_EXPORTS


def _read_pe_export_names(dll_path: str) -> set[str]:
    last_err: Exception | None = None
    for _ in range(5):
        try:
            pe = pefile.PE(dll_path, fast_load=True)
            try:
                pe.parse_data_directories(directories=[pefile.DIRECTORY_ENTRY["IMAGE_DIRECTORY_ENTRY_EXPORT"]])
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


class TestHookDatabaseAndStaticGuards(unittest.TestCase):
    def test_live_hook_database_124_targets_and_unique_rvas(self) -> None:
        db_path = os.path.join(REPO_ROOT, "hook_database.json")
        self.assertTrue(os.path.isfile(db_path), f"Missing {db_path}")
        with open(db_path, "r", encoding="utf-8") as f:
            db = json.load(f)

        validate_hook_database(db, min_targets=143)
        self.assertGreaterEqual(len(db["hooks"]), 143)
        for must_exist in (
            "BeginTurn",
            "EndTurn",
            "AbilityTrigger",
            "EnqueueAction",
            "TurnControlNextTurn",
            "PlayerBrainRequestAction",
            "SlotUpdateDynamicValue",
            "BrainUpdateDecision",
            "CharacterReceiveDamagePassives",
            "ApplyStatus",
            "StatusRemoveStacks",
            "CharacterDie",
            "LevelGameEndingCleanup",
            "TacticsObjectSafeDestroy",
            "ComponentDestroy",
            "AbilityUiBuild",
            "CombatMenuUpdate",
            "HousePassDay",
            "GonResourceCombinedDecode",
            "ApplicationLoadSwf",
            "MewDirectorInit",
            "MainMenuInit",
            "PauseMenuSetupMainSidebar",
            "DirectorSuspendScene",
            "DirectorResumeScene",
            "DirectorDestroyScene",
            "SceneCreateTacticsTest",
            "DefineSpriteCreateDisplayObject",
            "DisplayObjectContainerAddChild",
            "SceneCreateButtonBare",
            "ButtonFixLabel",
            "ButtonManagerGenerateNav",
            "SceneCreateRenderCore",
            "SceneCreateCamera",
            "SceneCreateRendererEmpty",
            "RendererInit",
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
            "BrainDrawAbilityAOE",
            "DirectorUpdate",
            "SceneUnlockedUpdate",
            "TurnOrderPortraitUpdate",
        ):
            self.assertIn(must_exist, db["hooks"])

    def test_re_phase5_phase6_documented_aobs_unique(self) -> None:
        doc_path = os.path.join(REPO_ROOT, "docs", "re_phase5_phase6_targets.md")
        self.assertTrue(os.path.isfile(doc_path), f"Missing {doc_path}")
        entries = ghidra_relocate.parse_markdown_targets(doc_path)
        self.assertEqual(len(entries), 54, f"Expected 54 documented AOB rows, got {len(entries)}")

        # docs/re_phase5_phase6_targets.md records the v1.1.21239 baseline table; locate v1.1 exe
        # (including side-by-side Mewgenics-v1.1 backup when main Steam install is v1.2+).
        v11_candidates: list[str] = []
        default_exe = ghidra_relocate.find_default_exe()
        if default_exe:
            v11_candidates.append(default_exe)
            parent = os.path.dirname(os.path.dirname(default_exe))
            v11_candidates.append(os.path.join(parent, "Mewgenics-v1.1", "Mewgenics.exe"))
        v11_candidates.append(r"C:\Program Files (x86)\Steam\steamapps\common\Mewgenics-v1.1\Mewgenics.exe")

        v11_analyzer = None
        seen_paths: set[str] = set()
        for cand in v11_candidates:
            if not cand:
                continue
            norm = os.path.normcase(os.path.abspath(cand))
            if norm in seen_paths or not os.path.isfile(cand):
                continue
            seen_paths.add(norm)
            an = ghidra_relocate.BinaryAnalyzer(cand)
            if an.sha256 == ghidra_relocate.V11_BUILD_SHA256:
                v11_analyzer = an
                break

        if v11_analyzer is not None:
            for key, expected_rva, aob in entries:
                hits = v11_analyzer.scan_signature(aob, max_hits=3)
                self.assertEqual(
                    len(hits),
                    1,
                    f"Documented v1.1 AOB for '{key}' matched {len(hits)} site(s): {[hex(h) for h in hits]}",
                )
                self.assertEqual(hits[0], expected_rva, f"RVA mismatch on '{key}'")
                self.assertTrue(
                    v11_analyzer.looks_like_fn_start(v11_analyzer.text, hits[0] - v11_analyzer.text_va),
                    f"Prologue check failed for '{key}' @ 0x{hits[0]:X}",
                )

    def test_boot_dll_73_exports_and_sample_plugins_mtm_plugin_init(self) -> None:
        boot_dll = os.path.join(REPO_ROOT, "src", "boot", "ModTheMewBoot.dll")
        self.assertTrue(os.path.isfile(boot_dll), f"Missing {boot_dll}")
        boot_exports = _read_pe_export_names(boot_dll)
        self.assertEqual(len(EXPECTED_73_BOOT_EXPORTS), 79)
        missing_boot = sorted(set(EXPECTED_73_BOOT_EXPORTS) - boot_exports)
        self.assertEqual(
            missing_boot,
            [],
            f"ModTheMewBoot.dll missing expected C-ABI v3 + Overlay + SWF exports: {missing_boot}",
        )
        self.assertEqual(len(boot_exports), 79)

        sample_c_dll = os.path.join(REPO_ROOT, "samples", "native_plugin_c", "sample_plugin.dll")
        self.assertTrue(os.path.isfile(sample_c_dll), f"Missing {sample_c_dll}")
        self.assertIn("MTM_PluginInit", _read_pe_export_names(sample_c_dll))

        sample_cs_dll = os.path.join(REPO_ROOT, "samples", "native_plugin_csharp", "SamplePluginCSharp.dll")
        self.assertTrue(os.path.isfile(sample_cs_dll), f"Missing {sample_cs_dll}")
        self.assertIn("MTM_PluginInit", _read_pe_export_names(sample_cs_dll))

    def test_negative_hook_database_mutations_rejected(self) -> None:
        db_path = os.path.join(REPO_ROOT, "hook_database.json")
        with open(db_path, "r", encoding="utf-8") as f:
            base = json.load(f)

        # Empty SHA256
        bad_sha = copy.deepcopy(base)
        bad_sha["sha256"] = ""
        with self.assertRaisesRegex(ValueError, "sha256"):
            validate_hook_database(bad_sha)

        # Unresolved hook (`ok: false`)
        bad_ok = copy.deepcopy(base)
        bad_ok["hooks"]["BeginTurn"]["ok"] = False
        with self.assertRaisesRegex(ValueError, "BeginTurn"):
            validate_hook_database(bad_ok)

        # Duplicate RVA collision across two targets
        dup_rva = copy.deepcopy(base)
        dup_rva["hooks"]["EndTurn"]["rva"] = dup_rva["hooks"]["BeginTurn"]["rva"]
        dup_rva["hooks"]["EndTurn"]["va"] = dup_rva["hooks"]["BeginTurn"]["va"]
        with self.assertRaisesRegex(ValueError, "Duplicate RVA"):
            validate_hook_database(dup_rva)

        # VA != image_base + RVA
        bad_va = copy.deepcopy(base)
        bad_va["hooks"]["BeginTurn"]["va"] = "0x140FFFFFF"
        with self.assertRaisesRegex(ValueError, "image_base \\+ RVA"):
            validate_hook_database(bad_va)

        # Fewer than 143 targets
        too_few = copy.deepcopy(base)
        only_two = {k: too_few["hooks"][k] for k in ("BeginTurn", "EndTurn")}
        too_few["hooks"] = only_two
        too_few["total"] = 2
        too_few["passed"] = 2
        with self.assertRaisesRegex(ValueError, "Expected total >= 143"):
            validate_hook_database(too_few, min_targets=143)

    def test_batch_files_have_pure_crlf_line_endings(self) -> None:
        required_bats = [
            os.path.join(REPO_ROOT, "src", "deploy.bat"),
            os.path.join(REPO_ROOT, "src", "boot", "build.bat"),
            os.path.join(REPO_ROOT, "samples", "native_plugin_c", "build.bat"),
            os.path.join(REPO_ROOT, "samples", "native_plugin_csharp", "build.bat"),
        ]
        for bat_path in required_bats:
            self.assertTrue(os.path.isfile(bat_path), f"Missing batch file: {bat_path}")
            with open(bat_path, "rb") as f:
                raw = f.read()
            crlf_lines = validate_pure_crlf(raw, label=os.path.relpath(bat_path, REPO_ROOT))
            self.assertGreater(crlf_lines, 5)

    def test_negative_crlf_validator_catches_bare_lf_and_cr(self) -> None:
        self.assertEqual(validate_pure_crlf(b"@echo off\r\nexit /b 0\r\n"), 2)

        with self.assertRaisesRegex(ValueError, "bare LF"):
            validate_pure_crlf(b"@echo off\nexit /b 0\n", label="lf_only.bat")

        with self.assertRaisesRegex(ValueError, "bare LF"):
            validate_pure_crlf(b"@echo off\r\necho oops\nexit /b 0\r\n", label="mixed.bat")

        with self.assertRaisesRegex(ValueError, "bare CR"):
            validate_pure_crlf(b"@echo off\rexit /b 0\r\n", label="bare_cr.bat")

        with self.assertRaisesRegex(ValueError, "empty"):
            validate_pure_crlf(b"", label="empty.bat")

    def test_src_contains_zero_hardcoded_march_2026_rvas(self) -> None:
        src_root = os.path.join(REPO_ROOT, "src")
        self.assertTrue(os.path.isdir(src_root), f"Missing {src_root}")

        cs_files = sorted(glob.glob(os.path.join(src_root, "**", "*.cs"), recursive=True))
        c_files = sorted(
            glob.glob(os.path.join(src_root, "boot", "*.c"))
            + glob.glob(os.path.join(src_root, "boot", "*.h"))
        )
        source_files = [
            p for p in (cs_files + c_files)
            if f"{os.sep}obj{os.sep}" not in p and f"{os.sep}bin{os.sep}" not in p
        ]
        self.assertGreaterEqual(len(source_files), 25, "Expected at least 25 C#/C source files in src/")

        known_present_hits = 0
        all_violations: list[str] = []
        for path in source_files:
            with open(path, "r", encoding="utf-8") as f:
                code = f.read()
            stripped = strip_c_csharp_comments_and_strings(code)
            if "GameResolver" in stripped or "Hooker.Hook" in stripped:
                known_present_hits += 1
            rel = os.path.relpath(path, REPO_ROOT)
            all_violations.extend(scan_hardcoded_rvas_in_code(code, filename=rel))

        self.assertGreaterEqual(
            known_present_hits,
            5,
            "Sanity check failed: stripped C# code did not hit known GameResolver/Hooker symbols",
        )
        self.assertEqual(
            all_violations,
            [],
            "Hardcoded RVA hook installs detected in src/:\n  " + "\n  ".join(all_violations),
        )

    def test_negative_hardcoded_rva_guard_catches_code_and_ignores_comments(self) -> None:
        clean_sample = '''
        // Old March 2026 RVA 0x10DCD0 at 0x14010DCD0 was retired.
        /* Another comment mentioning _gameBase + 0x8DE9F0 */
        ModTheMewCore.Log("Retired March 2026 SDK RVA 0x10DCD0");
        nint listPtr = *(nint*)(turnControl + 0x1F90);
        var fn = GameResolver.Get("BeginTurn");
        Hooker.Hook(fn.Addr, detour);
        '''
        self.assertEqual(scan_hardcoded_rvas_in_code(clean_sample, "Clean.cs"), [])

        bad1 = 'nint target = _gameBase + 0x10DCD0;\nHooker.Hook(target, detour);'
        self.assertGreaterEqual(len(scan_hardcoded_rvas_in_code(bad1, "Bad1.cs")), 1)

        bad2 = 'TryHookGeneric("TurnStart", 0x8DE9F0, &Detour);'
        self.assertGreaterEqual(len(scan_hardcoded_rvas_in_code(bad2, "Bad2.cs")), 1)

        bad3 = 'nint fn = (nint)0x14010A9B0;'
        self.assertGreaterEqual(len(scan_hardcoded_rvas_in_code(bad3, "Bad3.cs")), 1)

        bad4 = 'Log($"addr={Hooker.Hook(gameBase + 0x1F2C00, detour)}");'
        self.assertGreaterEqual(len(scan_hardcoded_rvas_in_code(bad4, "Bad4.cs")), 1)

    def test_mew_ctl_core_subcommands_and_multiline_eval(self) -> None:
        received_requests: list[dict] = []
        srv = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
        srv.bind(("127.0.0.1", 0))
        srv.listen(16)
        port = srv.getsockname()[1]
        stop_flag = False

        def _mock_rpc_server() -> None:
            while not stop_flag:
                try:
                    conn, _ = srv.accept()
                except OSError:
                    break
                with conn:
                    line = b""
                    while not line.endswith(b"\n"):
                        chunk = conn.recv(4096)
                        if not chunk:
                            break
                        line += chunk
                    txt = line.decode("utf-8").strip()
                    if not txt:
                        continue
                    req = json.loads(txt) if txt.startswith("{") else {"raw": txt}
                    received_requests.append(req)
                    conn.sendall(b'{"ok":true}\n')

        t = threading.Thread(target=_mock_rpc_server, daemon=True)
        t.start()
        try:
            cli_cases = [
                (["--port", str(port), "--raw", "ping"], {"raw": "PING"}),
                (["--port", str(port), "--raw", "status"], {"raw": "STATUS"}),
                (["--port", str(port), "--raw", "buttons"], {"raw": "BUTTONS"}),
                (["--port", str(port), "--raw", "click", "End", "Day"], {"cmd": "click", "button": "End Day"}),
                (["--port", str(port), "--raw", "script-editor", "show"], {"cmd": "script_editor", "visible": True}),
                (["--port", str(port), "--raw", "script-editor", "hide"], {"cmd": "script_editor", "visible": False}),
                (["--port", str(port), "--raw", "log", "25"], {"cmd": "log", "count": 25}),
                (
                    ["--port", str(port), "--raw", "rpc", "custom_plugin_op", "--json", '{"flag":true}'],
                    {"cmd": "custom_plugin_op", "flag": True},
                ),
            ]
            for argv, expected_json in cli_cases:
                buf = io.StringIO()
                with redirect_stdout(buf):
                    rc = mew_ctl.main(argv)
                self.assertEqual(rc, 0)
                self.assertEqual(received_requests[-1], expected_json)

            # Verify multi-line Lua eval preserves real '\n' across single-line JSON RPC framing
            multiline = "-- comment line\nlocal x = 21\nreturn tostring(x * 2)"
            resp = mew_ctl.rpc_json("eval", {"code": multiline}, port=port)
            self.assertTrue(resp["ok"])
            self.assertEqual(received_requests[-1], {"cmd": "eval", "code": multiline})
            self.assertIn("\n", received_requests[-1]["code"])
        finally:
            stop_flag = True
            srv.close()
            t.join(timeout=2.0)

        # Verify lean run_live_tests module exposes core framework helpers without MP relay dependencies
        self.assertTrue(callable(run_live_tests.sync_repo_lua_mods))
        self.assertTrue(callable(run_live_tests.stage_sample_plugins))
        self.assertFalse(hasattr(run_live_tests, "EphemeralLocalRelay"))

    def test_hook_install_publishes_trampoline_before_enable_no_null_orig_race(self) -> None:
        # 1. Static ordering invariant in ModTheMewBoot.dll (InstallHookInternal) and Hooker.cs
        boot_c = os.path.join(REPO_ROOT, "src", "boot", "modthemew_boot.c")
        with open(boot_c, "r", encoding="utf-8") as f:
            boot_src = f.read()
        fn_match = re.search(
            r"static int InstallHookInternal\b.*?\n\}",
            boot_src,
            flags=re.DOTALL,
        )
        self.assertIsNotNone(fn_match, "InstallHookInternal not found in modthemew_boot.c")
        fn_body = fn_match.group(0)
        pub_idx = fn_body.find("InterlockedExchangePointer(origOut, tramp)")
        enable_idx = fn_body.find("EnableTargetChainBottomUpLocked(fullChain")
        self.assertGreater(pub_idx, 0, "InstallHookInternal must publish *origOut via InterlockedExchangePointer(origOut, tramp)")
        self.assertGreater(enable_idx, 0, "InstallHookInternal must call EnableTargetChainBottomUpLocked(fullChain, ...)")
        self.assertLess(
            pub_idx,
            enable_idx,
            "InstallHookInternal must publish *origOut = tramp BEFORE enabling the hook chain",
        )

        hooker_cs = os.path.join(REPO_ROOT, "src", "Hooker.cs")
        with open(hooker_cs, "r", encoding="utf-8") as f:
            hooker_src = f.read()
        vwrite_idx = hooker_src.find("Volatile.Write(ref original, tramp)")
        mh_en_idx = hooker_src.find("MH_EnableHook(target)")
        self.assertGreater(vwrite_idx, 0, "Hooker.cs must publish original via Volatile.Write(ref original, tramp)")
        self.assertGreater(mh_en_idx, 0, "Hooker.cs must call MH_EnableHook(target)")
        self.assertLess(
            vwrite_idx,
            mh_en_idx,
            "Hooker.cs must publish trampoline to `out original` BEFORE calling MH_EnableHook(target)",
        )

        # 2. Live multi-threaded native x64 stress test against compiled ModTheMewBoot.dll
        boot_dll = os.path.join(REPO_ROOT, "src", "boot", "ModTheMewBoot.dll")
        self.assertTrue(os.path.isfile(boot_dll), f"Missing {boot_dll}")

        probe = r'''
import ctypes, json, os, struct, sys, time

os.environ["MODTHEMEW_SKIP_AUTO_BOOT"] = "1"
boot_dll = sys.argv[1]

k32 = ctypes.WinDLL("kernel32", use_last_error=True)
k32.VirtualAlloc.argtypes = [ctypes.c_void_p, ctypes.c_size_t, ctypes.c_uint32, ctypes.c_uint32]
k32.VirtualAlloc.restype = ctypes.c_void_p
k32.VirtualFree.argtypes = [ctypes.c_void_p, ctypes.c_size_t, ctypes.c_uint32]
k32.VirtualFree.restype = ctypes.c_int
k32.CreateThread.argtypes = [ctypes.c_void_p, ctypes.c_size_t, ctypes.c_void_p, ctypes.c_void_p, ctypes.c_uint32, ctypes.c_void_p]
k32.CreateThread.restype = ctypes.c_void_p
k32.WaitForSingleObject.argtypes = [ctypes.c_void_p, ctypes.c_uint32]
k32.WaitForSingleObject.restype = ctypes.c_uint32
k32.CloseHandle.argtypes = [ctypes.c_void_p]
k32.FlushInstructionCache.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.c_size_t]
k32.GetCurrentProcess.restype = ctypes.c_void_p

PAGE = k32.VirtualAlloc(None, 4096, 0x3000, 0x40)
assert PAGE, "VirtualAlloc failed"

OFF_TARGET, OFF_DETOUR, OFF_HAMMER = 0x000, 0x100, 0x200
OFF_ORIG, OFF_NULL, OFF_OK, OFF_STOP, OFF_PAUSE, OFF_ACK, OFF_CALLS = 0x300, 0x308, 0x30C, 0x310, 0x314, 0x318, 0x320

def rip32(cur_off, ins_len, dst_off):
    return struct.pack("<i", dst_off - (cur_off + ins_len))

target_code = bytes([
    0x55, 0x48, 0x89, 0xE5, 0x48, 0x83, 0xEC, 0x20,
    0xB8, 0x2A, 0x00, 0x00, 0x00,
    0x48, 0x83, 0xC4, 0x20, 0x5D, 0xC3,
])

d = bytearray()
def cur_d(): return OFF_DETOUR + len(d)
d += b"\x48\x8B\x05" + rip32(cur_d(), 7, OFF_ORIG)
d += b"\x48\x85\xC0\x74\x09"
d += b"\xF0\xFF\x05" + rip32(cur_d(), 7, OFF_OK)
d += b"\xFF\xE0"
d += b"\xF0\xFF\x05" + rip32(cur_d(), 7, OFF_NULL)
d += b"\xB8\xFF\xFF\xFF\xFF\xC3"

h = bytearray()
def cur_h(): return OFF_HAMMER + len(h)
h += b"\x55\x48\x89\xE5\x48\x83\xEC\x20"
loop_off = cur_h()
h += b"\x83\x3D" + rip32(cur_h(), 7, OFF_STOP) + b"\x00"
jne_done_pos = len(h); h += b"\x75\x00"
h += b"\x83\x3D" + rip32(cur_h(), 7, OFF_PAUSE) + b"\x00"
je_call_pos = len(h); h += b"\x74\x00"
h += b"\xC7\x05" + rip32(cur_h(), 10, OFF_ACK) + struct.pack("<I", 1)
h += b"\xF3\x90"
h += b"\xEB" + struct.pack("<b", loop_off - (cur_h() + 2))
do_call_off = cur_h()
h[je_call_pos + 1] = (do_call_off - (OFF_HAMMER + je_call_pos + 2)) & 0xFF
h += b"\xC7\x05" + rip32(cur_h(), 10, OFF_ACK) + struct.pack("<I", 0)
h += b"\xE8" + rip32(cur_h(), 5, OFF_TARGET)
h += b"\xF0\x48\xFF\x05" + rip32(cur_h(), 8, OFF_CALLS)
h += b"\xEB" + struct.pack("<b", loop_off - (cur_h() + 2))
done_off = cur_h()
h[jne_done_pos + 1] = (done_off - (OFF_HAMMER + jne_done_pos + 2)) & 0xFF
h += b"\xC7\x05" + rip32(cur_h(), 10, OFF_ACK) + struct.pack("<I", 1)
h += b"\x31\xC0\x48\x83\xC4\x20\x5D\xC3"

ctypes.memmove(PAGE + OFF_TARGET, target_code, len(target_code))
ctypes.memmove(PAGE + OFF_DETOUR, bytes(d), len(d))
ctypes.memmove(PAGE + OFF_HAMMER, bytes(h), len(h))
k32.FlushInstructionCache(k32.GetCurrentProcess(), PAGE, 4096)

boot = ctypes.CDLL(boot_dll)
boot.MTM_InstallHookRaw.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.c_void_p, ctypes.c_int, ctypes.c_char_p]
boot.MTM_InstallHookRaw.restype = ctypes.c_int
boot.MTM_RemoveHookRaw.argtypes = [ctypes.c_void_p]
boot.MTM_RemoveHookRaw.restype = ctypes.c_int

orig_ptr  = ctypes.c_uint64.from_address(PAGE + OFF_ORIG)
null_hits = ctypes.c_uint32.from_address(PAGE + OFF_NULL)
ok_hits   = ctypes.c_uint32.from_address(PAGE + OFF_OK)
stop_flag = ctypes.c_uint32.from_address(PAGE + OFF_STOP)
pause_flg = ctypes.c_uint32.from_address(PAGE + OFF_PAUSE)
ack_flag  = ctypes.c_uint32.from_address(PAGE + OFF_ACK)
calls     = ctypes.c_uint64.from_address(PAGE + OFF_CALLS)

dup_rc = 0
dup_preserved_orig = False
th = k32.CreateThread(None, 0, PAGE + OFF_HAMMER, None, 0, None)
assert th, "CreateThread failed"
try:
    for it in range(10):
        orig_ptr.value = 0
        pause_flg.value = 0
        c0 = calls.value
        while calls.value == c0:
            pass
        rc = boot.MTM_InstallHookRaw(PAGE + OFF_TARGET, PAGE + OFF_DETOUR, PAGE + OFF_ORIG, 50, b"race_test")
        assert rc == 0, f"install failed rc={rc}"
        ok0 = ok_hits.value
        t0 = time.perf_counter()
        while ok_hits.value == ok0 and time.perf_counter() - t0 < 0.1:
            pass
        if it == 0:
            saved_orig = orig_ptr.value
            dup_rc = boot.MTM_InstallHookRaw(PAGE + OFF_TARGET, PAGE + OFF_DETOUR, PAGE + OFF_ORIG, 50, b"race_test")
            dup_preserved_orig = (orig_ptr.value == saved_orig and saved_orig != 0)
        pause_flg.value = 1
        while ack_flag.value == 0:
            pass
        rc2 = boot.MTM_RemoveHookRaw(PAGE + OFF_TARGET)
        assert rc2 == 0, f"remove failed rc={rc2}"
finally:
    stop_flag.value = 1
    k32.WaitForSingleObject(th, 2000)
    k32.CloseHandle(th)
    out = {
        "calls": int(calls.value),
        "ok_hits": int(ok_hits.value),
        "null_hits": int(null_hits.value),
        "dup_rc": int(dup_rc),
        "dup_preserved_orig": bool(dup_preserved_orig),
    }
    k32.VirtualFree(PAGE, 0, 0x8000)
    print(json.dumps(out))
'''
        proc = subprocess.run(
            [sys.executable, "-c", probe, boot_dll],
            capture_output=True,
            text=True,
            timeout=15,
        )
        self.assertEqual(
            proc.returncode,
            0,
            f"Hook-race probe crashed (rc={proc.returncode}): stdout={proc.stdout!r} stderr={proc.stderr!r}",
        )
        res = json.loads(proc.stdout.strip().splitlines()[-1])
        self.assertGreater(res["ok_hits"], 0, f"Detour was never entered: {res}")
        self.assertEqual(
            res["null_hits"],
            0,
            f"Hook-enable race detected: detour observed *origOut == NULL {res['null_hits']} time(s): {res}",
        )
        self.assertEqual(res["dup_rc"], -2, f"Expected MTM_ERR_DUPLICATE (-2), got {res}")
        self.assertTrue(
            res["dup_preserved_orig"],
            f"Duplicate MTM_InstallHookRaw clobbered active *origOut: {res}",
        )


if __name__ == "__main__":
    unittest.main()
