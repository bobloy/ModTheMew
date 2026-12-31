# Combat API

Inspect live combatants, modify HP, stats, resources, statuses, passives, and abilities, spawn units or hazards onto the battle grid, and adjust combat speed. See [Gameplay & Difficulty Reworks](../guides/gameplay_reworks.md) and [EventBus Hooks](events.md) for narrative examples.

## `mew.combat`: Live Units, Statuses, Passives, Abilities, Resources & Spawning {: #mew-combat }

Query active combatants and mutate live battle state. Functions taking `nameOrPtr` accept either a display name or a `"0x..."` hex pointer from EventBus payloads.

!!! note "Prefer Hex Pointers Inside Hooks"
    Always pass `ctx.charPtr`, `ctx.targetPtr`, or `ctx.spawnedPtr` instead of unit display names when multiple enemies share the same name (such as two `"Rat"` units).

```lua
-- Grant +2 Shield and 1 stack of Thorns to the active player cat on turn start
mod.postfix("combat.beginTurn", function(ctx)
    if not ctx.isPlayer or not ctx.charPtr or ctx.charPtr == "0x0" then return end
    mew.combat.setShield(ctx.charPtr, (mew.combat.shield(ctx.charPtr) or 0) + 2)
    mew.combat.applyStatus(ctx.charPtr, "Thorns", 1)
end)
```

<div class="api-jump-list"><a href="#mew-combat-all">all</a><a href="#mew-combat-count">count</a><a href="#mew-combat-players">players</a><a href="#mew-combat-enemies">enemies</a><a href="#mew-combat-get">get</a><a href="#mew-combat-inspect">inspect</a><a href="#mew-combat-activefighter">activeFighter</a><a href="#mew-combat-boardsize">boardSize</a><a href="#mew-combat-tile">tile</a><a href="#mew-combat-facing">facing</a><a href="#mew-combat-setfacing">setFacing</a><a href="#mew-combat-faction">faction</a><a href="#mew-combat-setfaction">setFaction</a><a href="#mew-combat-moveunit">moveUnit</a><a href="#mew-combat-recomputestats">recomputeStats</a><a href="#mew-combat-sethp">setHp</a><a href="#mew-combat-setmaxhp">setMaxHp</a><a href="#mew-combat-setstat">setStat</a><a href="#mew-combat-heal">heal</a><a href="#mew-combat-damage">damage</a><a href="#mew-combat-kill">kill</a><a href="#mew-combat-revive">revive</a><a href="#mew-combat-canspawn">canSpawn</a><a href="#mew-combat-spawnretiredcat">spawnRetiredCat</a><a href="#mew-combat-hookcounts">hookCounts</a><a href="#mew-combat-applystatus">applyStatus</a><a href="#mew-combat-removestatus">removeStatus</a><a href="#mew-combat-hasstatus">hasStatus</a><a href="#mew-combat-statusstacks">statusStacks</a><a href="#mew-combat-addpassive">addPassive</a><a href="#mew-combat-removepassive">removePassive</a><a href="#mew-combat-addglobalpassive">addGlobalPassive</a><a href="#mew-combat-addability">addAbility</a><a href="#mew-combat-hasability">hasAbility</a><a href="#mew-combat-abilities">abilities</a><a href="#mew-combat-mana">mana</a><a href="#mew-combat-setmana">setMana</a><a href="#mew-combat-maxmana">maxMana</a><a href="#mew-combat-setmaxmana">setMaxMana</a><a href="#mew-combat-shield">shield</a><a href="#mew-combat-setshield">setShield</a><a href="#mew-combat-divineshield">divineShield</a><a href="#mew-combat-setdivineshield">setDivineShield</a><a href="#mew-combat-movepoints">movePoints</a><a href="#mew-combat-setmovepoints">setMovePoints</a><a href="#mew-combat-actpoints">actPoints</a><a href="#mew-combat-setactpoints">setActPoints</a><a href="#mew-combat-spawnunit">spawnUnit</a><a href="#mew-combat-spawntile">spawnTile</a><a href="#mew-combat-unitat">unitAt</a><a href="#mew-combat-unitsinradius">unitsInRadius</a><a href="#mew-combat-combatspeed">combatSpeed</a><a href="#mew-combat-setcombatspeed">setCombatSpeed</a><a href="#mew-combat-passives">passives</a><a href="#mew-combat-auras">auras</a><a href="#mew-combat-statuses">statuses</a><a href="#mew-combat-round">round</a><a href="#mew-combat-isambush">isAmbush</a><a href="#mew-combat-spawnobject">spawnObject</a><a href="#mew-combat-destroyunit">destroyUnit</a><a href="#mew-combat-distance">distance</a><a href="#mew-combat-unitsinline">unitsInLine</a><a href="#mew-combat-emptytilesnear">emptyTilesNear</a><a href="#mew-combat-setcritchance">setCritChance</a><a href="#mew-combat-setinitiative">setInitiative</a><a href="#mew-combat-setbasemove">setBaseMove</a><a href="#mew-combat-setmanaregen">setManaRegen</a><a href="#mew-combat-sethpregen">setHpRegen</a><a href="#mew-combat-setelite">setElite</a><a href="#mew-combat-setchampion">setChampion</a></div>

### Queries & Deep Inspection

Read live combatants, board dimensions, round and ambush state, tile coordinates, facing vectors, spatial queries, and attached components.

#### all {: .api-func-heading #mew-combat-all }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">all</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewcombatfighter">MewCombatFighter</a>[]</span></div>
<div class="api-body" markdown="1">

Return a snapshot array of all live real combatants on the battle board (excluding static objects and map props).

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewcombatfighter">MewCombatFighter</a>[]</span> `fighters`: Ordered list of active combatants
</div>

</div>

#### count {: .api-func-heading #mew-combat-count }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">count</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Return the total number of live real combatants currently cached on the battle board.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `count`: Number of active combatants
</div>

</div>

#### players {: .api-func-heading #mew-combat-players }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">players</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewcombatfighter">MewCombatFighter</a>[]</span></div>
<div class="api-body" markdown="1">

Return a snapshot array of all player-controlled cats currently in combat.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewcombatfighter">MewCombatFighter</a>[]</span> `players`: Active player combatants
</div>

</div>

#### enemies {: .api-func-heading #mew-combat-enemies }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">enemies</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewcombatfighter">MewCombatFighter</a>[]</span></div>
<div class="api-body" markdown="1">

Return a snapshot array of all enemy units currently in combat.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewcombatfighter">MewCombatFighter</a>[]</span> `enemies`: Active enemy combatants
</div>

</div>

#### get {: .api-func-heading #mew-combat-get }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">get</span><span class="sig-punct">(</span><span class="sig-param">nameOrHexPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewcombatfighter">MewCombatFighter</a> | nil</span></div>
<div class="api-body" markdown="1">

