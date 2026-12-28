-- hotseat_vs_rules v0.3.1: playable Retired-Cat VS Mode ruleset built in Lua
-- on top of vs_roster_api v0.3.0 + ModTheMew core C# sync/spawn/codec/TCP primitives.
--
-- Features:
--   - Symmetric VS arena presets (`open_pit`, `four_pillars`, `twin_bridges`) via
--     `setArena` / `getArena` / `listArenas` + `mew.vs.startMatch(p1, p2, mode, arena)`
--   - Pointer-free `MTMA` v1 portable action sync (`mew.sync.injectPortableAction` +
--     `encodeAction` / `decodeAction`), with full backwards compatibility for legacy KV `VS_ACTION`
--   - Host-authoritative `MTMB` board snapshot sync (`broadcastSnapshot` -> `VS_SNAPSHOT` ->
--     `mew.sync.diffSnapshot` / `mew.sync.applyHostSnapshot`) with automatic peer healing
--   - Rich match telemetry (`arena`, `roundsCompleted`, `damageEvents`, `kos`,
--     `desyncRecoveries`, `winnerTeam`, `rematchCount`) across `combat.receiveDamage`,
--     `combat.characterDie`, and `vs.matchEnded`
--   - Clean rematch reset (`rematch()`) across both local hotseat and TCP sessions

local roster = mew.api.get("vs_roster")
if not roster then
    mod.log("ERROR: vs_roster API missing!")
    return
end

local DEFAULT_ARENAS = { "open_pit", "four_pillars", "twin_bridges" }
local prefs = (type(roster.getPreferences) == "function") and roster.getPreferences() or {}
local initialArena = (type(prefs.arena) == "string" and prefs.arena ~= "") and prefs.arena or "open_pit"

local state = {
    active = false,
    staged = false,
    matchEnded = false,
    arena = initialArena,  -- active symmetric arena preset ("open_pit", "four_pillars", "twin_bridges")
    winnerTeam = 0,        -- 0=ongoing/none, 1=P1, 2=P2, 3=draw
    winnerSeat = nil,      -- 1 or 2 once a match ends (backwards-compatible)
    winnerReason = nil,
    roundsCompleted = 0,
    damageEvents = 0,
    kos = 0,
    desyncRecoveries = 0,
    rematchCount = 0,
    mode = "idle",         -- "idle", "hotseat", "net_host", "net_client"
    localSeat = 1,         -- 1 for P1/host, 2 for P2/client
    activeSeat = 1,
    rules = {
        maxSize = prefs.teamSize or 2,
        maxTotalStats = prefs.maxTotalStats or 140,
        maxEquippedItems = prefs.maxEquippedItems or 4,
        uniqueCollars = prefs.uniqueCollars or false,
        modifiers = prefs.activeModifiers or {},
    },
    draft = nil,
    matchConfig = nil,
    spawned = {},          -- [ptr] = { seat=1|2, catId=..., name=..., koLogged=false }
    koKeys = {},           -- [ptrOrName] = true to prevent duplicate KO counting
    koFeed = {},           -- ordered list of { seat, catId, name, killer, turn }
    turnIndex = 0,
    turnHashes = {},       -- [turnIndex] = { localBoard=..., localRng=..., peerBoard=..., peerRng=... }
    desyncs = 0,
    snapshotsSent = 0,
    actionsSent = 0,
    actionsRecv = 0,
}

local function syncSpawnedFromBoard()
    if not mew.combat or type(mew.combat.all) ~= "function" then
        return
    end
    for _, f in ipairs(mew.combat.all()) do
        if f.ptr and not state.spawned[f.ptr] and (f.faction == 1 or f.faction == 2) then
            state.spawned[f.ptr] = {
                seat = (f.faction == 2) and 2 or 1,
                catId = f.saveId or f.catId or 0,
                name = f.name,
                koLogged = f.isDead or ((f.hp or 1) <= 0),
            }
        end
    end
end

local function syncRoundsFromEngine()
    if mew.vs and type(mew.vs.state) == "function" then
        local ok, vst = pcall(mew.vs.state)
        if ok and type(vst) == "table" and type(vst.roundCount) == "number" then
            if vst.roundCount > state.roundsCompleted then
                state.roundsCompleted = vst.roundCount
            end
            return true
        end
    end
    return false
end

local function countAliveBySeat()
    local tracked1, tracked2 = 0, 0
    local alive1, alive2 = 0, 0
    local liveByPtr = {}
    if mew.combat and type(mew.combat.all) == "function" then
        for _, f in ipairs(mew.combat.all()) do
            liveByPtr[f.ptr] = f
        end
    end
    for ptr, info in pairs(state.spawned) do
        if info.seat == 1 then tracked1 = tracked1 + 1 else tracked2 = tracked2 + 1 end
        local live = liveByPtr[ptr]
        local dead = info.koLogged or (live ~= nil and (live.isDead or (live.hp or 0) <= 0))
        if not dead then
            if info.seat == 1 then alive1 = alive1 + 1 else alive2 = alive2 + 1 end
        end
    end
    return alive1, alive2, tracked1, tracked2
end

local function updateHud()
    if not state.active and not state.staged and not state.matchEnded then return end
    if state.matchEnded and state.winnerSeat then
        mew.ui.setStatus(string.format(
            "VS [%s | %s] WINNER: P%d (%s) | Rounds=%d | Dmg=%d | KOs=%d | Rematches=%d",
            state.mode, state.arena, state.winnerSeat, tostring(state.winnerReason or "ko"),
            state.roundsCompleted, state.damageEvents, state.kos, state.rematchCount))
        return
    end
    if state.staged then
        mew.ui.setStatus(string.format(
            "VS [%s | %s | STAGED] Enter combat board to launch match (%s)",
            state.mode, state.arena, state.draft and state.draft:summary() or "ready"))
        return
    end
    local bh, cnt = mew.sync.boardHash()
    local rh = mew.rng.hash()
    local a1, a2, t1, t2 = countAliveBySeat()
    local aliveNote = (t1 > 0 or t2 > 0) and string.format(" | P1=%d/%d P2=%d/%d", a1, t1, a2, t2) or ""
    local summary = string.format(
        "VS [%s | %s] Seat=P%d Active=P%d%s | Board=%s (%d) | RNG=%s | Desyncs=%d/%d | NetTx=%d Rx=%d",
        state.mode, state.arena, state.localSeat, state.activeSeat, aliveNote, bh, cnt, rh,
        state.desyncs, state.desyncRecoveries, state.actionsSent, state.actionsRecv)
    mew.ui.setStatus(summary)
