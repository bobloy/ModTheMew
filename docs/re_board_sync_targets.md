# Board, Tile, TurnAction & `.lvl` Reverse-Engineering Reference

Verified on **2026-12-27** against installed Steam `Mewgenics.exe` (`v1.1.21239`, buildid `25143593`, `22,019,072` bytes, SHA256 `4127CD6A792AE528BCA6F65A8873DD61789591937D87656C2B586A5E30EB77EA`, ImageBase `0x140000000`), CodeView/PDB-reconstructed headers (`TurnAction.h`, `TurnControl.h`, `TacticsGrid.h`, `TacticsTile.h`, `TacticsObject.h`, `Level.h`, `LevelResource.h`, `Character.h`, `Ability.h`, `DamageInstance.h`), and all **127** unpacked battle `.lvl` files in `resources.gpak` (`levels/*.lvl`).

---

## 1. `glaiel::TurnAction` (`sizeof = 0x88`) Layout & Portable Action Injection

### 1.1 Exact Field Offsets (`TurnAction.h` + `TurnAction::operator=` @ RVA `0x034CB0`)

| Offset | Size | C++ Type | Field | Notes |
|---|---|---|---|---|
| `+0x00` | `4` | `TurnAction::Kind` (`int32`) | `kind` | `0 = NONE`, `1 = WAITING`, **`2 = ABILITY`**, **`3 = END_TURN`**, `4 = END_TURN_MANUAL`, `5 = RUN_AWAY`, `6 = ROUND_UPKEEP`, `7 = CUSTOM` |
| `+0x04` | `4` | *(padding)* | — | Aligns `ability` to 8 bytes |
| `+0x08` | `8` | `glaiel::Ability*` | `ability` | Live local `Ability*` on `source` (`0` for `END_TURN`; **`*(nint*)(actor + 0xD0)` for Move**; **`*(nint*)(actor + 0xD8)` for BasicAttack**; `+0xE0` Bonus; `+0xE8` Spells; `+0x408` Equipment) |
| `+0x10` | `4` | `int32` | `tile.x` | Target board column (`0 .. grid.width - 1`) |
| `+0x14` | `4` | `int32` | `tile.y` | Target board row (`0 .. grid.height - 1`) |
| `+0x18` | `4` | `int32` | `orientation.x` | Aim / directional vector X (`-1, 0, 1`; `0` for `END_TURN`) |
| `+0x1C` | `4` | `int32` | `orientation.y` | Aim / directional vector Y (`-1, 0, 1`; `0` for `END_TURN`) |
| `+0x20` | `8` | `glaiel::Character*` | `source.ptr` | First half of `glaiel::Ref<Character> source` (`16` bytes) |
| **`+0x28`** | **`8`** | **`uint64`** | **`source.token`** | **Second half of `glaiel::Ref<Character>`: MUST equal `*(ulong*)(actorPtr - 8)`** (pool safe-pointer generation ID!) |
| `+0x30` | `1` | `bool` | `no_cost` | `1` bypasses mana/move/act point cost checks in `Character::DoAction` (`0x10E5E1`) |
| `+0x31` | `1` | `bool` | `prime_trigger` | Primed delayed-ability execution flag |
| `+0x32` | `1` | `bool` | `is_chain` | Chained follow-up action flag |
| `+0x33` | `1` | `bool` | `even_if_dead` | Allow execution when `actor->dead` (`+0x4C2`) is non-zero |
| `+0x34` | `1` | `bool` | `force_display_name` | Force ability banner popup |
| `+0x35` | `1` | `bool` | `auto_recompute_target` | Recompute target tile at cast time |
| `+0x36` | `1` | `bool` | `respect_prime_when_nocost` | Keep prime behavior even when `no_cost == 1` |
| `+0x37` | `1` | `bool` | `intentional` | `1` for player/AI committed decisions (as opposed to passive triggers) |
| `+0x38` | `4` | `int32` | `additional_data` | Auxiliary ability payload (`0` default) |
| `+0x3C` | `4` | *(padding)* | — | Aligns `CustomAction` to 8 bytes |
| `+0x40` | `64` (`0x40`) | `std::function<void()>` | `CustomAction` | MSVC x64 `_Func_class<void>`: inline storage `+0x40..+0x77`, **`_Mystorage._Ptrs[7]` (`_Func_base*`) at `+0x78`** (`0` when empty!) |
| `+0x80` | `4` | `TurnAction::Animate` (`int32`) | `animate` | `0 = DEFAULT`, `1 = ANIMATE`, `2 = IMMEDIATE` |
| `+0x84` | `4` | *(padding)* | — | Struct tail alignment -> **`sizeof(TurnAction) = 0x88` (`136` bytes)** |

