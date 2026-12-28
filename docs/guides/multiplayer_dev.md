# Multiplayer, Raids, Tournaments & Gauntlet

ModTheMew handles low-level networking, cat transfer, and combat synchronization so every multiplayer mode can be built and customized directly in Lua.

## 1. Bundled Lua Multiplayer Modes

Every multiplayer experience ships as an independent Lua package under `<Mewgenics>\lua_mods\` so players can enable only the modes they want:

| Lua Package | Shared API (`mew.api.get`) | Role | API Reference |
|---|---|---|---|
| [`prestige_gauntlet`](https://github.com/bobloy/ModTheMew/tree/main/mod/lua_mods/prestige_gauntlet) | `prestige_gauntlet` | 5-stage retired-cat ladder, online defenders, and capped House stat upgrades | [Multiplayer API](../api/multiplayer.md) |
| [`hotseat_vs_rules`](https://github.com/bobloy/ModTheMew/tree/main/mod/lua_mods/hotseat_vs_rules) | `hotseat_vs` | Symmetric `.lvl` arena VS with Human P1/P2 and action sync | [Combat & VS API](../api/combat.md) |
| [`tournament_arena`](https://github.com/bobloy/ModTheMew/tree/main/mod/lua_mods/tournament_arena) | `tournament_arena` | 4v4 AI brackets, online brackets, seasonal rulesets, and spectator casting | [Multiplayer API](../api/multiplayer.md) |
| [`raid_events`](https://github.com/bobloy/ModTheMew/tree/main/mod/lua_mods/raid_events) | `raid_events` | Multi-squad Shared-HP Raid Bosses with phase shifts and squad buffs | [Multiplayer API](../api/multiplayer.md) |
| [`coop_campaign`](https://github.com/bobloy/ModTheMew/tree/main/mod/lua_mods/coop_campaign) | `coop_campaign` | 2-4 player Shared/Separate-House Co-op Campaign with `coop.registerModSync` | [Multiplayer API](../api/multiplayer.md) |
| [`vs_roster_api`](https://github.com/bobloy/ModTheMew/tree/main/mod/lua_mods/vs_roster_api) | `vs_roster` | Retired-cat eligibility checks, squad inspection, and pick/ban draft | [Mod Lifecycle & Storage](../modding_api.md) |

### Highlights Across Modes

- **Prestige Gauntlet (`prestige_gauntlet`):** Enter directly from the House via **`GAUNTLET / MP`**, upload retired squads as async defenders, challenge 5-stage ladders in Manual, Autoplay, or Live 1v1 mode, and claim capped Prestige stat upgrades (read-only `storage_only` by default, or opt-in auto-backed-up `house_live_save` mode).
- **Online Tournaments & Shared-HP Raids (`tournament_arena`, `raid_events`):** Host online brackets with read-only spectator rooms (`role=spectator`, `SPECTATOR_READ_ONLY` enforced server- and client-side), or team up across squads against shared-HP Raid Boss presets (`mega_behemoth`, `void_matriarch`, `purrgatory_titan`) with cross-squad buffs (`rally_roar`, `shatter_armor`, `warding_bell`).
- **Open Co-op Campaign (`coop_campaign`):** Supports both **Shared-House** (all players pilot cats from the host's house) and **Separate-House** (each player brings cats from their own local save as session clones, reconciling XP and loot into `mod_storage/coop_campaign.json` without modifying `.sav` files), with 2-4 player map route voting and host tiebreak.

## 2. Transports & the Live Relay (`https://mp.mewvoice.com`)

ModTheMew supports three transports out of the box:

1. **WebSocket Matchmaker & Relay (`mew.net.matchmaker`):** Connects over outbound HTTPS/WSS (`443`) with no port forwarding and no IP exposure. The default live server is **`https://mp.mewvoice.com`**.
2. **Steam P2P (`mew.net.p2p`):** Dynamic `steam_api64.dll` lobby and packet bridge (`MTM-S-<SteamID64Hex>` invite codes) with automatic TCP fallback when Steam is offline.
3. **Direct Framed TCP (`mew.net`):** Direct LAN or localhost sockets (default port `19460` for Co-op). When a WebSocket relay room is active, `mew.net.send` routes transparently over the relay.

### Hosting, Joining, and Spectating a Relay Room

```lua
-- Default production server is https://mp.mewvoice.com; override only for local testing:
-- mew.net.matchmaker.setServer("http://127.0.0.1:19480")

-- Host creates a 4-character room code (Seat 1) with read-only spectators enabled
local code = mew.net.matchmaker.createRoom("vs_1v1", "four_pillars", "Alice", 2, true, nil, "modthemew", true)

-- Opponent joins as Seat 2
-- mew.net.matchmaker.joinRoom(code, "Bob")

-- Streamer or caster connects as a read-only spectator (Seat 0)
-- mew.net.matchmaker.spectateRoom(code, "Caster")

-- Send a JSON frame (toSeat = 0 broadcasts, 1..4 unicasts, up to 256 KB)
mew.net.matchmaker.sendJson("MY_SYNC", mew.json.encode({ phase = 2, hazard = "rain" }), 0)
```

### Online Raids, Tournaments, and Prestige Gauntlet APIs

Dedicated sub-namespaces wrap the matchmaker's structured HTTP endpoints and return `(parsedLuaTableOrNil, rawJson)`:

- **`mew.net.raids`**: `create`, `list`, `get`, `join`, `reportDamage`, `close`
- **`mew.net.tournaments`**: `create`, `list`, `get`, `join`, `start`, `openMatchRoom`, `reportResult`
- **`mew.net.gauntlet`**: `uploadDefender`, `listDefenders`, `getDefender`, `removeDefender`, `setLiveDefense`, `startRun`, `getRun`, `reportStage`

