-- prestige_gauntlet/protocol.lua: Shared constants, rank titles, tier classifier,
-- and offline Elite Four + Champion ladder generator (pure LF).

local M = {}

M.PROTOCOL_VERSION = 1

M.RANK_TITLES = {
    [0] = "Unranked",
    [1] = "Bronze Veteran",
    [2] = "Silver Elite",
    [3] = "Gold Master",
    [4] = "Hall of Fame Champion",
}

M.STAT_NAMES = { "str", "dex", "con", "int", "spd", "cha", "lck" }

M.STAGE_ARENAS = {
    "open_pit",
    "four_pillars",
    "twin_bridges",
    "four_pillars",
    "twin_bridges",
}

M.DEFAULT_CAPS = {
    maxRank = 4,
    maxPerStat = 2,
    maxTotal = 4,
    defenseWinsPerMerit = 3,
    maxDefenseMerits = 2,
    intermissionHealPct = 50,
}

M.DEFAULT_OPT_IN_MODULES = {
    prestige_gauntlet = true,
    hotseat_vs_rules = true,
    tournament_arena = true,
    raid_events = true,
    coop_campaign = true,
}

M.OFFLINE_ELITE_TITLES = {
    { owner = "Alley Warden", squad = "Back-Alley Enforcers" },
    { owner = "Baron Whiskers", squad = "Iron Collar Guard" },
    { owner = "Lady Purr", squad = "Velvet Claws" },
    { owner = "Grand Scratch", squad = "Catnip Elite" },
    { owner = "Champion Mew", squad = "Hall of Fame Legends" },
}

function M.rankTitle(rank)
    local r = math.max(0, math.min(4, math.floor(tonumber(rank) or 0)))
    return M.RANK_TITLES[r] or "Unranked"
end

function M.normalizeStatName(stat)
    if type(stat) == "number" then
        local idx = math.floor(stat)
        if idx >= 0 and idx <= 6 then
            return M.STAT_NAMES[idx + 1]
        elseif idx >= 1 and idx <= 7 then
            return M.STAT_NAMES[idx]
        end
        return nil
    end
    if type(stat) ~= "string" then return nil end
    local low = string.lower(stat)
    for _, s in ipairs(M.STAT_NAMES) do
        if s == low then return s end
    end
    return nil
end

function M.computeTier(cats)
    if type(cats) ~= "table" or #cats == 0 then
        return "standard"
    end
    local sumStats = 0
    local maxLvl = 1
    local maxPrestige = 0
    for _, c in ipairs(cats) do
        sumStats = sumStats + (tonumber(c.totalStats) or 35)
        local lvl = tonumber(c.level) or 1
        if lvl > maxLvl then maxLvl = lvl end
        local pr = tonumber(c.prestigeRank) or 0
        if pr > maxPrestige then maxPrestige = pr end
    end
    local avgStats = sumStats / #cats
    if maxPrestige > 0 or avgStats > 80 or maxLvl > 12 then
        return "prestige"
    elseif avgStats > 55 or maxLvl > 6 then
        return "veteran"
    end
    return "standard"
end

function M.buildOfflineStages(eligibleCats, playerCatIdSet, squadSize, stageCount)
    stageCount = math.max(1, math.min(5, tonumber(stageCount) or 5))
    squadSize = math.max(1, math.min(4, tonumber(squadSize) or 2))

    local pool = {}
    for _, c in ipairs(eligibleCats or {}) do
        if not playerCatIdSet or not playerCatIdSet[c.id] then
            table.insert(pool, c)
        end
    end
    if #pool == 0 then
        for _, c in ipairs(eligibleCats or {}) do
            table.insert(pool, c)
        end
    end

    table.sort(pool, function(a, b)
        local sa = tonumber(a.totalStats) or 0
        local sb = tonumber(b.totalStats) or 0
        if sa ~= sb then return sa < sb end
        return (a.id or 0) < (b.id or 0)
    end)

    local stages = {}
    for s = 1, stageCount do
        local isChamp = (s == stageCount)
        local meta = M.OFFLINE_ELITE_TITLES[isChamp and 5 or ((s - 1) % 4) + 1]
        local stageCats = {}
        if #pool > 0 then
            for k = 1, squadSize do
                local idx = ((s - 1 + k - 1) % #pool) + 1
                local src = pool[idx]
                table.insert(stageCats, {
                    id = src.id,
                    name = src.name,
                    collar = src.collar or "Collarless",
                    level = src.level or 1,
                    totalStats = src.totalStats or 35,
                    prestigeRank = isChamp and 1 or 0,
                })
            end
        end
        table.insert(stages, {
            stage = s,
            role = isChamp and "champion" or "elite",
            arena = M.STAGE_ARENAS[((s - 1) % #M.STAGE_ARENAS) + 1],
            defenderCode = "LOC" .. tostring(s),
            ownerName = meta.owner,
            squadName = meta.squad,
            tier = M.computeTier(stageCats),
            rating = 950 + s * 40,
            liveDefenseRoom = nil,
            cats = stageCats,
            status = "pending",
            offline = true,
        })
    end
    return stages
end

return M
