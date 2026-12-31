-- helpers/suite_world_and_combat.lua — Tests mew.world, mew.house, mew.inventory,
-- mew.shop, mew.levelup, mew.liveCats, mew.combat (all 70 functions), and mew.ctrl (all 35 functions).

local M = {}

function M.runBaseline(T)
    -- ── 1. World / Campaign State (`mew.world` — all 23 leaves) ──────
    T.section("world_and_campaign")
    T.assertMembers("mew.world", mew.world, {
        "currentDay", "isInCombat", "directorPtr", "readInt", "gamePhase",
        "chapterNum", "chapterName", "combatType", "difficulty", "setDifficulty",
        "act", "isHouseBoss", "isProductionSave", "elapsedMs", "frameCount",
        "nextEventBonus", "setNextEventBonus", "extraEvents", "setExtraEvents",
        "absoluteDay", "partyCatIds", "actDifficulty", "setActDifficulty",
    })
    T.safeCall("mew.world.queries", function()
        assert(type(mew.world.currentDay()) == "number", "currentDay")
        assert(type(mew.world.absoluteDay()) == "number", "absoluteDay")
        assert(type(mew.world.isInCombat()) == "boolean", "isInCombat")
        assert(type(mew.world.directorPtr()) == "string", "directorPtr")
        assert(type(mew.world.gamePhase()) == "number", "gamePhase")
        assert(type(mew.world.chapterNum()) == "number", "chapterNum")
        assert(type(mew.world.chapterName()) == "string", "chapterName")
        assert(type(mew.world.combatType()) == "number", "combatType")
        assert(type(mew.world.difficulty()) == "number", "difficulty")
        assert(type(mew.world.act()) == "number", "act")
        assert(type(mew.world.isHouseBoss()) == "boolean", "isHouseBoss")
        assert(type(mew.world.isProductionSave()) == "boolean", "isProductionSave")
        assert(type(mew.world.elapsedMs()) == "number", "elapsedMs")
        assert(type(mew.world.frameCount()) == "number", "frameCount")
        assert(type(mew.world.nextEventBonus()) == "number", "nextEventBonus")
        assert(type(mew.world.extraEvents()) == "number", "extraEvents")
        assert(type(mew.world.partyCatIds()) == "table", "partyCatIds")
        assert(type(mew.world.actDifficulty(1)) == "number", "actDifficulty(1)")
        assert(type(mew.world.readInt(0)) == "number", "world.readInt")
        return true
    end, function(v) return v == true end)

    -- ── 2. House / Inventory / Shop / LevelUp / LiveCats ─────────────
    T.section("house_inv_shop_levelup_livecats")
    T.assertMembers("mew.house", mew.house, {
        "isAvailable", "gold", "setGold", "addGold", "food", "setFood", "addFood",
        "blankCollars", "setBlankCollars", "storageUpgrades", "cats",
        "setNoBreed", "passDay", "state",
    })
    T.safeCall("mew.house.queries", function()
        local avail = mew.house.isAvailable()
        assert(type(avail) == "boolean", "house.isAvailable")
        assert(type(mew.house.gold()) == "number", "house.gold")
        assert(type(mew.house.food()) == "number", "house.food")
        assert(type(mew.house.blankCollars()) == "number", "house.blankCollars")
        assert(type(mew.house.storageUpgrades()) == "number", "house.storageUpgrades")
        assert(type(mew.house.cats()) == "table", "house.cats")
        assert(type(mew.house.state()) == "table", "house.state")
        return true
    end, function(v) return v == true end)

    T.assertMembers("mew.inventory", mew.inventory, {
        "isAvailable", "items", "count", "has",
        "adventureCoins", "setAdventureCoins", "addAdventureCoins",
        "adventureFood", "setAdventureFood", "addAdventureFood",
        "adventureBoxes", "setAdventureBoxes", "state",
    })
    T.safeCall("mew.inventory.queries", function()
        assert(type(mew.inventory.isAvailable()) == "boolean", "inventory.isAvailable")
        assert(type(mew.inventory.items()) == "table", "inventory.items")
        assert(type(mew.inventory.items("butchstorage")) == "table", "inventory.items('butchstorage')")
        assert(type(mew.inventory.count()) == "number", "inventory.count")
        assert(type(mew.inventory.count("butchstorage")) == "number", "inventory.count('butchstorage')")
        assert(type(mew.inventory.has("NonExistentItemXYZ")) == "boolean", "inventory.has")
        assert(type(mew.inventory.has("NonExistentItemXYZ", "butchstorage")) == "boolean", "inventory.has(butchstorage)")
        assert(type(mew.inventory.adventureCoins()) == "number", "adventureCoins")
        assert(type(mew.inventory.adventureFood()) == "number", "adventureFood")
        assert(type(mew.inventory.adventureBoxes()) == "number", "adventureBoxes")
        local st = mew.inventory.state()
        assert(type(st) == "table", "inventory.state")
        assert(type(st.butchStorageCount) == "number", "inventory.state.butchStorageCount")
        assert(type(st.isV12) == "boolean", "inventory.state.isV12")
        return true
    end, function(v) return v == true end)

    T.assertMembers("mew.shop", mew.shop, {
        "isOpen", "state", "items", "setCost", "setStock", "setCanSteal", "setAdvantage", "setPickCount",
    })
    T.safeCall("mew.shop.queries", function()
        assert(type(mew.shop.isOpen()) == "boolean", "shop.isOpen")
        assert(type(mew.shop.state()) == "table", "shop.state")
        assert(type(mew.shop.items()) == "table", "shop.items")
        return true
    end, function(v) return v == true end)

    T.assertMembers("mew.levelup", mew.levelup, {
        "isOpen", "state", "options", "rerolls", "setRerolls",
        "maxRerolls", "setMaxRerolls", "setStatMultiplier", "setOptionFullHeal",
    })
    T.safeCall("mew.levelup.queries", function()
        assert(type(mew.levelup.isOpen()) == "boolean", "levelup.isOpen")
        assert(type(mew.levelup.state()) == "table", "levelup.state")
        assert(type(mew.levelup.options()) == "table", "levelup.options")
        assert(type(mew.levelup.rerolls()) == "number", "levelup.rerolls")
        assert(type(mew.levelup.maxRerolls()) == "number", "levelup.maxRerolls")
        return true
    end, function(v) return v == true end)

    T.assertMembers("mew.liveCats", mew.liveCats, {
        "list", "count", "get", "byName", "retired", "party",
        "getVoice", "setVoice", "setBaseStat", "setBonusStat",
        "setLevel", "setClass", "setName", "setLifestage", "setFlags",
        "setBreeding", "setSpell", "setPassive", "applyPrestigeBoost", "clearInjuryStat",
    })
    T.safeCall("mew.liveCats.queries", function()
        local all = mew.liveCats.list()
        assert(type(all) == "table", "liveCats.list")
        assert(type(mew.liveCats.count()) == "number", "liveCats.count")
        assert(type(mew.liveCats.retired()) == "table", "liveCats.retired")
        assert(type(mew.liveCats.party()) == "table", "liveCats.party")
        if #all > 0 then
            local c0 = all[1]
            local byId = mew.liveCats.get(c0.catId)
            assert(type(byId) == "table", "liveCats.get failed")
            local byNm = mew.liveCats.byName(c0.name)
            assert(type(byNm) == "table", "liveCats.byName failed")
            local v = mew.liveCats.getVoice(c0.catId)
            assert(v == nil or type(v) == "table" or type(v) == "string", "liveCats.getVoice invalid")
        end
        return true
    end, function(v) return v == true end)

    -- ── 3. Combat API (`mew.combat` — all 70 leaves) ─────────────────
    T.section("combat_api_surface")
    T.assertMembers("mew.combat", mew.combat, {
        "all", "count", "players", "enemies", "get",
        "setHp", "setMaxHp", "setStat", "heal", "damage", "kill", "revive",
        "activeFighter", "inspect", "recomputeStats",
        "tile", "facing", "setFacing", "faction", "setFaction", "moveUnit",
        "boardSize", "canSpawn", "spawnRetiredCat", "hookCounts",
        "applyStatus", "removeStatus", "hasStatus", "statusStacks",
        "addPassive", "removePassive", "addGlobalPassive",
        "addAbility", "hasAbility", "abilities",
        "mana", "setMana", "maxMana", "setMaxMana",
        "shield", "setShield", "divineShield", "setDivineShield",
        "movePoints", "setMovePoints", "actPoints", "setActPoints",
        "spawnUnit", "spawnTile", "unitAt", "unitsInRadius",
        "combatSpeed", "setCombatSpeed",
        "passives", "auras", "statuses", "round", "isAmbush",
        "spawnObject", "destroyUnit", "distance", "unitsInLine", "emptyTilesNear",
        "setCritChance", "setInitiative", "setBaseMove",
        "setManaRegen", "setHpRegen", "setElite", "setChampion",
    })
    T.safeCall("mew.combat.baseline_queries", function()
        assert(type(mew.combat.all()) == "table", "combat.all")
        assert(type(mew.combat.count()) == "number", "combat.count")
        assert(type(mew.combat.players()) == "table", "combat.players")
        assert(type(mew.combat.enemies()) == "table", "combat.enemies")
        local bsz = mew.combat.boardSize()
        assert(bsz == nil or (type(bsz) == "table" and type(bsz.width) == "number"), "combat.boardSize")
        local canSp, _ = mew.combat.canSpawn()
        assert(type(canSp) == "boolean", "combat.canSpawn")
        assert(type(mew.combat.hookCounts()) == "table", "combat.hookCounts")
        assert(type(mew.combat.round()) == "number", "combat.round")
        assert(type(mew.combat.isAmbush()) == "boolean", "combat.isAmbush")
        assert(type(mew.combat.combatSpeed()) == "number", "combat.combatSpeed")
        assert(mew.combat.distance(1, 2, 4, 6) == 7, "Manhattan distance(1,2,4,6) must equal 7")
        -- Safe invalid-pointer guards on combat getters
        assert(mew.combat.get("0x0") == nil, "combat.get(0x0) should be nil")
        assert(mew.combat.inspect("0x0") == nil, "combat.inspect(0x0) should be nil")
        return true
    end, function(v) return v == true end)

    -- ── 4. Automation / Console Control (`mew.ctrl` — all 35 leaves) ─
    T.section("ctrl_api_surface")
    T.assertMembers("mew.ctrl", mew.ctrl, {
        "console", "consoleWait", "hp1", "hp999",
        "giveCoins", "giveFood", "giveItem", "giveItemSet", "giveRandomItems",
        "setDay", "skipTutorial", "softReset", "showDebug", "hideDebug",
        "unlockAll", "unlockAdventure", "unlockClass", "bind", "bindPassive",
        "killAll", "win", "refreshTurn", "setSpeed", "aiTakeover",
        "spawnEnemy", "kill", "macroRecord", "macroStop", "macroRun", "macroPause",
        "replayTest", "replayTestFast", "clearEffects", "refreshCombat", "currentDay",
    })
    T.safeCall("mew.ctrl.currentDay", function() return mew.ctrl.currentDay() end,
        function(v) return type(v) == "number" end)
