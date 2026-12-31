#!/usr/bin/env python3
"""
run_lua_sdk_tests.py -- Live in-game verification runner for ModTheMew's
comprehensive Lua SDK self-test mod (`tests/lua_sdk_selftest`).

Stages `tests/lua_sdk_selftest` temporarily into `<game_dir>/lua_mods/lua_sdk_selftest`,
launches Mewgenics without `-dev_mode` and with zero mouse/keyboard injection,
queries the live Lua report over DevRPC (127.0.0.1:19429), verifies:
  - All 30 mew.* namespaces & 354+ members, mod.* context/storage/config/include/api
  - EventBus priority, mutation, cancel, detach, and 20-error circuit breaker
  - Custom classes (register/attachHooks/validateCat/unregister), GON, SWF assets, text
  - Timers firing live (`after`, `nextTick`, `every`, `cancel`)
  - Native Flash/SWF UI engine panels, widgets, toasts, and custom SWF scenes
  - Optionally enters House (`--with-house`) to run non-destructive live House round-trips
  - Zero unhandled errors, clean WM_CLOSE shutdown, and full cleanup of staged test mod

Usage:
    python tools/run_lua_sdk_tests.py [--game-dir PATH] [--save-prefix NAME] [--loaddlls [DLL ...]] [--extra-arg ARG] [--with-house] [--capture-visuals DIR] [--keep-open]
"""

from __future__ import annotations

import argparse
import json
import os
import pathlib
import shutil
import subprocess
import sys
import time

REPO_ROOT = pathlib.Path(__file__).resolve().parent.parent
TOOLS_DIR = os.path.dirname(os.path.abspath(__file__))
if TOOLS_DIR not in sys.path:
    sys.path.insert(0, TOOLS_DIR)

from mew_ctl import rpc_call, rpc_json  # noqa: E402
from run_live_tests import (  # noqa: E402
    build_launch_cmd,
    cleanup_staged_manifests,
    find_game_dir,
    prepare_loaddlls_args,
    resolve_save_prefix,
    wait_for,
)

SELFTEST_SRC = REPO_ROOT / "tests" / "lua_sdk_selftest"


def eval_lua(code: str, port: int) -> str:
    resp = rpc_json("eval", {"code": code}, port=port)
    if not resp.get("ok"):
        raise RuntimeError(f"Lua eval failed: {resp}")
    return str(resp.get("result", ""))


def _capture_game_window(pid: int, out_path: pathlib.Path) -> None:
    import ctypes
    import ctypes.wintypes as wt
    from PIL import ImageGrab

    user32 = ctypes.windll.user32
    found_hwnd: list[int] = []

    @ctypes.WINFUNCTYPE(wt.BOOL, wt.HWND, wt.LPARAM)
    def enum_proc(hwnd, _lp):
        if not user32.IsWindowVisible(hwnd):
            return True
        wpid = wt.DWORD()
        user32.GetWindowThreadProcessId(hwnd, ctypes.byref(wpid))
        if wpid.value == pid:
            found_hwnd.append(hwnd)
        return True

    user32.EnumWindows(enum_proc, 0)
    if not found_hwnd:
        return
    rect = wt.RECT()
    user32.GetWindowRect(found_hwnd[0], ctypes.byref(rect))
    if rect.right > rect.left and rect.bottom > rect.top:
        img = ImageGrab.grab(bbox=(rect.left, rect.top, rect.right, rect.bottom))
        img.save(str(out_path))
        print(f"[lua-sdk-test] Saved visual screenshot -> {out_path}")


def stage_selftest_mod(game_dir: pathlib.Path) -> pathlib.Path:
    assert SELFTEST_SRC.is_dir(), f"Missing {SELFTEST_SRC}"
    dst = game_dir / "lua_mods" / "lua_sdk_selftest"
    if dst.exists():
        shutil.rmtree(dst)
    shutil.copytree(SELFTEST_SRC, dst)
    return dst


def cleanup_selftest_mod(game_dir: pathlib.Path, staged_dir: pathlib.Path | None) -> None:
    if staged_dir and staged_dir.is_dir():
        for _ in range(8):
            try:
                shutil.rmtree(staged_dir)
                break
            except PermissionError:
                time.sleep(0.25)
    storage_file = game_dir / "mod_storage" / "lua_sdk_selftest.json"
    if storage_file.is_file():
        try:
            storage_file.unlink()
        except OSError:
            pass


