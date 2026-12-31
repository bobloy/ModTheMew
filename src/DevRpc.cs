using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace ModTheMew;

/// <summary>
/// Opt-in localhost-only Developer Automation RPC server (127.0.0.1:19429).
/// Enabled ONLY when environment variable `MODTHEMEW_DEV_RPC=1` is set.
///
/// Protocol: single UTF-8 line request -> single UTF-8 JSON line response.
/// Accepts either `VERB [jsonOrPositionalArg]` or a JSON envelope `{"cmd":"...","args":{...}}`:
///   PING | STATUS | OVERLAY_STATUS | OVERLAY_PANEL | BUTTONS | CLICK | EVAL | ERRORS | LOG | QUIT | SCRIPT_EDITOR
/// Supports ABI v3 pluggable prefix handlers (`RegisterHandler` / `UnregisterHandler`)
/// dispatched before built-in handlers (used by native plugins such as `ModTheMewMP.dll`).
/// </summary>
public static unsafe class DevRpc
{
    private sealed class NativeRpcHandler
    {
        public string Prefix = "";
        public nint CallbackPtr; // int (__cdecl *)(const char* cmd, const char* arg, char* outBuf, int outCap, void* userData)
        public nint UserData;
    }

    private static readonly object _handlerLock = new();
    private static readonly List<NativeRpcHandler> _nativeHandlers = new();

    private static TcpListener? _listener;
    private static volatile bool _running;
    private static int _port = 19429;

    public static bool IsRunning => _running;
    public static int Port => _port;

    /// <summary>
    /// Register an ABI v3 DevRpc prefix handler dispatched before built-in handlers.
    /// Returns `0` (`MTM_OK`) on success or `-1` (`MTM_ERR_INVALID_ARG`) on invalid arguments.
    /// </summary>
    public static int RegisterHandler(string prefix, nint callbackPtr, nint userData)
    {
        if (string.IsNullOrWhiteSpace(prefix) || callbackPtr == 0)
            return -1; // MTM_ERR_INVALID_ARG

        string norm = NormalizeVerb(prefix);
        if (string.IsNullOrEmpty(norm))
            return -1;

        lock (_handlerLock)
        {
            for (int i = 0; i < _nativeHandlers.Count; i++)
            {
                if (string.Equals(_nativeHandlers[i].Prefix, norm, StringComparison.Ordinal))
                {
                    _nativeHandlers[i].CallbackPtr = callbackPtr;
                    _nativeHandlers[i].UserData = userData;
                    return 0;
                }
            }

            _nativeHandlers.Add(new NativeRpcHandler
            {
                Prefix = norm,
                CallbackPtr = callbackPtr,
                UserData = userData,
            });
            // Longest prefix matches first
            _nativeHandlers.Sort((a, b) => b.Prefix.Length.CompareTo(a.Prefix.Length));
        }

        ModTheMewCore.Log($"[DevRpc] Registered native RPC handler for prefix '{norm}'");
        return 0; // MTM_OK
    }

    /// <summary>
    /// Unregister an ABI v3 DevRpc prefix handler.
    /// Returns `0` (`MTM_OK`), `-1` (`MTM_ERR_INVALID_ARG`), or `-7` (`MTM_ERR_NOT_FOUND`).
    /// </summary>
    public static int UnregisterHandler(string prefix)
    {
        if (string.IsNullOrWhiteSpace(prefix))
            return -1;

        string norm = NormalizeVerb(prefix);
        lock (_handlerLock)
        {
            for (int i = 0; i < _nativeHandlers.Count; i++)
            {
                if (string.Equals(_nativeHandlers[i].Prefix, norm, StringComparison.Ordinal))
                {
                    _nativeHandlers.RemoveAt(i);
                    return 0;
                }
            }
        }
        return -7; // MTM_ERR_NOT_FOUND
    }

