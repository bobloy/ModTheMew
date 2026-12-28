#!/usr/bin/env python3
"""
mp_bridge.py -- Zero-dependency open multi-protocol TCP-to-WebSocket Relay Bridge
for Mewgenics multiplayer mods (`SanTertrust/mgmp`, `DcrfYang/CoMeow`, `pvp`,
`generic_relay`, etc.) over `server/matchmaker/` (`ws://` and `wss://`).

Pure Python 3.14 standard library (`socket`, `ssl`, `hashlib`, `base64`, `struct`,
`urllib`, `threading`, `json`, `argparse`) -- zero third-party pip packages required.

Subcommands:
  host     Create a matchmaker room (`POST /api/rooms`), print the 4-char Room Code,
           connect as Seat 1, and maintain one isolated local TCP connection to
           `--target <host:port>` per remote peer seat.
  join     Join a room by 4-char code (`POST /api/rooms/<CODE>/join`), listen on
           `--listen <host:port>`, and tunnel the local mod's TCP stream to Seat 1.
  lobbies  Query `GET /api/lobbies` filtered by optional `--protocol`, `--mode`,
           and `--game-version`.
"""

from __future__ import annotations

import argparse
import base64
import hashlib
import json
import os
import signal
import socket
import ssl
import struct
import sys
import threading
import time
import urllib.error
import urllib.parse
import urllib.request
from typing import Any

WS_GUID = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11"
DEFAULT_SERVER_URL = os.environ.get("MODTHEMEW_MATCHMAKER_URL", "http://127.0.0.1:19480")
DEFAULT_USER_AGENT = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) ModTheMew/0.11.0"
DEFAULT_CHUNK_BYTES = 32 * 1024
MAX_EARLY_BUFFER_BYTES = 1024 * 1024

WS_OP_CONTINUATION = 0x0
WS_OP_TEXT = 0x1
WS_OP_BINARY = 0x2
WS_OP_CLOSE = 0x8
WS_OP_PING = 0x9
WS_OP_PONG = 0xA


class MpBridgeError(RuntimeError):
    """Base error for matchmaker HTTP, WebSocket, or bridge failures."""


class MatchmakerHttpError(MpBridgeError):
    """HTTP error returned by `server/matchmaker/`."""

    def __init__(
        self,
        status: int,
        code: str,
        message: str,
        payload: dict[str, Any] | None = None,
        *,
        retry_after: int | None = None,
        headers: dict[str, str] | None = None,
    ) -> None:
        super().__init__(f"HTTP {status} [{code}]: {message}")
        self.status = status
        self.code = code
        self.error_message = message
        self.payload = payload or {}
        self.retry_after = retry_after
        self.headers = headers or {}


class WebSocketError(MpBridgeError):
    """RFC 6455 WebSocket handshake or framing error."""


class WebSocketHandshakeError(WebSocketError):
    """Non-101 or malformed HTTP Upgrade response during WebSocket handshake."""

    def __init__(self, status: int, message: str, body: str = "") -> None:
        detail = f"WebSocket upgrade failed ({status}): {message}"
        if body:
            detail = f"{detail} -- {body}"
        super().__init__(detail)
        self.status = status
        self.body = body


def parse_host_port(
    value: str | tuple[str, int],
    *,
    default_host: str = "127.0.0.1",
    allow_zero_port: bool = False,
) -> tuple[str, int]:
    """Parse `host:port`, `[ipv6]:port`, `:port`, or `(host, port)` into `(host, port)`."""
    if isinstance(value, tuple) and len(value) == 2:
        host, port = str(value[0]).strip() or default_host, int(value[1])
    elif isinstance(value, str):
        raw = value.strip()
        if not raw:
            raise ValueError("Empty host:port specification")
        if raw.startswith("["):
            end_bracket = raw.find("]")
            if end_bracket == -1 or end_bracket + 1 >= len(raw) or raw[end_bracket + 1] != ":":
                raise ValueError(f"Invalid IPv6 [host]:port specification: {value!r}")
            host = raw[1:end_bracket].strip() or default_host
            port_str = raw[end_bracket + 2 :].strip()
        else:
            if ":" not in raw:
                raise ValueError(f"Expected host:port format, got {value!r}")
            host_part, port_str = raw.rsplit(":", 1)
            host = host_part.strip() or default_host
        try:
            port = int(port_str)
        except ValueError as exc:
            raise ValueError(f"Invalid TCP port in {value!r}") from exc
    else:
        raise TypeError(f"Expected host:port str or (host, port) tuple, got {type(value).__name__}")

    min_port = 0 if allow_zero_port else 1
    if not (min_port <= port <= 65535):
        raise ValueError(f"TCP port {port} out of range ({min_port}..65535)")
    return host, port


def format_host_port(host: str, port: int) -> str:
    if ":" in host and not host.startswith("["):
        return f"[{host}]:{port}"
    return f"{host}:{port}"


def normalize_http_origin(server_url: str) -> str:
    """Normalize an `http(s)://` or `ws(s)://` matchmaker server URL to an `http(s)://` base URL."""
    raw = (server_url or "").strip()
    if not raw:
        raw = DEFAULT_SERVER_URL
    if "://" not in raw:
        raw = f"http://{raw}"
    parts = urllib.parse.urlsplit(raw)
    scheme = parts.scheme.lower()
    if scheme == "ws":
        http_scheme = "http"
    elif scheme == "wss":
        http_scheme = "https"
    elif scheme in ("http", "https"):
        http_scheme = scheme
    else:
        raise ValueError(f"Unsupported server URL scheme {parts.scheme!r} in {server_url!r}")
    if not parts.netloc:
        raise ValueError(f"Server URL missing host: {server_url!r}")
    base_path = parts.path.rstrip("/")
    return urllib.parse.urlunsplit((http_scheme, parts.netloc, base_path, "", ""))


def build_ws_url(server_url: str, ws_path: str) -> str:
    """Combine `server_url` (`http/https/ws/wss`) with server-returned `wsPath` into `ws(s)://...`."""
    http_base = normalize_http_origin(server_url)
    parts = urllib.parse.urlsplit(http_base)
    ws_scheme = "wss" if parts.scheme == "https" else "ws"
    path_and_query = ws_path if ws_path.startswith("/") else f"/{ws_path}"
    ws_parts = urllib.parse.urlsplit(path_and_query)
    full_path = f"{parts.path.rstrip('/')}{ws_parts.path}"
    return urllib.parse.urlunsplit((ws_scheme, parts.netloc, full_path, ws_parts.query, ""))