Look up a single live combatant by display name or `"0x..."` native `Character*` hex pointer.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrHexPtr</span> <span class="api-type">string</span>: Character display name or `"0x..."` hex pointer

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewcombatfighter">MewCombatFighter</a> | nil</span> `fighter`: Fighter snapshot, or `nil` if not found
</div>

</div>

#### inspect {: .api-func-heading #mew-combat-inspect }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">inspect</span><span class="sig-punct">(</span><span class="sig-param">nameOrHexPtr?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewcharacterinspection">MewCharacterInspection</a> | nil</span></div>
<div class="api-body" markdown="1">

Inspect a combatant's full native state, pointers, attached brain type, CatData, abilities, statuses (`stacks`), passives, and Entity components. Defaults to the active turn-taker when `nameOrHexPtr` is omitted.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrHexPtr</span> <span class="api-type">string</span> *(optional)*: Optional character name or `"0x..."` hex pointer (defaults to active turn-taker)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewcharacterinspection">MewCharacterInspection</a> | nil</span> `inspection`: Full inspection table, or `nil` if unresolved
</div>

```lua
local info = mew.combat.inspect() -- defaults to active turn-taker
if info then
    mod.log(info.name .. " (" .. (info.className or "?") .. ") HP " .. info.hp .. "/" .. info.maxHp)
    for _, st in ipairs(info.statuses) do
        mod.log("  status: " .. st.typeName .. " x" .. tostring(st.stacks))
    end
end
```

</div>

#### activeFighter {: .api-func-heading #mew-combat-activefighter }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">activeFighter</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">string</span></div>
<div class="api-body" markdown="1">

Return the display name of the combatant currently taking their turn (or `""` outside combat).

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">string</span> `actorName`: Display name of the active fighter
</div>

</div>

#### round {: .api-func-heading #mew-combat-round }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">round</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Return the current combat round counter (`0` when outside active combat).

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `round`: Current combat round number
</div>

</div>

#### isAmbush {: .api-func-heading #mew-combat-isambush }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">isAmbush</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Return true when the current battle encounter is flagged as an ambush.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ambush`: True when the active encounter is an ambush
</div>

</div>

#### boardSize {: .api-func-heading #mew-combat-boardsize }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">boardSize</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewboardsize">MewBoardSize</a> | nil</span></div>
<div class="api-body" markdown="1">

Return the current tactical grid dimensions (`width`, `height`), or `nil` when no Battle board is active.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewboardsize">MewBoardSize</a> | nil</span> `size`: Active board grid dimensions
</div>

</div>

#### tile {: .api-func-heading #mew-combat-tile }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">tile</span><span class="sig-punct">(</span><span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewvec2i">MewVec2i</a> | nil</span></div>
<div class="api-body" markdown="1">

Return the current board tile `{ x, y }` occupied by `nameOrPtr`, or `nil` if off-board or unresolved.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewvec2i">MewVec2i</a> | nil</span> `pos`: Grid coordinates `{ x, y }`
</div>

</div>

#### facing {: .api-func-heading #mew-combat-facing }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">facing</span><span class="sig-punct">(</span><span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewvec2i">MewVec2i</a> | nil</span></div>
<div class="api-body" markdown="1">

Return the unit's current facing vector `{ x, y }` (each component `-1`, `0`, or `1`), or `nil` if unresolved.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewvec2i">MewVec2i</a> | nil</span> `dir`: Facing delta `{ x, y }`
</div>

</div>

#### faction {: .api-func-heading #mew-combat-faction }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">faction</span><span class="sig-punct">(</span><span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Return the unit's combat faction ID (`1`=allies/P1, `2`=enemies/P2, `-1` if unresolved).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `faction`: Combat faction ID
</div>

</div>

#### distance {: .api-func-heading #mew-combat-distance }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">distance</span><span class="sig-punct">(</span><span class="sig-param">x1</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">, </span><span class="sig-param">y1</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">, </span><span class="sig-param">x2</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">, </span><span class="sig-param">y2</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Compute Manhattan grid distance (`|x1 - x2| + |y1 - y2|`) between two tactical board tiles.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">x1</span> <span class="api-type">integer</span>: First tile X coordinate
- <span class="api-param-name">y1</span> <span class="api-type">integer</span>: First tile Y coordinate
- <span class="api-param-name">x2</span> <span class="api-type">integer</span>: Second tile X coordinate
- <span class="api-param-name">y2</span> <span class="api-type">integer</span>: Second tile Y coordinate

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `dist`: Manhattan distance in tiles
</div>

</div>

#### unitAt {: .api-func-heading #mew-combat-unitat }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">unitAt</span><span class="sig-punct">(</span><span class="sig-param">x</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">, </span><span class="sig-param">y</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewcombatfighter">MewCombatFighter</a> | nil</span></div>
<div class="api-body" markdown="1">

Return the fighter currently occupying tile `(x, y)` or `nil`.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">x</span> <span class="api-type">integer</span>: Board tile X coordinate
- <span class="api-param-name">y</span> <span class="api-type">integer</span>: Board tile Y coordinate

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewcombatfighter">MewCombatFighter</a> | nil</span> `fighter`: Occupying combatant, or `nil` if empty
</div>

</div>

#### unitsInRadius {: .api-func-heading #mew-combat-unitsinradius }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">unitsInRadius</span><span class="sig-punct">(</span><span class="sig-param">x</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">, </span><span class="sig-param">y</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">, </span><span class="sig-param">radius</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewcombatfighter">MewCombatFighter</a>[]</span></div>
<div class="api-body" markdown="1">