end

-- Parse simple key=value;key2=value2 wire payloads (zero JSON overhead in Lua)
local function parseKv(payload)
    local out = {}
    for k, v in string.gmatch(payload or "", "([^;=]+)=([^;]*)") do
        out[k] = v
    end
    return out
end

local function resetMatchRuntimeState()
    state.spawned = {}
    state.koKeys = {}
    state.koFeed = {}
    state.turnHashes = {}
    state.turnIndex = 0
    state.roundsCompleted = 0
    state.damageEvents = 0
    state.kos = 0
    state.matchEnded = false
    state.winnerTeam = 0
    state.winnerSeat = nil
    state.winnerReason = nil
end

local api = {
    version = mod.version,
}

--- Return full match state & telemetry snapshot.
function api.getState()
    local a1, a2, t1, t2 = countAliveBySeat()
    return {
        version = mod.version,
        active = state.active,
        staged = state.staged,
        matchEnded = state.matchEnded,
        arena = state.arena,
        roundsCompleted = state.roundsCompleted,
        damageEvents = state.damageEvents,
        kos = state.kos,
        koCount = #state.koFeed,
        desyncs = state.desyncs,
        desyncRecoveries = state.desyncRecoveries,
        snapshotsSent = state.snapshotsSent,
        winnerTeam = state.winnerTeam,
        winnerSeat = state.winnerSeat,
        winnerReason = state.winnerReason,
        rematchCount = state.rematchCount,
        mode = state.mode,
        localSeat = state.localSeat,
        activeSeat = state.activeSeat,
        turnIndex = state.turnIndex,
        aliveP1 = a1,
        aliveP2 = a2,
        trackedP1 = t1,
        trackedP2 = t2,
        actionsSent = state.actionsSent,
        actionsRecv = state.actionsRecv,
        draftSummary = state.draft and state.draft:summary() or "none",
    }
end

api.status = api.getState

-- ============================================================================
-- Symmetric Arena Preset Selection (`open_pit`, `four_pillars`, `twin_bridges`)
-- ============================================================================

--- List available symmetric VS arena presets, delegating to `mew.vs.listArenas()` when available.
function api.listArenas()
    if mew.vs and type(mew.vs.listArenas) == "function" then
        local ok, res = pcall(mew.vs.listArenas)
        if ok and type(res) == "table" and #res > 0 then
            local names = {}
            for _, item in ipairs(res) do
                if type(item) == "string" and item ~= "" then
                    table.insert(names, item)
                elseif type(item) == "table" and type(item.name or item.id) == "string" then
                    table.insert(names, item.name or item.id)
                end
            end
            if #names > 0 then
                return names
            end
        end
    end
    return { DEFAULT_ARENAS[1], DEFAULT_ARENAS[2], DEFAULT_ARENAS[3] }
end

--- Return the currently selected symmetric VS arena preset name.
function api.getArena()
    return state.arena
end

--- Select the symmetric VS arena preset for upcoming matches (nil-safe on older builds).
function api.setArena(name)
    if type(name) ~= "string" then
        return false, "arena preset name must be a non-empty string"
    end
    local trimmed = string.match(name, "^%s*(.-)%s*$") or ""
    if trimmed == "" then
        return false, "arena preset name must be a non-empty string"
    end

    local known = (trimmed == "default")
    if not known then
        for _, preset in ipairs(api.listArenas()) do
            if preset == trimmed then
                known = true
                break
            end
        end
    end

    if mew.vs and type(mew.vs.setArena) == "function" then
        local ok, res = pcall(mew.vs.setArena, trimmed)
        if not ok then
            mod.log("WARN: mew.vs.setArena('" .. trimmed .. "') threw: " .. tostring(res))
            if not known then
                return false, "unknown arena preset: " .. trimmed
            end
        elseif res == false then
            return false, "unknown arena preset: " .. trimmed
        else
            known = true
        end
    elseif not known then
        return false, "unknown arena preset: " .. trimmed
    end

    state.arena = trimmed
    if type(state.matchConfig) == "table" then
        state.matchConfig.arena = trimmed
    end
    updateHud()
    mod.log("Selected VS arena preset: " .. trimmed)
    return true, trimmed
end

