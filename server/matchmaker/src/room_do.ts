import { DurableObject } from "cloudflare:workers";
import {
  ACTIVE_ROOM_IDLE_TTL_MS,
  DEFAULT_CONTENT_HASH,
  DEFAULT_MAX_SPECTATORS,
  RATE_LIMIT_MAX_BYTES_PER_WINDOW,
  RATE_LIMIT_MAX_FRAMES_PER_WINDOW,
  RATE_LIMIT_MAX_STRIKES,
  RATE_LIMIT_WINDOW_MS,
  SEAT_RESERVATION_TTL_MS,
  UNCONNECTED_ROOM_TTL_MS,
  buildSpectateWsPath,
  errorResponse,
  logError,
  logInfo,
  normalizeGameVersion,
  parseClientWebSocketMessage,
  utf8ByteLength,
  validatePlayerName,
  validateProtocol,
  validateSeat,
  verifyTokenHash,
  type PeerSummary,
  type RoomInitConfig,
  type RoomStatusSnapshot,
  type ServerControlFrame,
} from "./protocol.ts";

interface RoomMetaRow extends Record<string, SqlStorageValue> {
  room_code: string;
  protocol: string;
  mode: string;
  arena: string;
  host_name: string;
  game_version: string;
  content_hash: string;
  custom_classes_json: string;
  max_players: number;
  is_public: number;
  allow_spectators: number;
  max_spectators: number;
  host_token_hash: string;
  created_at: number;
  updated_at: number;
  ever_connected: number;
}

interface SeatTokenRow extends Record<string, SqlStorageValue> {
  seat: number;
  token_hash: string;
  player_name: string;
  created_at: number;
}

interface WsAttachment {
  seat: number;
  role?: "player" | "spectator";
  playerName: string;
  host: boolean;
  joinedAt: number;
  rateWindowStart: number;
  rateFrames: number;
  rateBytes: number;
  strikes: number;
}

export class GameRoomDO extends DurableObject<Env> {
  constructor(ctx: DurableObjectState, env: Env) {
    super(ctx, env);
    ctx.blockConcurrencyWhile(async () => {
      this.ctx.storage.sql.exec(`
        CREATE TABLE IF NOT EXISTS room_meta (
          id INTEGER PRIMARY KEY CHECK (id = 1),
          room_code TEXT NOT NULL,
          protocol TEXT NOT NULL,
          mode TEXT NOT NULL,
          arena TEXT NOT NULL,
          host_name TEXT NOT NULL,
          game_version TEXT NOT NULL,
          max_players INTEGER NOT NULL,
          is_public INTEGER NOT NULL,
          allow_spectators INTEGER NOT NULL DEFAULT 1,
          max_spectators INTEGER NOT NULL DEFAULT 16,
          host_token_hash TEXT NOT NULL,
          created_at INTEGER NOT NULL,
          updated_at INTEGER NOT NULL,
          ever_connected INTEGER NOT NULL DEFAULT 0
        );
        CREATE TABLE IF NOT EXISTS seat_tokens (
          seat INTEGER PRIMARY KEY,
          token_hash TEXT NOT NULL,
          player_name TEXT NOT NULL,
          created_at INTEGER NOT NULL
        );
      `);

      // Forward-compatible migration for existing v0.7.0 room DO SQLite instances
      const cols = new Set(
        this.ctx.storage.sql
          .exec<{ name: string }>("PRAGMA table_info(room_meta)")
          .toArray()
          .map((c) => c.name),
      );
      if (!cols.has("allow_spectators")) {
        this.ctx.storage.sql.exec(
          "ALTER TABLE room_meta ADD COLUMN allow_spectators INTEGER NOT NULL DEFAULT 1",
        );
      }
      if (!cols.has("max_spectators")) {
        this.ctx.storage.sql.exec(
          `ALTER TABLE room_meta ADD COLUMN max_spectators INTEGER NOT NULL DEFAULT ${DEFAULT_MAX_SPECTATORS}`,
        );
      }
      if (!cols.has("content_hash")) {
        this.ctx.storage.sql.exec(
          `ALTER TABLE room_meta ADD COLUMN content_hash TEXT NOT NULL DEFAULT '${DEFAULT_CONTENT_HASH}'`,
        );
      }
      if (!cols.has("custom_classes_json")) {
        this.ctx.storage.sql.exec(
          "ALTER TABLE room_meta ADD COLUMN custom_classes_json TEXT NOT NULL DEFAULT '[]'",
        );
      }
    });
  }

