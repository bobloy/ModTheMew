# Lua API Reference

<div class="doc-hero" markdown="1">
Complete Lua API reference for ModTheMew, generated directly from `docs/lua_types/mew.lua` so function signatures, event payloads, and VS Code autocomplete stay in sync.
</div>

!!! tip "Enable IDE Autocomplete in VS Code"
    Install the **Lua (sumneko.lua)** extension and add `docs/lua_types` to your workspace `.luarc.json`:

    ```json
    {
      "workspace.library": ["path/to/ModTheMew/docs/lua_types"]
    }
    ```

## Reference Modules

<div class="doc-grid" markdown="1">
<div class="doc-card" markdown="1">

<div class="doc-card-title">EventBus Hooks</div>

Priority-ordered `prefix` and `postfix` hooks across combat, spawning, shops, level-ups, house days, UI, and networking.

[Browse 59 Events →](events.md)

</div>
<div class="doc-card" markdown="1">

<div class="doc-card-title">Combat, VS, Sync &amp; RNG</div>

Live unit queries, HP, mana, and shield mutators, statuses, passives, abilities, board spawning, VS arenas, sync snapshots, and combat RNG.

[Browse Combat API →](combat.md)

</div>
<div class="doc-card" markdown="1">

<div class="doc-card-title">Custom Classes, GON &amp; SWF</div>

Declarative custom classes, class-scoped hooks for vanilla or external `.gon` classes, runtime GON patches, and `v1.2` SWF extensions.

[Browse Classes &amp; GON API →](classes_and_gon.md)

</div>
<div class="doc-card" markdown="1">

<div class="doc-card-title">House, Cattery &amp; Campaign</div>

Live House gold, food, collars, breeding flags (`setNoBreed`), read-only `.sav` cat queries, House-guarded Prestige boosts, and campaign clocks.

[Browse House &amp; Campaign API →](house_and_campaign.md)

</div>
<div class="doc-card" markdown="1">

<div class="doc-card-title">UI, Audio, VFX, Timers &amp; Input</div>

Native menu buttons, timed toasts, Yes/No prompts, F8 HUD, F9 VS Lobby, main-thread timers, hotkeys, localization, radio, and SFX.

[Browse UI &amp; Input API →](ui_audio_input.md)

</div>
<div class="doc-card" markdown="1">

<div class="doc-card-title">Multiplayer &amp; Matchmaker</div>

Framed TCP transport, Steamworks P2P fallback, HTTPS/WSS matchmaker rooms, spectators, shared-HP raids, tournaments, and Prestige Gauntlet.

[Browse Multiplayer API →](multiplayer.md)

</div>
<div class="doc-card" markdown="1">

<div class="doc-card-title">Core, Mods, Storage &amp; Resolver</div>

Per-mod isolated `mod.*` context, persistent JSON `mod.config` and `mod.storage`, cross-mod APIs, hot-reload, JSON encoding, and symbol lookup.

[Browse Core &amp; Mods API →](core_and_mods.md)

</div>
<div class="doc-card" markdown="1">

<div class="doc-card-title">Copy-Paste Lua Recipes</div>

Ready-to-run Lua patterns for difficulty reworks, custom classes, shop discounts, breeding filters, hotkeys, and cheat-death passives.

[Browse Recipes →](recipes.md)

</div>
</div>

## Namespace Quick Index

<div class="api-summary" markdown="1">

