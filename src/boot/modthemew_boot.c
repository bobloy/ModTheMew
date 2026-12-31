/*
 * ModTheMewBoot — Dual-boot loader-agnostic native C host & Plugin SDK shim.
 *
 * Responsibilities:
 *   1. Loader-agnostic idempotent initialization supporting:
 *      a) Mewjector v3.5+ via DllMain (DLL_PROCESS_ATTACH) / optional MJ_* API
 *      b) Mewjector PR #4 alternative entry point (`MjInit`)
 *      c) Official Mewgenics v1.2+ `-loaddlls` startup DLL loader (`LoadLibraryA`
 *         -> `DllMain`; zero dependency on `version.dll` existing in the process)
 *   2. Resolves `e_sqlite3.dll`, `ModTheMew.dll`, and `plugins\*.dll` strictly
 *      relative to ModTheMewBoot.dll's own directory (`GetModuleHandleExA` +
 *      `GetModuleFileNameA`) so deployment works from `mods/`, `-modpaths`, or
 *      `-loaddlls` with zero root DLLs.
 *   3. Statically embeds multi-hook MinHook (`MH_*` exports) and provides a
 *      thread-safe, RIP-safe, priority-ordered hook-chaining service (`MTM_InstallHookRaw`,
 *      `MTM_InstallHookByName`, `MTM_RemoveHookRaw`, `MTM_GetHookCount`, `MTM_GetHookInfo`).
 *   4. Bridges public C-ABI calls (`MTM_ResolveTarget`, `MTM_RegisterNativeFn`,
 *      `MTM_FireCustomEvent`, `MTM_EvalLua`, `MTM_RequestReloadMods`) to NativeAOT
 *      `ModTheMew.dll` via `MTM_RegisterCoreBridge()` (with automatic v0.4.0 export
 *      fallback).
 *   5. Scans `<boot_dir>\plugins\*.dll` in sorted alphabetical order once core
 *      initialization completes (or when signaled via `MTM_NotifyCoreReady()`),
 *      invoking optional `MTM_PluginInit(const MTM_HostApi* api)` with SEH fault
 *      isolation.
 *   6. Exports `MTM_GetTlsRngStream()` reading xoshiro256 RNG at `TLS[0] + 0x178`,
 *      plus Win32 HUD (`modthemew_hud.c`) and error capture (`modthemew_errors.c`).
 */
#define WIN32_LEAN_AND_MEAN
#define MTM_BOOT_BUILD 1
#include <windows.h>
#include <intrin.h>
#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "MinHook.h"
#include "mewjector.h"
#include "modthemew_api.h"
#include "modthemew_overlay.h"

/* Internal HUD callback accessors from modthemew_hud.c */
extern MTM_UiReloadCallbackFn MTM_InternalGetUiReloadCallback(void);
extern MTM_UiEvalCallbackFn   MTM_InternalGetUiEvalCallback(void);

#define MAX_TRACKED_HOOKS 512

typedef struct TrackedHookEntry {
    ULONG_PTR ident;
    void*     target;
    void*     detour;
    void*     trampoline;
    int       priority;
    UINT      seq;
    char      modId[64];
    char      targetName[64];
} TrackedHookEntry;

static INIT_ONCE         g_bootCsOnce = INIT_ONCE_STATIC_INIT;
static CRITICAL_SECTION  g_logCs;
static CRITICAL_SECTION  g_hookCs;
static CRITICAL_SECTION  g_bridgeCs;

static MewjectorAPI      g_mj;
static int               g_mjOk = 0;
static volatile LONG     g_mjChecked = 0;

static char              g_dir[MAX_PATH] = "";
static volatile LONG     g_dirResolved = 0;
static volatile LONG     g_bootInitStarted = 0;
static volatile LONG     g_pluginsLoaded = 0;
static volatile LONG     g_pluginCount = 0;
static volatile LONG     g_logResetDone = 0;

static TrackedHookEntry  g_hookTable[MAX_TRACKED_HOOKS];
static int               g_hookCount = 0;
static ULONG_PTR         g_nextHookIdent = 0x1000;
static UINT              g_nextHookSeq = 1;

static MTM_CoreCallbacks g_coreCbs;

/* =========================================================================
 *  Critical Sections, Self-Directory Resolution & Boot Logging
 * ========================================================================= */

static BOOL CALLBACK InitBootCsCallback(PINIT_ONCE initOnce, PVOID param, PVOID* ctx)
{
    (void)initOnce; (void)param; (void)ctx;
    InitializeCriticalSection(&g_logCs);
    InitializeCriticalSection(&g_hookCs);
    InitializeCriticalSection(&g_bridgeCs);
    memset(&g_coreCbs, 0, sizeof(g_coreCbs));
    return TRUE;
}

static void EnsureBootCs(void)
{
    InitOnceExecuteOnce(&g_bootCsOnce, InitBootCsCallback, NULL, NULL);
}

static void ResolveBootDir(HINSTANCE hintModule)
{
    if (InterlockedCompareExchange(&g_dirResolved, 0, 0) != 0)
        return;

    HMODULE hSelf = (HMODULE)hintModule;
    if (!hSelf) {
        GetModuleHandleExA(
            GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
            (LPCSTR)&ResolveBootDir,
            &hSelf);
    }

    char buf[MAX_PATH];
    buf[0] = '\0';
    if (hSelf && GetModuleFileNameA(hSelf, buf, MAX_PATH) > 0) {
        char* s1 = strrchr(buf, '\\');
        char* s2 = strrchr(buf, '/');
        char* sep = (s1 && s2) ? (s1 > s2 ? s1 : s2) : (s1 ? s1 : s2);
        if (sep) *sep = '\0';

        EnsureBootCs();
        EnterCriticalSection(&g_logCs);
        if (!g_dir[0]) {
            strncpy_s(g_dir, sizeof(g_dir), buf, _TRUNCATE);
        }
        LeaveCriticalSection(&g_logCs);
        InterlockedExchange(&g_dirResolved, 1);
    }
}

static void EnsureMewjectorChecked(void)
{
    if (InterlockedCompareExchange(&g_mjChecked, 1, 0) == 0) {
        /* MJ_Require / MJ_Resolve only inspect an already-loaded version.dll via
           GetModuleHandleA("version.dll"); zero dependency on version.dll existing,
           and safe if Windows system version.dll is loaded under v1.2 -loaddlls. */
        g_mjOk = MJ_Require("ModTheMewBoot") && MJ_Resolve(&g_mj);
    }
}

