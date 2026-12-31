using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace ModTheMew;

/// <summary>
/// Runtime GON &amp; SWF asset injection registry (`AutoInjector.cs` pattern for ModTheMew).
///
/// Allows Lua mods (`mew.gon.*` / `mew.assets.*`) and native C-ABI plugins to register
/// `.gon.append` / `.gon.patch` snippets and SWF movieclip overrides (including v1.2
/// `"file.swf|ID"` unnamed movieclip extensions) at runtime without requiring manual
/// `-modpaths` command-line setup:
///   1. Hooks `GonResource::combined_decode` (`GameResolver.GonResourceCombinedDecode`)
///      and applies matching registered GON snippets via `GonObject::LoadFromBuffer` +
///      `GonObject::Append` / `GonObject::PatchMerge` directly onto `GonResource+0x28`.
///   2. Captures `SpawnDatabase*` (`GameResolver.SpawnDatabaseInit`) so patches registered
///      after startup (e.g., via Lua hot-reload or F8 console) can also apply immediately
///      to live `SpawnDatabase` `GonObject` tables and inspect live GON trees safely.
///   3. Captures `ApplicationBase*` (`GameResolver.ApplicationLoadSwf`) and loads queued
///      runtime SWF extensions safely on the main game thread.
/// </summary>
public static unsafe class GonInjector
{
    public enum GonMergeKind
    {
        Append = 0, // GonObject::Append (.gon.append)
        Patch  = 1, // GonObject::PatchMerge (.gon.patch)
    }

    public sealed class GonPatchEntry
    {
        public int Id { get; init; }
        public string TargetPath { get; init; } = "";
        public string NormalizedKey { get; init; } = "";
        public string GonSnippet { get; init; } = "";
        public GonMergeKind Kind { get; init; }
        public string OwnerMod { get; init; } = "";
        public int AppliedCount { get; internal set; }
    }

    public sealed class SwfAppendEntry
    {
        public int Id { get; init; }
        public string SwfSpec { get; init; } = "";
        public string OwnerMod { get; init; } = "";
        public bool Loaded { get; internal set; }
    }

    // ── Verified v1.1.21239 GonResource / GonObject / SpawnDatabase offsets ──
    private const int GONRES_FILENAME    = 0x08; // ResourceBase.filename (std::string)
    private const int GONRES_DATA        = 0x28; // Embedded GonObject (0xB0 bytes)

    private const int GONOBJ_SIZE        = 0xB0;
    private const int GONOBJ_ALLOC_BYTES = 0x100; // generous headroom above 0xB0
    private const int GONOBJ_VEC_FIRST   = 0x38;  // std::vector<GonObject> _Myfirst
    private const int GONOBJ_VEC_LAST    = 0x40;  // std::vector<GonObject> _Mylast
    private const int GONOBJ_INT_DATA    = 0x50;
    private const int GONOBJ_FLOAT_DATA  = 0x58;
    private const int GONOBJ_BOOL_DATA   = 0x60;
    private const int GONOBJ_STR_DATA    = 0x68;
    private const int GONOBJ_NAME        = 0x88;
    private const int GONOBJ_TYPE        = 0xA8;  // 0=NULL, 1=STRING, 2=NUMBER, 3=OBJECT, 4=ARRAY, 5=BOOL

    // Embedded GonObject tables on glaiel::SpawnDatabase (v1.1 + v1.2 verified unchanged through `catgen`)
    private static readonly (string stem, int offset)[] SpawnDbGonTables =
    {
        ("characters",             0x0038),
        ("spawns",                 0x0038),
        ("ability_templates",      0x00E8),
        ("abilities",              0x0198),
        ("ai_decision_presets",    0x0248),
        ("ai_move_presets",        0x02F8),
        ("ability_pools",          0x03A8),
        ("passive_pools",          0x0458),
        ("classes",                0x0508),
        ("items",                  0x05B8),
        ("setbonuses",             0x0668),
        ("events",                 0x0718),
        ("custom_cats",            0x07C8),
        ("cat_passives",           0x0878),
        ("passives",               0x0878),
        ("shops",                  0x0928),
        ("mutations",              0x09D8),
        ("disorders",              0x09D8),
        ("tilesets",               0x0A88),
        ("tiles",                  0x0A88),
        ("weather",                0x0B38),
        ("house_weather",          0x0BE8),
        ("keyword_tooltips",       0x0C98),
        ("furniture_effects",      0x0D48),
        ("damage_text_styles",     0x0DF8),
        ("elite_buffs",            0x0EA8),
        ("boss_elite_buffs",       0x0F58),
        ("npc_progression",        0x1008),
        ("house_boss_progression", 0x10B8),
        ("combat_reward_table",    0x1168),
        ("chapter_id_info",        0x1218),
        ("catgen",                 0x12C8),
    };

