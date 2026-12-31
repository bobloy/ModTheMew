using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using MoonSharp.Interpreter;

namespace ModTheMew;

/// <summary>
/// Core native SWF menu button injection hooks for `CoreMenuRegistry`
/// (`mew.ui.addButton` and ABI v3 `MTM_RegisterMenuAction` / `MTM_UnregisterMenuAction`).
///
/// Anchors custom SWF buttons directly off native scene buttons at `slotOffset: 0`:
///   1. Title Screen (`MainMenu::init` post-hook): anchored off `btn_play`.
///   2. House (`House::init` post-hook): anchored off `endDayBtn`.
///   3. Pause Menu (`PauseMenu::SetupMainSidebar` post-hook): anchored off `pb_abandon`.
///   4. Click Interception (`Button::Click` detour): masks &amp; restores `onclick._Impl*` (`btn + 0xF0`)
///      across `_origButtonClick` for native FMOD click SFX, then dispatches `TAG_CUSTOM_BASE` entries
///      through `CoreMenuRegistry.TryInvokeByNumericId`.
///   5. Late-attach resilience: throttled 250ms retroactive tick via `CoreThread.RegisterTick`.
/// </summary>
public static unsafe class InGameMenu
{
    // Button::userdata (+0x218) 8-byte ASCII tags for ModTheMew-managed SWF buttons
    public const ulong TAG_CUSTOM_MASK     = 0xFFFFFFFF00000000UL;
    public const ulong TAG_CUSTOM_BASE     = 0x4D544D4300000000UL; // "MTMC" + uint32 CoreMenuRegistry button id
    public const ulong TAG_SWF_UI_BASE     = 0x4D54535700000000UL; // "MTSW" + uint32 NativeSwfUi button id
    public const ulong TAG_SWF_PASSTHROUGH = 0x4D54535000000000UL; // "MTSP" + uint32 NativeSwfUi pass-through (runs native onclick, e.g. YesNoPrompt::Close)

    // ECS Component TypeIds resolved dynamically via GameResolver (v1.1 -> v1.2):
    //   GameResolver.TypeIdHouse    (1094 -> 1096)
    //   GameResolver.TypeIdMainMenu (1243 -> 1246)

    // Verified Component / Director / Scene / Button / SWF offsets (sizeof(Button) == 0x3C0)
    private const int COMP_DELETED            = 0x0F;
    private const int COMP_SCENE              = 0x20;
    private const int COMP_DIRECTOR           = 0x28;

    private const int SCENE_COMP_LISTS        = 0x18;

    private const int MAIN_MENU_PANEL         = 0x38;
    private const int PAUSE_MENU_MAIN_PANEL   = 0x48;
    private const int HOUSE_END_DAY_BUTTON    = 0xB8;
    private const int MENU_PANEL_BMANAGER     = 0x58;

    private const int BTN_CLIP                = 0x48;
    private const int BTN_PANEL               = 0x50;
    private const int BTN_TRIGGER_ON_PRESS    = 0x59;
    private const int BTN_SEMI_DISABLED       = 0x5A;
    private const int BTN_MANAGER             = 0x90;
    private const int BTN_CENTER_OFFSET_X     = 0xA0;
    private const int BTN_CENTER_OFFSET_Y     = 0xA8;
    private const int BTN_ONCLICK_IMPL        = 0xF0;
    private const int BTN_LABEL_W             = 0x1B8;
    private const int BTN_SOUND_PREFIX        = 0x1F8;
    private const int BTN_USERDATA            = 0x218;
    private const int BTN_GOTO_AND_PLAY_MODE  = 0x235;
    private const int BTN_USE_HAND_CURSOR     = 0x236;
    private const int BTN_AUTONAV             = 0x23C;
    private const int BTN_CACHED_ORIG_MATRIX  = 0x2A8;
    private const int BTN_TWEEN_CURVE_HOVER   = 0x2C8;
    private const int BTN_TWEEN_CURVE_UNHOVER = 0x2D0;
    private const int BTN_TWEEN_TIME_HOVER    = 0x2D8;
    private const int BTN_TWEEN_TIME_UNHOVER  = 0x2E0;
    private const int BTN_HOVER_SCALE         = 0x2E8;
    private const int BTN_STATE               = 0x2F0;
    private const int BTN_PREV_STATE          = 0x2F4;
    private const int BTN_PREV_PLAYED_STATE   = 0x2F8;
    private const int BTN_STATEFRAMES         = 0x300; // std::string[6], stride 0x20
    private const int BTN_STATE_UP            = 0;
    private const int BTN_STATE_DISABLED      = 4;
    private const int BTN_STATE_UNSET         = 6;
    private const int BTN_STRUCT_SIZE         = 0x3C0;

    private const int DO_FLAGS                = 0x08;
    private const int DO_FLAGS2               = 0x09;
    private const int DO_BLENDMODE            = 0x0B;
    private const int DO_CLIPDEPTH            = 0x18;
    private const int DO_PARENT               = 0x38;
    private const int DO_NAME_PTR             = 0x48; // non-owned const char*
    private const int DO_RAWBOUNDS            = 0x50; // rawBounds (0x10) + Matrix3x2 (0x18) + ColorTransform (0x20)
    private const int DO_TRANSLATE_X          = 0x70;
    private const int DO_TRANSLATE_Y          = 0x74;
    private const int MC_MCDATA               = 0xD0;
    private const int DEFSPRITE_MCDATA_MERGED = 0x130;

    private static readonly object _nameCacheLock = new();
    private static readonly Dictionary<string, nint> _permanentAsciiNames = new(StringComparer.Ordinal);

    private static nint _origMewDirectorInit;
    private static nint _origHouseInit;
    private static nint _origMainMenuInit;
    private static nint _origPauseSetupSidebar;
    private static nint _origButtonClick;