static FILE* OpenBootLogFile(const char* mode)
{
    char envPath[MAX_PATH];
    DWORD n = GetEnvironmentVariableA("MODTHEMEW_BOOT_LOG", envPath, sizeof(envPath));
    if (n > 0 && n < sizeof(envPath)) {
        if (_stricmp(envPath, "none") == 0 || _stricmp(envPath, "off") == 0)
            return NULL;
        FILE* f = NULL;
        if (fopen_s(&f, envPath, mode) == 0 && f)
            return f;
    }

    FILE* f = NULL;
    if (fopen_s(&f, "modthemew_boot.log", mode) == 0 && f)
        return f;

    ResolveBootDir(NULL);
    if (g_dir[0]) {
        char fallback[MAX_PATH];
        snprintf(fallback, sizeof(fallback), "%s\\modthemew_boot.log", g_dir);
        if (fopen_s(&f, fallback, mode) == 0 && f)
            return f;
    }
    return NULL;
}

static void BootLogFmt(const char* tag, const char* fmt, ...)
{
    EnsureBootCs();
    char body[1536];
    va_list ap;
    va_start(ap, fmt);
    vsnprintf(body, sizeof(body), fmt, ap);
    va_end(ap);

    const char* owner = (tag && tag[0]) ? tag : "ModTheMewBoot";

    EnterCriticalSection(&g_logCs);
    const char* openMode = "a";
    if (InterlockedCompareExchange(&g_logResetDone, 1, 0) == 0)
        openMode = "w";

    FILE* f = OpenBootLogFile(openMode);
    if (f) {
        SYSTEMTIME st;
        GetLocalTime(&st);
        fprintf(f, "[%02u:%02u:%02u.%03u] [%s] %s\n",
            st.wHour, st.wMinute, st.wSecond, st.wMilliseconds, owner, body);
        fflush(f);
        fclose(f);
    }
    LeaveCriticalSection(&g_logCs);

    if (g_mjOk && g_mj.Log) {
        g_mj.Log(owner, "%s", body);
    }
}

void MTM_InternalBootLog(const char* tag, const char* msg)
{
    if (!msg) return;
    BootLogFmt(tag, "%s", msg);
}

void __cdecl MTM_Log(const char* modId, const char* messageUtf8)
{
    if (!messageUtf8) return;
    const char* tag = (modId && modId[0]) ? modId : "NativePlugin";
    BootLogFmt(tag, "%s", messageUtf8);

    char hudLine[1024];
    snprintf(hudLine, sizeof(hudLine), "[%s] %s", tag, messageUtf8);
    MTM_UiAppendLog(hudLine);
}

/* =========================================================================
 *  TLS+0x178 Simulation RNG Accessor
 * ========================================================================= */

void* __cdecl MTM_GetTlsRngStream(void)
{
    __try {
        char** tls = (char**)__readgsqword(0x58);
        if (!tls) return NULL;
        char* block = tls[0];
        if (!block) return NULL;
        return (void*)(block + 0x178);
    }
    __except (EXCEPTION_EXECUTE_HANDLER) {
        return NULL;
    }
}

/* =========================================================================
 *  Shared RIP-Safe Priority-Ordered Hook Chaining (Static Multi-Hook MinHook)
 * ========================================================================= */

/* Compare two TrackedHookEntry pointers for MinHook ENABLE order:
 * Higher priority number is enabled FIRST (sits closest to original function, runs LAST).
 * Lower priority number is enabled LAST (sits at target prologue, runs FIRST).
 * Equal priority ties are broken by descending registration sequence so earlier
 * registrants run FIRST. */
static int CompareHooksForEnableOrder(const void* a, const void* b)
{
    const TrackedHookEntry* ha = *(const TrackedHookEntry* const*)a;
    const TrackedHookEntry* hb = *(const TrackedHookEntry* const*)b;
    if (ha->priority != hb->priority)
        return (ha->priority > hb->priority) ? -1 : 1;
    if (ha->seq != hb->seq)
        return (ha->seq > hb->seq) ? -1 : 1;
    return 0;
}

static int CollectTargetHooksLocked(void* target, TrackedHookEntry** outList, int maxOut)
{
    int n = 0;
    for (int i = 0; i < g_hookCount && n < maxOut; i++) {
        if (g_hookTable[i].target == target) {
            outList[n++] = &g_hookTable[i];
        }
    }
    if (n > 1) {
        qsort(outList, (size_t)n, sizeof(TrackedHookEntry*), CompareHooksForEnableOrder);
    }
    return n;
}

static void DisableTargetChainTopDownLocked(TrackedHookEntry** sortedEnableOrder, int count)
{
    /* Disable in reverse of enable order (top-most hook first) so MinHook restores
       each layer's saved prologue cleanly without extra DisableHookChain churn. */
    for (int i = count - 1; i >= 0; i--) {
        MH_DisableHookEx(sortedEnableOrder[i]->ident, sortedEnableOrder[i]->target);
    }
}

static MH_STATUS EnableTargetChainBottomUpLocked(TrackedHookEntry** sortedEnableOrder, int count, ULONG_PTR* failedIdentOut)
{
    for (int i = 0; i < count; i++) {
        MH_STATUS st = MH_EnableHookEx(sortedEnableOrder[i]->ident, sortedEnableOrder[i]->target);
        if (st != MH_OK && st != MH_ERROR_ENABLED) {
            if (failedIdentOut) *failedIdentOut = sortedEnableOrder[i]->ident;
            return st;
        }
    }
    return MH_OK;
}

