-- coop_campaign/init.lua v0.1.0
-- Open-source, mod-compatible 2-4 player Co-op Campaign package for ModTheMew.
-- Built strictly on public campaign hooks and multiplayer primitives:
--   - Shared-House ("shared") and Separate-House ("separate") session-cloned cat runs
--   - Framed TCP (`mew.net`) + optional Steam P2P (`mew.net.p2p`) transport
--   - Seat ownership, turn-lock (`mew.sync.setTurnLock` / `setControlLock`), and MTMA action sync
--   - Host-authoritative board-state snapshot recovery (`mew.sync.encodeSnapshot` / `applyHostSnapshot`)
--   - Campaign screen sync (`adventureBox`, `map`, `shop`, `levelUp`, `worldEvent`, `house`, `save`, `ui`)
--   - Non-destructive `mod.storage` post-run reconciliation (zero `.sav` mutation)
--   - Fault-isolated third-party `COOP_MOD_SYNC` multiplayer channel API

local protocol = mod.include("protocol.lua")

local DEFAULT_PORT = 19460
local MAX_RECONCILE_HISTORY = 50

local DEFAULT_CONFIG = {
    houseMode = protocol.HOUSE_SHARED,
    defaultPort = DEFAULT_PORT,
    playerName = "Player1",
    autoCorrectDesync = true,
    maxPlayers = 2,
    useP2p = false,
}

local fallbackConfig = {}
local fallbackStorage = {
    reconcileHistory = {},
    lastReconcile = nil,
}

local function cloneTable(val)
    if type(val) ~= "table" then
        return val
    end
    local copy = {}
    for k, v in pairs(val) do
        copy[k] = cloneTable(v)
    end
    return copy
end

local function hasConfigStore()
    return type(mod) == "table" and mod.config ~= nil
end

local function hasStorageStore()
    return type(mod) == "table" and mod.storage ~= nil
end

if hasConfigStore() and type(mod.config.defaults) == "function" then
    pcall(mod.config.defaults, DEFAULT_CONFIG)
end

local function readConfig(key, defaultVal)
    if hasConfigStore() then
        local ok, val = pcall(function()
            if type(mod.config.get) == "function" then
                return mod.config.get(key, nil)
            end
            return mod.config[key]
        end)
        if ok and val ~= nil then
            return cloneTable(val)
        end
    end
    if fallbackConfig[key] ~= nil then
        return cloneTable(fallbackConfig[key])
    end
    return cloneTable(defaultVal)
end

local function writeConfig(key, val)
    fallbackConfig[key] = cloneTable(val)
    if hasConfigStore() then
        local ok = pcall(function()
            if type(mod.config.set) == "function" then
                mod.config.set(key, val)
            else
                mod.config[key] = val
            end
        end)
        return ok
    end
    return true
end

local function readStorage(key, defaultVal)
    if hasStorageStore() then
        local ok, val = pcall(function()
            if type(mod.storage.get) == "function" then
                return mod.storage.get(key, nil)
            end
            return mod.storage[key]
        end)
        if ok and val ~= nil then
            return cloneTable(val)
        end
    end
    if fallbackStorage[key] ~= nil then
        return cloneTable(fallbackStorage[key])
    end
    return cloneTable(defaultVal)
end

local function writeStorage(key, val)
    fallbackStorage[key] = cloneTable(val)
    if hasStorageStore() then
        local ok = pcall(function()
            if type(mod.storage.set) == "function" then
                mod.storage.set(key, val)
            else
                mod.storage[key] = val
            end
        end)
        return ok
    end
    return true
end

local function clampSeat(seat, maxSeats)
    local limit = maxSeats or protocol.MAX_PLAYERS
    local n = tonumber(seat)
    if not n then
        return nil
    end
    n = math.floor(n)
    if n < 1 or n > limit then
        return nil
    end
    return n
end

-- ============================================================================
-- Session & Campaign Runtime State
-- ============================================================================

local modSyncHandlers = {} -- [modId] = { fn = handlerFn, errors = 0, sent = 0, recv = 0 }

local state = {
    active = false,
    role = "idle",               -- "idle", "host", "client"
    transport = "idle",          -- "idle", "tcp", "p2p"
    port = readConfig("defaultPort", DEFAULT_PORT),
    inviteCode = "",
    houseMode = readConfig("houseMode", protocol.HOUSE_SHARED),
    maxPlayers = readConfig("maxPlayers", 2),
    playerName = readConfig("playerName", "Player1"),
    autoCorrectDesync = readConfig("autoCorrectDesync", true),
    localSeat = 1,
    hostSeat = 1,
    nextAssignSeat = 2,
    activeTurnSeat = 1,
    turnLocked = false,
    applyingRemote = false,      -- Re-entrancy guard preventing remote packets from re-broadcasting
    players = {},                -- [seat] = playerName
    peerSeats = {},              -- [remoteEndpoint] = seat
    catOwners = {},              -- [seat] = { catSaveIdStr, ... }
    ownerByCat = {},             -- [catSaveIdStr] = seat
    ownerByName = {},            -- [catName] = seat
    remoteBlobs = {},            -- [key] = { seat, catId, saveId, catName, blobHex, slotIndex, tileX, tileY, spawnedPtr }
    spawnedClones = {},          -- [charPtr] = { seat, catId, saveId, name, tileX, tileY }
    adventureSlots = {},         -- [slotIndex] = { seat, catId, catName }
    adventureDeparted = false,
    mapVoteRound = 1,
    mapVotes = {},               -- [seat] = nodeId
    selectedMapNode = nil,
    currentScene = "",
    currentDay = 0,
    runCounter = 0,
    runActive = false,
    runLoot = {},                -- itemId[] accumulated during the active co-op run
    runCatStats = {},            -- [catKey] = { seat, catId, catName, xpDelta, levelsGained, koCount, endHp, maxHp, learnedSpells }
    turnIndex = 0,
    turnHashes = {},             -- [turnIndex] = { boardHash, rngHash, unitCount, peers = { [seat] = { boardHash, rngHash } } }
    desyncs = 0,
    desyncRecoveries = 0,
    snapshotsSent = 0,
    snapshotsApplied = 0,
    actionsSent = 0,
    actionsRecv = 0,
    campaignEventsSent = 0,
    campaignEventsRecv = 0,
    modSyncSeq = 0,
    modSyncSent = 0,
    modSyncRecv = 0,
}

--- Execute `fn(...)` under the remote-application re-entrancy guard so hooked campaign or
--- combat callbacks triggered while applying remote packets never echo back onto the wire.
local function withRemoteGuard(fn, ...)
    local prev = state.applyingRemote
    state.applyingRemote = true
    local ok, res1, res2 = pcall(fn, ...)
    state.applyingRemote = prev
    if not ok then
        mod.log("WARN: remote handler error: " .. tostring(res1))
        return false, res1
    end
    return true, res1, res2
end

local function isTransportConnected()
    if state.transport == "p2p" then
        if mew and mew.net and mew.net.p2p and type(mew.net.p2p.status) == "function" then
            return state.active
        end
    end
    if mew and mew.net and type(mew.net.isConnected) == "function" then
        return mew.net.isConnected()
    end
    return false
end

local function sendWire(msgType, payload)
    if not state.active then
        return false
    end
    local sent = false
    if state.transport == "p2p" and mew and mew.net and mew.net.p2p and type(mew.net.p2p.send) == "function" then
        local frame = protocol.packEnvelope(msgType, payload)
        local ok, res = pcall(mew.net.p2p.send, frame, 0, false)
        sent = ok and (res == true)
    end
    if not sent and mew and mew.net and type(mew.net.send) == "function" then
        local ok, res = pcall(mew.net.send, msgType, payload)
        sent = ok and (res == true)
    end
    return sent
end

local function countPlayers()
    local n = 0
    for s = 1, protocol.MAX_PLAYERS do
        if state.players[s] then
            n = n + 1
        end
    end
    return math.max(1, n)
end

local function countAssignedCats()
    local n = 0
    for _, _ in pairs(state.ownerByCat) do
        n = n + 1
    end
    return n
end

local function countModSyncChannels()
    local n = 0
    for _, _ in pairs(modSyncHandlers) do
        n = n + 1
    end
    return n
end

local function setLocalTurnLock(locked, actorPtrOrName)
    state.turnLocked = (locked == true)
    if mew and mew.sync then
        if type(mew.sync.setTurnLock) == "function" then
            pcall(mew.sync.setTurnLock, state.turnLocked)
        end
        if actorPtrOrName and actorPtrOrName ~= "" and type(mew.sync.setControlLock) == "function" then
            pcall(mew.sync.setControlLock, actorPtrOrName, state.turnLocked)
        end
    end
end

local function updateHud()
    if not mew or not mew.ui or type(mew.ui.setStatus) ~= "function" then
        return
    end
    if not state.active then
        mew.ui.setStatus("Co-op Campaign: idle")
        return
    end
    local lockTag = state.turnLocked and "LOCKED" or "LOCAL"
    local summary = string.format(
        "Co-op [%s/%s | %s] Seat=P%d/%d Turn=P%d(%s) | Cats=%d | Desync=%d(Fixed=%d) | ModCh=%d",
        state.role,
        state.transport,
        state.houseMode,
        state.localSeat,
        state.maxPlayers,
        state.activeTurnSeat,
        lockTag,
        countAssignedCats(),
        state.desyncs,
        state.desyncRecoveries,
        countModSyncChannels()
    )
    mew.ui.setStatus(summary)
end

local function broadcastSeatState()
    if state.role ~= "host" or not state.active then
        return false
    end
    local payload = protocol.buildSeat({
        assignedSeat = state.nextAssignSeat,
        hostSeat = state.hostSeat,
        houseMode = state.houseMode,
        maxPlayers = state.maxPlayers,
        players = state.players,
        catOwners = state.catOwners,
    })
    return sendWire(protocol.MSG.SEAT, payload)