  async initRoom(config: RoomInitConfig): Promise<RoomStatusSnapshot> {
    const now = Date.now();
    const allowSpectators = config.allowSpectators !== false;
    const maxSpectators = config.maxSpectators ?? DEFAULT_MAX_SPECTATORS;
    const contentHash = config.contentHash ?? DEFAULT_CONTENT_HASH;
    const customClasses = config.customClasses ?? [];
    this.ctx.storage.sql.exec("DELETE FROM seat_tokens");
    this.ctx.storage.sql.exec("DELETE FROM room_meta");
    this.ctx.storage.sql.exec(
      `INSERT INTO room_meta (
        id, room_code, protocol, mode, arena, host_name, game_version,
        content_hash, custom_classes_json,
        max_players, is_public, allow_spectators, max_spectators,
        host_token_hash, created_at, updated_at, ever_connected
      ) VALUES (1, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, 0)`,
      config.roomCode,
      config.protocol,
      config.mode,
      config.arena,
      config.hostName,
      config.gameVersion,
      contentHash,
      JSON.stringify(customClasses),
      config.maxPlayers,
      config.isPublic ? 1 : 0,
      allowSpectators ? 1 : 0,
      maxSpectators,
      config.hostTokenHash,
      now,
      now,
    );

    this.ctx.storage.sql.exec(
      `INSERT INTO seat_tokens (seat, token_hash, player_name, created_at)
       VALUES (1, ?, ?, ?)`,
      config.hostTokenHash,
      config.hostName,
      now,
    );

    if (config.reservedSeats) {
      for (const reservation of config.reservedSeats) {
        if (reservation.seat >= 2 && reservation.seat <= config.maxPlayers) {
          this.ctx.storage.sql.exec(
            `INSERT OR REPLACE INTO seat_tokens (seat, token_hash, player_name, created_at)
             VALUES (?, ?, ?, ?)`,
            reservation.seat,
            reservation.tokenHash,
            reservation.playerName,
            now,
          );
        }
      }
    }

    await this.ctx.storage.setAlarm(now + UNCONNECTED_ROOM_TTL_MS);
    logInfo("room_initialized", {
      roomCode: config.roomCode,
      protocol: config.protocol,
      mode: config.mode,
      gameVersion: config.gameVersion,
      maxPlayers: config.maxPlayers,
      isPublic: config.isPublic,
    });

    return this.buildSnapshot(this.readMeta()!, []);
  }

  async getStatus(): Promise<RoomStatusSnapshot | null> {
    const meta = this.readMeta();
    if (!meta) {
      return null;
    }
    const peers = this.collectPeers();
    return this.buildSnapshot(meta, peers);
  }

  async touchHeartbeat(): Promise<RoomStatusSnapshot | null> {
    const meta = this.readMeta();
    if (!meta) {
      return null;
    }
    const now = Date.now();
    this.ctx.storage.sql.exec("UPDATE room_meta SET updated_at = ? WHERE id = 1", now);
    const ttl = meta.ever_connected === 1 ? ACTIVE_ROOM_IDLE_TTL_MS : UNCONNECTED_ROOM_TTL_MS;
    await this.ctx.storage.setAlarm(now + ttl);
    return this.buildSnapshot({ ...meta, updated_at: now }, this.collectPeers());
  }

