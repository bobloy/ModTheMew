using System;
using System.Buffers;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using MoonSharp.Interpreter;

namespace ModTheMew;

/// <summary>
/// Per-mod persistent JSON configuration (`lua_mods/&lt;mod_id&gt;/config.json`) and save-isolated
/// mod storage (`mod_storage/&lt;mod_id&gt;.json`) with strict path-traversal guards, atomic
/// `.tmp` + `File.Move(..., overwrite: true)` writes, and a 100% reflection-free
/// `Utf8JsonReader` / `Utf8JsonWriter` codec safe under NativeAOT.
/// </summary>
public static class ModStorage
{
    private const int MaxJsonDepth = 48;
    private const int MaxModIdLength = 64;
    private const int MaxStorageFileBytes = 4 * 1024 * 1024;

    private static readonly ConcurrentDictionary<string, ModJsonStore> _configStores =
        new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, ModJsonStore> _dataStores =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Monotonic tick (Environment.TickCount64) of the most recent atomic write.</summary>
    public static long LastWriteTick { get; internal set; }

    public static string DefaultBaseDirectory => AppContext.BaseDirectory;

    // ── Mod ID Sanitization & Path Traversal Prevention ──────────────

    /// <summary>
    /// Returns true iff `modId` is a safe single-segment identifier (`[A-Za-z0-9._-]`,
    /// not `.` or `..`, no consecutive `..`, no path separators, 1..64 chars).
    /// </summary>
    public static bool IsValidModId(string? modId)
    {
        if (string.IsNullOrWhiteSpace(modId)) return false;
        if (modId.Length > MaxModIdLength) return false;
        if (modId == "." || modId == "..") return false;
        if (modId.StartsWith('.') || modId.EndsWith('.')) return false;
        if (modId.Contains("..", StringComparison.Ordinal)) return false;

        for (int i = 0; i < modId.Length; i++)
        {
            char c = modId[i];
            bool ok = (c >= 'a' && c <= 'z') ||
                      (c >= 'A' && c <= 'Z') ||
                      (c >= '0' && c <= '9') ||
                      c == '_' || c == '-' || c == '.';
            if (!ok) return false;
        }
        return true;
    }

    /// <summary>Validate `modId` or throw an ArgumentException if unsafe.</summary>
    public static string RequireSafeModId(string? modId)
    {
        if (!IsValidModId(modId))
            throw new ArgumentException($"Unsafe or invalid mod id: '{modId}'", nameof(modId));
        return modId!;
    }

