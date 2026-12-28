# ModTheMew Documentation

<div class="doc-hero" markdown="1">
<strong>ModTheMew</strong> is an open-source Lua modding framework and modular multiplayer suite for <strong>Mewgenics</strong>. Play retired-cat gauntlets, versus matches, tournaments, shared-HP raids, and co-op online with no port forwarding, or build gameplay reworks, custom classes, and custom menu buttons in hot-reloadable Lua.

[Download v0.11.0 (.zip)](https://github.com/bobloy/ModTheMew/releases/latest/download/ModTheMew-v0.11.0-mewtator.zip){ .md-button .md-button--primary }
[GitHub Releases](https://github.com/bobloy/ModTheMew/releases){ .md-button }
[Installation Guide](getting_started/installation.md){ .md-button }
</div>

## Start Here

<div class="doc-grid" markdown="1">
<div class="doc-card" markdown="1">
<div class="doc-card-title">Installation</div>
Install ModTheMew through Mewtator, manually with Mewjector, or with the built-in <code>-loaddll</code> option on Mewgenics <code>v1.2+</code>.

[Install ModTheMew →](getting_started/installation.md)
</div>

<div class="doc-card" markdown="1">
<div class="doc-card-title">Your First Lua Mod</div>
Create <code>mod.json</code> and <code>init.lua</code>, set up VS Code autocomplete, hot-reload live changes, and store mod settings.

[Follow the Tutorial →](getting_started/first_mod.md)
</div>

<div class="doc-card" markdown="1">
<div class="doc-card-title">Lua API Reference</div>
Browse every <code>mew.*</code> namespace, all 59 event hooks, mutable event fields, and typed payload schemas.

[Browse the API Reference →](api/index.md)
</div>

<div class="doc-card" markdown="1">
<div class="doc-card-title">Gameplay & Difficulty Reworks</div>
Swap enemies before spawn, scale HP, shields, and statuses, adjust shop prices, automate BreedControl, and add menu buttons.

[Build a Gameplay Rework →](guides/gameplay_reworks.md)
</div>

<div class="doc-card" markdown="1">
<div class="doc-card-title">Custom Classes & GON Data</div>
Define scripted Lua custom classes, hook existing NexusMods <code>.gon</code> collars, and validate remote cats in multiplayer.

[Author Custom Classes →](guides/custom_classes.md)
</div>

<div class="doc-card" markdown="1">
<div class="doc-card-title">Multiplayer & Mod Sync</div>
Explore bundled multiplayer modes, online play with no port forwarding on <code>https://mp.mewvoice.com</code>, and Co-op mod sync.

[Explore Multiplayer Dev →](guides/multiplayer_dev.md)
</div>
</div>

## For Players

ModTheMew installs inside `mods/` with no launch options needed on Mewtator or Mewjector, and works alongside popular community mods (see [Community Mod Compatibility](community_mod_compat.md)). Once installed:

- Click **`GAUNTLET / MP`** in your House or **`VERSUS / CO-OP`** on the Title Screen or House Pause Menu to enter save-isolated multiplayer arenas without modifying your campaign save.
- Press **`F8`** to open the ModTheMew Console HUD (view loaded mods, reload scripts live, or open the pop-out Lua Script Editor) and **`F9`** to open the Retired-Cat VS Draft & Online Matchmaking Lobby.
- Enable only the multiplayer modes you want over **`https://mp.mewvoice.com`** with no port forwarding: Retired-Cat Prestige Gauntlet, Live VS, Online Spectator Tournaments, Shared-HP Raids, and 2-4 Player Co-op Campaign (see [Multiplayer & Mod Sync](guides/multiplayer_dev.md)).

## For Modders

- **Write mods in Lua:** Hook 59 combat, campaign, shop, level-up, House, UI, text, audio, and network events without compiling C++ DLLs.
- **Hot-reload while playing:** Save a Lua file and test changes live in-game, backed by VS Code autocomplete and an in-game script editor.
- **Compose cleanly with other mods:** Isolated per-mod environments, persistent JSON config and storage, shared APIs, and Co-op mod sync channels keep packages compatible.

Explore [Events & Hooks](guides/event_bus.md), [Mod Lifecycle & Storage](modding_api.md), and [Copy-Paste Recipes](api/recipes.md) to get started.

## Bundled Examples

ModTheMew includes working Lua mods inside `<Mewgenics>\lua_mods\` that serve as both playable features and starting references:

- **Difficulty / NG+ rework ([`difficulty_rework_demo`](https://github.com/bobloy/ModTheMew/tree/main/mod/lua_mods/difficulty_rework_demo)):** Full walkthrough and embedded source in [Gameplay & Difficulty Reworks](guides/gameplay_reworks.md).
- **Scripted custom class ([`custom_class_chronomancer`](https://github.com/bobloy/ModTheMew/tree/main/mod/lua_mods/custom_class_chronomancer)):** Full walkthrough and embedded source in [Custom Classes & GON Data](guides/custom_classes.md).
- **Multiplayer modules ([`prestige_gauntlet`](https://github.com/bobloy/ModTheMew/tree/main/mod/lua_mods/prestige_gauntlet), [`hotseat_vs_rules`](https://github.com/bobloy/ModTheMew/tree/main/mod/lua_mods/hotseat_vs_rules), [`tournament_arena`](https://github.com/bobloy/ModTheMew/tree/main/mod/lua_mods/tournament_arena), [`raid_events`](https://github.com/bobloy/ModTheMew/tree/main/mod/lua_mods/raid_events), [`coop_campaign`](https://github.com/bobloy/ModTheMew/tree/main/mod/lua_mods/coop_campaign), [`vs_roster_api`](https://github.com/bobloy/ModTheMew/tree/main/mod/lua_mods/vs_roster_api)):** Complete catalog and integration guide in [Multiplayer & Mod Sync](guides/multiplayer_dev.md).