    // Additional embedded GonObject tables appended in v1.2 after `catgen` (+0x12C8)
    private static readonly (string stem, int offset)[] SpawnDbGonTablesV12 =
    {
        ("butch_quest_config",     GameOffsets.SPAWNDB_BUTCH_QUEST_CONFIG_V12),
        ("butch_quest_rewards",    GameOffsets.SPAWNDB_BUTCH_QUEST_REWARDS_V12),
    };

    [StructLayout(LayoutKind.Sequential, Size = 32)]
    private struct GameStdString
    {
        public fixed byte Buf[16];
        public ulong Size;
        public ulong Cap;
    }

    private static readonly object _sync = new();
    private static readonly List<GonPatchEntry> _gonPatches = new();
    private static readonly List<SwfAppendEntry> _swfEntries = new();
    private static int _nextId = 1;

    private static bool _installed;
    private static nint _combinedDecodeOrig;
    private static nint _spawnDbInitOrig;
    private static nint _appLoadSwfOrig;

    private static nint _liveSpawnDb;
    private static nint _spawnDbGlobalSlot;
    private static nint _capturedAppBase;
    private static int _reentrantSwfLoad;
    private static int _totalGonApplied;
    private static int _totalSwfLoaded;

    public static bool Installed => _installed;
    public static nint LiveSpawnDatabasePtr => ResolveSpawnDatabasePtr();
    public static nint ApplicationBasePtr => _capturedAppBase;
    public static int TotalGonPatchesApplied => _totalGonApplied;
    public static int TotalSwfOverridesLoaded => _totalSwfLoaded;

    public static void Install()
    {
        if (_installed) return;
        _installed = true;

        ModTheMewCore.Log("");
        ModTheMewCore.Log("=== GonInjector: installing runtime GON & SWF data-plane hooks ===");

        // Dynamically resolve glaiel::SpawnDatabase::instance from SpawnDatabase::init BEFORE
        // placing any trampoline hook, because SpawnDatabase::init normally executes during early
        // boot before ModTheMew finishes pattern resolution.
        if (GameResolver.SpawnDatabaseInit != 0)
            TryResolveSpawnDbGlobalFromInit(GameResolver.SpawnDatabaseInit);
        nint existingSpawnDb = ResolveSpawnDatabasePtr();
        if (existingSpawnDb != 0)
            ModTheMewCore.Log($"  [GON] Live SpawnDatabase discovered immediately @ 0x{existingSpawnDb:X}");

        TryHook("GonResourceCombinedDecode", GameResolver.GonResourceCombinedDecode,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, void>)&GonCombinedDecodeDetour,
            out _combinedDecodeOrig);

        TryHook("SpawnDatabaseInit", GameResolver.SpawnDatabaseInit,
            (nint)(delegate* unmanaged[Cdecl]<nint, void>)&SpawnDatabaseInitDetour,
            out _spawnDbInitOrig);

