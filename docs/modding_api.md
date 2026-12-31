# Mod Lifecycle & Storage

This guide covers how ModTheMew discovers, orders, isolates, hot-reloads, and persists packaged Lua mods. For a step-by-step walkthrough of creating a mod from scratch, start with [Your First Lua Mod](getting_started/first_mod.md).

## Discovery and Load Order

ModTheMew scans `<Mewgenics>\lua_mods\` at startup and on every reload:

1. **Packaged mods** (subfolders containing `mod.json`, `description.json`, or `modinfo.json`) load first in deterministic topological order based on two manifest fields:
   - `dependencies`: Hard prerequisites. If a dependency is missing, disabled, or part of a cycle, the dependent mod is cleanly skipped and its reason is reported in `mew.mods.list()`.
   - `loadAfter`: Soft ordering hints. Your mod loads after listed mods when they are enabled, and still runs normally if they are absent.
2. **Loose `.lua` scripts** placed directly inside `lua_mods\` load after all packaged mods.

```lua
-- Inspect discovered packages and their load status
for _, info in ipairs(mew.mods.list()) do
    mew.log(string.format("%s v%s [%s] %s",
        info.id, info.version, info.status, info.detail))
end
```

## Hot-Reload Lifecycle

ModTheMew watches `<Mewgenics>\lua_mods\` for edits to `.lua` and `.json` files:

- When you save a file, ModTheMew tears down existing Lua hook subscriptions, timers, custom buttons, native SWF UI panels/scenes (`mew.ui.swf.*` / `mew.ui.panel.*`), and hotkeys, then reloads all enabled mods cleanly on the main game thread (debounced at 1.5 seconds between reloads).
- Writes made by your mod through `mod.config` automatically suppress watcher bounce so saving settings never triggers an unintended reload loop.
- You can trigger a reload manually anytime via **`F8` -> Reload Mods** or by calling `mew.mods.reload()`.

!!! tip "Keep reload behavior clean"
    Prefer `mod.prefix` and `mod.postfix` over global hook helpers so your subscriptions are tagged with `mod.id` and cleaned up cleanly on every reload.

## Per-Mod Isolation (`mod`) and Shared APIs

Each packaged mod executes in its own isolated environment table (`__index = _G`). Variables declared in one mod never leak into another mod, while `mew` and your mod's `mod` context remain available:

- **Metadata:** `mod.id`, `mod.title`, `mod.version`, `mod.author`, `mod.dir`
- **Logging:** `mod.log(msg)` prefixes messages with `[Mod:<id>]` in `modthemew.log` and the `F8` HUD.
- **Modular files:** `mod.include("helpers/scoring.lua")` executes another Lua file relative to `mod.dir` inside the same mod environment (sandboxed against `..` path traversal).
- **Cross-mod APIs:** Publish a Lua table with `mod.registerApi("my_api", tbl)` and consume APIs from other mods via `mew.api.get("my_api")` (list all registered APIs with `mew.api.list()`).

## Persistent Settings vs. Mod Data (`mod.config` and `mod.storage`)

Both stores save JSON files cleanly to disk without touching Mewgenics `.sav` files:

| Store | File Path | Purpose |
|---|---|---|
| `mod.config` | `lua_mods/<id>/config.json` | User-editable settings (toggles, multipliers, hotkeys). Call `mod.config.defaults({...})` at startup so missing keys are populated without overwriting user edits. |
| `mod.storage` | `mod_storage/<id>.json` | Save-isolated mod data (progression, history, counters) that persists across mod updates. |

Both support direct key access (`mod.config.tier = 2`) and explicit methods (`get`, `set`, `has`, `delete`, `defaults`, `all`, `save`, `reload`, `clear`, `path`).

```lua
mod.config.defaults({ enabled = true, bonusGold = 10 })

local runs = mod.storage.get("completedRuns", 0) + 1
mod.storage.set("completedRuns", runs)
```

## Related Reference Pages

- [Events & Hooks](guides/event_bus.md)
- [Core, Mods, Storage & Resolver API](api/core_and_mods.md)
- [Lua API Reference Overview](api/index.md)
- [Copy-Paste Recipes](api/recipes.md)