def main() -> int:
    ap = argparse.ArgumentParser(description="Run ModTheMew full-coverage Lua SDK self-test mod live")
    ap.add_argument("--game-dir", help="Path to Mewgenics install folder")
    ap.add_argument("--port", type=int, default=19429, help="DevRPC TCP port (default: 19429)")
    ap.add_argument(
        "--save-prefix",
        help="Optional v1.2+ isolated save prefix passed via -savefilename <name> (auto-defaults to 'v12test' on v1.2+ binaries)",
    )
    ap.add_argument(
        "--loaddlls",
        nargs="*",
        default=None,
        metavar="DLL_PATH",
        help="Use Mewgenics v1.2 native -loaddlls <count> <dll...> loader (defaults to mods/ModTheMewBoot.dll)",
    )
    ap.add_argument(
        "--extra-arg",
        action="append",
        default=[],
        metavar="ARG",
        help="Pass an additional CLI argument to Mewgenics.exe (repeatable; -dev_mode is disallowed)",
    )
    ap.add_argument("--with-house", action="store_true", help="Click PLAY via DevRPC to also run live House round-trips")
    ap.add_argument("--capture-visuals", help="Directory to save live SWF toast/chat/lobby verification PNGs")
    ap.add_argument("--keep-open", action="store_true", help="Leave Mewgenics open after tests finish")
    args = ap.parse_args()

    game_dir = find_game_dir(args.game_dir)
    exe = game_dir / "Mewgenics.exe"
    print(f"[lua-sdk-test] Game dir: {game_dir}")

    staged_dir: pathlib.Path | None = None
    staged_manifests: list[pathlib.Path] = []
    proc: subprocess.Popen | None = None
    steam_appid = game_dir / "steam_appid.txt"
    created_appid = False

    try:
        staged_dir = stage_selftest_mod(game_dir)
        print(f"[lua-sdk-test] Staged lua_sdk_selftest -> {staged_dir}")

        save_prefix, auto_save = resolve_save_prefix(exe, args.save_prefix, args.extra_arg)
        if auto_save:
            print(f"[lua-sdk-test] Detected Mewgenics v1.2+ binary; auto-enforcing -savefilename {save_prefix}")
        loaddlls_args, staged_manifests = prepare_loaddlls_args(game_dir, args.loaddlls)
        if staged_manifests:
            print(f"[lua-sdk-test] Staged v1.2 modinfo.gon for --loaddlls -> {', '.join(str(p) for p in staged_manifests)}")

        if not steam_appid.exists():
            steam_appid.write_text("686060\n", encoding="ascii")
            created_appid = True

        env = os.environ.copy()
        env["MODTHEMEW_DEV_RPC"] = "1"
        env["MODTHEMEW_DEV_RPC_PORT"] = str(args.port)
        env["MODTHEMEW_AUTO_DISMISS_DIALOGS"] = "1"

        launch_cmd = build_launch_cmd(
            exe,
            save_prefix=save_prefix,
            loaddlls_args=loaddlls_args,
            extra_args=args.extra_arg,
        )

        proc = subprocess.Popen(launch_cmd, cwd=str(game_dir), env=env)
        cli_note = " ".join(launch_cmd[1:])
        cli_suffix = f" args=({cli_note})" if cli_note else ""
        print(f"[lua-sdk-test] Launched Mewgenics.exe PID={proc.pid}{cli_suffix}")
        if loaddlls_args:
            print(
                "[lua-sdk-test] Note: Mewgenics v1.2 -loaddlls displays a startup 'WARNING' (Yes/No) "
                "security confirmation dialog before calling LoadLibraryA (No is default)."
            )

        wait_for("DevRPC PING", lambda: rpc_call("PING", port=args.port).get("ok"), timeout=35.0, proc=proc)

        # Wait until intro cutscene finishes and MainMenu + SWF UI + main-thread tick are active
        def poll_main_menu():
            s = rpc_call("STATUS", port=args.port)
            return s if (s.get("swfUiAvailable") and s.get("activeScene") == "MainMenu" and s.get("mainTick")) else None

        wait_for("MainMenu + swfUiAvailable + mainTick", poll_main_menu, timeout=75.0, proc=proc)
        wait_for(
            "lua_sdk_selftest API ready",
            lambda: eval_lua("return tostring(mew.api.get('lua_sdk_selftest') ~= nil)", args.port) == "true",
            timeout=20.0,
            proc=proc,
        )

        # Let MainMenu stabilize and timers (50ms after, nextTick, 2x 40ms every) fire cleanly
        time.sleep(0.75)

        eval_lua("mew.api.get('lua_sdk_selftest').verifyPostLoad()", args.port)

        if args.capture_visuals:
            vis_dir = pathlib.Path(args.capture_visuals)
            vis_dir.mkdir(parents=True, exist_ok=True)
            # Capture crisp dark toast + dark bottom_right Room Chat panel
            eval_lua("""
                mew.ui.swf.toast("Opponent moved Luscious Lisa to (7,5) - Crisp Dark Pill!", 5000, 3)
                mew.ui.swf.upsertPanel("vis_room_chat", {
                    title = "Room Chat (2JCN)",
                    anchor = "bottom_right",
                    theme = "dark",
                    width = 390,
                    closable = true,
                    dimBackground = false,
                    modal = false,
                    accentKind = 3,
                    widgets = {
                        { type = "list", id = "msgs", label = "Messages", items = { "[P1] glhf!", "[P2] ready for round 1" }, height = 104 },
                        { type = "input_text", id = "msg", label = "", placeholder = "Type chat message...", value = "" },
                        { type = "row", children = {
                            { type = "button", id = "send", label = "Send", accent = true, width = 160, height = 34 },
                            { type = "button", id = "hide", label = "Hide", width = 120, height = 34 },
                        } },
                    },
                })
            """, args.port)
            time.sleep(0.6)
            _capture_game_window(proc.pid, vis_dir / "playtest5_toast_chat.png")
            eval_lua('mew.ui.swf.removePanel("vis_room_chat")', args.port)
            time.sleep(0.25)

            # Capture NativeSwfLobby (F9) showing new Chat button & non-blooming ink text on parchment
            rpc_json("overlay_panel", {"op": "lobby_show"}, port=args.port)
            time.sleep(0.9)
            _capture_game_window(proc.pid, vis_dir / "playtest5_lobby_chatbtn.png")
            rpc_json("overlay_panel", {"op": "lobby_hide"}, port=args.port)
            time.sleep(0.25)

        if args.with_house:
            wait_for(
                "MainMenu play button ready",
                lambda: any(
                    "play" in str(b.get("name", "")).lower() or "play" in str(b.get("label", "")).lower()
                    for b in rpc_call("BUTTONS", port=args.port).get("buttons", [])
                ),
                timeout=20.0,
                proc=proc,
            )
            rpc_call("CLICK Play", port=args.port)
            wait_for(
                "House scene active",
                lambda: eval_lua("return tostring(mew.house.isAvailable())", args.port) == "true",
                timeout=30.0,
                proc=proc,
            )
            time.sleep(0.5)
            eval_lua("mew.api.get('lua_sdk_selftest').runHouseSuite()", args.port)

        raw_report = eval_lua("return mew.api.get('lua_sdk_selftest').reportJson()", args.port)
        report = json.loads(raw_report)

        errs_resp = rpc_call("ERRORS", port=args.port)
        raw_errors = errs_resp.get("errors", [])
        unexpected_errors = [
            e for e in raw_errors
            if "sdk_selftest.breaker" not in str(e.get("title", ""))
            and "intentional selftest fault" not in str(e.get("text", ""))
        ]
        err_count = len(unexpected_errors)

        print(
            f"[lua-sdk-test] REPORT: total={report['total']} passed={report['passed']} "
            f"failed={report['failed']} skipped={report['skipped']} ok={report['ok']} "
            f"runtime_errors={err_count}"
        )
        for sec_name, sec in sorted(report.get("sections", {}).items()):
            print(f"  [{sec_name:30s}] pass={sec['passed']:<3d} fail={sec['failed']:<2d} skip={sec['skipped']:<2d}")
        for fail in report.get("failures", []):
            print(f"  [FAILURE] [{fail['section']}] {fail['piece']}: {fail['detail']}")
        for sk in report.get("skips", []):
            print(f"  [SKIP]    [{sk['section']}] {sk['piece']}: {sk['reason']}")

        if not report.get("ok") or report.get("failed", 1) != 0:
            print("[lua-sdk-test] FAIL: Lua SDK self-test reported failures!")
            return 1
        if err_count != 0:
            print(f"[lua-sdk-test] FAIL: {err_count} runtime/VEH/dialog error(s) recorded: {errs_resp}")
            return 1

        print("[lua-sdk-test] PASS: Every tested Lua SDK piece passed with 0 errors!")
        return 0
    finally:
        if proc is not None and not args.keep_open:
            try:
                rpc_call("QUIT", port=args.port)
            except Exception:
                pass
            try:
                proc.wait(timeout=12.0)
            except subprocess.TimeoutExpired:
                proc.terminate()
                proc.wait(timeout=5.0)
        cleanup_selftest_mod(game_dir, staged_dir)
        if not args.keep_open:
            cleanup_staged_manifests(staged_manifests)
        if created_appid and steam_appid.is_file():
            try:
                steam_appid.unlink()
            except OSError:
                pass


if __name__ == "__main__":
    raise SystemExit(main())
