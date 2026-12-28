-- difficulty_rework_demo v0.1.0 (pure LF)
-- Opt-in pure-Lua Difficulty / NG+ Rework reference mod.
-- Demonstrates that a complete Difficulty Rework (enemy variant swaps, dynamic
-- HP/shield/status scaling, bonus level-up rerolls, hotkeys, and toasts) can be
-- built in ~150 lines of Lua using ModTheMew v0.11.0 with ZERO C++ DLL code.
--
-- Default `active = false` so vanilla gameplay and multiplayer matchmaking remain
-- completely untouched until the player enables a difficulty tier.

if type(mod.config) == "table" and type(mod.config.defaults) == "function" then
    pcall(mod.config.defaults, {
        active = false,
        tier = 1,
        hpPercentPerTier = 20,
        bonusShieldPerTier = 2,
        bonusRerollsAtHighTier = 1,
    })
end

local state = {
    active = false,
    tier = 1,
    swapsApplied = 0,
    enemiesBuffed = 0,
    rerollsGranted = 0,
    hookIds = {},
    hotkeyId = 0,
}

-- Default enemy variant escalation table: { fromDef -> { toDef, minTier } }
local variantSwaps = {
    Rat = { target = "BigRat", minTier = 2 },
    Maggot = { target = "Fly", minTier = 2 },
    Kitten = { target = "AlleyCat", minTier = 3 },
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

local function clearHooks()
    for _, hid in ipairs(state.hookIds) do
        pcall(mew.hooks.off, hid)
    end
    state.hookIds = {}
end

local function installHooks()
    clearHooks()

    -- 1. Enemy variant swap right before SpawnDatabase::Spawn creates the Character
    local hSwap = mew.hooks.prefix("combat.spawnDef", function(ctx)
        if not state.active or type(ctx) ~= "table" then return end
        local def = tostring(ctx.defName or "")
        if def == "" or def == "PlayerCat" then return end
        local rule = variantSwaps[def]
        if rule and state.tier >= (rule.minTier or 1) and rule.target and rule.target ~= "" then
            ctx.defName = rule.target
            state.swapsApplied = state.swapsApplied + 1
            mew.log(string.format("[DifficultyRework] Tier %d swapped enemy def '%s' -> '%s'",
                state.tier, def, rule.target))
        end
    end, 80)
    table.insert(state.hookIds, hSwap)

    -- 2. Dynamic enemy stat/shield/status scaling on spawn (skipping player cats and VS matches)
    local hScale = mew.hooks.postfix("combat.spawnCharacter", function(ctx)
        if not state.active or type(ctx) ~= "table" then return end
        if mew.vs and mew.vs.state and mew.vs.state().active then return end
        local ptr = ctx.spawnedPtr
        if not ptr or ptr == "" or ptr == "0x0" then return end
        local f = mew.combat and mew.combat.get and mew.combat.get(ptr) or nil
        if not f or f.isPlayer or not f.isEnemy then return end

        local hpPct = tonumber(getCfg("hpPercentPerTier", 20)) or 20
        local shieldPer = tonumber(getCfg("bonusShieldPerTier", 2)) or 2
        local newMax = math.max(f.maxHp, math.floor(f.maxHp * (100 + state.tier * hpPct) / 100))
        if newMax > f.maxHp then
            mew.combat.setMaxHp(ptr, newMax)
            mew.combat.setHp(ptr, newMax)
        end
        if shieldPer > 0 then
            local curShield = mew.combat.shield(ptr) or 0
            mew.combat.setShield(ptr, curShield + state.tier * shieldPer)
        end
        if state.tier >= 3 then
            pcall(mew.combat.applyStatus, ptr, "Thorns", state.tier - 2)
        end
        state.enemiesBuffed = state.enemiesBuffed + 1
    end, 80)
    table.insert(state.hookIds, hScale)

    -- 3. Compensate higher difficulty tiers with bonus level-up rerolls
    local hReroll = mew.hooks.prefix("levelUp.generateOptions", function(ctx)
        if not state.active or type(ctx) ~= "table" or ctx.isReroll then return end
        local bonus = tonumber(getCfg("bonusRerollsAtHighTier", 1)) or 1
        if state.tier >= 2 and bonus > 0 then
            ctx.rerolls = (tonumber(ctx.rerolls) or 0) + bonus
            state.rerollsGranted = state.rerollsGranted + bonus
        end
    end, 80)
    table.insert(state.hookIds, hReroll)
end

local api = {
    id = "difficulty_rework",
    version = mod.version,
}

function api.enable(tier, persist)
    local t = math.max(1, math.min(5, math.floor(tonumber(tier) or state.tier or 1)))
    state.tier = t
    state.active = true
    installHooks()
    if persist then
        setCfg("active", true)
        setCfg("tier", t)
    end
    if mew.ui and mew.ui.toast then
        mew.ui.toast(string.format("Difficulty Rework ENABLED (Tier %d)", t), 3000, 3)
    end
    return true, state.tier
end

function api.disable(persist)
    state.active = false
    clearHooks()
    if persist then
        setCfg("active", false)
    end
    if mew.ui and mew.ui.toast then
        mew.ui.toast("Difficulty Rework DISABLED (Vanilla)", 2500, 0)
    end
    return true
end

function api.setTier(tier, persist)
    local t = math.max(1, math.min(5, math.floor(tonumber(tier) or 1)))
    state.tier = t
    if persist then setCfg("tier", t) end
    if state.active and mew.ui and mew.ui.toast then
        mew.ui.toast(string.format("Difficulty Rework -> Tier %d", t), 2500, 3)
    end
    return state.tier
end

function api.addVariantSwap(fromDef, toDef, minTier)
    if type(fromDef) ~= "string" or fromDef == "" or type(toDef) ~= "string" or toDef == "" then
        return false, "fromDef and toDef must be non-empty strings"
    end
    variantSwaps[fromDef] = { target = toDef, minTier = math.max(1, tonumber(minTier) or 1) }
    return true
end

function api.status()
    local swapCount = 0
    for _ in pairs(variantSwaps) do swapCount = swapCount + 1 end
    return {
        active = state.active,
        tier = state.tier,
        hookCount = #state.hookIds,
        hotkeyId = state.hotkeyId,
        swapRules = swapCount,
        swapsApplied = state.swapsApplied,
        enemiesBuffed = state.enemiesBuffed,
        rerollsGranted = state.rerollsGranted,
    }
end

-- Register live hotkey (Ctrl+Shift+D cycles Off -> Tier 1..5 -> Off)
if mew.input and mew.input.onKey then
    local hkId = mew.input.onKey("Ctrl+Shift+D", function()
        if not state.active then
            api.enable(1, false)
        elseif state.tier < 5 then
            api.setTier(state.tier + 1, false)
        else
            api.disable(false)
        end
    end)
    state.hotkeyId = hkId or 0
end

mew.api.register("difficulty_rework", api)

-- Restore persisted activation if user opted in
state.tier = tonumber(getCfg("tier", 1)) or 1
if getCfg("active", false) == true then
    api.enable(state.tier, false)
else
    mew.log("[DifficultyRework] Ready (inactive by default; press Ctrl+Shift+D or call mew.api.get('difficulty_rework').enable(1))")
end
