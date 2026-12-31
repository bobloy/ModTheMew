# Copy-Paste Lua Mod Recipes

This cookbook collects ready-to-paste examples for common Mewgenics mods. Drop any snippet into `lua_mods/<your_mod>/init.lua` and save to hot-reload immediately. If you have not created a `mod.json` folder yet, start with [Your First Lua Mod](../getting_started/first_mod.md).

<div class="api-jump-list"><a href="#1-difficulty-ng-rework">1. Difficulty / NG+ Rework</a><a href="#2-custom-class-with-gon-and-class-hooks">2. Custom Class</a><a href="#3-discount-house-shop-items">3. Shop Discounts</a><a href="#4-breedcontrol-cattery-filter">4. BreedControl Filter</a><a href="#5-menu-button-hotkey-timer-and-combat-speed">5. Menu Button, Hotkey &amp; Speed</a><a href="#6-cheat-death-passive">6. Cheat-Death Passive</a><a href="#7-native-flashswf-ui-panel-and-confirm-dialog">7. Native Flash/SWF UI Panel</a></div>

## 1. Difficulty / NG+ Rework

Swap weak enemies into tougher variants, scale spawned enemy HP and shields, apply statuses, and grant bonus level-up rerolls in pure Lua (see [Gameplay & Difficulty Reworks](../guides/gameplay_reworks.md) for the full walkthrough):

