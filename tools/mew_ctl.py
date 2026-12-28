#!/usr/bin/env python3
"""
mew_ctl.py -- Zero-mouse CLI client for ModTheMew's opt-in localhost Dev RPC (v0.11.0).

Launch Mewgenics with MODTHEMEW_DEV_RPC=1 (and optionally MODTHEMEW_AUTO_DISMISS_DIALOGS=1),
then control and inspect the running game without ever touching the OS mouse or keyboard:

    python tools/mew_ctl.py ping
    python tools/mew_ctl.py status
    python tools/mew_ctl.py menu-state
    python tools/mew_ctl.py open-vs-arena [--no-lobby]
    python tools/mew_ctl.py leave-vs-arena
    python tools/mew_ctl.py script-editor show
    python tools/mew_ctl.py script-editor hide
    python tools/mew_ctl.py vs-match-state
    python tools/mew_ctl.py matchmaker-status
    python tools/mew_ctl.py matchmaker-spectate <ROOM_CODE> [--name Caster]
    python tools/mew_ctl.py buttons
    python tools/mew_ctl.py click "VERSUS / CO-OP"
    python tools/mew_ctl.py eval "return mew.combat.count()"
    python tools/mew_ctl.py errors
    python tools/mew_ctl.py log 30
    python tools/mew_ctl.py quit
"""

from __future__ import annotations

import argparse
import json
import os
import socket
import sys
from typing import Any


def _send_line(line: str, host: str = "127.0.0.1", port: int = 19429, timeout: float = 8.0) -> dict[str, Any]:
    wire = (line.replace("\r", " ").replace("\n", " ").strip() + "\n").encode("utf-8")
    with socket.create_connection((host, port), timeout=timeout) as s:
        s.settimeout(timeout)
        s.sendall(wire)
        buf = bytearray()
        while not buf.endswith(b"\n"):
            chunk = s.recv(4096)
            if not chunk:
                break
            buf.extend(chunk)
    raw = buf.decode("utf-8", errors="replace").strip()
    if not raw:
        raise RuntimeError("Empty RPC response")
    parsed = json.loads(raw)
    if not isinstance(parsed, dict):
        raise RuntimeError(f"Expected JSON object RPC response, got {type(parsed).__name__}")
    return parsed


def rpc_call(command: str, host: str = "127.0.0.1", port: int = 19429, timeout: float = 8.0) -> dict[str, Any]:
    """Send a raw single-line verb command (for example `PING`, `STATUS`, `EVAL ...`) over Dev RPC."""
    return _send_line(command, host=host, port=port, timeout=timeout)


def rpc_json(
    cmd: str,
    args: dict[str, Any] | None = None,
    *,
    host: str = "127.0.0.1",
    port: int = 19429,
    timeout: float = 8.0,
) -> dict[str, Any]:
    """
    Send a structured JSON envelope `{"cmd": ..., ...}` over Dev RPC.
    Preserves embedded newlines (for example multi-line `eval` Lua scripts) via JSON escaping.
    """
    payload: dict[str, Any] = {"cmd": cmd}
    if args:
        payload.update(args)
    line = json.dumps(payload, separators=(",", ":"))
    return _send_line(line, host=host, port=port, timeout=timeout)


