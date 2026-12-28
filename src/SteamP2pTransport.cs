using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace ModTheMew;

/// <summary>
/// Optional dynamic runtime Steam P2P (`ISteamNetworkingMessages` + `ISteamMatchmaking`) transport
/// bound via `GetModuleHandleA("steam_api64.dll")` + `GetProcAddress` against Mewgenics's exact
/// exported flat Steamworks C symbols (`SteamAPI_SteamUser_v023`, `SteamAPI_SteamMatchmaking_v009`,
/// `SteamAPI_SteamNetworkingMessages_SteamAPI_v002`).
///
/// Automatically degrades and delegates to `VsTransport` (non-blocking TCP) whenever Steam P2P
/// interfaces are uninitialized (e.g. offline/local dev testing or two-instance loopback runs),
/// so callers get one unified lobby/packet API with zero port-forwarding online and zero friction locally.
/// </summary>
public static unsafe class SteamP2pTransport
{
    private const string KERNEL32 = "kernel32.dll";
    private const int STEAM_NET_IDENTITY_BYTES = 136; // sizeof(SteamNetworkingIdentity) in Steamworks SDK
    private const int k_ELobbyTypeFriendsOnly = 1;
    private const int k_ELobbyTypePublic = 2;
    private const int k_nSteamNetworkingSend_Reliable = 8;
    private const int k_EResultOK = 1;

    // SteamNetworkingMessage_t layout on win-x64:
    //   +0x00: void* m_pData
    //   +0x08: int32 m_cbSize
    //   +0x0C: pad
    //   +0x10: uint32 m_conn (padded to +0x18)
    //   +0x18: SteamNetworkingIdentity m_identityPeer (136 bytes)
    private const int MSG_DATA_PTR      = 0x00;
    private const int MSG_SIZE_BYTES    = 0x08;
    private const int MSG_PEER_IDENTITY = 0x18;

    [DllImport(KERNEL32, ExactSpelling = true, SetLastError = true)]
    private static extern nint GetModuleHandleA(byte* lpModuleName);

    [DllImport(KERNEL32, ExactSpelling = true, SetLastError = true)]
    private static extern nint GetProcAddress(nint hModule, byte* lpProcName);

    public sealed class P2pPacket
    {
        public ulong SenderSteamId { get; set; }
        public string SenderEndpoint { get; set; } = "";
        public int Channel { get; set; }
        public byte[] Data { get; set; } = Array.Empty<byte>();
    }

    private static readonly object _lock = new();
    private static readonly ConcurrentQueue<P2pPacket> _tcpFallbackQueue = new();
    private static bool _tcpSubscribed;

    private static bool _probed;
    private static nint _hSteamApi;

    // Resolved flat C function pointers from steam_api64.dll
    private static nint _fnSteamUser;
    private static nint _fnGetSteamId;
    private static nint _fnSteamMatchmaking;
    private static nint _fnCreateLobby;
    private static nint _fnJoinLobby;
    private static nint _fnSetLobbyData;
    private static nint _fnGetLobbyData;
    private static nint _fnSteamNetMessages;
    private static nint _fnIdentityClear;
    private static nint _fnIdentitySetSteamId64;
    private static nint _fnIdentityGetSteamId64;
    private static nint _fnSendMessageToUser;
    private static nint _fnReceiveMessagesOnChannel;
    private static nint _fnAcceptSessionWithUser;
    private static nint _fnMessageRelease;

    private static ulong _localSteamId;
    private static ulong _remotePeerSteamId;
    private static ulong _activeLobbyCallOrId;
    private static string _lobbyCode = "";
    private static string _activeBackend = "idle"; // "steam_p2p", "tcp_fallback", "idle"

    public static bool IsSteamAvailable
    {
        get
        {
            Probe();
            return GetLiveNetMessagesInterface() != 0 && LocalSteamId != 0;
        }
    }

    public static ulong LocalSteamId
    {
        get
        {
            Probe();
            RefreshLocalSteamId();
            return _localSteamId;
        }
    }

    public static ulong RemotePeerSteamId => _remotePeerSteamId;
    public static string LobbyCode => _lobbyCode;
    public static string ActiveBackend => _activeBackend;