static int InstallHookInternal(void* target, void* detour, void** origOut, int priority, const char* modId, const char* targetName)
{
    if (!target || !detour || target == detour) {
        if (origOut) *origOut = NULL;
        return MTM_ERR_INVALID_ARG;
    }

    const char* owner = (modId && modId[0]) ? modId : "unknown";
    const char* sym   = (targetName && targetName[0]) ? targetName : "";

    EnsureBootCs();
    EnterCriticalSection(&g_hookCs);

    MH_STATUS initSt = MH_Initialize();
    if (initSt != MH_OK && initSt != MH_ERROR_ALREADY_INITIALIZED) {
        if (origOut) InterlockedExchangePointer(origOut, NULL);
        LeaveCriticalSection(&g_hookCs);
        BootLogFmt("HookService", "ERROR: MH_Initialize failed (%s)", MH_StatusToString(initSt));
        return MTM_ERR_MINHOOK_INIT;
    }

    /* Check duplicates BEFORE clearing *origOut so a redundant call never clobbers
       an already-active hook's live trampoline pointer. */
    for (int i = 0; i < g_hookCount; i++) {
        if (g_hookTable[i].target == target && g_hookTable[i].detour == detour) {
            BootLogFmt("HookService",
                "WARN: Duplicate hook rejected on %p (detour=%p, mod='%s', existing='%s')",
                target, detour, owner, g_hookTable[i].modId);
            LeaveCriticalSection(&g_hookCs);
            return MTM_ERR_DUPLICATE;
        }
    }

    if (origOut) InterlockedExchangePointer(origOut, NULL);

    if (g_hookCount >= MAX_TRACKED_HOOKS) {
        LeaveCriticalSection(&g_hookCs);
        BootLogFmt("HookService", "ERROR: Hook table full (%d) for mod '%s'", MAX_TRACKED_HOOKS, owner);
        return MTM_ERR_TABLE_FULL;
    }

    TrackedHookEntry* existing[MAX_TRACKED_HOOKS];
    int existingCount = CollectTargetHooksLocked(target, existing, MAX_TRACKED_HOOKS);
    if (existingCount > 0) {
        BootLogFmt("HookService",
            "Chaining hook on %p%s%s for mod '%s' (priority=%d, existing=%d)",
            target, sym[0] ? " (" : "", sym, owner, priority, existingCount);
        DisableTargetChainTopDownLocked(existing, existingCount);
    }

    ULONG_PTR ident = g_nextHookIdent++;
    void* tramp = NULL;
    MH_STATUS createSt = MH_CreateHookEx(ident, target, detour, &tramp);
    if (createSt != MH_OK) {
        if (existingCount > 0) {
            EnableTargetChainBottomUpLocked(existing, existingCount, NULL);
        }
        LeaveCriticalSection(&g_hookCs);
        BootLogFmt("HookService",
            "ERROR: MH_CreateHookEx failed on %p for mod '%s': %s (%d)",
            target, owner, MH_StatusToString(createSt), (int)createSt);
        return MTM_ERR_MINHOOK_CREATE;
    }

    TrackedHookEntry* slot = &g_hookTable[g_hookCount++];
    memset(slot, 0, sizeof(*slot));
    slot->ident      = ident;
    slot->target     = target;
    slot->detour     = detour;
    slot->trampoline = tramp;
    slot->priority   = priority;
    slot->seq        = g_nextHookSeq++;
    strncpy_s(slot->modId, sizeof(slot->modId), owner, _TRUNCATE);
    strncpy_s(slot->targetName, sizeof(slot->targetName), sym, _TRUNCATE);

    /* Publish trampoline BEFORE enabling the hook chain so concurrent callers
       entering `detour` on another thread (e.g. 60 Hz game loop) never read NULL. */
    if (origOut) {
        InterlockedExchangePointer(origOut, tramp);
    }

    TrackedHookEntry* fullChain[MAX_TRACKED_HOOKS];
    int fullCount = CollectTargetHooksLocked(target, fullChain, MAX_TRACKED_HOOKS);

    ULONG_PTR failedIdent = 0;
    MH_STATUS enableSt = EnableTargetChainBottomUpLocked(fullChain, fullCount, &failedIdent);
    if (enableSt != MH_OK) {
        /* Roll back newly added entry and restore prior chain; clear *origOut
           after disabling so no in-flight detour can observe NULL. */
        DisableTargetChainTopDownLocked(fullChain, fullCount);
        MH_RemoveHookEx(ident, target);
        g_hookCount--;
        if (origOut) {
            InterlockedExchangePointer(origOut, NULL);
        }

        int restoredCount = CollectTargetHooksLocked(target, existing, MAX_TRACKED_HOOKS);
        if (restoredCount > 0) {
            EnableTargetChainBottomUpLocked(existing, restoredCount, NULL);
        }
        LeaveCriticalSection(&g_hookCs);
        BootLogFmt("HookService",
            "ERROR: MH_EnableHookEx failed on %p for mod '%s' (ident=0x%llX): %s (%d)",
            target, owner, (unsigned long long)failedIdent, MH_StatusToString(enableSt), (int)enableSt);
        return MTM_ERR_MINHOOK_ENABLE;
    }

    LeaveCriticalSection(&g_hookCs);

    BootLogFmt("HookService",
        "Installed hook on %p%s%s%s -> detour=%p tramp=%p (mod='%s', priority=%d, chain=%d)",
        target,
        sym[0] ? " [" : "", sym, sym[0] ? "]" : "",
        detour, tramp, owner, priority, fullCount);
    return MTM_OK;
}

int __cdecl MTM_InstallHookRaw(void* target, void* detour, void** origOut, int priority, const char* modId)
{
    return InstallHookInternal(target, detour, origOut, priority, modId, NULL);
}

int __cdecl MTM_RemoveHookRaw(void* target)
{
    if (!target) return MTM_ERR_INVALID_ARG;

    EnsureBootCs();
    EnterCriticalSection(&g_hookCs);

    TrackedHookEntry* chain[MAX_TRACKED_HOOKS];
    int count = CollectTargetHooksLocked(target, chain, MAX_TRACKED_HOOKS);
    if (count == 0) {
        LeaveCriticalSection(&g_hookCs);
        return MTM_ERR_NOT_FOUND;
    }

    /* Disable top-down and remove all MinHook entries we own for `target` */
    for (int i = count - 1; i >= 0; i--) {
        ULONG_PTR id = chain[i]->ident;
        MH_DisableHookEx(id, target);
        MH_RemoveHookEx(id, target);
    }

    int dst = 0;
    for (int src = 0; src < g_hookCount; src++) {
        if (g_hookTable[src].target != target) {
            if (dst != src) g_hookTable[dst] = g_hookTable[src];
            dst++;
        }
    }
    int removed = g_hookCount - dst;
    g_hookCount = dst;

    LeaveCriticalSection(&g_hookCs);

    BootLogFmt("HookService", "Removed %d hook(s) on %p", removed, target);
    return MTM_OK;
}

int __cdecl MTM_GetHookCount(void)
{
    EnsureBootCs();
    EnterCriticalSection(&g_hookCs);
    int c = g_hookCount;
    LeaveCriticalSection(&g_hookCs);
    return c;
}

