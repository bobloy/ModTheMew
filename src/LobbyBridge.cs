using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using MoonSharp.Interpreter;

namespace ModTheMew;

/// <summary>
/// Managed bridge to the native Win32 Retired-Cat VS Draft, Online Matchmaking &amp; Match Lobby
/// (`F9` or `VS Lobby` button inside the `F8` HUD) hosted in `ModTheMewBoot.dll` (55-export API v2+).
/// </summary>
public static unsafe class LobbyBridge
{
    private const string BOOT = "ModTheMewBoot.dll";

    public const int BANNER_NONE        = 0;
    public const int BANNER_P1_WIN      = 1;
    public const int BANNER_P2_WIN      = 2;
    public const int BANNER_MATCH_ALERT = 3;

    [DllImport(BOOT, CallingConvention = CallingConvention.Cdecl)]
    private static extern int MTM_LobbyStart();

    [DllImport(BOOT, CallingConvention = CallingConvention.Cdecl)]
    private static extern void MTM_LobbyStop();

    [DllImport(BOOT, CallingConvention = CallingConvention.Cdecl)]
    private static extern void MTM_LobbyToggle();

    [DllImport(BOOT, CallingConvention = CallingConvention.Cdecl)]
    private static extern void MTM_LobbySetVisible(int visible);

    [DllImport(BOOT, CallingConvention = CallingConvention.Cdecl)]
    private static extern int MTM_LobbyIsVisible();

    [DllImport(BOOT, CallingConvention = CallingConvention.Cdecl)]
    private static extern void MTM_LobbyClearRoster();

    [DllImport(BOOT, CallingConvention = CallingConvention.Cdecl)]
    private static extern void MTM_LobbyAddCat(ulong saveId, [MarshalAs(UnmanagedType.LPUTF8Str)] string label);

    [DllImport(BOOT, CallingConvention = CallingConvention.Cdecl)]
    private static extern void MTM_LobbySetStatus([MarshalAs(UnmanagedType.LPUTF8Str)] string utf8Status);

    [DllImport(BOOT, CallingConvention = CallingConvention.Cdecl)]
    private static extern void MTM_LobbySetBanner([MarshalAs(UnmanagedType.LPUTF8Str)] string utf8Text, int highlightKind);

    [DllImport(BOOT, CallingConvention = CallingConvention.Cdecl)]
    private static extern void MTM_LobbySetRoomCode([MarshalAs(UnmanagedType.LPUTF8Str)] string utf8Code);

    [DllImport(BOOT, CallingConvention = CallingConvention.Cdecl)]
    private static extern void MTM_LobbySetLaunchCallback(nint cb);

    [DllImport(BOOT, CallingConvention = CallingConvention.Cdecl)]
    private static extern void MTM_LobbySetActionCallback(nint cb);

    [DllImport(BOOT, CallingConvention = CallingConvention.Cdecl)]
    private static extern void MTM_LobbySetRefreshCallback(nint cb);

    private static readonly object _draftLock = new();
    private static bool _started;
    private static bool _hasPendingOnlineDraft;
    private static ulong[] _pendingP1 = Array.Empty<ulong>();
    private static ulong[] _pendingP2 = Array.Empty<ulong>();
    private static string? _pendingArena;

    public static bool IsReady => _started;
    public static bool IsVisible => _started && SafeCall(() => MTM_LobbyIsVisible() != 0, false);

    public static void Start()
    {
        if (_started) return;
        try
        {
            MTM_LobbySetLaunchCallback((nint)(delegate* unmanaged[Cdecl]<byte*, void>)&OnLobbyLaunch);
            MTM_LobbySetActionCallback((nint)(delegate* unmanaged[Cdecl]<byte*, void>)&OnLobbyAction);
            MTM_LobbySetRefreshCallback((nint)(delegate* unmanaged[Cdecl]<void>)&OnLobbyRefresh);

            if (MTM_LobbyStart() != 0)
            {
                _started = true;
                RefreshRoster();
            }
        }
        catch (Exception ex)
        {
            ModTheMewCore.Log($"[Lobby] Win32 VS Lobby unavailable: {ex.Message}");
        }
    }

    public static void Stop()
    {
        if (!_started) return;
        _started = false;
        try { MTM_LobbyStop(); } catch { }
    }