Return all fighters within Manhattan distance `radius` of `(x, y)`.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">x</span> <span class="api-type">integer</span>: Center tile X coordinate
- <span class="api-param-name">y</span> <span class="api-type">integer</span>: Center tile Y coordinate
- <span class="api-param-name">radius</span> <span class="api-type">integer</span>: Maximum Manhattan distance (`|dx| + |dy| <= radius`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewcombatfighter">MewCombatFighter</a>[]</span> `fighters`: Matching combatants within range
</div>

</div>

#### unitsInLine {: .api-func-heading #mew-combat-unitsinline }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.combat.</span><span class="sig-name">unitsInLine</span><span class="sig-punct">(</span><br>    <span class="sig-param">x</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">,</span><br>    <span class="sig-param">y</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">,</span><br>    <span class="sig-param">dx</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">,</span><br>    <span class="sig-param">dy</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">,</span><br>    <span class="sig-param">maxRange</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewcombatfighter">MewCombatFighter</a>[]</span></div>
<div class="api-body" markdown="1">

Return all combatants along a line ray starting from `(x, y)` stepping by `(dx, dy)` up to `maxRange` tiles.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">x</span> <span class="api-type">integer</span>: Ray origin tile X coordinate
- <span class="api-param-name">y</span> <span class="api-type">integer</span>: Ray origin tile Y coordinate
- <span class="api-param-name">dx</span> <span class="api-type">integer</span>: Step delta X per tile
- <span class="api-param-name">dy</span> <span class="api-type">integer</span>: Step delta Y per tile
- <span class="api-param-name">maxRange</span> <span class="api-type">integer</span>: Maximum number of steps along the ray (`0..64`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewcombatfighter">MewCombatFighter</a>[]</span> `fighters`: Combatants found in ray order
</div>

</div>

#### emptyTilesNear {: .api-func-heading #mew-combat-emptytilesnear }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">emptyTilesNear</span><span class="sig-punct">(</span><span class="sig-param">x</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">, </span><span class="sig-param">y</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">, </span><span class="sig-param">radius</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewvec2i">MewVec2i</a>[]</span></div>
<div class="api-body" markdown="1">

Return unoccupied board tiles within Manhattan distance `radius` of `(x, y)`, sorted closest-first.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">x</span> <span class="api-type">integer</span>: Center tile X coordinate
- <span class="api-param-name">y</span> <span class="api-type">integer</span>: Center tile Y coordinate
- <span class="api-param-name">radius</span> <span class="api-type">integer</span>: Maximum Manhattan distance (`0..32`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewvec2i">MewVec2i</a>[]</span> `tiles`: Unoccupied board tile coordinates
</div>

</div>

#### hookCounts {: .api-func-heading #mew-combat-hookcounts }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">hookCounts</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewcombathookcounts">MewCombatHookCounts</a></span></div>
<div class="api-body" markdown="1">

Return diagnostic invocation counters for core combat native hooks (`activeFighter`, `damage`, `statRecompute`, `turnStart`).

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewcombathookcounts">MewCombatHookCounts</a></span> `counts`: Native combat hook invocation counts
</div>

</div>

### HP, Stats & Resources

Read and write hit points, core attributes, derived combat stats, mana, shields, divine shields, movement points, action points, and elite/champion flags.

#### setHp {: .api-func-heading #mew-combat-sethp }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">setHp</span><span class="sig-punct">(</span><span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">value</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Directly set a combatant's current hit points in live memory.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer
- <span class="api-param-name">value</span> <span class="api-type">integer</span>: New current HP value

</div>

</div>

#### setMaxHp {: .api-func-heading #mew-combat-setmaxhp }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">setMaxHp</span><span class="sig-punct">(</span><span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">value</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Directly set a combatant's maximum hit points in live memory.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer
- <span class="api-param-name">value</span> <span class="api-type">integer</span>: New maximum HP value

</div>

</div>

#### setStat {: .api-func-heading #mew-combat-setstat }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.combat.</span><span class="sig-name">setStat</span><span class="sig-punct">(</span><br>    <span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">stat</span><span class="sig-punct">:</span> <span class="sig-type">"str" | "dex" | "con" | "int" | "spd" | "cha" | "lck" | string</span><span class="sig-punct">,</span><br>    <span class="sig-param">value</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Write one of a combatant's 7 core base stats (`str`, `dex`, `con`, `int`, `spd`, `cha`, `lck`). Call `mew.combat.recomputeStats` afterward if derived values need refreshing.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer
- <span class="api-param-name">stat</span> <span class="api-type">"str" | "dex" | "con" | "int" | "spd" | "cha" | "lck" | string</span>: Case-insensitive stat name
- <span class="api-param-name">value</span> <span class="api-type">integer</span>: New stat value

</div>

</div>

#### recomputeStats {: .api-func-heading #mew-combat-recomputestats }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">recomputeStats</span><span class="sig-punct">(</span><span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Force the engine to recompute a combatant's derived stats after writing base attributes or buffs.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer

</div>

</div>

#### heal {: .api-func-heading #mew-combat-heal }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">heal</span><span class="sig-punct">(</span><span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">amount</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Restore `amount` hit points to a live combatant (capped at `maxHp`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer
- <span class="api-param-name">amount</span> <span class="api-type">integer</span>: Hit points to restore

</div>

</div>

#### damage {: .api-func-heading #mew-combat-damage }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">damage</span><span class="sig-punct">(</span><span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">amount</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Subtract `amount` hit points from a live combatant directly via the combat proxy.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer
- <span class="api-param-name">amount</span> <span class="api-type">integer</span>: Damage amount to apply

</div>

</div>

#### kill {: .api-func-heading #mew-combat-kill }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">kill</span><span class="sig-punct">(</span><span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Immediately slay a live combatant on the battle board.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer

</div>

</div>

#### revive {: .api-func-heading #mew-combat-revive }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">revive</span><span class="sig-punct">(</span><span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">hp</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Revive a slain combatant on the battle board with `hp` hit points.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer
- <span class="api-param-name">hp</span> <span class="api-type">integer</span>: Hit points to revive with

</div>

</div>

#### mana {: .api-func-heading #mew-combat-mana }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">mana</span><span class="sig-punct">(</span><span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Read a combatant's current mana.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `mana`: Current mana points
</div>

</div>

#### setMana {: .api-func-heading #mew-combat-setmana }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">setMana</span><span class="sig-punct">(</span><span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">value</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Set a combatant's current mana.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer
- <span class="api-param-name">value</span> <span class="api-type">integer</span>: New mana value

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when written
</div>

</div>

#### maxMana {: .api-func-heading #mew-combat-maxmana }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">maxMana</span><span class="sig-punct">(</span><span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Read a combatant's maximum mana.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `maxMana`: Current maximum mana
</div>

</div>

#### setMaxMana {: .api-func-heading #mew-combat-setmaxmana }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">setMaxMana</span><span class="sig-punct">(</span><span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">value</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Set a combatant's maximum mana.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer
- <span class="api-param-name">value</span> <span class="api-type">integer</span>: New maximum mana value

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when written
</div>

</div>

#### shield {: .api-func-heading #mew-combat-shield }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">shield</span><span class="sig-punct">(</span><span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Read a combatant's current shield points.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `shield`: Current shield points
</div>

</div>

#### setShield {: .api-func-heading #mew-combat-setshield }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">setShield</span><span class="sig-punct">(</span><span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">value</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Set a combatant's current shield points.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer
- <span class="api-param-name">value</span> <span class="api-type">integer</span>: New shield value

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when written
</div>

</div>

#### divineShield {: .api-func-heading #mew-combat-divineshield }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">divineShield</span><span class="sig-punct">(</span><span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Read a combatant's current divine shield stack count.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `divineShield`: Current divine shield stacks
</div>

</div>

#### setDivineShield {: .api-func-heading #mew-combat-setdivineshield }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">setDivineShield</span><span class="sig-punct">(</span><span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">value</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Set a combatant's divine shield stack count.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer
- <span class="api-param-name">value</span> <span class="api-type">integer</span>: New divine shield stack count

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when written
</div>

</div>

#### movePoints {: .api-func-heading #mew-combat-movepoints }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">movePoints</span><span class="sig-punct">(</span><span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Read a combatant's remaining movement points for the current turn.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `movePoints`: Remaining movement points
</div>

</div>

#### setMovePoints {: .api-func-heading #mew-combat-setmovepoints }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">setMovePoints</span><span class="sig-punct">(</span><span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">value</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Set a combatant's remaining movement points for the current turn.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer
- <span class="api-param-name">value</span> <span class="api-type">integer</span>: New remaining movement points

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when written
</div>

</div>

#### actPoints {: .api-func-heading #mew-combat-actpoints }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">actPoints</span><span class="sig-punct">(</span><span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Read a combatant's remaining action points for the current turn.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `actPoints`: Remaining action points
</div>

</div>

#### setActPoints {: .api-func-heading #mew-combat-setactpoints }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">setActPoints</span><span class="sig-punct">(</span><span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">value</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Set a combatant's remaining action points for the current turn.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer
- <span class="api-param-name">value</span> <span class="api-type">integer</span>: New remaining action points

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when written
</div>

</div>

#### setCritChance {: .api-func-heading #mew-combat-setcritchance }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">setCritChance</span><span class="sig-punct">(</span><span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">value</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Set a combatant's base critical hit chance value.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer
- <span class="api-param-name">value</span> <span class="api-type">integer</span>: New base critical hit chance

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when written
</div>

</div>

#### setInitiative {: .api-func-heading #mew-combat-setinitiative }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">setInitiative</span><span class="sig-punct">(</span><span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">value</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Set a combatant's base turn-order initiative value.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer
- <span class="api-param-name">value</span> <span class="api-type">integer</span>: New initiative value

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when written
</div>

</div>

#### setBaseMove {: .api-func-heading #mew-combat-setbasemove }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">setBaseMove</span><span class="sig-punct">(</span><span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">value</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Set a combatant's base movement points per turn (`>= 0`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer
- <span class="api-param-name">value</span> <span class="api-type">integer</span>: New base movement value

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when written
</div>

</div>

#### setManaRegen {: .api-func-heading #mew-combat-setmanaregen }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">setManaRegen</span><span class="sig-punct">(</span><span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">value</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Set a combatant's per-turn mana regeneration value.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer
- <span class="api-param-name">value</span> <span class="api-type">integer</span>: New mana regeneration value

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when written
</div>

</div>

#### setHpRegen {: .api-func-heading #mew-combat-sethpregen }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">setHpRegen</span><span class="sig-punct">(</span><span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">value</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Set a combatant's per-turn hit point regeneration value.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer
- <span class="api-param-name">value</span> <span class="api-type">integer</span>: New HP regeneration value

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when written
</div>

</div>

#### setElite {: .api-func-heading #mew-combat-setelite }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">setElite</span><span class="sig-punct">(</span><span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">elite</span><span class="sig-punct">:</span> <span class="sig-type">boolean</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Toggle the Elite enemy flag on a live combatant.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer
- <span class="api-param-name">elite</span> <span class="api-type">boolean</span>: True to mark as Elite, false to clear

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when written
</div>

</div>

#### setChampion {: .api-func-heading #mew-combat-setchampion }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">setChampion</span><span class="sig-punct">(</span><span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">champion</span><span class="sig-punct">:</span> <span class="sig-type">boolean</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Toggle the Champion enemy flag on a live combatant.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer
- <span class="api-param-name">champion</span> <span class="api-type">boolean</span>: True to mark as Champion, false to clear

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when written
</div>

</div>

### Statuses, Passives & Auras

Inspect, apply, query, or remove battle status effects, per-unit passives, auras, and board-wide global passives.

#### passives {: .api-func-heading #mew-combat-passives }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">passives</span><span class="sig-punct">(</span><span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewpassiveinfo">MewPassiveInfo</a>[]</span></div>
<div class="api-body" markdown="1">

Return all active cached passive components attached to `nameOrPtr`.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewpassiveinfo">MewPassiveInfo</a>[]</span> `passives`: Active passives on this combatant
</div>

</div>

#### auras {: .api-func-heading #mew-combat-auras }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">auras</span><span class="sig-punct">(</span><span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewpassiveinfo">MewPassiveInfo</a>[]</span></div>
<div class="api-body" markdown="1">

Return all active cached aura passive components affecting `nameOrPtr`.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewpassiveinfo">MewPassiveInfo</a>[]</span> `auras`: Active auras on this combatant
</div>

</div>

#### statuses {: .api-func-heading #mew-combat-statuses }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">statuses</span><span class="sig-punct">(</span><span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewpassiveinfo">MewPassiveInfo</a>[]</span></div>
<div class="api-body" markdown="1">

Return all active non-deleted status effect components on `nameOrPtr`.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewpassiveinfo">MewPassiveInfo</a>[]</span> `statuses`: Active status effects on this combatant
</div>

</div>

#### applyStatus {: .api-func-heading #mew-combat-applystatus }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.combat.</span><span class="sig-name">applyStatus</span><span class="sig-punct">(</span><br>    <span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">statusName</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">stacks?</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">,</span><br>    <span class="sig-param">sourceChar?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean, string</span></div>
<div class="api-body" markdown="1">

Apply a battle status effect directly to a live combatant.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Target unit name or `"0x..."` pointer
- <span class="api-param-name">statusName</span> <span class="api-type">string</span>: Status GON name (for example `"Thorns"`, `"Poison"`, `"Burn"`, `"Stun"`)
- <span class="api-param-name">stacks</span> <span class="api-type">integer</span> *(optional)*: Default `1`
- <span class="api-param-name">sourceChar</span> <span class="api-type">string</span> *(optional)*: Optional source unit name or `"0x..."` pointer

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">boolean</span> `ok`
2. <span class="api-type">string</span> `statusPtrOrError`

</div>

```lua
mod.postfix("combat.spawnCharacter", function(ctx)
    if not ctx.spawnedPtr or ctx.spawnedPtr == "0x0" then return end
    local f = mew.combat.get(ctx.spawnedPtr)
    if f and f.isEnemy then
        mew.combat.applyStatus(ctx.spawnedPtr, "Thorns", 2)
    end
end)
```

</div>

#### removeStatus {: .api-func-heading #mew-combat-removestatus }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.combat.</span><span class="sig-name">removeStatus</span><span class="sig-punct">(</span><br>    <span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">statusName</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">stacks?</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">,</span><br>    <span class="sig-param">removeIfZero?</span><span class="sig-punct">:</span> <span class="sig-type">boolean</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean, string</span></div>
<div class="api-body" markdown="1">

Reduce stacks on or completely remove a status or passive from a live combatant.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Target unit name or `"0x..."` pointer
- <span class="api-param-name">statusName</span> <span class="api-type">string</span>: Status or passive name
- <span class="api-param-name">stacks</span> <span class="api-type">integer</span> *(optional)*: `0` removes the component entirely; `>0` removes N stacks
- <span class="api-param-name">removeIfZero</span> <span class="api-type">boolean</span> *(optional)*: Default `true`

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">boolean</span> `ok`
2. <span class="api-type">string</span> `errorOrEmpty`

</div>

</div>

#### hasStatus {: .api-func-heading #mew-combat-hasstatus }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">hasStatus</span><span class="sig-punct">(</span><span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">statusName</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Return true when the unit currently has at least 1 active stack of `statusName`.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer
- <span class="api-param-name">statusName</span> <span class="api-type">string</span>: Status GON name (for example `"Poison"`, `"Thorns"`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `active`: True when at least one stack is active
</div>

</div>

#### statusStacks {: .api-func-heading #mew-combat-statusstacks }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">statusStacks</span><span class="sig-punct">(</span><span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">statusName</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Return total active stack count of `statusName` on the unit (`0` if absent).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer
- <span class="api-param-name">statusName</span> <span class="api-type">string</span>: Status GON name

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `stacks`: Current stack count (`0` if absent)
</div>

</div>

#### addPassive {: .api-func-heading #mew-combat-addpassive }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.combat.</span><span class="sig-name">addPassive</span><span class="sig-punct">(</span><br>    <span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">passiveName</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">level?</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean, string</span></div>
<div class="api-body" markdown="1">

Attach a passive component directly to a live combatant.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer
- <span class="api-param-name">passiveName</span> <span class="api-type">string</span>: Passive GON name
- <span class="api-param-name">level</span> <span class="api-type">integer</span> *(optional)*: Passive tier/level (default `1`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">boolean</span> `ok`
2. <span class="api-type">string</span> `passivePtrOrError`

</div>

</div>

#### removePassive {: .api-func-heading #mew-combat-removepassive }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">removePassive</span><span class="sig-punct">(</span><span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">passiveName</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean, string</span></div>
<div class="api-body" markdown="1">

Remove an active passive component from a live combatant.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer
- <span class="api-param-name">passiveName</span> <span class="api-type">string</span>: Passive GON name to remove

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">boolean</span> `ok`
2. <span class="api-type">string</span> `errorOrEmpty`

</div>

</div>

#### addGlobalPassive {: .api-func-heading #mew-combat-addglobalpassive }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">addGlobalPassive</span><span class="sig-punct">(</span><span class="sig-param">passiveName</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">level?</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean, string</span></div>
<div class="api-body" markdown="1">

Attach a board-wide global passive to the active battle grid.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">passiveName</span> <span class="api-type">string</span>: Global passive GON name
- <span class="api-param-name">level</span> <span class="api-type">integer</span> *(optional)*: Passive tier/level (default `1`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">boolean</span> `ok`
2. <span class="api-type">string</span> `passivePtrOrError`

</div>

</div>

### Abilities

Grant new GON abilities at runtime and inspect abilities attached to any combatant.

#### addAbility {: .api-func-heading #mew-combat-addability }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.combat.</span><span class="sig-name">addAbility</span><span class="sig-punct">(</span><br>    <span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">abilityName</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">level?</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean, string</span></div>
<div class="api-body" markdown="1">

Grant a live ability to any combatant and refresh the player ability bar if applicable.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer
- <span class="api-param-name">abilityName</span> <span class="api-type">string</span>: Ability GON name
- <span class="api-param-name">level</span> <span class="api-type">integer</span> *(optional)*: Ability upgrade level (default `0`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">boolean</span> `ok`
2. <span class="api-type">string</span> `abilityPtrOrError`

</div>

</div>

#### hasAbility {: .api-func-heading #mew-combat-hasability }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">hasAbility</span><span class="sig-punct">(</span><span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">abilityName</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Return true when `abilityName` is attached to `nameOrPtr`.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer
- <span class="api-param-name">abilityName</span> <span class="api-type">string</span>: Ability GON name to check

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `hasAbility`: True if attached
</div>

</div>

#### abilities {: .api-func-heading #mew-combat-abilities }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">abilities</span><span class="sig-punct">(</span><span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">string[]</span></div>
<div class="api-body" markdown="1">

Return array of attached ability GON names on `nameOrPtr`.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">string[]</span> `abilityNames`: Attached ability GON names
</div>

</div>

### Spawning, Positioning & Factions

Spawn retired cats, GON units, combat objects, or tactical tiles onto the battle grid, remove units, and control placement, facing, and factions.

#### canSpawn {: .api-func-heading #mew-combat-canspawn }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">canSpawn</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean, string</span></div>
<div class="api-body" markdown="1">

Check whether all native spawner hooks and Battle board pointers are ready for `spawnRetiredCat`.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">boolean</span> `ready`: True when retired-cat spawning is ready
2. <span class="api-type">string</span> `missingKey`: Name of the missing resolver key when `ready` is `false` (empty on success)

</div>

</div>

#### spawnRetiredCat {: .api-func-heading #mew-combat-spawnretiredcat }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.combat.</span><span class="sig-name">spawnRetiredCat</span><span class="sig-punct">(</span><br>    <span class="sig-param">catId</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">,</span><br>    <span class="sig-param">tileX</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">,</span><br>    <span class="sig-param">tileY</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">,</span><br>    <span class="sig-param">faction?</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">,</span><br>    <span class="sig-param">faceX?</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">,</span><br>    <span class="sig-param">faceY?</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">,</span><br>    <span class="sig-param">immediate?</span><span class="sig-punct">:</span> <span class="sig-type">boolean</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean | <a href="#struct-mewimmediatespawnresult">MewImmediateSpawnResult</a></span></div>
<div class="api-body" markdown="1">

Clone and spawn a retired cat from the local `.sav` SQLite database onto tile `(tileX, tileY)`. Queues safely on the battle main thread by default (emitting `combat.catSpawned`); pass `immediate = true` only when already running inside a main-thread combat hook.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">catId</span> <span class="api-type">integer</span>: Save cat ID from `mew.cats.retired()` or `mew.cats.list()`
- <span class="api-param-name">tileX</span> <span class="api-type">integer</span>: Destination tile X coordinate
- <span class="api-param-name">tileY</span> <span class="api-type">integer</span>: Destination tile Y coordinate
- <span class="api-param-name">faction</span> <span class="api-type">integer</span> *(optional)*: Combat faction ID (`1`=P1/allies, `2`=P2/enemies; default `1`)
- <span class="api-param-name">faceX</span> <span class="api-type">integer</span> *(optional)*: Initial facing X delta (default `1`)
- <span class="api-param-name">faceY</span> <span class="api-type">integer</span> *(optional)*: Initial facing Y delta (default `0`)
- <span class="api-param-name">immediate</span> <span class="api-type">boolean</span> *(optional)*: Execute synchronously on current thread and return `MewImmediateSpawnResult` (default `false`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean | <a href="#struct-mewimmediatespawnresult">MewImmediateSpawnResult</a></span> `result`: `true` when queued asynchronously, or `MewImmediateSpawnResult` when `immediate` is `true`
</div>

!!! warning "Main-Thread Execution"
    Leave `immediate` unset (or `false`) when calling from hotkeys, timers, or background callbacks so the spawn queues safely on the battle main thread and emits [`combat.catSpawned`](events.md#event-combat-catspawned). Pass `immediate = true` only when already inside a synchronous combat hook.

</div>

#### spawnUnit {: .api-func-heading #mew-combat-spawnunit }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.combat.</span><span class="sig-name">spawnUnit</span><span class="sig-punct">(</span><br>    <span class="sig-param">defName</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">tileX</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">,</span><br>    <span class="sig-param">tileY</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">,</span><br>    <span class="sig-param">faction?</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean, string</span></div>
<div class="api-body" markdown="1">

Spawn any GON-defined unit onto `(tileX, tileY)` on the live Battle board.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">defName</span> <span class="api-type">string</span>: GON character definition name (for example `"Rat"`, `"AlleyCat"`)
- <span class="api-param-name">tileX</span> <span class="api-type">integer</span>: Destination tile X coordinate
- <span class="api-param-name">tileY</span> <span class="api-type">integer</span>: Destination tile Y coordinate
- <span class="api-param-name">faction</span> <span class="api-type">integer</span> *(optional)*: Combat faction ID (`1`=allies, `2`=enemies; default `2`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">boolean</span> `ok`
2. <span class="api-type">string</span> `charPtrOrError`

</div>

```lua
local ok, ptrOrErr = mew.combat.spawnUnit("BigRat", 5, 4, 2)
if not ok then
    mod.log("Spawn failed: " .. ptrOrErr)
end
```

</div>

#### spawnObject {: .api-func-heading #mew-combat-spawnobject }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.combat.</span><span class="sig-name">spawnObject</span><span class="sig-punct">(</span><br>    <span class="sig-param">defName</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">tileX</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">,</span><br>    <span class="sig-param">tileY</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">,</span><br>    <span class="sig-param">gon?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean, string</span></div>
<div class="api-body" markdown="1">

Spawn a non-unit tactical combat object onto tile `(tileX, tileY)` with optional inline GON overrides.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">defName</span> <span class="api-type">string</span>: Combat object definition name
- <span class="api-param-name">tileX</span> <span class="api-type">integer</span>: Destination tile X coordinate
- <span class="api-param-name">tileY</span> <span class="api-type">integer</span>: Destination tile Y coordinate
- <span class="api-param-name">gon</span> <span class="api-type">string</span> *(optional)*: Optional inline GON text to configure the spawned object

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">boolean</span> `ok`: True when spawned cleanly
2. <span class="api-type">string</span> `ptrOrError`: Hex component pointer on success, or error message

</div>

</div>

#### spawnTile {: .api-func-heading #mew-combat-spawntile }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">spawnTile</span><span class="sig-punct">(</span><span class="sig-param">tileName</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">tileX</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">, </span><span class="sig-param">tileY</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean, string</span></div>
<div class="api-body" markdown="1">

Spawn a tactical hazard or tile onto `(tileX, tileY)` on the live Battle board.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">tileName</span> <span class="api-type">string</span>: GON tile definition name
- <span class="api-param-name">tileX</span> <span class="api-type">integer</span>: Destination tile X coordinate
- <span class="api-param-name">tileY</span> <span class="api-type">integer</span>: Destination tile Y coordinate

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">boolean</span> `ok`
2. <span class="api-type">string</span> `tilePtrOrError`

</div>

</div>

#### destroyUnit {: .api-func-heading #mew-combat-destroyunit }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">destroyUnit</span><span class="sig-punct">(</span><span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean, string</span></div>
<div class="api-body" markdown="1">

Safely remove and destroy a live combatant from the turn order and tactical board on the main game thread.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">boolean</span> `ok`: True when removed cleanly
2. <span class="api-type">string</span> `errorOrEmpty`: Empty string on success, or error detail

</div>

</div>

#### moveUnit {: .api-func-heading #mew-combat-moveunit }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">moveUnit</span><span class="sig-punct">(</span><span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">x</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">, </span><span class="sig-param">y</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Teleport or reposition a live combatant onto board tile `(x, y)`.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer
- <span class="api-param-name">x</span> <span class="api-type">integer</span>: Destination tile X coordinate
- <span class="api-param-name">y</span> <span class="api-type">integer</span>: Destination tile Y coordinate

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when the unit moved onto `(x, y)`
</div>

</div>

#### setFacing {: .api-func-heading #mew-combat-setfacing }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">setFacing</span><span class="sig-punct">(</span><span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">dx</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">, </span><span class="sig-param">dy</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Set a combatant's facing direction vector `(dx, dy)` immediately.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer
- <span class="api-param-name">dx</span> <span class="api-type">integer</span>: Facing X delta (`-1`, `0`, or `1`)
- <span class="api-param-name">dy</span> <span class="api-type">integer</span>: Facing Y delta (`-1`, `0`, or `1`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when facing was updated
</div>

</div>

#### setFaction {: .api-func-heading #mew-combat-setfaction }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">setFaction</span><span class="sig-punct">(</span><span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">faction</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Reassign a combatant's combat faction (`1`=allies/P1, `2`=enemies/P2) across AI brain and display fields.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer
- <span class="api-param-name">faction</span> <span class="api-type">integer</span>: Target faction ID (`1` or `2`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when faction was updated
</div>

</div>

### Combat Speed

Read or adjust the live combat animation speed multiplier.

#### combatSpeed {: .api-func-heading #mew-combat-combatspeed }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">combatSpeed</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">number</span></div>
<div class="api-body" markdown="1">

Read the live combat animation speed multiplier.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">number</span> `speed`: Current animation speed multiplier
</div>

</div>

#### setCombatSpeed {: .api-func-heading #mew-combat-setcombatspeed }
<div class="api-sig"><span class="sig-ns">mew.combat.</span><span class="sig-name">setCombatSpeed</span><span class="sig-punct">(</span><span class="sig-param">mult</span><span class="sig-punct">:</span> <span class="sig-type">number</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Set the live combat animation speed multiplier (clamped to `0.1..16.0`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">mult</span> <span class="api-type">number</span>: Target animation speed multiplier (`0.1`..`16.0`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when applied
</div>

</div>

## Data Structures

<div class="api-jump-list"><a href="#struct-mewvec2i">MewVec2i</a><a href="#struct-mewboardsize">MewBoardSize</a><a href="#struct-mewcombatfighter">MewCombatFighter</a><a href="#struct-mewpassiveinfo">MewPassiveInfo</a><a href="#struct-mewcharacterinspection">MewCharacterInspection</a><a href="#struct-mewcomponentinspection">MewComponentInspection</a><a href="#struct-mewcatdatainspection">MewCatDataInspection</a><a href="#struct-mewimmediatespawnresult">MewImmediateSpawnResult</a><a href="#struct-mewcombathookcounts">MewCombatHookCounts</a></div>

### MewVec2i {: .api-struct-heading #struct-mewvec2i }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `x` | <span class="api-type">integer</span> | Grid X coordinate or delta |
| `y` | <span class="api-type">integer</span> | Grid Y coordinate or delta |

</div>

### MewBoardSize {: .api-struct-heading #struct-mewboardsize }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `width` | <span class="api-type">integer</span> | Width in tiles (or client window pixels for `mew.input.screenSize`) |
| `height` | <span class="api-type">integer</span> | Height in tiles (or client window pixels for `mew.input.screenSize`) |

</div>

### MewCombatFighter {: .api-struct-heading #struct-mewcombatfighter }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `name` | <span class="api-type">string</span> | Unit display name |
| `ptr` | <span class="api-type">string</span> | Hex pointer to live Character* |
| `hp` | <span class="api-type">integer</span> | Current hit points |
| `maxHp` | <span class="api-type">integer</span> | Maximum hit points |
| `barrierHp` | <span class="api-type">integer</span> | Temporary barrier/shield HP pool |
| `lives` | <span class="api-type">integer</span> | Remaining extra lives |
| `isDead` | <span class="api-type">boolean</span> | True when the unit is dead |
| `isPlayer` | <span class="api-type">boolean</span> | True when controlled by the player side |
| `countAsDead` | <span class="api-type">boolean</span> | True when the unit counts as dead for battle checks |
| `possiblyReviving` | <span class="api-type">boolean</span> | True when the unit is in a pending-revive state |
| `passivesDead` | <span class="api-type">boolean</span> | True when the unit's passives are treated as dead |
| `diedToDamage` | <span class="api-type">boolean</span> | True when death resulted from incoming damage |
| `isSummon` | <span class="api-type">boolean</span> | True when the unit is a summon |
| `type` | <span class="api-type">string</span> | Engine character type identifier |
| `isEnemy` | <span class="api-type">boolean</span> | True when hostile to player units |
| `isCat` | <span class="api-type">boolean</span> | True when unit is a cat character |
| `isObject` | <span class="api-type">boolean</span> | True when entity is a destructible/board object rather than a fighter |
| `isStatic` | <span class="api-type">boolean</span> | True when entity is an immovable map prop |
| `isRealCombatant` | <span class="api-type">boolean</span> | True when entity is an active combatant (excludes static props/objects) |
| `faction` | <span class="api-type">integer</span> | 1=allies/P1, 2=enemies/P2 |
| `tileX` *(optional)* | <span class="api-type">integer</span> | Present when unit occupies a valid board tile |
| `tileY` *(optional)* | <span class="api-type">integer</span> | Present when unit occupies a valid board tile |
| `facingX` *(optional)* | <span class="api-type">integer</span> | Facing delta X (-1, 0, or 1) |
| `facingY` *(optional)* | <span class="api-type">integer</span> | Facing delta Y (-1, 0, or 1) |
| `str` | <span class="api-type">integer</span> | Base Strength stat |
| `dex` | <span class="api-type">integer</span> | Base Dexterity stat |
| `con` | <span class="api-type">integer</span> | Base Constitution stat |
| `int` | <span class="api-type">integer</span> | Base Intelligence stat |
| `spd` | <span class="api-type">integer</span> | Base Speed stat |
| `cha` | <span class="api-type">integer</span> | Base Charisma stat |
| `lck` | <span class="api-type">integer</span> | Base Luck stat |
| `buffedStr` | <span class="api-type">integer</span> | Effective Strength after active buffs/debuffs |
| `buffedDex` | <span class="api-type">integer</span> | Effective Dexterity after active buffs/debuffs |
| `buffedCon` | <span class="api-type">integer</span> | Effective Constitution after active buffs/debuffs |
| `buffedInt` | <span class="api-type">integer</span> | Effective Intelligence after active buffs/debuffs |
| `buffedSpd` | <span class="api-type">integer</span> | Effective Speed after active buffs/debuffs |
| `baseMovement` | <span class="api-type">integer</span> | Base movement points per turn |
| `baseMove` | <span class="api-type">integer</span> | Alias of `baseMovement` |
| `initiative` | <span class="api-type">integer</span> | Turn-order initiative value |
| `manaRegen` | <span class="api-type">integer</span> | Mana regenerated per turn |
| `hpRegen` | <span class="api-type">integer</span> | Hit points regenerated per turn |
| `maxMana` | <span class="api-type">integer</span> | Maximum mana capacity |
| `critChance` | <span class="api-type">integer</span> | Base critical hit chance |
| `basicMovesUsed` | <span class="api-type">integer</span> | Number of basic moves used this turn |
| `spellsUsed` | <span class="api-type">integer</span> | Number of spells cast this turn |
| `isChampion` | <span class="api-type">boolean</span> | True when enemy is flagged as a Champion |
| `isElite` | <span class="api-type">boolean</span> | True when enemy is flagged as an Elite |

</div>

### MewPassiveInfo {: .api-struct-heading #struct-mewpassiveinfo }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `ptr` | <span class="api-type">string</span> | Hex pointer to native Passive or Status component |
| `name` | <span class="api-type">string</span> | Passive or status GON definition name |
| `typeName` | <span class="api-type">string</span> | Clean demangled component type name |
| `stacks` | <span class="api-type">integer</span> | Active stack count |
| `priority` | <span class="api-type">integer</span> | Execution priority |
| `equipmentId` | <span class="api-type">number</span> | Source equipment ID (`-1` if not granted by equipment) |
| `isStatus` | <span class="api-type">boolean</span> | True when component is a Status |
| `isPassive` | <span class="api-type">boolean</span> | True when component is a Passive |
| `pendingRemoval` | <span class="api-type">boolean</span> | True when scheduled for removal |

</div>

### MewCharacterInspection {: .api-struct-heading #struct-mewcharacterinspection }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `name` | <span class="api-type">string</span> | Character display name |
| `internalName` *(optional)* | <span class="api-type">string</span> | Internal engine/GON name |
| `className` *(optional)* | <span class="api-type">string</span> | Equipped class/collar name |
| `ptr` | <span class="api-type">string</span> | Hex pointer to live Character* |
| `hp` | <span class="api-type">integer</span> | Current hit points |
| `maxHp` | <span class="api-type">integer</span> | Maximum hit points |
| `shield` *(optional)* | <span class="api-type">integer</span> | Current normal shield points |
| `divineShield` *(optional)* | <span class="api-type">integer</span> | Current divine shield stack count |
| `dead` | <span class="api-type">boolean</span> | True when character is dead |
| `countAsDead` | <span class="api-type">boolean</span> | True when character counts as dead for battle resolution |
| `possiblyReviving` | <span class="api-type">boolean</span> | True when character is in a pending-revive state |
| `passivesDead` | <span class="api-type">boolean</span> | True when character passives are deactivated by death |
| `diedToDamage` | <span class="api-type">boolean</span> | True when death resulted from incoming damage |
| `isPlayer` *(optional)* | <span class="api-type">boolean</span> | True when player-side cat |
| `isSummon` *(optional)* | <span class="api-type">boolean</span> | True when character is a summoned unit |
| `isChampion` | <span class="api-type">boolean</span> | True when enemy is flagged as a Champion |
| `isElite` | <span class="api-type">boolean</span> | True when enemy is flagged as an Elite |
| `baseMove` | <span class="api-type">integer</span> | Base movement points per turn |
| `initiative` | <span class="api-type">integer</span> | Turn-order initiative value |
| `manaRegen` | <span class="api-type">integer</span> | Mana regenerated per turn |
| `hpRegen` | <span class="api-type">integer</span> | Hit points regenerated per turn |
| `critChance` | <span class="api-type">integer</span> | Base critical hit chance |
| `basicMovesUsed` | <span class="api-type">integer</span> | Number of basic moves used this turn |
| `spellsUsed` | <span class="api-type">integer</span> | Number of spells cast this turn |
| `type` *(optional)* | <span class="api-type">string</span> | Character type classification string |
| `faction` | <span class="api-type">integer</span> | Effective combat faction ID (`1`=allies/P1, `2`=enemies/P2) |
| `brainFaction` *(optional)* | <span class="api-type">integer</span> | AI brain faction ID |
| `displayedFaction` *(optional)* | <span class="api-type">integer</span> | Displayed HUD faction ID |
| `hasTile` *(optional)* | <span class="api-type">boolean</span> | True when character is placed on a valid grid tile |
| `tileX` | <span class="api-type">integer</span> | Current board tile X coordinate |
| `tileY` | <span class="api-type">integer</span> | Current board tile Y coordinate |
| `facingX` | <span class="api-type">integer</span> | Facing X delta (`-1`, `0`, or `1`) |
| `facingY` | <span class="api-type">integer</span> | Facing Y delta (`-1`, `0`, or `1`) |
| `entityPtr` | <span class="api-type">string</span> | Hex pointer to owning Entity* |
| `worldPtr` | <span class="api-type">string</span> | Hex pointer to World/Scene* |
| `tacticsObjPtr` | <span class="api-type">string</span> | Hex pointer to TacticsObject* |
| `brainPtr` | <span class="api-type">string</span> | Hex pointer to attached Brain* |
| `brainType` *(optional)* | <span class="api-type">string</span> | Attached Brain RTTI type (`"PlayerBrain"`, `"GenericBrain"`, etc.) |
| `catDataPtr` | <span class="api-type">string</span> | Hex pointer to CatData* ("0x0" for non-cat units) |
| `gonDefName` | <span class="api-type">string</span> | Unit or cat GON definition identifier |
| `saveId` *(optional)* | <span class="api-type">string</span> | 64-bit save ID or "~0ULL" for session clones |
| `catFlags` *(optional)* | <span class="api-type">number</span> | Raw CatData status flags when catDataPtr is non-null |
| `catData` *(optional)* | <span class="api-type"><a href="#struct-mewcatdatainspection">MewCatDataInspection</a></span> | Structured CatData summary when present |
| `abilities` | <span class="api-type">string[]</span> | Active ability GON names attached to this character |
| `statuses` | <span class="api-type"><a href="#struct-mewcomponentinspection">MewComponentInspection</a>[]</span> | Active non-deleted status components on this character |
| `passives` | <span class="api-type"><a href="#struct-mewcomponentinspection">MewComponentInspection</a>[]</span> | Active non-deleted passive components on this character |
| `components` | <span class="api-type"><a href="#struct-mewcomponentinspection">MewComponentInspection</a>[]</span> | All live ECS components on owning Entity* |

</div>

### MewComponentInspection {: .api-struct-heading #struct-mewcomponentinspection }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `ptr` | <span class="api-type">string</span> | Hex pointer to ECS Component* |
| `vtablePtr` *(optional)* | <span class="api-type">string</span> | Hex pointer to Component vtable |
| `vtableRva` *(optional)* | <span class="api-type">string</span> | Hex RVA of Component vtable |
| `typeId` | <span class="api-type">integer</span> | Engine Component type ID (85+ for passives/statuses) |
| `typeName` | <span class="api-type">string</span> | Clean demangled RTTI / Component type string (for example, "Poison", "Burn", "PlayerBrain") |
| `rawRttiName` *(optional)* | <span class="api-type">string</span> | Raw MSVC RTTI descriptor string |
| `objId` *(optional)* | <span class="api-type">number</span> | Component object ID |
| `enabled` | <span class="api-type">boolean</span> | True when the ECS component is enabled |
| `deleted` *(optional)* | <span class="api-type">boolean</span> | True when marked for deletion by the ECS |
| `started` *(optional)* | <span class="api-type">boolean</span> | True when component lifecycle `Start()` has run |
| `isPassive` *(optional)* | <span class="api-type">boolean</span> | True when component inherits from Passive |
| `isStatus` *(optional)* | <span class="api-type">boolean</span> | True when component inherits from Status |
| `isPassiveOrStatus` *(optional)* | <span class="api-type">boolean</span> | True when component is either a Passive or Status |
| `priority` *(optional)* | <span class="api-type">integer</span> | Execution priority on passive/status hooks |
| `stacks` *(optional)* | <span class="api-type">integer</span> | Status or passive stack count |
| `pendingRemoval` *(optional)* | <span class="api-type">boolean</span> | True when scheduled for safe removal on the next tick |

</div>

### MewCatDataInspection {: .api-struct-heading #struct-mewcatdatainspection }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `ptr` | <span class="api-type">string</span> | Hex pointer to CatData* |
| `saveId` | <span class="api-type">string</span> | Decimal save ID or `"~0ULL"` for session clones |
| `isClone` | <span class="api-type">boolean</span> | True when spawned as a non-persistent session clone |
| `flags` | <span class="api-type">number</span> | Raw 64-bit `CatData` status bitmask |
| `level` | <span class="api-type">integer</span> | Current cat level |
| `collar` | <span class="api-type">string</span> | Equipped class collar name |

</div>

### MewImmediateSpawnResult {: .api-struct-heading #struct-mewimmediatespawnresult }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `ok` | <span class="api-type">boolean</span> | True when unit spawned cleanly onto the board |
| `ptr` | <span class="api-type">string</span> | Hex pointer to spawned Character* |
| `name` | <span class="api-type">string</span> | Spawned unit display name |
| `tileX` | <span class="api-type">integer</span> | Spawn tile X coordinate |
| `tileY` | <span class="api-type">integer</span> | Spawn tile Y coordinate |
| `faction` | <span class="api-type">integer</span> | Assigned faction ID (`1`=P1, `2`=P2) |
| `error` | <span class="api-type">string</span> | Empty on success |

</div>

### MewCombatHookCounts {: .api-struct-heading #struct-mewcombathookcounts }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `activeFighter` | <span class="api-type">integer</span> | Total active-fighter hook observations |
| `damage` | <span class="api-type">integer</span> | Total damage hook invocations |
| `statRecompute` | <span class="api-type">integer</span> | Total stat recomputation hook invocations |
| `turnStart` | <span class="api-type">integer</span> | Total turn-start hook invocations |

</div>
