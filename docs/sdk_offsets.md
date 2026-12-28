# Mewgenics Struct Offset & RVA Reference

> **2026-12-27 Update (`v1.1.21239`, buildid `25143593`):** All **function RVAs** in the legacy March 2026 `MewgenicsModSdk` tables below are **STALE** on `v1.1.21039` and `v1.1.21239`. Never hardcode them — use `src/GameResolver.cs` and `python tools/verify_binary.py --write-db` (output in `hook_database.json`).
>
> **Verified `v1.1.21239` struct layouts** (cross-checked 2026-12-27 against `TheMegax/Mewtiplayer` `ParaboxAPI/include/MewgenicsTypes.h`, `SanTertrust/mgmp`, and `p0lymeric/mewgenics_analysis` `glaiel_cat.hpp` / `cat.hexpat`):
>
> - **`GameTLSLayout`:** `+0x178` `uint32_t rngState[4]` (`+0x188` `rngState4`, `+0x190` `rngState5`) — simulation RNG stream.
> - **`TurnAction` (`0x88` bytes):** `+0x00` `ActionKind`, `+0x08` `Ability*`, `+0x10` `iVec2D tile`, `+0x18` `iVec2D orientation`, `+0x20` `Ref<Character> source`, `+0x30` `bool no_cost`, `+0x32` `bool is_chain`, `+0x37` `bool intentional`, `+0x38` `int32 additional_data`, `+0x40` `std::function CustomAction` (64B), `+0x80` `Animate`.
> - **`TurnControl` (`Component`):** `+0x38` `choice_id`, `+0x40` `queued_actions[40]`, `+0x68` `Character* current_turn`, `+0x90` `TurnAction current_action`, `+0x158` `round_count`, `+0x178` `double current_combat_speed`.
> - **`Character` (`Component`, combat):** `+0x068` `Brain*`, `+0x088` `CatData* pcat_data`, `+0x290` (`656`) `display_name` (`wstring`), `+0x350` `faction`, `+0x354` `brain_faction`, `+0x358` `displayed_faction`, `+0x35C` `disguised_faction`, `+0x388` `iVec2D orientation` (aim preview target — backstab desync hazard), `+0x489` (`1161`) `is_player_cat`, `+0x4B0` (`1200`) `health`, `+0x4B4` (`1204`) `shield`, `+0x4B8` (`1208`) `divine_shield`, `+0x4BC` (`1212`) `max_health`, `+0x4C2` (`1218`) `dead`, `+0xCDA` (`3290`) `static_object`, `+0xCDB` (`3291`) `speculative_inanimate`, `+0xCDE` (`3294`) `champion`, `+0xCDF` (`3295`) `elite`, `+0xCF4` (`3316`) `character_type`, `+0xD10` `move_points`, `+0xD18` `mana`, `+0xD1C` `max_mana`.
> - **`CatData` (`0xC58` bytes, persistent / `Character+0x88`):** `+0x018` (`24`) `name_` (`wstring`), `+0x058` (`88`) `internal_gender` (`0=Male, 1=Female, 2=Neutral`), `+0x6F0` (`1776`) `base_stats` (`int32[7]`), `+0x70C` (`1804`) `bonus_stats` (`int32[7]`), `+0x728` (`1832`) `injuries` (`int32[7]`), `+0x7A8` `temp_stats` / `CampaignStats`, `+0xBF0` (`3056`) `fertility`, **`+0xBF8` (`3064`) `uint64 flags`** (`bit 0=owned, bit 1=retired, bit 2=starving, bit 4=trashed, bit 5=dead, bit 10=died_old_age, bits 11..17=donated_to_NPC, bit 18=died_in_battle, bit 19=on_adventure`), `+0xC10` (`3088`) `cat_class` (`string`), `+0xC30` (`3120`) `level`, `+0xC34` (`3124`) `lifestage` (`0=Young, 1=Midage, 2=Old`), `+0xC38` (`3128`) `int64 birthday`, `+0xC40` (`3136`) `int64 deathday`, `+0xC48` (`3144`) `int64 cat_uid`, `+0xC50` (`3152`) `double inbred_percent`.
> - **`MewDirector` (`Component`):** `+0x580` (`1408`) `int64 current_day`, `+0x598` (`1432`) `CatDatabase*`, `+0x5A0` (`1440`) `HouseInventory*` (`+0xB0` food, `+0xB4` gold, `+0xB8` blank_collars, `+0xBC` storage_upgrades), `+0x5A8` (`1448`) `GlobalProgressionData*`, `+0x5B8` `podvector<int64_t> current_battle_cats`, `+0x640` `podvector<Character*> cat_familiars`, `+0x6D8` `current_node_type`, `+0x6DC` `current_act`, `+0x6E0` `current_chapter`, `+0x6E8` `current_chapter_id`, `+0x70C` `bool house_boss`, `+0x710` `savescum_flag_on_quit`, `+0x714` `bool savescum_took_action`, `+0x715` `bool realsave`.
> - **SQLite save `cats.data` format:** `uint32 uncompressed_size` followed by a raw **LZ4 block** containing `glaiel::SerializeCatData` (version `19`). See `tools/inspect_save.py` and `src/CatDatabase.cs`.

