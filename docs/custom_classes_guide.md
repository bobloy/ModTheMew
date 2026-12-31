# ModTheMew Custom Classes Guide (v0.11.0)

ModTheMew uses a **two-tier architecture** for custom classes across **Mewgenics `v1.1` and `v1.2` beta ("Butch Jobs")** so players keep full compatibility with the NexusMods / Mewtator `.gon` ecosystem while modders gain a hot-reloadable Lua scripting SDK:

1. **Tier 1 — Zero-Rewrite Support for ALL External `.gon` / Mewtator / DLC Custom Classes**
   - Custom classes do **not** need to be rewritten as ModTheMew Lua mods.
   - At runtime, `ClassRegistry` scans live `SpawnDatabase` tables (`classes`, `abilities`, `ability_templates`, `cat_passives`, `mutations`, `items`, plus `v1.2`'s `butch_quest_config` and `butch_quest_rewards` GON tables) and automatically discovers every non-vanilla collar/class loaded via Mewtator, `-modpaths`, `Scratchpost`, or official DLC alongside any ModTheMew Lua classes.
   - Computes a deterministic multiplayer **`contentHash`**:
     - `"vanilla"` when only the 14 base Mewgenics classes (`Fighter`, `Hunter`, `Mage`, `Medic`, `Tank`, `Thief`, `Colorless`, `Monk`, `Butcher`, `Druid`, `Tinkerer`, `Necromancer`, `Psychic`, `Jester`) are loaded (identical across `v1.1` and `v1.2` beta).
     - `"modded:<12-hex>"` (SHA-256 over sorted lowercase custom class IDs) whenever 1 or more custom classes are active.
   - **Pre-Spawn Safety Guard (`mew.classes.validateCat`):** Before spawning any remote `CatData` v19 blob (when paired with the companion `ModTheMew-MP` plugin for VS, Co-op, or Prestige Gauntlet), ModTheMew validates its collar, spells, passives, and items against live `SpawnDatabase`. Set `mew.classes.setMissingPolicy("strict")` to refuse unsafe spawns cleanly instead of crashing, or keep `"warn"` (default) to log and emit `"classes.missingModDetected"`.
   - **Vanilla vs. Modded Pool Protection (`ModTheMew-MP` on `https://mp.mewvoice.com`):**
     - **Quick Match (`POST /api/matchmake`):** Pairs strictly by `(protocol, mode, gameVersion, contentHash)`.
     - **Rooms & Lobbies (`POST /api/rooms`, `GET /api/lobbies`, `POST /api/rooms/:code/join`):** Exposes `contentHash` and `customClasses[]`; joining a modded room with mismatched mods returns `409 CONTENT_MISMATCH` naming the required custom classes (unless `allowModMismatch: true`).
     - **Prestige Gauntlet (`/api/gauntlet/*`):** Auto-tags uploaded custom-collar defenders; vanilla challengers never pull modded defenders, while modded challengers prioritize matching-modpack defenders and can also fight vanilla defenders.

2. **Tier 2 — First-Class ModTheMew Lua Custom Class SDK (`mew.classes.*`)**
   - Modders can either **define a brand-new custom class in Lua** (declarative `.gon` + optional `v1.2` `"file.swf|ID"` SWF + class-scoped combat hooks) **or** call `mew.classes.attachHooks("Tactician", { ... })` to add scripted Lua combat mechanics onto any existing NexusMods `.gon` custom class without touching C++!

## Authoring a Scripted Custom Class in Lua

See the complete opt-in sample in `mod/lua_mods/custom_class_chronomancer/` (and the full walkthrough in [Custom Classes & GON Data](guides/custom_classes.md)):

```lua
local ok, info = mew.classes.register({
    id = "Chronomancer",
    displayName = "Chronomancer",
    baseClass = "Mage",
    gon = [[
Chronomancer {
    meta { name "Chronomancer" description "Bends turn tempo." }
    graphics { palette 54 }
    attack_pool [ BasicMelee_Fighter ]
    ability_pool [ ChronoPulse ]
    passive_pool [ TimeEcho ]
}
]],
    abilitiesGon = [[ ... ]],
    passivesGon = [[ ... ]],
    hooks = {
        onBeginTurn = function(ctx, fighter)
            mod.log(fighter.name .. " begins turn!")
        end,
        onDealDamage = function(ctx, attacker, target)
            if not ctx.isPreview then ctx.damage = ctx.damage + 2 end
        end,
    },
})
```

### Attaching Lua Mechanics to an Existing NexusMods `.gon` Custom Class

```lua
-- Enhance an already-installed Mewtator .gon class (for example "Tactician") with Lua hooks:
mew.classes.attachHooks("Tactician", {
    onDealDamage = function(ctx, attacker, target)
        if not ctx.isPreview and ctx.backstab then
            ctx.damage = ctx.damage + 1
        end
    end,
})
```

### Runtime Inspection & Pre-Flight Validation

```lua
local scan = mew.classes.scan()
print(scan.contentHash, scan.vanillaCount, scan.customCount)

local rep = mew.classes.validateCat(catIdOrBlobHex)
if not rep.compatible then
    mod.log("Cannot safely spawn cat: " .. rep.summary)
end
```
