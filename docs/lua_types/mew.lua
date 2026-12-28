---@meta
-- ModTheMew LuaLS / EmmyLua Type Definitions (v0.11.0: Lua Modding SDK, Combat Mutators, House/Economy/Breeding, Timers, Native SWF Buttons/Toasts/Confirm, Hotkeys, Text/Audio/VFX, Custom Classes & Multiplayer Suite)
-- Add `"workspace.library": ["path/to/ModTheMew/docs/lua_types"]` to `.luarc.json` in VS Code.

-- ============================================================================
-- Common Primitive & Struct Classes
-- ============================================================================

---@class MewVec2i
---@field x integer Grid X coordinate or delta
---@field y integer Grid Y coordinate or delta

---@class MewBoardSize
---@field width integer Width in tiles (or client window pixels for `mew.input.screenSize`)
---@field height integer Height in tiles (or client window pixels for `mew.input.screenSize`)

---@class MewResolvedTarget
---@field key string Canonical `GameResolver` target key
---@field method "anchor"|"signature"|string Resolution strategy used (`"anchor"` or `"signature"`)
---@field ok boolean True when target resolved cleanly in the current binary
---@field rva string Hex relative virtual address string
---@field detail string Diagnostic detail describing how the target was located or why it failed

---@class MewUiButton
---@field name string Internal role or button identifier
---@field label string Display or setup label text
---@field ptr string Hex pointer address
---@field state integer 0=Idle, 1=Hover, 2=Press, 4=Disabled

---@class MewCapturedError
---@field time string UTC or session timestamp
---@field kind string Error source ("MessageBox", "VEH", "Eval", "ModLoader", etc.)
---@field title string Dialog title or mod context
---@field text string Full error message and stack trace

---@class MewHookSubscriptionInfo
---@field id integer Subscription handle accepted by mew.hooks.off(id)
---@field event string Event name
---@field phase "prefix"|"postfix" Hook execution phase (`"prefix"` or `"postfix"`)
---@field priority integer Lower runs first (default 100)
---@field owner string Owning mod ID
---@field disabled boolean True if auto-disabled after 20 consecutive errors
---@field errors integer Consecutive error count

---@class MewNativeHookInfo
---@field target string Hex target function address
---@field detour string Hex detour function address
---@field trampoline string Hex trampoline address
---@field priority integer Lower runs earlier in native hook chain
---@field modId string Native plugin or host owner ID
---@field targetName string Resolved GameResolver symbol key (if named)

---@class MewPhase5HookStatus
--- [internal]
---@field installed integer Number of internal combat and campaign hooks installed
---@field damage? integer Total `combat.receiveDamage` invocations
---@field applyStatus? integer Total `combat.applyStatus` invocations
---@field removeStatus? integer Total `combat.removeStatus` invocations
---@field die? integer Total `combat.characterDie` invocations
---@field corpsePop? integer Total `combat.corpsePop` invocations
---@field spawn? integer Total `combat.spawnCharacter` invocations
---@field fightEnd? integer Total `combat.fightEnd` invocations
---@field meta? integer Total campaign/meta hook invocations (house, map, shop, level-up, save, UI)
---@field canceled? integer Total events canceled by prefix handlers
---@field summary? string Human-readable hook installation summary

---@class MewSdkHookStatus
--- [internal]
---@field installed integer Number of internal SDK hooks installed
---@field hooks string[] Installed hook keys

---@class MewCustomButtonInfo
---@field id integer Handle returned by `mew.ui.addButton`
---@field scene "MainMenu"|"House"|"PauseMenu"|string Target scene
---@field label string Visible SWF button text
---@field owner string Owning mod ID
---@field injected boolean True once cloned into the live Flash scene

---@class MewHotkeyInfo
---@field id integer Handle returned by `mew.input.onKey`
---@field spec string Key combination (for example, `"Ctrl+Shift+D"`, `"F6"`)
---@field owner string Owning mod ID

---@class MewHouseCatInfo
---@field catId number Unique save cat ID (`CatData` database key)
---@field name string Cat display name
---@field gender integer Raw engine sex/gender enum (`0`=Male, `1`=Female, `2`=Neutral)
---@field level integer Current cat level
---@field className string Equipped class collar name (for example `"Fighter"`, `"Collarless"`)
---@field hp integer Current hit points
---@field isDead boolean True if cat is dead
---@field isRetired boolean True if cat is retired from adventuring
---@field isDonated boolean True if cat has been donated
---@field onAdventure boolean True if cat is currently out on a campaign adventure
---@field state string Human-readable cattery status label
---@field flags number Raw 64-bit `CatData` status bitmask
---@field noBreed boolean True when breeding is blocked for this cat
---@field fertility number Breeding fertility stat value
---@field inbreeding number Coefficient of inbreeding (COI)
---@field libido number Breeding libido trait value
---@field sexuality number Sexuality preference trait value
---@field aggression number Cattery aggression trait value
---@field attack string Non-default basic attack GON name (or `""`)
---@field spell0 string Active ability slot 1 GON name
---@field spell1 string Active ability slot 2 GON name
---@field spell2 string Active ability slot 3 GON name
---@field spell3 string Active ability slot 4 GON name
---@field passive0 string Passive slot 1 GON name
---@field passive1 string Passive slot 2 GON name
---@field disorder0 string Disorder/mutation slot 1 GON name
---@field disorder1 string Disorder/mutation slot 2 GON name
---@field str integer Total Strength stat
---@field dex integer Total Dexterity stat
---@field con integer Total Constitution stat
---@field int integer Total Intelligence stat
---@field spd integer Total Speed stat
---@field cha integer Total Charisma stat
---@field lck integer Total Luck stat
---@field ptr string Hex pointer to live `CatData*`

---@class MewHouseState
---@field available boolean True when `HouseInventory*` is readable in memory
---@field scene string Active foreground scene name
---@field day number Current campaign day
---@field gold integer Current House coin count
---@field food integer Current House food count
---@field blankCollars integer Current blank collar count
---@field storageUpgrades integer Storage upgrades count
---@field housePtr string Hex pointer to cached `House*`
---@field inventoryPtr string Hex pointer to live `HouseInventory*`
---@field furnitureGridPtr string Hex pointer to cached `FurnitureGrid*`

---@class MewAudioStatus
---@field audioCoreReady boolean True once `AudioCore*` has been captured
---@field mewsicReady boolean True once `MewsicController*` has been captured
---@field loadedSetCount integer Number of loaded sound effect sets observed
---@field loadedSets string[] Loaded SFX GON paths

---@class MewModInfo
---@field id string Unique mod identifier from `mod.json` or filename stem
---@field title string Human-readable mod title
---@field version string Mod SemVer string
---@field author string Mod author name
---@field isPackage boolean True for packaged folder mods, false for loose scripts
---@field status "loaded"|"skipped"|"error"|"disabled"|"pending"|string Current loader status
---@field detail string Chunk path or skip/error explanation

---@class MewSaveCat
---@field id integer SQLite cats.key save ID
---@field name string Cat display name
---@field sprite string Cat visual sprite/plate identifier
---@field color string Cat coat color scheme name
---@field collar string Equipped class collar ("Fighter", "Mage", "Hunter", "Collarless", etc.)
---@field className string Alias of collar
---@field level integer Current cat level
---@field gender "Male"|"Female"|"Neutral"|string Gender label
---@field lifestage "Young"|"Midage"|"Old"|string Life stage label
---@field flags number Raw 64-bit CatData status bitmask
---@field isRetired boolean True if cat is retired
---@field isDead boolean True if cat is dead
---@field isDonated boolean True if cat was donated
---@field isTrashed boolean True if cat was trashed/deleted
---@field onAdventure boolean True if cat is currently on an adventure
---@field isVsEligible boolean Living, retired, non-donated, non-trashed
---@field birthday number Campaign day on which the cat was born
---@field coi number Coefficient of inbreeding
---@field voice string Voice pack identifier
---@field blobSize integer Raw LZ4 CatData blob byte length
---@field str integer Total STR
---@field dex integer Total DEX
---@field con integer Total CON
---@field int integer Total INT
---@field spd integer Total SPD
---@field cha integer Total CHA
---@field lck integer Total LCK
---@field totalStats integer Sum of all 7 total stats
---@field attack string Non-default basic attack GON name (or "")
---@field spell0 string Active ability slot 1 GON name
---@field spell1 string Active ability slot 2 GON name
---@field spell2 string Active ability slot 3 GON name
---@field spell3 string Active ability slot 4 GON name
---@field passive0 string Passive slot 1 GON name
---@field passive1 string Passive slot 2 GON name
---@field disorder0 string Disorder/mutation slot 1 GON name
---@field disorder1 string Disorder/mutation slot 2 GON name
---@field spellCount integer Number of non-empty active ability slots
---@field passiveCount integer Number of non-empty passive slots
---@field equipment table<string, string> Map of slot ("head"|"face"|"neck"|"weapon"|"trinket") to item GON ID

---@class MewLiveCat
---@field catId number Unique save cat ID (`CatData` database key)
---@field name string Cat display name
---@field gender string Gender label
---@field level integer Current cat level
---@field className string Equipped class collar name
---@field hp integer Current hit points
---@field isDead boolean True if cat is dead
---@field isRetired boolean True if cat is retired
---@field isDonated boolean True if cat was donated
---@field onAdventure boolean True if cat is currently on an adventure
---@field attack string Non-default basic attack GON name (or `""`)
---@field spell0 string Active ability slot 1 GON name
---@field spell1 string Active ability slot 2 GON name
---@field spell2 string Active ability slot 3 GON name
---@field spell3 string Active ability slot 4 GON name
---@field passive0 string Passive slot 1 GON name
---@field passive1 string Passive slot 2 GON name
---@field disorder0 string Disorder/mutation slot 1 GON name
---@field disorder1 string Disorder/mutation slot 2 GON name
---@field state string Human-readable cattery state name
---@field lifestage string Life stage label (`"Young"`, `"Midage"`, `"Old"`)
---@field birthDay number Campaign day on which the cat was born
---@field fertility number Breeding fertility stat value
---@field inbreeding number Coefficient of inbreeding (COI)
---@field str integer Heritable base STR
---@field dex integer Heritable base DEX
---@field con integer Heritable base CON
---@field int integer Heritable base INT
---@field spd integer Heritable base SPD
---@field cha integer Heritable base CHA
---@field lck integer Heritable base LCK
---@field bonus_str integer Level-up/bonus STR modifier
---@field bonus_dex integer Level-up/bonus DEX modifier
---@field bonus_con integer Level-up/bonus CON modifier
---@field bonus_int integer Level-up/bonus INT modifier
---@field bonus_spd integer Level-up/bonus SPD modifier
---@field bonus_cha integer Level-up/bonus CHA modifier
---@field bonus_lck integer Level-up/bonus LCK modifier
---@field injury_str integer Injury STR penalty (<= 0)
---@field injury_dex integer Injury DEX penalty
---@field injury_con integer Injury CON penalty
---@field injury_int integer Injury INT penalty
---@field injury_spd integer Injury SPD penalty
---@field injury_cha integer Injury CHA penalty
---@field injury_lck integer Injury LCK penalty
---@field total_str integer Combined total STR (`base + bonus + injury`)
---@field total_dex integer Combined total DEX
---@field total_con integer Combined total CON
---@field total_int integer Combined total INT
---@field total_spd integer Combined total SPD
---@field total_cha integer Combined total CHA
---@field total_lck integer Combined total LCK
---@field ptr string Hex pointer to in-memory PersistentCharacter/CatData

---@class MewCombatFighter
---@field name string Unit display name
---@field ptr string Hex pointer to live Character*
---@field hp integer Current hit points
---@field maxHp integer Maximum hit points
---@field barrierHp integer Temporary barrier/shield HP pool
---@field lives integer Remaining extra lives
---@field isDead boolean True when the unit is dead
---@field isPlayer boolean True when controlled by the player side
---@field type string Engine character type identifier
---@field isEnemy boolean True when hostile to player units
---@field isCat boolean True when unit is a cat character
---@field isObject boolean True when entity is a destructible/board object rather than a fighter
---@field isStatic boolean True when entity is an immovable map prop
---@field isRealCombatant boolean True when entity is an active combatant (excludes static props/objects)
---@field faction integer 1=allies/P1, 2=enemies/P2
---@field tileX? integer Present when unit occupies a valid board tile
---@field tileY? integer Present when unit occupies a valid board tile
---@field facingX? integer Facing delta X (-1, 0, or 1)
---@field facingY? integer Facing delta Y (-1, 0, or 1)
---@field str integer Base Strength stat
---@field dex integer Base Dexterity stat
---@field con integer Base Constitution stat
---@field int integer Base Intelligence stat
---@field spd integer Base Speed stat
---@field cha integer Base Charisma stat
---@field lck integer Base Luck stat
---@field buffedStr integer Effective Strength after active buffs/debuffs
---@field buffedDex integer Effective Dexterity after active buffs/debuffs
---@field buffedCon integer Effective Constitution after active buffs/debuffs
---@field buffedInt integer Effective Intelligence after active buffs/debuffs
---@field buffedSpd integer Effective Speed after active buffs/debuffs
---@field baseMovement integer Base movement points per turn
---@field initiative integer Turn-order initiative value
---@field manaRegen integer Mana regenerated per turn
---@field hpRegen integer Hit points regenerated per turn
---@field maxMana integer Maximum mana capacity
---@field critChance number Critical hit probability (`0.0`..`1.0`)
---@field isChampion boolean True when enemy is flagged as a Champion
---@field isElite boolean True when enemy is flagged as an Elite

---@class MewComponentInspection
---@field ptr string Hex pointer to ECS Component*
---@field vtablePtr? string Hex pointer to Component vtable
---@field vtableRva? string Hex RVA of Component vtable
---@field typeId integer Engine Component type ID (85+ for passives/statuses)
---@field typeName string Clean demangled RTTI / Component type string (for example, "Poison", "Burn", "PlayerBrain")
---@field rawRttiName? string Raw MSVC RTTI descriptor string
---@field objId? number Component object ID
---@field enabled boolean True when the ECS component is enabled
---@field deleted? boolean True when marked for deletion by the ECS
---@field started? boolean True when component lifecycle `Start()` has run
---@field isPassive? boolean True when component inherits from Passive
---@field isStatus? boolean True when component inherits from Status
---@field isPassiveOrStatus? boolean True when component is either a Passive or Status
---@field priority? integer Execution priority on passive/status hooks
---@field stacks? integer Status or passive stack count
---@field pendingRemoval? boolean True when scheduled for safe removal on the next tick

---@class MewCatDataInspection
---@field ptr string Hex pointer to CatData*
---@field saveId string Decimal save ID or `"~0ULL"` for session clones
---@field isClone boolean True when spawned as a non-persistent session clone (VS/Co-op)
---@field flags number Raw 64-bit `CatData` status bitmask
---@field level integer Current cat level
---@field collar string Equipped class collar name

---@class MewCharacterInspection
---@field name string Character display name
---@field internalName? string Internal engine/GON name
---@field className? string Equipped class/collar name
---@field ptr string Hex pointer to live Character*
---@field hp integer Current hit points
---@field maxHp integer Maximum hit points
---@field shield? integer Current normal shield points
---@field divineShield? integer Current divine shield stack count
---@field dead boolean True when character is dead
---@field isPlayer? boolean True when player-side cat
---@field isSummon? boolean True when character is a summoned unit
---@field type? string Character type classification string
---@field faction integer Effective combat faction ID (`1`=allies/P1, `2`=enemies/P2)
---@field brainFaction? integer AI brain faction ID
---@field displayedFaction? integer Displayed HUD faction ID
---@field hasTile? boolean True when character is placed on a valid grid tile
---@field tileX integer Current board tile X coordinate
---@field tileY integer Current board tile Y coordinate
---@field facingX integer Facing X delta (`-1`, `0`, or `1`)
---@field facingY integer Facing Y delta (`-1`, `0`, or `1`)
---@field entityPtr string Hex pointer to owning Entity*
---@field worldPtr string Hex pointer to World/Scene*
---@field tacticsObjPtr string Hex pointer to TacticsObject*
---@field brainPtr string Hex pointer to attached Brain*
---@field brainType? string Attached Brain RTTI type (`"PlayerBrain"`, `"GenericBrain"`, etc.)
---@field catDataPtr string Hex pointer to CatData* ("0x0" for non-cat units)
---@field gonDefName string Unit or cat GON definition identifier
---@field saveId? string 64-bit save ID or "~0ULL" for session clones
---@field catFlags? number Raw CatData status flags when catDataPtr is non-null
---@field catData? MewCatDataInspection Structured CatData summary when present
---@field abilities string[] Active ability GON names attached to this character
---@field statuses MewComponentInspection[] Active non-deleted status components on this character
---@field passives MewComponentInspection[] Active non-deleted passive components on this character
---@field components MewComponentInspection[] All live ECS components on owning Entity*

---@class MewImmediateSpawnResult
---@field ok boolean True when unit spawned cleanly onto the board
---@field ptr string Hex pointer to spawned Character*
---@field name string Spawned unit display name
---@field tileX integer Spawn tile X coordinate
---@field tileY integer Spawn tile Y coordinate
---@field faction integer Assigned faction ID (`1`=P1, `2`=P2)
---@field error string Empty on success

---@class MewCombatHookCounts
---@field activeFighter integer Total active-fighter hook observations
---@field damage integer Total damage hook invocations
---@field statRecompute integer Total stat recomputation hook invocations
---@field turnStart integer Total turn-start hook invocations

---@class MewVsHookCounts
---@field beginTurn integer Total `combat.beginTurn` hooks observed
---@field endTurn integer Total `combat.endTurn` hooks observed
---@field ability integer Total `combat.abilityTrigger` hooks observed
---@field enqueueAction integer Total `combat.enqueueAction` hooks observed
---@field canceled integer Total VS actions canceled by prefix handlers

---@class MewVsMatchState
---@field active boolean True while a VS arena match is running
---@field matchOver boolean True once a VS match winner (or draw) has been resolved
---@field isFrozen boolean True when post-KO turn scheduling and status upkeep are halted
---@field isClearedIdle boolean True when standalone ClearArena() left 0 combatants on the board
---@field shouldHaltTurns? boolean True whenever TurnControl turn scheduling is paused (isFrozen or isClearedIdle)
---@field mode string `"hotseat"`, `"online_host"`, `"online_client"`, `"online_join"`, or `"tournament_ai"`
---@field arenaPreset? string Active symmetric VS arena preset ID (`"open_pit"`, `"four_pillars"`, `"twin_bridges"`, `"default"`)
---@field arena? string Alias of `arenaPreset`
---@field p1Count integer Initial number of P1 cats spawned
---@field p2Count integer Initial number of P2 cats spawned
---@field p1Alive integer Currently living P1 cats
---@field p2Alive integer Currently living P2 cats
---@field winnerTeam integer `0`=ongoing, `1`=P1, `2`=P2, `3`=draw
---@field roundCount integer Number of completed VS rounds
---@field humanP2 boolean True when P2 cats use human `PlayerBrain` control
---@field tournamentAi boolean True when both squads use AI `GenericBrain` control
---@field autoEnd boolean True when victory automatically exits the battle scene
---@field localFaction? integer Faction owned by the local client in online VS (`1` or `2`)
---@field summary? string Human-readable one-line match state summary

