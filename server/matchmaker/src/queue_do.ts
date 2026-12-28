import { DurableObject } from "cloudflare:workers";
import {
  ACTIVE_ROOM_IDLE_TTL_MS,
  DEFAULT_CONTENT_HASH,
  DEFAULT_GAUNTLET_DEFENDER_TTL_MS,
  DEFAULT_GAUNTLET_RUN_TTL_MS,
  DEFAULT_MAX_SPECTATORS,
  DEFAULT_TOURNAMENT_TTL_MS,
  HTTP_RATE_LIMITS,
  QUEUE_TICKET_TTL_MS,
  UNCONNECTED_ROOM_TTL_MS,
  buildSpectateWsPath,
  buildWsPath,
  computeContentHashFromClasses,
  computeGauntletTier,
  defaultMaxPlayersForMode,
  extractCustomClassesFromCats,
  generateRoomCode,
  generateSecureToken,
  logInfo,
  resolveRaidPhase,
  sha256Hex,
  verifyTokenHash,
  type CreateRaidRequest,
  type CreateRaidResponse,
  type CreateRoomRequest,
  type CreateRoomResponse,
  type CreateTournamentRequest,
  type CreateTournamentResponse,
  type GauntletCatSummary,
  type GauntletDefenderSnapshot,
  type GauntletRunSnapshot,
  type GauntletStageSummary,
  type GauntletTier,
  type HttpRateLimitBucket,
  type HttpRateLimitResult,
  type LobbyFilter,
  type MatchmakeRequest,
  type MatchmakeResponse,
  type PublicLobbySummary,
  type RaidBuffEntry,
  type RaidDamageRequest,
  type RaidDamageResponse,
  type RaidFeedEvent,
  type RaidParticipantSummary,
  type RaidPhaseDef,
  type RaidSnapshot,
  type TournamentEntrant,
  type TournamentMatch,
  type TournamentSnapshot,
  type UploadGauntletDefenderRequest,
  type UploadGauntletDefenderResponse,
} from "./protocol.ts";

interface TicketRow extends Record<string, SqlStorageValue> {
  ticket_id: string;
  protocol: string;
  mode: string;
  arena: string;
  game_version: string;
  content_hash: string;
  custom_classes_json: string;
  player_name: string;
  status: string;
  room_code: string | null;
  seat: number | null;
  token: string | null;
  ws_path: string | null;
  created_at: number;
  updated_at: number;
  expires_at: number;
}

interface RoomDirectoryRow extends Record<string, SqlStorageValue> {
  room_code: string;
  protocol: string;
  mode: string;
  arena: string;
  host_name: string;
  game_version: string;
  content_hash: string;
  custom_classes_json: string;
  max_players: number;
  player_count: number;
  ever_connected: number;
  is_public: number;
  created_at: number;
  updated_at: number;
  expires_at: number;
}

interface MinExpiryRow extends Record<string, SqlStorageValue> {
  min_exp: number | null;
}

interface HttpRateLimitRow extends Record<string, SqlStorageValue> {
  window_start: number;
  count: number;
  expires_at: number;
}

interface RaidEventRow extends Record<string, SqlStorageValue> {
  raid_code: string;
  boss_name: string;
  boss_preset: string;
  protocol: string;
  arena: string;
  game_version: string;
  host_name: string;
  host_token_hash: string;
  status: string;
  is_public: number;
  max_hp: number;
  current_hp: number;
  total_damage: number;
  phase_index: number;
  enrage_turn: number;
  phases_json: string;
  buffs_json: string;
  defeated_by: string | null;
  created_at: number;
  updated_at: number;
  expires_at: number;
}

interface RaidParticipantRow extends Record<string, SqlStorageValue> {
  raid_code: string;
  player_name: string;
  squad_name: string;
  damage_dealt: number;
  turns_reported: number;
  joined_at: number;
  last_active_at: number;
}

interface RaidFeedRow extends Record<string, SqlStorageValue> {
  seq: number;
  raid_code: string;
  kind: string;
  actor: string;
  summary: string;
  damage: number | null;
  phase_index: number | null;
  created_at: number;
}

interface TournamentRow extends Record<string, SqlStorageValue> {
  tournament_code: string;
  name: string;
  protocol: string;
  format: string;
  ruleset: string;
  game_version: string;
  host_name: string;
  host_token_hash: string;
  status: string;
  is_public: number;
  max_entrants: number;
  arena_pool_json: string;
  champion_seed: number | null;
  champion_team: string | null;
  created_at: number;
  updated_at: number;
  expires_at: number;
}

interface TournamentEntrantRow extends Record<string, SqlStorageValue> {
  tournament_code: string;
  seed: number;
  player_name: string;
  team_name: string;
  joined_at: number;
}

interface TournamentMatchRow extends Record<string, SqlStorageValue> {
  tournament_code: string;
  match_id: number;
  round: number;
  slot: number;
  arena: string;
  seed_a: number | null;
  seed_b: number | null;
  team_a: string | null;
  team_b: string | null;
  room_code: string | null;
  winner_seed: number | null;
  winner_team: string | null;
  turns: number;
  reason: string | null;
  status: string;
}

interface GauntletDefenderRow extends Record<string, SqlStorageValue> {
  defender_code: string;
  owner_token_hash: string;
  owner_name: string;
  squad_name: string;
  protocol: string;
  game_version: string;
  content_hash: string;
  custom_classes_json: string;
  tier: string;
  cat_count: number;
  total_stats_sum: number;
  max_cat_level: number;
  cats_json: string;
  wins: number;
  losses: number;
  rating: number;
  live_defense_room: string | null;
  created_at: number;
  updated_at: number;
  expires_at: number;
}

interface GauntletRunRow extends Record<string, SqlStorageValue> {
  run_id: string;
  challenger_name: string;
  protocol: string;
  game_version: string;
  tier: string;
  current_stage: number;
  status: string;
  stages_json: string;
  created_at: number;
  updated_at: number;
  expires_at: number;
}

export class MatchmakerQueueDO extends DurableObject<Env> {
  constructor(ctx: DurableObjectState, env: Env) {
    super(ctx, env);
    ctx.blockConcurrencyWhile(async () => {
      this.ctx.storage.sql.exec(`
        CREATE TABLE IF NOT EXISTS queue_tickets (
          ticket_id TEXT PRIMARY KEY,
          protocol TEXT NOT NULL,
          mode TEXT NOT NULL,
          arena TEXT NOT NULL,
          game_version TEXT NOT NULL,
          player_name TEXT NOT NULL,
          status TEXT NOT NULL,
          room_code TEXT,
          seat INTEGER,
          token TEXT,
          ws_path TEXT,
          created_at INTEGER NOT NULL,
          updated_at INTEGER NOT NULL,
          expires_at INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS idx_queue_waiting
          ON queue_tickets (status, protocol, mode, game_version, created_at);

        CREATE TABLE IF NOT EXISTS rooms (
          room_code TEXT PRIMARY KEY,
          protocol TEXT NOT NULL,
          mode TEXT NOT NULL,
          arena TEXT NOT NULL,
          host_name TEXT NOT NULL,
          game_version TEXT NOT NULL,
          max_players INTEGER NOT NULL,
          player_count INTEGER NOT NULL,
          ever_connected INTEGER NOT NULL DEFAULT 0,
          is_public INTEGER NOT NULL,
          created_at INTEGER NOT NULL,
          updated_at INTEGER NOT NULL,
          expires_at INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS idx_rooms_public
          ON rooms (is_public, protocol, mode, game_version, created_at);

        CREATE TABLE IF NOT EXISTS http_rate_limits (
          bucket TEXT NOT NULL,
          client_hash TEXT NOT NULL,
          window_start INTEGER NOT NULL,
          count INTEGER NOT NULL,
          expires_at INTEGER NOT NULL,
          PRIMARY KEY (bucket, client_hash)
        );
        CREATE INDEX IF NOT EXISTS idx_http_rate_limits_expiry
          ON http_rate_limits (expires_at);

        CREATE TABLE IF NOT EXISTS raid_events (
          raid_code TEXT PRIMARY KEY,
          boss_name TEXT NOT NULL,
          boss_preset TEXT NOT NULL,
          protocol TEXT NOT NULL,
          arena TEXT NOT NULL,
          game_version TEXT NOT NULL,
          host_name TEXT NOT NULL,
          host_token_hash TEXT NOT NULL,
          status TEXT NOT NULL,
          is_public INTEGER NOT NULL,
          max_hp INTEGER NOT NULL,
          current_hp INTEGER NOT NULL,
          total_damage INTEGER NOT NULL DEFAULT 0,
          phase_index INTEGER NOT NULL DEFAULT 0,
          enrage_turn INTEGER NOT NULL DEFAULT 18,
          phases_json TEXT NOT NULL,
          buffs_json TEXT NOT NULL DEFAULT '[]',
          defeated_by TEXT,
          created_at INTEGER NOT NULL,
          updated_at INTEGER NOT NULL,
          expires_at INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS idx_raid_events_public
          ON raid_events (is_public, status, protocol, game_version, created_at);
        CREATE INDEX IF NOT EXISTS idx_raid_events_expiry
          ON raid_events (expires_at);

        CREATE TABLE IF NOT EXISTS raid_participants (
          raid_code TEXT NOT NULL,
          player_name TEXT NOT NULL,
          squad_name TEXT NOT NULL,
          damage_dealt INTEGER NOT NULL DEFAULT 0,
          turns_reported INTEGER NOT NULL DEFAULT 0,
          joined_at INTEGER NOT NULL,
          last_active_at INTEGER NOT NULL,
          PRIMARY KEY (raid_code, player_name)
        );

        CREATE TABLE IF NOT EXISTS raid_feed (
          seq INTEGER PRIMARY KEY AUTOINCREMENT,
          raid_code TEXT NOT NULL,
          kind TEXT NOT NULL,
          actor TEXT NOT NULL,
          summary TEXT NOT NULL,
          damage INTEGER,
          phase_index INTEGER,
          created_at INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS idx_raid_feed_code
          ON raid_feed (raid_code, seq);

        CREATE TABLE IF NOT EXISTS tournaments (
          tournament_code TEXT PRIMARY KEY,
          name TEXT NOT NULL,
          protocol TEXT NOT NULL,
          format TEXT NOT NULL,
          ruleset TEXT NOT NULL,
          game_version TEXT NOT NULL,
          host_name TEXT NOT NULL,
          host_token_hash TEXT NOT NULL,
          status TEXT NOT NULL,
          is_public INTEGER NOT NULL,
          max_entrants INTEGER NOT NULL,
          arena_pool_json TEXT NOT NULL,
          champion_seed INTEGER,
          champion_team TEXT,
          created_at INTEGER NOT NULL,
          updated_at INTEGER NOT NULL,
          expires_at INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS idx_tournaments_public
          ON tournaments (is_public, status, protocol, game_version, created_at);
        CREATE INDEX IF NOT EXISTS idx_tournaments_expiry
          ON tournaments (expires_at);

        CREATE TABLE IF NOT EXISTS tournament_entrants (
          tournament_code TEXT NOT NULL,
          seed INTEGER NOT NULL,
          player_name TEXT NOT NULL,
          team_name TEXT NOT NULL,
          joined_at INTEGER NOT NULL,
          PRIMARY KEY (tournament_code, seed)
        );

        CREATE TABLE IF NOT EXISTS tournament_matches (
          tournament_code TEXT NOT NULL,
          match_id INTEGER NOT NULL,
          round INTEGER NOT NULL,
          slot INTEGER NOT NULL,
          arena TEXT NOT NULL,
          seed_a INTEGER,
          seed_b INTEGER,
          team_a TEXT,
          team_b TEXT,
          room_code TEXT,
          winner_seed INTEGER,
          winner_team TEXT,
          turns INTEGER NOT NULL DEFAULT 0,
          reason TEXT,
          status TEXT NOT NULL,
          PRIMARY KEY (tournament_code, match_id)
        );

        CREATE TABLE IF NOT EXISTS gauntlet_defenders (
          defender_code TEXT PRIMARY KEY,
          owner_token_hash TEXT NOT NULL,
          owner_name TEXT NOT NULL,
          squad_name TEXT NOT NULL,
          protocol TEXT NOT NULL,
          game_version TEXT NOT NULL,
          tier TEXT NOT NULL,
          cat_count INTEGER NOT NULL,
          total_stats_sum INTEGER NOT NULL,
          max_cat_level INTEGER NOT NULL,
          cats_json TEXT NOT NULL,
          wins INTEGER NOT NULL DEFAULT 0,
          losses INTEGER NOT NULL DEFAULT 0,
          rating INTEGER NOT NULL DEFAULT 1000,
          live_defense_room TEXT,
          created_at INTEGER NOT NULL,
          updated_at INTEGER NOT NULL,
          expires_at INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS idx_gauntlet_defenders_lookup
          ON gauntlet_defenders (protocol, game_version, tier, rating DESC);
        CREATE INDEX IF NOT EXISTS idx_gauntlet_defenders_expiry
          ON gauntlet_defenders (expires_at);

        CREATE TABLE IF NOT EXISTS gauntlet_runs (
          run_id TEXT PRIMARY KEY,
          challenger_name TEXT NOT NULL,
          protocol TEXT NOT NULL,
          game_version TEXT NOT NULL,
          tier TEXT NOT NULL,
          current_stage INTEGER NOT NULL DEFAULT 1,
          status TEXT NOT NULL,
          stages_json TEXT NOT NULL,
          created_at INTEGER NOT NULL,
          updated_at INTEGER NOT NULL,
          expires_at INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS idx_gauntlet_runs_expiry
          ON gauntlet_runs (expires_at);
      `);

      // Safe idempotent schema migrations for live production MatchmakerQueueDO SQLite tables (v0.10.0)
      const ensureContentCols = (table: string) => {
        const cols = new Set(
          this.ctx.storage.sql
            .exec<{ name: string }>(`PRAGMA table_info(${table})`)
            .toArray()
            .map((c) => c.name),
        );
        if (!cols.has("content_hash")) {
          this.ctx.storage.sql.exec(
            `ALTER TABLE ${table} ADD COLUMN content_hash TEXT NOT NULL DEFAULT '${DEFAULT_CONTENT_HASH}'`,
          );
        }
        if (!cols.has("custom_classes_json")) {
          this.ctx.storage.sql.exec(
            `ALTER TABLE ${table} ADD COLUMN custom_classes_json TEXT NOT NULL DEFAULT '[]'`,
          );
        }
      };
      ensureContentCols("queue_tickets");
      ensureContentCols("rooms");
      ensureContentCols("gauntlet_defenders");
    });
  }

