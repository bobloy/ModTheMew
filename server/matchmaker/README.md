# ModTheMew Open Multi-Protocol Matchmaker & WebSocket Relay (`server/matchmaker/`)

Zero-port-forwarding, zero-IP-sharing internet matchmaking and WebSocket relay server built on **Cloudflare Workers + SQLite Durable Objects + WebSocket Hibernation**, plus a zero-dependency local Node.js dev server (`local_relay.mjs`) for offline CI and LAN testing.

Designed as an **open multi-protocol multiplayer relay for all Mewgenics multiplayer mods**:
- `protocol: "modthemew"` (default — ModTheMew VS `vs_1v1`, `vs_2v2`, `tournament_4v4` & Co-op `coop_2p`, `coop_4p`)
- Extensible `protocol` isolation (`"comeow"`, `"mgmp"`, `"pvp"`, `"generic_relay"`, or any `/^[a-z0-9][a-z0-9_.-]{0,31}$/` identifier) so rooms, Quick Match queues, and lobby listings isolate cleanly by `(protocol, mode, gameVersion)`.

---

## Architecture

- **`cloudflare.config.ts`** — Typed programmatic Worker configuration (`cf/config`) declaring `MatchmakerQueueDO` and `GameRoomDO` with SQLite storage, `nodejs_compat`, and Workers Logs + Traces observability.
- **`src/index.ts`** — Stateless Worker entrypoint handling CORS, bounded streaming JSON parsing (`16 KB` HTTP body cap), routing to `MatchmakerQueueDO` (`idFromName("global")`) and `GameRoomDO` (`idFromName(roomCode)`), and WebSocket upgrade validation.
- **`src/queue_do.ts` (`MatchmakerQueueDO`)** — SQLite-backed Durable Object managing FIFO Quick Match pairing by `(protocol, mode, gameVersion)`, collision-free 4-character unambiguous room code allocation (`ABCDEFGHJKLMNPQRSTUVWXYZ23456789`, excluding `0/O/1/I`), public lobby directory queries, and automatic stale ticket/room cleanup via Durable Object alarms.
- **`src/room_do.ts` (`GameRoomDO`)** — Per-room SQLite + **WebSocket Hibernation API** Durable Object (`ctx.acceptWebSocket`, `webSocketMessage`, `webSocketClose`, `webSocketError`, `ws.serializeAttachment`) so idle rooms hibernate at near-zero compute cost while preserving seat ownership, rate-limit counters, and token reservations across evictions.
- **`local_relay.mjs`** — Standalone zero-dependency Node.js (`node:http` + RFC 6455 WebSocket) implementation of the exact same contract that starts on `127.0.0.1:19480` in `<100 ms` for `tools/run_live_tests.py` and offline testing.

---

## Quick Start (Local Development, Testing & Self-Hosting)

### 1. Install & Verify Locally

```bash
cd server/matchmaker
npm install
npm run cf-typegen
npm run typecheck
npm test
```

`npm test` runs both:
- `npm run test:workers` — Vitest + `@cloudflare/vitest-plugin` inside Cloudflare's `workerd` runtime (exercising SQLite Durable Objects, alarms, and `evictDurableObject` WebSocket Hibernation).
- `npm run test:local` — End-to-end TCP + real `WebSocket` tests against `local_relay.mjs`.

### 2. Run Locally for Game / CI Testing (`127.0.0.1:19480`)

**Option A — Zero-dependency instant Node relay (<100 ms startup, ideal for `tools/run_live_tests.py`):**
```bash
node server/matchmaker/local_relay.mjs --host 127.0.0.1 --port 19480
```

**Option B — Cloudflare Workers local runtime via `cf dev`:**
```bash
cd server/matchmaker
cf dev -- --host 127.0.0.1 --port 19480
```

### 3. Build & Deploy to Your Own Cloudflare Account

This project uses Cloudflare's official `cf` CLI with `cloudflare.config.ts` (no Wrangler config needed):

```bash
cd server/matchmaker
cf build
cf auth login          # or set CLOUDFLARE_API_TOKEN + CLOUDFLARE_ACCOUNT_ID in CI
cf deploy --dry-run    # preview deployment plan
cf deploy              # deploy Worker + SQLite Durable Objects
```

---

## HTTP & WebSocket Protocol Contract (`v1`)

All HTTP endpoints emit CORS headers (`Access-Control-Allow-Origin: *`) and JSON responses (`Content-Type: application/json; charset=utf-8`). Errors return `{ "ok": false, "error": { "code": "...", "message": "..." } }`.

