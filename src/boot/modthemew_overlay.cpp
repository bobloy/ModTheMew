/*
 * modthemew_overlay.cpp — In-game OpenGL (wglSwapBuffers) + per-window WndProc +
 * Dear ImGui v1.92.9b overlay host inside ModTheMewBoot.dll.
 *
 * Responsibilities:
 *   1. Hooks opengl32.dll!wglSwapBuffers via static MinHook (never gdi32!SwapBuffers
 *      to avoid double-rendering; skipped when MODTHEMEW_SKIP_AUTO_BOOT=1).
 *   2. Saves & restores full OpenGL state (draw/read FBO, viewport, scissor box & test,
 *      GL_FRAMEBUFFER_SRGB, GL_PIXEL_UNPACK_BUFFER_BINDING, unpack skip rows/pixels)
 *      around ImGui rendering on FBO 0.
 *   3. Subclasses this process's Mewgenics HWND WndProc for 2-window focus-safe
 *      F8/F9 hotkey toggling and strict mouse/keyboard input isolation whenever
 *      interactive overlay windows are open.
 *   4. Renders retained JSON panels (7 MTM_Overlay* C-ABI exports), click-through
 *      auto-expiring toasts, F8 Status & Lua Console HUD + Multi-Line Script Editor,
 *      and F9 Retired-Cat VS Draft & Online Matchmaking Lobby directly in the game
 *      framebuffer with deadlock-free post-render callback dispatch.
 */
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#define MTM_BOOT_BUILD 1
#include <windows.h>
#include <windowsx.h>
#include <gl/GL.h>

#include <algorithm>
#include <atomic>
#include <cctype>
#include <cmath>
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <memory>
#include <string>
#include <tuple>
#include <unordered_map>
#include <utility>
#include <vector>

#include "MinHook.h"
#include "modthemew_api.h"
#include "modthemew_overlay.h"

#include "imgui.h"
#include "imgui_impl_win32.h"
#include "imgui_impl_opengl3.h"

extern IMGUI_IMPL_API LRESULT ImGui_ImplWin32_WndProcHandler(
    HWND hWnd, UINT msg, WPARAM wParam, LPARAM lParam);

/* OpenGL 3.x+ enums missing from Windows SDK <gl/GL.h> */
#ifndef GL_DRAW_FRAMEBUFFER_BINDING
#define GL_DRAW_FRAMEBUFFER_BINDING     0x8CA6
#endif
#ifndef GL_READ_FRAMEBUFFER_BINDING
#define GL_READ_FRAMEBUFFER_BINDING     0x8CAA
#endif
#ifndef GL_READ_FRAMEBUFFER
#define GL_READ_FRAMEBUFFER             0x8CA8
#endif
#ifndef GL_DRAW_FRAMEBUFFER
#define GL_DRAW_FRAMEBUFFER             0x8CA9
#endif
#ifndef GL_FRAMEBUFFER
#define GL_FRAMEBUFFER                  0x8D40
#endif
#ifndef GL_FRAMEBUFFER_SRGB
#define GL_FRAMEBUFFER_SRGB             0x8DB9
#endif
#ifndef GL_PIXEL_UNPACK_BUFFER
#define GL_PIXEL_UNPACK_BUFFER          0x88EC
#endif
#ifndef GL_PIXEL_UNPACK_BUFFER_BINDING
#define GL_PIXEL_UNPACK_BUFFER_BINDING  0x88EF
#endif

namespace {

typedef BOOL (WINAPI* PFN_wglSwapBuffers)(HDC hDc);
typedef void (APIENTRY* PFN_glBindFramebuffer)(GLenum target, GLuint framebuffer);
typedef void (APIENTRY* PFN_glBindBuffer)(GLenum target, GLuint buffer);

static constexpr size_t kMaxPanels              = 128;
static constexpr size_t kMaxToasts              = 16;
static constexpr size_t kHudInputCap            = 65536;
static constexpr size_t kScriptEditCap          = 256 * 1024;
static constexpr int    kMaxJsonDepth           = 32;

/* =========================================================================
 *  Critical Sections & Synchronization Primitives
 * ========================================================================= */

static INIT_ONCE        g_overlayInitOnce = INIT_ONCE_STATIC_INIT;
static CRITICAL_SECTION g_stateCs;   /* Protects g_panels, g_panelCallbacks, g_toasts */
static CRITICAL_SECTION g_imguiCs;   /* Serializes ImGui context access between WndProc & SwapBuffers */
static CRITICAL_SECTION g_rectCs;    /* Protects g_interactiveRects for lock-light WndProc hit tests */
static CRITICAL_SECTION g_hookInitCs;/* Serializes wglSwapBuffers hook installation */
static CRITICAL_SECTION g_swfCs;     /* Protects g_swfBridge and SWF text-capture callback */

static BOOL CALLBACK InitOverlayCsCallback(PINIT_ONCE, PVOID, PVOID*)
{
    InitializeCriticalSection(&g_stateCs);
    InitializeCriticalSection(&g_imguiCs);
    InitializeCriticalSection(&g_rectCs);
    InitializeCriticalSection(&g_hookInitCs);
    InitializeCriticalSection(&g_swfCs);
    return TRUE;
}

static void EnsureOverlayCs()
{
    InitOnceExecuteOnce(&g_overlayInitOnce, InitOverlayCsCallback, nullptr, nullptr);
}

struct ScopedCs {
    CRITICAL_SECTION* cs;
    explicit ScopedCs(CRITICAL_SECTION* c) : cs(c) { EnterCriticalSection(cs); }
    ~ScopedCs() { LeaveCriticalSection(cs); }
    ScopedCs(const ScopedCs&) = delete;
    ScopedCs& operator=(const ScopedCs&) = delete;
};

/* =========================================================================
 *  OpenGL / Win32 Hook State
 * ========================================================================= */

static PFN_wglSwapBuffers    o_wglSwapBuffers      = nullptr;
static PFN_glBindFramebuffer pfn_glBindFramebuffer = nullptr;
static PFN_glBindBuffer      pfn_glBindBuffer      = nullptr;

static std::atomic<bool>     g_hookInstalled{ false };
static std::atomic<bool>     g_overlayAvailable{ false };
static std::atomic<bool>     g_anyInteractiveOpen{ false };
static std::atomic<bool>     g_wantCaptureMouse{ false };
static std::atomic<bool>     g_wantCaptureKeyboard{ false };
static std::atomic<bool>     g_modalBackdropActive{ false };
static std::atomic<uint32_t> g_swallowedMouseMask{ 0 };
static std::atomic<bool>     g_swfTextCaptureActive{ false };

static MTM_SwfBridge              g_swfBridge{};
static MTM_SwfTextInputCallbackFn g_swfTextCb = nullptr;
static void*                      g_swfTextUd = nullptr;

static bool CopySwfBridge(MTM_SwfBridge& out)
{
    EnsureOverlayCs();
    ScopedCs lock(&g_swfCs);
    if (g_swfBridge.structSize < static_cast<int>(sizeof(MTM_SwfBridge)) || !g_swfBridge.IsAvailable) {
        memset(&out, 0, sizeof(out));
        return false;
    }
    out = g_swfBridge;
    return true;
}

static bool IsSwfUiActive()
{
    MTM_SwfBridge b{};
    if (!CopySwfBridge(b) || !b.IsAvailable) return false;
    return b.IsAvailable() != 0;
}

static std::string ReadClipboardUtf8(HWND hwnd)
{
    std::string out;
    if (!OpenClipboard(hwnd)) return out;
    HANDLE hData = GetClipboardData(CF_UNICODETEXT);
    if (hData) {
        const wchar_t* wide = static_cast<const wchar_t*>(GlobalLock(hData));
        if (wide) {
            int n = WideCharToMultiByte(CP_UTF8, 0, wide, -1, nullptr, 0, nullptr, nullptr);
            if (n > 1) {
                out.resize(static_cast<size_t>(n - 1));
                WideCharToMultiByte(CP_UTF8, 0, wide, -1, &out[0], n, nullptr, nullptr);
            }
            GlobalUnlock(hData);
        }
    }
    CloseClipboard();
    return out;
}

static void DispatchSwfTextEvent(int kind, const char* utf8Text)
{
    MTM_SwfTextInputCallbackFn cb = nullptr;
    void* ud = nullptr;
    {
        EnsureOverlayCs();
        ScopedCs lock(&g_swfCs);
        cb = g_swfTextCb;
        ud = g_swfTextUd;
    }
    if (cb) {
        cb(kind, utf8Text ? utf8Text : "", ud);
    }
}

static ImGuiContext*         g_imguiCtx            = nullptr;
static bool                  g_imguiReady          = false;
static HWND                  g_gameHwnd            = nullptr;
static HGLRC                 g_glContext           = nullptr;
static WNDPROC               g_origWndProc         = nullptr;
static ImFont*               g_fontUi              = nullptr;
static ImFont*               g_fontBold            = nullptr;
static ImFont*               g_fontMono            = nullptr;

struct OverlayRect {
    float x0;
    float y0;
    float x1;
    float y1;
};

static std::vector<OverlayRect> g_interactiveRects;

/* =========================================================================
 *  Self-Contained Zero-Dependency JSON Parser & Serializer
 * ========================================================================= */

struct JsonVal {
    enum class Type { Null, Bool, Number, String, Array, Object };

    Type type = Type::Null;
    bool bVal = false;
    double nVal = 0.0;
    std::string sVal;
    std::vector<JsonVal> aVal;
    std::vector<std::pair<std::string, JsonVal>> oVal;

    const JsonVal* Find(const char* key) const
    {
        if (type != Type::Object || !key) return nullptr;
        for (const auto& kv : oVal) {
            if (kv.first == key) return &kv.second;
        }
        return nullptr;
    }

    bool Has(const char* key) const { return Find(key) != nullptr; }

    std::string GetString(const char* key, const std::string& def = "") const
    {
        const JsonVal* v = Find(key);
        if (!v) return def;
        if (v->type == Type::String) return v->sVal;
        return def;
    }

    bool GetBool(const char* key, bool def = false) const
    {
        const JsonVal* v = Find(key);
        if (!v) return def;
        if (v->type == Type::Bool) return v->bVal;
        if (v->type == Type::Number) return v->nVal != 0.0;
        return def;
    }

    double GetDouble(const char* key, double def = 0.0) const
    {
        const JsonVal* v = Find(key);
        if (!v) return def;
        if (v->type == Type::Number) return v->nVal;
        return def;
    }

    float GetFloat(const char* key, float def = 0.0f) const
    {
        return static_cast<float>(GetDouble(key, static_cast<double>(def)));
    }

    int GetInt(const char* key, int def = 0) const
    {
        return static_cast<int>(GetDouble(key, static_cast<double>(def)));
    }
};

static void AppendUtf8Codepoint(std::string& out, uint32_t cp)
{
    if (cp <= 0x7Fu) {
        out.push_back(static_cast<char>(cp));
    } else if (cp <= 0x7FFu) {
        out.push_back(static_cast<char>(0xC0u | (cp >> 6)));
        out.push_back(static_cast<char>(0x80u | (cp & 0x3Fu)));
    } else if (cp <= 0xFFFFu) {
        out.push_back(static_cast<char>(0xE0u | (cp >> 12)));
        out.push_back(static_cast<char>(0x80u | ((cp >> 6) & 0x3Fu)));
        out.push_back(static_cast<char>(0x80u | (cp & 0x3Fu)));
    } else if (cp <= 0x10FFFFu) {
        out.push_back(static_cast<char>(0xF0u | (cp >> 18)));
        out.push_back(static_cast<char>(0x80u | ((cp >> 12) & 0x3Fu)));
        out.push_back(static_cast<char>(0x80u | ((cp >> 6) & 0x3Fu)));
        out.push_back(static_cast<char>(0x80u | (cp & 0x3Fu)));
    }
}

struct JsonParser {
    const char* s;
    size_t len;
    size_t pos;

    void SkipWs()
    {
        while (pos < len) {
            unsigned char c = static_cast<unsigned char>(s[pos]);
            if (c == ' ' || c == '\t' || c == '\r' || c == '\n') pos++;
            else break;
        }
    }

    bool ParseHex4(uint16_t& out)
    {
        if (pos + 4 > len) return false;
        uint16_t v = 0;
        for (int i = 0; i < 4; i++) {
            char c = s[pos++];
            v <<= 4;
            if (c >= '0' && c <= '9') v |= static_cast<uint16_t>(c - '0');
            else if (c >= 'a' && c <= 'f') v |= static_cast<uint16_t>(10 + (c - 'a'));
            else if (c >= 'A' && c <= 'F') v |= static_cast<uint16_t>(10 + (c - 'A'));
            else return false;
        }
        out = v;
        return true;
    }

    bool ParseString(std::string& out)
    {
        SkipWs();
        if (pos >= len || s[pos] != '"') return false;
        pos++;
        out.clear();
        while (pos < len) {
            char c = s[pos++];
            if (c == '"') return true;
            if (c == '\\') {
                if (pos >= len) return false;
                char esc = s[pos++];
                switch (esc) {
                case '"':  out.push_back('"'); break;
                case '\\': out.push_back('\\'); break;
                case '/':  out.push_back('/'); break;
                case 'b':  out.push_back('\b'); break;
                case 'f':  out.push_back('\f'); break;
                case 'n':  out.push_back('\n'); break;
                case 'r':  out.push_back('\r'); break;
                case 't':  out.push_back('\t'); break;
                case 'u': {
                    uint16_t u1 = 0;
                    if (!ParseHex4(u1)) return false;
                    uint32_t cp = u1;
                    if (u1 >= 0xD800u && u1 <= 0xDBFFu) {
                        if (pos + 6 <= len && s[pos] == '\\' && s[pos + 1] == 'u') {
                            size_t saved = pos;
                            pos += 2;
                            uint16_t u2 = 0;
                            if (ParseHex4(u2) && u2 >= 0xDC00u && u2 <= 0xDFFFu) {
                                cp = 0x10000u + ((static_cast<uint32_t>(u1 - 0xD800u) << 10) |
                                                 static_cast<uint32_t>(u2 - 0xDC00u));
                            } else {
                                pos = saved;
                            }
                        }
                    }
                    AppendUtf8Codepoint(out, cp);
                    break;
                }
                default:
                    return false;
                }
            } else if (static_cast<unsigned char>(c) < 0x20u) {
                return false;
            } else {
                out.push_back(c);
            }
        }
        return false;
    }

