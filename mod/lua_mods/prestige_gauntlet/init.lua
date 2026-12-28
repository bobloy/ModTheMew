-- prestige_gauntlet v0.1.0: Opt-In Multiplayer Package Hub & Retired-Cat Prestige Gauntlet
-- ("Elite Four" 5-stage ladder, autonomous online defenders on https://mp.mewvoice.com,
-- Manual / Autoplay / Live-1v1 control modes, and safe capped breeding-inheritable Prestige upgrades).

local roster = mew.api.get("vs_roster")
if not roster then
    mod.log("ERROR: required dependency API 'vs_roster' is not registered")
    return
end

local proto = mod.include("protocol.lua")

-- Seed default opt-in multiplayer config without overwriting user choices
if type(mod.config) == "table" and type(mod.config.defaults) == "function" then
    pcall(mod.config.defaults, {
        breedingUpgrades = "storage_only", -- "storage_only" (read-only .sav) or "house_live_save" (auto-backed-up House BaseStats)
        controlMode = "manual",            -- "manual" | "autoplay" | "live_1v1"
        intermissionHealPct = proto.DEFAULT_CAPS.intermissionHealPct,
        maxPerStat = proto.DEFAULT_CAPS.maxPerStat,
        maxTotal = proto.DEFAULT_CAPS.maxTotal,
        modules = proto.DEFAULT_OPT_IN_MODULES,
    })
end

local state = {
    active = false,
    online = false,
    runId = "",
    serverUrl = nil,
    challengerName = "Trainer",
    tier = "standard",
    playerCatIds = {},
    playerCatHp = {},      -- [catId] = carried-over HP between Gauntlet stages
    stages = {},
    currentStage = 0,
    status = "idle",       -- "idle" | "active" | "cleared" | "failed"
    controlMode = "manual",
    log = {},
}

local function appendLog(tag, text)
    local line = string.format("[%s] %s", tag, text)
    table.insert(state.log, line)
    if #state.log > 200 then
        table.remove(state.log, 1)
    end
    mod.log(line)
end

local function cloneArray(src)
    local out = {}
    for i, v in ipairs(src or {}) do out[i] = v end
    return out
end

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

local function loadProfilesMap()
    if type(mod.storage) == "table" and type(mod.storage.get) == "function" then
        local ok, map = pcall(mod.storage.get, "catProfiles", {})
        if ok and type(map) == "table" then return map end
    end
    return {}
end

local function saveProfilesMap(map)
    if type(mod.storage) == "table" and type(mod.storage.set) == "function" then
        pcall(mod.storage.set, "catProfiles", map)
    end
end

local function getOrCreateProfile(profiles, catId)
    local key = tostring(catId)
    local p = profiles[key]
    if type(p) ~= "table" then
        p = {
            catId = tonumber(catId) or 0,
            rank = 0,
            unspentPoints = 0,
            statBonuses = {},
            totalStatBonus = 0,
            gauntletClears = 0,
            defenseWins = 0,
            defenseMerits = 0,
            injuriesCleared = 0,
        }
        profiles[key] = p
    end
    if type(p.statBonuses) ~= "table" then p.statBonuses = {} end
    return p
end

local function updateHud(bannerText)
    local stageObj = state.stages[state.currentStage]
    local stageLabel = stageObj
        and string.format("Stage %d/%d (%s: %s @ %s)",
            stageObj.stage, #state.stages,
            stageObj.role == "champion" and "CHAMPION" or "ELITE",
            tostring(stageObj.squadName), tostring(stageObj.arena))
        or "Idle"
    if mew.ui and mew.ui.setStatus then
        mew.ui.setStatus(string.format("GAUNTLET [%s | %s] %s",
            state.status, state.controlMode, stageLabel))
    end
    if bannerText and mew.ui and mew.ui.lobbySetBanner then
        mew.ui.lobbySetBanner(bannerText, 3)
    end
end