---

## Legacy March 2026 MewgenicsModSdk Snapshot (RVAs STALE — Struct Reference Only)

Extracted from `MewgenicsModSdk.dll` (GameAddressMap + decompiled structs).
Game executable MD5: `86d2d7f9f1267e5d16fad571562a64d3`

---

## RVA CONSTANTS (Function Addresses)

All values are byte offsets from Mewgenics.exe base address.

| Constant | Decimal | Hex | Description |
|---|---|---|---|
| FN_TURN_START | 9300464 | 0x8DE9F0 | TurnStart: fired once per character turn (4474 bytes). RCX = TurnControl ptr |
| FN_TURN_CONTROL_UPDATE | 9295808 | 0x8DD4C0 | Per-frame combat update |
| FN_GET_ACTIVE_FIGHTER | 298816 | 0x048F40 | get_active_fighter(TurnControl*, _, _) -> CombatFighter* |
| FN_APPLY_DAMAGE | 1105104 | 0x10DCD0 | Apply damage to a character |
| FN_STAT_RECOMPUTE | 1049200 | 0x1003F0 | Recompute all derived stats |
| FN_BRAIN_FACTORY | 4001760 | 0x3D0BE0 | AI brain selection |
| FN_DEGRADE_CHECK | 2995088 | 0x2DB390 | Item degradation check |
| FN_HOUSE_UPDATE | 1973424 | 0x1E1AB0 | House screen per-frame update |
| FN_PASS_DAY | 2015936 | 0x1EBE40 | Advance one game day |
| FN_END_DAY_BTN | 2015840 | 0x1EBDE0 | End Day button handler |
| FN_PURCHASE_ITEM | 7956464 | 0x796BF0 | Shop purchase handler |
| FN_REROLL_SHOP_SCAN_START | 3629056 | 0x375800 | Reroll shop scan range start |
| FN_REROLL_SHOP_SCAN_END | 3637248 | 0x377800 | Reroll shop scan range end |
| FN_CAN_ADVANCE | 9358912 | 0x8EC2C0 | Dialog can-advance check |
| FN_TOOLTIP_BUILDER | 8062848 | 0x7B0380 | Tooltip text builder |
| FN_LOAD_LOCKED | 2262832 | 0x228AB0 | Load locked content |
| FN_BREED_CATS | 877328 | 0x0D6310 | breed_cats(CatDB*, momId, dadId, familyTree*, flag) -> char_ptr |
| FN_CATDB_FIND | 872240 | 0x0D4F30 | catdb_find(CatDB*, cat_id) -> char_ptr |
| FN_DELETE_CAT | 872912 | 0x0D51D0 | delete_cat(CatDB*, cat_id) |
| FN_REMOVE_CAT_FROM_GAME | 2080064 | 0x1FBD40 | Full ECS entity cleanup for cat removal |
| FN_CREATE_ENTITY | 9839456 | 0x962360 | glaiel_entity_alloc(house_obj) -> entity_ptr (64 bytes) |
| FN_SPAWN_CAT_ENTITY | 2042880 | 0x1F2C00 | spawn_cat_entity(house_obj, entity_ptr, cat_id_ptr) -> entity_ptr |
| FN_GET_ENTITY_LIST | 709728 | 0x0AD460 | get_entity_list(housePtr, listRef*, 0). Queries ECS (typeId=1091) |
| FN_ENTITY_LIST_RELEASE | 291120 | 0x047130 | entity_list_release(listRef*) |
| FN_GPAK_READ_GON | 392608 | 0x05FDA0 | gpak_read_gon(gpak*, path*, unk, append_mode) -> gon_node* |
| FN_ITEM_DB_LOAD | 8422064 | 0x8082B0 | SpawnDatabase item loader |
| FN_INSERT_ITEM | 3004128 | 0x2DD6E0 | Insert item into inventory |
| FN_REFRESH_ITEMS | 2150384 | 0x20CBF0 | Refresh inventory UI |
| FN_ADD_FURNITURE | 2106720 | 0x202560 | AddFurniture(HouseInventory*, type_name*, check_rare) |
| FN_GET_ANIM_CTRL | 1182064 | 0x120970 | Get animation controller |
| FN_FRAME_UPDATE | 12564512 | 0xBFC420 | Per-frame game update |
| FN_PUSH_BACK | 305728 | 0x04AAC0 | Vector push_back |
| FN_CLEAR_USET | 1917872 | 0x1D4BB0 | Clear unordered_set |
| FN_CLEAR_VEC | 856960 | 0x0D1380 | Clear vector |
| FN_SAVESCUM_HANDLER | 9290656 | 0x8DC3A0 | Steven the cat spawn handler |
| FN_TRY_CLEAN_QUIT | 2700416 | 0x293500 | Savescum penalty popup |