    public static void Toggle()
    {
        if (!_started) return;
        try
        {
            bool target = MTM_LobbyIsVisible() == 0;
            MTM_LobbyToggle();
            WaitForVisibility(target, 150);
        }
        catch { }
    }

    public static void SetVisible(bool visible)
    {
        if (!_started) return;
        try
        {
            MTM_LobbySetVisible(visible ? 1 : 0);
            WaitForVisibility(visible, 150);
        }
        catch { }
    }

    private static void WaitForVisibility(bool expected, int maxWaitMs)
    {
        long deadline = Environment.TickCount64 + maxWaitMs;
        while (Environment.TickCount64 < deadline)
        {
            if ((MTM_LobbyIsVisible() != 0) == expected)
                return;
            System.Threading.Thread.Sleep(1);
        }
    }

    public static void SetStatus(string status)
    {
        if (!_started) return;
        try { MTM_LobbySetStatus(status ?? ""); } catch { }
    }

    public static void SetBanner(string text, int highlightKind = BANNER_NONE)
    {
        if (!_started) return;
        try { MTM_LobbySetBanner(text ?? "", highlightKind); } catch { }
    }

    public static void SetRoomCode(string code)
    {
        if (!_started) return;
        try { MTM_LobbySetRoomCode(code ?? ""); } catch { }
    }

