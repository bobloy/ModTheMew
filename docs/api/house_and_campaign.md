# House, Cattery, Save Cats & Campaign API

Read and edit live House resources, inspect breeding traits and toggle `noBreed` flags, query the SQLite `.sav` cat roster safely, apply House-guarded Prestige boosts, and read campaign progression state.

## `mew.house`: Live House Economy, Cattery Breeding Flags & Day Control {: #mew-house }

Interact with live House resource counters and cattery cats while in the House scene. Resource setters synchronize the House HUD automatically.

```lua
if mew.house.isAvailable() then
    mod.log("House Gold: " .. mew.house.gold() .. ", Food: " .. mew.house.food())
end
```

<div class="api-jump-list"><a href="#mew-house-isavailable">isAvailable</a><a href="#mew-house-gold">gold</a><a href="#mew-house-setgold">setGold</a><a href="#mew-house-addgold">addGold</a><a href="#mew-house-food">food</a><a href="#mew-house-setfood">setFood</a><a href="#mew-house-addfood">addFood</a><a href="#mew-house-blankcollars">blankCollars</a><a href="#mew-house-setblankcollars">setBlankCollars</a><a href="#mew-house-storageupgrades">storageUpgrades</a><a href="#mew-house-cats">cats</a><a href="#mew-house-setnobreed">setNoBreed</a><a href="#mew-house-passday">passDay</a><a href="#mew-house-state">state</a></div>

### Economy & Inventory

Read and adjust live House coins, food, blank collars, storage upgrades, and consolidated House state.

#### isAvailable {: .api-func-heading #mew-house-isavailable }
<div class="api-sig"><span class="sig-ns">mew.house.</span><span class="sig-name">isAvailable</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Return true when live House inventory is readable in memory.

</div>

#### gold {: .api-func-heading #mew-house-gold }
<div class="api-sig"><span class="sig-ns">mew.house.</span><span class="sig-name">gold</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Read live House coin/gold balance.

</div>

