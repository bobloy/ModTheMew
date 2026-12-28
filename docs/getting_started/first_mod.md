# Your First Lua Mod

This tutorial walks through creating a packaged ModTheMew Lua mod from scratch: setting up the folder manifest, enabling VS Code autocomplete, writing a first 5-line hook, expanding it with a hotkey and persistent settings, hot-reloading live changes, and sharing an API with other mods.

## 1. Create the Mod Folder and Manifest

Every packaged Lua mod lives in its own folder under `<Mewgenics>\lua_mods\<mod_id>\`. Create a new folder named `arena_warden`:

```text
<Mewgenics>/
└── lua_mods/
    └── arena_warden/
        ├── mod.json
        └── init.lua
```

Add `mod.json` to declare your mod's metadata, entry script, and load-order rules:

```json
{
  "id": "arena_warden",
  "title": "Arena Warden",
  "version": "0.1.0",
  "author": "YourName",
  "description": "Grants opening turn shields, waives chain costs, and adds a status hotkey.",
  "entry": "init.lua",
  "dependencies": [],
  "loadAfter": [],
  "enabled": true
}
```

| Field | Required | Notes |
|---|---|---|
| `id` | Yes | Unique lowercase identifier (`a-z`, `0-9`, `_`, `-`). Must match the folder name. |
| `title`, `author`, `description` | Yes | Displayed in the `F8` HUD and `mew.mods.list()`. |
| `version` | Yes | SemVer string such as `"0.1.0"`. |
| `entry` | Yes | Entry Lua file relative to the mod folder (usually `"init.lua"`). |
| `dependencies` | No | Hard prerequisites. Your mod loads after them and is skipped if any are missing or disabled. |
| `loadAfter` | No | Soft ordering hints. Your mod loads after listed mods if present, and still runs if absent. |
| `enabled` | No | Defaults to `true`. Set to `false` to disable the package without deleting it. |

See [Mod Lifecycle & Storage](../modding_api.md) for load-order resolution and error handling details.

## 2. Enable VS Code Autocomplete (LuaLS)

The ModTheMew release archive includes full EmmyLua type definitions at [`docs/lua_types/mew.lua`](https://github.com/bobloy/ModTheMew/blob/main/docs/lua_types/mew.lua) covering every `mew.*` namespace, `mod.*` helper, and event payload.

1. Install the **Lua** (`sumneko.lua`) extension in VS Code.
2. Create a `.luarc.json` file in your mod folder pointing `workspace.library` at the `docs/lua_types` folder from your extracted ModTheMew download (or download [`mew.lua`](https://github.com/bobloy/ModTheMew/blob/main/docs/lua_types/mew.lua) directly from GitHub into a local `lua_types/` folder):

```json
{
  "$schema": "https://raw.githubusercontent.com/LuaLS/vscode-lua/master/setting/schema.json",
  "runtime.version": "Lua 5.2",
  "workspace.library": ["C:/path/to/ModTheMew/docs/lua_types"],
  "diagnostics.globals": ["mew", "mod"]
}
```

!!! tip "Lua 5.2 runtime"
    Keep `"runtime.version": "Lua 5.2"` in `.luarc.json` so LuaLS matches ModTheMew's embedded Lua 5.2 runtime.

## 3. Built-In Globals: `mew` and `mod`

Every packaged mod runs in its own isolated scope (see [Mod Lifecycle & Storage](../modding_api.md)), with two built-in globals always available:

- **`mew`**: Engine APIs (`mew.combat`, `mew.hooks`, `mew.house`, `mew.ui`, `mew.timers`, `mew.input`, `mew.classes`, `mew.net`, and more).
- **`mod`**: Helpers scoped to your mod:
  - Metadata: `mod.id`, `mod.title`, `mod.version`, `mod.author`, `mod.dir`
  - Logging and includes: `mod.log(msg)` (prefixes with `[Mod:<id>]`) and `mod.include("helpers.lua")`
  - Scoped hooks: `mod.prefix(eventName, fn [, priority])` and `mod.postfix(eventName, fn [, priority])` (automatically cleaned up on hot-reload)
  - Persistent stores: `mod.config` and `mod.storage`
  - Cross-mod interop: `mod.registerApi(apiName, tbl)`

## 4. Write Your First Hook

Start with a 5-line `init.lua` to confirm your mod loads and responds to combat turns:

```lua
mod.postfix("combat.beginTurn", function(ctx)
    if ctx.isPlayer then
        mod.log(ctx.actor .. " started a turn with " .. ctx.hp .. " HP!")
    end
end)
```

Launch Mewgenics, press **`F8`** to open the ModTheMew Console HUD, and start a fight. You should see your log line every time a player cat begins its turn.

### Expand `init.lua` into a Full Mod

Now replace `init.lua` with a complete `arena_warden` mod that adds opening shields, waives costs on chained abilities, and binds a status hotkey:

```lua
-- Seed user-configurable defaults without overwriting saved edits
mod.config.defaults({
    bonusShield = 1,
    waiveChainCost = true,
})

