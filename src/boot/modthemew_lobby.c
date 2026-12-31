/*
 * modthemew_lobby.c — Thread-safe state & C-ABI exports for the in-game Dear ImGui
 * Retired-Cat VS Draft, Online Matchmaking & Match Lobby [F9] hosted inside
 * ModTheMewBoot.dll.
 *
 * Rendered directly inside the Mewgenics OpenGL framebuffer by modthemew_overlay.cpp
 * (zero external Win32 windows, zero background UI threads, zero global hotkey polling).
 * Preserves all 13 MTM_Lobby* C-ABI exports and exact JSON callback payloads.
 */
#define WIN32_LEAN_AND_MEAN
#define MTM_BOOT_BUILD 1
#include <windows.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "modthemew_api.h"
#include "modthemew_overlay.h"

#define LOBBY_CB_QUEUE_CAP 32

typedef enum LobbyPendingKind {
    LOBBY_CB_LAUNCH  = 1,
    LOBBY_CB_ACTION  = 2,
    LOBBY_CB_REFRESH = 3
} LobbyPendingKind;

typedef struct LobbyPendingItem {
    LobbyPendingKind kind;
    char*            payload;
} LobbyPendingItem;

static const char* const kModeSlugs[MTM_LOBBY_MODE_COUNT] = {
    "hotseat_1v1",
    "online_quickmatch",
    "online_create_room",
    "online_join_room",
    "online_host",
    "online_join",
    "tournament_4v4"
};

static const char* const kModeLabelsUtf8[MTM_LOBBY_MODE_COUNT] = {
    "Hotseat 1v1",
    "Online Quick Match",
    "Online Create Room",
    "Online Join Room",
    "Online Direct TCP Host",
    "Online Direct TCP Join",
    "4v4 AI Tournament"
};

static const char* const kArenaSlugs[MTM_LOBBY_ARENA_COUNT] = {
    "open_pit",
    "four_pillars",
    "twin_bridges"
};

static const char* const kArenaLabelsUtf8[MTM_LOBBY_ARENA_COUNT] = {
    "Open Pit (10x10)",
    "Four Pillars (10x10)",
    "Twin Bridges (10x10)"
};

static INIT_ONCE                  g_lobbyOnce = INIT_ONCE_STATIC_INIT;
static CRITICAL_SECTION           g_lobbyCs;
static volatile LONG              g_lobbyStarted = 0;
static volatile LONG              g_lobbyVisible = 0;
static volatile LONG              g_lobbyStateVersion = 1;

static MTM_LobbyCat               g_roster[MTM_LOBBY_MAX_ROSTER];
static int                        g_rosterCount = 0;
static MTM_LobbyCat               g_p1Squad[MTM_LOBBY_MAX_SQUAD];
static int                        g_p1Count = 0;
static MTM_LobbyCat               g_p2Squad[MTM_LOBBY_MAX_SQUAD];
static int                        g_p2Count = 0;

static char                       g_statusText[MTM_LOBBY_STATUS_CAP] =
    "Draft retired cats into P1 and P2 squads, or click Auto-Draft / Find Match.";
static char                       g_bannerText[MTM_LOBBY_BANNER_CAP] = "";
static int                        g_bannerKind = MTM_LOBBY_BANNER_NONE;
static char                       g_roomCode[MTM_LOBBY_ROOM_CAP] = "";
static unsigned int               g_roomCodeVersion = 1;
static char                       g_addrText[MTM_LOBBY_ADDR_CAP] = "127.0.0.1:19450";
static int                        g_modeIdx = 0;
static int                        g_arenaIdx = 0;
static int                        g_isQueued = 0;

static MTM_LobbyLaunchCallbackFn  g_launchCb = NULL;
static MTM_LobbyActionCallbackFn  g_actionCb = NULL;
static MTM_LobbyRefreshCallbackFn g_refreshCb = NULL;

static LobbyPendingItem           g_cbQueue[LOBBY_CB_QUEUE_CAP];
static int                        g_cbQueueCount = 0;

static BOOL CALLBACK InitLobbyCsCallback(PINIT_ONCE initOnce, PVOID param, PVOID* ctx)
{
    (void)initOnce; (void)param; (void)ctx;
    InitializeCriticalSection(&g_lobbyCs);
    return TRUE;
}

static void EnsureLobbyCs(void)
{
    InitOnceExecuteOnce(&g_lobbyOnce, InitLobbyCsCallback, NULL, NULL);
}

static void TrimWhitespaceInPlace(char* buf)
{
    if (!buf || !buf[0]) return;
    char* s = buf;
    while (*s == ' ' || *s == '\t' || *s == '\r' || *s == '\n') s++;
    size_t len = strlen(s);
    while (len > 0 && (s[len - 1] == ' ' || s[len - 1] == '\t' || s[len - 1] == '\r' || s[len - 1] == '\n')) {
        s[--len] = '\0';
    }
    if (s != buf) {
        memmove(buf, s, len + 1);
    }
}

