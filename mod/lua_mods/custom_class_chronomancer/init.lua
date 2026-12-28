-- custom_class_chronomancer v0.1.0 (pure LF)
-- Opt-in reference ModTheMew Lua Custom Class demonstrating:
--   1. Declarative `mew.classes.register(...)` with real Mewgenics `classes.gon`,
--      `abilities.gon`, and `cat_passives.gon` syntax injected via `GonInjector`.
--   2. Class-scoped combat hooks (`onBeginTurn`, `onDealDamage`, `onReceiveDamage`)
--      that break past static GON walls without writing C++ or Ghidra offsets.
--   3. Default `active = false` in `mod.config` so players stay in the `"vanilla"`
--      matchmaking / Prestige Gauntlet pool until they explicitly activate the class.

if type(mod.config) == "table" and type(mod.config.defaults) == "function" then
    pcall(mod.config.defaults, {
        active = false,
        echoBonusDamage = 2,
        rewindBlockThreshold = 1,
    })
end

local CLASS_ID = "Chronomancer"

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

local state = {
    active = false,
    turnsObserved = 0,
    echoHits = 0,
    lastResult = nil,
}

local function getCfg(key, fallback)
    if type(mod.config) == "table" and type(mod.config.get) == "function" then
        local ok, v = pcall(mod.config.get, key, fallback)
        if ok and v ~= nil then return v end
    end
    return fallback
end

local function setCfg(key, val)
    if type(mod.config) == "table" and type(mod.config.set) == "function" then
        pcall(mod.config.set, key, val)
    end
end

local api = {
    id = CLASS_ID,
    version = mod.version,
}

function api.activate(persist)
    if not (mew.classes and mew.classes.register) then
        return false, "mew.classes API unavailable"
    end
    local ok, res = mew.classes.register({
        id = CLASS_ID,
        displayName = "Chronomancer",
        author = mod.author,
        version = mod.version,
        description = "Manipulates turn tempo and echoes combat strikes (ModTheMew Lua Custom Class sample).",
        baseClass = "Mage",
        gon = CLASS_GON,
        abilitiesGon = ABILITIES_GON,
        passivesGon = PASSIVES_GON,
        hooks = {
            onBeginTurn = function(ctx, fighter)
                state.turnsObserved = state.turnsObserved + 1
                mod.log(string.format("[TimeEcho] %s (%s) starts turn #%d",
                    tostring(fighter and fighter.name or ctx.actor), CLASS_ID, state.turnsObserved))
            end,
            onDealDamage = function(ctx, attacker, _target)
                if ctx.isPreview then return end
                local bonus = tonumber(getCfg("echoBonusDamage", 2)) or 2
                if bonus > 0 and (ctx.damage or 0) > 0 then
                    ctx.damage = ctx.damage + bonus
                    state.echoHits = state.echoHits + 1
                    mod.log(string.format("[TimeEcho] %s echoed +%d damage (total=%d)",
                        tostring(attacker and attacker.name or "?"), bonus, ctx.damage))
                end
            end,
            onReceiveDamage = function(ctx, target, _attacker)
                if ctx.isPreview then return end
                local thresh = tonumber(getCfg("rewindBlockThreshold", 1)) or 1
                if (ctx.damage or 0) > 0 and (ctx.damage or 0) <= thresh then
                    ctx.damage = 0
                    ctx.blocked = true
                    mod.log(string.format("[TimeRewind] %s shrugged off glancing hit",
                        tostring(target and target.name or "?")))
                end
            end,
        },
    })
    if not ok then
        return false, res
    end
    state.active = true
    state.lastResult = res
    if persist == true then
        setCfg("active", true)
    end
    return true, res
end

function api.deactivate(persist)
    if mew.classes and mew.classes.unregister then
        mew.classes.unregister(CLASS_ID)
    end
    state.active = false
    if persist == true then
        setCfg("active", false)
    end
    return true
end

function api.status()
    return {
        id = CLASS_ID,
        active = state.active,
        contentHash = (mew.classes and mew.classes.contentHash) and mew.classes.contentHash() or "vanilla",
        turnsObserved = state.turnsObserved,
        echoHits = state.echoHits,
    }
end

if getCfg("active", false) == true then
    api.activate(false)
end

mew.api.register("chronomancer_class", api)
mod.log(string.format("Loaded sample Lua custom class '%s' v%s (active=%s; call mew.api.get('chronomancer_class').activate() to opt in)",
    CLASS_ID, mod.version, tostring(state.active)))
