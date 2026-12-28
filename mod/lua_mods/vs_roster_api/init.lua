-- vs_roster_api v0.3.0: shared Lua library for ModTheMew Retired-Cat VS & Tournament Modes.
-- Provides eligibility filtering, persistent draft preferences via mod.config (with safe nil
-- fallback), match config construction, live squad status/ECS inspection via mew.combat.inspect,
-- stat/item budget validation, pick/ban drafts, and an extensible arena-modifier registry.

local api = {
    version = mod.version,
}

local arenaModifiers = {}

local DEFAULT_PREFS = {
    teamSize = 2,
    bansPerPlayer = 1,
    maxTotalStats = 140,
    maxEquippedItems = 4,
    uniqueCollars = false,
    defaultMode = "hotseat",
    lastP1Ids = {},
    lastP2Ids = {},
    activeModifiers = {},
}

-- Safe in-memory fallback store used whenever mod.config is nil
local fallbackPrefs = {}

local function cloneValue(val)
    if type(val) ~= "table" then
        return val
    end
    local copy = {}
    for k, v in pairs(val) do
        copy[k] = cloneValue(v)
    end
    return copy
end

local function hasConfigStore()
    return type(mod) == "table" and mod.config ~= nil
end

local function readPrefKey(key, defaultVal)
    if hasConfigStore() then
        local ok, res = pcall(function()
            if type(mod.config.get) == "function" then
                return mod.config.get(key, nil)
            end
            return mod.config[key]
        end)
        if ok and res ~= nil then
            return cloneValue(res)
        end
    end
    if fallbackPrefs[key] ~= nil then
        return cloneValue(fallbackPrefs[key])
    end
    return cloneValue(defaultVal)
end

local function writePrefKey(key, value)
    fallbackPrefs[key] = cloneValue(value)
    if hasConfigStore() then
        local ok = pcall(function()
            if type(mod.config.set) == "function" then
                mod.config.set(key, value)
            else
                mod.config[key] = value
            end
        end)
        return ok
    end
    return false
end

--- Read persisted user draft preferences from `mod.config` (or safe in-memory fallback).
function api.getPreferences()
    local prefs = {}
    for k, defVal in pairs(DEFAULT_PREFS) do
        prefs[k] = readPrefKey(k, defVal)
    end
    return prefs
end

--- Update one or more user draft preferences and persist via `mod.config` when available.
function api.setPreferences(updates)
    if type(updates) ~= "table" then
        return false, api.getPreferences()
    end
    local persisted = false
    for k, v in pairs(updates) do
        if writePrefKey(k, v) then
            persisted = true
        end
    end
    return persisted or not hasConfigStore(), api.getPreferences()
end

local function countEquipment(cat)
    local n = 0
    if type(cat.equipment) == "table" then
        for _, v in pairs(cat.equipment) do
            if v and v ~= "" then n = n + 1 end
        end
    end
    return n
end

local function inSet(list, val)
    if type(list) ~= "table" then return false end
    for _, v in ipairs(list) do
        if v == val then return true end
    end
    return false
end

function api.getEligible(filters)
    filters = filters or {}
    local raw = (mew.cats and mew.cats.retired) and mew.cats.retired() or {}
    local out = {}
    for _, c in ipairs(raw) do
        local ok = true
        if filters.minLevel and c.level < filters.minLevel then ok = false end
        if filters.maxLevel and c.level > filters.maxLevel then ok = false end
        if filters.allowedCollars and not inSet(filters.allowedCollars, c.collar) then ok = false end
        if filters.bannedCollars and inSet(filters.bannedCollars, c.collar) then ok = false end
        if filters.maxEquipment and countEquipment(c) > filters.maxEquipment then ok = false end
        if filters.excludeIds and inSet(filters.excludeIds, c.id) then ok = false end
        if ok then
            table.insert(out, c)
        end
    end
    return out
end