-- 1. Postfix hook: grant a shield to player cats when their turn starts
mod.postfix("combat.beginTurn", function(ctx)
    if not ctx.isPlayer then return end

    local bonus = tonumber(mod.config.get("bonusShield", 1)) or 1
    if bonus > 0 then
        local current = mew.combat.shield(ctx.charPtr) or 0
        mew.combat.setShield(ctx.charPtr, current + bonus)
    end

    local pos = mew.combat.tile(ctx.charPtr)
    local tileText = pos and string.format("(%d,%d)", pos.x, pos.y) or "(?)"
    mod.log(string.format("%s started turn at %s with HP %d/%d",
        ctx.actor, tileText, ctx.hp, ctx.maxHp))
end, 100)

-- 2. Prefix hook: waive action cost for chained abilities
mod.prefix("combat.enqueueAction", function(ctx)
    if mod.config.get("waiveChainCost", true) and ctx.isChain then
        ctx.noCost = true
        mod.log("Waived cost for chained ability by " .. ctx.actor)
    end
end, 50)

-- 3. Global hotkey with a timed HUD toast
mew.input.onKey("Ctrl+Shift+M", function()
    local day = mew.world.currentDay()
    local shield = mod.config.get("bonusShield", 1)
    mew.ui.toast(string.format("Arena Warden active (Day %d, +%d shield)", day, shield), 3000)
end)

mod.log("Loaded " .. mod.title .. " v" .. mod.version)
```

## 5. Hot-Reload Live and Test in the F8 Script Editor

You do not need to restart Mewgenics while iterating on Lua mods:

1. Save `init.lua` while the game is running. ModTheMew watches `lua_mods/` and hot-reloads all Lua mods safely on the main thread (debounced at 1.5 seconds between reloads). You can also click **Reload Mods** in the `F8` HUD or call `mew.mods.reload()`.
2. Click **Script...** inside the `F8` HUD (or call `mew.ui.scriptShow()`) to open the resizable **Multi-Line Lua Script Editor**.
3. Run one-off test snippets live with **`Ctrl+Enter`**:

```lua
-- Inspect the active fighter's stats, abilities, and statuses live
local info = mew.combat.inspect()
if info then
    mew.log(string.format("%s HP=%d/%d Shield=%d Abilities=%d",
        info.name, info.hp, info.maxHp, info.shield or 0, #(info.abilities or {})))
end
```

!!! tip "Built-in Script Editor presets"
    The Script Editor includes ready-to-run presets (such as *Inspect Active Fighter*, *Dump Active Passives*, and *Damage +10 Hook*) for quick experimentation during combat.

## 6. Store Settings vs. Runtime Data (`mod.config` vs. `mod.storage`)

Both `mod.config` and `mod.storage` save JSON files automatically and never touch your `.sav` files, but they serve different purposes:

| Store | File Path on Disk | Intended Use |
|---|---|---|
| `mod.config` | `lua_mods/<id>/config.json` | User-editable settings (toggles, hotkeys, multipliers). |
| `mod.storage` | `mod_storage/<id>.json` | Persistent progression, match history, and runtime state that survives mod updates. |

Both stores support direct indexing and explicit methods:

```lua
-- Direct key access
mod.config.bonusShield = 2
local shield = mod.config.bonusShield

-- Method style with safe defaults and nested tables
local turns = mod.storage.get("turnsProtected", 0) + 1
mod.storage.set("turnsProtected", turns)
mod.storage.set("lastSummary", { day = mew.world.currentDay(), count = turns })
```

See [Core, Mods, Storage & Resolver](../api/core_and_mods.md) for the complete `MewModStore` method list (`get`, `set`, `has`, `delete`, `defaults`, `all`, `save`, `reload`, `clear`, `path`).

## 7. Publish a Shared Cross-Mod API

When other mods need to query or control your mod, register a Lua table with `mod.registerApi`:

```lua
local api = {}

function api.getBonusShield()
    return tonumber(mod.config.get("bonusShield", 1)) or 1
end

function api.setBonusShield(amount)
    local clamped = math.max(0, math.floor(tonumber(amount) or 0))
    mod.config.set("bonusShield", clamped)
    return clamped
end

mod.registerApi("arena_warden", api)
```

Another mod can list `"loadAfter": ["arena_warden"]` (for optional integration) or `"dependencies": ["arena_warden"]` (for a hard requirement) in its `mod.json`, then call:

```lua
local warden = mew.api.get("arena_warden")
if warden then
    warden.setBonusShield(3)
end
```

## Next Steps

- Learn hook phases, priority bands, cancellation, and `ctx.isPreview` safety in [Events & Hooks](../guides/event_bus.md).
- Build difficulty reworks, shop discounts, and BreedControl utilities in [Gameplay & Difficulty Reworks](../guides/gameplay_reworks.md).
- Author scripted custom collars and GON patches in [Custom Classes & GON Data](../guides/custom_classes.md).
