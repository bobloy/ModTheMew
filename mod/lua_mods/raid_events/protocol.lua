-- raid_events/protocol.lua v0.1.0
-- Deterministic boss presets, cross-squad raid buffs, phase transition logic,
-- and wire helpers for ModTheMew Slay-the-Spire-style Shared-HP Raid Events.

local protocol = {
    VERSION = 1,
    WIRE_VERSION = "0.1.0",
}

protocol.MSG = {
    DAMAGE = "RAID_DAMAGE",
    BUFF = "RAID_BUFF",
    PHASE = "RAID_PHASE",
    DEFEATED = "RAID_DEFEATED",
}

protocol.BOSS_PRESETS = {
    mega_behemoth = {
        id = "mega_behemoth",
        bossName = "The Mega Behemoth",
        maxHp = 600,
        localBoardHp = 120,
        arena = "open_pit",
        enrageTurn = 18,
        phases = {
            { hpPct = 100, name = "Awakening", modifier = "none" },
            { hpPct = 66, name = "Armored Shell", modifier = "boss_fortify" },
            { hpPct = 33, name = "Frenzied Enrage", modifier = "purrgatory_overtime" },
        },
    },
    void_matriarch = {
        id = "void_matriarch",
        bossName = "Void Matriarch",
        maxHp = 1200,
        localBoardHp = 160,
        arena = "twin_bridges",
        enrageTurn = 20,
        phases = {
            { hpPct = 100, name = "Astral Veil", modifier = "none" },
            { hpPct = 60, name = "Gravity Collapse", modifier = "arena_hazard" },
            { hpPct = 25, name = "Singularity", modifier = "purrgatory_overtime" },
        },
    },
    purrgatory_titan = {
        id = "purrgatory_titan",
        bossName = "Purrgatory Titan",
        maxHp = 2500,
        localBoardHp = 220,
        arena = "four_pillars",
        enrageTurn = 24,
        phases = {
            { hpPct = 100, name = "Colossus Stirring", modifier = "none" },
            { hpPct = 75, name = "Iron Fur", modifier = "boss_fortify" },
            { hpPct = 50, name = "Blood Moon", modifier = "arena_hazard" },
            { hpPct = 25, name = "Cataclysm", modifier = "purrgatory_overtime" },
        },
    },
}

protocol.SQUAD_BUFFS = {
    rally_roar = {
        type = "rally_roar",
        label = "Rally Roar (+4 HP)",
        value = 4,
        description = "Heals living allied raid cats across participating squads by +4 HP.",
    },
    shatter_armor = {
        type = "shatter_armor",
        label = "Shatter Armor (+15 Bonus Dmg)",
        value = 15,
        description = "Strikes the shared raid boss pool for +15 bonus armor-break damage.",
    },
    warding_bell = {
        type = "warding_bell",
        label = "Warding Bell (+3 Shield HP)",
        value = 3,
        description = "Bolsters allied squad survivability by +3 HP up to maxHp.",
    },
}

function protocol.getPreset(presetId)
    local key = type(presetId) == "string" and string.lower(presetId) or "mega_behemoth"
    return protocol.BOSS_PRESETS[key] or protocol.BOSS_PRESETS.mega_behemoth
end

function protocol.getBuff(buffType)
    local key = type(buffType) == "string" and string.lower(buffType) or "rally_roar"
    return protocol.SQUAD_BUFFS[key] or protocol.SQUAD_BUFFS.rally_roar
end

--- Compute active 0-based phase index and phase table from currentHp / maxHp.
function protocol.resolvePhase(currentHp, maxHp, phases)
    local list = (type(phases) == "table" and #phases > 0) and phases
        or { { hpPct = 100, name = "Awakening", modifier = "none" } }
    local pct = (maxHp and maxHp > 0) and ((math.max(0, currentHp or 0) * 100.0) / maxHp) or 0.0
    local chosenIdx = 0
    local chosen = list[1]
    for i, p in ipairs(list) do
        if pct <= (p.hpPct or 100) then
            chosenIdx = i - 1
            chosen = p
        end
    end
    return chosenIdx, chosen
end

return protocol