| Namespace | Summary |
|---|---|
| [`mew.combat`](combat.md#mew-combat) | Query live combatants and modify HP, stats, shields, mana, statuses, passives, abilities, and spawns. |
| [`mew.vs`](combat.md#mew-vs) | Run retired-cat VS matches, arena presets, Human P2 or AI control, and clean victory handling. |
| [`mew.sync`](combat.md#mew-sync) | Compute deterministic board hashes, manage turn locks, and sync portable actions or host snapshots. |
| [`mew.rng`](combat.md#mew-rng) | Read, seed, hash, and isolate the combat random number generator. |
| [`mew.classes`](classes_and_gon.md#mew-classes) | Scan loaded classes, validate remote cats, register Lua classes, and attach class-scoped hooks. |
| [`mew.gon`](classes_and_gon.md#mew-gon) | Append or patch GON data at runtime and inspect live decoded GON trees. |
| [`mew.assets`](classes_and_gon.md#mew-assets) | Register runtime SWF overrides and `v1.2` <code>"file.swf&#124;ID"</code> asset extensions. |
| [`mew.house`](house_and_campaign.md#mew-house) | Read and edit House gold, food, collars, cattery breeding flags, and day progression. |
| [`mew.cats`](house_and_campaign.md#mew-cats) | Query cats and raw cat blobs from the active `.sav` file without modifying it. |
| [`mew.liveCats`](house_and_campaign.md#mew-livecats) | Inspect live in-memory cats and apply House-only Prestige boosts with automatic save backups. |
| [`mew.world`](house_and_campaign.md#mew-world) | Read campaign day, act, chapter, difficulty, encounter type, and uptime clocks. |
| [`mew.game`](house_and_campaign.md#mew-game) | Read save-level key-value campaign properties. |
| [`mew.ui`](ui_audio_input.md#mew-ui) | Add menu buttons, show toasts and prompts, and control the F8 HUD and F9 VS Lobby. |
| [`mew.ui.mewui`](ui_audio_input.md#mew-ui-mewui) | Optional bridge for Flash widgets when `mew_ui_api.dll` is installed. |
| [`mew.menu`](ui_audio_input.md#mew-menu) | Enter and exit save-isolated VS Battle Arenas from Title Screen, House, and Pause Menu. |
| [`mew.timers`](ui_audio_input.md#mew-timers) | Schedule one-shot, repeating, or next-frame callbacks on the main game thread. |
| [`mew.input`](ui_audio_input.md#mew-input) | Bind global hotkeys, poll held keys, and send synthetic window clicks or keystrokes. |
| [`mew.text`](ui_audio_input.md#mew-text) | Query the active language and register runtime localization string overrides. |
| [`mew.audio`](ui_audio_input.md#mew-audio) | Skip in-game radio songs, load SFX sets, and trigger sound effects. |
| [`mew.vfx`](ui_audio_input.md#mew-vfx) | Adjust combat animation speed, show banners, and clear temporary visual effects. |
| [`mew.net`](multiplayer.md#mew-net) | Host or join framed TCP sessions, send typed messages, and exchange cat blobs. |
| [`mew.net.p2p`](multiplayer.md#mew-net-p2p) | Create and join Steamworks P2P lobbies with automatic TCP fallback. |
| [`mew.net.matchmaker`](multiplayer.md#mew-net-matchmaker) | Queue for Quick Match, share 4-character room codes, spectate rooms, and relay messages over HTTPS/WSS. |
| [`mew.net.raids`](multiplayer.md#mew-net-raids) | Create, join, and report damage to shared-HP raid boss events. |
| [`mew.net.tournaments`](multiplayer.md#mew-net-tournaments) | Create seeded tournament brackets, open spectator rooms, and report match results. |
| [`mew.net.gauntlet`](multiplayer.md#mew-net-gauntlet) | Upload retired-cat defender squads and play 5-stage Prestige Gauntlet runs. |
| [`mod`](core_and_mods.md#mod) | Per-mod isolated context: `mod.log`, `mod.include`, `mod.prefix`, `mod.postfix`, and `mod.registerApi`. |
| [`mod.config` / `mod.storage`](core_and_mods.md#mod-store) | Persistent per-mod JSON configuration and isolated save storage. |
| [`mew.hooks`](core_and_mods.md#mew-hooks) | Subscribe to events globally, emit custom events, and inspect registered hooks. |
| [`mew.mods`](core_and_mods.md#mew-mods) | Inspect loaded Lua mods, count native plugins, and trigger hot-reload. |
| [`mew.api`](core_and_mods.md#mew-api) | Register and look up shared cross-mod Lua APIs. |
| [`mew.json`](core_and_mods.md#mew-json) | Encode and decode JSON. |
| [`mew.resolver`](core_and_mods.md#mew-resolver) | Look up game function addresses for native plugins and diagnostics. |
| [`mew.ctrl`](core_and_mods.md#mew-ctrl) | Run debug console commands, progression shortcuts, and replay macros. |
| [`mew.scanner`](core_and_mods.md#mew-scanner) | Locate exact ASCII string addresses in the game binary. |
| [`mew.events`](core_and_mods.md#mew-events) | Legacy untyped callback registry kept for backward compatibility. |
| [`mew.*`](core_and_mods.md#mew) | Root logging, direct console execution, and low-level memory helpers. |

</div>

## Developer Guides

Looking for end-to-end walkthroughs before diving into individual symbols?

- [Your First Lua Mod](../getting_started/first_mod.md): Folder layout, `mod.json`, hot-reload, and `mod.config` / `mod.storage`.
- [Events & Hooks](../guides/event_bus.md): Priority bands, canceling actions, mutating payloads, and `ctx.isPreview` safety.
- [Gameplay & Difficulty Reworks](../guides/gameplay_reworks.md): Enemy swapping, stat scaling, shop pricing, BreedControl, and menu buttons.
- [Custom Classes & GON Data](../guides/custom_classes.md): Declarative classes, hooking external `.gon` classes, and matchmaking validation.
- [Multiplayer, Raids, Tournaments & Gauntlet](../guides/multiplayer_dev.md): Transports, deterministic sync, and third-party Co-op mod sync.
