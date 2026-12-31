/*
 * modthemew_hud.c — Thread-safe state & C-ABI exports for the in-game Dear ImGui
 * Status & Lua Console HUD [F8] and Multi-Line Lua Script Editor hosted inside
 * ModTheMewBoot.dll.
 *
 * Rendered directly inside the Mewgenics OpenGL framebuffer by modthemew_overlay.cpp
 * (zero external Win32 windows, zero background UI threads, zero global hotkey polling).
 * Preserves all 12 MTM_Ui* C-ABI exports and callback semantics.
 */
#define WIN32_LEAN_AND_MEAN
#define MTM_BOOT_BUILD 1
#include <windows.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "modthemew_api.h"
#include "modthemew_overlay.h"

#define HUD_PRESET_COUNT        7
#define HUD_EVAL_QUEUE_CAP      32

static const MTM_HudScriptPreset kScriptPresets[HUD_PRESET_COUNT] = {
    {
        "-- Insert Snippet --",
        NULL
    },
    {
        "Inspect Active Fighter",
        "-- Inspect the current turn-taker's live native Character, Brain & tile state\n"
        "local info = mew.combat.inspect()\n"
        "if not info then\n"
        "    mew.log(\"No active fighter (enter a Battle or Combat Debug first).\")\n"
        "    return\n"
        "end\n"
        "mew.log(string.format(\n"
        "    \"%s [%s] HP=%d/%d Faction=%d Tile=(%d,%d) Brain=%s Abilities=%d\",\n"
        "    info.name, info.ptr, info.hp, info.maxHp, info.faction,\n"
        "    info.tileX, info.tileY, tostring(info.brainType), #info.abilities\n"
        "))\n"
    },
    {
        "Dump Active Passives",
        "-- Dump all active ECS passives & statuses (with stack counts) on every fighter\n"
        "local fighters = mew.combat.all()\n"
        "mew.log(string.format(\"Scanning %d combatant(s)...\", #fighters))\n"
        "for _, f in ipairs(fighters) do\n"
        "    local info = mew.combat.inspect(f.ptr)\n"
        "    if info then\n"
        "        mew.log(string.format(\"== %s (HP %d/%d, Faction %d) ==\", info.name, info.hp, info.maxHp, info.faction))\n"
        "        for _, p in ipairs(info.passives or {}) do\n"
        "            mew.log(string.format(\"  [Passive] %s (stacks=%s)\", p.typeName, tostring(p.stacks or 1)))\n"
        "        end\n"
        "        for _, s in ipairs(info.statuses or {}) do\n"
        "            mew.log(string.format(\"  [Status]  %s (stacks=%s)\", s.typeName, tostring(s.stacks or 1)))\n"
        "        end\n"
        "    end\n"
        "end\n"
    },
    {
        "Damage +10 Hook",
        "-- Add +10 bonus damage to every non-preview hit via combat.receiveDamage\n"
        "if _G._mtmDmgHookId then\n"
        "    mew.hooks.off(_G._mtmDmgHookId)\n"
        "end\n"
        "_G._mtmDmgHookId = mew.hooks.prefix(\"combat.receiveDamage\", function(ctx)\n"
        "    if not ctx.isPreview and ctx.damage > 0 then\n"
        "        ctx.damage = ctx.damage + 10\n"
        "        mew.log(string.format(\"[+10 Hook] %s -> %s boosted to %d dmg\",\n"
        "            tostring(ctx.sourceName or \"?\"), tostring(ctx.targetName), ctx.damage))\n"
        "    end\n"
        "end, 80)\n"
        "mew.log(\"Installed +10 Damage hook (id=\" .. tostring(_G._mtmDmgHookId) .. \")\")\n"
    },
    {
        "Start 2v2 VS Match",
        "-- Auto-draft top 4 VS-eligible retired cats into a symmetric Four Pillars 2v2 match\n"
        "local retired = mew.cats.retired()\n"
        "if #retired < 2 then\n"
        "    mew.log(\"Need at least 2 retired cats in save (found \" .. tostring(#retired) .. \").\")\n"
        "    return\n"
        "end\n"
        "local p1, p2 = { retired[1].id }, { retired[2].id }\n"
        "if #retired >= 4 then\n"
        "    table.insert(p1, retired[3].id)\n"
        "    table.insert(p2, retired[4].id)\n"
        "end\n"
        "mew.vs.setHumanP2(true)\n"
        "local ok = mew.vs.startMatch(p1, p2, \"hotseat_1v1\", \"four_pillars\")\n"
        "mew.log(\"Start 2v2 VS Match (four_pillars): ok=\" .. tostring(ok))\n"
    },
    {
        "BoardSync Drift Test",
        "-- Snapshot live board + RNG, inject synthetic drift, and verify host convergence\n"
        "local fighters = mew.combat.all()\n"
        "if #fighters == 0 then\n"
        "    mew.log(\"Enter combat first to run BoardSync Drift Test.\")\n"
        "    return\n"
        "end\n"
        "local snapHex = mew.sync.encodeSnapshot()\n"
        "local actor = fighters[1].ptr\n"
        "mew.sync.testInjectDrift(actor, -5, 1, true)\n"
        "local diff = mew.sync.diffSnapshot(snapHex)\n"
        "mew.log(\"After drift: inSync=\" .. tostring(diff and diff.inSync)\n"
        "    .. \" driftedUnits=\" .. tostring(diff and diff.driftedUnitCount))\n"
        "local healed = mew.sync.applyHostSnapshot(snapHex)\n"
        "mew.log(\"After heal: converged=\" .. tostring(healed and healed.converged))\n"
    },
    {
        "Host Co-op Campaign",
        "-- Start hosting a 2-player Shared-House Co-op Campaign session on TCP port 19460\n"
        "local coop = mew.api.get(\"coop_campaign\")\n"
        "if not coop then\n"
        "    mew.log(\"coop_campaign mod API is not loaded.\")\n"
        "    return\n"
        "end\n"
        "local ok, status = coop.host({\n"
        "    houseMode = \"shared\",\n"
        "    maxPlayers = 2,\n"
        "    port = 19460,\n"
        "    playerName = \"Host\",\n"
        "})\n"
        "mew.log(string.format(\"Co-op Host ok=%s invite=%s\",\n"
        "    tostring(ok), tostring(status and status.inviteCode or \"?\")))\n"
    }
};

