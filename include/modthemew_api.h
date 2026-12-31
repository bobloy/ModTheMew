/*
 * modthemew_api.h — Public C99 / C++17 Native Plugin & Host SDK for ModTheMew
 *
 * ModTheMew is an open-source Lua + C-ABI modding host for Mewgenics supporting
 * Mewjector v3.5+ (version.dll), Mewjector MjInit, and official Mewgenics v1.2+
 * native `-loaddlls` + `modinfo.gon` startup loading with zero root DLLs.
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
#define MTM_API_VERSION 3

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

/* Accent styles for retained overlay panels (accentKind in specJsonUtf8) */
#define MTM_OVERLAY_ACCENT_NONE      0
#define MTM_OVERLAY_ACCENT_GOLD      1
#define MTM_OVERLAY_ACCENT_CRIMSON   2
#define MTM_OVERLAY_ACCENT_BLUE      3

/* Toast notification kinds for MTM_OverlayShowToast(utf8Text, durationMs, kind) */
#define MTM_TOAST_INFO               0
#define MTM_TOAST_ERROR              1
#define MTM_TOAST_SUCCESS            2
#define MTM_TOAST_ACCENT             3

/* Event kinds delivered to MTM_SwfTextInputCallbackFn during native SWF text capture */
#define MTM_SWF_TEXT_CHAR            1
#define MTM_SWF_TEXT_BACKSPACE       2
#define MTM_SWF_TEXT_DELETE          3
#define MTM_SWF_TEXT_SUBMIT          4
#define MTM_SWF_TEXT_ESCAPE          5
#define MTM_SWF_TEXT_PASTE           6
#define MTM_SWF_TEXT_COPY            7
#define MTM_SWF_TEXT_SELECT_ALL      8
#define MTM_SWF_TEXT_BLUR            9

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

/* ABI v3 plugin callbacks (main-thread scheduling, tick, EventBus & DevRpc) */
typedef void  (__cdecl *MTM_VoidCallbackFn)(void* userData);
typedef void  (__cdecl *MTM_TickCallbackFn)(double deltaSec, void* userData);
/* Returns 1 to allow event propagation, 0 to cancel cancelable events. */
typedef int   (__cdecl *MTM_EventCallbackFn)(const char* eventNameUtf8, const char* payloadUtf8, void* userData);
/* Returns >= 0 if handled (response written to outBuf), < 0 if unhandled or error. */
typedef int   (__cdecl *MTM_DevRpcHandlerFn)(const char* cmdUtf8, const char* argUtf8, char* outBuf, int outCap, void* userData);

struct MTM_CoreContext;

/* Core callbacks registered by ModTheMew.dll via MTM_RegisterCoreBridge() */
typedef void* (__cdecl *MTM_ResolveTargetFn)(const char* nameUtf8);
typedef int   (__cdecl *MTM_GetSymbolRvaFn)(const char* nameUtf8);
typedef int   (__cdecl *MTM_RegisterNativeFnPtr)(const char* nsUtf8, const char* fnNameUtf8, MTM_NativeLuaFn cb);
typedef int   (__cdecl *MTM_FireCustomEventFn)(const char* eventNameUtf8, const char* payloadUtf8);
typedef int   (__cdecl *MTM_EvalLuaFn)(const char* codeUtf8, char* outBuf, int outCap);
typedef void  (__cdecl *MTM_RequestReloadModsFn)(void);
typedef int   (__cdecl *MTM_EnqueueMainThreadFn)(MTM_VoidCallbackFn cb, void* userData);
typedef int   (__cdecl *MTM_RegisterTickFn)(MTM_TickCallbackFn cb, void* userData);
typedef int   (__cdecl *MTM_UnregisterTickFn)(int handle);
typedef int   (__cdecl *MTM_SubscribeEventFn)(const char* eventNameUtf8, MTM_EventCallbackFn cb, void* userData);
typedef int   (__cdecl *MTM_UnsubscribeEventFn)(int handle);
typedef int   (__cdecl *MTM_GetCoreContextFn)(struct MTM_CoreContext* outCtx);
typedef int   (__cdecl *MTM_RegisterMenuActionFn)(const char* idUtf8, const char* labelUtf8, MTM_VoidCallbackFn cb, void* userData);
typedef int   (__cdecl *MTM_UnregisterMenuActionFn)(const char* idUtf8);
typedef int   (__cdecl *MTM_RegisterDevRpcHandlerFn)(const char* prefixUtf8, MTM_DevRpcHandlerFn cb, void* userData);
typedef int   (__cdecl *MTM_UnregisterDevRpcHandlerFn)(const char* prefixUtf8);
typedef int   (__cdecl *MTM_CallCoreServiceFn)(const char* serviceUtf8, const void* reqPtr, int reqLen, void* outBuf, int outCap, int* outLen);