  async validateJoinAttempt(options: {
    protocol?: string;
    gameVersion?: string;
    contentHash?: string;
    allowModMismatch?: boolean;
    playerName: string;
  }): Promise<
    | { ok: true; snapshot: RoomStatusSnapshot; suggestedSeat: number }
    | { ok: false; status: number; code: string; message: string }
  > {
    const meta = this.readMeta();
    if (!meta) {
      return { ok: false, status: 404, code: "ROOM_NOT_FOUND", message: "Room does not exist or has closed" };
    }
    if (options.protocol && options.protocol !== meta.protocol) {
      return {
        ok: false,
        status: 409,
        code: "PROTOCOL_MISMATCH",
        message: `Room requires protocol '${meta.protocol}' (got '${options.protocol}')`,
      };
    }
    if (options.gameVersion && options.gameVersion !== meta.game_version) {
      return {
        ok: false,
        status: 409,
        code: "VERSION_MISMATCH",
        message: `Room requires gameVersion '${meta.game_version}' (got '${options.gameVersion}')`,
      };
    }
    const roomContentHash = meta.content_hash || DEFAULT_CONTENT_HASH;
    const joinContentHash = options.contentHash ?? DEFAULT_CONTENT_HASH;
    if (!options.allowModMismatch && (roomContentHash !== DEFAULT_CONTENT_HASH || options.contentHash !== undefined)) {
      if (joinContentHash !== roomContentHash) {
        const reqClasses = this.parseCustomClasses(meta.custom_classes_json);
        const classNote = reqClasses.length > 0 ? ` (custom classes: ${reqClasses.join(", ")})` : "";
        return {
          ok: false,
          status: 409,
          code: "CONTENT_MISMATCH",
          message: `Room requires contentHash '${roomContentHash}'${classNote} (got '${joinContentHash}')`,
        };
      }
    }
    const peers = this.collectPeers();
    if (peers.length >= meta.max_players) {
      return { ok: false, status: 409, code: "ROOM_FULL", message: "Room is full" };
    }
    const occupied = new Set<number>(peers.map((p) => p.seat));
    const now = Date.now();
    const tokenRows = this.ctx.storage.sql.exec<SeatTokenRow>("SELECT * FROM seat_tokens").toArray();
    const reserved = new Set<number>();
    for (const row of tokenRows) {
      if (row.seat === 1 || now - row.created_at < SEAT_RESERVATION_TTL_MS) {
        reserved.add(row.seat);
      }
    }
    let suggestedSeat = 0;
    for (let s = 1; s <= meta.max_players; s++) {
      if (!occupied.has(s) && !reserved.has(s)) {
        suggestedSeat = s;
        break;
      }
    }
    if (suggestedSeat === 0) {
      return { ok: false, status: 409, code: "ROOM_FULL", message: "All seats in room are reserved or occupied" };
    }
    return {
      ok: true,
      snapshot: this.buildSnapshot(meta, peers),
      suggestedSeat,
    };
  }

  async validateSpectateAttempt(options: {
    protocol?: string;
    gameVersion?: string;
    playerName: string;
  }): Promise<
    | { ok: true; snapshot: RoomStatusSnapshot; wsPath: string }
    | { ok: false; status: number; code: string; message: string }
  > {
    const meta = this.readMeta();
    if (!meta) {
      return {
        ok: false,
        status: 404,
        code: "ROOM_NOT_FOUND",
        message: "Room does not exist or has closed",
      };
    }
    if (meta.allow_spectators !== 1 || meta.max_spectators <= 0) {
      return {
        ok: false,
        status: 403,
        code: "SPECTATORS_DISABLED",
        message: "Spectators are disabled for this room",
      };
    }
    if (options.protocol && options.protocol !== meta.protocol) {
      return {
        ok: false,
        status: 409,
        code: "PROTOCOL_MISMATCH",
        message: `Room requires protocol '${meta.protocol}' (got '${options.protocol}')`,
      };
    }
    if (options.gameVersion && options.gameVersion !== meta.game_version) {
      return {
        ok: false,
        status: 409,
        code: "VERSION_MISMATCH",
        message: `Room requires gameVersion '${meta.game_version}' (got '${options.gameVersion}')`,
      };
    }
    const spectatorCount = this.countSpectators();
    if (spectatorCount >= meta.max_spectators) {
      return {
        ok: false,
        status: 409,
        code: "SPECTATORS_FULL",
        message: `Room spectator capacity (${meta.max_spectators}) is full`,
      };
    }
    return {
      ok: true,
      snapshot: this.buildSnapshot(meta, this.collectPeers()),
      wsPath: buildSpectateWsPath(meta.room_code, options.playerName),
    };
  }

  async closeRoomWithHostToken(
    hostToken: string,
    reason = "left_via_http",
  ): Promise<
    | { ok: true; roomCode: string }
    | { ok: false; status: number; code: string; message: string }
  > {
    const meta = this.readMeta();
    if (!meta) {
      return {
        ok: false,
        status: 404,
        code: "ROOM_NOT_FOUND",
        message: "Room not found or already closed",
      };
    }

    const valid = await verifyTokenHash(hostToken, meta.host_token_hash);
    if (!valid) {
      logInfo("room_leave_rejected", {
        roomCode: meta.room_code,
        reason: "invalid_host_token",
      });
      return {
        ok: false,
        status: 403,
        code: "INVALID_HOST_TOKEN",
        message: "Invalid hostToken for room",
      };
    }

    for (const ws of this.ctx.getWebSockets()) {
      try {
        ws.close(1000, reason);
      } catch {
        // Socket may already be closing
      }
    }
    await this.destroyRoomState(meta.room_code);
    logInfo("room_closed_via_http", {
      roomCode: meta.room_code,
      reason,
    });
    return { ok: true, roomCode: meta.room_code };
  }

