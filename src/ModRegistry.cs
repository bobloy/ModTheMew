using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using MoonSharp.Interpreter;

namespace ModTheMew;

/// <summary>
/// Manifest schema for packaged ModTheMew Lua mods and shared API libraries
/// (`lua_mods/<folder>/mod.json` or Mewtator-compatible `description.json`).
/// </summary>
public sealed class ModManifest
{
    [JsonPropertyName("id")] public string? Id { get; set; }
    [JsonPropertyName("title")] public string? Title { get; set; }
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("version")] public string? Version { get; set; }
    [JsonPropertyName("author")] public string? Author { get; set; }
    [JsonPropertyName("description")] public string? Description { get; set; }
    [JsonPropertyName("entry")] public string? Entry { get; set; }
    [JsonPropertyName("dependencies")] public List<string>? Dependencies { get; set; }
    [JsonPropertyName("requirements")] public List<string>? Requirements { get; set; }
    [JsonPropertyName("loadAfter")] public List<string>? LoadAfter { get; set; }
    [JsonPropertyName("enabled")] public bool? Enabled { get; set; }
}

[JsonSourceGenerationOptions(
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(ModManifest))]
internal partial class ModManifestJsonContext : JsonSerializerContext
{
}

/// <summary>
/// Discovers, dependency-sorts, loads, and tracks ModTheMew Lua packages and
/// cross-mod API exports.
///
/// Supports both:
///   1. Packaged folders: lua_mods/&lt;folder&gt;/mod.json (or description.json) + init.lua
///   2. Loose single-file scripts: lua_mods/*.lua (loaded after packaged mods)
/// </summary>
public static class ModRegistry
{
    public sealed class ModEntry
    {
        public string Id = "";
        public string Title = "";
        public string Version = "0.0.0";
        public string Author = "Unknown";
        public string Description = "";
        public string Directory = "";
        public string EntryPath = "";
        public bool IsPackage;
        public bool Enabled = true;
        public List<string> Dependencies = new();
        public List<string> LoadAfter = new();
        public string Status = "pending"; // loaded, skipped, error, disabled
        public string Detail = "";
    }

    private static readonly List<ModEntry> _mods = new();
    private static readonly Dictionary<string, Table> _apis = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, string> _apiOwners = new(StringComparer.Ordinal);

    /// <summary>Tracks which mod is currently executing top-level init code.</summary>
    public static string CurrentLoadingModId { get; private set; } = "core";

    public static IReadOnlyList<ModEntry> Mods => _mods;

    public static int ErrorModCount
    {
        get
        {
            int errs = 0;
            foreach (var m in _mods)
                if (m.Status == "error") errs++;
            return errs;
        }
    }

    /// <summary>Rebuild the Lua VM and reload all packaged mods &amp; loose scripts in topological order.</summary>
    public static void ReloadAll()
    {
        LuaEngine.ReloadAll();
    }

    /// <summary>Schedule `ModRegistry.ReloadAll()` safely on the game main thread (or run immediately when idle).</summary>
    public static void ScheduleReloadOnMainThread()
    {
        if (CoreThread.HasMainThreadTick)
            CoreThread.EnqueueMainThread(ReloadAll);
        else
            ReloadAll();
    }

    public static void Reset()
    {
        _mods.Clear();
        _apis.Clear();
        _apiOwners.Clear();
        ClassRegistry.ResetLuaClasses();
        ModSdkExtensions.ResetModResources();
        CurrentLoadingModId = "core";
    }

    public static bool RegisterApi(string name, Table apiTable, string? ownerMod = null)
    {
        if (string.IsNullOrWhiteSpace(name) || apiTable == null) return false;
        string owner = string.IsNullOrEmpty(ownerMod) ? CurrentLoadingModId : ownerMod;
        if (_apiOwners.TryGetValue(name, out var existing) && existing != owner)
        {
            ModTheMewCore.Log($"[API] WARNING: API '{name}' overwritten by '{owner}' (was '{existing}')");
        }
        _apis[name] = apiTable;
        _apiOwners[name] = owner;
        ModTheMewCore.Log($"[API] Registered '{name}' (owner: {owner})");
        return true;
    }

    public static Table? GetApi(string name)
        => _apis.TryGetValue(name, out var t) ? t : null;

    public static IReadOnlyDictionary<string, string> ApiOwners => _apiOwners;