    /// <summary>Probe loaded `steam_api64.dll` exports without forcing `LoadLibrary`.</summary>
    public static bool Probe(bool forceRefresh = false)
    {
        lock (_lock)
        {
            EnsureTcpFallbackSubscription();
            if (_probed && !forceRefresh && _hSteamApi != 0)
                return _fnSteamNetMessages != 0;

            _probed = true;
            _hSteamApi = GetModHandleAscii("steam_api64.dll");
            if (_hSteamApi == 0)
                return false;

            _fnSteamUser                = GetExportAscii(_hSteamApi, "SteamAPI_SteamUser_v023");
            _fnGetSteamId               = GetExportAscii(_hSteamApi, "SteamAPI_ISteamUser_GetSteamID");
            _fnSteamMatchmaking         = GetExportAscii(_hSteamApi, "SteamAPI_SteamMatchmaking_v009");
            _fnCreateLobby              = GetExportAscii(_hSteamApi, "SteamAPI_ISteamMatchmaking_CreateLobby");
            _fnJoinLobby                = GetExportAscii(_hSteamApi, "SteamAPI_ISteamMatchmaking_JoinLobby");
            _fnSetLobbyData             = GetExportAscii(_hSteamApi, "SteamAPI_ISteamMatchmaking_SetLobbyData");
            _fnGetLobbyData             = GetExportAscii(_hSteamApi, "SteamAPI_ISteamMatchmaking_GetLobbyData");
            _fnSteamNetMessages         = GetExportAscii(_hSteamApi, "SteamAPI_SteamNetworkingMessages_SteamAPI_v002");
            _fnIdentityClear            = GetExportAscii(_hSteamApi, "SteamAPI_SteamNetworkingIdentity_Clear");
            _fnIdentitySetSteamId64     = GetExportAscii(_hSteamApi, "SteamAPI_SteamNetworkingIdentity_SetSteamID64");
            _fnIdentityGetSteamId64     = GetExportAscii(_hSteamApi, "SteamAPI_SteamNetworkingIdentity_GetSteamID64");
            _fnSendMessageToUser        = GetExportAscii(_hSteamApi, "SteamAPI_ISteamNetworkingMessages_SendMessageToUser");
            _fnReceiveMessagesOnChannel = GetExportAscii(_hSteamApi, "SteamAPI_ISteamNetworkingMessages_ReceiveMessagesOnChannel");
            _fnAcceptSessionWithUser    = GetExportAscii(_hSteamApi, "SteamAPI_ISteamNetworkingMessages_AcceptSessionWithUser");
            _fnMessageRelease           = GetExportAscii(_hSteamApi, "SteamAPI_SteamNetworkingMessage_t_Release");

            RefreshLocalSteamId();
            return _fnSteamNetMessages != 0 && _fnSendMessageToUser != 0 && _fnReceiveMessagesOnChannel != 0;
        }
    }

    public static string StatusSummary()
    {
        bool avail = IsSteamAvailable;
        return $"SteamP2P:{_activeBackend} (steamAvail={avail}, localId=0x{_localSteamId:X}, peerId=0x{_remotePeerSteamId:X}, code='{_lobbyCode}')";
    }

    /// <summary>
    /// Host a multiplayer session via Steam P2P (`ISteamMatchmaking::CreateLobby` + direct SteamID64
    /// `MTM-S-&lt;hex&gt;` invite code), automatically falling back to `VsTransport.Host(fallbackTcpPort)`
    /// when Steam P2P is unavailable.
    /// </summary>
    public static bool CreateLobby(int maxMembers = 2, int fallbackTcpPort = 19450, bool publicLobby = false)
    {
        maxMembers = Math.Clamp(maxMembers, 2, 8);
        if (IsSteamAvailable)
        {
            try
            {
                nint mm = GetLiveMatchmakingInterface();
                if (mm != 0 && _fnCreateLobby != 0)
                {
                    int lobbyType = publicLobby ? k_ELobbyTypePublic : k_ELobbyTypeFriendsOnly;
                    _activeLobbyCallOrId = ((delegate* unmanaged[Cdecl]<nint, int, int, ulong>)_fnCreateLobby)(
                        mm, lobbyType, maxMembers);
                }

                _lobbyCode = $"MTM-S-{_localSteamId:X16}";
                _activeBackend = "steam_p2p";
                ModTheMewCore.Log($"[SteamP2P] Hosted Steam P2P session — Share invite code: {_lobbyCode}");
                return true;
            }
            catch (Exception ex)
            {
                ModTheMewCore.Log($"[SteamP2P] CreateLobby failed ({ex.Message}); falling back to TCP");
            }
        }

        if (VsTransport.Host(fallbackTcpPort))
        {
            _lobbyCode = $"MTM-T-127.0.0.1:{fallbackTcpPort}";
            _activeBackend = "tcp_fallback";
            ModTheMewCore.Log($"[SteamP2P] Steam unavailable — hosted TCP fallback on {_lobbyCode}");
            return true;
        }
        return false;
    }

