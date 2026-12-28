# ModTheMew Opt-In Multiplayer Package & Retired-Cat Prestige Gauntlet

*Architecture and rules reference for ModTheMew's modular opt-in multiplayer suite and Retired-Cat Prestige Gauntlet.*

---

## 1. Core Vision: Modular Opt-In Multiplayer Package

ModTheMew is structured as **one open-source Lua/C-ABI modding platform plus an opt-in multiplayer package** where players enable only the multiplayer experiences they actually want. No mode is forced onto a single-player campaign, every mode is toggleable via `mod.json` / `mod.config` and the unified in-game Multiplayer Hub, and all online traffic shares the isolated `https://mp.mewvoice.com` Cloudflare Workers + SQLite Durable Objects relay (`MATCHMAKER_QUEUE` + `GAME_ROOMS` only, zero shared `mewvoice.com` storage bindings, zero cookies, zero login).

| Opt-In Module (`lua_mods/`) | Status | Player Fantasy | Online / Offline | Campaign `.sav` Impact |
|---|---|---|---|---|
| **`prestige_gauntlet`** | Shipped (v0.9.0) | Give retired cats a real endgame purpose: send them from the House into an **Elite Four + Champion Gauntlet**, upload them as **autonomous AI defenders**, or challenge defenders **live 1v1**, earning **Prestige Ranks & breeding-inheritable stat upgrades** | Both (offline ladder + `mp.mewvoice.com` async defender pool & optional live 1v1) | **Opt-in toggle:** Purist Read-Only (default-safe) OR House Breeding Stat Upgrade (with automatic `.sav` backup) |
| **`hotseat_vs_rules`** | Shipped (v0.7.0) | Quick 1v1 / 2v2 Retired-Cat VS on symmetric `.lvl` arenas | Local Hotseat + Online Quick Match / Room Codes | Strictly read-only |
| **`tournament_arena`** | Shipped (v0.8.0) | 4 / 8 / 16-entrant `Purrgatory TV`-style brackets, seasonal rulesets & read-only spectator casting | Local AI + Online Brackets + Read-Only Spectators | Strictly read-only |
| **`raid_events`** | Shipped (v0.8.0) | Slay-the-Spire-style multi-squad Shared-HP Raid Bosses with phase shifts & cross-squad buffs | Local + Online Shared-HP Pool | Strictly read-only |
| **`coop_campaign`** | Shipped (v0.6.0) | Reference open-source 2–4p Shared/Separate-House Co-op Campaign with `COOP_MOD_SYNC` | Local TCP / Steam P2P / Relay | `mod.storage` reconciliation (no direct `.sav` corruption) |

---

## 2. The Retired-Cat Prestige Gauntlet ("Elite Four" Loop)

### 2.1 The Vanilla Mewgenics Problem It Solves
In vanilla Mewgenics, once a great cat finishes an adventure and retires (`FLAG_RETIRED`, `CatData+0xBF8 & 0x2`), its gameplay life effectively stops: it can no longer depart in `ButchBox`, its stats are frozen, and it exists mainly as a breeding ancestor or donation candidate.

The **Prestige Gauntlet** turns retirement into **Act II for your strongest cats**:
1. **Send them out directly from the House** (just like sending unretired cats on an adventure).
2. **Pit them against a 5-stage Gauntlet** — four escalating **Elite Four** retired-cat squads plus a **Gauntlet Champion** pulled from real players' uploaded retired squads (with deterministic local/AI fallback squads offline).
3. **Choose how to play each run:**
   - **Guided Tactical Fight (`PlayerBrain`):** Manually pilot your retired squad turn-by-turn against AI-piloted defender squads.
   - **Autonomous Autoplay (`GenericBrain`):** Let Mewgenics's own AI pilot both sides while you watch/speed-run your retired squad through the ladder (or toggle Autoplay mid-run).
   - **Live 1v1 Defense / Challenge:** If an uploaded defender's owner is online and opted into **Live Defense Alerts**, either player can accept a live `mp.mewvoice.com` PvP battle (`HumanP2` + `MTMA` + `BoardSync`) instead of fighting the AI ghost.
