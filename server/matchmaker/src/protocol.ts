import { timingSafeEqual } from "node:crypto";

export const PROTOCOL_VERSION = 1;
export const SERVICE_NAME = "modthemew-matchmaker";

export const DEFAULT_PROTOCOL = "modthemew";
export const KNOWN_PROTOCOLS = [
  "modthemew",
  "comeow",
  "mgmp",
  "pvp",
  "generic_relay",
] as const;

export const MODTHEMEW_MODES = [
  "vs_1v1",
  "vs_2v2",
  "tournament_4v4",
  "coop_2p",
  "coop_4p",
  "raid_coop",
  "raid_boss",
  "gauntlet",
] as const;
export type ModTheMewMode = (typeof MODTHEMEW_MODES)[number];

export const DEFAULT_MODE: ModTheMewMode = "vs_1v1";
export const DEFAULT_ARENA = "open_pit";
export const DEFAULT_GAME_VERSION = "v1.1";
export const DEFAULT_CONTENT_HASH = "vanilla";
export const MAX_CUSTOM_CLASSES = 32;

// 32-character unambiguous alphabet (excludes 0, O, 1, I) -> zero modulo bias with 5-bit mask (byte & 0x1F)
export const ROOM_CODE_ALPHABET = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
export const ROOM_CODE_LENGTH = 4;

export const MIN_PLAYERS = 2;
export const MAX_PLAYERS = 4;
export const DEFAULT_MAX_SPECTATORS = 16;
export const MAX_SPECTATORS_CAP = 32;

// Matches VsTransport.MaxFrameBytes (256 KB) and VsTransport.MaxMsgTypeBytes (128 B)
export const MAX_WS_PAYLOAD_BYTES = 256 * 1024;
export const MAX_WS_WIRE_BYTES = 360 * 1024;
export const MAX_HTTP_BODY_BYTES = 16 * 1024;
export const MAX_GAUNTLET_UPLOAD_BODY_BYTES = 96 * 1024;
export const MAX_GAUNTLET_SQUAD_BLOB_BYTES = 64 * 1024;
export const MAX_MSG_TYPE_BYTES = 128;

// Per-connection sliding 1-second WebSocket rate limits
export const RATE_LIMIT_WINDOW_MS = 1_000;
export const RATE_LIMIT_MAX_FRAMES_PER_WINDOW = 120;
export const RATE_LIMIT_MAX_BYTES_PER_WINDOW = 2 * 1024 * 1024;
export const RATE_LIMIT_MAX_STRIKES = 5;

// Per-IP fixed-window HTTP rate limits (enforced inside MatchmakerQueueDO & local_relay.mjs)
export const HTTP_RATE_LIMIT_WINDOW_MS = 60_000;
export const HTTP_RATE_LIMITS = {
  rooms_create: { maxRequests: 10, windowMs: HTTP_RATE_LIMIT_WINDOW_MS },
  matchmake: { maxRequests: 20, windowMs: HTTP_RATE_LIMIT_WINDOW_MS },
  rooms_leave: { maxRequests: 15, windowMs: HTTP_RATE_LIMIT_WINDOW_MS },
  raids_write: { maxRequests: 20, windowMs: HTTP_RATE_LIMIT_WINDOW_MS },
  tournaments_write: { maxRequests: 15, windowMs: HTTP_RATE_LIMIT_WINDOW_MS },
  gauntlet_write: { maxRequests: 15, windowMs: HTTP_RATE_LIMIT_WINDOW_MS },
} as const;
export type HttpRateLimitBucket = keyof typeof HTTP_RATE_LIMITS;

export interface HttpRateLimitResult {
  allowed: boolean;
  bucket: HttpRateLimitBucket;
  limit: number;
  remaining: number;
  resetAt: number;
  retryAfterSeconds: number;
}

// Ticket, room, raid, and tournament expiration windows
export const QUEUE_TICKET_TTL_MS = 90_000;
export const UNCONNECTED_ROOM_TTL_MS = 180_000;
export const ACTIVE_ROOM_IDLE_TTL_MS = 30 * 60_000;
export const SEAT_RESERVATION_TTL_MS = 120_000;
export const DEFAULT_RAID_TTL_MS = 6 * 60 * 60_000;
export const MAX_RAID_TTL_MS = 24 * 60 * 60_000;
export const DEFAULT_TOURNAMENT_TTL_MS = 6 * 60 * 60_000;
export const DEFAULT_GAUNTLET_DEFENDER_TTL_MS = 30 * 24 * 60 * 60_000;
export const DEFAULT_GAUNTLET_RUN_TTL_MS = 6 * 60 * 60_000;
export const MAX_RAID_HP = 10_000_000;
export const MAX_RAID_DAMAGE_PER_REPORT = 50_000;