    /// <summary>Discover packaged mods and loose scripts, resolve dependency order, and execute.</summary>
    public static void LoadAll(Script lua, string scriptsDir)
    {
        Reset();
        if (!Directory.Exists(scriptsDir)) return;

        var discovered = Discover(scriptsDir);
        ModTheMewCore.Log($"[ModLoader] Discovered {discovered.Count} mod(s) in {scriptsDir}");

        var ordered = ResolveOrder(discovered);
        foreach (var entry in ordered)
        {
            _mods.Add(entry);
            if (entry.Status != "pending")
            {
                ModTheMewCore.Log($"[ModLoader] SKIP {entry.Id} ({entry.Status}): {entry.Detail}");
                continue;
            }
            ExecuteMod(lua, entry);
        }

        int loaded = 0;
        foreach (var m in _mods) if (m.Status == "loaded") loaded++;
        ModTheMewCore.Log($"[ModLoader] Complete: {loaded}/{_mods.Count} mod(s) loaded, {_apis.Count} shared API(s) registered.");
    }

    private static List<ModEntry> Discover(string scriptsDir)
    {
        var list = new List<ModEntry>();
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1. Packaged mod folders (sorted alphabetically for deterministic base order)
        string[] dirs = Directory.GetDirectories(scriptsDir);
        Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
        foreach (string dir in dirs)
        {
            string folderName = Path.GetFileName(dir);
            if (folderName.StartsWith(".") || folderName.StartsWith("_")) continue;

            string? manifestPath = null;
            foreach (var mf in new[] { "mod.json", "description.json", "modinfo.json" })
            {
                string cand = Path.Combine(dir, mf);
                if (File.Exists(cand)) { manifestPath = cand; break; }
            }

            ModManifest? manifest = null;
            if (manifestPath != null)
            {
                try
                {
                    string json = File.ReadAllText(manifestPath);
                    manifest = JsonSerializer.Deserialize(json, ModManifestJsonContext.Default.ModManifest);
                }
                catch (Exception ex)
                {
                    list.Add(new ModEntry
                    {
                        Id = folderName,
                        Title = folderName,
                        Directory = dir,
                        IsPackage = true,
                        Status = "error",
                        Detail = $"invalid {Path.GetFileName(manifestPath)}: {ex.Message}",
                    });
                    continue;
                }
            }

            string entryFile = !string.IsNullOrWhiteSpace(manifest?.Entry) ? manifest!.Entry! : "init.lua";
            string entryPath = Path.Combine(dir, entryFile);
            if (!File.Exists(entryPath))
            {
                // Not a Lua mod folder (e.g. pure GON/asset folder) — skip silently if no mod.json
                if (manifestPath != null)
                {
                    list.Add(new ModEntry
                    {
                        Id = manifest?.Id ?? folderName,
                        Title = manifest?.Title ?? manifest?.Name ?? folderName,
                        Directory = dir,
                        EntryPath = entryPath,
                        IsPackage = true,
                        Status = "skipped",
                        Detail = $"entry script not found: {entryFile}",
                    });
                }
                continue;
            }

            string id = !string.IsNullOrWhiteSpace(manifest?.Id) ? manifest!.Id! : folderName;
            if (!seenIds.Add(id))
            {
                ModTheMewCore.Log($"[ModLoader] WARNING: duplicate mod id '{id}' in {dir}, skipping");
                continue;
            }

            var deps = new List<string>();
            if (manifest?.Dependencies != null) deps.AddRange(manifest.Dependencies);
            if (manifest?.Requirements != null)
                foreach (var r in manifest.Requirements)
                    if (!deps.Contains(r)) deps.Add(r);

            var loadAfter = new List<string>();
            if (manifest?.LoadAfter != null) loadAfter.AddRange(manifest.LoadAfter);

            bool enabled = manifest?.Enabled ?? true;
            list.Add(new ModEntry
            {
                Id = id,
                Title = manifest?.Title ?? manifest?.Name ?? id,
                Version = manifest?.Version ?? "0.1.0",
                Author = manifest?.Author ?? "Unknown",
                Description = manifest?.Description ?? "",
                Directory = dir,
                EntryPath = entryPath,
                IsPackage = true,
                Enabled = enabled,
                Dependencies = deps,
                LoadAfter = loadAfter,
                Status = enabled ? "pending" : "disabled",
                Detail = enabled ? "" : "disabled in manifest",
            });
        }

        // 2. Legacy loose scripts (lua_mods/*.lua) — loaded after packaged mods
        string[] files = Directory.GetFiles(scriptsDir, "*.lua");
        Array.Sort(files, StringComparer.OrdinalIgnoreCase);
        foreach (string file in files)
        {
            string id = Path.GetFileNameWithoutExtension(file);
            if (!seenIds.Add(id)) id = id + "_script";
            list.Add(new ModEntry
            {
                Id = id,
                Title = Path.GetFileName(file),
                Version = "loose",
                Author = "Local",
                Directory = scriptsDir,
                EntryPath = file,
                IsPackage = false,
                Enabled = true,
                Status = "pending",
            });
        }

        return list;
    }