    /// <summary>Resolve `lua_mods/&lt;mod_id&gt;/config.json` safely under `baseRootDir`.</summary>
    public static string ResolveConfigPath(string modId, string? modDirectory = null, string? baseRootDir = null)
    {
        string safeId = RequireSafeModId(modId);
        string root = Path.GetFullPath(string.IsNullOrWhiteSpace(baseRootDir) ? DefaultBaseDirectory : baseRootDir);
        string luaModsRoot = EnsureTrailingSeparator(Path.GetFullPath(Path.Combine(root, "lua_mods")));

        string target;
        if (!string.IsNullOrWhiteSpace(modDirectory))
        {
            string fullModDir = Path.GetFullPath(modDirectory);
            string luaModsTrimmed = luaModsRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            // If modDirectory is a packaged mod subdirectory inside lua_mods/, place config.json inside it;
            // if modDirectory IS lua_mods/ itself (loose script), place under lua_mods/<safeId>/config.json.
            if (string.Equals(fullModDir, luaModsTrimmed, StringComparison.OrdinalIgnoreCase))
            {
                target = Path.GetFullPath(Path.Combine(luaModsRoot, safeId, "config.json"));
            }
            else
            {
                if (!EnsureTrailingSeparator(fullModDir).StartsWith(luaModsRoot, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"Mod directory escapes lua_mods root: '{modDirectory}'");
                target = Path.GetFullPath(Path.Combine(fullModDir, "config.json"));
            }
        }
        else
        {
            target = Path.GetFullPath(Path.Combine(luaModsRoot, safeId, "config.json"));
        }

        if (!target.StartsWith(luaModsRoot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Resolved config path escapes lua_mods root: '{target}'");

        return target;
    }

    /// <summary>Resolve save-isolated `mod_storage/[&lt;saveScope&gt;/]&lt;mod_id&gt;.json` safely under `baseRootDir`.</summary>
    public static string ResolveStoragePath(string modId, string? saveScope = null, string? baseRootDir = null)
    {
        string safeId = RequireSafeModId(modId);
        string root = Path.GetFullPath(string.IsNullOrWhiteSpace(baseRootDir) ? DefaultBaseDirectory : baseRootDir);
        string storageRoot = EnsureTrailingSeparator(Path.GetFullPath(Path.Combine(root, "mod_storage")));

        string target;
        if (!string.IsNullOrWhiteSpace(saveScope))
        {
            string safeScope = RequireSafeModId(saveScope);
            target = Path.GetFullPath(Path.Combine(storageRoot, safeScope, safeId + ".json"));
        }
        else
        {
            target = Path.GetFullPath(Path.Combine(storageRoot, safeId + ".json"));
        }

        if (!target.StartsWith(storageRoot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Resolved storage path escapes mod_storage root: '{target}'");

        return target;
    }

    private static string EnsureTrailingSeparator(string fullPath)
    {
        if (!fullPath.EndsWith(Path.DirectorySeparatorChar) && !fullPath.EndsWith(Path.AltDirectorySeparatorChar))
            return fullPath + Path.DirectorySeparatorChar;
        return fullPath;
    }

    // ── Store Accessors & MoonSharp Table Bindings ───────────────────

    public static ModJsonStore GetConfigStore(string modId, string? modDirectory = null, string? baseRootDir = null)
    {
        string path = ResolveConfigPath(modId, modDirectory, baseRootDir);
        return _configStores.GetOrAdd(path, p => new ModJsonStore(modId, p));
    }

    public static ModJsonStore GetDataStore(string modId, string? saveScope = null, string? baseRootDir = null)
    {
        string path = ResolveStoragePath(modId, saveScope, baseRootDir);
        return _dataStores.GetOrAdd(path, p => new ModJsonStore(modId, p));
    }

    public static void ResetCaches()
    {
        _configStores.Clear();
        _dataStores.Clear();
    }

    /// <summary>Ready-to-bind MoonSharp `mod.config` table for `ModRegistry` integration.</summary>
    public static Table CreateLuaConfigTable(Script lua, string modId, string? modDirectory = null)
        => GetConfigStore(modId, modDirectory).CreateLuaTable(lua);

    /// <summary>Ready-to-bind MoonSharp `mod.storage` table for `ModRegistry` integration.</summary>
    public static Table CreateLuaStorageTable(Script lua, string modId, string? saveScope = null)
        => GetDataStore(modId, saveScope).CreateLuaTable(lua);

    // ── Atomic File I/O ──────────────────────────────────────────────

    public static void WriteBytesAtomically(string targetPath, byte[] utf8Bytes)
    {
        if (string.IsNullOrWhiteSpace(targetPath))
            throw new ArgumentException("Target path is empty", nameof(targetPath));
        if (utf8Bytes.Length > MaxStorageFileBytes)
            throw new InvalidOperationException($"Mod storage payload ({utf8Bytes.Length} B) exceeds {MaxStorageFileBytes} B cap");

        string fullTarget = Path.GetFullPath(targetPath);
        string? dir = Path.GetDirectoryName(fullTarget);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            Directory.CreateDirectory(dir);

        string tmpPath = $"{fullTarget}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var fs = new FileStream(tmpPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                fs.Write(utf8Bytes, 0, utf8Bytes.Length);
                fs.Flush(flushToDisk: true);
            }
            LastWriteTick = Environment.TickCount64;
            File.Move(tmpPath, fullTarget, overwrite: true);
            LastWriteTick = Environment.TickCount64;
        }
        catch
        {
            try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
            throw;
        }
    }

    // ── Reflection-Free NativeAOT JSON Parser (Utf8JsonReader) ───────

    public static Dictionary<string, object?> ParseJsonObject(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return new Dictionary<string, object?>(StringComparer.Ordinal);
        return ParseJsonObject(Encoding.UTF8.GetBytes(json));
    }

    public static Dictionary<string, object?> ParseJsonObject(ReadOnlySpan<byte> utf8Json)
    {
        if (utf8Json.IsEmpty)
            return new Dictionary<string, object?>(StringComparer.Ordinal);

        var opts = new JsonReaderOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            MaxDepth = MaxJsonDepth,
        };
        var reader = new Utf8JsonReader(utf8Json, opts);
        if (!reader.Read())
            return new Dictionary<string, object?>(StringComparer.Ordinal);

        if (reader.TokenType != JsonTokenType.StartObject)
            throw new JsonException($"Expected root JSON object, found {reader.TokenType}");

        return ReadObject(ref reader, 0);
    }

    public static object? ParseJsonValue(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        byte[] bytes = Encoding.UTF8.GetBytes(json);
        var opts = new JsonReaderOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            MaxDepth = MaxJsonDepth,
        };
        var reader = new Utf8JsonReader(bytes, opts);
        return reader.Read() ? ReadValue(ref reader, 0) : null;
    }

    private static Dictionary<string, object?> ReadObject(ref Utf8JsonReader reader, int depth)
    {
        if (depth > MaxJsonDepth)
            throw new JsonException("JSON nesting exceeds maximum allowed depth");

        var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
                return dict;
            if (reader.TokenType != JsonTokenType.PropertyName)
                throw new JsonException($"Expected property name, got {reader.TokenType}");

            string key = reader.GetString() ?? "";
            if (!reader.Read())
                throw new JsonException($"Unexpected EOF after property '{key}'");

            dict[key] = ReadValue(ref reader, depth + 1);
        }
        throw new JsonException("Unterminated JSON object");
    }

