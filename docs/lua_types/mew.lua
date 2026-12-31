---@meta
-- ModTheMew LuaLS / EmmyLua Type Definitions (v0.11.0: Lua Modding SDK, Combat Mutators, House/Economy/Breeding, Timers, Native SWF Buttons/Toasts/Confirm, Hotkeys, Text/Audio/VFX & Custom Classes)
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

---@class MewResolverTypeIds
---@field House integer Runtime Component TypeID for `House`
---@field MainMenu integer Runtime Component TypeID for `MainMenu`
---@field MewDirector integer Runtime Component TypeID for `MewDirector`
---@field TacticsObject integer Runtime Component TypeID for `TacticsObject`
---@field TurnControl integer Runtime Component TypeID for `TurnControl`
---@field Passive integer Runtime Component TypeID for `Passive`
---@field Status integer Runtime Component TypeID for `Status`
---@field Level integer Runtime Component TypeID for `Level`
---@field PauseMenu integer Runtime Component TypeID for `PauseMenu`
---@field Character integer Runtime Component TypeID for `Character`
---@field PlayerBrain integer Runtime Component TypeID for `PlayerBrain`
---@field isV12OrNewer boolean True when running on Mewgenics `v1.2` beta or newer
---@field sceneCreateMainMenuTakesEntity boolean True when `SceneCreateMainMenu` takes 2 arguments on `v1.2+`
---@field [string] integer|boolean Additional dynamically resolved Component TypeIDs keyed by short class name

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

---@class MewOverlayWidgetSpec
---@field type "heading"|"text"|"button"|"row"|"separator"|"progress"|"input_text"|"combo"|"list"|"checkbox"|string Widget primitive kind
---@field id? string Optional widget ID reported in action callbacks and form payload keys
---@field label? string Display label for buttons, inputs, combos, lists, checkboxes, progress bars, or headings/text
---@field text? string Display text for `heading` and `text` widgets (alias of `label`)
---@field align? "left"|"center"|"right"|string Optional text alignment for `heading` and `text` widgets
---@field placeholder? string Placeholder hint text for `input_text`
---@field overlayText? string Overlay text rendered inside a `progress` bar
---@field value? string Initial or updated string value for `input_text`
---@field forceValue? boolean When true, overwrite the live `input_text` buffer even if the spec string matches the previous spec value (useful to clear chat inputs on send)
---@field clear? boolean Shorthand to clear an `input_text` buffer to `""` on upsert
---@field muted? boolean Render text with dimmed secondary color when true
---@field wrap? boolean Enable automatic text wrapping (default `true`)
---@field enabled? boolean Enable or disable widget interaction (default `true`)
---@field readOnly? boolean Make an `input_text` widget read-only when true
---@field accent? boolean Highlight a `button` widget using the panel accent palette
---@field sameLine? boolean Place this widget on the same horizontal line as the previous widget
---@field checked? boolean Initial or updated toggle state for `checkbox`
---@field width? number Optional widget width in logical pixels (`0` for auto)
---@field height? number Optional widget height in logical pixels (`0` for auto)
---@field fraction? number Progress fill ratio (`0.0`..`1.0`) for `progress`
---@field spacing? number Horizontal spacing in pixels between child widgets inside a `row` (default `8`)
---@field maxLen? integer Maximum input buffer length for `input_text` (`16`..`4096`, default `256`)
---@field selectedIndex? integer 0-based selected item index for `combo` and `list`
---@field color? string Optional `#RRGGBB` or `#RRGGBBAA` hex color override
---@field items? string[] Option labels for `combo` and `list` widgets
---@field widgets? MewOverlayWidgetSpec[] Child widgets laid out horizontally inside a `row` container
---@field children? MewOverlayWidgetSpec[] Alias of `widgets` for child widgets inside a `row` container

---@class MewOverlayPanelSpec
---@field title? string Optional panel title text
---@field anchor? "top_center"|"center"|"top_left"|"top_right"|"bottom_center"|"bottom_left"|"bottom_right"|"free"|string Viewport anchor position (default `"center"`)
---@field offsetX? number Horizontal pixel offset from the anchor position (default `0`)
---@field offsetY? number Vertical pixel offset from the anchor position (default `0`)
---@field width? number Panel width in logical pixels (default `420`)
---@field height? number Panel height in logical pixels (`0` for auto-fit height)
---@field visible? boolean Panel visibility (`true` by default; passing `true` re-shows a hidden or closed panel)
---@field draggable? boolean Allow dragging the panel (defaults to `true` when `anchor == "free"`)
---@field closable? boolean Show a title-bar close button that fires the `"__close__"` action (default `false`)
---@field titleBar? boolean Render a title bar (defaults to `true` when `title` is non-empty)
---@field dimBackground? boolean Render a dimmed backdrop behind the panel when true (default `false`)
---@field modal? boolean Block underlying game clicks outside the panel when true (defaults to `dimBackground`)
---@field theme? "parchment"|"dark"|string Visual panel theme (`"parchment"` default, or `"dark"` charcoal backdrop with crisp light text)
---@field darkTheme? boolean Alias for `theme = "dark"`
---@field focusWidget? string Optional `input_text` widget ID to focus automatically after upsert
---@field renderer? "swf"|"imgui"|string Panel renderer (`"swf"` default for player UI; `"imgui"` reserved for developer tools)
---@field accentKind? integer Accent stripe style (`0`=none, `1`=gold, `2`=crimson, `3`=blue; default `0`)
---@field widgets? MewOverlayWidgetSpec[] Ordered list of widgets rendered inside the panel body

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
---@field voice string Voice pack identifier
---@field voicePitch number Voice pitch multiplier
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
---@field gender integer Raw engine sex/gender enum (`0`=Male, `1`=Female, `2`=Neutral)
---@field level integer Current cat level
---@field className string Equipped class collar name
---@field hp integer Current hit points
---@field isDead boolean True if cat is dead
---@field isRetired boolean True if cat is retired
---@field isDonated boolean True if cat was donated
---@field onAdventure boolean True if cat is currently on an adventure
---@field flags number Raw 64-bit `CatData` status bitmask
---@field noBreed boolean True when breeding is blocked for this cat
---@field voice string Voice pack identifier
---@field voicePitch number Voice pitch multiplier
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
---@field lifestage integer Life stage enum (`0`=Young, `1`=Midage, `2`=Old)
---@field birthDay number Campaign day on which the cat was born
---@field fertility number Breeding fertility stat value
---@field inbreeding number Coefficient of inbreeding (COI)
---@field libido number Breeding libido trait value
---@field sexuality number Sexuality preference trait value
---@field aggression number Cattery aggression trait value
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

---@class MewCatVoice
---@field catId number Unique save cat ID
---@field name string Cat display name
---@field voice string Voice pack identifier
---@field pitch number Voice pitch multiplier

---@class MewCatFlagsOptions
---@field retired? boolean Set or clear retired flag
---@field noBreed? boolean Set or clear breeding-protection flag
---@field starving? boolean Set or clear starving flag

---@class MewCatBreedingOptions
---@field fertility? number Breeding fertility stat value
---@field libido? number Breeding libido trait value
---@field sexuality? number Sexuality preference trait value
---@field aggression? number Cattery aggression trait value
---@field inbreeding? number Coefficient of inbreeding clamped to `0.0..1.0`
---@field noBreed? boolean Set or clear breeding-protection flag

---@class MewInventoryItem
---@field name string Item GON identifier
---@field bucket "backpack"|"storage"|"trash"|"butchstorage"|"equipped"|string Inventory container name (`"butchstorage"` is available on Mewgenics `v1.2+`)
---@field ptr string Hex pointer to inventory list node