    private static volatile bool _installed;
    private static long _lastRetroactiveCheckMs;

    private static nint _lastTitleMenuScene;
    private static nint _lastTitleAnchorBtn;
    private static nint _lastTitlePanel;
    private static nint _lastHouseScene;
    private static nint _lastHouseAnchorBtn;
    private static nint _lastPauseScene;
    private static nint _lastPauseAnchorBtn;
    private static nint _lastPausePanel;

    private static string _lastError = "";

    [StructLayout(LayoutKind.Sequential, Size = 32)]
    private struct SsoStdString
    {
        public fixed byte Buf[16];
        public ulong Size;
        public ulong Cap;
    }

    // ── Public Status Properties ─────────────────────────────────────

    public static bool IsInstalled => _installed;

    public static bool HooksOk
        => _installed &&
           _origMainMenuInit != 0 &&
           _origPauseSetupSidebar != 0 &&
           _origButtonClick != 0 &&
           HasRequiredMenuTargets();

    public static bool IsOnGameThread => CoreThread.IsOnGameThread;
    public static nint CachedHousePtr => CoreThread.CachedHousePtr;
    public static bool HasDirector => CoreThread.HasDirector;
    public static string ActiveScene => CoreThread.ActiveScene;
    public static string LastError => _lastError;

    // ── CoreMenuRegistry Forwarding Helpers ──────────────────────────

    public static int AddCustomButton(string scene, string label, Closure onClick, string? ownerMod = null)
        => CoreMenuRegistry.RegisterLuaButton(scene, label, onClick, ownerMod);

    public static bool RemoveCustomButton(int id)
        => CoreMenuRegistry.RemoveByNumericId(id);

    public static List<(int id, string scene, string label, string owner, bool injected)> ListCustomButtons()
        => CoreMenuRegistry.ListCustomButtons();

    public static void ClearCustomButtons()
        => CoreMenuRegistry.ClearCustomButtons();

    private static void DisableInjectedButtonOnGameThread(nint btn)
    {
        if (btn == 0) return;
        CoreThread.EnqueueMainThread(() =>
        {
            if (IsReadable(btn, BTN_STRUCT_SIZE) && *(byte*)(btn + COMP_DELETED) == 0)
            {
                *(byte*)(btn + BTN_SEMI_DISABLED) = 1;
                *(int*)(btn + BTN_STATE) = BTN_STATE_DISABLED;
                *(ulong*)(btn + BTN_USERDATA) = 0;
                nint clip = *(nint*)(btn + BTN_CLIP);
                if (IsReadable(clip, 0x20))
                    *(byte*)(clip + DO_FLAGS) &= unchecked((byte)~0x20);
                UiAutomation.UnregisterSyntheticButton(btn);
            }
        });
    }

    // ── Hook Installation & Main-Thread Queue ────────────────────────

    public static void Install() => InstallHooks();

    public static void InstallHooks()
    {
        if (_installed) return;
        _installed = true;

        ModTheMewCore.Log("");
        ModTheMewCore.Log("=== InGameMenu: installing CoreMenuRegistry SWF button injection hooks ===");

        CoreMenuRegistry.OnRegistryChanged += () => CoreThread.EnqueueMainThread(TryRetroactiveSceneButtons);
        CoreMenuRegistry.OnButtonRemoved += DisableInjectedButtonOnGameThread;
        CoreThread.RegisterTick(OnCoreThreadTick);

        HookTarget("MewDirectorInit",
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, void>)&MewDirectorInitDetour,
            out _origMewDirectorInit);

        HookTarget("HouseInit",
            (nint)(delegate* unmanaged[Cdecl]<nint, byte, nint, byte, void>)&HouseInitDetour,
            out _origHouseInit);

        HookTarget("MainMenuInit",
            (nint)(delegate* unmanaged[Cdecl]<nint, void>)&MainMenuInitDetour,
            out _origMainMenuInit);

        HookTarget("PauseMenuSetupMainSidebar",
            (nint)(delegate* unmanaged[Cdecl]<nint, byte, void>)&PauseSetupSidebarDetour,
            out _origPauseSetupSidebar);

        HookTarget("ButtonClick",
            (nint)(delegate* unmanaged[Cdecl]<nint, byte, void>)&ButtonClickDetour,
            out _origButtonClick);