static INIT_ONCE               g_uiInitOnce = INIT_ONCE_STATIC_INIT;
static CRITICAL_SECTION        g_uiCs;
static volatile LONG           g_uiStarted = 0;
static volatile LONG           g_uiVisible = 0;
static volatile LONG           g_scriptVisible = 0;
static volatile LONG           g_uiErrorCount = 0;

static MTM_UiEvalCallbackFn    g_evalCb = NULL;
static MTM_UiReloadCallbackFn  g_reloadCb = NULL;

static char                    g_statusBuf[MTM_HUD_STATUS_CAP] = "ModTheMew initializing...";
static char                    g_barNotice[MTM_HUD_NOTICE_CAP] = "";
static char                    g_logBuf[MTM_HUD_LOG_CAP] = "";
static size_t                  g_logLen = 0;
static unsigned int            g_logVersion = 1;

static char*                   g_evalQueue[HUD_EVAL_QUEUE_CAP];
static int                     g_evalQueueCount = 0;
static int                     g_pendingReload = 0;

static BOOL CALLBACK InitUiCsCallback(PINIT_ONCE initOnce, PVOID param, PVOID* ctx)
{
    (void)initOnce; (void)param; (void)ctx;
    InitializeCriticalSection(&g_uiCs);
    return TRUE;
}

static void EnsureCs(void)
{
    InitOnceExecuteOnce(&g_uiInitOnce, InitUiCsCallback, NULL, NULL);
}

static wchar_t* Utf8LfToWideCrlfAlloc(const char* utf8)
{
    if (!utf8) utf8 = "";
    size_t srcLen = strlen(utf8);
    size_t cap = srcLen * 2 + 1;
    char* crlf = (char*)malloc(cap);
    if (!crlf) return NULL;

    size_t out = 0;
    for (size_t i = 0; i < srcLen && out + 2 < cap; i++) {
        if (utf8[i] == '\n' && (i == 0 || utf8[i - 1] != '\r')) {
            crlf[out++] = '\r';
        }
        crlf[out++] = utf8[i];
    }
    crlf[out] = '\0';

    int n = MultiByteToWideChar(CP_UTF8, 0, crlf, -1, NULL, 0);
    if (n <= 0) {
        free(crlf);
        return NULL;
    }
    wchar_t* w = (wchar_t*)malloc((size_t)n * sizeof(wchar_t));
    if (w) {
        MultiByteToWideChar(CP_UTF8, 0, crlf, -1, w, n);
    }
    free(crlf);
    return w;
}