    private static List<ModEntry> ResolveOrder(List<ModEntry> entries)
    {
        var byId = new Dictionary<string, ModEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in entries) byId[e.Id] = e;

        // First validate hard dependencies (recursively propagate missing/disabled deps)
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (var e in entries)
            {
                if (e.Status != "pending") continue;
                foreach (var dep in e.Dependencies)
                {
                    if (!byId.TryGetValue(dep, out var target))
                    {
                        e.Status = "skipped";
                        e.Detail = $"missing required dependency '{dep}'";
                        changed = true;
                        break;
                    }
                    if (target.Status != "pending")
                    {
                        e.Status = "skipped";
                        e.Detail = $"dependency '{dep}' unavailable ({target.Status})";
                        changed = true;
                        break;
                    }
                }
            }
        }

        // Topological sort (Kahn's algorithm) honoring Dependencies + soft LoadAfter
        var pending = new List<ModEntry>();
        var nonPending = new List<ModEntry>();
        foreach (var e in entries)
        {
            if (e.Status == "pending") pending.Add(e);
            else nonPending.Add(e);
        }

        var inDeg = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var dependents = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in pending)
        {
            inDeg[e.Id] = 0;
            dependents[e.Id] = new List<string>();
        }

        foreach (var e in pending)
        {
            var edges = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var d in e.Dependencies) edges.Add(d);
            foreach (var a in e.LoadAfter)
                if (inDeg.ContainsKey(a)) edges.Add(a);

            foreach (var pred in edges)
            {
                if (!inDeg.ContainsKey(pred)) continue;
                dependents[pred].Add(e.Id);
                inDeg[e.Id]++;
            }
        }

        // Preserve discovery order among ready nodes, always preferring packaged mods over loose scripts
        var ready = new List<ModEntry>();
        foreach (var e in pending)
            if (inDeg[e.Id] == 0) ready.Add(e);

        var sorted = new List<ModEntry>();
        while (ready.Count > 0)
        {
            int pickIdx = 0;
            for (int i = 0; i < ready.Count; i++)
            {
                if (ready[i].IsPackage) { pickIdx = i; break; }
            }
            var cur = ready[pickIdx];
            ready.RemoveAt(pickIdx);
            sorted.Add(cur);

            foreach (var depId in dependents[cur.Id])
            {
                inDeg[depId]--;
                if (inDeg[depId] == 0)
                    ready.Add(byId[depId]);
            }
        }

        // Any remaining pending nodes are in a dependency cycle
        foreach (var e in pending)
        {
            if (!sorted.Contains(e))
            {
                e.Status = "error";
                e.Detail = "circular dependency detected";
                nonPending.Add(e);
            }
        }

        sorted.AddRange(nonPending);
        return sorted;
    }

    private static void ExecuteMod(Script lua, ModEntry entry)
    {
        CurrentLoadingModId = entry.Id;
        try
        {
            // Give each mod its own _ENV table with a permanent `mod` binding so
            // closures (hook callbacks, API functions) always see their own `mod`
            // even after loading finishes. Packaged mods stay isolated from accidental
            // global collisions while reading stdlib/`mew` via __index = _G; loose
            // scripts also forward writes to _G for interactive `lua` console helpers.
            var modEnv = new Table(lua);
            var mt = new Table(lua);
            mt["__index"] = lua.Globals;
            if (!entry.IsPackage)
                mt["__newindex"] = lua.Globals;
            modEnv.MetaTable = mt;

            var modCtx = CreateModContext(lua, entry, modEnv);
            modEnv["mod"] = modCtx;

            string code = File.ReadAllText(entry.EntryPath);
            string chunkName = entry.IsPackage
                ? $"{entry.Id}/{Path.GetFileName(entry.EntryPath)}"
                : Path.GetFileName(entry.EntryPath);

            lua.DoString(code, modEnv, chunkName);
            entry.Status = "loaded";
            entry.Detail = chunkName;
            ModTheMewCore.Log($"[ModLoader] Loaded: {entry.Id} v{entry.Version} ({chunkName})");
        }
        catch (ScriptRuntimeException ex)
        {
            entry.Status = "error";
            entry.Detail = ex.DecoratedMessage;
            UiAutomation.RecordLuaError(entry.Id, ex.DecoratedMessage);
            ModTheMewCore.Log($"[ModLoader] ERROR in {entry.Id}: {ex.DecoratedMessage}");
        }
        catch (SyntaxErrorException ex)
        {
            entry.Status = "error";
            entry.Detail = ex.DecoratedMessage;
            UiAutomation.RecordLuaError(entry.Id, ex.DecoratedMessage);
            ModTheMewCore.Log($"[ModLoader] SYNTAX ERROR in {entry.Id}: {ex.DecoratedMessage}");
        }
        catch (Exception ex)
        {
            entry.Status = "error";
            entry.Detail = ex.Message;
            ModTheMewCore.Log($"[ModLoader] LOAD ERROR {entry.Id}: {ex.Message}");
        }
        finally
        {
            CurrentLoadingModId = "core";
        }
    }

    private static Table CreateModContext(Script lua, ModEntry entry, Table modEnv)
    {
        var ctx = new Table(lua);
        ctx["id"] = entry.Id;
        ctx["title"] = entry.Title;
        ctx["version"] = entry.Version;
        ctx["author"] = entry.Author;
        ctx["dir"] = entry.Directory;

        ctx["log"] = (Action<string>)(msg =>
            ModTheMewCore.Log($"[Mod:{entry.Id}] {msg}"));

        // Local module loader: mod.include("helpers.lua") loads relative to mod.dir
        ctx["include"] = (Func<string, DynValue>)(relPath =>
        {
            string full = Path.GetFullPath(Path.Combine(entry.Directory, relPath));
            if (!full.EndsWith(".lua", StringComparison.OrdinalIgnoreCase) && !File.Exists(full))
                full += ".lua";
            string root = Path.GetFullPath(entry.Directory);
            if (!root.EndsWith(Path.DirectorySeparatorChar))
                root += Path.DirectorySeparatorChar;
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new ScriptRuntimeException($"mod.include path escapes mod directory: {relPath}");
            if (!File.Exists(full))
                throw new ScriptRuntimeException($"mod.include file not found: {relPath}");

            string prev = CurrentLoadingModId;
            CurrentLoadingModId = entry.Id;
            try
            {
                return lua.DoString(File.ReadAllText(full), modEnv, $"{entry.Id}/{relPath}");
            }
            finally
            {
                CurrentLoadingModId = prev;
            }
        });

        // Convenience scoped hook helpers (auto-tag owner mod id; priority optional)
        ctx["prefix"] = CallbackFunction.FromDelegate(lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            string ev = args[0].CastToString();
            Closure fn = args[1].Function;
            int pri = args.Count >= 3 && args[2].Type == DataType.Number ? (int)args[2].Number : EventBus.DefaultPriority;
            return DynValue.NewNumber(EventBus.Subscribe(ev, "prefix", fn, pri, entry.Id));
        });
        ctx["postfix"] = CallbackFunction.FromDelegate(lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            string ev = args[0].CastToString();
            Closure fn = args[1].Function;
            int pri = args.Count >= 3 && args[2].Type == DataType.Number ? (int)args[2].Number : EventBus.DefaultPriority;
            return DynValue.NewNumber(EventBus.Subscribe(ev, "postfix", fn, pri, entry.Id));
        });
        ctx["registerApi"] = (Func<string, Table, bool>)((name, tbl) =>
            RegisterApi(name, tbl, entry.Id));

        // Persistent per-mod config (`lua_mods/<id>/config.json`) & save-isolated storage (`mod_storage/<id>.json`)
        string storageId = ToSafeStorageModId(entry.Id);
        string? configModDir = entry.IsPackage ? entry.Directory : null;
        ctx["config"] = ModStorage.CreateLuaConfigTable(lua, storageId, configModDir);
        ctx["storage"] = ModStorage.CreateLuaStorageTable(lua, storageId);

        return ctx;
    }

    private static string ToSafeStorageModId(string rawId)
    {
        if (ModStorage.IsValidModId(rawId))
            return rawId;

        if (string.IsNullOrWhiteSpace(rawId))
            return "loose_script";

        var sb = new System.Text.StringBuilder(Math.Min(rawId.Length, 64));
        for (int i = 0; i < rawId.Length && sb.Length < 64; i++)
        {
            char c = rawId[i];
            bool ok = (c >= 'a' && c <= 'z') ||
                      (c >= 'A' && c <= 'Z') ||
                      (c >= '0' && c <= '9') ||
                      c == '_' || c == '-';
            sb.Append(ok ? c : '_');
        }
        string cleaned = sb.ToString().Trim('.', ' ');
        return ModStorage.IsValidModId(cleaned) ? cleaned : "loose_script";
    }
}
