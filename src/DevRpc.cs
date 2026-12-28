using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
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
///   PING | STATUS | BUTTONS | CLICK | EVAL | ERRORS | LOG | QUIT
///   MENU_STATE | OPEN_VS_ARENA | LEAVE_VS_ARENA | SCRIPT_EDITOR | LOBBY_BANNER
///   VS_MATCH_STATE | MATCHMAKER_STATUS | MATCHMAKER_SET_SERVER | MATCHMAKER_QUICKMATCH
///   MATCHMAKER_CREATE_ROOM | MATCHMAKER_JOIN_ROOM | MATCHMAKER_CANCEL | MATCHMAKER_DISCONNECT
/// </summary>
public static class DevRpc
{
    private static TcpListener? _listener;
    private static volatile bool _running;
    private static int _port = 19429;

    public static bool IsRunning => _running;
    public static int Port => _port;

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

            return verb switch
            {
                "PING"                  => "{\"ok\":true,\"version\":\"0.11.0\"}",
                "STATUS"                => BuildStatusJson(),
                "BUTTONS"               => BuildButtonsJson(),
                "CLICK"                 => HandleClick(arg, hasJson, jsonPrimary, jsonFallback),
                "EVAL"                  => HandleEval(arg, hasJson, jsonPrimary, jsonFallback),
                "ERRORS"                => BuildErrorsJson(),
                "LOG"                   => BuildLogJson(arg, hasJson, jsonPrimary, jsonFallback),
                "QUIT"                  => HandleQuit(),
                "MENU_STATE"            => BuildMenuStateResponse(),
                "OPEN_VS_ARENA"         => HandleOpenVsArena(arg, hasJson, jsonPrimary, jsonFallback),
                "LEAVE_VS_ARENA"        => HandleLeaveVsArena(),
                "SCRIPT_EDITOR"         => HandleScriptEditor(arg, hasJson, jsonPrimary, jsonFallback),
                "LOBBY_BANNER"          => HandleLobbyBanner(arg, hasJson, jsonPrimary, jsonFallback),
                "VS_MATCH_STATE"        => BuildVsMatchStateJson(),
                "MATCHMAKER_STATUS"     => BuildMatchmakerStatusJson(),
                "MATCHMAKER_SET_SERVER" => HandleMatchmakerSetServer(arg, hasJson, jsonPrimary, jsonFallback),
                "MATCHMAKER_QUICKMATCH" => HandleMatchmakerQuickMatch(arg, hasJson, jsonPrimary, jsonFallback),
                "MATCHMAKER_CREATE_ROOM"=> HandleMatchmakerCreateRoom(arg, hasJson, jsonPrimary, jsonFallback),
                "MATCHMAKER_JOIN_ROOM"  => HandleMatchmakerJoinRoom(arg, hasJson, jsonPrimary, jsonFallback),
                "MATCHMAKER_SPECTATE"   => HandleMatchmakerSpectate(arg, hasJson, jsonPrimary, jsonFallback),
                "MATCHMAKER_CANCEL"     => HandleMatchmakerCancel(),
                "MATCHMAKER_DISCONNECT" => HandleMatchmakerDisconnect(),
                _                       => $"{{\"ok\":false,\"error\":\"unknown verb: {Esc(verb)}\"}}",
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

        ulong boardHash = SyncEngine.ComputeBoardHash(out int combatants);
        string rngHash = SyncEngine.ComputeRngHashHex();
        var counts = VsHooks.GetCounts();
        var buttons = UiAutomation.GetLiveButtons();

        return "{" +
            $"\"ok\":true,\"version\":\"0.11.0\"," +
            $"\"contentHash\":\"{Esc(ClassRegistry.ContentHash)}\"," +
            $"\"customClassCount\":{ClassRegistry.GetCustomClasses().Length}," +
            $"\"arenaPreset\":\"{Esc(ArenaMapLoader.ActivePresetName)}\"," +
            $"\"resolverOk\":{resOk},\"resolverResolved\":{resOk},\"resolverTotal\":{resTotal}," +
            $"\"phase5Hooks\":{Phase5Hooks.InstalledCount}," +
            $"\"sdkHooks\":{ModSdkExtensions.InstalledCount}," +
            $"\"vsArenaInstalled\":{(VsArena.IsInstalled ? "true" : "false")}," +
            $"\"gonInjectorInstalled\":{(GonInjector.Installed ? "true" : "false")}," +
            $"\"inVsBattle\":{(InGameMenu.IsInVsBattle ? "true" : "false")}," +
            $"\"titleButtonInjected\":{(InGameMenu.TitleButtonInjected ? "true" : "false")}," +
            $"\"lobbyReady\":{(LobbyBridge.IsReady ? "true" : "false")}," +
            $"\"lobbyVisible\":{(LobbyBridge.IsVisible ? "true" : "false")}," +
            $"\"mewUiAvailable\":{(MewUiBridge.IsAvailable ? "true" : "false")}," +
            $"\"steamP2pAvailable\":{(SteamP2pTransport.IsSteamAvailable ? "true" : "false")}," +
            $"\"nativePluginCount\":{CoreBridge.GetBootPluginCount()}," +
            $"\"nativeHookCount\":{CoreBridge.GetBootHookCount()}," +
            $"\"modsLoaded\":{modsLoaded},\"modsTotal\":{ModRegistry.Mods.Count}," +
            $"\"apis\":{ModRegistry.ApiOwners.Count}," +
            $"\"activeTurn\":\"{Esc(VsHooks.ActiveTurnTaker)}\"," +
            $"\"combatants\":{combatants}," +
            $"\"boardHash\":\"{boardHash:X16}\"," +
            $"\"rngHash\":\"{rngHash}\"," +
            $"\"rngIso\":{(SyncEngine.RngIsolationEnabled ? "true" : "false")}," +
            $"\"aimIso\":{(SyncEngine.AimIsolationEnabled ? "true" : "false")}," +
            $"\"turns\":{counts.begin},\"enqueued\":{counts.enqueue},\"canceled\":{counts.canceled}," +
            $"\"net\":\"{Esc(VsTransport.StatusSummary())}\"," +
            $"\"hudVisible\":{(HudBridge.IsVisible ? "true" : "false")}," +
            $"\"mainTick\":{(VsHooks.HasMainThreadTick ? "true" : "false")}," +
            $"\"buttonCount\":{buttons.Count}," +
            $"\"errorCount\":{UiAutomation.ErrorCount}" +
            "}";
    }

