using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace ModTheMew;

/// <summary>
/// Native Flash/SWF `F9` Multiplayer Lobby &amp; Retired-Cat Draft screen.
/// Backed by the existing 13 `MTM_Lobby*` C-ABI exports in `ModTheMewBoot.dll`
/// (synchronized via `MTM_SwfLobbyCommand`) so native plugins like `ModTheMewMP.dll`
/// work identically with zero ABI changes while rendering natively inside Mewgenics's
/// SWF engine instead of Dear ImGui.
/// </summary>
public static unsafe class NativeSwfLobby
{
    public const string PANEL_ID = "__mtm_swf_lobby";

    private static readonly string[] ModeLabels =
    {
        "Hotseat 1v1",
        "Online Ranked 1v1 (Relay)",
        "Private Room (Code)",
        "Online Co-op 2v2",
        "Direct TCP Host",
        "Direct TCP Join",
        "4v4 AI Tournament",
    };

    private static readonly string[] ArenaLabels =
    {
        "Open Pit (10x10)",
        "Four Pillars (10x10)",
        "Twin Bridges (10x10)",
    };

    private static bool _installed;
    private static bool _swfVisible;
    private static string _lastVersionToken = "";
    private static int _selectedRosterIdx;
    private static int _selectedP1Idx;
    private static int _selectedP2Idx;
    private static int _curModeIdx;
    private static int _curArenaIdx;
    private static string _curRoomCode = "";
    private static string _curAddr = "127.0.0.1:27015";
    private static uint _lastRoomCodeVersion;
    private static readonly byte[] _cmdBuf = new byte[65536];

    public static bool IsSwfVisible => _swfVisible && NativeSwfUi.IsPanelVisible(PANEL_ID);

    public static void Install()
    {
        if (_installed) return;
        _installed = true;
        NativeSwfUi.SetManagedActionCallback(PANEL_ID, OnLobbyWidgetAction);
    }

    internal static void TickOnMainThread()
    {
        if (!_installed || !NativeSwfUi.IsAvailable) return;

        string token = ExecLobbyCmd("version", "");
        if (string.IsNullOrEmpty(token)) return;
        if (string.Equals(token, _lastVersionToken, StringComparison.Ordinal))
            return;

        _lastVersionToken = token;
        int colon = token.IndexOf(':');
        bool wantVisible = colon >= 0 && token.Substring(colon + 1).Trim() == "1";

        if (!wantVisible)
        {
            if (_swfVisible)
            {
                _swfVisible = false;
                NativeSwfUi.SetPanelVisible(PANEL_ID, false);
            }
            return;
        }

        bool justOpened = !_swfVisible;
        string snapJson = ExecLobbyCmd("snapshot", "");
        if (string.IsNullOrWhiteSpace(snapJson)) return;

        Dictionary<string, object?> snap;
        try { snap = ModStorage.ParseJsonObject(snapJson); }
        catch { return; }

        // If just opened with an empty roster, trigger refresh once (mirrors ImGui lobby UX)
        if (justOpened &&
            snap.TryGetValue("roster", out object? rObj) &&
            rObj is List<object?> rList && rList.Count == 0)
        {
            ExecLobbyCmd("refresh", "");
            snapJson = ExecLobbyCmd("snapshot", "");
            if (!string.IsNullOrWhiteSpace(snapJson))
            {
                try { snap = ModStorage.ParseJsonObject(snapJson); }
                catch { }
            }
        }

        _swfVisible = true;
        PushLobbyPanelSpec(snap);
    }

