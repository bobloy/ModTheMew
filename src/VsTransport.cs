using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace ModTheMew;

/// <summary>
/// Non-blocking TCP host/client framed transport for ModTheMew multiplayer (VS + Co-op).
/// Wire frame format (little-endian):
///   [uint32 totalLen][uint16 typeLen][utf8 msgType][byte[] payload]
///
/// Supports both UTF-8 text payloads (`Send`) and raw binary payloads (`SendTyped`,
/// `SendCatBlob` / `TryParseCatBlob`) with a strict 256 KB max frame cap and stateful
/// partial-read reassembly across arbitrary TCP segments.
/// </summary>
public static class VsTransport
{
    public const int MaxFrameBytes = 256 * 1024;
    public const int MaxMsgTypeBytes = 128;
    public const int MaxCatNameBytes = 256;
    public const int MaxCatBlobBytes = 128 * 1024;

    public const string MsgTypeCatBlob = "MTM_CAT_BLOB";
    public const string MsgTypeAction  = "MTM_ACTION";

    private const byte CatBlobWireVersion = 1;
    private const int CatBlobMinBytes = 4 + 1 + 1 + 2 + 8 + 4 + 4; // Magic(4)+Ver(1)+Flags(1)+NameLen(2)+SaveId(8)+BlobLen(4)+CRC32(4) = 24

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public sealed class NetEvent
    {
        public string Kind = "";     // "connected", "message", "disconnected"
        public string MsgType = "";
        public string Payload = "";
        public byte[] RawPayload = Array.Empty<byte>();
        public bool IsBinary;
        public string Remote = "";
    }

    /// <summary>Optional C# main-thread observer fired during Poll() alongside LuaEngine.DispatchNetEvent.</summary>
    public static event Action<NetEvent>? OnNetEvent;

    private static readonly object _stateLock = new();
    private static readonly ConcurrentQueue<NetEvent> _inbox = new();

    private static TcpListener? _listener;
    private static TcpClient? _client;
    private static NetworkStream? _stream;
    private static CancellationTokenSource? _cts;
    private static string _role = "offline"; // offline, hosting, connected_host, connected_client
    private static string _remoteEndPoint = "";
    private static int _port;
    private static int _sentCount;
    private static int _recvCount;

    public sealed class ReceivedCatBlob
    {
        public ulong SaveId;
        public string CatName = "";
        public byte[] Lz4Blob = Array.Empty<byte>();
        public string Remote = "";
    }

    private static readonly ConcurrentDictionary<ulong, ReceivedCatBlob> _receivedCatBlobs = new();

    public static string Mode
    {
        get
        {
            if (MatchmakerClient.IsConnected)
                return MatchmakerClient.IsHost ? "relay_host" : "relay_client";
            if (MatchmakerClient.IsQueuing)
                return "relay_queuing";
            lock (_stateLock)
            {
                return _role switch
                {
                    "hosting" or "connected_host" => "tcp_host",
                    "connected_client" => "tcp_client",
                    _ => "offline",
                };
            }
        }
    }

    public static string Role
    {
        get
        {
            if (MatchmakerClient.IsConnected)
            {
                if (MatchmakerClient.IsHost)
                    return MatchmakerClient.PeerCount >= 2 ? "connected_host" : "hosting";
                return "connected_client";
            }
            lock (_stateLock) return _role;
        }
    }

    public static bool IsConnected
    {
        get
        {
            if (MatchmakerClient.IsConnected)
                return true;
            lock (_stateLock) return _client != null && _client.Connected;
        }
    }

    public static bool IsHost
    {
        get
        {
            if (MatchmakerClient.IsConnected)
                return MatchmakerClient.IsHost;
            lock (_stateLock) return _role == "hosting" || _role == "connected_host";
        }
    }

    public static int Port { get { lock (_stateLock) return _port; } }

    public static string RemoteEndPoint
    {
        get
        {
            if (MatchmakerClient.IsConnected)
                return $"relay:{MatchmakerClient.RoomCode}";
            lock (_stateLock) return _remoteEndPoint;
        }
    }

    public static int SentCount => _sentCount;
    public static int RecvCount => _recvCount;

    public static bool TryGetReceivedCatBlob(ulong saveId, out ReceivedCatBlob? blob)
        => _receivedCatBlobs.TryGetValue(saveId, out blob);

