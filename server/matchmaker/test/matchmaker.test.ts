import { env, exports } from "cloudflare:workers";
import {
  evictDurableObject,
  reset,
  runDurableObjectAlarm,
  runInDurableObject,
} from "cloudflare:test";
import { afterEach, describe, expect, it } from "vitest";
import {
  HTTP_RATE_LIMITS,
  MAX_WS_PAYLOAD_BYTES,
  ROOM_CODE_ALPHABET,
  type CreateRoomResponse,
  type MatchmakeResponse,
  type PublicLobbySummary,
  type ServerControlFrame,
} from "../src/protocol.ts";

afterEach(async () => {
  await reset();
});

class WsInbox {
  private readonly queue: ServerControlFrame[] = [];
  private readonly waiters: Array<{
    predicate: (frame: ServerControlFrame) => boolean;
    resolve: (frame: ServerControlFrame) => void;
    reject: (err: Error) => void;
  }> = [];

  constructor(readonly socket: WebSocket) {
    socket.addEventListener("message", (event) => {
      const parsed = JSON.parse(String(event.data)) as ServerControlFrame;
      for (let i = 0; i < this.waiters.length; i++) {
        const waiter = this.waiters[i]!;
        if (waiter.predicate(parsed)) {
          this.waiters.splice(i, 1);
          waiter.resolve(parsed);
          return;
        }
      }
      this.queue.push(parsed);
    });
  }

  next(
    predicate: (frame: ServerControlFrame) => boolean = () => true,
    timeoutMs = 3_000,
  ): Promise<ServerControlFrame> {
    const idx = this.queue.findIndex(predicate);
    if (idx >= 0) {
      const [found] = this.queue.splice(idx, 1);
      return Promise.resolve(found!);
    }

    return new Promise<ServerControlFrame>((resolve, reject) => {
      const timer = setTimeout(() => {
        const pos = this.waiters.findIndex((w) => w.resolve === wrappedResolve);
        if (pos >= 0) {
          this.waiters.splice(pos, 1);
        }
        reject(new Error(`Timed out waiting for WebSocket frame after ${timeoutMs}ms`));
      }, timeoutMs);

      const wrappedResolve = (frame: ServerControlFrame) => {
        clearTimeout(timer);
        resolve(frame);
      };

      this.waiters.push({ predicate, resolve: wrappedResolve, reject });
    });
  }
}

async function openWsClient(wsPath: string): Promise<{ ws: WebSocket; inbox: WsInbox; welcome: Extract<ServerControlFrame, { op: "welcome" }> }> {
  const response = await exports.default.fetch(`https://matchmaker.example${wsPath}`, {
    headers: { Upgrade: "websocket" },
  });
  expect(response.status).toBe(101);
  const ws = response.webSocket;
  if (!ws) {
    throw new Error("Expected response.webSocket on 101 Switching Protocols");
  }
  const inbox = new WsInbox(ws);
  ws.accept();
  const welcome = await inbox.next((f) => f.op === "welcome");
  if (welcome.op !== "welcome") {
    throw new Error(`Expected welcome frame, got ${welcome.op}`);
  }
  return { ws, inbox, welcome };
}

function buildSyntheticMtmcCatBlob(lz4ByteLength: number, saveId = 4242n, catName = "Sir Meows-a-Lot"): Uint8Array {
  const nameBytes = new TextEncoder().encode(catName);
  const total = 24 + nameBytes.byteLength + lz4ByteLength;
  const buf = new Uint8Array(total);
  const view = new DataView(buf.buffer);
  // Magic "MTMC", wire version 1, flags 0
  buf[0] = 0x4d;
  buf[1] = 0x54;
  buf[2] = 0x4d;
  buf[3] = 0x43;
  buf[4] = 1;
  buf[5] = 0;
  view.setUint16(6, nameBytes.byteLength, true);
  view.setBigUint64(8, saveId, true);
  view.setInt32(16, lz4ByteLength, true);
  buf.set(nameBytes, 20);
  for (let i = 0; i < lz4ByteLength; i++) {
    buf[20 + nameBytes.byteLength + i] = (i * 73 + 19) & 0xff;
  }
  view.setUint32(20 + nameBytes.byteLength + lz4ByteLength, 0xdeadbeef, true);
  return buf;
}