    private static List<object?> ReadArray(ref Utf8JsonReader reader, int depth)
    {
        if (depth > MaxJsonDepth)
            throw new JsonException("JSON nesting exceeds maximum allowed depth");

        var list = new List<object?>();
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndArray)
                return list;
            list.Add(ReadValue(ref reader, depth + 1));
        }
        throw new JsonException("Unterminated JSON array");
    }

    private static object? ReadValue(ref Utf8JsonReader reader, int depth)
    {
        return reader.TokenType switch
        {
            JsonTokenType.StartObject => ReadObject(ref reader, depth),
            JsonTokenType.StartArray  => ReadArray(ref reader, depth),
            JsonTokenType.String      => reader.GetString() ?? "",
            JsonTokenType.True        => true,
            JsonTokenType.False       => false,
            JsonTokenType.Null        => null,
            JsonTokenType.Number      => reader.TryGetInt64(out long l)
                                            ? (l >= int.MinValue && l <= int.MaxValue ? (object)(int)l : l)
                                            : reader.GetDouble(),
            _ => throw new JsonException($"Unsupported JSON token {reader.TokenType}"),
        };
    }

    // ── Reflection-Free NativeAOT JSON Serializer (Utf8JsonWriter) ───

    public static byte[] ToJsonBytes(object? value, bool indented = true)
    {
        var buffer = new ArrayBufferWriter<byte>(256);
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = indented }))
        {
            WriteValue(writer, value, 0);
            writer.Flush();
        }
        return buffer.WrittenSpan.ToArray();
    }

    public static string ToJson(object? value, bool indented = true)
        => Encoding.UTF8.GetString(ToJsonBytes(value, indented));

    private static void WriteValue(Utf8JsonWriter writer, object? value, int depth)
    {
        if (depth > MaxJsonDepth)
            throw new InvalidOperationException("Object nesting exceeds maximum JSON serialization depth");

        switch (value)
        {
            case null:
                writer.WriteNullValue();
                break;
            case bool b:
                writer.WriteBooleanValue(b);
                break;
            case string s:
                writer.WriteStringValue(s);
                break;
            case int i:
                writer.WriteNumberValue(i);
                break;
            case long l:
                writer.WriteNumberValue(l);
                break;
            case uint u:
                writer.WriteNumberValue(u);
                break;
            case ulong ul:
                writer.WriteNumberValue(ul);
                break;
            case float f:
                if (float.IsNaN(f) || float.IsInfinity(f)) writer.WriteNullValue();
                else writer.WriteNumberValue(f);
                break;
            case double d:
                if (double.IsNaN(d) || double.IsInfinity(d)) writer.WriteNullValue();
                else writer.WriteNumberValue(d);
                break;
            case decimal dec:
                writer.WriteNumberValue(dec);
                break;
            case IReadOnlyDictionary<string, object?> roDict:
                writer.WriteStartObject();
                foreach (var kv in roDict)
                {
                    writer.WritePropertyName(kv.Key);
                    WriteValue(writer, kv.Value, depth + 1);
                }
                writer.WriteEndObject();
                break;
            case IDictionary<string, object?> dict:
                writer.WriteStartObject();
                foreach (var kv in dict)
                {
                    writer.WritePropertyName(kv.Key);
                    WriteValue(writer, kv.Value, depth + 1);
                }
                writer.WriteEndObject();
                break;
            case IEnumerable list when value is not string:
                writer.WriteStartArray();
                foreach (object? elem in list)
                    WriteValue(writer, elem, depth + 1);
                writer.WriteEndArray();
                break;
            default:
                writer.WriteStringValue(Convert.ToString(value, CultureInfo.InvariantCulture) ?? "");
                break;
        }
    }

    internal static object? DeepCloneValue(object? value, int depth = 0)
    {
        if (depth > MaxJsonDepth)
            throw new InvalidOperationException("Value nesting exceeds maximum depth");

        switch (value)
        {
            case null:
            case bool:
            case string:
            case int:
            case long:
            case uint:
            case ulong:
            case float:
            case double:
            case decimal:
                return value;
            case IReadOnlyDictionary<string, object?> roDict:
            {
                var copy = new Dictionary<string, object?>(roDict.Count, StringComparer.Ordinal);
                foreach (var kv in roDict)
                    copy[kv.Key] = DeepCloneValue(kv.Value, depth + 1);
                return copy;
            }
            case IDictionary<string, object?> dict:
            {
                var copy = new Dictionary<string, object?>(dict.Count, StringComparer.Ordinal);
                foreach (var kv in dict)
                    copy[kv.Key] = DeepCloneValue(kv.Value, depth + 1);
                return copy;
            }
            case IEnumerable seq:
            {
                var copy = new List<object?>();
                foreach (object? item in seq)
                    copy.Add(DeepCloneValue(item, depth + 1));
                return copy;
            }
            default:
                return Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
        }
    }

    // ── MoonSharp DynValue <-> CLR Conversion (Zero Reflection) ──────

    public static DynValue ToDynValue(Script lua, object? value)
    {
        switch (value)
        {
            case null:
                return DynValue.Nil;
            case bool b:
                return DynValue.NewBoolean(b);
            case string s:
                return DynValue.NewString(s);
            case int i:
                return DynValue.NewNumber(i);
            case long l:
                return DynValue.NewNumber(l);
            case float f:
                return DynValue.NewNumber(f);
            case double d:
                return DynValue.NewNumber(d);
            case IReadOnlyDictionary<string, object?> roDict:
            {
                var tbl = new Table(lua);
                foreach (var kv in roDict)
                    tbl[kv.Key] = ToDynValue(lua, kv.Value);
                return DynValue.NewTable(tbl);
            }
            case IDictionary<string, object?> dict:
            {
                var tbl = new Table(lua);
                foreach (var kv in dict)
                    tbl[kv.Key] = ToDynValue(lua, kv.Value);
                return DynValue.NewTable(tbl);
            }
            case IList<object?> list:
            {
                var tbl = new Table(lua);
                for (int i = 0; i < list.Count; i++)
                    tbl[i + 1] = ToDynValue(lua, list[i]);
                return DynValue.NewTable(tbl);
            }
            default:
                return DynValue.NewString(Convert.ToString(value, CultureInfo.InvariantCulture) ?? "");
        }
    }

    public static object? FromDynValue(DynValue dv, int depth = 0)
    {
        if (depth > MaxJsonDepth)
            throw new ScriptRuntimeException("Table nesting too deep for JSON serialization (cyclic reference?)");

        return dv.Type switch
        {
            DataType.Nil or DataType.Void => null,
            DataType.Boolean              => dv.Boolean,
            DataType.String               => dv.String,
            DataType.Number               => NormalizeLuaNumber(dv.Number),
            DataType.Table                => FromLuaTable(dv.Table, depth + 1),
            _ => throw new ScriptRuntimeException($"Cannot serialize Lua type '{dv.Type}' to JSON storage"),
        };
    }

    private static object? NormalizeLuaNumber(double n)
    {
        if (double.IsNaN(n) || double.IsInfinity(n)) return null;
        double truncated = Math.Truncate(n);
        if (n == truncated && truncated >= long.MinValue && truncated <= long.MaxValue)
        {
            long l = (long)truncated;
            return (l >= int.MinValue && l <= int.MaxValue) ? (int)l : l;
        }
        return n;
    }

    private static object FromLuaTable(Table tbl, int depth)
    {
        // Detect dense 1..N Lua sequence vs string-keyed dictionary
        int count = 0;
        int maxIntKey = 0;
        bool allSequentialInts = true;

        foreach (TablePair pair in tbl.Pairs)
        {
            count++;
            if (pair.Key.Type == DataType.Number)
            {
                double k = pair.Key.Number;
                int ik = (int)k;
                if (k == ik && ik >= 1)
                {
                    if (ik > maxIntKey) maxIntKey = ik;
                    continue;
                }
            }
            allSequentialInts = false;
        }

        if (count > 0 && allSequentialInts && maxIntKey == count)
        {
            var list = new List<object?>(count);
            for (int i = 1; i <= count; i++)
                list.Add(FromDynValue(tbl.Get(i), depth));
            return list;
        }

        var dict = new Dictionary<string, object?>(count, StringComparer.Ordinal);
        foreach (TablePair pair in tbl.Pairs)
        {
            string key = pair.Key.Type == DataType.String
                ? pair.Key.String
                : pair.Key.ToPrintString();
            dict[key] = FromDynValue(pair.Value, depth);
        }
        return dict;
    }

    // ── Self-Test ────────────────────────────────────────────────────

    public static bool SelfTest(out string detail)
    {
        detail = "";
        try
        {
            // 1. Traversal rejection
            string[] badIds = { "", " ", ".", "..", "../evil", "..\\evil", "a/b", "a\\b", "c:d", ".hidden", "trail." };
            foreach (string bad in badIds)
            {
                if (IsValidModId(bad))
                {
                    detail = $"Accepted unsafe modId '{bad}'";
                    return false;
                }
            }

            // 2. Reflection-free nested JSON round-trip
            var root = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["enabled"] = true,
                ["maxCats"] = 4,
                ["bigSeed"] = 9007199254740991L,
                ["ratio"] = 1.25,
                ["title"] = "Arena \"Alpha\"",
                ["nothing"] = null,
                ["tags"] = new List<object?> { "vs", "coop", 42, false, null },
                ["nested"] = new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["host"] = "127.0.0.1",
                    ["port"] = 19420,
                },
            };

            string json = ToJson(root, indented: true);
            var parsed = ParseJsonObject(json);

            if (parsed["enabled"] is not bool b || !b ||
                parsed["maxCats"] is not int mc || mc != 4 ||
                parsed["bigSeed"] is not long bs || bs != 9007199254740991L ||
                parsed["ratio"] is not double rt || Math.Abs(rt - 1.25) > 1e-9 ||
                parsed["title"] as string != "Arena \"Alpha\"" ||
                parsed["nothing"] != null ||
                parsed["tags"] is not List<object?> tags || tags.Count != 5 ||
                parsed["nested"] is not Dictionary<string, object?> nested || (nested["port"] as int?) != 19420)
            {
                detail = "Round-trip JSON value mismatch";
                return false;
            }

            detail = "OK";
            return true;
        }
        catch (Exception ex)
        {
            detail = ex.Message;
            return false;
        }
    }
}

