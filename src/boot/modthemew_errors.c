/*
 * modthemew_errors.c — Native error dialog interception (MessageBoxA/W/ExA/ExW),
 * Vectored Exception Handler crash tracing, and clean game-window close helper.
 *
 * Always logs every native dialog verbatim to `modthemew_errors.log` and forwards
 * it to managed ModTheMew (modthemew.log + HUD + DevRpc).
 * When env var MODTHEMEW_AUTO_DISMISS_DIALOGS=1 is set (automated test harness),
 * dialogs are logged and dismissed immediately (returns IDOK) so the game thread
 * never hangs invisibly behind a modal box.
 */
#define WIN32_LEAN_AND_MEAN
#define MTM_BOOT_BUILD 1
#include <windows.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "MinHook.h"
#include "modthemew_api.h"

typedef int (WINAPI *fn_MessageBoxA)(HWND, LPCSTR, LPCSTR, UINT);
typedef int (WINAPI *fn_MessageBoxW)(HWND, LPCWSTR, LPCWSTR, UINT);
typedef int (WINAPI *fn_MessageBoxExA)(HWND, LPCSTR, LPCSTR, UINT, WORD);
typedef int (WINAPI *fn_MessageBoxExW)(HWND, LPCWSTR, LPCWSTR, UINT, WORD);

static fn_MessageBoxA   o_MessageBoxA   = NULL;
static fn_MessageBoxW   o_MessageBoxW   = NULL;
static fn_MessageBoxExA o_MessageBoxExA = NULL;
static fn_MessageBoxExW o_MessageBoxExW = NULL;

static MTM_ErrorCallbackFn g_errCb = NULL;
static volatile LONG       g_dialogCount = 0;
static volatile LONG       g_hooksInstalled = 0;
static volatile LONG       g_autoDismiss = 0;
static INIT_ONCE           g_errInitOnce = INIT_ONCE_STATIC_INIT;
static CRITICAL_SECTION    g_errCs;
static char                g_lastError[2048] = "";

static BOOL CALLBACK InitErrCsCallback(PINIT_ONCE initOnce, PVOID param, PVOID* ctx)
{
    (void)initOnce; (void)param; (void)ctx;
    InitializeCriticalSection(&g_errCs);
    return TRUE;
}

static void EnsureErrCs(void)
{
    InitOnceExecuteOnce(&g_errInitOnce, InitErrCsCallback, NULL, NULL);
}

static void WideToUtf8(LPCWSTR w, char* out, int cap)
{
    if (!out || cap <= 0) return;
    if (!w) { out[0] = '\0'; return; }
    int n = WideCharToMultiByte(CP_UTF8, 0, w, -1, out, cap, NULL, NULL);
    if (n <= 0) out[0] = '\0';
}

static void RecordErrorEvent(const char* kind, const char* title, const char* text)
{
    if (!kind) kind = "error";
    if (!title) title = "";
    if (!text) text = "";

    EnsureErrCs();
    LONG newCount = InterlockedIncrement(&g_dialogCount);

    EnterCriticalSection(&g_errCs);
    snprintf(g_lastError, sizeof(g_lastError), "[%s] title=\"%s\" text=\"%s\"", kind, title, text);

    FILE* f = NULL;
    if (fopen_s(&f, "modthemew_errors.log", "a") == 0 && f) {
        SYSTEMTIME st;
        GetLocalTime(&st);
        fprintf(f, "[%02u:%02u:%02u.%03u] %s\n",
            st.wHour, st.wMinute, st.wSecond, st.wMilliseconds, g_lastError);
        fflush(f);
        fclose(f);
    }
    LeaveCriticalSection(&g_errCs);

    MTM_UiSetErrorCount((int)newCount);

    MTM_ErrorCallbackFn cb = g_errCb;
    if (cb) cb(kind, title, text);
}

static int ShouldAutoDismiss(void)
{
    if (g_autoDismiss) return 1;
    char buf[16];
    DWORD n = GetEnvironmentVariableA("MODTHEMEW_AUTO_DISMISS_DIALOGS", buf, sizeof(buf));
    return (n > 0 && (buf[0] == '1' || buf[0] == 't' || buf[0] == 'T'));
}

static int WINAPI h_MessageBoxA(HWND hWnd, LPCSTR lpText, LPCSTR lpCaption, UINT uType)
{
    RecordErrorEvent("MessageBoxA", lpCaption ? lpCaption : "", lpText ? lpText : "");
    if (ShouldAutoDismiss()) return IDOK;
    return o_MessageBoxA ? o_MessageBoxA(hWnd, lpText, lpCaption, uType) : IDOK;
}

static int WINAPI h_MessageBoxW(HWND hWnd, LPCWSTR lpText, LPCWSTR lpCaption, UINT uType)
{
    char title[512], text[1536];
    WideToUtf8(lpCaption, title, sizeof(title));
    WideToUtf8(lpText, text, sizeof(text));
    RecordErrorEvent("MessageBoxW", title, text);
    if (ShouldAutoDismiss()) return IDOK;
    return o_MessageBoxW ? o_MessageBoxW(hWnd, lpText, lpCaption, uType) : IDOK;
}

static int WINAPI h_MessageBoxExA(HWND hWnd, LPCSTR lpText, LPCSTR lpCaption, UINT uType, WORD wLang)
{
    RecordErrorEvent("MessageBoxExA", lpCaption ? lpCaption : "", lpText ? lpText : "");
    if (ShouldAutoDismiss()) return IDOK;
    return o_MessageBoxExA ? o_MessageBoxExA(hWnd, lpText, lpCaption, uType, wLang) : IDOK;
}

