using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using MoonSharp.Interpreter;

namespace ModTheMew;

/// <summary>
/// C-ABI extension seam for ModTheMew (API v3).
/// Exports direct `MTM_*` symbols from `ModTheMew.dll` AND registers the full
/// `MTM_CoreCallbacks` v3 table with `ModTheMewBoot.dll` (`MTM_RegisterCoreBridge` +
/// `MTM_NotifyCoreReady`) so native C/C++/C# plugins in `&lt;boot_dir&gt;\plugins\*.dll`
/// can resolve `GameResolver` targets, chain RIP-safe hooks, schedule main-thread ticks,
/// subscribe to EventBus events, query core context, register menu actions and DevRpc
/// handlers, invoke core services, evaluate Lua, and expose native callbacks under
/// `mew.&lt;ns&gt;.&lt;fn&gt;(str)`.
/// </summary>
public static unsafe class CoreBridge
{
    public const int ApiVersion = 3;
    public const int ExpectedCoreCallbacksSize = 144;
    public const int ExpectedCoreContextSize = 168;
    private const string BOOT = "ModTheMewBoot.dll";

    [StructLayout(LayoutKind.Sequential)]
    public struct MTM_CoreContext
    {
        public int structSize;
        public int apiVersion;
        public nint gameBase;
        public int gameSize;
        public int hasMainThreadTick;
        public nint directorPtr;
        public nint housePtr;
        public fixed byte activeScene[64];
        public fixed byte activeTurnTaker[64];
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MTM_CoreCallbacks
    {
        public int structSize;
        public int apiVersion;
        // ABI v2 callbacks (prefix preserved byte-for-byte for v2 compatibility)
        public nint ResolveTarget;
        public nint GetSymbolRva;
        public nint RegisterNativeFn;
        public nint FireCustomEvent;
        public nint EvalLua;
        public nint RequestReloadMods;
        // ABI v3 callbacks
        public nint EnqueueMainThread;
        public nint RegisterTick;
        public nint UnregisterTick;
        public nint SubscribeEvent;
        public nint UnsubscribeEvent;
        public nint GetCoreContext;
        public nint RegisterMenuAction;
        public nint UnregisterMenuAction;
        public nint RegisterDevRpcHandler;
        public nint UnregisterDevRpcHandler;
        public nint CallCoreService;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MTM_HookInfo
    {
        public nint target;
        public nint detour;
        public nint trampoline;
        public int priority;
        public fixed byte modId[64];
        public fixed byte targetName[64];
    }

    public sealed class NativeHookSnapshot
    {
        public nint Target;
        public nint Detour;
        public nint Trampoline;
        public int Priority;
        public string ModId = "";
        public string TargetName = "";
    }

    public sealed class NativeFnEntry
    {
        public string Namespace = "";
        public string Name = "";
        public nint CallbackPtr;
    }

    [DllImport(BOOT, CallingConvention = CallingConvention.Cdecl)]
    private static extern int MTM_RegisterCoreBridge(MTM_CoreCallbacks* cbs);

    [DllImport(BOOT, CallingConvention = CallingConvention.Cdecl)]
    private static extern void MTM_NotifyCoreReady();

    [DllImport(BOOT, CallingConvention = CallingConvention.Cdecl)]
    private static extern int MTM_GetPluginCount();

    [DllImport(BOOT, CallingConvention = CallingConvention.Cdecl)]
    private static extern int MTM_GetHookCount();

    [DllImport(BOOT, CallingConvention = CallingConvention.Cdecl)]
    private static extern int MTM_GetHookInfo(int index, MTM_HookInfo* outInfo);

    private static readonly object _lock = new();
    private static readonly List<NativeFnEntry> _nativeFns = new();
    private static int _bridgeRegistered;
    private static int _coreReadyNotified;

    /// <summary>Verify C# ABI v3 struct sizes and field offsets match `include/modthemew_api.h` byte-for-byte.</summary>
    public static bool VerifyAbiLayout(out string error)
    {
        error = "";
        if (sizeof(MTM_CoreCallbacks) != ExpectedCoreCallbacksSize)
        {
            error = $"MTM_CoreCallbacks sizeof={sizeof(MTM_CoreCallbacks)} != {ExpectedCoreCallbacksSize}";
            return false;
        }
        if (sizeof(MTM_CoreContext) != ExpectedCoreContextSize)
        {
            error = $"MTM_CoreContext sizeof={sizeof(MTM_CoreContext)} != {ExpectedCoreContextSize}";
            return false;
        }

        MTM_CoreContext ctx = default;
        byte* cb = (byte*)&ctx;
        if ((byte*)&ctx.apiVersion - cb != 4 ||
            (byte*)&ctx.gameBase - cb != 8 ||
            (byte*)&ctx.gameSize - cb != 16 ||
            (byte*)&ctx.hasMainThreadTick - cb != 20 ||
            (byte*)&ctx.directorPtr - cb != 24 ||
            (byte*)&ctx.housePtr - cb != 32 ||
            ctx.activeScene - cb != 40 ||
            ctx.activeTurnTaker - cb != 104)
        {
            error = "MTM_CoreContext field offset mismatch against modthemew_api.h";
            return false;
        }

        MTM_CoreCallbacks cbs = default;
        byte* kb = (byte*)&cbs;
        if ((byte*)&cbs.ResolveTarget - kb != 8 ||
            (byte*)&cbs.RequestReloadMods - kb != 48 ||
            (byte*)&cbs.EnqueueMainThread - kb != 56 ||
            (byte*)&cbs.GetCoreContext - kb != 96 ||
            (byte*)&cbs.RegisterMenuAction - kb != 104 ||
            (byte*)&cbs.RegisterDevRpcHandler - kb != 120 ||
            (byte*)&cbs.CallCoreService - kb != 136)
        {
            error = "MTM_CoreCallbacks field offset mismatch against modthemew_api.h";
            return false;
        }

        return true;
    }

    /// <summary>Register ModTheMew.dll's API v3 callbacks with ModTheMewBoot.dll (idempotent).</summary>
    public static void RegisterWithBootHost()
    {
        if (Interlocked.CompareExchange(ref _bridgeRegistered, 1, 0) != 0)
            return;

        try
        {
            var cbs = new MTM_CoreCallbacks
            {
                structSize = sizeof(MTM_CoreCallbacks),
                apiVersion = ApiVersion,
                ResolveTarget = (nint)(delegate* unmanaged[Cdecl]<byte*, nint>)&GetSymbolAddr,
                GetSymbolRva = (nint)(delegate* unmanaged[Cdecl]<byte*, int>)&GetSymbolRva,
                RegisterNativeFn = (nint)(delegate* unmanaged[Cdecl]<byte*, byte*, nint, int>)&RegisterNativeFn,
                FireCustomEvent = (nint)(delegate* unmanaged[Cdecl]<byte*, byte*, int>)&FireCustomEvent,
                EvalLua = (nint)(delegate* unmanaged[Cdecl]<byte*, byte*, int, int>)&EvalLuaFromNative,
                RequestReloadMods = (nint)(delegate* unmanaged[Cdecl]<void>)&RequestReloadFromNative,
                EnqueueMainThread = (nint)(delegate* unmanaged[Cdecl]<nint, nint, int>)&EnqueueMainThreadNative,
                RegisterTick = (nint)(delegate* unmanaged[Cdecl]<nint, nint, int>)&RegisterTickNative,
                UnregisterTick = (nint)(delegate* unmanaged[Cdecl]<int, int>)&UnregisterTickNative,
                SubscribeEvent = (nint)(delegate* unmanaged[Cdecl]<byte*, nint, nint, int>)&SubscribeEventNative,
                UnsubscribeEvent = (nint)(delegate* unmanaged[Cdecl]<int, int>)&UnsubscribeEventNative,
                GetCoreContext = (nint)(delegate* unmanaged[Cdecl]<MTM_CoreContext*, int>)&GetCoreContextNative,
                RegisterMenuAction = (nint)(delegate* unmanaged[Cdecl]<byte*, byte*, nint, nint, int>)&RegisterMenuActionNative,
                UnregisterMenuAction = (nint)(delegate* unmanaged[Cdecl]<byte*, int>)&UnregisterMenuActionNative,
                RegisterDevRpcHandler = (nint)(delegate* unmanaged[Cdecl]<byte*, nint, nint, int>)&RegisterDevRpcHandlerNative,
                UnregisterDevRpcHandler = (nint)(delegate* unmanaged[Cdecl]<byte*, int>)&UnregisterDevRpcHandlerNative,
                CallCoreService = (nint)(delegate* unmanaged[Cdecl]<byte*, void*, int, void*, int, int*, int>)&CallCoreServiceNative,
            };

            int rc = MTM_RegisterCoreBridge(&cbs);
            ModTheMewCore.Log($"[CoreBridge] Registered API v{ApiVersion} bridge with ModTheMewBoot.dll (structSize={cbs.structSize}, rc={rc})");
        }
        catch (Exception ex)
        {
            // Graceful fallback when loaded outside ModTheMewBoot v3 (e.g. offline unit harness)
            ModTheMewCore.Log($"[CoreBridge] Boot host v{ApiVersion} registration unavailable: {ex.Message}");
        }
    }

    /// <summary>Signal ModTheMewBoot.dll that core hooks and Lua are ready so `&lt;boot_dir&gt;\plugins\*.dll` load (idempotent).</summary>
    public static void NotifyBootHostReady()
    {
        RegisterWithBootHost();
        if (Interlocked.CompareExchange(ref _coreReadyNotified, 1, 0) != 0)
            return;

        try
        {
            MTM_NotifyCoreReady();
            int plugins = GetBootPluginCount();
            if (plugins > 0)
                ModTheMewCore.Log($"[CoreBridge] Native plugin scan complete: {plugins} plugin(s) active");
        }
        catch
        {
            // Graceful degradation when running without ModTheMewBoot v3
        }
    }

    public static int GetBootPluginCount()
    {
        try { return MTM_GetPluginCount(); }
        catch { return 0; }
    }

    public static int GetBootHookCount()
    {
        try { return MTM_GetHookCount(); }
        catch { return 0; }
    }

    public static List<NativeHookSnapshot> GetBootHooks()
    {
        var list = new List<NativeHookSnapshot>();
        try
        {
            int count = MTM_GetHookCount();
            for (int i = 0; i < count; i++)
            {
                MTM_HookInfo info;
                if (MTM_GetHookInfo(i, &info) != 0)
                {
                    list.Add(new NativeHookSnapshot
                    {
                        Target = info.target,
                        Detour = info.detour,
                        Trampoline = info.trampoline,
                        Priority = info.priority,
                        ModId = ReadFixedUtf8(info.modId, 64),
                        TargetName = ReadFixedUtf8(info.targetName, 64),
                    });
                }
            }
        }
        catch { }
        return list;
    }

    private static string ReadFixedUtf8(byte* buf, int cap)
    {
        int len = 0;
        while (len < cap && buf[len] != 0) len++;
        return len > 0 ? Encoding.UTF8.GetString(buf, len) : "";
    }

    [UnmanagedCallersOnly(EntryPoint = "MTM_GetApiVersion", CallConvs = new[] { typeof(CallConvCdecl) })]
    public static int GetApiVersion() => ApiVersion;

    [UnmanagedCallersOnly(EntryPoint = "MTM_GetSymbolRva", CallConvs = new[] { typeof(CallConvCdecl) })]
    public static int GetSymbolRva(byte* keyUtf8)
    {
        if (keyUtf8 == null) return 0;
        string? key = Marshal.PtrToStringUTF8((nint)keyUtf8);
        if (string.IsNullOrEmpty(key)) return 0;
        var fn = GameResolver.Get(key);
        return (fn != null && fn.Ok) ? fn.Rva : 0;
    }

    [UnmanagedCallersOnly(EntryPoint = "MTM_GetSymbolAddr", CallConvs = new[] { typeof(CallConvCdecl) })]
    public static nint GetSymbolAddr(byte* keyUtf8)
    {
        if (keyUtf8 == null) return 0;
        string? key = Marshal.PtrToStringUTF8((nint)keyUtf8);
        if (string.IsNullOrEmpty(key)) return 0;
        var fn = GameResolver.Get(key);
        return (fn != null && fn.Ok) ? fn.Addr : 0;
    }

    [UnmanagedCallersOnly(EntryPoint = "MTM_FireCustomEvent", CallConvs = new[] { typeof(CallConvCdecl) })]
    public static int FireCustomEvent(byte* eventNameUtf8, byte* payloadUtf8)
    {
        try
        {
            if (eventNameUtf8 == null) return 0;
            string? ev = Marshal.PtrToStringUTF8((nint)eventNameUtf8);
            if (string.IsNullOrEmpty(ev)) return 0;
            string payload = payloadUtf8 != null ? (Marshal.PtrToStringUTF8((nint)payloadUtf8) ?? "") : "";
            long before = EventBus.NativeDispatchCount;
            bool ok = LuaEngine.EmitNativeEvent(ev, payload);
            if (EventBus.NativeDispatchCount == before && EventBus.HasNativeSubscribers(ev))
                ok = EventBus.DispatchNativeOnly(ev, payload);
            return ok ? 1 : 0;
        }
        catch (Exception ex)
        {
            ModTheMewCore.Log($"[CoreBridge] MTM_FireCustomEvent error: {ex.Message}");
            return 0;
        }
    }

    /// <summary>
    /// Register a native C callback `const char* (__cdecl *cb)(const char* arg)` under `mew.&lt;ns&gt;.&lt;fn&gt;(arg)`.
    /// Persists across Lua hot-reloads; the returned C string is copied immediately by ModTheMew.
    /// </summary>
    [UnmanagedCallersOnly(EntryPoint = "MTM_RegisterNativeFn", CallConvs = new[] { typeof(CallConvCdecl) })]
    public static int RegisterNativeFn(byte* nsUtf8, byte* fnNameUtf8, nint callbackPtr)
    {
        try
        {
            if (nsUtf8 == null || fnNameUtf8 == null || callbackPtr == 0) return 0;
            string? ns = Marshal.PtrToStringUTF8((nint)nsUtf8);
            string? fnName = Marshal.PtrToStringUTF8((nint)fnNameUtf8);
            if (string.IsNullOrWhiteSpace(ns) || string.IsNullOrWhiteSpace(fnName)) return 0;

            var entry = new NativeFnEntry { Namespace = ns, Name = fnName, CallbackPtr = callbackPtr };
            lock (_lock)
            {
                _nativeFns.RemoveAll(e => e.Namespace == ns && e.Name == fnName);
                _nativeFns.Add(entry);
            }

            LuaEngine.BindNativeExtension(entry);
            ModTheMewCore.Log($"[CoreBridge] Registered native Lua binding: mew.{ns}.{fnName}()");
            return 1;
        }
        catch (Exception ex)
        {
            ModTheMewCore.Log($"[CoreBridge] MTM_RegisterNativeFn error: {ex.Message}");
            return 0;
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int EvalLuaFromNative(byte* codeUtf8, byte* outBuf, int outCap)
    {
        if (outBuf != null && outCap > 0) outBuf[0] = 0;
        if (codeUtf8 == null) return -1;

        try
        {
            string? code = Marshal.PtrToStringUTF8((nint)codeUtf8);
            if (string.IsNullOrEmpty(code)) return -1;

            string result = LuaEngine.EvalWithResult(code, out string? error);
            string text = error ?? result;
            WriteUtf8ToBuffer(text, outBuf, outCap);
            return error == null ? 0 : -9;
        }
        catch (Exception ex)
        {
            WriteUtf8ToBuffer(ex.Message, outBuf, outCap);
            return -9;
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void RequestReloadFromNative()
    {
        ModRegistry.ScheduleReloadOnMainThread();
    }

    // ── ABI v3 Direct Exports & Boot Bridge Callbacks ────────────────

    [UnmanagedCallersOnly(EntryPoint = "MTM_EnqueueMainThread", CallConvs = new[] { typeof(CallConvCdecl) })]
    public static int EnqueueMainThreadNative(nint cbPtr, nint userData)
    {
        try { return CoreThread.EnqueueNativeMainThread(cbPtr, userData); }
        catch { return -1; }
    }

    [UnmanagedCallersOnly(EntryPoint = "MTM_RegisterTick", CallConvs = new[] { typeof(CallConvCdecl) })]
    public static int RegisterTickNative(nint cbPtr, nint userData)
    {
        try { return CoreThread.RegisterTick(cbPtr, userData); }
        catch { return -1; }
    }

    [UnmanagedCallersOnly(EntryPoint = "MTM_UnregisterTick", CallConvs = new[] { typeof(CallConvCdecl) })]
    public static int UnregisterTickNative(int handle)
    {
        if (handle <= 0) return -1;
        try { return CoreThread.UnregisterTick(handle) ? 0 : -7; }
        catch { return -1; }
    }

    [UnmanagedCallersOnly(EntryPoint = "MTM_SubscribeEvent", CallConvs = new[] { typeof(CallConvCdecl) })]
    public static int SubscribeEventNative(byte* eventNameUtf8, nint cbPtr, nint userData)
    {
        try
        {
            if (eventNameUtf8 == null || cbPtr == 0) return -1;
            string? ev = Marshal.PtrToStringUTF8((nint)eventNameUtf8);
            if (string.IsNullOrWhiteSpace(ev)) return -1;
            return EventBus.SubscribeNative(ev, cbPtr, userData);
        }
        catch { return -1; }
    }

    [UnmanagedCallersOnly(EntryPoint = "MTM_UnsubscribeEvent", CallConvs = new[] { typeof(CallConvCdecl) })]
    public static int UnsubscribeEventNative(int handle)
    {
        if (handle <= 0) return -1;
        try { return EventBus.UnsubscribeNative(handle) ? 0 : -7; }
        catch { return -1; }
    }

    [UnmanagedCallersOnly(EntryPoint = "MTM_GetCoreContext", CallConvs = new[] { typeof(CallConvCdecl) })]
    public static int GetCoreContextNative(MTM_CoreContext* outCtx)
    {
        if (outCtx == null) return -1;
        int reqSize = outCtx->structSize;
        if (reqSize > 0 && reqSize < sizeof(MTM_CoreContext))
            return -1;

        try
        {
            NativeMemory.Clear(outCtx, (nuint)sizeof(MTM_CoreContext));
            var snap = CoreThread.GetCoreContextSnapshot();
            outCtx->structSize = sizeof(MTM_CoreContext);
            outCtx->apiVersion = ApiVersion;
            outCtx->gameBase = snap.GameBase;
            outCtx->gameSize = snap.GameSize;
            outCtx->hasMainThreadTick = snap.HasMainThreadTick ? 1 : 0;
            outCtx->directorPtr = snap.DirectorPtr;
            outCtx->housePtr = snap.HousePtr;
            WriteUtf8ToBuffer(snap.ActiveScene, outCtx->activeScene, 64);
            WriteUtf8ToBuffer(snap.ActiveTurnTaker, outCtx->activeTurnTaker, 64);
            return 0;
        }
        catch
        {
            return -1;
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "MTM_RegisterMenuAction", CallConvs = new[] { typeof(CallConvCdecl) })]
    public static int RegisterMenuActionNative(byte* idUtf8, byte* labelUtf8, nint cbPtr, nint userData)
    {
        try
        {
            if (idUtf8 == null || labelUtf8 == null || cbPtr == 0) return -1;
            string? id = Marshal.PtrToStringUTF8((nint)idUtf8);
            string? label = Marshal.PtrToStringUTF8((nint)labelUtf8);
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(label)) return -1;
            return CoreMenuRegistry.RegisterMenuAction(id, label, cbPtr, userData);
        }
        catch { return -1; }
    }

    [UnmanagedCallersOnly(EntryPoint = "MTM_UnregisterMenuAction", CallConvs = new[] { typeof(CallConvCdecl) })]
    public static int UnregisterMenuActionNative(byte* idUtf8)
    {
        try
        {
            if (idUtf8 == null) return -1;
            string? id = Marshal.PtrToStringUTF8((nint)idUtf8);
            if (string.IsNullOrWhiteSpace(id)) return -1;
            return CoreMenuRegistry.UnregisterMenuAction(id);
        }
        catch { return -1; }
    }

    [UnmanagedCallersOnly(EntryPoint = "MTM_RegisterDevRpcHandler", CallConvs = new[] { typeof(CallConvCdecl) })]
    public static int RegisterDevRpcHandlerNative(byte* prefixUtf8, nint cbPtr, nint userData)
    {
        try
        {
            if (prefixUtf8 == null || cbPtr == 0) return -1;
            string? prefix = Marshal.PtrToStringUTF8((nint)prefixUtf8);
            if (string.IsNullOrWhiteSpace(prefix)) return -1;
            return DevRpc.RegisterHandler(prefix, cbPtr, userData);
        }
        catch { return -1; }
    }

    [UnmanagedCallersOnly(EntryPoint = "MTM_UnregisterDevRpcHandler", CallConvs = new[] { typeof(CallConvCdecl) })]
    public static int UnregisterDevRpcHandlerNative(byte* prefixUtf8)
    {
        try
        {
            if (prefixUtf8 == null) return -1;
            string? prefix = Marshal.PtrToStringUTF8((nint)prefixUtf8);
            if (string.IsNullOrWhiteSpace(prefix)) return -1;
            return DevRpc.UnregisterHandler(prefix);
        }
        catch { return -1; }
    }

    [UnmanagedCallersOnly(EntryPoint = "MTM_CallCoreService", CallConvs = new[] { typeof(CallConvCdecl) })]
    public static int CallCoreServiceNative(byte* serviceUtf8, void* reqPtr, int reqLen, void* outBuf, int outCap, int* outLen)
    {
        try
        {
            return CoreServiceDispatcher.CallNative(serviceUtf8, reqPtr, reqLen, outBuf, outCap, outLen);
        }
        catch
        {
            if (outLen != null) *outLen = 0;
            return -1;
        }
    }

    private static void WriteUtf8ToBuffer(string? text, byte* outBuf, int outCap)
    {
        if (outBuf == null || outCap <= 0) return;
        if (string.IsNullOrEmpty(text))
        {
            outBuf[0] = 0;
            return;
        }

        byte[] utf8 = Encoding.UTF8.GetBytes(text);
        int copyLen = Math.Min(utf8.Length, outCap - 1);
        Marshal.Copy(utf8, 0, (nint)outBuf, copyLen);
        outBuf[copyLen] = 0;
    }

    /// <summary>Re-bind all registered native extensions into a freshly initialized Lua `mew` table.</summary>
    public static void BindAllToLua(Script lua, Table mewTable)
    {
        NativeFnEntry[] snapshot;
        lock (_lock) { snapshot = _nativeFns.ToArray(); }

        foreach (var entry in snapshot)
            BindSingle(lua, mewTable, entry);
    }

    public static void BindSingle(Script lua, Table mewTable, NativeFnEntry entry)
    {
        Table nsTable;
        var existing = mewTable.Get(entry.Namespace);
        if (existing.Type == DataType.Table)
        {
            nsTable = existing.Table;
        }
        else
        {
            nsTable = new Table(lua);
            mewTable[entry.Namespace] = nsTable;
        }

        nint cbPtr = entry.CallbackPtr;
        nsTable[entry.Name] = (Func<string, string>)(arg =>
        {
            byte[] utf8 = Encoding.UTF8.GetBytes((arg ?? "") + "\0");
            fixed (byte* p = utf8)
            {
                byte* res = ((delegate* unmanaged[Cdecl]<byte*, byte*>)cbPtr)(p);
                return res != null ? (Marshal.PtrToStringUTF8((nint)res) ?? "") : "";
            }
        });
    }
}