- Hooks used: [`combat.spawnDef`](events.md#event-combat-spawndef), [`combat.spawnCharacter`](events.md#event-combat-spawncharacter), [`levelUp.generateOptions`](events.md#event-levelup-generateoptions)
- Functions used: [`mew.combat.get`](combat.md#mew-combat-get), [`mew.combat.setMaxHp`](combat.md#mew-combat-setmaxhp), [`mew.combat.setHp`](combat.md#mew-combat-sethp), [`mew.combat.setShield`](combat.md#mew-combat-setshield), [`mew.combat.applyStatus`](combat.md#mew-combat-applystatus)

```lua
local TIER = 2

-- Swap enemy GON definitions before the unit is created
mod.prefix("combat.spawnDef", function(ctx)
    if ctx.defName == "Rat" then
        ctx.defName = "BigRat"
    elseif ctx.defName == "Kitten" and TIER >= 3 then
        ctx.defName = "AlleyCat"
    end
end)

-- Scale spawned enemies and add Shields / Thorns
mod.postfix("combat.spawnCharacter", function(ctx)
    if not ctx.spawnedPtr or ctx.spawnedPtr == "0x0" then return end
    local f = mew.combat.get(ctx.spawnedPtr)
    if not f or f.isPlayer or not f.isEnemy then return end

    local newMax = math.floor(f.maxHp * (1 + 0.25 * TIER))
    mew.combat.setMaxHp(ctx.spawnedPtr, newMax)
    mew.combat.setHp(ctx.spawnedPtr, newMax)
    mew.combat.setShield(ctx.spawnedPtr, (mew.combat.shield(ctx.spawnedPtr) or 0) + 2 * TIER)
    mew.combat.applyStatus(ctx.spawnedPtr, "Thorns", TIER)
end)

-- Grant +1 bonus level-up reroll on initial level-up roll
mod.prefix("levelUp.generateOptions", function(ctx)
    if not ctx.isReroll then
        ctx.rerolls = (ctx.rerolls or 0) + 1
    end
end)
```

!!! tip "Persist Player Settings"
    Store `TIER` inside [`mod.config`](core_and_mods.md#mod-store) with `mod.config.defaults({ tier = 2 })` so players can edit `config.json` without modifying your script.

## 2. Custom Class with GON and Class Hooks

Declare custom GON data and class-scoped combat hooks in a single [`mew.classes.register`](classes_and_gon.md#mew-classes-register) call (see [Custom Classes & GON Data](../guides/custom_classes.md)):

- Functions used: [`mew.classes.register`](classes_and_gon.md#mew-classes-register), [`mew.combat.mana`](combat.md#mew-combat-mana), [`mew.combat.setMana`](combat.md#mew-combat-setmana), [`mew.combat.applyStatus`](combat.md#mew-combat-applystatus)

```lua
mew.classes.register({
    id = "Chronomancer",
    displayName = "Chronomancer",
    gon = [[
        Chronomancer {
            meta { name "Chronomancer" description "Bends turn tempo." }
            graphics { palette 54 }
            attack_pool [ BasicMelee_Fighter ]
            ability_pool [ ChronoPulse ]
        }
    ]],
    hooks = {
        onBeginTurn = function(ctx)
            if not ctx.charPtr or ctx.charPtr == "0x0" then return end
            mew.combat.setMana(ctx.charPtr, (mew.combat.mana(ctx.charPtr) or 0) + 1)
        end,
        onCrit = function(ctx)
            if not ctx.targetPtr or ctx.targetPtr == "0x0" then return end
            mew.combat.applyStatus(ctx.targetPtr, "Slow", 1, ctx.sourcePtr)
        end,
    },
})
```

!!! tip "Augment Existing NexusMods Classes"
    You can attach the same `hooks` table onto any vanilla or third-party `.gon` class without overriding its GON definition by calling [`mew.classes.attachHooks`](classes_and_gon.md#mew-classes-attachhooks).

## 3. Discount House Shop Items

Modify live shop prices inside a [`shop.open`](events.md#event-shop-open) postfix handler:

```lua
mod.postfix("shop.open", function(ctx)
    if not ctx.isHouseShop or type(ctx.items) ~= "table" then return end
    for _, item in ipairs(ctx.items) do
        item.cost = math.max(1, math.floor(item.cost * 0.75))
    end
end)
```

!!! note "Direct Writeback"
    Writing `item.cost` or `item.stock` on any entry in `ctx.items` updates the live shop automatically after the postfix returns.

## 4. BreedControl Cattery Filter

Automatically protect inbred cats from breeding every House morning using [`house.beginDay`](events.md#event-house-beginday), [`mew.house.cats`](house_and_campaign.md#mew-house-cats), and [`mew.house.setNoBreed`](house_and_campaign.md#mew-house-setnobreed):

```lua
mod.postfix("house.beginDay", function()
    for _, cat in ipairs(mew.house.cats()) do
        if (cat.inbreeding or 0) > 0.25 and not cat.noBreed then
            mew.house.setNoBreed(cat.catId, true)
            mod.log("Protected inbred cat from breeding: " .. cat.name)
        end
    end
end)
```

## 5. Menu Button, Hotkey, Timer, and Combat Speed

Combine [`mew.ui.addButton`](ui_audio_input.md#mew-ui-addbutton), [`mew.audio.nextSong`](ui_audio_input.md#mew-audio-nextsong), [`mew.input.onKey`](ui_audio_input.md#mew-input-onkey), [`mew.combat.setCombatSpeed`](combat.md#mew-combat-setcombatspeed), [`mew.ui.toast`](ui_audio_input.md#mew-ui-toast), and [`mew.timers.after`](ui_audio_input.md#mew-timers-after):

```lua
-- Add a menu button directly onto the House screen
mew.ui.addButton("House", "RADIO NEXT", function()
    mew.audio.nextSong(0.5)
    mew.ui.toast("Skipped to next radio track!", 2500)
end)

-- Toggle 2.5x combat speed with Ctrl+Shift+S
local fast = false
mew.input.onKey("Ctrl+Shift+S", function()
    fast = not fast
    mew.combat.setCombatSpeed(fast and 2.5 or 1.0)
    mew.ui.toast(fast and "Combat Speed: 2.5x" or "Combat Speed: 1.0x", 2000)
end)

-- Run a delayed main-thread action safely
mew.timers.after(2000, function()
    mod.log("2 seconds elapsed on frame #" .. tostring(mew.timers.frameCount()))
end)
```

!!! tip "Automatic Hot-Reload Cleanup"
    Menu buttons, timers, hotkeys, and `mod.prefix`/`mod.postfix` hooks are torn down cleanly whenever Lua mods hot-reload, preventing duplicate handlers.

## 6. Cheat-Death Passive

Cancel lethal damage once per combat per player cat using [`combat.characterDie`](events.md#event-combat-characterdie) and reset tracking on [`combat.fightEnd`](events.md#event-combat-fightend):

```lua
local revivedThisFight = {}

mod.postfix("combat.fightEnd", function()
    revivedThisFight = {}
end)

mod.prefix("combat.characterDie", function(ctx)
    if ctx.isPlayer and not revivedThisFight[ctx.charPtr] then
        revivedThisFight[ctx.charPtr] = true
        ctx.reviveHp = 5
        ctx.cancel()
        mew.ui.toast(ctx.actor .. " defied death with 5 HP!")
    end
end)
```

## 7. Native Flash/SWF UI Panel and Confirm Dialog

Build player-facing panels, input forms, and native `YesNoPrompt` confirmation modals directly inside Mewgenics's Flash/SWF renderer using [`mew.ui.swf.upsertPanel`](ui_audio_input.md#mew-ui-swf-upsertpanel), [`mew.ui.swf.onPanelAction`](ui_audio_input.md#mew-ui-swf-onpanelaction), and [`mew.ui.swf.confirm`](ui_audio_input.md#mew-ui-swf-confirm):

```lua
local PANEL_ID = "my_mod_control_panel"

mew.ui.swf.onPanelAction(PANEL_ID, function(widgetId, payload)
    if widgetId == "btn_apply" or payload.submitted then
        local note = payload.note or ""
        mew.ui.swf.confirm("Apply note: " .. note .. "?", function()
            mew.ui.swf.toast("Saved: " .. note, 2500, 2)
            mew.ui.swf.hidePanel(PANEL_ID)
        end)
    elseif widgetId == "btn_close" then
        mew.ui.swf.hidePanel(PANEL_ID)
    end
end)

mew.input.onKey("Ctrl+Shift+U", function()
    if mew.ui.swf.isPanelVisible(PANEL_ID) then
        mew.ui.swf.hidePanel(PANEL_ID)
        return
    end
    mew.ui.swf.upsertPanel(PANEL_ID, {
        title = "Mod Controls",
        anchor = "bottom_right",
        theme = "dark",
        width = 400,
        closable = true,
        widgets = {
            { type = "text", id = "info", label = "Native Flash/SWF panel (no external window)." },
            { type = "input_text", id = "note", label = "Note", placeholder = "Type a note...", value = "" },
            {
                type = "row",
                children = {
                    { type = "button", id = "btn_apply", label = "Apply", accent = true },
                    { type = "button", id = "btn_close", label = "Close" },
                },
            },
        },
    })
end)
```
