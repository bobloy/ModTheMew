using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

namespace ModTheMew;

/// <summary>
/// Universal Custom Class Registry &amp; Pre-Spawn Mod-Compatibility Guard (v0.10.0).
///
/// Works seamlessly across ALL Mewgenics custom class sources without forcing modders to rewrite
/// existing Mewtator / NexusMods / DLC1 `.gon` classes into Lua:
///   1. Tier 1 (Universal `.gon` / Mewtator / DLC1 Compatibility):
///      - Scans live `SpawnDatabase` (`classes`, `abilities`, `ability_templates`, `cat_passives`,
///        `mutations`, `items`) to discover every loaded custom class alongside vanilla classes.
///      - Computes a deterministic `ContentHash`: `"vanilla"` when zero custom classes are loaded,
///        or `"modded:<12-hex>"` (SHA-256 over sorted lowercase custom class IDs).
///      - Validates incoming remote `CatData` v19 blobs against live `SpawnDatabase` before
///        `CatSpawner` touches native memory so missing custom-class mods never crash a client.
///   2. Tier 2 (First-Class Lua Custom Class SDK via `mew.classes.*`):
///      - Tracks Lua-registered custom classes (their GON/SWF injection IDs, base-class hints,
///        and ownership for clean hot-reload teardown) and lets Lua attach combat hooks to BOTH
///        brand-new Lua classes AND existing external `.gon` custom classes.
/// </summary>
public static class ClassRegistry
{
    public const string VanillaContentHash = "vanilla";
    public const string PolicyWarn = "warn";
    public const string PolicyStrict = "strict";