static void AppendJsonEscaped(char* out, size_t cap, size_t* pos, const char* raw)
{
    if (!raw) return;
    for (size_t i = 0; raw[i] != '\0' && *pos + 4 < cap; i++) {
        unsigned char c = (unsigned char)raw[i];
        if (c == '"' || c == '\\') {
            out[(*pos)++] = '\\';
            out[(*pos)++] = (char)c;
        } else if (c >= 0x20) {
            out[(*pos)++] = (char)c;
        }
    }
    out[*pos] = '\0';
}

static int IsSaveIdDraftedLocked(unsigned long long saveId)
{
    for (int i = 0; i < g_p1Count; i++)
        if (g_p1Squad[i].saveId == saveId) return 1;
    for (int i = 0; i < g_p2Count; i++)
        if (g_p2Squad[i].saveId == saveId) return 2;
    return 0;
}

static void PushPendingLocked(LobbyPendingKind kind, const char* payload)
{
    if (g_cbQueueCount >= LOBBY_CB_QUEUE_CAP) return;
    char* copy = NULL;
    if (payload) {
        size_t len = strlen(payload);
        copy = (char*)malloc(len + 1);
        if (!copy) return;
        memcpy(copy, payload, len + 1);
    }
    g_cbQueue[g_cbQueueCount].kind = kind;
    g_cbQueue[g_cbQueueCount].payload = copy;
    g_cbQueueCount++;
}

/* =========================================================================
 *  Internal Bridge for modthemew_overlay.cpp
 * ========================================================================= */

int MTM_LobbyInternalIsVisible(void)
{
    return (int)InterlockedCompareExchange(&g_lobbyVisible, 0, 0);
}

void MTM_LobbyInternalSetVisible(int visible)
{
    MTM_LobbySetVisible(visible);
}

void MTM_LobbyInternalToggle(void)
{
    MTM_LobbyToggle();
}

const char* MTM_LobbyInternalGetModeLabel(int idx)
{
    if (idx < 0 || idx >= MTM_LOBBY_MODE_COUNT) return kModeLabelsUtf8[0];
    return kModeLabelsUtf8[idx];
}

const char* MTM_LobbyInternalGetModeSlug(int idx)
{
    if (idx < 0 || idx >= MTM_LOBBY_MODE_COUNT) return kModeSlugs[0];
    return kModeSlugs[idx];
}

const char* MTM_LobbyInternalGetArenaLabel(int idx)
{
    if (idx < 0 || idx >= MTM_LOBBY_ARENA_COUNT) return kArenaLabelsUtf8[0];
    return kArenaLabelsUtf8[idx];
}

const char* MTM_LobbyInternalGetArenaSlug(int idx)
{
    if (idx < 0 || idx >= MTM_LOBBY_ARENA_COUNT) return kArenaSlugs[0];
    return kArenaSlugs[idx];
}

void MTM_LobbyInternalCopySnapshot(MTM_LobbySnapshot* outSnap)
{
    if (!outSnap) return;
    EnsureLobbyCs();
    EnterCriticalSection(&g_lobbyCs);
    outSnap->rosterCount = g_rosterCount;
    if (g_rosterCount > 0) {
        memcpy(outSnap->roster, g_roster, (size_t)g_rosterCount * sizeof(MTM_LobbyCat));
    }
    outSnap->p1Count = g_p1Count;
    if (g_p1Count > 0) {
        memcpy(outSnap->p1, g_p1Squad, (size_t)g_p1Count * sizeof(MTM_LobbyCat));
    }
    outSnap->p2Count = g_p2Count;
    if (g_p2Count > 0) {
        memcpy(outSnap->p2, g_p2Squad, (size_t)g_p2Count * sizeof(MTM_LobbyCat));
    }
    strncpy_s(outSnap->statusText, sizeof(outSnap->statusText), g_statusText, _TRUNCATE);
    strncpy_s(outSnap->bannerText, sizeof(outSnap->bannerText), g_bannerText, _TRUNCATE);
    outSnap->bannerKind      = g_bannerKind;
    strncpy_s(outSnap->roomCode, sizeof(outSnap->roomCode), g_roomCode, _TRUNCATE);
    outSnap->roomCodeVersion = g_roomCodeVersion;
    strncpy_s(outSnap->addrText, sizeof(outSnap->addrText), g_addrText, _TRUNCATE);
    outSnap->modeIdx         = g_modeIdx;
    outSnap->arenaIdx        = g_arenaIdx;
    outSnap->isQueued        = g_isQueued;
    LeaveCriticalSection(&g_lobbyCs);
}

void MTM_LobbyInternalSetModeIdx(int modeIdx)
{
    if (modeIdx < 0 || modeIdx >= MTM_LOBBY_MODE_COUNT) return;
    EnsureLobbyCs();
    EnterCriticalSection(&g_lobbyCs);
    g_modeIdx = modeIdx;
    InterlockedIncrement(&g_lobbyStateVersion);
    LeaveCriticalSection(&g_lobbyCs);
}