const PROTOCOL_RE = /^[a-z0-9][a-z0-9_.-]{0,31}$/;
const EXTENSIBLE_MODE_RE = /^[a-z0-9][a-z0-9_-]{1,31}$/;
const ARENA_RE = /^[a-z0-9][a-z0-9_-]{0,31}$/;
const GAME_VERSION_RE = /^[A-Za-z0-9][A-Za-z0-9._+-]{0,31}$/;
const CONTENT_HASH_RE = /^(?:vanilla|modded:[0-9a-f]{8,64})$/;
const CUSTOM_CLASS_NAME_RE = /^[A-Za-z0-9][A-Za-z0-9 _-]{0,31}$/;
const VANILLA_CLASS_NAMES = new Set<string>([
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
const ROOM_CODE_RE = /^[ABCDEFGHJKLMNPQRSTUVWXYZ23456789]{4}$/;
const MSG_TYPE_RE = /^[!-~]{1,128}$/;
const BASE64_RE = /^[A-Za-z0-9+/_-]*={0,2}$/;
const HEX_RE = /^(?:[0-9a-fA-F]{2})*$/;

const MODTHEMEW_MODE_SET = new Set<string>(MODTHEMEW_MODES);
const utf8Encoder = new TextEncoder();
const utf8Decoder = new TextDecoder("utf-8", { fatal: true });

export type ValidationResult<T> =
  | { ok: true; value: T }
  | { ok: false; code: string; message: string; status?: number };

export interface PeerSummary {
  seat: number;
  playerName: string;
  host: boolean;
}

export interface RoomInitConfig {
  roomCode: string;
  protocol: string;
  mode: string;
  arena: string;
  hostName: string;
  gameVersion: string;
  contentHash?: string;
  customClasses?: string[];
  maxPlayers: number;
  isPublic: boolean;
  allowSpectators?: boolean;
  maxSpectators?: number;
  hostTokenHash: string;
  reservedSeats?: Array<{
    seat: number;
    tokenHash: string;
    playerName: string;
  }>;
}

export interface RoomStatusSnapshot {
  roomCode: string;
  status: "open" | "full" | "closed";
  protocol: string;
  mode: string;
  arena: string;
  hostName: string;
  gameVersion: string;
  contentHash: string;
  customClasses: string[];
  isPublic: boolean;
  allowSpectators: boolean;
  playerCount: number;
  connectedCount: number;
  maxPlayers: number;
  spectatorCount: number;
  maxSpectators: number;
  ageSeconds: number;
  createdAt: number;
  peers: PeerSummary[];
  wsPath: string;
  spectateWsPath: string;
}

export interface MatchmakeRequest {
  protocol: string;
  mode: string;
  arena: string;
  gameVersion: string;
  contentHash?: string;
  customClasses?: string[];
  playerName: string;
}

export type MatchmakeResponse =
  | {
      status: "queued";
      ticketId: string;
      protocol: string;
      mode: string;
      arena: string;
      gameVersion: string;
      contentHash: string;
      customClasses: string[];
      pollPath: string;
      cancelPath: string;
    }
  | {
      status: "matched";
      ticketId?: string;
      roomCode: string;
      protocol: string;
      mode: string;
      arena: string;
      gameVersion: string;
      contentHash: string;
      customClasses: string[];
      seat: number;
      host: boolean;
      token: string;
      hostToken?: string;
      wsPath: string;
    };

export interface CreateRoomRequest {
  protocol: string;
  mode: string;
  arena: string;
  hostName: string;
  maxPlayers: number;
  isPublic: boolean;
  allowSpectators?: boolean;
  maxSpectators?: number;
  gameVersion: string;
  contentHash?: string;
  customClasses?: string[];
}

export interface CreateRoomResponse {
  roomCode: string;
  seat: 1;
  host: true;
  protocol: string;
  mode: string;
  arena: string;
  hostName: string;
  maxPlayers: number;
  isPublic: boolean;
  allowSpectators: boolean;
  maxSpectators: number;
  gameVersion: string;
  contentHash: string;
  customClasses: string[];
  hostToken: string;
  token: string;
  wsPath: string;
  spectateWsPath: string;
}

export interface LobbyFilter {
  protocol?: string;
  mode?: string;
  gameVersion?: string;
  contentHash?: string;
}

export interface PublicLobbySummary {
  roomCode: string;
  protocol: string;
  mode: string;
  arena: string;
  hostName: string;
  gameVersion: string;
  contentHash: string;
  customClasses: string[];
  playerCount: number;
  maxPlayers: number;
  ageSeconds: number;
  createdAt: number;
  wsPath: string;
}

export type PayloadEncoding = "utf8" | "base64" | "hex";

export type ServerControlFrame =
  | {
      op: "welcome";
      roomCode: string;
      protocol: string;
      mode: string;
      arena: string;
      gameVersion: string;
      seat: number;
      role: "player" | "spectator";
      host: boolean;
      maxPlayers: number;
      spectatorCount: number;
      peers: PeerSummary[];
    }
  | {
      op: "peer_joined";
      roomCode: string;
      seat: number;
      playerName: string;
      host: boolean;
      peers: PeerSummary[];
    }
  | {
      op: "peer_left";
      roomCode: string;
      seat: number;
      playerName: string;
      hostSeat: number;
      reason: string;
      peers: PeerSummary[];
    }
  | {
      op: "spectator_joined";
      roomCode: string;
      playerName: string;
      spectatorCount: number;
    }
  | {
      op: "spectator_left";
      roomCode: string;
      playerName: string;
      spectatorCount: number;
    }
  | {
      op: "pong";
      ts?: number;
    }
  | {
      op: "relay";
      type: string;
      payload: string;
      isBinary: boolean;
      encoding?: PayloadEncoding;
      fromSeat: number;
      toSeat: number;
    }
  | {
      op: "error";
      code: string;
      message: string;
    };

// ── Shared-HP Raid Events (Slay-the-Spire Multiplayer Style) ─────────────────

export interface RaidPhaseDef {
  hpPct: number;
  name: string;
  modifier: string;
}

export interface RaidBuffEntry {
  id: string;
  type: string;
  label: string;
  fromPlayer: string;
  value: number;
  createdAt: number;
}

export interface RaidParticipantSummary {
  playerName: string;
  squadName: string;
  damageDealt: number;
  turnsReported: number;
  joinedAt: number;
  lastActiveAt: number;
}

export interface RaidFeedEvent {
  seq: number;
  kind: "created" | "joined" | "damage" | "phase_shift" | "buff" | "boss_defeated" | "closed";
  actor: string;
  summary: string;
  damage?: number;
  phaseIndex?: number;
  createdAt: number;
}

export interface RaidSnapshot {
  raidCode: string;
  bossName: string;
  bossPreset: string;
  protocol: string;
  arena: string;
  gameVersion: string;
  hostName: string;
  status: "active" | "defeated" | "closed";
  isPublic: boolean;
  maxHp: number;
  currentHp: number;
  totalDamage: number;
  hpPercent: number;
  phaseIndex: number;
  phaseName: string;
  activeModifier: string;
  enrageTurn: number;
  phases: RaidPhaseDef[];
  participantCount: number;
  participants: RaidParticipantSummary[];
  squadBuffs: RaidBuffEntry[];
  recentEvents: RaidFeedEvent[];
  defeatedBy?: string;
  createdAt: number;
  expiresAt: number;
}

export interface CreateRaidRequest {
  protocol: string;
  gameVersion: string;
  hostName: string;
  bossPreset: string;
  bossName: string;
  maxHp: number;
  arena: string;
  isPublic: boolean;
  enrageTurn: number;
  phases: RaidPhaseDef[];
  ttlMs: number;
}

export interface CreateRaidResponse {
  ok: true;
  raidCode: string;
  hostToken: string;
  raid: RaidSnapshot;
}

export interface RaidDamageRequest {
  playerName: string;
  squadName?: string;
  damage: number;
  turn?: number;
  catName?: string;
  abilityName?: string;
  buff?: {
    type: string;
    label: string;
    value: number;
  };
}

export interface RaidDamageResponse {
  ok: true;
  appliedDamage: number;
  phaseChanged: boolean;
  newPhaseIndex: number;
  newPhaseName: string;
  defeated: boolean;
  raid: RaidSnapshot;
}

export const RAID_BOSS_PRESETS: Readonly<
  Record<
    string,
    { bossName: string; maxHp: number; arena: string; enrageTurn: number; phases: RaidPhaseDef[] }
  >
> = {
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

// ── Online Tournament Brackets ───────────────────────────────────────────────

export interface TournamentEntrant {
  seed: number;
  playerName: string;
  teamName: string;
  joinedAt: number;
}

export interface TournamentMatch {
  matchId: number;
  round: number;
  slot: number;
  arena: string;
  seedA: number | null;
  seedB: number | null;
  teamA: string | null;
  teamB: string | null;
  roomCode: string | null;
  spectateWsPath: string | null;
  winnerSeed: number | null;
  winnerTeam: string | null;
  turns: number;
  reason: string | null;
  status: "waiting" | "pending" | "live" | "completed";
}

export interface TournamentSnapshot {
  tournamentCode: string;
  name: string;
  protocol: string;
  format: string;
  ruleset: string;
  gameVersion: string;
  hostName: string;
  status: "registration" | "in_progress" | "completed" | "closed";
  isPublic: boolean;
  maxEntrants: number;
  entrantCount: number;
  arenaPool: string[];
  entrants: TournamentEntrant[];
  matches: TournamentMatch[];
  championSeed: number | null;
  championTeam: string | null;
  createdAt: number;
  expiresAt: number;
}

export interface CreateTournamentRequest {
  name: string;
  protocol: string;
  format: string;
  ruleset: string;
  gameVersion: string;
  hostName: string;
  maxEntrants: number;
  arenaPool: string[];
  isPublic: boolean;
}

export interface CreateTournamentResponse {
  ok: true;
  tournamentCode: string;
  hostToken: string;
  tournament: TournamentSnapshot;
}

// ── Retired-Cat Prestige Gauntlet ("Elite Four" Async Defenders) ─────────────

export const GAUNTLET_TIERS = ["standard", "veteran", "prestige"] as const;
export type GauntletTier = (typeof GAUNTLET_TIERS)[number];

export interface GauntletCatSummary {
  name: string;
  collar: string;
  level: number;
  totalStats: number;
  prestigeRank: number;
  blobHex?: string;
}

export interface GauntletDefenderSnapshot {
  defenderCode: string;
  ownerName: string;
  squadName: string;
  protocol: string;
  gameVersion: string;
  contentHash: string;
  customClasses: string[];
  tier: GauntletTier;
  catCount: number;
  totalStatsSum: number;
  maxCatLevel: number;
  cats: GauntletCatSummary[];
  wins: number;
  losses: number;
  rating: number;
  liveDefenseRoom: string | null;
  createdAt: number;
  updatedAt: number;
  expiresAt: number;
}

export interface UploadGauntletDefenderRequest {
  protocol: string;
  gameVersion: string;
  contentHash?: string;
  customClasses?: string[];
  ownerName: string;
  squadName: string;
  cats: GauntletCatSummary[];
  tier?: GauntletTier;
}

export interface UploadGauntletDefenderResponse {
  ok: true;
  defenderCode: string;
  ownerToken: string;
  tier: GauntletTier;
  contentHash: string;
  customClasses: string[];
  defender: GauntletDefenderSnapshot;
}

export interface GauntletStageSummary {
  stage: number;
  role: "elite" | "champion";
  arena: string;
  defenderCode: string;
  ownerName: string;
  squadName: string;
  tier: GauntletTier;
  rating: number;
  liveDefenseRoom: string | null;
  cats: GauntletCatSummary[];
  status: "pending" | "won" | "lost";
}

export interface GauntletRunSnapshot {
  runId: string;
  challengerName: string;
  protocol: string;
  gameVersion: string;
  tier: GauntletTier;
  currentStage: number;
  totalStages: number;
  status: "active" | "cleared" | "failed";
  stages: GauntletStageSummary[];
  createdAt: number;
  expiresAt: number;
}

export function validateContentHash(input: unknown): ValidationResult<string> {
  if (input === undefined || input === null || input === "") {
    return { ok: true, value: DEFAULT_CONTENT_HASH };
  }
  if (typeof input !== "string") {
    return {
      ok: false,
      code: "INVALID_CONTENT_HASH",
      message: "contentHash must be 'vanilla' or 'modded:<hex>'",
    };
  }
  const normalized = input.trim().toLowerCase();
  if (normalized.length === 0) {
    return { ok: true, value: DEFAULT_CONTENT_HASH };
  }
  if (!CONTENT_HASH_RE.test(normalized)) {
    return {
      ok: false,
      code: "INVALID_CONTENT_HASH",
      message: "contentHash must be 'vanilla' or 'modded:<8..64 lowercase hex>'",
    };
  }
  return { ok: true, value: normalized };
}

export function validateCustomClasses(input: unknown): ValidationResult<string[]> {
  if (input === undefined || input === null) {
    return { ok: true, value: [] };
  }
  if (typeof input === "object" && !Array.isArray(input) && Object.keys(input as Record<string, unknown>).length === 0) {
    return { ok: true, value: [] };
  }
  if (!Array.isArray(input)) {
    return {
      ok: false,
      code: "INVALID_CUSTOM_CLASSES",
      message: "customClasses must be an array of strings",
    };
  }
  if (input.length > MAX_CUSTOM_CLASSES) {
    return {
      ok: false,
      code: "INVALID_CUSTOM_CLASSES",
      message: `customClasses supports at most ${MAX_CUSTOM_CLASSES} entries`,
    };
  }
  const seen = new Map<string, string>();
  for (const item of input) {
    if (typeof item !== "string") {
      return {
        ok: false,
        code: "INVALID_CUSTOM_CLASSES",
        message: "Each customClasses entry must be a string",
      };
    }
    const trimmed = item.trim();
    if (!trimmed) continue;
    if (!CUSTOM_CLASS_NAME_RE.test(trimmed)) {
      return {
        ok: false,
        code: "INVALID_CUSTOM_CLASSES",
        message: `Invalid custom class identifier '${trimmed}'`,
      };
    }
    const low = trimmed.toLowerCase();
    if (!VANILLA_CLASS_NAMES.has(low) && !seen.has(low)) {
      seen.set(low, trimmed);
    }
  }
  const out = [...seen.values()].sort((a, b) => a.toLowerCase().localeCompare(b.toLowerCase()));
  return { ok: true, value: out };
}

export async function computeContentHashFromClasses(
  customClasses: readonly string[],
): Promise<string> {
  const norm = [
    ...new Set(
      customClasses
        .map((c) => c.trim().toLowerCase())
        .filter((c) => c.length > 0 && !VANILLA_CLASS_NAMES.has(c)),
    ),
  ].sort();
  if (norm.length === 0) return DEFAULT_CONTENT_HASH;
  const digest = await sha256Hex(norm.join(","));
  return `modded:${digest.slice(0, 12)}`;
}

export function extractCustomClassesFromCats(cats: readonly GauntletCatSummary[]): string[] {
  const seen = new Map<string, string>();
  for (const c of cats) {
    const col = (c.collar ?? "").trim();
    if (!col) continue;
    const low = col.toLowerCase();
    if (!VANILLA_CLASS_NAMES.has(low) && !seen.has(low)) {
      seen.set(low, col);
    }
  }
  return [...seen.values()].sort((a, b) => a.toLowerCase().localeCompare(b.toLowerCase()));
}

export function computeGauntletTier(cats: readonly GauntletCatSummary[]): GauntletTier {
  if (cats.length === 0) return "standard";
  let statsSum = 0;
  let maxLevel = 1;
  let maxPrestige = 0;
  for (const c of cats) {
    statsSum += Math.max(0, c.totalStats);
    if (c.level > maxLevel) maxLevel = c.level;
    if (c.prestigeRank > maxPrestige) maxPrestige = c.prestigeRank;
  }
  const avgStats = statsSum / cats.length;
  if (maxPrestige > 0 || avgStats > 80 || maxLevel > 12) return "prestige";
  if (avgStats > 55 || maxLevel > 6) return "veteran";
  return "standard";
}

export function validateGauntletTier(input: unknown): ValidationResult<GauntletTier> {
  if (typeof input !== "string") {
    return {
      ok: false,
      code: "INVALID_GAUNTLET_TIER",
      message: "tier must be 'standard', 'veteran', or 'prestige'",
    };
  }
  const norm = input.trim().toLowerCase();
  if (norm === "standard" || norm === "veteran" || norm === "prestige") {
    return { ok: true, value: norm };
  }
  return {
    ok: false,
    code: "INVALID_GAUNTLET_TIER",
    message: "tier must be 'standard', 'veteran', or 'prestige'",
  };
}

export function extractOwnerTokenFromRequest(
  body: Record<string, unknown>,
  authHeader: string | null | undefined,
): ValidationResult<string> {
  const rawToken = body["ownerToken"] ?? body["hostToken"];
  let bodyToken: string | null = null;
  if (rawToken !== undefined && rawToken !== null) {
    if (typeof rawToken !== "string") {
      return {
        ok: false,
        status: 400,
        code: "INVALID_OWNER_TOKEN",
        message: "ownerToken must be a string",
      };
    }
    const trimmed = rawToken.trim();
    if (trimmed.length > 0) bodyToken = trimmed;
  }
  const bearer = extractBearerToken(authHeader);
  if (!bodyToken && !bearer) {
    return {
      ok: false,
      status: 401,
      code: "OWNER_TOKEN_REQUIRED",
      message: "ownerToken (or Authorization: Bearer) is required",
    };
  }
  if (bodyToken && bearer && bodyToken !== bearer) {
    return {
      ok: false,
      status: 403,
      code: "INVALID_OWNER_TOKEN",
      message: "Conflicting ownerToken credentials supplied",
    };
  }
  return { ok: true, value: (bodyToken ?? bearer)! };
}

export type ParsedClientFrame =
  | { op: "ping"; ts?: number }
  | {
      op: "relay";
      type: string;
      payload: string;
      isBinary: boolean;
      encoding?: PayloadEncoding;
      toSeat: number;
      payloadBytes: number;
    };

export const CORS_HEADERS: Readonly<Record<string, string>> = {
  "Access-Control-Allow-Origin": "*",
  "Access-Control-Allow-Methods": "GET, POST, DELETE, OPTIONS",
  "Access-Control-Allow-Headers": "Content-Type, Authorization, X-Matchmaker-Protocol",
  "Access-Control-Expose-Headers":
    "Retry-After, X-RateLimit-Limit, X-RateLimit-Remaining, X-RateLimit-Reset",
  "Access-Control-Max-Age": "86400",
};

export function jsonResponse(
  body: unknown,
  status = 200,
  extraHeaders?: Record<string, string>,
): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: {
      "Content-Type": "application/json; charset=utf-8",
      "Cache-Control": "no-store",
      ...CORS_HEADERS,
      ...(extraHeaders ?? {}),
    },
  });
}

