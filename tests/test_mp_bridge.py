"""
End-to-end integration and protocol-isolation tests for `tools/mp_bridge.py`
against `server/matchmaker/local_relay.mjs`.

Covers:
  1. `test_mgmp_framed_tcp_roundtrip_over_relay`:
     - Simulated `SanTertrust/mgmp` u32-LE length-prefixed TCP host server & client
       connected strictly through `MpBridgeHost(protocol="mgmp")` + `local_relay.mjs`
       + `MpBridgeJoiner(protocol="mgmp")`.
     - Verifies `GET /api/lobbies?protocol=mgmp` visibility (and strict exclusion from
       `?protocol=modthemew`), bidirectional multi-frame delivery including a `16 KB`
       simulated CatBlob frame + 20 rapid turn-action frames, and clean teardown.
  2. `test_comeow_protocol_isolation_and_multiple_peers`:
     - Verifies `protocol="comeow"` isolation (including `409 PROTOCOL_MISMATCH` when
       a `mgmp` joiner attempts to join) and verifies two concurrent joiners (Seat 2
       and Seat 3) get independent host-side local TCP sockets with zero cross-talk.
  3. `test_rfc6455_framing_7bit_16bit_64bit_ping_pong_and_masking`:
     - Directly verifies RFC 6455 client masking (`MASK=1`), 7-bit / 16-bit / 64-bit
       (`70 KB`) WebSocket frames, and Ping/Pong control frames in `SimpleWebSocketClient`.
  4. `test_cli_lobbies_and_host_join_subcommands`:
     - Exercises the `mp_bridge.py` CLI (`host --public`, `lobbies`, `join`) end-to-end
       with deterministic stdout banner handshakes and zero `time.sleep` races.
"""

from __future__ import annotations

import hashlib
import json
import os
import queue
import re
import socket
import struct
import subprocess
import sys
import threading
import unittest
from typing import Any

REPO_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
TOOLS_DIR = os.path.join(REPO_ROOT, "tools")
LOCAL_RELAY_MJS = os.path.join(REPO_ROOT, "server", "matchmaker", "local_relay.mjs")

if TOOLS_DIR not in sys.path:
    sys.path.insert(0, TOOLS_DIR)

import mp_bridge  # noqa: E402
from mp_bridge import (  # noqa: E402
    DEFAULT_USER_AGENT,
    MatchmakerHttpError,
    MpBridgeHost,
    MpBridgeJoiner,
    SimpleWebSocketClient,
    build_ws_url,
    encode_client_ws_frame,
    http_request_json,
    list_public_lobbies,
    mask_websocket_payload,
    normalize_http_origin,
)
import verify_v12_readiness  # noqa: E402


# ── Little-Endian u32 Length-Prefixed TCP Frame Helpers (`SanTertrust/mgmp`) ──


def send_u32_frame(sock: socket.socket, payload: bytes) -> None:
    sock.sendall(struct.pack("<I", len(payload)) + payload)


def recv_exact(sock: socket.socket, n: int) -> bytes | None:
    buf = bytearray()
    while len(buf) < n:
        chunk = sock.recv(n - len(buf))
        if not chunk:
            if len(buf) == 0:
                return None
            raise ConnectionError(f"Truncated TCP stream: expected {n} B, got {len(buf)} B")
        buf.extend(chunk)
    return bytes(buf)


def recv_u32_frame(sock: socket.socket) -> bytes | None:
    hdr = recv_exact(sock, 4)
    if hdr is None:
        return None
    (length,) = struct.unpack("<I", hdr)
    if length == 0:
        return b""
    body = recv_exact(sock, length)
    if body is None:
        raise ConnectionError(f"Unexpected EOF reading {length}-byte u32 frame payload")
    return body


def make_deterministic_cat_blob(size_bytes: int = 16 * 1024) -> bytes:
    """Build a deterministic `16 KB` binary `MTMC`-style CatBlob payload covering all byte values 0x00..0xFF."""
    header = b"MTMC\x13\x00\x00\x00SirWhiskers_v070"
    blocks: list[bytes] = [header]
    total = len(header)
    counter = 0
    while total < size_bytes:
        digest = hashlib.sha256(struct.pack("<II", 0xC47B10B5, counter)).digest()
        take = min(len(digest), size_bytes - total)
        blocks.append(digest[:take])
        total += take
        counter += 1
    blob = b"".join(blocks)
    assert len(blob) == size_bytes
    return blob


# ── Managed `node server/matchmaker/local_relay.mjs` Fixture ─────────────────