void MTM_LobbyInternalSetArenaIdx(int arenaIdx)
{
    if (arenaIdx < 0 || arenaIdx >= MTM_LOBBY_ARENA_COUNT) return;
    EnsureLobbyCs();
    EnterCriticalSection(&g_lobbyCs);
    g_arenaIdx = arenaIdx;
    InterlockedIncrement(&g_lobbyStateVersion);
    LeaveCriticalSection(&g_lobbyCs);
}

void MTM_LobbyInternalSetRoomCodeFromUi(const char* roomUtf8)
{
    EnsureLobbyCs();
    EnterCriticalSection(&g_lobbyCs);
    strncpy_s(g_roomCode, sizeof(g_roomCode), roomUtf8 ? roomUtf8 : "", _TRUNCATE);
    InterlockedIncrement(&g_lobbyStateVersion);
    LeaveCriticalSection(&g_lobbyCs);
}

void MTM_LobbyInternalSetAddrFromUi(const char* addrUtf8)
{
    EnsureLobbyCs();
    EnterCriticalSection(&g_lobbyCs);
    strncpy_s(g_addrText, sizeof(g_addrText), addrUtf8 ? addrUtf8 : "", _TRUNCATE);
    InterlockedIncrement(&g_lobbyStateVersion);
    LeaveCriticalSection(&g_lobbyCs);
}

void MTM_LobbyInternalDraftCat(int rosterIndex, int team)
{
    EnsureLobbyCs();
    EnterCriticalSection(&g_lobbyCs);
    if (rosterIndex < 0 || rosterIndex >= g_rosterCount) {
        strncpy_s(g_statusText, sizeof(g_statusText),
            "Select a retired cat from the Roster first.", _TRUNCATE);
    } else {
        MTM_LobbyCat cat = g_roster[rosterIndex];
        int already = IsSaveIdDraftedLocked(cat.saveId);
        if (already != 0) {
            snprintf(g_statusText, sizeof(g_statusText),
                "Cat #%llu is already drafted in P%d Squad.", cat.saveId, already);
        } else if (team == 1) {
            if (g_p1Count >= MTM_LOBBY_MAX_SQUAD) {
                snprintf(g_statusText, sizeof(g_statusText),
                    "P1 Squad is full (%d cats).", MTM_LOBBY_MAX_SQUAD);
            } else {
                g_p1Squad[g_p1Count++] = cat;
                snprintf(g_statusText, sizeof(g_statusText),
                    "Added %s (#%llu) to P1 Squad.", cat.label[0] ? cat.label : "Cat", cat.saveId);
            }
        } else {
            if (g_p2Count >= MTM_LOBBY_MAX_SQUAD) {
                snprintf(g_statusText, sizeof(g_statusText),
                    "P2 Squad is full (%d cats).", MTM_LOBBY_MAX_SQUAD);
            } else {
                g_p2Squad[g_p2Count++] = cat;
                snprintf(g_statusText, sizeof(g_statusText),
                    "Added %s (#%llu) to P2 Squad.", cat.label[0] ? cat.label : "Cat", cat.saveId);
            }
        }
    }
    LeaveCriticalSection(&g_lobbyCs);
}

void MTM_LobbyInternalRemoveFromTeam(int team, int squadIndex)
{
    EnsureLobbyCs();
    EnterCriticalSection(&g_lobbyCs);
    if (team == 1 && squadIndex >= 0 && squadIndex < g_p1Count) {
        for (int i = squadIndex; i + 1 < g_p1Count; i++) g_p1Squad[i] = g_p1Squad[i + 1];
        g_p1Count--;
        strncpy_s(g_statusText, sizeof(g_statusText), "Removed cat from P1 Squad.", _TRUNCATE);
    } else if (team == 2 && squadIndex >= 0 && squadIndex < g_p2Count) {
        for (int i = squadIndex; i + 1 < g_p2Count; i++) g_p2Squad[i] = g_p2Squad[i + 1];
        g_p2Count--;
        strncpy_s(g_statusText, sizeof(g_statusText), "Removed cat from P2 Squad.", _TRUNCATE);
    } else {
        strncpy_s(g_statusText, sizeof(g_statusText),
            "Select a cat in P1 Squad or P2 Squad to remove.", _TRUNCATE);
    }
    LeaveCriticalSection(&g_lobbyCs);
}

void MTM_LobbyInternalClearSquads(void)
{
    EnsureLobbyCs();
    EnterCriticalSection(&g_lobbyCs);
    g_p1Count = 0;
    g_p2Count = 0;
    strncpy_s(g_statusText, sizeof(g_statusText), "Cleared P1 and P2 squads.", _TRUNCATE);
    LeaveCriticalSection(&g_lobbyCs);
}