  async checkHttpRateLimit(
    bucket: HttpRateLimitBucket,
    clientKey: string,
  ): Promise<HttpRateLimitResult> {
    const rule = HTTP_RATE_LIMITS[bucket];
    // Hash before reading clock/SQLite so the read-modify-write below has zero awaits
    const clientHash = (await sha256Hex(`rl:${bucket}:${clientKey}`)).slice(0, 32);

    const now = Date.now();
    this.purgeExpiredSync(now);

    const rows = this.ctx.storage.sql
      .exec<HttpRateLimitRow>(
        `SELECT window_start, count, expires_at
         FROM http_rate_limits
         WHERE bucket = ? AND client_hash = ?`,
        bucket,
        clientHash,
      )
      .toArray();

    const existing = rows[0];
    if (!existing || existing.expires_at <= now) {
      const expiresAt = now + rule.windowMs;
      this.ctx.storage.sql.exec(
        `INSERT OR REPLACE INTO http_rate_limits (
          bucket, client_hash, window_start, count, expires_at
        ) VALUES (?, ?, ?, 1, ?)`,
        bucket,
        clientHash,
        now,
        expiresAt,
      );
      await this.scheduleNextAlarm(now);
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
      const retryAfterSeconds = Math.max(1, Math.ceil((existing.expires_at - now) / 1000));
      logInfo("http_rate_limited", {
        bucket,
        clientHash,
        limit: rule.maxRequests,
        retryAfterSeconds,
      });
      return {
        allowed: false,
        bucket,
        limit: rule.maxRequests,
        remaining: 0,
        resetAt: existing.expires_at,
        retryAfterSeconds,
      };
    }

    const nextCount = existing.count + 1;
    this.ctx.storage.sql.exec(
      `UPDATE http_rate_limits
       SET count = ?
       WHERE bucket = ? AND client_hash = ?`,
      nextCount,
      bucket,
      clientHash,
    );
    return {
      allowed: true,
      bucket,
      limit: rule.maxRequests,
      remaining: Math.max(0, rule.maxRequests - nextCount),
      resetAt: existing.expires_at,
      retryAfterSeconds: 0,
    };
  }

  async enqueueOrMatch(req: MatchmakeRequest): Promise<MatchmakeResponse> {
    const now = Date.now();
    this.purgeExpiredSync(now);

    const customClasses = req.customClasses ?? [];
    const contentHash =
      req.contentHash && req.contentHash !== DEFAULT_CONTENT_HASH
        ? req.contentHash
        : customClasses.length > 0
          ? await computeContentHashFromClasses(customClasses)
          : DEFAULT_CONTENT_HASH;

    const waitingRows = this.ctx.storage.sql
      .exec<TicketRow>(
        `SELECT * FROM queue_tickets
         WHERE status = 'queued'
           AND protocol = ?
           AND mode = ?
           AND game_version = ?
           AND content_hash = ?
           AND expires_at > ?
         ORDER BY created_at ASC
         LIMIT 1`,
        req.protocol,
        req.mode,
        req.gameVersion,
        contentHash,
        now,
      )
      .toArray();

    const waiting = waitingRows[0];
    if (!waiting) {
      const ticketId = crypto.randomUUID();
      const expiresAt = now + QUEUE_TICKET_TTL_MS;
      this.ctx.storage.sql.exec(
        `INSERT INTO queue_tickets (
          ticket_id, protocol, mode, arena, game_version, content_hash, custom_classes_json, player_name,
          status, room_code, seat, token, ws_path, created_at, updated_at, expires_at
        ) VALUES (?, ?, ?, ?, ?, ?, ?, ?, 'queued', NULL, NULL, NULL, NULL, ?, ?, ?)`,
        ticketId,
        req.protocol,
        req.mode,
        req.arena,
        req.gameVersion,
        contentHash,
        JSON.stringify(customClasses),
        req.playerName,
        now,
        now,
        expiresAt,
      );

      await this.scheduleNextAlarm(now);
      logInfo("matchmake_queued", {
        ticketId,
        protocol: req.protocol,
        mode: req.mode,
        gameVersion: req.gameVersion,
        contentHash,
      });

      return {
        status: "queued",
        ticketId,
        protocol: req.protocol,
        mode: req.mode,
        arena: req.arena,
        gameVersion: req.gameVersion,
        contentHash,
        customClasses,
        pollPath: `/api/matchmake/${ticketId}`,
        cancelPath: "/api/queue/cancel",
      };
    }

    const roomCode = this.allocateUniqueRoomCode();
    const maxPlayers = defaultMaxPlayersForMode(req.mode);
    const arena = waiting.arena || req.arena;
    const mergedClasses =
      customClasses.length > 0 ? customClasses : this.parseCustomClassesJson(waiting.custom_classes_json);
    const seat1Token = generateSecureToken();
    const seat2Token = generateSecureToken();

    const [seat1TokenHash, seat2TokenHash] = await Promise.all([
      sha256Hex(seat1Token),
      sha256Hex(seat2Token),
    ]);

    const seat1WsPath = buildWsPath(roomCode, waiting.player_name, 1, seat1Token);
    const seat2WsPath = buildWsPath(roomCode, req.playerName, 2, seat2Token);
    const roomExpiresAt = now + UNCONNECTED_ROOM_TTL_MS;
    const ticketExpiresAt = now + QUEUE_TICKET_TTL_MS;

    // Atomic synchronous SQLite batch before awaiting DO initialization
    this.ctx.storage.sql.exec(
      `UPDATE queue_tickets
       SET status = 'matched',
           room_code = ?,
           seat = 1,
           token = ?,
           ws_path = ?,
           updated_at = ?,
           expires_at = ?
       WHERE ticket_id = ?`,
      roomCode,
      seat1Token,
      seat1WsPath,
      now,
      ticketExpiresAt,
      waiting.ticket_id,
    );

    this.ctx.storage.sql.exec(
      `INSERT INTO rooms (
        room_code, protocol, mode, arena, host_name, game_version, content_hash, custom_classes_json,
        max_players, player_count, ever_connected, is_public, created_at, updated_at, expires_at
      ) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, 2, 0, 0, ?, ?, ?)`,
      roomCode,
      req.protocol,
      req.mode,
      arena,
      waiting.player_name,
      req.gameVersion,
      contentHash,
      JSON.stringify(mergedClasses),
      maxPlayers,
      now,
      now,
      roomExpiresAt,
    );

    const roomId = this.env.GAME_ROOMS.idFromName(roomCode);
    const roomStub = this.env.GAME_ROOMS.get(roomId);
    await roomStub.initRoom({
      roomCode,
      protocol: req.protocol,
      mode: req.mode,
      arena,
      hostName: waiting.player_name,
      gameVersion: req.gameVersion,
      contentHash,
      customClasses: mergedClasses,
      maxPlayers,
      isPublic: false,
      hostTokenHash: seat1TokenHash,
      reservedSeats: [
        {
          seat: 2,
          tokenHash: seat2TokenHash,
          playerName: req.playerName,
        },
      ],
    });

    await this.scheduleNextAlarm(now);
    logInfo("matchmake_paired", {
      roomCode,
      ticketId: waiting.ticket_id,
      protocol: req.protocol,
      mode: req.mode,
      gameVersion: req.gameVersion,
      contentHash,
    });

    return {
      status: "matched",
      roomCode,
      protocol: req.protocol,
      mode: req.mode,
      arena,
      gameVersion: req.gameVersion,
      contentHash,
      customClasses: mergedClasses,
      seat: 2,
      host: false,
      token: seat2Token,
      wsPath: seat2WsPath,
    };
  }

  async pollTicket(ticketId: string): Promise<MatchmakeResponse | null> {
    const now = Date.now();
    this.purgeExpiredSync(now);

    const rows = this.ctx.storage.sql
      .exec<TicketRow>("SELECT * FROM queue_tickets WHERE ticket_id = ?", ticketId)
      .toArray();
    const row = rows[0];
    if (!row) {
      return null;
    }

    const rowHash = row.content_hash || DEFAULT_CONTENT_HASH;
    const rowClasses = this.parseCustomClassesJson(row.custom_classes_json);

    if (row.status === "queued") {
      const nextExpiry = now + QUEUE_TICKET_TTL_MS;
      this.ctx.storage.sql.exec(
        "UPDATE queue_tickets SET updated_at = ?, expires_at = ? WHERE ticket_id = ?",
        now,
        nextExpiry,
        ticketId,
      );
      await this.scheduleNextAlarm(now);
      return {
        status: "queued",
        ticketId: row.ticket_id,
        protocol: row.protocol,
        mode: row.mode,
        arena: row.arena,
        gameVersion: row.game_version,
        contentHash: rowHash,
        customClasses: rowClasses,
        pollPath: `/api/matchmake/${row.ticket_id}`,
        cancelPath: "/api/queue/cancel",
      };
    }

    if (row.status === "matched" && row.room_code && row.token && row.ws_path) {
      return {
        status: "matched",
        ticketId: row.ticket_id,
        roomCode: row.room_code,
        protocol: row.protocol,
        mode: row.mode,
        arena: row.arena,
        gameVersion: row.game_version,
        contentHash: rowHash,
        customClasses: rowClasses,
        seat: row.seat ?? 1,
        host: (row.seat ?? 1) === 1,
        token: row.token,
        hostToken: (row.seat ?? 1) === 1 ? row.token : undefined,
        wsPath: row.ws_path,
      };
    }

    return null;
  }