    bool ParseValue(JsonVal& out, int depth)
    {
        if (depth > kMaxJsonDepth) return false;
        SkipWs();
        if (pos >= len) return false;
        char c = s[pos];
        if (c == '{') {
            pos++;
            out = JsonVal{};
            out.type = JsonVal::Type::Object;
            SkipWs();
            if (pos < len && s[pos] == '}') { pos++; return true; }
            while (pos < len) {
                std::string key;
                if (!ParseString(key)) return false;
                SkipWs();
                if (pos >= len || s[pos] != ':') return false;
                pos++;
                JsonVal val;
                if (!ParseValue(val, depth + 1)) return false;
                out.oVal.emplace_back(std::move(key), std::move(val));
                SkipWs();
                if (pos < len && s[pos] == ',') { pos++; continue; }
                if (pos < len && s[pos] == '}') { pos++; return true; }
                return false;
            }
            return false;
        }
        if (c == '[') {
            pos++;
            out = JsonVal{};
            out.type = JsonVal::Type::Array;
            SkipWs();
            if (pos < len && s[pos] == ']') { pos++; return true; }
            while (pos < len) {
                JsonVal elem;
                if (!ParseValue(elem, depth + 1)) return false;
                out.aVal.push_back(std::move(elem));
                SkipWs();
                if (pos < len && s[pos] == ',') { pos++; continue; }
                if (pos < len && s[pos] == ']') { pos++; return true; }
                return false;
            }
            return false;
        }
        if (c == '"') {
            out = JsonVal{};
            out.type = JsonVal::Type::String;
            return ParseString(out.sVal);
        }
        if (c == 't' && pos + 4 <= len && memcmp(s + pos, "true", 4) == 0) {
            pos += 4;
            out = JsonVal{};
            out.type = JsonVal::Type::Bool;
            out.bVal = true;
            return true;
        }
        if (c == 'f' && pos + 5 <= len && memcmp(s + pos, "false", 5) == 0) {
            pos += 5;
            out = JsonVal{};
            out.type = JsonVal::Type::Bool;
            out.bVal = false;
            return true;
        }
        if (c == 'n' && pos + 4 <= len && memcmp(s + pos, "null", 4) == 0) {
            pos += 4;
            out = JsonVal{};
            out.type = JsonVal::Type::Null;
            return true;
        }
        if (c == '-' || (c >= '0' && c <= '9')) {
            const char* start = s + pos;
            char* endPtr = nullptr;
            double v = strtod(start, &endPtr);
            if (!endPtr || endPtr == start) return false;
            pos = static_cast<size_t>(endPtr - s);
            out = JsonVal{};
            out.type = JsonVal::Type::Number;
            out.nVal = v;
            return true;
        }
        return false;
    }
};

static bool ParseJsonRootObject(const char* utf8, JsonVal& outRoot)
{
    if (!utf8 || !utf8[0]) return false;
    JsonParser p{ utf8, strlen(utf8), 0 };
    if (!p.ParseValue(outRoot, 0)) return false;
    p.SkipWs();
    if (p.pos != p.len) return false;
    return outRoot.type == JsonVal::Type::Object;
}

static void AppendJsonEscapedStr(std::string& dst, const std::string& raw)
{
    dst.push_back('"');
    for (unsigned char c : raw) {
        switch (c) {
        case '"':  dst += "\\\""; break;
        case '\\': dst += "\\\\"; break;
        case '\b': dst += "\\b"; break;
        case '\f': dst += "\\f"; break;
        case '\n': dst += "\\n"; break;
        case '\r': dst += "\\r"; break;
        case '\t': dst += "\\t"; break;
        default:
            if (c < 0x20u) {
                char buf[8];
                snprintf(buf, sizeof(buf), "\\u%04x", static_cast<unsigned>(c));
                dst += buf;
            } else {
                dst.push_back(static_cast<char>(c));
            }
            break;
        }
    }
    dst.push_back('"');
}

static bool ParseHexColor(const std::string& hex, ImVec4& out)
{
    if (hex.empty()) return false;
    const char* p = hex.c_str();
    if (*p == '#') p++;
    size_t n = strlen(p);
    if (n != 6 && n != 8) return false;
    auto hexByte = [](const char* s, uint8_t& b) -> bool {
        auto nibble = [](char c) -> int {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'a' && c <= 'f') return 10 + (c - 'a');
            if (c >= 'A' && c <= 'F') return 10 + (c - 'A');
            return -1;
        };
        int hi = nibble(s[0]);
        int lo = nibble(s[1]);
        if (hi < 0 || lo < 0) return false;
        b = static_cast<uint8_t>((hi << 4) | lo);
        return true;
    };
    uint8_t r = 0, g = 0, b = 0, a = 255;
    if (!hexByte(p, r) || !hexByte(p + 2, g) || !hexByte(p + 4, b)) return false;
    if (n == 8 && !hexByte(p + 6, a)) return false;
    out = ImVec4(r / 255.0f, g / 255.0f, b / 255.0f, a / 255.0f);
    return true;
}

/* =========================================================================
 *  Retained JSON Panel & Toast Data Model
 * ========================================================================= */

struct WidgetSpec {
    std::string type;
    std::string id;
    std::string label;
    std::string align;
    std::string placeholder;
    std::string overlayText;
    std::string value;
    bool        hasValue = false;
    bool        muted = false;
    bool        wrap = true;
    bool        hasWrap = false;
    bool        enabled = true;
    bool        readOnly = false;
    bool        accent = false;
    bool        sameLine = false;
    bool        checked = false;
    bool        hasChecked = false;
    float       width = 0.0f;
    float       height = 0.0f;
    float       fraction = 0.0f;
    float       spacing = 8.0f;
    int         maxLen = 256;
    int         selectedIndex = 0;
    bool        hasSelectedIndex = false;
    bool        hasColor = false;
    ImVec4      color = ImVec4(1, 1, 1, 1);
    std::vector<std::string> items;
    std::vector<WidgetSpec>  children;
};

struct OverlayPanel {
    std::string id;
    std::string title;
    std::string anchor = "center";
    float       offsetX = 0.0f;
    float       offsetY = 0.0f;
    float       width = 420.0f;
    float       height = 0.0f;
    bool        visible = true;
    bool        draggable = false;
    bool        closable = false;
    bool        titleBar = false;
    bool        dimBackground = false;
    int         accentKind = MTM_OVERLAY_ACCENT_NONE;
    bool        useSwf = true;
    std::string rawSpecJson;
    bool        repositionPending = true;
    std::vector<WidgetSpec> widgets;

    std::unordered_map<std::string, std::string> textState;
    std::unordered_map<std::string, std::string> lastSpecText;
    std::unordered_map<std::string, int>         intState;
    std::unordered_map<std::string, int>         lastSpecInt;
    std::unordered_map<std::string, bool>        boolState;
    std::unordered_map<std::string, bool>        lastSpecBool;
};

struct PanelCallbackReg {
    MTM_OverlayActionCallbackFn cb = nullptr;
    void*                       userData = nullptr;
};

struct ToastItem {
    uint64_t    id = 0;
    std::string text;
    uint64_t    createdMs = 0;
    int         durationMs = 3000;
    int         kind = MTM_TOAST_INFO;
};

struct PendingPanelAction {
    std::string panelId;
    std::string widgetId;
    std::string payloadJson;
};

static std::vector<OverlayPanel>                         g_panels;
static std::unordered_map<std::string, PanelCallbackReg> g_panelCallbacks;
static std::vector<ToastItem>                            g_toasts;
static uint64_t                                          g_nextToastId = 1;

static bool ParseWidgetSpec(const JsonVal& obj, WidgetSpec& w, int depth)
{
    if (obj.type != JsonVal::Type::Object || depth > 8) return false;
    w = WidgetSpec{};
    w.type = obj.GetString("type", "text");
    w.id   = obj.GetString("id", "");

    if (obj.Has("label")) w.label = obj.GetString("label", "");
    else if (obj.Has("text")) w.label = obj.GetString("text", "");

    w.align       = obj.GetString("align", "");
    w.placeholder = obj.GetString("placeholder", "");
    w.overlayText = obj.GetString("overlayText", "");
    if (obj.Has("value")) {
        w.value = obj.GetString("value", "");
        w.hasValue = true;
    }
    w.muted    = obj.GetBool("muted", false);
    if (obj.Has("wrap")) {
        w.wrap = obj.GetBool("wrap", true);
        w.hasWrap = true;
    }
    w.enabled  = obj.GetBool("enabled", true);
    w.readOnly = obj.GetBool("readOnly", false);
    w.accent   = obj.GetBool("accent", false);
    w.sameLine = obj.GetBool("sameLine", false);
    if (obj.Has("checked")) {
        w.checked = obj.GetBool("checked", false);
        w.hasChecked = true;
    }
    w.width    = obj.GetFloat("width", 0.0f);
    w.height   = obj.GetFloat("height", 0.0f);
    w.fraction = obj.GetFloat("fraction", 0.0f);
    w.spacing  = obj.GetFloat("spacing", 8.0f);
    w.maxLen   = std::clamp(obj.GetInt("maxLen", 256), 16, 4096);
    if (obj.Has("selectedIndex")) {
        w.selectedIndex = obj.GetInt("selectedIndex", 0);
        w.hasSelectedIndex = true;
    }
    if (obj.Has("color")) {
        w.hasColor = ParseHexColor(obj.GetString("color", ""), w.color);
    }

    if (const JsonVal* itemsVal = obj.Find("items")) {
        if (itemsVal->type == JsonVal::Type::Array) {
            w.items.reserve(itemsVal->aVal.size());
            for (const auto& it : itemsVal->aVal) {
                if (it.type == JsonVal::Type::String) {
                    w.items.push_back(it.sVal);
                } else if (it.type == JsonVal::Type::Number) {
                    char nb[64];
                    snprintf(nb, sizeof(nb), "%g", it.nVal);
                    w.items.emplace_back(nb);
                }
            }
        }
    }

    const JsonVal* kidsVal = obj.Find("widgets");
    if (!kidsVal) kidsVal = obj.Find("children");
    if (kidsVal && kidsVal->type == JsonVal::Type::Array) {
        w.children.reserve(kidsVal->aVal.size());
        for (const auto& kv : kidsVal->aVal) {
            WidgetSpec child;
            if (ParseWidgetSpec(kv, child, depth + 1)) {
                w.children.push_back(std::move(child));
            }
        }
    }
    return true;
}

static void SyncPanelWidgetFormDefaults(OverlayPanel& panel, const std::vector<WidgetSpec>& widgets)
{
    for (const auto& w : widgets) {
        if (w.type == "row") {
            SyncPanelWidgetFormDefaults(panel, w.children);
            continue;
        }
        if (w.id.empty()) continue;

        if (w.type == "input_text") {
            auto it = panel.textState.find(w.id);
            if (it == panel.textState.end()) {
                panel.textState[w.id]    = w.hasValue ? w.value : "";
                panel.lastSpecText[w.id] = panel.textState[w.id];
            } else if (w.hasValue) {
                auto prevIt = panel.lastSpecText.find(w.id);
                if (prevIt == panel.lastSpecText.end() || prevIt->second != w.value) {
                    panel.textState[w.id]    = w.value;
                    panel.lastSpecText[w.id] = w.value;
                }
            }
        } else if (w.type == "combo" || w.type == "list") {
            int defIdx = w.hasSelectedIndex ? w.selectedIndex : (w.type == "combo" ? 0 : -1);
            auto it = panel.intState.find(w.id);
            if (it == panel.intState.end()) {
                panel.intState[w.id]    = defIdx;
                panel.lastSpecInt[w.id] = defIdx;
            } else if (w.hasSelectedIndex) {
                auto prevIt = panel.lastSpecInt.find(w.id);
                if (prevIt == panel.lastSpecInt.end() || prevIt->second != defIdx) {
                    panel.intState[w.id]    = defIdx;
                    panel.lastSpecInt[w.id] = defIdx;
                }
            }
        } else if (w.type == "checkbox") {
            bool defVal = w.hasChecked ? w.checked : false;
            auto it = panel.boolState.find(w.id);
            if (it == panel.boolState.end()) {
                panel.boolState[w.id]    = defVal;
                panel.lastSpecBool[w.id] = defVal;
            } else if (w.hasChecked) {
                auto prevIt = panel.lastSpecBool.find(w.id);
                if (prevIt == panel.lastSpecBool.end() || prevIt->second != defVal) {
                    panel.boolState[w.id]    = defVal;
                    panel.lastSpecBool[w.id] = defVal;
                }
            }
        }
    }
}

static void CollectFormPayloadFields(
    const OverlayPanel&            panel,
    const std::vector<WidgetSpec>& widgets,
    std::string&                   out,
    bool&                          first)
{
    auto appendComma = [&]() {
        if (!first) out.push_back(',');
        first = false;
    };

    for (const auto& w : widgets) {
        if (w.type == "row") {
            CollectFormPayloadFields(panel, w.children, out, first);
            continue;
        }
        if (w.id.empty()) continue;

        if (w.type == "input_text") {
            auto it = panel.textState.find(w.id);
            const std::string& val = (it != panel.textState.end()) ? it->second : w.value;
            appendComma();
            AppendJsonEscapedStr(out, w.id);
            out.push_back(':');
            AppendJsonEscapedStr(out, val);
        } else if (w.type == "combo" || w.type == "list") {
            auto it = panel.intState.find(w.id);
            int idx = (it != panel.intState.end()) ? it->second : w.selectedIndex;
            if (idx >= 0 && static_cast<size_t>(idx) < w.items.size()) {
                appendComma();
                AppendJsonEscapedStr(out, w.id);
                out.push_back(':');
                AppendJsonEscapedStr(out, w.items[static_cast<size_t>(idx)]);
            }
            appendComma();
            AppendJsonEscapedStr(out, w.id + "Index");
            out.push_back(':');
            out += std::to_string(idx);
        } else if (w.type == "checkbox") {
            auto it = panel.boolState.find(w.id);
            bool checked = (it != panel.boolState.end()) ? it->second : w.checked;
            appendComma();
            AppendJsonEscapedStr(out, w.id);
            out += checked ? ":true" : ":false";
        }
    }
}

static std::string BuildPanelPayloadJson(const OverlayPanel& panel)
{
    std::string out = "{";
    bool first = true;
    CollectFormPayloadFields(panel, panel.widgets, out, first);
    out.push_back('}');
    return out;
}

/* =========================================================================
 *  Theme & Accent Palette
 * ========================================================================= */

static ImVec4 GetAccentBarColor(int accentKind)
{
    switch (accentKind) {
    case MTM_OVERLAY_ACCENT_GOLD:    return ImVec4(0.831f, 0.635f, 0.165f, 1.0f); /* #D4A22A */
    case MTM_OVERLAY_ACCENT_CRIMSON: return ImVec4(0.769f, 0.220f, 0.243f, 1.0f); /* #C4383E */
    case MTM_OVERLAY_ACCENT_BLUE:    return ImVec4(0.290f, 0.525f, 0.831f, 1.0f); /* #4A86D4 */
    default:                         return ImVec4(0.320f, 0.380f, 0.480f, 1.0f);
    }
}

static ImVec4 GetAccentHeadlineColor(int accentKind)
{
    switch (accentKind) {
    case MTM_OVERLAY_ACCENT_GOLD:    return ImVec4(1.000f, 0.855f, 0.361f, 1.0f); /* #FFDA5C */
    case MTM_OVERLAY_ACCENT_CRIMSON: return ImVec4(1.000f, 0.463f, 0.463f, 1.0f); /* #FF7676 */
    case MTM_OVERLAY_ACCENT_BLUE:    return ImVec4(0.549f, 0.776f, 1.000f, 1.0f); /* #8CC6FF */
    default:                         return ImVec4(0.941f, 0.957f, 0.980f, 1.0f); /* #F0F4FA */
    }
}

static void ApplyOverlayTheme()
{
    ImGuiStyle& s = ImGui::GetStyle();
    ImGui::StyleColorsDark(&s);

    s.WindowRounding    = 6.0f;
    s.ChildRounding     = 4.0f;
    s.FrameRounding     = 4.0f;
    s.PopupRounding     = 4.0f;
    s.ScrollbarRounding = 4.0f;
    s.GrabRounding      = 4.0f;
    s.TabRounding       = 4.0f;
    s.WindowBorderSize  = 1.0f;
    s.FrameBorderSize   = 1.0f;
    s.WindowPadding     = ImVec2(12.0f, 10.0f);
    s.FramePadding      = ImVec2(8.0f, 5.0f);
    s.ItemSpacing       = ImVec2(8.0f, 6.0f);
    s.ScrollbarSize     = 12.0f;

    ImVec4* c = s.Colors;
    c[ImGuiCol_Text]                 = ImVec4(0.91f, 0.94f, 0.97f, 1.00f);
    c[ImGuiCol_TextDisabled]         = ImVec4(0.52f, 0.58f, 0.67f, 1.00f);
    c[ImGuiCol_WindowBg]             = ImVec4(0.08f, 0.10f, 0.14f, 0.95f);
    c[ImGuiCol_ChildBg]              = ImVec4(0.10f, 0.12f, 0.17f, 0.92f);
    c[ImGuiCol_PopupBg]              = ImVec4(0.09f, 0.11f, 0.16f, 0.98f);
    c[ImGuiCol_Border]               = ImVec4(0.24f, 0.29f, 0.39f, 0.85f);
    c[ImGuiCol_FrameBg]              = ImVec4(0.13f, 0.16f, 0.22f, 1.00f);
    c[ImGuiCol_FrameBgHovered]       = ImVec4(0.18f, 0.22f, 0.30f, 1.00f);
    c[ImGuiCol_FrameBgActive]        = ImVec4(0.22f, 0.28f, 0.38f, 1.00f);
    c[ImGuiCol_TitleBg]              = ImVec4(0.07f, 0.09f, 0.13f, 0.98f);
    c[ImGuiCol_TitleBgActive]        = ImVec4(0.11f, 0.15f, 0.22f, 0.98f);
    c[ImGuiCol_TitleBgCollapsed]     = ImVec4(0.07f, 0.09f, 0.13f, 0.85f);
    c[ImGuiCol_Button]               = ImVec4(0.18f, 0.23f, 0.32f, 1.00f);
    c[ImGuiCol_ButtonHovered]        = ImVec4(0.25f, 0.33f, 0.45f, 1.00f);
    c[ImGuiCol_ButtonActive]         = ImVec4(0.30f, 0.40f, 0.56f, 1.00f);
    c[ImGuiCol_Header]               = ImVec4(0.20f, 0.28f, 0.40f, 0.85f);
    c[ImGuiCol_HeaderHovered]        = ImVec4(0.26f, 0.37f, 0.54f, 0.95f);
    c[ImGuiCol_HeaderActive]         = ImVec4(0.32f, 0.45f, 0.65f, 1.00f);
    c[ImGuiCol_Separator]            = ImVec4(0.25f, 0.31f, 0.42f, 0.80f);
    c[ImGuiCol_CheckMark]            = ImVec4(0.55f, 0.78f, 1.00f, 1.00f);
    c[ImGuiCol_PlotHistogram]        = ImVec4(0.29f, 0.53f, 0.83f, 1.00f);
    c[ImGuiCol_ResizeGrip]           = ImVec4(0.29f, 0.53f, 0.83f, 0.35f);
    c[ImGuiCol_ResizeGripHovered]    = ImVec4(0.29f, 0.53f, 0.83f, 0.70f);
    c[ImGuiCol_ResizeGripActive]     = ImVec4(0.29f, 0.53f, 0.83f, 0.95f);
}