local function applyControlModeToArena(mode)
    local isAuto = (mode == "autoplay")
    if mew.vs then
        if mew.vs.setAutoEnd then mew.vs.setAutoEnd(false) end
        if mew.vs.setHumanP2 then mew.vs.setHumanP2(false) end
        if mew.vs.setTournamentAi then mew.vs.setTournamentAi(isAuto) end
    end
end

local function captureCarryOverHp()
    if not (mew.combat and mew.combat.all) then return end
    local healPct = math.max(0, math.min(100, tonumber(getCfg("intermissionHealPct", 50)) or 50))
    local p1Units = {}
    for _, f in ipairs(mew.combat.all()) do
        if f.faction == 1 and not f.isObject and not f.isStatic then
            table.insert(p1Units, f)
        end
    end
    for i, catId in ipairs(state.playerCatIds) do
        local u = p1Units[i]
        if u and not u.isDead and (u.hp or 0) > 0 then
            local maxHp = math.max(u.maxHp or u.hp, u.hp)
            local missing = math.max(0, maxHp - u.hp)
            local healed = math.min(maxHp, u.hp + math.floor(missing * healPct / 100))
            state.playerCatHp[catId] = math.max(1, healed)
        elseif u and (u.isDead or (u.hp or 0) <= 0) then
            -- Revive knocked-out squadmate at intermission floor (25% max HP) if squad survived
            local maxHp = math.max(u.maxHp or 12, 4)
            state.playerCatHp[catId] = math.max(1, math.floor(maxHp * 0.25))
        end
    end
end

local function applyCarryOverAndStorageAura()
    if not (mew.combat and mew.combat.all and mew.combat.setHp) then return end
    local profiles = loadProfilesMap()
    local isStorageOnly = (getCfg("breedingUpgrades", "storage_only") == "storage_only")
    local p1Idx = 0
    for _, f in ipairs(mew.combat.all()) do
        if f.faction == 1 and not f.isDead and not f.isObject and not f.isStatic then
            p1Idx = p1Idx + 1
            local catId = state.playerCatIds[p1Idx]
            if catId then
                local savedHp = state.playerCatHp[catId]
                if savedHp and savedHp > 0 and savedHp < (f.maxHp or savedHp) then
                    mew.combat.setHp(f.ptr, savedHp)
                end
                if isStorageOnly and mew.combat.setStat then
                    local prof = profiles[tostring(catId)]
                    if type(prof) == "table" and type(prof.statBonuses) == "table" then
                        for statName, bonus in pairs(prof.statBonuses) do
                            local b = tonumber(bonus) or 0
                            if b > 0 then
                                local cur = tonumber(f[statName]) or 0
                                pcall(mew.combat.setStat, f.ptr, statName, cur + b)
                            end
                        end
                    end
                end
            end
        end
    end
end

local api = {
    version = mod.version,
    protocol = proto,
}

-- ============================================================================
-- 1. Opt-In Multiplayer Package Hub Configuration
-- ============================================================================

function api.getOptInConfig()
    local mods = getCfg("modules", proto.DEFAULT_OPT_IN_MODULES)
    if type(mods) ~= "table" then mods = proto.DEFAULT_OPT_IN_MODULES end
    return {
        breedingUpgrades = getCfg("breedingUpgrades", "storage_only"),
        controlMode = getCfg("controlMode", "manual"),
        intermissionHealPct = getCfg("intermissionHealPct", proto.DEFAULT_CAPS.intermissionHealPct),
        maxPerStat = getCfg("maxPerStat", proto.DEFAULT_CAPS.maxPerStat),
        maxTotal = getCfg("maxTotal", proto.DEFAULT_CAPS.maxTotal),
        modules = mods,
    }
end

function api.setModuleEnabled(moduleId, enabled)
    local mods = getCfg("modules", proto.DEFAULT_OPT_IN_MODULES)
    if type(mods) ~= "table" then mods = {} end
    mods[tostring(moduleId)] = (enabled == true)
    setCfg("modules", mods)
    appendLog("OPT_IN", string.format("Module '%s' -> enabled=%s", tostring(moduleId), tostring(enabled == true)))
    return true, mods
