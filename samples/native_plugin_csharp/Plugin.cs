using System;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace SamplePluginCSharp;

/// <summary>
/// Minimal NativeAOT C# plugin targeting ModTheMewBoot.dll Public C-ABI v2
/// (`include/modthemew_api.h`) with zero external dependencies and zero hardcoded RVAs.
/// </summary>
public static unsafe class Plugin
{
    public const int ExpectedApiVersion = 2;
    public const int MtmOk = 0;
    public const int MtmErrInvalidArg = -1;

    /// <summary>
    /// Exact C-ABI mirror of `MTM_HostApi` from `include/modthemew_api.h` (136 bytes on win-x64).
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct MtmHostApi
    {
        public int StructSize;
        public int ApiVersion;

        public delegate* unmanaged[Cdecl]<int> GetApiVersion;
        public delegate* unmanaged[Cdecl]<byte*, byte*, void> Log;

        public delegate* unmanaged[Cdecl]<byte*, nint> ResolveTarget;
        public delegate* unmanaged[Cdecl]<byte*, int> GetSymbolRva;
        public delegate* unmanaged[Cdecl]<nint, nint, nint*, int, byte*, int> InstallHookRaw;
        public delegate* unmanaged[Cdecl]<byte*, nint, nint*, int, byte*, int> InstallHookByName;
        public delegate* unmanaged[Cdecl]<nint, int> RemoveHookRaw;
        public delegate* unmanaged[Cdecl]<int> GetHookCount;
        public delegate* unmanaged[Cdecl]<int, nint, int> GetHookInfo;

        public delegate* unmanaged[Cdecl]<byte*, byte*, nint, int> RegisterNativeFn;
        public delegate* unmanaged[Cdecl]<byte*, byte*, int> FireCustomEvent;
        public delegate* unmanaged[Cdecl]<byte*, byte*, int, int> EvalLua;
        public delegate* unmanaged[Cdecl]<void> RequestReloadMods;

        public delegate* unmanaged[Cdecl]<nint> GetTlsRngStream;
        public delegate* unmanaged[Cdecl]<byte*, void> UiAppendLog;
        public delegate* unmanaged[Cdecl]<int> GetPluginCount;
    }

    private const int ReturnBufCap = 128;

    [ThreadStatic]
    private static nint _tlsReturnBuf;

    /// <summary>
    /// Plugin entry point invoked automatically by ModTheMewBoot.dll when placed in `mods/plugins/`.
    /// </summary>
    [UnmanagedCallersOnly(EntryPoint = "MTM_PluginInit", CallConvs = new[] { typeof(CallConvCdecl) })]
    public static int PluginInit(MtmHostApi* api)
    {
        if (api == null || api->ApiVersion < ExpectedApiVersion || api->StructSize < sizeof(MtmHostApi))
            return MtmErrInvalidArg;

        HostLog(api, "Initializing NativeAOT C# sample plugin (API v2)...");

        // 1. Resolve self-healing target symbol from GameResolver
        nint beginTurn = CallResolveTarget(api, "BeginTurn");
        int beginTurnRva = CallGetSymbolRva(api, "BeginTurn");
        if (beginTurn != 0)
        {
            HostLog(api, $"Resolved BeginTurn at 0x{beginTurn:X} (RVA 0x{beginTurnRva:X})");
        }
        else
        {
            HostLog(api, "BeginTurn not resolved (running outside Mewgenics.exe or core offline)");
        }

        // 2. Expose native C# function to Lua as `mew.csharp_sample.sample_mul("6,7")` -> `"42"`
        nint cbPtr = (nint)(delegate* unmanaged[Cdecl]<byte*, byte*>)&SampleMultiplyLuaCallback;
        int regRc = CallRegisterNativeFn(api, "csharp_sample", "sample_mul", cbPtr);
        if (regRc > 0)
        {
            HostLog(api, "Registered Lua binding mew.csharp_sample.sample_mul(arg)");
        }

        // 3. Emit custom EventBus notification to Lua mods
        CallFireCustomEvent(
            api,
            "csharp_sample.ready",
            "{\"plugin\":\"SamplePluginCSharp\",\"fn\":\"mew.csharp_sample.sample_mul\"}");

        return MtmOk;
    }