def http_request_json(
    method: str,
    url: str,
    body: dict[str, Any] | None = None,
    *,
    headers: dict[str, str] | None = None,
    timeout: float = 10.0,
) -> tuple[int, dict[str, Any]]:
    """Perform an HTTP JSON request using stdlib `urllib.request`, closing sockets cleanly."""
    req_headers = {
        "Accept": "application/json",
        "User-Agent": DEFAULT_USER_AGENT,
    }
    if headers:
        req_headers.update(headers)

    payload_bytes: bytes | None = None
    if body is not None:
        payload_bytes = json.dumps(body, separators=(",", ":")).encode("utf-8")
        req_headers["Content-Type"] = "application/json; charset=utf-8"

    req = urllib.request.Request(url, data=payload_bytes, headers=req_headers, method=method.upper())
    try:
        with urllib.request.urlopen(req, timeout=timeout) as resp:
            status = int(resp.status)
            raw_bytes = resp.read()
    except urllib.error.HTTPError as exc:
        resp_headers = {k.lower(): v for k, v in exc.headers.items()} if exc.headers else {}
        try:
            err_raw = exc.read()
        finally:
            exc.close()
        parsed_err: dict[str, Any] = {}
        if err_raw:
            try:
                obj = json.loads(err_raw.decode("utf-8", errors="replace"))
                if isinstance(obj, dict):
                    parsed_err = obj
            except json.JSONDecodeError:
                pass
        err_info = parsed_err.get("error") if isinstance(parsed_err.get("error"), dict) else {}
        code = str(err_info.get("code") or f"HTTP_{exc.code}")
        msg = str(err_info.get("message") or exc.reason or "HTTP request failed")
        retry_after: int | None = None
        ra_hdr = resp_headers.get("retry-after")
        if ra_hdr and ra_hdr.strip().isdigit():
            retry_after = int(ra_hdr.strip())
        elif isinstance(err_info.get("retryAfter"), int):
            retry_after = int(err_info["retryAfter"])
        raise MatchmakerHttpError(
            int(exc.code),
            code,
            msg,
            parsed_err,
            retry_after=retry_after,
            headers=resp_headers,
        ) from None
    except urllib.error.URLError as exc:
        raise MpBridgeError(f"Failed to reach matchmaker {url}: {exc.reason}") from exc

    if not raw_bytes:
        return status, {}
    try:
        parsed = json.loads(raw_bytes.decode("utf-8"))
    except (UnicodeDecodeError, json.JSONDecodeError) as exc:
        raise MpBridgeError(f"Malformed JSON response from {url}") from exc
    if not isinstance(parsed, dict):
        raise MpBridgeError(f"Expected JSON object from {url}, got {type(parsed).__name__}")
    return status, parsed


def list_public_lobbies(
    server_url: str = DEFAULT_SERVER_URL,
    *,
    protocol: str | None = None,
    mode: str | None = None,
    game_version: str | None = None,
    timeout: float = 10.0,
) -> list[dict[str, Any]]:
    """Call `GET /api/lobbies` with optional `protocol`, `mode`, and `gameVersion` filters."""
    base = normalize_http_origin(server_url)
    query_params: dict[str, str] = {}
    if protocol:
        query_params["protocol"] = protocol
    if mode:
        query_params["mode"] = mode
    if game_version:
        query_params["gameVersion"] = game_version

    url = f"{base}/api/lobbies"
    if query_params:
        url = f"{url}?{urllib.parse.urlencode(query_params)}"
    _, data = http_request_json("GET", url, timeout=timeout)
    lobbies = data.get("lobbies", [])
    return list(lobbies) if isinstance(lobbies, list) else []


def format_lobbies_table(lobbies: list[dict[str, Any]]) -> str:
    """Format `GET /api/lobbies` results as a clean human-readable fixed-width table."""
    if not lobbies:
        return "No open public lobbies found."
    header = f"{'CODE':<6} {'PROTOCOL':<15} {'MODE':<16} {'VER':<8} {'PLAYERS':<8} {'AGE':<7} {'HOST'}"
    sep = "-" * len(header)
    lines = [header, sep]
    for row in lobbies:
        code = str(row.get("roomCode", "????"))[:6]
        proto = str(row.get("protocol", ""))[:15]
        mode = str(row.get("mode", ""))[:16]
        ver = str(row.get("gameVersion", ""))[:8]
        players = f"{row.get('playerCount', 0)}/{row.get('maxPlayers', 0)}"
        age = f"{row.get('ageSeconds', 0)}s"
        host = str(row.get("hostName", ""))
        lines.append(f"{code:<6} {proto:<15} {mode:<16} {ver:<8} {players:<8} {age:<7} {host}")
    return "\n".join(lines)


# ── RFC 6455 Pure-Stdlib WebSocket Client ─────────────────────────────────────


