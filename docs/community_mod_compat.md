# ModTheMew Community Mod Compatibility Matrix

ModTheMew `v0.11.0` ships a single Windows x64 build supporting both **Mewgenics `v1.1.21239`** and **Mewgenics `v1.2` beta ("Butch Jobs")** via self-healing symbol resolution, runtime MSVC RTTI Component TypeIDs, dual struct offsets, and `modinfo.gon` (`requires_version [1.0 1.1 1.2]`) for native `-loaddlls` launches.

!!! note "Third-party DLL mods on Mewgenics `v1.2` beta"
    Pure `.gon`/`.swf`/audio mods and ModTheMew Lua mods work across `v1.1` and `v1.2` beta seamlessly. External native DLL mods that hardcode `v1.1` function RVAs, struct offsets, or Component TypeIDs require updated builds from their respective authors before running on `v1.2` beta.

The community mod compatibility matrix below was verified live inside Steam public **Mewgenics `v1.1.21239`** (buildid `25143593`) on **2026-12-28** using **ModTheMew v0.10.0** + **Mewjector v3.0** (`MewtatorManifest` for external DLL mods, `-modpaths` for external `.gon`/`.swf`/audio packs; multiplayer tests used the companion **`ModTheMew-MP`** suite).

Every **PASS** entry below was verified end-to-end inside live `Mewgenics.exe` with:
- Zero native error dialogs, zero fatal VEH exceptions, zero Lua errors.
- All core combat, campaign, and UI EventBus hooks active.
- Live `SpawnDatabase` scan (`14` vanilla classes, `3,099+` abilities on `v1.1.21239`; `14` vanilla classes and `3,121` abilities on `v1.2` beta).
- Full multiplayer flow: 2v2 symmetric VS Arena (`four_pillars`), `BoardSync` desync recovery, portable turn advance, WebSocket Relay (`VS_HELLO` + binary cat transfer), `409 CONTENT_MISMATCH` pool isolation (when custom classes are loaded), Prestige Gauntlet vanilla-pool protection, and clean save-isolated return to `MainMenu` / `House`.

---

## Multi-Mod Hook Coexistence

ModTheMew is built to load cleanly alongside other Mewjector DLL mods that hook the same game functions:

1. **Pre-Hooked Function Detection:** When another mod (such as **Custom Status Framework** `csf_core.dll` hooking status application, or `Terminatrix.dll` hooking confirmation prompts) installs its hook before ModTheMew finishes startup scanning, ModTheMew automatically reads the unmodified on-disk executable to locate the function cleanly instead of failing.
2. **Mewjector Hook Chaining:** When another mod (such as **RoomCatList** hooking button clicks, or **CSF** hooking status application) already hooked a shared game function, ModTheMew chains through Mewjector instead of overwriting or rejecting the hook.

---

## Live-Verified Community Mods (2026-12-28)

### 1. External Custom Classes (`.gon` + `.swf`, Zero Lua Rewrite)

| Mod | Source | Type | Multiplayer Verdict | Notes |
|---|---|---|---|---|
| **Sanguinary Class Mod** | `dr3st-d3/Sanguinary_Class_Mod` | `-modpaths` `.gon` + `.swf` | **PASS** | Auto-detected live from `SpawnDatabase` as `source="external_gon"`, `contentHash="modded:4d4896c028dd"`. Custom abilities (`BloodyWave`, `BloodFeast`) and passive (`BloodFlow`) scanned live; `mew.classes.attachHooks("Sanguinary", ...)` verified; vanilla peer rejected with `409 CONTENT_MISMATCH`; matching peer relayed `VS_HELLO` + `4096 B` binary `CatBlob`; vanilla Prestige Gauntlet challenger blocked (`409 NO_DEFENDERS_AVAILABLE`) while matching modded challenger pulled defender cleanly. |

### 2. Native Mewjector DLL Mods (Coexistence & Hook Chaining)

| Mod | Source / Nexus ID | Type | Multiplayer Verdict | Shared Mewjector Hook Chains |
|---|---|---|---|---|
| **Scratchpost v1.0.0** | Nexus `#617` (`Ineedtranslationsoftware/Scratchpost-mewgenics-`) | DLL + `modinfo.gon` | **PASS** | Clean coexistence (flagship custom-class/keyword library). |
| **Combat Speed+ v4.0.0** | `Pseudonym-Tim/mewgenics-combat-speed-plus` | DLL + SWF | **PASS** | Clean coexistence; VS Arena + MTMA turn advance unaffected. |
| **Collar Crash Fix v1.0.0** | Nexus `#342` (`harpischords/CollarCrashFix`, 625+ DLs) | DLL | **PASS** | Clean coexistence (recommended when running 15+ custom class collars). |
| **The Spreadsheet Edmund Hates v1.0.2** | Nexus `#505` (`Ivanca/the-spreadsheet-edmund-hates`) | 2 DLLs (`MewjectorBridge.dll` + mod DLL) + SWF | **PASS** | Clean coexistence. |
| **Custom Stray Framework v1.2.0** | Nexus `#434` (`Pseudonym-Tim/mewgenics-custom-stray-framework`) | DLL | **PASS** | Chains cleanly with dependent stray mods. |
| **Chaos Gun Stray v1.0.0** | `Pseudonym-Tim/mewgenics-chaos-gun-stray` | DLL + `.gon.patch` | **PASS** | Chains cleanly alongside CSF. |
| **ItemSetInfo v0.1.4** | `ether-zhang/Mewgenics-ItemSetInfo` | DLL | **PASS** | Clean coexistence. |
| **RoomCatList v0.16.3** | `ether-zhang/Mewgenics-RoomCatList` | DLL + `house.swf` | **PASS** | Chains cleanly with ModTheMew on button-click hooks. |
| **Custom Status Framework (`csf_core.dll`)** | Bundled in CSF-based mods | Framework DLL | **PASS** | Chains cleanly with ModTheMew on status-application hooks. |
| **Map Cat Health Icons Restoration** | `Pseudonym-Tim/mewgenics-map-cat-health-icons-restoration` | DLL | **PASS** | Clean coexistence. |

