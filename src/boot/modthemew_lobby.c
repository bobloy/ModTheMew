/*
 * modthemew_lobby.c — Native Win32 Retired-Cat VS Draft, Online Matchmaking &
 * Match Lobby window hosted inside ModTheMewBoot.dll.
 *
 * Toggle with F9 in-game, via the "VS Lobby" button in the F8 HUD, or from C#/Lua
 * via MTM_LobbyToggle() / MTM_LobbySetVisible().
 * Supports local Hotseat, Online Internet Matchmaking (Quick Match, Create Room,
 * Join Room), Direct TCP Host/Join, 4v4 AI Tournament, and color-highlighted
 * Victory / Match Alert banners (`MTM_LobbySetBanner`).
 * Runs on its own dedicated Win32 message-loop thread with thread-safe C backing
 * state and zero OpenGL/DirectX/SWF state interference.
 */
#define WIN32_LEAN_AND_MEAN
#define MTM_BOOT_BUILD 1
#include <windows.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "modthemew_api.h"

#define IDC_LOBBY_ROSTER_LIST      201
#define IDC_LOBBY_P1_LIST          202
#define IDC_LOBBY_P2_LIST          203
#define IDC_LOBBY_REFRESH_BTN      204
#define IDC_LOBBY_ADD_P1_BTN       205
#define IDC_LOBBY_ADD_P2_BTN       206
#define IDC_LOBBY_AUTODRAFT_BTN    207
#define IDC_LOBBY_REMOVE_BTN       208
#define IDC_LOBBY_CLEAR_SQUADS     209
#define IDC_LOBBY_MODE_COMBO       210
#define IDC_LOBBY_ADDR_EDIT        211
#define IDC_LOBBY_LAUNCH_BTN       212
#define IDC_LOBBY_REMATCH_BTN      213
#define IDC_LOBBY_CLEAR_ARENA_BTN  214
#define IDC_LOBBY_STATUS_BAR       215
#define IDC_LOBBY_ARENA_COMBO      216
#define IDC_LOBBY_ROOM_EDIT        217
#define IDC_LOBBY_FIND_MATCH_BTN   218
#define IDC_LOBBY_CREATE_ROOM_BTN  219
#define IDC_LOBBY_CANCEL_QUEUE_BTN 220
#define IDC_LOBBY_BANNER_BAR       221

#define WM_MTM_LOBBY_SYNC_ROSTER   (WM_APP + 20)
#define WM_MTM_LOBBY_SYNC_STATUS   (WM_APP + 21)
#define WM_MTM_LOBBY_VIS           (WM_APP + 22)
#define WM_MTM_LOBBY_QUIT          (WM_APP + 23)
#define WM_MTM_LOBBY_SYNC_BANNER   (WM_APP + 24)
#define WM_MTM_LOBBY_SYNC_ROOM     (WM_APP + 25)
#define IDT_F9_POLL                2

#define MAX_ROSTER_CATS            512
#define MAX_SQUAD_CATS             16
#define CAT_LABEL_CAP              192
#define LOBBY_STATUS_CAP           512
#define LOBBY_BANNER_CAP           512
#define LOBBY_ADDR_CAP             192
#define LOBBY_ROOM_CAP             64
#define LOBBY_MODE_COUNT           7
#define LOBBY_ARENA_COUNT          3

typedef struct LobbyCatEntry {
    unsigned long long saveId;
    char               label[CAT_LABEL_CAP];
} LobbyCatEntry;

static const char* const kModeSlugs[LOBBY_MODE_COUNT] = {
    "hotseat_1v1",
    "online_quickmatch",
    "online_create_room",
    "online_join_room",
    "online_host",
    "online_join",
    "tournament_4v4"
};

static const char* const kModeLabelsUtf8[LOBBY_MODE_COUNT] = {
    "Hotseat 1v1",
    "Online Quick Match",
    "Online Create Room",
    "Online Join Room",
    "Online Direct TCP Host",
    "Online Direct TCP Join",
    "4v4 AI Tournament"
};

static const wchar_t* const kModeLabelsWide[LOBBY_MODE_COUNT] = {
    L"Hotseat 1v1",
    L"Online Quick Match",
    L"Online Create Room",
    L"Online Join Room",
    L"Online Direct TCP Host",
    L"Online Direct TCP Join",
    L"4v4 AI Tournament"
};

static const char* const kArenaSlugs[LOBBY_ARENA_COUNT] = {
    "open_pit",
    "four_pillars",
    "twin_bridges"
};

static const char* const kArenaLabelsUtf8[LOBBY_ARENA_COUNT] = {
    "Open Pit (10x10)",
    "Four Pillars (10x10)",
    "Twin Bridges (10x10)"
};

static const wchar_t* const kArenaLabelsWide[LOBBY_ARENA_COUNT] = {
    L"Open Pit (10x10)",
    L"Four Pillars (10x10)",
    L"Twin Bridges (10x10)"
};

static INIT_ONCE                  g_lobbyOnce = INIT_ONCE_STATIC_INIT;
static CRITICAL_SECTION           g_lobbyCs;
static volatile LONG              g_lobbyStarted = 0;
static volatile LONG              g_lobbyVisible = 0;
static HANDLE                     g_lobbyThread = NULL;
static HANDLE                     g_lobbyReadyEvent = NULL;

static HWND                       g_lobbyHwnd = NULL;
static HWND                       g_hRosterHdr = NULL;
static HWND                       g_hP1Hdr = NULL;
static HWND                       g_hP2Hdr = NULL;
static HWND                       g_hRosterList = NULL;
static HWND                       g_hP1List = NULL;
static HWND                       g_hP2List = NULL;
static HWND                       g_hRefreshBtn = NULL;
static HWND                       g_hAddP1Btn = NULL;
static HWND                       g_hAddP2Btn = NULL;
static HWND                       g_hAutoDraftBtn = NULL;
static HWND                       g_hRemoveBtn = NULL;
static HWND                       g_hClearSquadsBtn = NULL;
static HWND                       g_hModeLbl = NULL;
static HWND                       g_hModeCombo = NULL;
static HWND                       g_hArenaLbl = NULL;
static HWND                       g_hArenaCombo = NULL;
static HWND                       g_hRoomLbl = NULL;
static HWND                       g_hRoomEdit = NULL;
static HWND                       g_hAddrLbl = NULL;
static HWND                       g_hAddrEdit = NULL;
static HWND                       g_hBannerBar = NULL;
static HWND                       g_hLaunchBtn = NULL;
static HWND                       g_hRematchBtn = NULL;
static HWND                       g_hClearArenaBtn = NULL;
static HWND                       g_hFindMatchBtn = NULL;
static HWND                       g_hCreateRoomBtn = NULL;
static HWND                       g_hCancelQueueBtn = NULL;
static HWND                       g_hStatusBar = NULL;

static WNDPROC                    g_origRoomEditProc = NULL;
static WNDPROC                    g_origAddrEditProc = NULL;

static HFONT                      g_lobbyFont = NULL;
static HFONT                      g_lobbyBoldFont = NULL;
static HFONT                      g_lobbyBannerFont = NULL;
static HBRUSH                     g_lobbyBgBrush = NULL;
static HBRUSH                     g_lobbyPanelBrush = NULL;
static HBRUSH                     g_lobbyBarBrush = NULL;
static HBRUSH                     g_lobbyBannerNeutralBrush = NULL;
static HBRUSH                     g_lobbyBannerP1Brush = NULL;
static HBRUSH                     g_lobbyBannerP2Brush = NULL;
static HBRUSH                     g_lobbyBannerAlertBrush = NULL;

static LobbyCatEntry              g_roster[MAX_ROSTER_CATS];
static int                        g_rosterCount = 0;
static LobbyCatEntry              g_p1Squad[MAX_SQUAD_CATS];
static int                        g_p1Count = 0;
static LobbyCatEntry              g_p2Squad[MAX_SQUAD_CATS];
static int                        g_p2Count = 0;
static char                       g_statusText[LOBBY_STATUS_CAP] =
    "Draft retired cats into P1 and P2 squads, or click Auto-Draft / Find Match.";