class ManagedLocalRelay:
    """Starts `node server/matchmaker/local_relay.mjs --host 127.0.0.1 --port 0` with guaranteed cleanup."""

    def __init__(self) -> None:
        if not os.path.isfile(LOCAL_RELAY_MJS):
            raise FileNotFoundError(f"Missing matchmaker local relay: {LOCAL_RELAY_MJS}")
        self.proc: subprocess.Popen[str] | None = None
        self.http_origin: str = ""
        self.ws_origin: str = ""
        self.port: int = 0
        self._ready_queue: queue.Queue[dict[str, Any]] = queue.Queue()
        self._drain_threads: list[threading.Thread] = []
        self._stderr_lines: list[str] = []

    def start(self, timeout: float = 10.0) -> ManagedLocalRelay:
        proc = subprocess.Popen(
            ["node", LOCAL_RELAY_MJS, "--host", "127.0.0.1", "--port", "0"],
            cwd=REPO_ROOT,
            stdout=subprocess.PIPE,
            stderr=subprocess.PIPE,
            text=True,
            encoding="utf-8",
            errors="replace",
        )
        self.proc = proc

        def _drain_stdout() -> None:
            assert proc.stdout is not None
            for line in proc.stdout:
                stripped = line.strip()
                if not stripped:
                    continue
                try:
                    obj = json.loads(stripped)
                    if isinstance(obj, dict) and obj.get("event") == "local_relay_listening":
                        self._ready_queue.put(obj)
                except json.JSONDecodeError:
                    pass

        def _drain_stderr() -> None:
            assert proc.stderr is not None
            for line in proc.stderr:
                self._stderr_lines.append(line.rstrip())

        t_out = threading.Thread(target=_drain_stdout, name="LocalRelay-Stdout", daemon=True)
        t_err = threading.Thread(target=_drain_stderr, name="LocalRelay-Stderr", daemon=True)
        t_out.start()
        t_err.start()
        self._drain_threads = [t_out, t_err]

        try:
            ready = self._ready_queue.get(timeout=timeout)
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
            for t in self._drain_threads:
                if t.is_alive():
                    t.join(timeout=2.0)
            self._drain_threads.clear()


class _FakeFramedTcpServer:
    """In-process TCP server for simulating `SanTertrust/mgmp` or `DcrfYang/CoMeow` host sockets."""

    def __init__(self) -> None:
        self._listener = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
        self._listener.bind(("127.0.0.1", 0))
        self._listener.listen(8)
        self.host, self.port = self._listener.getsockname()[:2]
        self.accepted_queue: queue.Queue[socket.socket] = queue.Queue()
        self._accepted_all: list[socket.socket] = []
        self._lock = threading.Lock()
        self._stopped = False
        self._thread = threading.Thread(target=self._accept_loop, name="FakeModHostAccept", daemon=True)
        self._thread.start()

    @property
    def address(self) -> tuple[str, int]:
        return (self.host, self.port)

    def _accept_loop(self) -> None:
        while not self._stopped:
            try:
                conn, _ = self._listener.accept()
            except OSError:
                break
            conn.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
            conn.settimeout(10.0)
            with self._lock:
                if self._stopped:
                    conn.close()
                    break
                self._accepted_all.append(conn)
            self.accepted_queue.put(conn)

    def next_connection(self, timeout: float = 5.0) -> socket.socket:
        return self.accepted_queue.get(timeout=timeout)

    def close(self) -> None:
        with self._lock:
            if self._stopped:
                return
            self._stopped = True
            conns = list(self._accepted_all)
            self._accepted_all.clear()
        try:
            self._listener.close()
        except OSError:
            pass
        for c in conns:
            try:
                c.shutdown(socket.SHUT_RDWR)
            except OSError:
                pass
            try:
                c.close()
            except OSError:
                pass
        if self._thread.is_alive():
            self._thread.join(timeout=2.0)


# ── Test Suite ────────────────────────────────────────────────────────────────


