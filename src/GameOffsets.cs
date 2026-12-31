using System;

namespace ModTheMew;

/// <summary>
/// Dual-version (Mewgenics v1.1.21239 + v1.2 beta buildid 27561992) runtime struct offsets
/// and dynamic MSVC x64 RTTI Component TypeID helpers.
///
/// Every offset below was proven directly from side-by-side disassembly of
/// v1.1 (`ts=0x6A9C51E5`) and v1.2 (`ts=0x6B28A4D1`) machine code.
/// </summary>
public static class GameOffsets
{
    // ── Dynamic MSVC x64 RTTI Component TypeIDs ──────────────────────
    // v1.1 -> v1.2 verified shifts:
    //   House:         1094 -> 1096
    //   MainMenu:      1243 -> 1246
    //   MewDirector:   1292 -> 1295
    //   TacticsObject: 1990 -> 1998
    //   TurnControl:   2133 -> 2141
    //   Passive:       1414 -> 1417
    //   Status:        1838 -> 1845
    //   Level:         1214 -> 1217
    //   PauseMenu:     1460 -> 1464
    //   PlayerBrain:   1491 -> 1496
    //   Character:      505 ->  505 (unchanged, resolved dynamically for future-proofing)

    public const int TYPEID_CHARACTER_V11    = 505;
    public const int TYPEID_PLAYER_BRAIN_V11 = 1491;

    private static readonly object _rttiLock = new();

    public static int TypeIdCharacter
    {
        get
        {
            lock (_rttiLock)
                return GameResolver.ResolveComponentTypeId(".?AVCharacter@glaiel@@", TYPEID_CHARACTER_V11);
        }
    }

    public static int TypeIdPlayerBrain
    {
        get
        {
            lock (_rttiLock)
                return GameResolver.ResolveComponentTypeId(".?AVPlayerBrain@glaiel@@", TYPEID_PLAYER_BRAIN_V11);
        }
    }

    /// <summary>
    /// Byte offset into `Scene.ComponentLists` (`Scene+0x18`) and `Scene.CachedActiveComponentLists`
    /// (`Scene+0x20`) for `Character` (`505 * 0x10 = 0x1F90` on both v1.1 and v1.2).
    /// </summary>
    public static int SceneCharListOffset => TypeIdCharacter * 0x10;

    // ── Adventure Inventory (`MewDirector + 0x588`) ──────────────────
    // v1.1 `Inventory::Save` (0x2E1BF0) & ctor (0x3C91F0): sizeof = 0x158 (344 B), 4 buckets:
    //   0x38 (56)  backpack, 0x78 (120) storage, 0xB8 (184) trash, 0xF8 (248) equipped;
    //   0x148 (328) coins, 0x14C (332) food, 0x150 (336) furniture boxes.
    // v1.2 `Inventory::Save` (0x2EEDA0) & ctor (0x3E0780): sizeof = 0x198 (408 B, +0x40), 5 buckets:
    //   0x38 (56)  backpack (unchanged),
    //   0x78 (120) storage (unchanged),
    //   0xB8 (184) trash (unchanged),
    //   0xF8 (248) butchstorage (NEW in v1.2: "inventory_butchstorage"),
    //   0x138 (312) equipped (+0x40),
    //   0x188 (392) coins (+0x40), 0x18C (396) food (+0x40), 0x190 (400) furniture boxes (+0x40).

    public const int INV_BUCKET_BACKPACK         = 0x038; // 56  (v1.1 & v1.2)
    public const int INV_BUCKET_STORAGE          = 0x078; // 120 (v1.1 & v1.2)
    public const int INV_BUCKET_TRASH            = 0x0B8; // 184 (v1.1 & v1.2)
    public const int INV_BUCKET_BUTCHSTORAGE_V12 = 0x0F8; // 248 (v1.2 only)

    public const int INV_BUCKET_EQUIPPED_V11     = 0x0F8; // 248 (v1.1)
    public const int INV_BUCKET_EQUIPPED_V12     = 0x138; // 312 (v1.2, +0x40)

    public const int INV_ADV_COINS_V11           = 0x148; // 328 (v1.1)
    public const int INV_ADV_COINS_V12           = 0x188; // 392 (v1.2, +0x40)

    public const int INV_ADV_FOOD_V11            = 0x14C; // 332 (v1.1)
    public const int INV_ADV_FOOD_V12            = 0x18C; // 396 (v1.2, +0x40)

    public const int INV_ADV_BOXES_V11           = 0x150; // 336 (v1.1)
    public const int INV_ADV_BOXES_V12           = 0x190; // 400 (v1.2, +0x40)

