/*
 * ModTheMew — version.dll proxy
 * Forwards to version_real.dll. Uses a hook instead of CreateThread.
 */

#define WIN32_LEAN_AND_MEAN
#include <windows.h>

static HMODULE g_real = NULL;
static volatile LONG g_loaded = 0;
static volatile LONG g_modLoaded = 0;
static char g_dir[MAX_PATH] = {0};
static FARPROC fp[17] = {0};

static const char* NAMES[] = {
    "GetFileVersionInfoA", "GetFileVersionInfoByHandle",
    "GetFileVersionInfoExA", "GetFileVersionInfoExW",
    "GetFileVersionInfoSizeA", "GetFileVersionInfoSizeExA",
    "GetFileVersionInfoSizeExW", "GetFileVersionInfoSizeW",
    "GetFileVersionInfoW",
    "VerFindFileA", "VerFindFileW",
    "VerInstallFileA", "VerInstallFileW",
    "VerLanguageNameA", "VerLanguageNameW",
    "VerQueryValueA", "VerQueryValueW"
};

static void EnsureLoaded(void)
{
    if (InterlockedCompareExchange(&g_loaded, 1, 0) == 0) {
        char path[MAX_PATH];
        snprintf(path, MAX_PATH, "%s\\version_real.dll", g_dir);
        g_real = LoadLibraryA(path);
        if (g_real) {
            for (int i = 0; i < 17; i++)
                fp[i] = GetProcAddress(g_real, NAMES[i]);
        }
    }
}

/* Try to load ModTheMew on first forwarded call (once only) */
static void TryLoadMod(void)
{
    if (InterlockedCompareExchange(&g_modLoaded, 1, 0) == 0) {
        char modPath[MAX_PATH];
        snprintf(modPath, MAX_PATH, "%s\\Mods\\ModTheMew.dll", g_dir);

        HMODULE mod = LoadLibraryA(modPath);
        if (mod) {
            typedef void (*InitFn)(void);
            InitFn init = (InitFn)GetProcAddress(mod, "ModTheMew_Init");
            if (init) init();
        }
        /* Write a simple log */
        char logPath[MAX_PATH];
        snprintf(logPath, MAX_PATH, "%s\\modthemew_debug.log", g_dir);
        HANDLE hFile = CreateFileA(logPath, GENERIC_WRITE, 0, NULL,
                                   CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, NULL);
        if (hFile != INVALID_HANDLE_VALUE) {
            char msg[512];
            int len;
            if (mod)
                len = snprintf(msg, sizeof(msg),
                    "[ModTheMew] Loaded ModTheMew.dll at %p\r\n", (void*)mod);
            else
                len = snprintf(msg, sizeof(msg),
                    "[ModTheMew] ModTheMew.dll not found (err %lu)\r\n",
                    GetLastError());
            DWORD written;
            WriteFile(hFile, msg, (DWORD)len, &written, NULL);
            CloseHandle(hFile);
        }
    }
}

BOOL APIENTRY DllMain(HMODULE hModule, DWORD reason, LPVOID reserved)
{
    (void)reserved;
    if (reason == DLL_PROCESS_ATTACH) {
        DisableThreadLibraryCalls(hModule);
        GetModuleFileNameA(hModule, g_dir, MAX_PATH);
        char* s = strrchr(g_dir, '\\');
        if (s) *s = '\0';
        /* No CreateThread, no LoadLibrary — just save the dir */
    }
    return TRUE;
}

typedef LONG_PTR (*Fn6)(LONG_PTR,LONG_PTR,LONG_PTR,LONG_PTR,LONG_PTR,LONG_PTR);

#define STUB(n) \
__declspec(dllexport) LONG_PTR __cdecl mtm_fwd_##n( \
    LONG_PTR a,LONG_PTR b,LONG_PTR c,LONG_PTR d,LONG_PTR e,LONG_PTR f) \
{ EnsureLoaded(); TryLoadMod(); return fp[n]?((Fn6)fp[n])(a,b,c,d,e,f):0; }

STUB(0) STUB(1) STUB(2) STUB(3) STUB(4) STUB(5) STUB(6) STUB(7)
STUB(8) STUB(9) STUB(10) STUB(11) STUB(12) STUB(13) STUB(14) STUB(15) STUB(16)