### 1.2 `TurnAction::Kind` Semantics for Real Movement, Basic Attack, Spells, and EndTurn

Disassembly of `TurnControl::QueueAction` (`RVA 0x8E3870`), `TurnControl::DoAction` (`RVA 0x8E4DE0`), and `Character::DoAction` (`RVA 0x10E550`) proves:

1. **`Kind = 1` is `WAITING`, NOT Movement:**
   - `TurnControl::QueueAction` begins with `cmp dword ptr [rdx], 1; jbe 0x1408E3909` (`0x8E388C`). Any `TurnAction` with `kind <= 1` (`NONE = 0` or `WAITING = 1`) is **discarded immediately** and never queued.
2. **Real Movement uses `Kind = 2` (`ABILITY`) with `ability = *(nint*)(actorPtr + 0xD0)` (`Character::move`):**
   - `Character + 0xD0` holds the unit's `glaiel::MoveAbility*` (subclass of `glaiel::Ability`).
   - Inside `Character::DoAction` (`0x10E94F..0x10E958`), the engine checks `if (current_ability == this->move) this->basic_moves_used++` (`+0xD3C`) and triggers pathfinding + movement animation + tile step callbacks cleanly through `Ability::trigger`.
   - Set `kind = 2`, `ability = *(nint*)(actorPtr + 0xD0)`, `tile = (destX, destY)`, `orientation = (orientX, orientY)`, `intentional = 1`.
3. **Basic Attack & Spells/Items also use `Kind = 2` (`ABILITY`):**
   - Basic Attack: `ability = *(nint*)(actorPtr + 0xD8)` (`Character::attack`; increments `basic_attacks_used` at `+0xD40`).
   - Bonus Ability: `ability = *(nint*)(actorPtr + 0xE0)`.
   - Spells: `Character + 0xE8` (`count` at `+0xEC`, `Ability**` at `+0xF0`).
   - Equipment (Weapon/Trinket): `Character + 0x408..+0x410` (`std::vector<EquipmentAbilityBinding>`, stride `0x50`, `Ability*` at `entry + 0x28`).
   - Name lookup: `CatSpawner.FindAbilityByName(actorPtr, gonName)` -> `ActionCodec.TryResolveLiveAbility(actorPtr, action, out abilityPtr)`. **Never** transmit or trust raw `Ability*` heap pointers over the network.
4. **EndTurn uses `Kind = 3` (`END_TURN`):**
   - Handled directly in `TurnControl::DoAction` (`0x8E4E44..0x8E4EB8`): validates `source` (or active `TurnControl->current_turn` at `+0x68`), calls `Character::EndTurn` (`RVA 0x10BC60`), and clears `TurnControl + 0x68 = 0` so `TurnControl::update` advances to the next unit. (`Kind = 4` `END_TURN_MANUAL` routes through `Character::DoAction` @ `0x10E9C3`.)

### 1.3 Critical ABI & Safety Caveats When Calling `TurnControl::QueueAction` (`EnqueueAction`)

`void TurnControl::QueueAction(TurnAction arg0)` (`RVA 0x8E3870`, `RCX = TurnControl*`, `RDX = TurnAction*` **by-value, callee-destroyed**):

1. **Zero-Initialize All `0x88` Bytes (`+0x78` `std::function` Destructor Hazard):**
   - Before `QueueAction` returns (`0x8E3909..0x8E3922`), it destroys the by-value `arg0.CustomAction` (`+0x40`):
     `rcx = *(nint*)(ta + 0x78); if (rcx != 0) (*(*(nint**)rcx + 0x20))(rcx, rcx != ta + 0x40);`
   - Always allocate with `byte* ta = stackalloc byte[0x88]; NativeMemory.Clear(ta, 0x88);` so `*(nint*)(ta + 0x78) == 0`. Uninitialized stack bytes at `+0x78` will cause an immediate access violation.
