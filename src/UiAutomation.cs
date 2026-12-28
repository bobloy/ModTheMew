using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

namespace ModTheMew;

/// <summary>
/// Zero-mouse in-process UI automation (Button::Setup / Button::update / Button::Click)
/// and native error/dialog capture bridge (MessageBoxA/W/ExA/ExW + VEH + Lua errors).
/// </summary>
public static unsafe class UiAutomation
{
    private const string BOOT = "ModTheMewBoot.dll";

    // Verified glaiel::Button offsets (v1.1.21239)
    public const int BTN_NAME  = 504; // 0x1F8 std::string button name
    public const int BTN_STATE = 752; // 0x2F0 int32 (0=up,1=over,2=down,3=sel,4=disabled,5=enable)

    [DllImport(BOOT, CallingConvention = CallingConvention.Cdecl)]
    private static extern int MTM_InstallErrorCapture(nint cb);

    [DllImport(BOOT, CallingConvention = CallingConvention.Cdecl)]
    private static extern void MTM_SetAutoDismissDialogs(int enabled);

    [DllImport(BOOT, CallingConvention = CallingConvention.Cdecl)]
    private static extern int MTM_RequestGameQuit();

    public sealed class ErrorRecord
    {
        public string Timestamp = "";
        public string Kind = "";
        public string Title = "";
        public string Text = "";
    }

    public sealed class ButtonRecord
    {
        public nint Ptr;
        public string Name = "";
        public string SetupLabel = "";
        public int State;
        public long LastSeenMs;
    }

    public sealed class ClickRequest
    {
        public string Pattern = "";
        public bool Force;
        public readonly ManualResetEventSlim Done = new(false);
        public bool Succeeded;
        public string MatchedName = "";
        public nint MatchedPtr;
    }

    private static readonly object _errLock = new();
    private static readonly List<ErrorRecord> _errors = new();

    private static readonly object _btnLock = new();
    private static readonly Dictionary<nint, ButtonRecord> _buttons = new();
    private static readonly Dictionary<nint, string> _setupLabels = new();
    private static readonly Dictionary<nint, string> _syntheticLabels = new();
    private static ClickRequest? _pendingClick;

    // ── Error Capture ────────────────────────────────────────────────

    public static void InitErrorCapture()
    {
        try
        {
            MTM_InstallErrorCapture((nint)(delegate* unmanaged[Cdecl]<byte*, byte*, byte*, void>)&OnNativeError);
            ModTheMewCore.Log("[ErrCap] Native MessageBoxA/W + VEH error capture active (modthemew_errors.log)");
        }
        catch (Exception ex)
        {
            ModTheMewCore.Log($"[ErrCap] Native error capture unavailable: {ex.Message}");
        }
    }

    public static void SetAutoDismissDialogs(bool enabled)
    {
        try { MTM_SetAutoDismissDialogs(enabled ? 1 : 0); } catch { }
    }

    public static int RequestGameQuit()
    {
        try { return MTM_RequestGameQuit(); } catch { return 0; }
    }

    public static void RecordLuaError(string source, string message)
    {
        var rec = new ErrorRecord
        {
            Timestamp = DateTime.Now.ToString("HH:mm:ss.fff"),
            Kind = "LuaError",
            Title = source,
            Text = message,
        };
        lock (_errLock)
        {
            if (_errors.Count >= 200) _errors.RemoveAt(0);
            _errors.Add(rec);
        }
    }

    public static List<ErrorRecord> GetErrors()
    {
        lock (_errLock) return new List<ErrorRecord>(_errors);
    }

