/*
 * modthemew_overlay.h — Internal C/C++ bridge between ModTheMewBoot C modules
 * (modthemew_boot.c, modthemew_hud.c, modthemew_lobby.c) and the in-game
 * OpenGL wglSwapBuffers + Dear ImGui renderer (modthemew_overlay.cpp).
 */
#ifndef MODTHEMEW_OVERLAY_H
#define MODTHEMEW_OVERLAY_H

#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#include <windows.h>
#include <stddef.h>
#include "modthemew_api.h"

#ifdef __cplusplus
extern "C" {
#endif

/* Install (or lazily retry) the opengl32.dll!wglSwapBuffers MinHook detour.
 * Safe no-op when MODTHEMEW_SKIP_AUTO_BOOT=1 or already installed. */
int  MTM_OverlayEnsureHookInstalled(void);

/* Boot logger helper defined in modthemew_boot.c */
void MTM_InternalBootLog(const char* tag, const char* msg);

/* =========================================================================
 *  HUD & Multi-Line Script Editor internal bridge (modthemew_hud.c)
 * ========================================================================= */

#define MTM_HUD_STATUS_CAP  4096
#define MTM_HUD_LOG_CAP     32768
#define MTM_HUD_NOTICE_CAP  128

typedef struct MTM_HudScriptPreset {
    const char* titleUtf8;
    const char* codeUtf8;
} MTM_HudScriptPreset;

int  MTM_HudInternalIsVisible(void);
void MTM_HudInternalSetVisible(int visible);
void MTM_HudInternalToggle(void);
int  MTM_HudInternalIsScriptVisible(void);
void MTM_HudInternalSetScriptVisible(int visible);
void MTM_HudInternalToggleScript(void);
int  MTM_HudInternalGetErrorCount(void);
void MTM_HudInternalCopySnapshot(
    char*         statusOut,
    size_t        statusCap,
    char*         logOut,
    size_t        logCap,
    size_t*       logLenOut,
    char*         noticeOut,
    size_t        noticeCap,
    unsigned int* logVersionOut);
void MTM_HudInternalClearLog(void);
void MTM_HudInternalSetNotice(const char* noticeUtf8);
void MTM_HudInternalQueueEval(const char* luaCodeUtf8);
void MTM_HudInternalQueueReload(void);
int  MTM_HudInternalGetPresetCount(void);
const MTM_HudScriptPreset* MTM_HudInternalGetPreset(int index);
void MTM_HudInternalCopyFullLogToClipboard(HWND ownerHwnd);
void MTM_HudInternalDrainPendingCallbacks(void);

/* =========================================================================
 *  Retired-Cat VS Draft & Match Lobby internal bridge (modthemew_lobby.c)
 * ========================================================================= */

#define MTM_LOBBY_MAX_ROSTER  512
#define MTM_LOBBY_MAX_SQUAD   16
#define MTM_LOBBY_LABEL_CAP   192
#define MTM_LOBBY_STATUS_CAP  512
#define MTM_LOBBY_BANNER_CAP  512
#define MTM_LOBBY_ADDR_CAP    192
#define MTM_LOBBY_ROOM_CAP    64
#define MTM_LOBBY_MODE_COUNT  7
#define MTM_LOBBY_ARENA_COUNT 3

typedef struct MTM_LobbyCat {
    unsigned long long saveId;
    char               label[MTM_LOBBY_LABEL_CAP];
} MTM_LobbyCat;

typedef struct MTM_LobbySnapshot {
    int          rosterCount;
    MTM_LobbyCat roster[MTM_LOBBY_MAX_ROSTER];
    int          p1Count;
    MTM_LobbyCat p1[MTM_LOBBY_MAX_SQUAD];
    int          p2Count;
    MTM_LobbyCat p2[MTM_LOBBY_MAX_SQUAD];
    char         statusText[MTM_LOBBY_STATUS_CAP];
    char         bannerText[MTM_LOBBY_BANNER_CAP];
    int          bannerKind;
    char         roomCode[MTM_LOBBY_ROOM_CAP];
    unsigned int roomCodeVersion;
    char         addrText[MTM_LOBBY_ADDR_CAP];
    int          modeIdx;
    int          arenaIdx;
    int          isQueued;
} MTM_LobbySnapshot;

int  MTM_LobbyInternalIsVisible(void);
void MTM_LobbyInternalSetVisible(int visible);
void MTM_LobbyInternalToggle(void);
void MTM_LobbyInternalCopySnapshot(MTM_LobbySnapshot* outSnap);
void MTM_LobbyInternalSetModeIdx(int modeIdx);
void MTM_LobbyInternalSetArenaIdx(int arenaIdx);
void MTM_LobbyInternalSetRoomCodeFromUi(const char* roomUtf8);
void MTM_LobbyInternalSetAddrFromUi(const char* addrUtf8);
void MTM_LobbyInternalDraftCat(int rosterIndex, int team);
void MTM_LobbyInternalRemoveFromTeam(int team, int squadIndex);
void MTM_LobbyInternalClearSquads(void);
void MTM_LobbyInternalAutoDraft(int modeIdx);
void MTM_LobbyInternalQueueRefresh(void);
void MTM_LobbyInternalQueueLaunch(
    int         modeIdx,
    int         arenaIdx,
    const char* roomUtf8,
    const char* addrUtf8,
    const char* customStatusMsg);
void MTM_LobbyInternalQueueAction(const char* actionName, const char* statusMsg);
void MTM_LobbyInternalDrainPendingCallbacks(void);
const char* MTM_LobbyInternalGetModeLabel(int idx);
const char* MTM_LobbyInternalGetModeSlug(int idx);
const char* MTM_LobbyInternalGetArenaLabel(int idx);
const char* MTM_LobbyInternalGetArenaSlug(int idx);
void MTM_LobbyInternalCopyTextToClipboard(HWND ownerHwnd, const char* utf8Text);
unsigned int MTM_LobbyInternalGetStateVersion(void);
int  MTM_LobbyInternalHandleSwfCommand(
    HWND        ownerHwnd,
    const char* cmdUtf8,
    const char* argUtf8,
    char*       outBuf,
    int         outCap);
HWND MTM_OverlayGetGameHwnd(void);

#ifdef __cplusplus
}
#endif

#endif /* MODTHEMEW_OVERLAY_H */
