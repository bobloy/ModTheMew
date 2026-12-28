/*
 * modthemew_api.h — Public C99 / C++17 Native Plugin & Host SDK for ModTheMew
 *
 * ModTheMew is an open-source Lua + C-ABI modding host for Mewgenics supporting
 * Mewjector v3.5+ (version.dll), Mewjector MjInit, and official Mewgenics v1.2+
 * native `-loaddll` + `modinfo.gon` startup loading with zero root DLLs.
 *
 * Header-only usage for C / C++17 plugins (no .lib import library required):
 *
 *   #include "modthemew_api.h"
 *
 *   static const char* __cdecl MyAddFn(const char* argUtf8) {
 *       return "42";
 *   }
 *
 *   MTM_PLUGIN_EXPORT int __cdecl MTM_PluginInit(const MTM_HostApi* api) {
 *       if (!api || api->apiVersion < MTM_API_VERSION) return MTM_ERR_INVALID_ARG;
 *       void* addr = MTM_ResolveTarget("BeginTurn");
 *       MTM_RegisterNativeFn("my_mod", "my_add", &MyAddFn);
 *       MTM_FireCustomEvent("my_mod.ready", "{\"ok\":true}");
 *       return MTM_OK;
 *   }
 *
 * Drop compiled plugin DLLs into `<Mewgenics>\mods\plugins\*.dll` (or inside your
 * Mewtator / `-modpaths` mod's `mods\plugins\` directory). ModTheMewBoot.dll loads
 * them in deterministic alphabetical order once ModTheMew core finishes init.
 */

#ifndef MODTHEMEW_API_H
#define MODTHEMEW_API_H

#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#include <windows.h>
#include <stddef.h>
#include <string.h>