/* =========================================================================
 *  Internal Accessors Used by modthemew_boot.c & modthemew_overlay.cpp
 * ========================================================================= */

MTM_UiReloadCallbackFn MTM_InternalGetUiReloadCallback(void)
{
    return g_reloadCb;
}

MTM_UiEvalCallbackFn MTM_InternalGetUiEvalCallback(void)
{
    return g_evalCb;
}

int MTM_HudInternalIsVisible(void)
{
    return (int)InterlockedCompareExchange(&g_uiVisible, 0, 0);
}

void MTM_HudInternalSetVisible(int visible)
{
    MTM_UiSetVisible(visible);
}

void MTM_HudInternalToggle(void)
{
    MTM_UiToggle();
}

int MTM_HudInternalIsScriptVisible(void)
{
    return (int)InterlockedCompareExchange(&g_scriptVisible, 0, 0);
}

void MTM_HudInternalSetScriptVisible(int visible)
{
    MTM_UiScriptSetVisible(visible);
}

void MTM_HudInternalToggleScript(void)
{
    MTM_UiScriptToggle();
}

int MTM_HudInternalGetErrorCount(void)
{
    return (int)InterlockedCompareExchange(&g_uiErrorCount, 0, 0);
}

void MTM_HudInternalCopySnapshot(
    char*         statusOut,
    size_t        statusCap,
    char*         logOut,
    size_t        logCap,
    size_t*       logLenOut,
    char*         noticeOut,
    size_t        noticeCap,
    unsigned int* logVersionOut)
{
    EnsureCs();
    EnterCriticalSection(&g_uiCs);
    if (statusOut && statusCap > 0) {
        strncpy_s(statusOut, statusCap, g_statusBuf, _TRUNCATE);
    }
    if (logOut && logCap > 0) {
        size_t copyLen = g_logLen;
        if (copyLen >= logCap) copyLen = logCap - 1;
        memcpy(logOut, g_logBuf, copyLen);
        logOut[copyLen] = '\0';
        if (logLenOut) *logLenOut = copyLen;
    } else if (logLenOut) {
        *logLenOut = g_logLen;
    }
    if (noticeOut && noticeCap > 0) {
        strncpy_s(noticeOut, noticeCap, g_barNotice, _TRUNCATE);
    }
    if (logVersionOut) {
        *logVersionOut = g_logVersion;
    }
    LeaveCriticalSection(&g_uiCs);
}

void MTM_HudInternalClearLog(void)
{
    EnsureCs();
    EnterCriticalSection(&g_uiCs);
    g_logBuf[0] = '\0';
    g_logLen = 0;
    g_barNotice[0] = '\0';
    g_logVersion++;
    LeaveCriticalSection(&g_uiCs);
}

void MTM_HudInternalSetNotice(const char* noticeUtf8)
{
    EnsureCs();
    EnterCriticalSection(&g_uiCs);
    strncpy_s(g_barNotice, sizeof(g_barNotice), noticeUtf8 ? noticeUtf8 : "", _TRUNCATE);
    LeaveCriticalSection(&g_uiCs);
}

void MTM_HudInternalQueueEval(const char* luaCodeUtf8)
{
    if (!luaCodeUtf8 || !luaCodeUtf8[0]) return;
    size_t len = strlen(luaCodeUtf8);
    char* copy = (char*)malloc(len + 1);
    if (!copy) return;

    /* Normalize CRLF/CR to LF for MoonSharp */
    size_t r = 0, w = 0;
    while (r < len) {
        if (luaCodeUtf8[r] == '\r') {
            copy[w++] = '\n';
            if (r + 1 < len && luaCodeUtf8[r + 1] == '\n') r++;
        } else {
            copy[w++] = luaCodeUtf8[r];
        }
        r++;
    }
    copy[w] = '\0';
    if (w == 0) {
        free(copy);
        return;
    }

    EnsureCs();
    EnterCriticalSection(&g_uiCs);
    if (g_evalQueueCount < HUD_EVAL_QUEUE_CAP) {
        g_evalQueue[g_evalQueueCount++] = copy;
    } else {
        free(copy);
    }
    LeaveCriticalSection(&g_uiCs);
}