    private static bool TryDispatchNativeHandlers(string verb, string effectiveArg, out string response)
    {
        response = "";
        NativeRpcHandler[]? snapshot = null;
        lock (_handlerLock)
        {
            if (_nativeHandlers.Count == 0) return false;
            List<NativeRpcHandler>? matches = null;
            for (int i = 0; i < _nativeHandlers.Count; i++)
            {
                var h = _nativeHandlers[i];
                if (verb.StartsWith(h.Prefix, StringComparison.Ordinal))
                {
                    matches ??= new List<NativeRpcHandler>();
                    matches.Add(h);
                }
            }
            if (matches != null) snapshot = matches.ToArray();
        }
        if (snapshot == null || snapshot.Length == 0) return false;

        byte[] cmdUtf8 = Encoding.UTF8.GetBytes(verb + "\0");
        byte[] argUtf8 = Encoding.UTF8.GetBytes((effectiveArg ?? "") + "\0");
        const int outCap = 65536;
        byte[] outBuf = new byte[outCap];

        fixed (byte* pCmd = cmdUtf8)
        fixed (byte* pArg = argUtf8)
        fixed (byte* pOut = outBuf)
        {
            for (int i = 0; i < snapshot.Length; i++)
            {
                pOut[0] = 0;
                try
                {
                    int rc = ((delegate* unmanaged[Cdecl]<byte*, byte*, byte*, int, nint, int>)snapshot[i].CallbackPtr)(
                        pCmd, pArg, pOut, outCap, snapshot[i].UserData);
                    if (rc >= 0)
                    {
                        int len = 0;
                        while (len < outCap && pOut[len] != 0) len++;
                        string text = len > 0 ? Encoding.UTF8.GetString(outBuf, 0, len).Replace("\r", "").Replace("\n", " ").Trim() : "";
                        response = string.IsNullOrEmpty(text) ? "{\"ok\":true}" : text;
                        return true;
                    }
                }
                catch (Exception ex)
                {
                    ModTheMewCore.Log($"[DevRpc] Native handler '{snapshot[i].Prefix}' error: {ex.Message}");
                }
            }
        }
        return false;
    }

    public static void StartIfEnabled()
    {
        string? flag = Environment.GetEnvironmentVariable("MODTHEMEW_DEV_RPC");
        if (string.IsNullOrEmpty(flag) || (flag != "1" && !flag.Equals("true", StringComparison.OrdinalIgnoreCase)))
            return;

        string? portStr = Environment.GetEnvironmentVariable("MODTHEMEW_DEV_RPC_PORT");
        if (!string.IsNullOrEmpty(portStr) && int.TryParse(portStr, out int p) && p > 0 && p < 65536)
            _port = p;

        try
        {
            _listener = new TcpListener(IPAddress.Loopback, _port);
            _listener.Start();
            _running = true;
            ModTheMewCore.Log($"[DevRpc] Localhost automation RPC listening on 127.0.0.1:{_port}");
            ThreadPool.QueueUserWorkItem(_ => AcceptLoop());
        }
        catch (Exception ex)
        {
            ModTheMewCore.Log($"[DevRpc] Failed to start on 127.0.0.1:{_port}: {ex.Message}");
        }
    }

    private static void AcceptLoop()
    {
        while (_running && _listener != null)
        {
            try
            {
                var client = _listener.AcceptTcpClient();
                ThreadPool.QueueUserWorkItem(_ => HandleClient(client));
            }
            catch
            {
                if (!_running) break;
            }
        }
    }