  override async fetch(request: Request): Promise<Response> {
    const upgradeHeader = request.headers.get("Upgrade");
    if (!upgradeHeader || upgradeHeader.toLowerCase() !== "websocket") {
      return errorResponse(426, "UPGRADE_REQUIRED", "Expected Upgrade: websocket");
    }

    const meta = this.readMeta();
    if (!meta) {
      return errorResponse(404, "ROOM_NOT_FOUND", "Room not found or expired");
    }

    const url = new URL(request.url);
    const playerParam = url.searchParams.get("player");
    const playerRes = validatePlayerName(playerParam, "Player");
    if (!playerRes.ok) {
      return errorResponse(400, playerRes.code, playerRes.message);
    }

    const protocolParam = url.searchParams.get("protocol");
    if (protocolParam !== null && protocolParam !== "") {
      const protoRes = validateProtocol(protocolParam);
      if (!protoRes.ok) {
        return errorResponse(400, protoRes.code, protoRes.message);
      }
      if (protoRes.value !== meta.protocol) {
        return errorResponse(
          409,
          "PROTOCOL_MISMATCH",
          `Room uses protocol '${meta.protocol}', cannot join with '${protoRes.value}'`,
        );
      }
    }

    const versionParam = url.searchParams.get("gameVersion");
    if (versionParam !== null && versionParam !== "") {
      const verRes = normalizeGameVersion(versionParam);
      if (!verRes.ok) {
        return errorResponse(400, verRes.code, verRes.message);
      }
      if (verRes.value !== meta.game_version) {
        return errorResponse(
          409,
          "VERSION_MISMATCH",
          `Room uses gameVersion '${meta.game_version}', cannot join with '${verRes.value}'`,
        );
      }
    }

    const roleParam = (url.searchParams.get("role") ?? "player").trim().toLowerCase();
    if (roleParam !== "player" && roleParam !== "spectator") {
      return errorResponse(400, "INVALID_ROLE", "role must be 'player' or 'spectator'");
    }

    const activeSockets = this.ctx.getWebSockets();
    const now = Date.now();

    if (roleParam === "spectator") {
      if (meta.allow_spectators !== 1 || meta.max_spectators <= 0) {
        return errorResponse(403, "SPECTATORS_DISABLED", "Spectators are disabled for this room");
      }
      const currentSpectators = this.countSpectatorsFromSockets(activeSockets);
      if (currentSpectators >= meta.max_spectators) {
        return errorResponse(
          409,
          "SPECTATORS_FULL",
          `Room spectator capacity (${meta.max_spectators}) is full`,
        );
      }

      const wsPair = new WebSocketPair();
      const client = wsPair[0];
      const server = wsPair[1];

      const attachment: WsAttachment = {
        seat: 0,
        role: "spectator",
        playerName: playerRes.value,
        host: false,
        joinedAt: now,
        rateWindowStart: now,
        rateFrames: 0,
        rateBytes: 0,
        strikes: 0,
      };

      this.ctx.acceptWebSocket(server, ["role:spectator"]);
      server.serializeAttachment(attachment);

      const peers = this.collectPeers();
      const spectatorCount = this.countSpectators();

      const welcomeFrame: ServerControlFrame = {
        op: "welcome",
        roomCode: meta.room_code,
        protocol: meta.protocol,
        mode: meta.mode,
        arena: meta.arena,
        gameVersion: meta.game_version,
        seat: 0,
        role: "spectator",
        host: false,
        maxPlayers: meta.max_players,
        spectatorCount,
        peers,
      };
      this.safeSend(server, welcomeFrame);

      const specJoined: ServerControlFrame = {
        op: "spectator_joined",
        roomCode: meta.room_code,
        playerName: playerRes.value,
        spectatorCount,
      };
      for (const sock of this.ctx.getWebSockets()) {
        if (sock !== server) {
          this.safeSend(sock, specJoined);
        }
      }

      logInfo("spectator_connected", {
        roomCode: meta.room_code,
        protocol: meta.protocol,
        spectatorCount,
      });

      return new Response(null, { status: 101, webSocket: client });
    }

    let requestedSeat = 0;
    const seatParam = url.searchParams.get("seat");
    if (seatParam !== null && seatParam !== "") {
      const seatRes = validateSeat(seatParam, meta.max_players, true);
      if (!seatRes.ok) {
        return errorResponse(400, seatRes.code, seatRes.message);
      }
      requestedSeat = seatRes.value;
    }

    const occupiedSeats = new Map<number, WebSocket>();
    for (const sock of activeSockets) {
      const att = this.readAttachment(sock);
      if (att && att.role !== "spectator" && att.seat > 0) {
        occupiedSeats.set(att.seat, sock);
      }
    }

    if (occupiedSeats.size >= meta.max_players) {
      return errorResponse(409, "ROOM_FULL", "Room has reached maxPlayers");
    }

    const tokenParam = url.searchParams.get("token") ?? "";
    const tokenRows = this.ctx.storage.sql.exec<SeatTokenRow>("SELECT * FROM seat_tokens").toArray();
    const tokenBySeat = new Map<number, SeatTokenRow>();
    for (const row of tokenRows) {
      tokenBySeat.set(row.seat, row);
    }

    let matchedTokenSeat: number | null = null;
    if (tokenParam.length > 0) {
      for (const row of tokenRows) {
        if (await verifyTokenHash(tokenParam, row.token_hash)) {
          matchedTokenSeat = row.seat;
          break;
        }
      }
      if (matchedTokenSeat === null) {
        return errorResponse(403, "INVALID_TOKEN", "Invalid room or seat token");
      }
    }

    let assignedSeat = 0;
    if (matchedTokenSeat !== null) {
      if (requestedSeat !== 0 && requestedSeat !== matchedTokenSeat) {
        return errorResponse(
          403,
          "SEAT_TOKEN_MISMATCH",
          `Provided token authorizes seat ${matchedTokenSeat}, not seat ${requestedSeat}`,
        );
      }
      if (occupiedSeats.has(matchedTokenSeat)) {
        return errorResponse(409, "SEAT_TAKEN", `Seat ${matchedTokenSeat} is already connected`);
      }
      assignedSeat = matchedTokenSeat;
    } else {
      if (requestedSeat === 1 && tokenBySeat.has(1)) {
        return errorResponse(403, "HOST_TOKEN_REQUIRED", "Seat 1 requires a valid hostToken");
      }
      if (requestedSeat > 0) {
        if (occupiedSeats.has(requestedSeat)) {
          return errorResponse(409, "SEAT_TAKEN", `Seat ${requestedSeat} is already occupied`);
        }
        const reservedRow = tokenBySeat.get(requestedSeat);
        if (reservedRow && now - reservedRow.created_at < SEAT_RESERVATION_TTL_MS) {
          return errorResponse(403, "SEAT_RESERVED", `Seat ${requestedSeat} is reserved`);
        }
        assignedSeat = requestedSeat;
      } else {
        for (let s = 1; s <= meta.max_players; s++) {
          if (occupiedSeats.has(s)) {
            continue;
          }
          const reservedRow = tokenBySeat.get(s);
          if (reservedRow && (s === 1 || now - reservedRow.created_at < SEAT_RESERVATION_TTL_MS)) {
            continue;
          }
          assignedSeat = s;
          break;
        }
      }
    }

    if (assignedSeat === 0) {
      return errorResponse(409, "ROOM_FULL", "No open unreserved seats available in room");
    }

    const isHost = assignedSeat === 1;
    const wsPair = new WebSocketPair();
    const client = wsPair[0];
    const server = wsPair[1];

    const attachment: WsAttachment = {
      seat: assignedSeat,
      role: "player",
      playerName: playerRes.value,
      host: isHost,
      joinedAt: now,
      rateWindowStart: now,
      rateFrames: 0,
      rateBytes: 0,
      strikes: 0,
    };

    this.ctx.acceptWebSocket(server, ["role:player", `seat:${assignedSeat}`]);
    server.serializeAttachment(attachment);

    this.ctx.storage.sql.exec(
      "UPDATE room_meta SET ever_connected = 1, updated_at = ? WHERE id = 1",
      now,
    );
    await this.ctx.storage.setAlarm(now + ACTIVE_ROOM_IDLE_TTL_MS);

    const peers = this.collectPeers();
    const spectatorCount = this.countSpectators();

    const welcomeFrame: ServerControlFrame = {
      op: "welcome",
      roomCode: meta.room_code,
      protocol: meta.protocol,
      mode: meta.mode,
      arena: meta.arena,
      gameVersion: meta.game_version,
      seat: assignedSeat,
      role: "player",
      host: isHost,
      maxPlayers: meta.max_players,
      spectatorCount,
      peers,
    };
    this.safeSend(server, welcomeFrame);

    const joinedFrame: ServerControlFrame = {
      op: "peer_joined",
      roomCode: meta.room_code,
      seat: assignedSeat,
      playerName: playerRes.value,
      host: isHost,
      peers,
    };
    for (const sock of this.ctx.getWebSockets()) {
      if (sock !== server) {
        this.safeSend(sock, joinedFrame);
      }
    }

    await this.syncQueuePlayerCount(meta.room_code, peers.length);

    logInfo("peer_connected", {
      roomCode: meta.room_code,
      protocol: meta.protocol,
      seat: assignedSeat,
      host: isHost,
      playerCount: peers.length,
    });

    return new Response(null, { status: 101, webSocket: client });
  }

