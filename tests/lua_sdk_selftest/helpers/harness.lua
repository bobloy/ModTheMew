-- helpers/harness.lua — Lightweight per-piece assertion and reporting harness for lua_sdk_selftest.
-- Loaded via mod.include("helpers/harness.lua") to verify modular per-mod script loading.

local M = {}

local state = {
    sections = {},
    sectionOrder = {},
    pieces = {},
    failures = {},
    skips = {},
    total = 0,
    passed = 0,
    failed = 0,
    skipped = 0,
    currentSection = "init",
    timerFired = {
        after = false,
        nextTick = false,
        everyCount = 0,
        canceledFired = false,
    },
    eventsSeen = {
        beginTurn = 0,
        endTurn = 0,
        ability = 0,
        enqueueAction = 0,
    },
}

function M.reset()
    state.sections = {}
    state.sectionOrder = {}
    state.pieces = {}
    state.failures = {}
    state.skips = {}
    state.total = 0
    state.passed = 0
    state.failed = 0
    state.skipped = 0
    state.currentSection = "init"
end

function M.state()
    return state
end

function M.section(name)
    state.currentSection = tostring(name)
    if not state.sections[state.currentSection] then
        state.sections[state.currentSection] = { passed = 0, failed = 0, skipped = 0 }
        table.insert(state.sectionOrder, state.currentSection)
    end
end

function M.check(piece, cond, detail)
    local sec = state.sections[state.currentSection]
    if not sec then
        M.section(state.currentSection)
        sec = state.sections[state.currentSection]
    end

    state.total = state.total + 1
    local ok = not not cond
    local msg = detail and tostring(detail) or ""
    if ok then
        state.passed = state.passed + 1
        sec.passed = sec.passed + 1
        state.pieces[piece] = "pass"
    else
        state.failed = state.failed + 1
        sec.failed = sec.failed + 1
        state.pieces[piece] = "FAIL: " .. msg
        table.insert(state.failures, {
            section = state.currentSection,
            piece = piece,
            detail = msg,
        })
        mod.log(string.format("[FAIL] [%s] %s: %s", state.currentSection, piece, msg))
    end
    return ok
end

function M.skip(piece, reason)
    local sec = state.sections[state.currentSection]
    if not sec then
        M.section(state.currentSection)
        sec = state.sections[state.currentSection]
    end

    state.total = state.total + 1
    state.skipped = state.skipped + 1
    sec.skipped = sec.skipped + 1
    state.pieces[piece] = "skip: " .. tostring(reason or "")
    table.insert(state.skips, {
        section = state.currentSection,
        piece = piece,
        reason = tostring(reason or ""),
    })
end

function M.safeCall(piece, fn, validateFn)
    local ok, a, b, c = pcall(fn)
    if not ok then
        return M.check(piece, false, "threw error: " .. tostring(a))
    end
    if validateFn then
        local vok, vres, vdetail = pcall(validateFn, a, b, c)
        if not vok then
            return M.check(piece, false, "validator error: " .. tostring(vres))
        end
        return M.check(piece, vres, vdetail or ("unexpected return: " .. tostring(a)))
    end
    return M.check(piece, true)
end

function M.assertMembers(nsName, tbl, expectedSpecs)
    if not M.check(nsName .. ".table", type(tbl) == "table", "expected table, got " .. type(tbl)) then
        return false
    end
    local missing = {}
    local wrongType = {}
    for _, spec in ipairs(expectedSpecs) do
        local key, wantType
        if type(spec) == "table" then
            key, wantType = spec[1], spec[2]
        else
            key, wantType = spec, "function"
        end
        local got = type(tbl[key])
        if got == "nil" then
            table.insert(missing, key)
        elseif wantType ~= "any" and got ~= wantType then
            table.insert(wrongType, string.format("%s(want=%s,got=%s)", key, wantType, got))
        end
    end
    local ok = (#missing == 0) and (#wrongType == 0)
    local detail = ""
    if not ok then
        detail = "missing=[" .. table.concat(missing, ",") .. "] wrongType=[" .. table.concat(wrongType, ",") .. "]"
    end
    return M.check(nsName .. ".members(" .. tostring(#expectedSpecs) .. ")", ok, detail)
end

function M.buildReport()
    local secSummary = {}
    for _, name in ipairs(state.sectionOrder) do
        local s = state.sections[name]
        secSummary[name] = {
            passed = s.passed,
            failed = s.failed,
            skipped = s.skipped,
        }
    end
    return {
        modId = mod.id,
        version = tostring(mew.version),
        total = state.total,
        passed = state.passed,
        failed = state.failed,
        skipped = state.skipped,
        ok = (state.failed == 0),
        sections = secSummary,
        failures = state.failures,
        skips = state.skips,
        timerFired = state.timerFired,
        eventsSeen = state.eventsSeen,
    }
end

function M.reportJson()
    return mew.json.encode(M.buildReport(), false)
end

function M.logSummary(tag)
    local r = M.buildReport()
    mod.log(string.format(
        "=== %s SUMMARY: total=%d passed=%d failed=%d skipped=%d ok=%s ===",
        tostring(tag or "Lua SDK Self-Test"),
        r.total, r.passed, r.failed, r.skipped, tostring(r.ok)
    ))
    for _, name in ipairs(state.sectionOrder) do
        local s = state.sections[name]
        mod.log(string.format("  [%-24s] pass=%-3d fail=%-2d skip=%-2d", name, s.passed, s.failed, s.skipped))
    end
    for _, f in ipairs(state.failures) do
        mod.log(string.format("  [FAILURE] [%s] %s -> %s", f.section, f.piece, f.detail))
    end
    return r
end

return M