static bool FileExistsA(const char* path)
{
    DWORD attr = GetFileAttributesA(path);
    return (attr != INVALID_FILE_ATTRIBUTES) && ((attr & FILE_ATTRIBUTE_DIRECTORY) == 0);
}

static void LoadOverlayFonts()
{
    ImGuiIO& io = ImGui::GetIO();
    g_fontUi = nullptr;
    g_fontBold = nullptr;
    g_fontMono = nullptr;

    char winDir[MAX_PATH] = "";
    UINT n = GetWindowsDirectoryA(winDir, sizeof(winDir));
    if (n > 0 && n < MAX_PATH - 32) {
        char pathUi[MAX_PATH];
        char pathBold[MAX_PATH];
        char pathMono[MAX_PATH];
        snprintf(pathUi,   sizeof(pathUi),   "%s\\Fonts\\segoeui.ttf",  winDir);
        snprintf(pathBold, sizeof(pathBold), "%s\\Fonts\\segoeuib.ttf", winDir);
        snprintf(pathMono, sizeof(pathMono), "%s\\Fonts\\consola.ttf",  winDir);

        if (FileExistsA(pathUi)) {
            g_fontUi = io.Fonts->AddFontFromFileTTF(pathUi, 16.0f);
        }
        if (FileExistsA(pathBold)) {
            g_fontBold = io.Fonts->AddFontFromFileTTF(pathBold, 16.0f);
        }
        if (FileExistsA(pathMono)) {
            g_fontMono = io.Fonts->AddFontFromFileTTF(pathMono, 14.0f);
        }
    }

    if (!g_fontUi) {
        g_fontUi = io.Fonts->AddFontDefault();
    }
    if (!g_fontBold) {
        g_fontBold = g_fontUi;
    }
    if (!g_fontMono) {
        g_fontMono = g_fontUi;
    }
    io.FontDefault = g_fontUi;
}

/* =========================================================================
 *  Retained JSON Panel Rendering
 * ========================================================================= */

static void RenderAlignedText(
    const std::string& text,
    const std::string& align,
    bool               wrap,
    const ImVec4&      color)
{
    ImGui::PushStyleColor(ImGuiCol_Text, color);
    const float availW = ImGui::GetContentRegionAvail().x;
    if (align == "center" || align == "right") {
        /* Render line-by-line centered/right-aligned; fall back to wrapped if a single line overflows */
        size_t start = 0;
        while (start <= text.size()) {
            size_t nl = text.find('\n', start);
            std::string line = (nl == std::string::npos) ? text.substr(start) : text.substr(start, nl - start);
            ImVec2 sz = ImGui::CalcTextSize(line.c_str());
            if (sz.x < availW) {
                float pad = (align == "center") ? (availW - sz.x) * 0.5f : (availW - sz.x);
                if (pad > 0.0f) ImGui::SetCursorPosX(ImGui::GetCursorPosX() + pad);
                ImGui::TextUnformatted(line.c_str());
            } else if (wrap) {
                ImGui::PushTextWrapPos(ImGui::GetCursorPosX() + availW);
                ImGui::TextUnformatted(line.c_str());
                ImGui::PopTextWrapPos();
            } else {
                ImGui::TextUnformatted(line.c_str());
            }
            if (nl == std::string::npos) break;
            start = nl + 1;
        }
    } else if (wrap) {
        ImGui::PushTextWrapPos(ImGui::GetCursorPosX() + availW);
        ImGui::TextUnformatted(text.c_str());
        ImGui::PopTextWrapPos();
    } else {
        ImGui::TextUnformatted(text.c_str());
    }
    ImGui::PopStyleColor();
}

static float EstimateRowChildWidth(const WidgetSpec& w)
{
    const ImGuiStyle& st = ImGui::GetStyle();
    if (w.width > 0.0f) return w.width;
    if (w.type == "button") {
        ImVec2 ts = ImGui::CalcTextSize(w.label.c_str());
        return std::max(84.0f, ts.x + st.FramePadding.x * 2.0f + 16.0f);
    }
    ImVec2 ts = ImGui::CalcTextSize(w.label.c_str());
    return ts.x + st.FramePadding.x * 2.0f;
}

static void RenderPanelWidget(
    OverlayPanel&                    panel,
    const WidgetSpec&                w,
    int                              widgetIndex,
    float                            forcedWidth,
    std::vector<PendingPanelAction>& outActions)
{
    ImGui::PushID(widgetIndex);
    if (!w.id.empty()) ImGui::PushID(w.id.c_str());

    if (w.sameLine) {
        ImGui::SameLine();
    }

    if (w.type == "heading") {
        ImVec4 col = w.hasColor ? w.color : GetAccentHeadlineColor(panel.accentKind);
        std::string align = w.align.empty() ? "center" : w.align;
        bool wrap = w.hasWrap ? w.wrap : true;
        ImGui::PushFont(g_fontBold, 21.0f);
        RenderAlignedText(w.label, align, wrap, col);
        ImGui::PopFont();
    } else if (w.type == "text") {
        ImVec4 col = w.hasColor ? w.color
            : (w.muted ? ImVec4(0.66f, 0.72f, 0.80f, 1.0f) : ImVec4(0.90f, 0.93f, 0.97f, 1.0f));
        std::string align = w.align.empty() ? "left" : w.align;
        bool wrap = w.hasWrap ? w.wrap : true;
        RenderAlignedText(w.label, align, wrap, col);
    } else if (w.type == "separator") {
        if (!w.label.empty()) ImGui::SeparatorText(w.label.c_str());
        else ImGui::Separator();
    } else if (w.type == "button") {
        if (!w.enabled) ImGui::BeginDisabled(true);
        int pushedColors = 0;
        if (w.accent) {
            ImVec4 base = (panel.accentKind != MTM_OVERLAY_ACCENT_NONE)
                ? GetAccentBarColor(panel.accentKind)
                : ImVec4(0.831f, 0.635f, 0.165f, 1.0f);
            ImGui::PushStyleColor(ImGuiCol_Button,        ImVec4(base.x * 0.72f, base.y * 0.72f, base.z * 0.72f, 1.0f));
            ImGui::PushStyleColor(ImGuiCol_ButtonHovered, ImVec4(std::min(1.0f, base.x * 0.95f), std::min(1.0f, base.y * 0.95f), std::min(1.0f, base.z * 0.95f), 1.0f));
            ImGui::PushStyleColor(ImGuiCol_ButtonActive,  base);
            pushedColors = 3;
        }
        float bw = (forcedWidth > 0.0f) ? forcedWidth : w.width;
        float bh = (w.height > 0.0f) ? w.height : 28.0f;
        std::string btnLabel = w.label.empty() ? w.id : w.label;
        if (ImGui::Button(btnLabel.c_str(), ImVec2(bw, bh)) && w.enabled) {
            outActions.push_back(PendingPanelAction{
                panel.id,
                w.id.empty() ? btnLabel : w.id,
                BuildPanelPayloadJson(panel)
            });
        }
        if (pushedColors > 0) ImGui::PopStyleColor(pushedColors);
        if (!w.enabled) ImGui::EndDisabled();
    } else if (w.type == "row") {
        const size_t n = w.children.size();
        if (n > 0) {
            const float spacing = (w.spacing >= 0.0f) ? w.spacing : 8.0f;
            const float availW  = ImGui::GetContentRegionAvail().x;
            std::vector<float> widths(n, 0.0f);
            float totalW = spacing * static_cast<float>(n - 1);
            for (size_t i = 0; i < n; i++) {
                widths[i] = EstimateRowChildWidth(w.children[i]);
                totalW += widths[i];
            }
            if (totalW > availW && availW > 40.0f) {
                float nonGapAvail = std::max(40.0f, availW - spacing * static_cast<float>(n - 1));
                float nonGapTotal = std::max(1.0f, totalW - spacing * static_cast<float>(n - 1));
                float scale = nonGapAvail / nonGapTotal;
                totalW = spacing * static_cast<float>(n - 1);
                for (size_t i = 0; i < n; i++) {
                    widths[i] = std::max(36.0f, widths[i] * scale);
                    totalW += widths[i];
                }
            }
            std::string align = w.align.empty() ? "center" : w.align;
            if (align == "center" && totalW < availW) {
                ImGui::SetCursorPosX(ImGui::GetCursorPosX() + (availW - totalW) * 0.5f);
            } else if (align == "right" && totalW < availW) {
                ImGui::SetCursorPosX(ImGui::GetCursorPosX() + (availW - totalW));
            }
            for (size_t i = 0; i < n; i++) {
                if (i > 0) ImGui::SameLine(0.0f, spacing);
                WidgetSpec childCopy = w.children[i];
                childCopy.sameLine = false;
                RenderPanelWidget(panel, childCopy, static_cast<int>(i), widths[i], outActions);
            }
        }
    } else if (w.type == "progress") {
        if (!w.label.empty()) {
            ImGui::TextUnformatted(w.label.c_str());
        }
        float frac = std::clamp(w.fraction, 0.0f, 1.0f);
        float pw = (forcedWidth > 0.0f) ? forcedWidth : ((w.width != 0.0f) ? w.width : -1.0f);
        float ph = (w.height > 0.0f) ? w.height : 20.0f;
        const char* ov = w.overlayText.empty() ? nullptr : w.overlayText.c_str();
        ImGui::ProgressBar(frac, ImVec2(pw, ph), ov);
    } else if (w.type == "input_text") {
        if (!w.enabled) ImGui::BeginDisabled(true);
        if (!w.label.empty()) {
            ImGui::TextUnformatted(w.label.c_str());
        }
        std::string& cur = panel.textState[w.id];
        size_t cap = static_cast<size_t>(std::clamp(w.maxLen, 16, 4096)) + 1;
        std::vector<char> buf(cap, '\0');
        strncpy_s(buf.data(), buf.size(), cur.c_str(), _TRUNCATE);

        float iw = (forcedWidth > 0.0f) ? forcedWidth : ((w.width != 0.0f) ? w.width : -1.0f);
        ImGui::SetNextItemWidth(iw);
        ImGuiInputTextFlags flags = ImGuiInputTextFlags_EnterReturnsTrue;
        if (w.readOnly) flags |= ImGuiInputTextFlags_ReadOnly;

        bool submitted = false;
        if (!w.placeholder.empty()) {
            submitted = ImGui::InputTextWithHint("##in", w.placeholder.c_str(), buf.data(), buf.size(), flags);
        } else {
            submitted = ImGui::InputText("##in", buf.data(), buf.size(), flags);
        }
        if (cur != buf.data()) {
            cur = buf.data();
        }
        if ((submitted || ImGui::IsItemDeactivatedAfterEdit()) && w.enabled && !w.id.empty()) {
            outActions.push_back(PendingPanelAction{
                panel.id,
                w.id,
                BuildPanelPayloadJson(panel)
            });
        }
        if (!w.enabled) ImGui::EndDisabled();
    } else if (w.type == "combo") {
        if (!w.enabled) ImGui::BeginDisabled(true);
        if (!w.label.empty()) {
            ImGui::TextUnformatted(w.label.c_str());
        }
        int& sel = panel.intState[w.id];
        if (!w.items.empty()) {
            sel = std::clamp(sel, 0, static_cast<int>(w.items.size()) - 1);
        } else {
            sel = -1;
        }
        const char* preview = (sel >= 0 && static_cast<size_t>(sel) < w.items.size())
            ? w.items[static_cast<size_t>(sel)].c_str() : "";
        float cw = (forcedWidth > 0.0f) ? forcedWidth : ((w.width != 0.0f) ? w.width : -1.0f);
        ImGui::SetNextItemWidth(cw);
        if (ImGui::BeginCombo("##cmb", preview)) {
            for (size_t i = 0; i < w.items.size(); i++) {
                bool isSel = (sel == static_cast<int>(i));
                if (ImGui::Selectable(w.items[i].c_str(), isSel)) {
                    if (sel != static_cast<int>(i)) {
                        sel = static_cast<int>(i);
                        if (!w.id.empty()) {
                            outActions.push_back(PendingPanelAction{
                                panel.id,
                                w.id,
                                BuildPanelPayloadJson(panel)
                            });
                        }
                    }
                }
                if (isSel) ImGui::SetItemDefaultFocus();
            }
            ImGui::EndCombo();
        }
        if (!w.enabled) ImGui::EndDisabled();
    } else if (w.type == "list") {
        if (!w.enabled) ImGui::BeginDisabled(true);
        if (!w.label.empty()) {
            ImGui::TextUnformatted(w.label.c_str());
        }
        int& sel = panel.intState[w.id];
        float lw = (forcedWidth > 0.0f) ? forcedWidth : ((w.width != 0.0f) ? w.width : -1.0f);
        float lh = (w.height > 0.0f) ? w.height : 120.0f;
        if (ImGui::BeginListBox("##lst", ImVec2(lw, lh))) {
            for (size_t i = 0; i < w.items.size(); i++) {
                bool isSel = (sel == static_cast<int>(i));
                if (ImGui::Selectable(w.items[i].c_str(), isSel)) {
                    if (sel != static_cast<int>(i)) {
                        sel = static_cast<int>(i);
                        if (!w.id.empty()) {
                            outActions.push_back(PendingPanelAction{
                                panel.id,
                                w.id,
                                BuildPanelPayloadJson(panel)
                            });
                        }
                    }
                }
            }
            ImGui::EndListBox();
        }
        if (!w.enabled) ImGui::EndDisabled();
    } else if (w.type == "checkbox") {
        if (!w.enabled) ImGui::BeginDisabled(true);
        bool& val = panel.boolState[w.id];
        std::string lbl = w.label.empty() ? w.id : w.label;
        if (ImGui::Checkbox(lbl.c_str(), &val) && !w.id.empty()) {
            outActions.push_back(PendingPanelAction{
                panel.id,
                w.id,
                BuildPanelPayloadJson(panel)
            });
        }
        if (!w.enabled) ImGui::EndDisabled();
    }

    if (!w.id.empty()) ImGui::PopID();
    ImGui::PopID();
}