## RVA CONSTANTS (Global Pointers / Static Data)

| Constant | Decimal | Hex | Description |
|---|---|---|---|
| RVA_WORLD_PTR | 20758896 | 0x13CC1F0 | glaiel::MewDirector global pointer |
| RVA_HOUSE_GLOBAL | 20758240 | 0x13CBF60 | House global pointer |
| RVA_INVENTORY_GLOBAL | 20679648 | 0x13B5FE0 | Inventory global pointer |
| RVA_SETTINGS_GLOBAL | 20668624 | 0x13B34D0 | Settings global pointer |
| RVA_GPAK_GLOBAL | 20674688 | 0x13B7880 | GPAK object (direct, NOT a pointer) |
| RVA_ENTITY_POOL_TRASH | 20925936 | 0x13F4DF0 | Entity pool for InventoryTrashDrawers |

---

## COMBAT_CHARACTER (Character+offset)

All offsets from the combat `glaiel::Character` struct pointer.

### Identity & Status
| Field | Offset | Type | Description |
|---|---|---|---|
| CCHAR_NAME | 656 | glaiel::wstring | Display name (UTF-16) |
| CCHAR_IS_PLAYER_CAT | 1161 | byte | Is player cat flag (1=player, 0=enemy) |
| CCHAR_IS_DEAD | 1218 | byte | Dead flag set by Character::Die |
| CCHAR_TYPE | 3316 | int32 | Type enum: 0=enemy, 1=small, 2=boss, 3=cat, 4=object |
| CCHAR_STATIC | 3290 | byte | Static terrain/prop flag (walls, pillars) |
| CCHAR_SPECULATIVE_INANIMATE | 3291 | byte | Inanimate collectible flag (coins, scrap) |
| CCHAR_CHAMPION | 3294 | byte | Champion-tier flag |
| CCHAR_ELITE | 3295 | byte | Elite-tier flag |

### Health & Lives
| Field | Offset | Type | Description |
|---|---|---|---|
| CCHAR_HP | 1200 | int32 | Current HP (runtime) |
| CCHAR_BARRIER_HP | 1204 | int32 | Barrier/shield HP (absorbs before main HP) |
| CCHAR_LIVES | 1208 | int32 | Extra lives (decremented when all HP=0) |
| CCHAR_MAX_HP | 1212 | int32 | Max HP ceiling (used by FN_APPLY_DAMAGE) |