    /// <summary>
    /// Join a multiplayer session using a `MTM-S-&lt;SteamID64Hex&gt;` invite code, a raw 64-bit SteamID/LobbyID,
    /// or a `MTM-T-&lt;host:port&gt;` / `host:port` TCP fallback address.
    /// </summary>
    public static bool JoinLobby(string lobbyCodeOrPeer, string fallbackTcpHost = "127.0.0.1", int fallbackTcpPort = 19450)
    {
        if (string.IsNullOrWhiteSpace(lobbyCodeOrPeer))
            return false;

        string trimmed = lobbyCodeOrPeer.Trim();

        // Explicit TCP invite code (`MTM-T-host:port` or `host:port`)
        if (trimmed.StartsWith("MTM-T-", StringComparison.OrdinalIgnoreCase) || trimmed.Contains(':'))
        {
            string addr = trimmed.StartsWith("MTM-T-", StringComparison.OrdinalIgnoreCase)
                ? trimmed.Substring(6)
                : trimmed;
            ParseHostPort(addr, fallbackTcpHost, fallbackTcpPort, out string h, out int p);
            if (VsTransport.Connect(h, p))
            {
                _lobbyCode = $"MTM-T-{h}:{p}";
                _activeBackend = "tcp_fallback";
                return true;
            }
            return false;
        }

        // Steam P2P invite code (`MTM-S-<16hex>` or decimal/hex uint64 SteamID64)
        if (TryParseSteamIdCode(trimmed, out ulong targetSteamId) && targetSteamId != 0 && IsSteamAvailable)
        {
            try
            {
                _remotePeerSteamId = targetSteamId;
                _lobbyCode = $"MTM-S-{targetSteamId:X16}";
                _activeBackend = "steam_p2p";

                // Accept P2P session proactively with host identity
                nint netMsg = GetLiveNetMessagesInterface();
                if (netMsg != 0 && _fnAcceptSessionWithUser != 0)
                {
                    byte* ident = stackalloc byte[STEAM_NET_IDENTITY_BYTES];
                    InitSteamIdentity(ident, targetSteamId);
                    ((delegate* unmanaged[Cdecl]<nint, byte*, byte>)_fnAcceptSessionWithUser)(netMsg, ident);
                }

                // If targetSteamId is a Steam Lobby CSteamID (AccountType == Chat/Lobby, high nibble 0x018...), also call JoinLobby
                if (((targetSteamId >> 52) & 0xFUL) == 8UL)
                {
                    nint mm = GetLiveMatchmakingInterface();
                    if (mm != 0 && _fnJoinLobby != 0)
                        ((delegate* unmanaged[Cdecl]<nint, ulong, ulong>)_fnJoinLobby)(mm, targetSteamId);
                }

                ModTheMewCore.Log($"[SteamP2P] Joined Steam P2P peer 0x{targetSteamId:X16}");
                return true;
            }
            catch (Exception ex)
            {
                ModTheMewCore.Log($"[SteamP2P] JoinLobby failed ({ex.Message}); falling back to TCP");
            }
        }

        // Automatic fallback to VsTransport TCP
        if (VsTransport.Connect(fallbackTcpHost, fallbackTcpPort))
        {
            _lobbyCode = $"MTM-T-{fallbackTcpHost}:{fallbackTcpPort}";
            _activeBackend = "tcp_fallback";
            return true;
        }
        return false;
    }

    public static bool SetPeerSteamId(ulong peerSteamId64)
    {
        if (peerSteamId64 == 0) return false;
        _remotePeerSteamId = peerSteamId64;
        if (IsSteamAvailable)
            _activeBackend = "steam_p2p";
        return true;
    }

    public static bool SendPacket(byte[] payload, int channel = 0)
        => payload != null && SendPacket(payload.AsSpan(), channel);

    /// <summary>
    /// Send a reliable binary frame over `ISteamNetworkingMessages` (or `VsTransport.SendTyped("P2P", ...)`
    /// when running on TCP fallback).
    /// </summary>
    public static bool SendPacket(ReadOnlySpan<byte> payload, int channel = 0)
    {
        if (payload.Length == 0 || payload.Length > VsTransport.MaxFrameBytes)
            return false;

        if (_activeBackend == "steam_p2p" && _remotePeerSteamId != 0 && IsSteamAvailable)
        {
            nint netMsg = GetLiveNetMessagesInterface();
            if (netMsg != 0 && _fnSendMessageToUser != 0)
            {
                byte* ident = stackalloc byte[STEAM_NET_IDENTITY_BYTES];
                InitSteamIdentity(ident, _remotePeerSteamId);
                fixed (byte* pData = payload)
                {
                    try
                    {
                        int eres = ((delegate* unmanaged[Cdecl]<nint, byte*, byte*, uint, int, int, int>)_fnSendMessageToUser)(
                            netMsg, ident, pData, (uint)payload.Length, k_nSteamNetworkingSend_Reliable, channel);
                        return eres == k_EResultOK;
                    }
                    catch (Exception ex)
                    {
                        ModTheMewCore.Log($"[SteamP2P] SendMessageToUser error: {ex.Message}");
                        return false;
                    }
                }
            }
        }

        if (VsTransport.IsConnected)
            return VsTransport.SendTyped("P2P", payload);

        return false;
    }