    public static string StatusSummary()
    {
        if (MatchmakerClient.IsConnected)
        {
            string mode = MatchmakerClient.IsHost ? "relay_host" : "relay_client";
            return $"{mode}:{MatchmakerClient.RoomCode} (seat={MatchmakerClient.LocalSeat}, peers={MatchmakerClient.PeerCount}) tx={_sentCount} rx={_recvCount}";
        }
        if (MatchmakerClient.IsQueuing)
        {
            return $"relay_queuing ({MatchmakerClient.GetServerUrl()})";
        }
        lock (_stateLock)
        {
            if (_role == "offline") return "offline";
            if (_role == "hosting") return $"hosting:{_port} (waiting)";
            return $"{_role} ({_remoteEndPoint}) tx={_sentCount} rx={_recvCount}";
        }
    }

    /// <summary>Alias for StatusSummary().</summary>
    public static string GetStatus() => StatusSummary();

    public static bool Host(int port)
    {
        Disconnect();
        try
        {
            var cts = new CancellationTokenSource();
            var listener = new TcpListener(IPAddress.Any, port);
            listener.Start();
            int actualPort = ((IPEndPoint)listener.LocalEndpoint).Port;

            lock (_stateLock)
            {
                _cts = cts;
                _listener = listener;
                _port = actualPort;
                _role = "hosting";
                _remoteEndPoint = "";
            }

            ModTheMewCore.Log($"[VsNet] Hosting TCP VS server on port {actualPort}");
            ThreadPool.QueueUserWorkItem(_ => AcceptLoop(listener, cts.Token));
            return true;
        }
        catch (Exception ex)
        {
            ModTheMewCore.Log($"[VsNet] Host({port}) failed: {ex.Message}");
            return false;
        }
    }

    public static bool Connect(string host, int port)
    {
        Disconnect();
        try
        {
            var cts = new CancellationTokenSource();
            var client = new TcpClient { NoDelay = true };
            client.Connect(host, port);
            var stream = client.GetStream();
            string remote = client.Client.RemoteEndPoint?.ToString() ?? $"{host}:{port}";

            lock (_stateLock)
            {
                _cts = cts;
                _client = client;
                _stream = stream;
                _port = port;
                _role = "connected_client";
                _remoteEndPoint = remote;
            }

            ModTheMewCore.Log($"[VsNet] Connected to {remote}");
            _inbox.Enqueue(new NetEvent { Kind = "connected", Remote = remote });
            ThreadPool.QueueUserWorkItem(_ => ReadLoop(client, stream, remote, cts.Token));
            return true;
        }
        catch (Exception ex)
        {
            ModTheMewCore.Log($"[VsNet] Connect({host}:{port}) failed: {ex.Message}");
            return false;
        }
    }

    /// <summary>Send a UTF-8 text / JSON message frame (routes via WebSocket relay when connected, else TCP).</summary>
    public static bool Send(string msgType, string payload)
    {
        if (MatchmakerClient.IsConnected)
        {
            bool ok = MatchmakerClient.SendRelayJson(msgType, payload ?? "");
            if (ok) Interlocked.Increment(ref _sentCount);
            return ok;
        }
        byte[] pBytes = Encoding.UTF8.GetBytes(payload ?? "");
        return SendFrameInternal(msgType, pBytes);
    }

    /// <summary>Send a UTF-8 JSON / text message frame (alias for <see cref="Send"/>).</summary>
    public static bool SendJson(string msgType, string jsonPayload)
        => Send(msgType, jsonPayload);

    /// <summary>Send a protocol-typed binary frame (capped at MaxFrameBytes = 256 KB).</summary>
    public static bool SendTyped(string msgType, byte[] payload)
        => SendTyped(msgType, (payload ?? Array.Empty<byte>()).AsSpan());

    /// <summary>Send a protocol-typed binary frame from a ReadOnlySpan&lt;byte&gt;.</summary>
    public static bool SendTyped(string msgType, ReadOnlySpan<byte> payload)
    {
        if (MatchmakerClient.IsConnected)
        {
            bool ok = MatchmakerClient.SendRelayBinary(msgType, payload);
            if (ok) Interlocked.Increment(ref _sentCount);
            return ok;
        }
        return SendFrameInternal(msgType, payload);
    }

    /// <summary>Send a protocol-typed binary frame (alias for <see cref="SendTyped(string, byte[])"/>).</summary>
    public static bool SendBinary(string msgType, byte[] data)
        => SendTyped(msgType, data);

    /// <summary>Send a protocol-typed binary frame from a span (alias for <see cref="SendTyped(string, ReadOnlySpan{byte})"/>).</summary>
    public static bool SendBinary(string msgType, ReadOnlySpan<byte> data)
        => SendTyped(msgType, data);

