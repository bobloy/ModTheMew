# Events & Hooks

ModTheMew's EventBus bridges game actions into priority-ordered, cancellable Lua callbacks. Understanding hook phases, priority bands, field mutations, and AI preview guards lets your mods compose cleanly alongside other community packages.

## 1. Prefix vs. Postfix Lifecycle

Most game hooks expose two phases around the underlying action:

<div class="api-badges">
  <span class="badge badge-prefix">prefix</span>
  <span class="badge badge-postfix">postfix</span>
  <span class="badge badge-cancel">cancellable</span>
  <span class="badge badge-mutable">mutable fields</span>
</div>

1. **Prefix handlers** run *before* the game action, ordered from lowest `priority` to highest. Prefix handlers can change writable fields on `ctx` (which ModTheMew applies to the game before the action runs) or cancel the operation completely.
2. **Game execution** runs with any modified values, unless a prefix handler canceled the event.
3. **Postfix handlers** run *after* the game action finishes, ordered from lowest `priority` to highest. Postfix handlers observe final results (such as `ctx.spawnedPtr` or `ctx.resultStatusPtr`) and adjust live objects created during the call (such as `shop.open` items).

Inside a packaged mod, prefer `mod.prefix` and `mod.postfix` over global `mew.hooks.prefix` and `mew.hooks.postfix`. Scoped subscriptions automatically tag your `mod.id` for diagnostics and are cleaned up on hot-reload:

```lua
-- Scoped to mod.id (recommended)
local subId = mod.prefix("combat.receiveDamage", function(ctx)
    if not ctx.isPreview and ctx.backstab then
        ctx.damage = ctx.damage + 2
    end
end, 80)

-- Detach dynamically whenever needed
mew.hooks.off(subId)
```

## 2. Priority Bands

Handlers on the same event and phase run in ascending integer order (`0` runs before `100`; default is `100`). ModTheMew uses four priority bands so mods compose predictably:

| Priority Range | Band | Typical Usage |
|---|---|---|
| `0–9` | Framework | ModTheMew core guards, RNG isolation, turn locks |
| `10–49` | Core Systems | Fundamental gameplay rulesets or native plugin integrations that must run first |
| `50–99` | Libraries & Reworks | Shared APIs, custom class hooks (default `90`), difficulty reworks (`80`) |
| `100+` | Mods & Observers | General gameplay tweaks (`100`, default) and logging/telemetry (`150+`) |

!!! tip "Use lower priorities for overrides, higher priorities for observers"
    If your mod logs final damage dealt or updates a HUD counter, register a **postfix** handler at priority `150` or higher so it sees every other mod's damage adjustments first.

## 3. Canceling Game Operations

In any cancellable **prefix** hook, you can cancel the operation in two equivalent ways:

- Call `ctx.cancel()`
- Return `false` from the handler function