  async cancelTicket(ticketId: string): Promise<boolean> {
    const existing = this.ctx.storage.sql
      .exec<{ ticket_id: string }>(
        "SELECT ticket_id FROM queue_tickets WHERE ticket_id = ? AND status = 'queued'",
        ticketId,
      )
      .toArray();

    if (existing.length === 0) {
      return false;
    }

    this.ctx.storage.sql.exec(
      "DELETE FROM queue_tickets WHERE ticket_id = ? AND status = 'queued'",
      ticketId,
    );
    logInfo("matchmake_canceled", { ticketId });
    return true;
  }

  async createRoom(req: CreateRoomRequest): Promise<CreateRoomResponse> {
    const now = Date.now();
    this.purgeExpiredSync(now);

    const roomCode = this.allocateUniqueRoomCode();
    const hostToken = generateSecureToken();
    const hostTokenHash = await sha256Hex(hostToken);
    const expiresAt = now + UNCONNECTED_ROOM_TTL_MS;
    const allowSpectators = req.allowSpectators !== false;
    const maxSpectators = req.maxSpectators ?? DEFAULT_MAX_SPECTATORS;
    const customClasses = req.customClasses ?? [];
    const contentHash =
      req.contentHash && req.contentHash !== DEFAULT_CONTENT_HASH
        ? req.contentHash
        : customClasses.length > 0
          ? await computeContentHashFromClasses(customClasses)
          : DEFAULT_CONTENT_HASH;

    this.ctx.storage.sql.exec(
      `INSERT INTO rooms (
        room_code, protocol, mode, arena, host_name, game_version, content_hash, custom_classes_json,
        max_players, player_count, ever_connected, is_public, created_at, updated_at, expires_at
      ) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, 1, 0, ?, ?, ?, ?)`,
      roomCode,
      req.protocol,
      req.mode,
      req.arena,
      req.hostName,
      req.gameVersion,
      contentHash,
      JSON.stringify(customClasses),
      req.maxPlayers,
      req.isPublic ? 1 : 0,
      now,
      now,
      expiresAt,
    );

    const roomId = this.env.GAME_ROOMS.idFromName(roomCode);
    const roomStub = this.env.GAME_ROOMS.get(roomId);
    await roomStub.initRoom({
      roomCode,
      protocol: req.protocol,
      mode: req.mode,
      arena: req.arena,
      hostName: req.hostName,
      gameVersion: req.gameVersion,
      contentHash,
      customClasses,
      maxPlayers: req.maxPlayers,
      isPublic: req.isPublic,
      allowSpectators,
      maxSpectators,
      hostTokenHash,
    });

    await this.scheduleNextAlarm(now);
    const wsPath = buildWsPath(roomCode, req.hostName, 1, hostToken);
    const spectateWsPath = `/ws/room/${roomCode}?role=spectator`;

    logInfo("room_created", {
      roomCode,
      protocol: req.protocol,
      mode: req.mode,
      gameVersion: req.gameVersion,
      contentHash,
      isPublic: req.isPublic,
      allowSpectators,
      maxPlayers: req.maxPlayers,
    });

    return {
      roomCode,
      seat: 1,
      host: true,
      protocol: req.protocol,
      mode: req.mode,
      arena: req.arena,
      hostName: req.hostName,
      maxPlayers: req.maxPlayers,
      isPublic: req.isPublic,
      allowSpectators,
      maxSpectators,
      gameVersion: req.gameVersion,
      contentHash,
      customClasses,
      hostToken,
      token: hostToken,
      wsPath,
      spectateWsPath,
    };
  }

  async listPublicLobbies(filter: LobbyFilter): Promise<PublicLobbySummary[]> {
    const now = Date.now();
    this.purgeExpiredSync(now);

    const clauses: string[] = [
      "is_public = 1",
      "expires_at > ?",
      "player_count < max_players",
    ];
    const params: SqlStorageValue[] = [now];

    if (filter.protocol) {
      clauses.push("protocol = ?");
      params.push(filter.protocol);
    }
    if (filter.mode) {
      clauses.push("mode = ?");
      params.push(filter.mode);
    }
    if (filter.gameVersion) {
      clauses.push("game_version = ?");
      params.push(filter.gameVersion);
    }
    if (filter.contentHash) {
      clauses.push("content_hash = ?");
      params.push(filter.contentHash);
    }

    const sql = `SELECT * FROM rooms WHERE ${clauses.join(" AND ")} ORDER BY created_at DESC LIMIT 100`;
    const rows = this.ctx.storage.sql.exec<RoomDirectoryRow>(sql, ...params).toArray();

    return rows.map((row) => ({
      roomCode: row.room_code,
      protocol: row.protocol,
      mode: row.mode,
      arena: row.arena,
      hostName: row.host_name,
      gameVersion: row.game_version,
      contentHash: row.content_hash || DEFAULT_CONTENT_HASH,
      customClasses: this.parseCustomClassesJson(row.custom_classes_json),
      playerCount: row.player_count,
      maxPlayers: row.max_players,
      ageSeconds: Math.max(0, Math.floor((now - row.created_at) / 1000)),
      createdAt: row.created_at,
      wsPath: `/ws/room/${row.room_code}`,
    }));
  }

  async syncRoomPlayerCount(roomCode: string, connectedCount: number): Promise<void> {
    const now = Date.now();
    if (connectedCount <= 0) {
      const existing = this.ctx.storage.sql
        .exec<{ ever_connected: number }>(
          "SELECT ever_connected FROM rooms WHERE room_code = ?",
          roomCode,
        )
        .toArray();
      if (existing[0]?.ever_connected === 1) {
        this.ctx.storage.sql.exec("DELETE FROM rooms WHERE room_code = ?", roomCode);
        return;
      }
    }

    this.ctx.storage.sql.exec(
      `UPDATE rooms
       SET player_count = ?,
           ever_connected = CASE WHEN ? > 0 THEN 1 ELSE ever_connected END,
           updated_at = ?,
           expires_at = ?
       WHERE room_code = ?`,
      connectedCount,
      connectedCount,
      now,
      now + ACTIVE_ROOM_IDLE_TTL_MS,
      roomCode,
    );
  }

  async removeRoom(roomCode: string): Promise<void> {
    this.ctx.storage.sql.exec("DELETE FROM rooms WHERE room_code = ?", roomCode);
  }

  async getQueueStats(): Promise<{ queuedTickets: number; activeRooms: number }> {
    const now = Date.now();
    this.purgeExpiredSync(now);
    const tRow = this.ctx.storage.sql
      .exec<{ cnt: number }>("SELECT COUNT(*) AS cnt FROM queue_tickets WHERE status = 'queued'")
      .one();
    const rRow = this.ctx.storage.sql
      .exec<{ cnt: number }>("SELECT COUNT(*) AS cnt FROM rooms")
      .one();
    return {
      queuedTickets: tRow.cnt,
      activeRooms: rRow.cnt,
    };
  }

  // ── Shared-HP Raid Events (Slay-the-Spire Multiplayer Style) ──────

  async createRaid(req: CreateRaidRequest): Promise<CreateRaidResponse> {
    const hostToken = generateSecureToken();
    const hostTokenHash = await sha256Hex(hostToken);

    const now = Date.now();
    this.purgeExpiredSync(now);

    const raidCode = this.allocateUniqueRaidCode();
    const expiresAt = now + req.ttlMs;
    const phasesJson = JSON.stringify(req.phases);

    this.ctx.storage.sql.exec(
      `INSERT INTO raid_events (
        raid_code, boss_name, boss_preset, protocol, arena, game_version,
        host_name, host_token_hash, status, is_public, max_hp, current_hp,
        total_damage, phase_index, enrage_turn, phases_json, buffs_json,
        defeated_by, created_at, updated_at, expires_at
      ) VALUES (?, ?, ?, ?, ?, ?, ?, ?, 'active', ?, ?, ?, 0, 0, ?, ?, '[]', NULL, ?, ?, ?)`,
      raidCode,
      req.bossName,
      req.bossPreset,
      req.protocol,
      req.arena,
      req.gameVersion,
      req.hostName,
      hostTokenHash,
      req.isPublic ? 1 : 0,
      req.maxHp,
      req.maxHp,
      req.enrageTurn,
      phasesJson,
      now,
      now,
      expiresAt,
    );

    this.ctx.storage.sql.exec(
      `INSERT INTO raid_participants (
        raid_code, player_name, squad_name, damage_dealt, turns_reported, joined_at, last_active_at
      ) VALUES (?, ?, ?, 0, 0, ?, ?)`,
      raidCode,
      req.hostName,
      `${req.hostName}'s Squad`,
      now,
      now,
    );

    this.ctx.storage.sql.exec(
      `INSERT INTO raid_feed (raid_code, kind, actor, summary, damage, phase_index, created_at)
       VALUES (?, 'created', ?, ?, NULL, 0, ?)`,
      raidCode,
      req.hostName,
      `Raid started against ${req.bossName} (${req.maxHp} shared HP @ ${req.arena})`,
      now,
    );

    await this.scheduleNextAlarm(now);
    const raid = this.readRaidSnapshot(raidCode)!;
    logInfo("raid_created", {
      raidCode,
      bossPreset: req.bossPreset,
      maxHp: req.maxHp,
      isPublic: req.isPublic,
    });
    return { ok: true, raidCode, hostToken, raid };
  }

  async listPublicRaids(filter: { protocol?: string; gameVersion?: string }): Promise<RaidSnapshot[]> {
    const now = Date.now();
    this.purgeExpiredSync(now);

    const clauses: string[] = ["is_public = 1", "status = 'active'", "expires_at > ?"];
    const params: SqlStorageValue[] = [now];
    if (filter.protocol) {
      clauses.push("protocol = ?");
      params.push(filter.protocol);
    }
    if (filter.gameVersion) {
      clauses.push("game_version = ?");
      params.push(filter.gameVersion);
    }

    const rows = this.ctx.storage.sql
      .exec<RaidEventRow>(
        `SELECT * FROM raid_events WHERE ${clauses.join(" AND ")} ORDER BY created_at DESC LIMIT 50`,
        ...params,
      )
      .toArray();
    return rows.map((r) => this.buildRaidSnapshotFromRow(r));
  }

  async getRaid(raidCode: string): Promise<RaidSnapshot | null> {
    const now = Date.now();
    this.purgeExpiredSync(now);
    return this.readRaidSnapshot(raidCode);
  }

