# EventBus Hook Reference

Subscribe to engine and cross-mod events with [`mod.prefix`](core_and_mods.md#mod-prefix) / [`mod.postfix`](core_and_mods.md#mod-postfix) (auto-tagged with your `mod.id`) or global [`mew.hooks.prefix`](core_and_mods.md#mew-hooks-prefix) / [`mew.hooks.postfix`](core_and_mods.md#mew-hooks-postfix). For a narrative walkthrough, see [Events & Hooks](../guides/event_bus.md).

## Execution Rules & Priority Bands

- **Priority order:** Lower integer values run first (`0-9` framework, `10-49` core, `50-99` libraries, `100+` mods; default `100`).
- **Cancellation:** In a cancellable `prefix` hook, return `false` or call `ctx.cancel()` to suppress the underlying engine operation.
- **Fault isolation:** Any handler throwing 20 consecutive runtime errors is automatically disabled so gameplay stays uninterrupted.

**Badge legend:** <span class="badge badge-prefix">prefix</span> runs before the game action, <span class="badge badge-postfix">postfix</span> runs after, <span class="badge badge-custom">custom</span> is emitted by ModTheMew or mods, <span class="badge badge-cancel">cancellable</span> supports `ctx.cancel()`, and <span class="badge badge-mutable">mutable</span> writes edited `ctx` fields back to the game.

!!! warning "Guard Against AI Speculative Previews"
    Mewgenics evaluates prospective attacks during AI turn planning. Inside [`combat.receiveDamage`](#event-combat-receivedamage), always guard side effects and mutations with `if ctx.isPreview then return end` unless you explicitly set `ctx.allowPreviewMutation = true`.

## Categories (59 Built-In Events)

<div class="api-jump-list"><a href="#cat-combat-turns">Combat Turn &amp; Action Lifecycle</a><a href="#cat-combat-damage">Damage, Healing, Statuses &amp; Death</a><a href="#cat-combat-board">Spawning, Movement &amp; Board Positioning</a><a href="#cat-campaign">Campaign, Shops, Level-Ups, Events &amp; Saves</a><a href="#cat-house">House, Cattery &amp; Breeding</a><a href="#cat-ui-audio">UI, Localization, Audio &amp; Popups</a><a href="#cat-classes">Custom Classes &amp; Compatibility</a><a href="#cat-multiplayer">Multiplayer, VS Arena &amp; Network</a></div>

## Combat Turn & Action Lifecycle {: #cat-combat-turns }

Hooks firing around turn transitions, player or AI action decisions, ability triggers, and dynamic tooltip evaluation.

<div class="api-jump-list"><a href="#event-combat-nextturn">combat.nextTurn</a><a href="#event-combat-beginturn">combat.beginTurn</a><a href="#event-combat-endturn">combat.endTurn</a><a href="#event-combat-abilitytrigger">combat.abilityTrigger</a><a href="#event-combat-enqueueaction">combat.enqueueAction</a><a href="#event-combat-requestaction">combat.requestAction</a><a href="#event-combat-slotdynamicvalue">combat.slotDynamicValue</a><a href="#event-combat-fightend">combat.fightEnd</a></div>

```lua
mod.prefix("combat.abilityTrigger", function(ctx)
    if ctx.actor == "Mittens" and ctx.kind == 2 then
        ctx.noCost = true -- waive mana/move cost for this trigger
    end
end)
```

### combat.nextTurn {: .api-event-heading #event-combat-nextturn }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-prefix">prefix</span><span class="badge badge-postfix">postfix</span><span class="badge badge-cancel">cancellable</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-nextturnevent">NextTurnEvent</a></span></div></div>
<div class="api-body" markdown="1">

Fires when turn control advances to the next turn, providing fresh pointer-free board and combat RNG hashes.

<details markdown="1">
<summary>Payload fields (NextTurnEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `turnIndex` | <span class="api-type">integer</span> | Monotonic turn counter for the combat encounter |
| `turnControlPtr` | <span class="api-type">string</span> | Hex pointer to TurnControl* |
| `entityCount` | <span class="api-type">integer</span> | Cached entity count in TurnControl |
| `combatantCount` | <span class="api-type">integer</span> | Live real combatant count included in boardHash |
| `boardHash` | <span class="api-type">string</span> | 16-char uppercase FNV-1a hex board hash (zero heap pointers) |
| `rngHash` | <span class="api-type">string</span> | 16-char uppercase FNV-1a hex digest of combat RNG state |

</details>

</div>

### combat.beginTurn {: .api-event-heading #event-combat-beginturn }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-prefix">prefix</span><span class="badge badge-postfix">postfix</span><span class="badge badge-cancel">cancellable</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-beginturnevent">BeginTurnEvent</a></span></div></div>
<div class="api-body" markdown="1">

Fires when a combatant starts its turn.

<details markdown="1">
<summary>Payload fields (BeginTurnEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `actor` | <span class="api-type">string</span> | Character display name |
| `isPlayer` | <span class="api-type">boolean</span> | True if player-controlled cat |
| `hp` | <span class="api-type">integer</span> | Current HP |
| `maxHp` | <span class="api-type">integer</span> | Maximum HP |
| `faction` | <span class="api-type">integer</span> | Faction ID (1=P1/allies, 2=P2/enemies) |
| `turnKind` | <span class="api-type">integer</span> | Engine BeginTurn kind parameter |
| `charPtr` | <span class="api-type">string</span> | Hex pointer to Character* |
| `rngHash` | <span class="api-type">string</span> | 16-char uppercase FNV-1a hex digest of combat RNG state |

</details>

</div>

### combat.endTurn {: .api-event-heading #event-combat-endturn }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-prefix">prefix</span><span class="badge badge-postfix">postfix</span><span class="badge badge-cancel">cancellable</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-endturnevent">EndTurnEvent</a></span></div></div>
<div class="api-body" markdown="1">

Fires when a combatant finishes its turn.

<details markdown="1">
<summary>Payload fields (EndTurnEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `actor` | <span class="api-type">string</span> | Character display name |
| `isPlayer` | <span class="api-type">boolean</span> | True when ending turn belongs to a player-controlled cat |
| `faction` | <span class="api-type">integer</span> | Character combat faction ID (`1`=P1/allies, `2`=P2/enemies) |
| `charPtr` | <span class="api-type">string</span> | Hex pointer to Character* |

</details>

</div>

### combat.abilityTrigger {: .api-event-heading #event-combat-abilitytrigger }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-prefix">prefix</span><span class="badge badge-postfix">postfix</span><span class="badge badge-cancel">cancellable</span><span class="badge badge-mutable">mutable</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-abilitytriggerevent">AbilityTriggerEvent</a></span></div></div>
<div class="api-body" markdown="1">

Fires when an ability triggers. Prefix handlers can redirect target tiles or orientation, waive costs via `ctx.noCost`, or cancel execution.

**Mutable fields:** `tileX`, `tileY`, `orientX`, `orientY`, `noCost`

<details markdown="1">
<summary>Payload fields (AbilityTriggerEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `actor` | <span class="api-type">string</span> | Source character name |
| `kind` | <span class="api-type">integer</span> | TurnAction kind (2=Ability/Move, 3=EndTurn) |
| `tileX` | <span class="api-type">integer</span> | Mutable in prefix: target tile X |
| `tileY` | <span class="api-type">integer</span> | Mutable in prefix: target tile Y |
| `orientX` | <span class="api-type">integer</span> | Mutable in prefix: orientation X |
| `orientY` | <span class="api-type">integer</span> | Mutable in prefix: orientation Y |
| `noCost` | <span class="api-type">boolean</span> | Mutable in prefix: waive mana/move cost when true |
| `isChain` | <span class="api-type">boolean</span> | True for follow-up/chained triggers |
| `intentional` | <span class="api-type">boolean</span> | True when explicitly initiated by actor decision |
| `abilityPtr` | <span class="api-type">string</span> | Hex pointer to Ability* |
| `actionPtr` | <span class="api-type">string</span> | Hex pointer to native TurnAction |
| `sourcePtr` | <span class="api-type">string</span> | Hex pointer to source Character* |

</details>

</div>

### combat.enqueueAction {: .api-event-heading #event-combat-enqueueaction }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-prefix">prefix</span><span class="badge badge-postfix">postfix</span><span class="badge badge-cancel">cancellable</span><span class="badge badge-mutable">mutable</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-enqueueactionevent">EnqueueActionEvent</a></span></div></div>
<div class="api-body" markdown="1">

Fires when a real combat action (`kind > 1`) is queued. Canceling in prefix replaces the queued action with a no-op.

**Mutable fields:** `tileX`, `tileY`, `orientX`, `orientY`, `noCost`

<details markdown="1">
<summary>Payload fields (EnqueueActionEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `actor` | <span class="api-type">string</span> | Source character name |
| `kind` | <span class="api-type">integer</span> | TurnAction kind (> 1; 2=Ability/Move, 3=EndTurn) |
| `tileX` | <span class="api-type">integer</span> | Mutable in prefix: target tile X |
| `tileY` | <span class="api-type">integer</span> | Mutable in prefix: target tile Y |
| `orientX` | <span class="api-type">integer</span> | Mutable in prefix: orientation X |
| `orientY` | <span class="api-type">integer</span> | Mutable in prefix: orientation Y |
| `noCost` | <span class="api-type">boolean</span> | Mutable in prefix: waive mana/move cost when true |
| `isChain` | <span class="api-type">boolean</span> | True for follow-up/chained triggers |
| `intentional` | <span class="api-type">boolean</span> | True when explicitly initiated by actor decision |
| `abilityPtr` | <span class="api-type">string</span> | Hex pointer to Ability* |
| `actionPtr` | <span class="api-type">string</span> | Hex pointer to TurnAction* |
| `sourcePtr` | <span class="api-type">string</span> | Hex pointer to source Character* |

</details>

</div>

### combat.requestAction {: .api-event-heading #event-combat-requestaction }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-prefix">prefix</span><span class="badge badge-postfix">postfix</span><span class="badge badge-cancel">cancellable</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-requestactionevent">RequestActionEvent</a></span></div></div>
<div class="api-body" markdown="1">

Fires when a player-controlled cat requests its next action. Postfix exposes the decided target tiles, ability GON name, and post-decision RNG hash.

<details markdown="1">
<summary>Payload fields (RequestActionEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `actor` | <span class="api-type">string</span> | Controlled character name |
| `charPtr` | <span class="api-type">string</span> | Hex pointer to Character* |
| `brainPtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to PlayerBrain* (prefix) |
| `faction` *(optional)* | <span class="api-type">integer</span> | Character faction |
| `kind` *(optional)* | <span class="api-type">integer</span> | Decided TurnAction kind (> 1 in postfix) |
| `tileX` *(optional)* | <span class="api-type">integer</span> | Decided target tile X (postfix) |
| `tileY` *(optional)* | <span class="api-type">integer</span> | Decided target tile Y (postfix) |
| `orientX` *(optional)* | <span class="api-type">integer</span> | Decided orientation X (postfix) |
| `orientY` *(optional)* | <span class="api-type">integer</span> | Decided orientation Y (postfix) |
| `facingX` *(optional)* | <span class="api-type">integer</span> | Character facing X at decision time (postfix) |
| `facingY` *(optional)* | <span class="api-type">integer</span> | Character facing Y at decision time (postfix) |
| `abilityPtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to Ability* (postfix) |
| `abilityGonName` *(optional)* | <span class="api-type">string</span> | Resolved ability GON name when available |
| `noCost` *(optional)* | <span class="api-type">boolean</span> | (postfix) |
| `rngHash` *(optional)* | <span class="api-type">string</span> | Combat RNG hash after decision (postfix) |

</details>

</div>

### combat.slotDynamicValue {: .api-event-heading #event-combat-slotdynamicvalue }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-prefix">prefix</span><span class="badge badge-postfix">postfix</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-slotdynamicvalueevent">SlotDynamicValueEvent</a></span></div></div>
<div class="api-body" markdown="1">

Wraps dynamic ability tooltip evaluation with automatic combat RNG isolation.

<details markdown="1">
<summary>Payload fields (SlotDynamicValueEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `abilityPtr` | <span class="api-type">string</span> | Hex pointer to Ability* |
| `rngIsolated` | <span class="api-type">boolean</span> | True when combat RNG guard snapshotted state |
| `callCount` | <span class="api-type">integer</span> | Total dynamic tooltip evaluation count |
| `rngRestored` *(optional)* | <span class="api-type">boolean</span> | True in postfix if mutated RNG state was restored |

</details>

</div>

### combat.fightEnd {: .api-event-heading #event-combat-fightend }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-prefix">prefix</span><span class="badge badge-postfix">postfix</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-fightendevent">FightEndEvent</a></span></div></div>
<div class="api-body" markdown="1">

Fires at the conclusion of combat with victory status and final board/RNG hashes.

<details markdown="1">
<summary>Payload fields (FightEndEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `levelPtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to Level* |
| `won` *(optional)* | <span class="api-type">boolean</span> | Alias of `victory` |
| `victory` | <span class="api-type">boolean</span> | True when player/local side won |
| `winningFaction` | <span class="api-type">integer</span> | Winning faction ID (1, 2, or 0) |
| `turnCount` *(optional)* | <span class="api-type">integer</span> | Total combat turns elapsed |
| `boardHash` *(optional)* | <span class="api-type">string</span> | Final 16-char FNV-1a board hash |
| `rngHash` *(optional)* | <span class="api-type">string</span> | Final 16-char combat RNG hash |

</details>

</div>

## Damage, Healing, Statuses & Death {: #cat-combat-damage }

Hooks controlling incoming damage, crits, misses, healing, status stack mutation, corpse cleanup, and lethal damage prevention.

<div class="api-jump-list"><a href="#event-combat-receivedamage">combat.receiveDamage</a><a href="#event-combat-receivedamagepassives">combat.receiveDamagePassives</a><a href="#event-combat-heal">combat.heal</a><a href="#event-combat-crit">combat.crit</a><a href="#event-combat-miss">combat.miss</a><a href="#event-combat-applystatus">combat.applyStatus</a><a href="#event-combat-removestatus">combat.removeStatus</a><a href="#event-combat-characterdie">combat.characterDie</a><a href="#event-combat-corpsepop">combat.corpsePop</a></div>

```lua
mod.prefix("combat.receiveDamage", function(ctx)
    if ctx.isPreview then return end
    if ctx.backstab then
        ctx.damage = math.floor(ctx.damage * 1.25)
    end
end)
```

### combat.receiveDamage {: .api-event-heading #event-combat-receivedamage }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-prefix">prefix</span><span class="badge badge-postfix">postfix</span><span class="badge badge-cancel">cancellable</span><span class="badge badge-mutable">mutable</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-receivedamageevent">ReceiveDamageEvent</a></span></div></div>
<div class="api-body" markdown="1">

Fires whenever a combatant receives incoming damage. Check `ctx.isPreview` before mutating or triggering side effects, because AI lookahead invokes this hook speculatively.

**Mutable fields:** `damage`, `knockback`, `missed`, `blocked`, `crit`, `backstab`, `piercing`, `cantMiss`, `nonLethal`, `elements`

```lua
mod.prefix("combat.receiveDamage", function(ctx)
    if ctx.isPreview then return end
    if ctx.crit then ctx.damage = ctx.damage + 3 end
end)
```

<details markdown="1">
<summary>Payload fields (ReceiveDamageEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `target` *(optional)* | <span class="api-type">string</span> | Target character name |
| `targetName` | <span class="api-type">string</span> | Target character name |
| `targetPtr` | <span class="api-type">string</span> | Hex pointer to target Character* |
| `attacker` *(optional)* | <span class="api-type">string</span> | Source character name |
| `sourceName` *(optional)* | <span class="api-type">string</span> | Source character name |
| `sourcePtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to source Character* ("0x0" if none) |
| `abilityPtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to source Ability* |
| `damage` | <span class="api-type">integer</span> | Mutable in prefix: incoming damage amount |
| `knockback` | <span class="api-type">integer</span> | Mutable in prefix: knockback distance |
| `damageType` *(optional)* | <span class="api-type">integer</span> | Engine damage type enum |
| `isDirect` *(optional)* | <span class="api-type">boolean</span> | True when damage is direct rather than status/DoT tick |
| `missed` *(optional)* | <span class="api-type">boolean</span> | Mutable in prefix: true if the attack missed |
| `blocked` | <span class="api-type">boolean</span> | Mutable in prefix: set true to block the hit |
| `crit` | <span class="api-type">boolean</span> | Mutable in prefix: critical hit flag |
| `backstab` | <span class="api-type">boolean</span> | Mutable in prefix: rear-arc backstab flag |
| `piercing` *(optional)* | <span class="api-type">boolean</span> | Mutable in prefix: true when damage ignores armor/shield |
| `cantMiss` | <span class="api-type">boolean</span> | Mutable in prefix: true when hit bypasses evasion |
| `nonLethal` *(optional)* | <span class="api-type">boolean</span> | Mutable in prefix: true when hit leaves target at 1 HP |
| `isPreview` *(optional)* | <span class="api-type">boolean</span> | True during AI speculative damage preview |
| `speculative` *(optional)* | <span class="api-type">boolean</span> | Alias of `isPreview` |
| `allowPreviewMutation` *(optional)* | <span class="api-type">boolean</span> | Set true in prefix to write mutations into AI preview evaluations |
| `elements` *(optional)* | <span class="api-type">number &#124; integer[]</span> | Element bitmask |
| `elementsHex` *(optional)* | <span class="api-type">string</span> | Hex 64-bit element bitmask |
| `damageInstancePtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to native DamageInstance* |

</details>

</div>

### combat.receiveDamagePassives {: .api-event-heading #event-combat-receivedamagepassives }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-prefix">prefix</span><span class="badge badge-postfix">postfix</span><span class="badge badge-cancel">cancellable</span><span class="badge badge-mutable">mutable</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-receivedamageevent">ReceiveDamageEvent</a></span></div></div>
<div class="api-body" markdown="1">

Alias of `combat.receiveDamage` sharing the same mutable `ReceiveDamageEvent` payload.

**Mutable fields:** `damage`, `knockback`, `missed`, `blocked`, `crit`, `backstab`, `piercing`, `cantMiss`, `nonLethal`, `elements`

<details markdown="1">
<summary>Payload fields (ReceiveDamageEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `target` *(optional)* | <span class="api-type">string</span> | Target character name |
| `targetName` | <span class="api-type">string</span> | Target character name |
| `targetPtr` | <span class="api-type">string</span> | Hex pointer to target Character* |
| `attacker` *(optional)* | <span class="api-type">string</span> | Source character name |
| `sourceName` *(optional)* | <span class="api-type">string</span> | Source character name |
| `sourcePtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to source Character* ("0x0" if none) |
| `abilityPtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to source Ability* |
| `damage` | <span class="api-type">integer</span> | Mutable in prefix: incoming damage amount |
| `knockback` | <span class="api-type">integer</span> | Mutable in prefix: knockback distance |
| `damageType` *(optional)* | <span class="api-type">integer</span> | Engine damage type enum |
| `isDirect` *(optional)* | <span class="api-type">boolean</span> | True when damage is direct rather than status/DoT tick |
| `missed` *(optional)* | <span class="api-type">boolean</span> | Mutable in prefix: true if the attack missed |
| `blocked` | <span class="api-type">boolean</span> | Mutable in prefix: set true to block the hit |
| `crit` | <span class="api-type">boolean</span> | Mutable in prefix: critical hit flag |
| `backstab` | <span class="api-type">boolean</span> | Mutable in prefix: rear-arc backstab flag |
| `piercing` *(optional)* | <span class="api-type">boolean</span> | Mutable in prefix: true when damage ignores armor/shield |
| `cantMiss` | <span class="api-type">boolean</span> | Mutable in prefix: true when hit bypasses evasion |
| `nonLethal` *(optional)* | <span class="api-type">boolean</span> | Mutable in prefix: true when hit leaves target at 1 HP |
| `isPreview` *(optional)* | <span class="api-type">boolean</span> | True during AI speculative damage preview |
| `speculative` *(optional)* | <span class="api-type">boolean</span> | Alias of `isPreview` |
| `allowPreviewMutation` *(optional)* | <span class="api-type">boolean</span> | Set true in prefix to write mutations into AI preview evaluations |
| `elements` *(optional)* | <span class="api-type">number &#124; integer[]</span> | Element bitmask |
| `elementsHex` *(optional)* | <span class="api-type">string</span> | Hex 64-bit element bitmask |
| `damageInstancePtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to native DamageInstance* |

</details>

</div>

### combat.heal {: .api-event-heading #event-combat-heal }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-postfix">postfix</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-combathealevent">CombatHealEvent</a></span></div></div>
<div class="api-body" markdown="1">

Derived convenience event emitted on non-preview healing (`damage < 0`) with positive `ctx.amount`.

<details markdown="1">
<summary>Payload fields (CombatHealEvent)</summary>

Extends <span class="api-type"><a href="#struct-receivedamageevent">ReceiveDamageEvent</a></span>.

| Field | Type | Description |
|---|---|---|
| `amount` | <span class="api-type">integer</span> | Positive healed HP amount |

</details>

</div>

### combat.crit {: .api-event-heading #event-combat-crit }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-postfix">postfix</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-receivedamageevent">ReceiveDamageEvent</a></span></div></div>
<div class="api-body" markdown="1">

Derived convenience event emitted on non-preview critical hits.

<details markdown="1">
<summary>Payload fields (ReceiveDamageEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `target` *(optional)* | <span class="api-type">string</span> | Target character name |
| `targetName` | <span class="api-type">string</span> | Target character name |
| `targetPtr` | <span class="api-type">string</span> | Hex pointer to target Character* |
| `attacker` *(optional)* | <span class="api-type">string</span> | Source character name |
| `sourceName` *(optional)* | <span class="api-type">string</span> | Source character name |
| `sourcePtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to source Character* ("0x0" if none) |
| `abilityPtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to source Ability* |
| `damage` | <span class="api-type">integer</span> | Mutable in prefix: incoming damage amount |
| `knockback` | <span class="api-type">integer</span> | Mutable in prefix: knockback distance |
| `damageType` *(optional)* | <span class="api-type">integer</span> | Engine damage type enum |
| `isDirect` *(optional)* | <span class="api-type">boolean</span> | True when damage is direct rather than status/DoT tick |
| `missed` *(optional)* | <span class="api-type">boolean</span> | Mutable in prefix: true if the attack missed |
| `blocked` | <span class="api-type">boolean</span> | Mutable in prefix: set true to block the hit |
| `crit` | <span class="api-type">boolean</span> | Mutable in prefix: critical hit flag |
| `backstab` | <span class="api-type">boolean</span> | Mutable in prefix: rear-arc backstab flag |
| `piercing` *(optional)* | <span class="api-type">boolean</span> | Mutable in prefix: true when damage ignores armor/shield |
| `cantMiss` | <span class="api-type">boolean</span> | Mutable in prefix: true when hit bypasses evasion |
| `nonLethal` *(optional)* | <span class="api-type">boolean</span> | Mutable in prefix: true when hit leaves target at 1 HP |
| `isPreview` *(optional)* | <span class="api-type">boolean</span> | True during AI speculative damage preview |
| `speculative` *(optional)* | <span class="api-type">boolean</span> | Alias of `isPreview` |
| `allowPreviewMutation` *(optional)* | <span class="api-type">boolean</span> | Set true in prefix to write mutations into AI preview evaluations |
| `elements` *(optional)* | <span class="api-type">number &#124; integer[]</span> | Element bitmask |
| `elementsHex` *(optional)* | <span class="api-type">string</span> | Hex 64-bit element bitmask |
| `damageInstancePtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to native DamageInstance* |

</details>

</div>

### combat.miss {: .api-event-heading #event-combat-miss }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-postfix">postfix</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-receivedamageevent">ReceiveDamageEvent</a></span></div></div>
<div class="api-body" markdown="1">

Derived convenience event emitted on non-preview missed attacks.

<details markdown="1">
<summary>Payload fields (ReceiveDamageEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `target` *(optional)* | <span class="api-type">string</span> | Target character name |
| `targetName` | <span class="api-type">string</span> | Target character name |
| `targetPtr` | <span class="api-type">string</span> | Hex pointer to target Character* |
| `attacker` *(optional)* | <span class="api-type">string</span> | Source character name |
| `sourceName` *(optional)* | <span class="api-type">string</span> | Source character name |
| `sourcePtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to source Character* ("0x0" if none) |
| `abilityPtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to source Ability* |
| `damage` | <span class="api-type">integer</span> | Mutable in prefix: incoming damage amount |
| `knockback` | <span class="api-type">integer</span> | Mutable in prefix: knockback distance |
| `damageType` *(optional)* | <span class="api-type">integer</span> | Engine damage type enum |
| `isDirect` *(optional)* | <span class="api-type">boolean</span> | True when damage is direct rather than status/DoT tick |
| `missed` *(optional)* | <span class="api-type">boolean</span> | Mutable in prefix: true if the attack missed |
| `blocked` | <span class="api-type">boolean</span> | Mutable in prefix: set true to block the hit |
| `crit` | <span class="api-type">boolean</span> | Mutable in prefix: critical hit flag |
| `backstab` | <span class="api-type">boolean</span> | Mutable in prefix: rear-arc backstab flag |
| `piercing` *(optional)* | <span class="api-type">boolean</span> | Mutable in prefix: true when damage ignores armor/shield |
| `cantMiss` | <span class="api-type">boolean</span> | Mutable in prefix: true when hit bypasses evasion |
| `nonLethal` *(optional)* | <span class="api-type">boolean</span> | Mutable in prefix: true when hit leaves target at 1 HP |
| `isPreview` *(optional)* | <span class="api-type">boolean</span> | True during AI speculative damage preview |
| `speculative` *(optional)* | <span class="api-type">boolean</span> | Alias of `isPreview` |
| `allowPreviewMutation` *(optional)* | <span class="api-type">boolean</span> | Set true in prefix to write mutations into AI preview evaluations |
| `elements` *(optional)* | <span class="api-type">number &#124; integer[]</span> | Element bitmask |
| `elementsHex` *(optional)* | <span class="api-type">string</span> | Hex 64-bit element bitmask |
| `damageInstancePtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to native DamageInstance* |

</details>

</div>

### combat.applyStatus {: .api-event-heading #event-combat-applystatus }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-prefix">prefix</span><span class="badge badge-postfix">postfix</span><span class="badge badge-cancel">cancellable</span><span class="badge badge-mutable">mutable</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-applystatusevent">ApplyStatusEvent</a></span></div></div>
<div class="api-body" markdown="1">

Fires when a status effect is applied to a combatant. Prefix handlers can scale `ctx.stacks` or cancel the status.

**Mutable fields:** `stacks`

<details markdown="1">
<summary>Payload fields (ApplyStatusEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `statusName` | <span class="api-type">string</span> | GON/engine status identifier (for example, "Poison", "Burn", "Stun") |
| `target` *(optional)* | <span class="api-type">string</span> | Recipient character name |
| `targetName` | <span class="api-type">string</span> | Recipient character name |
| `targetPtr` | <span class="api-type">string</span> | Hex pointer to recipient Character* |
| `stacks` | <span class="api-type">integer</span> | Mutable in prefix: status stack delta |
| `source` *(optional)* | <span class="api-type">string</span> | Optional applier character name |
| `sourceName` *(optional)* | <span class="api-type">string</span> | Optional applier character name |
| `sourcePtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to applier Character* |
| `gonDataPtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to optional GonObject* status params |
| `damageInstancePtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to associated DamageInstance* |
| `resultStatusPtr` *(optional)* | <span class="api-type">string</span> | Postfix hex pointer to created/updated Status* |

</details>

</div>

### combat.removeStatus {: .api-event-heading #event-combat-removestatus }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-prefix">prefix</span><span class="badge badge-postfix">postfix</span><span class="badge badge-cancel">cancellable</span><span class="badge badge-mutable">mutable</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-removestatusevent">RemoveStatusEvent</a></span></div></div>
<div class="api-body" markdown="1">

Fires when stacks are removed from a status effect. Prefix handlers can adjust `ctx.stacks`, toggle `ctx.removeIfZero`, or prevent removal.

**Mutable fields:** `stacks`, `removeIfZero`

<details markdown="1">
<summary>Payload fields (RemoveStatusEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `statusPtr` | <span class="api-type">string</span> | Hex pointer to Status* |
| `statusName` | <span class="api-type">string</span> | Status identifier being reduced/cleared |
| `target` *(optional)* | <span class="api-type">string</span> | Target character name |
| `targetName` | <span class="api-type">string</span> | Target character name |
| `targetPtr` | <span class="api-type">string</span> | Hex pointer to target Character* |
| `stacks` | <span class="api-type">integer</span> | Mutable in prefix: stack count to remove |
| `removeIfZero` *(optional)* | <span class="api-type">boolean</span> | Mutable in prefix |
| `currentStacks` *(optional)* | <span class="api-type">integer</span> | Current stack count before removal |

</details>

</div>

### combat.characterDie {: .api-event-heading #event-combat-characterdie }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-prefix">prefix</span><span class="badge badge-postfix">postfix</span><span class="badge badge-cancel">cancellable</span><span class="badge badge-mutable">mutable</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-characterdieevent">CharacterDieEvent</a></span></div></div>
<div class="api-body" markdown="1">

Fires when a combatant is about to die. Set `ctx.reviveHp` (`>= 1`) and call `ctx.cancel()` in prefix to implement cheat-death passives.

**Mutable fields:** `reviveHp`

```lua
mod.prefix("combat.characterDie", function(ctx)
    if ctx.isPlayer then
        ctx.reviveHp = 5
        ctx.cancel()
    end
end)
```

<details markdown="1">
<summary>Payload fields (CharacterDieEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `actor` | <span class="api-type">string</span> | Slain character name |
| `name` *(optional)* | <span class="api-type">string</span> | Alias of `actor` |
| `charPtr` | <span class="api-type">string</span> | Hex pointer to slain Character* |
| `killer` *(optional)* | <span class="api-type">string</span> | Attacker character name if killed by a character |
| `killerName` *(optional)* | <span class="api-type">string</span> | Alias of `killer` |
| `killerPtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to killer Character* |
| `faction` | <span class="api-type">integer</span> | Slain character faction |
| `isPlayer` | <span class="api-type">boolean</span> | True if player-side cat |
| `fromDamage` *(optional)* | <span class="api-type">boolean</span> | True when death resulted from incoming damage |
| `reviveHp` *(optional)* | <span class="api-type">integer</span> | Set >= 1 when canceling death in prefix |
| `tileX` *(optional)* | <span class="api-type">integer</span> | Tile X at death |
| `tileY` *(optional)* | <span class="api-type">integer</span> | Tile Y at death |

</details>

</div>

### combat.corpsePop {: .api-event-heading #event-combat-corpsepop }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-prefix">prefix</span><span class="badge badge-postfix">postfix</span><span class="badge badge-cancel">cancellable</span><span class="badge badge-mutable">mutable</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-corpsepopevent">CorpsePopEvent</a></span></div></div>
<div class="api-body" markdown="1">

Fires when a corpse clears from the battle board.

**Mutable fields:** `playEffects`

<details markdown="1">
<summary>Payload fields (CorpsePopEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `actor` | <span class="api-type">string</span> | Corpse character name |
| `name` *(optional)* | <span class="api-type">string</span> | Alias of `actor` |
| `charPtr` | <span class="api-type">string</span> | Hex pointer to Character* |
| `playEffects` *(optional)* | <span class="api-type">boolean</span> | Mutable in prefix |
| `tileX` *(optional)* | <span class="api-type">integer</span> | Corpse tile X coordinate |
| `tileY` *(optional)* | <span class="api-type">integer</span> | Corpse tile Y coordinate |

</details>

</div>

## Spawning, Movement & Board Positioning {: #cat-combat-board }

Hooks for swapping enemy GON definitions before spawn, reacting to newly spawned units, and intercepting tile movement or facing changes.

<div class="api-jump-list"><a href="#event-combat-spawndef">combat.spawnDef</a><a href="#event-combat-spawncharacter">combat.spawnCharacter</a><a href="#event-combat-catspawned">combat.catSpawned</a><a href="#event-combat-move">combat.move</a><a href="#event-combat-facingchanged">combat.facingChanged</a></div>

```lua
mod.prefix("combat.spawnDef", function(ctx)
    if ctx.defName == "Rat" then
        ctx.defName = "BigRat"
    end
end)
```

### combat.spawnDef {: .api-event-heading #event-combat-spawndef }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-prefix">prefix</span><span class="badge badge-postfix">postfix</span><span class="badge badge-cancel">cancellable</span><span class="badge badge-mutable">mutable</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-spawndefevent">SpawnDefEvent</a></span></div></div>
<div class="api-body" markdown="1">

Fires right before an enemy or unit spawns from its GON definition. Mutate `ctx.defName` in prefix to swap enemy variants in pure Lua.

**Mutable fields:** `defName`

```lua
mod.prefix("combat.spawnDef", function(ctx)
    if ctx.defName == "Rat" then ctx.defName = "BigRat" end
end)
```

<details markdown="1">
<summary>Payload fields (SpawnDefEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `defName` | <span class="api-type">string</span> | Mutable in prefix: GON unit definition name to spawn (swap enemies/variants cleanly!) |
| `spawnDbPtr` | <span class="api-type">string</span> | Hex pointer to `SpawnDatabase*` |
| `scenePtr` | <span class="api-type">string</span> | Hex pointer to target `Scene*` |
| `spawnedPtr` | <span class="api-type">string</span> | Postfix hex pointer to newly created `Character*` |

</details>

</div>

### combat.spawnCharacter {: .api-event-heading #event-combat-spawncharacter }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-prefix">prefix</span><span class="badge badge-postfix">postfix</span><span class="badge badge-cancel">cancellable</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-spawncharacterevent">SpawnCharacterEvent</a></span></div></div>
<div class="api-body" markdown="1">

Fires whenever a combatant or summon enters the battle board.

<details markdown="1">
<summary>Payload fields (SpawnCharacterEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `spawnerPtr` | <span class="api-type">string</span> | Hex pointer to summoner/spawner Character* |
| `spawnerName` | <span class="api-type">string</span> | Summoner or spawner display name |
| `spawnedPtr` | <span class="api-type">string</span> | Hex pointer to newly spawned Character* |
| `spawnedName` | <span class="api-type">string</span> | Newly spawned character display name |
| `abilityPtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to spawning Ability* |
| `actor` *(optional)* | <span class="api-type">string</span> | Alias of `spawnedName` |
| `charPtr` *(optional)* | <span class="api-type">string</span> | Alias of `spawnedPtr` |

</details>

</div>

### combat.catSpawned {: .api-event-heading #event-combat-catspawned }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-postfix">postfix</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-catspawnedevent">CatSpawnedEvent</a></span></div></div>
<div class="api-body" markdown="1">

Emitted asynchronously after `mew.combat.spawnRetiredCat` completes on the battle main thread.

<details markdown="1">
<summary>Payload fields (CatSpawnedEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `ok` | <span class="api-type">boolean</span> | True when clone spawned onto board |
| `catId` | <span class="api-type">integer</span> | Source save cat ID |
| `ptr` | <span class="api-type">string</span> | Hex pointer to spawned Character* |
| `name` | <span class="api-type">string</span> | Spawned cat display name |
| `tileX` | <span class="api-type">integer</span> | Board tile X where cat spawned |
| `tileY` | <span class="api-type">integer</span> | Board tile Y where cat spawned |
| `faction` | <span class="api-type">integer</span> | Assigned combat faction ID (`1`=P1, `2`=P2) |
| `error` | <span class="api-type">string</span> | Error text when ok == false |

</details>

</div>

### combat.move {: .api-event-heading #event-combat-move }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-prefix">prefix</span><span class="badge badge-postfix">postfix</span><span class="badge badge-cancel">cancellable</span><span class="badge badge-mutable">mutable</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-combatmoveevent">CombatMoveEvent</a></span></div></div>
<div class="api-body" markdown="1">

Fires when a tactical unit moves across tiles. Prefix handlers can redirect `(ctx.toX, ctx.toY)` or cancel movement.

**Mutable fields:** `toX`, `toY`

<details markdown="1">
<summary>Payload fields (CombatMoveEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `tacticsObjPtr` | <span class="api-type">string</span> | Hex pointer to `TacticsObject*` |
| `charPtr` | <span class="api-type">string</span> | Hex pointer to `Character*` |
| `actor` | <span class="api-type">string</span> | Unit display name |
| `fromX` | <span class="api-type">integer</span> | Previous tile X |
| `fromY` | <span class="api-type">integer</span> | Previous tile Y |
| `toX` | <span class="api-type">integer</span> | Mutable in prefix: destination tile X |
| `toY` | <span class="api-type">integer</span> | Mutable in prefix: destination tile Y |
| `flagA` | <span class="api-type">boolean</span> | Internal engine movement flag A (teleport/force move) |
| `flagB` | <span class="api-type">boolean</span> | Internal engine movement flag B (suppress trigger/animation) |

</details>

</div>

### combat.facingChanged {: .api-event-heading #event-combat-facingchanged }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-prefix">prefix</span><span class="badge badge-postfix">postfix</span><span class="badge badge-cancel">cancellable</span><span class="badge badge-mutable">mutable</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-combatfacingchangedevent">CombatFacingChangedEvent</a></span></div></div>
<div class="api-body" markdown="1">

Fires when a combatant changes facing direction. Prefix handlers can override `(ctx.dirX, ctx.dirY)` or cancel facing changes.

**Mutable fields:** `dirX`, `dirY`

<details markdown="1">
<summary>Payload fields (CombatFacingChangedEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `charPtr` | <span class="api-type">string</span> | Hex pointer to `Character*` |
| `actor` | <span class="api-type">string</span> | Unit display name |
| `dirX` | <span class="api-type">integer</span> | Mutable in prefix: facing delta X |
| `dirY` | <span class="api-type">integer</span> | Mutable in prefix: facing delta Y |

</details>

</div>

## Campaign, Shops, Level-Ups, Events & Saves {: #cat-campaign }

Hooks spanning the overworld map, adventure departure, shops, level-up drafting, world event choices, inventory inserts, and `.sav` commits.

<div class="api-jump-list"><a href="#event-adventurebox-placecat">adventureBox.placeCat</a><a href="#event-adventurebox-depart">adventureBox.depart</a><a href="#event-map-enternode">map.enterNode</a><a href="#event-shop-open">shop.open</a><a href="#event-shop-buyitem">shop.buyItem</a><a href="#event-shop-obtainitem">shop.obtainItem</a><a href="#event-levelup-generateoptions">levelUp.generateOptions</a><a href="#event-levelup-presentoptions">levelUp.presentOptions</a><a href="#event-levelup-selectoption">levelUp.selectOption</a><a href="#event-worldevent-setupoptions">worldEvent.setupOptions</a><a href="#event-worldevent-doresult">worldEvent.doResult</a><a href="#event-worldevent-chooseoption">worldEvent.chooseOption</a><a href="#event-inventory-itemadded">inventory.itemAdded</a><a href="#event-save-beforesave">save.beforeSave</a><a href="#event-save-aftersave">save.afterSave</a><a href="#event-save-afterload">save.afterLoad</a></div>

```lua
mod.postfix("shop.open", function(ctx)
    if not ctx.isHouseShop or type(ctx.items) ~= "table" then return end
    for _, item in ipairs(ctx.items) do
        item.cost = math.max(1, math.floor(item.cost * 0.75))
    end
end)
```

### adventureBox.placeCat {: .api-event-heading #event-adventurebox-placecat }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-prefix">prefix</span><span class="badge badge-postfix">postfix</span><span class="badge badge-cancel">cancellable</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-adventureboxevent">AdventureBoxEvent</a></span></div></div>
<div class="api-body" markdown="1">

Fires when staging a cat into the adventure departure box.

<details markdown="1">
<summary>Payload fields (AdventureBoxEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `boxPtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to `ButchBox*` |
| `catPtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to `CatData*` being placed |
| `catId` *(optional)* | <span class="api-type">integer</span> | Save cat ID being placed |
| `catName` *(optional)* | <span class="api-type">string</span> | Display name of the placed cat |
| `slotIndex` *(optional)* | <span class="api-type">integer</span> | Target adventure party slot index |
| `partyIds` *(optional)* | <span class="api-type">integer[]</span> | Save cat IDs in the departing adventure party |

</details>

</div>

### adventureBox.depart {: .api-event-heading #event-adventurebox-depart }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-prefix">prefix</span><span class="badge badge-postfix">postfix</span><span class="badge badge-cancel">cancellable</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-adventureboxevent">AdventureBoxEvent</a></span></div></div>
<div class="api-body" markdown="1">

Fires when the adventure party departs the House.

<details markdown="1">
<summary>Payload fields (AdventureBoxEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `boxPtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to `ButchBox*` |
| `catPtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to `CatData*` being placed |
| `catId` *(optional)* | <span class="api-type">integer</span> | Save cat ID being placed |
| `catName` *(optional)* | <span class="api-type">string</span> | Display name of the placed cat |
| `slotIndex` *(optional)* | <span class="api-type">integer</span> | Target adventure party slot index |
| `partyIds` *(optional)* | <span class="api-type">integer[]</span> | Save cat IDs in the departing adventure party |

</details>

</div>

### map.enterNode {: .api-event-heading #event-map-enternode }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-prefix">prefix</span><span class="badge badge-postfix">postfix</span><span class="badge badge-cancel">cancellable</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-mapenternodeevent">MapEnterNodeEvent</a></span></div></div>
<div class="api-body" markdown="1">

Fires when the party enters an overworld map node.

<details markdown="1">
<summary>Payload fields (MapEnterNodeEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `mapFile` *(optional)* | <span class="api-type">string</span> | Active map GON file path |
| `nodeGroup` *(optional)* | <span class="api-type">string</span> | Map node group identifier |
| `nodeName` *(optional)* | <span class="api-type">string</span> | Target map node name |
| `nodeIndex` *(optional)* | <span class="api-type">integer</span> | Map node index |
| `nodeType` *(optional)* | <span class="api-type">string</span> | Map node category/type string |
| `nodeId` *(optional)* | <span class="api-type">integer</span> | Numeric node identifier |
| `nodeKind` *(optional)* | <span class="api-type">string</span> | Engine node kind label |

</details>

</div>

### shop.open {: .api-event-heading #event-shop-open }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-prefix">prefix</span><span class="badge badge-postfix">postfix</span><span class="badge badge-mutable">mutable</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-shopopenevent">ShopOpenEvent</a></span></div></div>
<div class="api-body" markdown="1">

Fires when a shop opens. In postfix, mutating `ctx.items[i].cost` or `ctx.items[i].stock` writes back directly to the live shop.

**Mutable fields:** `items[i].cost`, `items[i].stock`

```lua
mod.postfix("shop.open", function(ctx)
    if not ctx.isHouseShop or type(ctx.items) ~= "table" then return end
    for _, item in ipairs(ctx.items) do item.cost = math.max(1, item.cost - 5) end
end)
```

<details markdown="1">
<summary>Payload fields (ShopOpenEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `shopPtr` | <span class="api-type">string</span> | Hex pointer to `Shop*` |
| `shopName` | <span class="api-type">string</span> | Shop identifier |
| `isHouseShop` | <span class="api-type">boolean</span> | True when opened in the House rather than during an adventure |
| `items` *(optional)* | <span class="api-type">table[]</span> | Postfix mutable array of `{ index, itemPtr, type, cost, stock, itemId }` |
| `itemCount` *(optional)* | <span class="api-type">integer</span> | Number of items stocked in the shop |

</details>

</div>

### shop.buyItem {: .api-event-heading #event-shop-buyitem }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-prefix">prefix</span><span class="badge badge-postfix">postfix</span><span class="badge badge-cancel">cancellable</span><span class="badge badge-mutable">mutable</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-shopbuyitemevent">ShopBuyItemEvent</a></span></div></div>
<div class="api-body" markdown="1">

Fires when buying an item from a shop. Prefix handlers can override `ctx.cost` or cancel the purchase.

**Mutable fields:** `cost`

<details markdown="1">
<summary>Payload fields (ShopBuyItemEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `isHouseShop` *(optional)* | <span class="api-type">boolean</span> | True when purchase happens inside the House shop |
| `itemType` *(optional)* | <span class="api-type">integer</span> | Engine shop item category ID |
| `itemIndex` *(optional)* | <span class="api-type">integer</span> | 0-based index of the purchased shop slot |
| `cost` | <span class="api-type">integer</span> | Mutable in prefix: purchase coin cost |
| `itemId` *(optional)* | <span class="api-type">string</span> | Purchased item GON identifier |
| `itemName` *(optional)* | <span class="api-type">string</span> | Purchased item display name |

</details>

</div>

### shop.obtainItem {: .api-event-heading #event-shop-obtainitem }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-prefix">prefix</span><span class="badge badge-postfix">postfix</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-shopobtainitemevent">ShopObtainItemEvent</a></span></div></div>
<div class="api-body" markdown="1">

Fires after a shop item is granted to the player.

<details markdown="1">
<summary>Payload fields (ShopObtainItemEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `shopPtr` | <span class="api-type">string</span> | Hex pointer to `Shop*` |
| `shopItemPtr` | <span class="api-type">string</span> | Hex pointer to `ShopItem*` |
| `isHouseShop` | <span class="api-type">boolean</span> | True when item was obtained in the House shop |
| `itemType` | <span class="api-type">integer</span> | Engine shop item category ID |
| `cost` | <span class="api-type">integer</span> | Coin cost paid for the item |
| `itemId` | <span class="api-type">string</span> | Obtained item GON identifier |

</details>

</div>

### levelUp.generateOptions {: .api-event-heading #event-levelup-generateoptions }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-prefix">prefix</span><span class="badge badge-postfix">postfix</span><span class="badge badge-cancel">cancellable</span><span class="badge badge-mutable">mutable</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-levelupgenerateoptionsevent">LevelUpGenerateOptionsEvent</a></span></div></div>
<div class="api-body" markdown="1">

Fires when generating level-up choices. Mutate `ctx.rerolls` in prefix; inspect generated `ctx.options[]` in postfix.

**Mutable fields:** `rerolls`

<details markdown="1">
<summary>Payload fields (LevelUpGenerateOptionsEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `screenPtr` | <span class="api-type">string</span> | Hex pointer to `LevelUpScreen*` |
| `catDataPtr` | <span class="api-type">string</span> | Hex pointer to `CatData*` |
| `catName` | <span class="api-type">string</span> | Display name of the leveling cat |
| `isReroll` | <span class="api-type">boolean</span> | True when player triggered a reroll |
| `rerolls` | <span class="api-type">integer</span> | Mutable in prefix: available level-up rerolls counter |
| `options` *(optional)* | <span class="api-type">table[]</span> | Postfix array of generated level-up option rows |
| `optionCount` *(optional)* | <span class="api-type">integer</span> | Postfix option count |

</details>

</div>

### levelUp.presentOptions {: .api-event-heading #event-levelup-presentoptions }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-postfix">postfix</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-levelupgenerateoptionsevent">LevelUpGenerateOptionsEvent</a></span></div></div>
<div class="api-body" markdown="1">

Emitted alongside level-up option presentation with the generated `options[]` table.

<details markdown="1">
<summary>Payload fields (LevelUpGenerateOptionsEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `screenPtr` | <span class="api-type">string</span> | Hex pointer to `LevelUpScreen*` |
| `catDataPtr` | <span class="api-type">string</span> | Hex pointer to `CatData*` |
| `catName` | <span class="api-type">string</span> | Display name of the leveling cat |
| `isReroll` | <span class="api-type">boolean</span> | True when player triggered a reroll |
| `rerolls` | <span class="api-type">integer</span> | Mutable in prefix: available level-up rerolls counter |
| `options` *(optional)* | <span class="api-type">table[]</span> | Postfix array of generated level-up option rows |
| `optionCount` *(optional)* | <span class="api-type">integer</span> | Postfix option count |

</details>

</div>

### levelUp.selectOption {: .api-event-heading #event-levelup-selectoption }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-prefix">prefix</span><span class="badge badge-postfix">postfix</span><span class="badge badge-cancel">cancellable</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-levelupoptionevent">LevelUpOptionEvent</a></span></div></div>
<div class="api-body" markdown="1">

Fires when the player picks a level-up upgrade.

<details markdown="1">
<summary>Payload fields (LevelUpOptionEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `catDataPtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to leveling `CatData*` |
| `catId` *(optional)* | <span class="api-type">integer</span> | Save ID of the leveling cat |
| `catName` | <span class="api-type">string</span> | Display name of the leveling cat |
| `rerolls` *(optional)* | <span class="api-type">integer</span> | Remaining level-up rerolls |
| `optionKind` *(optional)* | <span class="api-type">integer</span> | Selected option type enum |
| `optionId` *(optional)* | <span class="api-type">string</span> | Selected ability/passive/stat option GON ID |
| `optionInt` *(optional)* | <span class="api-type">integer</span> | Numeric value associated with the selected option |

</details>

</div>

### worldEvent.setupOptions {: .api-event-heading #event-worldevent-setupoptions }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-prefix">prefix</span><span class="badge badge-postfix">postfix</span><span class="badge badge-cancel">cancellable</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-worldeventsetupoptionsevent">WorldEventSetupOptionsEvent</a></span></div></div>
<div class="api-body" markdown="1">

Fires when a world event builds its choice list; postfix exposes populated `ctx.options[]`.

<details markdown="1">
<summary>Payload fields (WorldEventSetupOptionsEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `worldEventPtr` | <span class="api-type">string</span> | Hex pointer to `WorldEvent*` |
| `eventId` | <span class="api-type">string</span> | Event GON ID |
| `options` *(optional)* | <span class="api-type">table[]</span> | Postfix array of event choice rows |
| `optionCount` *(optional)* | <span class="api-type">integer</span> | Postfix option count |

</details>

</div>

### worldEvent.doResult {: .api-event-heading #event-worldevent-doresult }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-prefix">prefix</span><span class="badge badge-postfix">postfix</span><span class="badge badge-cancel">cancellable</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-worldeventchoiceevent">WorldEventChoiceEvent</a></span></div></div>
<div class="api-body" markdown="1">

Fires when executing a world event outcome.

<details markdown="1">
<summary>Payload fields (WorldEventChoiceEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `eventId` *(optional)* | <span class="api-type">string</span> | World event GON identifier |
| `eventName` *(optional)* | <span class="api-type">string</span> | World event display name |
| `resultName` *(optional)* | <span class="api-type">string</span> | Selected event outcome GON key |
| `choiceKey` *(optional)* | <span class="api-type">string</span> | Choice branch key |
| `optionIndex` *(optional)* | <span class="api-type">integer</span> | 0-based index of the selected choice |

</details>

</div>

### worldEvent.chooseOption {: .api-event-heading #event-worldevent-chooseoption }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-prefix">prefix</span><span class="badge badge-postfix">postfix</span><span class="badge badge-cancel">cancellable</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-worldeventchoiceevent">WorldEventChoiceEvent</a></span></div></div>
<div class="api-body" markdown="1">

Alias hook for world event option selection.

<details markdown="1">
<summary>Payload fields (WorldEventChoiceEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `eventId` *(optional)* | <span class="api-type">string</span> | World event GON identifier |
| `eventName` *(optional)* | <span class="api-type">string</span> | World event display name |
| `resultName` *(optional)* | <span class="api-type">string</span> | Selected event outcome GON key |
| `choiceKey` *(optional)* | <span class="api-type">string</span> | Choice branch key |
| `optionIndex` *(optional)* | <span class="api-type">integer</span> | 0-based index of the selected choice |

</details>

</div>

### inventory.itemAdded {: .api-event-heading #event-inventory-itemadded }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-prefix">prefix</span><span class="badge badge-postfix">postfix</span><span class="badge badge-cancel">cancellable</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-inventoryitemaddedevent">InventoryItemAddedEvent</a></span></div></div>
<div class="api-body" markdown="1">

Fires when an item enters inventory or equips onto a cat.

<details markdown="1">
<summary>Payload fields (InventoryItemAddedEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `inventoryPtr` | <span class="api-type">string</span> | Hex pointer to `Inventory*` |
| `equipmentPtr` | <span class="api-type">string</span> | Hex pointer to inserted `Equipment*` |
| `itemId` | <span class="api-type">string</span> | Inserted item GON identifier |
| `location` | <span class="api-type">integer</span> | Target inventory container/location enum |
| `catId` | <span class="api-type">integer</span> | Target cat ID if equipped directly (`0` if stashed) |

</details>

</div>

### save.beforeSave {: .api-event-heading #event-save-beforesave }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-prefix">prefix</span><span class="badge badge-cancel">cancellable</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-savelifecycleevent">SaveLifecycleEvent</a></span></div></div>
<div class="api-body" markdown="1">

Fires before campaign data commits to the `.sav` file.

<details markdown="1">
<summary>Payload fields (SaveLifecycleEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `savePtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to `MewSaveFile*` |
| `savePath` *(optional)* | <span class="api-type">string</span> | Absolute path or filename of the `.sav` SQLite database |
| `day` *(optional)* | <span class="api-type">integer</span> | Current campaign day at save/load time |

</details>

</div>

### save.afterSave {: .api-event-heading #event-save-aftersave }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-postfix">postfix</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-savelifecycleevent">SaveLifecycleEvent</a></span></div></div>
<div class="api-body" markdown="1">

Fires immediately after campaign data commits cleanly.

<details markdown="1">
<summary>Payload fields (SaveLifecycleEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `savePtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to `MewSaveFile*` |
| `savePath` *(optional)* | <span class="api-type">string</span> | Absolute path or filename of the `.sav` SQLite database |
| `day` *(optional)* | <span class="api-type">integer</span> | Current campaign day at save/load time |

</details>

</div>

### save.afterLoad {: .api-event-heading #event-save-afterload }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-postfix">postfix</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-savelifecycleevent">SaveLifecycleEvent</a></span></div></div>
<div class="api-body" markdown="1">

Fires after a campaign `.sav` file finishes loading.

<details markdown="1">
<summary>Payload fields (SaveLifecycleEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `savePtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to `MewSaveFile*` |
| `savePath` *(optional)* | <span class="api-type">string</span> | Absolute path or filename of the `.sav` SQLite database |
| `day` *(optional)* | <span class="api-type">integer</span> | Current campaign day at save/load time |

</details>

</div>

## House, Cattery & Breeding {: #cat-house }

Hooks fired at the start and end of House days, when advancing days, when clicking the House Gauntlet button, and during cat mutations.

<div class="api-jump-list"><a href="#event-house-beginday">house.beginDay</a><a href="#event-house-endday">house.endDay</a><a href="#event-house-passday">house.passDay</a><a href="#event-house-gauntletbuttonclicked">house.gauntletButtonClicked</a><a href="#event-cat-mutate">cat.mutate</a></div>

```lua
mod.postfix("house.beginDay", function(ctx)
    mod.log("Started House Day " .. tostring(ctx.day))
end)
```

### house.beginDay {: .api-event-heading #event-house-beginday }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-prefix">prefix</span><span class="badge badge-postfix">postfix</span><span class="badge badge-cancel">cancellable</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-housedayevent">HouseDayEvent</a></span></div></div>
<div class="api-body" markdown="1">

Fires at the start of each House morning.

<details markdown="1">
<summary>Payload fields (HouseDayEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `housePtr` | <span class="api-type">string</span> | Hex pointer to `House*` |
| `day` | <span class="api-type">integer</span> | Current campaign day |

</details>

</div>

### house.endDay {: .api-event-heading #event-house-endday }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-prefix">prefix</span><span class="badge badge-postfix">postfix</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-housedayevent">HouseDayEvent</a></span></div></div>
<div class="api-body" markdown="1">

Fires as the House day concludes.

<details markdown="1">
<summary>Payload fields (HouseDayEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `housePtr` | <span class="api-type">string</span> | Hex pointer to `House*` |
| `day` | <span class="api-type">integer</span> | Current campaign day |

</details>

</div>

### house.passDay {: .api-event-heading #event-house-passday }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-prefix">prefix</span><span class="badge badge-postfix">postfix</span><span class="badge badge-cancel">cancellable</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-housepassdayevent">HousePassDayEvent</a></span></div></div>
<div class="api-body" markdown="1">

Fires when advancing to the next campaign day from the House.

<details markdown="1">
<summary>Payload fields (HousePassDayEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `housePtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to live `House*` |
| `day` *(optional)* | <span class="api-type">integer</span> | Current campaign day |
| `dayBefore` *(optional)* | <span class="api-type">integer</span> | Campaign day before passing day |
| `dayAfter` *(optional)* | <span class="api-type">integer</span> | Campaign day after passing day |

</details>

</div>

### house.gauntletButtonClicked {: .api-event-heading #event-house-gauntletbuttonclicked }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-postfix">postfix</span></div></div>
<div class="api-body" markdown="1">

Emitted when the player clicks the `GAUNTLET / MP` button in the House screen (`ctx.scene == "House"`).

</div>

### cat.mutate {: .api-event-heading #event-cat-mutate }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-prefix">prefix</span><span class="badge badge-postfix">postfix</span><span class="badge badge-cancel">cancellable</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-catmutateevent">CatMutateEvent</a></span></div></div>
<div class="api-body" markdown="1">

Fires before and after a cat mutation is applied.

<details markdown="1">
<summary>Payload fields (CatMutateEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `catStatsPtr` | <span class="api-type">string</span> | Hex pointer to `CatStats*` |
| `arg1` | <span class="api-type">integer</span> | Native mutation parameter 1 (body slot / category) |
| `arg2` | <span class="api-type">integer</span> | Native mutation parameter 2 (mutation index / seed) |
| `arg3` | <span class="api-type">integer</span> | Native mutation parameter 3 (tier / delta) |
| `arg4` | <span class="api-type">integer</span> | Native mutation parameter 4 (flags / extra context) |
| `flag` | <span class="api-type">boolean</span> | Native mutation boolean flag |

</details>

</div>

## UI, Localization, Audio & Popups {: #cat-ui-audio }

Hooks fired on scene transitions, tooltip layout, toast notifications, language switches, radio track skips, SFX playback, and native popups.

<div class="api-jump-list"><a href="#event-ui-scenechanged">ui.sceneChanged</a><a href="#event-ui-tooltip">ui.tooltip</a><a href="#event-ui-toast">ui.toast</a><a href="#event-text-languagechanged">text.languageChanged</a><a href="#event-audio-nextsong">audio.nextSong</a><a href="#event-audio-playsfx">audio.playSfx</a><a href="#event-popup-show">popup.show</a></div>

```lua
mod.postfix("ui.sceneChanged", function(ctx)
    mod.log("Scene changed: " .. tostring(ctx.prevSceneName) .. " -> " .. tostring(ctx.sceneName))
end)
```

### ui.sceneChanged {: .api-event-heading #event-ui-scenechanged }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-prefix">prefix</span><span class="badge badge-postfix">postfix</span><span class="badge badge-cancel">cancellable</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-uiscenechangedevent">UiSceneChangedEvent</a></span></div></div>
<div class="api-body" markdown="1">

Fires whenever the active foreground scene changes (`House`, `Battle`, `Map`, etc.).

<details markdown="1">
<summary>Payload fields (UiSceneChangedEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `sceneName` | <span class="api-type">string</span> | New engine Scene name ("House", "Battle", "Map", etc.) |
| `scenePtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to newly added Scene* |
| `prevSceneName` *(optional)* | <span class="api-type">string</span> | Previous foreground Scene name before transition |

</details>

</div>

### ui.tooltip {: .api-event-heading #event-ui-tooltip }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-prefix">prefix</span><span class="badge badge-postfix">postfix</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-uitooltipevent">UiTooltipEvent</a></span></div></div>
<div class="api-body" markdown="1">

Fires when a native tooltip box lays out.

<details markdown="1">
<summary>Payload fields (UiTooltipEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `tooltipBoxPtr` | <span class="api-type">string</span> | Hex pointer to native tooltip box object |
| `scene` | <span class="api-type">string</span> | Active foreground scene name when tooltip rendered |

</details>

</div>

### ui.toast {: .api-event-heading #event-ui-toast }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-custom">custom</span></div></div>
<div class="api-body" markdown="1">

Emitted whenever `mew.ui.toast` displays a timed notification banner.

</div>

### text.languageChanged {: .api-event-heading #event-text-languagechanged }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-prefix">prefix</span><span class="badge badge-postfix">postfix</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-textlanguagechangedevent">TextLanguageChangedEvent</a></span></div></div>
<div class="api-body" markdown="1">

Fires when the active localization language changes.

<details markdown="1">
<summary>Payload fields (TextLanguageChangedEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `language` | <span class="api-type">string</span> | Active language code (for example `"en"`) |
| `reload` | <span class="api-type">boolean</span> | True when strings database performed a full reload |

</details>

</div>

### audio.nextSong {: .api-event-heading #event-audio-nextsong }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-prefix">prefix</span><span class="badge badge-postfix">postfix</span><span class="badge badge-cancel">cancellable</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-audionextsongevent">AudioNextSongEvent</a></span></div></div>
<div class="api-body" markdown="1">

Fires when the in-game radio advances to the next track.

<details markdown="1">
<summary>Payload fields (AudioNextSongEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `mewsicPtr` | <span class="api-type">string</span> | Hex pointer to `MewsicController*` |
| `fadeSeconds` | <span class="api-type">number</span> | Crossfade duration in seconds |

</details>

</div>

### audio.playSfx {: .api-event-heading #event-audio-playsfx }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-custom">custom</span></div></div>
<div class="api-body" markdown="1">

Emitted when `mew.audio.playSfx` is invoked (`ctx = { name }`).

</div>

### popup.show {: .api-event-heading #event-popup-show }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-prefix">prefix</span><span class="badge badge-postfix">postfix</span><span class="badge badge-cancel">cancellable</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-popupshowevent">PopupShowEvent</a></span></div></div>
<div class="api-body" markdown="1">

Fires when a native modal popup dialog displays.

<details markdown="1">
<summary>Payload fields (PopupShowEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `title` | <span class="api-type">string</span> | Native modal popup title text |
| `text` | <span class="api-type">string</span> | Native modal popup body text |

</details>

</div>

## Custom Classes & Compatibility {: #cat-classes }

Custom events emitted by `mew.classes` when Lua custom classes register or when a remote cat requires an uninstalled class.

<div class="api-jump-list"><a href="#event-classes-registered">classes.registered</a><a href="#event-classes-missingmoddetected">classes.missingModDetected</a></div>

```lua
mod.postfix("classes.missingModDetected", function(ctx)
    mew.ui.toast("Missing custom class for remote cat: " .. tostring(ctx.collar or "unknown"))
end)
```

### classes.registered {: .api-event-heading #event-classes-registered }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-custom">custom</span></div></div>
<div class="api-body" markdown="1">

Emitted after `mew.classes.register` updates the registry (`ctx = { id, contentHash }`).

</div>

### classes.missingModDetected {: .api-event-heading #event-classes-missingmoddetected }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-custom">custom</span></div></div>
<div class="api-body" markdown="1">

Emitted when `mew.classes.validateCat` or pre-spawn checks detect a remote cat using an uninstalled custom class.

</div>

## Multiplayer, VS Arena & Network {: #cat-multiplayer }

Hooks covering VS Arena match lifecycles, F9 VS Lobby launches, framed TCP/WebSocket messages, and Steam P2P packets.

<div class="api-jump-list"><a href="#event-vs-matchstarted">vs.matchStarted</a><a href="#event-vs-matchended">vs.matchEnded</a><a href="#event-vs-lobby-launch">vs.lobby_launch</a><a href="#event-net-connected">net.connected</a><a href="#event-net-disconnected">net.disconnected</a><a href="#event-net-message">net.message</a><a href="#event-net-p2p">net.p2p</a></div>

```lua
mod.postfix("net.message", function(ctx)
    if ctx.type == "MY_MOD_PING" then
        mod.log("Ping from " .. tostring(ctx.remote) .. ": " .. tostring(ctx.payload))
    end
end)
```

### vs.matchStarted {: .api-event-heading #event-vs-matchstarted }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-postfix">postfix</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-vsmatchlifecycleevent">VsMatchLifecycleEvent</a></span></div></div>
<div class="api-body" markdown="1">

Emitted after `mew.vs.startMatch` finishes spawning both retired-cat squads.

<details markdown="1">
<summary>Payload fields (VsMatchLifecycleEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `mode` | <span class="api-type">string</span> | VS match mode (`"hotseat"`, `"online_host"`, `"online_client"`, `"tournament_ai"`) |
| `arenaPreset` *(optional)* | <span class="api-type">string</span> | Active symmetric arena preset ID |
| `p1Count` | <span class="api-type">integer</span> | Initial P1 squad count |
| `p2Count` | <span class="api-type">integer</span> | Initial P2 squad count |
| `p1Alive` | <span class="api-type">integer</span> | Surviving P1 cats |
| `p2Alive` | <span class="api-type">integer</span> | Surviving P2 cats |
| `winnerTeam` *(optional)* | <span class="api-type">integer</span> | `0`=ongoing, `1`=P1, `2`=P2, `3`=draw |
| `matchOver` *(optional)* | <span class="api-type">boolean</span> | True when match has finished |
| `winnerLabel` *(optional)* | <span class="api-type">string</span> | Display label of the winning team |
| `roundCount` *(optional)* | <span class="api-type">integer</span> | Number of completed rounds |
| `humanP2` *(optional)* | <span class="api-type">boolean</span> | True when P2 uses human `PlayerBrain` control |
| `tournamentAi` *(optional)* | <span class="api-type">boolean</span> | True when both squads use AI `GenericBrain` control |

</details>

</div>

### vs.matchEnded {: .api-event-heading #event-vs-matchended }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-postfix">postfix</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-vsmatchlifecycleevent">VsMatchLifecycleEvent</a></span></div></div>
<div class="api-body" markdown="1">

Emitted when one VS team reaches 0 alive cats and a winner (or draw) is determined.

<details markdown="1">
<summary>Payload fields (VsMatchLifecycleEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `mode` | <span class="api-type">string</span> | VS match mode (`"hotseat"`, `"online_host"`, `"online_client"`, `"tournament_ai"`) |
| `arenaPreset` *(optional)* | <span class="api-type">string</span> | Active symmetric arena preset ID |
| `p1Count` | <span class="api-type">integer</span> | Initial P1 squad count |
| `p2Count` | <span class="api-type">integer</span> | Initial P2 squad count |
| `p1Alive` | <span class="api-type">integer</span> | Surviving P1 cats |
| `p2Alive` | <span class="api-type">integer</span> | Surviving P2 cats |
| `winnerTeam` *(optional)* | <span class="api-type">integer</span> | `0`=ongoing, `1`=P1, `2`=P2, `3`=draw |
| `matchOver` *(optional)* | <span class="api-type">boolean</span> | True when match has finished |
| `winnerLabel` *(optional)* | <span class="api-type">string</span> | Display label of the winning team |
| `roundCount` *(optional)* | <span class="api-type">integer</span> | Number of completed rounds |
| `humanP2` *(optional)* | <span class="api-type">boolean</span> | True when P2 uses human `PlayerBrain` control |
| `tournamentAi` *(optional)* | <span class="api-type">boolean</span> | True when both squads use AI `GenericBrain` control |

</details>

</div>

### vs.lobby_launch {: .api-event-heading #event-vs-lobby-launch }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-prefix">prefix</span><span class="badge badge-postfix">postfix</span><span class="badge badge-cancel">cancellable</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-vslobbylaunchevent">VsLobbyLaunchEvent</a></span></div></div>
<div class="api-body" markdown="1">

Emitted when the player clicks Launch inside the F9 VS Lobby window.

<details markdown="1">
<summary>Payload fields (VsLobbyLaunchEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `mode` | <span class="api-type">string</span> | Selected lobby launch mode (`"hotseat"`, `"online_host"`, `"online_join"`, `"tournament_ai"`) |
| `roomCode` | <span class="api-type">string</span> | 4-character relay room code (empty in offline modes) |
| `seat` | <span class="api-type">integer</span> | Assigned local seat index (`1`..`4`) |
| `isHost` | <span class="api-type">boolean</span> | True when local player is the match host |
| `arena` | <span class="api-type">string</span> | Selected symmetric arena preset ID |
| `serverUrl` | <span class="api-type">string</span> | Configured matchmaker server URL |
| `p1` | <span class="api-type">number[]</span> | Selected P1 save cat IDs |
| `p2` | <span class="api-type">number[]</span> | Selected P2 save cat IDs |

</details>

</div>

### net.connected {: .api-event-heading #event-net-connected }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-custom">custom</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-netconnectionevent">NetConnectionEvent</a></span></div></div>
<div class="api-body" markdown="1">

Emitted when a TCP peer or WebSocket relay room connects.

<details markdown="1">
<summary>Payload fields (NetConnectionEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `kind` | <span class="api-type">"connected" &#124; "disconnected" &#124; string</span> | Connection lifecycle state (`"connected"` or `"disconnected"`) |
| `type` | <span class="api-type">string</span> | Wire message type (empty on lifecycle events) |
| `payload` | <span class="api-type">string</span> | Optional connection detail |
| `remote` | <span class="api-type">string</span> | Remote endpoint ("ip:port") |

</details>

</div>

### net.disconnected {: .api-event-heading #event-net-disconnected }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-custom">custom</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-netconnectionevent">NetConnectionEvent</a></span></div></div>
<div class="api-body" markdown="1">

Emitted when a TCP peer or WebSocket relay room disconnects.

<details markdown="1">
<summary>Payload fields (NetConnectionEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `kind` | <span class="api-type">"connected" &#124; "disconnected" &#124; string</span> | Connection lifecycle state (`"connected"` or `"disconnected"`) |
| `type` | <span class="api-type">string</span> | Wire message type (empty on lifecycle events) |
| `payload` | <span class="api-type">string</span> | Optional connection detail |
| `remote` | <span class="api-type">string</span> | Remote endpoint ("ip:port") |

</details>

</div>

### net.message {: .api-event-heading #event-net-message }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-prefix">prefix</span><span class="badge badge-postfix">postfix</span><span class="badge badge-cancel">cancellable</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-netmessageevent">NetMessageEvent</a></span></div></div>
<div class="api-body" markdown="1">

Emitted for every incoming framed TCP or WebSocket relay application message.

<details markdown="1">
<summary>Payload fields (NetMessageEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `kind` | <span class="api-type">"message" &#124; string</span> | Always `"message"` for framed network messages |
| `type` | <span class="api-type">string</span> | Application message type (for example, "VS_HELLO", "VS_ACTION") |
| `payload` | <span class="api-type">string</span> | UTF-8 framed payload |
| `remote` | <span class="api-type">string</span> | Sender endpoint ("ip:port") |
| `isBinary` *(optional)* | <span class="api-type">boolean</span> | True when delivered via typed binary framing |
| `rawHex` *(optional)* | <span class="api-type">string</span> | Uppercase hex of raw payload bytes |

</details>

</div>

### net.p2p {: .api-event-heading #event-net-p2p }
<div class="api-sig api-sig--event"><div class="api-badges" style="margin:0"><span class="badge badge-custom">custom</span></div><div class="api-sig-payload">Payload: <span class="api-type"><a href="#struct-netp2ppacketevent">NetP2pPacketEvent</a></span></div></div>
<div class="api-body" markdown="1">

Emitted when a Steamworks P2P or TCP fallback packet arrives via `mew.net.p2p`.

<details markdown="1">
<summary>Payload fields (NetP2pPacketEvent)</summary>

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `senderSteamId` | <span class="api-type">string</span> | Hex SteamID64 (`"0x..."`) |
| `remote` | <span class="api-type">string</span> | Sender endpoint (`"steam:0x..."` or `"tcp"`) |
| `channel` | <span class="api-type">integer</span> | Steam networking channel |
| `size` | <span class="api-type">integer</span> | Packet byte length |
| `payload` | <span class="api-type">string</span> | UTF-8 decoded packet text |
| `rawHex` | <span class="api-type">string</span> | Uppercase hex of raw packet bytes |

</details>

</div>

## Payload Structs

<div class="api-jump-list"><a href="#struct-hookeventbase">HookEventBase</a><a href="#struct-nextturnevent">NextTurnEvent</a><a href="#struct-beginturnevent">BeginTurnEvent</a><a href="#struct-endturnevent">EndTurnEvent</a><a href="#struct-abilitytriggerevent">AbilityTriggerEvent</a><a href="#struct-enqueueactionevent">EnqueueActionEvent</a><a href="#struct-requestactionevent">RequestActionEvent</a><a href="#struct-slotdynamicvalueevent">SlotDynamicValueEvent</a><a href="#struct-catspawnedevent">CatSpawnedEvent</a><a href="#struct-receivedamageevent">ReceiveDamageEvent</a><a href="#struct-applystatusevent">ApplyStatusEvent</a><a href="#struct-removestatusevent">RemoveStatusEvent</a><a href="#struct-characterdieevent">CharacterDieEvent</a><a href="#struct-corpsepopevent">CorpsePopEvent</a><a href="#struct-spawncharacterevent">SpawnCharacterEvent</a><a href="#struct-fightendevent">FightEndEvent</a><a href="#struct-vsmatchlifecycleevent">VsMatchLifecycleEvent</a><a href="#struct-vslobbylaunchevent">VsLobbyLaunchEvent</a><a href="#struct-netp2ppacketevent">NetP2pPacketEvent</a><a href="#struct-netconnectionevent">NetConnectionEvent</a><a href="#struct-netmessageevent">NetMessageEvent</a><a href="#struct-housepassdayevent">HousePassDayEvent</a><a href="#struct-adventureboxevent">AdventureBoxEvent</a><a href="#struct-mapenternodeevent">MapEnterNodeEvent</a><a href="#struct-shopbuyitemevent">ShopBuyItemEvent</a><a href="#struct-levelupoptionevent">LevelUpOptionEvent</a><a href="#struct-worldeventchoiceevent">WorldEventChoiceEvent</a><a href="#struct-savelifecycleevent">SaveLifecycleEvent</a><a href="#struct-uiscenechangedevent">UiSceneChangedEvent</a><a href="#struct-popupshowevent">PopupShowEvent</a><a href="#struct-spawndefevent">SpawnDefEvent</a><a href="#struct-combatmoveevent">CombatMoveEvent</a><a href="#struct-combatfacingchangedevent">CombatFacingChangedEvent</a><a href="#struct-combathealevent">CombatHealEvent</a><a href="#struct-levelupgenerateoptionsevent">LevelUpGenerateOptionsEvent</a><a href="#struct-worldeventsetupoptionsevent">WorldEventSetupOptionsEvent</a><a href="#struct-shopopenevent">ShopOpenEvent</a><a href="#struct-shopobtainitemevent">ShopObtainItemEvent</a><a href="#struct-housedayevent">HouseDayEvent</a><a href="#struct-catmutateevent">CatMutateEvent</a><a href="#struct-inventoryitemaddedevent">InventoryItemAddedEvent</a><a href="#struct-uitooltipevent">UiTooltipEvent</a><a href="#struct-textlanguagechangedevent">TextLanguageChangedEvent</a><a href="#struct-audionextsongevent">AudioNextSongEvent</a></div>

### HookEventBase {: .api-struct-heading #struct-hookeventbase }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `event` | <span class="api-type">string</span> | Event identifier |
| `phase` | <span class="api-type">"prefix" &#124; "postfix"</span> | Hook execution phase (`"prefix"` or `"postfix"`) |
| `canceled` | <span class="api-type">boolean</span> | Set true (or call ctx.cancel()) in a prefix hook to cancel |
| `cancel` | <span class="api-type">fun()</span> | Marks ctx.canceled = true |

</div>

### NextTurnEvent {: .api-struct-heading #struct-nextturnevent }
<div class="api-body" markdown="1">

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `turnIndex` | <span class="api-type">integer</span> | Monotonic turn counter for the combat encounter |
| `turnControlPtr` | <span class="api-type">string</span> | Hex pointer to TurnControl* |
| `entityCount` | <span class="api-type">integer</span> | Cached entity count in TurnControl |
| `combatantCount` | <span class="api-type">integer</span> | Live real combatant count included in boardHash |
| `boardHash` | <span class="api-type">string</span> | 16-char uppercase FNV-1a hex board hash (zero heap pointers) |
| `rngHash` | <span class="api-type">string</span> | 16-char uppercase FNV-1a hex digest of combat RNG state |

</div>

### BeginTurnEvent {: .api-struct-heading #struct-beginturnevent }
<div class="api-body" markdown="1">

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `actor` | <span class="api-type">string</span> | Character display name |
| `isPlayer` | <span class="api-type">boolean</span> | True if player-controlled cat |
| `hp` | <span class="api-type">integer</span> | Current HP |
| `maxHp` | <span class="api-type">integer</span> | Maximum HP |
| `faction` | <span class="api-type">integer</span> | Faction ID (1=P1/allies, 2=P2/enemies) |
| `turnKind` | <span class="api-type">integer</span> | Engine BeginTurn kind parameter |
| `charPtr` | <span class="api-type">string</span> | Hex pointer to Character* |
| `rngHash` | <span class="api-type">string</span> | 16-char uppercase FNV-1a hex digest of combat RNG state |

</div>

### EndTurnEvent {: .api-struct-heading #struct-endturnevent }
<div class="api-body" markdown="1">

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `actor` | <span class="api-type">string</span> | Character display name |
| `isPlayer` | <span class="api-type">boolean</span> | True when ending turn belongs to a player-controlled cat |
| `faction` | <span class="api-type">integer</span> | Character combat faction ID (`1`=P1/allies, `2`=P2/enemies) |
| `charPtr` | <span class="api-type">string</span> | Hex pointer to Character* |

</div>

### AbilityTriggerEvent {: .api-struct-heading #struct-abilitytriggerevent }
<div class="api-body" markdown="1">

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `actor` | <span class="api-type">string</span> | Source character name |
| `kind` | <span class="api-type">integer</span> | TurnAction kind (2=Ability/Move, 3=EndTurn) |
| `tileX` | <span class="api-type">integer</span> | Mutable in prefix: target tile X |
| `tileY` | <span class="api-type">integer</span> | Mutable in prefix: target tile Y |
| `orientX` | <span class="api-type">integer</span> | Mutable in prefix: orientation X |
| `orientY` | <span class="api-type">integer</span> | Mutable in prefix: orientation Y |
| `noCost` | <span class="api-type">boolean</span> | Mutable in prefix: waive mana/move cost when true |
| `isChain` | <span class="api-type">boolean</span> | True for follow-up/chained triggers |
| `intentional` | <span class="api-type">boolean</span> | True when explicitly initiated by actor decision |
| `abilityPtr` | <span class="api-type">string</span> | Hex pointer to Ability* |
| `actionPtr` | <span class="api-type">string</span> | Hex pointer to native TurnAction |
| `sourcePtr` | <span class="api-type">string</span> | Hex pointer to source Character* |

</div>

### EnqueueActionEvent {: .api-struct-heading #struct-enqueueactionevent }
<div class="api-body" markdown="1">

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `actor` | <span class="api-type">string</span> | Source character name |
| `kind` | <span class="api-type">integer</span> | TurnAction kind (> 1; 2=Ability/Move, 3=EndTurn) |
| `tileX` | <span class="api-type">integer</span> | Mutable in prefix: target tile X |
| `tileY` | <span class="api-type">integer</span> | Mutable in prefix: target tile Y |
| `orientX` | <span class="api-type">integer</span> | Mutable in prefix: orientation X |
| `orientY` | <span class="api-type">integer</span> | Mutable in prefix: orientation Y |
| `noCost` | <span class="api-type">boolean</span> | Mutable in prefix: waive mana/move cost when true |
| `isChain` | <span class="api-type">boolean</span> | True for follow-up/chained triggers |
| `intentional` | <span class="api-type">boolean</span> | True when explicitly initiated by actor decision |
| `abilityPtr` | <span class="api-type">string</span> | Hex pointer to Ability* |
| `actionPtr` | <span class="api-type">string</span> | Hex pointer to TurnAction* |
| `sourcePtr` | <span class="api-type">string</span> | Hex pointer to source Character* |

</div>

### RequestActionEvent {: .api-struct-heading #struct-requestactionevent }
<div class="api-body" markdown="1">

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `actor` | <span class="api-type">string</span> | Controlled character name |
| `charPtr` | <span class="api-type">string</span> | Hex pointer to Character* |
| `brainPtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to PlayerBrain* (prefix) |
| `faction` *(optional)* | <span class="api-type">integer</span> | Character faction |
| `kind` *(optional)* | <span class="api-type">integer</span> | Decided TurnAction kind (> 1 in postfix) |
| `tileX` *(optional)* | <span class="api-type">integer</span> | Decided target tile X (postfix) |
| `tileY` *(optional)* | <span class="api-type">integer</span> | Decided target tile Y (postfix) |
| `orientX` *(optional)* | <span class="api-type">integer</span> | Decided orientation X (postfix) |
| `orientY` *(optional)* | <span class="api-type">integer</span> | Decided orientation Y (postfix) |
| `facingX` *(optional)* | <span class="api-type">integer</span> | Character facing X at decision time (postfix) |
| `facingY` *(optional)* | <span class="api-type">integer</span> | Character facing Y at decision time (postfix) |
| `abilityPtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to Ability* (postfix) |
| `abilityGonName` *(optional)* | <span class="api-type">string</span> | Resolved ability GON name when available |
| `noCost` *(optional)* | <span class="api-type">boolean</span> | (postfix) |
| `rngHash` *(optional)* | <span class="api-type">string</span> | Combat RNG hash after decision (postfix) |

</div>

### SlotDynamicValueEvent {: .api-struct-heading #struct-slotdynamicvalueevent }
<div class="api-body" markdown="1">

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `abilityPtr` | <span class="api-type">string</span> | Hex pointer to Ability* |
| `rngIsolated` | <span class="api-type">boolean</span> | True when combat RNG guard snapshotted state |
| `callCount` | <span class="api-type">integer</span> | Total dynamic tooltip evaluation count |
| `rngRestored` *(optional)* | <span class="api-type">boolean</span> | True in postfix if mutated RNG state was restored |

</div>

### CatSpawnedEvent {: .api-struct-heading #struct-catspawnedevent }
<div class="api-body" markdown="1">

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `ok` | <span class="api-type">boolean</span> | True when clone spawned onto board |
| `catId` | <span class="api-type">integer</span> | Source save cat ID |
| `ptr` | <span class="api-type">string</span> | Hex pointer to spawned Character* |
| `name` | <span class="api-type">string</span> | Spawned cat display name |
| `tileX` | <span class="api-type">integer</span> | Board tile X where cat spawned |
| `tileY` | <span class="api-type">integer</span> | Board tile Y where cat spawned |
| `faction` | <span class="api-type">integer</span> | Assigned combat faction ID (`1`=P1, `2`=P2) |
| `error` | <span class="api-type">string</span> | Error text when ok == false |

</div>

### ReceiveDamageEvent {: .api-struct-heading #struct-receivedamageevent }
<div class="api-body" markdown="1">

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `target` *(optional)* | <span class="api-type">string</span> | Target character name |
| `targetName` | <span class="api-type">string</span> | Target character name |
| `targetPtr` | <span class="api-type">string</span> | Hex pointer to target Character* |
| `attacker` *(optional)* | <span class="api-type">string</span> | Source character name |
| `sourceName` *(optional)* | <span class="api-type">string</span> | Source character name |
| `sourcePtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to source Character* ("0x0" if none) |
| `abilityPtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to source Ability* |
| `damage` | <span class="api-type">integer</span> | Mutable in prefix: incoming damage amount |
| `knockback` | <span class="api-type">integer</span> | Mutable in prefix: knockback distance |
| `damageType` *(optional)* | <span class="api-type">integer</span> | Engine damage type enum |
| `isDirect` *(optional)* | <span class="api-type">boolean</span> | True when damage is direct rather than status/DoT tick |
| `missed` *(optional)* | <span class="api-type">boolean</span> | Mutable in prefix: true if the attack missed |
| `blocked` | <span class="api-type">boolean</span> | Mutable in prefix: set true to block the hit |
| `crit` | <span class="api-type">boolean</span> | Mutable in prefix: critical hit flag |
| `backstab` | <span class="api-type">boolean</span> | Mutable in prefix: rear-arc backstab flag |
| `piercing` *(optional)* | <span class="api-type">boolean</span> | Mutable in prefix: true when damage ignores armor/shield |
| `cantMiss` | <span class="api-type">boolean</span> | Mutable in prefix: true when hit bypasses evasion |
| `nonLethal` *(optional)* | <span class="api-type">boolean</span> | Mutable in prefix: true when hit leaves target at 1 HP |
| `isPreview` *(optional)* | <span class="api-type">boolean</span> | True during AI speculative damage preview |
| `speculative` *(optional)* | <span class="api-type">boolean</span> | Alias of `isPreview` |
| `allowPreviewMutation` *(optional)* | <span class="api-type">boolean</span> | Set true in prefix to write mutations into AI preview evaluations |
| `elements` *(optional)* | <span class="api-type">number &#124; integer[]</span> | Element bitmask |
| `elementsHex` *(optional)* | <span class="api-type">string</span> | Hex 64-bit element bitmask |
| `damageInstancePtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to native DamageInstance* |

</div>

### ApplyStatusEvent {: .api-struct-heading #struct-applystatusevent }
<div class="api-body" markdown="1">

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `statusName` | <span class="api-type">string</span> | GON/engine status identifier (for example, "Poison", "Burn", "Stun") |
| `target` *(optional)* | <span class="api-type">string</span> | Recipient character name |
| `targetName` | <span class="api-type">string</span> | Recipient character name |
| `targetPtr` | <span class="api-type">string</span> | Hex pointer to recipient Character* |
| `stacks` | <span class="api-type">integer</span> | Mutable in prefix: status stack delta |
| `source` *(optional)* | <span class="api-type">string</span> | Optional applier character name |
| `sourceName` *(optional)* | <span class="api-type">string</span> | Optional applier character name |
| `sourcePtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to applier Character* |
| `gonDataPtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to optional GonObject* status params |
| `damageInstancePtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to associated DamageInstance* |
| `resultStatusPtr` *(optional)* | <span class="api-type">string</span> | Postfix hex pointer to created/updated Status* |

</div>

### RemoveStatusEvent {: .api-struct-heading #struct-removestatusevent }
<div class="api-body" markdown="1">

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `statusPtr` | <span class="api-type">string</span> | Hex pointer to Status* |
| `statusName` | <span class="api-type">string</span> | Status identifier being reduced/cleared |
| `target` *(optional)* | <span class="api-type">string</span> | Target character name |
| `targetName` | <span class="api-type">string</span> | Target character name |
| `targetPtr` | <span class="api-type">string</span> | Hex pointer to target Character* |
| `stacks` | <span class="api-type">integer</span> | Mutable in prefix: stack count to remove |
| `removeIfZero` *(optional)* | <span class="api-type">boolean</span> | Mutable in prefix |
| `currentStacks` *(optional)* | <span class="api-type">integer</span> | Current stack count before removal |

</div>

### CharacterDieEvent {: .api-struct-heading #struct-characterdieevent }
<div class="api-body" markdown="1">

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `actor` | <span class="api-type">string</span> | Slain character name |
| `name` *(optional)* | <span class="api-type">string</span> | Alias of `actor` |
| `charPtr` | <span class="api-type">string</span> | Hex pointer to slain Character* |
| `killer` *(optional)* | <span class="api-type">string</span> | Attacker character name if killed by a character |
| `killerName` *(optional)* | <span class="api-type">string</span> | Alias of `killer` |
| `killerPtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to killer Character* |
| `faction` | <span class="api-type">integer</span> | Slain character faction |
| `isPlayer` | <span class="api-type">boolean</span> | True if player-side cat |
| `fromDamage` *(optional)* | <span class="api-type">boolean</span> | True when death resulted from incoming damage |
| `reviveHp` *(optional)* | <span class="api-type">integer</span> | Set >= 1 when canceling death in prefix |
| `tileX` *(optional)* | <span class="api-type">integer</span> | Tile X at death |
| `tileY` *(optional)* | <span class="api-type">integer</span> | Tile Y at death |

</div>

### CorpsePopEvent {: .api-struct-heading #struct-corpsepopevent }
<div class="api-body" markdown="1">

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `actor` | <span class="api-type">string</span> | Corpse character name |
| `name` *(optional)* | <span class="api-type">string</span> | Alias of `actor` |
| `charPtr` | <span class="api-type">string</span> | Hex pointer to Character* |
| `playEffects` *(optional)* | <span class="api-type">boolean</span> | Mutable in prefix |
| `tileX` *(optional)* | <span class="api-type">integer</span> | Corpse tile X coordinate |
| `tileY` *(optional)* | <span class="api-type">integer</span> | Corpse tile Y coordinate |

</div>

### SpawnCharacterEvent {: .api-struct-heading #struct-spawncharacterevent }
<div class="api-body" markdown="1">

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `spawnerPtr` | <span class="api-type">string</span> | Hex pointer to summoner/spawner Character* |
| `spawnerName` | <span class="api-type">string</span> | Summoner or spawner display name |
| `spawnedPtr` | <span class="api-type">string</span> | Hex pointer to newly spawned Character* |
| `spawnedName` | <span class="api-type">string</span> | Newly spawned character display name |
| `abilityPtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to spawning Ability* |
| `actor` *(optional)* | <span class="api-type">string</span> | Alias of `spawnedName` |
| `charPtr` *(optional)* | <span class="api-type">string</span> | Alias of `spawnedPtr` |

</div>

### FightEndEvent {: .api-struct-heading #struct-fightendevent }
<div class="api-body" markdown="1">

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `levelPtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to Level* |
| `won` *(optional)* | <span class="api-type">boolean</span> | Alias of `victory` |
| `victory` | <span class="api-type">boolean</span> | True when player/local side won |
| `winningFaction` | <span class="api-type">integer</span> | Winning faction ID (1, 2, or 0) |
| `turnCount` *(optional)* | <span class="api-type">integer</span> | Total combat turns elapsed |
| `boardHash` *(optional)* | <span class="api-type">string</span> | Final 16-char FNV-1a board hash |
| `rngHash` *(optional)* | <span class="api-type">string</span> | Final 16-char combat RNG hash |

</div>

### VsMatchLifecycleEvent {: .api-struct-heading #struct-vsmatchlifecycleevent }
<div class="api-body" markdown="1">

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `mode` | <span class="api-type">string</span> | VS match mode (`"hotseat"`, `"online_host"`, `"online_client"`, `"tournament_ai"`) |
| `arenaPreset` *(optional)* | <span class="api-type">string</span> | Active symmetric arena preset ID |
| `p1Count` | <span class="api-type">integer</span> | Initial P1 squad count |
| `p2Count` | <span class="api-type">integer</span> | Initial P2 squad count |
| `p1Alive` | <span class="api-type">integer</span> | Surviving P1 cats |
| `p2Alive` | <span class="api-type">integer</span> | Surviving P2 cats |
| `winnerTeam` *(optional)* | <span class="api-type">integer</span> | `0`=ongoing, `1`=P1, `2`=P2, `3`=draw |
| `matchOver` *(optional)* | <span class="api-type">boolean</span> | True when match has finished |
| `winnerLabel` *(optional)* | <span class="api-type">string</span> | Display label of the winning team |
| `roundCount` *(optional)* | <span class="api-type">integer</span> | Number of completed rounds |
| `humanP2` *(optional)* | <span class="api-type">boolean</span> | True when P2 uses human `PlayerBrain` control |
| `tournamentAi` *(optional)* | <span class="api-type">boolean</span> | True when both squads use AI `GenericBrain` control |

</div>

### VsLobbyLaunchEvent {: .api-struct-heading #struct-vslobbylaunchevent }
<div class="api-body" markdown="1">

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `mode` | <span class="api-type">string</span> | Selected lobby launch mode (`"hotseat"`, `"online_host"`, `"online_join"`, `"tournament_ai"`) |
| `roomCode` | <span class="api-type">string</span> | 4-character relay room code (empty in offline modes) |
| `seat` | <span class="api-type">integer</span> | Assigned local seat index (`1`..`4`) |
| `isHost` | <span class="api-type">boolean</span> | True when local player is the match host |
| `arena` | <span class="api-type">string</span> | Selected symmetric arena preset ID |
| `serverUrl` | <span class="api-type">string</span> | Configured matchmaker server URL |
| `p1` | <span class="api-type">number[]</span> | Selected P1 save cat IDs |
| `p2` | <span class="api-type">number[]</span> | Selected P2 save cat IDs |

</div>

### NetP2pPacketEvent {: .api-struct-heading #struct-netp2ppacketevent }
<div class="api-body" markdown="1">

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `senderSteamId` | <span class="api-type">string</span> | Hex SteamID64 (`"0x..."`) |
| `remote` | <span class="api-type">string</span> | Sender endpoint (`"steam:0x..."` or `"tcp"`) |
| `channel` | <span class="api-type">integer</span> | Steam networking channel |
| `size` | <span class="api-type">integer</span> | Packet byte length |
| `payload` | <span class="api-type">string</span> | UTF-8 decoded packet text |
| `rawHex` | <span class="api-type">string</span> | Uppercase hex of raw packet bytes |

</div>

### NetConnectionEvent {: .api-struct-heading #struct-netconnectionevent }
<div class="api-body" markdown="1">

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `kind` | <span class="api-type">"connected" &#124; "disconnected" &#124; string</span> | Connection lifecycle state (`"connected"` or `"disconnected"`) |
| `type` | <span class="api-type">string</span> | Wire message type (empty on lifecycle events) |
| `payload` | <span class="api-type">string</span> | Optional connection detail |
| `remote` | <span class="api-type">string</span> | Remote endpoint ("ip:port") |

</div>

### NetMessageEvent {: .api-struct-heading #struct-netmessageevent }
<div class="api-body" markdown="1">

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `kind` | <span class="api-type">"message" &#124; string</span> | Always `"message"` for framed network messages |
| `type` | <span class="api-type">string</span> | Application message type (for example, "VS_HELLO", "VS_ACTION") |
| `payload` | <span class="api-type">string</span> | UTF-8 framed payload |
| `remote` | <span class="api-type">string</span> | Sender endpoint ("ip:port") |
| `isBinary` *(optional)* | <span class="api-type">boolean</span> | True when delivered via typed binary framing |
| `rawHex` *(optional)* | <span class="api-type">string</span> | Uppercase hex of raw payload bytes |

</div>

### HousePassDayEvent {: .api-struct-heading #struct-housepassdayevent }
<div class="api-body" markdown="1">

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `housePtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to live `House*` |
| `day` *(optional)* | <span class="api-type">integer</span> | Current campaign day |
| `dayBefore` *(optional)* | <span class="api-type">integer</span> | Campaign day before passing day |
| `dayAfter` *(optional)* | <span class="api-type">integer</span> | Campaign day after passing day |

</div>

### AdventureBoxEvent {: .api-struct-heading #struct-adventureboxevent }
<div class="api-body" markdown="1">

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `boxPtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to `ButchBox*` |
| `catPtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to `CatData*` being placed |
| `catId` *(optional)* | <span class="api-type">integer</span> | Save cat ID being placed |
| `catName` *(optional)* | <span class="api-type">string</span> | Display name of the placed cat |
| `slotIndex` *(optional)* | <span class="api-type">integer</span> | Target adventure party slot index |
| `partyIds` *(optional)* | <span class="api-type">integer[]</span> | Save cat IDs in the departing adventure party |

</div>

### MapEnterNodeEvent {: .api-struct-heading #struct-mapenternodeevent }
<div class="api-body" markdown="1">

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `mapFile` *(optional)* | <span class="api-type">string</span> | Active map GON file path |
| `nodeGroup` *(optional)* | <span class="api-type">string</span> | Map node group identifier |
| `nodeName` *(optional)* | <span class="api-type">string</span> | Target map node name |
| `nodeIndex` *(optional)* | <span class="api-type">integer</span> | Map node index |
| `nodeType` *(optional)* | <span class="api-type">string</span> | Map node category/type string |
| `nodeId` *(optional)* | <span class="api-type">integer</span> | Numeric node identifier |
| `nodeKind` *(optional)* | <span class="api-type">string</span> | Engine node kind label |

</div>

### ShopBuyItemEvent {: .api-struct-heading #struct-shopbuyitemevent }
<div class="api-body" markdown="1">

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `isHouseShop` *(optional)* | <span class="api-type">boolean</span> | True when purchase happens inside the House shop |
| `itemType` *(optional)* | <span class="api-type">integer</span> | Engine shop item category ID |
| `itemIndex` *(optional)* | <span class="api-type">integer</span> | 0-based index of the purchased shop slot |
| `cost` | <span class="api-type">integer</span> | Mutable in prefix: purchase coin cost |
| `itemId` *(optional)* | <span class="api-type">string</span> | Purchased item GON identifier |
| `itemName` *(optional)* | <span class="api-type">string</span> | Purchased item display name |

</div>

### LevelUpOptionEvent {: .api-struct-heading #struct-levelupoptionevent }
<div class="api-body" markdown="1">

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `catDataPtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to leveling `CatData*` |
| `catId` *(optional)* | <span class="api-type">integer</span> | Save ID of the leveling cat |
| `catName` | <span class="api-type">string</span> | Display name of the leveling cat |
| `rerolls` *(optional)* | <span class="api-type">integer</span> | Remaining level-up rerolls |
| `optionKind` *(optional)* | <span class="api-type">integer</span> | Selected option type enum |
| `optionId` *(optional)* | <span class="api-type">string</span> | Selected ability/passive/stat option GON ID |
| `optionInt` *(optional)* | <span class="api-type">integer</span> | Numeric value associated with the selected option |

</div>

### WorldEventChoiceEvent {: .api-struct-heading #struct-worldeventchoiceevent }
<div class="api-body" markdown="1">

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `eventId` *(optional)* | <span class="api-type">string</span> | World event GON identifier |
| `eventName` *(optional)* | <span class="api-type">string</span> | World event display name |
| `resultName` *(optional)* | <span class="api-type">string</span> | Selected event outcome GON key |
| `choiceKey` *(optional)* | <span class="api-type">string</span> | Choice branch key |
| `optionIndex` *(optional)* | <span class="api-type">integer</span> | 0-based index of the selected choice |

</div>

### SaveLifecycleEvent {: .api-struct-heading #struct-savelifecycleevent }
<div class="api-body" markdown="1">

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `savePtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to `MewSaveFile*` |
| `savePath` *(optional)* | <span class="api-type">string</span> | Absolute path or filename of the `.sav` SQLite database |
| `day` *(optional)* | <span class="api-type">integer</span> | Current campaign day at save/load time |

</div>

### UiSceneChangedEvent {: .api-struct-heading #struct-uiscenechangedevent }
<div class="api-body" markdown="1">

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `sceneName` | <span class="api-type">string</span> | New engine Scene name ("House", "Battle", "Map", etc.) |
| `scenePtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to newly added Scene* |
| `prevSceneName` *(optional)* | <span class="api-type">string</span> | Previous foreground Scene name before transition |

</div>

### PopupShowEvent {: .api-struct-heading #struct-popupshowevent }
<div class="api-body" markdown="1">

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `title` | <span class="api-type">string</span> | Native modal popup title text |
| `text` | <span class="api-type">string</span> | Native modal popup body text |

</div>

### SpawnDefEvent {: .api-struct-heading #struct-spawndefevent }
<div class="api-body" markdown="1">

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `defName` | <span class="api-type">string</span> | Mutable in prefix: GON unit definition name to spawn (swap enemies/variants cleanly!) |
| `spawnDbPtr` | <span class="api-type">string</span> | Hex pointer to `SpawnDatabase*` |
| `scenePtr` | <span class="api-type">string</span> | Hex pointer to target `Scene*` |
| `spawnedPtr` | <span class="api-type">string</span> | Postfix hex pointer to newly created `Character*` |

</div>

### CombatMoveEvent {: .api-struct-heading #struct-combatmoveevent }
<div class="api-body" markdown="1">

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `tacticsObjPtr` | <span class="api-type">string</span> | Hex pointer to `TacticsObject*` |
| `charPtr` | <span class="api-type">string</span> | Hex pointer to `Character*` |
| `actor` | <span class="api-type">string</span> | Unit display name |
| `fromX` | <span class="api-type">integer</span> | Previous tile X |
| `fromY` | <span class="api-type">integer</span> | Previous tile Y |
| `toX` | <span class="api-type">integer</span> | Mutable in prefix: destination tile X |
| `toY` | <span class="api-type">integer</span> | Mutable in prefix: destination tile Y |
| `flagA` | <span class="api-type">boolean</span> | Internal engine movement flag A (teleport/force move) |
| `flagB` | <span class="api-type">boolean</span> | Internal engine movement flag B (suppress trigger/animation) |

</div>

### CombatFacingChangedEvent {: .api-struct-heading #struct-combatfacingchangedevent }
<div class="api-body" markdown="1">

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `charPtr` | <span class="api-type">string</span> | Hex pointer to `Character*` |
| `actor` | <span class="api-type">string</span> | Unit display name |
| `dirX` | <span class="api-type">integer</span> | Mutable in prefix: facing delta X |
| `dirY` | <span class="api-type">integer</span> | Mutable in prefix: facing delta Y |

</div>

### CombatHealEvent {: .api-struct-heading #struct-combathealevent }
<div class="api-body" markdown="1">

Extends <span class="api-type"><a href="#struct-receivedamageevent">ReceiveDamageEvent</a></span>.

| Field | Type | Description |
|---|---|---|
| `amount` | <span class="api-type">integer</span> | Positive healed HP amount |

</div>

### LevelUpGenerateOptionsEvent {: .api-struct-heading #struct-levelupgenerateoptionsevent }
<div class="api-body" markdown="1">

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `screenPtr` | <span class="api-type">string</span> | Hex pointer to `LevelUpScreen*` |
| `catDataPtr` | <span class="api-type">string</span> | Hex pointer to `CatData*` |
| `catName` | <span class="api-type">string</span> | Display name of the leveling cat |
| `isReroll` | <span class="api-type">boolean</span> | True when player triggered a reroll |
| `rerolls` | <span class="api-type">integer</span> | Mutable in prefix: available level-up rerolls counter |
| `options` *(optional)* | <span class="api-type">table[]</span> | Postfix array of generated level-up option rows |
| `optionCount` *(optional)* | <span class="api-type">integer</span> | Postfix option count |

</div>

### WorldEventSetupOptionsEvent {: .api-struct-heading #struct-worldeventsetupoptionsevent }
<div class="api-body" markdown="1">

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `worldEventPtr` | <span class="api-type">string</span> | Hex pointer to `WorldEvent*` |
| `eventId` | <span class="api-type">string</span> | Event GON ID |
| `options` *(optional)* | <span class="api-type">table[]</span> | Postfix array of event choice rows |
| `optionCount` *(optional)* | <span class="api-type">integer</span> | Postfix option count |

</div>

### ShopOpenEvent {: .api-struct-heading #struct-shopopenevent }
<div class="api-body" markdown="1">

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `shopPtr` | <span class="api-type">string</span> | Hex pointer to `Shop*` |
| `shopName` | <span class="api-type">string</span> | Shop identifier |
| `isHouseShop` | <span class="api-type">boolean</span> | True when opened in the House rather than during an adventure |
| `items` *(optional)* | <span class="api-type">table[]</span> | Postfix mutable array of `{ index, itemPtr, type, cost, stock, itemId }` |
| `itemCount` *(optional)* | <span class="api-type">integer</span> | Number of items stocked in the shop |

</div>

### ShopObtainItemEvent {: .api-struct-heading #struct-shopobtainitemevent }
<div class="api-body" markdown="1">

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `shopPtr` | <span class="api-type">string</span> | Hex pointer to `Shop*` |
| `shopItemPtr` | <span class="api-type">string</span> | Hex pointer to `ShopItem*` |
| `isHouseShop` | <span class="api-type">boolean</span> | True when item was obtained in the House shop |
| `itemType` | <span class="api-type">integer</span> | Engine shop item category ID |
| `cost` | <span class="api-type">integer</span> | Coin cost paid for the item |
| `itemId` | <span class="api-type">string</span> | Obtained item GON identifier |

</div>

### HouseDayEvent {: .api-struct-heading #struct-housedayevent }
<div class="api-body" markdown="1">

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `housePtr` | <span class="api-type">string</span> | Hex pointer to `House*` |
| `day` | <span class="api-type">integer</span> | Current campaign day |

</div>

### CatMutateEvent {: .api-struct-heading #struct-catmutateevent }
<div class="api-body" markdown="1">

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `catStatsPtr` | <span class="api-type">string</span> | Hex pointer to `CatStats*` |
| `arg1` | <span class="api-type">integer</span> | Native mutation parameter 1 (body slot / category) |
| `arg2` | <span class="api-type">integer</span> | Native mutation parameter 2 (mutation index / seed) |
| `arg3` | <span class="api-type">integer</span> | Native mutation parameter 3 (tier / delta) |
| `arg4` | <span class="api-type">integer</span> | Native mutation parameter 4 (flags / extra context) |
| `flag` | <span class="api-type">boolean</span> | Native mutation boolean flag |

</div>

### InventoryItemAddedEvent {: .api-struct-heading #struct-inventoryitemaddedevent }
<div class="api-body" markdown="1">

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `inventoryPtr` | <span class="api-type">string</span> | Hex pointer to `Inventory*` |
| `equipmentPtr` | <span class="api-type">string</span> | Hex pointer to inserted `Equipment*` |
| `itemId` | <span class="api-type">string</span> | Inserted item GON identifier |
| `location` | <span class="api-type">integer</span> | Target inventory container/location enum |
| `catId` | <span class="api-type">integer</span> | Target cat ID if equipped directly (`0` if stashed) |

</div>

### UiTooltipEvent {: .api-struct-heading #struct-uitooltipevent }
<div class="api-body" markdown="1">

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `tooltipBoxPtr` | <span class="api-type">string</span> | Hex pointer to native tooltip box object |
| `scene` | <span class="api-type">string</span> | Active foreground scene name when tooltip rendered |

</div>

### TextLanguageChangedEvent {: .api-struct-heading #struct-textlanguagechangedevent }
<div class="api-body" markdown="1">

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `language` | <span class="api-type">string</span> | Active language code (for example `"en"`) |
| `reload` | <span class="api-type">boolean</span> | True when strings database performed a full reload |

</div>

### AudioNextSongEvent {: .api-struct-heading #struct-audionextsongevent }
<div class="api-body" markdown="1">

Extends <span class="api-type"><a href="#struct-hookeventbase">HookEventBase</a></span>.

| Field | Type | Description |
|---|---|---|
| `mewsicPtr` | <span class="api-type">string</span> | Hex pointer to `MewsicController*` |
| `fadeSeconds` | <span class="api-type">number</span> | Crossfade duration in seconds |

</div>