### `GET /api/health`
Returns server status and capabilities:
```json
{
  "ok": true,
  "service": "modthemew-matchmaker",
  "protocolVersion": 1,
  "defaultProtocol": "modthemew",
  "knownProtocols": ["modthemew", "comeow", "mgmp", "pvp", "generic_relay"],
  "supportedModes": ["vs_1v1", "vs_2v2", "tournament_4v4", "coop_2p", "coop_4p", "raid_coop", "raid_boss", "gauntlet"],
  "capabilities": ["matchmaking", "rooms", "spectators", "raids", "tournaments", "gauntlet", "custom_classes"],
  "maxFrameBytes": 262144,
  "timestamp": "2026-12-27T00:00:00.000Z"
}
```

### `POST /api/matchmake` (Quick Match)
Pairs waiting players strictly by `(protocol, mode, gameVersion)` (`v1.1` never pairs with `v1.2`; `modthemew` never pairs with `comeow`).

**Request:**
```json
{
  "protocol": "modthemew",
  "mode": "vs_1v1",
  "arena": "open_pit",
  "gameVersion": "v1.1",
  "playerName": "Alice"
}
```

**Response when queued (first player):**
```json
{
  "status": "queued",
  "ticketId": "550e8400-e29b-41d4-a716-446655440000",
  "protocol": "modthemew",
  "mode": "vs_1v1",
  "arena": "open_pit",
  "gameVersion": "v1.1",
  "pollPath": "/api/matchmake/550e8400-e29b-41d4-a716-446655440000",
  "cancelPath": "/api/queue/cancel"
}
```

**Response when matched immediately (second player, or `GET /api/matchmake/:ticketId` for first player):**
```json
{
  "status": "matched",
  "roomCode": "MEW7",
  "protocol": "modthemew",
  "mode": "vs_1v1",
  "arena": "open_pit",
  "gameVersion": "v1.1",
  "seat": 2,
  "host": false,
  "token": "<48-char-hex-seat-token>",
  "wsPath": "/ws/room/MEW7?player=Bob&seat=2&token=<48-char-hex-seat-token>"
}
```
*(When Seat 1 polls `GET /api/matchmake/:ticketId`, it receives `seat: 1`, `host: true`, `hostToken`, `token`, and `wsPath`.)*

### `POST /api/queue/cancel`
Cancels an active `queued` ticket:
- **Request:** `{ "ticketId": "..." }`
- **Response:** `{ "ok": true, "ticketId": "...", "status": "canceled" }`

### `POST /api/rooms` (Create Public or Private Room)
- **Request:**
  ```json
  {
    "protocol": "modthemew",
    "mode": "vs_2v2",
    "arena": "four_pillars",
    "hostName": "Alice",
    "maxPlayers": 2,
    "isPublic": true,
    "gameVersion": "v1.1"
  }
  ```
- **Response (`201 Created`):**
  ```json
  {
    "roomCode": "MEW7",
    "seat": 1,
    "host": true,
    "protocol": "modthemew",
    "mode": "vs_2v2",
    "arena": "four_pillars",
    "hostName": "Alice",
    "maxPlayers": 2,
    "isPublic": true,
    "gameVersion": "v1.1",
    "hostToken": "<48-char-hex>",
    "token": "<48-char-hex>",
    "wsPath": "/ws/room/MEW7?player=Alice&seat=1&token=<48-char-hex>"
  }
  ```

### `GET /api/lobbies?protocol=...&mode=...&gameVersion=...`
Lists open, non-full, non-expired public rooms filtered by optional `protocol`, `mode`, and `gameVersion`:
```json
{
  "lobbies": [
    {
      "roomCode": "MEW7",
      "protocol": "modthemew",
      "mode": "vs_2v2",
      "arena": "four_pillars",
      "hostName": "Alice",
      "gameVersion": "v1.1",
      "playerCount": 1,
      "maxPlayers": 2,
      "ageSeconds": 5,
      "createdAt": 1798414000000,
      "wsPath": "/ws/room/MEW7"
    }
  ]
}
```