int __cdecl MTM_GetHookInfo(int index, MTM_HookInfo* outInfo)
{
    if (!outInfo || index < 0) return 0;
    EnsureBootCs();
    EnterCriticalSection(&g_hookCs);
    if (index >= g_hookCount) {
        LeaveCriticalSection(&g_hookCs);
        return 0;
    }
    const TrackedHookEntry* e = &g_hookTable[index];
    memset(outInfo, 0, sizeof(*outInfo));
    outInfo->target     = e->target;
    outInfo->detour     = e->detour;
    outInfo->trampoline = e->trampoline;
    outInfo->priority   = e->priority;
    strncpy_s(outInfo->modId, sizeof(outInfo->modId), e->modId, _TRUNCATE);
    strncpy_s(outInfo->targetName, sizeof(outInfo->targetName), e->targetName, _TRUNCATE);
    LeaveCriticalSection(&g_hookCs);
    return 1;
}

/* =========================================================================
 *  CoreBridge Registration & Forwarding to ModTheMew.dll
 * ========================================================================= */

/* Auto-seed v0.4.0+ exports from ModTheMew.dll if already loaded so forwarding
   works seamlessly both before and after MTM_RegisterCoreBridge() is called. */
static void TryBindLegacyCoreExportsLocked(HMODULE hCore)
{
    if (!hCore) hCore = GetModuleHandleA("ModTheMew.dll");
    if (!hCore) return;

    if (!g_coreCbs.ResolveTarget) {
        g_coreCbs.ResolveTarget = (MTM_ResolveTargetFn)GetProcAddress(hCore, "MTM_GetSymbolAddr");
    }
    if (!g_coreCbs.GetSymbolRva) {
        g_coreCbs.GetSymbolRva = (MTM_GetSymbolRvaFn)GetProcAddress(hCore, "MTM_GetSymbolRva");
    }
    if (!g_coreCbs.RegisterNativeFn) {
        g_coreCbs.RegisterNativeFn = (MTM_RegisterNativeFnPtr)GetProcAddress(hCore, "MTM_RegisterNativeFn");
    }
    if (!g_coreCbs.FireCustomEvent) {
        g_coreCbs.FireCustomEvent = (MTM_FireCustomEventFn)GetProcAddress(hCore, "MTM_FireCustomEvent");
    }
}

int __cdecl MTM_RegisterCoreBridge(const MTM_CoreCallbacks* cbs)
{
    if (!cbs) return MTM_ERR_INVALID_ARG;
    if (cbs->structSize < 0) return MTM_ERR_INVALID_ARG;
    if (cbs->structSize > 0 && (size_t)cbs->structSize < offsetof(MTM_CoreCallbacks, ResolveTarget))
        return MTM_ERR_INVALID_ARG;

    EnsureBootCs();
    EnterCriticalSection(&g_bridgeCs);

    size_t sz;
    if (cbs->structSize > 0) {
        sz = (size_t)cbs->structSize;
    } else if (cbs->apiVersion > 0 && cbs->apiVersion < 3) {
        sz = offsetof(MTM_CoreCallbacks, RequestReloadMods) + sizeof(cbs->RequestReloadMods);
    } else {
        sz = sizeof(MTM_CoreCallbacks);
    }

    g_coreCbs.structSize = (int)sizeof(MTM_CoreCallbacks);
    g_coreCbs.apiVersion = (cbs->apiVersion > MTM_API_VERSION) ? cbs->apiVersion : MTM_API_VERSION;

    /* ABI v2 prefix callbacks */
    if (sz >= offsetof(MTM_CoreCallbacks, ResolveTarget) + sizeof(cbs->ResolveTarget) && cbs->ResolveTarget)
        g_coreCbs.ResolveTarget = cbs->ResolveTarget;
    if (sz >= offsetof(MTM_CoreCallbacks, GetSymbolRva) + sizeof(cbs->GetSymbolRva) && cbs->GetSymbolRva)
        g_coreCbs.GetSymbolRva = cbs->GetSymbolRva;
    if (sz >= offsetof(MTM_CoreCallbacks, RegisterNativeFn) + sizeof(cbs->RegisterNativeFn) && cbs->RegisterNativeFn)
        g_coreCbs.RegisterNativeFn = cbs->RegisterNativeFn;
    if (sz >= offsetof(MTM_CoreCallbacks, FireCustomEvent) + sizeof(cbs->FireCustomEvent) && cbs->FireCustomEvent)
        g_coreCbs.FireCustomEvent = cbs->FireCustomEvent;
    if (sz >= offsetof(MTM_CoreCallbacks, EvalLua) + sizeof(cbs->EvalLua) && cbs->EvalLua)
        g_coreCbs.EvalLua = cbs->EvalLua;
    if (sz >= offsetof(MTM_CoreCallbacks, RequestReloadMods) + sizeof(cbs->RequestReloadMods) && cbs->RequestReloadMods)
        g_coreCbs.RequestReloadMods = cbs->RequestReloadMods;

    /* ABI v3 callbacks (safely zeroed when a v2 caller passes a smaller structSize) */
    g_coreCbs.EnqueueMainThread =
        (sz >= offsetof(MTM_CoreCallbacks, EnqueueMainThread) + sizeof(cbs->EnqueueMainThread))
            ? cbs->EnqueueMainThread : NULL;
    g_coreCbs.RegisterTick =
        (sz >= offsetof(MTM_CoreCallbacks, RegisterTick) + sizeof(cbs->RegisterTick))
            ? cbs->RegisterTick : NULL;
    g_coreCbs.UnregisterTick =
        (sz >= offsetof(MTM_CoreCallbacks, UnregisterTick) + sizeof(cbs->UnregisterTick))
            ? cbs->UnregisterTick : NULL;
    g_coreCbs.SubscribeEvent =
        (sz >= offsetof(MTM_CoreCallbacks, SubscribeEvent) + sizeof(cbs->SubscribeEvent))
            ? cbs->SubscribeEvent : NULL;
    g_coreCbs.UnsubscribeEvent =
        (sz >= offsetof(MTM_CoreCallbacks, UnsubscribeEvent) + sizeof(cbs->UnsubscribeEvent))
            ? cbs->UnsubscribeEvent : NULL;
    g_coreCbs.GetCoreContext =
        (sz >= offsetof(MTM_CoreCallbacks, GetCoreContext) + sizeof(cbs->GetCoreContext))
            ? cbs->GetCoreContext : NULL;
    g_coreCbs.RegisterMenuAction =
        (sz >= offsetof(MTM_CoreCallbacks, RegisterMenuAction) + sizeof(cbs->RegisterMenuAction))
            ? cbs->RegisterMenuAction : NULL;
    g_coreCbs.UnregisterMenuAction =
        (sz >= offsetof(MTM_CoreCallbacks, UnregisterMenuAction) + sizeof(cbs->UnregisterMenuAction))
            ? cbs->UnregisterMenuAction : NULL;
    g_coreCbs.RegisterDevRpcHandler =
        (sz >= offsetof(MTM_CoreCallbacks, RegisterDevRpcHandler) + sizeof(cbs->RegisterDevRpcHandler))
            ? cbs->RegisterDevRpcHandler : NULL;
    g_coreCbs.UnregisterDevRpcHandler =
        (sz >= offsetof(MTM_CoreCallbacks, UnregisterDevRpcHandler) + sizeof(cbs->UnregisterDevRpcHandler))
            ? cbs->UnregisterDevRpcHandler : NULL;
    g_coreCbs.CallCoreService =
        (sz >= offsetof(MTM_CoreCallbacks, CallCoreService) + sizeof(cbs->CallCoreService))
            ? cbs->CallCoreService : NULL;

    TryBindLegacyCoreExportsLocked(NULL);
    LeaveCriticalSection(&g_bridgeCs);

    BootLogFmt("CoreBridge", "Registered ModTheMew CoreBridge callbacks (apiVersion=%d, structSize=%u)",
        g_coreCbs.apiVersion, (unsigned)sz);
    return MTM_OK;
}

