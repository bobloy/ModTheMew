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

Priority-ordered `prefix` and `postfix` hooks across combat, spawning, shops, level-ups, house days, UI, text, and audio.

[Browse 61 Events →](events.md)

</div>
<div class="doc-card" markdown="1">

<div class="doc-card-title">Combat API</div>

Live unit queries, HP, mana, and shield mutators, statuses, passives, abilities, board spawning, positioning, and combat speed.

[Browse Combat API →](combat.md)

</div>
<div class="doc-card" markdown="1">

<div class="doc-card-title">Custom Classes, GON &amp; SWF</div>

Declarative custom classes, class-scoped hooks for vanilla or external `.gon` classes, runtime GON patches, and `v1.2` SWF extensions.

[Browse Classes &amp; GON API →](classes_and_gon.md)

</div>
<div class="doc-card" markdown="1">

<div class="doc-card-title">House, Cattery &amp; Campaign</div>

Live House gold, food, collars, breeding flags, adventure inventory, shops, level-up drafting, live cat voice and stat mutators, read-only `.sav` queries, and campaign progression.

[Browse House &amp; Campaign API →](house_and_campaign.md)

</div>
<div class="doc-card" markdown="1">

<div class="doc-card-title">UI, Audio, VFX, Timers &amp; Input</div>

Native menu buttons, timed toasts, Yes/No prompts, F8 Console HUD, main-thread timers, hotkeys, localization, radio, and SFX.

[Browse UI &amp; Input API →](ui_audio_input.md)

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
<div class="doc-card" markdown="1">

<div class="doc-card-title">Native C-ABI v3 Plugins &amp; ModTheMew-MP</div>

Extend ModTheMew with native C, C++, or C# plugins via `modthemew_api.h` v3, including the companion `ModTheMew-MP` multiplayer plugin.

[Read Native Plugin Guide →](../guides/multiplayer_dev.md)

</div>
</div>

## Namespace Quick Index

<div class="api-summary" markdown="1">

