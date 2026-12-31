-- helpers/suite_core.lua — Tests mod.*, mew root, mew.json, mew.api, mew.mods,
-- mew.resolver, mew.scanner, mew.hooks (prefix/postfix/priority/cancel/mutate/emit/off/breaker),
-- and mew.events.

return function(T)
    -- ── 1. Per-mod isolated context (`mod.*`) ────────────────────────
    T.section("mod_context")
    T.check("mod.id", mod.id == "lua_sdk_selftest", "got=" .. tostring(mod.id))
    T.check("mod.title", type(mod.title) == "string" and #mod.title > 0, "got=" .. tostring(mod.title))
    T.check("mod.version", mod.version == "1.0.0", "got=" .. tostring(mod.version))
    T.check("mod.author", mod.author == "ModTheMew", "got=" .. tostring(mod.author))
    T.check("mod.dir", type(mod.dir) == "string" and #mod.dir > 0, "got=" .. tostring(mod.dir))
    T.check("mod.log", type(mod.log) == "function", "missing mod.log")
    T.check("mod.include.loaded", type(T) == "table", "mod.include did not return harness table")

    -- Verify mod.include blocks directory traversal outside mod.dir
    local escOk, escErr = pcall(function()
        return mod.include("../escape_attempt.lua")
    end)
    T.check("mod.include.sandbox_blocks_traversal", not escOk and tostring(escErr):find("escapes", 1, true) ~= nil,
        "escOk=" .. tostring(escOk) .. " err=" .. tostring(escErr))

    -- Verify mod.config (all 10 methods + direct indexing + nested tables)
    T.assertMembers("mod.config", mod.config, {
        "get", "set", "has", "delete", "defaults", "all", "save", "reload", "clear", "path",
    })
    T.safeCall("mod.config.roundtrip", function()
        mod.config.clear()
        mod.config.defaults({ tier = 2, enabled = true, nested = { tag = "alpha", count = 7 } })
        assert(mod.config.get("tier") == 2, "defaults tier mismatch")
        assert(mod.config.tier == 2, "direct index tier mismatch")
        mod.config.tier = 5
        assert(mod.config.get("tier") == 5, "direct set tier mismatch")
        mod.config.set("extra", "hello")
        assert(mod.config.has("extra") == true, "has('extra') should be true")
        assert(mod.config.delete("extra") == true, "delete('extra') should succeed")
        assert(mod.config.has("extra") == false, "has('extra') after delete should be false")
        local allCfg = mod.config.all()
        assert(type(allCfg) == "table" and allCfg.tier == 5, "all() missing tier=5")
        assert(type(mod.config.path()) == "string" and #mod.config.path() > 0, "empty config path")
        mod.config.save()
        mod.config.reload()
        assert(mod.config.get("tier") == 5, "tier did not survive save+reload")
        local n = mod.config.get("nested")
        assert(type(n) == "table" and n.tag == "alpha" and n.count == 7, "nested config table mismatch")
        mod.config.clear()
        return true
    end, function(v) return v == true end)

    -- Verify mod.storage (all 10 methods + direct indexing + persistence)
    T.assertMembers("mod.storage", mod.storage, {
        "get", "set", "has", "delete", "defaults", "all", "save", "reload", "clear", "path",
    })
    T.safeCall("mod.storage.roundtrip", function()
        mod.storage.clear()
        mod.storage.defaults({ runs = 1, label = "ok" })
        mod.storage.set("runs", 42)
        mod.storage.set("items", { "sword", "shield", "collar" })
        assert(mod.storage.runs == 42, "direct storage read failed")
        assert(mod.storage.has("items") == true, "storage.has failed")
        mod.storage.save()
        mod.storage.reload()
        assert(mod.storage.get("runs") == 42, "storage.runs did not persist")
        local items = mod.storage.get("items")
        assert(type(items) == "table" and items[1] == "sword" and items[3] == "collar", "storage array mismatch")
        assert(mod.storage.delete("label") == true, "storage.delete failed")
        assert(type(mod.storage.path()) == "string" and #mod.storage.path() > 0, "empty storage path")
        mod.storage.clear()
        return true
    end, function(v) return v == true end)

    -- Verify mod.registerApi + mew.api.*
    T.assertMembers("mew.api", mew.api, { "register", "get", "list" })
    local sampleApi = { ping = function(x) return "pong:" .. tostring(x) end }
    T.check("mod.registerApi", mod.registerApi("lua_sdk_selftest_ping", sampleApi) == true, "registerApi returned false")
    local fetched = mew.api.get("lua_sdk_selftest_ping")
    T.check("mew.api.get", type(fetched) == "table" and fetched.ping(7) == "pong:7", "mew.api.get roundtrip failed")
    T.safeCall("mew.api.list", function()
        local owners = mew.api.list()
        return type(owners) == "table" and owners["lua_sdk_selftest_ping"] == "lua_sdk_selftest"
    end, function(v) return v == true, "registered API owner missing from mew.api.list()" end)

    -- ── 2. Root `mew` members & memory safety ────────────────────────
    T.section("mew_root_and_json")
    T.assertMembers("mew", mew, {
        { "log", "function" },
        { "gameBase", "string" },
        { "gameSize", "number" },
        { "version", "string" },
        { "json", "table" },
        { "readInt", "function" },
        { "readFloat", "function" },
        { "readLong", "function" },
        { "readString", "function" },
        { "writeInt", "function" },
        { "writeFloat", "function" },
        { "probeCats", "function" },
        { "findCats", "function" },
        { "console", "function" },
        { "events", "table" },
        { "dumpMem", "function" },
        { "readGString", "function" },
        { "readWString", "function" },
        { "cmd", "function" },
        { "cmdReady", "function" },
        { "delayCmd", "function" },
        { "scanCombat", "function" },
    })
    T.check("mew.version", type(mew.version) == "string" and #mew.version >= 5, "version=" .. tostring(mew.version))

    -- Safe null-pointer memory reads must never crash
    T.safeCall("mew.readInt.null_guard", function() return mew.readInt("0x0") end, function(v) return v == 0 or v == nil end)
    T.safeCall("mew.readFloat.null_guard", function() return mew.readFloat("0x0") end, function(v) return v == 0 or v == nil end)
    T.safeCall("mew.readLong.null_guard", function() return mew.readLong("0x0") end, function(v) return v == 0 or v == "0x0" or v == nil end)
    T.safeCall("mew.readString.null_guard", function() return mew.readString("0x0", 16) end, function(v) return v == "" or v == nil end)
    T.safeCall("mew.readGString.null_guard", function() return mew.readGString("0x0") end, function(v) return v == "" or v == nil end)
    T.safeCall("mew.readWString.null_guard", function() return mew.readWString("0x0") end, function(v) return v == "" or v == nil end)
    T.safeCall("mew.dumpMem.null_guard", function() return mew.dumpMem("0x0", 16) end, function(v) return type(v) == "string" or v == nil end)
    T.safeCall("mew.cmdReady", function() return mew.cmdReady() end, function(v) return type(v) == "boolean" end)

    -- Live PE header check at mew.gameBase ("MZ" = 0x5A4D)
    if mew.gameBase ~= "0x0" and mew.gameSize > 0 then
        T.safeCall("mew.readString.pe_mz", function()
            return mew.readString(mew.gameBase, 2)
        end, function(v) return v == "MZ", "expected 'MZ' at gameBase, got " .. tostring(v) end)
        T.safeCall("mew.dumpMem.pe_header", function()
            return mew.dumpMem(mew.gameBase, 16)
        end, function(v) return type(v) == "string" and v:find("4D 5A", 1, true) ~= nil, "got=" .. tostring(v) end)
    else
        T.skip("mew.readString.pe_mz", "offline mode (gameBase=0x0)")
    end

    -- mew.json round-trip
    T.assertMembers("mew.json", mew.json, { "encode", "decode" })
    T.safeCall("mew.json.roundtrip", function()
        local payload = {
            str = 'hello "lua" \\ world',
            num = 42,
            flt = 3.25,
            flag = true,
            off = false,
            arr = { 10, 20, 30 },
            nested = { a = "x", b = { 1, 2 } },
        }
        local raw = mew.json.encode(payload, false)
        assert(type(raw) == "string" and #raw > 20, "encode failed")
        local pretty = mew.json.encode(payload, true)
        assert(pretty:find("\n", 1, true) ~= nil, "indented encode missing newline")
        local dec = mew.json.decode(raw)
        assert(dec.str == payload.str, "string mismatch: " .. tostring(dec.str))
        assert(dec.num == 42, "int mismatch")
        assert(math.abs(dec.flt - 3.25) < 0.001, "float mismatch")
        assert(dec.flag == true and dec.off == false, "bool mismatch")
        assert(dec.arr[1] == 10 and dec.arr[3] == 30, "array mismatch")
        assert(dec.nested.a == "x" and dec.nested.b[2] == 2, "nested mismatch")
        return true
    end, function(v) return v == true end)

    -- ── 3. Mods, Resolver & Scanner ──────────────────────────────────
    T.section("mods_resolver_scanner")
    T.assertMembers("mew.mods", mew.mods, { "list", "isLoaded", "plugins", "reload" })
    T.safeCall("mew.mods.list", function()
        local list = mew.mods.list()
        assert(type(list) == "table" and #list >= 1, "expected >= 1 mod")
        return list
    end, function(v) return type(v) == "table" end)
    -- Note: mew.mods.isLoaded("lua_sdk_selftest") becomes true after init.lua finishes returning;
    -- verified in verifyPostLoad(). Here verify a known loaded earlier mod or false for missing.
    T.check("mew.mods.isLoaded.missing", mew.mods.isLoaded("definitely_not_a_real_mod_xyz") == false, "missing returned true")
    T.safeCall("mew.mods.plugins", function() return mew.mods.plugins() end, function(v) return type(v) == "number" and v >= 0 end)

    T.assertMembers("mew.resolver", mew.resolver, { "status", "get", "isV12", "typeId", "typeIds" })
    T.safeCall("mew.resolver.status", function()
        local st = mew.resolver.status()
        local total, okCnt = 0, 0
        for _, v in pairs(st) do
            total = total + 1
            if v.ok then okCnt = okCnt + 1 end
        end
        return { total = total, ok = okCnt }
    end, function(r)
        if mew.gameBase ~= "0x0" then
            return r.total >= 143 and r.ok == r.total,
                string.format("expected >=143 all ok, got %d/%d", r.ok, r.total)
        end
        return type(r.total) == "number"
    end)
    if mew.gameBase ~= "0x0" then
        T.safeCall("mew.resolver.get.BeginTurn", function() return mew.resolver.get("BeginTurn") end,
            function(v) return type(v) == "table" and v.ok == true, "BeginTurn not resolved" end)
        T.safeCall("mew.resolver.get.DynamicTextBoxSetColor", function() return mew.resolver.get("DynamicTextBoxSetColor") end,
            function(v) return type(v) == "table" and v.ok == true, "DynamicTextBoxSetColor not resolved" end)
        T.safeCall("mew.resolver.get.promoted_cleanroom_targets", function()
            local pairsToCheck = {
                { "BrainDrawAbilityAOE", "Brain::DrawAbilityAOE" },
                { "DirectorUpdate", "Director::Update" },
                { "SceneUnlockedUpdate", "Scene::unlocked_update" },
                { "TurnOrderPortraitUpdate", "TurnOrderPortrait::update" },
            }
            for _, p in ipairs(pairsToCheck) do
                local a = mew.resolver.get(p[1])
                local b = mew.resolver.get(p[2])
                assert(type(a) == "table" and a.ok == true, p[1] .. " not resolved")
                assert(type(b) == "table" and b.ok == true and b.rva == a.rva, p[2] .. " alias mismatch")
            end
            return true
        end, function(v) return v == true end)
    end
    T.safeCall("mew.resolver.get.missing", function() return mew.resolver.get("NoSuchTargetXYZ") end,
        function(v) return v == nil or (type(v) == "table" and not v.ok) end)
    T.safeCall("mew.resolver.isV12_and_typeIds", function()
        local is12 = mew.resolver.isV12()
        assert(type(is12) == "boolean", "isV12 must return boolean")
        local tids = mew.resolver.typeIds()
        assert(type(tids) == "table", "typeIds must return table")
        assert(tids.isV12OrNewer == is12, "typeIds.isV12OrNewer mismatch")
        assert(type(tids.sceneCreateMainMenuTakesEntity) == "boolean", "sceneCreateMainMenuTakesEntity must be boolean")

        for _, clsName in ipairs({ "House", "MainMenu", "TurnControl", "Passive", "Status", "PlayerBrain" }) do
            local tid = mew.resolver.typeId(clsName)
            assert(type(tid) == "number" and tid > 0, "typeId('" .. clsName .. "') invalid: " .. tostring(tid))
            assert(tids[clsName] == tid, "typeIds()['" .. clsName .. "'] mismatch")
        end
        local houseFull = mew.resolver.typeId(".?AVHouse@glaiel@@")
        assert(houseFull == tids.House, "full RTTI .?AVHouse@glaiel@@ mismatch")
        assert(mew.resolver.typeId("NoSuchComponentClassXYZ") == nil, "unknown RTTI class must return nil")
        return true
    end, function(v) return v == true end)

    T.assertMembers("mew.scanner", mew.scanner, { "findString" })
    if mew.gameBase ~= "0x0" then
        T.safeCall("mew.scanner.findString", function()
            return mew.scanner.findString("spawns.gon")
        end, function(v) return type(v) == "number" and v > 0, "expected virtual address number for spawns.gon, got " .. tostring(v) end)
    else
        T.skip("mew.scanner.findString", "offline mode (gameBase=0x0)")
    end

    -- ── 4. EventBus (`mew.hooks`, `mod.prefix`, `mod.postfix`, `mew.events`) ─
    T.section("event_bus_and_hooks")
    T.assertMembers("mew.hooks", mew.hooks, {
        "prefix", "on", "postfix", "off", "nativeCount", "phase5", "sdk", "nativeList", "emit", "list",
    })
    T.assertMembers("mew.events", mew.events, { "on" })

    -- Priority ordering + field mutation across prefix & postfix
    T.safeCall("eventbus.priority_and_mutation", function()
        local order = {}
        local s1 = mod.prefix("sdk_selftest.order", function(ctx)
            table.insert(order, "pre50")
            ctx.val = (ctx.val or 0) + 10
        end, 50)
        local s2 = mod.prefix("sdk_selftest.order", function(ctx)
            table.insert(order, "pre10")
            ctx.val = (ctx.val or 0) * 2
        end, 10)
        local s3 = mod.postfix("sdk_selftest.order", function(ctx)
            table.insert(order, "post100:" .. tostring(ctx.val))
        end, 100)

        local ctx = { val = 5 }
        local proceeded = mew.hooks.emit("sdk_selftest.order", ctx)
        mew.hooks.off(s1)
        mew.hooks.off(s2)
        mew.hooks.off(s3)

        assert(proceeded == true, "emit returned false")
        assert(ctx.val == 20, "expected (5*2)+10=20, got " .. tostring(ctx.val))
        assert(table.concat(order, ",") == "pre10,pre50,post100:20", "bad order: " .. table.concat(order, ","))
        return true
    end, function(v) return v == true end)

    -- Cancellation via ctx.cancel() and via `return false`
    T.safeCall("eventbus.cancel_methods", function()
        local postRan = false
        local p1 = mod.prefix("sdk_selftest.cancel1", function(ctx) ctx.cancel() end, 10)
        local q1 = mod.postfix("sdk_selftest.cancel1", function() postRan = true end, 10)
        local r1 = mew.hooks.emit("sdk_selftest.cancel1", {})
        mew.hooks.off(p1)
        mew.hooks.off(q1)
        assert(r1 == false and not postRan, "ctx.cancel() failed")

        local p2 = mod.prefix("sdk_selftest.cancel2", function() return false end, 10)
        local q2 = mod.postfix("sdk_selftest.cancel2", function() postRan = true end, 10)
        local r2 = mew.hooks.emit("sdk_selftest.cancel2", {})
        mew.hooks.off(p2)
        mew.hooks.off(q2)
        assert(r2 == false and not postRan, "return false cancel failed")
        return true
    end, function(v) return v == true end)

    -- Detach (`mew.hooks.off`) stops further calls
    T.safeCall("eventbus.off_detaches", function()
        local hits = 0
        local sid = mew.hooks.on("sdk_selftest.detach", function() hits = hits + 1 end, 50)
        mew.hooks.emit("sdk_selftest.detach", {})
        assert(hits == 1, "expected 1 hit before off")
        assert(mew.hooks.off(sid) == true, "off() returned false")
        mew.hooks.emit("sdk_selftest.detach", {})
        assert(hits == 1, "handler ran after off()")
        return true
    end, function(v) return v == true end)

    -- 20-error circuit breaker fault isolation
    T.safeCall("eventbus.circuit_breaker_20_errors", function()
        local calls = 0
        local sid = mod.postfix("sdk_selftest.breaker", function()
            calls = calls + 1
            error("intentional selftest fault")
        end, 100)
        for _ = 1, 25 do
            mew.hooks.emit("sdk_selftest.breaker", {})
        end
        local subInfo = nil
        for _, row in ipairs(mew.hooks.list()) do
            if row.id == sid then subInfo = row break end
        end
        mew.hooks.off(sid)
        assert(calls == 20, "expected circuit breaker to trip at 20 calls, got " .. tostring(calls))
        assert(subInfo ~= nil and subInfo.disabled == true and subInfo.errors >= 20, "breaker metadata mismatch")
        return true
    end, function(v) return v == true end)

    -- Diagnostic hook queries
    T.safeCall("mew.hooks.phase5", function() return mew.hooks.phase5() end, function(v)
        if mew.gameBase ~= "0x0" then
            return type(v) == "table" and (v.installed or 0) >= 26, "installed=" .. tostring(v and v.installed)
        end
        return type(v) == "table"
    end)
    T.safeCall("mew.hooks.sdk", function() return mew.hooks.sdk() end, function(v)
        if mew.gameBase ~= "0x0" then
            return type(v) == "table" and (v.installed or 0) >= 18, "installed=" .. tostring(v and v.installed)
        end
        return type(v) == "table"
    end)
    T.safeCall("mew.hooks.nativeCount", function() return mew.hooks.nativeCount() end, function(v) return type(v) == "number" and v >= 0 end)
    T.safeCall("mew.hooks.nativeList", function() return mew.hooks.nativeList() end, function(v) return type(v) == "table" end)
    T.safeCall("mew.hooks.list", function() return mew.hooks.list() end, function(v) return type(v) == "table" end)

    -- Legacy mew.events.on observers (passive telemetry)
    T.safeCall("mew.events.on.register", function()
        local st = T.state()
        mew.events.on("onBeginTurn", function() st.eventsSeen.beginTurn = st.eventsSeen.beginTurn + 1 end)
        mew.events.on("onEndTurn", function() st.eventsSeen.endTurn = st.eventsSeen.endTurn + 1 end)
        mew.events.on("onAbility", function() st.eventsSeen.ability = st.eventsSeen.ability + 1 end)
        mew.events.on("onEnqueueAction", function() st.eventsSeen.enqueueAction = st.eventsSeen.enqueueAction + 1 end)
        return true
    end, function(v) return v == true end)
end
