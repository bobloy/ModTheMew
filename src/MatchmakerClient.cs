using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace ModTheMew;

/// <summary>
/// NativeAOT-safe HTTP + RFC 6455 WebSocket Internet Matchmaking &amp; Relay Client.
/// Speaks the multi-protocol contract implemented by <c>server/matchmaker/</c>
/// (Cloudflare Workers + SQLite Durable Objects + <c>local_relay.mjs</c>).
///
/// Zero reflection: uses only <see cref="JsonDocument"/> and <see cref="Utf8JsonWriter"/>.
/// Sends a standard browser-compatible <c>User-Agent</c> header on every HTTP and WebSocket
/// upgrade request so Cloudflare Browser Integrity Check (<c>browser_check: "on"</c>) and
/// <c>https://</c> -&gt; <c>wss://</c> upgrades pass cleanly.
/// </summary>
public static class MatchmakerClient
{
    public const string DefaultProductionServerUrl = "https://mp.mewvoice.com";
    public const string DefaultLocalServerUrl      = "http://127.0.0.1:19480";
    public const string DefaultProtocol            = "modthemew";
    public const string DefaultGameVersion         = "v1.1";
    public const string DefaultMode                = "vs_1v1";
    public const string DefaultArena               = "open_pit";
    public const string DefaultUserAgent           = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) ModTheMew/0.11.0";

    public const int MaxPayloadBytes = 256 * 1024; // Matches VsTransport.MaxFrameBytes & protocol.ts MAX_WS_PAYLOAD_BYTES
    public const int MaxWsWireBytes  = 360 * 1024; // Matches protocol.ts MAX_WS_WIRE_BYTES (base64 + JSON envelope)
    public const int MaxMsgTypeBytes = 128;
    public const int PollIntervalMs  = 750;
    public const int PingIntervalMs  = 25_000;

    private const string RoomCodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    public sealed class PeerInfo
    {
        public int Seat;
        public string PlayerName = "";
        public bool Host;
    }

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly object _lock = new();
    private static readonly SemaphoreSlim _sendLock = new(1, 1);
    private static readonly HttpClient _http = CreateHttpClient();

    private static string _serverUrl = ResolveInitialServerUrl();
    private static string _gameVersion = DefaultGameVersion;
    private static long _sessionGen;

    private static CancellationTokenSource? _queueCts;
    private static CancellationTokenSource? _wsCts;
    private static ClientWebSocket? _ws;

    private static bool _isQueuing;
    private static bool _isConnected;
    private static bool _isHost;
    private static bool _isSpectator;
    private static int _localSeat;
    private static int _maxPlayers = 2;
    private static int _spectatorCount;
    private static string _roomCode = "";
    private static string _activeProtocol = DefaultProtocol;
    private static string _activeMode = DefaultMode;
    private static string _activeArena = DefaultArena;
    private static string _activeTicketId = "";
    private static string _activeToken = "";
    private static string _playerName = "Player";
    private static string _lastError = "";
    private static long _lastPongTick;

    private static readonly List<PeerInfo> _peers = new();
    private static readonly HashSet<int> _connectedRemoteSeats = new();
    private static bool _notifiedLobbyMatchReady;

    // ── Public State Accessors ───────────────────────────────────────

    public static bool IsConnected
    {
        get
        {
            lock (_lock)
                return _isConnected && _ws != null && _ws.State == WebSocketState.Open;
        }
    }

    public static bool IsQueuing
    {
        get { lock (_lock) return _isQueuing; }
    }

    public static bool IsHost
    {
        get { lock (_lock) return _isHost; }
    }

    public static bool IsSpectator
    {
        get { lock (_lock) return _isConnected && _isSpectator; }
    }

    public static int SpectatorCount
    {
        get { lock (_lock) return _isConnected ? _spectatorCount : 0; }
    }

    public static int LocalSeat
    {
        get { lock (_lock) return _localSeat; }
    }

    public static string RoomCode
    {
        get { lock (_lock) return _roomCode; }
    }

    public static int PeerCount
    {
        get { lock (_lock) return _isConnected ? Math.Max(1, _peers.Count) : 0; }
    }

    public static bool HasRemotePeer
    {
        get { lock (_lock) return _isConnected && _connectedRemoteSeats.Count > 0; }
    }

    public static string ActiveProtocol
    {
        get { lock (_lock) return _activeProtocol; }
    }

    public static string ActiveMode
    {
        get { lock (_lock) return _activeMode; }
    }

    public static string ActiveArena
    {
        get { lock (_lock) return _activeArena; }
    }

    public static string ActiveTicketId
    {
        get { lock (_lock) return _activeTicketId; }
    }

    public static string LastError
    {
        get { lock (_lock) return _lastError; }
    }

    public static void SetServerUrl(string url)
    {
        if (TryNormalizeServerUrl(url, out string normalized))
        {
            lock (_lock)
            {
                _serverUrl = normalized;
            }
            ModTheMewCore.Log($"[Matchmaker] Server URL set to {normalized}");
        }
    }

    public static string GetServerUrl()
    {
        lock (_lock) return _serverUrl;
    }

    public static void SetGameVersion(string gameVersion)
    {
        string norm = NormalizeGameVersion(gameVersion);
        lock (_lock) _gameVersion = norm;
    }

    public static string GetGameVersion()
    {
        lock (_lock) return _gameVersion;
    }

    public static string GetStatusJson()
    {
        string serverUrl, roomCode, protocol, mode, arena, gameVer, ticketId, lastErr;
        bool connected, queuing, hasPeer, isHost, isSpectator;
        int seat, peerCount, maxPlayers, spectatorCount;
        PeerInfo[] peersCopy;

        lock (_lock)
        {
            serverUrl = _serverUrl;
            connected = _isConnected && _ws != null && _ws.State == WebSocketState.Open;
            queuing = _isQueuing;
            hasPeer = connected && _connectedRemoteSeats.Count > 0;
            isHost = _isHost;
            isSpectator = connected && _isSpectator;
            seat = _localSeat;
            roomCode = _roomCode;
            peerCount = connected ? (_isSpectator ? _peers.Count : Math.Max(1, _peers.Count)) : 0;
            maxPlayers = _maxPlayers;
            spectatorCount = connected ? _spectatorCount : 0;
            protocol = _activeProtocol;
            mode = _activeMode;
            arena = _activeArena;
            gameVer = _gameVersion;
            ticketId = _activeTicketId;
            lastErr = _lastError;
            peersCopy = _peers.ToArray();
        }

        var buf = new ArrayBufferWriter<byte>(448);
        using (var w = new Utf8JsonWriter(buf))
        {
            w.WriteStartObject();
            w.WriteBoolean("ok", true);
            w.WriteString("serverUrl", serverUrl);
            w.WriteBoolean("isConnected", connected);
            w.WriteBoolean("isQueuing", queuing);
            w.WriteBoolean("hasRemotePeer", hasPeer);
            w.WriteBoolean("isHost", isHost);
            w.WriteBoolean("isSpectator", isSpectator);
            w.WriteNumber("localSeat", seat);
            w.WriteString("roomCode", roomCode);
            w.WriteNumber("peerCount", peerCount);
            w.WriteNumber("maxPlayers", maxPlayers);
            w.WriteNumber("spectatorCount", spectatorCount);
            w.WriteString("protocol", protocol);
            w.WriteString("mode", mode);
            w.WriteString("arena", arena);
            w.WriteString("gameVersion", gameVer);
            w.WriteString("contentHash", ClassRegistry.ContentHash);
            w.WriteStartArray("customClasses");
            foreach (var cls in ClassRegistry.GetCustomClasses())
                w.WriteStringValue(cls);
            w.WriteEndArray();
            w.WriteString("ticketId", ticketId);
            w.WriteString("lastError", lastErr);
            w.WriteStartArray("peers");
            for (int i = 0; i < peersCopy.Length; i++)
            {
                w.WriteStartObject();
                w.WriteNumber("seat", peersCopy[i].Seat);
                w.WriteString("playerName", peersCopy[i].PlayerName);
                w.WriteBoolean("host", peersCopy[i].Host);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
            w.Flush();
        }
        return Encoding.UTF8.GetString(buf.WrittenSpan);
    }

    // ── Public Matchmaking & Room Operations ─────────────────────────

    /// <summary>Query <c>GET /api/health</c> and return raw NativeAOT-safe JSON.</summary>
    public static string CheckHealthJson(string? serverUrl = null)
    {
        string baseUrl = ResolveEffectiveServerUrl(serverUrl, persistOverride: false);
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            var (status, body) = SendHttpAsync(HttpMethod.Get, $"{baseUrl}/api/health", null, DefaultProtocol, cts.Token)
                .ConfigureAwait(false).GetAwaiter().GetResult();
            if (status >= 200 && status < 300 && !string.IsNullOrWhiteSpace(body))
                return body;
            return BuildSimpleErrorJson($"Health check failed (HTTP {status})");
        }
        catch (Exception ex)
        {
            return BuildSimpleErrorJson(ex.Message);
        }
    }

    /// <summary>
    /// Start asynchronous Quick Match (<c>POST /api/matchmake</c> -&gt; <c>GET /api/matchmake/{ticketId}</c>
    /// every ~750ms -&gt; automatic WebSocket upgrade + Lobby status/banner + VS/Co-op handshake).
    /// </summary>
    public static bool QuickMatch(
        string mode,
        string arena,
        string playerName,
        string? serverUrl = null,
        string protocol = DefaultProtocol)
    {
        string baseUrl = ResolveEffectiveServerUrl(serverUrl, persistOverride: !string.IsNullOrWhiteSpace(serverUrl));
        string cleanProto = NormalizeProtocol(protocol);
        string cleanMode = NormalizeMode(mode, cleanProto);
        string cleanArena = NormalizeArena(arena);
        string cleanPlayer = SanitizePlayerName(playerName, "Player");
        string gameVer = GetGameVersion();

        VsTransport.DisconnectTcpOnly();
        long gen = ResetSessionState(isQueuing: true, cleanProto, cleanMode, cleanArena, cleanPlayer, out var queueCts);

        LobbyBridge.SetBanner("Searching for opponent...", LobbyBridge.BANNER_MATCH_ALERT);
        LobbyBridge.SetStatus($"Searching for opponent ({cleanMode}, {cleanArena}) on {baseUrl}...");

        Task.Run(() => QuickMatchLoopAsync(gen, baseUrl, cleanProto, cleanMode, cleanArena, gameVer, cleanPlayer, queueCts.Token));
        return true;
    }

    /// <summary>
    /// Create a new hosted room (<c>POST /api/rooms</c>), connect as Seat 1 over WebSocket,
    /// update the Lobby Room Code &amp; banner, and return the 4-character Room Code (or <c>""</c> on failure).
    /// </summary>
    public static string CreateRoom(
        string mode,
        string arena,
        string playerName,
        int maxPlayers = 2,
        bool isPublic = true,
        string? serverUrl = null,
        string protocol = DefaultProtocol,
        bool allowSpectators = true)
    {
        string baseUrl = ResolveEffectiveServerUrl(serverUrl, persistOverride: !string.IsNullOrWhiteSpace(serverUrl));
        string cleanProto = NormalizeProtocol(protocol);
        string cleanMode = NormalizeMode(mode, cleanProto);
        string cleanArena = NormalizeArena(arena);
        string cleanHost = SanitizePlayerName(playerName, "Host");
        int clampedMax = Math.Clamp(maxPlayers, 2, 4);
        string gameVer = GetGameVersion();

        VsTransport.DisconnectTcpOnly();
        long gen = ResetSessionState(isQueuing: false, cleanProto, cleanMode, cleanArena, cleanHost, out var sessionCts);

        try
        {
            string contentHash = ClassRegistry.ContentHash;
            string[] customClasses = ClassRegistry.GetCustomClasses();
            byte[] reqJson = BuildJsonBytes(w =>
            {
                w.WriteStartObject();
                w.WriteString("protocol", cleanProto);
                w.WriteString("mode", cleanMode);
                w.WriteString("arena", cleanArena);
                w.WriteString("hostName", cleanHost);
                w.WriteNumber("maxPlayers", clampedMax);
                w.WriteBoolean("isPublic", isPublic);
                w.WriteBoolean("allowSpectators", allowSpectators);
                w.WriteString("gameVersion", gameVer);
                w.WriteString("contentHash", contentHash);
                if (customClasses.Length > 0)
                {
                    w.WriteStartArray("customClasses");
                    foreach (var cls in customClasses) w.WriteStringValue(cls);
                    w.WriteEndArray();
                }
                w.WriteEndObject();
            });

            using var httpCts = CancellationTokenSource.CreateLinkedTokenSource(sessionCts.Token);
            httpCts.CancelAfter(TimeSpan.FromSeconds(12));

            var (status, body) = SendHttpAsync(HttpMethod.Post, $"{baseUrl}/api/rooms", reqJson, cleanProto, httpCts.Token)
                .ConfigureAwait(false).GetAwaiter().GetResult();

            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
            var root = doc.RootElement;

            if (status < 200 || status >= 300)
            {
                string err = ExtractErrorMessage(root, status);
                RecordSessionError(gen, $"CreateRoom failed: {err}");
                return "";
            }

            string roomCode = GetJsonString(root, "roomCode").Trim().ToUpperInvariant();
            string wsPath = GetJsonString(root, "wsPath");
            string token = GetJsonString(root, "hostToken");
            if (string.IsNullOrEmpty(token))
                token = GetJsonString(root, "token");
            int seat = GetJsonInt(root, "seat", 1);
            bool host = GetJsonBool(root, "host", true);
            int serverMax = GetJsonInt(root, "maxPlayers", clampedMax);

            if (string.IsNullOrEmpty(roomCode) || string.IsNullOrEmpty(wsPath))
            {
                RecordSessionError(gen, "CreateRoom response missing roomCode or wsPath");
                return "";
            }

            lock (_lock)
            {
                if (gen != _sessionGen) return "";
                _roomCode = roomCode;
                _localSeat = seat;
                _isHost = host;
                _maxPlayers = serverMax;
                _activeToken = token;
            }

            LobbyBridge.SetRoomCode(roomCode);
            LobbyBridge.SetBanner($"ROOM CODE: {roomCode} — Share with opponent!", LobbyBridge.BANNER_MATCH_ALERT);
            LobbyBridge.SetStatus($"Room {roomCode} created (Seat 1 / Host). Waiting for opponent...");

            bool wsOk = ConnectWebSocketAsync(gen, baseUrl, wsPath, cleanProto, sessionCts)
                .ConfigureAwait(false).GetAwaiter().GetResult();
            if (!wsOk)
            {
                // Clean up unconnected room on the server best-effort using hostToken
                _ = Task.Run(() => TryLeaveRoomBestEffortAsync(baseUrl, roomCode, cleanProto, token));
                return "";
            }

            ModTheMewCore.Log($"[Matchmaker] Created room {roomCode} ({cleanProto}/{cleanMode}/{cleanArena}, public={isPublic}) on {baseUrl}");
            return roomCode;
        }
        catch (Exception ex)
        {
            RecordSessionError(gen, $"CreateRoom error: {ex.Message}");
            return "";
        }
    }

    /// <summary>
    /// Join an existing 4-character Room Code (<c>POST /api/rooms/{code}/join</c>) and connect WebSocket.
    /// </summary>
    public static bool JoinRoom(
        string roomCode,
        string playerName,
        string? serverUrl = null,
        string protocol = DefaultProtocol)
    {
        if (!TryNormalizeRoomCode(roomCode, out string cleanCode))
        {
            SetLastError($"Invalid 4-character room code: '{roomCode}'");
            ModTheMewCore.Log($"[Matchmaker] JoinRoom rejected invalid code '{roomCode}'");
            return false;
        }

        string baseUrl = ResolveEffectiveServerUrl(serverUrl, persistOverride: !string.IsNullOrWhiteSpace(serverUrl));
        string cleanProto = NormalizeProtocol(protocol);
        string cleanPlayer = SanitizePlayerName(playerName, "Guest");
        string gameVer = GetGameVersion();

        VsTransport.DisconnectTcpOnly();
        long gen = ResetSessionState(isQueuing: false, cleanProto, DefaultMode, DefaultArena, cleanPlayer, out var sessionCts);

        try
        {
            string contentHash = ClassRegistry.ContentHash;
            byte[] reqJson = BuildJsonBytes(w =>
            {
                w.WriteStartObject();
                w.WriteString("playerName", cleanPlayer);
                w.WriteString("protocol", cleanProto);
                w.WriteString("gameVersion", gameVer);
                w.WriteString("contentHash", contentHash);
                w.WriteEndObject();
            });

            using var httpCts = CancellationTokenSource.CreateLinkedTokenSource(sessionCts.Token);
            httpCts.CancelAfter(TimeSpan.FromSeconds(12));

            var (status, body) = SendHttpAsync(HttpMethod.Post, $"{baseUrl}/api/rooms/{cleanCode}/join", reqJson, cleanProto, httpCts.Token)
                .ConfigureAwait(false).GetAwaiter().GetResult();

            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
            var root = doc.RootElement;

            if (status < 200 || status >= 300)
            {
                string err = ExtractErrorMessage(root, status);
                RecordSessionError(gen, $"JoinRoom({cleanCode}) failed: {err}");
                return false;
            }

            string joinedCode = GetJsonString(root, "roomCode", cleanCode).Trim().ToUpperInvariant();
            string wsPath = GetJsonString(root, "wsPath");
            int seat = GetJsonInt(root, "seat", 2);
            bool host = GetJsonBool(root, "host", false);
            string serverMode = GetJsonString(root, "mode", DefaultMode);
            string serverArena = GetJsonString(root, "arena", DefaultArena);

            if (string.IsNullOrEmpty(wsPath))
            {
                RecordSessionError(gen, $"JoinRoom({cleanCode}) response missing wsPath");
                return false;
            }

            lock (_lock)
            {
                if (gen != _sessionGen) return false;
                _roomCode = joinedCode;
                _localSeat = seat;
                _isHost = host;
                _activeMode = serverMode;
                _activeArena = serverArena;
            }

            LobbyBridge.SetRoomCode(joinedCode);

            bool wsOk = ConnectWebSocketAsync(gen, baseUrl, wsPath, cleanProto, sessionCts)
                .ConfigureAwait(false).GetAwaiter().GetResult();
            if (!wsOk)
                return false;

            ModTheMewCore.Log($"[Matchmaker] Joined room {joinedCode} as Seat {seat} ({cleanProto}/{serverMode}/{serverArena}) on {baseUrl}");
            return true;
        }
        catch (Exception ex)
        {
            RecordSessionError(gen, $"JoinRoom({cleanCode}) error: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Join an existing 4-character Room Code as a read-only spectator (<c>POST /api/rooms/{code}/spectate</c>)
    /// without occupying a player seat or allowing outbound gameplay relay frames.
    /// </summary>
    public static bool SpectateRoom(
        string roomCode,
        string spectatorName = "Spectator",
        string? serverUrl = null,
        string protocol = DefaultProtocol)
    {
        if (!TryNormalizeRoomCode(roomCode, out string cleanCode))
        {
            SetLastError($"Invalid 4-character room code: '{roomCode}'");
            return false;
        }

        string baseUrl = ResolveEffectiveServerUrl(serverUrl, persistOverride: !string.IsNullOrWhiteSpace(serverUrl));
        string cleanProto = NormalizeProtocol(protocol);
        string cleanName = SanitizePlayerName(spectatorName, "Spectator");
        string gameVer = GetGameVersion();

        VsTransport.DisconnectTcpOnly();
        long gen = ResetSessionState(isQueuing: false, cleanProto, DefaultMode, DefaultArena, cleanName, out var sessionCts);

        try
        {
            byte[] reqJson = BuildJsonBytes(w =>
            {
                w.WriteStartObject();
                w.WriteString("playerName", cleanName);
                w.WriteString("protocol", cleanProto);
                w.WriteString("gameVersion", gameVer);
                w.WriteEndObject();
            });

            using var httpCts = CancellationTokenSource.CreateLinkedTokenSource(sessionCts.Token);
            httpCts.CancelAfter(TimeSpan.FromSeconds(12));

            var (status, body) = SendHttpAsync(
                    HttpMethod.Post,
                    $"{baseUrl}/api/rooms/{cleanCode}/spectate",
                    reqJson,
                    cleanProto,
                    httpCts.Token)
                .ConfigureAwait(false).GetAwaiter().GetResult();

            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
            var root = doc.RootElement;
            if (status < 200 || status >= 300)
            {
                string err = ExtractErrorMessage(root, status);
                RecordSessionError(gen, $"SpectateRoom({cleanCode}) failed: {err}");
                return false;
            }

            string wsPath = GetJsonString(root, "wsPath");
            string serverMode = GetJsonString(root, "mode", DefaultMode);
            string serverArena = GetJsonString(root, "arena", DefaultArena);
            if (string.IsNullOrEmpty(wsPath))
            {
                RecordSessionError(gen, $"SpectateRoom({cleanCode}) response missing wsPath");
                return false;
            }

            lock (_lock)
            {
                if (gen != _sessionGen) return false;
                _roomCode = cleanCode;
                _localSeat = 0;
                _isHost = false;
                _isSpectator = true;
                _activeMode = serverMode;
                _activeArena = serverArena;
            }

            VsArena.LocalOwnedFaction = -1;
            LobbyBridge.SetRoomCode(cleanCode);
            LobbyBridge.SetBanner($"SPECTATING ROOM {cleanCode} (READ-ONLY)", LobbyBridge.BANNER_MATCH_ALERT);

            bool wsOk = ConnectWebSocketAsync(gen, baseUrl, wsPath, cleanProto, sessionCts)
                .ConfigureAwait(false).GetAwaiter().GetResult();
            if (!wsOk)
                return false;

            ModTheMewCore.Log($"[Matchmaker] Spectating room {cleanCode} as '{cleanName}' (read-only) on {baseUrl}");
            return true;
        }
        catch (Exception ex)
        {
            RecordSessionError(gen, $"SpectateRoom({cleanCode}) error: {ex.Message}");
            return false;
        }
    }

    // ── Shared-HP Raid Events & Online Tournament HTTP Helpers ───────

    private static string SendRawApiJson(
        HttpMethod method,
        string pathAndQuery,
        string? jsonBody,
        string? serverUrl,
        string protocol = DefaultProtocol)
    {
        string baseUrl = ResolveEffectiveServerUrl(serverUrl, persistOverride: false);
        string cleanProto = NormalizeProtocol(protocol);
        try
        {
            byte[]? bodyBytes = jsonBody == null ? null : Encoding.UTF8.GetBytes(jsonBody);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            var (status, respBody) = SendHttpAsync(method, $"{baseUrl}{pathAndQuery}", bodyBytes, cleanProto, cts.Token)
                .ConfigureAwait(false).GetAwaiter().GetResult();
            if (!string.IsNullOrWhiteSpace(respBody))
                return respBody;
            return BuildSimpleErrorJson($"HTTP {status}");
        }
        catch (Exception ex)
        {
            return BuildSimpleErrorJson(ex.Message);
        }
    }

    public static string CreateRaidJson(string requestJson, string? serverUrl = null, string protocol = DefaultProtocol)
        => SendRawApiJson(HttpMethod.Post, "/api/raids", string.IsNullOrWhiteSpace(requestJson) ? "{}" : requestJson, serverUrl, protocol);

    public static string ListRaidsJson(string? serverUrl = null, string protocol = DefaultProtocol)
    {
        string cleanProto = NormalizeProtocol(protocol);
        string gameVer = GetGameVersion();
        return SendRawApiJson(
            HttpMethod.Get,
            $"/api/raids?protocol={Uri.EscapeDataString(cleanProto)}&gameVersion={Uri.EscapeDataString(gameVer)}",
            null,
            serverUrl,
            cleanProto);
    }

    public static string GetRaidJson(string raidCode, string? serverUrl = null, string protocol = DefaultProtocol)
    {
        if (!TryNormalizeRoomCode(raidCode, out string clean))
            return BuildSimpleErrorJson($"Invalid raid code '{raidCode}'");
        return SendRawApiJson(HttpMethod.Get, $"/api/raids/{clean}", null, serverUrl, protocol);
    }

    public static string JoinRaidJson(string raidCode, string requestJson, string? serverUrl = null, string protocol = DefaultProtocol)
    {
        if (!TryNormalizeRoomCode(raidCode, out string clean))
            return BuildSimpleErrorJson($"Invalid raid code '{raidCode}'");
        return SendRawApiJson(
            HttpMethod.Post,
            $"/api/raids/{clean}/join",
            string.IsNullOrWhiteSpace(requestJson) ? "{}" : requestJson,
            serverUrl,
            protocol);
    }

    public static string ReportRaidDamageJson(string raidCode, string requestJson, string? serverUrl = null, string protocol = DefaultProtocol)
    {
        if (!TryNormalizeRoomCode(raidCode, out string clean))
            return BuildSimpleErrorJson($"Invalid raid code '{raidCode}'");
        return SendRawApiJson(
            HttpMethod.Post,
            $"/api/raids/{clean}/damage",
            string.IsNullOrWhiteSpace(requestJson) ? "{}" : requestJson,
            serverUrl,
            protocol);
    }

    public static string CloseRaidJson(string raidCode, string hostToken, string? serverUrl = null, string protocol = DefaultProtocol)
    {
        if (!TryNormalizeRoomCode(raidCode, out string clean))
            return BuildSimpleErrorJson($"Invalid raid code '{raidCode}'");
        string body = Encoding.UTF8.GetString(BuildLeaveRoomRequestBody(hostToken ?? ""));
        return SendRawApiJson(HttpMethod.Post, $"/api/raids/{clean}/close", body, serverUrl, protocol);
    }

    public static string CreateTournamentJson(string requestJson, string? serverUrl = null, string protocol = DefaultProtocol)
        => SendRawApiJson(HttpMethod.Post, "/api/tournaments", string.IsNullOrWhiteSpace(requestJson) ? "{}" : requestJson, serverUrl, protocol);

    public static string ListTournamentsJson(string? serverUrl = null, string protocol = DefaultProtocol)
    {
        string cleanProto = NormalizeProtocol(protocol);
        string gameVer = GetGameVersion();
        return SendRawApiJson(
            HttpMethod.Get,
            $"/api/tournaments?protocol={Uri.EscapeDataString(cleanProto)}&gameVersion={Uri.EscapeDataString(gameVer)}",
            null,
            serverUrl,
            cleanProto);
    }

    public static string GetTournamentJson(string tournamentCode, string? serverUrl = null, string protocol = DefaultProtocol)
    {
        if (!TryNormalizeRoomCode(tournamentCode, out string clean))
            return BuildSimpleErrorJson($"Invalid tournament code '{tournamentCode}'");
        return SendRawApiJson(HttpMethod.Get, $"/api/tournaments/{clean}", null, serverUrl, protocol);
    }

    public static string JoinTournamentJson(string tournamentCode, string requestJson, string? serverUrl = null, string protocol = DefaultProtocol)
    {
        if (!TryNormalizeRoomCode(tournamentCode, out string clean))
            return BuildSimpleErrorJson($"Invalid tournament code '{tournamentCode}'");
        return SendRawApiJson(
            HttpMethod.Post,
            $"/api/tournaments/{clean}/join",
            string.IsNullOrWhiteSpace(requestJson) ? "{}" : requestJson,
            serverUrl,
            protocol);
    }

    public static string StartTournamentJson(string tournamentCode, string hostToken, string? serverUrl = null, string protocol = DefaultProtocol)
    {
        if (!TryNormalizeRoomCode(tournamentCode, out string clean))
            return BuildSimpleErrorJson($"Invalid tournament code '{tournamentCode}'");
        string body = Encoding.UTF8.GetString(BuildLeaveRoomRequestBody(hostToken ?? ""));
        return SendRawApiJson(HttpMethod.Post, $"/api/tournaments/{clean}/start", body, serverUrl, protocol);
    }

    public static string CreateTournamentMatchRoomJson(string tournamentCode, int matchId, string hostToken, string? serverUrl = null, string protocol = DefaultProtocol)
    {
        if (!TryNormalizeRoomCode(tournamentCode, out string clean))
            return BuildSimpleErrorJson($"Invalid tournament code '{tournamentCode}'");
        string body = Encoding.UTF8.GetString(BuildLeaveRoomRequestBody(hostToken ?? ""));
        return SendRawApiJson(HttpMethod.Post, $"/api/tournaments/{clean}/match/{matchId}/room", body, serverUrl, protocol);
    }

    public static string ReportTournamentMatchResultJson(string tournamentCode, int matchId, string requestJson, string? serverUrl = null, string protocol = DefaultProtocol)
    {
        if (!TryNormalizeRoomCode(tournamentCode, out string clean))
            return BuildSimpleErrorJson($"Invalid tournament code '{tournamentCode}'");
        return SendRawApiJson(
            HttpMethod.Post,
            $"/api/tournaments/{clean}/match/{matchId}/result",
            string.IsNullOrWhiteSpace(requestJson) ? "{}" : requestJson,
            serverUrl,
            protocol);
    }

    // ── Retired-Cat Prestige Gauntlet ("Elite Four") HTTP Helpers ────

    public static string UploadGauntletDefenderJson(string requestJson, string? serverUrl = null, string protocol = DefaultProtocol)
        => SendRawApiJson(HttpMethod.Post, "/api/gauntlet/defenders", string.IsNullOrWhiteSpace(requestJson) ? "{}" : requestJson, serverUrl, protocol);

    public static string ListGauntletDefendersJson(string? tier = null, string? serverUrl = null, string protocol = DefaultProtocol)
    {
        string cleanProto = NormalizeProtocol(protocol);
        string gameVer = GetGameVersion();
        var sb = new StringBuilder(128);
        sb.Append("/api/gauntlet/defenders?protocol=").Append(Uri.EscapeDataString(cleanProto))
          .Append("&gameVersion=").Append(Uri.EscapeDataString(gameVer));
        if (!string.IsNullOrWhiteSpace(tier))
            sb.Append("&tier=").Append(Uri.EscapeDataString(tier.Trim().ToLowerInvariant()));
        return SendRawApiJson(HttpMethod.Get, sb.ToString(), null, serverUrl, cleanProto);
    }

    public static string GetGauntletDefenderJson(string defenderCode, string? serverUrl = null, string protocol = DefaultProtocol)
    {
        if (!TryNormalizeRoomCode(defenderCode, out string clean))
            return BuildSimpleErrorJson($"Invalid defender code '{defenderCode}'");
        return SendRawApiJson(HttpMethod.Get, $"/api/gauntlet/defenders/{clean}", null, serverUrl, protocol);
    }

    public static string RemoveGauntletDefenderJson(string defenderCode, string ownerToken, string? serverUrl = null, string protocol = DefaultProtocol)
    {
        if (!TryNormalizeRoomCode(defenderCode, out string clean))
            return BuildSimpleErrorJson($"Invalid defender code '{defenderCode}'");
        byte[] bodyBytes = BuildJsonBytes(w =>
        {
            w.WriteStartObject();
            w.WriteString("ownerToken", ownerToken ?? "");
            w.WriteEndObject();
        });
        return SendRawApiJson(HttpMethod.Post, $"/api/gauntlet/defenders/{clean}/remove", Encoding.UTF8.GetString(bodyBytes), serverUrl, protocol);
    }

    public static string SetGauntletLiveDefenseJson(string defenderCode, string ownerToken, string? roomCode, string? serverUrl = null, string protocol = DefaultProtocol)
    {
        if (!TryNormalizeRoomCode(defenderCode, out string clean))
            return BuildSimpleErrorJson($"Invalid defender code '{defenderCode}'");
        byte[] bodyBytes = BuildJsonBytes(w =>
        {
            w.WriteStartObject();
            w.WriteString("ownerToken", ownerToken ?? "");
            if (string.IsNullOrWhiteSpace(roomCode))
                w.WriteNull("roomCode");
            else
                w.WriteString("roomCode", roomCode.Trim().ToUpperInvariant());
            w.WriteEndObject();
        });
        return SendRawApiJson(HttpMethod.Post, $"/api/gauntlet/defenders/{clean}/live", Encoding.UTF8.GetString(bodyBytes), serverUrl, protocol);
    }

    public static string StartGauntletRunJson(string requestJson, string? serverUrl = null, string protocol = DefaultProtocol)
        => SendRawApiJson(HttpMethod.Post, "/api/gauntlet/runs", string.IsNullOrWhiteSpace(requestJson) ? "{}" : requestJson, serverUrl, protocol);

    public static string GetGauntletRunJson(string runId, string? serverUrl = null, string protocol = DefaultProtocol)
    {
        if (string.IsNullOrWhiteSpace(runId))
            return BuildSimpleErrorJson("runId is required");
        return SendRawApiJson(HttpMethod.Get, $"/api/gauntlet/runs/{Uri.EscapeDataString(runId.Trim())}", null, serverUrl, protocol);
    }

    public static string ReportGauntletStageJson(string runId, string requestJson, string? serverUrl = null, string protocol = DefaultProtocol)
    {
        if (string.IsNullOrWhiteSpace(runId))
            return BuildSimpleErrorJson("runId is required");
        return SendRawApiJson(
            HttpMethod.Post,
            $"/api/gauntlet/runs/{Uri.EscapeDataString(runId.Trim())}/stage",
            string.IsNullOrWhiteSpace(requestJson) ? "{}" : requestJson,
            serverUrl,
            protocol);
    }

    /// <summary>
    /// List public lobbies (<c>GET /api/lobbies?protocol=...&amp;mode=...&amp;gameVersion=...</c>)
    /// as a NativeAOT-safe JSON string (<c>{"lobbies":[...]}</c>).
    /// </summary>
    public static string ListLobbiesJson(
        string? mode = null,
        string? serverUrl = null,
        string protocol = DefaultProtocol)
    {
        string baseUrl = ResolveEffectiveServerUrl(serverUrl, persistOverride: false);
        string cleanProto = NormalizeProtocol(protocol);
        string gameVer = GetGameVersion();

        var sb = new StringBuilder(128);
        sb.Append(baseUrl).Append("/api/lobbies?protocol=").Append(Uri.EscapeDataString(cleanProto));
        if (!string.IsNullOrWhiteSpace(mode))
        {
            string normMode = NormalizeMode(mode, cleanProto);
            sb.Append("&mode=").Append(Uri.EscapeDataString(normMode));
        }
        if (!string.IsNullOrWhiteSpace(gameVer))
        {
            sb.Append("&gameVersion=").Append(Uri.EscapeDataString(gameVer));
        }

        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var (status, body) = SendHttpAsync(HttpMethod.Get, sb.ToString(), null, cleanProto, cts.Token)
                .ConfigureAwait(false).GetAwaiter().GetResult();
            if (status >= 200 && status < 300 && !string.IsNullOrWhiteSpace(body))
                return body;
            return BuildLobbiesErrorJson($"HTTP {status}");
        }
        catch (Exception ex)
        {
            return BuildLobbiesErrorJson(ex.Message);
        }
    }

    /// <summary>
    /// Close/leave a room via <c>POST /api/rooms/{code}/leave</c> (authenticating with <c>hostToken</c>)
    /// and disconnect if local.
    /// </summary>
    public static bool LeaveRoom(string? roomCode = null, string? serverUrl = null, string? hostToken = null)
    {
        string targetCode;
        string effectiveHostToken;
        string proto;
        bool isLocalRoom;
        lock (_lock)
        {
            targetCode = string.IsNullOrWhiteSpace(roomCode) ? _roomCode : roomCode.Trim().ToUpperInvariant();
            isLocalRoom = !string.IsNullOrEmpty(_roomCode) &&
                string.Equals(_roomCode, targetCode, StringComparison.OrdinalIgnoreCase);
            effectiveHostToken = !string.IsNullOrWhiteSpace(hostToken)
                ? hostToken.Trim()
                : (isLocalRoom && _isHost ? _activeToken : "");
            proto = _activeProtocol;
        }
        if (!TryNormalizeRoomCode(targetCode, out string cleanCode))
            return false;

        string baseUrl = ResolveEffectiveServerUrl(serverUrl, persistOverride: false);
        try
        {
            if (string.IsNullOrWhiteSpace(effectiveHostToken))
                return false;

            return TryLeaveRoomBestEffortAsync(baseUrl, cleanCode, proto, effectiveHostToken)
                .ConfigureAwait(false).GetAwaiter().GetResult();
        }
        finally
        {
            if (isLocalRoom)
                Disconnect();
        }
    }

    /// <summary>Cancel an active Quick Match queue ticket (<c>POST /api/queue/cancel</c>) and stop polling.</summary>
    public static bool CancelQueue()
    {
        CancellationTokenSource? qCts;
        string ticketId;
        string baseUrl;
        string proto;
        bool wasQueuing;

        lock (_lock)
        {
            wasQueuing = _isQueuing;
            _isQueuing = false;
            qCts = _queueCts;
            _queueCts = null;
            ticketId = _activeTicketId;
            _activeTicketId = "";
            baseUrl = _serverUrl;
            proto = _activeProtocol;
            if (wasQueuing && !_isConnected)
                _sessionGen++;
        }

        try { qCts?.Cancel(); } catch { }
        try { qCts?.Dispose(); } catch { }

        if (!string.IsNullOrEmpty(ticketId))
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    byte[] req = BuildJsonBytes(w =>
                    {
                        w.WriteStartObject();
                        w.WriteString("ticketId", ticketId);
                        w.WriteEndObject();
                    });
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                    await SendHttpAsync(HttpMethod.Post, $"{baseUrl}/api/queue/cancel", req, proto, cts.Token).ConfigureAwait(false);
                }
                catch { }
            });
            ModTheMewCore.Log($"[Matchmaker] Canceled queue ticket {ticketId}");
        }

        return wasQueuing || !string.IsNullOrEmpty(ticketId);
    }

    /// <summary>Disconnect any active matchmaking queue or WebSocket relay session cleanly.</summary>
    public static void Disconnect()
    {
        CancelQueue();

        ClientWebSocket? ws;
        CancellationTokenSource? wsCts;
        string prevRoom;
        bool hadPeers;

        lock (_lock)
        {
            _sessionGen++;
            ws = _ws;
            _ws = null;
            wsCts = _wsCts;
            _wsCts = null;
            prevRoom = _roomCode;
            hadPeers = _connectedRemoteSeats.Count > 0;

            _isConnected = false;
            _isQueuing = false;
            _isHost = false;
            _isSpectator = false;
            _localSeat = 0;
            _spectatorCount = 0;
            _roomCode = "";
            _activeTicketId = "";
            _activeToken = "";
            _peers.Clear();
            _connectedRemoteSeats.Clear();
            _notifiedLobbyMatchReady = false;
        }

        if (ws != null)
        {
            try
            {
                if (ws.State == WebSocketState.Open || ws.State == WebSocketState.CloseReceived)
                {
                    using var closeCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(750));
                    ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "disconnect", closeCts.Token)
                        .ConfigureAwait(false).GetAwaiter().GetResult();
                }
            }
            catch { }
            try { ws.Abort(); } catch { }
            try { ws.Dispose(); } catch { }
        }

        try { wsCts?.Cancel(); } catch { }
        try { wsCts?.Dispose(); } catch { }

        if (hadPeers && !string.IsNullOrEmpty(prevRoom))
        {
            VsTransport.NotifyRelayDisconnected($"relay:{prevRoom}");
        }
        if (!string.IsNullOrEmpty(prevRoom))
        {
            ModTheMewCore.Log($"[Matchmaker] Disconnected from relay room {prevRoom}");
        }
    }

    // ── Outbound WebSocket Relay Framing ─────────────────────────────

    public static bool SendRelayJson(string msgType, string jsonPayload, int toSeat = 0)
    {
        if (IsSpectator)
        {
            ModTheMewCore.Log("[Matchmaker] SendRelayJson blocked: spectator connections are read-only");
            return false;
        }
        if (!IsValidMessageType(msgType, out string typeErr))
        {
            ModTheMewCore.Log($"[Matchmaker] SendRelayJson rejected type: {typeErr}");
            return false;
        }

        string text = jsonPayload ?? "";
        int payloadBytes = StrictUtf8.GetByteCount(text);
        if (payloadBytes > MaxPayloadBytes)
        {
            ModTheMewCore.Log($"[Matchmaker] SendRelayJson rejected oversized payload ({payloadBytes} B > {MaxPayloadBytes} B)");
            return false;
        }

        int targetSeat = Math.Max(0, toSeat);
        byte[] frameBytes = BuildJsonBytes(w =>
        {
            w.WriteStartObject();
            w.WriteString("op", "relay");
            w.WriteString("type", msgType);
            w.WriteString("payload", text);
            w.WriteBoolean("isBinary", false);
            w.WriteString("encoding", "utf8");
            w.WriteNumber("toSeat", targetSeat);
            w.WriteEndObject();
        });

        return SendWsTextFrame(frameBytes);
    }

    public static bool SendRelayBinary(string msgType, byte[] data, int toSeat = 0)
        => SendRelayBinary(msgType, data == null ? ReadOnlySpan<byte>.Empty : data.AsSpan(), toSeat);

    public static bool SendRelayBinary(string msgType, ReadOnlySpan<byte> data, int toSeat = 0)
    {
        if (IsSpectator)
        {
            ModTheMewCore.Log("[Matchmaker] SendRelayBinary blocked: spectator connections are read-only");
            return false;
        }
        if (!IsValidMessageType(msgType, out string typeErr))
        {
            ModTheMewCore.Log($"[Matchmaker] SendRelayBinary rejected type: {typeErr}");
            return false;
        }
        if (data.Length > MaxPayloadBytes)
        {
            ModTheMewCore.Log($"[Matchmaker] SendRelayBinary rejected oversized payload ({data.Length} B > {MaxPayloadBytes} B)");
            return false;
        }

        string b64 = data.IsEmpty ? "" : Convert.ToBase64String(data);
        int targetSeat = Math.Max(0, toSeat);

        byte[] frameBytes = BuildJsonBytes(w =>
        {
            w.WriteStartObject();
            w.WriteString("op", "relay");
            w.WriteString("type", msgType);
            w.WriteString("payload", b64);
            w.WriteBoolean("isBinary", true);
            w.WriteString("encoding", "base64");
            w.WriteNumber("toSeat", targetSeat);
            w.WriteEndObject();
        });

        return SendWsTextFrame(frameBytes);
    }

    // ── Background QuickMatch Loop ───────────────────────────────────

    private static async Task QuickMatchLoopAsync(
        long gen,
        string baseUrl,
        string protocol,
        string mode,
        string arena,
        string gameVersion,
        string playerName,
        CancellationToken ct)
    {
        try
        {
            string contentHash = ClassRegistry.ContentHash;
            string[] customClasses = ClassRegistry.GetCustomClasses();
            byte[] reqJson = BuildJsonBytes(w =>
            {
                w.WriteStartObject();
                w.WriteString("protocol", protocol);
                w.WriteString("mode", mode);
                w.WriteString("arena", arena);
                w.WriteString("gameVersion", gameVersion);
                w.WriteString("contentHash", contentHash);
                if (customClasses.Length > 0)
                {
                    w.WriteStartArray("customClasses");
                    foreach (var cls in customClasses) w.WriteStringValue(cls);
                    w.WriteEndArray();
                }
                w.WriteString("playerName", playerName);
                w.WriteEndObject();
            });

            var (status, body) = await SendHttpAsync(HttpMethod.Post, $"{baseUrl}/api/matchmake", reqJson, protocol, ct).ConfigureAwait(false);
            if (ct.IsCancellationRequested || !IsGenerationCurrent(gen))
                return;

            using var initDoc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
            var initRoot = initDoc.RootElement;
            if (status < 200 || status >= 300)
            {
                string err = ExtractErrorMessage(initRoot, status);
                RecordSessionError(gen, $"Matchmake failed: {err}", notifyLobby: true);
                return;
            }

            string mmStatus = GetJsonString(initRoot, "status");
            if (string.Equals(mmStatus, "matched", StringComparison.OrdinalIgnoreCase))
            {
                await CompleteQuickMatchPairAsync(gen, baseUrl, protocol, initRoot).ConfigureAwait(false);
                return;
            }

            if (!string.Equals(mmStatus, "queued", StringComparison.OrdinalIgnoreCase))
            {
                RecordSessionError(gen, $"Unexpected matchmake status '{mmStatus}'", notifyLobby: true);
                return;
            }

            string ticketId = GetJsonString(initRoot, "ticketId");
            string pollPath = GetJsonString(initRoot, "pollPath");
            if (string.IsNullOrEmpty(ticketId))
            {
                RecordSessionError(gen, "Matchmake queued response missing ticketId", notifyLobby: true);
                return;
            }
            if (string.IsNullOrEmpty(pollPath))
                pollPath = $"/api/matchmake/{Uri.EscapeDataString(ticketId)}";
            else if (!pollPath.StartsWith('/'))
                pollPath = "/" + pollPath;

            lock (_lock)
            {
                if (gen != _sessionGen) return;
                _activeTicketId = ticketId;
            }

            ModTheMewCore.Log($"[Matchmaker] Queued QuickMatch ticket={ticketId} ({protocol}/{mode}/{arena}/{gameVersion})");
            LobbyBridge.SetBanner("Searching for opponent...", LobbyBridge.BANNER_MATCH_ALERT);
            LobbyBridge.SetStatus($"Searching for opponent ({mode}, {arena})... Click Cancel Queue to abort.");

            long deadline = Environment.TickCount64 + 300_000; // 5-minute client poll cap
            while (!ct.IsCancellationRequested && IsGenerationCurrent(gen) && Environment.TickCount64 < deadline)
            {
                await Task.Delay(PollIntervalMs, ct).ConfigureAwait(false);
                if (ct.IsCancellationRequested || !IsGenerationCurrent(gen))
                    return;

                var (pollHttpStatus, pollBody) = await SendHttpAsync(
                    HttpMethod.Get,
                    $"{baseUrl}{pollPath}",
                    null,
                    protocol,
                    ct).ConfigureAwait(false);

                if (ct.IsCancellationRequested || !IsGenerationCurrent(gen))
                    return;

                if (pollHttpStatus == 404)
                {
                    RecordSessionError(gen, "Matchmaking ticket expired or was canceled", notifyLobby: true);
                    return;
                }

                using var pollDoc = JsonDocument.Parse(string.IsNullOrWhiteSpace(pollBody) ? "{}" : pollBody);
                var pollRoot = pollDoc.RootElement;
                if (pollHttpStatus < 200 || pollHttpStatus >= 300)
                {
                    string err = ExtractErrorMessage(pollRoot, pollHttpStatus);
                    RecordSessionError(gen, $"Matchmake poll failed: {err}", notifyLobby: true);
                    return;
                }

                string curStatus = GetJsonString(pollRoot, "status");
                if (string.Equals(curStatus, "matched", StringComparison.OrdinalIgnoreCase))
                {
                    await CompleteQuickMatchPairAsync(gen, baseUrl, protocol, pollRoot).ConfigureAwait(false);
                    return;
                }
                if (string.Equals(curStatus, "canceled", StringComparison.OrdinalIgnoreCase))
                {
                    RecordSessionError(gen, "Matchmaking queue canceled", notifyLobby: true);
                    return;
                }
            }

            if (!ct.IsCancellationRequested && IsGenerationCurrent(gen))
            {
                CancelQueue();
                RecordSessionError(gen, "Matchmaking timed out (no opponent found)", notifyLobby: true);
            }
        }
        catch (OperationCanceledException)
        {
            // Cleanly canceled via CancelQueue() / Disconnect()
        }
        catch (Exception ex)
        {
            if (!ct.IsCancellationRequested)
                RecordSessionError(gen, $"QuickMatch error: {ex.Message}", notifyLobby: true);
        }
    }

    private static async Task CompleteQuickMatchPairAsync(long gen, string baseUrl, string protocol, JsonElement matchedRoot)
    {
        string roomCode = GetJsonString(matchedRoot, "roomCode").Trim().ToUpperInvariant();
        string wsPath = GetJsonString(matchedRoot, "wsPath");
        int seat = GetJsonInt(matchedRoot, "seat", 1);
        bool host = GetJsonBool(matchedRoot, "host", seat == 1);
        string token = GetJsonString(matchedRoot, "hostToken");
        if (string.IsNullOrEmpty(token))
            token = GetJsonString(matchedRoot, "token");
        string matchedMode = GetJsonString(matchedRoot, "mode", DefaultMode);
        string matchedArena = GetJsonString(matchedRoot, "arena", DefaultArena);

        if (string.IsNullOrEmpty(roomCode) || string.IsNullOrEmpty(wsPath))
        {
            RecordSessionError(gen, "Matched response missing roomCode or wsPath", notifyLobby: true);
            return;
        }

        CancellationTokenSource wsCts;
        lock (_lock)
        {
            if (gen != _sessionGen) return;
            _isQueuing = false;
            _activeTicketId = "";
            _roomCode = roomCode;
            _localSeat = seat;
            _isHost = host;
            _activeToken = token;
            _activeMode = matchedMode;
            _activeArena = matchedArena;

            _wsCts?.Cancel();
            _wsCts?.Dispose();
            wsCts = new CancellationTokenSource();
            _wsCts = wsCts;
        }

        ModTheMewCore.Log($"[Matchmaker] QuickMatch paired! Room={roomCode} Seat={seat} Host={host} Arena={matchedArena}");
        LobbyBridge.SetRoomCode(roomCode);
        LobbyBridge.SetBanner($"MATCH FOUND — Connecting Room {roomCode} (Seat {seat})...", LobbyBridge.BANNER_MATCH_ALERT);
        LobbyBridge.SetStatus($"Matched into Room {roomCode} (Seat {seat}) — connecting relay...");

        await ConnectWebSocketAsync(gen, baseUrl, wsPath, protocol, wsCts).ConfigureAwait(false);
    }

    // ── WebSocket Connection, Chunked Receive & Keepalive Loops ──────

    private static async Task<bool> ConnectWebSocketAsync(
        long gen,
        string baseHttpUrl,
        string wsPath,
        string protocol,
        CancellationTokenSource sessionCts)
    {
        if (!TryBuildWebSocketUri(baseHttpUrl, wsPath, out Uri? wsUri) || wsUri == null)
        {
            RecordSessionError(gen, $"Invalid WebSocket URL for '{baseHttpUrl}' + '{wsPath}'", notifyLobby: true);
            return false;
        }

        var ws = new ClientWebSocket();
        ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(25);
        try
        {
            ws.Options.SetRequestHeader("User-Agent", DefaultUserAgent);
            ws.Options.SetRequestHeader("X-Matchmaker-Protocol", protocol);
        }
        catch { }

        try
        {
            using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(sessionCts.Token);
            connectCts.CancelAfter(TimeSpan.FromSeconds(12));
            await ws.ConnectAsync(wsUri, connectCts.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            try { ws.Dispose(); } catch { }
            RecordSessionError(gen, $"WebSocket connect failed: {ex.Message}", notifyLobby: true);
            return false;
        }

        lock (_lock)
        {
            if (gen != _sessionGen)
            {
                try { ws.Abort(); ws.Dispose(); } catch { }
                return false;
            }
            _ws = ws;
            _isConnected = true;
            _isQueuing = false;
            _wsCts = sessionCts;
            _lastPongTick = Environment.TickCount64;
            if (_peers.Count == 0 && _localSeat > 0)
            {
                _peers.Add(new PeerInfo { Seat = _localSeat, PlayerName = _playerName, Host = _isHost });
            }
        }

        var welcomeTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = Task.Run(() => ReceiveLoopAsync(gen, ws, sessionCts.Token, welcomeTcs));
        _ = Task.Run(() => PingLoopAsync(gen, ws, sessionCts.Token));

        // Wait briefly for server's immediate `welcome` frame so LocalSeat / PeerCount are ready upon return
        try
        {
            await Task.WhenAny(welcomeTcs.Task, Task.Delay(2500, sessionCts.Token)).ConfigureAwait(false);
        }
        catch { }

        return IsConnected;
    }

    private static async Task PingLoopAsync(long gen, ClientWebSocket ws, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open && IsGenerationCurrent(gen))
            {
                await Task.Delay(PingIntervalMs, ct).ConfigureAwait(false);
                if (ct.IsCancellationRequested || ws.State != WebSocketState.Open || !IsGenerationCurrent(gen))
                    break;

                long ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                byte[] pingJson = BuildJsonBytes(w =>
                {
                    w.WriteStartObject();
                    w.WriteString("op", "ping");
                    w.WriteNumber("ts", ts);
                    w.WriteEndObject();
                });
                SendWsTextFrame(pingJson, ws);
            }
        }
        catch (OperationCanceledException) { }
        catch { }
    }

    private static async Task ReceiveLoopAsync(
        long gen,
        ClientWebSocket ws,
        CancellationToken ct,
        TaskCompletionSource<bool> welcomeTcs)
    {
        byte[] chunk = new byte[16 * 1024];
        using var acc = new MemoryStream(16 * 1024);

        try
        {
            while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open && IsGenerationCurrent(gen))
            {
                acc.SetLength(0);
                WebSocketReceiveResult result;
                WebSocketMessageType msgType;

                do
                {
                    result = await ws.ReceiveAsync(new ArraySegment<byte>(chunk), ct).ConfigureAwait(false);
                    msgType = result.MessageType;
                    if (msgType == WebSocketMessageType.Close)
                        break;

                    int cap = msgType == WebSocketMessageType.Binary ? MaxPayloadBytes : MaxWsWireBytes;
                    if (acc.Length + result.Count > cap)
                    {
                        ModTheMewCore.Log($"[Matchmaker] Closing WebSocket: inbound frame exceeded {cap} B cap");
                        welcomeTcs.TrySetResult(false);
                        return;
                    }

                    if (result.Count > 0)
                        acc.Write(chunk, 0, result.Count);
                }
                while (!result.EndOfMessage);

                if (msgType == WebSocketMessageType.Close)
                    break;

                byte[] messageBytes = acc.ToArray();
                if (messageBytes.Length == 0)
                    continue;

                if (msgType == WebSocketMessageType.Binary)
                {
                    HandleInboundBinaryFrame(gen, messageBytes, welcomeTcs);
                }
                else
                {
                    HandleInboundTextFrame(gen, messageBytes, welcomeTcs);
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (!ct.IsCancellationRequested && IsGenerationCurrent(gen))
                ModTheMewCore.Log($"[Matchmaker] WebSocket receive ended: {ex.Message}");
        }
        finally
        {
            welcomeTcs.TrySetResult(false);
            HandleUnexpectedSocketClose(gen, ws);
        }
    }

    private static void HandleInboundBinaryFrame(long gen, byte[] rawBytes, TaskCompletionSource<bool> welcomeTcs)
    {
        if (!IsGenerationCurrent(gen)) return;

        // If server sent UTF-8 JSON inside a binary opcode, parse as control/relay JSON
        if (rawBytes.Length > 0 && rawBytes[0] == (byte)'{')
        {
            try
            {
                _ = StrictUtf8.GetString(rawBytes);
                HandleInboundTextFrame(gen, rawBytes, welcomeTcs);
                return;
            }
            catch { }
        }

        string roomCode = RoomCode;
        VsTransport.HandleRawBinaryWsFrame(rawBytes, roomCode);
    }

    private static void HandleInboundTextFrame(long gen, byte[] utf8Bytes, TaskCompletionSource<bool> welcomeTcs)
    {
        if (!IsGenerationCurrent(gen)) return;

        try
        {
            using var doc = JsonDocument.Parse(utf8Bytes);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return;

            string op = GetJsonString(root, "op");
            switch (op)
            {
                case "welcome":
                    HandleWelcomeFrame(gen, root);
                    welcomeTcs.TrySetResult(true);
                    break;

                case "peer_joined":
                    HandlePeerJoinedFrame(gen, root);
                    break;

                case "peer_left":
                    HandlePeerLeftFrame(gen, root);
                    break;

                case "spectator_joined":
                case "spectator_left":
                {
                    int specCount = GetJsonInt(root, "spectatorCount", 0);
                    string specName = GetJsonString(root, "playerName", "Spectator");
                    lock (_lock)
                    {
                        if (gen == _sessionGen) _spectatorCount = specCount;
                    }
                    ModTheMewCore.Log($"[Matchmaker] {op}: '{specName}' (spectators={specCount})");
                    break;
                }

                case "relay":
                    HandleRelayFrame(gen, root);
                    break;

                case "pong":
                    lock (_lock) { if (gen == _sessionGen) _lastPongTick = Environment.TickCount64; }
                    break;

                case "error":
                {
                    string code = GetJsonString(root, "code", "SERVER_ERROR");
                    string msg = GetJsonString(root, "message", "Unknown relay error");
                    lock (_lock) { if (gen == _sessionGen) _lastError = $"{code}: {msg}"; }
                    ModTheMewCore.Log($"[Matchmaker] Relay server error ({code}): {msg}");
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            ModTheMewCore.Log($"[Matchmaker] Malformed WebSocket JSON frame ignored: {ex.Message}");
        }
    }

    private static void HandleWelcomeFrame(long gen, JsonElement root)
    {
        string roomCode = GetJsonString(root, "roomCode").Trim().ToUpperInvariant();
        string protocol = GetJsonString(root, "protocol", DefaultProtocol);
        string mode = GetJsonString(root, "mode", DefaultMode);
        string arena = GetJsonString(root, "arena", DefaultArena);
        string gameVer = GetJsonString(root, "gameVersion", DefaultGameVersion);
        int seat = GetJsonInt(root, "seat", 1);
        string role = GetJsonString(root, "role", seat == 0 ? "spectator" : "player");
        bool isSpec = string.Equals(role, "spectator", StringComparison.OrdinalIgnoreCase);
        bool host = !isSpec && GetJsonBool(root, "host", seat == 1);
        int maxPlayers = GetJsonInt(root, "maxPlayers", 2);
        int spectatorCount = GetJsonInt(root, "spectatorCount", isSpec ? 1 : 0);
        var peers = ParsePeerList(root);

        var newlySeenRemoteSeats = new List<PeerInfo>();
        bool shouldNotifyLobbyReady = false;

        lock (_lock)
        {
            if (gen != _sessionGen) return;
            if (!string.IsNullOrEmpty(roomCode)) _roomCode = roomCode;
            _activeProtocol = protocol;
            _activeMode = mode;
            _activeArena = arena;
            _gameVersion = gameVer;
            _localSeat = isSpec ? 0 : seat;
            _isHost = host;
            _isSpectator = isSpec;
            _maxPlayers = maxPlayers;
            _spectatorCount = spectatorCount;

            _peers.Clear();
            if (peers.Count > 0)
                _peers.AddRange(peers);
            else if (!isSpec)
                _peers.Add(new PeerInfo { Seat = seat, PlayerName = _playerName, Host = host });

            foreach (var p in _peers)
            {
                if (p.Seat != _localSeat && _connectedRemoteSeats.Add(p.Seat))
                    newlySeenRemoteSeats.Add(p);
            }

            if (!isSpec && _connectedRemoteSeats.Count > 0 && !_notifiedLobbyMatchReady)
            {
                _notifiedLobbyMatchReady = true;
                shouldNotifyLobbyReady = true;
            }
        }

        ModTheMewCore.Log($"[Matchmaker] Welcome Room={_roomCode} Role={role} Seat={_localSeat} Host={host} Peers={peers.Count}/{maxPlayers} Spectators={spectatorCount}");

        if (shouldNotifyLobbyReady)
        {
            LobbyBridge.NotifyOnlineMatchReady(_roomCode, seat, host, arena);
        }

        for (int i = 0; i < newlySeenRemoteSeats.Count; i++)
        {
            var rp = newlySeenRemoteSeats[i];
            VsTransport.NotifyRelayConnected($"relay:{_roomCode}:seat{rp.Seat}:{rp.PlayerName}");
        }
    }

    private static void HandlePeerJoinedFrame(long gen, JsonElement root)
    {
        string roomCode = GetJsonString(root, "roomCode").Trim().ToUpperInvariant();
        int joinedSeat = GetJsonInt(root, "seat", 0);
        string joinedName = GetJsonString(root, "playerName", "Peer");
        bool joinedHost = GetJsonBool(root, "host", joinedSeat == 1);
        var peers = ParsePeerList(root);

        int localSeat;
        bool localIsHost;
        string arena;
        bool isNewRemote = false;
        bool shouldNotifyLobbyReady = false;

        lock (_lock)
        {
            if (gen != _sessionGen) return;
            if (!string.IsNullOrEmpty(roomCode)) _roomCode = roomCode;
            roomCode = _roomCode;
            localSeat = _localSeat;
            localIsHost = _isHost;
            arena = _activeArena;

            if (peers.Count > 0)
            {
                _peers.Clear();
                _peers.AddRange(peers);
            }
            else if (joinedSeat > 0 && !_peers.Exists(p => p.Seat == joinedSeat))
            {
                _peers.Add(new PeerInfo { Seat = joinedSeat, PlayerName = joinedName, Host = joinedHost });
            }

            if (joinedSeat > 0 && joinedSeat != localSeat)
                isNewRemote = _connectedRemoteSeats.Add(joinedSeat);

            if (_connectedRemoteSeats.Count > 0 && !_notifiedLobbyMatchReady)
            {
                _notifiedLobbyMatchReady = true;
                shouldNotifyLobbyReady = true;
            }
        }

        ModTheMewCore.Log($"[Matchmaker] Peer joined Room={roomCode}: Seat={joinedSeat} '{joinedName}'");

        if (shouldNotifyLobbyReady)
        {
            LobbyBridge.NotifyOnlineMatchReady(roomCode, localSeat, localIsHost, arena);
        }

        if (isNewRemote)
        {
            VsTransport.NotifyRelayConnected($"relay:{roomCode}:seat{joinedSeat}:{joinedName}");
        }
    }

    private static void HandlePeerLeftFrame(long gen, JsonElement root)
    {
        int leftSeat = GetJsonInt(root, "seat", 0);
        string leftName = GetJsonString(root, "playerName", "Peer");
        int hostSeat = GetJsonInt(root, "hostSeat", 1);
        string reason = GetJsonString(root, "reason", "disconnected");
        var peers = ParsePeerList(root);

        string roomCode;
        bool wasTrackedRemote = false;
        bool noRemotesRemain = false;

        lock (_lock)
        {
            if (gen != _sessionGen) return;
            roomCode = _roomCode;
            _isHost = (_localSeat == hostSeat);

            if (peers.Count > 0)
            {
                _peers.Clear();
                _peers.AddRange(peers);
            }
            else if (leftSeat > 0)
            {
                _peers.RemoveAll(p => p.Seat == leftSeat);
            }

            if (leftSeat > 0)
                wasTrackedRemote = _connectedRemoteSeats.Remove(leftSeat);

            if (_connectedRemoteSeats.Count == 0)
            {
                noRemotesRemain = true;
                _notifiedLobbyMatchReady = false;
            }
        }

        ModTheMewCore.Log($"[Matchmaker] Peer left Room={roomCode}: Seat={leftSeat} '{leftName}' ({reason})");

        if (wasTrackedRemote)
        {
            VsTransport.NotifyRelayDisconnected($"relay:{roomCode}:seat{leftSeat}:{leftName}");
        }

        if (noRemotesRemain)
        {
            LobbyBridge.SetBanner($"Opponent disconnected from Room {roomCode}.", LobbyBridge.BANNER_MATCH_ALERT);
            LobbyBridge.SetStatus($"Opponent left Room {roomCode} ({reason}).");
        }
    }

    private static void HandleRelayFrame(long gen, JsonElement root)
    {
        if (!IsGenerationCurrent(gen)) return;

        string msgType = GetJsonString(root, "type");
        if (string.IsNullOrEmpty(msgType)) return;

        string payload = GetJsonString(root, "payload");
        bool isBinary = GetJsonBool(root, "isBinary", false);
        string? encoding = root.TryGetProperty("encoding", out var encEl) && encEl.ValueKind == JsonValueKind.String
            ? encEl.GetString()
            : null;
        int fromSeat = GetJsonInt(root, "fromSeat", 0);

        string roomCode = RoomCode;
        VsTransport.HandleRelayMessage(msgType, payload, isBinary, encoding, fromSeat, roomCode);
    }

    private static void HandleUnexpectedSocketClose(long gen, ClientWebSocket closedWs)
    {
        string roomCode = "";
        bool hadPeers = false;

        lock (_lock)
        {
            if (gen != _sessionGen || _ws != closedWs)
                return;

            roomCode = _roomCode;
            hadPeers = _connectedRemoteSeats.Count > 0;
            _ws = null;
            _isConnected = false;
            _peers.Clear();
            _connectedRemoteSeats.Clear();
            _notifiedLobbyMatchReady = false;
        }

        try { closedWs.Dispose(); } catch { }

        if (hadPeers)
        {
            VsTransport.NotifyRelayDisconnected($"relay:{roomCode}");
        }
        if (!string.IsNullOrEmpty(roomCode))
        {
            ModTheMewCore.Log($"[Matchmaker] Relay WebSocket closed for room {roomCode}");
        }
    }

    private static bool SendWsTextFrame(byte[] utf8Json, ClientWebSocket? targetOverride = null)
    {
        if (utf8Json.Length > MaxWsWireBytes)
        {
            ModTheMewCore.Log($"[Matchmaker] Outbound WS frame ({utf8Json.Length} B) exceeds {MaxWsWireBytes} B wire limit");
            return false;
        }

        ClientWebSocket? ws;
        CancellationToken sessionCt;
        lock (_lock)
        {
            ws = targetOverride ?? _ws;
            sessionCt = _wsCts?.Token ?? CancellationToken.None;
        }

        if (ws == null || ws.State != WebSocketState.Open)
            return false;

        bool entered = false;
        try
        {
            entered = _sendLock.Wait(5000, sessionCt);
            if (!entered || ws.State != WebSocketState.Open)
                return false;

            using var sendCts = CancellationTokenSource.CreateLinkedTokenSource(sessionCt);
            sendCts.CancelAfter(TimeSpan.FromSeconds(8));
            ws.SendAsync(new ArraySegment<byte>(utf8Json), WebSocketMessageType.Text, endOfMessage: true, sendCts.Token)
                .ConfigureAwait(false).GetAwaiter().GetResult();
            return true;
        }
        catch (Exception ex)
        {
            ModTheMewCore.Log($"[Matchmaker] WebSocket send error: {ex.Message}");
            return false;
        }
        finally
        {
            if (entered)
                _sendLock.Release();
        }
    }

    // ── HTTP Helper (Zero-Reflection, Cloudflare User-Agent Safe) ────

    private static HttpClient CreateHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = true,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            ConnectTimeout = TimeSpan.FromSeconds(8),
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        };
        var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(15),
        };
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", DefaultUserAgent);
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json");
        return client;
    }

    private static async Task<(int StatusCode, string Body)> SendHttpAsync(
        HttpMethod method,
        string url,
        byte[]? utf8JsonBody,
        string protocol,
        CancellationToken ct)
    {
        using var req = new HttpRequestMessage(method, url);
        req.Headers.TryAddWithoutValidation("User-Agent", DefaultUserAgent);
        if (!string.IsNullOrWhiteSpace(protocol))
            req.Headers.TryAddWithoutValidation("X-Matchmaker-Protocol", protocol);

        if (utf8JsonBody != null)
        {
            var content = new ByteArrayContent(utf8JsonBody);
            content.Headers.TryAddWithoutValidation("Content-Type", "application/json; charset=utf-8");
            req.Content = content;
        }

        using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
        byte[] respBytes = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        string text = respBytes.Length == 0 ? "" : Encoding.UTF8.GetString(respBytes);
        return ((int)resp.StatusCode, text);
    }

    internal static byte[] BuildLeaveRoomRequestBody(string hostToken)
    {
        return BuildJsonBytes(w =>
        {
            w.WriteStartObject();
            w.WriteString("hostToken", hostToken);
            w.WriteEndObject();
        });
    }

    private static async Task<bool> TryLeaveRoomBestEffortAsync(
        string baseUrl,
        string roomCode,
        string protocol,
        string hostToken)
    {
        if (string.IsNullOrWhiteSpace(hostToken))
            return false;

        try
        {
            byte[] body = BuildLeaveRoomRequestBody(hostToken.Trim());
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var (status, _) = await SendHttpAsync(
                    HttpMethod.Post,
                    $"{baseUrl}/api/rooms/{roomCode}/leave",
                    body,
                    protocol,
                    cts.Token)
                .ConfigureAwait(false);
            return status >= 200 && status < 300;
        }
        catch
        {
            return false;
        }
    }

    // ── Session & Normalization Helpers ──────────────────────────────

    private static long ResetSessionState(
        bool isQueuing,
        string protocol,
        string mode,
        string arena,
        string playerName,
        out CancellationTokenSource newCts)
    {
        Disconnect();
        newCts = new CancellationTokenSource();
        lock (_lock)
        {
            long gen = ++_sessionGen;
            _isQueuing = isQueuing;
            _isConnected = false;
            _isHost = false;
            _isSpectator = false;
            _localSeat = 0;
            _spectatorCount = 0;
            _roomCode = "";
            _activeProtocol = protocol;
            _activeMode = mode;
            _activeArena = arena;
            _playerName = playerName;
            _activeTicketId = "";
            _activeToken = "";
            _lastError = "";
            _peers.Clear();
            _connectedRemoteSeats.Clear();
            _notifiedLobbyMatchReady = false;

            if (isQueuing)
                _queueCts = newCts;
            else
                _wsCts = newCts;

            return gen;
        }
    }

    private static bool IsGenerationCurrent(long gen)
    {
        lock (_lock) return gen == _sessionGen;
    }

    private static void SetLastError(string err)
    {
        lock (_lock) _lastError = err ?? "";
    }

    private static void RecordSessionError(long gen, string err, bool notifyLobby = false)
    {
        bool active;
        lock (_lock)
        {
            active = (gen == _sessionGen);
            if (active)
            {
                _isQueuing = false;
                _lastError = err;
            }
        }
        ModTheMewCore.Log($"[Matchmaker] {err}");
        if (active && notifyLobby)
        {
            LobbyBridge.SetBanner(err, LobbyBridge.BANNER_MATCH_ALERT);
            LobbyBridge.SetStatus(err);
        }
    }

    private static string ResolveInitialServerUrl()
    {
        string? env = Environment.GetEnvironmentVariable("MODTHEMEW_MATCHMAKER_URL");
        if (!string.IsNullOrWhiteSpace(env) && TryNormalizeServerUrl(env, out string norm))
            return norm;
        return DefaultProductionServerUrl;
    }

    private static string ResolveEffectiveServerUrl(string? overrideUrl, bool persistOverride)
    {
        if (!string.IsNullOrWhiteSpace(overrideUrl) && TryNormalizeServerUrl(overrideUrl, out string norm))
        {
            if (persistOverride)
            {
                lock (_lock) _serverUrl = norm;
            }
            return norm;
        }
        lock (_lock) return _serverUrl;
    }

    internal static bool TryNormalizeServerUrl(string? raw, out string normalizedHttpBase)
    {
        normalizedHttpBase = "";
        if (string.IsNullOrWhiteSpace(raw))
            return false;

        string s = raw.Trim();
        if (s.StartsWith("ws://", StringComparison.OrdinalIgnoreCase))
            s = "http://" + s.Substring(5);
        else if (s.StartsWith("wss://", StringComparison.OrdinalIgnoreCase))
            s = "https://" + s.Substring(6);

        if (!Uri.TryCreate(s, UriKind.Absolute, out Uri? uri) || uri == null)
            return false;
        if (!uri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase) &&
            !uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase))
            return false;

        string path = uri.AbsolutePath.TrimEnd('/');
        if (path == "/") path = "";
        normalizedHttpBase = $"{uri.Scheme.ToLowerInvariant()}://{uri.Authority}{path}";
        return true;
    }

    internal static bool TryBuildWebSocketUri(string baseHttpUrl, string wsPath, out Uri? wsUri)
    {
        wsUri = null;
        if (string.IsNullOrWhiteSpace(wsPath))
            return false;

        string trimmedPath = wsPath.Trim();
        if (trimmedPath.StartsWith("ws://", StringComparison.OrdinalIgnoreCase) ||
            trimmedPath.StartsWith("wss://", StringComparison.OrdinalIgnoreCase))
        {
            return Uri.TryCreate(trimmedPath, UriKind.Absolute, out wsUri);
        }

        if (!TryNormalizeServerUrl(baseHttpUrl, out string normBase) ||
            !Uri.TryCreate(normBase, UriKind.Absolute, out Uri? baseUri) ||
            baseUri == null)
            return false;

        string wsScheme = baseUri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase) ? "wss" : "ws";
        string basePath = baseUri.AbsolutePath.TrimEnd('/');
        if (basePath == "/") basePath = "";
        string rel = trimmedPath.StartsWith('/') ? trimmedPath : "/" + trimmedPath;

        return Uri.TryCreate($"{wsScheme}://{baseUri.Authority}{basePath}{rel}", UriKind.Absolute, out wsUri);
    }

    internal static string NormalizeProtocol(string? protocol)
    {
        if (string.IsNullOrWhiteSpace(protocol)) return DefaultProtocol;
        string p = protocol.Trim().ToLowerInvariant();
        if (p.Length > 32) p = p.Substring(0, 32);
        return p.Length == 0 ? DefaultProtocol : p;
    }

    internal static string NormalizeMode(string? mode, string protocol)
    {
        if (string.IsNullOrWhiteSpace(mode))
            return DefaultMode;

        string m = mode.Trim().ToLowerInvariant();
        if (protocol == DefaultProtocol)
        {
            return m switch
            {
                "vs_1v1" or "vs_2v2" or "tournament_4v4" or "coop_2p" or "coop_4p" or "raid_coop" or "raid_boss" => m,
                "raid" => "raid_coop",
                "2v2" => "vs_2v2",
                "4v4" or "tournament" or "tournament_ai" => "tournament_4v4",
                "coop" or "coop_shared" or "coop_separate" or "2p" => "coop_2p",
                "4p" => "coop_4p",
                _ when m.Contains("4v4", StringComparison.Ordinal) || m.Contains("tournament", StringComparison.Ordinal) => "tournament_4v4",
                _ when m.Contains("coop", StringComparison.Ordinal) && m.Contains('4') => "coop_4p",
                _ when m.Contains("coop", StringComparison.Ordinal) => "coop_2p",
                _ when m.Contains("2v2", StringComparison.Ordinal) => "vs_2v2",
                _ => "vs_1v1",
            };
        }

        return m.Length >= 2 ? m : DefaultMode;
    }

    internal static string NormalizeArena(string? arena)
    {
        if (string.IsNullOrWhiteSpace(arena)) return DefaultArena;
        string a = arena.Trim().ToLowerInvariant();
        var sb = new StringBuilder(a.Length);
        for (int i = 0; i < a.Length && sb.Length < 32; i++)
        {
            char c = a[i];
            if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_' || c == '-')
                sb.Append(c);
        }
        return sb.Length > 0 ? sb.ToString() : DefaultArena;
    }

    internal static string NormalizeGameVersion(string? version)
    {
        if (string.IsNullOrWhiteSpace(version)) return DefaultGameVersion;
        string v = version.Trim().ToLowerInvariant();
        if (v.Length == 0) return DefaultGameVersion;
        if (v[0] >= '0' && v[0] <= '9') v = "v" + v;
        return v.Length <= 32 ? v : v.Substring(0, 32);
    }

    internal static string SanitizePlayerName(string? name, string fallback)
    {
        if (string.IsNullOrWhiteSpace(name)) return fallback;
        string trimmed = name.Trim();
        var sb = new StringBuilder(Math.Min(32, trimmed.Length));
        for (int i = 0; i < trimmed.Length && sb.Length < 32; i++)
        {
            char c = trimmed[i];
            if (c >= 0x20 && c != 0x7F)
                sb.Append(c);
        }
        string res = sb.ToString().Trim();
        return res.Length > 0 ? res : fallback;
    }

    public static bool TryNormalizeRoomCode(string? rawCode, out string normalizedCode)
    {
        normalizedCode = "";
        if (string.IsNullOrWhiteSpace(rawCode))
            return false;

        string upper = rawCode.Trim().ToUpperInvariant();
        if (upper.Length != 4)
            return false;

        for (int i = 0; i < 4; i++)
        {
            if (RoomCodeAlphabet.IndexOf(upper[i]) < 0)
                return false;
        }

        normalizedCode = upper;
        return true;
    }

    private static bool IsValidMessageType(string? msgType, out string error)
    {
        if (string.IsNullOrEmpty(msgType))
        {
            error = "Message type is empty";
            return false;
        }
        if (msgType.Length > MaxMsgTypeBytes)
        {
            error = $"Message type exceeds {MaxMsgTypeBytes} chars";
            return false;
        }
        for (int i = 0; i < msgType.Length; i++)
        {
            char c = msgType[i];
            if (c < 0x21 || c > 0x7E)
            {
                error = "Message type must contain printable non-space ASCII characters";
                return false;
            }
        }
        error = "";
        return true;
    }

    // ── NativeAOT-Safe JSON Builders & Element Readers ───────────────

    private static byte[] BuildJsonBytes(Action<Utf8JsonWriter> writeAction)
    {
        var buf = new ArrayBufferWriter<byte>(256);
        using (var writer = new Utf8JsonWriter(buf))
        {
            writeAction(writer);
            writer.Flush();
        }
        return buf.WrittenSpan.ToArray();
    }

    private static string BuildSimpleErrorJson(string errorMessage)
    {
        byte[] bytes = BuildJsonBytes(w =>
        {
            w.WriteStartObject();
            w.WriteBoolean("ok", false);
            w.WriteString("error", errorMessage ?? "error");
            w.WriteEndObject();
        });
        return Encoding.UTF8.GetString(bytes);
    }

    private static string BuildLobbiesErrorJson(string errorMessage)
    {
        byte[] bytes = BuildJsonBytes(w =>
        {
            w.WriteStartObject();
            w.WriteBoolean("ok", false);
            w.WriteStartArray("lobbies");
            w.WriteEndArray();
            w.WriteString("error", errorMessage ?? "error");
            w.WriteEndObject();
        });
        return Encoding.UTF8.GetString(bytes);
    }

    private static string GetJsonString(JsonElement obj, string propName, string fallback = "")
    {
        if (obj.ValueKind == JsonValueKind.Object &&
            obj.TryGetProperty(propName, out JsonElement el) &&
            el.ValueKind == JsonValueKind.String)
        {
            return el.GetString() ?? fallback;
        }
        return fallback;
    }

    private static int GetJsonInt(JsonElement obj, string propName, int fallback = 0)
    {
        if (obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(propName, out JsonElement el))
        {
            if (el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out int v))
                return v;
        }
        return fallback;
    }

    private static bool GetJsonBool(JsonElement obj, string propName, bool fallback = false)
    {
        if (obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(propName, out JsonElement el))
        {
            if (el.ValueKind == JsonValueKind.True) return true;
            if (el.ValueKind == JsonValueKind.False) return false;
        }
        return fallback;
    }

    private static string ExtractErrorMessage(JsonElement root, int httpStatus)
    {
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("error", out JsonElement errEl))
        {
            if (errEl.ValueKind == JsonValueKind.String)
                return errEl.GetString() ?? $"HTTP {httpStatus}";
            if (errEl.ValueKind == JsonValueKind.Object)
            {
                string code = GetJsonString(errEl, "code");
                string msg = GetJsonString(errEl, "message");
                if (!string.IsNullOrEmpty(code) && !string.IsNullOrEmpty(msg))
                    return $"{code}: {msg}";
                if (!string.IsNullOrEmpty(msg))
                    return msg;
                if (!string.IsNullOrEmpty(code))
                    return code;
            }
        }
        return $"HTTP {httpStatus}";
    }

    private static List<PeerInfo> ParsePeerList(JsonElement root)
    {
        var list = new List<PeerInfo>();
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("peers", out JsonElement peersEl) ||
            peersEl.ValueKind != JsonValueKind.Array)
        {
            return list;
        }

        foreach (JsonElement item in peersEl.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            int seat = GetJsonInt(item, "seat", 0);
            if (seat <= 0) continue;
            list.Add(new PeerInfo
            {
                Seat = seat,
                PlayerName = GetJsonString(item, "playerName", $"Player{seat}"),
                Host = GetJsonBool(item, "host", seat == 1),
            });
        }
        return list;
    }

    // ── Deterministic Offline Self-Test ──────────────────────────────

    public static bool SelfTest(out string detail)
    {
        detail = "";
        try
        {
            if (!TryNormalizeServerUrl("https://mp.mewvoice.com/", out string normHttps) ||
                normHttps != "https://mp.mewvoice.com")
            {
                detail = $"HTTPS server URL normalization mismatch: '{normHttps}'";
                return false;
            }

            if (!TryNormalizeServerUrl("wss://mp.mewvoice.com/", out string normFromWss) ||
                normFromWss != "https://mp.mewvoice.com")
            {
                detail = $"WSS->HTTPS normalization mismatch: '{normFromWss}'";
                return false;
            }

            if (!TryBuildWebSocketUri("https://mp.mewvoice.com", "/ws/room/MEW7?player=Alice&seat=1&token=abc", out Uri? wssUri) ||
                wssUri == null ||
                wssUri.ToString() != "wss://mp.mewvoice.com/ws/room/MEW7?player=Alice&seat=1&token=abc")
            {
                detail = $"HTTPS->WSS URI conversion mismatch: '{wssUri}'";
                return false;
            }

            if (!TryBuildWebSocketUri("http://127.0.0.1:19480", "/ws/room/K7M9?player=Bob&seat=2", out Uri? wsUri) ||
                wsUri == null ||
                wsUri.ToString() != "ws://127.0.0.1:19480/ws/room/K7M9?player=Bob&seat=2")
            {
                detail = $"HTTP->WS URI conversion mismatch: '{wsUri}'";
                return false;
            }

            if (!TryNormalizeRoomCode("mew7", out string codeOk) || codeOk != "MEW7" ||
                TryNormalizeRoomCode("M0O1", out _))
            {
                detail = "Room code alphabet validation failed";
                return false;
            }

            if (NormalizeMode("online_quickmatch", DefaultProtocol) != "vs_1v1" ||
                NormalizeMode("tournament_4v4", DefaultProtocol) != "tournament_4v4" ||
                NormalizeMode("coop_4p", DefaultProtocol) != "coop_4p")
            {
                detail = "Mode normalization failed";
                return false;
            }

            byte[] leaveBody = BuildLeaveRoomRequestBody("test_host_token_1234");
            using (var leaveDoc = JsonDocument.Parse(leaveBody))
            {
                if (GetJsonString(leaveDoc.RootElement, "hostToken") != "test_host_token_1234")
                {
                    detail = "BuildLeaveRoomRequestBody did not emit hostToken";
                    return false;
                }
            }

            string statusJson = GetStatusJson();
            using var doc = JsonDocument.Parse(statusJson);
            if (!GetJsonBool(doc.RootElement, "ok", false))
            {
                detail = "GetStatusJson() did not return ok=true";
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
