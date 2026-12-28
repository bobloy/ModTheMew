#!/usr/bin/env node
/**
 * Zero-dependency local Node.js HTTP + RFC 6455 WebSocket Matchmaker & Relay Server
 * for ModTheMew and open Mewgenics multiplayer mods.
 *
 * Implements the exact same HTTP & WebSocket protocol contract as the Cloudflare
 * Workers + Durable Objects production server (`src/index.ts`, `src/queue_do.ts`,
 * `src/room_do.ts`, `src/protocol.ts`) so `tools/run_live_tests.py`, CI suites, and
 * offline LAN players can spin up a local matchmaker on `127.0.0.1:19480` in <100 ms
 * with zero internet or cloud dependencies.
 */

import { createHash, randomBytes, randomUUID, timingSafeEqual } from "node:crypto";
import { realpathSync } from "node:fs";
import http from "node:http";
import path from "node:path";
import { fileURLToPath } from "node:url";

export const PROTOCOL_VERSION = 1;
export const SERVICE_NAME = "modthemew-matchmaker";
export const DEFAULT_PROTOCOL = "modthemew";
export const DEFAULT_CONTENT_HASH = "vanilla";
export const MAX_CUSTOM_CLASSES = 32;
const CONTENT_HASH_RE = /^(?:vanilla|modded:[0-9a-f]{8,64})$/;
const CUSTOM_CLASS_NAME_RE = /^[A-Za-z0-9][A-Za-z0-9 _-]{0,31}$/;
const VANILLA_CLASS_NAMES = new Set([
  "fighter",
  "hunter",
  "mage",
  "medic",
  "tank",
  "thief",
  "colorless",
  "collarless",
  "monk",
  "butcher",
  "druid",
  "tinkerer",
  "necromancer",
  "psychic",
  "jester",
  "none",
]);

function validateContentHash(input) {
  if (input === undefined || input === null || input === "") {
    return { ok: true, value: DEFAULT_CONTENT_HASH };
  }
  if (typeof input !== "string") {
    return { ok: false, code: "INVALID_CONTENT_HASH", message: "contentHash must be a string" };
  }
  const n = input.trim().toLowerCase();
  if (!n) return { ok: true, value: DEFAULT_CONTENT_HASH };
  if (!CONTENT_HASH_RE.test(n)) {
    return { ok: false, code: "INVALID_CONTENT_HASH", message: "contentHash must be 'vanilla' or 'modded:<hex>'" };
  }
  return { ok: true, value: n };
}

function validateCustomClasses(input) {
  if (input === undefined || input === null) return { ok: true, value: [] };
  if (typeof input === "object" && !Array.isArray(input) && Object.keys(input).length === 0) {
    return { ok: true, value: [] };
  }
  if (!Array.isArray(input) || input.length > MAX_CUSTOM_CLASSES) {
    return { ok: false, code: "INVALID_CUSTOM_CLASSES", message: `customClasses must be array of <= ${MAX_CUSTOM_CLASSES} strings` };
  }
  const seen = new Map();
  for (const item of input) {
    if (typeof item !== "string") {
      return { ok: false, code: "INVALID_CUSTOM_CLASSES", message: "Each customClasses entry must be a string" };
    }
    const t = item.trim();
    if (!t) continue;
    if (!CUSTOM_CLASS_NAME_RE.test(t)) {
      return { ok: false, code: "INVALID_CUSTOM_CLASSES", message: `Invalid custom class '${t}'` };
    }
    const low = t.toLowerCase();
    if (!VANILLA_CLASS_NAMES.has(low) && !seen.has(low)) seen.set(low, t);
  }
  return { ok: true, value: [...seen.values()].sort((a, b) => a.toLowerCase().localeCompare(b.toLowerCase())) };
}

function computeContentHashFromClasses(customClasses) {
  const norm = [
    ...new Set(
      customClasses
        .map((c) => c.trim().toLowerCase())
        .filter((c) => c.length > 0 && !VANILLA_CLASS_NAMES.has(c)),
    ),
  ].sort();
  if (norm.length === 0) return DEFAULT_CONTENT_HASH;
  return `modded:${sha256Hex(norm.join(",")).slice(0, 12)}`;
}

function extractCustomClassesFromCats(cats) {
  const seen = new Map();
  for (const c of cats) {
    const col = (c.collar ?? "").trim();
    if (!col) continue;
    const low = col.toLowerCase();
    if (!VANILLA_CLASS_NAMES.has(low) && !seen.has(low)) seen.set(low, col);
  }
  return [...seen.values()].sort((a, b) => a.toLowerCase().localeCompare(b.toLowerCase()));
}
export const KNOWN_PROTOCOLS = ["modthemew", "comeow", "mgmp", "pvp", "generic_relay"];
export const MODTHEMEW_MODES = [
  "vs_1v1",
  "vs_2v2",
  "tournament_4v4",
  "coop_2p",
  "coop_4p",
  "raid_coop",
  "raid_boss",
  "gauntlet",
];
export const ROOM_CODE_ALPHABET = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

export const MAX_WS_PAYLOAD_BYTES = 256 * 1024;
export const MAX_WS_WIRE_BYTES = 360 * 1024;
export const MAX_HTTP_BODY_BYTES = 16 * 1024;
export const MAX_GAUNTLET_UPLOAD_BODY_BYTES = 96 * 1024;
export const MAX_GAUNTLET_SQUAD_BLOB_BYTES = 64 * 1024;
export const MAX_MSG_TYPE_BYTES = 128;
export const DEFAULT_MAX_SPECTATORS = 16;
export const MAX_SPECTATORS_CAP = 32;

const RATE_LIMIT_WINDOW_MS = 1_000;
const RATE_LIMIT_MAX_FRAMES_PER_WINDOW = 120;
const RATE_LIMIT_MAX_BYTES_PER_WINDOW = 2 * 1024 * 1024;
const RATE_LIMIT_MAX_STRIKES = 5;

export const HTTP_RATE_LIMIT_WINDOW_MS = 60_000;
export const HTTP_RATE_LIMITS = {
  rooms_create: { maxRequests: 10, windowMs: HTTP_RATE_LIMIT_WINDOW_MS },
  matchmake: { maxRequests: 20, windowMs: HTTP_RATE_LIMIT_WINDOW_MS },
  rooms_leave: { maxRequests: 15, windowMs: HTTP_RATE_LIMIT_WINDOW_MS },
  raids_write: { maxRequests: 20, windowMs: HTTP_RATE_LIMIT_WINDOW_MS },
  tournaments_write: { maxRequests: 15, windowMs: HTTP_RATE_LIMIT_WINDOW_MS },
  gauntlet_write: { maxRequests: 15, windowMs: HTTP_RATE_LIMIT_WINDOW_MS },
};

const QUEUE_TICKET_TTL_MS = 90_000;
const UNCONNECTED_ROOM_TTL_MS = 180_000;
const ACTIVE_ROOM_IDLE_TTL_MS = 30 * 60_000;
const SEAT_RESERVATION_TTL_MS = 120_000;
const DEFAULT_RAID_TTL_MS = 6 * 60 * 60_000;
const MAX_RAID_TTL_MS = 24 * 60 * 60_000;
const DEFAULT_TOURNAMENT_TTL_MS = 6 * 60 * 60_000;
const DEFAULT_GAUNTLET_DEFENDER_TTL_MS = 30 * 24 * 60 * 60_000;
const DEFAULT_GAUNTLET_RUN_TTL_MS = 6 * 60 * 60_000;
const MAX_RAID_HP = 10_000_000;
const MAX_RAID_DAMAGE_PER_REPORT = 50_000;

export const RAID_BOSS_PRESETS = {
  mega_behemoth: {
    bossName: "The Mega Behemoth",
    maxHp: 600,
    arena: "open_pit",
    enrageTurn: 18,
    phases: [
      { hpPct: 100, name: "Awakening", modifier: "none" },
      { hpPct: 66, name: "Armored Shell", modifier: "boss_fortify" },
      { hpPct: 33, name: "Frenzied Enrage", modifier: "purrgatory_overtime" },
    ],
  },
  void_matriarch: {
    bossName: "Void Matriarch",
    maxHp: 1200,
    arena: "twin_bridges",
    enrageTurn: 20,
    phases: [
      { hpPct: 100, name: "Astral Veil", modifier: "none" },
      { hpPct: 60, name: "Gravity Collapse", modifier: "arena_hazard" },
      { hpPct: 25, name: "Singularity", modifier: "purrgatory_overtime" },
    ],
  },
  purrgatory_titan: {
    bossName: "Purrgatory Titan",
    maxHp: 2500,
    arena: "four_pillars",
    enrageTurn: 24,
    phases: [
      { hpPct: 100, name: "Colossus Stirring", modifier: "none" },
      { hpPct: 75, name: "Iron Fur", modifier: "boss_fortify" },
      { hpPct: 50, name: "Blood Moon", modifier: "arena_hazard" },
      { hpPct: 25, name: "Cataclysm", modifier: "purrgatory_overtime" },
    ],
  },
};

const WS_GUID = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";

const PROTOCOL_RE = /^[a-z0-9][a-z0-9_.-]{0,31}$/;
const EXTENSIBLE_MODE_RE = /^[a-z0-9][a-z0-9_-]{1,31}$/;
const ARENA_RE = /^[a-z0-9][a-z0-9_-]{0,31}$/;
const GAME_VERSION_RE = /^[A-Za-z0-9][A-Za-z0-9._+-]{0,31}$/;
const ROOM_CODE_RE = /^[ABCDEFGHJKLMNPQRSTUVWXYZ23456789]{4}$/;
const MSG_TYPE_RE = /^[!-~]{1,128}$/;
const BASE64_RE = /^[A-Za-z0-9+/_-]*={0,2}$/;
const HEX_RE = /^(?:[0-9a-fA-F]{2})*$/;
const MODTHEMEW_MODE_SET = new Set(MODTHEMEW_MODES);

const CORS_HEADERS = {
  "Access-Control-Allow-Origin": "*",
  "Access-Control-Allow-Methods": "GET, POST, DELETE, OPTIONS",
  "Access-Control-Allow-Headers": "Content-Type, Authorization, X-Matchmaker-Protocol",
  "Access-Control-Expose-Headers":
    "Retry-After, X-RateLimit-Limit, X-RateLimit-Remaining, X-RateLimit-Reset",
  "Access-Control-Max-Age": "86400",
};

const utf8Decoder = new TextDecoder("utf-8", { fatal: true });

function sha256Hex(value) {
  return createHash("sha256").update(value, "utf8").digest("hex");
}

function verifyTokenHash(provided, expectedHex) {
  const providedHex = sha256Hex(provided);
  const left = createHash("sha256").update(providedHex, "utf8").digest();
  const right = createHash("sha256").update(expectedHex, "utf8").digest();
  return timingSafeEqual(left, right);
}

function generateRoomCode() {
  const bytes = randomBytes(4);
  let code = "";
  for (let i = 0; i < 4; i++) {
    code += ROOM_CODE_ALPHABET[bytes[i] & 0x1f];
  }
  return code;
}

function generateSecureToken(byteLen = 24) {
  return randomBytes(byteLen).toString("hex");
}

function buildWsPath(roomCode, playerName, seat, token) {
  const params = new URLSearchParams();
  params.set("player", playerName);
  if (seat !== undefined) params.set("seat", String(seat));
  if (token) params.set("token", token);
  return `/ws/room/${roomCode}?${params.toString()}`;
}

function buildSpectateWsPath(roomCode, playerName) {
  const params = new URLSearchParams();
  params.set("player", playerName);
  params.set("role", "spectator");
  return `/ws/room/${roomCode}?${params.toString()}`;
}

function validateMaxSpectators(input) {
  if (input === undefined || input === null) return { ok: true, value: DEFAULT_MAX_SPECTATORS };
  if (typeof input !== "number" || !Number.isInteger(input) || input < 0 || input > MAX_SPECTATORS_CAP) {
    return { ok: false, code: "INVALID_MAX_SPECTATORS", message: `maxSpectators must be 0..${MAX_SPECTATORS_CAP}` };
  }
  return { ok: true, value: input };
}

function validateLabelString(input, field, fallback, maxLen = 48) {
  if (input === undefined || input === null || input === "") return { ok: true, value: fallback };
  if (typeof input !== "string") {
    return { ok: false, code: `INVALID_${field.toUpperCase()}`, message: `${field} must be a string` };
  }
  const trimmed = input.trim();
  if (!trimmed) return { ok: true, value: fallback };
  if (trimmed.length > maxLen) {
    return { ok: false, code: `INVALID_${field.toUpperCase()}`, message: `${field} exceeds ${maxLen} chars` };
  }
  for (let i = 0; i < trimmed.length; i++) {
    const c = trimmed.charCodeAt(i);
    if (c < 0x20 || c === 0x7f) {
      return { ok: false, code: `INVALID_${field.toUpperCase()}`, message: "Disallowed control characters" };
    }
  }
  return { ok: true, value: trimmed };
}

function validateTournamentMaxEntrants(input) {
  if (input === undefined || input === null) return { ok: true, value: 4 };
  if (input !== 2 && input !== 4 && input !== 8 && input !== 16) {
    return { ok: false, code: "INVALID_MAX_ENTRANTS", message: "maxEntrants must be 2, 4, 8, or 16" };
  }
  return { ok: true, value: input };
}

function resolveRaidPhase(currentHp, maxHp, phases) {
  const safe = Array.isArray(phases) && phases.length > 0
    ? phases
    : [{ hpPct: 100, name: "Awakening", modifier: "none" }];
  const hpPct = maxHp > 0 ? (Math.max(0, currentHp) * 100) / maxHp : 0;
  let idx = 0;
  for (let i = 0; i < safe.length; i++) {
    if (hpPct <= safe[i].hpPct) idx = i;
  }
  return { index: idx, phase: safe[idx] };
}

function validateProtocol(input) {
  if (input === undefined || input === null || input === "") {
    return { ok: true, value: DEFAULT_PROTOCOL };
  }
  if (typeof input !== "string") {
    return { ok: false, code: "INVALID_PROTOCOL", message: "protocol must be a string" };
  }
  const normalized = input.trim().toLowerCase();
  if (!normalized) return { ok: true, value: DEFAULT_PROTOCOL };
  if (!PROTOCOL_RE.test(normalized)) {
    return { ok: false, code: "INVALID_PROTOCOL", message: "Invalid protocol identifier" };
  }
  return { ok: true, value: normalized };
}

function validateMode(input, protocol = DEFAULT_PROTOCOL) {
  if (input === undefined || input === null || input === "") {
    return { ok: true, value: "vs_1v1" };
  }
  if (typeof input !== "string") {
    return { ok: false, code: "INVALID_MODE", message: "mode must be a string" };
  }
  const normalized = input.trim().toLowerCase();
  if (!normalized) return { ok: true, value: "vs_1v1" };
  if (protocol === DEFAULT_PROTOCOL) {
    if (!MODTHEMEW_MODE_SET.has(normalized)) {
      return {
        ok: false,
        code: "INVALID_MODE",
        message: `mode must be one of: ${MODTHEMEW_MODES.join(", ")}`,
      };
    }
    return { ok: true, value: normalized };
  }
  if (!MODTHEMEW_MODE_SET.has(normalized) && !EXTENSIBLE_MODE_RE.test(normalized)) {
    return { ok: false, code: "INVALID_MODE", message: "Invalid mode identifier" };
  }
  return { ok: true, value: normalized };
}

function defaultMaxPlayersForMode(mode) {
  if (mode === "coop_4p" || mode.endsWith("_4p") || (mode.endsWith("_4v4") && mode !== "tournament_4v4")) {
    return 4;
  }
  return 2;
}

function validateMaxPlayers(input, mode) {
  if (input === undefined || input === null) {
    return { ok: true, value: defaultMaxPlayersForMode(mode) };
  }
  if (typeof input !== "number" || !Number.isInteger(input) || input < 2 || input > 4) {
    return { ok: false, code: "INVALID_MAX_PLAYERS", message: "maxPlayers must be an integer 2..4" };
  }
  return { ok: true, value: input };
}

function validateArena(input) {
  if (input === undefined || input === null || input === "") {
    return { ok: true, value: "open_pit" };
  }
  if (typeof input !== "string") {
    return { ok: false, code: "INVALID_ARENA", message: "arena must be a string" };
  }
  const normalized = input.trim().toLowerCase();
  if (!normalized) return { ok: true, value: "open_pit" };
  if (!ARENA_RE.test(normalized)) {
    return { ok: false, code: "INVALID_ARENA", message: "Invalid arena preset identifier" };
  }
  return { ok: true, value: normalized };
}

function normalizeGameVersion(input) {
  if (input === undefined || input === null || input === "") {
    return { ok: true, value: "v1.1" };
  }
  if (typeof input !== "string") {
    return { ok: false, code: "INVALID_GAME_VERSION", message: "gameVersion must be a string" };
  }
  const trimmed = input.trim();
  if (!trimmed) return { ok: true, value: "v1.1" };
  if (!GAME_VERSION_RE.test(trimmed)) {
    return { ok: false, code: "INVALID_GAME_VERSION", message: "Invalid gameVersion string" };
  }
  const lower = trimmed.toLowerCase();
  return { ok: true, value: /^[0-9]/.test(lower) ? `v${lower}` : lower };
}

function validatePlayerName(input, fallback = "Player") {
  if (input === undefined || input === null || input === "") {
    return { ok: true, value: fallback };
  }
  if (typeof input !== "string") {
    return { ok: false, code: "INVALID_PLAYER_NAME", message: "playerName must be a string" };
  }
  const trimmed = input.trim();
  if (!trimmed) return { ok: true, value: fallback };
  if (trimmed.length > 32) {
    return { ok: false, code: "INVALID_PLAYER_NAME", message: "playerName exceeds 32 chars" };
  }
  for (let i = 0; i < trimmed.length; i++) {
    const c = trimmed.charCodeAt(i);
    if (c < 0x20 || c === 0x7f) {
      return { ok: false, code: "INVALID_PLAYER_NAME", message: "Disallowed control characters" };
    }
  }
  return { ok: true, value: trimmed };
}

function validateRoomCode(input) {
  if (typeof input !== "string") {
    return { ok: false, code: "INVALID_ROOM_CODE", message: "Invalid 4-char room code" };
  }
  const normalized = input.trim().toUpperCase();
  if (!ROOM_CODE_RE.test(normalized)) {
    return {
      ok: false,
      code: "INVALID_ROOM_CODE",
      message: "roomCode must be 4 unambiguous chars excluding 0/O/1/I",
    };
  }
  return { ok: true, value: normalized };
}