    /// <summary>Populate the Win32 VS Lobby roster from VS-eligible retired cats in the local SQLite save.</summary>
    public static int RefreshRoster()
    {
        if (!_started) return 0;
        try
        {
            var retired = CatDatabase.ReadRetiredCats();
            MTM_LobbyClearRoster();

            for (int i = 0; i < retired.Count; i++)
            {
                var c = retired[i];
                string collar = string.IsNullOrEmpty(c.Collar) ? "Collarless" : c.Collar;
                int hp = c.CampaignHp > 0 ? c.CampaignHp : Math.Max(1, c.TotalStats[2] * 4);
                string label = $"{c.Name} ({collar} Lv{c.Level} | HP {hp})";
                MTM_LobbyAddCat((ulong)(uint)c.Id, label);
            }

            SetStatus(retired.Count > 0
                ? $"Roster ready: {retired.Count} retired cat(s) loaded from save."
                : "No VS-eligible retired cats found in local save.");
            return retired.Count;
        }
        catch (Exception ex)
        {
            ModTheMewCore.Log($"[Lobby] RefreshRoster error: {ex.Message}");
            SetStatus($"Roster refresh error: {ex.Message}");
            return 0;
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnLobbyLaunch(byte* jsonUtf8)
    {
        if (jsonUtf8 == null) return;
        try
        {
            string? json = Marshal.PtrToStringUTF8((nint)jsonUtf8);
            if (string.IsNullOrWhiteSpace(json)) return;

            var payload = ModStorage.ParseJsonObject(json);
            string mode = payload.TryGetValue("mode", out object? mObj) && mObj is string ms ? ms.Trim() : "hotseat_1v1";
            string addr = payload.TryGetValue("addr", out object? aObj) && aObj is string asStr ? asStr.Trim() : "127.0.0.1:19450";
            string roomCode = payload.TryGetValue("roomCode", out object? rcObj) && rcObj is string rcStr ? rcStr.Trim() : "";
            string? arena = payload.TryGetValue("arena", out object? arObj) && arObj is string arStr && !string.IsNullOrWhiteSpace(arStr)
                ? arStr.Trim()
                : null;
            ulong[] p1 = ExtractIdArray(payload, "p1");
            ulong[] p2 = ExtractIdArray(payload, "p2");

            if (StartsWithUrlScheme(addr))
            {
                MatchmakerClient.SetServerUrl(addr);
            }

            string effectiveArena = arena ?? ArenaMapLoader.ActivePresetName;
            ModTheMewCore.Log($"[Lobby] Launch VS Match requested: mode='{mode}' arena='{effectiveArena}' room='{roomCode}' addr='{addr}' P1=[{string.Join(",", p1)}] P2=[{string.Join(",", p2)}]");

            if (string.Equals(mode, "online_quickmatch", StringComparison.OrdinalIgnoreCase))
            {
                StagePendingOnlineDraft(p1, p2, effectiveArena);
                if (NeedsBattleArenaForLobbyLaunch())
                    InGameMenu.RequestOpenVsArena(showLobby: false);
                SetBanner("Searching for opponent...", BANNER_MATCH_ALERT);
                SetStatus($"Searching for opponent ({effectiveArena}) on {MatchmakerClient.GetServerUrl()}...");
                MatchmakerClient.QuickMatch("vs_1v1", effectiveArena, ResolveLocalPlayerName());
                return;
            }

            if (string.Equals(mode, "online_create_room", StringComparison.OrdinalIgnoreCase))
            {
                StagePendingOnlineDraft(p1, p2, effectiveArena);
                if (NeedsBattleArenaForLobbyLaunch())
                    InGameMenu.RequestOpenVsArena(showLobby: false);
                SetBanner("Creating online room...", BANNER_MATCH_ALERT);
                SetStatus($"Creating online room ({effectiveArena}) on {MatchmakerClient.GetServerUrl()}...");
                Task.Run(() =>
                {
                    string createdCode = MatchmakerClient.CreateRoom(
                        "vs_1v1",
                        effectiveArena,
                        ResolveLocalPlayerName(),
                        maxPlayers: 2,
                        isPublic: true);
                    if (!string.IsNullOrEmpty(createdCode))
                    {
                        SetRoomCode(createdCode);
                        SetBanner($"ROOM CODE: {createdCode} — Share with opponent!", BANNER_MATCH_ALERT);
                        SetStatus($"Room {createdCode} ready (Seat 1 / Host). Share code '{createdCode}' with opponent!");
                    }
                    else
                    {
                        ClearPendingOnlineDraft();
                        string err = string.IsNullOrEmpty(MatchmakerClient.LastError) ? "Unable to reach matchmaker" : MatchmakerClient.LastError;
                        SetBanner($"Create Room failed: {err}", BANNER_MATCH_ALERT);
                        SetStatus($"Create Room failed: {err}");
                    }
                });
                return;
            }

            if (string.Equals(mode, "online_join_room", StringComparison.OrdinalIgnoreCase))
            {
                string candidateCode = roomCode;
                if (string.IsNullOrEmpty(candidateCode) && MatchmakerClient.TryNormalizeRoomCode(addr, out string addrAsCode))
                    candidateCode = addrAsCode;

                if (!MatchmakerClient.TryNormalizeRoomCode(candidateCode, out string validCode))
                {
                    SetBanner("Enter a 4-character Room Code in Room: (or Code / Addr:) first!", BANNER_MATCH_ALERT);
                    SetStatus("Online Join Room requires a valid 4-character Room Code (excluding 0/O/1/I).");
                    return;
                }

                // If already connected to this exact room with a peer, launch directly on the active relay session
                if (MatchmakerClient.HasRemotePeer &&
                    string.Equals(MatchmakerClient.RoomCode, validCode, StringComparison.OrdinalIgnoreCase))
                {
                    StagePendingOnlineDraft(p1, p2, effectiveArena);
                    if (NeedsBattleArenaForLobbyLaunch())
                        InGameMenu.RequestOpenVsArena(showLobby: false);
                    NotifyOnlineMatchReady(validCode, MatchmakerClient.LocalSeat, MatchmakerClient.IsHost, effectiveArena);
                    return;
                }

                StagePendingOnlineDraft(p1, p2, effectiveArena);
                if (NeedsBattleArenaForLobbyLaunch())
                    InGameMenu.RequestOpenVsArena(showLobby: false);
                SetRoomCode(validCode);
                SetBanner($"Joining Room {validCode}...", BANNER_MATCH_ALERT);
                SetStatus($"Joining Room {validCode} on {MatchmakerClient.GetServerUrl()}...");
                Task.Run(() =>
                {
                    bool joined = MatchmakerClient.JoinRoom(validCode, ResolveLocalPlayerName());
                    if (!joined)
                    {
                        ClearPendingOnlineDraft();
                        string err = string.IsNullOrEmpty(MatchmakerClient.LastError) ? "Unable to join room" : MatchmakerClient.LastError;
                        SetBanner($"Join Room {validCode} failed: {err}", BANNER_MATCH_ALERT);
                        SetStatus($"Join Room {validCode} failed: {err}");
                    }
                });
                return;
            }

            ClearPendingOnlineDraft();

            void ExecuteLaunch()
            {
                if (NeedsBattleArenaForLobbyLaunch() && !EnsureBattleArenaForLobbyLaunch(out string arenaErr))
                {
                    SetStatus($"Unable to open VS Battle Arena: {arenaErr}");
                    return;
                }

                bool isTournament = mode.Contains("tournament", StringComparison.OrdinalIgnoreCase) ||
                                    mode.Contains("4v4", StringComparison.OrdinalIgnoreCase);

                VsArena.HumanP2Enabled = !isTournament;
                VsArena.TournamentAiMode = isTournament;

                if (!StartsWithUrlScheme(addr))
                {
                    ParseEndpoint(addr, "127.0.0.1", 19450, out string host, out int port);
                    if (mode.Contains("host", StringComparison.OrdinalIgnoreCase))
                    {
                        VsTransport.Host(port);
                    }
                    else if (mode.Contains("join", StringComparison.OrdinalIgnoreCase) ||
                             mode.Contains("client", StringComparison.OrdinalIgnoreCase))
                    {
                        VsTransport.Connect(host, port);
                    }
                }

                EnsureFallbackDraftIfEmpty(ref p1, ref p2);
                EmitLobbyLaunchEvent(mode, "", VsTransport.IsHost ? 1 : 2, VsTransport.IsHost, effectiveArena, p1, p2);

                bool ok = VsArena.StartMatch(p1, p2, mode, arenaPreset: arena);
                SetStatus(ok
                    ? $"Match active: {VsArena.GetStateSummary()}"
                    : "Enter Combat Debug or a Battle first, then click Launch VS Match.");
            }

            if (VsHooks.HasMainThreadTick || InGameMenu.HasDirector)
                InGameMenu.EnqueueOnGameThread(ExecuteLaunch);
            else
                ExecuteLaunch();
        }
        catch (Exception ex)
        {
            ModTheMewCore.Log($"[Lobby] Launch callback error: {ex.Message}");
            SetStatus($"Launch failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Invoked by <see cref="MatchmakerClient"/> when an online relay room has both players connected
    /// (<c>welcome</c> with peer present, or <c>peer_joined</c>).
    /// </summary>
    public static void NotifyOnlineMatchReady(string roomCode, int localSeat, bool isHost, string? serverArena)
    {
        string readyBanner = $"ONLINE MATCH READY — Room {roomCode} (Seat {localSeat})";
        SetRoomCode(roomCode);
        SetBanner(readyBanner, BANNER_MATCH_ALERT);
        SetStatus($"{readyBanner} — {(isHost ? "Host (P1)" : "Guest (P2)")}");

        bool hasDraft;
        ulong[] p1;
        ulong[] p2;
        string? draftedArena;

        lock (_draftLock)
        {
            hasDraft = _hasPendingOnlineDraft;
            _hasPendingOnlineDraft = false;
            p1 = _pendingP1;
            p2 = _pendingP2;
            draftedArena = _pendingArena;
        }

        string effectiveMode = isHost ? "online_host" : "online_join";
        string effectiveArena = !string.IsNullOrWhiteSpace(serverArena)
            ? serverArena.Trim()
            : (!string.IsNullOrWhiteSpace(draftedArena) ? draftedArena!.Trim() : ArenaMapLoader.ActivePresetName);

        void ExecuteOnlineReadyOnMainThread()
        {
            if (hasDraft && NeedsBattleArenaForLobbyLaunch())
                EnsureBattleArenaForLobbyLaunch(out _);

            VsArena.TournamentAiMode = false;
            VsArena.HumanP2Enabled = true;
            VsArena.LocalOwnedFaction = isHost ? 1 : 2;

            EnsureFallbackDraftIfEmpty(ref p1, ref p2);

            bool canceled = EmitLobbyLaunchEvent(effectiveMode, roomCode, localSeat, isHost, effectiveArena, p1, p2);

            // Share local player's drafted retired-cat blobs over the WebSocket relay
            ulong[] ownedSquad = isHost ? p1 : p2;
            for (int i = 0; i < ownedSquad.Length; i++)
            {
                int catId = (int)ownedSquad[i];
                byte[]? blob = CatDatabase.ReadCatRawBlob(catId, out string catName);
                if (blob != null && blob.Length > 0)
                    VsTransport.SendCatBlob(ownedSquad[i], catName, blob);
            }

            if (hasDraft && !canceled && CombatHooks.LastTurnControl != 0 && (p1.Length > 0 || p2.Length > 0))
            {
                bool started = VsArena.StartMatch(p1, p2, effectiveMode, arenaPreset: effectiveArena);
                SetBanner(readyBanner, BANNER_MATCH_ALERT);
                SetStatus(started
                    ? $"Online match active (Room {roomCode}, Seat {localSeat}): {VsArena.GetStateSummary()}"
                    : $"{readyBanner} — Enter Combat Debug or Battle to start!");
            }
            else if (hasDraft && CombatHooks.LastTurnControl == 0)
            {
                SetBanner(readyBanner, BANNER_MATCH_ALERT);
                SetStatus($"{readyBanner} — Enter Combat Debug or a Battle, then click Launch VS Match.");
            }
        }

        if (VsHooks.HasMainThreadTick || InGameMenu.HasDirector)
            InGameMenu.EnqueueOnGameThread(ExecuteOnlineReadyOnMainThread);
        else
            ExecuteOnlineReadyOnMainThread();
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnLobbyAction(byte* actionUtf8)
    {
        if (actionUtf8 == null) return;
        string? action = Marshal.PtrToStringUTF8((nint)actionUtf8);
        if (string.IsNullOrWhiteSpace(action)) return;

        ModTheMewCore.Log($"[Lobby] Action requested: '{action}'");

        if (string.Equals(action, "rematch", StringComparison.OrdinalIgnoreCase))
        {
            void RunRematch()
            {
                bool ok = VsArena.Rematch();
                SetStatus(ok ? $"Rematch active: {VsArena.GetStateSummary()}" : "Rematch unavailable (launch a VS match in combat first).");
            }
            if (VsHooks.HasMainThreadTick) VsHooks.EnqueueMainThread(RunRematch);
            else RunRematch();
        }
        else if (string.Equals(action, "clear_arena", StringComparison.OrdinalIgnoreCase))
        {
            void RunClear()
            {
                int removed = VsArena.ClearArena(preserveVsCats: false);
                SetStatus($"Cleared {removed} unit(s) from arena.");
            }
            if (VsHooks.HasMainThreadTick) VsHooks.EnqueueMainThread(RunClear);
            else RunClear();
        }
        else if (string.Equals(action, "cancel_queue", StringComparison.OrdinalIgnoreCase))
        {
            ClearPendingOnlineDraft();
            MatchmakerClient.CancelQueue();
            if (MatchmakerClient.IsConnected && !MatchmakerClient.HasRemotePeer)
                MatchmakerClient.Disconnect();
            SetBanner("", BANNER_NONE);
            SetStatus("Matchmaking queue canceled.");
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnLobbyRefresh()
    {
        RefreshRoster();
    }

    private static ulong[] ExtractIdArray(Dictionary<string, object?> payload, string key)
    {
        if (!payload.TryGetValue(key, out object? raw) || raw is not List<object?> list || list.Count == 0)
            return Array.Empty<ulong>();

        var ids = new List<ulong>(list.Count);
        for (int i = 0; i < list.Count; i++)
        {
            switch (list[i])
            {
                case int iv when iv >= 0:
                    ids.Add((ulong)iv);
                    break;
                case long lv when lv >= 0:
                    ids.Add((ulong)lv);
                    break;
                case double dv when dv >= 0:
                    ids.Add((ulong)dv);
                    break;
                case string sv when ulong.TryParse(sv.Trim(), out ulong parsed):
                    ids.Add(parsed);
                    break;
            }
        }
        return ids.ToArray();
    }

    private static void ParseEndpoint(string raw, string defHost, int defPort, out string host, out int port)
    {
        host = defHost;
        port = defPort;
        if (string.IsNullOrWhiteSpace(raw)) return;

        string s = raw.Trim();
        int colon = s.LastIndexOf(':');
        if (colon > 0 && colon + 1 < s.Length)
        {
            host = s.Substring(0, colon).Trim();
            if (!int.TryParse(s.Substring(colon + 1).Trim(), out port) || port <= 0 || port > 65535)
                port = defPort;
        }
        else
        {
            host = s;
        }
    }

    private static bool NeedsBattleArenaForLobbyLaunch()
    {
        if (CombatHooks.LastTurnControl == 0)
            return true;
        if (InGameMenu.HasDirector && !string.Equals(InGameMenu.ActiveScene, "Battle", StringComparison.Ordinal))
            return true;
        return false;
    }

    private static bool EnsureBattleArenaForLobbyLaunch(out string error)
    {
        error = "";
        if (!NeedsBattleArenaForLobbyLaunch())
            return true;

        if (InGameMenu.IsOnGameThread)
            return InGameMenu.EnsureVsBattleArenaOnGameThread(out _, out error);

        return InGameMenu.OpenVsArenaNow(showLobby: false, out error);
    }

    private static void StagePendingOnlineDraft(ulong[] p1, ulong[] p2, string? arena)
    {
        lock (_draftLock)
        {
            _hasPendingOnlineDraft = true;
            _pendingP1 = p1 ?? Array.Empty<ulong>();
            _pendingP2 = p2 ?? Array.Empty<ulong>();
            _pendingArena = arena;
        }
    }

    private static void ClearPendingOnlineDraft()
    {
        lock (_draftLock)
        {
            _hasPendingOnlineDraft = false;
            _pendingP1 = Array.Empty<ulong>();
            _pendingP2 = Array.Empty<ulong>();
            _pendingArena = null;
        }
    }

    private static void EnsureFallbackDraftIfEmpty(ref ulong[] p1, ref ulong[] p2)
    {
        if ((p1 != null && p1.Length > 0) || (p2 != null && p2.Length > 0))
            return;

        try
        {
            var retired = CatDatabase.ReadRetiredCats();
            if (retired.Count >= 4)
            {
                p1 = new[] { (ulong)(uint)retired[0].Id, (ulong)(uint)retired[2].Id };
                p2 = new[] { (ulong)(uint)retired[1].Id, (ulong)(uint)retired[3].Id };
            }
            else if (retired.Count >= 2)
            {
                p1 = new[] { (ulong)(uint)retired[0].Id };
                p2 = new[] { (ulong)(uint)retired[1].Id };
            }
        }
        catch { }
    }

    private static bool EmitLobbyLaunchEvent(
        string mode,
        string roomCode,
        int seat,
        bool isHost,
        string arena,
        ulong[] p1,
        ulong[] p2)
    {
        try
        {
            bool canceled = LuaEngine.DispatchHookPrefix("vs.lobby_launch", ctx =>
            {
                ctx["mode"] = mode;
                ctx["roomCode"] = roomCode;
                ctx["seat"] = seat;
                ctx["isHost"] = isHost;
                ctx["arena"] = arena;
                ctx["serverUrl"] = MatchmakerClient.GetServerUrl();

                var p1Tbl = new Table(ctx.OwnerScript);
                for (int i = 0; i < p1.Length; i++)
                    p1Tbl[i + 1] = (double)p1[i];
                ctx["p1"] = p1Tbl;

                var p2Tbl = new Table(ctx.OwnerScript);
                for (int i = 0; i < p2.Length; i++)
                    p2Tbl[i + 1] = (double)p2[i];
                ctx["p2"] = p2Tbl;
            }, out Table? hookCtx);

            if (!canceled)
                LuaEngine.DispatchHookPostfix("vs.lobby_launch", hookCtx);
            return canceled;
        }
        catch
        {
            return false;
        }
    }

    private static bool StartsWithUrlScheme(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return false;
        string s = raw.Trim();
        return s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
               s.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
               s.StartsWith("ws://", StringComparison.OrdinalIgnoreCase) ||
               s.StartsWith("wss://", StringComparison.OrdinalIgnoreCase);
    }

    private static string ResolveLocalPlayerName()
    {
        try
        {
            string? envName = Environment.GetEnvironmentVariable("MODTHEMEW_PLAYER_NAME");
            if (!string.IsNullOrWhiteSpace(envName))
                return MatchmakerClient.SanitizePlayerName(envName, "Player");
            string user = Environment.UserName;
            if (!string.IsNullOrWhiteSpace(user))
                return MatchmakerClient.SanitizePlayerName(user, "Player");
        }
        catch { }
        return "Player";
    }

    private static T SafeCall<T>(Func<T> fn, T fallback)
    {
        try { return fn(); } catch { return fallback; }
    }
}