    public const int INV_MIN_SIZE_V11            = 0x158; // 344 (v1.1)
    public const int INV_MIN_SIZE_V12            = 0x198; // 408 (v1.2, +0x40)

    public static int InvBucketButchStorage => GameResolver.IsV12OrNewer ? INV_BUCKET_BUTCHSTORAGE_V12 : -1;
    public static int InvBucketEquipped     => GameResolver.IsV12OrNewer ? INV_BUCKET_EQUIPPED_V12     : INV_BUCKET_EQUIPPED_V11;
    public static int InvAdvCoins           => GameResolver.IsV12OrNewer ? INV_ADV_COINS_V12           : INV_ADV_COINS_V11;
    public static int InvAdvFood            => GameResolver.IsV12OrNewer ? INV_ADV_FOOD_V12            : INV_ADV_FOOD_V11;
    public static int InvAdvBoxes           => GameResolver.IsV12OrNewer ? INV_ADV_BOXES_V12           : INV_ADV_BOXES_V11;
    public static int InvMinSize            => GameResolver.IsV12OrNewer ? INV_MIN_SIZE_V12            : INV_MIN_SIZE_V11;

    // ── Level (`glaiel::Level`) ──────────────────────────────────────
    // `Level` ctor (v1.1 0x897D90 vs v1.2 0x8B5350): +0x000..+0x0C0 unchanged (`+0x40` SpawnDb, `+0x58` TacticsGrid).
    // Two 8-byte fields inserted at `+0x0C8` in v1.2 shift all fields from `+0x0C8` onward by `+0x10`,
    // verified in `Level::update` (v1.1 0x3611E0 vs v1.2 0x373440) and `TurnControl::NextTurn` (0x901BD0).

    public const int LEVEL_WON_V11      = 0x1A8;
    public const int LEVEL_WON_V12      = 0x1B8;
    public const int LEVEL_LOST_V11     = 0x1AA;
    public const int LEVEL_LOST_V12     = 0x1BA;
    public const int LEVEL_FILENAME_V11 = 0x1B0;
    public const int LEVEL_FILENAME_V12 = 0x1C0;

    public static int LevelWon      => GameResolver.IsV12OrNewer ? LEVEL_WON_V12      : LEVEL_WON_V11;
    public static int LevelLost     => GameResolver.IsV12OrNewer ? LEVEL_LOST_V12     : LEVEL_LOST_V11;
    public static int LevelFilename => GameResolver.IsV12OrNewer ? LEVEL_FILENAME_V12 : LEVEL_FILENAME_V11;

    // ── MapNode (`glaiel::MapNode`) ──────────────────────────────────
    // `MapScreen::EnterNode` (v1.1 0x391C20 vs v1.2 0x3A4070) & `MapScreen::select_event` (0x3A8FE0):
    // `+0x000..+0x070` unchanged (`+0x10` group, `+0x30` name). A 32-byte `std::string` inserted
    // between `+0x70` and `+0xD0` shifts all fields from `+0xD0` onward by `+0x20`.

    public const int MAPNODE_INDEX_V11 = 0x110;
    public const int MAPNODE_INDEX_V12 = 0x130;
    public const int MAPNODE_TYPE_V11  = 0x138;
    public const int MAPNODE_TYPE_V12  = 0x158;

    public static int MapNodeIndex => GameResolver.IsV12OrNewer ? MAPNODE_INDEX_V12 : MAPNODE_INDEX_V11;
    public static int MapNodeType  => GameResolver.IsV12OrNewer ? MAPNODE_TYPE_V12  : MAPNODE_TYPE_V11;

    // ── SpawnDatabase (`glaiel::SpawnDatabase`) ──────────────────────
    // `SpawnDatabase::init` (v1.1 0x7A74B0 vs v1.2 0x7C2720): all 32 existing embedded GonObject
    // tables (`0x0038..0x12C8` ending at `catgen`) are unchanged; v1.2 appends `butch_quest_config`
    // at `+0x1378` and `butch_quest_rewards` at `+0x1428`.

    public const int SPAWNDB_BUTCH_QUEST_CONFIG_V12  = 0x1378;
    public const int SPAWNDB_BUTCH_QUEST_REWARDS_V12 = 0x1428;
    public const int SPAWNDB_MIN_READ_V11            = 0x1380;
    public const int SPAWNDB_MIN_READ_V12            = 0x14E0;

    public static int SpawnDbMinReadSize => GameResolver.IsV12OrNewer ? SPAWNDB_MIN_READ_V12 : SPAWNDB_MIN_READ_V11;
}
