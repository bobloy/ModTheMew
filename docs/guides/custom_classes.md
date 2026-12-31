# Custom Classes & GON Data

ModTheMew lets you define complete custom classes in Lua, attach scripted combat hooks to existing NexusMods `.gon` classes, and apply runtime `.gon` and `.swf` overrides without writing C++ DLLs.

## 1. Create a Class in Lua (`mew.classes.register`)

Call `mew.classes.register(spec)` to define a class collar, its abilities and passives in standard Mewgenics GON syntax, and class-scoped Lua combat hooks in one place. ModTheMew bundles a working opt-in example at `<Mewgenics>\lua_mods\custom_class_chronomancer\init.lua`.

```lua
local CLASS_GON = [[
Chronomancer {
    meta {
        name "Chronomancer"
        description "Manipulates turn tempo and echoes combat strikes."
    }
    graphics {
        palette 54
    }
    attack_pool [
        BasicMelee_Fighter
    ]
    ability_pool [
        ChronoPulse
    ]
    passive_pool [
        TimeEcho
    ]
}
]]

local ABILITIES_GON = [[
ChronoPulse {
    template spell
    meta {
        name "Chrono Pulse"
        desc "Deals temporal damage and echoes on consecutive turns."
    }
    cost {
        mana 4
        infinitesimal false
    }
    damage_instance {
        damage 5
        type spell
    }
}
]]

local PASSIVES_GON = [[
TimeEcho {
    meta {
        name "Time Echo"
        desc "Chronomancer attacks gain scripted Lua echo bonus damage."
    }
}
]]

local ok, result = mew.classes.register({
    id = "Chronomancer",
    displayName = "Chronomancer",
    baseClass = "Mage",
    author = mod.author,
    version = mod.version,
    gon = CLASS_GON,
    abilitiesGon = ABILITIES_GON,
    passivesGon = PASSIVES_GON,
    hooks = {
        onBeginTurn = function(ctx, fighter)
            mew.combat.setMana(ctx.charPtr, (mew.combat.mana(ctx.charPtr) or 0) + 1)
        end,
        onDealDamage = function(ctx, attacker, target)
            if ctx.isPreview then return end
            if (ctx.damage or 0) > 0 then
                ctx.damage = ctx.damage + 2
            end
        end,
        onReceiveDamage = function(ctx, target, attacker)
            if ctx.isPreview then return end
            if (ctx.damage or 0) > 0 and ctx.damage <= 1 then
                ctx.damage = 0
                ctx.blocked = true
            end
        end,
    },
})
```

### Supported Spec Fields and Hook Callbacks