        TryHook("ApplicationLoadSwf", GameResolver.ApplicationLoadSwf,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, byte, byte, double, nint>)&ApplicationLoadSwfDetour,
            out _appLoadSwfOrig);

        ModTheMewCore.Log("=== GonInjector: ready ===");
    }

    private static void TryHook(string key, nint addr, nint detour, out nint orig)
    {
        orig = 0;
        if (addr == 0)
        {
            ModTheMewCore.Log($"  [GON] {key,-28} not resolved — skipped");
            return;
        }
        try
        {
            Hooker.Hook(addr, detour, out orig);
            ModTheMewCore.Log($"  [GON] {key,-28} hooked @ RVA 0x{GameResolver.GetRva(key):X}");
        }
        catch (Exception ex)
        {
            ModTheMewCore.Log($"  [GON] {key,-28} hook FAILED: {ex.Message}");
        }
    }

    public static string GetStatusSummary()
    {
        lock (_sync)
        {
            return $"gonRegistered={_gonPatches.Count} gonApplied={_totalGonApplied} " +
                   $"swfRegistered={_swfEntries.Count} swfLoaded={_totalSwfLoaded} " +
                   $"spawnDb=0x{_liveSpawnDb:X} app=0x{_capturedAppBase:X}";
        }
    }

    // ── Public Registration & Management API ─────────────────────────

    public static int RegisterGonAppend(string targetGonPath, string gonSnippet, string? ownerMod = null)
        => RegisterGonInternal(targetGonPath, gonSnippet, GonMergeKind.Append, ownerMod);

    public static int RegisterGonPatch(string targetGonPath, string gonSnippet, string? ownerMod = null)
        => RegisterGonInternal(targetGonPath, gonSnippet, GonMergeKind.Patch, ownerMod);

    private static int RegisterGonInternal(string targetGonPath, string gonSnippet, GonMergeKind kind, string? ownerMod)
    {
        if (string.IsNullOrWhiteSpace(targetGonPath) || string.IsNullOrWhiteSpace(gonSnippet))
            return 0;

        string norm = NormalizeGonKey(targetGonPath);
        if (string.IsNullOrEmpty(norm))
            return 0;

        string owner = string.IsNullOrWhiteSpace(ownerMod) ? ModRegistry.CurrentLoadingModId : ownerMod!;
        GonPatchEntry entry;
        lock (_sync)
        {
            entry = new GonPatchEntry
            {
                Id = _nextId++,
                TargetPath = targetGonPath.Trim(),
                NormalizedKey = norm,
                GonSnippet = gonSnippet,
                Kind = kind,
                OwnerMod = owner,
            };
            _gonPatches.Add(entry);
        }

        ModTheMewCore.Log($"[GON] Registered {kind} #{entry.Id} for '{entry.TargetPath}' (key='{norm}', owner='{owner}', {gonSnippet.Length} chars)");

        // If SpawnDatabase is already live in memory, schedule immediate live application on the main thread
        if (ResolveSpawnDatabasePtr() != 0)
        {
            if (CoreThread.HasMainThreadTick)
                CoreThread.EnqueueMainThread(() => TryApplyEntryToLiveSpawnDb(entry));
            else
                TryApplyEntryToLiveSpawnDb(entry);
        }

        return entry.Id;
    }

    /// <summary>
    /// Register a runtime SWF override or v1.2 `"file.swf|ID"` unnamed movieclip extension
    /// (capped at 512 UTF-8 bytes so MSVC x64 STL by-value string destruction stays inside standard operator delete).
    /// </summary>
    public static int RegisterSwfAppend(string swfSpec, string? ownerMod = null)
    {
        if (string.IsNullOrWhiteSpace(swfSpec)) return 0;
        string trimmed = swfSpec.Trim();
        if (Encoding.UTF8.GetByteCount(trimmed) > 512) return 0;

        string owner = string.IsNullOrWhiteSpace(ownerMod) ? ModRegistry.CurrentLoadingModId : ownerMod!;
        SwfAppendEntry entry;
        lock (_sync)
        {
            foreach (var existing in _swfEntries)
            {
                if (string.Equals(existing.SwfSpec, trimmed, StringComparison.OrdinalIgnoreCase))
                    return existing.Id;
            }
            entry = new SwfAppendEntry
            {
                Id = _nextId++,
                SwfSpec = trimmed,
                OwnerMod = owner,
            };
            _swfEntries.Add(entry);
        }

        ModTheMewCore.Log($"[GON] Registered SWF override #{entry.Id} '{trimmed}' (owner='{owner}')");

        if (_capturedAppBase != 0 && CoreThread.HasMainThreadTick)
            CoreThread.EnqueueMainThread(FlushPendingSwfLoadsOnMainThread);

        return entry.Id;
    }

    public static bool Unregister(int id)
    {
        lock (_sync)
        {
            int removed = _gonPatches.RemoveAll(p => p.Id == id);
            removed += _swfEntries.RemoveAll(s => s.Id == id);
            return removed > 0;
        }
    }

    public static int ClearModRegistrations(string ownerMod)
    {
        if (string.IsNullOrWhiteSpace(ownerMod)) return 0;
        lock (_sync)
        {
            int removed = _gonPatches.RemoveAll(p => string.Equals(p.OwnerMod, ownerMod, StringComparison.OrdinalIgnoreCase));
            removed += _swfEntries.RemoveAll(s => string.Equals(s.OwnerMod, ownerMod, StringComparison.OrdinalIgnoreCase));
            return removed;
        }
    }

    public static List<GonPatchEntry> GetRegisteredGonPatches()
    {
        lock (_sync) return new List<GonPatchEntry>(_gonPatches);
    }

    public static List<SwfAppendEntry> GetRegisteredSwfAppends()
    {
        lock (_sync) return new List<SwfAppendEntry>(_swfEntries);
    }

    // ── Live GonObject Tree Inspection (`mew.gon.get(virtualPath)`) ──

    /// <summary>
    /// Fast, zero-recursion read of top-level child keys from a loaded `SpawnDatabase` `GonObject`
    /// table (for example `"classes"`, `"abilities"`, `"cat_passives"`, `"items"`).
    /// Supports large tables (up to `maxKeys`, default 16384) in &lt;1ms for `ClassRegistry`.
    /// </summary>
    public static List<string>? TryReadLiveGonTopLevelKeys(string virtualPath, int maxKeys = 16384)
    {
        nint spawnDb = ResolveSpawnDatabasePtr();
        if (spawnDb == 0 || string.IsNullOrWhiteSpace(virtualPath))
            return null;

        int tableOff = FindSpawnDbTableOffset(NormalizeGonKey(virtualPath));
        if (tableOff < 0)
            return null;

        nint gonPtr = spawnDb + tableOff;
        if (!ModTheMewCore.IsReadablePub(gonPtr, GONOBJ_SIZE))
            return null;

        try
        {
            nint first = *(nint*)(gonPtr + GONOBJ_VEC_FIRST);
            nint last = *(nint*)(gonPtr + GONOBJ_VEC_LAST);
            if (first == 0 || last <= first)
                return new List<string>();

            long byteSpan = (long)(last - first);
            long count = byteSpan / GONOBJ_SIZE;
            if (count <= 0 || count > 65536 || (byteSpan % GONOBJ_SIZE) != 0)
                return new List<string>();

            int limit = (int)Math.Min(count, Math.Clamp(maxKeys, 1, 32768));
            if (!ModTheMewCore.IsReadablePub(first, limit * GONOBJ_SIZE))
                return null;

            var keys = new List<string>(limit);
            for (int i = 0; i < limit; i++)
            {
                nint child = first + i * GONOBJ_SIZE;
                string key = ModTheMewCore.SafeReadGStringPub(child + GONOBJ_NAME);
                if (!string.IsNullOrWhiteSpace(key))
                    keys.Add(key);
            }
            return keys;
        }
        catch (Exception ex)
        {
            ModTheMewCore.Log($"[GON] TryReadLiveGonTopLevelKeys('{virtualPath}') error: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Safely read a loaded `SpawnDatabase` `GonObject` table (such as `"data/abilities.gon"`,
    /// `"weather.gon"`, or `"characters.gon"`) into a reflection-free CLR dictionary/value tree.
    /// Returns null if `SpawnDatabase` is not yet initialized or the table name is unknown.
    /// </summary>
    public static Dictionary<string, object?>? TryInspectLiveGonObject(string virtualPath, int maxDepth = 4)
    {
        nint spawnDb = ResolveSpawnDatabasePtr();
        if (spawnDb == 0 || string.IsNullOrWhiteSpace(virtualPath))
            return null;

        int tableOff = FindSpawnDbTableOffset(NormalizeGonKey(virtualPath));
        if (tableOff < 0)
            return null;

        nint gonPtr = spawnDb + tableOff;
        if (!ModTheMewCore.IsReadablePub(gonPtr, GONOBJ_SIZE))
            return null;

        try
        {
            return ReadGonChildrenObject(gonPtr, 0, Math.Clamp(maxDepth, 1, 8));
        }
        catch (Exception ex)
        {
            ModTheMewCore.Log($"[GON] TryInspectLiveGonObject('{virtualPath}') error: {ex.Message}");
            return null;
        }
    }

    private static Dictionary<string, object?> ReadGonChildrenObject(nint gonPtr, int depth, int maxDepth)
    {
        var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (!ModTheMewCore.IsReadablePub(gonPtr, GONOBJ_SIZE))
            return dict;

        nint first = *(nint*)(gonPtr + GONOBJ_VEC_FIRST);
        nint last = *(nint*)(gonPtr + GONOBJ_VEC_LAST);
        if (first == 0 || last <= first)
            return dict;

        long byteSpan = (long)(last - first);
        long count = byteSpan / GONOBJ_SIZE;
        if (count <= 0 || count > 4096 || (byteSpan % GONOBJ_SIZE) != 0)
            return dict;

        int limit = (int)Math.Min(count, 1024);
        if (!ModTheMewCore.IsReadablePub(first, limit * GONOBJ_SIZE))
            return dict;

        for (int i = 0; i < limit; i++)
        {
            nint child = first + i * GONOBJ_SIZE;
            string key = ModTheMewCore.SafeReadGStringPub(child + GONOBJ_NAME);
            if (string.IsNullOrEmpty(key))
                key = $"[{i}]";

            dict[key] = ReadGonNodeValue(child, depth + 1, maxDepth);
        }

        return dict;
    }

    private static object? ReadGonNodeValue(nint nodePtr, int depth, int maxDepth)
    {
        if (!ModTheMewCore.IsReadablePub(nodePtr, GONOBJ_SIZE))
            return null;

        int fieldType = *(int*)(nodePtr + GONOBJ_TYPE);
        switch (fieldType)
        {
            case 0: // NULLGON
                return null;
            case 1: // STRING
                return ModTheMewCore.SafeReadGStringPub(nodePtr + GONOBJ_STR_DATA);
            case 2: // NUMBER
            {
                double d = *(double*)(nodePtr + GONOBJ_FLOAT_DATA);
                int iv = *(int*)(nodePtr + GONOBJ_INT_DATA);
                if (Math.Abs(d - iv) < 1e-9) return iv;
                return d;
            }
            case 5: // BOOL
                return *(byte*)(nodePtr + GONOBJ_BOOL_DATA) != 0;
            case 3: // OBJECT
                if (depth >= maxDepth) return "{...}";
                return ReadGonChildrenObject(nodePtr, depth, maxDepth);
            case 4: // ARRAY
            {
                if (depth >= maxDepth) return "[...]";
                var arr = new List<object?>();
                nint first = *(nint*)(nodePtr + GONOBJ_VEC_FIRST);
                nint last = *(nint*)(nodePtr + GONOBJ_VEC_LAST);
                if (first != 0 && last > first)
                {
                    long byteSpan = (long)(last - first);
                    long count = byteSpan / GONOBJ_SIZE;
                    if (count > 0 && count <= 2048 && (byteSpan % GONOBJ_SIZE) == 0)
                    {
                        int limit = (int)Math.Min(count, 512);
                        if (ModTheMewCore.IsReadablePub(first, limit * GONOBJ_SIZE))
                        {
                            for (int i = 0; i < limit; i++)
                                arr.Add(ReadGonNodeValue(first + i * GONOBJ_SIZE, depth + 1, maxDepth));
                        }
                    }
                }
                return arr;
            }
            default:
                return null;
        }
    }

    // ── Hook Detours ─────────────────────────────────────────────────

    // 1. void glaiel::GonResource::combined_decode(GonResource* this, std::vector<CombineFile> files [by-val])
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void GonCombinedDecodeDetour(nint thisGonResource, nint combineFilesVec)
    {
        // Let the engine decode the base GON + any -modpaths CombineFiles (and destroy by-value vector) first
        ((delegate* unmanaged[Cdecl]<nint, nint, void>)_combinedDecodeOrig)(thisGonResource, combineFilesVec);

        if (thisGonResource == 0 || !ModTheMewCore.IsReadablePub(thisGonResource, GONRES_DATA + GONOBJ_SIZE))
            return;

        try
        {
            string resPath = ModTheMewCore.SafeReadGStringPub(thisGonResource + GONRES_FILENAME);
            string norm = NormalizeGonKey(resPath);
            if (string.IsNullOrEmpty(norm))
                return;

            List<GonPatchEntry>? matches = null;
            lock (_sync)
            {
                for (int i = 0; i < _gonPatches.Count; i++)
                {
                    if (string.Equals(_gonPatches[i].NormalizedKey, norm, StringComparison.OrdinalIgnoreCase))
                    {
                        matches ??= new List<GonPatchEntry>();
                        matches.Add(_gonPatches[i]);
                    }
                }
            }

            if (matches == null || matches.Count == 0)
                return;

            nint targetGonObj = thisGonResource + GONRES_DATA;
            for (int i = 0; i < matches.Count; i++)
            {
                if (TryApplySnippetToGonObject(targetGonObj, matches[i]))
                {
                    matches[i].AppliedCount++;
                    _totalGonApplied++;
                    ModTheMewCore.Log($"[GON] Applied runtime {matches[i].Kind} #{matches[i].Id} -> '{resPath}' (owner='{matches[i].OwnerMod}')");
                }
            }
        }
        catch (Exception ex)
        {
            ModTheMewCore.Log($"[GON] GonCombinedDecodeDetour exception: {ex.Message}");
        }
    }

    // 2. void glaiel::SpawnDatabase::init(SpawnDatabase* this)
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void SpawnDatabaseInitDetour(nint thisSpawnDb)
    {
        if (thisSpawnDb != 0)
            _liveSpawnDb = thisSpawnDb;

        ((delegate* unmanaged[Cdecl]<nint, void>)_spawnDbInitOrig)(thisSpawnDb);

        // Apply any GON patches that target SpawnDatabase tables if not already applied during combined_decode
        ApplyPendingToLiveSpawnDatabase();
        ClassRegistry.InvalidateCache();
    }

    // 3. glaiel::swf::SWF* glaiel::ApplicationBase::load_swf(ApplicationBase* this, std::string swfPath [by-val], bool isMainSwf, bool registerTags, double curveScale)
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static nint ApplicationLoadSwfDetour(
        nint thisApp,
        nint swfPathStdStr,
        byte isMainSwf,
        byte registerTags,
        double curveScale)
    {
        if (thisApp != 0 && _capturedAppBase == 0)
            _capturedAppBase = thisApp;

        nint result = ((delegate* unmanaged[Cdecl]<nint, nint, byte, byte, double, nint>)_appLoadSwfOrig)(
            thisApp, swfPathStdStr, isMainSwf, registerTags, curveScale);

        if (isMainSwf != 0 && _reentrantSwfLoad == 0)
            FlushPendingSwfLoadsOnMainThread();

        return result;
    }

    // ── Native Application Helpers ───────────────────────────────────

    public static int ApplyPendingToLiveSpawnDatabase()
    {
        nint spawnDb = ResolveSpawnDatabasePtr();
        if (spawnDb == 0) return 0;

        GonPatchEntry[] snapshot;
        lock (_sync) { snapshot = _gonPatches.ToArray(); }

        int applied = 0;
        for (int i = 0; i < snapshot.Length; i++)
        {
            if (snapshot[i].AppliedCount == 0 && TryApplyEntryToLiveSpawnDb(snapshot[i]))
                applied++;
        }
        return applied;
    }

    private static bool TryApplyEntryToLiveSpawnDb(GonPatchEntry entry)
    {
        // Skip if unregistered between enqueue and main-thread execution
        lock (_sync)
        {
            if (!_gonPatches.Contains(entry) || entry.AppliedCount > 0)
                return false;
        }

        nint spawnDb = ResolveSpawnDatabasePtr();
        if (spawnDb == 0) return false;

        int tableOff = FindSpawnDbTableOffset(entry.NormalizedKey);
        if (tableOff < 0) return false;

        nint targetGon = spawnDb + tableOff;
        if (!ModTheMewCore.IsReadablePub(targetGon, GONOBJ_SIZE))
            return false;

        if (!TryApplySnippetToGonObject(targetGon, entry))
            return false;

        entry.AppliedCount++;
        _totalGonApplied++;
        ClassRegistry.InvalidateCache();
        ModTheMewCore.Log($"[GON] Live-patched SpawnDatabase table '{entry.NormalizedKey}' (+0x{tableOff:X}) with {entry.Kind} #{entry.Id}");
        return true;
    }

    private static bool TryApplySnippetToGonObject(nint targetGonObj, GonPatchEntry entry)
    {
        nint loadFnAddr = GameResolver.GonObjectLoadFromBuffer;
        nint mergeFnAddr = entry.Kind == GonMergeKind.Patch
            ? GameResolver.GonObjectPatchMerge
            : GameResolver.GonObjectAppend;
        nint allocFnAddr = GameResolver.CatDataAlloc;

        if (targetGonObj == 0 || loadFnAddr == 0 || mergeFnAddr == 0 || allocFnAddr == 0)
            return false;
        if (!ModTheMewCore.IsReadablePub(targetGonObj, GONOBJ_SIZE))
            return false;

        try
        {
            var allocFn = (delegate* unmanaged[Cdecl]<nuint, nint>)allocFnAddr;
            var loadFn = (delegate* unmanaged[Cdecl]<nint, GameStdString*, nint>)loadFnAddr;
            var mergeFn = (delegate* unmanaged[Cdecl]<nint, nint, void>)mergeFnAddr;

            nint tempGon = allocFn((nuint)GONOBJ_ALLOC_BYTES);
            if (tempGon == 0) return false;
            NativeMemory.Clear((void*)tempGon, GONOBJ_ALLOC_BYTES);

            byte[] utf8 = Encoding.UTF8.GetBytes(entry.GonSnippet + "\0");
            int textLen = utf8.Length - 1;

            // GonObject::LoadFromBuffer takes `const std::string&` (NOT destroyed by callee),
            // so we can borrow our pinned UTF-8 buffer safely for any snippet size.
            fixed (byte* pText = utf8)
            {
                GameStdString gs = default;
                if (textLen <= 15)
                {
                    for (int i = 0; i <= textLen; i++)
                        gs.Buf[i] = pText[i];
                    gs.Size = (ulong)textLen;
                    gs.Cap = 15;
                }
                else
                {
                    *(nint*)&gs = (nint)pText;
                    gs.Size = (ulong)textLen;
                    gs.Cap = (ulong)(textLen | 15);
                }

                nint loaded = loadFn(tempGon, &gs);
                if (loaded == 0) return false;
            }

            mergeFn(targetGonObj, tempGon);
            return true;
        }
        catch (Exception ex)
        {
            ModTheMewCore.Log($"[GON] TryApplySnippetToGonObject failed (#{entry.Id} '{entry.TargetPath}'): {ex.Message}");
            return false;
        }
    }

    private static void FlushPendingSwfLoadsOnMainThread()
    {
        if (_capturedAppBase == 0 || _appLoadSwfOrig == 0 || _reentrantSwfLoad != 0)
            return;

        SwfAppendEntry[] pending;
        lock (_sync)
        {
            var list = new List<SwfAppendEntry>();
            for (int i = 0; i < _swfEntries.Count; i++)
                if (!_swfEntries[i].Loaded) list.Add(_swfEntries[i]);
            if (list.Count == 0) return;
            pending = list.ToArray();
        }

        nint allocFnAddr = GameResolver.CatDataAlloc;
        var loadSwf = (delegate* unmanaged[Cdecl]<nint, GameStdString*, byte, byte, double, nint>)_appLoadSwfOrig;

        _reentrantSwfLoad = 1;
        try
        {
            for (int i = 0; i < pending.Length; i++)
            {
                var item = pending[i];
                byte[] utf8 = Encoding.UTF8.GetBytes(item.SwfSpec);
                if (utf8.Length == 0 || utf8.Length > 512) continue;

                // ApplicationBase::load_swf takes `std::string` BY VALUE (callee destroys via CRT operator delete).
                // For len <= 15 use SSO (Cap = 15, zero heap); for 16..512 (< 0x1000 _Big_allocation_threshold)
                // allocate on the game CRT heap via CatDataAlloc so _Tidy_deallocate frees cleanly.
                GameStdString byValStr = default;
                if (utf8.Length <= 15)
                {
                    for (int b = 0; b < utf8.Length; b++)
                        byValStr.Buf[b] = utf8[b];
                    byValStr.Buf[utf8.Length] = 0;
                    byValStr.Size = (ulong)utf8.Length;
                    byValStr.Cap = 15;
                }
                else
                {
                    if (allocFnAddr == 0) continue;
                    int cap = utf8.Length | 15;
                    nint gameBuf = ((delegate* unmanaged[Cdecl]<nuint, nint>)allocFnAddr)((nuint)(cap + 1));
                    if (gameBuf == 0) continue;
                    Marshal.Copy(utf8, 0, gameBuf, utf8.Length);
                    *(byte*)(gameBuf + utf8.Length) = 0;
                    *(nint*)&byValStr = gameBuf;
                    byValStr.Size = (ulong)utf8.Length;
                    byValStr.Cap = (ulong)cap;
                }

                try
                {
                    nint swfPtr = loadSwf(_capturedAppBase, &byValStr, 0, 1, 1.0);
                    item.Loaded = true;
                    if (swfPtr != 0) _totalSwfLoaded++;
                    ModTheMewCore.Log($"[GON] Loaded runtime SWF override #{item.Id} '{item.SwfSpec}' -> 0x{swfPtr:X}");
                }
                catch (Exception ex)
                {
                    item.Loaded = true;
                    ModTheMewCore.Log($"[GON] Runtime SWF load error for '{item.SwfSpec}': {ex.Message}");
                }
            }
        }
        finally
        {
            _reentrantSwfLoad = 0;
        }
    }

    /// <summary>
    /// Dynamically locate `glaiel::SpawnDatabase::instance` (zero hardcoded RVAs) by decoding
    /// `mov rdx, rcx; call rel32` inside `SpawnDatabase::init`, then following the callee's
    /// `mov qword ptr [rip + disp32], rdx` store into the static `RefPtr&lt;SpawnDatabase&gt;`.
    /// </summary>
    private static bool TryResolveSpawnDbGlobalFromInit(nint initAddr)
    {
        if (_spawnDbGlobalSlot != 0) return true;
        if (initAddr == 0 || !ModTheMewCore.IsReadablePub(initAddr, 0x90))
            return false;

        try
        {
            byte* p = (byte*)initAddr;
            // Scan up to 0x80 bytes (past any 14-byte hook prologue if called post-hook)
            for (int i = 0; i <= 0x80; i++)
            {
                // 48 8B D1 E8 <rel32>  =>  mov rdx, rcx; call <set_instance>
                if (p[i] == 0x48 && p[i + 1] == 0x8B && p[i + 2] == 0xD1 && p[i + 3] == 0xE8)
                {
                    int rel = *(int*)(p + i + 4);
                    nint callee = initAddr + i + 8 + rel;
                    if (!ModTheMewCore.IsReadablePub(callee, 16))
                        continue;

                    byte* cp = (byte*)callee;
                    // 48 89 15 <disp32>  =>  mov qword ptr [rip + disp32], rdx
                    if (cp[0] == 0x48 && cp[1] == 0x89 && cp[2] == 0x15)
                    {
                        int disp = *(int*)(cp + 3);
                        nint slot = callee + 7 + disp;
                        if (ModTheMewCore.IsReadablePub(slot, 8))
                        {
                            _spawnDbGlobalSlot = slot;
                            ModTheMewCore.Log($"  [GON] Resolved SpawnDatabase::instance global slot @ 0x{slot:X} (via callee 0x{callee:X})");
                            return true;
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            ModTheMewCore.Log($"  [GON] TryResolveSpawnDbGlobalFromInit error: {ex.Message}");
        }
        return false;
    }

    private static nint ResolveSpawnDatabasePtr()
    {
        int minRead = GameOffsets.SpawnDbMinReadSize;
        if (_liveSpawnDb != 0 && ModTheMewCore.IsReadablePub(_liveSpawnDb, minRead))
            return _liveSpawnDb;

        if (_spawnDbGlobalSlot == 0 && GameResolver.SpawnDatabaseInit != 0)
            TryResolveSpawnDbGlobalFromInit(GameResolver.SpawnDatabaseInit);

        if (_spawnDbGlobalSlot != 0 && ModTheMewCore.IsReadablePub(_spawnDbGlobalSlot, 8))
        {
            nint candidate = *(nint*)_spawnDbGlobalSlot;
            if (candidate != 0 && ModTheMewCore.IsReadablePub(candidate, minRead))
            {
                _liveSpawnDb = candidate;
                return candidate;
            }
        }

        // Fallback: Level+0x40 holds SpawnDatabase* when in combat
        nint lvl = Phase5Hooks.LastLevelPtr;
        if (lvl != 0 && ModTheMewCore.IsReadablePub(lvl + 0x40, 8))
        {
            nint candidate = *(nint*)(lvl + 0x40);
            if (candidate != 0 && ModTheMewCore.IsReadablePub(candidate, minRead))
            {
                _liveSpawnDb = candidate;
                return candidate;
            }
        }
        return 0;
    }

    private static int FindSpawnDbTableOffset(string normalizedStem)
    {
        if (string.IsNullOrEmpty(normalizedStem)) return -1;
        for (int i = 0; i < SpawnDbGonTables.Length; i++)
        {
            if (string.Equals(SpawnDbGonTables[i].stem, normalizedStem, StringComparison.OrdinalIgnoreCase))
                return SpawnDbGonTables[i].offset;
        }
        if (GameResolver.IsV12OrNewer)
        {
            for (int i = 0; i < SpawnDbGonTablesV12.Length; i++)
            {
                if (string.Equals(SpawnDbGonTablesV12[i].stem, normalizedStem, StringComparison.OrdinalIgnoreCase))
                    return SpawnDbGonTablesV12[i].offset;
            }
        }
        return -1;
    }

    /// <summary>
    /// Canonicalize paths like `"data/abilities.gon"`, `"abilities.gon.append"`, or `"data\\weather.gon.patch"`
    /// to their lowercase stem (`"abilities"`, `"weather"`).
    /// </summary>
    public static string NormalizeGonKey(string? rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath)) return "";
        string s = rawPath.Trim().Replace('\\', '/');

        int slash = s.LastIndexOf('/');
        if (slash >= 0) s = s.Substring(slash + 1);

        string[] suffixes = { ".gon.append", ".gon.patch", ".gon.merge", ".gon.overwrite", ".gon" };
        foreach (string suf in suffixes)
        {
            if (s.EndsWith(suf, StringComparison.OrdinalIgnoreCase))
            {
                s = s.Substring(0, s.Length - suf.Length);
                break;
            }
        }

        return s.Trim().ToLowerInvariant();
    }
}
