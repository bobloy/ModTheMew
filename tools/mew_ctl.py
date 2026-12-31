#!/usr/bin/env python3
"""
mew_ctl.py -- Zero-mouse CLI client for ModTheMew's opt-in localhost Dev RPC (v0.11.0).

Launch Mewgenics with MODTHEMEW_DEV_RPC=1 (and optionally MODTHEMEW_AUTO_DISMISS_DIALOGS=1),
then control and inspect the running game without touching the OS mouse or keyboard:

    python tools/mew_ctl.py ping
    python tools/mew_ctl.py status
    python tools/mew_ctl.py buttons
    python tools/mew_ctl.py click "End Day"
    python tools/mew_ctl.py eval "return mew.combat.count()"
    python tools/mew_ctl.py script-editor show
    python tools/mew_ctl.py script-editor hide
    python tools/mew_ctl.py rpc <plugin_cmd> [--json '{"key":"value"}']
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
    p_click.add_argument("target", nargs="+", help="Button name or visible label (e.g. 'End Day')")

    p_eval = sub.add_parser("eval", parents=[sub_common], help="Evaluate single-line or multi-line Lua on main thread")
    p_eval.add_argument("code", nargs="+", help="Lua source snippet")

    p_script = sub.add_parser("script-editor", parents=[sub_common], help="Show or hide the Pop-Out Multi-Line Lua Script Editor")
    p_script.add_argument("visibility", choices=["show", "hide"], help="Target visibility ('show' or 'hide')")

    p_rpc = sub.add_parser("rpc", parents=[sub_common], help="Invoke any core or C-ABI v3 plugin Dev RPC verb")
    p_rpc.add_argument("verb", help="RPC verb (e.g. plugin-registered command)")
    p_rpc.add_argument("--json", dest="json_arg", default=None, help="Optional JSON object arguments")

    sub.add_parser("errors", parents=[sub_common], help="List captured native MessageBox/VEH and Lua errors")

    p_log = sub.add_parser("log", parents=[sub_common], help="Read recent modthemew.log lines")
    p_log.add_argument("count", nargs="?", type=int, default=40, help="Number of recent lines (1..500)")

    sub.add_parser("quit", parents=[sub_common], help="Close Mewgenics cleanly via WM_CLOSE")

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
        elif cmd == "script-editor":
            resp = rpc_json("script_editor", {"visible": ns.visibility == "show"}, port=ns.port)
        elif cmd == "rpc":
            extra: dict[str, Any] | None = None
            if ns.json_arg:
                parsed = json.loads(ns.json_arg)
                if not isinstance(parsed, dict):
                    raise ValueError("--json payload must decode to a JSON object")
                extra = parsed
            resp = rpc_json(ns.verb, extra, port=ns.port)
        elif cmd == "errors":
            resp = rpc_call("ERRORS", port=ns.port)
        elif cmd == "log":
            resp = rpc_json("log", {"count": ns.count}, port=ns.port)
        elif cmd == "quit":
            resp = rpc_call("QUIT", port=ns.port)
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