#ifdef __cplusplus
extern "C" {
#endif

/* Public C-ABI version exported by ModTheMewBoot.dll */
#define MTM_API_VERSION 2

/* Status & error codes returned by MTM_* functions (0 = success, < 0 = error) */
enum MTM_Status {
    MTM_OK                 =  0,
    MTM_ERR_INVALID_ARG    = -1,
    MTM_ERR_DUPLICATE      = -2,
    MTM_ERR_TABLE_FULL     = -3,
    MTM_ERR_MINHOOK_INIT   = -4,
    MTM_ERR_MINHOOK_CREATE = -5,
    MTM_ERR_MINHOOK_ENABLE = -6,
    MTM_ERR_NOT_FOUND      = -7,
    MTM_ERR_CORE_NOT_READY = -8
};

/* Recommended hook priority bands (lower value = runs earlier in hook chain) */
#define MTM_PRIORITY_FRAMEWORK 5
#define MTM_PRIORITY_CORE      25
#define MTM_PRIORITY_LIBRARY   50
#define MTM_PRIORITY_DEFAULT   100
#define MTM_PRIORITY_OBSERVER  200

/* Highlight styles for MTM_LobbySetBanner(utf8Text, highlightKind) */
#define MTM_LOBBY_BANNER_NONE        0
#define MTM_LOBBY_BANNER_P1_WIN      1
#define MTM_LOBBY_BANNER_P2_WIN      2
#define MTM_LOBBY_BANNER_MATCH_ALERT 3

#if defined(_MSC_VER)
#define MTM_INLINE static __inline
#else
#define MTM_INLINE static inline
#endif

#define MTM_PLUGIN_EXPORT __declspec(dllexport)

/* =========================================================================
 *  Callback function pointer typedefs
 * ========================================================================= */

/* Native function exposed to Lua as `mew.<ns>.<fnName>(argUtf8) -> resultUtf8`.
 * ModTheMew copies the returned UTF-8 C string immediately upon return. */
typedef const char* (__cdecl *MTM_NativeLuaFn)(const char* argUtf8);

/* Core callbacks registered by ModTheMew.dll via MTM_RegisterCoreBridge() */
typedef void* (__cdecl *MTM_ResolveTargetFn)(const char* nameUtf8);
typedef int   (__cdecl *MTM_GetSymbolRvaFn)(const char* nameUtf8);
typedef int   (__cdecl *MTM_RegisterNativeFnPtr)(const char* nsUtf8, const char* fnNameUtf8, MTM_NativeLuaFn cb);
typedef int   (__cdecl *MTM_FireCustomEventFn)(const char* eventNameUtf8, const char* payloadUtf8);
typedef int   (__cdecl *MTM_EvalLuaFn)(const char* codeUtf8, char* outBuf, int outCap);
typedef void  (__cdecl *MTM_RequestReloadModsFn)(void);

/* Win32 HUD, VS Lobby & native error capture callbacks */
typedef void  (__cdecl *MTM_UiEvalCallbackFn)(const char* utf8Code);
typedef void  (__cdecl *MTM_UiReloadCallbackFn)(void);
typedef void  (__cdecl *MTM_ErrorCallbackFn)(const char* kind, const char* title, const char* text);
typedef void  (__cdecl *MTM_LobbyLaunchCallbackFn)(const char* jsonUtf8);
typedef void  (__cdecl *MTM_LobbyActionCallbackFn)(const char* actionUtf8);
typedef void  (__cdecl *MTM_LobbyRefreshCallbackFn)(void);

/* =========================================================================
 *  Inspection, Core Bridge, and Host API structs
 * ========================================================================= */

typedef struct MTM_HookInfo {
    void* target;
    void* detour;
    void* trampoline;
    int   priority;
    char  modId[64];
    char  targetName[64];
} MTM_HookInfo;

typedef struct MTM_CoreCallbacks {
    int                     structSize;        /* sizeof(MTM_CoreCallbacks) */
    int                     apiVersion;        /* MTM_API_VERSION (2) */
    MTM_ResolveTargetFn     ResolveTarget;     /* GameResolver target name -> absolute addr (NULL if unresolved) */
    MTM_GetSymbolRvaFn      GetSymbolRva;      /* GameResolver target name -> RVA (0 if unresolved) */
    MTM_RegisterNativeFnPtr RegisterNativeFn;  /* Binds mew.<ns>.<fnName>(str) -> str across Lua hot-reloads */
    MTM_FireCustomEventFn   FireCustomEvent;   /* Dispatches EventBus event; returns 1 if not canceled */
    MTM_EvalLuaFn           EvalLua;           /* Evaluates UTF-8 Lua snippet; writes UTF-8 result to outBuf */
    MTM_RequestReloadModsFn RequestReloadMods; /* Schedules ModRegistry.ReloadAll() on game main thread */
} MTM_CoreCallbacks;

typedef struct MTM_HostApi {
    int   structSize;     /* sizeof(MTM_HostApi) */
    int   apiVersion;     /* MTM_API_VERSION (2) */

    /* Version & diagnostics */
    int   (__cdecl *GetApiVersion)(void);
    void  (__cdecl *Log)(const char* modId, const char* messageUtf8);

    /* Self-healing symbol resolution & RIP-safe priority-chained MinHook service */
    void* (__cdecl *ResolveTarget)(const char* nameUtf8);
    int   (__cdecl *GetSymbolRva)(const char* nameUtf8);
    int   (__cdecl *InstallHookRaw)(void* target, void* detour, void** origOut, int priority, const char* modId);
    int   (__cdecl *InstallHookByName)(const char* targetNameUtf8, void* detour, void** origOut, int priority, const char* modId);
    int   (__cdecl *RemoveHookRaw)(void* target);
    int   (__cdecl *GetHookCount)(void);
    int   (__cdecl *GetHookInfo)(int index, MTM_HookInfo* outInfo);

    /* Lua & EventBus bridge (forwarded to ModTheMew.dll) */
    int   (__cdecl *RegisterNativeFn)(const char* nsUtf8, const char* fnNameUtf8, MTM_NativeLuaFn cb);
    int   (__cdecl *FireCustomEvent)(const char* eventNameUtf8, const char* payloadUtf8);
    int   (__cdecl *EvalLua)(const char* codeUtf8, char* outBuf, int outCap);
    void  (__cdecl *RequestReloadMods)(void);

    /* Engine RNG, HUD & plugin introspection */
    void* (__cdecl *GetTlsRngStream)(void);
    void  (__cdecl *UiAppendLog)(const char* utf8Line);
    int   (__cdecl *GetPluginCount)(void);
} MTM_HostApi;

/* Optional entry point exported by `<boot_dir>\plugins\*.dll`:
 *   MTM_PLUGIN_EXPORT int __cdecl MTM_PluginInit(const MTM_HostApi* api);
 * Return MTM_OK (0) on success, or non-zero on initialization failure. */
typedef int (__cdecl *MTM_PluginInitFn)(const MTM_HostApi* api);

/* =========================================================================
 *  ModTheMewBoot.dll Exports (Host Build vs Header-Only Plugin Wrappers)
 * ========================================================================= */

#if defined(MTM_BOOT_BUILD) || defined(MTM_IMPORT_LIB)

/* Loader entry points & core lifecycle */
void               __cdecl MjInit(void);
void               __cdecl MTM_NotifyCoreReady(void);
int                __cdecl MTM_GetPluginCount(void);
int                __cdecl MTM_GetApiVersion(void);
const MTM_HostApi* __cdecl MTM_GetHostApi(void);
void               __cdecl MTM_Log(const char* modId, const char* messageUtf8);
int                __cdecl MTM_RegisterCoreBridge(const MTM_CoreCallbacks* cbs);

/* Shared RIP-safe hook-chaining & symbol resolution */
void*              __cdecl MTM_ResolveTarget(const char* nameUtf8);
int                __cdecl MTM_GetSymbolRva(const char* nameUtf8);
int                __cdecl MTM_InstallHookRaw(void* target, void* detour, void** origOut, int priority, const char* modId);
int                __cdecl MTM_InstallHookByName(const char* targetNameUtf8, void* detour, void** origOut, int priority, const char* modId);
int                __cdecl MTM_RemoveHookRaw(void* target);
int                __cdecl MTM_GetHookCount(void);
int                __cdecl MTM_GetHookInfo(int index, MTM_HookInfo* outInfo);

/* Lua & EventBus forwarding */
int                __cdecl MTM_RegisterNativeFn(const char* nsUtf8, const char* fnNameUtf8, MTM_NativeLuaFn cb);
int                __cdecl MTM_FireCustomEvent(const char* eventNameUtf8, const char* payloadUtf8);
int                __cdecl MTM_EvalLua(const char* codeUtf8, char* outBuf, int outCap);
void               __cdecl MTM_RequestReloadMods(void);

/* TLS+0x178 xoshiro256 simulation RNG */
void*              __cdecl MTM_GetTlsRngStream(void);

/* Win32 Status & Lua Console HUD (F8) + Pop-Out Multi-Line Script Editor */
int                __cdecl MTM_UiStart(void);
void               __cdecl MTM_UiStop(void);
void               __cdecl MTM_UiSetStatus(const char* utf8Text);
void               __cdecl MTM_UiAppendLog(const char* utf8Line);
void               __cdecl MTM_UiSetVisible(int visible);
void               __cdecl MTM_UiToggle(void);
int                __cdecl MTM_UiIsVisible(void);
void               __cdecl MTM_UiSetEvalCallback(MTM_UiEvalCallbackFn cb);
void               __cdecl MTM_UiSetReloadCallback(MTM_UiReloadCallbackFn cb);
void               __cdecl MTM_UiSetErrorCount(int count);
void               __cdecl MTM_UiScriptToggle(void);
void               __cdecl MTM_UiScriptSetVisible(int visible);

/* Native error dialog & VEH crash capture */
int                __cdecl MTM_InstallErrorCapture(MTM_ErrorCallbackFn cb);
void               __cdecl MTM_SetAutoDismissDialogs(int enabled);
int                __cdecl MTM_GetErrorCount(void);
int                __cdecl MTM_GetLastErrorText(char* outBuf, int cap);
int                __cdecl MTM_RequestGameQuit(void);

/* Win32 Retired-Cat VS Draft & Match Lobby (F9) */
int                __cdecl MTM_LobbyStart(void);
void               __cdecl MTM_LobbyStop(void);
void               __cdecl MTM_LobbyToggle(void);
void               __cdecl MTM_LobbySetVisible(int visible);
int                __cdecl MTM_LobbyIsVisible(void);
void               __cdecl MTM_LobbyClearRoster(void);
void               __cdecl MTM_LobbyAddCat(unsigned long long saveId, const char* label);
void               __cdecl MTM_LobbySetStatus(const char* utf8Status);
void               __cdecl MTM_LobbySetBanner(const char* utf8Text, int highlightKind);
void               __cdecl MTM_LobbySetRoomCode(const char* utf8Code);
void               __cdecl MTM_LobbySetLaunchCallback(MTM_LobbyLaunchCallbackFn cb);
void               __cdecl MTM_LobbySetActionCallback(MTM_LobbyActionCallbackFn cb);
void               __cdecl MTM_LobbySetRefreshCallback(MTM_LobbyRefreshCallbackFn cb);

#else /* Header-only plugin consumer (resolves dynamically from ModTheMewBoot.dll) */

MTM_INLINE int MTM_ResolveHostApi(MTM_HostApi* outApi)
{
    HMODULE hBoot;
    if (!outApi) return 0;
    memset(outApi, 0, sizeof(*outApi));

    hBoot = GetModuleHandleA("ModTheMewBoot.dll");
    if (!hBoot) return 0;

    outApi->structSize        = (int)sizeof(MTM_HostApi);
    outApi->GetApiVersion     = (int   (__cdecl *)(void))GetProcAddress(hBoot, "MTM_GetApiVersion");
    outApi->Log               = (void  (__cdecl *)(const char*, const char*))GetProcAddress(hBoot, "MTM_Log");
    outApi->ResolveTarget     = (void* (__cdecl *)(const char*))GetProcAddress(hBoot, "MTM_ResolveTarget");
    outApi->GetSymbolRva      = (int   (__cdecl *)(const char*))GetProcAddress(hBoot, "MTM_GetSymbolRva");
    outApi->InstallHookRaw    = (int   (__cdecl *)(void*, void*, void**, int, const char*))GetProcAddress(hBoot, "MTM_InstallHookRaw");
    outApi->InstallHookByName = (int   (__cdecl *)(const char*, void*, void**, int, const char*))GetProcAddress(hBoot, "MTM_InstallHookByName");
    outApi->RemoveHookRaw     = (int   (__cdecl *)(void*))GetProcAddress(hBoot, "MTM_RemoveHookRaw");
    outApi->GetHookCount      = (int   (__cdecl *)(void))GetProcAddress(hBoot, "MTM_GetHookCount");
    outApi->GetHookInfo       = (int   (__cdecl *)(int, MTM_HookInfo*))GetProcAddress(hBoot, "MTM_GetHookInfo");
    outApi->RegisterNativeFn  = (int   (__cdecl *)(const char*, const char*, MTM_NativeLuaFn))GetProcAddress(hBoot, "MTM_RegisterNativeFn");
    outApi->FireCustomEvent   = (int   (__cdecl *)(const char*, const char*))GetProcAddress(hBoot, "MTM_FireCustomEvent");
    outApi->EvalLua           = (int   (__cdecl *)(const char*, char*, int))GetProcAddress(hBoot, "MTM_EvalLua");
    outApi->RequestReloadMods = (void  (__cdecl *)(void))GetProcAddress(hBoot, "MTM_RequestReloadMods");
    outApi->GetTlsRngStream   = (void* (__cdecl *)(void))GetProcAddress(hBoot, "MTM_GetTlsRngStream");
    outApi->UiAppendLog       = (void  (__cdecl *)(const char*))GetProcAddress(hBoot, "MTM_UiAppendLog");
    outApi->GetPluginCount    = (int   (__cdecl *)(void))GetProcAddress(hBoot, "MTM_GetPluginCount");

    if (!outApi->GetApiVersion || !outApi->InstallHookRaw || !outApi->ResolveTarget)
        return 0;

    outApi->apiVersion = outApi->GetApiVersion();
    return outApi->apiVersion >= MTM_API_VERSION ? 1 : 0;
}

MTM_INLINE const MTM_HostApi* MTM_LoadHostApi(void)
{
    typedef const MTM_HostApi* (__cdecl *GetHostApiFn)(void);
    static MTM_HostApi s_fallbackApi;
    static int         s_resolved = 0;

    HMODULE hBoot = GetModuleHandleA("ModTheMewBoot.dll");
    if (!hBoot) return NULL;

    GetHostApiFn getter = (GetHostApiFn)GetProcAddress(hBoot, "MTM_GetHostApi");
    if (getter) {
        const MTM_HostApi* api = getter();
        if (api && api->apiVersion >= MTM_API_VERSION)
            return api;
    }

    if (!s_resolved) {
        if (MTM_ResolveHostApi(&s_fallbackApi))
            s_resolved = 1;
    }
    return s_resolved ? &s_fallbackApi : NULL;
}

MTM_INLINE int MTM_GetApiVersion(void)
{
    const MTM_HostApi* api = MTM_LoadHostApi();
    return (api && api->GetApiVersion) ? api->GetApiVersion() : 0;
}

MTM_INLINE void MTM_Log(const char* modId, const char* messageUtf8)
{
    const MTM_HostApi* api = MTM_LoadHostApi();
    if (api && api->Log) api->Log(modId, messageUtf8);
}

MTM_INLINE void* MTM_ResolveTarget(const char* nameUtf8)
{
    const MTM_HostApi* api = MTM_LoadHostApi();
    return (api && api->ResolveTarget) ? api->ResolveTarget(nameUtf8) : NULL;
}

MTM_INLINE int MTM_GetSymbolRva(const char* nameUtf8)
{
    const MTM_HostApi* api = MTM_LoadHostApi();
    return (api && api->GetSymbolRva) ? api->GetSymbolRva(nameUtf8) : 0;
}

MTM_INLINE int MTM_InstallHookRaw(void* target, void* detour, void** origOut, int priority, const char* modId)
{
    const MTM_HostApi* api = MTM_LoadHostApi();
    if (!api || !api->InstallHookRaw) return MTM_ERR_CORE_NOT_READY;
    return api->InstallHookRaw(target, detour, origOut, priority, modId);
}

MTM_INLINE int MTM_InstallHookByName(const char* targetNameUtf8, void* detour, void** origOut, int priority, const char* modId)
{
    const MTM_HostApi* api = MTM_LoadHostApi();
    if (!api || !api->InstallHookByName) return MTM_ERR_CORE_NOT_READY;
    return api->InstallHookByName(targetNameUtf8, detour, origOut, priority, modId);
}

MTM_INLINE int MTM_RemoveHookRaw(void* target)
{
    const MTM_HostApi* api = MTM_LoadHostApi();
    if (!api || !api->RemoveHookRaw) return MTM_ERR_CORE_NOT_READY;
    return api->RemoveHookRaw(target);
}

MTM_INLINE int MTM_GetHookCount(void)
{
    const MTM_HostApi* api = MTM_LoadHostApi();
    return (api && api->GetHookCount) ? api->GetHookCount() : 0;
}

MTM_INLINE int MTM_GetHookInfo(int index, MTM_HookInfo* outInfo)
{
    const MTM_HostApi* api = MTM_LoadHostApi();
    return (api && api->GetHookInfo) ? api->GetHookInfo(index, outInfo) : 0;
}

MTM_INLINE int MTM_RegisterNativeFn(const char* nsUtf8, const char* fnNameUtf8, MTM_NativeLuaFn cb)
{
    const MTM_HostApi* api = MTM_LoadHostApi();
    if (!api || !api->RegisterNativeFn) return MTM_ERR_CORE_NOT_READY;
    return api->RegisterNativeFn(nsUtf8, fnNameUtf8, cb);
}

MTM_INLINE int MTM_FireCustomEvent(const char* eventNameUtf8, const char* payloadUtf8)
{
    const MTM_HostApi* api = MTM_LoadHostApi();
    if (!api || !api->FireCustomEvent) return MTM_ERR_CORE_NOT_READY;
    return api->FireCustomEvent(eventNameUtf8, payloadUtf8);
}

MTM_INLINE int MTM_EvalLua(const char* codeUtf8, char* outBuf, int outCap)
{
    const MTM_HostApi* api = MTM_LoadHostApi();
    if (!api || !api->EvalLua) return MTM_ERR_CORE_NOT_READY;
    return api->EvalLua(codeUtf8, outBuf, outCap);
}

MTM_INLINE void MTM_RequestReloadMods(void)
{
    const MTM_HostApi* api = MTM_LoadHostApi();
    if (api && api->RequestReloadMods) api->RequestReloadMods();
}

MTM_INLINE void* MTM_GetTlsRngStream(void)
{
    const MTM_HostApi* api = MTM_LoadHostApi();
    return (api && api->GetTlsRngStream) ? api->GetTlsRngStream() : NULL;
}

MTM_INLINE int MTM_GetPluginCount(void)
{
    const MTM_HostApi* api = MTM_LoadHostApi();
    return (api && api->GetPluginCount) ? api->GetPluginCount() : 0;
}

MTM_INLINE void MTM_LobbyToggle(void)
{
    typedef void (__cdecl *Fn)(void);
    HMODULE hBoot = GetModuleHandleA("ModTheMewBoot.dll");
    if (!hBoot) return;
    Fn fn = (Fn)GetProcAddress(hBoot, "MTM_LobbyToggle");
    if (fn) fn();
}

MTM_INLINE void MTM_LobbySetStatus(const char* utf8Status)
{
    typedef void (__cdecl *Fn)(const char*);
    HMODULE hBoot = GetModuleHandleA("ModTheMewBoot.dll");
    if (!hBoot) return;
    Fn fn = (Fn)GetProcAddress(hBoot, "MTM_LobbySetStatus");
    if (fn) fn(utf8Status);
}

MTM_INLINE void MTM_UiScriptToggle(void)
{
    typedef void (__cdecl *Fn)(void);
    HMODULE hBoot = GetModuleHandleA("ModTheMewBoot.dll");
    if (!hBoot) return;
    Fn fn = (Fn)GetProcAddress(hBoot, "MTM_UiScriptToggle");
    if (fn) fn();
}

MTM_INLINE void MTM_UiScriptSetVisible(int visible)
{
    typedef void (__cdecl *Fn)(int);
    HMODULE hBoot = GetModuleHandleA("ModTheMewBoot.dll");
    if (!hBoot) return;
    Fn fn = (Fn)GetProcAddress(hBoot, "MTM_UiScriptSetVisible");
    if (fn) fn(visible);
}

MTM_INLINE void MTM_LobbySetBanner(const char* utf8Text, int highlightKind)
{
    typedef void (__cdecl *Fn)(const char*, int);
    HMODULE hBoot = GetModuleHandleA("ModTheMewBoot.dll");
    if (!hBoot) return;
    Fn fn = (Fn)GetProcAddress(hBoot, "MTM_LobbySetBanner");
    if (fn) fn(utf8Text, highlightKind);
}

MTM_INLINE void MTM_LobbySetRoomCode(const char* utf8Code)
{
    typedef void (__cdecl *Fn)(const char*);
    HMODULE hBoot = GetModuleHandleA("ModTheMewBoot.dll");
    if (!hBoot) return;
    Fn fn = (Fn)GetProcAddress(hBoot, "MTM_LobbySetRoomCode");
    if (fn) fn(utf8Code);
}

#endif /* defined(MTM_BOOT_BUILD) || defined(MTM_IMPORT_LIB) */

#ifdef __cplusplus
} /* extern "C" */
#endif

#endif /* MODTHEMEW_API_H */