  override async webSocketMessage(ws: WebSocket, message: string | ArrayBuffer): Promise<void> {
    const meta = this.readMeta();
    const attachment = this.readAttachment(ws);
    if (!meta || !attachment) {
      try {
        ws.close(1011, "Room state unavailable");
      } catch {
        // Ignore close error
      }
      return;
    }

    const now = Date.now();
    const incomingWireBytes =
      typeof message === "string" ? utf8ByteLength(message) : message.byteLength;

    // Sliding 1-second rate limiter stored on hibernatable WebSocket attachment
    if (now - attachment.rateWindowStart >= RATE_LIMIT_WINDOW_MS) {
      attachment.rateWindowStart = now;
      attachment.rateFrames = 0;
      attachment.rateBytes = 0;
    }
    attachment.rateFrames += 1;
    attachment.rateBytes += incomingWireBytes;

    if (
      attachment.rateFrames > RATE_LIMIT_MAX_FRAMES_PER_WINDOW ||
      attachment.rateBytes > RATE_LIMIT_MAX_BYTES_PER_WINDOW
    ) {
      attachment.strikes += 1;
      ws.serializeAttachment(attachment);
      this.safeSend(ws, {
        op: "error",
        code: "RATE_LIMITED",
        message: "Rate limit exceeded for room relay connection",
      });
      if (attachment.strikes >= RATE_LIMIT_MAX_STRIKES) {
        try {
          ws.close(1008, "Rate limit policy violation");
        } catch {
          // Ignore close error
        }
      }
      return;
    }

    ws.serializeAttachment(attachment);

    const parsed = parseClientWebSocketMessage(message, meta.max_players);
    if (!parsed.ok) {
      this.safeSend(ws, {
        op: "error",
        code: parsed.code,
        message: parsed.message,
      });
      return;
    }

    const frame = parsed.value;
    if (frame.op === "ping") {
      this.safeSend(
        ws,
        frame.ts !== undefined ? { op: "pong", ts: frame.ts } : { op: "pong" },
      );
      return;
    }

    if (attachment.role === "spectator") {
      this.safeSend(ws, {
        op: "error",
        code: "SPECTATOR_READ_ONLY",
        message: "Spectators are read-only and cannot send relay frames",
      });
      return;
    }

    // Stamp authentic server-verified fromSeat (preventing any client seat spoofing!)
    const relayFrame: ServerControlFrame = {
      op: "relay",
      type: frame.type,
      payload: frame.payload,
      isBinary: frame.isBinary,
      ...(frame.encoding !== undefined ? { encoding: frame.encoding } : {}),
      fromSeat: attachment.seat,
      toSeat: frame.toSeat,
    };

    const encoded = JSON.stringify(relayFrame);

    if (frame.toSeat === 0) {
      for (const peerSocket of this.ctx.getWebSockets()) {
        if (peerSocket !== ws) {
          this.safeSendRaw(peerSocket, encoded);
        }
      }
    } else if (frame.toSeat !== attachment.seat) {
      for (const targetSocket of this.ctx.getWebSockets(`seat:${frame.toSeat}`)) {
        this.safeSendRaw(targetSocket, encoded);
      }
      // Deliver live gameplay stream to read-only spectators without leaking across player seats
      for (const specSocket of this.ctx.getWebSockets("role:spectator")) {
        this.safeSendRaw(specSocket, encoded);
      }
    }
  }