2. **Populate Both `source.ptr` (`+0x20`) AND `source.token` (`+0x28`):**
   - For `Kind == 2` (`ABILITY`), `TurnControl::DoAction` (`0x8E5433..0x8E5448`) executes:
     ```cpp
     Character* actor = ta->source.ptr;               // [ta + 0x20]
     if (!actor) return;
     if (*(uint64_t*)((byte*)actor - 8) != ta->source.token) return; // [ta + 0x28] !!
     if (actor->obj->pending_removal) return;         // [actor->obj + 0x60]
     actor->DoAction(*ta, false);
     ```
   - Leaving `ta + 0x28` as `0` causes `TurnControl::DoAction` to reject `Ref<Character>` validation and **silently drop** the queued ability/move! Always guard `ModTheMewCore.IsReadablePub(actorPtr - 8, 8)` and write:
     ```csharp
     *(nint*)(ta + 0x20) = actorPtr;
     *(ulong*)(ta + 0x28) = *(ulong*)(actorPtr - 8);
     ```
3. **`PlayerBrain` Coordination vs Direct `EnqueueAction`:**
   - When `actorPtr` is driven by a `PlayerBrain` currently polling `PlayerBrain::OnRequestAction` (`*(byte*)(brain + 0x3D0) != 0`), queueing into `SyncEngine.QueueInjectedActionPtr` lets `VsHooks.PlayerRequestActionDetour` return the `TurnAction` directly from `OnRequestAction` (where `Brain::RequestAction` stamps `source` and clears `PlayerBrain::requested_choice` cleanly).
   - If calling `EnqueueAction` directly during a `PlayerBrain` turn, ensure the unit is turn-locked (`SyncEngine.IsControlLocked`) or clear `PlayerBrain + 0x3D0` (`requested_choice = 0`) so local UI polling cannot submit a conflicting action.

### 1.4 Deterministic Soak-Test Damage Path (`Character::ReceiveDamage` @ RVA `0x110120`)

To deterministically exercise `combat.receiveDamage` -> HP deduction -> `Character::Die` (`0x115070`) -> `combat.characterDie` -> `VsArena.OnCharacterDied` / `vs.matchEnded` without UI mouse clicks or miss/crit RNG variance:

- Call `GameResolver.CharacterReceiveDamage` (`void Character::ReceiveDamage(const DamageInstance& dmg)`, `RCX = targetCharPtr`, `RDX = (nint)dmg`) on the main thread with a stack-allocated, zeroed `0x150`-byte `DamageInstance`:
  - `*(nint*)(dmg + 0x00) = attackerTobjPtr;` (`attackerPtr != 0 ? *(nint*)(attackerPtr + 0x60) : 0`)
  - `*(double*)(dmg + 0x40) = 1.0;` (`accuracy = 1.0`)
  - `*(double*)(dmg + 0x48) = 0.0;` (`crit_chance = 0.0`)
  - `*(double*)(dmg + 0x50) = 1.5;` (`crit_multiplier = 1.5`)
  - `*(byte*)(dmg + 0x59) = 0x40;` (`exists = 1`, `can_backstab = 0`)
  - `*(byte*)(dmg + 0x5A) = 0x50;` (`cant_miss = 0x10 | force_no_knockback = 0x40`)
  - `*(byte*)(dmg + 0x5B) = 0x00;` (`speculative = 0` — ensures real damage & `Phase5Hooks` event emission)
  - `*(byte*)(dmg + 0x5D) = 0x80;` (`is_specified_as_damage = 1`)
  - `*(int*)(dmg + 0x88) = 2;` (`BackstabMode::NONE = 2`)
  - `*(int*)(dmg + 0x8C) = 1;` (`DamageInstance::Type::PHYSICAL = 1`)
  - `*(int*)(dmg + 0x90) = damageAmount;` (`damage`)
  - `*(int*)(dmg + 0x9C) = targetTileX; *(int*)(dmg + 0xA0) = targetTileY;`
  - **`*(int*)(dmg + 0xC0) = 4;`** (`statuses` `PodBufferPreallocated<StatusApplication, 4>` inline capacity, verified in copy ctor @ `RVA 0x0481CF`; `count` at `+0xC4` remains `0`).

---

## 2. `glaiel::TacticsGrid` (`Board`), `TacticsGridCell`, `TacticsObject` & `TacticsTile` Layout

### 2.1 `TacticsGrid` (`sizeof = 0x1E8`, `ComponentTypeId = 1989`)

