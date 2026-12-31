# Gameplay & Difficulty Reworks

ModTheMew provides direct Lua APIs for combat spawning, stats, shields, statuses, level-up options, shops, House economy, cattery breeding flags, menu buttons, timers, and combat speed. Complete gameplay overhauls can be written in hot-reloadable Lua without compiling C++ DLLs.

## 1. Building a Pure-Lua Difficulty / NG+ Rework

ModTheMew bundles a working 5-tier Difficulty / NG+ Rework at `<Mewgenics>\lua_mods\difficulty_rework_demo\init.lua` (202 lines, inactive by default so vanilla gameplay and multiplayer pools stay untouched until enabled). Below are self-contained examples of each technique it uses, followed by the full synced source.

### Swapping Enemy Definitions Before Spawn (`combat.spawnDef`)

`combat.spawnDef` fires right before a character spawns. Rewriting `ctx.defName` in a prefix hook swaps the spawned enemy cleanly without leaving orphan units behind:

```lua
local TIER = 2
local variantSwaps = {
    Rat    = { target = "BigRat",   minTier = 2 },
    Maggot = { target = "Fly",      minTier = 2 },
    Kitten = { target = "AlleyCat", minTier = 3 },
}

mod.prefix("combat.spawnDef", function(ctx)
    local def = tostring(ctx.defName or "")
    if def == "" or def == "PlayerCat" then return end

    local rule = variantSwaps[def]
    if rule and TIER >= rule.minTier then
        ctx.defName = rule.target
        mod.log(string.format("Tier %d swapped '%s' -> '%s'", TIER, def, rule.target))
    end
end, 80)
```

!!! warning "Never rewrite `PlayerCat`"
    Always guard `combat.spawnDef` against `ctx.defName == "PlayerCat"` (and empty strings) so player cats spawn normally.

### Scaling Spawned Enemies (`combat.spawnCharacter`)

Once an enemy exists on the board, a `combat.spawnCharacter` postfix hook lets you inspect it via `mew.combat.get(ctx.spawnedPtr)` and scale its HP, shields, and starting statuses:

```lua
local TIER = 3
local HP_PCT_PER_TIER = 20
local SHIELD_PER_TIER = 2

mod.postfix("combat.spawnCharacter", function(ctx)
    -- Leave companion ModTheMew-MP VS Arena matches untouched when installed
    if mew.vs and mew.vs.state and mew.vs.state().active then return end

    local ptr = ctx.spawnedPtr
    if not ptr or ptr == "" or ptr == "0x0" then return end

    local fighter = mew.combat.get(ptr)
    if not fighter or fighter.isPlayer or not fighter.isEnemy then return end

    local newMax = math.max(fighter.maxHp, math.floor(fighter.maxHp * (100 + TIER * HP_PCT_PER_TIER) / 100))
    if newMax > fighter.maxHp then
        mew.combat.setMaxHp(ptr, newMax)
        mew.combat.setHp(ptr, newMax)
    end

    local curShield = mew.combat.shield(ptr) or 0
    mew.combat.setShield(ptr, curShield + TIER * SHIELD_PER_TIER)

    if TIER >= 3 then
        mew.combat.applyStatus(ptr, "Thorns", TIER - 2)
    end
end, 80)
```