static void ComputePanelAnchor(
    const OverlayPanel& panel,
    float               vw,
    float               vh,
    ImVec2&             outPos,
    ImVec2&             outPivot)
{
    const std::string& a = panel.anchor;
    if (a == "top_center") {
        outPos   = ImVec2(vw * 0.5f + panel.offsetX, 48.0f + panel.offsetY);
        outPivot = ImVec2(0.5f, 0.0f);
    } else if (a == "top_left") {
        outPos   = ImVec2(16.0f + panel.offsetX, 16.0f + panel.offsetY);
        outPivot = ImVec2(0.0f, 0.0f);
    } else if (a == "top_right") {
        outPos   = ImVec2(vw - 16.0f + panel.offsetX, 16.0f + panel.offsetY);
        outPivot = ImVec2(1.0f, 0.0f);
    } else if (a == "bottom_center") {
        outPos   = ImVec2(vw * 0.5f + panel.offsetX, vh - 24.0f + panel.offsetY);
        outPivot = ImVec2(0.5f, 1.0f);
    } else if (a == "bottom_left") {
        outPos   = ImVec2(16.0f + panel.offsetX, vh - 16.0f + panel.offsetY);
        outPivot = ImVec2(0.0f, 1.0f);
    } else if (a == "bottom_right") {
        outPos   = ImVec2(vw - 16.0f + panel.offsetX, vh - 16.0f + panel.offsetY);
        outPivot = ImVec2(1.0f, 1.0f);
    } else if (a == "free") {
        if (panel.offsetX != 0.0f || panel.offsetY != 0.0f) {
            outPos   = ImVec2(panel.offsetX, panel.offsetY);
            outPivot = ImVec2(0.0f, 0.0f);
        } else {
            outPos   = ImVec2(vw * 0.5f, vh * 0.5f);
            outPivot = ImVec2(0.5f, 0.5f);
        }
    } else {
        /* "center" default */
        outPos   = ImVec2(vw * 0.5f + panel.offsetX, vh * 0.5f + panel.offsetY);
        outPivot = ImVec2(0.5f, 0.5f);
    }

    outPos.x = std::clamp(outPos.x, 8.0f, std::max(8.0f, vw - 8.0f));
    outPos.y = std::clamp(outPos.y, 8.0f, std::max(8.0f, vh - 8.0f));
}

static void RenderRetainedPanels(
    float                            vw,
    float                            vh,
    bool                             swfActive,
    std::vector<OverlayRect>&        frameRects,
    std::vector<PendingPanelAction>& outActions,
    bool&                            anyInteractive,
    bool&                            anyDimBackdrop)
{
    ScopedCs lock(&g_stateCs);

    for (auto& panel : g_panels) {
        if (!panel.visible) continue;
        if (swfActive && panel.useSwf) continue;
        anyInteractive = true;

        if (panel.dimBackground) {
            anyDimBackdrop = true;
            ImGui::GetBackgroundDrawList()->AddRectFilled(
                ImVec2(0.0f, 0.0f),
                ImVec2(vw, vh),
                IM_COL32(8, 10, 15, 150));
        }

        const float maxW = std::max(220.0f, vw - 16.0f);
        const float maxH = std::max(100.0f, vh - 16.0f);
        const float winW = std::clamp(panel.width > 0.0f ? panel.width : 420.0f, 200.0f, maxW);
        const bool  fixedH = (panel.height > 0.0f);
        const float winH = fixedH ? std::clamp(panel.height, 80.0f, maxH) : 0.0f;

        ImVec2 pos, pivot;
        ComputePanelAnchor(panel, vw, vh, pos, pivot);

        ImGuiCond posCond = (!panel.draggable || panel.repositionPending)
            ? ImGuiCond_Always
            : ImGuiCond_Appearing;
        ImGui::SetNextWindowPos(pos, posCond, pivot);
        panel.repositionPending = false;

        if (fixedH) {
            ImGui::SetNextWindowSize(ImVec2(winW, winH), ImGuiCond_Always);
        } else {
            ImGui::SetNextWindowSizeConstraints(ImVec2(winW, 40.0f), ImVec2(winW, maxH));
        }

        ImGuiWindowFlags flags =
            ImGuiWindowFlags_NoSavedSettings |
            ImGuiWindowFlags_NoCollapse;
        if (!panel.titleBar) flags |= ImGuiWindowFlags_NoTitleBar;
        if (!panel.draggable) flags |= ImGuiWindowFlags_NoMove;
        if (!fixedH) flags |= ImGuiWindowFlags_AlwaysAutoResize;
        else flags |= ImGuiWindowFlags_NoResize;

        std::string winName = (panel.title.empty() ? "Overlay" : panel.title) + "###mtm_panel_" + panel.id;

        int pushedColors = 0;
        if (panel.accentKind != MTM_OVERLAY_ACCENT_NONE) {
            ImVec4 borderCol = GetAccentBarColor(panel.accentKind);
            borderCol.w = 0.85f;
            ImGui::PushStyleColor(ImGuiCol_Border, borderCol);
            pushedColors++;
        }

        bool open = true;
        bool* pOpen = (panel.closable && panel.titleBar) ? &open : nullptr;
        if (ImGui::Begin(winName.c_str(), pOpen, flags)) {
            ImVec2 wp = ImGui::GetWindowPos();
            ImVec2 ws = ImGui::GetWindowSize();
            frameRects.push_back(OverlayRect{ wp.x, wp.y, wp.x + ws.x, wp.y + ws.y });

            /* Crisp 4px accent stripe along the top edge */
            if (panel.accentKind != MTM_OVERLAY_ACCENT_NONE) {
                ImVec4 ac = GetAccentBarColor(panel.accentKind);
                ImGui::GetWindowDrawList()->AddRectFilled(
                    ImVec2(wp.x + 1.0f, wp.y + 1.0f),
                    ImVec2(wp.x + ws.x - 1.0f, wp.y + 5.0f),
                    ImGui::ColorConvertFloat4ToU32(ac),
                    3.0f,
                    ImDrawFlags_RoundCornersTop);
                if (!panel.titleBar) {
                    ImGui::Dummy(ImVec2(0.0f, 3.0f));
                }
            }

            if (panel.closable && !panel.titleBar) {
                const float closeBtnW = 22.0f;
                ImVec2 savedCursor = ImGui::GetCursorPos();
                ImGui::SetCursorPos(ImVec2(std::max(8.0f, ws.x - closeBtnW - 8.0f), 8.0f));
                if (ImGui::SmallButton("X##mtm_card_close")) {
                    open = false;
                }
                ImGui::SetCursorPos(savedCursor);
            }

            for (size_t i = 0; i < panel.widgets.size(); i++) {
                RenderPanelWidget(panel, panel.widgets[i], static_cast<int>(i), 0.0f, outActions);
            }
        }
        ImGui::End();

        if (pushedColors > 0) ImGui::PopStyleColor(pushedColors);

        if (panel.closable && !open) {
            panel.visible = false;
            outActions.push_back(PendingPanelAction{
                panel.id,
                "__close__",
                BuildPanelPayloadJson(panel)
            });
        }
    }
}

/* =========================================================================
 *  Stacked Click-Through Auto-Expiring Toasts
 * ========================================================================= */

static void RenderToasts(float vw, float vh)
{
    uint64_t now = GetTickCount64();
    std::vector<ToastItem> snapshot;
    {
        ScopedCs lock(&g_stateCs);
        g_toasts.erase(
            std::remove_if(g_toasts.begin(), g_toasts.end(),
                [now](const ToastItem& t) {
                    return (now >= t.createdMs) &&
                           (now - t.createdMs >= static_cast<uint64_t>(t.durationMs));
                }),
            g_toasts.end());
        snapshot = g_toasts;
    }

    if (snapshot.empty()) return;

    float yBottom = vh - 28.0f;
    const float maxToastW = std::min(560.0f, std::max(220.0f, vw - 40.0f));

    for (int i = static_cast<int>(snapshot.size()) - 1; i >= 0; i--) {
        const ToastItem& t = snapshot[static_cast<size_t>(i)];
        uint64_t elapsed = (now >= t.createdMs) ? (now - t.createdMs) : 0;
        uint64_t remain  = (elapsed < static_cast<uint64_t>(t.durationMs))
            ? (static_cast<uint64_t>(t.durationMs) - elapsed) : 0;

        float alpha = 1.0f;
        if (elapsed < 120) alpha = static_cast<float>(elapsed) / 120.0f;
        else if (remain < 300) alpha = static_cast<float>(remain) / 300.0f;
        alpha = std::clamp(alpha, 0.0f, 1.0f);

        ImVec4 bg, border, fg;
        switch (t.kind) {
        case MTM_TOAST_ERROR:
            bg     = ImVec4(0.30f, 0.10f, 0.12f, 0.94f * alpha);
            border = ImVec4(0.86f, 0.28f, 0.30f, 0.95f * alpha);
            fg     = ImVec4(1.00f, 0.85f, 0.85f, alpha);
            break;
        case MTM_TOAST_SUCCESS:
            bg     = ImVec4(0.09f, 0.24f, 0.16f, 0.94f * alpha);
            border = ImVec4(0.24f, 0.77f, 0.48f, 0.95f * alpha);
            fg     = ImVec4(0.85f, 1.00f, 0.91f, alpha);
            break;
        case MTM_TOAST_ACCENT:
            bg     = ImVec4(0.11f, 0.18f, 0.29f, 0.94f * alpha);
            border = ImVec4(0.83f, 0.64f, 0.16f, 0.95f * alpha);
            fg     = ImVec4(1.00f, 0.90f, 0.58f, alpha);
            break;
        default: /* MTM_TOAST_INFO */
            bg     = ImVec4(0.13f, 0.16f, 0.22f, 0.92f * alpha);
            border = ImVec4(0.36f, 0.43f, 0.55f, 0.90f * alpha);
            fg     = ImVec4(0.92f, 0.95f, 0.98f, alpha);
            break;
        }

        ImGui::SetNextWindowPos(ImVec2(vw * 0.5f, yBottom), ImGuiCond_Always, ImVec2(0.5f, 1.0f));
        ImGui::SetNextWindowSizeConstraints(ImVec2(140.0f, 0.0f), ImVec2(maxToastW, 120.0f));

        ImGui::PushStyleVar(ImGuiStyleVar_WindowRounding, 8.0f);
        ImGui::PushStyleVar(ImGuiStyleVar_WindowPadding, ImVec2(14.0f, 7.0f));
        ImGui::PushStyleColor(ImGuiCol_WindowBg, bg);
        ImGui::PushStyleColor(ImGuiCol_Border, border);
        ImGui::PushStyleColor(ImGuiCol_Text, fg);

        char winId[48];
        snprintf(winId, sizeof(winId), "##mtm_toast_%llu", static_cast<unsigned long long>(t.id));

        ImGuiWindowFlags flags =
            ImGuiWindowFlags_NoDecoration |
            ImGuiWindowFlags_AlwaysAutoResize |
            ImGuiWindowFlags_NoSavedSettings |
            ImGuiWindowFlags_NoFocusOnAppearing |
            ImGuiWindowFlags_NoNav |
            ImGuiWindowFlags_NoMove |
            ImGuiWindowFlags_NoInputs;

        float hUsed = 36.0f;
        if (ImGui::Begin(winId, nullptr, flags)) {
            ImGui::PushTextWrapPos(maxToastW - 28.0f);
            ImGui::TextUnformatted(t.text.c_str());
            ImGui::PopTextWrapPos();
            hUsed = ImGui::GetWindowSize().y;
        }
        ImGui::End();

        ImGui::PopStyleColor(3);
        ImGui::PopStyleVar(2);

        yBottom -= (hUsed + 6.0f);
        if (yBottom < 64.0f) break;
    }
}

/* =========================================================================
 *  In-Game Dear ImGui F8 HUD + Multi-Line Script Editor
 * ========================================================================= */

struct HudUiBuffers {
    std::vector<char> statusBuf;
    std::vector<char> logBuf;
    std::vector<char> noticeBuf;
    std::vector<char> inputBuf;
    std::vector<char> scriptBuf;
    char              scriptNotice[160] = "Ctrl+Enter: Run  |  Multi-line paste ready";
    int               presetIdx = 0;
    unsigned int      lastLogVersion = 0;

    HudUiBuffers()
        : statusBuf(MTM_HUD_STATUS_CAP, '\0'),
          logBuf(MTM_HUD_LOG_CAP, '\0'),
          noticeBuf(MTM_HUD_NOTICE_CAP, '\0'),
          inputBuf(kHudInputCap, '\0'),
          scriptBuf(kScriptEditCap, '\0') {}
};

static std::unique_ptr<HudUiBuffers> g_hudUi;

static void ExecuteScriptBuffer(HudUiBuffers& ui)
{
    if (!ui.scriptBuf[0]) {
        strncpy_s(ui.scriptNotice, sizeof(ui.scriptNotice),
            "Editor is empty - type/paste Lua or choose a Preset.", _TRUNCATE);
        return;
    }
    size_t len = strlen(ui.scriptBuf.data());
    int lines = 1;
    for (size_t i = 0; i < len; i++) {
        if (ui.scriptBuf[i] == '\n') lines++;
    }
    snprintf(ui.scriptNotice, sizeof(ui.scriptNotice),
        "Executed %d line(s) (%llu bytes)", lines, static_cast<unsigned long long>(len));
    MTM_HudInternalSetNotice("Executed multi-line Lua script");
    MTM_HudInternalQueueEval(ui.scriptBuf.data());
}