`mew.classes.register(spec)` accepts optional GON snippets for every standard class table (`gon` / `classesGon`, `abilitiesGon`, `abilityPoolsGon`, `passivesGon`, `passivePoolsGon`, `itemsGon`, `tooltipsGon`) as well as `swf` (a string or array of SWF paths, including Mewgenics `v1.2` `"file.swf|ID"` unnamed movieclip extensions). Notice that class definitions use `description` inside `meta`, while abilities and passives use `desc`. For complete GON schema references, see [MewgenicsScriptResources](https://github.com/ombrellus/MewgenicsScriptResources) ([`classes_formatting.md`](https://github.com/ombrellus/MewgenicsScriptResources/blob/main/classes_formatting.md), [`ability_fields.md`](https://github.com/ombrellus/MewgenicsScriptResources/blob/main/ability_fields.md), and [`passive_formatting.md`](https://github.com/ombrellus/MewgenicsScriptResources/blob/main/passive_formatting.md)).

Class hooks inside `spec.hooks` run automatically only when a combatant wearing that collar is involved:

| Callback | Trigger | Arguments |
|---|---|---|
| `onBeginTurn` | Turn begins for this class | `(ctx, fighter)` |
| `onEndTurn` | Turn ends for this class | `(ctx, fighter)` |
| `onDealDamage` | Combatant of this class deals damage | `(ctx, attacker, target)` |
| `onReceiveDamage` | Combatant of this class receives damage | `(ctx, target, attacker)` |
| `onHeal` | Combatant of this class is healed | `(ctx, target, source)` |
| `onCrit` | Combatant of this class lands a critical hit | `(ctx, attacker, target)` |
| `onMiss` | Combatant of this class misses an attack | `(ctx, attacker, target)` |
| `onMove` | Combatant of this class moves tiles | `(ctx, fighter)` |
| `onFacingChanged` | Combatant of this class changes facing | `(ctx, fighter)` |
| `onSpawn` | Combatant of this class spawns | `(ctx, fighter)` |
| `onApplyStatus` | Status applied to this class | `(ctx, target)` |
| `onAbilityTrigger` | Combatant of this class triggers an ability | `(ctx, actor)` |
| `onCharacterDie` | Combatant of this class is about to die | `(ctx, fighter)` |

!!! warning "Always check `ctx.isPreview` in damage callbacks"
    Mewgenics evaluates speculative damage previews when the AI scores candidate moves. Check `if ctx.isPreview then return end` inside `onDealDamage` and `onReceiveDamage` so your counters, side effects, and damage adjustments only fire on real attacks.

!!! tip "Keep optional classes opt-in"
    Calling `mew.classes.register` moves the player out of the `"vanilla"` matchmaking pool while the class is active. For optional classes, default `active = false` in `mod.config`, register on activation, and remove cleanly with `mew.classes.unregister(classId)`.

View the full file on GitHub: [`mod/lua_mods/custom_class_chronomancer/init.lua`](https://github.com/bobloy/ModTheMew/blob/main/mod/lua_mods/custom_class_chronomancer/init.lua).

??? example "Full working source: `custom_class_chronomancer/init.lua`"
    ```lua
    --8<-- "mod/lua_mods/custom_class_chronomancer/init.lua"
    ```

## 2. Hook Existing NexusMods `.gon` Classes (`mew.classes.attachHooks`)

You do not need to recreate an existing `.gon` class in Lua to give it scripted mechanics. Use `mew.classes.attachHooks(classId, hooks [, priority])` to attach class-scoped Lua behavior onto any installed vanilla or external Mewtator `.gon` class (or `"*"` for all classes):

```lua
-- Enhance an already-installed external .gon class (for example "Tactician" or "Sanguinary")
local ok, subIds = mew.classes.attachHooks("Tactician", {
    onDealDamage = function(ctx, attacker, target)
        if ctx.isPreview then return end
        if ctx.backstab then
            ctx.damage = ctx.damage + 1
        end
    end,
    onCrit = function(ctx, attacker, target)
        mew.combat.applyStatus(ctx.targetPtr, "Slow", 1, ctx.sourcePtr)
    end,
}, 90)
```

ModTheMew returns the underlying EventBus subscription IDs so you can detach them later with `mew.hooks.off(id)`.

## 3. Runtime GON and SWF Overrides (`mew.gon.*` & `mew.assets.*`)

For mods that patch existing abilities, items, or passives without registering a whole class, use the runtime data APIs directly:

```lua
-- Append a new entry or patch an existing GON file
mew.gon.append("data/abilities/abilities.gon", [[
BonusSpark {
    template spell
    meta { name "Bonus Spark" desc "A quick static jolt." }
    cost { mana 2 }
    damage_instance { damage 3 type spell }
}
]])

mew.gon.patch("data/items/items.gon", [[
IronClaw {
    stats { str 2 }
}
]])

-- Apply queued snippets to live game tables immediately
local applied = mew.gon.applyLive()

-- Inspect any loaded GON tree as a Lua table
-- (on v1.2 beta "Butch Jobs", also supports `butch_quest_config` and `butch_quest_rewards`)
local clsTree = mew.gon.get("data/classes/classes.gon", 3)

-- Register a v1.2 unnamed movieclip SWF extension
mew.assets.appendSwf("my_mod_icons.swf|42")
```

!!! note "Mewgenics `v1.2` beta (`butch_quest_config` / `butch_quest_rewards`)"
    Mewgenics `v1.2` beta ("Butch Jobs") preserves all 14 vanilla base classes and existing `SpawnDatabase` GON tables while appending `butch_quest_config` and `butch_quest_rewards`. Both new tables are automatically indexed by `mew.gon.get(...)` and live GON patching when running on `v1.2+`.

## 4. External Mod Compatibility & Cat Validation

External `.gon` and `.swf` custom classes installed through Mewtator, `-modpaths`, `Scratchpost`, or official DLC work automatically with zero Lua rewrite. ModTheMew discovers them live at startup and exposes validation helpers consumed by mods and companion plugins such as `ModTheMew-MP`:

- **Content fingerprint (`contentHash`):** Players running only base classes receive `"vanilla"`. Players with one or more external `.gon` or Lua custom classes receive a deterministic `"modded:<hash>"` fingerprint that companion multiplayer plugins use to keep vanilla and modded sessions isolated.
- **Pre-spawn cat validation (`validateCat`):** Before spawning any serialized cat blob, call `mew.classes.validateCat` to verify whether its collar, abilities, passives, and items are installed locally:

```lua
local scan = mew.classes.scan()
mod.log(string.format("Pool: %s (%d vanilla, %d custom)",
    scan.contentHash, scan.vanillaCount, scan.customCount))

local report = mew.classes.validateCat(catIdOrBlobHex)
if not report.compatible then
    mod.log("Incompatible remote cat: " .. report.summary)
end

-- Switch from default "warn" (logs + emits classes.missingModDetected)
-- to "strict" to block unsafe remote spawns automatically:
mew.classes.setMissingPolicy("strict")
```

## Related Reference Pages

- [Custom Classes, GON & SWF API](../api/classes_and_gon.md)
- [Community Mod Compatibility](../community_mod_compat.md)
- [Events & Hooks](event_bus.md)
