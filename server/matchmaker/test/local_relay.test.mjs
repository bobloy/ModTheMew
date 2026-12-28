import assert from "node:assert/strict";
import { spawn } from "node:child_process";
import path from "node:path";
import { after, before, describe, it } from "node:test";
import { fileURLToPath } from "node:url";
import { HTTP_RATE_LIMITS, startLocalMatchmakerServer } from "../local_relay.mjs";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const RELAY_CLI_PATH = path.resolve(__dirname, "..", "local_relay.mjs");

function connectRealWebSocket(url) {
  return new Promise((resolve, reject) => {
    const ws = new WebSocket(url);
    const queue = [];
    const waiters = [];

    ws.addEventListener("message", (ev) => {
      const frame = JSON.parse(typeof ev.data === "string" ? ev.data : Buffer.from(ev.data).toString("utf8"));
      for (let i = 0; i < waiters.length; i++) {
        if (waiters[i].pred(frame)) {
          const w = waiters.splice(i, 1)[0];
          w.resolve(frame);
          return;
        }
      }
      queue.push(frame);
    });

    const nextFrame = (pred = () => true, timeoutMs = 3_000) => {
      const idx = queue.findIndex(pred);
      if (idx >= 0) {
        return Promise.resolve(queue.splice(idx, 1)[0]);
      }
      return new Promise((res, rej) => {
        const timer = setTimeout(() => rej(new Error("WebSocket frame timeout")), timeoutMs);
        waiters.push({
          pred,
          resolve: (frame) => {
            clearTimeout(timer);
            res(frame);
          },
        });
      });
    };

    ws.addEventListener("open", async () => {
      try {
        const welcome = await nextFrame((f) => f.op === "welcome");
        resolve({ ws, welcome, nextFrame });
      } catch (err) {
        reject(err);
      }
    });
    ws.addEventListener("error", (err) => reject(err));
  });
}