    private static string BuildMenuJson()
    {
        string raw = InGameMenu.GetMenuStateJson();
        if (!string.IsNullOrEmpty(raw) && raw.EndsWith('}') && !raw.Contains("\"lastError\"", StringComparison.Ordinal))
        {
            return raw.Substring(0, raw.Length - 1) + $",\"lastError\":\"{Esc(InGameMenu.LastError)}\"}}";
        }
        return raw;
    }

    private static string BuildMenuStateResponse()
        => $"{{\"ok\":true,\"menu\":{BuildMenuJson()}}}";

    private static string HandleOpenVsArena(string arg, bool hasJson, JsonElement primary, JsonElement fallback)
    {
        bool showLobby = true;
        if (hasJson)
        {
            showLobby = GetJsonBool(hasJson, primary, fallback, "showLobby", true);
            if (GetJsonBool(hasJson, primary, fallback, "noLobby", false))
                showLobby = false;
        }
        else if (!string.IsNullOrWhiteSpace(arg))
        {
            if (arg.Contains("--no-lobby", StringComparison.OrdinalIgnoreCase))
                showLobby = false;
            else
                showLobby = ParseLooseBool(arg, true);
        }

        bool ok = InGameMenu.RequestOpenVsArena(showLobby);
        if (ok && InGameMenu.HasDirector && !InGameMenu.IsInVsBattle)
        {
            long deadline = Environment.TickCount64 + 1500;
            while (Environment.TickCount64 < deadline && !InGameMenu.IsInVsBattle)
                Thread.Sleep(15);
        }
        return $"{{\"ok\":{(ok ? "true" : "false")},\"menu\":{BuildMenuJson()}}}";
    }

