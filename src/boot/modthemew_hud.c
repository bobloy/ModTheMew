/*
 * modthemew_hud.c — Lightweight native Win32 Status, Lua Console HUD & Pop-Out
 * Multi-Line Lua Script Editor hosted inside ModTheMewBoot.dll.
 *
 * Toggle HUD with F8 in-game or via Lua `mew.ui.show()` / `mew.ui.toggle()`.
 * Open the resizable Multi-Line Lua Script Editor via the "Script..." button
 * or C-ABI exports `MTM_UiScriptToggle()` / `MTM_UiScriptSetVisible(int)`.
 * Zero OpenGL/DirectX/SWF dependencies: works across every Mewgenics build
 * without risking GL state corruption or SWF conflicts.
 */
#define WIN32_LEAN_AND_MEAN
#define MTM_BOOT_BUILD 1
#include <windows.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "modthemew_api.h"

#define IDC_STATUS_EDIT         101
#define IDC_LOG_EDIT            102
#define IDC_INPUT_EDIT          103
#define IDC_RUN_BTN             104
#define IDC_CLEAR_BTN           105
#define IDC_RELOAD_BTN          106
#define IDC_COPY_BTN            107
#define IDC_STATUS_BAR          108
#define IDC_LOBBY_BTN           109
#define IDC_SCRIPT_BTN          110

#define IDC_SCRIPT_PRESET_COMBO 121
#define IDC_SCRIPT_EDIT         122
#define IDC_SCRIPT_RUN_BTN      123
#define IDC_SCRIPT_CLEAR_BTN    124
#define IDC_SCRIPT_CLOSE_BTN    125
#define IDC_SCRIPT_STATUS_LBL   126

#define WM_MTM_STATUS           (WM_APP + 1)
#define WM_MTM_LOG              (WM_APP + 2)
#define WM_MTM_VIS              (WM_APP + 3)
#define WM_MTM_ERRCOUNT         (WM_APP + 4)
#define WM_MTM_SCRIPT_VIS       (WM_APP + 5)
#define WM_MTM_SCRIPT_TOGGLE    (WM_APP + 6)
#define WM_MTM_UI_QUIT          (WM_APP + 7)
#define IDT_F8_POLL             1

#define LOG_RING_CAP            32768
#define STATUS_CAP              4096
#define SCRIPT_EDIT_LIMIT_CHARS (512 * 1024)
#define INPUT_EDIT_LIMIT_CHARS  65536
#define SCRIPT_PRESET_COUNT     7

typedef struct ScriptPresetEntry {
    const wchar_t* titleWide;
    const char*    titleUtf8;
    const char*    codeUtf8;
} ScriptPresetEntry;