Reached from any live `Character*` via `*(nint*)(charPtr + 0x80)` (`Character::grid`) or from `Level*` via `*(nint*)(levelPtr + 0x58)` (`Level::grid`). Verified from `TacticsGrid.h`, `TacticsGrid::MoveObject` (`RVA 0x8AAA80`), and `TacticsGrid::RemoveObject` (`RVA 0x8AAE80`):

| Offset | Size | C++ Type | Field | Notes |
|---|---|---|---|---|
| `+0x00..+0x37` | `0x38` | `glaiel::Component` | *(base)* | `+0x18` `Entity*`, `+0x20` `Scene*` |
| `+0x38` | `0x28` | `std::queue<iVec2D>` | `queue` | BFS scratch queue |
| `+0x60` | `0x28` | `std::queue<TileConductiveGroupIndex>` | `cqueue` | Conductive flood-fill queue |
| `+0x88` | `4` | `int32` | `width` | Logical board width (typically `10`) |
| `+0x8C` | `4` | `int32` | `depth` | Logical board height/depth (typically `10`) |
| `+0x90` | `1` | `bool` | `tile_damage_disabled` | Suppresses tile hazard damage when `1` |
| `+0x98` | `8` | `int64` | `changed_id` | Monotonic counter incremented on every object move/add/remove |
| `+0xA0` | `8` | `int64` | `tiles_changed_id` | Monotonic counter incremented whenever a `TacticsTile` (`tobj+0xA0 != 0`) moves/adds/removes |
| `+0xA8` | `8` | `int64` | `auras_changed_id` | Monotonic aura change counter |
| **`+0xB0`** | **`8`** | **`TacticsGridCell*`** | **`grid.data`** | Row-major array of `grid.width * grid.height` cells (**stride = `0x10` bytes**): `cell = data + (y * grid_width + x) * 0x10` |
| **`+0xB8`** | **`4`** | **`int32`** | **`grid.width`** | Allocated `dynamic_grid` column count (`cmp x, [grid + 0xB8]`) |
| **`+0xBC`** | **`4`** | **`int32`** | **`grid.height`** | Allocated `dynamic_grid` row count (`cmp y, [grid + 0xBC]`) |
| `+0xC0` | `0x10` | `dynamic_grid<AuraGridCell>` | `aura_grid` | `+0xC0` `AuraGridCell*`, `+0xC8` `int32 w`, `+0xCC` `int32 h` (stride `0x10`) |
| `+0xD0` | `0x10` | `dynamic_grid<bool>` | `previously_occupied_tiles` | `+0xD0` `byte*`, `+0xD8` `int32 w`, `+0xDC` `int32 h` (stride `1`) |
| `+0xE0` | `0x10` | `dynamic_grid<bool>` | `ai_danger_zones` | `+0xE0` `byte*`, `+0xE8` `int32 w`, `+0xEC` `int32 h` (stride `1`) |
| `+0xF0` | `0x18` | `dynamic_grid<TileChangeLoopInfo>` | `tile_history` | Stride `0x18` |
| `+0x100` | `0x10` | `CustomVec<Passive*>` | `global_auras` | Global board passives |
| `+0x110` | `1` | `bool` | `conductive_groups_dirty` | Set to `1` when conductive objects/tiles change |
| `+0x118` | `0x10` | `dynamic_grid<TileConductiveGroupInfo>` | `conductive_groups` | Stride `2` (`byte tile`, `byte character`) |
| `+0x158` | `4` | `int32` | `low_grav_boost` | Knockback/jump modifier |
| `+0x1B8` | `0x18` | `std::vector<std::string>` | `active_weather` | Active weather names |

### 2.2 `TacticsGridCell` (`sizeof = 0x10`), `TacticsObject` (`sizeof = 0x160`), & `TacticsTile` (`sizeof = 0x138`)

- **`TacticsGridCell` (`data + (y * grid_width + x) * 0x10`, `sizeof = 0x10`):**
  - `+0x00`: `int32 capacity`
  - `+0x04`: `int32 count`
  - `+0x08`: `TacticsObject** objects` (`objects[0 .. count - 1]`)