int __cdecl MTM_GetApiVersion(void)
{
    EnsureBootCs();
    EnterCriticalSection(&g_bridgeCs);
    int v = (g_coreCbs.apiVersion > MTM_API_VERSION) ? g_coreCbs.apiVersion : MTM_API_VERSION;
    LeaveCriticalSection(&g_bridgeCs);
    return v;
}

void* __cdecl MTM_ResolveTarget(const char* nameUtf8)
{
    if (!nameUtf8 || !nameUtf8[0]) return NULL;
    EnsureBootCs();
    EnterCriticalSection(&g_bridgeCs);
    if (!g_coreCbs.ResolveTarget) TryBindLegacyCoreExportsLocked(NULL);
    MTM_ResolveTargetFn fn = g_coreCbs.ResolveTarget;
    LeaveCriticalSection(&g_bridgeCs);
    return fn ? fn(nameUtf8) : NULL;
}

int __cdecl MTM_GetSymbolRva(const char* nameUtf8)
{
    if (!nameUtf8 || !nameUtf8[0]) return 0;
    EnsureBootCs();
    EnterCriticalSection(&g_bridgeCs);
    if (!g_coreCbs.GetSymbolRva) TryBindLegacyCoreExportsLocked(NULL);
    MTM_GetSymbolRvaFn fn = g_coreCbs.GetSymbolRva;
    LeaveCriticalSection(&g_bridgeCs);
    return fn ? fn(nameUtf8) : 0;
}

int __cdecl MTM_InstallHookByName(const char* targetNameUtf8, void* detour, void** origOut, int priority, const char* modId)
{
    if (origOut) *origOut = NULL;
    if (!targetNameUtf8 || !targetNameUtf8[0] || !detour)
        return MTM_ERR_INVALID_ARG;

    void* addr = MTM_ResolveTarget(targetNameUtf8);
    if (!addr) {
        BootLogFmt("HookService",
            "WARN: MTM_InstallHookByName could not resolve target '%s' for mod '%s'",
            targetNameUtf8, (modId && modId[0]) ? modId : "unknown");
        return MTM_ERR_NOT_FOUND;
    }
    return InstallHookInternal(addr, detour, origOut, priority, modId, targetNameUtf8);
}

int __cdecl MTM_RegisterNativeFn(const char* nsUtf8, const char* fnNameUtf8, MTM_NativeLuaFn cb)
{
    if (!fnNameUtf8 || !fnNameUtf8[0] || !cb)
        return MTM_ERR_INVALID_ARG;
    const char* ns = (nsUtf8 && nsUtf8[0]) ? nsUtf8 : "native";

    EnsureBootCs();
    EnterCriticalSection(&g_bridgeCs);
    if (!g_coreCbs.RegisterNativeFn) TryBindLegacyCoreExportsLocked(NULL);
    MTM_RegisterNativeFnPtr fn = g_coreCbs.RegisterNativeFn;
    LeaveCriticalSection(&g_bridgeCs);

    if (!fn) return MTM_ERR_CORE_NOT_READY;
    return fn(ns, fnNameUtf8, cb);
}

int __cdecl MTM_FireCustomEvent(const char* eventNameUtf8, const char* payloadUtf8)
{
    if (!eventNameUtf8 || !eventNameUtf8[0])
        return MTM_ERR_INVALID_ARG;

    EnsureBootCs();
    EnterCriticalSection(&g_bridgeCs);
    if (!g_coreCbs.FireCustomEvent) TryBindLegacyCoreExportsLocked(NULL);
    MTM_FireCustomEventFn fn = g_coreCbs.FireCustomEvent;
    LeaveCriticalSection(&g_bridgeCs);

    if (!fn) return MTM_ERR_CORE_NOT_READY;
    return fn(eventNameUtf8, payloadUtf8 ? payloadUtf8 : "");
}

int __cdecl MTM_EvalLua(const char* codeUtf8, char* outBuf, int outCap)
{
    if (outBuf && outCap > 0) outBuf[0] = '\0';
    if (!codeUtf8 || !codeUtf8[0])
        return MTM_ERR_INVALID_ARG;

    EnsureBootCs();
    EnterCriticalSection(&g_bridgeCs);
    MTM_EvalLuaFn fn = g_coreCbs.EvalLua;
    LeaveCriticalSection(&g_bridgeCs);

    if (fn) {
        return fn(codeUtf8, outBuf, outCap);
    }

    MTM_UiEvalCallbackFn hudEval = MTM_InternalGetUiEvalCallback();
    if (hudEval) {
        hudEval(codeUtf8);
        return MTM_OK;
    }
    return MTM_ERR_CORE_NOT_READY;
}

void __cdecl MTM_RequestReloadMods(void)
{
    EnsureBootCs();
    EnterCriticalSection(&g_bridgeCs);
    MTM_RequestReloadModsFn fn = g_coreCbs.RequestReloadMods;
    LeaveCriticalSection(&g_bridgeCs);

    if (fn) {
        fn();
        return;
    }
    MTM_UiReloadCallbackFn hudReload = MTM_InternalGetUiReloadCallback();
    if (hudReload) {
        hudReload();
    }
}

/* =========================================================================
 *  ABI v3 Forwarding (MainThreadTick, SubscribeEvent, CoreContext,
 *  MenuAction, DevRpc, CoreService)
 * ========================================================================= */

