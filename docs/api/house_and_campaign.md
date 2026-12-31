# House, Inventory, Shops, Level-Ups, Cats & Campaign API

Read and edit live House resources, adventure inventory, open shops, level-up drafting screens, cattery breeding traits, live in-memory cat attributes and voices, read-only `.sav` cat rosters, and campaign progression state.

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

Inspect live cattery cats with breeding traits and voices, toggle breeding protection, and advance to the next day.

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

## `mew.inventory`: Live Adventure Inventory & Supplies {: #mew-inventory }

Inspect live adventure inventory containers (`backpack`, `storage`, `trash`, `butchstorage` on Mewgenics `v1.2+`, and `equipped`) and read or modify adventure coins, food, and boxes.

```lua
if mew.inventory.isAvailable() then
    mod.log("Backpack items: " .. mew.inventory.count("backpack") .. ", Adventure coins: " .. mew.inventory.adventureCoins())
end
```

<div class="api-jump-list"><a href="#mew-inventory-isavailable">isAvailable</a><a href="#mew-inventory-items">items</a><a href="#mew-inventory-count">count</a><a href="#mew-inventory-has">has</a><a href="#mew-inventory-adventurecoins">adventureCoins</a><a href="#mew-inventory-setadventurecoins">setAdventureCoins</a><a href="#mew-inventory-addadventurecoins">addAdventureCoins</a><a href="#mew-inventory-adventurefood">adventureFood</a><a href="#mew-inventory-setadventurefood">setAdventureFood</a><a href="#mew-inventory-addadventurefood">addAdventureFood</a><a href="#mew-inventory-adventureboxes">adventureBoxes</a><a href="#mew-inventory-setadventureboxes">setAdventureBoxes</a><a href="#mew-inventory-state">state</a></div>

### Inventory Buckets & Lookups

Check availability, list stored items across containers, count items, and query consolidated state.

#### isAvailable {: .api-func-heading #mew-inventory-isavailable }
<div class="api-sig"><span class="sig-ns">mew.inventory.</span><span class="sig-name">isAvailable</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Return true when the live adventure `Inventory` singleton is readable in memory.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `available`: True when adventure inventory is accessible
</div>

</div>

