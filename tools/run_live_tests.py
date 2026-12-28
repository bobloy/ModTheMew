#!/usr/bin/env python3
"""
run_live_tests.py -- Zero-mouse, zero-SendInput, zero-`-dev_mode`, error-aware live
verification suite for ModTheMew v0.11.0 on an installed Mewgenics build.

How it works (never touches the OS mouse cursor or keyboard, and launches WITHOUT `-dev_mode`):
  1. Verifies single-folder mods/ deployment (zero root MinHook.x64.dll / e_sqlite3.dll),
     syncs `mod/lua_mods/` -> `<Mewgenics>/lua_mods/` and `mod/arenas/` -> `<Mewgenics>/arenas/`,
     and temporarily stages both compiled sample native plugins (`sample_plugin.dll` +
     `SamplePluginCSharp.dll`) into `<Mewgenics>/mods/plugins/` (cleaning them up in `finally`).
  2. Launches `Mewgenics.exe` WITHOUT `-dev_mode` (normal retail launch, plus optional
     `-savefilename <name>` via `--save-prefix <name>` for v1.2+) with:
       MODTHEMEW_DEV_RPC=1
       MODTHEMEW_AUTO_DISMISS_DIALOGS=1
     so every Win32 MessageBoxA/W error dialog is captured verbatim without hanging.
  3. Connects over 127.0.0.1:19429 (Dev RPC) and verifies end-to-end:
       - mew.version == "0.11.0", 124/124 GameResolver targets, 16/16 combat/campaign hooks
       - 10/10 Lua mods/scripts loaded (including prestige_gauntlet, raid_events, tournament_arena v0.2.0 & coop_campaign) and >= 7 shared APIs
       - Live mew.json.encode/decode round-trip, Retired-Cat Prestige Gauntlet (/api/gauntlet/* + House-only breeding boost guard), Shared-HP Raid Event lifecycle & Online Tournament + Read-Only Spectator Relay inside Mewgenics.exe
       - Live C & NativeAOT C# plugins (`nativePluginCount == 2`, `sample_add('19,23') == '42'`,
         `sample_mul('6,7') == '42'`)
       - mod.config & mod.storage atomic persistence + MTMA encodeAction/decodeAction round-trip
       - Built-in Native Title Screen `"VERSUS / CO-OP"` button (`titleButtonInjected == true`,
         `activeScene == "MainMenu"` -> in-process `click_button("VERSUS / CO-OP")` ->
         `inVsBattle == true`, `activeScene == "Battle"`, 0 native errors)
       - Symmetric VS Arena launch (`mew.vs.startMatch(p1, p2, 'hotseat', 'four_pillars')`),
         2v2 Human P1/P2 (`p2PlayerBrain=true`, `facAlign=true`)
       - Pop-Out Multi-Line Lua Script Editor (`script_editor` show/hide + `mew.ui.scriptShow/Hide`)
         and real multi-line `\n` Lua evaluation (`mew.combat.inspect()` with line comments)
       - F8 Console HUD & F9 Win32 VS Draft Lobby (banners, room code, visibility toggle)
       - Live BoardSync Desync & Recovery (`encodeSnapshot` -> `testInjectDrift` -> `diffSnapshot` -> `applyHostSnapshot` convergence)
       - Live Portable `MTMA` Injection (`mew.sync.injectPortableAction`) + TCP VS Host/Peer sync
       - Live Co-op Handshake (`COOP_HELLO` -> `COOP_SEAT` -> `COOP_MAP_VOTE` -> `COOP_MOD_SYNC`)
         + Separate-House `mew.cats.rawBlobHex` -> `coop.spawnRemoteCat` allied faction-1 clone spawn
       - Post-KO Match-End Turn Freeze Proof (1v1 VS lethal KO -> `winnerTeam == 1`, `matchOver == true`,
         `isFrozen == true` -> 2.5s sleep -> `turnCount` does NOT advance & P1 survivor stays alive)
       - `Clear Arena` -> `Rematch` -> KO -> `Clear Arena` -> `Rematch` Corpse-UAF (`0x125861`) Stress Proof
         (`isClearedIdle == true`, zero turn advance while idle, 0 crashes, 0 native errors)
       - Live End-to-End Internet Matchmaking & WebSocket Relay inside `Mewgenics.exe` against
         `node server/matchmaker/local_relay.mjs` (`matchmaker_set_server` -> `matchmaker_quickmatch`
         paired with Python `SimpleWebSocketClient` -> bidirectional `VS_HELLO` JSON + `MTMA` action
         relay frame + `4 KB` binary `MTMC` `CatBlob` verified via `EventBus` & `VsTransport` -> `matchmaker_disconnect`)
       - Clean Save-Isolated Return (`leave_vs_arena` -> `inVsBattle == false`, `activeScene == "MainMenu"`, 0 errors)
  4. Closes Mewgenics cleanly via WM_CLOSE (Dev RPC QUIT) and removes staged test plugins & temporary steam_appid.txt.

Usage:
    python tools/run_live_tests.py [--game-dir PATH] [--save-prefix NAME] [--no-sync-lua] [--keep-open]
"""

from __future__ import annotations

import argparse
import base64
import hashlib
import json
import os
import pathlib
import queue
import shutil
import socket
import struct
import subprocess
import sys
import threading
import time
import zlib
from typing import Any

REPO_ROOT = pathlib.Path(__file__).resolve().parent.parent
TOOLS_DIR = os.path.dirname(os.path.abspath(__file__))
if TOOLS_DIR not in sys.path:
    sys.path.insert(0, TOOLS_DIR)

from mew_ctl import rpc_call, rpc_json  # noqa: E402
from mp_bridge import (  # noqa: E402
    SimpleWebSocketClient,
    build_ws_url,
    http_request_json,
)

DEFAULT_GAME_DIRS = [
    r"C:\Program Files (x86)\Steam\steamapps\common\Mewgenics",
    r"C:\Program Files\Steam\steamapps\common\Mewgenics",
    r"D:\SteamLibrary\steamapps\common\Mewgenics",
]

SAMPLE_PLUGIN_BINARIES = (
    REPO_ROOT / "samples" / "native_plugin_c" / "sample_plugin.dll",
    REPO_ROOT / "samples" / "native_plugin_csharp" / "SamplePluginCSharp.dll",
)

LOCAL_RELAY_MJS = REPO_ROOT / "server" / "matchmaker" / "local_relay.mjs"


def find_game_dir(override: str | None) -> pathlib.Path:
    if override:
        p = pathlib.Path(override)
        if (p / "Mewgenics.exe").is_file():
            return p
    env_dir = os.environ.get("MEWGENICS_DIR")
    if env_dir and (pathlib.Path(env_dir) / "Mewgenics.exe").is_file():
        return pathlib.Path(env_dir)
    for d in DEFAULT_GAME_DIRS:
        p = pathlib.Path(d)
        if (p / "Mewgenics.exe").is_file():
            return p
    raise FileNotFoundError("Mewgenics.exe not found; pass --game-dir or set MEWGENICS_DIR")


def sync_repo_lua_mods_and_arenas(game_dir: pathlib.Path) -> tuple[int, int]:
    """Copy packaged `mod/lua_mods/*` and `mod/arenas/*` into `<game_dir>` so runtime assets match repo HEAD."""
    src_root = REPO_ROOT / "mod" / "lua_mods"
    dst_root = game_dir / "lua_mods"
    synced_mods = 0
    if src_root.is_dir():
        dst_root.mkdir(parents=True, exist_ok=True)
        for item in sorted(src_root.iterdir()):
            if item.name.startswith("."):
                continue
            target = dst_root / item.name
            if item.is_dir():
                target.mkdir(parents=True, exist_ok=True)
                for sub in sorted(item.rglob("*")):
                    if sub.is_file():
                        rel = sub.relative_to(item)
                        out_f = target / rel
                        out_f.parent.mkdir(parents=True, exist_ok=True)
                        shutil.copy2(sub, out_f)
                synced_mods += 1
            elif item.is_file() and item.suffix.lower() == ".lua":
                shutil.copy2(item, target)
                synced_mods += 1

    arenas_src = REPO_ROOT / "mod" / "arenas"
    arenas_dst = game_dir / "arenas"
    synced_arenas = 0
    if arenas_src.is_dir():
        arenas_dst.mkdir(parents=True, exist_ok=True)
        for af in sorted(arenas_src.iterdir()):
            if af.is_file() and not af.name.startswith("."):
                shutil.copy2(af, arenas_dst / af.name)
                synced_arenas += 1

    return synced_mods, synced_arenas


def stage_sample_plugins(game_dir: pathlib.Path) -> tuple[list[pathlib.Path], bool]:
    """Stage compiled C and NativeAOT C# sample plugins into `<game_dir>/mods/plugins/`."""
    plugins_dir = game_dir / "mods" / "plugins"
    created_dir = not plugins_dir.exists()
    plugins_dir.mkdir(parents=True, exist_ok=True)

    staged: list[pathlib.Path] = []
    for src_dll in SAMPLE_PLUGIN_BINARIES:
        assert src_dll.is_file(), f"Compiled sample plugin missing (run its build.bat first): {src_dll}"
        dst_dll = plugins_dir / src_dll.name
        existed_before = dst_dll.exists()
        shutil.copy2(src_dll, dst_dll)
        if not existed_before:
            staged.append(dst_dll)
    return staged, created_dir


def cleanup_staged_plugins(game_dir: pathlib.Path, staged: list[pathlib.Path], created_dir: bool) -> None:
    """Remove only the exact sample plugin DLL files staged by this test run."""
    for dll_path in staged:
        for _ in range(8):
            try:
                if dll_path.is_file():
                    dll_path.unlink()
                break
            except PermissionError:
                time.sleep(0.25)
    plugins_dir = game_dir / "mods" / "plugins"
    if created_dir and plugins_dir.is_dir():
        try:
            if not any(plugins_dir.iterdir()):
                plugins_dir.rmdir()
        except OSError:
            pass


def wait_for(desc: str, predicate, timeout: float = 20.0, interval: float = 0.25, proc=None):
    deadline = time.monotonic() + timeout
    last_err = None
    while time.monotonic() < deadline:
        if proc is not None and proc.poll() is not None:
            raise RuntimeError(f"Mewgenics.exe exited early with code {proc.returncode} while waiting for {desc}")
        try:
            val = predicate()
            if val:
                return val
        except Exception as e:
            last_err = e
        time.sleep(interval)
    raise TimeoutError(f"Timed out waiting for {desc} (last={last_err})")


def recv_exact(sock: socket.socket, n: int) -> bytes:
    buf = b""
    while len(buf) < n:
        chunk = sock.recv(n - len(buf))
        if not chunk:
            raise EOFError("TCP peer closed")
        buf += chunk
    return buf


def send_frame(sock: socket.socket, msg_type: str, payload: str) -> None:
    tb = msg_type.encode("utf-8")
    pb = payload.encode("utf-8")
    total = 2 + len(tb) + len(pb)
    sock.sendall(struct.pack("<IH", total, len(tb)) + tb + pb)