export function errorResponse(
  status: number,
  code: string,
  message: string,
  extraHeaders?: Record<string, string>,
  extraErrorFields?: Record<string, unknown>,
): Response {
  return jsonResponse(
    {
      ok: false,
      error: {
        code,
        message,
        ...(extraErrorFields ?? {}),
      },
    },
    status,
    extraHeaders,
  );
}

export function rateLimitHeaders(rl: HttpRateLimitResult): Record<string, string> {
  const headers: Record<string, string> = {
    "X-RateLimit-Limit": String(rl.limit),
    "X-RateLimit-Remaining": String(rl.remaining),
    "X-RateLimit-Reset": String(Math.ceil(rl.resetAt / 1000)),
  };
  if (!rl.allowed) {
    headers["Retry-After"] = String(rl.retryAfterSeconds);
  }
  return headers;
}

export function rateLimitedResponse(routeLabel: string, rl: HttpRateLimitResult): Response {
  return errorResponse(
    429,
    "RATE_LIMITED",
    `Rate limit exceeded for ${routeLabel}; retry after ${rl.retryAfterSeconds}s`,
    rateLimitHeaders(rl),
    { retryAfter: rl.retryAfterSeconds },
  );
}

export function extractBearerToken(authHeader: string | null | undefined): string | null {
  if (!authHeader) {
    return null;
  }
  const match = /^Bearer\s+(\S+)$/i.exec(authHeader.trim());
  return match ? match[1]! : null;
}

