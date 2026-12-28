using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace ModTheMew;

/// <summary>
/// Optional zero-crash runtime C-ABI bridge to `Pseudonym-Tim/mewgenics-ui-api` (`mew_ui_api.h`).
///
/// Probes already-loaded process modules via `GetModuleHandleA` / `K32EnumProcessModules` +
/// `GetProcAddress` (never forcing `LoadLibrary` or failing when `MewUI API` is absent), so
/// ModTheMew Lua scripts and native plugins can drive Flash/SWF labels, visibility, and scene
/// bindings whenever `MewUI API` coexists in `mods/`.
/// </summary>
public static unsafe class MewUiBridge
{
    private const string KERNEL32 = "kernel32.dll";

    [DllImport(KERNEL32, ExactSpelling = true, SetLastError = true)]
    private static extern nint GetModuleHandleA(byte* lpModuleName);

    [DllImport(KERNEL32, ExactSpelling = true, SetLastError = true)]
    private static extern nint GetProcAddress(nint hModule, byte* lpProcName);

    [DllImport(KERNEL32, ExactSpelling = true, SetLastError = true)]
    private static extern nint GetCurrentProcess();

    [DllImport(KERNEL32, ExactSpelling = true, SetLastError = true)]
    private static extern int K32EnumProcessModules(nint hProcess, nint* lphModule, uint cb, out uint lpcbNeeded);

