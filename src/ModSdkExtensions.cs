using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using MoonSharp.Interpreter;

namespace ModTheMew;

/// <summary>
/// Universal Lua Modding SDK Runtime Layer (v0.11.0).
///
/// Centralizes:
///   1. Build-independent EventBus hooks (`combat.spawnDef` mutable defName for Difficulty/NG+
///      reworks, `combat.move`, `combat.facingChanged`, `levelUp.generateOptions` mutable rerolls,
///      `worldEvent.setupOptions`, `shop.open`, `shop.obtainItem`, `house.beginDay`/`endDay`,
///      `cat.mutate`, `inventory.itemAdded`, `ui.tooltip`, `text.languageChanged`, `audio.nextSong`).
///   2. Direct live combat mutators (`ApplyStatus`, `RemoveStatus`, `AddPassive`, `RemovePassive`,
///      `AddGlobalPassive`, `AddAbility`, `Mana`/`Shield`/`MovePoints`/`ActPoints`, `SpawnUnit`,
///      `SpawnTile`, `SpawnCombatObject`, `CombatSpeed`).
///   3. House economy, breeding &amp; cattery API (`mew.house.*`).
///   4. Main-thread scheduler (`mew.timers.*`), event-driven hotkeys (`mew.input.onKey`),
///      text overrides (`mew.text.*`), audio/VFX (`mew.audio.*` / `mew.vfx.*`), and non-blocking
///      toasts/confirm prompts (`mew.ui.toast` / `mew.ui.confirm`).
/// </summary>
public static unsafe class ModSdkExtensions
{
    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(nint hWnd, string lpText, string lpCaption, uint uType);

    private const uint MB_YESNO = 0x00000004;
    private const uint MB_ICONQUESTION = 0x00000020;
    private const uint MB_TOPMOST = 0x00040000;
    private const int IDYES = 6;

    // ── Verified v1.1.21239 Character / House / LevelUp / Shop / WorldEvent offsets ──
    private const int CHAR_TACTICS_OBJ    = 0x060;
    private const int CHAR_BRAIN          = 0x068;
    private const int CHAR_TACTICS_GRID   = 0x080;
    private const int CHAR_ABILITIES_CNT  = 0x0EC;
    private const int CHAR_ABILITIES_DATA = 0x0F0;
    private const int CHAR_TEMP_AB_CNT    = 0x0FC;
    private const int CHAR_TEMP_AB_DATA   = 0x100;
    private const int CHAR_FACTION        = 0x350;
    private const int CHAR_BRAIN_FACTION  = 0x354;
    private const int CHAR_DISP_FACTION   = 0x358;
    private const int CHAR_DISG_FACTION   = 0x35C;
    private const int CHAR_KILL_REQUIRED  = 0x365;
    private const int CHAR_SHIELD         = 0x4B4;
    private const int CHAR_DIVINE_SHIELD  = 0x4B8;
    private const int CHAR_MOVE_POINTS    = 0xD10;
    private const int CHAR_ACT_POINTS     = 0xD14;
    private const int CHAR_MANA           = 0xD18;
    private const int CHAR_MAX_MANA       = 0xD1C;

    private const int TOBJ_POS_X          = 0x048;
    private const int TOBJ_POS_Y          = 0x04C;
    private const int TOBJ_OWNER          = 0x098;
    private const int TURNCTRL_SPEED      = 0x178; // double current_combat_speed

    private const int LEVEL_TACTICS_GRID  = 0x058;
    private const int LEVELUP_CATDATA     = 0x0A0;
    private const int LEVELUP_REROLLS     = 0x0E4;
    private const int LEVELUP_OPT_VEC_BEG = 0x360;
    private const int LEVELUP_OPT_VEC_END = 0x368;
    private const int LEVELUP_OPT_SIZE    = 0x0F0;
    private const int LEVELUP_OPT_KIND    = 0x000;
    private const int LEVELUP_OPT_TITLE   = 0x008;
    private const int LEVELUP_OPT_LABEL   = 0x028;
    private const int LEVELUP_OPT_DATA    = 0x0C8;
    private const int LEVELUP_OPT_INT     = 0x0E8;

    private const int WORLDEVENT_OPT_BEG  = 0x0E0;
    private const int WORLDEVENT_OPT_END  = 0x0E8;
    private const int WORLDEVENT_OPT_SIZE = 0x0F0;
    private const int WORLDEVENT_OPT_KEY  = 0x000;
    private const int WORLDEVENT_OPT_LBL  = 0x020;
    private const int WORLDEVENT_OPT_STAT = 0x040;
    private const int WORLDEVENT_ID       = 0x1A10;

    private const int SHOP_ITEMS_BEG      = 0x060;
    private const int SHOP_ITEMS_END      = 0x068;
    private const int SHOP_IS_HOUSE       = 0x07B;
    private const int SHOPITEM_SIZE       = 0x0C0;
    private const int SHOPITEM_TYPE       = 0x000;
    private const int SHOPITEM_INDEX      = 0x004;
    private const int SHOPITEM_COST       = 0x008;
    private const int SHOPITEM_STOCK      = 0x00C;
    private const int SHOPITEM_DATA_STR   = 0x010;

    private const int HOUSE_PASSING_DAY   = 0x0B0;
    private const int HOUSE_COIN_DISPLAY  = 0x128;
    private const int HOUSE_FOOD_DISPLAY  = 0x12C;

    private const int CATDATA_LIBIDO      = 0xBB8;
    private const int CATDATA_SEXUALITY   = 0xBC0;
    private const int CATDATA_AGGRESSION  = 0xBE8;
    private const ulong FLAG_NO_BREED     = 0x200000UL;

    // ── Captured Engine Singletons & Hook Trampolines ────────────────
    private static bool _installed;
    private static readonly List<string> _installedNames = new();

    private static nint _spawnCharacterOrig;
    private static nint _tacticsMoveOrig;
    private static nint _characterFaceOrig;
    private static nint _levelUpGenOrig;
    private static nint _worldEventSetupOrig;
    private static nint _shopInitOrig;
    private static nint _shopObtainOrig;
    private static nint _houseBeginDayOrig;
    private static nint _houseEndDayOrig;
    private static nint _catStatsMutateOrig;
    private static nint _inventoryInsertOrig;
    private static nint _toolTipAutoscaleOrig;
    private static nint _stringsSetLangOrig;
    private static nint _mewsicInitOrig;
    private static nint _mewsicNextSongOrig;
    private static nint _audioLoadSfxOrig;
    private static nint _houseInvInitOrig;
    private static nint _furnitureGridInitOrig;

    private static nint _capturedHouseInv;
    private static nint _capturedFurnitureGrid;
    private static nint _capturedMewsic;
    private static nint _capturedAudioCore;
    private static nint _capturedStringsDb;
    private static nint _capturedToolTip;
    private static string _currentLanguage = "en";
    private static readonly List<string> _loadedSfxSets = new();

    private static readonly long _bootTickMs = Environment.TickCount64;
    private static long _frameCounter;
    private static int _sdkHookCalls;

    public static int InstalledCount => _installedNames.Count;
    public static IReadOnlyList<string> InstalledHooks => _installedNames;
    public static long ElapsedMs => Math.Max(0, Environment.TickCount64 - _bootTickMs);
    public static long FrameCount => Interlocked.Read(ref _frameCounter);
    public static string CurrentLanguage => _currentLanguage;
    public static nint CapturedAudioCore => _capturedAudioCore;
    public static nint CapturedMewsic => _capturedMewsic;
    public static nint CapturedHouseInventory => ResolveHouseInventoryPtr();
    public static nint CapturedFurnitureGrid => _capturedFurnitureGrid;
    public static nint CapturedStringsDb => _capturedStringsDb;
    public static nint CapturedToolTip => _capturedToolTip;

    [StructLayout(LayoutKind.Sequential, Size = 32)]
    private struct NativeStdString
    {
        public fixed byte Buf[16];
        public ulong Size;
        public ulong Cap;
    }

    // ── Hook Installation ────────────────────────────────────────────