### Local Development Relay & Self-Hosting

Test multiplayer flows offline on a single machine using the bundled Node.js relay in [`server/matchmaker/`](https://github.com/bobloy/ModTheMew/tree/main/server/matchmaker):

```bash
node server/matchmaker/local_relay.mjs --host 127.0.0.1 --port 19480
```

To deploy your own Cloudflare Workers relay (source in [`server/matchmaker/`](https://github.com/bobloy/ModTheMew/tree/main/server/matchmaker)), run `cd server/matchmaker && cf build && cf deploy`. External raw-TCP multiplayer mods (such as `mgmp` and `CoMeow`) can also tunnel over WebSocket room codes using [`tools/mp_bridge.py`](https://github.com/bobloy/ModTheMew/blob/main/tools/mp_bridge.py):

```bash
python tools/mp_bridge.py host --server wss://mp.mewvoice.com --protocol mgmp --target 127.0.0.1:27600
python tools/mp_bridge.py join <CODE> --server wss://mp.mewvoice.com --protocol mgmp --listen 127.0.0.1:27600
```

## 3. Determinism, Action Sync & BoardSync Recovery

Keeping tactical combat synchronized across machines relies on three primitives in `mew.rng` and `mew.sync`:

1. **RNG & Aim-Preview Isolation:** Hovering abilities and computing dynamic tooltips can advance the game's combat random number generator if left unguarded. Enable isolation during multiplayer matches:

    ```lua
    mew.rng.setIsolation(true)
    mew.sync.setAimIsolation(true)
    ```

2. **Portable Action Sync:** Never transmit raw memory pointers across the network. Encode player decisions with `mew.sync.encodeAction` and replay them on peers with `mew.sync.injectPortableAction`:

    ```lua
    local packetHex = mew.sync.encodeAction({
        actionKind = 2,
        slotKind = 2,
        slotIndex = 0,
        abilityGonName = "BasicMelee",
        actorIndex = 0,
        actorSaveId = "14",
        tileX = 5,
        tileY = 4,
        facingX = 1,
        facingY = 0,
    })

    -- On the remote peer:
    local ok, detail = mew.sync.injectPortableAction(packetHex)
    ```

3. **Checksum Verification & Host-Authoritative `BoardSync`:** On every `combat.nextTurn`, compare `ctx.boardHash` and `ctx.rngHash` between host and peers. If any drift occurs, send a host snapshot and heal peers on the main thread:

    ```lua
    -- Host captures and encodes authoritative board and combat RNG state
    local snapHex = mew.sync.encodeSnapshot(ctx.turnIndex)

    -- Peer compares and applies correction if drifted
    local diff = mew.sync.diffSnapshot(snapHex)
    if diff and not diff.inSync then
        local result = mew.sync.applyHostSnapshot(snapHex)
        mod.log("BoardSync converged=" .. tostring(result.converged) .. " units=" .. tostring(result.unitsCorrected))
    end
    ```

!!! note "Save-isolated session clones"
    Remote cats transferred with `mew.net.sendCatBlob` and spawned via `mew.vs.spawnFromBlob` are session-only clones that never modify local `.sav` files.

## 4. Synchronizing Third-Party Mods in Co-op (`coop.registerModSync`)

Any third-party ModTheMew gameplay mod (custom weather, relics, shrines, or difficulty modifiers) can stay synchronized across all 2-4 Co-op players without opening its own sockets.

### Step 1: Soft-order after `coop_campaign` in `mod.json`

Use `loadAfter` (not `dependencies`) so your mod still works in single-player if `coop_campaign` is disabled:

```json
{
  "id": "acid_weather",
  "title": "Acid Weather",
  "version": "0.1.0",
  "author": "YourName",
  "description": "Applies synced weather hazards in single-player and Co-op.",
  "entry": "init.lua",
  "dependencies": [],
  "loadAfter": ["coop_campaign"],
  "enabled": true
}
```

### Step 2: Register a Fault-Isolated Channel and Broadcast Changes

```lua
local coop = mew.api.get("coop_campaign")
local weather = { kind = "clear", turnsLeft = 0 }

if coop then
    -- Receive handler runs inside pcall + re-entrancy guard
    coop.registerModSync(mod.id, function(payload, meta)
        if type(payload) ~= "table" then return end
        weather.kind = payload.kind or "clear"
        weather.turnsLeft = payload.turnsLeft or 0
        mod.log(string.format("Synced weather '%s' (%d turns) from P%d (seq #%d)",
            weather.kind, weather.turnsLeft, meta.senderSeat, meta.seq))
    end)
end

-- Host rolls weather changes and broadcasts deterministically to peers
mod.postfix("combat.nextTurn", function(ctx)
    local isCoopHost = coop and coop.status().active and coop.status().role == "host"
    local isSolo = not (coop and coop.status().active)

    if (isSolo or isCoopHost) and ctx.turnIndex % 5 == 0 then
        weather.kind = "acid_rain"
        weather.turnsLeft = 3
        if isCoopHost then
            coop.broadcastModSync(mod.id, weather, "weather_shift")
        end
    end
end)
```

`coop.broadcastModSync` deterministically serializes `nil`, booleans, numbers, strings, and nested Lua tables up to depth 6 across TCP, Steam P2P, or WebSocket relay. Incoming mod-sync packets also emit the `coop_campaign.modSync` EventBus event for native plugins.

## Related Reference Pages

- [Multiplayer & Matchmaker API](../api/multiplayer.md)
- [Combat, VS, Sync & RNG API](../api/combat.md)
- [Custom Classes & GON Data](custom_classes.md)
- [Community Mod Compatibility](../community_mod_compat.md)
