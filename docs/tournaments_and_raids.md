# ModTheMew Tournaments, Spectator Relay & Shared-HP Raid Events (v0.8.0)

Built directly on ModTheMew's open-source Lua/C-ABI framework and the live **`https://mp.mewvoice.com`** Cloudflare Workers + SQLite Durable Objects relay (zero port forwarding, zero closed DLLs, zero campaign `.sav` writes).

---

## 1. Read-Only Spectator Relay (`role=spectator`)

Any room created with `allowSpectators: true` (default) supports up to `16` (configurable up to `32`) **read-only spectators** without consuming player seats:

- **Pre-flight HTTP:** `POST /api/rooms/:code/spectate` -> returns `{ seat: 0, role: "spectator", wsPath: "/ws/room/:code?player=...&role=spectator" }`.
- **Live gameplay feed:** Spectators receive `welcome`, `peer_joined` / `peer_left`, and all broadcast & unicast player `relay` frames (`VS_HELLO`, `VS_ACTION_MTMA`, `VS_SNAPSHOT`, `MTM_CAT_BLOB`, `TOURNAMENT_*`).
- **Strict read-only enforcement:** Any outbound `relay` frame sent by a spectator is rejected immediately with `SPECTATOR_READ_ONLY` (both client-side in `MatchmakerClient` and server-side in `GameRoomDO` / `local_relay.mjs`), and `VsArena.LocalOwnedFaction = -1` locks local combat UI buttons.

```lua
local t = mew.api.get("tournament_arena")
t.spectateOnlineMatch("ABCD", "PurrgatoryCaster", "https://mp.mewvoice.com")
```

---

## 2. Online Tournaments & Seasonal Rulesets (`tournament_arena` v0.2.0)

Built-in seasonal rulesets (`t.listRulesets()`):
- `purrgatory_4v4` — 4v4 AI/Spectator bracket across `open_pit -> four_pillars -> twin_bridges`, overtime turn 24.
- `draft_duel_1v1` — 1v1 pick/ban retired-cat draft, unique collars, stat cap 140.
- `ironpaw_gauntlet` — 2v2 with 18 HP cap on `four_pillars` & `twin_bridges`.
- `chaos_blitz` — high-tempo 1v1/2v2 with overtime turn 12.

```lua
local t = mew.api.get("tournament_arena")
local ok, hosted = t.hostOnlineTournament({
    name = "Purrgatory Open #1",
    ruleset = "purrgatory_4v4",
    maxEntrants = 4,
    hostName = "Organizer",
    serverUrl = "https://mp.mewvoice.com",
})
-- Challengers join via t.joinOnlineTournament(hosted.tournamentCode, "Alice", "Catnip Kings")
t.startOnlineTournament()
local okRoom, opened = t.openOnlineMatchRoom(1) -- spins up spectator-enabled relay room!
-- Streamers spectate opened.room.roomCode; organizer reports winner via t.reportOnlineMatchResult(1, 1)
```

---

## 3. Slay-the-Spire-Style Shared-HP Raid Events (`raid_events` v0.1.0)

Inspired by *Slay the Spire 1* multiplayer raid bosses (*Spire with Friends*): multiple squads fight a shared-HP boss pool with automatic phase shifts, enrage turns, damage leaderboards, and cross-squad buffs (`rally_roar`, `shatter_armor`, `warding_bell`).

Built-in boss presets (`raid.listPresets()`):
- `mega_behemoth` — *The Mega Behemoth* (`600` shared HP, 3 phases: `100% Awakening`, `66% Armored Shell`, `33% Frenzied Enrage`).
- `void_matriarch` — *Void Matriarch* (`1200` shared HP, `twin_bridges`).
- `purrgatory_titan` — *Purrgatory Titan* (`2500` shared HP community world-boss, 4 phases).

```lua
local raid = mew.api.get("raid_events")

-- Online Shared-HP Raid on https://mp.mewvoice.com:
local ok, hosted = raid.hostOnlineRaid({
    bossPreset = "mega_behemoth",
    playerName = "Alice",
    serverUrl = "https://mp.mewvoice.com",
})
-- Other players join with raid.joinOnlineRaid(hosted.raidCode, "Bob", "Iron Claws", "https://mp.mewvoice.com")
-- Real combat damage against faction-2 raid boss auto-reports to the shared pool; trigger cross-squad buffs anytime:
raid.sendSquadBuff("rally_roar")
raid.pollOnlineRaid()
```

All personal raid completions and lifetime damage stats persist strictly in `mod_storage/raid_events.json` (never touching `.sav`).