    [DllImport(KERNEL32, ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetModuleFileNameW(nint hModule, char* lpFilename, uint nSize);

    private static readonly string[] CandidateDllNames =
    {
        "mew_ui_api.dll",
        "mewgenics_ui_api.dll",
        "mewgenics-ui-api.dll",
        "MewUI.dll",
    };

    private static readonly object _lock = new();
    private static bool _probed;
    private static nint _moduleHandle;
    private static string _moduleName = "";

    // Cached optional C exports from mew_ui_api.h
    private static nint _fnGetVersion;
    private static nint _fnInitSceneBinding;
    private static nint _fnLogMessage;
    private static nint _fnSetText;
    private static nint _fnSetVisible;

    public static bool IsAvailable
    {
        get
        {
            if (!_probed) Probe();
            return _moduleHandle != 0;
        }
    }

    public static string LoadedModuleName
    {
        get
        {
            if (!_probed) Probe();
            return _moduleName;
        }
    }

    /// <summary>
    /// Probe loaded modules for `mew_ui_api` exports (`MewUI_InitSceneBinding`, etc.).
    /// Safe to call at startup or later after all chainloaded mods finish loading.
    /// </summary>
    public static bool Probe(bool forceRefresh = false)
    {
        lock (_lock)
        {
            if (_probed && !forceRefresh && _moduleHandle != 0)
                return true;

            _probed = true;
            _moduleHandle = 0;
            _moduleName = "";
            _fnGetVersion = 0;
            _fnInitSceneBinding = 0;
            _fnLogMessage = 0;
            _fnSetText = 0;
            _fnSetVisible = 0;

            try
            {
                // 1. Fast check by common DLL names
                foreach (string name in CandidateDllNames)
                {
                    nint h = GetModHandleAscii(name);
                    if (h != 0 && TryBindExports(h))
                    {
                        _moduleHandle = h;
                        _moduleName = ReadModuleBaseName(h, name);
                        ModTheMewCore.Log($"[MewUiBridge] Attached to loaded '{_moduleName}' @ 0x{h:X}");
                        return true;
                    }
                }

                // 2. Fallback: scan loaded process modules in case Mewtator/loadorder prefixed the filename
                nint* mods = stackalloc nint[256];
                if (K32EnumProcessModules(GetCurrentProcess(), mods, (uint)(256 * sizeof(nint)), out uint needed) != 0)
                {
                    int count = Math.Min(256, (int)(needed / sizeof(nint)));
                    for (int i = 0; i < count; i++)
                    {
                        nint h = mods[i];
                        if (h == 0) continue;
                        if (GetExportAscii(h, "MewUI_InitSceneBinding") != 0 ||
                            GetExportAscii(h, "MewUI_GetVersion") != 0 ||
                            GetExportAscii(h, "MewUI_Start") != 0)
                        {
                            TryBindExports(h);
                            _moduleHandle = h;
                            _moduleName = ReadModuleBaseName(h, "mew_ui_api.dll");
                            ModTheMewCore.Log($"[MewUiBridge] Discovered '{_moduleName}' via export scan @ 0x{h:X}");
                            return true;
                        }
                    }
                }
            }
            catch
            {
                // Never fault if process enumeration is restricted
            }

            return false;
        }
    }

    public static string StatusSummary()
    {
        if (!IsAvailable)
            return "MewUI:not_loaded (optional)";

        int ver = GetApiVersion();
        return ver > 0
            ? $"MewUI:active ({_moduleName}, api=v{ver})"
            : $"MewUI:active ({_moduleName})";
    }

    public static int GetApiVersion()
    {
        if (!IsAvailable || _fnGetVersion == 0) return 0;
        try
        {
            return ((delegate* unmanaged[Cdecl]<int>)_fnGetVersion)();
        }
        catch { return 0; }
    }

    public static bool BindScene(string sceneName)
    {
        if (!IsAvailable || _fnInitSceneBinding == 0 || string.IsNullOrWhiteSpace(sceneName))
            return false;

        byte[] bytes = Encoding.UTF8.GetBytes(sceneName + "\0");
        fixed (byte* pScene = bytes)
        {
            try
            {
                int rc = ((delegate* unmanaged[Cdecl]<byte*, int>)_fnInitSceneBinding)(pScene);
                return rc >= 0;
            }
            catch { return false; }
        }
    }

    public static bool LogMessage(string message)
    {
        if (!IsAvailable || _fnLogMessage == 0 || message == null)
            return false;

        byte[] bytes = Encoding.UTF8.GetBytes(message + "\0");
        fixed (byte* pMsg = bytes)
        {
            try
            {
                ((delegate* unmanaged[Cdecl]<byte*, void>)_fnLogMessage)(pMsg);
                return true;
            }
            catch { return false; }
        }
    }

    public static bool SetText(string elementPath, string text)
    {
        if (!IsAvailable || _fnSetText == 0 || string.IsNullOrWhiteSpace(elementPath))
            return false;

        byte[] pathBytes = Encoding.UTF8.GetBytes(elementPath + "\0");
        byte[] textBytes = Encoding.UTF8.GetBytes((text ?? "") + "\0");
        fixed (byte* pPath = pathBytes)
        fixed (byte* pText = textBytes)
        {
            try
            {
                int rc = ((delegate* unmanaged[Cdecl]<byte*, byte*, int>)_fnSetText)(pPath, pText);
                return rc != 0;
            }
            catch { return false; }
        }
    }

    public static bool SetVisible(string elementPath, bool visible)
    {
        if (!IsAvailable || _fnSetVisible == 0 || string.IsNullOrWhiteSpace(elementPath))
            return false;

        byte[] bytes = Encoding.UTF8.GetBytes(elementPath + "\0");
        fixed (byte* pPath = bytes)
        {
            try
            {
                int rc = ((delegate* unmanaged[Cdecl]<byte*, byte, int>)_fnSetVisible)(pPath, (byte)(visible ? 1 : 0));
                return rc != 0;
            }
            catch { return false; }
        }
    }

    private static bool TryBindExports(nint hMod)
    {
        _fnGetVersion = FirstExport(hMod, "MewUI_GetVersion", "MewUI_GetApiVersion");
        _fnInitSceneBinding = FirstExport(hMod, "MewUI_InitSceneBinding", "MewUI_BindScene");
        _fnLogMessage = FirstExport(hMod, "MewUI_LogMessage", "MewUI_Log");
        _fnSetText = FirstExport(hMod, "MewUI_SetText", "MewUI_SetElementText");
        _fnSetVisible = FirstExport(hMod, "MewUI_SetVisible", "MewUI_SetElementVisible");
        return _fnInitSceneBinding != 0 || _fnGetVersion != 0 || _fnSetText != 0 || _fnLogMessage != 0;
    }

    private static nint FirstExport(nint hMod, string primary, string secondary)
    {
        nint p = GetExportAscii(hMod, primary);
        return p != 0 ? p : GetExportAscii(hMod, secondary);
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

    private static string ReadModuleBaseName(nint hMod, string fallback)
    {
        char* buf = stackalloc char[260];
        uint len = GetModuleFileNameW(hMod, buf, 260);
        if (len == 0) return fallback;
        string full = new string(buf, 0, (int)len);
        return Path.GetFileName(full);
    }
}
