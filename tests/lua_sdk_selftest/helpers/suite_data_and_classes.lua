-- helpers/suite_data_and_classes.lua — Tests mew.cats, mew.game, mew.gon,
-- mew.assets, mew.classes (incl. register/attachHooks/validateCat/unregister), and mew.text.

return function(T)
    -- ── 1. Save CatDatabase (`mew.cats`) & `mew.game` ────────────────
    T.section("cats_and_game_save")
    T.assertMembers("mew.cats", mew.cats, {
        "list", "retired", "count", "get", "byName", "savePath", "rawBlobHex",
    })
    T.assertMembers("mew.game", mew.game, { "properties", "inventory" })

    T.safeCall("mew.cats.savePath", function() return mew.cats.savePath() end,
        function(v) return type(v) == "string" end)
    T.safeCall("mew.cats.count", function() return mew.cats.count() end,
        function(v) return type(v) == "number" and v >= 0 end)
    T.safeCall("mew.cats.list_and_lookup", function()
        local all = mew.cats.list()
        local ret = mew.cats.retired()
        assert(type(all) == "table" and type(ret) == "table", "list/retired must return tables")
        if #all > 0 then
            local c0 = all[1]
            assert(type(c0.id) == "number" and type(c0.name) == "string", "cat fields missing")
            local byId = mew.cats.get(c0.id)
            assert(type(byId) == "table" and byId.id == c0.id, "mew.cats.get failed")
            local byNm = mew.cats.byName(c0.name)
            assert(type(byNm) == "table", "mew.cats.byName failed")
            local hex = mew.cats.rawBlobHex(c0.id)
            assert(type(hex) == "string" and #hex > 32, "rawBlobHex empty for valid cat")
        end
        return #all
    end, function(n) return type(n) == "number" and n >= 0 end)
    T.safeCall("mew.game.properties", function() return mew.game.properties() end,
        function(v) return type(v) == "table" end)
    T.safeCall("mew.game.inventory", function()
        local inv = mew.game.inventory()
        assert(type(inv) == "table", "game.inventory must return table")
        assert(type(inv.available) == "boolean", "game.inventory.available must be boolean")
        assert(type(inv.butchStorageCount) == "number", "game.inventory.butchStorageCount must be number")
        assert(type(inv.totalCount) == "number", "game.inventory.totalCount must be number")
        assert(type(inv.isV12) == "boolean", "game.inventory.isV12 must be boolean")
        return inv
    end, function(v) return type(v) == "table" end)

    -- ── 2. GON & SWF Asset Injection (`mew.gon`, `mew.assets`) ───────
    T.section("gon_and_assets")
    T.assertMembers("mew.gon", mew.gon, {
        "append", "patch", "get", "list", "applyLive", "status",
    })
    T.safeCall("mew.gon.lifecycle", function()
        local st0 = mew.gon.status()
        assert(type(st0) == "string" or type(st0) == "table", "gon.status invalid")
        local id1 = mew.gon.append("data/abilities/selftest_dummy.gon", "SelfTestDummy { meta { name \"Dummy\" } }")
        assert(type(id1) == "number" and id1 > 0, "gon.append failed: " .. tostring(id1))
        local id2 = mew.gon.patch("data/abilities/selftest_dummy.gon", "SelfTestDummy", "cost { mana 1 }")
        assert(type(id2) == "number" and id2 > 0, "gon.patch failed: " .. tostring(id2))
        local got = mew.gon.get("data/abilities/selftest_dummy.gon")
        assert(got == nil or type(got) == "string", "gon.get unexpected type")
        local lst = mew.gon.list()
        assert(type(lst) == "table" and #lst >= 2, "gon.list missing appended entries")
        -- applyLive returns bool/table depending on SpawnDatabase readiness
        local liveRes = mew.gon.applyLive("data/abilities/selftest_dummy.gon")
        assert(liveRes ~= nil, "gon.applyLive returned nil")
        return true
    end, function(v) return v == true end)

    T.assertMembers("mew.assets", mew.assets, { "appendSwf", "registerSwf", "list" })
    T.safeCall("mew.assets.lifecycle", function()
        local id1 = mew.assets.appendSwf("swfs/selftest_dummy.swf|9001")
        assert(type(id1) == "number" and id1 > 0, "appendSwf failed")
        local id2 = mew.assets.registerSwf("swfs/selftest_dummy2.swf")
        assert(type(id2) == "number" and id2 > 0, "registerSwf failed")
        local lst = mew.assets.list()
        assert(type(lst) == "table" and #lst >= 2, "assets.list missing entries")
        return true
    end, function(v) return v == true end)

    -- ── 3. Universal Custom Class SDK (`mew.classes`) ────────────────
    T.section("custom_classes")
    T.assertMembers("mew.classes", mew.classes, {
        "scan", "list", "custom", "contentHash", "isVanilla",
        "has", "hasAbility", "hasPassive", "hasItem",
        "getMissingPolicy", "setMissingPolicy", "validateCat",
        "register", "attachHooks", "unregister",
    })
    T.safeCall("mew.classes.full_lifecycle", function()
        local scanRes = mew.classes.scan()
        assert(type(scanRes) == "table", "scan must return table")
        local origHash = mew.classes.contentHash()
        local origVanilla = mew.classes.isVanilla()
        assert(type(origHash) == "string" and #origHash > 0, "empty contentHash")
        assert(type(origVanilla) == "boolean", "isVanilla not boolean")
        assert(type(mew.classes.list()) == "table", "list not table")
        assert(type(mew.classes.custom()) == "table", "custom not table")
        assert(type(mew.classes.has("Fighter")) == "boolean", "has not boolean")
        assert(type(mew.classes.hasAbility("BasicMelee_Fighter")) == "boolean", "hasAbility not boolean")
        assert(type(mew.classes.hasPassive("TimeEcho")) == "boolean", "hasPassive not boolean")
        assert(type(mew.classes.hasItem("Sword")) == "boolean", "hasItem not boolean")

        -- Policy round-trip (`"warn"` <-> `"strict"`, restore original)
        local origPol = mew.classes.getMissingPolicy()
        local altPol = (origPol == "strict") and "warn" or "strict"
        assert(mew.classes.setMissingPolicy(altPol) == true, "setMissingPolicy('" .. altPol .. "') failed")
        assert(mew.classes.getMissingPolicy() == altPol, "policy did not change")
        mew.classes.setMissingPolicy(origPol)

        -- Register a synthetic custom class, attach hooks, validate, then cleanly unregister
        local regOk, regEntry = mew.classes.register({
            id = "SdkSelfTestClass",
            displayName = "SDK Self-Test Class",
            baseClass = "Fighter",
            author = mod.author,
            version = mod.version,
            gon = 'SdkSelfTestClass { meta { name "SDK Self-Test Class" description "Temporary test class." } }',
            abilitiesGon = 'SdkTestBolt { template spell meta { name "Test Bolt" desc "Test." } }',
            passivesGon = 'SdkTestAura { meta { name "Test Aura" desc "Test." } }',
            hooks = {
                onBeginTurn = function() end,
                onDealDamage = function(ctx) if ctx.isPreview then return end end,
            },
        })
        assert(regOk == true and type(regEntry) == "table", "classes.register failed: " .. tostring(regEntry))
        assert(mew.classes.has("SdkSelfTestClass") == true, "newly registered class not found by has()")
        assert(mew.classes.contentHash() ~= origHash, "contentHash did not change on register")
        assert(mew.classes.isVanilla() == false, "isVanilla should be false while custom class registered")

        local attachOk, subs = mew.classes.attachHooks("SdkSelfTestClass", {
            onEndTurn = function() end,
        }, 95)
        assert(attachOk == true and type(subs) == "table" and #subs == 1, "attachHooks failed")

        -- Validate cat blob if save has a cat
        local allCats = mew.cats.list()
        if #allCats > 0 then
            local hex = mew.cats.rawBlobHex(allCats[1].id)
            if type(hex) == "string" and #hex > 0 then
                local vres = mew.classes.validateCat(hex)
                assert(type(vres) == "table" and vres.parseOk == true, "validateCat failed on real cat")
            end
        end

        local unregOk = mew.classes.unregister("SdkSelfTestClass")
        assert(unregOk == true, "classes.unregister failed")
        assert(mew.classes.has("SdkSelfTestClass") == false, "unregistered class still present")
        assert(mew.classes.contentHash() == origHash, "contentHash did not restore after unregister")
        return true
    end, function(v) return v == true end)

    -- ── 4. Localization & Text Overrides (`mew.text`) ────────────────
    T.section("text_overrides")
    T.assertMembers("mew.text", mew.text, {
        "language", "set", "get", "remove", "all", "patch",
    })
    T.safeCall("mew.text.roundtrip", function()
        local lang = mew.text.language()
        assert(type(lang) == "string" and #lang > 0, "language empty")
        mew.text.set("SDK_SELFTEST_KEY_1", "Hello Self-Test")
        assert(mew.text.get("SDK_SELFTEST_KEY_1") == "Hello Self-Test", "text.get mismatch")
        local patched = mew.text.patch({
            SDK_SELFTEST_KEY_2 = "Second",
            SDK_SELFTEST_KEY_3 = "Third",
        })
        assert(patched == 2, "text.patch expected 2, got " .. tostring(patched))
        local allTxt = mew.text.all()
        assert(allTxt["SDK_SELFTEST_KEY_2"] == "Second" and allTxt["SDK_SELFTEST_KEY_3"] == "Third", "text.all missing keys")
        assert(mew.text.remove("SDK_SELFTEST_KEY_1") == true, "remove KEY_1 failed")
        assert(mew.text.remove("SDK_SELFTEST_KEY_2") == true, "remove KEY_2 failed")
        assert(mew.text.remove("SDK_SELFTEST_KEY_3") == true, "remove KEY_3 failed")
        assert(mew.text.get("SDK_SELFTEST_KEY_1") == nil, "KEY_1 still present after remove")
        return true
    end, function(v) return v == true end)
end