    private static void PushLobbyPanelSpec(Dictionary<string, object?> snap)
    {
        _curModeIdx  = Math.Clamp(GetInt(snap, "modeIdx", 0), 0, ModeLabels.Length - 1);
        _curArenaIdx = Math.Clamp(GetInt(snap, "arenaIdx", 0), 0, ArenaLabels.Length - 1);
        int bannerKind = GetInt(snap, "bannerKind", 0);
        bool isQueued  = GetBool(snap, "isQueued", false);
        uint rcVer     = (uint)Math.Max(0, GetInt(snap, "roomCodeVersion", 0));

        string banner = GetStr(snap, "banner", "");
        string status = GetStr(snap, "status", "Ready — select cats to draft or pick a mode.");
        string room   = GetStr(snap, "roomCode", "");
        string addr   = GetStr(snap, "addr", "127.0.0.1:27015");

        if (rcVer != _lastRoomCodeVersion || string.IsNullOrEmpty(_curRoomCode))
        {
            _lastRoomCodeVersion = rcVer;
            _curRoomCode = room;
        }
        if (!string.IsNullOrEmpty(addr))
            _curAddr = addr;

        var rosterLabels = ExtractCatLabels(snap, "roster");
        var p1Labels     = ExtractCatLabels(snap, "p1");
        var p2Labels     = ExtractCatLabels(snap, "p2");

        if (_selectedRosterIdx >= rosterLabels.Count) _selectedRosterIdx = Math.Max(0, rosterLabels.Count - 1);
        if (_selectedP1Idx >= p1Labels.Count)         _selectedP1Idx     = Math.Max(0, p1Labels.Count - 1);
        if (_selectedP2Idx >= p2Labels.Count)         _selectedP2Idx     = Math.Max(0, p2Labels.Count - 1);

        int accentKind = bannerKind switch
        {
            1 => NativeSwfUi.ACCENT_BLUE,
            2 => NativeSwfUi.ACCENT_CRIMSON,
            3 => NativeSwfUi.ACCENT_GOLD,
            _ => NativeSwfUi.ACCENT_GOLD,
        };

        string bannerColor = bannerKind switch
        {
            2 => "#B8282C",
            3 => "#8F5E0A",
            1 => "#1F4F8A",
            _ => "#4A3F35",
        };

        string bannerText = string.IsNullOrWhiteSpace(banner)
            ? $"Mode: {ModeLabels[_curModeIdx]}  |  Arena: {ArenaLabels[_curArenaIdx]}"
            : banner;

        var modeList  = new List<object?>(ModeLabels.Length);
        for (int i = 0; i < ModeLabels.Length; i++) modeList.Add(ModeLabels[i]);
        var arenaList = new List<object?>(ArenaLabels.Length);
        for (int i = 0; i < ArenaLabels.Length; i++) arenaList.Add(ArenaLabels[i]);

        var widgets = new List<object?>
        {
            // 1. Live Banner / Alert Bar (always present for zero-flicker in-place updates)
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["type"]  = "text",
                ["id"]    = "banner",
                ["label"] = bannerText,
                ["color"] = bannerColor,
            },

            // 2. Three-column Roster | Team P1 | Team P2 lists
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["type"]    = "row",
                ["spacing"] = 12,
                ["widgets"] = new List<object?>
                {
                    new Dictionary<string, object?>(StringComparer.Ordinal)
                    {
                        ["type"]          = "list",
                        ["id"]            = "roster",
                        ["label"]         = $"Retired Cat Roster ({rosterLabels.Count})",
                        ["width"]         = 432,
                        ["height"]        = 222,
                        ["items"]         = rosterLabels,
                        ["selectedIndex"] = _selectedRosterIdx,
                    },
                    new Dictionary<string, object?>(StringComparer.Ordinal)
                    {
                        ["type"]          = "list",
                        ["id"]            = "p1",
                        ["label"]         = $"Team P1 Squad ({p1Labels.Count})",
                        ["width"]         = 332,
                        ["height"]        = 222,
                        ["items"]         = p1Labels,
                        ["selectedIndex"] = _selectedP1Idx,
                    },
                    new Dictionary<string, object?>(StringComparer.Ordinal)
                    {
                        ["type"]          = "list",
                        ["id"]            = "p2",
                        ["label"]         = $"Team P2 Squad ({p2Labels.Count})",
                        ["width"]         = 332,
                        ["height"]        = 222,
                        ["items"]         = p2Labels,
                        ["selectedIndex"] = _selectedP2Idx,
                    },
                },
            },

