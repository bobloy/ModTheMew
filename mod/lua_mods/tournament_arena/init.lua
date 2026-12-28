-- tournament_arena: 4v4 AI/Spectator Tournament & 1v1 Draft VS ruleset for ModTheMew.
-- Built on vs_roster_api + ModTheMew session-cloned retired-cat spawning and determinism guards.
-- Supports community battle-simulator brackets (inspired by Purrgatory TV 4v4) and 1v1 pick/ban drafts,
-- symmetric arena preset rotation (`open_pit` -> `four_pillars` -> `twin_bridges`), match summaries,
-- current-match rematches, and graceful staging fallback when invoked outside an active combat board.

local roster = mew.api.get("vs_roster")
if not roster then
    mod.log("ERROR: required dependency API 'vs_roster' is not registered")
    return
end

-- Register a Purrgatory-style overtime mutator so long 4v4 spectator rounds resolve cleanly
roster.registerArenaModifier("purrgatory_overtime", function(ctx)
    local trim = (ctx and ctx.overtimeDamage) or 2
    for _, f in ipairs(mew.combat.all()) do
        if not f.isDead and f.hp > 1 then
            local nextHp = math.max(1, f.hp - trim)
            mew.combat.setHp(f.ptr, nextHp)
        end
    end
    mod.log("Applied 'purrgatory_overtime' (-" .. tostring(trim) .. " HP down to 1)")
end)

local DEFAULT_ARENA_POOL = { "open_pit", "four_pillars", "twin_bridges" }

local DEFAULT_RULES_4V4 = {
    mode = "4v4_spectator",
    maxSize = 4,
    maxTotalStats = 260,
    maxEquippedItems = 8,
    uniqueCollars = false,
    overtimeTurn = 24,
    modifiers = {},
}

local DEFAULT_RULES_1V1 = {
    mode = "1v1_draft",
    maxSize = 2,
    bansPerPlayer = 1,
    maxTotalStats = 140,
    maxEquippedItems = 4,
    uniqueCollars = true,
    overtimeTurn = 20,
    modifiers = {},
}

local SEASONAL_RULESETS = {
    purrgatory_4v4 = {
        id = "purrgatory_4v4",
        label = "Purrgatory 4v4 Spectator",
        format = "tournament_4v4",
        maxSize = 4,
        maxTotalStats = 260,
        maxEquippedItems = 8,
        uniqueCollars = false,
        overtimeTurn = 24,
        arenaPool = { "open_pit", "four_pillars", "twin_bridges" },
        modifiers = {},
    },
    draft_duel_1v1 = {
        id = "draft_duel_1v1",
        label = "1v1 Draft Duel",
        format = "vs_1v1",
        maxSize = 2,
        bansPerPlayer = 1,
        maxTotalStats = 140,
        maxEquippedItems = 4,
        uniqueCollars = true,
        overtimeTurn = 20,
        arenaPool = { "four_pillars", "open_pit", "twin_bridges" },
        modifiers = {},
    },
    ironpaw_gauntlet = {
        id = "ironpaw_gauntlet",
        label = "Ironpaw Gauntlet (18 HP Cap)",
        format = "vs_2v2",
        maxSize = 2,
        maxTotalStats = 160,
        maxEquippedItems = 4,
        uniqueCollars = true,
        overtimeTurn = 16,
        arenaPool = { "four_pillars", "twin_bridges" },
        modifiers = { "hp_cap" },
    },
    chaos_blitz = {
        id = "chaos_blitz",
        label = "Chaos Blitz (Fast Overtime)",
        format = "vs_1v1",
        maxSize = 2,
        maxTotalStats = 220,
        maxEquippedItems = 6,
        uniqueCollars = false,
        overtimeTurn = 12,
        arenaPool = { "open_pit", "twin_bridges", "four_pillars" },
        modifiers = {},
    },
}

local state = {
    active = false,
    staged = false,
    mode = "idle",             -- "idle", "4v4_spectator", "1v1_draft", "online_spectator"
    currentArena = "open_pit",
    rules = {},
    bracket = nil,             -- current single-elimination bracket table (with arenaPool)
    draft = nil,               -- current 1v1 pick/ban draft from vs_roster.createDraft
    currentMatch = nil,        -- { id, round, slot, arena, teamA, teamB, status, winnerSide, reason, turns }
    spawned = {},              -- [charPtr] = { side=1|2, catId, name, teamName, koLogged=false }
    koFeed = {},               -- ordered list of { turn, side, name, catId, killer }
    roundLog = {},             -- structured human-readable round & match log entries
    turnIndex = 0,
    damageEvents = 0,
    rematchCount = 0,
    online = {
        tournamentCode = "",
        hostToken = "",
        serverUrl = nil,
        spectatingRoom = "",
        spectatorFrames = 0,
        lastSnapshot = nil,
    },
}

local function cloneList(src)
    local out = {}
    for i, item in ipairs(src or {}) do
        out[i] = item
    end
    return out
end

local function cloneDefaults(base, overrides)
    local out = {}
    for k, v in pairs(base) do
        if type(v) == "table" then
            out[k] = cloneList(v)
        else
            out[k] = v
        end
    end
    if type(overrides) == "table" then
        for k, v in pairs(overrides) do out[k] = v end
    end
    return out
end

local function resolveArenaPool(customPool)
    if type(customPool) == "table" and #customPool > 0 then
        local out = {}
        for _, name in ipairs(customPool) do
            if type(name) == "string" and name ~= "" then
                table.insert(out, name)
            end
        end
        if #out > 0 then
            return out
        end
    end
    return cloneList(DEFAULT_ARENA_POOL)
end