You can combine `applyStatus` with `mew.combat.addPassive`, `mew.combat.addGlobalPassive`, `mew.combat.addAbility`, `mew.combat.setMana`, `mew.combat.setDivineShield`, `mew.combat.spawnUnit`, and `mew.combat.spawnTile` to create custom elites, hazards, or boss modifiers. For valid GON enemy, ability, passive, and status names, see the community [MewgenicsScriptResources](https://github.com/ombrellus/MewgenicsScriptResources) reference.

### Rewarding Higher Tiers (`levelUp.generateOptions`)

Compensate players for tougher encounters by adding extra level-up rerolls in a `levelUp.generateOptions` prefix hook:

```lua
local BONUS_REROLLS = 1

mod.prefix("levelUp.generateOptions", function(ctx)
    if ctx.isReroll then return end
    ctx.rerolls = (tonumber(ctx.rerolls) or 0) + BONUS_REROLLS
end, 80)
```

### Live Hotkey Cycling and Toast Feedback

Bind a global hotkey with `mew.input.onKey` so players can toggle difficulty tiers mid-session and see immediate feedback via `mew.ui.toast`:

```lua
local tier = 0 -- 0 = off, 1..5 = active tier

mew.input.onKey("Ctrl+Shift+D", function()
    tier = (tier + 1) % 6
    if tier == 0 then
        mew.ui.toast("Difficulty Rework DISABLED (Vanilla)", 2500, 0)
    else
        mew.ui.toast(string.format("Difficulty Rework -> Tier %d", tier), 2500, 3)
    end
end)
```

View the full file on GitHub: [`mod/lua_mods/difficulty_rework_demo/init.lua`](https://github.com/bobloy/ModTheMew/blob/main/mod/lua_mods/difficulty_rework_demo/init.lua).

??? example "Full working source: `difficulty_rework_demo/init.lua`"
    ```lua
    --8<-- "mod/lua_mods/difficulty_rework_demo/init.lua"
    ```

## 2. Shop Economy Tuning (`shop.open` and `shop.buyItem`)

ModTheMew exposes two hooks for adjusting shop inventory and prices:

- **`shop.open` (postfix):** Inspect and mutate `ctx.items[i].cost` and `ctx.items[i].stock` when a shop opens. Changes update the live shop display immediately.
- **`shop.buyItem` (prefix):** Adjust final `ctx.cost` or cancel a purchase (`ctx.cancel()`).

```lua
-- Apply a 25% discount and extra stock to House shops
mod.postfix("shop.open", function(ctx)
    if not ctx.isHouseShop or type(ctx.items) ~= "table" then return end
    for _, item in ipairs(ctx.items) do
        item.cost = math.max(1, math.floor(item.cost * 0.75))
        if item.stock and item.stock > 0 then
            item.stock = item.stock + 1
        end
    end
end)
```

## 3. Pure-Lua BreedControl and House Economy (`mew.house.*`)

The `mew.house` namespace provides read/write access to live House resources and cattery breeding traits:

- **Cattery inspection (`mew.house.cats()`):** Returns live cats with `catId`, `name`, `noBreed`, `fertility`, `inbreeding`, `libido`, `sexuality`, `aggression`, stats, and abilities.
- **Breeding lock (`mew.house.setNoBreed(catId, blocked)`):** Toggles the cat's no-breed flag on any living House cat.
- **Economy (`mew.house.gold`, `setGold`, `addGold`, `food`, `setFood`, `addFood`, `blankCollars`, `setBlankCollars`, `storageUpgrades`):** Updates both live values and the House HUD counters.

```lua
-- Automatically block breeding for cats above a 0.25 inbreeding threshold each morning
mod.postfix("house.beginDay", function()
    if not mew.house.isAvailable() then return end

    local blockedCount = 0
    for _, cat in ipairs(mew.house.cats()) do
        if not cat.isDead and (cat.inbreeding or 0) > 0.25 and not cat.noBreed then
            local ok = mew.house.setNoBreed(cat.catId, true)
            if ok then
                blockedCount = blockedCount + 1
            end
        end
    end

    if blockedCount > 0 then
        mew.ui.toast("BreedControl protected " .. blockedCount .. " cat(s)", 3000)
    end
end)
```

!!! note "Check `mew.house.isAvailable()` first"
    House inventory is only live once a campaign save has loaded into the House. Guard House mutations with `mew.house.isAvailable()` (or run them inside `house.beginDay` or `ui.sceneChanged` when `ctx.sceneName == "House"`).

## 4. Menu Buttons, Confirmation Prompts, and Audio/Text Hooks

You can add native buttons directly to `"MainMenu"`, `"House"`, or `"PauseMenu"` with `mew.ui.addButton`. Added buttons inherit the game's hover animations and click sounds.

```lua
-- Add a House button that skips to the next radio track
mew.ui.addButton("House", "NEXT TRACK", function()
    mew.audio.nextSong(0.5)
    mew.ui.toast("Skipped to next radio song", 2500)
end)

-- Add a House button with a non-blocking Yes/No confirmation prompt
mew.ui.addButton("House", "DONATE 50G", function()
    mew.ui.confirm("Charity Donation", "Spend 50 gold for +20 food?", function()
        if mew.house.gold() >= 50 then
            mew.house.addGold(-50)
            mew.house.addFood(20)
            mew.ui.toast("Converted 50 gold into 20 food!", 3000)
        else
            mew.ui.toast("Not enough gold.", 2500, 2)
        end
    end)
end)
```

You can also override UI text strings dynamically with `mew.text.set(key, value)` and `mew.text.patch(tbl)`, and react to language switches via `text.languageChanged`.

## 5. Safe Main-Thread Timers and Combat Speed+

All callbacks registered with `mew.timers` execute on the main game thread:

- `mew.timers.after(delayMs, fn)`: run once after a delay.
- `mew.timers.every(intervalMs, fn)`: run repeatedly (minimum 16 ms).
- `mew.timers.nextTick(fn)`: defer work to the very next game frame.
- `mew.timers.cancel(timerId)`: stop a scheduled timer.

Paired with `mew.combat.setCombatSpeed` (clamped `0.1..16.0`, also available as `mew.vfx.setCombatSpeed`), you can implement a Combat Speed+ hotkey in a few lines:

```lua
local speeds = { 1.0, 2.0, 3.5 }
local idx = 1

mew.input.onKey("Ctrl+Shift+S", function()
    idx = (idx % #speeds) + 1
    local mult = speeds[idx]
    mew.combat.setCombatSpeed(mult)
    mew.ui.toast(string.format("Combat Speed: %.1fx", mult), 2000)
end)

-- Clear lingering status VFX 1 second after combat ends
mod.postfix("combat.fightEnd", function()
    mew.timers.after(1000, function()
        mew.vfx.clearEffects()
    end)
end)
```

## Related Reference Pages

- [Combat API](../api/combat.md)
- [House, Cattery & Campaign API](../api/house_and_campaign.md)
- [UI, Audio, VFX, Timers & Input API](../api/ui_audio_input.md)
- [EventBus Hook Reference](../api/events.md)
- [Copy-Paste Recipes](../api/recipes.md)