    /// <summary>
    /// Poll incoming packets from `ISteamNetworkingMessages::ReceiveMessagesOnChannel` (releasing
    /// native `SteamNetworkingMessage_t*` handles cleanly) and any TCP fallback packets.
    /// </summary>
    public static List<P2pPacket> PollPackets(int channel = 0, int maxMessages = 32)
    {
        var list = new List<P2pPacket>();
        maxMessages = Math.Clamp(maxMessages, 1, 64);

        if (IsSteamAvailable)
        {
            nint netMsg = GetLiveNetMessagesInterface();
            if (netMsg != 0 && _fnReceiveMessagesOnChannel != 0 && _fnMessageRelease != 0)
            {
                nint* msgPtrs = stackalloc nint[maxMessages];
                int count = 0;
                try
                {
                    count = ((delegate* unmanaged[Cdecl]<nint, int, nint*, int, int>)_fnReceiveMessagesOnChannel)(
                        netMsg, channel, msgPtrs, maxMessages);
                }
                catch { count = 0; }

                for (int i = 0; i < count; i++)
                {
                    nint msg = msgPtrs[i];
                    if (msg == 0) continue;
                    try
                    {
                        if (ModTheMewCore.IsReadablePub(msg, MSG_PEER_IDENTITY + STEAM_NET_IDENTITY_BYTES))
                        {
                            nint dataPtr = *(nint*)(msg + MSG_DATA_PTR);
                            int cbSize = *(int*)(msg + MSG_SIZE_BYTES);
                            ulong senderId = ReadSteamIdentityId64((byte*)(msg + MSG_PEER_IDENTITY));

                            if (senderId != 0 && _remotePeerSteamId == 0)
                            {
                                _remotePeerSteamId = senderId;
                                _activeBackend = "steam_p2p";
                                if (_fnAcceptSessionWithUser != 0)
                                    ((delegate* unmanaged[Cdecl]<nint, byte*, byte>)_fnAcceptSessionWithUser)(
                                        netMsg, (byte*)(msg + MSG_PEER_IDENTITY));
                            }

                            if (dataPtr != 0 && cbSize > 0 && cbSize <= VsTransport.MaxFrameBytes &&
                                ModTheMewCore.IsReadablePub(dataPtr, cbSize))
                            {
                                byte[] copy = new byte[cbSize];
                                Marshal.Copy(dataPtr, copy, 0, cbSize);
                                list.Add(new P2pPacket
                                {
                                    SenderSteamId = senderId,
                                    SenderEndpoint = $"steam:0x{senderId:X16}",
                                    Channel = channel,
                                    Data = copy,
                                });
                            }
                        }
                    }
                    finally
                    {
                        try { ((delegate* unmanaged[Cdecl]<nint, void>)_fnMessageRelease)(msg); }
                        catch { }
                    }
                }
            }
        }

        while (list.Count < maxMessages && _tcpFallbackQueue.TryDequeue(out var pkt))
            list.Add(pkt);

        return list;
    }

    public static void Disconnect()
    {
        if (_activeBackend == "steam_p2p" && _remotePeerSteamId != 0 && IsSteamAvailable)
        {
            try
            {
                nint netMsg = GetLiveNetMessagesInterface();
                nint fnClose = _hSteamApi != 0
                    ? GetExportAscii(_hSteamApi, "SteamAPI_ISteamNetworkingMessages_CloseSessionWithUser")
                    : 0;
                if (netMsg != 0 && fnClose != 0)
                {
                    byte* ident = stackalloc byte[STEAM_NET_IDENTITY_BYTES];
                    InitSteamIdentity(ident, _remotePeerSteamId);
                    ((delegate* unmanaged[Cdecl]<nint, byte*, byte>)fnClose)(netMsg, ident);
                }
            }
            catch { }
        }

        if (_activeBackend == "tcp_fallback")
            VsTransport.Disconnect();

        _remotePeerSteamId = 0;
        _lobbyCode = "";
        _activeBackend = "idle";
        while (_tcpFallbackQueue.TryDequeue(out _)) { }
    }

