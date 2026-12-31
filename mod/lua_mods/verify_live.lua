-- verify_live.lua -- ModTheMew live startup & combat verification script
-- Logs resolver status, LZ4-parsed retired cats, spawn/plugin readiness, and live combat hooks.

mew.log("=== verify_live.lua loaded (ModTheMew v" .. tostring(mew.version) .. ") ===")
mew.log("GameBase=" .. tostring(mew.gameBase) .. " Save=" .. tostring(mew.cats.savePath()))

-- 1. Verify GameResolver live status
local res = mew.resolver.status()
local okCount, totalCount = 0, 0
for k, v in pairs(res) do
    totalCount = totalCount + 1
    if v.ok then okCount = okCount + 1 end
    mew.log(string.format("  [resolver] %-26s %-9s ok=%-5s rva=%s (%s)",
        tostring(v.key), tostring(v.method), tostring(v.ok), tostring(v.rva), tostring(v.detail)))
end
mew.log(string.format("Resolver live summary: %d/%d OK", okCount, totalCount))

-- 2. Verify core spawning, native plugin count, and optional MP plugin readiness
local spawnOk, spawnMissing = mew.combat.canSpawn()
local rngHash = (type(mew.rng) == "table" and mew.rng.hash) and mew.rng.hash() or "n/a"
local rngIso = (type(mew.rng) == "table" and mew.rng.getIsolation) and mew.rng.getIsolation() or "n/a"
local aimIso = (type(mew.sync) == "table" and mew.sync.getAimIsolation) and mew.sync.getAimIsolation() or "n/a"
local netStat = (type(mew.net) == "table" and mew.net.status) and mew.net.status() or "standalone"
mew.log(string.format("Subsystems: canSpawn=%s (missing='%s') plugins=%d rngHash=%s rngIso=%s aimIso=%s net=%s mods=%d",
    tostring(spawnOk), tostring(spawnMissing), tonumber(mew.mods.plugins()) or 0,
    tostring(rngHash), tostring(rngIso), tostring(aimIso), tostring(netStat), #mew.mods.list()))

-- 3. Verify LZ4 CatDatabase parsing (all cats + VS-eligible retired cats)
local allCats = mew.cats.list()
local retired = mew.cats.retired()
mew.log(string.format("CatDatabase: total=%d, VS-eligible retired=%d", #allCats, #retired))
for i, c in ipairs(retired) do
    local eqList = {}
    if c.equipment then
        for slot, item in pairs(c.equipment) do
            table.insert(eqList, slot .. "=" .. tostring(item))
        end
    end
    local eqStr = #eqList > 0 and (" eq=[" .. table.concat(eqList, ",") .. "]") or ""
    mew.log(string.format("  [retired #%d] id=%d %s Lv%d %s stats=%d/%d/%d/%d/%d/%d/%d%s",
        i, c.id, tostring(c.name), c.level, tostring(c.collar),
        c.str, c.dex, c.con, c.int, c.spd, c.cha, c.lck, eqStr))
end

-- 4. Register combat VS event observers
mew.events.on("onBeginTurn", function(name, isPlayer, turnKind)
    mew.log(string.format("[Lua.onBeginTurn] %s \"%s\" kind=%s",
        isPlayer and "CAT" or "ENEMY", tostring(name), tostring(turnKind)))
end)

mew.events.on("onEndTurn", function(name)
    mew.log(string.format("[Lua.onEndTurn] \"%s\"", tostring(name)))
end)

mew.events.on("onAbility", function(actor, kind, tx, ty, intentional)
    mew.log(string.format("[Lua.onAbility] actor=\"%s\" kind=%s tile=(%s,%s) intentional=%s",
        tostring(actor), tostring(kind), tostring(tx), tostring(ty), tostring(intentional)))
end)

mew.events.on("onEnqueueAction", function(actor, kind, tx, ty, intentional)
    mew.log(string.format("[Lua.onEnqueueAction] actor=\"%s\" kind=%s tile=(%s,%s) intentional=%s",
        tostring(actor), tostring(kind), tostring(tx), tostring(ty), tostring(intentional)))
end)

mew.log("=== verify_live.lua registered all event listeners ===")