---@class MewMenuState
---@field installed boolean True when `InGameMenu` hooks have been initialized
---@field hooksOk boolean True when all required menu scene hooks resolved cleanly
---@field inVsBattle boolean True when inside a ModTheMew zero-`-dev_mode` VS Battle scene
---@field originScene string Suspended origin scene (`"MainMenu"`, `"House"`, or `""`)
---@field titleButtonInjected boolean True once native `"VERSUS / CO-OP"` button is live on Title Screen
---@field houseButtonInjected boolean True once native `"GAUNTLET / MP"` button is live on House Screen
---@field pauseButtonInjected boolean True once native `"VERSUS / CO-OP"` / `"LEAVE VS MATCH"` button was configured on Pause Menu
---@field activeScene string Active foreground scene (`"MainMenu"`, `"House"`, `"Battle"`, etc.)
---@field hasDirector boolean True once `MewDirector` has been captured
---@field lastError? string Last scene launcher error string (empty when clean)

---@class MewArenaLayoutResult
---@field ok boolean True when arena layout applied successfully
---@field preset string Applied arena preset ID
---@field arena string Alias of `preset`
---@field presetId? string Canonical preset identifier
---@field boardWidth integer Active tactical board width in tiles
---@field boardHeight integer Active tactical board height in tiles
---@field propsCleared integer Number of default props removed before layout generation
---@field coverSpawned integer Number of symmetric cover obstacles spawned
---@field summary string Human-readable summary of applied layout

---@class MewBoardUnitSyncState
---@field saveId string Decimal save ID or `"~0ULL"` for session clones
---@field name string Combatant display name
---@field faction integer Combat faction ID (`1`=P1, `2`=P2)
---@field hp integer Current hit points
---@field maxHp integer Maximum hit points
---@field shield? integer Current shield value
---@field dead boolean True when unit is dead
---@field tileX integer Tile X coordinate
---@field tileY integer Tile Y coordinate
---@field facingX integer Facing X delta (`-1`, `0`, or `1`)
---@field facingY integer Facing Y delta (`-1`, `0`, or `1`)

---@class MewBoardSnapshot
---@field turnNumber integer Snapshot turn sequence number
---@field boardHash string 16-char uppercase FNV-1a hex board hash
---@field rngHash string 16-char uppercase FNV-1a hex digest of the combat RNG state
---@field rngState? integer[]|string[] 8-word combat xoshiro256 RNG state
---@field units MewBoardUnitSyncState[] Deterministically sorted combatant sync states

---@class MewBoardDiff
---@field inSync boolean True when boardHash, rngHash, and all units match
---@field rngMismatch boolean True when the combat RNG hash differs from the host snapshot
---@field boardHashMismatch boolean True when computed FNV-1a board hash differs
---@field unitCountMismatch boolean True when local and host combatant counts differ
---@field driftedUnitCount integer Number of units with one or more mismatched fields
---@field diffs string[] Human-readable list of drifted unit or RNG fields
---@field summary string One-line diff status summary

---@class MewBoardCorrectionResult
---@field applied boolean True when host snapshot state was written to live memory
---@field unitsCorrected integer Number of units whose HP, shield, tile, or facing was corrected
---@field rngRestored boolean True when combat RNG state was overwritten from the host snapshot
---@field hashBefore string Local board hash prior to applying host correction
---@field hashAfter string Local board hash after applying host correction
---@field targetHash string Authoritative host board hash target
---@field boardConverged? boolean True when `hashAfter == targetHash`
---@field rngConverged? boolean True when local RNG hash matches host RNG hash after restore
---@field converged boolean True when local boardHash and rngHash reconverged to host target
---@field summary string Human-readable reconciliation summary

---@class MewPortableAction
---@field actionKind integer Engine `TurnAction` kind (`2`=Ability/Move, `3`=EndTurn)
---@field slotKind integer -1=none, 0=move, 1=attack, 2=spell, 3=item, 4=endturn, 5=bonus
---@field slotIndex integer 0-based ability slot index within `slotKind` (`-1` if unused)
---@field abilityGonName string Portable ability GON name resolved on the remote actor
---@field actorIndex integer Deterministic combatant index in sorted board order (`-1` if resolved by saveId)
---@field actorSaveId string Actor save ID string or `"~0ULL"`
---@field tileX integer Target tile X coordinate
---@field tileY integer Target tile Y coordinate
---@field orient? integer Packed integer orientation encoding `(orientX, orientY)`
---@field orientX? integer Unpacked orientation X delta
---@field orientY? integer Unpacked orientation Y delta
---@field facingX integer Actor facing X delta at decision time
---@field facingY integer Actor facing Y delta at decision time
---@field rngHashBefore? string Optional pre-action combat RNG hash for drift detection
---@field boardHashBefore? string Optional pre-action board hash for drift detection

---@class MewParsedCatBlob
---@field saveId string Decimal save ID or `"~0ULL"`
---@field catId number Numeric save ID (or `-1` for clones exceeding 32-bit range)
---@field name string Cat display name embedded in the `MTMC` envelope
---@field size integer Raw LZ4 v19 CatData payload length in bytes
---@field blobHex string Uppercase hex encoding of the raw CatData payload

-- ============================================================================
-- EventBus Payload Classes (v0.5.0 Combat, VS, Net & Campaign Hooks)
-- ============================================================================

---@class HookEventBase
---@field event string Event identifier
---@field phase "prefix"|"postfix" Hook execution phase (`"prefix"` or `"postfix"`)
---@field canceled boolean Set true (or call ctx.cancel()) in a prefix hook to cancel
---@field cancel fun() Marks ctx.canceled = true

---@class NextTurnEvent : HookEventBase
---@field turnIndex integer Monotonic turn counter for the combat encounter
---@field turnControlPtr string Hex pointer to TurnControl*
---@field entityCount integer Cached entity count in TurnControl
---@field combatantCount integer Live real combatant count included in boardHash
---@field boardHash string 16-char uppercase FNV-1a hex board hash (zero heap pointers)
---@field rngHash string 16-char uppercase FNV-1a hex digest of combat RNG state

---@class BeginTurnEvent : HookEventBase
---@field actor string Character display name
---@field isPlayer boolean True if player-controlled cat
---@field hp integer Current HP
---@field maxHp integer Maximum HP
---@field faction integer Faction ID (1=P1/allies, 2=P2/enemies)
---@field turnKind integer Engine BeginTurn kind parameter
---@field charPtr string Hex pointer to Character*
---@field rngHash string 16-char uppercase FNV-1a hex digest of combat RNG state

---@class EndTurnEvent : HookEventBase
---@field actor string Character display name
---@field isPlayer boolean True when ending turn belongs to a player-controlled cat
---@field faction integer Character combat faction ID (`1`=P1/allies, `2`=P2/enemies)
---@field charPtr string Hex pointer to Character*

---@class AbilityTriggerEvent : HookEventBase
---@field actor string Source character name
---@field kind integer TurnAction kind (2=Ability/Move, 3=EndTurn)
---@field tileX integer Mutable in prefix: target tile X
---@field tileY integer Mutable in prefix: target tile Y
---@field orientX integer Mutable in prefix: orientation X
---@field orientY integer Mutable in prefix: orientation Y
---@field noCost boolean Mutable in prefix: waive mana/move cost when true
---@field isChain boolean True for follow-up/chained triggers
---@field intentional boolean True when explicitly initiated by actor decision
---@field abilityPtr string Hex pointer to Ability*
---@field actionPtr string Hex pointer to native TurnAction
---@field sourcePtr string Hex pointer to source Character*

---@class EnqueueActionEvent : HookEventBase
---@field actor string Source character name
---@field kind integer TurnAction kind (> 1; 2=Ability/Move, 3=EndTurn)
---@field tileX integer Mutable in prefix: target tile X
---@field tileY integer Mutable in prefix: target tile Y
---@field orientX integer Mutable in prefix: orientation X
---@field orientY integer Mutable in prefix: orientation Y
---@field noCost boolean Mutable in prefix: waive mana/move cost when true
---@field isChain boolean True for follow-up/chained triggers
---@field intentional boolean True when explicitly initiated by actor decision
---@field abilityPtr string Hex pointer to Ability*
---@field actionPtr string Hex pointer to TurnAction*
---@field sourcePtr string Hex pointer to source Character*

---@class RequestActionEvent : HookEventBase
---@field actor string Controlled character name
---@field charPtr string Hex pointer to Character*
---@field brainPtr? string Hex pointer to PlayerBrain* (prefix)
---@field faction? integer Character faction
---@field kind? integer Decided TurnAction kind (> 1 in postfix)
---@field tileX? integer Decided target tile X (postfix)
---@field tileY? integer Decided target tile Y (postfix)
---@field orientX? integer Decided orientation X (postfix)
---@field orientY? integer Decided orientation Y (postfix)
---@field facingX? integer Character facing X at decision time (postfix)
---@field facingY? integer Character facing Y at decision time (postfix)
---@field abilityPtr? string Hex pointer to Ability* (postfix)
---@field abilityGonName? string Resolved ability GON name when available
---@field noCost? boolean (postfix)
---@field rngHash? string Combat RNG hash after decision (postfix)

---@class SlotDynamicValueEvent : HookEventBase
---@field abilityPtr string Hex pointer to Ability*
---@field rngIsolated boolean True when combat RNG guard snapshotted state
---@field callCount integer Total dynamic tooltip evaluation count
---@field rngRestored? boolean True in postfix if mutated RNG state was restored

---@class CatSpawnedEvent : HookEventBase
---@field ok boolean True when clone spawned onto board
---@field catId integer Source save cat ID
---@field ptr string Hex pointer to spawned Character*
---@field name string Spawned cat display name
---@field tileX integer Board tile X where cat spawned
---@field tileY integer Board tile Y where cat spawned
---@field faction integer Assigned combat faction ID (`1`=P1, `2`=P2)
---@field error string Error text when ok == false

---@class ReceiveDamageEvent : HookEventBase
---@field target? string Target character name
---@field targetName string Target character name
---@field targetPtr string Hex pointer to target Character*
---@field attacker? string Source character name
---@field sourceName? string Source character name
---@field sourcePtr? string Hex pointer to source Character* ("0x0" if none)
---@field abilityPtr? string Hex pointer to source Ability*
---@field damage integer Mutable in prefix: incoming damage amount
---@field knockback integer Mutable in prefix: knockback distance
---@field damageType? integer Engine damage type enum
---@field isDirect? boolean True when damage is direct rather than status/DoT tick
---@field missed? boolean Mutable in prefix: true if the attack missed
---@field blocked boolean Mutable in prefix: set true to block the hit
---@field crit boolean Mutable in prefix: critical hit flag
---@field backstab boolean Mutable in prefix: rear-arc backstab flag
---@field piercing? boolean Mutable in prefix: true when damage ignores armor/shield
---@field cantMiss boolean Mutable in prefix: true when hit bypasses evasion
---@field nonLethal? boolean Mutable in prefix: true when hit leaves target at 1 HP
---@field isPreview? boolean True during AI speculative damage preview
---@field speculative? boolean Alias of `isPreview`
---@field allowPreviewMutation? boolean Set true in prefix to write mutations into AI preview evaluations
---@field elements? number|integer[] Element bitmask
---@field elementsHex? string Hex 64-bit element bitmask
---@field damageInstancePtr? string Hex pointer to native DamageInstance*

---@class ApplyStatusEvent : HookEventBase
---@field statusName string GON/engine status identifier (for example, "Poison", "Burn", "Stun")
---@field target? string Recipient character name
---@field targetName string Recipient character name
---@field targetPtr string Hex pointer to recipient Character*
---@field stacks integer Mutable in prefix: status stack delta
---@field source? string Optional applier character name
---@field sourceName? string Optional applier character name
---@field sourcePtr? string Hex pointer to applier Character*
---@field gonDataPtr? string Hex pointer to optional GonObject* status params
---@field damageInstancePtr? string Hex pointer to associated DamageInstance*
---@field resultStatusPtr? string Postfix hex pointer to created/updated Status*

---@class RemoveStatusEvent : HookEventBase
---@field statusPtr string Hex pointer to Status*
---@field statusName string Status identifier being reduced/cleared
---@field target? string Target character name
---@field targetName string Target character name
---@field targetPtr string Hex pointer to target Character*
---@field stacks integer Mutable in prefix: stack count to remove
---@field removeIfZero? boolean Mutable in prefix
---@field currentStacks? integer Current stack count before removal

---@class CharacterDieEvent : HookEventBase
---@field actor string Slain character name
---@field name? string Alias of `actor`
---@field charPtr string Hex pointer to slain Character*
---@field killer? string Attacker character name if killed by a character
---@field killerName? string Alias of `killer`
---@field killerPtr? string Hex pointer to killer Character*
---@field faction integer Slain character faction
---@field isPlayer boolean True if player-side cat
---@field fromDamage? boolean True when death resulted from incoming damage
---@field reviveHp? integer Set >= 1 when canceling death in prefix
---@field tileX? integer Tile X at death
---@field tileY? integer Tile Y at death

---@class CorpsePopEvent : HookEventBase
---@field actor string Corpse character name
---@field name? string Alias of `actor`
---@field charPtr string Hex pointer to Character*
---@field playEffects? boolean Mutable in prefix
---@field tileX? integer Corpse tile X coordinate
---@field tileY? integer Corpse tile Y coordinate

---@class SpawnCharacterEvent : HookEventBase
---@field spawnerPtr string Hex pointer to summoner/spawner Character*
---@field spawnerName string Summoner or spawner display name
---@field spawnedPtr string Hex pointer to newly spawned Character*
---@field spawnedName string Newly spawned character display name
---@field abilityPtr? string Hex pointer to spawning Ability*
---@field actor? string Alias of `spawnedName`
---@field charPtr? string Alias of `spawnedPtr`

---@class FightEndEvent : HookEventBase
---@field levelPtr? string Hex pointer to Level*
---@field won? boolean Alias of `victory`
---@field victory boolean True when player/local side won
---@field winningFaction integer Winning faction ID (1, 2, or 0)
---@field turnCount? integer Total combat turns elapsed
---@field boardHash? string Final 16-char FNV-1a board hash
---@field rngHash? string Final 16-char combat RNG hash

---@class VsMatchLifecycleEvent : HookEventBase
---@field mode string VS match mode (`"hotseat"`, `"online_host"`, `"online_client"`, `"tournament_ai"`)
---@field arenaPreset? string Active symmetric arena preset ID
---@field p1Count integer Initial P1 squad count
---@field p2Count integer Initial P2 squad count
---@field p1Alive integer Surviving P1 cats
---@field p2Alive integer Surviving P2 cats
---@field winnerTeam? integer `0`=ongoing, `1`=P1, `2`=P2, `3`=draw
---@field matchOver? boolean True when match has finished
---@field winnerLabel? string Display label of the winning team
---@field roundCount? integer Number of completed rounds
---@field humanP2? boolean True when P2 uses human `PlayerBrain` control
---@field tournamentAi? boolean True when both squads use AI `GenericBrain` control

---@class VsLobbyLaunchEvent : HookEventBase
---@field mode string Selected lobby launch mode (`"hotseat"`, `"online_host"`, `"online_join"`, `"tournament_ai"`)
---@field roomCode string 4-character relay room code (empty in offline modes)
---@field seat integer Assigned local seat index (`1`..`4`)
---@field isHost boolean True when local player is the match host
---@field arena string Selected symmetric arena preset ID
---@field serverUrl string Configured matchmaker server URL
---@field p1 number[] Selected P1 save cat IDs
---@field p2 number[] Selected P2 save cat IDs

---@class NetP2pPacketEvent : HookEventBase
---@field senderSteamId string Hex SteamID64 (`"0x..."`)
---@field remote string Sender endpoint (`"steam:0x..."` or `"tcp"`)
---@field channel integer Steam networking channel
---@field size integer Packet byte length
---@field payload string UTF-8 decoded packet text
---@field rawHex string Uppercase hex of raw packet bytes

---@class NetConnectionEvent : HookEventBase
---@field kind "connected"|"disconnected"|string Connection lifecycle state (`"connected"` or `"disconnected"`)
---@field type string Wire message type (empty on lifecycle events)
---@field payload string Optional connection detail
---@field remote string Remote endpoint ("ip:port")

---@class NetMessageEvent : HookEventBase
---@field kind "message"|string Always `"message"` for framed network messages
---@field type string Application message type (for example, "VS_HELLO", "VS_ACTION")
---@field payload string UTF-8 framed payload
---@field remote string Sender endpoint ("ip:port")
---@field isBinary? boolean True when delivered via typed binary framing
---@field rawHex? string Uppercase hex of raw payload bytes

---@class HousePassDayEvent : HookEventBase
---@field housePtr? string Hex pointer to live `House*`
---@field day? integer Current campaign day
---@field dayBefore? integer Campaign day before passing day
---@field dayAfter? integer Campaign day after passing day

---@class AdventureBoxEvent : HookEventBase
---@field boxPtr? string Hex pointer to `ButchBox*`
---@field catPtr? string Hex pointer to `CatData*` being placed
---@field catId? integer Save cat ID being placed
---@field catName? string Display name of the placed cat
---@field slotIndex? integer Target adventure party slot index
---@field partyIds? integer[] Save cat IDs in the departing adventure party

---@class MapEnterNodeEvent : HookEventBase
---@field mapFile? string Active map GON file path
---@field nodeGroup? string Map node group identifier
---@field nodeName? string Target map node name
---@field nodeIndex? integer Map node index
---@field nodeType? string Map node category/type string
---@field nodeId? integer Numeric node identifier
---@field nodeKind? string Engine node kind label

---@class ShopBuyItemEvent : HookEventBase
---@field isHouseShop? boolean True when purchase happens inside the House shop
---@field itemType? integer Engine shop item category ID
---@field itemIndex? integer 0-based index of the purchased shop slot
---@field cost integer Mutable in prefix: purchase coin cost
---@field itemId? string Purchased item GON identifier
---@field itemName? string Purchased item display name

---@class LevelUpOptionEvent : HookEventBase
---@field catDataPtr? string Hex pointer to leveling `CatData*`
---@field catId? integer Save ID of the leveling cat
---@field catName string Display name of the leveling cat
---@field rerolls? integer Remaining level-up rerolls
---@field optionKind? integer Selected option type enum
---@field optionId? string Selected ability/passive/stat option GON ID
---@field optionInt? integer Numeric value associated with the selected option

---@class WorldEventChoiceEvent : HookEventBase
---@field eventId? string World event GON identifier
---@field eventName? string World event display name
---@field resultName? string Selected event outcome GON key
---@field choiceKey? string Choice branch key
---@field optionIndex? integer 0-based index of the selected choice

---@class SaveLifecycleEvent : HookEventBase
---@field savePtr? string Hex pointer to `MewSaveFile*`
---@field savePath? string Absolute path or filename of the `.sav` SQLite database
---@field day? integer Current campaign day at save/load time

---@class UiSceneChangedEvent : HookEventBase
---@field sceneName string New engine Scene name ("House", "Battle", "Map", etc.)
---@field scenePtr? string Hex pointer to newly added Scene*
---@field prevSceneName? string Previous foreground Scene name before transition

---@class PopupShowEvent : HookEventBase
---@field title string Native modal popup title text
---@field text string Native modal popup body text

---@class SpawnDefEvent : HookEventBase
---@field defName string Mutable in prefix: GON unit definition name to spawn (swap enemies/variants cleanly!)
---@field spawnDbPtr string Hex pointer to `SpawnDatabase*`
---@field scenePtr string Hex pointer to target `Scene*`
---@field spawnedPtr string Postfix hex pointer to newly created `Character*`