int __cdecl MTM_EnqueueMainThread(MTM_VoidCallbackFn cb, void* userData)
{
    if (!cb) return MTM_ERR_INVALID_ARG;

    EnsureBootCs();
    EnterCriticalSection(&g_bridgeCs);
    MTM_EnqueueMainThreadFn fn = g_coreCbs.EnqueueMainThread;
    LeaveCriticalSection(&g_bridgeCs);

    if (!fn) return MTM_ERR_CORE_NOT_READY;
    return fn(cb, userData);
}

int __cdecl MTM_RegisterTick(MTM_TickCallbackFn cb, void* userData)
{
    if (!cb) return MTM_ERR_INVALID_ARG;

    EnsureBootCs();
    EnterCriticalSection(&g_bridgeCs);
    MTM_RegisterTickFn fn = g_coreCbs.RegisterTick;
    LeaveCriticalSection(&g_bridgeCs);

    if (!fn) return MTM_ERR_CORE_NOT_READY;
    return fn(cb, userData);
}

int __cdecl MTM_UnregisterTick(int handle)
{
    if (handle <= 0) return MTM_ERR_INVALID_ARG;

    EnsureBootCs();
    EnterCriticalSection(&g_bridgeCs);
    MTM_UnregisterTickFn fn = g_coreCbs.UnregisterTick;
    LeaveCriticalSection(&g_bridgeCs);

    if (!fn) return MTM_ERR_CORE_NOT_READY;
    return fn(handle);
}

int __cdecl MTM_SubscribeEvent(const char* eventNameUtf8, MTM_EventCallbackFn cb, void* userData)
{
    if (!eventNameUtf8 || !eventNameUtf8[0] || !cb)
        return MTM_ERR_INVALID_ARG;

    EnsureBootCs();
    EnterCriticalSection(&g_bridgeCs);
    MTM_SubscribeEventFn fn = g_coreCbs.SubscribeEvent;
    LeaveCriticalSection(&g_bridgeCs);

    if (!fn) return MTM_ERR_CORE_NOT_READY;
    return fn(eventNameUtf8, cb, userData);
}

int __cdecl MTM_UnsubscribeEvent(int handle)
{
    if (handle <= 0) return MTM_ERR_INVALID_ARG;

    EnsureBootCs();
    EnterCriticalSection(&g_bridgeCs);
    MTM_UnsubscribeEventFn fn = g_coreCbs.UnsubscribeEvent;
    LeaveCriticalSection(&g_bridgeCs);

    if (!fn) return MTM_ERR_CORE_NOT_READY;
    return fn(handle);
}

int __cdecl MTM_GetCoreContext(MTM_CoreContext* outCtx)
{
    if (!outCtx) return MTM_ERR_INVALID_ARG;
    if (outCtx->structSize != 0 && (outCtx->structSize < 0 || (size_t)outCtx->structSize < sizeof(MTM_CoreContext)))
        return MTM_ERR_INVALID_ARG;

    EnsureBootCs();
    EnterCriticalSection(&g_bridgeCs);
    MTM_GetCoreContextFn fn = g_coreCbs.GetCoreContext;
    int apiVer = (g_coreCbs.apiVersion > MTM_API_VERSION) ? g_coreCbs.apiVersion : MTM_API_VERSION;
    LeaveCriticalSection(&g_bridgeCs);

    memset(outCtx, 0, sizeof(*outCtx));
    outCtx->structSize = (int)sizeof(MTM_CoreContext);
    outCtx->apiVersion = apiVer;

    if (!fn) return MTM_ERR_CORE_NOT_READY;
    int rc = fn(outCtx);
    if (outCtx->structSize <= 0) outCtx->structSize = (int)sizeof(MTM_CoreContext);
    if (outCtx->apiVersion <= 0) outCtx->apiVersion = apiVer;
    outCtx->activeScene[sizeof(outCtx->activeScene) - 1] = '\0';
    outCtx->activeTurnTaker[sizeof(outCtx->activeTurnTaker) - 1] = '\0';
    return rc;
}

int __cdecl MTM_RegisterMenuAction(const char* idUtf8, const char* labelUtf8, MTM_VoidCallbackFn cb, void* userData)
{
    if (!idUtf8 || !idUtf8[0] || !labelUtf8 || !labelUtf8[0] || !cb)
        return MTM_ERR_INVALID_ARG;

    EnsureBootCs();
    EnterCriticalSection(&g_bridgeCs);
    MTM_RegisterMenuActionFn fn = g_coreCbs.RegisterMenuAction;
    LeaveCriticalSection(&g_bridgeCs);

    if (!fn) return MTM_ERR_CORE_NOT_READY;
    return fn(idUtf8, labelUtf8, cb, userData);
}

int __cdecl MTM_UnregisterMenuAction(const char* idUtf8)
{
    if (!idUtf8 || !idUtf8[0])
        return MTM_ERR_INVALID_ARG;

    EnsureBootCs();
    EnterCriticalSection(&g_bridgeCs);
    MTM_UnregisterMenuActionFn fn = g_coreCbs.UnregisterMenuAction;
    LeaveCriticalSection(&g_bridgeCs);

    if (!fn) return MTM_ERR_CORE_NOT_READY;
    return fn(idUtf8);
}

int __cdecl MTM_RegisterDevRpcHandler(const char* prefixUtf8, MTM_DevRpcHandlerFn cb, void* userData)
{
    if (!prefixUtf8 || !prefixUtf8[0] || !cb)
        return MTM_ERR_INVALID_ARG;

    EnsureBootCs();
    EnterCriticalSection(&g_bridgeCs);
    MTM_RegisterDevRpcHandlerFn fn = g_coreCbs.RegisterDevRpcHandler;
    LeaveCriticalSection(&g_bridgeCs);

    if (!fn) return MTM_ERR_CORE_NOT_READY;
    return fn(prefixUtf8, cb, userData);
}

int __cdecl MTM_UnregisterDevRpcHandler(const char* prefixUtf8)
{
    if (!prefixUtf8 || !prefixUtf8[0])
        return MTM_ERR_INVALID_ARG;

    EnsureBootCs();
    EnterCriticalSection(&g_bridgeCs);
    MTM_UnregisterDevRpcHandlerFn fn = g_coreCbs.UnregisterDevRpcHandler;
    LeaveCriticalSection(&g_bridgeCs);

    if (!fn) return MTM_ERR_CORE_NOT_READY;
    return fn(prefixUtf8);
}

