# Custom Classes, GON Data & SWF Assets API

Register custom Lua classes, attach class-scoped combat hooks onto vanilla or NexusMods `.gon` classes, apply runtime GON appends and patches, and register Mewgenics `v1.2` SWF movieclip extensions. See the [Custom Classes & GON Data Guide](../guides/custom_classes.md) for a full walkthrough.

## `mew.classes`: Custom Class Registry & Lua Class SDK {: #mew-classes }

Discover all vanilla, external `.gon`, and Lua classes loaded in `SpawnDatabase`, validate remote cats before spawning, and register declarative custom classes.

<div class="api-jump-list"><a href="#mew-classes-scan">scan</a><a href="#mew-classes-list">list</a><a href="#mew-classes-custom">custom</a><a href="#mew-classes-contenthash">contentHash</a><a href="#mew-classes-isvanilla">isVanilla</a><a href="#mew-classes-has">has</a><a href="#mew-classes-hasability">hasAbility</a><a href="#mew-classes-haspassive">hasPassive</a><a href="#mew-classes-hasitem">hasItem</a><a href="#mew-classes-validatecat">validateCat</a><a href="#mew-classes-getmissingpolicy">getMissingPolicy</a><a href="#mew-classes-setmissingpolicy">setMissingPolicy</a><a href="#mew-classes-register">register</a><a href="#mew-classes-attachhooks">attachHooks</a><a href="#mew-classes-unregister">unregister</a></div>

### Scanning & Compatibility

Inspect loaded classes, abilities, passives, and items, compute matchmaking content hashes, and validate remote cat blobs.

#### scan {: .api-func-heading #mew-classes-scan }
<div class="api-sig"><span class="sig-ns">mew.classes.</span><span class="sig-name">scan</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewclassscanresult">MewClassScanResult</a></span></div>
<div class="api-body" markdown="1">

Scan live `SpawnDatabase` (`classes`, `abilities`, `cat_passives`, `items`) and merge Lua-registered custom classes.

</div>

#### list {: .api-func-heading #mew-classes-list }
<div class="api-sig"><span class="sig-ns">mew.classes.</span><span class="sig-name">list</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewclassentry">MewClassEntry</a>[]</span></div>
<div class="api-body" markdown="1">

List all loaded classes (vanilla, external Mewtator/NexusMods `.gon`, and ModTheMew Lua).

</div>

#### custom {: .api-func-heading #mew-classes-custom }
<div class="api-sig"><span class="sig-ns">mew.classes.</span><span class="sig-name">custom</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">string[]</span></div>
<div class="api-body" markdown="1">

Return sorted IDs of all non-vanilla custom classes currently loaded.

</div>

#### contentHash {: .api-func-heading #mew-classes-contenthash }
<div class="api-sig"><span class="sig-ns">mew.classes.</span><span class="sig-name">contentHash</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">string</span></div>
<div class="api-body" markdown="1">

Return deterministic multiplayer content fingerprint (`"vanilla"` or `"modded:<12-hex>"`).

</div>

#### isVanilla {: .api-func-heading #mew-classes-isvanilla }
<div class="api-sig"><span class="sig-ns">mew.classes.</span><span class="sig-name">isVanilla</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Return true when zero custom classes are loaded.

</div>