function api.validateTeam(team, rules)
    rules = rules or {}
    local maxSize = rules.maxSize or 4
    local maxTotalStats = rules.maxTotalStats or 999
    local maxEquippedItems = rules.maxEquippedItems or 99
    local uniqueCollars = rules.uniqueCollars or false
    local bannedItems = rules.bannedItems or {}
    local reasons = {}

    if #team == 0 then
        table.insert(reasons, "team is empty")
    end
    if #team > maxSize then
        table.insert(reasons, string.format("too many cats (%d > %d)", #team, maxSize))
    end

    local sumStats = 0
    local sumItems = 0
    local seenCollars = {}
    for _, c in ipairs(team) do
        sumStats = sumStats + (c.totalStats or 0)
        if not c.isVsEligible then
            table.insert(reasons, string.format("%s (#%s) is not VS-eligible",
                tostring(c.name), tostring(c.id)))
        end
        if uniqueCollars and c.collar and c.collar ~= "" then
            if seenCollars[c.collar] then
                table.insert(reasons, string.format("duplicate collar '%s'", c.collar))
            end
            seenCollars[c.collar] = true
        end
        if type(c.equipment) == "table" then
            for slot, itemName in pairs(c.equipment) do
                if itemName and itemName ~= "" then
                    sumItems = sumItems + 1
                    if inSet(bannedItems, itemName) then
                        table.insert(reasons, string.format("%s holds banned item '%s' (%s)",
                            tostring(c.name), tostring(itemName), tostring(slot)))
                    end
                end
            end
        end
    end

    if sumStats > maxTotalStats then
        table.insert(reasons, string.format("stat budget exceeded (%d > %d)", sumStats, maxTotalStats))
    end
    if sumItems > maxEquippedItems then
        table.insert(reasons, string.format("item budget exceeded (%d > %d)", sumItems, maxEquippedItems))
    end

    local ctx = {
        team = team,
        rules = rules,
        sumStats = sumStats,
        sumItems = sumItems,
        reasons = reasons,
        valid = (#reasons == 0),
    }
    local allowed = mew.hooks.emit("vs_roster.validateTeam", ctx)
    if not allowed then
        ctx.valid = false
    end
    return ctx.valid, ctx.reasons, ctx.sumStats, ctx.sumItems
end

function api.pickTopTeam(maxSize, filters)
    maxSize = maxSize or 4
    local pool = api.getEligible(filters)
    table.sort(pool, function(a, b)
        if a.level ~= b.level then return a.level > b.level end
        return (a.totalStats or 0) > (b.totalStats or 0)
    end)
    local team = {}
    for i = 1, math.min(maxSize, #pool) do
        table.insert(team, pool[i])
    end
    return team
end

local function resolveCatByIdOrTable(entry, eligibleById)
    if type(entry) == "table" and entry.id ~= nil then
        return entry
    end
    local numId = tonumber(entry)
    if not numId then
        return nil
    end
    if eligibleById and eligibleById[numId] then
        return eligibleById[numId]
    end
    if mew.cats and type(mew.cats.get) == "function" then
        return mew.cats.get(numId)
    end
    return nil
end

--- Build a normalized, validated VS match configuration from P1/P2 retired-cat IDs (or auto-drafted
--- squads when empty/nil) and persist the chosen roster & mode into `mod.config` preferences.
function api.buildMatchConfig(p1Ids, p2Ids, mode, opts)
    opts = opts or {}
    local prefs = api.getPreferences()
    local resolvedMode = (type(mode) == "string" and mode ~= "") and mode or prefs.defaultMode or "hotseat"

    local eligible = api.getEligible(opts.filters)
    table.sort(eligible, function(a, b)
        if a.level ~= b.level then return a.level > b.level end
        return (a.totalStats or 0) > (b.totalStats or 0)
    end)
    local eligibleById = {}
    for _, c in ipairs(eligible) do
        eligibleById[c.id] = c
    end

    local function collectTeam(rawList)
        local cats = {}
        local ids = {}
        local seen = {}
        if type(rawList) == "table" then
            for _, item in ipairs(rawList) do
                local cat = resolveCatByIdOrTable(item, eligibleById)
                if cat and not seen[cat.id] then
                    seen[cat.id] = true
                    table.insert(cats, cat)
                    table.insert(ids, cat.id)
                end
            end
        end
        return cats, ids
    end

    local p1Team, outP1Ids = collectTeam(p1Ids)
    local p2Team, outP2Ids = collectTeam(p2Ids)

    -- Fall back to saved draft IDs or automatic snake pick if either squad was omitted
    local desiredSize = (opts.rules and opts.rules.maxSize) or opts.teamSize or prefs.teamSize or 2
    if #p1Team == 0 and type(prefs.lastP1Ids) == "table" and #prefs.lastP1Ids > 0 then
        p1Team, outP1Ids = collectTeam(prefs.lastP1Ids)
    end
    if #p2Team == 0 and type(prefs.lastP2Ids) == "table" and #prefs.lastP2Ids > 0 then
        p2Team, outP2Ids = collectTeam(prefs.lastP2Ids)
    end

    if #p1Team == 0 or #p2Team == 0 then
        local used = {}
        for _, id in ipairs(outP1Ids) do used[id] = true end
        for _, id in ipairs(outP2Ids) do used[id] = true end

        for _, cat in ipairs(eligible) do
            if not used[cat.id] then
                if #p1Team < desiredSize and (#p1Team <= #p2Team or #p2Team >= desiredSize) then
                    table.insert(p1Team, cat)
                    table.insert(outP1Ids, cat.id)
                    used[cat.id] = true
                elseif #p2Team < desiredSize then
                    table.insert(p2Team, cat)
                    table.insert(outP2Ids, cat.id)
                    used[cat.id] = true
                end
            end
            if #p1Team >= desiredSize and #p2Team >= desiredSize then
                break
            end
        end
    end

    local rules = {
        maxSize = math.max(desiredSize, #p1Team, #p2Team),
        maxTotalStats = (opts.rules and opts.rules.maxTotalStats) or prefs.maxTotalStats or 140,
        maxEquippedItems = (opts.rules and opts.rules.maxEquippedItems) or prefs.maxEquippedItems or 4,
        uniqueCollars = (opts.rules and opts.rules.uniqueCollars ~= nil)
            and opts.rules.uniqueCollars or (prefs.uniqueCollars or false),
        bannedItems = (opts.rules and opts.rules.bannedItems) or {},
    }

    local ok1, reasons1, stats1, items1 = api.validateTeam(p1Team, rules)
    local ok2, reasons2, stats2, items2 = api.validateTeam(p2Team, rules)

    local combinedReasons = {}
    for _, r in ipairs(reasons1 or {}) do table.insert(combinedReasons, "P1: " .. r) end
    for _, r in ipairs(reasons2 or {}) do table.insert(combinedReasons, "P2: " .. r) end

    local modifiers = opts.modifiers or cloneValue(prefs.activeModifiers) or {}
    local matchCfg = {
        mode = resolvedMode,
        addr = opts.addr or "127.0.0.1:19450",
        p1Ids = outP1Ids,
        p2Ids = outP2Ids,
        p1Team = p1Team,
        p2Team = p2Team,
        p1Stats = stats1 or 0,
        p2Stats = stats2 or 0,
        p1Items = items1 or 0,
        p2Items = items2 or 0,
        rules = rules,
        modifiers = modifiers,
        validP1 = ok1,
        validP2 = ok2,
        valid = (ok1 and ok2),
        reasons = combinedReasons,
    }

    if opts.persist ~= false then
        api.setPreferences({
            defaultMode = resolvedMode,
            teamSize = desiredSize,
            lastP1Ids = outP1Ids,
            lastP2Ids = outP2Ids,
            activeModifiers = modifiers,
        })
    end

    if not mew.hooks.emit("vs_roster.buildMatchConfig", matchCfg) then
        matchCfg.valid = false
        table.insert(matchCfg.reasons, "canceled by vs_roster.buildMatchConfig hook")
    end

    return matchCfg, matchCfg.valid, matchCfg.reasons
end

--- Inspect live combatants on the battle board using `mew.combat.inspect` (falling back safely
--- to `mew.combat.get` snapshots when `inspect` is unavailable, and returning `{}` outside combat).
--- `targetOrFilter` may be nil (all combatants), a faction number (1 or 2), `"players"`, `"enemies"`,
--- a single fighter name / `"0x..."` pointer, or a list of fighter names/pointers/tables.
function api.inspectSquad(targetOrFilter)
    if not mew.combat then
        return {}
    end

    local hasDeepInspect = type(mew.combat.inspect) == "function"
    local targets = {}

    if targetOrFilter == nil then
        for _, f in ipairs(mew.combat.all and mew.combat.all() or {}) do
            table.insert(targets, f.ptr or f.name)
        end
    elseif type(targetOrFilter) == "number" then
        for _, f in ipairs(mew.combat.all and mew.combat.all() or {}) do
            if f.faction == targetOrFilter then
                table.insert(targets, f.ptr or f.name)
            end
        end
    elseif targetOrFilter == "players" and type(mew.combat.players) == "function" then
        for _, f in ipairs(mew.combat.players()) do
            table.insert(targets, f.ptr or f.name)
        end
    elseif targetOrFilter == "enemies" and type(mew.combat.enemies) == "function" then
        for _, f in ipairs(mew.combat.enemies()) do
            table.insert(targets, f.ptr or f.name)
        end
    elseif type(targetOrFilter) == "string" then
        table.insert(targets, targetOrFilter)
    elseif type(targetOrFilter) == "table" then
        for _, entry in ipairs(targetOrFilter) do
            if type(entry) == "string" then
                table.insert(targets, entry)
            elseif type(entry) == "table" and (entry.ptr or entry.name) then
                table.insert(targets, entry.ptr or entry.name)
            end
        end
    end

    local results = {}
    for _, key in ipairs(targets) do
        local info = nil
        if hasDeepInspect then
            local ok, res = pcall(mew.combat.inspect, key)
            if ok and type(res) == "table" then
                info = res
            end
        end
        if not info and type(mew.combat.get) == "function" then
            local f = mew.combat.get(key)
            if f then
                info = {
                    name = f.name,
                    ptr = f.ptr,
                    hp = f.hp,
                    maxHp = f.maxHp,
                    dead = f.isDead,
                    isPlayer = f.isPlayer,
                    faction = f.faction,
                    tileX = f.tileX,
                    tileY = f.tileY,
                    facingX = f.facingX,
                    facingY = f.facingY,
                    abilities = {},
                    statuses = {},
                    passives = {},
                    components = {},
                }
            end
        end
        if info then
            table.insert(results, info)
        end
    end
    return results
end

-- Pick/ban draft state machine for 2-player retired-cat VS matches
function api.createDraft(pool, cfg)
    cfg = cfg or {}
    local prefs = api.getPreferences()
    local byId = {}
    for _, c in ipairs(pool or api.getEligible()) do
        byId[c.id] = c
    end

    local draft = {
        teamSize = cfg.teamSize or prefs.teamSize or 2,
        bansPerPlayer = (cfg.bansPerPlayer ~= nil) and cfg.bansPerPlayer or (prefs.bansPerPlayer or 1),
        banned = {},
        picks = { [1] = {}, [2] = {} },
        claimed = {},
    }

    function draft:ban(player, catId)
        local cat = byId[catId]
        if not cat then return false, "unknown cat id" end
        if self.claimed[catId] then return false, "already banned or picked" end
        local ctx = { player = player, cat = cat, draft = self }
        if not mew.hooks.emit("vs_roster.onBan", ctx) then
            return false, "ban canceled by hook"
        end
        self.claimed[catId] = "ban:" .. tostring(player)
        table.insert(self.banned, { player = player, cat = cat })
        return true
    end

    function draft:pick(player, catId)
        local cat = byId[catId]
        if not cat then return false, "unknown cat id" end
        if self.claimed[catId] then return false, "already banned or picked" end
        local list = self.picks[player]
        if not list then return false, "invalid player slot" end
        if #list >= self.teamSize then return false, "team already full" end
        local ctx = { player = player, cat = cat, draft = self }
        if not mew.hooks.emit("vs_roster.onPick", ctx) then
            return false, "pick canceled by hook"
        end
        self.claimed[catId] = "pick:" .. tostring(player)
        table.insert(list, cat)
        return true
    end

    function draft:isComplete()
        return #self.picks[1] >= self.teamSize and #self.picks[2] >= self.teamSize
    end

    function draft:summary()
        local function fmt(list)
            local names = {}
            for _, c in ipairs(list) do table.insert(names, string.format("%s(#%d)", c.name, c.id)) end
            return table.concat(names, ",")
        end
        local bnames = {}
        for _, b in ipairs(self.banned) do table.insert(bnames, b.cat.name) end
        return string.format("P1=[%s] vs P2=[%s] Bans=[%s]",
            fmt(self.picks[1]), fmt(self.picks[2]), table.concat(bnames, ","))
    end

    return draft
end

-- Custom arena modifier registry (mods can register mutators like SuddenDeath / LowHP)
function api.registerArenaModifier(name, fn)
    arenaModifiers[name] = fn
    mod.log("Registered arena modifier '" .. tostring(name) .. "'")
end

function api.listArenaModifiers()
    local names = {}
    for k, _ in pairs(arenaModifiers) do table.insert(names, k) end
    table.sort(names)
    return names
end

function api.applyArenaModifiers(activeNames, matchCtx)
    for _, name in ipairs(activeNames or {}) do
        local fn = arenaModifiers[name]
        if fn then
            fn(matchCtx)
        end
    end
end

-- Built-in example arena modifier: cap all fighters' HP for faster VS rounds
api.registerArenaModifier("sudden_death", function(ctx)
    local cap = (ctx and ctx.hpCap) or 12
    for _, f in ipairs(mew.combat.all()) do
        if f.hp > cap then
            mew.combat.setHp(f.ptr, cap)
        end
    end
    mod.log("Applied arena modifier 'sudden_death' (HP cap=" .. tostring(cap) .. ")")
end)

mod.registerApi("vs_roster", api)
mod.log("Initialized v" .. api.version ..
    string.format(" (eligible retired cats: %d, configStore=%s)",
        #api.getEligible(), tostring(hasConfigStore())))