int __cdecl MTM_CallCoreService(const char* serviceUtf8, const void* reqPtr, int reqLen, void* outBuf, int outCap, int* outLen)
{
    if (outLen) *outLen = 0;
    if (outBuf && outCap > 0) ((char*)outBuf)[0] = '\0';
    if (!serviceUtf8 || !serviceUtf8[0])
        return MTM_ERR_INVALID_ARG;
    if (reqLen < 0 || (reqLen > 0 && !reqPtr))
        return MTM_ERR_INVALID_ARG;
    if (outCap < 0 || (outCap > 0 && !outBuf))
        return MTM_ERR_INVALID_ARG;

    EnsureBootCs();
    EnterCriticalSection(&g_bridgeCs);
    MTM_CallCoreServiceFn fn = g_coreCbs.CallCoreService;
    LeaveCriticalSection(&g_bridgeCs);

    if (!fn) return MTM_ERR_CORE_NOT_READY;
    return fn(serviceUtf8, reqPtr, reqLen, outBuf, outCap, outLen);
}

static const MTM_HostApi g_hostApi = {
    (int)sizeof(MTM_HostApi),
    MTM_API_VERSION,
    &MTM_GetApiVersion,
    &MTM_Log,
    &MTM_ResolveTarget,
    &MTM_GetSymbolRva,
    &MTM_InstallHookRaw,
    &MTM_InstallHookByName,
    &MTM_RemoveHookRaw,
    &MTM_GetHookCount,
    &MTM_GetHookInfo,
    &MTM_RegisterNativeFn,
    &MTM_FireCustomEvent,
    &MTM_EvalLua,
    &MTM_RequestReloadMods,
    &MTM_GetTlsRngStream,
    &MTM_UiAppendLog,
    &MTM_GetPluginCount,
    &MTM_EnqueueMainThread,
    &MTM_RegisterTick,
    &MTM_UnregisterTick,
    &MTM_SubscribeEvent,
    &MTM_UnsubscribeEvent,
    &MTM_GetCoreContext,
    &MTM_RegisterMenuAction,
    &MTM_UnregisterMenuAction,
    &MTM_RegisterDevRpcHandler,
    &MTM_UnregisterDevRpcHandler,
    &MTM_CallCoreService
};

const MTM_HostApi* __cdecl MTM_GetHostApi(void)
{
    return &g_hostApi;
}

/* =========================================================================
 *  Native Plugin Loader (`<boot_dir>\plugins\*.dll`)
 * ========================================================================= */

static int HasExactDllExtension(const char* fileName)
{
    if (!fileName) return 0;
    const char* dot = strrchr(fileName, '.');
    return (dot && _stricmp(dot, ".dll") == 0) ? 1 : 0;
}

static int ComparePluginNames(const void* a, const void* b)
{
    const char* sa = *(const char* const*)a;
    const char* sb = *(const char* const*)b;
    return _stricmp(sa, sb);
}

static int CallPluginInitSafe(MTM_PluginInitFn fn, const MTM_HostApi* api, DWORD* outExceptionCode)
{
    if (outExceptionCode) *outExceptionCode = 0;
    __try {
        return fn(api);
    }
    __except (EXCEPTION_EXECUTE_HANDLER) {
        if (outExceptionCode) *outExceptionCode = GetExceptionCode();
        return -999;
    }
}

static void LoadNativePluginsOnce(void)
{
    if (InterlockedCompareExchange(&g_pluginsLoaded, 1, 0) != 0)
        return;

    ResolveBootDir(NULL);
    if (!g_dir[0]) {
        BootLogFmt("PluginLoader", "WARN: Boot directory unresolved; skipping plugin scan");
        return;
    }

    char pluginsDir[MAX_PATH];
    char searchPat[MAX_PATH];
    snprintf(pluginsDir, sizeof(pluginsDir), "%s\\plugins", g_dir);
    snprintf(searchPat, sizeof(searchPat), "%s\\*.dll", pluginsDir);

    WIN32_FIND_DATAA ffd;
    HANDLE hFind = FindFirstFileA(searchPat, &ffd);
    if (hFind == INVALID_HANDLE_VALUE) {
        DWORD err = GetLastError();
        if (err != ERROR_PATH_NOT_FOUND && err != ERROR_FILE_NOT_FOUND) {
            BootLogFmt("PluginLoader", "WARN: FindFirstFileA('%s') failed (err=%lu)", searchPat, err);
        } else {
            BootLogFmt("PluginLoader", "No native plugins found at %s (0 loaded)", pluginsDir);
        }
        return;
    }

    size_t cap = 16;
    size_t count = 0;
    char** names = (char**)malloc(cap * sizeof(char*));
    if (!names) {
        FindClose(hFind);
        return;
    }

    do {
        if (ffd.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY)
            continue;
        if (!HasExactDllExtension(ffd.cFileName))
            continue;

        if (count >= cap) {
            size_t newCap = cap * 2;
            char** grown = (char**)realloc(names, newCap * sizeof(char*));
            if (!grown) break;
            names = grown;
            cap = newCap;
        }
        size_t len = strlen(ffd.cFileName) + 1;
        char* copy = (char*)malloc(len);
        if (copy) {
            memcpy(copy, ffd.cFileName, len);
            names[count++] = copy;
        }
    } while (FindNextFileA(hFind, &ffd));
    FindClose(hFind);

    if (count == 0) {
        free(names);
        BootLogFmt("PluginLoader", "Plugin directory %s is empty (0 loaded)", pluginsDir);
        return;
    }

    qsort(names, count, sizeof(char*), ComparePluginNames);
    BootLogFmt("PluginLoader", "Scanning %llu native plugin(s) in %s...", (unsigned long long)count, pluginsDir);

    int loadedOk = 0;
    for (size_t i = 0; i < count; i++) {
        char fullPath[MAX_PATH];
        snprintf(fullPath, sizeof(fullPath), "%s\\%s", pluginsDir, names[i]);

        HMODULE hPlug = LoadLibraryExA(fullPath, NULL, LOAD_WITH_ALTERED_SEARCH_PATH);
        if (!hPlug) {
            hPlug = LoadLibraryA(fullPath);
        }
        if (!hPlug) {
            BootLogFmt("PluginLoader", "ERROR: LoadLibrary failed for '%s' (err=%lu)", fullPath, GetLastError());
            free(names[i]);
            continue;
        }

        MTM_PluginInitFn initFn = (MTM_PluginInitFn)GetProcAddress(hPlug, "MTM_PluginInit");
        if (initFn) {
            DWORD exc = 0;
            int rc = CallPluginInitSafe(initFn, &g_hostApi, &exc);
            if (exc != 0) {
                BootLogFmt("PluginLoader",
                    "ERROR: Plugin '%s' crashed inside MTM_PluginInit (SEH code=0x%08lX)",
                    names[i], exc);
            } else if (rc != 0) {
                BootLogFmt("PluginLoader",
                    "ERROR: Plugin '%s' MTM_PluginInit returned error %d",
                    names[i], rc);
            } else {
                InterlockedIncrement(&g_pluginCount);
                loadedOk++;
                BootLogFmt("PluginLoader",
                    "Initialized plugin '%s' (MTM_PluginInit=0, module=%p)",
                    names[i], (void*)hPlug);
            }
        } else {
            InterlockedIncrement(&g_pluginCount);
            loadedOk++;
            BootLogFmt("PluginLoader",
                "Loaded plugin '%s' (no MTM_PluginInit export; module=%p)",
                names[i], (void*)hPlug);
        }

        free(names[i]);
    }
    free(names);

    BootLogFmt("PluginLoader",
        "Native plugin load complete: %d/%llu active from %s",
        loadedOk, (unsigned long long)count, pluginsDir);
}

