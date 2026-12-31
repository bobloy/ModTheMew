# ModTheMew Documentation

<div class="doc-hero" markdown="1">
<strong>ModTheMew</strong> is an open-source, hot-reload Lua and C-ABI v3 modding framework for <strong>Mewgenics</strong> (<code>v1.0</code>, <code>v1.1</code>, and <code>v1.2</code> beta "Butch Jobs"). Build gameplay reworks, custom classes, native Flash/SWF player UI, custom menu buttons, and native C, C++, or C# plugins without touching game saves, or pair ModTheMew with the separate <strong>ModTheMew-MP</strong> companion plugin for multiplayer modes.

[Download v0.11.0 (.zip)](https://github.com/bobloy/ModTheMew/releases/latest/download/ModTheMew-v0.11.0-mewtator.zip){ .md-button .md-button--primary }
[GitHub Releases](https://github.com/bobloy/ModTheMew/releases){ .md-button }
[Installation Guide](getting_started/installation.md){ .md-button }
</div>

## Start Here

<div class="doc-grid" markdown="1">
<div class="doc-card" markdown="1">
<div class="doc-card-title">Installation</div>
Install ModTheMew through Mewtator, manually with Mewjector on <code>v1.0</code>/<code>v1.1</code>, or with native <code>-loaddlls</code> and <code>modinfo.gon</code> on Mewgenics <code>v1.2</code> beta ("Butch Jobs").

[Install ModTheMew →](getting_started/installation.md)
</div>

<div class="doc-card" markdown="1">
<div class="doc-card-title">Your First Lua Mod</div>
Create <code>mod.json</code> and <code>init.lua</code>, set up VS Code autocomplete, hot-reload live changes, and store mod settings.

[Follow the Tutorial →](getting_started/first_mod.md)
</div>

<div class="doc-card" markdown="1">
<div class="doc-card-title">Lua API Reference</div>
Browse every <code>mew.*</code> namespace, all 61 core event hooks, mutable event fields, and typed payload schemas.

[Browse the API Reference →](api/index.md)
</div>

<div class="doc-card" markdown="1">
<div class="doc-card-title">Gameplay & Difficulty Reworks</div>
Swap enemies before spawn, scale HP, shields, and statuses, adjust shop prices, automate BreedControl, and add menu buttons.

[Build a Gameplay Rework →](guides/gameplay_reworks.md)
</div>

<div class="doc-card" markdown="1">
<div class="doc-card-title">Custom Classes & GON Data</div>
Define scripted Lua custom classes, hook existing NexusMods <code>.gon</code> collars, and validate external classes cleanly.

[Author Custom Classes →](guides/custom_classes.md)
</div>

<div class="doc-card" markdown="1">
<div class="doc-card-title">Native C-ABI v3 Plugins &amp; ModTheMew-MP</div>
Build C, C++, or C# native plugins on <code>modthemew_api.h</code> v3 and see how the companion <code>ModTheMew-MP</code> plugin extends ModTheMew.

[Read Native Plugin Guide →](guides/multiplayer_dev.md)
</div>
</div>

## For Players

One ModTheMew binary build supports both **Mewgenics `v1.1`** and **Mewgenics `v1.2` beta ("Butch Jobs")** automatically via runtime RTTI Component TypeIDs and dual struct offsets. It installs inside `mods/` with no launch options needed on Mewtator or Mewjector, and works alongside popular community mods (see [Community Mod Compatibility](community_mod_compat.md)). Once installed:

- Press **`F8`** to open the ModTheMew Console HUD (view loaded mods, reload scripts live, or open the pop-out Lua Script Editor).
- Drop hot-reloadable Lua mods into `<Mewgenics>\lua_mods\` and native C-ABI v3 plugins into `<Mewgenics>\mods\plugins\`.
- Testing on Mewgenics `v1.2` beta? Add `-savefilename v12test` before `-loaddlls` to keep your beta saves isolated from your main campaign slots (see [Installation](getting_started/installation.md)).
- Want multiplayer (Retired-Cat VS, Co-op, Tournaments, Shared-HP Raids, or Prestige Gauntlet)? Install the separate **`ModTheMew-MP`** companion plugin (see [Native C-ABI v3 Plugins & ModTheMew-MP](guides/multiplayer_dev.md)).

## For Modders

- **Write mods in Lua:** Hook 61 combat, campaign, shop, level-up, House, UI, text, and audio events without compiling C++ DLLs, including `v1.2`'s `butchstorage` inventory bucket and Butch quest GON tables.
- **Hot-reload while playing:** Save a Lua file and test changes live in-game, backed by VS Code autocomplete and an in-game script editor.
- **Extend natively when needed:** Author C, C++, or C# plugins against the header-only `include/modthemew_api.h` v3 ABI (79 boot exports) with self-healing symbol resolution, runtime RTTI Component TypeIDs, hook chaining, main-thread ticks, and core services.

Explore [Events & Hooks](guides/event_bus.md), [Mod Lifecycle & Storage](modding_api.md), and [Copy-Paste Recipes](api/recipes.md) to get started.

## Bundled Examples

ModTheMew includes three working Lua mods inside `<Mewgenics>\lua_mods\` that serve as starting references:

- **Combat telemetry logger ([`combat_logger`](https://github.com/bobloy/ModTheMew/tree/main/mod/lua_mods/combat_logger)):** Minimal EventBus listener logging turn starts, turn ends, and combatant state.
- **Difficulty / NG+ rework ([`difficulty_rework_demo`](https://github.com/bobloy/ModTheMew/tree/main/mod/lua_mods/difficulty_rework_demo)):** Full walkthrough and embedded source in [Gameplay & Difficulty Reworks](guides/gameplay_reworks.md).
- **Scripted custom class ([`custom_class_chronomancer`](https://github.com/bobloy/ModTheMew/tree/main/mod/lua_mods/custom_class_chronomancer)):** Full walkthrough and embedded source in [Custom Classes & GON Data](guides/custom_classes.md).