/// <summary>
/// Thread-safe per-mod JSON key-value store backed by atomic disk persistence.
/// </summary>
public sealed class ModJsonStore
{
    private readonly object _sync = new();
    private Dictionary<string, object?> _data = new(StringComparer.Ordinal);
    private bool _loaded;

    public string ModId { get; }
    public string FilePath { get; }

    public ModJsonStore(string modId, string filePath)
    {
        ModId = ModStorage.RequireSafeModId(modId);
        FilePath = Path.GetFullPath(filePath);
    }

    public Dictionary<string, object?> Load(bool forceReload = false)
    {
        lock (_sync)
        {
            if (_loaded && !forceReload)
                return (Dictionary<string, object?>)ModStorage.DeepCloneValue(_data)!;

            _data = new Dictionary<string, object?>(StringComparer.Ordinal);
            if (File.Exists(FilePath))
            {
                try
                {
                    byte[] bytes = File.ReadAllBytes(FilePath);
                    _data = ModStorage.ParseJsonObject(bytes);
                }
                catch (Exception ex)
                {
                    ModTheMewCore.Log($"[ModStorage] WARNING: Failed to parse '{FilePath}' ({ex.Message}); starting with empty store.");
                }
            }
            _loaded = true;
            return (Dictionary<string, object?>)ModStorage.DeepCloneValue(_data)!;
        }
    }