  async joinRaid(
    raidCode: string,
    playerName: string,
    squadName: string,
  ): Promise<
    | { ok: true; raidCode: string; raid: RaidSnapshot }
    | { ok: false; status: number; code: string; message: string }
  > {
    const now = Date.now();
    this.purgeExpiredSync(now);

    const row = this.readRaidRow(raidCode);
    if (!row) {
      return { ok: false, status: 404, code: "RAID_NOT_FOUND", message: "Raid event not found or expired" };
    }
    if (row.status !== "active") {
      return { ok: false, status: 409, code: "RAID_NOT_ACTIVE", message: `Raid is already ${row.status}` };
    }

    const existing = this.ctx.storage.sql
      .exec<{ player_name: string }>(
        "SELECT player_name FROM raid_participants WHERE raid_code = ? AND player_name = ?",
        raidCode,
        playerName,
      )
      .toArray();

    if (existing.length === 0) {
      this.ctx.storage.sql.exec(
        `INSERT INTO raid_participants (
          raid_code, player_name, squad_name, damage_dealt, turns_reported, joined_at, last_active_at
        ) VALUES (?, ?, ?, 0, 0, ?, ?)`,
        raidCode,
        playerName,
        squadName,
        now,
        now,
      );
      this.ctx.storage.sql.exec(
        `INSERT INTO raid_feed (raid_code, kind, actor, summary, damage, phase_index, created_at)
         VALUES (?, 'joined', ?, ?, NULL, ?, ?)`,
        raidCode,
        playerName,
        `${playerName} (${squadName}) joined the raid`,
        row.phase_index,
        now,
      );
    } else {
      this.ctx.storage.sql.exec(
        "UPDATE raid_participants SET squad_name = ?, last_active_at = ? WHERE raid_code = ? AND player_name = ?",
        squadName,
        now,
        raidCode,
        playerName,
      );
    }

    return { ok: true, raidCode, raid: this.readRaidSnapshot(raidCode)! };
  }

  async reportRaidDamage(
    raidCode: string,
    req: RaidDamageRequest,
  ): Promise<
    RaidDamageResponse | { ok: false; status: number; code: string; message: string }
  > {
    const now = Date.now();
    this.purgeExpiredSync(now);

    const row = this.readRaidRow(raidCode);
    if (!row) {
      return { ok: false, status: 404, code: "RAID_NOT_FOUND", message: "Raid event not found or expired" };
    }
    if (row.status !== "active") {
      return { ok: false, status: 409, code: "RAID_NOT_ACTIVE", message: `Raid is already ${row.status}` };
    }

    const phases = this.parseRaidPhases(row.phases_json);
    const appliedDamage = Math.min(row.current_hp, Math.max(0, req.damage));
    const nextHp = Math.max(0, row.current_hp - appliedDamage);
    const nextTotalDamage = row.total_damage + appliedDamage;
    const prevPhaseIndex = row.phase_index;
    const resolved = resolveRaidPhase(nextHp, row.max_hp, phases);
    const phaseChanged = resolved.index > prevPhaseIndex;
    const defeated = nextHp === 0;
    const nextStatus = defeated ? "defeated" : "active";

    let buffs = this.parseRaidBuffs(row.buffs_json);
    if (req.buff) {
      buffs.push({
        id: crypto.randomUUID(),
        type: req.buff.type,
        label: req.buff.label,
        fromPlayer: req.playerName,
        value: req.buff.value,
        createdAt: now,
      });
      if (buffs.length > 16) {
        buffs = buffs.slice(buffs.length - 16);
      }
    }

    const squadName = req.squadName || `${req.playerName}'s Squad`;
    const existingPart = this.ctx.storage.sql
      .exec<{ damage_dealt: number; turns_reported: number }>(
        "SELECT damage_dealt, turns_reported FROM raid_participants WHERE raid_code = ? AND player_name = ?",
        raidCode,
        req.playerName,
      )
      .toArray();

    if (existingPart.length === 0) {
      this.ctx.storage.sql.exec(
        `INSERT INTO raid_participants (
          raid_code, player_name, squad_name, damage_dealt, turns_reported, joined_at, last_active_at
        ) VALUES (?, ?, ?, ?, 1, ?, ?)`,
        raidCode,
        req.playerName,
        squadName,
        appliedDamage,
        now,
        now,
      );
    } else {
      this.ctx.storage.sql.exec(
        `UPDATE raid_participants
         SET damage_dealt = damage_dealt + ?,
             turns_reported = turns_reported + 1,
             last_active_at = ?
         WHERE raid_code = ? AND player_name = ?`,
        appliedDamage,
        now,
        raidCode,
        req.playerName,
      );
    }

    this.ctx.storage.sql.exec(
      `UPDATE raid_events
       SET current_hp = ?,
           total_damage = ?,
           phase_index = ?,
           status = ?,
           buffs_json = ?,
           defeated_by = CASE WHEN ? = 1 THEN ? ELSE defeated_by END,
           updated_at = ?
       WHERE raid_code = ?`,
      nextHp,
      nextTotalDamage,
      resolved.index,
      nextStatus,
      JSON.stringify(buffs),
      defeated ? 1 : 0,
      req.playerName,
      now,
      raidCode,
    );

    if (appliedDamage > 0) {
      const via = req.catName
        ? req.abilityName
          ? ` (${req.catName} used ${req.abilityName})`
          : ` (${req.catName})`
        : "";
      this.ctx.storage.sql.exec(
        `INSERT INTO raid_feed (raid_code, kind, actor, summary, damage, phase_index, created_at)
         VALUES (?, 'damage', ?, ?, ?, ?, ?)`,
        raidCode,
        req.playerName,
        `${req.playerName} dealt ${appliedDamage} damage${via} (${nextHp}/${row.max_hp} HP left)`,
        appliedDamage,
        resolved.index,
        now,
      );
    }

    if (req.buff) {
      this.ctx.storage.sql.exec(
        `INSERT INTO raid_feed (raid_code, kind, actor, summary, damage, phase_index, created_at)
         VALUES (?, 'buff', ?, ?, NULL, ?, ?)`,
        raidCode,
        req.playerName,
        `${req.playerName} triggered squad buff '${req.buff.label}' (${req.buff.type})`,
        resolved.index,
        now,
      );
    }

    if (phaseChanged) {
      this.ctx.storage.sql.exec(
        `INSERT INTO raid_feed (raid_code, kind, actor, summary, damage, phase_index, created_at)
         VALUES (?, 'phase_shift', ?, ?, NULL, ?, ?)`,
        raidCode,
        row.boss_name,
        `${row.boss_name} entered Phase ${resolved.index + 1}: ${resolved.phase.name} (${resolved.phase.modifier})`,
        resolved.index,
        now,
      );
    }

    if (defeated) {
      this.ctx.storage.sql.exec(
        `INSERT INTO raid_feed (raid_code, kind, actor, summary, damage, phase_index, created_at)
         VALUES (?, 'boss_defeated', ?, ?, ?, ?, ?)`,
        raidCode,
        req.playerName,
        `${row.boss_name} was defeated! Finishing blow by ${req.playerName}`,
        appliedDamage,
        resolved.index,
        now,
      );
      logInfo("raid_boss_defeated", { raidCode, defeatedBy: req.playerName, totalDamage: nextTotalDamage });
    }

    return {
      ok: true,
      appliedDamage,
      phaseChanged,
      newPhaseIndex: resolved.index,
      newPhaseName: resolved.phase.name,
      defeated,
      raid: this.readRaidSnapshot(raidCode)!,
    };
  }

  async closeRaidWithHostToken(
    raidCode: string,
    hostToken: string,
  ): Promise<
    | { ok: true; raidCode: string; status: "closed" }
    | { ok: false; status: number; code: string; message: string }
  > {
    const row = this.readRaidRow(raidCode);
    if (!row) {
      return { ok: false, status: 404, code: "RAID_NOT_FOUND", message: "Raid event not found or expired" };
    }
    const valid = await verifyTokenHash(hostToken, row.host_token_hash);
    if (!valid) {
      return { ok: false, status: 403, code: "INVALID_HOST_TOKEN", message: "Invalid hostToken for raid event" };
    }
    const now = Date.now();
    this.ctx.storage.sql.exec(
      "UPDATE raid_events SET status = 'closed', updated_at = ? WHERE raid_code = ?",
      now,
      raidCode,
    );
    this.ctx.storage.sql.exec(
      `INSERT INTO raid_feed (raid_code, kind, actor, summary, damage, phase_index, created_at)
       VALUES (?, 'closed', ?, 'Raid event closed by host', NULL, ?, ?)`,
      raidCode,
      row.host_name,
      row.phase_index,
      now,
    );
    return { ok: true, raidCode, status: "closed" };
  }

  // ── Online Tournament Brackets ────────────────────────────────────

  async createTournament(req: CreateTournamentRequest): Promise<CreateTournamentResponse> {
    const hostToken = generateSecureToken();
    const hostTokenHash = await sha256Hex(hostToken);

    const now = Date.now();
    this.purgeExpiredSync(now);

    const tournamentCode = this.allocateUniqueTournamentCode();
    const expiresAt = now + DEFAULT_TOURNAMENT_TTL_MS;

    this.ctx.storage.sql.exec(
      `INSERT INTO tournaments (
        tournament_code, name, protocol, format, ruleset, game_version,
        host_name, host_token_hash, status, is_public, max_entrants,
        arena_pool_json, champion_seed, champion_team, created_at, updated_at, expires_at
      ) VALUES (?, ?, ?, ?, ?, ?, ?, ?, 'registration', ?, ?, ?, NULL, NULL, ?, ?, ?)`,
      tournamentCode,
      req.name,
      req.protocol,
      req.format,
      req.ruleset,
      req.gameVersion,
      req.hostName,
      hostTokenHash,
      req.isPublic ? 1 : 0,
      req.maxEntrants,
      JSON.stringify(req.arenaPool),
      now,
      now,
      expiresAt,
    );

    this.seedEmptyBracketMatches(tournamentCode, req.maxEntrants, req.arenaPool);
    await this.scheduleNextAlarm(now);

    logInfo("tournament_created", {
      tournamentCode,
      name: req.name,
      format: req.format,
      maxEntrants: req.maxEntrants,
      isPublic: req.isPublic,
    });

    return {
      ok: true,
      tournamentCode,
      hostToken,
      tournament: this.readTournamentSnapshot(tournamentCode)!,
    };
  }

  async listPublicTournaments(filter: {
    protocol?: string;
    gameVersion?: string;
  }): Promise<TournamentSnapshot[]> {
    const now = Date.now();
    this.purgeExpiredSync(now);

    const clauses: string[] = ["is_public = 1", "status IN ('registration', 'in_progress')", "expires_at > ?"];
    const params: SqlStorageValue[] = [now];
    if (filter.protocol) {
      clauses.push("protocol = ?");
      params.push(filter.protocol);
    }
    if (filter.gameVersion) {
      clauses.push("game_version = ?");
      params.push(filter.gameVersion);
    }

    const rows = this.ctx.storage.sql
      .exec<TournamentRow>(
        `SELECT * FROM tournaments WHERE ${clauses.join(" AND ")} ORDER BY created_at DESC LIMIT 50`,
        ...params,
      )
      .toArray();
    return rows.map((r) => this.buildTournamentSnapshotFromRow(r));
  }

  async getTournament(tournamentCode: string): Promise<TournamentSnapshot | null> {
    const now = Date.now();
    this.purgeExpiredSync(now);
    return this.readTournamentSnapshot(tournamentCode);
  }