### Base Stats (GON-loaded)
| Field | Offset | Type | Description |
|---|---|---|---|
| CCHAR_STRENGTH | 1440 | int32 | Base STR / melee damage bonus |
| CCHAR_DEXTERITY | 1444 | int32 | Base DEX / ranged damage bonus |
| CCHAR_CONSTITUTION | 1448 | int32 | Base CON / health roll source |
| CCHAR_INTELLIGENCE | 1452 | int32 | Base INT / mana regen source |
| CCHAR_SPEED | 1456 | int32 | Base SPD / movement roll source |
| CCHAR_CHARISMA | 1460 | int32 | Base CHA / mana pool source |
| CCHAR_LUCK | 1464 | int32 | Base LCK / crit chance source |

### Combat Attributes (GON-loaded)
| Field | Offset | Type | Description |
|---|---|---|---|
| CCHAR_BASE_MOVEMENT | 1496 | int32 | Base movement in tiles (default=4) |
| CCHAR_BASE_INITIATIVE | 1500 | int32 | Base initiative (default=0) |
| CCHAR_BASE_MANA_REGEN | 1504 | int32 | Base mana regen per turn |
| CCHAR_BASE_HEALTH_REGEN | 1508 | int32 | Base health regen per turn |
| CCHAR_BASE_MANA | 1520 | int32 | Max mana pool (default=0) |
| CCHAR_BASE_INITIAL_MANA | 1524 | int32 | Starting mana for fight (default=0) |
| CCHAR_BASE_CRIT_CHANCE | 1572 | int32 | Base crit chance (default=-3 enemies, 0 cats) |

### Buffed Stats (Runtime, includes active status buffs)
| Field | Offset | Type | Description |
|---|---|---|---|
| CCHAR_BUFFED_STR | 1776 | int32 | STR with buffs |
| CCHAR_BUFFED_DEX | 1780 | int32 | DEX with buffs |
| CCHAR_BUFFED_CON | 1784 | int32 | CON with buffs |
| CCHAR_BUFFED_INT | 1788 | int32 | INT with buffs |
| CCHAR_BUFFED_SPD | 1792 | int32 | SPD with buffs |

---

## GAME_CHARACTER (char_ptr+offset)

All offsets from the persistent `glaiel::Character` pointer (from CatDB).
This is the out-of-combat cat data structure.

### Identity
| Field | Offset | Type | Description |
|---|---|---|---|
| CHAR_NAME | 24 | glaiel::wstring | Cat name (UTF-16, 32-byte struct) |
| CHAR_NAME_LEN | 40 | uint64 | wstring size (wide char count, +16 within wstring) |
| CHAR_GENDER | 88 | int32 | Biological sex: 0=female, 1=male, 2=bisexual |
| CHAR_CLASS | 3088 | glaiel::string | Class name (e.g. "Warrior") |
| CHAR_LEVEL | 3120 | int32 | Character level |
| CHAR_CAT_ID | 3144 | int64 | Unique cat ID (key in CatDB map) |

### Mutations
| Field | Offset | Type | Description |
|---|---|---|---|
| CHAR_MUT_START | 140 | - | First mutation slot offset |
| CHAR_MUT_STRIDE | 84 | - | Bytes per mutation slot |
| CHAR_MUT_SLOTS | 19 | - | Total slots (13 functional + 6 visual) |

### Combat Shared Offsets
| Field | Offset | Type | Description |
|---|---|---|---|
| CHAR_IS_PLAYER | 1161 | byte | Is player cat flag (same as CCHAR_IS_PLAYER_CAT) |
| CHAR_CURRENT_HP | 1200 | int32 | Current HP (same as CCHAR_HP) |
| CHAR_MAX_HP | 1212 | int32 | Max HP (same as CCHAR_MAX_HP) |
| CHAR_RECOMPUTE_DEPTH | 3764 | int32 | Stat-recompute recursion depth guard |