/* In-game HUD, VS Lobby, retained overlay panel & native error capture callbacks */
typedef void  (__cdecl *MTM_UiEvalCallbackFn)(const char* utf8Code);
typedef void  (__cdecl *MTM_UiReloadCallbackFn)(void);
typedef void  (__cdecl *MTM_ErrorCallbackFn)(const char* kind, const char* title, const char* text);
typedef void  (__cdecl *MTM_LobbyLaunchCallbackFn)(const char* jsonUtf8);
typedef void  (__cdecl *MTM_LobbyActionCallbackFn)(const char* actionUtf8);
typedef void  (__cdecl *MTM_LobbyRefreshCallbackFn)(void);
/* Invoked when a retained overlay widget fires (button click, text submit/change,
 * combo/list/checkbox change, or panel close "__close__").
 * payloadJsonUtf8 carries current form values (e.g. {"roomCode":"HYA7","arena":"four_pillars"}). */
typedef void  (__cdecl *MTM_OverlayActionCallbackFn)(
    const char* panelIdUtf8,
    const char* widgetIdUtf8,
    const char* payloadJsonUtf8,
    void*       userData);
/* Invoked when a native YesNoPrompt modal finishes (confirmed = 1 for Yes/Accept, 0 for No/Cancel). */
typedef void  (__cdecl *MTM_SwfConfirmCallbackFn)(int confirmed, void* userData);
/* Invoked by WndProc when native SWF text input capture is active on the focused game window. */
typedef void  (__cdecl *MTM_SwfTextInputCallbackFn)(int kind, const char* utf8Text, void* userData);

/* Internal core-to-boot bridge registered by ModTheMew.dll via MTM_SwfRegisterBridge(). */
typedef struct MTM_SwfBridge {
    int  structSize;
    int  (__cdecl *IsAvailable)(void);
    int  (__cdecl *UpsertPanel)(const char* panelIdUtf8, const char* specJsonUtf8);
    int  (__cdecl *SetPanelVisible)(const char* panelIdUtf8, int visible);
    int  (__cdecl *IsPanelVisible)(const char* panelIdUtf8);
    int  (__cdecl *RemovePanel)(const char* panelIdUtf8);
    int  (__cdecl *SetActionCallback)(const char* panelIdUtf8, MTM_OverlayActionCallbackFn cb, void* userData);
    int  (__cdecl *ShowToast)(const char* utf8Text, int durationMs, int kind);
    int  (__cdecl *LoadSwf)(const char* pathUtf8);
    int  (__cdecl *ShowConfirm)(
        const char*              promptUtf8,
        const char*              yesLabelUtf8,
        const char*              noLabelUtf8,
        MTM_SwfConfirmCallbackFn cb,
        void*                    userData);
} MTM_SwfBridge;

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

typedef struct MTM_CoreContext {
    int   structSize;          /* sizeof(MTM_CoreContext) */
    int   apiVersion;          /* MTM_API_VERSION (3) */
    void* gameBase;            /* Mewgenics.exe base address */
    int   gameSize;            /* Mewgenics.exe SizeOfImage in bytes */
    int   hasMainThreadTick;   /* Non-zero once game main-thread tick hook is active */
    void* directorPtr;         /* Cached MewDirector pointer (NULL if unavailable) */
    void* housePtr;            /* Cached House pointer (NULL if unavailable) */
    char  activeScene[64];     /* Active scene name (NUL-terminated UTF-8) */
    char  activeTurnTaker[64]; /* Active turn-taker name (NUL-terminated UTF-8) */
} MTM_CoreContext;