    public static int ErrorCount
    {
        get { lock (_errLock) return _errors.Count; }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnNativeError(byte* kindUtf8, byte* titleUtf8, byte* textUtf8)
    {
        try
        {
            string kind = kindUtf8 != null ? (Marshal.PtrToStringUTF8((nint)kindUtf8) ?? "native") : "native";
            string title = titleUtf8 != null ? (Marshal.PtrToStringUTF8((nint)titleUtf8) ?? "") : "";
            string text = textUtf8 != null ? (Marshal.PtrToStringUTF8((nint)textUtf8) ?? "") : "";

            var rec = new ErrorRecord
            {
                Timestamp = DateTime.Now.ToString("HH:mm:ss.fff"),
                Kind = kind,
                Title = title,
                Text = text,
            };
            lock (_errLock)
            {
                if (_errors.Count >= 200) _errors.RemoveAt(0);
                _errors.Add(rec);
            }
            ModTheMewCore.Log($"[NATIVE_ERROR] [{kind}] title=\"{title}\" text=\"{text}\"");
        }
        catch { }
    }

    // ── Zero-Mouse Button Registry & In-Process Click ────────────────

    public static void OnButtonSetup(nint buttonPtr, nint labelStdStringPtr)
    {
        if (buttonPtr == 0 || labelStdStringPtr == 0) return;
        try
        {
            if (!ModTheMewCore.IsReadablePub(labelStdStringPtr, 32)) return;
            string label = GameData.ReadGString(labelStdStringPtr);
            if (!string.IsNullOrWhiteSpace(label) && label.Length < 128)
            {
                lock (_btnLock)
                {
                    _syntheticLabels.Remove(buttonPtr);
                    _setupLabels[buttonPtr] = label;
                }
            }
        }
        catch { }
    }

    /// <summary>
    /// Register a cloned or repurposed native SWF button under an explicit automation name/label
    /// so `mew_ctl.py` / `UiAutomation.ClickButtonSync` addresses it cleanly without colliding with
    /// its borrowed FMOD `sound_event_prefix` (`BTN_NAME`).
    /// </summary>
    public static void RegisterSyntheticButton(nint buttonPtr, string label)
    {
        if (buttonPtr == 0 || string.IsNullOrWhiteSpace(label)) return;
        int state = 0;
        try
        {
            if (ModTheMewCore.IsReadablePub(buttonPtr + BTN_STATE, 4))
                state = *(int*)(buttonPtr + BTN_STATE);
        }
        catch { }

        long now = Environment.TickCount64;
        lock (_btnLock)
        {
            _syntheticLabels[buttonPtr] = label;
            _setupLabels[buttonPtr] = label;
            if (!_buttons.TryGetValue(buttonPtr, out var rec))
            {
                rec = new ButtonRecord { Ptr = buttonPtr };
                _buttons[buttonPtr] = rec;
            }
            rec.Name = label;
            rec.SetupLabel = label;
            rec.State = state;
            rec.LastSeenMs = now;
        }
    }

    public static void UnregisterSyntheticButton(nint buttonPtr)
    {
        if (buttonPtr == 0) return;
        lock (_btnLock)
        {
            if (_syntheticLabels.Remove(buttonPtr))
            {
                _setupLabels.Remove(buttonPtr);
                _buttons.Remove(buttonPtr);
            }
        }
    }

    /// <summary>
    /// Called on the game thread right after Button::update(buttonPtr) completes.
    /// Records live button metadata and executes any pending in-process ClickRequest.
    /// </summary>
    public static void OnButtonUpdate(nint buttonPtr)
    {
        if (buttonPtr != 0 && !InGameMenu.HasDirector)
            InGameMenu.TryCaptureDirectorFromComponent(buttonPtr);
        ModTheMewCore.OnGameThreadTick();
        if (buttonPtr == 0) return;

        string name = "";
        int state = -1;
        try
        {
            if (ModTheMewCore.IsReadablePub(buttonPtr + BTN_NAME, 32))
            {
                string raw = GameData.ReadGString(buttonPtr + BTN_NAME);
                if (raw.Length > 0 && raw.Length < 96) name = raw;
            }
            if (ModTheMewCore.IsReadablePub(buttonPtr + BTN_STATE, 4))
                state = *(int*)(buttonPtr + BTN_STATE);
        }
        catch { }

        long now = Environment.TickCount64;
        ClickRequest? clickToFire = null;
        string effectiveName = name;

        lock (_btnLock)
        {
            _setupLabels.TryGetValue(buttonPtr, out var setupLbl);
            if (_syntheticLabels.TryGetValue(buttonPtr, out var syntheticLbl) && !string.IsNullOrEmpty(syntheticLbl))
            {
                effectiveName = syntheticLbl;
                setupLbl = syntheticLbl;
            }
            else if (string.IsNullOrEmpty(effectiveName) && !string.IsNullOrEmpty(setupLbl))
            {
                effectiveName = setupLbl;
            }

            if (!string.IsNullOrEmpty(effectiveName))
            {
                if (!_buttons.TryGetValue(buttonPtr, out var rec))
                {
                    rec = new ButtonRecord { Ptr = buttonPtr };
                    _buttons[buttonPtr] = rec;
                }
                rec.Name = effectiveName;
                rec.SetupLabel = setupLbl ?? "";
                rec.State = state;
                rec.LastSeenMs = now;
            }

            if (_pendingClick != null && !string.IsNullOrEmpty(effectiveName))
            {
                if (MatchesButton(_pendingClick.Pattern, effectiveName, setupLbl ?? ""))
                {
                    clickToFire = _pendingClick;
                    clickToFire.MatchedName = effectiveName;
                    clickToFire.MatchedPtr = buttonPtr;
                    _pendingClick = null;
                }
            }
        }

        if (clickToFire != null)
        {
            bool ok = InvokeButtonClick(buttonPtr, clickToFire.Force);
            clickToFire.Succeeded = ok;
            ModTheMewCore.Log($"[UiAuto] In-process Button::Click '{clickToFire.MatchedName}' (0x{buttonPtr:X}) -> ok={ok}");
            clickToFire.Done.Set();
        }
    }

    public static List<ButtonRecord> GetLiveButtons(long maxAgeMs = 1500)
    {
        long now = Environment.TickCount64;
        var result = new List<ButtonRecord>();
        lock (_btnLock)
        {
            var stale = new List<nint>();
            foreach (var kv in _buttons)
            {
                if (now - kv.Value.LastSeenMs <= maxAgeMs)
                {
                    result.Add(new ButtonRecord
                    {
                        Ptr = kv.Value.Ptr,
                        Name = kv.Value.Name,
                        SetupLabel = kv.Value.SetupLabel,
                        State = kv.Value.State,
                        LastSeenMs = kv.Value.LastSeenMs,
                    });
                }
                else if (now - kv.Value.LastSeenMs > 15000)
                {
                    stale.Add(kv.Key);
                }
            }
            foreach (var k in stale) _buttons.Remove(k);
        }
        return result;
    }

    /// <summary>Arm an in-process Button::Click without moving the OS cursor.</summary>
    public static ClickRequest ArmButtonClick(string pattern, bool force = false)
    {
        var req = new ClickRequest { Pattern = pattern ?? "", Force = force };
        lock (_btnLock)
        {
            _pendingClick?.Done.Set();
            _pendingClick = req;
        }
        return req;
    }

    public static bool ClickButtonSync(string pattern, int timeoutMs, out string matchedName, out nint matchedPtr, bool force = false)
    {
        matchedName = "";
        matchedPtr = 0;
        var req = ArmButtonClick(pattern, force);
        if (!req.Done.Wait(timeoutMs))
        {
            lock (_btnLock)
            {
                if (_pendingClick == req) _pendingClick = null;
            }
            return false;
        }
        matchedName = req.MatchedName;
        matchedPtr = req.MatchedPtr;
        return req.Succeeded;
    }

    private static bool MatchesButton(string pattern, string name, string setupLabel)
    {
        if (string.IsNullOrWhiteSpace(pattern)) return false;
        // Exact match preferred; also accept case-insensitive exact match on either name or setupLabel
        if (string.Equals(name, pattern, StringComparison.OrdinalIgnoreCase)) return true;
        if (!string.IsNullOrEmpty(setupLabel) && string.Equals(setupLabel, pattern, StringComparison.OrdinalIgnoreCase)) return true;
        // Substring fallback only when pattern has >= 4 chars
        if (pattern.Length >= 4)
        {
            if (name.Contains(pattern, StringComparison.OrdinalIgnoreCase)) return true;
            if (!string.IsNullOrEmpty(setupLabel) && setupLabel.Contains(pattern, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private static bool InvokeButtonClick(nint buttonPtr, bool force)
    {
        var fn = GameResolver.Get("ButtonClick");
        if (fn == null || !fn.Ok || buttonPtr == 0) return false;
        try
        {
            ((delegate* unmanaged[Cdecl]<nint, byte, void>)fn.Addr)(buttonPtr, (byte)(force ? 1 : 0));
            return true;
        }
        catch (Exception ex)
        {
            ModTheMewCore.Log($"[UiAuto] Button::Click(0x{buttonPtr:X}) exception: {ex.Message}");
            return false;
        }
    }
}