4. **Upload & Defend Autonomously:** Register any retired squad (1–4 cats) to `mp.mewvoice.com` as an **Autonomous Defender**. While you are offline or running normal campaigns, other players' Gauntlets pull your cats into matches, updating your squad's defense W/L record, Prestige rating, and passive **Defense Prestige XP**.
5. **Earn Prestige Ranks & Breeding Stat Upgrades:** Clearing a full Gauntlet (or hitting Defense Win milestones) grants participating retired cats a **Prestige Rank** (`I -> II -> III -> Champion`) and a **capped permanent boost to breeding-inheritable base stats** (`CatData.BaseStats`), making battle-proven veterans measurably better parents for future generations.

---

## 3. House-Native Entry (Adventure-Like UX, Not Buried in Debug Menus)

Rather than treating the Gauntlet like a separate title-screen minigame, players enter directly from the **House** using verified `v1.1.21239` engine seams resolved dynamically via `GameResolver` (zero hardcoded RVAs):

### House-Native Entry
- **Native In-House `"GAUNTLET / MP"` SWF Button:** Post-hook `House::init` (`0x1E02F0`, already in `GameResolver`) and clone `House::end_day_button` (`House+0xB8` `Button*`) using the exact `DefineSpriteCreateDisplayObject` (`0xA583D0`) + `SceneCreateButtonBare` (`0x320120`) + `Button::Click` (`userdata` tag `MTM_GA01`) pipeline already live-verified on `MainMenu::init`.
  - Clicking it directly from the House opens the **Opt-In Multiplayer & Gauntlet Drawer** (showing enabled modules: *Send Retired Squad to Gauntlet*, *Upload/Manage Autonomous Defenders*, *Claim Prestige Rewards*, plus links to *VS*, *Tournaments*, *Raids*, *Co-op*).
  - Launching a Gauntlet run uses `InGameMenu`'s proven non-destructive scene transition: `Director::SuspendScene("House")` -> `TacticsTest` (`combat_debug=1`, `combat_debug_nocats=1`, `debug_mode=0`) -> 5 consecutive Gauntlet stages (`open_pit` -> `four_pillars` -> `twin_bridges` -> `four_pillars` -> `twin_bridges`) -> `Director::DestroyScene("Battle")` -> `Director::ResumeScene("House")` + `Camera::make_main(House::maincam)` -> apply earned Prestige rewards cleanly back inside the House.

### Optional Adventure Box Integration
- Hook `AdventureBoxTryPlaceCat` and `AdventureBoxDepart` (`adventureBox.placeCat` / `adventureBox.depart`) plus a small House-side toggle (`Adventure` vs `Prestige Gauntlet`).
- When toggled to **Prestige Gauntlet**, dropping **retired** cats into the physical box in the House accepts them instead of rejecting `FLAG_RETIRED`, and clicking **Depart** launches the 5-stage Gauntlet directly from the box — making retired-cat expeditions feel native to Mewgenics's House loop.

---

## 4. Prestige Progression & Safe Breeding-Stat Upgrades

### 4.1 Verified `CatData` Breeding Stat Seams (`v1.1.21239`)
Cross-checked against `src/LiveGameState.cs`:
- `MewDirector + 0x598` -> `CatDatabase*` red-black tree -> live `CatData*` for every cat in the save.
- `CatData + 0x6F0`: **`int32 BaseStats[7]`** (`STR, DEX, CON, INT, SPD, CHA, LCK`) — **the exact heritable base stats sampled by Mewgenics's breeding function.**
- `CatData + 0x70C`: `int32 BonusStats[7]` (level/event bonus, non-heritable in vanilla breeding).
- `CatData + 0x728`: `int32 InjuryStats[7]` (injury penalties).
- `CatData + 0xBF8`: `uint64 Flags` (`FLAG_RETIRED = 1 << 1`, `FLAG_DEAD = 1 << 5`, `FLAG_DONATED_MASK`).
- `CatData + 0xC48`: `int64 CatId` (matches SQLite `cats.key`).