            // 3. Squad Draft Controls
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["type"]    = "row",
                ["spacing"] = 8,
                ["widgets"] = new List<object?>
                {
                    MakeBtn("refresh",      "Refresh",     132, 34, true, false),
                    MakeBtn("draft_p1",     "Add -> P1",   152, 34, rosterLabels.Count > 0, false),
                    MakeBtn("draft_p2",     "Add -> P2",   152, 34, rosterLabels.Count > 0, false),
                    MakeBtn("auto_draft",   "Auto-Draft",  160, 34, rosterLabels.Count > 0, false),
                    MakeBtn("remove_p1",    "Remove P1",   156, 34, p1Labels.Count > 0, false),
                    MakeBtn("remove_p2",    "Remove P2",   156, 34, p2Labels.Count > 0, false),
                    MakeBtn("clear_squads", "Clear",       128, 34, (p1Labels.Count + p2Labels.Count) > 0, false),
                },
            },

            // 4. Mode & Arena Cyclers
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["type"]    = "row",
                ["spacing"] = 14,
                ["widgets"] = new List<object?>
                {
                    new Dictionary<string, object?>(StringComparer.Ordinal)
                    {
                        ["type"]          = "combo",
                        ["id"]            = "mode",
                        ["label"]         = "Mode",
                        ["width"]         = 552,
                        ["height"]        = 34,
                        ["items"]         = modeList,
                        ["selectedIndex"] = _curModeIdx,
                    },
                    new Dictionary<string, object?>(StringComparer.Ordinal)
                    {
                        ["type"]          = "combo",
                        ["id"]            = "arena",
                        ["label"]         = "Arena",
                        ["width"]         = 552,
                        ["height"]        = 34,
                        ["items"]         = arenaList,
                        ["selectedIndex"] = _curArenaIdx,
                    },
                },
            },

            // 5. Room Code + Copy + Direct TCP Address
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["type"]    = "row",
                ["spacing"] = 10,
                ["widgets"] = new List<object?>
                {
                    new Dictionary<string, object?>(StringComparer.Ordinal)
                    {
                        ["type"]        = "input_text",
                        ["id"]          = "room_code",
                        ["label"]       = "Room",
                        ["placeholder"] = "Enter Code",
                        ["value"]       = _curRoomCode,
                        ["maxLen"]      = 64,
                        ["width"]       = 350,
                        ["height"]      = 34,
                    },
                    MakeBtn("copy_code", "Copy Code", 148, 34, !string.IsNullOrWhiteSpace(_curRoomCode), false),
                    new Dictionary<string, object?>(StringComparer.Ordinal)
                    {
                        ["type"]        = "input_text",
                        ["id"]          = "addr",
                        ["label"]       = "TCP",
                        ["placeholder"] = "127.0.0.1:27015",
                        ["value"]       = _curAddr,
                        ["maxLen"]      = 192,
                        ["width"]       = 600,
                        ["height"]      = 34,
                    },
                },
            },

            // 6. Primary Match & Queue Action Bar
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["type"]    = "row",
                ["spacing"] = 8,
                ["widgets"] = new List<object?>
                {
                    MakeBtn("launch",       "Launch VS Match", 190, 38, true, true),
                    MakeBtn("find_match",   isQueued ? "Queued..." : "Find Match", 138, 38, !isQueued, false),
                    MakeBtn("create_room",  "Create Room",     146, 38, true, false),
                    MakeBtn("cancel_queue", "Cancel Queue",    142, 38, true, false),
                    MakeBtn("rematch",      "Rematch",         118, 38, true, false),
                    MakeBtn("clear_arena",  "Clear Arena",     134, 38, true, false),
                    MakeBtn("open_chat",    "Chat",             96, 38, true, false),
                    MakeBtn("close",        "Close",            96, 38, true, false),
                },
            },

            // 7. Divider + Bottom Status Line
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["type"] = "separator",
            },
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["type"]  = "text",
                ["id"]    = "status",
                ["label"] = status,
                ["muted"] = true,
            },
        };

        var spec = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["title"]         = "ModTheMew — Multiplayer Lobby & Retired-Cat Draft (F9)",
            ["anchor"]        = "center",
            ["width"]         = 1160,
            ["height"]        = 648,
            ["visible"]       = true,
            ["closable"]      = true,
            ["titleBar"]      = true,
            ["dimBackground"] = true,
            ["modal"]         = true,
            ["accentKind"]    = accentKind,
            ["widgets"]       = widgets,
        };

        NativeSwfUi.UpsertPanel(PANEL_ID, ModStorage.ToJson(spec, indented: false));
    }

    private static void OnLobbyWidgetAction(string panelId, string widgetId, string payloadJson)
    {
        Dictionary<string, object?>? payload = null;
        if (!string.IsNullOrWhiteSpace(payloadJson))
        {
            try { payload = ModStorage.ParseJsonObject(payloadJson); }
            catch { }
        }

        switch (widgetId)
        {
            case "roster":
                if (payload != null) _selectedRosterIdx = GetInt(payload, "roster", _selectedRosterIdx);
                return;

            case "p1":
                if (payload != null) _selectedP1Idx = GetInt(payload, "p1", _selectedP1Idx);
                return;

            case "p2":
                if (payload != null) _selectedP2Idx = GetInt(payload, "p2", _selectedP2Idx);
                return;

            case "refresh":
                ExecLobbyCmd("refresh", "");
                break;

            case "draft_p1":
                ExecLobbyCmd("draft_p1", _selectedRosterIdx.ToString(CultureInfo.InvariantCulture));
                break;

            case "draft_p2":
                ExecLobbyCmd("draft_p2", _selectedRosterIdx.ToString(CultureInfo.InvariantCulture));
                break;

            case "remove_p1":
                ExecLobbyCmd("remove_p1", _selectedP1Idx.ToString(CultureInfo.InvariantCulture));
                break;

            case "remove_p2":
                ExecLobbyCmd("remove_p2", _selectedP2Idx.ToString(CultureInfo.InvariantCulture));
                break;

            case "clear_squads":
                ExecLobbyCmd("clear_squads", "");
                break;

            case "auto_draft":
                ExecLobbyCmd("auto_draft", "");
                break;

            case "mode":
                if (payload != null)
                {
                    int m = GetInt(payload, "mode", _curModeIdx);
                    _curModeIdx = Math.Clamp(m, 0, ModeLabels.Length - 1);
                    ExecLobbyCmd("set_mode", _curModeIdx.ToString(CultureInfo.InvariantCulture));
                }
                break;

            case "arena":
                if (payload != null)
                {
                    int a = GetInt(payload, "arena", _curArenaIdx);
                    _curArenaIdx = Math.Clamp(a, 0, ArenaLabels.Length - 1);
                    ExecLobbyCmd("set_arena", _curArenaIdx.ToString(CultureInfo.InvariantCulture));
                }
                break;

            case "room_code":
                if (payload != null)
                {
                    _curRoomCode = GetStr(payload, "room_code", _curRoomCode);
                    ExecLobbyCmd("set_room_code", _curRoomCode);
                }
                break;

            case "addr":
                if (payload != null)
                {
                    _curAddr = GetStr(payload, "addr", _curAddr);
                    ExecLobbyCmd("set_addr", _curAddr);
                }
                break;

            case "copy_code":
                ExecLobbyCmd("copy_clipboard", _curRoomCode);
                NativeSwfUi.ShowToast(string.IsNullOrWhiteSpace(_curRoomCode)
                    ? "No room code to copy"
                    : $"Copied room code: {_curRoomCode}", 2200, NativeSwfUi.TOAST_SUCCESS);
                break;

            case "launch":
                ExecLobbyCmd("launch", _curModeIdx.ToString(CultureInfo.InvariantCulture));
                break;

            case "find_match":
                ExecLobbyCmd("launch", "1"); // Online Ranked 1v1 (Relay)
                break;

            case "create_room":
                ExecLobbyCmd("set_room_code", "");
                ExecLobbyCmd("launch", "2"); // Private Room (Code)
                break;

            case "cancel_queue":
                ExecLobbyCmd("action", "cancel_queue");
                break;

            case "rematch":
                ExecLobbyCmd("action", "rematch");
                break;

            case "clear_arena":
                ExecLobbyCmd("action", "clear_arena");
                break;

            case "open_chat":
                ExecLobbyCmd("action", "open_chat");
                break;

            case "close":
            case "__close__":
                _swfVisible = false;
                NativeSwfUi.SetPanelVisible(PANEL_ID, false);
                ExecLobbyCmd("set_visible", "0");
                break;
        }
    }

    private static Dictionary<string, object?> MakeBtn(string id, string label, double w, double h, bool enabled, bool accent)
        => new(StringComparer.Ordinal)
        {
            ["type"]    = "button",
            ["id"]      = id,
            ["label"]   = label,
            ["width"]   = w,
            ["height"]  = h,
            ["enabled"] = enabled,
            ["accent"]  = accent,
        };

    private static List<object?> ExtractCatLabels(Dictionary<string, object?> snap, string key)
    {
        var list = new List<object?>();
        if (!snap.TryGetValue(key, out object? obj) || obj is not List<object?> arr)
            return list;
        for (int i = 0; i < arr.Count; i++)
        {
            if (arr[i] is Dictionary<string, object?> cat)
                list.Add(GetStr(cat, "label", $"Cat #{i + 1}"));
        }
        return list;
    }

    private static string ExecLobbyCmd(string cmd, string arg)
    {
        try
        {
            fixed (byte* p = _cmdBuf)
            {
                p[0] = 0;
                int rc = NativeSwfUi.MTM_SwfLobbyCommand(cmd, arg ?? "", p, _cmdBuf.Length);
                if (rc != 0) return "";
                int len = 0;
                while (len < _cmdBuf.Length && p[len] != 0) len++;
                return len > 0 ? Encoding.UTF8.GetString(_cmdBuf, 0, len) : "";
            }
        }
        catch
        {
            return "";
        }
    }

    private static string GetStr(Dictionary<string, object?> d, string key, string def)
        => d.TryGetValue(key, out object? v) && v is string s ? s : def;

    private static bool GetBool(Dictionary<string, object?> d, string key, bool def)
    {
        if (!d.TryGetValue(key, out object? v) || v == null) return def;
        if (v is bool b) return b;
        if (v is double dv) return Math.Abs(dv) > 1e-9;
        if (v is int iv) return iv != 0;
        return def;
    }

    private static int GetInt(Dictionary<string, object?> d, string key, int def)
    {
        if (!d.TryGetValue(key, out object? v) || v == null) return def;
        try { return Convert.ToInt32(v, CultureInfo.InvariantCulture); }
        catch { return def; }
    }
}