---@class MewInventoryState
---@field available boolean True when live adventure inventory is readable
---@field inventoryPtr string Hex pointer to live `Inventory*`
---@field adventureCoins integer Current adventure coin count
---@field adventureFood integer Current adventure food count
---@field adventureBoxes integer Current adventure box count
---@field backpackCount integer Item count in the backpack bucket
---@field storageCount integer Item count in the storage bucket
---@field trashCount integer Item count in the trash bucket
---@field butchStorageCount integer Item count in the `v1.2` `butchstorage` bucket (`0` on `v1.1`)
---@field equippedCount integer Item count in the equipped bucket
---@field totalCount integer Total item count across all inventory buckets
---@field isV12 boolean True when running on Mewgenics `v1.2` or newer

---@class MewShopItem
---@field index integer 1-based slot index accepted by `mew.shop.setCost` and `mew.shop.setStock`
---@field ptr string Hex pointer to live `ShopItem*`
---@field type integer Engine shop item category enum
---@field engineIndex integer Internal shop slot index
---@field cost integer Purchase coin cost
---@field stock integer Remaining stock count
---@field itemId string Item GON identifier
---@field title string Localized display title
---@field mandatory boolean True when purchase is mandatory
---@field allowDupes boolean True when duplicate purchases are allowed

---@class MewShopState
---@field isOpen boolean True when a shop screen is currently open
---@field shopPtr string Hex pointer to active `Shop*`
---@field isHouseShop boolean True when shop is inside the House
---@field canSteal boolean True when stealing is permitted in this shop
---@field isTreasure boolean True when shop is a treasure selection screen
---@field treasureComplete boolean True when treasure selection has completed
---@field stealCount integer Number of stolen items recorded in this shop
---@field advantage number Shop roll or pricing advantage modifier
---@field pickCount integer Remaining item pick count
---@field itemCount integer Number of items stocked in the shop

---@class MewLevelUpOption
---@field index integer 1-based option index accepted by `mew.levelup.setOptionFullHeal`
---@field ptr string Hex pointer to live `LevelUpOption*`
---@field kind integer Option type enum
---@field title string Option display title
---@field label string Option subtitle or label text
---@field description string Option description text
---@field data string Ability, passive, or stat GON identifier
---@field intData integer Associated numeric parameter
---@field fullHeal boolean True when selecting this option grants a full heal

---@class MewLevelUpState
---@field isOpen boolean True when a level-up screen is currently open
---@field screenPtr string Hex pointer to active `LevelUpScreen*`
---@field catDataPtr string Hex pointer to leveling `CatData*`
---@field catName string Display name of the leveling cat
---@field isMulticlass boolean True when multiclass drafting is active
---@field rerolls integer Remaining level-up rerolls
---@field maxRerolls integer Maximum level-up rerolls allowed
---@field chosen boolean True once an option has been selected
---@field statMultiplier integer Stat upgrade multiplier
---@field optionCount integer Number of options currently offered

---@class MewCombatFighter
---@field name string Unit display name
---@field ptr string Hex pointer to live Character*
---@field hp integer Current hit points
---@field maxHp integer Maximum hit points
---@field barrierHp integer Temporary barrier/shield HP pool
---@field lives integer Remaining extra lives
---@field isDead boolean True when the unit is dead
---@field isPlayer boolean True when controlled by the player side
---@field countAsDead boolean True when the unit counts as dead for battle checks
---@field possiblyReviving boolean True when the unit is in a pending-revive state
---@field passivesDead boolean True when the unit's passives are treated as dead
---@field diedToDamage boolean True when death resulted from incoming damage
---@field isSummon boolean True when the unit is a summon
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
---@field baseMove integer Alias of `baseMovement`
---@field initiative integer Turn-order initiative value
---@field manaRegen integer Mana regenerated per turn
---@field hpRegen integer Hit points regenerated per turn
---@field maxMana integer Maximum mana capacity
---@field critChance integer Base critical hit chance
---@field basicMovesUsed integer Number of basic moves used this turn
---@field spellsUsed integer Number of spells cast this turn
---@field isChampion boolean True when enemy is flagged as a Champion
---@field isElite boolean True when enemy is flagged as an Elite

---@class MewPassiveInfo
---@field ptr string Hex pointer to native Passive or Status component
---@field name string Passive or status GON definition name
---@field typeName string Clean demangled component type name
---@field stacks integer Active stack count
---@field priority integer Execution priority
---@field equipmentId number Source equipment ID (`-1` if not granted by equipment)
---@field isStatus boolean True when component is a Status
---@field isPassive boolean True when component is a Passive
---@field pendingRemoval boolean True when scheduled for removal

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
---@field isClone boolean True when spawned as a non-persistent session clone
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
---@field countAsDead boolean True when character counts as dead for battle resolution
---@field possiblyReviving boolean True when character is in a pending-revive state
---@field passivesDead boolean True when character passives are deactivated by death
---@field diedToDamage boolean True when death resulted from incoming damage
---@field isPlayer? boolean True when player-side cat
---@field isSummon? boolean True when character is a summoned unit
---@field isChampion boolean True when enemy is flagged as a Champion
---@field isElite boolean True when enemy is flagged as an Elite
---@field baseMove integer Base movement points per turn
---@field initiative integer Turn-order initiative value
---@field manaRegen integer Mana regenerated per turn
---@field hpRegen integer Hit points regenerated per turn
---@field critChance integer Base critical hit chance
---@field basicMovesUsed integer Number of basic moves used this turn
---@field spellsUsed integer Number of spells cast this turn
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

---@alias MewCombatInspect MewCharacterInspection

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

-- ============================================================================
-- EventBus Payload Classes (Combat, Campaign, House & UI Hooks)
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

---@class BattleEndEvent : HookEventBase
---@field character string Hex pointer to `Character*`
---@field charPtr string Alias of `character`
---@field characterName string Character display name
---@field name string Alias of `characterName`
---@field faction integer Character combat faction ID (`1`=allies/P1, `2`=enemies/P2)
---@field won boolean Mutable in prefix: true when this unit's side won the battle

---@class WaveClearedEvent : HookEventBase
---@field levelPtr string Hex pointer to `Level*`
---@field cleared? boolean Mutable in prefix and postfix: override whether the combat wave is cleared

---@class CatsDeadEvent : HookEventBase
---@field levelPtr string Hex pointer to `Level*`
---@field allDead? boolean Mutable in prefix and postfix: override whether all player cats are dead

---@class AdventureRemoveCatEvent : HookEventBase
---@field boxPtr string Hex pointer to `ButchBox*`
---@field houseCatPtr string Hex pointer to `HouseCat*` being removed
---@field slotCount integer Occupied departure box slot count before removal
---@field removed boolean Postfix result: true when the cat was removed

---@class HouseSaveLoadEvent : HookEventBase
---@field housePtr string Hex pointer to live `House*`
---@field savePtr string Hex pointer to `MewSaveFile*`
---@field currentDay integer Current campaign day

---@class SaveOpenEvent : HookEventBase
---@field savePtr string Hex pointer to `MewSaveFile*`
---@field filename string Path or filename of the `.sav` database being opened or created

---@class CombatMenuShowEvent : HookEventBase
---@field menuPtr string Hex pointer to `CombatMenu*`
---@field character string Hex pointer to active `Character*`
---@field charPtr string Alias of `character`
---@field characterName string Active character display name

---@class CombatMenuHideEvent : HookEventBase
---@field menuPtr string Hex pointer to `CombatMenu*`

