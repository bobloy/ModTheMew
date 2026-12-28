-- vs_turn_guard_demo: consumer mod built on top of vs_roster_api + ModTheMew hook bus.

local roster = mew.api.get("vs_roster")
if not roster then
    mod.log("ERROR: vs_roster API not available!")
    return
end

-- 1. Extend vs_roster_api's custom validation event (priority 50)
mod.prefix("vs_roster.validateTeam", function(ctx)
    local collars = {}
    for _, c in ipairs(ctx.team) do
        local col = c.collar or "Colorless"
        collars[col] = (collars[col] or 0) + 1
    end
    ctx.collarCounts = collars
end, 50)

-- 2. Draft and validate a retired-cat squad from the local save
local team = roster.pickTopTeam(4)
local ok, reasons, sumStats = roster.validateTeam(team, { maxSize = 4, maxTotalStats = 200 })
local names = {}
for _, c in ipairs(team) do
    table.insert(names, string.format("%s(Lv%d %s)", tostring(c.name), c.level, tostring(c.collar)))
end
mod.log(string.format("Drafted %d-cat VS team [valid=%s, stats=%d]: %s",
    #team, tostring(ok), sumStats or 0, table.concat(names, ", ")))
if not ok then
    mod.log("  Validation reasons: " .. table.concat(reasons, "; "))
end

-- 3. Prefix/postfix hooks on live combat actions (set LOCK_TURN_ACTOR to test cancellation)
local LOCK_TURN_ACTOR = nil -- set to a cat name to reject that cat's queued actions

mod.prefix("combat.enqueueAction", function(ctx)
    if LOCK_TURN_ACTOR and ctx.actor == LOCK_TURN_ACTOR then
        mod.log(string.format("BLOCKED action for locked actor '%s' (kind=%d tile=(%d,%d))",
            tostring(ctx.actor), ctx.kind, ctx.tileX, ctx.tileY))
        ctx.cancel()
        return
    end
    mod.log(string.format("[prefix] enqueueAction actor='%s' kind=%d tile=(%d,%d) intentional=%s",
        tostring(ctx.actor), ctx.kind, ctx.tileX, ctx.tileY, tostring(ctx.intentional)))
end, 20)

mod.postfix("combat.beginTurn", function(ctx)
    mod.log(string.format("[postfix] beginTurn %s '%s' HP=%d/%d kind=%d",
        ctx.isPlayer and "CAT" or "ENEMY", tostring(ctx.actor), ctx.hp, ctx.maxHp, ctx.turnKind))
end, 100)