def _build_parser() -> argparse.ArgumentParser:
    default_port = int(os.environ.get("MODTHEMEW_DEV_RPC_PORT", "19429"))

    sub_common = argparse.ArgumentParser(add_help=False)
    sub_common.add_argument("--port", type=int, default=argparse.SUPPRESS, help=f"Dev RPC TCP port (default: {default_port})")
    sub_common.add_argument("--raw", action="store_true", default=argparse.SUPPRESS, help="Print compact single-line JSON")

    ap = argparse.ArgumentParser(
        description="Control a running ModTheMew v0.11.0 instance over localhost Dev RPC",
    )
    ap.add_argument("--port", type=int, default=default_port, help=f"Dev RPC TCP port (default: {default_port})")
    ap.add_argument("--raw", action="store_true", help="Print compact single-line JSON")
    sub = ap.add_subparsers(dest="cmd", required=True)

    sub.add_parser("ping", parents=[sub_common], help="Ping Dev RPC server")
    sub.add_parser("status", parents=[sub_common], help="Read core ModTheMew status snapshot")
    sub.add_parser("buttons", parents=[sub_common], help="List live in-game SWF UI buttons")

    p_click = sub.add_parser("click", parents=[sub_common], help="Click a live SWF button in-process (zero mouse)")
    p_click.add_argument("target", nargs="+", help="Button name or visible label (e.g. 'VERSUS / CO-OP')")

    p_eval = sub.add_parser("eval", parents=[sub_common], help="Evaluate single-line or multi-line Lua on main thread")
    p_eval.add_argument("code", nargs="+", help="Lua source snippet")

    sub.add_parser("errors", parents=[sub_common], help="List captured native MessageBox/VEH and Lua errors")

    p_log = sub.add_parser("log", parents=[sub_common], help="Read recent modthemew.log lines")
    p_log.add_argument("count", nargs="?", type=int, default=40, help="Number of recent lines (1..500)")

    sub.add_parser("quit", parents=[sub_common], help="Close Mewgenics cleanly via WM_CLOSE")

    # v0.7.0 InGameMenu, Script Editor, VS Freeze/Idle & Matchmaker subcommands
    sub.add_parser("menu-state", parents=[sub_common], help="Inspect built-in native menu hooks and active scene")

    p_open_vs = sub.add_parser(
        "open-vs-arena",
        parents=[sub_common],
        help="Open save-isolated zero-dev_mode VS Battle Arena",
    )
    p_open_vs.add_argument("--no-lobby", action="store_true", help="Do not auto-open the F9 Win32 VS Lobby")

    sub.add_parser("leave-vs-arena", parents=[sub_common], help="Exit VS Battle Arena and resume MainMenu or House")

    p_script = sub.add_parser("script-editor", parents=[sub_common], help="Show or hide the Pop-Out Multi-Line Lua Script Editor")
    p_script.add_argument("visibility", choices=["show", "hide"], help="Target visibility ('show' or 'hide')")

    p_banner = sub.add_parser("lobby-banner", parents=[sub_common], help="Set or clear the Win32 VS Lobby alert banner")
    p_banner.add_argument("text", help="Banner text (empty string clears)")
    p_banner.add_argument("--kind", type=int, default=0, help="Highlight kind (0=none, 1=P1, 2=P2, 3=alert)")

    sub.add_parser("vs-match-state", parents=[sub_common], help="Inspect active VS match, winner, freeze & cleared-idle state")
    sub.add_parser("matchmaker-status", parents=[sub_common], help="Inspect Internet Matchmaker & WebSocket Relay client state")

    p_mm_srv = sub.add_parser("matchmaker-set-server", parents=[sub_common], help="Set matchmaker HTTP(S)/WS(S) server URL")
    p_mm_srv.add_argument("url", help="Server origin (e.g. https://mp.mewvoice.com or http://127.0.0.1:19480)")

    p_mm_qm = sub.add_parser("matchmaker-quickmatch", parents=[sub_common], help="Start asynchronous online Quick Match")
    p_mm_qm.add_argument("--mode", default="vs_1v1", help="Match mode (default: vs_1v1)")
    p_mm_qm.add_argument("--arena", default="open_pit", help="Arena preset (default: open_pit)")
    p_mm_qm.add_argument("--name", default="Player", dest="player_name", help="Player display name")
    p_mm_qm.add_argument("--url", default=None, help="Optional matchmaker server URL override")
    p_mm_qm.add_argument("--protocol", default="modthemew", help="Protocol namespace (default: modthemew)")

    p_mm_cr = sub.add_parser("matchmaker-create-room", parents=[sub_common], help="Create a 4-char Room Code and connect as Host")
    p_mm_cr.add_argument("--mode", default="vs_1v1", help="Match mode (default: vs_1v1)")
    p_mm_cr.add_argument("--arena", default="open_pit", help="Arena preset (default: open_pit)")
    p_mm_cr.add_argument("--name", default="Host", dest="player_name", help="Host display name")
    p_mm_cr.add_argument("--max-players", type=int, default=2, help="Max room players 2..4 (default: 2)")
    p_mm_cr.add_argument("--private", action="store_true", help="Hide room from public GET /api/lobbies")
    p_mm_cr.add_argument("--url", default=None, help="Optional matchmaker server URL override")
    p_mm_cr.add_argument("--protocol", default="modthemew", help="Protocol namespace (default: modthemew)")

    p_mm_jr = sub.add_parser("matchmaker-join-room", parents=[sub_common], help="Join an existing 4-char Room Code")
    p_mm_jr.add_argument("room_code", help="4-character Room Code")
    p_mm_jr.add_argument("--name", default="Player", dest="player_name", help="Player display name")
    p_mm_jr.add_argument("--url", default=None, help="Optional matchmaker server URL override")
    p_mm_jr.add_argument("--protocol", default="modthemew", help="Protocol namespace (default: modthemew)")

    p_mm_sp = sub.add_parser("matchmaker-spectate", parents=[sub_common], help="Connect to an existing 4-char Room Code as a read-only spectator")
    p_mm_sp.add_argument("room_code", help="4-character Room Code")
    p_mm_sp.add_argument("--name", default="Spectator", dest="player_name", help="Spectator display name")
    p_mm_sp.add_argument("--url", default=None, help="Optional matchmaker server URL override")
    p_mm_sp.add_argument("--protocol", default="modthemew", help="Protocol namespace (default: modthemew)")

    sub.add_parser("matchmaker-cancel", parents=[sub_common], help="Cancel active Quick Match queue ticket")
    sub.add_parser("matchmaker-disconnect", parents=[sub_common], help="Disconnect active WebSocket relay room")

    return ap


