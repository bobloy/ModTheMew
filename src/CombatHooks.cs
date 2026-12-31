using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace ModTheMew;

/// <summary>
/// Live combat roster cache, direct console command execution, and deep Character + Entity
/// ECS component inspection (v1.1.21239 verified struct offsets + MSVC x64 RTTI decoding).
/// Combat hook detours are installed via GameResolver.
/// </summary>
public static unsafe class CombatHooks
{
    private static nint _gameBase;
    private static Scanner.Section? _textSection;
    private static Scanner.Section? _rdataSection;

    // Console Command Processor ("Executed: " string xref)
    private static nint _consoleProcessorOriginal;
    private static nint _consoleProcessorThis;
    private static int _consoleProcCallCount;

    private static nint _lastTurnControl;
    private static int _recomputeCallCount;

    private static readonly Dictionary<string, nint> _activeFighters = new(StringComparer.OrdinalIgnoreCase);
    private static readonly List<nint> _orderedFighters = new();

    // ── Character struct field offsets (v1.1.21239 verified) ─────────
    public const int CHAR_ENTITY        = 0x18;   // glaiel::Entity* (from Component base)
    public const int CHAR_WORLD         = 0x20;   // glaiel::Scene* (from Component base)
    public const int CHAR_TOBJ          = 0x60;   // glaiel::TacticsObject*
    public const int CHAR_BRAIN         = 0x68;   // glaiel::Brain*
    public const int CHAR_GRID          = 0x80;   // glaiel::TacticsGrid*
    public const int CHAR_CAT_DATA      = 0x88;   // glaiel::CatData* (pcat_data)
    public const int CHAR_DEF_GON       = 0x240;  // const GonObject* data
    public const int CHAR_INTERNAL_NAME = 0x248;  // std::string name
    public const int CHAR_NAME          = 656;    // 0x290 glaiel::wstring display_name (UTF-16)
    public const int CHAR_CLASSNAME     = 0x2B0;  // std::string classname
    public const int CHAR_FACTION       = 0x350;  // int32 faction
    public const int CHAR_BRAIN_FACTION = 0x354;  // int32 brain_faction
    public const int CHAR_DISP_FACTION  = 0x358;  // int32 displayed_faction
    public const int CHAR_FACING        = 0x388;  // iVec2D orientation (x, y)
    public const int CHAR_IS_SUMMON     = 0x488;  // bool is_summon
    public const int CHAR_IS_PLAYER     = 1161;   // 0x489 bool is_player_cat
    public const int CHAR_HP            = 1200;   // 0x4B0 int32 health
    public const int CHAR_BARRIER_HP    = 1204;   // 0x4B4 int32 shield
    public const int CHAR_LIVES         = 1208;   // 0x4B8 int32 divine_shield
    public const int CHAR_MAX_HP        = 1212;   // 0x4BC int32 max_health
    public const int CHAR_IS_DEAD         = 1218;   // 0x4C2 bool dead
    public const int CHAR_COUNT_AS_DEAD   = 0x4C3;  // byte count_as_dead
    public const int CHAR_POSSIBLY_REVIVING = 0x4C4; // byte possibly_reviving
    public const int CHAR_PASSIVES_DEAD   = 0x4C5;  // byte passives_dead
    public const int CHAR_DIED_TO_DAMAGE  = 0x4C7;  // byte died_to_damage
    public const int CHAR_STR           = 1440;   // 0x5A0 int32 base_strength
    public const int CHAR_DEX           = 1444;
    public const int CHAR_CON           = 1448;
    public const int CHAR_INT           = 1452;
    public const int CHAR_SPD           = 1456;
    public const int CHAR_CHA           = 1460;
    public const int CHAR_LCK           = 1464;
    public const int CHAR_BASE_MOVE     = 1496;   // 0x5D8 int32 base_movement
    public const int CHAR_INITIATIVE    = 1500;   // 0x5DC int32 base_initiative
    public const int CHAR_MANA_REGEN    = 1504;   // 0x5E0 int32 base_mana_regen
    public const int CHAR_HP_REGEN      = 1508;   // 0x5E4 int32 base_health_regen
    public const int CHAR_MAX_MANA      = 1520;   // 0x5F0 int32 base_mana
    public const int CHAR_CRIT_CHANCE   = 1572;   // 0x624 int32 base_crit_chance
    public const int CHAR_BUFFED_STR    = 1776;   // int32 runtime stat
    public const int CHAR_BUFFED_DEX    = 1780;
    public const int CHAR_BUFFED_CON    = 1784;
    public const int CHAR_BUFFED_INT    = 1788;
    public const int CHAR_BUFFED_SPD    = 1792;
    public const int CHAR_IS_STATIC     = 3290;   // byte
    public const int CHAR_IS_INANIMATE  = 3291;   // byte
    public const int CHAR_IS_CHAMPION   = 3294;   // byte
    public const int CHAR_IS_ELITE      = 3295;   // byte
    public const int CHAR_TYPE            = 3316;   // int32: 0=Enemy, 1=Small, 2=Boss, 3=Cat, 4=Object
    public const int CHAR_BASIC_MOVES_USED = 0xD3C; // int32 basic_moves_used
    public const int CHAR_SPELLS_USED     = 0xD44;  // int32 spells_used
    public const int CHAR_CACHED_PASSIVES = 0xE70;  // podvector<Passive*>: +0 cap, +4 count, +8 data
    public const int CHAR_CACHED_AURAS    = 0xE80;  // podvector<Passive*>: +0 cap, +4 count, +8 data

    // ── TurnControl pointer chain offsets (v1.1 + v1.2 verified) ─────
    public const int TYPEID_TURN_CONTROL = 2133;   // v1.1 baseline; runtime uses GameResolver.TypeIdTurnControl (2133 v1.1 -> 2141 v1.2)
    public const int TURN_CONTROL_MIN_SIZE = 0x178;
    public const int TC_CTX              = 0x18;
    public const int CTX_ENTITY          = 0x08;
    public const int ENTITY_STATE_BLK    = 0x20;
    public const int STATE_BLK_CHAR_LIST = 0x1F90; // Character (505 * 0x10); runtime uses GameOffsets.SceneCharListOffset
    public const int CHAR_LIST_COUNT     = 12;
    public const int CHAR_LIST_DATA      = 16;