def recv_frame(sock: socket.socket) -> tuple[str, str]:
    total = struct.unpack("<I", recv_exact(sock, 4))[0]
    body = recv_exact(sock, total)
    tlen = struct.unpack("<H", body[:2])[0]
    return body[2:2 + tlen].decode("utf-8"), body[2 + tlen:].decode("utf-8", errors="replace")


def parse_kv(payload: str) -> dict[str, str]:
    out: dict[str, str] = {}
    for item in payload.split(";"):
        if "=" in item:
            k, v = item.split("=", 1)
            out[k] = v
    return out


def eval_lua(code: str, port: int) -> str:
    """Evaluate single-line or multi-line (`\\n`) Lua on Mewgenics's main thread via JSON Dev RPC."""
    res = rpc_json("eval", {"code": code}, port=port)
    assert res.get("ok"), f"Lua EVAL failed ({res.get('error')}): {code}"
    return str(res.get("result", ""))


def build_mtmc_cat_blob_packet(save_id: int, cat_name: str, blob_size: int = 4096) -> tuple[bytes, bytes]:
    """
    Build a valid `MTMC` v1 + IEEE CRC32 binary CatBlob payload matching `VsTransport.TryBuildCatBlobPayload`,
    plus its outer `VsTransport.BuildWireFrame("MTM_CAT_BLOB", payload)` binary WebSocket frame.
    """
    blocks: list[bytes] = []
    counter = 0
    total = 0
    while total < blob_size:
        digest = hashlib.sha256(struct.pack("<II", 0x4D544D43, counter)).digest()
        take = min(len(digest), blob_size - total)
        blocks.append(digest[:take])
        total += take
        counter += 1
    lz4_blob = b"".join(blocks)
    assert len(lz4_blob) == blob_size

    name_bytes = cat_name.encode("utf-8")
    header = struct.pack("<4sBBHQI", b"MTMC", 1, 0, len(name_bytes), save_id, len(lz4_blob))
    body_no_crc = header + name_bytes + lz4_blob
    crc = zlib.crc32(body_no_crc) & 0xFFFFFFFF
    mtmc_payload = body_no_crc + struct.pack("<I", crc)

    msg_type_bytes = b"MTM_CAT_BLOB"
    wire_total_len = 2 + len(msg_type_bytes) + len(mtmc_payload)
    wire_frame = struct.pack("<IH", wire_total_len, len(msg_type_bytes)) + msg_type_bytes + mtmc_payload
    return mtmc_payload, wire_frame


class EphemeralLocalRelay:
    """Spawns `node server/matchmaker/local_relay.mjs --host 127.0.0.1 --port 0` with guaranteed teardown."""

    def __init__(self) -> None:
        assert LOCAL_RELAY_MJS.is_file(), f"Missing local matchmaker relay script: {LOCAL_RELAY_MJS}"
        self.proc: subprocess.Popen[str] | None = None
        self.http_origin: str = ""
        self.ws_origin: str = ""
        self.port: int = 0
        self._ready_q: queue.Queue[dict[str, Any]] = queue.Queue()
        self._stderr_lines: list[str] = []
        self._threads: list[threading.Thread] = []

    def start(self, timeout: float = 10.0) -> EphemeralLocalRelay:
        proc = subprocess.Popen(
            ["node", str(LOCAL_RELAY_MJS), "--host", "127.0.0.1", "--port", "0"],
            cwd=str(REPO_ROOT),
            stdout=subprocess.PIPE,
            stderr=subprocess.PIPE,
            text=True,
            encoding="utf-8",
            errors="replace",
        )
        self.proc = proc

        def _read_out() -> None:
            assert proc.stdout is not None
            for line in proc.stdout:
                s = line.strip()
                if not s:
                    continue
                try:
                    obj = json.loads(s)
                    if isinstance(obj, dict) and obj.get("event") == "local_relay_listening":
                        self._ready_q.put(obj)
                except json.JSONDecodeError:
                    pass

        def _read_err() -> None:
            assert proc.stderr is not None
            for line in proc.stderr:
                self._stderr_lines.append(line.rstrip())

        t1 = threading.Thread(target=_read_out, daemon=True)
        t2 = threading.Thread(target=_read_err, daemon=True)
        t1.start()
        t2.start()
        self._threads = [t1, t2]

        try:
            ready = self._ready_q.get(timeout=timeout)
        except queue.Empty as exc:
            rc = proc.poll()
            err_tail = "\n".join(self._stderr_lines[-20:])
            self.stop()
            raise RuntimeError(
                f"local_relay.mjs did not emit listening banner within {timeout}s (rc={rc}):\n{err_tail}"
            ) from exc

        self.http_origin = str(ready["httpOrigin"])
        self.ws_origin = str(ready["wsOrigin"])
        self.port = int(self.http_origin.rsplit(":", 1)[1])
        return self

    def stop(self) -> None:
        proc = self.proc
        self.proc = None
        if proc is None:
            return
        try:
            if proc.poll() is None:
                proc.terminate()
                try:
                    proc.wait(timeout=5.0)
                except subprocess.TimeoutExpired:
                    proc.kill()
                    proc.wait(timeout=5.0)
        finally:
            if proc.stdout is not None:
                proc.stdout.close()
            if proc.stderr is not None:
                proc.stderr.close()
            for t in self._threads:
                if t.is_alive():
                    t.join(timeout=2.0)
            self._threads.clear()


def assert_zero_native_errors(port: int, step_label: str) -> None:
    errs = rpc_call("ERRORS", port=port).get("errors", [])
    assert len(errs) == 0, f"Captured native/Lua errors after {step_label}: {errs}"