describe("local_relay.mjs standalone zero-dependency TCP/WebSocket matchmaker", () => {
  let instance;

  before(async () => {
    const t0 = performance.now();
    instance = await startLocalMatchmakerServer({ host: "127.0.0.1", port: 0 });
    const elapsedMs = performance.now() - t0;
    assert.ok(elapsedMs < 1000, `Expected <1s startup, took ${elapsedMs}ms`);
  });

  after(async () => {
    if (instance) {
      await instance.close();
    }
  });

  it("boots in <1s, serves /api/health, isolates (protocol, mode, gameVersion), and relays 64 KB binary CatBlob + VS + Co-op frames over real TCP WebSockets", async () => {
    const healthRes = await fetch(`${instance.httpOrigin}/api/health`);
    assert.equal(healthRes.status, 200);
    const health = await healthRes.json();
    assert.equal(health.ok, true);
    assert.equal(health.defaultProtocol, "modthemew");

    // Quick Match isolation check (v1.1 vs v1.2)
    const q1 = await (
      await fetch(`${instance.httpOrigin}/api/matchmake`, {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ playerName: "P1", mode: "vs_1v1", gameVersion: "v1.1" }),
      })
    ).json();
    assert.equal(q1.status, "queued");

    const qMismatch = await (
      await fetch(`${instance.httpOrigin}/api/matchmake`, {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ playerName: "P_v12", mode: "vs_1v1", gameVersion: "v1.2" }),
      })
    ).json();
    assert.equal(qMismatch.status, "queued");

    const q2 = await (
      await fetch(`${instance.httpOrigin}/api/matchmake`, {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ playerName: "P2", mode: "vs_1v1", gameVersion: "v1.1" }),
      })
    ).json();
    assert.equal(q2.status, "matched");
    assert.equal(q2.seat, 2);

    // Public room -> lobby browser -> 2 real TCP WebSocket clients exchanging all frames including >65,535B (RFC 6455 64-bit length!) 64 KB CatBlob
    const created = await (
      await fetch(`${instance.httpOrigin}/api/rooms`, {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({
          protocol: "modthemew",
          mode: "coop_2p",
          arena: "four_pillars",
          hostName: "HostCat",
          maxPlayers: 2,
          isPublic: true,
          gameVersion: "v1.1",
        }),
      })
    ).json();
    assert.equal(created.roomCode.length, 4);

    const lobbies = await (
      await fetch(`${instance.httpOrigin}/api/lobbies?protocol=modthemew&mode=coop_2p&gameVersion=v1.1`)
    ).json();
    assert.equal(lobbies.lobbies.length, 1);
    assert.equal(lobbies.lobbies[0].roomCode, created.roomCode);

    const c1 = await connectRealWebSocket(`${instance.wsOrigin}${created.wsPath}`);
    const c2 = await connectRealWebSocket(`${instance.wsOrigin}/ws/room/${created.roomCode}?player=GuestCat`);
    assert.equal(c1.welcome.seat, 1);
    assert.equal(c2.welcome.seat, 2);
    await c1.nextFrame((f) => f.op === "peer_joined");

    const framesToVerify = [
      { type: "VS_HELLO", payload: "ver=0.6.0;seat=1;arena=four_pillars", isBinary: false },
      { type: "VS_ACTION_MTMA", payload: "4D544D410100030001000200", isBinary: false },
      { type: "VS_SNAPSHOT", payload: "4D544D420100" + "CC33".repeat(200), isBinary: false },
      {
        type: "MTM_CAT_BLOB",
        payload: Buffer.alloc(65_536, 0xa7).toString("base64"), // 87,384 chars -> exercises RFC 6455 64-bit length (127)!
        isBinary: true,
      },
      { type: "COOP_MOD_SYNC", payload: "MTMCOOP/1|COOP_MOD_SYNC|mods=coop_campaign%400.1.0", isBinary: false },
    ];

    for (const item of framesToVerify) {
      c1.ws.send(
        JSON.stringify({
          op: "relay",
          type: item.type,
          payload: item.payload,
          isBinary: item.isBinary,
          fromSeat: 99,
          toSeat: 0,
        }),
      );
      const got = await c2.nextFrame((f) => f.op === "relay" && f.type === item.type);
      assert.equal(got.fromSeat, 1);
      assert.equal(got.payload, item.payload);
      assert.equal(got.isBinary, item.isBinary);
    }

    const p1SawLeave = c1.nextFrame((f) => f.op === "peer_left");
    c2.ws.close(1000, "done");
    const left = await p1SawLeave;
    assert.equal(left.seat, 2);

    c1.ws.close(1000, "done");
    await new Promise((r) => setTimeout(r, 40));

    const goneRes = await fetch(`${instance.httpOrigin}/api/rooms/${created.roomCode}`);
    assert.equal(goneRes.status, 404);
  });

  it("spawns CLI server process on 127.0.0.1:19480 in <1 second and shuts down cleanly", async () => {
    const startMs = performance.now();
    const child = spawn(process.execPath, [RELAY_CLI_PATH, "--host", "127.0.0.1", "--port", "19480"], {
      stdio: ["ignore", "pipe", "pipe"],
    });

    try {
      const readyLine = await new Promise((resolve, reject) => {
        let buf = "";
        const timeout = setTimeout(() => reject(new Error("CLI startup timed out")), 2_000);
        child.stdout.on("data", (chunk) => {
          buf += chunk.toString("utf8");
          const nl = buf.indexOf("\n");
          if (nl >= 0) {
            clearTimeout(timeout);
            resolve(buf.slice(0, nl));
          }
        });
        child.once("error", (err) => {
          clearTimeout(timeout);
          reject(err);
        });
        child.once("exit", (code) => {
          clearTimeout(timeout);
          reject(new Error(`CLI exited prematurely with code ${code}: ${buf}`));
        });
      });

      const elapsedMs = performance.now() - startMs;
      assert.ok(elapsedMs < 1_000, `Expected CLI boot < 1000ms, got ${elapsedMs}ms`);
      const banner = JSON.parse(readyLine);
      assert.equal(banner.event, "local_relay_listening");
      assert.equal(banner.httpOrigin, "http://127.0.0.1:19480");

      const res = await fetch("http://127.0.0.1:19480/api/health");
      assert.equal(res.status, 200);
      const body = await res.json();
      assert.equal(body.ok, true);
    } finally {
      if (child.exitCode === null) {
        child.kill("SIGTERM");
        await new Promise((r) => child.once("exit", r));
      }
    }
  });

  it("requires valid hostToken on POST /api/rooms/:code/leave (401/403/200) and enforces HTTP rate limits (429 + Retry-After)", async () => {
    const isolated = await startLocalMatchmakerServer({
      host: "127.0.0.1",
      port: 0,
      trustProxyHeaders: true,
    });
    try {
      // 1. Create room and verify missing / wrong hostToken rejected while room stays open
      const createRes = await fetch(`${isolated.httpOrigin}/api/rooms`, {
        method: "POST",
        headers: { "Content-Type": "application/json", "CF-Connecting-IP": "198.51.100.50" },
        body: JSON.stringify({ hostName: "LocalHost", mode: "vs_1v1", isPublic: true }),
      });
      assert.equal(createRes.status, 201);
      const room = await createRes.json();

      const missingRes = await fetch(`${isolated.httpOrigin}/api/rooms/${room.roomCode}/leave`, {
        method: "POST",
        headers: { "CF-Connecting-IP": "198.51.100.51" },
      });
      assert.equal(missingRes.status, 401);
      assert.equal((await missingRes.json()).error.code, "HOST_TOKEN_REQUIRED");

      const emptyObjRes = await fetch(`${isolated.httpOrigin}/api/rooms/${room.roomCode}/leave`, {
        method: "POST",
        headers: { "Content-Type": "application/json", "CF-Connecting-IP": "198.51.100.51" },
        body: "{}",
      });
      assert.equal(emptyObjRes.status, 401);

      const wrongRes = await fetch(`${isolated.httpOrigin}/api/rooms/${room.roomCode}/leave`, {
        method: "POST",
        headers: { "Content-Type": "application/json", "CF-Connecting-IP": "198.51.100.51" },
        body: JSON.stringify({ hostToken: "wrong-token" }),
      });
      assert.equal(wrongRes.status, 403);
      assert.equal((await wrongRes.json()).error.code, "INVALID_HOST_TOKEN");

      // Room still exists
      assert.equal((await fetch(`${isolated.httpOrigin}/api/rooms/${room.roomCode}`)).status, 200);

      // Authorized leave via JSON body closes room
      const okRes = await fetch(`${isolated.httpOrigin}/api/rooms/${room.roomCode}/leave`, {
        method: "POST",
        headers: { "Content-Type": "application/json", "CF-Connecting-IP": "198.51.100.50" },
        body: JSON.stringify({ hostToken: room.hostToken }),
      });
      assert.equal(okRes.status, 200);
      assert.equal((await fetch(`${isolated.httpOrigin}/api/rooms/${room.roomCode}`)).status, 404);

      // Authorized leave via Authorization: Bearer header with empty body
      const room2 = await (
        await fetch(`${isolated.httpOrigin}/api/rooms`, {
          method: "POST",
          headers: { "Content-Type": "application/json", "CF-Connecting-IP": "198.51.100.50" },
          body: JSON.stringify({ hostName: "LocalHost2", mode: "vs_1v1", isPublic: false }),
        })
      ).json();
      const bearerRes = await fetch(`${isolated.httpOrigin}/api/rooms/${room2.roomCode}/leave`, {
        method: "POST",
        headers: {
          Authorization: `Bearer ${room2.hostToken}`,
          "CF-Connecting-IP": "198.51.100.50",
        },
      });
      assert.equal(bearerRes.status, 200);
      assert.equal((await fetch(`${isolated.httpOrigin}/api/rooms/${room2.roomCode}`)).status, 404);

      // 2. HTTP rate limiting on POST /api/rooms
      for (let i = 0; i < HTTP_RATE_LIMITS.rooms_create.maxRequests; i++) {
        const r = await fetch(`${isolated.httpOrigin}/api/rooms`, {
          method: "POST",
          headers: { "Content-Type": "application/json", "CF-Connecting-IP": "203.0.113.60" },
          body: JSON.stringify({ hostName: `R${i}`, mode: "vs_1v1" }),
        });
        assert.equal(r.status, 201);
      }
      const rooms429 = await fetch(`${isolated.httpOrigin}/api/rooms`, {
        method: "POST",
        headers: { "Content-Type": "application/json", "CF-Connecting-IP": "203.0.113.60" },
        body: JSON.stringify({ hostName: "Over", mode: "vs_1v1" }),
      });
      assert.equal(rooms429.status, 429);
      assert.ok(Number(rooms429.headers.get("retry-after")) >= 1);
      assert.equal((await rooms429.json()).error.code, "RATE_LIMITED");

      // Separate IP still allowed
      const otherIp = await fetch(`${isolated.httpOrigin}/api/rooms`, {
        method: "POST",
        headers: { "Content-Type": "application/json", "CF-Connecting-IP": "203.0.113.61" },
        body: JSON.stringify({ hostName: "Other", mode: "vs_1v1" }),
      });
      assert.equal(otherIp.status, 201);

      // 3. HTTP rate limiting on POST /api/matchmake
      for (let i = 0; i < HTTP_RATE_LIMITS.matchmake.maxRequests; i++) {
        const r = await fetch(`${isolated.httpOrigin}/api/matchmake`, {
          method: "POST",
          headers: { "Content-Type": "application/json", "CF-Connecting-IP": "203.0.113.62" },
          body: JSON.stringify({ playerName: `M${i}`, mode: "vs_1v1", gameVersion: "v1.1" }),
        });
        assert.equal(r.status, 200);
      }
      const mm429 = await fetch(`${isolated.httpOrigin}/api/matchmake`, {
        method: "POST",
        headers: { "Content-Type": "application/json", "CF-Connecting-IP": "203.0.113.62" },
        body: JSON.stringify({ playerName: "MOver", mode: "vs_1v1", gameVersion: "v1.1" }),
      });
      assert.equal(mm429.status, 429);
      assert.ok(Number(mm429.headers.get("retry-after")) >= 1);

      // 4. HTTP rate limiting on POST /api/rooms/:code/leave
      for (let i = 0; i < HTTP_RATE_LIMITS.rooms_leave.maxRequests; i++) {
        const r = await fetch(`${isolated.httpOrigin}/api/rooms/${room.roomCode}/leave`, {
          method: "POST",
          headers: { "Content-Type": "application/json", "CF-Connecting-IP": "203.0.113.63" },
          body: JSON.stringify({ hostToken: `bad_${i}` }),
        });
        assert.equal(r.status, 404);
      }
      const leave429 = await fetch(`${isolated.httpOrigin}/api/rooms/${room.roomCode}/leave`, {
        method: "POST",
        headers: { "Content-Type": "application/json", "CF-Connecting-IP": "203.0.113.63" },
        body: JSON.stringify({ hostToken: "bad_over" }),
      });
      assert.equal(leave429.status, 429);
      assert.ok(Number(leave429.headers.get("retry-after")) >= 1);
      assert.equal((await leave429.json()).error.code, "RATE_LIMITED");
    } finally {
      await isolated.close();
    }
  });

  it("supports read-only spectators, Shared-HP Raid Events, and Online Tournament Brackets over local_relay.mjs", async () => {
    const isolated = await startLocalMatchmakerServer({
      host: "127.0.0.1",
      port: 0,
      trustProxyHeaders: true,
    });
    try {
      // 1. Read-only spectator over real TCP WebSocket
      const room = await (
        await fetch(`${isolated.httpOrigin}/api/rooms`, {
          method: "POST",
          headers: { "Content-Type": "application/json", "CF-Connecting-IP": "198.51.100.70" },
          body: JSON.stringify({ hostName: "SpecHost", mode: "vs_1v1", maxPlayers: 2, allowSpectators: true }),
        })
      ).json();
      const p1 = await connectRealWebSocket(`${isolated.wsOrigin}${room.wsPath}`);
      const p2 = await connectRealWebSocket(`${isolated.wsOrigin}/ws/room/${room.roomCode}?player=SpecGuest`);
      await p1.nextFrame((f) => f.op === "peer_joined");

      const specPre = await (
        await fetch(`${isolated.httpOrigin}/api/rooms/${room.roomCode}/spectate`, {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({ playerName: "LocalCaster" }),
        })
      ).json();
      assert.equal(specPre.role, "spectator");

      const spec = await connectRealWebSocket(`${isolated.wsOrigin}${specPre.wsPath}`);
      assert.equal(spec.welcome.role, "spectator");
      assert.equal(spec.welcome.seat, 0);
      await p1.nextFrame((f) => f.op === "spectator_joined");

      // Spectator relay blocked
      spec.ws.send(JSON.stringify({ op: "relay", type: "CHEAT", payload: "x", isBinary: false, toSeat: 0 }));
      const err = await spec.nextFrame((f) => f.op === "error");
      assert.equal(err.code, "SPECTATOR_READ_ONLY");

      // Unicast from Seat 1 -> Seat 2 reaches both Seat 2 and Spectator
      p1.ws.send(JSON.stringify({ op: "relay", type: "VS_HELLO", payload: "caster_sees_this", isBinary: false, toSeat: 2 }));
      const atSpec = await spec.nextFrame((f) => f.op === "relay" && f.type === "VS_HELLO");
      assert.equal(atSpec.payload, "caster_sees_this");
      assert.equal(atSpec.fromSeat, 1);

      spec.ws.close(1000, "done");
      p1.ws.close(1000, "done");
      p2.ws.close(1000, "done");

      // 2. Shared-HP Raid Event lifecycle
      const raidCreate = await (
        await fetch(`${isolated.httpOrigin}/api/raids`, {
          method: "POST",
          headers: { "Content-Type": "application/json", "CF-Connecting-IP": "198.51.100.71" },
          body: JSON.stringify({ hostName: "RaidLead", bossPreset: "mega_behemoth", maxHp: 200 }),
        })
      ).json();
      assert.equal(raidCreate.raid.currentHp, 200);

      const raidDmg = await (
        await fetch(`${isolated.httpOrigin}/api/raids/${raidCreate.raidCode}/damage`, {
          method: "POST",
          headers: { "Content-Type": "application/json", "CF-Connecting-IP": "198.51.100.72" },
          body: JSON.stringify({
            playerName: "Raider2",
            damage: 200,
            buff: { type: "rally_roar", label: "Rally Roar", value: 4 },
          }),
        })
      ).json();
      assert.equal(raidDmg.defeated, true);
      assert.equal(raidDmg.raid.status, "defeated");
      assert.equal(raidDmg.raid.squadBuffs.length, 1);

      // 3. Online Tournament bracket lifecycle
      const tCreate = await (
        await fetch(`${isolated.httpOrigin}/api/tournaments`, {
          method: "POST",
          headers: { "Content-Type": "application/json", "CF-Connecting-IP": "198.51.100.73" },
          body: JSON.stringify({ name: "Local Cup", maxEntrants: 2, hostName: "Org" }),
        })
      ).json();
      await fetch(`${isolated.httpOrigin}/api/tournaments/${tCreate.tournamentCode}/join`, {
        method: "POST",
        headers: { "Content-Type": "application/json", "CF-Connecting-IP": "198.51.100.74" },
        body: JSON.stringify({ playerName: "A", teamName: "Alpha" }),
      });
      await fetch(`${isolated.httpOrigin}/api/tournaments/${tCreate.tournamentCode}/join`, {
        method: "POST",
        headers: { "Content-Type": "application/json", "CF-Connecting-IP": "198.51.100.75" },
        body: JSON.stringify({ playerName: "B", teamName: "Beta" }),
      });
      const tStart = await fetch(`${isolated.httpOrigin}/api/tournaments/${tCreate.tournamentCode}/start`, {
        method: "POST",
        headers: { "Content-Type": "application/json", "CF-Connecting-IP": "198.51.100.73" },
        body: JSON.stringify({ hostToken: tCreate.hostToken }),
      });
      assert.equal(tStart.status, 200);

      const tRoom = await fetch(`${isolated.httpOrigin}/api/tournaments/${tCreate.tournamentCode}/match/1/room`, {
        method: "POST",
        headers: { "Content-Type": "application/json", "CF-Connecting-IP": "198.51.100.73" },
        body: JSON.stringify({ hostToken: tCreate.hostToken }),
      });
      assert.equal(tRoom.status, 201);

      const tWin = await (
        await fetch(`${isolated.httpOrigin}/api/tournaments/${tCreate.tournamentCode}/match/1/result`, {
          method: "POST",
          headers: { "Content-Type": "application/json", "CF-Connecting-IP": "198.51.100.73" },
          body: JSON.stringify({ hostToken: tCreate.hostToken, winnerSeed: 2, turns: 7 }),
        })
      ).json();
      assert.equal(tWin.championCrowned, true);
      assert.equal(tWin.tournament.championTeam, "Beta");

      // 4. Retired-Cat Prestige Gauntlet lifecycle over local_relay.mjs
      const gUp = await (
        await fetch(`${isolated.httpOrigin}/api/gauntlet/defenders`, {
          method: "POST",
          headers: { "Content-Type": "application/json", "CF-Connecting-IP": "198.51.100.76" },
          body: JSON.stringify({
            ownerName: "LocalVet",
            squadName: "House Guard",
            cats: [{ name: "Romulus", collar: "Fighter", level: 5, totalStats: 44, prestigeRank: 0, blobHex: "DEADBEEF" }],
          }),
        })
      ).json();
      assert.equal(gUp.ok, true);
      assert.equal(gUp.tier, "standard");

      const gRun = await (
        await fetch(`${isolated.httpOrigin}/api/gauntlet/runs`, {
          method: "POST",
          headers: { "Content-Type": "application/json", "CF-Connecting-IP": "198.51.100.77" },
          body: JSON.stringify({ challengerName: "LocalChallenger", tier: "standard", stageCount: 2 }),
        })
      ).json();
      assert.equal(gRun.ok, true);
      assert.equal(gRun.run.stages.length, 2);
      assert.equal(gRun.run.stages[1].role, "champion");
      assert.equal(gRun.run.stages[0].cats[0].blobHex, "DEADBEEF");

      const gS1 = await (
        await fetch(`${isolated.httpOrigin}/api/gauntlet/runs/${gRun.runId}/stage`, {
          method: "POST",
          headers: { "Content-Type": "application/json", "CF-Connecting-IP": "198.51.100.77" },
          body: JSON.stringify({ stage: 1, won: true }),
        })
      ).json();
      assert.equal(gS1.gauntletCleared, false);

      const gS2 = await (
        await fetch(`${isolated.httpOrigin}/api/gauntlet/runs/${gRun.runId}/stage`, {
          method: "POST",
          headers: { "Content-Type": "application/json", "CF-Connecting-IP": "198.51.100.77" },
          body: JSON.stringify({ stage: 2, won: true }),
        })
      ).json();
      assert.equal(gS2.gauntletCleared, true);

      const gBadRem = await fetch(`${isolated.httpOrigin}/api/gauntlet/defenders/${gUp.defenderCode}/remove`, {
        method: "POST",
        headers: { "Content-Type": "application/json", "CF-Connecting-IP": "198.51.100.76" },
        body: JSON.stringify({ ownerToken: "wrong" }),
      });
      assert.equal(gBadRem.status, 403);

      const gRem = await fetch(`${isolated.httpOrigin}/api/gauntlet/defenders/${gUp.defenderCode}/remove`, {
        method: "POST",
        headers: { "Content-Type": "application/json", "CF-Connecting-IP": "198.51.100.76" },
        body: JSON.stringify({ ownerToken: gUp.ownerToken }),
      });
      assert.equal(gRem.status, 200);

      // 5. Vanilla vs Custom-Class modded pool isolation over local_relay.mjs
      const modRoom = await (
        await fetch(`${isolated.httpOrigin}/api/rooms`, {
          method: "POST",
          headers: { "Content-Type": "application/json", "CF-Connecting-IP": "198.51.100.78" },
          body: JSON.stringify({
            hostName: "ChronoHost",
            mode: "vs_1v1",
            isPublic: true,
            gameVersion: "v1.1",
            customClasses: ["Chronomancer"],
          }),
        })
      ).json();
      assert.match(modRoom.contentHash, /^modded:[0-9a-f]{12}$/);
      assert.deepEqual(modRoom.customClasses, ["Chronomancer"]);

      const mismatchJoin = await fetch(`${isolated.httpOrigin}/api/rooms/${modRoom.roomCode}/join`, {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ playerName: "VanillaGuest", gameVersion: "v1.1", contentHash: "vanilla" }),
      });
      assert.equal(mismatchJoin.status, 409);
      const mismatchErr = await mismatchJoin.json();
      assert.equal(mismatchErr.error.code, "CONTENT_MISMATCH");

      const okModJoin = await fetch(`${isolated.httpOrigin}/api/rooms/${modRoom.roomCode}/join`, {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ playerName: "ChronoGuest", gameVersion: "v1.1", contentHash: modRoom.contentHash }),
      });
      assert.equal(okModJoin.status, 200);

      const modDef = await (
        await fetch(`${isolated.httpOrigin}/api/gauntlet/defenders`, {
          method: "POST",
          headers: { "Content-Type": "application/json", "CF-Connecting-IP": "198.51.100.79" },
          body: JSON.stringify({
            ownerName: "ChronoVet",
            squadName: "Time Guard",
            cats: [{ name: "Tick", collar: "Chronomancer", level: 6, totalStats: 52, prestigeRank: 0 }],
          }),
        })
      ).json();
      assert.equal(modDef.contentHash, modRoom.contentHash);
      const vanRunBlocked = await fetch(`${isolated.httpOrigin}/api/gauntlet/runs`, {
        method: "POST",
        headers: { "Content-Type": "application/json", "CF-Connecting-IP": "198.51.100.80" },
        body: JSON.stringify({ challengerName: "Vanilla", tier: "standard", stageCount: 1, contentHash: "vanilla" }),
      });
      assert.equal(vanRunBlocked.status, 409);

      const modRunOk = await fetch(`${isolated.httpOrigin}/api/gauntlet/runs`, {
        method: "POST",
        headers: { "Content-Type": "application/json", "CF-Connecting-IP": "198.51.100.81" },
        body: JSON.stringify({
          challengerName: "Modded",
          tier: "standard",
          stageCount: 1,
          contentHash: modDef.contentHash,
          strictContentMatch: true,
        }),
      });
      assert.equal(modRunOk.status, 201);
    } finally {
      await isolated.close();
    }
  });
});
