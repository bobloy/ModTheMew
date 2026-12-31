using System;
using System.Runtime.InteropServices;
using System.Text;

namespace ModTheMew;

/// <summary>
/// Runtime binding to the Mewjector loader API (MJ_* exports on version.dll).
/// Mewjector (NexusMods #218) is the actively maintained community loader;
/// hooks installed through it chain with other mods' hooks at the same RVA.
/// All members degrade gracefully when Mewjector is absent (legacy proxy or
/// plain system version.dll).
/// </summary>
public static unsafe class Mewjector
{
    private const int RequiredApiVersion = 3;
    private const string Owner = "ModTheMew";

    private static delegate* unmanaged[Cdecl]<nuint, int, void*, void**, int, byte*, int> _installHook;
    private static delegate* unmanaged[Cdecl]<nuint, int> _queryHook;
    private static delegate* unmanaged[Cdecl]<nuint> _getGameBase;
    private static delegate* unmanaged[Cdecl]<int> _verifyHooks;
    // MJ_Log is cdecl varargs; calling it as (owner, "%s", message) is ABI-safe
    // on win-x64 because varargs pointer args go in the same registers.
    private static delegate* unmanaged[Cdecl]<byte*, byte*, byte*, void> _log;

    public static bool IsAvailable { get; private set; }
    public static int ApiVersion { get; private set; }

    [DllImport("kernel32", ExactSpelling = true)]
    private static extern nint GetModuleHandleA([MarshalAs(UnmanagedType.LPStr)] string name);

    [DllImport("kernel32", ExactSpelling = true)]
    private static extern nint GetProcAddress(nint module, [MarshalAs(UnmanagedType.LPStr)] string name);

    public static bool Init()
    {
        nint mj = GetModuleHandleA("version.dll");
        if (mj == 0) return false;

        var getVersion = (delegate* unmanaged[Cdecl]<int>)GetProcAddress(mj, "MJ_GetVersion");
        if (getVersion == null) return false;   // plain system version.dll or legacy proxy
        ApiVersion = getVersion();
        if (ApiVersion < RequiredApiVersion) return false;

        _installHook = (delegate* unmanaged[Cdecl]<nuint, int, void*, void**, int, byte*, int>)GetProcAddress(mj, "MJ_InstallHook");
        _queryHook   = (delegate* unmanaged[Cdecl]<nuint, int>)GetProcAddress(mj, "MJ_QueryHook");
        _getGameBase = (delegate* unmanaged[Cdecl]<nuint>)GetProcAddress(mj, "MJ_GetGameBase");
        _verifyHooks = (delegate* unmanaged[Cdecl]<int>)GetProcAddress(mj, "MJ_VerifyHooks");
        _log         = (delegate* unmanaged[Cdecl]<byte*, byte*, byte*, void>)GetProcAddress(mj, "MJ_Log");

        IsAvailable = _installHook != null && _getGameBase != null && _log != null;
        return IsAvailable;
    }

    public static nint GameBase => IsAvailable ? (nint)_getGameBase() : 0;

    /// <summary>Number of hooks other mods (or we) have chained at an RVA.</summary>
    public static int HookCount(nint rva)
        => IsAvailable && _queryHook != null ? _queryHook((nuint)rva) : 0;

    /// <summary>Scan all Mewjector-managed hook sites for corruption. Returns corrupted count.</summary>
    public static int VerifyHooks()
        => IsAvailable && _verifyHooks != null ? _verifyHooks() : 0;

    /// <summary>
    /// Install a chainable hook at GameBase+rva, writing the call-next trampoline
    /// directly into `original` so Mewjector can populate the caller's slot before
    /// patching the target prologue. Returns true on success.
    /// </summary>
    public static bool InstallHook(nint rva, nint detour, out nint original, int priority = 10)
    {
        original = 0;
        if (!IsAvailable) return false;
        fixed (nint* pOrig = &original)
        fixed (byte* owner = Ascii(Owner))
        {
            if (_installHook((nuint)rva, 0, (void*)detour, (void**)pOrig, priority, owner) == 0)
            {
                original = 0;
                return false;
            }
        }
        return original != 0;
    }

    /// <summary>
    /// Install a chainable hook at GameBase+rva. Returns the call-next trampoline,
    /// or 0 on failure. NOTE: Mewjector does not relocate RIP-relative instructions
    /// in the stolen range (14 bytes) — prefer Hooker (MinHook) for such sites.
    /// </summary>
    public static nint InstallHook(nint rva, nint detour, int priority = 10)
        => InstallHook(rva, detour, out nint trampoline, priority) ? trampoline : 0;

    /// <summary>Write to mod_logs/chainloader.log (shared with the loader and other mods).</summary>
    public static void Log(string message)
    {
        if (!IsAvailable || _log == null) return;
        fixed (byte* owner = Ascii(Owner))
        fixed (byte* fmt = Ascii("%s"))
        fixed (byte* msg = Ascii(message))
            _log(owner, fmt, msg);
    }

    private static byte[] Ascii(string s)
    {
        var b = new byte[Encoding.UTF8.GetByteCount(s) + 1];
        Encoding.UTF8.GetBytes(s, 0, s.Length, b, 0);
        return b;
    }
}