void __cdecl MTM_NotifyCoreReady(void)
{
    EnsureBootCs();
    EnterCriticalSection(&g_bridgeCs);
    TryBindLegacyCoreExportsLocked(NULL);
    LeaveCriticalSection(&g_bridgeCs);

    MTM_OverlayEnsureHookInstalled();
    LoadNativePluginsOnce();
}

int __cdecl MTM_GetPluginCount(void)
{
    return (int)InterlockedCompareExchange(&g_pluginCount, 0, 0);
}

/* =========================================================================
 *  Dual-Boot Loader-Agnostic Initialization (DllMain + MjInit + v1.2 -loaddlls)
 * ========================================================================= */

static DWORD WINAPI InitThread(LPVOID param)
{
    const char* trigger = (const char*)param;
    /* Let Mewjector or v1.2 -loaddlls finish scanning/loading and release loader/CRT
       init state before starting heavy NativeAOT CoreCLR + MinHook initialization. */
    Sleep(250);
    ResolveBootDir(NULL);
    EnsureMewjectorChecked();

    BootLogFmt("ModTheMewBoot",
        "Boot worker starting (entry=%s, mewjector=%s, dir=%s)",
        trigger ? trigger : "unknown",
        g_mjOk ? "yes" : "no (standalone / v1.2 -loaddlls)",
        g_dir);

    /* Preload e_sqlite3.dll relative to ModTheMewBoot.dll's own folder so
       NativeAOT SQLitePCLRaw finds it from any mod path with zero root DLLs. */
    if (!GetModuleHandleA("e_sqlite3.dll")) {
        char sqlPath[MAX_PATH];
        snprintf(sqlPath, sizeof(sqlPath), "%s\\e_sqlite3.dll", g_dir);
        HMODULE hSql = LoadLibraryExA(sqlPath, NULL, LOAD_WITH_ALTERED_SEARCH_PATH);
        if (!hSql) hSql = LoadLibraryA(sqlPath);
        if (hSql) {
            BootLogFmt("ModTheMewBoot", "Preloaded e_sqlite3.dll from %s", sqlPath);
        }
    }

    /* Resolve or load ModTheMew.dll relative to ModTheMewBoot.dll's own folder */
    HMODULE mod = GetModuleHandleA("ModTheMew.dll");
    if (!mod) {
        char corePath[MAX_PATH];
        snprintf(corePath, sizeof(corePath), "%s\\ModTheMew.dll", g_dir);
        mod = LoadLibraryExA(corePath, NULL, LOAD_WITH_ALTERED_SEARCH_PATH);
        if (!mod) mod = LoadLibraryA(corePath);
    }
    if (!mod) {
        BootLogFmt("ModTheMewBoot",
            "FAILED to load ModTheMew.dll from %s (err=%lu)",
            g_dir, GetLastError());
        return 1;
    }

    EnsureBootCs();
    EnterCriticalSection(&g_bridgeCs);
    TryBindLegacyCoreExportsLocked(mod);
    LeaveCriticalSection(&g_bridgeCs);

    typedef void (__cdecl *InitFn)(void);
    InitFn init = (InitFn)GetProcAddress(mod, "ModTheMew_Init");
    if (!init) {
        BootLogFmt("ModTheMewBoot", "ERROR: ModTheMew_Init export not found on ModTheMew.dll");
        return 1;
    }

    init();
    BootLogFmt("ModTheMewBoot", "ModTheMew core initialized (module=%p)", (void*)mod);

    /* Ensure native plugins in <boot_dir>\plugins\*.dll load if core did not
       already invoke MTM_NotifyCoreReady() during ModTheMew_Init(). */
    MTM_NotifyCoreReady();
    return 0;
}

static void StartBootOnce(HINSTANCE hintModule, const char* trigger)
{
    ResolveBootDir(hintModule);

    /* Optional escape hatch for offline unit/ctypes tests loading ModTheMewBoot.dll
       inside python.exe without starting background game-core boot. */
    char skipBuf[16];
    DWORD skipLen = GetEnvironmentVariableA("MODTHEMEW_SKIP_AUTO_BOOT", skipBuf, sizeof(skipBuf));
    if (skipLen > 0 && (skipBuf[0] == '1' || skipBuf[0] == 't' || skipBuf[0] == 'T'))
        return;

    if (InterlockedCompareExchange(&g_bootInitStarted, 1, 0) != 0)
        return;

    HANDLE h = CreateThread(NULL, 0, InitThread, (LPVOID)trigger, 0, NULL);
    if (h) {
        CloseHandle(h);
    } else {
        InterlockedExchange(&g_bootInitStarted, 0);
    }
}

/* Mewjector PR #4 alternative entry point (`void MjInit(void)`) */
void __cdecl MjInit(void)
{
    StartBootOnce(NULL, "MjInit");
}

BOOL WINAPI DllMain(HINSTANCE hinst, DWORD reason, LPVOID reserved)
{
    (void)reserved;
    if (reason == DLL_PROCESS_ATTACH) {
        DisableThreadLibraryCalls(hinst);
        /* Safe across Mewjector v3.5+, Mewjector PR #4, and official v1.2 -loaddlls:
           performs zero LoadLibrary or file I/O under the Windows loader lock. */
        StartBootOnce(hinst, "DllMain");
    }
    return TRUE;
}