    public bool Save()
    {
        lock (_sync)
        {
            EnsureLoadedLocked();
            try
            {
                byte[] utf8 = ModStorage.ToJsonBytes(_data, indented: true);
                ModStorage.WriteBytesAtomically(FilePath, utf8);
                return true;
            }
            catch (Exception ex)
            {
                ModTheMewCore.Log($"[ModStorage] ERROR saving '{FilePath}': {ex.Message}");
                return false;
            }
        }
    }

    public bool Has(string key)
    {
        if (string.IsNullOrEmpty(key)) return false;
        lock (_sync)
        {
            EnsureLoadedLocked();
            return _data.ContainsKey(key);
        }
    }

    public object? Get(string key, object? defaultValue = null)
    {
        if (string.IsNullOrEmpty(key)) return defaultValue;
        lock (_sync)
        {
            EnsureLoadedLocked();
            return _data.TryGetValue(key, out object? val)
                ? ModStorage.DeepCloneValue(val)
                : defaultValue;
        }
    }

    public string GetString(string key, string defaultValue = "")
        => Get(key) is string s ? s : defaultValue;

    public int GetInt(string key, int defaultValue = 0)
    {
        object? v = Get(key);
        return v switch
        {
            int i    => i,
            long l   => (int)l,
            double d => (int)d,
            _        => defaultValue,
        };
    }