    public static void Install()
    {
        if (_installed) return;
        _installed = true;
        _installedNames.Clear();

        ModTheMewCore.Log("");
        ModTheMewCore.Log("=== ModSdkExtensions (v0.11.0): installing Lua SDK hooks ===");

        TryInstall("SpawnCharacter", GameResolver.SpawnCharacter,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, nint>)&SpawnCharacterDetour,
            out _spawnCharacterOrig);
        TryInstall("TacticsMove", GameResolver.TacticsMove,
            (nint)(delegate* unmanaged[Cdecl]<nint, ulong, byte, byte, void>)&TacticsMoveDetour,
            out _tacticsMoveOrig);
        TryInstall("CharacterFace", GameResolver.CharacterFace,
            (nint)(delegate* unmanaged[Cdecl]<nint, ulong, byte, byte, void>)&CharacterFaceDetour,
            out _characterFaceOrig);
        TryInstall("LevelUpGenerateOptions", GameResolver.LevelUpGenerateOptions,
            (nint)(delegate* unmanaged[Cdecl]<nint, byte, void>)&LevelUpGenDetour,
            out _levelUpGenOrig);
        TryInstall("WorldEventSetupOptions", GameResolver.WorldEventSetupOptions,
            (nint)(delegate* unmanaged[Cdecl]<nint, void>)&WorldEventSetupDetour,
            out _worldEventSetupOrig);
        TryInstall("ShopInit", GameResolver.ShopInit,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, byte, void>)&ShopInitDetour,
            out _shopInitOrig);
        TryInstall("ShopObtainItem", GameResolver.ShopObtainItem,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&ShopObtainDetour,
            out _shopObtainOrig);
        TryInstall("HouseBeginDay", GameResolver.HouseBeginDay,
            (nint)(delegate* unmanaged[Cdecl]<nint, void>)&HouseBeginDayDetour,
            out _houseBeginDayOrig);
        TryInstall("HouseEndDay", GameResolver.HouseEndDay,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint>)&HouseEndDayDetour,
            out _houseEndDayOrig);
        TryInstall("CatStatsMutate", GameResolver.CatStatsMutate,
            (nint)(delegate* unmanaged[Cdecl]<nint, int, int, int, int, byte, void>)&CatStatsMutateDetour,
            out _catStatsMutateOrig);
        TryInstall("InventoryInsertItem", GameResolver.InventoryInsertItem,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, int, long, void>)&InventoryInsertDetour,
            out _inventoryInsertOrig);
        TryInstall("ToolTipAutoscaleBg", GameResolver.ToolTipAutoscaleBg,
            (nint)(delegate* unmanaged[Cdecl]<nint, void>)&ToolTipAutoscaleDetour,
            out _toolTipAutoscaleOrig);
        TryInstall("StringsSetLanguage", GameResolver.StringsSetLanguage,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, byte, void>)&StringsSetLangDetour,
            out _stringsSetLangOrig);
        TryInstall("MewsicInit", GameResolver.MewsicInit,
            (nint)(delegate* unmanaged[Cdecl]<nint, void>)&MewsicInitDetour,
            out _mewsicInitOrig);
        TryInstall("MewsicNextRadioSong", GameResolver.MewsicNextRadioSong,
            (nint)(delegate* unmanaged[Cdecl]<nint, double, void>)&MewsicNextSongDetour,
            out _mewsicNextSongOrig);
        TryInstall("AudioLoadSfxSet", GameResolver.AudioLoadSfxSet,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, byte, byte, void>)&AudioLoadSfxDetour,
            out _audioLoadSfxOrig);
        TryInstall("HouseInventoryInit", GameResolver.HouseInventoryInit,
            (nint)(delegate* unmanaged[Cdecl]<nint, void>)&HouseInventoryInitDetour,
            out _houseInvInitOrig);
        TryInstall("FurnitureGridInit", GameResolver.FurnitureGridInit,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, void>)&FurnitureGridInitDetour,
            out _furnitureGridInitOrig);

        ModTheMewCore.Log($"=== ModSdkExtensions: {_installedNames.Count}/18 hooks active ===");
    }

    private static void TryInstall(string key, nint addr, nint detour, out nint orig)
    {
        orig = 0;
        if (addr == 0)
        {
            ModTheMewCore.Log($"  [SDK] {key,-26} not resolved — skipped");
            return;
        }
        try
        {
            orig = Hooker.HookPreferChain(addr, ModTheMewCore.GameBase, detour, 50, out string backend);
            _installedNames.Add(key);
            ModTheMewCore.Log($"  [SDK] {key,-26} hooked @ RVA 0x{GameResolver.GetRva(key):X} ({backend})");
        }
        catch (Exception ex)
        {
            ModTheMewCore.Log($"  [SDK] {key,-26} hook FAILED: {ex.Message}");
        }
    }

    // ══════════════════════════════════════════════════════════════════
    //  EVENTBUS DETOURS (NativeAOT-Safe UnmanagedCallersOnly)
    // ══════════════════════════════════════════════════════════════════

    // 1. Character* SpawnDatabase::Spawn(SpawnDatabase* this, std::string defName [by-val], Scene* scene)
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static nint SpawnCharacterDetour(nint thisDb, nint defNameStdStr, nint scenePtr)
    {
        _sdkHookCalls++;
        Table? hookCtx = null;
        string origDef = ModTheMewCore.SafeReadGStringPub(defNameStdStr);

        if (HasAnySubscribers("combat.spawnDef"))
        {
            bool canceled = LuaEngine.DispatchHookPrefix("combat.spawnDef", ctx =>
            {
                ctx["defName"] = origDef;
                ctx["spawnDbPtr"] = $"0x{thisDb:X}";
                ctx["scenePtr"] = $"0x{scenePtr:X}";
                ctx["spawnedPtr"] = "0x0";
            }, out hookCtx);

            if (canceled)
                return 0;

            if (hookCtx != null && TryGetString(hookCtx, "defName", out string newDef) &&
                !string.IsNullOrEmpty(newDef) && !string.Equals(newDef, origDef, StringComparison.Ordinal))
            {
                TryAssignGameStdString(defNameStdStr, newDef);
            }
        }

        nint spawned = ((delegate* unmanaged[Cdecl]<nint, nint, nint, nint>)_spawnCharacterOrig)(thisDb, defNameStdStr, scenePtr);

        if (hookCtx != null)
        {
            hookCtx["spawnedPtr"] = $"0x{spawned:X}";
            LuaEngine.DispatchHookPostfix("combat.spawnDef", hookCtx);
        }
        return spawned;
    }

    // 2. void TacticsObject::Move(TacticsObject* this, iVec2D tile, bool flagA, bool flagB)
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void TacticsMoveDetour(nint thisTobj, ulong packedTile, byte flagA, byte flagB)
    {
        _sdkHookCalls++;
        Table? hookCtx = null;
        int toX = (int)(packedTile & 0xFFFFFFFFUL);
        int toY = (int)(packedTile >> 32);

        if (HasAnySubscribers("combat.move") && thisTobj != 0 && ModTheMewCore.IsReadablePub(thisTobj, 0xA0))
        {
            int fromX = *(int*)(thisTobj + TOBJ_POS_X);
            int fromY = *(int*)(thisTobj + TOBJ_POS_Y);
            nint charPtr = *(nint*)(thisTobj + TOBJ_OWNER);
            string actor = ReadCharNameSafe(charPtr);

            bool canceled = LuaEngine.DispatchHookPrefix("combat.move", ctx =>
            {
                ctx["tacticsObjPtr"] = $"0x{thisTobj:X}";
                ctx["charPtr"] = $"0x{charPtr:X}";
                ctx["actor"] = actor;
                ctx["fromX"] = fromX;
                ctx["fromY"] = fromY;
                ctx["toX"] = toX;
                ctx["toY"] = toY;
                ctx["flagA"] = flagA != 0;
                ctx["flagB"] = flagB != 0;
            }, out hookCtx);

            if (canceled)
                return;

            if (hookCtx != null)
            {
                if (TryGetInt(hookCtx, "toX", out int mx)) toX = mx;
                if (TryGetInt(hookCtx, "toY", out int my)) toY = my;
                packedTile = ((ulong)(uint)toX) | (((ulong)(uint)toY) << 32);
            }
        }

        ((delegate* unmanaged[Cdecl]<nint, ulong, byte, byte, void>)_tacticsMoveOrig)(thisTobj, packedTile, flagA, flagB);
        LuaEngine.DispatchHookPostfix("combat.move", hookCtx);
    }

    // 3. void Character::Face(Character* this, iVec2D dir, bool flagA, bool flagB)
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void CharacterFaceDetour(nint thisChar, ulong packedDir, byte flagA, byte flagB)
    {
        _sdkHookCalls++;
        Table? hookCtx = null;
        int dirX = (int)(packedDir & 0xFFFFFFFFUL);
        int dirY = (int)(packedDir >> 32);

        if (HasAnySubscribers("combat.facingChanged") && thisChar != 0)
        {
            string actor = ReadCharNameSafe(thisChar);
            bool canceled = LuaEngine.DispatchHookPrefix("combat.facingChanged", ctx =>
            {
                ctx["charPtr"] = $"0x{thisChar:X}";
                ctx["actor"] = actor;
                ctx["dirX"] = dirX;
                ctx["dirY"] = dirY;
            }, out hookCtx);

            if (canceled)
                return;

            if (hookCtx != null)
            {
                if (TryGetInt(hookCtx, "dirX", out int mx)) dirX = mx;
                if (TryGetInt(hookCtx, "dirY", out int my)) dirY = my;
                packedDir = ((ulong)(uint)dirX) | (((ulong)(uint)dirY) << 32);
            }
        }

        ((delegate* unmanaged[Cdecl]<nint, ulong, byte, byte, void>)_characterFaceOrig)(thisChar, packedDir, flagA, flagB);
        LuaEngine.DispatchHookPostfix("combat.facingChanged", hookCtx);
    }

    // 4. void LevelUpScreen::GenerateOptions(LevelUpScreen* this, bool isReroll)
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void LevelUpGenDetour(nint thisScreen, byte isReroll)
    {
        _sdkHookCalls++;
        Table? hookCtx = null;

        if (HasAnySubscribers("levelUp.generateOptions") && thisScreen != 0)
        {
            nint catData = ModTheMewCore.IsReadablePub(thisScreen + LEVELUP_CATDATA, 8)
                ? *(nint*)(thisScreen + LEVELUP_CATDATA) : 0;
            string catName = (catData != 0 && ModTheMewCore.IsReadablePub(catData + LiveGameState.PCHAR_NAME, 32))
                ? GameData.ReadWString(catData + LiveGameState.PCHAR_NAME) : "";
            int origRerolls = ModTheMewCore.IsReadablePub(thisScreen + LEVELUP_REROLLS, 4)
                ? *(int*)(thisScreen + LEVELUP_REROLLS) : 0;

            bool canceled = LuaEngine.DispatchHookPrefix("levelUp.generateOptions", ctx =>
            {
                ctx["screenPtr"] = $"0x{thisScreen:X}";
                ctx["catDataPtr"] = $"0x{catData:X}";
                ctx["catName"] = catName;
                ctx["isReroll"] = isReroll != 0;
                ctx["rerolls"] = origRerolls;
            }, out hookCtx);

            if (canceled)
                return;

            if (hookCtx != null && TryGetInt(hookCtx, "rerolls", out int mutRerolls) &&
                mutRerolls != origRerolls && ModTheMewCore.IsReadablePub(thisScreen + LEVELUP_REROLLS, 4))
            {
                *(int*)(thisScreen + LEVELUP_REROLLS) = mutRerolls;
            }
        }

        ((delegate* unmanaged[Cdecl]<nint, byte, void>)_levelUpGenOrig)(thisScreen, isReroll);

        if (hookCtx != null && thisScreen != 0 && ModTheMewCore.IsReadablePub(thisScreen + LEVELUP_OPT_VEC_BEG, 16))
        {
            if (TryGetInt(hookCtx, "rerolls", out int postRerolls) && ModTheMewCore.IsReadablePub(thisScreen + LEVELUP_REROLLS, 4))
                hookCtx["rerolls"] = *(int*)(thisScreen + LEVELUP_REROLLS);

            nint beg = *(nint*)(thisScreen + LEVELUP_OPT_VEC_BEG);
            nint end = *(nint*)(thisScreen + LEVELUP_OPT_VEC_END);
            long span = (long)(end - beg);
            if (beg != 0 && span > 0 && (span % LEVELUP_OPT_SIZE) == 0 && span / LEVELUP_OPT_SIZE <= 32)
            {
                int cnt = (int)(span / LEVELUP_OPT_SIZE);
                var opts = new Table(hookCtx.OwnerScript);
                for (int i = 0; i < cnt; i++)
                {
                    nint op = beg + i * LEVELUP_OPT_SIZE;
                    if (!ModTheMewCore.IsReadablePub(op, LEVELUP_OPT_SIZE)) break;
                    var row = new Table(hookCtx.OwnerScript);
                    row["index"] = i + 1;
                    row["kind"] = *(int*)(op + LEVELUP_OPT_KIND);
                    row["title"] = GameData.ReadWString(op + LEVELUP_OPT_TITLE);
                    row["label"] = GameData.ReadWString(op + LEVELUP_OPT_LABEL);
                    row["data"] = ModTheMewCore.SafeReadGStringPub(op + LEVELUP_OPT_DATA);
                    row["intData"] = *(int*)(op + LEVELUP_OPT_INT);
                    opts[i + 1] = row;
                }
                hookCtx["options"] = opts;
                hookCtx["optionCount"] = cnt;
            }
            LuaEngine.DispatchHookPostfix("levelUp.generateOptions", hookCtx);
        }
    }

    // 5. void WorldEvent::setupActionChoice(WorldEvent* this)
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void WorldEventSetupDetour(nint thisEvent)
    {
        _sdkHookCalls++;
        Table? hookCtx = null;

        if (HasAnySubscribers("worldEvent.setupOptions") && thisEvent != 0)
        {
            string eventId = ModTheMewCore.SafeReadGStringPub(thisEvent + WORLDEVENT_ID);
            bool canceled = LuaEngine.DispatchHookPrefix("worldEvent.setupOptions", ctx =>
            {
                ctx["worldEventPtr"] = $"0x{thisEvent:X}";
                ctx["eventId"] = eventId;
            }, out hookCtx);

            if (canceled)
                return;
        }

        ((delegate* unmanaged[Cdecl]<nint, void>)_worldEventSetupOrig)(thisEvent);

        if (hookCtx != null && thisEvent != 0 && ModTheMewCore.IsReadablePub(thisEvent + WORLDEVENT_OPT_BEG, 16))
        {
            nint beg = *(nint*)(thisEvent + WORLDEVENT_OPT_BEG);
            nint end = *(nint*)(thisEvent + WORLDEVENT_OPT_END);
            long span = (long)(end - beg);
            if (beg != 0 && span > 0 && (span % WORLDEVENT_OPT_SIZE) == 0 && span / WORLDEVENT_OPT_SIZE <= 16)
            {
                int cnt = (int)(span / WORLDEVENT_OPT_SIZE);
                var opts = new Table(hookCtx.OwnerScript);
                for (int i = 0; i < cnt; i++)
                {
                    nint op = beg + i * WORLDEVENT_OPT_SIZE;
                    if (!ModTheMewCore.IsReadablePub(op, WORLDEVENT_OPT_SIZE)) break;
                    var row = new Table(hookCtx.OwnerScript);
                    row["index"] = i + 1;
                    row["key"] = ModTheMewCore.SafeReadGStringPub(op + WORLDEVENT_OPT_KEY);
                    row["label"] = GameData.ReadWString(op + WORLDEVENT_OPT_LBL);
                    row["stat"] = ModTheMewCore.SafeReadGStringPub(op + WORLDEVENT_OPT_STAT);
                    opts[i + 1] = row;
                }
                hookCtx["options"] = opts;
                hookCtx["optionCount"] = cnt;
            }
            LuaEngine.DispatchHookPostfix("worldEvent.setupOptions", hookCtx);
        }
    }

    // 6. void Shop::init(Shop* this, std::string name [by-val], std::vector<ShopItem> items [by-val], bool isHouse)
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void ShopInitDetour(nint thisShop, nint shopNameStdStr, nint itemsVec, byte isHouse)
    {
        _sdkHookCalls++;
        string shopName = ModTheMewCore.SafeReadGStringPub(shopNameStdStr);
        Table? hookCtx = null;

        if (HasAnySubscribers("shop.open"))
        {
            LuaEngine.DispatchHookPrefix("shop.open", ctx =>
            {
                ctx["shopPtr"] = $"0x{thisShop:X}";
                ctx["shopName"] = shopName;
                ctx["isHouseShop"] = isHouse != 0;
            }, out hookCtx);
        }

        ((delegate* unmanaged[Cdecl]<nint, nint, nint, byte, void>)_shopInitOrig)(thisShop, shopNameStdStr, itemsVec, isHouse);

        if (hookCtx != null && thisShop != 0 && ModTheMewCore.IsReadablePub(thisShop + SHOP_ITEMS_BEG, 16))
        {
            nint beg = *(nint*)(thisShop + SHOP_ITEMS_BEG);
            nint end = *(nint*)(thisShop + SHOP_ITEMS_END);
            long span = (long)(end - beg);
            int cnt = (beg != 0 && span > 0 && (span % SHOPITEM_SIZE) == 0 && span / SHOPITEM_SIZE <= 64)
                ? (int)(span / SHOPITEM_SIZE) : 0;

            var items = new Table(hookCtx.OwnerScript);
            for (int i = 0; i < cnt; i++)
            {
                nint it = beg + i * SHOPITEM_SIZE;
                if (!ModTheMewCore.IsReadablePub(it, SHOPITEM_SIZE)) break;
                var row = new Table(hookCtx.OwnerScript);
                row["index"] = i + 1;
                row["itemPtr"] = $"0x{it:X}";
                row["type"] = *(int*)(it + SHOPITEM_TYPE);
                row["cost"] = *(int*)(it + SHOPITEM_COST);
                row["stock"] = *(int*)(it + SHOPITEM_STOCK);
                row["itemId"] = ModTheMewCore.SafeReadGStringPub(it + SHOPITEM_DATA_STR);
                items[i + 1] = row;
            }
            hookCtx["items"] = items;
            hookCtx["itemCount"] = cnt;
            LuaEngine.DispatchHookPostfix("shop.open", hookCtx);

            // Allow Lua postfix handlers to mutate item costs or stock directly!
            for (int i = 0; i < cnt; i++)
            {
                DynValue rv = items.Get(i + 1);
                if (rv.Type != DataType.Table) continue;
                nint it = beg + i * SHOPITEM_SIZE;
                if (!ModTheMewCore.IsReadablePub(it, SHOPITEM_SIZE)) break;
                if (TryGetInt(rv.Table, "cost", out int newCost))
                    *(int*)(it + SHOPITEM_COST) = newCost;
                if (TryGetInt(rv.Table, "stock", out int newStock))
                    *(int*)(it + SHOPITEM_STOCK) = newStock;
            }
        }
    }

    // 7. void Shop::ObtainItem(Shop* this, ShopItem& item, std::function<void()> onDone [by-val])
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void ShopObtainDetour(nint thisShop, nint shopItem, nint onDoneFn)
    {
        _sdkHookCalls++;
        Table? hookCtx = null;
        if (HasAnySubscribers("shop.obtainItem"))
        {
            bool isHouse = thisShop != 0 && ModTheMewCore.IsReadablePub(thisShop + SHOP_IS_HOUSE, 1)
                && *(byte*)(thisShop + SHOP_IS_HOUSE) != 0;
            int cost = (shopItem != 0 && ModTheMewCore.IsReadablePub(shopItem + SHOPITEM_COST, 4))
                ? *(int*)(shopItem + SHOPITEM_COST) : 0;
            int itemType = (shopItem != 0 && ModTheMewCore.IsReadablePub(shopItem + SHOPITEM_TYPE, 4))
                ? *(int*)(shopItem + SHOPITEM_TYPE) : 0;
            string itemId = shopItem != 0 ? ModTheMewCore.SafeReadGStringPub(shopItem + SHOPITEM_DATA_STR) : "";

            LuaEngine.DispatchHookPrefix("shop.obtainItem", ctx =>
            {
                ctx["shopPtr"] = $"0x{thisShop:X}";
                ctx["shopItemPtr"] = $"0x{shopItem:X}";
                ctx["isHouseShop"] = isHouse;
                ctx["itemType"] = itemType;
                ctx["cost"] = cost;
                ctx["itemId"] = itemId;
            }, out hookCtx);
        }

        // Always invoke original so by-value std::function destructor runs safely
        ((delegate* unmanaged[Cdecl]<nint, nint, nint, void>)_shopObtainOrig)(thisShop, shopItem, onDoneFn);
        LuaEngine.DispatchHookPostfix("shop.obtainItem", hookCtx);
    }

    // 8a. void House::BeginDay(House* this)
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void HouseBeginDayDetour(nint thisHouse)
    {
        _sdkHookCalls++;
        Table? hookCtx = null;
        if (HasAnySubscribers("house.beginDay"))
        {
            bool canceled = LuaEngine.DispatchHookPrefix("house.beginDay", ctx =>
            {
                ctx["housePtr"] = $"0x{thisHouse:X}";
                ctx["day"] = LiveGameState.CurrentDay;
            }, out hookCtx);
            if (canceled) return;
        }
        ((delegate* unmanaged[Cdecl]<nint, void>)_houseBeginDayOrig)(thisHouse);
        LuaEngine.DispatchHookPostfix("house.beginDay", hookCtx);
    }

    // 8b. std::vector<Interstitial> House::EndDay(House* this, retBuf* RDX)
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static nint HouseEndDayDetour(nint thisHouse, nint retBuf)
    {
        _sdkHookCalls++;
        Table? hookCtx = null;
        if (HasAnySubscribers("house.endDay"))
        {
            LuaEngine.DispatchHookPrefix("house.endDay", ctx =>
            {
                ctx["housePtr"] = $"0x{thisHouse:X}";
                ctx["day"] = LiveGameState.CurrentDay;
            }, out hookCtx);
        }
        nint res = ((delegate* unmanaged[Cdecl]<nint, nint, nint>)_houseEndDayOrig)(thisHouse, retBuf);
        LuaEngine.DispatchHookPostfix("house.endDay", hookCtx);
        return res;
    }

    // 9. void CatStats::mutate(CatStats* this, int a1, int a2, int a3, int a4, bool a5)
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void CatStatsMutateDetour(nint thisStats, int a1, int a2, int a3, int a4, byte a5)
    {
        _sdkHookCalls++;
        Table? hookCtx = null;
        if (HasAnySubscribers("cat.mutate"))
        {
            bool canceled = LuaEngine.DispatchHookPrefix("cat.mutate", ctx =>
            {
                ctx["catStatsPtr"] = $"0x{thisStats:X}";
                ctx["arg1"] = a1;
                ctx["arg2"] = a2;
                ctx["arg3"] = a3;
                ctx["arg4"] = a4;
                ctx["flag"] = a5 != 0;
            }, out hookCtx);
            if (canceled) return;
        }
        ((delegate* unmanaged[Cdecl]<nint, int, int, int, int, byte, void>)_catStatsMutateOrig)(thisStats, a1, a2, a3, a4, a5);
        LuaEngine.DispatchHookPostfix("cat.mutate", hookCtx);
    }

    // 10. void Inventory::insert_item(Inventory* this, Equipment& item, Inventory::Loc loc, int64_t catId)
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void InventoryInsertDetour(nint thisInv, nint equipPtr, int loc, long catId)
    {
        _sdkHookCalls++;
        Table? hookCtx = null;
        if (HasAnySubscribers("inventory.itemAdded"))
        {
            string itemId = equipPtr != 0 ? ModTheMewCore.SafeReadGStringPub(equipPtr) : "";
            bool canceled = LuaEngine.DispatchHookPrefix("inventory.itemAdded", ctx =>
            {
                ctx["inventoryPtr"] = $"0x{thisInv:X}";
                ctx["equipmentPtr"] = $"0x{equipPtr:X}";
                ctx["itemId"] = itemId;
                ctx["location"] = loc;
                ctx["catId"] = catId;
            }, out hookCtx);
            if (canceled) return;
        }
        ((delegate* unmanaged[Cdecl]<nint, nint, int, long, void>)_inventoryInsertOrig)(thisInv, equipPtr, loc, catId);
        LuaEngine.DispatchHookPostfix("inventory.itemAdded", hookCtx);
    }

    // 11. void ToolTip::TooltipBox::autoscale_bg(TooltipBox* this)
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void ToolTipAutoscaleDetour(nint thisBox)
    {
        _capturedToolTip = thisBox;
        Table? hookCtx = null;
        if (HasAnySubscribers("ui.tooltip"))
        {
            LuaEngine.DispatchHookPrefix("ui.tooltip", ctx =>
            {
                ctx["tooltipBoxPtr"] = $"0x{thisBox:X}";
                ctx["scene"] = InGameMenu.ActiveScene;
            }, out hookCtx);
        }
        ((delegate* unmanaged[Cdecl]<nint, void>)_toolTipAutoscaleOrig)(thisBox);
        LuaEngine.DispatchHookPostfix("ui.tooltip", hookCtx);
    }

    // 12. void StringsDatabase::set_language(StringsDatabase* this, const std::string& lang, bool reload)
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void StringsSetLangDetour(nint thisDb, nint langStdStr, byte reload)
    {
        if (thisDb != 0) _capturedStringsDb = thisDb;
        string lang = ModTheMewCore.SafeReadGStringPub(langStdStr);
        if (!string.IsNullOrEmpty(lang)) _currentLanguage = lang;

        Table? hookCtx = null;
        if (HasAnySubscribers("text.languageChanged"))
        {
            LuaEngine.DispatchHookPrefix("text.languageChanged", ctx =>
            {
                ctx["language"] = _currentLanguage;
                ctx["reload"] = reload != 0;
            }, out hookCtx);
        }
        ((delegate* unmanaged[Cdecl]<nint, nint, byte, void>)_stringsSetLangOrig)(thisDb, langStdStr, reload);
        LuaEngine.DispatchHookPostfix("text.languageChanged", hookCtx);
    }

    // 13. Audio & House singleton capture detours
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void MewsicInitDetour(nint thisMewsic)
    {
        if (thisMewsic != 0) _capturedMewsic = thisMewsic;
        ((delegate* unmanaged[Cdecl]<nint, void>)_mewsicInitOrig)(thisMewsic);
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void MewsicNextSongDetour(nint thisMewsic, double fadeSec)
    {
        if (thisMewsic != 0) _capturedMewsic = thisMewsic;
        Table? hookCtx = null;
        if (HasAnySubscribers("audio.nextSong"))
        {
            bool canceled = LuaEngine.DispatchHookPrefix("audio.nextSong", ctx =>
            {
                ctx["mewsicPtr"] = $"0x{thisMewsic:X}";
                ctx["fadeSeconds"] = fadeSec;
            }, out hookCtx);
            if (canceled) return;
        }
        ((delegate* unmanaged[Cdecl]<nint, double, void>)_mewsicNextSongOrig)(thisMewsic, fadeSec);
        LuaEngine.DispatchHookPostfix("audio.nextSong", hookCtx);
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void AudioLoadSfxDetour(nint thisAudio, nint pathStdStr, byte flagA, byte flagB)
    {
        if (thisAudio != 0) _capturedAudioCore = thisAudio;
        string path = ModTheMewCore.SafeReadGStringPub(pathStdStr);
        if (!string.IsNullOrEmpty(path))
        {
            lock (_loadedSfxSets)
            {
                if (_loadedSfxSets.Count < 128 && !_loadedSfxSets.Contains(path))
                    _loadedSfxSets.Add(path);
            }
        }
        ((delegate* unmanaged[Cdecl]<nint, nint, byte, byte, void>)_audioLoadSfxOrig)(thisAudio, pathStdStr, flagA, flagB);
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void HouseInventoryInitDetour(nint thisInv)
    {
        if (thisInv != 0) _capturedHouseInv = thisInv;
        ((delegate* unmanaged[Cdecl]<nint, void>)_houseInvInitOrig)(thisInv);
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void FurnitureGridInitDetour(nint thisGrid, nint nameStdStr)
    {
        if (thisGrid != 0) _capturedFurnitureGrid = thisGrid;
        ((delegate* unmanaged[Cdecl]<nint, nint, void>)_furnitureGridInitOrig)(thisGrid, nameStdStr);
    }

    // ══════════════════════════════════════════════════════════════════
    //  DIRECT LIVE COMBAT MUTATORS (mew.combat.*)
    // ══════════════════════════════════════════════════════════════════

    public static bool TryApplyStatus(nint charPtr, string statusName, int stacks, nint sourcePtr, out nint statusPtr, out string err)
    {
        statusPtr = 0;
        err = "";
        if (charPtr == 0 || !ModTheMewCore.IsReadablePub(charPtr, 0x500))
        {
            err = "Invalid target character pointer";
            return false;
        }
        if (string.IsNullOrWhiteSpace(statusName))
        {
            err = "statusName is required";
            return false;
        }
        nint fnAddr = GameResolver.ApplyStatus;
        if (fnAddr == 0)
        {
            err = "ApplyStatus not resolved";
            return false;
        }

        if (!TryBuildByValStdString(statusName.Trim(), out NativeStdString nameStr, out err))
            return false;

        try
        {
            var fn = (delegate* unmanaged[Cdecl]<NativeStdString*, nint, int, nint, nint, nint, byte, byte, nint>)fnAddr;
            statusPtr = fn(&nameStr, charPtr, stacks, 0, sourcePtr, 0, 0, 0);
            if (statusPtr == 0)
            {
                err = $"Status '{statusName}' not applied (unknown status or immune)";
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            err = ex.Message;
            return false;
        }
    }

    public static bool TryRemoveStatus(nint charPtr, string statusName, int stacks, bool removeIfZero, out string err)
    {
        err = "";
        if (charPtr == 0 || string.IsNullOrWhiteSpace(statusName))
        {
            err = "Invalid character or statusName";
            return false;
        }
        var insp = CombatHooks.InspectCharacter((IntPtr)charPtr);
        if (insp == null)
        {
            err = "Could not inspect target fighter";
            return false;
        }

        string needle = statusName.Trim();
        int matched = 0;
        foreach (var comp in insp.ActiveStatusesAndPassives)
        {
            if (comp.Deleted || comp.PendingRemoval) continue;
            if (!string.Equals(comp.TypeName, needle, StringComparison.OrdinalIgnoreCase))
                continue;

            matched++;
            if (comp.IsStatus && stacks > 0 && GameResolver.StatusRemoveStacks != 0)
            {
                var fn = (delegate* unmanaged[Cdecl]<nint, int, byte, void>)GameResolver.StatusRemoveStacks;
                fn(comp.Ptr, stacks, (byte)(removeIfZero ? 1 : 0));
            }
            else if (GameResolver.PassiveSafeRemove != 0)
            {
                var fn = (delegate* unmanaged[Cdecl]<nint, void>)GameResolver.PassiveSafeRemove;
                fn(comp.Ptr);
            }
        }
        if (matched == 0)
        {
            err = $"Status/passive '{needle}' not found on unit";
            return false;
        }
        return true;
    }

    public static int GetStatusStacks(nint charPtr, string statusName)
    {
        if (charPtr == 0 || string.IsNullOrWhiteSpace(statusName)) return 0;
        var insp = CombatHooks.InspectCharacter((IntPtr)charPtr);
        if (insp == null) return 0;
        string needle = statusName.Trim();
        int total = 0;
        foreach (var comp in insp.ActiveStatusesAndPassives)
        {
            if (comp.Deleted || comp.PendingRemoval) continue;
            if (string.Equals(comp.TypeName, needle, StringComparison.OrdinalIgnoreCase))
                total += Math.Max(1, comp.Stacks);
        }
        return total;
    }

    public static bool TryAddPassive(nint charPtr, string passiveName, int level, out nint passivePtr, out string err)
    {
        passivePtr = 0;
        err = "";
        if (charPtr == 0 || !ModTheMewCore.IsReadablePub(charPtr, 0x500))
        {
            err = "Invalid target character pointer";
            return false;
        }
        if (string.IsNullOrWhiteSpace(passiveName))
        {
            err = "passiveName is required";
            return false;
        }
        nint fnAddr = GameResolver.AttachPassive;
        if (fnAddr == 0)
        {
            err = "AttachPassive not resolved";
            return false;
        }
        if (!TryBuildByValStdString(passiveName.Trim(), out NativeStdString nameStr, out err))
            return false;

        try
        {
            var fn = (delegate* unmanaged[Cdecl]<NativeStdString*, nint, int, nint>)fnAddr;
            passivePtr = fn(&nameStr, charPtr, Math.Max(1, level));
            if (passivePtr == 0)
            {
                err = $"Passive '{passiveName}' not attached (unknown passive name)";
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            err = ex.Message;
            return false;
        }
    }

    public static bool TryAddGlobalPassive(string passiveName, int level, out nint passivePtr, out string err)
    {
        passivePtr = 0;
        err = "";
        nint fnAddr = GameResolver.AttachGlobalPassive;
        if (fnAddr == 0) { err = "AttachGlobalPassive not resolved"; return false; }

        nint gridPtr = ResolveLiveTacticsGrid();
        if (gridPtr == 0) { err = "No active TacticsGrid in combat"; return false; }
        if (!TryBuildByValStdString(passiveName.Trim(), out NativeStdString nameStr, out err))
            return false;

        try
        {
            var fn = (delegate* unmanaged[Cdecl]<NativeStdString*, nint, int, nint>)fnAddr;
            passivePtr = fn(&nameStr, gridPtr, Math.Max(1, level));
            return passivePtr != 0;
        }
        catch (Exception ex)
        {
            err = ex.Message;
            return false;
        }
    }

    public static bool TryAddAbility(nint charPtr, string abilityName, int level, out nint abilityPtr, out string err)
    {
        abilityPtr = 0;
        err = "";
        if (charPtr == 0 || !ModTheMewCore.IsReadablePub(charPtr, 0x500))
        {
            err = "Invalid target character pointer";
            return false;
        }
        if (string.IsNullOrWhiteSpace(abilityName))
        {
            err = "abilityName is required";
            return false;
        }
        nint fnAddr = GameResolver.CharacterCreateAbility;
        if (fnAddr == 0) { err = "CharacterCreateAbility not resolved"; return false; }
        if (!TryBuildByValStdString(abilityName.Trim(), out NativeStdString nameStr, out err))
            return false;

        try
        {
            var fn = (delegate* unmanaged[Cdecl]<nint, NativeStdString*, int, nint>)fnAddr;
            abilityPtr = fn(charPtr, &nameStr, Math.Max(0, level));
            if (abilityPtr == 0)
            {
                err = $"Ability '{abilityName}' could not be created";
                return false;
            }
            // Refresh UI buttons if this unit has a PlayerBrain
            if (ModTheMewCore.IsReadablePub(charPtr + CHAR_BRAIN, 8))
            {
                nint brain = *(nint*)(charPtr + CHAR_BRAIN);
                if (brain != 0 && GameResolver.AbilityUiBuild != 0 &&
                    CombatHooks.InspectCharacter((IntPtr)charPtr)?.BrainTypeName.Contains("PlayerBrain", StringComparison.OrdinalIgnoreCase) == true)
                {
                    ((delegate* unmanaged[Cdecl]<nint, byte, void>)GameResolver.AbilityUiBuild)(brain, 1);
                }
            }
            return true;
        }
        catch (Exception ex)
        {
            err = ex.Message;
            return false;
        }
    }

    public static bool HasAbility(nint charPtr, string abilityName)
        => CatSpawner.FindAbilityByName(charPtr, abilityName) != 0;

    public static List<string> GetAbilities(nint charPtr)
    {
        var insp = CombatHooks.InspectCharacter((IntPtr)charPtr);
        return insp != null ? new List<string>(insp.Abilities) : new List<string>();
    }

    public static nint FindUnitAt(int x, int y)
    {
        foreach (nint addr in CombatHooks.GetOrderedFighterAddresses())
        {
            if (SyncEngine.TryGetTile(addr, out int tx, out int ty) && tx == x && ty == y)
                return addr;
        }
        return 0;
    }

    public static List<nint> FindUnitsInRadius(int cx, int cy, int radius)
    {
        var res = new List<nint>();
        int r = Math.Max(0, radius);
        foreach (nint addr in CombatHooks.GetOrderedFighterAddresses())
        {
            if (SyncEngine.TryGetTile(addr, out int tx, out int ty))
            {
                int dist = Math.Abs(tx - cx) + Math.Abs(ty - cy);
                if (dist <= r)
                    res.Add(addr);
            }
        }
        return res;
    }

    public static int ReadCharInt(nint charPtr, int offset)
        => (charPtr != 0 && ModTheMewCore.IsReadablePub(charPtr + offset, 4)) ? *(int*)(charPtr + offset) : 0;

    public static bool WriteCharInt(nint charPtr, int offset, int value)
    {
        if (charPtr == 0 || !ModTheMewCore.IsReadablePub(charPtr + offset, 4)) return false;
        *(int*)(charPtr + offset) = value;
        return true;
    }

    public static int GetMana(nint charPtr) => ReadCharInt(charPtr, CHAR_MANA);
    public static bool SetMana(nint charPtr, int v) => WriteCharInt(charPtr, CHAR_MANA, Math.Max(0, v));
    public static int GetMaxMana(nint charPtr) => ReadCharInt(charPtr, CHAR_MAX_MANA);
    public static bool SetMaxMana(nint charPtr, int v) => WriteCharInt(charPtr, CHAR_MAX_MANA, Math.Max(0, v));
    public static int GetShield(nint charPtr) => ReadCharInt(charPtr, CHAR_SHIELD);
    public static bool SetShield(nint charPtr, int v) => WriteCharInt(charPtr, CHAR_SHIELD, Math.Max(0, v));
    public static int GetDivineShield(nint charPtr) => ReadCharInt(charPtr, CHAR_DIVINE_SHIELD);
    public static bool SetDivineShield(nint charPtr, int v) => WriteCharInt(charPtr, CHAR_DIVINE_SHIELD, Math.Max(0, v));
    public static int GetMovePoints(nint charPtr) => ReadCharInt(charPtr, CHAR_MOVE_POINTS);
    public static bool SetMovePoints(nint charPtr, int v) => WriteCharInt(charPtr, CHAR_MOVE_POINTS, Math.Max(0, v));
    public static int GetActPoints(nint charPtr) => ReadCharInt(charPtr, CHAR_ACT_POINTS);
    public static bool SetActPoints(nint charPtr, int v) => WriteCharInt(charPtr, CHAR_ACT_POINTS, Math.Max(0, v));

    public static double GetCombatSpeed()
    {
        nint tc = CombatHooks.LastTurnControl;
        if (tc != 0 && ModTheMewCore.IsReadablePub(tc + TURNCTRL_SPEED, 8))
            return *(double*)(tc + TURNCTRL_SPEED);
        return 1.0;
    }

    public static bool SetCombatSpeed(double mult)
    {
        nint tc = CombatHooks.LastTurnControl;
        if (tc == 0 || !ModTheMewCore.IsReadablePub(tc + TURNCTRL_SPEED, 8)) return false;
        *(double*)(tc + TURNCTRL_SPEED) = Math.Clamp(mult, 0.1, 16.0);
        return true;
    }

    public static bool TrySpawnUnit(string defName, int tileX, int tileY, int faction, out nint charPtr, out string err)
    {
        charPtr = 0;
        err = "";
        nint spawnDb = GonInjector.LiveSpawnDatabasePtr;
        nint scenePtr = ResolveLiveBattleScene();
        if (spawnDb == 0) { err = "SpawnDatabase not ready"; return false; }
        if (scenePtr == 0) { err = "No active Battle scene"; return false; }
        if (GameResolver.SpawnCharacter == 0) { err = "SpawnCharacter not resolved"; return false; }
        if (!TryBuildByValStdString(defName.Trim(), out NativeStdString nameStr, out err))
            return false;

        try
        {
            var spawnFn = (delegate* unmanaged[Cdecl]<nint, NativeStdString*, nint, nint>)GameResolver.SpawnCharacter;
            charPtr = spawnFn(spawnDb, &nameStr, scenePtr);
            if (charPtr == 0 || !ModTheMewCore.IsReadablePub(charPtr, 0x500))
            {
                err = $"SpawnCharacter('{defName}') returned null";
                return false;
            }

            if (faction > 0)
            {
                *(int*)(charPtr + CHAR_FACTION) = faction;
                *(int*)(charPtr + CHAR_BRAIN_FACTION) = faction;
                *(int*)(charPtr + CHAR_DISP_FACTION) = faction;
                *(int*)(charPtr + CHAR_DISG_FACTION) = -1;
                *(byte*)(charPtr + CHAR_KILL_REQUIRED) = 1;
            }

            if (ModTheMewCore.IsReadablePub(charPtr + 0x18, 8) && GameResolver.EntityStart != 0)
            {
                nint ent = *(nint*)(charPtr + 0x18);
                if (ent != 0) ((delegate* unmanaged[Cdecl]<nint, void>)GameResolver.EntityStart)(ent);
            }

            if (ModTheMewCore.IsReadablePub(charPtr + CHAR_TACTICS_OBJ, 8) && GameResolver.TacticsMove != 0)
            {
                nint tobj = *(nint*)(charPtr + CHAR_TACTICS_OBJ);
                if (tobj != 0)
                {
                    ulong packed = ((ulong)(uint)tileX) | (((ulong)(uint)tileY) << 32);
                    ((delegate* unmanaged[Cdecl]<nint, ulong, byte, byte, void>)GameResolver.TacticsMove)(tobj, packed, 1, 0);
                }
            }

            nint tc = CombatHooks.LastTurnControl;
            if (tc != 0 && GameResolver.TurnOrderAdd != 0)
                ((delegate* unmanaged[Cdecl]<nint, nint, int, nint, void>)GameResolver.TurnOrderAdd)(tc, charPtr, 0, 0);

            if (GameResolver.RecomputeStats != 0)
                ((delegate* unmanaged[Cdecl]<nint, nint, byte, void>)GameResolver.RecomputeStats)(charPtr, 0, 0);

            return true;
        }
        catch (Exception ex)
        {
            err = ex.Message;
            return false;
        }
    }

    public static bool TrySpawnTile(string tileName, int tileX, int tileY, out nint tilePtr, out string err)
    {
        tilePtr = 0;
        err = "";
        nint scenePtr = ResolveLiveBattleScene();
        if (scenePtr == 0) { err = "No active Battle scene"; return false; }
        if (GameResolver.SpawnTile == 0) { err = "SpawnTile not resolved"; return false; }
        if (!TryBuildByValStdString(tileName.Trim(), out NativeStdString nameStr, out err))
            return false;

        try
        {
            var fn = (delegate* unmanaged[Cdecl]<NativeStdString*, nint, nint>)GameResolver.SpawnTile;
            tilePtr = fn(&nameStr, scenePtr);
            if (tilePtr == 0) { err = $"SpawnTile('{tileName}') returned null"; return false; }

            if (ModTheMewCore.IsReadablePub(tilePtr + 0x18, 8) && GameResolver.EntityStart != 0)
            {
                nint ent = *(nint*)(tilePtr + 0x18);
                if (ent != 0) ((delegate* unmanaged[Cdecl]<nint, void>)GameResolver.EntityStart)(ent);
            }
            if (GameResolver.TacticsMove != 0)
            {
                ulong packed = ((ulong)(uint)tileX) | (((ulong)(uint)tileY) << 32);
                ((delegate* unmanaged[Cdecl]<nint, ulong, byte, byte, void>)GameResolver.TacticsMove)(tilePtr, packed, 1, 0);
            }
            return true;
        }
        catch (Exception ex)
        {
            err = ex.Message;
            return false;
        }
    }

    // ══════════════════════════════════════════════════════════════════
    //  HOUSE ECONOMY, CATTERY & BREEDING API (mew.house.*)
    // ══════════════════════════════════════════════════════════════════

    private static nint ResolveHouseInventoryPtr()
    {
        nint md = ModTheMewCore.CapturedDirector;
        if (md != 0 && ModTheMewCore.IsReadablePub(md + LiveGameState.DIR_FURNITURE, 8))
        {
            nint p = *(nint*)(md + LiveGameState.DIR_FURNITURE);
            if (p != 0 && ModTheMewCore.IsReadablePub(p, 0xC4))
            {
                _capturedHouseInv = p;
                return p;
            }
        }
        return (_capturedHouseInv != 0 && ModTheMewCore.IsReadablePub(_capturedHouseInv, 0xC4))
            ? _capturedHouseInv : 0;
    }

    public static bool IsHouseInventoryAvailable => ResolveHouseInventoryPtr() != 0;

    public static int GetHouseGold()
    {
        nint hi = ResolveHouseInventoryPtr();
        return hi != 0 ? *(int*)(hi + LiveGameState.HOUSE_GOLD) : 0;
    }

    public static bool SetHouseGold(int value)
    {
        nint hi = ResolveHouseInventoryPtr();
        if (hi == 0) return false;
        int clamped = Math.Max(0, value);
        *(int*)(hi + LiveGameState.HOUSE_GOLD) = clamped;
        nint house = InGameMenu.CachedHousePtr;
        if (house != 0 && ModTheMewCore.IsReadablePub(house + HOUSE_COIN_DISPLAY, 4))
            *(int*)(house + HOUSE_COIN_DISPLAY) = clamped;
        return true;
    }

    public static int GetHouseFood()
    {
        nint hi = ResolveHouseInventoryPtr();
        return hi != 0 ? *(int*)(hi + LiveGameState.HOUSE_FOOD) : 0;
    }

    public static bool SetHouseFood(int value)
    {
        nint hi = ResolveHouseInventoryPtr();
        if (hi == 0) return false;
        int clamped = Math.Max(0, value);
        *(int*)(hi + LiveGameState.HOUSE_FOOD) = clamped;
        nint house = InGameMenu.CachedHousePtr;
        if (house != 0 && ModTheMewCore.IsReadablePub(house + HOUSE_FOOD_DISPLAY, 4))
            *(int*)(house + HOUSE_FOOD_DISPLAY) = clamped;
        return true;
    }

    public static int GetBlankCollars()
    {
        nint hi = ResolveHouseInventoryPtr();
        return hi != 0 ? *(int*)(hi + LiveGameState.HOUSE_BLANK_COLLARS) : 0;
    }

    public static bool SetBlankCollars(int value)
    {
        nint hi = ResolveHouseInventoryPtr();
        if (hi == 0) return false;
        *(int*)(hi + LiveGameState.HOUSE_BLANK_COLLARS) = Math.Max(0, value);
        return true;
    }

    public static int GetStorageUpgrades()
    {
        nint hi = ResolveHouseInventoryPtr();
        return hi != 0 ? *(int*)(hi + LiveGameState.HOUSE_STORAGE) : 0;
    }

    public static bool TrySetCatNoBreed(long catId, bool blocked, out string message)
    {
        message = "";
        var live = LiveGameState.ReadAllCatsLive();
        foreach (var c in live)
        {
            if (c.CatId != catId) continue;
            if (c.CharPtr == 0 || !ModTheMewCore.IsReadablePub(c.CharPtr + LiveGameState.PCHAR_FLAGS, 8))
            {
                message = "CatData flags address unreadable";
                return false;
            }
            ulong flags = *(ulong*)(c.CharPtr + LiveGameState.PCHAR_FLAGS);
            if (blocked) flags |= FLAG_NO_BREED;
            else flags &= ~FLAG_NO_BREED;
            *(ulong*)(c.CharPtr + LiveGameState.PCHAR_FLAGS) = flags;
            message = $"Cat #{catId} ({c.Name}) noBreed={blocked}";
            return true;
        }
        message = $"Live cat #{catId} not found in CatDB";
        return false;
    }

    public static (double libido, double sexuality, double aggression, bool noBreed) ReadCatBreedingExtras(nint catDataPtr)
    {
        if (catDataPtr == 0 || !ModTheMewCore.IsReadablePub(catDataPtr, 0xC58))
            return (0, 0, 0, false);
        double libido = *(double*)(catDataPtr + CATDATA_LIBIDO);
        double sex = *(double*)(catDataPtr + CATDATA_SEXUALITY);
        double agg = *(double*)(catDataPtr + CATDATA_AGGRESSION);
        bool noBreed = (*(ulong*)(catDataPtr + LiveGameState.PCHAR_FLAGS) & FLAG_NO_BREED) != 0;
        return (libido, sex, agg, noBreed);
    }

    public static bool TryTriggerHousePassDay(out string message)
    {
        message = "";
        if (!string.Equals(InGameMenu.ActiveScene, "House", StringComparison.OrdinalIgnoreCase))
        {
            message = $"PassDay requires activeScene == 'House' (current: '{InGameMenu.ActiveScene}')";
            return false;
        }
        nint house = InGameMenu.CachedHousePtr;
        if (house == 0 || GameResolver.HousePassDay == 0)
        {
            message = "House instance or HousePassDay not ready";
            return false;
        }
        InGameMenu.EnqueueOnGameThread(() =>
        {
            ((delegate* unmanaged[Cdecl]<nint, void>)GameResolver.HousePassDay)(house);
        });
        message = "Queued House::PassDay on main thread";
        return true;
    }

    public static int GetWorldDifficulty()
    {
        nint md = ModTheMewCore.CapturedDirector;
        return (md != 0 && ModTheMewCore.IsReadablePub(md + LiveGameState.DIR_NEXT_EVENT_BONUS, 4))
            ? *(int*)(md + LiveGameState.DIR_NEXT_EVENT_BONUS) : 0;
    }

    public static bool SetWorldDifficulty(int value)
    {
        nint md = ModTheMewCore.CapturedDirector;
        if (md == 0 || !ModTheMewCore.IsReadablePub(md + LiveGameState.DIR_NEXT_EVENT_BONUS, 4)) return false;
        *(int*)(md + LiveGameState.DIR_NEXT_EVENT_BONUS) = Math.Clamp(value, 0, 999);
        return true;
    }

    public static int GetWorldAct()
    {
        nint md = ModTheMewCore.CapturedDirector;
        return (md != 0 && ModTheMewCore.IsReadablePub(md + LiveGameState.DIR_CURRENT_ACT, 4))
            ? *(int*)(md + LiveGameState.DIR_CURRENT_ACT) : 0;
    }

    public static bool IsHouseBoss()
    {
        nint md = ModTheMewCore.CapturedDirector;
        return md != 0 && ModTheMewCore.IsReadablePub(md + LiveGameState.DIR_HOUSE_BOSS, 1)
            && *(byte*)(md + LiveGameState.DIR_HOUSE_BOSS) != 0;
    }

    public static bool IsProductionSave()
    {
        nint md = ModTheMewCore.CapturedDirector;
        return md != 0 && ModTheMewCore.IsReadablePub(md + LiveGameState.DIR_IS_PRODUCTION, 1)
            && *(byte*)(md + LiveGameState.DIR_IS_PRODUCTION) != 0;
    }

    // ══════════════════════════════════════════════════════════════════
    //  TIMERS (mew.timers.*), HOTKEYS (mew.input.onKey), TEXT, AUDIO/VFX
    // ══════════════════════════════════════════════════════════════════

    private sealed class TimerEntry
    {
        public int Id;
        public string OwnerMod = "";
        public long NextFireMs;
        public long IntervalMs; // 0 = one-shot
        public Closure Callback = null!;
        public bool Canceled;
    }

    private sealed class HotkeyEntry
    {
        public int Id;
        public string OwnerMod = "";
        public string Spec = "";
        public int Vk;
        public bool NeedCtrl;
        public bool NeedAlt;
        public bool NeedShift;
        public bool WasDown;
        public Closure Callback = null!;
    }

    private static readonly object _timerLock = new();
    private static readonly List<TimerEntry> _timers = new();
    private static int _nextTimerId = 1;

    private static readonly object _hotkeyLock = new();
    private static readonly List<HotkeyEntry> _hotkeys = new();
    private static int _nextHotkeyId = 1;

    private static readonly object _textLock = new();
    private static readonly Dictionary<string, string> _textOverrides = new(StringComparer.OrdinalIgnoreCase);

    private static long _toastExpireMs;
    private static string _activeToast = "";
    private static long _lastPumpTickMs;

    public static int RegisterTimer(long delayMs, bool repeating, Closure callback, string? ownerMod = null)
    {
        if (callback == null) return 0;
        long d = Math.Max(0, delayMs);
        var entry = new TimerEntry
        {
            Id = Interlocked.Increment(ref _nextTimerId),
            OwnerMod = string.IsNullOrWhiteSpace(ownerMod) ? ModRegistry.CurrentLoadingModId : ownerMod!,
            NextFireMs = Environment.TickCount64 + d,
            IntervalMs = repeating ? Math.Max(16, d) : 0,
            Callback = callback,
        };
        lock (_timerLock) _timers.Add(entry);
        return entry.Id;
    }

    public static bool CancelTimer(int id)
    {
        lock (_timerLock)
        {
            for (int i = 0; i < _timers.Count; i++)
            {
                if (_timers[i].Id == id)
                {
                    _timers[i].Canceled = true;
                    _timers.RemoveAt(i);
                    return true;
                }
            }
        }
        return false;
    }

    public static int ActiveTimerCount { get { lock (_timerLock) return _timers.Count; } }

    public static int RegisterHotkey(string spec, Closure callback, out string err, string? ownerMod = null)
    {
        err = "";
        if (callback == null || !TryParseHotkeySpec(spec, out int vk, out bool ctrl, out bool alt, out bool shift))
        {
            err = $"Invalid hotkey spec '{spec}' (examples: 'F6', 'Ctrl+R', 'Alt+1', 'Ctrl+Shift+D')";
            return 0;
        }
        var entry = new HotkeyEntry
        {
            Id = Interlocked.Increment(ref _nextHotkeyId),
            OwnerMod = string.IsNullOrWhiteSpace(ownerMod) ? ModRegistry.CurrentLoadingModId : ownerMod!,
            Spec = spec.Trim(),
            Vk = vk,
            NeedCtrl = ctrl,
            NeedAlt = alt,
            NeedShift = shift,
            WasDown = (GetAsyncKeyState(vk) & 0x8000) != 0,
            Callback = callback,
        };
        lock (_hotkeyLock) _hotkeys.Add(entry);
        return entry.Id;
    }

    public static bool UnregisterHotkey(int id)
    {
        lock (_hotkeyLock) return _hotkeys.RemoveAll(h => h.Id == id) > 0;
    }

    public static bool IsKeyDown(string keyName)
        => TryParseHotkeySpec(keyName, out int vk, out bool ctrl, out bool alt, out bool shift)
           && ((GetAsyncKeyState(vk) & 0x8000) != 0)
           && (!ctrl || (GetAsyncKeyState(0x11) & 0x8000) != 0)
           && (!alt || (GetAsyncKeyState(0x12) & 0x8000) != 0)
           && (!shift || (GetAsyncKeyState(0x10) & 0x8000) != 0);

    public static List<(int id, string spec, string owner)> ListHotkeys()
    {
        lock (_hotkeyLock)
        {
            var res = new List<(int, string, string)>(_hotkeys.Count);
            foreach (var h in _hotkeys) res.Add((h.Id, h.Spec, h.OwnerMod));
            return res;
        }
    }

    public static void ResetModResources()
    {
        lock (_timerLock) _timers.Clear();
        lock (_hotkeyLock) _hotkeys.Clear();
        InGameMenu.ClearCustomButtons();
    }

    /// <summary>Called at 60 FPS from main game thread (`InGameMenu.PumpGameThreadQueue` / `VsHooks.PumpMainThread`).</summary>
    public static void PumpMainThreadTick()
    {
        long now = Environment.TickCount64;
        long prev = Interlocked.Read(ref _lastPumpTickMs);
        if (now - prev < 10)
            return;
        if (Interlocked.CompareExchange(ref _lastPumpTickMs, now, prev) != prev)
            return;

        Interlocked.Increment(ref _frameCounter);

        // Clear expired toast banner cleanly
        if (_toastExpireMs > 0 && now >= _toastExpireMs)
        {
            _toastExpireMs = 0;
            _activeToast = "";
            LobbyBridge.SetBanner("", 0);
        }

        // 1. Fire ready Lua timers
        List<TimerEntry>? due = null;
        lock (_timerLock)
        {
            for (int i = _timers.Count - 1; i >= 0; i--)
            {
                var t = _timers[i];
                if (t.Canceled) { _timers.RemoveAt(i); continue; }
                if (now >= t.NextFireMs)
                {
                    due ??= new List<TimerEntry>();
                    due.Add(t);
                    if (t.IntervalMs > 0)
                        t.NextFireMs = now + t.IntervalMs;
                    else
                        _timers.RemoveAt(i);
                }
            }
        }
        if (due != null)
        {
            for (int i = 0; i < due.Count; i++)
            {
                try { LuaEngine.InvokeClosureSafe(due[i].Callback, due[i].OwnerMod); }
                catch (Exception ex) { ModTheMewCore.Log($"[Timers] Error in timer #{due[i].Id}: {ex.Message}"); }
            }
        }

        // 2. Poll registered Lua hotkeys (rising-edge detection)
        List<HotkeyEntry>? fired = null;
        lock (_hotkeyLock)
        {
            if (_hotkeys.Count > 0)
            {
                bool ctrlDown = (GetAsyncKeyState(0x11) & 0x8000) != 0;
                bool altDown = (GetAsyncKeyState(0x12) & 0x8000) != 0;
                bool shiftDown = (GetAsyncKeyState(0x10) & 0x8000) != 0;
                for (int i = 0; i < _hotkeys.Count; i++)
                {
                    var h = _hotkeys[i];
                    bool keyDown = (GetAsyncKeyState(h.Vk) & 0x8000) != 0;
                    bool modsOk = (!h.NeedCtrl || ctrlDown) && (!h.NeedAlt || altDown) && (!h.NeedShift || shiftDown);
                    if (keyDown && !h.WasDown && modsOk)
                    {
                        fired ??= new List<HotkeyEntry>();
                        fired.Add(h);
                    }
                    h.WasDown = keyDown;
                }
            }
        }
        if (fired != null)
        {
            for (int i = 0; i < fired.Count; i++)
            {
                try { LuaEngine.InvokeClosureSafe(fired[i].Callback, fired[i].OwnerMod, DynValue.NewString(fired[i].Spec)); }
                catch (Exception ex) { ModTheMewCore.Log($"[Hotkeys] Error in hotkey '{fired[i].Spec}': {ex.Message}"); }
            }
        }
    }

    // ── Text Override Registry (mew.text.*) ──────────────────────────

    public static void SetTextOverride(string key, string value)
    {
        if (string.IsNullOrWhiteSpace(key)) return;
        lock (_textLock) _textOverrides[key.Trim()] = value ?? "";
    }

    public static string? GetTextOverride(string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        lock (_textLock) return _textOverrides.TryGetValue(key.Trim(), out var v) ? v : null;
    }

    public static bool RemoveTextOverride(string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return false;
        lock (_textLock) return _textOverrides.Remove(key.Trim());
    }

    public static Dictionary<string, string> GetAllTextOverrides()
    {
        lock (_textLock) return new Dictionary<string, string>(_textOverrides, StringComparer.OrdinalIgnoreCase);
    }

    // ── Audio, Toast & Confirm UI Helpers ────────────────────────────

    public static bool TryNextRadioSong(double fadeSec)
    {
        if (_capturedMewsic == 0 || GameResolver.MewsicNextRadioSong == 0) return false;
        InGameMenu.EnqueueOnGameThread(() =>
        {
            ((delegate* unmanaged[Cdecl]<nint, double, void>)GameResolver.MewsicNextRadioSong)(
                _capturedMewsic, Math.Clamp(fadeSec, 0.0, 10.0));
        });
        return true;
    }

    public static bool TryLoadSfxSet(string gonPath, bool preload)
    {
        if (_capturedAudioCore == 0 || GameResolver.AudioLoadSfxSet == 0 || string.IsNullOrWhiteSpace(gonPath))
            return false;
        string trimmed = gonPath.Trim();
        InGameMenu.EnqueueOnGameThread(() =>
        {
            if (TryBuildByValStdString(trimmed, out NativeStdString gs, out _))
            {
                ((delegate* unmanaged[Cdecl]<nint, NativeStdString*, byte, byte, void>)GameResolver.AudioLoadSfxSet)(
                    _capturedAudioCore, &gs, (byte)(preload ? 1 : 0), 0);
            }
        });
        return true;
    }

    public static List<string> GetLoadedSfxSets()
    {
        lock (_loadedSfxSets) return new List<string>(_loadedSfxSets);
    }

    public static void ShowToast(string message, int durationMs = 3500, int highlightKind = 3)
    {
        string text = message ?? "";
        _activeToast = text;
        _toastExpireMs = durationMs > 0 ? Environment.TickCount64 + Math.Clamp(durationMs, 300, 60000) : 0;
        HudBridge.SetCustomStatus(text);
        LobbyBridge.SetBanner(text, highlightKind);
        LuaEngine.EmitCustomDict("ui.toast", new Dictionary<string, object?>
        {
            ["message"] = text,
            ["durationMs"] = durationMs,
            ["kind"] = highlightKind,
        });
    }

    public static string ActiveToast => _activeToast;

    public static bool ShowConfirmDialog(string title, string message, Closure? onYes, Closure? onNo, string? ownerMod = null)
    {
        string owner = string.IsNullOrWhiteSpace(ownerMod) ? ModRegistry.CurrentLoadingModId : ownerMod!;
        string cap = string.IsNullOrWhiteSpace(title) ? "ModTheMew" : title;
        string body = message ?? "";

        // Under unattended automation (MODTHEMEW_AUTO_DISMISS_DIALOGS=1), resolve immediately without blocking UI
        if (string.Equals(Environment.GetEnvironmentVariable("MODTHEMEW_AUTO_DISMISS_DIALOGS"), "1", StringComparison.Ordinal))
        {
            if (onYes != null)
                InGameMenu.EnqueueOnGameThread(() => LuaEngine.InvokeClosureSafe(onYes, owner));
            return true;
        }

        var th = new Thread(() =>
        {
            int res = MessageBoxW(0, body, cap, MB_YESNO | MB_ICONQUESTION | MB_TOPMOST);
            Closure? cb = (res == IDYES) ? onYes : onNo;
            if (cb != null)
                InGameMenu.EnqueueOnGameThread(() => LuaEngine.InvokeClosureSafe(cb, owner));
        })
        {
            IsBackground = true,
            Name = "ModTheMew-Confirm",
        };
        th.Start();
        return true;
    }

    // ══════════════════════════════════════════════════════════════════
    //  INTERNAL HELPERS
    // ══════════════════════════════════════════════════════════════════

    private static bool HasAnySubscribers(string eventName)
        => EventBus.HasSubscribers(eventName, postfix: false) || EventBus.HasSubscribers(eventName, postfix: true);

    private static string ReadCharNameSafe(nint charPtr)
    {
        if (charPtr == 0) return "";
        if (ModTheMewCore.IsReadablePub(charPtr + CombatHooks.CHAR_NAME, 32))
        {
            string w = GameData.ReadWString(charPtr + CombatHooks.CHAR_NAME);
            if (!string.IsNullOrEmpty(w)) return w;
        }
        return ModTheMewCore.SafeReadGStringPub(charPtr + CombatHooks.CHAR_INTERNAL_NAME);
    }

    private static nint ResolveLiveBattleScene()
    {
        nint tc = CombatHooks.LastTurnControl;
        if (tc != 0 && ModTheMewCore.IsReadablePub(tc + 0x20, 8))
        {
            nint sc = *(nint*)(tc + 0x20);
            if (sc != 0 && ModTheMewCore.IsReadablePub(sc, 0x100)) return sc;
        }
        return CatSpawner.FindActiveWorld(tc);
    }

    private static nint ResolveLiveTacticsGrid()
    {
        var fighters = CombatHooks.GetOrderedFighterAddresses();
        for (int i = 0; i < fighters.Count; i++)
        {
            nint ch = fighters[i];
            if (ch != 0 && ModTheMewCore.IsReadablePub(ch + CHAR_TACTICS_GRID, 8))
            {
                nint grid = *(nint*)(ch + CHAR_TACTICS_GRID);
                if (grid != 0 && ModTheMewCore.IsReadablePub(grid, 0x40)) return grid;
            }
        }
        nint lvl = Phase5Hooks.LastLevelPtr;
        if (lvl != 0 && ModTheMewCore.IsReadablePub(lvl + LEVEL_TACTICS_GRID, 8))
        {
            nint grid = *(nint*)(lvl + LEVEL_TACTICS_GRID);
            if (grid != 0 && ModTheMewCore.IsReadablePub(grid, 0x40)) return grid;
        }
        return 0;
    }

    private static bool TryBuildByValStdString(string text, out NativeStdString result, out string err)
    {
        result = default;
        err = "";
        byte[] utf8 = Encoding.UTF8.GetBytes(text);
        if (utf8.Length > 512)
        {
            err = "String exceeds 512-byte safe CRT threshold";
            return false;
        }
        if (utf8.Length <= 15)
        {
            for (int i = 0; i < utf8.Length; i++) result.Buf[i] = utf8[i];
            result.Buf[utf8.Length] = 0;
            result.Size = (ulong)utf8.Length;
            result.Cap = 15;
            return true;
        }
        nint allocAddr = GameResolver.CatDataAlloc;
        if (allocAddr == 0) { err = "CatDataAlloc not resolved"; return false; }
        int cap = utf8.Length | 15;
        nint heapBuf = ((delegate* unmanaged[Cdecl]<nuint, nint>)allocAddr)((nuint)(cap + 1));
        if (heapBuf == 0) { err = "Game CRT allocation failed"; return false; }
        Marshal.Copy(utf8, 0, heapBuf, utf8.Length);
        *(byte*)(heapBuf + utf8.Length) = 0;
        fixed (NativeStdString* pRes = &result)
            *(nint*)pRes = heapBuf;
        result.Size = (ulong)utf8.Length;
        result.Cap = (ulong)cap;
        return true;
    }

    private static bool TryAssignGameStdString(nint stdStrPtr, string newValue)
    {
        nint assignAddr = GameResolver.StdStringAssign;
        if (stdStrPtr == 0 || assignAddr == 0) return false;
        byte[] utf8 = Encoding.UTF8.GetBytes(newValue);
        if (utf8.Length > 512) return false;
        fixed (byte* p = utf8)
        {
            ((delegate* unmanaged[Cdecl]<nint, byte*, nuint, nint>)assignAddr)(stdStrPtr, p, (nuint)utf8.Length);
        }
        return true;
    }

    private static bool TryParseHotkeySpec(string spec, out int vk, out bool ctrl, out bool alt, out bool shift)
    {
        vk = 0; ctrl = false; alt = false; shift = false;
        if (string.IsNullOrWhiteSpace(spec)) return false;

        string[] parts = spec.Split('+', StringSplitOptions.RemoveEmptyEntries);
        string keyTok = "";
        foreach (var raw in parts)
        {
            string tok = raw.Trim();
            if (tok.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) || tok.Equals("Control", StringComparison.OrdinalIgnoreCase))
                ctrl = true;
            else if (tok.Equals("Alt", StringComparison.OrdinalIgnoreCase))
                alt = true;
            else if (tok.Equals("Shift", StringComparison.OrdinalIgnoreCase))
                shift = true;
            else
                keyTok = tok;
        }
        if (string.IsNullOrEmpty(keyTok)) return false;

        string u = keyTok.ToUpperInvariant();
        if (u.Length == 1 && u[0] >= 'A' && u[0] <= 'Z') { vk = u[0]; return true; }
        if (u.Length == 1 && u[0] >= '0' && u[0] <= '9') { vk = u[0]; return true; }
        if (u.StartsWith("F", StringComparison.Ordinal) && int.TryParse(u.Substring(1), out int fn) && fn >= 1 && fn <= 12)
        {
            vk = 0x70 + (fn - 1);
            return true;
        }
        vk = u switch
        {
            "SPACE" => 0x20,
            "ENTER" or "RETURN" => 0x0D,
            "TAB" => 0x09,
            "ESC" or "ESCAPE" => 0x1B,
            "BACKSPACE" => 0x08,
            "DELETE" or "DEL" => 0x2E,
            "INSERT" or "INS" => 0x2D,
            "HOME" => 0x24,
            "END" => 0x23,
            "PAGEUP" or "PGUP" => 0x21,
            "PAGEDOWN" or "PGDN" => 0x22,
            "UP" => 0x26,
            "DOWN" => 0x28,
            "LEFT" => 0x25,
            "RIGHT" => 0x27,
            "OEM_3" or "TILDE" or "GRAVE" => 0xC0,
            _ => 0,
        };
        return vk != 0;
    }

    private static bool TryGetInt(Table t, string key, out int value)
    {
        DynValue v = t.Get(key);
        if (v.Type == DataType.Number) { value = (int)v.Number; return true; }
        value = 0;
        return false;
    }

    private static bool TryGetString(Table t, string key, out string value)
    {
        DynValue v = t.Get(key);
        if (v.Type == DataType.String) { value = v.String; return true; }
        value = "";
        return false;
    }
}
