# Combat, VS Arena, Sync & RNG API

Inspect live combatants, modify HP, stats, resources, statuses, passives, and abilities, spawn units or hazards, run symmetric VS Arena matches, and synchronize deterministic multiplayer state across peers. See [Gameplay & Difficulty Reworks](../guides/gameplay_reworks.md) and [EventBus Hooks](events.md) for narrative examples.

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

<div class="api-jump-list"><a href="#mew-combat-all">all</a><a href="#mew-combat-count">count</a><a href="#mew-combat-players">players</a><a href="#mew-combat-enemies">enemies</a><a href="#mew-combat-get">get</a><a href="#mew-combat-inspect">inspect</a><a href="#mew-combat-activefighter">activeFighter</a><a href="#mew-combat-boardsize">boardSize</a><a href="#mew-combat-tile">tile</a><a href="#mew-combat-facing">facing</a><a href="#mew-combat-setfacing">setFacing</a><a href="#mew-combat-faction">faction</a><a href="#mew-combat-setfaction">setFaction</a><a href="#mew-combat-moveunit">moveUnit</a><a href="#mew-combat-recomputestats">recomputeStats</a><a href="#mew-combat-sethp">setHp</a><a href="#mew-combat-setmaxhp">setMaxHp</a><a href="#mew-combat-setstat">setStat</a><a href="#mew-combat-heal">heal</a><a href="#mew-combat-damage">damage</a><a href="#mew-combat-kill">kill</a><a href="#mew-combat-revive">revive</a><a href="#mew-combat-canspawn">canSpawn</a><a href="#mew-combat-spawnretiredcat">spawnRetiredCat</a><a href="#mew-combat-hookcounts">hookCounts</a><a href="#mew-combat-applystatus">applyStatus</a><a href="#mew-combat-removestatus">removeStatus</a><a href="#mew-combat-hasstatus">hasStatus</a><a href="#mew-combat-statusstacks">statusStacks</a><a href="#mew-combat-addpassive">addPassive</a><a href="#mew-combat-removepassive">removePassive</a><a href="#mew-combat-addglobalpassive">addGlobalPassive</a><a href="#mew-combat-addability">addAbility</a><a href="#mew-combat-hasability">hasAbility</a><a href="#mew-combat-abilities">abilities</a><a href="#mew-combat-mana">mana</a><a href="#mew-combat-setmana">setMana</a><a href="#mew-combat-maxmana">maxMana</a><a href="#mew-combat-setmaxmana">setMaxMana</a><a href="#mew-combat-shield">shield</a><a href="#mew-combat-setshield">setShield</a><a href="#mew-combat-divineshield">divineShield</a><a href="#mew-combat-setdivineshield">setDivineShield</a><a href="#mew-combat-movepoints">movePoints</a><a href="#mew-combat-setmovepoints">setMovePoints</a><a href="#mew-combat-actpoints">actPoints</a><a href="#mew-combat-setactpoints">setActPoints</a><a href="#mew-combat-spawnunit">spawnUnit</a><a href="#mew-combat-spawntile">spawnTile</a><a href="#mew-combat-unitat">unitAt</a><a href="#mew-combat-unitsinradius">unitsInRadius</a><a href="#mew-combat-combatspeed">combatSpeed</a><a href="#mew-combat-setcombatspeed">setCombatSpeed</a></div>

### Queries & Deep Inspection

Read live combatants, board dimensions, tile coordinates, facing vectors, spatial queries, and attached components.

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

Read and write hit points, core attributes, mana, shields, divine shields, movement points, and action points.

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

### Statuses & Passives

Apply, query, or remove battle status effects, per-unit passives, and board-wide global passives.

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