def main() -> int:
    ap = argparse.ArgumentParser(description="Zero-mouse, zero-dev_mode automated live verification for ModTheMew v0.11.0")
    ap.add_argument("--game-dir", help="Path to Mewgenics install directory")
    ap.add_argument("--rpc-port", type=int, default=19429)
    ap.add_argument("--vs-port", type=int, default=19425)
    ap.add_argument("--coop-port", type=int, default=19462)
    ap.add_argument("--save-prefix", help="Optional v1.2+ isolated save prefix passed via -savefilename <name>")
    ap.add_argument("--no-sync-lua", action="store_true", help="Do not sync repo mod/lua_mods/ and mod/arenas/ before launch")
    ap.add_argument("--keep-open", action="store_true", help="Leave game open after tests finish")
    args = ap.parse_args()

    game_dir = find_game_dir(args.game_dir)
    exe = game_dir / "Mewgenics.exe"
    appid_file = game_dir / "steam_appid.txt"
    created_appid = False
    staged_plugins: list[pathlib.Path] = []
    created_plugins_dir = False
    storage_backups: dict[pathlib.Path, bytes | None] = {}
    proc = None

    # 1. Verify single-folder mods/ layout (no stray root MinHook/sqlite DLLs)
    assert not (game_dir / "MinHook.x64.dll").exists(), "Found stray root MinHook.x64.dll"
    assert not (game_dir / "e_sqlite3.dll").exists(), "Found stray root e_sqlite3.dll"
    for req in ("ModTheMewBoot.dll", "ModTheMew.dll", "e_sqlite3.dll"):
        assert (game_dir / "mods" / req).is_file(), f"Missing mods/{req}"
    print("[PASS] Single-folder mods/ layout verified (zero stray root DLLs)")

    if not args.no_sync_lua:
        n_mods, n_arenas = sync_repo_lua_mods_and_arenas(game_dir)
        print(
            f"[INFO] Synced {n_mods} Lua mod package(s)/script(s) -> {game_dir / 'lua_mods'} "
            f"and {n_arenas} arena file(s) -> {game_dir / 'arenas'}"
        )

    try:
        # Preserve player mod_storage files touched by live automated probes so repeated test runs stay idempotent
        for st_name in ("prestige_gauntlet.json", "raid_events.json"):
            st_path = game_dir / "mod_storage" / st_name
            storage_backups[st_path] = st_path.read_bytes() if st_path.is_file() else None
            if st_path.is_file():
                st_path.unlink()

        staged_plugins, created_plugins_dir = stage_sample_plugins(game_dir)
        print(f"[INFO] Staged {len(staged_plugins)} sample native plugin(s) into {game_dir / 'mods' / 'plugins'}")

        if not appid_file.exists():
            appid_file.write_text("686060", encoding="ascii")
            created_appid = True

        env = os.environ.copy()
        env["MODTHEMEW_DEV_RPC"] = "1"
        env["MODTHEMEW_DEV_RPC_PORT"] = str(args.rpc_port)
        env["MODTHEMEW_AUTO_DISMISS_DIALOGS"] = "1"

        # v0.7.0 Zero-`-dev_mode` retail launch (no `-dev_mode`, no `-enable_debugconsole`)
        launch_cmd = [str(exe)]
        if args.save_prefix:
            launch_cmd.extend(["-savefilename", args.save_prefix])
        assert "-dev_mode" not in launch_cmd, "v0.7.0 live verification must launch WITHOUT -dev_mode"

        creationflags = getattr(subprocess, "DETACHED_PROCESS", 0) | getattr(subprocess, "CREATE_NEW_PROCESS_GROUP", 0)
        proc = subprocess.Popen(
            launch_cmd,
            cwd=str(game_dir),
            env=env,
            stdin=subprocess.DEVNULL,
            stdout=subprocess.DEVNULL,
            stderr=subprocess.DEVNULL,
            creationflags=creationflags,
        )
        save_note = f", -savefilename {args.save_prefix}" if args.save_prefix else ""
        print(
            f"[INFO] Launched Mewgenics.exe WITHOUT -dev_mode (PID={proc.pid}{save_note}) "
            f"with Dev RPC :{args.rpc_port} & native error auto-capture"
        )

        # 2. Wait for Dev RPC ready & verify 124/124 resolver, 16/16 combat/campaign hooks, Lua mods, APIs, and 2 Native Plugins
        ping = wait_for("Dev RPC PING", lambda: rpc_call("PING", port=args.rpc_port), timeout=30.0, proc=proc)
        assert ping.get("ok"), f"PING failed: {ping}"
        status = rpc_call("STATUS", port=args.rpc_port)

        res_ok = status.get("resolverResolved", status.get("resolverOk", 0))
        res_total = status.get("resolverTotal", 0)
        p5_hooks = status.get("phase5Hooks")
        if p5_hooks is None:
            p5_hooks = int(eval_lua("local p=mew.hooks.phase5(); return tostring(p and p.installed or 0)", args.rpc_port) or "0")

        native_plugins = status.get("nativePluginCount")
        if native_plugins is None:
            native_plugins = int(eval_lua("return tostring(mew.mods.plugins())", args.rpc_port) or "0")

        sdk_hooks = status.get("sdkHooks")
        if sdk_hooks is None:
            sdk_hooks = int(eval_lua("local s=mew.hooks.sdk(); return tostring(s and s.installed or 0)", args.rpc_port) or "0")

        mew_ver = eval_lua("return tostring(mew.version)", args.rpc_port)
        print(
            f"[PASS] Startup STATUS v{mew_ver}: resolver={res_ok}/{res_total} phase5Hooks={p5_hooks} "
            f"sdkHooks={sdk_hooks} nativePlugins={native_plugins} vsArena={status.get('vsArenaInstalled')} "
            f"gonInjector={status.get('gonInjectorInstalled')} "
            f"mods={status['modsLoaded']}/{status['modsTotal']} apis={status['apis']} rng={status['rngHash']}"
        )

        assert mew_ver == "0.11.0", f"Expected mew.version == '0.11.0', got {mew_ver!r}"
        assert res_ok == res_total and res_total >= 124, f"Expected 124/124 GameResolver targets, got {res_ok}/{res_total}"
        assert int(p5_hooks) >= 16, f"Expected 16/16 combat/campaign hooks installed, got {p5_hooks}"
        assert int(sdk_hooks) >= 18, f"Expected 18/18 Lua SDK hooks installed, got {sdk_hooks}"
        assert status.get("vsArenaInstalled") is True, f"VsArena not installed: {status}"
        assert status.get("gonInjectorInstalled") is True, f"GonInjector not installed: {status}"
        assert status["modsLoaded"] == status["modsTotal"] and status["modsLoaded"] >= 12, (
            f"Expected 12/12 Lua mods/scripts loaded, got {status['modsLoaded']}/{status['modsTotal']}"
        )
        assert int(status["apis"]) >= 9, f"Expected >= 9 shared Lua APIs registered, got {status['apis']}"
        assert int(native_plugins) == 2, f"Expected nativePluginCount == 2, got {native_plugins}"

        c_plugin_res = eval_lua("return tostring(mew.sample and mew.sample.sample_add('19,23'))", args.rpc_port)
        cs_plugin_res = eval_lua("return tostring(mew.csharp_sample and mew.csharp_sample.sample_mul('6,7'))", args.rpc_port)
        assert c_plugin_res == "42", f"MSVC C sample plugin failed: expected '42', got {c_plugin_res!r}"
        assert cs_plugin_res == "42", f"NativeAOT C# sample plugin failed: expected '42', got {cs_plugin_res!r}"
        print(f"[PASS] Live Native Plugin SDK v2 (55 boot exports) verified: C sample_add={c_plugin_res}, C# sample_mul={cs_plugin_res}")

        mods_and_apis = eval_lua(
            "local j = mew.json.decode(mew.json.encode({ ver = '0.11.0', ok = true, nums = { 1, 2, 3 } })); "
            "return tostring("
            "  type(j) == 'table' and j.ver == '0.11.0' and j.ok == true and j.nums[3] == 3 and "
            "  mew.mods.isLoaded('difficulty_rework_demo') and mew.api.get('difficulty_rework') ~= nil and "
            "  mew.mods.isLoaded('custom_class_chronomancer') and mew.api.get('chronomancer_class') ~= nil and "
            "  mew.mods.isLoaded('prestige_gauntlet') and mew.api.get('prestige_gauntlet') ~= nil and "
            "  mew.mods.isLoaded('raid_events') and mew.api.get('raid_events') ~= nil and "
            "  mew.mods.isLoaded('tournament_arena') and mew.api.get('tournament_arena') ~= nil and "
            "  mew.mods.isLoaded('coop_campaign') and mew.api.get('coop_campaign') ~= nil"
            ")",
            args.rpc_port,
        )
        assert mods_and_apis == "true", f"v0.11.0 mew.json / difficulty_rework_demo / custom_class_chronomancer / prestige_gauntlet / raid_events / tournament_arena / coop_campaign failed: {mods_and_apis}"

        # 3. Verify mod.config / mod.storage round-trip & pointer-free MTMA ActionCodec round-trip
        storage_rt = eval_lua(
            "local r = mew.api.get('vs_roster'); "
            "local prev = r.getPreferences().maxTotalStats; "
            "r.setPreferences({ maxTotalStats = 177 }); "
            "local cfgOk = (r.getPreferences().maxTotalStats == 177); "
            "r.setPreferences({ maxTotalStats = prev }); "
            "local coop = mew.api.get('coop_campaign'); "
            "local prevHist = #coop.getReconcileHistory(); "
            "coop.reconcileRun('live_probe', { runId = 'probe_070', coinsDelta = 11 }); "
            "local stOk = (#coop.getReconcileHistory() == prevHist + 1); "
            "coop.clearReconcileHistory(); "
            "return tostring(cfgOk and stOk)",
            args.rpc_port,
        )
        assert storage_rt == "true", f"mod.config / mod.storage round-trip failed: {storage_rt}"

        codec_rt = eval_lua(
            "local hex = mew.sync.encodeAction({ "
            "  actionKind = 2, slotKind = 2, slotIndex = 1, abilityGonName = 'PowerPaw', "
            "  actorIndex = 0, actorSaveId = '7', tileX = 4, tileY = 5, "
            "  orientX = 1, orientY = 0, facingX = 1, facingY = 0 "
            "}); "
            "local dec = mew.sync.decodeAction(hex); "
            "return tostring(dec ~= nil and dec.abilityGonName == 'PowerPaw' and dec.tileX == 4 and dec.tileY == 5 and dec.orientX == 1)",
            args.rpc_port,
        )
        assert codec_rt == "true", f"mew.sync.encodeAction/decodeAction round-trip failed: {codec_rt}"
        print("[PASS] Verified mod.config + mod.storage persistence & MTMA pointer-free ActionCodec round-trip")

        # 4. Built-In Native Title Screen `VERSUS / CO-OP` Button (zero `-dev_mode`, zero mouse!)
        def poll_title_screen_ready():
            ms = rpc_json("menu_state", port=args.rpc_port)
            menu = ms.get("menu") if isinstance(ms.get("menu"), dict) else {}
            if menu.get("titleButtonInjected") is True and menu.get("activeScene") == "MainMenu":
                return menu
            return None

        title_menu = wait_for(
            "MainMenu activeScene + native 'VERSUS / CO-OP' titleButtonInjected",
            poll_title_screen_ready,
            timeout=90.0,
            interval=0.4,
            proc=proc,
        )
        assert title_menu.get("hooksOk") is True, f"InGameMenu hooksOk false: {title_menu}"
        assert "houseButtonInjected" in title_menu, f"Expected houseButtonInjected in menu_state: {title_menu}"
        print(f"[PASS] Reached retail MainMenu without -dev_mode: {title_menu}")

        vs_btns = wait_for(
            "'VERSUS / CO-OP' in live SWF buttons list",
            lambda: [
                b for b in rpc_call("BUTTONS", port=args.rpc_port).get("buttons", [])
                if "versus / co-op" in (b.get("name", "") + " " + b.get("label", "")).lower()
            ],
            timeout=10.0,
            proc=proc,
        )
        print(f"[PASS] Discovered native Title Screen button in-process: {vs_btns}")

        click_vs_res = rpc_json("click", {"button": "VERSUS / CO-OP"}, port=args.rpc_port)
        assert click_vs_res.get("ok"), f"In-process CLICK 'VERSUS / CO-OP' failed: {click_vs_res}"

        def poll_in_vs_battle():
            ms = rpc_json("menu_state", port=args.rpc_port)
            menu = ms.get("menu") if isinstance(ms.get("menu"), dict) else {}
            if menu.get("inVsBattle") is True and menu.get("activeScene") == "Battle":
                return menu
            return None

        battle_menu = wait_for(
            "inVsBattle == true and activeScene == 'Battle' after clicking 'VERSUS / CO-OP'",
            poll_in_vs_battle,
            timeout=20.0,
            proc=proc,
        )
        assert battle_menu.get("originScene") == "MainMenu", f"Expected originScene == 'MainMenu', got {battle_menu}"
        assert_zero_native_errors(args.rpc_port, "Title Screen 'VERSUS / CO-OP' Battle launch")
        print(f"[PASS] Zero-mouse native 'VERSUS / CO-OP' Title button launched save-isolated Battle scene: {battle_menu}")

        # 5. Launch Symmetric VS Arena (`four_pillars`) & verify 2v2 Human P1/P2
        arenas_csv = eval_lua("return table.concat(mew.vs.listArenas(), ',')", args.rpc_port)
        for req_arena in ("open_pit", "four_pillars", "twin_bridges"):
            assert req_arena in arenas_csv.split(","), f"Missing arena preset {req_arena!r} in {arenas_csv!r}"

        start_arena = eval_lua(
            "local ret = mew.cats.retired(); "
            "if #ret < 4 then return 'ERR:need_4_retired_cats:' .. tostring(#ret) end; "
            "mew.vs.setHumanP2(true); "
            "mew.vs.setTournamentAi(false); "
            "mew.vs.setAutoEnd(false); "
            "local p1 = { ret[1].id, ret[2].id }; "
            "local p2 = { ret[3].id, ret[4].id }; "
            "local ok = mew.vs.startMatch(p1, p2, 'hotseat', 'four_pillars'); "
            "return tostring(ok)",
            args.rpc_port,
        )
        assert start_arena == "true", f"mew.vs.startMatch(..., 'four_pillars') failed: {start_arena}"

        def poll_clean_vs_arena():
            probe = eval_lua(
                "local all = mew.combat.all(); "
                "local c1, c2, liveTotal, p2HumanOk, facAlignOk = 0, 0, 0, true, true; "
                "for _, f in ipairs(all) do "
                "  local insp = mew.combat.inspect(f.ptr); "
                "  if not f.isDead and not f.isObject and not f.isStatic and (f.faction == 1 or f.faction == 2) and (not insp or not insp.dead) then "
                "    liveTotal = liveTotal + 1; "
                "    if f.faction == 1 then "
                "      c1 = c1 + 1; "
                "      if not insp or insp.brainFaction ~= 1 or insp.displayedFaction ~= 1 then facAlignOk = false end; "
                "    elseif f.faction == 2 then "
                "      c2 = c2 + 1; "
                "      if not insp or insp.brainFaction ~= 2 or insp.displayedFaction ~= 2 then facAlignOk = false end; "
                "      if not insp or not string.find(tostring(insp.brainType or ''), 'PlayerBrain', 1, true) then p2HumanOk = false end; "
                "    end; "
                "  end; "
                "end; "
                "return string.format('total=%d|p1=%d|p2=%d|facAlign=%s|p2PlayerBrain=%s', "
                "  liveTotal, c1, c2, tostring(facAlignOk), tostring(p2HumanOk))",
                args.rpc_port,
            )
            return probe if probe == "total=4|p1=2|p2=2|facAlign=true|p2PlayerBrain=true" else None

        arena_res = wait_for("Symmetric VS Arena ('four_pillars') 2v2 Human P1/P2 state", poll_clean_vs_arena, timeout=10.0, proc=proc)
        combat_status = wait_for(
            "VS Arena TurnControl cache + activeTurn",
            lambda: st if st_ok(st := rpc_call("STATUS", port=args.rpc_port)) else None,
            timeout=10.0,
            proc=proc,
        )
        assert_zero_native_errors(args.rpc_port, "Symmetric VS Arena startMatch ('four_pillars')")
        print(
            f"[PASS] Symmetric VS Arena ('four_pillars') verified ({arenas_csv}): {arena_res}, "
            f"activeTurn='{combat_status['activeTurn']}', board={combat_status['boardHash']}"
        )

        # 6. Pop-Out Multi-Line Lua Script Editor, Multi-Line `\n` Eval (`mew.combat.inspect()`), F8 HUD & F9 VS Lobby
        se_show = rpc_json("script_editor", {"visible": True}, port=args.rpc_port)
        assert se_show.get("ok") is True and se_show.get("visible") is True, f"script_editor(true) failed: {se_show}"
        se_hide = rpc_json("script_editor", {"visible": False}, port=args.rpc_port)
        assert se_hide.get("ok") is True and se_hide.get("visible") is False, f"script_editor(false) failed: {se_hide}"

        multiline_lua = (
            "-- Real multi-line Lua snippet with line comments and \\n newlines\n"
            "mew.ui.scriptShow()\n"
            "mew.ui.scriptHide()\n"
            "local i = mew.combat.inspect()\n"
            "local ok = (i ~= nil and #(i.components or {}) > 0 and #(i.abilities or {}) > 0)\n"
            "if not ok then\n"
            "  return 'nil'\n"
            "end\n"
            "return string.format('%s|hp=%d/%d|comps=%d|abils=%d|brain=%s',\n"
            "  tostring(i.name), i.hp or 0, i.maxHp or 0,\n"
            "  #(i.components or {}), #(i.abilities or {}), tostring(i.brainType or ''))"
        )
        inspect_summary = eval_lua(multiline_lua, args.rpc_port)
        assert inspect_summary != "nil" and "|comps=0|" not in inspect_summary, (
            f"Multi-line Lua mew.combat.inspect() returned incomplete data: {inspect_summary!r}"
        )
        print(f"[PASS] Pop-Out Multi-Line Script Editor & multi-line Lua eval verified: {inspect_summary}")

        board_sz = eval_lua(
            "mew.ui.show(); return tostring(mew.combat.boardSize().width .. 'x' .. mew.combat.boardSize().height)",
            args.rpc_port,
        )
        assert wait_for("HUD visible", lambda: rpc_call("STATUS", port=args.rpc_port).get("hudVisible"), timeout=5.0) is True
        eval_lua("mew.ui.hide()", args.rpc_port)

        banner_rpc = rpc_json("lobby_banner", {"text": "MODTHEMEW V0.7.0 LIVE CHECK", "kind": 3}, port=args.rpc_port)
        assert banner_rpc.get("ok") is True, f"lobby_banner RPC failed: {banner_rpc}"
        lobby_check = eval_lua(
            "mew.ui.lobbyRefresh(); "
            "mew.ui.lobbySetRoomCode('MEW7'); "
            "mew.ui.lobbySetBanner('READY', 3); "
            "local visOn = mew.ui.lobbyVisible(true); "
            "local visOff = mew.ui.lobbyVisible(false); "
            "mew.ui.lobbySetBanner('', 0); "
            "return tostring(visOn) .. ':' .. tostring(visOff)",
            args.rpc_port,
        )
        assert lobby_check == "true:false", f"Win32 F9 VS Lobby toggle failed: {lobby_check}"
        print(f"[PASS] F8 Console HUD & F9 VS Draft Lobby (banners + room code) verified (boardSize={board_sz}, lobby={lobby_check})")

        # 7. Live BoardSync Desync Injection & Host-Authoritative Snapshot Convergence (`MTMB` v1)
        boardsync_out = eval_lua(
            "local p1 = mew.combat.players()[1] or mew.combat.all()[1]; "
            "if not p1 then return 'ERR:no_fighter' end; "
            "local hostHex = mew.sync.encodeSnapshot(); "
            "local drifted = mew.sync.testInjectDrift(p1.ptr, -5, 1, true); "
            "local diff = mew.sync.diffSnapshot(hostHex); "
            "local wasOutOfSync = (diff ~= nil and diff.inSync == false); "
            "local res = mew.sync.applyHostSnapshot(hostHex); "
            "local converged = (type(res) == 'table' and (res.converged == true or res.Converged == true)); "
            "local diffAfter = mew.sync.diffSnapshot(hostHex); "
            "local nowInSync = (diffAfter ~= nil and diffAfter.inSync == true); "
            "return string.format('drifted=%s|outOfSync=%s|converged=%s|inSyncAfter=%s', "
            "  tostring(drifted), tostring(wasOutOfSync), tostring(converged), tostring(nowInSync))",
            args.rpc_port,
        )
        assert boardsync_out == "drifted=true|outOfSync=true|converged=true|inSyncAfter=true", (
            f"Live BoardSync desync/recovery failed: {boardsync_out}"
        )
        print(f"[PASS] Live BoardSync MTMB v1 desync detection & host-snapshot convergence verified: {boardsync_out}")

        # 8. Live Portable `MTMA` Action Injection (`mew.sync.injectPortableAction`) + TCP VS Sync
        turns_before_mtma = rpc_call("STATUS", port=args.rpc_port)["turns"]
        mtma_inject = eval_lua(
            "local actor = mew.combat.activeFighter(); "
            "local hex = mew.sync.encodeAction({ actionKind = 3, facingX = 1, facingY = 0 }); "
            "local ok, detail = mew.sync.injectPortableAction(hex, actor); "
            "return tostring(ok) .. ':' .. tostring(detail or '')",
            args.rpc_port,
        )
        assert mtma_inject.startswith("true:"), f"mew.sync.injectPortableAction failed: {mtma_inject}"
        after_mtma = wait_for(
            "portable MTMA injected EndTurn to advance turn",
            lambda: st if (st := rpc_call("STATUS", port=args.rpc_port)).get("turns", 0) > turns_before_mtma else None,
            timeout=10.0,
            proc=proc,
        )
        print(f"[PASS] Live pointer-free MTMA injectPortableAction advanced turn: {turns_before_mtma} -> {after_mtma['turns']}")

        active_actor = after_mtma.get("activeTurn") or eval_lua("return mew.combat.activeFighter()", args.rpc_port)
        ev_host = eval_lua(f"local vs=mew.api.get('hotseat_vs'); return tostring(vs.startNetHost({args.vs_port}))", args.rpc_port)
        assert ev_host == "true", f"startNetHost failed: {ev_host}"

        with socket.create_connection(("127.0.0.1", args.vs_port), timeout=5.0) as sock:
            sock.settimeout(5.0)
            mt, pl = recv_frame(sock)
            assert mt == "VS_HELLO", f"Expected VS_HELLO, got {mt}"
            kv = parse_kv(pl)
            send_frame(sock, "VS_HELLO", f"ver=0.7.0;seat=2;rng={kv.get('rng','0')};board={kv.get('board','0')}")
            mt2, _pl2 = recv_frame(sock)
            assert mt2 == "VS_ACK", f"Expected VS_ACK, got {mt2}"
            send_frame(sock, "VS_SYNC_HASH", f"turn=1;board={kv.get('board','0')};rng={kv.get('rng','0')};units={kv.get('units','0')}")

            turns_before = rpc_call("STATUS", port=args.rpc_port)["turns"]
            cur_actor = rpc_call("STATUS", port=args.rpc_port).get("activeTurn") or active_actor
            send_frame(sock, "VS_ACTION", f"actor={cur_actor};kind=3;tx=0;ty=0;ox=0;oy=0;fx=1;fy=0;abil=0x0")

            next_st = wait_for(
                "remote TCP VS_ACTION EndTurn to advance turn",
                lambda: st if (st := rpc_call("STATUS", port=args.rpc_port)).get("turns", 0) > turns_before else None,
                timeout=10.0,
                proc=proc,
            )
            print(
                f"[PASS] Live TCP VS sync + remote EndTurn injection: turn {turns_before} -> {next_st['turns']} "
                f"(activeTurn '{cur_actor}' -> '{next_st['activeTurn']}')"
            )

        eval_lua("local vs=mew.api.get('hotseat_vs'); if vs and vs.stop then vs.stop() else mew.net.disconnect() end", args.rpc_port)

        # 9. Live Co-op Campaign Handshake, Route Voting, COOP_MOD_SYNC & Separate-House CatBlob Spawn
        coop_host_ok = eval_lua(
            "local coop = mew.api.get('coop_campaign'); "
            "_G.__coopModRecv = ''; "
            "coop.registerModSync('live_probe_mod', function(payload, meta) "
            "  _G.__coopModRecv = tostring(payload) .. '@P' .. tostring(meta.senderSeat) "
            "end); "
            f"local ok = coop.host({{ port = {args.coop_port}, houseMode = 'separate', maxPlayers = 4, playerName = 'LiveHost' }}); "
            "return tostring(ok)",
            args.rpc_port,
        )
        assert coop_host_ok == "true", f"coop.host failed: {coop_host_ok}"

        with socket.create_connection(("127.0.0.1", args.coop_port), timeout=5.0) as coop_sock:
            coop_sock.settimeout(5.0)
            send_frame(
                coop_sock,
                "COOP_HELLO",
                "houseMode=separate;maxPlayers=4;modVer=0.1.0;playerName=LivePeer;protoVer=1;steamId=",
            )
            seat_type, seat_payload = recv_frame(coop_sock)
            assert seat_type == "COOP_SEAT", f"Expected COOP_SEAT, got {seat_type}"
            seat_kv = parse_kv(seat_payload)
            assert seat_kv.get("assignedSeat") == "2", f"Expected assignedSeat=2, got {seat_payload}"

            send_frame(coop_sock, "COOP_MAP_VOTE", "nodeId=shop_right;nodeIndex=2;nodeName=Shop;round=1;seat=2")
            wait_for(
                "host receives COOP_MAP_VOTE from peer",
                lambda: eval_lua("return tostring(mew.api.get('coop_campaign').getState().mapVotes[2] or '')", args.rpc_port) == "shop_right",
                timeout=5.0,
                proc=proc,
            )
            eval_lua("mew.api.get('coop_campaign').voteMapNode('boss_left')", args.rpc_port)
            node_type, node_payload = recv_frame(coop_sock)
            if node_type == "COOP_MAP_VOTE":
                node_type, node_payload = recv_frame(coop_sock)
            assert node_type == "COOP_MAP_NODE", f"Expected COOP_MAP_NODE, got {node_type}"
            node_kv = parse_kv(node_payload)
            assert node_kv.get("nodeId") == "boss_left" and node_kv.get("tiebroken") == "1", (
                f"Expected host-tiebroken COOP_MAP_NODE boss_left, got {node_payload}"
            )

            send_frame(
                coop_sock,
                "COOP_MOD_SYNC",
                "data=S%3Ahello_from_peer;dataType=string;event=ping;modId=live_probe_mod;senderSeat=2;seq=1",
            )
            mod_sync_recv = wait_for(
                "COOP_MOD_SYNC delivery to registered handler",
                lambda: val if (val := eval_lua("return tostring(_G.__coopModRecv or '')", args.rpc_port)) == "hello_from_peer@P2" else None,
                timeout=5.0,
                proc=proc,
            )
            print(f"[PASS] Live Co-op TCP handshake, host-tiebreak route vote & COOP_MOD_SYNC verified ({mod_sync_recv})")

        coop_spawn_out = eval_lua(
            "local coop = mew.api.get('coop_campaign'); "
            "local ret = mew.cats.retired(); "
            "local pick = ret[5] or ret[#ret]; "
            "if not pick then return 'ERR:no_retired_cat' end; "
            "local blobHex = mew.cats.rawBlobHex(pick.id); "
            "if not blobHex or #blobHex < 32 then return 'ERR:empty_rawBlobHex' end; "
            "local alliesBefore = 0; "
            "for _, f in ipairs(mew.combat.all()) do if not f.isDead and f.faction == 1 then alliesBefore = alliesBefore + 1 end end; "
            "local ok, res = coop.spawnRemoteCat(blobHex, 'CoopPeerAlly', -1, -1, 2); "
            "local alliesAfter = 0; "
            "for _, f in ipairs(mew.combat.all()) do if not f.isDead and f.faction == 1 then alliesAfter = alliesAfter + 1 end end; "
            "local owner = (type(res) == 'table' and res.ptr) and coop.getCatOwner(res.ptr) or 0; "
            "coop.unregisterModSync('live_probe_mod'); "
            "coop.disconnect(); "
            "return string.format('ok=%s|fac=%s|owner=%s|delta=%d', "
            "  tostring(ok), tostring(type(res)=='table' and res.faction or 0), tostring(owner), alliesAfter - alliesBefore)",
            args.rpc_port,
        )
        assert coop_spawn_out == "ok=true|fac=1|owner=2|delta=1", (
            f"Separate-house rawBlobHex -> coop.spawnRemoteCat failed: {coop_spawn_out}"
        )
        print(f"[PASS] Live Separate-House CatBlob transfer (`mew.cats.rawBlobHex` -> `coop.spawnRemoteCat` faction=1, seat=2): {coop_spawn_out}")

        # 10. KO Match-End Turn Freeze Proof (1v1 VS -> Lethal KO -> isFrozen == true -> 2.5s sleep -> 0 extra turns & P1 survivor alive!)
        start_1v1 = eval_lua(
            "local ret = mew.cats.retired(); "
            "mew.vs.setHumanP2(true); "
            "mew.vs.setTournamentAi(false); "
            "mew.vs.setAutoEnd(false); "
            "local ok = mew.vs.startMatch({ ret[1].id }, { ret[2].id }, 'hotseat', 'open_pit'); "
            "return tostring(ok)",
            args.rpc_port,
        )
        assert start_1v1 == "true", f"1v1 mew.vs.startMatch failed: {start_1v1}"

        wait_for(
            "1v1 VS match ready (p1Alive=1, p2Alive=1)",
            lambda: st if (st := rpc_json("vs_match_state", port=args.rpc_port)).get("active")
            and st.get("p1Alive") == 1 and st.get("p2Alive") == 1 and not st.get("matchOver") else None,
            timeout=10.0,
            proc=proc,
        )

        ko_out = eval_lua(
            "_G.__koHooks = { dmg = 0, die = 0, ended = false, winner = 0, subs = {} }; "
            "table.insert(_G.__koHooks.subs, mew.hooks.postfix('combat.receiveDamage', function(ctx) "
            "  if not ctx.isPreview then _G.__koHooks.dmg = _G.__koHooks.dmg + 1 end "
            "end, 90)); "
            "table.insert(_G.__koHooks.subs, mew.hooks.postfix('combat.characterDie', function(_ctx) "
            "  _G.__koHooks.die = _G.__koHooks.die + 1 "
            "end, 90)); "
            "table.insert(_G.__koHooks.subs, mew.hooks.postfix('vs.matchEnded', function(ctx) "
            "  _G.__koHooks.ended = true; _G.__koHooks.winner = ctx.winnerTeam or 0 "
            "end, 90)); "
            "local p1, p2 = nil, nil; "
            "for _, f in ipairs(mew.combat.all()) do "
            "  if not f.isDead then "
            "    if f.faction == 1 and not p1 then p1 = f "
            "    elseif f.faction == 2 and not p2 then p2 = f end "
            "  end "
            "end; "
            "if not p1 or not p2 then return 'ERR:missing_1v1_fighters' end; "
            "mew.sync.applyTestDamage(p1.ptr, p2.ptr, math.max(1, math.floor((p2.hp or 20) / 2))); "
            "mew.sync.applyTestDamage(p1.ptr, p2.ptr, (p2.hp or 20) + 500); "
            "for _, sid in ipairs(_G.__koHooks.subs) do mew.hooks.off(sid) end; "
            "return string.format('dmg=%d|die=%d|ended=%s|winner=%d|frozen=%s', "
            "  _G.__koHooks.dmg, _G.__koHooks.die, tostring(_G.__koHooks.ended), _G.__koHooks.winner, tostring(mew.vs.isFrozen()))",
            args.rpc_port,
        )
        ko_kv = dict(part.split("=", 1) for part in ko_out.split("|") if "=" in part)
        assert int(ko_kv.get("dmg", "0")) >= 1 and int(ko_kv.get("die", "0")) >= 1, f"1v1 KO hooks did not fire: {ko_out}"
        assert ko_kv.get("ended") == "true" and int(ko_kv.get("winner", "0")) == 1, f"Expected P1 KO win: {ko_out}"

        frozen_st = wait_for(
            "vs_match_state matchOver == true & isFrozen == true & winnerTeam == 1",
            lambda: st if (st := rpc_json("vs_match_state", port=args.rpc_port)).get("winnerTeam") == 1
            and st.get("matchOver") is True and st.get("isFrozen") is True else None,
            timeout=5.0,
            proc=proc,
        )
        turn_count_after_ko = int(frozen_st["turnCount"])
        p1_hp_after_ko = int(eval_lua(
            "for _, f in ipairs(mew.combat.all()) do if not f.isDead and f.faction == 1 then return tostring(f.hp or 0) end end; return '0'",
            args.rpc_port,
        ) or "0")
        assert p1_hp_after_ko > 0, f"Expected P1 survivor HP > 0 right after KO, got {p1_hp_after_ko}"

        # Sleep 2.5s while match is frozen and assert TurnControl::NextTurn did NOT advance and survivor stayed alive
        time.sleep(2.5)
        after_sleep_st = rpc_json("vs_match_state", port=args.rpc_port)
        p1_hp_after_sleep = int(eval_lua(
            "for _, f in ipairs(mew.combat.all()) do if not f.isDead and f.faction == 1 then return tostring(f.hp or 0) end end; return '0'",
            args.rpc_port,
        ) or "0")
        assert int(after_sleep_st["turnCount"]) == turn_count_after_ko, (
            f"Post-KO Turn Freeze violated! turnCount advanced during 2.5s freeze: "
            f"{turn_count_after_ko} -> {after_sleep_st['turnCount']} ({after_sleep_st})"
        )
        assert after_sleep_st.get("isFrozen") is True and after_sleep_st.get("p1Alive") == 1, (
            f"Expected isFrozen == true and p1Alive == 1 after 2.5s freeze: {after_sleep_st}"
        )
        assert p1_hp_after_sleep > 0, f"P1 survivor died during post-KO freeze (HP={p1_hp_after_sleep})"
        eval_lua("mew.ui.lobbyVisible(false)", args.rpc_port)
        print(
            f"[PASS] Post-KO Match-End Turn Freeze verified over 2.5s: turnCount={turn_count_after_ko} (0 drift), "
            f"P1 HP={p1_hp_after_ko}->{p1_hp_after_sleep}, {ko_out}"
        )

        # 11. `Clear Arena` -> `Rematch` -> KO -> `Clear Arena` -> `Rematch` Corpse-UAF (`0x125861`) Stress Proof
        removed_1 = int(eval_lua("return tostring(mew.vs.clear())", args.rpc_port) or "0")
        assert removed_1 >= 1, f"Expected mew.vs.clear() to remove live + corpse units, removed={removed_1}"
        turns_at_clear1 = int(rpc_json("vs_match_state", port=args.rpc_port)["turnCount"])
        time.sleep(1.0)
        clear1_st = rpc_json("vs_match_state", port=args.rpc_port)
        assert clear1_st.get("isClearedIdle") is True, f"Expected isClearedIdle == true after clear(): {clear1_st}"
        assert eval_lua("return tostring(mew.vs.isClearedIdle())", args.rpc_port) == "true"
        assert int(clear1_st["turnCount"]) == turns_at_clear1, (
            f"Turn count advanced while arena was cleared idle: {turns_at_clear1} -> {clear1_st['turnCount']}"
        )

        def poll_fresh_1v1_rematch():
            probe = eval_lua(
                "local c1, c2, fullHp = 0, 0, true; "
                "for _, f in ipairs(mew.combat.all()) do "
                "  if not f.isDead and (f.hp or 0) > 0 then "
                "    if f.faction == 1 then c1 = c1 + 1 elseif f.faction == 2 then c2 = c2 + 1 end; "
                "    if (f.hp or 0) < (f.maxHp or 1) then fullHp = false end; "
                "  end; "
                "end; "
                "local st = mew.vs.state(); "
                "return string.format('p1=%d|p2=%d|fullHp=%s|winner=%d|idle=%s', "
                "  c1, c2, tostring(fullHp), st.winnerTeam or 0, tostring(mew.vs.isClearedIdle()))",
                args.rpc_port,
            )
            return probe if probe == "p1=1|p2=1|fullHp=true|winner=0|idle=false" else None

        assert eval_lua("return tostring(mew.vs.rematch())", args.rpc_port) == "true", "First mew.vs.rematch() failed"
        rematch1_probe = wait_for("Rematch #1 fresh 1v1 spawn after Clear Arena", poll_fresh_1v1_rematch, timeout=10.0, proc=proc)

        # Inflict lethal KO #2 so another dead corpse is on the board, then Clear Arena #2 -> Rematch #2
        ko2_ok = eval_lua(
            "local p1, p2 = nil, nil; "
            "for _, f in ipairs(mew.combat.all()) do "
            "  if not f.isDead then "
            "    if f.faction == 1 and not p1 then p1 = f elseif f.faction == 2 and not p2 then p2 = f end "
            "  end "
            "end; "
            "if not p1 or not p2 then return 'false' end; "
            "mew.sync.applyTestDamage(p1.ptr, p2.ptr, (p2.hp or 20) + 500); "
            "return tostring(mew.vs.state().winnerTeam == 1)",
            args.rpc_port,
        )
        assert ko2_ok == "true", f"Second KO before Clear Arena #2 failed: {ko2_ok}"
        eval_lua("mew.ui.lobbyVisible(false)", args.rpc_port)

        removed_2 = int(eval_lua("return tostring(mew.vs.clear())", args.rpc_port) or "0")
        assert removed_2 >= 1, f"Expected second mew.vs.clear() to remove units, removed={removed_2}"
        wait_for(
            "Clear Arena #2 isClearedIdle == true",
            lambda: rpc_json("vs_match_state", port=args.rpc_port).get("isClearedIdle") is True,
            timeout=5.0,
            proc=proc,
        )

        assert eval_lua("return tostring(mew.vs.rematch())", args.rpc_port) == "true", "Second mew.vs.rematch() failed"
        rematch2_probe = wait_for("Rematch #2 fresh 1v1 spawn after Clear Arena #2", poll_fresh_1v1_rematch, timeout=10.0, proc=proc)
        assert_zero_native_errors(args.rpc_port, "Corpse-UAF 0x125861 Clear->Rematch->KO->Clear->Rematch stress")
        print(
            f"[PASS] Corpse-UAF (0x125861) Clear->Rematch->KO->Clear->Rematch stress passed with 0 errors "
            f"(rematch1={rematch1_probe}, rematch2={rematch2_probe})"
        )

        # 12. End-to-End Internet Matchmaking & WebSocket Relay LIVE inside `Mewgenics.exe`
        relay = EphemeralLocalRelay()
        try:
            relay.start(timeout=10.0)
            print(f"[INFO] Started ephemeral local_relay.mjs on {relay.http_origin} ({relay.ws_origin})")

            set_srv = rpc_json("matchmaker_set_server", {"url": relay.http_origin}, port=args.rpc_port)
            assert set_srv.get("ok") is True and set_srv.get("url") == relay.http_origin, (
                f"matchmaker_set_server failed: {set_srv}"
            )

            mm_init = rpc_json("matchmaker_status", port=args.rpc_port)
            game_ver = str(mm_init.get("matchmaker", {}).get("gameVersion") or "v1.1")

            # Arm Lua EventBus listener + generate a valid MTMA v1 binary packet hex inside Mewgenics.exe
            mtma_hex = eval_lua(
                "_G.__relayProbe = { connected = 0, hello = '', mtma = false, catName = '', catBytes = 0, subs = {} }; "
                "table.insert(_G.__relayProbe.subs, mew.hooks.postfix('net.connected', function(_ctx) "
                "  _G.__relayProbe.connected = _G.__relayProbe.connected + 1 "
                "end, 90)); "
                "table.insert(_G.__relayProbe.subs, mew.hooks.postfix('net.message', function(ctx) "
                "  if ctx.type == 'VS_HELLO' then "
                "    _G.__relayProbe.hello = tostring(ctx.payload or '') "
                "  elseif ctx.type == 'MTM_ACTION' then "
                "    local dec = mew.sync.decodeAction(ctx.rawHex or ctx.payload or ''); "
                "    if dec and dec.abilityGonName == 'PowerPaw' and dec.tileX == 4 and dec.tileY == 5 then "
                "      _G.__relayProbe.mtma = true "
                "    end "
                "  elseif ctx.type == 'MTM_CAT_BLOB' then "
                "    local parsed = mew.net.parseCatBlob(ctx.rawHex or ctx.payload or ''); "
                "    if parsed then "
                "      _G.__relayProbe.catName = tostring(parsed.name or ''); "
                "      _G.__relayProbe.catBytes = tonumber(parsed.size or 0) or 0 "
                "    end "
                "  end "
                "end, 90)); "
                "return mew.sync.encodeAction({ "
                "  actionKind = 2, slotKind = 2, slotIndex = 1, abilityGonName = 'PowerPaw', "
                "  actorIndex = 0, actorSaveId = '7', tileX = 4, tileY = 5, "
                "  orientX = 1, orientY = 0, facingX = 1, facingY = 0 "
                "})",
                args.rpc_port,
            )
            mtma_bytes = bytes.fromhex(mtma_hex)
            assert len(mtma_bytes) >= 72 and mtma_bytes[:4] == b"MTMA", f"Unexpected MTMA packet: {mtma_hex!r}"

            qm_start = rpc_json(
                "matchmaker_quickmatch",
                {"mode": "vs_1v1", "arena": "open_pit", "playerName": "GameClient"},
                port=args.rpc_port,
            )
            assert qm_start.get("ok") is True, f"matchmaker_quickmatch failed: {qm_start}"

            # Wait until Mewgenics.exe's ticket is queued on local_relay.mjs so GameClient gets Seat 1
            wait_for(
                "Mewgenics.exe QuickMatch queued ticket on local_relay.mjs",
                lambda: st if (st := rpc_json("matchmaker_status", port=args.rpc_port).get("matchmaker", {})).get("ticketId")
                or st.get("isConnected") else None,
                timeout=10.0,
                proc=proc,
            )

            http_code, py_match = http_request_json(
                "POST",
                f"{relay.http_origin}/api/matchmake",
                {
                    "protocol": "modthemew",
                    "mode": "vs_1v1",
                    "arena": "open_pit",
                    "gameVersion": game_ver,
                    "playerName": "PyPeer",
                },
            )
            assert http_code == 200 and py_match.get("status") == "matched", (
                f"Expected Python peer /api/matchmake to pair immediately with GameClient, got ({http_code}): {py_match}"
            )
            room_code = str(py_match["roomCode"])
            py_ws_url = build_ws_url(relay.http_origin, str(py_match["wsPath"]))

            with SimpleWebSocketClient(py_ws_url, auto_connect=True) as py_ws:
                welcome_msg = py_ws.recv_json()
                assert welcome_msg is not None and welcome_msg.get("op") == "welcome", f"Expected welcome, got {welcome_msg}"

                paired_mm = wait_for(
                    f"Mewgenics.exe WebSocket relay connected + hasRemotePeer in Room {room_code}",
                    lambda: st if (st := rpc_json("matchmaker_status", port=args.rpc_port)).get("transportConnected") is True
                    and st.get("matchmaker", {}).get("hasRemotePeer") is True
                    and st.get("matchmaker", {}).get("roomCode") == room_code else None,
                    timeout=12.0,
                    proc=proc,
                )

                # Send VS_HELLO JSON + MTMA binary relay frame + 4 KB binary MTMC CatBlob to live Mewgenics.exe
                py_ws.send_json({
                    "op": "relay",
                    "type": "VS_HELLO",
                    "payload": json.dumps({"ver": "0.8.0", "peer": "PyPeer", "seat": 2}),
                    "isBinary": False,
                    "encoding": "utf8",
                    "toSeat": 1,
                })
                py_ws.send_json({
                    "op": "relay",
                    "type": "MTM_ACTION",
                    "payload": base64.b64encode(mtma_bytes).decode("ascii"),
                    "isBinary": True,
                    "encoding": "base64",
                    "toSeat": 1,
                })
                _mtmc_payload, mtmc_wire_frame = build_mtmc_cat_blob_packet(7777, "RelayWhiskers", blob_size=4096)
                py_ws.send_binary(mtmc_wire_frame)

                # Also verify outbound send from Mewgenics.exe -> WebSocket relay -> PyPeer
                sent_from_game = eval_lua(
                    "return tostring(mew.net.send('VS_HELLO', '{\"ver\":\"0.8.0\",\"peer\":\"GameClient\",\"seat\":1}'))",
                    args.rpc_port,
                )
                assert sent_from_game == "true", f"mew.net.send over WebSocket relay failed: {sent_from_game}"

                rx_from_game = None
                for _ in range(8):
                    frame = py_ws.recv_json()
                    if frame and frame.get("op") == "relay" and frame.get("type") == "VS_HELLO":
                        rx_from_game = frame
                        break
                assert rx_from_game is not None and rx_from_game.get("fromSeat") == 1 and "GameClient" in str(rx_from_game.get("payload", "")), (
                    f"Python peer did not receive outbound VS_HELLO from Mewgenics.exe: {rx_from_game}"
                )

                def poll_game_received_all_relay_frames():
                    probe = eval_lua(
                        "local p = _G.__relayProbe; "
                        "if not p then return '' end; "
                        "return string.format('conn=%d|hello=%s|mtma=%s|cat=%s:%d', "
                        "  p.connected or 0, tostring(string.find(p.hello or '', 'PyPeer', 1, true) ~= nil), "
                        "  tostring(p.mtma), tostring(p.catName or ''), p.catBytes or 0)",
                        args.rpc_port,
                    )
                    return probe if probe == "conn=1|hello=true|mtma=true|cat=RelayWhiskers:4096" else None

                relay_probe_res = wait_for(
                    "Mewgenics.exe EventBus + VsTransport receipt of VS_HELLO + MTMA + 4 KB MTMC CatBlob",
                    poll_game_received_all_relay_frames,
                    timeout=10.0,
                    proc=proc,
                )

            eval_lua(
                "if _G.__relayProbe then for _, sid in ipairs(_G.__relayProbe.subs) do mew.hooks.off(sid) end; _G.__relayProbe = nil end; "
                "mew.ui.lobbyVisible(false)",
                args.rpc_port,
            )
            mm_disc = rpc_json("matchmaker_disconnect", port=args.rpc_port)
            assert mm_disc.get("ok") is True, f"matchmaker_disconnect failed: {mm_disc}"
            after_disc = rpc_json("matchmaker_status", port=args.rpc_port)
            assert after_disc.get("transportConnected") is False, f"Expected transportConnected == false after disconnect: {after_disc}"
            assert_zero_native_errors(args.rpc_port, "Live Internet Matchmaking & WebSocket Relay exchange")
            print(
                f"[PASS] Live Internet Matchmaking & WebSocket Relay verified in Room {room_code} "
                f"(mode={paired_mm.get('transportMode')}, {relay_probe_res})"
            )

            # 12b. Live Shared-HP Raid Event (`raid_events` + `mew.net.raids`) inside Mewgenics.exe
            raid_host_code = eval_lua(
                "local raid = mew.api.get('raid_events'); "
                "local ok, resp = raid.hostOnlineRaid({ bossPreset = 'mega_behemoth', maxHp = 200, playerName = 'GameRaider' }); "
                "if not ok then return 'ERR:' .. tostring(resp) end; "
                "return tostring(resp.raidCode)",
                args.rpc_port,
            )
            assert len(raid_host_code) == 4 and not raid_host_code.startswith("ERR:"), (
                f"raid.hostOnlineRaid failed: {raid_host_code}"
            )
            st_rj, _ = http_request_json(
                "POST",
                f"{relay.http_origin}/api/raids/{raid_host_code}/join",
                {"playerName": "PyRaider", "squadName": "Py Squad"},
            )
            assert st_rj == 200
            st_rd, py_dmg = http_request_json(
                "POST",
                f"{relay.http_origin}/api/raids/{raid_host_code}/damage",
                {"playerName": "PyRaider", "damage": 80, "catName": "PyCat"},
            )
            assert st_rd == 200 and py_dmg.get("phaseChanged") is True and py_dmg.get("newPhaseIndex") == 1, (
                f"Expected Python raid hit to shift boss to Phase 1: {py_dmg}"
            )
            raid_finish = eval_lua(
                "local raid = mew.api.get('raid_events'); "
                "local okP = raid.pollOnlineRaid(); "
                "local stMid = raid.status(); "
                "local okB = raid.sendSquadBuff('rally_roar'); "
                "local okD, fin = raid.reportDamage(120, 'Whiskers', 'PowerPaw'); "
                "local stEnd = raid.status(); "
                "local okC = raid.closeOnlineRaid(); "
                "return string.format('poll=%s|midPhase=%d|buff=%s|defeated=%s|hp=%d|closed=%s|hist=%d', "
                "  tostring(okP), stMid.phaseIndex or -1, tostring(okB), tostring(stEnd.defeated), "
                "  stEnd.currentHp or -1, tostring(okC), #raid.getHistory())",
                args.rpc_port,
            )
            assert raid_finish.startswith("poll=true|midPhase=1|buff=true|defeated=true|hp=0|closed=true|hist="), (
                f"Live raid_events cycle failed: {raid_finish}"
            )
            print(f"[PASS] Live Shared-HP Raid Event inside Mewgenics.exe verified (Raid {raid_host_code}): {raid_finish}")

            # 12c. Live Online Tournament + Read-Only Spectator Relay (`tournament_arena` v0.2.0 + `spectateRoom`) inside Mewgenics.exe
            t_setup = eval_lua(
                "local t = mew.api.get('tournament_arena'); "
                "local okH, h = t.hostOnlineTournament({ name = 'Live Cup', ruleset = 'purrgatory_4v4', maxEntrants = 2, hostName = 'GameOrg' }); "
                "if not okH then return 'ERR:host' end; "
                "local code = h.tournamentCode; "
                "t.joinOnlineTournament(code, 'Alice', 'Catnip Kings'); "
                "t.joinOnlineTournament(code, 'Bob', 'Iron Claws'); "
                "local okS = t.startOnlineTournament(); "
                "local okR, opened = t.openOnlineMatchRoom(1); "
                "if not okS or not okR or not opened.room then return 'ERR:open' end; "
                "return code .. '|' .. tostring(opened.room.roomCode) .. '|' .. tostring(opened.room.wsPath)",
                args.rpc_port,
            )
            assert not t_setup.startswith("ERR:") and t_setup.count("|") == 2, (
                f"Online tournament setup failed: {t_setup}"
            )
            t_code, match_room_code, match_host_ws_path = t_setup.split("|", 2)

            with SimpleWebSocketClient(build_ws_url(relay.http_origin, match_host_ws_path), auto_connect=True) as t_host_ws:
                t_welcome = t_host_ws.recv_json()
                assert t_welcome and t_welcome.get("op") == "welcome", f"Expected match room host welcome: {t_welcome}"

                spec_connect = eval_lua(
                    "local t = mew.api.get('tournament_arena'); "
                    "_G.__specRx = ''; "
                    "_G.__specSub = mew.hooks.postfix('net.message', function(ctx) "
                    "  if ctx.type == 'VS_HELLO' then _G.__specRx = tostring(ctx.payload or '') end "
                    "end, 80); "
                    f"local ok = t.spectateOnlineMatch('{match_room_code}', 'LiveCaster'); "
                    "local isSpec = mew.net.matchmaker.isSpectator(); "
                    "local spoofBlocked = (mew.net.matchmaker.sendJson('VS_ACTION', 'SPOOF', 0) == false); "
                    "return string.format('ok=%s|isSpec=%s|spoofBlocked=%s', tostring(ok), tostring(isSpec), tostring(spoofBlocked))",
                    args.rpc_port,
                )
                assert spec_connect == "ok=true|isSpec=true|spoofBlocked=true", (
                    f"Live spectator connect/read-only check failed: {spec_connect}"
                )

                t_spec_notif = t_host_ws.recv_json()
                assert t_spec_notif and t_spec_notif.get("op") == "spectator_joined", (
                    f"Expected spectator_joined on match host WS, got {t_spec_notif}"
                )
                t_host_ws.send_json({
                    "op": "relay",
                    "type": "VS_HELLO",
                    "payload": '{"tournament":"Live Cup","match":1}',
                    "isBinary": False,
                    "encoding": "utf8",
                    "toSeat": 0,
                })
                spec_rx = wait_for(
                    "Mewgenics.exe read-only spectator receives VS_HELLO from tournament match room",
                    lambda: val if "Live Cup" in (val := eval_lua("return tostring(_G.__specRx or '')", args.rpc_port)) else None,
                    timeout=8.0,
                    proc=proc,
                )

            t_finish = eval_lua(
                "if _G.__specSub then mew.hooks.off(_G.__specSub); _G.__specSub = nil end; "
                "mew.net.matchmaker.disconnect(); "
                "local t = mew.api.get('tournament_arena'); "
                "local okRes, rep = t.reportOnlineMatchResult(1, 1, 'ko_elimination'); "
                "local _, jsonRep = t.exportMatchReport(); "
                "t.stop(); "
                "mew.ui.lobbySetBanner('', 0); "
                "return string.format('ok=%s|champ=%s|jsonOk=%s', "
                "  tostring(okRes and rep and rep.championCrowned), "
                "  tostring(rep and rep.tournament and rep.tournament.championTeam or ''), "
                "  tostring(type(jsonRep) == 'string' and #jsonRep > 20))",
                args.rpc_port,
            )
            assert t_finish == "ok=true|champ=Catnip Kings|jsonOk=true", (
                f"Live online tournament champion check failed: {t_finish}"
            )
            assert_zero_native_errors(args.rpc_port, "Live Online Tournament & Read-Only Spectator Relay")
            print(
                f"[PASS] Live Online Tournament ({t_code}) + Read-Only Spectator Relay ({match_room_code}) verified: "
                f"{spec_connect}, rx={spec_rx}, {t_finish}"
            )

            # 12d. Live Retired-Cat Prestige Gauntlet (`prestige_gauntlet` + `mew.net.gauntlet.*` + House-only breeding boost guard)
            st_rv, rival_up = http_request_json(
                "POST",
                f"{relay.http_origin}/api/gauntlet/defenders",
                {
                    "ownerName": "PyRival",
                    "squadName": "Python Elites",
                    "cats": [
                        {"name": "PyChampion", "collar": "Fighter", "level": 4, "totalStats": 48, "prestigeRank": 0},
                    ],
                },
            )
            assert st_rv == 201 and rival_up.get("ok"), f"Failed seeding Python rival defender: {st_rv} {rival_up}"
            rival_code = str(rival_up["defenderCode"])

            gauntlet_res = eval_lua(
                "local pg = mew.api.get('prestige_gauntlet'); "
                "local ret = mew.cats.retired(); "
                "if #ret < 2 then return 'ERR:need_2_cats' end; "
                "local c1, c2 = ret[1].id, ret[2].id; "
                "local okU, up = pg.uploadDefender({ c1 }, { ownerName = 'LiveOwner', squadName = 'Live Veterans' }); "
                "if not okU then return 'ERR:upload:' .. tostring(up) end; "
                "local okS, st = pg.startGauntlet({ catIds = { c2 }, challengerName = 'LiveChallenger', stageCount = 2, controlMode = 'manual' }); "
                "if not okS then return 'ERR:start:' .. tostring(st) end; "
                "local stageDefCode = (st.stages and st.stages[1] and st.stages[1].defenderCode) or ''; "
                "local ok1, r1 = pg.recordStageResult(true); "
                "local ok2, r2 = pg.recordStageResult(true); "
                "pg.setBreedingUpgradeMode('storage_only'); "
                "local okClaim, claimRes = pg.claimPrestigeUpgrade(c2, 'str'); "
                "local houseOk, houseMsg = mew.liveCats.applyPrestigeBoost(c2, 'str', 1); "
                "local okRem = pg.removeDefender(); "
                "pg.stop(); "
                "mew.ui.lobbySetBanner('', 0); "
                "return string.format('up=%s|online=%s|rival=%s|s1=%s|cleared=%s|claim=%s|houseGuardBlocked=%s|removed=%s', "
                "  tostring(okU), tostring(st.online), tostring(stageDefCode), tostring(ok1 and not r1.cleared), "
                "  tostring(ok2 and r2.cleared), tostring(okClaim and claimRes and claimRes.mode == 'storage_only'), "
                "  tostring(houseOk == false and string.find(tostring(houseMsg or ''), 'House', 1, true) ~= nil), "
                "  tostring(okRem))",
                args.rpc_port,
            )
            expected_pg = f"up=true|online=true|rival={rival_code}|s1=true|cleared=true|claim=true|houseGuardBlocked=true|removed=true"
            assert gauntlet_res == expected_pg, (
                f"Live Prestige Gauntlet E2E check failed: got {gauntlet_res!r}, expected {expected_pg!r}"
            )
            _, rival_after = http_request_json("GET", f"{relay.http_origin}/api/gauntlet/defenders/{rival_code}")
            assert rival_after["defender"]["losses"] == 2, (
                f"Expected online Gauntlet clear to record 2 losses on rival defender {rival_code}: {rival_after}"
            )
            assert_zero_native_errors(args.rpc_port, "Live Retired-Cat Prestige Gauntlet & House breeding-boost guard")
            print(f"[PASS] Live Retired-Cat Prestige Gauntlet & House breeding-boost guard verified: {gauntlet_res}")

            # 12e. Live Universal Custom Class Scanner (`mew.classes`), CatBlob Validator & Lua Custom Class SDK
            cls_probe = eval_lua(
                "local scan0 = mew.classes.scan(); "
                "local ret = mew.cats.retired(); "
                "local val0 = mew.classes.validateCat(ret[1].id); "
                "local chrono = mew.api.get('chronomancer_class'); "
                "local okAct, actInfo = chrono.activate(false); "
                "local hashMod = mew.classes.contentHash(); "
                "local hasChrono = mew.classes.has('Chronomancer'); "
                "local modCode = mew.net.matchmaker.createRoom('vs_1v1', 'open_pit', 'ChronoHost', 2, true); "
                "mew.net.matchmaker.disconnect(); "
                "chrono.deactivate(false); "
                "local hashRestored = mew.classes.contentHash(); "
                "return string.format('db=%s|van=%s|vanCnt=%d|abils=%d|valOk=%s|act=%s|modHash=%s|hasC=%s|room=%s|restored=%s', "
                "  tostring(scan0.spawnDbReady), tostring(scan0.isVanilla), scan0.vanillaCount or 0, "
                "  scan0.abilityCount or 0, tostring(val0.compatible and val0.parseOk), "
                "  tostring(okAct), tostring(hashMod), tostring(hasChrono), tostring(modCode), tostring(hashRestored))",
                args.rpc_port,
            )
            cls_kv = dict(part.split("=", 1) for part in cls_probe.split("|") if "=" in part)
            assert cls_kv.get("db") == "true" and int(cls_kv.get("vanCnt", "0")) >= 14 and int(cls_kv.get("abils", "0")) >= 100, (
                f"Live SpawnDatabase class scan incomplete: {cls_probe}"
            )
            assert cls_kv.get("valOk") == "true" and cls_kv.get("act") == "true" and cls_kv.get("hasC") == "true", (
                f"Live custom class activation/validation failed: {cls_probe}"
            )
            assert cls_kv.get("modHash", "").startswith("modded:") and len(cls_kv.get("room", "")) == 4, (
                f"Expected modded contentHash and room code: {cls_probe}"
            )
            assert cls_kv.get("restored") == "vanilla", f"Expected contentHash restored to vanilla: {cls_probe}"
            assert_zero_native_errors(args.rpc_port, "Live Custom Class Registry & Lua Custom Class SDK")
            print(f"[PASS] Live Custom Class Registry & Lua SDK verified: {cls_probe}")

            # 12f. Live v0.11.0 Lua SDK Verification (Combat Mutators, Timers, Hotkeys, Text, UI Buttons/Toasts, Audio, House & Difficulty Rework Demo)
            sdk_probe = eval_lua(
                "local allF = mew.combat.all(); "
                "if #allF < 1 then return 'ERR:no_fighters' end; "
                "local f0 = allF[1]; local ptr = f0.ptr; "
                "local prevMana = mew.combat.mana(ptr); mew.combat.setMana(ptr, 7); local manaOk = (mew.combat.mana(ptr) == 7); mew.combat.setMana(ptr, prevMana); "
                "local prevShield = mew.combat.shield(ptr); mew.combat.setShield(ptr, 5); local shieldOk = (mew.combat.shield(ptr) == 5); mew.combat.setShield(ptr, prevShield); "
                "local prevMp = mew.combat.movePoints(ptr); mew.combat.setMovePoints(ptr, 4); local mpOk = (mew.combat.movePoints(ptr) == 4); mew.combat.setMovePoints(ptr, prevMp); "
                "local okSt = mew.combat.applyStatus(ptr, 'Thorns', 2); "
                "local hasSt = mew.combat.hasStatus(ptr, 'Thorns'); "
                "local stacksSt = mew.combat.statusStacks(ptr, 'Thorns'); "
                "local okRemSt = mew.combat.removeStatus(ptr, 'Thorns', 0, true); "
                "local abils = mew.combat.abilities(ptr); "
                "local tile = mew.combat.tile(ptr); "
                "local atUnit = tile and mew.combat.unitAt(tile.x, tile.y) or nil; "
                "local inRad = tile and mew.combat.unitsInRadius(tile.x, tile.y, 12) or {}; "
                "local prevSpd = mew.combat.combatSpeed(); mew.combat.setCombatSpeed(1.5); local spdOk = (math.abs(mew.combat.combatSpeed() - 1.5) < 0.05); mew.combat.setCombatSpeed(prevSpd); "
                "local hkId = mew.input.onKey('Ctrl+Shift+F11', function() end); "
                "local hkCnt = #mew.input.listKeys(); local hkOff = mew.input.offKey(hkId); "
                "mew.text.set('TEST_KEY', 'HelloSDK'); local txtOk = (mew.text.get('TEST_KEY') == 'HelloSDK'); mew.text.remove('TEST_KEY'); "
                "local btnId = mew.ui.addButton('MainMenu', 'SDK TEST', function() end); "
                "local btnCnt = #mew.ui.listButtons(); local btnRem = mew.ui.removeButton(btnId); "
                "mew.ui.toast('v0.11.0 SDK Live', 1200, 3); local toastOk = (mew.ui.activeToast() == 'v0.11.0 SDK Live'); "
                "local hs = mew.house.state(); local au = mew.audio.status(); "
                "local dr = mew.api.get('difficulty_rework'); "
                "local drEn = dr.enable(2, false); local drSt1 = dr.status(); "
                "dr.disable(false); local drSt0 = dr.status(); "
                "_G.__sdkTimerFired = false; "
                "mew.timers.after(30, function() _G.__sdkTimerFired = true end); "
                "return string.format('mana=%s|shield=%s|mp=%s|status=%s:%s:%d:%s|abils=%d|at=%s|rad=%d|spd=%s|hk=%s:%d:%s|txt=%s|btn=%s:%d:%s|toast=%s|hs=%s|au=%s|dr=%s:%d:%s|el=%d|fc=%d', "
                "  tostring(manaOk), tostring(shieldOk), tostring(mpOk), "
                "  tostring(okSt), tostring(hasSt), stacksSt or 0, tostring(okRemSt), "
                "  #abils, tostring(atUnit ~= nil and atUnit.ptr == ptr), #inRad, tostring(spdOk), "
                "  tostring(hkId > 0), hkCnt, tostring(hkOff), tostring(txtOk), "
                "  tostring(btnId > 0), btnCnt, tostring(btnRem), tostring(toastOk), "
                "  tostring(type(hs) == 'table'), tostring(type(au) == 'table'), "
                "  tostring(drEn and drSt1.active), drSt1.tier or 0, tostring(not drSt0.active), "
                "  math.floor(mew.world.elapsedMs()), math.floor(mew.world.frameCount()))",
                args.rpc_port,
            )
            sdk_kv = dict(part.split("=", 1) for part in sdk_probe.split("|") if "=" in part)
            assert sdk_kv.get("mana") == "true" and sdk_kv.get("shield") == "true" and sdk_kv.get("mp") == "true", (
                f"Live combat resource mutators failed: {sdk_probe}"
            )
            st_parts = sdk_kv.get("status", "").split(":")
            assert len(st_parts) == 4 and st_parts[0] == "true" and st_parts[1] == "true" and int(st_parts[2]) >= 2 and st_parts[3] == "true", (
                f"Live applyStatus/hasStatus/statusStacks/removeStatus failed: {sdk_probe}"
            )
            assert int(sdk_kv.get("abils", "0")) >= 1 and sdk_kv.get("at") == "true" and int(sdk_kv.get("rad", "0")) >= 1, (
                f"Live abilities/unitAt/unitsInRadius failed: {sdk_probe}"
            )
            assert sdk_kv.get("spd") == "true" and sdk_kv.get("txt") == "true" and sdk_kv.get("toast") == "true", (
                f"Live speed/text/toast failed: {sdk_probe}"
            )
            assert sdk_kv.get("hk", "").startswith("true:") and sdk_kv.get("hk", "").endswith(":true"), (
                f"Live hotkey register/unregister failed: {sdk_probe}"
            )
            assert sdk_kv.get("btn", "").startswith("true:") and sdk_kv.get("btn", "").endswith(":true"), (
                f"Live custom SWF button register/remove failed: {sdk_probe}"
            )
            assert sdk_kv.get("dr") == "true:2:true", f"Live difficulty_rework_demo cycle failed: {sdk_probe}"
            assert int(sdk_kv.get("el", "0")) > 0 and int(sdk_kv.get("fc", "0")) > 0, (
                f"Live elapsedMs/frameCount failed: {sdk_probe}"
            )

            timer_fired = wait_for(
                "mew.timers.after(30, ...) main-thread callback firing",
                lambda: "true" if eval_lua("return tostring(_G.__sdkTimerFired == true)", args.rpc_port) == "true" else None,
                timeout=4.0,
                proc=proc,
            )
            assert timer_fired == "true"
            assert_zero_native_errors(args.rpc_port, "Live v0.11.0 Lua SDK Verification")
            print(f"[PASS] Live v0.11.0 Lua SDK verified (timerFired=true): {sdk_probe}")
        finally:
            relay.stop()

        # 13. Clean Save-Isolated Return (`leave_vs_arena` -> `inVsBattle == false`, `activeScene == "MainMenu"`)
        leave_res = rpc_json("leave_vs_arena", port=args.rpc_port)
        assert leave_res.get("ok") is True, f"leave_vs_arena RPC failed: {leave_res}"

        def poll_returned_to_main_menu():
            ms = rpc_json("menu_state", port=args.rpc_port)
            menu = ms.get("menu") if isinstance(ms.get("menu"), dict) else {}
            if menu.get("inVsBattle") is False and menu.get("activeScene") == "MainMenu":
                return menu
            return None

        returned_menu = wait_for(
            "Clean save-isolated return to MainMenu (inVsBattle == false, activeScene == 'MainMenu')",
            poll_returned_to_main_menu,
            timeout=15.0,
            proc=proc,
        )
        assert_zero_native_errors(args.rpc_port, "leave_vs_arena return to MainMenu")
        print(f"[PASS] Clean save-isolated return to MainMenu verified: {returned_menu}")

        # 14. Final zero-error check
        final_errs = rpc_call("ERRORS", port=args.rpc_port)["errors"]
        assert len(final_errs) == 0, f"Captured errors during run: {final_errs}"
        print("[PASS] Zero native error dialogs, zero VEH exceptions, zero Lua errors!")
        print("\n=== ALL v0.11.0 ZERO-MOUSE, ZERO-DEV_MODE LIVE VERIFICATION TESTS PASSED ===")
        return 0

    except Exception as ex:
        print(f"\n[FAIL] {ex}", file=sys.stderr)
        try:
            errs = rpc_call("ERRORS", port=args.rpc_port)
            print("[DIAG] Captured errors:", errs, file=sys.stderr)
            logs = rpc_call("LOG 40", port=args.rpc_port)
            print("[DIAG] Recent modthemew.log:", file=sys.stderr)
            for line in logs.get("lines", []):
                print("  ", line, file=sys.stderr)
        except Exception:
            for log_name in ("modthemew_errors.log", "modthemew.log", "modthemew_boot.log", os.path.join("mod_logs", "chainloader.log")):
                lf = game_dir / log_name
                if lf.exists():
                    tail = "\n".join(lf.read_text(errors="replace").splitlines()[-25:])
                    print(f"[DIAG] {log_name} (tail):\n{tail}", file=sys.stderr)
        return 1

    finally:
        if proc is not None and not args.keep_open:
            try:
                rpc_call("QUIT", port=args.rpc_port, timeout=2.0)
                proc.wait(timeout=6.0)
            except Exception:
                if proc.poll() is None:
                    proc.terminate()
                    try:
                        proc.wait(timeout=4.0)
                    except Exception:
                        proc.kill()
        if not args.keep_open:
            cleanup_staged_plugins(game_dir, staged_plugins, created_plugins_dir)
            for st_path, prev_bytes in storage_backups.items():
                try:
                    if prev_bytes is None:
                        if st_path.is_file():
                            st_path.unlink()
                    else:
                        st_path.parent.mkdir(parents=True, exist_ok=True)
                        st_path.write_bytes(prev_bytes)
                except OSError:
                    pass
        if created_appid and appid_file.exists():
            appid_file.unlink()


def st_ok(st: dict) -> bool:
    return bool(st.get("ok") and st.get("combatants", 0) > 0 and st.get("activeTurn"))


if __name__ == "__main__":
    sys.exit(main())
