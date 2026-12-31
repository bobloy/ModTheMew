using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace ModTheMew;

/// <summary>
/// Binary / JSON core service dispatcher exposed to native plugins via ABI v3
/// `MTM_CallCoreService(serviceUtf8, reqPtr, reqLen, outBuf, outCap, outLen)`.
///
/// Supported operations:
///   core.ping                  — version, API version, uptime, active scene, v1.2 flags, optional echo
///   core.status                — runtime status snapshot incl. isV12OrNewer, sceneCreateMainMenuTakesEntity, typeIds
///   core.resolver              — RTTI Component TypeIDs, v1.2 ABI flags, and optional on-demand type/target lookup
///   catdb.listRetired          — VS-eligible retired cats from local SQLite save
///   catdb.getBlob              — raw or JSON/base64/hex LZ4-decompressed v19 CatData blob
///   catspawner.findAbility     — resolve live `Ability*` on a `Character*` by GON name
///   catspawner.findActiveWorld — locate active `TurnControl*`, `World*/Scene*`, board dims
///   catspawner.spawnFromBlob   — spawn a session-cloned cat on the game main thread
///   classreg.getDigest         — deterministic `ClassRegistry` contentHash + custom class list
///   combat.getBoardSnapshot    — full live combatant board snapshot (pure core memory read)
///   combat.readAbilityName     — read GON ability name from live `Ability*`
///   hud.showToast              — display non-blocking HUD/banner toast notification
///   hud.appendLog              — append a line to the Win32 F8 HUD log
///   cat.getVoice               — read live CatData voice ID &amp; pitch by catId
///   cat.setVoice               — mutate live CatData voice ID &amp; optional pitch by catId
///   swf.status                 — native Flash/SWF player UI engine status &amp; active panels
///   swf.loadSwf                — register &amp; load a custom `.swf` asset via `ApplicationBase::load_swf`
///   swf.showConfirm            — open Mewgenics's native `YesNoPrompt` SWF confirmation modal
/// </summary>
public static unsafe class CoreServiceDispatcher
{
    public const int MTM_OK                 =  0;
    public const int MTM_ERR_INVALID_ARG    = -1;
    public const int MTM_ERR_TABLE_FULL     = -3;
    public const int MTM_ERR_NOT_FOUND      = -7;
    public const int MTM_ERR_CORE_NOT_READY = -8;

    public static readonly string[] SupportedServices =
    {
        "core.ping",
        "core.status",
        "core.resolver",
        "catdb.listRetired",
        "catdb.getBlob",
        "catspawner.findAbility",
        "catspawner.findActiveWorld",
        "catspawner.spawnFromBlob",
        "classreg.getDigest",
        "combat.getBoardSnapshot",
        "combat.readAbilityName",
        "hud.showToast",
        "hud.appendLog",
        "cat.getVoice",
        "cat.setVoice",
        "swf.status",
        "swf.loadSwf",
        "swf.showConfirm",
    };

    /// <summary>Native ABI v3 entry point invoked by `CoreBridge.CallCoreService`.</summary>
    public static int CallNative(byte* serviceUtf8, void* reqPtr, int reqLen, void* outBuf, int outCap, int* outLen)
    {
        if (outLen != null) *outLen = 0;
        if (serviceUtf8 == null) return MTM_ERR_INVALID_ARG;
        if (reqLen < 0 || (reqLen > 0 && reqPtr == null)) return MTM_ERR_INVALID_ARG;
        if (outCap < 0 || (outCap > 0 && outBuf == null)) return MTM_ERR_INVALID_ARG;

        string? service = Marshal.PtrToStringUTF8((nint)serviceUtf8);
        if (string.IsNullOrWhiteSpace(service))
            return MTM_ERR_INVALID_ARG;

        ReadOnlySpan<byte> reqSpan = (reqPtr != null && reqLen > 0)
            ? new ReadOnlySpan<byte>(reqPtr, reqLen)
            : ReadOnlySpan<byte>.Empty;

        Span<byte> outSpan = (outBuf != null && outCap > 0)
            ? new Span<byte>(outBuf, outCap)
            : Span<byte>.Empty;

        int rc = Call(service.Trim(), reqSpan, outSpan, out int written);
        if (outLen != null) *outLen = written;
        return rc;
    }