  override async webSocketClose(
    ws: WebSocket,
    code: number,
    reason: string,
    _wasClean: boolean,
  ): Promise<void> {
    try {
      ws.close(code, reason || "Peer closed connection");
    } catch {
      // Socket may already be closed
    }
    await this.handleDisconnect(ws, reason || "disconnected");
  }

  override async webSocketError(ws: WebSocket, error: unknown): Promise<void> {
    logError("websocket_error", {
      error: error instanceof Error ? error.message : String(error),
    });
    try {
      ws.close(1011, "WebSocket error");
    } catch {
      // Ignore
    }
    await this.handleDisconnect(ws, "error");
  }

  override async alarm(): Promise<void> {
    const meta = this.readMeta();
    if (!meta) {
      return;
    }
    const activeSockets = this.ctx.getWebSockets();
    const now = Date.now();
    const ttl = meta.ever_connected === 1 ? ACTIVE_ROOM_IDLE_TTL_MS : UNCONNECTED_ROOM_TTL_MS;

    if (activeSockets.length === 0 || now - meta.updated_at >= ttl) {
      for (const ws of activeSockets) {
        try {
          ws.close(1000, "Room idle timeout");
        } catch {
          // Ignore
        }
      }
      logInfo("room_alarm_expired", { roomCode: meta.room_code });
      await this.destroyRoomState(meta.room_code);
      return;
    }

    await this.ctx.storage.setAlarm(now + ACTIVE_ROOM_IDLE_TTL_MS);
  }