export function extractHostTokenFromRequest(
  body: Record<string, unknown>,
  authHeader: string | null | undefined,
): ValidationResult<string> {
  const rawBodyToken = body["hostToken"];
  let bodyToken: string | null = null;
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
    if (trimmed.length > 0) {
      bodyToken = trimmed;
    }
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

  return { ok: true, value: (bodyToken ?? bearerToken)! };
}

export function logInfo(event: string, fields: Record<string, unknown> = {}): void {
  console.log(JSON.stringify({ level: "info", service: SERVICE_NAME, event, ...fields }));
}

export function logError(event: string, fields: Record<string, unknown> = {}): void {
  console.error(JSON.stringify({ level: "error", service: SERVICE_NAME, event, ...fields }));
}

export function utf8ByteLength(value: string): number {
  return utf8Encoder.encode(value).byteLength;
}

export function validateProtocol(input: unknown): ValidationResult<string> {
  if (input === undefined || input === null || input === "") {
    return { ok: true, value: DEFAULT_PROTOCOL };
  }
  if (typeof input !== "string") {
    return { ok: false, code: "INVALID_PROTOCOL", message: "protocol must be a string" };
  }
  const normalized = input.trim().toLowerCase();
  if (normalized.length === 0) {
    return { ok: true, value: DEFAULT_PROTOCOL };
  }
  if (!PROTOCOL_RE.test(normalized)) {
    return {
      ok: false,
      code: "INVALID_PROTOCOL",
      message: "protocol must match /^[a-z0-9][a-z0-9_.-]{0,31}$/",
    };
  }
  return { ok: true, value: normalized };
}