    // Authoritative 14 vanilla Mewgenics v1.1.21239 class keys verified directly from
    // `resources.gpak` (`data/classes/classes.gon` + `data/classes/advanced_classes.gon`),
    // plus benign collarless/empty placeholders.
    private static readonly HashSet<string> VanillaClassKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        // data/classes/classes.gon
        "Fighter",
        "Hunter",
        "Mage",
        "Medic",
        "Tank",
        "Thief",
        "Colorless",
        // data/classes/advanced_classes.gon
        "Monk",
        "Butcher",
        "Druid",
        "Tinkerer",
        "Necromancer",
        "Psychic",
        "Jester",
    };

    private static readonly HashSet<string> CollarlessPlaceholders = new(StringComparer.OrdinalIgnoreCase)
    {
        "",
        "None",
        "Colorless",
        "Collarless",
        "Default",
    };

    private static readonly HashSet<string> BuiltinAbilityPlaceholders = new(StringComparer.OrdinalIgnoreCase)
    {
        "",
        "None",
        "DefaultMove",
        "BasicAttack",
        "BasicMove",
        "BasicMelee",
        "BasicRanged",
        "Wait",
        "EndTurn",
    };

    public sealed class ClassEntry
    {
        public string Id { get; init; } = "";
        public string DisplayName { get; set; } = "";
        public string Description { get; set; } = "";
        public string BaseClass { get; set; } = "Colorless";
        public string Source { get; set; } = "vanilla"; // "vanilla" | "external_gon" | "lua_mod"
        public string OwnerMod { get; set; } = "game";
        public string Version { get; set; } = "";
        public string Author { get; set; } = "";
        public bool HasLuaHooks { get; set; }
        public bool WasPreExistingInLiveDb { get; set; }
        public List<int> GonRegistrationIds { get; } = new();
        public List<int> SwfRegistrationIds { get; } = new();
    }

    public sealed class ScanSnapshot
    {
        public bool SpawnDbReady { get; init; }
        public string ContentHash { get; init; } = VanillaContentHash;
        public bool IsVanilla { get; init; } = true;
        public int VanillaCount { get; init; }
        public int CustomCount { get; init; }
        public int TotalClasses { get; init; }
        public int AbilityCount { get; init; }
        public int PassiveCount { get; init; }
        public int ItemCount { get; init; }
        public string[] CustomClasses { get; init; } = Array.Empty<string>();
        public string[] AllClasses { get; init; } = Array.Empty<string>();
        public string[] LuaClasses { get; init; } = Array.Empty<string>();
    }

    public sealed class CatCompatibilityReport
    {
        public bool Compatible { get; set; } = true;
        public bool SpawnDbChecked { get; set; }
        public bool ParseOk { get; set; }
        public string CatName { get; set; } = "";
        public string Collar { get; set; } = "";
        public bool IsCustomClass { get; set; }
        public List<string> MissingClasses { get; } = new();
        public List<string> MissingAbilities { get; } = new();
        public List<string> MissingPassives { get; } = new();
        public List<string> MissingItems { get; } = new();
        public string Summary { get; set; } = "Compatible";
    }

    private static readonly object _sync = new();
    private static readonly Dictionary<string, ClassEntry> _luaClasses = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> _luaHookedClasses = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> _suppressedUnregisteredLuaClasses = new(StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> _liveClasses = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> _liveAbilities = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> _livePassives = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> _liveItems = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, string> _canonicalCase = new(StringComparer.OrdinalIgnoreCase);

    private static bool _spawnDbScanned;
    private static bool _cacheDirty = true;
    private static string _cachedContentHash = VanillaContentHash;
    private static string[] _cachedCustomClasses = Array.Empty<string>();
    private static string _missingClassPolicy = PolicyWarn;

    // ── Public Properties & Policy Controls ──────────────────────────

    public static string MissingClassPolicy
    {
        get { lock (_sync) return _missingClassPolicy; }
    }

    public static bool SetMissingClassPolicy(string policy)
    {
        if (string.IsNullOrWhiteSpace(policy)) return false;
        string norm = policy.Trim().ToLowerInvariant();
        if (norm != PolicyWarn && norm != PolicyStrict) return false;
        lock (_sync) _missingClassPolicy = norm;
        ModTheMewCore.Log($"[Classes] Missing-class pre-spawn policy set to '{norm}'");
        return true;
    }

    public static bool IsVanillaClassName(string? className)
    {
        if (string.IsNullOrWhiteSpace(className)) return true;
        string trimmed = className.Trim();
        return CollarlessPlaceholders.Contains(trimmed) || VanillaClassKeys.Contains(trimmed);
    }

    public static void InvalidateCache()
    {
        lock (_sync) _cacheDirty = true;
    }

    public static string ContentHash
    {
        get
        {
            EnsureFreshScan();
            lock (_sync) return _cachedContentHash;
        }
    }

    public static bool IsVanillaOnly
    {
        get
        {
            EnsureFreshScan();
            lock (_sync) return _cachedCustomClasses.Length == 0;
        }
    }

    public static string[] GetCustomClasses()
    {
        EnsureFreshScan();
        lock (_sync)
        {
            var copy = new string[_cachedCustomClasses.Length];
            Array.Copy(_cachedCustomClasses, copy, _cachedCustomClasses.Length);
            return copy;
        }
    }

    // ── Live SpawnDatabase Scanning (Universal Tier 1 Detection) ─────

    private static void EnsureFreshScan()
    {
        bool need;
        lock (_sync) need = _cacheDirty;
        if (need) ScanLiveSpawnDatabase();
    }

    /// <summary>
    /// Scan live `SpawnDatabase` (`classes`, `abilities`, `ability_templates`, `cat_passives`,
    /// `mutations`, `items`) and merge with Lua-registered classes to produce a fresh manifest
    /// and deterministic `contentHash`.
    /// </summary>
    public static ScanSnapshot ScanLiveSpawnDatabase()
    {
        var liveClasses = GonInjector.TryReadLiveGonTopLevelKeys("classes", 4096);
        var liveAbilities = GonInjector.TryReadLiveGonTopLevelKeys("abilities", 16384);
        var liveTemplates = GonInjector.TryReadLiveGonTopLevelKeys("ability_templates", 8192);
        var livePassives = GonInjector.TryReadLiveGonTopLevelKeys("cat_passives", 8192);
        var liveMutations = GonInjector.TryReadLiveGonTopLevelKeys("mutations", 8192);
        var liveItems = GonInjector.TryReadLiveGonTopLevelKeys("items", 8192);

        bool spawnDbReady = liveClasses != null && liveClasses.Count > 0;

        lock (_sync)
        {
            _liveClasses.Clear();
            _liveAbilities.Clear();
            _livePassives.Clear();
            _liveItems.Clear();
            _canonicalCase.Clear();

            if (liveClasses != null)
            {
                foreach (var k in liveClasses)
                {
                    _liveClasses.Add(k);
                    _canonicalCase[k] = k;
                }
            }
            if (liveAbilities != null)
                foreach (var k in liveAbilities) _liveAbilities.Add(k);
            if (liveTemplates != null)
                foreach (var k in liveTemplates) _liveAbilities.Add(k);
            if (livePassives != null)
                foreach (var k in livePassives) _livePassives.Add(k);
            if (liveMutations != null)
                foreach (var k in liveMutations) _livePassives.Add(k);
            if (liveItems != null)
                foreach (var k in liveItems) _liveItems.Add(k);

            foreach (var kv in _luaClasses)
            {
                if (!_canonicalCase.ContainsKey(kv.Key))
                    _canonicalCase[kv.Key] = kv.Value.Id;
            }

            _spawnDbScanned = spawnDbReady;
            RecomputeFingerprintLocked();
            _cacheDirty = false;

            return BuildSnapshotLocked();
        }
    }

    private static void RecomputeFingerprintLocked()
    {
        var customSet = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var k in _liveClasses)
        {
            if (!_suppressedUnregisteredLuaClasses.Contains(k) && !IsVanillaClassName(k))
                customSet.Add(_canonicalCase.TryGetValue(k, out var canon) ? canon : k);
        }
        foreach (var kv in _luaClasses)
        {
            if (!IsVanillaClassName(kv.Value.Id))
                customSet.Add(kv.Value.Id);
        }

        _cachedCustomClasses = new string[customSet.Count];
        customSet.CopyTo(_cachedCustomClasses);
        _cachedContentHash = ComputeContentHash(_cachedCustomClasses);
    }

    /// <summary>
    /// Compute deterministic content hash: `"vanilla"` when empty, otherwise
    /// `"modded:<12 lowercase hex>"` over sorted lowercase deduplicated custom class IDs.
    /// </summary>
    public static string ComputeContentHash(IEnumerable<string>? customClassIds)
    {
        if (customClassIds == null) return VanillaContentHash;

        var norm = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var raw in customClassIds)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            string cleaned = raw.Trim().ToLowerInvariant();
            if (cleaned.Length == 0 || IsVanillaClassName(cleaned)) continue;
            norm.Add(cleaned);
        }

        if (norm.Count == 0)
            return VanillaContentHash;

        string joined = string.Join(",", norm);
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(joined));
        var sb = new StringBuilder(7 + 12);
        sb.Append("modded:");
        for (int i = 0; i < 6; i++)
            sb.Append(hash[i].ToString("x2"));
        return sb.ToString();
    }

    private static ScanSnapshot BuildSnapshotLocked()
    {
        var allSet = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        int vanillaCount = 0;

        if (_spawnDbScanned)
        {
            foreach (var k in _liveClasses)
                if (!_suppressedUnregisteredLuaClasses.Contains(k))
                    allSet.Add(k);
        }
        else
        {
            foreach (var v in VanillaClassKeys)
                allSet.Add(v);
        }

        var luaIds = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in _luaClasses)
        {
            allSet.Add(kv.Value.Id);
            luaIds.Add(kv.Value.Id);
        }

        foreach (var k in allSet)
            if (IsVanillaClassName(k)) vanillaCount++;

        var allArr = new string[allSet.Count];
        allSet.CopyTo(allArr);
        var luaArr = new string[luaIds.Count];
        luaIds.CopyTo(luaArr);

        return new ScanSnapshot
        {
            SpawnDbReady = _spawnDbScanned,
            ContentHash = _cachedContentHash,
            IsVanilla = _cachedCustomClasses.Length == 0,
            VanillaCount = vanillaCount,
            CustomCount = _cachedCustomClasses.Length,
            TotalClasses = allArr.Length,
            AbilityCount = _liveAbilities.Count,
            PassiveCount = _livePassives.Count,
            ItemCount = _liveItems.Count,
            CustomClasses = (string[])_cachedCustomClasses.Clone(),
            AllClasses = allArr,
            LuaClasses = luaArr,
        };
    }

    public static List<ClassEntry> GetAllClasses()
    {
        EnsureFreshScan();
        lock (_sync)
        {
            var merged = new Dictionary<string, ClassEntry>(StringComparer.OrdinalIgnoreCase);

            IEnumerable<string> basePool = _spawnDbScanned ? _liveClasses : VanillaClassKeys;
            foreach (var id in basePool)
            {
                if (_suppressedUnregisteredLuaClasses.Contains(id)) continue;
                bool isVanilla = IsVanillaClassName(id);
                merged[id] = new ClassEntry
                {
                    Id = id,
                    DisplayName = id,
                    BaseClass = isVanilla ? id : "Colorless",
                    Source = isVanilla ? "vanilla" : "external_gon",
                    OwnerMod = isVanilla ? "game" : "external_mod",
                    HasLuaHooks = _luaHookedClasses.Contains(id),
                };
            }

            foreach (var kv in _luaClasses)
            {
                var lc = kv.Value;
                merged[lc.Id] = new ClassEntry
                {
                    Id = lc.Id,
                    DisplayName = string.IsNullOrEmpty(lc.DisplayName) ? lc.Id : lc.DisplayName,
                    Description = lc.Description,
                    BaseClass = lc.BaseClass,
                    Source = "lua_mod",
                    OwnerMod = lc.OwnerMod,
                    Version = lc.Version,
                    Author = lc.Author,
                    HasLuaHooks = lc.HasLuaHooks || _luaHookedClasses.Contains(lc.Id),
                };
            }

            var list = new List<ClassEntry>(merged.Values);
            list.Sort((a, b) => string.Compare(a.Id, b.Id, StringComparison.OrdinalIgnoreCase));
            return list;
        }
    }

    public static bool HasClass(string? className)
    {
        if (string.IsNullOrWhiteSpace(className)) return true;
        string trimmed = className.Trim();
        if (CollarlessPlaceholders.Contains(trimmed) || VanillaClassKeys.Contains(trimmed))
            return true;

        EnsureFreshScan();
        lock (_sync)
            return (_liveClasses.Contains(trimmed) && !_suppressedUnregisteredLuaClasses.Contains(trimmed))
                || _luaClasses.ContainsKey(trimmed);
    }

    public static bool HasAbility(string? abilityName)
    {
        if (string.IsNullOrWhiteSpace(abilityName)) return true;
        string trimmed = abilityName.Trim();
        if (BuiltinAbilityPlaceholders.Contains(trimmed)) return true;
        EnsureFreshScan();
        lock (_sync)
            return !_spawnDbScanned || _liveAbilities.Count == 0 || _liveAbilities.Contains(trimmed);
    }

    public static bool HasPassive(string? passiveName)
    {
        if (string.IsNullOrWhiteSpace(passiveName)) return true;
        string trimmed = passiveName.Trim().TrimEnd('+');
        if (trimmed.Length == 0 || string.Equals(trimmed, "None", StringComparison.OrdinalIgnoreCase))
            return true;
        EnsureFreshScan();
        lock (_sync)
            return !_spawnDbScanned || _livePassives.Count == 0 || _livePassives.Contains(trimmed);
    }

    public static bool HasItem(string? itemName)
    {
        if (string.IsNullOrWhiteSpace(itemName)) return true;
        string trimmed = itemName.Trim();
        if (trimmed.Length == 0 || string.Equals(trimmed, "None", StringComparison.OrdinalIgnoreCase))
            return true;
        EnsureFreshScan();
        lock (_sync)
            return !_spawnDbScanned || _liveItems.Count == 0 || _liveItems.Contains(trimmed);
    }

    // ── Tier 1 Pre-Spawn CatBlob Compatibility Validator ─────────────

    public static CatCompatibilityReport ValidateRawCatBlob(byte[]? rawBlob)
    {
        var report = new CatCompatibilityReport();
        if (rawBlob == null || rawBlob.Length < 16)
        {
            report.Compatible = false;
            report.ParseOk = false;
            report.Summary = "Invalid or truncated raw v19 CatData blob";
            return report;
        }

        CatDatabase.CatInfo cat;
        try
        {
            cat = CatDatabase.ParseRawCatBlob(0, rawBlob);
        }
        catch (Exception ex)
        {
            report.Compatible = false;
            report.ParseOk = false;
            report.Summary = $"Failed to parse v19 CatData blob: {ex.Message}";
            return report;
        }

        return ValidateParsedCat(cat);
    }

    public static CatCompatibilityReport ValidateParsedCat(CatDatabase.CatInfo cat)
    {
        EnsureFreshScan();
        var report = new CatCompatibilityReport
        {
            ParseOk = true,
            CatName = cat.Name ?? "",
            Collar = cat.Collar ?? "",
            IsCustomClass = !IsVanillaClassName(cat.Collar),
        };

        bool checkedDb;
        lock (_sync)
        {
            checkedDb = _spawnDbScanned;
            report.SpawnDbChecked = checkedDb;

            if (!string.IsNullOrWhiteSpace(cat.Collar) && !CollarlessPlaceholders.Contains(cat.Collar))
            {
                bool knownClass = VanillaClassKeys.Contains(cat.Collar)
                    || _luaClasses.ContainsKey(cat.Collar)
                    || (checkedDb && _liveClasses.Contains(cat.Collar) && !_suppressedUnregisteredLuaClasses.Contains(cat.Collar));
                if (!knownClass)
                    report.MissingClasses.Add(cat.Collar);
            }

            if (checkedDb && _liveAbilities.Count > 0)
            {
                foreach (var ab in cat.BasicAbilities)
                {
                    if (!BuiltinAbilityPlaceholders.Contains(ab) && !_liveAbilities.Contains(ab))
                        AddUnique(report.MissingAbilities, ab);
                }
                foreach (var sp in cat.Spells)
                {
                    if (!BuiltinAbilityPlaceholders.Contains(sp) && !_liveAbilities.Contains(sp))
                        AddUnique(report.MissingAbilities, sp);
                }
            }

            if (checkedDb && _livePassives.Count > 0)
            {
                foreach (var pas in cat.Passives)
                {
                    string clean = pas.Trim().TrimEnd('+');
                    if (clean.Length > 0 && !string.Equals(clean, "None", StringComparison.OrdinalIgnoreCase) && !_livePassives.Contains(clean))
                        AddUnique(report.MissingPassives, clean);
                }
            }

            if (checkedDb && _liveItems.Count > 0)
            {
                foreach (var kv in cat.Equipment)
                {
                    string item = kv.Value?.Trim() ?? "";
                    if (item.Length > 0 && !string.Equals(item, "None", StringComparison.OrdinalIgnoreCase) && !_liveItems.Contains(item))
                        AddUnique(report.MissingItems, item);
                }
            }
        }

        bool hasMissing = report.MissingClasses.Count > 0
            || report.MissingAbilities.Count > 0
            || report.MissingPassives.Count > 0
            || report.MissingItems.Count > 0;

        report.Compatible = !hasMissing;
        if (!hasMissing)
        {
            report.Summary = report.IsCustomClass
                ? $"Compatible custom class '{report.Collar}'"
                : "Compatible";
        }
        else
        {
            var parts = new List<string>(4);
            if (report.MissingClasses.Count > 0)
                parts.Add($"classes=[{string.Join(",", report.MissingClasses)}]");
            if (report.MissingAbilities.Count > 0)
                parts.Add($"abilities=[{string.Join(",", report.MissingAbilities)}]");
            if (report.MissingPassives.Count > 0)
                parts.Add($"passives=[{string.Join(",", report.MissingPassives)}]");
            if (report.MissingItems.Count > 0)
                parts.Add($"items=[{string.Join(",", report.MissingItems)}]");
            report.Summary = "Missing local mod definitions: " + string.Join("; ", parts);
        }

        return report;
    }

    // ── Tier 2 Lua Custom Class Registration & Hook Ownership ────────

    public static bool TryRegisterLuaClass(
        string id,
        string? displayName,
        string? description,
        string? baseClass,
        string? ownerMod,
        string? version,
        string? author,
        bool hasHooks,
        IEnumerable<(string path, string snippet)>? gonAppends,
        IEnumerable<string>? swfSpecs,
        out ClassEntry? entry,
        out string error)
    {
        entry = null;
        error = "";

        if (string.IsNullOrWhiteSpace(id))
        {
            error = "Custom class 'id' is required";
            return false;
        }
        string cleanId = id.Trim();
        if (cleanId.Length > 32)
        {
            error = "Custom class 'id' must be <= 32 characters";
            return false;
        }
        foreach (char ch in cleanId)
        {
            if (!(char.IsLetterOrDigit(ch) || ch == '_' || ch == '-'))
            {
                error = $"Custom class 'id' contains invalid character '{ch}' (allowed: A-Z, a-z, 0-9, _, -)";
                return false;
            }
        }

        EnsureFreshScan();
        bool preExistingInLiveDb;
        lock (_sync)
        {
            preExistingInLiveDb = _liveClasses.Contains(cleanId) && !_suppressedUnregisteredLuaClasses.Contains(cleanId);
        }

        string owner = string.IsNullOrWhiteSpace(ownerMod) ? ModRegistry.CurrentLoadingModId : ownerMod.Trim();
        var reg = new ClassEntry
        {
            Id = cleanId,
            DisplayName = string.IsNullOrWhiteSpace(displayName) ? cleanId : displayName.Trim(),
            Description = description?.Trim() ?? "",
            BaseClass = string.IsNullOrWhiteSpace(baseClass) ? "Colorless" : baseClass.Trim(),
            Source = "lua_mod",
            OwnerMod = owner,
            Version = version?.Trim() ?? "",
            Author = author?.Trim() ?? "",
            HasLuaHooks = hasHooks,
            WasPreExistingInLiveDb = preExistingInLiveDb,
        };

        // Remove any prior registration for the same ID cleanly before re-registering
        UnregisterLuaClass(cleanId);

        lock (_sync)
        {
            _suppressedUnregisteredLuaClasses.Remove(cleanId);
        }

        if (gonAppends != null)
        {
            foreach (var (path, snippet) in gonAppends)
            {
                if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(snippet)) continue;
                int gid = GonInjector.RegisterGonAppend(path, snippet, owner);
                if (gid > 0) reg.GonRegistrationIds.Add(gid);
            }
        }

        if (swfSpecs != null)
        {
            foreach (var swf in swfSpecs)
            {
                if (string.IsNullOrWhiteSpace(swf)) continue;
                int sid = GonInjector.RegisterSwfAppend(swf, owner);
                if (sid > 0) reg.SwfRegistrationIds.Add(sid);
            }
        }

        lock (_sync)
        {
            _luaClasses[cleanId] = reg;
            _canonicalCase[cleanId] = cleanId;
            if (hasHooks) _luaHookedClasses.Add(cleanId);
            RecomputeFingerprintLocked();
        }

        entry = reg;
        ModTheMewCore.Log(
            $"[Classes] Registered Lua custom class '{cleanId}' (owner='{owner}', base='{reg.BaseClass}', " +
            $"gon={reg.GonRegistrationIds.Count}, swf={reg.SwfRegistrationIds.Count}, hooks={hasHooks}, hash={ContentHash})");
        return true;
    }

    public static void MarkClassHasLuaHooks(string classId, bool hasHooks)
    {
        if (string.IsNullOrWhiteSpace(classId)) return;
        string cleanId = classId.Trim();
        lock (_sync)
        {
            if (hasHooks) _luaHookedClasses.Add(cleanId);
            else _luaHookedClasses.Remove(cleanId);
            if (_luaClasses.TryGetValue(cleanId, out var entry))
                entry.HasLuaHooks = hasHooks;
        }
    }

    public static bool UnregisterLuaClass(string? classId)
    {
        if (string.IsNullOrWhiteSpace(classId)) return false;
        string cleanId = classId.Trim();
        ClassEntry? existing = null;
        lock (_sync)
        {
            if (_luaClasses.TryGetValue(cleanId, out existing))
            {
                _luaClasses.Remove(cleanId);
                if (!existing.WasPreExistingInLiveDb)
                    _suppressedUnregisteredLuaClasses.Add(cleanId);
            }
            _luaHookedClasses.Remove(cleanId);
            RecomputeFingerprintLocked();
        }

        if (existing != null)
        {
            foreach (int gid in existing.GonRegistrationIds) GonInjector.Unregister(gid);
            foreach (int sid in existing.SwfRegistrationIds) GonInjector.Unregister(sid);
            ModTheMewCore.Log($"[Classes] Unregistered Lua custom class '{cleanId}' (hash={ContentHash})");
            return true;
        }
        return false;
    }

    public static void ResetLuaClasses()
    {
        List<ClassEntry> removed;
        lock (_sync)
        {
            removed = new List<ClassEntry>(_luaClasses.Values);
            foreach (var r in removed)
            {
                if (!r.WasPreExistingInLiveDb)
                    _suppressedUnregisteredLuaClasses.Add(r.Id);
            }
            _luaClasses.Clear();
            _luaHookedClasses.Clear();
            RecomputeFingerprintLocked();
        }

        foreach (var e in removed)
        {
            foreach (int gid in e.GonRegistrationIds) GonInjector.Unregister(gid);
            foreach (int sid in e.SwfRegistrationIds) GonInjector.Unregister(sid);
        }
    }

    // ── Deterministic Self-Test (Startup) ────────────────────────────

    public static bool SelfTest(out string error)
    {
        error = "";
        try
        {
            if (ComputeContentHash(Array.Empty<string>()) != VanillaContentHash)
            {
                error = "Empty custom class list did not hash to 'vanilla'";
                return false;
            }
            if (ComputeContentHash(new[] { "Fighter", "Medic", "Colorless" }) != VanillaContentHash)
            {
                error = "Vanilla class names did not hash to 'vanilla'";
                return false;
            }

            string h1 = ComputeContentHash(new[] { "Chronomancer", "Bard" });
            string h2 = ComputeContentHash(new[] { "bard", "CHRONOMANCER", "Bard" });
            if (!h1.StartsWith("modded:", StringComparison.Ordinal) || h1.Length != 19 || h1 != h2)
            {
                error = $"Non-deterministic custom class hash: h1='{h1}', h2='{h2}'";
                return false;
            }

            if (!IsVanillaClassName("Medic") || !IsVanillaClassName("Colorless") || IsVanillaClassName("Chronomancer"))
            {
                error = "Vanilla class classifier failed sanity check";
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static void AddUnique(List<string> list, string val)
    {
        for (int i = 0; i < list.Count; i++)
            if (string.Equals(list[i], val, StringComparison.OrdinalIgnoreCase))
                return;
        list.Add(val);
    }
}