function validateSeat(input, maxPlayers, allowZero = false) {
  const minSeat = allowZero ? 0 : 1;
  const parsed = typeof input === "string" && input.trim() !== "" ? Number(input) : input;
  if (typeof parsed !== "number" || !Number.isInteger(parsed) || parsed < minSeat || parsed > maxPlayers) {
    return { ok: false, code: "INVALID_SEAT", message: `seat must be ${minSeat}..${maxPlayers}` };
  }
  return { ok: true, value: parsed };
}

function measureRelayPayloadBytes(payload, isBinary, encoding) {
  if (!isBinary) {
    const bytes = Buffer.byteLength(payload, "utf8");
    if (bytes > MAX_WS_PAYLOAD_BYTES) {
      return { ok: false, code: "PAYLOAD_TOO_LARGE", message: `Payload exceeds ${MAX_WS_PAYLOAD_BYTES} B` };
    }
    return { ok: true, value: bytes };
  }
  if (encoding === "hex") {
    if (!HEX_RE.test(payload)) {
      return { ok: false, code: "INVALID_BINARY_ENCODING", message: "Invalid hex payload" };
    }
    const bytes = payload.length / 2;
    if (bytes > MAX_WS_PAYLOAD_BYTES) {
      return { ok: false, code: "PAYLOAD_TOO_LARGE", message: `Payload exceeds ${MAX_WS_PAYLOAD_BYTES} B` };
    }
    return { ok: true, value: bytes };
  }
  if (encoding === "base64" || (payload.length > 0 && payload.length % 4 === 0 && BASE64_RE.test(payload))) {
    if (payload.length % 4 !== 0 || !BASE64_RE.test(payload)) {
      return { ok: false, code: "INVALID_BINARY_ENCODING", message: "Invalid base64 payload" };
    }
    const pad = payload.endsWith("==") ? 2 : payload.endsWith("=") ? 1 : 0;
    const bytes = (payload.length * 3) / 4 - pad;
    if (bytes > MAX_WS_PAYLOAD_BYTES) {
      return { ok: false, code: "PAYLOAD_TOO_LARGE", message: `Payload exceeds ${MAX_WS_PAYLOAD_BYTES} B` };
    }
    return { ok: true, value: bytes };
  }
  if (payload.length > 0 && HEX_RE.test(payload)) {
    const bytes = payload.length / 2;
    if (bytes > MAX_WS_PAYLOAD_BYTES) {
      return { ok: false, code: "PAYLOAD_TOO_LARGE", message: `Payload exceeds ${MAX_WS_PAYLOAD_BYTES} B` };
    }
    return { ok: true, value: bytes };
  }
  const bytes = Buffer.byteLength(payload, "utf8");
  if (bytes > MAX_WS_PAYLOAD_BYTES) {
    return { ok: false, code: "PAYLOAD_TOO_LARGE", message: `Payload exceeds ${MAX_WS_PAYLOAD_BYTES} B` };
  }
  return { ok: true, value: bytes };
}

function parseClientFrame(messageBuffer, isBinaryOpcode, maxPlayers) {
  if (!isBinaryOpcode) {
    if (messageBuffer.byteLength > MAX_WS_WIRE_BYTES) {
      return { ok: false, code: "FRAME_TOO_LARGE", message: "WebSocket text frame exceeds wire limit" };
    }
    let text;
    try {
      text = utf8Decoder.decode(messageBuffer);
    } catch {
      return { ok: false, code: "INVALID_UTF8", message: "Invalid UTF-8 in WebSocket text frame" };
    }
    return parseJsonFrameText(text, maxPlayers);
  }

  if (messageBuffer.byteLength > MAX_WS_PAYLOAD_BYTES) {
    return { ok: false, code: "FRAME_TOO_LARGE", message: "Binary WebSocket frame exceeds 256 KB limit" };
  }
  if (messageBuffer.byteLength === 0) {
    return { ok: false, code: "EMPTY_FRAME", message: "Empty binary WebSocket frame" };
  }
  if (messageBuffer[0] === 0x7b) {
    try {
      const text = utf8Decoder.decode(messageBuffer);
      return parseJsonFrameText(text, maxPlayers);
    } catch {
      // Fall through to binary wire frame
    }
  }
  if (messageBuffer.byteLength >= 7) {
    const totalLen = messageBuffer.readUInt32LE(0);
    const typeLen = messageBuffer.readUInt16LE(4);
    if (
      totalLen === messageBuffer.byteLength - 4 &&
      typeLen >= 1 &&
      typeLen <= MAX_MSG_TYPE_BYTES &&
      6 + typeLen <= messageBuffer.byteLength
    ) {
      try {
        const msgType = utf8Decoder.decode(messageBuffer.subarray(6, 6 + typeLen));
        if (MSG_TYPE_RE.test(msgType)) {
          const rawPayload = messageBuffer.subarray(6 + typeLen);
          return {
            ok: true,
            value: {
              op: "relay",
              type: msgType,
              payload: rawPayload.toString("base64"),
              isBinary: true,
              encoding: "base64",
              toSeat: 0,
            },
          };
        }
      } catch {
        // Fall through
      }
    }
  }
  return {
    ok: true,
    value: {
      op: "relay",
      type: "MTM_BINARY",
      payload: messageBuffer.toString("base64"),
      isBinary: true,
      encoding: "base64",
      toSeat: 0,
    },
  };
}

function parseJsonFrameText(text, maxPlayers) {
  let obj;
  try {
    obj = JSON.parse(text);
  } catch {
    return { ok: false, code: "INVALID_JSON", message: "WebSocket text frame must be valid JSON" };
  }
  if (typeof obj !== "object" || obj === null || Array.isArray(obj)) {
    return { ok: false, code: "INVALID_FRAME", message: "WebSocket frame must be a JSON object" };
  }
  if (obj.op === "ping") {
    const ts = typeof obj.ts === "number" && Number.isFinite(obj.ts) ? obj.ts : undefined;
    return { ok: true, value: { op: "ping", ts } };
  }
  if (obj.op !== "relay") {
    return { ok: false, code: "UNSUPPORTED_OP", message: "Supported ops are 'ping' and 'relay'" };
  }
  if (typeof obj.type !== "string" || !MSG_TYPE_RE.test(obj.type) || Buffer.byteLength(obj.type, "utf8") > MAX_MSG_TYPE_BYTES) {
    return { ok: false, code: "INVALID_MESSAGE_TYPE", message: "Invalid relay message type" };
  }
  if (typeof obj.payload !== "string") {
    return { ok: false, code: "INVALID_PAYLOAD", message: "relay payload must be a string" };
  }
  if (obj.isBinary !== undefined && typeof obj.isBinary !== "boolean") {
    return { ok: false, code: "INVALID_IS_BINARY", message: "isBinary must be boolean" };
  }
  const isBinary = obj.isBinary === true;
  let encoding;
  if (obj.encoding !== undefined) {
    if (obj.encoding !== "utf8" && obj.encoding !== "base64" && obj.encoding !== "hex") {
      return { ok: false, code: "INVALID_ENCODING", message: "encoding must be utf8, base64, or hex" };
    }
    encoding = obj.encoding;
  }
  const toSeatRes = validateSeat(obj.toSeat ?? 0, maxPlayers, true);
  if (!toSeatRes.ok) {
    return { ok: false, code: "INVALID_TARGET_SEAT", message: `toSeat must be 0..${maxPlayers}` };
  }
  const sizeRes = measureRelayPayloadBytes(obj.payload, isBinary, encoding);
  if (!sizeRes.ok) return sizeRes;

  return {
    ok: true,
    value: {
      op: "relay",
      type: obj.type,
      payload: obj.payload,
      isBinary,
      encoding,
      toSeat: toSeatRes.value,
    },
  };
}

// ── RFC 6455 WebSocket Frame Encoder / Stateful Stream Decoder ───────────────

function encodeWsFrame(opcode, payloadBuf) {
  const len = payloadBuf.byteLength;
  let header;
  if (len < 126) {
    header = Buffer.allocUnsafe(2);
    header[0] = 0x80 | (opcode & 0x0f);
    header[1] = len;
  } else if (len <= 0xffff) {
    header = Buffer.allocUnsafe(4);
    header[0] = 0x80 | (opcode & 0x0f);
    header[1] = 126;
    header.writeUInt16BE(len, 2);
  } else {
    header = Buffer.allocUnsafe(10);
    header[0] = 0x80 | (opcode & 0x0f);
    header[1] = 127;
    header.writeBigUInt64BE(BigInt(len), 2);
  }
  return len > 0 ? Buffer.concat([header, payloadBuf]) : header;
}

function encodeWsText(text) {
  return encodeWsFrame(0x01, Buffer.from(text, "utf8"));
}

function encodeWsClose(code = 1000, reason = "") {
  const reasonBytes = Buffer.from(reason, "utf8").subarray(0, 120);
  const buf = Buffer.allocUnsafe(2 + reasonBytes.byteLength);
  buf.writeUInt16BE(code, 0);
  reasonBytes.copy(buf, 2);
  return encodeWsFrame(0x08, buf);
}

class Rfc6455StreamReader {
  constructor(onMessage, onClose, onPing, onProtocolError) {
    this.buf = Buffer.alloc(0);
    this.fragOpcode = null;
    this.fragChunks = [];
    this.fragBytes = 0;
    this.onMessage = onMessage;
    this.onClose = onClose;
    this.onPing = onPing;
    this.onProtocolError = onProtocolError;
  }

  push(chunk) {
    this.buf = this.buf.byteLength === 0 ? chunk : Buffer.concat([this.buf, chunk]);

    while (this.buf.byteLength >= 2) {
      const b0 = this.buf[0];
      const b1 = this.buf[1];
      const fin = (b0 & 0x80) !== 0;
      const rsv = b0 & 0x70;
      const opcode = b0 & 0x0f;
      const masked = (b1 & 0x80) !== 0;
      const len7 = b1 & 0x7f;

      if (rsv !== 0) {
        this.onProtocolError(1002, "Unsupported RSV bits");
        return;
      }
      if (!masked) {
        this.onProtocolError(1002, "Client frames must be masked");
        return;
      }

      let offset = 2;
      let payloadLen = len7;
      if (len7 === 126) {
        if (this.buf.byteLength < 4) return;
        payloadLen = this.buf.readUInt16BE(2);
        offset = 4;
      } else if (len7 === 127) {
        if (this.buf.byteLength < 10) return;
        const bigLen = this.buf.readBigUInt64BE(2);
        if (bigLen > BigInt(MAX_WS_WIRE_BYTES)) {
          this.onProtocolError(1009, "WebSocket frame exceeds maximum allowed size");
          return;
        }
        payloadLen = Number(bigLen);
        offset = 10;
      }

      if (payloadLen > MAX_WS_WIRE_BYTES) {
        this.onProtocolError(1009, "WebSocket frame exceeds maximum allowed size");
        return;
      }

      const totalFrameLen = offset + 4 + payloadLen;
      if (this.buf.byteLength < totalFrameLen) {
        return;
      }

      const maskKey = this.buf.subarray(offset, offset + 4);
      const payload = Buffer.from(this.buf.subarray(offset + 4, totalFrameLen));
      for (let i = 0; i < payload.byteLength; i++) {
        payload[i] ^= maskKey[i & 3];
      }

      this.buf = this.buf.subarray(totalFrameLen);

      // Control opcodes (0x8 close, 0x9 ping, 0xA pong)
      if ((opcode & 0x08) !== 0) {
        if (!fin || payload.byteLength > 125) {
          this.onProtocolError(1002, "Invalid control frame");
          return;
        }
        if (opcode === 0x08) {
          const code = payload.byteLength >= 2 ? payload.readUInt16BE(0) : 1000;
          const reason = payload.byteLength > 2 ? payload.subarray(2).toString("utf8") : "";
          this.onClose(code, reason);
          return;
        }
        if (opcode === 0x09) {
          this.onPing(payload);
        }
        continue;
      }

      if (opcode === 0x00) {
        if (this.fragOpcode === null) {
          this.onProtocolError(1002, "Unexpected continuation frame");
          return;
        }
        this.fragBytes += payload.byteLength;
        if (this.fragBytes > MAX_WS_WIRE_BYTES) {
          this.onProtocolError(1009, "Fragmented message exceeds maximum allowed size");
          return;
        }
        this.fragChunks.push(payload);
        if (fin) {
          const full = Buffer.concat(this.fragChunks, this.fragBytes);
          const isBin = this.fragOpcode === 0x02;
          this.fragOpcode = null;
          this.fragChunks = [];
          this.fragBytes = 0;
          this.onMessage(full, isBin);
        }
      } else if (opcode === 0x01 || opcode === 0x02) {
        if (this.fragOpcode !== null) {
          this.onProtocolError(1002, "Unfinished fragmented message");
          return;
        }
        if (fin) {
          this.onMessage(payload, opcode === 0x02);
        } else {
          this.fragOpcode = opcode;
          this.fragChunks = [payload];
          this.fragBytes = payload.byteLength;
        }
      } else {
        this.onProtocolError(1002, `Unsupported opcode ${opcode}`);
        return;
      }
    }
  }
}

// ── In-Memory Matchmaker Queue + Room State Machine ──────────────────────────

function sendHttpJson(res, status, body, extraHeaders = undefined) {
  const payload = JSON.stringify(body);
  res.writeHead(status, {
    "Content-Type": "application/json; charset=utf-8",
    "Cache-Control": "no-store",
    "Content-Length": Buffer.byteLength(payload),
    ...CORS_HEADERS,
    ...(extraHeaders ?? {}),
  });
  res.end(payload);
}

function sendHttpError(res, status, code, message, extraHeaders = undefined, extraErrorFields = undefined) {
  sendHttpJson(
    res,
    status,
    { ok: false, error: { code, message, ...(extraErrorFields ?? {}) } },
    extraHeaders,
  );
}

function buildRateLimitHeaders(rl) {
  const headers = {
    "X-RateLimit-Limit": String(rl.limit),
    "X-RateLimit-Remaining": String(rl.remaining),
    "X-RateLimit-Reset": String(Math.ceil(rl.resetAt / 1000)),
  };
  if (!rl.allowed) {
    headers["Retry-After"] = String(rl.retryAfterSeconds);
  }
  return headers;
}

function sendRateLimited(res, routeLabel, rl) {
  sendHttpError(
    res,
    429,
    "RATE_LIMITED",
    `Rate limit exceeded for ${routeLabel}; retry after ${rl.retryAfterSeconds}s`,
    buildRateLimitHeaders(rl),
    { retryAfter: rl.retryAfterSeconds },
  );
}

function extractBearerToken(authHeader) {
  if (typeof authHeader !== "string" || !authHeader) return null;
  const match = /^Bearer\s+(\S+)$/i.exec(authHeader.trim());
  return match ? match[1] : null;
}

function extractHostTokenFromRequest(body, authHeader) {
  const rawBodyToken = body.hostToken;
  let bodyToken = null;
  if (rawBodyToken !== undefined && rawBodyToken !== null) {
    if (typeof rawBodyToken !== "string") {
      return {
        ok: false,
        status: 400,
        code: "INVALID_HOST_TOKEN",
        message: "hostToken must be a string",
      };
    }
    const trimmed = rawBodyToken.trim();
    if (trimmed.length > 0) bodyToken = trimmed;
  }

  const bearerToken = extractBearerToken(authHeader);
  if (!bodyToken && !bearerToken) {
    return {
      ok: false,
      status: 401,
      code: "HOST_TOKEN_REQUIRED",
      message: "hostToken is required to close a room",
    };
  }
  if (bodyToken && bearerToken && bodyToken !== bearerToken) {
    return {
      ok: false,
      status: 403,
      code: "INVALID_HOST_TOKEN",
      message: "Conflicting hostToken credentials supplied",
    };
  }
  return { ok: true, value: bodyToken ?? bearerToken };
}

function getLocalClientIp(req, trustProxyHeaders = false) {
  if (trustProxyHeaders) {
    const cfIp = typeof req.headers["cf-connecting-ip"] === "string" ? req.headers["cf-connecting-ip"].trim() : "";
    if (cfIp) return cfIp;
  }
  return req.socket?.remoteAddress || "127.0.0.1";
}

function readBoundedHttpJson(req, maxBytes = MAX_HTTP_BODY_BYTES, allowEmpty = false) {
  return new Promise((resolve) => {
    const chunks = [];
    let total = 0;
    let settled = false;

    req.on("data", (chunk) => {
      if (settled) return;
      total += chunk.byteLength;
      if (total > maxBytes) {
        settled = true;
        resolve({
          ok: false,
          status: 413,
          code: "PAYLOAD_TOO_LARGE",
          message: `HTTP body exceeds ${maxBytes} byte limit`,
        });
        req.destroy();
        return;
      }
      chunks.push(chunk);
    });

    req.on("end", () => {
      if (settled) return;
      settled = true;
      if (total === 0) {
        if (allowEmpty) {
          resolve({ ok: true, value: {} });
          return;
        }
        resolve({ ok: false, status: 400, code: "EMPTY_BODY", message: "Expected JSON body" });
        return;
      }
      let text;
      try {
        text = utf8Decoder.decode(Buffer.concat(chunks, total));
      } catch {
        resolve({ ok: false, status: 400, code: "INVALID_UTF8", message: "Request body is not valid UTF-8" });
        return;
      }
      if (allowEmpty && text.trim().length === 0) {
        resolve({ ok: true, value: {} });
        return;
      }
      let parsed;
      try {
        parsed = JSON.parse(text);
      } catch {
        resolve({ ok: false, status: 400, code: "INVALID_JSON", message: "Malformed JSON body" });
        return;
      }
      if (typeof parsed !== "object" || parsed === null || Array.isArray(parsed)) {
        resolve({
          ok: false,
          status: 400,
          code: "INVALID_JSON_OBJECT",
          message: "Expected JSON object body",
        });
        return;
      }
      resolve({ ok: true, value: parsed });
    });

    req.on("error", () => {
      if (settled) return;
      settled = true;
      resolve({ ok: false, status: 400, code: "READ_ERROR", message: "Request stream error" });
    });
  });
}