  async joinTournament(
    tournamentCode: string,
    playerName: string,
    teamName: string,
  ): Promise<
    | { ok: true; tournamentCode: string; seed: number; tournament: TournamentSnapshot }
    | { ok: false; status: number; code: string; message: string }
  > {
    const now = Date.now();
    this.purgeExpiredSync(now);

    const row = this.readTournamentRow(tournamentCode);
    if (!row) {
      return {
        ok: false,
        status: 404,
        code: "TOURNAMENT_NOT_FOUND",
        message: "Tournament not found or expired",
      };
    }
    if (row.status !== "registration") {
      return {
        ok: false,
        status: 409,
        code: "TOURNAMENT_LOCKED",
        message: `Tournament registration is closed (status=${row.status})`,
      };
    }

    const entrants = this.ctx.storage.sql
      .exec<TournamentEntrantRow>(
        "SELECT * FROM tournament_entrants WHERE tournament_code = ? ORDER BY seed ASC",
        tournamentCode,
      )
      .toArray();

    const dup = entrants.find(
      (e) =>
        e.player_name.toLowerCase() === playerName.toLowerCase() ||
        e.team_name.toLowerCase() === teamName.toLowerCase(),
    );
    if (dup) {
      return {
        ok: false,
        status: 409,
        code: "ALREADY_REGISTERED",
        message: "Player or team name is already registered in this tournament",
      };
    }

    if (entrants.length >= row.max_entrants) {
      return {
        ok: false,
        status: 409,
        code: "TOURNAMENT_FULL",
        message: `Tournament bracket (${row.max_entrants} entrants) is full`,
      };
    }

    const nextSeed = entrants.length + 1;
    this.ctx.storage.sql.exec(
      `INSERT INTO tournament_entrants (tournament_code, seed, player_name, team_name, joined_at)
       VALUES (?, ?, ?, ?, ?)`,
      tournamentCode,
      nextSeed,
      playerName,
      teamName,
      now,
    );
    this.ctx.storage.sql.exec(
      "UPDATE tournaments SET updated_at = ? WHERE tournament_code = ?",
      now,
      tournamentCode,
    );

    return {
      ok: true,
      tournamentCode,
      seed: nextSeed,
      tournament: this.readTournamentSnapshot(tournamentCode)!,
    };
  }

  async startTournamentWithHostToken(
    tournamentCode: string,
    hostToken: string,
  ): Promise<
    | { ok: true; tournament: TournamentSnapshot }
    | { ok: false; status: number; code: string; message: string }
  > {
    const row = this.readTournamentRow(tournamentCode);
    if (!row) {
      return {
        ok: false,
        status: 404,
        code: "TOURNAMENT_NOT_FOUND",
        message: "Tournament not found or expired",
      };
    }
    const valid = await verifyTokenHash(hostToken, row.host_token_hash);
    if (!valid) {
      return { ok: false, status: 403, code: "INVALID_HOST_TOKEN", message: "Invalid hostToken for tournament" };
    }
    if (row.status !== "registration") {
      return {
        ok: false,
        status: 409,
        code: "TOURNAMENT_ALREADY_STARTED",
        message: `Tournament cannot start from status '${row.status}'`,
      };
    }

    const entrants = this.ctx.storage.sql
      .exec<TournamentEntrantRow>(
        "SELECT * FROM tournament_entrants WHERE tournament_code = ? ORDER BY seed ASC",
        tournamentCode,
      )
      .toArray();
    if (entrants.length < 2) {
      return {
        ok: false,
        status: 409,
        code: "INSUFFICIENT_ENTRANTS",
        message: "At least 2 registered entrants are required to start a tournament",
      };
    }

    const now = Date.now();
    let effectiveSize = 2;
    while (effectiveSize < entrants.length && effectiveSize < row.max_entrants) {
      effectiveSize *= 2;
    }

    const arenaPool = this.parseArenaPool(row.arena_pool_json);
    this.ctx.storage.sql.exec(
      "DELETE FROM tournament_matches WHERE tournament_code = ?",
      tournamentCode,
    );
    this.seedEmptyBracketMatches(tournamentCode, effectiveSize, arenaPool);

    // Pair seeds symmetrically: (1 vs N), (2 vs N-1), ...
    const r1Count = effectiveSize / 2;
    for (let slot = 1; slot <= r1Count; slot++) {
      const seedA = slot;
      const seedB = effectiveSize + 1 - slot;
      const entA = entrants.find((e) => e.seed === seedA) ?? null;
      const entB = entrants.find((e) => e.seed === seedB) ?? null;

      if (entA && entB) {
        this.ctx.storage.sql.exec(
          `UPDATE tournament_matches
           SET seed_a = ?, seed_b = ?, team_a = ?, team_b = ?, status = 'pending'
           WHERE tournament_code = ? AND round = 1 AND slot = ?`,
          entA.seed,
          entB.seed,
          entA.team_name,
          entB.team_name,
          tournamentCode,
          slot,
        );
      } else if (entA && !entB) {
        // Automatic BYE advance for unpaired top seed
        this.ctx.storage.sql.exec(
          `UPDATE tournament_matches
           SET seed_a = ?, team_a = ?, winner_seed = ?, winner_team = ?, reason = 'bye', status = 'completed'
           WHERE tournament_code = ? AND round = 1 AND slot = ?`,
          entA.seed,
          entA.team_name,
          entA.seed,
          entA.team_name,
          tournamentCode,
          slot,
        );
        this.advanceWinnerIntoNextRound(tournamentCode, 1, slot, entA.seed, entA.team_name);
      }
    }

    this.ctx.storage.sql.exec(
      "UPDATE tournaments SET status = 'in_progress', max_entrants = ?, updated_at = ? WHERE tournament_code = ?",
      effectiveSize,
      now,
      tournamentCode,
    );

    logInfo("tournament_started", { tournamentCode, entrants: entrants.length, bracketSize: effectiveSize });
    return { ok: true, tournament: this.readTournamentSnapshot(tournamentCode)! };
  }

  async openTournamentMatchRoomWithHostToken(
    tournamentCode: string,
    matchId: number,
    hostToken: string,
  ): Promise<
    | {
        ok: true;
        tournamentCode: string;
        matchId: number;
        room: CreateRoomResponse;
        tournament: TournamentSnapshot;
      }
    | { ok: false; status: number; code: string; message: string }
  > {
    const row = this.readTournamentRow(tournamentCode);
    if (!row) {
      return {
        ok: false,
        status: 404,
        code: "TOURNAMENT_NOT_FOUND",
        message: "Tournament not found or expired",
      };
    }
    const valid = await verifyTokenHash(hostToken, row.host_token_hash);
    if (!valid) {
      return { ok: false, status: 403, code: "INVALID_HOST_TOKEN", message: "Invalid hostToken for tournament" };
    }

    const matchRows = this.ctx.storage.sql
      .exec<TournamentMatchRow>(
        "SELECT * FROM tournament_matches WHERE tournament_code = ? AND match_id = ?",
        tournamentCode,
        matchId,
      )
      .toArray();
    const match = matchRows[0];
    if (!match) {
      return { ok: false, status: 404, code: "MATCH_NOT_FOUND", message: `Match #${matchId} not found` };
    }
    if (match.status === "completed") {
      return { ok: false, status: 409, code: "MATCH_COMPLETED", message: `Match #${matchId} is already completed` };
    }
    if (!match.seed_a || !match.seed_b) {
      return {
        ok: false,
        status: 409,
        code: "MATCH_NOT_READY",
        message: `Match #${matchId} does not have both teams seeded yet`,
      };
    }

    const createdRoom = await this.createRoom({
      protocol: row.protocol,
      mode: row.format,
      arena: match.arena,
      hostName: match.team_a ?? row.host_name,
      maxPlayers: defaultMaxPlayersForMode(row.format),
      isPublic: row.is_public === 1,
      allowSpectators: true,
      maxSpectators: DEFAULT_MAX_SPECTATORS,
      gameVersion: row.game_version,
    });

    const now = Date.now();
    this.ctx.storage.sql.exec(
      `UPDATE tournament_matches
       SET room_code = ?, status = 'live'
       WHERE tournament_code = ? AND match_id = ?`,
      createdRoom.roomCode,
      tournamentCode,
      matchId,
    );
    this.ctx.storage.sql.exec(
      "UPDATE tournaments SET updated_at = ? WHERE tournament_code = ?",
      now,
      tournamentCode,
    );

    return {
      ok: true,
      tournamentCode,
      matchId,
      room: createdRoom,
      tournament: this.readTournamentSnapshot(tournamentCode)!,
    };
  }

  async reportTournamentMatchResultWithHostToken(
    tournamentCode: string,
    matchId: number,
    hostToken: string,
    winnerSeed: number,
    turns: number,
    reason: string,
  ): Promise<
    | { ok: true; championCrowned: boolean; tournament: TournamentSnapshot }
    | { ok: false; status: number; code: string; message: string }
  > {
    const row = this.readTournamentRow(tournamentCode);
    if (!row) {
      return {
        ok: false,
        status: 404,
        code: "TOURNAMENT_NOT_FOUND",
        message: "Tournament not found or expired",
      };
    }
    const valid = await verifyTokenHash(hostToken, row.host_token_hash);
    if (!valid) {
      return { ok: false, status: 403, code: "INVALID_HOST_TOKEN", message: "Invalid hostToken for tournament" };
    }

    const matchRows = this.ctx.storage.sql
      .exec<TournamentMatchRow>(
        "SELECT * FROM tournament_matches WHERE tournament_code = ? AND match_id = ?",
        tournamentCode,
        matchId,
      )
      .toArray();
    const match = matchRows[0];
    if (!match) {
      return { ok: false, status: 404, code: "MATCH_NOT_FOUND", message: `Match #${matchId} not found` };
    }
    if (match.status === "completed") {
      return { ok: false, status: 409, code: "MATCH_COMPLETED", message: `Match #${matchId} already has a recorded winner` };
    }
    if (winnerSeed !== match.seed_a && winnerSeed !== match.seed_b) {
      return {
        ok: false,
        status: 400,
        code: "INVALID_WINNER_SEED",
        message: `winnerSeed must be seedA (${match.seed_a}) or seedB (${match.seed_b})`,
      };
    }

    const winnerTeam = winnerSeed === match.seed_a ? (match.team_a ?? `Seed ${winnerSeed}`) : (match.team_b ?? `Seed ${winnerSeed}`);
    const now = Date.now();

    this.ctx.storage.sql.exec(
      `UPDATE tournament_matches
       SET winner_seed = ?, winner_team = ?, turns = ?, reason = ?, status = 'completed'
       WHERE tournament_code = ? AND match_id = ?`,
      winnerSeed,
      winnerTeam,
      Math.max(0, turns),
      reason,
      tournamentCode,
      matchId,
    );

    const hasNext = this.advanceWinnerIntoNextRound(
      tournamentCode,
      match.round,
      match.slot,
      winnerSeed,
      winnerTeam,
    );

    let championCrowned = false;
    if (!hasNext) {
      championCrowned = true;
      this.ctx.storage.sql.exec(
        `UPDATE tournaments
         SET status = 'completed', champion_seed = ?, champion_team = ?, updated_at = ?
         WHERE tournament_code = ?`,
        winnerSeed,
        winnerTeam,
        now,
        tournamentCode,
      );
      logInfo("tournament_champion_crowned", { tournamentCode, championSeed: winnerSeed, championTeam: winnerTeam });
    } else {
      this.ctx.storage.sql.exec(
        "UPDATE tournaments SET updated_at = ? WHERE tournament_code = ?",
        now,
        tournamentCode,
      );
    }

    return {
      ok: true,
      championCrowned,
      tournament: this.readTournamentSnapshot(tournamentCode)!,
    };
  }

  // ── Retired-Cat Prestige Gauntlet ("Elite Four") RPCs ────────────