class TestMpBridgeOverLocalRelay(unittest.TestCase):
    relay: ManagedLocalRelay

    @classmethod
    def setUpClass(cls) -> None:
        cls.relay = ManagedLocalRelay()
        try:
            cls.relay.start()
        except BaseException:
            cls.relay.stop()
            raise

    @classmethod
    def tearDownClass(cls) -> None:
        cls.relay.stop()

    def test_mgmp_framed_tcp_roundtrip_over_relay(self) -> None:
        """
        Simulate `SanTertrust/mgmp` host TCP server & client TCP socket speaking `<I`
        length-prefixed binary frames exclusively over `MpBridgeHost(protocol="mgmp")`
        + `local_relay.mjs` + `MpBridgeJoiner(protocol="mgmp")`.
        """
        status, health = http_request_json("GET", f"{self.relay.http_origin}/api/health")
        self.assertEqual(status, 200)
        self.assertTrue(health.get("ok"))
        self.assertIn("mgmp", health.get("knownProtocols", []))

        mgmp_server = _FakeFramedTcpServer()
        try:
            with MpBridgeHost(
                target=mgmp_server.address,
                server_url=self.relay.http_origin,
                protocol="mgmp",
                player_name="MgmpHost",
                mode="coop_4p",
                max_players=4,
                is_public=True,
                game_version="v1.1",
            ) as host:
                self.assertEqual(len(host.room_code), 4)
                self.assertEqual(host.seat, 1)

                # Verify public lobby appears under protocol=mgmp and NOT under protocol=modthemew
                mgmp_lobbies = list_public_lobbies(self.relay.http_origin, protocol="mgmp")
                self.assertTrue(
                    any(r["roomCode"] == host.room_code and r["protocol"] == "mgmp" for r in mgmp_lobbies),
                    f"Expected room {host.room_code} in mgmp lobbies, got {mgmp_lobbies}",
                )
                mtm_lobbies = list_public_lobbies(self.relay.http_origin, protocol="modthemew")
                self.assertFalse(
                    any(r["roomCode"] == host.room_code for r in mtm_lobbies),
                    f"mgmp room {host.room_code} leaked into modthemew lobbies: {mtm_lobbies}",
                )

                with MpBridgeJoiner(
                    host.room_code,
                    server_url=self.relay.http_origin,
                    protocol="mgmp",
                    listen="127.0.0.1:0",
                    player_name="MgmpGuest",
                    game_version="v1.1",
                ) as joiner:
                    self.assertEqual(joiner.seat, 2)
                    self.assertGreater(joiner.listen_port, 0)
                    self.assertTrue(host.wait_for_peer(2, timeout=5.0))

                    with socket.create_connection(joiner.listen_address, timeout=5.0) as guest_sock:
                        guest_sock.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
                        guest_sock.settimeout(10.0)

                        host_peer_sock = mgmp_server.next_connection(timeout=5.0)
                        self.assertTrue(host.wait_for_tcp_seat(2, timeout=5.0))
                        self.assertEqual(host.active_seats(), [2])

                        # 1. Server-speaks-first handshake + client reply
                        server_hello = b"MGMP_HELLO\x01\x04seed=0xDEADBEEF"
                        send_u32_frame(host_peer_sock, server_hello)
                        self.assertEqual(recv_u32_frame(guest_sock), server_hello)

                        client_hello = b"MGMP_JOIN\x01\x04seat=2;peer=MgmpGuest"
                        send_u32_frame(guest_sock, client_hello)
                        self.assertEqual(recv_u32_frame(host_peer_sock), client_hello)

                        # 2. Bidirectional 16 KB simulated CatBlob frames
                        guest_cat_blob = make_deterministic_cat_blob(16 * 1024)
                        host_cat_blob = guest_cat_blob[::-1]
                        self.assertEqual(len(guest_cat_blob), 16 * 1024)
                        self.assertNotEqual(guest_cat_blob, host_cat_blob)

                        send_u32_frame(guest_sock, guest_cat_blob)
                        send_u32_frame(host_peer_sock, host_cat_blob)

                        rx_on_host = recv_u32_frame(host_peer_sock)
                        rx_on_guest = recv_u32_frame(guest_sock)
                        self.assertEqual(rx_on_host, guest_cat_blob)
                        self.assertEqual(rx_on_guest, host_cat_blob)

                        # 3. 20 rapid turn-action frames sent back-to-back in both directions
                        c2h_actions = [
                            struct.pack("<4sIIQ", b"ACTN", idx, 0x100 + idx, 0xCAFE000000000000 | idx)
                            + os.urandom(48)
                            for idx in range(20)
                        ]
                        h2c_actions = [
                            struct.pack("<4sIIQ", b"ACKA", idx, 0x200 + idx, 0xBEEF000000000000 | idx)
                            + hashlib.sha256(c2h_actions[idx]).digest()
                            for idx in range(20)
                        ]

                        # Write all 20 frames rapidly without sleeping so TCP coalescing & framing are stressed
                        guest_joined_wire = b"".join(struct.pack("<I", len(p)) + p for p in c2h_actions)
                        guest_sock.sendall(guest_joined_wire)

                        for idx in range(20):
                            got = recv_u32_frame(host_peer_sock)
                            self.assertEqual(got, c2h_actions[idx], f"Mismatch on rapid client->host frame #{idx}")
                            send_u32_frame(host_peer_sock, h2c_actions[idx])

                        for idx in range(20):
                            got_ack = recv_u32_frame(guest_sock)
                            self.assertEqual(got_ack, h2c_actions[idx], f"Mismatch on rapid host->client frame #{idx}")

                    # Guest TCP socket closed -> host-side peer TCP socket receives clean EOF
                    self.assertIsNone(recv_u32_frame(host_peer_sock))

                room_code = host.room_code

            # After both bridges exit context managers, active seats are empty and room is cleaned up
            self.assertEqual(host.active_seats(), [])
            remaining_mgmp = list_public_lobbies(self.relay.http_origin, protocol="mgmp")
            self.assertFalse(any(r["roomCode"] == room_code for r in remaining_mgmp))
        finally:
            mgmp_server.close()

    def test_comeow_protocol_isolation_and_multiple_peers(self) -> None:
        """
        Verify `protocol="comeow"` room rejects mismatched protocols and gives Seat 2
        and Seat 3 independent local TCP connections on the host side with zero cross-talk.
        """
        comeow_server = _FakeFramedTcpServer()
        try:
            with MpBridgeHost(
                target=comeow_server.address,
                server_url=self.relay.http_origin,
                protocol="comeow",
                player_name="CoMeowHost",
                mode="coop_4p",
                max_players=4,
                is_public=True,
                game_version="v1.2",
            ) as host:
                # Protocol & version lobby isolation checks
                comeow_v12 = list_public_lobbies(
                    self.relay.http_origin, protocol="comeow", game_version="v1.2"
                )
                self.assertTrue(any(r["roomCode"] == host.room_code for r in comeow_v12))
                self.assertEqual(
                    [
                        r
                        for r in list_public_lobbies(self.relay.http_origin, protocol="mgmp")
                        if r["roomCode"] == host.room_code
                    ],
                    [],
                )
                self.assertEqual(
                    [
                        r
                        for r in list_public_lobbies(
                            self.relay.http_origin, protocol="comeow", game_version="v1.1"
                        )
                        if r["roomCode"] == host.room_code
                    ],
                    [],
                )

                # Wrong protocol join attempt must be rejected with 409 PROTOCOL_MISMATCH
                with self.assertRaises(MatchmakerHttpError) as mismatch_ctx:
                    with MpBridgeJoiner(
                        host.room_code,
                        server_url=self.relay.http_origin,
                        protocol="mgmp",
                        listen="127.0.0.1:0",
                        game_version="v1.2",
                    ):
                        pass
                self.assertEqual(mismatch_ctx.exception.status, 409)
                self.assertEqual(mismatch_ctx.exception.code, "PROTOCOL_MISMATCH")

                # Join Seat 2 and Seat 3 concurrently
                with (
                    MpBridgeJoiner(
                        host.room_code,
                        server_url=self.relay.http_origin,
                        protocol="comeow",
                        listen="127.0.0.1:0",
                        player_name="PeerTwo",
                        game_version="v1.2",
                    ) as joiner2,
                    MpBridgeJoiner(
                        host.room_code,
                        server_url=self.relay.http_origin,
                        protocol="comeow",
                        listen="127.0.0.1:0",
                        player_name="PeerThree",
                        game_version="v1.2",
                    ) as joiner3,
                ):
                    self.assertEqual(joiner2.seat, 2)
                    self.assertEqual(joiner3.seat, 3)
                    self.assertNotEqual(joiner2.listen_port, joiner3.listen_port)

                    with (
                        socket.create_connection(joiner2.listen_address, timeout=5.0) as client2,
                        socket.create_connection(joiner3.listen_address, timeout=5.0) as client3,
                    ):
                        client2.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
                        client3.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
                        client2.settimeout(10.0)
                        client3.settimeout(10.0)

                        # Identify which accepted host socket belongs to Seat 2 vs Seat 3 via initial greeting
                        send_u32_frame(client2, b"IDENT:SEAT_2")
                        send_u32_frame(client3, b"IDENT:SEAT_3")

                        host_conn_a = comeow_server.next_connection(timeout=5.0)
                        host_conn_b = comeow_server.next_connection(timeout=5.0)
                        self.assertNotEqual(host_conn_a.fileno(), host_conn_b.fileno())

                        ident_a = recv_u32_frame(host_conn_a)
                        ident_b = recv_u32_frame(host_conn_b)
                        by_ident = {ident_a: host_conn_a, ident_b: host_conn_b}
                        self.assertEqual(set(by_ident.keys()), {b"IDENT:SEAT_2", b"IDENT:SEAT_3"})

                        host_seat2 = by_ident[b"IDENT:SEAT_2"]
                        host_seat3 = by_ident[b"IDENT:SEAT_3"]
                        self.assertEqual(host.active_seats(), [2, 3])

                        # Interleave private payloads in both directions and verify zero cross-talk
                        for round_idx in range(10):
                            msg_c2 = f"COMEOW_C2_ROUND_{round_idx}_".encode() + (b"\x22" * 2048)
                            msg_c3 = f"COMEOW_C3_ROUND_{round_idx}_".encode() + (b"\x33" * 2048)
                            send_u32_frame(client2, msg_c2)
                            send_u32_frame(client3, msg_c3)

                            self.assertEqual(recv_u32_frame(host_seat2), msg_c2)
                            self.assertEqual(recv_u32_frame(host_seat3), msg_c3)

                            reply_h2 = f"HOST_TO_SEAT2_ONLY_{round_idx}_".encode() + (b"\xA2" * 1536)
                            reply_h3 = f"HOST_TO_SEAT3_ONLY_{round_idx}_".encode() + (b"\xB3" * 1536)
                            send_u32_frame(host_seat2, reply_h2)
                            send_u32_frame(host_seat3, reply_h3)

                            self.assertEqual(recv_u32_frame(client2), reply_h2)
                            self.assertEqual(recv_u32_frame(client3), reply_h3)

                        # Close Seat 2's client socket and confirm Seat 3 keeps working cleanly
                        client2.close()
                        self.assertIsNone(recv_u32_frame(host_seat2))

                        post_close_msg = b"SEAT_3_STILL_ALIVE_AFTER_SEAT_2_EOF"
                        send_u32_frame(client3, post_close_msg)
                        self.assertEqual(recv_u32_frame(host_seat3), post_close_msg)
                        send_u32_frame(host_seat3, b"HOST_CONFIRMS_SEAT_3_ALIVE")
                        self.assertEqual(recv_u32_frame(client3), b"HOST_CONFIRMS_SEAT_3_ALIVE")
        finally:
            comeow_server.close()

    def test_rfc6455_framing_7bit_16bit_64bit_ping_pong_and_masking(self) -> None:
        """Directly verify RFC 6455 7/16/64-bit masked client frames, HTTPS->WSS, User-Agent & Ping/Pong."""
        # Verify Cloudflare Browser Integrity Check User-Agent & HTTP(S)<->WS(S) URL mapping
        self.assertTrue(DEFAULT_USER_AGENT.startswith("Mozilla/5.0 (Windows NT 10.0; Win64; x64)"))
        self.assertIn("ModTheMew/0.11.0", DEFAULT_USER_AGENT)
        self.assertEqual(normalize_http_origin("https://mp.mewvoice.com/"), "https://mp.mewvoice.com")
        self.assertEqual(normalize_http_origin("wss://mp.mewvoice.com"), "https://mp.mewvoice.com")
        self.assertEqual(normalize_http_origin("ws://127.0.0.1:19480"), "http://127.0.0.1:19480")
        self.assertEqual(
            build_ws_url("https://mp.mewvoice.com", "/ws/room/ABCD?player=Host&seat=1"),
            "wss://mp.mewvoice.com/ws/room/ABCD?player=Host&seat=1",
        )
        self.assertEqual(
            build_ws_url("http://127.0.0.1:19480", "/ws/room/ABCD?player=Host&seat=1"),
            "ws://127.0.0.1:19480/ws/room/ABCD?player=Host&seat=1",
        )

        # Verify v0.7.0 requires_version parser handles both array [1.0 1.1 1.2] and scalar 1.2
        self.assertEqual(
            verify_v12_readiness.parse_gon_requires_version("requires_version [1.0 1.1 1.2]"),
            ("[1.0 1.1 1.2]", ["1.0", "1.1", "1.2"]),
        )
        self.assertEqual(
            verify_v12_readiness.parse_gon_requires_version("requires_version 1.2"),
            ("1.2", ["1.2"]),
        )

        # Verify actual wire User-Agent header sent by both http_request_json and SimpleWebSocketClient
        captured_headers: list[dict[str, str]] = []
        ua_probe = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
        ua_probe.bind(("127.0.0.1", 0))
        ua_probe.listen(4)
        ua_port = ua_probe.getsockname()[1]

        def _ua_server() -> None:
            try:
                for idx in range(2):
                    conn, _ = ua_probe.accept()
                    with conn:
                        raw = b""
                        while b"\r\n\r\n" not in raw:
                            chunk = conn.recv(4096)
                            if not chunk:
                                break
                            raw += chunk
                        hdrs: dict[str, str] = {}
                        lines = raw.split(b"\r\n\r\n", 1)[0].decode("iso-8859-1").split("\r\n")
                        for ln in lines[1:]:
                            if ":" in ln:
                                k, v = ln.split(":", 1)
                                hdrs[k.strip().lower()] = v.strip()
                        captured_headers.append(hdrs)
                        if idx == 0:
                            body = b'{"ok":true}'
                            conn.sendall(
                                b"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\n"
                                + f"Content-Length: {len(body)}\r\nConnection: close\r\n\r\n".encode()
                                + body
                            )
                        else:
                            ws_key = hdrs.get("sec-websocket-key", "")
                            acc = mp_bridge.base64.b64encode(
                                hashlib.sha1((ws_key + mp_bridge.WS_GUID).encode("ascii")).digest()
                            ).decode("ascii")
                            conn.sendall(
                                (
                                    "HTTP/1.1 101 Switching Protocols\r\n"
                                    "Upgrade: websocket\r\n"
                                    "Connection: Upgrade\r\n"
                                    f"Sec-WebSocket-Accept: {acc}\r\n\r\n"
                                ).encode("ascii")
                            )
            finally:
                ua_probe.close()

        ua_thread = threading.Thread(target=_ua_server, daemon=True)
        ua_thread.start()
        http_request_json("GET", f"http://127.0.0.1:{ua_port}/api/health")
        with SimpleWebSocketClient(f"ws://127.0.0.1:{ua_port}/ws/room/ABCD", auto_connect=True):
            pass
        ua_thread.join(timeout=3.0)
        self.assertEqual(len(captured_headers), 2)
        self.assertEqual(captured_headers[0].get("user-agent"), DEFAULT_USER_AGENT)
        self.assertEqual(captured_headers[1].get("user-agent"), DEFAULT_USER_AGENT)

        # Unit check of encoder header layout + mandatory mask bit (0x80)
        key = b"\x12\x34\x56\x78"
        f7 = encode_client_ws_frame(0x2, b"hello", mask_key=key)
        self.assertEqual(f7[0], 0x82)
        self.assertEqual(f7[1], 0x80 | 5)
        self.assertEqual(f7[2:6], key)
        self.assertEqual(mask_websocket_payload(f7[6:], key), b"hello")

        p16 = b"A" * 1000
        f16 = encode_client_ws_frame(0x2, p16, mask_key=key)
        self.assertEqual(f16[1], 0x80 | 126)
        self.assertEqual(struct.unpack("!H", f16[2:4])[0], 1000)

        p64 = b"B" * 70_000
        f64 = encode_client_ws_frame(0x2, p64, mask_key=key)
        self.assertEqual(f64[1], 0x80 | 127)
        self.assertEqual(struct.unpack("!Q", f64[2:10])[0], 70_000)
        self.assertEqual(mask_websocket_payload(f64[14:], key), p64)

        # Live 70 KB (>65535 B -> RFC 6455 64-bit extended length!) binary frame + Ping/Pong over local_relay.mjs
        _, created = http_request_json(
            "POST",
            f"{self.relay.http_origin}/api/rooms",
            {
                "protocol": "generic_relay",
                "mode": "vs_1v1",
                "hostName": "WsHost",
                "maxPlayers": 2,
                "isPublic": False,
                "gameVersion": "v1.1",
            },
        )
        code = created["roomCode"]
        _, joined = http_request_json(
            "POST",
            f"{self.relay.http_origin}/api/rooms/{code}/join",
            {"playerName": "WsGuest", "protocol": "generic_relay", "gameVersion": "v1.1"},
        )

        ws1_url = build_ws_url(self.relay.http_origin, created["wsPath"])
        ws2_url = build_ws_url(self.relay.http_origin, joined["wsPath"])

        with (
            SimpleWebSocketClient(ws1_url, auto_connect=True) as ws1,
            SimpleWebSocketClient(ws2_url, auto_connect=True) as ws2,
        ):
            w1 = ws1.recv_json()
            w2 = ws2.recv_json()
            pj = ws1.recv_json()
            self.assertIsNotNone(w1)
            self.assertIsNotNone(w2)
            self.assertIsNotNone(pj)
            assert w1 is not None and w2 is not None and pj is not None
            self.assertEqual(w1["op"], "welcome")
            self.assertEqual(w2["op"], "welcome")
            self.assertEqual(pj["op"], "peer_joined")

            # RFC 6455 control Ping -> server replies with control Pong
            ws1.pong_event.clear()
            ws1.send_ping(b"mtm-rfc6455-ping")
            ws1.send_json({"op": "ping", "ts": 424242})
            app_pong = ws1.recv_json()
            self.assertEqual(app_pong, {"op": "pong", "ts": 424242})
            self.assertTrue(ws1.pong_event.is_set())
            self.assertEqual(ws1.last_pong_payload, b"mtm-rfc6455-ping")

            # 70 KB raw binary WebSocket frame exercises 64-bit length framing in both client & server
            large_blob = make_deterministic_cat_blob(70 * 1024)
            ws1.send_binary(large_blob)
            relayed = ws2.recv_json()
            self.assertIsNotNone(relayed)
            assert relayed is not None
            self.assertEqual(relayed["op"], "relay")
            self.assertEqual(relayed["fromSeat"], 1)
            self.assertEqual(mp_bridge.decode_relay_payload(relayed), large_blob)

    def test_cli_lobbies_and_host_join_subcommands(self) -> None:
        """Verify CLI `host --public`, `lobbies` (JSON + table), and `join` subprocess execution."""
        mp_bridge_py = os.path.join(TOOLS_DIR, "mp_bridge.py")
        echo_server = _FakeFramedTcpServer()
        host_proc: subprocess.Popen[str] | None = None
        join_proc: subprocess.Popen[str] | None = None

        try:
            host_proc = subprocess.Popen(
                [
                    sys.executable,
                    mp_bridge_py,
                    "host",
                    "--server",
                    self.relay.http_origin,
                    "--protocol",
                    "generic_relay",
                    "--target",
                    f"127.0.0.1:{echo_server.port}",
                    "--name",
                    "CliHost",
                    "--mode",
                    "coop_4p",
                    "--max-players",
                    "4",
                    "--public",
                    "--game-version",
                    "v1.1",
                ],
                cwd=REPO_ROOT,
                stdout=subprocess.PIPE,
                stderr=subprocess.PIPE,
                text=True,
                encoding="utf-8",
            )

            room_code = ""
            assert host_proc.stdout is not None
            for _ in range(20):
                line = host_proc.stdout.readline()
                if not line:
                    break
                m = re.search(r"ROOM CODE\s*:\s*([A-Z2-9]{4})", line)
                if m:
                    room_code = m.group(1)
                if line.strip().startswith("====") and room_code:
                    break
            self.assertRegex(room_code, r"^[A-Z2-9]{4}$")

            # Test `lobbies --json` and human-readable `lobbies` via in-process main() capture
            lobbies_json_proc = subprocess.run(
                [
                    sys.executable,
                    mp_bridge_py,
                    "lobbies",
                    "--server",
                    self.relay.http_origin,
                    "--protocol",
                    "generic_relay",
                    "--json",
                ],
                cwd=REPO_ROOT,
                capture_output=True,
                text=True,
                timeout=10.0,
            )
            self.assertEqual(lobbies_json_proc.returncode, 0, lobbies_json_proc.stderr)
            parsed_lobbies = json.loads(lobbies_json_proc.stdout)
            self.assertTrue(any(r["roomCode"] == room_code for r in parsed_lobbies["lobbies"]))

            lobbies_tbl_proc = subprocess.run(
                [
                    sys.executable,
                    mp_bridge_py,
                    "lobbies",
                    "--server",
                    self.relay.http_origin,
                    "--protocol",
                    "generic_relay",
                ],
                cwd=REPO_ROOT,
                capture_output=True,
                text=True,
                timeout=10.0,
            )
            self.assertEqual(lobbies_tbl_proc.returncode, 0, lobbies_tbl_proc.stderr)
            self.assertIn(room_code, lobbies_tbl_proc.stdout)
            self.assertIn("CliHost", lobbies_tbl_proc.stdout)

            # Launch CLI `join` bound to ephemeral port `127.0.0.1:0` and parse bound port from banner
            join_proc = subprocess.Popen(
                [
                    sys.executable,
                    mp_bridge_py,
                    "join",
                    room_code,
                    "--server",
                    self.relay.http_origin,
                    "--protocol",
                    "generic_relay",
                    "--listen",
                    "127.0.0.1:0",
                    "--name",
                    "CliGuest",
                    "--game-version",
                    "v1.1",
                ],
                cwd=REPO_ROOT,
                stdout=subprocess.PIPE,
                stderr=subprocess.PIPE,
                text=True,
                encoding="utf-8",
            )

            bound_port = 0
            assert join_proc.stdout is not None
            for _ in range(20):
                line = join_proc.stdout.readline()
                if not line:
                    break
                m = re.search(r"Local Listen:\s*127\.0\.0\.1:(\d+)", line)
                if m:
                    bound_port = int(m.group(1))
                if line.strip().startswith("====") and bound_port:
                    break
            self.assertGreater(bound_port, 0)

            with socket.create_connection(("127.0.0.1", bound_port), timeout=5.0) as cli_client:
                cli_client.settimeout(5.0)
                send_u32_frame(cli_client, b"CLI_PING_OVER_RELAY")
                srv_conn = echo_server.next_connection(timeout=5.0)
                self.assertEqual(recv_u32_frame(srv_conn), b"CLI_PING_OVER_RELAY")
                send_u32_frame(srv_conn, b"CLI_PONG_FROM_HOST")
                self.assertEqual(recv_u32_frame(cli_client), b"CLI_PONG_FROM_HOST")
        finally:
            for proc in (join_proc, host_proc):
                if proc is not None:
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
            echo_server.close()

    def test_leave_requires_host_token_and_http_rate_limits(self) -> None:
        """Verify `POST /api/rooms/:code/leave` hostToken auth (`401`/`403`/`200`) and `429` + `Retry-After`."""
        isolated = ManagedLocalRelay()
        isolated.start()
        try:
            status, created = http_request_json(
                "POST",
                f"{isolated.http_origin}/api/rooms",
                {
                    "protocol": "modthemew",
                    "mode": "vs_1v1",
                    "hostName": "AuthHost",
                    "maxPlayers": 2,
                    "isPublic": True,
                    "gameVersion": "v1.1",
                },
            )
            self.assertEqual(status, 201)
            code = str(created["roomCode"])
            host_token = str(created["hostToken"])
            self.assertGreaterEqual(len(host_token), 32)

            # Missing hostToken -> 401 HOST_TOKEN_REQUIRED
            with self.assertRaises(MatchmakerHttpError) as no_tok:
                http_request_json("POST", f"{isolated.http_origin}/api/rooms/{code}/leave", {})
            self.assertEqual(no_tok.exception.status, 401)
            self.assertEqual(no_tok.exception.code, "HOST_TOKEN_REQUIRED")

            # Invalid hostToken -> 403 INVALID_HOST_TOKEN
            with self.assertRaises(MatchmakerHttpError) as bad_tok:
                http_request_json(
                    "POST",
                    f"{isolated.http_origin}/api/rooms/{code}/leave",
                    {"hostToken": "0" * 48},
                )
            self.assertEqual(bad_tok.exception.status, 403)
            self.assertEqual(bad_tok.exception.code, "INVALID_HOST_TOKEN")

            # Room must still be open after unauthorized attempts
            st_open, _ = http_request_json("GET", f"{isolated.http_origin}/api/rooms/{code}")
            self.assertEqual(st_open, 200)

            # Valid hostToken closes room cleanly
            st_closed, closed_body = http_request_json(
                "POST",
                f"{isolated.http_origin}/api/rooms/{code}/leave",
                {"hostToken": host_token},
            )
            self.assertEqual(st_closed, 200)
            self.assertEqual(closed_body.get("status"), "closed")

            with self.assertRaises(MatchmakerHttpError) as gone:
                http_request_json("GET", f"{isolated.http_origin}/api/rooms/{code}")
            self.assertEqual(gone.exception.status, 404)

            # Exhaust remaining `rooms_leave` quota (15/60s total; 3 used above -> 12 more, then 16th hits 429)
            for _ in range(12):
                with self.assertRaises(MatchmakerHttpError) as not_found:
                    http_request_json(
                        "POST",
                        f"{isolated.http_origin}/api/rooms/{code}/leave",
                        {"hostToken": host_token},
                    )
                self.assertEqual(not_found.exception.status, 404)

            with self.assertRaises(MatchmakerHttpError) as limited:
                http_request_json(
                    "POST",
                    f"{isolated.http_origin}/api/rooms/{code}/leave",
                    {"hostToken": host_token},
                )
            self.assertEqual(limited.exception.status, 429)
            self.assertEqual(limited.exception.code, "RATE_LIMITED")
            self.assertIsNotNone(limited.exception.retry_after)
            assert limited.exception.retry_after is not None
            self.assertGreaterEqual(limited.exception.retry_after, 1)
            self.assertIn("retry-after", limited.exception.headers)
        finally:
            isolated.stop()


if __name__ == "__main__":
    unittest.main()