#### setGold {: .api-func-heading #mew-house-setgold }
<div class="api-sig"><span class="sig-ns">mew.house.</span><span class="sig-name">setGold</span><span class="sig-punct">(</span><span class="sig-param">value</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Set live House coin/gold balance and sync House HUD counter.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">value</span> <span class="api-type">integer</span>: New coin balance

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when written
</div>

</div>

#### addGold {: .api-func-heading #mew-house-addgold }
<div class="api-sig"><span class="sig-ns">mew.house.</span><span class="sig-name">addGold</span><span class="sig-punct">(</span><span class="sig-param">delta</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Add (or subtract) House coins and return the new balance.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">delta</span> <span class="api-type">integer</span>: Signed coin adjustment (clamped at `>= 0`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `newGold`: Updated House coin balance
</div>

</div>

#### food {: .api-func-heading #mew-house-food }
<div class="api-sig"><span class="sig-ns">mew.house.</span><span class="sig-name">food</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Read live House food count.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `food`: Current food count
</div>

</div>

#### setFood {: .api-func-heading #mew-house-setfood }
<div class="api-sig"><span class="sig-ns">mew.house.</span><span class="sig-name">setFood</span><span class="sig-punct">(</span><span class="sig-param">value</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Set live House food count and sync House HUD counter.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">value</span> <span class="api-type">integer</span>: New food count

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when written
</div>

</div>

#### addFood {: .api-func-heading #mew-house-addfood }
<div class="api-sig"><span class="sig-ns">mew.house.</span><span class="sig-name">addFood</span><span class="sig-punct">(</span><span class="sig-param">delta</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Add (or subtract) House food and return the new count.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">delta</span> <span class="api-type">integer</span>: Signed food adjustment (clamped at `>= 0`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `newFood`: Updated House food count
</div>

</div>

#### blankCollars {: .api-func-heading #mew-house-blankcollars }
<div class="api-sig"><span class="sig-ns">mew.house.</span><span class="sig-name">blankCollars</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Read blank collar count.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `collars`: Current blank collar count
</div>

</div>

#### setBlankCollars {: .api-func-heading #mew-house-setblankcollars }
<div class="api-sig"><span class="sig-ns">mew.house.</span><span class="sig-name">setBlankCollars</span><span class="sig-punct">(</span><span class="sig-param">value</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Set blank collar count.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">value</span> <span class="api-type">integer</span>: New blank collar count

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when written
</div>

</div>

#### storageUpgrades {: .api-func-heading #mew-house-storageupgrades }
<div class="api-sig"><span class="sig-ns">mew.house.</span><span class="sig-name">storageUpgrades</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Read storage upgrade count.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `upgrades`: Storage upgrade level
</div>

</div>

#### state {: .api-func-heading #mew-house-state }
<div class="api-sig"><span class="sig-ns">mew.house.</span><span class="sig-name">state</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewhousestate">MewHouseState</a></span></div>
<div class="api-body" markdown="1">

Return consolidated live House economy & singleton state.

</div>

### Cattery & Day Progression

Inspect live cattery cats with breeding traits, toggle breeding protection, and advance to the next day.

#### cats {: .api-func-heading #mew-house-cats }
<div class="api-sig"><span class="sig-ns">mew.house.</span><span class="sig-name">cats</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewhousecatinfo">MewHouseCatInfo</a>[]</span></div>
<div class="api-body" markdown="1">

Return all live cattery cats including breeding traits (`noBreed`, `fertility`, `inbreeding`, `libido`, `sexuality`, `aggression`).

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewhousecatinfo">MewHouseCatInfo</a>[]</span> `cats`: Live cattery cat entries
</div>

</div>

#### setNoBreed {: .api-func-heading #mew-house-setnobreed }
<div class="api-sig"><span class="sig-ns">mew.house.</span><span class="sig-name">setNoBreed</span><span class="sig-punct">(</span><span class="sig-param">catId</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">, </span><span class="sig-param">blocked</span><span class="sig-punct">:</span> <span class="sig-type">boolean</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean, string</span></div>
<div class="api-body" markdown="1">

Toggle breeding protection on a live cat by `catId` (enabling pure-Lua BreedControl mods).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">catId</span> <span class="api-type">integer</span>: Save cat ID of the target cattery cat
- <span class="api-param-name">blocked</span> <span class="api-type">boolean</span>: True to prevent breeding, false to allow breeding

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">boolean</span> `ok`
2. <span class="api-type">string</span> `message`

</div>

```lua
mod.postfix("house.beginDay", function()
    for _, cat in ipairs(mew.house.cats()) do
        if (cat.inbreeding or 0) > 0.25 and not cat.noBreed then
            mew.house.setNoBreed(cat.catId, true)
        end
    end
end)
```

</div>

#### passDay {: .api-func-heading #mew-house-passday }
<div class="api-sig"><span class="sig-ns">mew.house.</span><span class="sig-name">passDay</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean, string</span></div>
<div class="api-body" markdown="1">

Advance to the next day safely on the main game thread (strictly while `activeScene == "House"`).

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">boolean</span> `ok`
2. <span class="api-type">string</span> `message`

</div>

</div>

## `mew.cats`: Read-Only SQLite `.sav` Cat Database {: #mew-cats }

Read cat records and raw LZ4 v19 cat blobs directly from the active SQLite `.sav` file without ever writing to the save.

```lua
local retired = mew.cats.retired()
mod.log("Found " .. tostring(#retired) .. " VS-eligible retired cats")
```

<div class="api-jump-list"><a href="#mew-cats-savepath">savePath</a><a href="#mew-cats-count">count</a><a href="#mew-cats-list">list</a><a href="#mew-cats-retired">retired</a><a href="#mew-cats-get">get</a><a href="#mew-cats-byname">byName</a><a href="#mew-cats-rawblobhex">rawBlobHex</a></div>

### savePath {: .api-func-heading #mew-cats-savepath }
<div class="api-sig"><span class="sig-ns">mew.cats.</span><span class="sig-name">savePath</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">string | nil</span></div>
<div class="api-body" markdown="1">

Return the resolved filesystem path to the active Mewgenics SQLite `.sav` file, or `nil` if no save is detected.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">string | nil</span> `path`: Absolute path to the `.sav` file
</div>

</div>

### count {: .api-func-heading #mew-cats-count }
<div class="api-sig"><span class="sig-ns">mew.cats.</span><span class="sig-name">count</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Return the total number of cat records stored in the active SQLite `.sav` database.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `count`: Total cats in save file
</div>

</div>

### list {: .api-func-heading #mew-cats-list }
<div class="api-sig"><span class="sig-ns">mew.cats.</span><span class="sig-name">list</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewsavecat">MewSaveCat</a>[]</span></div>
<div class="api-body" markdown="1">

Read and decompress all cats from the active SQLite `.sav` file (read-only; never mutates the save).

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewsavecat">MewSaveCat</a>[]</span> `cats`: Array of all save cats
</div>

</div>

### retired {: .api-func-heading #mew-cats-retired }
<div class="api-sig"><span class="sig-ns">mew.cats.</span><span class="sig-name">retired</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewsavecat">MewSaveCat</a>[]</span></div>
<div class="api-body" markdown="1">

Return all living, retired, non-donated, non-trashed cats eligible for VS, Tournament, and Prestige Gauntlet squads.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewsavecat">MewSaveCat</a>[]</span> `retiredCats`: Eligible retired cats
</div>

</div>

### get {: .api-func-heading #mew-cats-get }
<div class="api-sig"><span class="sig-ns">mew.cats.</span><span class="sig-name">get</span><span class="sig-punct">(</span><span class="sig-param">id</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewsavecat">MewSaveCat</a> | nil</span></div>
<div class="api-body" markdown="1">

Look up a single save cat by its SQLite numeric `id`, returning `nil` if absent.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">id</span> <span class="api-type">integer</span>: SQLite `cats.key` save ID

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewsavecat">MewSaveCat</a> | nil</span> `cat`: Matching cat record or `nil`
</div>

</div>

### byName {: .api-func-heading #mew-cats-byname }
<div class="api-sig"><span class="sig-ns">mew.cats.</span><span class="sig-name">byName</span><span class="sig-punct">(</span><span class="sig-param">name</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewsavecat">MewSaveCat</a> | nil</span></div>
<div class="api-body" markdown="1">

Find the first save cat matching `name` exactly, returning `nil` if not found.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">name</span> <span class="api-type">string</span>: Exact cat display name

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewsavecat">MewSaveCat</a> | nil</span> `cat`: Matching cat record or `nil`
</div>

</div>

### rawBlobHex {: .api-func-heading #mew-cats-rawblobhex }
<div class="api-sig"><span class="sig-ns">mew.cats.</span><span class="sig-name">rawBlobHex</span><span class="sig-punct">(</span><span class="sig-param">catId</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">string | nil</span></div>
<div class="api-body" markdown="1">

Read a cat's raw LZ4 v19 `CatData` blob from the local SQLite `.sav` and return it as uppercase hex (`nil` if not found).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">catId</span> <span class="api-type">integer</span>: SQLite `cats.key` save ID

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">string | nil</span> `blobHex`: Uppercase hex LZ4 v19 cat blob or `nil`
</div>

</div>

## `mew.liveCats`: Live In-Memory CatDB & Safe Prestige Boosts {: #mew-livecats }

Inspect live `CatDB` records in memory (including separated base, bonus, and injury stats) and apply automatic-backup-protected Prestige boosts strictly while in the House.

### list {: .api-func-heading #mew-livecats-list }
<div class="api-sig"><span class="sig-ns">mew.liveCats.</span><span class="sig-name">list</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewlivecat">MewLiveCat</a>[]</span></div>
<div class="api-body" markdown="1">

Read all cats currently loaded in live game memory (`CatDB`), including base, bonus, injury, and total stats.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewlivecat">MewLiveCat</a>[]</span> `liveCats`: Array of in-memory cat snapshots
</div>

</div>

### applyPrestigeBoost {: .api-func-heading #mew-livecats-applyprestigeboost }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.liveCats.</span><span class="sig-name">applyPrestigeBoost</span><span class="sig-punct">(</span><br>    <span class="sig-param">catId</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">,</span><br>    <span class="sig-param">statNameOrIndex</span><span class="sig-punct">:</span> <span class="sig-type">"str" | "dex" | "con" | "int" | "spd" | "cha" | "lck" | integer</span><span class="sig-punct">,</span><br>    <span class="sig-param">delta?</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean, string, string</span></div>
<div class="api-body" markdown="1">

Safely apply a capped (`delta` in `{-1, +1}`) breeding-inheritable Prestige base-stat boost (clamped `[1..20]`) to a living retired cat strictly while in the `"House"` scene. Automatically backs up the active `.sav` into `mod_storage/backups/` before mutating memory and aborts if backup fails.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">catId</span> <span class="api-type">integer</span>: SQLite / CatData save ID of the living retired cat
- <span class="api-param-name">statNameOrIndex</span> <span class="api-type">"str" | "dex" | "con" | "int" | "spd" | "cha" | "lck" | integer</span>: Stat name or 0-based index (`0..6`)
- <span class="api-param-name">delta</span> <span class="api-type">integer</span> *(optional)*: Default `1` (`-1` or `1`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">boolean</span> `ok`
2. <span class="api-type">string</span> `message`
3. <span class="api-type">string</span> `backupPath`

</div>

!!! warning "House-Only & Auto-Backed Up"
    This function refuses to run outside the `"House"` scene, only accepts living retired cats with `delta` in `{-1, +1}`, and automatically creates a `.sav` backup in `mod_storage/backups/` before modifying memory.

</div>

### clearInjuryStat {: .api-func-heading #mew-livecats-clearinjurystat }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.liveCats.</span><span class="sig-name">clearInjuryStat</span><span class="sig-punct">(</span><br>    <span class="sig-param">catId</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">,</span><br>    <span class="sig-param">statNameOrIndex</span><span class="sig-punct">:</span> <span class="sig-type">"str" | "dex" | "con" | "int" | "spd" | "cha" | "lck" | integer</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean, string, string</span></div>
<div class="api-body" markdown="1">

Safely heal one negative injury stat penalty (resetting it to `0`) on a living retired cat strictly while in the `"House"` scene after automatic `.sav` backup.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">catId</span> <span class="api-type">integer</span>: SQLite / CatData save ID of the living retired cat
- <span class="api-param-name">statNameOrIndex</span> <span class="api-type">"str" | "dex" | "con" | "int" | "spd" | "cha" | "lck" | integer</span>: Stat name or 0-based index (`0..6`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">boolean</span> `ok`
2. <span class="api-type">string</span> `message`
3. <span class="api-type">string</span> `backupPath`

</div>

</div>

## `mew.world`: Campaign Day, Act, Difficulty, Phase & Clocks {: #mew-world }

Read campaign progression fields, inspect active encounter type, and query monotonic frame and millisecond clocks.

<div class="api-jump-list"><a href="#mew-world-currentday">currentDay</a><a href="#mew-world-isincombat">isInCombat</a><a href="#mew-world-directorptr">directorPtr</a><a href="#mew-world-readint">readInt</a><a href="#mew-world-gamephase">gamePhase</a><a href="#mew-world-chapternum">chapterNum</a><a href="#mew-world-chaptername">chapterName</a><a href="#mew-world-combattype">combatType</a><a href="#mew-world-difficulty">difficulty</a><a href="#mew-world-setdifficulty">setDifficulty</a><a href="#mew-world-act">act</a><a href="#mew-world-ishouseboss">isHouseBoss</a><a href="#mew-world-isproductionsave">isProductionSave</a><a href="#mew-world-elapsedms">elapsedMs</a><a href="#mew-world-framecount">frameCount</a></div>

### currentDay {: .api-func-heading #mew-world-currentday }
<div class="api-sig"><span class="sig-ns">mew.world.</span><span class="sig-name">currentDay</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Return the current campaign day counter (`-1` if the game director is not yet captured).

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `day`: Current campaign day
</div>

</div>

### isInCombat {: .api-func-heading #mew-world-isincombat }
<div class="api-sig"><span class="sig-ns">mew.world.</span><span class="sig-name">isInCombat</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Return true when one or more combatant fighters are currently cached in an active battle encounter.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `inCombat`: True while inside active combat
</div>

</div>

### directorPtr {: .api-func-heading #mew-world-directorptr }
<div class="api-sig"><span class="sig-ns">mew.world.</span><span class="sig-name">directorPtr</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">string</span></div>
<div class="api-body" markdown="1">

Return the hex memory address of the captured `MewDirector*` singleton, or `"nil"` if not yet observed.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">string</span> `ptr`: Hex address string or `"nil"`
</div>

</div>

### readInt {: .api-func-heading #mew-world-readint }
<div class="api-sig"><span class="sig-ns">mew.world.</span><span class="sig-name">readInt</span><span class="sig-punct">(</span><span class="sig-param">offset</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Read a raw 32-bit signed integer at byte offset `offset` from the captured `MewDirector*` singleton (`0` if unreadable).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">offset</span> <span class="api-type">integer</span>: Byte offset from `MewDirector*`

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `value`: Read 32-bit integer value
</div>

</div>

### gamePhase {: .api-func-heading #mew-world-gamephase }
<div class="api-sig"><span class="sig-ns">mew.world.</span><span class="sig-name">gamePhase</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Return the current engine game-phase enum from live `MewDirector` state.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `phase`: Engine game phase enum
</div>

</div>

### chapterNum {: .api-func-heading #mew-world-chapternum }
<div class="api-sig"><span class="sig-ns">mew.world.</span><span class="sig-name">chapterNum</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Return the current campaign chapter number.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `chapter`: Current chapter index
</div>

</div>

### chapterName {: .api-func-heading #mew-world-chaptername }
<div class="api-sig"><span class="sig-ns">mew.world.</span><span class="sig-name">chapterName</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">string</span></div>
<div class="api-body" markdown="1">

Return the active campaign chapter/map identifier string.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">string</span> `name`: Chapter or map identifier
</div>

</div>

### combatType {: .api-func-heading #mew-world-combattype }
<div class="api-sig"><span class="sig-ns">mew.world.</span><span class="sig-name">combatType</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Return the active combat encounter type (`0`=none, `1`=battle, `2`=house boss, `3`=world event).

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `combatType`: Encounter type enum
</div>

</div>

### difficulty {: .api-func-heading #mew-world-difficulty }
<div class="api-sig"><span class="sig-ns">mew.world.</span><span class="sig-name">difficulty</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Read campaign event difficulty / bonus.

</div>

### setDifficulty {: .api-func-heading #mew-world-setdifficulty }
<div class="api-sig"><span class="sig-ns">mew.world.</span><span class="sig-name">setDifficulty</span><span class="sig-punct">(</span><span class="sig-param">value</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Set campaign event difficulty / bonus.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">value</span> <span class="api-type">integer</span>: New difficulty/bonus value

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when written
</div>

</div>

### act {: .api-func-heading #mew-world-act }
<div class="api-sig"><span class="sig-ns">mew.world.</span><span class="sig-name">act</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Read current campaign act.

</div>

### isHouseBoss {: .api-func-heading #mew-world-ishouseboss }
<div class="api-sig"><span class="sig-ns">mew.world.</span><span class="sig-name">isHouseBoss</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Return true when the current encounter is a House Boss fight.

</div>

### isProductionSave {: .api-func-heading #mew-world-isproductionsave }
<div class="api-sig"><span class="sig-ns">mew.world.</span><span class="sig-name">isProductionSave</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Return true when running a real production save.

</div>

### elapsedMs {: .api-func-heading #mew-world-elapsedms }
<div class="api-sig"><span class="sig-ns">mew.world.</span><span class="sig-name">elapsedMs</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">number</span></div>
<div class="api-body" markdown="1">

Return milliseconds elapsed since ModTheMew initialized.

</div>

### frameCount {: .api-func-heading #mew-world-framecount }
<div class="api-sig"><span class="sig-ns">mew.world.</span><span class="sig-name">frameCount</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">number</span></div>
<div class="api-body" markdown="1">

Return main-thread tick count observed since ModTheMew initialized.

</div>

## `mew.game`: Save-Level Properties {: #mew-game }

Read campaign key-value properties stored in the active `.sav` database.

### properties {: .api-func-heading #mew-game-properties }
<div class="api-sig"><span class="sig-ns">mew.game.</span><span class="sig-name">properties</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">table&lt;string, any&gt;</span></div>
<div class="api-body" markdown="1">

Read all save-level key-value campaign properties from the active SQLite `.sav` `properties` table.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">table&lt;string, any&gt;</span> `properties`: Map of save property keys to decoded values
</div>

</div>

## Data Structures

<div class="api-jump-list"><a href="#struct-mewhousestate">MewHouseState</a><a href="#struct-mewhousecatinfo">MewHouseCatInfo</a><a href="#struct-mewsavecat">MewSaveCat</a><a href="#struct-mewlivecat">MewLiveCat</a></div>

### MewHouseState {: .api-struct-heading #struct-mewhousestate }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `available` | <span class="api-type">boolean</span> | True when `HouseInventory*` is readable in memory |
| `scene` | <span class="api-type">string</span> | Active foreground scene name |
| `day` | <span class="api-type">number</span> | Current campaign day |
| `gold` | <span class="api-type">integer</span> | Current House coin count |
| `food` | <span class="api-type">integer</span> | Current House food count |
| `blankCollars` | <span class="api-type">integer</span> | Current blank collar count |
| `storageUpgrades` | <span class="api-type">integer</span> | Storage upgrades count |
| `housePtr` | <span class="api-type">string</span> | Hex pointer to cached `House*` |
| `inventoryPtr` | <span class="api-type">string</span> | Hex pointer to live `HouseInventory*` |
| `furnitureGridPtr` | <span class="api-type">string</span> | Hex pointer to cached `FurnitureGrid*` |

</div>

### MewHouseCatInfo {: .api-struct-heading #struct-mewhousecatinfo }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `catId` | <span class="api-type">number</span> | Unique save cat ID (`CatData` database key) |
| `name` | <span class="api-type">string</span> | Cat display name |
| `gender` | <span class="api-type">integer</span> | Raw engine sex/gender enum (`0`=Male, `1`=Female, `2`=Neutral) |
| `level` | <span class="api-type">integer</span> | Current cat level |
| `className` | <span class="api-type">string</span> | Equipped class collar name (for example `"Fighter"`, `"Collarless"`) |
| `hp` | <span class="api-type">integer</span> | Current hit points |
| `isDead` | <span class="api-type">boolean</span> | True if cat is dead |
| `isRetired` | <span class="api-type">boolean</span> | True if cat is retired from adventuring |
| `isDonated` | <span class="api-type">boolean</span> | True if cat has been donated |
| `onAdventure` | <span class="api-type">boolean</span> | True if cat is currently out on a campaign adventure |
| `state` | <span class="api-type">string</span> | Human-readable cattery status label |
| `flags` | <span class="api-type">number</span> | Raw 64-bit `CatData` status bitmask |
| `noBreed` | <span class="api-type">boolean</span> | True when breeding is blocked for this cat |
| `fertility` | <span class="api-type">number</span> | Breeding fertility stat value |
| `inbreeding` | <span class="api-type">number</span> | Coefficient of inbreeding (COI) |
| `libido` | <span class="api-type">number</span> | Breeding libido trait value |
| `sexuality` | <span class="api-type">number</span> | Sexuality preference trait value |
| `aggression` | <span class="api-type">number</span> | Cattery aggression trait value |
| `attack` | <span class="api-type">string</span> | Non-default basic attack GON name (or `""`) |
| `spell0` | <span class="api-type">string</span> | Active ability slot 1 GON name |
| `spell1` | <span class="api-type">string</span> | Active ability slot 2 GON name |
| `spell2` | <span class="api-type">string</span> | Active ability slot 3 GON name |
| `spell3` | <span class="api-type">string</span> | Active ability slot 4 GON name |
| `passive0` | <span class="api-type">string</span> | Passive slot 1 GON name |
| `passive1` | <span class="api-type">string</span> | Passive slot 2 GON name |
| `disorder0` | <span class="api-type">string</span> | Disorder/mutation slot 1 GON name |
| `disorder1` | <span class="api-type">string</span> | Disorder/mutation slot 2 GON name |
| `str` | <span class="api-type">integer</span> | Total Strength stat |
| `dex` | <span class="api-type">integer</span> | Total Dexterity stat |
| `con` | <span class="api-type">integer</span> | Total Constitution stat |
| `int` | <span class="api-type">integer</span> | Total Intelligence stat |
| `spd` | <span class="api-type">integer</span> | Total Speed stat |
| `cha` | <span class="api-type">integer</span> | Total Charisma stat |
| `lck` | <span class="api-type">integer</span> | Total Luck stat |
| `ptr` | <span class="api-type">string</span> | Hex pointer to live `CatData*` |

</div>

### MewSaveCat {: .api-struct-heading #struct-mewsavecat }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `id` | <span class="api-type">integer</span> | SQLite cats.key save ID |
| `name` | <span class="api-type">string</span> | Cat display name |
| `sprite` | <span class="api-type">string</span> | Cat visual sprite/plate identifier |
| `color` | <span class="api-type">string</span> | Cat coat color scheme name |
| `collar` | <span class="api-type">string</span> | Equipped class collar ("Fighter", "Mage", "Hunter", "Collarless", etc.) |
| `className` | <span class="api-type">string</span> | Alias of collar |
| `level` | <span class="api-type">integer</span> | Current cat level |
| `gender` | <span class="api-type">"Male" &#124; "Female" &#124; "Neutral" &#124; string</span> | Gender label |
| `lifestage` | <span class="api-type">"Young" &#124; "Midage" &#124; "Old" &#124; string</span> | Life stage label |
| `flags` | <span class="api-type">number</span> | Raw 64-bit CatData status bitmask |
| `isRetired` | <span class="api-type">boolean</span> | True if cat is retired |
| `isDead` | <span class="api-type">boolean</span> | True if cat is dead |
| `isDonated` | <span class="api-type">boolean</span> | True if cat was donated |
| `isTrashed` | <span class="api-type">boolean</span> | True if cat was trashed/deleted |
| `onAdventure` | <span class="api-type">boolean</span> | True if cat is currently on an adventure |
| `isVsEligible` | <span class="api-type">boolean</span> | Living, retired, non-donated, non-trashed |
| `birthday` | <span class="api-type">number</span> | Campaign day on which the cat was born |
| `coi` | <span class="api-type">number</span> | Coefficient of inbreeding |
| `voice` | <span class="api-type">string</span> | Voice pack identifier |
| `blobSize` | <span class="api-type">integer</span> | Raw LZ4 CatData blob byte length |
| `str` | <span class="api-type">integer</span> | Total STR |
| `dex` | <span class="api-type">integer</span> | Total DEX |
| `con` | <span class="api-type">integer</span> | Total CON |
| `int` | <span class="api-type">integer</span> | Total INT |
| `spd` | <span class="api-type">integer</span> | Total SPD |
| `cha` | <span class="api-type">integer</span> | Total CHA |
| `lck` | <span class="api-type">integer</span> | Total LCK |
| `totalStats` | <span class="api-type">integer</span> | Sum of all 7 total stats |
| `attack` | <span class="api-type">string</span> | Non-default basic attack GON name (or "") |
| `spell0` | <span class="api-type">string</span> | Active ability slot 1 GON name |
| `spell1` | <span class="api-type">string</span> | Active ability slot 2 GON name |
| `spell2` | <span class="api-type">string</span> | Active ability slot 3 GON name |
| `spell3` | <span class="api-type">string</span> | Active ability slot 4 GON name |
| `passive0` | <span class="api-type">string</span> | Passive slot 1 GON name |
| `passive1` | <span class="api-type">string</span> | Passive slot 2 GON name |
| `disorder0` | <span class="api-type">string</span> | Disorder/mutation slot 1 GON name |
| `disorder1` | <span class="api-type">string</span> | Disorder/mutation slot 2 GON name |
| `spellCount` | <span class="api-type">integer</span> | Number of non-empty active ability slots |
| `passiveCount` | <span class="api-type">integer</span> | Number of non-empty passive slots |
| `equipment` | <span class="api-type">table&lt;string, string&gt;</span> | Map of slot ("head"&#124;"face"&#124;"neck"&#124;"weapon"&#124;"trinket") to item GON ID |

</div>

### MewLiveCat {: .api-struct-heading #struct-mewlivecat }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `catId` | <span class="api-type">number</span> | Unique save cat ID (`CatData` database key) |
| `name` | <span class="api-type">string</span> | Cat display name |
| `gender` | <span class="api-type">string</span> | Gender label |
| `level` | <span class="api-type">integer</span> | Current cat level |
| `className` | <span class="api-type">string</span> | Equipped class collar name |
| `hp` | <span class="api-type">integer</span> | Current hit points |
| `isDead` | <span class="api-type">boolean</span> | True if cat is dead |
| `isRetired` | <span class="api-type">boolean</span> | True if cat is retired |
| `isDonated` | <span class="api-type">boolean</span> | True if cat was donated |
| `onAdventure` | <span class="api-type">boolean</span> | True if cat is currently on an adventure |
| `attack` | <span class="api-type">string</span> | Non-default basic attack GON name (or `""`) |
| `spell0` | <span class="api-type">string</span> | Active ability slot 1 GON name |
| `spell1` | <span class="api-type">string</span> | Active ability slot 2 GON name |
| `spell2` | <span class="api-type">string</span> | Active ability slot 3 GON name |
| `spell3` | <span class="api-type">string</span> | Active ability slot 4 GON name |
| `passive0` | <span class="api-type">string</span> | Passive slot 1 GON name |
| `passive1` | <span class="api-type">string</span> | Passive slot 2 GON name |
| `disorder0` | <span class="api-type">string</span> | Disorder/mutation slot 1 GON name |
| `disorder1` | <span class="api-type">string</span> | Disorder/mutation slot 2 GON name |
| `state` | <span class="api-type">string</span> | Human-readable cattery state name |
| `lifestage` | <span class="api-type">string</span> | Life stage label (`"Young"`, `"Midage"`, `"Old"`) |
| `birthDay` | <span class="api-type">number</span> | Campaign day on which the cat was born |
| `fertility` | <span class="api-type">number</span> | Breeding fertility stat value |
| `inbreeding` | <span class="api-type">number</span> | Coefficient of inbreeding (COI) |
| `str` | <span class="api-type">integer</span> | Heritable base STR |
| `dex` | <span class="api-type">integer</span> | Heritable base DEX |
| `con` | <span class="api-type">integer</span> | Heritable base CON |
| `int` | <span class="api-type">integer</span> | Heritable base INT |
| `spd` | <span class="api-type">integer</span> | Heritable base SPD |
| `cha` | <span class="api-type">integer</span> | Heritable base CHA |
| `lck` | <span class="api-type">integer</span> | Heritable base LCK |
| `bonus_str` | <span class="api-type">integer</span> | Level-up/bonus STR modifier |
| `bonus_dex` | <span class="api-type">integer</span> | Level-up/bonus DEX modifier |
| `bonus_con` | <span class="api-type">integer</span> | Level-up/bonus CON modifier |
| `bonus_int` | <span class="api-type">integer</span> | Level-up/bonus INT modifier |
| `bonus_spd` | <span class="api-type">integer</span> | Level-up/bonus SPD modifier |
| `bonus_cha` | <span class="api-type">integer</span> | Level-up/bonus CHA modifier |
| `bonus_lck` | <span class="api-type">integer</span> | Level-up/bonus LCK modifier |
| `injury_str` | <span class="api-type">integer</span> | Injury STR penalty (<= 0) |
| `injury_dex` | <span class="api-type">integer</span> | Injury DEX penalty |
| `injury_con` | <span class="api-type">integer</span> | Injury CON penalty |
| `injury_int` | <span class="api-type">integer</span> | Injury INT penalty |
| `injury_spd` | <span class="api-type">integer</span> | Injury SPD penalty |
| `injury_cha` | <span class="api-type">integer</span> | Injury CHA penalty |
| `injury_lck` | <span class="api-type">integer</span> | Injury LCK penalty |
| `total_str` | <span class="api-type">integer</span> | Combined total STR (`base + bonus + injury`) |
| `total_dex` | <span class="api-type">integer</span> | Combined total DEX |
| `total_con` | <span class="api-type">integer</span> | Combined total CON |
| `total_int` | <span class="api-type">integer</span> | Combined total INT |
| `total_spd` | <span class="api-type">integer</span> | Combined total SPD |
| `total_cha` | <span class="api-type">integer</span> | Combined total CHA |
| `total_lck` | <span class="api-type">integer</span> | Combined total LCK |
| `ptr` | <span class="api-type">string</span> | Hex pointer to in-memory PersistentCharacter/CatData |

</div>