end

local function parseHostAndPort(addrStr, defaultHost, defaultPort)
    local host = defaultHost or "127.0.0.1"
    local port = defaultPort or DEFAULT_PORT
    if type(addrStr) ~= "string" or addrStr == "" then
        return host, port
    end
    local trimmed = string.gsub(addrStr, "^%s+", "")
    trimmed = string.gsub(trimmed, "%s+$", "")
    if string.sub(string.upper(trimmed), 1, 6) == "MTM-T-" then
        trimmed = string.sub(trimmed, 7)
    end
    local colonPos = string.find(trimmed, ":", 1, true)
    if colonPos and colonPos > 1 then
        host = string.sub(trimmed, 1, colonPos - 1)
        local parsedPort = tonumber(string.sub(trimmed, colonPos + 1))
        if parsedPort and parsedPort > 0 and parsedPort <= 65535 then
            port = math.floor(parsedPort)
        end
    else
        host = trimmed
    end
    return host, port
end

local function isBoardReadyForSpawn()
    local sz = (mew and mew.combat and type(mew.combat.boardSize) == "function") and mew.combat.boardSize() or nil
    local canSpawn = false
    if mew and mew.combat and type(mew.combat.canSpawn) == "function" then
        canSpawn = select(1, mew.combat.canSpawn())
    end
    local inCombat = (mew and mew.world and type(mew.world.isInCombat) == "function" and mew.world.isInCombat()) or (sz ~= nil)
    return inCombat and canSpawn
end

local function pickAlliedSpawnTile(preferredX, preferredY, slotIndex)
    local sz = (mew and mew.combat and type(mew.combat.boardSize) == "function" and mew.combat.boardSize())
        or { width = 10, height = 10 }
    local occupied = {}
    if mew and mew.combat and type(mew.combat.all) == "function" then
        for _, f in ipairs(mew.combat.all()) do
            if f.tileX and f.tileY then
                occupied[tostring(f.tileX) .. "," .. tostring(f.tileY)] = true
            end
        end
    end

    if preferredX and preferredY and preferredX >= 0 and preferredY >= 0 then
        local key = tostring(preferredX) .. "," .. tostring(preferredY)
        if not occupied[key] then
            return preferredX, preferredY
        end
    end

    local baseY = math.max(1, math.floor(sz.height / 2) - 1 + (slotIndex or 0))
    for x = 1, math.max(1, sz.width - 2) do
        for dy = 0, sz.height - 1 do
            local y = (baseY + dy) % sz.height
            local key = tostring(x) .. "," .. tostring(y)
            if not occupied[key] then
                return x, y
            end
        end
    end
    return 1, 1
end

local function ensureRunCatRecord(catKey, catName, seat)
    local key = tostring(catKey or catName or "unknown")
    if not state.runCatStats[key] then
        state.runCatStats[key] = {
            seat = seat or 1,
            catId = tostring(catKey or "0"),
            catName = tostring(catName or key),
            xpDelta = 0,
            levelsGained = 0,
            koCount = 0,
            endHp = 0,
            maxHp = 0,
            injuries = {},
            learnedSpells = {},
        }
    end
    return state.runCatStats[key]
end

-- ============================================================================
-- Public Shared API (`mew.api.get("coop_campaign")`)
-- ============================================================================

local api = {
    version = mod.version,
    protocol = protocol,
}

--- Read persisted Co-op preferences from `mod.config`.
function api.getPreferences()
    local prefs = {}
    for k, defVal in pairs(DEFAULT_CONFIG) do
        prefs[k] = readConfig(k, defVal)
    end
    return prefs
end

--- Update Co-op preferences and persist them via `mod.config` (never mutates `.sav`).
function api.setPreferences(updates)
    if type(updates) ~= "table" then
        return false, api.getPreferences()
    end
    for k, v in pairs(updates) do
        if DEFAULT_CONFIG[k] ~= nil then
            writeConfig(k, v)
        end
    end
    state.houseMode = readConfig("houseMode", state.houseMode)
    state.port = readConfig("defaultPort", state.port)
    state.playerName = readConfig("playerName", state.playerName)
    state.autoCorrectDesync = readConfig("autoCorrectDesync", state.autoCorrectDesync)
    state.maxPlayers = readConfig("maxPlayers", state.maxPlayers)
    return true, api.getPreferences()
end

--- Return a concise status summary table for UI / console inspection.
function api.status()
    local channels = api.listModSyncChannels()
    return {
        version = mod.version,
        active = state.active,
        role = state.role,
        transport = state.transport,
        connected = isTransportConnected(),
        port = state.port,
        inviteCode = state.inviteCode,
        houseMode = state.houseMode,
        localSeat = state.localSeat,
        hostSeat = state.hostSeat,
        activeTurnSeat = state.activeTurnSeat,
        turnLocked = state.turnLocked,
        playerCount = countPlayers(),
        maxPlayers = state.maxPlayers,
        assignedCatCount = countAssignedCats(),
        selectedMapNode = state.selectedMapNode and state.selectedMapNode.nodeId or nil,
        desyncs = state.desyncs,
        desyncRecoveries = state.desyncRecoveries,
        actionsSent = state.actionsSent,
        actionsRecv = state.actionsRecv,
        campaignEventsSent = state.campaignEventsSent,
        campaignEventsRecv = state.campaignEventsRecv,
        modSyncChannels = #channels,
    }
end

--- Return a full deep snapshot of the active Co-op session state.
function api.getState()
    return cloneTable(state)
end

--- Host a 2-4 player Co-op Campaign session over framed TCP or Steam P2P (`useP2p = true`).
function api.host(opts)
    opts = opts or {}
    if state.active then
        api.disconnect()
    end

    local prefs = api.getPreferences()
    local houseMode = (opts.houseMode == protocol.HOUSE_SEPARATE)
        and protocol.HOUSE_SEPARATE
        or ((opts.houseMode == protocol.HOUSE_SHARED) and protocol.HOUSE_SHARED or prefs.houseMode)
    local maxPlayers = math.max(protocol.MIN_PLAYERS,
        math.min(protocol.MAX_PLAYERS, math.floor(tonumber(opts.maxPlayers or prefs.maxPlayers) or 2)))
    local port = math.floor(tonumber(opts.port or prefs.defaultPort) or DEFAULT_PORT)
    local useP2p = (opts.useP2p ~= nil) and (opts.useP2p == true) or (prefs.useP2p == true)
    local playerName = tostring(opts.playerName or prefs.playerName or "Host")
    if playerName == "" then
        playerName = "Host"
    end

    local bound = false
    local transport = "tcp"
    local inviteCode = string.format("MTM-T-127.0.0.1:%d", port)

    if useP2p and mew and mew.net and mew.net.p2p and type(mew.net.p2p.createLobby) == "function" then
        local ok, created, code = pcall(mew.net.p2p.createLobby, maxPlayers, port, opts.publicLobby == true)
        if ok and created then
            bound = true
            transport = "p2p"
            inviteCode = tostring(code or inviteCode)
        end
    end

    if not bound then
        if mew and mew.net and type(mew.net.host) == "function" then
            if not mew.net.host(port) then
                return false, "failed to bind Co-op TCP host port " .. tostring(port)
            end
            bound = true
            transport = "tcp"
            inviteCode = string.format("MTM-T-127.0.0.1:%d", port)
        elseif opts.allowOfflineMock then
            bound = true
            transport = "mock"
        else
            return false, "mew.net transport unavailable"
        end
    end

    state.active = true
    state.role = "host"
    state.transport = transport
    state.port = port
    state.inviteCode = inviteCode
    state.houseMode = houseMode
    state.maxPlayers = maxPlayers
    state.playerName = playerName
    state.localSeat = 1
    state.hostSeat = 1
    state.nextAssignSeat = 2
    state.activeTurnSeat = 1
    state.players = { [1] = playerName }
    state.peerSeats = {}
    state.catOwners = { [1] = {} }
    state.ownerByCat = {}
    state.ownerByName = {}
    state.remoteBlobs = {}
    state.spawnedClones = {}
    state.adventureSlots = {}
    state.mapVotes = {}
    state.mapVoteRound = 1
    state.selectedMapNode = nil
    state.desyncs = 0
    state.desyncRecoveries = 0
    state.snapshotsSent = 0
    state.snapshotsApplied = 0
    state.actionsSent = 0
    state.actionsRecv = 0
    state.campaignEventsSent = 0
    state.campaignEventsRecv = 0

    if opts.persist ~= false then
        api.setPreferences({
            houseMode = houseMode,
            defaultPort = port,
            playerName = playerName,
            maxPlayers = maxPlayers,
            useP2p = useP2p,
        })
    end

    if mew and mew.rng and type(mew.rng.setIsolation) == "function" then
        mew.rng.setIsolation(true)
    end
    if mew and mew.sync and type(mew.sync.setAimIsolation) == "function" then
        mew.sync.setAimIsolation(true)
    end
    setLocalTurnLock(false, nil)
    updateHud()

    if mew and mew.hooks and type(mew.hooks.emit) == "function" then
        mew.hooks.emit("coop_campaign.sessionStarted", api.status())
    end
    mod.log(string.format("Hosting Co-op Campaign (%s, max=%d, transport=%s, code=%s)",
        houseMode, maxPlayers, transport, inviteCode))
    return true, api.status()
end