static int WINAPI h_MessageBoxExW(HWND hWnd, LPCWSTR lpText, LPCWSTR lpCaption, UINT uType, WORD wLang)
{
    char title[512], text[1536];
    WideToUtf8(lpCaption, title, sizeof(title));
    WideToUtf8(lpText, text, sizeof(text));
    RecordErrorEvent("MessageBoxExW", title, text);
    if (ShouldAutoDismiss()) return IDOK;
    return o_MessageBoxExW ? o_MessageBoxExW(hWnd, lpText, lpCaption, uType, wLang) : IDOK;
}

static LONG CALLBACK MtmVectoredHandler(PEXCEPTION_POINTERS ep)
{
    if (!ep || !ep->ExceptionRecord) return EXCEPTION_CONTINUE_SEARCH;
    DWORD code = ep->ExceptionRecord->ExceptionCode;
    /* Only log genuinely fatal hardware faults, ignore benign C++/CLR/debugger SEH */
    if (code != EXCEPTION_ACCESS_VIOLATION &&
        code != EXCEPTION_ILLEGAL_INSTRUCTION &&
        code != EXCEPTION_INT_DIVIDE_BY_ZERO &&
        code != EXCEPTION_STACK_OVERFLOW) {
        return EXCEPTION_CONTINUE_SEARCH;
    }

    void* addr = ep->ExceptionRecord->ExceptionAddress;
    HMODULE mod = NULL;
    char modName[MAX_PATH] = "unknown";
    UINT_PTR rva = 0;
    if (GetModuleHandleExA(
            GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
            (LPCSTR)addr, &mod) && mod) {
        GetModuleFileNameA(mod, modName, MAX_PATH);
        char* slash = strrchr(modName, '\\');
        if (slash) memmove(modName, slash + 1, strlen(slash + 1) + 1);
        rva = (UINT_PTR)addr - (UINT_PTR)mod;
    }

    char msg[512];
    snprintf(msg, sizeof(msg), "code=0x%08lX at %s+0x%llX (addr=%p)",
        code, modName, (unsigned long long)rva, addr);
    RecordErrorEvent("VEH_EXCEPTION", modName, msg);
    return EXCEPTION_CONTINUE_SEARCH;
}

int __cdecl MTM_InstallErrorCapture(MTM_ErrorCallbackFn cb)
{
    EnsureErrCs();
    g_errCb = cb;
    if (InterlockedCompareExchange(&g_hooksInstalled, 1, 0) != 0)
        return 1;

    /* Clear stale error log on fresh startup */
    DeleteFileA("modthemew_errors.log");

    /* Ensure MinHook is initialized (harmless if already initialized) */
    MH_Initialize();

    HMODULE u32 = GetModuleHandleA("user32.dll");
    if (!u32) u32 = LoadLibraryA("user32.dll");
    if (u32) {
        void* pA   = (void*)GetProcAddress(u32, "MessageBoxA");
        void* pW   = (void*)GetProcAddress(u32, "MessageBoxW");
        void* pExA = (void*)GetProcAddress(u32, "MessageBoxExA");
        void* pExW = (void*)GetProcAddress(u32, "MessageBoxExW");

        if (pA   && MH_CreateHook(pA,   (void*)&h_MessageBoxA,   (void**)&o_MessageBoxA)   == MH_OK) MH_EnableHook(pA);
        if (pW   && MH_CreateHook(pW,   (void*)&h_MessageBoxW,   (void**)&o_MessageBoxW)   == MH_OK) MH_EnableHook(pW);
        if (pExA && MH_CreateHook(pExA, (void*)&h_MessageBoxExA, (void**)&o_MessageBoxExA) == MH_OK) MH_EnableHook(pExA);
        if (pExW && MH_CreateHook(pExW, (void*)&h_MessageBoxExW, (void**)&o_MessageBoxExW) == MH_OK) MH_EnableHook(pExW);
    }

    AddVectoredExceptionHandler(0, MtmVectoredHandler);
    return 1;
}

void __cdecl MTM_SetAutoDismissDialogs(int enabled)
{
    InterlockedExchange(&g_autoDismiss, enabled ? 1 : 0);
}

int __cdecl MTM_GetErrorCount(void)
{
    return (int)g_dialogCount;
}

int __cdecl MTM_GetLastErrorText(char* outBuf, int cap)
{
    if (!outBuf || cap <= 0) return 0;
    EnsureErrCs();
    EnterCriticalSection(&g_errCs);
    strncpy_s(outBuf, (size_t)cap, g_lastError, _TRUNCATE);
    int len = (int)strlen(outBuf);
    LeaveCriticalSection(&g_errCs);
    return len;
}

static BOOL CALLBACK CloseGameWindowProc(HWND hwnd, LPARAM lp)
{
    DWORD pid = 0;
    GetWindowThreadProcessId(hwnd, &pid);
    if (pid == GetCurrentProcessId() && IsWindowVisible(hwnd)) {
        wchar_t cls[64] = L"";
        GetClassNameW(hwnd, cls, 64);
        if (wcscmp(cls, L"ModTheMewHudClass") != 0) {
            PostMessageW(hwnd, WM_CLOSE, 0, 0);
            (*(int*)lp)++;
        }
    }
    return TRUE;
}

int __cdecl MTM_RequestGameQuit(void)
{
    int closed = 0;
    EnumWindows(CloseGameWindowProc, (LPARAM)&closed);
    return closed;
}