void MTM_LobbyInternalAutoDraft(int modeIdx)
{
    if (modeIdx < 0 || modeIdx >= MTM_LOBBY_MODE_COUNT) modeIdx = 0;
    int isTournament = (strcmp(kModeSlugs[modeIdx], "tournament_4v4") == 0);
    int targetPerTeam = isTournament ? 4 : 2;

    EnsureLobbyCs();
    EnterCriticalSection(&g_lobbyCs);
    g_p1Count = 0;
    g_p2Count = 0;

    if (g_rosterCount < 2) {
        snprintf(g_statusText, sizeof(g_statusText),
            "Need at least 2 retired cats in roster to auto-draft (have %d).", g_rosterCount);
    } else {
        int maxTotal = targetPerTeam * 2;
        if (maxTotal > g_rosterCount) maxTotal = g_rosterCount;
        for (int i = 0; i < maxTotal; i++) {
            if ((i % 2) == 0 && g_p1Count < targetPerTeam) {
                g_p1Squad[g_p1Count++] = g_roster[i];
            } else if (g_p2Count < targetPerTeam) {
                g_p2Squad[g_p2Count++] = g_roster[i];
            }
        }
        snprintf(g_statusText, sizeof(g_statusText),
            "Auto-drafted %dv%d squads from retired-cat roster.", g_p1Count, g_p2Count);
    }
    InterlockedIncrement(&g_lobbyStateVersion);
    LeaveCriticalSection(&g_lobbyCs);
}

void MTM_LobbyInternalQueueRefresh(void)
{
    EnsureLobbyCs();
    EnterCriticalSection(&g_lobbyCs);
    if (g_refreshCb) {
        strncpy_s(g_statusText, sizeof(g_statusText), "Refreshing retired-cat roster...", _TRUNCATE);
        PushPendingLocked(LOBBY_CB_REFRESH, NULL);
    } else {
        strncpy_s(g_statusText, sizeof(g_statusText), "Roster refresh callback not registered yet.", _TRUNCATE);
    }
    LeaveCriticalSection(&g_lobbyCs);
}

void MTM_LobbyInternalQueueLaunch(
    int         modeIdx,
    int         arenaIdx,
    const char* roomUtf8,
    const char* addrUtf8,
    const char* customStatusMsg)
{
    if (modeIdx < 0 || modeIdx >= MTM_LOBBY_MODE_COUNT) modeIdx = 0;
    if (arenaIdx < 0 || arenaIdx >= MTM_LOBBY_ARENA_COUNT) arenaIdx = 0;

    char addrClean[MTM_LOBBY_ADDR_CAP];
    strncpy_s(addrClean, sizeof(addrClean), addrUtf8 ? addrUtf8 : "", _TRUNCATE);
    TrimWhitespaceInPlace(addrClean);
    if (!addrClean[0]) {
        strncpy_s(addrClean, sizeof(addrClean), "127.0.0.1:19450", _TRUNCATE);
    }

    char roomClean[MTM_LOBBY_ROOM_CAP];
    strncpy_s(roomClean, sizeof(roomClean), roomUtf8 ? roomUtf8 : "", _TRUNCATE);
    TrimWhitespaceInPlace(roomClean);

    /* Convenience fallback: if user selected Online Join Room and typed a short room code
       into the Code / Addr box while leaving Room empty, use that token as roomCode too. */
    if (!roomClean[0] && strcmp(kModeSlugs[modeIdx], "online_join_room") == 0) {
        if (addrClean[0] &&
            !strchr(addrClean, ':') &&
            !strchr(addrClean, '.') &&
            !strchr(addrClean, '/') &&
            strlen(addrClean) <= 16)
        {
            strncpy_s(roomClean, sizeof(roomClean), addrClean, _TRUNCATE);
        }
    }

    unsigned long long p1Ids[MTM_LOBBY_MAX_SQUAD];
    unsigned long long p2Ids[MTM_LOBBY_MAX_SQUAD];
    int p1N = 0, p2N = 0;

    EnsureLobbyCs();
    EnterCriticalSection(&g_lobbyCs);
    g_modeIdx  = modeIdx;
    g_arenaIdx = arenaIdx;
    strncpy_s(g_roomCode, sizeof(g_roomCode), roomClean, _TRUNCATE);
    strncpy_s(g_addrText, sizeof(g_addrText), addrClean, _TRUNCATE);
    p1N = g_p1Count;
    for (int i = 0; i < p1N; i++) p1Ids[i] = g_p1Squad[i].saveId;
    p2N = g_p2Count;
    for (int i = 0; i < p2N; i++) p2Ids[i] = g_p2Squad[i].saveId;

    if (strcmp(kModeSlugs[modeIdx], "online_quickmatch") == 0 ||
        strcmp(kModeSlugs[modeIdx], "online_create_room") == 0 ||
        strcmp(kModeSlugs[modeIdx], "online_join_room") == 0)
    {
        g_isQueued = 1;
    }

    char json[2304];
    size_t pos = 0;
    int n = snprintf(json, sizeof(json),
        "{\"mode\":\"%s\",\"modeLabel\":\"%s\",\"arena\":\"%s\",\"arenaLabel\":\"%s\",\"addr\":\"",
        kModeSlugs[modeIdx], kModeLabelsUtf8[modeIdx],
        kArenaSlugs[arenaIdx], kArenaLabelsUtf8[arenaIdx]);
    if (n > 0) pos = (size_t)n;
    AppendJsonEscaped(json, sizeof(json), &pos, addrClean);

    n = snprintf(json + pos, sizeof(json) - pos, "\",\"roomCode\":\"");
    if (n > 0) pos += (size_t)n;
    AppendJsonEscaped(json, sizeof(json), &pos, roomClean);

    n = snprintf(json + pos, sizeof(json) - pos, "\",\"p1\":[");
    if (n > 0) pos += (size_t)n;
    for (int i = 0; i < p1N && pos + 32 < sizeof(json); i++) {
        n = snprintf(json + pos, sizeof(json) - pos, "%s%llu", (i > 0) ? "," : "", p1Ids[i]);
        if (n > 0) pos += (size_t)n;
    }

    n = snprintf(json + pos, sizeof(json) - pos, "],\"p2\":[");
    if (n > 0) pos += (size_t)n;
    for (int i = 0; i < p2N && pos + 32 < sizeof(json); i++) {
        n = snprintf(json + pos, sizeof(json) - pos, "%s%llu", (i > 0) ? "," : "", p2Ids[i]);
        if (n > 0) pos += (size_t)n;
    }

    snprintf(json + pos, sizeof(json) - pos, "]}");

    if (g_launchCb) {
        strncpy_s(g_statusText, sizeof(g_statusText),
            customStatusMsg ? customStatusMsg : "Launching VS match...", _TRUNCATE);
        PushPendingLocked(LOBBY_CB_LAUNCH, json);
    } else {
        strncpy_s(g_statusText, sizeof(g_statusText),
            "VS launch callback not registered yet (enter game first).", _TRUNCATE);
    }
    LeaveCriticalSection(&g_lobbyCs);
}