--- Prepare a 2-player retired-cat draft automatically (or with explicit rules)
function api.prepareAutoDraft(rules)
    if rules then
        for k, v in pairs(rules) do state.rules[k] = v end
    end
    local pool = roster.getEligible()
    table.sort(pool, function(a, b)
        if a.level ~= b.level then return a.level > b.level end
        return (a.totalStats or 0) > (b.totalStats or 0)
    end)

    local teamSize = math.min(state.rules.maxSize or 2, math.floor(#pool / 2))
    if teamSize < 1 then
        return false, "need at least 2 retired cats in save to draft a VS match"
    end

    local draft = roster.createDraft(pool, {
        teamSize = teamSize,
        bansPerPlayer = (#pool >= teamSize * 2 + 2) and 1 or 0,
    })
    local idx = 1
    if draft.bansPerPlayer > 0 and idx + 1 <= #pool then
        draft:ban(1, pool[#pool].id)
        draft:ban(2, pool[#pool - 1].id)
    end
    -- Snake pick P1, P2, P2, P1...
    local order = {}
    for r = 1, teamSize do
        if r % 2 == 1 then
            table.insert(order, 1); table.insert(order, 2)
        else
            table.insert(order, 2); table.insert(order, 1)
        end
    end
    for _, seat in ipairs(order) do
        while idx <= #pool and draft.claimed[pool[idx].id] do idx = idx + 1 end
        if idx <= #pool then
            draft:pick(seat, pool[idx].id)
            idx = idx + 1
        end
    end

    local ok1, r1 = roster.validateTeam(draft.picks[1], state.rules)
    local ok2, r2 = roster.validateTeam(draft.picks[2], state.rules)
    state.draft = draft

    if type(roster.buildMatchConfig) == "function" then
        state.matchConfig = roster.buildMatchConfig(draft.picks[1], draft.picks[2], state.mode, {
            rules = state.rules,
            modifiers = state.rules.modifiers,
            persist = false,
        })
        if type(state.matchConfig) == "table" then
            state.matchConfig.arena = state.arena
        end
    end

    mod.log("Draft ready: " .. draft:summary() ..
        string.format(" | valid P1=%s P2=%s", tostring(ok1), tostring(ok2)))
    if not ok1 then mod.log("  P1 rule notes: " .. table.concat(r1, "; ")) end
    if not ok2 then mod.log("  P2 rule notes: " .. table.concat(r2, "; ")) end
    return true, draft
end

--- Clear existing arena units via `mew.vs.clearArena()` when available, resetting runtime locks & tracking.
function api.clearArena()
    resetMatchRuntimeState()
    mew.sync.resetLocks()
    if mew.vs and type(mew.vs.clearArena) == "function" then
        local ok, res = pcall(mew.vs.clearArena)
        if ok then
            mod.log("Cleared arena via native mew.vs.clearArena()")
            return true, res or "native_clear"
        end
        mod.log("WARN: mew.vs.clearArena() threw: " .. tostring(res))
    end
    return true, "reset_tracking"
end

--- Spawn a single squad (`seat` = 1 left facing right, `seat` = 2 right facing left) onto unoccupied board tiles.
function api.spawnTeam(cats, seat, occupiedMap)
    if type(cats) ~= "table" or #cats == 0 then
        return 0
    end
    seat = (seat == 2) and 2 or 1
    local sz = (mew.combat and mew.combat.boardSize and mew.combat.boardSize()) or { width = 10, height = 10 }
    local occupied = occupiedMap or {}
    if not occupiedMap and mew.combat and type(mew.combat.all) == "function" then
        for _, f in ipairs(mew.combat.all()) do
            if f.tileX and f.tileY then
                occupied[f.tileX .. "," .. f.tileY] = true
            end
        end
    end

    local function pickFreeTile(prefX, startY, stepX)
        for dx = 0, sz.width - 1 do
            local x = prefX + dx * stepX
            if x >= 0 and x < sz.width then
                for dy = 0, sz.height - 1 do
                    local y = (startY + dy) % sz.height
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

    local prefX = (seat == 1) and 1 or math.max(2, sz.width - 2)
    local stepX = (seat == 1) and 1 or -1
    local faceX = (seat == 1) and 1 or -1
    local midY = math.max(1, math.floor(sz.height / 2) - 1)

    local count = 0
    for i, cat in ipairs(cats) do
        local catId = (type(cat) == "table") and cat.id or tonumber(cat)
        if catId then
            local tx, ty = pickFreeTile(prefX, (midY + i - 1) % sz.height, stepX)
            mew.combat.spawnRetiredCat(catId, tx, ty, seat, faceX, 0)
            count = count + 1
        end
    end
    return count
end

--- Spawn drafted P1 (faction=1, left) and P2 (faction=2, right) retired cats onto unoccupied tiles
--- (backwards-compatible with `tools/run_live_tests.py`).
function api.spawnDraftedTeams()
    if not state.draft then
        local ok, err = api.prepareAutoDraft()
        if not ok then return false, err end
    end
    local sz = (mew.combat and mew.combat.boardSize and mew.combat.boardSize()) or { width = 10, height = 10 }
    local occupied = {}
    for _, f in ipairs(mew.combat.all()) do
        if f.tileX and f.tileY then
            occupied[f.tileX .. "," .. f.tileY] = true
        end
    end

    resetMatchRuntimeState()
    local spawned1 = api.spawnTeam(state.draft.picks[1], 1, occupied)
    local spawned2 = api.spawnTeam(state.draft.picks[2], 2, occupied)
    local spawnedCount = spawned1 + spawned2
    mod.log(string.format("Queued %d drafted retired cat(s) for arena spawn (board %dx%d)",
        spawnedCount, sz.width, sz.height))
    return true, spawnedCount
end

local function isBoardReadyForSpawn()
    local sz = mew.combat and mew.combat.boardSize and mew.combat.boardSize() or nil
    local canSpawn = false
    if mew.combat and type(mew.combat.canSpawn) == "function" then
        canSpawn = select(1, mew.combat.canSpawn())
    end
    local inCombat = (mew.world and mew.world.isInCombat and mew.world.isInCombat()) or (sz ~= nil)
    return inCombat and canSpawn
end

--- Launch a clean VS arena match from explicit P1/P2 cat IDs, a `buildMatchConfig` table, or the active draft.
--- Passes the selected arena preset to `mew.vs.startMatch(p1, p2, mode, arena)` when available and falls back cleanly.
function api.startMatch(p1IdsOrCfg, p2Ids, mode, optsOrArena)
    local opts = {}
    if type(optsOrArena) == "string" and optsOrArena ~= "" then
        opts = { arena = optsOrArena }
    elseif type(optsOrArena) == "table" then
        opts = optsOrArena
    end

    local cfg = nil
    if type(p1IdsOrCfg) == "table" and (p1IdsOrCfg.p1Team or p1IdsOrCfg.p1Ids) then
        cfg = p1IdsOrCfg
        if type(p2Ids) == "string" and p2Ids ~= "" then
            opts = { arena = p2Ids }
        elseif type(p2Ids) == "table" then
            opts = p2Ids
        end
    elseif type(roster.buildMatchConfig) == "function" then
        cfg = roster.buildMatchConfig(p1IdsOrCfg, p2Ids, mode or state.mode, opts)
    end

    if not cfg or (#(cfg.p1Team or {}) == 0 and #(cfg.p2Team or {}) == 0 and #(cfg.p1Ids or {}) == 0 and #(cfg.p2Ids or {}) == 0) then
        local ok, err = api.prepareAutoDraft(opts and opts.rules or nil)
        if not ok then
            return false, err
        end
        cfg = state.matchConfig or {
            mode = mode or "hotseat",
            p1Ids = {},
            p2Ids = {},
            p1Team = state.draft.picks[1],
            p2Team = state.draft.picks[2],
            rules = state.rules,
            modifiers = state.rules.modifiers,
        }
    end

    local requestedArena = opts.arena or cfg.arena
    if type(requestedArena) == "string" and requestedArena ~= "" then
        api.setArena(requestedArena)
    end
    cfg.arena = state.arena

    state.matchConfig = cfg
    if type(mode) == "string" and mode ~= "" and mode ~= "idle" then
        state.mode = mode
    elseif cfg.mode and cfg.mode ~= "idle" then
        state.mode = cfg.mode
    elseif state.mode == "idle" then
        state.mode = "hotseat"
    end

    resetMatchRuntimeState()
    mew.rng.setIsolation(true)
    mew.sync.setAimIsolation(true)

    if not isBoardReadyForSpawn() then
        state.staged = true
        state.active = false
        updateHud()
        mod.log(string.format("Outside active combat board: VS match staged for next combat entry (arena=%s)",
            state.arena))
        return true, { staged = true, mode = state.mode, arena = state.arena }
    end

    state.staged = false
    state.active = true

    -- Prefer native clean VS arena launcher when available (`VsArena.cs`)
    if mew.vs and type(mew.vs.startMatch) == "function" then
        if type(mew.vs.setArena) == "function" then
            pcall(mew.vs.setArena, state.arena)
        end
        local p1Arg = (cfg.p1Ids and #cfg.p1Ids > 0) and cfg.p1Ids or (cfg.p1Team or {})
        local p2Arg = (cfg.p2Ids and #cfg.p2Ids > 0) and cfg.p2Ids or (cfg.p2Team or {})
        local ok, launched, countOrErr = pcall(mew.vs.startMatch, p1Arg, p2Arg, state.mode, state.arena)
        if not ok then
            ok, launched, countOrErr = pcall(mew.vs.startMatch, cfg)
        end
        if ok and launched ~= false then
            syncSpawnedFromBoard()
            updateHud()
            mod.log(string.format("Launched VS match via native mew.vs.startMatch() (mode=%s, arena=%s)",
                state.mode, state.arena))
            return true, countOrErr or (#p1Arg + #p2Arg)
        end
        mod.log("mew.vs.startMatch fallback (" .. tostring(launched or countOrErr) .. "), using spawnTeam")
    end

    if not opts or opts.clearArena ~= false then
        api.clearArena()
        state.active = true
    end

    local occupied = {}
    if mew.combat and type(mew.combat.all) == "function" then
        for _, f in ipairs(mew.combat.all()) do
            if f.tileX and f.tileY then
                occupied[f.tileX .. "," .. f.tileY] = true
            end
        end
    end

    local n1 = api.spawnTeam(cfg.p1Team or cfg.p1Ids, 1, occupied)
    local n2 = api.spawnTeam(cfg.p2Team or cfg.p2Ids, 2, occupied)
    updateHud()
    return true, n1 + n2
end

api.launchArena = api.startMatch

--- Start a local hotseat VS session (P1 vs P2 on one machine)
function api.startHotseat(rules)
    if type(rules) == "table" and type(rules.arena) == "string" and rules.arena ~= "" then
        api.setArena(rules.arena)
    end
    local ok, err = api.prepareAutoDraft(rules)
    if not ok then return false, err end
    resetMatchRuntimeState()
    state.active = true
    state.staged = false
    state.mode = "hotseat"
    state.localSeat = 1
    state.activeSeat = 1
    state.desyncs = 0
    state.desyncRecoveries = 0
    mew.rng.setIsolation(true)
    mew.sync.setAimIsolation(true)
    updateHud()
    mod.log("Hotseat VS mode active (arena=" .. state.arena .. ", RNG + aim-preview isolation ON)")
    return true
end

--- Start a TCP host VS session (P1)
function api.startNetHost(port, rules)
    if type(rules) == "table" and type(rules.arena) == "string" and rules.arena ~= "" then
        api.setArena(rules.arena)
    end
    local ok, err = api.prepareAutoDraft(rules)
    if not ok then return false, err end
    if not mew.net.host(port or 19420) then
        return false, "failed to bind TCP host port"
    end
    resetMatchRuntimeState()
    state.active = true
    state.staged = false
    state.mode = "net_host"
    state.localSeat = 1
    state.activeSeat = 1
    state.desyncs = 0
    state.desyncRecoveries = 0
    state.snapshotsSent = 0
    state.actionsSent = 0
    state.actionsRecv = 0
    mew.rng.setIsolation(true)
    mew.sync.setAimIsolation(true)
    updateHud()
    return true
end

--- Connect as TCP client VS session (P2). Accepts `(host, port, rules)` or `("host:port", rules)`.
function api.startNetClient(host, port, rules)
    if type(host) == "string" and type(port) == "table" and rules == nil then
        rules = port
        port = nil
    end
    if type(host) == "string" and port == nil then
        local hPart, pPart = string.match(host, "^([^:]+):(%d+)$")
        if hPart and pPart then
            host = hPart
            port = tonumber(pPart)
        end
    end
    if type(rules) == "table" then
        if type(rules.arena) == "string" and rules.arena ~= "" then
            api.setArena(rules.arena)
        end
        for k, v in pairs(rules) do state.rules[k] = v end
    end
    if not mew.net.connect(host or "127.0.0.1", port or 19420) then
        return false, "failed to connect to TCP VS host"
    end
    resetMatchRuntimeState()
    state.active = true
    state.staged = false
    state.mode = "net_client"
    state.localSeat = 2
    state.activeSeat = 1
    state.desyncs = 0
    state.desyncRecoveries = 0
    state.snapshotsSent = 0
    state.actionsSent = 0
    state.actionsRecv = 0
    mew.rng.setIsolation(true)
    mew.sync.setAimIsolation(true)
    updateHud()
    return true
end

api.joinNetHost = api.startNetClient

--- Cleanly reset locks, KO state, and turn hashes, and launch a rematch (optionally re-drafting or changing arena).
function api.rematch(opts)
    opts = opts or {}
    if type(opts.arena) == "string" and opts.arena ~= "" then
        api.setArena(opts.arena)
    end
    state.rematchCount = state.rematchCount + 1
    if opts.redraft then
        local ok, err = api.prepareAutoDraft(opts.rules)
        if not ok then return false, err end
    end

    if mew.net.isConnected() and not opts.fromPeer then
        mew.net.send("VS_REMATCH", string.format("round=%d;arena=%s;rng=%s",
            state.rematchCount, tostring(state.arena), tostring(mew.rng.hash())))
    end

    api.clearArena()
    state.active = true
    mew.rng.setIsolation(true)
    mew.sync.setAimIsolation(true)

    local ok, res = true, 0
    if isBoardReadyForSpawn() then
        if state.matchConfig then
            state.matchConfig.arena = state.arena
            ok, res = api.startMatch(state.matchConfig, { clearArena = true, arena = state.arena })
        elseif mew.vs and type(mew.vs.rematch) == "function" then
            local okNative, nativeRes = pcall(mew.vs.rematch)
            if okNative and nativeRes then
                syncSpawnedFromBoard()
                ok, res = true, nativeRes
            else
                ok, res = api.spawnDraftedTeams()
            end
        else
            ok, res = api.spawnDraftedTeams()
        end
    else
        state.staged = true
        state.active = false
    end

    mew.hooks.emit("hotseat_vs.rematch", {
        rematchCount = state.rematchCount,
        mode = state.mode,
        arena = state.arena,
    })
    updateHud()
    mod.log(string.format("Rematch #%d initialized (arena=%s)", state.rematchCount, state.arena))
    return ok, res
end

function api.stop()
    state.active = false
    state.staged = false
    state.matchEnded = false
    state.mode = "idle"
    mew.sync.resetLocks()
    mew.sync.setAimIsolation(false)
    mew.net.disconnect()
    mew.ui.setStatus("VS mode idle")
    mod.log("VS session stopped")
end

-- ============================================================================
-- Host-Authoritative Board Snapshots & Desync Recovery (`VS_SNAPSHOT`)
-- ============================================================================

--- Encode an authoritative `MTMB` board + RNG snapshot on the host and transmit `VS_SNAPSHOT`.
function api.broadcastSnapshot()
    if not mew.sync or type(mew.sync.encodeSnapshot) ~= "function" then
        return false, "encodeSnapshot unavailable"
    end

    local ok, snapHex = pcall(mew.sync.encodeSnapshot)
    if (not ok or type(snapHex) ~= "string" or #snapHex == 0)
        and type(mew.sync.captureSnapshot) == "function" then
        local okCap, snapObj = pcall(mew.sync.captureSnapshot, state.turnIndex)
        if okCap and snapObj ~= nil then
            ok, snapHex = pcall(mew.sync.encodeSnapshot, snapObj)
        end
    end
    if not ok or type(snapHex) ~= "string" or #snapHex == 0 then
        return false, "failed to encode board snapshot"
    end
    if not mew.net or not mew.net.isConnected() then
        return false, "network transport not connected"
    end

    local sent = false
    if type(mew.net.sendTyped) == "function" then
        sent = mew.net.sendTyped("VS_SNAPSHOT", snapHex, false)
    elseif type(mew.net.send) == "function" then
        sent = mew.net.send("VS_SNAPSHOT", snapHex)
    end
    if sent then
        state.snapshotsSent = state.snapshotsSent + 1
        mod.log(string.format("[Net->] Sent VS_SNAPSHOT (%d hex chars, turn=%d)",
            #snapHex, state.turnIndex))
        return true, snapHex
    end
    return false, "failed to send VS_SNAPSHOT"
end

--- Verify an incoming host `VS_SNAPSHOT` via `mew.sync.diffSnapshot` and heal drift via `mew.sync.applyHostSnapshot`.
function api.handleSnapshot(rawPayload, isBinary, rawHex)
    if not mew.sync then
        return false, "mew.sync unavailable"
    end

    local snapHex = (isBinary and type(rawHex) == "string" and #rawHex > 0) and rawHex or rawPayload or ""
    if type(snapHex) ~= "string" or #snapHex == 0 then
        return false, "empty VS_SNAPSHOT payload"
    end
    if string.sub(snapHex, 1, 4) == "MTMB" then
        snapHex = (string.gsub(snapHex, ".", function(c)
            return string.format("%02X", string.byte(c))
        end))
    end

    local inSync = false
    local diffReport = nil
    if type(mew.sync.diffSnapshot) == "function" then
        local okDiff, diff = pcall(mew.sync.diffSnapshot, snapHex)
        if okDiff and type(diff) == "table" then
            diffReport = diff
            if diff.error then
                mod.log("[Net<-] WARN: diffSnapshot rejected VS_SNAPSHOT: " .. tostring(diff.error))
                return false, tostring(diff.error)
            end
            inSync = (diff.inSync == true)
        elseif okDiff and type(diff) == "boolean" then
            inSync = diff
        elseif not okDiff then
            mod.log("[Net<-] WARN: diffSnapshot threw: " .. tostring(diff))
        end
    end

    if inSync then
        mod.log("[Net<-] VS_SNAPSHOT checked: peer board & RNG already in sync")
        return true, { inSync = true, applied = false, converged = true }
    end

    if type(mew.sync.applyHostSnapshot) ~= "function" then
        return false, "applyHostSnapshot unavailable"
    end

    local okApply, res = pcall(mew.sync.applyHostSnapshot, snapHex)
    if not okApply or res == nil or res == false then
        mod.log("[Net<-] WARN: applyHostSnapshot failed: " .. tostring(res))
        return false, tostring(res or "applyHostSnapshot failed")
    end

    state.desyncRecoveries = state.desyncRecoveries + 1
    local converged = (type(res) == "table") and (res.converged ~= false) or (res == true)
    local unitsCorrected = (type(res) == "table" and tonumber(res.unitsCorrected)) or 0
    local rngRestored = (type(res) == "table" and res.rngRestored ~= nil) and res.rngRestored or true
    local hashBefore = (type(res) == "table" and res.hashBefore) or "unknown"
    local hashAfter = (type(res) == "table" and res.hashAfter)
        or (mew.sync.boardHash and select(1, mew.sync.boardHash())) or "unknown"
    local targetHash = (type(res) == "table" and res.targetHash) or hashAfter
    local summary = (type(res) == "table" and res.summary) or tostring(res)

    mod.log(string.format(
        "[Net<-] VS_SNAPSHOT recovery #%d: converged=%s unitsCorrected=%d rngRestored=%s board=%s->%s (target=%s) | %s",
        state.desyncRecoveries, tostring(converged), unitsCorrected, tostring(rngRestored),
        tostring(hashBefore), tostring(hashAfter), tostring(targetHash), tostring(summary)))

    mew.hooks.emit("hotseat_vs.desyncRecovered", {
        desyncRecoveries = state.desyncRecoveries,
        converged = converged,
        unitsCorrected = unitsCorrected,
        rngRestored = rngRestored,
        hashBefore = hashBefore,
        hashAfter = hashAfter,
        targetHash = targetHash,
        diff = diffReport,
    })
    updateHud()
    return true, res
end

-- ============================================================================
-- Portable Action Sync Helpers (`MTMA` v1 pointer-free codec)
-- ============================================================================

--- Encode a local player `combat.requestAction` context into a pointer-free `MTMA` v1 hex packet.
function api.encodeDecision(ctx)
    if not mew.sync or type(mew.sync.encodeAction) ~= "function" then
        return nil
    end

    local actorIndex = -1
    local actorSaveId = "0"
    local tracked = ctx.charPtr and state.spawned[ctx.charPtr] or nil
    if tracked and tracked.catId then
        actorSaveId = tostring(tracked.catId)
    end
    if mew.combat and type(mew.combat.all) == "function" then
        for idx, f in ipairs(mew.combat.all()) do
            if f.ptr == ctx.charPtr or f.name == ctx.actor then
                actorIndex = idx - 1
                break
            end
        end
    end

    local abilityGonName = ctx.abilityGonName or ctx.abilityName or ""
    local ok, hex = pcall(mew.sync.encodeAction, {
        actionKind = ctx.kind or 3,
        slotKind = ctx.slotKind or -1,
        slotIndex = ctx.slotIndex or -1,
        abilityGonName = abilityGonName,
        actorIndex = actorIndex,
        actorSaveId = actorSaveId,
        tileX = ctx.tileX or 0,
        tileY = ctx.tileY or 0,
        orientX = ctx.orientX or 0,
        orientY = ctx.orientY or 0,
        facingX = ctx.facingX or 0,
        facingY = ctx.facingY or 0,
        rngHashBefore = ctx.rngHash,
    })
    if ok and type(hex) == "string" and #hex > 0 then
        return hex
    end
    return nil
end

--- Decode & apply a pointer-free `MTMA` v1 hex packet (or table) via `mew.sync.injectPortableAction`
--- when available, falling back cleanly to `mew.sync.decodeAction` + `mew.sync.injectAction`.
function api.applyPortableAction(mtmaHex, fallbackActor)
    if not mew.sync then
        return false, "mew.sync unavailable"
    end

    local decoded = nil
    if type(mtmaHex) == "table" then
        decoded = mtmaHex
    elseif type(mtmaHex) == "string" and #mtmaHex > 0 and type(mew.sync.decodeAction) == "function" then
        local okDec, resDec = pcall(mew.sync.decodeAction, mtmaHex)
        if okDec and type(resDec) == "table" then
            decoded = resDec
        end
    end

    if type(mew.sync.injectPortableAction) == "function" then
        local okInj, injRes = pcall(mew.sync.injectPortableAction, mtmaHex, fallbackActor)
        if okInj and injRes ~= false and injRes ~= nil then
            return true, decoded or injRes
        end
    end

    if type(decoded) ~= "table" then
        return false, "corrupt or invalid MTMA packet"
    end

    local target = fallbackActor or ""
    if (target == nil or target == "") and mew.combat and type(mew.combat.all) == "function" then
        local list = mew.combat.all()
        local idx = (decoded.actorIndex or -1) + 1
        if idx >= 1 and idx <= #list then
            target = list[idx].ptr or list[idx].name
        end
    end
    if target == nil or target == "" then
        for ptr, info in pairs(state.spawned) do
            if tostring(info.catId) == tostring(decoded.actorSaveId) then
                target = ptr
                break
            end
        end
    end
    if target == nil or target == "" then
        target = mew.combat.activeFighter()
    end

    local kind = decoded.actionKind or 3
    local ox = decoded.orientX or 0
    local oy = decoded.orientY or 0
    if kind == 3 and (decoded.facingX or 0) ~= 0 then
        ox = decoded.facingX or 0
        oy = decoded.facingY or 0
    end
    local abilitySpec = (decoded.abilityGonName and decoded.abilityGonName ~= "")
        and decoded.abilityGonName or "0x0"

    mew.sync.injectAction(target, kind, decoded.tileX or 0, decoded.tileY or 0, ox, oy, abilitySpec)
    return true, decoded
end

-- ============================================================================
-- Live KO, Telemetry & Match-End Winner Tracking
-- ============================================================================

local function recordKoOnce(ptrOrKey, seat, catId, name, killer)
    local key = tostring(ptrOrKey or name or ("ko_" .. tostring(#state.koFeed + 1)))
    if state.koKeys[key] then
        return false
    end
    state.koKeys[key] = true
    if ptrOrKey and state.spawned[ptrOrKey] then
        state.spawned[ptrOrKey].koLogged = true
    end
    table.insert(state.koFeed, {
        seat = seat or 0,
        catId = catId,
        name = name,
        killer = killer,
        turn = state.turnIndex,
    })
    state.kos = #state.koFeed
    return true
end

local function declareMatchWinner(winnerSeat, reason, rawWinnerTeam)
    if state.matchEnded then
        return state.winnerSeat
    end
    syncRoundsFromEngine()
    if state.turnIndex > 0 and state.roundsCompleted == 0 then
        state.roundsCompleted = 1
    end
    state.matchEnded = true
    state.winnerSeat = winnerSeat
    state.winnerTeam = rawWinnerTeam or winnerSeat or 0
    state.winnerReason = reason or "ko_elimination"
    mew.sync.resetLocks()

    mod.log(string.format(
        "VS MATCH ENDED: Player %d wins (%s) on arena '%s' after %d turn(s) / %d round(s) (dmg=%d, kos=%d)!",
        winnerSeat, state.winnerReason, state.arena, state.turnIndex,
        state.roundsCompleted, state.damageEvents, state.kos))
    mew.hooks.emit("hotseat_vs.matchEnded", {
        winnerSeat = winnerSeat,
        winnerTeam = state.winnerTeam,
        reason = state.winnerReason,
        arena = state.arena,
        turns = state.turnIndex,
        roundsCompleted = state.roundsCompleted,
        damageEvents = state.damageEvents,
        kos = state.kos,
        desyncRecoveries = state.desyncRecoveries,
        rematchCount = state.rematchCount,
        koFeed = state.koFeed,
        mode = state.mode,
    })
    updateHud()
    return winnerSeat
end

function api.checkWinner(triggerSource)
    if not state.active or state.matchEnded then
        return state.winnerSeat
    end

    if mew.combat and type(mew.combat.all) == "function" then
        for _, f in ipairs(mew.combat.all()) do
            local tracked = state.spawned[f.ptr]
            if tracked and not tracked.koLogged and (f.isDead or (f.hp or 0) <= 0) then
                if recordKoOnce(f.ptr, tracked.seat, tracked.catId, tracked.name, nil) then
                    mod.log(string.format("[KO] P%d '%s' (#%s) knocked out on turn %d",
                        tracked.seat, tostring(tracked.name), tostring(tracked.catId), state.turnIndex))
                end
            end
        end
    end

    local alive1, alive2, tracked1, tracked2 = countAliveBySeat()
    if tracked1 > 0 and tracked2 > 0 then
        if alive1 == 0 and alive2 > 0 then
            return declareMatchWinner(2, triggerSource or "ko_elimination", 2)
        elseif alive2 == 0 and alive1 > 0 then
            return declareMatchWinner(1, triggerSource or "ko_elimination", 1)
        elseif alive1 == 0 and alive2 == 0 then
            return declareMatchWinner(1, "double_ko_tiebreak", 3)
        end
    end
    return nil
end

-- ============================================================================
-- Combat, VS Arena & Network Hook Subscriptions
-- ============================================================================

-- Sync telemetry & arena preset when a match is launched directly through `mew.vs.startMatch`
mod.postfix("vs.matchStarted", function(ctx)
    if type(ctx) == "table" then
        if type(ctx.arena) == "string" and ctx.arena ~= "" then
            state.arena = ctx.arena
        end
        if not state.active then
            resetMatchRuntimeState()
            state.active = true
            state.staged = false
            if type(ctx.mode) == "string" and ctx.mode ~= "" and state.mode == "idle" then
                state.mode = ctx.mode
            end
        end
    end
    syncSpawnedFromBoard()
    updateHud()
end, 50)

-- Track spawned session clones and apply control locks in network mode
mod.postfix("combat.catSpawned", function(ctx)
    if ctx.ok then
        local seat = (ctx.faction == 1) and 1 or 2
        state.spawned[ctx.ptr] = {
            seat = seat,
            catId = ctx.catId,
            name = ctx.name,
            koLogged = false,
        }
        mod.log(string.format("Arena clone live: P%d '%s' (#%d) @ (%d,%d) faction=%d ptr=%s",
            seat, tostring(ctx.name), ctx.catId, ctx.tileX, ctx.tileY, ctx.faction, tostring(ctx.ptr)))
        if state.mode == "net_host" or state.mode == "net_client" then
            mew.sync.setControlLock(ctx.ptr, seat ~= state.localSeat)
        end
        if state.rules.modifiers and #state.rules.modifiers > 0 then
            roster.applyArenaModifiers(state.rules.modifiers, { hpCap = 12 })
        end
        updateHud()
    else
        mod.log("Arena spawn failed for #" .. tostring(ctx.catId) .. ": " .. tostring(ctx.error))
    end
end, 50)

-- Non-preview damage telemetry (`combat.receiveDamage`)
mod.postfix("combat.receiveDamage", function(ctx)
    if not state.active or state.matchEnded then return end
    if type(ctx) == "table" and (ctx.isPreview or ctx.speculative) then
        return
    end
    state.damageEvents = state.damageEvents + 1
end, 55)

-- Instant KO tracking on `combat.characterDie`
mod.postfix("combat.characterDie", function(ctx)
    if not state.active or state.matchEnded then return end
    local ptr = type(ctx) == "table" and (ctx.charPtr or ctx.ptr) or nil
    local tracked = ptr and state.spawned[ptr] or nil
    local seat = (tracked and tracked.seat)
        or (type(ctx) == "table" and ctx.faction == 2 and 2)
        or 1
    local catId = (tracked and tracked.catId) or (type(ctx) == "table" and ctx.saveId) or 0
    local name = (tracked and tracked.name) or (type(ctx) == "table" and (ctx.name or ctx.charName)) or "unit"
    local killer = type(ctx) == "table" and (ctx.killer or ctx.killerName) or nil

    if recordKoOnce(ptr or name, seat, catId, name, killer) then
        mod.log(string.format("[KO] P%d '%s' slain by %s on turn %d (kos=%d)",
            seat, tostring(name), tostring(killer or "unknown"), state.turnIndex, state.kos))
    end
    api.checkWinner("characterDie")
end, 55)

-- Native `VsArena` match-victory resolution (`vs.matchEnded`)
mod.postfix("vs.matchEnded", function(ctx)
    if type(ctx) ~= "table" then return end
    if type(ctx.roundCount) == "number" and ctx.roundCount > state.roundsCompleted then
        state.roundsCompleted = ctx.roundCount
    end
    local wt = tonumber(ctx.winnerTeam) or 0
    if wt == 1 or wt == 2 then
        state.active = true
        declareMatchWinner(wt, "vs.matchEnded", wt)
    elseif wt == 3 then
        state.active = true
        declareMatchWinner(1, "vs.matchEnded_draw", 3)
    end
end, 55)

-- Native battle-end resolution on `combat.fightEnd`
mod.postfix("combat.fightEnd", function(ctx)
    if not state.active or state.matchEnded then return end
    if ctx.winningFaction == 1 or ctx.winningFaction == 2 then
        declareMatchWinner(ctx.winningFaction, "fightEnd", ctx.winningFaction)
    else
        api.checkWinner("fightEnd")
    end
end, 55)

mod.postfix("combat.beginTurn", function(ctx)
    if not state.active then return end
    state.activeSeat = (ctx.faction == 2) and 2 or 1
    syncRoundsFromEngine()
    updateHud()
end, 60)

mod.postfix("combat.endTurn", function(_ctx)
    if not state.active or state.matchEnded then return end
    if not syncRoundsFromEngine() then
        state.roundsCompleted = state.roundsCompleted + 1
    elseif state.roundsCompleted == 0 then
        state.roundsCompleted = 1
    end
    api.checkWinner("endTurn")
end, 60)

-- Per-turn determinism checksum, auto-launch staged matches, & TCP hash exchange
mod.postfix("combat.nextTurn", function(ctx)
    if state.staged and isBoardReadyForSpawn() then
        api.startMatch(state.matchConfig)
    end
    if not state.active then return end
    state.turnIndex = ctx.turnIndex or (state.turnIndex + 1)
    syncRoundsFromEngine()

    local rec = state.turnHashes[state.turnIndex] or {}
    rec.localBoard = ctx.boardHash
    rec.localRng = ctx.rngHash
    state.turnHashes[state.turnIndex] = rec

    if (state.mode == "net_host" or state.mode == "net_client") and mew.net.isConnected() then
        local payload = string.format("turn=%d;board=%s;rng=%s;units=%d",
            state.turnIndex, tostring(ctx.boardHash), tostring(ctx.rngHash), tonumber(ctx.combatantCount) or 0)
        mew.net.send("VS_SYNC_HASH", payload)
    end
    api.checkWinner("nextTurn")
    updateHud()
end, 60)

-- Broadcast local player decisions over TCP using pointer-free MTMA packet + legacy KV fields
mod.postfix("combat.requestAction", function(ctx)
    if not state.active or (state.mode ~= "net_host" and state.mode ~= "net_client") or not mew.net.isConnected() then return end
    local mtmaHex = api.encodeDecision(ctx)
    local payload = string.format("actor=%s;kind=%d;tx=%d;ty=%d;ox=%d;oy=%d;fx=%d;fy=%d;abil=%s",
        tostring(ctx.actor), ctx.kind, ctx.tileX, ctx.tileY,
        ctx.orientX, ctx.orientY, ctx.facingX or 0, ctx.facingY or 0,
        tostring(ctx.abilityGonName or ctx.abilityPtr or "0x0"))
    if mtmaHex then
        payload = payload .. ";mtma=" .. mtmaHex
    end
    if mew.net.send("VS_ACTION", payload) then
        state.actionsSent = state.actionsSent + 1
        mod.log("[Net->] VS_ACTION " .. payload)
    end
end, 60)

-- TCP lifecycle & message handlers (only active during VS network sessions so Co-op / other net mods coexist cleanly)
mod.prefix("net.connected", function(ctx)
    if state.mode ~= "net_host" and state.mode ~= "net_client" then return end
    mod.log("[Net] Connected to peer " .. tostring(ctx.remote))
    local rh = mew.rng.hash()
    local bh, cnt = mew.sync.boardHash()
    local draftStr = state.draft and state.draft:summary() or "none"
    mew.net.send("VS_HELLO", string.format("ver=%s;seat=%d;arena=%s;rng=%s;board=%s;units=%d;draft=%s",
        mew.version, state.localSeat, state.arena, rh, bh, cnt, draftStr))
    updateHud()
end, 50)

mod.prefix("net.message", function(ctx)
    if state.mode ~= "net_host" and state.mode ~= "net_client" then return end
    if ctx.type == "VS_ACTION_MTMA" then
        state.actionsRecv = state.actionsRecv + 1
        local hex = ctx.isBinary and ctx.rawHex or ctx.payload
        local ok, res = api.applyPortableAction(hex, nil)
        mod.log(string.format("[Net<-] VS_ACTION_MTMA ok=%s (%s)", tostring(ok), tostring(res)))
        updateHud()
        return
    end

    if ctx.type == "VS_SNAPSHOT" then
        api.handleSnapshot(ctx.payload, ctx.isBinary, ctx.rawHex)
        return
    end

    local kv = parseKv(ctx.payload)
    if ctx.type == "VS_HELLO" then
        if kv.arena and kv.arena ~= "" and state.localSeat == 2 then
            api.setArena(kv.arena)
        end
        mod.log(string.format("[Net<-] VS_HELLO seat=%s ver=%s arena=%s rng=%s board=%s",
            tostring(kv.seat), tostring(kv.ver), tostring(kv.arena or state.arena),
            tostring(kv.rng), tostring(kv.board)))
        if mew.net.role() == "connected_host" then
            mew.net.send("VS_ACK", string.format("status=ok;arena=%s;rng=%s", state.arena, mew.rng.hash()))
        end
    elseif ctx.type == "VS_ACK" then
        if kv.arena and kv.arena ~= "" and state.localSeat == 2 then
            api.setArena(kv.arena)
        end
    elseif ctx.type == "VS_SYNC_HASH" then
        local turn = tonumber(kv.turn) or 0
        local rec = state.turnHashes[turn] or {}
        rec.peerBoard = kv.board
        rec.peerRng = kv.rng
        state.turnHashes[turn] = rec

        local localBoard = rec.localBoard or (mew.sync and mew.sync.boardHash and select(1, mew.sync.boardHash()))
        local localRng = rec.localRng or (mew.rng and mew.rng.hash and mew.rng.hash())
        local boardMismatch = (localBoard ~= nil and rec.peerBoard ~= nil and localBoard ~= rec.peerBoard)
        local rngMismatch = (localRng ~= nil and rec.peerRng ~= nil and localRng ~= rec.peerRng)

        if boardMismatch or rngMismatch then
            state.desyncs = state.desyncs + 1
            mod.log(string.format("[Net] DESYNC turn=%d local=(%s/%s) peer=(%s/%s)",
                turn, tostring(localBoard), tostring(localRng),
                tostring(rec.peerBoard), tostring(rec.peerRng)))
            local isHost = (state.mode == "net_host")
                or (mew.net and type(mew.net.role) == "function" and mew.net.role() == "connected_host")
            if isHost then
                api.broadcastSnapshot()
            end
        else
            mod.log(string.format("[Net<-] VS_SYNC_HASH turn=%d OK (%s/%s)",
                turn, tostring(kv.board), tostring(kv.rng)))
        end
    elseif ctx.type == "VS_ACTION" then
        state.actionsRecv = state.actionsRecv + 1
        if kv.mtma and kv.mtma ~= "" then
            local ok, decodedOrErr = api.applyPortableAction(kv.mtma, kv.actor)
            if ok then
                mod.log(string.format("[Net<-] Queued portable MTMA VS_ACTION actor='%s' kind=%s tile=(%s,%s)",
                    tostring(kv.actor),
                    tostring(type(decodedOrErr) == "table" and decodedOrErr.actionKind or "?"),
                    tostring(type(decodedOrErr) == "table" and decodedOrErr.tileX or "?"),
                    tostring(type(decodedOrErr) == "table" and decodedOrErr.tileY or "?")))
                updateHud()
                return
            end
            mod.log("[Net<-] WARN: MTMA decode failed (" .. tostring(decodedOrErr) .. "), falling back to KV")
        end

        local actor = kv.actor or ""
        local kind = tonumber(kv.kind) or 3
        local tx = tonumber(kv.tx) or 0
        local ty = tonumber(kv.ty) or 0
        local ox = tonumber(kv.ox) or 0
        local oy = tonumber(kv.oy) or 0
        local abil = kv.abil or "0x0"
        if kind == 3 and (tonumber(kv.fx) or 0) ~= 0 then
            ox = tonumber(kv.fx) or 0
            oy = tonumber(kv.fy) or 0
        end
        mew.sync.injectAction(actor, kind, tx, ty, ox, oy, abil)
        mod.log(string.format("[Net<-] Queued VS_ACTION actor='%s' kind=%d tile=(%d,%d)",
            actor, kind, tx, ty))
    elseif ctx.type == "VS_REMATCH" then
        mod.log("[Net<-] Peer requested VS_REMATCH (round=" .. tostring(kv.round) .. ")")
        api.rematch({ fromPeer = true, arena = kv.arena })
    end
    updateHud()
end, 50)

mod.prefix("net.disconnected", function(ctx)
    mod.log("[Net] Peer disconnected: " .. tostring(ctx.remote))
    updateHud()
end, 50)

mod.registerApi("hotseat_vs", api)
local ok, draftOrErr = api.prepareAutoDraft()
if ok then
    mod.log("Ready v" .. mod.version .. " (arena=" .. state.arena .. ", sample auto-draft: " .. draftOrErr:summary() .. ")")
else
    mod.log("Ready v" .. mod.version .. " (arena=" .. state.arena .. ", " .. tostring(draftOrErr) .. ")")
end