    public double GetDouble(string key, double defaultValue = 0.0)
    {
        object? v = Get(key);
        return v switch
        {
            double d => d,
            float f  => f,
            int i    => i,
            long l   => l,
            _        => defaultValue,
        };
    }

    public bool GetBool(string key, bool defaultValue = false)
        => Get(key) is bool b ? b : defaultValue;

    public bool Set(string key, object? value, bool autoSave = true)
    {
        if (string.IsNullOrEmpty(key))
            throw new ArgumentException("Storage key cannot be empty", nameof(key));

        lock (_sync)
        {
            EnsureLoadedLocked();
            _data[key] = ModStorage.DeepCloneValue(value);
            return !autoSave || Save();
        }
    }

    public bool Delete(string key, bool autoSave = true)
    {
        if (string.IsNullOrEmpty(key)) return false;
        lock (_sync)
        {
            EnsureLoadedLocked();
            bool removed = _data.Remove(key);
            if (removed && autoSave) Save();
            return removed;
        }
    }

    public bool Clear(bool autoSave = true)
    {
        lock (_sync)
        {
            _loaded = true;
            _data.Clear();
            return !autoSave || Save();
        }
    }

    /// <summary>Populate missing keys from `defaults` without overwriting existing user values.</summary>
    public int ApplyDefaults(IReadOnlyDictionary<string, object?> defaults, bool autoSave = true)
    {
        if (defaults == null || defaults.Count == 0) return 0;
        lock (_sync)
        {
            EnsureLoadedLocked();
            int added = 0;
            foreach (var kv in defaults)
            {
                if (!_data.ContainsKey(kv.Key))
                {
                    _data[kv.Key] = ModStorage.DeepCloneValue(kv.Value);
                    added++;
                }
            }
            if (added > 0 && autoSave)
                Save();
            return added;
        }
    }