export function validateMode(
  input: unknown,
  protocol: string = DEFAULT_PROTOCOL,
): ValidationResult<string> {
  if (input === undefined || input === null || input === "") {
    return { ok: true, value: DEFAULT_MODE };
  }
  if (typeof input !== "string") {
    return { ok: false, code: "INVALID_MODE", message: "mode must be a string" };
  }
  const normalized = input.trim().toLowerCase();
  if (normalized.length === 0) {
    return { ok: true, value: DEFAULT_MODE };
  }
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
    return {
      ok: false,
      code: "INVALID_MODE",
      message: "mode must match /^[a-z0-9][a-z0-9_-]{1,31}$/",
    };
  }
  return { ok: true, value: normalized };
}

export function defaultMaxPlayersForMode(mode: string): number {
  if (mode === "coop_4p" || mode.endsWith("_4p") || mode.endsWith("_4v4") && mode !== "tournament_4v4") {
    return 4;
  }
  return 2;
}

export function validateMaxPlayers(input: unknown, mode: string): ValidationResult<number> {
  if (input === undefined || input === null) {
    return { ok: true, value: defaultMaxPlayersForMode(mode) };
  }
  if (typeof input !== "number" || !Number.isInteger(input) || input < MIN_PLAYERS || input > MAX_PLAYERS) {
    return {
      ok: false,
      code: "INVALID_MAX_PLAYERS",
      message: `maxPlayers must be an integer between ${MIN_PLAYERS} and ${MAX_PLAYERS}`,
    };
  }
  return { ok: true, value: input };
}

export function validateMaxSpectators(input: unknown): ValidationResult<number> {
  if (input === undefined || input === null) {
    return { ok: true, value: DEFAULT_MAX_SPECTATORS };
  }
  if (
    typeof input !== "number" ||
    !Number.isInteger(input) ||
    input < 0 ||
    input > MAX_SPECTATORS_CAP
  ) {
    return {
      ok: false,
      code: "INVALID_MAX_SPECTATORS",
      message: `maxSpectators must be an integer between 0 and ${MAX_SPECTATORS_CAP}`,
    };
  }
  return { ok: true, value: input };
}

export function validateLabelString(
  input: unknown,
  field: string,
  fallback: string,
  maxLen = 48,
): ValidationResult<string> {
  if (input === undefined || input === null || input === "") {
    return { ok: true, value: fallback };
  }
  if (typeof input !== "string") {
    return { ok: false, code: `INVALID_${field.toUpperCase()}`, message: `${field} must be a string` };
  }
  const trimmed = input.trim();
  if (trimmed.length === 0) {
    return { ok: true, value: fallback };
  }
  if (trimmed.length > maxLen) {
    return {
      ok: false,
      code: `INVALID_${field.toUpperCase()}`,
      message: `${field} cannot exceed ${maxLen} characters`,
    };
  }
  for (let i = 0; i < trimmed.length; i++) {
    const c = trimmed.charCodeAt(i);
    if (c < 0x20 || c === 0x7f) {
      return {
        ok: false,
        code: `INVALID_${field.toUpperCase()}`,
        message: `${field} contains disallowed control characters`,
      };
    }
  }
  return { ok: true, value: trimmed };
}

export function validateTournamentMaxEntrants(input: unknown): ValidationResult<number> {
  if (input === undefined || input === null) {
    return { ok: true, value: 4 };
  }
  if (input !== 2 && input !== 4 && input !== 8 && input !== 16) {
    return {
      ok: false,
      code: "INVALID_MAX_ENTRANTS",
      message: "maxEntrants must be 2, 4, 8, or 16",
    };
  }
  return { ok: true, value: input };
}

export function resolveRaidPhase(
  currentHp: number,
  maxHp: number,
  phases: readonly RaidPhaseDef[],
): { index: number; phase: RaidPhaseDef } {
  const safePhases: readonly RaidPhaseDef[] =
    phases.length > 0 ? phases : [{ hpPct: 100, name: "Awakening", modifier: "none" }];
  const hpPct = maxHp > 0 ? (Math.max(0, currentHp) * 100) / maxHp : 0;
  let chosenIdx = 0;
  for (let i = 0; i < safePhases.length; i++) {
    const p = safePhases[i]!;
    if (hpPct <= p.hpPct) {
      chosenIdx = i;
    }
  }
  return { index: chosenIdx, phase: safePhases[chosenIdx]! };
}

export function buildSpectateWsPath(roomCode: string, playerName: string): string {
  const params = new URLSearchParams();
  params.set("player", playerName);
  params.set("role", "spectator");
  return `/ws/room/${roomCode}?${params.toString()}`;
}