---@class CombatMoveEvent : HookEventBase
---@field tacticsObjPtr string Hex pointer to `TacticsObject*`
---@field charPtr string Hex pointer to `Character*`
---@field actor string Unit display name
---@field fromX integer Previous tile X
---@field fromY integer Previous tile Y
---@field toX integer Mutable in prefix: destination tile X
---@field toY integer Mutable in prefix: destination tile Y
---@field flagA boolean Internal engine movement flag A (teleport/force move)
---@field flagB boolean Internal engine movement flag B (suppress trigger/animation)

---@class CombatFacingChangedEvent : HookEventBase
---@field charPtr string Hex pointer to `Character*`
---@field actor string Unit display name
---@field dirX integer Mutable in prefix: facing delta X
---@field dirY integer Mutable in prefix: facing delta Y

---@class CombatHealEvent : ReceiveDamageEvent
---@field amount integer Positive healed HP amount

---@class LevelUpGenerateOptionsEvent : HookEventBase
---@field screenPtr string Hex pointer to `LevelUpScreen*`
---@field catDataPtr string Hex pointer to `CatData*`
---@field catName string Display name of the leveling cat
---@field isReroll boolean True when player triggered a reroll
---@field rerolls integer Mutable in prefix: available level-up rerolls counter
---@field options? table[] Postfix array of generated level-up option rows
---@field optionCount? integer Postfix option count

---@class WorldEventSetupOptionsEvent : HookEventBase
---@field worldEventPtr string Hex pointer to `WorldEvent*`
---@field eventId string Event GON ID
---@field options? table[] Postfix array of event choice rows
---@field optionCount? integer Postfix option count

---@class ShopOpenEvent : HookEventBase
---@field shopPtr string Hex pointer to `Shop*`
---@field shopName string Shop identifier
---@field isHouseShop boolean True when opened in the House rather than during an adventure
---@field items? table[] Postfix mutable array of `{ index, itemPtr, type, cost, stock, itemId }`
---@field itemCount? integer Number of items stocked in the shop

---@class ShopObtainItemEvent : HookEventBase
---@field shopPtr string Hex pointer to `Shop*`
---@field shopItemPtr string Hex pointer to `ShopItem*`
---@field isHouseShop boolean True when item was obtained in the House shop
---@field itemType integer Engine shop item category ID
---@field cost integer Coin cost paid for the item
---@field itemId string Obtained item GON identifier

---@class HouseDayEvent : HookEventBase
---@field housePtr string Hex pointer to `House*`
---@field day integer Current campaign day

---@class CatMutateEvent : HookEventBase
---@field catStatsPtr string Hex pointer to `CatStats*`
---@field arg1 integer Native mutation parameter 1 (body slot / category)
---@field arg2 integer Native mutation parameter 2 (mutation index / seed)
---@field arg3 integer Native mutation parameter 3 (tier / delta)
---@field arg4 integer Native mutation parameter 4 (flags / extra context)
---@field flag boolean Native mutation boolean flag

---@class InventoryItemAddedEvent : HookEventBase
---@field inventoryPtr string Hex pointer to `Inventory*`
---@field equipmentPtr string Hex pointer to inserted `Equipment*`
---@field itemId string Inserted item GON identifier
---@field location integer Target inventory container/location enum
---@field catId integer Target cat ID if equipped directly (`0` if stashed)

---@class UiTooltipEvent : HookEventBase
---@field tooltipBoxPtr string Hex pointer to native tooltip box object
---@field scene string Active foreground scene name when tooltip rendered

---@class TextLanguageChangedEvent : HookEventBase
---@field language string Active language code (for example `"en"`)
---@field reload boolean True when strings database performed a full reload

---@class AudioNextSongEvent : HookEventBase
---@field mewsicPtr string Hex pointer to `MewsicController*`
---@field fadeSeconds number Crossfade duration in seconds

---@alias MewEventName
---| "combat.nextTurn"
---| "combat.beginTurn"
---| "combat.endTurn"
---| "combat.abilityTrigger"
---| "combat.enqueueAction"
---| "combat.requestAction"
---| "combat.slotDynamicValue"
---| "combat.catSpawned"
---| "combat.receiveDamage"
---| "combat.receiveDamagePassives"
---| "combat.heal"
---| "combat.crit"
---| "combat.miss"
---| "combat.move"
---| "combat.facingChanged"
---| "combat.spawnDef"
---| "combat.applyStatus"
---| "combat.removeStatus"
---| "combat.characterDie"
---| "combat.corpsePop"
---| "combat.spawnCharacter"
---| "combat.fightEnd"
---| "vs.matchStarted"
---| "vs.matchEnded"
---| "vs.lobby_launch"
---| "net.connected"
---| "net.disconnected"
---| "net.message"
---| "net.p2p"
---| "house.passDay"
---| "house.beginDay"
---| "house.endDay"
---| "house.gauntletButtonClicked"
---| "cat.mutate"
---| "inventory.itemAdded"
---| "classes.registered"
---| "classes.missingModDetected"
---| "adventureBox.placeCat"
---| "adventureBox.depart"
---| "map.enterNode"
---| "shop.open"
---| "shop.buyItem"
---| "shop.obtainItem"
---| "levelUp.generateOptions"
---| "levelUp.presentOptions"
---| "levelUp.selectOption"
---| "worldEvent.setupOptions"
---| "worldEvent.doResult"
---| "worldEvent.chooseOption"
---| "save.beforeSave"
---| "save.afterSave"
---| "save.afterLoad"
---| "ui.sceneChanged"
---| "ui.tooltip"
---| "ui.toast"
---| "text.languageChanged"
---| "audio.nextSong"
---| "audio.playSfx"
---| "popup.show"

-- ============================================================================
-- Per-Mod Isolated Context (`mod.*`)
-- ============================================================================

---@class MewModStore
---@field [string] any Direct metatable key access (`mod.config.foo = 1`) for JSON-serializable values
local MewModStore = {}

---Read a key from persistent JSON config/storage, returning `defaultValue` when absent.
---@param key string Key name to read
---@param defaultValue? any Fallback value returned when `key` is absent
---@return any value Stored value or `defaultValue`
function MewModStore.get(key, defaultValue) end

---Set a JSON-serializable value (boolean, number, string, list, or nested table) and persist atomically.
---@param key string Key name to write
---@param value any JSON-serializable value to persist
---@return boolean ok True when written atomically to disk
function MewModStore.set(key, value) end

---Return true when `key` exists in this store.
---@param key string Key name to check
---@return boolean exists True if `key` is present
function MewModStore.has(key) end

---Remove a key from the store.
---@param key string Key name to delete
---@return boolean removed True if `key` existed and was removed
function MewModStore.delete(key) end

---Populate missing keys from `defaultsTbl` without overwriting user-configured keys.
---@param defaultsTbl table<string, any> Default key-value pairs to merge when absent
---@return integer addedCount Number of newly populated keys
function MewModStore.defaults(defaultsTbl) end

---Clear all keys in this mod's store.
---@return boolean ok True when cleared and persisted
function MewModStore.clear() end

---Flush current values (or replace all values with `newTable`) atomically to disk.
---@param newTable? table<string, any> Optional full replacement table to save
---@return boolean ok True when flushed cleanly
function MewModStore.save(newTable) end

---Force-reload values from disk (`lua_mods/<id>/config.json` or `mod_storage/<id>.json`).
---@return table<string, any> data Reloaded key-value table
function MewModStore.reload() end

---Return a snapshot copy of all stored key-value pairs.
---@return table<string, any> data Shallow snapshot of all stored entries
function MewModStore.all() end

---Return the resolved absolute JSON file path on disk.
---@return string filePath Absolute path to the backing JSON file
function MewModStore.path() end

---@class MewModContext
---@field id string Unique mod ID from mod.json (or folder name)
---@field title string Human-readable mod title
---@field version string SemVer string (for example, "0.3.0")
---@field author string Mod author name
---@field dir string Absolute path to this mod's directory
---@field config MewModStore Persistent mod settings (`lua_mods/<mod.id>/config.json`)
---@field storage MewModStore Save-isolated persistent mod data (`mod_storage/<mod.id>.json`, never mutates `.sav`)
mod = {}

---Write a log entry prefixed with `[Mod:<mod.id>]` to `modthemew.log` and the F8 HUD.
---@param msg string Message text to log
function mod.log(msg) end

---Execute another Lua file relative to `mod.dir` inside this mod's isolated `_ENV` (sandboxed against `..` traversal).
---@param relPath string Relative path such as `"rules/scoring.lua"` or `"helpers"`
---@return any
function mod.include(relPath) end