    /// <summary>
    /// Unmanaged Cdecl callback exposed to Lua: parses `"<a>,<b>"` and returns `a * b` as UTF-8.
    /// ModTheMew copies the returned null-terminated UTF-8 buffer immediately upon return.
    /// </summary>
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static byte* SampleMultiplyLuaCallback(byte* argUtf8)
    {
        string input = argUtf8 != null ? (Marshal.PtrToStringUTF8((nint)argUtf8) ?? "") : "";
        double a = 0.0;
        double b = 0.0;

        string[] parts = input.Split(new[] { ',', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 1)
            double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out a);
        if (parts.Length >= 2)
            double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out b);

        double product = a * b;
        long asLong = (long)product;
        string formatted = ((double)asLong == product)
            ? asLong.ToString(CultureInfo.InvariantCulture)
            : product.ToString("G6", CultureInfo.InvariantCulture);

        return WriteTlsUtf8(formatted);
    }

    private static byte* WriteTlsUtf8(string text)
    {
        if (_tlsReturnBuf == 0)
        {
            _tlsReturnBuf = (nint)NativeMemory.AllocZeroed(ReturnBufCap);
        }

        byte* dst = (byte*)_tlsReturnBuf;
        int maxBytes = ReturnBufCap - 1;
        int written = Encoding.UTF8.GetBytes(text.AsSpan(), new Span<byte>(dst, maxBytes));
        dst[written] = 0;
        return dst;
    }

    private static void HostLog(MtmHostApi* api, string message)
    {
        if (api->Log == null) return;
        byte[] tag = Encoding.UTF8.GetBytes("SamplePluginCSharp\0");
        byte[] msg = Encoding.UTF8.GetBytes(message + "\0");
        fixed (byte* pTag = tag)
        fixed (byte* pMsg = msg)
        {
            api->Log(pTag, pMsg);
        }
    }

    private static nint CallResolveTarget(MtmHostApi* api, string symbolName)
    {
        if (api->ResolveTarget == null) return 0;
        byte[] sym = Encoding.UTF8.GetBytes(symbolName + "\0");
        fixed (byte* pSym = sym)
        {
            return api->ResolveTarget(pSym);
        }
    }

    private static int CallGetSymbolRva(MtmHostApi* api, string symbolName)
    {
        if (api->GetSymbolRva == null) return 0;
        byte[] sym = Encoding.UTF8.GetBytes(symbolName + "\0");
        fixed (byte* pSym = sym)
        {
            return api->GetSymbolRva(pSym);
        }
    }

    private static int CallRegisterNativeFn(MtmHostApi* api, string ns, string fnName, nint callbackPtr)
    {
        if (api->RegisterNativeFn == null) return 0;
        byte[] nsBytes = Encoding.UTF8.GetBytes(ns + "\0");
        byte[] fnBytes = Encoding.UTF8.GetBytes(fnName + "\0");
        fixed (byte* pNs = nsBytes)
        fixed (byte* pFn = fnBytes)
        {
            return api->RegisterNativeFn(pNs, pFn, callbackPtr);
        }
    }

    private static int CallFireCustomEvent(MtmHostApi* api, string eventName, string payload)
    {
        if (api->FireCustomEvent == null) return 0;
        byte[] evBytes = Encoding.UTF8.GetBytes(eventName + "\0");
        byte[] plBytes = Encoding.UTF8.GetBytes(payload + "\0");
        fixed (byte* pEv = evBytes)
        fixed (byte* pPl = plBytes)
        {
            return api->FireCustomEvent(pEv, pPl);
        }
    }
}