void MTM_LobbyInternalQueueAction(const char* actionName, const char* statusMsg)
{
    if (!actionName || !actionName[0]) return;
    EnsureLobbyCs();
    EnterCriticalSection(&g_lobbyCs);
    if (strcmp(actionName, "cancel_queue") == 0) {
        g_isQueued = 0;
    }
    if (g_actionCb) {
        if (statusMsg) {
            strncpy_s(g_statusText, sizeof(g_statusText), statusMsg, _TRUNCATE);
        }
        PushPendingLocked(LOBBY_CB_ACTION, actionName);
    } else {
        strncpy_s(g_statusText, sizeof(g_statusText),
            "VS action callback not registered yet.", _TRUNCATE);
    }
    LeaveCriticalSection(&g_lobbyCs);
}

void MTM_LobbyInternalDrainPendingCallbacks(void)
{
    LobbyPendingItem local[LOBBY_CB_QUEUE_CAP];
    int count = 0;

    EnsureLobbyCs();
    EnterCriticalSection(&g_lobbyCs);
    if (g_cbQueueCount > 0) {
        count = g_cbQueueCount;
        for (int i = 0; i < count; i++) {
            local[i] = g_cbQueue[i];
            g_cbQueue[i].payload = NULL;
        }
        g_cbQueueCount = 0;
    }
    LeaveCriticalSection(&g_lobbyCs);

    for (int i = 0; i < count; i++) {
        if (local[i].kind == LOBBY_CB_LAUNCH) {
            MTM_LobbyLaunchCallbackFn cb = g_launchCb;
            if (cb && local[i].payload) cb(local[i].payload);
        } else if (local[i].kind == LOBBY_CB_ACTION) {
            MTM_LobbyActionCallbackFn cb = g_actionCb;
            if (cb && local[i].payload) cb(local[i].payload);
        } else if (local[i].kind == LOBBY_CB_REFRESH) {
            MTM_LobbyRefreshCallbackFn cb = g_refreshCb;
            if (cb) cb();
        }
        free(local[i].payload);
    }
}

void MTM_LobbyInternalCopyTextToClipboard(HWND ownerHwnd, const char* utf8Text)
{
    if (!utf8Text || !utf8Text[0]) return;
    int wlen = MultiByteToWideChar(CP_UTF8, 0, utf8Text, -1, NULL, 0);
    if (wlen <= 0) return;
    wchar_t* wide = (wchar_t*)malloc((size_t)wlen * sizeof(wchar_t));
    if (!wide) return;
    MultiByteToWideChar(CP_UTF8, 0, utf8Text, -1, wide, wlen);

    size_t byteSize = (size_t)wlen * sizeof(wchar_t);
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
    }
    free(wide);
}

/* =========================================================================
 *  Public C-ABI Exports (All 13 MTM_Lobby* symbols preserved)
 * ========================================================================= */

int __cdecl MTM_LobbyStart(void)
{
    EnsureLobbyCs();
    InterlockedExchange(&g_lobbyStarted, 1);
    MTM_OverlayEnsureHookInstalled();
    return 1;
}