| Namespace | Summary |
|---|---|
| [`mew.combat`](combat.md#mew-combat) | Query live combatants, passives, auras, and board geometry; modify HP, stats, shields, mana, statuses, abilities, and spawns. |
| [`mew.classes`](classes_and_gon.md#mew-classes) | Scan loaded classes, validate remote cats, register Lua classes, and attach class-scoped hooks. |
| [`mew.gon`](classes_and_gon.md#mew-gon) | Append or patch GON data at runtime and inspect live decoded GON trees. |
| [`mew.assets`](classes_and_gon.md#mew-assets) | Register runtime SWF overrides and `v1.2` <code>"file.swf&#124;ID"</code> asset extensions. |
| [`mew.house`](house_and_campaign.md#mew-house) | Read and edit House gold, food, collars, cattery breeding flags, and day progression. |
| [`mew.inventory`](house_and_campaign.md#mew-inventory) | Inspect adventure inventory buckets (`backpack`, `storage`, `trash`, `butchstorage` on `v1.2+`, `equipped`) and modify adventure coins, food, and boxes. |
| [`mew.shop`](house_and_campaign.md#mew-shop) | Inspect open shops and adjust item costs, stock, stealing rules, advantage, and pick counts. |
| [`mew.levelup`](house_and_campaign.md#mew-levelup) | Inspect open level-up screens, adjust rerolls and stat multipliers, and toggle option full heals. |
| [`mew.cats`](house_and_campaign.md#mew-cats) | Query cats and raw cat blobs from the active `.sav` file without modifying it. |
| [`mew.liveCats`](house_and_campaign.md#mew-livecats) | Query and edit live in-memory cats (voices, stats, classes, spells, passives, flags, breeding) and apply House-only Prestige boosts. |
| [`mew.world`](house_and_campaign.md#mew-world) | Read and adjust campaign day, act difficulties, event bonuses, party IDs, chapter, phase, and uptime clocks. |
| [`mew.game`](house_and_campaign.md#mew-game) | Read save-level key-value campaign properties and live adventure inventory summary. |
| [`mew.ui`](ui_audio_input.md#mew-ui) | Add menu buttons, show in-game toasts and prompts, check overlay availability, and control the F8 Console HUD and Script Editor. |
| [`mew.ui.swf`](ui_audio_input.md#mew-ui-swf) | Render native Flash/SWF player panels, `YesNoPrompt` modals, toasts, custom `.swf` clips, and `DynamicTextBox` labels inside Mewgenics's own renderer. |
| [`mew.ui.panel`](ui_audio_input.md#mew-ui-panel) | Create, update, toggle, and handle interactions on retained JSON panels (native SWF by default for player UI, or Dear ImGui via `"renderer": "imgui"`). |
| [`mew.ui.mewui`](ui_audio_input.md#mew-ui-mewui) | Optional bridge for Flash widgets when `mew_ui_api.dll` is installed. |
| [`mew.timers`](ui_audio_input.md#mew-timers) | Schedule one-shot, repeating, or next-frame callbacks on the main game thread. |
| [`mew.input`](ui_audio_input.md#mew-input) | Bind global hotkeys, poll held keys, and send synthetic window clicks or keystrokes. |
| [`mew.text`](ui_audio_input.md#mew-text) | Query the active language and register runtime localization string overrides. |
| [`mew.audio`](ui_audio_input.md#mew-audio) | Skip in-game radio songs, load SFX sets, and trigger sound effects. |
| [`mew.vfx`](ui_audio_input.md#mew-vfx) | Adjust combat animation speed, show banners, and clear temporary visual effects. |
| [`mod`](core_and_mods.md#mod) | Per-mod isolated context: `mod.log`, `mod.include`, `mod.prefix`, `mod.postfix`, and `mod.registerApi`. |
| [`mod.config` / `mod.storage`](core_and_mods.md#mod-store) | Persistent per-mod JSON configuration and isolated save storage. |
| [`mew.hooks`](core_and_mods.md#mew-hooks) | Subscribe to events globally, emit custom events, and inspect registered hooks. |
| [`mew.mods`](core_and_mods.md#mew-mods) | Inspect loaded Lua mods, count native plugins, and trigger hot-reload. |
| [`mew.api`](core_and_mods.md#mew-api) | Register and look up shared cross-mod Lua APIs. |
| [`mew.json`](core_and_mods.md#mew-json) | Encode and decode JSON. |
| [`mew.resolver`](core_and_mods.md#mew-resolver) | Look up self-healing game function addresses, detect Mewgenics `v1.2+`, and query runtime RTTI Component TypeIDs. |
| [`mew.ctrl`](core_and_mods.md#mew-ctrl) | Run debug console commands, progression shortcuts, and replay macros. |
| [`mew.scanner`](core_and_mods.md#mew-scanner) | Locate exact ASCII string addresses in the game binary. |
| [`mew.events`](core_and_mods.md#mew-events) | Legacy untyped callback registry kept for backward compatibility. |
| [`mew.*`](core_and_mods.md#mew) | Root logging, direct console execution, and low-level memory helpers. |

</div>

!!! note "Multiplayer Extension (`ModTheMew-MP`)"
    Multiplayer APIs (VS arenas, symmetric map presets, F9 lobby controls, deterministic RNG/BoardSync, matchmaker relay, raids, tournaments, and Prestige Gauntlet) are provided by the separate companion plugin **`ModTheMew-MP`** built on ModTheMew's C-ABI v3 host. See [Native C-ABI v3 Plugins & ModTheMew-MP](../guides/multiplayer_dev.md).

## Developer Guides

Looking for end-to-end walkthroughs before diving into individual symbols?

- [Your First Lua Mod](../getting_started/first_mod.md): Folder layout, `mod.json`, hot-reload, and `mod.config` / `mod.storage`.
- [Events & Hooks](../guides/event_bus.md): Priority bands, canceling actions, mutating payloads, and `ctx.isPreview` safety.
- [Gameplay & Difficulty Reworks](../guides/gameplay_reworks.md): Enemy swapping, stat scaling, shop pricing, BreedControl, and menu buttons.
- [Custom Classes & GON Data](../guides/custom_classes.md): Declarative classes, hooking external `.gon` classes, and compatibility validation.
- [Native C-ABI v3 Plugins & ModTheMew-MP](../guides/multiplayer_dev.md): Writing C/C++/C# plugins on `modthemew_api.h` v3 and how `ModTheMew-MP` extends ModTheMew.