def mask_websocket_payload(payload: bytes, mask_key: bytes) -> bytes:
    """XOR-mask or unmask `payload` with a 4-byte RFC 6455 masking key in C-speed big-int XOR."""
    if len(mask_key) != 4:
        raise ValueError("WebSocket mask_key must be exactly 4 bytes")
    n = len(payload)
    if n == 0:
        return b""
    repeated = (mask_key * ((n // 4) + 1))[:n]
    return (int.from_bytes(payload, "big") ^ int.from_bytes(repeated, "big")).to_bytes(n, "big")


def encode_client_ws_frame(
    opcode: int,
    payload: bytes | bytearray | memoryview = b"",
    *,
    mask_key: bytes | None = None,
    fin: bool = True,
) -> bytes:
    """
    Encode a client-to-server RFC 6455 WebSocket frame with mandatory client masking (`MASK=1`)
    and 7-bit (`<126`), 16-bit (`126..65535`), or 64-bit (`>=65536`) payload length headers.
    """
    raw = bytes(payload)
    n = len(raw)
    if (opcode & 0x08) != 0:
        if not fin:
            raise ValueError("RFC 6455 control frames cannot be fragmented")
        if n > 125:
            raise ValueError(f"RFC 6455 control frame payload ({n} B) exceeds 125-byte limit")

    b0 = (0x80 if fin else 0x00) | (opcode & 0x0F)
    if n < 126:
        header = struct.pack("!BB", b0, 0x80 | n)
    elif n <= 0xFFFF:
        header = struct.pack("!BBH", b0, 0x80 | 126, n)
    else:
        header = struct.pack("!BBQ", b0, 0x80 | 127, n)

    key = mask_key if mask_key is not None else os.urandom(4)
    masked = mask_websocket_payload(raw, key)
    return header + key + masked


class SimpleWebSocketClient:
    """
    Thread-safe RFC 6455 WebSocket client supporting `ws://` and `wss://`, 7/16/64-bit
    payload lengths, mandatory client masking, fragmented frames, automatic ping/pong,
    and clean close handshakes using only the Python standard library.
    """

    def __init__(
        self,
        url: str,
        *,
        connect_timeout: float = 10.0,
        ssl_context: ssl.SSLContext | None = None,
        headers: dict[str, str] | None = None,
        max_frame_bytes: int = 4 * 1024 * 1024,
        auto_connect: bool = False,
    ) -> None:
        self.url = url
        self.connect_timeout = connect_timeout
        self.ssl_context = ssl_context
        self.extra_headers = dict(headers) if headers else {}
        self.max_frame_bytes = max_frame_bytes

        self._sock: socket.socket | None = None
        self._rx_buf = bytearray()
        self._write_lock = threading.Lock()
        self._state_lock = threading.Lock()
        self._connected = False
        self._close_sent = False
        self._closed = False

        self.close_code: int | None = None
        self.close_reason: str = ""
        self.last_pong_payload: bytes = b""
        self.pong_event = threading.Event()

        if auto_connect:
            self.connect()

    def __enter__(self) -> SimpleWebSocketClient:
        if not self._connected:
            self.connect()
        return self

    def __exit__(self, exc_type: Any, exc: Any, tb: Any) -> None:
        self.close()

    @property
    def is_connected(self) -> bool:
        return self._connected and not self._closed

    def connect(self) -> SimpleWebSocketClient:
        with self._state_lock:
            if self._connected:
                return self
            if self._closed:
                raise WebSocketError("Cannot reconnect a closed SimpleWebSocketClient instance")

        parts = urllib.parse.urlsplit(self.url)
        scheme = parts.scheme.lower()
        if scheme not in ("ws", "wss"):
            raise ValueError(f"WebSocket URL must use ws:// or wss://, got {self.url!r}")

        hostname = parts.hostname
        if not hostname:
            raise ValueError(f"WebSocket URL missing hostname: {self.url!r}")
        default_port = 443 if scheme == "wss" else 80
        port = parts.port or default_port

        raw_sock: socket.socket | None = None
        sock: socket.socket | None = None
        try:
            raw_sock = socket.create_connection((hostname, port), timeout=self.connect_timeout)
            try:
                raw_sock.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
            except OSError:
                pass

            if scheme == "wss":
                ctx = self.ssl_context or ssl.create_default_context()
                sock = ctx.wrap_socket(raw_sock, server_hostname=hostname)
                raw_sock = None
            else:
                sock = raw_sock
                raw_sock = None

            target_path = parts.path or "/"
            if parts.query:
                target_path = f"{target_path}?{parts.query}"

            host_hdr = format_host_port(hostname, port) if port != default_port else (
                f"[{hostname}]" if ":" in hostname else hostname
            )
            ws_key = base64.b64encode(os.urandom(16)).decode("ascii")
            expected_accept = base64.b64encode(
                hashlib.sha1((ws_key + WS_GUID).encode("ascii")).digest()
            ).decode("ascii")

            has_custom_ua = any(k.lower() == "user-agent" for k in self.extra_headers)
            req_lines = [
                f"GET {target_path} HTTP/1.1",
                f"Host: {host_hdr}",
                "Upgrade: websocket",
                "Connection: Upgrade",
                f"Sec-WebSocket-Key: {ws_key}",
                "Sec-WebSocket-Version: 13",
            ]
            if not has_custom_ua:
                req_lines.append(f"User-Agent: {DEFAULT_USER_AGENT}")
            for hk, hv in self.extra_headers.items():
                req_lines.append(f"{hk}: {hv}")
            req_lines.append("")
            req_lines.append("")
            sock.sendall("\r\n".join(req_lines).encode("utf-8"))

            header_buf = bytearray()
            header_end = -1
            while header_end == -1:
                if len(header_buf) > 32768:
                    raise WebSocketHandshakeError(0, "HTTP upgrade response headers exceeded 32 KB")
                chunk = sock.recv(4096)
                if not chunk:
                    raise WebSocketHandshakeError(0, "Connection closed during WebSocket handshake")
                header_buf.extend(chunk)
                header_end = header_buf.find(b"\r\n\r\n")

            raw_header_bytes = bytes(header_buf[:header_end])
            leftover = bytes(header_buf[header_end + 4 :])

            header_lines = raw_header_bytes.decode("iso-8859-1").split("\r\n")
            status_line = header_lines[0]
            status_parts = status_line.split(" ", 2)
            if len(status_parts) < 2 or not status_parts[1].isdigit():
                raise WebSocketHandshakeError(0, f"Malformed HTTP status line: {status_line!r}")
            status_code = int(status_parts[1])
            reason_phrase = status_parts[2] if len(status_parts) > 2 else ""

            resp_headers: dict[str, str] = {}
            for line in header_lines[1:]:
                if ":" in line:
                    k, v = line.split(":", 1)
                    resp_headers[k.strip().lower()] = v.strip()

            if status_code != 101:
                body_bytes = bytearray(leftover)
                content_len_str = resp_headers.get("content-length")
                if content_len_str and content_len_str.isdigit():
                    target_len = min(int(content_len_str), 16384)
                    while len(body_bytes) < target_len:
                        more = sock.recv(target_len - len(body_bytes))
                        if not more:
                            break
                        body_bytes.extend(more)
                raise WebSocketHandshakeError(
                    status_code,
                    reason_phrase or "HTTP Upgrade rejected",
                    body_bytes.decode("utf-8", errors="replace"),
                )

            upgrade_val = resp_headers.get("upgrade", "").lower()
            conn_val = resp_headers.get("connection", "").lower()
            accept_val = resp_headers.get("sec-websocket-accept", "")
            if "websocket" not in upgrade_val or "upgrade" not in conn_val:
                raise WebSocketHandshakeError(101, "Missing Upgrade: websocket / Connection: Upgrade headers")
            if accept_val != expected_accept:
                raise WebSocketHandshakeError(
                    101,
                    f"Invalid Sec-WebSocket-Accept {accept_val!r} (expected {expected_accept!r})",
                )

            sock.settimeout(None)
            with self._state_lock:
                self._sock = sock
                if leftover:
                    self._rx_buf.extend(leftover)
                self._connected = True
            sock = None
            return self
        finally:
            if sock is not None:
                try:
                    sock.close()
                except OSError:
                    pass
            if raw_sock is not None:
                try:
                    raw_sock.close()
                except OSError:
                    pass

    def send_frame(self, opcode: int, payload: bytes | bytearray | memoryview = b"") -> None:
        frame = encode_client_ws_frame(opcode, payload)
        with self._write_lock:
            sock = self._sock
            if sock is None or self._closed:
                raise WebSocketError("WebSocket is closed")
            sock.sendall(frame)

    def send_text(self, text: str) -> None:
        self.send_frame(WS_OP_TEXT, text.encode("utf-8"))

    def send_json(self, obj: Any) -> None:
        self.send_text(json.dumps(obj, separators=(",", ":")))

    def send_binary(self, data: bytes | bytearray | memoryview) -> None:
        self.send_frame(WS_OP_BINARY, data)

    def send_ping(self, payload: bytes = b"") -> None:
        self.send_frame(WS_OP_PING, payload[:125])

    def send_pong(self, payload: bytes = b"") -> None:
        self.send_frame(WS_OP_PONG, payload[:125])

    def _read_exact(self, n: int) -> bytes | None:
        if n == 0:
            return b""
        while len(self._rx_buf) < n:
            sock = self._sock
            if sock is None:
                return None
            try:
                chunk = sock.recv(max(4096, min(65536, n - len(self._rx_buf))))
            except OSError:
                return None
            if not chunk:
                return None
            self._rx_buf.extend(chunk)
        out = bytes(self._rx_buf[:n])
        del self._rx_buf[:n]
        return out

    def recv_message(self) -> tuple[int, bytes] | None:
        """
        Read the next complete WebSocket data message, returning `(opcode, payload_bytes)`,
        where `opcode` is `WS_OP_TEXT` (`0x1`) or `WS_OP_BINARY` (`0x2`), or `None` on close/EOF.
        Automatically responds to RFC 6455 Ping frames with Pong frames.
        """
        frag_opcode: int | None = None
        frag_chunks: list[bytes] = []
        frag_total = 0

        while True:
            hdr = self._read_exact(2)
            if hdr is None:
                self._mark_closed()
                return None

            b0, b1 = hdr[0], hdr[1]
            fin = (b0 & 0x80) != 0
            rsv = b0 & 0x70
            opcode = b0 & 0x0F
            masked = (b1 & 0x80) != 0
            len7 = b1 & 0x7F

            if rsv != 0:
                self.close(1002, "Unsupported RSV bits")
                raise WebSocketError(f"Received frame with non-zero RSV bits: 0x{rsv:02x}")

            if len7 == 126:
                ext = self._read_exact(2)
                if ext is None:
                    self._mark_closed()
                    return None
                payload_len = struct.unpack("!H", ext)[0]
            elif len7 == 127:
                ext = self._read_exact(8)
                if ext is None:
                    self._mark_closed()
                    return None
                payload_len = struct.unpack("!Q", ext)[0]
            else:
                payload_len = len7

            if payload_len > self.max_frame_bytes:
                self.close(1009, "Frame too large")
                raise WebSocketError(
                    f"Inbound WebSocket frame ({payload_len} B) exceeds {self.max_frame_bytes} B limit"
                )

            mask_key = b""
            if masked:
                mk = self._read_exact(4)
                if mk is None:
                    self._mark_closed()
                    return None
                mask_key = mk

            payload = self._read_exact(payload_len)
            if payload is None:
                self._mark_closed()
                return None
            if masked and payload:
                payload = mask_websocket_payload(payload, mask_key)

            # Control frames (0x8 Close, 0x9 Ping, 0xA Pong) may appear mid-fragment
            if (opcode & 0x08) != 0:
                if not fin or payload_len > 125:
                    self.close(1002, "Invalid control frame")
                    raise WebSocketError("Received fragmented or oversized control frame")

                if opcode == WS_OP_CLOSE:
                    if len(payload) >= 2:
                        self.close_code = struct.unpack("!H", payload[:2])[0]
                        self.close_reason = payload[2:].decode("utf-8", errors="replace")
                    else:
                        self.close_code = 1000
                        self.close_reason = ""
                    self._send_close_once(self.close_code or 1000, "")
                    self._mark_closed()
                    return None

                if opcode == WS_OP_PING:
                    try:
                        self.send_pong(payload)
                    except OSError:
                        pass
                    continue

                if opcode == WS_OP_PONG:
                    self.last_pong_payload = payload
                    self.pong_event.set()
                    continue

                self.close(1002, f"Unsupported control opcode {opcode}")
                raise WebSocketError(f"Unsupported control opcode {opcode}")

            if opcode == WS_OP_CONTINUATION:
                if frag_opcode is None:
                    self.close(1002, "Unexpected continuation frame")
                    raise WebSocketError("Unexpected continuation frame")
                frag_total += len(payload)
                if frag_total > self.max_frame_bytes:
                    self.close(1009, "Fragmented message too large")
                    raise WebSocketError("Fragmented WebSocket message exceeds max_frame_bytes")
                frag_chunks.append(payload)
                if fin:
                    out_op = frag_opcode
                    out_bytes = b"".join(frag_chunks)
                    frag_opcode = None
                    frag_chunks.clear()
                    frag_total = 0
                    return out_op, out_bytes
                continue

            if opcode in (WS_OP_TEXT, WS_OP_BINARY):
                if frag_opcode is not None:
                    self.close(1002, "Unfinished fragmented message")
                    raise WebSocketError("New data frame started before fragmented message finished")
                if fin:
                    return opcode, payload
                frag_opcode = opcode
                frag_chunks = [payload]
                frag_total = len(payload)
                continue

            self.close(1002, f"Unsupported opcode {opcode}")
            raise WebSocketError(f"Unsupported WebSocket opcode {opcode}")

    def recv_json(self) -> dict[str, Any] | None:
        msg = self.recv_message()
        if msg is None:
            return None
        opcode, raw = msg
        text = raw.decode("utf-8")
        parsed = json.loads(text)
        if not isinstance(parsed, dict):
            raise WebSocketError(f"Expected JSON object frame (opcode={opcode}), got {type(parsed).__name__}")
        return parsed

    def _send_close_once(self, code: int = 1000, reason: str = "") -> None:
        with self._state_lock:
            if self._close_sent or not self._connected or self._sock is None:
                return
            self._close_sent = True
            sock = self._sock

        reason_bytes = reason.encode("utf-8")[:120]
        close_payload = struct.pack("!H", code) + reason_bytes
        frame = encode_client_ws_frame(WS_OP_CLOSE, close_payload)
        with self._write_lock:
            try:
                sock.sendall(frame)
            except OSError:
                pass

    def _mark_closed(self) -> None:
        with self._state_lock:
            self._closed = True
            sock = self._sock
            self._sock = None
        if sock is not None:
            try:
                sock.shutdown(socket.SHUT_RDWR)
            except OSError:
                pass
            try:
                sock.close()
            except OSError:
                pass

    def close(self, code: int = 1000, reason: str = "") -> None:
        self._send_close_once(code, reason)
        self._mark_closed()


# ── Relay Payload Helpers ─────────────────────────────────────────────────────


def decode_relay_payload(msg: dict[str, Any]) -> bytes:
    """Decode a `server/matchmaker/` `relay` frame payload (`base64`, `hex`, or `utf8`)."""
    payload = msg.get("payload", "")
    if not isinstance(payload, str):
        raise ValueError("Relay payload must be a string")
    if not payload:
        return b""
    is_binary = bool(msg.get("isBinary", False))
    encoding = msg.get("encoding")
    if not is_binary and encoding is None:
        return payload.encode("utf-8")
    if encoding == "hex":
        return bytes.fromhex(payload)
    if encoding == "utf8":
        return payload.encode("utf-8")
    return base64.b64decode(payload)


def build_tcp_data_relay_frame(data: bytes, to_seat: int) -> dict[str, Any]:
    return {
        "op": "relay",
        "type": "TCP_DATA",
        "isBinary": True,
        "encoding": "base64",
        "payload": base64.b64encode(data).decode("ascii"),
        "toSeat": to_seat,
    }


def build_tcp_control_relay_frame(msg_type: str, to_seat: int) -> dict[str, Any]:
    return {
        "op": "relay",
        "type": msg_type,
        "isBinary": False,
        "encoding": "utf8",
        "payload": "",
        "toSeat": to_seat,
    }


# ── Host & Joiner TCP-to-WebSocket Bridge Classes ─────────────────────────────


class _HostSeatConnection:
    def __init__(self, seat: int, conn_id: int, sock: socket.socket) -> None:
        self.seat = seat
        self.conn_id = conn_id
        self.sock = sock
        self.closed_by_remote = False
        self.closed = False
        self.reader_thread: threading.Thread | None = None


class MpBridgeHost:
    """
    Host-side multi-protocol TCP-to-WebSocket bridge.

    Creates a room via `POST /api/rooms`, connects to `ws(s)://.../ws/room/<CODE>` as
    Seat 1, and maintains one dedicated local TCP client connection to `target` per
    remote `fromSeat` (`2..maxPlayers`) with zero cross-talk between peers.
    """

    def __init__(
        self,
        target: str | tuple[str, int] = "127.0.0.1:27600",
        *,
        server_url: str = DEFAULT_SERVER_URL,
        protocol: str = "generic_relay",
        player_name: str = "Host",
        mode: str = "coop_4p",
        arena: str = "open_pit",
        max_players: int = 4,
        is_public: bool = True,
        game_version: str = "v1.1",
        chunk_size: int = DEFAULT_CHUNK_BYTES,
        connect_timeout: float = 10.0,
        keepalive_interval: float = 25.0,
        dial_on_peer_joined: bool = False,
        quiet: bool = True,
    ) -> None:
        self.target_host, self.target_port = parse_host_port(target, allow_zero_port=False)
        self.server_url = normalize_http_origin(server_url)
        self.protocol = protocol.strip().lower()
        self.player_name = player_name
        self.mode = mode
        self.arena = arena
        self.max_players = int(max_players)
        self.is_public = bool(is_public)
        self.game_version = game_version
        self.chunk_size = max(1024, min(int(chunk_size), 128 * 1024))
        self.connect_timeout = connect_timeout
        self.keepalive_interval = keepalive_interval
        self.dial_on_peer_joined = dial_on_peer_joined
        self.quiet = quiet

        self.room_code: str = ""
        self.seat: int = 1
        self.host_token: str = ""
        self.ws_path: str = ""
        self.ws_url: str = ""
        self.room_info: dict[str, Any] = {}
        self.welcome_info: dict[str, Any] = {}

        self._ws: SimpleWebSocketClient | None = None
        self._state_lock = threading.Lock()
        self._seat_locks: dict[int, threading.Lock] = {}
        self._seat_conns: dict[int, _HostSeatConnection] = {}
        self._seat_tcp_events: dict[int, threading.Event] = {}
        self._peer_events: dict[int, threading.Event] = {}
        self._conn_seq = 0
        self._all_reader_threads: list[threading.Thread] = []

        self._welcome_event = threading.Event()
        self._stop_event = threading.Event()
        self._ws_thread: threading.Thread | None = None
        self._keepalive_thread: threading.Thread | None = None
        self._started = False
        self._closed = False
        self._startup_error: BaseException | None = None

    def __enter__(self) -> MpBridgeHost:
        self.start()
        return self

    def __exit__(self, exc_type: Any, exc: Any, tb: Any) -> None:
        self.close()

    def _log(self, message: str) -> None:
        if not self.quiet:
            print(message, flush=True)

    def format_banner(self) -> str:
        vis = "public" if self.is_public else "private"
        target_str = format_host_port(self.target_host, self.target_port)
        return (
            "============================================================\n"
            f"  ModTheMew Multi-Protocol Relay Bridge (HOST)\n"
            f"  ROOM CODE   : {self.room_code}\n"
            f"  Protocol    : {self.protocol} (mode={self.mode}, version={self.game_version}, "
            f"max={self.max_players}, {vis})\n"
            f"  Server      : {self.server_url}\n"
            f"  Local Target: {target_str}\n"
            "============================================================"
        )

    def start(self) -> MpBridgeHost:
        if self._started:
            return self
        self._started = True

        create_body = {
            "protocol": self.protocol,
            "mode": self.mode,
            "arena": self.arena,
            "hostName": self.player_name,
            "maxPlayers": self.max_players,
            "isPublic": self.is_public,
            "gameVersion": self.game_version,
        }
        _, created = http_request_json(
            "POST",
            f"{self.server_url}/api/rooms",
            create_body,
            timeout=self.connect_timeout,
        )
        self.room_info = created
        self.room_code = str(created["roomCode"])
        self.seat = int(created.get("seat", 1))
        self.host_token = str(created.get("hostToken") or created.get("token") or "")
        self.ws_path = str(created["wsPath"])
        self.ws_url = build_ws_url(self.server_url, self.ws_path)

        ws = SimpleWebSocketClient(self.ws_url, connect_timeout=self.connect_timeout)
        try:
            ws.connect()
        except BaseException:
            ws.close()
            if self.room_code and self.host_token:
                try:
                    http_request_json(
                        "POST",
                        f"{self.server_url}/api/rooms/{urllib.parse.quote(self.room_code)}/leave",
                        {"hostToken": self.host_token},
                        timeout=min(self.connect_timeout, 5.0),
                    )
                except Exception:
                    pass
            raise
        self._ws = ws

        self._ws_thread = threading.Thread(
            target=self._ws_reader_loop,
            name=f"MpBridgeHost-WS-{self.room_code}",
            daemon=True,
        )
        self._ws_thread.start()

        if self.keepalive_interval > 0:
            self._keepalive_thread = threading.Thread(
                target=self._keepalive_loop,
                name=f"MpBridgeHost-Ping-{self.room_code}",
                daemon=True,
            )
            self._keepalive_thread.start()

        if not self._welcome_event.wait(timeout=self.connect_timeout):
            self.close()
            raise MpBridgeError(f"Timed out waiting for room {self.room_code} WebSocket welcome frame")
        if self._startup_error is not None:
            err = self._startup_error
            self.close()
            raise MpBridgeError(f"Host WebSocket failed during startup: {err}") from err

        self._log(self.format_banner())
        return self

    def active_seats(self) -> list[int]:
        with self._state_lock:
            return sorted(seat for seat, c in self._seat_conns.items() if not c.closed)

    def wait_for_peer(self, seat: int, timeout: float = 5.0) -> bool:
        with self._state_lock:
            ev = self._peer_events.setdefault(seat, threading.Event())
        return ev.wait(timeout=timeout)

    def wait_for_tcp_seat(self, seat: int, timeout: float = 5.0) -> bool:
        with self._state_lock:
            ev = self._seat_tcp_events.setdefault(seat, threading.Event())
        return ev.wait(timeout=timeout)

    def wait_forever(self) -> None:
        while not self._stop_event.wait(timeout=0.5):
            if self._ws is None or not self._ws.is_connected:
                break

    def _get_seat_lock(self, seat: int) -> threading.Lock:
        with self._state_lock:
            return self._seat_locks.setdefault(seat, threading.Lock())

    def _ensure_seat_connection_locked(self, seat: int) -> _HostSeatConnection:
        with self._state_lock:
            existing = self._seat_conns.get(seat)
            if existing is not None and not existing.closed:
                return existing

        tcp_sock = socket.create_connection(
            (self.target_host, self.target_port),
            timeout=self.connect_timeout,
        )
        try:
            tcp_sock.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
        except OSError:
            pass
        tcp_sock.settimeout(None)

        with self._state_lock:
            if self._stop_event.is_set():
                tcp_sock.close()
                raise MpBridgeError("Host bridge is stopping")
            self._conn_seq += 1
            conn = _HostSeatConnection(seat, self._conn_seq, tcp_sock)
            self._seat_conns[seat] = conn
            ready_ev = self._seat_tcp_events.setdefault(seat, threading.Event())
            t = threading.Thread(
                target=self._pump_seat_tcp_to_ws,
                args=(conn,),
                name=f"MpBridgeHost-Seat{seat}-{conn.conn_id}",
                daemon=True,
            )
            conn.reader_thread = t
            self._all_reader_threads.append(t)

        self._log(
            f"[host:{self.room_code}] Opened local TCP connection for Seat {seat} -> "
            f"{format_host_port(self.target_host, self.target_port)}"
        )
        t.start()
        ready_ev.set()
        return conn

    def _close_seat_connection(self, seat: int, *, closed_by_remote: bool) -> None:
        conn: _HostSeatConnection | None = None
        with self._state_lock:
            conn = self._seat_conns.pop(seat, None)
            if conn is not None:
                conn.closed_by_remote = conn.closed_by_remote or closed_by_remote
                conn.closed = True
                ev = self._seat_tcp_events.get(seat)
                if ev is not None:
                    ev.clear()
        if conn is not None:
            try:
                conn.sock.shutdown(socket.SHUT_RDWR)
            except OSError:
                pass
            try:
                conn.sock.close()
            except OSError:
                pass

    def _pump_seat_tcp_to_ws(self, conn: _HostSeatConnection) -> None:
        try:
            while not self._stop_event.is_set() and not conn.closed:
                try:
                    chunk = conn.sock.recv(self.chunk_size)
                except OSError:
                    break
                if not chunk:
                    break
                ws = self._ws
                if ws is None or not ws.is_connected:
                    break
                try:
                    ws.send_json(build_tcp_data_relay_frame(chunk, to_seat=conn.seat))
                except (OSError, WebSocketError):
                    break
        finally:
            was_current = False
            with self._state_lock:
                conn.closed = True
                if self._seat_conns.get(conn.seat) is conn:
                    del self._seat_conns[conn.seat]
                    was_current = True
                    ev = self._seat_tcp_events.get(conn.seat)
                    if ev is not None:
                        ev.clear()
            try:
                conn.sock.close()
            except OSError:
                pass

            if was_current and not conn.closed_by_remote and not self._stop_event.is_set():
                ws = self._ws
                if ws is not None and ws.is_connected:
                    try:
                        ws.send_json(build_tcp_control_relay_frame("TCP_EOF", to_seat=conn.seat))
                    except (OSError, WebSocketError):
                        pass

    def _keepalive_loop(self) -> None:
        while not self._stop_event.wait(timeout=self.keepalive_interval):
            ws = self._ws
            if ws is None or not ws.is_connected:
                return
            try:
                ws.send_json({"op": "ping", "ts": int(time.time() * 1000)})
            except (OSError, WebSocketError):
                return

    def _ws_reader_loop(self) -> None:
        ws = self._ws
        if ws is None:
            return
        try:
            while not self._stop_event.is_set():
                msg = ws.recv_json()
                if msg is None:
                    break
                op = msg.get("op")
                if op == "welcome":
                    self.welcome_info = msg
                    self.seat = int(msg.get("seat", 1))
                    for peer in msg.get("peers", []):
                        if isinstance(peer, dict) and "seat" in peer:
                            p_seat = int(peer["seat"])
                            with self._state_lock:
                                self._peer_events.setdefault(p_seat, threading.Event()).set()
                    self._welcome_event.set()
                    continue

                if op == "peer_joined":
                    peer_seat = int(msg.get("seat", 0))
                    player_name = str(msg.get("playerName", "Peer"))
                    if peer_seat > 0:
                        with self._state_lock:
                            self._peer_events.setdefault(peer_seat, threading.Event()).set()
                        self._log(f"[host:{self.room_code}] Seat {peer_seat} ({player_name}) joined room")
                        if self.dial_on_peer_joined and peer_seat != self.seat:
                            with self._get_seat_lock(peer_seat):
                                try:
                                    self._ensure_seat_connection_locked(peer_seat)
                                except OSError:
                                    pass
                    continue

                if op == "peer_left":
                    peer_seat = int(msg.get("seat", 0))
                    if peer_seat > 0:
                        self._log(f"[host:{self.room_code}] Seat {peer_seat} left room")
                        with self._get_seat_lock(peer_seat):
                            self._close_seat_connection(peer_seat, closed_by_remote=True)
                    continue

                if op == "error":
                    self._log(
                        f"[host:{self.room_code}] Relay error [{msg.get('code')}]: {msg.get('message')}"
                    )
                    continue

                if op == "relay":
                    from_seat = int(msg.get("fromSeat", 0))
                    if from_seat <= 0 or from_seat == self.seat:
                        continue
                    msg_type = str(msg.get("type", ""))
                    if msg_type == "TCP_OPEN":
                        with self._get_seat_lock(from_seat):
                            try:
                                self._ensure_seat_connection_locked(from_seat)
                            except OSError:
                                self._close_seat_connection(from_seat, closed_by_remote=True)
                                try:
                                    ws.send_json(build_tcp_control_relay_frame("TCP_EOF", to_seat=from_seat))
                                except (OSError, WebSocketError):
                                    pass
                    elif msg_type == "TCP_DATA":
                        raw = decode_relay_payload(msg)
                        with self._get_seat_lock(from_seat):
                            try:
                                conn = self._ensure_seat_connection_locked(from_seat)
                                if raw:
                                    conn.sock.sendall(raw)
                            except OSError:
                                self._close_seat_connection(from_seat, closed_by_remote=True)
                                try:
                                    ws.send_json(build_tcp_control_relay_frame("TCP_EOF", to_seat=from_seat))
                                except (OSError, WebSocketError):
                                    pass
                    elif msg_type == "TCP_EOF":
                        with self._get_seat_lock(from_seat):
                            self._close_seat_connection(from_seat, closed_by_remote=True)
        except BaseException as exc:
            if not self._welcome_event.is_set():
                self._startup_error = exc
                self._welcome_event.set()
        finally:
            if not self._welcome_event.is_set():
                self._startup_error = MpBridgeError("WebSocket closed before welcome frame")
                self._welcome_event.set()
            self._close_all_seats()

    def _close_all_seats(self) -> None:
        with self._state_lock:
            seats = list(self._seat_conns.keys())
        for seat in seats:
            self._close_seat_connection(seat, closed_by_remote=True)

    def close(self) -> None:
        with self._state_lock:
            if self._closed:
                return
            self._closed = True
            self._stop_event.set()

        self._close_all_seats()

        ws = self._ws
        if ws is not None:
            ws.close(1000, "bridge_host_closed")

        current = threading.current_thread()
        for t in (self._ws_thread, self._keepalive_thread):
            if t is not None and t is not current and t.is_alive():
                t.join(timeout=3.0)

        with self._state_lock:
            readers = list(self._all_reader_threads)
            self._all_reader_threads.clear()
        for t in readers:
            if t is not current and t.is_alive():
                t.join(timeout=3.0)

    stop = close


class _JoinerClientConnection:
    def __init__(self, conn_id: int, sock: socket.socket) -> None:
        self.conn_id = conn_id
        self.sock = sock
        self.closed_by_remote = False
        self.closed = False


class MpBridgeJoiner:
    """
    Joiner-side multi-protocol TCP-to-WebSocket bridge.

    Calls `POST /api/rooms/<CODE>/join`, connects to `ws(s)://.../ws/room/<CODE>`,
    binds a local TCP listener on `listen` (`127.0.0.1:27600` or ephemeral `:0`),
    accepts the local multiplayer mod's TCP connection, and pumps bytes bidirectionally
    with Seat 1 (`toSeat: 1`) over WebSocket `TCP_DATA` frames.
    """

    def __init__(
        self,
        room_code: str,
        *,
        server_url: str = DEFAULT_SERVER_URL,
        protocol: str | None = None,
        listen: str | tuple[str, int] = "127.0.0.1:27600",
        player_name: str = "Guest",
        game_version: str | None = "v1.1",
        chunk_size: int = DEFAULT_CHUNK_BYTES,
        connect_timeout: float = 10.0,
        keepalive_interval: float = 25.0,
        quiet: bool = True,
    ) -> None:
        self.room_code = room_code.strip().upper()
        self.server_url = normalize_http_origin(server_url)
        self.protocol = protocol.strip().lower() if protocol else None
        self.listen_host, self.listen_port = parse_host_port(listen, allow_zero_port=True)
        self.player_name = player_name
        self.game_version = game_version
        self.chunk_size = max(1024, min(int(chunk_size), 128 * 1024))
        self.connect_timeout = connect_timeout
        self.keepalive_interval = keepalive_interval
        self.quiet = quiet

        self.seat: int = 0
        self.host_seat: int = 1
        self.ws_path: str = ""
        self.ws_url: str = ""
        self.join_info: dict[str, Any] = {}
        self.welcome_info: dict[str, Any] = {}

        self._listener: socket.socket | None = None
        self._ws: SimpleWebSocketClient | None = None
        self._client_lock = threading.Lock()
        self._active_client: _JoinerClientConnection | None = None
        self._early_rx_chunks: list[bytes] = []
        self._early_rx_bytes = 0
        self._early_eof = False
        self._conn_seq = 0
        self._pump_threads: list[threading.Thread] = []

        self._welcome_event = threading.Event()
        self._stop_event = threading.Event()
        self._ws_thread: threading.Thread | None = None
        self._accept_thread: threading.Thread | None = None
        self._keepalive_thread: threading.Thread | None = None
        self._started = False
        self._closed = False
        self._startup_error: BaseException | None = None

    def __enter__(self) -> MpBridgeJoiner:
        self.start()
        return self

    def __exit__(self, exc_type: Any, exc: Any, tb: Any) -> None:
        self.close()

    @property
    def listen_address(self) -> tuple[str, int]:
        return (self.listen_host, self.listen_port)

    def _log(self, message: str) -> None:
        if not self.quiet:
            print(message, flush=True)

    def format_banner(self) -> str:
        proto_label = self.protocol or str(self.join_info.get("protocol", "unknown"))
        ver_label = self.game_version or str(self.join_info.get("gameVersion", ""))
        listen_str = format_host_port(self.listen_host, self.listen_port)
        return (
            "============================================================\n"
            f"  ModTheMew Multi-Protocol Relay Bridge (JOINER)\n"
            f"  ROOM CODE   : {self.room_code} (Seat {self.seat})\n"
            f"  Protocol    : {proto_label} (version={ver_label})\n"
            f"  Server      : {self.server_url}\n"
            f"  Local Listen: {listen_str}  <-- connect your mod here!\n"
            "============================================================"
        )

    def start(self) -> MpBridgeJoiner:
        if self._started:
            return self
        self._started = True

        join_body: dict[str, Any] = {"playerName": self.player_name}
        if self.protocol:
            join_body["protocol"] = self.protocol
        if self.game_version:
            join_body["gameVersion"] = self.game_version

        _, joined = http_request_json(
            "POST",
            f"{self.server_url}/api/rooms/{urllib.parse.quote(self.room_code)}/join",
            join_body,
            timeout=self.connect_timeout,
        )
        self.join_info = joined
        self.room_code = str(joined.get("roomCode", self.room_code))
        self.seat = int(joined["seat"])
        self.ws_path = str(joined["wsPath"])
        self.ws_url = build_ws_url(self.server_url, self.ws_path)

        addr_info = socket.getaddrinfo(
            self.listen_host,
            self.listen_port,
            type=socket.SOCK_STREAM,
            proto=socket.IPPROTO_TCP,
        )
        family, socktype, proto, _, sockaddr = addr_info[0]
        listener = socket.socket(family, socktype, proto)
        try:
            if os.name != "nt":
                listener.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
            listener.bind(sockaddr)
            listener.listen(8)
            bound_addr = listener.getsockname()
            self.listen_host = str(bound_addr[0])
            self.listen_port = int(bound_addr[1])
            self._listener = listener
        except BaseException:
            listener.close()
            raise

        ws = SimpleWebSocketClient(self.ws_url, connect_timeout=self.connect_timeout)
        try:
            ws.connect()
        except BaseException:
            ws.close()
            self._close_listener()
            raise
        self._ws = ws

        self._ws_thread = threading.Thread(
            target=self._ws_reader_loop,
            name=f"MpBridgeJoiner-WS-{self.room_code}-S{self.seat}",
            daemon=True,
        )
        self._ws_thread.start()

        self._accept_thread = threading.Thread(
            target=self._accept_loop,
            name=f"MpBridgeJoiner-Accept-{self.room_code}-S{self.seat}",
            daemon=True,
        )
        self._accept_thread.start()

        if self.keepalive_interval > 0:
            self._keepalive_thread = threading.Thread(
                target=self._keepalive_loop,
                name=f"MpBridgeJoiner-Ping-{self.room_code}-S{self.seat}",
                daemon=True,
            )
            self._keepalive_thread.start()

        if not self._welcome_event.wait(timeout=self.connect_timeout):
            self.close()
            raise MpBridgeError(f"Timed out waiting for room {self.room_code} WebSocket welcome frame")
        if self._startup_error is not None:
            err = self._startup_error
            self.close()
            raise MpBridgeError(f"Joiner WebSocket failed during startup: {err}") from err

        self._log(self.format_banner())
        return self

    def wait_forever(self) -> None:
        while not self._stop_event.wait(timeout=0.5):
            if self._ws is None or not self._ws.is_connected:
                break

    def _keepalive_loop(self) -> None:
        while not self._stop_event.wait(timeout=self.keepalive_interval):
            ws = self._ws
            if ws is None or not ws.is_connected:
                return
            try:
                ws.send_json({"op": "ping", "ts": int(time.time() * 1000)})
            except (OSError, WebSocketError):
                return

    def _accept_loop(self) -> None:
        listener = self._listener
        if listener is None:
            return
        while not self._stop_event.is_set():
            try:
                client_sock, peer_addr = listener.accept()
            except OSError:
                break

            if self._stop_event.is_set():
                try:
                    client_sock.close()
                except OSError:
                    pass
                break

            try:
                client_sock.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
            except OSError:
                pass
            client_sock.settimeout(None)

            prev_client: _JoinerClientConnection | None = None
            early_chunks: list[bytes] = []
            early_eof = False

            with self._client_lock:
                prev_client = self._active_client
                self._conn_seq += 1
                conn = _JoinerClientConnection(self._conn_seq, client_sock)
                self._active_client = conn
                if self._early_rx_chunks:
                    early_chunks = list(self._early_rx_chunks)
                    self._early_rx_chunks.clear()
                    self._early_rx_bytes = 0
                if self._early_eof:
                    early_eof = True
                    self._early_eof = False

            if prev_client is not None:
                prev_client.closed_by_remote = True
                prev_client.closed = True
                try:
                    prev_client.sock.shutdown(socket.SHUT_RDWR)
                except OSError:
                    pass
                try:
                    prev_client.sock.close()
                except OSError:
                    pass

            self._log(f"[join:{self.room_code}:S{self.seat}] Accepted local TCP mod from {peer_addr}")

            ws = self._ws
            if ws is not None and ws.is_connected:
                try:
                    ws.send_json(build_tcp_control_relay_frame("TCP_OPEN", to_seat=self.host_seat))
                except (OSError, WebSocketError):
                    pass

            if early_chunks:
                try:
                    for chunk in early_chunks:
                        client_sock.sendall(chunk)
                except OSError:
                    pass

            if early_eof:
                self._close_active_client(closed_by_remote=True)
                continue

            pump = threading.Thread(
                target=self._pump_local_tcp_to_ws,
                args=(conn,),
                name=f"MpBridgeJoiner-Pump-{self.room_code}-S{self.seat}-{conn.conn_id}",
                daemon=True,
            )
            with self._client_lock:
                self._pump_threads.append(pump)
            pump.start()

    def _pump_local_tcp_to_ws(self, conn: _JoinerClientConnection) -> None:
        try:
            while not self._stop_event.is_set() and not conn.closed:
                try:
                    chunk = conn.sock.recv(self.chunk_size)
                except OSError:
                    break
                if not chunk:
                    break
                ws = self._ws
                if ws is None or not ws.is_connected:
                    break
                try:
                    ws.send_json(build_tcp_data_relay_frame(chunk, to_seat=self.host_seat))
                except (OSError, WebSocketError):
                    break
        finally:
            was_active = False
            with self._client_lock:
                conn.closed = True
                if self._active_client is conn:
                    self._active_client = None
                    was_active = True
            try:
                conn.sock.close()
            except OSError:
                pass

            if was_active and not conn.closed_by_remote and not self._stop_event.is_set():
                ws = self._ws
                if ws is not None and ws.is_connected:
                    try:
                        ws.send_json(build_tcp_control_relay_frame("TCP_EOF", to_seat=self.host_seat))
                    except (OSError, WebSocketError):
                        pass

    def _close_active_client(self, *, closed_by_remote: bool) -> None:
        conn: _JoinerClientConnection | None = None
        with self._client_lock:
            conn = self._active_client
            self._active_client = None
            if conn is not None:
                conn.closed_by_remote = conn.closed_by_remote or closed_by_remote
                conn.closed = True
        if conn is not None:
            try:
                conn.sock.shutdown(socket.SHUT_RDWR)
            except OSError:
                pass
            try:
                conn.sock.close()
            except OSError:
                pass

    def _ws_reader_loop(self) -> None:
        ws = self._ws
        if ws is None:
            return
        try:
            while not self._stop_event.is_set():
                msg = ws.recv_json()
                if msg is None:
                    break
                op = msg.get("op")
                if op == "welcome":
                    self.welcome_info = msg
                    self.seat = int(msg.get("seat", self.seat))
                    self._welcome_event.set()
                    continue

                if op == "peer_left":
                    left_seat = int(msg.get("seat", 0))
                    if left_seat == self.host_seat:
                        self._log(f"[join:{self.room_code}:S{self.seat}] Host left room; closing local TCP")
                        self._close_active_client(closed_by_remote=True)
                    continue

                if op == "error":
                    self._log(
                        f"[join:{self.room_code}:S{self.seat}] Relay error "
                        f"[{msg.get('code')}]: {msg.get('message')}"
                    )
                    continue

                if op == "relay":
                    from_seat = int(msg.get("fromSeat", 0))
                    if from_seat != self.host_seat:
                        continue
                    msg_type = str(msg.get("type", ""))
                    if msg_type == "TCP_DATA":
                        raw = decode_relay_payload(msg)
                        if not raw:
                            continue
                        send_failed = False
                        with self._client_lock:
                            active = self._active_client
                            if active is not None and not active.closed:
                                try:
                                    active.sock.sendall(raw)
                                except OSError:
                                    send_failed = True
                            else:
                                if self._early_rx_bytes + len(raw) <= MAX_EARLY_BUFFER_BYTES:
                                    self._early_rx_chunks.append(raw)
                                    self._early_rx_bytes += len(raw)
                        if send_failed:
                            self._close_active_client(closed_by_remote=False)
                    elif msg_type == "TCP_EOF":
                        with self._client_lock:
                            has_active = self._active_client is not None
                            if not has_active:
                                self._early_eof = True
                        if has_active:
                            self._close_active_client(closed_by_remote=True)
        except BaseException as exc:
            if not self._welcome_event.is_set():
                self._startup_error = exc
                self._welcome_event.set()
        finally:
            if not self._welcome_event.is_set():
                self._startup_error = MpBridgeError("WebSocket closed before welcome frame")
                self._welcome_event.set()
            self._close_active_client(closed_by_remote=True)

    def _close_listener(self) -> None:
        listener = self._listener
        self._listener = None
        if listener is not None:
            try:
                listener.close()
            except OSError:
                pass

    def close(self) -> None:
        with self._client_lock:
            if self._closed:
                return
            self._closed = True
            self._stop_event.set()

        self._close_listener()
        self._close_active_client(closed_by_remote=True)

        ws = self._ws
        if ws is not None:
            ws.close(1000, "bridge_joiner_closed")

        current = threading.current_thread()
        for t in (self._accept_thread, self._ws_thread, self._keepalive_thread):
            if t is not None and t is not current and t.is_alive():
                t.join(timeout=3.0)

        with self._client_lock:
            pumps = list(self._pump_threads)
            self._pump_threads.clear()
        for t in pumps:
            if t is not current and t.is_alive():
                t.join(timeout=3.0)

    stop = close


# ── CLI Entrypoint ────────────────────────────────────────────────────────────


def build_arg_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(
        prog="mp_bridge.py",
        description=(
            "Open multi-protocol local TCP-to-WSS bridge for Mewgenics multiplayer mods "
            "(mgmp, comeow, pvp, generic_relay) over server/matchmaker/."
        ),
    )
    sub = parser.add_subparsers(dest="subcommand", required=True)

    p_host = sub.add_parser("host", help="Create a relay room and forward remote seats to a local TCP server")
    p_host.add_argument("--server", default=DEFAULT_SERVER_URL, help="Matchmaker HTTP(S)/WS(S) server URL")
    p_host.add_argument("--protocol", default="generic_relay", help="Protocol namespace (mgmp, comeow, generic_relay, ...)")
    p_host.add_argument("--target", required=True, help="Local mod host TCP server address (host:port)")
    p_host.add_argument("--name", default="Host", help="Host display name (max 32 chars)")
    p_host.add_argument("--mode", default="coop_4p", help="Game mode identifier (default: coop_4p)")
    p_host.add_argument("--arena", default="open_pit", help="Arena identifier (default: open_pit)")
    p_host.add_argument("--max-players", type=int, default=4, help="Maximum room players (2..4, default: 4)")
    p_host.add_argument("--public", action="store_true", help="List room in public GET /api/lobbies directory")
    p_host.add_argument("--game-version", default="v1.1", help="Game version tag (default: v1.1)")

    p_join = sub.add_parser("join", help="Join a 4-char relay room code and expose a local TCP listener")
    p_join.add_argument("code", help="4-character room code printed by the host")
    p_join.add_argument("--server", default=DEFAULT_SERVER_URL, help="Matchmaker HTTP(S)/WS(S) server URL")
    p_join.add_argument("--protocol", default=None, help="Expected protocol namespace (mgmp, comeow, generic_relay, ...)")
    p_join.add_argument("--listen", default="127.0.0.1:27600", help="Local TCP bind address (default: 127.0.0.1:27600)")
    p_join.add_argument("--name", default="Guest", help="Guest player display name (max 32 chars)")
    p_join.add_argument("--game-version", default="v1.1", help="Game version tag (default: v1.1)")

    p_lobbies = sub.add_parser("lobbies", help="List open public rooms on a matchmaker server")
    p_lobbies.add_argument("--server", default=DEFAULT_SERVER_URL, help="Matchmaker HTTP(S)/WS(S) server URL")
    p_lobbies.add_argument("--protocol", default=None, help="Filter by protocol (e.g. mgmp, comeow)")
    p_lobbies.add_argument("--mode", default=None, help="Filter by mode (e.g. coop_4p, vs_1v1)")
    p_lobbies.add_argument("--game-version", default=None, help="Filter by game version (e.g. v1.1, v1.2)")
    p_lobbies.add_argument("--json", action="store_true", dest="as_json", help="Print raw JSON output")

    return parser


def main(argv: list[str] | None = None) -> int:
    parser = build_arg_parser()
    args = parser.parse_args(argv)

    try:
        if args.subcommand == "lobbies":
            lobbies = list_public_lobbies(
                args.server,
                protocol=args.protocol,
                mode=args.mode,
                game_version=args.game_version,
            )
            if args.as_json:
                print(json.dumps({"lobbies": lobbies}, indent=2), flush=True)
            else:
                print(format_lobbies_table(lobbies), flush=True)
            return 0

        if args.subcommand == "host":
            bridge = MpBridgeHost(
                args.target,
                server_url=args.server,
                protocol=args.protocol,
                player_name=args.name,
                mode=args.mode,
                arena=args.arena,
                max_players=args.max_players,
                is_public=bool(args.public),
                game_version=args.game_version,
                quiet=False,
            )
        elif args.subcommand == "join":
            bridge = MpBridgeJoiner(
                args.code,
                server_url=args.server,
                protocol=args.protocol,
                listen=args.listen,
                player_name=args.name,
                game_version=args.game_version,
                quiet=False,
            )
        else:
            parser.error(f"Unknown subcommand: {args.subcommand}")
            return 2

        def _handle_sig(_signum: int, _frame: Any) -> None:
            bridge.close()

        signal.signal(signal.SIGINT, _handle_sig)
        if hasattr(signal, "SIGTERM"):
            signal.signal(signal.SIGTERM, _handle_sig)

        with bridge:
            bridge.wait_forever()
        return 0
    except KeyboardInterrupt:
        return 0
    except MpBridgeError as exc:
        print(f"Error: {exc}", file=sys.stderr, flush=True)
        return 1


if __name__ == "__main__":
    sys.exit(main())