local function selectArenaForRound(roundNum, pool)
    local activePool = (type(pool) == "table" and #pool > 0) and pool
        or (state.bracket and state.bracket.arenaPool)
        or DEFAULT_ARENA_POOL
    local r = math.max(1, tonumber(roundNum) or 1)
    local idx = ((r - 1) % #activePool) + 1
    return activePool[idx]
end

local function appendLog(tag, message)
    local line = string.format("[%s] %s", tag, message)
    table.insert(state.roundLog, line)
    if #state.roundLog > 250 then
        table.remove(state.roundLog, 1)
    end
    mod.log(line)
end

local function formatTeamNames(team)
    if not team or type(team.cats) ~= "table" then return "TBD" end
    local parts = {}
    for _, c in ipairs(team.cats) do
        table.insert(parts, string.format("%s(Lv%d %s)",
            tostring(c.name), c.level or 1, tostring(c.collar or "Collarless")))
    end
    return string.format("%s [%s]", tostring(team.name or "Squad"), table.concat(parts, ", "))
end

local function isCombatBoardReady()
    local inCombat = false
    if mew.world and mew.world.isInCombat then
        inCombat = mew.world.isInCombat()
    end
    local sz = mew.combat and mew.combat.boardSize and mew.combat.boardSize() or nil
    local canSpawn = false
    if mew.combat and mew.combat.canSpawn then
        canSpawn = select(1, mew.combat.canSpawn())
    end
    return (inCombat or sz ~= nil) and canSpawn, sz
end

local function countAliveBySide()
    local tracked1, tracked2 = 0, 0
    local alive1, alive2 = 0, 0
    local liveByPtr = {}
    if mew.combat and mew.combat.all then
        for _, f in ipairs(mew.combat.all()) do
            liveByPtr[f.ptr] = f
        end
    end

    for ptr, info in pairs(state.spawned) do
        if info.side == 1 then tracked1 = tracked1 + 1 else tracked2 = tracked2 + 1 end
        local live = liveByPtr[ptr]
        local isKo = info.koLogged or (live ~= nil and (live.isDead or (live.hp or 0) <= 0))
        if not isKo then
            if info.side == 1 then alive1 = alive1 + 1 else alive2 = alive2 + 1 end
        end
    end

    return alive1, alive2, tracked1, tracked2
end

local function updateHudStatus()
    if not state.active and not state.staged then return end
    local m = state.currentMatch
    local arenaLabel = (m and m.arena) or state.currentArena or "open_pit"
    local matchLabel = m and string.format("R%dM%d %s vs %s @ %s",
        m.round or 1, m.slot or 1,
        m.teamA and m.teamA.name or "TeamA",
        m.teamB and m.teamB.name or "TeamB",
        arenaLabel) or "NoMatch"

    if state.staged then
        mew.ui.setStatus(string.format("Tournament [%s | STAGED] %s (enter combat to spawn)",
            state.mode, matchLabel))
        return
    end

    local a1, a2 = countAliveBySide()
    local bh = (mew.sync and mew.sync.boardHash) and select(1, mew.sync.boardHash()) or "n/a"
    mew.ui.setStatus(string.format("Tournament [%s] %s | Turn=%d | Alive=%d:%d | Board=%s",
        state.mode, matchLabel, state.turnIndex, a1, a2, tostring(bh)))
end

local api = {
    version = mod.version,
}

--- Return the active bracket's arena preset rotation pool (default: `{"open_pit", "four_pillars", "twin_bridges"}`).
function api.getArenaPool()
    if state.bracket and type(state.bracket.arenaPool) == "table" and #state.bracket.arenaPool > 0 then
        return cloneList(state.bracket.arenaPool)
    end
    return cloneList(DEFAULT_ARENA_POOL)
end

--- Resolve which arena preset rotates onto `roundNum` (1 -> `open_pit`, 2 -> `four_pillars`, 3 -> `twin_bridges`).
function api.getArenaForRound(roundNum)
    return selectArenaForRound(roundNum, state.bracket and state.bracket.arenaPool)
end

--- Draft `teamCount` balanced squads of `teamSize` retired cats from the local save via `vs_roster`.
--- Uses snake distribution across level/stat-sorted eligible cats so 4v4 brackets start balanced.
function api.draftTeams(teamCount, teamSize, rules)
    teamCount = teamCount or 4
    teamSize = teamSize or 4
    local cfg = cloneDefaults(teamSize >= 4 and DEFAULT_RULES_4V4 or DEFAULT_RULES_1V1, rules)
    cfg.maxSize = teamSize

    local pool = roster.getEligible(cfg.filters)
    table.sort(pool, function(a, b)
        if a.level ~= b.level then return a.level > b.level end
        if (a.totalStats or 0) ~= (b.totalStats or 0) then
            return (a.totalStats or 0) > (b.totalStats or 0)
        end
        return (a.id or 0) < (b.id or 0)
    end)

    if #pool < 2 then
        return false, string.format(
            "need at least 2 VS-eligible retired cats in save (found %d)", #pool)
    end

    local effectiveTeamSize = math.max(1, math.min(teamSize, math.floor(#pool / teamCount)))
    if effectiveTeamSize < 1 then
        teamCount = math.min(teamCount, math.floor(#pool / 1))
        effectiveTeamSize = 1
    end
    cfg.maxSize = effectiveTeamSize

    local teams = {}
    for t = 1, teamCount do
        teams[t] = {
            seed = t,
            name = (cfg.teamNames and cfg.teamNames[t]) or string.format("Squad %s", string.char(64 + t)),
            cats = {},
            valid = true,
            notes = {},
            totalStats = 0,
            totalItems = 0,
        }
    end

    -- Snake draft across all squads: 1..N, N..1, ...
    local cursor = 1
    for r = 1, effectiveTeamSize do
        local forward = (r % 2 == 1)
        local startIdx = forward and 1 or teamCount
        local endIdx = forward and teamCount or 1
        local step = forward and 1 or -1
        for t = startIdx, endIdx, step do
            if cursor <= #pool then
                table.insert(teams[t].cats, pool[cursor])
                cursor = cursor + 1
            end
        end
    end

    for _, team in ipairs(teams) do
        local ok, reasons, sumStats, sumItems = roster.validateTeam(team.cats, cfg)
        team.valid = ok
        team.notes = reasons or {}
        team.totalStats = sumStats or 0
        team.totalItems = sumItems or 0
    end

    appendLog("DRAFT", string.format("Built %d squad(s) x %d retired cat(s) from pool of %d",
        #teams, effectiveTeamSize, #pool))
    return true, teams
end

--- Create an interactive 1v1 pick/ban draft backed by `vs_roster.createDraft`.
function api.create1v1Draft(rules)
    local cfg = cloneDefaults(DEFAULT_RULES_1V1, rules)
    local pool = roster.getEligible(cfg.filters)
    table.sort(pool, function(a, b)
        if a.level ~= b.level then return a.level > b.level end
        return (a.totalStats or 0) > (b.totalStats or 0)
    end)
    if #pool < 2 then
        return false, string.format("need at least 2 eligible retired cats for 1v1 draft (found %d)", #pool)
    end

    local teamSize = math.min(cfg.maxSize or 2, math.floor(#pool / 2))
    local bans = (#pool >= teamSize * 2 + 2) and (cfg.bansPerPlayer or 1) or 0
    local draft = roster.createDraft(pool, {
        teamSize = teamSize,
        bansPerPlayer = bans,
    })

    state.mode = "1v1_draft"
    state.rules = cfg
    state.draft = draft
    appendLog("1V1", string.format("Initialized 1v1 draft (teamSize=%d, bansPerPlayer=%d, pool=%d)",
        teamSize, bans, #pool))
    return true, draft
end

--- Build a single-elimination tournament bracket (2, 4, or 8 squads; defaults to 4v4 Spectator Arena).
--- Rotates symmetric arena presets (`open_pit` -> `four_pillars` -> `twin_bridges`) across rounds via `bracket.arenaPool`.
function api.createBracket(teamsOrOpts)
    local opts = {}
    local teams = nil

    if type(teamsOrOpts) == "table" and teamsOrOpts[1] ~= nil then
        teams = teamsOrOpts
    else
        opts = teamsOrOpts or {}
    end

    local desiredEntrants = opts.entrants or (teams and #teams) or 4
    if desiredEntrants <= 2 then
        desiredEntrants = 2
    elseif desiredEntrants <= 4 then
        desiredEntrants = 4
    else
        desiredEntrants = 8
    end

    local teamSize = opts.teamSize or 4
    local rules = cloneDefaults(teamSize >= 4 and DEFAULT_RULES_4V4 or DEFAULT_RULES_1V1, opts.rules or opts)
    rules.maxSize = teamSize

    if not teams then
        local ok, draftedOrErr = api.draftTeams(desiredEntrants, teamSize, rules)
        if not ok then
            return false, draftedOrErr
        end
        teams = draftedOrErr
    end

    if #teams < 2 then
        return false, "need at least 2 teams to create a tournament bracket"
    end

    local arenaPool = resolveArenaPool(opts.arenaPool)

    -- Normalize to power-of-two bracket slots (2, 4, or 8) with automatic byes if odd
    local slotCount = 2
    while slotCount < #teams and slotCount < 8 do
        slotCount = slotCount * 2
    end

    local round1Arena = selectArenaForRound(1, arenaPool)
    local round1 = {}
    local matchSeq = 1
    for i = 1, slotCount, 2 do
        local teamA = teams[i]
        local teamB = teams[i + 1]
        local m = {
            id = matchSeq,
            round = 1,
            slot = math.floor((i + 1) / 2),
            arena = round1Arena,
            teamA = teamA,
            teamB = teamB,
            status = (teamA and teamB) and "pending" or "bye",
            winnerSide = (teamA and not teamB) and 1 or nil,
            winnerTeam = (teamA and not teamB) and teamA or nil,
            reason = (teamA and not teamB) and "bye" or nil,
            turns = 0,
            rematchCount = 0,
        }
        table.insert(round1, m)
        matchSeq = matchSeq + 1
    end

    local rounds = { [1] = round1 }
    local prevCount = #round1
    local rIdx = 2
    while prevCount > 1 do
        local roundArena = selectArenaForRound(rIdx, arenaPool)
        local curRound = {}
        for s = 1, math.floor(prevCount / 2) do
            table.insert(curRound, {
                id = matchSeq,
                round = rIdx,
                slot = s,
                arena = roundArena,
                teamA = nil,
                teamB = nil,
                status = "waiting",
                winnerSide = nil,
                winnerTeam = nil,
                reason = nil,
                turns = 0,
                rematchCount = 0,
            })
            matchSeq = matchSeq + 1
        end
        rounds[rIdx] = curRound
        prevCount = #curRound
        rIdx = rIdx + 1
    end

    -- Propagate any first-round byes immediately
    if rounds[2] then
        for _, m in ipairs(round1) do
            if m.status == "bye" and m.winnerTeam then
                local nextSlot = math.floor((m.slot + 1) / 2)
                local target = rounds[2][nextSlot]
                if target then
                    if m.slot % 2 == 1 then target.teamA = m.winnerTeam else target.teamB = m.winnerTeam end
                    if target.teamA and target.teamB then target.status = "pending" end
                end
            end
        end
    end

    state.mode = rules.mode or "4v4_spectator"
    state.rules = rules
    state.currentArena = round1Arena
    state.bracket = {
        mode = state.mode,
        teamSize = rules.maxSize,
        arenaPool = arenaPool,
        teams = teams,
        rounds = rounds,
        currentRound = 1,
        champion = nil,
    }
    state.currentMatch = nil
    state.koFeed = {}
    state.damageEvents = 0

    appendLog("BRACKET", string.format("Created %d-team %s bracket (%d round(s), arenas=[%s])",
        #teams, state.mode, #rounds, table.concat(arenaPool, " -> ")))
    for _, m in ipairs(round1) do
        appendLog("ROUND1", string.format("Match #%d [%s]: %s vs %s (%s)",
            m.id, m.arena, formatTeamNames(m.teamA), formatTeamNames(m.teamB), m.status))
    end
    return true, state.bracket
end

local function findNextPendingMatch(matchId)
    if not state.bracket then return nil end
    for r = 1, #state.bracket.rounds do
        for _, m in ipairs(state.bracket.rounds[r]) do
            if matchId and m.id == matchId then
                return m
            elseif not matchId and m.status == "pending" and m.teamA and m.teamB then
                return m
            end
        end
    end
    return nil
end

local function syncSpawnedFromLiveBoard(match)
    if not mew.combat or type(mew.combat.all) ~= "function" then
        return
    end
    local idxA, idxB = 1, 1
    for _, f in ipairs(mew.combat.all()) do
        if f.ptr and (f.faction == 1 or f.faction == 2) and not state.spawned[f.ptr] then
            local side = (f.faction == 2) and 2 or 1
            local team = (side == 1) and match.teamA or match.teamB
            local catEntry = nil
            if team and type(team.cats) == "table" then
                if side == 1 then
                    catEntry = team.cats[idxA]
                    idxA = idxA + 1
                else
                    catEntry = team.cats[idxB]
                    idxB = idxB + 1
                end
            end
            state.spawned[f.ptr] = {
                side = side,
                catId = (catEntry and catEntry.id) or f.saveId or f.catId or 0,
                name = f.name or (catEntry and catEntry.name) or "Fighter",
                teamName = (team and team.name) or ("Side" .. tostring(side)),
                koLogged = f.isDead or ((f.hp or 1) <= 0),
            }
        end
    end
end

local function spawnMatchTeamsOnBoard(match, boardSz)
    local arenaName = match.arena or selectArenaForRound(match.round, state.bracket and state.bracket.arenaPool)
    match.arena = arenaName
    state.currentArena = arenaName

    state.spawned = {}
    state.koFeed = {}
    state.turnIndex = 0
    state.damageEvents = 0

    if mew.rng and mew.rng.setIsolation then mew.rng.setIsolation(true) end
    if mew.sync and mew.sync.setAimIsolation then mew.sync.setAimIsolation(true) end

    local p1Ids, p2Ids = {}, {}
    for _, cat in ipairs(match.teamA.cats or {}) do
        if cat.id then table.insert(p1Ids, cat.id) end
    end
    for _, cat in ipairs(match.teamB.cats or {}) do
        if cat.id then table.insert(p2Ids, cat.id) end
    end

    -- Prefer native symmetric VS arena launcher when available
    if mew.vs and type(mew.vs.startMatch) == "function" and (#p1Ids > 0 or #p2Ids > 0) then
        if type(mew.vs.setArena) == "function" then
            pcall(mew.vs.setArena, arenaName)
        end
        local vsMode = (state.mode == "4v4_spectator") and "tournament_4v4" or "hotseat"
        if state.mode == "4v4_spectator" then
            if type(mew.vs.setTournamentAi) == "function" then pcall(mew.vs.setTournamentAi, true) end
            if type(mew.vs.setHumanP2) == "function" then pcall(mew.vs.setHumanP2, false) end
        end

        local ok, launched, countOrErr = pcall(mew.vs.startMatch, p1Ids, p2Ids, vsMode, arenaName)
        if ok and launched ~= false then
            syncSpawnedFromLiveBoard(match)
            if state.rules.modifiers and #state.rules.modifiers > 0 then
                roster.applyArenaModifiers(state.rules.modifiers, { hpCap = 16, overtimeDamage = 2 })
            end
            match.status = "live"
            state.active = true
            state.staged = false
            local spawnedTotal = tonumber(countOrErr) or (#p1Ids + #p2Ids)
            appendLog("MATCH", string.format(
                "Started Match #%d (R%dM%d @ %s): %s vs %s (%d cat(s) via mew.vs.startMatch)",
                match.id, match.round, match.slot, arenaName,
                tostring(match.teamA.name), tostring(match.teamB.name), spawnedTotal))
            updateHudStatus()
            return spawnedTotal
        end
    end

    local width = (boardSz and boardSz.width) or 10
    local height = (boardSz and boardSz.height) or 10
    local occupied = {}
    for _, f in ipairs(mew.combat.all()) do
        if f.tileX and f.tileY then
            occupied[f.tileX .. "," .. f.tileY] = true
        end
    end

    local function claimTile(prefX, startY, stepX)
        for dx = 0, width - 1 do
            local x = prefX + dx * stepX
            if x >= 0 and x < width then
                for dy = 0, height - 1 do
                    local y = (startY + dy) % height
                    local key = x .. "," .. y
                    if not occupied[key] then
                        occupied[key] = true
                        return x, y
                    end
                end
            end
        end
        return prefX, startY
    end

    local leftX = 1
    local rightX = math.max(2, width - 2)
    local midY = math.max(1, math.floor(height / 2) - 2)

    local queued = 0
    for i, cat in ipairs(match.teamA.cats) do
        local tx, ty = claimTile(leftX, (midY + i - 1) % height, 1)
        mew.combat.spawnRetiredCat(cat.id, tx, ty, 1, 1, 0)
        queued = queued + 1
    end
    for i, cat in ipairs(match.teamB.cats) do
        local tx, ty = claimTile(rightX, (midY + i - 1) % height, -1)
        mew.combat.spawnRetiredCat(cat.id, tx, ty, 2, -1, 0)
        queued = queued + 1
    end

    match.status = "live"
    state.active = true
    state.staged = false
    appendLog("MATCH", string.format("Started Match #%d (R%dM%d @ %s): %s vs %s (%d cat(s) queued on %dx%d board)",
        match.id, match.round, match.slot, arenaName,
        tostring(match.teamA.name), tostring(match.teamB.name), queued, width, height))
    updateHudStatus()
    return queued
end

--- Start the next pending bracket match (or a completed 1v1 draft).
--- Gracefully stages the match without failing when called outside an active combat board!
function api.startMatch(matchId)
    local match = nil
    if state.bracket then
        match = findNextPendingMatch(matchId)
        if not match then
            return false, "no pending bracket match available (check champion or createBracket first)"
        end
    elseif state.draft and state.draft:isComplete() then
        match = {
            id = 1,
            round = 1,
            slot = 1,
            arena = selectArenaForRound(1, DEFAULT_ARENA_POOL),
            teamA = { name = "Player 1", cats = state.draft.picks[1] },
            teamB = { name = "Player 2", cats = state.draft.picks[2] },
            status = "pending",
            turns = 0,
            rematchCount = 0,
        }
    else
        local ok, err = api.createBracket({ entrants = 4, teamSize = 4 })
        if not ok then
            return false, err
        end
        match = findNextPendingMatch(nil)
    end

    if not match or not match.teamA or not match.teamB then
        return false, "match teams are incomplete"
    end

    match.arena = match.arena or selectArenaForRound(match.round, state.bracket and state.bracket.arenaPool)
    state.currentArena = match.arena
    state.currentMatch = match
    local ready, boardSz = isCombatBoardReady()
    if not ready then
        -- Graceful fallback outside combat: stage the match for auto-spawn on next combat entry
        state.staged = true
        state.active = false
        match.status = "staged"
        appendLog("STAGE", string.format(
            "Outside active combat: staged Match #%d @ %s (%s vs %s) for next battle board",
            match.id, match.arena, tostring(match.teamA.name), tostring(match.teamB.name)))
        updateHudStatus()
        return true, {
            staged = true,
            live = false,
            matchId = match.id,
            arena = match.arena,
            teamA = match.teamA.name,
            teamB = match.teamB.name,
        }
    end

    local queued = spawnMatchTeamsOnBoard(match, boardSz)
    return true, {
        staged = false,
        live = true,
        matchId = match.id,
        arena = match.arena,
        queued = queued,
        teamA = match.teamA.name,
        teamB = match.teamB.name,
    }
end

--- Reset and replay the current tournament match (rolling back advancement if it had just completed).
function api.rematchCurrent(opts)
    opts = opts or {}
    local m = state.currentMatch
    if not m and opts.matchId and state.bracket then
        m = findNextPendingMatch(opts.matchId)
    end
    if not m or not m.teamA or not m.teamB then
        return false, "no current tournament match available to rematch"
    end

    -- If this match had already completed, cleanly roll back any unplayed downstream advancement
    if m.status == "completed" and state.bracket then
        local nextRoundIdx = m.round + 1
        local nextRound = state.bracket.rounds[nextRoundIdx]
        if nextRound then
            local nextSlot = math.floor((m.slot + 1) / 2)
            local target = nextRound[nextSlot]
            if target and (target.status == "waiting" or target.status == "pending") then
                if m.slot % 2 == 1 then
                    target.teamA = nil
                else
                    target.teamB = nil
                end
                target.status = "waiting"
                state.bracket.currentRound = m.round
            end
        else
            state.bracket.champion = nil
        end
    end

    local pool = api.getArenaPool()
    if type(opts.arena) == "string" and opts.arena ~= "" then
        m.arena = opts.arena
    elseif opts.rotateArena then
        local curIdx = 1
        for i, name in ipairs(pool) do
            if name == m.arena then curIdx = i; break end
        end
        m.arena = pool[(curIdx % #pool) + 1]
    else
        m.arena = m.arena or selectArenaForRound(m.round, pool)
    end

    m.rematchCount = (m.rematchCount or 0) + 1
    state.rematchCount = state.rematchCount + 1
    m.status = "pending"
    m.winnerSide = nil
    m.winnerTeam = nil
    m.reason = nil
    m.turns = 0

    state.currentArena = m.arena
    state.currentMatch = m
    state.spawned = {}
    state.koFeed = {}
    state.turnIndex = 0
    state.damageEvents = 0
    if mew.sync and mew.sync.resetLocks then mew.sync.resetLocks() end

    local ready, boardSz = isCombatBoardReady()
    if not ready then
        state.staged = true
        state.active = false
        m.status = "staged"
        appendLog("REMATCH", string.format(
            "Outside active combat: staged rematch #%d for Match #%d @ %s (%s vs %s)",
            m.rematchCount, m.id, m.arena, tostring(m.teamA.name), tostring(m.teamB.name)))
        updateHudStatus()
        return true, {
            staged = true,
            live = false,
            matchId = m.id,
            arena = m.arena,
            rematchCount = m.rematchCount,
            teamA = m.teamA.name,
            teamB = m.teamB.name,
        }
    end

    local queued = spawnMatchTeamsOnBoard(m, boardSz)
    mew.hooks.emit("tournament_arena.rematch", {
        matchId = m.id,
        round = m.round,
        arena = m.arena,
        rematchCount = m.rematchCount,
    })
    return true, {
        staged = false,
        live = true,
        matchId = m.id,
        arena = m.arena,
        rematchCount = m.rematchCount,
        queued = queued,
        teamA = m.teamA.name,
        teamB = m.teamB.name,
    }
end

--- Return a structured telemetry & status summary for the current (or most recent) tournament match.
function api.getMatchSummary()
    local m = state.currentMatch
    local a1, a2, t1, t2 = countAliveBySide()
    local pool = api.getArenaPool()
    local arenaName = (m and m.arena) or state.currentArena or selectArenaForRound(1, pool)
    local turns = (m and m.status == "completed") and (m.turns or state.turnIndex) or state.turnIndex
    local winnerName = (m and m.winnerTeam and m.winnerTeam.name) or nil
    local champName = (state.bracket and state.bracket.champion) and state.bracket.champion.name or nil

    local text
    if not m then
        text = string.format("Tournament [%s] idle (arenas: %s)",
            state.mode, table.concat(pool, " -> "))
    else
        local winNote = winnerName and string.format(" -> Winner: %s (%s)", winnerName, tostring(m.reason or "ko")) or ""
        text = string.format(
            "Match #%d (R%dM%d @ %s) %s vs %s [%s] | Turns=%d | Alive=%d:%d | KOs=%d | Dmg=%d | Rematches=%d%s",
            m.id, m.round or 1, m.slot or 1, arenaName,
            tostring(m.teamA and m.teamA.name or "TBD"),
            tostring(m.teamB and m.teamB.name or "TBD"),
            tostring(m.status or "pending"),
            turns, a1, a2, #state.koFeed, state.damageEvents, m.rematchCount or 0, winNote)
    end

    local summary = {
        hasMatch = (m ~= nil),
        active = state.active,
        staged = state.staged,
        mode = state.mode,
        matchId = m and m.id or nil,
        round = m and m.round or nil,
        slot = m and m.slot or nil,
        status = m and m.status or "idle",
        arena = arenaName,
        arenaPool = pool,
        teamA = m and m.teamA and m.teamA.name or nil,
        teamB = m and m.teamB and m.teamB.name or nil,
        aliveSide1 = a1,
        aliveSide2 = a2,
        trackedSide1 = t1,
        trackedSide2 = t2,
        turns = turns,
        koCount = #state.koFeed,
        damageEvents = state.damageEvents,
        rematchCount = (m and m.rematchCount) or state.rematchCount,
        winnerSide = m and m.winnerSide or nil,
        winnerTeam = winnerName,
        reason = m and m.reason or nil,
        champion = champName,
        summary = text,
    }
    return summary, text
end

--- Record a match winner (`winnerSide`: 1 for Team A, 2 for Team B), advance the bracket, and crown champion.
function api.recordResult(winnerSide, reason)
    local m = state.currentMatch
    if not m then
        return false, "no active or staged match to score"
    end
    if winnerSide ~= 1 and winnerSide ~= 2 then
        return false, "winnerSide must be 1 (Team A) or 2 (Team B)"
    end

    local winnerTeam = (winnerSide == 1) and m.teamA or m.teamB
    local loserTeam = (winnerSide == 1) and m.teamB or m.teamA
    m.status = "completed"
    m.winnerSide = winnerSide
    m.winnerTeam = winnerTeam
    m.reason = reason or "elimination"
    m.turns = state.turnIndex

    state.active = false
    state.staged = false

    appendLog("RESULT", string.format("Match #%d [%s] WINNER: %s defeated %s in %d turn(s) (%s)",
        m.id, tostring(m.arena or state.currentArena),
        tostring(winnerTeam.name), tostring(loserTeam.name), m.turns, m.reason))

    mew.hooks.emit("tournament_arena.matchComplete", {
        matchId = m.id,
        round = m.round,
        slot = m.slot,
        arena = m.arena or state.currentArena,
        winnerSide = winnerSide,
        winnerTeam = winnerTeam,
        loserTeam = loserTeam,
        turns = m.turns,
        damageEvents = state.damageEvents,
        reason = m.reason,
        koFeed = state.koFeed,
    })

    if state.bracket then
        local nextRoundIdx = m.round + 1
        local nextRound = state.bracket.rounds[nextRoundIdx]
        if nextRound then
            local nextSlot = math.floor((m.slot + 1) / 2)
            local target = nextRound[nextSlot]
            if target then
                target.arena = target.arena or selectArenaForRound(nextRoundIdx, state.bracket.arenaPool)
                if m.slot % 2 == 1 then
                    target.teamA = winnerTeam
                else
                    target.teamB = winnerTeam
                end
                if target.teamA and target.teamB then
                    target.status = "pending"
                    state.bracket.currentRound = nextRoundIdx
                    appendLog("ADVANCE", string.format("%s advances to Round %d Match #%d @ %s (%s vs %s)",
                        tostring(winnerTeam.name), nextRoundIdx, target.id, target.arena,
                        tostring(target.teamA.name), tostring(target.teamB.name)))
                end
            end
        else
            state.bracket.champion = winnerTeam
            appendLog("CHAMPION", string.format("TOURNAMENT CHAMPION CROWNED: %s!",
                formatTeamNames(winnerTeam)))
            mew.hooks.emit("tournament_arena.championCrowned", {
                champion = winnerTeam,
                mode = state.mode,
                bracket = state.bracket,
            })
        end
    end

    mew.ui.setStatus(string.format("Tournament [%s | %s] Winner: %s (%s)",
        state.mode, tostring(m.arena or state.currentArena), tostring(winnerTeam.name), m.reason))
    return true, winnerTeam
end

--- Inspect live board combatants and auto-resolve match winner when all spawned cats of one side are KO'd.
function api.checkWinner()
    if not state.active or not state.currentMatch then
        return nil
    end

    -- Scan live combat proxies for any newly KO'd tournament cats
    if mew.combat and mew.combat.all then
        for _, f in ipairs(mew.combat.all()) do
            local tracked = state.spawned[f.ptr]
            if tracked and not tracked.koLogged and (f.isDead or (f.hp or 0) <= 0) then
                tracked.koLogged = true
                table.insert(state.koFeed, {
                    turn = state.turnIndex,
                    side = tracked.side,
                    name = tracked.name,
                    catId = tracked.catId,
                })
                appendLog("KO", string.format("Turn %d: %s (%s, #%d) was knocked out!",
                    state.turnIndex, tostring(tracked.name), tostring(tracked.teamName), tracked.catId))
            end
        end
    end

    local alive1, alive2, tracked1, tracked2 = countAliveBySide()
    if tracked1 > 0 and tracked2 > 0 then
        if alive1 == 0 and alive2 > 0 then
            local _, winner = api.recordResult(2, "ko_elimination")
            return 2, winner
        elseif alive2 == 0 and alive1 > 0 then
            local _, winner = api.recordResult(1, "ko_elimination")
            return 1, winner
        elseif alive1 == 0 and alive2 == 0 then
            -- Simultaneous double-KO tiebreaker: Team A (higher seed) advances
            local _, winner = api.recordResult(1, "double_ko_seed_tiebreak")
            return 1, winner
        end
    end
    return nil
end

function api.bracketSummary()
    if not state.bracket then
        return "No tournament bracket active"
    end
    local pool = state.bracket.arenaPool or DEFAULT_ARENA_POOL
    local lines = {
        string.format("Tournament Bracket [%s, %d squads, arenas=%s]:",
            state.bracket.mode, #state.bracket.teams, table.concat(pool, "->")),
    }
    for r, roundMatches in ipairs(state.bracket.rounds) do
        local roundArena = selectArenaForRound(r, pool)
        table.insert(lines, string.format("  Round %d [%s]:", r, roundArena))
        for _, m in ipairs(roundMatches) do
            local a = m.teamA and m.teamA.name or "TBD"
            local b = m.teamB and m.teamB.name or "TBD"
            local w = m.winnerTeam and (" -> Winner: " .. m.winnerTeam.name) or ""
            table.insert(lines, string.format("    Match #%d (@%s): %s vs %s [%s]%s",
                m.id, m.arena or roundArena, a, b, m.status, w))
        end
    end
    if state.bracket.champion then
        table.insert(lines, "  Champion: " .. formatTeamNames(state.bracket.champion))
    end
    return table.concat(lines, "\n")
end

function api.getLog()
    return cloneList(state.roundLog)
end

function api.status()
    local a1, a2, t1, t2 = countAliveBySide()
    local m = state.currentMatch
    return {
        active = state.active,
        staged = state.staged,
        mode = state.mode,
        arena = (m and m.arena) or state.currentArena,
        arenaPool = api.getArenaPool(),
        turnIndex = state.turnIndex,
        aliveSide1 = a1,
        aliveSide2 = a2,
        trackedSide1 = t1,
        trackedSide2 = t2,
        koCount = #state.koFeed,
        damageEvents = state.damageEvents,
        rematchCount = state.rematchCount,
        currentMatchId = m and m.id or nil,
        champion = (state.bracket and state.bracket.champion) and state.bracket.champion.name or nil,
    }
end

function api.stop()
    state.active = false
    state.staged = false
    state.mode = "idle"
    state.currentMatch = nil
    state.spawned = {}
    state.online.spectatingRoom = ""
    if mew.sync and mew.sync.resetLocks then mew.sync.resetLocks() end
    if mew.sync and mew.sync.setAimIsolation then mew.sync.setAimIsolation(false) end
    mew.ui.setStatus("Tournament Arena idle")
    appendLog("STOP", "Tournament session stopped")
end

-- ============================================================================
-- v0.2.0 Seasonal Rulesets, Online Brackets & Read-Only Spectator Relay
-- ============================================================================

function api.listRulesets()
    local names = {}
    for k, _ in pairs(SEASONAL_RULESETS) do
        table.insert(names, k)
    end
    table.sort(names)
    return names
end

function api.getRuleset(name)
    local key = type(name) == "string" and string.lower(name) or "purrgatory_4v4"
    return SEASONAL_RULESETS[key] or SEASONAL_RULESETS.purrgatory_4v4
end

function api.hostOnlineTournament(opts)
    opts = opts or {}
    if not (mew.net and mew.net.tournaments and mew.net.tournaments.create) then
        return false, "mew.net.tournaments API unavailable"
    end
    local rs = api.getRuleset(opts.ruleset or "purrgatory_4v4")
    local req = {
        name = tostring(opts.name or (rs.label .. " Cup")),
        format = tostring(opts.format or rs.format),
        ruleset = rs.id,
        maxEntrants = tonumber(opts.maxEntrants) or 4,
        arenaPool = opts.arenaPool or rs.arenaPool,
        hostName = tostring(opts.hostName or opts.playerName or "Organizer"),
        isPublic = opts.isPublic ~= false,
    }
    local resp = mew.net.tournaments.create(req, opts.serverUrl)
    if type(resp) ~= "table" or resp.ok ~= true or not resp.tournamentCode then
        return false, "Failed to create online tournament"
    end
    state.online.tournamentCode = tostring(resp.tournamentCode)
    state.online.hostToken = tostring(resp.hostToken or "")
    state.online.serverUrl = opts.serverUrl
    state.online.lastSnapshot = resp.tournament
    if mew.ui and mew.ui.lobbySetRoomCode then mew.ui.lobbySetRoomCode(state.online.tournamentCode) end
    if mew.ui and mew.ui.lobbySetBanner then
        mew.ui.lobbySetBanner(string.format("TOURNAMENT %s: %s", state.online.tournamentCode, req.name), 3)
    end
    appendLog("ONLINE", string.format("Hosted online tournament %s (%s, %d entrants, ruleset=%s)",
        state.online.tournamentCode, req.name, req.maxEntrants, rs.id))
    return true, resp
end

function api.joinOnlineTournament(code, playerName, teamName, serverUrl)
    if not (mew.net and mew.net.tournaments and mew.net.tournaments.join) then
        return false, "mew.net.tournaments API unavailable"
    end
    local resp = mew.net.tournaments.join(code, {
        playerName = tostring(playerName or "Challenger"),
        teamName = tostring(teamName or (tostring(playerName or "Challenger") .. "'s Squad")),
    }, serverUrl)
    if type(resp) ~= "table" or resp.ok ~= true then
        return false, "Failed to join tournament " .. tostring(code)
    end
    state.online.tournamentCode = tostring(resp.tournamentCode or code)
    state.online.serverUrl = serverUrl
    state.online.lastSnapshot = resp.tournament
    appendLog("ONLINE", string.format("Joined tournament %s as Seed #%s", state.online.tournamentCode, tostring(resp.seed)))
    return true, resp
end

function api.startOnlineTournament()
    if state.online.tournamentCode == "" or state.online.hostToken == "" then
        return false, "No hosted online tournament active"
    end
    local resp = mew.net.tournaments.start(state.online.tournamentCode, state.online.hostToken, state.online.serverUrl)
    if type(resp) ~= "table" or resp.ok ~= true then
        return false, "Failed to start online tournament"
    end
    state.online.lastSnapshot = resp.tournament
    appendLog("ONLINE", "Started online tournament " .. state.online.tournamentCode)
    return true, resp
end

function api.openOnlineMatchRoom(matchId)
    if state.online.tournamentCode == "" or state.online.hostToken == "" then
        return false, "No hosted online tournament active"
    end
    local resp = mew.net.tournaments.openMatchRoom(
        state.online.tournamentCode,
        tonumber(matchId) or 1,
        state.online.hostToken,
        state.online.serverUrl)
    if type(resp) ~= "table" or resp.ok ~= true then
        return false, "Failed to open match room"
    end
    state.online.lastSnapshot = resp.tournament
    appendLog("ONLINE", string.format("Opened spectator-enabled room %s for Match #%d",
        tostring(resp.room and resp.room.roomCode or "?"), tonumber(matchId) or 1))
    return true, resp
end

function api.spectateOnlineMatch(roomCode, casterName, serverUrl)
    if not (mew.net and mew.net.matchmaker and mew.net.matchmaker.spectateRoom) then
        return false, "mew.net.matchmaker.spectateRoom unavailable"
    end
    local ok = mew.net.matchmaker.spectateRoom(roomCode, tostring(casterName or "Caster"), serverUrl)
    if not ok then
        return false, "Failed to connect as read-only spectator to room " .. tostring(roomCode)
    end
    state.mode = "online_spectator"
    state.online.spectatingRoom = string.upper(tostring(roomCode))
    state.online.spectatorFrames = 0
    appendLog("SPECTATE", "Connected read-only spectator to room " .. state.online.spectatingRoom)
    mew.ui.setStatus("Spectating Room " .. state.online.spectatingRoom .. " (READ-ONLY)")
    return true, state.online.spectatingRoom
end

function api.reportOnlineMatchResult(matchId, winnerSeed, reason)
    if state.online.tournamentCode == "" or state.online.hostToken == "" then
        return false, "No hosted online tournament active"
    end
    local resp = mew.net.tournaments.reportResult(
        state.online.tournamentCode,
        tonumber(matchId) or 1,
        {
            hostToken = state.online.hostToken,
            winnerSeed = tonumber(winnerSeed) or 1,
            turns = state.turnIndex,
            reason = tostring(reason or "ko_elimination"),
        },
        state.online.serverUrl)
    if type(resp) ~= "table" or resp.ok ~= true then
        return false, "Failed to report online match result"
    end
    state.online.lastSnapshot = resp.tournament
    if resp.championCrowned and resp.tournament then
        appendLog("CHAMPION", "ONLINE CHAMPION: " .. tostring(resp.tournament.championTeam))
        if mew.ui and mew.ui.lobbySetBanner then
            mew.ui.lobbySetBanner("TOURNAMENT CHAMPION: " .. tostring(resp.tournament.championTeam), 3)
        end
    end
    return true, resp
end

function api.getOnlineTournament(code, serverUrl)
    local target = (code and code ~= "") and code or state.online.tournamentCode
    if target == "" then return false, "No tournament code" end
    local resp = mew.net.tournaments.get(target, serverUrl or state.online.serverUrl)
    if type(resp) ~= "table" or resp.ok ~= true then
        return false, "Tournament lookup failed"
    end
    state.online.lastSnapshot = resp.tournament
    return true, resp.tournament
end

function api.exportMatchReport()
    local summary = api.getMatchSummary()
    local report = {
        version = mod.version,
        summary = summary,
        koFeed = cloneList(state.koFeed),
        onlineTournamentCode = state.online.tournamentCode,
        spectatingRoom = state.online.spectatingRoom,
        spectatorFrames = state.online.spectatorFrames,
    }
    local encoded = (mew.json and mew.json.encode) and mew.json.encode(report) or ""
    return report, encoded
end

mod.postfix("net.message", function(ctx)
    if state.online.spectatingRoom == "" or type(ctx) ~= "table" then return end
    state.online.spectatorFrames = state.online.spectatorFrames + 1
    appendLog("SPEC_RX", string.format("Room %s frame #%d: type=%s",
        state.online.spectatingRoom, state.online.spectatorFrames, tostring(ctx.type or "?")))
end, 85)

-- ============================================================================
-- Live Combat Hooks (Auto-Spawn Staged Match, Round Telemetry, KO Detection)
-- ============================================================================

mod.postfix("combat.catSpawned", function(ctx)
    if not state.active and not state.staged then return end
    if not state.currentMatch then return end
    if ctx.ok then
        local side = (ctx.faction == 1) and 1 or 2
        local team = (side == 1) and state.currentMatch.teamA or state.currentMatch.teamB
        state.spawned[ctx.ptr] = {
            side = side,
            catId = ctx.catId,
            name = ctx.name,
            teamName = team and team.name or ("Side" .. tostring(side)),
            koLogged = false,
        }
        appendLog("SPAWN", string.format("%s '%s' (#%d) @ (%d,%d) faction=%d",
            team and team.name or "Team", tostring(ctx.name), ctx.catId, ctx.tileX, ctx.tileY, ctx.faction))
        if state.rules.modifiers and #state.rules.modifiers > 0 then
            roster.applyArenaModifiers(state.rules.modifiers, { hpCap = 16, overtimeDamage = 2 })
        end
        updateHudStatus()
    else
        appendLog("SPAWN_ERR", string.format("Failed spawning cat #%s: %s",
            tostring(ctx.catId), tostring(ctx.error)))
    end
end, 65)

mod.postfix("combat.receiveDamage", function(ctx)
    if not state.active or not state.currentMatch then return end
    if type(ctx) == "table" and (ctx.isPreview or ctx.speculative) then
        return
    end
    state.damageEvents = state.damageEvents + 1
end, 70)

mod.postfix("combat.nextTurn", function(ctx)
    -- If a match was staged outside combat, auto-spawn as soon as a battle board ticks!
    if state.staged and state.currentMatch then
        local ready, boardSz = isCombatBoardReady()
        if ready then
            spawnMatchTeamsOnBoard(state.currentMatch, boardSz)
        end
    end

    if not state.active or not state.currentMatch then return end
    state.turnIndex = ctx.turnIndex or (state.turnIndex + 1)

    local a1, a2 = countAliveBySide()
    appendLog("ROUND", string.format("Turn #%d (@%s) | Alive %d:%d | Board=%s | RNG=%s",
        state.turnIndex, tostring(state.currentMatch.arena or state.currentArena),
        a1, a2, tostring(ctx.boardHash), tostring(ctx.rngHash)))

    local overtimeTurn = state.rules.overtimeTurn or 24
    if overtimeTurn > 0 and state.turnIndex >= overtimeTurn then
        roster.applyArenaModifiers({ "purrgatory_overtime" }, { overtimeDamage = 2 })
    end

    api.checkWinner()
    updateHudStatus()
end, 75)

mod.postfix("combat.endTurn", function(_ctx)
    if not state.active then return end
    api.checkWinner()
    updateHudStatus()
end, 75)

-- Instant KO hook (fires immediately when Character::Die resolves)
mod.postfix("combat.characterDie", function(ctx)
    if not state.active then return end
    local ptr = type(ctx) == "table" and (ctx.charPtr or ctx.ptr) or nil
    local tracked = ptr and state.spawned[ptr] or nil
    if tracked and not tracked.koLogged then
        tracked.koLogged = true
        table.insert(state.koFeed, {
            turn = state.turnIndex,
            side = tracked.side,
            name = tracked.name,
            catId = tracked.catId,
            killer = ctx.killer,
        })
        appendLog("KO", string.format("Turn %d: %s (%s) slain by %s",
            state.turnIndex, tostring(tracked.name), tostring(tracked.teamName),
            tostring(ctx.killer or "hazard")))
    end
    api.checkWinner()
    updateHudStatus()
end, 75)

-- Native VsArena victory hook
mod.postfix("vs.matchEnded", function(ctx)
    if not state.active or not state.currentMatch then return end
    if type(ctx) ~= "table" then return end
    if ctx.winnerTeam == 1 or ctx.winnerTeam == 2 then
        api.recordResult(ctx.winnerTeam, "vs.matchEnded")
    elseif ctx.winnerTeam == 3 then
        api.recordResult(1, "double_ko_seed_tiebreak")
    end
end, 75)

mew.api.register("tournament_arena", api)
mod.log("Initialized v" .. mod.version .. " (4v4 Spectator & 1v1 Draft VS ready via mew.api.get('tournament_arena'))")