void MTM_HudInternalQueueReload(void)
{
    MTM_UiAppendLog("[HUD] Reloading Lua mods...");
    MTM_HudInternalSetNotice("Reload requested");
    EnsureCs();
    EnterCriticalSection(&g_uiCs);
    g_pendingReload = 1;
    LeaveCriticalSection(&g_uiCs);
}

int MTM_HudInternalGetPresetCount(void)
{
    return HUD_PRESET_COUNT;
}

const MTM_HudScriptPreset* MTM_HudInternalGetPreset(int index)
{
    if (index < 0 || index >= HUD_PRESET_COUNT) return NULL;
    return &kScriptPresets[index];
}

void MTM_HudInternalCopyFullLogToClipboard(HWND ownerHwnd)
{
    EnsureCs();
    EnterCriticalSection(&g_uiCs);
    size_t statusLen = strlen(g_statusBuf);
    size_t totalCap = statusLen + 32 + g_logLen + 1;
    char* combined = (char*)malloc(totalCap);
    if (combined) {
        int hdr = snprintf(combined, totalCap, "%s\n--- Console Log ---\n", g_statusBuf);
        if (hdr < 0) hdr = 0;
        if ((size_t)hdr + g_logLen < totalCap) {
            memcpy(combined + hdr, g_logBuf, g_logLen);
            combined[(size_t)hdr + g_logLen] = '\0';
        }
    }
    LeaveCriticalSection(&g_uiCs);

    if (!combined) return;
    size_t utf8Bytes = strlen(combined);
    wchar_t* wide = Utf8LfToWideCrlfAlloc(combined);
    free(combined);
    if (!wide) return;

    size_t wchars = wcslen(wide) + 1;
    size_t byteSize = wchars * sizeof(wchar_t);
    if (OpenClipboard(ownerHwnd)) {
        EmptyClipboard();
        HGLOBAL hMem = GlobalAlloc(GMEM_MOVEABLE, byteSize);
        if (hMem) {
            void* dst = GlobalLock(hMem);
            if (dst) {
                memcpy(dst, wide, byteSize);
                GlobalUnlock(hMem);
                if (!SetClipboardData(CF_UNICODETEXT, hMem)) {
                    GlobalFree(hMem);
                }
            } else {
                GlobalFree(hMem);
            }
        }
        CloseClipboard();
        char msg[96];
        snprintf(msg, sizeof(msg), "Copied %llu bytes to clipboard", (unsigned long long)utf8Bytes);
        MTM_HudInternalSetNotice(msg);
    }
    free(wide);
}

void MTM_HudInternalDrainPendingCallbacks(void)
{
    char* localEvals[HUD_EVAL_QUEUE_CAP];
    int   evalCount = 0;
    int   doReload = 0;

    EnsureCs();
    EnterCriticalSection(&g_uiCs);
    if (g_evalQueueCount > 0) {
        evalCount = g_evalQueueCount;
        for (int i = 0; i < evalCount; i++) {
            localEvals[i] = g_evalQueue[i];
            g_evalQueue[i] = NULL;
        }
        g_evalQueueCount = 0;
    }
    if (g_pendingReload) {
        doReload = 1;
        g_pendingReload = 0;
    }
    LeaveCriticalSection(&g_uiCs);

    for (int i = 0; i < evalCount; i++) {
        if (localEvals[i]) {
            MTM_UiEvalCallbackFn cb = g_evalCb;
            if (cb) {
                cb(localEvals[i]);
            } else {
                MTM_EvalLua(localEvals[i], NULL, 0);
            }
            free(localEvals[i]);
        }
    }

    if (doReload) {
        MTM_UiReloadCallbackFn cb = g_reloadCb;
        if (cb) {
            cb();
        } else {
            MTM_RequestReloadMods();
        }
    }
}

/* =========================================================================
 *  Public C-ABI Exports (All 12 MTM_Ui* symbols preserved)
 * ========================================================================= */

void __cdecl MTM_UiSetEvalCallback(MTM_UiEvalCallbackFn cb)
{
    g_evalCb = cb;
}

void __cdecl MTM_UiSetReloadCallback(MTM_UiReloadCallbackFn cb)
{
    g_reloadCb = cb;
}

void __cdecl MTM_UiSetErrorCount(int count)
{
    if (count < 0) count = 0;
    InterlockedExchange(&g_uiErrorCount, (LONG)count);
}

int __cdecl MTM_UiStart(void)
{
    EnsureCs();
    InterlockedExchange(&g_uiStarted, 1);
    MTM_OverlayEnsureHookInstalled();
    return 1;
}