export function createLocalMatchmakerState(options = {}) {
  /** @type {Map<string, any>} */
  const tickets = new Map();
  /** @type {Map<string, any>} */
  const rooms = new Map();
  /** @type {Map<string, any>} */
  const raids = new Map();
  /** @type {Map<string, any>} */
  const tournaments = new Map();
  /** @type {Map<string, any>} */
  const gauntletDefenders = new Map();
  /** @type {Map<string, any>} */
  const gauntletRuns = new Map();
  /** @type {Map<string, { windowStart: number, count: number, expiresAt: number }>} */
  const httpRateLimits = new Map();

  const rateLimits = {
    rooms_create: { ...HTTP_RATE_LIMITS.rooms_create, ...(options.rateLimits?.rooms_create ?? {}) },
    matchmake: { ...HTTP_RATE_LIMITS.matchmake, ...(options.rateLimits?.matchmake ?? {}) },
    rooms_leave: { ...HTTP_RATE_LIMITS.rooms_leave, ...(options.rateLimits?.rooms_leave ?? {}) },
    raids_write: { ...HTTP_RATE_LIMITS.raids_write, ...(options.rateLimits?.raids_write ?? {}) },
    tournaments_write: {
      ...HTTP_RATE_LIMITS.tournaments_write,
      ...(options.rateLimits?.tournaments_write ?? {}),
    },
    gauntlet_write: {
      ...HTTP_RATE_LIMITS.gauntlet_write,
      ...(options.rateLimits?.gauntlet_write ?? {}),
    },
  };

  function purgeExpired(now = Date.now()) {
    for (const [id, ticket] of tickets.entries()) {
      if (ticket.expiresAt <= now) {
        tickets.delete(id);
      }
    }
    for (const [code, room] of rooms.entries()) {
      if (room.peers.size === 0 && room.expiresAt <= now) {
        rooms.delete(code);
      }
    }
    for (const [code, raid] of raids.entries()) {
      if (raid.expiresAt <= now) {
        raids.delete(code);
      }
    }
    for (const [code, tourney] of tournaments.entries()) {
      if (tourney.expiresAt <= now) {
        tournaments.delete(code);
      }
    }
    for (const [code, def] of gauntletDefenders.entries()) {
      if (def.expiresAt <= now) {
        gauntletDefenders.delete(code);
      }
    }
    for (const [id, run] of gauntletRuns.entries()) {
      if (run.expiresAt <= now) {
        gauntletRuns.delete(id);
      }
    }
    for (const [key, entry] of httpRateLimits.entries()) {
      if (entry.expiresAt <= now) {
        httpRateLimits.delete(key);
      }
    }
  }

  function checkHttpRateLimit(bucket, clientKey, now = Date.now()) {
    purgeExpired(now);
    const rule = rateLimits[bucket];
    const clientHash = sha256Hex(`rl:${bucket}:${clientKey}`).slice(0, 32);
    const mapKey = `${bucket}:${clientHash}`;
    const existing = httpRateLimits.get(mapKey);

    if (!existing || existing.expiresAt <= now) {
      const expiresAt = now + rule.windowMs;
      httpRateLimits.set(mapKey, { windowStart: now, count: 1, expiresAt });
      return {
        allowed: true,
        bucket,
        limit: rule.maxRequests,
        remaining: Math.max(0, rule.maxRequests - 1),
        resetAt: expiresAt,
        retryAfterSeconds: 0,
      };
    }

    if (existing.count >= rule.maxRequests) {
      const retryAfterSeconds = Math.max(1, Math.ceil((existing.expiresAt - now) / 1000));
      return {
        allowed: false,
        bucket,
        limit: rule.maxRequests,
        remaining: 0,
        resetAt: existing.expiresAt,
        retryAfterSeconds,
      };
    }

    existing.count += 1;
    return {
      allowed: true,
      bucket,
      limit: rule.maxRequests,
      remaining: Math.max(0, rule.maxRequests - existing.count),
      resetAt: existing.expiresAt,
      retryAfterSeconds: 0,
    };
  }

  function allocateCodeIn(map) {
    for (let i = 0; i < 32; i++) {
      const candidate = generateRoomCode();
      if (!map.has(candidate)) return candidate;
    }
    throw new Error("Unable to allocate unique 4-character code");
  }

  function allocateRoomCode() {
    return allocateCodeIn(rooms);
  }

  function listPeers(room) {
    const arr = [];
    for (const peer of room.peers.values()) {
      arr.push({ seat: peer.seat, playerName: peer.playerName, host: peer.host });
    }
    arr.sort((a, b) => a.seat - b.seat);
    return arr;
  }

  function roomSnapshot(room) {
    const now = Date.now();
    const peers = listPeers(room);
    const connectedCount = peers.length;
    const effectiveCount = room.everConnected ? connectedCount : Math.max(1, connectedCount);
    const spectatorCount = room.spectators ? room.spectators.size : 0;
    return {
      roomCode: room.roomCode,
      status: effectiveCount >= room.maxPlayers ? "full" : "open",
      protocol: room.protocol,
      mode: room.mode,
      arena: room.arena,
      hostName: room.hostName,
      gameVersion: room.gameVersion,
      contentHash: room.contentHash || DEFAULT_CONTENT_HASH,
      customClasses: room.customClasses || [],
      isPublic: room.isPublic,
      allowSpectators: room.allowSpectators !== false,
      playerCount: effectiveCount,
      connectedCount,
      maxPlayers: room.maxPlayers,
      spectatorCount,
      maxSpectators: room.maxSpectators ?? DEFAULT_MAX_SPECTATORS,
      ageSeconds: Math.max(0, Math.floor((now - room.createdAt) / 1000)),
      createdAt: room.createdAt,
      peers,
      wsPath: `/ws/room/${room.roomCode}`,
      spectateWsPath: `/ws/room/${room.roomCode}?role=spectator`,
    };
  }

  function raidSnapshot(raid) {
    const resolved = resolveRaidPhase(raid.currentHp, raid.maxHp, raid.phases);
    const participants = Array.from(raid.participants.values())
      .sort((a, b) => b.damageDealt - a.damageDealt || a.joinedAt - b.joinedAt)
      .slice(0, 50);
    return {
      raidCode: raid.raidCode,
      bossName: raid.bossName,
      bossPreset: raid.bossPreset,
      protocol: raid.protocol,
      arena: raid.arena,
      gameVersion: raid.gameVersion,
      hostName: raid.hostName,
      status: raid.status,
      isPublic: raid.isPublic,
      maxHp: raid.maxHp,
      currentHp: raid.currentHp,
      totalDamage: raid.totalDamage,
      hpPercent: raid.maxHp > 0 ? Math.round((raid.currentHp * 1000) / raid.maxHp) / 10 : 0,
      phaseIndex: resolved.index,
      phaseName: resolved.phase.name,
      activeModifier: resolved.phase.modifier,
      enrageTurn: raid.enrageTurn,
      phases: raid.phases,
      participantCount: participants.length,
      participants,
      squadBuffs: raid.squadBuffs,
      recentEvents: raid.feed.slice(-20),
      ...(raid.defeatedBy ? { defeatedBy: raid.defeatedBy } : {}),
      createdAt: raid.createdAt,
      expiresAt: raid.expiresAt,
    };
  }

  function seedTournamentMatches(bracketSize, arenaPool) {
    const safePool = arenaPool.length > 0 ? arenaPool : ["open_pit", "four_pillars", "twin_bridges"];
    const matches = [];
    let matchId = 1;
    let round = 1;
    let count = Math.max(1, Math.floor(bracketSize / 2));
    while (count >= 1) {
      const arena = safePool[(round - 1) % safePool.length];
      for (let slot = 1; slot <= count; slot++) {
        matches.push({
          matchId,
          round,
          slot,
          arena,
          seedA: null,
          seedB: null,
          teamA: null,
          teamB: null,
          roomCode: null,
          winnerSeed: null,
          winnerTeam: null,
          turns: 0,
          reason: null,
          status: "waiting",
        });
        matchId++;
      }
      if (count === 1) break;
      count = Math.floor(count / 2);
      round++;
    }
    return matches;
  }

  function advanceTournamentWinner(tourney, round, slot, winnerSeed, winnerTeam) {
    const nextRound = round + 1;
    const nextSlot = Math.floor((slot + 1) / 2);
    const nextMatch = tourney.matches.find((m) => m.round === nextRound && m.slot === nextSlot);
    if (!nextMatch) return false;
    if (slot % 2 === 1) {
      nextMatch.seedA = winnerSeed;
      nextMatch.teamA = winnerTeam;
    } else {
      nextMatch.seedB = winnerSeed;
      nextMatch.teamB = winnerTeam;
    }
    if (nextMatch.seedA !== null && nextMatch.seedB !== null && nextMatch.status === "waiting") {
      nextMatch.status = "pending";
    }
    return true;
  }

  function tournamentSnapshot(tourney) {
    return {
      tournamentCode: tourney.tournamentCode,
      name: tourney.name,
      protocol: tourney.protocol,
      format: tourney.format,
      ruleset: tourney.ruleset,
      gameVersion: tourney.gameVersion,
      hostName: tourney.hostName,
      status: tourney.status,
      isPublic: tourney.isPublic,
      maxEntrants: tourney.maxEntrants,
      entrantCount: tourney.entrants.length,
      arenaPool: tourney.arenaPool,
      entrants: tourney.entrants,
      matches: tourney.matches.map((m) => ({
        ...m,
        spectateWsPath: m.roomCode ? buildSpectateWsPath(m.roomCode, "Spectator") : null,
      })),
      championSeed: tourney.championSeed,
      championTeam: tourney.championTeam,
      createdAt: tourney.createdAt,
      expiresAt: tourney.expiresAt,
    };
  }

  function defenderSnapshot(def, includeBlobs = false) {
    return {
      defenderCode: def.defenderCode,
      ownerName: def.ownerName,
      squadName: def.squadName,
      protocol: def.protocol,
      gameVersion: def.gameVersion,
      contentHash: def.contentHash || DEFAULT_CONTENT_HASH,
      customClasses: def.customClasses || [],
      tier: def.tier,
      catCount: def.cats.length,
      totalStatsSum: def.totalStatsSum,
      maxCatLevel: def.maxCatLevel,
      cats: def.cats.map((c) =>
        includeBlobs
          ? { ...c }
          : {
              name: c.name,
              collar: c.collar,
              level: c.level,
              totalStats: c.totalStats,
              prestigeRank: c.prestigeRank,
            },
      ),
      wins: def.wins,
      losses: def.losses,
      rating: def.rating,
      liveDefenseRoom: def.liveDefenseRoom,
      createdAt: def.createdAt,
      updatedAt: def.updatedAt,
      expiresAt: def.expiresAt,
    };
  }

  return {
    tickets,
    rooms,
    raids,
    tournaments,
    gauntletDefenders,
    gauntletRuns,
    httpRateLimits,
    purgeExpired,
    checkHttpRateLimit,
    allocateCodeIn,
    allocateRoomCode,
    listPeers,
    roomSnapshot,
    raidSnapshot,
    seedTournamentMatches,
    advanceTournamentWinner,
    tournamentSnapshot,
    defenderSnapshot,
  };
}