def main(argv: list[str] | None = None) -> int:
    ap = _build_parser()
    ns = ap.parse_args(argv)
    cmd = ns.cmd

    try:
        if cmd == "ping":
            resp = rpc_call("PING", port=ns.port)
        elif cmd == "status":
            resp = rpc_call("STATUS", port=ns.port)
        elif cmd == "buttons":
            resp = rpc_call("BUTTONS", port=ns.port)
        elif cmd == "click":
            target = " ".join(ns.target).strip()
            resp = rpc_json("click", {"button": target}, port=ns.port)
        elif cmd == "eval":
            code = " ".join(ns.code)
            resp = rpc_json("eval", {"code": code}, port=ns.port)
        elif cmd == "errors":
            resp = rpc_call("ERRORS", port=ns.port)
        elif cmd == "log":
            resp = rpc_json("log", {"count": ns.count}, port=ns.port)
        elif cmd == "quit":
            resp = rpc_call("QUIT", port=ns.port)
        elif cmd == "menu-state":
            resp = rpc_json("menu_state", port=ns.port)
        elif cmd == "open-vs-arena":
            resp = rpc_json("open_vs_arena", {"showLobby": not ns.no_lobby}, port=ns.port)
        elif cmd == "leave-vs-arena":
            resp = rpc_json("leave_vs_arena", port=ns.port)
        elif cmd == "script-editor":
            resp = rpc_json("script_editor", {"visible": ns.visibility == "show"}, port=ns.port)
        elif cmd == "lobby-banner":
            resp = rpc_json("lobby_banner", {"text": ns.text, "kind": ns.kind}, port=ns.port)
        elif cmd == "vs-match-state":
            resp = rpc_json("vs_match_state", port=ns.port)
        elif cmd == "matchmaker-status":
            resp = rpc_json("matchmaker_status", port=ns.port)
        elif cmd == "matchmaker-set-server":
            resp = rpc_json("matchmaker_set_server", {"url": ns.url}, port=ns.port)
        elif cmd == "matchmaker-quickmatch":
            qm_args: dict[str, Any] = {
                "mode": ns.mode,
                "arena": ns.arena,
                "playerName": ns.player_name,
                "protocol": ns.protocol,
            }
            if ns.url:
                qm_args["url"] = ns.url
            resp = rpc_json("matchmaker_quickmatch", qm_args, port=ns.port)
        elif cmd == "matchmaker-create-room":
            cr_args: dict[str, Any] = {
                "mode": ns.mode,
                "arena": ns.arena,
                "playerName": ns.player_name,
                "maxPlayers": ns.max_players,
                "isPublic": not ns.private,
                "protocol": ns.protocol,
            }
            if ns.url:
                cr_args["url"] = ns.url
            resp = rpc_json("matchmaker_create_room", cr_args, port=ns.port)
        elif cmd == "matchmaker-join-room":
            jr_args: dict[str, Any] = {
                "roomCode": ns.room_code,
                "playerName": ns.player_name,
                "protocol": ns.protocol,
            }
            if ns.url:
                jr_args["url"] = ns.url
            resp = rpc_json("matchmaker_join_room", jr_args, port=ns.port)
        elif cmd == "matchmaker-spectate":
            sp_args: dict[str, Any] = {
                "roomCode": ns.room_code,
                "playerName": ns.player_name,
                "protocol": ns.protocol,
            }
            if ns.url:
                sp_args["url"] = ns.url
            resp = rpc_json("matchmaker_spectate", sp_args, port=ns.port)
        elif cmd == "matchmaker-cancel":
            resp = rpc_json("matchmaker_cancel", port=ns.port)
        elif cmd == "matchmaker-disconnect":
            resp = rpc_json("matchmaker_disconnect", port=ns.port)
        else:
            raise ValueError(f"Unhandled subcommand: {cmd}")
    except Exception as e:
        print(f"RPC ERROR (127.0.0.1:{ns.port}): {e}", file=sys.stderr)
        return 2

    if ns.raw:
        print(json.dumps(resp))
    else:
        print(json.dumps(resp, indent=2))
    return 0 if resp.get("ok") else 1


if __name__ == "__main__":
    sys.exit(main())