typedef struct MTM_CoreCallbacks {
    int                           structSize;              /* sizeof(MTM_CoreCallbacks) */
    int                           apiVersion;              /* MTM_API_VERSION (3) */
    /* ABI v2 callbacks (prefix preserved for binary compatibility) */
    MTM_ResolveTargetFn           ResolveTarget;           /* GameResolver target name -> absolute addr (NULL if unresolved) */
    MTM_GetSymbolRvaFn            GetSymbolRva;            /* GameResolver target name -> RVA (0 if unresolved) */
    MTM_RegisterNativeFnPtr       RegisterNativeFn;        /* Binds mew.<ns>.<fnName>(str) -> str across Lua hot-reloads */
    MTM_FireCustomEventFn         FireCustomEvent;         /* Dispatches EventBus event; returns 1 if not canceled */
    MTM_EvalLuaFn                 EvalLua;                 /* Evaluates UTF-8 Lua snippet; writes UTF-8 result to outBuf */
    MTM_RequestReloadModsFn       RequestReloadMods;       /* Schedules ModRegistry.ReloadAll() on game main thread */
    /* ABI v3 callbacks */
    MTM_EnqueueMainThreadFn       EnqueueMainThread;       /* Enqueues one-shot callback on game main thread */
    MTM_RegisterTickFn            RegisterTick;            /* Registers recurring main-thread tick callback; returns handle > 0 */
    MTM_UnregisterTickFn          UnregisterTick;          /* Unregisters main-thread tick callback by handle */
    MTM_SubscribeEventFn          SubscribeEvent;          /* Subscribes native callback to EventBus (exact or "*"); returns handle > 0 */
    MTM_UnsubscribeEventFn        UnsubscribeEvent;        /* Unsubscribes EventBus callback by handle */
    MTM_GetCoreContextFn          GetCoreContext;          /* Populates MTM_CoreContext snapshot */
    MTM_RegisterMenuActionFn      RegisterMenuAction;      /* Registers custom pause/in-game menu action by id */
    MTM_UnregisterMenuActionFn    UnregisterMenuAction;    /* Unregisters custom menu action by id */
    MTM_RegisterDevRpcHandlerFn   RegisterDevRpcHandler;   /* Registers DevRpc command prefix handler */
    MTM_UnregisterDevRpcHandlerFn UnregisterDevRpcHandler; /* Unregisters DevRpc command prefix handler */
    MTM_CallCoreServiceFn         CallCoreService;         /* Invokes named core service op with request/response buffers */
} MTM_CoreCallbacks;