static const ScriptPresetEntry kScriptPresets[SCRIPT_PRESET_COUNT] = {
    {
        L"-- Insert Snippet --",
        "-- Insert Snippet --",
        NULL
    },
    {
        L"Inspect Active Fighter",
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
        L"Dump Active Passives",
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
        L"Damage +10 Hook",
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
        L"Start 2v2 VS Match",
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
        L"BoardSync Drift Test",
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
        L"Host Co-op Campaign",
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

static INIT_ONCE        g_uiInitOnce = INIT_ONCE_STATIC_INIT;
static CRITICAL_SECTION g_uiCs;
static volatile LONG    g_uiStarted = 0;
static volatile LONG    g_uiVisible = 0;
static volatile LONG    g_scriptVisible = 0;
static volatile LONG    g_uiErrorCount = 0;
static HANDLE           g_uiThread = NULL;
static HANDLE           g_uiReadyEvent = NULL;

static HWND             g_hwnd = NULL;
static HWND             g_hStatus = NULL;
static HWND             g_hLog = NULL;
static HWND             g_hInput = NULL;
static HWND             g_hRunBtn = NULL;
static HWND             g_hScriptBtn = NULL;
static HWND             g_hReloadBtn = NULL;
static HWND             g_hCopyBtn = NULL;
static HWND             g_hLobbyBtn = NULL;
static HWND             g_hClearBtn = NULL;
static HWND             g_hStatusBar = NULL;

static HWND             g_scriptHwnd = NULL;
static HWND             g_hScriptPresetLbl = NULL;
static HWND             g_hScriptPresetCombo = NULL;
static HWND             g_hScriptEdit = NULL;
static HWND             g_hScriptRunBtn = NULL;
static HWND             g_hScriptClearBtn = NULL;
static HWND             g_hScriptCloseBtn = NULL;
static HWND             g_hScriptStatusLbl = NULL;

static WNDPROC          g_origInputProc = NULL;
static WNDPROC          g_origScriptEditProc = NULL;
static HFONT            g_fontMono = NULL;
static HFONT            g_fontBold = NULL;
static HBRUSH           g_bgBrush = NULL;
static HBRUSH           g_editBrush = NULL;
static HBRUSH           g_barOkBrush = NULL;
static HBRUSH           g_barErrBrush = NULL;
static MTM_UiEvalCallbackFn   g_evalCb = NULL;
static MTM_UiReloadCallbackFn g_reloadCb = NULL;

static char g_statusBuf[STATUS_CAP] = "ModTheMew initializing...";
static char g_barNotice[128] = "";
static char g_logBuf[LOG_RING_CAP] = "";
static size_t g_logLen = 0;
static int  g_f8WasDown = 0;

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

static int IsCtrlDown(void)
{
    return ((GetKeyState(VK_CONTROL) & 0x8000) != 0) ||
           ((GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0);
}

static wchar_t* Utf8ToWideAlloc(const char* utf8)
{
    if (!utf8) utf8 = "";
    int n = MultiByteToWideChar(CP_UTF8, 0, utf8, -1, NULL, 0);
    if (n <= 0) return NULL;
    wchar_t* w = (wchar_t*)malloc((size_t)n * sizeof(wchar_t));
    if (!w) return NULL;
    MultiByteToWideChar(CP_UTF8, 0, utf8, -1, w, n);
    return w;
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

    wchar_t* w = Utf8ToWideAlloc(crlf);
    free(crlf);
    return w;
}

static size_t NormalizeNewlinesToLfInPlace(char* s, int* outLines)
{
    int lines = 0;
    if (!s) {
        if (outLines) *outLines = 0;
        return 0;
    }
    size_t r = 0;
    size_t w = 0;
    while (s[r] != '\0') {
        if (s[r] == '\r') {
            s[w++] = '\n';
            lines++;
            if (s[r + 1] == '\n') {
                r++;
            }
        } else {
            if (s[r] == '\n') lines++;
            s[w++] = s[r];
        }
        r++;
    }
    s[w] = '\0';
    if (w > 0 && s[w - 1] != '\n') lines++;
    if (outLines) *outLines = lines;
    return w;
}

static void EvalLuaUtf8(const char* utf8)
{
    if (!utf8 || !utf8[0]) return;
    MTM_UiEvalCallbackFn cb = g_evalCb;
    if (cb) {
        cb(utf8);
    } else {
        MTM_EvalLua(utf8, NULL, 0);
    }
}

static void LayoutControls(HWND hwnd)
{
    RECT rc;
    GetClientRect(hwnd, &rc);
    int w = rc.right - rc.left;
    int h = rc.bottom - rc.top;
    int pad = 8;
    int gap = 6;
    int statusH = 115;
    int inputH = 26;
    int barH = 22;

    int runW    = 50;
    int scriptW = 76;
    int reloadW = 94;
    int copyW   = 74;
    int lobbyW  = 76;
    int clearW  = 54;
    int btnsTotal = runW + gap + scriptW + gap + reloadW + gap + copyW + gap + lobbyW + gap + clearW;

    if (h < statusH + inputH + barH + 80) statusH = 72;
    int barY   = h - barH - 4;
    int inputY = barY - inputH - 6;
    int logY   = pad + statusH + pad;
    int logH   = inputY - logY - pad;
    if (logH < 40) logH = 40;

    int inputW = w - pad * 2 - btnsTotal - gap;
    if (inputW < 80) inputW = 80;

    int xRun    = pad + inputW + gap;
    int xScript = xRun + runW + gap;
    int xReload = xScript + scriptW + gap;
    int xCopy   = xReload + reloadW + gap;
    int xLobby  = xCopy + copyW + gap;
    int xClear  = xLobby + lobbyW + gap;

    if (g_hStatus)    MoveWindow(g_hStatus, pad, pad, w - pad * 2, statusH, TRUE);
    if (g_hLog)       MoveWindow(g_hLog, pad, logY, w - pad * 2, logH, TRUE);
    if (g_hInput)     MoveWindow(g_hInput, pad, inputY, inputW, inputH, TRUE);
    if (g_hRunBtn)    MoveWindow(g_hRunBtn, xRun, inputY, runW, inputH, TRUE);
    if (g_hScriptBtn) MoveWindow(g_hScriptBtn, xScript, inputY, scriptW, inputH, TRUE);
    if (g_hReloadBtn) MoveWindow(g_hReloadBtn, xReload, inputY, reloadW, inputH, TRUE);
    if (g_hCopyBtn)   MoveWindow(g_hCopyBtn, xCopy, inputY, copyW, inputH, TRUE);
    if (g_hLobbyBtn)  MoveWindow(g_hLobbyBtn, xLobby, inputY, lobbyW, inputH, TRUE);
    if (g_hClearBtn)  MoveWindow(g_hClearBtn, xClear, inputY, clearW, inputH, TRUE);
    if (g_hStatusBar) MoveWindow(g_hStatusBar, pad, barY, w - pad * 2, barH, TRUE);
}

static void LayoutScriptControls(HWND hwnd)
{
    RECT rc;
    GetClientRect(hwnd, &rc);
    int w = rc.right - rc.left;
    int h = rc.bottom - rc.top;
    int pad = 8;
    int gap = 6;
    int topH = 24;
    int btnH = 28;

    int presetLblW = 54;
    int comboW = w - pad * 2 - presetLblW - gap;
    if (comboW < 140) comboW = 140;

    int btnY = h - btnH - pad;
    int editY = pad + topH + gap;
    int editH = btnY - editY - gap;
    if (editH < 60) editH = 60;

    int runBtnW   = 176;
    int clearBtnW = 70;
    int closeBtnW = 70;
    int xRun   = pad;
    int xClear = xRun + runBtnW + gap;
    int xClose = xClear + clearBtnW + gap;
    int xStat  = xClose + closeBtnW + gap + 4;
    int statW  = w - pad - xStat;
    if (statW < 40) statW = 40;

    if (g_hScriptPresetLbl)   MoveWindow(g_hScriptPresetLbl, pad, pad + 4, presetLblW, topH - 4, TRUE);
    if (g_hScriptPresetCombo) MoveWindow(g_hScriptPresetCombo, pad + presetLblW + gap, pad, comboW, 200, TRUE);
    if (g_hScriptEdit)        MoveWindow(g_hScriptEdit, pad, editY, w - pad * 2, editH, TRUE);
    if (g_hScriptRunBtn)      MoveWindow(g_hScriptRunBtn, xRun, btnY, runBtnW, btnH, TRUE);
    if (g_hScriptClearBtn)    MoveWindow(g_hScriptClearBtn, xClear, btnY, clearBtnW, btnH, TRUE);
    if (g_hScriptCloseBtn)    MoveWindow(g_hScriptCloseBtn, xClose, btnY, closeBtnW, btnH, TRUE);
    if (g_hScriptStatusLbl)   MoveWindow(g_hScriptStatusLbl, xStat, btnY, statW, btnH, TRUE);
}

static void SetScriptStatusNotice(const char* utf8Text)
{
    if (!g_hScriptStatusLbl) return;
    wchar_t* w = Utf8ToWideAlloc(utf8Text ? utf8Text : "");
    if (w) {
        SetWindowTextW(g_hScriptStatusLbl, w);
        InvalidateRect(g_hScriptStatusLbl, NULL, TRUE);
        free(w);
    }
}

static void RefreshStatusBar(void)
{
    if (!g_hStatusBar) return;
    LONG errs = InterlockedCompareExchange(&g_uiErrorCount, 0, 0);
    char notice[128];
    EnsureCs();
    EnterCriticalSection(&g_uiCs);
    memcpy(notice, g_barNotice, sizeof(notice));
    LeaveCriticalSection(&g_uiCs);

    char bar[320];
    if (errs > 0) {
        if (notice[0]) {
            snprintf(bar, sizeof(bar), " [! ERRORS: %ld]  %s  |  F8: HUD  |  F9: VS Lobby", errs, notice);
        } else {
            snprintf(bar, sizeof(bar), " [! ERRORS: %ld]  Inspect via mew.ui.errors() or modthemew_errors.log  |  F8: HUD  |  F9: VS Lobby", errs);
        }
    } else {
        if (notice[0]) {
            snprintf(bar, sizeof(bar), " [Errors: 0]  %s  |  F8: HUD  |  F9: VS Lobby  |  Script...: Multi-Line", notice);
        } else {
            snprintf(bar, sizeof(bar), " [Errors: 0]  Ready  |  F8: HUD  |  F9: VS Lobby  |  Enter: Run Lua  |  Script...: Multi-Line");
        }
    }

    wchar_t* w = Utf8ToWideAlloc(bar);
    if (w) {
        SetWindowTextW(g_hStatusBar, w);
        InvalidateRect(g_hStatusBar, NULL, TRUE);
        free(w);
    }
}

static void SetBarNotice(const char* text)
{
    EnsureCs();
    EnterCriticalSection(&g_uiCs);
    strncpy_s(g_barNotice, sizeof(g_barNotice), text ? text : "", _TRUNCATE);
    LeaveCriticalSection(&g_uiCs);
    RefreshStatusBar();
}

static void ExecuteInputBox(void)
{
    if (!g_hInput) return;
    int wlen = GetWindowTextLengthW(g_hInput);
    if (wlen <= 0) return;

    wchar_t* wbuf = (wchar_t*)malloc(((size_t)wlen + 1) * sizeof(wchar_t));
    if (!wbuf) return;
    int got = GetWindowTextW(g_hInput, wbuf, wlen + 1);
    if (got <= 0) {
        free(wbuf);
        return;
    }

    int utf8Need = WideCharToMultiByte(CP_UTF8, 0, wbuf, -1, NULL, 0, NULL, NULL);
    if (utf8Need <= 1) {
        free(wbuf);
        return;
    }

    char* utf8 = (char*)malloc((size_t)utf8Need);
    if (!utf8) {
        free(wbuf);
        return;
    }

    int n = WideCharToMultiByte(CP_UTF8, 0, wbuf, -1, utf8, utf8Need, NULL, NULL);
    free(wbuf);
    SetWindowTextW(g_hInput, L"");

    if (n > 1) {
        NormalizeNewlinesToLfInPlace(utf8, NULL);
        EvalLuaUtf8(utf8);
    }
    free(utf8);
}

static void ExecuteScriptEditor(void)
{
    if (!g_hScriptEdit) return;
    int wlen = GetWindowTextLengthW(g_hScriptEdit);
    if (wlen <= 0) {
        SetScriptStatusNotice(" Editor is empty — type/paste Lua or choose a Preset.");
        return;
    }

    wchar_t* wbuf = (wchar_t*)malloc(((size_t)wlen + 1) * sizeof(wchar_t));
    if (!wbuf) return;
    int got = GetWindowTextW(g_hScriptEdit, wbuf, wlen + 1);
    if (got <= 0) {
        free(wbuf);
        return;
    }

    int utf8Need = WideCharToMultiByte(CP_UTF8, 0, wbuf, -1, NULL, 0, NULL, NULL);
    if (utf8Need <= 1) {
        free(wbuf);
        return;
    }

    char* utf8 = (char*)malloc((size_t)utf8Need);
    if (!utf8) {
        free(wbuf);
        return;
    }

    int n = WideCharToMultiByte(CP_UTF8, 0, wbuf, -1, utf8, utf8Need, NULL, NULL);
    free(wbuf);

    if (n > 1) {
        int lineCount = 0;
        size_t normLen = NormalizeNewlinesToLfInPlace(utf8, &lineCount);
        if (normLen > 0) {
            char msg[128];
            snprintf(msg, sizeof(msg), " Executed %d line(s) (%llu bytes)",
                lineCount, (unsigned long long)normLen);
            SetScriptStatusNotice(msg);
            SetBarNotice("Executed multi-line Lua script");
            EvalLuaUtf8(utf8);
        }
    }
    free(utf8);
}

static void LoadSelectedScriptPreset(void)
{
    if (!g_hScriptPresetCombo || !g_hScriptEdit) return;
    int sel = (int)SendMessageW(g_hScriptPresetCombo, CB_GETCURSEL, 0, 0);
    if (sel <= 0 || sel >= SCRIPT_PRESET_COUNT || !kScriptPresets[sel].codeUtf8) return;

    wchar_t* wCode = Utf8LfToWideCrlfAlloc(kScriptPresets[sel].codeUtf8);
    if (wCode) {
        SetWindowTextW(g_hScriptEdit, wCode);
        int endPos = GetWindowTextLengthW(g_hScriptEdit);
        SendMessageW(g_hScriptEdit, EM_SETSEL, (WPARAM)endPos, (LPARAM)endPos);
        SendMessageW(g_hScriptEdit, EM_SCROLLCARET, 0, 0);
        SetFocus(g_hScriptEdit);
        free(wCode);

        char msg[128];
        snprintf(msg, sizeof(msg), " Loaded preset: %s (Ctrl+Enter to run)",
            kScriptPresets[sel].titleUtf8);
        SetScriptStatusNotice(msg);
    }
}

static void TriggerReloadButton(void)
{
    MTM_UiReloadCallbackFn cb = g_reloadCb;
    if (cb) {
        MTM_UiAppendLog("[HUD] Reloading Lua mods...");
        SetBarNotice("Reload requested");
        cb();
    } else {
        /* Fallback to CoreBridge RequestReloadMods if wired there */
        MTM_UiAppendLog("[HUD] Reloading Lua mods via CoreBridge...");
        SetBarNotice("Reload requested");
        MTM_RequestReloadMods();
    }
}

static void CopyLogToClipboard(HWND hwnd)
{
    EnsureCs();
    EnterCriticalSection(&g_uiCs);
    size_t statusLen = strlen(g_statusBuf);
    size_t totalCap = statusLen + 32 + g_logLen + 1;
    char* combined = (char*)malloc(totalCap);
    if (combined) {
        int hdr = snprintf(combined, totalCap, "%s\r\n--- Console Log ---\r\n", g_statusBuf);
        if (hdr < 0) hdr = 0;
        if ((size_t)hdr + g_logLen < totalCap) {
            memcpy(combined + hdr, g_logBuf, g_logLen);
            combined[(size_t)hdr + g_logLen] = '\0';
        }
    }
    LeaveCriticalSection(&g_uiCs);

    if (!combined) return;
    wchar_t* wide = Utf8ToWideAlloc(combined);
    size_t utf8Bytes = strlen(combined);
    free(combined);
    if (!wide) return;

    size_t wchars = wcslen(wide) + 1;
    size_t byteSize = wchars * sizeof(wchar_t);
    if (OpenClipboard(hwnd)) {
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
        SetBarNotice(msg);
    }
    free(wide);
}

static LRESULT CALLBACK InputSubclassProc(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp)
{
    if (msg == WM_KEYDOWN) {
        if (wp == VK_RETURN) {
            ExecuteInputBox();
            return 0;
        }
        if ((wp == 'A' || wp == 'a') && IsCtrlDown()) {
            SendMessageW(hwnd, EM_SETSEL, 0, (LPARAM)-1);
            return 0;
        }
    }
    if (msg == WM_CHAR) {
        if (wp == '\r' || wp == '\n') return 0;
        if (wp == 1 && IsCtrlDown()) return 0;
    }
    return CallWindowProcW(g_origInputProc, hwnd, msg, wp, lp);
}

static LRESULT CALLBACK ScriptEditSubclassProc(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp)
{
    if (msg == WM_KEYDOWN) {
        if (wp == VK_RETURN && IsCtrlDown()) {
            ExecuteScriptEditor();
            return 0;
        }
        if ((wp == 'A' || wp == 'a') && IsCtrlDown()) {
            SendMessageW(hwnd, EM_SETSEL, 0, (LPARAM)-1);
            return 0;
        }
        if (wp == VK_TAB && !IsCtrlDown() && (GetKeyState(VK_MENU) & 0x8000) == 0) {
            SendMessageW(hwnd, EM_REPLACESEL, TRUE, (LPARAM)L"    ");
            return 0;
        }
    }
    if (msg == WM_CHAR) {
        if (IsCtrlDown() && (wp == 1 || wp == 10 || wp == 13)) {
            return 0;
        }
        if (wp == '\t' && !IsCtrlDown()) {
            return 0;
        }
    }
    return CallWindowProcW(g_origScriptEditProc, hwnd, msg, wp, lp);
}

static void RefreshStatusControl(void)
{
    if (!g_hStatus) return;
    char copy[STATUS_CAP];
    EnterCriticalSection(&g_uiCs);
    memcpy(copy, g_statusBuf, sizeof(copy));
    LeaveCriticalSection(&g_uiCs);

    wchar_t* w = Utf8ToWideAlloc(copy);
    if (w) {
        SetWindowTextW(g_hStatus, w);
        free(w);
    }
}

static void RefreshLogControl(void)
{
    if (!g_hLog) return;
    char* copy = NULL;
    EnterCriticalSection(&g_uiCs);
    copy = (char*)malloc(g_logLen + 1);
    if (copy) {
        memcpy(copy, g_logBuf, g_logLen);
        copy[g_logLen] = '\0';
    }
    LeaveCriticalSection(&g_uiCs);

    if (copy) {
        wchar_t* w = Utf8ToWideAlloc(copy);
        free(copy);
        if (w) {
            SetWindowTextW(g_hLog, w);
            int textLen = GetWindowTextLengthW(g_hLog);
            SendMessageW(g_hLog, EM_SETSEL, (WPARAM)textLen, (LPARAM)textLen);
            SendMessageW(g_hLog, EM_SCROLLCARET, 0, 0);
            free(w);
        }
    }
}

static void ApplyVisibility(int show)
{
    if (!g_hwnd) return;
    InterlockedExchange(&g_uiVisible, show ? 1 : 0);
    if (show) {
        RefreshStatusControl();
        RefreshLogControl();
        RefreshStatusBar();
        ShowWindow(g_hwnd, SW_SHOWNOACTIVATE);
    } else {
        ShowWindow(g_hwnd, SW_HIDE);
    }
}

static void ApplyScriptVisibility(int show)
{
    if (!g_scriptHwnd) return;
    InterlockedExchange(&g_scriptVisible, show ? 1 : 0);
    if (show) {
        LayoutScriptControls(g_scriptHwnd);
        ShowWindow(g_scriptHwnd, SW_SHOWNOACTIVATE);
    } else {
        ShowWindow(g_scriptHwnd, SW_HIDE);
    }
}

static LRESULT CALLBACK ScriptWndProc(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp)
{
    switch (msg) {
    case WM_SIZE:
        LayoutScriptControls(hwnd);
        return 0;

    case WM_CTLCOLORSTATIC: {
        HDC hdc = (HDC)wp;
        HWND hCtl = (HWND)lp;
        if (hCtl == g_hScriptStatusLbl) {
            SetTextColor(hdc, RGB(145, 220, 175));
            SetBkColor(hdc, RGB(22, 28, 36));
            return (LRESULT)g_barOkBrush;
        }
        SetTextColor(hdc, RGB(215, 224, 235));
        SetBkColor(hdc, RGB(18, 21, 28));
        return (LRESULT)g_bgBrush;
    }

    case WM_CTLCOLOREDIT: {
        HDC hdc = (HDC)wp;
        SetTextColor(hdc, RGB(232, 238, 245));
        SetBkColor(hdc, RGB(26, 30, 38));
        return (LRESULT)g_editBrush;
    }

    case WM_COMMAND: {
        WORD id = LOWORD(wp);
        WORD code = HIWORD(wp);
        if (id == IDC_SCRIPT_PRESET_COMBO && code == CBN_SELCHANGE) {
            LoadSelectedScriptPreset();
            return 0;
        }
        if (id == IDC_SCRIPT_RUN_BTN) {
            ExecuteScriptEditor();
            return 0;
        }
        if (id == IDC_SCRIPT_CLEAR_BTN) {
            if (g_hScriptEdit) {
                SetWindowTextW(g_hScriptEdit, L"");
                SetFocus(g_hScriptEdit);
            }
            if (g_hScriptPresetCombo) {
                SendMessageW(g_hScriptPresetCombo, CB_SETCURSEL, 0, 0);
            }
            SetScriptStatusNotice(" Cleared script buffer.");
            return 0;
        }
        if (id == IDC_SCRIPT_CLOSE_BTN) {
            ApplyScriptVisibility(0);
            return 0;
        }
        break;
    }

    case WM_CLOSE:
        ApplyScriptVisibility(0);
        return 0;

    case WM_DESTROY:
        InterlockedExchange(&g_scriptVisible, 0);
        g_scriptHwnd = NULL;
        return 0;
    }
    return DefWindowProcW(hwnd, msg, wp, lp);
}

static LRESULT CALLBACK HudWndProc(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp)
{
    switch (msg) {
    case WM_SIZE:
        LayoutControls(hwnd);
        return 0;

    case WM_CTLCOLORSTATIC: {
        HDC hdc = (HDC)wp;
        HWND hCtl = (HWND)lp;
        if (hCtl == g_hStatusBar) {
            LONG errs = InterlockedCompareExchange(&g_uiErrorCount, 0, 0);
            if (errs > 0) {
                SetTextColor(hdc, RGB(255, 130, 130));
                SetBkColor(hdc, RGB(52, 22, 26));
                return (LRESULT)g_barErrBrush;
            }
            SetTextColor(hdc, RGB(140, 225, 170));
            SetBkColor(hdc, RGB(22, 28, 36));
            return (LRESULT)g_barOkBrush;
        }
        SetTextColor(hdc, RGB(230, 236, 242));
        SetBkColor(hdc, RGB(26, 30, 38));
        return (LRESULT)g_editBrush;
    }

    case WM_CTLCOLOREDIT: {
        HDC hdc = (HDC)wp;
        SetTextColor(hdc, RGB(230, 236, 242));
        SetBkColor(hdc, RGB(26, 30, 38));
        return (LRESULT)g_editBrush;
    }

    case WM_COMMAND:
        if (LOWORD(wp) == IDC_RUN_BTN) {
            ExecuteInputBox();
            return 0;
        }
        if (LOWORD(wp) == IDC_SCRIPT_BTN) {
            int nextVis = g_scriptVisible ? 0 : 1;
            ApplyScriptVisibility(nextVis);
            SetBarNotice(nextVis ? "Opened Multi-Line Script Editor" : "Closed Multi-Line Script Editor");
            return 0;
        }
        if (LOWORD(wp) == IDC_RELOAD_BTN) {
            TriggerReloadButton();
            return 0;
        }
        if (LOWORD(wp) == IDC_COPY_BTN) {
            CopyLogToClipboard(hwnd);
            return 0;
        }
        if (LOWORD(wp) == IDC_LOBBY_BTN) {
            MTM_LobbyToggle();
            SetBarNotice("Toggled VS Lobby [F9]");
            return 0;
        }
        if (LOWORD(wp) == IDC_CLEAR_BTN) {
            EnterCriticalSection(&g_uiCs);
            g_logBuf[0] = '\0';
            g_logLen = 0;
            g_barNotice[0] = '\0';
            LeaveCriticalSection(&g_uiCs);
            RefreshLogControl();
            RefreshStatusBar();
            return 0;
        }
        break;

    case WM_MTM_STATUS:
        if (g_uiVisible) RefreshStatusControl();
        return 0;

    case WM_MTM_LOG:
        if (g_uiVisible) RefreshLogControl();
        return 0;

    case WM_MTM_ERRCOUNT:
        if (g_uiVisible) RefreshStatusBar();
        return 0;

    case WM_MTM_VIS:
        ApplyVisibility((int)wp);
        return 0;

    case WM_MTM_SCRIPT_VIS:
        ApplyScriptVisibility((int)wp);
        return 0;

    case WM_MTM_SCRIPT_TOGGLE:
        ApplyScriptVisibility(g_scriptVisible ? 0 : 1);
        return 0;

    case WM_MTM_UI_QUIT:
        if (g_scriptHwnd) {
            DestroyWindow(g_scriptHwnd);
            g_scriptHwnd = NULL;
        }
        DestroyWindow(hwnd);
        return 0;

    case WM_TIMER:
        if (wp == IDT_F8_POLL) {
            int down = (GetAsyncKeyState(VK_F8) & 0x8000) != 0;
            if (down && !g_f8WasDown) {
                ApplyVisibility(!g_uiVisible);
            }
            g_f8WasDown = down;
        }
        return 0;

    case WM_CLOSE:
        ApplyVisibility(0);
        return 0;

    case WM_DESTROY:
        KillTimer(hwnd, IDT_F8_POLL);
        PostQuitMessage(0);
        return 0;
    }
    return DefWindowProcW(hwnd, msg, wp, lp);
}

static DWORD WINAPI HudThread(LPVOID param)
{
    (void)param;
    HINSTANCE hinst = GetModuleHandleW(NULL);

    g_bgBrush     = CreateSolidBrush(RGB(18, 21, 28));
    g_editBrush   = CreateSolidBrush(RGB(26, 30, 38));
    g_barOkBrush  = CreateSolidBrush(RGB(22, 28, 36));
    g_barErrBrush = CreateSolidBrush(RGB(52, 22, 26));
    g_fontMono = CreateFontW(-13, 0, 0, 0, FW_NORMAL, FALSE, FALSE, FALSE,
        DEFAULT_CHARSET, OUT_DEFAULT_PRECIS, CLIP_DEFAULT_PRECIS,
        CLEARTYPE_QUALITY, FIXED_PITCH | FF_MODERN, L"Consolas");
    g_fontBold = CreateFontW(-13, 0, 0, 0, FW_BOLD, FALSE, FALSE, FALSE,
        DEFAULT_CHARSET, OUT_DEFAULT_PRECIS, CLIP_DEFAULT_PRECIS,
        CLEARTYPE_QUALITY, FIXED_PITCH | FF_MODERN, L"Consolas");

    WNDCLASSEXW wc;
    memset(&wc, 0, sizeof(wc));
    wc.cbSize = sizeof(wc);
    wc.lpfnWndProc = HudWndProc;
    wc.hInstance = hinst;
    wc.hbrBackground = g_bgBrush;
    wc.hCursor = LoadCursorW(NULL, (LPCWSTR)IDC_ARROW);
    wc.lpszClassName = L"ModTheMewHudClass";
    RegisterClassExW(&wc);

    WNDCLASSEXW swc;
    memset(&swc, 0, sizeof(swc));
    swc.cbSize = sizeof(swc);
    swc.lpfnWndProc = ScriptWndProc;
    swc.hInstance = hinst;
    swc.hbrBackground = g_bgBrush;
    swc.hCursor = LoadCursorW(NULL, (LPCWSTR)IDC_ARROW);
    swc.lpszClassName = L"ModTheMewScriptClass";
    RegisterClassExW(&swc);

    g_hwnd = CreateWindowExW(
        WS_EX_TOPMOST | WS_EX_TOOLWINDOW,
        L"ModTheMewHudClass",
        L"ModTheMew — Status & Lua Console [F8]",
        WS_OVERLAPPEDWINDOW,
        32, 32, 820, 480,
        NULL, NULL, hinst, NULL);

    if (!g_hwnd) {
        if (g_uiReadyEvent) SetEvent(g_uiReadyEvent);
        return 1;
    }

    g_hStatus = CreateWindowExW(WS_EX_CLIENTEDGE, L"EDIT", L"",
        WS_CHILD | WS_VISIBLE | ES_MULTILINE | ES_READONLY | ES_AUTOVSCROLL | WS_VSCROLL,
        0, 0, 100, 100, g_hwnd, (HMENU)(INT_PTR)IDC_STATUS_EDIT, hinst, NULL);

    g_hLog = CreateWindowExW(WS_EX_CLIENTEDGE, L"EDIT", L"",
        WS_CHILD | WS_VISIBLE | ES_MULTILINE | ES_READONLY | ES_AUTOVSCROLL | WS_VSCROLL,
        0, 0, 100, 100, g_hwnd, (HMENU)(INT_PTR)IDC_LOG_EDIT, hinst, NULL);

    g_hInput = CreateWindowExW(WS_EX_CLIENTEDGE, L"EDIT", L"",
        WS_CHILD | WS_VISIBLE | ES_AUTOHSCROLL,
        0, 0, 100, 24, g_hwnd, (HMENU)(INT_PTR)IDC_INPUT_EDIT, hinst, NULL);

    g_hRunBtn = CreateWindowExW(0, L"BUTTON", L"Run",
        WS_CHILD | WS_VISIBLE | BS_PUSHBUTTON,
        0, 0, 50, 24, g_hwnd, (HMENU)(INT_PTR)IDC_RUN_BTN, hinst, NULL);

    g_hScriptBtn = CreateWindowExW(0, L"BUTTON", L"Script...",
        WS_CHILD | WS_VISIBLE | BS_PUSHBUTTON,
        0, 0, 76, 24, g_hwnd, (HMENU)(INT_PTR)IDC_SCRIPT_BTN, hinst, NULL);

    g_hReloadBtn = CreateWindowExW(0, L"BUTTON", L"Reload Mods",
        WS_CHILD | WS_VISIBLE | BS_PUSHBUTTON,
        0, 0, 94, 24, g_hwnd, (HMENU)(INT_PTR)IDC_RELOAD_BTN, hinst, NULL);

    g_hCopyBtn = CreateWindowExW(0, L"BUTTON", L"Copy Log",
        WS_CHILD | WS_VISIBLE | BS_PUSHBUTTON,
        0, 0, 74, 24, g_hwnd, (HMENU)(INT_PTR)IDC_COPY_BTN, hinst, NULL);

    g_hLobbyBtn = CreateWindowExW(0, L"BUTTON", L"VS Lobby",
        WS_CHILD | WS_VISIBLE | BS_PUSHBUTTON,
        0, 0, 76, 24, g_hwnd, (HMENU)(INT_PTR)IDC_LOBBY_BTN, hinst, NULL);

    g_hClearBtn = CreateWindowExW(0, L"BUTTON", L"Clear",
        WS_CHILD | WS_VISIBLE | BS_PUSHBUTTON,
        0, 0, 54, 24, g_hwnd, (HMENU)(INT_PTR)IDC_CLEAR_BTN, hinst, NULL);

    g_hStatusBar = CreateWindowExW(0, L"STATIC", L" [Errors: 0]  Ready  |  F8: HUD  |  F9: VS Lobby",
        WS_CHILD | WS_VISIBLE | SS_LEFTNOWORDWRAP | SS_CENTERIMAGE,
        0, 0, 100, 22, g_hwnd, (HMENU)(INT_PTR)IDC_STATUS_BAR, hinst, NULL);

    SendMessageW(g_hInput, EM_SETLIMITTEXT, (WPARAM)INPUT_EDIT_LIMIT_CHARS, 0);

    /* Create Pop-Out Multi-Line Lua Script Editor window on the same UI thread */
    g_scriptHwnd = CreateWindowExW(
        WS_EX_TOPMOST | WS_EX_TOOLWINDOW,
        L"ModTheMewScriptClass",
        L"ModTheMew — Multi-Line Lua Script Editor [Ctrl+Enter: Run]",
        WS_OVERLAPPEDWINDOW,
        120, 96, 720, 500,
        NULL, NULL, hinst, NULL);

    if (g_scriptHwnd) {
        g_hScriptPresetLbl = CreateWindowExW(0, L"STATIC", L"Preset:",
            WS_CHILD | WS_VISIBLE | SS_LEFTNOWORDWRAP,
            0, 0, 54, 20, g_scriptHwnd, NULL, hinst, NULL);

        g_hScriptPresetCombo = CreateWindowExW(0, L"COMBOBOX", L"",
            WS_CHILD | WS_VISIBLE | CBS_DROPDOWNLIST | WS_VSCROLL,
            0, 0, 320, 200, g_scriptHwnd, (HMENU)(INT_PTR)IDC_SCRIPT_PRESET_COMBO, hinst, NULL);
        for (int i = 0; i < SCRIPT_PRESET_COUNT; i++) {
            SendMessageW(g_hScriptPresetCombo, CB_ADDSTRING, 0, (LPARAM)kScriptPresets[i].titleWide);
        }
        SendMessageW(g_hScriptPresetCombo, CB_SETCURSEL, 0, 0);

        g_hScriptEdit = CreateWindowExW(WS_EX_CLIENTEDGE, L"EDIT", L"",
            WS_CHILD | WS_VISIBLE | WS_TABSTOP |
            ES_MULTILINE | ES_WANTRETURN | ES_AUTOVSCROLL | ES_AUTOHSCROLL | WS_VSCROLL | WS_HSCROLL,
            0, 0, 400, 300, g_scriptHwnd, (HMENU)(INT_PTR)IDC_SCRIPT_EDIT, hinst, NULL);
        SendMessageW(g_hScriptEdit, EM_SETLIMITTEXT, (WPARAM)SCRIPT_EDIT_LIMIT_CHARS, 0);

        g_hScriptRunBtn = CreateWindowExW(0, L"BUTTON", L"Run Script (Ctrl+Enter)",
            WS_CHILD | WS_VISIBLE | BS_DEFPUSHBUTTON,
            0, 0, 176, 28, g_scriptHwnd, (HMENU)(INT_PTR)IDC_SCRIPT_RUN_BTN, hinst, NULL);

        g_hScriptClearBtn = CreateWindowExW(0, L"BUTTON", L"Clear",
            WS_CHILD | WS_VISIBLE | BS_PUSHBUTTON,
            0, 0, 70, 28, g_scriptHwnd, (HMENU)(INT_PTR)IDC_SCRIPT_CLEAR_BTN, hinst, NULL);

        g_hScriptCloseBtn = CreateWindowExW(0, L"BUTTON", L"Close",
            WS_CHILD | WS_VISIBLE | BS_PUSHBUTTON,
            0, 0, 70, 28, g_scriptHwnd, (HMENU)(INT_PTR)IDC_SCRIPT_CLOSE_BTN, hinst, NULL);

        g_hScriptStatusLbl = CreateWindowExW(0, L"STATIC",
            L" Ctrl+Enter: Run  |  Ctrl+A: Select All  |  Multi-line paste ready",
            WS_CHILD | WS_VISIBLE | SS_LEFTNOWORDWRAP | SS_CENTERIMAGE,
            0, 0, 240, 28, g_scriptHwnd, (HMENU)(INT_PTR)IDC_SCRIPT_STATUS_LBL, hinst, NULL);

        g_origScriptEditProc = (WNDPROC)SetWindowLongPtrW(
            g_hScriptEdit, GWLP_WNDPROC, (LONG_PTR)ScriptEditSubclassProc);
    }

    if (g_fontMono) {
        HWND monoControls[] = {
            g_hStatus, g_hLog, g_hInput,
            g_hRunBtn, g_hScriptBtn, g_hReloadBtn, g_hCopyBtn, g_hLobbyBtn, g_hClearBtn, g_hStatusBar,
            g_hScriptPresetLbl, g_hScriptPresetCombo, g_hScriptEdit,
            g_hScriptClearBtn, g_hScriptCloseBtn, g_hScriptStatusLbl
        };
        for (size_t i = 0; i < sizeof(monoControls) / sizeof(monoControls[0]); i++) {
            if (monoControls[i])
                SendMessageW(monoControls[i], WM_SETFONT, (WPARAM)g_fontMono, TRUE);
        }
    }
    if (g_fontBold && g_hScriptRunBtn) {
        SendMessageW(g_hScriptRunBtn, WM_SETFONT, (WPARAM)g_fontBold, TRUE);
    }

    g_origInputProc = (WNDPROC)SetWindowLongPtrW(g_hInput, GWLP_WNDPROC, (LONG_PTR)InputSubclassProc);
    LayoutControls(g_hwnd);
    if (g_scriptHwnd) LayoutScriptControls(g_scriptHwnd);
    RefreshStatusBar();
    SetTimer(g_hwnd, IDT_F8_POLL, 100, NULL);

    if (g_uiReadyEvent) SetEvent(g_uiReadyEvent);

    MSG m;
    while (GetMessageW(&m, NULL, 0, 0) > 0) {
        TranslateMessage(&m);
        DispatchMessageW(&m);
    }

    if (g_fontMono)    { DeleteObject(g_fontMono); g_fontMono = NULL; }
    if (g_fontBold)    { DeleteObject(g_fontBold); g_fontBold = NULL; }
    if (g_bgBrush)     { DeleteObject(g_bgBrush); g_bgBrush = NULL; }
    if (g_editBrush)   { DeleteObject(g_editBrush); g_editBrush = NULL; }
    if (g_barOkBrush)  { DeleteObject(g_barOkBrush); g_barOkBrush = NULL; }
    if (g_barErrBrush) { DeleteObject(g_barErrBrush); g_barErrBrush = NULL; }
    g_hwnd = NULL;
    g_scriptHwnd = NULL;
    InterlockedExchange(&g_uiVisible, 0);
    InterlockedExchange(&g_scriptVisible, 0);
    return 0;
}

void __cdecl MTM_UiSetEvalCallback(MTM_UiEvalCallbackFn cb)
{
    g_evalCb = cb;
}

void __cdecl MTM_UiSetReloadCallback(MTM_UiReloadCallbackFn cb)
{
    g_reloadCb = cb;
}

/* Internal accessor used by MTM_RequestReloadMods fallback in modthemew_boot.c */
MTM_UiReloadCallbackFn MTM_InternalGetUiReloadCallback(void)
{
    return g_reloadCb;
}

MTM_UiEvalCallbackFn MTM_InternalGetUiEvalCallback(void)
{
    return g_evalCb;
}

void __cdecl MTM_UiSetErrorCount(int count)
{
    if (count < 0) count = 0;
    InterlockedExchange(&g_uiErrorCount, (LONG)count);
    if (g_hwnd && g_uiVisible)
        PostMessageW(g_hwnd, WM_MTM_ERRCOUNT, 0, 0);
}

int __cdecl MTM_UiStart(void)
{
    EnsureCs();
    if (InterlockedCompareExchange(&g_uiStarted, 1, 0) != 0)
        return 1;

    g_uiReadyEvent = CreateEventW(NULL, TRUE, FALSE, NULL);
    g_uiThread = CreateThread(NULL, 0, HudThread, NULL, 0, NULL);
    if (!g_uiThread) {
        if (g_uiReadyEvent) {
            CloseHandle(g_uiReadyEvent);
            g_uiReadyEvent = NULL;
        }
        InterlockedExchange(&g_uiStarted, 0);
        return 0;
    }
    if (g_uiReadyEvent) {
        WaitForSingleObject(g_uiReadyEvent, 2000);
    }
    return g_hwnd ? 1 : 0;
}

void __cdecl MTM_UiStop(void)
{
    HWND hwnd = g_hwnd;
    if (hwnd) {
        PostMessageW(hwnd, WM_MTM_UI_QUIT, 0, 0);
    }
    if (g_uiThread) {
        WaitForSingleObject(g_uiThread, 2000);
        CloseHandle(g_uiThread);
        g_uiThread = NULL;
    }
    if (g_uiReadyEvent) {
        CloseHandle(g_uiReadyEvent);
        g_uiReadyEvent = NULL;
    }
    InterlockedExchange(&g_uiVisible, 0);
    InterlockedExchange(&g_scriptVisible, 0);
    InterlockedExchange(&g_uiStarted, 0);
}

void __cdecl MTM_UiSetStatus(const char* utf8Text)
{
    if (!utf8Text) return;
    EnsureCs();
    EnterCriticalSection(&g_uiCs);
    /* Convert bare \n to \r\n for Win32 EDIT control */
    size_t out = 0;
    for (size_t i = 0; utf8Text[i] != '\0' && out + 3 < STATUS_CAP; i++) {
        if (utf8Text[i] == '\n' && (i == 0 || utf8Text[i - 1] != '\r'))
            g_statusBuf[out++] = '\r';
        g_statusBuf[out++] = utf8Text[i];
    }
    g_statusBuf[out] = '\0';
    LeaveCriticalSection(&g_uiCs);

    if (g_hwnd && g_uiVisible)
        PostMessageW(g_hwnd, WM_MTM_STATUS, 0, 0);
}

void __cdecl MTM_UiAppendLog(const char* utf8Line)
{
    if (!utf8Line) return;
    EnsureCs();
    size_t addLen = strlen(utf8Line);
    if (addLen == 0) return;

    EnterCriticalSection(&g_uiCs);
    size_t need = addLen + 3;
    if (g_logLen + need >= LOG_RING_CAP) {
        size_t keep = LOG_RING_CAP / 2;
        if (g_logLen > keep) {
            size_t drop = g_logLen - keep;
            /* Advance to next newline boundary */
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
    if (g_logLen + need < LOG_RING_CAP) {
        memcpy(g_logBuf + g_logLen, utf8Line, addLen);
        g_logLen += addLen;
        g_logBuf[g_logLen++] = '\r';
        g_logBuf[g_logLen++] = '\n';
        g_logBuf[g_logLen] = '\0';
    }
    LeaveCriticalSection(&g_uiCs);

    if (g_hwnd && g_uiVisible)
        PostMessageW(g_hwnd, WM_MTM_LOG, 0, 0);
}

void __cdecl MTM_UiSetVisible(int visible)
{
    if (visible && !g_uiStarted) {
        MTM_UiStart();
    }
    if (g_hwnd)
        PostMessageW(g_hwnd, WM_MTM_VIS, visible ? 1 : 0, 0);
}

void __cdecl MTM_UiToggle(void)
{
    if (!g_uiStarted) {
        if (!MTM_UiStart()) return;
    }
    if (g_hwnd)
        PostMessageW(g_hwnd, WM_MTM_VIS, g_uiVisible ? 0 : 1, 0);
}

int __cdecl MTM_UiIsVisible(void)
{
    return (int)InterlockedCompareExchange(&g_uiVisible, 0, 0);
}

void __cdecl MTM_UiScriptSetVisible(int visible)
{
    if (visible && !g_uiStarted) {
        MTM_UiStart();
    }
    if (g_hwnd)
        PostMessageW(g_hwnd, WM_MTM_SCRIPT_VIS, visible ? 1 : 0, 0);
}

void __cdecl MTM_UiScriptToggle(void)
{
    if (!g_uiStarted) {
        if (!MTM_UiStart()) return;
    }
    if (g_hwnd)
        PostMessageW(g_hwnd, WM_MTM_SCRIPT_TOGGLE, 0, 0);
}