### Base Stats (int32[7])
| Field | Offset | Type | Description |
|---|---|---|---|
| CHAR_BASE_STATS | 1776 | int32[7] | Base stats: STR, DEX, CON, INT, SPD, CHA, LCK |
| CHAR_BON1_STATS | 1804 | int32[7] | Heredity (bonus1) stats |
| CHAR_BON2_STATS | 1832 | int32[7] | Equipment (bonus2) stats |

### Status & Lifecycle
| Field | Offset | Type | Description |
|---|---|---|---|
| CHAR_DEAD | 1964 | byte | Dead/removed flag (1=skip this cat) |
| CHAR_STATE | 3064 | qword | State bitfield. Low bits: 0=Home, 1=Fighter, 3=Retired |
| CHAR_OLD_FLAG | 3124 | int32 | Old flag (2=old cat, CanBreed=false) |
| CHAR_BIRTH_DAY | 3128 | int32 | Birth day in current_day units |
| CHAR_LAST_PROC_DAY | 3136 | int64 | Last PassDay current_day processed (-1=never) |

### State Bit Flags (for CHAR_STATE)
| Flag | Value | Hex | Description |
|---|---|---|---|
| CHAR_STATE_FLAG_NOT_HOME | 1 | 0x1 | Cat is not at home |
| CHAR_STATE_FLAG_DYING | 4 | 0x4 | Cat is dying |
| CHAR_STATE_FLAG_PENDING_REM | 16 | 0x10 | Pending removal |
| CHAR_STATE_FLAG_NO_BREED | 2097152 | 0x200000 | Breed excluded |

### Abilities (glaiel::string, 32-byte SSO each)
| Field | Offset | Type | Description |
|---|---|---|---|
| CHAR_ATTACK | 2032 | glaiel::string | Attack ability name |
| CHAR_SPELL0 | 2064 | glaiel::string | Spell slot 0 |
| CHAR_SPELL1 | 2096 | glaiel::string | Spell slot 1 |
| CHAR_SPELL2 | 2128 | glaiel::string | Spell slot 2 |
| CHAR_SPELL3 | 2160 | glaiel::string | Spell slot 3 |
| CHAR_PASSIVE0 | 2320 | glaiel::string | Passive ability slot 0 |
| CHAR_PASSIVE1 | 2360 | glaiel::string | Passive ability slot 1 |
| CHAR_DISORDER0 | 2400 | glaiel::string | Disorder slot 0 |
| CHAR_DISORDER1 | 2440 | glaiel::string | Disorder slot 1 |

### Breeding & Genetics
| Field | Offset | Type | Description |
|---|---|---|---|
| CHAR_GENETIC_0 | 3000 | double | Genetic weight vector component 0 |
| CHAR_PARENT_ID | 3032 | int64 | Last breeding partner cat ID (-1=never bred) |
| CHAR_GENETIC_1 | 3040 | double | Genetic weight vector component 1 |
| CHAR_GENETIC_2 | 3048 | double | Genetic weight vector component 2 |
| CHAR_FERTILITY | 3056 | double | Fertility multiplier (mom*dad > 1.0 = possible twins) |
| CHAR_INBREED | 3152 | double | Inbreeding coefficient (0.0-1.0) |

---

## MEWDIRECTOR (MewDirector+offset)

Read via `*(gameBase + RVA_WORLD_PTR)` to get the MewDirector pointer.

| Field | Offset | Type | Description |
|---|---|---|---|
| MEWDIRECTOR_CURRENT_DAY | 1408 | int64 | Current day counter (incremented per PassDay) |
| MEWDIRECTOR_EVENT_DIFFICULTY | 1744 | int32 | World event difficulty counter |
| MEWDIRECTOR_GAME_PHASE | 1752 | int32 | Global game phase enum (5, 8 observed) |
| MEWDIRECTOR_CHAPTER_STATE | 1756 | int32 | Chapter progression: 0=unvisited, 1=entered |
| MEWDIRECTOR_CHAPTER_NUM | 1760 | int32 | Current chapter number / difficulty level |
| MEWDIRECTOR_CHAPTER_NAME | 1768 | glaiel::string | Map/chapter identifier string (32-byte SSO) |
| STATE_COMBAT_TYPE | 1808 | int32 | Combat type: 0=none, 1=battle, 2=houseboss, 3=event |
| MEWDIRECTOR_IN_COMBAT_FLAG | 1812 | byte | Hardware combat flag (set when combat starts) |
| MEWDIRECTOR_IS_PRODUCTION_SAVE | 1813 | byte | 1=production/campaign save, 0=test/dev |
| STATE_LOCKED_CONTENT | 56 | - | Offset to locked_content sub-struct |