end

-- Non-destructive live House round-trip suite (callable when House scene is active)
function M.runHouseSuite(T)
    T.section("live_house_roundtrip")
    if not mew.house.isAvailable() then
        T.skip("live_house.roundtrip", "House scene is not currently active")
        return false
    end
    T.safeCall("live_house.economy_roundtrip", function()
        local g0 = mew.house.gold()
        local f0 = mew.house.food()
        local c0 = mew.house.blankCollars()
        mew.house.addGold(5)
        assert(mew.house.gold() == g0 + 5, "house.addGold(+5) failed")
        mew.house.setGold(g0)
        assert(mew.house.gold() == g0, "house.setGold restore failed")

        mew.house.addFood(3)
        assert(mew.house.food() == f0 + 3, "house.addFood(+3) failed")
        mew.house.setFood(f0)
        assert(mew.house.food() == f0, "house.setFood restore failed")

        mew.house.setBlankCollars(c0 + 1)
        assert(mew.house.blankCollars() == c0 + 1, "house.setBlankCollars failed")
        mew.house.setBlankCollars(c0)
        assert(mew.house.blankCollars() == c0, "house.setBlankCollars restore failed")
        return true
    end, function(v) return v == true end)

    T.safeCall("live_house.cats_and_liveCats", function()
        local hcats = mew.house.cats()
        local lcats = mew.liveCats.list()
        assert(type(hcats) == "table" and type(lcats) == "table", "cats lists invalid")
        if #hcats > 0 then
            local cat = hcats[1]
            local origNoBreed = cat.noBreed
            mew.house.setNoBreed(cat.catId, not origNoBreed)
            mew.house.setNoBreed(cat.catId, origNoBreed)
        end
        return true
    end, function(v) return v == true end)
    return true