void __cdecl MTM_UiStop(void)
{
    EnsureCs();
    EnterCriticalSection(&g_uiCs);
    for (int i = 0; i < g_evalQueueCount; i++) {
        free(g_evalQueue[i]);
        g_evalQueue[i] = NULL;
    }
    g_evalQueueCount = 0;
    g_pendingReload = 0;
    LeaveCriticalSection(&g_uiCs);

    InterlockedExchange(&g_uiVisible, 0);
    InterlockedExchange(&g_scriptVisible, 0);
    InterlockedExchange(&g_uiStarted, 0);
}

void __cdecl MTM_UiSetStatus(const char* utf8Text)
{
    if (!utf8Text) return;
    EnsureCs();
    EnterCriticalSection(&g_uiCs);
    size_t out = 0;
    for (size_t i = 0; utf8Text[i] != '\0' && out + 1 < MTM_HUD_STATUS_CAP; i++) {
        if (utf8Text[i] == '\r') {
            if (utf8Text[i + 1] == '\n') continue;
            g_statusBuf[out++] = '\n';
        } else {
            g_statusBuf[out++] = utf8Text[i];
        }
    }
    g_statusBuf[out] = '\0';
    LeaveCriticalSection(&g_uiCs);
}

void __cdecl MTM_UiAppendLog(const char* utf8Line)
{
    if (!utf8Line) return;
    EnsureCs();
    size_t addLen = strlen(utf8Line);
    if (addLen == 0) return;

    EnterCriticalSection(&g_uiCs);
    size_t need = addLen + 2;
    if (g_logLen + need >= MTM_HUD_LOG_CAP) {
        size_t keep = MTM_HUD_LOG_CAP / 2;
        if (g_logLen > keep) {
            size_t drop = g_logLen - keep;
            while (drop < g_logLen && g_logBuf[drop] != '\n') drop++;
            if (drop < g_logLen) drop++;
            memmove(g_logBuf, g_logBuf + drop, g_logLen - drop);
            g_logLen -= drop;
            g_logBuf[g_logLen] = '\0';
        } else {
            g_logLen = 0;
            g_logBuf[0] = '\0';
        }
    }
    if (g_logLen + need < MTM_HUD_LOG_CAP) {
        for (size_t i = 0; i < addLen && g_logLen + 2 < MTM_HUD_LOG_CAP; i++) {
            if (utf8Line[i] == '\r') continue;
            g_logBuf[g_logLen++] = utf8Line[i];
        }
        g_logBuf[g_logLen++] = '\n';
        g_logBuf[g_logLen] = '\0';
        g_logVersion++;
    }
    LeaveCriticalSection(&g_uiCs);
}

void __cdecl MTM_UiSetVisible(int visible)
{
    if (visible && !InterlockedCompareExchange(&g_uiStarted, 0, 0)) {
        MTM_UiStart();
    }
    InterlockedExchange(&g_uiVisible, visible ? 1 : 0);
}

void __cdecl MTM_UiToggle(void)
{
    if (!InterlockedCompareExchange(&g_uiStarted, 0, 0)) {
        MTM_UiStart();
    }
    EnsureCs();
    EnterCriticalSection(&g_uiCs);
    LONG cur = InterlockedCompareExchange(&g_uiVisible, 0, 0);
    InterlockedExchange(&g_uiVisible, cur ? 0 : 1);
    LeaveCriticalSection(&g_uiCs);
}

int __cdecl MTM_UiIsVisible(void)
{
    return (int)InterlockedCompareExchange(&g_uiVisible, 0, 0);
}

void __cdecl MTM_UiScriptSetVisible(int visible)
{
    if (visible && !InterlockedCompareExchange(&g_uiStarted, 0, 0)) {
        MTM_UiStart();
    }
    InterlockedExchange(&g_scriptVisible, visible ? 1 : 0);
}

void __cdecl MTM_UiScriptToggle(void)
{
    if (!InterlockedCompareExchange(&g_uiStarted, 0, 0)) {
        MTM_UiStart();
    }
    EnsureCs();
    EnterCriticalSection(&g_uiCs);
    LONG cur = InterlockedCompareExchange(&g_scriptVisible, 0, 0);
    InterlockedExchange(&g_scriptVisible, cur ? 0 : 1);
    LeaveCriticalSection(&g_uiCs);
}