export function validateArena(input: unknown): ValidationResult<string> {
  if (input === undefined || input === null || input === "") {
    return { ok: true, value: DEFAULT_ARENA };
  }
  if (typeof input !== "string") {
    return { ok: false, code: "INVALID_ARENA", message: "arena must be a string" };
  }
  const normalized = input.trim().toLowerCase();
  if (normalized.length === 0) {
    return { ok: true, value: DEFAULT_ARENA };
  }
  if (!ARENA_RE.test(normalized)) {
    return {
      ok: false,
      code: "INVALID_ARENA",
      message: "arena must match /^[a-z0-9][a-z0-9_-]{0,31}$/",
    };
  }
  return { ok: true, value: normalized };
}

export function normalizeGameVersion(input: unknown): ValidationResult<string> {
  if (input === undefined || input === null || input === "") {
    return { ok: true, value: DEFAULT_GAME_VERSION };
  }
  if (typeof input !== "string") {
    return { ok: false, code: "INVALID_GAME_VERSION", message: "gameVersion must be a string" };
  }
  const trimmed = input.trim();
  if (trimmed.length === 0) {
    return { ok: true, value: DEFAULT_GAME_VERSION };
  }
  if (!GAME_VERSION_RE.test(trimmed)) {
    return {
      ok: false,
      code: "INVALID_GAME_VERSION",
      message: "gameVersion must match /^[A-Za-z0-9][A-Za-z0-9._+-]{0,31}$/",
    };
  }
  const lower = trimmed.toLowerCase();
  const canonical = /^[0-9]/.test(lower) ? `v${lower}` : lower;
  return { ok: true, value: canonical };
}

export function validatePlayerName(input: unknown, fallback = "Player"): ValidationResult<string> {
  if (input === undefined || input === null || input === "") {
    return { ok: true, value: fallback };
  }
  if (typeof input !== "string") {
    return { ok: false, code: "INVALID_PLAYER_NAME", message: "playerName must be a string" };
  }
  const trimmed = input.trim();
  if (trimmed.length === 0) {
    return { ok: true, value: fallback };
  }
  if (trimmed.length > 32) {
    return {
      ok: false,
      code: "INVALID_PLAYER_NAME",
      message: "playerName cannot exceed 32 characters",
    };
  }
  for (let i = 0; i < trimmed.length; i++) {
    const code = trimmed.charCodeAt(i);
    if (code < 0x20 || code === 0x7f) {
      return {
        ok: false,
        code: "INVALID_PLAYER_NAME",
        message: "playerName contains disallowed control characters",
      };
    }
  }
  return { ok: true, value: trimmed };
}

export function validateRoomCode(input: unknown): ValidationResult<string> {
  if (typeof input !== "string") {
    return {
      ok: false,
      code: "INVALID_ROOM_CODE",
      message: "roomCode must be a 4-character unambiguous code (excluding 0/O/1/I)",
    };
  }
  const normalized = input.trim().toUpperCase();
  if (!ROOM_CODE_RE.test(normalized)) {
    return {
      ok: false,
      code: "INVALID_ROOM_CODE",
      message: "roomCode must be 4 characters from ABCDEFGHJKLMNPQRSTUVWXYZ23456789 (excluding 0/O/1/I)",
    };
  }
  return { ok: true, value: normalized };
}

export function validateSeat(
  input: unknown,
  maxPlayers: number,
  allowZero = false,
): ValidationResult<number> {
  const minSeat = allowZero ? 0 : 1;
  const parsed = typeof input === "string" && input.trim() !== "" ? Number(input) : input;
  if (typeof parsed !== "number" || !Number.isInteger(parsed) || parsed < minSeat || parsed > maxPlayers) {
    return {
      ok: false,
      code: "INVALID_SEAT",
      message: `seat must be an integer between ${minSeat} and ${maxPlayers}`,
    };
  }
  return { ok: true, value: parsed };
}

export function validateMessageType(input: unknown): ValidationResult<string> {
  if (typeof input !== "string" || !MSG_TYPE_RE.test(input)) {
    return {
      ok: false,
      code: "INVALID_MESSAGE_TYPE",
      message: `relay type must be 1..${MAX_MSG_TYPE_BYTES} printable ASCII characters`,
    };
  }
  if (utf8ByteLength(input) > MAX_MSG_TYPE_BYTES) {
    return {
      ok: false,
      code: "INVALID_MESSAGE_TYPE",
      message: `relay type exceeds ${MAX_MSG_TYPE_BYTES} bytes`,
    };
  }
  return { ok: true, value: input };
}

export function generateRoomCode(): string {
  const bytes = new Uint8Array(ROOM_CODE_LENGTH);
  crypto.getRandomValues(bytes);
  let out = "";
  for (let i = 0; i < ROOM_CODE_LENGTH; i++) {
    const idx = (bytes[i] ?? 0) & 0x1f;
    out += ROOM_CODE_ALPHABET[idx];
  }
  return out;
}

export function generateSecureToken(byteLength = 24): string {
  const bytes = new Uint8Array(byteLength);
  crypto.getRandomValues(bytes);
  let hex = "";
  for (let i = 0; i < bytes.length; i++) {
    hex += (bytes[i] ?? 0).toString(16).padStart(2, "0");
  }
  return hex;
}

export async function sha256Hex(value: string): Promise<string> {
  const digest = await crypto.subtle.digest("SHA-256", utf8Encoder.encode(value));
  const bytes = new Uint8Array(digest);
  let hex = "";
  for (let i = 0; i < bytes.length; i++) {
    hex += (bytes[i] ?? 0).toString(16).padStart(2, "0");
  }
  return hex;
}

export async function verifyTokenHash(providedToken: string, expectedSha256Hex: string): Promise<boolean> {
  const providedShaHex = await sha256Hex(providedToken);
  const [leftDigest, rightDigest] = await Promise.all([
    crypto.subtle.digest("SHA-256", utf8Encoder.encode(providedShaHex)),
    crypto.subtle.digest("SHA-256", utf8Encoder.encode(expectedSha256Hex)),
  ]);
  return timingSafeEqual(new Uint8Array(leftDigest), new Uint8Array(rightDigest));
}

export function buildWsPath(
  roomCode: string,
  playerName: string,
  seat?: number,
  token?: string,
): string {
  const params = new URLSearchParams();
  params.set("player", playerName);
  if (seat !== undefined) {
    params.set("seat", String(seat));
  }
  if (token !== undefined && token.length > 0) {
    params.set("token", token);
  }
  return `/ws/room/${roomCode}?${params.toString()}`;
}