end

-- Non-destructive live Combat round-trip suite (callable when Battle has >=1 fighter)
function M.runCombatSuite(T)
    T.section("live_combat_roundtrip")
    local fighters = mew.combat.all()
    if type(fighters) ~= "table" or #fighters == 0 then
        T.skip("live_combat.roundtrip", "no active fighters on board")
        return false
    end

    local target = nil
    for _, f in ipairs(fighters) do
        if f.isRealCombatant and not f.isDead then target = f break end
    end
    target = target or fighters[1]
    local ptr = target.ptr

    T.safeCall("live_combat.inspect_and_queries", function()
        local f = mew.combat.get(ptr)
        assert(type(f) == "table" and f.ptr == ptr, "combat.get failed")
        local insp = mew.combat.inspect(ptr)
        assert(type(insp) == "table" and insp.ptr == ptr, "combat.inspect failed")
        local pos = mew.combat.tile(ptr)
        assert(type(pos) == "table" and type(pos.x) == "number", "combat.tile failed")
        local fac = mew.combat.facing(ptr)
        assert(type(fac) == "table", "combat.facing failed")
        assert(type(mew.combat.faction(ptr)) == "number", "combat.faction failed")
        assert(type(mew.combat.abilities(ptr)) == "table", "combat.abilities failed")
        assert(type(mew.combat.passives(ptr)) == "table", "combat.passives failed")
        assert(type(mew.combat.auras(ptr)) == "table", "combat.auras failed")
        assert(type(mew.combat.statuses(ptr)) == "table", "combat.statuses failed")
        assert(type(mew.combat.unitsInRadius(pos.x, pos.y, 2)) == "table", "unitsInRadius failed")
        assert(type(mew.combat.unitsInLine(pos.x, pos.y, 1, 0, 4)) == "table", "unitsInLine failed")
        assert(type(mew.combat.emptyTilesNear(pos.x, pos.y, 2)) == "table", "emptyTilesNear failed")
        local at = mew.combat.unitAt(pos.x, pos.y)
        assert(at == nil or type(at) == "table", "unitAt invalid")
        return true
    end, function(v) return v == true end)

    T.safeCall("live_combat.non_destructive_mutations", function()
        local sh0 = mew.combat.shield(ptr) or 0
        mew.combat.setShield(ptr, sh0 + 3)
        assert(mew.combat.shield(ptr) == sh0 + 3, "setShield(+3) failed")
        mew.combat.setShield(ptr, sh0)
        assert(mew.combat.shield(ptr) == sh0, "setShield restore failed")

        local dsh0 = mew.combat.divineShield(ptr) or 0
        mew.combat.setDivineShield(ptr, dsh0 + 1)
        mew.combat.setDivineShield(ptr, dsh0)

        local m0 = mew.combat.mana(ptr) or 0
        local mm0 = mew.combat.maxMana(ptr) or 0
        mew.combat.setMaxMana(ptr, mm0 + 2)
        mew.combat.setMana(ptr, m0 + 1)
        mew.combat.setMana(ptr, m0)
        mew.combat.setMaxMana(ptr, mm0)

        local mp0 = mew.combat.movePoints(ptr) or 0
        local ap0 = mew.combat.actPoints(ptr) or 0
        mew.combat.setMovePoints(ptr, mp0)
        mew.combat.setActPoints(ptr, ap0)

        local fac0 = mew.combat.facing(ptr)
        if fac0 then
            mew.combat.setFacing(ptr, fac0.x, fac0.y)
        end

        local spd0 = mew.combat.combatSpeed()
        mew.combat.setCombatSpeed(1.5)
        mew.combat.setCombatSpeed(spd0)

        mew.combat.recomputeStats(ptr)
        return true
    end, function(v) return v == true end)
    return true
end

return M