        ModTheMewCore.Log($"=== InGameMenu: ready (hooksOk={HooksOk}) ===");
    }

    private static void OnCoreThreadTick(double deltaSec)
    {
        // Late-attach resilience: throttled check every 250ms so plugins or Lua mods registering
        // menu actions after scene init still inject native SWF buttons seamlessly.
        long nowMs = Environment.TickCount64;
        if (nowMs - _lastRetroactiveCheckMs >= 250)
        {
            _lastRetroactiveCheckMs = nowMs;
            TryRetroactiveSceneButtons();
        }
    }

    private static void HookTarget(string key, nint detour, out nint original)
    {
        original = 0;
        var fn = GameResolver.Get(key);
        if (fn == null || !fn.Ok)
        {
            ModTheMewCore.Log($"  [InGameMenu] {key} not resolved — hook skipped");
            return;
        }

        try
        {
            // All in-game menu hook targets are verified RIP14:SAFE (zero RIP-relative ops or short branches in first 14+ bytes).
            Hooker.HookPreferChain(fn.Addr, ModTheMewCore.GameBase, detour, 50, out original, out string backend);
            ModTheMewCore.Log($"  [InGameMenu] {key,-26} hooked @ RVA 0x{fn.Rva:X} ({fn.Method}, {backend})");
        }
        catch (Exception ex)
        {
            ModTheMewCore.Log($"  [InGameMenu] {key} hook FAILED: {ex.Message}");
        }
    }

    public static void EnqueueOnGameThread(Action action)
        => CoreThread.EnqueueMainThread(action);

    public static void PumpGameThreadQueue()
        => CoreThread.PumpMainThread();

    public static void TryCaptureDirectorFromComponent(nint anyComponent)
        => CoreThread.TryCaptureDirectorFromComponent(anyComponent);

    private static void TryRetroactiveSceneButtons()
    {
        try
        {
            if (CoreMenuRegistry.Count == 0) return;

            nint md = ResolveMewDirector(0);
            if (!IsReadable(md, 0x40)) return;
            nint director = *(nint*)(md + COMP_DIRECTOR);
            if (!IsReadable(director, 0x30)) return;

            nint menuScene = GetActiveScene(director, "MainMenu"u8);
            if (IsReadable(menuScene, 0x4E0))
            {
                if (_lastTitleMenuScene == menuScene &&
                    IsReadable(_lastTitleAnchorBtn, 0x308) &&
                    *(byte*)(_lastTitleAnchorBtn + COMP_DELETED) == 0)
                {
                    InjectCustomButtonsForScene("MainMenu", menuScene, _lastTitleAnchorBtn, slotOffset: 0);
                }
                else
                {
                    nint mainMenu = GetFirstSceneComponent(menuScene, GameResolver.TypeIdMainMenu);
                    if (IsReadable(mainMenu, 0x40))
                        InjectMainMenuCustomButtons(mainMenu);
                }
            }

            nint houseScene = GetActiveScene(director, "House"u8);
            if (IsReadable(houseScene, 0x4E0))
            {
                if (_lastHouseScene == houseScene &&
                    IsReadable(_lastHouseAnchorBtn, 0x308) &&
                    *(byte*)(_lastHouseAnchorBtn + COMP_DELETED) == 0)
                {
                    InjectCustomButtonsForScene("House", houseScene, _lastHouseAnchorBtn, slotOffset: 0);
                }
                else
                {
                    nint houseComp = GetFirstSceneComponent(houseScene, GameResolver.TypeIdHouse);
                    if (IsReadable(houseComp, HOUSE_END_DAY_BUTTON + 8))
                    {
                        CoreThread.SetCachedHousePtr(houseComp);
                        InjectHouseCustomButtons(houseComp);
                    }
                }
            }

            nint pauseScene = GetActiveScene(director, "PauseMenu"u8);
            if (IsReadable(pauseScene, 0x4E0) &&
                _lastPauseScene == pauseScene &&
                IsReadable(_lastPauseAnchorBtn, 0x308) &&
                *(byte*)(_lastPauseAnchorBtn + COMP_DELETED) == 0)
            {
                InjectCustomButtonsForScene("PauseMenu", pauseScene, _lastPauseAnchorBtn);
            }
        }
        catch { }
    }

    // ── 0. MewDirector::init Hook (track live MewDirector* across save loads) ──

    // void glaiel::MewDirector::init(MewDirector* this, std::string saveFileName [by-val])
    // Call original FIRST so callee initializes fields and destroys the by-value std::string,
    // then promote `thisDir` as the active MewDirector across CoreThread and ModTheMewCore.
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void MewDirectorInitDetour(nint thisDir, nint saveNameStdStr)
    {
        RecordGameThread();
        ((delegate* unmanaged[Cdecl]<nint, nint, void>)_origMewDirectorInit)(thisDir, saveNameStdStr);
        if (thisDir != 0)
            CoreThread.SetActiveMewDirector(thisDir);
    }

    // ── 1. House Scene Custom Button Hook (`endDayBtn` anchor) ───────

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void HouseInitDetour(nint thisHouse, byte isLoad, nint saveFilePtr, byte flag)
    {
        RecordGameThread();
        ((delegate* unmanaged[Cdecl]<nint, byte, nint, byte, void>)_origHouseInit)(thisHouse, isLoad, saveFilePtr, flag);
        if (thisHouse != 0)
        {
            CoreThread.RefreshMewDirector(thisHouse);
            CoreThread.SetCachedHousePtr(thisHouse);
            try
            {
                InjectHouseCustomButtons(thisHouse);
            }
            catch (Exception ex)
            {
                _lastError = ex.Message;
                ModTheMewCore.Log($"[InGameMenu] House custom button inject failed: {ex.Message}");
            }
        }
    }

    private static void InjectHouseCustomButtons(nint houseComp)
    {
        if (!HasRequiredMenuTargets() || !IsReadable(houseComp, HOUSE_END_DAY_BUTTON + 8))
            return;

        ResolveMewDirector(houseComp);

        nint scene = *(nint*)(houseComp + COMP_SCENE);
        nint endDayBtn = *(nint*)(houseComp + HOUSE_END_DAY_BUTTON);
        if (!IsReadable(scene, 0x4E0) || !IsReadable(endDayBtn, 0x308))
            return;

        _lastHouseScene = scene;
        _lastHouseAnchorBtn = endDayBtn;
        InjectCustomButtonsForScene("House", scene, endDayBtn, slotOffset: 0);
    }

    // ── 2. MainMenu Scene Custom Button Hook (`btn_play` anchor) ─────

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void MainMenuInitDetour(nint mainMenu)
    {
        RecordGameThread();
        ((delegate* unmanaged[Cdecl]<nint, void>)_origMainMenuInit)(mainMenu);
        try
        {
            InjectMainMenuCustomButtons(mainMenu);
        }
        catch (Exception ex)
        {
            _lastError = ex.Message;
            ModTheMewCore.Log($"[InGameMenu] MainMenu custom button inject failed: {ex.Message}");
        }
    }

    private static void InjectMainMenuCustomButtons(nint mainMenu)
    {
        if (!HasRequiredMenuTargets() || !IsReadable(mainMenu, 0x40))
            return;

        ResolveMewDirector(mainMenu);

        nint scene = *(nint*)(mainMenu + COMP_SCENE);
        nint panel = *(nint*)(mainMenu + MAIN_MENU_PANEL);
        if (!IsReadable(scene, 0x4E0) || !IsReadable(panel, 0x60))
            return;

        SsoStdString keyStr;
        InitSsoAscii(&keyStr, "btn_play"u8);
        nint btnPlay = ((delegate* unmanaged[Cdecl]<nint, SsoStdString*, byte, nint>)
            GameResolver.MenuPanelGetButton)(panel, &keyStr, 1);
        if (!IsReadable(btnPlay, 0x308))
            return;

        _lastTitleMenuScene = scene;
        _lastTitleAnchorBtn = btnPlay;
        _lastTitlePanel = panel;
        InjectCustomButtonsForScene("MainMenu", scene, btnPlay, slotOffset: 0);
    }

    // ── 3. PauseMenu Sidebar Custom Button Hook (`pb_abandon` anchor) ─

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void PauseSetupSidebarDetour(nint pauseMenu, byte animate)
    {
        RecordGameThread();
        ((delegate* unmanaged[Cdecl]<nint, byte, void>)_origPauseSetupSidebar)(pauseMenu, animate);
        try
        {
            InjectPauseMenuCustomButtons(pauseMenu);
        }
        catch (Exception ex)
        {
            _lastError = ex.Message;
            ModTheMewCore.Log($"[InGameMenu] PauseMenu custom button inject failed: {ex.Message}");
        }
    }

    private static nint ResolvePauseMenuAnchorButton(nint panel)
    {
        // PauseMenu2 sidebar grows downward (+Y): pb_resume (183), pb_settings (283), pb_menu (383),
        // pb_quit (483), pb_abandon (583, hidden outside adventures e.g. TacticsTest/VS Battle).
        // Anchor off the lowest *visible* button so stacked custom buttons (e.g. Surrender + Leave VS Match)
        // land cleanly below the visible sidebar without overlapping pb_quit/pb_menu.
        nint fallback = 0;
        ReadOnlySpan<byte> b1 = "pb_abandon"u8;
        ReadOnlySpan<byte> b2 = "pb_quit"u8;
        ReadOnlySpan<byte> b3 = "pb_menu"u8;
        ReadOnlySpan<byte> b4 = "pb_settings"u8;
        ReadOnlySpan<byte> b5 = "pb_resume"u8;

        for (int pass = 0; pass < 5; pass++)
        {
            ReadOnlySpan<byte> key = pass switch
            {
                0 => b1,
                1 => b2,
                2 => b3,
                3 => b4,
                _ => b5,
            };
            SsoStdString keyStr;
            InitSsoAscii(&keyStr, key);
            nint btn = ((delegate* unmanaged[Cdecl]<nint, SsoStdString*, byte, nint>)
                GameResolver.MenuPanelGetButton)(panel, &keyStr, 1);
            if (!IsReadable(btn, 0x308)) continue;
            if (fallback == 0) fallback = btn;

            nint clip = *(nint*)(btn + BTN_CLIP);
            if (IsReadable(clip, 0x20) && (*(byte*)(clip + DO_FLAGS) & 0x20) != 0)
                return btn;
        }
        return fallback;
    }

    private static void InjectPauseMenuCustomButtons(nint pauseMenu)
    {
        if (!HasRequiredMenuTargets() || !IsReadable(pauseMenu, 0x50))
            return;

        ResolveMewDirector(pauseMenu);

        nint panel = *(nint*)(pauseMenu + PAUSE_MENU_MAIN_PANEL);
        nint pauseScene = *(nint*)(pauseMenu + COMP_SCENE);
        if (!IsReadable(panel, 0x60) || !IsReadable(pauseScene, 0x4E0))
            return;

        nint anchorBtn = ResolvePauseMenuAnchorButton(panel);
        if (!IsReadable(anchorBtn, 0x308))
            return;

        _lastPauseScene = pauseScene;
        _lastPauseAnchorBtn = anchorBtn;
        _lastPausePanel = panel;
        InjectCustomButtonsForScene("PauseMenu", pauseScene, anchorBtn);
    }

    // ── 4. Generic SWF Button Cloner for CoreMenuRegistry Entries ────

    private static void InjectCustomButtonsForScene(string sceneName, nint scene, nint anchorBtn, int slotOffset = 0)
    {
        if (!HasRequiredMenuTargets() || !IsReadable(scene, 0x4E0) || !IsReadable(anchorBtn, 0x308))
            return;

        var pending = CoreMenuRegistry.GetActionsForScene(sceneName);
        if (pending.Count == 0) return;

        nint anchorClip = *(nint*)(anchorBtn + BTN_CLIP);
        if (!IsReadable(anchorClip, 0xF0)) return;
        nint parentContainer = *(nint*)(anchorClip + DO_PARENT);
        nint mcData = *(nint*)(anchorClip + MC_MCDATA);
        if (!IsReadable(parentContainer, 0xD0) || !IsReadable(mcData, 0x10)) return;

        byte* fakeDefSprite = stackalloc byte[0x140];
        bool anyNew = false;

        // Detect native "<anchorName>_H" hover-target sibling (e.g., MainMenu "btn_play_H" at +56px right)
        // so cloned buttons get the exact same native Button::prerender hover slide/color tween!
        nint anchorHoverClip = FindHoverTargetSibling(parentContainer, anchorClip);
        float anchorTx = *(float*)(anchorClip + DO_TRANSLATE_X);
        float anchorTy = *(float*)(anchorClip + DO_TRANSLATE_Y);

        for (int i = 0; i < pending.Count; i++)
        {
            var entry = pending[i];
            ulong tag = TAG_CUSTOM_BASE | (uint)entry.NumericId;
            if (entry.InjectedScene == scene &&
                IsReadable(entry.InjectedBtn, BTN_STRUCT_SIZE) &&
                *(byte*)(entry.InjectedBtn + COMP_DELETED) == 0 &&
                *(ulong*)(entry.InjectedBtn + BTN_USERDATA) == tag)
            {
                // Keep label synced in-place if a plugin/mod updated the registered action's label
                SetButtonWideLabel(entry.InjectedBtn, entry.Label);
                continue;
            }

            NativeMemory.Clear(fakeDefSprite, 0x140);
            *(nint*)(fakeDefSprite + DEFSPRITE_MCDATA_MERGED) = mcData;

            // Allocate an authentic 0xF0-byte MovieClip* via DefineSprite::createDisplayObject
            nint newClip = ((delegate* unmanaged[Cdecl]<nint, nint>)
                GameResolver.DefineSpriteCreateDisplayObject)((nint)fakeDefSprite);
            if (!IsReadable(newClip, 0xF0)) continue;

            float deltaX = 0.0f;
            float deltaY;
            if (string.Equals(sceneName, "PauseMenu", StringComparison.Ordinal))
            {
                // PauseMenu2 sidebar grows downward (+Y, 100px native spacing). Stack custom buttons
                // cleanly below the lowest visible native button (+84px steps), wrapping into a right
                // sibling column only if a slot would clip past the bottom of the 720p stage.
                float candidateY = anchorTy + 84.0f * (slotOffset + i + 1);
                if (candidateY <= 675.0f)
                {
                    deltaY = candidateY - anchorTy;
                }
                else
                {
                    int overflowIdx = Math.Max(0, (int)Math.Floor((candidateY - 675.0f) / 84.0f));
                    deltaX = 344.0f;
                    deltaY = (183.4f + 92.0f * overflowIdx) - anchorTy;
                }
            }
            else if (string.Equals(sceneName, "House", StringComparison.Ordinal))
            {
                // House `End Day` sits near the top edge (y ~ 60px); stack custom buttons downward (+Y)
                // so they stay cleanly inside the viewport rather than clipping behind the top bar.
                deltaY = 67.0f * (slotOffset + i + 1);
            }
            else
            {
                // MainMenu `btn_play` sits in the lower-left stack; grow upward (-Y).
                deltaY = -67.0f * (slotOffset + i + 1);
            }
            string clipName = $"mtm_btn_{entry.NumericId}";

            byte srcFlags = *(byte*)(anchorClip + DO_FLAGS);
            *(byte*)(newClip + DO_FLAGS) = (byte)((*(byte*)(newClip + DO_FLAGS) & ~0x63) | (srcFlags & 0x63) | 0x20);
            *(byte*)(newClip + DO_BLENDMODE) = *(byte*)(anchorClip + DO_BLENDMODE);
            *(int*)(newClip + DO_CLIPDEPTH) = *(int*)(anchorClip + DO_CLIPDEPTH);
            *(nint*)(newClip + DO_NAME_PTR) = GetOrAllocPermanentAsciiPtr(clipName);
            Buffer.MemoryCopy((void*)(anchorClip + DO_RAWBOUNDS), (void*)(newClip + DO_RAWBOUNDS), 0x48, 0x48);
            *(float*)(newClip + DO_TRANSLATE_X) = anchorTx + deltaX;
            *(float*)(newClip + DO_TRANSLATE_Y) = anchorTy + deltaY;

            // If anchor had a "<name>_H" hover-target sibling (e.g., MainMenu btn_play_H), clone a
            // matching hidden "<clipName>_H" sibling at the exact same relative offset so Button::prerender
            // tweens our button's Matrix3x2 and ColorTransform identically to native Play/Options/Quit.
            bool clonedHoverTarget = false;
            if (IsReadable(anchorHoverClip, 0xF0))
            {
                nint hoverMcData = *(nint*)(anchorHoverClip + MC_MCDATA);
                if (IsReadable(hoverMcData, 0x10))
                {
                    NativeMemory.Clear(fakeDefSprite, 0x140);
                    *(nint*)(fakeDefSprite + DEFSPRITE_MCDATA_MERGED) = hoverMcData;
                    nint hoverClip = ((delegate* unmanaged[Cdecl]<nint, nint>)
                        GameResolver.DefineSpriteCreateDisplayObject)((nint)fakeDefSprite);
                    if (IsReadable(hoverClip, 0xF0))
                    {
                        *(byte*)(hoverClip + DO_FLAGS) = (byte)(*(byte*)(hoverClip + DO_FLAGS) & 0x9F); // hidden
                        *(byte*)(hoverClip + DO_BLENDMODE) = *(byte*)(anchorHoverClip + DO_BLENDMODE);
                        *(int*)(hoverClip + DO_CLIPDEPTH) = *(int*)(anchorHoverClip + DO_CLIPDEPTH);
                        *(nint*)(hoverClip + DO_NAME_PTR) = GetOrAllocPermanentAsciiPtr(clipName + "_H");
                        Buffer.MemoryCopy((void*)(anchorHoverClip + DO_RAWBOUNDS), (void*)(hoverClip + DO_RAWBOUNDS), 0x48, 0x48);
                        *(float*)(hoverClip + DO_TRANSLATE_X) = *(float*)(anchorHoverClip + DO_TRANSLATE_X) + deltaX;
                        *(float*)(hoverClip + DO_TRANSLATE_Y) = *(float*)(anchorHoverClip + DO_TRANSLATE_Y) + deltaY;
                        ((delegate* unmanaged[Cdecl]<nint, nint, byte, void>)
                            GameResolver.DisplayObjectContainerAddChild)(parentContainer, hoverClip, 0);
                        clonedHoverTarget = true;
                    }
                }
            }

            ((delegate* unmanaged[Cdecl]<nint, nint, byte, void>)
                GameResolver.DisplayObjectContainerAddChild)(parentContainer, newClip, 1);

            nint ent = ((delegate* unmanaged[Cdecl]<nint, nint>)GameResolver.SceneCreateEntity)(scene);
            if (!IsReadable(ent, 0x30)) continue;

            nint clipArg = newClip;
            nint nullCb = 0;
            nint newBtn = ((delegate* unmanaged[Cdecl]<nint, nint, nint*, nint*, nint>)
                GameResolver.SceneCreateButtonBare)(scene, ent, &clipArg, &nullCb);
            if (!IsReadable(newBtn, BTN_STRUCT_SIZE)) continue;

            // Mirror all native Button animation, hover tween, stateframe, cursor, and FMOD SFX fields
            CopyButtonAnimationFields(anchorBtn, newBtn, sceneName, clonedHoverTarget);

            // Preserve Title Case / caller label verbatim and reset state trackers so the next
            // Button::update + Button::prerender plays the idle "up" animation and caches orig_matrix.
            SetButtonWideLabel(newBtn, entry.Label);
            *(byte*)(newBtn + BTN_CACHED_ORIG_MATRIX) = 0;
            *(byte*)(newBtn + BTN_SEMI_DISABLED) = 0;
            *(int*)(newBtn + BTN_STATE) = BTN_STATE_UP;
            *(int*)(newBtn + BTN_PREV_STATE) = BTN_STATE_UNSET;
            *(int*)(newBtn + BTN_PREV_PLAYED_STATE) = BTN_STATE_UNSET;
            *(ulong*)(newBtn + BTN_USERDATA) = tag;

            // Match anchor clip's playing bit (e.g., House animated buttons that set DO_FLAGS2 |= 0x02)
            byte anchorFlags2 = *(byte*)(anchorClip + DO_FLAGS2);
            if ((anchorFlags2 & 0x02) != 0)
                *(byte*)(newClip + DO_FLAGS2) |= 0x02;

            UiAutomation.RegisterSyntheticButton(newBtn, entry.Label);
            entry.InjectedScene = scene;
            entry.InjectedBtn = newBtn;
            anyNew = true;
            ModTheMewCore.Log(
                $"[InGameMenu] Injected custom button #{entry.NumericId} '{entry.Label}' on {sceneName} " +
                $"(owner={entry.OwnerMod}, hoverSibling={clonedHoverTarget}, hoverScale={*(double*)(newBtn + BTN_HOVER_SCALE):0.##}, " +
                $"gotoPlay={*(byte*)(newBtn + BTN_GOTO_AND_PLAY_MODE)})");
        }

        if (anyNew)
        {
            nint bm = *(nint*)(anchorBtn + BTN_MANAGER);
            if (!IsReadable(bm, 0x40))
            {
                nint panelFallback = sceneName switch
                {
                    "MainMenu" => _lastTitlePanel,
                    "PauseMenu" => _lastPausePanel,
                    _ => 0,
                };
                if (IsReadable(panelFallback + MENU_PANEL_BMANAGER, 8))
                    bm = *(nint*)(panelFallback + MENU_PANEL_BMANAGER);
            }
            if (IsReadable(bm, 0x40) && GameResolver.ButtonManagerGenerateNav != 0)
            {
                ((delegate* unmanaged[Cdecl]<nint, double, void>)
                    GameResolver.ButtonManagerGenerateNav)(bm, 0.0);
            }
        }
    }

    // ── 5. Button::Click Dispatcher (FMOD SFX + Non-Leaking Guard) ───

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void ButtonClickDetour(nint thisBtn, byte force)
    {
        RecordGameThread();

        ulong tag = IsReadable(thisBtn, BTN_STRUCT_SIZE) ? *(ulong*)(thisBtn + BTN_USERDATA) : 0;
        ulong tagPrefix = tag & TAG_CUSTOM_MASK;
        if (tagPrefix == TAG_CUSTOM_BASE || tagPrefix == TAG_SWF_UI_BASE)
        {
            bool wasDisabled = (*(byte*)(thisBtn + BTN_SEMI_DISABLED) != 0) ||
                               (*(int*)(thisBtn + BTN_STATE) == BTN_STATE_DISABLED);

            // Temporarily mask onclick._Impl* (+0xF0) so _origButtonClick plays native FMOD click SFX and
            // enforces cooldown/enabled checks without firing a stray lambda or leaking std::function.
            nint savedImpl = *(nint*)(thisBtn + BTN_ONCLICK_IMPL);
            *(nint*)(thisBtn + BTN_ONCLICK_IMPL) = 0;
            try
            {
                ((delegate* unmanaged[Cdecl]<nint, byte, void>)_origButtonClick)(thisBtn, force);
            }
            finally
            {
                *(nint*)(thisBtn + BTN_ONCLICK_IMPL) = savedImpl;
            }

            if (!wasDisabled || force != 0)
            {
                int customId = (int)(tag & 0xFFFFFFFFUL);
                if (tagPrefix == TAG_CUSTOM_BASE)
                    CoreMenuRegistry.TryInvokeByNumericId(customId);
                else
                    NativeSwfUi.TryInvokeButtonById(customId);
            }
            return;
        }

        if (tagPrefix == TAG_SWF_PASSTHROUGH)
        {
            bool wasDisabled = (*(byte*)(thisBtn + BTN_SEMI_DISABLED) != 0) ||
                               (*(int*)(thisBtn + BTN_STATE) == BTN_STATE_DISABLED);

            // Preserve native onclick._Impl* (+0xF0) so engine modals such as YesNoPrompt::Close
            // play their native close animation, unpause every scene in YesNoPrompt.paused_scenes
            // (Scene+0x4D8 = 0), pop the VirtualMouse cursor stack, and mark YesNoPrompt deleted.
            ((delegate* unmanaged[Cdecl]<nint, byte, void>)_origButtonClick)(thisBtn, force);

            if (!wasDisabled || force != 0)
            {
                int customId = (int)(tag & 0xFFFFFFFFUL);
                NativeSwfUi.TryInvokePassThroughButtonById(customId, thisBtn, force != 0);
            }
            return;
        }

        ((delegate* unmanaged[Cdecl]<nint, byte, void>)_origButtonClick)(thisBtn, force);
    }

    // ── Internal Native Call & Safety Helpers ────────────────────────

    /// <summary>
    /// Allocate and cache a permanent null-terminated ASCII C string for `DisplayObject+0x48`
    /// (non-owned pointer in Glaiel's SWF runtime — never freed by `DisplayObject::~DisplayObject`).
    /// </summary>
    internal static nint GetOrAllocPermanentAsciiPtr(string ascii)
    {
        if (string.IsNullOrEmpty(ascii)) return 0;
        lock (_nameCacheLock)
        {
            if (_permanentAsciiNames.TryGetValue(ascii, out nint ptr))
                return ptr;
            ptr = Marshal.StringToHGlobalAnsi(ascii);
            _permanentAsciiNames[ascii] = ptr;
            return ptr;
        }
    }

    private static nint FindHoverTargetSibling(nint parentContainer, nint anchorClip)
    {
        if (!IsReadable(parentContainer, 0xD0) || !IsReadable(anchorClip, 0x50))
            return 0;

        nint namePtr = *(nint*)(anchorClip + DO_NAME_PTR);
        if (!IsReadable(namePtr, 2))
            return 0;

        string? anchorName = Marshal.PtrToStringAnsi(namePtr);
        if (string.IsNullOrWhiteSpace(anchorName) || anchorName.Length > 60)
            return 0;

        string hoverName = anchorName + "_H";
        byte[] utf8 = System.Text.Encoding.ASCII.GetBytes(hoverName);
        if (utf8.Length == 0) return 0;

        // Prefer DisplayObjectContainer::findDirectChild (exact sibling lookup used by Button::prerender)
        nint findDirect = GameResolver.DisplayObjectContainerFindDirect;
        if (findDirect != 0)
        {
            nint result = CallFindChildByValue(parentContainer, utf8, findDirect, hasRecursiveFlag: false);
            if (IsReadable(result, 0xF0)) return result;
        }

        nint findChild = GameResolver.DisplayObjectContainerFindChild;
        if (findChild != 0)
        {
            nint result = CallFindChildByValue(parentContainer, utf8, findChild, hasRecursiveFlag: true);
            if (IsReadable(result, 0xF0)) return result;
        }

        return 0;
    }

    private static nint CallFindChildByValue(nint container, byte[] asciiBytes, nint fnAddr, bool hasRecursiveFlag)
    {
        if (container == 0 || fnAddr == 0 || asciiBytes.Length == 0) return 0;

        SsoStdString s = default;
        if (asciiBytes.Length <= 15)
        {
            InitSsoAscii(&s, asciiBytes);
        }
        else
        {
            nint allocFn = GameResolver.CatDataAlloc;
            if (allocFn == 0) return 0;
            int cap = asciiBytes.Length | 15;
            nint buf = ((delegate* unmanaged[Cdecl]<nuint, nint>)allocFn)((nuint)(cap + 1));
            if (buf == 0) return 0;
            Marshal.Copy(asciiBytes, 0, buf, asciiBytes.Length);
            *(byte*)(buf + asciiBytes.Length) = 0;
            *(nint*)&s = buf;
            s.Size = (ulong)asciiBytes.Length;
            s.Cap = (ulong)cap;
        }

        // Callee takes std::string BY VALUE and destroys it via _Tidy_deallocate
        if (hasRecursiveFlag)
            return ((delegate* unmanaged[Cdecl]<nint, SsoStdString*, byte, nint>)fnAddr)(container, &s, 0);
        return ((delegate* unmanaged[Cdecl]<nint, SsoStdString*, nint>)fnAddr)(container, &s);
    }

    private static void CopyButtonAnimationFields(nint anchorBtn, nint newBtn, string sceneName, bool hasHoverSibling)
    {
        if (!IsReadable(anchorBtn, BTN_STRUCT_SIZE) || !IsReadable(newBtn, BTN_STRUCT_SIZE))
            return;

        *(int*)(newBtn + BTN_PANEL)                = *(int*)(anchorBtn + BTN_PANEL);
        *(byte*)(newBtn + BTN_TRIGGER_ON_PRESS)    = *(byte*)(anchorBtn + BTN_TRIGGER_ON_PRESS);
        *(ulong*)(newBtn + BTN_CENTER_OFFSET_X)    = *(ulong*)(anchorBtn + BTN_CENTER_OFFSET_X);
        *(ulong*)(newBtn + BTN_CENTER_OFFSET_Y)    = *(ulong*)(anchorBtn + BTN_CENTER_OFFSET_Y);
        *(byte*)(newBtn + BTN_GOTO_AND_PLAY_MODE)  = *(byte*)(anchorBtn + BTN_GOTO_AND_PLAY_MODE);
        *(byte*)(newBtn + BTN_USE_HAND_CURSOR)     = *(byte*)(anchorBtn + BTN_USE_HAND_CURSOR);
        *(byte*)(newBtn + BTN_AUTONAV)             = *(byte*)(anchorBtn + BTN_AUTONAV);
        *(nint*)(newBtn + BTN_TWEEN_CURVE_HOVER)   = *(nint*)(anchorBtn + BTN_TWEEN_CURVE_HOVER);
        *(nint*)(newBtn + BTN_TWEEN_CURVE_UNHOVER) = *(nint*)(anchorBtn + BTN_TWEEN_CURVE_UNHOVER);
        *(double*)(newBtn + BTN_TWEEN_TIME_HOVER)  = *(double*)(anchorBtn + BTN_TWEEN_TIME_HOVER);
        *(double*)(newBtn + BTN_TWEEN_TIME_UNHOVER)= *(double*)(anchorBtn + BTN_TWEEN_TIME_UNHOVER);

        double anchorHoverScale = *(double*)(anchorBtn + BTN_HOVER_SCALE);
        // When anchor lacks an _H sibling AND uses default 1.0 hover_scale, keep exact anchor value
        // (PauseMenu/House buttons play their own multi-frame "over" child MovieClip animations).
        *(double*)(newBtn + BTN_HOVER_SCALE) = hasHoverSibling
            ? anchorHoverScale
            : (anchorHoverScale > 0.01 && anchorHoverScale < 5.0 ? anchorHoverScale : 1.0);

        // Copy all 6 per-state SWF frame labels (`stateframes[0..5]` at +0x300, stride 0x20)
        if (GameResolver.StdStringAssign != 0)
        {
            for (int st = 0; st < 6; st++)
            {
                string sf = GameData.ReadGString(anchorBtn + BTN_STATEFRAMES + st * 0x20);
                if (!string.IsNullOrEmpty(sf))
                {
                    byte[] bytes = System.Text.Encoding.UTF8.GetBytes(sf);
                    fixed (byte* pSf = bytes)
                    {
                        ((delegate* unmanaged[Cdecl]<nint, byte*, nuint, nint>)GameResolver.StdStringAssign)(
                            newBtn + BTN_STATEFRAMES + st * 0x20, pSf, (nuint)bytes.Length);
                    }
                }
            }

            // Copy scene-authentic FMOD sound prefix (`<prefix>_Hover`, `<prefix>_Press`, `<prefix>_Click`)
            string sfxName = GameData.ReadGString(anchorBtn + BTN_SOUND_PREFIX);
            if (string.IsNullOrWhiteSpace(sfxName))
            {
                sfxName = sceneName switch
                {
                    "House" => "EndDay_Sign",
                    "PauseMenu" => "Button_PauseMenu_Resume",
                    _ => "MainMenu_Button_Play",
                };
            }
            byte[] sfxBytes = System.Text.Encoding.UTF8.GetBytes(sfxName);
            fixed (byte* pSfx = sfxBytes)
            {
                ((delegate* unmanaged[Cdecl]<nint, byte*, nuint, nint>)GameResolver.StdStringAssign)(
                    newBtn + BTN_SOUND_PREFIX, pSfx, (nuint)sfxBytes.Length);
            }
        }
    }

    private static void RecordGameThread() => CoreThread.RecordGameThread();

    private static bool IsReadable(nint addr, int size)
        => addr != 0 && ModTheMewCore.IsReadablePub(addr, size);

    private static bool HasRequiredMenuTargets()
        => GameResolver.MenuPanelGetButton != 0 &&
           GameResolver.DefineSpriteCreateDisplayObject != 0 &&
           GameResolver.DisplayObjectContainerAddChild != 0 &&
           GameResolver.SceneCreateEntity != 0 &&
           GameResolver.SceneCreateButtonBare != 0 &&
           GameResolver.ButtonFixLabel != 0 &&
           GameResolver.StdStringAssign != 0 &&
           GameResolver.StdWStringAssign != 0;

    private static void InitSsoAscii(SsoStdString* dst, ReadOnlySpan<byte> ascii)
    {
        int len = Math.Min(ascii.Length, 15);
        for (int i = 0; i < 16; i++) dst->Buf[i] = 0;
        for (int i = 0; i < len; i++) dst->Buf[i] = ascii[i];
        dst->Size = (ulong)len;
        dst->Cap = 15; // SSO capacity (15): callee _Tidy_deallocate never calls operator delete
    }

    private static void SetButtonWideLabel(nint btn, string text)
    {
        if (!IsReadable(btn, 0x308) || GameResolver.StdWStringAssign == 0 || GameResolver.ButtonFixLabel == 0)
            return;

        fixed (char* pWide = text)
        {
            ((delegate* unmanaged[Cdecl]<nint, char*, nuint, nint>)
                GameResolver.StdWStringAssign)(btn + BTN_LABEL_W, pWide, (nuint)text.Length);
        }
        ((delegate* unmanaged[Cdecl]<nint, void>)GameResolver.ButtonFixLabel)(btn);
    }

    private static nint ResolveMewDirector(nint anyComponent)
        => CoreThread.ResolveMewDirector(anyComponent);

    private static nint GetFirstSceneComponent(nint scene, int typeId)
    {
        if (!IsReadable(scene, SCENE_COMP_LISTS + 8) || typeId < 0)
            return 0;

        nint lists = *(nint*)(scene + SCENE_COMP_LISTS);
        if (lists == 0)
            return 0;

        nint slot = lists + typeId * 0x10;
        if (!IsReadable(slot, 0x10))
            return 0;

        int count = *(int*)(slot + 0x04);
        nint items = *(nint*)(slot + 0x08);
        if (count <= 0 || items == 0 || !IsReadable(items, 8))
            return 0;

        return *(nint*)items;
    }

    private static nint GetActiveScene(nint director, ReadOnlySpan<byte> name)
    {
        nint fnAddr = GameResolver.DirectorGetActiveScene;
        if (fnAddr == 0 || !IsReadable(director, 0x30))
            return 0;

        SsoStdString s;
        InitSsoAscii(&s, name);
        return ((delegate* unmanaged[Cdecl]<nint, SsoStdString*, nint>)fnAddr)(director, &s);
    }
}