void __cdecl MTM_LobbyStop(void)
{
    EnsureLobbyCs();
    EnterCriticalSection(&g_lobbyCs);
    for (int i = 0; i < g_cbQueueCount; i++) {
        free(g_cbQueue[i].payload);
        g_cbQueue[i].payload = NULL;
    }
    g_cbQueueCount = 0;
    LeaveCriticalSection(&g_lobbyCs);

    InterlockedExchange(&g_lobbyVisible, 0);
    InterlockedExchange(&g_lobbyStarted, 0);
}

void __cdecl MTM_LobbySetVisible(int visible)
{
    if (visible && !InterlockedCompareExchange(&g_lobbyStarted, 0, 0)) {
        MTM_LobbyStart();
    }
    InterlockedExchange(&g_lobbyVisible, visible ? 1 : 0);
    InterlockedIncrement(&g_lobbyStateVersion);
}

void __cdecl MTM_LobbyToggle(void)
{
    if (!InterlockedCompareExchange(&g_lobbyStarted, 0, 0)) {
        MTM_LobbyStart();
    }
    EnsureLobbyCs();
    EnterCriticalSection(&g_lobbyCs);
    LONG cur = InterlockedCompareExchange(&g_lobbyVisible, 0, 0);
    InterlockedExchange(&g_lobbyVisible, cur ? 0 : 1);
    InterlockedIncrement(&g_lobbyStateVersion);
    LeaveCriticalSection(&g_lobbyCs);
}

int __cdecl MTM_LobbyIsVisible(void)
{
    return (int)InterlockedCompareExchange(&g_lobbyVisible, 0, 0);
}

void __cdecl MTM_LobbyClearRoster(void)
{
    EnsureLobbyCs();
    EnterCriticalSection(&g_lobbyCs);
    g_rosterCount = 0;
    InterlockedIncrement(&g_lobbyStateVersion);
    LeaveCriticalSection(&g_lobbyCs);
}

void __cdecl MTM_LobbyAddCat(unsigned long long saveId, const char* label)
{
    EnsureLobbyCs();
    EnterCriticalSection(&g_lobbyCs);
    int updated = 0;
    for (int i = 0; i < g_rosterCount; i++) {
        if (g_roster[i].saveId == saveId) {
            strncpy_s(g_roster[i].label, sizeof(g_roster[i].label), label ? label : "", _TRUNCATE);
            updated = 1;
            break;
        }
    }
    if (!updated && g_rosterCount < MTM_LOBBY_MAX_ROSTER) {
        MTM_LobbyCat* e = &g_roster[g_rosterCount++];
        e->saveId = saveId;
        strncpy_s(e->label, sizeof(e->label), label ? label : "", _TRUNCATE);
    }
    InterlockedIncrement(&g_lobbyStateVersion);
    LeaveCriticalSection(&g_lobbyCs);
}

void __cdecl MTM_LobbySetStatus(const char* utf8Status)
{
    if (!utf8Status) utf8Status = "";
    EnsureLobbyCs();
    EnterCriticalSection(&g_lobbyCs);
    strncpy_s(g_statusText, sizeof(g_statusText), utf8Status, _TRUNCATE);
    InterlockedIncrement(&g_lobbyStateVersion);
    LeaveCriticalSection(&g_lobbyCs);
}

void __cdecl MTM_LobbySetBanner(const char* utf8Text, int highlightKind)
{
    if (!utf8Text) utf8Text = "";
    if (highlightKind < MTM_LOBBY_BANNER_NONE) highlightKind = MTM_LOBBY_BANNER_NONE;
    if (highlightKind > MTM_LOBBY_BANNER_MATCH_ALERT) highlightKind = MTM_LOBBY_BANNER_MATCH_ALERT;

    EnsureLobbyCs();
    EnterCriticalSection(&g_lobbyCs);
    strncpy_s(g_bannerText, sizeof(g_bannerText), utf8Text, _TRUNCATE);
    g_bannerKind = highlightKind;
    InterlockedIncrement(&g_lobbyStateVersion);
    LeaveCriticalSection(&g_lobbyCs);
}

void __cdecl MTM_LobbySetRoomCode(const char* utf8Code)
{
    char clean[MTM_LOBBY_ROOM_CAP];
    strncpy_s(clean, sizeof(clean), utf8Code ? utf8Code : "", _TRUNCATE);
    TrimWhitespaceInPlace(clean);

    EnsureLobbyCs();
    EnterCriticalSection(&g_lobbyCs);
    strncpy_s(g_roomCode, sizeof(g_roomCode), clean, _TRUNCATE);
    g_roomCodeVersion++;
    InterlockedIncrement(&g_lobbyStateVersion);
    LeaveCriticalSection(&g_lobbyCs);
}

unsigned int MTM_LobbyInternalGetStateVersion(void)
{
    return (unsigned int)InterlockedCompareExchange(&g_lobbyStateVersion, 0, 0);
}