    private static string HandleLeaveVsArena()
    {
        bool ok = InGameMenu.RequestLeaveVsArena();
        if (ok && InGameMenu.IsInVsBattle)
        {
            long deadline = Environment.TickCount64 + 1500;
            while (Environment.TickCount64 < deadline && InGameMenu.IsInVsBattle)
                Thread.Sleep(15);
        }
        return $"{{\"ok\":{(ok ? "true" : "false")},\"menu\":{BuildMenuJson()}}}";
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

    private static string HandleLobbyBanner(string arg, bool hasJson, JsonElement primary, JsonElement fallback)
    {
        string text;
        int kind = 0;
        if (hasJson)
        {
            text = GetJsonString(hasJson, primary, fallback, "text", "");
            kind = GetJsonInt(hasJson, primary, fallback, "kind", GetJsonInt(hasJson, primary, fallback, "highlightKind", 0));
        }
        else
        {
            text = arg;
        }

        LobbyBridge.SetBanner(text, kind);
        return "{\"ok\":true}";
    }

    private static string BuildVsMatchStateJson()
    {
        var st = VsArena.CurrentMatch;
        bool active = st.Active;
        bool matchOver = st.MatchOver;
        bool isFrozen = VsArena.IsMatchFrozen;
        bool isClearedIdle = VsArena.IsArenaClearedIdle;
        bool shouldHaltTurns = VsArena.ShouldHaltTurns;
        int winnerTeam = st.WinnerTeam;
        int p1Alive = st.P1Alive;
        int p2Alive = st.P2Alive;
        int turnCount = VsHooks.GetCounts().begin;
        int combatants = CombatHooks.GetCachedFighterCount();
        string mode = st.Mode ?? "hotseat";
        string arena = !string.IsNullOrEmpty(st.ArenaPreset) ? st.ArenaPreset : ArenaMapLoader.ActivePresetName;

        return "{" +
            "\"ok\":true," +
            $"\"active\":{(active ? "true" : "false")}," +
            $"\"matchOver\":{(matchOver ? "true" : "false")}," +
            $"\"isFrozen\":{(isFrozen ? "true" : "false")}," +
            $"\"isClearedIdle\":{(isClearedIdle ? "true" : "false")}," +
            $"\"shouldHaltTurns\":{(shouldHaltTurns ? "true" : "false")}," +
            $"\"winnerTeam\":{winnerTeam}," +
            $"\"p1Alive\":{p1Alive}," +
            $"\"p2Alive\":{p2Alive}," +
            $"\"turnCount\":{turnCount}," +
            $"\"combatants\":{combatants}," +
            $"\"mode\":\"{Esc(mode)}\"," +
            $"\"arena\":\"{Esc(arena)}\"" +
            "}";
    }

    private static string BuildMatchmakerStatusJson()
        => $"{{\"ok\":true,\"matchmaker\":{MatchmakerClient.GetStatusJson()},\"transportMode\":\"{Esc(VsTransport.Mode)}\",\"transportConnected\":{(VsTransport.IsConnected ? "true" : "false")}}}";

    private static string HandleMatchmakerSetServer(string arg, bool hasJson, JsonElement primary, JsonElement fallback)
    {
        string url = hasJson
            ? GetJsonString(hasJson, primary, fallback, "url", GetJsonString(hasJson, primary, fallback, "serverUrl", ""))
            : arg;
        MatchmakerClient.SetServerUrl(url);
        return $"{{\"ok\":true,\"url\":\"{Esc(MatchmakerClient.GetServerUrl())}\"}}";
    }

    private static string HandleMatchmakerQuickMatch(string arg, bool hasJson, JsonElement primary, JsonElement fallback)
    {
        string mode = "vs_1v1";
        string arena = "open_pit";
        string playerName = "Player";
        string? url = null;
        string protocol = "modthemew";

        if (hasJson)
        {
            mode = GetJsonNonEmptyString(hasJson, primary, fallback, "mode", mode);
            arena = GetJsonNonEmptyString(hasJson, primary, fallback, "arena", arena);
            playerName = GetJsonNonEmptyString(hasJson, primary, fallback, "playerName", playerName);
            url = GetJsonNullableString(hasJson, primary, fallback, "url")
                  ?? GetJsonNullableString(hasJson, primary, fallback, "serverUrl");
            protocol = GetJsonNonEmptyString(hasJson, primary, fallback, "protocol", protocol);
        }
        else if (!string.IsNullOrWhiteSpace(arg))
        {
            string[] parts = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 1) mode = parts[0];
            if (parts.Length >= 2) arena = parts[1];
            if (parts.Length >= 3) playerName = parts[2];
            if (parts.Length >= 4) url = parts[3];
            if (parts.Length >= 5) protocol = parts[4];
        }

        bool ok = MatchmakerClient.QuickMatch(mode, arena, playerName, url, protocol);
        return $"{{\"ok\":{(ok ? "true" : "false")},\"matchmaker\":{MatchmakerClient.GetStatusJson()}}}";
    }

    private static string HandleMatchmakerCreateRoom(string arg, bool hasJson, JsonElement primary, JsonElement fallback)
    {
        string mode = "vs_1v1";
        string arena = "open_pit";
        string playerName = "Player";
        int maxPlayers = 2;
        bool isPublic = true;
        string? url = null;
        string protocol = "modthemew";

        if (hasJson)
        {
            mode = GetJsonNonEmptyString(hasJson, primary, fallback, "mode", mode);
            arena = GetJsonNonEmptyString(hasJson, primary, fallback, "arena", arena);
            playerName = GetJsonNonEmptyString(
                hasJson, primary, fallback, "playerName",
                GetJsonNonEmptyString(hasJson, primary, fallback, "hostName", playerName));
            maxPlayers = GetJsonInt(hasJson, primary, fallback, "maxPlayers", maxPlayers);
            isPublic = GetJsonBool(hasJson, primary, fallback, "isPublic", isPublic);
            url = GetJsonNullableString(hasJson, primary, fallback, "url")
                  ?? GetJsonNullableString(hasJson, primary, fallback, "serverUrl");
            protocol = GetJsonNonEmptyString(hasJson, primary, fallback, "protocol", protocol);
        }
        else if (!string.IsNullOrWhiteSpace(arg))
        {
            string[] parts = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 1) mode = parts[0];
            if (parts.Length >= 2) arena = parts[1];
            if (parts.Length >= 3) playerName = parts[2];
            if (parts.Length >= 4 && int.TryParse(parts[3], out int mp)) maxPlayers = mp;
            if (parts.Length >= 5) isPublic = ParseLooseBool(parts[4], true);
            if (parts.Length >= 6) url = parts[5];
            if (parts.Length >= 7) protocol = parts[6];
        }

