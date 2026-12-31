# ModTheMew

Hot-reload Lua and C-ABI v3 modding framework for [Mewgenics](https://store.steampowered.com/app/2459200/Mewgenics/) (`v1.0`, `v1.1`, and `v1.2` beta "Butch Jobs").

[Documentation](https://modthemew-docs.pages.dev) | [API Reference](https://modthemew-docs.pages.dev/api/) | [GitHub Releases](https://github.com/bobloy/ModTheMew/releases) | [MIT License](LICENSE)

## What's included

- **Dual `v1.1` + `v1.2` beta ("Butch Jobs") support:** One Windows x64 binary build runs across Mewgenics `v1.0`, `v1.1`, and `v1.2` beta using 143 self-healing engine targets, runtime MSVC RTTI Component TypeID lookup, automatic dual struct offsets (including `v1.2`'s `butchstorage` inventory bucket and Butch quest GON tables), and official `modinfo.gon` (`requires_version [1.0 1.1 1.2]`).
- **Lua modding SDK (`mew.*`):** 61 EventBus hooks, native Flash/SWF player UI (`mew.ui.swf.*`), live combat, House, inventory, shop, level-up, UI, timer, hotkey, audio, and custom-class APIs (supporting all 14 vanilla classes plus external `.gon` and Lua classes), hot-reloadable `lua_mods/` packages, and VS Code LuaLS autocomplete ([`docs/lua_types/mew.lua`](docs/lua_types/mew.lua)).
- **Native C-ABI v3 plugin host:** 79 exported C-ABI symbols in `ModTheMewBoot.dll` (`include/modthemew_api.h`, buildable C and C# examples in [`samples/`](samples/)) with symbol resolution, hook chaining, EventBus subscriptions, main-thread ticks, native SWF UI panels/confirm prompts, menu actions, and core services.
- **Companion multiplayer plugin:** Online VS, Co-op, Tournaments, Shared-HP Raids, and Prestige Gauntlet ship separately in **`ModTheMew-MP`** (`ModTheMewMP.dll` + matchmaker relay) built on ModTheMew's C-ABI v3 host.

## Getting started

1. Download [`ModTheMew-v0.11.0-mewtator.zip`](https://github.com/bobloy/ModTheMew/releases/latest/download/ModTheMew-v0.11.0-mewtator.zip).
2. Install [Mewtator v1.1+](https://www.nexusmods.com/mewgenics/mods/1) (and [Mewjector v3.5+](https://www.nexusmods.com/mewgenics/mods/218) on Mewgenics `v1.0`/`v1.1`). On Mewgenics `v1.2` beta ("Butch Jobs"), you can also launch directly without `version.dll` using native `-loaddlls <count> <dll>` and safe beta save isolation:

   ```text
   -savefilename v12test -loaddlls 1 "mods/ModTheMew/mods/ModTheMewBoot.dll"
   ```

   Mewgenics `v1.2+` validates `modinfo.gon` (`requires_version [1.0 1.1 1.2]`) in the DLL's parent or grandparent folder and shows a mandatory startup `"WARNING"` Yes/No confirmation modal before loading native DLLs.
3. Import the ZIP into Mewtator and enable **ModTheMew** (or extract `ModTheMew/` into `<Mewgenics>\mods\ModTheMew\` for manual `v1.2+` `-loaddlls`).
4. Launch the game and press **`F8`** to open the Lua Console HUD and Script Editor.

Full setup instructions (Mewtator, manual Mewjector on `v1.0`/`v1.1`, and `v1.2+` `-loaddlls` + `-savefilename`) are in the [Installation Guide](https://modthemew-docs.pages.dev/getting_started/installation/).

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

See [Your First Lua Mod](https://modthemew-docs.pages.dev/getting_started/first_mod/) and the [API Reference](https://modthemew-docs.pages.dev/api/) for guides, custom classes, and bundled examples (`combat_logger`, `difficulty_rework_demo`, `custom_class_chronomancer`).

## Layout

| Directory | Purpose |
|-----------|---------|
| `src/` | Native C boot shim (`ModTheMewBoot.dll`) and NativeAOT C# core (`ModTheMew.dll`) |
| `include/` | Public C/C++ native plugin header (`modthemew_api.h`, ABI v3) |
| `mod/` | Mod manifests (`description.json`, `modinfo.gon`) and bundled `lua_mods/` |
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
```

## License

MIT — see [LICENSE](LICENSE). All release binaries are built directly from this repository.