### Room Management & Read-Only Spectator Endpoints
- **`GET /api/rooms/:code`** — Live room metadata, `playerCount`, `connectedCount`, `maxPlayers`, `allowSpectators`, `spectatorCount`, `maxSpectators`, and connected `peers`.
- **`POST /api/rooms/:code/join`** — Pre-flight validation (`{ "playerName": "Bob", "protocol"?: "modthemew", "gameVersion"?: "v1.1" }`) returning `{ "roomCode", "seat", "host": false, "wsPath" }` (or `409 PROTOCOL_MISMATCH` / `VERSION_MISMATCH` / `ROOM_FULL`).
- **`POST /api/rooms/:code/spectate`** — Pre-flight validation for read-only spectators (`role=spectator`, `seat: 0`, up to `maxSpectators`, default `16`). Does not consume a player seat; receives all broadcast & unicast player `relay` frames while any outbound `relay` frame from a spectator is rejected with `SPECTATOR_READ_ONLY`.
- **`POST /api/rooms/:code/heartbeat`** — Refreshes room idle TTL.
- **`POST /api/rooms/:code/leave`** — Requires the room's `hostToken` (either `{ "hostToken": "<48-char-hex>" }` in the JSON body or `Authorization: Bearer <hostToken>`, verified via SHA-256 `timingSafeEqual`). Rejects missing credentials with `401 HOST_TOKEN_REQUIRED` and invalid/non-host tokens with `403 INVALID_HOST_TOKEN`; closes the room and disconnects remaining sockets on `200 OK`.

### Shared-HP Raid Events API (`/api/raids`)
- **`POST /api/raids`** — Creates a Shared-HP Raid Event (`bossPreset`: `"mega_behemoth" | "void_matriarch" | "purrgatory_titan"` or custom `bossName`/`maxHp`/`phases`), returning `raidCode`, `hostToken`, and initial raid snapshot.
- **`GET /api/raids?protocol=...&gameVersion=...`** — Lists public active Raid Events.
- **`GET /api/raids/:code`** — Live Raid Boss state (`currentHp`, `maxHp`, `phaseIndex`, `phaseName`, `activeModifier`, damage leaderboard `participants`, active `squadBuffs`, `recentEvents`).
- **`POST /api/raids/:code/join`** — Registers a player/squad into the raid.
- **`POST /api/raids/:code/damage`** — Atomically applies damage (`0..50000`) and/or broadcasts a cross-squad buff (`{ type, label, value }`), auto-triggering phase transitions and `status: "defeated"` at `0 HP`.
- **`POST /api/raids/:code/close`** — Host-authenticated (`hostToken`, `401`/`403`/`200`) early close.

### Online Tournament Brackets API (`/api/tournaments`)
- **`POST /api/tournaments`** — Creates a 2 / 4 / 8 / 16-entrant single-elimination bracket (`name`, `format`, `ruleset`, `arenaPool`, `hostName`), returning `tournamentCode`, `hostToken`, and bracket snapshot.
- **`GET /api/tournaments?protocol=...&gameVersion=...`** — Lists public open/in-progress tournaments.
- **`GET /api/tournaments/:code`** — Full bracket snapshot (`entrants`, `matches`, `roomCode`/`spectateWsPath`, `championSeed`/`championTeam`).
- **`POST /api/tournaments/:code/join`** — Registers a player/team entrant and assigns seed.
- **`POST /api/tournaments/:code/start`** — Host-authenticated (`hostToken`) lock & symmetric seeding (auto-advancing BYEs).
- **`POST /api/tournaments/:code/match/:matchId/room`** — Host-authenticated (`hostToken`) creation of a live spectator-enabled `GameRoomDO` for that bracket match.
- **`POST /api/tournaments/:code/match/:matchId/result`** — Host-authenticated (`hostToken`) winner recording, automatic advancement into the next round, and champion crowning.

### Retired-Cat Prestige Gauntlet API (`/api/gauntlet`)
- **`POST /api/gauntlet/defenders`** — Uploads an autonomous retired-cat defender squad (`ownerName`, `squadName`, `cats[]` with optional LZ4 `blobHex`, max `96 KB` HTTP body / `64 KB` squad blob total), auto-classifying into `standard`, `veteran`, or `prestige` tier and returning `defenderCode` + `ownerToken` (30-day TTL).
- **`GET /api/gauntlet/defenders?tier=...&protocol=...&limit=...`** — Lists autonomous defenders ordered by ELO rating (summaries without raw blobs).
- **`GET /api/gauntlet/defenders/:code`** — Full defender snapshot including LZ4 `blobHex` entries for spawning.
- **`POST /api/gauntlet/defenders/:code/live`** — Owner-authenticated (`ownerToken`, SHA-256 `timingSafeEqual`, `401`/`403`/`200`) toggle setting or clearing `liveDefenseRoom` (optional 4-char relay room code for live 1v1 defense takeover).
- **`POST /api/gauntlet/defenders/:code/remove`** — Owner-authenticated (`ownerToken`, `401`/`403`/`200`) removal from the defender pool.
- **`POST /api/gauntlet/runs`** — Starts a 1..5-stage Elite Four + Champion ladder (`challengerName`, `tier`, `stageCount`, optional `excludeDefenderCode`), sampling ascending ELO elites plus the top-rated Champion (6-hour TTL).
- **`GET /api/gauntlet/runs/:runId`** — Fetches current Gauntlet run progress and stage matchups.
- **`POST /api/gauntlet/runs/:runId/stage`** — Records a stage win/loss (`{ stage, won }`), advances the challenger or finishes the run, and updates the autonomous defender's `wins`/`losses` and ELO `rating`.

