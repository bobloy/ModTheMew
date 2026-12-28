using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace ModTheMew;

/// <summary>
/// Managed bridge to the Win32 Status &amp; Lua Console HUD hosted in ModTheMewBoot.dll.
/// Toggle in-game with F8 or via Lua `mew.ui.show()` / `mew.ui.toggle()`.
/// </summary>
public static unsafe class HudBridge
{
    private const string BOOT = "ModTheMewBoot.dll";

    [DllImport(BOOT, CallingConvention = CallingConvention.Cdecl)]
    private static extern int MTM_UiStart();

    [DllImport(BOOT, CallingConvention = CallingConvention.Cdecl)]
    private static extern void MTM_UiStop();

    [DllImport(BOOT, CallingConvention = CallingConvention.Cdecl)]
    private static extern void MTM_UiSetStatus([MarshalAs(UnmanagedType.LPUTF8Str)] string utf8Text);

    [DllImport(BOOT, CallingConvention = CallingConvention.Cdecl)]
    private static extern void MTM_UiAppendLog([MarshalAs(UnmanagedType.LPUTF8Str)] string utf8Line);

    [DllImport(BOOT, CallingConvention = CallingConvention.Cdecl)]
    private static extern void MTM_UiSetVisible(int visible);

    [DllImport(BOOT, CallingConvention = CallingConvention.Cdecl)]
    private static extern void MTM_UiToggle();

    [DllImport(BOOT, CallingConvention = CallingConvention.Cdecl)]
    private static extern int MTM_UiIsVisible();

    [DllImport(BOOT, CallingConvention = CallingConvention.Cdecl)]
    private static extern void MTM_UiSetEvalCallback(nint fnPtr);

    [DllImport(BOOT, CallingConvention = CallingConvention.Cdecl)]
    private static extern void MTM_UiSetReloadCallback(nint fnPtr);

    [DllImport(BOOT, CallingConvention = CallingConvention.Cdecl)]
    private static extern void MTM_UiSetErrorCount(int count);

    [DllImport(BOOT, CallingConvention = CallingConvention.Cdecl)]
    private static extern void MTM_UiScriptToggle();

    [DllImport(BOOT, CallingConvention = CallingConvention.Cdecl)]
    private static extern void MTM_UiScriptSetVisible(int visible);

    private static bool _started;
    private static string _customBanner = "";

    public static bool IsVisible => _started && SafeCall(() => MTM_UiIsVisible() != 0, false);

    public static void Start()
    {
        if (_started) return;
        try
        {
            MTM_UiSetEvalCallback((nint)(delegate* unmanaged[Cdecl]<byte*, void>)&OnHudEval);
            try
            {
                MTM_UiSetReloadCallback((nint)(delegate* unmanaged[Cdecl]<void>)&OnHudReload);
            }
            catch
            {
                // Older ModTheMewBoot.dll without Reload callback
            }

            if (MTM_UiStart() != 0)
            {
                _started = true;
                RefreshStatus();
            }
        }
        catch
        {
            // Graceful degradation if running without updated ModTheMewBoot.dll
        }
    }

    public static void SetVisible(bool visible)
    {
        if (!_started) return;
        try { MTM_UiSetVisible(visible ? 1 : 0); } catch { }
    }

    public static void Toggle()
    {
        if (!_started) return;
        try { MTM_UiToggle(); } catch { }
    }

    public static void ScriptToggle()
    {
        if (!_started) return;
        try { MTM_UiScriptToggle(); } catch { }
    }

    public static void ScriptSetVisible(bool visible)
    {
        if (!_started) return;
        try { MTM_UiScriptSetVisible(visible ? 1 : 0); } catch { }
    }

    public static void SetCustomStatus(string text)
    {
        _customBanner = text ?? "";
        RefreshStatus();
    }

    public static void AppendLog(string line)
    {
        if (!_started || string.IsNullOrEmpty(line)) return;
        try { MTM_UiAppendLog(line); } catch { }
    }

    /// <summary>Push updated total error count (captured native/Lua errors + failed mod loads) to the F8 HUD badge.</summary>
    public static void SyncErrorCount()
    {
        SetErrorCount(UiAutomation.ErrorCount);
    }

    public static void SetErrorCount(int count)
    {
        if (!_started) return;
        try { MTM_UiSetErrorCount(Math.Max(0, count)); } catch { }
    }

    public static void RefreshStatus()
    {
        if (!_started) return;
        try
        {
            int loaded = 0;
            foreach (var m in ModRegistry.Mods)
                if (m.Status == "loaded") loaded++;
            int plugins = CoreBridge.GetBootPluginCount();
            var counts = VsHooks.GetCounts();
            string actor = string.IsNullOrEmpty(VsHooks.ActiveTurnTaker) ? "-" : VsHooks.ActiveTurnTaker;
            string rng = SyncEngine.ComputeRngHashHex();
            string net = VsTransport.StatusSummary();

            string pluginTag = plugins > 0 ? $" | Plugins: {plugins}" : "";
            string status =
                $"ModTheMew v0.4.0 | Mods: {loaded}/{ModRegistry.Mods.Count}{pluginTag} | APIs: {ModRegistry.ApiOwners.Count} | Hooks: {EventBus.SnapshotAll().Count}\n" +
                $"Active Turn: {actor} | Fighters: {CombatHooks.GetCachedFighterCount()} | Turns: {counts.begin} | Enq: {counts.enqueue} (canceled: {counts.canceled})\n" +
                $"Sync: RNG={rng} (iso={SyncEngine.RngIsolationEnabled}, restored={SyncEngine.RngRestoredCount}) | AimIso={SyncEngine.AimIsolationEnabled} ({SyncEngine.AimRestoredCount})\n" +
                $"Net: {net}" +
                (string.IsNullOrEmpty(_customBanner) ? "" : $"\n{_customBanner}");

            MTM_UiSetStatus(status);
            SyncErrorCount();
        }
        catch { }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnHudEval(byte* utf8Code)
    {
        if (utf8Code == null) return;
        string? code = Marshal.PtrToStringUTF8((nint)utf8Code);
        if (string.IsNullOrWhiteSpace(code)) return;
        ModTheMewCore.Log($"[HUD>Lua] {code}");
        if (VsHooks.HasMainThreadTick)
            VsHooks.EnqueueMainThread(() => { LuaEngine.Eval(code); SyncErrorCount(); });
        else
        {
            LuaEngine.Eval(code);
            SyncErrorCount();
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnHudReload()
    {
        ModTheMewCore.Log("[HUD] Reload Mods button clicked");
        ModRegistry.ScheduleReloadOnMainThread();
    }

    private static T SafeCall<T>(Func<T> fn, T fallback)
    {
        try { return fn(); } catch { return fallback; }
    }
}