static char                       g_bannerText[LOBBY_BANNER_CAP] = "";
static int                        g_bannerKind = MTM_LOBBY_BANNER_NONE;
static char                       g_roomCode[LOBBY_ROOM_CAP] = "";
static int                        g_isQueued = 0;

static MTM_LobbyLaunchCallbackFn  g_launchCb = NULL;
static MTM_LobbyActionCallbackFn  g_actionCb = NULL;
static MTM_LobbyRefreshCallbackFn g_refreshCb = NULL;
static int                        g_f9WasDown = 0;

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

static wchar_t* LobbyUtf8ToWideAlloc(const char* utf8)
{
    if (!utf8) utf8 = "";
    int n = MultiByteToWideChar(CP_UTF8, 0, utf8, -1, NULL, 0);
    if (n <= 0) return NULL;
    wchar_t* w = (wchar_t*)malloc((size_t)n * sizeof(wchar_t));
    if (!w) return NULL;
    MultiByteToWideChar(CP_UTF8, 0, utf8, -1, w, n);
    return w;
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

static int IsBannerActive(void)
{
    int active = 0;
    EnsureLobbyCs();
    EnterCriticalSection(&g_lobbyCs);
    active = (g_bannerText[0] != '\0') ? 1 : 0;
    LeaveCriticalSection(&g_lobbyCs);
    return active;
}

static LRESULT CALLBACK LobbyEditCtrlASubclassProc(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp)
{
    WNDPROC orig = (hwnd == g_hRoomEdit) ? g_origRoomEditProc : g_origAddrEditProc;
    int ctrlDown = ((GetKeyState(VK_CONTROL) & 0x8000) != 0) ||
                   ((GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0);
    if (msg == WM_KEYDOWN && (wp == 'A' || wp == 'a') && ctrlDown) {
        SendMessageW(hwnd, EM_SETSEL, 0, (LPARAM)-1);
        return 0;
    }
    if (msg == WM_CHAR && wp == 1 && ctrlDown) {
        return 0;
    }
    return orig ? CallWindowProcW(orig, hwnd, msg, wp, lp) : DefWindowProcW(hwnd, msg, wp, lp);
}

static void LayoutLobbyControls(HWND hwnd)
{
    RECT rc;
    GetClientRect(hwnd, &rc);
    int w = rc.right - rc.left;
    int h = rc.bottom - rc.top;
    int pad = 10;
    int gap = 8;
    int btnGap = 6;

    int hdrH = 18;
    int draftBtnH = 26;
    int settingsH = 26;
    int bannerVis = IsBannerActive();
    int bannerH = bannerVis ? 34 : 0;
    int actionBtnH = 30;
    int barH = 24;

    int barY      = h - barH - 6;
    int actionY   = barY - actionBtnH - 8;
    int bannerY   = bannerVis ? (actionY - bannerH - 8) : actionY;
    int settingsY = (bannerVis ? bannerY : actionY) - settingsH - 8;
    int draftBtnY = settingsY - draftBtnH - 10;
    int listY     = pad + hdrH + 4;
    int listH     = draftBtnY - listY - 6;
    if (listH < 60) listH = 60;

    int usableW = w - pad * 2 - gap * 2;
    if (usableW < 300) usableW = 300;
    int colRosterW = (usableW * 42) / 100;
    int colP1W     = (usableW - colRosterW) / 2;
    int colP2W     = usableW - colRosterW - colP1W;

    int xRoster = pad;
    int xP1     = xRoster + colRosterW + gap;
    int xP2     = xP1 + colP1W + gap;

    if (g_hRosterHdr)  MoveWindow(g_hRosterHdr, xRoster, pad, colRosterW, hdrH, TRUE);
    if (g_hP1Hdr)      MoveWindow(g_hP1Hdr, xP1, pad, colP1W, hdrH, TRUE);
    if (g_hP2Hdr)      MoveWindow(g_hP2Hdr, xP2, pad, colP2W, hdrH, TRUE);

    if (g_hRosterList) MoveWindow(g_hRosterList, xRoster, listY, colRosterW, listH, TRUE);
    if (g_hP1List)     MoveWindow(g_hP1List, xP1, listY, colP1W, listH, TRUE);
    if (g_hP2List)     MoveWindow(g_hP2List, xP2, listY, colP2W, listH, TRUE);

    /* Left draft buttons under Roster */
    int refreshW = 112;
    int addBtnW  = (colRosterW - refreshW - gap * 2) / 2;
    if (addBtnW < 54) addBtnW = 54;
    if (g_hRefreshBtn) MoveWindow(g_hRefreshBtn, xRoster, draftBtnY, refreshW, draftBtnH, TRUE);
    if (g_hAddP1Btn)   MoveWindow(g_hAddP1Btn, xRoster + refreshW + gap, draftBtnY, addBtnW, draftBtnH, TRUE);
    if (g_hAddP2Btn)   MoveWindow(g_hAddP2Btn, xRoster + refreshW + gap * 2 + addBtnW, draftBtnY, addBtnW, draftBtnH, TRUE);

    /* Right squad buttons under P1/P2 columns */
    int squadsTotalW = colP1W + gap + colP2W;
    int autoW  = 124;
    int remW   = (squadsTotalW - autoW - gap * 2) / 2;
    int clrSqW = squadsTotalW - autoW - remW - gap * 2;
    if (remW < 60) remW = 60;
    if (clrSqW < 70) clrSqW = 70;
    if (g_hAutoDraftBtn)   MoveWindow(g_hAutoDraftBtn, xP1, draftBtnY, autoW, draftBtnH, TRUE);
    if (g_hRemoveBtn)      MoveWindow(g_hRemoveBtn, xP1 + autoW + gap, draftBtnY, remW, draftBtnH, TRUE);
    if (g_hClearSquadsBtn) MoveWindow(g_hClearSquadsBtn, xP1 + autoW + gap * 2 + remW, draftBtnY, clrSqW, draftBtnH, TRUE);

    /* Match settings row: Mode dropdown + Arena dropdown + Room code + Code / Addr */
    int modeLblW  = 42;
    int comboW    = 182;
    int arenaLblW = 46;
    int arenaCmbW = 156;
    int roomLblW  = 42;
    int roomEdW   = 82;
    int addrLblW  = 84;

    int xCombo    = pad + modeLblW + 4;
    int xArenaLbl = xCombo + comboW + 8;
    int xArenaCmb = xArenaLbl + arenaLblW + 4;
    int xRoomLbl  = xArenaCmb + arenaCmbW + 8;
    int xRoomEd   = xRoomLbl + roomLblW + 4;
    int xAddrLbl  = xRoomEd + roomEdW + 8;
    int xAddrEd   = xAddrLbl + addrLblW + 4;
    int addrEdW   = w - pad - xAddrEd;
    if (addrEdW < 90) addrEdW = 90;

    if (g_hModeLbl)    MoveWindow(g_hModeLbl, pad, settingsY + 4, modeLblW, settingsH - 4, TRUE);
    if (g_hModeCombo)  MoveWindow(g_hModeCombo, xCombo, settingsY, comboW, 220, TRUE);
    if (g_hArenaLbl)   MoveWindow(g_hArenaLbl, xArenaLbl, settingsY + 4, arenaLblW, settingsH - 4, TRUE);
    if (g_hArenaCombo) MoveWindow(g_hArenaCombo, xArenaCmb, settingsY, arenaCmbW, 140, TRUE);
    if (g_hRoomLbl)    MoveWindow(g_hRoomLbl, xRoomLbl, settingsY + 4, roomLblW, settingsH - 4, TRUE);
    if (g_hRoomEdit)   MoveWindow(g_hRoomEdit, xRoomEd, settingsY, roomEdW, settingsH, TRUE);
    if (g_hAddrLbl)    MoveWindow(g_hAddrLbl, xAddrLbl, settingsY + 4, addrLblW, settingsH - 4, TRUE);
    if (g_hAddrEdit)   MoveWindow(g_hAddrEdit, xAddrEd, settingsY, addrEdW, settingsH, TRUE);

    /* Prominent Victory / Match Alert Banner right above Rematch & Action buttons */
    if (g_hBannerBar) {
        if (bannerVis) {
            MoveWindow(g_hBannerBar, pad, bannerY, w - pad * 2, bannerH, TRUE);
            ShowWindow(g_hBannerBar, SW_SHOWNOACTIVATE);
        } else {
            ShowWindow(g_hBannerBar, SW_HIDE);
        }
    }

    /* Action & Online Matchmaking buttons row */
    int launchW  = 154;
    int rematchW = 98;
    int clearArW = 104;
    int findW    = 104;
    int createW  = 108;
    int cancelW  = 108;

    int xLaunch  = pad;
    int xRematch = xLaunch + launchW + btnGap;
    int xClearAr = xRematch + rematchW + btnGap;
    int xFind    = xClearAr + clearArW + 14;
    int xCreate  = xFind + findW + btnGap;
    int xCancel  = xCreate + createW + btnGap;

    if (g_hLaunchBtn)      MoveWindow(g_hLaunchBtn, xLaunch, actionY, launchW, actionBtnH, TRUE);
    if (g_hRematchBtn)     MoveWindow(g_hRematchBtn, xRematch, actionY, rematchW, actionBtnH, TRUE);
    if (g_hClearArenaBtn)  MoveWindow(g_hClearArenaBtn, xClearAr, actionY, clearArW, actionBtnH, TRUE);
    if (g_hFindMatchBtn)   MoveWindow(g_hFindMatchBtn, xFind, actionY, findW, actionBtnH, TRUE);
    if (g_hCreateRoomBtn)  MoveWindow(g_hCreateRoomBtn, xCreate, actionY, createW, actionBtnH, TRUE);
    if (g_hCancelQueueBtn) MoveWindow(g_hCancelQueueBtn, xCancel, actionY, cancelW, actionBtnH, TRUE);

    if (g_hStatusBar) MoveWindow(g_hStatusBar, pad, barY, w - pad * 2, barH, TRUE);
}

static void PopulateListBoxFromEntries(HWND hList, const LobbyCatEntry* entries, int count)
{
    if (!hList) return;
    int prevSel = (int)SendMessageW(hList, LB_GETCURSEL, 0, 0);
    SendMessageW(hList, LB_RESETCONTENT, 0, 0);
    for (int i = 0; i < count; i++) {
        char formatted[CAT_LABEL_CAP + 32];
        if (entries[i].label[0]) {
            snprintf(formatted, sizeof(formatted), "%s  [#%llu]", entries[i].label, entries[i].saveId);
        } else {
            snprintf(formatted, sizeof(formatted), "Cat #%llu", entries[i].saveId);
        }
        wchar_t* w = LobbyUtf8ToWideAlloc(formatted);
        if (w) {
            SendMessageW(hList, LB_ADDSTRING, 0, (LPARAM)w);
            free(w);
        }
    }
    if (count > 0) {
        if (prevSel < 0) prevSel = 0;
        if (prevSel >= count) prevSel = count - 1;
        SendMessageW(hList, LB_SETCURSEL, (WPARAM)prevSel, 0);
    }
}

static void RefreshLobbyStatusControl(void)
{
    if (!g_hStatusBar) return;
    char copy[LOBBY_STATUS_CAP];
    EnsureLobbyCs();
    EnterCriticalSection(&g_lobbyCs);
    memcpy(copy, g_statusText, sizeof(copy));
    LeaveCriticalSection(&g_lobbyCs);

    char full[LOBBY_STATUS_CAP + 32];
    snprintf(full, sizeof(full), " %s", copy);
    wchar_t* w = LobbyUtf8ToWideAlloc(full);
    if (w) {
        SetWindowTextW(g_hStatusBar, w);
        InvalidateRect(g_hStatusBar, NULL, TRUE);
        free(w);
    }
}

static void RefreshLobbyBannerControl(void)
{
    if (!g_hBannerBar || !g_lobbyHwnd) return;
    char copy[LOBBY_BANNER_CAP];
    EnsureLobbyCs();
    EnterCriticalSection(&g_lobbyCs);
    memcpy(copy, g_bannerText, sizeof(copy));
    LeaveCriticalSection(&g_lobbyCs);

    wchar_t* w = LobbyUtf8ToWideAlloc(copy);
    if (w) {
        SetWindowTextW(g_hBannerBar, w);
        free(w);
    }
    LayoutLobbyControls(g_lobbyHwnd);
    InvalidateRect(g_hBannerBar, NULL, TRUE);
    InvalidateRect(g_lobbyHwnd, NULL, TRUE);
}

static void RefreshLobbyRoomControl(void)
{
    if (!g_hRoomEdit) return;
    char copy[LOBBY_ROOM_CAP];
    EnsureLobbyCs();
    EnterCriticalSection(&g_lobbyCs);
    memcpy(copy, g_roomCode, sizeof(copy));
    LeaveCriticalSection(&g_lobbyCs);

    wchar_t* w = LobbyUtf8ToWideAlloc(copy);
    if (w) {
        SetWindowTextW(g_hRoomEdit, w);
        free(w);
    }
}

static void SetLobbyStatusLocal(const char* text)
{
    EnsureLobbyCs();
    EnterCriticalSection(&g_lobbyCs);
    strncpy_s(g_statusText, sizeof(g_statusText), text ? text : "", _TRUNCATE);
    LeaveCriticalSection(&g_lobbyCs);
    RefreshLobbyStatusControl();
}

static void SyncAllListControls(void)
{
    EnsureLobbyCs();
    EnterCriticalSection(&g_lobbyCs);
    PopulateListBoxFromEntries(g_hRosterList, g_roster, g_rosterCount);
    PopulateListBoxFromEntries(g_hP1List, g_p1Squad, g_p1Count);
    PopulateListBoxFromEntries(g_hP2List, g_p2Squad, g_p2Count);

    char p1Hdr[64], p2Hdr[64], rosHdr[64];
    snprintf(rosHdr, sizeof(rosHdr), "Retired-Cat Roster (%d)", g_rosterCount);
    snprintf(p1Hdr, sizeof(p1Hdr), "P1 Squad — Faction 1 (%d)", g_p1Count);
    snprintf(p2Hdr, sizeof(p2Hdr), "P2 Squad — Faction 2 (%d)", g_p2Count);
    LeaveCriticalSection(&g_lobbyCs);

    if (g_hRosterHdr) {
        wchar_t* w = LobbyUtf8ToWideAlloc(rosHdr);
        if (w) { SetWindowTextW(g_hRosterHdr, w); free(w); }
    }
    if (g_hP1Hdr) {
        wchar_t* w = LobbyUtf8ToWideAlloc(p1Hdr);
        if (w) { SetWindowTextW(g_hP1Hdr, w); free(w); }
    }
    if (g_hP2Hdr) {
        wchar_t* w = LobbyUtf8ToWideAlloc(p2Hdr);
        if (w) { SetWindowTextW(g_hP2Hdr, w); free(w); }
    }
}

static int IsSaveIdDraftedLocked(unsigned long long saveId)
{
    for (int i = 0; i < g_p1Count; i++)
        if (g_p1Squad[i].saveId == saveId) return 1;
    for (int i = 0; i < g_p2Count; i++)
        if (g_p2Squad[i].saveId == saveId) return 2;
    return 0;
}

static void DraftSelectedCatToTeam(int team)
{
    if (!g_hRosterList) return;
    int sel = (int)SendMessageW(g_hRosterList, LB_GETCURSEL, 0, 0);
    if (sel < 0) {
        SetLobbyStatusLocal("Select a retired cat from the Roster first.");
        return;
    }

    char msg[160] = "";
    EnsureLobbyCs();
    EnterCriticalSection(&g_lobbyCs);
    if (sel < g_rosterCount) {
        LobbyCatEntry cat = g_roster[sel];
        int already = IsSaveIdDraftedLocked(cat.saveId);
        if (already != 0) {
            snprintf(msg, sizeof(msg), "Cat #%llu is already drafted in P%d Squad.", cat.saveId, already);
        } else if (team == 1) {
            if (g_p1Count >= MAX_SQUAD_CATS) {
                snprintf(msg, sizeof(msg), "P1 Squad is full (%d cats).", MAX_SQUAD_CATS);
            } else {
                g_p1Squad[g_p1Count++] = cat;
                snprintf(msg, sizeof(msg), "Added %s (#%llu) to P1 Squad.", cat.label[0] ? cat.label : "Cat", cat.saveId);
            }
        } else {
            if (g_p2Count >= MAX_SQUAD_CATS) {
                snprintf(msg, sizeof(msg), "P2 Squad is full (%d cats).", MAX_SQUAD_CATS);
            } else {
                g_p2Squad[g_p2Count++] = cat;
                snprintf(msg, sizeof(msg), "Added %s (#%llu) to P2 Squad.", cat.label[0] ? cat.label : "Cat", cat.saveId);
            }
        }
    }
    LeaveCriticalSection(&g_lobbyCs);

    SyncAllListControls();
    if (msg[0]) SetLobbyStatusLocal(msg);
}

static void RemoveSelectedFromSquads(void)
{
    int p1Sel = g_hP1List ? (int)SendMessageW(g_hP1List, LB_GETCURSEL, 0, 0) : -1;
    int p2Sel = g_hP2List ? (int)SendMessageW(g_hP2List, LB_GETCURSEL, 0, 0) : -1;

    EnsureLobbyCs();
    EnterCriticalSection(&g_lobbyCs);
    int removed = 0;
    if (p1Sel >= 0 && p1Sel < g_p1Count) {
        for (int i = p1Sel; i + 1 < g_p1Count; i++) g_p1Squad[i] = g_p1Squad[i + 1];
        g_p1Count--;
        removed = 1;
    } else if (p2Sel >= 0 && p2Sel < g_p2Count) {
        for (int i = p2Sel; i + 1 < g_p2Count; i++) g_p2Squad[i] = g_p2Squad[i + 1];
        g_p2Count--;
        removed = 2;
    }
    LeaveCriticalSection(&g_lobbyCs);

    SyncAllListControls();
    if (removed == 1) SetLobbyStatusLocal("Removed cat from P1 Squad.");
    else if (removed == 2) SetLobbyStatusLocal("Removed cat from P2 Squad.");
    else SetLobbyStatusLocal("Select a cat in P1 Squad or P2 Squad to remove.");
}

static void ClearBothSquads(void)
{
    EnsureLobbyCs();
    EnterCriticalSection(&g_lobbyCs);
    g_p1Count = 0;
    g_p2Count = 0;
    LeaveCriticalSection(&g_lobbyCs);

    SyncAllListControls();
    SetLobbyStatusLocal("Cleared P1 and P2 squads.");
}

static void UpdateAutoDraftButtonLabel(void)
{
    if (!g_hAutoDraftBtn || !g_hModeCombo) return;
    int sel = (int)SendMessageW(g_hModeCombo, CB_GETCURSEL, 0, 0);
    int is4v4 = (sel >= 0 && sel < LOBBY_MODE_COUNT && strcmp(kModeSlugs[sel], "tournament_4v4") == 0);
    SetWindowTextW(g_hAutoDraftBtn, is4v4 ? L"Auto-Draft 4v4" : L"Auto-Draft 2v2");
}

static void AutoDraftSquads(void)
{
    int modeIdx = 0;
    if (g_hModeCombo) {
        int c = (int)SendMessageW(g_hModeCombo, CB_GETCURSEL, 0, 0);
        if (c >= 0 && c < LOBBY_MODE_COUNT) modeIdx = c;
    }
    int isTournament = (strcmp(kModeSlugs[modeIdx], "tournament_4v4") == 0);
    int targetPerTeam = isTournament ? 4 : 2;

    char msg[160];
    EnsureLobbyCs();
    EnterCriticalSection(&g_lobbyCs);
    g_p1Count = 0;
    g_p2Count = 0;

    if (g_rosterCount < 2) {
        snprintf(msg, sizeof(msg), "Need at least 2 retired cats in roster to auto-draft (have %d).", g_rosterCount);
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
        snprintf(msg, sizeof(msg), "Auto-drafted %dv%d squads from retired-cat roster.", g_p1Count, g_p2Count);
    }
    LeaveCriticalSection(&g_lobbyCs);

    SyncAllListControls();
    SetLobbyStatusLocal(msg);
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

static void ReadEditUtf8Trimmed(HWND hEdit, char* outBuf, size_t outCap, const char* defaultVal)
{
    if (!outBuf || outCap == 0) return;
    strncpy_s(outBuf, outCap, defaultVal ? defaultVal : "", _TRUNCATE);
    if (!hEdit) return;

    wchar_t wtmp[256];
    int wlen = GetWindowTextW(hEdit, wtmp, (int)(sizeof(wtmp) / sizeof(wtmp[0])));
    if (wlen <= 0) {
        if (!defaultVal) outBuf[0] = '\0';
        return;
    }

    char utmp[256];
    if (WideCharToMultiByte(CP_UTF8, 0, wtmp, -1, utmp, (int)sizeof(utmp), NULL, NULL) > 1) {
        TrimWhitespaceInPlace(utmp);
        if (utmp[0] || !defaultVal) {
            strncpy_s(outBuf, outCap, utmp, _TRUNCATE);
        }
    }
}

static void LaunchVsMatchFromUi(const char* customStatusMsg)
{
    int modeIdx = 0;
    if (g_hModeCombo) {
        int sel = (int)SendMessageW(g_hModeCombo, CB_GETCURSEL, 0, 0);
        if (sel >= 0 && sel < LOBBY_MODE_COUNT) modeIdx = sel;
    }

    int arenaIdx = 0;
    if (g_hArenaCombo) {
        int asel = (int)SendMessageW(g_hArenaCombo, CB_GETCURSEL, 0, 0);
        if (asel >= 0 && asel < LOBBY_ARENA_COUNT) arenaIdx = asel;
    }

    char addrUtf8[LOBBY_ADDR_CAP];
    ReadEditUtf8Trimmed(g_hAddrEdit, addrUtf8, sizeof(addrUtf8), "127.0.0.1:19450");

    char roomUtf8[LOBBY_ROOM_CAP];
    ReadEditUtf8Trimmed(g_hRoomEdit, roomUtf8, sizeof(roomUtf8), NULL);

    /* Convenience fallback: if user selected Online Join Room and typed a short room code
       into the Code / Addr box while leaving Room empty, use that token as roomCode too. */
    if (!roomUtf8[0] && strcmp(kModeSlugs[modeIdx], "online_join_room") == 0) {
        if (addrUtf8[0] &&
            !strchr(addrUtf8, ':') &&
            !strchr(addrUtf8, '.') &&
            !strchr(addrUtf8, '/') &&
            strlen(addrUtf8) <= 16)
        {
            strncpy_s(roomUtf8, sizeof(roomUtf8), addrUtf8, _TRUNCATE);
        }
    }

    unsigned long long p1Ids[MAX_SQUAD_CATS];
    unsigned long long p2Ids[MAX_SQUAD_CATS];
    int p1N = 0, p2N = 0;

    EnsureLobbyCs();
    EnterCriticalSection(&g_lobbyCs);
    strncpy_s(g_roomCode, sizeof(g_roomCode), roomUtf8, _TRUNCATE);
    p1N = g_p1Count;
    for (int i = 0; i < p1N; i++) p1Ids[i] = g_p1Squad[i].saveId;
    p2N = g_p2Count;
    for (int i = 0; i < p2N; i++) p2Ids[i] = g_p2Squad[i].saveId;
    LeaveCriticalSection(&g_lobbyCs);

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
    AppendJsonEscaped(json, sizeof(json), &pos, addrUtf8);

    n = snprintf(json + pos, sizeof(json) - pos, "\",\"roomCode\":\"");
    if (n > 0) pos += (size_t)n;
    AppendJsonEscaped(json, sizeof(json), &pos, roomUtf8);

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

    MTM_LobbyLaunchCallbackFn cb = g_launchCb;
    if (cb) {
        SetLobbyStatusLocal(customStatusMsg ? customStatusMsg : "Launching VS match...");
        cb(json);
    } else {
        SetLobbyStatusLocal("VS launch callback not registered yet (enter game first).");
    }
}

static void InvokeLobbyAction(const char* actionName, const char* statusMsg)
{
    MTM_LobbyActionCallbackFn cb = g_actionCb;
    if (cb) {
        SetLobbyStatusLocal(statusMsg);
        cb(actionName);
    } else {
        SetLobbyStatusLocal("VS action callback not registered yet.");
    }
}

static void ApplyLobbyVisibility(int show)
{
    if (!g_lobbyHwnd) return;
    InterlockedExchange(&g_lobbyVisible, show ? 1 : 0);
    if (show) {
        /* Auto-request a roster refresh on first open if roster is empty */
        EnsureLobbyCs();
        EnterCriticalSection(&g_lobbyCs);
        int empty = (g_rosterCount == 0);
        LeaveCriticalSection(&g_lobbyCs);
        if (empty && g_refreshCb) {
            g_refreshCb();
        }
        SyncAllListControls();
        RefreshLobbyRoomControl();
        RefreshLobbyBannerControl();
        RefreshLobbyStatusControl();
        ShowWindow(g_lobbyHwnd, SW_SHOWNOACTIVATE);
    } else {
        ShowWindow(g_lobbyHwnd, SW_HIDE);
    }
}

static LRESULT CALLBACK LobbyWndProc(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp)
{
    switch (msg) {
    case WM_SIZE:
        LayoutLobbyControls(hwnd);
        return 0;

    case WM_CTLCOLORSTATIC: {
        HDC hdc = (HDC)wp;
        HWND hCtl = (HWND)lp;
        if (hCtl == g_hBannerBar) {
            int kind = MTM_LOBBY_BANNER_NONE;
            EnsureLobbyCs();
            EnterCriticalSection(&g_lobbyCs);
            kind = g_bannerKind;
            LeaveCriticalSection(&g_lobbyCs);

            if (kind == MTM_LOBBY_BANNER_P1_WIN) {
                SetTextColor(hdc, RGB(130, 255, 175));
                SetBkColor(hdc, RGB(20, 74, 42));
                return (LRESULT)g_lobbyBannerP1Brush;
            }
            if (kind == MTM_LOBBY_BANNER_P2_WIN) {
                SetTextColor(hdc, RGB(255, 220, 95));
                SetBkColor(hdc, RGB(24, 52, 96));
                return (LRESULT)g_lobbyBannerP2Brush;
            }
            if (kind == MTM_LOBBY_BANNER_MATCH_ALERT) {
                SetTextColor(hdc, RGB(255, 218, 120));
                SetBkColor(hdc, RGB(88, 52, 16));
                return (LRESULT)g_lobbyBannerAlertBrush;
            }
            SetTextColor(hdc, RGB(220, 228, 240));
            SetBkColor(hdc, RGB(30, 36, 48));
            return (LRESULT)g_lobbyBannerNeutralBrush;
        }
        if (hCtl == g_hStatusBar) {
            SetTextColor(hdc, RGB(150, 225, 185));
            SetBkColor(hdc, RGB(22, 28, 36));
            return (LRESULT)g_lobbyBarBrush;
        }
        SetTextColor(hdc, RGB(210, 220, 232));
        SetBkColor(hdc, RGB(18, 21, 28));
        return (LRESULT)g_lobbyBgBrush;
    }

    case WM_CTLCOLOREDIT:
    case WM_CTLCOLORLISTBOX: {
        HDC hdc = (HDC)wp;
        SetTextColor(hdc, RGB(232, 238, 245));
        SetBkColor(hdc, RGB(26, 31, 40));
        return (LRESULT)g_lobbyPanelBrush;
    }

    case WM_COMMAND: {
        WORD id   = LOWORD(wp);
        WORD code = HIWORD(wp);

        if (id == IDC_LOBBY_MODE_COMBO && code == CBN_SELCHANGE) {
            UpdateAutoDraftButtonLabel();
            return 0;
        }
        if (id == IDC_LOBBY_ROSTER_LIST && code == LBN_DBLCLK) {
            EnsureLobbyCs();
            EnterCriticalSection(&g_lobbyCs);
            int targetTeam = (g_p1Count <= g_p2Count) ? 1 : 2;
            LeaveCriticalSection(&g_lobbyCs);
            DraftSelectedCatToTeam(targetTeam);
            return 0;
        }
        if ((id == IDC_LOBBY_P1_LIST || id == IDC_LOBBY_P2_LIST) && code == LBN_DBLCLK) {
            if (id == IDC_LOBBY_P1_LIST && g_hP2List) SendMessageW(g_hP2List, LB_SETCURSEL, (WPARAM)-1, 0);
            if (id == IDC_LOBBY_P2_LIST && g_hP1List) SendMessageW(g_hP1List, LB_SETCURSEL, (WPARAM)-1, 0);
            RemoveSelectedFromSquads();
            return 0;
        }
        if (id == IDC_LOBBY_P1_LIST && code == LBN_SELCHANGE && g_hP2List) {
            SendMessageW(g_hP2List, LB_SETCURSEL, (WPARAM)-1, 0);
            return 0;
        }
        if (id == IDC_LOBBY_P2_LIST && code == LBN_SELCHANGE && g_hP1List) {
            SendMessageW(g_hP1List, LB_SETCURSEL, (WPARAM)-1, 0);
            return 0;
        }

        if (id == IDC_LOBBY_REFRESH_BTN) {
            MTM_LobbyRefreshCallbackFn cb = g_refreshCb;
            if (cb) {
                SetLobbyStatusLocal("Refreshing retired-cat roster...");
                cb();
            } else {
                SetLobbyStatusLocal("Roster refresh callback not registered yet.");
            }
            return 0;
        }
        if (id == IDC_LOBBY_ADD_P1_BTN)      { DraftSelectedCatToTeam(1); return 0; }
        if (id == IDC_LOBBY_ADD_P2_BTN)      { DraftSelectedCatToTeam(2); return 0; }
        if (id == IDC_LOBBY_AUTODRAFT_BTN)   { AutoDraftSquads(); return 0; }
        if (id == IDC_LOBBY_REMOVE_BTN)      { RemoveSelectedFromSquads(); return 0; }
        if (id == IDC_LOBBY_CLEAR_SQUADS)    { ClearBothSquads(); return 0; }
        if (id == IDC_LOBBY_LAUNCH_BTN)      { LaunchVsMatchFromUi(NULL); return 0; }
        if (id == IDC_LOBBY_REMATCH_BTN)     { InvokeLobbyAction("rematch", "Rematch requested..."); return 0; }
        if (id == IDC_LOBBY_CLEAR_ARENA_BTN) { InvokeLobbyAction("clear_arena", "Clearing arena..."); return 0; }
        if (id == IDC_LOBBY_FIND_MATCH_BTN) {
            if (g_hModeCombo) {
                SendMessageW(g_hModeCombo, CB_SETCURSEL, 1, 0); /* online_quickmatch */
                UpdateAutoDraftButtonLabel();
            }
            g_isQueued = 1;
            LaunchVsMatchFromUi("Searching for opponent (Online Quick Match)... Click Cancel Queue to abort.");
            return 0;
        }
        if (id == IDC_LOBBY_CREATE_ROOM_BTN) {
            if (g_hModeCombo) {
                SendMessageW(g_hModeCombo, CB_SETCURSEL, 2, 0); /* online_create_room */
                UpdateAutoDraftButtonLabel();
            }
            g_isQueued = 1;
            LaunchVsMatchFromUi("Creating online room... Share Room Code when ready.");
            return 0;
        }
        if (id == IDC_LOBBY_CANCEL_QUEUE_BTN) {
            g_isQueued = 0;
            InvokeLobbyAction("cancel_queue", "Matchmaking queue canceled.");
            return 0;
        }
        break;
    }

    case WM_MTM_LOBBY_SYNC_ROSTER:
        SyncAllListControls();
        return 0;

    case WM_MTM_LOBBY_SYNC_STATUS:
        RefreshLobbyStatusControl();
        return 0;

    case WM_MTM_LOBBY_SYNC_BANNER:
        RefreshLobbyBannerControl();
        return 0;

    case WM_MTM_LOBBY_SYNC_ROOM:
        RefreshLobbyRoomControl();
        return 0;

    case WM_MTM_LOBBY_VIS:
        ApplyLobbyVisibility((int)wp);
        return 0;

    case WM_MTM_LOBBY_QUIT:
        DestroyWindow(hwnd);
        return 0;

    case WM_TIMER:
        if (wp == IDT_F9_POLL) {
            int down = (GetAsyncKeyState(VK_F9) & 0x8000) != 0;
            if (down && !g_f9WasDown) {
                ApplyLobbyVisibility(!g_lobbyVisible);
            }
            g_f9WasDown = down;
        }
        return 0;

    case WM_CLOSE:
        ApplyLobbyVisibility(0);
        return 0;

    case WM_DESTROY:
        KillTimer(hwnd, IDT_F9_POLL);
        PostQuitMessage(0);
        return 0;
    }
    return DefWindowProcW(hwnd, msg, wp, lp);
}

static DWORD WINAPI LobbyThread(LPVOID param)
{
    (void)param;
    HINSTANCE hinst = GetModuleHandleW(NULL);

    g_lobbyBgBrush            = CreateSolidBrush(RGB(18, 21, 28));
    g_lobbyPanelBrush         = CreateSolidBrush(RGB(26, 31, 40));
    g_lobbyBarBrush           = CreateSolidBrush(RGB(22, 28, 36));
    g_lobbyBannerNeutralBrush = CreateSolidBrush(RGB(30, 36, 48));
    g_lobbyBannerP1Brush      = CreateSolidBrush(RGB(20, 74, 42));
    g_lobbyBannerP2Brush      = CreateSolidBrush(RGB(24, 52, 96));
    g_lobbyBannerAlertBrush   = CreateSolidBrush(RGB(88, 52, 16));

    g_lobbyFont = CreateFontW(-13, 0, 0, 0, FW_NORMAL, FALSE, FALSE, FALSE,
        DEFAULT_CHARSET, OUT_DEFAULT_PRECIS, CLIP_DEFAULT_PRECIS,
        CLEARTYPE_QUALITY, FIXED_PITCH | FF_MODERN, L"Consolas");
    g_lobbyBoldFont = CreateFontW(-13, 0, 0, 0, FW_BOLD, FALSE, FALSE, FALSE,
        DEFAULT_CHARSET, OUT_DEFAULT_PRECIS, CLIP_DEFAULT_PRECIS,
        CLEARTYPE_QUALITY, FIXED_PITCH | FF_MODERN, L"Consolas");
    g_lobbyBannerFont = CreateFontW(-15, 0, 0, 0, FW_BOLD, FALSE, FALSE, FALSE,
        DEFAULT_CHARSET, OUT_DEFAULT_PRECIS, CLIP_DEFAULT_PRECIS,
        CLEARTYPE_QUALITY, FIXED_PITCH | FF_MODERN, L"Consolas");

    WNDCLASSEXW wc;
    memset(&wc, 0, sizeof(wc));
    wc.cbSize        = sizeof(wc);
    wc.lpfnWndProc   = LobbyWndProc;
    wc.hInstance     = hinst;
    wc.hbrBackground = g_lobbyBgBrush;
    wc.hCursor       = LoadCursorW(NULL, (LPCWSTR)IDC_ARROW);
    wc.lpszClassName = L"ModTheMewLobbyClass";
    RegisterClassExW(&wc);

    g_lobbyHwnd = CreateWindowExW(
        WS_EX_TOPMOST | WS_EX_TOOLWINDOW,
        L"ModTheMewLobbyClass",
        L"ModTheMew — Retired-Cat VS Draft & Online Matchmaking Lobby [F9]",
        WS_OVERLAPPEDWINDOW,
        84, 64, 880, 580,
        NULL, NULL, hinst, NULL);

    if (!g_lobbyHwnd) {
        if (g_lobbyReadyEvent) SetEvent(g_lobbyReadyEvent);
        return 1;
    }

    g_hRosterHdr = CreateWindowExW(0, L"STATIC", L"Retired-Cat Roster (0)",
        WS_CHILD | WS_VISIBLE | SS_LEFTNOWORDWRAP,
        0, 0, 100, 18, g_lobbyHwnd, NULL, hinst, NULL);
    g_hP1Hdr = CreateWindowExW(0, L"STATIC", L"P1 Squad — Faction 1 (0)",
        WS_CHILD | WS_VISIBLE | SS_LEFTNOWORDWRAP,
        0, 0, 100, 18, g_lobbyHwnd, NULL, hinst, NULL);
    g_hP2Hdr = CreateWindowExW(0, L"STATIC", L"P2 Squad — Faction 2 (0)",
        WS_CHILD | WS_VISIBLE | SS_LEFTNOWORDWRAP,
        0, 0, 100, 18, g_lobbyHwnd, NULL, hinst, NULL);

    g_hRosterList = CreateWindowExW(WS_EX_CLIENTEDGE, L"LISTBOX", L"",
        WS_CHILD | WS_VISIBLE | LBS_NOTIFY | WS_VSCROLL | LBS_NOINTEGRALHEIGHT,
        0, 0, 100, 100, g_lobbyHwnd, (HMENU)(INT_PTR)IDC_LOBBY_ROSTER_LIST, hinst, NULL);
    g_hP1List = CreateWindowExW(WS_EX_CLIENTEDGE, L"LISTBOX", L"",
        WS_CHILD | WS_VISIBLE | LBS_NOTIFY | WS_VSCROLL | LBS_NOINTEGRALHEIGHT,
        0, 0, 100, 100, g_lobbyHwnd, (HMENU)(INT_PTR)IDC_LOBBY_P1_LIST, hinst, NULL);
    g_hP2List = CreateWindowExW(WS_EX_CLIENTEDGE, L"LISTBOX", L"",
        WS_CHILD | WS_VISIBLE | LBS_NOTIFY | WS_VSCROLL | LBS_NOINTEGRALHEIGHT,
        0, 0, 100, 100, g_lobbyHwnd, (HMENU)(INT_PTR)IDC_LOBBY_P2_LIST, hinst, NULL);

    g_hRefreshBtn = CreateWindowExW(0, L"BUTTON", L"Refresh Roster",
        WS_CHILD | WS_VISIBLE | BS_PUSHBUTTON,
        0, 0, 100, 26, g_lobbyHwnd, (HMENU)(INT_PTR)IDC_LOBBY_REFRESH_BTN, hinst, NULL);
    g_hAddP1Btn = CreateWindowExW(0, L"BUTTON", L"Add P1",
        WS_CHILD | WS_VISIBLE | BS_PUSHBUTTON,
        0, 0, 70, 26, g_lobbyHwnd, (HMENU)(INT_PTR)IDC_LOBBY_ADD_P1_BTN, hinst, NULL);
    g_hAddP2Btn = CreateWindowExW(0, L"BUTTON", L"Add P2",
        WS_CHILD | WS_VISIBLE | BS_PUSHBUTTON,
        0, 0, 70, 26, g_lobbyHwnd, (HMENU)(INT_PTR)IDC_LOBBY_ADD_P2_BTN, hinst, NULL);

    g_hAutoDraftBtn = CreateWindowExW(0, L"BUTTON", L"Auto-Draft 2v2",
        WS_CHILD | WS_VISIBLE | BS_PUSHBUTTON,
        0, 0, 120, 26, g_lobbyHwnd, (HMENU)(INT_PTR)IDC_LOBBY_AUTODRAFT_BTN, hinst, NULL);
    g_hRemoveBtn = CreateWindowExW(0, L"BUTTON", L"Remove",
        WS_CHILD | WS_VISIBLE | BS_PUSHBUTTON,
        0, 0, 80, 26, g_lobbyHwnd, (HMENU)(INT_PTR)IDC_LOBBY_REMOVE_BTN, hinst, NULL);
    g_hClearSquadsBtn = CreateWindowExW(0, L"BUTTON", L"Clear Squads",
        WS_CHILD | WS_VISIBLE | BS_PUSHBUTTON,
        0, 0, 100, 26, g_lobbyHwnd, (HMENU)(INT_PTR)IDC_LOBBY_CLEAR_SQUADS, hinst, NULL);

    g_hModeLbl = CreateWindowExW(0, L"STATIC", L"Mode:",
        WS_CHILD | WS_VISIBLE | SS_LEFTNOWORDWRAP,
        0, 0, 42, 20, g_lobbyHwnd, NULL, hinst, NULL);
    g_hModeCombo = CreateWindowExW(0, L"COMBOBOX", L"",
        WS_CHILD | WS_VISIBLE | CBS_DROPDOWNLIST | WS_VSCROLL,
        0, 0, 182, 220, g_lobbyHwnd, (HMENU)(INT_PTR)IDC_LOBBY_MODE_COMBO, hinst, NULL);
    for (int i = 0; i < LOBBY_MODE_COUNT; i++) {
        SendMessageW(g_hModeCombo, CB_ADDSTRING, 0, (LPARAM)kModeLabelsWide[i]);
    }
    SendMessageW(g_hModeCombo, CB_SETCURSEL, 0, 0);

    g_hArenaLbl = CreateWindowExW(0, L"STATIC", L"Arena:",
        WS_CHILD | WS_VISIBLE | SS_LEFTNOWORDWRAP,
        0, 0, 46, 20, g_lobbyHwnd, NULL, hinst, NULL);
    g_hArenaCombo = CreateWindowExW(0, L"COMBOBOX", L"",
        WS_CHILD | WS_VISIBLE | CBS_DROPDOWNLIST | WS_VSCROLL,
        0, 0, 156, 140, g_lobbyHwnd, (HMENU)(INT_PTR)IDC_LOBBY_ARENA_COMBO, hinst, NULL);
    for (int i = 0; i < LOBBY_ARENA_COUNT; i++) {
        SendMessageW(g_hArenaCombo, CB_ADDSTRING, 0, (LPARAM)kArenaLabelsWide[i]);
    }
    SendMessageW(g_hArenaCombo, CB_SETCURSEL, 0, 0);

    g_hRoomLbl = CreateWindowExW(0, L"STATIC", L"Room:",
        WS_CHILD | WS_VISIBLE | SS_LEFTNOWORDWRAP,
        0, 0, 42, 20, g_lobbyHwnd, NULL, hinst, NULL);
    g_hRoomEdit = CreateWindowExW(WS_EX_CLIENTEDGE, L"EDIT", L"",
        WS_CHILD | WS_VISIBLE | ES_AUTOHSCROLL,
        0, 0, 82, 26, g_lobbyHwnd, (HMENU)(INT_PTR)IDC_LOBBY_ROOM_EDIT, hinst, NULL);

    g_hAddrLbl = CreateWindowExW(0, L"STATIC", L"Code / Addr:",
        WS_CHILD | WS_VISIBLE | SS_LEFTNOWORDWRAP,
        0, 0, 84, 20, g_lobbyHwnd, NULL, hinst, NULL);
    g_hAddrEdit = CreateWindowExW(WS_EX_CLIENTEDGE, L"EDIT", L"127.0.0.1:19450",
        WS_CHILD | WS_VISIBLE | ES_AUTOHSCROLL,
        0, 0, 160, 26, g_lobbyHwnd, (HMENU)(INT_PTR)IDC_LOBBY_ADDR_EDIT, hinst, NULL);

    g_hBannerBar = CreateWindowExW(0, L"STATIC", L"",
        WS_CHILD | WS_BORDER | SS_CENTER | SS_CENTERIMAGE,
        0, 0, 400, 34, g_lobbyHwnd, (HMENU)(INT_PTR)IDC_LOBBY_BANNER_BAR, hinst, NULL);

    g_hLaunchBtn = CreateWindowExW(0, L"BUTTON", L"Launch VS Match",
        WS_CHILD | WS_VISIBLE | BS_DEFPUSHBUTTON,
        0, 0, 154, 30, g_lobbyHwnd, (HMENU)(INT_PTR)IDC_LOBBY_LAUNCH_BTN, hinst, NULL);
    g_hRematchBtn = CreateWindowExW(0, L"BUTTON", L"Rematch",
        WS_CHILD | WS_VISIBLE | BS_PUSHBUTTON,
        0, 0, 98, 30, g_lobbyHwnd, (HMENU)(INT_PTR)IDC_LOBBY_REMATCH_BTN, hinst, NULL);
    g_hClearArenaBtn = CreateWindowExW(0, L"BUTTON", L"Clear Arena",
        WS_CHILD | WS_VISIBLE | BS_PUSHBUTTON,
        0, 0, 104, 30, g_lobbyHwnd, (HMENU)(INT_PTR)IDC_LOBBY_CLEAR_ARENA_BTN, hinst, NULL);
    g_hFindMatchBtn = CreateWindowExW(0, L"BUTTON", L"Find Match",
        WS_CHILD | WS_VISIBLE | BS_PUSHBUTTON,
        0, 0, 104, 30, g_lobbyHwnd, (HMENU)(INT_PTR)IDC_LOBBY_FIND_MATCH_BTN, hinst, NULL);
    g_hCreateRoomBtn = CreateWindowExW(0, L"BUTTON", L"Create Room",
        WS_CHILD | WS_VISIBLE | BS_PUSHBUTTON,
        0, 0, 108, 30, g_lobbyHwnd, (HMENU)(INT_PTR)IDC_LOBBY_CREATE_ROOM_BTN, hinst, NULL);
    g_hCancelQueueBtn = CreateWindowExW(0, L"BUTTON", L"Cancel Queue",
        WS_CHILD | WS_VISIBLE | BS_PUSHBUTTON,
        0, 0, 108, 30, g_lobbyHwnd, (HMENU)(INT_PTR)IDC_LOBBY_CANCEL_QUEUE_BTN, hinst, NULL);

    g_hStatusBar = CreateWindowExW(0, L"STATIC", L"",
        WS_CHILD | WS_VISIBLE | SS_LEFTNOWORDWRAP | SS_CENTERIMAGE,
        0, 0, 200, 24, g_lobbyHwnd, (HMENU)(INT_PTR)IDC_LOBBY_STATUS_BAR, hinst, NULL);

    g_origRoomEditProc = (WNDPROC)SetWindowLongPtrW(g_hRoomEdit, GWLP_WNDPROC, (LONG_PTR)LobbyEditCtrlASubclassProc);
    g_origAddrEditProc = (WNDPROC)SetWindowLongPtrW(g_hAddrEdit, GWLP_WNDPROC, (LONG_PTR)LobbyEditCtrlASubclassProc);

    HWND regularControls[] = {
        g_hRosterList, g_hP1List, g_hP2List,
        g_hRefreshBtn, g_hAddP1Btn, g_hAddP2Btn,
        g_hAutoDraftBtn, g_hRemoveBtn, g_hClearSquadsBtn,
        g_hModeLbl, g_hModeCombo, g_hArenaLbl, g_hArenaCombo,
        g_hRoomLbl, g_hRoomEdit, g_hAddrLbl, g_hAddrEdit,
        g_hClearArenaBtn, g_hFindMatchBtn, g_hCreateRoomBtn, g_hCancelQueueBtn, g_hStatusBar
    };
    if (g_lobbyFont) {
        for (size_t i = 0; i < sizeof(regularControls) / sizeof(regularControls[0]); i++) {
            if (regularControls[i])
                SendMessageW(regularControls[i], WM_SETFONT, (WPARAM)g_lobbyFont, TRUE);
        }
    }
    if (g_lobbyBoldFont) {
        SendMessageW(g_hRosterHdr, WM_SETFONT, (WPARAM)g_lobbyBoldFont, TRUE);
        SendMessageW(g_hP1Hdr, WM_SETFONT, (WPARAM)g_lobbyBoldFont, TRUE);
        SendMessageW(g_hP2Hdr, WM_SETFONT, (WPARAM)g_lobbyBoldFont, TRUE);
        SendMessageW(g_hLaunchBtn, WM_SETFONT, (WPARAM)g_lobbyBoldFont, TRUE);
        SendMessageW(g_hRematchBtn, WM_SETFONT, (WPARAM)g_lobbyBoldFont, TRUE);
    }
    if (g_lobbyBannerFont && g_hBannerBar) {
        SendMessageW(g_hBannerBar, WM_SETFONT, (WPARAM)g_lobbyBannerFont, TRUE);
    }

    SyncAllListControls();
    RefreshLobbyRoomControl();
    RefreshLobbyBannerControl();
    RefreshLobbyStatusControl();
    LayoutLobbyControls(g_lobbyHwnd);
    SetTimer(g_lobbyHwnd, IDT_F9_POLL, 100, NULL);

    if (g_lobbyReadyEvent) SetEvent(g_lobbyReadyEvent);

    MSG m;
    while (GetMessageW(&m, NULL, 0, 0) > 0) {
        TranslateMessage(&m);
        DispatchMessageW(&m);
    }

    if (g_lobbyFont)               { DeleteObject(g_lobbyFont); g_lobbyFont = NULL; }
    if (g_lobbyBoldFont)           { DeleteObject(g_lobbyBoldFont); g_lobbyBoldFont = NULL; }
    if (g_lobbyBannerFont)         { DeleteObject(g_lobbyBannerFont); g_lobbyBannerFont = NULL; }
    if (g_lobbyBgBrush)            { DeleteObject(g_lobbyBgBrush); g_lobbyBgBrush = NULL; }
    if (g_lobbyPanelBrush)         { DeleteObject(g_lobbyPanelBrush); g_lobbyPanelBrush = NULL; }
    if (g_lobbyBarBrush)           { DeleteObject(g_lobbyBarBrush); g_lobbyBarBrush = NULL; }
    if (g_lobbyBannerNeutralBrush) { DeleteObject(g_lobbyBannerNeutralBrush); g_lobbyBannerNeutralBrush = NULL; }
    if (g_lobbyBannerP1Brush)      { DeleteObject(g_lobbyBannerP1Brush); g_lobbyBannerP1Brush = NULL; }
    if (g_lobbyBannerP2Brush)      { DeleteObject(g_lobbyBannerP2Brush); g_lobbyBannerP2Brush = NULL; }
    if (g_lobbyBannerAlertBrush)   { DeleteObject(g_lobbyBannerAlertBrush); g_lobbyBannerAlertBrush = NULL; }
    g_lobbyHwnd = NULL;
    InterlockedExchange(&g_lobbyVisible, 0);
    return 0;
}

/* =========================================================================
 *  Public C-ABI Exports
 * ========================================================================= */

int __cdecl MTM_LobbyStart(void)
{
    EnsureLobbyCs();
    if (InterlockedCompareExchange(&g_lobbyStarted, 1, 0) != 0)
        return 1;

    g_lobbyReadyEvent = CreateEventW(NULL, TRUE, FALSE, NULL);
    g_lobbyThread = CreateThread(NULL, 0, LobbyThread, NULL, 0, NULL);
    if (!g_lobbyThread) {
        if (g_lobbyReadyEvent) {
            CloseHandle(g_lobbyReadyEvent);
            g_lobbyReadyEvent = NULL;
        }
        InterlockedExchange(&g_lobbyStarted, 0);
        return 0;
    }

    if (g_lobbyReadyEvent) {
        WaitForSingleObject(g_lobbyReadyEvent, 2000);
    }
    return g_lobbyHwnd ? 1 : 0;
}

void __cdecl MTM_LobbyStop(void)
{
    HWND hwnd = g_lobbyHwnd;
    if (hwnd) {
        PostMessageW(hwnd, WM_MTM_LOBBY_QUIT, 0, 0);
    }
    if (g_lobbyThread) {
        WaitForSingleObject(g_lobbyThread, 2000);
        CloseHandle(g_lobbyThread);
        g_lobbyThread = NULL;
    }
    if (g_lobbyReadyEvent) {
        CloseHandle(g_lobbyReadyEvent);
        g_lobbyReadyEvent = NULL;
    }
    InterlockedExchange(&g_lobbyVisible, 0);
    InterlockedExchange(&g_lobbyStarted, 0);
}

void __cdecl MTM_LobbySetVisible(int visible)
{
    if (visible && !g_lobbyStarted) {
        MTM_LobbyStart();
    }
    if (g_lobbyHwnd) {
        PostMessageW(g_lobbyHwnd, WM_MTM_LOBBY_VIS, visible ? 1 : 0, 0);
    }
}

void __cdecl MTM_LobbyToggle(void)
{
    if (!g_lobbyStarted) {
        if (!MTM_LobbyStart()) return;
    }
    if (g_lobbyHwnd) {
        PostMessageW(g_lobbyHwnd, WM_MTM_LOBBY_VIS, g_lobbyVisible ? 0 : 1, 0);
    }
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
    LeaveCriticalSection(&g_lobbyCs);

    if (g_lobbyHwnd) {
        PostMessageW(g_lobbyHwnd, WM_MTM_LOBBY_SYNC_ROSTER, 0, 0);
    }
}

void __cdecl MTM_LobbyAddCat(unsigned long long saveId, const char* label)
{
    EnsureLobbyCs();
    EnterCriticalSection(&g_lobbyCs);
    /* Update existing cat entry if saveId already present, otherwise append */
    int updated = 0;
    for (int i = 0; i < g_rosterCount; i++) {
        if (g_roster[i].saveId == saveId) {
            strncpy_s(g_roster[i].label, sizeof(g_roster[i].label), label ? label : "", _TRUNCATE);
            updated = 1;
            break;
        }
    }
    if (!updated && g_rosterCount < MAX_ROSTER_CATS) {
        LobbyCatEntry* e = &g_roster[g_rosterCount++];
        e->saveId = saveId;
        strncpy_s(e->label, sizeof(e->label), label ? label : "", _TRUNCATE);
    }
    LeaveCriticalSection(&g_lobbyCs);

    if (g_lobbyHwnd) {
        PostMessageW(g_lobbyHwnd, WM_MTM_LOBBY_SYNC_ROSTER, 0, 0);
    }
}

void __cdecl MTM_LobbySetStatus(const char* utf8Status)
{
    if (!utf8Status) utf8Status = "";
    EnsureLobbyCs();
    EnterCriticalSection(&g_lobbyCs);
    strncpy_s(g_statusText, sizeof(g_statusText), utf8Status, _TRUNCATE);
    LeaveCriticalSection(&g_lobbyCs);

    if (g_lobbyHwnd) {
        PostMessageW(g_lobbyHwnd, WM_MTM_LOBBY_SYNC_STATUS, 0, 0);
    }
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
    LeaveCriticalSection(&g_lobbyCs);

    if (g_lobbyHwnd) {
        PostMessageW(g_lobbyHwnd, WM_MTM_LOBBY_SYNC_BANNER, 0, 0);
    }
}

void __cdecl MTM_LobbySetRoomCode(const char* utf8Code)
{
    char clean[LOBBY_ROOM_CAP];
    strncpy_s(clean, sizeof(clean), utf8Code ? utf8Code : "", _TRUNCATE);
    TrimWhitespaceInPlace(clean);

    EnsureLobbyCs();
    EnterCriticalSection(&g_lobbyCs);
    strncpy_s(g_roomCode, sizeof(g_roomCode), clean, _TRUNCATE);
    LeaveCriticalSection(&g_lobbyCs);

    if (g_lobbyHwnd) {
        PostMessageW(g_lobbyHwnd, WM_MTM_LOBBY_SYNC_ROOM, 0, 0);
    }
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