    /// <summary>
    /// Frame and transmit a player's LZ4 cat blob (`MTMC` v1 + CRC32 inside `MTM_CAT_BLOB`)
    /// so peers can spawn session-cloned cats without manual save-file sharing.
    /// </summary>
    public static bool SendCatBlob(ulong saveId, string catName, byte[] lz4Blob)
    {
        if (!TryBuildCatBlobPayload(saveId, catName, lz4Blob, out byte[]? packet, out string err) || packet == null)
        {
            ModTheMewCore.Log($"[VsNet] SendCatBlob rejected: {err}");
            return false;
        }
        return SendTyped(MsgTypeCatBlob, packet);
    }

    public static bool TryBuildCatBlobPayload(
        ulong saveId,
        string? catName,
        ReadOnlySpan<byte> lz4Blob,
        out byte[]? payload,
        out string error)
    {
        payload = null;
        if (lz4Blob.IsEmpty)
        {
            error = "LZ4 cat blob is empty";
            return false;
        }
        if (lz4Blob.Length > MaxCatBlobBytes)
        {
            error = $"LZ4 cat blob ({lz4Blob.Length} B) exceeds {MaxCatBlobBytes} B cap";
            return false;
        }

        byte[] nameBytes = StrictUtf8.GetBytes(catName ?? "");
        if (nameBytes.Length > MaxCatNameBytes)
        {
            error = $"Cat name UTF-8 length ({nameBytes.Length} B) exceeds {MaxCatNameBytes} B cap";
            return false;
        }

        int total = CatBlobMinBytes + nameBytes.Length + lz4Blob.Length;
        if (total + 2 + MsgTypeCatBlob.Length > MaxFrameBytes)
        {
            error = $"Encoded cat blob packet ({total} B) exceeds {MaxFrameBytes} B frame cap";
            return false;
        }

        byte[] buf = new byte[total];
        Span<byte> span = buf;
        span[0] = (byte)'M';
        span[1] = (byte)'T';
        span[2] = (byte)'M';
        span[3] = (byte)'C';
        span[4] = CatBlobWireVersion;
        span[5] = 0;
        BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(6, 2), (ushort)nameBytes.Length);
        BinaryPrimitives.WriteUInt64LittleEndian(span.Slice(8, 8), saveId);
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(16, 4), lz4Blob.Length);

        if (nameBytes.Length > 0)
            nameBytes.AsSpan().CopyTo(span.Slice(20, nameBytes.Length));
        lz4Blob.CopyTo(span.Slice(20 + nameBytes.Length, lz4Blob.Length));

        int crcOff = 20 + nameBytes.Length + lz4Blob.Length;
        uint crc = ActionCodec.ComputeCrc32(span.Slice(0, crcOff));
        BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(crcOff, 4), crc);

        payload = buf;
        error = "";
        return true;
    }

    public static bool TryParseCatBlob(
        byte[]? payload,
        out ulong saveId,
        out string catName,
        out byte[] lz4Blob)
        => TryParseCatBlob(payload == null ? ReadOnlySpan<byte>.Empty : payload.AsSpan(), out saveId, out catName, out lz4Blob, out _);

    public static bool TryParseCatBlob(
        ReadOnlySpan<byte> payload,
        out ulong saveId,
        out string catName,
        out byte[] lz4Blob,
        out string error)
    {
        saveId = 0;
        catName = "";
        lz4Blob = Array.Empty<byte>();

        if (payload.Length < CatBlobMinBytes)
        {
            error = $"CatBlob payload truncated ({payload.Length} < {CatBlobMinBytes} B)";
            return false;
        }
        if (payload.Length > MaxFrameBytes)
        {
            error = $"CatBlob payload oversized ({payload.Length} > {MaxFrameBytes} B)";
            return false;
        }
        if (payload[0] != (byte)'M' || payload[1] != (byte)'T' || payload[2] != (byte)'M' || payload[3] != (byte)'C')
        {
            error = "Invalid CatBlob magic (expected MTMC)";
            return false;
        }
        if (payload[4] != CatBlobWireVersion)
        {
            error = $"Unsupported CatBlob wire version {payload[4]}";
            return false;
        }
        if (payload[5] != 0)
        {
            error = $"Unsupported CatBlob flags 0x{payload[5]:X2}";
            return false;
        }

        ushort nameLen = BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(6, 2));
        if (nameLen > MaxCatNameBytes)
        {
            error = $"CatBlob name length {nameLen} exceeds {MaxCatNameBytes} B cap";
            return false;
        }

        ulong parsedSaveId = BinaryPrimitives.ReadUInt64LittleEndian(payload.Slice(8, 8));
        int blobLen = BinaryPrimitives.ReadInt32LittleEndian(payload.Slice(16, 4));
        if (blobLen <= 0 || blobLen > MaxCatBlobBytes)
        {
            error = $"CatBlob data length {blobLen} out of bounds (1..{MaxCatBlobBytes})";
            return false;
        }

        int expectedLen = CatBlobMinBytes + nameLen + blobLen;
        if (payload.Length != expectedLen)
        {
            error = $"CatBlob length mismatch (got {payload.Length}, expected {expectedLen})";
            return false;
        }

        int crcOff = 20 + nameLen + blobLen;
        uint expectedCrc = BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(crcOff, 4));
        uint actualCrc = ActionCodec.ComputeCrc32(payload.Slice(0, crcOff));
        if (actualCrc != expectedCrc)
        {
            error = $"CatBlob CRC32 mismatch (got 0x{actualCrc:X8}, expected 0x{expectedCrc:X8})";
            return false;
        }

        string parsedName = "";
        if (nameLen > 0)
        {
            try
            {
                parsedName = StrictUtf8.GetString(payload.Slice(20, nameLen));
            }
            catch
            {
                error = "Invalid UTF-8 in CatBlob name";
                return false;
            }
        }

        saveId = parsedSaveId;
        catName = parsedName;
        lz4Blob = payload.Slice(20 + nameLen, blobLen).ToArray();
        error = "";
        return true;
    }

    public static byte[] BuildWireFrame(string msgType, ReadOnlySpan<byte> payload)
    {
        if (string.IsNullOrEmpty(msgType))
            throw new ArgumentException("Message type cannot be empty", nameof(msgType));

        byte[] tBytes = StrictUtf8.GetBytes(msgType);
        if (tBytes.Length == 0 || tBytes.Length > MaxMsgTypeBytes)
            throw new ArgumentOutOfRangeException(nameof(msgType), $"Message type UTF-8 length ({tBytes.Length}) out of range 1..{MaxMsgTypeBytes}");

        int totalLen = 2 + tBytes.Length + payload.Length;
        if (totalLen > MaxFrameBytes)
            throw new ArgumentOutOfRangeException(nameof(payload), $"Frame body ({totalLen} B) exceeds MaxFrameBytes ({MaxFrameBytes} B)");

        byte[] frame = new byte[4 + totalLen];
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(0, 4), totalLen);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(4, 2), (ushort)tBytes.Length);
        tBytes.AsSpan().CopyTo(frame.AsSpan(6, tBytes.Length));
        if (!payload.IsEmpty)
            payload.CopyTo(frame.AsSpan(6 + tBytes.Length, payload.Length));
        return frame;
    }

    private static bool SendFrameInternal(string msgType, ReadOnlySpan<byte> payload)
    {
        NetworkStream? stream;
        lock (_stateLock) { stream = _stream; }
        if (stream == null) return false;

        byte[] frame;
        try
        {
            frame = BuildWireFrame(msgType, payload);
        }
        catch (Exception ex)
        {
            ModTheMewCore.Log($"[VsNet] Frame rejected ('{msgType}'): {ex.Message}");
            return false;
        }

        try
        {
            lock (stream)
            {
                stream.Write(frame, 0, frame.Length);
                stream.Flush();
            }
            Interlocked.Increment(ref _sentCount);
            return true;
        }
        catch (Exception ex)
        {
            ModTheMewCore.Log($"[VsNet] Send('{msgType}') error: {ex.Message}");
            Disconnect();
            return false;
        }
    }

    public static int Poll()
    {
        int processed = 0;
        while (processed < 64 && _inbox.TryDequeue(out var ev))
        {
            processed++;
            try { OnNetEvent?.Invoke(ev); }
            catch (Exception ex) { ModTheMewCore.Log($"[VsNet] OnNetEvent handler error: {ex.Message}"); }
            LuaEngine.DispatchNetEvent(ev);
        }
        return processed;
    }

    public static void Disconnect()
    {
        DisconnectTcpOnly();
        if (MatchmakerClient.IsConnected || MatchmakerClient.IsQueuing)
            MatchmakerClient.Disconnect();
    }

    internal static void DisconnectTcpOnly()
    {
        TcpListener? listener;
        TcpClient? client;
        CancellationTokenSource? cts;
        string prevRemote;

        lock (_stateLock)
        {
            listener = _listener; _listener = null;
            client = _client; _client = null;
            _stream = null;
            cts = _cts; _cts = null;
            prevRemote = _remoteEndPoint;
            _role = "offline";
            _remoteEndPoint = "";
        }

        try { cts?.Cancel(); } catch { }
        try { listener?.Stop(); } catch { }
        try { client?.Close(); } catch { }
        if (!string.IsNullOrEmpty(prevRemote))
            ModTheMewCore.Log($"[VsNet] Disconnected ({prevRemote})");
    }

    // ── Matchmaker WebSocket Relay Inbound Dispatch ──────────────────

    internal static void NotifyRelayConnected(string remote)
    {
        _inbox.Enqueue(new NetEvent
        {
            Kind = "connected",
            Remote = string.IsNullOrEmpty(remote) ? "relay" : remote,
        });
    }

    internal static void NotifyRelayDisconnected(string remote)
    {
        _inbox.Enqueue(new NetEvent
        {
            Kind = "disconnected",
            Remote = string.IsNullOrEmpty(remote) ? "relay" : remote,
        });
    }

    internal static void HandleRelayMessage(
        string msgType,
        string payloadField,
        bool isBinary,
        string? encoding,
        int fromSeat,
        string roomCode)
    {
        if (string.IsNullOrEmpty(msgType)) return;
        string remote = string.IsNullOrEmpty(roomCode)
            ? $"relay:seat{fromSeat}"
            : $"relay:{roomCode}:seat{fromSeat}";

        if (isBinary)
        {
            if (!TryDecodeRelayBinaryBytes(payloadField, encoding, out byte[]? rawBytes) || rawBytes == null)
            {
                ModTheMewCore.Log($"[VsNet] Relay dropped undecodable binary frame '{msgType}' from {remote}");
                return;
            }
            if (rawBytes.Length > MaxFrameBytes)
            {
                ModTheMewCore.Log($"[VsNet] Relay dropped oversized binary frame '{msgType}' ({rawBytes.Length} B) from {remote}");
                return;
            }
            DispatchRelayPayloadBytes(msgType, rawBytes, remote);
            return;
        }

        string text = payloadField ?? "";
        byte[] utf8Bytes = Encoding.UTF8.GetBytes(text);
        if (utf8Bytes.Length > MaxFrameBytes)
        {
            ModTheMewCore.Log($"[VsNet] Relay dropped oversized text frame '{msgType}' ({utf8Bytes.Length} B) from {remote}");
            return;
        }

        if (msgType == MsgTypeCatBlob)
        {
            // Support hex-encoded CatBlob payloads sent over text relay frames as well
            if (TryDecodeHexBytes(text, out byte[]? hexBlob) && hexBlob != null)
            {
                DispatchRelayPayloadBytes(msgType, hexBlob, remote);
                return;
            }
        }

        Interlocked.Increment(ref _recvCount);
        _inbox.Enqueue(new NetEvent
        {
            Kind = "message",
            MsgType = msgType,
            Payload = text,
            RawPayload = utf8Bytes,
            IsBinary = false,
            Remote = remote,
        });
    }

    internal static void HandleRawBinaryWsFrame(byte[] rawFrame, string roomCode)
    {
        if (rawFrame == null || rawFrame.Length == 0 || rawFrame.Length > MaxFrameBytes)
            return;

        string remote = string.IsNullOrEmpty(roomCode) ? "relay" : $"relay:{roomCode}";

        // 1. Check if raw WS frame uses VsTransport.BuildWireFrame ([u32 totalLen][u16 typeLen][msgType][payload])
        if (rawFrame.Length >= 7)
        {
            int totalLen = BinaryPrimitives.ReadInt32LittleEndian(rawFrame.AsSpan(0, 4));
            ushort typeLen = BinaryPrimitives.ReadUInt16LittleEndian(rawFrame.AsSpan(4, 2));
            if (totalLen == rawFrame.Length - 4 && typeLen >= 1 && typeLen <= MaxMsgTypeBytes && 6 + typeLen <= rawFrame.Length)
            {
                try
                {
                    string msgType = StrictUtf8.GetString(rawFrame, 6, typeLen);
                    byte[] body = new byte[rawFrame.Length - 6 - typeLen];
                    if (body.Length > 0)
                        Buffer.BlockCopy(rawFrame, 6 + typeLen, body, 0, body.Length);
                    DispatchRelayPayloadBytes(msgType, body, remote);
                    return;
                }
                catch { }
            }
        }

        // 2. Check if raw WS frame is a bare MTMC CatBlob packet
        if (rawFrame.Length >= CatBlobMinBytes &&
            rawFrame[0] == (byte)'M' && rawFrame[1] == (byte)'T' && rawFrame[2] == (byte)'M' && rawFrame[3] == (byte)'C')
        {
            DispatchRelayPayloadBytes(MsgTypeCatBlob, rawFrame, remote);
            return;
        }

        DispatchRelayPayloadBytes("MTM_BINARY", rawFrame, remote);
    }

    private static void DispatchRelayPayloadBytes(string msgType, byte[] rawPayload, string remote)
    {
        if (msgType == MsgTypeCatBlob)
        {
            if (!TryParseCatBlob(rawPayload, out ulong saveId, out string catName, out byte[] lz4Blob, out string blobErr))
            {
                ModTheMewCore.Log($"[VsNet] Relay rejected corrupt CatBlob ({remote}): {blobErr}");
                return;
            }
            _receivedCatBlobs[saveId] = new ReceivedCatBlob
            {
                SaveId = saveId,
                CatName = catName,
                Lz4Blob = lz4Blob,
                Remote = remote,
            };
            ModTheMewCore.Log($"[VsNet] Relay received CatBlob '{catName}' (#{saveId}, {lz4Blob.Length} B) from {remote}");
        }

        var ev = BuildMessageNetEvent(msgType, rawPayload, remote);
        if (msgType == MsgTypeCatBlob && !ev.IsBinary)
        {
            ev.IsBinary = true;
            ev.Payload = Convert.ToHexString(rawPayload);
        }

        Interlocked.Increment(ref _recvCount);
        _inbox.Enqueue(ev);
    }

    private static bool TryDecodeRelayBinaryBytes(string? payload, string? encoding, out byte[]? decoded)
    {
        decoded = null;
        string s = (payload ?? "").Trim();
        if (s.Length == 0)
        {
            decoded = Array.Empty<byte>();
            return true;
        }

        if (string.Equals(encoding, "utf8", StringComparison.OrdinalIgnoreCase))
        {
            decoded = Encoding.UTF8.GetBytes(payload ?? "");
            return true;
        }

        if (string.Equals(encoding, "hex", StringComparison.OrdinalIgnoreCase))
            return TryDecodeHexBytes(s, out decoded);

        // Default / explicit base64 (including URL-safe base64 normalization)
        string norm = s.Replace('-', '+').Replace('_', '/');
        int mod = norm.Length % 4;
        if (mod == 2) norm += "==";
        else if (mod == 3) norm += "=";

        try
        {
            decoded = Convert.FromBase64String(norm);
            return true;
        }
        catch
        {
            if (string.IsNullOrEmpty(encoding) && TryDecodeHexBytes(s, out decoded))
                return true;
            return false;
        }
    }

    private static bool TryDecodeHexBytes(string raw, out byte[]? bytes)
    {
        bytes = null;
        string trimmed = raw.Trim();
        if (trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed.Substring(2);
        if (trimmed.Length == 0 || (trimmed.Length & 1) != 0)
            return false;
        try
        {
            bytes = Convert.FromHexString(trimmed);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static NetEvent BuildMessageNetEvent(string msgType, byte[] rawPayload, string remote)
    {
        bool hasBinaryMagic = rawPayload.Length >= 4 &&
                              rawPayload[0] == (byte)'M' &&
                              rawPayload[1] == (byte)'T' &&
                              rawPayload[2] == (byte)'M' &&
                              (rawPayload[3] == (byte)'A' || rawPayload[3] == (byte)'B' || rawPayload[3] == (byte)'C');

        string textPayload;
        bool isBinary;
        try
        {
            textPayload = StrictUtf8.GetString(rawPayload);
            isBinary = hasBinaryMagic || (msgType == MsgTypeCatBlob || msgType == MsgTypeAction);
        }
        catch
        {
            textPayload = Convert.ToHexString(rawPayload);
            isBinary = true;
        }

        return new NetEvent
        {
            Kind = "message",
            MsgType = msgType,
            Payload = textPayload,
            RawPayload = rawPayload,
            IsBinary = isBinary,
            Remote = remote,
        };
    }

    private static void AcceptLoop(TcpListener listener, CancellationToken ct)
    {
        try
        {
            var client = listener.AcceptTcpClient();
            client.NoDelay = true;
            var stream = client.GetStream();
            string remote = client.Client.RemoteEndPoint?.ToString() ?? "peer";

            lock (_stateLock)
            {
                if (ct.IsCancellationRequested) { client.Close(); return; }
                _client = client;
                _stream = stream;
                _role = "connected_host";
                _remoteEndPoint = remote;
            }

            ModTheMewCore.Log($"[VsNet] Peer connected from {remote}");
            _inbox.Enqueue(new NetEvent { Kind = "connected", Remote = remote });
            ReadLoop(client, stream, remote, ct);
        }
        catch (Exception ex)
        {
            if (!ct.IsCancellationRequested)
                ModTheMewCore.Log($"[VsNet] Accept stopped: {ex.Message}");
        }
    }

    private static void ReadLoop(TcpClient client, NetworkStream stream, string remote, CancellationToken ct)
    {
        byte[] chunkBuf = new byte[8192];
        var accumulator = new FrameAccumulator(remote);
        var decoded = new List<NetEvent>(4);

        try
        {
            while (!ct.IsCancellationRequested && client.Connected)
            {
                int bytesRead = stream.Read(chunkBuf, 0, chunkBuf.Length);
                if (bytesRead <= 0) break;

                decoded.Clear();
                if (!accumulator.TryPushChunk(chunkBuf.AsSpan(0, bytesRead), decoded, out string frameErr))
                {
                    ModTheMewCore.Log($"[VsNet] Framing violation ({remote}): {frameErr}");
                    break;
                }

                for (int i = 0; i < decoded.Count; i++)
                {
                    Interlocked.Increment(ref _recvCount);
                    _inbox.Enqueue(decoded[i]);
                }
            }
        }
        catch (Exception ex)
        {
            if (!ct.IsCancellationRequested)
                ModTheMewCore.Log($"[VsNet] Read error ({remote}): {ex.Message}");
        }
        finally
        {
            bool wasActive;
            lock (_stateLock)
            {
                wasActive = (_client == client);
                if (wasActive)
                {
                    _client = null;
                    _stream = null;
                    _role = _listener != null ? "hosting" : "offline";
                    _remoteEndPoint = "";
                }
            }
            try { client.Close(); } catch { }
            if (wasActive)
            {
                _inbox.Enqueue(new NetEvent { Kind = "disconnected", Remote = remote });
                ModTheMewCore.Log($"[VsNet] Peer disconnected: {remote}");
            }
        }
    }

    // ── Stateful Partial-Read TCP Frame Reassembler ──────────────────

    internal sealed class FrameAccumulator
    {
        private readonly string _remote;
        private readonly byte[] _lenHeader = new byte[4];
        private int _headerFill;
        private byte[]? _bodyBuf;
        private int _bodyExpected;
        private int _bodyFill;

        public FrameAccumulator(string remote) => _remote = remote;

        public bool TryPushChunk(ReadOnlySpan<byte> chunk, List<NetEvent> outEvents, out string error)
        {
            error = "";
            int pos = 0;

            while (pos < chunk.Length)
            {
                // Phase 1: Assemble 4-byte little-endian frame length header
                if (_headerFill < 4)
                {
                    int needed = 4 - _headerFill;
                    int take = Math.Min(needed, chunk.Length - pos);
                    chunk.Slice(pos, take).CopyTo(_lenHeader.AsSpan(_headerFill, take));
                    _headerFill += take;
                    pos += take;

                    if (_headerFill < 4)
                        break;

                    int totalLen = BinaryPrimitives.ReadInt32LittleEndian(_lenHeader);
                    if (totalLen < 3 || totalLen > MaxFrameBytes)
                    {
                        error = $"Frame length {totalLen} outside allowed range 3..{MaxFrameBytes}";
                        return false;
                    }

                    _bodyExpected = totalLen;
                    _bodyBuf = new byte[totalLen];
                    _bodyFill = 0;
                }

                // Phase 2: Assemble frame body across arbitrary TCP chunks
                if (_bodyBuf != null && _bodyFill < _bodyExpected)
                {
                    int needed = _bodyExpected - _bodyFill;
                    int take = Math.Min(needed, chunk.Length - pos);
                    chunk.Slice(pos, take).CopyTo(_bodyBuf.AsSpan(_bodyFill, take));
                    _bodyFill += take;
                    pos += take;

                    if (_bodyFill == _bodyExpected)
                    {
                        if (!TryDecodeBody(_bodyBuf, _remote, out NetEvent? ev, out error) || ev == null)
                            return false;

                        outEvents.Add(ev);
                        _headerFill = 0;
                        _bodyBuf = null;
                        _bodyExpected = 0;
                        _bodyFill = 0;
                    }
                }
            }

            return true;
        }

        private static bool TryDecodeBody(byte[] body, string remote, out NetEvent? ev, out string error)
        {
            ev = null;
            ushort typeLen = BinaryPrimitives.ReadUInt16LittleEndian(body.AsSpan(0, 2));
            if (typeLen == 0 || typeLen > MaxMsgTypeBytes || 2 + typeLen > body.Length)
            {
                error = $"Invalid msgType length {typeLen} in {body.Length}-byte frame";
                return false;
            }

            string msgType;
            try
            {
                msgType = StrictUtf8.GetString(body, 2, typeLen);
            }
            catch
            {
                error = "Invalid UTF-8 in frame msgType";
                return false;
            }

            int payloadLen = body.Length - 2 - typeLen;
            byte[] rawPayload = new byte[payloadLen];
            if (payloadLen > 0)
                Buffer.BlockCopy(body, 2 + typeLen, rawPayload, 0, payloadLen);

            ev = BuildMessageNetEvent(msgType, rawPayload, remote);
            error = "";
            return true;
        }
    }

    // ── Deterministic Framing & CatBlob Self-Test ────────────────────

    public static bool SelfTest() => SelfTest(out _);

    public static bool SelfTest(out string detail)
    {
        detail = "";
        try
        {
            byte[] fakeLz4 = new byte[512];
            for (int i = 0; i < fakeLz4.Length; i++)
                fakeLz4[i] = (byte)((i * 73 + 19) & 0xFF);

            if (!TryBuildCatBlobPayload(4242UL, "Sir Meows-a-Lot", fakeLz4, out byte[]? blobPacket, out string buildErr) || blobPacket == null)
            {
                detail = $"TryBuildCatBlobPayload failed: {buildErr}";
                return false;
            }

            if (!TryParseCatBlob(blobPacket, out ulong parsedId, out string parsedName, out byte[] parsedLz4, out string parseErr))
            {
                detail = $"TryParseCatBlob failed: {parseErr}";
                return false;
            }

            if (parsedId != 4242UL || parsedName != "Sir Meows-a-Lot" || parsedLz4.Length != fakeLz4.Length)
            {
                detail = "CatBlob round-trip header mismatch";
                return false;
            }

            for (int i = 0; i < fakeLz4.Length; i++)
            {
                if (parsedLz4[i] != fakeLz4[i])
                {
                    detail = $"CatBlob byte mismatch at {i}";
                    return false;
                }
            }

            // Corrupted CatBlob rejection
            byte[] badBlob = (byte[])blobPacket.Clone();
            badBlob[25] ^= 0x80;
            if (TryParseCatBlob(badBlob, out _, out _, out _, out _))
            {
                detail = "Accepted CRC-corrupted CatBlob";
                return false;
            }

            // Partial TCP chunk reassembly test (2 coalesced frames fed 1 byte & 7 bytes at a time)
            byte[] f1 = BuildWireFrame("VS_HELLO", Encoding.UTF8.GetBytes("ver=0.4.0;seat=1"));
            byte[] f2 = BuildWireFrame(MsgTypeCatBlob, blobPacket);
            byte[] combined = new byte[f1.Length + f2.Length];
            Buffer.BlockCopy(f1, 0, combined, 0, f1.Length);
            Buffer.BlockCopy(f2, 0, combined, f1.Length, f2.Length);

            foreach (int step in new[] { 1, 7, combined.Length })
            {
                var acc = new FrameAccumulator("selftest");
                var events = new List<NetEvent>();
                for (int off = 0; off < combined.Length; off += step)
                {
                    int take = Math.Min(step, combined.Length - off);
                    if (!acc.TryPushChunk(combined.AsSpan(off, take), events, out string accErr))
                    {
                        detail = $"FrameAccumulator step={step} failed: {accErr}";
                        return false;
                    }
                }
                if (events.Count != 2 || events[0].MsgType != "VS_HELLO" || events[0].Payload != "ver=0.4.0;seat=1" ||
                    events[1].MsgType != MsgTypeCatBlob ||
                    !TryParseCatBlob(events[1].RawPayload, out ulong rtId, out string rtName, out byte[] rtBlob) ||
                    rtId != 4242UL || rtName != "Sir Meows-a-Lot" || rtBlob.Length != fakeLz4.Length)
                {
                    detail = $"Reassembled frames mismatch at step={step}";
                    return false;
                }
            }

            // Oversized frame header rejection (> 256 KB)
            var badAcc = new FrameAccumulator("selftest");
            byte[] hugeHeader = new byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(hugeHeader, MaxFrameBytes + 1);
            if (badAcc.TryPushChunk(hugeHeader, new List<NetEvent>(), out _))
            {
                detail = "Accepted frame length exceeding MaxFrameBytes";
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
