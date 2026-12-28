-- combat_logger: self-contained example mod demonstrating ModTheMew's EventBus hooks.

mod.postfix("combat.nextTurn", function(ctx)
    mod.log(string.format("NextTurn #%d | combatants=%d | board=%s | rng=%s",
        ctx.turnIndex, ctx.combatantCount, tostring(ctx.boardHash), tostring(ctx.rngHash)))
end, 120)

mod.postfix("combat.beginTurn", function(ctx)
    local pos = mew.combat.tile(ctx.charPtr)
    local posStr = pos and string.format("(%d,%d)", pos.x, pos.y) or "(?)"
    mod.log(string.format("BeginTurn %s '%s' HP=%d/%d faction=%d tile=%s rng=%s",
        ctx.isPlayer and "CAT" or "UNIT", tostring(ctx.actor),
        ctx.hp, ctx.maxHp, ctx.faction, posStr, tostring(ctx.rngHash)))
end, 120)

mod.postfix("combat.endTurn", function(ctx)
    mod.log(string.format("EndTurn '%s' (faction=%d)", tostring(ctx.actor), ctx.faction))
end, 120)

mod.postfix("combat.requestAction", function(ctx)
    mod.log(string.format("PlayerDecision '%s' kind=%d tile=(%d,%d) facing=(%d,%d)",
        tostring(ctx.actor), ctx.kind, ctx.tileX, ctx.tileY, ctx.facingX or 0, ctx.facingY or 0))
end, 120)

mod.log("Initialized v" .. mod.version .. " (listening on nextTurn/beginTurn/endTurn/requestAction)")
