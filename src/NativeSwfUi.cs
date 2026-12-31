using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace ModTheMew;

/// <summary>
/// Native Flash/SWF Player UI Engine built directly on Mewgenics's own
/// `Scene` / `RenderCore` / `1280x720 Camera` / `Renderer` / `DynamicTextBox` /
/// `Button` / `YesNoPrompt` / `ApplicationBase::load_swf` engine primitives.
///
/// Keeps Dear ImGui strictly for `F8` developer tools while rendering all player-facing
/// panels (such as MP Victory/Rematch), the `F9` Multiplayer Lobby (`NativeSwfLobby`),
/// stacked toasts, `YesNoPrompt` confirmation modals, and Lua mod SWF screens natively
/// inside the Mewgenics SWF renderer with hand-drawn art, game fonts, hover/idle
/// animations, FMOD click/hover SFX, and click-swallowing on underlying scenes.
/// </summary>
public static unsafe class NativeSwfUi
{
    private const string BOOT = "ModTheMewBoot.dll";

    public const double VIRTUAL_WIDTH  = 1280.0;
    public const double VIRTUAL_HEIGHT = 720.0;
    private const double OVERLAY_SORT_DEPTH = 999990.0;

    // Accent / Toast kinds (match modthemew_api.h)
    public const int ACCENT_NONE    = 0;
    public const int ACCENT_GOLD    = 1;
    public const int ACCENT_CRIMSON = 2;
    public const int ACCENT_BLUE    = 3;

    public const int TOAST_INFO    = 0;
    public const int TOAST_ERROR   = 1;
    public const int TOAST_SUCCESS = 2;
    public const int TOAST_ACCENT  = 3;

    // SWF text input events from ModTheMewBoot WndProc
    private const int TEXT_EVT_CHAR       = 1;
    private const int TEXT_EVT_BACKSPACE  = 2;
    private const int TEXT_EVT_DELETE     = 3;
    private const int TEXT_EVT_SUBMIT     = 4;
    private const int TEXT_EVT_ESCAPE     = 5;
    private const int TEXT_EVT_PASTE      = 6;
    private const int TEXT_EVT_COPY       = 7;
    private const int TEXT_EVT_SELECT_ALL = 8;
    private const int TEXT_EVT_BLUR       = 9;

    // Verified v1.1.21239 engine struct offsets
    private const int DIR_SCENES_BEGIN       = 0x00;
    private const int DIR_SCENES_END         = 0x08;
    private const int DIR_SHARED_SCENE       = 0x18;

    private const int SCENE_COMP_LISTS       = 0x18;
    private const int SCENE_SORT_DEPTH       = 0x460;
    private const int SCENE_DESTROYING_FLAG  = 0x4B0;
    private const int SCENE_NAME             = 0x4B8;
    private const int SCENE_PAUSED           = 0x4D8; // bool paused (YesNoPrompt::init sets 1 on lower scenes; native close clears 0)
    private const int SCENE_DELETED          = 0x4DB;
    private const int SCENE_CONTROLS_PREVENT = 0x4DC;

    private const int YNP_PAUSED_SCENES_CNT  = 0x4C;  // PodBuffer<Scene*> count on glaiel::YesNoPrompt (verified v1.1 & v1.2)
    private const int YNP_PAUSED_SCENES_DATA = 0x50;  // PodBuffer<Scene*> data  on glaiel::YesNoPrompt (verified v1.1 & v1.2)

    private const int RC_DEFAULT_LAYER       = 0x5C;

    private const int CAM_TRANSFORM          = 0x38;
    private const int CAM_PIXELS_PER_UNIT    = 0x168;
    private const int CAM_Y_DIRECTION        = 0x170;

    private const int REN_TRANSFORM          = 0x40;
    private const int REN_VISIBLE            = 0x51;
    private const int REN_RENDER_LAYER       = 0x54;
    private const int REN_ALPHA              = 0x60;
    private const int REN_GRAPHICS           = 0x80;
    private const int REN_CLIP_NAME          = 0xA8;

    private const int TR_PREV_SORT_DEPTH     = 0x68;
    private const int TR_POS                 = 0x80; // double[3]
    private const int TR_SCALE               = 0x98; // double[2]
    private const int TR_SORT_DEPTH          = 0xB0;

    private const int DO_FLAGS               = 0x08;
    private const int DO_FLAGS2              = 0x09;
    private const int DO_NAME_PTR            = 0x48;
    private const int DO_MATRIX              = 0x60; // float[6]: sx, sy, rx, ry, tx, ty
    private const int DO_COLOR_TRANSFORM     = 0x78; // float[8]: rM, gM, bM, aM, rA, gA, bA, aA
    private const int MC_MCDATA              = 0xD0;
    private const int DEFSPRITE_MCDATA       = 0x130;

    private const int BTN_CLIP               = 0x48;
    private const int BTN_SEMI_DISABLED      = 0x5A;
    private const int BTN_ONCLICK_IMPL       = 0xF0;
    private const int BTN_LABEL_W            = 0x1B8;
    private const int BTN_SOUND_PREFIX       = 0x1F8;
    private const int BTN_USERDATA           = 0x218;
    private const int BTN_USE_HAND_CURSOR    = 0x236;
    private const int BTN_CACHED_ORIG_MATRIX = 0x2A8;
    private const int BTN_HOVER_SCALE        = 0x2E8;
    private const int BTN_STATE              = 0x2F0;
    private const int BTN_PREV_STATE         = 0x2F4;
    private const int BTN_PREV_PLAYED_STATE  = 0x2F8;
    private const int BTN_STATE_DISABLED     = 4;
    private const int BTN_STRUCT_SIZE        = 0x3C0;

    private const int COMP_DELETED           = 0x0F;

    // NativeSWF art dimensions verified from ui.swf & house.swf (top-level exported DefineSprites)
    private const string BOX_CLIP            = "InventoryGridBGBox";
    private const double ITEMBOX_W           = 121.0;
    private const double ITEMBOX_H           = 113.2;
    private const double PAUSEBTN_W          = 323.8;
    private const double PAUSEBTN_H          = 98.1;
    private const double NAMETAG_CENTER_DX   = 41.55; // HouseNametag EditText RECT [-154.45..+237.55] -> center +41.55
    private const double NAMETAG_CENTER_DY   = 60.0;  // catname EditText sits at y = -60 in HouseNametag

    // Verified DynamicTextBox outline RGBA offsets from DynamicTextBox::SetColor (0x98E640)
    private const int DTB_COLOR_RGBA         = 0xE8;
    private const int DTB_OUTLINE_RGBA       = 0xEC;
    private const int DTB_OUTLINE_STACK_CNT  = 0x334;
    private const int DTB_OUTLINE_STACK_DATA = 0x338;

