# ModTheMew Open Co-op Campaign Guide (`coop_campaign` v0.1.0)

`coop_campaign` (`mod/lua_mods/coop_campaign/`) is ModTheMew's open-source, mod-compatible 2–4 player Co-op Campaign Lua package.

`coop_campaign` runs on top of ModTheMew's public campaign hooks and multiplayer engine (`mew.sync`, `mew.net`, `mew.net.p2p`, `mew.vs.spawnFromBlob`, and `BoardSync`) with **zero external mod dependencies** (`"dependencies": []`), so players can run Co-op Campaign with or without VS/Tournament packages installed, and third-party ModTheMew gameplay mods stay synchronized across all players.

---

## 1. Shared-House vs. Separate-House Co-op

`coop_campaign` supports two distinct campaign styles controlled by `houseMode`:

| Feature | Shared-House (`houseMode = "shared"`) | Separate-House (`houseMode = "separate"`) |
|---|---|---|
| **Source Roster** | All 2–4 players draft and pilot cats from the **Host's house** | Each player brings cats from **their own local `.sav` house** |
| **Cat Transfer** | Seat ownership mapped via `COOP_SEAT` (`assignCat` / `autoAssignParty`) | Raw LZ4 v19 cat blob transferred via `mew.net.sendCatBlob` + `COOP_CAT_BLOB` |
| **Board Spawning** | Host save cats spawn natively on adventure departure | Remote cats spawn in allied **faction 1** as session clones (`SaveId = ~0ULL`) via `mew.vs.spawnFromBlob` |
| **Save Safety** | Host save progresses normally | **Zero `.sav` mutation** on peers: session clones never write into foreign SQLite saves, and post-run XP/level/loot deltas are recorded safely in `mod_storage/coop_campaign.json` |

---

## 2. Hosting & Joining (Framed TCP and Steam P2P)

Open the ModTheMew `F8` Lua Console HUD (or call from a launcher script) to retrieve the shared `coop_campaign` API:

```lua
local coop = mew.api.get("coop_campaign")
```

### Option A: Zero-Port-Forward Steam P2P (`useP2p = true`)

When `steam_api64.dll` networking interfaces are active, `coop_campaign` creates a Steamworks P2P session (`ISteamNetworkingMessages` + `ISteamMatchmaking`) and generates an `MTM-S-<SteamID64Hex>` invite code (falling back transparently to TCP if Steam is offline):

```lua
-- Host (Seat 1, up to 4 players, Separate-House mode over Steam P2P):
local ok, info = coop.host({
    useP2p = true,
    houseMode = "separate",
    maxPlayers = 4,
    playerName = "Alice",
    port = 19460, -- automatic TCP fallback port if Steam is offline
})
print("Share invite code:", info.inviteCode) -- e.g. MTM-S-011000010ABCDEF0

-- Peer (Seats 2..4):
coop.join("MTM-S-011000010ABCDEF0", {
    playerName = "Bob",
    houseMode = "separate",
})
```

### Option B: Direct Framed TCP (LAN / Port-Forward / Localhost Testing)

Default Co-op TCP port is **`19460`**:

```lua
-- Host (Seat 1, Shared-House mode on TCP 19460):
coop.host({
    useP2p = false,
    houseMode = "shared",
    maxPlayers = 3,
    port = 19460,
    playerName = "Alice",
})

-- Peers join by host:port or MTM-T- invite code:
coop.join("127.0.0.1:19460", { playerName = "Bob" })
-- or: coop.join("MTM-T-192.168.1.42:19460", { playerName = "Charlie" })
```

### Checking Status & Disconnecting

```lua
local st = coop.status()     -- concise status summary (role, seat, turnLocked, desyncs, channels)
local full = coop.getState() -- full deep copy of session state
coop.disconnect()            -- releases turn locks, disables aim isolation, closes P2P/TCP
```

---

## 3. Seat Assignment, Cat Ownership & Turn Locking

Seats are numbered `1..4` (Host is `1`; joining peers are assigned `2`, `3`, `4` via `COOP_HELLO` -> `COOP_SEAT`).

### Assigning Cats in Shared-House Runs

```lua
-- Assign specific cats by SQLite save ID, cat display name, or live Character* hex pointer:
coop.assignCat(14, 1)            -- Cat #14 -> Player 1 (Host)
coop.assignCat("Hopscotch", 2)   -- "Hopscotch" -> Player 2
coop.assignCat("Tui", 3)         -- "Tui" -> Player 3

-- Or distribute the active 4-cat adventure party round-robin across connected seats:
coop.autoAssignParty()           -- uses active seats (or pass {1, 2, 3, 4})

-- Query which seat controls any allied cat:
local ownerSeat = coop.getCatOwner("Hopscotch") -- returns 2 (or nil for faction-2 enemies)
```

### Sending & Spawning Cats in Separate-House Runs