### 3. Popular `.gon` Gameplay/QoL & Audio Mods (`-modpaths`)

| Mod | Type | Multiplayer Verdict | Content Hash Behavior |
|---|---|---|---|
| **Reroll Level Ups** (`classes.gon.patch` + `advanced_classes.gon.patch`, same pattern as Nexus `#31`) | `.gon.patch` | **PASS** | Remains `"vanilla"` (zero false positives when patching vanilla class fields without adding new class keys). |
| **Better Furniture** (`furniture_effects.gon.patch`, same pattern as Nexus `#34`) | `.gon.patch` | **PASS** | Remains `"vanilla"`. |
| **1-Piece Set Bonuses** (`item_setbonuses.gon.patch`) | `.gon.patch` | **PASS** | Remains `"vanilla"`. |
| **MewVoice** (`bobloy/MewVoice`) | `-modpaths` voice/audio | **PASS** | Remains `"vanilla"`; full audio + multiplayer coexistence. |

### 4. Simultaneous Mega-Stack Stress Test (Retail Zero-`-dev_mode`)

All **10 passing community DLL mods** (`Scratchpost`, `Combat Speed+`, `Collar Crash Fix`, `MewjectorBridge` + `The Spreadsheet Edmund Hates`, `Custom Stray Framework`, `Chaos Gun Stray`, `ItemSetInfo`, `RoomCatList`, `Map Cat Health Icons`) + **Sanguinary custom class** + **Reroll Level Ups** + **MewVoice** + **ModTheMew v0.10.0** passed **simultaneously** in retail zero-`-dev_mode` launch (`MainMenu` -> native `VERSUS / CO-OP` button -> 2v2 `four_pillars` -> BoardSync -> MTMA -> WebSocket Relay `409 CONTENT_MISMATCH` & matching peer `4096 B` CatBlob -> Prestige Gauntlet vanilla isolation -> clean return to `MainMenu`, `0` errors).

---

## Known External Issues (Non-ModTheMew)

| Mod | Observed Issue on Steam Public `v1.1.21239` | Root Cause |
|---|---|---|
| **Bigger Wallet v1.0.0** (Nexus `#306`) | Crashes with an access violation on `v1.1.21239` | Mod uses hardcoded offsets built for an earlier `v1.1` patch. Needs an updated release from the mod author. |
| **MewUI API v1.1.0** (`UIModTest.dll`) | Crashes with an illegal instruction on `v1.1.21239` | Mod uses hardcoded offsets from an earlier patch. Needs an updated build for `v1.1.21239`. |
| **TerminatrixMod v1.1.1** (`Terminatrix.dll`) | Does not finish loading `House` without its external dependency | Declares `"requirements": ["MewCatPartFramework>=1.0.0"]` (not installed during test). Its bundled `csf_core.dll` passed 100% standalone with ModTheMew. |

---

## Testing Additional NexusMods-Only Custom Class Packs

Popular custom class mods hosted exclusively behind NexusMods login (such as **The Commander `#240`**, **Paladin `#101`**, **Revenant `#83`**, **Gunslinger `#111`**, **Tactician `#456`**, **Bomber `#180`**, **Pyromaniac `#150`**, **Demonologist `#487`**, and **Abandoned `#453`**) follow the same `-modpaths` `.gon` + `.swf` (and optional `Scratchpost` / `CollarCrashFix`) structure verified above with **Sanguinary** + **Scratchpost** + **CollarCrashFix**.

To verify any local NexusMods modpack in ModTheMew:
1. Enable the mod(s) in Mewtator (with `ModTheMew` enabled) and launch the game.
2. Open the F8 console and run `mew.classes.scan()` to confirm every custom class appears with `source = "external_gon"` and a shared `contentHash` (`"modded:<12-hex>"`).
3. Ensure all players in a modded room or Prestige Gauntlet tier enable the exact same custom class pack so their `contentHash` matches (mismatched peers receive a clean `409 CONTENT_MISMATCH` error instead of crashing mid-match).