    [StructLayout(LayoutKind.Sequential, Size = 32)]
    private struct GameStdString
    {
        public fixed byte Buf[16];
        public ulong Size;
        public ulong Cap;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Color4f
    {
        public float R, G, B, A;
        public Color4f(float r, float g, float b, float a = 1.0f) { R = r; G = g; B = b; A = a; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MTM_SwfBridge
    {
        public int StructSize;
        public nint IsAvailable;
        public nint UpsertPanel;
        public nint SetPanelVisible;
        public nint IsPanelVisible;
        public nint RemovePanel;
        public nint SetActionCallback;
        public nint ShowToast;
        public nint LoadSwf;
        public nint ShowConfirm;
    }

    [DllImport(BOOT, CallingConvention = CallingConvention.Cdecl)]
    private static extern int MTM_SwfRegisterBridge(MTM_SwfBridge* bridge);

    [DllImport(BOOT, CallingConvention = CallingConvention.Cdecl)]
    private static extern int MTM_SwfSetTextCapture(int active, nint cb, nint userData);

    [DllImport(BOOT, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int MTM_SwfLobbyCommand(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string cmdUtf8,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string argUtf8,
        byte* outBuf,
        int outCap);

    // ── Retained SWF Panel Model ─────────────────────────────────────

    internal sealed class SwfWidgetSpec
    {
        public string Type = "";
        public string Id = "";
        public string Label = "";
        public string Align = "center";
        public string Placeholder = "";
        public string OverlayText = "";
        public string Value = "";
        public bool HasValue;
        public bool ForceValue;
        public bool Muted;
        public bool Enabled = true;
        public bool Accent;
        public bool Checked;
        public bool HasChecked;
        public double Width;
        public double Height;
        public double Fraction;
        public double Spacing = 10.0;
        public int MaxLen = 192;
        public int SelectedIndex;
        public bool HasSelectedIndex;
        public bool HasColor;
        public float ColR = 1f, ColG = 1f, ColB = 1f, ColA = 1f;
        public List<string> Items = new();
        public List<SwfWidgetSpec> Children = new();
    }

    internal sealed class SwfPanelModel
    {
        public string Id = "";
        public string Title = "";
        public string Anchor = "center";
        public double OffsetX;
        public double OffsetY;
        public double Width = 520.0;
        public double Height;
        public bool Visible = true;
        public bool Closable;
        public bool TitleBar;
        public bool DimBackground;
        public bool Modal;
        public bool DarkTheme;
        public int AccentKind;
        public string CustomClip = "";
        public string PendingFocusWidget = "";
        public string StructureSignature = "";
        public List<SwfWidgetSpec> Widgets = new();

        public Dictionary<string, string> TextState = new(StringComparer.Ordinal);
        public Dictionary<string, string> LastSpecText = new(StringComparer.Ordinal);
        public Dictionary<string, int> IntState = new(StringComparer.Ordinal);
        public Dictionary<string, int> ListPage = new(StringComparer.Ordinal);
        public Dictionary<string, bool> BoolState = new(StringComparer.Ordinal);

        public bool Dirty = true;
        public bool StructureDirty = true;

        // Live materialized SWF handles (only valid on main thread while _overlayScene is alive)
        public double BoundsX0, BoundsY0, BoundsX1, BoundsY1;
        public List<nint> OwnedEntities = new();
        public List<nint> OwnedButtonClips = new();
        public List<int> OwnedButtonIds = new();
        public Dictionary<string, SwfLiveWidget> LiveWidgets = new(StringComparer.Ordinal);
        public nint AccentStripeRenderer;
        public nint CardRenderer;
        public nint DimRenderer;
    }

    internal sealed class SwfLiveWidget
    {
        public string Id = "";
        public string Type = "";
        public string Prefix = "";
        public nint ButtonPtr;
        public nint ButtonClipPtr;
        public nint TextRenderer;
        public nint TextBoxPtr;
        public nint TextRenderer2;
        public nint TextBoxPtr2;
        public nint BgRenderer;
        public nint FillRenderer;
        public double BaseX, BaseY, BaseW, BaseH;
        public bool Accent;
        public bool Enabled = true;
        public bool TransparentHitbox;
        public List<nint> RowBgRenderers = new();
        public List<nint> RowTextBoxes = new();
        public List<int> RowButtonIds = new();
    }

    private sealed class SwfButtonBinding
    {
        public int Id;
        public Action? OnClick;
        public Action<nint, bool>? OnPassThroughClick;
    }

    private sealed class ActiveConfirmState
    {
        public nint Scene;
        public nint ConfirmClip;
        public int YesBtnId;
        public int NoBtnId;
        public Action<bool>? OnResult;
        public bool Fired;
        public bool HasChoice;
        public bool ChosenResult;
        public nint PendingForceRetryBtn;
        public int ForceRetryFramesLeft;

        public void FireOnce(bool confirmed)
        {
            if (Fired) return;
            Fired = true;
            var cb = OnResult;
            if (cb != null)
            {
                try { cb(confirmed); } catch { }
            }
        }
    }

    private sealed class SwfToastModel
    {
        public int Id;
        public string Text = "";
        public long CreatedMs;
        public int DurationMs;
        public int Kind;
        public nint BorderEntity;
        public nint BorderRenderer;
        public nint BgEntity;
        public nint BgRenderer;
        public nint StripeEntity;
        public nint StripeRenderer;
        public nint TextEntity;
        public nint TextRenderer;
        public nint TextBox;
    }

    private sealed class SwfCustomSceneHandle
    {
        public string Name = "";
        public nint Director;
        public nint Scene;
        public nint Camera;
        public bool BlockUnderlying;
        public List<nint> BlockedScenes = new();
        public Dictionary<int, SwfCustomElement> Elements = new();
    }

    internal sealed class SwfCustomElement
    {
        public int Handle;
        public string SceneName = "";
        public nint Entity;
        public nint Renderer;
        public nint Transform;
        public nint TextBox;
        public bool IsLabel;
        public double Scale = 1.0;
    }

    private sealed class PendingPanelCallback
    {
        public nint NativeCb;
        public nint UserData;
        public Action<string, string, string>? ManagedCb;
    }

    // ── State ────────────────────────────────────────────────────────

    private static readonly object _sync = new();
    private static bool _installed;
    private static bool _bridgeRegistered;

    private static readonly List<SwfPanelModel> _panels = new();
    private static readonly Dictionary<string, PendingPanelCallback> _panelCallbacks = new(StringComparer.Ordinal);
    private static readonly List<SwfToastModel> _toasts = new();
    private static readonly Dictionary<int, SwfButtonBinding> _buttons = new();
    private static readonly Dictionary<string, SwfCustomSceneHandle> _customScenes = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<int, SwfCustomElement> _customElements = new();

    private static int _nextButtonId = 1;
    private static int _nextToastId = 1;
    private static int _nextCustomElemId = 1;

    // Shared overlay scene for player panels + toasts
    private static nint _overlayDirector;
    private static nint _overlayScene;
    private static nint _overlayCamera;
    private static nint _btnTemplateRenderer;
    private static nint _btnTemplateMcData;
    private static nint _btnHostRenderer;
    private static nint _btnHostContainer;
    private static readonly List<nint> _blockedScenes = new();
    private static bool _underlyingBlocked;
    private static double _animClockSec;

    // Active focusable SWF input_text field
    private static string? _focusedPanelId;
    private static string? _focusedWidgetId;
    private static bool _focusedSelectAll;
    private static readonly Queue<(int kind, string text)> _pendingTextEvents = new();

    // Active native YesNoPrompt tracking
    private static int _confirmOpenCount;
    private static nint _pendingConfirmScene;
    private static string _pendingConfirmPrompt = "";
    private static string? _pendingConfirmYes;
    private static string? _pendingConfirmNo;
    private static Action<bool>? _pendingConfirmCb;
    private static int _pendingConfirmRetries;
    private static readonly List<ActiveConfirmState> _activeConfirms = new();

    // Lua-owned SWF panels/scenes cleaned up on Lua VM hot-reload
    private static readonly HashSet<string> _luaOwnedPanels = new(StringComparer.Ordinal);
    private static readonly HashSet<string> _luaOwnedScenes = new(StringComparer.OrdinalIgnoreCase);

    public static bool HasRequiredTargets()
        => GameResolver.DirectorAddScene != 0 &&
           GameResolver.SceneCreateEntity != 0 &&
           GameResolver.SceneCreateRenderCore != 0 &&
           GameResolver.SceneCreateCamera != 0 &&
           GameResolver.SceneCreateRendererEmpty != 0 &&
           GameResolver.RendererInit != 0 &&
           GameResolver.RendererFindChild != 0 &&
           GameResolver.DisplayObjectContainerFindChild != 0 &&
           GameResolver.DynamicTextBoxSetText != 0 &&
           GameResolver.DynamicTextBoxSetColor != 0 &&
           GameResolver.MovieClipGotoAndStopInt != 0 &&
           GameResolver.MovieClipGotoAndStopStr != 0 &&
           GameResolver.CameraGetMouse != 0 &&
           GameResolver.DefineSpriteCreateDisplayObject != 0 &&
           GameResolver.DisplayObjectContainerAddChild != 0 &&
           GameResolver.SceneCreateButtonBare != 0 &&
           GameResolver.ButtonFixLabel != 0 &&
           GameResolver.ButtonEnable != 0 &&
           GameResolver.StdStringAssign != 0 &&
           GameResolver.StdWStringAssign != 0 &&
           GameResolver.StdStringDtor != 0 &&
           GameResolver.StdWStringDtor != 0 &&
           GameResolver.CatDataAlloc != 0;

    /// <summary>True once all native SWF engine targets resolved AND MewDirector is live.</summary>
    public static bool IsAvailable
        => HasRequiredTargets() && ResolveDirector() != 0;

    public static int ActivePanelCount
    {
        get
        {
            lock (_sync)
            {
                int n = 0;
                for (int i = 0; i < _panels.Count; i++)
                    if (_panels[i].Visible) n++;
                return n;
            }
        }
    }

    public static int ActiveToastCount
    {
        get { lock (_sync) return _toasts.Count; }
    }

    public static bool IsSceneAlive => IsOverlaySceneAlive();

    // ── Lifecycle & Boot Bridge Registration ─────────────────────────

    public static void Install()
    {
        if (_installed) return;
        _installed = true;

        CoreThread.RegisterTick(OnMainThreadTick);
        RegisterBootBridge();
        NativeSwfLobby.Install();

        ModTheMewCore.Log(
            $"[SwfUI] Native Flash/SWF UI engine ready (targetsOk={HasRequiredTargets()}, bridge={_bridgeRegistered})");
    }

    private static void RegisterBootBridge()
    {
        if (_bridgeRegistered) return;
        try
        {
            MTM_SwfBridge bridge = new()
            {
                StructSize       = sizeof(MTM_SwfBridge),
                IsAvailable      = (nint)(delegate* unmanaged[Cdecl]<int>)&BridgeIsAvailable,
                UpsertPanel      = (nint)(delegate* unmanaged[Cdecl]<byte*, byte*, int>)&BridgeUpsertPanel,
                SetPanelVisible  = (nint)(delegate* unmanaged[Cdecl]<byte*, int, int>)&BridgeSetPanelVisible,
                IsPanelVisible   = (nint)(delegate* unmanaged[Cdecl]<byte*, int>)&BridgeIsPanelVisible,
                RemovePanel      = (nint)(delegate* unmanaged[Cdecl]<byte*, int>)&BridgeRemovePanel,
                SetActionCallback= (nint)(delegate* unmanaged[Cdecl]<byte*, nint, nint, int>)&BridgeSetActionCallback,
                ShowToast        = (nint)(delegate* unmanaged[Cdecl]<byte*, int, int, int>)&BridgeShowToast,
                LoadSwf          = (nint)(delegate* unmanaged[Cdecl]<byte*, int>)&BridgeLoadSwf,
                ShowConfirm      = (nint)(delegate* unmanaged[Cdecl]<byte*, byte*, byte*, nint, nint, int>)&BridgeShowConfirm,
            };
            int rc = MTM_SwfRegisterBridge(&bridge);
            _bridgeRegistered = (rc == 0);
        }
        catch (Exception ex)
        {
            ModTheMewCore.Log($"[SwfUI] MTM_SwfRegisterBridge skipped: {ex.Message}");
        }
    }

    // ── Unmanaged Bridge Entrypoints (called from ModTheMewBoot.dll) ─

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int BridgeIsAvailable() => IsAvailable ? 1 : 0;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int BridgeUpsertPanel(byte* panelIdUtf8, byte* specJsonUtf8)
    {
        if (panelIdUtf8 == null || specJsonUtf8 == null) return -1;
        string id = Marshal.PtrToStringUTF8((nint)panelIdUtf8) ?? "";
        string json = Marshal.PtrToStringUTF8((nint)specJsonUtf8) ?? "";
        return UpsertPanel(id, json) ? 0 : -1;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int BridgeSetPanelVisible(byte* panelIdUtf8, int visible)
    {
        if (panelIdUtf8 == null) return -1;
        string id = Marshal.PtrToStringUTF8((nint)panelIdUtf8) ?? "";
        return SetPanelVisible(id, visible != 0) ? 0 : -7;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int BridgeIsPanelVisible(byte* panelIdUtf8)
    {
        if (panelIdUtf8 == null) return 0;
        string id = Marshal.PtrToStringUTF8((nint)panelIdUtf8) ?? "";
        return IsPanelVisible(id) ? 1 : 0;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int BridgeRemovePanel(byte* panelIdUtf8)
    {
        if (panelIdUtf8 == null) return -1;
        string id = Marshal.PtrToStringUTF8((nint)panelIdUtf8) ?? "";
        return RemovePanel(id) ? 0 : -7;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int BridgeSetActionCallback(byte* panelIdUtf8, nint cb, nint userData)
    {
        if (panelIdUtf8 == null) return -1;
        string id = Marshal.PtrToStringUTF8((nint)panelIdUtf8) ?? "";
        SetNativeActionCallback(id, cb, userData);
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int BridgeShowToast(byte* utf8Text, int durationMs, int kind)
    {
        if (utf8Text == null) return -1;
        string text = Marshal.PtrToStringUTF8((nint)utf8Text) ?? "";
        return ShowToast(text, durationMs, kind) ? 0 : -1;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int BridgeLoadSwf(byte* pathUtf8)
    {
        if (pathUtf8 == null) return -1;
        string path = Marshal.PtrToStringUTF8((nint)pathUtf8) ?? "";
        return LoadSwf(path) > 0 ? 0 : -1;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int BridgeShowConfirm(
        byte* promptUtf8,
        byte* yesLabelUtf8,
        byte* noLabelUtf8,
        nint cb,
        nint userData)
    {
        if (promptUtf8 == null) return -1;
        string prompt = Marshal.PtrToStringUTF8((nint)promptUtf8) ?? "";
        string yesLbl = yesLabelUtf8 != null ? (Marshal.PtrToStringUTF8((nint)yesLabelUtf8) ?? "") : "";
        string noLbl  = noLabelUtf8  != null ? (Marshal.PtrToStringUTF8((nint)noLabelUtf8)  ?? "") : "";

        Action<bool>? wrapped = cb != 0
            ? confirmed => ((delegate* unmanaged[Cdecl]<int, nint, void>)cb)(confirmed ? 1 : 0, userData)
            : null;
        return ShowConfirm(prompt, wrapped, yesLbl, noLbl) ? 0 : -8;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnSwfTextInput(int kind, byte* utf8Text, nint userData)
    {
        try
        {
            string s = utf8Text != null ? (Marshal.PtrToStringUTF8((nint)utf8Text) ?? "") : "";
            lock (_sync)
            {
                if (_pendingTextEvents.Count < 256)
                    _pendingTextEvents.Enqueue((kind, s));
            }
        }
        catch { }
    }

    // ── Public Managed / Lua-Accessible API ──────────────────────────

    public static int LoadSwf(string swfSpec, string? ownerMod = null)
        => GonInjector.RegisterSwfAppend(swfSpec, ownerMod);

    public static bool UpsertPanel(string panelId, string specJson)
    {
        if (string.IsNullOrWhiteSpace(panelId) || string.IsNullOrWhiteSpace(specJson))
            return false;

        Dictionary<string, object?> root;
        try { root = ModStorage.ParseJsonObject(specJson); }
        catch { return false; }

        lock (_sync)
        {
            SwfPanelModel? panel = FindPanelLocked(panelId);
            bool isNew = false;
            if (panel == null)
            {
                if (_panels.Count >= 64) return false;
                panel = new SwfPanelModel { Id = panelId };
                _panels.Add(panel);
                isNew = true;
            }

            string oldSig = panel.StructureSignature;
            bool oldVisible = panel.Visible;
            double oldW = panel.Width, oldH = panel.Height, oldOx = panel.OffsetX, oldOy = panel.OffsetY;
            string oldAnchor = panel.Anchor;
            bool oldDim = panel.DimBackground;
            bool oldDark = panel.DarkTheme;

            if (root.ContainsKey("title") || isNew)         panel.Title = GetStr(root, "title", "");
            if (root.ContainsKey("anchor") || isNew)        panel.Anchor = GetStr(root, "anchor", "center");
            if (root.ContainsKey("offsetX") || isNew)       panel.OffsetX = GetDbl(root, "offsetX", 0.0);
            if (root.ContainsKey("offsetY") || isNew)       panel.OffsetY = GetDbl(root, "offsetY", 0.0);
            if (root.ContainsKey("width") || isNew)         panel.Width = GetDbl(root, "width", 520.0);
            if (root.ContainsKey("height") || isNew)        panel.Height = GetDbl(root, "height", 0.0);
            if (root.ContainsKey("visible"))                panel.Visible = GetBool(root, "visible", true);
            else if (isNew)                                 panel.Visible = true;
            if (root.ContainsKey("closable") || isNew)      panel.Closable = GetBool(root, "closable", false);
            if (root.ContainsKey("titleBar"))               panel.TitleBar = GetBool(root, "titleBar", !string.IsNullOrEmpty(panel.Title));
            else if (isNew)                                 panel.TitleBar = !string.IsNullOrEmpty(panel.Title);
            if (root.ContainsKey("dimBackground") || isNew) panel.DimBackground = GetBool(root, "dimBackground", false);
            if (root.ContainsKey("modal") || isNew)         panel.Modal = GetBool(root, "modal", panel.DimBackground);
            if (root.ContainsKey("darkTheme") || root.ContainsKey("theme") || isNew)
            {
                string themeStr = GetStr(root, "theme", "").Trim().ToLowerInvariant();
                panel.DarkTheme = GetBool(root, "darkTheme", themeStr == "dark");
            }
            if (root.ContainsKey("accentKind") || isNew)    panel.AccentKind = Math.Clamp(GetInt(root, "accentKind", 0), 0, 3);
            if (root.ContainsKey("clip") || isNew)          panel.CustomClip = GetStr(root, "clip", "");
            if (root.ContainsKey("focusWidget"))
            {
                string fw = GetStr(root, "focusWidget", "").Trim();
                panel.PendingFocusWidget = fw;
            }

            if (root.TryGetValue("widgets", out object? wObj) && wObj is List<object?> wList)
            {
                panel.Widgets.Clear();
                for (int i = 0; i < wList.Count; i++)
                {
                    if (wList[i] is Dictionary<string, object?> wd)
                    {
                        var ws = ParseWidgetSpec(wd, 0);
                        if (ws != null) panel.Widgets.Add(ws);
                    }
                }
                SyncPanelFormDefaults(panel, panel.Widgets);
            }

            string newSig = BuildStructureSignature(panel);
            panel.StructureSignature = newSig;
            panel.Dirty = true;

            if (isNew ||
                !string.Equals(oldSig, newSig, StringComparison.Ordinal) ||
                oldVisible != panel.Visible ||
                Math.Abs(oldW - panel.Width) > 0.5 ||
                Math.Abs(oldH - panel.Height) > 0.5 ||
                Math.Abs(oldOx - panel.OffsetX) > 0.5 ||
                Math.Abs(oldOy - panel.OffsetY) > 0.5 ||
                !string.Equals(oldAnchor, panel.Anchor, StringComparison.Ordinal) ||
                oldDim != panel.DimBackground ||
                oldDark != panel.DarkTheme)
            {
                panel.StructureDirty = true;
            }
        }

        return true;
    }

    public static bool SetPanelVisible(string panelId, bool visible)
    {
        if (string.IsNullOrWhiteSpace(panelId)) return false;
        lock (_sync)
        {
            var panel = FindPanelLocked(panelId);
            if (panel == null) return false;
            if (panel.Visible != visible)
            {
                panel.Visible = visible;
                panel.Dirty = true;
                panel.StructureDirty = true;
                if (!visible && string.Equals(_focusedPanelId, panelId, StringComparison.Ordinal))
                    ClearFocusedInputLocked();
            }
            return true;
        }
    }

    public static bool IsPanelVisible(string panelId)
    {
        if (string.IsNullOrWhiteSpace(panelId)) return false;
        lock (_sync)
        {
            var panel = FindPanelLocked(panelId);
            return panel != null && panel.Visible;
        }
    }

    public static bool RemovePanel(string panelId)
    {
        if (string.IsNullOrWhiteSpace(panelId)) return false;
        SwfPanelModel? removed = null;
        lock (_sync)
        {
            for (int i = 0; i < _panels.Count; i++)
            {
                if (string.Equals(_panels[i].Id, panelId, StringComparison.Ordinal))
                {
                    removed = _panels[i];
                    _panels.RemoveAt(i);
                    break;
                }
            }
            if (string.Equals(_focusedPanelId, panelId, StringComparison.Ordinal))
                ClearFocusedInputLocked();
        }
        if (removed == null) return false;
        CoreThread.EnqueueMainThread(() => DestroyPanelEntitiesOnMainThread(removed));
        return true;
    }

    public static void SetNativeActionCallback(string panelId, nint cb, nint userData)
    {
        if (string.IsNullOrWhiteSpace(panelId)) return;
        lock (_sync)
        {
            if (!_panelCallbacks.TryGetValue(panelId, out var reg))
            {
                if (cb == 0) return;
                reg = new PendingPanelCallback();
                _panelCallbacks[panelId] = reg;
            }
            reg.NativeCb = cb;
            reg.UserData = userData;
            if (reg.NativeCb == 0 && reg.ManagedCb == null)
                _panelCallbacks.Remove(panelId);
        }
    }

    public static void SetManagedActionCallback(string panelId, Action<string, string, string>? cb)
    {
        if (string.IsNullOrWhiteSpace(panelId)) return;
        lock (_sync)
        {
            if (!_panelCallbacks.TryGetValue(panelId, out var reg))
            {
                if (cb == null) return;
                reg = new PendingPanelCallback();
                _panelCallbacks[panelId] = reg;
            }
            reg.ManagedCb = cb;
            if (reg.NativeCb == 0 && reg.ManagedCb == null)
                _panelCallbacks.Remove(panelId);
        }
    }

    public static bool ShowToast(string text, int durationMs = 3500, int kind = TOAST_ACCENT)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        if (durationMs <= 0) durationMs = 3000;
        durationMs = Math.Clamp(durationMs, 250, 30000);
        kind = Math.Clamp(kind, TOAST_INFO, TOAST_ACCENT);

        lock (_sync)
        {
            if (_toasts.Count >= 6)
            {
                var oldest = _toasts[0];
                _toasts.RemoveAt(0);
                CoreThread.EnqueueMainThread(() => DestroyToastEntitiesOnMainThread(oldest));
            }
            _toasts.Add(new SwfToastModel
            {
                Id = _nextToastId++,
                Text = text.Trim(),
                CreatedMs = Environment.TickCount64,
                DurationMs = durationMs,
                Kind = kind,
            });
        }
        return true;
    }

    /// <summary>
    /// Open Mewgenics's own native `YesNoPrompt` (`ConfirmationBox` SWF) modal with custom raw prompt
    /// text and optional custom button labels, routing clicks back to <paramref name="onResult"/>.
    /// </summary>
    public static bool ShowConfirm(
        string promptText,
        Action<bool>? onResult,
        string? yesLabel = null,
        string? noLabel = null)
    {
        if (string.IsNullOrWhiteSpace(promptText) || GameResolver.YesNoPromptOpen == 0)
            return false;

        void OpenOnMain()
        {
            try
            {
                nint director = ResolveDirector();
                if (director == 0) return;
                nint parentScene = FindTopNonOverlayScene(director);
                if (parentScene == 0) return;

                // YesNoPrompt::Open(std::string keyByVal, std::function<void()> onYes, std::function<void()> onNo, Scene* parent)
                // Pass empty std::function structs (zeroed 64 bytes -> null _Impl* at +0x38, zero MSVC vtable risk)
                // and bind callbacks via our safe BTN_USERDATA button interception on the spawned ConfirmationBox!
                GameStdString keyStr = default;
                InitByValGameString(&keyStr, promptText.Length <= 40 ? promptText : "POPUP_MODAL_CONFIRM");

                byte* emptyYesFn = stackalloc byte[64];
                byte* emptyNoFn  = stackalloc byte[64];
                NativeMemory.Clear(emptyYesFn, 64);
                NativeMemory.Clear(emptyNoFn, 64);

                ((delegate* unmanaged[Cdecl]<GameStdString*, void*, void*, nint, void>)
                    GameResolver.YesNoPromptOpen)(&keyStr, emptyYesFn, emptyNoFn, parentScene);

                // Find the newly spawned "YesNoPrompt" scene and apply exact raw prompt text + button tags
                nint ynpScene = FindSceneByName(director, "YesNoPrompt");
                if (IsReadable(ynpScene, 0x4E0))
                {
                    _confirmOpenCount++;
                    if (!PatchYesNoPromptScene(ynpScene, promptText, yesLabel, noLabel, onResult))
                    {
                        _pendingConfirmScene = ynpScene;
                        _pendingConfirmPrompt = promptText;
                        _pendingConfirmYes = yesLabel;
                        _pendingConfirmNo = noLabel;
                        _pendingConfirmCb = onResult;
                        _pendingConfirmRetries = 6;
                    }
                }
            }
            catch (Exception ex)
            {
                ModTheMewCore.Log($"[SwfUI] ShowConfirm error: {ex.Message}");
            }
        }

        if (CoreThread.IsOnGameThread) OpenOnMain();
        else CoreThread.EnqueueMainThread(OpenOnMain);
        return true;
    }

    // ── Low-Level Native SWF Scene / Clip / Text API (for Lua & custom .swf mods) ──

    public static bool OpenCustomScene(string sceneName, double sortDepth = 999985.0, bool blockUnderlying = false)
    {
        if (string.IsNullOrWhiteSpace(sceneName) || !IsAvailable) return false;
        string clean = sceneName.Trim();

        bool ok = false;
        void Run()
        {
            CloseCustomSceneOnMainThread(clean);
            nint dir = ResolveDirector();
            if (dir == 0) return;

            nint scene = CreateNativeUiScene(dir, clean, sortDepth, out nint cam);
            if (scene == 0 || cam == 0) return;

            var handle = new SwfCustomSceneHandle
            {
                Name = clean,
                Director = dir,
                Scene = scene,
                Camera = cam,
                BlockUnderlying = blockUnderlying,
            };
            if (blockUnderlying)
                BlockOtherScenes(dir, scene, handle.BlockedScenes);

            lock (_sync) _customScenes[clean] = handle;
            ok = true;
        }

        if (CoreThread.IsOnGameThread) Run();
        else CoreThread.RunOnMainThreadSync(Run, 1500);
        return ok;
    }

    public static bool CloseCustomScene(string sceneName)
    {
        if (string.IsNullOrWhiteSpace(sceneName)) return false;
        string clean = sceneName.Trim();
        if (CoreThread.IsOnGameThread)
            return CloseCustomSceneOnMainThread(clean);
        bool ok = false;
        CoreThread.RunOnMainThreadSync(() => ok = CloseCustomSceneOnMainThread(clean), 1500);
        return ok;
    }

    public static int AddCustomClip(
        string sceneName,
        string clipSymbol,
        double x, double y,
        double sx = 1.0, double sy = 1.0,
        int layer = 32,
        double alpha = 1.0)
    {
        if (string.IsNullOrWhiteSpace(sceneName) || string.IsNullOrWhiteSpace(clipSymbol)) return 0;
        int handleId = 0;
        void Run()
        {
            SwfCustomSceneHandle? sc;
            lock (_sync) _customScenes.TryGetValue(sceneName.Trim(), out sc);
            if (sc == null || !SceneIsAliveInDirector(sc.Director, sc.Scene)) return;

            nint ent = SpawnClipEntity(sc.Scene, clipSymbol.Trim(), x, y, sx, sy, layer, alpha, out nint ren, out nint tr);
            if (ent == 0 || ren == 0) return;

            lock (_sync)
            {
                handleId = _nextCustomElemId++;
                var el = new SwfCustomElement
                {
                    Handle = handleId,
                    SceneName = sc.Name,
                    Entity = ent,
                    Renderer = ren,
                    Transform = tr,
                    Scale = sx,
                };
                sc.Elements[handleId] = el;
                _customElements[handleId] = el;
            }
        }

        if (CoreThread.IsOnGameThread) Run();
        else CoreThread.RunOnMainThreadSync(Run, 1500);
        return handleId;
    }

    public static int AddCustomText(
        string sceneName,
        string text,
        double x, double y,
        double scale = 1.2,
        int layer = 38,
        float r = 0.12f, float g = 0.10f, float b = 0.08f, float a = 1.0f)
    {
        if (string.IsNullOrWhiteSpace(sceneName)) return 0;
        int handleId = 0;
        void Run()
        {
            SwfCustomSceneHandle? sc;
            lock (_sync) _customScenes.TryGetValue(sceneName.Trim(), out sc);
            if (sc == null || !SceneIsAliveInDirector(sc.Director, sc.Scene)) return;

            nint ent = SpawnLabelEntity(sc.Scene, text ?? "", x, y, scale, layer, new Color4f(r, g, b, a),
                out nint ren, out nint tr, out nint tb);
            if (ent == 0 || ren == 0) return;

            lock (_sync)
            {
                handleId = _nextCustomElemId++;
                var el = new SwfCustomElement
                {
                    Handle = handleId,
                    SceneName = sc.Name,
                    Entity = ent,
                    Renderer = ren,
                    Transform = tr,
                    TextBox = tb,
                    IsLabel = true,
                    Scale = scale,
                };
                sc.Elements[handleId] = el;
                _customElements[handleId] = el;
            }
        }

        if (CoreThread.IsOnGameThread) Run();
        else CoreThread.RunOnMainThreadSync(Run, 1500);
        return handleId;
    }

    public static bool SetCustomElementText(int handle, string text)
    {
        SwfCustomElement? el;
        lock (_sync) _customElements.TryGetValue(handle, out el);
        if (el == null || el.TextBox == 0) return false;
        CoreThread.EnqueueMainThread(() => SetDynamicTextBoxText(el.TextBox, text ?? ""));
        return true;
    }

    public static bool SetCustomElementColor(int handle, float r, float g, float b, float a = 1.0f)
    {
        SwfCustomElement? el;
        lock (_sync) _customElements.TryGetValue(handle, out el);
        if (el == null) return false;
        CoreThread.EnqueueMainThread(() =>
        {
            if (el.TextBox != 0)
                SetDynamicTextBoxColor(el.TextBox, new Color4f(r, g, b, a));
            else if (el.Renderer != 0)
                SetRendererTint(el.Renderer, r, g, b, a);
        });
        return true;
    }

    public static bool SetCustomElementPos(int handle, double x, double y)
    {
        SwfCustomElement? el;
        lock (_sync) _customElements.TryGetValue(handle, out el);
        if (el == null || el.Transform == 0) return false;
        CoreThread.EnqueueMainThread(() =>
        {
            double cy = el.IsLabel ? y + NAMETAG_CENTER_DY * el.Scale : y;
            SetTransformPos(el.Transform, x, cy, 0.0);
        });
        return true;
    }

    public static bool SetCustomElementScale(int handle, double sx, double sy)
    {
        SwfCustomElement? el;
        lock (_sync) _customElements.TryGetValue(handle, out el);
        if (el == null || el.Transform == 0) return false;
        CoreThread.EnqueueMainThread(() =>
        {
            el.Scale = sx;
            SetTransformScale(el.Transform, sx, sy);
        });
        return true;
    }

    public static bool SetCustomElementVisible(int handle, bool visible)
    {
        SwfCustomElement? el;
        lock (_sync) _customElements.TryGetValue(handle, out el);
        if (el == null || el.Renderer == 0) return false;
        CoreThread.EnqueueMainThread(() => SetRendererVisible(el.Renderer, visible));
        return true;
    }

    public static bool CustomElementGotoFrame(int handle, string? childName, int frame, string? label)
    {
        SwfCustomElement? el;
        lock (_sync) _customElements.TryGetValue(handle, out el);
        if (el == null || el.Renderer == 0) return false;
        CoreThread.EnqueueMainThread(() =>
        {
            nint target = string.IsNullOrEmpty(childName)
                ? (IsReadable(el.Renderer, REN_GRAPHICS + 8) ? *(nint*)(el.Renderer + REN_GRAPHICS) : 0)
                : FindRendererChild(el.Renderer, childName!);
            if (target == 0) return;
            if (!string.IsNullOrEmpty(label))
                GotoAndStopStr(target, label!);
            else
                GotoAndStopInt(target, frame);
        });
        return true;
    }

    public static Dictionary<string, object?> GetStatusSnapshot()
    {
        var panelIds = new List<object?>();
        lock (_sync)
        {
            for (int i = 0; i < _panels.Count; i++)
            {
                if (_panels[i].Visible)
                    panelIds.Add(_panels[i].Id);
            }
        }
        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["available"] = IsAvailable,
            ["targetsOk"] = HasRequiredTargets(),
            ["bridgeRegistered"] = _bridgeRegistered,
            ["sceneAlive"] = IsOverlaySceneAlive(),
            ["activePanels"] = panelIds,
            ["activePanelCount"] = panelIds.Count,
            ["activeToastCount"] = ActiveToastCount,
            ["lobbyVisible"] = NativeSwfLobby.IsSwfVisible,
            ["confirmCount"] = _confirmOpenCount,
            ["focusedInput"] = _focusedWidgetId ?? "",
        };
    }

    internal static bool UpsertLuaPanel(string panelId, string specJson)
    {
        bool ok = UpsertPanel(panelId, specJson);
        if (ok)
        {
            lock (_sync) _luaOwnedPanels.Add(panelId);
        }
        return ok;
    }

    internal static bool OpenLuaCustomScene(string sceneName, double sortDepth = 999985.0, bool blockUnderlying = false)
    {
        bool ok = OpenCustomScene(sceneName, sortDepth, blockUnderlying);
        if (ok)
        {
            lock (_sync) _luaOwnedScenes.Add(sceneName.Trim());
        }
        return ok;
    }

    /// <summary>Remove Lua-owned SWF panels/callbacks and custom scenes on Lua VM hot-reload.</summary>
    public static void ClearLuaOwnedUi()
    {
        List<string> panels;
        List<string> scenes;
        lock (_sync)
        {
            panels = new List<string>(_luaOwnedPanels);
            scenes = new List<string>(_luaOwnedScenes);
            _luaOwnedPanels.Clear();
            _luaOwnedScenes.Clear();
        }
        for (int i = 0; i < panels.Count; i++)
        {
            SetManagedActionCallback(panels[i], null);
            RemovePanel(panels[i]);
        }
        for (int i = 0; i < scenes.Count; i++)
            CloseCustomScene(scenes[i]);
    }

    // ── Button Click Dispatch (Called from InGameMenu.ButtonClickDetour) ─

    internal static bool TryInvokeButtonById(int buttonId)
    {
        SwfButtonBinding? binding;
        lock (_sync) _buttons.TryGetValue(buttonId, out binding);
        if (binding?.OnClick == null) return false;
        try
        {
            binding.OnClick();
            return true;
        }
        catch (Exception ex)
        {
            ModTheMewCore.Log($"[SwfUI] Button #{buttonId} callback error: {ex.Message}");
            return false;
        }
    }

    internal static bool TryInvokePassThroughButtonById(int buttonId, nint btnPtr, bool forced)
    {
        SwfButtonBinding? binding;
        lock (_sync) _buttons.TryGetValue(buttonId, out binding);
        if (binding?.OnPassThroughClick == null) return false;
        try
        {
            binding.OnPassThroughClick(btnPtr, forced);
            return true;
        }
        catch (Exception ex)
        {
            ModTheMewCore.Log($"[SwfUI] Pass-through button #{buttonId} callback error: {ex.Message}");
            return false;
        }
    }

    // ── Per-Frame Main-Thread Update Loop ────────────────────────────

    private static void OnMainThreadTick(double deltaSec)
    {
        _animClockSec += (deltaSec > 0 && deltaSec < 0.25) ? deltaSec : (1.0 / 60.0);

        if (!IsAvailable)
            return;

        // Sync NativeSwfLobby state with modthemew_lobby.c first
        NativeSwfLobby.TickOnMainThread();

        // Retry deferred YesNoPrompt patching if ConfirmationBox components initialized a frame later
        if (_pendingConfirmRetries > 0 && _pendingConfirmScene != 0)
        {
            _pendingConfirmRetries--;
            nint dir = ResolveDirector();
            if (dir != 0 && SceneIsAliveInDirector(dir, _pendingConfirmScene))
            {
                if (PatchYesNoPromptScene(_pendingConfirmScene, _pendingConfirmPrompt,
                        _pendingConfirmYes, _pendingConfirmNo, _pendingConfirmCb))
                {
                    _pendingConfirmRetries = 0;
                    _pendingConfirmScene = 0;
                    _pendingConfirmCb = null;
                }
            }
            else
            {
                _pendingConfirmRetries = 0;
                _pendingConfirmScene = 0;
                _pendingConfirmCb = null;
            }
        }

        // Track active YesNoPrompt modals through their native close animation so onResult fires
        // cleanly once YesNoPrompt::Close unpauses lower scenes (Scene+0x4D8 = 0) and exits.
        TickActiveConfirms();

        // Drain keyboard events captured by ModTheMewBoot WndProc for focused input_text
        ProcessPendingTextInputEvents();

        // Check whether anything needs our SWF overlay scene
        bool anyVisiblePanel = false;
        bool anyModalPanel = false;
        bool anyToast = false;
        long nowMs = Environment.TickCount64;

        List<SwfToastModel>? expiredToasts = null;
        lock (_sync)
        {
            for (int i = 0; i < _panels.Count; i++)
            {
                if (_panels[i].Visible)
                {
                    anyVisiblePanel = true;
                    if (_panels[i].Modal || _panels[i].DimBackground)
                        anyModalPanel = true;
                }
            }
            for (int i = _toasts.Count - 1; i >= 0; i--)
            {
                if (nowMs - _toasts[i].CreatedMs >= _toasts[i].DurationMs)
                {
                    expiredToasts ??= new List<SwfToastModel>();
                    expiredToasts.Add(_toasts[i]);
                    _toasts.RemoveAt(i);
                }
            }
            anyToast = _toasts.Count > 0;
        }

        if (expiredToasts != null)
        {
            for (int i = 0; i < expiredToasts.Count; i++)
                DestroyToastEntitiesOnMainThread(expiredToasts[i]);
        }

        bool needScene = anyVisiblePanel || anyToast;
        if (!needScene)
        {
            if (_overlayScene != 0)
                CloseOverlaySceneOnMainThread();
            return;
        }

        if (!EnsureOverlaySceneOnMainThread())
            return;

        // Sync all retained panels (materialize / in-place update / hide)
        SwfPanelModel[] panelSnap;
        lock (_sync) panelSnap = _panels.ToArray();

        for (int i = 0; i < panelSnap.Length; i++)
        {
            var p = panelSnap[i];
            if (!p.Visible)
            {
                if (p.OwnedEntities.Count > 0 || p.OwnedButtonClips.Count > 0)
                    DestroyPanelEntitiesOnMainThread(p);
                p.Dirty = false;
                p.StructureDirty = false;
                continue;
            }

            if (p.StructureDirty || p.OwnedEntities.Count == 0)
            {
                RebuildPanelOnMainThread(p);
            }
            else if (p.Dirty)
            {
                UpdatePanelInPlaceOnMainThread(p);
            }
            else
            {
                // Animate accent pulse & blinking input caret cleanly without rebuilding
                AnimatePanelLiveEffects(p);
            }
        }

        // Sync stacked click-through native SWF toasts
        SyncToastsOnMainThread(nowMs);

        // Click-swallowing: block underlying scenes whenever modal OR mouse hovers any visible SWF panel
        bool wantBlock = anyModalPanel;
        if (!wantBlock && anyVisiblePanel && _overlayCamera != 0 && TryGetMouseInOverlay(out double mx, out double my))
        {
            for (int i = 0; i < panelSnap.Length; i++)
            {
                var p = panelSnap[i];
                if (!p.Visible) continue;
                if (mx >= p.BoundsX0 && mx <= p.BoundsX1 && my >= p.BoundsY0 && my <= p.BoundsY1)
                {
                    wantBlock = true;
                    break;
                }
            }
        }

        UpdateUnderlyingSceneBlock(wantBlock);
    }

    // ── Overlay Scene Lifecycle ──────────────────────────────────────

    private static bool IsOverlaySceneAlive()
    {
        if (_overlayScene == 0 || _overlayDirector == 0) return false;
        nint dir = ResolveDirector();
        if (dir == 0 || dir != _overlayDirector) return false;
        return SceneIsAliveInDirector(dir, _overlayScene);
    }

    private static bool EnsureOverlaySceneOnMainThread()
    {
        if (IsOverlaySceneAlive())
            return true;

        // Previous scene was destroyed (e.g., scene transition); reset stale pointers & mark panels dirty
        ClearOverlayPointersAfterDestroy();

        nint dir = ResolveDirector();
        if (dir == 0) return false;

        nint scene = CreateNativeUiScene(dir, "MTM_SwfOverlay", OVERLAY_SORT_DEPTH, out nint cam);
        if (scene == 0 || cam == 0) return false;

        // 1. Spawn hidden PauseMenu2 template donor at (-9999, -9999) for authentic Button MovieClipData*
        //    (falls back to ConfirmationBox -> "yes" if PauseMenu2 symbol layout ever changes)
        nint donorEnt = SpawnClipEntity(scene, "PauseMenu2", -9999.0, -9999.0, 1.0, 1.0, 30, 0.0, out nint donorRen, out _);
        nint btnMcData = 0;
        if (donorEnt != 0 && donorRen != 0)
        {
            SetRendererVisible(donorRen, false);
            nint pbResume = FindRendererChild(donorRen, "pb_resume");
            if (IsReadable(pbResume, 0xF0))
                btnMcData = *(nint*)(pbResume + MC_MCDATA);
        }
        if (btnMcData == 0)
        {
            nint fbEnt = SpawnClipEntity(scene, "ConfirmationBox", -9999.0, -9999.0, 1.0, 1.0, 30, 0.0, out nint fbRen, out _);
            if (fbEnt != 0 && fbRen != 0)
            {
                SetRendererVisible(fbRen, false);
                nint yesClip = FindRendererChild(fbRen, "yes");
                if (IsReadable(yesClip, 0xF0))
                {
                    btnMcData = *(nint*)(yesClip + MC_MCDATA);
                    donorRen = fbRen;
                }
            }
        }

        // 2. Spawn clean 1280x720 button host container via HouseNametag at (0, 0) scale (1, 1) with "catname" hidden
        nint hostEnt = SpawnClipEntity(scene, "HouseNametag", 0.0, 0.0, 1.0, 1.0, 36, 1.0, out nint hostRen, out _);
        nint hostContainer = 0;
        if (hostEnt != 0 && hostRen != 0)
        {
            nint catname = FindRendererChild(hostRen, "catname");
            if (IsReadable(catname, 0x20))
                *(byte*)(catname + DO_FLAGS) &= unchecked((byte)~0x20);
            hostContainer = *(nint*)(hostRen + REN_GRAPHICS);
        }

        if (btnMcData == 0 || !IsReadable(hostContainer, 0xD0))
        {
            MarkSceneDestroying(scene);
            ModTheMewCore.Log($"[SwfUI] WARN: Failed to initialize SWF button host (mcData=0x{btnMcData:X}, host=0x{hostContainer:X})");
            return false;
        }

        _overlayDirector     = dir;
        _overlayScene        = scene;
        _overlayCamera       = cam;
        _btnTemplateRenderer = donorRen;
        _btnTemplateMcData   = btnMcData;
        _btnHostRenderer     = hostRen;
        _btnHostContainer    = hostContainer;
        ModTheMewCore.Log($"[SwfUI] Overlay scene created: 0x{scene:X} (cam=0x{cam:X}, mcData=0x{btnMcData:X}, host=0x{hostContainer:X})");

        lock (_sync)
        {
            for (int i = 0; i < _panels.Count; i++)
            {
                _panels[i].Dirty = true;
                _panels[i].StructureDirty = true;
            }
        }
        return true;
    }

    private static void CloseOverlaySceneOnMainThread()
    {
        UpdateUnderlyingSceneBlock(false);
        SetTextCaptureActive(false);

        nint dir = ResolveDirector();
        if (_overlayScene != 0 && dir != 0 && dir == _overlayDirector && SceneIsAliveInDirector(dir, _overlayScene))
            MarkSceneDestroying(_overlayScene);

        ClearOverlayPointersAfterDestroy();
    }

    private static void ClearOverlayPointersAfterDestroy()
    {
        lock (_sync)
        {
            for (int i = 0; i < _panels.Count; i++)
            {
                var p = _panels[i];
                for (int b = 0; b < p.OwnedButtonIds.Count; b++)
                    _buttons.Remove(p.OwnedButtonIds[b]);
                p.OwnedEntities.Clear();
                p.OwnedButtonClips.Clear();
                p.OwnedButtonIds.Clear();
                p.LiveWidgets.Clear();
                p.AccentStripeRenderer = 0;
                p.CardRenderer = 0;
                p.DimRenderer = 0;
                p.StructureDirty = true;
                p.Dirty = true;
            }
            for (int i = 0; i < _toasts.Count; i++)
            {
                _toasts[i].BgEntity = 0;
                _toasts[i].BgRenderer = 0;
                _toasts[i].StripeEntity = 0;
                _toasts[i].StripeRenderer = 0;
                _toasts[i].TextEntity = 0;
                _toasts[i].TextRenderer = 0;
                _toasts[i].TextBox = 0;
            }
        }

        _overlayDirector     = 0;
        _overlayScene        = 0;
        _overlayCamera       = 0;
        _btnTemplateRenderer = 0;
        _btnTemplateMcData   = 0;
        _btnHostRenderer     = 0;
        _btnHostContainer    = 0;
        _blockedScenes.Clear();
        _underlyingBlocked = false;
    }

    // ── Panel Materialization & Zero-Flicker In-Place Updates ────────

    private static void DestroyPanelEntitiesOnMainThread(SwfPanelModel p)
    {
        bool sceneOk = IsOverlaySceneAlive();
        if (sceneOk)
        {
            for (int i = 0; i < p.OwnedButtonClips.Count; i++)
            {
                nint clip = p.OwnedButtonClips[i];
                if (IsReadable(clip, 0x98))
                {
                    *(byte*)(clip + DO_FLAGS) &= unchecked((byte)~0x20);
                    SetDisplayObjectMatrix(clip, 0.001f, 0.001f, -9999f, -9999f);
                }
            }
            for (int i = 0; i < p.OwnedEntities.Count; i++)
            {
                DestroyEntityComponents(p.OwnedEntities[i]);
            }
        }

        lock (_sync)
        {
            for (int i = 0; i < p.OwnedButtonIds.Count; i++)
                _buttons.Remove(p.OwnedButtonIds[i]);
        }

        p.OwnedEntities.Clear();
        p.OwnedButtonClips.Clear();
        p.OwnedButtonIds.Clear();
        p.LiveWidgets.Clear();
        p.AccentStripeRenderer = 0;
        p.CardRenderer = 0;
        p.DimRenderer = 0;
    }

    private static void RebuildPanelOnMainThread(SwfPanelModel p)
    {
        DestroyPanelEntitiesOnMainThread(p);
        if (!p.Visible || !IsOverlaySceneAlive()) return;

        // Compute card dimensions in 1280x720 virtual UI space
        double cardW = Math.Clamp(p.Width > 0 ? p.Width : 540.0, 260.0, VIRTUAL_WIDTH - 40.0);
        double estH = EstimatePanelHeight(p, cardW);
        double cardH = p.Height > 0 ? Math.Clamp(p.Height, 100.0, VIRTUAL_HEIGHT - 24.0) : Math.Clamp(estH, 110.0, VIRTUAL_HEIGHT - 24.0);

        ComputePanelCenter(p, cardW, cardH, out double cx, out double cy);
        double x0 = cx - cardW * 0.5;
        double y0 = cy - cardH * 0.5;
        p.BoundsX0 = x0;
        p.BoundsY0 = y0;
        p.BoundsX1 = cx + cardW * 0.5;
        p.BoundsY1 = cy + cardH * 0.5;

        // 1. Optional dim backdrop (hand-drawn white box scaled fullscreen, tinted dark charcoal)
        if (p.DimBackground)
        {
            nint dimEnt = SpawnClipEntity(_overlayScene, "InventoryGridBGBox",
                VIRTUAL_WIDTH * 0.5, VIRTUAL_HEIGHT * 0.5,
                (VIRTUAL_WIDTH + 60.0) / ITEMBOX_W, (VIRTUAL_HEIGHT + 60.0) / ITEMBOX_H,
                31, 0.62, out nint dimRen, out _);
            if (dimEnt != 0)
            {
                SetRendererTint(dimRen, 0.05f, 0.05f, 0.07f, 0.62f);
                p.OwnedEntities.Add(dimEnt);
                p.DimRenderer = dimRen;
            }
        }

        // 2. Hand-drawn outer ink border + parchment or dark charcoal card body
        nint borderEnt = SpawnClipEntity(_overlayScene, "InventoryGridBGBox",
            cx, cy, (cardW + 10.0) / ITEMBOX_W, (cardH + 10.0) / ITEMBOX_H,
            32, 0.96, out nint borderRen, out _);
        if (borderEnt != 0)
        {
            if (p.DarkTheme)
                SetRendererTint(borderRen, 0.03f, 0.03f, 0.04f, 0.97f);
            else
                SetRendererTint(borderRen, 0.11f, 0.09f, 0.08f, 0.96f);
            p.OwnedEntities.Add(borderEnt);
        }

        string bgClip = !string.IsNullOrWhiteSpace(p.CustomClip) ? p.CustomClip : "InventoryGridBGBox";
        double bgSx = string.IsNullOrWhiteSpace(p.CustomClip) ? (cardW / ITEMBOX_W) : 1.0;
        double bgSy = string.IsNullOrWhiteSpace(p.CustomClip) ? (cardH / ITEMBOX_H) : 1.0;
        nint cardEnt = SpawnClipEntity(_overlayScene, bgClip, cx, cy, bgSx, bgSy, 33, 0.96, out nint cardRen, out _);
        if (cardEnt != 0)
        {
            if (string.IsNullOrWhiteSpace(p.CustomClip))
            {
                if (p.DarkTheme)
                    SetRendererTint(cardRen, 0.09f, 0.09f, 0.11f, 0.95f); // crisp dark charcoal HUD/chat backdrop
                else
                    SetRendererTint(cardRen, 0.94f, 0.90f, 0.82f, 0.96f); // iconic warm Mewgenics parchment!
            }
            p.OwnedEntities.Add(cardEnt);
            p.CardRenderer = cardRen;
        }

        // 3. Top Accent Banner Ribbon (Victory Gold / Defeat Crimson / Draw Blue)
        if (p.AccentKind != ACCENT_NONE)
        {
            Color4f ac = GetAccentColor(p.AccentKind);
            nint stripeEnt = SpawnClipEntity(_overlayScene, "InventoryGridBGBox",
                cx, y0 + 7.0, (cardW - 6.0) / ITEMBOX_W, 12.0 / ITEMBOX_H,
                34, 0.98, out nint stripeRen, out _);
            if (stripeEnt != 0)
            {
                SetRendererTint(stripeRen, ac.R, ac.G, ac.B, 0.98f);
                p.OwnedEntities.Add(stripeEnt);
                p.AccentStripeRenderer = stripeRen;
            }
        }

        // 4. Optional Title Bar + Close [X] Button
        double curY = y0 + (p.AccentKind != ACCENT_NONE ? 26.0 : 18.0);
        if (p.TitleBar && !string.IsNullOrWhiteSpace(p.Title))
        {
            Color4f titleCol = p.DarkTheme
                ? new Color4f(0.96f, 0.94f, 0.88f, 1.0f)
                : new Color4f(0.12f, 0.09f, 0.07f, 1.0f);
            nint tEnt = SpawnLabelEntity(_overlayScene, p.Title, cx, curY + 12.0, 1.25, 38,
                titleCol, out _, out _, out _, darkBackdrop: p.DarkTheme);
            if (tEnt != 0) p.OwnedEntities.Add(tEnt);
            curY += 32.0;
        }
        if (p.Closable)
        {
            string capturedPanelId = p.Id;
            SpawnSwfButton(p, "__close__", "X", x0 + cardW - 30.0, y0 + 24.0, 44.0, 32.0, true, false, () =>
            {
                SetPanelVisible(capturedPanelId, false);
                DispatchPanelAction(capturedPanelId, "__close__", BuildPanelPayloadJson(p));
            });
        }

        // 5. Materialize all widgets top-to-bottom inside card bounds
        for (int i = 0; i < p.Widgets.Count; i++)
        {
            curY = MaterializeWidget(p, p.Widgets[i], cx, curY, cardW - 36.0);
        }

        if (!string.IsNullOrEmpty(p.PendingFocusWidget))
        {
            string fw = p.PendingFocusWidget;
            p.PendingFocusWidget = "";
            SetFocusedInput(p.Id, fw);
            if (p.LiveWidgets.TryGetValue(fw, out var flive))
            {
                var fwSpec = FindWidgetRecursive(p.Widgets, fw);
                if (fwSpec != null) UpdateInputTextVisual(p, fwSpec, flive);
            }
        }

        p.StructureDirty = false;
        p.Dirty = false;
    }

    private static void UpdatePanelInPlaceOnMainThread(SwfPanelModel p)
    {
        // Update accent stripe color in-place
        if (p.AccentStripeRenderer != 0 && p.AccentKind != ACCENT_NONE)
        {
            Color4f ac = GetAccentColor(p.AccentKind);
            SetRendererTint(p.AccentStripeRenderer, ac.R, ac.G, ac.B, 0.98f);
        }

        // Recursively update every widget in-place without recreating entities
        UpdateWidgetListInPlace(p, p.Widgets);

        if (!string.IsNullOrEmpty(p.PendingFocusWidget))
        {
            string fw = p.PendingFocusWidget;
            p.PendingFocusWidget = "";
            SetFocusedInput(p.Id, fw);
            if (p.LiveWidgets.TryGetValue(fw, out var flive))
            {
                var fwSpec = FindWidgetRecursive(p.Widgets, fw);
                if (fwSpec != null) UpdateInputTextVisual(p, fwSpec, flive);
            }
        }
        p.Dirty = false;
    }

    private static void UpdateWidgetListInPlace(SwfPanelModel p, List<SwfWidgetSpec> widgets)
    {
        for (int i = 0; i < widgets.Count; i++)
        {
            var w = widgets[i];
            if (w.Type == "row")
            {
                UpdateWidgetListInPlace(p, w.Children);
                continue;
            }
            if (string.IsNullOrEmpty(w.Id) || !p.LiveWidgets.TryGetValue(w.Id, out var live))
                continue;

            switch (w.Type)
            {
                case "heading":
                {
                    Color4f col = w.HasColor
                        ? new Color4f(w.ColR, w.ColG, w.ColB, w.ColA)
                        : (p.DarkTheme ? new Color4f(0.98f, 0.92f, 0.72f, 1.0f) : GetHeadlineTextColor(p.AccentKind));
                    SetDynamicTextBoxColor(live.TextBoxPtr, col, darkBackdrop: p.DarkTheme);
                    SetDynamicTextBoxText(live.TextBoxPtr, w.Label);
                    break;
                }
                case "text":
                {
                    Color4f col = w.HasColor
                        ? new Color4f(w.ColR, w.ColG, w.ColB, w.ColA)
                        : GetPanelTextColor(p.DarkTheme, w.Muted);
                    SplitTwoLines(w.Label, 68, out string l1, out string l2);
                    SetDynamicTextBoxColor(live.TextBoxPtr, col, darkBackdrop: p.DarkTheme);
                    SetDynamicTextBoxText(live.TextBoxPtr, l1);
                    if (live.TextBoxPtr2 != 0)
                    {
                        SetDynamicTextBoxColor(live.TextBoxPtr2, col, darkBackdrop: p.DarkTheme);
                        SetDynamicTextBoxText(live.TextBoxPtr2, l2);
                    }
                    break;
                }
                case "button":
                {
                    live.Accent = w.Accent;
                    live.Enabled = w.Enabled;
                    UpdateSwfButtonState(live.ButtonPtr, live.ButtonClipPtr, w.Label, w.Enabled, w.Accent);
                    break;
                }
                case "progress":
                {
                    double frac = Math.Clamp(w.Fraction, 0.0, 1.0);
                    if (live.FillRenderer != 0)
                    {
                        double fillW = Math.Max(2.0, (live.BaseW - 4.0) * frac);
                        SetRendererVisible(live.FillRenderer, frac > 0.001);
                        if (IsReadable(live.FillRenderer, REN_TRANSFORM + 8))
                        {
                            nint tr = *(nint*)(live.FillRenderer + REN_TRANSFORM);
                            SetTransformPos(tr, live.BaseX - (live.BaseW - 4.0) * 0.5 + fillW * 0.5, live.BaseY, 0.0);
                            SetTransformScale(tr, fillW / ITEMBOX_W, (live.BaseH - 4.0) / ITEMBOX_H);
                        }
                    }
                    if (live.TextBoxPtr != 0)
                        SetDynamicTextBoxText(live.TextBoxPtr, string.IsNullOrEmpty(w.OverlayText) ? $"{(int)(frac * 100)}%" : w.OverlayText);
                    break;
                }
                case "input_text":
                {
                    UpdateInputTextVisual(p, w, live);
                    break;
                }
                case "combo":
                {
                    int idx = p.IntState.TryGetValue(w.Id, out int curIdx) ? curIdx : w.SelectedIndex;
                    string itemTxt = (w.Items.Count > 0 && idx >= 0 && idx < w.Items.Count) ? w.Items[idx] : "";
                    string full = string.IsNullOrEmpty(w.Label) ? itemTxt : $"{w.Label}: {itemTxt}";
                    if (live.TextBoxPtr != 0) SetDynamicTextBoxText(live.TextBoxPtr, full);
                    break;
                }
                case "checkbox":
                {
                    bool chk = p.BoolState.TryGetValue(w.Id, out bool curB) ? curB : w.Checked;
                    string lbl = $"{(chk ? "[X] " : "[ ] ")}{w.Label}";
                    UpdateSwfButtonState(live.ButtonPtr, live.ButtonClipPtr, lbl, w.Enabled, chk);
                    break;
                }
                case "list":
                {
                    UpdateListVisual(p, w, live);
                    break;
                }
            }
        }
    }

    private static void AnimatePanelLiveEffects(SwfPanelModel p)
    {
        bool caretBlink = ((Environment.TickCount64 / 500) % 2) == 0;
        double pulse = 1.0 + 0.03 * Math.Sin(_animClockSec * 6.0);

        foreach (var kv in p.LiveWidgets)
        {
            var live = kv.Value;
            if (live.Type == "button" && live.Accent && live.Enabled && IsReadable(live.ButtonClipPtr, 0x98))
            {
                // Subtle golden pulse tint on highlighted buttons (e.g., "Accept Rematch")
                float boost = (float)(0.08 * (0.5 + 0.5 * Math.Sin(_animClockSec * 5.5)));
                SetDisplayObjectTint(live.ButtonClipPtr, 1.08f + boost, 0.96f + boost * 0.5f, 0.68f, 1.0f);
            }
            else if (live.Type == "input_text" &&
                     string.Equals(_focusedPanelId, p.Id, StringComparison.Ordinal) &&
                     string.Equals(_focusedWidgetId, live.Id, StringComparison.Ordinal))
            {
                string val = p.TextState.TryGetValue(live.Id, out string? v) ? v : "";
                string shown = live.Prefix + (caretBlink ? (val + "|") : (val + " "));
                if (live.TextBoxPtr != 0)
                    SetDynamicTextBoxText(live.TextBoxPtr, shown);
            }
        }
        _ = pulse;
    }

    private static double MaterializeWidget(SwfPanelModel p, SwfWidgetSpec w, double cx, double curY, double innerW)
    {
        switch (w.Type)
        {
            case "heading":
            {
                double h = 34.0;
                Color4f col = w.HasColor
                    ? new Color4f(w.ColR, w.ColG, w.ColB, w.ColA)
                    : (p.DarkTheme ? new Color4f(0.98f, 0.92f, 0.72f, 1.0f) : GetHeadlineTextColor(p.AccentKind));
                double scale = w.Label.Length > 30 ? 1.35 : 1.55;
                nint ent = SpawnLabelEntity(_overlayScene, w.Label, cx, curY + h * 0.5, scale, 38, col,
                    out nint ren, out _, out nint tb, darkBackdrop: p.DarkTheme);
                if (ent != 0) p.OwnedEntities.Add(ent);
                if (!string.IsNullOrEmpty(w.Id))
                    p.LiveWidgets[w.Id] = new SwfLiveWidget { Id = w.Id, Type = "heading", TextRenderer = ren, TextBoxPtr = tb };
                return curY + h + 4.0;
            }

            case "text":
            {
                SplitTwoLines(w.Label, 68, out string l1, out string l2);
                bool hasTwo = !string.IsNullOrEmpty(l2);
                double scale = w.Muted ? 0.94 : 1.02;
                Color4f col = w.HasColor
                    ? new Color4f(w.ColR, w.ColG, w.ColB, w.ColA)
                    : GetPanelTextColor(p.DarkTheme, w.Muted);

                nint ent1 = SpawnLabelEntity(_overlayScene, l1, cx, curY + 12.0, scale, 38, col, out nint ren1, out _, out nint tb1, darkBackdrop: p.DarkTheme);
                if (ent1 != 0) p.OwnedEntities.Add(ent1);

                nint ren2 = 0, tb2 = 0;
                nint ent2 = SpawnLabelEntity(_overlayScene, l2, cx, curY + 31.0, scale, 38, col, out ren2, out _, out tb2, darkBackdrop: p.DarkTheme);
                if (ent2 != 0) p.OwnedEntities.Add(ent2);

                if (!string.IsNullOrEmpty(w.Id))
                    p.LiveWidgets[w.Id] = new SwfLiveWidget
                    {
                        Id = w.Id,
                        Type = "text",
                        TextRenderer = ren1,
                        TextBoxPtr = tb1,
                        TextRenderer2 = ren2,
                        TextBoxPtr2 = tb2,
                    };
                return curY + (hasTwo ? 44.0 : 28.0);
            }

            case "separator":
            {
                nint sepEnt = SpawnClipEntity(_overlayScene, "InventoryGridBGBox",
                    cx, curY + 5.0, innerW / ITEMBOX_W, 2.5 / ITEMBOX_H, 34, 0.35, out nint sepRen, out _);
                if (sepEnt != 0)
                {
                    SetRendererTint(sepRen, 0.25f, 0.20f, 0.16f, 0.35f);
                    p.OwnedEntities.Add(sepEnt);
                }
                return curY + 12.0;
            }

            case "button":
            {
                double bw = w.Width > 0 ? Math.Clamp(w.Width, 72.0, innerW) : Math.Min(220.0, innerW);
                double bh = w.Height > 0 ? Math.Clamp(w.Height, 28.0, 56.0) : 38.0;
                string pid = p.Id, wid = w.Id;
                var live = SpawnSwfButton(p, wid, w.Label, cx, curY + bh * 0.5, bw, bh, w.Enabled, w.Accent, () =>
                {
                    DispatchPanelAction(pid, wid, BuildPanelPayloadJson(p));
                });
                if (!string.IsNullOrEmpty(wid) && live != null)
                    p.LiveWidgets[wid] = live;
                return curY + bh + 8.0;
            }

            case "row":
            {
                int count = w.Children.Count;
                if (count == 0) return curY;
                double spacing = w.Spacing > 0 ? w.Spacing : 10.0;
                double rowH = ComputeRowHeight(w);
                double totalW = 0.0;
                double[] widths = new double[count];
                for (int i = 0; i < count; i++)
                {
                    var cw = w.Children[i];
                    double cwW = cw.Width > 0 ? cw.Width : Math.Max(82.0, (innerW - spacing * (count - 1)) / count);
                    widths[i] = cwW;
                    totalW += cwW;
                }
                totalW += spacing * (count - 1);
                if (totalW > innerW && totalW > 1.0)
                {
                    double shrink = innerW / totalW;
                    for (int i = 0; i < count; i++) widths[i] *= shrink;
                    totalW = innerW;
                }

                double xCursor = cx - totalW * 0.5;
                for (int i = 0; i < count; i++)
                {
                    var cw = w.Children[i];
                    double itemCx = xCursor + widths[i] * 0.5;
                    double itemCy = curY + rowH * 0.5;
                    if (cw.Type == "button")
                    {
                        double bh = cw.Height > 0 ? Math.Clamp(cw.Height, 26.0, 56.0) : Math.Min(rowH, 42.0);
                        string pid = p.Id, wid = cw.Id;
                        var live = SpawnSwfButton(p, wid, cw.Label, itemCx, itemCy, widths[i], bh, cw.Enabled, cw.Accent, () =>
                        {
                            DispatchPanelAction(pid, wid, BuildPanelPayloadJson(p));
                        });
                        if (!string.IsNullOrEmpty(wid) && live != null)
                            p.LiveWidgets[wid] = live;
                    }
                    else if (cw.Type == "text" || cw.Type == "heading")
                    {
                        Color4f col = cw.HasColor
                            ? new Color4f(cw.ColR, cw.ColG, cw.ColB, cw.ColA)
                            : (cw.Muted ? new Color4f(0.36f, 0.31f, 0.27f, 1.0f) : new Color4f(0.14f, 0.11f, 0.09f, 1.0f));
                        nint ent = SpawnLabelEntity(_overlayScene, cw.Label, itemCx, itemCy, cw.Type == "heading" ? 1.35 : 1.05, 38, col,
                            out nint ren, out _, out nint tb);
                        if (ent != 0) p.OwnedEntities.Add(ent);
                        if (!string.IsNullOrEmpty(cw.Id))
                            p.LiveWidgets[cw.Id] = new SwfLiveWidget { Id = cw.Id, Type = cw.Type, TextRenderer = ren, TextBoxPtr = tb };
                    }
                    else if (cw.Type == "input_text")
                    {
                        double ih = cw.Height > 0 ? Math.Clamp(cw.Height, 26.0, 48.0) : Math.Min(rowH, 36.0);
                        MaterializeInputText(p, cw, itemCx, curY + (rowH - ih) * 0.5, widths[i], ih);
                    }
                    else if (cw.Type == "combo")
                    {
                        double ch = cw.Height > 0 ? Math.Clamp(cw.Height, 26.0, 48.0) : Math.Min(rowH, 36.0);
                        MaterializeCombo(p, cw, itemCx, curY + (rowH - ch) * 0.5, widths[i], ch);
                    }
                    else if (cw.Type == "checkbox")
                    {
                        bool chk = p.BoolState.TryGetValue(cw.Id, out bool curB) ? curB : cw.Checked;
                        double bh = cw.Height > 0 ? Math.Clamp(cw.Height, 26.0, 48.0) : Math.Min(rowH, 36.0);
                        string pid = p.Id, wid = cw.Id;
                        var live = SpawnSwfButton(p, wid, $"{(chk ? "[X] " : "[ ] ")}{cw.Label}", itemCx, itemCy, widths[i], bh, cw.Enabled, chk, () =>
                        {
                            bool next = !(p.BoolState.TryGetValue(wid, out bool b) && b);
                            p.BoolState[wid] = next;
                            p.Dirty = true;
                            DispatchPanelAction(pid, wid, BuildPanelPayloadJson(p));
                        });
                        if (!string.IsNullOrEmpty(wid) && live != null)
                        {
                            live.Type = "checkbox";
                            p.LiveWidgets[wid] = live;
                        }
                    }
                    else if (cw.Type == "list")
                    {
                        double lh = cw.Height > 0 ? Math.Clamp(cw.Height, 90.0, 280.0) : rowH;
                        MaterializeList(p, cw, itemCx, curY, widths[i], lh);
                    }
                    xCursor += widths[i] + spacing;
                }
                return curY + rowH + 10.0;
            }

            case "progress":
            {
                double pw = w.Width > 0 ? Math.Clamp(w.Width, 120.0, innerW) : innerW;
                double ph = w.Height > 0 ? Math.Clamp(w.Height, 18.0, 36.0) : 24.0;
                double py = curY + ph * 0.5;
                double frac = Math.Clamp(w.Fraction, 0.0, 1.0);

                nint trackEnt = SpawnClipEntity(_overlayScene, "InventoryGridBGBox",
                    cx, py, pw / ITEMBOX_W, ph / ITEMBOX_H, 34, 0.92, out nint trackRen, out _);
                if (trackEnt != 0) { SetRendererTint(trackRen, 0.22f, 0.19f, 0.16f, 0.92f); p.OwnedEntities.Add(trackEnt); }

                double fillW = Math.Max(2.0, (pw - 4.0) * frac);
                nint fillEnt = SpawnClipEntity(_overlayScene, "InventoryGridBGBox",
                    cx - (pw - 4.0) * 0.5 + fillW * 0.5, py, fillW / ITEMBOX_W, (ph - 4.0) / ITEMBOX_H,
                    35, 0.96, out nint fillRen, out _);
                if (fillEnt != 0)
                {
                    Color4f ac = p.AccentKind != ACCENT_NONE ? GetAccentColor(p.AccentKind) : new Color4f(0.82f, 0.62f, 0.18f, 1.0f);
                    SetRendererTint(fillRen, ac.R, ac.G, ac.B, 0.96f);
                    SetRendererVisible(fillRen, frac > 0.001);
                    p.OwnedEntities.Add(fillEnt);
                }

                string txt = string.IsNullOrEmpty(w.OverlayText) ? $"{(int)(frac * 100)}%" : w.OverlayText;
                nint txtEnt = SpawnLabelEntity(_overlayScene, txt, cx, py, 1.0, 38, new Color4f(0.98f, 0.96f, 0.90f, 1.0f),
                    out nint txtRen, out _, out nint tb);
                if (txtEnt != 0) p.OwnedEntities.Add(txtEnt);

                if (!string.IsNullOrEmpty(w.Id))
                    p.LiveWidgets[w.Id] = new SwfLiveWidget
                    {
                        Id = w.Id, Type = "progress", BgRenderer = trackRen, FillRenderer = fillRen,
                        TextRenderer = txtRen, TextBoxPtr = tb, BaseX = cx, BaseY = py, BaseW = pw, BaseH = ph,
                    };
                return curY + ph + 8.0;
            }

            case "input_text":
            {
                double iw = w.Width > 0 ? Math.Clamp(w.Width, 120.0, innerW) : innerW;
                double ih = 34.0;
                MaterializeInputText(p, w, cx, curY, iw, ih);
                return curY + ih + 8.0;
            }

            case "combo":
            {
                double cw = w.Width > 0 ? Math.Clamp(w.Width, 180.0, innerW) : innerW;
                double ch = 36.0;
                MaterializeCombo(p, w, cx, curY, cw, ch);
                return curY + ch + 8.0;
            }

            case "checkbox":
            {
                bool chk = p.BoolState.TryGetValue(w.Id, out bool curB) ? curB : w.Checked;
                double bw = w.Width > 0 ? Math.Clamp(w.Width, 120.0, innerW) : Math.Min(260.0, innerW);
                double bh = 34.0;
                string pid = p.Id, wid = w.Id;
                var live = SpawnSwfButton(p, wid, $"{(chk ? "[X] " : "[ ] ")}{w.Label}", cx, curY + bh * 0.5, bw, bh, w.Enabled, chk, () =>
                {
                    bool next = !(p.BoolState.TryGetValue(wid, out bool b) && b);
                    p.BoolState[wid] = next;
                    p.Dirty = true;
                    DispatchPanelAction(pid, wid, BuildPanelPayloadJson(p));
                });
                if (!string.IsNullOrEmpty(wid) && live != null)
                {
                    live.Type = "checkbox";
                    p.LiveWidgets[wid] = live;
                }
                return curY + bh + 8.0;
            }

            case "list":
            {
                double lw = w.Width > 0 ? Math.Clamp(w.Width, 160.0, innerW) : innerW;
                double lh = w.Height > 0 ? Math.Clamp(w.Height, 90.0, 280.0) : 160.0;
                MaterializeList(p, w, cx, curY, lw, lh);
                return curY + lh + 10.0;
            }

            default:
                return curY;
        }
    }

    private static void MaterializeInputText(SwfPanelModel p, SwfWidgetSpec w, double cx, double yTop, double wPx, double hPx)
    {
        double py = yTop + hPx * 0.5;
        nint bgEnt = SpawnClipEntity(_overlayScene, "InventoryGridBGBox", cx, py, wPx / ITEMBOX_W, hPx / ITEMBOX_H, 34, 0.96, out nint bgRen, out _);
        if (bgEnt != 0)
        {
            SetRendererTint(bgRen, 0.99f, 0.97f, 0.92f, 0.96f);
            p.OwnedEntities.Add(bgEnt);
        }

        string pid = p.Id, wid = w.Id;
        var clickLive = SpawnSwfButton(p, wid + "_focus", "", cx, py, wPx, hPx, w.Enabled, false, () =>
        {
            SetFocusedInput(pid, wid);
            p.Dirty = true;
        }, transparentClickHitbox: true);

        nint txtEnt = SpawnLabelEntity(_overlayScene, "", cx, py, 1.08, 38, new Color4f(0.10f, 0.08f, 0.07f, 1.0f),
            out nint txtRen, out _, out nint tb);
        if (txtEnt != 0) p.OwnedEntities.Add(txtEnt);

        var live = new SwfLiveWidget
        {
            Id = wid,
            Type = "input_text",
            BgRenderer = bgRen,
            TextRenderer = txtRen,
            TextBoxPtr = tb,
            ButtonPtr = clickLive?.ButtonPtr ?? 0,
            ButtonClipPtr = clickLive?.ButtonClipPtr ?? 0,
            BaseX = cx, BaseY = py, BaseW = wPx, BaseH = hPx,
        };
        if (!string.IsNullOrEmpty(wid))
            p.LiveWidgets[wid] = live;

        UpdateInputTextVisual(p, w, live);
    }

    private static void UpdateInputTextVisual(SwfPanelModel p, SwfWidgetSpec w, SwfLiveWidget live)
    {
        bool focused = string.Equals(_focusedPanelId, p.Id, StringComparison.Ordinal) &&
                       string.Equals(_focusedWidgetId, w.Id, StringComparison.Ordinal);
        string val = p.TextState.TryGetValue(w.Id, out string? v) ? v : "";
        string prefix = string.IsNullOrEmpty(w.Label) ? "" : (w.Label + ": ");
        live.Prefix = prefix;

        if (live.BgRenderer != 0)
        {
            if (p.DarkTheme)
            {
                if (focused) SetRendererTint(live.BgRenderer, 0.20f, 0.21f, 0.26f, 0.98f);
                else         SetRendererTint(live.BgRenderer, 0.14f, 0.14f, 0.18f, 0.95f);
            }
            else
            {
                if (focused) SetRendererTint(live.BgRenderer, 1.0f, 0.96f, 0.80f, 0.98f);
                else         SetRendererTint(live.BgRenderer, 0.98f, 0.95f, 0.88f, 0.94f);
            }
        }
        if (live.TextBoxPtr != 0)
        {
            if (string.IsNullOrEmpty(val) && !focused && !string.IsNullOrEmpty(w.Placeholder))
            {
                Color4f phCol = p.DarkTheme
                    ? new Color4f(0.64f, 0.65f, 0.70f, 1.0f)
                    : new Color4f(0.48f, 0.43f, 0.38f, 1.0f);
                SetDynamicTextBoxColor(live.TextBoxPtr, phCol, darkBackdrop: p.DarkTheme);
                SetDynamicTextBoxText(live.TextBoxPtr, prefix + w.Placeholder);
            }
            else
            {
                Color4f txtCol = p.DarkTheme
                    ? new Color4f(0.96f, 0.95f, 0.91f, 1.0f)
                    : new Color4f(0.10f, 0.08f, 0.07f, 1.0f);
                SetDynamicTextBoxColor(live.TextBoxPtr, txtCol, darkBackdrop: p.DarkTheme);
                SetDynamicTextBoxText(live.TextBoxPtr, prefix + val + (focused ? "|" : ""));
            }
        }
    }

    private static void MaterializeCombo(SwfPanelModel p, SwfWidgetSpec w, double cx, double yTop, double wPx, double hPx)
    {
        double py = yTop + hPx * 0.5;
        double arrowW = 42.0;
        double midW = Math.Max(80.0, wPx - arrowW * 2.0 - 12.0);
        string pid = p.Id, wid = w.Id;

        nint bgEnt = SpawnClipEntity(_overlayScene, "InventoryGridBGBox", cx, py, midW / ITEMBOX_W, hPx / ITEMBOX_H, 34, 0.92, out nint bgRen, out _);
        if (bgEnt != 0)
        {
            if (p.DarkTheme) SetRendererTint(bgRen, 0.14f, 0.14f, 0.18f, 0.95f);
            else             SetRendererTint(bgRen, 0.88f, 0.83f, 0.74f, 0.92f);
            p.OwnedEntities.Add(bgEnt);
        }

        SpawnSwfButton(p, wid + "_prev", "<", cx - midW * 0.5 - arrowW * 0.5 - 4.0, py, arrowW, hPx, w.Enabled, false, () =>
        {
            var curSpec = FindWidgetRecursive(p.Widgets, wid) ?? w;
            if (curSpec.Items.Count == 0) return;
            int cur = p.IntState.TryGetValue(wid, out int ci) ? ci : curSpec.SelectedIndex;
            int next = (cur - 1 + curSpec.Items.Count) % curSpec.Items.Count;
            p.IntState[wid] = next;
            p.Dirty = true;
            DispatchPanelAction(pid, wid, BuildPanelPayloadJson(p));
        });

        SpawnSwfButton(p, wid + "_next", ">", cx + midW * 0.5 + arrowW * 0.5 + 4.0, py, arrowW, hPx, w.Enabled, false, () =>
        {
            var curSpec = FindWidgetRecursive(p.Widgets, wid) ?? w;
            if (curSpec.Items.Count == 0) return;
            int cur = p.IntState.TryGetValue(wid, out int ci) ? ci : curSpec.SelectedIndex;
            int next = (cur + 1) % curSpec.Items.Count;
            p.IntState[wid] = next;
            p.Dirty = true;
            DispatchPanelAction(pid, wid, BuildPanelPayloadJson(p));
        });

        int idx = p.IntState.TryGetValue(wid, out int sel) ? sel : w.SelectedIndex;
        string itemTxt = (w.Items.Count > 0 && idx >= 0 && idx < w.Items.Count) ? w.Items[idx] : "";
        string full = string.IsNullOrEmpty(w.Label) ? itemTxt : $"{w.Label}: {itemTxt}";
        nint txtEnt = SpawnLabelEntity(_overlayScene, full, cx, py, 0.98, 38, GetPanelTextColor(p.DarkTheme, false),
            out nint txtRen, out _, out nint tb, darkBackdrop: p.DarkTheme);
        if (txtEnt != 0) p.OwnedEntities.Add(txtEnt);

        if (!string.IsNullOrEmpty(wid))
            p.LiveWidgets[wid] = new SwfLiveWidget { Id = wid, Type = "combo", BgRenderer = bgRen, TextRenderer = txtRen, TextBoxPtr = tb };
    }

    private static void MaterializeList(SwfPanelModel p, SwfWidgetSpec w, double cx, double yTop, double wPx, double hPx)
    {
        double py = yTop + hPx * 0.5;
        nint bgEnt = SpawnClipEntity(_overlayScene, "InventoryGridBGBox", cx, py, wPx / ITEMBOX_W, hPx / ITEMBOX_H, 34, 0.90, out nint bgRen, out _);
        if (bgEnt != 0)
        {
            if (p.DarkTheme) SetRendererTint(bgRen, 0.12f, 0.12f, 0.15f, 0.94f);
            else             SetRendererTint(bgRen, 0.87f, 0.82f, 0.73f, 0.90f);
            p.OwnedEntities.Add(bgEnt);
        }

        double rowTop = yTop + 6.0;
        nint hdrTb = 0;
        if (!string.IsNullOrEmpty(w.Label))
        {
            nint hdr = SpawnLabelEntity(_overlayScene, w.Label, cx, rowTop + 10.0, 0.98, 38, GetPanelTextColor(p.DarkTheme, false), out _, out _, out hdrTb, darkBackdrop: p.DarkTheme);
            if (hdr != 0) p.OwnedEntities.Add(hdr);
            rowTop += 22.0;
        }

        double footerH = 28.0;
        double availH = Math.Max(48.0, (yTop + hPx - footerH) - rowTop);
        int rowsPerPage = Math.Clamp((int)(availH / 24.0), 2, 8);
        double rowH = availH / rowsPerPage;

        var live = new SwfLiveWidget { Id = w.Id, Type = "list", BgRenderer = bgRen, TextBoxPtr = hdrTb };
        string pid = p.Id, wid = w.Id;

        for (int r = 0; r < rowsPerPage; r++)
        {
            int slot = r;
            double rCy = rowTop + (r + 0.5) * rowH;
            nint rBgEnt = SpawnClipEntity(_overlayScene, "InventoryGridBGBox",
                cx, rCy, (wPx - 12.0) / ITEMBOX_W, (rowH - 2.0) / ITEMBOX_H, 35, 0.85, out nint rBgRen, out _);
            if (rBgEnt != 0) p.OwnedEntities.Add(rBgEnt);

            SpawnSwfButton(p, $"{wid}_row_{slot}", "", cx, rCy, wPx - 12.0, rowH - 2.0, true, false, () =>
            {
                var curSpec = FindWidgetRecursive(p.Widgets, wid) ?? w;
                int page = p.ListPage.TryGetValue(wid, out int pg) ? pg : 0;
                int itemIdx = page * rowsPerPage + slot;
                if (itemIdx >= 0 && itemIdx < curSpec.Items.Count)
                {
                    p.IntState[wid] = itemIdx;
                    p.Dirty = true;
                    DispatchPanelAction(pid, wid, BuildPanelPayloadJson(p));
                }
            }, transparentClickHitbox: true);

            nint rTxtEnt = SpawnLabelEntity(_overlayScene, "", cx, rCy, 0.90, 38, GetPanelTextColor(p.DarkTheme, false),
                out _, out _, out nint rTb, darkBackdrop: p.DarkTheme);
            if (rTxtEnt != 0) p.OwnedEntities.Add(rTxtEnt);

            live.RowBgRenderers.Add(rBgRen);
            live.RowTextBoxes.Add(rTb);
        }

        // Prev / Next paging buttons
        double footY = yTop + hPx - footerH * 0.5;
        SpawnSwfButton(p, wid + "_pgprev", "Prev", cx - wPx * 0.25, footY, Math.Min(86.0, wPx * 0.4), 24.0, true, false, () =>
        {
            int page = p.ListPage.TryGetValue(wid, out int pg) ? pg : 0;
            if (page > 0) { p.ListPage[wid] = page - 1; p.Dirty = true; }
        });
        SpawnSwfButton(p, wid + "_pgnext", "Next", cx + wPx * 0.25, footY, Math.Min(86.0, wPx * 0.4), 24.0, true, false, () =>
        {
            var curSpec = FindWidgetRecursive(p.Widgets, wid) ?? w;
            int page = p.ListPage.TryGetValue(wid, out int pg) ? pg : 0;
            int maxPage = Math.Max(0, (curSpec.Items.Count - 1) / rowsPerPage);
            if (page < maxPage) { p.ListPage[wid] = page + 1; p.Dirty = true; }
        });

        if (!string.IsNullOrEmpty(wid))
            p.LiveWidgets[wid] = live;

        UpdateListVisual(p, w, live);
    }

    private static void UpdateListVisual(SwfPanelModel p, SwfWidgetSpec w, SwfLiveWidget live)
    {
        if (live.TextBoxPtr != 0 && !string.IsNullOrEmpty(w.Label))
            SetDynamicTextBoxText(live.TextBoxPtr, w.Label);

        int rowsPerPage = live.RowTextBoxes.Count;
        if (rowsPerPage <= 0) return;
        int maxPage = Math.Max(0, (w.Items.Count - 1) / rowsPerPage);
        int page = p.ListPage.TryGetValue(w.Id, out int pg) ? Math.Clamp(pg, 0, maxPage) : 0;
        p.ListPage[w.Id] = page;
        int selected = p.IntState.TryGetValue(w.Id, out int sel) ? sel : w.SelectedIndex;

        for (int r = 0; r < rowsPerPage; r++)
        {
            int idx = page * rowsPerPage + r;
            bool hasItem = idx >= 0 && idx < w.Items.Count;
            bool isSel = hasItem && idx == selected;

            if (r < live.RowBgRenderers.Count && live.RowBgRenderers[r] != 0)
            {
                SetRendererVisible(live.RowBgRenderers[r], hasItem);
                if (p.DarkTheme)
                {
                    if (isSel) SetRendererTint(live.RowBgRenderers[r], 0.30f, 0.28f, 0.16f, 0.95f);
                    else       SetRendererTint(live.RowBgRenderers[r], 0.16f, 0.16f, 0.20f, 0.82f);
                }
                else
                {
                    if (isSel) SetRendererTint(live.RowBgRenderers[r], 0.90f, 0.74f, 0.30f, 0.95f);
                    else       SetRendererTint(live.RowBgRenderers[r], 0.95f, 0.91f, 0.84f, 0.75f);
                }
            }
            if (live.RowTextBoxes[r] != 0)
            {
                string label = hasItem ? TruncateText(w.Items[idx], 44) : "";
                SetDynamicTextBoxColor(live.RowTextBoxes[r], GetPanelTextColor(p.DarkTheme, false), darkBackdrop: p.DarkTheme);
                SetDynamicTextBoxText(live.RowTextBoxes[r], label);
            }
        }
    }

    private static SwfLiveWidget? SpawnSwfButton(
        SwfPanelModel p,
        string widgetId,
        string label,
        double cx,
        double cy,
        double bw,
        double bh,
        bool enabled,
        bool accent,
        Action onClick,
        bool transparentClickHitbox = false)
    {
        if (_overlayScene == 0 || _btnTemplateMcData == 0 || _btnHostContainer == 0)
            return null;

        byte* fakeDef = stackalloc byte[0x140];
        NativeMemory.Clear(fakeDef, 0x140);
        *(nint*)(fakeDef + DEFSPRITE_MCDATA) = _btnTemplateMcData;

        nint clip = ((delegate* unmanaged[Cdecl]<nint, nint>)
            GameResolver.DefineSpriteCreateDisplayObject)((nint)fakeDef);
        if (!IsReadable(clip, 0xF0)) return null;

        int btnId;
        lock (_sync)
        {
            btnId = _nextButtonId++;
            _buttons[btnId] = new SwfButtonBinding { Id = btnId, OnClick = onClick };
        }

        float sx = (float)(bw / PAUSEBTN_W);
        float sy = (float)(bh / PAUSEBTN_H);
        *(byte*)(clip + DO_FLAGS) |= 0x20;
        *(nint*)(clip + DO_NAME_PTR) = InGameMenu.GetOrAllocPermanentAsciiPtr($"mtm_swf_btn_{btnId}");
        SetDisplayObjectMatrix(clip, sx, sy, (float)cx, (float)cy);
        if (transparentClickHitbox)
            SetDisplayObjectTint(clip, 1f, 1f, 1f, 0.01f);

        ((delegate* unmanaged[Cdecl]<nint, nint, byte, void>)
            GameResolver.DisplayObjectContainerAddChild)(_btnHostContainer, clip, 1);

        nint ent = ((delegate* unmanaged[Cdecl]<nint, nint>)GameResolver.SceneCreateEntity)(_overlayScene);
        if (!IsReadable(ent, 0x30)) return null;

        nint clipArg = clip;
        nint nullCb = 0;
        nint btn = ((delegate* unmanaged[Cdecl]<nint, nint, nint*, nint*, nint>)
            GameResolver.SceneCreateButtonBare)(_overlayScene, ent, &clipArg, &nullCb);
        if (!IsReadable(btn, BTN_STRUCT_SIZE)) return null;

        *(ulong*)(btn + BTN_USERDATA) = InGameMenu.TAG_SWF_UI_BASE | (uint)btnId;
        *(byte*)(btn + BTN_USE_HAND_CURSOR) = 1;
        *(double*)(btn + BTN_HOVER_SCALE) = transparentClickHitbox ? 1.0 : 1.05;
        *(byte*)(btn + BTN_CACHED_ORIG_MATRIX) = 0;
        *(int*)(btn + BTN_PREV_STATE) = 6;
        *(int*)(btn + BTN_PREV_PLAYED_STATE) = 6;

        ReadOnlySpan<byte> sfx = "Button_PauseMenu_Resume"u8;
        fixed (byte* pSfx = sfx)
        {
            ((delegate* unmanaged[Cdecl]<nint, byte*, nuint, nint>)
                GameResolver.StdStringAssign)(btn + BTN_SOUND_PREFIX, pSfx, (nuint)sfx.Length);
        }

        UpdateSwfButtonState(btn, clip, transparentClickHitbox ? "" : label, enabled, accent && !transparentClickHitbox, transparentClickHitbox);

        p.OwnedEntities.Add(ent);
        p.OwnedButtonClips.Add(clip);
        p.OwnedButtonIds.Add(btnId);

        return new SwfLiveWidget
        {
            Id = widgetId,
            Type = "button",
            ButtonPtr = btn,
            ButtonClipPtr = clip,
            BaseX = cx, BaseY = cy, BaseW = bw, BaseH = bh,
            Enabled = enabled,
            Accent = accent,
            TransparentHitbox = transparentClickHitbox,
        };
    }

    private static void UpdateSwfButtonState(nint btn, nint clip, string label, bool enabled, bool accent, bool transparentHitbox = false)
    {
        if (!IsReadable(btn, BTN_STRUCT_SIZE)) return;

        fixed (char* pw = label ?? "")
        {
            ((delegate* unmanaged[Cdecl]<nint, char*, nuint, nint>)
                GameResolver.StdWStringAssign)(btn + BTN_LABEL_W, pw, (nuint)(label?.Length ?? 0));
        }
        ((delegate* unmanaged[Cdecl]<nint, void>)GameResolver.ButtonFixLabel)(btn);

        *(byte*)(btn + BTN_SEMI_DISABLED) = (byte)(enabled ? 0 : 1);
        if (enabled)
        {
            if (*(int*)(btn + BTN_STATE) == 4)
            {
                if (GameResolver.ButtonEnable != 0)
                    ((delegate* unmanaged[Cdecl]<nint, byte, void>)GameResolver.ButtonEnable)(btn, 0);
                else
                    *(int*)(btn + BTN_STATE) = 0;
            }
        }
        else
        {
            *(int*)(btn + BTN_STATE) = 4;
        }

        if (IsReadable(clip, 0x98))
        {
            if (transparentHitbox)
                SetDisplayObjectTint(clip, 1.0f, 1.0f, 1.0f, 0.005f);
            else if (!enabled)
                SetDisplayObjectTint(clip, 0.65f, 0.65f, 0.65f, 0.72f);
            else if (accent)
                SetDisplayObjectTint(clip, 1.12f, 0.96f, 0.62f, 1.0f);
            else
                SetDisplayObjectTint(clip, 1.0f, 1.0f, 1.0f, 1.0f);
        }
    }

    // ── Native SWF Click-Through Stacked Toasts ──────────────────────

    private static void SyncToastsOnMainThread(long nowMs)
    {
        SwfToastModel[] snap;
        lock (_sync) snap = _toasts.ToArray();
        if (snap.Length == 0 || !IsOverlaySceneAlive()) return;

        double yBase = VIRTUAL_HEIGHT - 48.0;
        const double textScale = 0.92;
        for (int i = snap.Length - 1; i >= 0; i--)
        {
            var t = snap[i];
            long elapsed = Math.Max(0, nowMs - t.CreatedMs);
            long remain = Math.Max(0, t.DurationMs - elapsed);
            double alpha = 1.0;
            if (elapsed < 140) alpha = elapsed / 140.0;
            else if (remain < 300) alpha = remain / 300.0;
            alpha = Math.Clamp(alpha, 0.05, 1.0);

            string shownText = TruncateText(t.Text, 84);
            double tw = Math.Clamp(shownText.Length * 7.2 + 68.0, 260.0, 620.0);
            double th = 42.0;
            double cx = VIRTUAL_WIDTH * 0.5;

            if (t.BgEntity == 0)
            {
                // Dark charcoal pill with crisp ink border + off-white text (A=1.0 so DynamicTextBoxSetColor
                // gives a sharp 1px black outline with zero white-bloom ghosting; fade exclusively via Renderer alpha).
                t.BorderEntity = SpawnClipEntity(_overlayScene, "InventoryGridBGBox",
                    cx, yBase, (tw + 6.0) / ITEMBOX_W, (th + 6.0) / ITEMBOX_H, 41, 0.96 * alpha, out t.BorderRenderer, out _);
                t.BgEntity = SpawnClipEntity(_overlayScene, "InventoryGridBGBox",
                    cx, yBase, tw / ITEMBOX_W, th / ITEMBOX_H, 42, 0.95 * alpha, out t.BgRenderer, out _);
                t.StripeEntity = SpawnClipEntity(_overlayScene, "InventoryGridBGBox",
                    cx - tw * 0.5 + 5.0, yBase, 8.0 / ITEMBOX_W, (th - 4.0) / ITEMBOX_H, 43, alpha, out t.StripeRenderer, out _);
                t.TextEntity = SpawnLabelEntity(_overlayScene, shownText, cx + 6.0, yBase, textScale, 44,
                    new Color4f(0.96f, 0.95f, 0.91f, 1.0f), out t.TextRenderer, out _, out t.TextBox, darkBackdrop: true);
            }

            Color4f stripeCol = t.Kind switch
            {
                TOAST_ERROR   => new Color4f(0.90f, 0.28f, 0.30f, (float)alpha),
                TOAST_SUCCESS => new Color4f(0.28f, 0.78f, 0.42f, (float)alpha),
                TOAST_ACCENT  => new Color4f(0.94f, 0.74f, 0.24f, (float)alpha),
                _             => new Color4f(0.38f, 0.64f, 0.94f, (float)alpha),
            };

            if (t.BorderRenderer != 0)
            {
                SetRendererAlpha(t.BorderRenderer, 0.96 * alpha);
                SetRendererTint(t.BorderRenderer, 0.02f, 0.02f, 0.03f, (float)(0.96 * alpha));
                if (IsReadable(t.BorderRenderer, REN_TRANSFORM + 8))
                    SetTransformPos(*(nint*)(t.BorderRenderer + REN_TRANSFORM), cx, yBase, 0.0);
            }
            if (t.BgRenderer != 0)
            {
                SetRendererAlpha(t.BgRenderer, 0.95 * alpha);
                SetRendererTint(t.BgRenderer, 0.08f, 0.08f, 0.10f, (float)(0.95 * alpha));
                if (IsReadable(t.BgRenderer, REN_TRANSFORM + 8))
                    SetTransformPos(*(nint*)(t.BgRenderer + REN_TRANSFORM), cx, yBase, 0.0);
            }
            if (t.StripeRenderer != 0)
            {
                SetRendererAlpha(t.StripeRenderer, alpha);
                SetRendererTint(t.StripeRenderer, stripeCol.R, stripeCol.G, stripeCol.B, (float)alpha);
                if (IsReadable(t.StripeRenderer, REN_TRANSFORM + 8))
                    SetTransformPos(*(nint*)(t.StripeRenderer + REN_TRANSFORM), cx - tw * 0.5 + 5.0, yBase, 0.0);
            }
            if (t.TextRenderer != 0)
            {
                SetRendererAlpha(t.TextRenderer, alpha);
                if (IsReadable(t.TextRenderer, REN_TRANSFORM + 8))
                    SetTransformPos(*(nint*)(t.TextRenderer + REN_TRANSFORM),
                        cx + 6.0 - NAMETAG_CENTER_DX * textScale,
                        yBase + NAMETAG_CENTER_DY * textScale, 0.0);
            }

            yBase -= (th + 10.0);
        }
    }

    private static void DestroyToastEntitiesOnMainThread(SwfToastModel t)
    {
        if (IsOverlaySceneAlive())
        {
            DestroyEntityComponents(t.BorderEntity);
            DestroyEntityComponents(t.BgEntity);
            DestroyEntityComponents(t.StripeEntity);
            DestroyEntityComponents(t.TextEntity);
        }
        t.BorderEntity = t.BorderRenderer = 0;
        t.BgEntity = t.BgRenderer = t.StripeEntity = t.StripeRenderer = t.TextEntity = t.TextRenderer = t.TextBox = 0;
    }

    // ── Focus-Gated SWF Text Input Processing ────────────────────────

    private static void SetFocusedInput(string panelId, string widgetId)
    {
        lock (_sync)
        {
            _focusedPanelId = panelId;
            _focusedWidgetId = widgetId;
            _focusedSelectAll = false;
        }
        SetTextCaptureActive(true);
    }

    private static void ClearFocusedInputLocked()
    {
        _focusedPanelId = null;
        _focusedWidgetId = null;
        _focusedSelectAll = false;
        SetTextCaptureActive(false);
    }

    private static void SetTextCaptureActive(bool active)
    {
        try
        {
            nint cb = active ? (nint)(delegate* unmanaged[Cdecl]<int, byte*, nint, void>)&OnSwfTextInput : 0;
            MTM_SwfSetTextCapture(active ? 1 : 0, cb, 0);
        }
        catch { }
    }

    private static void ProcessPendingTextInputEvents()
    {
        while (true)
        {
            (int kind, string text) evt;
            string? pid, wid;
            lock (_sync)
            {
                if (_pendingTextEvents.Count == 0) break;
                evt = _pendingTextEvents.Dequeue();
                pid = _focusedPanelId;
                wid = _focusedWidgetId;
            }
            if (string.IsNullOrEmpty(pid) || string.IsNullOrEmpty(wid)) continue;

            SwfPanelModel? p;
            SwfWidgetSpec? w = null;
            lock (_sync)
            {
                p = FindPanelLocked(pid);
                if (p != null) w = FindWidgetRecursive(p.Widgets, wid);
            }
            if (p == null || w == null) continue;

            string cur = p.TextState.TryGetValue(wid, out string? v) ? v : "";
            int maxLen = Math.Clamp(w.MaxLen > 0 ? w.MaxLen : 192, 1, 512);
            bool changed = false;
            bool submit = false;

            switch (evt.kind)
            {
                case TEXT_EVT_CHAR:
                case TEXT_EVT_PASTE:
                {
                    string clean = evt.text.Replace("\r", "").Replace("\n", "");
                    if (_focusedSelectAll) { cur = ""; _focusedSelectAll = false; }
                    if (!string.IsNullOrEmpty(clean) && cur.Length < maxLen)
                    {
                        int take = Math.Min(clean.Length, maxLen - cur.Length);
                        cur += clean.Substring(0, take);
                        changed = true;
                    }
                    break;
                }
                case TEXT_EVT_BACKSPACE:
                {
                    if (_focusedSelectAll) { cur = ""; _focusedSelectAll = false; changed = true; }
                    else if (cur.Length > 0) { cur = cur.Substring(0, cur.Length - 1); changed = true; }
                    break;
                }
                case TEXT_EVT_DELETE:
                {
                    if (_focusedSelectAll) { cur = ""; _focusedSelectAll = false; changed = true; }
                    break;
                }
                case TEXT_EVT_SELECT_ALL:
                {
                    _focusedSelectAll = true;
                    break;
                }
                case TEXT_EVT_COPY:
                {
                    if (!string.IsNullOrEmpty(cur))
                        MTM_SwfLobbyCommand("copy_clipboard", cur, null, 0);
                    break;
                }
                case TEXT_EVT_SUBMIT:
                {
                    submit = true;
                    lock (_sync) ClearFocusedInputLocked();
                    p.Dirty = true;
                    break;
                }
                case TEXT_EVT_ESCAPE:
                case TEXT_EVT_BLUR:
                {
                    lock (_sync) ClearFocusedInputLocked();
                    p.Dirty = true;
                    break;
                }
            }

            if (changed)
            {
                p.TextState[wid] = cur;
                p.Dirty = true;
            }
            if (changed || submit)
            {
                DispatchPanelAction(p.Id, wid, BuildPanelPayloadJson(p, submit ? wid : null));
            }
        }
    }

    // ── Native YesNoPrompt Patcher ───────────────────────────────────

    private static bool PatchYesNoPromptScene(
        nint ynpScene,
        string promptText,
        string? yesLabel,
        string? noLabel,
        Action<bool>? onResult)
    {
        // Walk entities on the YesNoPrompt scene to find the ConfirmationBox Renderer and its two Buttons
        if (!IsReadable(ynpScene, SCENE_COMP_LISTS + 8)) return false;
        nint compLists = *(nint*)(ynpScene + SCENE_COMP_LISTS);
        if (compLists == 0) return false;

        // Entity vector on Scene (+0x08: PodBuffer<8> -> cap@+0x08, count@+0x0C, data@+0x10)
        int entCount = *(int*)(ynpScene + 0x0C);
        nint entData = *(nint*)(ynpScene + 0x10);
        if (entCount <= 0 || entCount > 256 || !IsReadable(entData, entCount * 8)) return false;

        bool patchedText = false;
        nint confirmClip = 0;
        nint yesBtn = 0, noBtn = 0;
        for (int i = 0; i < entCount; i++)
        {
            nint ent = *(nint*)(entData + i * 8);
            if (!IsReadable(ent, 0x30)) continue;
            int cc = *(int*)(ent + 0x24);
            nint cd = *(nint*)(ent + 0x28);
            if (cc <= 0 || cc > 32 || !IsReadable(cd, cc * 8)) continue;

            for (int c = 0; c < cc; c++)
            {
                nint comp = *(nint*)(cd + c * 8);
                if (!IsReadable(comp, 0xD0)) continue;

                // Identify the ConfirmationBox Renderer safely via its stored clipName at +0xA8
                // (never invoke RendererFindChild on Transform/Camera/RenderCore/Button components!)
                if (!patchedText &&
                    string.Equals(GameData.ReadGString(comp + REN_CLIP_NAME), "ConfirmationBox", StringComparison.OrdinalIgnoreCase))
                {
                    if (IsReadable(comp, REN_GRAPHICS + 8))
                        confirmClip = *(nint*)(comp + REN_GRAPHICS);
                    nint promptTb = FindRendererChild(comp, "prompt");
                    if (IsReadable(promptTb, 0xF0))
                    {
                        SetDynamicTextBoxText(promptTb, promptText);
                        patchedText = true;
                    }
                    continue;
                }

                // Check if this component is a Button whose clip is named "yes" or "no"
                if (IsReadable(comp, BTN_STRUCT_SIZE))
                {
                    nint clip = *(nint*)(comp + BTN_CLIP);
                    if (IsReadable(clip, 0x60) && IsReadable(*(nint*)clip, 0x20))
                    {
                        nint namePtr = *(nint*)(clip + DO_NAME_PTR);
                        if (IsReadable(namePtr, 2))
                        {
                            string? nm = Marshal.PtrToStringAnsi(namePtr);
                            if (string.Equals(nm, "yes", StringComparison.OrdinalIgnoreCase)) yesBtn = comp;
                            else if (string.Equals(nm, "no", StringComparison.OrdinalIgnoreCase)) noBtn = comp;
                        }
                    }
                }
            }
        }

        if (!patchedText && yesBtn == 0 && noBtn == 0)
            return false;

        if (yesBtn != 0 && !string.IsNullOrWhiteSpace(yesLabel))
            SetButtonText(yesBtn, yesLabel!);
        if (noBtn != 0 && !string.IsNullOrWhiteSpace(noLabel))
            SetButtonText(noBtn, noLabel!);

        // Always tag yes/no with TAG_SWF_PASSTHROUGH so ButtonClickDetour preserves YesNoPrompt's
        // native onclick (YesNoPrompt::Close -> plays close anim, unpauses paused_scenes via
        // Scene+0x4D8=0, pops VirtualMouse cursor stack, and marks YesNoPrompt deleted).
        if (yesBtn != 0 || noBtn != 0)
        {
            var st = new ActiveConfirmState
            {
                Scene = ynpScene,
                ConfirmClip = confirmClip,
                OnResult = onResult,
            };

            void HandleChoice(bool confirmed, nint btnPtr, bool forced)
            {
                // YesNoPrompt::Close calls MenuPanel::destroy_all_buttons() -> Component::Destroy()
                // setting COMP_DELETED (+0x0F) = 1 on both yes/no buttons when the click is accepted.
                bool nativeClosed = IsReadable(btnPtr, BTN_STRUCT_SIZE) &&
                    ((*(byte*)(btnPtr + COMP_DELETED) != 0) ||
                     (*(int*)(btnPtr + BTN_STATE) == BTN_STATE_DISABLED) ||
                     (*(byte*)(btnPtr + BTN_SEMI_DISABLED) != 0));
                nint nativeImpl = IsReadable(btnPtr, BTN_STRUCT_SIZE)
                    ? *(nint*)(btnPtr + BTN_ONCLICK_IMPL) : 0;

                if (nativeClosed)
                {
                    // Native YesNoPrompt::Close accepted the click and is playing the ~10-frame
                    // close animation; TickActiveConfirms() fires OnResult once lower scenes resume.
                    st.HasChoice = true;
                    st.ChosenResult = confirmed;
                    st.PendingForceRetryBtn = 0;
                    st.ForceRetryFramesLeft = 0;
                }
                else if (nativeImpl != 0)
                {
                    // ConfirmationBox intro tween was still playing (YesNoPrompt::Close ignored click
                    // while (mc->flags2 & 2) != 0). For automated force clicks, retry automatically on
                    // the first idle frame so native YesNoPrompt::Close runs cleanly.
                    if (forced)
                    {
                        st.HasChoice = true;
                        st.ChosenResult = confirmed;
                        st.PendingForceRetryBtn = btnPtr;
                        st.ForceRetryFramesLeft = 45;
                    }
                }
                else
                {
                    // Defensive fallback only if native onclick was somehow absent.
                    ResumeYesNoPromptPausedScenes(ResolveDirector(), ynpScene);
                    MarkSceneDestroying(ynpScene);
                    st.HasChoice = true;
                    st.ChosenResult = confirmed;
                }
            }

            if (yesBtn != 0)
            {
                int id;
                lock (_sync)
                {
                    id = _nextButtonId++;
                    st.YesBtnId = id;
                    _buttons[id] = new SwfButtonBinding
                    {
                        Id = id,
                        OnPassThroughClick = (btn, forced) => HandleChoice(true, btn, forced),
                    };
                }
                *(ulong*)(yesBtn + BTN_USERDATA) = InGameMenu.TAG_SWF_PASSTHROUGH | (uint)id;
            }
            if (noBtn != 0)
            {
                int id;
                lock (_sync)
                {
                    id = _nextButtonId++;
                    st.NoBtnId = id;
                    _buttons[id] = new SwfButtonBinding
                    {
                        Id = id,
                        OnPassThroughClick = (btn, forced) => HandleChoice(false, btn, forced),
                    };
                }
                *(ulong*)(noBtn + BTN_USERDATA) = InGameMenu.TAG_SWF_PASSTHROUGH | (uint)id;
            }

            _activeConfirms.Add(st);
        }
        return true;
    }

    private static void TickActiveConfirms()
    {
        if (_activeConfirms.Count == 0) return;
        nint dir = ResolveDirector();

        for (int i = _activeConfirms.Count - 1; i >= 0; i--)
        {
            var st = _activeConfirms[i];
            bool alive = dir != 0 && SceneIsAliveInDirector(dir, st.Scene);
            if (!alive)
            {
                _activeConfirms.RemoveAt(i);
                lock (_sync)
                {
                    if (st.YesBtnId != 0) _buttons.Remove(st.YesBtnId);
                    if (st.NoBtnId != 0) _buttons.Remove(st.NoBtnId);
                }
                // Fires confirmed result (or false if dismissed via Escape) after native unpause completes
                st.FireOnce(st.HasChoice && st.ChosenResult);
                continue;
            }

            if (st.PendingForceRetryBtn != 0)
            {
                bool introDone = st.ConfirmClip == 0 ||
                    !IsReadable(st.ConfirmClip, 0x10) ||
                    ((*(byte*)(st.ConfirmClip + DO_FLAGS2) & 2) == 0);
                if (introDone)
                {
                    nint retryBtn = st.PendingForceRetryBtn;
                    st.PendingForceRetryBtn = 0;
                    st.ForceRetryFramesLeft = 0;
                    if (GameResolver.ButtonClick != 0 && IsReadable(retryBtn, BTN_STRUCT_SIZE))
                    {
                        ((delegate* unmanaged[Cdecl]<nint, byte, void>)GameResolver.ButtonClick)(retryBtn, 1);
                    }
                }
                else if (--st.ForceRetryFramesLeft <= 0)
                {
                    st.PendingForceRetryBtn = 0;
                    ResumeYesNoPromptPausedScenes(dir, st.Scene);
                    MarkSceneDestroying(st.Scene);
                }
            }
        }
    }

    private static void ResumeYesNoPromptPausedScenes(nint dir, nint ynpScene)
    {
        if (dir == 0 || !IsReadable(dir, 0x10) || !IsReadable(ynpScene, 0x20)) return;
        nint sBegin = *(nint*)(dir + DIR_SCENES_BEGIN);
        nint sEnd = *(nint*)(dir + DIR_SCENES_END);
        long sCount = (sBegin != 0 && sEnd > sBegin) ? (sEnd - sBegin) / 8 : 0;
        if (sCount <= 0 || sCount > 128 || !IsReadable(sBegin, (int)(sCount * 8))) return;

        int entCount = *(int*)(ynpScene + 0x0C);
        nint entData = *(nint*)(ynpScene + 0x10);
        if (entCount <= 0 || entCount > 256 || !IsReadable(entData, entCount * 8)) return;

        for (int i = 0; i < entCount; i++)
        {
            nint ent = *(nint*)(entData + i * 8);
            if (!IsReadable(ent, 0x30)) continue;
            int cc = *(int*)(ent + 0x24);
            nint cd = *(nint*)(ent + 0x28);
            if (cc <= 0 || cc > 32 || !IsReadable(cd, cc * 8)) continue;

            for (int c = 0; c < cc; c++)
            {
                nint comp = *(nint*)(cd + c * 8);
                if (!IsReadable(comp, 0x120)) continue;
                int pCnt = *(int*)(comp + YNP_PAUSED_SCENES_CNT);
                nint pData = *(nint*)(comp + YNP_PAUSED_SCENES_DATA);
                if (pCnt <= 0 || pCnt > 64 || !IsReadable(pData, pCnt * 8)) continue;

                // Validate that every entry in the PodBuffer is a live Scene* in Director::scenes
                bool allLiveScenes = true;
                for (int k = 0; k < pCnt; k++)
                {
                    nint cand = *(nint*)(pData + k * 8);
                    bool found = false;
                    for (int s = 0; s < sCount; s++)
                    {
                        if (*(nint*)(sBegin + s * 8) == cand) { found = true; break; }
                    }
                    if (!found) { allLiveScenes = false; break; }
                }
                if (!allLiveScenes) continue;

                for (int k = 0; k < pCnt; k++)
                {
                    nint pausedScene = *(nint*)(pData + k * 8);
                    if (IsReadable(pausedScene, 0x4E0))
                        *(byte*)(pausedScene + SCENE_PAUSED) = 0;
                }
                *(int*)(comp + YNP_PAUSED_SCENES_CNT) = 0;
                return;
            }
        }
    }

    // ── Engine Primitive Call Wrappers ───────────────────────────────

    private static nint CreateNativeUiScene(nint director, string sceneName, double sortDepth, out nint outCamera)
    {
        outCamera = 0;
        if (director == 0 || !HasRequiredTargets()) return 0;

        GameStdString nameStr = default;
        InitByValGameString(&nameStr, sceneName);
        nint scene = ((delegate* unmanaged[Cdecl]<nint, GameStdString*, nint>)
            GameResolver.DirectorAddScene)(director, &nameStr);
        if (!IsReadable(scene, 0x4E0)) return 0;

        *(double*)(scene + SCENE_SORT_DEPTH) = sortDepth;

        // RenderCore (48 layers, default layer 30 — matches YesNoPrompt::init)
        nint rcEnt = ((delegate* unmanaged[Cdecl]<nint, nint>)GameResolver.SceneCreateEntity)(scene);
        int layers = 48;
        nint rc = rcEnt != 0
            ? ((delegate* unmanaged[Cdecl]<nint, nint, int*, nint>)GameResolver.SceneCreateRenderCore)(scene, rcEnt, &layers)
            : 0;
        if (!IsReadable(rc, 0x64))
        {
            MarkSceneDestroying(scene);
            return 0;
        }
        *(int*)(rc + RC_DEFAULT_LAYER) = 30;

        // 1280x720 virtual UI Camera
        nint camEnt = ((delegate* unmanaged[Cdecl]<nint, nint>)GameResolver.SceneCreateEntity)(scene);
        nint cam = camEnt != 0
            ? ((delegate* unmanaged[Cdecl]<nint, nint, nint>)GameResolver.SceneCreateCamera)(scene, camEnt)
            : 0;
        if (!IsReadable(cam, 0x178))
        {
            MarkSceneDestroying(scene);
            return 0;
        }
        *(double*)(cam + CAM_PIXELS_PER_UNIT) = 1.0;
        *(int*)(cam + CAM_Y_DIRECTION) = 1;
        nint camTr = *(nint*)(cam + CAM_TRANSFORM);
        if (IsReadable(camTr, 0xB8))
            SetTransformPos(camTr, VIRTUAL_WIDTH * 0.5, VIRTUAL_HEIGHT * 0.5, 0.0);

        outCamera = cam;
        return scene;
    }

    private static nint SpawnClipEntity(
        nint scene,
        string clipName,
        double x, double y,
        double sx, double sy,
        int layer,
        double alpha,
        out nint outRenderer,
        out nint outTransform)
    {
        outRenderer = 0;
        outTransform = 0;
        if (!IsReadable(scene, 0x4E0) || string.IsNullOrEmpty(clipName)) return 0;

        nint ent = ((delegate* unmanaged[Cdecl]<nint, nint>)GameResolver.SceneCreateEntity)(scene);
        if (!IsReadable(ent, 0x30)) return 0;

        nint ren = ((delegate* unmanaged[Cdecl]<nint, nint, nint>)GameResolver.SceneCreateRendererEmpty)(scene, ent);
        if (!IsReadable(ren, 0x90)) return 0;

        GameStdString clipStr = default;
        InitByValGameString(&clipStr, clipName);
        ((delegate* unmanaged[Cdecl]<nint, GameStdString*, void>)GameResolver.RendererInit)(ren, &clipStr);

        // Stop 2-frame static box clips on frame 0 (0-indexed; frame 1 is RemoveObject/empty!)
        if (string.Equals(clipName, BOX_CLIP, StringComparison.Ordinal) && IsReadable(ren, REN_GRAPHICS + 8))
        {
            nint gfx = *(nint*)(ren + REN_GRAPHICS);
            if (IsReadable(gfx, 0xF0))
                GotoAndStopInt(gfx, 0);
        }

        *(int*)(ren + REN_RENDER_LAYER) = layer;
        *(double*)(ren + REN_ALPHA) = alpha;

        nint tr = *(nint*)(ren + REN_TRANSFORM);
        if (IsReadable(tr, 0xB8))
        {
            SetTransformPos(tr, x, y, 0.0);
            SetTransformScale(tr, sx, sy);
        }

        outRenderer = ren;
        outTransform = tr;
        return ent;
    }

    private static nint SpawnLabelEntity(
        nint scene,
        string text,
        double cx, double cy,
        double scale,
        int layer,
        Color4f color,
        out nint outRenderer,
        out nint outTransform,
        out nint outTextBox,
        bool darkBackdrop = false)
    {
        outTextBox = 0;
        // Compensate for HouseNametag's catname EditText local RECT center (+41.55, -60) so text centers dead-on at (cx, cy)
        nint ent = SpawnClipEntity(scene, "HouseNametag",
            cx - NAMETAG_CENTER_DX * scale, cy + NAMETAG_CENTER_DY * scale,
            scale, scale, layer, color.A, out outRenderer, out outTransform);
        if (ent == 0 || outRenderer == 0) return 0;

        nint tb = FindRendererChild(outRenderer, "catname");
        if (IsReadable(tb, 0xF0))
        {
            SetDynamicTextBoxColor(tb, color, darkBackdrop: darkBackdrop);
            SetDynamicTextBoxText(tb, text);
            outTextBox = tb;
        }
        return ent;
    }

    private static nint FindRendererChild(nint renderer, string childName)
    {
        if (!IsReadable(renderer, REN_GRAPHICS + 8) || string.IsNullOrEmpty(childName)) return 0;
        nint root = *(nint*)(renderer + REN_GRAPHICS);
        if (!IsReadable(root, 0xD0) || !IsReadable(*(nint*)root, 0x28)) return 0;

        // Prefer Renderer::findChild (calls root->vtable[3] to materialize frame-0 SWF children first!)
        if (GameResolver.RendererFindChild != 0)
        {
            GameStdString s = default;
            InitByValGameString(&s, childName);
            return ((delegate* unmanaged[Cdecl]<nint, GameStdString*, nint>)
                GameResolver.RendererFindChild)(renderer, &s);
        }

        GameStdString s2 = default;
        InitByValGameString(&s2, childName);
        return ((delegate* unmanaged[Cdecl]<nint, GameStdString*, byte, nint>)
            GameResolver.DisplayObjectContainerFindChild)(root, &s2, 0);
    }

    private static void SetDynamicTextBoxText(nint tb, string text)
    {
        if (!IsReadable(tb, 0xF0) || GameResolver.DynamicTextBoxSetText == 0) return;
        GameStdString gw = default;
        InitByValGameWString(&gw, text ?? "");
        // forceUpdate=1, parseMarkup=0 (safe for raw player/cat text containing '[')
        ((delegate* unmanaged[Cdecl]<nint, GameStdString*, byte, byte, void>)
            GameResolver.DynamicTextBoxSetText)(tb, &gw, 1, 0);
    }

    private static void SetDynamicTextBoxColor(nint tb, Color4f color, bool darkBackdrop = false)
    {
        if (!IsReadable(tb, 0xF0) || GameResolver.DynamicTextBoxSetColor == 0) return;

        // Always pass A=1.0 into DynamicTextBox::SetColor (fading uses Renderer alpha) so text fill
        // never becomes semi-transparent underneath an opaque automatic stroke/outline.
        var solid = new Color4f(
            Math.Clamp(color.R, 0f, 1f),
            Math.Clamp(color.G, 0f, 1f),
            Math.Clamp(color.B, 0f, 1f),
            1.0f);
        ((delegate* unmanaged[Cdecl]<nint, Color4f*, void>)
            GameResolver.DynamicTextBoxSetColor)(tb, &solid);

        // DynamicTextBox::SetColor (0x98E640) forces a solid WHITE outline (255,255,255,255) whenever
        // R+G+B <= 382, which blooms and blends letters on parchment panels. Suppress that white halo
        // on light parchment while preserving crisp black outlines on light text over dark backdrops.
        int rgbSum = (int)(solid.R * 255f) + (int)(solid.G * 255f) + (int)(solid.B * 255f);
        if (!darkBackdrop && rgbSum <= 382 && IsReadable(tb, DTB_OUTLINE_STACK_DATA + 4))
        {
            *(uint*)(tb + DTB_OUTLINE_RGBA) = 0x00000000U;
            int cnt = *(int*)(tb + DTB_OUTLINE_STACK_CNT);
            if (cnt >= 1 && cnt <= 16 && IsReadable(tb + DTB_OUTLINE_STACK_DATA + (cnt - 1) * 4, 4))
                *(uint*)(tb + DTB_OUTLINE_STACK_DATA + (cnt - 1) * 4) = 0x00000000U;
        }
    }

    private static void GotoAndStopInt(nint mc, int frame)
    {
        if (!IsReadable(mc, 0xF0) || GameResolver.MovieClipGotoAndStopInt == 0) return;
        ((delegate* unmanaged[Cdecl]<nint, int, void>)GameResolver.MovieClipGotoAndStopInt)(mc, frame);
    }

    private static void GotoAndStopStr(nint mc, string label)
    {
        if (!IsReadable(mc, 0xF0) || GameResolver.MovieClipGotoAndStopStr == 0 || string.IsNullOrEmpty(label)) return;
        GameStdString s = default;
        InitByValGameString(&s, label);
        ((delegate* unmanaged[Cdecl]<nint, GameStdString*, void>)GameResolver.MovieClipGotoAndStopStr)(mc, &s);
    }

    private static void SetButtonText(nint btn, string text)
    {
        if (!IsReadable(btn, BTN_STRUCT_SIZE)) return;
        fixed (char* pw = text)
        {
            ((delegate* unmanaged[Cdecl]<nint, char*, nuint, nint>)
                GameResolver.StdWStringAssign)(btn + BTN_LABEL_W, pw, (nuint)text.Length);
        }
        ((delegate* unmanaged[Cdecl]<nint, void>)GameResolver.ButtonFixLabel)(btn);
    }

    private static void SetTransformPos(nint tr, double x, double y, double sortDepth)
    {
        if (!IsReadable(tr, 0xB8)) return;
        *(double*)(tr + TR_POS + 0) = x;
        *(double*)(tr + TR_POS + 8) = y;
        *(double*)(tr + TR_POS + 16) = 0.0;
        *(double*)(tr + TR_SORT_DEPTH) = sortDepth;
        *(double*)(tr + TR_PREV_SORT_DEPTH) = sortDepth;
    }

    private static void SetTransformScale(nint tr, double sx, double sy)
    {
        if (!IsReadable(tr, 0xA8)) return;
        *(double*)(tr + TR_SCALE + 0) = sx;
        *(double*)(tr + TR_SCALE + 8) = sy;
    }

    private static void SetRendererVisible(nint ren, bool visible)
    {
        if (!IsReadable(ren, REN_VISIBLE + 1)) return;
        *(byte*)(ren + REN_VISIBLE) = (byte)(visible ? 1 : 0);
    }

    private static void SetRendererAlpha(nint ren, double alpha)
    {
        if (!IsReadable(ren, REN_ALPHA + 8)) return;
        *(double*)(ren + REN_ALPHA) = alpha;
    }

    private static void SetRendererTint(nint ren, float r, float g, float b, float a)
    {
        if (!IsReadable(ren, REN_GRAPHICS + 8)) return;
        *(double*)(ren + REN_ALPHA) = a;
        nint gfx = *(nint*)(ren + REN_GRAPHICS);
        if (IsReadable(gfx, 0x98))
            SetDisplayObjectTint(gfx, r, g, b, a);
    }

    private static void SetDisplayObjectMatrix(nint obj, float sx, float sy, float tx, float ty)
    {
        if (!IsReadable(obj, DO_MATRIX + 24)) return;
        float* m = (float*)(obj + DO_MATRIX);
        m[0] = sx; m[1] = sy; m[2] = 0f; m[3] = 0f; m[4] = tx; m[5] = ty;
    }

    private static void SetDisplayObjectTint(nint obj, float rM, float gM, float bM, float aM)
    {
        if (!IsReadable(obj, DO_COLOR_TRANSFORM + 32)) return;
        float* ct = (float*)(obj + DO_COLOR_TRANSFORM);
        ct[0] = rM; ct[1] = gM; ct[2] = bM; ct[3] = aM;
        ct[4] = 0f; ct[5] = 0f; ct[6] = 0f; ct[7] = 0f;
    }

    private static bool TryGetMouseInOverlay(out double mx, out double my)
    {
        mx = -9999.0; my = -9999.0;
        if (_overlayCamera == 0 || GameResolver.CameraGetMouse == 0) return false;
        double* pt = stackalloc double[2];
        pt[0] = 0.0; pt[1] = 0.0;
        ((delegate* unmanaged[Cdecl]<nint, double*, nint>)GameResolver.CameraGetMouse)(_overlayCamera, pt);
        mx = pt[0]; my = pt[1];
        return true;
    }

    private static void DestroyEntityComponents(nint ent)
    {
        if (!IsReadable(ent, 0x30) || GameResolver.ComponentDestroy == 0) return;
        int cc = *(int*)(ent + 0x24);
        nint cd = *(nint*)(ent + 0x28);
        if (cc <= 0 || cc > 64 || !IsReadable(cd, cc * 8)) return;
        for (int i = 0; i < cc; i++)
        {
            nint comp = *(nint*)(cd + i * 8);
            if (IsReadable(comp, 0x20) && *(byte*)(comp + COMP_DELETED) == 0)
            {
                ((delegate* unmanaged[Cdecl]<nint, void>)GameResolver.ComponentDestroy)(comp);
            }
        }
    }

    private static void UpdateUnderlyingSceneBlock(bool block)
    {
        if (block == _underlyingBlocked) return;
        nint dir = ResolveDirector();
        if (dir == 0)
        {
            _blockedScenes.Clear();
            _underlyingBlocked = false;
            return;
        }

        if (block)
        {
            _blockedScenes.Clear();
            BlockOtherScenes(dir, _overlayScene, _blockedScenes);
            _underlyingBlocked = true;
        }
        else
        {
            RestoreBlockedScenes(dir, _blockedScenes);
            _underlyingBlocked = false;
        }
    }

    private static void BlockOtherScenes(nint dir, nint exceptScene, List<nint> outBlocked)
    {
        if (!IsReadable(dir, 0x20)) return;
        nint shared = *(nint*)(dir + DIR_SHARED_SCENE);
        nint begin = *(nint*)(dir + DIR_SCENES_BEGIN);
        nint end = *(nint*)(dir + DIR_SCENES_END);
        if (begin == 0 || end <= begin) return;
        long count = (end - begin) / 8;
        if (count <= 0 || count > 128 || !IsReadable(begin, (int)(count * 8))) return;

        for (int i = 0; i < count; i++)
        {
            nint s = *(nint*)(begin + i * 8);
            if (s == 0 || s == exceptScene || s == shared) continue;
            if (!IsReadable(s, 0x4E0)) continue;
            if (*(byte*)(s + SCENE_DELETED) != 0) continue;
            if (*(byte*)(s + SCENE_CONTROLS_PREVENT) != 0) continue;
            *(byte*)(s + SCENE_CONTROLS_PREVENT) = 1;
            outBlocked.Add(s);
        }
    }

    private static void RestoreBlockedScenes(nint dir, List<nint> blocked)
    {
        for (int i = 0; i < blocked.Count; i++)
        {
            nint s = blocked[i];
            if (s != 0 && SceneIsAliveInDirector(dir, s))
                *(byte*)(s + SCENE_CONTROLS_PREVENT) = 0;
        }
        blocked.Clear();
    }

    private static bool CloseCustomSceneOnMainThread(string sceneName)
    {
        SwfCustomSceneHandle? sc;
        lock (_sync)
        {
            if (!_customScenes.TryGetValue(sceneName, out sc)) return false;
            _customScenes.Remove(sceneName);
            foreach (int h in sc.Elements.Keys) _customElements.Remove(h);
        }
        nint dir = ResolveDirector();
        if (dir != 0 && dir == sc.Director)
        {
            RestoreBlockedScenes(dir, sc.BlockedScenes);
            if (SceneIsAliveInDirector(dir, sc.Scene))
                MarkSceneDestroying(sc.Scene);
        }
        return true;
    }

    private static nint ResolveDirector()
    {
        nint md = CoreThread.ResolveMewDirector(0);
        if (!IsReadable(md, 0x38)) return 0;
        nint dir = *(nint*)(md + 0x28);
        return IsReadable(dir, 0x20) ? dir : 0;
    }

    private static bool SceneIsAliveInDirector(nint dir, nint scene)
    {
        if (dir == 0 || scene == 0 || !IsReadable(dir, 0x10)) return false;
        nint begin = *(nint*)(dir + DIR_SCENES_BEGIN);
        nint end = *(nint*)(dir + DIR_SCENES_END);
        if (begin == 0 || end <= begin) return false;
        long count = (end - begin) / 8;
        if (count <= 0 || count > 128 || !IsReadable(begin, (int)(count * 8))) return false;
        for (int i = 0; i < count; i++)
        {
            if (*(nint*)(begin + i * 8) == scene)
                return IsReadable(scene, 0x4E0) && *(byte*)(scene + SCENE_DELETED) == 0 && *(byte*)(scene + SCENE_DESTROYING_FLAG) == 0;
        }
        return false;
    }

    private static nint FindSceneByName(nint dir, string name)
    {
        if (!IsReadable(dir, 0x10)) return 0;
        nint begin = *(nint*)(dir + DIR_SCENES_BEGIN);
        nint end = *(nint*)(dir + DIR_SCENES_END);
        if (begin == 0 || end <= begin) return 0;
        long count = (end - begin) / 8;
        if (count <= 0 || count > 128 || !IsReadable(begin, (int)(count * 8))) return 0;
        for (int i = (int)count - 1; i >= 0; i--)
        {
            nint s = *(nint*)(begin + i * 8);
            if (!IsReadable(s, 0x4E0) || *(byte*)(s + SCENE_DELETED) != 0) continue;
            string sName = GameData.ReadGString(s + SCENE_NAME);
            if (string.Equals(sName, name, StringComparison.OrdinalIgnoreCase))
                return s;
        }
        return 0;
    }

    private static nint FindTopNonOverlayScene(nint dir)
    {
        if (!IsReadable(dir, 0x20)) return 0;
        nint shared = *(nint*)(dir + DIR_SHARED_SCENE);
        nint begin = *(nint*)(dir + DIR_SCENES_BEGIN);
        nint end = *(nint*)(dir + DIR_SCENES_END);
        if (begin == 0 || end <= begin) return 0;
        long count = (end - begin) / 8;
        if (count <= 0 || count > 128 || !IsReadable(begin, (int)(count * 8))) return 0;
        for (int i = (int)count - 1; i >= 0; i--)
        {
            nint s = *(nint*)(begin + i * 8);
            if (s == 0 || s == shared || s == _overlayScene) continue;
            if (IsReadable(s, 0x4E0) && *(byte*)(s + SCENE_DELETED) == 0)
                return s;
        }
        return shared;
    }

    private static void MarkSceneDestroying(nint scene)
    {
        if (IsReadable(scene, 0x4E0))
            *(byte*)(scene + SCENE_DELETED) = 1;
    }

    private static void InitByValGameString(GameStdString* dst, string text)
    {
        NativeMemory.Clear(dst, 32);
        dst->Cap = 15;
        if (string.IsNullOrEmpty(text)) return;
        byte[] utf8 = Encoding.UTF8.GetBytes(text);
        int len = Math.Min(utf8.Length, 1024);
        if (len <= 15)
        {
            for (int i = 0; i < len; i++) dst->Buf[i] = utf8[i];
            dst->Buf[len] = 0;
            dst->Size = (ulong)len;
            dst->Cap = 15;
        }
        else
        {
            fixed (byte* p = utf8)
            {
                ((delegate* unmanaged[Cdecl]<nint, byte*, nuint, nint>)
                    GameResolver.StdStringAssign)((nint)dst, p, (nuint)len);
            }
        }
    }

    private static void InitByValGameWString(GameStdString* dst, string text)
    {
        NativeMemory.Clear(dst, 32);
        dst->Cap = 7;
        if (string.IsNullOrEmpty(text)) return;
        int len = Math.Min(text.Length, 512);
        if (len <= 7)
        {
            char* wbuf = (char*)dst->Buf;
            for (int i = 0; i < len; i++) wbuf[i] = text[i];
            wbuf[len] = '\0';
            dst->Size = (ulong)len;
            dst->Cap = 7;
        }
        else
        {
            fixed (char* pw = text)
            {
                ((delegate* unmanaged[Cdecl]<nint, char*, nuint, nint>)
                    GameResolver.StdWStringAssign)((nint)dst, pw, (nuint)len);
            }
        }
    }

    // ── Layout, Parsing & Callback Dispatch Helpers ──────────────────

    private static void DispatchPanelAction(string panelId, string widgetId, string payloadJson)
    {
        PendingPanelCallback? reg;
        lock (_sync) _panelCallbacks.TryGetValue(panelId, out reg);
        if (reg == null) return;

        if (reg.NativeCb != 0)
        {
            byte[] pidB = Encoding.UTF8.GetBytes(panelId + "\0");
            byte[] widB = Encoding.UTF8.GetBytes(widgetId + "\0");
            byte[] payB = Encoding.UTF8.GetBytes((payloadJson ?? "{}") + "\0");
            fixed (byte* pPid = pidB)
            fixed (byte* pWid = widB)
            fixed (byte* pPay = payB)
            {
                ((delegate* unmanaged[Cdecl]<byte*, byte*, byte*, nint, void>)reg.NativeCb)(pPid, pWid, pPay, reg.UserData);
            }
        }
        reg.ManagedCb?.Invoke(panelId, widgetId, payloadJson ?? "{}");
    }

    private static string BuildPanelPayloadJson(SwfPanelModel p, string? submittedWidget = null)
    {
        var obj = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var kv in p.TextState) obj[kv.Key] = kv.Value;
        foreach (var kv in p.IntState) obj[kv.Key] = kv.Value;
        foreach (var kv in p.BoolState) obj[kv.Key] = kv.Value;
        if (!string.IsNullOrEmpty(submittedWidget))
        {
            obj["submitted"] = true;
            obj["submittedWidget"] = submittedWidget;
        }
        return ModStorage.ToJson(obj, indented: false);
    }

    private static double ComputeRowHeight(SwfWidgetSpec row)
    {
        double rowH = row.Height > 0 ? row.Height : 38.0;
        for (int i = 0; i < row.Children.Count; i++)
        {
            var cw = row.Children[i];
            double ch = cw.Type switch
            {
                "list"       => cw.Height > 0 ? Math.Clamp(cw.Height, 90.0, 280.0) : 160.0,
                "button"     => cw.Height > 0 ? Math.Clamp(cw.Height, 26.0, 56.0) : 38.0,
                "input_text" => cw.Height > 0 ? Math.Clamp(cw.Height, 26.0, 48.0) : 34.0,
                "combo"      => cw.Height > 0 ? Math.Clamp(cw.Height, 26.0, 48.0) : 36.0,
                "checkbox"   => cw.Height > 0 ? Math.Clamp(cw.Height, 26.0, 48.0) : 34.0,
                _            => cw.Height > 0 ? Math.Clamp(cw.Height, 24.0, 56.0) : 30.0,
            };
            if (ch > rowH) rowH = ch;
        }
        return rowH;
    }

    private static double EstimatePanelHeight(SwfPanelModel p, double cardW)
    {
        double h = (p.AccentKind != ACCENT_NONE ? 28.0 : 20.0) + 14.0;
        if (p.TitleBar && !string.IsNullOrWhiteSpace(p.Title)) h += 32.0;
        for (int i = 0; i < p.Widgets.Count; i++)
        {
            var w = p.Widgets[i];
            h += w.Type switch
            {
                "heading"    => 38.0,
                "text"       => (w.Label.Length > 68 ? 44.0 : 28.0),
                "separator"  => 12.0,
                "button"     => (w.Height > 0 ? Math.Clamp(w.Height, 28.0, 56.0) : 38.0) + 8.0,
                "row"        => ComputeRowHeight(w) + 10.0,
                "progress"   => (w.Height > 0 ? Math.Clamp(w.Height, 18.0, 36.0) : 24.0) + 8.0,
                "input_text" => 42.0,
                "combo"      => 44.0,
                "checkbox"   => 42.0,
                "list"       => (w.Height > 0 ? Math.Clamp(w.Height, 90.0, 280.0) : 160.0) + 10.0,
                _            => 24.0,
            };
        }
        return h;
    }

    private static void ComputePanelCenter(SwfPanelModel p, double w, double h, out double cx, out double cy)
    {
        string a = (p.Anchor ?? "center").Trim().ToLowerInvariant().Replace('-', '_');
        switch (a)
        {
            case "top_center":
                cx = VIRTUAL_WIDTH * 0.5 + p.OffsetX;
                cy = h * 0.5 + Math.Max(14.0, p.OffsetY);
                break;
            case "bottom_center":
                cx = VIRTUAL_WIDTH * 0.5 + p.OffsetX;
                cy = VIRTUAL_HEIGHT - h * 0.5 - 18.0 + p.OffsetY;
                break;
            case "top_left":
                cx = w * 0.5 + 18.0 + p.OffsetX;
                cy = h * 0.5 + 18.0 + p.OffsetY;
                break;
            case "top_right":
                cx = VIRTUAL_WIDTH - w * 0.5 - 18.0 + p.OffsetX;
                cy = h * 0.5 + 18.0 + p.OffsetY;
                break;
            case "bottom_left":
                cx = w * 0.5 + 18.0 + p.OffsetX;
                cy = VIRTUAL_HEIGHT - h * 0.5 - 18.0 + p.OffsetY;
                break;
            case "bottom_right":
                cx = VIRTUAL_WIDTH - w * 0.5 - 18.0 + p.OffsetX;
                cy = VIRTUAL_HEIGHT - h * 0.5 - 18.0 + p.OffsetY;
                break;
            default:
                cx = VIRTUAL_WIDTH * 0.5 + p.OffsetX;
                cy = VIRTUAL_HEIGHT * 0.5 + p.OffsetY;
                break;
        }
        cx = Math.Clamp(cx, w * 0.5 + 8.0, VIRTUAL_WIDTH - w * 0.5 - 8.0);
        cy = Math.Clamp(cy, h * 0.5 + 8.0, VIRTUAL_HEIGHT - h * 0.5 - 8.0);
    }

    private static Color4f GetPanelTextColor(bool darkTheme, bool muted)
    {
        if (darkTheme)
            return muted ? new Color4f(0.72f, 0.72f, 0.76f, 1.0f) : new Color4f(0.96f, 0.95f, 0.91f, 1.0f);
        return muted ? new Color4f(0.36f, 0.31f, 0.27f, 1.0f) : new Color4f(0.14f, 0.11f, 0.09f, 1.0f);
    }

    private static Color4f GetAccentColor(int accentKind) => accentKind switch
    {
        ACCENT_GOLD    => new Color4f(0.83f, 0.64f, 0.16f, 1.0f),
        ACCENT_CRIMSON => new Color4f(0.77f, 0.22f, 0.24f, 1.0f),
        ACCENT_BLUE    => new Color4f(0.28f, 0.52f, 0.82f, 1.0f),
        _              => new Color4f(0.45f, 0.39f, 0.32f, 1.0f),
    };

    private static Color4f GetHeadlineTextColor(int accentKind) => accentKind switch
    {
        ACCENT_GOLD    => new Color4f(0.56f, 0.37f, 0.04f, 1.0f),
        ACCENT_CRIMSON => new Color4f(0.64f, 0.12f, 0.14f, 1.0f),
        ACCENT_BLUE    => new Color4f(0.14f, 0.34f, 0.62f, 1.0f),
        _              => new Color4f(0.12f, 0.09f, 0.07f, 1.0f),
    };

    private static SwfPanelModel? FindPanelLocked(string id)
    {
        for (int i = 0; i < _panels.Count; i++)
            if (string.Equals(_panels[i].Id, id, StringComparison.Ordinal))
                return _panels[i];
        return null;
    }

    private static SwfWidgetSpec? FindWidgetRecursive(List<SwfWidgetSpec> list, string id)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (string.Equals(list[i].Id, id, StringComparison.Ordinal)) return list[i];
            if (list[i].Children.Count > 0)
            {
                var found = FindWidgetRecursive(list[i].Children, id);
                if (found != null) return found;
            }
        }
        return null;
    }

    private static SwfWidgetSpec? ParseWidgetSpec(Dictionary<string, object?> d, int depth)
    {
        if (depth > 4) return null;
        string type = GetStr(d, "type", "").Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(type)) return null;

        var w = new SwfWidgetSpec
        {
            Type = type,
            Id = GetStr(d, "id", ""),
            Label = GetStr(d, "label", GetStr(d, "text", "")),
            Align = GetStr(d, "align", "center"),
            Placeholder = GetStr(d, "placeholder", ""),
            OverlayText = GetStr(d, "overlayText", ""),
            Value = GetStr(d, "value", GetStr(d, "setValue", "")),
            HasValue = d.ContainsKey("value") || d.ContainsKey("setValue") || GetBool(d, "clear", false),
            ForceValue = GetBool(d, "forceValue", false) || d.ContainsKey("setValue") || GetBool(d, "clear", false),
            Muted = GetBool(d, "muted", false),
            Enabled = GetBool(d, "enabled", true),
            Accent = GetBool(d, "accent", false),
            Checked = GetBool(d, "checked", false),
            HasChecked = d.ContainsKey("checked"),
            Width = GetDbl(d, "width", 0.0),
            Height = GetDbl(d, "height", 0.0),
            Fraction = GetDbl(d, "fraction", GetDbl(d, "value", 0.0)),
            Spacing = GetDbl(d, "spacing", 10.0),
            MaxLen = GetInt(d, "maxLen", 192),
            SelectedIndex = GetInt(d, "selectedIndex", GetInt(d, "selected", 0)),
            HasSelectedIndex = d.ContainsKey("selectedIndex") || d.ContainsKey("selected"),
        };

        string hex = GetStr(d, "color", "");
        if (TryParseHexColor(hex, out float cr, out float cg, out float cb, out float ca))
        {
            w.HasColor = true;
            w.ColR = cr; w.ColG = cg; w.ColB = cb; w.ColA = ca;
        }

        if (d.TryGetValue("items", out object? itemsObj) && itemsObj is List<object?> itemsList)
        {
            for (int i = 0; i < itemsList.Count; i++)
                if (itemsList[i] is string s) w.Items.Add(s);
        }

        if (type == "row")
        {
            object? chObj = null;
            if (!d.TryGetValue("widgets", out chObj))
                d.TryGetValue("children", out chObj);
            if (chObj is List<object?> chList)
            {
                for (int i = 0; i < chList.Count; i++)
                {
                    if (chList[i] is Dictionary<string, object?> cd)
                    {
                        var cw = ParseWidgetSpec(cd, depth + 1);
                        if (cw != null) w.Children.Add(cw);
                    }
                }
            }
        }
        return w;
    }

    private static void SyncPanelFormDefaults(SwfPanelModel p, List<SwfWidgetSpec> widgets)
    {
        for (int i = 0; i < widgets.Count; i++)
        {
            var w = widgets[i];
            if (w.Type == "row") { SyncPanelFormDefaults(p, w.Children); continue; }
            if (string.IsNullOrEmpty(w.Id)) continue;

            if (w.Type == "input_text")
            {
                bool hasLast = p.LastSpecText.TryGetValue(w.Id, out string? prev);
                if (w.ForceValue || !p.TextState.ContainsKey(w.Id) || (w.HasValue && (!hasLast || prev != w.Value)))
                {
                    p.TextState[w.Id] = w.Value;
                    p.LastSpecText[w.Id] = w.Value;
                }
            }
            else if (w.Type == "combo" || w.Type == "list")
            {
                if (!p.IntState.ContainsKey(w.Id) || w.HasSelectedIndex)
                    p.IntState[w.Id] = w.SelectedIndex;
            }
            else if (w.Type == "checkbox")
            {
                if (!p.BoolState.ContainsKey(w.Id) || w.HasChecked)
                    p.BoolState[w.Id] = w.Checked;
            }
        }
    }

    private static string BuildStructureSignature(SwfPanelModel p)
    {
        var sb = new StringBuilder(128);
        sb.Append(p.Closable ? 'C' : 'c').Append(p.TitleBar ? 'T' : 't').Append(p.CustomClip).Append('|');
        AppendWidgetsSig(sb, p.Widgets);
        return sb.ToString();
    }

    private static void AppendWidgetsSig(StringBuilder sb, List<SwfWidgetSpec> widgets)
    {
        for (int i = 0; i < widgets.Count; i++)
        {
            var w = widgets[i];
            sb.Append(w.Type).Append(':').Append(w.Id).Append(';');
            if (w.Type == "row") { sb.Append('['); AppendWidgetsSig(sb, w.Children); sb.Append(']'); }
        }
    }

    private static void SplitTwoLines(string text, int maxCharsPerLine, out string line1, out string line2)
    {
        if (string.IsNullOrEmpty(text)) { line1 = ""; line2 = ""; return; }
        int nl = text.IndexOf('\n');
        if (nl >= 0)
        {
            line1 = TruncateText(text.Substring(0, nl).Trim(), maxCharsPerLine);
            line2 = TruncateText(text.Substring(nl + 1).Replace('\n', ' ').Trim(), maxCharsPerLine);
            return;
        }
        if (text.Length <= maxCharsPerLine) { line1 = text; line2 = ""; return; }
        int split = text.LastIndexOf(' ', maxCharsPerLine);
        if (split < maxCharsPerLine / 2) split = maxCharsPerLine;
        line1 = text.Substring(0, split).Trim();
        line2 = TruncateText(text.Substring(split).Trim(), maxCharsPerLine);
    }

    private static string TruncateText(string s, int maxLen)
        => string.IsNullOrEmpty(s) || s.Length <= maxLen ? (s ?? "") : (s.Substring(0, maxLen - 3) + "...");

    private static bool TryParseHexColor(string hex, out float r, out float g, out float b, out float a)
    {
        r = g = b = a = 1.0f;
        if (string.IsNullOrWhiteSpace(hex)) return false;
        string s = hex.Trim();
        if (s.StartsWith("#")) s = s.Substring(1);
        if (s.Length != 6 && s.Length != 8) return false;
        if (!byte.TryParse(s.Substring(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte rb) ||
            !byte.TryParse(s.Substring(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte gb) ||
            !byte.TryParse(s.Substring(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte bb))
            return false;
        byte ab = 255;
        if (s.Length == 8 && !byte.TryParse(s.Substring(6, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ab))
            return false;
        r = rb / 255.0f; g = gb / 255.0f; b = bb / 255.0f; a = ab / 255.0f;
        return true;
    }

    private static string GetStr(Dictionary<string, object?> d, string key, string def)
        => d.TryGetValue(key, out object? v) && v is string s ? s : def;

    private static bool GetBool(Dictionary<string, object?> d, string key, bool def)
    {
        if (!d.TryGetValue(key, out object? v) || v == null) return def;
        if (v is bool b) return b;
        if (v is double dv) return Math.Abs(dv) > 1e-9;
        if (v is int iv) return iv != 0;
        return def;
    }

    private static double GetDbl(Dictionary<string, object?> d, string key, double def)
    {
        if (!d.TryGetValue(key, out object? v) || v == null) return def;
        try { return Convert.ToDouble(v, CultureInfo.InvariantCulture); }
        catch { return def; }
    }

    private static int GetInt(Dictionary<string, object?> d, string key, int def)
        => (int)Math.Round(GetDbl(d, key, def));

    private static bool IsReadable(nint addr, int size)
        => addr != 0 && ModTheMewCore.IsReadablePub(addr, size);
}