    // ── Internal Steamworks Flat-API Helpers ─────────────────────────

    private static void EnsureTcpFallbackSubscription()
    {
        if (_tcpSubscribed) return;
        _tcpSubscribed = true;
        VsTransport.OnNetEvent += ev =>
        {
            if (ev.Kind == "message" && string.Equals(ev.MsgType, "P2P", StringComparison.Ordinal))
            {
                byte[] bytes = ev.RawPayload.Length > 0 ? ev.RawPayload : Encoding.UTF8.GetBytes(ev.Payload ?? "");
                _tcpFallbackQueue.Enqueue(new P2pPacket
                {
                    SenderSteamId = 0,
                    SenderEndpoint = ev.Remote ?? "tcp",
                    Channel = 0,
                    Data = bytes,
                });
            }
        };
    }

    private static void RefreshLocalSteamId()
    {
        if (_fnSteamUser == 0 || _fnGetSteamId == 0) return;
        try
        {
            nint user = ((delegate* unmanaged[Cdecl]<nint>)_fnSteamUser)();
            if (user != 0)
                _localSteamId = ((delegate* unmanaged[Cdecl]<nint, ulong>)_fnGetSteamId)(user);
        }
        catch { }
    }

    private static nint GetLiveMatchmakingInterface()
    {
        if (_fnSteamMatchmaking == 0) return 0;
        try { return ((delegate* unmanaged[Cdecl]<nint>)_fnSteamMatchmaking)(); }
        catch { return 0; }
    }

    private static nint GetLiveNetMessagesInterface()
    {
        if (_fnSteamNetMessages == 0) return 0;
        try { return ((delegate* unmanaged[Cdecl]<nint>)_fnSteamNetMessages)(); }
        catch { return 0; }
    }

    private static void InitSteamIdentity(byte* ident136, ulong steamId64)
    {
        NativeMemory.Clear(ident136, STEAM_NET_IDENTITY_BYTES);
        if (_fnIdentityClear != 0)
            ((delegate* unmanaged[Cdecl]<byte*, void>)_fnIdentityClear)(ident136);
        if (_fnIdentitySetSteamId64 != 0)
        {
            ((delegate* unmanaged[Cdecl]<byte*, ulong, void>)_fnIdentitySetSteamId64)(ident136, steamId64);
        }
        else
        {
            // Fallback SteamNetworkingIdentity layout: m_eType = k_ESteamNetworkingIdentityType_SteamID (16), m_cbSize = 8, m_steamID64 @ +8
            *(int*)(ident136 + 0) = 16;
            *(int*)(ident136 + 4) = 8;
            *(ulong*)(ident136 + 8) = steamId64;
        }
    }

    private static ulong ReadSteamIdentityId64(byte* ident136)
    {
        if (_fnIdentityGetSteamId64 != 0)
        {
            try { return ((delegate* unmanaged[Cdecl]<byte*, ulong>)_fnIdentityGetSteamId64)(ident136); }
            catch { }
        }
        return *(int*)ident136 == 16 ? *(ulong*)(ident136 + 8) : 0;
    }

    private static bool TryParseSteamIdCode(string code, out ulong steamId64)
    {
        steamId64 = 0;
        string s = code.Trim();
        if (s.StartsWith("MTM-S-", StringComparison.OrdinalIgnoreCase))
            s = s.Substring(6);
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return ulong.TryParse(s.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out steamId64);
        if (s.Length == 16 && ulong.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out steamId64))
            return true;
        return ulong.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out steamId64);
    }

    private static void ParseHostPort(string input, string defHost, int defPort, out string host, out int port)
    {
        host = defHost;
        port = defPort;
        int colon = input.LastIndexOf(':');
        if (colon > 0 && colon + 1 < input.Length)
        {
            host = input.Substring(0, colon).Trim();
            if (!int.TryParse(input.Substring(colon + 1).Trim(), out port) || port <= 0 || port > 65535)
                port = defPort;
        }
        else if (!string.IsNullOrWhiteSpace(input))
        {
            host = input.Trim();
        }
    }

    private static nint GetModHandleAscii(string asciiName)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(asciiName + "\0");
        fixed (byte* p = bytes)
            return GetModuleHandleA(p);
    }

    private static nint GetExportAscii(nint hMod, string procName)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(procName + "\0");
        fixed (byte* p = bytes)
            return GetProcAddress(hMod, p);
    }
}