  async uploadGauntletDefender(
    req: UploadGauntletDefenderRequest,
  ): Promise<UploadGauntletDefenderResponse> {
    const now = Date.now();
    this.purgeExpiredSync(now);

    const defenderCode = this.allocateUniqueDefenderCode();
    const ownerToken = generateSecureToken();
    const ownerTokenHash = await sha256Hex(ownerToken);
    const computedTier = computeGauntletTier(req.cats);
    const tier: GauntletTier =
      req.tier === "prestige"
        ? "prestige"
        : computedTier === "prestige"
          ? "prestige"
          : req.tier === "veteran" && computedTier === "standard"
            ? "veteran"
            : computedTier;

    // Auto-detect any custom collars on uploaded cats and merge with declared customClasses
    const detectedFromCats = extractCustomClassesFromCats(req.cats);
    const classMap = new Map<string, string>();
    for (const c of [...(req.customClasses ?? []), ...detectedFromCats]) {
      const low = c.trim().toLowerCase();
      if (low && !classMap.has(low)) classMap.set(low, c.trim());
    }
    const customClasses = [...classMap.values()].sort((a, b) =>
      a.toLowerCase().localeCompare(b.toLowerCase()),
    );
    const contentHash =
      req.contentHash && req.contentHash !== DEFAULT_CONTENT_HASH
        ? req.contentHash
        : customClasses.length > 0
          ? await computeContentHashFromClasses(customClasses)
          : DEFAULT_CONTENT_HASH;

    let totalStatsSum = 0;
    let maxCatLevel = 1;
    for (const c of req.cats) {
      totalStatsSum += c.totalStats;
      if (c.level > maxCatLevel) maxCatLevel = c.level;
    }

    const expiresAt = now + DEFAULT_GAUNTLET_DEFENDER_TTL_MS;
    this.ctx.storage.sql.exec(
      `INSERT INTO gauntlet_defenders (
        defender_code, owner_token_hash, owner_name, squad_name, protocol, game_version,
        content_hash, custom_classes_json,
        tier, cat_count, total_stats_sum, max_cat_level, cats_json,
        wins, losses, rating, live_defense_room, created_at, updated_at, expires_at
      ) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, 0, 0, 1000, NULL, ?, ?, ?)`,
      defenderCode,
      ownerTokenHash,
      req.ownerName,
      req.squadName,
      req.protocol,
      req.gameVersion,
      contentHash,
      JSON.stringify(customClasses),
      tier,
      req.cats.length,
      totalStatsSum,
      maxCatLevel,
      JSON.stringify(req.cats),
      now,
      now,
      expiresAt,
    );

    await this.scheduleNextAlarm(now);
    const defender = this.readDefenderSnapshot(defenderCode, false)!;
    logInfo("gauntlet_defender_uploaded", {
      defenderCode,
      ownerName: req.ownerName,
      tier,
      contentHash,
      catCount: req.cats.length,
    });
    return { ok: true, defenderCode, ownerToken, tier, contentHash, customClasses, defender };
  }

  async listGauntletDefenders(filter: {
    protocol?: string;
    gameVersion?: string;
    tier?: GauntletTier;
    contentHash?: string;
    includeBlobs?: boolean;
  }): Promise<GauntletDefenderSnapshot[]> {
    const now = Date.now();
    this.purgeExpiredSync(now);

    const clauses: string[] = ["expires_at > ?"];
    const params: SqlStorageValue[] = [now];
    if (filter.protocol) {
      clauses.push("protocol = ?");
      params.push(filter.protocol);
    }
    if (filter.gameVersion) {
      clauses.push("game_version = ?");
      params.push(filter.gameVersion);
    }
    if (filter.tier) {
      clauses.push("tier = ?");
      params.push(filter.tier);
    }
    if (filter.contentHash) {
      clauses.push("content_hash = ?");
      params.push(filter.contentHash);
    }

    const rows = this.ctx.storage.sql
      .exec<GauntletDefenderRow>(
        `SELECT * FROM gauntlet_defenders
         WHERE ${clauses.join(" AND ")}
         ORDER BY rating DESC, wins DESC, created_at DESC
         LIMIT 50`,
        ...params,
      )
      .toArray();
    return rows.map((r) => this.buildDefenderSnapshot(r, filter.includeBlobs === true));
  }

  async getGauntletDefender(
    defenderCode: string,
    includeBlobs = true,
  ): Promise<GauntletDefenderSnapshot | null> {
    const now = Date.now();
    this.purgeExpiredSync(now);
    return this.readDefenderSnapshot(defenderCode, includeBlobs);
  }

  async removeGauntletDefenderWithToken(
    defenderCode: string,
    ownerToken: string,
  ): Promise<
    | { ok: true; defenderCode: string; status: "removed" }
    | { ok: false; status: number; code: string; message: string }
  > {
    const row = this.readDefenderRow(defenderCode);
    if (!row) {
      return {
        ok: false,
        status: 404,
        code: "DEFENDER_NOT_FOUND",
        message: "Gauntlet defender not found or expired",
      };
    }
    const valid = await verifyTokenHash(ownerToken, row.owner_token_hash);
    if (!valid) {
      return {
        ok: false,
        status: 403,
        code: "INVALID_OWNER_TOKEN",
        message: "Invalid ownerToken for defender",
      };
    }
    this.ctx.storage.sql.exec(
      "DELETE FROM gauntlet_defenders WHERE defender_code = ?",
      defenderCode,
    );
    await this.scheduleNextAlarm(Date.now());
    logInfo("gauntlet_defender_removed", { defenderCode });
    return { ok: true, defenderCode, status: "removed" };
  }

  async setGauntletLiveDefenseWithToken(
    defenderCode: string,
    ownerToken: string,
    roomCode: string | null,
  ): Promise<
    | { ok: true; defender: GauntletDefenderSnapshot }
    | { ok: false; status: number; code: string; message: string }
  > {
    const row = this.readDefenderRow(defenderCode);
    if (!row) {
      return {
        ok: false,
        status: 404,
        code: "DEFENDER_NOT_FOUND",
        message: "Gauntlet defender not found or expired",
      };
    }
    const valid = await verifyTokenHash(ownerToken, row.owner_token_hash);
    if (!valid) {
      return {
        ok: false,
        status: 403,
        code: "INVALID_OWNER_TOKEN",
        message: "Invalid ownerToken for defender",
      };
    }
    const now = Date.now();
    this.ctx.storage.sql.exec(
      "UPDATE gauntlet_defenders SET live_defense_room = ?, updated_at = ? WHERE defender_code = ?",
      roomCode,
      now,
      defenderCode,
    );
    return { ok: true, defender: this.readDefenderSnapshot(defenderCode, false)! };
  }

