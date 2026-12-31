-- init.lua — ModTheMew Full-Coverage Lua SDK Verification Mod (`lua_sdk_selftest`).
-- Exercises every mew.* namespace, all 354+ Lua API members, mod.* lifecycle helpers,
-- EventBus features, custom classes, GON/SWF assets, native SWF UI, and live gameplay probes.

local T = mod.include("helpers/harness.lua")
local runCore = mod.include("helpers/suite_core.lua")
local runDataAndClasses = mod.include("helpers/suite_data_and_classes.lua")
local uiAudioInput = mod.include("helpers/suite_ui_audio_input.lua")
local worldAndCombat = mod.include("helpers/suite_world_and_combat.lua")

local function runStartupSuites()
    T.reset()
    runCore(T)
    runDataAndClasses(T)
    uiAudioInput.runBaseline(T)
    worldAndCombat.runBaseline(T)
    return T.logSummary("Lua SDK Self-Test (Startup)")
end

local api = {}

function api.runAll()
    return runStartupSuites()
end

function api.runHouseSuite()
    worldAndCombat.runHouseSuite(T)
    return T.logSummary("Lua SDK Self-Test (+House)")
end

function api.runCombatSuite()
    worldAndCombat.runCombatSuite(T)
    return T.logSummary("Lua SDK Self-Test (+Combat)")
end

function api.verifyPostLoad()
    T.section("post_load_and_timers")
    T.check("mew.mods.isLoaded.self", mew.mods.isLoaded("lua_sdk_selftest") == true, "self not marked loaded after init")
    local st = T.state()
    T.check("timers.after.fired", st.timerFired.after == true, "after(50ms) callback did not fire")
    T.check("timers.nextTick.fired", st.timerFired.nextTick == true, "nextTick callback did not fire")
    T.check("timers.every.fired_and_stopped", st.timerFired.everyCount == 2,
        "expected everyCount==2, got " .. tostring(st.timerFired.everyCount))
    T.check("timers.cancel.prevented_fire", st.timerFired.canceledFired == false,
        "canceled timer still fired")
    uiAudioInput.runLiveSwfSuite(T)
    return T.logSummary("Lua SDK Self-Test (+PostLoad, Timers & Live SWF)")
end

function api.verifyTimers()
    return api.verifyPostLoad()
end

function api.report()
    return T.buildReport()
end

function api.reportJson()
    return T.reportJson()
end

mod.registerApi("lua_sdk_selftest", api)

-- Run full startup verification immediately on load
runStartupSuites()