#### items {: .api-func-heading #mew-inventory-items }
<div class="api-sig"><span class="sig-ns">mew.inventory.</span><span class="sig-name">items</span><span class="sig-punct">(</span><span class="sig-param">bucket?</span><span class="sig-punct">:</span> <span class="sig-type">"backpack" | "storage" | "trash" | "butchstorage" | "butch_storage" | "equipped" | "all" | string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewinventoryitem">MewInventoryItem</a>[]</span></div>
<div class="api-body" markdown="1">

Return items stored in the live adventure inventory, optionally filtered to a single bucket (`"backpack"`, `"storage"`, `"trash"`, `"butchstorage"` on `v1.2+`, `"equipped"`, or `"all"`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">bucket</span> <span class="api-type">"backpack" | "storage" | "trash" | "butchstorage" | "butch_storage" | "equipped" | "all" | string</span> *(optional)*: Optional bucket filter (defaults to all buckets)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewinventoryitem">MewInventoryItem</a>[]</span> `items`: Matching inventory items
</div>

</div>

#### count {: .api-func-heading #mew-inventory-count }
<div class="api-sig"><span class="sig-ns">mew.inventory.</span><span class="sig-name">count</span><span class="sig-punct">(</span><span class="sig-param">bucket?</span><span class="sig-punct">:</span> <span class="sig-type">"backpack" | "storage" | "trash" | "butchstorage" | "butch_storage" | "equipped" | "all" | string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Return the item count across all inventory buckets or within a specific bucket (`"butchstorage"` is available on `v1.2+` and returns `0` on `v1.1`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">bucket</span> <span class="api-type">"backpack" | "storage" | "trash" | "butchstorage" | "butch_storage" | "equipped" | "all" | string</span> *(optional)*: Optional bucket filter (defaults to all buckets)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `count`: Number of stored items
</div>

</div>

#### has {: .api-func-heading #mew-inventory-has }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.inventory.</span><span class="sig-name">has</span><span class="sig-punct">(</span><br>    <span class="sig-param">itemName</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">,</span><br>    <span class="sig-param">bucket?</span><span class="sig-punct">:</span> <span class="sig-type">"backpack" | "storage" | "trash" | "butchstorage" | "butch_storage" | "equipped" | "all" | string</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Return true when an item matching `itemName` (case-insensitive) exists in the live inventory (or in the specified `bucket`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">itemName</span> <span class="api-type">string</span>: Item GON identifier to search for
- <span class="api-param-name">bucket</span> <span class="api-type">"backpack" | "storage" | "trash" | "butchstorage" | "butch_storage" | "equipped" | "all" | string</span> *(optional)*: Optional bucket filter

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `found`: True if the item is present
</div>

</div>

#### state {: .api-func-heading #mew-inventory-state }
<div class="api-sig"><span class="sig-ns">mew.inventory.</span><span class="sig-name">state</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewinventorystate">MewInventoryState</a></span></div>
<div class="api-body" markdown="1">

Return a consolidated snapshot of adventure inventory availability, resource totals, and per-bucket item counts.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewinventorystate">MewInventoryState</a></span> `state`: Live adventure inventory snapshot
</div>

</div>

### Adventure Coins, Food & Boxes

Read and adjust live adventure coins, food supplies, and box counts.

#### adventureCoins {: .api-func-heading #mew-inventory-adventurecoins }
<div class="api-sig"><span class="sig-ns">mew.inventory.</span><span class="sig-name">adventureCoins</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Read the live adventure coin balance.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `coins`: Current adventure coins
</div>

</div>

#### setAdventureCoins {: .api-func-heading #mew-inventory-setadventurecoins }
<div class="api-sig"><span class="sig-ns">mew.inventory.</span><span class="sig-name">setAdventureCoins</span><span class="sig-punct">(</span><span class="sig-param">value</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Set the live adventure coin balance (`>= 0`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">value</span> <span class="api-type">integer</span>: New adventure coin balance

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when written
</div>

</div>

#### addAdventureCoins {: .api-func-heading #mew-inventory-addadventurecoins }
<div class="api-sig"><span class="sig-ns">mew.inventory.</span><span class="sig-name">addAdventureCoins</span><span class="sig-punct">(</span><span class="sig-param">delta</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Add (or subtract) adventure coins (clamped `>= 0`) and return the updated balance.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">delta</span> <span class="api-type">integer</span>: Signed coin adjustment

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `newCoins`: Updated adventure coin balance
</div>

</div>

#### adventureFood {: .api-func-heading #mew-inventory-adventurefood }
<div class="api-sig"><span class="sig-ns">mew.inventory.</span><span class="sig-name">adventureFood</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Read the live adventure food supply.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `food`: Current adventure food count
</div>

</div>

#### setAdventureFood {: .api-func-heading #mew-inventory-setadventurefood }
<div class="api-sig"><span class="sig-ns">mew.inventory.</span><span class="sig-name">setAdventureFood</span><span class="sig-punct">(</span><span class="sig-param">value</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Set the live adventure food supply (`>= 0`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">value</span> <span class="api-type">integer</span>: New adventure food count

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when written
</div>

</div>

#### addAdventureFood {: .api-func-heading #mew-inventory-addadventurefood }
<div class="api-sig"><span class="sig-ns">mew.inventory.</span><span class="sig-name">addAdventureFood</span><span class="sig-punct">(</span><span class="sig-param">delta</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Add (or subtract) adventure food (clamped `>= 0`) and return the updated count.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">delta</span> <span class="api-type">integer</span>: Signed food adjustment

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `newFood`: Updated adventure food count
</div>

</div>

#### adventureBoxes {: .api-func-heading #mew-inventory-adventureboxes }
<div class="api-sig"><span class="sig-ns">mew.inventory.</span><span class="sig-name">adventureBoxes</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Read the live adventure box count.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `boxes`: Current adventure boxes count
</div>

</div>

#### setAdventureBoxes {: .api-func-heading #mew-inventory-setadventureboxes }
<div class="api-sig"><span class="sig-ns">mew.inventory.</span><span class="sig-name">setAdventureBoxes</span><span class="sig-punct">(</span><span class="sig-param">value</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Set the live adventure box count (`>= 0`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">value</span> <span class="api-type">integer</span>: New adventure boxes count

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when written
</div>

</div>

## `mew.shop`: Live Shop Inspection & Pricing Controls {: #mew-shop }

Inspect the currently open House or adventure shop and modify live item prices, stock counts, stealing rules, advantage, and pick counts.

```lua
if mew.shop.isOpen() then
    for _, item in ipairs(mew.shop.items()) do
        mew.shop.setCost(item.index, math.max(1, math.floor(item.cost * 0.8)))
    end
end
```

<div class="api-jump-list"><a href="#mew-shop-isopen">isOpen</a><a href="#mew-shop-state">state</a><a href="#mew-shop-items">items</a><a href="#mew-shop-setcost">setCost</a><a href="#mew-shop-setstock">setStock</a><a href="#mew-shop-setcansteal">setCanSteal</a><a href="#mew-shop-setadvantage">setAdvantage</a><a href="#mew-shop-setpickcount">setPickCount</a></div>

### isOpen {: .api-func-heading #mew-shop-isopen }
<div class="api-sig"><span class="sig-ns">mew.shop.</span><span class="sig-name">isOpen</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Return true when a live Shop screen is currently open and readable.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `open`: True while a shop is open
</div>

</div>

### state {: .api-func-heading #mew-shop-state }
<div class="api-sig"><span class="sig-ns">mew.shop.</span><span class="sig-name">state</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewshopstate">MewShopState</a></span></div>
<div class="api-body" markdown="1">

Return consolidated live state for the currently open Shop screen.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewshopstate">MewShopState</a></span> `state`: Current shop metadata and flags
</div>

</div>

### items {: .api-func-heading #mew-shop-items }
<div class="api-sig"><span class="sig-ns">mew.shop.</span><span class="sig-name">items</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewshopitem">MewShopItem</a>[]</span></div>
<div class="api-body" markdown="1">

Return all items currently stocked in the open Shop screen.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewshopitem">MewShopItem</a>[]</span> `items`: Stocked shop items (1-based `index`)
</div>

</div>

### setCost {: .api-func-heading #mew-shop-setcost }
<div class="api-sig"><span class="sig-ns">mew.shop.</span><span class="sig-name">setCost</span><span class="sig-punct">(</span><span class="sig-param">idx</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">, </span><span class="sig-param">gold</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Override the purchase coin cost of shop slot `idx` (1-based, clamped `>= 0`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">idx</span> <span class="api-type">integer</span>: 1-based shop item index
- <span class="api-param-name">gold</span> <span class="api-type">integer</span>: New coin cost (`>= 0`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when updated
</div>

</div>

### setStock {: .api-func-heading #mew-shop-setstock }
<div class="api-sig"><span class="sig-ns">mew.shop.</span><span class="sig-name">setStock</span><span class="sig-punct">(</span><span class="sig-param">idx</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">, </span><span class="sig-param">stock</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Override the remaining stock count of shop slot `idx` (1-based, clamped `>= 0`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">idx</span> <span class="api-type">integer</span>: 1-based shop item index
- <span class="api-param-name">stock</span> <span class="api-type">integer</span>: New remaining stock count (`>= 0`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when updated
</div>

</div>

### setCanSteal {: .api-func-heading #mew-shop-setcansteal }
<div class="api-sig"><span class="sig-ns">mew.shop.</span><span class="sig-name">setCanSteal</span><span class="sig-punct">(</span><span class="sig-param">canSteal</span><span class="sig-punct">:</span> <span class="sig-type">boolean</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Enable or disable stealing on the currently open Shop screen.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">canSteal</span> <span class="api-type">boolean</span>: True to permit stealing, false to disallow

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when updated
</div>

</div>

### setAdvantage {: .api-func-heading #mew-shop-setadvantage }
<div class="api-sig"><span class="sig-ns">mew.shop.</span><span class="sig-name">setAdvantage</span><span class="sig-punct">(</span><span class="sig-param">value</span><span class="sig-punct">:</span> <span class="sig-type">number</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Set the roll or pricing advantage modifier on the currently open Shop screen.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">value</span> <span class="api-type">number</span>: New advantage value

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when updated
</div>

</div>

### setPickCount {: .api-func-heading #mew-shop-setpickcount }
<div class="api-sig"><span class="sig-ns">mew.shop.</span><span class="sig-name">setPickCount</span><span class="sig-punct">(</span><span class="sig-param">count</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Set the remaining item pick count on the currently open Shop screen (`>= 0`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">count</span> <span class="api-type">integer</span>: New remaining pick count

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when updated
</div>

</div>

## `mew.levelup`: Live Level-Up Screen Inspection & Reroll Controls {: #mew-levelup }

Inspect the active Level-Up drafting screen, read offered options, and adjust reroll counters, stat multipliers, or full-heal flags.

```lua
if mew.levelup.isOpen() then
    mew.levelup.setRerolls(mew.levelup.rerolls() + 1)
end
```

<div class="api-jump-list"><a href="#mew-levelup-isopen">isOpen</a><a href="#mew-levelup-state">state</a><a href="#mew-levelup-options">options</a><a href="#mew-levelup-rerolls">rerolls</a><a href="#mew-levelup-setrerolls">setRerolls</a><a href="#mew-levelup-maxrerolls">maxRerolls</a><a href="#mew-levelup-setmaxrerolls">setMaxRerolls</a><a href="#mew-levelup-setstatmultiplier">setStatMultiplier</a><a href="#mew-levelup-setoptionfullheal">setOptionFullHeal</a></div>

### isOpen {: .api-func-heading #mew-levelup-isopen }
<div class="api-sig"><span class="sig-ns">mew.levelup.</span><span class="sig-name">isOpen</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Return true when a live Level-Up screen is currently open and readable.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `open`: True while the level-up draft screen is open
</div>

</div>

### state {: .api-func-heading #mew-levelup-state }
<div class="api-sig"><span class="sig-ns">mew.levelup.</span><span class="sig-name">state</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewlevelupstate">MewLevelUpState</a></span></div>
<div class="api-body" markdown="1">

Return consolidated live state for the currently open Level-Up screen.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewlevelupstate">MewLevelUpState</a></span> `state`: Current level-up screen metadata and counters
</div>

</div>

### options {: .api-func-heading #mew-levelup-options }
<div class="api-sig"><span class="sig-ns">mew.levelup.</span><span class="sig-name">options</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewlevelupoption">MewLevelUpOption</a>[]</span></div>
<div class="api-body" markdown="1">

Return all upgrade options currently presented on the open Level-Up screen.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewlevelupoption">MewLevelUpOption</a>[]</span> `options`: Offered level-up options (1-based `index`)
</div>

</div>

### rerolls {: .api-func-heading #mew-levelup-rerolls }
<div class="api-sig"><span class="sig-ns">mew.levelup.</span><span class="sig-name">rerolls</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Read remaining level-up rerolls on the open Level-Up screen (`0` when closed).

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `rerolls`: Remaining rerolls
</div>

</div>

### setRerolls {: .api-func-heading #mew-levelup-setrerolls }
<div class="api-sig"><span class="sig-ns">mew.levelup.</span><span class="sig-name">setRerolls</span><span class="sig-punct">(</span><span class="sig-param">count</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Set remaining level-up rerolls on the open Level-Up screen (`>= 0`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">count</span> <span class="api-type">integer</span>: New remaining reroll count

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when updated
</div>

</div>

### maxRerolls {: .api-func-heading #mew-levelup-maxrerolls }
<div class="api-sig"><span class="sig-ns">mew.levelup.</span><span class="sig-name">maxRerolls</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Read maximum level-up rerolls on the open Level-Up screen (`0` when closed).

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `maxRerolls`: Maximum rerolls allowed
</div>

</div>

### setMaxRerolls {: .api-func-heading #mew-levelup-setmaxrerolls }
<div class="api-sig"><span class="sig-ns">mew.levelup.</span><span class="sig-name">setMaxRerolls</span><span class="sig-punct">(</span><span class="sig-param">count</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Set maximum level-up rerolls on the open Level-Up screen (`>= 0`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">count</span> <span class="api-type">integer</span>: New maximum reroll count

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when updated
</div>

</div>

### setStatMultiplier {: .api-func-heading #mew-levelup-setstatmultiplier }
<div class="api-sig"><span class="sig-ns">mew.levelup.</span><span class="sig-name">setStatMultiplier</span><span class="sig-punct">(</span><span class="sig-param">multiplier</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Set the stat upgrade multiplier on the open Level-Up screen (`0..100`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">multiplier</span> <span class="api-type">integer</span>: New stat multiplier (`0..100`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when updated
</div>

</div>

### setOptionFullHeal {: .api-func-heading #mew-levelup-setoptionfullheal }
<div class="api-sig"><span class="sig-ns">mew.levelup.</span><span class="sig-name">setOptionFullHeal</span><span class="sig-punct">(</span><span class="sig-param">idx</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">, </span><span class="sig-param">fullHeal</span><span class="sig-punct">:</span> <span class="sig-type">boolean</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Toggle whether selecting level-up option `idx` (1-based) grants a full heal.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">idx</span> <span class="api-type">integer</span>: 1-based option index
- <span class="api-param-name">fullHeal</span> <span class="api-type">boolean</span>: True to grant a full heal on selection

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when updated
</div>

</div>

## `mew.cats`: Read-Only SQLite `.sav` Cat Database {: #mew-cats }

Read cat records and raw LZ4 v19 cat blobs directly from the active SQLite `.sav` file without ever writing to the save.

```lua
local retired = mew.cats.retired()
mod.log("Found " .. tostring(#retired) .. " retired cats in save")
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

Return all living, retired, non-donated, non-trashed cats from the active `.sav` file.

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

## `mew.liveCats`: Live In-Memory CatDB, Voice & Attribute Mutators {: #mew-livecats }

Query live `CatDB` records in memory, inspect and update cat voices, stats, classes, spells, passives, flags, and breeding traits, and apply automatic-backup-protected Prestige boosts in the House.

<div class="api-jump-list"><a href="#mew-livecats-list">list</a><a href="#mew-livecats-count">count</a><a href="#mew-livecats-get">get</a><a href="#mew-livecats-byname">byName</a><a href="#mew-livecats-retired">retired</a><a href="#mew-livecats-party">party</a><a href="#mew-livecats-getvoice">getVoice</a><a href="#mew-livecats-setvoice">setVoice</a><a href="#mew-livecats-setbasestat">setBaseStat</a><a href="#mew-livecats-setbonusstat">setBonusStat</a><a href="#mew-livecats-setlevel">setLevel</a><a href="#mew-livecats-setclass">setClass</a><a href="#mew-livecats-setname">setName</a><a href="#mew-livecats-setlifestage">setLifestage</a><a href="#mew-livecats-setflags">setFlags</a><a href="#mew-livecats-setbreeding">setBreeding</a><a href="#mew-livecats-setspell">setSpell</a><a href="#mew-livecats-setpassive">setPassive</a><a href="#mew-livecats-applyprestigeboost">applyPrestigeBoost</a><a href="#mew-livecats-clearinjurystat">clearInjuryStat</a></div>

### Queries & Roster Filters

List, count, filter, and look up live cats in memory.

#### list {: .api-func-heading #mew-livecats-list }
<div class="api-sig"><span class="sig-ns">mew.liveCats.</span><span class="sig-name">list</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewlivecat">MewLiveCat</a>[]</span></div>
<div class="api-body" markdown="1">

Read all cats currently loaded in live game memory (`CatDB`), including base, bonus, injury, total stats, voice, and breeding traits.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewlivecat">MewLiveCat</a>[]</span> `liveCats`: Array of in-memory cat snapshots
</div>

</div>

#### count {: .api-func-heading #mew-livecats-count }
<div class="api-sig"><span class="sig-ns">mew.liveCats.</span><span class="sig-name">count</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Return the total number of cats currently loaded in live memory (`CatDB`).

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `count`: Total live cats
</div>

</div>

#### get {: .api-func-heading #mew-livecats-get }
<div class="api-sig"><span class="sig-ns">mew.liveCats.</span><span class="sig-name">get</span><span class="sig-punct">(</span><span class="sig-param">catId</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewlivecat">MewLiveCat</a> | nil</span></div>
<div class="api-body" markdown="1">

Look up a single live cat in memory by its numeric `catId`, returning `nil` if not found.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">catId</span> <span class="api-type">integer</span>: Save / `CatData` cat ID

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewlivecat">MewLiveCat</a> | nil</span> `cat`: Live cat snapshot, or `nil` if absent
</div>

</div>

#### byName {: .api-func-heading #mew-livecats-byname }
<div class="api-sig"><span class="sig-ns">mew.liveCats.</span><span class="sig-name">byName</span><span class="sig-punct">(</span><span class="sig-param">name</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewlivecat">MewLiveCat</a> | nil</span></div>
<div class="api-body" markdown="1">

Find the first live cat matching `name` (case-insensitive), returning `nil` if not found.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">name</span> <span class="api-type">string</span>: Cat display name

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewlivecat">MewLiveCat</a> | nil</span> `cat`: Live cat snapshot, or `nil` if absent
</div>

</div>

#### retired {: .api-func-heading #mew-livecats-retired }
<div class="api-sig"><span class="sig-ns">mew.liveCats.</span><span class="sig-name">retired</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewlivecat">MewLiveCat</a>[]</span></div>
<div class="api-body" markdown="1">

Return all living, retired, non-donated, non-trashed cats currently loaded in live memory.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewlivecat">MewLiveCat</a>[]</span> `retiredCats`: Eligible retired live cats
</div>

</div>

#### party {: .api-func-heading #mew-livecats-party }
<div class="api-sig"><span class="sig-ns">mew.liveCats.</span><span class="sig-name">party</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewlivecat">MewLiveCat</a>[]</span></div>
<div class="api-body" markdown="1">

Return all live cats currently in the active adventure party.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewlivecat">MewLiveCat</a>[]</span> `partyCats`: Active party live cats
</div>

</div>

### Voice & Identity

Read or update a live cat's voice pack, pitch, display name, class collar, level, and life stage.

#### getVoice {: .api-func-heading #mew-livecats-getvoice }
<div class="api-sig"><span class="sig-ns">mew.liveCats.</span><span class="sig-name">getVoice</span><span class="sig-punct">(</span><span class="sig-param">catId</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewcatvoice">MewCatVoice</a> | nil, string | nil</span></div>
<div class="api-body" markdown="1">

Read a live cat's voice pack identifier and pitch multiplier.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">catId</span> <span class="api-type">integer</span>: Save / `CatData` cat ID

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type"><a href="#struct-mewcatvoice">MewCatVoice</a> | nil</span> `voiceInfo`: Cat voice details, or `nil` when unresolved
2. <span class="api-type">string | nil</span> `errorOrNil`: Error detail when the cat cannot be resolved

</div>

</div>

#### setVoice {: .api-func-heading #mew-livecats-setvoice }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.liveCats.</span><span class="sig-name">setVoice</span><span class="sig-punct">(</span><br>    <span class="sig-param">catId</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">,</span><br>    <span class="sig-param">voice</span><span class="sig-punct">:</span> <span class="sig-type">string | nil</span><span class="sig-punct">,</span><br>    <span class="sig-param">pitch?</span><span class="sig-punct">:</span> <span class="sig-type">number</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean, string</span></div>
<div class="api-body" markdown="1">

Update a live cat's voice pack identifier and optional pitch multiplier (`0.1..5.0`) safely via engine string assignment.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">catId</span> <span class="api-type">integer</span>: Save / `CatData` cat ID
- <span class="api-param-name">voice</span> <span class="api-type">string | nil</span>: New voice pack identifier (pass `""` or `nil` to update pitch only)
- <span class="api-param-name">pitch</span> <span class="api-type">number</span> *(optional)*: Optional pitch multiplier clamped to `0.1..5.0`

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">boolean</span> `ok`: True when updated
2. <span class="api-type">string</span> `errorOrEmpty`: Empty string on success, or error detail

</div>

</div>

#### setName {: .api-func-heading #mew-livecats-setname }
<div class="api-sig"><span class="sig-ns">mew.liveCats.</span><span class="sig-name">setName</span><span class="sig-punct">(</span><span class="sig-param">catId</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">, </span><span class="sig-param">name</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean, string</span></div>
<div class="api-body" markdown="1">

Rename a live cat in memory (up to 64 characters) safely via engine wide-string assignment.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">catId</span> <span class="api-type">integer</span>: Save / `CatData` cat ID
- <span class="api-param-name">name</span> <span class="api-type">string</span>: New cat display name (`1..64` chars)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">boolean</span> `ok`: True when written
2. <span class="api-type">string</span> `errorOrEmpty`: Empty string on success, or error detail

</div>

</div>

#### setClass {: .api-func-heading #mew-livecats-setclass }
<div class="api-sig"><span class="sig-ns">mew.liveCats.</span><span class="sig-name">setClass</span><span class="sig-punct">(</span><span class="sig-param">catId</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">, </span><span class="sig-param">className</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean, string</span></div>
<div class="api-body" markdown="1">

Assign a live cat's equipped class/collar name safely via engine string assignment.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">catId</span> <span class="api-type">integer</span>: Save / `CatData` cat ID
- <span class="api-param-name">className</span> <span class="api-type">string</span>: Class collar GON name (for example `"Fighter"`, `"Mage"`, `"Collarless"`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">boolean</span> `ok`: True when written
2. <span class="api-type">string</span> `errorOrEmpty`: Empty string on success, or error detail

</div>

</div>

#### setLevel {: .api-func-heading #mew-livecats-setlevel }
<div class="api-sig"><span class="sig-ns">mew.liveCats.</span><span class="sig-name">setLevel</span><span class="sig-punct">(</span><span class="sig-param">catId</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">, </span><span class="sig-param">level</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean, string</span></div>
<div class="api-body" markdown="1">

Set a live cat's level (`1..999`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">catId</span> <span class="api-type">integer</span>: Save / `CatData` cat ID
- <span class="api-param-name">level</span> <span class="api-type">integer</span>: New cat level (`1..999`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">boolean</span> `ok`: True when written
2. <span class="api-type">string</span> `errorOrEmpty`: Empty string on success, or error detail

</div>

</div>

#### setLifestage {: .api-func-heading #mew-livecats-setlifestage }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.liveCats.</span><span class="sig-name">setLifestage</span><span class="sig-punct">(</span><br>    <span class="sig-param">catId</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">,</span><br>    <span class="sig-param">stage</span><span class="sig-punct">:</span> <span class="sig-type">0 | 1 | 2 | "Young" | "Midage" | "Old" | integer | string</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean, string</span></div>
<div class="api-body" markdown="1">

Set a live cat's life stage (`0` / `"Young"`, `1` / `"Midage"`, or `2` / `"Old"`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">catId</span> <span class="api-type">integer</span>: Save / `CatData` cat ID
- <span class="api-param-name">stage</span> <span class="api-type">0 | 1 | 2 | "Young" | "Midage" | "Old" | integer | string</span>: Numeric stage (`0..2`) or stage label

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">boolean</span> `ok`: True when written
2. <span class="api-type">string</span> `errorOrEmpty`: Empty string on success, or error detail

</div>

</div>

### Stats, Flags, Breeding & Loadout

Modify base or bonus stats, status flags, breeding traits, spells, passives, and House-only Prestige upgrades.

#### setBaseStat {: .api-func-heading #mew-livecats-setbasestat }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.liveCats.</span><span class="sig-name">setBaseStat</span><span class="sig-punct">(</span><br>    <span class="sig-param">catId</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">,</span><br>    <span class="sig-param">stat</span><span class="sig-punct">:</span> <span class="sig-type">"str" | "dex" | "con" | "int" | "spd" | "cha" | "lck" | integer</span><span class="sig-punct">,</span><br>    <span class="sig-param">value</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean, string</span></div>
<div class="api-body" markdown="1">

Write one of a live cat's 7 heritable base stats (`str..lck` or `0..6`, clamped to `0..99`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">catId</span> <span class="api-type">integer</span>: Save / `CatData` cat ID
- <span class="api-param-name">stat</span> <span class="api-type">"str" | "dex" | "con" | "int" | "spd" | "cha" | "lck" | integer</span>: Stat name or 0-based index (`0..6`)
- <span class="api-param-name">value</span> <span class="api-type">integer</span>: New base stat value (`0..99`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">boolean</span> `ok`: True when written
2. <span class="api-type">string</span> `errorOrEmpty`: Empty string on success, or error detail

</div>

</div>

#### setBonusStat {: .api-func-heading #mew-livecats-setbonusstat }
<div class="api-sig api-sig--multiline"><span class="sig-ns">mew.liveCats.</span><span class="sig-name">setBonusStat</span><span class="sig-punct">(</span><br>    <span class="sig-param">catId</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">,</span><br>    <span class="sig-param">stat</span><span class="sig-punct">:</span> <span class="sig-type">"str" | "dex" | "con" | "int" | "spd" | "cha" | "lck" | integer</span><span class="sig-punct">,</span><br>    <span class="sig-param">value</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><br><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean, string</span></div>
<div class="api-body" markdown="1">

Write one of a live cat's 7 bonus stat modifiers (`str..lck` or `0..6`, range `-99..99`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">catId</span> <span class="api-type">integer</span>: Save / `CatData` cat ID
- <span class="api-param-name">stat</span> <span class="api-type">"str" | "dex" | "con" | "int" | "spd" | "cha" | "lck" | integer</span>: Stat name or 0-based index (`0..6`)
- <span class="api-param-name">value</span> <span class="api-type">integer</span>: New bonus stat modifier (`-99..99`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">boolean</span> `ok`: True when written
2. <span class="api-type">string</span> `errorOrEmpty`: Empty string on success, or error detail

</div>

</div>

#### setFlags {: .api-func-heading #mew-livecats-setflags }
<div class="api-sig"><span class="sig-ns">mew.liveCats.</span><span class="sig-name">setFlags</span><span class="sig-punct">(</span><span class="sig-param">catId</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">, </span><span class="sig-param">opts</span><span class="sig-punct">:</span> <span class="sig-type"><a href="#struct-mewcatflagsoptions">MewCatFlagsOptions</a></span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean, string</span></div>
<div class="api-body" markdown="1">

Update selected status flags (`retired`, `noBreed`, `starving`) on a live cat.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">catId</span> <span class="api-type">integer</span>: Save / `CatData` cat ID
- <span class="api-param-name">opts</span> <span class="api-type"><a href="#struct-mewcatflagsoptions">MewCatFlagsOptions</a></span>: Table of boolean flags to set or clear

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">boolean</span> `ok`: True when updated
2. <span class="api-type">string</span> `errorOrEmpty`: Empty string on success, or error detail

</div>

</div>

#### setBreeding {: .api-func-heading #mew-livecats-setbreeding }
<div class="api-sig"><span class="sig-ns">mew.liveCats.</span><span class="sig-name">setBreeding</span><span class="sig-punct">(</span><span class="sig-param">catId</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">, </span><span class="sig-param">opts</span><span class="sig-punct">:</span> <span class="sig-type"><a href="#struct-mewcatbreedingoptions">MewCatBreedingOptions</a></span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean, string</span></div>
<div class="api-body" markdown="1">

Update breeding trait values (`fertility`, `libido`, `sexuality`, `aggression`, `inbreeding`, `noBreed`) on a live cat.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">catId</span> <span class="api-type">integer</span>: Save / `CatData` cat ID
- <span class="api-param-name">opts</span> <span class="api-type"><a href="#struct-mewcatbreedingoptions">MewCatBreedingOptions</a></span>: Table of breeding fields to update

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">boolean</span> `ok`: True when updated
2. <span class="api-type">string</span> `errorOrEmpty`: Empty string on success, or error detail

</div>

</div>

#### setSpell {: .api-func-heading #mew-livecats-setspell }
<div class="api-sig"><span class="sig-ns">mew.liveCats.</span><span class="sig-name">setSpell</span><span class="sig-punct">(</span><span class="sig-param">catId</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">, </span><span class="sig-param">slot</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">, </span><span class="sig-param">ability</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean, string</span></div>
<div class="api-body" markdown="1">

Assign a live cat's active spell slot (`0..3`) to `abilityName` safely via engine string assignment.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">catId</span> <span class="api-type">integer</span>: Save / `CatData` cat ID
- <span class="api-param-name">slot</span> <span class="api-type">integer</span>: 0-based spell slot (`0..3`)
- <span class="api-param-name">ability</span> <span class="api-type">string</span>: Ability GON name (or `""` to clear)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">boolean</span> `ok`: True when written
2. <span class="api-type">string</span> `errorOrEmpty`: Empty string on success, or error detail

</div>

</div>

#### setPassive {: .api-func-heading #mew-livecats-setpassive }
<div class="api-sig"><span class="sig-ns">mew.liveCats.</span><span class="sig-name">setPassive</span><span class="sig-punct">(</span><span class="sig-param">catId</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">, </span><span class="sig-param">slot</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">, </span><span class="sig-param">passive</span><span class="sig-punct">:</span> <span class="sig-type">string</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean, string</span></div>
<div class="api-body" markdown="1">

Assign a live cat's passive slot (`0..1`) to `passiveName` safely via engine string assignment.

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">catId</span> <span class="api-type">integer</span>: Save / `CatData` cat ID
- <span class="api-param-name">slot</span> <span class="api-type">integer</span>: 0-based passive slot (`0..1`)
- <span class="api-param-name">passive</span> <span class="api-type">string</span>: Passive GON name (or `""` to clear)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">

1. <span class="api-type">boolean</span> `ok`: True when written
2. <span class="api-type">string</span> `errorOrEmpty`: Empty string on success, or error detail

</div>

</div>

#### applyPrestigeBoost {: .api-func-heading #mew-livecats-applyprestigeboost }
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

#### clearInjuryStat {: .api-func-heading #mew-livecats-clearinjurystat }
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

## `mew.world`: Campaign Day, Act Difficulty, Events, Phase & Clocks {: #mew-world }

Read and adjust campaign progression fields, act difficulty ratings, event bonuses, active party cat IDs, encounter type, and monotonic frame and millisecond clocks.

<div class="api-jump-list"><a href="#mew-world-currentday">currentDay</a><a href="#mew-world-isincombat">isInCombat</a><a href="#mew-world-directorptr">directorPtr</a><a href="#mew-world-readint">readInt</a><a href="#mew-world-gamephase">gamePhase</a><a href="#mew-world-chapternum">chapterNum</a><a href="#mew-world-chaptername">chapterName</a><a href="#mew-world-combattype">combatType</a><a href="#mew-world-difficulty">difficulty</a><a href="#mew-world-setdifficulty">setDifficulty</a><a href="#mew-world-act">act</a><a href="#mew-world-ishouseboss">isHouseBoss</a><a href="#mew-world-isproductionsave">isProductionSave</a><a href="#mew-world-elapsedms">elapsedMs</a><a href="#mew-world-framecount">frameCount</a><a href="#mew-world-nexteventbonus">nextEventBonus</a><a href="#mew-world-setnexteventbonus">setNextEventBonus</a><a href="#mew-world-extraevents">extraEvents</a><a href="#mew-world-setextraevents">setExtraEvents</a><a href="#mew-world-absoluteday">absoluteDay</a><a href="#mew-world-partycatids">partyCatIds</a><a href="#mew-world-actdifficulty">actDifficulty</a><a href="#mew-world-setactdifficulty">setActDifficulty</a></div>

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

### nextEventBonus {: .api-func-heading #mew-world-nexteventbonus }
<div class="api-sig"><span class="sig-ns">mew.world.</span><span class="sig-name">nextEventBonus</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Read the pending next-event bonus modifier from the live campaign director.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `bonus`: Next-event bonus modifier
</div>

</div>

### setNextEventBonus {: .api-func-heading #mew-world-setnexteventbonus }
<div class="api-sig"><span class="sig-ns">mew.world.</span><span class="sig-name">setNextEventBonus</span><span class="sig-punct">(</span><span class="sig-param">value</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Set the pending next-event bonus modifier (`0..999`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">value</span> <span class="api-type">integer</span>: New next-event bonus value

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when written
</div>

</div>

### extraEvents {: .api-func-heading #mew-world-extraevents }
<div class="api-sig"><span class="sig-ns">mew.world.</span><span class="sig-name">extraEvents</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Read the queued extra-events counter for the current campaign map.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `count`: Extra events count
</div>

</div>

### setExtraEvents {: .api-func-heading #mew-world-setextraevents }
<div class="api-sig"><span class="sig-ns">mew.world.</span><span class="sig-name">setExtraEvents</span><span class="sig-punct">(</span><span class="sig-param">value</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Set the queued extra-events counter (`0..99`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">value</span> <span class="api-type">integer</span>: New extra events count

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when written
</div>

</div>

### absoluteDay {: .api-func-heading #mew-world-absoluteday }
<div class="api-sig"><span class="sig-ns">mew.world.</span><span class="sig-name">absoluteDay</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Read the cumulative absolute day counter from global progression data (`-1` if unavailable).

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `day`: Cumulative absolute campaign day
</div>

</div>

### partyCatIds {: .api-func-heading #mew-world-partycatids }
<div class="api-sig"><span class="sig-ns">mew.world.</span><span class="sig-name">partyCatIds</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer[]</span></div>
<div class="api-body" markdown="1">

Return the list of save cat IDs currently assigned to the active adventure party.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer[]</span> `catIds`: Save IDs of active party cats
</div>

</div>

### actDifficulty {: .api-func-heading #mew-world-actdifficulty }
<div class="api-sig"><span class="sig-ns">mew.world.</span><span class="sig-name">actDifficulty</span><span class="sig-punct">(</span><span class="sig-param">act</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">integer</span></div>
<div class="api-body" markdown="1">

Read the progression difficulty rating for Act `act` (`1`, `2`, or `3`; `-1` if unavailable).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">act</span> <span class="api-type">integer</span>: Campaign act index (`1`, `2`, or `3`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">integer</span> `difficulty`: Current act difficulty rating
</div>

</div>

### setActDifficulty {: .api-func-heading #mew-world-setactdifficulty }
<div class="api-sig"><span class="sig-ns">mew.world.</span><span class="sig-name">setActDifficulty</span><span class="sig-punct">(</span><span class="sig-param">act</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">, </span><span class="sig-param">difficulty</span><span class="sig-punct">:</span> <span class="sig-type">integer</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">boolean</span></div>
<div class="api-body" markdown="1">

Set the progression difficulty rating (`0..99`) for Act `act` (`1`, `2`, or `3`).

<div class="api-field-label">Parameters</div>
<div class="api-params" markdown="1">

- <span class="api-param-name">act</span> <span class="api-type">integer</span>: Campaign act index (`1`, `2`, or `3`)
- <span class="api-param-name">difficulty</span> <span class="api-type">integer</span>: New difficulty rating (`0..99`)

</div>

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">boolean</span> `ok`: True when written
</div>

</div>

## `mew.game`: Save-Level Properties & Inventory Summary {: #mew-game }

Read campaign key-value properties stored in the active `.sav` database and inspect a consolidated summary of the live adventure inventory.

### properties {: .api-func-heading #mew-game-properties }
<div class="api-sig"><span class="sig-ns">mew.game.</span><span class="sig-name">properties</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret">table&lt;string, any&gt;</span></div>
<div class="api-body" markdown="1">

Read all save-level key-value campaign properties from the active SQLite `.sav` `properties` table.

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type">table&lt;string, any&gt;</span> `properties`: Map of save property keys to decoded values
</div>

</div>

### inventory {: .api-func-heading #mew-game-inventory }
<div class="api-sig"><span class="sig-ns">mew.game.</span><span class="sig-name">inventory</span><span class="sig-punct">(</span><span class="sig-punct">)</span> <span class="sig-punct">-&gt;</span> <span class="sig-ret"><a href="#struct-mewinventorystate">MewInventoryState</a></span></div>
<div class="api-body" markdown="1">

Return a summary snapshot of the live adventure inventory (alias of `mew.inventory.state()`, including `butchStorageCount` and `isV12`).

<div class="api-field-label">Returns</div>
<div class="api-returns" markdown="1">
<span class="api-type"><a href="#struct-mewinventorystate">MewInventoryState</a></span> `state`: Live adventure inventory snapshot
</div>

</div>

## Data Structures

<div class="api-jump-list"><a href="#struct-mewhousestate">MewHouseState</a><a href="#struct-mewhousecatinfo">MewHouseCatInfo</a><a href="#struct-mewinventoryitem">MewInventoryItem</a><a href="#struct-mewinventorystate">MewInventoryState</a><a href="#struct-mewshopitem">MewShopItem</a><a href="#struct-mewshopstate">MewShopState</a><a href="#struct-mewlevelupoption">MewLevelUpOption</a><a href="#struct-mewlevelupstate">MewLevelUpState</a><a href="#struct-mewsavecat">MewSaveCat</a><a href="#struct-mewlivecat">MewLiveCat</a><a href="#struct-mewcatvoice">MewCatVoice</a><a href="#struct-mewcatflagsoptions">MewCatFlagsOptions</a><a href="#struct-mewcatbreedingoptions">MewCatBreedingOptions</a></div>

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
| `voice` | <span class="api-type">string</span> | Voice pack identifier |
| `voicePitch` | <span class="api-type">number</span> | Voice pitch multiplier |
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

### MewInventoryItem {: .api-struct-heading #struct-mewinventoryitem }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `name` | <span class="api-type">string</span> | Item GON identifier |
| `bucket` | <span class="api-type">"backpack" &#124; "storage" &#124; "trash" &#124; "butchstorage" &#124; "equipped" &#124; string</span> | Inventory container name (`"butchstorage"` is available on Mewgenics `v1.2+`) |
| `ptr` | <span class="api-type">string</span> | Hex pointer to inventory list node |

</div>

### MewInventoryState {: .api-struct-heading #struct-mewinventorystate }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `available` | <span class="api-type">boolean</span> | True when live adventure inventory is readable |
| `inventoryPtr` | <span class="api-type">string</span> | Hex pointer to live `Inventory*` |
| `adventureCoins` | <span class="api-type">integer</span> | Current adventure coin count |
| `adventureFood` | <span class="api-type">integer</span> | Current adventure food count |
| `adventureBoxes` | <span class="api-type">integer</span> | Current adventure box count |
| `backpackCount` | <span class="api-type">integer</span> | Item count in the backpack bucket |
| `storageCount` | <span class="api-type">integer</span> | Item count in the storage bucket |
| `trashCount` | <span class="api-type">integer</span> | Item count in the trash bucket |
| `butchStorageCount` | <span class="api-type">integer</span> | Item count in the `v1.2` `butchstorage` bucket (`0` on `v1.1`) |
| `equippedCount` | <span class="api-type">integer</span> | Item count in the equipped bucket |
| `totalCount` | <span class="api-type">integer</span> | Total item count across all inventory buckets |
| `isV12` | <span class="api-type">boolean</span> | True when running on Mewgenics `v1.2` or newer |

</div>

### MewShopItem {: .api-struct-heading #struct-mewshopitem }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `index` | <span class="api-type">integer</span> | 1-based slot index accepted by `mew.shop.setCost` and `mew.shop.setStock` |
| `ptr` | <span class="api-type">string</span> | Hex pointer to live `ShopItem*` |
| `type` | <span class="api-type">integer</span> | Engine shop item category enum |
| `engineIndex` | <span class="api-type">integer</span> | Internal shop slot index |
| `cost` | <span class="api-type">integer</span> | Purchase coin cost |
| `stock` | <span class="api-type">integer</span> | Remaining stock count |
| `itemId` | <span class="api-type">string</span> | Item GON identifier |
| `title` | <span class="api-type">string</span> | Localized display title |
| `mandatory` | <span class="api-type">boolean</span> | True when purchase is mandatory |
| `allowDupes` | <span class="api-type">boolean</span> | True when duplicate purchases are allowed |

</div>

### MewShopState {: .api-struct-heading #struct-mewshopstate }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `isOpen` | <span class="api-type">boolean</span> | True when a shop screen is currently open |
| `shopPtr` | <span class="api-type">string</span> | Hex pointer to active `Shop*` |
| `isHouseShop` | <span class="api-type">boolean</span> | True when shop is inside the House |
| `canSteal` | <span class="api-type">boolean</span> | True when stealing is permitted in this shop |
| `isTreasure` | <span class="api-type">boolean</span> | True when shop is a treasure selection screen |
| `treasureComplete` | <span class="api-type">boolean</span> | True when treasure selection has completed |
| `stealCount` | <span class="api-type">integer</span> | Number of stolen items recorded in this shop |
| `advantage` | <span class="api-type">number</span> | Shop roll or pricing advantage modifier |
| `pickCount` | <span class="api-type">integer</span> | Remaining item pick count |
| `itemCount` | <span class="api-type">integer</span> | Number of items stocked in the shop |

</div>

### MewLevelUpOption {: .api-struct-heading #struct-mewlevelupoption }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `index` | <span class="api-type">integer</span> | 1-based option index accepted by `mew.levelup.setOptionFullHeal` |
| `ptr` | <span class="api-type">string</span> | Hex pointer to live `LevelUpOption*` |
| `kind` | <span class="api-type">integer</span> | Option type enum |
| `title` | <span class="api-type">string</span> | Option display title |
| `label` | <span class="api-type">string</span> | Option subtitle or label text |
| `description` | <span class="api-type">string</span> | Option description text |
| `data` | <span class="api-type">string</span> | Ability, passive, or stat GON identifier |
| `intData` | <span class="api-type">integer</span> | Associated numeric parameter |
| `fullHeal` | <span class="api-type">boolean</span> | True when selecting this option grants a full heal |

</div>

### MewLevelUpState {: .api-struct-heading #struct-mewlevelupstate }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `isOpen` | <span class="api-type">boolean</span> | True when a level-up screen is currently open |
| `screenPtr` | <span class="api-type">string</span> | Hex pointer to active `LevelUpScreen*` |
| `catDataPtr` | <span class="api-type">string</span> | Hex pointer to leveling `CatData*` |
| `catName` | <span class="api-type">string</span> | Display name of the leveling cat |
| `isMulticlass` | <span class="api-type">boolean</span> | True when multiclass drafting is active |
| `rerolls` | <span class="api-type">integer</span> | Remaining level-up rerolls |
| `maxRerolls` | <span class="api-type">integer</span> | Maximum level-up rerolls allowed |
| `chosen` | <span class="api-type">boolean</span> | True once an option has been selected |
| `statMultiplier` | <span class="api-type">integer</span> | Stat upgrade multiplier |
| `optionCount` | <span class="api-type">integer</span> | Number of options currently offered |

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
| `gender` | <span class="api-type">integer</span> | Raw engine sex/gender enum (`0`=Male, `1`=Female, `2`=Neutral) |
| `level` | <span class="api-type">integer</span> | Current cat level |
| `className` | <span class="api-type">string</span> | Equipped class collar name |
| `hp` | <span class="api-type">integer</span> | Current hit points |
| `isDead` | <span class="api-type">boolean</span> | True if cat is dead |
| `isRetired` | <span class="api-type">boolean</span> | True if cat is retired |
| `isDonated` | <span class="api-type">boolean</span> | True if cat was donated |
| `onAdventure` | <span class="api-type">boolean</span> | True if cat is currently on an adventure |
| `flags` | <span class="api-type">number</span> | Raw 64-bit `CatData` status bitmask |
| `noBreed` | <span class="api-type">boolean</span> | True when breeding is blocked for this cat |
| `voice` | <span class="api-type">string</span> | Voice pack identifier |
| `voicePitch` | <span class="api-type">number</span> | Voice pitch multiplier |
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
| `lifestage` | <span class="api-type">integer</span> | Life stage enum (`0`=Young, `1`=Midage, `2`=Old) |
| `birthDay` | <span class="api-type">number</span> | Campaign day on which the cat was born |
| `fertility` | <span class="api-type">number</span> | Breeding fertility stat value |
| `inbreeding` | <span class="api-type">number</span> | Coefficient of inbreeding (COI) |
| `libido` | <span class="api-type">number</span> | Breeding libido trait value |
| `sexuality` | <span class="api-type">number</span> | Sexuality preference trait value |
| `aggression` | <span class="api-type">number</span> | Cattery aggression trait value |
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

### MewCatVoice {: .api-struct-heading #struct-mewcatvoice }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `catId` | <span class="api-type">number</span> | Unique save cat ID |
| `name` | <span class="api-type">string</span> | Cat display name |
| `voice` | <span class="api-type">string</span> | Voice pack identifier |
| `pitch` | <span class="api-type">number</span> | Voice pitch multiplier |

</div>

### MewCatFlagsOptions {: .api-struct-heading #struct-mewcatflagsoptions }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `retired` *(optional)* | <span class="api-type">boolean</span> | Set or clear retired flag |
| `noBreed` *(optional)* | <span class="api-type">boolean</span> | Set or clear breeding-protection flag |
| `starving` *(optional)* | <span class="api-type">boolean</span> | Set or clear starving flag |

</div>

### MewCatBreedingOptions {: .api-struct-heading #struct-mewcatbreedingoptions }
<div class="api-body" markdown="1">

| Field | Type | Description |
|---|---|---|
| `fertility` *(optional)* | <span class="api-type">number</span> | Breeding fertility stat value |
| `libido` *(optional)* | <span class="api-type">number</span> | Breeding libido trait value |
| `sexuality` *(optional)* | <span class="api-type">number</span> | Sexuality preference trait value |
| `aggression` *(optional)* | <span class="api-type">number</span> | Cattery aggression trait value |
| `inbreeding` *(optional)* | <span class="api-type">number</span> | Coefficient of inbreeding clamped to `0.0..1.0` |
| `noBreed` *(optional)* | <span class="api-type">boolean</span> | Set or clear breeding-protection flag |

</div>