  async startGauntletRun(req: {
    protocol: string;
    gameVersion: string;
    challengerName: string;
    tier: GauntletTier;
    contentHash?: string;
    strictContentMatch?: boolean;
    excludeDefenderCode?: string;
    excludeOwnerToken?: string;
    stageCount?: number;
  }): Promise<
    | { ok: true; runId: string; run: GauntletRunSnapshot }
    | { ok: false; status: number; code: string; message: string }
  > {
    const now = Date.now();
    this.purgeExpiredSync(now);

    const stageCount = Math.max(1, Math.min(5, req.stageCount ?? 5));
    const excludeHash = req.excludeOwnerToken ? await sha256Hex(req.excludeOwnerToken) : null;
    const challengerHash = req.contentHash || DEFAULT_CONTENT_HASH;
    const strictContent = req.strictContentMatch === true;

    const isContentCompatible = (d: GauntletDefenderRow): boolean => {
      const defHash = d.content_hash || DEFAULT_CONTENT_HASH;
      if (challengerHash === DEFAULT_CONTENT_HASH) {
        // Vanilla challengers NEVER pull modded custom-class defenders
        return defHash === DEFAULT_CONTENT_HASH;
      }
      if (strictContent) {
        return defHash === challengerHash;
      }
      // Modded challengers can fight matching-modpack defenders OR vanilla defenders
      return defHash === challengerHash || defHash === DEFAULT_CONTENT_HASH;
    };

    const filterEligible = (rows: GauntletDefenderRow[]) =>
      rows
        .filter(
          (d) =>
            d.defender_code !== req.excludeDefenderCode &&
            (!excludeHash || d.owner_token_hash !== excludeHash) &&
            isContentCompatible(d),
        )
        .sort((a, b) => {
          // Prioritize exact modpack match when challenger is modded
          if (challengerHash !== DEFAULT_CONTENT_HASH) {
            const aMatch = (a.content_hash || DEFAULT_CONTENT_HASH) === challengerHash ? 1 : 0;
            const bMatch = (b.content_hash || DEFAULT_CONTENT_HASH) === challengerHash ? 1 : 0;
            if (aMatch !== bMatch) return bMatch - aMatch;
          }
          return b.rating - a.rating || b.wins - a.wins || b.created_at - a.created_at;
        });

    let candidates = filterEligible(
      this.ctx.storage.sql
        .exec<GauntletDefenderRow>(
          `SELECT * FROM gauntlet_defenders
           WHERE protocol = ? AND game_version = ? AND tier = ? AND expires_at > ?
           ORDER BY rating DESC, wins DESC, created_at DESC
           LIMIT 50`,
          req.protocol,
          req.gameVersion,
          req.tier,
          now,
        )
        .toArray(),
    );

    if (candidates.length === 0) {
      candidates = filterEligible(
        this.ctx.storage.sql
          .exec<GauntletDefenderRow>(
            `SELECT * FROM gauntlet_defenders
             WHERE protocol = ? AND game_version = ? AND expires_at > ?
             ORDER BY rating DESC, wins DESC, created_at DESC
             LIMIT 50`,
            req.protocol,
            req.gameVersion,
            now,
          )
          .toArray(),
      );
    }

    if (candidates.length === 0) {
      return {
        ok: false,
        status: 409,
        code: "NO_DEFENDERS_AVAILABLE",
        message: "No eligible uploaded defenders exist yet; use local offline Gauntlet squads or upload defenders first",
      };
    }

    const champion = candidates[0]!;
    const elitePool = candidates.slice(1).sort((a, b) => a.rating - b.rating);
    const arenaOrder = ["open_pit", "four_pillars", "twin_bridges", "four_pillars", "twin_bridges"];
    const stages: GauntletStageSummary[] = [];

    for (let idx = 0; idx < stageCount; idx++) {
      const isChamp = idx === stageCount - 1;
      const picked = isChamp
        ? champion
        : elitePool.length > 0
          ? elitePool[idx % elitePool.length]!
          : champion;
      const snap = this.buildDefenderSnapshot(picked, true);
      stages.push({
        stage: idx + 1,
        role: isChamp ? "champion" : "elite",
        arena: arenaOrder[idx % arenaOrder.length]!,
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

    const runId = crypto.randomUUID();
    const expiresAt = now + DEFAULT_GAUNTLET_RUN_TTL_MS;
    this.ctx.storage.sql.exec(
      `INSERT INTO gauntlet_runs (
        run_id, challenger_name, protocol, game_version, tier, current_stage, status,
        stages_json, created_at, updated_at, expires_at
      ) VALUES (?, ?, ?, ?, ?, 1, 'active', ?, ?, ?, ?)`,
      runId,
      req.challengerName,
      req.protocol,
      req.gameVersion,
      req.tier,
      JSON.stringify(stages),
      now,
      now,
      expiresAt,
    );

    await this.scheduleNextAlarm(now);
    const run = this.readGauntletRunSnapshot(runId)!;
    logInfo("gauntlet_run_started", { runId, challengerName: req.challengerName, tier: req.tier, stages: stageCount });
    return { ok: true, runId, run };
  }

  async getGauntletRun(runId: string): Promise<GauntletRunSnapshot | null> {
    const now = Date.now();
    this.purgeExpiredSync(now);
    return this.readGauntletRunSnapshot(runId);
  }

  async reportGauntletStage(
    runId: string,
    stageNum: number,
    won: boolean,
  ): Promise<
    | {
        ok: true;
        gauntletCleared: boolean;
        defenderWins: number;
        defenderLosses: number;
        defenderRating: number;
        run: GauntletRunSnapshot;
      }
    | { ok: false; status: number; code: string; message: string }
  > {
    const now = Date.now();
    this.purgeExpiredSync(now);
    const row = this.readGauntletRunRow(runId);
    if (!row) {
      return { ok: false, status: 404, code: "RUN_NOT_FOUND", message: "Gauntlet run not found or expired" };
    }
    if (row.status !== "active") {
      return { ok: false, status: 409, code: "RUN_NOT_ACTIVE", message: `Gauntlet run is already ${row.status}` };
    }
    if (stageNum !== row.current_stage) {
      return {
        ok: false,
        status: 409,
        code: "STAGE_MISMATCH",
        message: `Expected report for stage ${row.current_stage}, got ${stageNum}`,
      };
    }

    const stages = this.parseGauntletStages(row.stages_json);
    const cur = stages[stageNum - 1];
    if (!cur) {
      return { ok: false, status: 400, code: "INVALID_STAGE", message: "Stage out of range" };
    }

    let defWins = 0;
    let defLosses = 0;
    let defRating = cur.rating;
    const defRow = this.readDefenderRow(cur.defenderCode);
    if (defRow) {
      defWins = won ? defRow.wins : defRow.wins + 1;
      defLosses = won ? defRow.losses + 1 : defRow.losses;
      defRating = won
        ? Math.max(600, defRow.rating - 12)
        : Math.min(3000, defRow.rating + 16);
      this.ctx.storage.sql.exec(
        `UPDATE gauntlet_defenders
         SET wins = ?, losses = ?, rating = ?, updated_at = ?, expires_at = ?
         WHERE defender_code = ?`,
        defWins,
        defLosses,
        defRating,
        now,
        now + DEFAULT_GAUNTLET_DEFENDER_TTL_MS,
        cur.defenderCode,
      );
    }

    cur.status = won ? "won" : "lost";
    cur.rating = defRating;
    let nextStage = row.current_stage;
    let nextStatus: "active" | "cleared" | "failed" = "active";
    let gauntletCleared = false;
    if (won) {
      if (stageNum >= stages.length) {
        nextStatus = "cleared";
        gauntletCleared = true;
      } else {
        nextStage = stageNum + 1;
      }
    } else {
      nextStatus = "failed";
    }

    this.ctx.storage.sql.exec(
      `UPDATE gauntlet_runs
       SET current_stage = ?, status = ?, stages_json = ?, updated_at = ?
       WHERE run_id = ?`,
      nextStage,
      nextStatus,
      JSON.stringify(stages),
      now,
      runId,
    );

    const run = this.readGauntletRunSnapshot(runId)!;
    logInfo("gauntlet_stage_reported", { runId, stage: stageNum, won, nextStatus, defenderCode: cur.defenderCode });
    return {
      ok: true,
      gauntletCleared,
      defenderWins: defWins,
      defenderLosses: defLosses,
      defenderRating: defRating,
      run,
    };
  }

  override async alarm(): Promise<void> {
    const now = Date.now();
    const purged = this.purgeExpiredSync(now);
    if (
      purged.tickets > 0 ||
      purged.rooms > 0 ||
      purged.rateLimits > 0 ||
      purged.raids > 0 ||
      purged.tournaments > 0 ||
      purged.gauntletDefenders > 0 ||
      purged.gauntletRuns > 0
    ) {
      logInfo("queue_alarm_purged", purged);
    }
    await this.scheduleNextAlarm(now);
  }

  private purgeExpiredSync(now: number): {
    tickets: number;
    rooms: number;
    rateLimits: number;
    raids: number;
    tournaments: number;
    gauntletDefenders: number;
    gauntletRuns: number;
  } {
    const expiredTicketCount = this.ctx.storage.sql
      .exec<{ cnt: number }>("SELECT COUNT(*) AS cnt FROM queue_tickets WHERE expires_at <= ?", now)
      .one().cnt;
    if (expiredTicketCount > 0) {
      this.ctx.storage.sql.exec("DELETE FROM queue_tickets WHERE expires_at <= ?", now);
    }

    const expiredRoomCount = this.ctx.storage.sql
      .exec<{ cnt: number }>("SELECT COUNT(*) AS cnt FROM rooms WHERE expires_at <= ?", now)
      .one().cnt;
    if (expiredRoomCount > 0) {
      this.ctx.storage.sql.exec("DELETE FROM rooms WHERE expires_at <= ?", now);
    }

    const expiredRateLimitCount = this.ctx.storage.sql
      .exec<{ cnt: number }>("SELECT COUNT(*) AS cnt FROM http_rate_limits WHERE expires_at <= ?", now)
      .one().cnt;
    if (expiredRateLimitCount > 0) {
      this.ctx.storage.sql.exec("DELETE FROM http_rate_limits WHERE expires_at <= ?", now);
    }

    const expiredRaidCodes = this.ctx.storage.sql
      .exec<{ raid_code: string }>("SELECT raid_code FROM raid_events WHERE expires_at <= ?", now)
      .toArray();
    for (const r of expiredRaidCodes) {
      this.ctx.storage.sql.exec("DELETE FROM raid_participants WHERE raid_code = ?", r.raid_code);
      this.ctx.storage.sql.exec("DELETE FROM raid_feed WHERE raid_code = ?", r.raid_code);
      this.ctx.storage.sql.exec("DELETE FROM raid_events WHERE raid_code = ?", r.raid_code);
    }

    const expiredTourneyCodes = this.ctx.storage.sql
      .exec<{ tournament_code: string }>(
        "SELECT tournament_code FROM tournaments WHERE expires_at <= ?",
        now,
      )
      .toArray();
    for (const t of expiredTourneyCodes) {
      this.ctx.storage.sql.exec(
        "DELETE FROM tournament_entrants WHERE tournament_code = ?",
        t.tournament_code,
      );
      this.ctx.storage.sql.exec(
        "DELETE FROM tournament_matches WHERE tournament_code = ?",
        t.tournament_code,
      );
      this.ctx.storage.sql.exec(
        "DELETE FROM tournaments WHERE tournament_code = ?",
        t.tournament_code,
      );
    }

    const expiredDefCount = this.ctx.storage.sql
      .exec<{ cnt: number }>("SELECT COUNT(*) AS cnt FROM gauntlet_defenders WHERE expires_at <= ?", now)
      .one().cnt;
    if (expiredDefCount > 0) {
      this.ctx.storage.sql.exec("DELETE FROM gauntlet_defenders WHERE expires_at <= ?", now);
    }

    const expiredRunCount = this.ctx.storage.sql
      .exec<{ cnt: number }>("SELECT COUNT(*) AS cnt FROM gauntlet_runs WHERE expires_at <= ?", now)
      .one().cnt;
    if (expiredRunCount > 0) {
      this.ctx.storage.sql.exec("DELETE FROM gauntlet_runs WHERE expires_at <= ?", now);
    }

    return {
      tickets: expiredTicketCount,
      rooms: expiredRoomCount,
      rateLimits: expiredRateLimitCount,
      raids: expiredRaidCodes.length,
      tournaments: expiredTourneyCodes.length,
      gauntletDefenders: expiredDefCount,
      gauntletRuns: expiredRunCount,
    };
  }

  private async scheduleNextAlarm(now: number): Promise<void> {
    const nextTicket = this.ctx.storage.sql
      .exec<MinExpiryRow>("SELECT MIN(expires_at) AS min_exp FROM queue_tickets")
      .one().min_exp;
    const nextRoom = this.ctx.storage.sql
      .exec<MinExpiryRow>("SELECT MIN(expires_at) AS min_exp FROM rooms")
      .one().min_exp;
    const nextRateLimit = this.ctx.storage.sql
      .exec<MinExpiryRow>("SELECT MIN(expires_at) AS min_exp FROM http_rate_limits")
      .one().min_exp;
    const nextRaid = this.ctx.storage.sql
      .exec<MinExpiryRow>("SELECT MIN(expires_at) AS min_exp FROM raid_events")
      .one().min_exp;
    const nextTournament = this.ctx.storage.sql
      .exec<MinExpiryRow>("SELECT MIN(expires_at) AS min_exp FROM tournaments")
      .one().min_exp;
    const nextDefender = this.ctx.storage.sql
      .exec<MinExpiryRow>("SELECT MIN(expires_at) AS min_exp FROM gauntlet_defenders")
      .one().min_exp;
    const nextRun = this.ctx.storage.sql
      .exec<MinExpiryRow>("SELECT MIN(expires_at) AS min_exp FROM gauntlet_runs")
      .one().min_exp;

    let earliest: number | null = null;
    for (const candidate of [
      nextTicket,
      nextRoom,
      nextRateLimit,
      nextRaid,
      nextTournament,
      nextDefender,
      nextRun,
    ]) {
      if (candidate !== null && (earliest === null || candidate < earliest)) {
        earliest = candidate;
      }
    }

    if (earliest === null) {
      await this.ctx.storage.deleteAlarm();
      return;
    }

    await this.ctx.storage.setAlarm(Math.max(now + 1_000, earliest));
  }

  private readRaidRow(raidCode: string): RaidEventRow | null {
    const rows = this.ctx.storage.sql
      .exec<RaidEventRow>("SELECT * FROM raid_events WHERE raid_code = ?", raidCode)
      .toArray();
    return rows[0] ?? null;
  }

  private readRaidSnapshot(raidCode: string): RaidSnapshot | null {
    const row = this.readRaidRow(raidCode);
    return row ? this.buildRaidSnapshotFromRow(row) : null;
  }

  private parseRaidPhases(raw: string): RaidPhaseDef[] {
    try {
      const parsed = JSON.parse(raw) as unknown;
      if (Array.isArray(parsed) && parsed.length > 0) {
        return parsed as RaidPhaseDef[];
      }
    } catch {
      // Fallback
    }
    return [{ hpPct: 100, name: "Awakening", modifier: "none" }];
  }

  private parseRaidBuffs(raw: string): RaidBuffEntry[] {
    try {
      const parsed = JSON.parse(raw) as unknown;
      if (Array.isArray(parsed)) {
        return parsed as RaidBuffEntry[];
      }
    } catch {
      // Fallback
    }
    return [];
  }

  private buildRaidSnapshotFromRow(row: RaidEventRow): RaidSnapshot {
    const phases = this.parseRaidPhases(row.phases_json);
    const resolved = resolveRaidPhase(row.current_hp, row.max_hp, phases);
    const participants: RaidParticipantSummary[] = this.ctx.storage.sql
      .exec<RaidParticipantRow>(
        `SELECT * FROM raid_participants
         WHERE raid_code = ?
         ORDER BY damage_dealt DESC, joined_at ASC
         LIMIT 50`,
        row.raid_code,
      )
      .toArray()
      .map((p) => ({
        playerName: p.player_name,
        squadName: p.squad_name,
        damageDealt: p.damage_dealt,
        turnsReported: p.turns_reported,
        joinedAt: p.joined_at,
        lastActiveAt: p.last_active_at,
      }));

    const feedRows = this.ctx.storage.sql
      .exec<RaidFeedRow>(
        `SELECT * FROM raid_feed WHERE raid_code = ? ORDER BY seq DESC LIMIT 20`,
        row.raid_code,
      )
      .toArray()
      .reverse();

    const recentEvents: RaidFeedEvent[] = feedRows.map((f) => ({
      seq: f.seq,
      kind: f.kind as RaidFeedEvent["kind"],
      actor: f.actor,
      summary: f.summary,
      ...(f.damage !== null ? { damage: f.damage } : {}),
      ...(f.phase_index !== null ? { phaseIndex: f.phase_index } : {}),
      createdAt: f.created_at,
    }));

    return {
      raidCode: row.raid_code,
      bossName: row.boss_name,
      bossPreset: row.boss_preset,
      protocol: row.protocol,
      arena: row.arena,
      gameVersion: row.game_version,
      hostName: row.host_name,
      status: row.status as RaidSnapshot["status"],
      isPublic: row.is_public === 1,
      maxHp: row.max_hp,
      currentHp: row.current_hp,
      totalDamage: row.total_damage,
      hpPercent: row.max_hp > 0 ? Math.round((row.current_hp * 1000) / row.max_hp) / 10 : 0,
      phaseIndex: resolved.index,
      phaseName: resolved.phase.name,
      activeModifier: resolved.phase.modifier,
      enrageTurn: row.enrage_turn,
      phases,
      participantCount: participants.length,
      participants,
      squadBuffs: this.parseRaidBuffs(row.buffs_json),
      recentEvents,
      ...(row.defeated_by ? { defeatedBy: row.defeated_by } : {}),
      createdAt: row.created_at,
      expiresAt: row.expires_at,
    };
  }

  private readTournamentRow(tournamentCode: string): TournamentRow | null {
    const rows = this.ctx.storage.sql
      .exec<TournamentRow>("SELECT * FROM tournaments WHERE tournament_code = ?", tournamentCode)
      .toArray();
    return rows[0] ?? null;
  }

  private readTournamentSnapshot(tournamentCode: string): TournamentSnapshot | null {
    const row = this.readTournamentRow(tournamentCode);
    return row ? this.buildTournamentSnapshotFromRow(row) : null;
  }

  private parseArenaPool(raw: string): string[] {
    try {
      const parsed = JSON.parse(raw) as unknown;
      if (Array.isArray(parsed) && parsed.length > 0) {
        return parsed.map(String);
      }
    } catch {
      // Fallback
    }
    return ["open_pit", "four_pillars", "twin_bridges"];
  }

  private buildTournamentSnapshotFromRow(row: TournamentRow): TournamentSnapshot {
    const entrants: TournamentEntrant[] = this.ctx.storage.sql
      .exec<TournamentEntrantRow>(
        "SELECT * FROM tournament_entrants WHERE tournament_code = ? ORDER BY seed ASC",
        row.tournament_code,
      )
      .toArray()
      .map((e) => ({
        seed: e.seed,
        playerName: e.player_name,
        teamName: e.team_name,
        joinedAt: e.joined_at,
      }));

    const matches: TournamentMatch[] = this.ctx.storage.sql
      .exec<TournamentMatchRow>(
        "SELECT * FROM tournament_matches WHERE tournament_code = ? ORDER BY round ASC, slot ASC",
        row.tournament_code,
      )
      .toArray()
      .map((m) => ({
        matchId: m.match_id,
        round: m.round,
        slot: m.slot,
        arena: m.arena,
        seedA: m.seed_a,
        seedB: m.seed_b,
        teamA: m.team_a,
        teamB: m.team_b,
        roomCode: m.room_code,
        spectateWsPath: m.room_code ? buildSpectateWsPath(m.room_code, "Spectator") : null,
        winnerSeed: m.winner_seed,
        winnerTeam: m.winner_team,
        turns: m.turns,
        reason: m.reason,
        status: m.status as TournamentMatch["status"],
      }));

    return {
      tournamentCode: row.tournament_code,
      name: row.name,
      protocol: row.protocol,
      format: row.format,
      ruleset: row.ruleset,
      gameVersion: row.game_version,
      hostName: row.host_name,
      status: row.status as TournamentSnapshot["status"],
      isPublic: row.is_public === 1,
      maxEntrants: row.max_entrants,
      entrantCount: entrants.length,
      arenaPool: this.parseArenaPool(row.arena_pool_json),
      entrants,
      matches,
      championSeed: row.champion_seed,
      championTeam: row.champion_team,
      createdAt: row.created_at,
      expiresAt: row.expires_at,
    };
  }

  private seedEmptyBracketMatches(
    tournamentCode: string,
    bracketSize: number,
    arenaPool: string[],
  ): void {
    const safePool = arenaPool.length > 0 ? arenaPool : ["open_pit", "four_pillars", "twin_bridges"];
    let matchId = 1;
    let round = 1;
    let matchesInRound = Math.max(1, Math.floor(bracketSize / 2));
    while (matchesInRound >= 1) {
      const arena = safePool[(round - 1) % safePool.length]!;
      for (let slot = 1; slot <= matchesInRound; slot++) {
        this.ctx.storage.sql.exec(
          `INSERT INTO tournament_matches (
            tournament_code, match_id, round, slot, arena,
            seed_a, seed_b, team_a, team_b, room_code,
            winner_seed, winner_team, turns, reason, status
          ) VALUES (?, ?, ?, ?, ?, NULL, NULL, NULL, NULL, NULL, NULL, NULL, 0, NULL, 'waiting')`,
          tournamentCode,
          matchId,
          round,
          slot,
          arena,
        );
        matchId++;
      }
      if (matchesInRound === 1) break;
      matchesInRound = Math.floor(matchesInRound / 2);
      round++;
    }
  }

  private advanceWinnerIntoNextRound(
    tournamentCode: string,
    round: number,
    slot: number,
    winnerSeed: number,
    winnerTeam: string,
  ): boolean {
    const nextRound = round + 1;
    const nextSlot = Math.floor((slot + 1) / 2);
    const nextRows = this.ctx.storage.sql
      .exec<TournamentMatchRow>(
        "SELECT * FROM tournament_matches WHERE tournament_code = ? AND round = ? AND slot = ?",
        tournamentCode,
        nextRound,
        nextSlot,
      )
      .toArray();
    const nextMatch = nextRows[0];
    if (!nextMatch) {
      return false;
    }

    if (slot % 2 === 1) {
      const ready = nextMatch.seed_b !== null;
      this.ctx.storage.sql.exec(
        `UPDATE tournament_matches
         SET seed_a = ?, team_a = ?, status = CASE WHEN ? = 1 THEN 'pending' ELSE status END
         WHERE tournament_code = ? AND match_id = ?`,
        winnerSeed,
        winnerTeam,
        ready ? 1 : 0,
        tournamentCode,
        nextMatch.match_id,
      );
    } else {
      const ready = nextMatch.seed_a !== null;
      this.ctx.storage.sql.exec(
        `UPDATE tournament_matches
         SET seed_b = ?, team_b = ?, status = CASE WHEN ? = 1 THEN 'pending' ELSE status END
         WHERE tournament_code = ? AND match_id = ?`,
        winnerSeed,
        winnerTeam,
        ready ? 1 : 0,
        tournamentCode,
        nextMatch.match_id,
      );
    }
    return true;
  }

  private allocateUniqueRaidCode(): string {
    for (let attempt = 0; attempt < 32; attempt++) {
      const candidate = generateRoomCode();
      const conflict = this.ctx.storage.sql
        .exec<{ raid_code: string }>("SELECT raid_code FROM raid_events WHERE raid_code = ?", candidate)
        .toArray();
      if (conflict.length === 0) {
        return candidate;
      }
    }
    throw new Error("Unable to allocate unique 4-character raid code");
  }

  private allocateUniqueTournamentCode(): string {
    for (let attempt = 0; attempt < 32; attempt++) {
      const candidate = generateRoomCode();
      const conflict = this.ctx.storage.sql
        .exec<{ tournament_code: string }>(
          "SELECT tournament_code FROM tournaments WHERE tournament_code = ?",
          candidate,
        )
        .toArray();
      if (conflict.length === 0) {
        return candidate;
      }
    }
    throw new Error("Unable to allocate unique 4-character tournament code");
  }

  private readDefenderRow(defenderCode: string): GauntletDefenderRow | null {
    const rows = this.ctx.storage.sql
      .exec<GauntletDefenderRow>(
        "SELECT * FROM gauntlet_defenders WHERE defender_code = ?",
        defenderCode,
      )
      .toArray();
    return rows[0] ?? null;
  }

  private parseDefenderCats(raw: string, includeBlobs: boolean): GauntletCatSummary[] {
    try {
      const parsed = JSON.parse(raw) as unknown;
      if (Array.isArray(parsed)) {
        return (parsed as GauntletCatSummary[]).map((c) =>
          includeBlobs
            ? { ...c }
            : {
                name: c.name,
                collar: c.collar,
                level: c.level,
                totalStats: c.totalStats,
                prestigeRank: c.prestigeRank,
              },
        );
      }
    } catch {
      // Fallback
    }
    return [];
  }

  private parseCustomClassesJson(raw: string | undefined): string[] {
    if (!raw) return [];
    try {
      const parsed = JSON.parse(raw) as unknown;
      if (Array.isArray(parsed)) {
        return parsed.filter((x): x is string => typeof x === "string");
      }
    } catch {
      // Ignore malformed JSON
    }
    return [];
  }

  private buildDefenderSnapshot(
    row: GauntletDefenderRow,
    includeBlobs: boolean,
  ): GauntletDefenderSnapshot {
    return {
      defenderCode: row.defender_code,
      ownerName: row.owner_name,
      squadName: row.squad_name,
      protocol: row.protocol,
      gameVersion: row.game_version,
      contentHash: row.content_hash || DEFAULT_CONTENT_HASH,
      customClasses: this.parseCustomClassesJson(row.custom_classes_json),
      tier: row.tier as GauntletTier,
      catCount: row.cat_count,
      totalStatsSum: row.total_stats_sum,
      maxCatLevel: row.max_cat_level,
      cats: this.parseDefenderCats(row.cats_json, includeBlobs),
      wins: row.wins,
      losses: row.losses,
      rating: row.rating,
      liveDefenseRoom: row.live_defense_room,
      createdAt: row.created_at,
      updatedAt: row.updated_at,
      expiresAt: row.expires_at,
    };
  }

  private readDefenderSnapshot(
    defenderCode: string,
    includeBlobs: boolean,
  ): GauntletDefenderSnapshot | null {
    const row = this.readDefenderRow(defenderCode);
    return row ? this.buildDefenderSnapshot(row, includeBlobs) : null;
  }

  private readGauntletRunRow(runId: string): GauntletRunRow | null {
    const rows = this.ctx.storage.sql
      .exec<GauntletRunRow>("SELECT * FROM gauntlet_runs WHERE run_id = ?", runId)
      .toArray();
    return rows[0] ?? null;
  }

  private parseGauntletStages(raw: string): GauntletStageSummary[] {
    try {
      const parsed = JSON.parse(raw) as unknown;
      if (Array.isArray(parsed)) return parsed as GauntletStageSummary[];
    } catch {
      // Fallback
    }
    return [];
  }

  private readGauntletRunSnapshot(runId: string): GauntletRunSnapshot | null {
    const row = this.readGauntletRunRow(runId);
    if (!row) return null;
    const stages = this.parseGauntletStages(row.stages_json);
    return {
      runId: row.run_id,
      challengerName: row.challenger_name,
      protocol: row.protocol,
      gameVersion: row.game_version,
      tier: row.tier as GauntletTier,
      currentStage: row.current_stage,
      totalStages: stages.length,
      status: row.status as GauntletRunSnapshot["status"],
      stages,
      createdAt: row.created_at,
      expiresAt: row.expires_at,
    };
  }

  private allocateUniqueDefenderCode(): string {
    for (let attempt = 0; attempt < 32; attempt++) {
      const candidate = generateRoomCode();
      const conflict = this.ctx.storage.sql
        .exec<{ defender_code: string }>(
          "SELECT defender_code FROM gauntlet_defenders WHERE defender_code = ?",
          candidate,
        )
        .toArray();
      if (conflict.length === 0) return candidate;
    }
    throw new Error("Unable to allocate unique 4-character defender code");
  }

  private allocateUniqueRoomCode(): string {
    for (let attempt = 0; attempt < 32; attempt++) {
      const candidate = generateRoomCode();
      const conflict = this.ctx.storage.sql
        .exec<{ room_code: string }>("SELECT room_code FROM rooms WHERE room_code = ?", candidate)
        .toArray();
      if (conflict.length === 0) {
        return candidate;
      }
    }
    throw new Error("Unable to allocate unique 4-character room code");
  }
}