        string code = MatchmakerClient.CreateRoom(mode, arena, playerName, maxPlayers, isPublic, url, protocol);
        bool ok = !string.IsNullOrEmpty(code);
        return $"{{\"ok\":{(ok ? "true" : "false")},\"roomCode\":\"{Esc(code)}\",\"matchmaker\":{MatchmakerClient.GetStatusJson()}}}";
    }

    private static string HandleMatchmakerJoinRoom(string arg, bool hasJson, JsonElement primary, JsonElement fallback)
    {
        string roomCode = "";
        string playerName = "Player";
        string? url = null;
        string protocol = "modthemew";

        if (hasJson)
        {
            roomCode = GetJsonNonEmptyString(
                hasJson, primary, fallback, "roomCode",
                GetJsonNonEmptyString(hasJson, primary, fallback, "code", ""));
            playerName = GetJsonNonEmptyString(hasJson, primary, fallback, "playerName", playerName);
            url = GetJsonNullableString(hasJson, primary, fallback, "url")
                  ?? GetJsonNullableString(hasJson, primary, fallback, "serverUrl");
            protocol = GetJsonNonEmptyString(hasJson, primary, fallback, "protocol", protocol);
        }
        else if (!string.IsNullOrWhiteSpace(arg))
        {
            string[] parts = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 1) roomCode = parts[0];
            if (parts.Length >= 2) playerName = parts[1];
            if (parts.Length >= 3) url = parts[2];
            if (parts.Length >= 4) protocol = parts[3];
        }

        bool ok = MatchmakerClient.JoinRoom(roomCode, playerName, url, protocol);
        return $"{{\"ok\":{(ok ? "true" : "false")},\"matchmaker\":{MatchmakerClient.GetStatusJson()}}}";
    }

    private static string HandleMatchmakerSpectate(string arg, bool hasJson, JsonElement primary, JsonElement fallback)
    {
        string roomCode = "";
        string spectatorName = "Spectator";
        string? url = null;
        string protocol = "modthemew";

        if (hasJson)
        {
            roomCode = GetJsonNonEmptyString(
                hasJson, primary, fallback, "roomCode",
                GetJsonNonEmptyString(hasJson, primary, fallback, "code", ""));
            spectatorName = GetJsonNonEmptyString(hasJson, primary, fallback, "playerName", spectatorName);
            url = GetJsonNullableString(hasJson, primary, fallback, "url")
                  ?? GetJsonNullableString(hasJson, primary, fallback, "serverUrl");
            protocol = GetJsonNonEmptyString(hasJson, primary, fallback, "protocol", protocol);
        }
        else if (!string.IsNullOrWhiteSpace(arg))
        {
            string[] parts = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 1) roomCode = parts[0];
            if (parts.Length >= 2) spectatorName = parts[1];
            if (parts.Length >= 3) url = parts[2];
            if (parts.Length >= 4) protocol = parts[3];
        }

        bool ok = MatchmakerClient.SpectateRoom(roomCode, spectatorName, url, protocol);
        return $"{{\"ok\":{(ok ? "true" : "false")},\"matchmaker\":{MatchmakerClient.GetStatusJson()}}}";
    }

    private static string HandleMatchmakerCancel()
    {
        bool ok = MatchmakerClient.CancelQueue();
        return $"{{\"ok\":{(ok ? "true" : "false")}}}";
    }

    private static string HandleMatchmakerDisconnect()
    {
        MatchmakerClient.Disconnect();
        return "{\"ok\":true}";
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

        if (VsHooks.HasMainThreadTick)
        {
            bool ran = VsHooks.RunOnMainThreadSync(() =>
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

    private static string? GetJsonNullableString(bool hasJson, JsonElement primary, JsonElement fallback, string key)
    {
        string s = GetJsonString(hasJson, primary, fallback, key, "");
        return string.IsNullOrWhiteSpace(s) ? null : s.Trim();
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