    // ── Entity / Component / Passive ECS offsets (v1.1.21239 verified) ─
    private const int ENTITY_COMPONENTS_CAP   = 0x20;
    private const int ENTITY_COMPONENTS_COUNT = 0x24;
    private const int ENTITY_COMPONENTS_DATA  = 0x28;
    private const int COMP_OBJ_ID             = 0x08;
    private const int COMP_ENTITY_ENABLED     = 0x0E;
    private const int COMP_DELETED            = 0x0F;
    private const int COMP_ENABLED            = 0x10;
    private const int COMP_STARTED            = 0x11;
    private const int PASSIVE_CHARACTER       = 0x38;
    private const int PASSIVE_PRIORITY        = 0x58;
    private const int PASSIVE_STACKS          = 0x5C;
    private const int PASSIVE_PENDING_REMOVAL = 0x75;
    private const int GON_OBJECT_NAME         = 0x88;

    public static nint LastTurnControl => _lastTurnControl;
    public static string LastActiveFighterName => CoreCombatUtil.ActiveTurnTaker;
    public static bool IsCommandReady => _consoleProcessorThis != 0;

    public static void Init(nint gameBase)
    {
        _gameBase = gameBase;
        _textSection = Scanner.FindSection(gameBase, ".text");
        _rdataSection = Scanner.FindSection(gameBase, ".rdata");

        if (_textSection == null || _rdataSection == null)
        {
            ModTheMewCore.Log("[Combat] Missing .text or .rdata section");
            return;
        }

        HookConsoleProcessor();
    }

    /// <summary>Backwards-compatible no-op; combat hooks are installed via GameResolver.</summary>
    public static void HookCombatFunctions(nint gameBase)
    {
        _gameBase = gameBase;
    }

    // ── Direct Console Command Processor ─────────────────────────────