    /// <summary>Managed service invocation supporting both raw binary and UTF-8 JSON payloads.</summary>
    public static int Call(string serviceName, ReadOnlySpan<byte> reqBytes, Span<byte> outBuf, out int outLen)
    {
        outLen = 0;
        if (string.IsNullOrWhiteSpace(serviceName))
            return MTM_ERR_INVALID_ARG;

        try
        {
            return serviceName switch
            {
                "core.ping"                  => HandlePing(reqBytes, outBuf, out outLen),
                "core.status"                => HandleCoreStatus(outBuf, out outLen),
                "core.resolver"              => HandleCoreResolver(reqBytes, outBuf, out outLen),
                "catdb.listRetired"          => HandleCatDbListRetired(outBuf, out outLen),
                "catdb.getBlob"              => HandleCatDbGetBlob(reqBytes, outBuf, out outLen),
                "catspawner.findAbility"     => HandleFindAbility(reqBytes, outBuf, out outLen),
                "catspawner.findActiveWorld" => HandleFindActiveWorld(reqBytes, outBuf, out outLen),
                "catspawner.spawnFromBlob"   => HandleSpawnFromBlob(reqBytes, outBuf, out outLen),
                "classreg.getDigest"         => HandleClassRegGetDigest(reqBytes, outBuf, out outLen),
                "combat.getBoardSnapshot"    => HandleCombatGetBoardSnapshot(reqBytes, outBuf, out outLen),
                "combat.readAbilityName"     => HandleCombatReadAbilityName(reqBytes, outBuf, out outLen),
                "hud.showToast"              => HandleHudShowToast(reqBytes, outBuf, out outLen),
                "hud.appendLog"              => HandleHudAppendLog(reqBytes, outBuf, out outLen),
                "cat.getVoice"               => HandleCatGetVoice(reqBytes, outBuf, out outLen),
                "cat.setVoice"               => HandleCatSetVoice(reqBytes, outBuf, out outLen),
                "swf.status"                 => HandleSwfStatus(outBuf, out outLen),
                "swf.loadSwf"                => HandleSwfLoadSwf(reqBytes, outBuf, out outLen),
                "swf.showConfirm"            => HandleSwfShowConfirm(reqBytes, outBuf, out outLen),
                _                            => MTM_ERR_NOT_FOUND,
            };
        }
        catch (Exception ex)
        {
            ModTheMewCore.Log($"[CoreService] '{serviceName}' error: {ex.Message}");
            WriteJsonResponse(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["ok"] = false,
                ["error"] = ex.Message,
            }, outBuf, out outLen);
            return MTM_ERR_INVALID_ARG;
        }
    }

    // ── 1. core.ping ─────────────────────────────────────────────────

    private static int HandlePing(ReadOnlySpan<byte> reqBytes, Span<byte> outBuf, out int outLen)
    {
        string echo = "";
        if (TryParseOptionalJsonObject(reqBytes, out var reqObj))
        {
            echo = GetString(reqObj, "echo", "");
        }
        else if (!reqBytes.IsEmpty)
        {
            echo = DecodeTrimmedUtf8(reqBytes);
        }

        var resp = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["ok"] = true,
            ["service"] = "core.ping",
            ["version"] = ModTheMewCore.Version,
            ["apiVersion"] = CoreBridge.ApiVersion,
            ["uptimeMs"] = ModSdkExtensions.ElapsedMs,
            ["activeScene"] = CoreThread.ActiveScene,
            ["hasMainThreadTick"] = CoreThread.HasMainThreadTick,
            ["isV12OrNewer"] = GameResolver.IsV12OrNewer,
            ["sceneCreateMainMenuTakesEntity"] = GameResolver.SceneCreateMainMenuTakesEntity,
        };
        if (!string.IsNullOrEmpty(echo))
            resp["echo"] = echo;

        return WriteJsonResponse(resp, outBuf, out outLen);
    }

    // ── 1b. core.status ──────────────────────────────────────────────

    private static int HandleCoreStatus(Span<byte> outBuf, out int outLen)
    {
        int resolvedCount = 0;
        int totalCount = GameResolver.Resolved.Count;
        foreach (var kv in GameResolver.Resolved)
            if (kv.Value.Ok) resolvedCount++;

        var resp = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["ok"] = true,
            ["service"] = "core.status",
            ["version"] = ModTheMewCore.Version,
            ["apiVersion"] = CoreBridge.ApiVersion,
            ["uptimeMs"] = ModSdkExtensions.ElapsedMs,
            ["activeScene"] = CoreThread.ActiveScene,
            ["hasMainThreadTick"] = CoreThread.HasMainThreadTick,
            ["isV12OrNewer"] = GameResolver.IsV12OrNewer,
            ["sceneCreateMainMenuTakesEntity"] = GameResolver.SceneCreateMainMenuTakesEntity,
            ["resolverResolved"] = resolvedCount,
            ["resolverTotal"] = totalCount,
            ["typeIds"] = BuildTypeIdsJsonMap(),
        };
        return WriteJsonResponse(resp, outBuf, out outLen);
    }

    // ── 1c. core.resolver ────────────────────────────────────────────

    private static int HandleCoreResolver(ReadOnlySpan<byte> reqBytes, Span<byte> outBuf, out int outLen)
    {
        string typeQuery = "";
        string targetQuery = "";
        bool includeTargets = false;

        if (TryParseOptionalJsonObject(reqBytes, out var reqObj))
        {
            typeQuery = GetString(reqObj, "typeName",
                GetString(reqObj, "className", GetString(reqObj, "rttiName", ""))).Trim();
            targetQuery = GetString(reqObj, "target",
                GetString(reqObj, "key", GetString(reqObj, "name", ""))).Trim();
            includeTargets = GetBool(reqObj, "includeTargets", false);
        }

        int resolvedCount = 0;
        int totalCount = GameResolver.Resolved.Count;
        foreach (var kv in GameResolver.Resolved)
            if (kv.Value.Ok) resolvedCount++;

        var resp = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["ok"] = true,
            ["service"] = "core.resolver",
            ["isV12OrNewer"] = GameResolver.IsV12OrNewer,
            ["sceneCreateMainMenuTakesEntity"] = GameResolver.SceneCreateMainMenuTakesEntity,
            ["resolved"] = resolvedCount,
            ["total"] = totalCount,
        };

        if (!string.IsNullOrEmpty(typeQuery))
        {
            bool found = GameResolver.TryGetComponentTypeId(typeQuery, out int tid, out string normRtti);
            resp["queryTypeName"] = typeQuery;
            resp["found"] = found;
            resp["typeId"] = found ? tid : -1;
            resp["rttiName"] = normRtti;
        }

        if (!string.IsNullOrEmpty(targetQuery))
        {
            var fn = GameResolver.Get(targetQuery);
            resp["queryTarget"] = targetQuery;
            resp["targetOk"] = fn != null && fn.Ok;
            resp["targetKey"] = fn?.Key ?? "";
            resp["targetRva"] = fn != null && fn.Ok ? $"0x{fn.Rva:X}" : "0x0";
            resp["targetAddr"] = fn != null && fn.Ok ? (long)fn.Addr : 0L;
            resp["targetMethod"] = fn?.Method ?? "";
            resp["targetDetail"] = fn?.Detail ?? "";
        }

        resp["typeIds"] = BuildTypeIdsJsonMap();

        if (includeTargets)
        {
            var targets = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var kv in GameResolver.Resolved)
            {
                var fn = kv.Value;
                targets[kv.Key] = new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["ok"] = fn.Ok,
                    ["method"] = fn.Method,
                    ["rva"] = $"0x{fn.Rva:X}",
                    ["detail"] = fn.Detail,
                };
            }
            resp["targets"] = targets;
        }

        return WriteJsonResponse(resp, outBuf, out outLen);
    }

    private static Dictionary<string, object?> BuildTypeIdsJsonMap()
    {
        var snap = GameResolver.GetCachedTypeIdsSnapshot();
        var map = new Dictionary<string, object?>(snap.Count, StringComparer.Ordinal);
        foreach (var kv in snap)
            map[kv.Key] = kv.Value;
        return map;
    }

    // ── 2. catdb.listRetired ─────────────────────────────────────────

    private static int HandleCatDbListRetired(Span<byte> outBuf, out int outLen)
    {
        var retired = CatDatabase.ReadRetiredCats();
        var catsList = new List<object?>(retired.Count);

        for (int i = 0; i < retired.Count; i++)
        {
            var c = retired[i];
            int hp = c.CampaignHp > 0 ? c.CampaignHp : Math.Max(1, c.TotalStats[2] * 4);
            var stats = new List<object?>(7);
            for (int s = 0; s < 7; s++) stats.Add(c.TotalStats[s]);

            catsList.Add(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["id"] = c.Id,
                ["name"] = c.Name,
                ["collar"] = c.Collar,
                ["level"] = c.Level,
                ["sex"] = c.Sex,
                ["hp"] = hp,
                ["flags"] = c.Flags,
                ["stats"] = stats,
                ["blobSize"] = c.BlobSize,
            });
        }

        var resp = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["ok"] = true,
            ["count"] = catsList.Count,
            ["cats"] = catsList,
        };
        return WriteJsonResponse(resp, outBuf, out outLen);
    }

    // ── 3. catdb.getBlob ─────────────────────────────────────────────

    private static int HandleCatDbGetBlob(ReadOnlySpan<byte> reqBytes, Span<byte> outBuf, out int outLen)
    {
        outLen = 0;
        if (reqBytes.IsEmpty)
            return MTM_ERR_INVALID_ARG;

        int catId = 0;
        string format = "base64";
        bool rawMode = false;

        if (reqBytes.Length == 4 && reqBytes[0] != (byte)'{')
        {
            catId = BinaryPrimitives.ReadInt32LittleEndian(reqBytes);
            rawMode = true;
            format = "raw";
        }
        else if (TryParseOptionalJsonObject(reqBytes, out var reqObj))
        {
            catId = GetInt(reqObj, "catId", GetInt(reqObj, "id", 0));
            format = GetString(reqObj, "format", "base64").Trim().ToLowerInvariant();
            if (GetBool(reqObj, "raw", false) || format == "raw")
                rawMode = true;
        }
        else
        {
            string s = DecodeTrimmedUtf8(reqBytes);
            if (!int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out catId))
                return MTM_ERR_INVALID_ARG;
        }

        if (catId <= 0)
            return MTM_ERR_INVALID_ARG;

        byte[]? raw = CatDatabase.ReadCatRawBlob(catId, out string catName);
        if (raw == null || raw.Length == 0)
            return MTM_ERR_NOT_FOUND;

        if (rawMode)
            return WriteRawBytes(raw, outBuf, out outLen);

        var resp = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["ok"] = true,
            ["catId"] = catId,
            ["name"] = catName,
            ["size"] = raw.Length,
        };
        if (format == "hex")
            resp["blobHex"] = Convert.ToHexString(raw);
        else
            resp["blobBase64"] = Convert.ToBase64String(raw);

        return WriteJsonResponse(resp, outBuf, out outLen);
    }

    // ── 4. catspawner.findAbility ────────────────────────────────────

    private static int HandleFindAbility(ReadOnlySpan<byte> reqBytes, Span<byte> outBuf, out int outLen)
    {
        outLen = 0;
        if (!TryParseOptionalJsonObject(reqBytes, out var reqObj))
            return MTM_ERR_INVALID_ARG;

        nint charPtr = GetPtr(reqObj, "charPtr", GetPtr(reqObj, "charAddr", 0));
        string abilityName = GetString(reqObj, "abilityName",
            GetString(reqObj, "gonName", GetString(reqObj, "name", "")));
        bool includeTemp = GetBool(reqObj, "includeTemporary", true);

        if (string.IsNullOrWhiteSpace(abilityName))
            return MTM_ERR_INVALID_ARG;

        nint found = charPtr != 0 ? CatSpawner.FindAbilityByName(charPtr, abilityName.Trim(), includeTemp) : 0;
        var resp = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["ok"] = true,
            ["found"] = found != 0,
            ["abilityPtr"] = $"0x{found:X}",
            ["abilityAddr"] = (long)found,
            ["abilityName"] = found != 0 ? CoreCombatUtil.ReadAbilityGonName(found) : "",
        };
        return WriteJsonResponse(resp, outBuf, out outLen);
    }

    // ── 5. catspawner.findActiveWorld ────────────────────────────────

    private static int HandleFindActiveWorld(ReadOnlySpan<byte> reqBytes, Span<byte> outBuf, out int outLen)
    {
        nint explicitTc = 0;
        nint explicitWorld = 0;
        if (TryParseOptionalJsonObject(reqBytes, out var reqObj))
        {
            explicitTc = GetPtr(reqObj, "turnControlPtr", GetPtr(reqObj, "turnControlAddr", 0));
            explicitWorld = GetPtr(reqObj, "worldPtr", GetPtr(reqObj, "worldAddr", 0));
        }

        nint tc = CombatHooks.ResolveActiveTurnControl(explicitTc, explicitWorld);
        nint world = explicitWorld != 0 ? explicitWorld : CatSpawner.FindActiveWorld(tc);
        CatSpawner.TryGetBoardSize(out int w, out int h);

        var resp = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["ok"] = true,
            ["turnControlPtr"] = $"0x{tc:X}",
            ["turnControlAddr"] = (long)tc,
            ["worldPtr"] = $"0x{world:X}",
            ["worldAddr"] = (long)world,
            ["boardWidth"] = w,
            ["boardHeight"] = h,
        };
        return WriteJsonResponse(resp, outBuf, out outLen);
    }

    // ── 6. catspawner.spawnFromBlob ──────────────────────────────────

    private static int HandleSpawnFromBlob(ReadOnlySpan<byte> reqBytes, Span<byte> outBuf, out int outLen)
    {
        outLen = 0;
        if (!TryParseOptionalJsonObject(reqBytes, out var reqObj))
            return MTM_ERR_INVALID_ARG;

        byte[]? rawBlob = null;
        string catName = GetString(reqObj, "catName", GetString(reqObj, "name", ""));
        int catId = GetInt(reqObj, "catId", 0);

        string b64 = GetString(reqObj, "blobBase64", "");
        string hex = GetString(reqObj, "blobHex", "");
        if (!string.IsNullOrWhiteSpace(b64))
        {
            rawBlob = Convert.FromBase64String(b64.Trim());
        }
        else if (!string.IsNullOrWhiteSpace(hex))
        {
            string h = hex.Trim();
            if (h.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) h = h.Substring(2);
            rawBlob = Convert.FromHexString(h);
        }
        else if (catId > 0)
        {
            rawBlob = CatDatabase.ReadCatRawBlob(catId, out string dbName);
            if (string.IsNullOrEmpty(catName)) catName = dbName;
        }

        if (rawBlob == null || rawBlob.Length < 16)
            return MTM_ERR_INVALID_ARG;

        int tileX = GetInt(reqObj, "tileX", 0);
        int tileY = GetInt(reqObj, "tileY", 0);
        int faction = GetInt(reqObj, "faction", 1);
        int faceX = GetInt(reqObj, "faceX", 1);
        int faceY = GetInt(reqObj, "faceY", 0);
        string defName = GetString(reqObj, "defName", "PlayerCat");
        nint explicitWorld = GetPtr(reqObj, "worldPtr", GetPtr(reqObj, "worldAddr", 0));
        nint explicitTc = GetPtr(reqObj, "turnControlPtr", GetPtr(reqObj, "turnControlAddr", 0));

        CatSpawner.SpawnResult? sr = null;
        if (!CoreThread.IsLikelyMainThread() && CoreThread.HasMainThreadTick)
        {
            bool ran = CoreThread.RunOnMainThreadSync(() =>
            {
                sr = CatSpawner.SpawnCatFromRawBlobOnMainThread(
                    rawBlob, catName, catId, tileX, tileY, faction, faceX, faceY, defName, explicitWorld, explicitTc);
            }, 4000);
            if (!ran)
                return MTM_ERR_CORE_NOT_READY;
        }
        else
        {
            sr = CatSpawner.SpawnCatFromRawBlobOnMainThread(
                rawBlob, catName, catId, tileX, tileY, faction, faceX, faceY, defName, explicitWorld, explicitTc);
        }

        sr ??= new CatSpawner.SpawnResult { Ok = false, Error = "Spawn failed" };
        var resp = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["ok"] = sr.Ok,
            ["charPtr"] = $"0x{sr.CharPtr:X}",
            ["charAddr"] = (long)sr.CharPtr,
            ["name"] = sr.Name,
            ["tileX"] = sr.TileX,
            ["tileY"] = sr.TileY,
            ["faction"] = sr.Faction,
            ["error"] = sr.Error,
        };
        int writeRc = WriteJsonResponse(resp, outBuf, out outLen);
        if (writeRc != MTM_OK) return writeRc;
        return sr.Ok ? MTM_OK : MTM_ERR_CORE_NOT_READY;
    }

    // ── 7. classreg.getDigest ────────────────────────────────────────

    private static int HandleClassRegGetDigest(ReadOnlySpan<byte> reqBytes, Span<byte> outBuf, out int outLen)
    {
        if (TryParseOptionalJsonObject(reqBytes, out var reqObj) && GetBool(reqObj, "rescan", false))
            ClassRegistry.ScanLiveSpawnDatabase();

        string[] custom = ClassRegistry.GetCustomClasses();
        var customList = new List<object?>(custom.Length);
        for (int i = 0; i < custom.Length; i++) customList.Add(custom[i]);

        var resp = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["ok"] = true,
            ["contentHash"] = ClassRegistry.ContentHash,
            ["isVanilla"] = ClassRegistry.IsVanillaOnly,
            ["policy"] = ClassRegistry.MissingClassPolicy,
            ["customCount"] = custom.Length,
            ["customClasses"] = customList,
        };
        return WriteJsonResponse(resp, outBuf, out outLen);
    }

    // ── 8. combat.getBoardSnapshot ───────────────────────────────────

    private static int HandleCombatGetBoardSnapshot(ReadOnlySpan<byte> reqBytes, Span<byte> outBuf, out int outLen)
    {
        bool includeStatic = false;
        if (TryParseOptionalJsonObject(reqBytes, out var reqObj))
            includeStatic = GetBool(reqObj, "includeStatic", false);

        CatSpawner.TryGetBoardSize(out int boardW, out int boardH);
        var ptrs = CombatHooks.GetOrderedFighterAddresses();
        var units = new List<object?>(ptrs.Count);

        for (int i = 0; i < ptrs.Count; i++)
        {
            nint ch = ptrs[i];
            var f = CombatHooks.ReadFighter(ch);
            if (f == null) continue;

            bool isStatic = ModTheMewCore.IsReadablePub(ch + CombatHooks.CHAR_IS_STATIC, 1)
                && *(byte*)(ch + CombatHooks.CHAR_IS_STATIC) != 0;
            if (!includeStatic && (f.Type == 4 || isStatic))
                continue;

            bool hasTile = CoreCombatUtil.TryGetTile(ch, out int tx, out int ty);
            CoreCombatUtil.TryGetFacing(ch, out int fx, out int fy);
            int faction = CoreCombatUtil.GetFaction(ch);

            units.Add(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["ptr"] = $"0x{ch:X}",
                ["addr"] = (long)ch,
                ["name"] = f.Name,
                ["hp"] = f.Hp,
                ["maxHp"] = f.MaxHp,
                ["shield"] = f.BarrierHp,
                ["lives"] = f.Lives,
                ["dead"] = f.IsDead,
                ["countAsDead"] = f.CountAsDead,
                ["possiblyReviving"] = f.PossiblyReviving,
                ["isPlayer"] = f.IsPlayerCat,
                ["isSummon"] = f.IsSummon,
                ["isElite"] = f.IsElite,
                ["isChampion"] = f.IsChampion,
                ["baseMove"] = f.BaseMove,
                ["initiative"] = f.Initiative,
                ["critChance"] = f.CritChance,
                ["type"] = f.Type,
                ["faction"] = faction,
                ["hasTile"] = hasTile,
                ["tileX"] = tx,
                ["tileY"] = ty,
                ["facingX"] = fx,
                ["facingY"] = fy,
                ["str"] = f.Str,
                ["dex"] = f.Dex,
                ["con"] = f.Con,
                ["int"] = f.Int,
                ["spd"] = f.Spd,
                ["cha"] = f.Cha,
                ["lck"] = f.Lck,
            });
        }

        nint activeTc = CombatHooks.ResolveActiveTurnControl();
        var resp = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["ok"] = true,
            ["turnControlPtr"] = $"0x{activeTc:X}",
            ["boardWidth"] = boardW,
            ["boardHeight"] = boardH,
            ["activeTurnTaker"] = CoreCombatUtil.ActiveTurnTaker,
            ["activeTurnCharPtr"] = $"0x{CoreCombatUtil.ActiveTurnCharPtr:X}",
            ["count"] = units.Count,
            ["units"] = units,
        };
        return WriteJsonResponse(resp, outBuf, out outLen);
    }

    // ── 9. combat.readAbilityName ────────────────────────────────────

    private static int HandleCombatReadAbilityName(ReadOnlySpan<byte> reqBytes, Span<byte> outBuf, out int outLen)
    {
        outLen = 0;
        nint abilPtr = 0;
        if (reqBytes.Length == 8 && reqBytes[0] != (byte)'{')
        {
            abilPtr = (nint)BinaryPrimitives.ReadInt64LittleEndian(reqBytes);
        }
        else if (TryParseOptionalJsonObject(reqBytes, out var reqObj))
        {
            abilPtr = GetPtr(reqObj, "abilityPtr", GetPtr(reqObj, "abilityAddr", GetPtr(reqObj, "ptr", 0)));
        }
        else if (!reqBytes.IsEmpty)
        {
            abilPtr = ParsePtrString(DecodeTrimmedUtf8(reqBytes));
        }

        string name = CoreCombatUtil.ReadAbilityGonName(abilPtr);
        var resp = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["ok"] = true,
            ["abilityPtr"] = $"0x{abilPtr:X}",
            ["name"] = name,
        };
        return WriteJsonResponse(resp, outBuf, out outLen);
    }

    // ── 10. hud.showToast ────────────────────────────────────────────

    private static int HandleHudShowToast(ReadOnlySpan<byte> reqBytes, Span<byte> outBuf, out int outLen)
    {
        string msg;
        int durationMs = 3500;
        int kind = 3;

        if (TryParseOptionalJsonObject(reqBytes, out var reqObj))
        {
            msg = GetString(reqObj, "message", GetString(reqObj, "text", ""));
            durationMs = GetInt(reqObj, "durationMs", 3500);
            kind = GetInt(reqObj, "kind", GetInt(reqObj, "highlightKind", 3));
        }
        else
        {
            msg = DecodeTrimmedUtf8(reqBytes);
        }

        ModSdkExtensions.ShowToast(msg, durationMs, kind);
        return WriteJsonResponse(new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["ok"] = true,
        }, outBuf, out outLen);
    }

    // ── 11. hud.appendLog ────────────────────────────────────────────

    private static int HandleHudAppendLog(ReadOnlySpan<byte> reqBytes, Span<byte> outBuf, out int outLen)
    {
        string line;
        bool logCore = false;

        if (TryParseOptionalJsonObject(reqBytes, out var reqObj))
        {
            line = GetString(reqObj, "line", GetString(reqObj, "message", GetString(reqObj, "text", "")));
            logCore = GetBool(reqObj, "logCore", false);
        }
        else
        {
            line = DecodeTrimmedUtf8(reqBytes);
        }

        if (!string.IsNullOrEmpty(line))
        {
            if (logCore) ModTheMewCore.Log(line);
            else HudBridge.AppendLog(line);
        }

        return WriteJsonResponse(new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["ok"] = true,
        }, outBuf, out outLen);
    }

    // ── 12. cat.getVoice ─────────────────────────────────────────────

    private static int HandleCatGetVoice(ReadOnlySpan<byte> reqBytes, Span<byte> outBuf, out int outLen)
    {
        outLen = 0;
        if (reqBytes.IsEmpty)
            return MTM_ERR_INVALID_ARG;

        long catId = 0;
        if (reqBytes.Length == 8 && reqBytes[0] != (byte)'{')
        {
            catId = BinaryPrimitives.ReadInt64LittleEndian(reqBytes);
        }
        else if (reqBytes.Length == 4 && reqBytes[0] != (byte)'{')
        {
            catId = BinaryPrimitives.ReadInt32LittleEndian(reqBytes);
        }
        else if (TryParseOptionalJsonObject(reqBytes, out var reqObj))
        {
            catId = GetLong(reqObj, "catId", GetLong(reqObj, "id", 0));
        }
        else
        {
            string s = DecodeTrimmedUtf8(reqBytes);
            if (!long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out catId))
                return MTM_ERR_INVALID_ARG;
        }

        if (catId <= 0)
            return MTM_ERR_INVALID_ARG;

        bool ok = LiveGameState.TryGetCatVoice(catId, out string name, out string voice, out double pitch, out string err);
        if (!ok)
        {
            int writeErrRc = WriteJsonResponse(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["ok"] = false,
                ["catId"] = catId,
                ["error"] = err,
            }, outBuf, out outLen);
            if (writeErrRc != MTM_OK) return writeErrRc;
            return LiveGameState.IsDirectorValid ? MTM_ERR_NOT_FOUND : MTM_ERR_CORE_NOT_READY;
        }

        return WriteJsonResponse(new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["ok"] = true,
            ["catId"] = catId,
            ["name"] = name,
            ["voice"] = voice,
            ["pitch"] = pitch,
        }, outBuf, out outLen);
    }

    // ── 13. cat.setVoice ─────────────────────────────────────────────

    private static int HandleCatSetVoice(ReadOnlySpan<byte> reqBytes, Span<byte> outBuf, out int outLen)
    {
        outLen = 0;
        if (!TryParseOptionalJsonObject(reqBytes, out var reqObj))
            return MTM_ERR_INVALID_ARG;

        long catId = GetLong(reqObj, "catId", GetLong(reqObj, "id", 0));
        string voice = GetString(reqObj, "voice", GetString(reqObj, "voiceName", ""));
        double? pitch = TryGetDouble(reqObj, "pitch", out double pVal)
            ? pVal
            : (TryGetDouble(reqObj, "voicePitch", out double vpVal) ? vpVal : null);

        if (catId <= 0 || (string.IsNullOrWhiteSpace(voice) && !pitch.HasValue))
            return MTM_ERR_INVALID_ARG;

        bool ok = LiveGameState.TrySetCatVoice(catId, voice, pitch, out string err);
        if (!ok)
        {
            int writeErrRc = WriteJsonResponse(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["ok"] = false,
                ["catId"] = catId,
                ["error"] = err,
            }, outBuf, out outLen);
            if (writeErrRc != MTM_OK) return writeErrRc;
            return LiveGameState.IsDirectorValid ? MTM_ERR_NOT_FOUND : MTM_ERR_CORE_NOT_READY;
        }

        LiveGameState.TryGetCatVoice(catId, out string name, out string curVoice, out double curPitch, out _);
        return WriteJsonResponse(new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["ok"] = true,
            ["catId"] = catId,
            ["name"] = name,
            ["voice"] = curVoice,
            ["pitch"] = curPitch,
        }, outBuf, out outLen);
    }

    // ── 14. swf.status ───────────────────────────────────────────────

    private static int HandleSwfStatus(Span<byte> outBuf, out int outLen)
    {
        var resp = NativeSwfUi.GetStatusSnapshot();
        resp["ok"] = true;
        return WriteJsonResponse(resp, outBuf, out outLen);
    }

    // ── 15. swf.loadSwf ──────────────────────────────────────────────

    private static int HandleSwfLoadSwf(ReadOnlySpan<byte> reqBytes, Span<byte> outBuf, out int outLen)
    {
        outLen = 0;
        string path;
        if (TryParseOptionalJsonObject(reqBytes, out var reqObj))
            path = GetString(reqObj, "path", GetString(reqObj, "swf", ""));
        else
            path = DecodeTrimmedUtf8(reqBytes);

        if (string.IsNullOrWhiteSpace(path))
            return MTM_ERR_INVALID_ARG;

        int id = NativeSwfUi.LoadSwf(path.Trim(), "native-plugin");
        return WriteJsonResponse(new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["ok"] = id > 0,
            ["id"] = id,
            ["path"] = path.Trim(),
        }, outBuf, out outLen);
    }

    // ── 16. swf.showConfirm ──────────────────────────────────────────

    private static int HandleSwfShowConfirm(ReadOnlySpan<byte> reqBytes, Span<byte> outBuf, out int outLen)
    {
        outLen = 0;
        string prompt;
        string? yesLbl = null;
        string? noLbl = null;
        if (TryParseOptionalJsonObject(reqBytes, out var reqObj))
        {
            prompt = GetString(reqObj, "prompt", GetString(reqObj, "text", GetString(reqObj, "message", "")));
            string y = GetString(reqObj, "yesLabel", "");
            string n = GetString(reqObj, "noLabel", "");
            if (!string.IsNullOrWhiteSpace(y)) yesLbl = y;
            if (!string.IsNullOrWhiteSpace(n)) noLbl = n;
        }
        else
        {
            prompt = DecodeTrimmedUtf8(reqBytes);
        }

        if (string.IsNullOrWhiteSpace(prompt))
            return MTM_ERR_INVALID_ARG;

        bool opened = NativeSwfUi.ShowConfirm(prompt, null, yesLbl, noLbl);
        return WriteJsonResponse(new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["ok"] = opened,
            ["available"] = NativeSwfUi.IsAvailable,
        }, outBuf, out outLen);
    }

    // ── Self-Test (Startup) ──────────────────────────────────────────

    public static bool SelfTest(out string error)
    {
        error = "";
        try
        {
            // 0. Verify ABI v3 C# struct sizes and field offsets match ModTheMewBoot.dll byte-for-byte
            if (!CoreBridge.VerifyAbiLayout(out error))
                return false;

            byte[] buf = new byte[4096];

            // 1. core.ping with JSON echo
            byte[] pingReq = Encoding.UTF8.GetBytes("{\"echo\":\"hello-v3\"}");
            int rc = Call("core.ping", pingReq, buf, out int len);
            if (rc != MTM_OK || len <= 0)
            {
                error = $"core.ping failed (rc={rc}, len={len})";
                return false;
            }
            var pingObj = ModStorage.ParseJsonObject(buf.AsSpan(0, len));
            if (pingObj.GetValueOrDefault("ok") is not true ||
                pingObj.GetValueOrDefault("echo") as string != "hello-v3" ||
                Convert.ToInt32(pingObj.GetValueOrDefault("apiVersion")) != CoreBridge.ApiVersion)
            {
                error = "core.ping response mismatch";
                return false;
            }

            // 2. Buffer-too-small check reports required length and MTM_ERR_TABLE_FULL (-3)
            byte[] tiny = new byte[2];
            int tinyRc = Call("core.ping", ReadOnlySpan<byte>.Empty, tiny, out int needed);
            if (tinyRc != MTM_ERR_TABLE_FULL || needed <= 2)
            {
                error = $"Buffer overflow check failed (rc={tinyRc}, needed={needed})";
                return false;
            }

            // 3. classreg.getDigest
            rc = Call("classreg.getDigest", ReadOnlySpan<byte>.Empty, buf, out len);
            if (rc != MTM_OK || len <= 0)
            {
                error = $"classreg.getDigest failed (rc={rc})";
                return false;
            }
            var digObj = ModStorage.ParseJsonObject(buf.AsSpan(0, len));
            if (digObj.GetValueOrDefault("ok") is not true || digObj.GetValueOrDefault("contentHash") is not string)
            {
                error = "classreg.getDigest missing contentHash";
                return false;
            }

            // 4. combat.getBoardSnapshot
            rc = Call("combat.getBoardSnapshot", ReadOnlySpan<byte>.Empty, buf, out len);
            if (rc != MTM_OK || len <= 0)
            {
                error = $"combat.getBoardSnapshot failed (rc={rc})";
                return false;
            }
            var snapObj = ModStorage.ParseJsonObject(buf.AsSpan(0, len));
            if (snapObj.GetValueOrDefault("ok") is not true || !snapObj.ContainsKey("units"))
            {
                error = "combat.getBoardSnapshot missing units";
                return false;
            }

            // 5. combat.readAbilityName (null pointer safe)
            rc = Call("combat.readAbilityName", Encoding.UTF8.GetBytes("{\"abilityPtr\":\"0x0\"}"), buf, out len);
            if (rc != MTM_OK || len <= 0)
            {
                error = $"combat.readAbilityName failed (rc={rc})";
                return false;
            }

            // 6. catspawner.findActiveWorld
            rc = Call("catspawner.findActiveWorld", ReadOnlySpan<byte>.Empty, buf, out len);
            if (rc != MTM_OK || len <= 0)
            {
                error = $"catspawner.findActiveWorld failed (rc={rc})";
                return false;
            }

            // 7. hud.appendLog
            rc = Call("hud.appendLog", Encoding.UTF8.GetBytes("{\"line\":\"\"}"), buf, out len);
            if (rc != MTM_OK)
            {
                error = $"hud.appendLog failed (rc={rc})";
                return false;
            }

            // 8. core.status, core.resolver, cat.getVoice, cat.setVoice & native SWF services (additive ABI v3 ops)
            if (SupportedServices.Length != 18)
            {
                error = $"Expected 18 supported services, got {SupportedServices.Length}";
                return false;
            }
            rc = Call("core.status", ReadOnlySpan<byte>.Empty, buf, out len);
            if (rc != MTM_OK || len <= 0)
            {
                error = $"core.status failed (rc={rc})";
                return false;
            }
            var statusObj = ModStorage.ParseJsonObject(buf.AsSpan(0, len));
            if (statusObj.GetValueOrDefault("ok") is not true ||
                statusObj.GetValueOrDefault("isV12OrNewer") is not bool ||
                statusObj.GetValueOrDefault("sceneCreateMainMenuTakesEntity") is not bool ||
                statusObj.GetValueOrDefault("typeIds") is not Dictionary<string, object?> statusTids ||
                !statusTids.ContainsKey("House"))
            {
                error = "core.status missing v1.2/RTTI fields";
                return false;
            }

            rc = Call("core.resolver", Encoding.UTF8.GetBytes("{\"typeName\":\"House\"}"), buf, out len);
            if (rc != MTM_OK || len <= 0)
            {
                error = $"core.resolver failed (rc={rc})";
                return false;
            }
            var resObj = ModStorage.ParseJsonObject(buf.AsSpan(0, len));
            if (resObj.GetValueOrDefault("ok") is not true ||
                resObj.GetValueOrDefault("found") is not true ||
                resObj.GetValueOrDefault("isV12OrNewer") is not bool ||
                resObj.GetValueOrDefault("sceneCreateMainMenuTakesEntity") is not bool ||
                resObj.GetValueOrDefault("typeIds") is not Dictionary<string, object?> resTids ||
                !resTids.ContainsKey("PlayerBrain"))
            {
                error = "core.resolver missing v1.2/RTTI fields";
                return false;
            }
            rc = Call("swf.status", ReadOnlySpan<byte>.Empty, buf, out len);
            if (rc != MTM_OK || len <= 0)
            {
                error = $"swf.status failed (rc={rc})";
                return false;
            }
            var swfObj = ModStorage.ParseJsonObject(buf.AsSpan(0, len));
            if (swfObj.GetValueOrDefault("ok") is not true || !swfObj.ContainsKey("available"))
            {
                error = "swf.status missing ok/available";
                return false;
            }
            if (Call("swf.loadSwf", ReadOnlySpan<byte>.Empty, buf, out _) != MTM_ERR_INVALID_ARG)
            {
                error = "swf.loadSwf did not reject empty path";
                return false;
            }
            if (Call("swf.showConfirm", ReadOnlySpan<byte>.Empty, buf, out _) != MTM_ERR_INVALID_ARG)
            {
                error = "swf.showConfirm did not reject empty prompt";
                return false;
            }
            if (Call("cat.getVoice", Encoding.UTF8.GetBytes("{}"), buf, out _) != MTM_ERR_INVALID_ARG)
            {
                error = "cat.getVoice did not reject missing catId";
                return false;
            }
            rc = Call("cat.getVoice", Encoding.UTF8.GetBytes("{\"catId\":999999}"), buf, out len);
            if ((rc != MTM_ERR_CORE_NOT_READY && rc != MTM_ERR_NOT_FOUND) || len <= 0)
            {
                error = $"cat.getVoice probe unexpected rc={rc}, len={len}";
                return false;
            }
            var gvObj = ModStorage.ParseJsonObject(buf.AsSpan(0, len));
            if (gvObj.GetValueOrDefault("ok") is not false || gvObj.GetValueOrDefault("error") is not string)
            {
                error = "cat.getVoice probe response missing ok=false/error";
                return false;
            }

            if (Call("cat.setVoice", Encoding.UTF8.GetBytes("{\"catId\":1}"), buf, out _) != MTM_ERR_INVALID_ARG)
            {
                error = "cat.setVoice did not reject missing voice/pitch";
                return false;
            }
            rc = Call("cat.setVoice", Encoding.UTF8.GetBytes("{\"catId\":999999,\"voice\":\"default\",\"pitch\":1.0}"), buf, out len);
            if ((rc != MTM_ERR_CORE_NOT_READY && rc != MTM_ERR_NOT_FOUND) || len <= 0)
            {
                error = $"cat.setVoice probe unexpected rc={rc}, len={len}";
                return false;
            }
            var svObj = ModStorage.ParseJsonObject(buf.AsSpan(0, len));
            if (svObj.GetValueOrDefault("ok") is not false || svObj.GetValueOrDefault("error") is not string)
            {
                error = "cat.setVoice probe response missing ok=false/error";
                return false;
            }

            // 9. Unknown op & invalid args
            if (Call("nonexistent.op", ReadOnlySpan<byte>.Empty, buf, out _) != MTM_ERR_NOT_FOUND)
            {
                error = "Unknown service did not return MTM_ERR_NOT_FOUND";
                return false;
            }
            if (Call("", ReadOnlySpan<byte>.Empty, buf, out _) != MTM_ERR_INVALID_ARG)
            {
                error = "Empty service name did not return MTM_ERR_INVALID_ARG";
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

    // ── Encoding & JSON Helpers ──────────────────────────────────────

    private static int WriteJsonResponse(Dictionary<string, object?> payload, Span<byte> outBuf, out int outLen)
    {
        byte[] utf8 = ModStorage.ToJsonBytes(payload, indented: false);
        outLen = utf8.Length;
        if (outBuf.Length < utf8.Length)
            return MTM_ERR_TABLE_FULL;

        utf8.AsSpan().CopyTo(outBuf);
        if (outBuf.Length > utf8.Length)
            outBuf[utf8.Length] = 0;
        return MTM_OK;
    }

    private static int WriteRawBytes(byte[] raw, Span<byte> outBuf, out int outLen)
    {
        outLen = raw.Length;
        if (outBuf.Length < raw.Length)
            return MTM_ERR_TABLE_FULL;

        raw.AsSpan().CopyTo(outBuf);
        return MTM_OK;
    }

    private static bool TryParseOptionalJsonObject(ReadOnlySpan<byte> reqBytes, out Dictionary<string, object?> dict)
    {
        dict = null!;
        if (reqBytes.IsEmpty) return false;
        ReadOnlySpan<byte> trimmed = TrimUtf8Span(reqBytes);
        if (trimmed.IsEmpty || trimmed[0] != (byte)'{')
            return false;
        try
        {
            dict = ModStorage.ParseJsonObject(trimmed);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static ReadOnlySpan<byte> TrimUtf8Span(ReadOnlySpan<byte> span)
    {
        int start = 0;
        int end = span.Length;
        while (start < end && (span[start] == (byte)' ' || span[start] == (byte)'\t' || span[start] == (byte)'\r' || span[start] == (byte)'\n' || span[start] == 0))
            start++;
        while (end > start && (span[end - 1] == (byte)' ' || span[end - 1] == (byte)'\t' || span[end - 1] == (byte)'\r' || span[end - 1] == (byte)'\n' || span[end - 1] == 0))
            end--;
        return span.Slice(start, end - start);
    }

    private static string DecodeTrimmedUtf8(ReadOnlySpan<byte> span)
    {
        ReadOnlySpan<byte> trimmed = TrimUtf8Span(span);
        return trimmed.IsEmpty ? "" : Encoding.UTF8.GetString(trimmed);
    }

    private static string GetString(Dictionary<string, object?> dict, string key, string fallback)
    {
        if (!dict.TryGetValue(key, out object? val) || val == null) return fallback;
        return val is string s ? s : Convert.ToString(val, CultureInfo.InvariantCulture) ?? fallback;
    }

    private static int GetInt(Dictionary<string, object?> dict, string key, int fallback)
    {
        if (!dict.TryGetValue(key, out object? val) || val == null) return fallback;
        return val switch
        {
            int i => i,
            long l => (int)l,
            double d => (int)d,
            string s when int.TryParse(s.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int p) => p,
            _ => fallback,
        };
    }

    private static long GetLong(Dictionary<string, object?> dict, string key, long fallback)
    {
        if (!dict.TryGetValue(key, out object? val) || val == null) return fallback;
        return val switch
        {
            long l => l,
            int i => i,
            double d => (long)d,
            string s when long.TryParse(s.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long p) => p,
            _ => fallback,
        };
    }

    private static bool TryGetDouble(Dictionary<string, object?> dict, string key, out double value)
    {
        value = 0;
        if (!dict.TryGetValue(key, out object? val) || val == null) return false;
        switch (val)
        {
            case double d:
                value = d;
                return true;
            case float f:
                value = f;
                return true;
            case int i:
                value = i;
                return true;
            case long l:
                value = l;
                return true;
            case string s when double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double p):
                value = p;
                return true;
            default:
                return false;
        }
    }

    private static bool GetBool(Dictionary<string, object?> dict, string key, bool fallback)
    {
        if (!dict.TryGetValue(key, out object? val) || val == null) return fallback;
        return val switch
        {
            bool b => b,
            int i => i != 0,
            long l => l != 0,
            string s when bool.TryParse(s.Trim(), out bool p) => p,
            _ => fallback,
        };
    }

    private static nint GetPtr(Dictionary<string, object?> dict, string key, nint fallback)
    {
        if (!dict.TryGetValue(key, out object? val) || val == null) return fallback;
        return val switch
        {
            long l => (nint)l,
            int i => (nint)i,
            ulong ul => (nint)ul,
            double d => (nint)(long)d,
            string s => ParsePtrString(s),
            _ => fallback,
        };
    }

    private static nint ParsePtrString(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return 0;
        string s = raw.Trim();
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
            long.TryParse(s.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out long hx))
            return (nint)hx;
        if (long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out long dec))
            return (nint)dec;
        return 0;
    }
}