  private async handleDisconnect(closedSocket: WebSocket, reason: string): Promise<void> {
    const meta = this.readMeta();
    if (!meta) {
      return;
    }

    const closedAttachment = this.readAttachment(closedSocket);
    const remainingSockets = this.ctx.getWebSockets().filter((s) => s !== closedSocket);

    if (closedAttachment?.role === "spectator") {
      const spectatorCount = this.countSpectatorsFromSockets(remainingSockets);
      const specLeft: ServerControlFrame = {
        op: "spectator_left",
        roomCode: meta.room_code,
        playerName: closedAttachment.playerName,
        spectatorCount,
      };
      for (const sock of remainingSockets) {
        this.safeSend(sock, specLeft);
      }
      return;
    }

    const remainingPlayerSockets = remainingSockets.filter((s) => {
      const att = this.readAttachment(s);
      return att !== null && att.role !== "spectator";
    });

    if (remainingPlayerSockets.length === 0) {
      for (const specSock of remainingSockets) {
        try {
          specSock.close(1000, "all_players_left");
        } catch {
          // Ignore close error
        }
      }
      logInfo("room_empty_cleanup", { roomCode: meta.room_code });
      await this.destroyRoomState(meta.room_code);
      return;
    }

    // If the host disconnected while other players remain, promote the lowest remaining seat
    let hasHost = false;
    let lowestSeat = Number.MAX_SAFE_INTEGER;
    for (const sock of remainingPlayerSockets) {
      const att = this.readAttachment(sock);
      if (att) {
        if (att.host) {
          hasHost = true;
        }
        if (att.seat < lowestSeat) {
          lowestSeat = att.seat;
        }
      }
    }

    if (!hasHost && lowestSeat !== Number.MAX_SAFE_INTEGER) {
      for (const sock of remainingPlayerSockets) {
        const att = this.readAttachment(sock);
        if (att && att.seat === lowestSeat) {
          att.host = true;
          sock.serializeAttachment(att);
          break;
        }
      }
    }

    const peers = this.collectPeersFromSockets(remainingPlayerSockets);
    const hostPeer = peers.find((p) => p.host);
    const hostSeat = hostPeer ? hostPeer.seat : 1;

    if (closedAttachment) {
      const leftFrame: ServerControlFrame = {
        op: "peer_left",
        roomCode: meta.room_code,
        seat: closedAttachment.seat,
        playerName: closedAttachment.playerName,
        hostSeat,
        reason,
        peers,
      };
      for (const sock of remainingSockets) {
        this.safeSend(sock, leftFrame);
      }
    }

    await this.syncQueuePlayerCount(meta.room_code, peers.length);
  }