Spawn retired cats, GON units, or tactical tiles onto the battle grid and control placement, facing, and factions.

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
    Leave `immediate` unset (or `false`) when calling from hotkeys, timers, or network handlers so the spawn queues safely on the battle main thread and emits [`combat.catSpawned`](events.md#event-combat-catspawned). Pass `immediate = true` only when already inside a synchronous combat hook.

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

## `mew.vs`: Symmetric VS Arena, Human P2, AI Tournaments & Victory {: #mew-vs }

Control retired-cat VS matches, symmetric arena presets, post-KO turn freezing, Human P2 attachment, and AI-vs-AI spectator tournaments without modifying campaign saves.

<div class="api-jump-list"><a href="#mew-vs-activeturntaker">activeTurnTaker</a><a href="#mew-vs-activeisplayer">activeIsPlayer</a><a href="#mew-vs-counts">counts</a><a href="#mew-vs-cleararena">clearArena</a><a href="#mew-vs-startmatch">startMatch</a><a href="#mew-vs-listarenas">listArenas</a><a href="#mew-vs-setarena">setArena</a><a href="#mew-vs-getarena">getArena</a><a href="#mew-vs-applyarena">applyArena</a><a href="#mew-vs-reloadarenas">reloadArenas</a><a href="#mew-vs-rematch">rematch</a><a href="#mew-vs-reset">reset</a><a href="#mew-vs-state">state</a><a href="#mew-vs-isfrozen">isFrozen</a><a href="#mew-vs-isclearedidle">isClearedIdle</a><a href="#mew-vs-clear">clear</a><a href="#mew-vs-sethumanp2">setHumanP2</a><a href="#mew-vs-settournamentai">setTournamentAi</a><a href="#mew-vs-setautoend">setAutoEnd</a><a href="#mew-vs-triggerwin">triggerWin</a><a href="#mew-vs-spawnfromblob">spawnFromBlob</a><a href="#mew-vs-refreshabilityui">refreshAbilityUi</a><a href="#mew-vs-findability">findAbility</a><a href="#mew-vs-setpreventloss">setPreventLoss</a></div>

### Match Lifecycle & State

Launch, clear, rematch, inspect, freeze, and cleanly complete VS arena battles.

#### startMatch {: .api-func-heading #mew-vs-startmatch }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.vs.</span><span class="sig-name">startMatch</span><span class="sig-punct">(</span><br>    <span class="sig-param">p1Ids</span><span class="sig-punct">:</span> <span class="sig-type">integer[] | table</span><span class="sig-punct">,</span><br>    <span class="sig-param">p2Ids?</span><span class="sig-punct">:</span> <span class="sig-type">integer[]</span><span class="sig-punct">,</span><br>    <span class="sig-param">mode?</span><span class="sig-punct">:</span> <span class="sig-type">"hotseat" | "online_host" | "online_client" | "tournament_ai" | string</span><span class="sig-punct">,</span><br>    <span class="sig-param">arenaName?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean, integer?</span></div>
<div class="api-body" markdown="1">

Clear default arena units, optionally apply a symmetric arena layout (`"open_pit"`, `"four_pillars"`, `"twin_bridges"`), and spawn P1 (`faction=1`) and P2 (`faction=2`) retired-cat squads onto mirrored tiles.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">p1Ids</span> <span class="api-type">integer[] | table</span>: Array of P1 save cat IDs, or a structured match config table `{ p1Ids, p2Ids, mode?, arena? }`
- <span class="api-param-name">p2Ids</span> <span class="api-type">integer[]</span> *(optional)*: Array of P2 save cat IDs (omitted when `p1Ids` is a match config table)
- <span class="api-param-name">mode</span> <span class="api-type">"hotseat" | "online_host" | "online_client" | "tournament_ai" | string</span> *(optional)*: Match mode string (default `"hotseat"`)
- <span class="api-param-name">arenaName</span> <span class="api-type">string</span> *(optional)*: Optional symmetric arena preset ID

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">boolean</span> `ok`: True when match launch succeeded
2. <span class="api-type">integer?</span> `spawnedTotal`: Total cats spawned across both squads

</div>

```lua
local retired = mew.cats.retired()
if #retired >= 2 then
    local ok, total = mew.vs.startMatch({ retired[1].id }, { retired[2].id }, "hotseat", "four_pillars")
    mod.log("VS match started: " .. tostring(ok) .. " (" .. tostring(total) .. " cats)")
end
```

</div>

#### rematch {: .api-func-heading #mew-vs-rematch }
<div class="api-sig"><span class="sig-ns">mew.vs.</span><span class="sig-name">rematch</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Re-run the most recent VS arena matchup cleanly.

</div>

#### reset {: .api-func-heading #mew-vs-reset }
<div class="api-sig"><span class="sig-ns">mew.vs.</span><span class="sig-name">reset</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Reset active VS arena match tracking and locks.

</div>

#### state {: .api-func-heading #mew-vs-state }
<div class="api-sig"><span class="sig-ns">mew.vs.</span><span class="sig-name">state</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewvsmatchstate">MewVsMatchState</a></span></div>
<div class="api-body" markdown="1">

Return structured state of the current VS arena match.

</div>

#### clearArena {: .api-func-heading #mew-vs-cleararena }
<div class="api-sig"><span class="sig-ns">mew.vs.</span><span class="sig-name">clearArena</span><span class="sig-punct">(</span><span class="sig-param">preserveVsCats?</span><span class="sig-punct">:</span> <span class="sig-type">boolean</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Silently remove non-static units from the battle board (`TacticsObjectSafeDestroy` + `ComponentDestroy`) after arming `permanent_prevent_loss`.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">preserveVsCats</span> <span class="api-type">boolean</span> *(optional)*: Default false

</div>

</div>

#### clear {: .api-func-heading #mew-vs-clear }
<div class="api-sig"><span class="sig-ns">mew.vs.</span><span class="sig-name">clear</span><span class="sig-punct">(</span><span class="sig-param">preserveVsCats?</span><span class="sig-punct">:</span> <span class="sig-type">boolean</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Alias for `mew.vs.clearArena(preserveVsCats)`.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">preserveVsCats</span> <span class="api-type">boolean</span> *(optional)*: Default false

</div>

</div>

#### isFrozen {: .api-func-heading #mew-vs-isfrozen }
<div class="api-sig"><span class="sig-ns">mew.vs.</span><span class="sig-name">isFrozen</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Return true when an active VS match has ended after KO (`winnerTeam ~= 0`) and `TurnControl` turn scheduling is frozen.

</div>

#### isClearedIdle {: .api-func-heading #mew-vs-isclearedidle }
<div class="api-sig"><span class="sig-ns">mew.vs.</span><span class="sig-name">isClearedIdle</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Return true when standalone `clearArena()` left zero combatants on the board and `TurnControl` is parked idle.

</div>

#### triggerWin {: .api-func-heading #mew-vs-triggerwin }
<div class="api-sig"><span class="sig-ns">mew.vs.</span><span class="sig-name">triggerWin</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Signal clean battle completion (`Level->signal_win = 1`) without corrupting campaign state.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when victory signal was set
</div>

</div>

#### setPreventLoss {: .api-func-heading #mew-vs-setpreventloss }
<div class="api-sig"><span class="sig-ns">mew.vs.</span><span class="sig-name">setPreventLoss</span><span class="sig-punct">(</span><span class="sig-param">enabled</span><span class="sig-punct">:</span> <span class="sig-type">boolean</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Toggle `Level->permanent_prevent_loss` on the active battle board.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">enabled</span> <span class="api-type">boolean</span>: True to prevent campaign game-over triggers during VS cleanup

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when flag was updated
</div>

</div>

### Arenas & Brain Control

Manage symmetric arena presets and toggle Human P2, AI tournament control, and auto-end behavior.

#### listArenas {: .api-func-heading #mew-vs-listarenas }
<div class="api-sig"><span class="sig-ns">mew.vs.</span><span class="sig-name">listArenas</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">string[]</span></div>
<div class="api-body" markdown="1">

List available symmetric VS arena preset IDs (`"open_pit"`, `"four_pillars"`, `"twin_bridges"`, `"default"`, plus custom `arenas/*.lvl`).

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">string[]</span> `presetIds`: Sorted list of preset IDs
</div>

</div>

#### setArena {: .api-func-heading #mew-vs-setarena }
<div class="api-sig"><span class="sig-ns">mew.vs.</span><span class="sig-name">setArena</span><span class="sig-punct">(</span><span class="sig-param">presetName</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Select the active symmetric VS arena preset by ID.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">presetName</span> <span class="api-type">string</span>: Preset ID (for example `"open_pit"`, `"four_pillars"`, `"twin_bridges"`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when preset exists and was selected
</div>

</div>

#### getArena {: .api-func-heading #mew-vs-getarena }
<div class="api-sig"><span class="sig-ns">mew.vs.</span><span class="sig-name">getArena</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">string</span></div>
<div class="api-body" markdown="1">

Return the currently active symmetric VS arena preset ID.

</div>

#### applyArena {: .api-func-heading #mew-vs-applyarena }
<div class="api-sig"><span class="sig-ns">mew.vs.</span><span class="sig-name">applyArena</span><span class="sig-punct">(</span><span class="sig-param">presetName?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewarenalayoutresult">MewArenaLayoutResult</a> | table</span></div>
<div class="api-body" markdown="1">

Apply a symmetric VS arena cover/obstacle layout to the active battle board.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">presetName</span> <span class="api-type">string</span> *(optional)*: Defaults to `mew.vs.getArena()`

</div>

</div>

#### reloadArenas {: .api-func-heading #mew-vs-reloadarenas }
<div class="api-sig"><span class="sig-ns">mew.vs.</span><span class="sig-name">reloadArenas</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Reload built-in and disk (`arenas/arenas.json` + `arenas/*.lvl`) VS arena presets.

</div>

#### setHumanP2 {: .api-func-heading #mew-vs-sethumanp2 }
<div class="api-sig"><span class="sig-ns">mew.vs.</span><span class="sig-name">setHumanP2</span><span class="sig-punct">(</span><span class="sig-param">enabled</span><span class="sig-punct">:</span> <span class="sig-type">boolean</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Enable or disable human `PlayerBrain` attachment on P2 (`faction=2`) spawned cats.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">enabled</span> <span class="api-type">boolean</span>: True to attach human `PlayerBrain` to P2 cats

</div>

</div>

#### setTournamentAi {: .api-func-heading #mew-vs-settournamentai }
<div class="api-sig"><span class="sig-ns">mew.vs.</span><span class="sig-name">setTournamentAi</span><span class="sig-punct">(</span><span class="sig-param">enabled</span><span class="sig-punct">:</span> <span class="sig-type">boolean</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Enable or disable AI `GenericBrain` attachment on both squads (for 4v4 Spectator Tournaments).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">enabled</span> <span class="api-type">boolean</span>: True to control both teams with AI

</div>

</div>

#### setAutoEnd {: .api-func-heading #mew-vs-setautoend }
<div class="api-sig"><span class="sig-ns">mew.vs.</span><span class="sig-name">setAutoEnd</span><span class="sig-punct">(</span><span class="sig-param">enabled</span><span class="sig-punct">:</span> <span class="sig-type">boolean</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Enable or disable automatic clean battle completion when one VS team reaches 0 alive cats.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">enabled</span> <span class="api-type">boolean</span>: True to auto-exit combat upon KO victory

</div>

</div>

### Blob Spawning & Turn Inspection

Spawn transferred remote cats, inspect turn takers, locate abilities, and rebuild player action bars.

#### spawnFromBlob {: .api-func-heading #mew-vs-spawnfromblob }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.vs.</span><span class="sig-name">spawnFromBlob</span><span class="sig-punct">(</span><br>    <span class="sig-param">blobHex</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">name</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">tileX</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">,</span><br>    <span class="sig-param">tileY</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">,</span><br>    <span class="sig-param">faction?</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">,</span><br>    <span class="sig-param">faceX?</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">,</span><br>    <span class="sig-param">faceY?</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewimmediatespawnresult">MewImmediateSpawnResult</a> | boolean</span></div>
<div class="api-body" markdown="1">

Spawn a session-cloned cat directly from a transferred raw LZ4 v19 hex blob.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">blobHex</span> <span class="api-type">string</span>: Uppercase hex of raw LZ4 v19 `CatData` blob (or full `MTMC` frame)
- <span class="api-param-name">name</span> <span class="api-type">string</span>: Display name for the spawned cat clone
- <span class="api-param-name">tileX</span> <span class="api-type">integer</span>: Destination tile X coordinate
- <span class="api-param-name">tileY</span> <span class="api-type">integer</span>: Destination tile Y coordinate
- <span class="api-param-name">faction</span> <span class="api-type">integer</span> *(optional)*: Combat faction ID (`1`=P1, `2`=P2; default `1`)
- <span class="api-param-name">faceX</span> <span class="api-type">integer</span> *(optional)*: Initial facing X delta (default `1` for P1, `-1` for P2)
- <span class="api-param-name">faceY</span> <span class="api-type">integer</span> *(optional)*: Initial facing Y delta (default `0`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewimmediatespawnresult">MewImmediateSpawnResult</a> | boolean</span> `result`: Spawn result table with `ok` and `ptr`
</div>

</div>

#### refreshAbilityUi {: .api-func-heading #mew-vs-refreshabilityui }
<div class="api-sig"><span class="sig-ns">mew.vs.</span><span class="sig-name">refreshAbilityUi</span><span class="sig-punct">(</span><span class="sig-param">charOrHex</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Rebuild the live `PlayerBrain` combat ability button bar for `charOrHex`.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">charOrHex</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when the ability UI refreshed
</div>

</div>

#### findAbility {: .api-func-heading #mew-vs-findability }
<div class="api-sig"><span class="sig-ns">mew.vs.</span><span class="sig-name">findAbility</span><span class="sig-punct">(</span><span class="sig-param">charOrHex</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">gonName</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">string | nil</span></div>
<div class="api-body" markdown="1">

Resolve an attached `Ability*` hex pointer on `charOrHex` by GON name.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">charOrHex</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer
- <span class="api-param-name">gonName</span> <span class="api-type">string</span>: Ability GON identifier

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">string | nil</span> `abilityHexPtr`: Hex pointer to matching `Ability*`, or `nil`
</div>

</div>

#### activeTurnTaker {: .api-func-heading #mew-vs-activeturntaker }
<div class="api-sig"><span class="sig-ns">mew.vs.</span><span class="sig-name">activeTurnTaker</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">string</span></div>
<div class="api-body" markdown="1">

Return the display name of the combatant currently taking their turn as observed by VS turn hooks.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">string</span> `actorName`: Active turn-taker name
</div>

</div>

#### activeIsPlayer {: .api-func-heading #mew-vs-activeisplayer }
<div class="api-sig"><span class="sig-ns">mew.vs.</span><span class="sig-name">activeIsPlayer</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Return true when the current active turn-taker is a player-controlled cat.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `isPlayer`: True if active unit is player-controlled
</div>

</div>

#### counts {: .api-func-heading #mew-vs-counts }
<div class="api-sig"><span class="sig-ns">mew.vs.</span><span class="sig-name">counts</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewvshookcounts">MewVsHookCounts</a></span></div>
<div class="api-body" markdown="1">

Return diagnostic invocation counters for VS lifecycle and turn-action hooks (`beginTurn`, `endTurn`, `ability`, `enqueueAction`, `canceled`).

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewvshookcounts">MewVsHookCounts</a></span> `counts`: VS hook counters
</div>

</div>

## `mew.sync`: Deterministic Hashing, Aim Guard, Portable Actions & BoardSync {: #mew-sync }

Keep online VS and Co-op simulations bit-identical across machines with pointer-free FNV-1a board hashes, aim-preview RNG isolation, turn locks, portable `MTMA` action packets, and authoritative `MTMB` host state snapshots.

<div class="api-jump-list"><a href="#mew-sync-boardhash">boardHash</a><a href="#mew-sync-setaimisolation">setAimIsolation</a><a href="#mew-sync-getaimisolation">getAimIsolation</a><a href="#mew-sync-aimrestoredcount">aimRestoredCount</a><a href="#mew-sync-setcontrollock">setControlLock</a><a href="#mew-sync-iscontrollocked">isControlLocked</a><a href="#mew-sync-resetlocks">resetLocks</a><a href="#mew-sync-setturnlock">setTurnLock</a><a href="#mew-sync-getturnlock">getTurnLock</a><a href="#mew-sync-injectaction">injectAction</a><a href="#mew-sync-injectportableaction">injectPortableAction</a><a href="#mew-sync-encodeaction">encodeAction</a><a href="#mew-sync-decodeaction">decodeAction</a><a href="#mew-sync-capturesnapshot">captureSnapshot</a><a href="#mew-sync-encodesnapshot">encodeSnapshot</a><a href="#mew-sync-decodesnapshot">decodeSnapshot</a><a href="#mew-sync-diffsnapshot">diffSnapshot</a><a href="#mew-sync-applyhostsnapshot">applyHostSnapshot</a><a href="#mew-sync-testinjectdrift">testInjectDrift</a><a href="#mew-sync-applytestdamage">applyTestDamage</a></div>

### Board Hashing & Control Locks

Compute pointer-free checksums, guard hover previews from advancing RNG, and lock local input during remote turns.

#### boardHash {: .api-func-heading #mew-sync-boardhash }
<div class="api-sig"><span class="sig-ns">mew.sync.</span><span class="sig-name">boardHash</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">string, integer</span></div>
<div class="api-body" markdown="1">

Compute a deterministic pointer-free FNV-1a board hash across all live real combatants (sorted by identity, HP, tile, facing).

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">string</span> `hexHash`: 16-char uppercase FNV-1a hex digest
2. <span class="api-type">integer</span> `combatantCount`: Number of combatants included in the hash

</div>

</div>

#### setAimIsolation {: .api-func-heading #mew-sync-setaimisolation }
<div class="api-sig"><span class="sig-ns">mew.sync.</span><span class="sig-name">setAimIsolation</span><span class="sig-punct">(</span><span class="sig-param">enabled</span><span class="sig-punct">:</span> <span class="sig-type">boolean</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Enable or disable aim-preview RNG isolation so mouse hover previews cannot advance combat RNG during multiplayer matches.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">enabled</span> <span class="api-type">boolean</span>: True to guard aim previews

</div>

</div>

#### getAimIsolation {: .api-func-heading #mew-sync-getaimisolation }
<div class="api-sig"><span class="sig-ns">mew.sync.</span><span class="sig-name">getAimIsolation</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Return true when aim-preview RNG isolation is currently enabled.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `enabled`: Aim isolation state
</div>

</div>

#### aimRestoredCount {: .api-func-heading #mew-sync-aimrestoredcount }
<div class="api-sig"><span class="sig-ns">mew.sync.</span><span class="sig-name">aimRestoredCount</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Return the total number of times the aim-preview guard restored mutated RNG state.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `count`: Cumulative aim-guard restore count
</div>

</div>

#### setControlLock {: .api-func-heading #mew-sync-setcontrollock }
<div class="api-sig"><span class="sig-ns">mew.sync.</span><span class="sig-name">setControlLock</span><span class="sig-punct">(</span><span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">locked</span><span class="sig-punct">:</span> <span class="sig-type">boolean</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Lock or unlock local player input for a specific combatant (used in Co-op and Online VS to prevent acting on remote-owned cats).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer
- <span class="api-param-name">locked</span> <span class="api-type">boolean</span>: True to block local actions on this unit

</div>

</div>

#### isControlLocked {: .api-func-heading #mew-sync-iscontrollocked }
<div class="api-sig"><span class="sig-ns">mew.sync.</span><span class="sig-name">isControlLocked</span><span class="sig-punct">(</span><span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Return true when local player control is currently locked for `nameOrPtr`.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Character name or `"0x..."` hex pointer

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `locked`: Control lock state
</div>

</div>

#### resetLocks {: .api-func-heading #mew-sync-resetlocks }
<div class="api-sig"><span class="sig-ns">mew.sync.</span><span class="sig-name">resetLocks</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Clear all per-unit combat control locks and pending injected action queues.

</div>

#### setTurnLock {: .api-func-heading #mew-sync-setturnlock }
<div class="api-sig"><span class="sig-ns">mew.sync.</span><span class="sig-name">setTurnLock</span><span class="sig-punct">(</span><span class="sig-param">locked</span><span class="sig-punct">:</span> <span class="sig-type">boolean</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Globally lock or unlock local `PlayerBrain` / `CombatMenu` turn input (`SyncEngine.LocalTurnLocked`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">locked</span> <span class="api-type">boolean</span>: True to lock local turn input globally

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `isLocked`: Updated global turn-lock state
</div>

</div>

#### getTurnLock {: .api-func-heading #mew-sync-getturnlock }
<div class="api-sig"><span class="sig-ns">mew.sync.</span><span class="sig-name">getTurnLock</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Return true when local `PlayerBrain` / `CombatMenu` turn input is globally locked.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `isLocked`: Current global turn-lock state
</div>

</div>

### Portable `MTMA` Actions

Encode, decode, and inject CRC32-verified pointer-free turn actions across peers.

#### encodeAction {: .api-func-heading #mew-sync-encodeaction }
<div class="api-sig"><span class="sig-ns">mew.sync.</span><span class="sig-name">encodeAction</span><span class="sig-punct">(</span><span class="sig-param">action</span><span class="sig-punct">:</span> <span class="sig-type"><a href="#struct-mewportableaction">MewPortableAction</a></span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">string</span></div>
<div class="api-body" markdown="1">

Encode a pointer-free `MTMA` v1 multiplayer turn action with CRC32 integrity check.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">action</span> <span class="api-type"><a href="#struct-mewportableaction">MewPortableAction</a></span>: Action fields to serialize

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">string</span> `hexPacket`: Uppercase `MTMA` v1 hex packet
</div>

</div>

#### decodeAction {: .api-func-heading #mew-sync-decodeaction }
<div class="api-sig"><span class="sig-ns">mew.sync.</span><span class="sig-name">decodeAction</span><span class="sig-punct">(</span><span class="sig-param">hexPacket</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewportableaction">MewPortableAction</a> | nil</span></div>
<div class="api-body" markdown="1">

Decode and CRC32-verify a pointer-free `MTMA` v1 multiplayer turn action (`nil` if invalid).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">hexPacket</span> <span class="api-type">string</span>: Uppercase `MTMA` v1 hex packet

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewportableaction">MewPortableAction</a> | nil</span> `action`: Decoded action table, or `nil` on CRC/format failure
</div>

</div>

#### injectPortableAction {: .api-func-heading #mew-sync-injectportableaction }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.sync.</span><span class="sig-name">injectPortableAction</span><span class="sig-punct">(</span><br>    <span class="sig-param">hexOrAction</span><span class="sig-punct">:</span> <span class="sig-type">string | <a href="#struct-mewportableaction">MewPortableAction</a></span><span class="sig-punct">,</span><br>    <span class="sig-param">actorNameOrHex?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean, string?</span></div>
<div class="api-body" markdown="1">

Inject a pointer-free `MTMA` v1 hex packet or `MewPortableAction` table as a full `TurnAction` (`Move`, `BasicAttack`, `Spell`, `Item`, `EndTurn`) resolved safely on the live actor.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">hexOrAction</span> <span class="api-type">string | <a href="#struct-mewportableaction">MewPortableAction</a></span>: Encoded `MTMA` hex packet or structured action table
- <span class="api-param-name">actorNameOrHex</span> <span class="api-type">string</span> *(optional)*: Optional target character name or `"0x..."` pointer

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">boolean</span> `ok`: True when the action was queued onto the live actor
2. <span class="api-type">string?</span> `detail`: Diagnostic detail or error reason

</div>

!!! note "Cross-Machine Determinism"
    `MTMA` v1 packets carry zero raw pointers and verify payloads with CRC32. Prefer `injectPortableAction` over low-level `injectAction` for online VS and Co-op sync.

</div>

#### injectAction {: .api-func-heading #mew-sync-injectaction }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.sync.</span><span class="sig-name">injectAction</span><span class="sig-punct">(</span><br>    <span class="sig-param">nameOrPtr</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">kind</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">,</span><br>    <span class="sig-param">tileX?</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">,</span><br>    <span class="sig-param">tileY?</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">,</span><br>    <span class="sig-param">orientX?</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">,</span><br>    <span class="sig-param">orientY?</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">,</span><br>    <span class="sig-param">abilityPtrOrGonName?</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">noCost?</span><span class="sig-punct">:</span> <span class="sig-type">boolean</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Queue a low-level `TurnAction` for `nameOrPtr` to execute on its next turn action poll. Prefer `mew.sync.injectPortableAction` for cross-machine multiplayer sync.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">nameOrPtr</span> <span class="api-type">string</span>: Target character name or `"0x..."` hex pointer
- <span class="api-param-name">kind</span> <span class="api-type">integer</span>: `TurnAction` kind (`2`=Ability/Move, `3`=EndTurn)
- <span class="api-param-name">tileX</span> <span class="api-type">integer</span> *(optional)*: Target tile X coordinate (default `0`)
- <span class="api-param-name">tileY</span> <span class="api-type">integer</span> *(optional)*: Target tile Y coordinate (default `0`)
- <span class="api-param-name">orientX</span> <span class="api-type">integer</span> *(optional)*: Orientation X delta (default `0`)
- <span class="api-param-name">orientY</span> <span class="api-type">integer</span> *(optional)*: Orientation Y delta (default `0`)
- <span class="api-param-name">abilityPtrOrGonName</span> <span class="api-type">string</span> *(optional)*: Ability `"0x..."` hex pointer or GON name
- <span class="api-param-name">noCost</span> <span class="api-type">boolean</span> *(optional)*: Waive mana/move cost when true (default `false`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `queued`: Always `true` once queued for the target actor
</div>

</div>

### Host `MTMB` BoardSync & Test Helpers

Capture, compare, and apply authoritative host board and RNG snapshots to recover from desyncs.

#### captureSnapshot {: .api-func-heading #mew-sync-capturesnapshot }
<div class="api-sig"><span class="sig-ns">mew.sync.</span><span class="sig-name">captureSnapshot</span><span class="sig-punct">(</span><span class="sig-param">turnNumber?</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewboardsnapshot">MewBoardSnapshot</a></span></div>
<div class="api-body" markdown="1">

Capture a deterministic snapshot of all live combatants plus the 8-word combat RNG state.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">turnNumber</span> <span class="api-type">integer</span> *(optional)*: Turn number metadata to embed (default `0`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewboardsnapshot">MewBoardSnapshot</a></span> `snapshot`: Captured board and RNG snapshot
</div>

</div>

#### encodeSnapshot {: .api-func-heading #mew-sync-encodesnapshot }
<div class="api-sig"><span class="sig-ns">mew.sync.</span><span class="sig-name">encodeSnapshot</span><span class="sig-punct">(</span><span class="sig-param">turnOrSnapshot?</span><span class="sig-punct">:</span> <span class="sig-type">integer | <a href="#struct-mewboardsnapshot">MewBoardSnapshot</a></span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">string</span></div>
<div class="api-body" markdown="1">

Encode a live or captured `MewBoardSnapshot` into an `MTMB` v1 + CRC32 uppercase hex packet.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">turnOrSnapshot</span> <span class="api-type">integer | <a href="#struct-mewboardsnapshot">MewBoardSnapshot</a></span> *(optional)*: Turn number to capture live, or an existing `MewBoardSnapshot` table

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">string</span> `snapshotHex`: Uppercase `MTMB` v1 hex packet
</div>

</div>

#### decodeSnapshot {: .api-func-heading #mew-sync-decodesnapshot }
<div class="api-sig"><span class="sig-ns">mew.sync.</span><span class="sig-name">decodeSnapshot</span><span class="sig-punct">(</span><span class="sig-param">snapshotHex</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewboardsnapshot">MewBoardSnapshot</a> | nil</span></div>
<div class="api-body" markdown="1">

Decode and CRC32-verify an `MTMB` v1 hex board snapshot (`nil` if invalid).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">snapshotHex</span> <span class="api-type">string</span>: Uppercase `MTMB` v1 hex packet

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewboardsnapshot">MewBoardSnapshot</a> | nil</span> `snapshot`: Decoded board snapshot, or `nil` if invalid
</div>

</div>

#### diffSnapshot {: .api-func-heading #mew-sync-diffsnapshot }
<div class="api-sig"><span class="sig-ns">mew.sync.</span><span class="sig-name">diffSnapshot</span><span class="sig-punct">(</span><span class="sig-param">hostSnapshotHex</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewboarddiff">MewBoardDiff</a> | nil</span></div>
<div class="api-body" markdown="1">

Compare local live board & RNG state against an `MTMB` v1 host snapshot hex packet.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">hostSnapshotHex</span> <span class="api-type">string</span>: Authoritative host `MTMB` v1 hex snapshot

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewboarddiff">MewBoardDiff</a> | nil</span> `diff`: Structured drift report
</div>

</div>

#### applyHostSnapshot {: .api-func-heading #mew-sync-applyhostsnapshot }
<div class="api-sig"><span class="sig-ns">mew.sync.</span><span class="sig-name">applyHostSnapshot</span><span class="sig-punct">(</span><span class="sig-param">hostSnapshotHex</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewboardcorrectionresult">MewBoardCorrectionResult</a></span></div>
<div class="api-body" markdown="1">

Heal local combat RNG state, unit HP/MaxHP/Shield/Dead, tiles, and facings on the main thread from an authoritative host `MTMB` v1 snapshot.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">hostSnapshotHex</span> <span class="api-type">string</span>: Authoritative host `MTMB` v1 hex snapshot

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewboardcorrectionresult">MewBoardCorrectionResult</a></span> `result`: Reconciliation and convergence report
</div>

!!! warning "Authoritative Host State Only"
    Call `applyHostSnapshot` only with an `MTMB` v1 snapshot captured on the host; it overwrites local unit HP, shields, tiles, facings, and combat RNG words on the main thread.

</div>

#### testInjectDrift {: .api-func-heading #mew-sync-testinjectdrift }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.sync.</span><span class="sig-name">testInjectDrift</span><span class="sig-punct">(</span><br>    <span class="sig-param">actorNameOrHex</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">hpDelta</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">,</span><br>    <span class="sig-param">tileDx</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">,</span><br>    <span class="sig-param">perturbRng</span><span class="sig-punct">:</span> <span class="sig-type">boolean</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Inject controlled local HP/tile/RNG drift on `actorNameOrHex` for automated `BoardSync` convergence tests.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">actorNameOrHex</span> <span class="api-type">string</span>: Target character name or `"0x..."` hex pointer
- <span class="api-param-name">hpDelta</span> <span class="api-type">integer</span>: Signed HP delta to apply (for example `-5`)
- <span class="api-param-name">tileDx</span> <span class="api-type">integer</span>: Horizontal tile offset to shift
- <span class="api-param-name">perturbRng</span> <span class="api-type">boolean</span>: True to perturb the combat RNG state

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when test drift was applied
</div>

</div>

#### applyTestDamage {: .api-func-heading #mew-sync-applytestdamage }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.sync.</span><span class="sig-name">applyTestDamage</span><span class="sig-punct">(</span><br>    <span class="sig-param">attackerNameOrHex</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">targetNameOrHex</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">damage</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Apply deterministic non-speculative physical damage (`CharacterReceiveDamage` with `cant_miss`) for automated live soak verification.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">attackerNameOrHex</span> <span class="api-type">string</span>: Attacker character name or `"0x..."` hex pointer
- <span class="api-param-name">targetNameOrHex</span> <span class="api-type">string</span>: Target character name or `"0x..."` hex pointer
- <span class="api-param-name">damage</span> <span class="api-type">integer</span>: Exact physical damage amount

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when damage call executed
</div>

</div>

## `mew.rng`: Combat Random Number Generator {: #mew-rng }

Inspect, seed, hash, and isolate the combat xoshiro256 RNG so deterministic multiplayer matches stay synchronized.

```lua
local words = mew.rng.get()
if words then
    mod.log("RNG hash=" .. mew.rng.hash() .. " s0=" .. words[1])
end
```

<div class="api-jump-list"><a href="#mew-rng-get">get</a><a href="#mew-rng-set">set</a><a href="#mew-rng-hash">hash</a><a href="#mew-rng-setisolation">setIsolation</a><a href="#mew-rng-getisolation">getIsolation</a><a href="#mew-rng-restoredcount">restoredCount</a></div>

### get {: .api-func-heading #mew-rng-get }
<div class="api-sig"><span class="sig-ns">mew.rng.</span><span class="sig-name">get</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">string[] | nil</span></div>
<div class="api-body" markdown="1">

Read the 4 64-bit state words (`s0..s3`) of the active combat xoshiro256 RNG as 16-char uppercase hex strings, or `nil` if unavailable.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">string[] | nil</span> `words`: 4-element array of 16-char hex strings, or `nil`
</div>

</div>

### set {: .api-func-heading #mew-rng-set }
<div class="api-sig"><span class="sig-ns">mew.rng.</span><span class="sig-name">set</span><span class="sig-punct">(</span><span class="sig-param">h0</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">h1</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">h2</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">h3</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Overwrite the 4 64-bit state words of the combat xoshiro256 RNG to synchronize deterministic multiplayer rolls.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">h0</span> <span class="api-type">string</span>: 64-bit hex word 0
- <span class="api-param-name">h1</span> <span class="api-type">string</span>: 64-bit hex word 1
- <span class="api-param-name">h2</span> <span class="api-type">string</span>: 64-bit hex word 2
- <span class="api-param-name">h3</span> <span class="api-type">string</span>: 64-bit hex word 3

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when all 4 hex words parsed and wrote cleanly
</div>

</div>

### hash {: .api-func-heading #mew-rng-hash }
<div class="api-sig"><span class="sig-ns">mew.rng.</span><span class="sig-name">hash</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">string</span></div>
<div class="api-body" markdown="1">

Compute a 16-character uppercase FNV-1a hex hash of the current combat RNG state for drift comparison.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">string</span> `hexHash`: 16-char uppercase hex RNG digest
</div>

</div>

### setIsolation {: .api-func-heading #mew-rng-setisolation }
<div class="api-sig"><span class="sig-ns">mew.rng.</span><span class="sig-name">setIsolation</span><span class="sig-punct">(</span><span class="sig-param">enabled</span><span class="sig-punct">:</span> <span class="sig-type">boolean</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">nil</span></div>
<div class="api-body" markdown="1">

Enable or disable automatic combat RNG snapshot/restore around non-gameplay dynamic tooltip evaluations.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">enabled</span> <span class="api-type">boolean</span>: True to isolate speculative RNG reads

</div>

</div>

### getIsolation {: .api-func-heading #mew-rng-getisolation }
<div class="api-sig"><span class="sig-ns">mew.rng.</span><span class="sig-name">getIsolation</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Return true when tooltip RNG isolation is currently enabled.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `enabled`: Isolation state
</div>

</div>

### restoredCount {: .api-func-heading #mew-rng-restoredcount }
<div class="api-sig"><span class="sig-ns">mew.rng.</span><span class="sig-name">restoredCount</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Return the total number of times tooltip RNG isolation rolled back a speculative state mutation.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `count`: Cumulative RNG restore count
</div>

</div>

## Data Structures

<div class="api-jump-list"><a href="#struct-mewvec2i">MewVec2i</a><a href="#struct-mewboardsize">MewBoardSize</a><a href="#struct-mewcombatfighter">MewCombatFighter</a><a href="#struct-mewcharacterinspection">MewCharacterInspection</a><a href="#struct-mewcomponentinspection">MewComponentInspection</a><a href="#struct-mewcatdatainspection">MewCatDataInspection</a><a href="#struct-mewimmediatespawnresult">MewImmediateSpawnResult</a><a href="#struct-mewcombathookcounts">MewCombatHookCounts</a><a href="#struct-mewvshookcounts">MewVsHookCounts</a><a href="#struct-mewvsmatchstate">MewVsMatchState</a><a href="#struct-mewarenalayoutresult">MewArenaLayoutResult</a><a href="#struct-mewboardunitsyncstate">MewBoardUnitSyncState</a><a href="#struct-mewboardsnapshot">MewBoardSnapshot</a><a href="#struct-mewboarddiff">MewBoardDiff</a><a href="#struct-mewboardcorrectionresult">MewBoardCorrectionResult</a><a href="#struct-mewportableaction">MewPortableAction</a></div>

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
| `initiative` | <span class="api-type">integer</span> | Turn-order initiative value |
| `manaRegen` | <span class="api-type">integer</span> | Mana regenerated per turn |
| `hpRegen` | <span class="api-type">integer</span> | Hit points regenerated per turn |
| `maxMana` | <span class="api-type">integer</span> | Maximum mana capacity |
| `critChance` | <span class="api-type">number</span> | Critical hit probability (`0.0`..`1.0`) |
| `isChampion` | <span class="api-type">boolean</span> | True when enemy is flagged as a Champion |
| `isElite` | <span class="api-type">boolean</span> | True when enemy is flagged as an Elite |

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
| `isPlayer` *(optional)* | <span class="api-type">boolean</span> | True when player-side cat |
| `isSummon` *(optional)* | <span class="api-type">boolean</span> | True when character is a summoned unit |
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
| `isClone` | <span class="api-type">boolean</span> | True when spawned as a non-persistent session clone (VS/Co-op) |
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

### MewVsHookCounts {: .api-struct-heading #struct-mewvshookcounts }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `beginTurn` | <span class="api-type">integer</span> | Total `combat.beginTurn` hooks observed |
| `endTurn` | <span class="api-type">integer</span> | Total `combat.endTurn` hooks observed |
| `ability` | <span class="api-type">integer</span> | Total `combat.abilityTrigger` hooks observed |
| `enqueueAction` | <span class="api-type">integer</span> | Total `combat.enqueueAction` hooks observed |
| `canceled` | <span class="api-type">integer</span> | Total VS actions canceled by prefix handlers |

</div>

### MewVsMatchState {: .api-struct-heading #struct-mewvsmatchstate }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `active` | <span class="api-type">boolean</span> | True while a VS arena match is running |
| `matchOver` | <span class="api-type">boolean</span> | True once a VS match winner (or draw) has been resolved |
| `isFrozen` | <span class="api-type">boolean</span> | True when post-KO turn scheduling and status upkeep are halted |
| `isClearedIdle` | <span class="api-type">boolean</span> | True when standalone ClearArena() left 0 combatants on the board |
| `shouldHaltTurns` *(optional)* | <span class="api-type">boolean</span> | True whenever TurnControl turn scheduling is paused (isFrozen or isClearedIdle) |
| `mode` | <span class="api-type">string</span> | `"hotseat"`, `"online_host"`, `"online_client"`, `"online_join"`, or `"tournament_ai"` |
| `arenaPreset` *(optional)* | <span class="api-type">string</span> | Active symmetric VS arena preset ID (`"open_pit"`, `"four_pillars"`, `"twin_bridges"`, `"default"`) |
| `arena` *(optional)* | <span class="api-type">string</span> | Alias of `arenaPreset` |
| `p1Count` | <span class="api-type">integer</span> | Initial number of P1 cats spawned |
| `p2Count` | <span class="api-type">integer</span> | Initial number of P2 cats spawned |
| `p1Alive` | <span class="api-type">integer</span> | Currently living P1 cats |
| `p2Alive` | <span class="api-type">integer</span> | Currently living P2 cats |
| `winnerTeam` | <span class="api-type">integer</span> | `0`=ongoing, `1`=P1, `2`=P2, `3`=draw |
| `roundCount` | <span class="api-type">integer</span> | Number of completed VS rounds |
| `humanP2` | <span class="api-type">boolean</span> | True when P2 cats use human `PlayerBrain` control |
| `tournamentAi` | <span class="api-type">boolean</span> | True when both squads use AI `GenericBrain` control |
| `autoEnd` | <span class="api-type">boolean</span> | True when victory automatically exits the battle scene |
| `localFaction` *(optional)* | <span class="api-type">integer</span> | Faction owned by the local client in online VS (`1` or `2`) |
| `summary` *(optional)* | <span class="api-type">string</span> | Human-readable one-line match state summary |

</div>

### MewArenaLayoutResult {: .api-struct-heading #struct-mewarenalayoutresult }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `ok` | <span class="api-type">boolean</span> | True when arena layout applied successfully |
| `preset` | <span class="api-type">string</span> | Applied arena preset ID |
| `arena` | <span class="api-type">string</span> | Alias of `preset` |
| `presetId` *(optional)* | <span class="api-type">string</span> | Canonical preset identifier |
| `boardWidth` | <span class="api-type">integer</span> | Active tactical board width in tiles |
| `boardHeight` | <span class="api-type">integer</span> | Active tactical board height in tiles |
| `propsCleared` | <span class="api-type">integer</span> | Number of default props removed before layout generation |
| `coverSpawned` | <span class="api-type">integer</span> | Number of symmetric cover obstacles spawned |
| `summary` | <span class="api-type">string</span> | Human-readable summary of applied layout |

</div>

### MewBoardUnitSyncState {: .api-struct-heading #struct-mewboardunitsyncstate }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `saveId` | <span class="api-type">string</span> | Decimal save ID or `"~0ULL"` for session clones |
| `name` | <span class="api-type">string</span> | Combatant display name |
| `faction` | <span class="api-type">integer</span> | Combat faction ID (`1`=P1, `2`=P2) |
| `hp` | <span class="api-type">integer</span> | Current hit points |
| `maxHp` | <span class="api-type">integer</span> | Maximum hit points |
| `shield` *(optional)* | <span class="api-type">integer</span> | Current shield value |
| `dead` | <span class="api-type">boolean</span> | True when unit is dead |
| `tileX` | <span class="api-type">integer</span> | Tile X coordinate |
| `tileY` | <span class="api-type">integer</span> | Tile Y coordinate |
| `facingX` | <span class="api-type">integer</span> | Facing X delta (`-1`, `0`, or `1`) |
| `facingY` | <span class="api-type">integer</span> | Facing Y delta (`-1`, `0`, or `1`) |

</div>

### MewBoardSnapshot {: .api-struct-heading #struct-mewboardsnapshot }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `turnNumber` | <span class="api-type">integer</span> | Snapshot turn sequence number |
| `boardHash` | <span class="api-type">string</span> | 16-char uppercase FNV-1a hex board hash |
| `rngHash` | <span class="api-type">string</span> | 16-char uppercase FNV-1a hex digest of the combat RNG state |
| `rngState` *(optional)* | <span class="api-type">integer[] &#124; string[]</span> | 8-word combat xoshiro256 RNG state |
| `units` | <span class="api-type"><a href="#struct-mewboardunitsyncstate">MewBoardUnitSyncState</a>[]</span> | Deterministically sorted combatant sync states |

</div>

### MewBoardDiff {: .api-struct-heading #struct-mewboarddiff }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `inSync` | <span class="api-type">boolean</span> | True when boardHash, rngHash, and all units match |
| `rngMismatch` | <span class="api-type">boolean</span> | True when the combat RNG hash differs from the host snapshot |
| `boardHashMismatch` | <span class="api-type">boolean</span> | True when computed FNV-1a board hash differs |
| `unitCountMismatch` | <span class="api-type">boolean</span> | True when local and host combatant counts differ |
| `driftedUnitCount` | <span class="api-type">integer</span> | Number of units with one or more mismatched fields |
| `diffs` | <span class="api-type">string[]</span> | Human-readable list of drifted unit or RNG fields |
| `summary` | <span class="api-type">string</span> | One-line diff status summary |

</div>

### MewBoardCorrectionResult {: .api-struct-heading #struct-mewboardcorrectionresult }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `applied` | <span class="api-type">boolean</span> | True when host snapshot state was written to live memory |
| `unitsCorrected` | <span class="api-type">integer</span> | Number of units whose HP, shield, tile, or facing was corrected |
| `rngRestored` | <span class="api-type">boolean</span> | True when combat RNG state was overwritten from the host snapshot |
| `hashBefore` | <span class="api-type">string</span> | Local board hash prior to applying host correction |
| `hashAfter` | <span class="api-type">string</span> | Local board hash after applying host correction |
| `targetHash` | <span class="api-type">string</span> | Authoritative host board hash target |
| `boardConverged` *(optional)* | <span class="api-type">boolean</span> | True when `hashAfter == targetHash` |
| `rngConverged` *(optional)* | <span class="api-type">boolean</span> | True when local RNG hash matches host RNG hash after restore |
| `converged` | <span class="api-type">boolean</span> | True when local boardHash and rngHash reconverged to host target |
| `summary` | <span class="api-type">string</span> | Human-readable reconciliation summary |

</div>

### MewPortableAction {: .api-struct-heading #struct-mewportableaction }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `actionKind` | <span class="api-type">integer</span> | Engine `TurnAction` kind (`2`=Ability/Move, `3`=EndTurn) |
| `slotKind` | <span class="api-type">integer</span> | -1=none, 0=move, 1=attack, 2=spell, 3=item, 4=endturn, 5=bonus |
| `slotIndex` | <span class="api-type">integer</span> | 0-based ability slot index within `slotKind` (`-1` if unused) |
| `abilityGonName` | <span class="api-type">string</span> | Portable ability GON name resolved on the remote actor |
| `actorIndex` | <span class="api-type">integer</span> | Deterministic combatant index in sorted board order (`-1` if resolved by saveId) |
| `actorSaveId` | <span class="api-type">string</span> | Actor save ID string or `"~0ULL"` |
| `tileX` | <span class="api-type">integer</span> | Target tile X coordinate |
| `tileY` | <span class="api-type">integer</span> | Target tile Y coordinate |
| `orient` *(optional)* | <span class="api-type">integer</span> | Packed integer orientation encoding `(orientX, orientY)` |
| `orientX` *(optional)* | <span class="api-type">integer</span> | Unpacked orientation X delta |
| `orientY` *(optional)* | <span class="api-type">integer</span> | Unpacked orientation Y delta |
| `facingX` | <span class="api-type">integer</span> | Actor facing X delta at decision time |
| `facingY` | <span class="api-type">integer</span> | Actor facing Y delta at decision time |
| `rngHashBefore` *(optional)* | <span class="api-type">string</span> | Optional pre-action combat RNG hash for drift detection |
| `boardHashBefore` *(optional)* | <span class="api-type">string</span> | Optional pre-action board hash for drift detection |

</div>