static void RenderHudAndScriptEditor(
    float                     vw,
    float                     vh,
    std::vector<OverlayRect>& frameRects,
    bool&                     anyInteractive)
{
    bool hudVis    = (MTM_HudInternalIsVisible() != 0);
    bool scriptVis = (MTM_HudInternalIsScriptVisible() != 0);
    if (!hudVis && !scriptVis) return;

    if (!g_hudUi) g_hudUi = std::make_unique<HudUiBuffers>();
    HudUiBuffers& ui = *g_hudUi;

    if (hudVis) {
        anyInteractive = true;
        size_t logLen = 0;
        unsigned int logVer = 0;
        MTM_HudInternalCopySnapshot(
            ui.statusBuf.data(), ui.statusBuf.size(),
            ui.logBuf.data(), ui.logBuf.size(), &logLen,
            ui.noticeBuf.data(), ui.noticeBuf.size(),
            &logVer);

        float defW = std::min(820.0f, std::max(460.0f, vw - 32.0f));
        float defH = std::min(480.0f, std::max(300.0f, vh - 32.0f));
        ImGui::SetNextWindowPos(ImVec2(20.0f, 20.0f), ImGuiCond_FirstUseEver);
        ImGui::SetNextWindowSize(ImVec2(defW, defH), ImGuiCond_FirstUseEver);
        ImGui::SetNextWindowSizeConstraints(ImVec2(420.0f, 260.0f), ImVec2(vw - 12.0f, vh - 12.0f));

        bool open = true;
        if (ImGui::Begin("ModTheMew \xE2\x80\x94 Status & Lua Console [F8]###MTM_Hud", &open, ImGuiWindowFlags_NoSavedSettings)) {
            ImVec2 wp = ImGui::GetWindowPos();
            ImVec2 ws = ImGui::GetWindowSize();
            frameRects.push_back(OverlayRect{ wp.x, wp.y, wp.x + ws.x, wp.y + ws.y });

            /* Top Status Panel */
            ImGui::PushFont(g_fontMono, 14.0f);
            float statusH = std::min(96.0f, std::max(64.0f, ws.y * 0.22f));
            if (ImGui::BeginChild("##hud_status", ImVec2(-1.0f, statusH), ImGuiChildFlags_Borders)) {
                ImGui::PushTextWrapPos(0.0f);
                ImGui::TextUnformatted(ui.statusBuf.data());
                ImGui::PopTextWrapPos();
            }
            ImGui::EndChild();

            /* Middle Scrollable Console Log */
            float footerH = 68.0f;
            float logH = std::max(60.0f, ImGui::GetContentRegionAvail().y - footerH);
            if (ImGui::BeginChild("##hud_log", ImVec2(-1.0f, logH), ImGuiChildFlags_Borders, ImGuiWindowFlags_HorizontalScrollbar)) {
                ImGui::TextUnformatted(ui.logBuf.data(), ui.logBuf.data() + logLen);
                if (logVer != ui.lastLogVersion) {
                    if (ImGui::GetScrollY() >= ImGui::GetScrollMaxY() - 24.0f || ui.lastLogVersion == 0) {
                        ImGui::SetScrollHereY(1.0f);
                    }
                    ui.lastLogVersion = logVer;
                }
            }
            ImGui::EndChild();
            ImGui::PopFont();

            /* REPL Input + Buttons Row */
            const float btnsW = 50.0f + 76.0f + 98.0f + 76.0f + 78.0f + 56.0f + 6.0f * 6.0f;
            float inputW = std::max(120.0f, ImGui::GetContentRegionAvail().x - btnsW);
            ImGui::PushFont(g_fontMono, 14.0f);
            ImGui::SetNextItemWidth(inputW);
            bool runNow = ImGui::InputTextWithHint(
                "##hud_input",
                "Lua expression / statement (Enter to run)...",
                ui.inputBuf.data(),
                ui.inputBuf.size(),
                ImGuiInputTextFlags_EnterReturnsTrue);
            ImGui::PopFont();

            ImGui::SameLine();
            if (ImGui::Button("Run", ImVec2(50.0f, 0.0f))) runNow = true;
            if (runNow && ui.inputBuf[0]) {
                MTM_HudInternalQueueEval(ui.inputBuf.data());
                ui.inputBuf[0] = '\0';
            }

            ImGui::SameLine();
            if (ImGui::Button("Script...", ImVec2(76.0f, 0.0f))) {
                bool nextVis = !MTM_HudInternalIsScriptVisible();
                MTM_HudInternalSetScriptVisible(nextVis ? 1 : 0);
                MTM_HudInternalSetNotice(nextVis ? "Opened Multi-Line Script Editor" : "Closed Multi-Line Script Editor");
            }

            ImGui::SameLine();
            if (ImGui::Button("Reload Mods", ImVec2(98.0f, 0.0f))) {
                MTM_HudInternalQueueReload();
            }

            ImGui::SameLine();
            if (ImGui::Button("Copy Log", ImVec2(76.0f, 0.0f))) {
                MTM_HudInternalCopyFullLogToClipboard(g_gameHwnd);
            }

            ImGui::SameLine();
            if (ImGui::Button("VS Lobby", ImVec2(78.0f, 0.0f))) {
                MTM_LobbyToggle();
                MTM_HudInternalSetNotice("Toggled VS Lobby [F9]");
            }

            ImGui::SameLine();
            if (ImGui::Button("Clear", ImVec2(56.0f, 0.0f))) {
                MTM_HudInternalClearLog();
            }

            /* Bottom Status Bar */
            int errs = MTM_HudInternalGetErrorCount();
            ImVec4 barBg = (errs > 0) ? ImVec4(0.24f, 0.09f, 0.11f, 1.0f) : ImVec4(0.09f, 0.12f, 0.16f, 1.0f);
            ImVec4 barFg = (errs > 0) ? ImVec4(1.00f, 0.51f, 0.51f, 1.0f) : ImVec4(0.55f, 0.88f, 0.67f, 1.0f);

            char barText[320];
            if (errs > 0) {
                if (ui.noticeBuf[0]) {
                    snprintf(barText, sizeof(barText), "[! ERRORS: %d]  %s  |  F8: HUD  |  F9: VS Lobby", errs, ui.noticeBuf.data());
                } else {
                    snprintf(barText, sizeof(barText), "[! ERRORS: %d]  Inspect via mew.ui.errors() or modthemew_errors.log  |  F8: HUD  |  F9: VS Lobby", errs);
                }
            } else {
                if (ui.noticeBuf[0]) {
                    snprintf(barText, sizeof(barText), "[Errors: 0]  %s  |  F8: HUD  |  F9: VS Lobby  |  Script...: Multi-Line", ui.noticeBuf.data());
                } else {
                    snprintf(barText, sizeof(barText), "[Errors: 0]  Ready  |  F8: HUD  |  F9: VS Lobby  |  Enter: Run Lua  |  Script...: Multi-Line");
                }
            }

            ImGui::PushStyleColor(ImGuiCol_ChildBg, barBg);
            ImGui::PushStyleColor(ImGuiCol_Text, barFg);
            if (ImGui::BeginChild("##hud_bar", ImVec2(-1.0f, 24.0f), ImGuiChildFlags_Borders, ImGuiWindowFlags_NoScrollbar)) {
                ImGui::TextUnformatted(barText);
            }
            ImGui::EndChild();
            ImGui::PopStyleColor(2);
        }
        ImGui::End();

        if (!open) MTM_HudInternalSetVisible(0);
    }

    if (scriptVis) {
        anyInteractive = true;
        float defW = std::min(720.0f, std::max(420.0f, vw - 48.0f));
        float defH = std::min(480.0f, std::max(280.0f, vh - 48.0f));
        ImGui::SetNextWindowPos(ImVec2(80.0f, 64.0f), ImGuiCond_FirstUseEver);
        ImGui::SetNextWindowSize(ImVec2(defW, defH), ImGuiCond_FirstUseEver);
        ImGui::SetNextWindowSizeConstraints(ImVec2(380.0f, 240.0f), ImVec2(vw - 12.0f, vh - 12.0f));

        bool open = true;
        if (ImGui::Begin("ModTheMew \xE2\x80\x94 Multi-Line Lua Script Editor [Ctrl+Enter: Run]###MTM_Script", &open, ImGuiWindowFlags_NoSavedSettings)) {
            ImVec2 wp = ImGui::GetWindowPos();
            ImVec2 ws = ImGui::GetWindowSize();
            frameRects.push_back(OverlayRect{ wp.x, wp.y, wp.x + ws.x, wp.y + ws.y });

            int presetCount = MTM_HudInternalGetPresetCount();
            const MTM_HudScriptPreset* curPreset = MTM_HudInternalGetPreset(ui.presetIdx);
            ImGui::AlignTextToFramePadding();
            ImGui::TextUnformatted("Preset:");
            ImGui::SameLine();
            ImGui::SetNextItemWidth(-1.0f);
            if (ImGui::BeginCombo("##script_preset", curPreset ? curPreset->titleUtf8 : "-- Insert Snippet --")) {
                for (int i = 0; i < presetCount; i++) {
                    const MTM_HudScriptPreset* p = MTM_HudInternalGetPreset(i);
                    if (!p) continue;
                    bool isSel = (ui.presetIdx == i);
                    if (ImGui::Selectable(p->titleUtf8, isSel)) {
                        ui.presetIdx = i;
                        if (i > 0 && p->codeUtf8) {
                            strncpy_s(ui.scriptBuf.data(), ui.scriptBuf.size(), p->codeUtf8, _TRUNCATE);
                            snprintf(ui.scriptNotice, sizeof(ui.scriptNotice),
                                "Loaded preset: %s (Ctrl+Enter to run)", p->titleUtf8);
                        }
                    }
                    if (isSel) ImGui::SetItemDefaultFocus();
                }
                ImGui::EndCombo();
            }

            float editH = std::max(80.0f, ImGui::GetContentRegionAvail().y - 36.0f);
            ImGui::PushFont(g_fontMono, 14.0f);
            ImGui::InputTextMultiline(
                "##script_editor_buf",
                ui.scriptBuf.data(),
                ui.scriptBuf.size(),
                ImVec2(-1.0f, editH),
                ImGuiInputTextFlags_AllowTabInput);
            bool editorFocused = ImGui::IsItemActive();
            ImGui::PopFont();

            if (editorFocused && ImGui::GetIO().KeyCtrl && ImGui::IsKeyPressed(ImGuiKey_Enter, false)) {
                ExecuteScriptBuffer(ui);
            }

            if (ImGui::Button("Run Script (Ctrl+Enter)", ImVec2(176.0f, 28.0f))) {
                ExecuteScriptBuffer(ui);
            }
            ImGui::SameLine();
            if (ImGui::Button("Clear", ImVec2(68.0f, 28.0f))) {
                ui.scriptBuf[0] = '\0';
                ui.presetIdx = 0;
                strncpy_s(ui.scriptNotice, sizeof(ui.scriptNotice), "Cleared script buffer.", _TRUNCATE);
            }
            ImGui::SameLine();
            if (ImGui::Button("Close", ImVec2(68.0f, 28.0f))) {
                open = false;
            }
            ImGui::SameLine();
            ImGui::AlignTextToFramePadding();
            ImGui::TextColored(ImVec4(0.57f, 0.86f, 0.69f, 1.0f), "%s", ui.scriptNotice);
        }
        ImGui::End();

        if (!open) MTM_HudInternalSetScriptVisible(0);
    }
}

/* =========================================================================
 *  In-Game Dear ImGui F9 Retired-Cat VS Draft & Online Matchmaking Lobby
 * ========================================================================= */

struct LobbyUiState {
    std::unique_ptr<MTM_LobbySnapshot> snap;
    char         roomBuf[MTM_LOBBY_ROOM_CAP] = "";
    char         addrBuf[MTM_LOBBY_ADDR_CAP] = "127.0.0.1:19450";
    unsigned int lastRoomVersion = 0;
    int          rosterSel = -1;
    int          p1Sel = -1;
    int          p2Sel = -1;
    bool         wasVisibleLastFrame = false;

    LobbyUiState() : snap(std::make_unique<MTM_LobbySnapshot>()) {}
};

static std::unique_ptr<LobbyUiState> g_lobbyUi;