  private async destroyRoomState(roomCode: string): Promise<void> {
    this.ctx.storage.sql.exec("DELETE FROM seat_tokens");
    this.ctx.storage.sql.exec("DELETE FROM room_meta");
    await this.ctx.storage.deleteAlarm();
    try {
      const queueId = this.env.MATCHMAKER_QUEUE.idFromName("global");
      const queueStub = this.env.MATCHMAKER_QUEUE.get(queueId);
      await queueStub.removeRoom(roomCode);
    } catch (err) {
      logError("queue_remove_room_failed", {
        roomCode,
        error: err instanceof Error ? err.message : String(err),
      });
    }
  }

  private async syncQueuePlayerCount(roomCode: string, connectedCount: number): Promise<void> {
    try {
      const queueId = this.env.MATCHMAKER_QUEUE.idFromName("global");
      const queueStub = this.env.MATCHMAKER_QUEUE.get(queueId);
      await queueStub.syncRoomPlayerCount(roomCode, connectedCount);
    } catch (err) {
      logError("queue_sync_count_failed", {
        roomCode,
        error: err instanceof Error ? err.message : String(err),
      });
    }
  }

  private readMeta(): RoomMetaRow | null {
    const rows = this.ctx.storage.sql
      .exec<RoomMetaRow>("SELECT * FROM room_meta WHERE id = 1")
      .toArray();
    return rows[0] ?? null;
  }

  private readAttachment(ws: WebSocket): WsAttachment | null {
    const raw = ws.deserializeAttachment() as WsAttachment | null | undefined;
    if (!raw || typeof raw !== "object" || typeof raw.seat !== "number") {
      return null;
    }
    return raw;
  }

  private collectPeers(): PeerSummary[] {
    return this.collectPeersFromSockets(this.ctx.getWebSockets());
  }

  private collectPeersFromSockets(sockets: readonly WebSocket[]): PeerSummary[] {
    const peers: PeerSummary[] = [];
    for (const sock of sockets) {
      const att = this.readAttachment(sock);
      if (att && att.role !== "spectator" && att.seat > 0) {
        peers.push({
          seat: att.seat,
          playerName: att.playerName,
          host: att.host,
        });
      }
    }
    peers.sort((a, b) => a.seat - b.seat);
    return peers;
  }

  private countSpectators(): number {
    return this.countSpectatorsFromSockets(this.ctx.getWebSockets());
  }

  private countSpectatorsFromSockets(sockets: readonly WebSocket[]): number {
    let count = 0;
    for (const sock of sockets) {
      const att = this.readAttachment(sock);
      if (att && att.role === "spectator") {
        count++;
      }
    }
    return count;
  }

  private parseCustomClasses(raw: string | undefined): string[] {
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

  private buildSnapshot(meta: RoomMetaRow, peers: PeerSummary[]): RoomStatusSnapshot {
    const now = Date.now();
    const connectedCount = peers.length;
    const effectiveCount = meta.ever_connected === 0 ? Math.max(1, connectedCount) : connectedCount;
    const status: "open" | "full" = effectiveCount >= meta.max_players ? "full" : "open";
    const spectatorCount = this.countSpectators();

    return {
      roomCode: meta.room_code,
      status,
      protocol: meta.protocol,
      mode: meta.mode,
      arena: meta.arena,
      hostName: meta.host_name,
      gameVersion: meta.game_version,
      contentHash: meta.content_hash || DEFAULT_CONTENT_HASH,
      customClasses: this.parseCustomClasses(meta.custom_classes_json),
      isPublic: meta.is_public === 1,
      allowSpectators: meta.allow_spectators === 1,
      playerCount: effectiveCount,
      connectedCount,
      maxPlayers: meta.max_players,
      spectatorCount,
      maxSpectators: meta.max_spectators,
      ageSeconds: Math.max(0, Math.floor((now - meta.created_at) / 1000)),
      createdAt: meta.created_at,
      peers,
      wsPath: `/ws/room/${meta.room_code}`,
      spectateWsPath: `/ws/room/${meta.room_code}?role=spectator`,
    };
  }

  private safeSend(ws: WebSocket, frame: ServerControlFrame): void {
    this.safeSendRaw(ws, JSON.stringify(frame));
  }

  private safeSendRaw(ws: WebSocket, encodedJson: string): void {
    try {
      ws.send(encodedJson);
    } catch {
      // Ignore send failure on closing socket
    }
  }
}