--- Join a Co-op Campaign host by `host:port`, `MTM-T-host:port`, or Steam P2P `MTM-S-<hex>` code.
function api.join(addrOrCode, opts)
    opts = opts or {}
    if state.active then
        api.disconnect()
    end

    local prefs = api.getPreferences()
    local target = tostring(addrOrCode or "127.0.0.1")
    local port = math.floor(tonumber(opts.port or prefs.defaultPort) or DEFAULT_PORT)
    local playerName = tostring(opts.playerName or prefs.playerName or "Player2")
    if playerName == "" then
        playerName = "Player2"
    end
    local houseMode = (opts.houseMode == protocol.HOUSE_SEPARATE)
        and protocol.HOUSE_SEPARATE
        or ((opts.houseMode == protocol.HOUSE_SHARED) and protocol.HOUSE_SHARED or prefs.houseMode)

    local upperTarget = string.upper(target)
    local isSteamCode = (string.sub(upperTarget, 1, 6) == "MTM-S-") or (opts.useP2p == true)

    local connected = false
    local transport = "tcp"
    if isSteamCode and mew and mew.net and mew.net.p2p and type(mew.net.p2p.joinLobby) == "function" then
        local hostFallback, portFallback = parseHostAndPort(opts.fallbackAddr or "127.0.0.1", "127.0.0.1", port)
        local ok, joined = pcall(mew.net.p2p.joinLobby, target, hostFallback, portFallback)
        if ok and joined then
            connected = true
            transport = "p2p"
        end
    end

    if not connected then
        local host, resolvedPort = parseHostAndPort(target, "127.0.0.1", port)
        port = resolvedPort
        if mew and mew.net and type(mew.net.connect) == "function" then
            if not mew.net.connect(host, resolvedPort) then
                return false, string.format("failed to connect to Co-op host %s:%d", host, resolvedPort)
            end
            connected = true
            transport = "tcp"
        elseif opts.allowOfflineMock then
            connected = true
            transport = "mock"
        else
            return false, "mew.net transport unavailable"
        end
    end

    state.active = true
    state.role = "client"
    state.transport = transport
    state.port = port
    state.inviteCode = target
    state.houseMode = houseMode
    state.playerName = playerName
    state.localSeat = clampSeat(opts.preferredSeat, protocol.MAX_PLAYERS) or 2
    state.hostSeat = 1
    state.activeTurnSeat = 1
    state.players = { [state.localSeat] = playerName }
    state.catOwners = {}
    state.ownerByCat = {}
    state.ownerByName = {}
    state.remoteBlobs = {}
    state.spawnedClones = {}
    state.mapVotes = {}
    state.selectedMapNode = nil

    if mew and mew.rng and type(mew.rng.setIsolation) == "function" then
        mew.rng.setIsolation(true)
    end
    if mew and mew.sync and type(mew.sync.setAimIsolation) == "function" then
        mew.sync.setAimIsolation(true)
    end
    setLocalTurnLock(false, nil)

    local steamId = (mew and mew.net and mew.net.p2p and type(mew.net.p2p.localSteamId) == "function")
        and mew.net.p2p.localSteamId() or ""
    sendWire(protocol.MSG.HELLO, protocol.buildHello({
        protoVer = protocol.VERSION,
        modVer = mod.version,
        playerName = playerName,
        houseMode = houseMode,
        maxPlayers = state.maxPlayers,
        steamId = steamId,
    }))

    updateHud()
    mod.log(string.format("Joined Co-op Campaign (%s, transport=%s, target=%s)",
        houseMode, transport, target))
    return true, api.status()
end

--- Disconnect the active Co-op session and clear all runtime turn locks.
function api.disconnect()
    local wasActive = state.active
    state.active = false
    state.role = "idle"
    local prevTransport = state.transport
    state.transport = "idle"
    state.inviteCode = ""
    setLocalTurnLock(false, nil)

    if mew and mew.sync then
        if type(mew.sync.resetLocks) == "function" then
            pcall(mew.sync.resetLocks)
        end
        if type(mew.sync.setAimIsolation) == "function" then
            pcall(mew.sync.setAimIsolation, false)
        end
    end
    if prevTransport == "p2p" and mew and mew.net and mew.net.p2p and type(mew.net.p2p.disconnect) == "function" then
        pcall(mew.net.p2p.disconnect)
    end
    if mew and mew.net and type(mew.net.disconnect) == "function" then
        pcall(mew.net.disconnect)
    end

    updateHud()
    if wasActive then
        if mew and mew.hooks and type(mew.hooks.emit) == "function" then
            mew.hooks.emit("coop_campaign.disconnected", {})
        end
        mod.log("Disconnected Co-op Campaign session")
    end
    return true
end

-- ============================================================================
-- Seat & Cat Ownership Management
-- ============================================================================

local function resolveCatIdentity(catSaveIdOrName)
    if type(catSaveIdOrName) == "table" then
        local cid = catSaveIdOrName.id or catSaveIdOrName.catId or catSaveIdOrName.saveId
        local cname = catSaveIdOrName.name or ""
        return tostring(cid or cname), cname, catSaveIdOrName.ptr
    end
    local num = tonumber(catSaveIdOrName)
    if num then
        local key = tostring(math.floor(num))
        local cname = ""
        if mew and mew.cats and type(mew.cats.get) == "function" then
            local info = mew.cats.get(math.floor(num))
            if info and info.name then
                cname = info.name
            end
        end
        return key, cname, nil
    end
    local str = tostring(catSaveIdOrName or "")
    if str == "" then
        return nil, nil, nil
    end
    if string.sub(str, 1, 2) == "0x" or string.sub(str, 1, 2) == "0X" then
        if mew and mew.combat and type(mew.combat.inspect) == "function" then
            local ok, insp = pcall(mew.combat.inspect, str)
            if ok and type(insp) == "table" then
                local sid = (insp.saveId and insp.saveId ~= "~0ULL") and insp.saveId or (insp.name or str)
                return tostring(sid), insp.name or "", str
            end
        end
        if mew and mew.combat and type(mew.combat.get) == "function" then
            local f = mew.combat.get(str)
            if f then
                return tostring(f.name or str), f.name or "", str
            end
        end
        return str, "", str
    end
    if mew and mew.cats and type(mew.cats.byName) == "function" then
        local c = mew.cats.byName(str)
        if c and c.id then
            return tostring(c.id), c.name or str, nil
        end
    end
    return str, str, nil
end

--- Assign an allied cat (by save ID, display name, Character* hex ptr, or cat table) to `seat` (`1..4`).
function api.assignCat(catSaveIdOrName, seat)
    local validSeat = clampSeat(seat, math.max(state.maxPlayers, protocol.MAX_PLAYERS))
    if not validSeat then
        return false, "seat must be in 1..4"
    end
    local catKey, catName, charPtr = resolveCatIdentity(catSaveIdOrName)
    if not catKey or catKey == "" then
        return false, "invalid cat identifier"
    end

    -- Remove from any previously assigned seat so cat ownership remains unique
    for s = 1, protocol.MAX_PLAYERS do
        local list = state.catOwners[s]
        if type(list) == "table" then
            local filtered = {}
            for _, existing in ipairs(list) do
                if tostring(existing) ~= catKey then
                    table.insert(filtered, existing)
                end
            end
            state.catOwners[s] = filtered
        end
    end

    state.catOwners[validSeat] = state.catOwners[validSeat] or {}
    table.insert(state.catOwners[validSeat], catKey)
    state.ownerByCat[catKey] = validSeat
    if catName and catName ~= "" then
        state.ownerByName[catName] = validSeat
    end
    if charPtr and state.spawnedClones[charPtr] then
        state.spawnedClones[charPtr].seat = validSeat
    end

    -- Apply per-character control lock immediately if live on board during an active session
    if state.active and mew and mew.sync and type(mew.sync.setControlLock) == "function" then
        local lockTarget = charPtr or ((catName and catName ~= "") and catName or nil)
        if lockTarget then
            pcall(mew.sync.setControlLock, lockTarget, validSeat ~= state.localSeat)
        end
    end

    if state.active and state.role == "host" and not state.applyingRemote then
        broadcastSeatState()
    end
    updateHud()
    return true, validSeat, catKey
end