### Locked Content Sub-struct (from STATE_LOCKED_CONTENT base)
| Field | Offset | Type | Description |
|---|---|---|---|
| LC_UNLOCKED_CLASSES | 192 | - | Unlocked classes collection |
| LC_LOCKED_ABILITIES | 816 | - | Locked abilities collection |
| LC_LOCKED_PASSIVES | 880 | - | Locked passives collection |
| LC_LOCKED_ITEMS | 944 | - | Locked items collection |
| LC_LOCKED_BOSSES | 1008 | - | Locked bosses collection |

### World Lists (from world_ptr / MewDirector)
| Field | Offset | Type | Description |
|---|---|---|---|
| OFF_WORLD_PETLIST_COUNT | 1468 | int32 | Count of entries in world petList |
| OFF_WORLD_PETLIST_PTR | 1472 | nint | Pointer to petList array |
| OFF_WORLD_CATLIST2_COUNT | 1604 | int32 | Count in secondary catId list |
| OFF_WORLD_CATLIST2_PTR | 1608 | nint | Pointer to secondary catId list |

---

## HOUSE (House+offset)

Read via `*(gameBase + RVA_HOUSE_GLOBAL)` to get the House pointer.

| Field | Offset | Type | Description |
|---|---|---|---|
| HOUSE_CALENDAR_DAY0 | 8 | int32 | Per-save calendar seed (constant, not incremented) |
| HOUSE_ABS_DAY | 28 | int32 | Absolute total day counter since epoch (never resets) |
| HOUSE_FOOD | 176 | int32 | Food counter |
| HOUSE_DEBOUNCE | 176 | byte | EndDay debounce flag (must be 0 before FN_END_DAY_BTN) |
| HOUSE_GOLD | 180 | int32 | Gold counter (shop currency) |
| HOUSE_BLANK_COLLARS | 184 | int32 | Blank collar count |
| HOUSE_STORAGE_EXPANSION | 188 | int32 | Storage expansion level (0-7) |

### HouseInventory Furniture Array
| Field | Offset | Type | Description |
|---|---|---|---|
| HOUSE_FURNITURE_CAP | 56 | int32 | Furniture array capacity (allocated slots) |
| HOUSE_FURNITURE_COUNT | 60 | int32 | Current furniture count (array length) |
| HOUSE_FURNITURE_PTR | 64 | nint | Furniture array base pointer (FurniturePieceEntry*[]) |

---

## TURNCONTROL (TurnControl+offset)

### Pointer Chain to Fighter List

```
TurnControl (RCX from FN_TURN_START)
  |
  +-- *(tc + 24)           = ctx (combat context ptr)         TC_CTX_OFFSET = 24
       |
       +-- *(ctx + 8)      = entity                           TC_ENTITY_OFFSET = 8
            |
            +-- *(entity + 32) = state_blk                    TC_STATE_BLOCK_OFFSET = 32
                 |
                 +-- *(state_blk + 8048) = char_list          TC_FIGHTER_LIST_OFFSET = 8048
                      |
                      +-- *(char_list + 12) = count (int32)   TC_FIGHTER_COUNT_OFFSET = 12
                      +-- *(char_list + 16) = data (ptr)      TC_FIGHTER_DATA_OFFSET = 16
                           |
                           +-- Character*[count] at 8-byte stride
```

