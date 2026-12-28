import {
  CORS_HEADERS,
  DEFAULT_PROTOCOL,
  DEFAULT_RAID_TTL_MS,
  KNOWN_PROTOCOLS,
  MAX_GAUNTLET_SQUAD_BLOB_BYTES,
  MAX_GAUNTLET_UPLOAD_BODY_BYTES,
  MAX_RAID_DAMAGE_PER_REPORT,
  MAX_RAID_HP,
  MAX_RAID_TTL_MS,
  MAX_WS_PAYLOAD_BYTES,
  MODTHEMEW_MODES,
  PROTOCOL_VERSION,
  RAID_BOSS_PRESETS,
  SERVICE_NAME,
  buildWsPath,
  errorResponse,
  extractHostTokenFromRequest,
  extractOwnerTokenFromRequest,
  jsonResponse,
  logError,
  normalizeGameVersion,
  rateLimitHeaders,
  rateLimitedResponse,
  readBoundedJson,
  readOptionalBoundedJson,
  validateArena,
  validateContentHash,
  validateCustomClasses,
  validateGauntletTier,
  validateLabelString,
  validateMaxPlayers,
  validateMaxSpectators,
  validateMode,
  validatePlayerName,
  validateProtocol,
  validateRoomCode,
  validateTournamentMaxEntrants,
  type GauntletCatSummary,
  type GauntletTier,
  type LobbyFilter,
  type RaidPhaseDef,
} from "./protocol.ts";
import { MatchmakerQueueDO } from "./queue_do.ts";
import { GameRoomDO } from "./room_do.ts";

export { MatchmakerQueueDO, GameRoomDO };

function getClientIp(request: Request): string {
  const cfIp = request.headers.get("CF-Connecting-IP")?.trim();
  if (cfIp) {
    return cfIp;
  }
  return "unknown";
}

function getQueueStub(env: Env): DurableObjectStub<MatchmakerQueueDO> {
  const id = env.MATCHMAKER_QUEUE.idFromName("global");
  return env.MATCHMAKER_QUEUE.get(id);
}

function getRoomStub(env: Env, roomCode: string): DurableObjectStub<GameRoomDO> {
  const id = env.GAME_ROOMS.idFromName(roomCode);
  return env.GAME_ROOMS.get(id);
}