--- Automatically distribute the active party / allied combatants round-robin across `seats`.
function api.autoAssignParty(seats)
    local seatOrder = {}
    if type(seats) == "number" then
        local count = math.max(1, math.min(protocol.MAX_PLAYERS, math.floor(seats)))
        for s = 1, count do
            table.insert(seatOrder, s)
        end
    elseif type(seats) == "table" and #seats > 0 then
        for _, rawS in ipairs(seats) do
            local s = clampSeat(rawS, protocol.MAX_PLAYERS)
            if s then
                table.insert(seatOrder, s)
            end
        end
    else
        for s = 1, protocol.MAX_PLAYERS do
            if state.players[s] then
                table.insert(seatOrder, s)
            end
        end
        if #seatOrder == 0 then
            local fallbackMax = math.max(2, state.maxPlayers or 2)
            for s = 1, fallbackMax do
                table.insert(seatOrder, s)
            end
        end
    end

    if #seatOrder == 0 then
        return false, "no valid seats provided"
    end

    local candidates = {}
    if mew and mew.combat and type(mew.combat.players) == "function" then
        for _, f in ipairs(mew.combat.players()) do
            table.insert(candidates, f)
        end
    end
    if #candidates == 0 and mew and mew.liveCats and type(mew.liveCats.list) == "function" then
        for _, c in ipairs(mew.liveCats.list()) do
            if c.onAdventure and not c.isDead then
                table.insert(candidates, { id = c.catId, name = c.name, ptr = c.ptr })
            end
        end
    end
    if #candidates == 0 and mew and mew.cats and type(mew.cats.list) == "function" then
        for _, c in ipairs(mew.cats.list()) do
            if c.onAdventure and not c.isDead then
                table.insert(candidates, c)
            end
        end
    end

    local prevGuard = state.applyingRemote
    state.applyingRemote = true
    for i, entry in ipairs(candidates) do
        local targetSeat = seatOrder[((i - 1) % #seatOrder) + 1]
        api.assignCat(entry, targetSeat)
    end
    state.applyingRemote = prevGuard

    if state.active and state.role == "host" then
        broadcastSeatState()
    end
    updateHud()
    return true, cloneTable(state.catOwners)
end

--- Return the owning seat (`1..4`) for an allied combatant/cat, or `nil` for enemy units.
function api.getCatOwner(charOrName)
    if charOrName == nil then
        return nil
    end

    if type(charOrName) == "table" then
        if charOrName.faction and charOrName.faction ~= 1 then
            return nil
        end
        if charOrName.ptr and state.spawnedClones[charOrName.ptr] then
            return state.spawnedClones[charOrName.ptr].seat
        end
        local idKey = charOrName.id or charOrName.catId or charOrName.saveId
        if idKey and state.ownerByCat[tostring(idKey)] then
            return state.ownerByCat[tostring(idKey)]
        end
        if charOrName.name and state.ownerByName[charOrName.name] then
            return state.ownerByName[charOrName.name]
        end
        return state.hostSeat
    end

    local keyStr = tostring(charOrName)
    if state.spawnedClones[keyStr] then
        return state.spawnedClones[keyStr].seat
    end
    if state.ownerByCat[keyStr] then
        return state.ownerByCat[keyStr]
    end
    if state.ownerByName[keyStr] then
        return state.ownerByName[keyStr]
    end

    if mew and mew.combat then
        if type(mew.combat.inspect) == "function" then
            local ok, insp = pcall(mew.combat.inspect, keyStr)
            if ok and type(insp) == "table" then
                if insp.faction and insp.faction ~= 1 then
                    return nil
                end
                if insp.ptr and state.spawnedClones[insp.ptr] then
                    return state.spawnedClones[insp.ptr].seat
                end
                if insp.saveId and insp.saveId ~= "~0ULL" and state.ownerByCat[tostring(insp.saveId)] then
                    return state.ownerByCat[tostring(insp.saveId)]
                end
                if insp.name and state.ownerByName[insp.name] then
                    return state.ownerByName[insp.name]
                end
                return state.hostSeat
            end
        end
        if type(mew.combat.get) == "function" then
            local f = mew.combat.get(keyStr)
            if f then
                if f.faction and f.faction ~= 1 then
                    return nil
                end
                if f.ptr and state.spawnedClones[f.ptr] then
                    return state.spawnedClones[f.ptr].seat
                end
                if f.name and state.ownerByName[f.name] then
                    return state.ownerByName[f.name]
                end
                return state.hostSeat
            end
        end
    end

    if mew and mew.cats and type(mew.cats.byName) == "function" then
        local c = mew.cats.byName(keyStr)
        if c and c.id and state.ownerByCat[tostring(c.id)] then
            return state.ownerByCat[tostring(c.id)]
        end
    end

    return state.hostSeat
end

--- Read a local cat from the player's save and transmit it via `mew.net.sendCatBlob` + `COOP_CAT_BLOB`
--- for Separate-House Co-op runs (spawning as a non-saving session clone on peers).
function api.sendLocalCat(catId, seat, slotIndex, blobHexOverride)
    local numId = tonumber(catId)
    if not numId then
        return false, "catId must be a numeric save ID"
    end
    numId = math.floor(numId)
    local targetSeat = clampSeat(seat or state.localSeat, protocol.MAX_PLAYERS) or state.localSeat
    local slot = math.max(0, math.min(3, math.floor(tonumber(slotIndex) or 0)))

    local catInfo = (mew and mew.cats and type(mew.cats.get) == "function") and mew.cats.get(numId) or nil
    local catName = (catInfo and catInfo.name) or ("Cat#" .. tostring(numId))
    local collar = (catInfo and catInfo.collar) or ""
    local level = (catInfo and catInfo.level) or 1
    local blobHex = tostring(blobHexOverride or "")

    if blobHex == "" and mew and mew.cats and type(mew.cats.rawBlob) == "function" then
        local ok, rawHex = pcall(mew.cats.rawBlob, numId)
        if ok and type(rawHex) == "string" then
            blobHex = rawHex
        end
    end

    local sentBinary = false
    if mew and mew.net and type(mew.net.sendCatBlob) == "function" then
        if blobHex ~= "" then
            local ok, res = pcall(mew.net.sendCatBlob, numId, catName, blobHex)
            sentBinary = ok and (res == true)
        else
            local ok, res = pcall(mew.net.sendCatBlob, numId)
            sentBinary = ok and (res == true)
        end
    end

    local metaPayload = protocol.buildCatBlob({
        seat = targetSeat,
        catId = numId,
        saveId = tostring(numId),
        catName = catName,
        collar = collar,
        level = level,
        slotIndex = slot,
        blobHex = blobHex,
    })
    local sentMeta = sendWire(protocol.MSG.CAT_BLOB, metaPayload)
    api.assignCat({ id = numId, name = catName }, targetSeat)

    return (sentBinary or sentMeta), {
        catId = numId,
        catName = catName,
        seat = targetSeat,
        slotIndex = slot,
        sentBinary = sentBinary,
        sentMeta = sentMeta,
    }
end

--- Spawn a remote teammate's cat as a session clone (`SaveId = ~0ULL`) in allied faction 1
--- via `mew.vs.spawnFromBlob`, assigning turn ownership to `seat`.
function api.spawnRemoteCat(blobHex, name, tileX, tileY, seat)
    if type(blobHex) ~= "string" or blobHex == "" then
        return false, "blobHex must be a non-empty hex string"
    end
    local targetSeat = clampSeat(seat, protocol.MAX_PLAYERS) or 2
    local catName = (type(name) == "string" and name ~= "") and name or ("P" .. tostring(targetSeat) .. "_Cat")

    -- Unwrap MTMC envelope metadata if caller passed a full sendCatBlob packet
    local unpackedBlobHex = blobHex
    local sourceSaveId = "~0ULL"
    if mew and mew.net and type(mew.net.parseCatBlob) == "function" then
        local ok, parsed = pcall(mew.net.parseCatBlob, blobHex)
        if ok and type(parsed) == "table" and parsed.blobHex and parsed.blobHex ~= "" then
            unpackedBlobHex = parsed.blobHex
            sourceSaveId = tostring(parsed.saveId or sourceSaveId)
            if parsed.name and parsed.name ~= "" then
                catName = parsed.name
            end
        end
    end

    local blobKey = tostring(targetSeat) .. ":" .. catName
    state.remoteBlobs[blobKey] = {
        seat = targetSeat,
        saveId = sourceSaveId,
        catName = catName,
        blobHex = unpackedBlobHex,
        tileX = tileX,
        tileY = tileY,
    }

    if not mew or not mew.vs or type(mew.vs.spawnFromBlob) ~= "function" or not isBoardReadyForSpawn() then
        mod.log(string.format("Staged remote session clone '%s' (P%d) for next combat board",
            catName, targetSeat))
        return true, {
            staged = true,
            name = catName,
            seat = targetSeat,
        }
    end

    local tx, ty = pickAlliedSpawnTile(tileX, tileY, targetSeat - 1)
    local ok, res = pcall(mew.vs.spawnFromBlob, unpackedBlobHex, catName, tx, ty, 1, 1, 0)
    if not ok or type(res) ~= "table" or res.ok == false then
        local err = (type(res) == "table" and res.error) or tostring(res)
        mod.log("WARN: spawnRemoteCat failed for '" .. catName .. "': " .. err)
        return false, err
    end

    local spawnedPtr = tostring(res.ptr or "")
    local spawnedName = tostring(res.name or catName)
    state.spawnedClones[spawnedPtr] = {
        seat = targetSeat,
        saveId = sourceSaveId,
        name = spawnedName,
        tileX = res.tileX or tx,
        tileY = res.tileY or ty,
    }
    state.remoteBlobs[blobKey].spawnedPtr = spawnedPtr
    state.ownerByName[spawnedName] = targetSeat
    if sourceSaveId ~= "~0ULL" then
        state.ownerByCat[sourceSaveId] = targetSeat
    end

    if targetSeat == state.localSeat and type(mew.vs.refreshAbilityUi) == "function" and spawnedPtr ~= "" then
        pcall(mew.vs.refreshAbilityUi, spawnedPtr)
    end
    if mew.sync and type(mew.sync.setControlLock) == "function" and spawnedPtr ~= "" then
        pcall(mew.sync.setControlLock, spawnedPtr, targetSeat ~= state.localSeat)
    end

    updateHud()
    mod.log(string.format("Spawned remote Co-op cat '%s' (P%d, faction=1) @ (%d,%d) ptr=%s",
        spawnedName, targetSeat, res.tileX or tx, res.tileY or ty, spawnedPtr))
    return true, res
end

local function spawnPendingRemoteClones()
    if not state.active or state.houseMode ~= protocol.HOUSE_SEPARATE then
        return 0
    end
    if not isBoardReadyForSpawn() then
        return 0
    end
    local count = 0
    for _, rec in pairs(state.remoteBlobs) do
        local alreadyLive = false
        if rec.spawnedPtr and state.spawnedClones[rec.spawnedPtr] then
            alreadyLive = true
        end
        if not alreadyLive and rec.blobHex and rec.blobHex ~= "" then
            local ok, res = api.spawnRemoteCat(rec.blobHex, rec.catName, rec.tileX, rec.tileY, rec.seat)
            if ok and type(res) == "table" and not res.staged then
                count = count + 1
            end
        end
    end
    return count
end

-- ============================================================================
-- Campaign Route Voting, Board Snapshot Recovery & Post-Run Reconciliation
-- ============================================================================

--- Cast a route vote for `nodeId` (`2..4` players) with deterministic host tiebreak.
function api.voteMapNode(nodeId, opts)
    opts = opts or {}
    local key = tostring(nodeId or "")
    if key == "" then
        return false, "nodeId cannot be empty"
    end
    local voterSeat = clampSeat(opts.seat or state.localSeat, protocol.MAX_PLAYERS) or state.localSeat
    state.mapVotes[voterSeat] = key

    if state.active and not state.applyingRemote then
        sendWire(protocol.MSG.MAP_VOTE, protocol.buildMapVote({
            seat = voterSeat,
            nodeId = key,
            nodeIndex = opts.nodeIndex or tonumber(nodeId) or -1,
            nodeName = opts.nodeName or key,
            round = state.mapVoteRound,
        }))
        state.campaignEventsSent = state.campaignEventsSent + 1
    end

    local resolution = protocol.resolveMapVote(state.mapVotes, state.hostSeat)
    local totalVotes = 0
    for _, _ in pairs(state.mapVotes) do
        totalVotes = totalVotes + 1
    end

    if state.role == "host" and resolution.winner and (totalVotes >= countPlayers() or opts.finalize == true) then
        local nodePacket = {
            nodeId = resolution.winner,
            nodeIndex = opts.nodeIndex or tonumber(resolution.winner) or -1,
            nodeName = opts.nodeName or resolution.winner,
            nodeGroup = opts.nodeGroup or "",
            nodeType = opts.nodeType or "",
            mapFile = opts.mapFile or "",
            tiebroken = resolution.tiebroken,
            winningVotes = resolution.votes,
            round = state.mapVoteRound,
        }
        state.selectedMapNode = nodePacket
        if state.active and not state.applyingRemote then
            sendWire(protocol.MSG.MAP_NODE, protocol.buildMapNode(nodePacket))
            state.campaignEventsSent = state.campaignEventsSent + 1
        end
        if mew and mew.hooks and type(mew.hooks.emit) == "function" then
            mew.hooks.emit("coop_campaign.mapVoteResolved", nodePacket)
        end
    end

    return true, resolution
end

--- Broadcast a host-authoritative `MTMB` v1 board snapshot (`COOP_SNAPSHOT`) to heal peer desyncs.
function api.broadcastSnapshot(reason)
    if not state.active then
        return false, "session inactive"
    end
    local bh, _ = "", 0
    local rh = ""
    if mew and mew.sync and type(mew.sync.boardHash) == "function" then
        bh = select(1, mew.sync.boardHash()) or ""
    end
    if mew and mew.rng and type(mew.rng.hash) == "function" then
        rh = mew.rng.hash() or ""
    end

    local snapHex = ""
    if mew and mew.sync then
        if type(mew.sync.encodeSnapshot) == "function" then
            local ok, hex = pcall(mew.sync.encodeSnapshot, state.turnIndex)
            if ok and type(hex) == "string" then
                snapHex = hex
            end
        elseif type(mew.sync.captureSnapshot) == "function" then
            local ok, snap = pcall(mew.sync.captureSnapshot, state.turnIndex)
            if ok and type(snap) == "string" then
                snapHex = snap
            end
        end
    end

    local payload = protocol.buildSnapshot({
        turnIndex = state.turnIndex,
        boardHash = bh,
        rngHash = rh,
        reason = reason or "manual",
        snapshotHex = snapHex,
    })
    local sent = sendWire(protocol.MSG.SNAPSHOT, payload)
    if sent then
        state.snapshotsSent = state.snapshotsSent + 1
    end
    return sent, payload
end

local function appendReconcileRecord(record)
    local history = readStorage("reconcileHistory", {})
    if type(history) ~= "table" then
        history = {}
    end
    table.insert(history, cloneTable(record))
    while #history > MAX_RECONCILE_HISTORY do
        table.remove(history, 1)
    end
    writeStorage("reconcileHistory", history)
    writeStorage("lastReconcile", cloneTable(record))
    if hasStorageStore() and type(mod.storage.save) == "function" then
        pcall(mod.storage.save)
    end
end

--- Build, persist to `mod.storage` (never `.sav`), and broadcast a post-run reconciliation summary.
function api.reconcileRun(outcome, extraOpts)
    extraOpts = extraOpts or {}
    state.runCounter = state.runCounter + 1
    local day = state.currentDay
    if day == 0 and mew and mew.world and type(mew.world.currentDay) == "function" then
        day = mew.world.currentDay() or 0
    end
    local chapter = ""
    if mew and mew.world and type(mew.world.chapterName) == "function" then
        chapter = mew.world.chapterName() or ""
    end

    local catDeltas = extraOpts.catDeltas
    if type(catDeltas) ~= "table" then
        catDeltas = {}
        for _, entry in pairs(state.runCatStats) do
            table.insert(catDeltas, cloneTable(entry))
        end
        table.sort(catDeltas, function(a, b)
            if (a.seat or 1) ~= (b.seat or 1) then
                return (a.seat or 1) < (b.seat or 1)
            end
            return tostring(a.catName or "") < tostring(b.catName or "")
        end)
    end

    local summary = {
        runId = tostring(extraOpts.runId or string.format("coop_day%d_run%d", day, state.runCounter)),
        outcome = tostring(outcome or "completed"),
        chapter = tostring(extraOpts.chapter or chapter),
        day = day,
        houseMode = state.houseMode,
        coinsDelta = math.floor(tonumber(extraOpts.coinsDelta) or 0),
        foodDelta = math.floor(tonumber(extraOpts.foodDelta) or 0),
        lootItems = cloneTable(extraOpts.lootItems or state.runLoot),
        catDeltas = catDeltas,
    }

    appendReconcileRecord(summary)
    state.runActive = false
    state.runLoot = {}
    state.runCatStats = {}

    if state.active and state.role == "host" and not state.applyingRemote then
        sendWire(protocol.MSG.RUN_RECONCILE, protocol.buildRunReconcile(summary))
        state.campaignEventsSent = state.campaignEventsSent + 1
    end

    if mew and mew.hooks and type(mew.hooks.emit) == "function" then
        mew.hooks.emit("coop_campaign.runReconciled", cloneTable(summary))
    end
    mod.log(string.format("Persisted post-run reconciliation '%s' (%s, cats=%d, loot=%d) to mod.storage",
        summary.runId, summary.outcome, #summary.catDeltas, #summary.lootItems))
    return true, summary
end

--- Return all post-run reconciliation summaries persisted in `mod.storage`.
function api.getReconcileHistory()
    return readStorage("reconcileHistory", {})
end

--- Clear persisted reconciliation history in `mod.storage`.
function api.clearReconcileHistory()
    writeStorage("reconcileHistory", {})
    writeStorage("lastReconcile", nil)
    return true
end

-- ============================================================================
-- Mod-Compatible Multiplayer API (`COOP_MOD_SYNC`)
-- ============================================================================

--- Register a fault-isolated multiplayer packet handler for third-party mod `modId`.
function api.registerModSync(modId, handlerFn)
    if type(modId) ~= "string" or modId == "" then
        return false, "modId must be a non-empty string"
    end
    if type(handlerFn) ~= "function" then
        return false, "handlerFn must be a function"
    end
    modSyncHandlers[modId] = {
        fn = handlerFn,
        errors = 0,
        sent = 0,
        recv = 0,
    }
    updateHud()
    mod.log("Registered Co-op mod-sync channel '" .. modId .. "'")
    return true
end

--- Unregister a third-party mod's multiplayer sync channel.
function api.unregisterModSync(modId)
    if type(modId) ~= "string" or not modSyncHandlers[modId] then
        return false
    end
    modSyncHandlers[modId] = nil
    updateHud()
    mod.log("Unregistered Co-op mod-sync channel '" .. modId .. "'")
    return true
end

--- Broadcast a custom mod packet (`string`, `number`, `boolean`, or nested Lua `table`)
--- over `COOP_MOD_SYNC` to all Co-op peers.
function api.broadcastModSync(modId, payload, subEvent)
    if type(modId) ~= "string" or modId == "" then
        return false, "modId must be a non-empty string"
    end
    state.modSyncSeq = state.modSyncSeq + 1
    local wire = protocol.buildModSync({
        modId = modId,
        senderSeat = state.localSeat,
        seq = state.modSyncSeq,
        event = subEvent or "sync",
        payload = payload,
    })
    local sent = sendWire(protocol.MSG.MOD_SYNC, wire)
    if sent then
        state.modSyncSent = state.modSyncSent + 1
        if modSyncHandlers[modId] then
            modSyncHandlers[modId].sent = modSyncHandlers[modId].sent + 1
        end
    end
    return sent, wire
end

--- Return a sorted list of all registered `COOP_MOD_SYNC` channel IDs.
function api.listModSyncChannels()
    local names = {}
    for modId, _ in pairs(modSyncHandlers) do
        table.insert(names, modId)
    end
    table.sort(names)
    return names
end

-- ============================================================================
-- Portable Combat Action Encoding & Remote Injection
-- ============================================================================

local function encodeCombatAction(ctx)
    local actorIndex = -1
    local actorSaveId = "0"
    local cloneInfo = ctx.sourcePtr and state.spawnedClones[ctx.sourcePtr] or nil
    if cloneInfo and cloneInfo.saveId then
        actorSaveId = tostring(cloneInfo.saveId)
    end
    if mew and mew.combat and type(mew.combat.all) == "function" then
        for idx, f in ipairs(mew.combat.all()) do
            if f.ptr == ctx.sourcePtr or f.ptr == ctx.charPtr or f.name == ctx.actor then
                actorIndex = idx - 1
                break
            end
        end
    end

    local actionSpec = {
        actionKind = ctx.kind or 3,
        slotKind = ctx.slotKind or -1,
        slotIndex = ctx.slotIndex or -1,
        abilityGonName = tostring(ctx.abilityGonName or ""),
        actorIndex = actorIndex,
        actorSaveId = actorSaveId,
        tileX = ctx.tileX or 0,
        tileY = ctx.tileY or 0,
        orientX = ctx.orientX or 0,
        orientY = ctx.orientY or 0,
        facingX = ctx.facingX or 0,
        facingY = ctx.facingY or 0,
        noCost = ctx.noCost == true,
    }

    local bh = (mew and mew.sync and type(mew.sync.boardHash) == "function")
        and select(1, mew.sync.boardHash()) or ""
    local rh = (mew and mew.rng and type(mew.rng.hash) == "function")
        and mew.rng.hash() or ""

    return protocol.buildAction({
        seat = state.localSeat,
        turnIndex = state.turnIndex,
        actor = ctx.actor or "",
        action = actionSpec,
        rngHash = rh,
        boardHash = bh,
    })
end

local function applyRemoteCombatAction(parsed)
    local target = ""
    if mew and mew.combat and type(mew.combat.all) == "function" then
        local fighters = mew.combat.all()
        local idx = (parsed.actorIndex or -1) + 1
        if idx >= 1 and idx <= #fighters then
            target = fighters[idx].ptr or fighters[idx].name
        end
    end
    if (target == nil or target == "") and parsed.actor and parsed.actor ~= "" then
        target = parsed.actor
    end
    if (target == nil or target == "") and mew and mew.combat and type(mew.combat.activeFighter) == "function" then
        target = mew.combat.activeFighter()
    end

    -- Prefer native `mew.sync.injectPortableAction`, falling back cleanly to `mew.sync.injectAction`
    if mew and mew.sync and type(mew.sync.injectPortableAction) == "function" and parsed.mtmaHex ~= "" then
        local ok, res = pcall(mew.sync.injectPortableAction, parsed.mtmaHex, target)
        if ok and res ~= false then
            return true, "injectPortableAction"
        end
    end

    if mew and mew.sync and type(mew.sync.injectAction) == "function" then
        local abilitySpec = (parsed.abilityGonName and parsed.abilityGonName ~= "")
            and parsed.abilityGonName or "0x0"
        local ox = parsed.orientX or 0
        local oy = parsed.orientY or 0
        if (parsed.actionKind or 3) == 3 and (parsed.facingX or 0) ~= 0 then
            ox = parsed.facingX or 0
            oy = parsed.facingY or 0
        end
        local ok, res = pcall(
            mew.sync.injectAction,
            target,
            parsed.actionKind or 3,
            parsed.tileX or 0,
            parsed.tileY or 0,
            ox,
            oy,
            abilitySpec,
            parsed.noCost == true
        )
        return ok and (res ~= false), "injectAction"
    end

    return false, "no sync injection API available"
end

-- ============================================================================
-- Unified Incoming Wire Message Dispatcher (TCP `net.message` + Steam `net.p2p`)
-- ============================================================================

function api.handleWireMessage(msgType, payload, remote, rawHex, isBinary)
    if not state.active then
        return false, "inactive"
    end

    -- Native binary `MTM_CAT_BLOB` frames emitted by `mew.net.sendCatBlob`
    if msgType == "MTM_CAT_BLOB" then
        local hex = (isBinary and rawHex and rawHex ~= "") and rawHex or payload
        if mew and mew.net and type(mew.net.parseCatBlob) == "function" then
            local ok, blob = pcall(mew.net.parseCatBlob, hex)
            if ok and type(blob) == "table" then
                local ownerSeat = state.ownerByCat[tostring(blob.saveId)] or state.ownerByName[blob.name] or 2
                return withRemoteGuard(function()
                    return api.spawnRemoteCat(blob.blobHex, blob.name, -1, -1, ownerSeat)
                end)
            end
        end
        return false, "unparsed MTM_CAT_BLOB"
    end

    if msgType == protocol.MSG.HELLO then
        local parsed, err = protocol.parseHello(payload)
        if not parsed then
            return false, err
        end
        if state.role == "host" then
            local seat = state.peerSeats[remote or ""]
            if not seat then
                seat = math.min(state.maxPlayers, state.nextAssignSeat)
                if state.nextAssignSeat < state.maxPlayers then
                    state.nextAssignSeat = state.nextAssignSeat + 1
                end
                if remote and remote ~= "" then
                    state.peerSeats[remote] = seat
                end
            end
            state.players[seat] = parsed.playerName
            state.catOwners[seat] = state.catOwners[seat] or {}
            sendWire(protocol.MSG.SEAT, protocol.buildSeat({
                assignedSeat = seat,
                hostSeat = state.hostSeat,
                houseMode = state.houseMode,
                maxPlayers = state.maxPlayers,
                players = state.players,
                catOwners = state.catOwners,
            }))
            updateHud()
        end
        return true, parsed

    elseif msgType == protocol.MSG.SEAT then
        local parsed, err = protocol.parseSeat(payload)
        if not parsed then
            return false, err
        end
        if state.role == "client" then
            state.localSeat = parsed.assignedSeat
            state.hostSeat = parsed.hostSeat
            state.houseMode = parsed.houseMode
            state.maxPlayers = parsed.maxPlayers
            state.players = parsed.players
            state.catOwners = parsed.catOwners
            state.ownerByCat = parsed.ownerByCat
            updateHud()
        end
        return true, parsed

    elseif msgType == protocol.MSG.CAT_BLOB then
        local parsed, err = protocol.parseCatBlob(payload)
        if not parsed then
            return false, err
        end
        return withRemoteGuard(function()
            api.assignCat({ id = parsed.saveId, name = parsed.catName }, parsed.seat)
            if parsed.blobHex and parsed.blobHex ~= "" then
                api.spawnRemoteCat(parsed.blobHex, parsed.catName, parsed.tileX, parsed.tileY, parsed.seat)
            end
            if state.role == "host" and countPlayers() > 2 then
                sendWire(protocol.MSG.CAT_BLOB, payload)
            end
            return parsed
        end)

    elseif msgType == protocol.MSG.ACTION then
        local parsed, err = protocol.parseAction(payload)
        if not parsed then
            return false, err
        end
        if parsed.seat == state.localSeat then
            return true, "ignored_own_action"
        end
        state.actionsRecv = state.actionsRecv + 1
        return withRemoteGuard(function()
            local ok, mode = applyRemoteCombatAction(parsed)
            if state.role == "host" and countPlayers() > 2 then
                sendWire(protocol.MSG.ACTION, payload)
            end
            updateHud()
            return ok, mode
        end)

    elseif msgType == protocol.MSG.SYNC_HASH then
        local parsed, err = protocol.parseSyncHash(payload)
        if not parsed then
            return false, err
        end
        local rec = state.turnHashes[parsed.turnIndex] or { peers = {} }
        rec.peers = rec.peers or {}
        rec.peers[parsed.seat] = {
            boardHash = parsed.boardHash,
            rngHash = parsed.rngHash,
        }
        state.turnHashes[parsed.turnIndex] = rec

        if state.role == "host" and rec.boardHash and rec.boardHash ~= "" then
            local boardDiff = (parsed.boardHash ~= "" and parsed.boardHash ~= rec.boardHash)
            local rngDiff = (parsed.rngHash ~= "" and rec.rngHash ~= "" and parsed.rngHash ~= rec.rngHash)
            if boardDiff or rngDiff then
                state.desyncs = state.desyncs + 1
                mod.log(string.format(
                    "[Sync] Turn %d divergence from P%d: host=(%s/%s) peer=(%s/%s)",
                    parsed.turnIndex, parsed.seat,
                    tostring(rec.boardHash), tostring(rec.rngHash),
                    tostring(parsed.boardHash), tostring(parsed.rngHash)
                ))
                if state.autoCorrectDesync then
                    api.broadcastSnapshot("hash_mismatch")
                end
                updateHud()
            end
        end
        return true, parsed

    elseif msgType == protocol.MSG.SNAPSHOT then
        local parsed, err = protocol.parseSnapshot(payload)
        if not parsed then
            return false, err
        end
        if state.role == "client" and parsed.snapshotHex ~= "" then
            return withRemoteGuard(function()
                local shouldApply = true
                if mew and mew.sync and type(mew.sync.diffSnapshot) == "function" then
                    local okDiff, diff = pcall(mew.sync.diffSnapshot, parsed.snapshotHex)
                    if okDiff and type(diff) == "table" and diff.inSync == true then
                        shouldApply = false
                    end
                end
                if shouldApply and mew and mew.sync and type(mew.sync.applyHostSnapshot) == "function" then
                    local okApply, res = pcall(mew.sync.applyHostSnapshot, parsed.snapshotHex)
                    if okApply and res ~= false then
                        state.snapshotsApplied = state.snapshotsApplied + 1
                        state.desyncRecoveries = state.desyncRecoveries + 1
                        mod.log(string.format("[Sync] Applied host board snapshot for turn %d (%s)",
                            parsed.turnIndex, parsed.reason))
                    end
                end
                if mew and mew.hooks and type(mew.hooks.emit) == "function" then
                    mew.hooks.emit("coop_campaign.snapshotApplied", parsed)
                end
                updateHud()
                return parsed
            end)
        end
        return true, parsed

    elseif msgType == protocol.MSG.ADVENTURE_BOX then
        local parsed, err = protocol.parseAdventureBox(payload)
        if not parsed then
            return false, err
        end
        state.campaignEventsRecv = state.campaignEventsRecv + 1
        return withRemoteGuard(function()
            if parsed.action == "placeCat" then
                state.adventureSlots[parsed.slotIndex] = {
                    seat = parsed.seat,
                    catId = parsed.catId,
                    catName = parsed.catName,
                }
            elseif parsed.action == "depart" then
                state.adventureDeparted = true
                state.runActive = true
            end
            if mew and mew.hooks and type(mew.hooks.emit) == "function" then
                mew.hooks.emit("coop_campaign.adventureBox", parsed)
            end
            return parsed
        end)

    elseif msgType == protocol.MSG.MAP_VOTE then
        local parsed, err = protocol.parseMapVote(payload)
        if not parsed then
            return false, err
        end
        state.campaignEventsRecv = state.campaignEventsRecv + 1
        return withRemoteGuard(function()
            state.mapVotes[parsed.seat] = parsed.nodeId
            local res = protocol.resolveMapVote(state.mapVotes, state.hostSeat)
            local voteCount = 0
            for _, _ in pairs(state.mapVotes) do
                voteCount = voteCount + 1
            end
            if state.role == "host" and res.winner and voteCount >= countPlayers() then
                local nodePacket = {
                    nodeId = res.winner,
                    nodeIndex = parsed.nodeIndex,
                    nodeName = parsed.nodeName,
                    tiebroken = res.tiebroken,
                    winningVotes = res.votes,
                    round = state.mapVoteRound,
                }
                state.selectedMapNode = nodePacket
                sendWire(protocol.MSG.MAP_NODE, protocol.buildMapNode(nodePacket))
            end
            return res
        end)

    elseif msgType == protocol.MSG.MAP_NODE then
        local parsed, err = protocol.parseMapNode(payload)
        if not parsed then
            return false, err
        end
        state.campaignEventsRecv = state.campaignEventsRecv + 1
        return withRemoteGuard(function()
            state.selectedMapNode = parsed
            state.mapVotes = {}
            state.mapVoteRound = state.mapVoteRound + 1
            if mew and mew.hooks and type(mew.hooks.emit) == "function" then
                mew.hooks.emit("coop_campaign.mapNodeEntered", parsed)
            end
            updateHud()
            return parsed
        end)

    elseif msgType == protocol.MSG.SHOP_BUY then
        local parsed, err = protocol.parseShopBuy(payload)
        if not parsed then
            return false, err
        end
        state.campaignEventsRecv = state.campaignEventsRecv + 1
        return withRemoteGuard(function()
            if parsed.itemId and parsed.itemId ~= "" then
                table.insert(state.runLoot, parsed.itemId)
            end
            if mew and mew.hooks and type(mew.hooks.emit) == "function" then
                mew.hooks.emit("coop_campaign.shopBought", parsed)
            end
            return parsed
        end)

    elseif msgType == protocol.MSG.LEVELUP then
        local parsed, err = protocol.parseLevelUp(payload)
        if not parsed then
            return false, err
        end
        state.campaignEventsRecv = state.campaignEventsRecv + 1
        return withRemoteGuard(function()
            local rec = ensureRunCatRecord(parsed.catId ~= "0" and parsed.catId or parsed.catName, parsed.catName, parsed.seat)
            rec.levelsGained = rec.levelsGained + 1
            if parsed.optionId and parsed.optionId ~= "" then
                table.insert(rec.learnedSpells, parsed.optionId)
            end
            if mew and mew.hooks and type(mew.hooks.emit) == "function" then
                mew.hooks.emit("coop_campaign.levelUpSelected", parsed)
            end
            return parsed
        end)

    elseif msgType == protocol.MSG.WORLD_EVENT then
        local parsed, err = protocol.parseWorldEvent(payload)
        if not parsed then
            return false, err
        end
        state.campaignEventsRecv = state.campaignEventsRecv + 1
        return withRemoteGuard(function()
            if mew and mew.hooks and type(mew.hooks.emit) == "function" then
                mew.hooks.emit("coop_campaign.worldEventResolved", parsed)
            end
            return parsed
        end)

    elseif msgType == protocol.MSG.PASS_DAY then
        local parsed, err = protocol.parsePassDay(payload)
        if not parsed then
            return false, err
        end
        state.campaignEventsRecv = state.campaignEventsRecv + 1
        return withRemoteGuard(function()
            state.currentDay = parsed.day
            if mew and mew.hooks and type(mew.hooks.emit) == "function" then
                mew.hooks.emit("coop_campaign.dayPassed", parsed)
            end
            return parsed
        end)

    elseif msgType == protocol.MSG.RUN_RECONCILE then
        local parsed, err = protocol.parseRunReconcile(payload)
        if not parsed then
            return false, err
        end
        state.campaignEventsRecv = state.campaignEventsRecv + 1
        return withRemoteGuard(function()
            appendReconcileRecord(parsed)
            if mew and mew.hooks and type(mew.hooks.emit) == "function" then
                mew.hooks.emit("coop_campaign.runReconciled", parsed)
            end
            return parsed
        end)

    elseif msgType == protocol.MSG.MOD_SYNC then
        local parsed, err = protocol.parseModSync(payload)
        if not parsed then
            return false, err
        end
        if parsed.senderSeat == state.localSeat then
            return true, "ignored_own_mod_sync"
        end
        state.modSyncRecv = state.modSyncRecv + 1
        local ch = modSyncHandlers[parsed.modId]
        if ch then
            ch.recv = ch.recv + 1
            local prevGuard = state.applyingRemote
            state.applyingRemote = true
            local okCall, callErr = pcall(ch.fn, parsed.payload, {
                modId = parsed.modId,
                senderSeat = parsed.senderSeat,
                seq = parsed.seq,
                event = parsed.event,
                remote = remote or "",
            })
            state.applyingRemote = prevGuard
            if not okCall then
                ch.errors = ch.errors + 1
                mod.log(string.format("WARN: modSync handler '%s' threw error (#%d): %s",
                    parsed.modId, ch.errors, tostring(callErr)))
            end
        end
        if mew and mew.hooks and type(mew.hooks.emit) == "function" then
            pcall(mew.hooks.emit, "coop_campaign.modSync", parsed)
        end
        if state.role == "host" and countPlayers() > 2 then
            sendWire(protocol.MSG.MOD_SYNC, payload)
        end
        return true, parsed
    end

    return false, "unhandled_message_type"
end

-- ============================================================================
-- Combat Turn-Ownership & Determinism Hooks
-- ============================================================================

mod.postfix("combat.beginTurn", function(ctx)
    if not state.active then
        return
    end
    spawnPendingRemoteClones()

    local isAllied = (ctx.faction == 1) or (ctx.isPlayer == true and ctx.faction ~= 2)
    if isAllied then
        local actorRef = (ctx.charPtr and ctx.charPtr ~= "" and ctx.charPtr ~= "0x0") and ctx.charPtr or ctx.actor
        local ownerSeat = api.getCatOwner(actorRef) or state.hostSeat
        state.activeTurnSeat = ownerSeat
        local isRemoteTurn = (ownerSeat ~= state.localSeat)
        setLocalTurnLock(isRemoteTurn, actorRef)
    else
        state.activeTurnSeat = 0
        setLocalTurnLock(false, nil)
    end
    updateHud()
end, 50)

mod.prefix("combat.enqueueAction", function(ctx)
    if not state.active or state.applyingRemote then
        return
    end
    if state.turnLocked and ctx.intentional ~= false then
        local actorRef = (ctx.sourcePtr and ctx.sourcePtr ~= "" and ctx.sourcePtr ~= "0x0") and ctx.sourcePtr or ctx.actor
        local ownerSeat = api.getCatOwner(actorRef)
        if ownerSeat and ownerSeat ~= state.localSeat then
            ctx.canceled = true
            if type(ctx.cancel) == "function" then
                ctx.cancel()
            end
            return false
        end
    end
end, 45)

mod.postfix("combat.enqueueAction", function(ctx)
    if not state.active or state.applyingRemote then
        return
    end
    if (ctx.kind or 0) <= 1 or ctx.isChain == true or ctx.intentional == false then
        return
    end
    local actorRef = (ctx.sourcePtr and ctx.sourcePtr ~= "" and ctx.sourcePtr ~= "0x0") and ctx.sourcePtr or ctx.actor
    local ownerSeat = api.getCatOwner(actorRef)
    if ownerSeat ~= state.localSeat then
        return
    end

    local wire = encodeCombatAction(ctx)
    if sendWire(protocol.MSG.ACTION, wire) then
        state.actionsSent = state.actionsSent + 1
        updateHud()
    end
end, 55)

mod.postfix("combat.endTurn", function(ctx)
    if not state.active then
        return
    end
    local actorRef = (ctx.charPtr and ctx.charPtr ~= "" and ctx.charPtr ~= "0x0") and ctx.charPtr or ctx.actor
    setLocalTurnLock(false, actorRef)
    updateHud()
end, 55)

mod.postfix("combat.nextTurn", function(ctx)
    if not state.active then
        return
    end
    spawnPendingRemoteClones()
    state.turnIndex = ctx.turnIndex or (state.turnIndex + 1)

    local rec = state.turnHashes[state.turnIndex] or { peers = {} }
    rec.boardHash = ctx.boardHash or ""
    rec.rngHash = ctx.rngHash or ""
    rec.unitCount = ctx.combatantCount or 0
    state.turnHashes[state.turnIndex] = rec

    sendWire(protocol.MSG.SYNC_HASH, protocol.buildSyncHash({
        seat = state.localSeat,
        turnIndex = state.turnIndex,
        boardHash = rec.boardHash,
        rngHash = rec.rngHash,
        unitCount = rec.unitCount,
    }))
    updateHud()
end, 55)

mod.postfix("combat.characterDie", function(ctx)
    if not state.active then
        return
    end
    if ctx.faction == 1 then
        local owner = api.getCatOwner(ctx.charPtr or ctx.actor) or state.hostSeat
        local rec = ensureRunCatRecord(ctx.actor, ctx.actor, owner)
        rec.koCount = rec.koCount + 1
    end
end, 55)

mod.postfix("combat.fightEnd", function(ctx)
    if not state.active then
        return
    end
    setLocalTurnLock(false, nil)
    if mew and mew.sync and type(mew.sync.resetLocks) == "function" then
        pcall(mew.sync.resetLocks)
    end

    -- Snapshot surviving allied cat HP for separate-house post-run reconciliation
    if mew and mew.combat and type(mew.combat.players) == "function" then
        for _, f in ipairs(mew.combat.players()) do
            local owner = api.getCatOwner(f.ptr or f.name) or state.hostSeat
            local rec = ensureRunCatRecord(f.name, f.name, owner)
            rec.endHp = f.hp or 0
            rec.maxHp = f.maxHp or 0
            rec.xpDelta = rec.xpDelta + ((ctx.won ~= false) and 10 or 3)
        end
    end

    -- Clear transient board pointers so session clones re-spawn cleanly in the next node fight
    state.spawnedClones = {}
    for _, blobRec in pairs(state.remoteBlobs) do
        blobRec.spawnedPtr = nil
    end
    updateHud()
end, 55)

-- ============================================================================
-- Campaign Screen Sync Hooks (with Re-Entrancy Guard)
-- ============================================================================

mod.postfix("adventureBox.placeCat", function(ctx)
    if not state.active or state.applyingRemote then
        return
    end
    local slotIdx = ctx.slotIndex or ctx.slotCount or 0
    local catName = ctx.catName or ""
    local catId = ctx.catId or 0
    state.adventureSlots[slotIdx] = {
        seat = state.localSeat,
        catId = tostring(catId),
        catName = catName,
    }
    if sendWire(protocol.MSG.ADVENTURE_BOX, protocol.buildAdventureBox({
        action = "placeCat",
        seat = state.localSeat,
        slotIndex = slotIdx,
        catId = catId,
        catName = catName,
        partyCount = ctx.slotCount or 1,
        houseMode = state.houseMode,
    })) then
        state.campaignEventsSent = state.campaignEventsSent + 1
    end
    if state.houseMode == protocol.HOUSE_SEPARATE and tonumber(catId) and tonumber(catId) > 0 then
        api.sendLocalCat(tonumber(catId), state.localSeat, slotIdx)
    end
end, 60)

mod.postfix("adventureBox.depart", function(ctx)
    if not state.active or state.applyingRemote then
        return
    end
    state.adventureDeparted = true
    state.runActive = true
    if sendWire(protocol.MSG.ADVENTURE_BOX, protocol.buildAdventureBox({
        action = "depart",
        seat = state.localSeat,
        partyCount = ctx.partyCount or 0,
        houseMode = state.houseMode,
    })) then
        state.campaignEventsSent = state.campaignEventsSent + 1
    end
end, 60)

mod.postfix("map.enterNode", function(ctx)
    if not state.active or state.applyingRemote then
        return
    end
    local nodeId = tostring(ctx.nodeName ~= "" and ctx.nodeName or (ctx.nodeIndex or "node"))
    local resolution = protocol.resolveMapVote(state.mapVotes, state.hostSeat)
    local nodePacket = {
        nodeId = nodeId,
        nodeIndex = ctx.nodeIndex or -1,
        nodeName = ctx.nodeName or "",
        nodeGroup = ctx.nodeGroup or "",
        nodeType = tostring(ctx.nodeType or ""),
        mapFile = ctx.mapFile or "",
        tiebroken = resolution.tiebroken,
        winningVotes = math.max(1, resolution.votes or 1),
        round = state.mapVoteRound,
    }
    state.selectedMapNode = nodePacket
    state.mapVotes = {}
    state.mapVoteRound = state.mapVoteRound + 1

    if state.role == "host" then
        if sendWire(protocol.MSG.MAP_NODE, protocol.buildMapNode(nodePacket)) then
            state.campaignEventsSent = state.campaignEventsSent + 1
        end
    else
        api.voteMapNode(nodeId, nodePacket)
    end
    updateHud()
end, 60)

mod.postfix("shop.buyItem", function(ctx)
    if not state.active or state.applyingRemote then
        return
    end
    if ctx.itemId and ctx.itemId ~= "" then
        table.insert(state.runLoot, ctx.itemId)
    end
    if sendWire(protocol.MSG.SHOP_BUY, protocol.buildShopBuy({
        seat = state.localSeat,
        isHouseShop = ctx.isHouseShop == true,
        itemType = ctx.itemType or 0,
        itemIndex = ctx.itemIndex or -1,
        itemId = ctx.itemId or "",
        cost = ctx.cost or 0,
    })) then
        state.campaignEventsSent = state.campaignEventsSent + 1
    end
end, 60)

mod.postfix("levelUp.selectOption", function(ctx)
    if not state.active or state.applyingRemote then
        return
    end
    local ownerSeat = api.getCatOwner(ctx.catName) or state.localSeat
    local rec = ensureRunCatRecord(ctx.catId or ctx.catName, ctx.catName, ownerSeat)
    rec.levelsGained = rec.levelsGained + 1
    if ctx.optionId and ctx.optionId ~= "" then
        table.insert(rec.learnedSpells, ctx.optionId)
    end
    if sendWire(protocol.MSG.LEVELUP, protocol.buildLevelUp({
        seat = ownerSeat,
        catId = ctx.catId or 0,
        catName = ctx.catName or "",
        optionKind = ctx.optionKind or -1,
        optionId = ctx.optionId or "",
        optionInt = ctx.optionInt or 0,
        rerolls = ctx.rerolls or 0,
    })) then
        state.campaignEventsSent = state.campaignEventsSent + 1
    end
end, 60)

mod.postfix("worldEvent.doResult", function(ctx)
    if not state.active or state.applyingRemote then
        return
    end
    if sendWire(protocol.MSG.WORLD_EVENT, protocol.buildWorldEvent({
        seat = state.localSeat,
        eventId = ctx.eventId or "",
        choiceKey = ctx.choiceKey or "",
        resultName = ctx.resultName or "",
    })) then
        state.campaignEventsSent = state.campaignEventsSent + 1
    end
end, 60)

mod.postfix("house.passDay", function(ctx)
    if not state.active or state.applyingRemote then
        return
    end
    local day = ctx.day or ctx.currentDay or state.currentDay + 1
    state.currentDay = day
    if sendWire(protocol.MSG.PASS_DAY, protocol.buildPassDay({
        seat = state.localSeat,
        day = day,
    })) then
        state.campaignEventsSent = state.campaignEventsSent + 1
    end
end, 60)

mod.postfix("save.afterSave", function(ctx)
    if ctx and ctx.currentDay then
        state.currentDay = ctx.currentDay
    end
    if hasStorageStore() and type(mod.storage.save) == "function" then
        pcall(mod.storage.save)
    end
end, 70)

mod.postfix("ui.sceneChanged", function(ctx)
    local prevScene = state.currentScene
    state.currentScene = tostring(ctx.sceneName or "")
    if not state.active then
        return
    end
    if state.houseMode == protocol.HOUSE_SEPARATE
        and state.runActive
        and prevScene ~= ""
        and prevScene ~= "House"
        and state.currentScene == "House"
        and state.role == "host"
    then
        api.reconcileRun("returned_to_house")
    end
end, 70)

-- ============================================================================
-- Network Transport Hooks (`net.connected`, `net.disconnected`, `net.message`, `net.p2p`)
-- ============================================================================

mod.prefix("net.connected", function(ctx)
    if not state.active then
        return
    end
    mod.log("[Net] Peer connected: " .. tostring(ctx.remote))
    if state.role == "client" then
        local steamId = (mew and mew.net and mew.net.p2p and type(mew.net.p2p.localSteamId) == "function")
            and mew.net.p2p.localSteamId() or ""
        sendWire(protocol.MSG.HELLO, protocol.buildHello({
            protoVer = protocol.VERSION,
            modVer = mod.version,
            playerName = state.playerName,
            houseMode = state.houseMode,
            maxPlayers = state.maxPlayers,
            steamId = steamId,
        }))
    end
    updateHud()
end, 50)

mod.postfix("net.disconnected", function(ctx)
    if not state.active then
        return
    end
    mod.log("[Net] Peer disconnected: " .. tostring(ctx.remote))
    setLocalTurnLock(false, nil)
    if state.role == "host" and ctx.remote and state.peerSeats[ctx.remote] then
        local droppedSeat = state.peerSeats[ctx.remote]
        state.peerSeats[ctx.remote] = nil
        state.players[droppedSeat] = nil
        broadcastSeatState()
    end
    updateHud()
end, 50)

mod.prefix("net.message", function(ctx)
    if not state.active then
        return
    end
    if type(ctx.type) == "string" and (string.sub(ctx.type, 1, 5) == "COOP_" or ctx.type == "MTM_CAT_BLOB") then
        api.handleWireMessage(ctx.type, ctx.payload, ctx.remote, ctx.rawHex, ctx.isBinary)
    end
end, 50)

mod.prefix("net.p2p", function(ctx)
    if not state.active then
        return
    end
    local msgType, innerPayload = protocol.unpackEnvelope(ctx.payload or "")
    if msgType then
        api.handleWireMessage(msgType, innerPayload, ctx.remote, ctx.rawHex, false)
    end
end, 50)

if mew and mew.api and type(mew.api.register) == "function" then
    mew.api.register("coop_campaign", api)
elseif type(mod) == "table" and type(mod.registerApi) == "function" then
    mod.registerApi("coop_campaign", api)
end

mod.log(string.format(
    "Initialized ModTheMew Open Co-op Campaign v%s (houseMode=%s, defaultPort=%d, reconcileRuns=%d)",
    tostring(mod.version),
    tostring(state.houseMode),
    tonumber(state.port) or DEFAULT_PORT,
    #api.getReconcileHistory()
))