In `"separate"` house mode, placing a cat into the Adventure Box automatically transmits its raw LZ4 v19 cat blob, or players can transmit/spawn explicitly:

```lua
-- On Peer (Seat 2): read local save cat #27 and send via mew.net.sendCatBlob + COOP_CAT_BLOB
coop.sendLocalCat(27, 2, 1)

-- Remote peers automatically stage/spawn incoming blobs in faction 1 via mew.vs.spawnFromBlob,
-- or you can invoke spawnRemoteCat directly with a hex blob:
coop.spawnRemoteCat(blobHex, "Sir Whiskers", 2, 4, 2)
```

### Combat Turn Locking, `MTMA` Action Sync & Desync Healing

During combat encounters, `coop_campaign` hooks `combat.beginTurn`, `combat.enqueueAction`, `combat.endTurn`, `combat.nextTurn`, and `combat.fightEnd`:

1. **Strict Turn Ownership (`mew.sync.setTurnLock`):** Whenever an allied cat (`faction == 1`) begins its turn, `coop_campaign` checks `getCatOwner(actor)`. If the cat belongs to a **remote** seat, local input is locked (`mew.sync.setTurnLock(true)` + per-unit `setControlLock`) and unauthorized local `combat.enqueueAction` attempts are canceled in prefix. When a **local** seat cat acts, input unlocks (`mew.sync.setTurnLock(false)`).
2. **Pointer-Free `MTMA` v1 Action Sync (`COOP_ACTION`):** Local intentional actions are encoded with `mew.sync.encodeAction` (zero raw heap pointers, IEEE CRC32 integrity) and applied on peers via `mew.sync.injectPortableAction` (falling back cleanly to `mew.sync.injectAction`).
3. **Host-Authoritative Board Recovery (`COOP_SYNC_HASH` -> `COOP_SNAPSHOT`):** On every `combat.nextTurn`, peers exchange 64-bit FNV-1a `boardHash` and `TLS+0x178` `rngHash` checksums. If a divergence is detected and `autoCorrectDesync` is enabled, the host broadcasts an `MTMB` v1 snapshot (`mew.sync.encodeSnapshot`) and peers heal live HP, tiles, facings, and RNG state via `mew.sync.applyHostSnapshot`.

---

## 4. Campaign Screen Sync & 2–4 Player Route Voting

`coop_campaign` subscribes to ModTheMew's campaign hooks and wraps all incoming remote packet handlers in a re-entrancy guard (`applyingRemote`) so synchronized actions never echo in an infinite broadcast loop:

- **Adventure Box (`adventureBox.placeCat`, `adventureBox.depart`):** Synchronizes slot assignments and party departure (`COOP_ADVENTURE_BOX`).
- **Map Route Voting (`voteMapNode`, `map.enterNode`):**
  - Any player (`1..4`) can vote on the next map node via `coop.voteMapNode(nodeId)`.
  - Plurality wins automatically once all connected seats vote (`COOP_MAP_VOTE`).
  - **Host Tiebreak:** On a 1–1 (2-player) or 2–2 (4-player) tie, if the Host (`Seat 1`) voted for one of the tied top nodes, the Host's vote breaks the tie deterministically (`tiebroken = true`) and broadcasts `COOP_MAP_NODE`.
- **Shop, Level-Up, World Events & House (`shop.buyItem`, `levelUp.selectOption`, `worldEvent.doResult`, `house.passDay`, `save.afterSave`, `ui.sceneChanged`):** Broadcasts `COOP_SHOP_BUY`, `COOP_LEVELUP`, `COOP_WORLD_EVENT`, and `COOP_PASS_DAY` while tracking loot and level-ups for post-run reconciliation.

---

## 5. Safe Post-Run Reconciliation (`mod.storage`)

Directly splicing foreign cat IDs or mid-run SQLite rows into another player's `.sav` file risks save corruption. Instead, when a Separate-House Co-op run finishes (or returns to `"House"` on `ui.sceneChanged`, or via `coop.reconcileRun(outcome)`):

1. The host compiles a `COOP_RUN_RECONCILE` delta summary (`runId`, `outcome`, `chapter`, `day`, `coinsDelta`, `foodDelta`, `lootItems`, and per-cat `xpDelta`, `levelsGained`, `koCount`, `endHp`, `maxHp`, `learnedSpells`).
2. Both host and peers persist the summary into **`mod.storage`** (`mod_storage/coop_campaign.json`), never mutating `.sav` files.
3. Players or companion progression mods can inspect reconciliation history at any time via `coop.getReconcileHistory()` or subscribe to the `coop_campaign.runReconciled` EventBus hook.

---

## 6. Third-Party Modder Guide: `COOP_MOD_SYNC`

The biggest advantage of ModTheMew Open Co-op over closed-source co-op DLLs is **first-class mod compatibility**. Any ModTheMew Lua gameplay mod (custom weather, relics, shared mana pools, custom collars/abilities) or native C/C++/C# plugin can synchronize state over Co-op's transport without opening its own sockets.

