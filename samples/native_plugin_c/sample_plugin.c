/*
 * sample_plugin.c — Example Native C Plugin for ModTheMew (`include/modthemew_api.h`)
 *
 * Demonstrates:
 *   1. Exporting `MTM_PluginInit(const MTM_HostApi* api)` for automatic discovery
 *      from `<Mewgenics>\mods\plugins\sample_plugin.dll`.
 *   2. Resolving self-healing game symbols via `MTM_ResolveTarget("BeginTurn")`.
 *   3. Exposing a native C function to Lua (`mew.sample.sample_add("19,23")` -> `"42"`)
 *      via `MTM_RegisterNativeFn`, persisting across Lua hot-reloads.
 *   4. Emitting custom EventBus events to Lua mods via `MTM_FireCustomEvent`.
 *   5. Querying runtime context (`MTM_GetCoreContext`) and probing core services
 *      (`MTM_CallCoreService("core.ping", ...)`) via Public C-ABI v3.
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <stdio.h>
#include <stdlib.h>
#include "../../include/modthemew_api.h"

/* Thread-local return buffer; ModTheMew copies the returned UTF-8 string immediately. */
static __declspec(thread) char s_addResultBuf[64];

/*
 * Lua binding registered as `mew.sample.sample_add("<a>,<b>")`.
 * Parses two comma- or space-separated numbers and returns their sum as UTF-8.
 */
static const char* __cdecl SampleAddLuaCallback(const char* argUtf8)
{
    double a = 0.0;
    double b = 0.0;
    if (argUtf8 && argUtf8[0] != '\0') {
        char* endPtr = NULL;
        a = strtod(argUtf8, &endPtr);
        if (endPtr) {
            while (*endPtr == ',' || *endPtr == ' ' || *endPtr == '\t')
                endPtr++;
            b = strtod(endPtr, NULL);
        }
    }
    double sum = a + b;
    long long asInt = (long long)sum;
    if ((double)asInt == sum) {
        snprintf(s_addResultBuf, sizeof(s_addResultBuf), "%lld", asInt);
    } else {
        snprintf(s_addResultBuf, sizeof(s_addResultBuf), "%.6g", sum);
    }
    return s_addResultBuf;
}

MTM_PLUGIN_EXPORT int __cdecl MTM_PluginInit(const MTM_HostApi* api)
{
    if (!api) {
        api = MTM_LoadHostApi();
    }
    if (!api || api->apiVersion < MTM_API_VERSION || api->structSize < (int)sizeof(MTM_HostApi)) {
        return MTM_ERR_INVALID_ARG;
    }

    MTM_Log("sample_plugin_c", "Initializing sample native C plugin (API v3)...");

    /* 1. Resolve a self-healing game function target via GameResolver */
    void* beginTurnAddr = MTM_ResolveTarget("BeginTurn");
    if (beginTurnAddr) {
        char msg[128];
        snprintf(msg, sizeof(msg), "Resolved BeginTurn at %p (RVA 0x%X)",
            beginTurnAddr, MTM_GetSymbolRva("BeginTurn"));
        MTM_Log("sample_plugin_c", msg);
    } else {
        MTM_Log("sample_plugin_c", "BeginTurn not resolved (running outside Mewgenics.exe or core offline)");
    }

    /* 2. Register `sample_add` under `mew.sample.sample_add(arg)` for Lua mods */
    int regRc = MTM_RegisterNativeFn("sample", "sample_add", &SampleAddLuaCallback);
    if (regRc > 0) {
        MTM_Log("sample_plugin_c", "Registered Lua function mew.sample.sample_add(arg)");
    }

    /* 3. Emit a custom event onto ModTheMew's EventBus (`sample.ready`) */
    MTM_FireCustomEvent("sample.ready", "{\"plugin\":\"sample_plugin_c\",\"fn\":\"mew.sample.sample_add\"}");

    /* 4. Query ABI v3 core context snapshot safely */
    MTM_CoreContext ctx;
    memset(&ctx, 0, sizeof(ctx));
    ctx.structSize = (int)sizeof(ctx);
    if (MTM_GetCoreContext(&ctx) == MTM_OK) {
        char ctxMsg[256];
        snprintf(ctxMsg, sizeof(ctxMsg),
            "CoreContext v%d: gameBase=%p size=0x%X scene='%s' mainTick=%d",
            ctx.apiVersion, ctx.gameBase, (unsigned int)ctx.gameSize,
            ctx.activeScene, ctx.hasMainThreadTick);
        MTM_Log("sample_plugin_c", ctxMsg);
    }

    /* 5. Probe the ABI v3 core service bridge (`core.ping`) safely */
    char pingBuf[128];
    int pingLen = 0;
    int pingRc = MTM_CallCoreService("core.ping", NULL, 0, pingBuf, (int)sizeof(pingBuf), &pingLen);
    if (pingRc == MTM_OK) {
        pingBuf[sizeof(pingBuf) - 1] = '\0';
        if (pingLen >= 0 && pingLen < (int)sizeof(pingBuf)) {
            pingBuf[pingLen] = '\0';
        }
        char pingMsg[192];
        snprintf(pingMsg, sizeof(pingMsg), "CoreService core.ping (%d B): %s", pingLen, pingBuf);
        MTM_Log("sample_plugin_c", pingMsg);
    }

    return MTM_OK;
}

BOOL WINAPI DllMain(HINSTANCE hinst, DWORD reason, LPVOID reserved)
{
    (void)reserved;
    if (reason == DLL_PROCESS_ATTACH) {
        DisableThreadLibraryCalls(hinst);
    }
    return TRUE;
}