export function createLocalMatchmakerServer(options = {}) {
  const state = createLocalMatchmakerState(options);
  const trustProxyHeaders = options.trustProxyHeaders === true;
  const sweepTimer = setInterval(() => state.purgeExpired(), 15_000);
  sweepTimer.unref();

  const server = http.createServer(async (req, res) => {
    if (req.method === "OPTIONS") {
      res.writeHead(204, CORS_HEADERS);
      res.end();
      return;
    }

    const url = new URL(req.url ?? "/", "http://127.0.0.1");
    const pathname = url.pathname.replace(/\/+$/, "") || "/";

    try {
      if (req.method === "GET" && pathname === "/api/health") {
        sendHttpJson(res, 200, {
          ok: true,
          service: SERVICE_NAME,
          protocolVersion: PROTOCOL_VERSION,
          defaultProtocol: DEFAULT_PROTOCOL,
          knownProtocols: KNOWN_PROTOCOLS,
          supportedModes: MODTHEMEW_MODES,
          capabilities: ["matchmaking", "rooms", "spectators", "raids", "tournaments", "gauntlet", "custom_classes"],
          maxFrameBytes: MAX_WS_PAYLOAD_BYTES,
          timestamp: new Date().toISOString(),
        });
        return;
      }

      if (/^\/ws\/room\/[^/]+$/.test(pathname)) {
        if (req.method !== "GET") {
          sendHttpError(res, 405, "METHOD_NOT_ALLOWED", "WebSocket endpoint requires GET");
          return;
        }
        sendHttpError(res, 426, "UPGRADE_REQUIRED", "Expected Upgrade: websocket header");
        return;
      }

      if (req.method === "POST" && pathname === "/api/matchmake") {
        const rateLimit = state.checkHttpRateLimit("matchmake", getLocalClientIp(req, trustProxyHeaders));
        if (!rateLimit.allowed) {
          sendRateLimited(res, "POST /api/matchmake", rateLimit);
          return;
        }
        const rlHeaders = buildRateLimitHeaders(rateLimit);

        const bodyRes = await readBoundedHttpJson(req);
        if (!bodyRes.ok) {
          sendHttpError(res, bodyRes.status, bodyRes.code, bodyRes.message, rlHeaders);
          return;
        }
        const body = bodyRes.value;
        const protoRes = validateProtocol(body.protocol ?? req.headers["x-matchmaker-protocol"]);
        if (!protoRes.ok) return sendHttpError(res, 400, protoRes.code, protoRes.message, rlHeaders);
        const modeRes = validateMode(body.mode, protoRes.value);
        if (!modeRes.ok) return sendHttpError(res, 400, modeRes.code, modeRes.message, rlHeaders);
        const arenaRes = validateArena(body.arena);
        if (!arenaRes.ok) return sendHttpError(res, 400, arenaRes.code, arenaRes.message, rlHeaders);
        const verRes = normalizeGameVersion(body.gameVersion);
        if (!verRes.ok) return sendHttpError(res, 400, verRes.code, verRes.message, rlHeaders);
        const nameRes = validatePlayerName(body.playerName ?? body.hostName, "Player");
        if (!nameRes.ok) return sendHttpError(res, 400, nameRes.code, nameRes.message, rlHeaders);
        const hashRes = validateContentHash(body.contentHash);
        if (!hashRes.ok) return sendHttpError(res, 400, hashRes.code, hashRes.message, rlHeaders);
        const classesRes = validateCustomClasses(body.customClasses);
        if (!classesRes.ok) return sendHttpError(res, 400, classesRes.code, classesRes.message, rlHeaders);
        const customClasses = classesRes.value;
        const contentHash =
          hashRes.value !== DEFAULT_CONTENT_HASH
            ? hashRes.value
            : customClasses.length > 0
              ? computeContentHashFromClasses(customClasses)
              : DEFAULT_CONTENT_HASH;

        const now = Date.now();
        state.purgeExpired(now);

        let waiting = null;
        for (const t of state.tickets.values()) {
          if (
            t.status === "queued" &&
            t.protocol === protoRes.value &&
            t.mode === modeRes.value &&
            t.gameVersion === verRes.value &&
            (t.contentHash || DEFAULT_CONTENT_HASH) === contentHash &&
            t.expiresAt > now
          ) {
            waiting = t;
            break;
          }
        }

        if (!waiting) {
          const ticketId = randomUUID();
          state.tickets.set(ticketId, {
            ticketId,
            protocol: protoRes.value,
            mode: modeRes.value,
            arena: arenaRes.value,
            gameVersion: verRes.value,
            contentHash,
            customClasses,
            playerName: nameRes.value,
            status: "queued",
            roomCode: null,
            seat: null,
            token: null,
            wsPath: null,
            createdAt: now,
            updatedAt: now,
            expiresAt: now + QUEUE_TICKET_TTL_MS,
          });
          sendHttpJson(
            res,
            200,
            {
              status: "queued",
              ticketId,
              protocol: protoRes.value,
              mode: modeRes.value,
              arena: arenaRes.value,
              gameVersion: verRes.value,
              contentHash,
              customClasses,
              pollPath: `/api/matchmake/${ticketId}`,
              cancelPath: "/api/queue/cancel",
            },
            rlHeaders,
          );
          return;
        }

        const roomCode = state.allocateRoomCode();
        const maxPlayers = defaultMaxPlayersForMode(modeRes.value);
        const arena = waiting.arena || arenaRes.value;
        const mergedClasses = customClasses.length > 0 ? customClasses : (waiting.customClasses || []);
        const seat1Token = generateSecureToken();
        const seat2Token = generateSecureToken();
        const seat1Hash = sha256Hex(seat1Token);
        const seat2Hash = sha256Hex(seat2Token);
        const seat1WsPath = buildWsPath(roomCode, waiting.playerName, 1, seat1Token);
        const seat2WsPath = buildWsPath(roomCode, nameRes.value, 2, seat2Token);

        waiting.status = "matched";
        waiting.roomCode = roomCode;
        waiting.seat = 1;
        waiting.token = seat1Token;
        waiting.wsPath = seat1WsPath;
        waiting.updatedAt = now;
        waiting.expiresAt = now + QUEUE_TICKET_TTL_MS;

        const seatTokens = new Map();
        seatTokens.set(1, { seat: 1, tokenHash: seat1Hash, playerName: waiting.playerName, createdAt: now });
        seatTokens.set(2, { seat: 2, tokenHash: seat2Hash, playerName: nameRes.value, createdAt: now });

        state.rooms.set(roomCode, {
          roomCode,
          protocol: protoRes.value,
          mode: modeRes.value,
          arena,
          hostName: waiting.playerName,
          hostTokenHash: seat1Hash,
          gameVersion: verRes.value,
          contentHash,
          customClasses: mergedClasses,
          maxPlayers,
          isPublic: false,
          allowSpectators: true,
          maxSpectators: DEFAULT_MAX_SPECTATORS,
          everConnected: false,
          createdAt: now,
          updatedAt: now,
          expiresAt: now + UNCONNECTED_ROOM_TTL_MS,
          seatTokens,
          peers: new Map(),
          spectators: new Set(),
        });

        sendHttpJson(
          res,
          200,
          {
            status: "matched",
            roomCode,
            protocol: protoRes.value,
            mode: modeRes.value,
            arena,
            gameVersion: verRes.value,
            contentHash,
            customClasses: mergedClasses,
            seat: 2,
            host: false,
            token: seat2Token,
            wsPath: seat2WsPath,
          },
          rlHeaders,
        );
        return;
      }

      const pollMatch = /^\/api\/matchmake\/([0-9a-fA-F-]{8,64})$/.exec(pathname);
      if (req.method === "GET" && pollMatch) {
        const now = Date.now();
        state.purgeExpired(now);
        const ticket = state.tickets.get(pollMatch[1]);
        if (!ticket) {
          sendHttpError(res, 404, "TICKET_NOT_FOUND", "Matchmaking ticket not found or expired");
          return;
        }
        if (ticket.status === "queued") {
          ticket.updatedAt = now;
          ticket.expiresAt = now + QUEUE_TICKET_TTL_MS;
          sendHttpJson(res, 200, {
            status: "queued",
            ticketId: ticket.ticketId,
            protocol: ticket.protocol,
            mode: ticket.mode,
            arena: ticket.arena,
            gameVersion: ticket.gameVersion,
            contentHash: ticket.contentHash || DEFAULT_CONTENT_HASH,
            customClasses: ticket.customClasses || [],
            pollPath: `/api/matchmake/${ticket.ticketId}`,
            cancelPath: "/api/queue/cancel",
          });
          return;
        }
        sendHttpJson(res, 200, {
          status: "matched",
          ticketId: ticket.ticketId,
          roomCode: ticket.roomCode,
          protocol: ticket.protocol,
          mode: ticket.mode,
          arena: ticket.arena,
          gameVersion: ticket.gameVersion,
          contentHash: ticket.contentHash || DEFAULT_CONTENT_HASH,
          customClasses: ticket.customClasses || [],
          seat: ticket.seat,
          host: ticket.seat === 1,
          token: ticket.token,
          hostToken: ticket.seat === 1 ? ticket.token : undefined,
          wsPath: ticket.wsPath,
        });
        return;
      }

      if (req.method === "POST" && pathname === "/api/queue/cancel") {
        const bodyRes = await readBoundedHttpJson(req);
        if (!bodyRes.ok) return sendHttpError(res, bodyRes.status, bodyRes.code, bodyRes.message);
        const ticketId = typeof bodyRes.value.ticketId === "string" ? bodyRes.value.ticketId.trim() : "";
        if (!ticketId) return sendHttpError(res, 400, "INVALID_TICKET_ID", "ticketId is required");
        const existing = state.tickets.get(ticketId);
        if (!existing || existing.status !== "queued") {
          return sendHttpError(res, 404, "TICKET_NOT_FOUND", "Queued ticket not found");
        }
        state.tickets.delete(ticketId);
        sendHttpJson(res, 200, { ok: true, ticketId, status: "canceled" });
        return;
      }

      if (req.method === "POST" && pathname === "/api/rooms") {
        const rateLimit = state.checkHttpRateLimit("rooms_create", getLocalClientIp(req, trustProxyHeaders));
        if (!rateLimit.allowed) {
          sendRateLimited(res, "POST /api/rooms", rateLimit);
          return;
        }
        const rlHeaders = buildRateLimitHeaders(rateLimit);

        const bodyRes = await readBoundedHttpJson(req);
        if (!bodyRes.ok) return sendHttpError(res, bodyRes.status, bodyRes.code, bodyRes.message, rlHeaders);
        const body = bodyRes.value;
        const protoRes = validateProtocol(body.protocol ?? req.headers["x-matchmaker-protocol"]);
        if (!protoRes.ok) return sendHttpError(res, 400, protoRes.code, protoRes.message, rlHeaders);
        const modeRes = validateMode(body.mode, protoRes.value);
        if (!modeRes.ok) return sendHttpError(res, 400, modeRes.code, modeRes.message, rlHeaders);
        const arenaRes = validateArena(body.arena);
        if (!arenaRes.ok) return sendHttpError(res, 400, arenaRes.code, arenaRes.message, rlHeaders);
        const hostNameRes = validatePlayerName(body.hostName ?? body.playerName, "Host");
        if (!hostNameRes.ok) return sendHttpError(res, 400, hostNameRes.code, hostNameRes.message, rlHeaders);
        const maxPlayersRes = validateMaxPlayers(body.maxPlayers, modeRes.value);
        if (!maxPlayersRes.ok) return sendHttpError(res, 400, maxPlayersRes.code, maxPlayersRes.message, rlHeaders);
        if (body.isPublic !== undefined && typeof body.isPublic !== "boolean") {
          return sendHttpError(res, 400, "INVALID_IS_PUBLIC", "isPublic must be boolean", rlHeaders);
        }
        const isPublic = body.isPublic === true;
        if (body.allowSpectators !== undefined && typeof body.allowSpectators !== "boolean") {
          return sendHttpError(
            res,
            400,
            "INVALID_ALLOW_SPECTATORS",
            "allowSpectators must be boolean",
            rlHeaders,
          );
        }
        const allowSpectators = body.allowSpectators !== false;
        const maxSpecRes = validateMaxSpectators(body.maxSpectators);
        if (!maxSpecRes.ok) return sendHttpError(res, 400, maxSpecRes.code, maxSpecRes.message, rlHeaders);
        const verRes = normalizeGameVersion(body.gameVersion);
        if (!verRes.ok) return sendHttpError(res, 400, verRes.code, verRes.message, rlHeaders);
        const hashRes = validateContentHash(body.contentHash);
        if (!hashRes.ok) return sendHttpError(res, 400, hashRes.code, hashRes.message, rlHeaders);
        const classesRes = validateCustomClasses(body.customClasses);
        if (!classesRes.ok) return sendHttpError(res, 400, classesRes.code, classesRes.message, rlHeaders);
        const customClasses = classesRes.value;
        const contentHash =
          hashRes.value !== DEFAULT_CONTENT_HASH
            ? hashRes.value
            : customClasses.length > 0
              ? computeContentHashFromClasses(customClasses)
              : DEFAULT_CONTENT_HASH;

        const now = Date.now();
        state.purgeExpired(now);
        const roomCode = state.allocateRoomCode();
        const hostToken = generateSecureToken();
        const hostTokenHash = sha256Hex(hostToken);

        const seatTokens = new Map();
        seatTokens.set(1, { seat: 1, tokenHash: hostTokenHash, playerName: hostNameRes.value, createdAt: now });

        state.rooms.set(roomCode, {
          roomCode,
          protocol: protoRes.value,
          mode: modeRes.value,
          arena: arenaRes.value,
          hostName: hostNameRes.value,
          hostTokenHash,
          gameVersion: verRes.value,
          contentHash,
          customClasses,
          maxPlayers: maxPlayersRes.value,
          isPublic,
          allowSpectators,
          maxSpectators: maxSpecRes.value,
          everConnected: false,
          createdAt: now,
          updatedAt: now,
          expiresAt: now + UNCONNECTED_ROOM_TTL_MS,
          seatTokens,
          peers: new Map(),
          spectators: new Set(),
        });

        const wsPath = buildWsPath(roomCode, hostNameRes.value, 1, hostToken);
        sendHttpJson(
          res,
          201,
          {
            roomCode,
            seat: 1,
            host: true,
            protocol: protoRes.value,
            mode: modeRes.value,
            arena: arenaRes.value,
            hostName: hostNameRes.value,
            maxPlayers: maxPlayersRes.value,
            isPublic,
            allowSpectators,
            maxSpectators: maxSpecRes.value,
            gameVersion: verRes.value,
            contentHash,
            customClasses,
            hostToken,
            token: hostToken,
            wsPath,
            spectateWsPath: `/ws/room/${roomCode}?role=spectator`,
          },
          rlHeaders,
        );
        return;
      }

      if (req.method === "GET" && pathname === "/api/lobbies") {
        const now = Date.now();
        state.purgeExpired(now);

        let filterProto;
        const protoParam = url.searchParams.get("protocol");
        if (protoParam) {
          const r = validateProtocol(protoParam);
          if (!r.ok) return sendHttpError(res, 400, r.code, r.message);
          filterProto = r.value;
        }
        let filterMode;
        const modeParam = url.searchParams.get("mode");
        if (modeParam) {
          const r = validateMode(modeParam, filterProto ?? "generic_relay");
          if (!r.ok) return sendHttpError(res, 400, r.code, r.message);
          filterMode = r.value;
        }
        let filterVer;
        const verParam = url.searchParams.get("gameVersion");
        if (verParam) {
          const r = normalizeGameVersion(verParam);
          if (!r.ok) return sendHttpError(res, 400, r.code, r.message);
          filterVer = r.value;
        }
        let filterHash;
        const hashParam = url.searchParams.get("contentHash");
        if (hashParam) {
          const r = validateContentHash(hashParam);
          if (!r.ok) return sendHttpError(res, 400, r.code, r.message);
          filterHash = r.value;
        }

        const lobbies = [];
        const roomList = Array.from(state.rooms.values()).sort((a, b) => b.createdAt - a.createdAt);
        for (const room of roomList) {
          if (!room.isPublic) continue;
          const snap = state.roomSnapshot(room);
          if (snap.playerCount >= snap.maxPlayers) continue;
          if (filterProto && room.protocol !== filterProto) continue;
          if (filterMode && room.mode !== filterMode) continue;
          if (filterVer && room.gameVersion !== filterVer) continue;
          if (filterHash && (room.contentHash || DEFAULT_CONTENT_HASH) !== filterHash) continue;
          lobbies.push({
            roomCode: snap.roomCode,
            protocol: snap.protocol,
            mode: snap.mode,
            arena: snap.arena,
            hostName: snap.hostName,
            gameVersion: snap.gameVersion,
            contentHash: snap.contentHash,
            customClasses: snap.customClasses,
            playerCount: snap.playerCount,
            maxPlayers: snap.maxPlayers,
            ageSeconds: snap.ageSeconds,
            createdAt: snap.createdAt,
            wsPath: snap.wsPath,
          });
        }
        sendHttpJson(res, 200, { lobbies });
        return;
      }

      const roomMatch = /^\/api\/rooms\/([^/]+)(?:\/(join|spectate|heartbeat|leave))?$/.exec(pathname);
      if (roomMatch) {
        const codeRes = validateRoomCode(roomMatch[1]);
        if (!codeRes.ok) return sendHttpError(res, 400, codeRes.code, codeRes.message);
        const action = roomMatch[2];
        state.purgeExpired();
        const room = state.rooms.get(codeRes.value);

        if (!action && req.method === "GET") {
          if (!room) return sendHttpError(res, 404, "ROOM_NOT_FOUND", "Room not found");
          sendHttpJson(res, 200, state.roomSnapshot(room));
          return;
        }

        if (action === "spectate" && req.method === "POST") {
          const bodyRes = await readBoundedHttpJson(req, MAX_HTTP_BODY_BYTES, true);
          if (!bodyRes.ok) return sendHttpError(res, bodyRes.status, bodyRes.code, bodyRes.message);
          if (!room) return sendHttpError(res, 404, "ROOM_NOT_FOUND", "Room not found");
          if (room.allowSpectators === false || (room.maxSpectators ?? DEFAULT_MAX_SPECTATORS) <= 0) {
            return sendHttpError(res, 403, "SPECTATORS_DISABLED", "Spectators are disabled for this room");
          }
          const body = bodyRes.value;
          const playerRes = validatePlayerName(body.playerName, "Spectator");
          if (!playerRes.ok) return sendHttpError(res, 400, playerRes.code, playerRes.message);
          if (body.protocol) {
            const pRes = validateProtocol(body.protocol);
            if (!pRes.ok) return sendHttpError(res, 400, pRes.code, pRes.message);
            if (pRes.value !== room.protocol) {
              return sendHttpError(res, 409, "PROTOCOL_MISMATCH", `Room requires '${room.protocol}'`);
            }
          }
          if (body.gameVersion) {
            const vRes = normalizeGameVersion(body.gameVersion);
            if (!vRes.ok) return sendHttpError(res, 400, vRes.code, vRes.message);
            if (vRes.value !== room.gameVersion) {
              return sendHttpError(res, 409, "VERSION_MISMATCH", `Room requires '${room.gameVersion}'`);
            }
          }
          const specCount = room.spectators ? room.spectators.size : 0;
          const maxSpecs = room.maxSpectators ?? DEFAULT_MAX_SPECTATORS;
          if (specCount >= maxSpecs) {
            return sendHttpError(res, 409, "SPECTATORS_FULL", `Room spectator capacity (${maxSpecs}) is full`);
          }
          sendHttpJson(res, 200, {
            roomCode: room.roomCode,
            protocol: room.protocol,
            mode: room.mode,
            arena: room.arena,
            gameVersion: room.gameVersion,
            seat: 0,
            role: "spectator",
            host: false,
            spectatorCount: specCount,
            maxSpectators: maxSpecs,
            wsPath: buildSpectateWsPath(room.roomCode, playerRes.value),
          });
          return;
        }

        if (action === "join" && req.method === "POST") {
          const bodyRes = await readBoundedHttpJson(req);
          if (!bodyRes.ok) return sendHttpError(res, bodyRes.status, bodyRes.code, bodyRes.message);
          if (!room) return sendHttpError(res, 404, "ROOM_NOT_FOUND", "Room not found");
          const body = bodyRes.value;
          const playerRes = validatePlayerName(body.playerName, "Player");
          if (!playerRes.ok) return sendHttpError(res, 400, playerRes.code, playerRes.message);
          if (body.protocol) {
            const pRes = validateProtocol(body.protocol);
            if (!pRes.ok) return sendHttpError(res, 400, pRes.code, pRes.message);
            if (pRes.value !== room.protocol) {
              return sendHttpError(res, 409, "PROTOCOL_MISMATCH", `Room requires '${room.protocol}'`);
            }
          }
          if (body.gameVersion) {
            const vRes = normalizeGameVersion(body.gameVersion);
            if (!vRes.ok) return sendHttpError(res, 400, vRes.code, vRes.message);
            if (vRes.value !== room.gameVersion) {
              return sendHttpError(res, 409, "VERSION_MISMATCH", `Room requires '${room.gameVersion}'`);
            }
          }
          let reqHash;
          if (body.contentHash !== undefined && body.contentHash !== "") {
            const hRes = validateContentHash(body.contentHash);
            if (!hRes.ok) return sendHttpError(res, 400, hRes.code, hRes.message);
            reqHash = hRes.value;
          }
          const roomHash = room.contentHash || DEFAULT_CONTENT_HASH;
          const joinHash = reqHash ?? DEFAULT_CONTENT_HASH;
          if (body.allowModMismatch !== true && (roomHash !== DEFAULT_CONTENT_HASH || reqHash !== undefined)) {
            if (joinHash !== roomHash) {
              const clsNote = (room.customClasses || []).length > 0 ? ` (custom classes: ${room.customClasses.join(", ")})` : "";
              return sendHttpError(
                res,
                409,
                "CONTENT_MISMATCH",
                `Room requires contentHash '${roomHash}'${clsNote} (got '${joinHash}')`,
              );
            }
          }
          if (room.peers.size >= room.maxPlayers) {
            return sendHttpError(res, 409, "ROOM_FULL", "Room is full");
          }
          const now = Date.now();
          let suggestedSeat = 0;
          for (let s = 1; s <= room.maxPlayers; s++) {
            if (room.peers.has(s)) continue;
            const tok = room.seatTokens.get(s);
            if (tok && (s === 1 || now - tok.createdAt < SEAT_RESERVATION_TTL_MS)) continue;
            suggestedSeat = s;
            break;
          }
          if (suggestedSeat === 0) {
            return sendHttpError(res, 409, "ROOM_FULL", "No unreserved seats available");
          }
          sendHttpJson(res, 200, {
            roomCode: room.roomCode,
            protocol: room.protocol,
            mode: room.mode,
            arena: room.arena,
            gameVersion: room.gameVersion,
            contentHash: roomHash,
            customClasses: room.customClasses || [],
            seat: suggestedSeat,
            host: false,
            wsPath: buildWsPath(room.roomCode, playerRes.value, suggestedSeat),
          });
          return;
        }

        if (action === "heartbeat" && req.method === "POST") {
          if (!room) return sendHttpError(res, 404, "ROOM_NOT_FOUND", "Room not found");
          const now = Date.now();
          room.updatedAt = now;
          room.expiresAt = now + (room.everConnected ? ACTIVE_ROOM_IDLE_TTL_MS : UNCONNECTED_ROOM_TTL_MS);
          const snap = state.roomSnapshot(room);
          sendHttpJson(res, 200, {
            ok: true,
            roomCode: snap.roomCode,
            playerCount: snap.playerCount,
            maxPlayers: snap.maxPlayers,
          });
          return;
        }

        if (action === "leave" && req.method === "POST") {
          const rateLimit = state.checkHttpRateLimit("rooms_leave", getLocalClientIp(req, trustProxyHeaders));
          if (!rateLimit.allowed) {
            sendRateLimited(res, "POST /api/rooms/:code/leave", rateLimit);
            return;
          }
          const rlHeaders = buildRateLimitHeaders(rateLimit);

          const bodyRes = await readBoundedHttpJson(req, MAX_HTTP_BODY_BYTES, true);
          if (!bodyRes.ok) {
            return sendHttpError(res, bodyRes.status, bodyRes.code, bodyRes.message, rlHeaders);
          }

          const tokenRes = extractHostTokenFromRequest(bodyRes.value, req.headers["authorization"]);
          if (!tokenRes.ok) {
            return sendHttpError(res, tokenRes.status, tokenRes.code, tokenRes.message, rlHeaders);
          }

          if (!room) {
            return sendHttpError(res, 404, "ROOM_NOT_FOUND", "Room not found or already closed", rlHeaders);
          }

          if (!verifyTokenHash(tokenRes.value, room.hostTokenHash)) {
            return sendHttpError(res, 403, "INVALID_HOST_TOKEN", "Invalid hostToken for room", rlHeaders);
          }

          for (const peer of room.peers.values()) {
            try {
              peer.socket.end(encodeWsClose(1000, "left_via_http"));
            } catch {
              // Ignore
            }
          }
          if (room.spectators) {
            for (const spec of room.spectators) {
              try {
                spec.socket.end(encodeWsClose(1000, "left_via_http"));
              } catch {
                // Ignore
              }
            }
          }
          state.rooms.delete(codeRes.value);
          sendHttpJson(res, 200, { ok: true, roomCode: codeRes.value, status: "closed" }, rlHeaders);
          return;
        }

        sendHttpError(res, 405, "METHOD_NOT_ALLOWED", "Unsupported HTTP method");
        return;
      }

      // Shared-HP Raid Events API
      if (pathname === "/api/raids") {
        if (req.method === "GET") {
          const now = Date.now();
          state.purgeExpired(now);
          const filterProto = url.searchParams.get("protocol");
          const filterVer = url.searchParams.get("gameVersion");
          const list = [];
          for (const raid of Array.from(state.raids.values()).sort((a, b) => b.createdAt - a.createdAt)) {
            if (!raid.isPublic || raid.status !== "active") continue;
            if (filterProto && raid.protocol !== filterProto.toLowerCase()) continue;
            if (filterVer) {
              const vr = normalizeGameVersion(filterVer);
              if (vr.ok && raid.gameVersion !== vr.value) continue;
            }
            list.push(state.raidSnapshot(raid));
          }
          sendHttpJson(res, 200, { raids: list });
          return;
        }

        if (req.method === "POST") {
          const rateLimit = state.checkHttpRateLimit("raids_write", getLocalClientIp(req, trustProxyHeaders));
          if (!rateLimit.allowed) return sendRateLimited(res, "POST /api/raids", rateLimit);
          const rlHeaders = buildRateLimitHeaders(rateLimit);

          const bodyRes = await readBoundedHttpJson(req, MAX_HTTP_BODY_BYTES, true);
          if (!bodyRes.ok) return sendHttpError(res, bodyRes.status, bodyRes.code, bodyRes.message, rlHeaders);
          const body = bodyRes.value;
          const protoRes = validateProtocol(body.protocol ?? req.headers["x-matchmaker-protocol"]);
          if (!protoRes.ok) return sendHttpError(res, 400, protoRes.code, protoRes.message, rlHeaders);
          const verRes = normalizeGameVersion(body.gameVersion);
          if (!verRes.ok) return sendHttpError(res, 400, verRes.code, verRes.message, rlHeaders);
          const hostRes = validatePlayerName(body.hostName ?? body.playerName, "RaidHost");
          if (!hostRes.ok) return sendHttpError(res, 400, hostRes.code, hostRes.message, rlHeaders);

          const presetKey =
            typeof body.bossPreset === "string" && body.bossPreset.trim()
              ? body.bossPreset.trim().toLowerCase()
              : "mega_behemoth";
          const preset = RAID_BOSS_PRESETS[presetKey] ?? RAID_BOSS_PRESETS.mega_behemoth;
          const bossNameRes = validateLabelString(body.bossName, "bossName", preset.bossName, 48);
          if (!bossNameRes.ok) return sendHttpError(res, 400, bossNameRes.code, bossNameRes.message, rlHeaders);
          const arenaRes = validateArena(body.arena ?? preset.arena);
          if (!arenaRes.ok) return sendHttpError(res, 400, arenaRes.code, arenaRes.message, rlHeaders);

          const maxHp = body.maxHp ?? preset.maxHp;
          if (typeof maxHp !== "number" || !Number.isInteger(maxHp) || maxHp < 50 || maxHp > MAX_RAID_HP) {
            return sendHttpError(res, 400, "INVALID_MAX_HP", `maxHp must be 50..${MAX_RAID_HP}`, rlHeaders);
          }
          const enrageTurn = body.enrageTurn ?? preset.enrageTurn;
          if (typeof enrageTurn !== "number" || !Number.isInteger(enrageTurn) || enrageTurn < 1 || enrageTurn > 200) {
            return sendHttpError(res, 400, "INVALID_ENRAGE_TURN", "enrageTurn must be 1..200", rlHeaders);
          }
          const isPublic = body.isPublic !== false;
          let phases = preset.phases.map((p) => ({ ...p }));
          if (Array.isArray(body.phases) && body.phases.length > 0) {
            const custom = body.phases
              .slice(0, 8)
              .filter((p) => p && typeof p === "object")
              .map((p) => ({
                hpPct: Math.max(1, Math.min(100, Math.round(Number(p.hpPct) || 100))),
                name: String(p.name || "Phase").slice(0, 32),
                modifier: String(p.modifier || "none").slice(0, 32),
              }))
              .sort((a, b) => b.hpPct - a.hpPct);
            if (custom.length > 0) phases = custom;
          }
          let ttlMs = DEFAULT_RAID_TTL_MS;
          if (body.ttlSeconds !== undefined) {
            const sec = Number(body.ttlSeconds);
            if (!Number.isFinite(sec) || sec < 60 || sec * 1000 > MAX_RAID_TTL_MS) {
              return sendHttpError(res, 400, "INVALID_TTL", "ttlSeconds must be 60..86400", rlHeaders);
            }
            ttlMs = Math.round(sec * 1000);
          }

          const now = Date.now();
          state.purgeExpired(now);
          const raidCode = state.allocateCodeIn(state.raids);
          const hostToken = generateSecureToken();
          const raid = {
            raidCode,
            bossName: bossNameRes.value,
            bossPreset: presetKey,
            protocol: protoRes.value,
            arena: arenaRes.value,
            gameVersion: verRes.value,
            hostName: hostRes.value,
            hostTokenHash: sha256Hex(hostToken),
            status: "active",
            isPublic,
            maxHp,
            currentHp: maxHp,
            totalDamage: 0,
            phaseIndex: 0,
            enrageTurn,
            phases,
            squadBuffs: [],
            participants: new Map([
              [
                hostRes.value,
                {
                  playerName: hostRes.value,
                  squadName: `${hostRes.value}'s Squad`,
                  damageDealt: 0,
                  turnsReported: 0,
                  joinedAt: now,
                  lastActiveAt: now,
                },
              ],
            ]),
            feedSeq: 1,
            feed: [
              {
                seq: 1,
                kind: "created",
                actor: hostRes.value,
                summary: `Raid started against ${bossNameRes.value} (${maxHp} shared HP @ ${arenaRes.value})`,
                phaseIndex: 0,
                createdAt: now,
              },
            ],
            defeatedBy: null,
            createdAt: now,
            updatedAt: now,
            expiresAt: now + ttlMs,
          };
          state.raids.set(raidCode, raid);
          sendHttpJson(res, 201, { ok: true, raidCode, hostToken, raid: state.raidSnapshot(raid) }, rlHeaders);
          return;
        }
        return sendHttpError(res, 405, "METHOD_NOT_ALLOWED", "Unsupported HTTP method for /api/raids");
      }

      const raidMatch = /^\/api\/raids\/([^/]+)(?:\/(join|damage|close))?$/.exec(pathname);
      if (raidMatch) {
        const codeRes = validateRoomCode(raidMatch[1]);
        if (!codeRes.ok) return sendHttpError(res, 400, codeRes.code, codeRes.message);
        const action = raidMatch[2];
        state.purgeExpired();
        const raid = state.raids.get(codeRes.value);

        if (!action && req.method === "GET") {
          if (!raid) return sendHttpError(res, 404, "RAID_NOT_FOUND", "Raid event not found or expired");
          sendHttpJson(res, 200, { ok: true, raid: state.raidSnapshot(raid) });
          return;
        }

        if (action === "join" && req.method === "POST") {
          const rateLimit = state.checkHttpRateLimit("raids_write", getLocalClientIp(req, trustProxyHeaders));
          if (!rateLimit.allowed) return sendRateLimited(res, "POST /api/raids/:code/join", rateLimit);
          const rlHeaders = buildRateLimitHeaders(rateLimit);
          const bodyRes = await readBoundedHttpJson(req, MAX_HTTP_BODY_BYTES, true);
          if (!bodyRes.ok) return sendHttpError(res, bodyRes.status, bodyRes.code, bodyRes.message, rlHeaders);
          if (!raid) return sendHttpError(res, 404, "RAID_NOT_FOUND", "Raid event not found or expired", rlHeaders);
          if (raid.status !== "active") {
            return sendHttpError(res, 409, "RAID_NOT_ACTIVE", `Raid is already ${raid.status}`, rlHeaders);
          }
          const playerRes = validatePlayerName(bodyRes.value.playerName, "Raider");
          if (!playerRes.ok) return sendHttpError(res, 400, playerRes.code, playerRes.message, rlHeaders);
          const squadRes = validateLabelString(
            bodyRes.value.squadName,
            "squadName",
            `${playerRes.value}'s Squad`,
            40,
          );
          if (!squadRes.ok) return sendHttpError(res, 400, squadRes.code, squadRes.message, rlHeaders);
          const now = Date.now();
          if (!raid.participants.has(playerRes.value)) {
            raid.participants.set(playerRes.value, {
              playerName: playerRes.value,
              squadName: squadRes.value,
              damageDealt: 0,
              turnsReported: 0,
              joinedAt: now,
              lastActiveAt: now,
            });
            raid.feed.push({
              seq: ++raid.feedSeq,
              kind: "joined",
              actor: playerRes.value,
              summary: `${playerRes.value} (${squadRes.value}) joined the raid`,
              phaseIndex: raid.phaseIndex,
              createdAt: now,
            });
          } else {
            const p = raid.participants.get(playerRes.value);
            p.squadName = squadRes.value;
            p.lastActiveAt = now;
          }
          sendHttpJson(res, 200, { ok: true, raidCode: raid.raidCode, raid: state.raidSnapshot(raid) }, rlHeaders);
          return;
        }

        if (action === "damage" && req.method === "POST") {
          const rateLimit = state.checkHttpRateLimit("raids_write", getLocalClientIp(req, trustProxyHeaders));
          if (!rateLimit.allowed) return sendRateLimited(res, "POST /api/raids/:code/damage", rateLimit);
          const rlHeaders = buildRateLimitHeaders(rateLimit);
          const bodyRes = await readBoundedHttpJson(req);
          if (!bodyRes.ok) return sendHttpError(res, bodyRes.status, bodyRes.code, bodyRes.message, rlHeaders);
          if (!raid) return sendHttpError(res, 404, "RAID_NOT_FOUND", "Raid event not found or expired", rlHeaders);
          if (raid.status !== "active") {
            return sendHttpError(res, 409, "RAID_NOT_ACTIVE", `Raid is already ${raid.status}`, rlHeaders);
          }
          const body = bodyRes.value;
          const playerRes = validatePlayerName(body.playerName, "Raider");
          if (!playerRes.ok) return sendHttpError(res, 400, playerRes.code, playerRes.message, rlHeaders);
          const damage = body.damage ?? 0;
          if (
            typeof damage !== "number" ||
            !Number.isInteger(damage) ||
            damage < 0 ||
            damage > MAX_RAID_DAMAGE_PER_REPORT
          ) {
            return sendHttpError(
              res,
              400,
              "INVALID_DAMAGE",
              `damage must be 0..${MAX_RAID_DAMAGE_PER_REPORT}`,
              rlHeaders,
            );
          }
          let buff = null;
          if (body.buff && typeof body.buff === "object" && !Array.isArray(body.buff)) {
            const bt = validateLabelString(body.buff.type, "buffType", "rally_roar", 32);
            const bl = validateLabelString(body.buff.label, "buffLabel", "Rally Roar", 48);
            if (!bt.ok) return sendHttpError(res, 400, bt.code, bt.message, rlHeaders);
            if (!bl.ok) return sendHttpError(res, 400, bl.code, bl.message, rlHeaders);
            const bv = typeof body.buff.value === "number" ? Math.round(body.buff.value) : 2;
            buff = {
              id: randomUUID(),
              type: bt.value,
              label: bl.value,
              fromPlayer: playerRes.value,
              value: Math.max(-100, Math.min(100, bv)),
              createdAt: Date.now(),
            };
          }
          if (damage === 0 && !buff) {
            return sendHttpError(res, 400, "EMPTY_RAID_ACTION", "Provide positive damage or a buff", rlHeaders);
          }

          const now = Date.now();
          const appliedDamage = Math.min(raid.currentHp, damage);
          raid.currentHp = Math.max(0, raid.currentHp - appliedDamage);
          raid.totalDamage += appliedDamage;
          const prevPhase = raid.phaseIndex;
          const resolved = resolveRaidPhase(raid.currentHp, raid.maxHp, raid.phases);
          const phaseChanged = resolved.index > prevPhase;
          raid.phaseIndex = resolved.index;
          const defeated = raid.currentHp === 0;
          if (defeated) {
            raid.status = "defeated";
            raid.defeatedBy = playerRes.value;
          }
          raid.updatedAt = now;

          let part = raid.participants.get(playerRes.value);
          if (!part) {
            part = {
              playerName: playerRes.value,
              squadName: typeof body.squadName === "string" && body.squadName.trim() ? body.squadName.trim() : `${playerRes.value}'s Squad`,
              damageDealt: 0,
              turnsReported: 0,
              joinedAt: now,
              lastActiveAt: now,
            };
            raid.participants.set(playerRes.value, part);
          }
          part.damageDealt += appliedDamage;
          part.turnsReported += 1;
          part.lastActiveAt = now;

          if (appliedDamage > 0) {
            raid.feed.push({
              seq: ++raid.feedSeq,
              kind: "damage",
              actor: playerRes.value,
              summary: `${playerRes.value} dealt ${appliedDamage} damage (${raid.currentHp}/${raid.maxHp} HP left)`,
              damage: appliedDamage,
              phaseIndex: resolved.index,
              createdAt: now,
            });
          }
          if (buff) {
            raid.squadBuffs.push(buff);
            if (raid.squadBuffs.length > 16) raid.squadBuffs = raid.squadBuffs.slice(-16);
            raid.feed.push({
              seq: ++raid.feedSeq,
              kind: "buff",
              actor: playerRes.value,
              summary: `${playerRes.value} triggered squad buff '${buff.label}' (${buff.type})`,
              phaseIndex: resolved.index,
              createdAt: now,
            });
          }
          if (phaseChanged) {
            raid.feed.push({
              seq: ++raid.feedSeq,
              kind: "phase_shift",
              actor: raid.bossName,
              summary: `${raid.bossName} entered Phase ${resolved.index + 1}: ${resolved.phase.name}`,
              phaseIndex: resolved.index,
              createdAt: now,
            });
          }
          if (defeated) {
            raid.feed.push({
              seq: ++raid.feedSeq,
              kind: "boss_defeated",
              actor: playerRes.value,
              summary: `${raid.bossName} was defeated! Finishing blow by ${playerRes.value}`,
              damage: appliedDamage,
              phaseIndex: resolved.index,
              createdAt: now,
            });
          }

          sendHttpJson(
            res,
            200,
            {
              ok: true,
              appliedDamage,
              phaseChanged,
              newPhaseIndex: resolved.index,
              newPhaseName: resolved.phase.name,
              defeated,
              raid: state.raidSnapshot(raid),
            },
            rlHeaders,
          );
          return;
        }

        if (action === "close" && req.method === "POST") {
          const rateLimit = state.checkHttpRateLimit("raids_write", getLocalClientIp(req, trustProxyHeaders));
          if (!rateLimit.allowed) return sendRateLimited(res, "POST /api/raids/:code/close", rateLimit);
          const rlHeaders = buildRateLimitHeaders(rateLimit);
          const bodyRes = await readBoundedHttpJson(req, MAX_HTTP_BODY_BYTES, true);
          if (!bodyRes.ok) return sendHttpError(res, bodyRes.status, bodyRes.code, bodyRes.message, rlHeaders);
          const tokenRes = extractHostTokenFromRequest(bodyRes.value, req.headers["authorization"]);
          if (!tokenRes.ok) return sendHttpError(res, tokenRes.status, tokenRes.code, tokenRes.message, rlHeaders);
          if (!raid) return sendHttpError(res, 404, "RAID_NOT_FOUND", "Raid event not found or expired", rlHeaders);
          if (!verifyTokenHash(tokenRes.value, raid.hostTokenHash)) {
            return sendHttpError(res, 403, "INVALID_HOST_TOKEN", "Invalid hostToken for raid event", rlHeaders);
          }
          raid.status = "closed";
          raid.updatedAt = Date.now();
          sendHttpJson(res, 200, { ok: true, raidCode: raid.raidCode, status: "closed" }, rlHeaders);
          return;
        }

        return sendHttpError(res, 405, "METHOD_NOT_ALLOWED", "Unsupported HTTP method for raid route");
      }

      // Online Tournament Brackets API
      if (pathname === "/api/tournaments") {
        if (req.method === "GET") {
          state.purgeExpired();
          const filterProto = url.searchParams.get("protocol");
          const filterVer = url.searchParams.get("gameVersion");
          const list = [];
          for (const t of Array.from(state.tournaments.values()).sort((a, b) => b.createdAt - a.createdAt)) {
            if (!t.isPublic || (t.status !== "registration" && t.status !== "in_progress")) continue;
            if (filterProto && t.protocol !== filterProto.toLowerCase()) continue;
            if (filterVer) {
              const vr = normalizeGameVersion(filterVer);
              if (vr.ok && t.gameVersion !== vr.value) continue;
            }
            list.push(state.tournamentSnapshot(t));
          }
          sendHttpJson(res, 200, { tournaments: list });
          return;
        }

        if (req.method === "POST") {
          const rateLimit = state.checkHttpRateLimit("tournaments_write", getLocalClientIp(req, trustProxyHeaders));
          if (!rateLimit.allowed) return sendRateLimited(res, "POST /api/tournaments", rateLimit);
          const rlHeaders = buildRateLimitHeaders(rateLimit);
          const bodyRes = await readBoundedHttpJson(req, MAX_HTTP_BODY_BYTES, true);
          if (!bodyRes.ok) return sendHttpError(res, bodyRes.status, bodyRes.code, bodyRes.message, rlHeaders);
          const body = bodyRes.value;
          const protoRes = validateProtocol(body.protocol ?? req.headers["x-matchmaker-protocol"]);
          if (!protoRes.ok) return sendHttpError(res, 400, protoRes.code, protoRes.message, rlHeaders);
          const nameRes = validateLabelString(body.name, "name", "ModTheMew Cup", 48);
          if (!nameRes.ok) return sendHttpError(res, 400, nameRes.code, nameRes.message, rlHeaders);
          const formatRes = validateMode(body.format ?? "tournament_4v4", protoRes.value);
          if (!formatRes.ok) return sendHttpError(res, 400, formatRes.code, formatRes.message, rlHeaders);
          const rulesetRes = validateLabelString(body.ruleset, "ruleset", "purrgatory_4v4", 32);
          if (!rulesetRes.ok) return sendHttpError(res, 400, rulesetRes.code, rulesetRes.message, rlHeaders);
          const verRes = normalizeGameVersion(body.gameVersion);
          if (!verRes.ok) return sendHttpError(res, 400, verRes.code, verRes.message, rlHeaders);
          const hostRes = validatePlayerName(body.hostName ?? body.playerName, "Organizer");
          if (!hostRes.ok) return sendHttpError(res, 400, hostRes.code, hostRes.message, rlHeaders);
          const entRes = validateTournamentMaxEntrants(body.maxEntrants);
          if (!entRes.ok) return sendHttpError(res, 400, entRes.code, entRes.message, rlHeaders);
          const isPublic = body.isPublic !== false;
          let arenaPool = ["open_pit", "four_pillars", "twin_bridges"];
          if (Array.isArray(body.arenaPool) && body.arenaPool.length > 0) {
            const p = [];
            for (const a of body.arenaPool.slice(0, 8)) {
              const ar = validateArena(a);
              if (!ar.ok) return sendHttpError(res, 400, ar.code, ar.message, rlHeaders);
              p.push(ar.value);
            }
            if (p.length > 0) arenaPool = p;
          }

          const now = Date.now();
          state.purgeExpired(now);
          const tournamentCode = state.allocateCodeIn(state.tournaments);
          const hostToken = generateSecureToken();
          const tourney = {
            tournamentCode,
            name: nameRes.value,
            protocol: protoRes.value,
            format: formatRes.value,
            ruleset: rulesetRes.value,
            gameVersion: verRes.value,
            hostName: hostRes.value,
            hostTokenHash: sha256Hex(hostToken),
            status: "registration",
            isPublic,
            maxEntrants: entRes.value,
            arenaPool,
            entrants: [],
            matches: state.seedTournamentMatches(entRes.value, arenaPool),
            championSeed: null,
            championTeam: null,
            createdAt: now,
            updatedAt: now,
            expiresAt: now + DEFAULT_TOURNAMENT_TTL_MS,
          };
          state.tournaments.set(tournamentCode, tourney);
          sendHttpJson(
            res,
            201,
            { ok: true, tournamentCode, hostToken, tournament: state.tournamentSnapshot(tourney) },
            rlHeaders,
          );
          return;
        }
        return sendHttpError(res, 405, "METHOD_NOT_ALLOWED", "Unsupported HTTP method for /api/tournaments");
      }

      const tourneyMatchRoute = /^\/api\/tournaments\/([^/]+)\/match\/(\d+)\/(room|result)$/.exec(pathname);
      if (tourneyMatchRoute) {
        const codeRes = validateRoomCode(tourneyMatchRoute[1]);
        if (!codeRes.ok) return sendHttpError(res, 400, codeRes.code, codeRes.message);
        const matchId = Number(tourneyMatchRoute[2]);
        const subAction = tourneyMatchRoute[3];
        if (req.method !== "POST") return sendHttpError(res, 405, "METHOD_NOT_ALLOWED", "Requires POST");
        const rateLimit = state.checkHttpRateLimit("tournaments_write", getLocalClientIp(req, trustProxyHeaders));
        if (!rateLimit.allowed) {
          return sendRateLimited(res, `POST /api/tournaments/:code/match/:id/${subAction}`, rateLimit);
        }
        const rlHeaders = buildRateLimitHeaders(rateLimit);
        const bodyRes = await readBoundedHttpJson(req, MAX_HTTP_BODY_BYTES, true);
        if (!bodyRes.ok) return sendHttpError(res, bodyRes.status, bodyRes.code, bodyRes.message, rlHeaders);
        const tokenRes = extractHostTokenFromRequest(bodyRes.value, req.headers["authorization"]);
        if (!tokenRes.ok) return sendHttpError(res, tokenRes.status, tokenRes.code, tokenRes.message, rlHeaders);
        state.purgeExpired();
        const tourney = state.tournaments.get(codeRes.value);
        if (!tourney) return sendHttpError(res, 404, "TOURNAMENT_NOT_FOUND", "Tournament not found", rlHeaders);
        if (!verifyTokenHash(tokenRes.value, tourney.hostTokenHash)) {
          return sendHttpError(res, 403, "INVALID_HOST_TOKEN", "Invalid hostToken for tournament", rlHeaders);
        }
        const match = tourney.matches.find((m) => m.matchId === matchId);
        if (!match) return sendHttpError(res, 404, "MATCH_NOT_FOUND", `Match #${matchId} not found`, rlHeaders);
        if (match.status === "completed") {
          return sendHttpError(res, 409, "MATCH_COMPLETED", `Match #${matchId} is already completed`, rlHeaders);
        }

        if (subAction === "room") {
          if (!match.seedA || !match.seedB) {
            return sendHttpError(res, 409, "MATCH_NOT_READY", "Match teams not seeded yet", rlHeaders);
          }
          const now = Date.now();
          const roomCode = state.allocateRoomCode();
          const roomHostToken = generateSecureToken();
          const roomHostTokenHash = sha256Hex(roomHostToken);
          const hostName = match.teamA ?? tourney.hostName;
          const maxPlayers = defaultMaxPlayersForMode(tourney.format);
          const seatTokens = new Map();
          seatTokens.set(1, { seat: 1, tokenHash: roomHostTokenHash, playerName: hostName, createdAt: now });
          state.rooms.set(roomCode, {
            roomCode,
            protocol: tourney.protocol,
            mode: tourney.format,
            arena: match.arena,
            hostName,
            hostTokenHash: roomHostTokenHash,
            gameVersion: tourney.gameVersion,
            maxPlayers,
            isPublic: tourney.isPublic,
            allowSpectators: true,
            maxSpectators: DEFAULT_MAX_SPECTATORS,
            everConnected: false,
            createdAt: now,
            updatedAt: now,
            expiresAt: now + UNCONNECTED_ROOM_TTL_MS,
            seatTokens,
            peers: new Map(),
            spectators: new Set(),
          });
          match.roomCode = roomCode;
          match.status = "live";
          tourney.updatedAt = now;
          const roomResp = {
            roomCode,
            seat: 1,
            host: true,
            protocol: tourney.protocol,
            mode: tourney.format,
            arena: match.arena,
            hostName,
            maxPlayers,
            isPublic: tourney.isPublic,
            allowSpectators: true,
            maxSpectators: DEFAULT_MAX_SPECTATORS,
            gameVersion: tourney.gameVersion,
            hostToken: roomHostToken,
            token: roomHostToken,
            wsPath: buildWsPath(roomCode, hostName, 1, roomHostToken),
            spectateWsPath: `/ws/room/${roomCode}?role=spectator`,
          };
          sendHttpJson(
            res,
            201,
            {
              ok: true,
              tournamentCode: tourney.tournamentCode,
              matchId,
              room: roomResp,
              tournament: state.tournamentSnapshot(tourney),
            },
            rlHeaders,
          );
          return;
        }

        const winnerSeed = bodyRes.value.winnerSeed;
        if (winnerSeed !== match.seedA && winnerSeed !== match.seedB) {
          return sendHttpError(res, 400, "INVALID_WINNER_SEED", "winnerSeed must match seedA or seedB", rlHeaders);
        }
        const winnerTeam = winnerSeed === match.seedA ? match.teamA : match.teamB;
        match.winnerSeed = winnerSeed;
        match.winnerTeam = winnerTeam;
        match.turns = Number.isInteger(bodyRes.value.turns) && bodyRes.value.turns >= 0 ? bodyRes.value.turns : 0;
        match.reason = typeof bodyRes.value.reason === "string" && bodyRes.value.reason.trim()
          ? bodyRes.value.reason.trim().slice(0, 48)
          : "ko_elimination";
        match.status = "completed";

        const hasNext = state.advanceTournamentWinner(tourney, match.round, match.slot, winnerSeed, winnerTeam);
        const championCrowned = !hasNext;
        if (championCrowned) {
          tourney.status = "completed";
          tourney.championSeed = winnerSeed;
          tourney.championTeam = winnerTeam;
        }
        tourney.updatedAt = Date.now();
        sendHttpJson(
          res,
          200,
          { ok: true, championCrowned, tournament: state.tournamentSnapshot(tourney) },
          rlHeaders,
        );
        return;
      }

      const tourneyRoute = /^\/api\/tournaments\/([^/]+)(?:\/(join|start))?$/.exec(pathname);
      if (tourneyRoute) {
        const codeRes = validateRoomCode(tourneyRoute[1]);
        if (!codeRes.ok) return sendHttpError(res, 400, codeRes.code, codeRes.message);
        const action = tourneyRoute[2];
        state.purgeExpired();
        const tourney = state.tournaments.get(codeRes.value);

        if (!action && req.method === "GET") {
          if (!tourney) return sendHttpError(res, 404, "TOURNAMENT_NOT_FOUND", "Tournament not found");
          sendHttpJson(res, 200, { ok: true, tournament: state.tournamentSnapshot(tourney) });
          return;
        }

        if (action === "join" && req.method === "POST") {
          const rateLimit = state.checkHttpRateLimit("tournaments_write", getLocalClientIp(req, trustProxyHeaders));
          if (!rateLimit.allowed) return sendRateLimited(res, "POST /api/tournaments/:code/join", rateLimit);
          const rlHeaders = buildRateLimitHeaders(rateLimit);
          const bodyRes = await readBoundedHttpJson(req, MAX_HTTP_BODY_BYTES, true);
          if (!bodyRes.ok) return sendHttpError(res, bodyRes.status, bodyRes.code, bodyRes.message, rlHeaders);
          if (!tourney) return sendHttpError(res, 404, "TOURNAMENT_NOT_FOUND", "Tournament not found", rlHeaders);
          if (tourney.status !== "registration") {
            return sendHttpError(res, 409, "TOURNAMENT_LOCKED", "Registration is closed", rlHeaders);
          }
          const playerRes = validatePlayerName(bodyRes.value.playerName, "Challenger");
          if (!playerRes.ok) return sendHttpError(res, 400, playerRes.code, playerRes.message, rlHeaders);
          const teamRes = validateLabelString(
            bodyRes.value.teamName,
            "teamName",
            `${playerRes.value}'s Squad`,
            40,
          );
          if (!teamRes.ok) return sendHttpError(res, 400, teamRes.code, teamRes.message, rlHeaders);
          if (
            tourney.entrants.some(
              (e) =>
                e.playerName.toLowerCase() === playerRes.value.toLowerCase() ||
                e.teamName.toLowerCase() === teamRes.value.toLowerCase(),
            )
          ) {
            return sendHttpError(res, 409, "ALREADY_REGISTERED", "Already registered", rlHeaders);
          }
          if (tourney.entrants.length >= tourney.maxEntrants) {
            return sendHttpError(res, 409, "TOURNAMENT_FULL", "Tournament is full", rlHeaders);
          }
          const seed = tourney.entrants.length + 1;
          tourney.entrants.push({
            seed,
            playerName: playerRes.value,
            teamName: teamRes.value,
            joinedAt: Date.now(),
          });
          tourney.updatedAt = Date.now();
          sendHttpJson(
            res,
            200,
            {
              ok: true,
              tournamentCode: tourney.tournamentCode,
              seed,
              tournament: state.tournamentSnapshot(tourney),
            },
            rlHeaders,
          );
          return;
        }

        if (action === "start" && req.method === "POST") {
          const rateLimit = state.checkHttpRateLimit("tournaments_write", getLocalClientIp(req, trustProxyHeaders));
          if (!rateLimit.allowed) return sendRateLimited(res, "POST /api/tournaments/:code/start", rateLimit);
          const rlHeaders = buildRateLimitHeaders(rateLimit);
          const bodyRes = await readBoundedHttpJson(req, MAX_HTTP_BODY_BYTES, true);
          if (!bodyRes.ok) return sendHttpError(res, bodyRes.status, bodyRes.code, bodyRes.message, rlHeaders);
          const tokenRes = extractHostTokenFromRequest(bodyRes.value, req.headers["authorization"]);
          if (!tokenRes.ok) return sendHttpError(res, tokenRes.status, tokenRes.code, tokenRes.message, rlHeaders);
          if (!tourney) return sendHttpError(res, 404, "TOURNAMENT_NOT_FOUND", "Tournament not found", rlHeaders);
          if (!verifyTokenHash(tokenRes.value, tourney.hostTokenHash)) {
            return sendHttpError(res, 403, "INVALID_HOST_TOKEN", "Invalid hostToken for tournament", rlHeaders);
          }
          if (tourney.status !== "registration") {
            return sendHttpError(res, 409, "TOURNAMENT_ALREADY_STARTED", "Already started", rlHeaders);
          }
          if (tourney.entrants.length < 2) {
            return sendHttpError(res, 409, "INSUFFICIENT_ENTRANTS", "Need at least 2 entrants", rlHeaders);
          }
          let effectiveSize = 2;
          while (effectiveSize < tourney.entrants.length && effectiveSize < tourney.maxEntrants) {
            effectiveSize *= 2;
          }
          tourney.maxEntrants = effectiveSize;
          tourney.matches = state.seedTournamentMatches(effectiveSize, tourney.arenaPool);
          const r1Count = effectiveSize / 2;
          for (let slot = 1; slot <= r1Count; slot++) {
            const entA = tourney.entrants.find((e) => e.seed === slot) ?? null;
            const entB = tourney.entrants.find((e) => e.seed === effectiveSize + 1 - slot) ?? null;
            const m = tourney.matches.find((x) => x.round === 1 && x.slot === slot);
            if (entA && entB) {
              m.seedA = entA.seed;
              m.seedB = entB.seed;
              m.teamA = entA.teamName;
              m.teamB = entB.teamName;
              m.status = "pending";
            } else if (entA && !entB) {
              m.seedA = entA.seed;
              m.teamA = entA.teamName;
              m.winnerSeed = entA.seed;
              m.winnerTeam = entA.teamName;
              m.reason = "bye";
              m.status = "completed";
              state.advanceTournamentWinner(tourney, 1, slot, entA.seed, entA.teamName);
            }
          }
          tourney.status = "in_progress";
          tourney.updatedAt = Date.now();
          sendHttpJson(res, 200, { ok: true, tournament: state.tournamentSnapshot(tourney) }, rlHeaders);
          return;
        }
        return sendHttpError(res, 405, "METHOD_NOT_ALLOWED", "Unsupported HTTP method for tournament route");
      }

      // 11. Retired-Cat Prestige Gauntlet ("Elite Four" Async Defenders & Ladder): /api/gauntlet/*
      const computeTier = (cats) => {
        if (!cats.length) return "standard";
        let sum = 0;
        let maxLvl = 1;
        let maxP = 0;
        for (const c of cats) {
          sum += Math.max(0, c.totalStats);
          if (c.level > maxLvl) maxLvl = c.level;
          if (c.prestigeRank > maxP) maxP = c.prestigeRank;
        }
        const avg = sum / cats.length;
        if (maxP > 0 || avg > 80 || maxLvl > 12) return "prestige";
        if (avg > 55 || maxLvl > 6) return "veteran";
        return "standard";
      };
      const validateTier = (v) => {
        if (typeof v !== "string") return { ok: false, code: "INVALID_GAUNTLET_TIER", message: "Invalid tier" };
        const n = v.trim().toLowerCase();
        if (n === "standard" || n === "veteran" || n === "prestige") return { ok: true, value: n };
        return { ok: false, code: "INVALID_GAUNTLET_TIER", message: "tier must be standard|veteran|prestige" };
      };
      const extractOwnerTok = (body, auth) => {
        const raw = body.ownerToken ?? body.hostToken;
        const bodyTok = typeof raw === "string" && raw.trim() ? raw.trim() : null;
        const bearer = extractBearerToken(auth);
        if (!bodyTok && !bearer) {
          return { ok: false, status: 401, code: "OWNER_TOKEN_REQUIRED", message: "ownerToken is required" };
        }
        if (bodyTok && bearer && bodyTok !== bearer) {
          return { ok: false, status: 403, code: "INVALID_OWNER_TOKEN", message: "Conflicting ownerToken" };
        }
        return { ok: true, value: bodyTok ?? bearer };
      };

      if (pathname === "/api/gauntlet/defenders") {
        if (req.method === "GET") {
          state.purgeExpired();
          const protoP = url.searchParams.get("protocol");
          const verP = url.searchParams.get("gameVersion");
          const tierP = url.searchParams.get("tier");
          let normVer = null;
          if (verP) {
            const vr = normalizeGameVersion(verP);
            if (!vr.ok) return sendHttpError(res, 400, vr.code, vr.message);
            normVer = vr.value;
          }
          let normTier = null;
          if (tierP) {
            const tr = validateTier(tierP);
            if (!tr.ok) return sendHttpError(res, 400, tr.code, tr.message);
            normTier = tr.value;
          }
          let normHash = null;
          const hashP = url.searchParams.get("contentHash");
          if (hashP) {
            const hr = validateContentHash(hashP);
            if (!hr.ok) return sendHttpError(res, 400, hr.code, hr.message);
            normHash = hr.value;
          }
          const defs = [];
          for (const d of state.gauntletDefenders.values()) {
            if (protoP && d.protocol !== protoP) continue;
            if (normVer && d.gameVersion !== normVer) continue;
            if (normTier && d.tier !== normTier) continue;
            if (normHash && (d.contentHash || DEFAULT_CONTENT_HASH) !== normHash) continue;
            defs.push(state.defenderSnapshot(d, false));
          }
          defs.sort((a, b) => b.rating - a.rating || b.wins - a.wins || b.createdAt - a.createdAt);
          sendHttpJson(res, 200, { defenders: defs.slice(0, 50) });
          return;
        }
        if (req.method === "POST") {
          const rateLimit = state.checkHttpRateLimit("gauntlet_write", getLocalClientIp(req, trustProxyHeaders));
          if (!rateLimit.allowed) return sendRateLimited(res, "POST /api/gauntlet/defenders", rateLimit);
          const rlHeaders = buildRateLimitHeaders(rateLimit);
          const bodyRes = await readBoundedHttpJson(req, MAX_GAUNTLET_UPLOAD_BODY_BYTES);
          if (!bodyRes.ok) return sendHttpError(res, bodyRes.status, bodyRes.code, bodyRes.message, rlHeaders);
          const body = bodyRes.value;
          const protoRes = validateProtocol(body.protocol ?? req.headers["x-matchmaker-protocol"]);
          if (!protoRes.ok) return sendHttpError(res, 400, protoRes.code, protoRes.message, rlHeaders);
          const verRes = normalizeGameVersion(body.gameVersion);
          if (!verRes.ok) return sendHttpError(res, 400, verRes.code, verRes.message, rlHeaders);
          const ownerRes = validatePlayerName(body.ownerName ?? body.playerName, "Trainer");
          if (!ownerRes.ok) return sendHttpError(res, 400, ownerRes.code, ownerRes.message, rlHeaders);
          const squadRes = validateLabelString(body.squadName, "squadName", `${ownerRes.value}'s Veterans`, 40);
          if (!squadRes.ok) return sendHttpError(res, 400, squadRes.code, squadRes.message, rlHeaders);
          let reqTier = null;
          if (body.tier !== undefined && body.tier !== "") {
            const tr = validateTier(body.tier);
            if (!tr.ok) return sendHttpError(res, 400, tr.code, tr.message, rlHeaders);
            reqTier = tr.value;
          }
          if (!Array.isArray(body.cats) || body.cats.length < 1 || body.cats.length > 4) {
            return sendHttpError(res, 400, "INVALID_CATS", "cats must be an array of 1..4 cats", rlHeaders);
          }
          const cats = [];
          let totalBlobBytes = 0;
          for (const item of body.cats) {
            if (!item || typeof item !== "object" || Array.isArray(item)) {
              return sendHttpError(res, 400, "INVALID_CAT_ENTRY", "Invalid cat entry", rlHeaders);
            }
            const nr = validateLabelString(item.name, "catName", "Veteran", 32);
            if (!nr.ok) return sendHttpError(res, 400, nr.code, nr.message, rlHeaders);
            const cr = validateLabelString(item.collar, "collar", "Collarless", 32);
            if (!cr.ok) return sendHttpError(res, 400, cr.code, cr.message, rlHeaders);
            const level = typeof item.level === "number" && Number.isFinite(item.level) ? Math.max(1, Math.min(99, Math.round(item.level))) : 1;
            const totalStats = typeof item.totalStats === "number" && Number.isFinite(item.totalStats) ? Math.max(7, Math.min(250, Math.round(item.totalStats))) : 35;
            const prestigeRank = typeof item.prestigeRank === "number" && Number.isFinite(item.prestigeRank) ? Math.max(0, Math.min(10, Math.round(item.prestigeRank))) : 0;
            let blobHex;
            if (item.blobHex !== undefined && item.blobHex !== "") {
              if (typeof item.blobHex !== "string" || !/^(?:[0-9a-fA-F]{2})+$/.test(item.blobHex)) {
                return sendHttpError(res, 400, "INVALID_CAT_BLOB", "blobHex must be valid hex", rlHeaders);
              }
              totalBlobBytes += item.blobHex.length / 2;
              if (totalBlobBytes > MAX_GAUNTLET_SQUAD_BLOB_BYTES) {
                return sendHttpError(res, 413, "SQUAD_BLOB_TOO_LARGE", "Squad blobs exceed 64 KB cap", rlHeaders);
              }
              blobHex = item.blobHex.toUpperCase();
            }
            cats.push({ name: nr.value, collar: cr.value, level, totalStats, prestigeRank, ...(blobHex ? { blobHex } : {}) });
          }
          const now = Date.now();
          state.purgeExpired(now);
          const defenderCode = state.allocateCodeIn(state.gauntletDefenders);
          const ownerToken = generateSecureToken();
          const compTier = computeTier(cats);
          const tier = reqTier === "prestige" ? "prestige" : compTier === "prestige" ? "prestige" : reqTier === "veteran" && compTier === "standard" ? "veteran" : compTier;
          const hashRes = validateContentHash(body.contentHash);
          if (!hashRes.ok) return sendHttpError(res, 400, hashRes.code, hashRes.message, rlHeaders);
          const classesRes = validateCustomClasses(body.customClasses);
          if (!classesRes.ok) return sendHttpError(res, 400, classesRes.code, classesRes.message, rlHeaders);
          const detectedFromCats = extractCustomClassesFromCats(cats);
          const classMap = new Map();
          for (const c of [...classesRes.value, ...detectedFromCats]) {
            const low = c.trim().toLowerCase();
            if (low && !classMap.has(low)) classMap.set(low, c.trim());
          }
          const customClasses = [...classMap.values()].sort((a, b) => a.toLowerCase().localeCompare(b.toLowerCase()));
          const contentHash =
            hashRes.value !== DEFAULT_CONTENT_HASH
              ? hashRes.value
              : customClasses.length > 0
                ? computeContentHashFromClasses(customClasses)
                : DEFAULT_CONTENT_HASH;
          const totalStatsSum = cats.reduce((a, c) => a + c.totalStats, 0);
          const maxCatLevel = cats.reduce((a, c) => Math.max(a, c.level), 1);
          const def = {
            defenderCode,
            ownerTokenHash: sha256Hex(ownerToken),
            ownerName: ownerRes.value,
            squadName: squadRes.value,
            protocol: protoRes.value,
            gameVersion: verRes.value,
            contentHash,
            customClasses,
            tier,
            totalStatsSum,
            maxCatLevel,
            cats,
            wins: 0,
            losses: 0,
            rating: 1000,
            liveDefenseRoom: null,
            createdAt: now,
            updatedAt: now,
            expiresAt: now + DEFAULT_GAUNTLET_DEFENDER_TTL_MS,
          };
          state.gauntletDefenders.set(defenderCode, def);
          sendHttpJson(res, 201, { ok: true, defenderCode, ownerToken, tier, contentHash, customClasses, defender: state.defenderSnapshot(def, false) }, rlHeaders);
          return;
        }
        return sendHttpError(res, 405, "METHOD_NOT_ALLOWED", "Unsupported HTTP method for /api/gauntlet/defenders");
      }

      const defRoute = /^\/api\/gauntlet\/defenders\/([^/]+)(?:\/(remove|live))?$/.exec(pathname);
      if (defRoute) {
        const codeRes = validateRoomCode(defRoute[1]);
        if (!codeRes.ok) return sendHttpError(res, 400, codeRes.code, codeRes.message);
        const sub = defRoute[2];
        state.purgeExpired();
        const def = state.gauntletDefenders.get(codeRes.value);

        if (!sub && req.method === "GET") {
          if (!def) return sendHttpError(res, 404, "DEFENDER_NOT_FOUND", "Gauntlet defender not found");
          sendHttpJson(res, 200, { ok: true, defender: state.defenderSnapshot(def, true) });
          return;
        }
        if ((sub === "remove" || (!sub && req.method === "DELETE")) && (req.method === "POST" || req.method === "DELETE")) {
          const rateLimit = state.checkHttpRateLimit("gauntlet_write", getLocalClientIp(req, trustProxyHeaders));
          if (!rateLimit.allowed) return sendRateLimited(res, "POST /api/gauntlet/defenders/:code/remove", rateLimit);
          const rlHeaders = buildRateLimitHeaders(rateLimit);
          const bodyRes = await readBoundedHttpJson(req, MAX_HTTP_BODY_BYTES, true);
          if (!bodyRes.ok) return sendHttpError(res, bodyRes.status, bodyRes.code, bodyRes.message, rlHeaders);
          const tokRes = extractOwnerTok(bodyRes.value, req.headers["authorization"]);
          if (!tokRes.ok) return sendHttpError(res, tokRes.status, tokRes.code, tokRes.message, rlHeaders);
          if (!def) return sendHttpError(res, 404, "DEFENDER_NOT_FOUND", "Gauntlet defender not found", rlHeaders);
          if (!verifyTokenHash(tokRes.value, def.ownerTokenHash)) {
            return sendHttpError(res, 403, "INVALID_OWNER_TOKEN", "Invalid ownerToken", rlHeaders);
          }
          state.gauntletDefenders.delete(codeRes.value);
          sendHttpJson(res, 200, { ok: true, defenderCode: codeRes.value, status: "removed" }, rlHeaders);
          return;
        }
        if (sub === "live" && req.method === "POST") {
          const rateLimit = state.checkHttpRateLimit("gauntlet_write", getLocalClientIp(req, trustProxyHeaders));
          if (!rateLimit.allowed) return sendRateLimited(res, "POST /api/gauntlet/defenders/:code/live", rateLimit);
          const rlHeaders = buildRateLimitHeaders(rateLimit);
          const bodyRes = await readBoundedHttpJson(req, MAX_HTTP_BODY_BYTES, true);
          if (!bodyRes.ok) return sendHttpError(res, bodyRes.status, bodyRes.code, bodyRes.message, rlHeaders);
          const tokRes = extractOwnerTok(bodyRes.value, req.headers["authorization"]);
          if (!tokRes.ok) return sendHttpError(res, tokRes.status, tokRes.code, tokRes.message, rlHeaders);
          if (!def) return sendHttpError(res, 404, "DEFENDER_NOT_FOUND", "Gauntlet defender not found", rlHeaders);
          if (!verifyTokenHash(tokRes.value, def.ownerTokenHash)) {
            return sendHttpError(res, 403, "INVALID_OWNER_TOKEN", "Invalid ownerToken", rlHeaders);
          }
          let liveRoom = null;
          if (bodyRes.value.roomCode !== undefined && bodyRes.value.roomCode !== null && bodyRes.value.roomCode !== "") {
            const rc = validateRoomCode(bodyRes.value.roomCode);
            if (!rc.ok) return sendHttpError(res, 400, rc.code, rc.message, rlHeaders);
            liveRoom = rc.value;
          }
          def.liveDefenseRoom = liveRoom;
          def.updatedAt = Date.now();
          sendHttpJson(res, 200, { ok: true, defender: state.defenderSnapshot(def, false) }, rlHeaders);
          return;
        }
        return sendHttpError(res, 405, "METHOD_NOT_ALLOWED", "Unsupported HTTP method for gauntlet defender route");
      }

      if (pathname === "/api/gauntlet/runs" && req.method === "POST") {
        const rateLimit = state.checkHttpRateLimit("gauntlet_write", getLocalClientIp(req, trustProxyHeaders));
        if (!rateLimit.allowed) return sendRateLimited(res, "POST /api/gauntlet/runs", rateLimit);
        const rlHeaders = buildRateLimitHeaders(rateLimit);
        const bodyRes = await readBoundedHttpJson(req, MAX_HTTP_BODY_BYTES, true);
        if (!bodyRes.ok) return sendHttpError(res, bodyRes.status, bodyRes.code, bodyRes.message, rlHeaders);
        const body = bodyRes.value;
        const protoRes = validateProtocol(body.protocol ?? req.headers["x-matchmaker-protocol"]);
        if (!protoRes.ok) return sendHttpError(res, 400, protoRes.code, protoRes.message, rlHeaders);
        const verRes = normalizeGameVersion(body.gameVersion);
        if (!verRes.ok) return sendHttpError(res, 400, verRes.code, verRes.message, rlHeaders);
        const challengerRes = validatePlayerName(body.challengerName ?? body.playerName, "Challenger");
        if (!challengerRes.ok) return sendHttpError(res, 400, challengerRes.code, challengerRes.message, rlHeaders);
        let tier = "standard";
        if (body.tier !== undefined && body.tier !== "") {
          const tr = validateTier(body.tier);
          if (!tr.ok) return sendHttpError(res, 400, tr.code, tr.message, rlHeaders);
          tier = tr.value;
        }
        const hashRes = validateContentHash(body.contentHash);
        if (!hashRes.ok) return sendHttpError(res, 400, hashRes.code, hashRes.message, rlHeaders);
        const challengerHash = hashRes.value;
        const strictContent = body.strictContentMatch === true;
        const stageCount = Number.isInteger(body.stageCount) && body.stageCount >= 1 && body.stageCount <= 5 ? body.stageCount : 5;
        const excludeCode = typeof body.excludeDefenderCode === "string" ? body.excludeDefenderCode.trim().toUpperCase() : "";
        const excludeHash = typeof body.ownerToken === "string" && body.ownerToken.trim() ? sha256Hex(body.ownerToken.trim()) : null;

        const now = Date.now();
        state.purgeExpired(now);
        const isContentCompat = (d) => {
          const dh = d.contentHash || DEFAULT_CONTENT_HASH;
          if (challengerHash === DEFAULT_CONTENT_HASH) return dh === DEFAULT_CONTENT_HASH;
          if (strictContent) return dh === challengerHash;
          return dh === challengerHash || dh === DEFAULT_CONTENT_HASH;
        };
        const filterCand = (matchTier) =>
          [...state.gauntletDefenders.values()]
            .filter(
              (d) =>
                d.protocol === protoRes.value &&
                d.gameVersion === verRes.value &&
                (!matchTier || d.tier === tier) &&
                d.defenderCode !== excludeCode &&
                (!excludeHash || d.ownerTokenHash !== excludeHash) &&
                isContentCompat(d),
            )
            .sort((a, b) => {
              if (challengerHash !== DEFAULT_CONTENT_HASH) {
                const am = (a.contentHash || DEFAULT_CONTENT_HASH) === challengerHash ? 1 : 0;
                const bm = (b.contentHash || DEFAULT_CONTENT_HASH) === challengerHash ? 1 : 0;
                if (am !== bm) return bm - am;
              }
              return b.rating - a.rating || b.wins - a.wins || b.createdAt - a.createdAt;
            });

        let cands = filterCand(true);
        if (cands.length === 0) cands = filterCand(false);
        if (cands.length === 0) {
          return sendHttpError(res, 409, "NO_DEFENDERS_AVAILABLE", "No uploaded defenders available", rlHeaders);
        }
        const champion = cands[0];
        const elitePool = cands.slice(1).sort((a, b) => a.rating - b.rating);
        const arenas = ["open_pit", "four_pillars", "twin_bridges", "four_pillars", "twin_bridges"];
        const stages = [];
        for (let i = 0; i < stageCount; i++) {
          const isChamp = i === stageCount - 1;
          const picked = isChamp ? champion : elitePool.length > 0 ? elitePool[i % elitePool.length] : champion;
          const snap = state.defenderSnapshot(picked, true);
          stages.push({
            stage: i + 1,
            role: isChamp ? "champion" : "elite",
            arena: arenas[i % arenas.length],
            defenderCode: snap.defenderCode,
            ownerName: snap.ownerName,
            squadName: snap.squadName,
            tier: snap.tier,
            rating: snap.rating,
            liveDefenseRoom: snap.liveDefenseRoom,
            cats: snap.cats,
            status: "pending",
          });
        }
        const runId = randomUUID();
        const run = {
          runId,
          challengerName: challengerRes.value,
          protocol: protoRes.value,
          gameVersion: verRes.value,
          tier,
          currentStage: 1,
          totalStages: stages.length,
          status: "active",
          stages,
          createdAt: now,
          expiresAt: now + DEFAULT_GAUNTLET_RUN_TTL_MS,
        };
        state.gauntletRuns.set(runId, run);
        sendHttpJson(res, 201, { ok: true, runId, run }, rlHeaders);
        return;
      }

      const runRoute = /^\/api\/gauntlet\/runs\/([0-9a-fA-F-]{8,64})(?:\/(stage))?$/.exec(pathname);
      if (runRoute) {
        const runId = runRoute[1];
        const sub = runRoute[2];
        state.purgeExpired();
        const run = state.gauntletRuns.get(runId);

        if (!sub && req.method === "GET") {
          if (!run) return sendHttpError(res, 404, "RUN_NOT_FOUND", "Gauntlet run not found");
          sendHttpJson(res, 200, { ok: true, run });
          return;
        }
        if (sub === "stage" && req.method === "POST") {
          const rateLimit = state.checkHttpRateLimit("gauntlet_write", getLocalClientIp(req, trustProxyHeaders));
          if (!rateLimit.allowed) return sendRateLimited(res, "POST /api/gauntlet/runs/:runId/stage", rateLimit);
          const rlHeaders = buildRateLimitHeaders(rateLimit);
          const bodyRes = await readBoundedHttpJson(req);
          if (!bodyRes.ok) return sendHttpError(res, bodyRes.status, bodyRes.code, bodyRes.message, rlHeaders);
          if (!run) return sendHttpError(res, 404, "RUN_NOT_FOUND", "Gauntlet run not found", rlHeaders);
          if (run.status !== "active") {
            return sendHttpError(res, 409, "RUN_NOT_ACTIVE", `Run is already ${run.status}`, rlHeaders);
          }
          const stageNum = bodyRes.value.stage;
          const won = bodyRes.value.won;
          if (!Number.isInteger(stageNum) || stageNum !== run.currentStage) {
            return sendHttpError(res, 409, "STAGE_MISMATCH", `Expected stage ${run.currentStage}`, rlHeaders);
          }
          if (typeof won !== "boolean") {
            return sendHttpError(res, 400, "INVALID_WON", "won must be boolean", rlHeaders);
          }
          const cur = run.stages[stageNum - 1];
          const def = state.gauntletDefenders.get(cur.defenderCode);
          let defWins = 0;
          let defLosses = 0;
          let defRating = cur.rating;
          if (def) {
            if (won) {
              def.losses += 1;
              def.rating = Math.max(600, def.rating - 12);
            } else {
              def.wins += 1;
              def.rating = Math.min(3000, def.rating + 16);
            }
            def.updatedAt = Date.now();
            def.expiresAt = def.updatedAt + DEFAULT_GAUNTLET_DEFENDER_TTL_MS;
            defWins = def.wins;
            defLosses = def.losses;
            defRating = def.rating;
          }
          cur.status = won ? "won" : "lost";
          cur.rating = defRating;
          let gauntletCleared = false;
          if (won) {
            if (stageNum >= run.stages.length) {
              run.status = "cleared";
              gauntletCleared = true;
            } else {
              run.currentStage = stageNum + 1;
            }
          } else {
            run.status = "failed";
          }
          sendHttpJson(
            res,
            200,
            {
              ok: true,
              gauntletCleared,
              defenderWins: defWins,
              defenderLosses: defLosses,
              defenderRating: defRating,
              run,
            },
            rlHeaders,
          );
          return;
        }
        return sendHttpError(res, 405, "METHOD_NOT_ALLOWED", "Unsupported HTTP method for gauntlet run route");
      }

      sendHttpError(res, 404, "NOT_FOUND", `Route not found: ${req.method} ${pathname}`);
    } catch (err) {
      sendHttpError(res, 500, "INTERNAL_ERROR", err instanceof Error ? err.message : "Internal error");
    }
  });

  function rejectUpgrade(socket, status, statusText, code, message) {
    const body = JSON.stringify({ ok: false, error: { code, message } });
    socket.write(
      `HTTP/1.1 ${status} ${statusText}\r\n` +
        `Content-Type: application/json; charset=utf-8\r\n` +
        `Content-Length: ${Buffer.byteLength(body)}\r\n` +
        `Connection: close\r\n\r\n${body}`,
    );
    socket.destroy();
  }

  server.on("upgrade", (req, socket, head) => {
    const url = new URL(req.url ?? "/", "http://127.0.0.1");
    const pathname = url.pathname.replace(/\/+$/, "") || "/";
    const wsMatch = /^\/ws\/room\/([^/]+)$/.exec(pathname);
    if (!wsMatch) {
      rejectUpgrade(socket, 404, "Not Found", "NOT_FOUND", "Unknown WebSocket path");
      return;
    }

    const codeRes = validateRoomCode(wsMatch[1]);
    if (!codeRes.ok) {
      rejectUpgrade(socket, 400, "Bad Request", codeRes.code, codeRes.message);
      return;
    }

    state.purgeExpired();
    const room = state.rooms.get(codeRes.value);
    if (!room) {
      rejectUpgrade(socket, 404, "Not Found", "ROOM_NOT_FOUND", "Room not found or expired");
      return;
    }

    const playerRes = validatePlayerName(url.searchParams.get("player"), "Player");
    if (!playerRes.ok) {
      rejectUpgrade(socket, 400, "Bad Request", playerRes.code, playerRes.message);
      return;
    }

    const protoParam = url.searchParams.get("protocol");
    if (protoParam) {
      const pRes = validateProtocol(protoParam);
      if (!pRes.ok) return rejectUpgrade(socket, 400, "Bad Request", pRes.code, pRes.message);
      if (pRes.value !== room.protocol) {
        return rejectUpgrade(socket, 409, "Conflict", "PROTOCOL_MISMATCH", "Room protocol mismatch");
      }
    }

    const verParam = url.searchParams.get("gameVersion");
    if (verParam) {
      const vRes = normalizeGameVersion(verParam);
      if (!vRes.ok) return rejectUpgrade(socket, 400, "Bad Request", vRes.code, vRes.message);
      if (vRes.value !== room.gameVersion) {
        return rejectUpgrade(socket, 409, "Conflict", "VERSION_MISMATCH", "Room gameVersion mismatch");
      }
    }

    const roleParam = (url.searchParams.get("role") ?? "player").trim().toLowerCase();
    if (roleParam !== "player" && roleParam !== "spectator") {
      rejectUpgrade(socket, 400, "Bad Request", "INVALID_ROLE", "role must be 'player' or 'spectator'");
      return;
    }

    if (!room.spectators) room.spectators = new Set();

    const wsKey = req.headers["sec-websocket-key"];
    if (typeof wsKey !== "string" || wsKey.length === 0) {
      rejectUpgrade(socket, 400, "Bad Request", "MISSING_WS_KEY", "Missing Sec-WebSocket-Key");
      return;
    }

    const now = Date.now();
    const sendJson = (targetPeer, frameObj) => {
      if (targetPeer.closed || targetPeer.socket.destroyed) return;
      try {
        targetPeer.socket.write(encodeWsText(JSON.stringify(frameObj)));
      } catch {
        // Ignore write error
      }
    };

    if (roleParam === "spectator") {
      if (room.allowSpectators === false || (room.maxSpectators ?? DEFAULT_MAX_SPECTATORS) <= 0) {
        rejectUpgrade(socket, 403, "Forbidden", "SPECTATORS_DISABLED", "Spectators are disabled for this room");
        return;
      }
      if (room.spectators.size >= (room.maxSpectators ?? DEFAULT_MAX_SPECTATORS)) {
        rejectUpgrade(socket, 409, "Conflict", "SPECTATORS_FULL", "Room spectator capacity is full");
        return;
      }

      const acceptHash = createHash("sha1").update(wsKey + WS_GUID).digest("base64");
      socket.setNoDelay(true);
      socket.write(
        "HTTP/1.1 101 Switching Protocols\r\n" +
          "Upgrade: websocket\r\n" +
          "Connection: Upgrade\r\n" +
          `Sec-WebSocket-Accept: ${acceptHash}\r\n\r\n`,
      );

      const spec = {
        seat: 0,
        role: "spectator",
        playerName: playerRes.value,
        host: false,
        socket,
        closed: false,
        rateWindowStart: now,
        rateFrames: 0,
        rateBytes: 0,
        strikes: 0,
      };
      room.spectators.add(spec);

      sendJson(spec, {
        op: "welcome",
        roomCode: room.roomCode,
        protocol: room.protocol,
        mode: room.mode,
        arena: room.arena,
        gameVersion: room.gameVersion,
        seat: 0,
        role: "spectator",
        host: false,
        maxPlayers: room.maxPlayers,
        spectatorCount: room.spectators.size,
        peers: state.listPeers(room),
      });

      const joinedMsg = {
        op: "spectator_joined",
        roomCode: room.roomCode,
        playerName: spec.playerName,
        spectatorCount: room.spectators.size,
      };
      for (const p of room.peers.values()) sendJson(p, joinedMsg);
      for (const s of room.spectators) {
        if (s !== spec) sendJson(s, joinedMsg);
      }

      const cleanupSpec = () => {
        if (spec.closed) return;
        spec.closed = true;
        room.spectators.delete(spec);
        const leftMsg = {
          op: "spectator_left",
          roomCode: room.roomCode,
          playerName: spec.playerName,
          spectatorCount: room.spectators.size,
        };
        for (const p of room.peers.values()) sendJson(p, leftMsg);
        for (const s of room.spectators) sendJson(s, leftMsg);
      };

      const specReader = new Rfc6455StreamReader(
        (msgBuf, isBinaryOpcode) => {
          const tsNow = Date.now();
          if (tsNow - spec.rateWindowStart >= RATE_LIMIT_WINDOW_MS) {
            spec.rateWindowStart = tsNow;
            spec.rateFrames = 0;
            spec.rateBytes = 0;
          }
          spec.rateFrames += 1;
          spec.rateBytes += msgBuf.byteLength;
          if (
            spec.rateFrames > RATE_LIMIT_MAX_FRAMES_PER_WINDOW ||
            spec.rateBytes > RATE_LIMIT_MAX_BYTES_PER_WINDOW
          ) {
            spec.strikes += 1;
            sendJson(spec, { op: "error", code: "RATE_LIMITED", message: "Rate limit exceeded" });
            if (spec.strikes >= RATE_LIMIT_MAX_STRIKES) {
              try { socket.end(encodeWsClose(1008, "Rate limit")); } catch { socket.destroy(); }
              cleanupSpec();
            }
            return;
          }
          const parsed = parseClientFrame(msgBuf, isBinaryOpcode, room.maxPlayers);
          if (!parsed.ok) {
            sendJson(spec, { op: "error", code: parsed.code, message: parsed.message });
            return;
          }
          if (parsed.value.op === "ping") {
            sendJson(spec, parsed.value.ts !== undefined ? { op: "pong", ts: parsed.value.ts } : { op: "pong" });
            return;
          }
          sendJson(spec, {
            op: "error",
            code: "SPECTATOR_READ_ONLY",
            message: "Spectators are read-only and cannot send relay frames",
          });
        },
        (code, reason) => {
          try { socket.end(encodeWsClose(code || 1000, reason)); } catch { socket.destroy(); }
          cleanupSpec();
        },
        (pingPayload) => {
          if (!spec.closed && !socket.destroyed) socket.write(encodeWsFrame(0x0a, pingPayload));
        },
        (errCode, errReason) => {
          try { socket.end(encodeWsClose(errCode, errReason)); } catch { socket.destroy(); }
          cleanupSpec();
        },
      );
      if (head && head.byteLength > 0) specReader.push(head);
      socket.on("data", (chunk) => specReader.push(chunk));
      socket.on("close", cleanupSpec);
      socket.on("end", cleanupSpec);
      socket.on("error", cleanupSpec);
      return;
    }

    let requestedSeat = 0;
    const seatParam = url.searchParams.get("seat");
    if (seatParam !== null && seatParam !== "") {
      const sRes = validateSeat(seatParam, room.maxPlayers, true);
      if (!sRes.ok) return rejectUpgrade(socket, 400, "Bad Request", sRes.code, sRes.message);
      requestedSeat = sRes.value;
    }

    if (room.peers.size >= room.maxPlayers) {
      rejectUpgrade(socket, 409, "Conflict", "ROOM_FULL", "Room has reached maxPlayers");
      return;
    }

    const tokenParam = url.searchParams.get("token") ?? "";
    let matchedTokenSeat = null;
    if (tokenParam.length > 0) {
      for (const row of room.seatTokens.values()) {
        if (verifyTokenHash(tokenParam, row.tokenHash)) {
          matchedTokenSeat = row.seat;
          break;
        }
      }
      if (matchedTokenSeat === null) {
        rejectUpgrade(socket, 403, "Forbidden", "INVALID_TOKEN", "Invalid room or seat token");
        return;
      }
    }

    let assignedSeat = 0;
    if (matchedTokenSeat !== null) {
      if (requestedSeat !== 0 && requestedSeat !== matchedTokenSeat) {
        rejectUpgrade(socket, 403, "Forbidden", "SEAT_TOKEN_MISMATCH", "Token seat mismatch");
        return;
      }
      if (room.peers.has(matchedTokenSeat)) {
        rejectUpgrade(socket, 409, "Conflict", "SEAT_TAKEN", "Seat already occupied");
        return;
      }
      assignedSeat = matchedTokenSeat;
    } else {
      if (requestedSeat === 1 && room.seatTokens.has(1)) {
        rejectUpgrade(socket, 403, "Forbidden", "HOST_TOKEN_REQUIRED", "Seat 1 requires hostToken");
        return;
      }
      if (requestedSeat > 0) {
        if (room.peers.has(requestedSeat)) {
          rejectUpgrade(socket, 409, "Conflict", "SEAT_TAKEN", "Seat already occupied");
          return;
        }
        const reserved = room.seatTokens.get(requestedSeat);
        if (reserved && now - reserved.createdAt < SEAT_RESERVATION_TTL_MS) {
          rejectUpgrade(socket, 403, "Forbidden", "SEAT_RESERVED", "Seat is reserved");
          return;
        }
        assignedSeat = requestedSeat;
      } else {
        for (let s = 1; s <= room.maxPlayers; s++) {
          if (room.peers.has(s)) continue;
          const reserved = room.seatTokens.get(s);
          if (reserved && (s === 1 || now - reserved.createdAt < SEAT_RESERVATION_TTL_MS)) continue;
          assignedSeat = s;
          break;
        }
      }
    }

    if (assignedSeat === 0) {
      rejectUpgrade(socket, 409, "Conflict", "ROOM_FULL", "No available seats");
      return;
    }

    const acceptHash = createHash("sha1").update(wsKey + WS_GUID).digest("base64");
    socket.setNoDelay(true);
    socket.write(
      "HTTP/1.1 101 Switching Protocols\r\n" +
        "Upgrade: websocket\r\n" +
        "Connection: Upgrade\r\n" +
        `Sec-WebSocket-Accept: ${acceptHash}\r\n\r\n`,
    );

    const peer = {
      seat: assignedSeat,
      role: "player",
      playerName: playerRes.value,
      host: assignedSeat === 1,
      socket,
      closed: false,
      rateWindowStart: now,
      rateFrames: 0,
      rateBytes: 0,
      strikes: 0,
    };

    room.peers.set(assignedSeat, peer);
    room.everConnected = true;
    room.updatedAt = now;
    room.expiresAt = now + ACTIVE_ROOM_IDLE_TTL_MS;

    const peersSnapshot = state.listPeers(room);
    sendJson(peer, {
      op: "welcome",
      roomCode: room.roomCode,
      protocol: room.protocol,
      mode: room.mode,
      arena: room.arena,
      gameVersion: room.gameVersion,
      seat: peer.seat,
      role: "player",
      host: peer.host,
      maxPlayers: room.maxPlayers,
      spectatorCount: room.spectators.size,
      peers: peersSnapshot,
    });

    const peerJoinedMsg = {
      op: "peer_joined",
      roomCode: room.roomCode,
      seat: peer.seat,
      playerName: peer.playerName,
      host: peer.host,
      peers: peersSnapshot,
    };
    for (const other of room.peers.values()) {
      if (other !== peer) sendJson(other, peerJoinedMsg);
    }
    for (const spec of room.spectators) {
      sendJson(spec, peerJoinedMsg);
    }

    const cleanupPeer = (reason) => {
      if (peer.closed) return;
      peer.closed = true;
      if (room.peers.get(peer.seat) === peer) {
        room.peers.delete(peer.seat);
      }
      if (room.peers.size === 0) {
        for (const spec of room.spectators) {
          try {
            spec.socket.end(encodeWsClose(1000, "all_players_left"));
          } catch {
            // Ignore
          }
        }
        room.spectators.clear();
        state.rooms.delete(room.roomCode);
        return;
      }

      let hasHost = false;
      let lowestSeat = Number.MAX_SAFE_INTEGER;
      for (const rem of room.peers.values()) {
        if (rem.host) hasHost = true;
        if (rem.seat < lowestSeat) lowestSeat = rem.seat;
      }
      if (!hasHost && lowestSeat !== Number.MAX_SAFE_INTEGER) {
        const promoted = room.peers.get(lowestSeat);
        if (promoted) promoted.host = true;
      }

      const remainingPeers = state.listPeers(room);
      const hostPeer = remainingPeers.find((p) => p.host);
      const hostSeat = hostPeer ? hostPeer.seat : 1;

      const peerLeftMsg = {
        op: "peer_left",
        roomCode: room.roomCode,
        seat: peer.seat,
        playerName: peer.playerName,
        hostSeat,
        reason,
        peers: remainingPeers,
      };
      for (const rem of room.peers.values()) sendJson(rem, peerLeftMsg);
      for (const spec of room.spectators) sendJson(spec, peerLeftMsg);
    };

    const reader = new Rfc6455StreamReader(
      (msgBuf, isBinaryOpcode) => {
        const tsNow = Date.now();
        if (tsNow - peer.rateWindowStart >= RATE_LIMIT_WINDOW_MS) {
          peer.rateWindowStart = tsNow;
          peer.rateFrames = 0;
          peer.rateBytes = 0;
        }
        peer.rateFrames += 1;
        peer.rateBytes += msgBuf.byteLength;

        if (
          peer.rateFrames > RATE_LIMIT_MAX_FRAMES_PER_WINDOW ||
          peer.rateBytes > RATE_LIMIT_MAX_BYTES_PER_WINDOW
        ) {
          peer.strikes += 1;
          sendJson(peer, {
            op: "error",
            code: "RATE_LIMITED",
            message: "Rate limit exceeded for room relay connection",
          });
          if (peer.strikes >= RATE_LIMIT_MAX_STRIKES) {
            try {
              socket.end(encodeWsClose(1008, "Rate limit policy violation"));
            } catch {
              socket.destroy();
            }
            cleanupPeer("rate_limited");
          }
          return;
        }

        const parsed = parseClientFrame(msgBuf, isBinaryOpcode, room.maxPlayers);
        if (!parsed.ok) {
          sendJson(peer, { op: "error", code: parsed.code, message: parsed.message });
          return;
        }

        const frame = parsed.value;
        if (frame.op === "ping") {
          sendJson(peer, frame.ts !== undefined ? { op: "pong", ts: frame.ts } : { op: "pong" });
          return;
        }

        const relayOut = {
          op: "relay",
          type: frame.type,
          payload: frame.payload,
          isBinary: frame.isBinary,
          ...(frame.encoding !== undefined ? { encoding: frame.encoding } : {}),
          fromSeat: peer.seat,
          toSeat: frame.toSeat,
        };
        const rawWsFrame = encodeWsText(JSON.stringify(relayOut));

        if (frame.toSeat === 0) {
          for (const other of room.peers.values()) {
            if (other !== peer && !other.closed && !other.socket.destroyed) {
              other.socket.write(rawWsFrame);
            }
          }
          for (const spec of room.spectators) {
            if (!spec.closed && !spec.socket.destroyed) {
              spec.socket.write(rawWsFrame);
            }
          }
        } else if (frame.toSeat !== peer.seat) {
          const target = room.peers.get(frame.toSeat);
          if (target && !target.closed && !target.socket.destroyed) {
            target.socket.write(rawWsFrame);
          }
          for (const spec of room.spectators) {
            if (!spec.closed && !spec.socket.destroyed) {
              spec.socket.write(rawWsFrame);
            }
          }
        }
      },
      (code, reason) => {
        try {
          socket.end(encodeWsClose(code || 1000, reason));
        } catch {
          socket.destroy();
        }
        cleanupPeer(reason || "disconnected");
      },
      (pingPayload) => {
        if (!peer.closed && !socket.destroyed) {
          socket.write(encodeWsFrame(0x0a, pingPayload));
        }
      },
      (errCode, errReason) => {
        try {
          socket.end(encodeWsClose(errCode, errReason));
        } catch {
          socket.destroy();
        }
        cleanupPeer("protocol_error");
      },
    );

    if (head && head.byteLength > 0) {
      reader.push(head);
    }

    socket.on("data", (chunk) => reader.push(chunk));
    socket.on("close", () => cleanupPeer("disconnected"));
    socket.on("end", () => cleanupPeer("disconnected"));
    socket.on("error", () => cleanupPeer("error"));
  });

  server.on("close", () => clearInterval(sweepTimer));
  return { server, state };
}