#### has {: .api-func-heading #mew-classes-has }
<div class="api-sig"><span class="sig-ns">mew.classes.</span><span class="sig-name">has</span><span class="sig-punct">(</span><span class="sig-param">classId</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Return true when `classId` exists in vanilla base classes, live `SpawnDatabase`, or Lua registry.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">classId</span> <span class="api-type">string</span>: Class/collar identifier (case-insensitive)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `exists`: True when class is loaded
</div>

</div>

#### hasAbility {: .api-func-heading #mew-classes-hasability }
<div class="api-sig"><span class="sig-ns">mew.classes.</span><span class="sig-name">hasAbility</span><span class="sig-punct">(</span><span class="sig-param">abilityName</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Return true when `abilityName` exists in live `SpawnDatabase`.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">abilityName</span> <span class="api-type">string</span>: Ability GON identifier

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `exists`: True when ability exists
</div>

</div>

#### hasPassive {: .api-func-heading #mew-classes-haspassive }
<div class="api-sig"><span class="sig-ns">mew.classes.</span><span class="sig-name">hasPassive</span><span class="sig-punct">(</span><span class="sig-param">passiveName</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Return true when `passiveName` exists in live `SpawnDatabase`.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">passiveName</span> <span class="api-type">string</span>: Passive GON identifier

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `exists`: True when passive exists
</div>

</div>

#### hasItem {: .api-func-heading #mew-classes-hasitem }
<div class="api-sig"><span class="sig-ns">mew.classes.</span><span class="sig-name">hasItem</span><span class="sig-punct">(</span><span class="sig-param">itemName</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Return true when `itemName` exists in live `SpawnDatabase`.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">itemName</span> <span class="api-type">string</span>: Equipment/item GON identifier

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `exists`: True when item exists
</div>

</div>

#### validateCat {: .api-func-heading #mew-classes-validatecat }
<div class="api-sig"><span class="sig-ns">mew.classes.</span><span class="sig-name">validateCat</span><span class="sig-punct">(</span><span class="sig-param">catIdOrBlobHex</span><span class="sig-punct">:</span> <span class="sig-type">integer | string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewcatcompatreport">MewCatCompatReport</a></span></div>
<div class="api-body" markdown="1">

Validate a local save `catId` or remote raw v19 `CatData` blob hex string against live `SpawnDatabase`.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">catIdOrBlobHex</span> <span class="api-type">integer | string</span>: Local SQLite `catId` or remote raw LZ4 v19 hex blob

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewcatcompatreport">MewCatCompatReport</a></span> `report`: Detailed missing-class/ability/passive/item compatibility report
</div>

</div>

#### getMissingPolicy {: .api-func-heading #mew-classes-getmissingpolicy }
<div class="api-sig"><span class="sig-ns">mew.classes.</span><span class="sig-name">getMissingPolicy</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">"warn" | "strict" | string</span></div>
<div class="api-body" markdown="1">

Return current pre-spawn missing-class policy (`"warn"` or `"strict"`).

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">"warn" | "strict" | string</span> `policy`: Active pre-spawn policy
</div>

</div>

#### setMissingPolicy {: .api-func-heading #mew-classes-setmissingpolicy }
<div class="api-sig"><span class="sig-ns">mew.classes.</span><span class="sig-name">setMissingPolicy</span><span class="sig-punct">(</span><span class="sig-param">policy</span><span class="sig-punct">:</span> <span class="sig-type">"warn" | "strict"</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Set pre-spawn missing-class policy (`"warn"` logs + emits `classes.missingModDetected`; `"strict"` blocks spawning unsafe blobs).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">policy</span> <span class="api-type">"warn" | "strict"</span>: Policy mode (`"warn"` or `"strict"`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when policy updated
</div>

</div>

### Registration & Class-Scoped Hooks

Register declarative Lua custom classes or attach lifecycle hooks onto any existing class.

#### register {: .api-func-heading #mew-classes-register }
<div class="api-sig"><span class="sig-ns">mew.classes.</span><span class="sig-name">register</span><span class="sig-punct">(</span><span class="sig-param">spec</span><span class="sig-punct">:</span> <span class="sig-type"><a href="#struct-mewcustomclassspec">MewCustomClassSpec</a></span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean, table | string</span></div>
<div class="api-body" markdown="1">

Register a declarative Lua custom class (injecting GON/SWF via `GonInjector` + binding class-scoped combat hooks).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">spec</span> <span class="api-type"><a href="#struct-mewcustomclassspec">MewCustomClassSpec</a></span>: Custom class definition table (`id`, `gon`, `abilitiesGon`, `hooks`, etc.)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">boolean</span> `ok`
2. <span class="api-type">table | string</span> `entryOrError`

</div>

```lua
local ok, entry = mew.classes.register({
    id = "Chronomancer",
    displayName = "Chronomancer",
    gon = [[
        Chronomancer {
            meta { name "Chronomancer" description "Controls turn tempo." }
            attack_pool [ BasicMelee_Fighter ]
            ability_pool [ ChronoPulse ]
        }
    ]],
    hooks = {
        onBeginTurn = function(ctx)
            if not ctx.charPtr or ctx.charPtr == "0x0" then return end
            mew.combat.setMana(ctx.charPtr, (mew.combat.mana(ctx.charPtr) or 0) + 1)
        end,
    },
})
```

</div>

#### attachHooks {: .api-func-heading #mew-classes-attachhooks }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.classes.</span><span class="sig-name">attachHooks</span><span class="sig-punct">(</span><br>    <span class="sig-param">classId</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">hooks</span><span class="sig-punct">:</span> <span class="sig-type"><a href="#struct-mewcustomclasshooks">MewCustomClassHooks</a></span><span class="sig-punct">,</span><br>    <span class="sig-param">priority?</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean, integer[] | string</span></div>
<div class="api-body" markdown="1">

Attach class-scoped Lua combat hooks onto ANY existing class (vanilla, external NexusMods `.gon`, or Lua class).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">classId</span> <span class="api-type">string</span>: Class/collar ID or `"*"`
- <span class="api-param-name">hooks</span> <span class="api-type"><a href="#struct-mewcustomclasshooks">MewCustomClassHooks</a></span>: Map of lifecycle hook callbacks (`onBeginTurn`, `onDealDamage`, `onCrit`, etc.)
- <span class="api-param-name">priority</span> <span class="api-type">integer</span> *(optional)*: EventBus priority (default `90`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">boolean</span> `ok`
2. <span class="api-type">integer[] | string</span> `subscriptionIdsOrError`

</div>

!!! tip "Hook Existing Community Classes"
    `attachHooks` works on vanilla classes, Lua custom classes, and external NexusMods `.gon` classes without modifying their GON files.

</div>

#### unregister {: .api-func-heading #mew-classes-unregister }
<div class="api-sig"><span class="sig-ns">mew.classes.</span><span class="sig-name">unregister</span><span class="sig-punct">(</span><span class="sig-param">classId</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Unregister a Lua custom class and clear its GON/SWF/EventBus hooks cleanly.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">classId</span> <span class="api-type">string</span>: Class ID to unregister

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `removed`: True if class existed and was removed
</div>

</div>

## `mew.gon`: Runtime `.gon.append` / `.gon.patch` & Live GON Reader {: #mew-gon }

Append new definitions or patch existing keys inside virtual GON files at runtime, and inspect decoded GON trees directly as Lua tables (including `v1.2`'s `butch_quest_config` and `butch_quest_rewards` tables).

```lua
mew.gon.append("data/abilities/abilities.gon", [[
    SparkBolt {
        name "Spark Bolt"
        mana_cost 2
    }
]])
mew.gon.applyLive()
```

<div class="api-jump-list"><a href="#mew-gon-append">append</a><a href="#mew-gon-patch">patch</a><a href="#mew-gon-get">get</a><a href="#mew-gon-list">list</a><a href="#mew-gon-applylive">applyLive</a><a href="#mew-gon-status">status</a></div>

### append {: .api-func-heading #mew-gon-append }
<div class="api-sig"><span class="sig-ns">mew.gon.</span><span class="sig-name">append</span><span class="sig-punct">(</span><span class="sig-param">targetGonPath</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">gonSnippet</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Register a runtime `.gon.append` snippet applied during resource decode and live `SpawnDatabase` reload.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">targetGonPath</span> <span class="api-type">string</span>: Virtual GON path such as `"data/abilities.gon"`
- <span class="api-param-name">gonSnippet</span> <span class="api-type">string</span>: Raw GON text to append

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `registrationId`: Handle for the registered append entry
</div>

!!! note "Live Reload vs Resource Load"
    Appends registered during mod startup apply automatically as GON files load. If you register an append after the game has loaded `SpawnDatabase`, call [`mew.gon.applyLive`](#mew-gon-applylive) to merge pending entries immediately.

</div>

### patch {: .api-func-heading #mew-gon-patch }
<div class="api-sig"><span class="sig-ns">mew.gon.</span><span class="sig-name">patch</span><span class="sig-punct">(</span><span class="sig-param">targetGonPath</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">gonSnippet</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Register a runtime `.gon.patch` / merge snippet.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">targetGonPath</span> <span class="api-type">string</span>: Virtual GON path to patch
- <span class="api-param-name">gonSnippet</span> <span class="api-type">string</span>: Raw GON patch snippet to merge into existing keys

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `registrationId`: Handle for the registered patch entry
</div>

</div>

### get {: .api-func-heading #mew-gon-get }
<div class="api-sig"><span class="sig-ns">mew.gon.</span><span class="sig-name">get</span><span class="sig-punct">(</span><span class="sig-param">virtualPath</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">, </span><span class="sig-param">maxDepth?</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">table | nil</span></div>
<div class="api-body" markdown="1">

Inspect a live decoded `GonObject` tree in memory as a Lua table.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">virtualPath</span> <span class="api-type">string</span>: Virtual GON path (for example `"data/classes/classes.gon"`)
- <span class="api-param-name">maxDepth</span> <span class="api-type">integer</span> *(optional)*: Maximum recursion depth (default `4`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">table | nil</span> `tree`: Decoded Lua table representation, or `nil` if not loaded
</div>

</div>

### list {: .api-func-heading #mew-gon-list }
<div class="api-sig"><span class="sig-ns">mew.gon.</span><span class="sig-name">list</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">table[]</span></div>
<div class="api-body" markdown="1">

List all registered runtime GON append/patch entries.

</div>

### applyLive {: .api-func-heading #mew-gon-applylive }
<div class="api-sig"><span class="sig-ns">mew.gon.</span><span class="sig-name">applyLive</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Apply pending runtime GON patches immediately to live `SpawnDatabase` tables.

</div>

### status {: .api-func-heading #mew-gon-status }
<div class="api-sig"><span class="sig-ns">mew.gon.</span><span class="sig-name">status</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">string</span></div>
<div class="api-body" markdown="1">

Return human-readable `GonInjector` hook and patch status.

</div>

## `mew.assets`: Runtime SWF & `v1.2` Asset Extension Registry {: #mew-assets }

Register custom SWF overrides and Mewgenics `v1.2` unnamed movieclip extensions dynamically from Lua mods.

```lua
mew.assets.appendSwf("mods/my_mod/chronomancer_icons.swf|ChronoIcon")
```

### appendSwf {: .api-func-heading #mew-assets-appendswf }
<div class="api-sig"><span class="sig-ns">mew.assets.</span><span class="sig-name">appendSwf</span><span class="sig-punct">(</span><span class="sig-param">swfSpec</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Register a runtime SWF override or `v1.2` `"file.swf|ID"` unnamed movieclip extension.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">swfSpec</span> <span class="api-type">string</span>: SWF file path or `"file.swf|ID"` spec string

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `registrationId`: Handle for the registered SWF entry
</div>

</div>

### registerSwf {: .api-func-heading #mew-assets-registerswf }
<div class="api-sig"><span class="sig-ns">mew.assets.</span><span class="sig-name">registerSwf</span><span class="sig-punct">(</span><span class="sig-param">swfSpec</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Alias of `mew.assets.appendSwf`.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">swfSpec</span> <span class="api-type">string</span>: SWF file path or `"file.swf|ID"` spec string

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `registrationId`: Handle for the registered SWF entry
</div>

</div>

### list {: .api-func-heading #mew-assets-list }
<div class="api-sig"><span class="sig-ns">mew.assets.</span><span class="sig-name">list</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">table[]</span></div>
<div class="api-body" markdown="1">

List all registered runtime SWF extensions.

</div>

## Data Structures

<div class="api-jump-list"><a href="#struct-mewclassscanresult">MewClassScanResult</a><a href="#struct-mewclassentry">MewClassEntry</a><a href="#struct-mewcatcompatreport">MewCatCompatReport</a><a href="#struct-mewcustomclassspec">MewCustomClassSpec</a><a href="#struct-mewcustomclasshooks">MewCustomClassHooks</a></div>

### MewClassScanResult {: .api-struct-heading #struct-mewclassscanresult }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `spawnDbReady` | <span class="api-type">boolean</span> | True once live `SpawnDatabase` tables have been scanned |
| `contentHash` | <span class="api-type">string</span> | `"vanilla"` when zero custom classes are loaded, or `"modded:<12-hex>"` |
| `isVanilla` | <span class="api-type">boolean</span> | True when zero custom classes are present |
| `vanillaCount` | <span class="api-type">integer</span> | Number of built-in Mewgenics classes loaded |
| `customCount` | <span class="api-type">integer</span> | Number of non-vanilla custom classes loaded (`.gon` + Lua) |
| `totalClasses` | <span class="api-type">integer</span> | Total classes known |
| `abilityCount` | <span class="api-type">integer</span> | Total live abilities in `SpawnDatabase` |
| `passiveCount` | <span class="api-type">integer</span> | Total live passives/mutations in `SpawnDatabase` |
| `itemCount` | <span class="api-type">integer</span> | Total live items in `SpawnDatabase` |
| `customClasses` | <span class="api-type">string[]</span> | Sorted custom class IDs |
| `allClasses` | <span class="api-type">string[]</span> | Sorted list of all loaded class IDs |
| `luaClasses` | <span class="api-type">string[]</span> | Sorted list of Lua-registered class IDs |

</div>

### MewClassEntry {: .api-struct-heading #struct-mewclassentry }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `id` | <span class="api-type">string</span> | Class/collar ID (for example `"Fighter"`, `"Tactician"`, `"Chronomancer"`) |
| `displayName` | <span class="api-type">string</span> | Human-readable class label |
| `description` | <span class="api-type">string</span> | Optional class description |
| `baseClass` | <span class="api-type">string</span> | Base/fallback collar hint |
| `source` | <span class="api-type">"vanilla" &#124; "external_gon" &#124; "lua_mod" &#124; string</span> | Origin of this class definition |
| `ownerMod` | <span class="api-type">string</span> | Owning mod ID (`"game"`, `"external_mod"`, or Lua mod ID) |
| `version` | <span class="api-type">string</span> | Optional version string |
| `author` | <span class="api-type">string</span> | Optional author string |
| `hasHooks` | <span class="api-type">boolean</span> | True if Lua combat hooks are attached to this class |

</div>

### MewCatCompatReport {: .api-struct-heading #struct-mewcatcompatreport }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `compatible` | <span class="api-type">boolean</span> | True when collar, abilities, passives, and items exist locally |
| `parseOk` | <span class="api-type">boolean</span> | True when raw v19 CatData binary blob parsed cleanly |
| `spawnDbChecked` | <span class="api-type">boolean</span> | True when live `SpawnDatabase` was available during validation |
| `catName` | <span class="api-type">string</span> | Parsed cat display name |
| `collar` | <span class="api-type">string</span> | Parsed cat collar/class name |
| `isCustomClass` | <span class="api-type">boolean</span> | True when `collar` is not one of the 14 vanilla base classes |
| `missingClasses` | <span class="api-type">string[]</span> | Unknown custom classes not present locally |
| `missingAbilities` | <span class="api-type">string[]</span> | Unknown abilities not present in local `SpawnDatabase` |
| `missingPassives` | <span class="api-type">string[]</span> | Unknown passives not present in local `SpawnDatabase` |
| `missingItems` | <span class="api-type">string[]</span> | Unknown equipment items not present in local `SpawnDatabase` |
| `summary` | <span class="api-type">string</span> | Human-readable compatibility summary |

</div>

### MewCustomClassSpec {: .api-struct-heading #struct-mewcustomclassspec }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `id` | <span class="api-type">string</span> | Unique custom class/collar ID (1..32 alphanumeric/`_`/`-` chars) |
| `displayName` *(optional)* | <span class="api-type">string</span> | Optional display name |
| `description` *(optional)* | <span class="api-type">string</span> | Optional description |
| `baseClass` *(optional)* | <span class="api-type">string</span> | Optional base/fallback collar name (default `"Colorless"`) |
| `author` *(optional)* | <span class="api-type">string</span> | Optional author |
| `version` *(optional)* | <span class="api-type">string</span> | Optional version |
| `priority` *(optional)* | <span class="api-type">integer</span> | EventBus priority for attached class hooks (default `90`) |
| `gon` *(optional)* | <span class="api-type">string</span> | Optional `data/classes/classes.gon` append snippet |
| `classesGon` *(optional)* | <span class="api-type">string</span> | Alias of `gon` |
| `abilitiesGon` *(optional)* | <span class="api-type">string</span> | Optional `data/abilities/abilities.gon` append snippet |
| `abilityPoolsGon` *(optional)* | <span class="api-type">string</span> | Optional `data/ability_pools.gon` append snippet |
| `passivesGon` *(optional)* | <span class="api-type">string</span> | Optional `data/passives/cat_passives.gon` append snippet |
| `passivePoolsGon` *(optional)* | <span class="api-type">string</span> | Optional `data/passive_pools.gon` append snippet |
| `itemsGon` *(optional)* | <span class="api-type">string</span> | Optional `data/items/items.gon` append snippet |
| `tooltipsGon` *(optional)* | <span class="api-type">string</span> | Optional `data/keyword_tooltips.gon` append snippet |
| `swf` *(optional)* | <span class="api-type">string &#124; string[]</span> | Optional SWF path(s) or `v1.2` <code>"file.swf&#124;ID"</code> append specs |
| `hooks` *(optional)* | <span class="api-type"><a href="#struct-mewcustomclasshooks">MewCustomClassHooks</a></span> | Optional class-scoped combat hooks |

</div>

### MewCustomClassHooks {: .api-struct-heading #struct-mewcustomclasshooks }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `onBeginTurn` *(optional)* | <span class="api-type">fun(ctx: <a href="../events/#struct-beginturnevent">BeginTurnEvent</a>, fighter: <a href="../combat/#struct-mewcharacterinspection">MewCharacterInspection</a> &#124; nil)</span> | Postfix hook invoked when a cat of this class begins its turn |
| `onEndTurn` *(optional)* | <span class="api-type">fun(ctx: <a href="../events/#struct-endturnevent">EndTurnEvent</a>, fighter: <a href="../combat/#struct-mewcharacterinspection">MewCharacterInspection</a> &#124; nil)</span> | Postfix hook invoked when a cat of this class ends its turn |
| `onDealDamage` *(optional)* | <span class="api-type">fun(ctx: <a href="../events/#struct-receivedamageevent">ReceiveDamageEvent</a>, attacker: <a href="../combat/#struct-mewcharacterinspection">MewCharacterInspection</a> &#124; nil, target: <a href="../combat/#struct-mewcharacterinspection">MewCharacterInspection</a> &#124; nil): boolean &#124; nil</span> | Prefix hook invoked when a cat of this class deals damage (mutable/cancellable) |
| `onReceiveDamage` *(optional)* | <span class="api-type">fun(ctx: <a href="../events/#struct-receivedamageevent">ReceiveDamageEvent</a>, target: <a href="../combat/#struct-mewcharacterinspection">MewCharacterInspection</a> &#124; nil, attacker: <a href="../combat/#struct-mewcharacterinspection">MewCharacterInspection</a> &#124; nil): boolean &#124; nil</span> | Prefix hook invoked when a cat of this class takes damage (mutable/cancellable) |
| `onHeal` *(optional)* | <span class="api-type">fun(ctx: <a href="../events/#struct-combathealevent">CombatHealEvent</a>, target: <a href="../combat/#struct-mewcharacterinspection">MewCharacterInspection</a> &#124; nil, source: <a href="../combat/#struct-mewcharacterinspection">MewCharacterInspection</a> &#124; nil)</span> | Postfix hook invoked when a cat of this class is healed |
| `onCrit` *(optional)* | <span class="api-type">fun(ctx: <a href="../events/#struct-receivedamageevent">ReceiveDamageEvent</a>, attacker: <a href="../combat/#struct-mewcharacterinspection">MewCharacterInspection</a> &#124; nil, target: <a href="../combat/#struct-mewcharacterinspection">MewCharacterInspection</a> &#124; nil)</span> | Postfix hook invoked when a cat of this class lands a critical hit |
| `onMiss` *(optional)* | <span class="api-type">fun(ctx: <a href="../events/#struct-receivedamageevent">ReceiveDamageEvent</a>, attacker: <a href="../combat/#struct-mewcharacterinspection">MewCharacterInspection</a> &#124; nil, target: <a href="../combat/#struct-mewcharacterinspection">MewCharacterInspection</a> &#124; nil)</span> | Postfix hook invoked when an attack by this class misses |
| `onMove` *(optional)* | <span class="api-type">fun(ctx: <a href="../events/#struct-combatmoveevent">CombatMoveEvent</a>, fighter: <a href="../combat/#struct-mewcharacterinspection">MewCharacterInspection</a> &#124; nil)</span> | Postfix hook invoked after a cat of this class moves to a tile |
| `onFacingChanged` *(optional)* | <span class="api-type">fun(ctx: <a href="../events/#struct-combatfacingchangedevent">CombatFacingChangedEvent</a>, fighter: <a href="../combat/#struct-mewcharacterinspection">MewCharacterInspection</a> &#124; nil)</span> | Postfix hook invoked after a cat of this class changes facing |
| `onSpawn` *(optional)* | <span class="api-type">fun(ctx: <a href="../events/#struct-spawncharacterevent">SpawnCharacterEvent</a>, fighter: <a href="../combat/#struct-mewcharacterinspection">MewCharacterInspection</a> &#124; nil)</span> | Postfix hook invoked when a cat of this class spawns onto the battle board |
| `onApplyStatus` *(optional)* | <span class="api-type">fun(ctx: <a href="../events/#struct-applystatusevent">ApplyStatusEvent</a>, target: <a href="../combat/#struct-mewcharacterinspection">MewCharacterInspection</a> &#124; nil): boolean &#124; nil</span> | Prefix hook invoked before a status effect is applied to this class (mutable/cancellable) |
| `onAbilityTrigger` *(optional)* | <span class="api-type">fun(ctx: <a href="../events/#struct-abilitytriggerevent">AbilityTriggerEvent</a>, actor: <a href="../combat/#struct-mewcharacterinspection">MewCharacterInspection</a> &#124; nil): boolean &#124; nil</span> | Prefix hook invoked before this class triggers an ability (mutable/cancellable) |
| `onCharacterDie` *(optional)* | <span class="api-type">fun(ctx: <a href="../events/#struct-characterdieevent">CharacterDieEvent</a>, fighter: <a href="../combat/#struct-mewcharacterinspection">MewCharacterInspection</a> &#124; nil): boolean &#124; nil</span> | Prefix hook invoked before a cat of this class dies (cancellable via `ctx.reviveHp`) |

</div>