---@class YesNoPromptEvent : HookEventBase
---@field promptKey string Prompt localization key or message text
---@field scenePtr string Hex pointer to parent `Scene*`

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
---| "combat.battleEnd"
---| "combat.waveCleared"
---| "combat.catsDead"
---| "house.passDay"
---| "house.beginDay"
---| "house.endDay"
---| "house.save"
---| "house.load"
---| "cat.mutate"
---| "inventory.itemAdded"
---| "classes.registered"
---| "classes.missingModDetected"
---| "adventureBox.placeCat"
---| "adventure.removeCat"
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
---| "save.open"
---| "save.beforeSave"
---| "save.afterSave"
---| "save.afterLoad"
---| "ui.sceneChanged"
---| "ui.tooltip"
---| "ui.toast"
---| "ui.combatMenuShow"
---| "ui.combatMenuHide"
---| "ui.yesNoPrompt"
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
---@overload fun(eventName: "combat.battleEnd", fn: fun(ctx: BattleEndEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "combat.waveCleared", fn: fun(ctx: WaveClearedEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "combat.catsDead", fn: fun(ctx: CatsDeadEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "house.passDay", fn: fun(ctx: HousePassDayEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "house.save", fn: fun(ctx: HouseSaveLoadEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "house.load", fn: fun(ctx: HouseSaveLoadEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "adventureBox.placeCat", fn: fun(ctx: AdventureBoxEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "adventure.removeCat", fn: fun(ctx: AdventureRemoveCatEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "adventureBox.depart", fn: fun(ctx: AdventureBoxEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "map.enterNode", fn: fun(ctx: MapEnterNodeEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "shop.buyItem", fn: fun(ctx: ShopBuyItemEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "levelUp.selectOption", fn: fun(ctx: LevelUpOptionEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "worldEvent.doResult", fn: fun(ctx: WorldEventChoiceEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "worldEvent.chooseOption", fn: fun(ctx: WorldEventChoiceEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "save.open", fn: fun(ctx: SaveOpenEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "save.beforeSave", fn: fun(ctx: SaveLifecycleEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "ui.sceneChanged", fn: fun(ctx: UiSceneChangedEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "ui.combatMenuShow", fn: fun(ctx: CombatMenuShowEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "ui.combatMenuHide", fn: fun(ctx: CombatMenuHideEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "ui.yesNoPrompt", fn: fun(ctx: YesNoPromptEvent): boolean|nil, priority?: integer): integer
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
---@overload fun(eventName: "combat.battleEnd", fn: fun(ctx: BattleEndEvent), priority?: integer): integer
---@overload fun(eventName: "combat.waveCleared", fn: fun(ctx: WaveClearedEvent), priority?: integer): integer
---@overload fun(eventName: "combat.catsDead", fn: fun(ctx: CatsDeadEvent), priority?: integer): integer
---@overload fun(eventName: "house.passDay", fn: fun(ctx: HousePassDayEvent), priority?: integer): integer
---@overload fun(eventName: "house.save", fn: fun(ctx: HouseSaveLoadEvent), priority?: integer): integer
---@overload fun(eventName: "house.load", fn: fun(ctx: HouseSaveLoadEvent), priority?: integer): integer
---@overload fun(eventName: "adventureBox.placeCat", fn: fun(ctx: AdventureBoxEvent), priority?: integer): integer
---@overload fun(eventName: "adventure.removeCat", fn: fun(ctx: AdventureRemoveCatEvent), priority?: integer): integer
---@overload fun(eventName: "adventureBox.depart", fn: fun(ctx: AdventureBoxEvent), priority?: integer): integer
---@overload fun(eventName: "map.enterNode", fn: fun(ctx: MapEnterNodeEvent), priority?: integer): integer
---@overload fun(eventName: "shop.buyItem", fn: fun(ctx: ShopBuyItemEvent), priority?: integer): integer
---@overload fun(eventName: "levelUp.selectOption", fn: fun(ctx: LevelUpOptionEvent), priority?: integer): integer
---@overload fun(eventName: "worldEvent.doResult", fn: fun(ctx: WorldEventChoiceEvent), priority?: integer): integer
---@overload fun(eventName: "worldEvent.chooseOption", fn: fun(ctx: WorldEventChoiceEvent), priority?: integer): integer
---@overload fun(eventName: "save.open", fn: fun(ctx: SaveOpenEvent), priority?: integer): integer
---@overload fun(eventName: "save.afterSave", fn: fun(ctx: SaveLifecycleEvent), priority?: integer): integer
---@overload fun(eventName: "ui.sceneChanged", fn: fun(ctx: UiSceneChangedEvent), priority?: integer): integer
---@overload fun(eventName: "ui.combatMenuShow", fn: fun(ctx: CombatMenuShowEvent), priority?: integer): integer
---@overload fun(eventName: "ui.combatMenuHide", fn: fun(ctx: CombatMenuHideEvent), priority?: integer): integer
---@overload fun(eventName: "ui.yesNoPrompt", fn: fun(ctx: YesNoPromptEvent), priority?: integer): integer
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
---@overload fun(eventName: "combat.battleEnd", fn: fun(ctx: BattleEndEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "combat.waveCleared", fn: fun(ctx: WaveClearedEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "combat.catsDead", fn: fun(ctx: CatsDeadEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "adventure.removeCat", fn: fun(ctx: AdventureRemoveCatEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "house.save", fn: fun(ctx: HouseSaveLoadEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "house.load", fn: fun(ctx: HouseSaveLoadEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "save.open", fn: fun(ctx: SaveOpenEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "ui.combatMenuShow", fn: fun(ctx: CombatMenuShowEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "ui.combatMenuHide", fn: fun(ctx: CombatMenuHideEvent): boolean|nil, priority?: integer): integer
---@overload fun(eventName: "ui.yesNoPrompt", fn: fun(ctx: YesNoPromptEvent): boolean|nil, priority?: integer): integer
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
---@overload fun(eventName: "combat.battleEnd", fn: fun(ctx: BattleEndEvent), priority?: integer): integer
---@overload fun(eventName: "combat.waveCleared", fn: fun(ctx: WaveClearedEvent), priority?: integer): integer
---@overload fun(eventName: "combat.catsDead", fn: fun(ctx: CatsDeadEvent), priority?: integer): integer
---@overload fun(eventName: "adventure.removeCat", fn: fun(ctx: AdventureRemoveCatEvent), priority?: integer): integer
---@overload fun(eventName: "house.save", fn: fun(ctx: HouseSaveLoadEvent), priority?: integer): integer
---@overload fun(eventName: "house.load", fn: fun(ctx: HouseSaveLoadEvent), priority?: integer): integer
---@overload fun(eventName: "save.open", fn: fun(ctx: SaveOpenEvent), priority?: integer): integer
---@overload fun(eventName: "ui.combatMenuShow", fn: fun(ctx: CombatMenuShowEvent), priority?: integer): integer
---@overload fun(eventName: "ui.combatMenuHide", fn: fun(ctx: CombatMenuHideEvent), priority?: integer): integer
---@overload fun(eventName: "ui.yesNoPrompt", fn: fun(ctx: YesNoPromptEvent), priority?: integer): integer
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

---Return all active cached passive components attached to `nameOrPtr`.
---@param nameOrPtr string Character name or `"0x..."` hex pointer
---@return MewPassiveInfo[] passives Active passives on this combatant
function MewCombatApi.passives(nameOrPtr) end

---Return all active cached aura passive components affecting `nameOrPtr`.
---@param nameOrPtr string Character name or `"0x..."` hex pointer
---@return MewPassiveInfo[] auras Active auras on this combatant
function MewCombatApi.auras(nameOrPtr) end

---Return all active non-deleted status effect components on `nameOrPtr`.
---@param nameOrPtr string Character name or `"0x..."` hex pointer
---@return MewPassiveInfo[] statuses Active status effects on this combatant
function MewCombatApi.statuses(nameOrPtr) end

---Return the current combat round counter (`0` when outside active combat).
---@return integer round Current combat round number
function MewCombatApi.round() end

---Return true when the current battle encounter is flagged as an ambush.
---@return boolean ambush True when the active encounter is an ambush
function MewCombatApi.isAmbush() end

---Spawn a non-unit tactical combat object onto tile `(tileX, tileY)` with optional inline GON overrides.
---@param defName string Combat object definition name
---@param tileX integer Destination tile X coordinate
---@param tileY integer Destination tile Y coordinate
---@param gon? string Optional inline GON text to configure the spawned object
---@return boolean ok True when spawned cleanly
---@return string ptrOrError Hex component pointer on success, or error message
function MewCombatApi.spawnObject(defName, tileX, tileY, gon) end

---Safely remove and destroy a live combatant from the turn order and tactical board on the main game thread.
---@param nameOrPtr string Character name or `"0x..."` hex pointer
---@return boolean ok True when removed cleanly
---@return string errorOrEmpty Empty string on success, or error detail
function MewCombatApi.destroyUnit(nameOrPtr) end

---Compute Manhattan grid distance (`|x1 - x2| + |y1 - y2|`) between two tactical board tiles.
---@param x1 integer First tile X coordinate
---@param y1 integer First tile Y coordinate
---@param x2 integer Second tile X coordinate
---@param y2 integer Second tile Y coordinate
---@return integer dist Manhattan distance in tiles
function MewCombatApi.distance(x1, y1, x2, y2) end

---Return all combatants along a line ray starting from `(x, y)` stepping by `(dx, dy)` up to `maxRange` tiles.
---@param x integer Ray origin tile X coordinate
---@param y integer Ray origin tile Y coordinate
---@param dx integer Step delta X per tile
---@param dy integer Step delta Y per tile
---@param maxRange integer Maximum number of steps along the ray (`0..64`)
---@return MewCombatFighter[] fighters Combatants found in ray order
function MewCombatApi.unitsInLine(x, y, dx, dy, maxRange) end

---Return unoccupied board tiles within Manhattan distance `radius` of `(x, y)`, sorted closest-first.
---@param x integer Center tile X coordinate
---@param y integer Center tile Y coordinate
---@param radius integer Maximum Manhattan distance (`0..32`)
---@return MewVec2i[] tiles Unoccupied board tile coordinates
function MewCombatApi.emptyTilesNear(x, y, radius) end

---Set a combatant's base critical hit chance value.
---@param nameOrPtr string Character name or `"0x..."` hex pointer
---@param value integer New base critical hit chance
---@return boolean ok True when written
function MewCombatApi.setCritChance(nameOrPtr, value) end

---Set a combatant's base turn-order initiative value.
---@param nameOrPtr string Character name or `"0x..."` hex pointer
---@param value integer New initiative value
---@return boolean ok True when written
function MewCombatApi.setInitiative(nameOrPtr, value) end

---Set a combatant's base movement points per turn (`>= 0`).
---@param nameOrPtr string Character name or `"0x..."` hex pointer
---@param value integer New base movement value
---@return boolean ok True when written
function MewCombatApi.setBaseMove(nameOrPtr, value) end

---Set a combatant's per-turn mana regeneration value.
---@param nameOrPtr string Character name or `"0x..."` hex pointer
---@param value integer New mana regeneration value
---@return boolean ok True when written
function MewCombatApi.setManaRegen(nameOrPtr, value) end

---Set a combatant's per-turn hit point regeneration value.
---@param nameOrPtr string Character name or `"0x..."` hex pointer
---@param value integer New HP regeneration value
---@return boolean ok True when written
function MewCombatApi.setHpRegen(nameOrPtr, value) end

---Toggle the Elite enemy flag on a live combatant.
---@param nameOrPtr string Character name or `"0x..."` hex pointer
---@param elite boolean True to mark as Elite, false to clear
---@return boolean ok True when written
function MewCombatApi.setElite(nameOrPtr, elite) end

---Toggle the Champion enemy flag on a live combatant.
---@param nameOrPtr string Character name or `"0x..."` hex pointer
---@param champion boolean True to mark as Champion, false to clear
---@return boolean ok True when written
function MewCombatApi.setChampion(nameOrPtr, champion) end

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

---Return all living, retired, non-donated, non-trashed cats from the active `.sav` file.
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

---Read all cats currently loaded in live game memory (`CatDB`), including base, bonus, injury, total stats, voice, and breeding traits.
---@return MewLiveCat[] liveCats Array of in-memory cat snapshots
function MewLiveCatsApi.list() end

---Return the total number of cats currently loaded in live memory (`CatDB`).
---@return integer count Total live cats
function MewLiveCatsApi.count() end

---Look up a single live cat in memory by its numeric `catId`, returning `nil` if not found.
---@param catId integer Save / `CatData` cat ID
---@return MewLiveCat|nil cat Live cat snapshot, or `nil` if absent
function MewLiveCatsApi.get(catId) end

---Find the first live cat matching `name` (case-insensitive), returning `nil` if not found.
---@param name string Cat display name
---@return MewLiveCat|nil cat Live cat snapshot, or `nil` if absent
function MewLiveCatsApi.byName(name) end

---Return all living, retired, non-donated, non-trashed cats currently loaded in live memory.
---@return MewLiveCat[] retiredCats Eligible retired live cats
function MewLiveCatsApi.retired() end

---Return all live cats currently in the active adventure party.
---@return MewLiveCat[] partyCats Active party live cats
function MewLiveCatsApi.party() end

---Read a live cat's voice pack identifier and pitch multiplier.
---@param catId integer Save / `CatData` cat ID
---@return MewCatVoice|nil voiceInfo Cat voice details, or `nil` when unresolved
---@return string|nil errorOrNil Error detail when the cat cannot be resolved
function MewLiveCatsApi.getVoice(catId) end

---Update a live cat's voice pack identifier and optional pitch multiplier (`0.1..5.0`) safely via engine string assignment.
---@param catId integer Save / `CatData` cat ID
---@param voice string|nil New voice pack identifier (pass `""` or `nil` to update pitch only)
---@param pitch? number Optional pitch multiplier clamped to `0.1..5.0`
---@return boolean ok True when updated
---@return string errorOrEmpty Empty string on success, or error detail
function MewLiveCatsApi.setVoice(catId, voice, pitch) end

---Write one of a live cat's 7 heritable base stats (`str..lck` or `0..6`, clamped to `0..99`).
---@param catId integer Save / `CatData` cat ID
---@param stat "str"|"dex"|"con"|"int"|"spd"|"cha"|"lck"|integer Stat name or 0-based index (`0..6`)
---@param value integer New base stat value (`0..99`)
---@return boolean ok True when written
---@return string errorOrEmpty Empty string on success, or error detail
function MewLiveCatsApi.setBaseStat(catId, stat, value) end

---Write one of a live cat's 7 bonus stat modifiers (`str..lck` or `0..6`, range `-99..99`).
---@param catId integer Save / `CatData` cat ID
---@param stat "str"|"dex"|"con"|"int"|"spd"|"cha"|"lck"|integer Stat name or 0-based index (`0..6`)
---@param value integer New bonus stat modifier (`-99..99`)
---@return boolean ok True when written
---@return string errorOrEmpty Empty string on success, or error detail
function MewLiveCatsApi.setBonusStat(catId, stat, value) end

---Set a live cat's level (`1..999`).
---@param catId integer Save / `CatData` cat ID
---@param level integer New cat level (`1..999`)
---@return boolean ok True when written
---@return string errorOrEmpty Empty string on success, or error detail
function MewLiveCatsApi.setLevel(catId, level) end

---Assign a live cat's equipped class/collar name safely via engine string assignment.
---@param catId integer Save / `CatData` cat ID
---@param className string Class collar GON name (for example `"Fighter"`, `"Mage"`, `"Collarless"`)
---@return boolean ok True when written
---@return string errorOrEmpty Empty string on success, or error detail
function MewLiveCatsApi.setClass(catId, className) end

---Rename a live cat in memory (up to 64 characters) safely via engine wide-string assignment.
---@param catId integer Save / `CatData` cat ID
---@param name string New cat display name (`1..64` chars)
---@return boolean ok True when written
---@return string errorOrEmpty Empty string on success, or error detail
function MewLiveCatsApi.setName(catId, name) end

---Set a live cat's life stage (`0` / `"Young"`, `1` / `"Midage"`, or `2` / `"Old"`).
---@param catId integer Save / `CatData` cat ID
---@param stage 0|1|2|"Young"|"Midage"|"Old"|integer|string Numeric stage (`0..2`) or stage label
---@return boolean ok True when written
---@return string errorOrEmpty Empty string on success, or error detail
function MewLiveCatsApi.setLifestage(catId, stage) end

---Update selected status flags (`retired`, `noBreed`, `starving`) on a live cat.
---@param catId integer Save / `CatData` cat ID
---@param opts MewCatFlagsOptions Table of boolean flags to set or clear
---@return boolean ok True when updated
---@return string errorOrEmpty Empty string on success, or error detail
function MewLiveCatsApi.setFlags(catId, opts) end

---Update breeding trait values (`fertility`, `libido`, `sexuality`, `aggression`, `inbreeding`, `noBreed`) on a live cat.
---@param catId integer Save / `CatData` cat ID
---@param opts MewCatBreedingOptions Table of breeding fields to update
---@return boolean ok True when updated
---@return string errorOrEmpty Empty string on success, or error detail
function MewLiveCatsApi.setBreeding(catId, opts) end

---Assign a live cat's active spell slot (`0..3`) to `abilityName` safely via engine string assignment.
---@param catId integer Save / `CatData` cat ID
---@param slot integer 0-based spell slot (`0..3`)
---@param ability string Ability GON name (or `""` to clear)
---@return boolean ok True when written
---@return string errorOrEmpty Empty string on success, or error detail
function MewLiveCatsApi.setSpell(catId, slot, ability) end

---Assign a live cat's passive slot (`0..1`) to `passiveName` safely via engine string assignment.
---@param catId integer Save / `CatData` cat ID
---@param slot integer 0-based passive slot (`0..1`)
---@param passive string Passive GON name (or `""` to clear)
---@return boolean ok True when written
---@return string errorOrEmpty Empty string on success, or error detail
function MewLiveCatsApi.setPassive(catId, slot, passive) end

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

---@class MewSharedApiRegistry
local MewSharedApiRegistry = {}

---Register a shared cross-mod Lua API table under `name` so dependent mods can retrieve it via `mew.api.get(name)`.
---@param name string Unique shared API identifier (for example `"difficulty_rework"`, `"chronomancer_class"`)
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

---@class MewOverlayPanelApi
local MewOverlayPanelApi = {}

---Return true once the in-game OpenGL Dear ImGui overlay context is initialized and ready to render panels.
---@return boolean available True when the in-game OpenGL overlay is active
function MewOverlayPanelApi.isAvailable() end

---Create or update a retained in-game overlay panel in-place using either a Lua spec table or a raw JSON string.
---@param panelId string Unique panel identifier (for example `"my_mod_hud"`)
---@param spec MewOverlayPanelSpec|string Panel specification table (automatically JSON-encoded) or raw JSON object string
---@return boolean ok True when the panel was created or updated cleanly
function MewOverlayPanelApi.upsert(panelId, spec) end

---Show an existing retained overlay panel.
---@param panelId string Unique panel identifier
---@return boolean ok True when the panel existed and was shown
function MewOverlayPanelApi.show(panelId) end

---Hide an existing retained overlay panel without deleting its state or callbacks.
---@param panelId string Unique panel identifier
---@return boolean ok True when the panel existed and was hidden
function MewOverlayPanelApi.hide(panelId) end

---Explicitly set visibility on an existing retained overlay panel.
---@param panelId string Unique panel identifier
---@param visible boolean True to show, false to hide
---@return boolean ok True when visibility was updated
function MewOverlayPanelApi.setVisible(panelId, visible) end

---Return true when the named retained overlay panel exists and is currently visible.
---@param panelId string Unique panel identifier
---@return boolean visible Current visibility state
function MewOverlayPanelApi.isVisible(panelId) end

---Remove a retained overlay panel and detach any Lua action callback registered for it.
---@param panelId string Unique panel identifier
---@return boolean removed True when the panel existed and was removed
function MewOverlayPanelApi.remove(panelId) end

---Register (or pass `nil` to clear) a widget action callback for a retained overlay panel.
---Invoked safely on the main game thread whenever a button is clicked, a form control changes, or a closable panel closes (`"__close__"`).
---@param panelId string Unique panel identifier
---@param callback? fun(widgetId: string, payload: table<string, any>, panelId: string) Callback receiving `(widgetId, payloadTable, panelId)`, or `nil` to detach
---@return boolean ok True when the callback binding was updated
function MewOverlayPanelApi.onAction(panelId, callback) end

---@class MewUiSwfApi
local MewUiSwfApi = {}

---Return true once all native Flash/SWF engine primitives are resolved and `MewDirector` is active.
---@return boolean available True when native SWF player UI rendering is active
function MewUiSwfApi.available() end

---Return a status snapshot table (`available`, `targetsOk`, `bridgeRegistered`, `sceneAlive`, `activePanels`, `activePanelCount`, `activeToastCount`, `lobbyVisible`, `confirmCount`, `focusedInput`).
---@return table<string, any> status Native SWF UI status table
function MewUiSwfApi.status() end

---Register and load a custom `.swf` asset or `"file.swf|ID"` extension via `ApplicationBase::load_swf`.
---@param swfPath string Virtual `.swf` path or `"file.swf|ID"` specification
---@return boolean ok True when registered cleanly
function MewUiSwfApi.loadSwf(swfPath) end

---Open Mewgenics's native `YesNoPrompt` (`ConfirmationBox` SWF) confirmation modal with arbitrary raw text and optional custom button labels.
---@param prompt string Confirmation prompt message
---@param onYes? fun(confirmed: boolean) Optional callback invoked on the main game thread when confirmed
---@param onNo? fun(confirmed: boolean) Optional callback invoked on the main game thread when declined
---@param yesLabel? string Optional replacement label for the confirm button
---@param noLabel? string Optional replacement label for the cancel button
---@return boolean opened True when the modal was scheduled to open
function MewUiSwfApi.confirm(prompt, onYes, onNo, yesLabel, noLabel) end

---Create or update a retained native Flash/SWF player UI panel using either a Lua table or JSON string.
---@param panelId string Unique panel identifier
---@param spec MewOverlayPanelSpec|string Panel specification table or raw JSON object string
---@return boolean ok True when created or updated cleanly
function MewUiSwfApi.upsertPanel(panelId, spec) end

---Show an existing retained native SWF panel.
---@param panelId string Unique panel identifier
---@return boolean ok True when shown
function MewUiSwfApi.showPanel(panelId) end

---Hide an existing retained native SWF panel without removing its state or callbacks.
---@param panelId string Unique panel identifier
---@return boolean ok True when hidden
function MewUiSwfApi.hidePanel(panelId) end

---Explicitly set visibility on an existing retained native SWF panel.
---@param panelId string Unique panel identifier
---@param visible boolean True to show, false to hide
---@return boolean ok True when updated
function MewUiSwfApi.setPanelVisible(panelId, visible) end

---Return true when the named native SWF panel exists and is visible.
---@param panelId string Unique panel identifier
---@return boolean visible Current visibility state
function MewUiSwfApi.isPanelVisible(panelId) end

---Remove a retained native SWF panel and detach its action callback.
---@param panelId string Unique panel identifier
---@return boolean removed True when removed
function MewUiSwfApi.removePanel(panelId) end

---Register (or pass `nil` to clear) a widget action callback on a retained native SWF panel.
---@param panelId string Unique panel identifier
---@param callback? fun(widgetId: string, payload: table<string, any>, panelId: string) Callback receiving `(widgetId, payloadTable, panelId)`, or `nil` to detach
---@return boolean ok True when updated
function MewUiSwfApi.onPanelAction(panelId, callback) end

---Display a stacked click-through native SWF toast notification.
---@param message string Toast notification text
---@param durationMs? integer Display duration in milliseconds (default `3500`)
---@param kind? integer Toast accent kind (`0`=info, `1`=error, `2`=success, `3`=accent; default `3`)
---@return boolean ok True when queued
function MewUiSwfApi.toast(message, durationMs, kind) end

---Create a dedicated native Flash/SWF `Scene` with a `48`-layer `RenderCore` and `1280x720` virtual `Camera`.
---@param sceneName string Unique custom SWF scene name
---@param sortDepth? number Optional scene sort depth (default `999985.0`)
---@param blockUnderlying? boolean When true, blocks pointer input on underlying scenes while open
---@return boolean ok True when opened
function MewUiSwfApi.openScene(sceneName, sortDepth, blockUnderlying) end

---Close and destroy a custom native SWF scene opened by `mew.ui.swf.openScene`.
---@param sceneName string Custom SWF scene name
---@return boolean ok True when closed
function MewUiSwfApi.closeScene(sceneName) end

---Instantiate an exported Flash symbol (`Renderer`) inside a custom SWF scene and return its element handle (`0` on failure).
---@param sceneName string Target custom SWF scene name
---@param clipSymbol string Exported SWF clip/symbol name (for example `"InventoryGridBGBox"`)
---@param x number Virtual X position (`0..1280`)
---@param y number Virtual Y position (`0..720`)
---@param sx? number Horizontal scale (default `1.0`)
---@param sy? number Vertical scale (default `sx`)
---@param layer? integer Render layer (`0..47`, default `32`)
---@param alpha? number Opacity (`0.0..1.0`, default `1.0`)
---@return integer handle Element handle (`> 0` on success, `0` on failure)
function MewUiSwfApi.addClip(sceneName, clipSymbol, x, y, sx, sy, layer, alpha) end

---Instantiate a native Flash `DynamicTextBox` label inside a custom SWF scene and return its element handle (`0` on failure).
---@param sceneName string Target custom SWF scene name
---@param text string Initial label text
---@param x number Virtual center X position (`0..1280`)
---@param y number Virtual center Y position (`0..720`)
---@param scale? number Text scale multiplier (default `1.2`)
---@param layer? integer Render layer (`0..47`, default `38`)
---@param r? number Red channel (`0.0..1.0`, default `0.12`)
---@param g? number Green channel (`0.0..1.0`, default `0.10`)
---@param b? number Blue channel (`0.0..1.0`, default `0.08`)
---@param a? number Alpha channel (`0.0..1.0`, default `1.0`)
---@return integer handle Element handle (`> 0` on success, `0` on failure)
function MewUiSwfApi.addText(sceneName, text, x, y, scale, layer, r, g, b, a) end

---Update the text of a custom SWF text element handle.
---@param handle integer Handle returned by `mew.ui.swf.addText`
---@param text string Replacement text
---@return boolean ok True when queued
function MewUiSwfApi.setText(handle, text) end

---Update the RGBA tint or text color of a custom SWF element handle.
---@param handle integer Element handle returned by `addClip` or `addText`
---@param r number Red multiplier (`0.0..2.0`)
---@param g number Green multiplier (`0.0..2.0`)
---@param b number Blue multiplier (`0.0..2.0`)
---@param a? number Alpha multiplier (`0.0..1.0`, default `1.0`)
---@return boolean ok True when queued
function MewUiSwfApi.setColor(handle, r, g, b, a) end

---Move a custom SWF element handle to virtual coordinates `(x, y)`.
---@param handle integer Element handle returned by `addClip` or `addText`
---@param x number Virtual X position (`0..1280`)
---@param y number Virtual Y position (`0..720`)
---@return boolean ok True when queued
function MewUiSwfApi.setPos(handle, x, y) end

---Resize a custom SWF element handle to scale `(sx, sy)`.
---@param handle integer Element handle returned by `addClip` or `addText`
---@param sx number Horizontal scale
---@param sy number Vertical scale
---@return boolean ok True when queued
function MewUiSwfApi.setScale(handle, sx, sy) end

---Show or hide a custom SWF element handle.
---@param handle integer Element handle returned by `addClip` or `addText`
---@param visible boolean True to show, false to hide
---@return boolean ok True when queued
function MewUiSwfApi.setVisible(handle, visible) end

---Seek a custom SWF clip (or named child `MovieClip`) to a frame number or frame label and stop playback.
---@param handle integer Element handle returned by `mew.ui.swf.addClip`
---@param frameOrLabel integer|string 1-based frame index or Flash frame label string
---@param childName? string Optional child `MovieClip` instance name inside the clip
---@return boolean ok True when queued
function MewUiSwfApi.gotoFrame(handle, frameOrLabel, childName) end

---@class MewUiApi
---@field panel MewOverlayPanelApi Retained JSON panel API (`upsert`, `show`, `hide`, `onAction`, `remove`; routes player panels to native SWF when available or Dear ImGui when `"renderer": "imgui"`)
---@field swf MewUiSwfApi Native Flash/SWF player UI engine (`upsertPanel`, `confirm`, `toast`, `loadSwf`, `openScene`, `addClip`, `addText`)
---@field mewui MewFlashUiBridgeApi Optional zero-crash runtime bridge to `mewgenics-ui-api` Flash/SWF widgets
local MewUiApi = {}

---Show the in-game F8 ModTheMew Console & Status HUD overlay.
function MewUiApi.show() end

---Hide the in-game F8 ModTheMew Console & Status HUD overlay.
function MewUiApi.hide() end

---Toggle visibility of the in-game F8 ModTheMew Console & Status HUD overlay.
function MewUiApi.toggle() end

---Return true when the in-game F8 Console & Status HUD overlay is currently visible.
---@return boolean visible Current HUD visibility
function MewUiApi.isVisible() end

---Return true once the in-game OpenGL Dear ImGui overlay is attached and rendering frames.
---@return boolean available True when the in-game OpenGL overlay is active
function MewUiApi.overlayAvailable() end

---Update the custom status text banner inside the F8 ModTheMew HUD overlay.
---@param text string Status banner text
function MewUiApi.setStatus(text) end

---Append a line directly to the F8 ModTheMew HUD log pane.
---@param line string Log line text
function MewUiApi.log(line) end

---Toggle the in-game Multi-Line Lua Script Editor overlay.
function MewUiApi.scriptToggle() end

---Show the in-game Multi-Line Lua Script Editor overlay.
function MewUiApi.scriptShow() end

---Hide the in-game Multi-Line Lua Script Editor overlay.
function MewUiApi.scriptHide() end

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

---Display a non-blocking timed click-through toast notification in the in-game OpenGL overlay (with graceful fallback when the overlay is unavailable) and emit `ui.toast`.
---@param message string Toast notification text
---@param durationMs? integer Display duration in milliseconds (default `3500`)
---@param kind? integer Toast accent kind (`0`=info, `1`=error/alert, `2`=success, `3`=accent; default `3`)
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

---@class MewResolverApi
local MewResolverApi = {}

---Return the full self-healing `GameResolver` status map keyed by canonical target name (all 143 engine targets across Mewgenics `v1.1` and `v1.2+`).
---@return table<string, MewResolvedTarget> targets Map of `targetKey -> MewResolvedTarget`
function MewResolverApi.status() end

---Look up resolution status and hex RVA for a single canonical target key or C++ symbol alias, returning `nil` if unknown.
---@param key string Canonical target key or C++ symbol alias
---@return MewResolvedTarget|nil target Resolved target entry, or `nil`
function MewResolverApi.get(key) end

---Return true when running on Mewgenics `v1.2` beta ("Butch Jobs") or newer (detected automatically via runtime MSVC RTTI Component TypeIDs).
---@return boolean isV12 True on Mewgenics `v1.2+`, false on `v1.0`/`v1.1`
function MewResolverApi.isV12() end

---Resolve a runtime ECS Component TypeID by short class name (for example `"House"`, `"MainMenu"`, `"TurnControl"`, `"Passive"`, `"Status"`, `"PlayerBrain"`) or full MSVC RTTI descriptor string (`".?AVHouse@glaiel@@"`). Returns `nil` if the class is not found in the loaded binary.
---@param name string Short class name or full MSVC RTTI descriptor string
---@return integer|nil typeId Resolved runtime Component TypeID, or `nil` if unresolved
function MewResolverApi.typeId(name) end

---Return a snapshot of all cached runtime Component TypeIDs keyed by short class name alongside `isV12OrNewer` and `sceneCreateMainMenuTakesEntity` capability flags.
---@return MewResolverTypeIds typeIds Cached Component TypeID map and `v1.2+` ABI flags
function MewResolverApi.typeIds() end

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
---Read the pending next-event bonus modifier from the live campaign director.
---@return integer bonus Next-event bonus modifier
function MewWorldApi.nextEventBonus() end
---Set the pending next-event bonus modifier (`0..999`).
---@param value integer New next-event bonus value
---@return boolean ok True when written
function MewWorldApi.setNextEventBonus(value) end
---Read the queued extra-events counter for the current campaign map.
---@return integer count Extra events count
function MewWorldApi.extraEvents() end
---Set the queued extra-events counter (`0..99`).
---@param value integer New extra events count
---@return boolean ok True when written
function MewWorldApi.setExtraEvents(value) end
---Read the cumulative absolute day counter from global progression data (`-1` if unavailable).
---@return integer day Cumulative absolute campaign day
function MewWorldApi.absoluteDay() end
---Return the list of save cat IDs currently assigned to the active adventure party.
---@return integer[] catIds Save IDs of active party cats
function MewWorldApi.partyCatIds() end
---Read the progression difficulty rating for Act `act` (`1`, `2`, or `3`; `-1` if unavailable).
---@param act integer Campaign act index (`1`, `2`, or `3`)
---@return integer difficulty Current act difficulty rating
function MewWorldApi.actDifficulty(act) end
---Set the progression difficulty rating (`0..99`) for Act `act` (`1`, `2`, or `3`).
---@param act integer Campaign act index (`1`, `2`, or `3`)
---@param difficulty integer New difficulty rating (`0..99`)
---@return boolean ok True when written
function MewWorldApi.setActDifficulty(act, difficulty) end

---@class MewInventoryApi
local MewInventoryApi = {}

---Return true when the live adventure `Inventory` singleton is readable in memory.
---@return boolean available True when adventure inventory is accessible
function MewInventoryApi.isAvailable() end

---Return items stored in the live adventure inventory, optionally filtered to a single bucket (`"backpack"`, `"storage"`, `"trash"`, `"butchstorage"` on `v1.2+`, `"equipped"`, or `"all"`).
---@param bucket? "backpack"|"storage"|"trash"|"butchstorage"|"butch_storage"|"equipped"|"all"|string Optional bucket filter (defaults to all buckets)
---@return MewInventoryItem[] items Matching inventory items
function MewInventoryApi.items(bucket) end

---Return the item count across all inventory buckets or within a specific bucket (`"butchstorage"` is available on `v1.2+` and returns `0` on `v1.1`).
---@param bucket? "backpack"|"storage"|"trash"|"butchstorage"|"butch_storage"|"equipped"|"all"|string Optional bucket filter (defaults to all buckets)
---@return integer count Number of stored items
function MewInventoryApi.count(bucket) end

---Return true when an item matching `itemName` (case-insensitive) exists in the live inventory (or in the specified `bucket`).
---@param itemName string Item GON identifier to search for
---@param bucket? "backpack"|"storage"|"trash"|"butchstorage"|"butch_storage"|"equipped"|"all"|string Optional bucket filter
---@return boolean found True if the item is present
function MewInventoryApi.has(itemName, bucket) end

---Read the live adventure coin balance.
---@return integer coins Current adventure coins
function MewInventoryApi.adventureCoins() end

---Set the live adventure coin balance (`>= 0`).
---@param value integer New adventure coin balance
---@return boolean ok True when written
function MewInventoryApi.setAdventureCoins(value) end

---Add (or subtract) adventure coins (clamped `>= 0`) and return the updated balance.
---@param delta integer Signed coin adjustment
---@return integer newCoins Updated adventure coin balance
function MewInventoryApi.addAdventureCoins(delta) end

---Read the live adventure food supply.
---@return integer food Current adventure food count
function MewInventoryApi.adventureFood() end

---Set the live adventure food supply (`>= 0`).
---@param value integer New adventure food count
---@return boolean ok True when written
function MewInventoryApi.setAdventureFood(value) end

---Add (or subtract) adventure food (clamped `>= 0`) and return the updated count.
---@param delta integer Signed food adjustment
---@return integer newFood Updated adventure food count
function MewInventoryApi.addAdventureFood(delta) end

---Read the live adventure box count.
---@return integer boxes Current adventure boxes count
function MewInventoryApi.adventureBoxes() end

---Set the live adventure box count (`>= 0`).
---@param value integer New adventure boxes count
---@return boolean ok True when written
function MewInventoryApi.setAdventureBoxes(value) end

---Return a consolidated snapshot of adventure inventory availability, resource totals, and per-bucket item counts.
---@return MewInventoryState state Live adventure inventory snapshot
function MewInventoryApi.state() end

---@class MewShopApi
local MewShopApi = {}

---Return true when a live Shop screen is currently open and readable.
---@return boolean open True while a shop is open
function MewShopApi.isOpen() end

---Return consolidated live state for the currently open Shop screen.
---@return MewShopState state Current shop metadata and flags
function MewShopApi.state() end

---Return all items currently stocked in the open Shop screen.
---@return MewShopItem[] items Stocked shop items (1-based `index`)
function MewShopApi.items() end

---Override the purchase coin cost of shop slot `idx` (1-based, clamped `>= 0`).
---@param idx integer 1-based shop item index
---@param gold integer New coin cost (`>= 0`)
---@return boolean ok True when updated
function MewShopApi.setCost(idx, gold) end

---Override the remaining stock count of shop slot `idx` (1-based, clamped `>= 0`).
---@param idx integer 1-based shop item index
---@param stock integer New remaining stock count (`>= 0`)
---@return boolean ok True when updated
function MewShopApi.setStock(idx, stock) end

---Enable or disable stealing on the currently open Shop screen.
---@param canSteal boolean True to permit stealing, false to disallow
---@return boolean ok True when updated
function MewShopApi.setCanSteal(canSteal) end

---Set the roll or pricing advantage modifier on the currently open Shop screen.
---@param value number New advantage value
---@return boolean ok True when updated
function MewShopApi.setAdvantage(value) end

---Set the remaining item pick count on the currently open Shop screen (`>= 0`).
---@param count integer New remaining pick count
---@return boolean ok True when updated
function MewShopApi.setPickCount(count) end

---@class MewLevelUpApi
local MewLevelUpApi = {}

---Return true when a live Level-Up screen is currently open and readable.
---@return boolean open True while the level-up draft screen is open
function MewLevelUpApi.isOpen() end

---Return consolidated live state for the currently open Level-Up screen.
---@return MewLevelUpState state Current level-up screen metadata and counters
function MewLevelUpApi.state() end

---Return all upgrade options currently presented on the open Level-Up screen.
---@return MewLevelUpOption[] options Offered level-up options (1-based `index`)
function MewLevelUpApi.options() end

---Read remaining level-up rerolls on the open Level-Up screen (`0` when closed).
---@return integer rerolls Remaining rerolls
function MewLevelUpApi.rerolls() end

---Set remaining level-up rerolls on the open Level-Up screen (`>= 0`).
---@param count integer New remaining reroll count
---@return boolean ok True when updated
function MewLevelUpApi.setRerolls(count) end

---Read maximum level-up rerolls on the open Level-Up screen (`0` when closed).
---@return integer maxRerolls Maximum rerolls allowed
function MewLevelUpApi.maxRerolls() end

---Set maximum level-up rerolls on the open Level-Up screen (`>= 0`).
---@param count integer New maximum reroll count
---@return boolean ok True when updated
function MewLevelUpApi.setMaxRerolls(count) end

---Set the stat upgrade multiplier on the open Level-Up screen (`0..100`).
---@param multiplier integer New stat multiplier (`0..100`)
---@return boolean ok True when updated
function MewLevelUpApi.setStatMultiplier(multiplier) end

---Toggle whether selecting level-up option `idx` (1-based) grants a full heal.
---@param idx integer 1-based option index
---@param fullHeal boolean True to grant a full heal on selection
---@return boolean ok True when updated
function MewLevelUpApi.setOptionFullHeal(idx, fullHeal) end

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

---Return a summary snapshot of the live adventure inventory (alias of `mew.inventory.state()`, including `butchStorageCount` and `isV12`).
---@return MewInventoryState state Live adventure inventory snapshot
function MewGameApi.inventory() end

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
---@field house MewHouseApi Live House economy (`gold`, `food`, `blankCollars`), cattery breeding traits (`setNoBreed`), and `passDay`
---@field inventory MewInventoryApi Live adventure inventory buckets (`items`, `count`, `has`, including `v1.2` `butchstorage`) and adventure coins, food, and boxes
---@field shop MewShopApi Live open Shop inspection and price, stock, steal, advantage, and pick-count controls
---@field levelup MewLevelUpApi Live Level-Up screen inspection, reroll counters, stat multiplier, and option flags
---@field timers MewTimersApi Safe main-thread delayed/repeating timers (`after`, `every`, `nextTick`) and monotonic frame clock
---@field text MewTextApi Runtime localization and string override registry (`language`, `set`, `get`, `patch`)
---@field audio MewAudioApi Live radio music (`nextSong`) and FMOD SFX set loading (`loadSfxSet`, `playSfx`, `status`)
---@field vfx MewVfxApi Combat animation speed (`setCombatSpeed`), timed banners, and visual effect cleanup
---@field cats MewCatsApi Read-only LZ4 v19 SQLite `.sav` cat database reader
---@field liveCats MewLiveCatsApi Live in-memory CatDB queries, voice/stat/class/breeding/loadout mutators, and House-only Prestige boosts
---@field api MewSharedApiRegistry Cross-mod shared Lua API registry
---@field mods MewModsApi Discovered Lua package, hot-reload, and native plugin inspector
---@field ui MewUiApi Native menu buttons (`addButton`), native Flash/SWF player UI (`mew.ui.swf`), retained panels (`mew.ui.panel`), toasts, confirm prompts, F8 Console HUD, Script Editor, and `mew.ui.mewui`
---@field resolver MewResolverApi Self-healing game function catalog (143 targets), `v1.2+` version detection, and runtime RTTI Component TypeID lookup
---@field world MewWorldApi Campaign day, act, difficulty, chapter, phase, combat status & monotonic clocks
---@field game MewGameApi Save-level campaign properties and live adventure inventory summary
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

---Read a raw 32-bit signed integer from process memory at `address` (returns `0` if unreadable).
---@param address integer|string Virtual memory address (integer or `"0x..."` hex string)
---@return integer value 32-bit signed integer value
function mew.readInt(address) end

---Read a raw 32-bit IEEE 754 float from process memory at `address` (returns `0` if unreadable).
---@param address integer|string Virtual memory address (integer or `"0x..."` hex string)
---@return number value 32-bit floating-point value
function mew.readFloat(address) end

---Read a raw 64-bit signed integer from process memory at `address` (returns `0` if unreadable).
---@param address integer|string Virtual memory address (integer or `"0x..."` hex string)
---@return integer value 64-bit signed integer value
function mew.readLong(address) end

---Read a null-terminated ASCII string from process memory at `address` up to `maxLen` bytes (returns `""` if unreadable).
---@param address integer|string Virtual memory address (integer or `"0x..."` hex string)
---@param maxLen? integer Maximum bytes to scan (default `256`)
---@return string text Decoded ASCII string
function mew.readString(address, maxLen) end

---Read a native engine narrow string struct at `address` into a Lua string (returns `""` if unreadable).
---@param address integer|string Virtual memory address of the native narrow string
---@return string text Decoded UTF-8/ASCII string
function mew.readGString(address) end

---Read a native engine wide (UTF-16) string struct at `address` into a Lua string (returns `""` if unreadable).
---@param address integer|string Virtual memory address of the native wide string
---@return string text Decoded UTF-16 string
function mew.readWString(address) end

---Write a raw 32-bit signed integer to process memory at `address` (returns `false` if unreadable).
---@param address integer|string Virtual memory address (integer or `"0x..."` hex string)
---@param value integer 32-bit signed integer value to write
---@return boolean ok True when the write succeeded
function mew.writeInt(address, value) end

---Write a raw 32-bit IEEE 754 float to process memory at `address` (returns `false` if unreadable).
---@param address integer|string Virtual memory address (integer or `"0x..."` hex string)
---@param value number 32-bit float value to write
---@return boolean ok True when the write succeeded
function mew.writeFloat(address, value) end

---Log and return a formatted hex and ASCII dump of `size` bytes starting at `address` (returns `""` if unreadable).
---@param address integer|string Starting virtual memory address (integer or `"0x..."` hex string)
---@param size? integer Number of bytes to dump (default `64`)
---@return string dump Formatted hex and ASCII dump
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