export async function startLocalMatchmakerServer(options = {}) {
  const host = options.host ?? process.env.HOST ?? "127.0.0.1";
  const port = options.port !== undefined ? Number(options.port) : Number(process.env.PORT ?? 19480);
  const { server, state } = createLocalMatchmakerServer(options);

  await new Promise((resolve, reject) => {
    server.once("error", reject);
    server.listen(port, host, () => {
      server.removeListener("error", reject);
      resolve();
    });
  });

  const addr = server.address();
  const actualPort = typeof addr === "object" && addr ? addr.port : port;
  return {
    server,
    state,
    host,
    port: actualPort,
    httpOrigin: `http://${host}:${actualPort}`,
    wsOrigin: `ws://${host}:${actualPort}`,
    close: () =>
      new Promise((resolve) => {
        server.close(() => resolve());
      }),
  };
}

// CLI entrypoint (`node server/matchmaker/local_relay.mjs [--port 19480] [--host 127.0.0.1]`)
function resolveRealPathLower(p) {
  try {
    return realpathSync(p).toLowerCase();
  } catch {
    return path.resolve(p).toLowerCase();
  }
}

const isDirectRun =
  Boolean(process.argv[1]) &&
  resolveRealPathLower(fileURLToPath(import.meta.url)) === resolveRealPathLower(process.argv[1]);

if (isDirectRun) {
  let host = process.env.HOST ?? "127.0.0.1";
  let port = Number(process.env.PORT ?? 19480);
  for (let i = 2; i < process.argv.length; i++) {
    const arg = process.argv[i];
    if (arg === "--port" && process.argv[i + 1]) {
      port = Number(process.argv[++i]);
    } else if (arg === "--host" && process.argv[i + 1]) {
      host = process.argv[++i];
    }
  }

  const startedAt = performance.now();
  const instance = await startLocalMatchmakerServer({ host, port });
  const bootMs = Math.round(performance.now() - startedAt);
  console.log(
    JSON.stringify({
      level: "info",
      service: SERVICE_NAME,
      event: "local_relay_listening",
      httpOrigin: instance.httpOrigin,
      wsOrigin: instance.wsOrigin,
      bootMs,
    }),
  );

  const shutdown = async () => {
    await instance.close();
    process.exit(0);
  };
  process.on("SIGINT", shutdown);
  process.on("SIGTERM", shutdown);
}
