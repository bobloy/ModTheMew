-- raid_events v0.1.0: Slay-the-Spire-multiplayer-style Shared-HP Raid Boss Events for ModTheMew.
-- Supports both local standalone boss encounters and live/async shared-HP Raid Events on
-- https://mp.mewvoice.com (or local_relay.mjs) with phase shifts, cross-squad buffs,
-- damage leaderboards, EventBus hooks, and zero campaign `.sav` mutation.

local roster = mew.api.get("vs_roster")
if not roster then
    mod.log("ERROR: required dependency API 'vs_roster' is not registered")
    return
end

local proto = mod.include("protocol.lua")

local state = {
    active = false,
    online = false,
    raidCode = "",
    hostToken = "",
    serverUrl = nil,
    playerName = "Raider",
    squadName = "Raider's Squad",
    presetId = "mega_behemoth",
    bossName = "The Mega Behemoth",
    arena = "open_pit",
    maxHp = 600,
    currentHp = 600,
    totalDamage = 0,
    localDamageDealt = 0,
    phaseIndex = 0,
    phaseName = "Awakening",
    activeModifier = "none",
    enrageTurn = 18,
    phases = {},
    turnIndex = 0,
    defeated = false,
    defeatedBy = nil,
    bossPtr = nil,
    squadPtrs = {},
    appliedBuffIds = {},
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
    for i, v in ipairs(src or {}) do
        out[i] = v
    end
    return out
end

local function recordRaidHistory(outcome)
    if type(mod.storage) ~= "table" or type(mod.storage.get) ~= "function" then
        return
    end
    pcall(function()
        local hist = mod.storage.get("history", {})
        if type(hist) ~= "table" then hist = {} end
        table.insert(hist, {
            raidCode = state.raidCode ~= "" and state.raidCode or "LOCAL",
            bossName = state.bossName,
            presetId = state.presetId,
            outcome = outcome,
            damageDealt = state.localDamageDealt,
            turns = state.turnIndex,
        })
        while #hist > 25 do
            table.remove(hist, 1)
        end
        mod.storage.set("history", hist)
        local kills = tonumber(mod.storage.get("bossKills", 0)) or 0
        if outcome == "defeated" then
            mod.storage.set("bossKills", kills + 1)
        end
        local lifetimeDmg = tonumber(mod.storage.get("lifetimeDamage", 0)) or 0
        mod.storage.set("lifetimeDamage", lifetimeDmg + state.localDamageDealt)
    end)
end

local function updateBannerAndHud(bannerText)
    local hpPct = state.maxHp > 0 and math.floor((state.currentHp * 1000) / state.maxHp) / 10 or 0
    local codeTag = state.raidCode ~= "" and ("[" .. state.raidCode .. "] ") or "[LOCAL] "
    local status = string.format(
        "RAID %s%s | HP %d/%d (%.1f%%) | P%d: %s | Turn=%d | YourDmg=%d",
        codeTag, state.bossName, state.currentHp, state.maxHp, hpPct,
        state.phaseIndex + 1, state.phaseName, state.turnIndex, state.localDamageDealt)
    if mew.ui and mew.ui.setStatus then
        mew.ui.setStatus(status)
    end
    if bannerText and mew.ui and mew.ui.lobbySetBanner then
        mew.ui.lobbySetBanner(bannerText, 3)
    end
end

local function applySquadBuffEffect(buff)
    if not buff or type(buff) ~= "table" then return end
    local val = tonumber(buff.value) or 3
    if buff.type == "rally_roar" or buff.type == "warding_bell" then
        if mew.combat and mew.combat.all and mew.combat.setHp then
            for _, f in ipairs(mew.combat.all()) do
                if not f.isDead and f.faction == 1 and (f.hp or 0) > 0 then
                    local cap = math.max(f.maxHp or f.hp, f.hp)
                    mew.combat.setHp(f.ptr, math.min(cap, f.hp + val))
                end
            end
        end
        appendLog("BUFF", string.format("Applied %s from %s (+%d HP to living squad cats)",
            tostring(buff.label or buff.type), tostring(buff.fromPlayer or "Ally"), val))
    else
        appendLog("BUFF", string.format("Received %s from %s",
            tostring(buff.label or buff.type), tostring(buff.fromPlayer or "Ally")))
    end
end

local function applyPhaseModifier(phase)
    if not phase then return end
    if phase.modifier == "boss_fortify" and state.bossPtr and mew.combat and mew.combat.all and mew.combat.setHp then
        for _, f in ipairs(mew.combat.all()) do
            if f.ptr == state.bossPtr and not f.isDead and (f.hp or 0) > 0 then
                mew.combat.setHp(f.ptr, f.hp + 10)
                break
            end
        end
    elseif phase.modifier == "purrgatory_overtime" then
        roster.applyArenaModifiers({ "purrgatory_overtime" }, { overtimeDamage = 2 })
    end
end

local function syncFromServerSnapshot(raid)
    if type(raid) ~= "table" then return end
    local prevPhase = state.phaseIndex
    state.raidCode = tostring(raid.raidCode or state.raidCode)
    state.bossName = tostring(raid.bossName or state.bossName)
    state.presetId = tostring(raid.bossPreset or state.presetId)
    state.arena = tostring(raid.arena or state.arena)
    state.maxHp = tonumber(raid.maxHp) or state.maxHp
    state.currentHp = tonumber(raid.currentHp) or state.currentHp
    state.totalDamage = tonumber(raid.totalDamage) or state.totalDamage
    state.phaseIndex = tonumber(raid.phaseIndex) or state.phaseIndex
    state.phaseName = tostring(raid.phaseName or state.phaseName)
    state.activeModifier = tostring(raid.activeModifier or state.activeModifier)
    state.enrageTurn = tonumber(raid.enrageTurn) or state.enrageTurn
    if type(raid.phases) == "table" and #raid.phases > 0 then
        state.phases = raid.phases
    end
    if raid.status == "defeated" then
        state.defeated = true
        state.defeatedBy = raid.defeatedBy
        state.active = false
    elseif raid.status == "closed" then
        state.active = false
    end

    if type(raid.squadBuffs) == "table" then
        for _, b in ipairs(raid.squadBuffs) do
            if type(b) == "table" and b.id and not state.appliedBuffIds[b.id] then
                state.appliedBuffIds[b.id] = true
                if b.fromPlayer ~= state.playerName then
                    applySquadBuffEffect(b)
                end
            end
        end
    end

    if state.phaseIndex > prevPhase then
        local activePhase = state.phases[state.phaseIndex + 1] or { name = state.phaseName, modifier = state.activeModifier }
        applyPhaseModifier(activePhase)
        updateBannerAndHud(string.format("RAID PHASE %d: %s!", state.phaseIndex + 1, state.phaseName))
        mew.hooks.emit("raid_events.phaseShift", {
            raidCode = state.raidCode,
            bossName = state.bossName,
            phaseIndex = state.phaseIndex,
            phaseName = state.phaseName,
            modifier = state.activeModifier,
            currentHp = state.currentHp,
            maxHp = state.maxHp,
        })
    end
end

local function spawnRaidBoard(squadIds, bossCatId, localBossHp)
    if not (mew.vs and mew.vs.startMatch) then
        return false, "mew.vs.startMatch unavailable"
    end
    if mew.vs.setAutoEnd then mew.vs.setAutoEnd(false) end
    if mew.vs.setHumanP2 then mew.vs.setHumanP2(false) end
    if mew.vs.setTournamentAi then mew.vs.setTournamentAi(false) end

    local ok = mew.vs.startMatch(squadIds, { bossCatId }, "raid_boss", state.arena)
    if not ok then
        return false, "VsArena.StartMatch failed"
    end
    state.bossPtr = nil
    state.squadPtrs = {}
    if mew.combat and mew.combat.all then
        for _, f in ipairs(mew.combat.all()) do
            if not f.isDead then
                if f.faction == 2 and not state.bossPtr then
                    state.bossPtr = f.ptr
                    if localBossHp and mew.combat.setHp then
                        mew.combat.setHp(f.ptr, localBossHp)
                    end
                elseif f.faction == 1 then
                    state.squadPtrs[f.ptr] = true
                end
            end
        end
    end
    return true
end

local api = {
    version = mod.version,
    protocol = proto,
}

function api.listPresets()
    local names = {}
    for k, _ in pairs(proto.BOSS_PRESETS) do
        table.insert(names, k)
    end
    table.sort(names)
    return names
end

function api.getPreset(presetId)
    return proto.getPreset(presetId)
end

function api.listBuffs()
    local names = {}
    for k, _ in pairs(proto.SQUAD_BUFFS) do
        table.insert(names, k)
    end
    table.sort(names)
    return names
end

--- Start a standalone local Shared-HP Raid Boss encounter (zero server required).
function api.startLocalRaid(opts)
    opts = opts or {}
    local preset = proto.getPreset(opts.bossPreset or opts.preset or "mega_behemoth")
    state.active = true
    state.online = false
    state.raidCode = ""
    state.hostToken = ""
    state.playerName = tostring(opts.playerName or "Raider")
    state.squadName = tostring(opts.squadName or (state.playerName .. "'s Squad"))
    state.presetId = preset.id
    state.bossName = tostring(opts.bossName or preset.bossName)
    state.arena = tostring(opts.arena or preset.arena)
    state.maxHp = tonumber(opts.maxHp) or preset.maxHp
    state.currentHp = state.maxHp
    state.totalDamage = 0
    state.localDamageDealt = 0
    state.phaseIndex = 0
    state.phaseName = preset.phases[1].name
    state.activeModifier = preset.phases[1].modifier
    state.enrageTurn = tonumber(opts.enrageTurn) or preset.enrageTurn
    state.phases = preset.phases
    state.turnIndex = 0
    state.defeated = false
    state.defeatedBy = nil
    state.appliedBuffIds = {}

    if opts.spawnOnBoard ~= false then
        local eligible = roster.getEligible()
        if #eligible >= 2 then
            local squadSize = math.min(tonumber(opts.squadSize) or 2, #eligible - 1)
            local squadIds = {}
            for i = 1, squadSize do
                table.insert(squadIds, eligible[i].id)
            end
            local bossId = eligible[#eligible].id
            spawnRaidBoard(squadIds, bossId, tonumber(opts.localBoardHp) or preset.localBoardHp)
        end
    end

    appendLog("START", string.format("Local raid started vs %s (%d HP @ %s)",
        state.bossName, state.maxHp, state.arena))
    updateBannerAndHud(string.format("RAID BOSS: %s (%d HP)", state.bossName, state.maxHp))
    return true, api.status()
end

--- Host a Shared-HP online Raid Event on `mp.mewvoice.com` (or configured matchmaker server).
function api.hostOnlineRaid(opts)
    opts = opts or {}
    if not (mew.net and mew.net.raids and mew.net.raids.create) then
        return false, "mew.net.raids API unavailable"
    end
    local preset = proto.getPreset(opts.bossPreset or opts.preset or "mega_behemoth")
    local req = {
        bossPreset = preset.id,
        bossName = tostring(opts.bossName or preset.bossName),
        maxHp = tonumber(opts.maxHp) or preset.maxHp,
        arena = tostring(opts.arena or preset.arena),
        hostName = tostring(opts.playerName or opts.hostName or "RaidHost"),
        enrageTurn = tonumber(opts.enrageTurn) or preset.enrageTurn,
        isPublic = opts.isPublic ~= false,
    }
    local resp = mew.net.raids.create(req, opts.serverUrl)
    if type(resp) ~= "table" or resp.ok ~= true or not resp.raidCode then
        local err = (type(resp) == "table" and type(resp.error) == "table" and resp.error.message)
            or (type(resp) == "table" and tostring(resp.error or "raid create failed"))
            or "raid create failed"
        return false, err
    end

    state.active = true
    state.online = true
    state.raidCode = tostring(resp.raidCode)
    state.hostToken = tostring(resp.hostToken or "")
    state.serverUrl = opts.serverUrl
    state.playerName = req.hostName
    state.squadName = tostring(opts.squadName or (req.hostName .. "'s Squad"))
    state.localDamageDealt = 0
    state.turnIndex = 0
    state.defeated = false
    state.defeatedBy = nil
    state.appliedBuffIds = {}
    syncFromServerSnapshot(resp.raid)

    if mew.ui and mew.ui.lobbySetRoomCode then
        mew.ui.lobbySetRoomCode(state.raidCode)
    end
    appendLog("HOST", string.format("Hosted online Raid %s vs %s (%d shared HP)",
        state.raidCode, state.bossName, state.maxHp))
    updateBannerAndHud(string.format("RAID CODE: %s — %s (%d HP)", state.raidCode, state.bossName, state.maxHp))
    return true, resp
end

--- Join an existing Shared-HP online Raid Event by 4-char raidCode.
function api.joinOnlineRaid(raidCode, playerName, squadName, serverUrl)
    if not (mew.net and mew.net.raids and mew.net.raids.join) then
        return false, "mew.net.raids API unavailable"
    end
    local pName = tostring(playerName or "Raider")
    local sName = tostring(squadName or (pName .. "'s Squad"))
    local resp = mew.net.raids.join(raidCode, { playerName = pName, squadName = sName }, serverUrl)
    if type(resp) ~= "table" or resp.ok ~= true then
        return false, "Failed to join raid " .. tostring(raidCode)
    end

    state.active = true
    state.online = true
    state.raidCode = tostring(resp.raidCode or raidCode)
    state.hostToken = ""
    state.serverUrl = serverUrl
    state.playerName = pName
    state.squadName = sName
    state.localDamageDealt = 0
    state.turnIndex = 0
    state.defeated = false
    state.appliedBuffIds = {}
    syncFromServerSnapshot(resp.raid)

    if mew.ui and mew.ui.lobbySetRoomCode then
        mew.ui.lobbySetRoomCode(state.raidCode)
    end
    appendLog("JOIN", string.format("Joined online Raid %s (%s: %d/%d HP)",
        state.raidCode, state.bossName, state.currentHp, state.maxHp))
    updateBannerAndHud(string.format("JOINED RAID %s — %s (%d/%d HP)",
        state.raidCode, state.bossName, state.currentHp, state.maxHp))
    return true, resp
end

--- Poll latest shared HP, leaderboard, phase, and cross-squad buffs from server.
function api.pollOnlineRaid()
    if not state.online or state.raidCode == "" then
        return false, "No online raid active"
    end
    local resp = mew.net.raids.get(state.raidCode, state.serverUrl)
    if type(resp) ~= "table" or resp.ok ~= true or type(resp.raid) ~= "table" then
        return false, "Failed to poll raid " .. state.raidCode
    end
    syncFromServerSnapshot(resp.raid)
    updateBannerAndHud(nil)
    return true, resp.raid
end

--- Apply damage (and optional cross-squad buff) to the active Shared-HP Raid Boss.
function api.reportDamage(damage, catName, abilityName, buffType)
    if not state.active then
        return false, "No active raid event"
    end
    local dmg = math.max(0, math.floor(tonumber(damage) or 0))
    local buffObj = nil
    if buffType and buffType ~= "" then
        local def = proto.getBuff(buffType)
        buffObj = { type = def.type, label = def.label, value = def.value }
        if def.type == "shatter_armor" then
            dmg = dmg + def.value
        end
    end
    if dmg == 0 and not buffObj then
        return false, "Nothing to report"
    end

    if state.online and state.raidCode ~= "" then
        local payload = {
            playerName = state.playerName,
            squadName = state.squadName,
            damage = dmg,
            catName = catName or "",
            abilityName = abilityName or "",
        }
        if buffObj then payload.buff = buffObj end
        local resp = mew.net.raids.reportDamage(state.raidCode, payload, state.serverUrl)
        if type(resp) ~= "table" or resp.ok ~= true then
            return false, "Server rejected raid damage report"
        end
        state.localDamageDealt = state.localDamageDealt + (tonumber(resp.appliedDamage) or 0)
        syncFromServerSnapshot(resp.raid)
        if resp.defeated then
            recordRaidHistory("defeated")
            updateBannerAndHud(string.format("RAID VICTORY! %s DEFEATED!", state.bossName))
            mew.hooks.emit("raid_events.bossDefeated", {
                raidCode = state.raidCode,
                bossName = state.bossName,
                defeatedBy = state.defeatedBy or state.playerName,
                totalDamage = state.totalDamage,
            })
        else
            updateBannerAndHud(nil)
        end
        return true, resp
    end

    -- Offline / local shared-HP tracking
    local applied = math.min(state.currentHp, dmg)
    state.currentHp = math.max(0, state.currentHp - applied)
    state.totalDamage = state.totalDamage + applied
    state.localDamageDealt = state.localDamageDealt + applied
    local prevPhase = state.phaseIndex
    local nextIdx, nextPhase = proto.resolvePhase(state.currentHp, state.maxHp, state.phases)
    local phaseChanged = nextIdx > prevPhase
    state.phaseIndex = nextIdx
    state.phaseName = nextPhase.name
    state.activeModifier = nextPhase.modifier

    if buffObj then
        applySquadBuffEffect({ type = buffObj.type, label = buffObj.label, value = buffObj.value, fromPlayer = state.playerName })
    end
    if phaseChanged then
        applyPhaseModifier(nextPhase)
        appendLog("PHASE", string.format("%s shifted to Phase %d: %s", state.bossName, nextIdx + 1, nextPhase.name))
        updateBannerAndHud(string.format("RAID PHASE %d: %s!", nextIdx + 1, nextPhase.name))
        mew.hooks.emit("raid_events.phaseShift", {
            raidCode = "LOCAL",
            bossName = state.bossName,
            phaseIndex = nextIdx,
            phaseName = nextPhase.name,
            modifier = nextPhase.modifier,
            currentHp = state.currentHp,
            maxHp = state.maxHp,
        })
    end
    if state.currentHp == 0 then
        state.defeated = true
        state.defeatedBy = state.playerName
        state.active = false
        recordRaidHistory("defeated")
        appendLog("VICTORY", string.format("%s defeated in %d turn(s)!", state.bossName, state.turnIndex))
        updateBannerAndHud(string.format("RAID VICTORY! %s DEFEATED!", state.bossName))
        mew.hooks.emit("raid_events.bossDefeated", {
            raidCode = "LOCAL",
            bossName = state.bossName,
            defeatedBy = state.playerName,
            totalDamage = state.totalDamage,
        })
    else
        updateBannerAndHud(nil)
    end
    return true, {
        ok = true,
        appliedDamage = applied,
        phaseChanged = phaseChanged,
        newPhaseIndex = state.phaseIndex,
        newPhaseName = state.phaseName,
        defeated = state.defeated,
        currentHp = state.currentHp,
        maxHp = state.maxHp,
    }
end

--- Broadcast a Spire-with-Friends-style cross-squad raid buff (`rally_roar`, `shatter_armor`, `warding_bell`).
function api.sendSquadBuff(buffType)
    return api.reportDamage(0, "", "", buffType or "rally_roar")
end

--- Close an online Raid Event using the stored hostToken.
function api.closeOnlineRaid()
    if not state.online or state.raidCode == "" or state.hostToken == "" then
        return false, "No hosted online raid to close"
    end
    local resp = mew.net.raids.close(state.raidCode, state.hostToken, state.serverUrl)
    state.active = false
    appendLog("CLOSE", "Closed online Raid " .. state.raidCode)
    return type(resp) == "table" and resp.ok == true, resp
end

function api.status()
    return {
        active = state.active,
        online = state.online,
        raidCode = state.raidCode,
        bossName = state.bossName,
        presetId = state.presetId,
        arena = state.arena,
        maxHp = state.maxHp,
        currentHp = state.currentHp,
        totalDamage = state.totalDamage,
        localDamageDealt = state.localDamageDealt,
        phaseIndex = state.phaseIndex,
        phaseName = state.phaseName,
        activeModifier = state.activeModifier,
        turnIndex = state.turnIndex,
        defeated = state.defeated,
        defeatedBy = state.defeatedBy,
    }
end

function api.getLog()
    return cloneArray(state.log)
end

function api.getHistory()
    if type(mod.storage) == "table" and type(mod.storage.get) == "function" then
        local ok, h = pcall(mod.storage.get, "history", {})
        if ok and type(h) == "table" then return h end
    end
    return {}
end

function api.stop()
    state.active = false
    state.bossPtr = nil
    state.squadPtrs = {}
    appendLog("STOP", "Raid session stopped")
end

-- ============================================================================
-- Live Combat Hooks (Auto-Report Real Raid Boss Damage + Enrage Turns)
-- ============================================================================

mod.postfix("combat.receiveDamage", function(ctx)
    if not state.active or type(ctx) ~= "table" then return end
    if ctx.isPreview or ctx.speculative then return end
    local dmg = math.floor(tonumber(ctx.amount or ctx.damage or 0) or 0)
    if dmg <= 0 then return end
    local targetPtr = ctx.targetPtr or ctx.victimPtr or ctx.ptr
    local targetFac = tonumber(ctx.targetFaction or ctx.faction)
    if targetFac == nil and targetPtr and mew.combat and mew.combat.faction then
        targetFac = tonumber(mew.combat.faction(targetPtr))
    end
    local isBossHit = (state.bossPtr ~= nil and targetPtr == state.bossPtr)
        or (targetFac == 2)
    if isBossHit then
        api.reportDamage(dmg, tostring(ctx.sourceName or ctx.attacker or ""), tostring(ctx.ability or ""))
    end
end, 70)

mod.postfix("combat.nextTurn", function(ctx)
    if not state.active then return end
    state.turnIndex = (type(ctx) == "table" and tonumber(ctx.turnIndex)) or (state.turnIndex + 1)
    if state.enrageTurn > 0 and state.turnIndex >= state.enrageTurn then
        roster.applyArenaModifiers({ "purrgatory_overtime" }, { overtimeDamage = 2 })
    end
    updateBannerAndHud(nil)
end, 75)

mew.api.register("raid_events", api)
mod.log("Initialized v" .. mod.version .. " (Shared-HP Raid Boss Events ready via mew.api.get('raid_events'))")