    private static void HookConsoleProcessor()
    {
        if (_rdataSection == null || _textSection == null) return;
        var rdata = _rdataSection.Value;
        var text = _textSection.Value;

        var hits = Scanner.FindString(rdata.Address, rdata.Size, "Executed: ");
        if (hits.Count == 0) return;

        var xrefs = Scanner.FindXrefs(text.Address, text.Size, hits[0]);
        if (xrefs.Count == 0) return;

        nint funcStart = Scanner.FindFunctionStart(xrefs[0]);
        if (funcStart == 0) return;

        try
        {
            Hooker.Hook(funcStart,
                (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, nint, nint>)&ConsoleProcessorDetour,
                out _consoleProcessorOriginal);
            ModTheMewCore.Log($"[Console] Command processor hooked @ RVA 0x{Scanner.ToRva(funcStart, _gameBase):X}");
        }
        catch (Exception ex)
        {
            ModTheMewCore.Log($"[Console] Hook failed: {ex.Message}");
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static nint ConsoleProcessorDetour(nint thisPtr, nint a2, nint a3, nint a4)
    {
        _consoleProcCallCount++;
        _consoleProcessorThis = thisPtr;

        if (_consoleProcCallCount <= 10 && a2 != 0 && ModTheMewCore.IsReadablePub(a2, 32))
        {
            string cmd = ModTheMewCore.SafeReadGStringPub(a2);
            if (cmd.Length > 0)
                ModTheMewCore.Log($"[Console] #{_consoleProcCallCount} \"{cmd}\"");
        }

        var original = (delegate* unmanaged[Cdecl]<nint, nint, nint, nint, nint>)_consoleProcessorOriginal;
        return original(thisPtr, a2, a3, a4);
    }

    /// <summary>Execute a console command directly through the captured engine processor.</summary>
    public static bool ExecuteCommand(string command)
    {
        if (_consoleProcessorOriginal == 0 || _consoleProcessorThis == 0 || string.IsNullOrEmpty(command))
            return false;

        byte[] cmdBytes = Encoding.ASCII.GetBytes(command);
        byte* buf = stackalloc byte[32];
        NativeMemory.Clear(buf, 32);

        nint heapAlloc = 0;
        try
        {
            if (cmdBytes.Length <= 15)
            {
                for (int i = 0; i < cmdBytes.Length; i++) buf[i] = cmdBytes[i];
                *(long*)(buf + 16) = cmdBytes.Length;
                *(long*)(buf + 24) = 15;
            }
            else
            {
                heapAlloc = Marshal.AllocHGlobal(cmdBytes.Length + 1);
                Marshal.Copy(cmdBytes, 0, heapAlloc, cmdBytes.Length);
                *(byte*)(heapAlloc + cmdBytes.Length) = 0;
                *(nint*)(buf + 0) = heapAlloc;
                *(long*)(buf + 16) = cmdBytes.Length;
                *(long*)(buf + 24) = cmdBytes.Length + 16;
            }

            var fn = (delegate* unmanaged[Cdecl]<nint, nint, nint, nint, nint>)_consoleProcessorOriginal;
            fn(_consoleProcessorThis, (nint)buf, 0, 0);
            return true;
        }
        finally
        {
            if (heapAlloc != 0)
                Marshal.FreeHGlobal(heapAlloc);
        }
    }

    // ── Live Combatant Cache (Instant O(N) TurnControl Traversal) ────

    public static int GetCachedFighterCount()
    {
        lock (_activeFighters) return _orderedFighters.Count;
    }

    public static List<nint> GetOrderedFighterAddresses()
    {
        lock (_activeFighters) return new List<nint>(_orderedFighters);
    }

    public static void RegisterLiveCharacter(nint charPtr)
    {
        if (charPtr == 0 || !ModTheMewCore.IsReadablePub(charPtr, 0xD20)) return;
        string name = GameData.ReadWString(charPtr + CHAR_NAME);
        lock (_activeFighters)
        {
            if (!_orderedFighters.Contains(charPtr))
                _orderedFighters.Add(charPtr);
            if (!string.IsNullOrEmpty(name))
                _activeFighters[name] = charPtr;
        }
    }

    public static nint ResolveFighterPtr(string nameOrHex)
    {
        if (string.IsNullOrWhiteSpace(nameOrHex)) return 0;
        if (nameOrHex.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
            long.TryParse(nameOrHex.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out long addr))
            return (nint)addr;
        return GetFighterAddress(nameOrHex);
    }

    /// <summary>
    /// Pure read-only validation proving `ptr` is a live, non-deleted `TurnControl` component
    /// registered in its owning `Scene`'s `ComponentLists[TypeIdTurnControl]` (`Scene+0x18`).
    /// Never invokes vtable methods, so passing arbitrary pointers (e.g. LevelLoader args) is safe.
    /// </summary>
    public static bool IsValidTurnControl(nint ptr)
    {
        if (ptr == 0 || !ModTheMewCore.IsReadablePub(ptr, TURN_CONTROL_MIN_SIZE))
            return false;
        if (*(byte*)(ptr + COMP_DELETED) != 0)
            return false;

        nint ctx = *(nint*)(ptr + TC_CTX);
        if (ctx == 0 || !ModTheMewCore.IsReadablePub(ctx, CTX_ENTITY + 8))
            return false;

        nint scene = *(nint*)(ctx + CTX_ENTITY);
        if (scene == 0 || !ModTheMewCore.IsReadablePub(scene, ENTITY_STATE_BLK + 8))
            return false;

        nint compScene = *(nint*)(ptr + CHAR_WORLD);
        if (compScene != 0 && compScene != scene)
            return false;

        if (!ModTheMewCore.IsReadablePub(scene + 0x18, 8))
            return false;
        nint rawLists = *(nint*)(scene + 0x18);
        if (rawLists == 0)
            return false;

        nint tcVec = rawLists + GameResolver.TypeIdTurnControl * 0x10;
        if (!ModTheMewCore.IsReadablePub(tcVec, 0x10))
            return false;

        int tcCount = *(int*)(tcVec + 0x04);
        nint tcItems = *(nint*)(tcVec + 0x08);
        if (tcCount <= 0 || tcCount > 16 || tcItems == 0 || !ModTheMewCore.IsReadablePub(tcItems, tcCount * 8))
            return false;

        for (int i = 0; i < tcCount; i++)
        {
            if (*(nint*)(tcItems + i * 8) == ptr)
                return true;
        }
        return false;
    }

    /// <summary>Locate and validate the active `TurnControl` component on `scene`.</summary>
    public static nint FindTurnControlInScene(nint scene)
    {
        if (scene == 0) return 0;
        nint tc = CoreThread.GetFirstSceneComponent(scene, GameResolver.TypeIdTurnControl);
        return IsValidTurnControl(tc) ? tc : 0;
    }

    /// <summary>
    /// Resolve a validated active `TurnControl*` in priority order:
    ///   1. `preferredTc` (if valid `Scene[TypeIdTurnControl]` component)
    ///   2. `Scene[TypeIdTurnControl]` on `preferredScene` (if provided)
    ///   3. Cached `_lastTurnControl` (if still live and valid)
    ///   4. `Scene[TypeIdTurnControl]` on `MewDirector`'s active `"Battle"` scene.
    /// </summary>
    public static nint ResolveActiveTurnControl(nint preferredTc = 0, nint preferredScene = 0)
    {
        if (preferredTc != 0 && IsValidTurnControl(preferredTc))
        {
            _lastTurnControl = preferredTc;
            return preferredTc;
        }

        if (preferredScene != 0)
        {
            nint sceneTc = FindTurnControlInScene(preferredScene);
            if (sceneTc != 0)
            {
                _lastTurnControl = sceneTc;
                return sceneTc;
            }
        }

        nint cached = _lastTurnControl;
        if (cached != 0)
        {
            if (IsValidTurnControl(cached))
                return cached;
            _lastTurnControl = 0;
        }

        nint battleScene = CoreThread.FindActiveScenePtr("Battle");
        if (battleScene != 0)
        {
            nint battleTc = FindTurnControlInScene(battleScene);
            if (battleTc != 0)
            {
                _lastTurnControl = battleTc;
                return battleTc;
            }
        }

        return 0;
    }

    /// <summary>
    /// Refresh the live combatant cache instantaneously from TurnControl+0x18 -> +0x08 -> +0x18/+0x20 -> Character list.
    /// Validates `turnControlPtr` against `Scene.ComponentLists[TypeIdTurnControl]` before caching `_lastTurnControl`.
    /// </summary>
    public static int RefreshFromTurnControl(nint turnControlPtr, bool verbose = false)
    {
        if (!IsValidTurnControl(turnControlPtr)) return 0;
        _lastTurnControl = turnControlPtr;

        nint ctx = *(nint*)(turnControlPtr + TC_CTX);
        nint entity = *(nint*)(ctx + CTX_ENTITY);
        int charListOff = GameOffsets.SceneCharListOffset;
        int count = 0;
        nint data = 0;
        bool haveRawList = false;

        // Prefer `Scene+0x18` (`ComponentLists[TypeIdCharacter]`): it is updated synchronously on every
        // `SpawnWithCatData` / `Component::Destroy` call, whereas `Scene+0x20` (`CachedActiveComponentLists[TypeIdCharacter]`)
        // is lazily rebuilt on the next `Scene::UpdateCachedList` (and can temporarily hold stale destroyed
        // cover props or omit newly spawned cats right after arena layout / match setup).
        if (ModTheMewCore.IsReadablePub(entity + 0x18, 8))
        {
            nint rawLists = *(nint*)(entity + 0x18);
            if (rawLists != 0 && ModTheMewCore.IsReadablePub(rawLists + charListOff, 0x10))
            {
                nint rawVec = rawLists + charListOff;
                int rawCount = *(int*)(rawVec + 0x04);
                nint rawData = *(nint*)(rawVec + 0x08);
                if (rawCount >= 0 && rawCount <= 512 && (rawCount == 0 || (rawData != 0 && ModTheMewCore.IsReadablePub(rawData, rawCount * 8))))
                {
                    count = rawCount;
                    data = rawData;
                    haveRawList = true;
                }
            }
        }

        if (!haveRawList)
        {
            nint stateBlk = *(nint*)(entity + ENTITY_STATE_BLK);
            if (stateBlk == 0 || !ModTheMewCore.IsReadablePub(stateBlk, charListOff + 8)) return 0;
            nint charList = *(nint*)(stateBlk + charListOff);
            if (charList == 0 || !ModTheMewCore.IsReadablePub(charList, CHAR_LIST_DATA + 8)) return 0;
            count = *(int*)(charList + CHAR_LIST_COUNT);
            data = *(nint*)(charList + CHAR_LIST_DATA);
        }

        if (count <= 0)
        {
            lock (_activeFighters)
            {
                _orderedFighters.Clear();
                _activeFighters.Clear();
            }
            return 0;
        }
        if (count > 512 || data == 0 || !ModTheMewCore.IsReadablePub(data, count * 8)) return 0;

        var freshOrder = new List<nint>(count);
        var freshByName = new Dictionary<string, nint>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < count; i++)
        {
            nint charPtr = *(nint*)(data + i * 8);
            if (charPtr == 0 || !ModTheMewCore.IsReadablePub(charPtr, 0xD20)) continue;

            // Always exclude deleted or disabled components/entities so stale cover props or corpses never leak.
            if (*(byte*)(charPtr + 0x0F) != 0 || *(byte*)(charPtr + 0x0E) == 0 || *(byte*)(charPtr + 0x10) == 0)
                continue;
            nint entPtr = *(nint*)(charPtr + 0x18);
            if (entPtr == 0 || !ModTheMewCore.IsReadablePub(entPtr, 0x20) || *(byte*)(entPtr + 0x18) != 0)
                continue;

            freshOrder.Add(charPtr);

            string name = GameData.ReadWString(charPtr + CHAR_NAME);
            if (!string.IsNullOrEmpty(name) && !freshByName.ContainsKey(name))
                freshByName[name] = charPtr;
        }

        lock (_activeFighters)
        {
            _orderedFighters.Clear();
            _orderedFighters.AddRange(freshOrder);
            _activeFighters.Clear();
            foreach (var kv in freshByName)
                _activeFighters[kv.Key] = kv.Value;
        }

        if (verbose)
        {
            int combatants = 0;
            foreach (nint p in freshOrder)
            {
                int type = *(int*)(p + CHAR_TYPE);
                bool isStatic = *(byte*)(p + CHAR_IS_STATIC) != 0;
                if (type != 4 && !isStatic) combatants++;
            }
            ModTheMewCore.Log($"[Combat] Instant TurnControl cache: {combatants} combatant(s) ({freshOrder.Count} total entities)");
        }

        return freshOrder.Count;
    }

    public static List<FighterInfo> GetActiveFighters()
    {
        var result = new List<FighterInfo>();
        List<nint> snapshot;
        lock (_activeFighters) snapshot = new List<nint>(_orderedFighters);
        foreach (nint ptr in snapshot)
        {
            var fighter = ReadFighter(ptr);
            if (fighter != null)
                result.Add(fighter);
        }
        return result;
    }

    public static FighterInfo? GetFighter(string name)
    {
        lock (_activeFighters)
        {
            if (_activeFighters.TryGetValue(name, out nint addr))
                return ReadFighter(addr);
        }
        return null;
    }

    public static Dictionary<string, nint> GetActiveFighterAddresses()
    {
        lock (_activeFighters) return new Dictionary<string, nint>(_activeFighters);
    }

    public static nint GetFighterAddress(string name)
    {
        lock (_activeFighters)
        {
            return _activeFighters.TryGetValue(name, out nint addr) ? addr : 0;
        }
    }

    /// <summary>Call Character::recompute_stats(Character*, Ability*, bool) resolved by GameResolver.</summary>
    public static void RecomputeStats(nint characterPtr)
    {
        var fn = GameResolver.Get("RecomputeStats");
        if (fn == null || !fn.Ok || characterPtr == 0)
        {
            ModTheMewCore.Log("[Combat] RecomputeStats skipped: target invalid or unresolved");
            return;
        }
        _recomputeCallCount++;
        var call = (delegate* unmanaged[Cdecl]<nint, nint, byte, void>)fn.Addr;
        call(characterPtr, 0, 1);
    }

    public static (int activeFighter, int damage, int statRecompute, int turnStart) GetHookCounts()
    {
        var counts = CoreCombatUtil.GetTurnCounts();
        return (counts.begin, 0, _recomputeCallCount, counts.begin);
    }

    /// <summary>Backwards-compatible instant combat cache refresh (replaces retired heap stat scan).</summary>
    public static void ScanForStatPatterns()
    {
        if (_lastTurnControl != 0)
            RefreshFromTurnControl(_lastTurnControl, verbose: true);
    }

    /// <summary>Backwards-compatible combatant lookup by name (replaces retired UTF-16 heap scan).</summary>
    public static void ScanHeapForCombatCharsByName(string[] names)
    {
        if (_lastTurnControl != 0)
            RefreshFromTurnControl(_lastTurnControl, verbose: false);
        if (names == null || names.Length == 0) return;

        var wanted = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
        foreach (nint ptr in GetOrderedFighterAddresses())
        {
            var f = ReadFighter(ptr);
            if (f != null && wanted.Contains(f.Name))
            {
                ModTheMewCore.Log($"[Combat] Matched live combatant \"{f.Name}\" HP={f.Hp}/{f.MaxHp} @ 0x{ptr:X}");
            }
        }
    }

    // ── Character & Entity ECS Component Inspector ───────────────────

    public sealed class ComponentInspection
    {
        public nint Ptr { get; init; }
        public nint VtablePtr { get; init; }
        public int VtableRva { get; init; }
        public string TypeName { get; init; } = "";
        public string RawRttiName { get; init; } = "";
        public int TypeId { get; init; } = -1;
        public uint ObjId { get; init; }
        public bool Enabled { get; init; }
        public bool Deleted { get; init; }
        public bool Started { get; init; }
        public bool IsPassive { get; init; }
        public bool IsStatus { get; init; }
        public bool IsPassiveOrStatus { get; init; }
        public int Priority { get; init; }
        public int Stacks { get; init; }
        public bool PendingRemoval { get; init; }
    }

    public sealed class CharacterInspection
    {
        public nint CharPtr { get; init; }
        public string Name { get; init; } = "";
        public string InternalName { get; init; } = "";
        public string ClassName { get; init; } = "";
        public int Hp { get; init; }
        public int MaxHp { get; init; }
        public int Shield { get; init; }
        public int DivineShield { get; init; }
        public bool Dead { get; init; }
        public bool CountAsDead { get; init; }
        public bool PossiblyReviving { get; init; }
        public bool PassivesDead { get; init; }
        public bool DiedToDamage { get; init; }
        public bool IsPlayerCat { get; init; }
        public bool IsSummon { get; init; }
        public bool IsChampion { get; init; }
        public bool IsElite { get; init; }
        public int BaseMove { get; init; }
        public int Initiative { get; init; }
        public int ManaRegen { get; init; }
        public int HpRegen { get; init; }
        public int CritChance { get; init; }
        public int BasicMovesUsed { get; init; }
        public int SpellsUsed { get; init; }
        public int Type { get; init; }
        public int Faction { get; init; }
        public int BrainFaction { get; init; }
        public int DisplayedFaction { get; init; }
        public bool HasTile { get; init; }
        public int TileX { get; init; }
        public int TileY { get; init; }
        public int FacingX { get; init; }
        public int FacingY { get; init; }
        public nint EntityPtr { get; init; }
        public nint WorldPtr { get; init; }
        public nint TacticsObjPtr { get; init; }
        public nint BrainPtr { get; init; }
        public string BrainTypeName { get; init; } = "";
        public nint CatDataPtr { get; init; }
        public string GonDefName { get; init; } = "";
        public bool HasCatData { get; init; }
        public ulong CatFlags { get; init; }
        public ulong CatSaveId { get; init; }
        public bool IsClone { get; init; }
        public int CatLevel { get; init; }
        public string CatCollar { get; init; } = "";
        public List<string> Abilities { get; init; } = new();
        public List<ComponentInspection> Components { get; init; } = new();
        public List<ComponentInspection> ActiveStatusesAndPassives { get; init; } = new();
    }

    public static CharacterInspection? InspectCharacter(string nameOrHex)
    {
        nint ptr = ResolveFighterPtr(nameOrHex);
        return ptr != 0 ? InspectCharacter((IntPtr)ptr) : null;
    }

    /// <summary>
    /// Safely inspect a live Character*, its linked CatData*, its Brain*, and all active ECS
    /// Component* instances on its Entity (Entity+0x20 podvector&lt;Component*&gt;), including
    /// active battle Statuses and Passives with stack counts. Pure memory read (zero native calls).
    /// </summary>
    public static CharacterInspection? InspectCharacter(IntPtr charPtr)
    {
        nint ch = charPtr;
        if (ch == 0 || !ModTheMewCore.IsReadablePub(ch, 0xD00))
            return null;

        try
        {
            nint entityPtr = *(nint*)(ch + CHAR_ENTITY);
            nint worldPtr = *(nint*)(ch + CHAR_WORLD);
            nint tacticsObjPtr = *(nint*)(ch + CHAR_TOBJ);
            nint brainPtr = *(nint*)(ch + CHAR_BRAIN);
            nint catDataPtr = *(nint*)(ch + CHAR_CAT_DATA);
            nint gonDefPtr = *(nint*)(ch + CHAR_DEF_GON);

            string displayName = ModTheMewCore.IsReadablePub(ch + CHAR_NAME, 32)
                ? SafeReadWString(ch + CHAR_NAME)
                : "";
            string internalName = ModTheMewCore.SafeReadGStringPub(ch + CHAR_INTERNAL_NAME);
            string className = ModTheMewCore.SafeReadGStringPub(ch + CHAR_CLASSNAME);
            string gonDefName = (gonDefPtr != 0 && ModTheMewCore.IsReadablePub(gonDefPtr + GON_OBJECT_NAME, 32))
                ? ModTheMewCore.SafeReadGStringPub(gonDefPtr + GON_OBJECT_NAME)
                : "";
            if (string.IsNullOrEmpty(gonDefName))
                gonDefName = internalName;

            string effectiveName = !string.IsNullOrEmpty(displayName) ? displayName : internalName;

            int hp = *(int*)(ch + CHAR_HP);
            int shield = *(int*)(ch + CHAR_BARRIER_HP);
            int divineShield = *(int*)(ch + CHAR_LIVES);
            int maxHp = *(int*)(ch + CHAR_MAX_HP);
            bool dead = *(byte*)(ch + CHAR_IS_DEAD) != 0;
            bool countAsDead = *(byte*)(ch + CHAR_COUNT_AS_DEAD) != 0;
            bool possiblyReviving = *(byte*)(ch + CHAR_POSSIBLY_REVIVING) != 0;
            bool passivesDead = *(byte*)(ch + CHAR_PASSIVES_DEAD) != 0;
            bool diedToDamage = *(byte*)(ch + CHAR_DIED_TO_DAMAGE) != 0;
            bool isPlayer = *(byte*)(ch + CHAR_IS_PLAYER) != 0;
            bool isSummon = *(byte*)(ch + CHAR_IS_SUMMON) != 0;
            bool isChampion = *(byte*)(ch + CHAR_IS_CHAMPION) != 0;
            bool isElite = *(byte*)(ch + CHAR_IS_ELITE) != 0;
            int baseMove = *(int*)(ch + CHAR_BASE_MOVE);
            int initiative = *(int*)(ch + CHAR_INITIATIVE);
            int manaRegen = *(int*)(ch + CHAR_MANA_REGEN);
            int hpRegen = *(int*)(ch + CHAR_HP_REGEN);
            int critChance = *(int*)(ch + CHAR_CRIT_CHANCE);
            bool hasUsageCounters = ModTheMewCore.IsReadablePub(ch + CHAR_BASIC_MOVES_USED, 12);
            int basicMovesUsed = hasUsageCounters ? *(int*)(ch + CHAR_BASIC_MOVES_USED) : 0;
            int spellsUsed = hasUsageCounters ? *(int*)(ch + CHAR_SPELLS_USED) : 0;
            int charType = ModTheMewCore.IsReadablePub(ch + CHAR_TYPE, 4) ? *(int*)(ch + CHAR_TYPE) : -1;

            int faction = *(int*)(ch + CHAR_FACTION);
            int brainFaction = *(int*)(ch + CHAR_BRAIN_FACTION);
            int dispFaction = *(int*)(ch + CHAR_DISP_FACTION);

            bool hasTile = CoreCombatUtil.TryGetTile(ch, out int tileX, out int tileY);
            CoreCombatUtil.TryGetFacing(ch, out int facingX, out int facingY);

            string brainTypeName = "";
            if (brainPtr != 0 && TryReadRttiInfo(brainPtr, out string btShort, out _, out _, out _, out _, out _, out _))
                brainTypeName = btShort;

            bool hasCatData = false;
            ulong catFlags = 0;
            ulong catSaveId = 0;
            bool isClone = false;
            int catLevel = 0;
            string catCollar = "";

            if (catDataPtr != 0 && ModTheMewCore.IsReadablePub(catDataPtr, 0xC58))
            {
                hasCatData = true;
                catFlags = *(ulong*)(catDataPtr + LiveGameState.PCHAR_FLAGS);
                catSaveId = *(ulong*)(catDataPtr + LiveGameState.PCHAR_CAT_ID);
                isClone = (catSaveId == ulong.MaxValue);
                catLevel = *(int*)(catDataPtr + LiveGameState.PCHAR_LEVEL);
                catCollar = ModTheMewCore.SafeReadGStringPub(catDataPtr + LiveGameState.PCHAR_CLASS);
                if (string.IsNullOrEmpty(effectiveName))
                    effectiveName = SafeReadWString(catDataPtr + LiveGameState.PCHAR_NAME);
            }

            var abilities = ReadCharacterAbilities(ch);
            var components = new List<ComponentInspection>();
            var statusesAndPassives = new List<ComponentInspection>();
            ReadEntityComponents(entityPtr, ch, components, statusesAndPassives);

            return new CharacterInspection
            {
                CharPtr = ch,
                Name = effectiveName,
                InternalName = internalName,
                ClassName = className,
                Hp = hp,
                MaxHp = maxHp,
                Shield = shield,
                DivineShield = divineShield,
                Dead = dead,
                CountAsDead = countAsDead,
                PossiblyReviving = possiblyReviving,
                PassivesDead = passivesDead,
                DiedToDamage = diedToDamage,
                IsPlayerCat = isPlayer,
                IsSummon = isSummon,
                IsChampion = isChampion,
                IsElite = isElite,
                BaseMove = baseMove,
                Initiative = initiative,
                ManaRegen = manaRegen,
                HpRegen = hpRegen,
                CritChance = critChance,
                BasicMovesUsed = basicMovesUsed,
                SpellsUsed = spellsUsed,
                Type = charType,
                Faction = faction,
                BrainFaction = brainFaction,
                DisplayedFaction = dispFaction,
                HasTile = hasTile,
                TileX = tileX,
                TileY = tileY,
                FacingX = facingX,
                FacingY = facingY,
                EntityPtr = entityPtr,
                WorldPtr = worldPtr,
                TacticsObjPtr = tacticsObjPtr,
                BrainPtr = brainPtr,
                BrainTypeName = brainTypeName,
                CatDataPtr = catDataPtr,
                GonDefName = gonDefName,
                HasCatData = hasCatData,
                CatFlags = catFlags,
                CatSaveId = catSaveId,
                IsClone = isClone,
                CatLevel = catLevel,
                CatCollar = catCollar,
                Abilities = abilities,
                Components = components,
                ActiveStatusesAndPassives = statusesAndPassives,
            };
        }
        catch (Exception ex)
        {
            ModTheMewCore.Log($"[Combat] InspectCharacter(0x{ch:X}) failed: {ex.Message}");
            return null;
        }
    }

    private static List<string> ReadCharacterAbilities(nint ch)
    {
        var list = new List<string>();
        try
        {
            nint[] fixedSlots = { *(nint*)(ch + 0xD0), *(nint*)(ch + 0xD8), *(nint*)(ch + 0xE0) };
            foreach (nint ab in fixedSlots)
            {
                string n = CoreCombatUtil.ReadAbilityGonName(ab);
                if (!string.IsNullOrEmpty(n) && !list.Contains(n)) list.Add(n);
            }

            int spellCount = *(int*)(ch + 0xEC);
            nint spellData = *(nint*)(ch + 0xF0);
            if (spellCount > 0 && spellCount <= 32 && spellData != 0 && ModTheMewCore.IsReadablePub(spellData, spellCount * 8))
            {
                for (int i = 0; i < spellCount; i++)
                {
                    string n = CoreCombatUtil.ReadAbilityGonName(*(nint*)(spellData + i * 8));
                    if (!string.IsNullOrEmpty(n) && !list.Contains(n)) list.Add(n);
                }
            }
        }
        catch { }
        return list;
    }

    private static void ReadEntityComponents(
        nint entityPtr,
        nint ownerCharPtr,
        List<ComponentInspection> allOut,
        List<ComponentInspection> passivesOut)
    {
        if (entityPtr == 0 || !ModTheMewCore.IsReadablePub(entityPtr, 0x38))
            return;

        int cap = *(int*)(entityPtr + ENTITY_COMPONENTS_CAP);
        int count = *(int*)(entityPtr + ENTITY_COMPONENTS_COUNT);
        nint dataPtr = *(nint*)(entityPtr + ENTITY_COMPONENTS_DATA);

        if (count <= 0 || count > 256 || cap < count || cap > 4096 || dataPtr == 0)
            return;
        if (!ModTheMewCore.IsReadablePub(dataPtr, count * 8))
            return;

        for (int i = 0; i < count; i++)
        {
            try
            {
                nint comp = *(nint*)(dataPtr + i * 8);
                if (comp == 0 || !ModTheMewCore.IsReadablePub(comp, 0x38))
                    continue;

                uint objId = *(uint*)(comp + COMP_OBJ_ID);
                bool entityEnabled = *(byte*)(comp + COMP_ENTITY_ENABLED) != 0;
                bool deleted = *(byte*)(comp + COMP_DELETED) != 0;
                bool compEnabled = *(byte*)(comp + COMP_ENABLED) != 0;
                bool started = *(byte*)(comp + COMP_STARTED) != 0;

                TryReadRttiInfo(
                    comp,
                    out string shortName,
                    out string rawRtti,
                    out nint vtable,
                    out int vtableRva,
                    out int typeId,
                    out bool rttiIsPassive,
                    out bool rttiIsStatus);

                bool isPassiveOrStatus = rttiIsPassive || rttiIsStatus;
                int priority = 0;
                int stacks = 0;
                bool pendingRemoval = false;

                if (isPassiveOrStatus && comp != ownerCharPtr && ModTheMewCore.IsReadablePub(comp, 0x78))
                {
                    priority = *(int*)(comp + PASSIVE_PRIORITY);
                    stacks = *(int*)(comp + PASSIVE_STACKS);
                    pendingRemoval = *(byte*)(comp + PASSIVE_PENDING_REMOVAL) != 0;
                }

                var item = new ComponentInspection
                {
                    Ptr = comp,
                    VtablePtr = vtable,
                    VtableRva = vtableRva,
                    TypeName = shortName,
                    RawRttiName = rawRtti,
                    TypeId = typeId,
                    ObjId = objId,
                    Enabled = entityEnabled && compEnabled,
                    Deleted = deleted,
                    Started = started,
                    IsPassive = rttiIsPassive,
                    IsStatus = rttiIsStatus,
                    IsPassiveOrStatus = isPassiveOrStatus,
                    Priority = priority,
                    Stacks = stacks,
                    PendingRemoval = pendingRemoval,
                };

                allOut.Add(item);
                if (isPassiveOrStatus && !deleted && !pendingRemoval)
                    passivesOut.Add(item);
            }
            catch
            {
                // Skip unreadable/transient component entry safely
            }
        }
    }

    internal static bool TryReadRttiInfo(
        nint objPtr,
        out string shortName,
        out string rawRtti,
        out nint vtable,
        out int vtableRva,
        out int typeId,
        out bool isPassive,
        out bool isStatus)
    {
        shortName = "";
        rawRtti = "";
        vtable = 0;
        vtableRva = 0;
        typeId = -1;
        isPassive = false;
        isStatus = false;

        if (objPtr == 0 || !ModTheMewCore.IsReadablePub(objPtr, 8))
            return false;

        vtable = *(nint*)objPtr;
        if (vtable == 0 || !ModTheMewCore.IsReadablePub(vtable - 8, 24))
            return false;

        nint gameBase = _gameBase != 0 ? _gameBase : ModTheMewCore.GameBase;
        if (gameBase != 0 && vtable >= gameBase && (long)(vtable - gameBase) < 0x4000000L)
            vtableRva = (int)(vtable - gameBase);

        // Safely inspect vtable[1] (`virtual int32_t GetObjectType() const`) instruction bytes:
        // MSVC compiles trivial constant getters as `B8 <imm32> C3` (`mov eax, imm32; ret`)
        // or `33 C0 C3` (`xor eax, eax; ret`).
        nint fnGetType = *(nint*)(vtable + 8);
        if (fnGetType != 0 && ModTheMewCore.IsReadablePub(fnGetType, 6))
        {
            byte* fn = (byte*)fnGetType;
            if (fn[0] == 0xB8 && fn[5] == 0xC3)
                typeId = *(int*)(fn + 1);
            else if (fn[0] == 0x33 && fn[1] == 0xC0 && fn[2] == 0xC3)
                typeId = 0;
        }

        // Decode MSVC x64 _RTTICompleteObjectLocator at *(vtable - 8):
        //   +0x00 uint32 signature (1 = COL_SIG_REV1 on x64)
        //   +0x0C int32  pTypeDescriptor (image-relative RVA)
        //   +0x10 int32  pClassDescriptor (image-relative RVA of _RTTIClassHierarchyDescriptor)
        //   +0x14 int32  pSelf (image-relative RVA of this COL; moduleBase = col - pSelf)
        nint col = *(nint*)(vtable - 8);
        if (col == 0 || !ModTheMewCore.IsReadablePub(col, 24))
            return false;

        uint sig = *(uint*)col;
        int tdRva = *(int*)(col + 12);
        int chdRva = *(int*)(col + 16);
        int selfRva = *(int*)(col + 20);
        if (sig != 1 || tdRva <= 0 || selfRva <= 0)
            return false;

        nint moduleBase = col - selfRva;
        if (((long)moduleBase & 0xFFFFL) != 0)
            return false;

        if (!TryReadAsciiZ(moduleBase + tdRva + 0x10, out rawRtti))
            return false;

        shortName = DemangleMsvcTypeName(rawRtti);

        // Walk _RTTIClassHierarchyDescriptor base-class array to classify Passive / Status accurately
        // without confusing Brain or TacticsObject (which also share ComponentTypeId >= 85).
        if (chdRva > 0 && ModTheMewCore.IsReadablePub(moduleBase + chdRva, 16))
        {
            nint chd = moduleBase + chdRva;
            uint numBases = *(uint*)(chd + 8);
            int bcaRva = *(int*)(chd + 12);
            if (numBases > 0 && numBases <= 32 && bcaRva > 0 &&
                ModTheMewCore.IsReadablePub(moduleBase + bcaRva, (int)numBases * 4))
            {
                nint bca = moduleBase + bcaRva;
                for (uint b = 0; b < numBases; b++)
                {
                    int bcdRva = *(int*)(bca + (int)(b * 4));
                    if (bcdRva <= 0 || !ModTheMewCore.IsReadablePub(moduleBase + bcdRva, 4))
                        continue;
                    int baseTdRva = *(int*)(moduleBase + bcdRva);
                    if (baseTdRva <= 0)
                        continue;
                    if (TryReadAsciiZ(moduleBase + baseTdRva + 0x10, out string baseRaw))
                    {
                        if (string.Equals(baseRaw, ".?AVStatus@glaiel@@", StringComparison.Ordinal))
                            isStatus = true;
                        else if (string.Equals(baseRaw, ".?AVPassive@glaiel@@", StringComparison.Ordinal))
                            isPassive = true;
                    }
                }
            }
        }

        return shortName.Length > 0;
    }

    private static bool TryReadAsciiZ(nint strPtr, out string result)
    {
        result = "";
        if (strPtr == 0 || !ModTheMewCore.IsReadablePub(strPtr, 16))
            return false;

        byte* p = (byte*)strPtr;
        int maxLen = ModTheMewCore.IsReadablePub(strPtr, 128) ? 127 : 15;
        int len = 0;
        while (len < maxLen && p[len] >= 0x20 && p[len] <= 0x7E)
            len++;

        if (len < 4 || p[len] != 0)
            return false;

        result = Encoding.ASCII.GetString(p, len);
        return true;
    }

    private static string DemangleMsvcTypeName(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return "";
        string s = raw;
        if (s.StartsWith(".?AV", StringComparison.Ordinal) || s.StartsWith(".?AU", StringComparison.Ordinal))
            s = s.Substring(4);

        if (s.EndsWith("@@", StringComparison.Ordinal))
            s = s.Substring(0, s.Length - 2);

        // MSVC mangled scope order is Inner@OuterNamespace (e.g. "Thorns@glaiel" -> "Thorns")
        int at = s.IndexOf('@');
        if (at > 0)
            s = s.Substring(0, at);

        return s;
    }

    private static string SafeReadWString(nint addr)
    {
        if (!ModTheMewCore.IsReadablePub(addr, 32)) return "";
        long len = *(long*)(addr + 16);
        long cap = *(long*)(addr + 24);
        if (len <= 0 || len > 128 || cap < len) return "";

        char* data;
        if (cap <= 7)
        {
            data = (char*)addr;
        }
        else
        {
            nint heapPtr = *(nint*)addr;
            if (!ModTheMewCore.IsReadablePub(heapPtr, (int)len * 2)) return "";
            data = (char*)heapPtr;
        }

        return new string(data, 0, (int)len);
    }

    // ── Legacy FighterInfo Snapshot Model ────────────────────────────

    public class FighterInfo
    {
        public string Name = "";
        public int Hp, MaxHp, BarrierHp, Lives;
        public bool IsDead, IsPlayerCat;
        public bool CountAsDead, PossiblyReviving, PassivesDead, DiedToDamage;
        public bool IsSummon, IsChampion, IsElite;
        public int BaseMove, Initiative, ManaRegen, HpRegen, CritChance;
        public int BasicMovesUsed, SpellsUsed;
        public int Str, Dex, Con, Int, Spd, Cha, Lck;
        public int Type;
        public nint Ptr;
    }

    public static FighterInfo? ReadFighter(nint charPtr)
    {
        if (charPtr == 0 || !ModTheMewCore.IsReadablePub(charPtr, 3320)) return null;

        bool hasUsageCounters = ModTheMewCore.IsReadablePub(charPtr + CHAR_BASIC_MOVES_USED, 12);

        return new FighterInfo
        {
            Ptr = charPtr,
            Name = SafeReadWString(charPtr + CHAR_NAME),
            IsPlayerCat = *(byte*)(charPtr + CHAR_IS_PLAYER) != 0,
            IsSummon = *(byte*)(charPtr + CHAR_IS_SUMMON) != 0,
            IsChampion = *(byte*)(charPtr + CHAR_IS_CHAMPION) != 0,
            IsElite = *(byte*)(charPtr + CHAR_IS_ELITE) != 0,
            Hp = *(int*)(charPtr + CHAR_HP),
            MaxHp = *(int*)(charPtr + CHAR_MAX_HP),
            BarrierHp = *(int*)(charPtr + CHAR_BARRIER_HP),
            Lives = *(int*)(charPtr + CHAR_LIVES),
            IsDead = *(byte*)(charPtr + CHAR_IS_DEAD) != 0,
            CountAsDead = *(byte*)(charPtr + CHAR_COUNT_AS_DEAD) != 0,
            PossiblyReviving = *(byte*)(charPtr + CHAR_POSSIBLY_REVIVING) != 0,
            PassivesDead = *(byte*)(charPtr + CHAR_PASSIVES_DEAD) != 0,
            DiedToDamage = *(byte*)(charPtr + CHAR_DIED_TO_DAMAGE) != 0,
            BaseMove = *(int*)(charPtr + CHAR_BASE_MOVE),
            Initiative = *(int*)(charPtr + CHAR_INITIATIVE),
            ManaRegen = *(int*)(charPtr + CHAR_MANA_REGEN),
            HpRegen = *(int*)(charPtr + CHAR_HP_REGEN),
            CritChance = *(int*)(charPtr + CHAR_CRIT_CHANCE),
            BasicMovesUsed = hasUsageCounters ? *(int*)(charPtr + CHAR_BASIC_MOVES_USED) : 0,
            SpellsUsed = hasUsageCounters ? *(int*)(charPtr + CHAR_SPELLS_USED) : 0,
            Str = *(int*)(charPtr + CHAR_STR),
            Dex = *(int*)(charPtr + CHAR_DEX),
            Con = *(int*)(charPtr + CHAR_CON),
            Int = *(int*)(charPtr + CHAR_INT),
            Spd = *(int*)(charPtr + CHAR_SPD),
            Cha = *(int*)(charPtr + CHAR_CHA),
            Lck = *(int*)(charPtr + CHAR_LCK),
            Type = *(int*)(charPtr + CHAR_TYPE),
        };
    }

    public static List<FighterInfo> ReadAllFighters(nint turnControlPtr)
    {
        var fighters = new List<FighterInfo>();

        if (!ModTheMewCore.IsReadablePub(turnControlPtr, TC_CTX + 8)) return fighters;
        nint ctx = *(nint*)(turnControlPtr + TC_CTX);

        if (!ModTheMewCore.IsReadablePub(ctx, CTX_ENTITY + 8)) return fighters;
        nint entity = *(nint*)(ctx + CTX_ENTITY);

        if (!ModTheMewCore.IsReadablePub(entity, ENTITY_STATE_BLK + 8)) return fighters;
        nint stateBlk = *(nint*)(entity + ENTITY_STATE_BLK);

        int charListOff = GameOffsets.SceneCharListOffset;
        if (!ModTheMewCore.IsReadablePub(stateBlk, charListOff + 8)) return fighters;
        nint charList = *(nint*)(stateBlk + charListOff);

        if (!ModTheMewCore.IsReadablePub(charList, CHAR_LIST_DATA + 8)) return fighters;
        int count = *(int*)(charList + CHAR_LIST_COUNT);
        nint data = *(nint*)(charList + CHAR_LIST_DATA);

        if (count <= 0 || count > 256 || !ModTheMewCore.IsReadablePub(data, count * 8))
            return fighters;

        for (int i = 0; i < count; i++)
        {
            nint charPtr = *(nint*)(data + i * 8);
            var fighter = ReadFighter(charPtr);
            if (fighter != null)
                fighters.Add(fighter);
        }

        return fighters;
    }

    public static void OnCombatEntered(nint a1, nint a2, nint a3, nint a4)
    {
        nint[] candidates = { a1, a2 };
        foreach (nint candidate in candidates)
        {
            if (candidate == 0 || !ModTheMewCore.IsReadablePub(candidate, 32)) continue;

            if (RefreshFromTurnControl(candidate, verbose: true) > 0)
                return;

            if (ModTheMewCore.IsReadablePub(candidate, 8))
            {
                nint deref = *(nint*)candidate;
                if (deref != 0 && RefreshFromTurnControl(deref, verbose: true) > 0)
                    return;
            }
        }

        // Fallback for empty / combat_debug_nocats Battle scenes where LevelLoader args are not TurnControl*
        nint liveTc = ResolveActiveTurnControl();
        if (liveTc != 0)
            RefreshFromTurnControl(liveTc, verbose: false);
    }
}