### Direct TurnControl Fields
| Field | Offset | Type | Description |
|---|---|---|---|
| TC_CTX_OFFSET | 24 | ptr | Combat context pointer |
| TC_ENTITY_OFFSET | 8 | ptr | Entity pointer (within context) |
| TC_STATE_BLOCK_OFFSET | 32 | ptr | Battle-state block pointer (within entity) |
| TC_FIGHTER_LIST_OFFSET | 8048 | ptr | Fighter list container (within state block) |
| TC_FIGHTER_COUNT_OFFSET | 12 | int32 | Character count (within fighter list) |
| TC_FIGHTER_DATA_OFFSET | 16 | ptr | Character* data pointer (within fighter list) |
| TURN_CTRL_SPEED | 376 | - | Combat speed multiplier |
| TurnCount | 344 (0x158) | int32 | Turn counter (increments per character turn) |

---

## FURNITURE (FurniturePieceEntry+offset)

sizeof(FurniturePieceEntry) = 104 bytes

| Field | Offset | Type | Description |
|---|---|---|---|
| TypeId | 0 | int64 | Unique auto-incremented ID |
| TypeName | 8 | glaiel::string (32B) | Furniture GON key (e.g. "set_junk_tv") |
| SubName | 48 | glaiel::string (32B) | Room name (e.g. "Floor1_Large") or empty if in pile |
| PosX | 80 | double | X position (NaN = inventory pile) |
| PosY | 88 | double | Y position (NaN = inventory pile) |
| Rotation | 96 | int32 | Rotation/variant index (0-6) |

---

## ENTITY (NpcMapEntity+offset)

| Field | Offset | Type | Description |
|---|---|---|---|
| OFF_ENTITY_CAT_ID | 128 | int64 | Cat ID within entity |
| OFF_ENTITY_ACTIVE | 136 | byte | Active flag: 1=live, 0=destroyed |

---

## CATDB TRAVERSAL OFFSETS

CatDB is a linked-list map from cat_id to Character*.

```
world_ptr
  |
  +-- *(world_ptr + OFF_CATDB)           = catdb_ptr          OFF_CATDB = 1432
       |
       +-- *(catdb_ptr + OFF_SENTINEL)   = sentinel_node      OFF_SENTINEL = 240
            |
            +-- follow linked list nodes:
                 node + NODE_CAT_ID  = cat_id (int64)         NODE_CAT_ID = 16
                 node + NODE_CHAR_PTR = char_ptr (ptr)        NODE_CHAR_PTR = 24
```

| Constant | Value | Description |
|---|---|---|
| OFF_CATDB | 1432 | world_ptr -> CatDatabase pointer |
| OFF_SENTINEL | 240 | catdb_ptr -> sentinel node of linked list |
| NODE_CAT_ID | 16 | node -> cat_id (int64) |
| NODE_CHAR_PTR | 24 | node -> Character* (char_ptr) |

---

## STRUCT SIZES & STRIDES

| Constant | Value | Description |
|---|---|---|
| FurniturePieceEntry size | 104 bytes | Full furniture entry struct |
| CHAR_MUT_STRIDE | 84 bytes | Per mutation slot |
| CHAR_MUT_SLOTS | 19 | Total mutation slots (13 functional + 6 visual) |
| ITD_BLOCK_SIZE | 216 bytes | InventoryTrashDrawer pool block size |
| Fighter list stride | 8 bytes | Character* pointer array stride |
| glaiel::string | 32 bytes | SSO string (inline if <= 15 chars) |
| glaiel::wstring | 32 bytes | SSO wide string (inline if <= 7 wchars) |
| GonObject size | 176 bytes (0xB0) | Native GON node struct |

---

## ANIMATION / SPEED CONTROL

| Constant | Value | Description |
|---|---|---|
| TURN_CTRL_SPEED | 376 | Combat speed multiplier (in TurnControl) |
| ANIM_CTRL_SPEED | 80 | Animation speed (in animation controller) |

---

## COMBATFIGHTER OFFSETS (from FN_GET_ACTIVE_FIGHTER return value)

| Field | Offset | Type | Description |
|---|---|---|---|
| Level | 0x120 (288) | - | Fighter level |
| HP | 0x16C (364) | - | Current HP |
| MaxHP | 0x17C (380) | - | Maximum HP |
| Stats | 0x190 (400) | - | Stats array (stride=8) |