- **`TacticsObject` (`sizeof = 0x160`, `ComponentTypeId = 1990`):**
  - `+0x18`: `Entity* entity`, `+0x20`: `Scene* scene`, `+0x38`: `TacticsGrid* grid`, `+0x40`: `Transform* transform`
  - `+0x48`: `iVec2D position` (`int32 x` @ `+0x48`, `int32 y` @ `+0x4C`)
  - `+0x60`: `bool pending_removal`
  - **`+0x61`: `bool blocking`** (blocks ground movement/placement)
  - `+0x62`: `bool conductive`, `+0x63`: `bool flying`, **`+0x64`: `bool tall`** (blocks line-of-sight), `+0x66`: `bool phasing`, `+0x67`: `bool ignore_tiles`
  - `+0x70`: `uint8 layer` (`TacticsLayer`)
  - **`+0x98`: `Character* character`** (non-null for cats, enemies, AND static/interactive obstacles like `Rock`, `Boulder`, `Static1x1A`, `StaticTallA`, where `Character + 0xCDA` `static_object == 1`, `Character + 0xCD9` `inanimate == 1`, or `Character + 0xCF4` `character_type == 4`)
  - **`+0xA0`: `TacticsTile* tile`** (non-null for floor/hazard tile entities like `WaterTile`, `GrassTile`, `RockTile`, `FireTile`, `BrambleTile`, `RoadTile`)
- **`TacticsTile` (`sizeof = 0x138`, `ComponentTypeId = 1992`):**
  - `+0x38`: `TacticsObject* obj`, `+0x40`: `TacticsGrid* grid`
  - **`+0x48`: `RendererIso* renderer`**, **`+0x50`: `RendererIso* front_renderer`**, **`+0x58`: `RendererIso* renderer_borders`**
  - `+0x78`: `int32 enter_cost`, `+0x7C`: `int32 exit_cost`, `+0x80`: `int32 desire_cost`
  - **`+0xB0`: `bool sunken_level`** (`1` on `WaterTile` / sunken pits)
  - **`+0xB2`: `bool tall`** (`1` on `TallGrassTile` / `TallFlowerTile`)
  - `+0xF0`: `std::string tooltip_name`
  - `+0x130`: `uint64 elements` (`ElementList` bitmask: `Water = 1ULL << 3`, `Fire = 1ULL << 2`, `Grass = 1ULL << 4`, `Ice = 1ULL << 5`, `Rock = 1ULL << 9`, `Poison = 1ULL << 11`, `LesserWater = 1ULL << 37`)

### 2.3 Live Tile & Obstacle Mutation Safety (Avoiding GPU / `RendererIso` Desync)

- **Why raw `TacticsGridCell` / `TacticsTile` field writes are unsafe:** Every `TacticsTile` is a full ECS `Entity` owning up to **three `RendererIso*` components** (`+0x48`, `+0x50`, `+0x58`) registered in `Scene` render buckets with precomputed neighbor border frames (`CalcBorders` / `RefreshNeighborBorders`), plus conductive group caches (`+0x118`). Overwriting `TacticsGridCell` pointers or mutating `TacticsTile` flags directly leaves orphaned `RendererIso` draw packets and stale border meshes.
- **Verified Safe Main-Thread Mechanism (`ArenaMapLoader.ApplyArenaLayout`):**
  1. **Obstacle Clearing (`TacticsObjectSafeDestroy` + `ComponentDestroy`):** Enumerate `TacticsGridCell` objects across `(0..gridW-1, 0..gridH-1)`, identify non-player static/inanimate prop entities (`tobj->character != 0`, `!is_player_cat`, and `character_type == 4 || static_object || inanimate`), and invoke `TacticsObjectSafeDestroy(tobj, 0)` (`RVA 0x832B80`) followed by `ComponentDestroy(tobj)` (`RVA 0x94EBA0`). Disassembly confirms `SafeDestroy` unregisters `tobj` from `TacticsGridCell`, increments `changed_id` (`+0x98`), marks conductive caches dirty, and `ComponentDestroy` unregisters every `RendererIso` / `Transform` / `Character` component on the `Entity` for clean end-of-frame `Scene` GC.
  2. **Ground Tile Avoidance for Spawns:** Leave existing floor `TacticsTile` border meshes intact, while `GetSymmetricSpawns` inspects `TacticsGridCell` (`tobj->blocking` at `+0x61` and `tile->sunken_level` at `+0xB0`) so neither P1 nor mirrored P2 spawns ever land on sunken water or immovable hazards.
  3. **Symmetric Cover Spawning (`SpawnCharacter` + `TacticsMove` + `EntityStart`):** Spawn mirrored `1x1` static cover props (`"StaticTallA"` or `"Rock"`, `<= 15`-char SSO `std::string`) via `GameResolver.SpawnCharacter(0, &defSso, scenePtr)` (`RVA 0x7ACF70`), clear `*(byte*)(chr + 0xDF4) = 0` (`auto_position_on_start = false`) and `*(byte*)(chr + 0x365) = 0` (`kill_required = false`), place with `TacticsMove(tobj, packedTile, 1, 1)` (`suppressCallbacks = true, syncTransform = true`), and call `EntityStart(entity)` while saving/restoring `TLS+0x178` RNG state so simulation determinism is untouched.

