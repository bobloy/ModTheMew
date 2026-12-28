"""Tests for 124-target `hook_database.json`, documented AOB signatures, 55 PE exports, `.bat` CRLF, and zero hardcoded RVAs."""

from __future__ import annotations

import copy
import glob
import io
import json
import os
import socket
import struct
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

EXPECTED_55_BOOT_EXPORTS = [
    "MH_CreateHook",
    "MH_DisableHook",
    "MH_EnableHook",
    "MH_Initialize",
    "MH_RemoveHook",
    "MH_Uninitialize",
    "MTM_EvalLua",
    "MTM_FireCustomEvent",
    "MTM_GetApiVersion",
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
    "MTM_RegisterCoreBridge",
    "MTM_RegisterNativeFn",
    "MTM_RemoveHookRaw",
    "MTM_RequestGameQuit",
    "MTM_RequestReloadMods",
    "MTM_ResolveTarget",
    "MTM_SetAutoDismissDialogs",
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
    "MjInit",
]

EXPECTED_51_BOOT_EXPORTS = EXPECTED_55_BOOT_EXPORTS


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

        validate_hook_database(db, min_targets=124)
        self.assertGreaterEqual(len(db["hooks"]), 124)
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
        ):
            self.assertIn(must_exist, db["hooks"])

    def test_re_phase5_phase6_documented_aobs_unique(self) -> None:
        doc_path = os.path.join(REPO_ROOT, "docs", "re_phase5_phase6_targets.md")
        self.assertTrue(os.path.isfile(doc_path), f"Missing {doc_path}")
        entries = ghidra_relocate.parse_markdown_targets(doc_path)
        self.assertEqual(len(entries), 54, f"Expected 54 documented AOB rows, got {len(entries)}")

        exe_path = ghidra_relocate.find_default_exe()
        if exe_path and os.path.isfile(exe_path):
            analyzer = ghidra_relocate.BinaryAnalyzer(exe_path)
            for key, expected_rva, aob in entries:
                hits = analyzer.scan_signature(aob, max_hits=3)
                self.assertEqual(
                    len(hits),
                    1,
                    f"Documented AOB for '{key}' matched {len(hits)} site(s): {[hex(h) for h in hits]}",
                )
                if analyzer.sha256 in ghidra_relocate.KNOWN_BUILDS:
                    self.assertEqual(hits[0], expected_rva, f"RVA mismatch on '{key}'")
                self.assertTrue(
                    analyzer.looks_like_fn_start(analyzer.text, hits[0] - analyzer.text_va),
                    f"Prologue check failed for '{key}' @ 0x{hits[0]:X}",
                )

    def test_boot_dll_55_exports_and_sample_plugins_mtm_plugin_init(self) -> None:
        boot_dll = os.path.join(REPO_ROOT, "src", "boot", "ModTheMewBoot.dll")
        self.assertTrue(os.path.isfile(boot_dll), f"Missing {boot_dll}")
        boot_exports = _read_pe_export_names(boot_dll)
        self.assertEqual(len(EXPECTED_55_BOOT_EXPORTS), 55)
        missing_boot = sorted(set(EXPECTED_55_BOOT_EXPORTS) - boot_exports)
        self.assertEqual(
            missing_boot,
            [],
            f"ModTheMewBoot.dll missing expected C-ABI v2 exports: {missing_boot}",
        )
        self.assertGreaterEqual(len(boot_exports), 55)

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

        # Fewer than 124 targets
        too_few = copy.deepcopy(base)
        only_two = {k: too_few["hooks"][k] for k in ("BeginTurn", "EndTurn")}
        too_few["hooks"] = only_two
        too_few["total"] = 2
        too_few["passed"] = 2
        with self.assertRaisesRegex(ValueError, "Expected total >= 124"):
            validate_hook_database(too_few, min_targets=124)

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

    def test_mew_ctl_v070_subcommands_and_mtmc_cat_blob_packet(self) -> None:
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
                (["--port", str(port), "--raw", "menu-state"], {"cmd": "menu_state"}),
                (["--port", str(port), "--raw", "open-vs-arena"], {"cmd": "open_vs_arena", "showLobby": True}),
                (["open-vs-arena", "--no-lobby", "--port", str(port), "--raw"], {"cmd": "open_vs_arena", "showLobby": False}),
                (["--port", str(port), "--raw", "leave-vs-arena"], {"cmd": "leave_vs_arena"}),
                (["--port", str(port), "--raw", "script-editor", "show"], {"cmd": "script_editor", "visible": True}),
                (["--port", str(port), "--raw", "script-editor", "hide"], {"cmd": "script_editor", "visible": False}),
                (["--port", str(port), "--raw", "vs-match-state"], {"cmd": "vs_match_state"}),
                (["--port", str(port), "--raw", "matchmaker-status"], {"cmd": "matchmaker_status"}),
                (
                    ["--port", str(port), "--raw", "matchmaker-spectate", "ABCD", "--name", "Caster"],
                    {"cmd": "matchmaker_spectate", "roomCode": "ABCD", "playerName": "Caster", "protocol": "modthemew"},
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

        # Verify 4 KB binary MTMC CatBlob packet & VsTransport wire framing for live relay test
        mtmc_payload, wire_frame = run_live_tests.build_mtmc_cat_blob_packet(7777, "RelayWhiskers", blob_size=4096)
        magic, ver, flags, name_len, save_id, blob_len = struct.unpack_from("<4sBBHQI", mtmc_payload, 0)
        self.assertEqual(magic, b"MTMC")
        self.assertEqual((ver, flags, save_id, blob_len), (1, 0, 7777, 4096))
        self.assertEqual(mtmc_payload[20 : 20 + name_len].decode("utf-8"), "RelayWhiskers")
        expected_crc = zlib.crc32(mtmc_payload[:-4]) & 0xFFFFFFFF
        actual_crc = struct.unpack_from("<I", mtmc_payload, len(mtmc_payload) - 4)[0]
        self.assertEqual(actual_crc, expected_crc)

        total_len, type_len = struct.unpack_from("<IH", wire_frame, 0)
        self.assertEqual(total_len, len(wire_frame) - 4)
        self.assertEqual(wire_frame[6 : 6 + type_len], b"MTM_CAT_BLOB")
        self.assertEqual(wire_frame[6 + type_len :], mtmc_payload)


if __name__ == "__main__":
    unittest.main()