    private static void HandleClient(TcpClient client)
    {
        using (client)
        {
            try
            {
                client.ReceiveTimeout = 20000;
                client.SendTimeout = 20000;
                using var stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.UTF8, false, 4096, leaveOpen: true);
                using var writer = new StreamWriter(stream, new UTF8Encoding(false), 4096, leaveOpen: true) { NewLine = "\n", AutoFlush = true };

                string? line;
                while ((line = reader.ReadLine()) != null)
                {
                    string resp = Dispatch(line.Trim());
                    writer.WriteLine(resp);
                }
            }
            catch { }
        }
    }

    private static string Dispatch(string cmdLine)
    {
        if (string.IsNullOrEmpty(cmdLine))
            return "{\"ok\":false,\"error\":\"empty command\"}";

        JsonDocument? jsonDoc = null;
        JsonElement jsonPrimary = default;
        JsonElement jsonFallback = default;
        bool hasJson = false;
        string verb;
        string arg;

        try
        {
            if (cmdLine[0] == '{')
            {
                jsonDoc = JsonDocument.Parse(cmdLine);
                jsonFallback = jsonDoc.RootElement;
                if (jsonFallback.ValueKind != JsonValueKind.Object)
                    return "{\"ok\":false,\"error\":\"JSON request must be an object\"}";

                string cmdName = "";
                if (TryGetProp(jsonFallback, "cmd", out var pCmd) && pCmd.ValueKind == JsonValueKind.String)
                    cmdName = pCmd.GetString() ?? "";
                else if (TryGetProp(jsonFallback, "command", out var pCommand) && pCommand.ValueKind == JsonValueKind.String)
                    cmdName = pCommand.GetString() ?? "";
                else if (TryGetProp(jsonFallback, "method", out var pMethod) && pMethod.ValueKind == JsonValueKind.String)
                    cmdName = pMethod.GetString() ?? "";
                else if (TryGetProp(jsonFallback, "op", out var pOp) && pOp.ValueKind == JsonValueKind.String)
                    cmdName = pOp.GetString() ?? "";
                else if (TryGetProp(jsonFallback, "action", out var pAct) && pAct.ValueKind == JsonValueKind.String)
                    cmdName = pAct.GetString() ?? "";

                if (string.IsNullOrWhiteSpace(cmdName))
                    return "{\"ok\":false,\"error\":\"JSON request missing cmd\"}";

                verb = NormalizeVerb(cmdName);
                arg = "";
                hasJson = true;
                if ((TryGetProp(jsonFallback, "args", out var sub) || TryGetProp(jsonFallback, "params", out sub)) &&
                    sub.ValueKind == JsonValueKind.Object)
                {
                    jsonPrimary = sub;
                }
                else
                {
                    jsonPrimary = jsonFallback;
                }
            }
            else
            {
                int sp = cmdLine.IndexOf(' ');
                verb = NormalizeVerb(sp < 0 ? cmdLine : cmdLine.Substring(0, sp));
                arg = sp < 0 ? "" : cmdLine.Substring(sp + 1).Trim();

                if (!string.IsNullOrEmpty(arg) && arg[0] == '{' && !string.Equals(verb, "EVAL", StringComparison.Ordinal))
                {
                    jsonDoc = JsonDocument.Parse(arg);
                    jsonFallback = jsonDoc.RootElement;
                    if (jsonFallback.ValueKind == JsonValueKind.Object)
                    {
                        hasJson = true;
                        if ((TryGetProp(jsonFallback, "args", out var sub) || TryGetProp(jsonFallback, "params", out sub)) &&
                            sub.ValueKind == JsonValueKind.Object)
                        {
                            jsonPrimary = sub;
                        }
                        else
                        {
                            jsonPrimary = jsonFallback;
                        }
                    }
                }
            }

            string nativeArg = !string.IsNullOrEmpty(arg)
                ? arg
                : (hasJson ? jsonPrimary.GetRawText() : "");
            if (TryDispatchNativeHandlers(verb, nativeArg, out string nativeResp))
                return nativeResp;

            return verb switch
            {
                "PING"           => "{\"ok\":true,\"version\":\"0.11.0\"}",
                "STATUS"         => BuildStatusJson(),
                "OVERLAY_STATUS" => BuildOverlayStatusJson(),
                "OVERLAY_PANEL"  => HandleOverlayPanel(arg, hasJson, jsonPrimary, jsonFallback),
                "SWF_UI_STATUS"  => BuildSwfStatusJson(),
                "SWF_CONFIRM"    => HandleSwfConfirm(arg, hasJson, jsonPrimary, jsonFallback),
                "SWF_LOAD"       => HandleSwfLoad(arg, hasJson, jsonPrimary, jsonFallback),
                "BUTTONS"        => BuildButtonsJson(),
                "CLICK"          => HandleClick(arg, hasJson, jsonPrimary, jsonFallback),
                "EVAL"           => HandleEval(arg, hasJson, jsonPrimary, jsonFallback),
                "ERRORS"         => BuildErrorsJson(),
                "LOG"            => BuildLogJson(arg, hasJson, jsonPrimary, jsonFallback),
                "QUIT"           => HandleQuit(),
                "SCRIPT_EDITOR"  => HandleScriptEditor(arg, hasJson, jsonPrimary, jsonFallback),
                _                => $"{{\"ok\":false,\"error\":\"unknown verb: {Esc(verb)}\"}}",
            };
        }
        catch (Exception ex)
        {
            return $"{{\"ok\":false,\"error\":\"{Esc(ex.Message)}\"}}";
        }
        finally
        {
            jsonDoc?.Dispose();
        }
    }

    private static string NormalizeVerb(string raw)
        => raw.Trim().Replace('-', '_').ToUpperInvariant();

    private static string BuildStatusJson()
    {
        int resOk = 0, resTotal = GameResolver.Resolved.Count;
        foreach (var kv in GameResolver.Resolved) if (kv.Value.Ok) resOk++;

        int modsLoaded = 0;
        foreach (var m in ModRegistry.Mods) if (m.Status == "loaded") modsLoaded++;

        var counts = CoreCombatUtil.GetTurnCounts();
        int combatants = CombatHooks.GetCachedFighterCount();
        var buttons = UiAutomation.GetLiveButtons();

        return "{" +
            $"\"ok\":true,\"version\":\"0.11.0\"," +
            $"\"isV12OrNewer\":{(GameResolver.IsV12OrNewer ? "true" : "false")}," +
            $"\"sceneCreateMainMenuTakesEntity\":{(GameResolver.SceneCreateMainMenuTakesEntity ? "true" : "false")}," +
            $"\"contentHash\":\"{Esc(ClassRegistry.ContentHash)}\"," +
            $"\"customClassCount\":{ClassRegistry.GetCustomClasses().Length}," +
            $"\"resolverOk\":{resOk},\"resolverResolved\":{resOk},\"resolverTotal\":{resTotal}," +
            $"\"phase5Hooks\":{Phase5Hooks.InstalledCount}," +
            $"\"sdkHooks\":{ModSdkExtensions.InstalledCount}," +
            $"\"gonInjectorInstalled\":{(GonInjector.Installed ? "true" : "false")}," +
            $"\"mewUiAvailable\":{(MewUiBridge.IsAvailable ? "true" : "false")}," +
            $"\"nativePluginCount\":{CoreBridge.GetBootPluginCount()}," +
            $"\"nativeHookCount\":{CoreBridge.GetBootHookCount()}," +
            $"\"modsLoaded\":{modsLoaded},\"modsTotal\":{ModRegistry.Mods.Count}," +
            $"\"apis\":{ModRegistry.ApiOwners.Count}," +
            $"\"activeScene\":\"{Esc(CoreThread.ActiveScene)}\"," +
            $"\"activeTurn\":\"{Esc(CoreCombatUtil.ActiveTurnTaker)}\"," +
            $"\"combatants\":{combatants}," +
            $"\"turns\":{counts.begin},\"enqueued\":{counts.enqueue},\"canceled\":{counts.canceled}," +
            $"\"hudVisible\":{(HudBridge.IsVisible ? "true" : "false")}," +
            $"\"lobbyVisible\":{(HudBridge.IsLobbyVisible ? "true" : "false")}," +
            $"\"overlayAvailable\":{(HudBridge.OverlayAvailable ? "true" : "false")}," +
            $"\"swfUiAvailable\":{(NativeSwfUi.IsAvailable ? "true" : "false")}," +
            $"\"swfActivePanels\":{NativeSwfUi.ActivePanelCount}," +
            $"\"mainTick\":{(CoreThread.HasMainThreadTick ? "true" : "false")}," +
            $"\"buttonCount\":{buttons.Count}," +
            $"\"errorCount\":{UiAutomation.ErrorCount}" +
            "}";
    }

    private static string BuildOverlayStatusJson()
    {
        return "{" +
            "\"ok\":true," +
            $"\"overlayAvailable\":{(HudBridge.OverlayAvailable ? "true" : "false")}," +
            $"\"swfUiAvailable\":{(NativeSwfUi.IsAvailable ? "true" : "false")}," +
            $"\"swfSceneAlive\":{(NativeSwfUi.IsSceneAlive ? "true" : "false")}," +
            $"\"swfActivePanels\":{NativeSwfUi.ActivePanelCount}," +
            $"\"swfActiveToasts\":{NativeSwfUi.ActiveToastCount}," +
            $"\"swfLobbyVisible\":{(NativeSwfLobby.IsSwfVisible ? "true" : "false")}," +
            $"\"hudVisible\":{(HudBridge.IsVisible ? "true" : "false")}," +
            $"\"lobbyVisible\":{(HudBridge.IsLobbyVisible ? "true" : "false")}" +
            "}";
    }

    private static string BuildSwfStatusJson()
    {
        var snap = NativeSwfUi.GetStatusSnapshot();
        snap["ok"] = true;
        return ModStorage.ToJson(snap, indented: false);
    }

    private static string HandleSwfConfirm(string arg, bool hasJson, JsonElement primary, JsonElement fallback)
    {
        string prompt = hasJson
            ? GetJsonString(hasJson, primary, fallback, "prompt",
                GetJsonString(hasJson, primary, fallback, "text", ""))
            : arg;
        if (string.IsNullOrWhiteSpace(prompt))
            return "{\"ok\":false,\"error\":\"SWF_CONFIRM requires prompt text\"}";
        string? yesLbl = hasJson ? GetJsonString(hasJson, primary, fallback, "yesLabel", "") : null;
        string? noLbl = hasJson ? GetJsonString(hasJson, primary, fallback, "noLabel", "") : null;
        bool ok = NativeSwfUi.ShowConfirm(prompt, null,
            string.IsNullOrWhiteSpace(yesLbl) ? null : yesLbl,
            string.IsNullOrWhiteSpace(noLbl) ? null : noLbl);
        return $"{{\"ok\":{(ok ? "true" : "false")},\"available\":{(NativeSwfUi.IsAvailable ? "true" : "false")}}}";
    }

    private static string HandleSwfLoad(string arg, bool hasJson, JsonElement primary, JsonElement fallback)
    {
        string path = hasJson
            ? GetJsonString(hasJson, primary, fallback, "path",
                GetJsonString(hasJson, primary, fallback, "swf", ""))
            : arg;
        if (string.IsNullOrWhiteSpace(path))
            return "{\"ok\":false,\"error\":\"SWF_LOAD requires swf path\"}";
        int id = NativeSwfUi.LoadSwf(path.Trim(), "devrpc");
        return $"{{\"ok\":{(id > 0 ? "true" : "false")},\"id\":{id},\"path\":\"{Esc(path.Trim())}\"}}";
    }

    private static string HandleOverlayPanel(string arg, bool hasJson, JsonElement primary, JsonElement fallback)
    {
        if (!hasJson)
            return "{\"ok\":false,\"error\":\"OVERLAY_PANEL requires a JSON object with op\"}";

        string op = GetJsonString(hasJson, primary, fallback, "op",
            GetJsonString(hasJson, primary, fallback, "action", "")).Trim().ToLowerInvariant();
        string panelId = GetJsonNonEmptyString(hasJson, primary, fallback, "id",
            GetJsonNonEmptyString(hasJson, primary, fallback, "panelId", ""));

        switch (op)
        {
            case "upsert":
            {
                if (string.IsNullOrEmpty(panelId))
                    return "{\"ok\":false,\"error\":\"OVERLAY_PANEL upsert requires id\"}";
                string specJson = "";
                if (TryLookupJson(hasJson, primary, fallback, "spec", out var specEl) ||
                    TryLookupJson(hasJson, primary, fallback, "specJson", out specEl))
                {
                    specJson = specEl.ValueKind == JsonValueKind.String
                        ? (specEl.GetString() ?? "")
                        : specEl.GetRawText();
                }
                if (string.IsNullOrWhiteSpace(specJson))
                    return "{\"ok\":false,\"error\":\"OVERLAY_PANEL upsert requires spec object or JSON string\"}";
                bool ok = HudBridge.OverlayUpsertPanel(panelId, specJson);
                return $"{{\"ok\":{(ok ? "true" : "false")},\"op\":\"upsert\",\"id\":\"{Esc(panelId)}\",\"visible\":{(HudBridge.OverlayIsPanelVisible(panelId) ? "true" : "false")}}}";
            }
            case "show":
            {
                if (string.IsNullOrEmpty(panelId))
                    return "{\"ok\":false,\"error\":\"OVERLAY_PANEL show requires id\"}";
                bool ok = HudBridge.OverlaySetPanelVisible(panelId, true);
                return $"{{\"ok\":{(ok ? "true" : "false")},\"op\":\"show\",\"id\":\"{Esc(panelId)}\",\"visible\":{(HudBridge.OverlayIsPanelVisible(panelId) ? "true" : "false")}}}";
            }
            case "hide":
            {
                if (string.IsNullOrEmpty(panelId))
                    return "{\"ok\":false,\"error\":\"OVERLAY_PANEL hide requires id\"}";
                bool ok = HudBridge.OverlaySetPanelVisible(panelId, false);
                return $"{{\"ok\":{(ok ? "true" : "false")},\"op\":\"hide\",\"id\":\"{Esc(panelId)}\",\"visible\":{(HudBridge.OverlayIsPanelVisible(panelId) ? "true" : "false")}}}";
            }
            case "set_visible":
            case "setvisible":
            {
                if (string.IsNullOrEmpty(panelId))
                    return "{\"ok\":false,\"error\":\"OVERLAY_PANEL set_visible requires id\"}";
                bool vis = GetJsonBool(hasJson, primary, fallback, "visible", true);
                bool ok = HudBridge.OverlaySetPanelVisible(panelId, vis);
                return $"{{\"ok\":{(ok ? "true" : "false")},\"op\":\"set_visible\",\"id\":\"{Esc(panelId)}\",\"visible\":{(HudBridge.OverlayIsPanelVisible(panelId) ? "true" : "false")}}}";
            }
            case "visible":
            case "is_visible":
            case "isvisible":
            {
                if (string.IsNullOrEmpty(panelId))
                    return "{\"ok\":false,\"error\":\"OVERLAY_PANEL visible requires id\"}";
                if (op == "visible" && TryLookupJson(hasJson, primary, fallback, "visible", out _))
                {
                    bool vis = GetJsonBool(hasJson, primary, fallback, "visible", true);
                    bool ok = HudBridge.OverlaySetPanelVisible(panelId, vis);
                    return $"{{\"ok\":{(ok ? "true" : "false")},\"op\":\"visible\",\"id\":\"{Esc(panelId)}\",\"visible\":{(HudBridge.OverlayIsPanelVisible(panelId) ? "true" : "false")}}}";
                }
                return $"{{\"ok\":true,\"op\":\"visible\",\"id\":\"{Esc(panelId)}\",\"visible\":{(HudBridge.OverlayIsPanelVisible(panelId) ? "true" : "false")}}}";
            }
            case "remove":
            {
                if (string.IsNullOrEmpty(panelId))
                    return "{\"ok\":false,\"error\":\"OVERLAY_PANEL remove requires id\"}";
                bool ok = HudBridge.OverlayRemovePanel(panelId);
                return $"{{\"ok\":{(ok ? "true" : "false")},\"op\":\"remove\",\"id\":\"{Esc(panelId)}\"}}";
            }
            case "toast":
            {
                string text = GetJsonString(hasJson, primary, fallback, "text",
                    GetJsonString(hasJson, primary, fallback, "message", ""));
                int durationMs = GetJsonInt(hasJson, primary, fallback, "durationMs", 3500);
                int kind = GetJsonInt(hasJson, primary, fallback, "kind", 3);
                ModSdkExtensions.ShowToast(text, durationMs, kind);
                return $"{{\"ok\":true,\"op\":\"toast\",\"overlayAvailable\":{(HudBridge.OverlayAvailable ? "true" : "false")}}}";
            }
            case "hud":
            case "hud_show":
            case "hud_hide":
            {
                bool vis = op == "hud_hide"
                    ? false
                    : (op == "hud_show" ? true : GetJsonBool(hasJson, primary, fallback, "visible", true));
                HudBridge.SetVisible(vis);
                return $"{{\"ok\":true,\"op\":\"hud\",\"hudVisible\":{(HudBridge.IsVisible ? "true" : "false")}}}";
            }
            case "lobby":
            case "lobby_show":
            case "lobby_hide":
            {
                bool vis = op == "lobby_hide"
                    ? false
                    : (op == "lobby_show" ? true : GetJsonBool(hasJson, primary, fallback, "visible", true));
                HudBridge.SetLobbyVisible(vis);
                return $"{{\"ok\":true,\"op\":\"lobby\",\"lobbyVisible\":{(HudBridge.IsLobbyVisible ? "true" : "false")}}}";
            }
            default:
                return $"{{\"ok\":false,\"error\":\"unknown OVERLAY_PANEL op: {Esc(op)}\"}}";
        }
    }

    private static string HandleScriptEditor(string arg, bool hasJson, JsonElement primary, JsonElement fallback)
    {
        bool visible = true;
        if (hasJson)
            visible = GetJsonBool(hasJson, primary, fallback, "visible", true);
        else if (!string.IsNullOrWhiteSpace(arg))
            visible = ParseLooseBool(arg, true);

        HudBridge.ScriptSetVisible(visible);
        return $"{{\"ok\":true,\"visible\":{(visible ? "true" : "false")}}}";
    }

    private static string BuildButtonsJson()
    {
        var btns = UiAutomation.GetLiveButtons();
        var sb = new StringBuilder();
        sb.Append("{\"ok\":true,\"buttons\":[");
        for (int i = 0; i < btns.Count; i++)
        {
            if (i > 0) sb.Append(',');
            var b = btns[i];
            sb.Append($"{{\"name\":\"{Esc(b.Name)}\",\"label\":\"{Esc(b.SetupLabel)}\",\"ptr\":\"0x{b.Ptr:X}\",\"state\":{b.State}}}");
        }
        sb.Append("]}");
        return sb.ToString();
    }

    private static string HandleClick(string arg, bool hasJson, JsonElement primary, JsonElement fallback)
    {
        string target = hasJson
            ? GetJsonNonEmptyString(hasJson, primary, fallback, "button",
                GetJsonNonEmptyString(hasJson, primary, fallback, "name",
                    GetJsonNonEmptyString(hasJson, primary, fallback, "label", "")))
            : arg;

        if (string.IsNullOrWhiteSpace(target))
            return "{\"ok\":false,\"error\":\"CLICK requires a button name or label\"}";

        bool force = hasJson && GetJsonBool(hasJson, primary, fallback, "force", false);
        bool ok = UiAutomation.ClickButtonSync(target, 3000, out string matched, out nint ptr, force: force);
        if (!ok)
            return $"{{\"ok\":false,\"error\":\"no matching live button clicked within 3000ms for '{Esc(target)}'\"}}";
        return $"{{\"ok\":true,\"clicked\":\"{Esc(matched)}\",\"ptr\":\"0x{ptr:X}\"}}";
    }

    private static string HandleEval(string arg, bool hasJson, JsonElement primary, JsonElement fallback)
    {
        string code = arg;
        if (hasJson)
        {
            code = GetJsonString(hasJson, primary, fallback, "code",
                GetJsonString(hasJson, primary, fallback, "script",
                    GetJsonString(hasJson, primary, fallback, "lua", "")));
        }
        else if (!string.IsNullOrEmpty(arg) && arg[0] == '{')
        {
            try
            {
                using var evalDoc = JsonDocument.Parse(arg);
                if (evalDoc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    var root = evalDoc.RootElement;
                    if (TryGetProp(root, "code", out var cProp) && cProp.ValueKind == JsonValueKind.String)
                        code = cProp.GetString() ?? "";
                    else if (TryGetProp(root, "script", out var sProp) && sProp.ValueKind == JsonValueKind.String)
                        code = sProp.GetString() ?? "";
                    else if (TryGetProp(root, "lua", out var lProp) && lProp.ValueKind == JsonValueKind.String)
                        code = lProp.GetString() ?? "";
                }
            }
            catch { }
        }

        if (string.IsNullOrWhiteSpace(code))
            return "{\"ok\":false,\"error\":\"EVAL requires Lua code\"}";

        string result = "";
        string? err = null;

        if (CoreThread.HasMainThreadTick)
        {
            bool ran = CoreThread.RunOnMainThreadSync(() =>
            {
                result = LuaEngine.EvalWithResult(code, out err);
            }, 5000);
            if (!ran)
                return "{\"ok\":false,\"error\":\"main-thread eval timed out (5000ms)\"}";
        }
        else
        {
            result = LuaEngine.EvalWithResult(code, out err);
        }

        if (err != null)
            return $"{{\"ok\":false,\"error\":\"{Esc(err)}\"}}";
        return $"{{\"ok\":true,\"result\":\"{Esc(result)}\"}}";
    }

    private static string BuildErrorsJson()
    {
        var errs = UiAutomation.GetErrors();
        var sb = new StringBuilder();
        sb.Append("{\"ok\":true,\"errors\":[");
        for (int i = 0; i < errs.Count; i++)
        {
            if (i > 0) sb.Append(',');
            var e = errs[i];
            sb.Append($"{{\"time\":\"{Esc(e.Timestamp)}\",\"kind\":\"{Esc(e.Kind)}\",\"title\":\"{Esc(e.Title)}\",\"text\":\"{Esc(e.Text)}\"}}");
        }
        sb.Append("]}");
        return sb.ToString();
    }

    private static string BuildLogJson(string arg, bool hasJson, JsonElement primary, JsonElement fallback)
    {
        int n = 40;
        if (hasJson)
        {
            int parsedJson = GetJsonInt(hasJson, primary, fallback, "count", 40);
            if (parsedJson > 0 && parsedJson <= 500) n = parsedJson;
        }
        else if (int.TryParse(arg, out int parsed) && parsed > 0 && parsed <= 500)
        {
            n = parsed;
        }

        var lines = ModTheMewCore.GetRecentLogs(n);
        var sb = new StringBuilder();
        sb.Append("{\"ok\":true,\"lines\":[");
        for (int i = 0; i < lines.Count; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append('"').Append(Esc(lines[i])).Append('"');
        }
        sb.Append("]}");
        return sb.ToString();
    }

    private static string HandleQuit()
    {
        int closed = UiAutomation.RequestGameQuit();
        return $"{{\"ok\":true,\"closedWindows\":{closed}}}";
    }

    private static bool TryGetProp(JsonElement obj, string name, out JsonElement val)
    {
        if (obj.ValueKind != JsonValueKind.Object)
        {
            val = default;
            return false;
        }
        if (obj.TryGetProperty(name, out val))
            return true;

        string targetNorm = name.Replace("_", "");
        foreach (var prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name.Replace("_", ""), targetNorm, StringComparison.OrdinalIgnoreCase))
            {
                val = prop.Value;
                return true;
            }
        }
        val = default;
        return false;
    }

    private static bool TryLookupJson(bool hasJson, JsonElement primary, JsonElement fallback, string name, out JsonElement val)
    {
        if (!hasJson)
        {
            val = default;
            return false;
        }
        if (TryGetProp(primary, name, out val))
            return true;
        if (fallback.ValueKind == JsonValueKind.Object && TryGetProp(fallback, name, out val))
            return true;
        val = default;
        return false;
    }

    private static string GetJsonString(bool hasJson, JsonElement primary, JsonElement fallback, string key, string defaultVal)
    {
        if (!TryLookupJson(hasJson, primary, fallback, key, out var el) || el.ValueKind == JsonValueKind.Null || el.ValueKind == JsonValueKind.Undefined)
            return defaultVal;
        return el.ValueKind == JsonValueKind.String ? (el.GetString() ?? defaultVal) : el.ToString();
    }

    private static string GetJsonNonEmptyString(bool hasJson, JsonElement primary, JsonElement fallback, string key, string defaultVal)
    {
        string s = GetJsonString(hasJson, primary, fallback, key, "");
        return string.IsNullOrWhiteSpace(s) ? defaultVal : s.Trim();
    }

    private static int GetJsonInt(bool hasJson, JsonElement primary, JsonElement fallback, string key, int defaultVal)
    {
        if (!TryLookupJson(hasJson, primary, fallback, key, out var el))
            return defaultVal;
        if (el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out int iv))
            return iv;
        if (el.ValueKind == JsonValueKind.String && int.TryParse(el.GetString(), out int sv))
            return sv;
        return defaultVal;
    }

    private static bool GetJsonBool(bool hasJson, JsonElement primary, JsonElement fallback, string key, bool defaultVal)
    {
        if (!TryLookupJson(hasJson, primary, fallback, key, out var el))
            return defaultVal;
        return el.ValueKind switch
        {
            JsonValueKind.True   => true,
            JsonValueKind.False  => false,
            JsonValueKind.Number => el.TryGetInt32(out int iv) ? iv != 0 : defaultVal,
            JsonValueKind.String => ParseLooseBool(el.GetString(), defaultVal),
            _                    => defaultVal,
        };
    }

    private static bool ParseLooseBool(string? raw, bool defaultVal)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return defaultVal;
        string s = raw.Trim();
        if (s.Equals("true", StringComparison.OrdinalIgnoreCase) ||
            s.Equals("1", StringComparison.Ordinal) ||
            s.Equals("show", StringComparison.OrdinalIgnoreCase) ||
            s.Equals("yes", StringComparison.OrdinalIgnoreCase) ||
            s.Equals("on", StringComparison.OrdinalIgnoreCase) ||
            s.Equals("open", StringComparison.OrdinalIgnoreCase))
            return true;
        if (s.Equals("false", StringComparison.OrdinalIgnoreCase) ||
            s.Equals("0", StringComparison.Ordinal) ||
            s.Equals("hide", StringComparison.OrdinalIgnoreCase) ||
            s.Equals("no", StringComparison.OrdinalIgnoreCase) ||
            s.Equals("off", StringComparison.OrdinalIgnoreCase) ||
            s.Equals("close", StringComparison.OrdinalIgnoreCase) ||
            s.Equals("nolobby", StringComparison.OrdinalIgnoreCase) ||
            s.Equals("--no-lobby", StringComparison.OrdinalIgnoreCase))
            return false;
        return defaultVal;
    }

    private static string Esc(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length + 8);
        foreach (char c in s)
        {
            switch (c)
            {
                case '\\': sb.Append("\\\\"); break;
                case '"':  sb.Append("\\\""); break;
                case '\r': sb.Append("\\r"); break;
                case '\n': sb.Append("\\n"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (c < 0x20) sb.Append($"\\u{(int)c:X4}");
                    else sb.Append(c);
                    break;
            }
        }
        return sb.ToString();
    }
}