### 4.2 Balance Caps & Reward Rules (Configurable via `mod.config`)
To make Prestige genuinely rewarding for breeding without breaking campaign balance:
- **Prestige Ranks per Cat:** `0` (Unranked) -> `I` (Bronze Veteran) -> `II` (Silver Elite) -> `III` (Gold Master) -> `IV` (Hall of Fame Champion).
- **Gauntlet Clear Reward:** Surviving & clearing all 5 stages (Elite Four + Champion) advances each participating cat by `+1` Prestige Rank (up to max rank `IV`) and awards **+1 Prestige Stat Point** to spend on a chosen heritable stat (`STR..LCK`, or random weighted toward the cat's class primary stat).
- **Autonomous Defense Reward:** Every `3` verified autonomous online defense wins (against distinct challengers) grants `+1` Defense Merit (capped at `+2` bonus Prestige points lifetime per cat) so uploading clever builds pays off passively.
- **Hard Anti-Bloat Caps (Default Ruleset):**
  - Maximum `+1` base stat increase per Prestige Rank.
  - Maximum `+2` total Prestige bonus to any single stat (`STR..LCK`), and maximum `+4` total Prestige stat points per retired cat across its lifetime.
  - Optional Gauntlet **Injury-Clear Perk** (Rank III+): allows clearing one negative `InjuryStats` penalty (`+0x728`) on a retired veteran instead of adding `+1` base stat.
  - **Zero permadeath risk:** Falling in a Gauntlet match ends the Gauntlet attempt cleanly without setting `FLAG_DEAD` on your real House cat.

### 4.3 Two Opt-In Save Persistence Modes (Safety First!)
1. **`breedingUpgrades = "house_live_save"` (Opt-In):**
   - Applies the earned `BaseStats[statIdx] += 1` mutation **only in the House** (never during Battle, never via raw external SQLite writes) directly on the cat's live `CatData*` in `MewDirector.cat_db`.
   - Before the first mutation of a session, ModTheMew automatically copies the active `.sav` to `<game_dir>/mod_storage/backups/<save>_pre_prestige_<timestamp>.sav` (keeping the last 10 snapshots) and logs the exact before/after stat delta in `mod_storage/prestige_gauntlet.json`.
   - Mewgenics's own native save pipeline (`MewSaveFile::EndSave`) serializes the updated `CatData` cleanly on Day Pass or Save & Quit, so breeding immediately inherits the upgraded stats with zero SQLite locking or schema drift.
2. **`breedingUpgrades = "storage_only"` (Default-Safe Purist Mode):**
   - Keeps `.sav` read-only. Prestige Ranks, W/L defense stats, and virtual Prestige stat bonuses live exclusively in `mod_storage/prestige_gauntlet.json` and apply inside VS, Gauntlet, Tournament, and Raid arenas.

---

## 5. Autonomous Defender Pool & Gauntlet API on `https://mp.mewvoice.com`

Extends `MatchmakerQueueDO` SQLite inside `server/matchmaker/` with **zero new Durable Object classes** and **strict Worker isolation** (`MATCHMAKER_QUEUE` + `GAME_ROOMS` only, zero shared `mewvoice.com` storage bindings, zero cookies, SHA-256 `ownerToken` auth, per-IP SQLite rate limits):

### 5.1 New SQLite Tables in `MatchmakerQueueDO`
- **`gauntlet_defenders`**:
  - `defender_code` (4-char unambiguous code), `owner_token_hash` (SHA-256), `owner_name`, `squad_name`, `protocol`, `game_version`, `tier` (`standard` | `veteran` | `prestige`), `cat_count` (`1..4`), `total_stats_sum`, `max_cat_level`, `summary_json` (cat names, collars, levels, stats, prestige ranks), `blobs_b64_json` (validated LZ4 v19 blobs, bounded `<= 64 KB` per squad), `wins`, `losses`, `rating` (starts `1000`), `live_defense_room` (optional active room code when owner is online for live 1v1 takeover), `created_at`, `updated_at`, `expires_at` (default 30 days, refreshed on update/challenge).
- **`gauntlet_runs`**:
  - `run_id`, `challenger_name`, `tier`, `stages_json` (5 matched defender codes: 4 Elite + 1 highest-rated Champion, excluding the challenger's own `owner_token_hash`), `current_stage` (`1..5`), `status` (`active` | `cleared` | `failed`), `created_at`, `expires_at`.

### 5.2 Fair Matchmaking Brackets & Anti-Cheat Validation
When a squad is uploaded via `POST /api/gauntlet/defenders`:
- Rejects payloads exceeding `64 KB` or invalid LZ4/header framing (`400`).
- Computes power tier from verified stats/levels so players face fair fights:
  - **`standard`**: average cat total stats `<= 55`, max level `<= 6`
  - **`veteran`**: average cat total stats `<= 80`, max level `<= 12`
  - **`prestige`**: any higher-stat or Prestige-upgraded squad (open endgame tier)
- Rate-limited (`gauntlet_write`: `15 req / 60s` per IP); updating/removing a defender requires SHA-256 `timingSafeEqual` `ownerToken`.

### 5.3 Endpoints (`/api/gauntlet/*`)
- `POST /api/gauntlet/defenders` — Upload a retired squad as an autonomous defender; returns `{ defenderCode, ownerToken, tier, defender }`.
- `GET /api/gauntlet/defenders?tier=...&protocol=...` — Browse leaderboard / Hall of Fame Champions (`wins`, `losses`, `rating`, `summary`).
- `DELETE /api/gauntlet/defenders/:code` (or `POST .../remove`) — Withdraw defender using `ownerToken`.
- `POST /api/gauntlet/runs` — Roll a 5-stage **Elite Four + Champion** Gauntlet ladder matched to the challenger's tier (4 ascending-rating Elite squads + 1 top-rated Champion squad, returning their LZ4 blobs + metadata).
- `POST /api/gauntlet/runs/:runId/stage` — Report stage outcome (`won`/`lost`, turns, surviving cats, mode `manual` | `autoplay` | `live_1v1`), updating the defender's autonomous W/L & ELO rating and unlocking the next stage or crowning a Gauntlet Clear.
- `POST /api/gauntlet/defenders/:code/live` — Optional online heartbeat attaching a live `GameRoomDO` code when the owner wants to defend their throne in live 1v1 instead of AI.

---

## 6. Architecture Summary

### Opt-In Multiplayer Hub & Worker Gauntlet API
1. **Worker & `local_relay.mjs` (`/api/gauntlet/*`):** Uses `gauntlet_defenders` + `gauntlet_runs` SQLite tables in `MatchmakerQueueDO`, with tier bucketing, ELO/W-L updates, `ownerToken` auth, and `gauntlet_write` rate limits.
2. **NativeAOT C# Client (`MatchmakerClient.cs` + `LuaEngine.cs`):** Exposes `mew.net.gauntlet.*` (`uploadDefender`, `listDefenders`, `removeDefender`, `startRun`, `reportStage`, `setLiveDefense`).
3. **Opt-In Module Toggles:** Per-module opt-in toggles (`prestige_gauntlet`, `hotseat_vs_rules`, `tournament_arena`, `raid_events`, `coop_campaign`) in `mod.config` let players enable only the modes they want.

### Retired-Cat Gauntlet Engine & Autoplay / Live Toggle (`lua_mods/prestige_gauntlet/`)
1. **5-Stage Elite Four + Champion Engine:** Runs 5 sequential battles on rotating symmetric `.lvl` arenas using `mew.vs.spawnFromBlob` (from uploaded community defenders or deterministic local fallback squads offline).
2. **Seamless Control Mode Toggle:** Supports **Manual (`PlayerBrain`)**, **Autonomous Autoplay (`GenericBrain`)**, and **Live 1v1 Defense** (via existing `MatchmakerClient` WebSocket room when defender is online).
3. **Carry-Over Rules & Rest Intermission:** Configurable between-stage partial heal (e.g., 50% missing HP + full mana reset) across the 5-fight endurance ladder.

### House-Native Entry & Breeding-Inheritable Prestige Upgrades
1. **House-Native SWF Entry (`InGameMenu.cs`):** Post-hooks `House::init` to place a native `"GAUNTLET / MP"` button on the House screen alongside `House::end_day_button`.
2. **Safe Breeding-Stat Upgrade Bridge (`LiveGameState.cs` + `LuaEngine.cs`):** Exposes `mew.liveCats.applyPrestigeBoost(catId, statIndex, delta)` gated by active `"House"` scene, `FLAG_RETIRED` and `!FLAG_DEAD`, per-cat lifetime caps (`<= +4` total, `<= +2` per stat), and automatic pre-mutation `.sav` backup in `mod_storage/backups/`.