describe("Cloudflare Workers + Durable Objects Matchmaker & WebSocket Relay", () => {
  it("1. serves GET /api/health with CORS headers and multi-protocol capabilities", async () => {
    const res = await exports.default.fetch("https://matchmaker.example/api/health");
    expect(res.status).toBe(200);
    expect(res.headers.get("Access-Control-Allow-Origin")).toBe("*");

    const body = (await res.json()) as {
      ok: boolean;
      service: string;
      protocolVersion: number;
      defaultProtocol: string;
      knownProtocols: string[];
      supportedModes: string[];
      capabilities?: string[];
      maxFrameBytes: number;
    };
    expect(body.ok).toBe(true);
    expect(body.service).toBe("modthemew-matchmaker");
    expect(body.protocolVersion).toBe(1);
    expect(body.defaultProtocol).toBe("modthemew");
    expect(body.knownProtocols).toEqual(
      expect.arrayContaining(["modthemew", "comeow", "mgmp", "pvp", "generic_relay"]),
    );
    expect(body.supportedModes).toEqual([
      "vs_1v1",
      "vs_2v2",
      "tournament_4v4",
      "coop_2p",
      "coop_4p",
      "raid_coop",
      "raid_boss",
      "gauntlet",
    ]);
    expect(body.capabilities).toEqual(
      expect.arrayContaining(["matchmaking", "rooms", "spectators", "raids", "tournaments", "gauntlet", "custom_classes"]),
    );
    expect(body.maxFrameBytes).toBe(MAX_WS_PAYLOAD_BYTES);
  });

  it("2. Quick Match pairs compatible (protocol, mode, gameVersion) players and isolates v1.1 vs v1.2 and comeow vs modthemew", async () => {
    // Player 1 queues on v1.1 (default protocol "modthemew")
    const p1Res = await exports.default.fetch("https://matchmaker.example/api/matchmake", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({
        playerName: "Alice_v11",
        mode: "vs_1v1",
        arena: "four_pillars",
        gameVersion: "v1.1",
      }),
    });
    expect(p1Res.status).toBe(200);
    const p1Ticket = (await p1Res.json()) as MatchmakeResponse;
    expect(p1Ticket.status).toBe("queued");
    if (p1Ticket.status !== "queued") throw new Error("Expected queued");

    // Player on v1.2 must NOT pair with waiting v1.1 player
    const v12Res = await exports.default.fetch("https://matchmaker.example/api/matchmake", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({
        playerName: "Charlie_v12",
        mode: "vs_1v1",
        gameVersion: "v1.2",
      }),
    });
    const v12Ticket = (await v12Res.json()) as MatchmakeResponse;
    expect(v12Ticket.status).toBe("queued");

    // Player on protocol "comeow" (even on v1.1 + vs_1v1) must NOT pair with "modthemew"
    const comeowRes = await exports.default.fetch("https://matchmaker.example/api/matchmake", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({
        protocol: "comeow",
        playerName: "CoMeowHost",
        mode: "vs_1v1",
        gameVersion: "v1.1",
      }),
    });
    const comeowTicket = (await comeowRes.json()) as MatchmakeResponse;
    expect(comeowTicket.status).toBe("queued");

    // Polling P1 confirms P1 is still queued (unmatched)
    const pollBefore = (await (
      await exports.default.fetch(`https://matchmaker.example${p1Ticket.pollPath}`)
    ).json()) as MatchmakeResponse;
    expect(pollBefore.status).toBe("queued");

    // Player 2 arrives on v1.1 + modthemew -> immediately pairs with Alice_v11!
    const p2Res = await exports.default.fetch("https://matchmaker.example/api/matchmake", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({
        playerName: "Bob_v11",
        mode: "vs_1v1",
        gameVersion: "1.1", // canonicalizes to "v1.1"
      }),
    });
    expect(p2Res.status).toBe(200);
    const p2Match = (await p2Res.json()) as MatchmakeResponse;
    expect(p2Match.status).toBe("matched");
    if (p2Match.status !== "matched") throw new Error("Expected matched");
    expect(p2Match.seat).toBe(2);
    expect(p2Match.host).toBe(false);
    expect(p2Match.protocol).toBe("modthemew");
    expect(p2Match.gameVersion).toBe("v1.1");
    expect(p2Match.arena).toBe("four_pillars");
    expect(p2Match.roomCode).toHaveLength(4);
    for (const ch of p2Match.roomCode) {
      expect(ROOM_CODE_ALPHABET.includes(ch)).toBe(true);
    }

    // Alice polls her ticket and receives seat 1 (host: true) in the same room!
    const pollAfter = (await (
      await exports.default.fetch(`https://matchmaker.example${p1Ticket.pollPath}`)
    ).json()) as MatchmakeResponse;
    expect(pollAfter.status).toBe("matched");
    if (pollAfter.status !== "matched") throw new Error("Expected P1 matched");
    expect(pollAfter.roomCode).toBe(p2Match.roomCode);
    expect(pollAfter.seat).toBe(1);
    expect(pollAfter.host).toBe(true);

    // Even if Seat 2 connects BEFORE Seat 1 (real-world polling race!), Seat 2 gets seat 2 and Seat 1 gets seat 1
    const c2 = await openWsClient(p2Match.wsPath);
    expect(c2.welcome.seat).toBe(2);
    expect(c2.welcome.host).toBe(false);

    const c1 = await openWsClient(pollAfter.wsPath);
    expect(c1.welcome.seat).toBe(1);
    expect(c1.welcome.host).toBe(true);

    const p2SawJoin = await c2.inbox.next((f) => f.op === "peer_joined");
    expect(p2SawJoin.op === "peer_joined" && p2SawJoin.seat).toBe(1);

    // Cancel Charlie's v1.2 waiting ticket cleanly
    if (v12Ticket.status === "queued") {
      const cancelRes = await exports.default.fetch("https://matchmaker.example/api/queue/cancel", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ ticketId: v12Ticket.ticketId }),
      });
      expect(cancelRes.status).toBe(200);
      const afterCancel = await exports.default.fetch(`https://matchmaker.example${v12Ticket.pollPath}`);
      expect(afterCancel.status).toBe(404);
    }

    c1.ws.close(1000, "done");
    c2.ws.close(1000, "done");
  });

  it("3. Public Room lifecycle -> GET /api/lobbies -> Join -> VS_HELLO, VS_ACTION_MTMA, VS_SNAPSHOT, 64 KB binary CatBlob, COOP_MOD_SYNC, Hibernation eviction, and disconnect cleanup", async () => {
    // Create a public ModTheMew room AND a public CoMeow room to test ?protocol= lobby filtering
    const createRes = await exports.default.fetch("https://matchmaker.example/api/rooms", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({
        protocol: "modthemew",
        mode: "vs_2v2",
        arena: "twin_bridges",
        hostName: "MaxwellHost",
        maxPlayers: 2,
        isPublic: true,
        gameVersion: "v1.1",
      }),
    });
    expect(createRes.status).toBe(201);
    const created = (await createRes.json()) as CreateRoomResponse;
    expect(created.roomCode).toHaveLength(4);
    expect(created.hostToken.length).toBeGreaterThanOrEqual(32);

    await exports.default.fetch("https://matchmaker.example/api/rooms", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({
        protocol: "comeow",
        mode: "coop_campaign",
        arena: "campaign",
        hostName: "OtherModHost",
        maxPlayers: 4,
        isPublic: true,
        gameVersion: "v1.1",
      }),
    });

    // Verify room appears in GET /api/lobbies filtered by protocol, mode, and gameVersion
    const lobbiesRes = await exports.default.fetch(
      "https://matchmaker.example/api/lobbies?protocol=modthemew&mode=vs_2v2&gameVersion=v1.1",
    );
    expect(lobbiesRes.status).toBe(200);
    const { lobbies } = (await lobbiesRes.json()) as { lobbies: PublicLobbySummary[] };
    expect(lobbies).toHaveLength(1);
    expect(lobbies[0]!.roomCode).toBe(created.roomCode);
    expect(lobbies[0]!.hostName).toBe("MaxwellHost");
    expect(lobbies[0]!.arena).toBe("twin_bridges");
    expect(lobbies[0]!.playerCount).toBe(1);
    expect(lobbies[0]!.maxPlayers).toBe(2);

    // Join endpoint validates protocol/version and returns joiner wsPath
    const badProtoJoin = await exports.default.fetch(
      `https://matchmaker.example/api/rooms/${created.roomCode}/join`,
      {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ playerName: "WrongMod", protocol: "mgmp" }),
      },
    );
    expect(badProtoJoin.status).toBe(409);

    const joinRes = await exports.default.fetch(
      `https://matchmaker.example/api/rooms/${created.roomCode}/join`,
      {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({
          playerName: "HopscotchPeer",
          protocol: "modthemew",
          gameVersion: "v1.1",
        }),
      },
    );
    expect(joinRes.status).toBe(200);
    const joinedInfo = (await joinRes.json()) as { seat: number; wsPath: string };
    expect(joinedInfo.seat).toBe(2);

    // Connect both WebSocket clients
    const hostClient = await openWsClient(created.wsPath);
    expect(hostClient.welcome.seat).toBe(1);
    expect(hostClient.welcome.host).toBe(true);
    expect(hostClient.welcome.protocol).toBe("modthemew");

    const peerClient = await openWsClient(joinedInfo.wsPath);
    expect(peerClient.welcome.seat).toBe(2);
    expect(peerClient.welcome.host).toBe(false);
    expect(peerClient.welcome.peers).toHaveLength(2);

    const hostSawJoin = await hostClient.inbox.next((f) => f.op === "peer_joined");
    expect(hostSawJoin.op === "peer_joined" && hostSawJoin.playerName).toBe("HopscotchPeer");

    // Full room (2/2) must now be excluded from GET /api/lobbies!
    const fullLobbies = (await (
      await exports.default.fetch(
        "https://matchmaker.example/api/lobbies?protocol=modthemew&mode=vs_2v2&gameVersion=v1.1",
      )
    ).json()) as { lobbies: PublicLobbySummary[] };
    expect(fullLobbies.lobbies).toHaveLength(0);

    // Ping / Pong heartbeat
    hostClient.ws.send(JSON.stringify({ op: "ping", ts: 123456 }));
    const pong = await hostClient.inbox.next((f) => f.op === "pong");
    expect(pong).toEqual({ op: "pong", ts: 123456 });

    // (a) VS_HELLO (also verifies anti-spoofing: client sends fake fromSeat=99, server stamps authentic fromSeat=1!)
    hostClient.ws.send(
      JSON.stringify({
        op: "relay",
        type: "VS_HELLO",
        payload: "ver=0.6.0;seat=1;arena=twin_bridges;rng=0xA1B2C3D4;board=0x0C8AB683DF211CC9;units=4",
        isBinary: false,
        fromSeat: 99,
        toSeat: 0,
      }),
    );
    const recvHello = await peerClient.inbox.next((f) => f.op === "relay" && f.type === "VS_HELLO");
    expect(recvHello).toMatchObject({
      op: "relay",
      type: "VS_HELLO",
      fromSeat: 1,
      toSeat: 0,
      isBinary: false,
    });

    // (b) VS_ACTION_MTMA (unicast toSeat: 1 from Seat 2)
    const mtmaHex = "4D544D410100030001000500040001000000536C61736889ABCDEF";
    peerClient.ws.send(
      JSON.stringify({
        op: "relay",
        type: "VS_ACTION_MTMA",
        payload: mtmaHex,
        isBinary: false,
        toSeat: 1,
      }),
    );
    const recvMtma = await hostClient.inbox.next((f) => f.op === "relay" && f.type === "VS_ACTION_MTMA");
    expect(recvMtma).toMatchObject({
      op: "relay",
      type: "VS_ACTION_MTMA",
      payload: mtmaHex,
      fromSeat: 2,
      toSeat: 1,
    });

    // (c) VS_SNAPSHOT (host-authoritative MTMB board snapshot)
    const snapshotHex = "4D544D4201000400" + "AA55".repeat(256);
    hostClient.ws.send(
      JSON.stringify({
        op: "relay",
        type: "VS_SNAPSHOT",
        payload: snapshotHex,
        isBinary: false,
        toSeat: 0,
      }),
    );
    const recvSnap = await peerClient.inbox.next((f) => f.op === "relay" && f.type === "VS_SNAPSHOT");
    expect(recvSnap.op === "relay" && recvSnap.payload).toBe(snapshotHex);

    // (d) 64 KB binary MTMC CatBlob (65,536 B LZ4 payload -> base64 binary relay frame!)
    const catBlobBytes = buildSyntheticMtmcCatBlob(65_536);
    const catBlobBase64 = Buffer.from(catBlobBytes).toString("base64");
    hostClient.ws.send(
      JSON.stringify({
        op: "relay",
        type: "MTM_CAT_BLOB",
        payload: catBlobBase64,
        isBinary: true,
        encoding: "base64",
        toSeat: 2,
      }),
    );
    const recvCatBlob = await peerClient.inbox.next((f) => f.op === "relay" && f.type === "MTM_CAT_BLOB");
    expect(recvCatBlob.op).toBe("relay");
    if (recvCatBlob.op !== "relay") throw new Error("Expected relay");
    expect(recvCatBlob.isBinary).toBe(true);
    expect(recvCatBlob.fromSeat).toBe(1);
    const roundTrippedBytes = new Uint8Array(Buffer.from(recvCatBlob.payload, "base64"));
    expect(roundTrippedBytes.byteLength).toBe(catBlobBytes.byteLength);
    expect(Buffer.compare(Buffer.from(roundTrippedBytes), Buffer.from(catBlobBytes))).toBe(0);

    // (e) Evict GameRoomDO from memory to prove WebSocket Hibernation state restoration + COOP_MOD_SYNC!
    const roomStub = env.GAME_ROOMS.get(env.GAME_ROOMS.idFromName(created.roomCode));
    await evictDurableObject(roomStub);

    const coopModSyncPayload = "MTMCOOP/1|COOP_MOD_SYNC|seq=7;mods=coop_campaign%400.1.0,hotseat_vs_rules%400.3.1;hash=0x9F2A11B0";
    peerClient.ws.send(
      JSON.stringify({
        op: "relay",
        type: "COOP_MOD_SYNC",
        payload: coopModSyncPayload,
        isBinary: false,
        toSeat: 0,
      }),
    );
    const recvCoop = await hostClient.inbox.next((f) => f.op === "relay" && f.type === "COOP_MOD_SYNC");
    expect(recvCoop).toMatchObject({
      op: "relay",
      type: "COOP_MOD_SYNC",
      payload: coopModSyncPayload,
      fromSeat: 2,
      toSeat: 0,
    });

    // Oversized payload (> 256 KB) is cleanly rejected with PAYLOAD_TOO_LARGE without crashing the room
    hostClient.ws.send(
      JSON.stringify({
        op: "relay",
        type: "MTM_OVERSIZED",
        payload: "X".repeat(MAX_WS_PAYLOAD_BYTES + 32),
        isBinary: false,
        toSeat: 0,
      }),
    );
    const errFrame = await hostClient.inbox.next((f) => f.op === "error");
    expect(errFrame.op === "error" && errFrame.code).toBe("PAYLOAD_TOO_LARGE");

    // Peer disconnects -> host receives peer_left -> host disconnects -> room cleans up completely!
    peerClient.ws.close(1000, "match_finished");
    const peerLeft = await hostClient.inbox.next((f) => f.op === "peer_left");
    expect(peerLeft.op === "peer_left" && peerLeft.seat).toBe(2);

    hostClient.ws.close(1000, "host_closing");
    // Allow close propagation inside workerd
    await new Promise((r) => setTimeout(r, 30));

    const afterCloseStatus = await exports.default.fetch(
      `https://matchmaker.example/api/rooms/${created.roomCode}`,
    );
    expect(afterCloseStatus.status).toBe(404);
  });

  it("4. cleans up stale queue tickets via Durable Object alarm and rejects ambiguous room codes (0/O/1/I)", async () => {
    // Ambiguous room codes (containing 0, O, 1, or I) must be rejected with 400 INVALID_ROOM_CODE
    for (const badCode of ["MEW0", "MEWO", "MEW1", "MEWI", "ABC", "ABCDE"]) {
      const res = await exports.default.fetch(`https://matchmaker.example/api/rooms/${badCode}`);
      expect(res.status).toBe(400);
    }

    // Queue a ticket, force its expiry into the past inside MatchmakerQueueDO SQLite, and run DO alarm
    const qRes = await exports.default.fetch("https://matchmaker.example/api/matchmake", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ playerName: "StalePlayer", mode: "coop_4p", gameVersion: "v1.2" }),
    });
    const ticket = (await qRes.json()) as Extract<MatchmakeResponse, { status: "queued" }>;
    expect(ticket.status).toBe("queued");

    const queueStub = env.MATCHMAKER_QUEUE.get(env.MATCHMAKER_QUEUE.idFromName("global"));
    await runInDurableObject(queueStub, (_instance, state) => {
      state.storage.sql.exec("UPDATE queue_tickets SET expires_at = 1 WHERE ticket_id = ?", ticket.ticketId);
    });

    const ran = await runDurableObjectAlarm(queueStub);
    expect(ran).toBe(true);

    const stats = await queueStub.getQueueStats();
    expect(stats.queuedTickets).toBe(0);

    const pollExpired = await exports.default.fetch(`https://matchmaker.example${ticket.pollPath}`);
    expect(pollExpired.status).toBe(404);
  });

  it("5. enforces seat-1 hostToken protection, 4-player unicast vs broadcast, raw VsTransport binary wire frames, host promotion, and rate limiting", async () => {
    const createRes = await exports.default.fetch("https://matchmaker.example/api/rooms", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({
        protocol: "modthemew",
        mode: "coop_4p",
        arena: "open_pit",
        hostName: "LeaderCat",
        maxPlayers: 4,
        isPublic: false,
        gameVersion: "v1.2",
      }),
    });
    expect(createRes.status).toBe(201);
    const created = (await createRes.json()) as CreateRoomResponse;

    // Unauthenticated client attempting to claim seat=1 is rejected with 403 HOST_TOKEN_REQUIRED
    const hijackRes = await exports.default.fetch(
      `https://matchmaker.example/ws/room/${created.roomCode}?player=Attacker&seat=1`,
      { headers: { Upgrade: "websocket" } },
    );
    expect(hijackRes.status).toBe(403);

    // Connect 3 peers (Seat 1 host, Seat 2, Seat 3)
    const p1 = await openWsClient(created.wsPath);
    const p2 = await openWsClient(`/ws/room/${created.roomCode}?player=CatTwo`);
    await p1.inbox.next((f) => f.op === "peer_joined" && f.seat === 2);
    const p3 = await openWsClient(`/ws/room/${created.roomCode}?player=CatThree`);
    await p1.inbox.next((f) => f.op === "peer_joined" && f.seat === 3);
    await p2.inbox.next((f) => f.op === "peer_joined" && f.seat === 3);

    expect(p1.welcome.seat).toBe(1);
    expect(p2.welcome.seat).toBe(2);
    expect(p3.welcome.seat).toBe(3);

    // Unicast from Seat 1 -> Seat 3 only (Seat 2 must NOT receive it)
    p1.ws.send(
      JSON.stringify({
        op: "relay",
        type: "COOP_SEAT",
        payload: "assigned=3",
        isBinary: false,
        toSeat: 3,
      }),
    );
    const unicastAtP3 = await p3.inbox.next((f) => f.op === "relay" && f.type === "COOP_SEAT");
    expect(unicastAtP3.op === "relay" && unicastAtP3.fromSeat).toBe(1);

    // Send raw VsTransport.BuildWireFrame binary ArrayBuffer from Seat 2:
    // [uint32LE totalLen][uint16LE typeLen][utf8 "MTM_ACTION"][4-byte payload]
    const msgTypeBytes = new TextEncoder().encode("MTM_ACTION");
    const rawPayload = new Uint8Array([0x4d, 0x54, 0x4d, 0x41, 0x01, 0x02]);
    const totalLen = 2 + msgTypeBytes.byteLength + rawPayload.byteLength;
    const wireFrame = new Uint8Array(4 + totalLen);
    const view = new DataView(wireFrame.buffer);
    view.setUint32(0, totalLen, true);
    view.setUint16(4, msgTypeBytes.byteLength, true);
    wireFrame.set(msgTypeBytes, 6);
    wireFrame.set(rawPayload, 6 + msgTypeBytes.byteLength);

    p2.ws.send(wireFrame.buffer);
    const binAtP1 = await p1.inbox.next((f) => f.op === "relay" && f.type === "MTM_ACTION");
    expect(binAtP1.op).toBe("relay");
    if (binAtP1.op === "relay") {
      expect(binAtP1.isBinary).toBe(true);
      expect(binAtP1.fromSeat).toBe(2);
      expect(Array.from(Buffer.from(binAtP1.payload, "base64"))).toEqual(Array.from(rawPayload));
    }
    // Also consume broadcast at P3
    await p3.inbox.next((f) => f.op === "relay" && f.type === "MTM_ACTION");

    // Host (Seat 1) leaves -> Seat 2 is promoted to hostSeat: 2
    p1.ws.close(1000, "host_left");
    const leftAtP2 = await p2.inbox.next((f) => f.op === "peer_left");
    expect(leftAtP2.op === "peer_left" && leftAtP2.hostSeat).toBe(2);

    // Flood > 120 frames in 1s from Seat 3 -> triggers RATE_LIMITED error frame
    for (let i = 0; i < 125; i++) {
      p3.ws.send(JSON.stringify({ op: "ping", ts: i }));
    }
    const rateLimited = await p3.inbox.next((f) => f.op === "error" && f.code === "RATE_LIMITED");
    expect(rateLimited.op).toBe("error");

    p2.ws.close(1000, "done");
    p3.ws.close(1000, "done");
  });

  it("6. requires valid hostToken on POST /api/rooms/:code/leave (401 missing, 403 invalid/non-host, 200 authorized body or Bearer)", async () => {
    // (a) Create a public room and connect Seat 1 + Seat 2
    const createRes = await exports.default.fetch("https://matchmaker.example/api/rooms", {
      method: "POST",
      headers: {
        "Content-Type": "application/json",
        "CF-Connecting-IP": "198.51.100.10",
      },
      body: JSON.stringify({
        protocol: "modthemew",
        mode: "vs_1v1",
        arena: "open_pit",
        hostName: "TokenHost",
        maxPlayers: 2,
        isPublic: true,
        gameVersion: "v1.1",
      }),
    });
    expect(createRes.status).toBe(201);
    const created = (await createRes.json()) as CreateRoomResponse;

    const hostClient = await openWsClient(created.wsPath);
    const peerClient = await openWsClient(`/ws/room/${created.roomCode}?player=GuestCat`);
    await hostClient.inbox.next((f) => f.op === "peer_joined");

    // Missing body -> 401 HOST_TOKEN_REQUIRED
    const leaveNoBody = await exports.default.fetch(
      `https://matchmaker.example/api/rooms/${created.roomCode}/leave`,
      { method: "POST", headers: { "CF-Connecting-IP": "198.51.100.11" } },
    );
    expect(leaveNoBody.status).toBe(401);
    expect((await leaveNoBody.json()) as { error: { code: string } }).toMatchObject({
      ok: false,
      error: { code: "HOST_TOKEN_REQUIRED" },
    });

    // Empty JSON object -> 401 HOST_TOKEN_REQUIRED
    const leaveEmptyObj = await exports.default.fetch(
      `https://matchmaker.example/api/rooms/${created.roomCode}/leave`,
      {
        method: "POST",
        headers: {
          "Content-Type": "application/json",
          "CF-Connecting-IP": "198.51.100.11",
        },
        body: "{}",
      },
    );
    expect(leaveEmptyObj.status).toBe(401);
    expect((await leaveEmptyObj.json()) as { error: { code: string } }).toMatchObject({
      ok: false,
      error: { code: "HOST_TOKEN_REQUIRED" },
    });

    // Blank string hostToken -> 401 HOST_TOKEN_REQUIRED
    const leaveBlank = await exports.default.fetch(
      `https://matchmaker.example/api/rooms/${created.roomCode}/leave`,
      {
        method: "POST",
        headers: {
          "Content-Type": "application/json",
          "CF-Connecting-IP": "198.51.100.11",
        },
        body: JSON.stringify({ hostToken: "   " }),
      },
    );
    expect(leaveBlank.status).toBe(401);

    // Non-string hostToken -> 400 INVALID_HOST_TOKEN
    const leaveBadType = await exports.default.fetch(
      `https://matchmaker.example/api/rooms/${created.roomCode}/leave`,
      {
        method: "POST",
        headers: {
          "Content-Type": "application/json",
          "CF-Connecting-IP": "198.51.100.11",
        },
        body: JSON.stringify({ hostToken: 12345 }),
      },
    );
    expect(leaveBadType.status).toBe(400);

    // Wrong hostToken in body -> 403 INVALID_HOST_TOKEN
    const leaveWrong = await exports.default.fetch(
      `https://matchmaker.example/api/rooms/${created.roomCode}/leave`,
      {
        method: "POST",
        headers: {
          "Content-Type": "application/json",
          "CF-Connecting-IP": "198.51.100.11",
        },
        body: JSON.stringify({ hostToken: "0".repeat(48) }),
      },
    );
    expect(leaveWrong.status).toBe(403);
    expect((await leaveWrong.json()) as { error: { code: string } }).toMatchObject({
      ok: false,
      error: { code: "INVALID_HOST_TOKEN" },
    });

    // Conflicting Authorization Bearer + body hostToken -> 403 INVALID_HOST_TOKEN
    const leaveConflict = await exports.default.fetch(
      `https://matchmaker.example/api/rooms/${created.roomCode}/leave`,
      {
        method: "POST",
        headers: {
          "Content-Type": "application/json",
          Authorization: `Bearer ${"a".repeat(48)}`,
          "CF-Connecting-IP": "198.51.100.11",
        },
        body: JSON.stringify({ hostToken: created.hostToken }),
      },
    );
    expect(leaveConflict.status).toBe(403);

    // Room MUST still be open and relaying after all unauthorized leave attempts!
    const stillOpen = await exports.default.fetch(
      `https://matchmaker.example/api/rooms/${created.roomCode}`,
    );
    expect(stillOpen.status).toBe(200);
    hostClient.ws.send(
      JSON.stringify({ op: "relay", type: "STILL_ALIVE", payload: "yes", isBinary: false, toSeat: 2 }),
    );
    const aliveMsg = await peerClient.inbox.next((f) => f.op === "relay" && f.type === "STILL_ALIVE");
    expect(aliveMsg.op === "relay" && aliveMsg.payload).toBe("yes");

    // Authorized leave with matching hostToken in JSON body -> 200 OK and destroys room
    const leaveOk = await exports.default.fetch(
      `https://matchmaker.example/api/rooms/${created.roomCode}/leave`,
      {
        method: "POST",
        headers: {
          "Content-Type": "application/json",
          "CF-Connecting-IP": "198.51.100.10",
        },
        body: JSON.stringify({ hostToken: created.hostToken }),
      },
    );
    expect(leaveOk.status).toBe(200);
    expect((await leaveOk.json()) as { ok: boolean; status: string }).toMatchObject({
      ok: true,
      roomCode: created.roomCode,
      status: "closed",
    });

    const afterLeave = await exports.default.fetch(
      `https://matchmaker.example/api/rooms/${created.roomCode}`,
    );
    expect(afterLeave.status).toBe(404);

    // Repeat authorized leave on already-closed room -> 404 ROOM_NOT_FOUND
    const leaveAgain = await exports.default.fetch(
      `https://matchmaker.example/api/rooms/${created.roomCode}/leave`,
      {
        method: "POST",
        headers: {
          "Content-Type": "application/json",
          "CF-Connecting-IP": "198.51.100.10",
        },
        body: JSON.stringify({ hostToken: created.hostToken }),
      },
    );
    expect(leaveAgain.status).toBe(404);

    // (b) QuickMatch room: Seat 2's seat token MUST be rejected (403), Seat 1's hostToken via Authorization Bearer MUST succeed (200)
    const mm1 = (await (
      await exports.default.fetch("https://matchmaker.example/api/matchmake", {
        method: "POST",
        headers: { "Content-Type": "application/json", "CF-Connecting-IP": "198.51.100.12" },
        body: JSON.stringify({ playerName: "Seat1Host", mode: "vs_1v1", gameVersion: "v1.1" }),
      })
    ).json()) as Extract<MatchmakeResponse, { status: "queued" }>;
    const mm2 = (await (
      await exports.default.fetch("https://matchmaker.example/api/matchmake", {
        method: "POST",
        headers: { "Content-Type": "application/json", "CF-Connecting-IP": "198.51.100.13" },
        body: JSON.stringify({ playerName: "Seat2Guest", mode: "vs_1v1", gameVersion: "v1.1" }),
      })
    ).json()) as Extract<MatchmakeResponse, { status: "matched" }>;
    const mm1Matched = (await (
      await exports.default.fetch(`https://matchmaker.example${mm1.pollPath}`)
    ).json()) as Extract<MatchmakeResponse, { status: "matched" }>;
    expect(mm1Matched.hostToken).toBeTruthy();

    // Seat 2 cannot close room using its own Seat 2 token
    const seat2Leave = await exports.default.fetch(
      `https://matchmaker.example/api/rooms/${mm2.roomCode}/leave`,
      {
        method: "POST",
        headers: {
          "Content-Type": "application/json",
          "CF-Connecting-IP": "198.51.100.13",
        },
        body: JSON.stringify({ hostToken: mm2.token }),
      },
    );
    expect(seat2Leave.status).toBe(403);

    // Seat 1 closes room using Authorization: Bearer <hostToken> with empty body
    const bearerLeave = await exports.default.fetch(
      `https://matchmaker.example/api/rooms/${mm1Matched.roomCode}/leave`,
      {
        method: "POST",
        headers: {
          Authorization: `Bearer ${mm1Matched.hostToken}`,
          "CF-Connecting-IP": "198.51.100.12",
        },
      },
    );
    expect(bearerLeave.status).toBe(200);
    expect(
      (await exports.default.fetch(`https://matchmaker.example/api/rooms/${mm1Matched.roomCode}`)).status,
    ).toBe(404);
  });

  it("7. enforces per-IP HTTP rate limiting (429 + Retry-After) on POST /api/rooms, POST /api/matchmake, and POST /api/rooms/:code/leave with DO alarm cleanup", async () => {
    const ipRooms = "203.0.113.10";
    const ipOther = "203.0.113.11";
    const ipMatchmake = "203.0.113.12";
    const ipLeave = "203.0.113.13";

    // (a) POST /api/rooms bucket: allow exactly HTTP_RATE_LIMITS.rooms_create.maxRequests, reject next with 429
    let lastRoom: CreateRoomResponse | null = null;
    for (let i = 0; i < HTTP_RATE_LIMITS.rooms_create.maxRequests; i++) {
      const res = await exports.default.fetch("https://matchmaker.example/api/rooms", {
        method: "POST",
        headers: { "Content-Type": "application/json", "CF-Connecting-IP": ipRooms },
        body: JSON.stringify({ hostName: `Spammer${i}`, mode: "vs_1v1", isPublic: false }),
      });
      expect(res.status).toBe(201);
      expect(res.headers.get("X-RateLimit-Limit")).toBe(String(HTTP_RATE_LIMITS.rooms_create.maxRequests));
      expect(res.headers.get("X-RateLimit-Remaining")).toBe(
        String(HTTP_RATE_LIMITS.rooms_create.maxRequests - 1 - i),
      );
      lastRoom = (await res.json()) as CreateRoomResponse;
    }

    const roomsLimited = await exports.default.fetch("https://matchmaker.example/api/rooms", {
      method: "POST",
      headers: { "Content-Type": "application/json", "CF-Connecting-IP": ipRooms },
      body: JSON.stringify({ hostName: "OverLimit", mode: "vs_1v1", isPublic: false }),
    });
    expect(roomsLimited.status).toBe(429);
    const roomsRetryAfter = Number(roomsLimited.headers.get("Retry-After"));
    expect(Number.isInteger(roomsRetryAfter) && roomsRetryAfter >= 1 && roomsRetryAfter <= 60).toBe(true);
    expect(roomsLimited.headers.get("X-RateLimit-Remaining")).toBe("0");
    expect(roomsLimited.headers.get("Set-Cookie")).toBeNull();
    expect(await roomsLimited.json()).toMatchObject({
      ok: false,
      error: { code: "RATE_LIMITED", retryAfter: roomsRetryAfter },
    });

    // Different IP is unaffected, and GET /api/health & GET /api/lobbies remain open for the limited IP
    const otherIpRes = await exports.default.fetch("https://matchmaker.example/api/rooms", {
      method: "POST",
      headers: { "Content-Type": "application/json", "CF-Connecting-IP": ipOther },
      body: JSON.stringify({ hostName: "OtherClient", mode: "vs_1v1", isPublic: false }),
    });
    expect(otherIpRes.status).toBe(201);
    expect(
      (await exports.default.fetch("https://matchmaker.example/api/health", {
        headers: { "CF-Connecting-IP": ipRooms },
      })).status,
    ).toBe(200);
    expect(
      (await exports.default.fetch("https://matchmaker.example/api/lobbies", {
        headers: { "CF-Connecting-IP": ipRooms },
      })).status,
    ).toBe(200);

    // (b) POST /api/matchmake bucket
    for (let i = 0; i < HTTP_RATE_LIMITS.matchmake.maxRequests; i++) {
      const res = await exports.default.fetch("https://matchmaker.example/api/matchmake", {
        method: "POST",
        headers: { "Content-Type": "application/json", "CF-Connecting-IP": ipMatchmake },
        body: JSON.stringify({ playerName: `Q${i}`, mode: "vs_1v1", gameVersion: "v1.1" }),
      });
      expect(res.status).toBe(200);
    }
    const mmLimited = await exports.default.fetch("https://matchmaker.example/api/matchmake", {
      method: "POST",
      headers: { "Content-Type": "application/json", "CF-Connecting-IP": ipMatchmake },
      body: JSON.stringify({ playerName: "QOver", mode: "vs_1v1", gameVersion: "v1.1" }),
    });
    expect(mmLimited.status).toBe(429);
    const mmRetry = Number(mmLimited.headers.get("Retry-After"));
    expect(Number.isInteger(mmRetry) && mmRetry >= 1 && mmRetry <= 60).toBe(true);
    expect(await mmLimited.json()).toMatchObject({
      ok: false,
      error: { code: "RATE_LIMITED", retryAfter: mmRetry },
    });

    // (c) POST /api/rooms/:code/leave bucket (protects against hostToken brute-force)
    expect(lastRoom).not.toBeNull();
    for (let i = 0; i < HTTP_RATE_LIMITS.rooms_leave.maxRequests; i++) {
      const res = await exports.default.fetch(
        `https://matchmaker.example/api/rooms/${lastRoom!.roomCode}/leave`,
        {
          method: "POST",
          headers: { "Content-Type": "application/json", "CF-Connecting-IP": ipLeave },
          body: JSON.stringify({ hostToken: `bad_${i}` }),
        },
      );
      expect(res.status).toBe(403);
    }
    const leaveLimited = await exports.default.fetch(
      `https://matchmaker.example/api/rooms/${lastRoom!.roomCode}/leave`,
      {
        method: "POST",
        headers: { "Content-Type": "application/json", "CF-Connecting-IP": ipLeave },
        body: JSON.stringify({ hostToken: lastRoom!.hostToken }),
      },
    );
    expect(leaveLimited.status).toBe(429);
    const leaveRetry = Number(leaveLimited.headers.get("Retry-After"));
    expect(Number.isInteger(leaveRetry) && leaveRetry >= 1 && leaveRetry <= 60).toBe(true);
    expect(await leaveLimited.json()).toMatchObject({
      ok: false,
      error: { code: "RATE_LIMITED", retryAfter: leaveRetry },
    });

    // (d) Expire http_rate_limits rows inside MatchmakerQueueDO SQLite and run DO alarm -> rows purged & IP unblocked
    const queueStub = env.MATCHMAKER_QUEUE.get(env.MATCHMAKER_QUEUE.idFromName("global"));
    await runInDurableObject(queueStub, (_instance, state) => {
      state.storage.sql.exec("UPDATE http_rate_limits SET expires_at = 1");
    });
    const alarmRan = await runDurableObjectAlarm(queueStub);
    expect(alarmRan).toBe(true);

    const remainingRows = await runInDurableObject(queueStub, (_instance, state) => {
      return state.storage.sql.exec<{ cnt: number }>("SELECT COUNT(*) AS cnt FROM http_rate_limits").one().cnt;
    });
    expect(remainingRows).toBe(0);

    // Previously rate-limited IP can now create a room again
    const unblockedRes = await exports.default.fetch("https://matchmaker.example/api/rooms", {
      method: "POST",
      headers: { "Content-Type": "application/json", "CF-Connecting-IP": ipRooms },
      body: JSON.stringify({ hostName: "RecoveredClient", mode: "vs_1v1", isPublic: false }),
    });
    expect(unblockedRes.status).toBe(201);
  });

  it("8. supports read-only spectators (POST /spectate, role=spectator WS, Hibernation, SPECTATOR_READ_ONLY guard, spectator_joined/left, and allowSpectators=false)", async () => {
    // (a) Room with allowSpectators=false rejects /spectate and WS spectator upgrade with 403
    const closedSpecRes = await exports.default.fetch("https://matchmaker.example/api/rooms", {
      method: "POST",
      headers: { "Content-Type": "application/json", "CF-Connecting-IP": "198.51.100.80" },
      body: JSON.stringify({
        hostName: "PrivateHost",
        mode: "vs_1v1",
        allowSpectators: false,
        isPublic: false,
      }),
    });
    expect(closedSpecRes.status).toBe(201);
    const closedSpec = (await closedSpecRes.json()) as CreateRoomResponse;
    expect(closedSpec.allowSpectators).toBe(false);

    const specBlocked = await exports.default.fetch(
      `https://matchmaker.example/api/rooms/${closedSpec.roomCode}/spectate`,
      { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify({ playerName: "Peeker" }) },
    );
    expect(specBlocked.status).toBe(403);
    const wsSpecBlocked = await exports.default.fetch(
      `https://matchmaker.example/ws/room/${closedSpec.roomCode}?player=Peeker&role=spectator`,
      { headers: { Upgrade: "websocket" } },
    );
    expect(wsSpecBlocked.status).toBe(403);

    // (b) Room with allowSpectators=true (default) lets casters watch a FULL 2/2 match read-only!
    const openRes = await exports.default.fetch("https://matchmaker.example/api/rooms", {
      method: "POST",
      headers: { "Content-Type": "application/json", "CF-Connecting-IP": "198.51.100.81" },
      body: JSON.stringify({
        hostName: "TourneyP1",
        mode: "vs_1v1",
        arena: "four_pillars",
        maxPlayers: 2,
        isPublic: true,
        gameVersion: "v1.1",
      }),
    });
    expect(openRes.status).toBe(201);
    const room = (await openRes.json()) as CreateRoomResponse;
    expect(room.allowSpectators).toBe(true);

    const p1 = await openWsClient(room.wsPath);
    const p2 = await openWsClient(`/ws/room/${room.roomCode}?player=TourneyP2`);
    await p1.inbox.next((f) => f.op === "peer_joined");

    // Pre-flight /spectate succeeds even though player seats are 2/2 full
    const specPreflight = await exports.default.fetch(
      `https://matchmaker.example/api/rooms/${room.roomCode}/spectate`,
      {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ playerName: "PurrgatoryCaster", protocol: "modthemew", gameVersion: "v1.1" }),
      },
    );
    expect(specPreflight.status).toBe(200);
    const specInfo = (await specPreflight.json()) as { seat: number; role: string; wsPath: string };
    expect(specInfo.seat).toBe(0);
    expect(specInfo.role).toBe("spectator");

    const caster = await openWsClient(specInfo.wsPath);
    expect(caster.welcome.seat).toBe(0);
    expect(caster.welcome.role).toBe("spectator");
    expect(caster.welcome.host).toBe(false);
    expect(caster.welcome.spectatorCount).toBe(1);
    expect(caster.welcome.peers).toHaveLength(2);

    const p1SawSpec = await p1.inbox.next((f) => f.op === "spectator_joined");
    expect(p1SawSpec.op === "spectator_joined" && p1SawSpec.spectatorCount).toBe(1);

    // Spectator CANNOT send relay frames -> rejected with SPECTATOR_READ_ONLY
    caster.ws.send(
      JSON.stringify({
        op: "relay",
        type: "VS_ACTION_MTMA",
        payload: "spoofed",
        isBinary: false,
        toSeat: 0,
      }),
    );
    const readOnlyErr = await caster.inbox.next((f) => f.op === "error");
    expect(readOnlyErr.op === "error" && readOnlyErr.code).toBe("SPECTATOR_READ_ONLY");

    // Spectator CAN ping -> receives pong
    caster.ws.send(JSON.stringify({ op: "ping", ts: 999 }));
    expect(await caster.inbox.next((f) => f.op === "pong")).toEqual({ op: "pong", ts: 999 });

    // Evict GameRoomDO to verify WebSocket Hibernation restores spectator role + tag!
    const roomStub = env.GAME_ROOMS.get(env.GAME_ROOMS.idFromName(room.roomCode));
    await evictDurableObject(roomStub);

    // Unicast player relay (Seat 1 -> Seat 2) is ALSO delivered to read-only spectator!
    p1.ws.send(
      JSON.stringify({
        op: "relay",
        type: "VS_ACTION_MTMA",
        payload: "turn1_slash",
        isBinary: false,
        toSeat: 2,
      }),
    );
    const atP2 = await p2.inbox.next((f) => f.op === "relay" && f.type === "VS_ACTION_MTMA");
    const atCaster = await caster.inbox.next((f) => f.op === "relay" && f.type === "VS_ACTION_MTMA");
    expect(atP2.op === "relay" && atP2.payload).toBe("turn1_slash");
    expect(atCaster.op === "relay" && atCaster.fromSeat === 1 && atCaster.payload).toBe("turn1_slash");

    // Spectator disconnect notifies players without ending room
    caster.ws.close(1000, "cast_over");
    const specLeft = await p1.inbox.next((f) => f.op === "spectator_left");
    expect(specLeft.op === "spectator_left" && specLeft.spectatorCount).toBe(0);

    p1.ws.close(1000, "done");
    p2.ws.close(1000, "done");
  });

  it("9. runs Slay-the-Spire-style Shared-HP Raid Events (create, join, multi-squad damage, phase shifts, squad buffs, boss defeat, hostToken close & rate limit)", async () => {
    const ipRaid = "203.0.113.90";
    const createRes = await exports.default.fetch("https://matchmaker.example/api/raids", {
      method: "POST",
      headers: { "Content-Type": "application/json", "CF-Connecting-IP": ipRaid },
      body: JSON.stringify({
        hostName: "Alice",
        bossPreset: "mega_behemoth",
        maxHp: 300,
        arena: "four_pillars",
        isPublic: true,
        gameVersion: "v1.1",
      }),
    });
    expect(createRes.status).toBe(201);
    const created = (await createRes.json()) as {
      raidCode: string;
      hostToken: string;
      raid: { currentHp: number; maxHp: number; phaseIndex: number; bossName: string };
    };
    expect(created.raidCode).toHaveLength(4);
    expect(created.raid.currentHp).toBe(300);
    expect(created.raid.phaseIndex).toBe(0);

    // Listed in public GET /api/raids
    const listRes = await exports.default.fetch("https://matchmaker.example/api/raids?protocol=modthemew&gameVersion=v1.1");
    expect(listRes.status).toBe(200);
    const listed = (await listRes.json()) as { raids: Array<{ raidCode: string }> };
    expect(listed.raids.some((r) => r.raidCode === created.raidCode)).toBe(true);

    // Squad 2 joins
    const joinRes = await exports.default.fetch(`https://matchmaker.example/api/raids/${created.raidCode}/join`, {
      method: "POST",
      headers: { "Content-Type": "application/json", "CF-Connecting-IP": "203.0.113.91" },
      body: JSON.stringify({ playerName: "Bob", squadName: "Iron Claws" }),
    });
    expect(joinRes.status).toBe(200);

    // Squad 1 deals 120 damage + sends cross-squad Rally Roar buff -> crosses 66% threshold (180/300 = 60%) -> Phase 2!
    const dmg1Res = await exports.default.fetch(`https://matchmaker.example/api/raids/${created.raidCode}/damage`, {
      method: "POST",
      headers: { "Content-Type": "application/json", "CF-Connecting-IP": ipRaid },
      body: JSON.stringify({
        playerName: "Alice",
        damage: 120,
        catName: "Maxwell",
        abilityName: "PowerPaw",
        buff: { type: "rally_roar", label: "Rally Roar (+4 HP)", value: 4 },
      }),
    });
    expect(dmg1Res.status).toBe(200);
    const dmg1 = (await dmg1Res.json()) as {
      appliedDamage: number;
      phaseChanged: boolean;
      newPhaseIndex: number;
      defeated: boolean;
      raid: { currentHp: number; squadBuffs: Array<{ type: string }> };
    };
    expect(dmg1.appliedDamage).toBe(120);
    expect(dmg1.phaseChanged).toBe(true);
    expect(dmg1.newPhaseIndex).toBe(1);
    expect(dmg1.defeated).toBe(false);
    expect(dmg1.raid.currentHp).toBe(180);
    expect(dmg1.raid.squadBuffs).toHaveLength(1);
    expect(dmg1.raid.squadBuffs[0]!.type).toBe("rally_roar");

    // Squad 2 deals finishing 200 damage (clamped to remaining 180) -> boss defeated!
    const dmg2Res = await exports.default.fetch(`https://matchmaker.example/api/raids/${created.raidCode}/damage`, {
      method: "POST",
      headers: { "Content-Type": "application/json", "CF-Connecting-IP": "203.0.113.91" },
      body: JSON.stringify({ playerName: "Bob", squadName: "Iron Claws", damage: 200 }),
    });
    expect(dmg2Res.status).toBe(200);
    const dmg2 = (await dmg2Res.json()) as {
      appliedDamage: number;
      defeated: boolean;
      raid: { status: string; currentHp: number; defeatedBy: string; participants: Array<{ playerName: string; damageDealt: number }> };
    };
    expect(dmg2.appliedDamage).toBe(180);
    expect(dmg2.defeated).toBe(true);
    expect(dmg2.raid.status).toBe("defeated");
    expect(dmg2.raid.defeatedBy).toBe("Bob");
    expect(dmg2.raid.participants[0]!.playerName).toBe("Bob");
    expect(dmg2.raid.participants[0]!.damageDealt).toBe(180);

    // Close requires hostToken (401 missing, 403 invalid, 200 valid)
    expect(
      (await exports.default.fetch(`https://matchmaker.example/api/raids/${created.raidCode}/close`, {
        method: "POST",
        headers: { "CF-Connecting-IP": "203.0.113.92" },
      })).status,
    ).toBe(401);
    expect(
      (await exports.default.fetch(`https://matchmaker.example/api/raids/${created.raidCode}/close`, {
        method: "POST",
        headers: { "Content-Type": "application/json", "CF-Connecting-IP": "203.0.113.92" },
        body: JSON.stringify({ hostToken: "wrong" }),
      })).status,
    ).toBe(403);
    expect(
      (await exports.default.fetch(`https://matchmaker.example/api/raids/${created.raidCode}/close`, {
        method: "POST",
        headers: { "Content-Type": "application/json", "CF-Connecting-IP": "203.0.113.92" },
        body: JSON.stringify({ hostToken: created.hostToken }),
      })).status,
    ).toBe(200);
  });

  it("10. runs Online Tournament Brackets (create, 4-entrant join, hostToken start, spectator-enabled match room, semifinal->final advancement & champion crown)", async () => {
    const ipOrg = "203.0.113.100";
    const createRes = await exports.default.fetch("https://matchmaker.example/api/tournaments", {
      method: "POST",
      headers: { "Content-Type": "application/json", "CF-Connecting-IP": ipOrg },
      body: JSON.stringify({
        name: "Purrgatory Open #1",
        format: "tournament_4v4",
        ruleset: "purrgatory_4v4",
        maxEntrants: 4,
        arenaPool: ["open_pit", "four_pillars"],
        hostName: "JayPeg",
        isPublic: true,
        gameVersion: "v1.1",
      }),
    });
    expect(createRes.status).toBe(201);
    const created = (await createRes.json()) as {
      tournamentCode: string;
      hostToken: string;
      tournament: { status: string; matches: Array<{ matchId: number; round: number }> };
    };
    const tCode = created.tournamentCode;
    expect(created.tournament.status).toBe("registration");
    expect(created.tournament.matches).toHaveLength(3); // 2 semifinals + 1 final

    // Register 4 teams
    for (const [idx, [pName, tName]] of [
      ["Alice", "Catnip Kings"],
      ["Bob", "Claw Crew"],
      ["Cara", "Zoomie Squad"],
      ["Dan", "Laser Chasers"],
    ].entries()) {
      const jRes = await exports.default.fetch(`https://matchmaker.example/api/tournaments/${tCode}/join`, {
        method: "POST",
        headers: { "Content-Type": "application/json", "CF-Connecting-IP": `203.0.113.${110 + idx}` },
        body: JSON.stringify({ playerName: pName, teamName: tName }),
      });
      expect(jRes.status).toBe(200);
    }

    // Start requires valid hostToken (401/403 rejected, 200 succeeds)
    expect(
      (await exports.default.fetch(`https://matchmaker.example/api/tournaments/${tCode}/start`, {
        method: "POST",
        headers: { "CF-Connecting-IP": "203.0.113.120" },
      })).status,
    ).toBe(401);
    expect(
      (await exports.default.fetch(`https://matchmaker.example/api/tournaments/${tCode}/start`, {
        method: "POST",
        headers: { "Content-Type": "application/json", "CF-Connecting-IP": "203.0.113.120" },
        body: JSON.stringify({ hostToken: "bad" }),
      })).status,
    ).toBe(403);

    const startRes = await exports.default.fetch(`https://matchmaker.example/api/tournaments/${tCode}/start`, {
      method: "POST",
      headers: { "Content-Type": "application/json", "CF-Connecting-IP": ipOrg },
      body: JSON.stringify({ hostToken: created.hostToken }),
    });
    expect(startRes.status).toBe(200);
    const started = (await startRes.json()) as {
      tournament: { status: string; matches: Array<{ matchId: number; round: number; seedA: number; seedB: number; status: string }> };
    };
    expect(started.tournament.status).toBe("in_progress");
    expect(started.tournament.matches[0]).toMatchObject({ matchId: 1, round: 1, seedA: 1, seedB: 4, status: "pending" });
    expect(started.tournament.matches[1]).toMatchObject({ matchId: 2, round: 1, seedA: 2, seedB: 3, status: "pending" });

    // Open a live spectator-enabled relay room for Semifinal #1!
    const roomRes = await exports.default.fetch(
      `https://matchmaker.example/api/tournaments/${tCode}/match/1/room`,
      {
        method: "POST",
        headers: { "Content-Type": "application/json", "CF-Connecting-IP": ipOrg },
        body: JSON.stringify({ hostToken: created.hostToken }),
      },
    );
    expect(roomRes.status).toBe(201);
    const opened = (await roomRes.json()) as { room: CreateRoomResponse };
    expect(opened.room.allowSpectators).toBe(true);
    expect(opened.room.roomCode).toHaveLength(4);

    // Report Semifinal #1 (Seed 1 wins), Semifinal #2 (Seed 3 wins), Final #3 (Seed 3 crowned Champion!)
    const r1 = await exports.default.fetch(
      `https://matchmaker.example/api/tournaments/${tCode}/match/1/result`,
      {
        method: "POST",
        headers: { "Content-Type": "application/json", "CF-Connecting-IP": ipOrg },
        body: JSON.stringify({ hostToken: created.hostToken, winnerSeed: 1, turns: 9, reason: "ko_elimination" }),
      },
    );
    expect(r1.status).toBe(200);

    const r2 = await exports.default.fetch(
      `https://matchmaker.example/api/tournaments/${tCode}/match/2/result`,
      {
        method: "POST",
        headers: { "Content-Type": "application/json", "CF-Connecting-IP": ipOrg },
        body: JSON.stringify({ hostToken: created.hostToken, winnerSeed: 3, turns: 11, reason: "ko_elimination" }),
      },
    );
    expect(r2.status).toBe(200);

    const rFinal = await exports.default.fetch(
      `https://matchmaker.example/api/tournaments/${tCode}/match/3/result`,
      {
        method: "POST",
        headers: { "Content-Type": "application/json", "CF-Connecting-IP": ipOrg },
        body: JSON.stringify({ hostToken: created.hostToken, winnerSeed: 3, turns: 14, reason: "ko_elimination" }),
      },
    );
    expect(rFinal.status).toBe(200);
    const finalBody = (await rFinal.json()) as {
      championCrowned: boolean;
      tournament: { status: string; championSeed: number; championTeam: string };
    };
    expect(finalBody.championCrowned).toBe(true);
    expect(finalBody.tournament.status).toBe("completed");
    expect(finalBody.tournament.championSeed).toBe(3);
    expect(finalBody.tournament.championTeam).toBe("Zoomie Squad");
  });

  it("11. runs Retired-Cat Prestige Gauntlet (upload autonomous defenders, tier bucketing, live defense attach, 5-stage Elite Four + Champion run, ELO/W-L updates & ownerToken remove)", async () => {
    const ipG = "203.0.113.110";
    // Health advertises gauntlet capability
    const health = (await (await exports.default.fetch("https://matchmaker.example/api/health")).json()) as {
      capabilities: string[];
    };
    expect(health.capabilities).toContain("gauntlet");

    // Upload 2 standard defenders + 1 prestige defender
    const up1 = await exports.default.fetch("https://matchmaker.example/api/gauntlet/defenders", {
      method: "POST",
      headers: { "Content-Type": "application/json", "CF-Connecting-IP": ipG },
      body: JSON.stringify({
        ownerName: "TrainerOne",
        squadName: "Alley Guard",
        gameVersion: "v1.1",
        cats: [
          { name: "Romulus", collar: "Fighter", level: 4, totalStats: 42, prestigeRank: 0, blobHex: "DEADBEEF0102" },
          { name: "Tui", collar: "Mage", level: 5, totalStats: 45, prestigeRank: 0, blobHex: "CAFEBABE0304" },
        ],
      }),
    });
    expect(up1.status).toBe(201);
    const d1 = (await up1.json()) as {
      defenderCode: string;
      ownerToken: string;
      tier: string;
      defender: { rating: number; cats: Array<{ blobHex?: string }> };
    };
    expect(d1.defenderCode).toHaveLength(4);
    expect(d1.tier).toBe("standard");
    expect(d1.defender.cats[0]!.blobHex).toBeUndefined(); // list/upload response omits heavy blobs

    const up2 = await exports.default.fetch("https://matchmaker.example/api/gauntlet/defenders", {
      method: "POST",
      headers: { "Content-Type": "application/json", "CF-Connecting-IP": ipG },
      body: JSON.stringify({
        ownerName: "TrainerTwo",
        squadName: "Purr Champions",
        gameVersion: "v1.1",
        cats: [
          { name: "Maxwell", collar: "Tank", level: 5, totalStats: 48, prestigeRank: 0, blobHex: "AABBCCDD" },
        ],
      }),
    });
    expect(up2.status).toBe(201);
    const d2 = (await up2.json()) as { defenderCode: string; ownerToken: string; tier: string };
    expect(d2.tier).toBe("standard");

    const upPrestige = await exports.default.fetch("https://matchmaker.example/api/gauntlet/defenders", {
      method: "POST",
      headers: { "Content-Type": "application/json", "CF-Connecting-IP": ipG },
      body: JSON.stringify({
        ownerName: "Grandmaster",
        squadName: "Hall of Fame",
        gameVersion: "v1.1",
        cats: [
          { name: "Sirius", collar: "Hunter", level: 14, totalStats: 92, prestigeRank: 2, blobHex: "01020304" },
        ],
      }),
    });
    expect(upPrestige.status).toBe(201);
    const dP = (await upPrestige.json()) as { defenderCode: string; ownerToken: string; tier: string };
    expect(dP.tier).toBe("prestige");

    // Live 1v1 defense room attach requires ownerToken (401/403/200)
    expect(
      (await exports.default.fetch(`https://matchmaker.example/api/gauntlet/defenders/${d1.defenderCode}/live`, {
        method: "POST",
        headers: { "Content-Type": "application/json", "CF-Connecting-IP": "203.0.113.111" },
        body: JSON.stringify({ roomCode: "MEW7" }),
      })).status,
    ).toBe(401);
    expect(
      (await exports.default.fetch(`https://matchmaker.example/api/gauntlet/defenders/${d1.defenderCode}/live`, {
        method: "POST",
        headers: { "Content-Type": "application/json", "CF-Connecting-IP": "203.0.113.111" },
        body: JSON.stringify({ ownerToken: "bad-token", roomCode: "MEW7" }),
      })).status,
    ).toBe(403);
    const liveOk = await exports.default.fetch(`https://matchmaker.example/api/gauntlet/defenders/${d1.defenderCode}/live`, {
      method: "POST",
      headers: { "Content-Type": "application/json", "CF-Connecting-IP": "203.0.113.111" },
      body: JSON.stringify({ ownerToken: d1.ownerToken, roomCode: "MEW7" }),
    });
    expect(liveOk.status).toBe(200);
    expect(((await liveOk.json()) as { defender: { liveDefenseRoom: string } }).defender.liveDefenseRoom).toBe("MEW7");

    // Start a 5-stage Elite Four + Champion run in standard tier (stages include blobHex!)
    const runRes = await exports.default.fetch("https://matchmaker.example/api/gauntlet/runs", {
      method: "POST",
      headers: { "Content-Type": "application/json", "CF-Connecting-IP": "203.0.113.112" },
      body: JSON.stringify({ challengerName: "Ash", tier: "standard", stageCount: 5, gameVersion: "v1.1" }),
    });
    expect(runRes.status).toBe(201);
    const started = (await runRes.json()) as {
      runId: string;
      run: {
        status: string;
        stages: Array<{ stage: number; role: string; defenderCode: string; cats: Array<{ blobHex?: string }> }>;
      };
    };
    expect(started.run.stages).toHaveLength(5);
    expect(started.run.stages[0]!.role).toBe("elite");
    expect(started.run.stages[4]!.role).toBe("champion");
    expect(started.run.stages[0]!.cats[0]!.blobHex).toBeTruthy();

    // Clear all 5 stages -> gauntletCleared=true & defenders gain recorded losses/rating drop
    let lastReport: { gauntletCleared: boolean; defenderLosses: number; defenderRating: number } | null = null;
    for (let s = 1; s <= 5; s++) {
      const repRes = await exports.default.fetch(
        `https://matchmaker.example/api/gauntlet/runs/${started.runId}/stage`,
        {
          method: "POST",
          headers: { "Content-Type": "application/json", "CF-Connecting-IP": "203.0.113.112" },
          body: JSON.stringify({ stage: s, won: true }),
        },
      );
      expect(repRes.status).toBe(200);
      lastReport = (await repRes.json()) as {
        gauntletCleared: boolean;
        defenderLosses: number;
        defenderRating: number;
      };
      expect(lastReport.gauntletCleared).toBe(s === 5);
    }
    expect(lastReport!.gauntletCleared).toBe(true);
    expect(lastReport!.defenderLosses).toBeGreaterThanOrEqual(1);
    expect(lastReport!.defenderRating).toBeLessThan(1000);

    // A second challenger loses Stage 1 -> defender earns autonomous win + rating boost!
    const run2 = (await (
      await exports.default.fetch("https://matchmaker.example/api/gauntlet/runs", {
        method: "POST",
        headers: { "Content-Type": "application/json", "CF-Connecting-IP": "203.0.113.113" },
        body: JSON.stringify({ challengerName: "Rival", tier: "prestige", stageCount: 1, gameVersion: "v1.1" }),
      })
    ).json()) as { runId: string };
    const lossRep = (await (
      await exports.default.fetch(`https://matchmaker.example/api/gauntlet/runs/${run2.runId}/stage`, {
        method: "POST",
        headers: { "Content-Type": "application/json", "CF-Connecting-IP": "203.0.113.113" },
        body: JSON.stringify({ stage: 1, won: false }),
      })
    ).json()) as { defenderWins: number; defenderRating: number; run: { status: string } };
    expect(lossRep.defenderWins).toBe(1);
    expect(lossRep.defenderRating).toBe(1016);
    expect(lossRep.run.status).toBe("failed");

    // Remove requires valid ownerToken (403 invalid -> 200 valid -> 404 gone)
    expect(
      (await exports.default.fetch(`https://matchmaker.example/api/gauntlet/defenders/${dP.defenderCode}/remove`, {
        method: "POST",
        headers: { "Content-Type": "application/json", "CF-Connecting-IP": "203.0.113.114" },
        body: JSON.stringify({ ownerToken: "nope" }),
      })).status,
    ).toBe(403);
    expect(
      (await exports.default.fetch(`https://matchmaker.example/api/gauntlet/defenders/${dP.defenderCode}/remove`, {
        method: "POST",
        headers: { "Content-Type": "application/json", "CF-Connecting-IP": "203.0.113.114" },
        body: JSON.stringify({ ownerToken: dP.ownerToken }),
      })).status,
    ).toBe(200);
    expect(
      (await exports.default.fetch(`https://matchmaker.example/api/gauntlet/defenders/${dP.defenderCode}`)).status,
    ).toBe(404);
  });

  it("12. isolates vanilla vs custom-class modded pools across Quick Match, Rooms (409 CONTENT_MISMATCH), Lobbies, and Prestige Gauntlet", async () => {
    // 1. Quick Match isolates vanilla vs modded:Chronomancer+Tactician, and pairs matching modded clients
    const qVanilla = (await (
      await exports.default.fetch("https://matchmaker.example/api/matchmake", {
        method: "POST",
        headers: { "Content-Type": "application/json", "CF-Connecting-IP": "203.0.113.120" },
        body: JSON.stringify({
          playerName: "VanillaAlice",
          mode: "vs_1v1",
          gameVersion: "v1.1",
          contentHash: "vanilla",
        }),
      })
    ).json()) as { status: string; ticketId: string; contentHash: string };
    expect(qVanilla.status).toBe("queued");
    expect(qVanilla.contentHash).toBe("vanilla");

    const qMod1 = (await (
      await exports.default.fetch("https://matchmaker.example/api/matchmake", {
        method: "POST",
        headers: { "Content-Type": "application/json", "CF-Connecting-IP": "203.0.113.121" },
        body: JSON.stringify({
          playerName: "ModdedBob",
          mode: "vs_1v1",
          gameVersion: "v1.1",
          customClasses: ["Tactician", "Chronomancer"],
        }),
      })
    ).json()) as { status: string; ticketId: string; contentHash: string; customClasses: string[] };
    expect(qMod1.status).toBe("queued");
    expect(qMod1.contentHash).toMatch(/^modded:[0-9a-f]{12}$/);
    expect(qMod1.customClasses).toEqual(["Chronomancer", "Tactician"]);

    const qMod2 = (await (
      await exports.default.fetch("https://matchmaker.example/api/matchmake", {
        method: "POST",
        headers: { "Content-Type": "application/json", "CF-Connecting-IP": "203.0.113.122" },
        body: JSON.stringify({
          playerName: "ModdedCara",
          mode: "vs_1v1",
          gameVersion: "v1.1",
          customClasses: ["chronomancer", "tactician"],
        }),
      })
    ).json()) as { status: string; roomCode: string; contentHash: string };
    expect(qMod2.status).toBe("matched");
    expect(qMod2.contentHash).toBe(qMod1.contentHash);

    // Cancel vanilla ticket cleanly
    await exports.default.fetch("https://matchmaker.example/api/queue/cancel", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ ticketId: qVanilla.ticketId }),
    });

    // 2. Modded Room rejects vanilla joiner with 409 CONTENT_MISMATCH, accepts matching contentHash, and filters in /api/lobbies
    const modRoom = (await (
      await exports.default.fetch("https://matchmaker.example/api/rooms", {
        method: "POST",
        headers: { "Content-Type": "application/json", "CF-Connecting-IP": "203.0.113.123" },
        body: JSON.stringify({
          hostName: "TacticianHost",
          mode: "vs_1v1",
          isPublic: true,
          gameVersion: "v1.1",
          customClasses: ["Tactician"],
        }),
      })
    ).json()) as { roomCode: string; hostToken: string; contentHash: string; customClasses: string[] };
    expect(modRoom.contentHash).toMatch(/^modded:[0-9a-f]{12}$/);
    expect(modRoom.customClasses).toEqual(["Tactician"]);

    // Vanilla lobby filter excludes modded room; modded filter finds it
    const vanLobbies = (await (
      await exports.default.fetch("https://matchmaker.example/api/lobbies?protocol=modthemew&contentHash=vanilla")
    ).json()) as { lobbies: Array<{ roomCode: string }> };
    expect(vanLobbies.lobbies.some((l) => l.roomCode === modRoom.roomCode)).toBe(false);

    const modLobbies = (await (
      await exports.default.fetch(
        `https://matchmaker.example/api/lobbies?protocol=modthemew&contentHash=${encodeURIComponent(modRoom.contentHash)}`,
      )
    ).json()) as { lobbies: Array<{ roomCode: string; customClasses: string[] }> };
    expect(modLobbies.lobbies.some((l) => l.roomCode === modRoom.roomCode && l.customClasses.includes("Tactician"))).toBe(true);

    // Vanilla join rejected with 409 CONTENT_MISMATCH
    const badJoin = await exports.default.fetch(`https://matchmaker.example/api/rooms/${modRoom.roomCode}/join`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ playerName: "VanillaGuest", gameVersion: "v1.1", contentHash: "vanilla" }),
    });
    expect(badJoin.status).toBe(409);
    const badJoinBody = (await badJoin.json()) as { error: { code: string; message: string } };
    expect(badJoinBody.error.code).toBe("CONTENT_MISMATCH");
    expect(badJoinBody.error.message).toContain("Tactician");

    // Matching modded join succeeds (200)
    const okJoin = await exports.default.fetch(`https://matchmaker.example/api/rooms/${modRoom.roomCode}/join`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ playerName: "TacticianGuest", gameVersion: "v1.1", contentHash: modRoom.contentHash }),
    });
    expect(okJoin.status).toBe(200);

    // Close modded room cleanly
    await exports.default.fetch(`https://matchmaker.example/api/rooms/${modRoom.roomCode}/leave`, {
      method: "POST",
      headers: { "Content-Type": "application/json", "CF-Connecting-IP": "203.0.113.123" },
      body: JSON.stringify({ hostToken: modRoom.hostToken }),
    });

    // 3. Prestige Gauntlet auto-tags custom-collar defenders & prevents vanilla challengers from pulling modded defenders
    const upModDef = (await (
      await exports.default.fetch("https://matchmaker.example/api/gauntlet/defenders", {
        method: "POST",
        headers: { "Content-Type": "application/json", "CF-Connecting-IP": "203.0.113.124" },
        body: JSON.stringify({
          ownerName: "ModOwner",
          squadName: "Tactician Guard",
          gameVersion: "v1.1",
          cats: [{ name: "General", collar: "Tactician", level: 7, totalStats: 64, prestigeRank: 0 }],
        }),
      })
    ).json()) as { defenderCode: string; ownerToken: string; contentHash: string; customClasses: string[] };
    expect(upModDef.contentHash).toMatch(/^modded:[0-9a-f]{12}$/);
    expect(upModDef.customClasses).toEqual(["Tactician"]);

    // Vanilla challenger NEVER pulls a modded defender (gets only vanilla defenders or 409 if none exist)
    const vanRunRes = await exports.default.fetch("https://matchmaker.example/api/gauntlet/runs", {
      method: "POST",
      headers: { "Content-Type": "application/json", "CF-Connecting-IP": "203.0.113.125" },
      body: JSON.stringify({
        challengerName: "PureVanilla",
        tier: "veteran",
        stageCount: 2,
        gameVersion: "v1.1",
        contentHash: "vanilla",
      }),
    });
    if (vanRunRes.status === 201) {
      const vanRun = (await vanRunRes.json()) as { run: { stages: Array<{ defenderCode: string }> } };
      for (const st of vanRun.run.stages) {
        expect(st.defenderCode).not.toBe(upModDef.defenderCode);
      }
    } else {
      expect(vanRunRes.status).toBe(409);
    }

    // Modded challenger with matching contentHash pulls the Tactician defender!
    const modRunRes = await exports.default.fetch("https://matchmaker.example/api/gauntlet/runs", {
      method: "POST",
      headers: { "Content-Type": "application/json", "CF-Connecting-IP": "203.0.113.126" },
      body: JSON.stringify({
        challengerName: "TacticianChallenger",
        tier: "veteran",
        stageCount: 1,
        gameVersion: "v1.1",
        contentHash: upModDef.contentHash,
        strictContentMatch: true,
      }),
    });
    expect(modRunRes.status).toBe(201);
    const modRun = (await modRunRes.json()) as { run: { stages: Array<{ defenderCode: string }> } };
    expect(modRun.run.stages[0]!.defenderCode).toBe(upModDef.defenderCode);

    // Clean up modded defender
    await exports.default.fetch(`https://matchmaker.example/api/gauntlet/defenders/${upModDef.defenderCode}/remove`, {
      method: "POST",
      headers: { "Content-Type": "application/json", "CF-Connecting-IP": "203.0.113.124" },
      body: JSON.stringify({ ownerToken: upModDef.ownerToken }),
    });
  });
});