    public Dictionary<string, object?> Snapshot() => Load(forceReload: false);

    public bool ReplaceAll(IReadOnlyDictionary<string, object?> newValues, bool autoSave = true)
    {
        lock (_sync)
        {
            _loaded = true;
            _data = newValues != null
                ? (Dictionary<string, object?>)ModStorage.DeepCloneValue(newValues)!
                : new Dictionary<string, object?>(StringComparer.Ordinal);
            return !autoSave || Save();
        }
    }

    /// <summary>
    /// Create a MoonSharp Lua API table (`get`, `set`, `has`, `delete`, `all`, `defaults`,
    /// `save`, `reload`, `clear`, `path`) that ALSO supports direct property indexing
    /// (`mod.config.myKey` / `mod.config.myKey = 42`) via metatable `__index` / `__newindex`.
    /// </summary>
    public Table CreateLuaTable(Script lua)
    {
        var proxy = new Table(lua);
        var methods = new Table(lua);

        methods["path"] = (Func<string>)(() => FilePath);
        methods["has"] = (Func<string, bool>)(key => Has(key));
        methods["delete"] = (Func<string, bool>)(key => Delete(key, autoSave: true));
        methods["clear"] = (Func<bool>)(() => Clear(autoSave: true));

        methods["get"] = CallbackFunction.FromDelegate(lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            if (args.Count < 1) return DynValue.Nil;
            string key = args[0].CastToString();
            if (!Has(key))
                return args.Count >= 2 ? args[1] : DynValue.Nil;
            return ModStorage.ToDynValue(lua, Get(key));
        });

        methods["set"] = CallbackFunction.FromDelegate(lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            if (args.Count < 2)
                throw new ScriptRuntimeException("store.set(key, value) requires 2 arguments");
            string key = args[0].CastToString();
            DynValue val = args[1];
            bool ok = val.IsNil()
                ? Delete(key, autoSave: true)
                : Set(key, ModStorage.FromDynValue(val), autoSave: true);
            return DynValue.NewBoolean(ok);
        });

        methods["all"] = (Func<Table>)(() => ModStorage.ToDynValue(lua, Snapshot()).Table);

        methods["reload"] = (Func<Table>)(() => ModStorage.ToDynValue(lua, Load(forceReload: true)).Table);

        methods["defaults"] = (Func<Table, int>)(defTbl =>
        {
            if (defTbl == null) return 0;
            if (ModStorage.FromDynValue(DynValue.NewTable(defTbl)) is Dictionary<string, object?> dict)
                return ApplyDefaults(dict, autoSave: true);
            return 0;
        });

        methods["save"] = CallbackFunction.FromDelegate(lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            if (args.Count >= 1 && args[0].Type == DataType.Table)
            {
                if (ModStorage.FromDynValue(args[0]) is Dictionary<string, object?> dict)
                    return DynValue.NewBoolean(ReplaceAll(dict, autoSave: true));
            }
            return DynValue.NewBoolean(Save());
        });

        var mt = new Table(lua);
        mt["__index"] = CallbackFunction.FromDelegate(lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            if (args.Count < 2 || args[1].Type != DataType.String)
                return DynValue.Nil;
            string key = args[1].String;
            DynValue method = methods.RawGet(key);
            if (method != null && !method.IsNil())
                return method;
            return Has(key) ? ModStorage.ToDynValue(lua, Get(key)) : DynValue.Nil;
        });

        mt["__newindex"] = CallbackFunction.FromDelegate(lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            if (args.Count < 3 || args[1].Type != DataType.String)
                throw new ScriptRuntimeException("ModStorage keys must be strings");
            string key = args[1].String;
            if (methods.RawGet(key) != null && !methods.RawGet(key).IsNil())
                throw new ScriptRuntimeException($"Cannot overwrite reserved ModStorage method '{key}'");
            DynValue val = args[2];
            if (val.IsNil())
                Delete(key, autoSave: true);
            else
                Set(key, ModStorage.FromDynValue(val), autoSave: true);
            return DynValue.Nil;
        });

        proxy.MetaTable = mt;
        return proxy;
    }

    private void EnsureLoadedLocked()
    {
        if (!_loaded)
            Load(forceReload: false);
    }
}