When canceled, ModTheMew skips the game action (or applies the event's safe cancellation fallback, such as ignoring a queued action or blocking a damage hit).

### Example: Cheat-Death Passive (`combat.characterDie`)

`combat.characterDie` supports an explicit `ctx.reviveHp` field when canceled in prefix:

```lua
local usedThisFight = {}

mod.postfix("combat.fightEnd", function()
    usedThisFight = {}
end)

mod.prefix("combat.characterDie", function(ctx)
    if ctx.isPlayer and not usedThisFight[ctx.charPtr] then
        usedThisFight[ctx.charPtr] = true
        ctx.reviveHp = 5
        ctx.cancel()
        mew.ui.toast(ctx.actor .. " survived with 5 HP!", 3000)
    end
end, 60)
```

### Example: Blocking Actions (`combat.enqueueAction`) and Hits (`combat.receiveDamage`)

```lua
-- Block a glancing hit cleanly in combat.receiveDamage
mod.prefix("combat.receiveDamage", function(ctx)
    if ctx.isPreview then return end
    if ctx.targetName == "Sir Whiskers" and ctx.damage <= 2 then
        ctx.damage = 0
        ctx.blocked = true
    end
end, 70)

-- Cancel a chained ability action in combat.enqueueAction
mod.prefix("combat.enqueueAction", function(ctx)
    if ctx.isChain and ctx.kind == 2 then
        return false
    end
end, 50)
```

## 4. Mutating Context Fields

Selected events apply changes made to `ctx` fields directly back to the game. Common writable fields include:

| Event | Phase | Writable Fields | Effect |
|---|---|---|---|
| `combat.receiveDamage` | <span class="badge badge-prefix">prefix</span> | `damage`, `knockback`, `missed`, `blocked`, `crit`, `backstab`, `piercing`, `cantMiss`, `nonLethal`, `elements` | Modifies incoming damage before it resolves |
| `combat.spawnDef` | <span class="badge badge-prefix">prefix</span> | `defName` | Swaps the unit definition before the unit spawns |
| `combat.enqueueAction`, `combat.abilityTrigger` | <span class="badge badge-prefix">prefix</span> | `tileX`, `tileY`, `orientX`, `orientY`, `noCost` | Redirects targets or waives action/mana cost |
| `combat.applyStatus`, `combat.removeStatus` | <span class="badge badge-prefix">prefix</span> | `stacks`, `removeIfZero` | Scales status stacks before application or removal |
| `combat.move`, `combat.facingChanged` | <span class="badge badge-prefix">prefix</span> | `toX`, `toY` / `dirX`, `dirY` | Redirects movement tile or facing vector |
| `levelUp.generateOptions` | <span class="badge badge-prefix">prefix</span> | `rerolls` | Adjusts available level-up rerolls |
| `shop.open` | <span class="badge badge-postfix">postfix</span> | `items[i].cost`, `items[i].stock` | Rewrites displayed shop prices and stock counts |
| `shop.buyItem` | <span class="badge badge-prefix">prefix</span> | `cost` | Adjusts final gold deducted at purchase time |

## 5. Guarding Against AI Speculative Previews (`ctx.isPreview`)

!!! warning "Always check `ctx.isPreview` in `combat.receiveDamage`"
    Mewgenics evaluates damage dozens of times per enemy turn in **speculative preview mode** (`ctx.isPreview == true`, alias `ctx.speculative`) while the AI scores candidate targets and abilities.

    - By default, ModTheMew **ignores** field mutations during speculative previews unless you explicitly set `ctx.allowPreviewMutation = true`.
    - Side effects in Lua (incrementing counters, granting shields, applying statuses, logging, showing toasts) still run if your callback does not return early.

```lua
-- CORRECT: skip AI lookahead previews before running side effects or mutating damage
mod.prefix("combat.receiveDamage", function(ctx)
    if ctx.isPreview then return end

    if ctx.crit and ctx.sourcePtr ~= "0x0" then
        ctx.damage = ctx.damage + 2
        mew.combat.applyStatus(ctx.targetPtr, "Burn", 1, ctx.sourcePtr)
    end
end, 80)
```

If you want the AI to account for a deterministic damage bonus during its decision scoring (without triggering any side effects), set `ctx.allowPreviewMutation = true` on pure math adjustments only:

```lua
-- Pure math modifier visible to both AI previews and real hits (zero side effects)
mod.prefix("combat.receiveDamage", function(ctx)
    if ctx.backstab then
        ctx.allowPreviewMutation = true
        ctx.damage = ctx.damage + 3
    end
end, 80)
```

## 6. Emitting Custom Cross-Mod Events

Any mod can emit its own EventBus events with `mew.hooks.emit(eventName, ctx)`. ModTheMew runs all registered `prefix` handlers first; if none cancel the event, it runs all `postfix` handlers and returns `true`:

```lua
-- Producer mod
local ctx = { catName = "Hopscotch", bonusGold = 25 }
if mew.hooks.emit("my_mod.grantBounty", ctx) then
    mew.house.addGold(ctx.bonusGold)
end

-- Consumer mod
mod.prefix("my_mod.grantBounty", function(ctx)
    ctx.bonusGold = ctx.bonusGold * 2 -- double the bounty
end)
```

## 7. Fault Isolation & Diagnostics

A buggy Lua callback will not crash Mewgenics:

- Every handler invocation is isolated by ModTheMew's EventBus. Errors are logged to `modthemew.log` and surfaced in the `F8` HUD.
- **20-error circuit breaker:** If a single handler throws **20 consecutive runtime errors**, ModTheMew automatically marks it `disabled = true` so combat and UI remain responsive. Fixing the bug and saving the file hot-reloads the mod and clears the circuit breaker.
- Inspect active Lua subscriptions live from the `F8` Script Editor:

```lua
-- List active Lua subscriptions (id, event, phase, priority, owner, disabled, errors)
for _, sub in ipairs(mew.hooks.list()) do
    mew.log(string.format("#%d %s [%s p=%d] owner=%s err=%d",
        sub.id, sub.event, sub.phase, sub.priority, sub.owner, sub.errors))
end
```

## Related Reference Pages

- [EventBus Hooks Reference (All 61 Events & Payload Schemas)](../api/events.md)
- [Core, Mods, Storage & Resolver API](../api/core_and_mods.md)
- [Gameplay & Difficulty Reworks](gameplay_reworks.md)