export async function readBoundedJson<T = Record<string, unknown>>(
  request: Request,
  maxBytes = MAX_HTTP_BODY_BYTES,
): Promise<ValidationResult<T>> {
  return readBoundedJsonInternal<T>(request, maxBytes, false);
}

export async function readOptionalBoundedJson<T = Record<string, unknown>>(
  request: Request,
  maxBytes = MAX_HTTP_BODY_BYTES,
): Promise<ValidationResult<T>> {
  return readBoundedJsonInternal<T>(request, maxBytes, true);
}

async function readBoundedJsonInternal<T = Record<string, unknown>>(
  request: Request,
  maxBytes: number,
  allowEmpty: boolean,
): Promise<ValidationResult<T>> {
  const contentLengthHeader = request.headers.get("Content-Length");
  if (contentLengthHeader !== null) {
    const declaredLen = Number(contentLengthHeader);
    if (Number.isFinite(declaredLen) && declaredLen > maxBytes) {
      return {
        ok: false,
        code: "PAYLOAD_TOO_LARGE",
        message: `HTTP body exceeds ${maxBytes} byte limit`,
        status: 413,
      };
    }
    if (allowEmpty && Number.isFinite(declaredLen) && declaredLen === 0) {
      return { ok: true, value: {} as T };
    }
  }

  if (!request.body) {
    if (allowEmpty) {
      return { ok: true, value: {} as T };
    }
    return {
      ok: false,
      code: "EMPTY_BODY",
      message: "Expected a JSON request body",
      status: 400,
    };
  }

  const reader = request.body.getReader();
  const chunks: Uint8Array[] = [];
  let total = 0;

  try {
    while (true) {
      const { done, value } = await reader.read();
      if (done) {
        break;
      }
      if (value) {
        total += value.byteLength;
        if (total > maxBytes) {
          await reader.cancel("Body exceeded maxBytes");
          return {
            ok: false,
            code: "PAYLOAD_TOO_LARGE",
            message: `HTTP body exceeds ${maxBytes} byte limit`,
            status: 413,
          };
        }
        chunks.push(value);
      }
    }
  } finally {
    reader.releaseLock();
  }

  if (total === 0) {
    if (allowEmpty) {
      return { ok: true, value: {} as T };
    }
    return {
      ok: false,
      code: "EMPTY_BODY",
      message: "Expected a non-empty JSON request body",
      status: 400,
    };
  }

  const combined = new Uint8Array(total);
  let offset = 0;
  for (const chunk of chunks) {
    combined.set(chunk, offset);
    offset += chunk.byteLength;
  }

  let text: string;
  try {
    text = utf8Decoder.decode(combined);
  } catch {
    return {
      ok: false,
      code: "INVALID_UTF8",
      message: "Request body is not valid UTF-8",
      status: 400,
    };
  }

  if (allowEmpty && text.trim().length === 0) {
    return { ok: true, value: {} as T };
  }

  try {
    const parsed = JSON.parse(text) as unknown;
    if (typeof parsed !== "object" || parsed === null || Array.isArray(parsed)) {
      return {
        ok: false,
        code: "INVALID_JSON_OBJECT",
        message: "Expected a JSON object body",
        status: 400,
      };
    }
    return { ok: true, value: parsed as T };
  } catch {
    return {
      ok: false,
      code: "INVALID_JSON",
      message: "Malformed JSON request body",
      status: 400,
    };
  }
}

export function measureRelayPayloadBytes(
  payload: string,
  isBinary: boolean,
  encoding?: PayloadEncoding,
): ValidationResult<number> {
  if (!isBinary) {
    const bytes = utf8ByteLength(payload);
    if (bytes > MAX_WS_PAYLOAD_BYTES) {
      return {
        ok: false,
        code: "PAYLOAD_TOO_LARGE",
        message: `Payload size (${bytes} B) exceeds ${MAX_WS_PAYLOAD_BYTES} B limit`,
      };
    }
    return { ok: true, value: bytes };
  }

  if (encoding === "hex") {
    if (!HEX_RE.test(payload)) {
      return {
        ok: false,
        code: "INVALID_BINARY_ENCODING",
        message: "Binary payload declared encoding='hex' but contains non-hex characters",
      };
    }
    const bytes = payload.length / 2;
    if (bytes > MAX_WS_PAYLOAD_BYTES) {
      return {
        ok: false,
        code: "PAYLOAD_TOO_LARGE",
        message: `Binary hex payload (${bytes} B) exceeds ${MAX_WS_PAYLOAD_BYTES} B limit`,
      };
    }
    return { ok: true, value: bytes };
  }

  if (encoding === "base64") {
    if (payload.length % 4 !== 0 || !BASE64_RE.test(payload)) {
      return {
        ok: false,
        code: "INVALID_BINARY_ENCODING",
        message: "Binary payload declared encoding='base64' but is not valid base64",
      };
    }
    const padding = payload.endsWith("==") ? 2 : payload.endsWith("=") ? 1 : 0;
    const bytes = (payload.length * 3) / 4 - padding;
    if (bytes > MAX_WS_PAYLOAD_BYTES) {
      return {
        ok: false,
        code: "PAYLOAD_TOO_LARGE",
        message: `Binary base64 payload (${bytes} B) exceeds ${MAX_WS_PAYLOAD_BYTES} B limit`,
      };
    }
    return { ok: true, value: bytes };
  }

  // Auto-detect base64 vs hex vs raw string when encoding is omitted
  if (payload.length > 0 && payload.length % 4 === 0 && BASE64_RE.test(payload)) {
    const padding = payload.endsWith("==") ? 2 : payload.endsWith("=") ? 1 : 0;
    const bytes = (payload.length * 3) / 4 - padding;
    if (bytes > MAX_WS_PAYLOAD_BYTES) {
      return {
        ok: false,
        code: "PAYLOAD_TOO_LARGE",
        message: `Binary payload (${bytes} B) exceeds ${MAX_WS_PAYLOAD_BYTES} B limit`,
      };
    }
    return { ok: true, value: bytes };
  }

  if (payload.length > 0 && HEX_RE.test(payload)) {
    const bytes = payload.length / 2;
    if (bytes > MAX_WS_PAYLOAD_BYTES) {
      return {
        ok: false,
        code: "PAYLOAD_TOO_LARGE",
        message: `Binary payload (${bytes} B) exceeds ${MAX_WS_PAYLOAD_BYTES} B limit`,
      };
    }
    return { ok: true, value: bytes };
  }

  const rawBytes = utf8ByteLength(payload);
  if (rawBytes > MAX_WS_PAYLOAD_BYTES) {
    return {
      ok: false,
      code: "PAYLOAD_TOO_LARGE",
      message: `Payload size (${rawBytes} B) exceeds ${MAX_WS_PAYLOAD_BYTES} B limit`,
    };
  }
  return { ok: true, value: rawBytes };
}