### Lua Mod Integration Example

Add `"loadAfter": ["coop_campaign"]` (soft ordering so your mod still works in single-player if `coop_campaign` is disabled!) to your mod's `mod.json`, then register a channel in `init.lua`:

```lua
local coop = mew.api.get("coop_campaign")

local sharedWeather = {
    hazard = "clear",
    turnsLeft = 0,
}

if coop then
    -- 1. Register a fault-isolated receive handler (protected by pcall in coop_campaign)
    coop.registerModSync(mod.id, function(payload, meta)
        if type(payload) == "table" then
            sharedWeather.hazard = payload.hazard or "clear"
            sharedWeather.turnsLeft = payload.turnsLeft or 0
            mod.log(string.format(
                "Synced weather '%s' (%d turns) from seat P%d (seq #%d)",
                sharedWeather.hazard, sharedWeather.turnsLeft, meta.senderSeat, meta.seq
            ))
        end
    end)
end

-- 2. Broadcast nested Lua tables, strings, numbers, or booleans whenever host triggers a change
mod.postfix("combat.nextTurn", function(ctx)
    if coop and coop.status().active and coop.status().role == "host" then
        if ctx.turnIndex % 5 == 0 then
            sharedWeather.hazard = "acid_rain"
            sharedWeather.turnsLeft = 3
            coop.broadcastModSync(mod.id, sharedWeather, "weather_tick")
        end
    end
end)
```

### Mod-Sync API Summary

- `coop.registerModSync(modId, handlerFn) -> ok`: Registers `handlerFn(payload, meta)` for `modId`. Executed under `pcall` fault isolation + `applyingRemote` guard so errors in one mod never crash Co-op or other mods.
- `coop.broadcastModSync(modId, payload [, subEvent]) -> sent, wirePayload`: Deterministically serializes `nil`, `boolean`, `number`, `string`, or nested Lua `table` values (up to depth 6, sorted keys, percent-escaped) into `COOP_MOD_SYNC` and relays across all 2–4 seats.
- `coop.unregisterModSync(modId) -> removed`: Removes the channel registration (for teardown/reload).
- `coop.listModSyncChannels() -> string[]`: Returns a sorted list of active mod-sync channel IDs.
- **Native C/C++/C# Plugin Interop:** Every incoming `COOP_MOD_SYNC` frame also emits `coop_campaign.modSync` on ModTheMew's `EventBus`.

---

## 7. Persistent Preferences (`mod.config`) & Wire Protocol Summary

Preferences persist automatically to `lua_mods/coop_campaign/config.json` via `mod.config` (`coop.getPreferences()` / `coop.setPreferences(tbl)`):

- `houseMode`: `"shared"` (default) or `"separate"`
- `defaultPort`: `19460`
- `playerName`: `"Player1"`
- `autoCorrectDesync`: `true`
- `maxPlayers`: `2` (`2..4`)
- `useP2p`: `false`

### Wire Message Catalog (`mod/lua_mods/coop_campaign/protocol.lua`)

| Wire Type | Purpose |
|---|---|
| `COOP_HELLO` | Handshake: protocol version, player name, `houseMode`, `maxPlayers` (`2..4`) |
| `COOP_SEAT` | Authoritative seat assignment (`1..4`), player list, and `seat -> catSaveIds` map |
| `COOP_CAT_BLOB` | Separate-house session-cloned cat metadata + LZ4/`MTMC` hex blob & target slot |
| `COOP_ADVENTURE_BOX` | Adventure Box `placeCat`, `removeCat`, and `depart` synchronization |
| `COOP_MAP_VOTE` | Per-seat route node vote (`1..4`) for plurality + host-tiebreak tallying |
| `COOP_MAP_NODE` | Synchronized winning map node selection and entry |
| `COOP_SHOP_BUY` | Campaign / house shop item purchase and run-loot tracking |
| `COOP_LEVELUP` | Per-cat level-up ability/stat option selection |
| `COOP_WORLD_EVENT` | World event choice and outcome synchronization |
| `COOP_PASS_DAY` | House day-advance synchronization |
| `COOP_ACTION` | Pointer-free `MTMA` v1 combat turn action (`mew.sync.encodeAction` / `decodeAction`) |
| `COOP_SYNC_HASH` | Per-turn `boardHash` + `TLS+0x178` `rngHash` determinism verification |
| `COOP_SNAPSHOT` | Host-authoritative `MTMB` v1 board & RNG snapshot recovery |
| `COOP_RUN_RECONCILE` | Post-run XP/level/KO/loot delta persisted to `mod.storage` (zero `.sav` mutation) |
| `COOP_MOD_SYNC` | Fault-isolated third-party ModTheMew mod custom multiplayer packet channel |