static void RenderLobbyWindow(
    float                     vw,
    float                     vh,
    std::vector<OverlayRect>& frameRects,
    bool&                     anyInteractive)
{
    bool vis = (MTM_LobbyInternalIsVisible() != 0);
    if (!g_lobbyUi) g_lobbyUi = std::make_unique<LobbyUiState>();
    LobbyUiState& ui = *g_lobbyUi;

    if (!vis) {
        ui.wasVisibleLastFrame = false;
        return;
    }

    anyInteractive = true;
    MTM_LobbySnapshot& snap = *ui.snap;
    MTM_LobbyInternalCopySnapshot(&snap);

    /* Auto-request roster refresh when lobby opens with empty roster (parity with legacy Win32) */
    if (!ui.wasVisibleLastFrame) {
        if (snap.rosterCount == 0) {
            MTM_LobbyInternalQueueRefresh();
        }
        if (ui.lastRoomVersion == 0) {
            strncpy_s(ui.addrBuf, sizeof(ui.addrBuf), snap.addrText, _TRUNCATE);
        }
    }
    ui.wasVisibleLastFrame = true;

    if (snap.roomCodeVersion != ui.lastRoomVersion) {
        strncpy_s(ui.roomBuf, sizeof(ui.roomBuf), snap.roomCode, _TRUNCATE);
        ui.lastRoomVersion = snap.roomCodeVersion;
    }

    if (ui.rosterSel >= snap.rosterCount) ui.rosterSel = snap.rosterCount - 1;
    if (ui.p1Sel >= snap.p1Count) ui.p1Sel = snap.p1Count - 1;
    if (ui.p2Sel >= snap.p2Count) ui.p2Sel = snap.p2Count - 1;

    float defW = std::min(880.0f, std::max(540.0f, vw - 24.0f));
    float defH = std::min(560.0f, std::max(380.0f, vh - 24.0f));
    ImGui::SetNextWindowPos(ImVec2(vw * 0.5f, vh * 0.5f), ImGuiCond_FirstUseEver, ImVec2(0.5f, 0.5f));
    ImGui::SetNextWindowSize(ImVec2(defW, defH), ImGuiCond_FirstUseEver);
    ImGui::SetNextWindowSizeConstraints(ImVec2(500.0f, 340.0f), ImVec2(vw - 10.0f, vh - 10.0f));

    bool open = true;
    if (ImGui::Begin("ModTheMew \xE2\x80\x94 Retired-Cat VS Draft & Online Matchmaking Lobby [F9]###MTM_Lobby", &open, ImGuiWindowFlags_NoSavedSettings)) {
        ImVec2 wp = ImGui::GetWindowPos();
        ImVec2 ws = ImGui::GetWindowSize();
        frameRects.push_back(OverlayRect{ wp.x, wp.y, wp.x + ws.x, wp.y + ws.y });

        /* Prominent Color-Highlighted Banner Bar */
        if (snap.bannerText[0] != '\0') {
            ImVec4 bBg, bBorder, bFg;
            if (snap.bannerKind == MTM_LOBBY_BANNER_P1_WIN) {
                bBg     = ImVec4(0.24f, 0.19f, 0.07f, 0.96f);
                bBorder = ImVec4(0.831f, 0.635f, 0.165f, 1.0f);
                bFg     = ImVec4(1.000f, 0.855f, 0.361f, 1.0f);
            } else if (snap.bannerKind == MTM_LOBBY_BANNER_P2_WIN) {
                bBg     = ImVec4(0.27f, 0.09f, 0.11f, 0.96f);
                bBorder = ImVec4(0.769f, 0.220f, 0.243f, 1.0f);
                bFg     = ImVec4(1.000f, 0.463f, 0.463f, 1.0f);
            } else if (snap.bannerKind == MTM_LOBBY_BANNER_MATCH_ALERT) {
                bBg     = ImVec4(0.10f, 0.17f, 0.28f, 0.96f);
                bBorder = ImVec4(0.290f, 0.525f, 0.831f, 1.0f);
                bFg     = ImVec4(0.549f, 0.776f, 1.000f, 1.0f);
            } else {
                bBg     = ImVec4(0.12f, 0.15f, 0.20f, 0.96f);
                bBorder = ImVec4(0.32f, 0.38f, 0.48f, 0.90f);
                bFg     = ImVec4(0.88f, 0.91f, 0.95f, 1.0f);
            }

            ImGui::PushStyleColor(ImGuiCol_ChildBg, bBg);
            ImGui::PushStyleColor(ImGuiCol_Border, bBorder);
            if (ImGui::BeginChild("##lobby_banner", ImVec2(-1.0f, 34.0f), ImGuiChildFlags_Borders, ImGuiWindowFlags_NoScrollbar)) {
                ImGui::PushFont(g_fontBold, 17.0f);
                RenderAlignedText(snap.bannerText, "center", false, bFg);
                ImGui::PopFont();
            }
            ImGui::EndChild();
            ImGui::PopStyleColor(2);
        }

        /* 3-Column Roster / P1 Squad / P2 Squad */
        const float bottomReserve = 178.0f;
        const float listsH = std::max(100.0f, ImGui::GetContentRegionAvail().y - bottomReserve);

        if (ImGui::BeginTable("##lobby_draft_cols", 3, ImGuiTableFlags_SizingStretchProp | ImGuiTableFlags_Resizable)) {
            ImGui::TableSetupColumn("Roster", ImGuiTableColumnFlags_WidthStretch, 0.42f);
            ImGui::TableSetupColumn("P1",     ImGuiTableColumnFlags_WidthStretch, 0.29f);
            ImGui::TableSetupColumn("P2",     ImGuiTableColumnFlags_WidthStretch, 0.29f);

            ImGui::TableNextRow();
            ImGui::TableSetColumnIndex(0);
            ImGui::PushFont(g_fontBold, 15.0f);
            ImGui::Text("Retired-Cat Roster (%d)", snap.rosterCount);
            ImGui::PopFont();
            if (ImGui::BeginListBox("##roster_list", ImVec2(-1.0f, listsH))) {
                for (int i = 0; i < snap.rosterCount; i++) {
                    char rowBuf[MTM_LOBBY_LABEL_CAP + 40];
                    if (snap.roster[i].label[0]) {
                        snprintf(rowBuf, sizeof(rowBuf), "%s  [#%llu]##r%d", snap.roster[i].label, snap.roster[i].saveId, i);
                    } else {
                        snprintf(rowBuf, sizeof(rowBuf), "Cat #%llu##r%d", snap.roster[i].saveId, i);
                    }
                    bool isSel = (ui.rosterSel == i);
                    if (ImGui::Selectable(rowBuf, isSel, ImGuiSelectableFlags_AllowDoubleClick)) {
                        ui.rosterSel = i;
                        if (ImGui::IsMouseDoubleClicked(0)) {
                            int targetTeam = (snap.p1Count <= snap.p2Count) ? 1 : 2;
                            MTM_LobbyInternalDraftCat(i, targetTeam);
                        }
                    }
                }
                ImGui::EndListBox();
            }

            ImGui::TableSetColumnIndex(1);
            ImGui::PushFont(g_fontBold, 15.0f);
            ImGui::Text("P1 Squad \xE2\x80\x94 Faction 1 (%d)", snap.p1Count);
            ImGui::PopFont();
            if (ImGui::BeginListBox("##p1_list", ImVec2(-1.0f, listsH))) {
                for (int i = 0; i < snap.p1Count; i++) {
                    char rowBuf[MTM_LOBBY_LABEL_CAP + 40];
                    if (snap.p1[i].label[0]) {
                        snprintf(rowBuf, sizeof(rowBuf), "%s  [#%llu]##p1_%d", snap.p1[i].label, snap.p1[i].saveId, i);
                    } else {
                        snprintf(rowBuf, sizeof(rowBuf), "Cat #%llu##p1_%d", snap.p1[i].saveId, i);
                    }
                    bool isSel = (ui.p1Sel == i);
                    if (ImGui::Selectable(rowBuf, isSel, ImGuiSelectableFlags_AllowDoubleClick)) {
                        ui.p1Sel = i;
                        ui.p2Sel = -1;
                        if (ImGui::IsMouseDoubleClicked(0)) {
                            MTM_LobbyInternalRemoveFromTeam(1, i);
                        }
                    }
                }
                ImGui::EndListBox();
            }

            ImGui::TableSetColumnIndex(2);
            ImGui::PushFont(g_fontBold, 15.0f);
            ImGui::Text("P2 Squad \xE2\x80\x94 Faction 2 (%d)", snap.p2Count);
            ImGui::PopFont();
            if (ImGui::BeginListBox("##p2_list", ImVec2(-1.0f, listsH))) {
                for (int i = 0; i < snap.p2Count; i++) {
                    char rowBuf[MTM_LOBBY_LABEL_CAP + 40];
                    if (snap.p2[i].label[0]) {
                        snprintf(rowBuf, sizeof(rowBuf), "%s  [#%llu]##p2_%d", snap.p2[i].label, snap.p2[i].saveId, i);
                    } else {
                        snprintf(rowBuf, sizeof(rowBuf), "Cat #%llu##p2_%d", snap.p2[i].saveId, i);
                    }
                    bool isSel = (ui.p2Sel == i);
                    if (ImGui::Selectable(rowBuf, isSel, ImGuiSelectableFlags_AllowDoubleClick)) {
                        ui.p2Sel = i;
                        ui.p1Sel = -1;
                        if (ImGui::IsMouseDoubleClicked(0)) {
                            MTM_LobbyInternalRemoveFromTeam(2, i);
                        }
                    }
                }
                ImGui::EndListBox();
            }

            ImGui::EndTable();
        }

        /* Squad Buttons Row */
        if (ImGui::Button("Refresh Roster")) {
            MTM_LobbyInternalQueueRefresh();
        }
        ImGui::SameLine();
        if (ImGui::Button("Add -> P1")) {
            MTM_LobbyInternalDraftCat(ui.rosterSel, 1);
        }
        ImGui::SameLine();
        if (ImGui::Button("Add -> P2")) {
            MTM_LobbyInternalDraftCat(ui.rosterSel, 2);
        }
        ImGui::SameLine();
        const bool isTournament = (strcmp(MTM_LobbyInternalGetModeSlug(snap.modeIdx), "tournament_4v4") == 0);
        if (ImGui::Button(isTournament ? "Auto-Draft 4v4" : "Auto-Draft 2v2")) {
            MTM_LobbyInternalAutoDraft(snap.modeIdx);
        }
        ImGui::SameLine();
        if (ImGui::Button("Remove")) {
            if (ui.p1Sel >= 0) MTM_LobbyInternalRemoveFromTeam(1, ui.p1Sel);
            else if (ui.p2Sel >= 0) MTM_LobbyInternalRemoveFromTeam(2, ui.p2Sel);
            else MTM_LobbyInternalRemoveFromTeam(0, -1);
        }
        ImGui::SameLine();
        if (ImGui::Button("Clear Squads")) {
            MTM_LobbyInternalClearSquads();
            ui.p1Sel = -1;
            ui.p2Sel = -1;
        }

        ImGui::Separator();

        /* Match Settings Row 1: Mode + Arena */
        ImGui::AlignTextToFramePadding();
        ImGui::TextUnformatted("Mode:");
        ImGui::SameLine();
        float comboW = std::min(210.0f, std::max(140.0f, ImGui::GetContentRegionAvail().x * 0.42f));
        ImGui::SetNextItemWidth(comboW);
        int curMode = snap.modeIdx;
        if (ImGui::BeginCombo("##lobby_mode", MTM_LobbyInternalGetModeLabel(curMode))) {
            for (int i = 0; i < MTM_LOBBY_MODE_COUNT; i++) {
                bool isSel = (curMode == i);
                if (ImGui::Selectable(MTM_LobbyInternalGetModeLabel(i), isSel)) {
                    curMode = i;
                    MTM_LobbyInternalSetModeIdx(i);
                }
                if (isSel) ImGui::SetItemDefaultFocus();
            }
            ImGui::EndCombo();
        }

        ImGui::SameLine(0.0f, 14.0f);
        ImGui::TextUnformatted("Arena:");
        ImGui::SameLine();
        ImGui::SetNextItemWidth(-1.0f);
        int curArena = snap.arenaIdx;
        if (ImGui::BeginCombo("##lobby_arena", MTM_LobbyInternalGetArenaLabel(curArena))) {
            for (int i = 0; i < MTM_LOBBY_ARENA_COUNT; i++) {
                bool isSel = (curArena == i);
                if (ImGui::Selectable(MTM_LobbyInternalGetArenaLabel(i), isSel)) {
                    curArena = i;
                    MTM_LobbyInternalSetArenaIdx(i);
                }
                if (isSel) ImGui::SetItemDefaultFocus();
            }
            ImGui::EndCombo();
        }

        /* Match Settings Row 2: Room Code + Copy + Code/Addr */
        ImGui::AlignTextToFramePadding();
        ImGui::TextUnformatted("Room:");
        ImGui::SameLine();
        ImGui::SetNextItemWidth(116.0f);
        if (ImGui::InputTextWithHint("##lobby_room", "Code", ui.roomBuf, sizeof(ui.roomBuf))) {
            MTM_LobbyInternalSetRoomCodeFromUi(ui.roomBuf);
        }
        ImGui::SameLine();
        if (ImGui::Button("Copy")) {
            if (ui.roomBuf[0]) {
                MTM_LobbyInternalCopyTextToClipboard(g_gameHwnd, ui.roomBuf);
                char msg[128];
                snprintf(msg, sizeof(msg), "Copied room code '%s' to clipboard.", ui.roomBuf);
                MTM_LobbySetStatus(msg);
            } else {
                MTM_LobbySetStatus("Room code is empty.");
            }
        }
        ImGui::SameLine(0.0f, 14.0f);
        ImGui::TextUnformatted("Code / Addr:");
        ImGui::SameLine();
        ImGui::SetNextItemWidth(-1.0f);
        if (ImGui::InputText("##lobby_addr", ui.addrBuf, sizeof(ui.addrBuf))) {
            MTM_LobbyInternalSetAddrFromUi(ui.addrBuf);
        }

        /* Action Buttons Row */
        ImGui::PushStyleColor(ImGuiCol_Button,        ImVec4(0.16f, 0.44f, 0.28f, 1.0f));
        ImGui::PushStyleColor(ImGuiCol_ButtonHovered, ImVec4(0.21f, 0.56f, 0.36f, 1.0f));
        ImGui::PushStyleColor(ImGuiCol_ButtonActive,  ImVec4(0.25f, 0.66f, 0.42f, 1.0f));
        if (ImGui::Button("Launch VS Match", ImVec2(142.0f, 30.0f))) {
            MTM_LobbyInternalQueueLaunch(curMode, curArena, ui.roomBuf, ui.addrBuf, nullptr);
        }
        ImGui::PopStyleColor(3);

        ImGui::SameLine();
        if (ImGui::Button("Find Match", ImVec2(96.0f, 30.0f))) {
            MTM_LobbyInternalSetModeIdx(1); /* online_quickmatch */
            MTM_LobbyInternalQueueLaunch(
                1, curArena, ui.roomBuf, ui.addrBuf,
                "Searching for opponent (Online Quick Match)... Click Cancel Queue to abort.");
        }
        ImGui::SameLine();
        if (ImGui::Button("Create Room", ImVec2(102.0f, 30.0f))) {
            MTM_LobbyInternalSetModeIdx(2); /* online_create_room */
            MTM_LobbyInternalQueueLaunch(
                2, curArena, ui.roomBuf, ui.addrBuf,
                "Creating online room... Share Room Code when ready.");
        }
        ImGui::SameLine();
        if (ImGui::Button("Cancel Queue", ImVec2(104.0f, 30.0f))) {
            MTM_LobbyInternalQueueAction("cancel_queue", "Matchmaking queue canceled.");
        }
        ImGui::SameLine();
        if (ImGui::Button("Rematch", ImVec2(82.0f, 30.0f))) {
            MTM_LobbyInternalQueueAction("rematch", "Rematch requested...");
        }
        ImGui::SameLine();
        if (ImGui::Button("Clear Arena", ImVec2(96.0f, 30.0f))) {
            MTM_LobbyInternalQueueAction("clear_arena", "Clearing arena...");
        }

        /* Bottom Status Bar */
        ImGui::PushStyleColor(ImGuiCol_ChildBg, ImVec4(0.09f, 0.12f, 0.16f, 1.0f));
        ImGui::PushStyleColor(ImGuiCol_Text, ImVec4(0.59f, 0.88f, 0.73f, 1.0f));
        if (ImGui::BeginChild("##lobby_status_bar", ImVec2(-1.0f, 26.0f), ImGuiChildFlags_Borders, ImGuiWindowFlags_NoScrollbar)) {
            ImGui::TextUnformatted(snap.statusText);
        }
        ImGui::EndChild();
        ImGui::PopStyleColor(2);
    }
    ImGui::End();

    if (!open) {
        MTM_LobbyInternalSetVisible(0);
    }
}

/* =========================================================================
 *  Per-Window Subclassed WndProc (2-Window Focus-Safe Input Isolation)
 * ========================================================================= */

static bool PointInAnyInteractiveRect(int x, int y)
{
    ScopedCs lock(&g_rectCs);
    const float fx = static_cast<float>(x);
    const float fy = static_cast<float>(y);
    for (const auto& r : g_interactiveRects) {
        if (fx >= r.x0 && fx <= r.x1 && fy >= r.y0 && fy <= r.y1) {
            return true;
        }
    }
    return false;
}

static uint32_t MouseMsgDownBit(UINT msg)
{
    switch (msg) {
    case WM_LBUTTONDOWN:
    case WM_LBUTTONDBLCLK: return 1u << 0;
    case WM_RBUTTONDOWN:
    case WM_RBUTTONDBLCLK: return 1u << 1;
    case WM_MBUTTONDOWN:
    case WM_MBUTTONDBLCLK: return 1u << 2;
    case WM_XBUTTONDOWN:
    case WM_XBUTTONDBLCLK: return 1u << 3;
    default: return 0u;
    }
}

static uint32_t MouseMsgUpBit(UINT msg)
{
    switch (msg) {
    case WM_LBUTTONUP: return 1u << 0;
    case WM_RBUTTONUP: return 1u << 1;
    case WM_MBUTTONUP: return 1u << 2;
    case WM_XBUTTONUP: return 1u << 3;
    default: return 0u;
    }
}

static bool IsMouseMessage(UINT msg)
{
    switch (msg) {
    case WM_MOUSEMOVE:
    case WM_LBUTTONDOWN:
    case WM_LBUTTONUP:
    case WM_LBUTTONDBLCLK:
    case WM_RBUTTONDOWN:
    case WM_RBUTTONUP:
    case WM_RBUTTONDBLCLK:
    case WM_MBUTTONDOWN:
    case WM_MBUTTONUP:
    case WM_MBUTTONDBLCLK:
    case WM_MOUSEWHEEL:
    case WM_MOUSEHWHEEL:
    case WM_XBUTTONDOWN:
    case WM_XBUTTONUP:
    case WM_XBUTTONDBLCLK:
        return true;
    default:
        return false;
    }
}

static bool IsKeyboardMessage(UINT msg)
{
    switch (msg) {
    case WM_KEYDOWN:
    case WM_KEYUP:
    case WM_SYSKEYDOWN:
    case WM_SYSKEYUP:
    case WM_CHAR:
    case WM_UNICHAR:
    case WM_DEADCHAR:
    case WM_SYSDEADCHAR:
        return true;
    default:
        return false;
    }
}

static LRESULT CALLBACK OverlayWndProc(HWND hWnd, UINT msg, WPARAM wParam, LPARAM lParam)
{
    WNDPROC origProc = g_origWndProc;

    /* Per-window focus-safe F8 (HUD) and F9 (VS Lobby) hotkeys — zero GetAsyncKeyState polling */
    if (msg == WM_KEYDOWN && !(lParam & (static_cast<LPARAM>(1) << 30))) {
        if (wParam == VK_F8) {
            MTM_HudInternalToggle();
            return 0;
        }
        if (wParam == VK_F9) {
            MTM_LobbyInternalToggle();
            return 0;
        }
    }
    if (msg == WM_KEYUP && (wParam == VK_F8 || wParam == VK_F9)) {
        return 0;
    }

    if (msg == WM_KILLFOCUS) {
        g_swallowedMouseMask.store(0, std::memory_order_release);
        if (g_swfTextCaptureActive.load(std::memory_order_acquire)) {
            DispatchSwfTextEvent(MTM_SWF_TEXT_BLUR, "");
        }
    }

    /* Native SWF focus-gated text input capture (only on THIS process's focused HWND,
     * and never preempting Dear ImGui F8 developer console keyboard capture). */
    if (hWnd == g_gameHwnd &&
        g_swfTextCaptureActive.load(std::memory_order_acquire) &&
        !g_wantCaptureKeyboard.load(std::memory_order_acquire))
    {
        if (msg == WM_CHAR) {
            wchar_t ch = static_cast<wchar_t>(wParam);
            if (ch >= 0x20 && ch != 0x7F) {
                char u8[8] = "";
                int n = WideCharToMultiByte(CP_UTF8, 0, &ch, 1, u8, static_cast<int>(sizeof(u8) - 1), nullptr, nullptr);
                if (n > 0) {
                    u8[n] = '\0';
                    DispatchSwfTextEvent(MTM_SWF_TEXT_CHAR, u8);
                }
            }
            return 0;
        }
        if (msg == WM_KEYDOWN) {
            const bool ctrl = (GetKeyState(VK_CONTROL) & 0x8000) != 0;
            if (wParam == VK_BACK) {
                DispatchSwfTextEvent(MTM_SWF_TEXT_BACKSPACE, "");
                return 0;
            }
            if (wParam == VK_DELETE) {
                DispatchSwfTextEvent(MTM_SWF_TEXT_DELETE, "");
                return 0;
            }
            if (wParam == VK_RETURN) {
                DispatchSwfTextEvent(MTM_SWF_TEXT_SUBMIT, "");
                return 0;
            }
            if (wParam == VK_ESCAPE) {
                DispatchSwfTextEvent(MTM_SWF_TEXT_ESCAPE, "");
                return 0;
            }
            if (ctrl && (wParam == 'V' || wParam == 'v')) {
                std::string clip = ReadClipboardUtf8(hWnd);
                if (!clip.empty()) {
                    DispatchSwfTextEvent(MTM_SWF_TEXT_PASTE, clip.c_str());
                }
                return 0;
            }
            if (ctrl && (wParam == 'C' || wParam == 'c')) {
                DispatchSwfTextEvent(MTM_SWF_TEXT_COPY, "");
                return 0;
            }
            if (ctrl && (wParam == 'A' || wParam == 'a')) {
                DispatchSwfTextEvent(MTM_SWF_TEXT_SELECT_ALL, "");
                return 0;
            }
            /* Swallow alphanumeric / editing keydowns so game hotkeys do not fire while typing */
            if ((wParam >= '0' && wParam <= '9') ||
                (wParam >= 'A' && wParam <= 'Z') ||
                wParam == VK_SPACE || wParam == VK_OEM_PERIOD || wParam == VK_OEM_1 ||
                wParam == VK_OEM_MINUS || wParam == VK_OEM_2 || wParam == VK_TAB)
            {
                return 0;
            }
        }
        if (msg == WM_KEYUP) {
            if (wParam == VK_BACK || wParam == VK_DELETE || wParam == VK_RETURN || wParam == VK_ESCAPE ||
                (wParam >= '0' && wParam <= '9') || (wParam >= 'A' && wParam <= 'Z') ||
                wParam == VK_SPACE || wParam == VK_OEM_PERIOD || wParam == VK_OEM_1 ||
                wParam == VK_OEM_MINUS || wParam == VK_OEM_2 || wParam == VK_TAB)
            {
                return 0;
            }
        }
    }

    /* Forward to ImGui Win32 backend under g_imguiCs */
    {
        ScopedCs lock(&g_imguiCs);
        if (g_imguiReady && g_imguiCtx && hWnd == g_gameHwnd) {
            ImGui::SetCurrentContext(g_imguiCtx);
            ImGui_ImplWin32_WndProcHandler(hWnd, msg, wParam, lParam);
        }
    }

    /* Strict input isolation whenever any interactive overlay panel/window is open */
    if (g_anyInteractiveOpen.load(std::memory_order_acquire)) {
        if (IsMouseMessage(msg)) {
            POINT pt{ GET_X_LPARAM(lParam), GET_Y_LPARAM(lParam) };
            if (msg == WM_MOUSEWHEEL || msg == WM_MOUSEHWHEEL) {
                ScreenToClient(hWnd, &pt);
            }

            const uint32_t downBit = MouseMsgDownBit(msg);
            const uint32_t upBit   = MouseMsgUpBit(msg);
            const bool wantMouse =
                g_wantCaptureMouse.load(std::memory_order_acquire) ||
                g_modalBackdropActive.load(std::memory_order_acquire) ||
                PointInAnyInteractiveRect(pt.x, pt.y);

            if (downBit != 0 && wantMouse) {
                g_swallowedMouseMask.fetch_or(downBit, std::memory_order_acq_rel);
                return 0;
            }
            if (upBit != 0) {
                uint32_t prev = g_swallowedMouseMask.fetch_and(~upBit, std::memory_order_acq_rel);
                if ((prev & upBit) != 0 || wantMouse) {
                    return 0;
                }
            }
            if (wantMouse) {
                return 0;
            }
        } else if (IsKeyboardMessage(msg)) {
            if (g_wantCaptureKeyboard.load(std::memory_order_acquire)) {
                return 0;
            }
        }
    } else if (g_swallowedMouseMask.load(std::memory_order_acquire) != 0) {
        uint32_t upBit = MouseMsgUpBit(msg);
        if (upBit != 0) {
            uint32_t prev = g_swallowedMouseMask.fetch_and(~upBit, std::memory_order_acq_rel);
            if ((prev & upBit) != 0) return 0;
        }
    }

    if (msg == WM_DESTROY && hWnd == g_gameHwnd) {
        if (origProc && reinterpret_cast<WNDPROC>(GetWindowLongPtrW(hWnd, GWLP_WNDPROC)) == &OverlayWndProc) {
            SetWindowLongPtrW(hWnd, GWLP_WNDPROC, reinterpret_cast<LONG_PTR>(origProc));
        }
        g_origWndProc = nullptr;
        g_gameHwnd = nullptr;
    }

    return origProc ? CallWindowProcW(origProc, hWnd, msg, wParam, lParam)
                    : DefWindowProcW(hWnd, msg, wParam, lParam);
}