---Subscribe a cancellable prefix hook automatically tagged with `mod.id`.
---@overload fun(eventName: "combat.nextTurn", fn: fun(ctx: NextTurnEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "combat.beginTurn", fn: fun(ctx: BeginTurnEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "combat.endTurn", fn: fun(ctx: EndTurnEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "combat.abilityTrigger", fn: fun(ctx: AbilityTriggerEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "combat.enqueueAction", fn: fun(ctx: EnqueueActionEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "combat.requestAction", fn: fun(ctx: RequestActionEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "combat.slotDynamicValue", fn: fun(ctx: SlotDynamicValueEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "combat.receiveDamage", fn: fun(ctx: ReceiveDamageEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "combat.receiveDamagePassives", fn: fun(ctx: ReceiveDamageEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "combat.applyStatus", fn: fun(ctx: ApplyStatusEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "combat.removeStatus", fn: fun(ctx: RemoveStatusEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "combat.characterDie", fn: fun(ctx: CharacterDieEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "combat.corpsePop", fn: fun(ctx: CorpsePopEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "combat.spawnCharacter", fn: fun(ctx: SpawnCharacterEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "combat.fightEnd", fn: fun(ctx: FightEndEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "net.connected", fn: fun(ctx: NetConnectionEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "net.disconnected", fn: fun(ctx: NetConnectionEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "net.message", fn: fun(ctx: NetMessageEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "house.passDay", fn: fun(ctx: HousePassDayEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "adventureBox.placeCat", fn: fun(ctx: AdventureBoxEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "adventureBox.depart", fn: fun(ctx: AdventureBoxEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "map.enterNode", fn: fun(ctx: MapEnterNodeEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "shop.buyItem", fn: fun(ctx: ShopBuyItemEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "levelUp.selectOption", fn: fun(ctx: LevelUpOptionEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "worldEvent.doResult", fn: fun(ctx: WorldEventChoiceEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "worldEvent.chooseOption", fn: fun(ctx: WorldEventChoiceEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "save.beforeSave", fn: fun(ctx: SaveLifecycleEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "ui.sceneChanged", fn: fun(ctx: UiSceneChangedEvent): boolean|nil, priority?: integer): integer
---@param eventName MewEventName|string EventBus hook name to subscribe to
---@param fn fun(ctx: HookEventBase|table): boolean|nil Prefix callback; return `false` or call `ctx.cancel()` to cancel
---@param priority? integer Priority order (0-9 framework, 10-49 core, 50-99 libraries, 100+ mods; default 100)
---@return integer subscriptionId Handle accepted by `mew.hooks.off`
function mod.prefix(eventName, fn, priority) end

---Subscribe a postfix hook automatically tagged with `mod.id`.
---@overload fun(eventName: "combat.nextTurn", fn: fun(ctx: NextTurnEvent), priority?: integer): integer
---@overload fun(eventName: "combat.beginTurn", fn: fun(ctx: BeginTurnEvent), priority?: integer): integer
---@overload fun(eventName: "combat.endTurn", fn: fun(ctx: EndTurnEvent), priority?: integer): integer
---@overload fun(eventName: "combat.abilityTrigger", fn: fun(ctx: AbilityTriggerEvent), priority?: integer): integer
---@overload fun(eventName: "combat.enqueueAction", fn: fun(ctx: EnqueueActionEvent), priority?: integer): integer
---@overload fun(eventName: "combat.requestAction", fn: fun(ctx: RequestActionEvent), priority?: integer): integer
---@overload fun(eventName: "combat.slotDynamicValue", fn: fun(ctx: SlotDynamicValueEvent), priority?: integer): integer
---@overload fun(eventName: "combat.catSpawned", fn: fun(ctx: CatSpawnedEvent), priority?: integer): integer
---@overload fun(eventName: "combat.receiveDamage", fn: fun(ctx: ReceiveDamageEvent), priority?: integer): integer
---@overload fun(eventName: "combat.receiveDamagePassives", fn: fun(ctx: ReceiveDamageEvent), priority?: integer): integer
---@overload fun(eventName: "combat.applyStatus", fn: fun(ctx: ApplyStatusEvent), priority?: integer): integer
---@overload fun(eventName: "combat.removeStatus", fn: fun(ctx: RemoveStatusEvent), priority?: integer): integer
---@overload fun(eventName: "combat.characterDie", fn: fun(ctx: CharacterDieEvent), priority?: integer): integer
---@overload fun(eventName: "combat.corpsePop", fn: fun(ctx: CorpsePopEvent), priority?: integer): integer
---@overload fun(eventName: "combat.spawnCharacter", fn: fun(ctx: SpawnCharacterEvent), priority?: integer): integer
---@overload fun(eventName: "combat.fightEnd", fn: fun(ctx: FightEndEvent), priority?: integer): integer
---@overload fun(eventName: "vs.matchStarted", fn: fun(ctx: VsMatchLifecycleEvent), priority?: integer): integer
---@overload fun(eventName: "vs.matchEnded", fn: fun(ctx: VsMatchLifecycleEvent), priority?: integer): integer
---@overload fun(eventName: "net.connected", fn: fun(ctx: NetConnectionEvent), priority?: integer): integer
---@overload fun(eventName: "net.disconnected", fn: fun(ctx: NetConnectionEvent), priority?: integer): integer
---@overload fun(eventName: "net.message", fn: fun(ctx: NetMessageEvent), priority?: integer): integer
---@overload fun(eventName: "house.passDay", fn: fun(ctx: HousePassDayEvent), priority?: integer): integer
---@overload fun(eventName: "adventureBox.placeCat", fn: fun(ctx: AdventureBoxEvent), priority?: integer): integer
---@overload fun(eventName: "adventureBox.depart", fn: fun(ctx: AdventureBoxEvent), priority?: integer): integer
---@overload fun(eventName: "map.enterNode", fn: fun(ctx: MapEnterNodeEvent), priority?: integer): integer
---@overload fun(eventName: "shop.buyItem", fn: fun(ctx: ShopBuyItemEvent), priority?: integer): integer
---@overload fun(eventName: "levelUp.selectOption", fn: fun(ctx: LevelUpOptionEvent), priority?: integer): integer
---@overload fun(eventName: "worldEvent.doResult", fn: fun(ctx: WorldEventChoiceEvent), priority?: integer): integer
---@overload fun(eventName: "worldEvent.chooseOption", fn: fun(ctx: WorldEventChoiceEvent), priority?: integer): integer
---@overload fun(eventName: "save.afterSave", fn: fun(ctx: SaveLifecycleEvent), priority?: integer): integer
---@overload fun(eventName: "ui.sceneChanged", fn: fun(ctx: UiSceneChangedEvent), priority?: integer): integer
---@param eventName MewEventName|string EventBus hook name to subscribe to
---@param fn fun(ctx: HookEventBase|table) Postfix callback executed after the engine operation completes
---@param priority? integer Execution priority order (default `100`)
---@return integer subscriptionId Handle accepted by `mew.hooks.off`
function mod.postfix(eventName, fn, priority) end

---Publish a shared cross-mod Lua API table owned by `mod.id` (retrievable via `mew.api.get(apiName)`).
---@param apiName string Unique shared API identifier
---@param tbl table Lua table of exported functions and data
---@return boolean ok True when registered cleanly
function mod.registerApi(apiName, tbl) end

-- ============================================================================
-- ModTheMew Root Namespace (`mew.*`)
-- ============================================================================

---@class MewHooksApi
local MewHooksApi = {}

---Subscribe a cancellable prefix handler on the EventBus.
---@overload fun(eventName: "combat.nextTurn", fn: fun(ctx: NextTurnEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "combat.beginTurn", fn: fun(ctx: BeginTurnEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "combat.endTurn", fn: fun(ctx: EndTurnEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "combat.abilityTrigger", fn: fun(ctx: AbilityTriggerEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "combat.enqueueAction", fn: fun(ctx: EnqueueActionEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "combat.requestAction", fn: fun(ctx: RequestActionEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "combat.slotDynamicValue", fn: fun(ctx: SlotDynamicValueEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "combat.receiveDamage", fn: fun(ctx: ReceiveDamageEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "combat.receiveDamagePassives", fn: fun(ctx: ReceiveDamageEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "combat.applyStatus", fn: fun(ctx: ApplyStatusEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "combat.removeStatus", fn: fun(ctx: RemoveStatusEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "combat.characterDie", fn: fun(ctx: CharacterDieEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "combat.fightEnd", fn: fun(ctx: FightEndEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "net.message", fn: fun(ctx: NetMessageEvent): boolean|nil, priority?: integer): integer
---@param eventName MewEventName|string EventBus hook name to subscribe to
---@param fn fun(ctx: HookEventBase|table): boolean|nil Prefix callback; return `false` or call `ctx.cancel()` to cancel
---@param priority? integer Execution priority order (default `100`)
---@return integer subscriptionId Handle accepted by `mew.hooks.off`
function MewHooksApi.prefix(eventName, fn, priority) end

---Subscribe a postfix handler on the EventBus.
---@overload fun(eventName: "combat.nextTurn", fn: fun(ctx: NextTurnEvent), priority?: integer): integer
---@overload fun(eventName: "combat.beginTurn", fn: fun(ctx: BeginTurnEvent), priority?: integer): integer
---@overload fun(eventName: "combat.endTurn", fn: fun(ctx: EndTurnEvent), priority?: integer): integer
---@overload fun(eventName: "combat.abilityTrigger", fn: fun(ctx: AbilityTriggerEvent), priority?: integer): integer
---@overload fun(eventName: "combat.enqueueAction", fn: fun(ctx: EnqueueActionEvent), priority?: integer): integer
---@overload fun(eventName: "combat.requestAction", fn: fun(ctx: RequestActionEvent), priority?: integer): integer
---@overload fun(eventName: "combat.slotDynamicValue", fn: fun(ctx: SlotDynamicValueEvent), priority?: integer): integer
---@overload fun(eventName: "combat.catSpawned", fn: fun(ctx: CatSpawnedEvent), priority?: integer): integer
---@overload fun(eventName: "combat.receiveDamage", fn: fun(ctx: ReceiveDamageEvent), priority?: integer): integer
---@overload fun(eventName: "combat.applyStatus", fn: fun(ctx: ApplyStatusEvent), priority?: integer): integer
---@overload fun(eventName: "combat.characterDie", fn: fun(ctx: CharacterDieEvent), priority?: integer): integer
---@overload fun(eventName: "combat.fightEnd", fn: fun(ctx: FightEndEvent), priority?: integer): integer
---@overload fun(eventName: "vs.matchStarted", fn: fun(ctx: VsMatchLifecycleEvent), priority?: integer): integer
---@overload fun(eventName: "vs.matchEnded", fn: fun(ctx: VsMatchLifecycleEvent), priority?: integer): integer
---@overload fun(eventName: "net.connected", fn: fun(ctx: NetConnectionEvent), priority?: integer): integer
---@overload fun(eventName: "net.disconnected", fn: fun(ctx: NetConnectionEvent), priority?: integer): integer
---@overload fun(eventName: "net.message", fn: fun(ctx: NetMessageEvent), priority?: integer): integer
---@param eventName MewEventName|string EventBus hook name to subscribe to
---@param fn fun(ctx: HookEventBase|table) Postfix callback executed after the engine operation completes
---@param priority? integer Execution priority order (default `100`)
---@return integer subscriptionId Handle accepted by `mew.hooks.off`
function MewHooksApi.postfix(eventName, fn, priority) end

---Alias for `mew.hooks.prefix` subscribing a priority-ordered handler on the EventBus.
---@overload fun(eventName: "combat.beginTurn", fn: fun(ctx: BeginTurnEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "combat.endTurn", fn: fun(ctx: EndTurnEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "combat.abilityTrigger", fn: fun(ctx: AbilityTriggerEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "combat.enqueueAction", fn: fun(ctx: EnqueueActionEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "combat.receiveDamage", fn: fun(ctx: ReceiveDamageEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "combat.applyStatus", fn: fun(ctx: ApplyStatusEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "combat.characterDie", fn: fun(ctx: CharacterDieEvent): boolean|nil, priority?: integer): integer
---@param eventName MewEventName|string EventBus hook name to subscribe to
---@param fn fun(ctx: HookEventBase|table): boolean|nil Prefix callback; return `false` or call `ctx.cancel()` to cancel
---@param priority? integer Execution priority order (default `100`)
---@return integer subscriptionId Handle accepted by `mew.hooks.off`
function MewHooksApi.on(eventName, fn, priority) end

---Remove an active hook subscription by ID.
---@param subscriptionId integer Subscription handle returned by `prefix`, `postfix`, or `on`
---@return boolean removed True if the subscription existed and was removed
function MewHooksApi.off(subscriptionId) end

---Emit a custom cross-mod event (runs prefix handlers, then postfix unless canceled).
---@param eventName string Custom event identifier (for example `"my_mod.waveStarted"`)
---@param ctx? table Mutable context table passed to subscribers
---@return boolean allowed True if NOT canceled by any prefix handler
function MewHooksApi.emit(eventName, ctx) end

---Return a snapshot of all active prefix and postfix Lua hook subscriptions.
---@return MewHookSubscriptionInfo[]
function MewHooksApi.list() end

---Return count of native C-ABI inline hooks registered through `ModTheMewBoot.dll`.
---@return integer
function MewHooksApi.nativeCount() end

---Return metadata for all native C-ABI inline hooks registered through `ModTheMewBoot.dll`.
---@return MewNativeHookInfo[]
function MewHooksApi.nativeList() end

--- [internal] Return internal combat and campaign hook installation status and invocation counters.
---@return MewPhase5HookStatus
function MewHooksApi.phase5() end

--- [internal] Return internal SDK hook installation status and active hook keys.
---@return MewSdkHookStatus
function MewHooksApi.sdk() end

---@class MewCombatApi
local MewCombatApi = {}

---Return a snapshot array of all live real combatants on the battle board (excluding static objects and map props).
---@return MewCombatFighter[] fighters Ordered list of active combatants
function MewCombatApi.all() end

---Return the total number of live real combatants currently cached on the battle board.
---@return integer count Number of active combatants
function MewCombatApi.count() end

---Return a snapshot array of all player-controlled cats currently in combat.
---@return MewCombatFighter[] players Active player combatants
function MewCombatApi.players() end

---Return a snapshot array of all enemy units currently in combat.
---@return MewCombatFighter[] enemies Active enemy combatants
function MewCombatApi.enemies() end

---Look up a single live combatant by display name or `"0x..."` native `Character*` hex pointer.
---@param nameOrHexPtr string Character display name or `"0x..."` hex pointer
---@return MewCombatFighter|nil fighter Fighter snapshot, or `nil` if not found
function MewCombatApi.get(nameOrHexPtr) end

---Inspect a combatant's full native state, pointers, attached brain type, CatData, abilities, statuses (`stacks`), passives, and Entity components.
---Defaults to the active turn-taker when `nameOrHexPtr` is omitted.
---@param nameOrHexPtr? string Optional character name or `"0x..."` hex pointer (defaults to active turn-taker)
---@return MewCharacterInspection|nil inspection Full inspection table, or `nil` if unresolved
function MewCombatApi.inspect(nameOrHexPtr) end

---Return the display name of the combatant currently taking their turn (or `""` outside combat).
---@return string actorName Display name of the active fighter
function MewCombatApi.activeFighter() end

---Return the current tactical grid dimensions (`width`, `height`), or `nil` when no Battle board is active.
---@return MewBoardSize|nil size Active board grid dimensions
function MewCombatApi.boardSize() end

---Return the current board tile `{ x, y }` occupied by `nameOrPtr`, or `nil` if off-board or unresolved.
---@param nameOrPtr string Character name or `"0x..."` hex pointer
---@return MewVec2i|nil pos Grid coordinates `{ x, y }`
function MewCombatApi.tile(nameOrPtr) end

---Return the unit's current facing vector `{ x, y }` (each component `-1`, `0`, or `1`), or `nil` if unresolved.
---@param nameOrPtr string Character name or `"0x..."` hex pointer
---@return MewVec2i|nil dir Facing delta `{ x, y }`
function MewCombatApi.facing(nameOrPtr) end

---Set a combatant's facing direction vector `(dx, dy)` immediately.
---@param nameOrPtr string Character name or `"0x..."` hex pointer
---@param dx integer Facing X delta (`-1`, `0`, or `1`)
---@param dy integer Facing Y delta (`-1`, `0`, or `1`)
---@return boolean ok True when facing was updated
function MewCombatApi.setFacing(nameOrPtr, dx, dy) end

---Return the unit's combat faction ID (`1`=allies/P1, `2`=enemies/P2, `-1` if unresolved).
---@param nameOrPtr string Character name or `"0x..."` hex pointer
---@return integer faction Combat faction ID
function MewCombatApi.faction(nameOrPtr) end

---Reassign a combatant's combat faction (`1`=allies/P1, `2`=enemies/P2) across AI brain and display fields.
---@param nameOrPtr string Character name or `"0x..."` hex pointer
---@param faction integer Target faction ID (`1` or `2`)
---@return boolean ok True when faction was updated
function MewCombatApi.setFaction(nameOrPtr, faction) end

---Teleport or reposition a live combatant onto board tile `(x, y)`.
---@param nameOrPtr string Character name or `"0x..."` hex pointer
---@param x integer Destination tile X coordinate
---@param y integer Destination tile Y coordinate
---@return boolean ok True when the unit moved onto `(x, y)`
function MewCombatApi.moveUnit(nameOrPtr, x, y) end

---Force the engine to recompute a combatant's derived stats after writing base attributes or buffs.
---@param nameOrPtr string Character name or `"0x..."` hex pointer
function MewCombatApi.recomputeStats(nameOrPtr) end

---Directly set a combatant's current hit points in live memory.
---@param nameOrPtr string Character name or `"0x..."` hex pointer
---@param value integer New current HP value
function MewCombatApi.setHp(nameOrPtr, value) end

---Directly set a combatant's maximum hit points in live memory.
---@param nameOrPtr string Character name or `"0x..."` hex pointer
---@param value integer New maximum HP value
function MewCombatApi.setMaxHp(nameOrPtr, value) end

---Write one of a combatant's 7 core base stats (`str`, `dex`, `con`, `int`, `spd`, `cha`, `lck`). Call `mew.combat.recomputeStats` afterward if derived values need refreshing.
---@param nameOrPtr string Character name or `"0x..."` hex pointer
---@param stat "str"|"dex"|"con"|"int"|"spd"|"cha"|"lck"|string Case-insensitive stat name
---@param value integer New stat value
function MewCombatApi.setStat(nameOrPtr, stat, value) end

---Restore `amount` hit points to a live combatant (capped at `maxHp`).
---@param nameOrPtr string Character name or `"0x..."` hex pointer
---@param amount integer Hit points to restore
function MewCombatApi.heal(nameOrPtr, amount) end

---Subtract `amount` hit points from a live combatant directly via the combat proxy.
---@param nameOrPtr string Character name or `"0x..."` hex pointer
---@param amount integer Damage amount to apply
function MewCombatApi.damage(nameOrPtr, amount) end

---Immediately slay a live combatant on the battle board.
---@param nameOrPtr string Character name or `"0x..."` hex pointer
function MewCombatApi.kill(nameOrPtr) end

---Revive a slain combatant on the battle board with `hp` hit points.
---@param nameOrPtr string Character name or `"0x..."` hex pointer
---@param hp integer Hit points to revive with
function MewCombatApi.revive(nameOrPtr, hp) end

---Check whether all native spawner hooks and Battle board pointers are ready for `spawnRetiredCat`.
---@return boolean ready True when retired-cat spawning is ready
---@return string missingKey Name of the missing resolver key when `ready` is `false` (empty on success)
function MewCombatApi.canSpawn() end

---Clone and spawn a retired cat from the local `.sav` SQLite database onto tile `(tileX, tileY)`. Queues safely on the battle main thread by default (emitting `combat.catSpawned`); pass `immediate = true` only when already running inside a main-thread combat hook.
---@param catId integer Save cat ID from `mew.cats.retired()` or `mew.cats.list()`
---@param tileX integer Destination tile X coordinate
---@param tileY integer Destination tile Y coordinate
---@param faction? integer Combat faction ID (`1`=P1/allies, `2`=P2/enemies; default `1`)
---@param faceX? integer Initial facing X delta (default `1`)
---@param faceY? integer Initial facing Y delta (default `0`)
---@param immediate? boolean Execute synchronously on current thread and return `MewImmediateSpawnResult` (default `false`)
---@return boolean|MewImmediateSpawnResult result `true` when queued asynchronously, or `MewImmediateSpawnResult` when `immediate` is `true`
function MewCombatApi.spawnRetiredCat(catId, tileX, tileY, faction, faceX, faceY, immediate) end

---Return diagnostic invocation counters for core combat native hooks (`activeFighter`, `damage`, `statRecompute`, `turnStart`).
---@return MewCombatHookCounts counts Native combat hook invocation counts
function MewCombatApi.hookCounts() end

---Apply a battle status effect directly to a live combatant.
---@param nameOrPtr string Target unit name or `"0x..."` pointer
---@param statusName string Status GON name (for example `"Thorns"`, `"Poison"`, `"Burn"`, `"Stun"`)
---@param stacks? integer Default `1`
---@param sourceChar? string Optional source unit name or `"0x..."` pointer
---@return boolean ok, string statusPtrOrError
function MewCombatApi.applyStatus(nameOrPtr, statusName, stacks, sourceChar) end

---Reduce stacks on or completely remove a status or passive from a live combatant.
---@param nameOrPtr string Target unit name or `"0x..."` pointer
---@param statusName string Status or passive name
---@param stacks? integer `0` removes the component entirely; `>0` removes N stacks
---@param removeIfZero? boolean Default `true`
---@return boolean ok, string errorOrEmpty
function MewCombatApi.removeStatus(nameOrPtr, statusName, stacks, removeIfZero) end

---Return true when the unit currently has at least 1 active stack of `statusName`.
---@param nameOrPtr string Character name or `"0x..."` hex pointer
---@param statusName string Status GON name (for example `"Poison"`, `"Thorns"`)
---@return boolean active True when at least one stack is active
function MewCombatApi.hasStatus(nameOrPtr, statusName) end

---Return total active stack count of `statusName` on the unit (`0` if absent).
---@param nameOrPtr string Character name or `"0x..."` hex pointer
---@param statusName string Status GON name
---@return integer stacks Current stack count (`0` if absent)
function MewCombatApi.statusStacks(nameOrPtr, statusName) end

---Attach a passive component directly to a live combatant.
---@param nameOrPtr string Character name or `"0x..."` hex pointer
---@param passiveName string Passive GON name
---@param level? integer Passive tier/level (default `1`)
---@return boolean ok, string passivePtrOrError
function MewCombatApi.addPassive(nameOrPtr, passiveName, level) end

---Remove an active passive component from a live combatant.
---@param nameOrPtr string Character name or `"0x..."` hex pointer
---@param passiveName string Passive GON name to remove
---@return boolean ok, string errorOrEmpty
function MewCombatApi.removePassive(nameOrPtr, passiveName) end

---Attach a board-wide global passive to the active battle grid.
---@param passiveName string Global passive GON name
---@param level? integer Passive tier/level (default `1`)
---@return boolean ok, string passivePtrOrError
function MewCombatApi.addGlobalPassive(passiveName, level) end

---Grant a live ability to any combatant and refresh the player ability bar if applicable.
---@param nameOrPtr string Character name or `"0x..."` hex pointer
---@param abilityName string Ability GON name
---@param level? integer Ability upgrade level (default `0`)
---@return boolean ok, string abilityPtrOrError
function MewCombatApi.addAbility(nameOrPtr, abilityName, level) end

---Return true when `abilityName` is attached to `nameOrPtr`.
---@param nameOrPtr string Character name or `"0x..."` hex pointer
---@param abilityName string Ability GON name to check
---@return boolean hasAbility True if attached
function MewCombatApi.hasAbility(nameOrPtr, abilityName) end

---Return array of attached ability GON names on `nameOrPtr`.
---@param nameOrPtr string Character name or `"0x..."` hex pointer
---@return string[] abilityNames Attached ability GON names
function MewCombatApi.abilities(nameOrPtr) end

---Read a combatant's current mana.
---@param nameOrPtr string Character name or `"0x..."` hex pointer
---@return integer mana Current mana points
function MewCombatApi.mana(nameOrPtr) end

---Set a combatant's current mana.
---@param nameOrPtr string Character name or `"0x..."` hex pointer
---@param value integer New mana value
---@return boolean ok True when written
function MewCombatApi.setMana(nameOrPtr, value) end

---Read a combatant's maximum mana.
---@param nameOrPtr string Character name or `"0x..."` hex pointer
---@return integer maxMana Current maximum mana
function MewCombatApi.maxMana(nameOrPtr) end

---Set a combatant's maximum mana.
---@param nameOrPtr string Character name or `"0x..."` hex pointer
---@param value integer New maximum mana value
---@return boolean ok True when written
function MewCombatApi.setMaxMana(nameOrPtr, value) end

---Read a combatant's current shield points.
---@param nameOrPtr string Character name or `"0x..."` hex pointer
---@return integer shield Current shield points
function MewCombatApi.shield(nameOrPtr) end

---Set a combatant's current shield points.
---@param nameOrPtr string Character name or `"0x..."` hex pointer
---@param value integer New shield value
---@return boolean ok True when written
function MewCombatApi.setShield(nameOrPtr, value) end

---Read a combatant's current divine shield stack count.
---@param nameOrPtr string Character name or `"0x..."` hex pointer
---@return integer divineShield Current divine shield stacks
function MewCombatApi.divineShield(nameOrPtr) end

---Set a combatant's divine shield stack count.
---@param nameOrPtr string Character name or `"0x..."` hex pointer
---@param value integer New divine shield stack count
---@return boolean ok True when written
function MewCombatApi.setDivineShield(nameOrPtr, value) end

---Read a combatant's remaining movement points for the current turn.
---@param nameOrPtr string Character name or `"0x..."` hex pointer
---@return integer movePoints Remaining movement points
function MewCombatApi.movePoints(nameOrPtr) end

---Set a combatant's remaining movement points for the current turn.
---@param nameOrPtr string Character name or `"0x..."` hex pointer
---@param value integer New remaining movement points
---@return boolean ok True when written
function MewCombatApi.setMovePoints(nameOrPtr, value) end

---Read a combatant's remaining action points for the current turn.
---@param nameOrPtr string Character name or `"0x..."` hex pointer
---@return integer actPoints Remaining action points
function MewCombatApi.actPoints(nameOrPtr) end

---Set a combatant's remaining action points for the current turn.
---@param nameOrPtr string Character name or `"0x..."` hex pointer
---@param value integer New remaining action points
---@return boolean ok True when written
function MewCombatApi.setActPoints(nameOrPtr, value) end

---Spawn any GON-defined unit onto `(tileX, tileY)` on the live Battle board.
---@param defName string GON character definition name (for example `"Rat"`, `"AlleyCat"`)
---@param tileX integer Destination tile X coordinate
---@param tileY integer Destination tile Y coordinate
---@param faction? integer Combat faction ID (`1`=allies, `2`=enemies; default `2`)
---@return boolean ok, string charPtrOrError
function MewCombatApi.spawnUnit(defName, tileX, tileY, faction) end

---Spawn a tactical hazard or tile onto `(tileX, tileY)` on the live Battle board.
---@param tileName string GON tile definition name
---@param tileX integer Destination tile X coordinate
---@param tileY integer Destination tile Y coordinate
---@return boolean ok, string tilePtrOrError
function MewCombatApi.spawnTile(tileName, tileX, tileY) end

---Return the fighter currently occupying tile `(x, y)` or `nil`.
---@param x integer Board tile X coordinate
---@param y integer Board tile Y coordinate
---@return MewCombatFighter|nil fighter Occupying combatant, or `nil` if empty
function MewCombatApi.unitAt(x, y) end

---Return all fighters within Manhattan distance `radius` of `(x, y)`.
---@param x integer Center tile X coordinate
---@param y integer Center tile Y coordinate
---@param radius integer Maximum Manhattan distance (`|dx| + |dy| <= radius`)
---@return MewCombatFighter[] fighters Matching combatants within range
function MewCombatApi.unitsInRadius(x, y, radius) end

---Read the live combat animation speed multiplier.
---@return number speed Current animation speed multiplier
function MewCombatApi.combatSpeed() end

---Set the live combat animation speed multiplier (clamped to `0.1..16.0`).
---@param mult number Target animation speed multiplier (`0.1`..`16.0`)
---@return boolean ok True when applied
function MewCombatApi.setCombatSpeed(mult) end

---@class MewVsApi
local MewVsApi = {}

---Return the display name of the combatant currently taking their turn as observed by VS turn hooks.
---@return string actorName Active turn-taker name
function MewVsApi.activeTurnTaker() end

---Return true when the current active turn-taker is a player-controlled cat.
---@return boolean isPlayer True if active unit is player-controlled
function MewVsApi.activeIsPlayer() end

---Return diagnostic invocation counters for VS lifecycle and turn-action hooks (`beginTurn`, `endTurn`, `ability`, `enqueueAction`, `canceled`).
---@return MewVsHookCounts counts VS hook counters
function MewVsApi.counts() end

---Silently remove non-static units from the battle board (`TacticsObjectSafeDestroy` + `ComponentDestroy`) after arming `permanent_prevent_loss`.
---@param preserveVsCats? boolean Default false
---@return integer removedCount
function MewVsApi.clearArena(preserveVsCats) end

---Clear default arena units, optionally apply a symmetric arena layout (`"open_pit"`, `"four_pillars"`, `"twin_bridges"`), and spawn P1 (`faction=1`) and P2 (`faction=2`) retired-cat squads onto mirrored tiles.
---@param p1Ids integer[]|table Array of P1 save cat IDs, or a structured match config table `{ p1Ids, p2Ids, mode?, arena? }`
---@param p2Ids? integer[] Array of P2 save cat IDs (omitted when `p1Ids` is a match config table)
---@param mode? "hotseat"|"online_host"|"online_client"|"tournament_ai"|string Match mode string (default `"hotseat"`)
---@param arenaName? string Optional symmetric arena preset ID
---@return boolean ok True when match launch succeeded
---@return integer? spawnedTotal Total cats spawned across both squads
function MewVsApi.startMatch(p1Ids, p2Ids, mode, arenaName) end

---List available symmetric VS arena preset IDs (`"open_pit"`, `"four_pillars"`, `"twin_bridges"`, `"default"`, plus custom `arenas/*.lvl`).
---@return string[] presetIds Sorted list of preset IDs
function MewVsApi.listArenas() end

---Select the active symmetric VS arena preset by ID.
---@param presetName string Preset ID (for example `"open_pit"`, `"four_pillars"`, `"twin_bridges"`)
---@return boolean ok True when preset exists and was selected
function MewVsApi.setArena(presetName) end

---Return the currently active symmetric VS arena preset ID.
---@return string presetId
function MewVsApi.getArena() end

---Apply a symmetric VS arena cover/obstacle layout to the active battle board.
---@param presetName? string Defaults to `mew.vs.getArena()`
---@return MewArenaLayoutResult|table result
function MewVsApi.applyArena(presetName) end

---Reload built-in and disk (`arenas/arenas.json` + `arenas/*.lvl`) VS arena presets.
---@return integer presetCount
function MewVsApi.reloadArenas() end

---Re-run the most recent VS arena matchup cleanly.
---@return boolean ok
function MewVsApi.rematch() end

---Reset active VS arena match tracking and locks.
function MewVsApi.reset() end

---Return structured state of the current VS arena match.
---@return MewVsMatchState
function MewVsApi.state() end

---Return true when an active VS match has ended after KO (`winnerTeam ~= 0`) and `TurnControl` turn scheduling is frozen.
---@return boolean isFrozen
function MewVsApi.isFrozen() end

---Return true when standalone `clearArena()` left zero combatants on the board and `TurnControl` is parked idle.
---@return boolean isClearedIdle
function MewVsApi.isClearedIdle() end

---Alias for `mew.vs.clearArena(preserveVsCats)`.
---@param preserveVsCats? boolean Default false
---@return integer removedCount
function MewVsApi.clear(preserveVsCats) end

---Enable or disable human `PlayerBrain` attachment on P2 (`faction=2`) spawned cats.
---@param enabled boolean True to attach human `PlayerBrain` to P2 cats
function MewVsApi.setHumanP2(enabled) end

---Enable or disable AI `GenericBrain` attachment on both squads (for 4v4 Spectator Tournaments).
---@param enabled boolean True to control both teams with AI
function MewVsApi.setTournamentAi(enabled) end

---Enable or disable automatic clean battle completion when one VS team reaches 0 alive cats.
---@param enabled boolean True to auto-exit combat upon KO victory
function MewVsApi.setAutoEnd(enabled) end

---Signal clean battle completion (`Level->signal_win = 1`) without corrupting campaign state.
---@return boolean ok True when victory signal was set
function MewVsApi.triggerWin() end

---Spawn a session-cloned cat directly from a transferred raw LZ4 v19 hex blob.
---@param blobHex string Uppercase hex of raw LZ4 v19 `CatData` blob (or full `MTMC` frame)
---@param name string Display name for the spawned cat clone
---@param tileX integer Destination tile X coordinate
---@param tileY integer Destination tile Y coordinate
---@param faction? integer Combat faction ID (`1`=P1, `2`=P2; default `1`)
---@param faceX? integer Initial facing X delta (default `1` for P1, `-1` for P2)
---@param faceY? integer Initial facing Y delta (default `0`)
---@return MewImmediateSpawnResult|boolean result Spawn result table with `ok` and `ptr`
function MewVsApi.spawnFromBlob(blobHex, name, tileX, tileY, faction, faceX, faceY) end

---Rebuild the live `PlayerBrain` combat ability button bar for `charOrHex`.
---@param charOrHex string Character name or `"0x..."` hex pointer
---@return boolean ok True when the ability UI refreshed
function MewVsApi.refreshAbilityUi(charOrHex) end

---Resolve an attached `Ability*` hex pointer on `charOrHex` by GON name.
---@param charOrHex string Character name or `"0x..."` hex pointer
---@param gonName string Ability GON identifier
---@return string|nil abilityHexPtr Hex pointer to matching `Ability*`, or `nil`
function MewVsApi.findAbility(charOrHex, gonName) end

---Toggle `Level->permanent_prevent_loss` on the active battle board.
---@param enabled boolean True to prevent campaign game-over triggers during VS cleanup
---@return boolean ok True when flag was updated
function MewVsApi.setPreventLoss(enabled) end

---@class MewCatsApi
local MewCatsApi = {}

---Return the resolved filesystem path to the active Mewgenics SQLite `.sav` file, or `nil` if no save is detected.
---@return string|nil path Absolute path to the `.sav` file
function MewCatsApi.savePath() end

---Return the total number of cat records stored in the active SQLite `.sav` database.
---@return integer count Total cats in save file
function MewCatsApi.count() end

---Read and decompress all cats from the active SQLite `.sav` file (read-only; never mutates the save).
---@return MewSaveCat[] cats Array of all save cats
function MewCatsApi.list() end

---Return all living, retired, non-donated, non-trashed cats eligible for VS, Tournament, and Prestige Gauntlet squads.
---@return MewSaveCat[] retiredCats Eligible retired cats
function MewCatsApi.retired() end

---Look up a single save cat by its SQLite numeric `id`, returning `nil` if absent.
---@param id integer SQLite `cats.key` save ID
---@return MewSaveCat|nil cat Matching cat record or `nil`
function MewCatsApi.get(id) end

---Find the first save cat matching `name` exactly, returning `nil` if not found.
---@param name string Exact cat display name
---@return MewSaveCat|nil cat Matching cat record or `nil`
function MewCatsApi.byName(name) end

---Read a cat's raw LZ4 v19 `CatData` blob from the local SQLite `.sav` and return it as uppercase hex (`nil` if not found).
---@param catId integer SQLite `cats.key` save ID
---@return string|nil blobHex Uppercase hex LZ4 v19 cat blob or `nil`
function MewCatsApi.rawBlobHex(catId) end

---@class MewLiveCatsApi
local MewLiveCatsApi = {}

---Read all cats currently loaded in live game memory (`CatDB`), including base, bonus, injury, and total stats.
---@return MewLiveCat[] liveCats Array of in-memory cat snapshots
function MewLiveCatsApi.list() end

---Safely apply a capped (`delta` in `{-1, +1}`) breeding-inheritable Prestige base-stat boost (clamped `[1..20]`) to a living retired cat strictly while in the `"House"` scene. Automatically backs up the active `.sav` into `mod_storage/backups/` before mutating memory and aborts if backup fails.
---@param catId integer SQLite / CatData save ID of the living retired cat
---@param statNameOrIndex "str"|"dex"|"con"|"int"|"spd"|"cha"|"lck"|integer Stat name or 0-based index (`0..6`)
---@param delta? integer Default `1` (`-1` or `1`)
---@return boolean ok, string message, string backupPath
function MewLiveCatsApi.applyPrestigeBoost(catId, statNameOrIndex, delta) end

---Safely heal one negative injury stat penalty (resetting it to `0`) on a living retired cat strictly while in the `"House"` scene after automatic `.sav` backup.
---@param catId integer SQLite / CatData save ID of the living retired cat
---@param statNameOrIndex "str"|"dex"|"con"|"int"|"spd"|"cha"|"lck"|integer Stat name or 0-based index (`0..6`)
---@return boolean ok, string message, string backupPath
function MewLiveCatsApi.clearInjuryStat(catId, statNameOrIndex) end

---@class MewRngApi
local MewRngApi = {}

---Read the 4 64-bit state words (`s0..s3`) of the active combat xoshiro256 RNG as 16-char uppercase hex strings, or `nil` if unavailable.
---@return string[]|nil words 4-element array of 16-char hex strings, or `nil`
function MewRngApi.get() end

---Overwrite the 4 64-bit state words of the combat xoshiro256 RNG to synchronize deterministic multiplayer rolls.
---@param h0 string 64-bit hex word 0
---@param h1 string 64-bit hex word 1
---@param h2 string 64-bit hex word 2
---@param h3 string 64-bit hex word 3
---@return boolean ok True when all 4 hex words parsed and wrote cleanly
function MewRngApi.set(h0, h1, h2, h3) end

---Compute a 16-character uppercase FNV-1a hex hash of the current combat RNG state for drift comparison.
---@return string hexHash 16-char uppercase hex RNG digest
function MewRngApi.hash() end

---Enable or disable automatic combat RNG snapshot/restore around non-gameplay dynamic tooltip evaluations.
---@param enabled boolean True to isolate speculative RNG reads
function MewRngApi.setIsolation(enabled) end

---Return true when tooltip RNG isolation is currently enabled.
---@return boolean enabled Isolation state
function MewRngApi.getIsolation() end

---Return the total number of times tooltip RNG isolation rolled back a speculative state mutation.
---@return integer count Cumulative RNG restore count
function MewRngApi.restoredCount() end

---@class MewSyncApi
local MewSyncApi = {}

---Compute a deterministic pointer-free FNV-1a board hash across all live real combatants (sorted by identity, HP, tile, facing).
---@return string hexHash 16-char uppercase FNV-1a hex digest
---@return integer combatantCount Number of combatants included in the hash
function MewSyncApi.boardHash() end

---Enable or disable aim-preview RNG isolation so mouse hover previews cannot advance combat RNG during multiplayer matches.
---@param enabled boolean True to guard aim previews
function MewSyncApi.setAimIsolation(enabled) end

---Return true when aim-preview RNG isolation is currently enabled.
---@return boolean enabled Aim isolation state
function MewSyncApi.getAimIsolation() end

---Return the total number of times the aim-preview guard restored mutated RNG state.
---@return integer count Cumulative aim-guard restore count
function MewSyncApi.aimRestoredCount() end

---Lock or unlock local player input for a specific combatant (used in Co-op and Online VS to prevent acting on remote-owned cats).
---@param nameOrPtr string Character name or `"0x..."` hex pointer
---@param locked boolean True to block local actions on this unit
function MewSyncApi.setControlLock(nameOrPtr, locked) end

---Return true when local player control is currently locked for `nameOrPtr`.
---@param nameOrPtr string Character name or `"0x..."` hex pointer
---@return boolean locked Control lock state
function MewSyncApi.isControlLocked(nameOrPtr) end

---Clear all per-unit combat control locks and pending injected action queues.
function MewSyncApi.resetLocks() end

---Globally lock or unlock local `PlayerBrain` / `CombatMenu` turn input (`SyncEngine.LocalTurnLocked`).
---@param locked boolean True to lock local turn input globally
---@return boolean isLocked Updated global turn-lock state
function MewSyncApi.setTurnLock(locked) end

---Return true when local `PlayerBrain` / `CombatMenu` turn input is globally locked.
---@return boolean isLocked Current global turn-lock state
function MewSyncApi.getTurnLock() end

---Queue a low-level `TurnAction` for `nameOrPtr` to execute on its next turn action poll. Prefer `mew.sync.injectPortableAction` for cross-machine multiplayer sync.
---@param nameOrPtr string Target character name or `"0x..."` hex pointer
---@param kind integer `TurnAction` kind (`2`=Ability/Move, `3`=EndTurn)
---@param tileX? integer Target tile X coordinate (default `0`)
---@param tileY? integer Target tile Y coordinate (default `0`)
---@param orientX? integer Orientation X delta (default `0`)
---@param orientY? integer Orientation Y delta (default `0`)
---@param abilityPtrOrGonName? string Ability `"0x..."` hex pointer or GON name
---@param noCost? boolean Waive mana/move cost when true (default `false`)
---@return boolean queued Always `true` once queued for the target actor
function MewSyncApi.injectAction(nameOrPtr, kind, tileX, tileY, orientX, orientY, abilityPtrOrGonName, noCost) end

---Inject a pointer-free `MTMA` v1 hex packet or `MewPortableAction` table as a full `TurnAction` (`Move`, `BasicAttack`, `Spell`, `Item`, `EndTurn`) resolved safely on the live actor.
---@param hexOrAction string|MewPortableAction Encoded `MTMA` hex packet or structured action table
---@param actorNameOrHex? string Optional target character name or `"0x..."` pointer
---@return boolean ok True when the action was queued onto the live actor
---@return string? detail Diagnostic detail or error reason
function MewSyncApi.injectPortableAction(hexOrAction, actorNameOrHex) end

---Encode a pointer-free `MTMA` v1 multiplayer turn action with CRC32 integrity check.
---@param action MewPortableAction Action fields to serialize
---@return string hexPacket Uppercase `MTMA` v1 hex packet
function MewSyncApi.encodeAction(action) end

---Decode and CRC32-verify a pointer-free `MTMA` v1 multiplayer turn action (`nil` if invalid).
---@param hexPacket string Uppercase `MTMA` v1 hex packet
---@return MewPortableAction|nil action Decoded action table, or `nil` on CRC/format failure
function MewSyncApi.decodeAction(hexPacket) end

---Capture a deterministic snapshot of all live combatants plus the 8-word combat RNG state.
---@param turnNumber? integer Turn number metadata to embed (default `0`)
---@return MewBoardSnapshot snapshot Captured board and RNG snapshot
function MewSyncApi.captureSnapshot(turnNumber) end

---Encode a live or captured `MewBoardSnapshot` into an `MTMB` v1 + CRC32 uppercase hex packet.
---@param turnOrSnapshot? integer|MewBoardSnapshot Turn number to capture live, or an existing `MewBoardSnapshot` table
---@return string snapshotHex Uppercase `MTMB` v1 hex packet
function MewSyncApi.encodeSnapshot(turnOrSnapshot) end

---Decode and CRC32-verify an `MTMB` v1 hex board snapshot (`nil` if invalid).
---@param snapshotHex string Uppercase `MTMB` v1 hex packet
---@return MewBoardSnapshot|nil snapshot Decoded board snapshot, or `nil` if invalid
function MewSyncApi.decodeSnapshot(snapshotHex) end

---Compare local live board & RNG state against an `MTMB` v1 host snapshot hex packet.
---@param hostSnapshotHex string Authoritative host `MTMB` v1 hex snapshot
---@return MewBoardDiff|nil diff Structured drift report
function MewSyncApi.diffSnapshot(hostSnapshotHex) end

---Heal local combat RNG state, unit HP/MaxHP/Shield/Dead, tiles, and facings on the main thread from an authoritative host `MTMB` v1 snapshot.
---@param hostSnapshotHex string Authoritative host `MTMB` v1 hex snapshot
---@return MewBoardCorrectionResult result Reconciliation and convergence report
function MewSyncApi.applyHostSnapshot(hostSnapshotHex) end

---Inject controlled local HP/tile/RNG drift on `actorNameOrHex` for automated `BoardSync` convergence tests.
---@param actorNameOrHex string Target character name or `"0x..."` hex pointer
---@param hpDelta integer Signed HP delta to apply (for example `-5`)
---@param tileDx integer Horizontal tile offset to shift
---@param perturbRng boolean True to perturb the combat RNG state
---@return boolean ok True when test drift was applied
function MewSyncApi.testInjectDrift(actorNameOrHex, hpDelta, tileDx, perturbRng) end

---Apply deterministic non-speculative physical damage (`CharacterReceiveDamage` with `cant_miss`) for automated live soak verification.
---@param attackerNameOrHex string Attacker character name or `"0x..."` hex pointer
---@param targetNameOrHex string Target character name or `"0x..."` hex pointer
---@param damage integer Exact physical damage amount
---@return boolean ok True when damage call executed
function MewSyncApi.applyTestDamage(attackerNameOrHex, targetNameOrHex, damage) end

---@class MewSteamP2pApi
local MewSteamP2pApi = {}

---Return true when `steam_api64.dll` networking interfaces are active (transparent TCP fallback available otherwise).
---@return boolean available True when Steamworks P2P is loaded
function MewSteamP2pApi.available() end

---Return a human-readable diagnostic summary of the current Steam P2P / TCP fallback session.
---@return string summary Status text
function MewSteamP2pApi.status() end

---Return the local player's 64-bit SteamID formatted as `"0x..."` (or a zeroed hex ID when Steam is unavailable).
---@return string steamId64 Hex SteamID64
function MewSteamP2pApi.localSteamId() end

---Return the active P2P lobby invite code (`MTM-S-...` or `MTM-T-...`), or `""` when not in a lobby.
---@return string inviteCode Active invite code
function MewSteamP2pApi.lobbyCode() end

---Create a Steam P2P lobby (automatically falling back to a local TCP host on `fallbackPort` when Steam networking is unavailable).
---@param maxMembers? integer Maximum players allowed (default `2`)
---@param fallbackPort? integer TCP fallback port if Steam is unavailable (default `19450`)
---@return boolean ok True when lobby creation succeeded
---@return string inviteCode Shareable `MTM-S-...` or `MTM-T-...` invite code
function MewSteamP2pApi.createLobby(maxMembers, fallbackPort) end

---Join a Steam P2P lobby or TCP fallback host using an invite code generated by `createLobby`.
---@param code string Invite code (`MTM-S-<SteamID64Hex>` or `MTM-T-<host:port>`)
---@param fallbackHost? string Optional TCP host override (default `"127.0.0.1"`)
---@param fallbackPort? integer Optional TCP port override (default `19450`)
---@return boolean ok True when connection initiated cleanly
function MewSteamP2pApi.joinLobby(code, fallbackHost, fallbackPort) end

---Send a UTF-8 text or hex-encoded binary packet to connected P2P peers on `channel`.
---@param textOrHex string UTF-8 payload, or uppercase hex string when `isHex` is `true`
---@param channel? integer Steam networking channel (default `0`)
---@param isHex? boolean Interpret `textOrHex` as hex bytes when true (default `false`)
---@return boolean ok True when queued for transmission
function MewSteamP2pApi.send(textOrHex, channel, isHex) end

---Poll and drain incoming P2P packets queued on `channel`, returning each packet as `{ senderSteamId, senderEndpoint, channel, size, payload, rawHex }`.
---@param channel? integer Steam networking channel to poll (default `0`)
---@return table[] packets Received packets since the last poll
function MewSteamP2pApi.poll(channel) end

---Disconnect the active Steam P2P lobby or TCP fallback session cleanly.
function MewSteamP2pApi.disconnect() end

---@class MewMatchmakerApi
local MewMatchmakerApi = {}

---Set the active HTTP(S) / WS(S) matchmaker & relay server origin (for example, `"https://mp.mewvoice.com"` or `"http://127.0.0.1:19480"`).
---@param url string Matchmaker server base URL
function MewMatchmakerApi.setServer(url) end

---Return the currently configured matchmaker & relay server HTTP(S) base URL.
---@return string serverUrl
function MewMatchmakerApi.getServer() end

---Query `GET /api/health` on the matchmaker server and return raw JSON.
---@param url? string Optional one-shot server URL override
---@return string healthJson
function MewMatchmakerApi.health(url) end

---Start asynchronous Quick Match (`POST /api/matchmake` + poll + automatic WebSocket relay upgrade).
---@param mode? string Default `"vs_1v1"` (`"vs_1v1"`, `"vs_2v2"`, `"tournament_4v4"`, `"coop_2p"`, `"coop_4p"`, `"raid_coop"`, `"raid_boss"`)
---@param arena? string Default `"open_pit"`
---@param playerName? string Default `"Player"`
---@param url? string Optional server URL override
---@param protocol? string Default `"modthemew"`
---@return boolean started
function MewMatchmakerApi.quickMatch(mode, arena, playerName, url, protocol) end

---Create a 4-character Room Code (`POST /api/rooms`) and connect as Seat 1 (Host) over WebSocket.
---@param mode? string Default `"vs_1v1"`
---@param arena? string Default `"open_pit"`
---@param playerName? string Default `"Host"`
---@param maxPlayers? integer Default 2 (2..4)
---@param isPublic? boolean Default true
---@param url? string Optional server URL override
---@param protocol? string Default `"modthemew"`
---@param allowSpectators? boolean Default true (allows up to 16 read-only spectators)
---@return string roomCode 4-character Room Code (or `""` on failure)
function MewMatchmakerApi.createRoom(mode, arena, playerName, maxPlayers, isPublic, url, protocol, allowSpectators) end

---Join an existing 4-character Room Code (`POST /api/rooms/<CODE>/join`) and connect over WebSocket.
---@param roomCode string 4-character Room Code (excluding `0/O/1/I`)
---@param playerName? string Default `"Player"`
---@param url? string Optional server URL override
---@param protocol? string Default `"modthemew"`
---@return boolean connected
function MewMatchmakerApi.joinRoom(roomCode, playerName, url, protocol) end

---Connect to an existing 4-character Room Code as a read-only spectator (`POST /api/rooms/<CODE>/spectate`, `role=spectator`, `seat=0`).
---@param roomCode string 4-character Room Code
---@param spectatorName? string Default `"Spectator"`
---@param url? string Optional server URL override
---@param protocol? string Default `"modthemew"`
---@return boolean connected
function MewMatchmakerApi.spectateRoom(roomCode, spectatorName, url, protocol) end

---Close a hosted room (`POST /api/rooms/<CODE>/leave`) using the active or supplied `hostToken`.
---@param roomCode? string Defaults to currently active room code
---@param url? string Optional server URL override
---@param hostToken? string Defaults to active host token stored from `createRoom`
---@return boolean closed
function MewMatchmakerApi.leaveRoom(roomCode, url, hostToken) end

---Return true when currently connected to a relay room as a read-only spectator.
---@return boolean
function MewMatchmakerApi.isSpectator() end

---Return the latest spectator count reported by the active relay room.
---@return integer
function MewMatchmakerApi.spectatorCount() end

---Query `GET /api/lobbies` filtered by optional `mode` and `protocol`, returning raw JSON (`{"lobbies":[...]}`).
---@param mode? string Optional mode filter (for example `"vs_1v1"`, `"coop_2p"`)
---@param url? string Optional one-shot server URL override
---@param protocol? string Protocol filter (default `"modthemew"`)
---@return string lobbiesJson Raw JSON response body
function MewMatchmakerApi.lobbies(mode, url, protocol) end

---Cancel an active Quick Match queue ticket (`POST /api/queue/cancel`).
---@return boolean canceled True when the active ticket was canceled
function MewMatchmakerApi.cancelQueue() end

---Disconnect any active matchmaking queue or WebSocket relay room cleanly.
function MewMatchmakerApi.disconnect() end

---Return current `MatchmakerClient` state as JSON (`isConnected`, `isQueuing`, `hasRemotePeer`, `localSeat`, `roomCode`, `peers`, etc.).
---@return string statusJson Serialized client state JSON
function MewMatchmakerApi.status() end

---Send a UTF-8 JSON/text relay frame over the active WebSocket room (`toSeat = 0` broadcasts, `1..4` unicasts).
---@param msgType string Application message type
---@param jsonPayload string UTF-8 JSON or text payload
---@param toSeat? integer Recipient seat (`0`=broadcast, `1..4`=unicast; default `0`)
---@return boolean sent True when frame was sent
function MewMatchmakerApi.sendJson(msgType, jsonPayload, toSeat) end

---Send a binary relay frame (base64-encoded payload) over the active WebSocket room (`<= 256 KB`).
---@param msgType string Application message type
---@param base64Payload string Base64-encoded binary payload (or raw UTF-8 fallback)
---@param toSeat? integer Recipient seat (`0`=broadcast, `1..4`=unicast; default `0`)
---@return boolean sent True when frame was sent
function MewMatchmakerApi.sendBinary(msgType, base64Payload, toSeat) end

---@class MewRaidsApi
local MewRaidsApi = {}

---Create a Shared-HP Raid Event (`POST /api/raids`). Accepts a Lua table or raw JSON string.
---@param options table|string Raid creation payload `{ name, bossId?, maxHp?, hostName?, isPublic?, protocol? }`
---@param url? string Optional server URL override
---@return table|nil parsed, string rawJson
function MewRaidsApi.create(options, url) end

---List public Shared-HP Raid Events (`GET /api/raids`).
---@param url? string Optional server URL override
---@param protocol? string Default `"modthemew"`
---@return table|nil parsed, string rawJson
function MewRaidsApi.list(url, protocol) end

---Fetch a Shared-HP Raid Event snapshot, participants leaderboard, and feed (`GET /api/raids/<CODE>`).
---@param raidCode string 4-character Raid Code
---@param url? string Optional server URL override
---@return table|nil parsed, string rawJson
function MewRaidsApi.get(raidCode, url) end

---Join a Shared-HP Raid Event (`POST /api/raids/<CODE>/join`).
---@param raidCode string 4-character Raid Code
---@param payload table|string `{ playerName, squadName?, cats? }`
---@param url? string Optional server URL override
---@return table|nil parsed, string rawJson
function MewRaidsApi.join(raidCode, payload, url) end

---Report boss damage or trigger a squad buff/curse (`POST /api/raids/<CODE>/damage`).
---@param raidCode string 4-character Raid Code
---@param payload table|string `{ playerName, squadName?, damage, buffId?, catName?, note? }`
---@param url? string Optional server URL override
---@return table|nil parsed, string rawJson
function MewRaidsApi.reportDamage(raidCode, payload, url) end

---Close a Shared-HP Raid Event (`POST /api/raids/<CODE>/close`) with the organizer's `hostToken`.
---@param raidCode string 4-character Raid Code
---@param hostToken string Host token returned by `create`
---@param url? string Optional server URL override
---@return table|nil parsed, string rawJson
function MewRaidsApi.close(raidCode, hostToken, url) end

---@class MewTournamentsApi
local MewTournamentsApi = {}

---Create an Online Tournament Bracket (`POST /api/tournaments`).
---@param options table|string `{ name, ruleset?, maxEntrants?, teamSize?, arenaRotation?, hostName?, isPublic?, protocol?, meta? }`
---@param url? string Optional server URL override
---@return table|nil parsed, string rawJson
function MewTournamentsApi.create(options, url) end

---List public Online Tournaments (`GET /api/tournaments`).
---@param url? string Optional server URL override
---@param protocol? string Default `"modthemew"`
---@return table|nil parsed, string rawJson
function MewTournamentsApi.list(url, protocol) end

---Fetch an Online Tournament bracket, entrants, matches, and champion (`GET /api/tournaments/<CODE>`).
---@param tournamentCode string 4-character Tournament Code
---@param url? string Optional server URL override
---@return table|nil parsed, string rawJson
function MewTournamentsApi.get(tournamentCode, url) end

---Register an entrant in an open Online Tournament (`POST /api/tournaments/<CODE>/join`).
---@param tournamentCode string 4-character Tournament Code
---@param payload table|string `{ playerName, squadName?, cats? }`
---@param url? string Optional server URL override
---@return table|nil parsed, string rawJson
function MewTournamentsApi.join(tournamentCode, payload, url) end

---Seed and start an Online Tournament bracket (`POST /api/tournaments/<CODE>/start`) with organizer `hostToken`.
---@param tournamentCode string 4-character Tournament Code
---@param hostToken string Host token returned by `create`
---@param url? string Optional server URL override
---@return table|nil parsed, string rawJson
function MewTournamentsApi.start(tournamentCode, hostToken, url) end

---Allocate a spectator-enabled relay room for a scheduled tournament match (`POST /api/tournaments/<CODE>/match/<ID>/room`).
---@param tournamentCode string 4-character Tournament Code
---@param matchId integer 1-based match ID
---@param hostToken string Host token returned by `create`
---@param url? string Optional server URL override
---@return table|nil parsed, string rawJson
function MewTournamentsApi.openMatchRoom(tournamentCode, matchId, hostToken, url) end

---Report a tournament match winner and advance the bracket (`POST /api/tournaments/<CODE>/match/<ID>/result`).
---@param tournamentCode string 4-character Tournament Code
---@param matchId integer 1-based match ID
---@param payload table|string `{ hostToken, winnerSeed, summary? }`
---@param url? string Optional server URL override
---@return table|nil parsed, string rawJson
function MewTournamentsApi.reportResult(tournamentCode, matchId, payload, url) end

---@class MewGauntletApi
local MewGauntletApi = {}

---Upload an autonomous retired-cat defender squad to the Prestige Gauntlet pool (`POST /api/gauntlet/defenders`). Returns `(parsedTable, rawJson)` including `defenderCode` and `ownerToken`.
---@param payload table|string `{ ownerName, squadName?, tier?, cats: table[], liveDefenseRoom? }`
---@param url? string Optional server URL override
---@return table|nil parsed, string rawJson
function MewGauntletApi.uploadDefender(payload, url) end

---List autonomous Prestige Gauntlet defenders ordered by ELO rating (`GET /api/gauntlet/defenders`).
---@param tier? "standard"|"veteran"|"prestige"|string Optional stat bracket filter
---@param url? string Optional server URL override
---@param protocol? string Default `"modthemew"`
---@return table|nil parsed, string rawJson
function MewGauntletApi.listDefenders(tier, url, protocol) end

---Fetch a single uploaded autonomous defender squad including LZ4 `blobHex` payloads (`GET /api/gauntlet/defenders/<CODE>`).
---@param defenderCode string 4-character Defender Code
---@param url? string Optional server URL override
---@return table|nil parsed, string rawJson
function MewGauntletApi.getDefender(defenderCode, url) end

---Remove an uploaded defender squad (`POST /api/gauntlet/defenders/<CODE>/remove`) using the `ownerToken` returned by `uploadDefender`.
---@param defenderCode string 4-character Defender Code
---@param ownerToken string Owner token returned by `uploadDefender`
---@param url? string Optional server URL override
---@return table|nil parsed, string rawJson
function MewGauntletApi.removeDefender(defenderCode, ownerToken, url) end

---Attach or clear an optional live 1v1 defense room code on an uploaded defender (`POST /api/gauntlet/defenders/<CODE>/live`).
---@param defenderCode string 4-character Defender Code
---@param ownerToken string Owner token returned by `uploadDefender`
---@param roomCode? string|nil 4-character relay Room Code to enable live 1v1 defense, or `nil`/`""` to revert to autonomous AI defense
---@param url? string Optional server URL override
---@return table|nil parsed, string rawJson
function MewGauntletApi.setLiveDefense(defenderCode, ownerToken, roomCode, url) end

---Start a 5-stage Elite Four + Champion Prestige Gauntlet run (`POST /api/gauntlet/runs`).
---@param options table|string `{ challengerName, tier?, stageCount?, excludeDefenderCode?, ownerToken? }`
---@param url? string Optional server URL override
---@return table|nil parsed, string rawJson
function MewGauntletApi.startRun(options, url) end

---Fetch the current state and stages of a Prestige Gauntlet run (`GET /api/gauntlet/runs/<RUN_ID>`).
---@param runId string Gauntlet run UUID
---@param url? string Optional server URL override
---@return table|nil parsed, string rawJson
function MewGauntletApi.getRun(runId, url) end

---Report a Gauntlet stage win or loss (`POST /api/gauntlet/runs/<RUN_ID>/stage`), advancing the ladder and updating autonomous defender W/L & ELO.
---@param runId string Gauntlet run UUID
---@param payload table|string `{ stage: integer, won: boolean }`
---@param url? string Optional server URL override
---@return table|nil parsed, string rawJson
function MewGauntletApi.reportStage(runId, payload, url) end

---@class MewNetApi
---@field p2p MewSteamP2pApi Dynamic Steam P2P (`steam_api64.dll`) lobby & packet transport with TCP fallback
---@field matchmaker MewMatchmakerApi Zero-port-forwarding HTTP + WebSocket Internet Matchmaker, Read-Only Spectator & Relay client
---@field raids MewRaidsApi Shared-HP Raid Events HTTP API client (`/api/raids*`)
---@field tournaments MewTournamentsApi Online Tournament Brackets HTTP API client (`/api/tournaments*`)
---@field gauntlet MewGauntletApi Retired-Cat Prestige Gauntlet & Autonomous Defender Pool HTTP API client (`/api/gauntlet/*`)
local MewNetApi = {}

---Start listening as a framed TCP host on `port` for direct LAN or tunneled multiplayer sessions.
---@param port integer Local TCP port to bind
---@return boolean ok True when the listener started
function MewNetApi.host(port) end

---Connect as a framed TCP client to `host:port`.
---@param host string Remote IPv4/IPv6 address or hostname
---@param port integer Remote TCP port
---@return boolean ok True when connection succeeded
function MewNetApi.connect(host, port) end

---Send a framed UTF-8 application message (`msgType`, `payload`). Automatically routes over the active WebSocket relay room when `mew.net.matchmaker` is connected, otherwise over TCP.
---@param msgType string Application message type (for example `"VS_HELLO"`, `"VS_ACTION"`)
---@param payload string UTF-8 message payload
---@return boolean ok True when message was sent
function MewNetApi.send(msgType, payload) end

---Send a binary (hex) or UTF-8 payload with typed length-prefixed framing (`<= 256 KB`).
---@param msgType string Application message type
---@param hexOrText string Hex-encoded bytes (default) or UTF-8 string
---@param isHex? boolean Interpret `hexOrText` as hex bytes when true (default `true`)
---@return boolean ok True when message was sent
function MewNetApi.sendTyped(msgType, hexOrText, isHex) end

---Send a session-cloned LZ4 v19 cat blob (`MTMC` v1 + CRC32) by local `catId` or explicit `(saveId, catName, blobHex)`.
---@overload fun(catId: integer): boolean
---@param saveId integer|string Save cat ID (reads from local `.sav` when called with 1 argument)
---@param catName? string Cat display name when sending an explicit hex blob
---@param blobHex? string Raw LZ4 v19 cat blob hex string
---@return boolean ok True when the `MTMC` frame was sent
function MewNetApi.sendCatBlob(saveId, catName, blobHex) end

---Decode and CRC32-verify an `MTMC` v1 cat-blob payload from hex.
---@param hexPayload string Uppercase or `0x`-prefixed `MTMC` hex frame
---@return MewParsedCatBlob|nil parsed Decoded cat blob metadata and inner `blobHex`, or `nil` if invalid
function MewNetApi.parseCatBlob(hexPayload) end

---Drain queued network lifecycle and message events onto the EventBus (`net.connected`, `net.disconnected`, `net.message`) and return the count processed.
---@return integer eventsProcessed Number of network events dispatched
function MewNetApi.poll() end

---Close any active TCP host listener or client connection cleanly.
function MewNetApi.disconnect() end

---Return a human-readable summary of the active TCP / relay transport state.
---@return string summary Connection status string
function MewNetApi.status() end

---Return the current transport role (`"idle"`, `"listening_host"`, `"connected_host"`, or `"client"`).
---@return "idle"|"listening_host"|"connected_host"|"client"|string role Current transport role
function MewNetApi.role() end

---Return true when connected to a remote peer over TCP or an active WebSocket matchmaker room.
---@return boolean connected Active connection flag
function MewNetApi.isConnected() end

---@class MewSharedApiRegistry
local MewSharedApiRegistry = {}

---Register a shared cross-mod Lua API table under `name` so dependent mods can retrieve it via `mew.api.get(name)`.
---@param name string Unique shared API identifier (for example `"vs_roster"`, `"coop_campaign"`)
---@param tbl table Lua table of exported functions and state
---@return boolean ok True when registered successfully
function MewSharedApiRegistry.register(name, tbl) end

---Retrieve a shared Lua API table registered by another mod, or `nil` if unavailable.
---@param name string Registered shared API identifier
---@return table|nil api Exported API table, or `nil` if not registered
function MewSharedApiRegistry.get(name) end

---Return a table mapping every registered shared API name to its owning mod ID.
---@return table<string, string> owners Map of `apiName -> ownerModId`
function MewSharedApiRegistry.list() end

---@class MewModsApi
local MewModsApi = {}

---Return metadata and load status for every discovered packaged folder mod and loose Lua script in `lua_mods/`.
---@return MewModInfo[] mods Array of discovered mod descriptors
function MewModsApi.list() end

---Return true when the mod with identifier `id` (case-insensitive) is currently loaded.
---@param id string Mod ID from `mod.json`
---@return boolean loaded True if loaded cleanly
function MewModsApi.isLoaded(id) end

---Return count of loaded native C/C++/C# plugins in `<boot_dir>\plugins\*.dll`.
---@return integer count Number of active native plugins
function MewModsApi.plugins() end

---Schedule a safe main-thread teardown and hot-reload of all Lua mods.
function MewModsApi.reload() end

---@class MewFlashUiBridgeApi
local MewFlashUiBridgeApi = {}

---Return true when `Pseudonym-Tim/mewgenics-ui-api` (`mew_ui_api.dll`) is loaded in the process.
---@return boolean available True when `mew_ui_api.dll` is present
function MewFlashUiBridgeApi.available() end

---Return a human-readable diagnostic status string for the `mew_ui_api.dll` bridge.
---@return string summary Bridge status summary
function MewFlashUiBridgeApi.status() end

---Bind the optional `mew_ui_api.dll` bridge to the named Flash/SWF scene.
---@param sceneName string Target scene identifier
---@return boolean ok True when scene binding succeeded
function MewFlashUiBridgeApi.bindScene(sceneName) end

---Write a diagnostic log message through the `mew_ui_api.dll` logging sink.
---@param message string Log message text
---@return boolean ok True when forwarded to `mew_ui_api.dll`
function MewFlashUiBridgeApi.log(message) end

---Set text on a Flash/SWF display element path managed by `mew_ui_api.dll`.
---@param elementPath string Dot-delimited Flash element path
---@param text string New display text
---@return boolean ok True when element text was updated
function MewFlashUiBridgeApi.setText(elementPath, text) end

---Show or hide a Flash/SWF display element path managed by `mew_ui_api.dll`.
---@param elementPath string Dot-delimited Flash element path
---@param visible boolean True to show, false to hide
---@return boolean ok True when visibility was updated
function MewFlashUiBridgeApi.setVisible(elementPath, visible) end

---@class MewUiApi
---@field mewui MewFlashUiBridgeApi Optional zero-crash runtime bridge to `mewgenics-ui-api` Flash/SWF widgets
local MewUiApi = {}

---Show the native Win32 F8 ModTheMew Console & Status HUD window.
function MewUiApi.show() end

---Hide the native Win32 F8 ModTheMew Console & Status HUD window.
function MewUiApi.hide() end

---Toggle visibility of the native Win32 F8 ModTheMew Console & Status HUD window.
function MewUiApi.toggle() end

---Return true when the native Win32 F8 Console & Status HUD window is currently visible.
---@return boolean visible Current HUD visibility
function MewUiApi.isVisible() end

---Update the custom status text banner inside the F8 ModTheMew HUD window.
---@param text string Status banner text
function MewUiApi.setStatus(text) end

---Append a line directly to the F8 ModTheMew HUD log pane.
---@param line string Log line text
function MewUiApi.log(line) end

---Toggle the pop-out resizable Win32 Multi-Line Lua Script Editor window.
function MewUiApi.scriptToggle() end

---Show the pop-out Win32 Multi-Line Lua Script Editor window.
function MewUiApi.scriptShow() end

---Hide the pop-out Win32 Multi-Line Lua Script Editor window.
function MewUiApi.scriptHide() end

---Toggle the native Win32 Retired-Cat VS Draft & Match Lobby window (`F9`).
function MewUiApi.lobbyToggle() end

---Query or set visibility of the Win32 Retired-Cat VS Draft & Match Lobby window (`F9`).
---@param visible? boolean Optional boolean to show (`true`) or hide (`false`) the window
---@return boolean isVisible Current visibility state
function MewUiApi.lobbyVisible(visible) end

---Repopulate the Win32 VS Lobby retired-cat listbox from `CatDatabase`.
function MewUiApi.lobbyRefresh() end

---Update the status bar text inside the Win32 VS Lobby window.
---@param text string Status bar message text
function MewUiApi.lobbyStatus(text) end

---Set or clear the highlighted victory / matchmaking alert banner inside the Win32 VS Lobby (`0`=none, `1`=P1 win, `2`=P2 win, `3`=match alert).
---@param text string Banner text (pass `""` to clear)
---@param highlightKind? integer Banner highlight style (`0`..`3`; default `0`)
function MewUiApi.lobbySetBanner(text, highlightKind) end

---Set the 4-character Room Code displayed inside the Win32 VS Lobby.
---@param code string 4-character room code string
function MewUiApi.lobbySetRoomCode(code) end

---Return all currently tracked native Flash/SWF UI buttons in the active scene.
---@return MewUiButton[] buttons Live native UI buttons
function MewUiApi.buttons() end

---Arm an automated zero-mouse click on the first live native button matching `nameOrLabel`.
---@param nameOrLabel string Internal button role name or visible label text
---@return boolean armed Always `true` once click request is armed
function MewUiApi.clickButton(nameOrLabel) end

---Return all captured native crash, VEH, MessageBox, Lua evaluation, and mod loader errors recorded during this session.
---@return MewCapturedError[] errors Captured session errors
function MewUiApi.errors() end

---Enable or disable automatic dismissal of native Win32 modal error dialogs (useful during headless or automated test runs).
---@param enabled boolean True to auto-dismiss modal error dialogs
function MewUiApi.setAutoDismissDialogs(enabled) end

---Inject a native cloned Flash/SWF button with authentic hover tween and FMOD SFX into `"MainMenu"`, `"House"`, or `"PauseMenu"`.
---@param scene "MainMenu"|"House"|"PauseMenu"|string Target scene name where the button will be injected
---@param label string Visible button label
---@param onClick fun(buttonId: integer, label: string) Callback invoked on the main game thread when clicked
---@return integer buttonId Handle accepted by `mew.ui.removeButton`
function MewUiApi.addButton(scene, label, onClick) end

---Remove and hide a custom Lua SWF button created by `mew.ui.addButton`.
---@param buttonId integer Handle returned by `mew.ui.addButton`
---@return boolean removed True if button existed and was removed
function MewUiApi.removeButton(buttonId) end

---List all registered custom Lua SWF buttons.
---@return MewCustomButtonInfo[] buttons Active custom buttons
function MewUiApi.listButtons() end

---Display a non-blocking timed notification toast in the ModTheMew HUD/Lobby status banner and emit `ui.toast`.
---@param message string Toast notification text
---@param durationMs? integer Display duration in milliseconds (default `3500`)
---@param kind? integer Banner highlight kind (`0`..`3`, default `3`)
function MewUiApi.toast(message, durationMs, kind) end

---Return the currently active toast text (or `""`).
---@return string text Active toast text
function MewUiApi.activeToast() end

---Show a non-blocking Yes/No confirmation prompt and invoke `onYes` or `onNo` safely on the main game thread.
---@param title string Dialog title text
---@param message string Confirmation body prompt
---@param onYes? fun() Optional callback invoked if the user chooses Yes
---@param onNo? fun() Optional callback invoked if the user chooses No
---@return boolean shown True when prompt dialog was opened
function MewUiApi.confirm(title, message, onYes, onNo) end

---@class MewMenuApi
local MewMenuApi = {}

---Open the save-isolated zero-`-dev_mode` VS Battle Arena from Title Screen or House (suspending origin scene non-destructively).
---@param showLobby? boolean Default true
---@return boolean ok
function MewMenuApi.openVsArena(showLobby) end

---Exit the ModTheMew VS Battle Arena and resume the suspended origin scene (`"MainMenu"` or `"House"`) with zero campaign save mutation.
---@return boolean ok
function MewMenuApi.leaveVsArena() end

---Inspect the built-in native Title/Pause `"VERSUS / CO-OP"` menu hooks and active foreground scene state.
---@return MewMenuState
function MewMenuApi.state() end

---@class MewResolverApi
local MewResolverApi = {}

---Return the full self-healing `GameResolver` status map keyed by canonical target name (all 124+ engine symbols).
---@return table<string, MewResolvedTarget> targets Map of `targetKey -> MewResolvedTarget`
function MewResolverApi.status() end

---Look up resolution status and hex RVA for a single canonical target key or C++ symbol alias, returning `nil` if unknown.
---@param key string Canonical target key or C++ symbol alias
---@return MewResolvedTarget|nil target Resolved target entry, or `nil`
function MewResolverApi.get(key) end

---@class MewWorldApi
local MewWorldApi = {}

---Return the current campaign day counter (`-1` if the game director is not yet captured).
---@return integer day Current campaign day
function MewWorldApi.currentDay() end

---Return true when one or more combatant fighters are currently cached in an active battle encounter.
---@return boolean inCombat True while inside active combat
function MewWorldApi.isInCombat() end

---Return the hex memory address of the captured `MewDirector*` singleton, or `"nil"` if not yet observed.
---@return string ptr Hex address string or `"nil"`
function MewWorldApi.directorPtr() end

---Read a raw 32-bit signed integer at byte offset `offset` from the captured `MewDirector*` singleton (`0` if unreadable).
---@param offset integer Byte offset from `MewDirector*`
---@return integer value Read 32-bit integer value
function MewWorldApi.readInt(offset) end

---Return the current engine game-phase enum from live `MewDirector` state.
---@return integer phase Engine game phase enum
function MewWorldApi.gamePhase() end

---Return the current campaign chapter number.
---@return integer chapter Current chapter index
function MewWorldApi.chapterNum() end

---Return the active campaign chapter/map identifier string.
---@return string name Chapter or map identifier
function MewWorldApi.chapterName() end

---Return the active combat encounter type (`0`=none, `1`=battle, `2`=house boss, `3`=world event).
---@return integer combatType Encounter type enum
function MewWorldApi.combatType() end
---Read campaign event difficulty / bonus.
---@return integer
function MewWorldApi.difficulty() end
---Set campaign event difficulty / bonus.
---@param value integer New difficulty/bonus value
---@return boolean ok True when written
function MewWorldApi.setDifficulty(value) end
---Read current campaign act.
---@return integer
function MewWorldApi.act() end
---Return true when the current encounter is a House Boss fight.
---@return boolean
function MewWorldApi.isHouseBoss() end
---Return true when running a real production save.
---@return boolean
function MewWorldApi.isProductionSave() end
---Return milliseconds elapsed since ModTheMew initialized.
---@return number
function MewWorldApi.elapsedMs() end
---Return main-thread tick count observed since ModTheMew initialized.
---@return number
function MewWorldApi.frameCount() end

---@class MewHouseApi
local MewHouseApi = {}

---Return true when live House inventory is readable in memory.
---@return boolean
function MewHouseApi.isAvailable() end
---Read live House coin/gold balance.
---@return integer
function MewHouseApi.gold() end
---Set live House coin/gold balance and sync House HUD counter.
---@param value integer New coin balance
---@return boolean ok True when written
function MewHouseApi.setGold(value) end
---Add (or subtract) House coins and return the new balance.
---@param delta integer Signed coin adjustment (clamped at `>= 0`)
---@return integer newGold Updated House coin balance
function MewHouseApi.addGold(delta) end
---Read live House food count.
---@return integer food Current food count
function MewHouseApi.food() end
---Set live House food count and sync House HUD counter.
---@param value integer New food count
---@return boolean ok True when written
function MewHouseApi.setFood(value) end
---Add (or subtract) House food and return the new count.
---@param delta integer Signed food adjustment (clamped at `>= 0`)
---@return integer newFood Updated House food count
function MewHouseApi.addFood(delta) end
---Read blank collar count.
---@return integer collars Current blank collar count
function MewHouseApi.blankCollars() end
---Set blank collar count.
---@param value integer New blank collar count
---@return boolean ok True when written
function MewHouseApi.setBlankCollars(value) end
---Read storage upgrade count.
---@return integer upgrades Storage upgrade level
function MewHouseApi.storageUpgrades() end
---Return all live cattery cats including breeding traits (`noBreed`, `fertility`, `inbreeding`, `libido`, `sexuality`, `aggression`).
---@return MewHouseCatInfo[] cats Live cattery cat entries
function MewHouseApi.cats() end
---Toggle breeding protection on a live cat by `catId` (enabling pure-Lua BreedControl mods).
---@param catId integer Save cat ID of the target cattery cat
---@param blocked boolean True to prevent breeding, false to allow breeding
---@return boolean ok, string message
function MewHouseApi.setNoBreed(catId, blocked) end
---Advance to the next day safely on the main game thread (strictly while `activeScene == "House"`).
---@return boolean ok, string message
function MewHouseApi.passDay() end
---Return consolidated live House economy & singleton state.
---@return MewHouseState
function MewHouseApi.state() end

---@class MewTimersApi
local MewTimersApi = {}

---Run `fn` once on the main game thread after `delayMs` milliseconds.
---@param delayMs integer Delay in milliseconds (`>= 0`)
---@param fn fun() Callback executed on the main game thread
---@return integer timerId Handle accepted by `mew.timers.cancel`
function MewTimersApi.after(delayMs, fn) end

---Run `fn` repeatedly on the main game thread every `intervalMs` milliseconds (`>= 16`).
---@param intervalMs integer Repeat interval in milliseconds (clamped `>= 16`)
---@param fn fun() Callback executed on each tick interval
---@return integer timerId Handle accepted by `mew.timers.cancel`
function MewTimersApi.every(intervalMs, fn) end

---Run `fn` once on the very next main game-thread frame.
---@param fn fun() Callback executed on the next frame
---@return integer timerId Handle accepted by `mew.timers.cancel`
function MewTimersApi.nextTick(fn) end

---Cancel a scheduled one-shot or repeating timer.
---@param timerId integer Handle returned by `after`, `every`, or `nextTick`
---@return boolean removed True if timer existed and was canceled
function MewTimersApi.cancel(timerId) end

---Return count of currently active timers.
---@return integer
function MewTimersApi.count() end

---Return monotonic milliseconds since ModTheMew boot.
---@return number
function MewTimersApi.nowMs() end

---Return total main-thread frames pumped since ModTheMew boot.
---@return number
function MewTimersApi.frameCount() end

---@class MewTextApi
local MewTextApi = {}

---Return active game localization language code (for example `"en"`).
---@return string
function MewTextApi.language() end

---Store a runtime localization / text override key-value pair.
---@param key string Localization string key
---@param value string Replacement text value
function MewTextApi.set(key, value) end

---Read a stored text override by key (or `nil`).
---@param key string Localization string key
---@return string|nil value Override text, or `nil` if unset
function MewTextApi.get(key) end

---Remove a text override by key.
---@param key string Localization string key to remove
---@return boolean removed True if override existed and was deleted
function MewTextApi.remove(key) end

---Return a table of all active text overrides.
---@return table<string, string> overrides Map of `key -> value`
function MewTextApi.all() end

---Batch-register multiple text overrides from a key-value table.
---@param tbl table<string, string> Map of localization keys to override strings
---@return integer count Number of overrides applied
function MewTextApi.patch(tbl) end

---@class MewAudioApi
local MewAudioApi = {}

---Advance the in-game radio to the next song.
---@param fadeSeconds? number Crossfade duration in seconds (default `1.0`)
---@return boolean queued True when queued on the audio controller
function MewAudioApi.nextSong(fadeSeconds) end

---Load a GON sound-effect set into the audio engine.
---@param gonPath string Virtual path to the SFX set GON file
---@param preload? boolean Preload audio buffers immediately when true (default `true`)
---@return boolean queued True when load request was queued
function MewAudioApi.loadSfxSet(gonPath, preload) end

---Emit `audio.playSfx` and play a named sound effect when console command context is ready.
---@param sfxName string Sound effect identifier
---@return boolean ok True when played
function MewAudioApi.playSfx(sfxName) end

---Return list of sound-effect GON sets observed loading since startup.
---@return string[] sets Loaded SFX GON paths
function MewAudioApi.loadedSets() end

---Return live `AudioCore` and `MewsicController` capture status.
---@return MewAudioStatus status Live audio controller readiness
function MewAudioApi.status() end

---@class MewVfxApi
local MewVfxApi = {}

---Show a timed overlay/banner notification (`mew.ui.toast` alias).
---@param text string Banner notification text
---@param durationMs? integer Display duration in milliseconds (default `3500`)
---@param kind? integer Banner highlight kind (`0`..`3`, default `3`)
function MewVfxApi.banner(text, durationMs, kind) end

---Read the live combat animation speed multiplier.
---@return number speed Current combat speed multiplier
function MewVfxApi.combatSpeed() end

---Set the live combat animation speed multiplier (`0.1..16.0`).
---@param mult number Target combat speed multiplier (`0.1`..`16.0`)
---@return boolean ok True when written
function MewVfxApi.setCombatSpeed(mult) end

---Clear visual cat status VFX via engine command helper.
function MewVfxApi.clearEffects() end

---@class MewGameApi
local MewGameApi = {}

---Read all save-level key-value campaign properties from the active SQLite `.sav` `properties` table.
---@return table<string, any> properties Map of save property keys to decoded values
function MewGameApi.properties() end

---@class MewCtrlApi
local MewCtrlApi = {}

---Execute a raw engine debug console command string via keystroke injection.
---@param cmd string Console command line to execute
function MewCtrlApi.console(cmd) end

---Execute a raw engine debug console command and sleep `ms` milliseconds for processing.
---@param cmd string Console command line to execute
---@param ms integer Delay in milliseconds after sending the command
function MewCtrlApi.consoleWait(cmd, ms) end

---Set all player cats in combat to 1 HP (wraps console command `1hp`).
function MewCtrlApi.hp1() end

---Set all player cats in combat to 999 HP (wraps console command `999`).
function MewCtrlApi.hp999() end

---Grant `amount` coins to the player via debug console (`ObtainCoins`).
---@param amount integer Coin quantity to grant
function MewCtrlApi.giveCoins(amount) end

---Grant `amount` food to the player via debug console (`ObtainFood`).
---@param amount integer Food quantity to grant
function MewCtrlApi.giveFood(amount) end

---Grant a specific item by GON identifier via debug console (`ObtainItem`).
---@param itemId string Item GON identifier
function MewCtrlApi.giveItem(itemId) end

---Grant an entire item set by name via debug console (`ObtainItemSet`).
---@param setName string Item set identifier
function MewCtrlApi.giveItemSet(setName) end

---Grant random items via debug console (`ObtainRandomItems`).
function MewCtrlApi.giveRandomItems() end

---Set the campaign day counter via debug console (`set_day`).
---@param day integer Target campaign day number
function MewCtrlApi.setDay(day) end

---Skip the onboarding tutorial via debug console (`skip_tutorial`).
function MewCtrlApi.skipTutorial() end

---Trigger an engine soft reset via debug console (`soft_reset`).
function MewCtrlApi.softReset() end

---Display the engine debug overlay (`showdebug`).
function MewCtrlApi.showDebug() end

---Hide the engine debug overlay (`hidedebug`).
function MewCtrlApi.hideDebug() end

---Trigger all campaign progression unlocks via debug console (`TriggerAllProgressionUnlocks`).
function MewCtrlApi.unlockAll() end

---Unlock all adventure areas and content via debug console (`UnlockAllAdventureContent`).
function MewCtrlApi.unlockAdventure() end

---Unlock a specific class collar via debug console (`UnlockClass`).
---@param className string Class collar GON name (for example `"Mage"`, `"Hunter"`)
function MewCtrlApi.unlockClass(className) end

---Bind an ability or item onto the selected cat via debug console (`bind`).
---@param abilityId string Ability or item GON identifier
function MewCtrlApi.bind(abilityId) end

---Bind a passive onto the selected cat via debug console (`bind_passive`).
---@param passiveId string Passive GON identifier
function MewCtrlApi.bindPassive(passiveId) end

---Kill all enemies in the active combat encounter (`killall`).
function MewCtrlApi.killAll() end

---Win the active combat encounter immediately (`win`).
function MewCtrlApi.win() end

---Refresh the current combat turn (`refresh_turn`).
function MewCtrlApi.refreshTurn() end

---Set combat animation speed via debug console (`set_speed`). Prefer `mew.combat.setCombatSpeed` for direct memory writes without console injection.
---@param mult integer Integer speed multiplier
function MewCtrlApi.setSpeed(mult) end

---Toggle AI takeover of player units in combat (`niftakeover`).
function MewCtrlApi.aiTakeover() end

---Spawn an enemy unit by GON ID via debug console (`spawn_enemy`). Prefer `mew.combat.spawnUnit` for coordinate-targeted spawning.
---@param enemyId string Enemy GON definition ID
function MewCtrlApi.spawnEnemy(enemyId) end

---Kill the currently targeted unit via debug console (`kill`).
function MewCtrlApi.kill() end

---Start recording an engine input macro (`macro_record`).
function MewCtrlApi.macroRecord() end

---Stop recording an engine input macro (`macro_stop`).
function MewCtrlApi.macroStop() end

---Play back a recorded engine input macro (`macro_run`).
function MewCtrlApi.macroRun() end

---Pause playback of an engine input macro (`macro_pause`).
function MewCtrlApi.macroPause() end

---Run the built-in engine replay test (`replay_test`).
function MewCtrlApi.replayTest() end

---Run the built-in fast engine replay test (`replay_test_fast`).
function MewCtrlApi.replayTestFast() end

---Clear temporary visual status effects on cats (`DebugClearCatTempEffects`).
function MewCtrlApi.clearEffects() end

---Trigger a background heap stat-pattern scan to refresh the combat fighter cache.
function MewCtrlApi.refreshCombat() end

---Read the current campaign day counter directly (`-1` if unavailable).
---@return integer day Current campaign day
function MewCtrlApi.currentDay() end

---@class MewInputApi
local MewInputApi = {}

---Send a synthetic left mouse click at client window pixel coordinates `(x, y)`.
---@param x integer Client X pixel coordinate
---@param y integer Client Y pixel coordinate
function MewInputApi.click(x, y) end

---Send a synthetic left mouse click at normalized client window percentages (`0.0`..`1.0`).
---@param xPct number Horizontal window fraction (`0.0`..`1.0`)
---@param yPct number Vertical window fraction (`0.0`..`1.0`)
function MewInputApi.clickPct(xPct, yPct) end

---Send a synthetic right mouse click at client window pixel coordinates `(x, y)`.
---@param x integer Client X pixel coordinate
---@param y integer Client Y pixel coordinate
function MewInputApi.rightClick(x, y) end

---Send a synthetic key press for a named key (`"space"`, `"escape"`, `"tab"`, `"enter"`, `"1"`..`"5"`).
---@param name string Case-insensitive key name
function MewInputApi.key(name) end

---Return the game window client area dimensions `{ width, height }` in pixels.
---@return MewBoardSize size Client window pixel dimensions
function MewInputApi.screenSize() end

---Register a rising-edge global hotkey (`"F6"`, `"Ctrl+R"`, `"Alt+1"`, `"Ctrl+Shift+D"`) invoked safely on the main game thread.
---@param spec string Key combination spec (for example `"F6"`, `"Ctrl+Shift+M"`)
---@param callback fun(spec: string) Handler invoked when the hotkey is pressed
---@return integer hotkeyId, string errorOrEmpty
function MewInputApi.onKey(spec, callback) end

---Unregister a hotkey created by `mew.input.onKey`.
---@param hotkeyId integer Handle returned by `mew.input.onKey`
---@return boolean removed True if hotkey existed and was removed
function MewInputApi.offKey(hotkeyId) end

---Return true if the specified key/modifier combination is currently held down.
---@param spec string Key combination spec to query
---@return boolean down True while held
function MewInputApi.isKeyDown(spec) end

---List all registered Lua hotkeys.
---@return MewHotkeyInfo[]
function MewInputApi.listKeys() end

---@class MewScannerApi
local MewScannerApi = {}

---Search `Mewgenics.exe`'s `.rdata` section for the first exact ASCII string match and return its virtual address, or `nil` if not found.
---@param target string Exact ASCII string to locate in `.rdata`
---@return integer|nil address Virtual memory address of the first match, or `nil`
function MewScannerApi.findString(target) end

---@class MewLegacyEventsApi
local MewLegacyEventsApi = {}

---Register a legacy event callback by name. Prefer `mod.prefix` / `mod.postfix` or `mew.hooks.prefix` / `mew.hooks.postfix` for priority-ordered EventBus hooks.
---@param eventName string Legacy event identifier
---@param callback fun(...: any) Callback function invoked when the event fires
function MewLegacyEventsApi.on(eventName, callback) end

---@class MewGonApi
local MewGonApi = {}

---Register a runtime `.gon.append` snippet applied during resource decode and live `SpawnDatabase` reload.
---@param targetGonPath string Virtual GON path such as `"data/abilities.gon"`
---@param gonSnippet string Raw GON text to append
---@return integer registrationId Handle for the registered append entry
function MewGonApi.append(targetGonPath, gonSnippet) end

---Register a runtime `.gon.patch` / merge snippet.
---@param targetGonPath string Virtual GON path to patch
---@param gonSnippet string Raw GON patch snippet to merge into existing keys
---@return integer registrationId Handle for the registered patch entry
function MewGonApi.patch(targetGonPath, gonSnippet) end

---Inspect a live decoded `GonObject` tree in memory as a Lua table.
---@param virtualPath string Virtual GON path (for example `"data/classes/classes.gon"`)
---@param maxDepth? integer Maximum recursion depth (default `4`)
---@return table|nil tree Decoded Lua table representation, or `nil` if not loaded
function MewGonApi.get(virtualPath, maxDepth) end

---List all registered runtime GON append/patch entries.
---@return table[]
function MewGonApi.list() end

---Apply pending runtime GON patches immediately to live `SpawnDatabase` tables.
---@return integer appliedCount
function MewGonApi.applyLive() end

---Return human-readable `GonInjector` hook and patch status.
---@return string
function MewGonApi.status() end

---@class MewAssetsApi
local MewAssetsApi = {}

---Register a runtime SWF override or `v1.2` `"file.swf|ID"` unnamed movieclip extension.
---@param swfSpec string SWF file path or `"file.swf|ID"` spec string
---@return integer registrationId Handle for the registered SWF entry
function MewAssetsApi.appendSwf(swfSpec) end

---Alias of `mew.assets.appendSwf`.
---@param swfSpec string SWF file path or `"file.swf|ID"` spec string
---@return integer registrationId Handle for the registered SWF entry
function MewAssetsApi.registerSwf(swfSpec) end

---List all registered runtime SWF extensions.
---@return table[]
function MewAssetsApi.list() end

---@class MewClassScanResult
---@field spawnDbReady boolean True once live `SpawnDatabase` tables have been scanned
---@field contentHash string `"vanilla"` when zero custom classes are loaded, or `"modded:<12-hex>"`
---@field isVanilla boolean True when zero custom classes are present
---@field vanillaCount integer Number of built-in Mewgenics classes loaded
---@field customCount integer Number of non-vanilla custom classes loaded (`.gon` + Lua)
---@field totalClasses integer Total classes known
---@field abilityCount integer Total live abilities in `SpawnDatabase`
---@field passiveCount integer Total live passives/mutations in `SpawnDatabase`
---@field itemCount integer Total live items in `SpawnDatabase`
---@field customClasses string[] Sorted custom class IDs
---@field allClasses string[] Sorted list of all loaded class IDs
---@field luaClasses string[] Sorted list of Lua-registered class IDs

---@class MewClassEntry
---@field id string Class/collar ID (for example `"Fighter"`, `"Tactician"`, `"Chronomancer"`)
---@field displayName string Human-readable class label
---@field description string Optional class description
---@field baseClass string Base/fallback collar hint
---@field source "vanilla"|"external_gon"|"lua_mod"|string Origin of this class definition
---@field ownerMod string Owning mod ID (`"game"`, `"external_mod"`, or Lua mod ID)
---@field version string Optional version string
---@field author string Optional author string
---@field hasHooks boolean True if Lua combat hooks are attached to this class

---@class MewCatCompatReport
---@field compatible boolean True when collar, abilities, passives, and items exist locally
---@field parseOk boolean True when raw v19 CatData binary blob parsed cleanly
---@field spawnDbChecked boolean True when live `SpawnDatabase` was available during validation
---@field catName string Parsed cat display name
---@field collar string Parsed cat collar/class name
---@field isCustomClass boolean True when `collar` is not one of the 14 vanilla base classes
---@field missingClasses string[] Unknown custom classes not present locally
---@field missingAbilities string[] Unknown abilities not present in local `SpawnDatabase`
---@field missingPassives string[] Unknown passives not present in local `SpawnDatabase`
---@field missingItems string[] Unknown equipment items not present in local `SpawnDatabase`
---@field summary string Human-readable compatibility summary

---@class MewCustomClassHooks
---@field onBeginTurn? fun(ctx: BeginTurnEvent, fighter: MewCharacterInspection|nil) Postfix hook invoked when a cat of this class begins its turn
---@field onEndTurn? fun(ctx: EndTurnEvent, fighter: MewCharacterInspection|nil) Postfix hook invoked when a cat of this class ends its turn
---@field onDealDamage? fun(ctx: ReceiveDamageEvent, attacker: MewCharacterInspection|nil, target: MewCharacterInspection|nil): boolean|nil Prefix hook invoked when a cat of this class deals damage (mutable/cancellable)
---@field onReceiveDamage? fun(ctx: ReceiveDamageEvent, target: MewCharacterInspection|nil, attacker: MewCharacterInspection|nil): boolean|nil Prefix hook invoked when a cat of this class takes damage (mutable/cancellable)
---@field onHeal? fun(ctx: CombatHealEvent, target: MewCharacterInspection|nil, source: MewCharacterInspection|nil) Postfix hook invoked when a cat of this class is healed
---@field onCrit? fun(ctx: ReceiveDamageEvent, attacker: MewCharacterInspection|nil, target: MewCharacterInspection|nil) Postfix hook invoked when a cat of this class lands a critical hit
---@field onMiss? fun(ctx: ReceiveDamageEvent, attacker: MewCharacterInspection|nil, target: MewCharacterInspection|nil) Postfix hook invoked when an attack by this class misses
---@field onMove? fun(ctx: CombatMoveEvent, fighter: MewCharacterInspection|nil) Postfix hook invoked after a cat of this class moves to a tile
---@field onFacingChanged? fun(ctx: CombatFacingChangedEvent, fighter: MewCharacterInspection|nil) Postfix hook invoked after a cat of this class changes facing
---@field onSpawn? fun(ctx: SpawnCharacterEvent, fighter: MewCharacterInspection|nil) Postfix hook invoked when a cat of this class spawns onto the battle board
---@field onApplyStatus? fun(ctx: ApplyStatusEvent, target: MewCharacterInspection|nil): boolean|nil Prefix hook invoked before a status effect is applied to this class (mutable/cancellable)
---@field onAbilityTrigger? fun(ctx: AbilityTriggerEvent, actor: MewCharacterInspection|nil): boolean|nil Prefix hook invoked before this class triggers an ability (mutable/cancellable)
---@field onCharacterDie? fun(ctx: CharacterDieEvent, fighter: MewCharacterInspection|nil): boolean|nil Prefix hook invoked before a cat of this class dies (cancellable via `ctx.reviveHp`)

---@class MewCustomClassSpec
---@field id string Unique custom class/collar ID (1..32 alphanumeric/`_`/`-` chars)
---@field displayName? string Optional display name
---@field description? string Optional description
---@field baseClass? string Optional base/fallback collar name (default `"Colorless"`)
---@field author? string Optional author
---@field version? string Optional version
---@field priority? integer EventBus priority for attached class hooks (default `90`)
---@field gon? string Optional `data/classes/classes.gon` append snippet
---@field classesGon? string Alias of `gon`
---@field abilitiesGon? string Optional `data/abilities/abilities.gon` append snippet
---@field abilityPoolsGon? string Optional `data/ability_pools.gon` append snippet
---@field passivesGon? string Optional `data/passives/cat_passives.gon` append snippet
---@field passivePoolsGon? string Optional `data/passive_pools.gon` append snippet
---@field itemsGon? string Optional `data/items/items.gon` append snippet
---@field tooltipsGon? string Optional `data/keyword_tooltips.gon` append snippet
---@field swf? string|string[] Optional SWF path(s) or `v1.2` `"file.swf|ID"` append specs
---@field hooks? MewCustomClassHooks Optional class-scoped combat hooks

---@class MewClassesApi
local MewClassesApi = {}

---Scan live `SpawnDatabase` (`classes`, `abilities`, `cat_passives`, `items`) and merge Lua-registered custom classes.
---@return MewClassScanResult
function MewClassesApi.scan() end

---List all loaded classes (vanilla, external Mewtator/NexusMods `.gon`, and ModTheMew Lua).
---@return MewClassEntry[]
function MewClassesApi.list() end

---Return sorted IDs of all non-vanilla custom classes currently loaded.
---@return string[]
function MewClassesApi.custom() end

---Return deterministic multiplayer content fingerprint (`"vanilla"` or `"modded:<12-hex>"`).
---@return string
function MewClassesApi.contentHash() end

---Return true when zero custom classes are loaded.
---@return boolean
function MewClassesApi.isVanilla() end

---Return true when `classId` exists in vanilla base classes, live `SpawnDatabase`, or Lua registry.
---@param classId string Class/collar identifier (case-insensitive)
---@return boolean exists True when class is loaded
function MewClassesApi.has(classId) end

---Return true when `abilityName` exists in live `SpawnDatabase`.
---@param abilityName string Ability GON identifier
---@return boolean exists True when ability exists
function MewClassesApi.hasAbility(abilityName) end

---Return true when `passiveName` exists in live `SpawnDatabase`.
---@param passiveName string Passive GON identifier
---@return boolean exists True when passive exists
function MewClassesApi.hasPassive(passiveName) end

---Return true when `itemName` exists in live `SpawnDatabase`.
---@param itemName string Equipment/item GON identifier
---@return boolean exists True when item exists
function MewClassesApi.hasItem(itemName) end

---Validate a local save `catId` or remote raw v19 `CatData` blob hex string against live `SpawnDatabase`.
---@param catIdOrBlobHex integer|string Local SQLite `catId` or remote raw LZ4 v19 hex blob
---@return MewCatCompatReport report Detailed missing-class/ability/passive/item compatibility report
function MewClassesApi.validateCat(catIdOrBlobHex) end

---Return current pre-spawn missing-class policy (`"warn"` or `"strict"`).
---@return "warn"|"strict"|string policy Active pre-spawn policy
function MewClassesApi.getMissingPolicy() end

---Set pre-spawn missing-class policy (`"warn"` logs + emits `classes.missingModDetected`; `"strict"` blocks spawning unsafe blobs).
---@param policy "warn"|"strict" Policy mode (`"warn"` or `"strict"`)
---@return boolean ok True when policy updated
function MewClassesApi.setMissingPolicy(policy) end

---Register a declarative Lua custom class (injecting GON/SWF via `GonInjector` + binding class-scoped combat hooks).
---@param spec MewCustomClassSpec Custom class definition table (`id`, `gon`, `abilitiesGon`, `hooks`, etc.)
---@return boolean ok, table|string entryOrError
function MewClassesApi.register(spec) end

---Attach class-scoped Lua combat hooks onto ANY existing class (vanilla, external NexusMods `.gon`, or Lua class).
---@param classId string Class/collar ID or `"*"`
---@param hooks MewCustomClassHooks Map of lifecycle hook callbacks (`onBeginTurn`, `onDealDamage`, `onCrit`, etc.)
---@param priority? integer EventBus priority (default `90`)
---@return boolean ok, integer[]|string subscriptionIdsOrError
function MewClassesApi.attachHooks(classId, hooks, priority) end

---Unregister a Lua custom class and clear its GON/SWF/EventBus hooks cleanly.
---@param classId string Class ID to unregister
---@return boolean removed True if class existed and was removed
function MewClassesApi.unregister(classId) end

---@class MewJsonApi
local MewJsonApi = {}

---Serialize a Lua primitive, array, or nested table to a JSON string.
---@param value any Lua value to encode
---@param indented? boolean Pretty-print with indentation when true (default `false`)
---@return string jsonText Encoded JSON string
function MewJsonApi.encode(value, indented) end

---Parse a JSON string into a Lua primitive, array, or table (returns `nil` on parse error).
---@param jsonText string Raw JSON string to decode
---@return any value Decoded Lua value, or `nil` on syntax error
function MewJsonApi.decode(jsonText) end

---@class MewRoot
---@field version string ModTheMew core version (`"0.11.0"`)
---@field json MewJsonApi JSON encoder and decoder for Lua mods
---@field classes MewClassesApi Universal `.gon`/Mewtator custom class scanner, pre-spawn guard, and Lua Custom Class SDK
---@field gameBase string Hex base address of `Mewgenics.exe`
---@field gameSize integer Mapped module image size in bytes
---@field hooks MewHooksApi Priority-ordered, cancellable prefix/postfix EventBus and native hook inspection
---@field combat MewCombatApi Live combatants, status/passive/ability/resource mutators, tile queries, and spawning
---@field vs MewVsApi VS arena launcher, post-KO turn freeze, Human P2 controller, victory, and ability UI helpers
---@field menu MewMenuApi Built-in Title Screen (`"VERSUS / CO-OP"`), House Screen (`"GAUNTLET / MP"`), and Pause Menu Battle Arena launcher
---@field house MewHouseApi Live House economy (`gold`, `food`, `blankCollars`), cattery breeding traits (`setNoBreed`), and `passDay`
---@field timers MewTimersApi Safe main-thread delayed/repeating timers (`after`, `every`, `nextTick`) and monotonic frame clock
---@field text MewTextApi Runtime localization and string override registry (`language`, `set`, `get`, `patch`)
---@field audio MewAudioApi Live radio music (`nextSong`) and FMOD SFX set loading (`loadSfxSet`, `playSfx`, `status`)
---@field vfx MewVfxApi Combat animation speed (`setCombatSpeed`), timed banners, and visual effect cleanup
---@field cats MewCatsApi Read-only LZ4 v19 SQLite `.sav` cat database reader
---@field liveCats MewLiveCatsApi Live in-memory cat reader and House-only auto-backed-up Prestige breeding stat booster
---@field rng MewRngApi Combat simulation RNG read/write, digest hashing, and tooltip isolation API
---@field sync MewSyncApi Deterministic board hashing, aim-preview guard, turn locks, and pointer-free `MTMA` action codec
---@field net MewNetApi Framed TCP transport, cat-blob transfer, `mew.net.p2p`, `mew.net.matchmaker`, `mew.net.raids`, `mew.net.tournaments`, and `mew.net.gauntlet`
---@field api MewSharedApiRegistry Cross-mod shared Lua API registry
---@field mods MewModsApi Discovered Lua package, hot-reload, and native plugin inspector
---@field ui MewUiApi Native menu buttons (`addButton`), toasts, confirm prompts, F8 Console HUD, Script Editor, F9 VS Lobby, and `mew.ui.mewui`
---@field resolver MewResolverApi Game function address catalog for native plugins and diagnostics
---@field world MewWorldApi Campaign day, act, difficulty, chapter, phase, combat status & monotonic clocks
---@field game MewGameApi Save-level campaign properties
---@field ctrl MewCtrlApi Programmatic console & debug helpers
---@field input MewInputApi Event-driven global hotkeys (`onKey`, `isKeyDown`) & client window helpers
---@field scanner MewScannerApi Read-only `.rdata` string lookup
---@field events MewLegacyEventsApi Legacy callback registry
---@field gon MewGonApi Runtime GON append/patch & live `GonObject` tree reader
---@field assets MewAssetsApi Runtime SWF & `v1.2` `"file.swf|ID"` asset extension registry
mew = {}

---Write a message prefixed with `[Lua]` to `modthemew.log` and the F8 HUD log pane.
---@param message string Log message text
function mew.log(message) end

---Read a raw 32-bit signed integer from process memory at `address`.
---@param address integer Virtual memory address
---@return integer value 32-bit signed integer value
function mew.readInt(address) end

---Read a raw 32-bit IEEE 754 float from process memory at `address`.
---@param address integer Virtual memory address
---@return number value 32-bit floating-point value
function mew.readFloat(address) end

---Read a raw 64-bit signed integer from process memory at `address`.
---@param address integer Virtual memory address
---@return integer value 64-bit signed integer value
function mew.readLong(address) end

---Read a null-terminated ASCII string from process memory at `address` up to `maxLen` bytes.
---@param address integer Virtual memory address
---@param maxLen integer Maximum bytes to scan
---@return string text Decoded ASCII string
function mew.readString(address, maxLen) end

---Read a native engine narrow string struct at `address` into a Lua string.
---@param address integer Virtual memory address of the native narrow string
---@return string text Decoded UTF-8/ASCII string
function mew.readGString(address) end

---Read a native engine wide (UTF-16) string struct at `address` into a Lua string.
---@param address integer Virtual memory address of the native wide string
---@return string text Decoded UTF-16 string
function mew.readWString(address) end

---Write a raw 32-bit signed integer to process memory at `address`.
---@param address integer Virtual memory address
---@param value integer 32-bit signed integer value to write
function mew.writeInt(address, value) end

---Write a raw 32-bit IEEE 754 float to process memory at `address`.
---@param address integer Virtual memory address
---@param value number 32-bit float value to write
function mew.writeFloat(address, value) end

---Log a formatted hex and ASCII dump of `size` bytes starting at `address` to `modthemew.log`.
---@param address integer Starting virtual memory address
---@param size integer Number of bytes to dump
function mew.dumpMem(address, size) end

---Execute an engine console command directly through the captured command context (without opening the console UI). Check `mew.cmdReady()` first.
---@param command string Console command line to execute
function mew.cmd(command) end

---Return true once an engine console command context has been captured so `mew.cmd` can execute directly.
---@return boolean ready True when direct command execution is armed
function mew.cmdReady() end

---Execute an engine console command asynchronously after sleeping `seconds` seconds on a background thread.
---@param command string Console command line to execute
---@param seconds integer Delay in seconds before execution
function mew.delayCmd(command, seconds) end

---Execute an engine debug console command by injecting keystrokes into the game window.
---@param command string Console command line to inject
function mew.console(command) end

---Diagnostic helper: probe memory candidates for `MewDirector` and log discovered cat records.
function mew.probeCats() end

---Diagnostic helper: scan live memory for one or more comma-separated cat display names and log matching pointers.
---@param commaSeparatedNames string Comma-separated cat names (for example `"Mittens,Whiskers"`)
function mew.findCats(commaSeparatedNames) end

---Diagnostic helper: asynchronously scan the heap for combat `Character` structs matching comma-separated names.
---@param commaSeparatedNames string Comma-separated combatant names to scan for
function mew.scanCombat(commaSeparatedNames) end