static void AppendCatArrayJson(char* out, size_t cap, size_t* pos, const MTM_LobbyCat* arr, int count)
{
    if (*pos + 2 >= cap) return;
    out[(*pos)++] = '[';
    for (int i = 0; i < count && *pos + 48 < cap; i++) {
        if (i > 0) out[(*pos)++] = ',';
        int n = snprintf(out + *pos, cap - *pos, "{\"id\":%llu,\"label\":\"", arr[i].saveId);
        if (n > 0) *pos += (size_t)n;
        AppendJsonEscaped(out, cap, pos, arr[i].label);
        if (*pos + 3 < cap) {
            out[(*pos)++] = '"';
            out[(*pos)++] = '}';
        }
    }
    if (*pos + 2 < cap) out[(*pos)++] = ']';
    out[*pos] = '\0';
}

int MTM_LobbyInternalHandleSwfCommand(
    HWND        ownerHwnd,
    const char* cmdUtf8,
    const char* argUtf8,
    char*       outBuf,
    int         outCap)
{
    if (outBuf && outCap > 0) outBuf[0] = '\0';
    if (!cmdUtf8 || !cmdUtf8[0]) return MTM_ERR_INVALID_ARG;
    const char* arg = argUtf8 ? argUtf8 : "";

    if (strcmp(cmdUtf8, "version") == 0) {
        if (outBuf && outCap > 0) {
            snprintf(outBuf, (size_t)outCap, "%u:%d",
                MTM_LobbyInternalGetStateVersion(), MTM_LobbyInternalIsVisible());
        }
        return MTM_OK;
    }

    if (strcmp(cmdUtf8, "snapshot") == 0) {
        if (!outBuf || outCap < 64) return MTM_ERR_INVALID_ARG;
        EnsureLobbyCs();
        EnterCriticalSection(&g_lobbyCs);
        size_t pos = 0;
        size_t cap = (size_t)outCap;
        int n = snprintf(outBuf, cap,
            "{\"version\":%u,\"visible\":%s,\"modeIdx\":%d,\"arenaIdx\":%d,\"bannerKind\":%d,\"isQueued\":%s,\"roomCodeVersion\":%u,\"modeLabel\":\"",
            (unsigned int)InterlockedCompareExchange(&g_lobbyStateVersion, 0, 0),
            MTM_LobbyInternalIsVisible() ? "true" : "false",
            g_modeIdx, g_arenaIdx, g_bannerKind,
            g_isQueued ? "true" : "false", g_roomCodeVersion);
        if (n > 0) pos = (size_t)n;
        AppendJsonEscaped(outBuf, cap, &pos, MTM_LobbyInternalGetModeLabel(g_modeIdx));
        n = snprintf(outBuf + pos, cap - pos, "\",\"arenaLabel\":\"");
        if (n > 0) pos += (size_t)n;
        AppendJsonEscaped(outBuf, cap, &pos, MTM_LobbyInternalGetArenaLabel(g_arenaIdx));
        n = snprintf(outBuf + pos, cap - pos, "\",\"status\":\"");
        if (n > 0) pos += (size_t)n;
        AppendJsonEscaped(outBuf, cap, &pos, g_statusText);
        n = snprintf(outBuf + pos, cap - pos, "\",\"banner\":\"");
        if (n > 0) pos += (size_t)n;
        AppendJsonEscaped(outBuf, cap, &pos, g_bannerText);
        n = snprintf(outBuf + pos, cap - pos, "\",\"roomCode\":\"");
        if (n > 0) pos += (size_t)n;
        AppendJsonEscaped(outBuf, cap, &pos, g_roomCode);
        n = snprintf(outBuf + pos, cap - pos, "\",\"addr\":\"");
        if (n > 0) pos += (size_t)n;
        AppendJsonEscaped(outBuf, cap, &pos, g_addrText);
        n = snprintf(outBuf + pos, cap - pos, "\",\"roster\":");
        if (n > 0) pos += (size_t)n;
        AppendCatArrayJson(outBuf, cap, &pos, g_roster, g_rosterCount);
        n = snprintf(outBuf + pos, cap - pos, ",\"p1\":");
        if (n > 0) pos += (size_t)n;
        AppendCatArrayJson(outBuf, cap, &pos, g_p1Squad, g_p1Count);
        n = snprintf(outBuf + pos, cap - pos, ",\"p2\":");
        if (n > 0) pos += (size_t)n;
        AppendCatArrayJson(outBuf, cap, &pos, g_p2Squad, g_p2Count);
        if (pos + 2 < cap) {
            outBuf[pos++] = '}';
            outBuf[pos] = '\0';
        }
        LeaveCriticalSection(&g_lobbyCs);
        return MTM_OK;
    }

    if (strcmp(cmdUtf8, "set_mode") == 0) {
        MTM_LobbyInternalSetModeIdx(atoi(arg));
        return MTM_OK;
    }
    if (strcmp(cmdUtf8, "set_arena") == 0) {
        MTM_LobbyInternalSetArenaIdx(atoi(arg));
        return MTM_OK;
    }
    if (strcmp(cmdUtf8, "set_room_code") == 0) {
        MTM_LobbyInternalSetRoomCodeFromUi(arg);
        return MTM_OK;
    }
    if (strcmp(cmdUtf8, "set_addr") == 0) {
        MTM_LobbyInternalSetAddrFromUi(arg);
        return MTM_OK;
    }
    if (strcmp(cmdUtf8, "draft_p1") == 0) {
        MTM_LobbyInternalDraftCat(atoi(arg), 1);
        InterlockedIncrement(&g_lobbyStateVersion);
        return MTM_OK;
    }
    if (strcmp(cmdUtf8, "draft_p2") == 0) {
        MTM_LobbyInternalDraftCat(atoi(arg), 2);
        InterlockedIncrement(&g_lobbyStateVersion);
        return MTM_OK;
    }
    if (strcmp(cmdUtf8, "remove_p1") == 0) {
        MTM_LobbyInternalRemoveFromTeam(1, atoi(arg));
        InterlockedIncrement(&g_lobbyStateVersion);
        return MTM_OK;
    }
    if (strcmp(cmdUtf8, "remove_p2") == 0) {
        MTM_LobbyInternalRemoveFromTeam(2, atoi(arg));
        InterlockedIncrement(&g_lobbyStateVersion);
        return MTM_OK;
    }
    if (strcmp(cmdUtf8, "clear_squads") == 0) {
        MTM_LobbyInternalClearSquads();
        InterlockedIncrement(&g_lobbyStateVersion);
        return MTM_OK;
    }
    if (strcmp(cmdUtf8, "auto_draft") == 0) {
        MTM_LobbyInternalAutoDraft(g_modeIdx);
        return MTM_OK;
    }
    if (strcmp(cmdUtf8, "refresh") == 0) {
        MTM_LobbyInternalQueueRefresh();
        MTM_LobbyInternalDrainPendingCallbacks();
        InterlockedIncrement(&g_lobbyStateVersion);
        return MTM_OK;
    }
    if (strcmp(cmdUtf8, "launch") == 0) {
        int useMode = (arg[0] != '\0') ? atoi(arg) : g_modeIdx;
        if (useMode < 0 || useMode >= MTM_LOBBY_MODE_COUNT) useMode = g_modeIdx;
        char roomCopy[MTM_LOBBY_ROOM_CAP];
        char addrCopy[MTM_LOBBY_ADDR_CAP];
        int arenaCopy = 0;
        EnsureLobbyCs();
        EnterCriticalSection(&g_lobbyCs);
        strncpy_s(roomCopy, sizeof(roomCopy), g_roomCode, _TRUNCATE);
        strncpy_s(addrCopy, sizeof(addrCopy), g_addrText, _TRUNCATE);
        arenaCopy = g_arenaIdx;
        LeaveCriticalSection(&g_lobbyCs);
        MTM_LobbyInternalQueueLaunch(useMode, arenaCopy, roomCopy, addrCopy, NULL);
        MTM_LobbyInternalDrainPendingCallbacks();
        InterlockedIncrement(&g_lobbyStateVersion);
        return MTM_OK;
    }
    if (strcmp(cmdUtf8, "action") == 0) {
        MTM_LobbyInternalQueueAction(arg, NULL);
        MTM_LobbyInternalDrainPendingCallbacks();
        InterlockedIncrement(&g_lobbyStateVersion);
        return MTM_OK;
    }
    if (strcmp(cmdUtf8, "copy_clipboard") == 0) {
        const char* toCopy = arg;
        char roomCopy[MTM_LOBBY_ROOM_CAP];
        if (!toCopy[0]) {
            EnsureLobbyCs();
            EnterCriticalSection(&g_lobbyCs);
            strncpy_s(roomCopy, sizeof(roomCopy), g_roomCode, _TRUNCATE);
            LeaveCriticalSection(&g_lobbyCs);
            toCopy = roomCopy;
        }
        if (toCopy[0]) {
            MTM_LobbyInternalCopyTextToClipboard(ownerHwnd, toCopy);
        }
        return MTM_OK;
    }
    if (strcmp(cmdUtf8, "set_visible") == 0) {
        MTM_LobbySetVisible(atoi(arg) != 0 ? 1 : 0);
        return MTM_OK;
    }
    if (strcmp(cmdUtf8, "drain_callbacks") == 0) {
        MTM_LobbyInternalDrainPendingCallbacks();
        return MTM_OK;
    }

    return MTM_ERR_NOT_FOUND;
}

void __cdecl MTM_LobbySetLaunchCallback(MTM_LobbyLaunchCallbackFn cb)
{
    g_launchCb = cb;
}

void __cdecl MTM_LobbySetActionCallback(MTM_LobbyActionCallbackFn cb)
{
    g_actionCb = cb;
}

void __cdecl MTM_LobbySetRefreshCallback(MTM_LobbyRefreshCallbackFn cb)
{
    g_refreshCb = cb;
}