/* =========================================================================
 *  OpenGL Function Resolution, ImGui Lifecycle & Full GL State Guard
 * ========================================================================= */

static bool IsValidWglProc(void* p)
{
    uintptr_t v = reinterpret_cast<uintptr_t>(p);
    return (v > 3u) && (v != static_cast<uintptr_t>(-1));
}

static void ResolveGlProcs()
{
    void* pBindFbo = reinterpret_cast<void*>(wglGetProcAddress("glBindFramebuffer"));
    if (!IsValidWglProc(pBindFbo)) {
        pBindFbo = reinterpret_cast<void*>(wglGetProcAddress("glBindFramebufferEXT"));
    }
    pfn_glBindFramebuffer = IsValidWglProc(pBindFbo)
        ? reinterpret_cast<PFN_glBindFramebuffer>(pBindFbo) : nullptr;

    void* pBindBuf = reinterpret_cast<void*>(wglGetProcAddress("glBindBuffer"));
    if (!IsValidWglProc(pBindBuf)) {
        pBindBuf = reinterpret_cast<void*>(wglGetProcAddress("glBindBufferARB"));
    }
    pfn_glBindBuffer = IsValidWglProc(pBindBuf)
        ? reinterpret_cast<PFN_glBindBuffer>(pBindBuf) : nullptr;
}

static void ShutdownOverlayImGuiLocked(bool sameGlContext)
{
    g_overlayAvailable.store(false, std::memory_order_release);
    g_anyInteractiveOpen.store(false, std::memory_order_release);
    g_wantCaptureMouse.store(false, std::memory_order_release);
    g_wantCaptureKeyboard.store(false, std::memory_order_release);
    g_modalBackdropActive.store(false, std::memory_order_release);

    if (g_gameHwnd && IsWindow(g_gameHwnd) && g_origWndProc) {
        if (reinterpret_cast<WNDPROC>(GetWindowLongPtrW(g_gameHwnd, GWLP_WNDPROC)) == &OverlayWndProc) {
            SetWindowLongPtrW(g_gameHwnd, GWLP_WNDPROC, reinterpret_cast<LONG_PTR>(g_origWndProc));
        }
    }
    g_origWndProc = nullptr;
    g_gameHwnd    = nullptr;

    if (g_imguiReady && g_imguiCtx) {
        ImGui::SetCurrentContext(g_imguiCtx);
        if (sameGlContext) {
            ImGui_ImplOpenGL3_Shutdown();
        }
        ImGui_ImplWin32_Shutdown();
        ImGui::DestroyContext(g_imguiCtx);
    }
    g_imguiCtx   = nullptr;
    g_glContext  = nullptr;
    g_imguiReady = false;
    g_fontUi     = nullptr;
    g_fontBold   = nullptr;
    g_fontMono   = nullptr;
}

static bool InitOverlayImGuiLocked(HWND hwnd, HGLRC hglrc)
{
    IMGUI_CHECKVERSION();
    g_imguiCtx = ImGui::CreateContext();
    if (!g_imguiCtx) return false;
    ImGui::SetCurrentContext(g_imguiCtx);

    ImGuiIO& io = ImGui::GetIO();
    io.IniFilename = nullptr;
    io.LogFilename = nullptr;
    io.ConfigFlags |= ImGuiConfigFlags_NoMouseCursorChange;

    ApplyOverlayTheme();
    LoadOverlayFonts();
    ResolveGlProcs();

    if (!ImGui_ImplWin32_InitForOpenGL(hwnd)) {
        ImGui::DestroyContext(g_imguiCtx);
        g_imguiCtx = nullptr;
        return false;
    }
    if (!ImGui_ImplOpenGL3_Init(nullptr)) {
        ImGui_ImplWin32_Shutdown();
        ImGui::DestroyContext(g_imguiCtx);
        g_imguiCtx = nullptr;
        return false;
    }

    WNDPROC prev = reinterpret_cast<WNDPROC>(
        SetWindowLongPtrW(hwnd, GWLP_WNDPROC, reinterpret_cast<LONG_PTR>(&OverlayWndProc)));
    if (!prev) {
        ImGui_ImplOpenGL3_Shutdown();
        ImGui_ImplWin32_Shutdown();
        ImGui::DestroyContext(g_imguiCtx);
        g_imguiCtx = nullptr;
        return false;
    }

    g_origWndProc = prev;
    g_gameHwnd    = hwnd;
    g_glContext   = hglrc;
    g_imguiReady  = true;
    g_overlayAvailable.store(true, std::memory_order_release);

    char msg[192];
    snprintf(msg, sizeof(msg),
        "Initialized Dear ImGui %s OpenGL overlay (hwnd=%p, hglrc=%p, fbo=%s)",
        IMGUI_VERSION, static_cast<void*>(hwnd), static_cast<void*>(hglrc),
        pfn_glBindFramebuffer ? "ok" : "unavailable");
    MTM_InternalBootLog("Overlay", msg);
    return true;
}

static void DispatchPendingPanelActions(const std::vector<PendingPanelAction>& actions)
{
    for (const auto& act : actions) {
        MTM_OverlayActionCallbackFn cb = nullptr;
        void* ud = nullptr;
        {
            ScopedCs lock(&g_stateCs);
            auto it = g_panelCallbacks.find(act.panelId);
            if (it != g_panelCallbacks.end()) {
                cb = it->second.cb;
                ud = it->second.userData;
            }
        }
        if (cb) {
            cb(act.panelId.c_str(), act.widgetId.c_str(), act.payloadJson.c_str(), ud);
        }
    }
}

static BOOL WINAPI DetourWglSwapBuffers(HDC hDc)
{
    static thread_local bool t_inSwap = false;
    if (t_inSwap || !o_wglSwapBuffers) {
        return o_wglSwapBuffers ? o_wglSwapBuffers(hDc) : FALSE;
    }
    t_inSwap = true;

    std::vector<PendingPanelAction> pendingPanelActions;

    HGLRC hglrc = wglGetCurrentContext();
    HWND  hwnd  = hDc ? WindowFromDC(hDc) : nullptr;
    DWORD pid   = 0;
    if (hwnd) GetWindowThreadProcessId(hwnd, &pid);

    RECT rc{};
    const bool validTarget =
        (hglrc != nullptr) &&
        (hwnd != nullptr) &&
        IsWindow(hwnd) &&
        IsWindowVisible(hwnd) &&
        (pid == GetCurrentProcessId()) &&
        GetClientRect(hwnd, &rc) &&
        ((rc.right - rc.left) >= 64) &&
        ((rc.bottom - rc.top) >= 64);

    if (validTarget) {
        const int clientW = rc.right - rc.left;
        const int clientH = rc.bottom - rc.top;
        const float vw = static_cast<float>(clientW);
        const float vh = static_cast<float>(clientH);

        EnsureOverlayCs();
        {
            ScopedCs lock(&g_imguiCs);

            /* Handle GL context or game HWND recreation cleanly */
            if (g_imguiReady && (g_glContext != hglrc || g_gameHwnd != hwnd)) {
                ShutdownOverlayImGuiLocked(g_glContext == hglrc);
            }
            if (!g_imguiReady) {
                InitOverlayImGuiLocked(hwnd, hglrc);
            }

            if (g_imguiReady && g_imguiCtx) {
                ImGui::SetCurrentContext(g_imguiCtx);

                /* === 1. Full OpenGL State Backup === */
                GLint prevDrawFbo = 0;
                GLint prevReadFbo = 0;
                GLint prevViewport[4] = { 0, 0, 0, 0 };
                GLint prevScissorBox[4] = { 0, 0, 0, 0 };
                GLint prevUnpackPbo = 0;
                GLint prevUnpackSkipPixels = 0;
                GLint prevUnpackSkipRows = 0;

                glGetIntegerv(GL_DRAW_FRAMEBUFFER_BINDING, &prevDrawFbo);
                glGetIntegerv(GL_READ_FRAMEBUFFER_BINDING, &prevReadFbo);
                glGetIntegerv(GL_VIEWPORT, prevViewport);
                glGetIntegerv(GL_SCISSOR_BOX, prevScissorBox);
                glGetIntegerv(GL_PIXEL_UNPACK_BUFFER_BINDING, &prevUnpackPbo);
                glGetIntegerv(GL_UNPACK_SKIP_PIXELS, &prevUnpackSkipPixels);
                glGetIntegerv(GL_UNPACK_SKIP_ROWS, &prevUnpackSkipRows);
                const GLboolean prevScissorTest = glIsEnabled(GL_SCISSOR_TEST);
                const GLboolean prevSrgb        = glIsEnabled(GL_FRAMEBUFFER_SRGB);

                /* === 2. Setup Clean Default Backbuffer State for ImGui === */
                if (pfn_glBindFramebuffer) {
                    pfn_glBindFramebuffer(GL_FRAMEBUFFER, 0);
                }
                if (prevSrgb) {
                    glDisable(GL_FRAMEBUFFER_SRGB);
                }
                if (pfn_glBindBuffer && prevUnpackPbo != 0) {
                    pfn_glBindBuffer(GL_PIXEL_UNPACK_BUFFER, 0);
                }
                if (prevUnpackSkipPixels != 0) glPixelStorei(GL_UNPACK_SKIP_PIXELS, 0);
                if (prevUnpackSkipRows != 0)   glPixelStorei(GL_UNPACK_SKIP_ROWS, 0);
                glViewport(0, 0, clientW, clientH);
                glDisable(GL_SCISSOR_TEST);

                /* === 3. Begin ImGui Frame & Render All Active Overlays === */
                ImGui_ImplOpenGL3_NewFrame();
                ImGui_ImplWin32_NewFrame();
                ImGuiIO& io = ImGui::GetIO();
                io.DisplaySize = ImVec2(vw, vh);
                ImGui::NewFrame();

                std::vector<OverlayRect> frameRects;
                bool anyInteractive = false;
                bool anyDimBackdrop = false;
                const bool swfActive = IsSwfUiActive();

                RenderRetainedPanels(vw, vh, swfActive, frameRects, pendingPanelActions, anyInteractive, anyDimBackdrop);
                RenderHudAndScriptEditor(vw, vh, frameRects, anyInteractive);
                if (!swfActive) {
                    RenderLobbyWindow(vw, vh, frameRects, anyInteractive);
                    RenderToasts(vw, vh);
                }

                const bool hoverAnyWin = ImGui::IsWindowHovered(
                    ImGuiHoveredFlags_AnyWindow |
                    ImGuiHoveredFlags_AllowWhenBlockedByPopup |
                    ImGuiHoveredFlags_AllowWhenBlockedByActiveItem);
                const bool wantMouse = anyInteractive && (io.WantCaptureMouse || hoverAnyWin || anyDimBackdrop);
                const bool wantKbd   = anyInteractive && (io.WantCaptureKeyboard || io.WantTextInput);

                g_anyInteractiveOpen.store(anyInteractive, std::memory_order_release);
                g_wantCaptureMouse.store(wantMouse, std::memory_order_release);
                g_wantCaptureKeyboard.store(wantKbd, std::memory_order_release);
                g_modalBackdropActive.store(anyDimBackdrop, std::memory_order_release);
                {
                    ScopedCs rlock(&g_rectCs);
                    g_interactiveRects.swap(frameRects);
                }

                ImGui::Render();
                ImGui_ImplOpenGL3_RenderDrawData(ImGui::GetDrawData());

                /* === 4. Restore ALL Saved OpenGL State Bit-for-Bit === */
                if (prevUnpackSkipPixels != 0) glPixelStorei(GL_UNPACK_SKIP_PIXELS, prevUnpackSkipPixels);
                if (prevUnpackSkipRows != 0)   glPixelStorei(GL_UNPACK_SKIP_ROWS, prevUnpackSkipRows);
                if (pfn_glBindBuffer && prevUnpackPbo != 0) {
                    pfn_glBindBuffer(GL_PIXEL_UNPACK_BUFFER, static_cast<GLuint>(prevUnpackPbo));
                }
                if (prevSrgb) glEnable(GL_FRAMEBUFFER_SRGB);

                if (pfn_glBindFramebuffer) {
                    pfn_glBindFramebuffer(GL_DRAW_FRAMEBUFFER, static_cast<GLuint>(prevDrawFbo));
                    pfn_glBindFramebuffer(GL_READ_FRAMEBUFFER, static_cast<GLuint>(prevReadFbo));
                }
                glViewport(prevViewport[0], prevViewport[1], prevViewport[2], prevViewport[3]);
                glScissor(prevScissorBox[0], prevScissorBox[1], prevScissorBox[2], prevScissorBox[3]);
                if (prevScissorTest) glEnable(GL_SCISSOR_TEST);
                else                 glDisable(GL_SCISSOR_TEST);
            }
        } /* g_imguiCs released BEFORE original wglSwapBuffers & callbacks */
    }

    BOOL result = o_wglSwapBuffers(hDc);

    /* === 5. Deadlock-Free Post-Render Callback Dispatch (zero locks held) === */
    if (!pendingPanelActions.empty()) {
        DispatchPendingPanelActions(pendingPanelActions);
    }
    MTM_HudInternalDrainPendingCallbacks();
    MTM_LobbyInternalDrainPendingCallbacks();

    t_inSwap = false;
    return result;
}