---

## 3. Exact `Mewgenics` `.lvl` Binary Format (`LevelResource::decode` @ RVA `0x376230`)

Verified with **0 errors across all 127/127 unpacked `.lvl` files** in `game/unpacked/levels/*.lvl` (`123` v2 files, `4` v1 files; all `10x10`). Mewgenics `.lvl` files are **little-endian binary `glaiel::LevelResource` streams** (not GON text), and this exact binary structure is what both `Mewgenics.exe` and community `.lvl` editors (LitterBox) read and write:

| Section | Type / Layout | Byte Size | Description |
|---|---|---|---|
| **1. Fixed Header** | `int32 version` | `4` | Format version (`2` standard; `1` legacy) |
| | `int32 width` | `4` | Grid width in tiles (`10` across all 127 base-game levels) |
| | `int32 height` | `4` | Grid height in tiles (`10` across all 127 base-game levels) |
| | `int32 nlayers` | `4` | Number of tile layers (`1`) |
| | `int32 nspawns` | `4` | Number of spawn records (`>= 0`) |
| | `int32 camx, camy, camw, camh` | `16` | Camera bounds (`0, 0, width, height`) |
| **2. GON Refs** | `int32 len1` + `char[len1]` | `4 + len1` | `spawn_file` ASCII (no NUL; `len1 = 10`, `"spawns.gon"`) |
| | `int32 len2` + `char[len2]` | `4 + len2` | `tiles_file` ASCII (no NUL; `len2 = 9`, `"tiles.gon"`) |
| **3. Reserved Skip** | `uint32 reserved0, reserved1` | **`8`** | Two `ByteStream::skip(4)` calls (`0x3764B2..0x3764C9`), always `00 00 00 00 00 00 00 00` |
| **4. Tile Layers** | `nlayers * height * width` cells (row-major: `y = 0..height-1`, `x = 0..width-1`) | `2 * W * H` (+ random) | Each cell begins with `uint16 tile_id` (`data/tiles.gon` ID). If `tile_id != 0xFFFF`, cell is 2 bytes. If `tile_id == 0xFFFF`, followed by `uint8 count`, `uint8 flags`, and `count * (uint16 option_id, uint16 weight)` (`2 + 4 * count` extra bytes). |
| **5. Spawns** | `nspawns` records | `8 * nspawns` (+ random) | Each record is `uint16 x`, `uint16 y`, `uint16 spawn_id` (`data/spawns.gon` ID), `uint8 wave_or_flag`, `uint8 pad0` (`bs.read_pos++` @ `0x376CA8`). If `spawn_id == 0xFFFF`, followed by `uint8 count`, `uint8 rand_flag`, and `count * (uint16 option_id, uint16 weight)`. |
| **6. EOF Footer** | `int32 footer_zero` | **`4`** | Trailing `00 00 00 00` present in 127/127 official `.lvl` files. |

### Key Verified IDs in `data/tiles.gon` and `data/spawns.gon`

- **Tiles (`data/tiles.gon`):** `0 = Empty` (default walkable ground), `1 = WaterTile` (sunken water), `2 = Grass`, `3 = Tall Grass`, `4 = FireTile`, `5 = IceTile`, `6 = LavaTile`, `7 = MetalTile`, `8 = RockTile`, `19 = DirtTile`, `21 = RoadTile`, `22 = BrambleTile`, `23 = FlowerTile`.
- **Spawns (`data/spawns.gon`):** `1 = PlayerSpawn` (`utility PlayerSpawn`), `5000 (0x1388) = Rock` (interactive 1x1 cover), `5003 (0x138B) = StaticTallA` (1x1 tall LOS-blocking pillar/pole), `5016 (0x1398) = Static1x1A` (1x1 static rubble), `5017 (0x1399) = Static1x1B` (1x1 static bricks), `5031 (0x13A7) = Boulder`, `5050 (0x13BA) = LabSupportPillar`.