export function parseClientWebSocketMessage(
  rawMessage: string | ArrayBuffer,
  maxPlayers: number,
): ValidationResult<ParsedClientFrame> {
  if (typeof rawMessage === "string") {
    const wireBytes = utf8ByteLength(rawMessage);
    if (wireBytes > MAX_WS_WIRE_BYTES) {
      return {
        ok: false,
        code: "FRAME_TOO_LARGE",
        message: `WebSocket frame (${wireBytes} B) exceeds ${MAX_WS_WIRE_BYTES} B envelope cap`,
      };
    }
    return parseJsonClientFrame(rawMessage, maxPlayers);
  }

  const bytes = new Uint8Array(rawMessage);
  if (bytes.byteLength > MAX_WS_PAYLOAD_BYTES) {
    return {
      ok: false,
      code: "FRAME_TOO_LARGE",
      message: `Binary WebSocket frame (${bytes.byteLength} B) exceeds ${MAX_WS_PAYLOAD_BYTES} B limit`,
    };
  }
  if (bytes.byteLength === 0) {
    return {
      ok: false,
      code: "EMPTY_FRAME",
      message: "Empty WebSocket frame",
    };
  }

  // Support clients that send JSON text frames using the binary WebSocket opcode
  if (bytes[0] === 0x7b) {
    try {
      const asText = utf8Decoder.decode(bytes);
      return parseJsonClientFrame(asText, maxPlayers);
    } catch {
      // Not UTF-8 JSON; fall through to binary frame handling
    }
  }

  // Support VsTransport.BuildWireFrame: [uint32LE totalLen][uint16LE typeLen][utf8 msgType][byte[] payload]
  if (bytes.byteLength >= 7) {
    const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
    const totalLen = view.getUint32(0, true);
    const typeLen = view.getUint16(4, true);
    if (
      totalLen === bytes.byteLength - 4 &&
      typeLen >= 1 &&
      typeLen <= MAX_MSG_TYPE_BYTES &&
      6 + typeLen <= bytes.byteLength
    ) {
      try {
        const msgType = utf8Decoder.decode(bytes.subarray(6, 6 + typeLen));
        const typeValid = validateMessageType(msgType);
        if (typeValid.ok) {
          const payloadSlice = bytes.subarray(6 + typeLen);
          return {
            ok: true,
            value: {
              op: "relay",
              type: typeValid.value,
              payload: Buffer.from(payloadSlice).toString("base64"),
              isBinary: true,
              encoding: "base64",
              toSeat: 0,
              payloadBytes: payloadSlice.byteLength,
            },
          };
        }
      } catch {
        // Fall through to generic binary relay
      }
    }
  }

  return {
    ok: true,
    value: {
      op: "relay",
      type: "MTM_BINARY",
      payload: Buffer.from(bytes).toString("base64"),
      isBinary: true,
      encoding: "base64",
      toSeat: 0,
      payloadBytes: bytes.byteLength,
    },
  };
}

function parseJsonClientFrame(
  jsonText: string,
  maxPlayers: number,
): ValidationResult<ParsedClientFrame> {
  let obj: unknown;
  try {
    obj = JSON.parse(jsonText);
  } catch {
    return {
      ok: false,
      code: "INVALID_JSON",
      message: "WebSocket text frame must be valid JSON",
    };
  }

  if (typeof obj !== "object" || obj === null || Array.isArray(obj)) {
    return {
      ok: false,
      code: "INVALID_FRAME",
      message: "WebSocket JSON frame must be an object",
    };
  }

  const record = obj as Record<string, unknown>;
  const op = record["op"];

  if (op === "ping") {
    const ts = typeof record["ts"] === "number" && Number.isFinite(record["ts"]) ? record["ts"] : undefined;
    return { ok: true, value: { op: "ping", ts } };
  }

  if (op !== "relay") {
    return {
      ok: false,
      code: "UNSUPPORTED_OP",
      message: "Supported client frame ops are 'ping' and 'relay'",
    };
  }

  const typeRes = validateMessageType(record["type"]);
  if (!typeRes.ok) {
    return typeRes;
  }

  const payload = record["payload"];
  if (typeof payload !== "string") {
    return {
      ok: false,
      code: "INVALID_PAYLOAD",
      message: "relay payload must be a string (UTF-8 text, base64, or hex)",
    };
  }

  const isBinaryRaw = record["isBinary"];
  if (isBinaryRaw !== undefined && typeof isBinaryRaw !== "boolean") {
    return {
      ok: false,
      code: "INVALID_IS_BINARY",
      message: "relay isBinary must be a boolean when provided",
    };
  }
  const isBinary = isBinaryRaw === true;

  const encodingRaw = record["encoding"];
  let encoding: PayloadEncoding | undefined;
  if (encodingRaw !== undefined) {
    if (encodingRaw !== "utf8" && encodingRaw !== "base64" && encodingRaw !== "hex") {
      return {
        ok: false,
        code: "INVALID_ENCODING",
        message: "relay encoding must be 'utf8', 'base64', or 'hex'",
      };
    }
    encoding = encodingRaw;
  }

  const toSeatRaw = record["toSeat"] ?? 0;
  const toSeatRes = validateSeat(toSeatRaw, maxPlayers, true);
  if (!toSeatRes.ok) {
    return {
      ok: false,
      code: "INVALID_TARGET_SEAT",
      message: `toSeat must be 0 (broadcast) or 1..${maxPlayers}`,
    };
  }

  const sizeRes = measureRelayPayloadBytes(payload, isBinary, encoding);
  if (!sizeRes.ok) {
    return sizeRes;
  }

  return {
    ok: true,
    value: {
      op: "relay",
      type: typeRes.value,
      payload,
      isBinary,
      encoding,
      toSeat: toSeatRes.value,
      payloadBytes: sizeRes.value,
    },
  };
}