static bool ShouldSkipAutoBoot()
{
    char skipBuf[16] = "";
    DWORD n = GetEnvironmentVariableA("MODTHEMEW_SKIP_AUTO_BOOT", skipBuf, sizeof(skipBuf));
    return (n > 0 && (skipBuf[0] == '1' || skipBuf[0] == 't' || skipBuf[0] == 'T'));
}

} /* anonymous namespace */

/* =========================================================================
 *  Internal Hook Installer (Called from Boot, NotifyCoreReady, UiStart, LobbyStart)
 * ========================================================================= */

extern "C" int MTM_OverlayEnsureHookInstalled(void)
{
    if (ShouldSkipAutoBoot()) {
        return 0;
    }
    if (g_hookInstalled.load(std::memory_order_acquire)) {
        return 1;
    }

    EnsureOverlayCs();
    ScopedCs lock(&g_hookInitCs);
    if (g_hookInstalled.load(std::memory_order_acquire)) {
        return 1;
    }

    HMODULE hGl = GetModuleHandleA("opengl32.dll");
    if (!hGl) {
        return 0;
    }
    void* pSwap = reinterpret_cast<void*>(GetProcAddress(hGl, "wglSwapBuffers"));
    if (!pSwap) {
        MTM_InternalBootLog("Overlay", "WARN: opengl32.dll!wglSwapBuffers not found");
        return 0;
    }

    MH_STATUS initSt = MH_Initialize();
    if (initSt != MH_OK && initSt != MH_ERROR_ALREADY_INITIALIZED) {
        MTM_InternalBootLog("Overlay", "ERROR: MH_Initialize failed while hooking wglSwapBuffers");
        return 0;
    }

    void* origPtr = nullptr;
    MH_STATUS createSt = MH_CreateHook(pSwap, reinterpret_cast<void*>(&DetourWglSwapBuffers), &origPtr);
    if (createSt != MH_OK && createSt != MH_ERROR_ALREADY_CREATED) {
        char msg[128];
        snprintf(msg, sizeof(msg), "ERROR: MH_CreateHook(wglSwapBuffers) failed: %d", static_cast<int>(createSt));
        MTM_InternalBootLog("Overlay", msg);
        return 0;
    }
    if (origPtr) {
        o_wglSwapBuffers = reinterpret_cast<PFN_wglSwapBuffers>(origPtr);
    }

    MH_STATUS enableSt = MH_EnableHook(pSwap);
    if (enableSt != MH_OK && enableSt != MH_ERROR_ENABLED) {
        char msg[128];
        snprintf(msg, sizeof(msg), "ERROR: MH_EnableHook(wglSwapBuffers) failed: %d", static_cast<int>(enableSt));
        MTM_InternalBootLog("Overlay", msg);
        return 0;
    }

    g_hookInstalled.store(true, std::memory_order_release);
    MTM_InternalBootLog("Overlay", "Hooked opengl32.dll!wglSwapBuffers for Dear ImGui in-game overlay");
    return 1;
}

/* =========================================================================
 *  Public C-ABI Exports (Exact 7 MTM_Overlay* symbols)
 * ========================================================================= */

extern "C" HWND MTM_OverlayGetGameHwnd(void)
{
    return g_gameHwnd;
}

extern "C" int __cdecl MTM_OverlayIsAvailable(void)
{
    return (g_overlayAvailable.load(std::memory_order_acquire) || IsSwfUiActive()) ? 1 : 0;
}

extern "C" int __cdecl MTM_OverlayUpsertPanel(const char* panelIdUtf8, const char* specJsonUtf8)
{
    if (!panelIdUtf8 || !panelIdUtf8[0] || !specJsonUtf8 || !specJsonUtf8[0]) {
        return MTM_ERR_INVALID_ARG;
    }

    JsonVal root;
    if (!ParseJsonRootObject(specJsonUtf8, root)) {
        return MTM_ERR_INVALID_ARG;
    }

    const JsonVal* widgetsVal = root.Find("widgets");
    if (widgetsVal && widgetsVal->type != JsonVal::Type::Array) {
        return MTM_ERR_INVALID_ARG;
    }

    bool forwardSwf = true;
    EnsureOverlayCs();
    {
        ScopedCs lock(&g_stateCs);

        OverlayPanel* target = nullptr;
        bool isNew = false;
        for (auto& p : g_panels) {
            if (p.id == panelIdUtf8) {
                target = &p;
                break;
            }
        }
        if (!target) {
            if (g_panels.size() >= kMaxPanels) {
                return MTM_ERR_TABLE_FULL;
            }
            g_panels.emplace_back();
            target = &g_panels.back();
            target->id = panelIdUtf8;
            target->visible = true;
            target->repositionPending = true;
            isNew = true;
        }

        const std::string prevAnchor  = target->anchor;
        const float       prevOffX    = target->offsetX;
        const float       prevOffY    = target->offsetY;
        const bool        prevVisible = target->visible;

        if (root.Has("title") || isNew)         target->title = root.GetString("title", "");
        if (root.Has("anchor") || isNew)        target->anchor = root.GetString("anchor", "center");
        if (root.Has("offsetX") || isNew)       target->offsetX = root.GetFloat("offsetX", 0.0f);
        if (root.Has("offsetY") || isNew)       target->offsetY = root.GetFloat("offsetY", 0.0f);
        if (root.Has("width") || isNew)         target->width = root.GetFloat("width", 420.0f);
        if (root.Has("height") || isNew)        target->height = root.GetFloat("height", 0.0f);
        if (root.Has("visible"))                target->visible = root.GetBool("visible", true);
        else if (isNew)                         target->visible = true;
        if (root.Has("draggable"))              target->draggable = root.GetBool("draggable", false);
        else if (isNew)                         target->draggable = (target->anchor == "free");
        if (root.Has("closable") || isNew)      target->closable = root.GetBool("closable", false);
        if (root.Has("titleBar"))               target->titleBar = root.GetBool("titleBar", !target->title.empty());
        else if (isNew)                         target->titleBar = !target->title.empty();
        if (root.Has("dimBackground") || isNew) target->dimBackground = root.GetBool("dimBackground", false);
        if (root.Has("accentKind") || isNew)    target->accentKind = std::clamp(root.GetInt("accentKind", 0), 0, 3);
        if (root.Has("renderer")) {
            std::string rmode = root.GetString("renderer", "swf");
            target->useSwf = (rmode != "imgui");
        } else if (isNew) {
            target->useSwf = true;
        }
        target->rawSpecJson = specJsonUtf8;
        forwardSwf = target->useSwf;

        if (target->anchor != prevAnchor ||
            target->offsetX != prevOffX ||
            target->offsetY != prevOffY ||
            (!prevVisible && target->visible))
        {
            target->repositionPending = true;
        }

        if (widgetsVal) {
            target->widgets.clear();
            target->widgets.reserve(widgetsVal->aVal.size());
            for (const auto& wv : widgetsVal->aVal) {
                WidgetSpec ws;
                if (ParseWidgetSpec(wv, ws, 0)) {
                    target->widgets.push_back(std::move(ws));
                }
            }
            SyncPanelWidgetFormDefaults(*target, target->widgets);
        }
    }

    MTM_SwfBridge b{};
    if (CopySwfBridge(b)) {
        if (forwardSwf && b.UpsertPanel) {
            b.UpsertPanel(panelIdUtf8, specJsonUtf8);
        } else if (!forwardSwf && b.RemovePanel) {
            b.RemovePanel(panelIdUtf8);
        }
    }

    return MTM_OK;
}

extern "C" int __cdecl MTM_OverlaySetPanelVisible(const char* panelIdUtf8, int visible)
{
    if (!panelIdUtf8 || !panelIdUtf8[0]) {
        return MTM_ERR_INVALID_ARG;
    }

    bool found = false;
    bool useSwf = true;
    EnsureOverlayCs();
    {
        ScopedCs lock(&g_stateCs);

        for (auto& p : g_panels) {
            if (p.id == panelIdUtf8) {
                const bool next = (visible != 0);
                if (!p.visible && next) {
                    p.repositionPending = true;
                }
                p.visible = next;
                useSwf = p.useSwf;
                found = true;
                break;
            }
        }
    }

    if (useSwf) {
        MTM_SwfBridge b{};
        if (CopySwfBridge(b) && b.SetPanelVisible) {
            int rc = b.SetPanelVisible(panelIdUtf8, visible ? 1 : 0);
            if (!found && rc == MTM_OK) found = true;
        }
    }

    return found ? MTM_OK : MTM_ERR_NOT_FOUND;
}

extern "C" int __cdecl MTM_OverlayIsPanelVisible(const char* panelIdUtf8)
{
    if (!panelIdUtf8 || !panelIdUtf8[0]) {
        return 0;
    }

    bool found = false;
    bool visible = false;
    bool useSwf = true;
    EnsureOverlayCs();
    {
        ScopedCs lock(&g_stateCs);

        for (const auto& p : g_panels) {
            if (p.id == panelIdUtf8) {
                found = true;
                visible = p.visible;
                useSwf = p.useSwf;
                break;
            }
        }
    }

    if (!found || useSwf) {
        MTM_SwfBridge b{};
        if (CopySwfBridge(b) && b.IsAvailable && b.IsAvailable() != 0 && b.IsPanelVisible) {
            return b.IsPanelVisible(panelIdUtf8) != 0 ? 1 : 0;
        }
    }
    return (found && visible) ? 1 : 0;
}

extern "C" int __cdecl MTM_OverlayRemovePanel(const char* panelIdUtf8)
{
    if (!panelIdUtf8 || !panelIdUtf8[0]) {
        return MTM_ERR_INVALID_ARG;
    }

    bool found = false;
    EnsureOverlayCs();
    {
        ScopedCs lock(&g_stateCs);

        for (auto it = g_panels.begin(); it != g_panels.end(); ++it) {
            if (it->id == panelIdUtf8) {
                g_panels.erase(it);
                found = true;
                break;
            }
        }
    }

    MTM_SwfBridge b{};
    if (CopySwfBridge(b) && b.RemovePanel) {
        int rc = b.RemovePanel(panelIdUtf8);
        if (!found && rc == MTM_OK) found = true;
    }

    return found ? MTM_OK : MTM_ERR_NOT_FOUND;
}

extern "C" int __cdecl MTM_OverlaySetActionCallback(
    const char*                 panelIdUtf8,
    MTM_OverlayActionCallbackFn cb,
    void*                       userData)
{
    if (!panelIdUtf8 || !panelIdUtf8[0]) {
        return MTM_ERR_INVALID_ARG;
    }

    EnsureOverlayCs();
    {
        ScopedCs lock(&g_stateCs);

        if (!cb) {
            g_panelCallbacks.erase(panelIdUtf8);
        } else {
            g_panelCallbacks[panelIdUtf8] = PanelCallbackReg{ cb, userData };
        }
    }

    MTM_SwfBridge b{};
    if (CopySwfBridge(b) && b.SetActionCallback) {
        b.SetActionCallback(panelIdUtf8, cb, userData);
    }

    return MTM_OK;
}

extern "C" int __cdecl MTM_OverlayShowToast(const char* utf8Text, int durationMs, int kind)
{
    if (!utf8Text || !utf8Text[0]) {
        return MTM_ERR_INVALID_ARG;
    }

    if (durationMs <= 0) durationMs = 3000;
    durationMs = std::clamp(durationMs, 250, 30000);
    kind       = std::clamp(kind, MTM_TOAST_INFO, MTM_TOAST_ACCENT);

    MTM_SwfBridge b{};
    if (CopySwfBridge(b) && b.IsAvailable && b.IsAvailable() != 0 && b.ShowToast) {
        b.ShowToast(utf8Text, durationMs, kind);
        return MTM_OK;
    }

    EnsureOverlayCs();
    ScopedCs lock(&g_stateCs);

    if (g_toasts.size() >= kMaxToasts) {
        g_toasts.erase(g_toasts.begin());
    }
    ToastItem item;
    item.id         = g_nextToastId++;
    item.text       = utf8Text;
    item.createdMs  = GetTickCount64();
    item.durationMs = durationMs;
    item.kind       = kind;
    g_toasts.push_back(std::move(item));
    return MTM_OK;
}

/* =========================================================================
 *  Public C-ABI Exports (6 MTM_Swf* Native Flash/SWF UI Bridge Symbols)
 * ========================================================================= */

extern "C" int __cdecl MTM_SwfIsAvailable(void)
{
    return IsSwfUiActive() ? 1 : 0;
}

extern "C" int __cdecl MTM_SwfLoadSwf(const char* pathUtf8)
{
    if (!pathUtf8 || !pathUtf8[0]) {
        return MTM_ERR_INVALID_ARG;
    }
    MTM_SwfBridge b{};
    if (!CopySwfBridge(b) || !b.LoadSwf) {
        return MTM_ERR_CORE_NOT_READY;
    }
    return b.LoadSwf(pathUtf8);
}

extern "C" int __cdecl MTM_SwfShowConfirm(
    const char*              promptUtf8,
    const char*              yesLabelUtf8,
    const char*              noLabelUtf8,
    MTM_SwfConfirmCallbackFn cb,
    void*                    userData)
{
    if (!promptUtf8 || !promptUtf8[0]) {
        return MTM_ERR_INVALID_ARG;
    }
    MTM_SwfBridge b{};
    if (!CopySwfBridge(b) || !b.ShowConfirm) {
        return MTM_ERR_CORE_NOT_READY;
    }
    return b.ShowConfirm(promptUtf8, yesLabelUtf8 ? yesLabelUtf8 : "", noLabelUtf8 ? noLabelUtf8 : "", cb, userData);
}

extern "C" int __cdecl MTM_SwfRegisterBridge(const MTM_SwfBridge* bridge)
{
    EnsureOverlayCs();
    {
        ScopedCs lock(&g_swfCs);
        if (!bridge) {
            memset(&g_swfBridge, 0, sizeof(g_swfBridge));
            return MTM_OK;
        }
        if (bridge->structSize < static_cast<int>(sizeof(MTM_SwfBridge))) {
            return MTM_ERR_INVALID_ARG;
        }
        g_swfBridge = *bridge;
    }

    /* Replay any callbacks & SWF-enabled panels already registered before core ready */
    std::vector<std::pair<std::string, PanelCallbackReg>> cbReplay;
    std::vector<std::tuple<std::string, std::string, bool>> panelReplay;
    {
        ScopedCs lock(&g_stateCs);
        for (const auto& kv : g_panelCallbacks) {
            cbReplay.emplace_back(kv.first, kv.second);
        }
        for (const auto& p : g_panels) {
            if (p.useSwf && !p.rawSpecJson.empty()) {
                panelReplay.emplace_back(p.id, p.rawSpecJson, p.visible);
            }
        }
    }

    MTM_SwfBridge b{};
    if (CopySwfBridge(b)) {
        if (b.SetActionCallback) {
            for (const auto& item : cbReplay) {
                b.SetActionCallback(item.first.c_str(), item.second.cb, item.second.userData);
            }
        }
        if (b.UpsertPanel) {
            for (const auto& item : panelReplay) {
                b.UpsertPanel(std::get<0>(item).c_str(), std::get<1>(item).c_str());
                if (!std::get<2>(item) && b.SetPanelVisible) {
                    b.SetPanelVisible(std::get<0>(item).c_str(), 0);
                }
            }
        }
    }

    MTM_InternalBootLog("SwfUI", "Registered native Flash/SWF UI bridge from ModTheMew core");
    return MTM_OK;
}

extern "C" int __cdecl MTM_SwfSetTextCapture(int active, MTM_SwfTextInputCallbackFn cb, void* userData)
{
    EnsureOverlayCs();
    {
        ScopedCs lock(&g_swfCs);
        g_swfTextCb = active ? cb : nullptr;
        g_swfTextUd = active ? userData : nullptr;
    }
    g_swfTextCaptureActive.store(active != 0, std::memory_order_release);
    return MTM_OK;
}

extern "C" int __cdecl MTM_SwfLobbyCommand(
    const char* cmdUtf8,
    const char* argUtf8,
    char*       outBuf,
    int         outCap)
{
    return MTM_LobbyInternalHandleSwfCommand(g_gameHwnd, cmdUtf8, argUtf8, outBuf, outCap);
}