end

function api.isModuleEnabled(moduleId)
    local mods = getCfg("modules", proto.DEFAULT_OPT_IN_MODULES)
    if type(mods) ~= "table" then return true end
    local v = mods[tostring(moduleId)]
    if v == nil then return true end
    return v == true
end

function api.setBreedingUpgradeMode(mode)
    if mode ~= "storage_only" and mode ~= "house_live_save" then
        return false, "mode must be 'storage_only' or 'house_live_save'"
    end
    setCfg("breedingUpgrades", mode)
    appendLog("CONFIG", "breedingUpgrades set to '" .. mode .. "'")
    return true, mode
end

function api.setControlMode(mode)
    if mode ~= "manual" and mode ~= "autoplay" and mode ~= "live_1v1" then
        return false, "controlMode must be 'manual', 'autoplay', or 'live_1v1'"
    end
    state.controlMode = mode
    setCfg("controlMode", mode)
    applyControlModeToArena(mode)
    appendLog("CONTROL", "Gauntlet control mode -> " .. mode)
    updateHud(nil)
    return true, mode
end

-- ============================================================================
-- 2. Autonomous Defender Upload, Leaderboard & Live 1v1 Takeover
-- ============================================================================

function api.uploadDefender(catIds, opts)
    opts = opts or {}
    if not (mew.net and mew.net.gauntlet and mew.net.gauntlet.uploadDefender) then
        return false, "mew.net.gauntlet API unavailable"
    end

    local eligible = roster.getEligible()
    local byId = {}
    for _, c in ipairs(eligible) do byId[c.id] = c end

    local pickedIds = {}
    if type(catIds) == "table" and #catIds > 0 then
        for i = 1, math.min(4, #catIds) do
            table.insert(pickedIds, tonumber(catIds[i]) or 0)
        end
    else
        for i = 1, math.min(2, #eligible) do
            table.insert(pickedIds, eligible[i].id)
        end
    end
    if #pickedIds == 0 then
        return false, "Need at least 1 living retired cat to upload an autonomous defender"
    end

    local profiles = loadProfilesMap()
    local catPayloads = {}
    for _, cid in ipairs(pickedIds) do
        local c = byId[cid]
        if not c then
            return false, "Cat #" .. tostring(cid) .. " is not an eligible retired cat"
        end
        local prof = profiles[tostring(cid)]
        local blobHex = (mew.cats and mew.cats.rawBlobHex) and mew.cats.rawBlobHex(cid) or nil
        local entry = {
            name = c.name or "Veteran",
            collar = c.collar or "Collarless",
            level = c.level or 1,
            totalStats = c.totalStats or 35,
            prestigeRank = (type(prof) == "table" and tonumber(prof.rank)) or 0,
        }
        if type(blobHex) == "string" and #blobHex >= 8 then
            entry.blobHex = blobHex
        end
        table.insert(catPayloads, entry)
    end

    local ownerName = tostring(opts.ownerName or opts.playerName or "Trainer")
    local contentHash = (mew.classes and mew.classes.contentHash) and mew.classes.contentHash() or "vanilla"
    local customClasses = opts.customClasses or ((mew.classes and mew.classes.custom) and mew.classes.custom() or {})
    local req = {
        ownerName = ownerName,
        squadName = tostring(opts.squadName or (ownerName .. "'s Veterans")),
        contentHash = opts.contentHash or contentHash,
        cats = catPayloads,
    }
    if type(customClasses) == "table" and #customClasses > 0 then
        req.customClasses = customClasses
    end
    if opts.tier then req.tier = opts.tier end

    local resp, rawResp = mew.net.gauntlet.uploadDefender(req, opts.serverUrl)
    if type(resp) ~= "table" or resp.ok ~= true or not resp.defenderCode then
        return false, "Defender upload failed: " .. tostring(rawResp or "")
    end

    if type(mod.storage) == "table" and type(mod.storage.set) == "function" then
        pcall(mod.storage.set, "uploadedDefender", {
            defenderCode = resp.defenderCode,
            ownerToken = resp.ownerToken,
            tier = resp.tier,
            squadName = req.squadName,
            catIds = pickedIds,
            serverUrl = opts.serverUrl,
        })
    end

    appendLog("UPLOAD", string.format("Uploaded autonomous defender [%s] (%s, tier=%s, %d cat(s))",
        tostring(resp.defenderCode), req.squadName, tostring(resp.tier), #catPayloads))
    updateHud(string.format("DEFENDER UPLOADED: %s (%s)", tostring(resp.defenderCode), tostring(resp.tier)))
    return true, resp
end

function api.getUploadedDefender()
    if type(mod.storage) == "table" and type(mod.storage.get) == "function" then
        local ok, saved = pcall(mod.storage.get, "uploadedDefender", nil)
        if ok and type(saved) == "table" then return saved end
    end
    return nil
end

function api.removeDefender(defenderCode, serverUrl)
    local saved = api.getUploadedDefender()
    local code = (defenderCode and defenderCode ~= "") and defenderCode or (saved and saved.defenderCode) or ""
    local token = (saved and saved.ownerToken) or ""
    if code == "" or token == "" then
        return false, "No uploaded defender credentials stored"
    end
    local resp = mew.net.gauntlet.removeDefender(code, token, serverUrl or (saved and saved.serverUrl))
    if type(resp) == "table" and resp.ok == true then
        if type(mod.storage) == "table" and type(mod.storage.delete) == "function" then
            pcall(mod.storage.delete, "uploadedDefender")
        end
        appendLog("REMOVE", "Removed autonomous defender " .. code)
        return true, resp
    end
    return false, "Failed to remove defender " .. code
end

function api.enableLiveDefense(roomCode, serverUrl)
    local saved = api.getUploadedDefender()
    if not saved or not saved.defenderCode or not saved.ownerToken then
        return false, "Upload a defender first via uploadDefender()"
    end
    local resp = mew.net.gauntlet.setLiveDefense(
        saved.defenderCode, saved.ownerToken, roomCode, serverUrl or saved.serverUrl)
    return type(resp) == "table" and resp.ok == true, resp
end

function api.disableLiveDefense(serverUrl)
    return api.enableLiveDefense(nil, serverUrl)
end

function api.listLeaderboard(tier, serverUrl)
    if not (mew.net and mew.net.gauntlet and mew.net.gauntlet.listDefenders) then
        return false, "mew.net.gauntlet API unavailable"
    end
    local resp = mew.net.gauntlet.listDefenders(tier, serverUrl)
    if type(resp) ~= "table" or type(resp.defenders) ~= "table" then
        return false, "Failed to fetch gauntlet leaderboard"
    end
    return true, resp.defenders
end

-- ============================================================================
-- 3. 5-Stage Elite Four + Champion Gauntlet Engine
-- ============================================================================

function api.startGauntlet(opts)
    opts = opts or {}
    local eligible = roster.getEligible()
    if #eligible < 1 then
        return false, "Need at least 1 living retired cat in save to enter Prestige Gauntlet"
    end

    local byId = {}
    for _, c in ipairs(eligible) do byId[c.id] = c end
    local playerIds = {}
    local playerSet = {}
    if type(opts.catIds) == "table" and #opts.catIds > 0 then
        for i = 1, math.min(4, #opts.catIds) do
            local cid = tonumber(opts.catIds[i])
            if cid and byId[cid] then
                table.insert(playerIds, cid)
                playerSet[cid] = true
            end
        end
    else
        local squadSize = math.min(tonumber(opts.squadSize) or 2, #eligible)
        for i = 1, squadSize do
            table.insert(playerIds, eligible[i].id)
            playerSet[eligible[i].id] = true
        end
    end
    if #playerIds == 0 then
        return false, "No valid retired cats selected"
    end

    local profiles = loadProfilesMap()
    local playerSummary = {}
    for _, cid in ipairs(playerIds) do
        local c = byId[cid]
        local prof = profiles[tostring(cid)]
        table.insert(playerSummary, {
            level = c.level or 1,
            totalStats = c.totalStats or 35,
            prestigeRank = (type(prof) == "table" and tonumber(prof.rank)) or 0,
        })
    end

    local tier = opts.tier or proto.computeTier(playerSummary)
    local stageCount = math.max(1, math.min(5, tonumber(opts.stageCount) or 5))
    local ctrlMode = opts.controlMode or getCfg("controlMode", "manual")
    state.controlMode = ctrlMode
    state.challengerName = tostring(opts.challengerName or opts.playerName or "Trainer")
    state.serverUrl = opts.serverUrl
    state.tier = tier
    state.playerCatIds = playerIds
    state.playerCatHp = {}
    state.online = false
    state.runId = ""

    -- Try online Elite Four + Champion ladder first unless offline requested
    local stages = nil
    if opts.offline ~= true and mew.net and mew.net.gauntlet and mew.net.gauntlet.startRun then
        local savedDef = api.getUploadedDefender()
        local contentHash = (mew.classes and mew.classes.contentHash) and mew.classes.contentHash() or "vanilla"
        local req = {
            challengerName = state.challengerName,
            tier = tier,
            stageCount = stageCount,
            contentHash = opts.contentHash or contentHash,
        }
        if opts.strictContentMatch == true then req.strictContentMatch = true end
        if savedDef and savedDef.defenderCode then req.excludeDefenderCode = savedDef.defenderCode end
        if savedDef and savedDef.ownerToken then req.ownerToken = savedDef.ownerToken end
        local resp = mew.net.gauntlet.startRun(req, opts.serverUrl)
        if type(resp) == "table" and resp.ok == true and type(resp.run) == "table" and type(resp.run.stages) == "table" then
            state.online = true
            state.runId = tostring(resp.runId or resp.run.runId or "")
            stages = resp.run.stages
        end
    end

    if not stages or #stages == 0 then
        stages = proto.buildOfflineStages(eligible, playerSet, #playerIds, stageCount)
    end

    state.stages = stages
    state.currentStage = 1
    state.active = true
    state.status = "active"

    appendLog("START", string.format("Started %s %d-stage Prestige Gauntlet (tier=%s, mode=%s, cats=%d)",
        state.online and "ONLINE" or "OFFLINE", #stages, tier, ctrlMode, #playerIds))
    updateHud(string.format("PRESTIGE GAUNTLET (%s) — Stage 1/%d", string.upper(tier), #stages))

    if opts.autoSpawn == true then
        api.startNextStage()
    end
    return true, api.status()
end

function api.startNextStage()
    if not state.active then
        return false, "No active Prestige Gauntlet run"
    end
    local stageObj = state.stages[state.currentStage]
    if not stageObj then
        return false, "No pending Gauntlet stage"
    end

    applyControlModeToArena(state.controlMode)

    -- Check if live 1v1 defense takeover is requested and available
    if state.controlMode == "live_1v1" and stageObj.liveDefenseRoom and mew.net and mew.net.matchmaker then
        local joined = mew.net.matchmaker.joinRoom(stageObj.liveDefenseRoom, state.challengerName, state.serverUrl)
        if joined then
            appendLog("LIVE_1V1", "Joined defender's live 1v1 room " .. tostring(stageObj.liveDefenseRoom))
            updateHud("LIVE 1v1 DEFENSE — Room " .. tostring(stageObj.liveDefenseRoom))
            return true, { stage = stageObj.stage, liveRoom = stageObj.liveDefenseRoom }
        end
    end

    -- Spawn on active battle board if ready
    if not (mew.vs and mew.vs.startMatch) then
        return false, "mew.vs.startMatch unavailable"
    end

    local hasBlobs = false
    for _, c in ipairs(stageObj.cats or {}) do
        if type(c.blobHex) == "string" and #c.blobHex >= 32 then
            hasBlobs = true
            break
        end
    end

    if hasBlobs and mew.vs.spawnFromBlob then
        -- Launch clean arena with player squad on P1, then spawn uploaded defender blobs on faction 2
        local ok = mew.vs.startMatch(state.playerCatIds, {}, "gauntlet", stageObj.arena)
        if not ok then return false, "VsArena.StartMatch failed" end
        local spawnedDef = 0
        for idx, c in ipairs(stageObj.cats or {}) do
            if type(c.blobHex) == "string" and #c.blobHex >= 32 then
                if mew.classes and mew.classes.validateCat then
                    local rep = mew.classes.validateCat(c.blobHex)
                    if type(rep) == "table" and rep.spawnDbChecked == true and rep.compatible == false then
                        appendLog("COMPAT", string.format("Remote defender cat '%s' (%s): %s",
                            tostring(c.name or "Defender"), tostring(rep.collar or ""), tostring(rep.summary or "")))
                    end
                end
                local tx = (idx <= 2) and 8 or 7
                local ty = 2 + ((idx - 1) * 2) % 6
                local sr = mew.vs.spawnFromBlob(c.blobHex, c.name or "Defender", tx, ty, 2, -1, 0)
                if type(sr) == "table" and sr.ok then spawnedDef = spawnedDef + 1 end
            end
        end
        applyCarryOverAndStorageAura()
        appendLog("STAGE", string.format("Stage %d/%d @ %s vs %s (%d uploaded blob(s))",
            stageObj.stage, #state.stages, stageObj.arena, tostring(stageObj.squadName), spawnedDef))
        updateHud(string.format("STAGE %d/%d: vs %s", stageObj.stage, #state.stages, tostring(stageObj.squadName)))
        return true, { stage = stageObj.stage, arena = stageObj.arena, spawnedDefenders = spawnedDef }
    end

    -- Local/offline defender IDs
    local p2Ids = {}
    for _, c in ipairs(stageObj.cats or {}) do
        if c.id then table.insert(p2Ids, c.id) end
    end
    local ok = mew.vs.startMatch(state.playerCatIds, p2Ids, "gauntlet", stageObj.arena)
    if not ok then return false, "VsArena.StartMatch failed" end
    applyCarryOverAndStorageAura()
    appendLog("STAGE", string.format("Stage %d/%d @ %s vs %s (%d defender(s))",
        stageObj.stage, #state.stages, stageObj.arena, tostring(stageObj.squadName), #p2Ids))
    updateHud(string.format("STAGE %d/%d: vs %s", stageObj.stage, #state.stages, tostring(stageObj.squadName)))
    return true, { stage = stageObj.stage, arena = stageObj.arena, spawnedDefenders = #p2Ids }
end

local function awardGauntletClearPrestige()
    local profiles = loadProfilesMap()
    local maxRank = tonumber(proto.DEFAULT_CAPS.maxRank) or 4
    local awarded = {}
    for _, cid in ipairs(state.playerCatIds) do
        local p = getOrCreateProfile(profiles, cid)
        p.gauntletClears = (p.gauntletClears or 0) + 1
        if (p.rank or 0) < maxRank then
            p.rank = (p.rank or 0) + 1
        end
        local maxTotal = tonumber(getCfg("maxTotal", proto.DEFAULT_CAPS.maxTotal)) or 4
        if (p.totalStatBonus or 0) + (p.unspentPoints or 0) < maxTotal then
            p.unspentPoints = (p.unspentPoints or 0) + 1
        end
        table.insert(awarded, {
            catId = cid,
            rank = p.rank,
            rankTitle = proto.rankTitle(p.rank),
            unspentPoints = p.unspentPoints,
        })
    end
    saveProfilesMap(profiles)
    return awarded
end

function api.recordStageResult(won)
    if not state.active then
        return false, "No active Gauntlet run"
    end
    local stageObj = state.stages[state.currentStage]
    if not stageObj then
        return false, "Invalid Gauntlet stage"
    end

    local serverResp = nil
    if state.online and state.runId ~= "" and mew.net and mew.net.gauntlet and mew.net.gauntlet.reportStage then
        serverResp = mew.net.gauntlet.reportStage(
            state.runId,
            { stage = state.currentStage, won = (won == true) },
            state.serverUrl)
    end

    if won == true then
        stageObj.status = "won"
        captureCarryOverHp()
        if state.currentStage >= #state.stages then
            state.active = false
            state.status = "cleared"
            local awarded = awardGauntletClearPrestige()
            appendLog("CLEAR", string.format("GAUNTLET CLEARED! Awarded Prestige to %d cat(s)!", #awarded))
            updateHud("GAUNTLET CHAMPION! Return to House to claim Breeding Stat Upgrades!")
            mew.hooks.emit("prestige_gauntlet.cleared", {
                runId = state.runId,
                tier = state.tier,
                awarded = awarded,
            })
            return true, { cleared = true, awarded = awarded, server = serverResp }
        else
            state.currentStage = state.currentStage + 1
            appendLog("ADVANCE", string.format("Cleared Stage %d! Next: Stage %d/%d",
                state.currentStage - 1, state.currentStage, #state.stages))
            updateHud(string.format("STAGE %d CLEARED! Ready for Stage %d/%d",
                state.currentStage - 1, state.currentStage, #state.stages))
            return true, { cleared = false, nextStage = state.currentStage, server = serverResp }
        end
    else
        stageObj.status = "lost"
        state.active = false
        state.status = "failed"
        appendLog("DEFEAT", string.format("Gauntlet ended at Stage %d/%d (zero permadeath — cats safe!)",
            state.currentStage, #state.stages))
        updateHud(string.format("GAUNTLET ENDED AT STAGE %d/%d (All cats safe)", state.currentStage, #state.stages))
        return true, { cleared = false, failed = true, stage = state.currentStage, server = serverResp }
    end
end

-- ============================================================================
-- 4. Prestige Profiles & Safe Breeding-Inheritable Stat Upgrades
-- ============================================================================

function api.getPrestigeProfile(catId)
    local profiles = loadProfilesMap()
    local p = getOrCreateProfile(profiles, catId)
    return {
        catId = p.catId,
        rank = p.rank,
        rankTitle = proto.rankTitle(p.rank),
        unspentPoints = p.unspentPoints,
        statBonuses = p.statBonuses,
        totalStatBonus = p.totalStatBonus,
        gauntletClears = p.gauntletClears,
        defenseWins = p.defenseWins,
        injuriesCleared = p.injuriesCleared or 0,
    }
end

function api.claimPrestigeUpgrade(catId, statName)
    local normStat = proto.normalizeStatName(statName)
    if not normStat then
        return false, "Invalid stat name (expected str, dex, con, int, spd, cha, or lck)"
    end
    local profiles = loadProfilesMap()
    local p = getOrCreateProfile(profiles, catId)
    if (p.unspentPoints or 0) < 1 then
        return false, "Cat #" .. tostring(catId) .. " has 0 unspent Prestige stat points"
    end

    local maxPerStat = tonumber(getCfg("maxPerStat", proto.DEFAULT_CAPS.maxPerStat)) or 2
    local maxTotal = tonumber(getCfg("maxTotal", proto.DEFAULT_CAPS.maxTotal)) or 4
    local curStatBonus = tonumber(p.statBonuses[normStat]) or 0
    if curStatBonus >= maxPerStat then
        return false, string.format("Stat '%s' already at Prestige cap (+%d)", normStat, maxPerStat)
    end
    if (p.totalStatBonus or 0) >= maxTotal then
        return false, string.format("Cat #%s already at lifetime Prestige cap (+%d)", tostring(catId), maxTotal)
    end

    local mode = getCfg("breedingUpgrades", "storage_only")
    local backupPath = ""
    local detail = ""
    if mode == "house_live_save" then
        if not (mew.liveCats and mew.liveCats.applyPrestigeBoost) then
            return false, "mew.liveCats.applyPrestigeBoost unavailable"
        end
        local ok, msg, bk = mew.liveCats.applyPrestigeBoost(tonumber(catId), normStat, 1)
        if not ok then
            return false, tostring(msg or "House breeding boost failed")
        end
        detail = tostring(msg)
        backupPath = tostring(bk or "")
    else
        detail = string.format("Recorded +1 %s Prestige bonus in mod_storage (storage_only mode; .sav untouched)",
            string.upper(normStat))
    end

    p.unspentPoints = p.unspentPoints - 1
    p.statBonuses[normStat] = curStatBonus + 1
    p.totalStatBonus = (p.totalStatBonus or 0) + 1
    saveProfilesMap(profiles)

    appendLog("PRESTIGE", detail)
    return true, {
        catId = tonumber(catId),
        stat = normStat,
        mode = mode,
        detail = detail,
        backupPath = backupPath,
        profile = api.getPrestigeProfile(catId),
    }
end

function api.claimInjuryClear(catId, statName)
    local normStat = proto.normalizeStatName(statName)
    if not normStat then
        return false, "Invalid stat name"
    end
    local profiles = loadProfilesMap()
    local p = getOrCreateProfile(profiles, catId)
    if (p.rank or 0) < 3 then
        return false, "Injury Clear perk requires Prestige Rank III (Gold Master)"
    end
    if (p.unspentPoints or 0) < 1 then
        return false, "Need 1 unspent Prestige point"
    end
    if getCfg("breedingUpgrades", "storage_only") ~= "house_live_save" then
        return false, "Enable breedingUpgrades='house_live_save' to clear House CatData injuries"
    end
    local ok, msg, bk = mew.liveCats.clearInjuryStat(tonumber(catId), normStat)
    if not ok then
        return false, tostring(msg)
    end
    p.unspentPoints = p.unspentPoints - 1
    p.injuriesCleared = (p.injuriesCleared or 0) + 1
    saveProfilesMap(profiles)
    appendLog("INJURY_CLEAR", tostring(msg))
    return true, { detail = tostring(msg), backupPath = tostring(bk or ""), profile = api.getPrestigeProfile(catId) }
end

function api.status()
    return {
        active = state.active,
        online = state.online,
        runId = state.runId,
        status = state.status,
        tier = state.tier,
        controlMode = state.controlMode,
        breedingUpgrades = getCfg("breedingUpgrades", "storage_only"),
        currentStage = state.currentStage,
        totalStages = #state.stages,
        playerCatIds = cloneArray(state.playerCatIds),
        stages = state.stages,
    }
end

function api.getLog()
    return cloneArray(state.log)
end

function api.stop()
    state.active = false
    state.status = "idle"
    appendLog("STOP", "Prestige Gauntlet stopped")
end

-- ============================================================================
-- Live EventBus Hooks
-- ============================================================================

mod.postfix("vs.matchEnded", function(ctx)
    if not state.active or type(ctx) ~= "table" then return end
    if ctx.winnerTeam == 1 then
        api.recordStageResult(true)
    elseif ctx.winnerTeam == 2 or ctx.winnerTeam == 3 then
        api.recordStageResult(false)
    end
end, 72)

mod.postfix("house.gauntletButtonClicked", function(_ctx)
    appendLog("HOUSE", "Opened Prestige Gauntlet / Multiplayer Hub from House screen")
    updateHud("PRESTIGE GAUNTLET / MP HUB — Ready")
end, 80)

mew.api.register("prestige_gauntlet", api)
mod.log("Initialized v" .. mod.version .. " (Opt-In Multiplayer Hub & Retired-Cat Prestige Gauntlet ready via mew.api.get('prestige_gauntlet'))")