### Vanilla vs. Custom-Class Content Isolation (`contentHash` & `customClasses`)
- Every Quick Match ticket (`POST /api/matchmake`), Room (`POST /api/rooms`, `GET /api/lobbies`, `POST /api/rooms/:code/join`), and Prestige Gauntlet defender/run (`/api/gauntlet/defenders`, `/api/gauntlet/runs`) carries `contentHash` (`"vanilla"` by default, or `"modded:<12-hex>"`) and `customClasses[]`.
- Quick Match pairs strictly on `(protocol, mode, gameVersion, contentHash)`.
- Joining a modded room with a different `contentHash` returns `409 CONTENT_MISMATCH` naming the room's required `customClasses` (unless `allowModMismatch: true`).
- Vanilla Prestige Gauntlet challengers never receive modded defenders; modded challengers prioritize matching-modpack defenders and can also fight vanilla defenders (unless `strictContentMatch: true`).

### HTTP Rate Limiting
Per-IP fixed-window (`60s`) rate limits are enforced inside `MatchmakerQueueDO` SQLite storage (and in-memory in `local_relay.mjs`) with zero zone-wide rules:
- `POST /api/rooms`: `10` requests / `60s`
- `POST /api/matchmake`: `20` requests / `60s`
- `POST /api/rooms/:code/leave`: `15` requests / `60s`
- `POST /api/raids*` (mutations): `20` requests / `60s`
- `POST /api/tournaments*` (mutations): `15` requests / `60s`
- `POST /api/gauntlet/*` (mutations): `15` requests / `60s`

Allowed and rejected responses include `X-RateLimit-Limit`, `X-RateLimit-Remaining`, and `X-RateLimit-Reset`. Exceeding a bucket returns `429 Too Many Requests` with `Retry-After` (seconds) and `{ "ok": false, "error": { "code": "RATE_LIMITED", "message": "...", "retryAfter": <seconds> } }`.

---

## WebSocket Relay Protocol (`wss://<host>/ws/room/:code?player=...&seat=...&token=...`)

### Server -> Client Control Frames
- **`welcome`** (sent immediately upon connection):
  ```json
  {
    "op": "welcome",
    "roomCode": "MEW7",
    "protocol": "modthemew",
    "mode": "vs_2v2",
    "arena": "four_pillars",
    "gameVersion": "v1.1",
    "seat": 1,
    "host": true,
    "maxPlayers": 2,
    "peers": [{ "seat": 1, "playerName": "Alice", "host": true }]
  }
  ```
- **`peer_joined`** / **`peer_left`**:
  - `{"op":"peer_joined","roomCode":"MEW7","seat":2,"playerName":"Bob","host":false,"peers":[...]}`
  - `{"op":"peer_left","roomCode":"MEW7","seat":2,"playerName":"Bob","hostSeat":1,"reason":"disconnected","peers":[...]}`
- **`pong`**: `{"op":"pong","ts":123456}` (in response to `{"op":"ping","ts":123456}`)
- **`error`**: `{"op":"error","code":"PAYLOAD_TOO_LARGE"|"RATE_LIMITED"|...,"message":"..."}`

### Client <-> Server `relay` Frames (Up to `256 KB` Payload)
- **Client sends:**
  ```json
  {
    "op": "relay",
    "type": "VS_HELLO",
    "payload": "ver=0.6.0;seat=1;arena=four_pillars",
    "isBinary": false,
    "toSeat": 0
  }
  ```
  - For binary packets such as LZ4 `MTMC` `CatBlob` (`MTM_CAT_BLOB`), set `"isBinary": true` and encode bytes as base64 (or hex with `"encoding": "hex"`), or send a raw binary `VsTransport.BuildWireFrame` WebSocket message up to `256 KB` (`262,144` bytes).
  - `toSeat: 0` broadcasts to all other connected peers in the room; `toSeat: 1..4` unicasts only to that seat.
- **Server stamps authentic `fromSeat` (preventing spoofing) and delivers:**
  ```json
  {
    "op": "relay",
    "type": "VS_HELLO",
    "payload": "ver=0.6.0;seat=1;arena=four_pillars",
    "isBinary": false,
    "fromSeat": 1,
    "toSeat": 0
  }
  ```