typedef struct MTM_HostApi {
    int   structSize;     /* sizeof(MTM_HostApi) */
    int   apiVersion;     /* MTM_API_VERSION (3) */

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

    /* ABI v3 extensions: main-thread tick, EventBus subscribe, core context, menu actions, DevRpc & core services */
    int   (__cdecl *EnqueueMainThread)(MTM_VoidCallbackFn cb, void* userData);
    int   (__cdecl *RegisterTick)(MTM_TickCallbackFn cb, void* userData);
    int   (__cdecl *UnregisterTick)(int handle);
    int   (__cdecl *SubscribeEvent)(const char* eventNameUtf8, MTM_EventCallbackFn cb, void* userData);
    int   (__cdecl *UnsubscribeEvent)(int handle);
    int   (__cdecl *GetCoreContext)(MTM_CoreContext* outCtx);
    int   (__cdecl *RegisterMenuAction)(const char* idUtf8, const char* labelUtf8, MTM_VoidCallbackFn cb, void* userData);
    int   (__cdecl *UnregisterMenuAction)(const char* idUtf8);
    int   (__cdecl *RegisterDevRpcHandler)(const char* prefixUtf8, MTM_DevRpcHandlerFn cb, void* userData);
    int   (__cdecl *UnregisterDevRpcHandler)(const char* prefixUtf8);
    int   (__cdecl *CallCoreService)(const char* serviceUtf8, const void* reqPtr, int reqLen, void* outBuf, int outCap, int* outLen);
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

/* ABI v3: main-thread tick, EventBus subscribe, core context, menu actions, DevRpc & core services */
int                __cdecl MTM_EnqueueMainThread(MTM_VoidCallbackFn cb, void* userData);
int                __cdecl MTM_RegisterTick(MTM_TickCallbackFn cb, void* userData);
int                __cdecl MTM_UnregisterTick(int handle);
int                __cdecl MTM_SubscribeEvent(const char* eventNameUtf8, MTM_EventCallbackFn cb, void* userData);
int                __cdecl MTM_UnsubscribeEvent(int handle);
int                __cdecl MTM_GetCoreContext(MTM_CoreContext* outCtx);
int                __cdecl MTM_RegisterMenuAction(const char* idUtf8, const char* labelUtf8, MTM_VoidCallbackFn cb, void* userData);
int                __cdecl MTM_UnregisterMenuAction(const char* idUtf8);
int                __cdecl MTM_RegisterDevRpcHandler(const char* prefixUtf8, MTM_DevRpcHandlerFn cb, void* userData);
int                __cdecl MTM_UnregisterDevRpcHandler(const char* prefixUtf8);
int                __cdecl MTM_CallCoreService(const char* serviceUtf8, const void* reqPtr, int reqLen, void* outBuf, int outCap, int* outLen);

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

/* In-game Dear ImGui Retired-Cat VS Draft & Match Lobby (F9) */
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

/* In-game OpenGL Dear ImGui Overlay: retained JSON panels & click-through toasts.
 * Query exports (IsAvailable, IsPanelVisible) return 1 (true) or 0 (false).
 * Mutator exports return MTM_OK (0) on success or negative MTM_ERR_* on error. */
int                __cdecl MTM_OverlayIsAvailable(void);
int                __cdecl MTM_OverlayUpsertPanel(const char* panelIdUtf8, const char* specJsonUtf8);
int                __cdecl MTM_OverlaySetPanelVisible(const char* panelIdUtf8, int visible);
int                __cdecl MTM_OverlayIsPanelVisible(const char* panelIdUtf8);
int                __cdecl MTM_OverlayRemovePanel(const char* panelIdUtf8);
int                __cdecl MTM_OverlaySetActionCallback(const char* panelIdUtf8, MTM_OverlayActionCallbackFn cb, void* userData);
int                __cdecl MTM_OverlayShowToast(const char* utf8Text, int durationMs, int kind);

/* Native Flash/SWF Player UI Engine (Scene + RenderCore + DynamicTextBox + SWF Buttons + YesNoPrompt).
 * Player-facing panels ("renderer":"swf" or default), toasts, and the F9 Lobby route through the native
 * SWF engine whenever MTM_SwfIsAvailable() returns 1, keeping Dear ImGui for F8 developer tools. */
int                __cdecl MTM_SwfIsAvailable(void);
int                __cdecl MTM_SwfLoadSwf(const char* pathUtf8);
int                __cdecl MTM_SwfShowConfirm(
    const char*              promptUtf8,
    const char*              yesLabelUtf8,
    const char*              noLabelUtf8,
    MTM_SwfConfirmCallbackFn cb,
    void*                    userData);
int                __cdecl MTM_SwfRegisterBridge(const MTM_SwfBridge* bridge);
int                __cdecl MTM_SwfSetTextCapture(int active, MTM_SwfTextInputCallbackFn cb, void* userData);
int                __cdecl MTM_SwfLobbyCommand(const char* cmdUtf8, const char* argUtf8, char* outBuf, int outCap);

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

    outApi->EnqueueMainThread       = (int (__cdecl *)(MTM_VoidCallbackFn, void*))GetProcAddress(hBoot, "MTM_EnqueueMainThread");
    outApi->RegisterTick            = (int (__cdecl *)(MTM_TickCallbackFn, void*))GetProcAddress(hBoot, "MTM_RegisterTick");
    outApi->UnregisterTick          = (int (__cdecl *)(int))GetProcAddress(hBoot, "MTM_UnregisterTick");
    outApi->SubscribeEvent          = (int (__cdecl *)(const char*, MTM_EventCallbackFn, void*))GetProcAddress(hBoot, "MTM_SubscribeEvent");
    outApi->UnsubscribeEvent        = (int (__cdecl *)(int))GetProcAddress(hBoot, "MTM_UnsubscribeEvent");
    outApi->GetCoreContext          = (int (__cdecl *)(MTM_CoreContext*))GetProcAddress(hBoot, "MTM_GetCoreContext");
    outApi->RegisterMenuAction      = (int (__cdecl *)(const char*, const char*, MTM_VoidCallbackFn, void*))GetProcAddress(hBoot, "MTM_RegisterMenuAction");
    outApi->UnregisterMenuAction    = (int (__cdecl *)(const char*))GetProcAddress(hBoot, "MTM_UnregisterMenuAction");
    outApi->RegisterDevRpcHandler   = (int (__cdecl *)(const char*, MTM_DevRpcHandlerFn, void*))GetProcAddress(hBoot, "MTM_RegisterDevRpcHandler");
    outApi->UnregisterDevRpcHandler = (int (__cdecl *)(const char*))GetProcAddress(hBoot, "MTM_UnregisterDevRpcHandler");
    outApi->CallCoreService         = (int (__cdecl *)(const char*, const void*, int, void*, int, int*))GetProcAddress(hBoot, "MTM_CallCoreService");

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
        if (api && api->apiVersion >= MTM_API_VERSION && api->structSize >= (int)sizeof(MTM_HostApi))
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

MTM_INLINE void MTM_UiAppendLog(const char* utf8Line)
{
    const MTM_HostApi* api = MTM_LoadHostApi();
    if (api && api->UiAppendLog) api->UiAppendLog(utf8Line);
}

MTM_INLINE int MTM_GetPluginCount(void)
{
    const MTM_HostApi* api = MTM_LoadHostApi();
    return (api && api->GetPluginCount) ? api->GetPluginCount() : 0;
}

MTM_INLINE int MTM_EnqueueMainThread(MTM_VoidCallbackFn cb, void* userData)
{
    const MTM_HostApi* api = MTM_LoadHostApi();
    if (!api || !api->EnqueueMainThread) return MTM_ERR_CORE_NOT_READY;
    return api->EnqueueMainThread(cb, userData);
}

MTM_INLINE int MTM_RegisterTick(MTM_TickCallbackFn cb, void* userData)
{
    const MTM_HostApi* api = MTM_LoadHostApi();
    if (!api || !api->RegisterTick) return MTM_ERR_CORE_NOT_READY;
    return api->RegisterTick(cb, userData);
}

MTM_INLINE int MTM_UnregisterTick(int handle)
{
    const MTM_HostApi* api = MTM_LoadHostApi();
    if (!api || !api->UnregisterTick) return MTM_ERR_CORE_NOT_READY;
    return api->UnregisterTick(handle);
}

MTM_INLINE int MTM_SubscribeEvent(const char* eventNameUtf8, MTM_EventCallbackFn cb, void* userData)
{
    const MTM_HostApi* api = MTM_LoadHostApi();
    if (!api || !api->SubscribeEvent) return MTM_ERR_CORE_NOT_READY;
    return api->SubscribeEvent(eventNameUtf8, cb, userData);
}

MTM_INLINE int MTM_UnsubscribeEvent(int handle)
{
    const MTM_HostApi* api = MTM_LoadHostApi();
    if (!api || !api->UnsubscribeEvent) return MTM_ERR_CORE_NOT_READY;
    return api->UnsubscribeEvent(handle);
}

MTM_INLINE int MTM_GetCoreContext(MTM_CoreContext* outCtx)
{
    const MTM_HostApi* api = MTM_LoadHostApi();
    if (!api || !api->GetCoreContext) return MTM_ERR_CORE_NOT_READY;
    return api->GetCoreContext(outCtx);
}

MTM_INLINE int MTM_RegisterMenuAction(const char* idUtf8, const char* labelUtf8, MTM_VoidCallbackFn cb, void* userData)
{
    const MTM_HostApi* api = MTM_LoadHostApi();
    if (!api || !api->RegisterMenuAction) return MTM_ERR_CORE_NOT_READY;
    return api->RegisterMenuAction(idUtf8, labelUtf8, cb, userData);
}

MTM_INLINE int MTM_UnregisterMenuAction(const char* idUtf8)
{
    const MTM_HostApi* api = MTM_LoadHostApi();
    if (!api || !api->UnregisterMenuAction) return MTM_ERR_CORE_NOT_READY;
    return api->UnregisterMenuAction(idUtf8);
}

MTM_INLINE int MTM_RegisterDevRpcHandler(const char* prefixUtf8, MTM_DevRpcHandlerFn cb, void* userData)
{
    const MTM_HostApi* api = MTM_LoadHostApi();
    if (!api || !api->RegisterDevRpcHandler) return MTM_ERR_CORE_NOT_READY;
    return api->RegisterDevRpcHandler(prefixUtf8, cb, userData);
}

MTM_INLINE int MTM_UnregisterDevRpcHandler(const char* prefixUtf8)
{
    const MTM_HostApi* api = MTM_LoadHostApi();
    if (!api || !api->UnregisterDevRpcHandler) return MTM_ERR_CORE_NOT_READY;
    return api->UnregisterDevRpcHandler(prefixUtf8);
}

MTM_INLINE int MTM_CallCoreService(const char* serviceUtf8, const void* reqPtr, int reqLen, void* outBuf, int outCap, int* outLen)
{
    const MTM_HostApi* api = MTM_LoadHostApi();
    if (!api || !api->CallCoreService) {
        if (outLen) *outLen = 0;
        if (outBuf && outCap > 0) ((char*)outBuf)[0] = '\0';
        return MTM_ERR_CORE_NOT_READY;
    }
    return api->CallCoreService(serviceUtf8, reqPtr, reqLen, outBuf, outCap, outLen);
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

MTM_INLINE int MTM_OverlayIsAvailable(void)
{
    typedef int (__cdecl *Fn)(void);
    HMODULE hBoot = GetModuleHandleA("ModTheMewBoot.dll");
    if (!hBoot) return 0;
    Fn fn = (Fn)GetProcAddress(hBoot, "MTM_OverlayIsAvailable");
    return fn ? fn() : 0;
}

MTM_INLINE int MTM_OverlayUpsertPanel(const char* panelIdUtf8, const char* specJsonUtf8)
{
    typedef int (__cdecl *Fn)(const char*, const char*);
    HMODULE hBoot = GetModuleHandleA("ModTheMewBoot.dll");
    if (!hBoot) return MTM_ERR_CORE_NOT_READY;
    Fn fn = (Fn)GetProcAddress(hBoot, "MTM_OverlayUpsertPanel");
    return fn ? fn(panelIdUtf8, specJsonUtf8) : MTM_ERR_CORE_NOT_READY;
}

MTM_INLINE int MTM_OverlaySetPanelVisible(const char* panelIdUtf8, int visible)
{
    typedef int (__cdecl *Fn)(const char*, int);
    HMODULE hBoot = GetModuleHandleA("ModTheMewBoot.dll");
    if (!hBoot) return MTM_ERR_CORE_NOT_READY;
    Fn fn = (Fn)GetProcAddress(hBoot, "MTM_OverlaySetPanelVisible");
    return fn ? fn(panelIdUtf8, visible) : MTM_ERR_CORE_NOT_READY;
}

MTM_INLINE int MTM_OverlayIsPanelVisible(const char* panelIdUtf8)
{
    typedef int (__cdecl *Fn)(const char*);
    HMODULE hBoot = GetModuleHandleA("ModTheMewBoot.dll");
    if (!hBoot) return 0;
    Fn fn = (Fn)GetProcAddress(hBoot, "MTM_OverlayIsPanelVisible");
    return fn ? fn(panelIdUtf8) : 0;
}

MTM_INLINE int MTM_OverlayRemovePanel(const char* panelIdUtf8)
{
    typedef int (__cdecl *Fn)(const char*);
    HMODULE hBoot = GetModuleHandleA("ModTheMewBoot.dll");
    if (!hBoot) return MTM_ERR_CORE_NOT_READY;
    Fn fn = (Fn)GetProcAddress(hBoot, "MTM_OverlayRemovePanel");
    return fn ? fn(panelIdUtf8) : MTM_ERR_CORE_NOT_READY;
}

MTM_INLINE int MTM_OverlaySetActionCallback(const char* panelIdUtf8, MTM_OverlayActionCallbackFn cb, void* userData)
{
    typedef int (__cdecl *Fn)(const char*, MTM_OverlayActionCallbackFn, void*);
    HMODULE hBoot = GetModuleHandleA("ModTheMewBoot.dll");
    if (!hBoot) return MTM_ERR_CORE_NOT_READY;
    Fn fn = (Fn)GetProcAddress(hBoot, "MTM_OverlaySetActionCallback");
    return fn ? fn(panelIdUtf8, cb, userData) : MTM_ERR_CORE_NOT_READY;
}

MTM_INLINE int MTM_OverlayShowToast(const char* utf8Text, int durationMs, int kind)
{
    typedef int (__cdecl *Fn)(const char*, int, int);
    HMODULE hBoot = GetModuleHandleA("ModTheMewBoot.dll");
    if (!hBoot) return MTM_ERR_CORE_NOT_READY;
    Fn fn = (Fn)GetProcAddress(hBoot, "MTM_OverlayShowToast");
    return fn ? fn(utf8Text, durationMs, kind) : MTM_ERR_CORE_NOT_READY;
}

MTM_INLINE int MTM_SwfIsAvailable(void)
{
    typedef int (__cdecl *Fn)(void);
    HMODULE hBoot = GetModuleHandleA("ModTheMewBoot.dll");
    if (!hBoot) return 0;
    Fn fn = (Fn)GetProcAddress(hBoot, "MTM_SwfIsAvailable");
    return fn ? fn() : 0;
}

MTM_INLINE int MTM_SwfLoadSwf(const char* pathUtf8)
{
    typedef int (__cdecl *Fn)(const char*);
    HMODULE hBoot = GetModuleHandleA("ModTheMewBoot.dll");
    if (!hBoot) return MTM_ERR_CORE_NOT_READY;
    Fn fn = (Fn)GetProcAddress(hBoot, "MTM_SwfLoadSwf");
    return fn ? fn(pathUtf8) : MTM_ERR_CORE_NOT_READY;
}

MTM_INLINE int MTM_SwfShowConfirm(
    const char*              promptUtf8,
    const char*              yesLabelUtf8,
    const char*              noLabelUtf8,
    MTM_SwfConfirmCallbackFn cb,
    void*                    userData)
{
    typedef int (__cdecl *Fn)(const char*, const char*, const char*, MTM_SwfConfirmCallbackFn, void*);
    HMODULE hBoot = GetModuleHandleA("ModTheMewBoot.dll");
    if (!hBoot) return MTM_ERR_CORE_NOT_READY;
    Fn fn = (Fn)GetProcAddress(hBoot, "MTM_SwfShowConfirm");
    return fn ? fn(promptUtf8, yesLabelUtf8, noLabelUtf8, cb, userData) : MTM_ERR_CORE_NOT_READY;
}

#endif /* defined(MTM_BOOT_BUILD) || defined(MTM_IMPORT_LIB) */

#ifdef __cplusplus
} /* extern "C" */
#endif

#endif /* MODTHEMEW_API_H */
