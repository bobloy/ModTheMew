using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using MoonSharp.Interpreter;

namespace ModTheMew;

/// <summary>
/// Managed bridge to the in-game OpenGL Dear ImGui overlay, F8 Status &amp; Lua Console HUD,
/// and retained JSON panel / toast exports hosted in ModTheMewBoot.dll.
/// Toggle the HUD in-game with F8 or via Lua `mew.ui.show()` / `mew.ui.toggle()`.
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

    [DllImport(BOOT, CallingConvention = CallingConvention.Cdecl)]
    private static extern int MTM_LobbyIsVisible();

    [DllImport(BOOT, CallingConvention = CallingConvention.Cdecl)]
    private static extern void MTM_LobbySetVisible(int visible);

    [DllImport(BOOT, CallingConvention = CallingConvention.Cdecl)]
    private static extern int MTM_OverlayIsAvailable();

    [DllImport(BOOT, CallingConvention = CallingConvention.Cdecl)]
    private static extern int MTM_OverlayUpsertPanel(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string panelIdUtf8,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string specJsonUtf8);

    [DllImport(BOOT, CallingConvention = CallingConvention.Cdecl)]
    private static extern int MTM_OverlaySetPanelVisible(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string panelIdUtf8,
        int visible);

    [DllImport(BOOT, CallingConvention = CallingConvention.Cdecl)]
    private static extern int MTM_OverlayIsPanelVisible(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string panelIdUtf8);

    [DllImport(BOOT, CallingConvention = CallingConvention.Cdecl)]
    private static extern int MTM_OverlayRemovePanel(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string panelIdUtf8);

    [DllImport(BOOT, CallingConvention = CallingConvention.Cdecl)]
    private static extern int MTM_OverlaySetActionCallback(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string panelIdUtf8,
        nint cbPtr,
        nint userData);

    [DllImport(BOOT, CallingConvention = CallingConvention.Cdecl)]
    private static extern int MTM_OverlayShowToast(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string utf8Text,
        int durationMs,
        int kind);

    private sealed class LuaOverlayActionEntry
    {
        public Closure Callback = null!;
        public string OwnerMod = "core";
    }

    private static bool _started;
    private static string _customBanner = "";
    private static volatile bool _overlayExportsMissing;
    private static readonly object _overlayLock = new();
    private static readonly Dictionary<string, LuaOverlayActionEntry> _luaOverlayCallbacks = new(StringComparer.Ordinal);
    private static readonly HashSet<string> _luaOwnedPanels = new(StringComparer.Ordinal);

    /// <summary>Optional extra status-line provider (e.g. multiplayer sync/transport diagnostics).</summary>
    public static Func<string>? ExtraStatusProvider { get; set; }

    public static bool IsVisible => _started && SafeCall(() => MTM_UiIsVisible() != 0, false);

    public static bool IsLobbyVisible => SafeCall(() => MTM_LobbyIsVisible() != 0, false);

    public static void SetLobbyVisible(bool visible)
    {
        try { MTM_LobbySetVisible(visible ? 1 : 0); } catch { }
    }

    /// <summary>True once the in-game OpenGL Dear ImGui overlay context is initialized and active.</summary>
    public static bool OverlayAvailable
        => !_overlayExportsMissing && SafeOverlayCall(() => MTM_OverlayIsAvailable() != 0, false);

    /// <summary>Create or update a retained JSON overlay panel in-place.</summary>
    public static bool OverlayUpsertPanel(string id, string specJson)
    {
        if (_overlayExportsMissing || string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(specJson))
            return false;
        return SafeOverlayCall(() => MTM_OverlayUpsertPanel(id, specJson) == 0, false);
    }

    /// <summary>Create or update a Lua-owned overlay panel so it is torn down cleanly on Lua VM reload.</summary>
    internal static bool OverlayUpsertLuaPanel(string id, string specJson)
    {
        bool ok = OverlayUpsertPanel(id, specJson);
        if (ok)
        {
            lock (_overlayLock)
                _luaOwnedPanels.Add(id);
        }
        return ok;
    }

    /// <summary>Show or hide a retained overlay panel by ID.</summary>
    public static bool OverlaySetPanelVisible(string id, bool visible)
    {
        if (_overlayExportsMissing || string.IsNullOrWhiteSpace(id))
            return false;
        return SafeOverlayCall(() => MTM_OverlaySetPanelVisible(id, visible ? 1 : 0) == 0, false);
    }

    /// <summary>Return true when the retained overlay panel exists and is currently visible.</summary>
    public static bool OverlayIsPanelVisible(string id)
    {
        if (_overlayExportsMissing || string.IsNullOrWhiteSpace(id))
            return false;
        return SafeOverlayCall(() => MTM_OverlayIsPanelVisible(id) != 0, false);
    }

    /// <summary>Remove a retained overlay panel by ID and detach any registered Lua action callback for it.</summary>
    public static bool OverlayRemovePanel(string id)
    {
        if (_overlayExportsMissing || string.IsNullOrWhiteSpace(id))
            return false;

        bool hadLuaCallback;
        lock (_overlayLock)
        {
            hadLuaCallback = _luaOverlayCallbacks.Remove(id);
            _luaOwnedPanels.Remove(id);
        }
        if (hadLuaCallback)
            SafeOverlayCall(() => MTM_OverlaySetActionCallback(id, 0, 0) == 0, false);

        return SafeOverlayCall(() => MTM_OverlayRemovePanel(id) == 0, false);
    }

    /// <summary>
    /// Register (or clear when <paramref name="fn"/> is null) a Lua widget action callback for
    /// retained overlay panel <paramref name="id"/>. Native invocations are marshaled safely onto
    /// the game main thread via <see cref="CoreThread.EnqueueMainThread"/> and invoked through
    /// <see cref="LuaEngine.InvokeClosureSafe"/> with <c>(widgetId, payloadTable, panelId)</c>.
    /// </summary>
    public static bool OverlaySetLuaActionCallback(string id, Closure? fn, string? ownerMod = null)
    {
        if (_overlayExportsMissing || string.IsNullOrWhiteSpace(id))
            return false;

        if (fn == null)
        {
            lock (_overlayLock)
                _luaOverlayCallbacks.Remove(id);
            return SafeOverlayCall(() => MTM_OverlaySetActionCallback(id, 0, 0) == 0, false);
        }

        string owner = string.IsNullOrWhiteSpace(ownerMod) ? ModRegistry.CurrentLoadingModId : ownerMod!;
        lock (_overlayLock)
        {
            _luaOverlayCallbacks[id] = new LuaOverlayActionEntry
            {
                Callback = fn,
                OwnerMod = owner,
            };
        }

        nint cbPtr = (nint)(delegate* unmanaged[Cdecl]<byte*, byte*, byte*, nint, void>)&OnOverlayAction;
        bool ok = SafeOverlayCall(() => MTM_OverlaySetActionCallback(id, cbPtr, 0) == 0, false);
        if (!ok)
        {
            lock (_overlayLock)
                _luaOverlayCallbacks.Remove(id);
        }
        return ok;
    }

    /// <summary>Display a click-through stacked in-game toast notification through the overlay.</summary>
    public static bool OverlayShowToast(string text, int durationMs = 3500, int kind = 3)
    {
        if (_overlayExportsMissing || string.IsNullOrEmpty(text))
            return false;
        return SafeOverlayCall(() => MTM_OverlayShowToast(text, durationMs, kind) == 0, false);
    }

    /// <summary>Detach all Lua-registered panel action callbacks and remove Lua-owned overlay panels on VM reload.</summary>
    public static void OverlayClearLuaPanels()
    {
        List<string> cbPanelIds;
        List<string> ownedPanelIds;
        lock (_overlayLock)
        {
            cbPanelIds = new List<string>(_luaOverlayCallbacks.Keys);
            ownedPanelIds = new List<string>(_luaOwnedPanels);
            _luaOverlayCallbacks.Clear();
            _luaOwnedPanels.Clear();
        }

        if (_overlayExportsMissing)
            return;

        for (int i = 0; i < cbPanelIds.Count; i++)
            SafeOverlayCall(() => MTM_OverlaySetActionCallback(cbPanelIds[i], 0, 0) == 0, false);

        for (int i = 0; i < ownedPanelIds.Count; i++)
            SafeOverlayCall(() => MTM_OverlayRemovePanel(ownedPanelIds[i]) == 0, false);
    }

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
            var counts = CoreCombatUtil.GetTurnCounts();
            string actor = string.IsNullOrEmpty(CoreCombatUtil.ActiveTurnTaker) ? "-" : CoreCombatUtil.ActiveTurnTaker;
            string extra = "";
            try { extra = ExtraStatusProvider?.Invoke() ?? ""; } catch { }

            string pluginTag = plugins > 0 ? $" | Plugins: {plugins}" : "";
            string status =
                $"ModTheMew v{ModTheMewCore.Version} | Mods: {loaded}/{ModRegistry.Mods.Count}{pluginTag} | APIs: {ModRegistry.ApiOwners.Count} | Hooks: {EventBus.SnapshotAll().Count}\n" +
                $"Active Turn: {actor} | Fighters: {CombatHooks.GetCachedFighterCount()} | Turns: {counts.begin} | Enq: {counts.enqueue} (canceled: {counts.canceled})" +
                (string.IsNullOrEmpty(extra) ? "" : $"\n{extra}") +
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
        if (CoreThread.HasMainThreadTick)
            CoreThread.EnqueueMainThread(() => { LuaEngine.Eval(code); SyncErrorCount(); });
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

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnOverlayAction(byte* panelIdUtf8, byte* widgetIdUtf8, byte* payloadJsonUtf8, nint userData)
    {
        string panelId = panelIdUtf8 != null ? (Marshal.PtrToStringUTF8((nint)panelIdUtf8) ?? "") : "";
        string widgetId = widgetIdUtf8 != null ? (Marshal.PtrToStringUTF8((nint)widgetIdUtf8) ?? "") : "";
        string payloadJson = payloadJsonUtf8 != null ? (Marshal.PtrToStringUTF8((nint)payloadJsonUtf8) ?? "{}") : "{}";
        if (string.IsNullOrEmpty(panelId)) return;

        LuaOverlayActionEntry? entry;
        lock (_overlayLock)
        {
            _luaOverlayCallbacks.TryGetValue(panelId, out entry);
        }
        if (entry == null) return;

        Action invoke = () =>
        {
            DynValue payloadTable = LuaEngine.ParseJsonObjectForScript(entry.Callback.OwnerScript, payloadJson);
            if (payloadTable.IsNil()) return;
            LuaEngine.InvokeClosureSafe(
                entry.Callback,
                entry.OwnerMod,
                DynValue.NewString(widgetId),
                payloadTable,
                DynValue.NewString(panelId));
            SyncErrorCount();
        };

        if (CoreThread.HasMainThreadTick)
            CoreThread.EnqueueMainThread(invoke);
        else
            invoke();
    }

    private static T SafeCall<T>(Func<T> fn, T fallback)
    {
        try { return fn(); } catch { return fallback; }
    }

    private static T SafeOverlayCall<T>(Func<T> fn, T fallback)
    {
        try
        {
            return fn();
        }
        catch (EntryPointNotFoundException)
        {
            _overlayExportsMissing = true;
            return fallback;
        }
        catch (DllNotFoundException)
        {
            _overlayExportsMissing = true;
            return fallback;
        }
        catch
        {
            return fallback;
        }
    }
}
