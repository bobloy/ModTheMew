# ModTheMew

Hot-reload Lua and C-ABI modding framework with opt-in multiplayer modes for [Mewgenics](https://store.steampowered.com/app/2459200/Mewgenics/) (`v1.0`, `v1.1`, and `v1.2+`).

[Documentation](https://modthemew-docs.pages.dev) | [API Reference](https://modthemew-docs.pages.dev/api/) | [GitHub Releases](https://github.com/bobloy/ModTheMew/releases) | [MIT License](LICENSE)

## What's included

- **Lua modding SDK (`mew.*`):** 59 EventBus hooks, live combat/House/UI/custom-class APIs, hot-reloadable `lua_mods/` packages, and VS Code LuaLS autocomplete ([`docs/lua_types/mew.lua`](docs/lua_types/mew.lua)).
- **Native plugin ABI:** C, C++, and NativeAOT C# plugin host (`include/modthemew_api.h`, sample projects in [`samples/`](samples/)).
- **Opt-in multiplayer suite:** Retired-Cat Prestige Gauntlet, symmetric `.lvl` VS arenas, spectator tournaments, shared-HP raids, and 2–4 player Co-op over `https://mp.mewvoice.com` (self-hostable via [`server/matchmaker/`](server/matchmaker/)).

## Getting started

1. Download [`ModTheMew-v0.11.0-mewtator.zip`](https://github.com/bobloy/ModTheMew/releases/latest/download/ModTheMew-v0.11.0-mewtator.zip).
2. Install [Mewtator v1.1+](https://www.nexusmods.com/mewgenics/mods/1) (and [Mewjector v3.5+](https://www.nexusmods.com/mewgenics/mods/218) on Mewgenics `v1.0`/`v1.1`; Mewgenics `v1.2+` also supports native `-loaddll`).
3. Import the ZIP into Mewtator and enable **ModTheMew**.
4. Launch the game and click **`GAUNTLET / MP`** in the House or **`VERSUS / CO-OP`** on the Title Screen, or press **`F8`** (Lua Console & Script Editor) / **`F9`** (VS Lobby).

Full setup instructions (manual Mewjector and `v1.2+` `-loaddll`) are in the [Installation Guide](https://modthemew-docs.pages.dev/getting_started/installation/).

## Example Lua mod

Drop `mod.json` and `init.lua` into `<Mewgenics>\lua_mods\my_mod\` — edits hot-reload automatically while the game is running:

```lua
mod.prefix("combat.receiveDamage", function(ctx)
    if not ctx.isPreview and ctx.backstab then
        ctx.damage = ctx.damage + 3
    end
end, 80)

mew.input.onKey("Ctrl+Shift+M", function()
    mew.ui.toast("Day " .. tostring(mew.world.currentDay()), 2500)
end)
```

See [Your First Lua Mod](https://modthemew-docs.pages.dev/getting_started/first_mod/) and the [API Reference](https://modthemew-docs.pages.dev/api/) for guides, custom classes, and bundled examples (`difficulty_rework_demo`, `custom_class_chronomancer`).

## Layout

| Directory | Purpose |
|-----------|---------|
| `src/` | Native C boot shim (`ModTheMewBoot.dll`) and NativeAOT C# core (`ModTheMew.dll`) |
| `include/` | Public C/C++ native plugin header (`modthemew_api.h`) |
| `mod/` | Mod manifests (`description.json`, `modinfo.gon`), `.lvl` arenas, and bundled `lua_mods/` |
| `server/matchmaker/` | Cloudflare Workers + Durable Objects WebSocket relay (`local_relay.mjs` for local dev) |
| `samples/` | Buildable C and NativeAOT C# native plugin samples |
| `docs/` | MkDocs documentation source and `lua_types/mew.lua` EmmyLua definitions |
| `tools/` & `tests/` | Packaging, binary verification, API doc generator, and offline test suite |

## Development

```bash
# Build native boot shim + NativeAOT C# core (without touching Steam install)
cmd /c "cd /d src && deploy.bat --build-only"

# Run offline tests, API doc check, and release archive verification
python tests/run_tests.py
python tools/generate_api_docs.py --check
python tools/package_release.py --verify

# Run local matchmaker relay & worker tests
cd server/matchmaker && npm test
```

## License

MIT — see [LICENSE](LICENSE). All release binaries are built directly from this repository.