export default {
  async fetch(request: Request, env: Env, _ctx: ExecutionContext): Promise<Response> {
    if (request.method === "OPTIONS") {
      return new Response(null, { status: 204, headers: CORS_HEADERS });
    }

    const url = new URL(request.url);
    const pathname = url.pathname.replace(/\/+$/, "") || "/";

    try {
      // 1. Health Endpoint
      if (request.method === "GET" && pathname === "/api/health") {
        return jsonResponse({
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
      }

      // 2. WebSocket Relay Upgrade: GET /ws/room/:code
      const wsMatch = /^\/ws\/room\/([^/]+)$/.exec(pathname);
      if (wsMatch) {
        if (request.method !== "GET") {
          return errorResponse(405, "METHOD_NOT_ALLOWED", "WebSocket endpoint requires GET");
        }
        const upgradeHeader = request.headers.get("Upgrade");
        if (!upgradeHeader || upgradeHeader.toLowerCase() !== "websocket") {
          return errorResponse(426, "UPGRADE_REQUIRED", "Expected Upgrade: websocket header");
        }
        const codeRes = validateRoomCode(wsMatch[1]);
        if (!codeRes.ok) {
          return errorResponse(400, codeRes.code, codeRes.message);
        }
        const roomStub = getRoomStub(env, codeRes.value);
        return await roomStub.fetch(request);
      }

      // 3. Quick Match Enqueue / Pair: POST /api/matchmake
      if (request.method === "POST" && pathname === "/api/matchmake") {
        const queueStub = getQueueStub(env);
        const rateLimit = await queueStub.checkHttpRateLimit("matchmake", getClientIp(request));
        if (!rateLimit.allowed) {
          return rateLimitedResponse("POST /api/matchmake", rateLimit);
        }
        const rlHeaders = rateLimitHeaders(rateLimit);

        const bodyRes = await readBoundedJson<Record<string, unknown>>(request);
        if (!bodyRes.ok) {
          return errorResponse(bodyRes.status ?? 400, bodyRes.code, bodyRes.message, rlHeaders);
        }
        const body = bodyRes.value;

        const protocolRes = validateProtocol(
          body["protocol"] ?? request.headers.get("X-Matchmaker-Protocol") ?? undefined,
        );
        if (!protocolRes.ok) {
          return errorResponse(400, protocolRes.code, protocolRes.message, rlHeaders);
        }

        const modeRes = validateMode(body["mode"], protocolRes.value);
        if (!modeRes.ok) {
          return errorResponse(400, modeRes.code, modeRes.message, rlHeaders);
        }

        const arenaRes = validateArena(body["arena"]);
        if (!arenaRes.ok) {
          return errorResponse(400, arenaRes.code, arenaRes.message, rlHeaders);
        }

        const versionRes = normalizeGameVersion(body["gameVersion"]);
        if (!versionRes.ok) {
          return errorResponse(400, versionRes.code, versionRes.message, rlHeaders);
        }

        const nameRes = validatePlayerName(body["playerName"] ?? body["hostName"], "Player");
        if (!nameRes.ok) {
          return errorResponse(400, nameRes.code, nameRes.message, rlHeaders);
        }

        const hashRes = validateContentHash(body["contentHash"]);
        if (!hashRes.ok) {
          return errorResponse(400, hashRes.code, hashRes.message, rlHeaders);
        }
        const classesRes = validateCustomClasses(body["customClasses"]);
        if (!classesRes.ok) {
          return errorResponse(400, classesRes.code, classesRes.message, rlHeaders);
        }

        const result = await queueStub.enqueueOrMatch({
          protocol: protocolRes.value,
          mode: modeRes.value,
          arena: arenaRes.value,
          gameVersion: versionRes.value,
          contentHash: hashRes.value,
          customClasses: classesRes.value,
          playerName: nameRes.value,
        });
        return jsonResponse(result, 200, rlHeaders);
      }

      // 4. Quick Match Poll: GET /api/matchmake/:ticketId
      const pollMatch = /^\/api\/matchmake\/([0-9a-fA-F-]{8,64})$/.exec(pathname);
      if (request.method === "GET" && pollMatch) {
        const ticketId = pollMatch[1]!;
        const queueStub = getQueueStub(env);
        const result = await queueStub.pollTicket(ticketId);
        if (!result) {
          return errorResponse(404, "TICKET_NOT_FOUND", "Matchmaking ticket not found or expired");
        }
        return jsonResponse(result);
      }

      // 5. Cancel Queue Ticket: POST /api/queue/cancel
      if (request.method === "POST" && pathname === "/api/queue/cancel") {
        const bodyRes = await readBoundedJson<Record<string, unknown>>(request);
        if (!bodyRes.ok) {
          return errorResponse(bodyRes.status ?? 400, bodyRes.code, bodyRes.message);
        }
        const ticketId = bodyRes.value["ticketId"];
        if (typeof ticketId !== "string" || ticketId.trim().length === 0) {
          return errorResponse(400, "INVALID_TICKET_ID", "ticketId is required");
        }
        const queueStub = getQueueStub(env);
        const canceled = await queueStub.cancelTicket(ticketId.trim());
        if (!canceled) {
          return errorResponse(
            404,
            "TICKET_NOT_FOUND",
            "Queued ticket not found (already matched, canceled, or expired)",
          );
        }
        return jsonResponse({ ok: true, ticketId: ticketId.trim(), status: "canceled" });
      }

      // 6. Create Room: POST /api/rooms
      if (request.method === "POST" && pathname === "/api/rooms") {
        const queueStub = getQueueStub(env);
        const rateLimit = await queueStub.checkHttpRateLimit("rooms_create", getClientIp(request));
        if (!rateLimit.allowed) {
          return rateLimitedResponse("POST /api/rooms", rateLimit);
        }
        const rlHeaders = rateLimitHeaders(rateLimit);

        const bodyRes = await readBoundedJson<Record<string, unknown>>(request);
        if (!bodyRes.ok) {
          return errorResponse(bodyRes.status ?? 400, bodyRes.code, bodyRes.message, rlHeaders);
        }
        const body = bodyRes.value;

        const protocolRes = validateProtocol(
          body["protocol"] ?? request.headers.get("X-Matchmaker-Protocol") ?? undefined,
        );
        if (!protocolRes.ok) {
          return errorResponse(400, protocolRes.code, protocolRes.message, rlHeaders);
        }

        const modeRes = validateMode(body["mode"], protocolRes.value);
        if (!modeRes.ok) {
          return errorResponse(400, modeRes.code, modeRes.message, rlHeaders);
        }

        const arenaRes = validateArena(body["arena"]);
        if (!arenaRes.ok) {
          return errorResponse(400, arenaRes.code, arenaRes.message, rlHeaders);
        }

        const hostNameRes = validatePlayerName(body["hostName"] ?? body["playerName"], "Host");
        if (!hostNameRes.ok) {
          return errorResponse(400, hostNameRes.code, hostNameRes.message, rlHeaders);
        }

        const maxPlayersRes = validateMaxPlayers(body["maxPlayers"], modeRes.value);
        if (!maxPlayersRes.ok) {
          return errorResponse(400, maxPlayersRes.code, maxPlayersRes.message, rlHeaders);
        }

        const isPublicRaw = body["isPublic"];
        if (isPublicRaw !== undefined && typeof isPublicRaw !== "boolean") {
          return errorResponse(400, "INVALID_IS_PUBLIC", "isPublic must be a boolean", rlHeaders);
        }
        const isPublic = isPublicRaw === true;

        const allowSpectatorsRaw = body["allowSpectators"];
        if (allowSpectatorsRaw !== undefined && typeof allowSpectatorsRaw !== "boolean") {
          return errorResponse(
            400,
            "INVALID_ALLOW_SPECTATORS",
            "allowSpectators must be a boolean",
            rlHeaders,
          );
        }
        const allowSpectators = allowSpectatorsRaw !== false;

        const maxSpectatorsRes = validateMaxSpectators(body["maxSpectators"]);
        if (!maxSpectatorsRes.ok) {
          return errorResponse(400, maxSpectatorsRes.code, maxSpectatorsRes.message, rlHeaders);
        }

        const versionRes = normalizeGameVersion(body["gameVersion"]);
        if (!versionRes.ok) {
          return errorResponse(400, versionRes.code, versionRes.message, rlHeaders);
        }

        const hashRes = validateContentHash(body["contentHash"]);
        if (!hashRes.ok) {
          return errorResponse(400, hashRes.code, hashRes.message, rlHeaders);
        }
        const classesRes = validateCustomClasses(body["customClasses"]);
        if (!classesRes.ok) {
          return errorResponse(400, classesRes.code, classesRes.message, rlHeaders);
        }

        const created = await queueStub.createRoom({
          protocol: protocolRes.value,
          mode: modeRes.value,
          arena: arenaRes.value,
          hostName: hostNameRes.value,
          maxPlayers: maxPlayersRes.value,
          isPublic,
          allowSpectators,
          maxSpectators: maxSpectatorsRes.value,
          gameVersion: versionRes.value,
          contentHash: hashRes.value,
          customClasses: classesRes.value,
        });
        return jsonResponse(created, 201, rlHeaders);
      }

      // 7. Public Lobby Browser: GET /api/lobbies?protocol=...&mode=...&gameVersion=...
      if (request.method === "GET" && pathname === "/api/lobbies") {
        const filter: LobbyFilter = {};

        const protoParam = url.searchParams.get("protocol");
        if (protoParam !== null && protoParam !== "") {
          const protoRes = validateProtocol(protoParam);
          if (!protoRes.ok) {
            return errorResponse(400, protoRes.code, protoRes.message);
          }
          filter.protocol = protoRes.value;
        }

        const modeParam = url.searchParams.get("mode");
        if (modeParam !== null && modeParam !== "") {
          const modeRes = validateMode(modeParam, filter.protocol ?? "generic_relay");
          if (!modeRes.ok) {
            return errorResponse(400, modeRes.code, modeRes.message);
          }
          filter.mode = modeRes.value;
        }

        const versionParam = url.searchParams.get("gameVersion");
        if (versionParam !== null && versionParam !== "") {
          const verRes = normalizeGameVersion(versionParam);
          if (!verRes.ok) {
            return errorResponse(400, verRes.code, verRes.message);
          }
          filter.gameVersion = verRes.value;
        }

        const hashParam = url.searchParams.get("contentHash");
        if (hashParam !== null && hashParam !== "") {
          const hRes = validateContentHash(hashParam);
          if (!hRes.ok) {
            return errorResponse(400, hRes.code, hRes.message);
          }
          filter.contentHash = hRes.value;
        }

        const queueStub = getQueueStub(env);
        const lobbies = await queueStub.listPublicLobbies(filter);
        return jsonResponse({ lobbies });
      }

      // 8. Room Status / Join / Spectate / Heartbeat / Leave: /api/rooms/:code[/action]
      const roomActionMatch =
        /^\/api\/rooms\/([^/]+)(?:\/(join|spectate|heartbeat|leave))?$/.exec(pathname);
      if (roomActionMatch) {
        const codeRes = validateRoomCode(roomActionMatch[1]);
        if (!codeRes.ok) {
          return errorResponse(400, codeRes.code, codeRes.message);
        }
        const action = roomActionMatch[2];
        const roomStub = getRoomStub(env, codeRes.value);

        if (!action && request.method === "GET") {
          const status = await roomStub.getStatus();
          if (!status) {
            return errorResponse(404, "ROOM_NOT_FOUND", "Room not found or expired");
          }
          return jsonResponse(status);
        }

        if (action === "spectate" && request.method === "POST") {
          const bodyRes = await readOptionalBoundedJson<Record<string, unknown>>(request);
          if (!bodyRes.ok) {
            return errorResponse(bodyRes.status ?? 400, bodyRes.code, bodyRes.message);
          }
          const body = bodyRes.value;

          const playerRes = validatePlayerName(body["playerName"], "Spectator");
          if (!playerRes.ok) {
            return errorResponse(400, playerRes.code, playerRes.message);
          }

          let requestedProtocol: string | undefined;
          if (body["protocol"] !== undefined && body["protocol"] !== "") {
            const pRes = validateProtocol(body["protocol"]);
            if (!pRes.ok) {
              return errorResponse(400, pRes.code, pRes.message);
            }
            requestedProtocol = pRes.value;
          }

          let requestedVersion: string | undefined;
          if (body["gameVersion"] !== undefined && body["gameVersion"] !== "") {
            const vRes = normalizeGameVersion(body["gameVersion"]);
            if (!vRes.ok) {
              return errorResponse(400, vRes.code, vRes.message);
            }
            requestedVersion = vRes.value;
          }

          const check = await roomStub.validateSpectateAttempt({
            protocol: requestedProtocol,
            gameVersion: requestedVersion,
            playerName: playerRes.value,
          });
          if (!check.ok) {
            return errorResponse(check.status, check.code, check.message);
          }

          return jsonResponse({
            roomCode: check.snapshot.roomCode,
            protocol: check.snapshot.protocol,
            mode: check.snapshot.mode,
            arena: check.snapshot.arena,
            gameVersion: check.snapshot.gameVersion,
            seat: 0,
            role: "spectator",
            host: false,
            spectatorCount: check.snapshot.spectatorCount,
            maxSpectators: check.snapshot.maxSpectators,
            wsPath: check.wsPath,
          });
        }

        if (action === "join" && request.method === "POST") {
          const bodyRes = await readBoundedJson<Record<string, unknown>>(request);
          if (!bodyRes.ok) {
            return errorResponse(bodyRes.status ?? 400, bodyRes.code, bodyRes.message);
          }
          const body = bodyRes.value;

          const playerRes = validatePlayerName(body["playerName"], "Player");
          if (!playerRes.ok) {
            return errorResponse(400, playerRes.code, playerRes.message);
          }

          let requestedProtocol: string | undefined;
          if (body["protocol"] !== undefined && body["protocol"] !== "") {
            const pRes = validateProtocol(body["protocol"]);
            if (!pRes.ok) {
              return errorResponse(400, pRes.code, pRes.message);
            }
            requestedProtocol = pRes.value;
          }

          let requestedVersion: string | undefined;
          if (body["gameVersion"] !== undefined && body["gameVersion"] !== "") {
            const vRes = normalizeGameVersion(body["gameVersion"]);
            if (!vRes.ok) {
              return errorResponse(400, vRes.code, vRes.message);
            }
            requestedVersion = vRes.value;
          }

          let requestedContentHash: string | undefined;
          if (body["contentHash"] !== undefined && body["contentHash"] !== "") {
            const hRes = validateContentHash(body["contentHash"]);
            if (!hRes.ok) {
              return errorResponse(400, hRes.code, hRes.message);
            }
            requestedContentHash = hRes.value;
          }
          const allowModMismatch = body["allowModMismatch"] === true;

          const check = await roomStub.validateJoinAttempt({
            protocol: requestedProtocol,
            gameVersion: requestedVersion,
            contentHash: requestedContentHash,
            allowModMismatch,
            playerName: playerRes.value,
          });
          if (!check.ok) {
            return errorResponse(check.status, check.code, check.message);
          }

          return jsonResponse({
            roomCode: check.snapshot.roomCode,
            protocol: check.snapshot.protocol,
            mode: check.snapshot.mode,
            arena: check.snapshot.arena,
            gameVersion: check.snapshot.gameVersion,
            contentHash: check.snapshot.contentHash,
            customClasses: check.snapshot.customClasses,
            seat: check.suggestedSeat,
            host: false,
            wsPath: buildWsPath(check.snapshot.roomCode, playerRes.value, check.suggestedSeat),
          });
        }

        if (action === "heartbeat" && request.method === "POST") {
          const updated = await roomStub.touchHeartbeat();
          if (!updated) {
            return errorResponse(404, "ROOM_NOT_FOUND", "Room not found or expired");
          }
          return jsonResponse({
            ok: true,
            roomCode: updated.roomCode,
            playerCount: updated.playerCount,
            maxPlayers: updated.maxPlayers,
          });
        }

        if (action === "leave" && request.method === "POST") {
          const queueStub = getQueueStub(env);
          const rateLimit = await queueStub.checkHttpRateLimit("rooms_leave", getClientIp(request));
          if (!rateLimit.allowed) {
            return rateLimitedResponse("POST /api/rooms/:code/leave", rateLimit);
          }
          const rlHeaders = rateLimitHeaders(rateLimit);

          const bodyRes = await readOptionalBoundedJson<Record<string, unknown>>(request);
          if (!bodyRes.ok) {
            return errorResponse(bodyRes.status ?? 400, bodyRes.code, bodyRes.message, rlHeaders);
          }

          const tokenRes = extractHostTokenFromRequest(
            bodyRes.value,
            request.headers.get("Authorization"),
          );
          if (!tokenRes.ok) {
            return errorResponse(tokenRes.status ?? 401, tokenRes.code, tokenRes.message, rlHeaders);
          }

          const closeRes = await roomStub.closeRoomWithHostToken(tokenRes.value, "left_via_http");
          if (!closeRes.ok) {
            return errorResponse(closeRes.status, closeRes.code, closeRes.message, rlHeaders);
          }
          return jsonResponse({ ok: true, roomCode: closeRes.roomCode, status: "closed" }, 200, rlHeaders);
        }

        return errorResponse(405, "METHOD_NOT_ALLOWED", "Unsupported HTTP method for room route");
      }

      // 9. Shared-HP Raid Events: /api/raids & /api/raids/:code[/join|/damage|/close]
      if (pathname === "/api/raids") {
        if (request.method === "GET") {
          const filter: { protocol?: string; gameVersion?: string } = {};
          const protoParam = url.searchParams.get("protocol");
          if (protoParam) {
            const pRes = validateProtocol(protoParam);
            if (!pRes.ok) return errorResponse(400, pRes.code, pRes.message);
            filter.protocol = pRes.value;
          }
          const verParam = url.searchParams.get("gameVersion");
          if (verParam) {
            const vRes = normalizeGameVersion(verParam);
            if (!vRes.ok) return errorResponse(400, vRes.code, vRes.message);
            filter.gameVersion = vRes.value;
          }
          const raids = await getQueueStub(env).listPublicRaids(filter);
          return jsonResponse({ raids });
        }

        if (request.method === "POST") {
          const queueStub = getQueueStub(env);
          const rateLimit = await queueStub.checkHttpRateLimit("raids_write", getClientIp(request));
          if (!rateLimit.allowed) {
            return rateLimitedResponse("POST /api/raids", rateLimit);
          }
          const rlHeaders = rateLimitHeaders(rateLimit);

          const bodyRes = await readOptionalBoundedJson<Record<string, unknown>>(request);
          if (!bodyRes.ok) {
            return errorResponse(bodyRes.status ?? 400, bodyRes.code, bodyRes.message, rlHeaders);
          }
          const body = bodyRes.value;

          const protocolRes = validateProtocol(
            body["protocol"] ?? request.headers.get("X-Matchmaker-Protocol") ?? undefined,
          );
          if (!protocolRes.ok) {
            return errorResponse(400, protocolRes.code, protocolRes.message, rlHeaders);
          }

          const verRes = normalizeGameVersion(body["gameVersion"]);
          if (!verRes.ok) {
            return errorResponse(400, verRes.code, verRes.message, rlHeaders);
          }

          const hostRes = validatePlayerName(body["hostName"] ?? body["playerName"], "RaidHost");
          if (!hostRes.ok) {
            return errorResponse(400, hostRes.code, hostRes.message, rlHeaders);
          }

          const presetRaw =
            typeof body["bossPreset"] === "string" && body["bossPreset"].trim().length > 0
              ? body["bossPreset"].trim().toLowerCase()
              : "mega_behemoth";
          const preset = RAID_BOSS_PRESETS[presetRaw] ?? RAID_BOSS_PRESETS["mega_behemoth"]!;

          const bossNameRes = validateLabelString(body["bossName"], "bossName", preset.bossName, 48);
          if (!bossNameRes.ok) {
            return errorResponse(400, bossNameRes.code, bossNameRes.message, rlHeaders);
          }

          const arenaRes = validateArena(body["arena"] ?? preset.arena);
          if (!arenaRes.ok) {
            return errorResponse(400, arenaRes.code, arenaRes.message, rlHeaders);
          }

          const maxHpRaw = body["maxHp"] ?? preset.maxHp;
          if (
            typeof maxHpRaw !== "number" ||
            !Number.isInteger(maxHpRaw) ||
            maxHpRaw < 50 ||
            maxHpRaw > MAX_RAID_HP
          ) {
            return errorResponse(
              400,
              "INVALID_MAX_HP",
              `maxHp must be an integer between 50 and ${MAX_RAID_HP}`,
              rlHeaders,
            );
          }

          const enrageRaw = body["enrageTurn"] ?? preset.enrageTurn;
          if (
            typeof enrageRaw !== "number" ||
            !Number.isInteger(enrageRaw) ||
            enrageRaw < 1 ||
            enrageRaw > 200
          ) {
            return errorResponse(
              400,
              "INVALID_ENRAGE_TURN",
              "enrageTurn must be an integer between 1 and 200",
              rlHeaders,
            );
          }

          const isPublicRaw = body["isPublic"];
          if (isPublicRaw !== undefined && typeof isPublicRaw !== "boolean") {
            return errorResponse(400, "INVALID_IS_PUBLIC", "isPublic must be a boolean", rlHeaders);
          }
          const isPublic = isPublicRaw !== false;

          let phases: RaidPhaseDef[] = preset.phases.map((p) => ({ ...p }));
          if (Array.isArray(body["phases"]) && body["phases"].length > 0) {
            const parsedPhases: RaidPhaseDef[] = [];
            for (const item of body["phases"].slice(0, 8)) {
              if (typeof item !== "object" || item === null) continue;
              const rec = item as Record<string, unknown>;
              const hpPct =
                typeof rec["hpPct"] === "number" && Number.isFinite(rec["hpPct"])
                  ? Math.max(1, Math.min(100, Math.round(rec["hpPct"])))
                  : 100;
              const nameCheck = validateLabelString(rec["name"], "phaseName", "Phase", 32);
              const modCheck = validateLabelString(rec["modifier"], "modifier", "none", 32);
              if (nameCheck.ok && modCheck.ok) {
                parsedPhases.push({ hpPct, name: nameCheck.value, modifier: modCheck.value });
              }
            }
            if (parsedPhases.length > 0) {
              parsedPhases.sort((a, b) => b.hpPct - a.hpPct);
              phases = parsedPhases;
            }
          }

          let ttlMs = DEFAULT_RAID_TTL_MS;
          if (body["ttlSeconds"] !== undefined) {
            const sec = body["ttlSeconds"];
            if (typeof sec !== "number" || !Number.isFinite(sec) || sec < 60 || sec * 1000 > MAX_RAID_TTL_MS) {
              return errorResponse(
                400,
                "INVALID_TTL",
                "ttlSeconds must be between 60 and 86400",
                rlHeaders,
              );
            }
            ttlMs = Math.round(sec * 1000);
          }

          const created = await queueStub.createRaid({
            protocol: protocolRes.value,
            gameVersion: verRes.value,
            hostName: hostRes.value,
            bossPreset: presetRaw,
            bossName: bossNameRes.value,
            maxHp: maxHpRaw,
            arena: arenaRes.value,
            isPublic,
            enrageTurn: enrageRaw,
            phases,
            ttlMs,
          });
          return jsonResponse(created, 201, rlHeaders);
        }

        return errorResponse(405, "METHOD_NOT_ALLOWED", "Unsupported HTTP method for /api/raids");
      }

      const raidActionMatch = /^\/api\/raids\/([^/]+)(?:\/(join|damage|close))?$/.exec(pathname);
      if (raidActionMatch) {
        const codeRes = validateRoomCode(raidActionMatch[1]);
        if (!codeRes.ok) {
          return errorResponse(400, codeRes.code, codeRes.message);
        }
        const action = raidActionMatch[2];
        const queueStub = getQueueStub(env);

        if (!action && request.method === "GET") {
          const raid = await queueStub.getRaid(codeRes.value);
          if (!raid) {
            return errorResponse(404, "RAID_NOT_FOUND", "Raid event not found or expired");
          }
          return jsonResponse({ ok: true, raid });
        }

        if (action === "join" && request.method === "POST") {
          const rateLimit = await queueStub.checkHttpRateLimit("raids_write", getClientIp(request));
          if (!rateLimit.allowed) {
            return rateLimitedResponse("POST /api/raids/:code/join", rateLimit);
          }
          const rlHeaders = rateLimitHeaders(rateLimit);

          const bodyRes = await readOptionalBoundedJson<Record<string, unknown>>(request);
          if (!bodyRes.ok) {
            return errorResponse(bodyRes.status ?? 400, bodyRes.code, bodyRes.message, rlHeaders);
          }
          const playerRes = validatePlayerName(bodyRes.value["playerName"], "Raider");
          if (!playerRes.ok) {
            return errorResponse(400, playerRes.code, playerRes.message, rlHeaders);
          }
          const squadRes = validateLabelString(
            bodyRes.value["squadName"],
            "squadName",
            `${playerRes.value}'s Squad`,
            40,
          );
          if (!squadRes.ok) {
            return errorResponse(400, squadRes.code, squadRes.message, rlHeaders);
          }

          const joined = await queueStub.joinRaid(codeRes.value, playerRes.value, squadRes.value);
          if (!joined.ok) {
            return errorResponse(joined.status, joined.code, joined.message, rlHeaders);
          }
          return jsonResponse(joined, 200, rlHeaders);
        }

        if (action === "damage" && request.method === "POST") {
          const rateLimit = await queueStub.checkHttpRateLimit("raids_write", getClientIp(request));
          if (!rateLimit.allowed) {
            return rateLimitedResponse("POST /api/raids/:code/damage", rateLimit);
          }
          const rlHeaders = rateLimitHeaders(rateLimit);

          const bodyRes = await readBoundedJson<Record<string, unknown>>(request);
          if (!bodyRes.ok) {
            return errorResponse(bodyRes.status ?? 400, bodyRes.code, bodyRes.message, rlHeaders);
          }
          const body = bodyRes.value;

          const playerRes = validatePlayerName(body["playerName"], "Raider");
          if (!playerRes.ok) {
            return errorResponse(400, playerRes.code, playerRes.message, rlHeaders);
          }
          const squadRes = validateLabelString(
            body["squadName"],
            "squadName",
            `${playerRes.value}'s Squad`,
            40,
          );
          if (!squadRes.ok) {
            return errorResponse(400, squadRes.code, squadRes.message, rlHeaders);
          }

          const damageRaw = body["damage"] ?? 0;
          if (
            typeof damageRaw !== "number" ||
            !Number.isInteger(damageRaw) ||
            damageRaw < 0 ||
            damageRaw > MAX_RAID_DAMAGE_PER_REPORT
          ) {
            return errorResponse(
              400,
              "INVALID_DAMAGE",
              `damage must be an integer between 0 and ${MAX_RAID_DAMAGE_PER_REPORT}`,
              rlHeaders,
            );
          }

          let buff: { type: string; label: string; value: number } | undefined;
          if (body["buff"] !== undefined && body["buff"] !== null) {
            if (typeof body["buff"] !== "object" || Array.isArray(body["buff"])) {
              return errorResponse(400, "INVALID_BUFF", "buff must be an object", rlHeaders);
            }
            const b = body["buff"] as Record<string, unknown>;
            const bType = validateLabelString(b["type"], "buffType", "rally_roar", 32);
            const bLabel = validateLabelString(b["label"], "buffLabel", "Rally Roar", 48);
            if (!bType.ok) return errorResponse(400, bType.code, bType.message, rlHeaders);
            if (!bLabel.ok) return errorResponse(400, bLabel.code, bLabel.message, rlHeaders);
            const bVal = typeof b["value"] === "number" && Number.isFinite(b["value"]) ? Math.round(b["value"]) : 2;
            buff = { type: bType.value, label: bLabel.value, value: Math.max(-100, Math.min(100, bVal)) };
          }

          if (damageRaw === 0 && !buff) {
            return errorResponse(
              400,
              "EMPTY_RAID_ACTION",
              "Provide positive damage or a squad buff",
              rlHeaders,
            );
          }

          const catRes = validateLabelString(body["catName"], "catName", "", 32);
          const abilRes = validateLabelString(body["abilityName"], "abilityName", "", 32);
          if (!catRes.ok) return errorResponse(400, catRes.code, catRes.message, rlHeaders);
          if (!abilRes.ok) return errorResponse(400, abilRes.code, abilRes.message, rlHeaders);

          const res = await queueStub.reportRaidDamage(codeRes.value, {
            playerName: playerRes.value,
            squadName: squadRes.value,
            damage: damageRaw,
            ...(catRes.value ? { catName: catRes.value } : {}),
            ...(abilRes.value ? { abilityName: abilRes.value } : {}),
            ...(buff ? { buff } : {}),
          });
          if (!res.ok) {
            return errorResponse(res.status, res.code, res.message, rlHeaders);
          }
          return jsonResponse(res, 200, rlHeaders);
        }

        if (action === "close" && request.method === "POST") {
          const rateLimit = await queueStub.checkHttpRateLimit("raids_write", getClientIp(request));
          if (!rateLimit.allowed) {
            return rateLimitedResponse("POST /api/raids/:code/close", rateLimit);
          }
          const rlHeaders = rateLimitHeaders(rateLimit);

          const bodyRes = await readOptionalBoundedJson<Record<string, unknown>>(request);
          if (!bodyRes.ok) {
            return errorResponse(bodyRes.status ?? 400, bodyRes.code, bodyRes.message, rlHeaders);
          }
          const tokenRes = extractHostTokenFromRequest(
            bodyRes.value,
            request.headers.get("Authorization"),
          );
          if (!tokenRes.ok) {
            return errorResponse(tokenRes.status ?? 401, tokenRes.code, tokenRes.message, rlHeaders);
          }
          const closeRes = await queueStub.closeRaidWithHostToken(codeRes.value, tokenRes.value);
          if (!closeRes.ok) {
            return errorResponse(closeRes.status, closeRes.code, closeRes.message, rlHeaders);
          }
          return jsonResponse(closeRes, 200, rlHeaders);
        }

        return errorResponse(405, "METHOD_NOT_ALLOWED", "Unsupported HTTP method for raid route");
      }

      // 10. Online Tournament Brackets: /api/tournaments & /api/tournaments/:code[/join|/start|/match/:id/(room|result)]
      if (pathname === "/api/tournaments") {
        if (request.method === "GET") {
          const filter: { protocol?: string; gameVersion?: string } = {};
          const protoParam = url.searchParams.get("protocol");
          if (protoParam) {
            const pRes = validateProtocol(protoParam);
            if (!pRes.ok) return errorResponse(400, pRes.code, pRes.message);
            filter.protocol = pRes.value;
          }
          const verParam = url.searchParams.get("gameVersion");
          if (verParam) {
            const vRes = normalizeGameVersion(verParam);
            if (!vRes.ok) return errorResponse(400, vRes.code, vRes.message);
            filter.gameVersion = vRes.value;
          }
          const tournaments = await getQueueStub(env).listPublicTournaments(filter);
          return jsonResponse({ tournaments });
        }

        if (request.method === "POST") {
          const queueStub = getQueueStub(env);
          const rateLimit = await queueStub.checkHttpRateLimit("tournaments_write", getClientIp(request));
          if (!rateLimit.allowed) {
            return rateLimitedResponse("POST /api/tournaments", rateLimit);
          }
          const rlHeaders = rateLimitHeaders(rateLimit);

          const bodyRes = await readOptionalBoundedJson<Record<string, unknown>>(request);
          if (!bodyRes.ok) {
            return errorResponse(bodyRes.status ?? 400, bodyRes.code, bodyRes.message, rlHeaders);
          }
          const body = bodyRes.value;

          const protocolRes = validateProtocol(
            body["protocol"] ?? request.headers.get("X-Matchmaker-Protocol") ?? undefined,
          );
          if (!protocolRes.ok) return errorResponse(400, protocolRes.code, protocolRes.message, rlHeaders);

          const nameRes = validateLabelString(body["name"], "name", "ModTheMew Cup", 48);
          if (!nameRes.ok) return errorResponse(400, nameRes.code, nameRes.message, rlHeaders);

          const formatRes = validateMode(body["format"] ?? "tournament_4v4", protocolRes.value);
          if (!formatRes.ok) return errorResponse(400, formatRes.code, formatRes.message, rlHeaders);

          const rulesetRes = validateLabelString(body["ruleset"], "ruleset", "purrgatory_4v4", 32);
          if (!rulesetRes.ok) return errorResponse(400, rulesetRes.code, rulesetRes.message, rlHeaders);

          const verRes = normalizeGameVersion(body["gameVersion"]);
          if (!verRes.ok) return errorResponse(400, verRes.code, verRes.message, rlHeaders);

          const hostRes = validatePlayerName(body["hostName"] ?? body["playerName"], "Organizer");
          if (!hostRes.ok) return errorResponse(400, hostRes.code, hostRes.message, rlHeaders);

          const entrantsRes = validateTournamentMaxEntrants(body["maxEntrants"]);
          if (!entrantsRes.ok) return errorResponse(400, entrantsRes.code, entrantsRes.message, rlHeaders);

          const isPublicRaw = body["isPublic"];
          if (isPublicRaw !== undefined && typeof isPublicRaw !== "boolean") {
            return errorResponse(400, "INVALID_IS_PUBLIC", "isPublic must be a boolean", rlHeaders);
          }
          const isPublic = isPublicRaw !== false;

          let arenaPool = ["open_pit", "four_pillars", "twin_bridges"];
          if (Array.isArray(body["arenaPool"]) && body["arenaPool"].length > 0) {
            const validatedPool: string[] = [];
            for (const a of body["arenaPool"].slice(0, 8)) {
              const aRes = validateArena(a);
              if (!aRes.ok) return errorResponse(400, aRes.code, aRes.message, rlHeaders);
              validatedPool.push(aRes.value);
            }
            if (validatedPool.length > 0) arenaPool = validatedPool;
          }

          const created = await queueStub.createTournament({
            name: nameRes.value,
            protocol: protocolRes.value,
            format: formatRes.value,
            ruleset: rulesetRes.value,
            gameVersion: verRes.value,
            hostName: hostRes.value,
            maxEntrants: entrantsRes.value,
            arenaPool,
            isPublic,
          });
          return jsonResponse(created, 201, rlHeaders);
        }

        return errorResponse(405, "METHOD_NOT_ALLOWED", "Unsupported HTTP method for /api/tournaments");
      }

      const tourneyMatchAction =
        /^\/api\/tournaments\/([^/]+)\/match\/(\d+)\/(room|result)$/.exec(pathname);
      if (tourneyMatchAction) {
        const codeRes = validateRoomCode(tourneyMatchAction[1]);
        if (!codeRes.ok) return errorResponse(400, codeRes.code, codeRes.message);
        const matchId = Number(tourneyMatchAction[2]);
        const subAction = tourneyMatchAction[3];
        if (!Number.isInteger(matchId) || matchId < 1 || matchId > 64) {
          return errorResponse(400, "INVALID_MATCH_ID", "matchId must be 1..64");
        }
        if (request.method !== "POST") {
          return errorResponse(405, "METHOD_NOT_ALLOWED", "Tournament match action requires POST");
        }

        const queueStub = getQueueStub(env);
        const rateLimit = await queueStub.checkHttpRateLimit("tournaments_write", getClientIp(request));
        if (!rateLimit.allowed) {
          return rateLimitedResponse(`POST /api/tournaments/:code/match/:id/${subAction}`, rateLimit);
        }
        const rlHeaders = rateLimitHeaders(rateLimit);

        const bodyRes = await readOptionalBoundedJson<Record<string, unknown>>(request);
        if (!bodyRes.ok) {
          return errorResponse(bodyRes.status ?? 400, bodyRes.code, bodyRes.message, rlHeaders);
        }
        const tokenRes = extractHostTokenFromRequest(
          bodyRes.value,
          request.headers.get("Authorization"),
        );
        if (!tokenRes.ok) {
          return errorResponse(tokenRes.status ?? 401, tokenRes.code, tokenRes.message, rlHeaders);
        }

        if (subAction === "room") {
          const openRes = await queueStub.openTournamentMatchRoomWithHostToken(
            codeRes.value,
            matchId,
            tokenRes.value,
          );
          if (!openRes.ok) {
            return errorResponse(openRes.status, openRes.code, openRes.message, rlHeaders);
          }
          return jsonResponse(openRes, 201, rlHeaders);
        }

        const winnerSeedRaw = bodyRes.value["winnerSeed"];
        if (typeof winnerSeedRaw !== "number" || !Number.isInteger(winnerSeedRaw) || winnerSeedRaw < 1) {
          return errorResponse(400, "INVALID_WINNER_SEED", "winnerSeed must be a positive integer", rlHeaders);
        }
        const turnsRaw = bodyRes.value["turns"] ?? 0;
        const turns = typeof turnsRaw === "number" && Number.isInteger(turnsRaw) && turnsRaw >= 0 ? turnsRaw : 0;
        const reasonRes = validateLabelString(bodyRes.value["reason"], "reason", "ko_elimination", 48);
        if (!reasonRes.ok) {
          return errorResponse(400, reasonRes.code, reasonRes.message, rlHeaders);
        }

        const repRes = await queueStub.reportTournamentMatchResultWithHostToken(
          codeRes.value,
          matchId,
          tokenRes.value,
          winnerSeedRaw,
          turns,
          reasonRes.value,
        );
        if (!repRes.ok) {
          return errorResponse(repRes.status, repRes.code, repRes.message, rlHeaders);
        }
        return jsonResponse(repRes, 200, rlHeaders);
      }

      const tourneyActionMatch = /^\/api\/tournaments\/([^/]+)(?:\/(join|start))?$/.exec(pathname);
      if (tourneyActionMatch) {
        const codeRes = validateRoomCode(tourneyActionMatch[1]);
        if (!codeRes.ok) return errorResponse(400, codeRes.code, codeRes.message);
        const action = tourneyActionMatch[2];
        const queueStub = getQueueStub(env);

        if (!action && request.method === "GET") {
          const tournament = await queueStub.getTournament(codeRes.value);
          if (!tournament) {
            return errorResponse(404, "TOURNAMENT_NOT_FOUND", "Tournament not found or expired");
          }
          return jsonResponse({ ok: true, tournament });
        }

        if (action === "join" && request.method === "POST") {
          const rateLimit = await queueStub.checkHttpRateLimit("tournaments_write", getClientIp(request));
          if (!rateLimit.allowed) {
            return rateLimitedResponse("POST /api/tournaments/:code/join", rateLimit);
          }
          const rlHeaders = rateLimitHeaders(rateLimit);

          const bodyRes = await readOptionalBoundedJson<Record<string, unknown>>(request);
          if (!bodyRes.ok) {
            return errorResponse(bodyRes.status ?? 400, bodyRes.code, bodyRes.message, rlHeaders);
          }
          const playerRes = validatePlayerName(bodyRes.value["playerName"], "Challenger");
          if (!playerRes.ok) return errorResponse(400, playerRes.code, playerRes.message, rlHeaders);
          const teamRes = validateLabelString(
            bodyRes.value["teamName"],
            "teamName",
            `${playerRes.value}'s Squad`,
            40,
          );
          if (!teamRes.ok) return errorResponse(400, teamRes.code, teamRes.message, rlHeaders);

          const joined = await queueStub.joinTournament(codeRes.value, playerRes.value, teamRes.value);
          if (!joined.ok) {
            return errorResponse(joined.status, joined.code, joined.message, rlHeaders);
          }
          return jsonResponse(joined, 200, rlHeaders);
        }

        if (action === "start" && request.method === "POST") {
          const rateLimit = await queueStub.checkHttpRateLimit("tournaments_write", getClientIp(request));
          if (!rateLimit.allowed) {
            return rateLimitedResponse("POST /api/tournaments/:code/start", rateLimit);
          }
          const rlHeaders = rateLimitHeaders(rateLimit);

          const bodyRes = await readOptionalBoundedJson<Record<string, unknown>>(request);
          if (!bodyRes.ok) {
            return errorResponse(bodyRes.status ?? 400, bodyRes.code, bodyRes.message, rlHeaders);
          }
          const tokenRes = extractHostTokenFromRequest(
            bodyRes.value,
            request.headers.get("Authorization"),
          );
          if (!tokenRes.ok) {
            return errorResponse(tokenRes.status ?? 401, tokenRes.code, tokenRes.message, rlHeaders);
          }

          const started = await queueStub.startTournamentWithHostToken(codeRes.value, tokenRes.value);
          if (!started.ok) {
            return errorResponse(started.status, started.code, started.message, rlHeaders);
          }
          return jsonResponse(started, 200, rlHeaders);
        }

        return errorResponse(405, "METHOD_NOT_ALLOWED", "Unsupported HTTP method for tournament route");
      }

      // 11. Retired-Cat Prestige Gauntlet ("Elite Four" Async Defenders & Ladder): /api/gauntlet/*
      if (pathname === "/api/gauntlet/defenders") {
        const queueStub = getQueueStub(env);
        if (request.method === "GET") {
          const filter: { protocol?: string; gameVersion?: string; tier?: GauntletTier; contentHash?: string } = {};
          const protoParam = url.searchParams.get("protocol");
          if (protoParam) {
            const pRes = validateProtocol(protoParam);
            if (!pRes.ok) return errorResponse(400, pRes.code, pRes.message);
            filter.protocol = pRes.value;
          }
          const verParam = url.searchParams.get("gameVersion");
          if (verParam) {
            const vRes = normalizeGameVersion(verParam);
            if (!vRes.ok) return errorResponse(400, vRes.code, vRes.message);
            filter.gameVersion = vRes.value;
          }
          const tierParam = url.searchParams.get("tier");
          if (tierParam) {
            const tRes = validateGauntletTier(tierParam);
            if (!tRes.ok) return errorResponse(400, tRes.code, tRes.message);
            filter.tier = tRes.value;
          }
          const hashParam = url.searchParams.get("contentHash");
          if (hashParam) {
            const hRes = validateContentHash(hashParam);
            if (!hRes.ok) return errorResponse(400, hRes.code, hRes.message);
            filter.contentHash = hRes.value;
          }
          const defenders = await queueStub.listGauntletDefenders(filter);
          return jsonResponse({ defenders });
        }

        if (request.method === "POST") {
          const rateLimit = await queueStub.checkHttpRateLimit("gauntlet_write", getClientIp(request));
          if (!rateLimit.allowed) {
            return rateLimitedResponse("POST /api/gauntlet/defenders", rateLimit);
          }
          const rlHeaders = rateLimitHeaders(rateLimit);

          const bodyRes = await readBoundedJson<Record<string, unknown>>(
            request,
            MAX_GAUNTLET_UPLOAD_BODY_BYTES,
          );
          if (!bodyRes.ok) {
            return errorResponse(bodyRes.status ?? 400, bodyRes.code, bodyRes.message, rlHeaders);
          }
          const body = bodyRes.value;

          const protoRes = validateProtocol(
            body["protocol"] ?? request.headers.get("X-Matchmaker-Protocol") ?? undefined,
          );
          if (!protoRes.ok) return errorResponse(400, protoRes.code, protoRes.message, rlHeaders);

          const verRes = normalizeGameVersion(body["gameVersion"]);
          if (!verRes.ok) return errorResponse(400, verRes.code, verRes.message, rlHeaders);

          const ownerRes = validatePlayerName(body["ownerName"] ?? body["playerName"], "Trainer");
          if (!ownerRes.ok) return errorResponse(400, ownerRes.code, ownerRes.message, rlHeaders);

          const squadRes = validateLabelString(
            body["squadName"],
            "squadName",
            `${ownerRes.value}'s Veterans`,
            40,
          );
          if (!squadRes.ok) return errorResponse(400, squadRes.code, squadRes.message, rlHeaders);

          let requestedTier: GauntletTier | undefined;
          if (body["tier"] !== undefined && body["tier"] !== "") {
            const tRes = validateGauntletTier(body["tier"]);
            if (!tRes.ok) return errorResponse(400, tRes.code, tRes.message, rlHeaders);
            requestedTier = tRes.value;
          }

          const rawCats = body["cats"];
          if (!Array.isArray(rawCats) || rawCats.length < 1 || rawCats.length > 4) {
            return errorResponse(
              400,
              "INVALID_CATS",
              "cats must be an array of 1..4 retired cat entries",
              rlHeaders,
            );
          }

          const cats: GauntletCatSummary[] = [];
          let totalBlobBytes = 0;
          for (const item of rawCats) {
            if (typeof item !== "object" || item === null || Array.isArray(item)) {
              return errorResponse(400, "INVALID_CAT_ENTRY", "Each cat entry must be an object", rlHeaders);
            }
            const rec = item as Record<string, unknown>;
            const nameRes = validateLabelString(rec["name"], "catName", "Veteran", 32);
            if (!nameRes.ok) return errorResponse(400, nameRes.code, nameRes.message, rlHeaders);
            const collarRes = validateLabelString(rec["collar"], "collar", "Collarless", 32);
            if (!collarRes.ok) return errorResponse(400, collarRes.code, collarRes.message, rlHeaders);

            const lvl = typeof rec["level"] === "number" && Number.isFinite(rec["level"])
              ? Math.max(1, Math.min(99, Math.round(rec["level"])))
              : 1;
            const totalStats =
              typeof rec["totalStats"] === "number" && Number.isFinite(rec["totalStats"])
                ? Math.max(7, Math.min(250, Math.round(rec["totalStats"])))
                : 35;
            const prestigeRank =
              typeof rec["prestigeRank"] === "number" && Number.isFinite(rec["prestigeRank"])
                ? Math.max(0, Math.min(10, Math.round(rec["prestigeRank"])))
                : 0;

            let blobHex: string | undefined;
            if (rec["blobHex"] !== undefined && rec["blobHex"] !== "") {
              if (typeof rec["blobHex"] !== "string" || !/^(?:[0-9a-fA-F]{2})+$/.test(rec["blobHex"])) {
                return errorResponse(400, "INVALID_CAT_BLOB", "blobHex must be valid even-length hex", rlHeaders);
              }
              const bytes = rec["blobHex"].length / 2;
              totalBlobBytes += bytes;
              if (totalBlobBytes > MAX_GAUNTLET_SQUAD_BLOB_BYTES) {
                return errorResponse(
                  413,
                  "SQUAD_BLOB_TOO_LARGE",
                  `Combined squad blobs exceed ${MAX_GAUNTLET_SQUAD_BLOB_BYTES} B cap`,
                  rlHeaders,
                );
              }
              blobHex = rec["blobHex"].toUpperCase();
            }

            cats.push({
              name: nameRes.value,
              collar: collarRes.value,
              level: lvl,
              totalStats,
              prestigeRank,
              ...(blobHex ? { blobHex } : {}),
            });
          }

          const hashRes = validateContentHash(body["contentHash"]);
          if (!hashRes.ok) return errorResponse(400, hashRes.code, hashRes.message, rlHeaders);
          const classesRes = validateCustomClasses(body["customClasses"]);
          if (!classesRes.ok) return errorResponse(400, classesRes.code, classesRes.message, rlHeaders);

          const uploaded = await queueStub.uploadGauntletDefender({
            protocol: protoRes.value,
            gameVersion: verRes.value,
            contentHash: hashRes.value,
            customClasses: classesRes.value,
            ownerName: ownerRes.value,
            squadName: squadRes.value,
            cats,
            ...(requestedTier ? { tier: requestedTier } : {}),
          });
          return jsonResponse(uploaded, 201, rlHeaders);
        }

        return errorResponse(405, "METHOD_NOT_ALLOWED", "Unsupported HTTP method for /api/gauntlet/defenders");
      }

      const defMatch = /^\/api\/gauntlet\/defenders\/([^/]+)(?:\/(remove|live))?$/.exec(pathname);
      if (defMatch) {
        const codeRes = validateRoomCode(defMatch[1]);
        if (!codeRes.ok) return errorResponse(400, codeRes.code, codeRes.message);
        const sub = defMatch[2];
        const queueStub = getQueueStub(env);

        if (!sub && request.method === "GET") {
          const def = await queueStub.getGauntletDefender(codeRes.value, true);
          if (!def) return errorResponse(404, "DEFENDER_NOT_FOUND", "Gauntlet defender not found");
          return jsonResponse({ ok: true, defender: def });
        }

        if ((sub === "remove" || (!sub && request.method === "DELETE")) && (request.method === "POST" || request.method === "DELETE")) {
          const rateLimit = await queueStub.checkHttpRateLimit("gauntlet_write", getClientIp(request));
          if (!rateLimit.allowed) {
            return rateLimitedResponse("POST /api/gauntlet/defenders/:code/remove", rateLimit);
          }
          const rlHeaders = rateLimitHeaders(rateLimit);
          const bodyRes = await readOptionalBoundedJson<Record<string, unknown>>(request);
          if (!bodyRes.ok) return errorResponse(bodyRes.status ?? 400, bodyRes.code, bodyRes.message, rlHeaders);
          const tokRes = extractOwnerTokenFromRequest(bodyRes.value, request.headers.get("Authorization"));
          if (!tokRes.ok) return errorResponse(tokRes.status ?? 401, tokRes.code, tokRes.message, rlHeaders);
          const rem = await queueStub.removeGauntletDefenderWithToken(codeRes.value, tokRes.value);
          if (!rem.ok) return errorResponse(rem.status, rem.code, rem.message, rlHeaders);
          return jsonResponse(rem, 200, rlHeaders);
        }

        if (sub === "live" && request.method === "POST") {
          const rateLimit = await queueStub.checkHttpRateLimit("gauntlet_write", getClientIp(request));
          if (!rateLimit.allowed) {
            return rateLimitedResponse("POST /api/gauntlet/defenders/:code/live", rateLimit);
          }
          const rlHeaders = rateLimitHeaders(rateLimit);
          const bodyRes = await readOptionalBoundedJson<Record<string, unknown>>(request);
          if (!bodyRes.ok) return errorResponse(bodyRes.status ?? 400, bodyRes.code, bodyRes.message, rlHeaders);
          const tokRes = extractOwnerTokenFromRequest(bodyRes.value, request.headers.get("Authorization"));
          if (!tokRes.ok) return errorResponse(tokRes.status ?? 401, tokRes.code, tokRes.message, rlHeaders);

          let liveRoom: string | null = null;
          if (bodyRes.value["roomCode"] !== undefined && bodyRes.value["roomCode"] !== null && bodyRes.value["roomCode"] !== "") {
            const rc = validateRoomCode(bodyRes.value["roomCode"]);
            if (!rc.ok) return errorResponse(400, rc.code, rc.message, rlHeaders);
            liveRoom = rc.value;
          }
          const upd = await queueStub.setGauntletLiveDefenseWithToken(codeRes.value, tokRes.value, liveRoom);
          if (!upd.ok) return errorResponse(upd.status, upd.code, upd.message, rlHeaders);
          return jsonResponse(upd, 200, rlHeaders);
        }

        return errorResponse(405, "METHOD_NOT_ALLOWED", "Unsupported HTTP method for gauntlet defender route");
      }

      if (pathname === "/api/gauntlet/runs" && request.method === "POST") {
        const queueStub = getQueueStub(env);
        const rateLimit = await queueStub.checkHttpRateLimit("gauntlet_write", getClientIp(request));
        if (!rateLimit.allowed) {
          return rateLimitedResponse("POST /api/gauntlet/runs", rateLimit);
        }
        const rlHeaders = rateLimitHeaders(rateLimit);
        const bodyRes = await readOptionalBoundedJson<Record<string, unknown>>(request);
        if (!bodyRes.ok) return errorResponse(bodyRes.status ?? 400, bodyRes.code, bodyRes.message, rlHeaders);
        const body = bodyRes.value;

        const protoRes = validateProtocol(
          body["protocol"] ?? request.headers.get("X-Matchmaker-Protocol") ?? undefined,
        );
        if (!protoRes.ok) return errorResponse(400, protoRes.code, protoRes.message, rlHeaders);

        const verRes = normalizeGameVersion(body["gameVersion"]);
        if (!verRes.ok) return errorResponse(400, verRes.code, verRes.message, rlHeaders);

        const challengerRes = validatePlayerName(body["challengerName"] ?? body["playerName"], "Challenger");
        if (!challengerRes.ok) return errorResponse(400, challengerRes.code, challengerRes.message, rlHeaders);

        let tier: GauntletTier = "standard";
        if (body["tier"] !== undefined && body["tier"] !== "") {
          const tRes = validateGauntletTier(body["tier"]);
          if (!tRes.ok) return errorResponse(400, tRes.code, tRes.message, rlHeaders);
          tier = tRes.value;
        }

        const stageCountRaw = body["stageCount"];
        const stageCount =
          typeof stageCountRaw === "number" && Number.isInteger(stageCountRaw) && stageCountRaw >= 1 && stageCountRaw <= 5
            ? stageCountRaw
            : 5;

        let excludeDefenderCode: string | undefined;
        if (typeof body["excludeDefenderCode"] === "string" && body["excludeDefenderCode"].trim()) {
          const ex = validateRoomCode(body["excludeDefenderCode"]);
          if (ex.ok) excludeDefenderCode = ex.value;
        }
        const excludeOwnerToken =
          typeof body["ownerToken"] === "string" && body["ownerToken"].trim()
            ? body["ownerToken"].trim()
            : undefined;

        const hashRes = validateContentHash(body["contentHash"]);
        if (!hashRes.ok) return errorResponse(400, hashRes.code, hashRes.message, rlHeaders);
        const strictContentMatch = body["strictContentMatch"] === true;

        const started = await queueStub.startGauntletRun({
          protocol: protoRes.value,
          gameVersion: verRes.value,
          challengerName: challengerRes.value,
          tier,
          contentHash: hashRes.value,
          strictContentMatch,
          stageCount,
          ...(excludeDefenderCode ? { excludeDefenderCode } : {}),
          ...(excludeOwnerToken ? { excludeOwnerToken } : {}),
        });
        if (!started.ok) return errorResponse(started.status, started.code, started.message, rlHeaders);
        return jsonResponse(started, 201, rlHeaders);
      }

      const runMatch = /^\/api\/gauntlet\/runs\/([0-9a-fA-F-]{8,64})(?:\/(stage))?$/.exec(pathname);
      if (runMatch) {
        const runId = runMatch[1]!;
        const sub = runMatch[2];
        const queueStub = getQueueStub(env);

        if (!sub && request.method === "GET") {
          const run = await queueStub.getGauntletRun(runId);
          if (!run) return errorResponse(404, "RUN_NOT_FOUND", "Gauntlet run not found or expired");
          return jsonResponse({ ok: true, run });
        }

        if (sub === "stage" && request.method === "POST") {
          const rateLimit = await queueStub.checkHttpRateLimit("gauntlet_write", getClientIp(request));
          if (!rateLimit.allowed) {
            return rateLimitedResponse("POST /api/gauntlet/runs/:runId/stage", rateLimit);
          }
          const rlHeaders = rateLimitHeaders(rateLimit);
          const bodyRes = await readBoundedJson<Record<string, unknown>>(request);
          if (!bodyRes.ok) return errorResponse(bodyRes.status ?? 400, bodyRes.code, bodyRes.message, rlHeaders);

          const stageRaw = bodyRes.value["stage"];
          if (typeof stageRaw !== "number" || !Number.isInteger(stageRaw) || stageRaw < 1 || stageRaw > 5) {
            return errorResponse(400, "INVALID_STAGE", "stage must be an integer 1..5", rlHeaders);
          }
          const wonRaw = bodyRes.value["won"];
          if (typeof wonRaw !== "boolean") {
            return errorResponse(400, "INVALID_WON", "won must be a boolean", rlHeaders);
          }

          const reported = await queueStub.reportGauntletStage(runId, stageRaw, wonRaw);
          if (!reported.ok) return errorResponse(reported.status, reported.code, reported.message, rlHeaders);
          return jsonResponse(reported, 200, rlHeaders);
        }

        return errorResponse(405, "METHOD_NOT_ALLOWED", "Unsupported HTTP method for gauntlet run route");
      }

      return errorResponse(404, "NOT_FOUND", `Route not found: ${request.method} ${pathname}`);
    } catch (err) {
      const message = err instanceof Error ? err.message : String(err);
      logError("unhandled_worker_error", {
        method: request.method,
        path: pathname,
        error: message,
      });
      return errorResponse(500, "INTERNAL_ERROR", "Internal matchmaker error");
    }
  },
} satisfies ExportedHandler<Env>;
