using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using MoonSharp.Interpreter;

namespace ModTheMew;

/// <summary>
/// Built-In Native In-Game "VERSUS / CO-OP" Menu &amp; Zero-`-dev_mode` Battle Arena Launcher.
///
/// Implements Option A from `docs/re_builtin_menu_targets.md` with zero hardcoded RVAs:
///   1. Title Screen (`MainMenu::init` post-hook): clones `btn_play`'s MovieClip via
///      `DefineSprite::createDisplayObject`, positions it 67.0 px above `PLAY` inside `btn_play`'s
///      1-frame row wrapper, creates a native `Entity` + `Button` labeled `L"VERSUS / CO-OP"`, copies
///      hover curve + `"MainMenu_Button_Play"` FMOD SFX prefix, stamps `userdata = "MTM_VS01"`,
///      registers `"VERSUS / CO-OP"` with `UiAutomation`, and rebuilds gamepad/keyboard focus nav.
///   2. House &amp; VS Battle Pause Menu (`PauseMenu::SetupMainSidebar` post-hook): repurposes hidden
///      `pb_abandon` (`current_act == 0`) as `"VERSUS / CO-OP"` (`MTM_VS01`) in House, or
///      `"LEAVE VS MATCH"` (`MTM_VSEX`) inside a ModTheMew VS Battle.
///   3. Click Interception (`Button::Click` detour): masks &amp; restores `onclick._Impl*` (`btn + 0xF0`)
///      across `_origButtonClick` so authentic FMOD click SFX plays without invoking `AbandonRun` or
///      leaking `std::function`, then triggers `OpenVsArenaFromMenu()` or `LeaveVsArenaToOrigin()`.
///   4. Zero-`-dev_mode` Battle Arena Launcher &amp; Save-Isolated Return: sets `md->combat_debug = 1`
///      (`+0x780`) AND `md->combat_debug_nocats = 1` (`+0x781`), keeps `debug_mode = 0` (`+0x78D`),
///      `current_act = 0`, `savescum_flag_on_quit = 0`, `savescum_took_action = 0`, suspends origin
///      scene (`"MainMenu"` or `"House"`), creates a clean 0-cat 10x10 `"Battle"` scene via
///      `TacticsTest`, primes `CombatHooks` &amp; `VsArena`, and cleanly resumes origin scene on exit.
/// </summary>
public static unsafe class InGameMenu
{
    // Button::userdata (+0x218) 8-byte ASCII tags
    public const ulong TAG_VS_OPEN       = 0x4D544D5F56533031UL; // "MTM_VS01"
    public const ulong TAG_VS_EXIT       = 0x4D544D5F56534558UL; // "MTM_VSEX"
    public const ulong TAG_GAUNTLET_OPEN = 0x4D544D5F47413031UL; // "MTM_GA01"
    public const ulong TAG_CUSTOM_MASK   = 0xFFFFFFFF00000000UL;
    public const ulong TAG_CUSTOM_BASE   = 0x4D544D4300000000UL; // "MTMC" + uint32 custom button id

    private sealed class CustomButtonEntry
    {
        public int Id;
        public string Scene = "MainMenu";
        public string Label = "";
        public string OwnerMod = "";
        public Closure OnClick = null!;
        public nint InjectedScene;
        public nint InjectedBtn;
    }

    private static readonly object _customBtnLock = new();
    private static readonly List<CustomButtonEntry> _customButtons = new();
    private static int _nextCustomBtnId = 1;

    public const string LABEL_VERSUS_COOP    = "VERSUS / CO-OP";
    public const string LABEL_LEAVE_VS_MATCH = "LEAVE VS MATCH";
    public const string LABEL_GAUNTLET_MP    = "GAUNTLET / MP";

    // Verified v1.1.21239 ECS Component TypeIds (`Scene->ComponentLists[typeId]`)
    private const int TYPEID_CAMERA           = 19;
    private const int TYPEID_HOUSE            = 1094;
    private const int TYPEID_MAIN_MENU        = 1243;
    private const int TYPEID_PAUSE_MENU_SCENE = 1460;
    private const int TYPEID_TURN_CONTROL     = 2133;

    // Verified Component / Director / Scene / MewDirector / Button / SWF offsets
    private const int COMP_DELETED            = 0x0F;
    private const int COMP_SCENE              = 0x20;
    private const int COMP_DIRECTOR           = 0x28;

    private const int APP_FROM_DIRECTOR_DISP  = 0x180;
    private const int APP_SOFT_RESET_REQ      = 0xDA0;

    private const int DIRECTOR_SCENES_BEGIN   = 0x00;
    private const int DIRECTOR_SCENES_END     = 0x08;

    private const int SCENE_COMP_LISTS        = 0x18;
    private const int SCENE_NAME              = 0x4B8;
    private const int SCENE_SUSPENDED         = 0x4DA;
    private const int SCENE_DELETED           = 0x4DB;

    private const int MD_PROGRESSION          = 0x5A8;
    private const int MD_CURRENT_ACT          = 0x6DC;
    private const int MD_SAVESCUM_FLAG        = 0x710;
    private const int MD_SAVESCUM_ACTION      = 0x714;
    private const int MD_COMBAT_DEBUG         = 0x780;
    private const int MD_COMBAT_DEBUG_NOCATS  = 0x781;

    private const int PROG_DIFF_A             = 0x410;
    private const int PROG_DIFF_B             = 0x428;
    private const int PROG_DIFF_C             = 0x440;

    private const int MAIN_MENU_PANEL         = 0x38;
    private const int PAUSE_MENU_MAIN_PANEL   = 0x48;
    private const int PAUSE_SCENE_PAUSED      = 0xC0;
    private const int HOUSE_MAINCAM           = 0x58;
    private const int HOUSE_END_DAY_BUTTON    = 0xB8;
    private const int MENU_PANEL_BMANAGER     = 0x58;

    private const int BTN_CLIP                = 0x48;
    private const int BTN_DISABLED_FLAG       = 0x59;
    private const int BTN_MANAGER             = 0x90;
    private const int BTN_CENTER_OFFSET_X     = 0xA0;
    private const int BTN_CENTER_OFFSET_Y     = 0xA8;
    private const int BTN_ONCLICK_IMPL        = 0xF0;
    private const int BTN_LABEL_W             = 0x1B8;
    private const int BTN_SOUND_PREFIX        = 0x1F8;
    private const int BTN_USERDATA            = 0x218;
    private const int BTN_TWEEN_CURVE_HOVER   = 0x2C8;
    private const int BTN_TWEEN_TIME_HOVER    = 0x2D8;
    private const int BTN_STATE               = 0x2F0;
    private const int BTN_STATE_UP            = 0;
    private const int BTN_STATE_DISABLED      = 4;

    private const int DO_FLAGS                = 0x08;
    private const int DO_BLENDMODE            = 0x0B;
    private const int DO_CLIPDEPTH            = 0x18;
    private const int DO_PARENT               = 0x38;
    private const int DO_RAWBOUNDS            = 0x50;
    private const int DO_TRANSLATE_Y          = 0x74;
    private const int MC_MCDATA               = 0xD0;
    private const int DEFSPRITE_MCDATA_MERGED = 0x130;

    private static nint _origHouseInit;
    private static nint _origMainMenuInit;
    private static nint _origPauseSetupSidebar;
    private static nint _origButtonClick;

    private static volatile bool _installed;
    private static volatile int _gameThreadId;
    private static int _pumpingQueue;
    private static long _lastRetroactiveCheckMs;

    private static nint _cachedMewDirector;
    private static nint _cachedHouse;
    private static nint _lastTitleMenuScene;
    private static nint _lastTitleVsBtn;
    private static nint _lastHouseScene;
    private static nint _lastHouseGauntletBtn;

    private static volatile bool _titleButtonInjected;
    private static volatile bool _houseButtonInjected;
    private static volatile bool _pauseButtonInjected;
    private static volatile bool _vsSceneOwnedByMod;
    private static string _originSceneName = "";
    private static string _lastError = "";

    private static int _savedCurrentAct;
    private static bool _hasSavedProgression;
    private static int _savedProg410;
    private static int _savedProg428;
    private static int _savedProg440;

    private static readonly ConcurrentQueue<Action> _gameThreadQueue = new();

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
           HasRequiredLauncherTargets();

    public static bool IsOnGameThread
    {
        get
        {
            int tid = _gameThreadId;
            return tid != 0 && Environment.CurrentManagedThreadId == tid;
        }
    }

    public static bool TitleButtonInjected => _titleButtonInjected;
    public static bool HouseButtonInjected => _houseButtonInjected;
    public static bool PauseButtonInjected => _pauseButtonInjected;
    public static nint CachedHousePtr => _cachedHouse;
    public static string OriginScene => _originSceneName;
    public static string LastError => _lastError;

    // ── Lua Custom Native SWF Button Registry (`mew.ui.addButton`) ───

    public static int AddCustomButton(string scene, string label, Closure onClick, string? ownerMod = null)
    {
        if (string.IsNullOrWhiteSpace(label) || onClick == null) return 0;
        string normScene = (scene ?? "MainMenu").Trim().ToLowerInvariant() switch
        {
            "house" => "House",
            "pause" or "pausemenu" => "PauseMenu",
            _ => "MainMenu",
        };
        var entry = new CustomButtonEntry
        {
            Id = Interlocked.Increment(ref _nextCustomBtnId),
            Scene = normScene,
            Label = label.Trim(),
            OwnerMod = string.IsNullOrWhiteSpace(ownerMod) ? ModRegistry.CurrentLoadingModId : ownerMod!,
            OnClick = onClick,
        };
        lock (_customBtnLock) _customButtons.Add(entry);
        EnqueueOnGameThread(TryRetroactiveSceneButtons);
        return entry.Id;
    }

    public static bool RemoveCustomButton(int id)
    {
        CustomButtonEntry? removed = null;
        lock (_customBtnLock)
        {
            for (int i = 0; i < _customButtons.Count; i++)
            {
                if (_customButtons[i].Id == id)
                {
                    removed = _customButtons[i];
                    _customButtons.RemoveAt(i);
                    break;
                }
            }
        }
        if (removed == null) return false;
        nint btn = removed.InjectedBtn;
        if (btn != 0)
        {
            EnqueueOnGameThread(() =>
            {
                if (IsReadable(btn, 0x308) && *(byte*)(btn + COMP_DELETED) == 0)
                {
                    *(byte*)(btn + BTN_DISABLED_FLAG) = 1;
                    *(int*)(btn + BTN_STATE) = BTN_STATE_DISABLED;
                    *(ulong*)(btn + BTN_USERDATA) = 0;
                    nint clip = *(nint*)(btn + BTN_CLIP);
                    if (IsReadable(clip, 0x20))
                        *(byte*)(clip + DO_FLAGS) &= unchecked((byte)~0x20);
                    UiAutomation.UnregisterSyntheticButton(btn);
                }
            });
        }
        return true;
    }

    public static List<(int id, string scene, string label, string owner, bool injected)> ListCustomButtons()
    {
        lock (_customBtnLock)
        {
            var list = new List<(int, string, string, string, bool)>(_customButtons.Count);
            foreach (var b in _customButtons)
                list.Add((b.Id, b.Scene, b.Label, b.OwnerMod, b.InjectedBtn != 0));
            return list;
        }
    }

    public static void ClearCustomButtons()
    {
        lock (_customBtnLock) _customButtons.Clear();
    }

    public static bool HasDirector => IsReadable(ResolveMewDirectorReadOnly(), 0x790);

    public static bool IsInVsBattle
    {
        get
        {
            InspectSceneStateSafe(out _, out bool inVsBattle);
            return inVsBattle;
        }
    }

    public static string ActiveScene
    {
        get
        {
            return InspectSceneStateSafe(out _, out _);
        }
    }

    // ── Hook Installation & Main-Thread Queue ────────────────────────

    public static void Install() => InstallHooks();

    public static void InstallHooks()
    {
        if (_installed) return;
        _installed = true;

        ModTheMewCore.Log("");
        ModTheMewCore.Log("=== InGameMenu: installing built-in VS/Co-op menu & zero-dev_mode launcher hooks ===");

        // MewDirectorInit (0x3A6B90) is already hooked by ModTheMewCore and forwarded via NotifyDirectorCaptured().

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
            original = Hooker.HookPreferChain(fn.Addr, ModTheMewCore.GameBase, detour, 50, out string backend);
            ModTheMewCore.Log($"  [InGameMenu] {key,-26} hooked @ RVA 0x{fn.Rva:X} ({fn.Method}, {backend})");
        }
        catch (Exception ex)
        {
            ModTheMewCore.Log($"  [InGameMenu] {key} hook FAILED: {ex.Message}");
        }
    }

    public static void EnqueueOnGameThread(Action action)
    {
        if (action == null) return;
        _gameThreadQueue.Enqueue(action);
        // Also wake VsHooks.PumpMainThread so empty 0-button Battle scenes drain the queue on Level::update too.
        VsHooks.EnqueueMainThread(PumpGameThreadQueue);
    }

    /// <summary>
    /// Drains pending game-thread scene/menu operations. Safe to call at 60 FPS from
    /// `Button::update` (`UiAutomation.OnButtonUpdate`) and `Level::update` (`VsHooks`).
    /// </summary>
    public static void PumpGameThreadQueue()
    {
        RecordGameThread();

        if (Interlocked.CompareExchange(ref _pumpingQueue, 1, 0) != 0)
            return;

        try
        {
            // Drive 60 FPS Lua timers, hotkeys, and toast expiration cleanly on the main thread
            ModSdkExtensions.PumpMainThreadTick();

            // Late-attach resilience: throttled check every 250ms so skipping the intro cutscene
            // faster than the 106-target startup scan (or entering House) still injects native buttons.
            long nowMs = Environment.TickCount64;
            if (nowMs - _lastRetroactiveCheckMs >= 250)
            {
                _lastRetroactiveCheckMs = nowMs;
                TryRetroactiveSceneButtons();
            }

            int ran = 0;
            while (ran < 16 && _gameThreadQueue.TryDequeue(out var act))
            {
                ran++;
                try
                {
                    act();
                }
                catch (Exception ex)
                {
                    _lastError = ex.Message;
                    ModTheMewCore.Log($"[InGameMenu] Game-thread task error: {ex.Message}");
                }
            }
        }
        finally
        {
            Interlocked.Exchange(ref _pumpingQueue, 0);
        }
    }

    private static void TryRetroactiveSceneButtons()
    {
        try
        {
            nint md = ResolveMewDirector(0);
            if (!IsReadable(md, 0x40)) return;
            nint director = *(nint*)(md + COMP_DIRECTOR);
            if (!IsReadable(director, 0x30)) return;

            nint menuScene = GetActiveScene(director, "MainMenu"u8);
            if (IsReadable(menuScene, 0x4E0))
            {
                bool alreadyInjected =
                    _lastTitleMenuScene == menuScene &&
                    IsReadable(_lastTitleVsBtn, 0x308) &&
                    *(byte*)(_lastTitleVsBtn + COMP_DELETED) == 0 &&
                    *(ulong*)(_lastTitleVsBtn + BTN_USERDATA) == TAG_VS_OPEN;
                if (!alreadyInjected)
                {
                    nint mainMenu = GetFirstSceneComponent(menuScene, TYPEID_MAIN_MENU);
                    if (IsReadable(mainMenu, 0x40))
                        InjectTitleScreenVersusButton(mainMenu);
                }
                else if (IsReadable(_lastTitleVsBtn, 0x308))
                {
                    InjectCustomButtonsForScene("MainMenu", menuScene, _lastTitleVsBtn);
                }
            }

            nint houseScene = GetActiveScene(director, "House"u8);
            if (IsReadable(houseScene, 0x4E0))
            {
                bool alreadyInjected =
                    _lastHouseScene == houseScene &&
                    IsReadable(_lastHouseGauntletBtn, 0x308) &&
                    *(byte*)(_lastHouseGauntletBtn + COMP_DELETED) == 0 &&
                    *(ulong*)(_lastHouseGauntletBtn + BTN_USERDATA) == TAG_GAUNTLET_OPEN;
                if (!alreadyInjected)
                {
                    nint houseComp = GetFirstSceneComponent(houseScene, TYPEID_HOUSE);
                    if (IsReadable(houseComp, HOUSE_END_DAY_BUTTON + 8))
                    {
                        _cachedHouse = houseComp;
                        InjectHouseGauntletButton(houseComp);
                    }
                }
                else if (IsReadable(_lastHouseGauntletBtn, 0x308))
                {
                    InjectCustomButtonsForScene("House", houseScene, _lastHouseGauntletBtn);
                }
            }
        }
        catch { }
    }

    // ── 1. House Capture Detour (MewDirectorInit forwarded from ModTheMewCore) ──

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void HouseInitDetour(nint thisHouse, byte isLoad, nint saveFilePtr, byte flag)
    {
        RecordGameThread();
        ((delegate* unmanaged[Cdecl]<nint, byte, nint, byte, void>)_origHouseInit)(thisHouse, isLoad, saveFilePtr, flag);
        if (thisHouse != 0)
        {
            _cachedHouse = thisHouse;
            ResolveMewDirector(thisHouse);
            try
            {
                InjectHouseGauntletButton(thisHouse);
            }
            catch (Exception ex)
            {
                _lastError = ex.Message;
                ModTheMewCore.Log($"[InGameMenu] House button inject failed: {ex.Message}");
            }
        }
    }

    private static void InjectHouseGauntletButton(nint houseComp)
    {
        if (!HasRequiredMenuTargets() || !IsReadable(houseComp, HOUSE_END_DAY_BUTTON + 8))
            return;

        ResolveMewDirector(houseComp);

        nint scene = *(nint*)(houseComp + COMP_SCENE);
        nint endDayBtn = *(nint*)(houseComp + HOUSE_END_DAY_BUTTON);
        if (!IsReadable(scene, 0x4E0) || !IsReadable(endDayBtn, 0x308))
            return;

        if (_lastHouseScene == scene &&
            IsReadable(_lastHouseGauntletBtn, 0x308) &&
            *(byte*)(_lastHouseGauntletBtn + COMP_DELETED) == 0 &&
            *(ulong*)(_lastHouseGauntletBtn + BTN_USERDATA) == TAG_GAUNTLET_OPEN)
        {
            _houseButtonInjected = true;
            return;
        }

        nint endDayClip = *(nint*)(endDayBtn + BTN_CLIP);
        if (!IsReadable(endDayClip, 0xF0))
            return;

        nint parentContainer = *(nint*)(endDayClip + DO_PARENT);
        nint mcData = *(nint*)(endDayClip + MC_MCDATA);
        if (!IsReadable(parentContainer, 0xD0) || !IsReadable(mcData, 0x10))
            return;

        byte* fakeDefSprite = stackalloc byte[0x140];
        NativeMemory.Clear(fakeDefSprite, 0x140);
        *(nint*)(fakeDefSprite + DEFSPRITE_MCDATA_MERGED) = mcData;

        nint gClip = ((delegate* unmanaged[Cdecl]<nint, nint>)
            GameResolver.DefineSpriteCreateDisplayObject)((nint)fakeDefSprite);
        if (!IsReadable(gClip, 0xF0))
            return;

        byte srcFlags = *(byte*)(endDayClip + DO_FLAGS);
        *(byte*)(gClip + DO_FLAGS) = (byte)((*(byte*)(gClip + DO_FLAGS) & ~0x63) | (srcFlags & 0x63) | 0x20);
        *(byte*)(gClip + DO_BLENDMODE) = *(byte*)(endDayClip + DO_BLENDMODE);
        *(int*)(gClip + DO_CLIPDEPTH) = *(int*)(endDayClip + DO_CLIPDEPTH);
        Buffer.MemoryCopy((void*)(endDayClip + DO_RAWBOUNDS), (void*)(gClip + DO_RAWBOUNDS), 0x48, 0x48);
        *(float*)(gClip + DO_TRANSLATE_Y) = *(float*)(endDayClip + DO_TRANSLATE_Y) - 67.0f;

        ((delegate* unmanaged[Cdecl]<nint, nint, byte, void>)
            GameResolver.DisplayObjectContainerAddChild)(parentContainer, gClip, 1);

        nint ent = ((delegate* unmanaged[Cdecl]<nint, nint>)GameResolver.SceneCreateEntity)(scene);
        if (!IsReadable(ent, 0x30))
            return;

        nint clipArg = gClip;
        nint nullCb = 0;
        nint gBtn = ((delegate* unmanaged[Cdecl]<nint, nint, nint*, nint*, nint>)
            GameResolver.SceneCreateButtonBare)(scene, ent, &clipArg, &nullCb);
        if (!IsReadable(gBtn, 0x308))
            return;

        SetButtonWideLabel(gBtn, LABEL_GAUNTLET_MP);
        *(ulong*)(gBtn + BTN_CENTER_OFFSET_X)   = *(ulong*)(endDayBtn + BTN_CENTER_OFFSET_X);
        *(ulong*)(gBtn + BTN_CENTER_OFFSET_Y)   = *(ulong*)(endDayBtn + BTN_CENTER_OFFSET_Y);
        *(nint*)(gBtn + BTN_TWEEN_CURVE_HOVER)  = *(nint*)(endDayBtn + BTN_TWEEN_CURVE_HOVER);
        *(double*)(gBtn + BTN_TWEEN_TIME_HOVER) = *(double*)(endDayBtn + BTN_TWEEN_TIME_HOVER);

        ReadOnlySpan<byte> sfx = "MainMenu_Button_Play"u8;
        fixed (byte* pSfx = sfx)
        {
            ((delegate* unmanaged[Cdecl]<nint, byte*, nuint, nint>)
                GameResolver.StdStringAssign)(gBtn + BTN_SOUND_PREFIX, pSfx, (nuint)sfx.Length);
        }

        *(byte*)(gBtn + BTN_DISABLED_FLAG) = 0;
        *(int*)(gBtn + BTN_STATE) = BTN_STATE_UP;
        *(ulong*)(gBtn + BTN_USERDATA) = TAG_GAUNTLET_OPEN;

        UiAutomation.RegisterSyntheticButton(gBtn, LABEL_GAUNTLET_MP);

        nint bm = *(nint*)(gBtn + BTN_MANAGER);
        if (IsReadable(bm, 0x40) && GameResolver.ButtonManagerGenerateNav != 0)
        {
            ((delegate* unmanaged[Cdecl]<nint, double, void>)
                GameResolver.ButtonManagerGenerateNav)(bm, 0.0);
        }

        _lastHouseScene = scene;
        _lastHouseGauntletBtn = gBtn;
        _houseButtonInjected = true;
        ModTheMewCore.Log($"[InGameMenu] Injected native '{LABEL_GAUNTLET_MP}' button on House (btn=0x{gBtn:X}, clip=0x{gClip:X})");
        InjectCustomButtonsForScene("House", scene, gBtn);
    }

    private static void InjectCustomButtonsForScene(string sceneName, nint scene, nint anchorBtn)
    {
        if (!HasRequiredMenuTargets() || !IsReadable(scene, 0x4E0) || !IsReadable(anchorBtn, 0x308))
            return;

        List<CustomButtonEntry> pending;
        lock (_customBtnLock)
        {
            if (_customButtons.Count == 0) return;
            pending = new List<CustomButtonEntry>();
            foreach (var b in _customButtons)
            {
                if (string.Equals(b.Scene, sceneName, StringComparison.OrdinalIgnoreCase))
                    pending.Add(b);
            }
        }
        if (pending.Count == 0) return;

        nint anchorClip = *(nint*)(anchorBtn + BTN_CLIP);
        if (!IsReadable(anchorClip, 0xF0)) return;
        nint parentContainer = *(nint*)(anchorClip + DO_PARENT);
        nint mcData = *(nint*)(anchorClip + MC_MCDATA);
        if (!IsReadable(parentContainer, 0xD0) || !IsReadable(mcData, 0x10)) return;

        byte* fakeDefSprite = stackalloc byte[0x140];
        bool anyNew = false;
        for (int i = 0; i < pending.Count; i++)
        {
            var entry = pending[i];
            ulong tag = TAG_CUSTOM_BASE | (uint)entry.Id;
            if (entry.InjectedScene == scene &&
                IsReadable(entry.InjectedBtn, 0x308) &&
                *(byte*)(entry.InjectedBtn + COMP_DELETED) == 0 &&
                *(ulong*)(entry.InjectedBtn + BTN_USERDATA) == tag)
            {
                continue;
            }

            NativeMemory.Clear(fakeDefSprite, 0x140);
            *(nint*)(fakeDefSprite + DEFSPRITE_MCDATA_MERGED) = mcData;

            nint newClip = ((delegate* unmanaged[Cdecl]<nint, nint>)
                GameResolver.DefineSpriteCreateDisplayObject)((nint)fakeDefSprite);
            if (!IsReadable(newClip, 0xF0)) continue;

            byte srcFlags = *(byte*)(anchorClip + DO_FLAGS);
            *(byte*)(newClip + DO_FLAGS) = (byte)((*(byte*)(newClip + DO_FLAGS) & ~0x63) | (srcFlags & 0x63) | 0x20);
            *(byte*)(newClip + DO_BLENDMODE) = *(byte*)(anchorClip + DO_BLENDMODE);
            *(int*)(newClip + DO_CLIPDEPTH) = *(int*)(anchorClip + DO_CLIPDEPTH);
            Buffer.MemoryCopy((void*)(anchorClip + DO_RAWBOUNDS), (void*)(newClip + DO_RAWBOUNDS), 0x48, 0x48);
            *(float*)(newClip + DO_TRANSLATE_Y) = *(float*)(anchorClip + DO_TRANSLATE_Y) - 67.0f * (i + 1);

            ((delegate* unmanaged[Cdecl]<nint, nint, byte, void>)
                GameResolver.DisplayObjectContainerAddChild)(parentContainer, newClip, 1);

            nint ent = ((delegate* unmanaged[Cdecl]<nint, nint>)GameResolver.SceneCreateEntity)(scene);
            if (!IsReadable(ent, 0x30)) continue;

            nint clipArg = newClip;
            nint nullCb = 0;
            nint newBtn = ((delegate* unmanaged[Cdecl]<nint, nint, nint*, nint*, nint>)
                GameResolver.SceneCreateButtonBare)(scene, ent, &clipArg, &nullCb);
            if (!IsReadable(newBtn, 0x308)) continue;

            SetButtonWideLabel(newBtn, entry.Label);
            *(ulong*)(newBtn + BTN_CENTER_OFFSET_X)   = *(ulong*)(anchorBtn + BTN_CENTER_OFFSET_X);
            *(ulong*)(newBtn + BTN_CENTER_OFFSET_Y)   = *(ulong*)(anchorBtn + BTN_CENTER_OFFSET_Y);
            *(nint*)(newBtn + BTN_TWEEN_CURVE_HOVER)  = *(nint*)(anchorBtn + BTN_TWEEN_CURVE_HOVER);
            *(double*)(newBtn + BTN_TWEEN_TIME_HOVER) = *(double*)(anchorBtn + BTN_TWEEN_TIME_HOVER);

            ReadOnlySpan<byte> sfx = "MainMenu_Button_Play"u8;
            fixed (byte* pSfx = sfx)
            {
                ((delegate* unmanaged[Cdecl]<nint, byte*, nuint, nint>)
                    GameResolver.StdStringAssign)(newBtn + BTN_SOUND_PREFIX, pSfx, (nuint)sfx.Length);
            }

            *(byte*)(newBtn + BTN_DISABLED_FLAG) = 0;
            *(int*)(newBtn + BTN_STATE) = BTN_STATE_UP;
            *(ulong*)(newBtn + BTN_USERDATA) = tag;

            UiAutomation.RegisterSyntheticButton(newBtn, entry.Label);
            entry.InjectedScene = scene;
            entry.InjectedBtn = newBtn;
            anyNew = true;
            ModTheMewCore.Log($"[InGameMenu] Injected custom Lua button #{entry.Id} '{entry.Label}' on {sceneName} (owner={entry.OwnerMod})");
        }

        if (anyNew)
        {
            nint bm = *(nint*)(anchorBtn + BTN_MANAGER);
            if (IsReadable(bm, 0x40) && GameResolver.ButtonManagerGenerateNav != 0)
            {
                ((delegate* unmanaged[Cdecl]<nint, double, void>)
                    GameResolver.ButtonManagerGenerateNav)(bm, 0.0);
            }
        }
    }

    public static void TryCaptureDirectorFromComponent(nint anyComponent)
    {
        if (anyComponent == 0) return;
        if (ResolveMewDirectorReadOnly() != 0) return;
        ResolveMewDirector(anyComponent);
    }

    // ── 2. Title Screen Native "VERSUS / CO-OP" Button Cloner ────────

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void MainMenuInitDetour(nint mainMenu)
    {
        RecordGameThread();
        ((delegate* unmanaged[Cdecl]<nint, void>)_origMainMenuInit)(mainMenu);
        try
        {
            InjectTitleScreenVersusButton(mainMenu);
        }
        catch (Exception ex)
        {
            _lastError = ex.Message;
            ModTheMewCore.Log($"[InGameMenu] TitleScreen inject failed: {ex.Message}");
        }
    }

    private static void InjectTitleScreenVersusButton(nint mainMenu)
    {
        if (!HasRequiredMenuTargets())
            return;
        if (!IsReadable(mainMenu, 0x40))
            return;

        // Capture MewDirector* via FindMewDirectorAnywhere even if MewDirector::init ran before hooks finished installing
        ResolveMewDirector(mainMenu);

        nint scene = *(nint*)(mainMenu + COMP_SCENE);
        nint panel = *(nint*)(mainMenu + MAIN_MENU_PANEL);
        if (!IsReadable(scene, 0x4E0) || !IsReadable(panel, 0x60))
            return;

        // Per-scene idempotency guard so repeated calls on the same MainMenu never duplicate the button
        if (_lastTitleMenuScene == scene &&
            IsReadable(_lastTitleVsBtn, 0x308) &&
            *(byte*)(_lastTitleVsBtn + COMP_DELETED) == 0 &&
            *(ulong*)(_lastTitleVsBtn + BTN_USERDATA) == TAG_VS_OPEN)
        {
            _titleButtonInjected = true;
            return;
        }

        SsoStdString keyStr;
        InitSsoAscii(&keyStr, "btn_play"u8);
        nint btnPlay = ((delegate* unmanaged[Cdecl]<nint, SsoStdString*, byte, nint>)
            GameResolver.MenuPanelGetButton)(panel, &keyStr, 1);
        if (!IsReadable(btnPlay, 0x308))
            return;

        nint playClip = *(nint*)(btnPlay + BTN_CLIP);
        if (!IsReadable(playClip, 0xF0))
            return;

        nint rowWrapper = *(nint*)(playClip + DO_PARENT); // 1-frame wrapper Sprite 2591
        nint mcData = *(nint*)(playClip + MC_MCDATA);     // const MovieClipData*
        if (!IsReadable(rowWrapper, 0xD0) || !IsReadable(mcData, 0x10))
            return;

        // Allocate an authentic 0xF0-byte MovieClip* from MovieClip::_allocator via DefineSprite::createDisplayObject
        // (reads ONLY *(MovieClipData**)(rcx + 0x130); avoids Trap 2's 0xD0-byte DisplayObjectContainer::clone).
        byte* fakeDefSprite = stackalloc byte[0x140];
        NativeMemory.Clear(fakeDefSprite, 0x140);
        *(nint*)(fakeDefSprite + DEFSPRITE_MCDATA_MERGED) = mcData;

        nint vsClip = ((delegate* unmanaged[Cdecl]<nint, nint>)
            GameResolver.DefineSpriteCreateDisplayObject)((nint)fakeDefSprite);
        if (!IsReadable(vsClip, 0xF0))
            return;

        // Copy DisplayObject transform, bounds, color & visibility flags (matches DisplayObject::clone_properties)
        byte srcFlags = *(byte*)(playClip + DO_FLAGS);
        *(byte*)(vsClip + DO_FLAGS)     = (byte)((*(byte*)(vsClip + DO_FLAGS) & ~0x63) | (srcFlags & 0x63) | 0x20);
        *(byte*)(vsClip + DO_BLENDMODE) = *(byte*)(playClip + DO_BLENDMODE);
        *(int*)(vsClip + DO_CLIPDEPTH)  = *(int*)(playClip + DO_CLIPDEPTH);
        Buffer.MemoryCopy((void*)(playClip + DO_RAWBOUNDS), (void*)(vsClip + DO_RAWBOUNDS), 0x48, 0x48);
        *(float*)(vsClip + DO_TRANSLATE_Y) = *(float*)(playClip + DO_TRANSLATE_Y) - 67.0f; // 67.0 px above PLAY -> stage (38.25, 398.80)

        // Attach to btn_play's 1-frame row wrapper so Sprite 2592's slide-in tween animates it and timeline playback never purges it
        ((delegate* unmanaged[Cdecl]<nint, nint, byte, void>)
            GameResolver.DisplayObjectContainerAddChild)(rowWrapper, vsClip, 1);

        // Create Entity + bare Button component on MainMenu scene
        nint ent = ((delegate* unmanaged[Cdecl]<nint, nint>)GameResolver.SceneCreateEntity)(scene);
        if (!IsReadable(ent, 0x30))
            return;

        nint clipArg = vsClip;
        nint nullCb = 0;
        nint vsBtn = ((delegate* unmanaged[Cdecl]<nint, nint, nint*, nint*, nint>)
            GameResolver.SceneCreateButtonBare)(scene, ent, &clipArg, &nullCb);
        if (!IsReadable(vsBtn, 0x308))
            return;

        // Assign wide label L"VERSUS / CO-OP" and push into SWF DynamicTextBox via Button::fix_label
        SetButtonWideLabel(vsBtn, LABEL_VERSUS_COOP);

        // Copy hover curve, center_offset & FMOD sound prefix ("MainMenu_Button_Play") from btn_play
        *(ulong*)(vsBtn + BTN_CENTER_OFFSET_X)   = *(ulong*)(btnPlay + BTN_CENTER_OFFSET_X);
        *(ulong*)(vsBtn + BTN_CENTER_OFFSET_Y)   = *(ulong*)(btnPlay + BTN_CENTER_OFFSET_Y);
        *(nint*)(vsBtn + BTN_TWEEN_CURVE_HOVER)  = *(nint*)(btnPlay + BTN_TWEEN_CURVE_HOVER);
        *(double*)(vsBtn + BTN_TWEEN_TIME_HOVER) = *(double*)(btnPlay + BTN_TWEEN_TIME_HOVER);

        ReadOnlySpan<byte> sfx = "MainMenu_Button_Play"u8;
        fixed (byte* pSfx = sfx)
        {
            ((delegate* unmanaged[Cdecl]<nint, byte*, nuint, nint>)
                GameResolver.StdStringAssign)(vsBtn + BTN_SOUND_PREFIX, pSfx, (nuint)sfx.Length);
        }

        *(byte*)(vsBtn + BTN_DISABLED_FLAG) = 0;
        *(int*)(vsBtn + BTN_STATE) = BTN_STATE_UP;
        *(ulong*)(vsBtn + BTN_USERDATA) = TAG_VS_OPEN;

        UiAutomation.RegisterSyntheticButton(vsBtn, LABEL_VERSUS_COOP);

        // Rebuild D-pad / arrow-key navigation graph across TitleScreen buttons
        nint bm = *(nint*)(vsBtn + BTN_MANAGER);
        if (!IsReadable(bm, 0x40) && IsReadable(panel + MENU_PANEL_BMANAGER, 8))
            bm = *(nint*)(panel + MENU_PANEL_BMANAGER);
        if (IsReadable(bm, 0x40) && GameResolver.ButtonManagerGenerateNav != 0)
        {
            ((delegate* unmanaged[Cdecl]<nint, double, void>)
                GameResolver.ButtonManagerGenerateNav)(bm, 0.0);
        }

        _lastTitleMenuScene = scene;
        _lastTitleVsBtn = vsBtn;
        _titleButtonInjected = true;
        ModTheMewCore.Log($"[InGameMenu] Injected native '{LABEL_VERSUS_COOP}' button on TitleScreen (btn=0x{vsBtn:X}, clip=0x{vsClip:X})");
        InjectCustomButtonsForScene("MainMenu", scene, vsBtn);
    }

    // ── 3. House & Battle PauseMenu Sidebar Injection ────────────────

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void PauseSetupSidebarDetour(nint pauseMenu, byte animate)
    {
        RecordGameThread();
        ((delegate* unmanaged[Cdecl]<nint, byte, void>)_origPauseSetupSidebar)(pauseMenu, animate);
        try
        {
            InjectPauseMenuSidebarButton(pauseMenu);
        }
        catch (Exception ex)
        {
            _lastError = ex.Message;
            ModTheMewCore.Log($"[InGameMenu] PauseMenu inject failed: {ex.Message}");
        }
    }

    private static void InjectPauseMenuSidebarButton(nint pauseMenu)
    {
        if (GameResolver.MenuPanelGetButton == 0 ||
            GameResolver.StdWStringAssign == 0 ||
            GameResolver.ButtonFixLabel == 0)
            return;

        if (!IsReadable(pauseMenu, 0x50))
            return;

        nint panel = *(nint*)(pauseMenu + PAUSE_MENU_MAIN_PANEL);
        nint director = *(nint*)(pauseMenu + COMP_DIRECTOR);
        nint md = ResolveMewDirector(pauseMenu);
        if (!IsReadable(panel, 0x60) || !IsReadable(director, 0x30) || !IsReadable(md, 0x790))
            return;

        SsoStdString keyStr;
        InitSsoAscii(&keyStr, "pb_abandon"u8);
        nint pbAbandon = ((delegate* unmanaged[Cdecl]<nint, SsoStdString*, byte, nint>)
            GameResolver.MenuPanelGetButton)(panel, &keyStr, 1);
        if (!IsReadable(pbAbandon, 0x308))
            return;

        bool battleActive = GetActiveScene(director, "Battle"u8) != 0;
        bool inVsBattle = battleActive &&
                          (_vsSceneOwnedByMod || VsArena.CurrentMatch.Active || *(byte*)(md + MD_COMBAT_DEBUG) != 0);
        int currentAct = *(int*)(md + MD_CURRENT_ACT);
        int abandonState = *(int*)(pbAbandon + BTN_STATE);
        nint clip = *(nint*)(pbAbandon + BTN_CLIP);
        bool abandonInactive = abandonState == BTN_STATE_DISABLED ||
                               (IsReadable(clip, 0x10) && (*(byte*)(clip + DO_FLAGS) & 0x20) == 0);
        bool inHouse = !battleActive &&
                       GetActiveScene(director, "House"u8) != 0 &&
                       currentAct == 0 &&
                       abandonInactive;

        if (!inVsBattle && !inHouse)
        {
            // Leave real campaign adventure "Abandon Run" untouched
            ulong prevTag = *(ulong*)(pbAbandon + BTN_USERDATA);
            if (prevTag == TAG_VS_OPEN || prevTag == TAG_VS_EXIT)
            {
                *(ulong*)(pbAbandon + BTN_USERDATA) = 0;
                UiAutomation.UnregisterSyntheticButton(pbAbandon);
            }
            return;
        }

        if (IsReadable(clip, 0x20))
            *(byte*)(clip + DO_FLAGS) |= 0x20; // visible = true

        *(byte*)(pbAbandon + BTN_DISABLED_FLAG) = 0;
        *(int*)(pbAbandon + BTN_STATE) = BTN_STATE_UP;

        string label = inVsBattle ? LABEL_LEAVE_VS_MATCH : LABEL_VERSUS_COOP;
        ulong tag = inVsBattle ? TAG_VS_EXIT : TAG_VS_OPEN;

        SetButtonWideLabel(pbAbandon, label);
        *(ulong*)(pbAbandon + BTN_USERDATA) = tag;
        UiAutomation.RegisterSyntheticButton(pbAbandon, label);

        nint bm = *(nint*)(pbAbandon + BTN_MANAGER);
        if (!IsReadable(bm, 0x40) && IsReadable(panel + MENU_PANEL_BMANAGER, 8))
            bm = *(nint*)(panel + MENU_PANEL_BMANAGER);
        if (IsReadable(bm, 0x40) && GameResolver.ButtonManagerGenerateNav != 0)
        {
            ((delegate* unmanaged[Cdecl]<nint, double, void>)
                GameResolver.ButtonManagerGenerateNav)(bm, 0.0);
        }

        _pauseButtonInjected = true;
        ModTheMewCore.Log($"[InGameMenu] Configured PauseMenu pb_abandon as '{label}' (btn=0x{pbAbandon:X}, inVsBattle={inVsBattle})");
        nint pauseScene = *(nint*)(pauseMenu + COMP_SCENE);
        if (IsReadable(pauseScene, 0x4E0))
            InjectCustomButtonsForScene("PauseMenu", pauseScene, pbAbandon);
    }

    // ── 4. Button::Click Dispatcher (FMOD SFX + Non-Leaking Guard) ───

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void ButtonClickDetour(nint thisBtn, byte force)
    {
        RecordGameThread();

        ulong tag = IsReadable(thisBtn, 0x308) ? *(ulong*)(thisBtn + BTN_USERDATA) : 0;
        bool isCustomBtn = (tag & TAG_CUSTOM_MASK) == TAG_CUSTOM_BASE;
        if (tag == TAG_VS_OPEN || tag == TAG_VS_EXIT || tag == TAG_GAUNTLET_OPEN || isCustomBtn)
        {
            bool wasDisabled = (*(byte*)(thisBtn + BTN_DISABLED_FLAG) != 0) ||
                               (*(int*)(thisBtn + BTN_STATE) == BTN_STATE_DISABLED);

            // Temporarily mask onclick._Impl* (+0xF0) so _origButtonClick plays native FMOD click SFX and
            // enforces cooldown/enabled checks without firing pb_abandon's AbandonRun lambda or leaking onclick.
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
                if (isCustomBtn)
                {
                    int customId = (int)(tag & 0xFFFFFFFFUL);
                    CustomButtonEntry? hit = null;
                    lock (_customBtnLock)
                    {
                        foreach (var b in _customButtons)
                            if (b.Id == customId) { hit = b; break; }
                    }
                    if (hit != null)
                        LuaEngine.InvokeClosureSafe(hit.OnClick, hit.OwnerMod, DynValue.NewNumber(hit.Id), DynValue.NewString(hit.Label));
                }
                else if (tag == TAG_GAUNTLET_OPEN)
                {
                    LuaEngine.DispatchHookPostfixFresh("house.gauntletButtonClicked", ctx =>
                    {
                        ctx["scene"] = "House";
                    });
                    LobbyBridge.SetBanner("PRESTIGE GAUNTLET / MP — Pick retired cats!", LobbyBridge.BANNER_MATCH_ALERT);
                    OpenVsArenaFromMenu();
                }
                else if (tag == TAG_VS_OPEN)
                    OpenVsArenaFromMenu();
                else
                    LeaveVsArenaToOrigin();
            }
            return;
        }

        ((delegate* unmanaged[Cdecl]<nint, byte, void>)_origButtonClick)(thisBtn, force);
    }

    // ── 5. Zero-`-dev_mode` Battle Arena Launcher & Clean Return ─────

    /// <summary>Triggered when the player clicks the native "VERSUS / CO-OP" button.</summary>
    public static bool OpenVsArenaFromMenu()
        => OpenVsArenaNow(showLobby: true, out _);

    /// <summary>Triggered when the player clicks the native "LEAVE VS MATCH" pause button.</summary>
    public static bool LeaveVsArenaToOrigin()
        => LeaveVsArenaNow(out _);

    /// <summary>
    /// Request opening the zero-`-dev_mode` VS Battle Arena.
    /// Executes immediately if called on the game thread; otherwise queues asynchronously for the next frame.
    /// </summary>
    public static bool RequestOpenVsArena(bool showLobby = true)
    {
        if (IsOnGameThread)
            return OpenVsArenaOnGameThread(showLobby, out _, out _);

        EnqueueOnGameThread(() => OpenVsArenaOnGameThread(showLobby, out _, out _));
        return true;
    }

    /// <summary>
    /// Open the zero-`-dev_mode` VS Battle Arena synchronously (marshaling onto the game thread and
    /// waiting for completion if called from a background thread such as `DevRpc` or `LobbyBridge`).
    /// </summary>
    public static bool OpenVsArenaNow(bool showLobby = true)
        => OpenVsArenaNow(showLobby, out _);

    public static bool OpenVsArenaNow(bool showLobby, out string error)
    {
        if (IsOnGameThread)
            return OpenVsArenaOnGameThread(showLobby, out _, out error);

        using var done = new ManualResetEventSlim(false);
        bool ok = false;
        string err = "";
        EnqueueOnGameThread(() =>
        {
            try
            {
                ok = OpenVsArenaOnGameThread(showLobby, out _, out err);
            }
            catch (Exception ex)
            {
                ok = false;
                err = ex.Message;
            }
            finally
            {
                done.Set();
            }
        });

        if (!done.Wait(4000))
        {
            error = "Timed out waiting for game-thread frame to open VS Arena (4000ms)";
            _lastError = error;
            return false;
        }

        error = err;
        return ok;
    }

    /// <summary>
    /// Ensure a zero-`-dev_mode` VS `"Battle"` scene is active on the game thread without opening Lobby UI,
    /// returning its `TurnControl*` ready for `VsArena.StartMatch`.
    /// </summary>
    public static bool EnsureVsBattleArenaOnGameThread(out nint outTurnControl, out string error)
        => OpenVsArenaOnGameThread(showLobby: false, out outTurnControl, out error);

    private static bool OpenVsArenaOnGameThread(bool showLobby, out nint outTurnControl, out string error)
    {
        RecordGameThread();
        outTurnControl = 0;
        error = "";

        nint md = ResolveMewDirector(0);
        if (!IsReadable(md, 0x790))
        {
            error = "MewDirector not initialized";
            _lastError = error;
            return false;
        }

        nint director = *(nint*)(md + COMP_DIRECTOR);
        if (!IsReadable(director, 0x30))
        {
            error = "Director* null on MewDirector";
            _lastError = error;
            return false;
        }

        // Idempotent fast-path if already inside a ModTheMew VS "Battle" scene
        nint existingBattle = GetActiveScene(director, "Battle"u8);
        if (existingBattle != 0)
        {
            bool isVs = _vsSceneOwnedByMod ||
                        VsArena.CurrentMatch.Active ||
                        *(byte*)(md + MD_COMBAT_DEBUG) != 0;
            if (!isVs)
            {
                error = "Cannot open VS Arena while a campaign Battle is active; return to House or MainMenu first";
                _lastError = error;
                return false;
            }

            UnpauseSharedPauseMenuIfOpen(md);
            outTurnControl = GetFirstSceneComponent(existingBattle, TYPEID_TURN_CONTROL);
            if (IsReadable(outTurnControl, 0x178))
                CombatHooks.RefreshFromTurnControl(outTurnControl, verbose: false);

            if (showLobby)
                OpenLobbyOverlay();

            _lastError = "";
            return true;
        }

        if (!HasRequiredLauncherTargets())
        {
            error = "One or more required GameResolver launcher targets failed to resolve";
            _lastError = error;
            return false;
        }

        // Snapshot current_act and progression difficulty fields so leaving VS Arena restores House bit-for-bit
        _savedCurrentAct = *(int*)(md + MD_CURRENT_ACT);
        nint progression = *(nint*)(md + MD_PROGRESSION);
        if (IsReadable(progression, PROG_DIFF_C + 8))
        {
            _savedProg410 = *(int*)(progression + PROG_DIFF_A);
            _savedProg428 = *(int*)(progression + PROG_DIFF_B);
            _savedProg440 = *(int*)(progression + PROG_DIFF_C);
            _hasSavedProgression = true;
        }
        else
        {
            _hasSavedProgression = false;
        }

        // Suspend origin scene ("House" or "MainMenu") non-destructively so it stays intact in memory
        nint activeHouse = GetActiveScene(director, "House"u8);
        nint activeMenu = GetActiveScene(director, "MainMenu"u8);
        if (activeHouse != 0)
        {
            _originSceneName = "House";
            nint houseComp = GetFirstSceneComponent(activeHouse, TYPEID_HOUSE);
            if (houseComp != 0) _cachedHouse = houseComp;
            CallDirectorSceneOp(GameResolver.DirectorSuspendScene, director, "House"u8);
        }
        else if (activeMenu != 0)
        {
            _originSceneName = "MainMenu";
            CallDirectorSceneOp(GameResolver.DirectorSuspendScene, director, "MainMenu"u8);
        }
        else
        {
            _originSceneName = "";
        }

        // Close PauseMenu if open (e.g. player clicked "VERSUS / CO-OP" from House PauseMenu)
        UnpauseSharedPauseMenuIfOpen(md);

        // Arm save-isolation & zero-debug-cat flags (NEVER touch md->debug_mode at +0x78D!)
        *(byte*)(md + MD_COMBAT_DEBUG)        = 1; // isolates Level::update & PauseMenuScene::AutoSaveForQuit
        *(byte*)(md + MD_COMBAT_DEBUG_NOCATS) = 1; // skips DebugGenAdventureCats in Level::spawn_players!
        *(int*)(md + MD_CURRENT_ACT)          = 1; // matches Combat Debug @ 0x330046 (avoids Act-0 tutorial gates; PauseMenu still checks inVsBattle)
        *(int*)(md + MD_SAVESCUM_FLAG)        = 0; // prevents {POPUP_TRY_SAVESCUM_BATTLE}
        *(byte*)(md + MD_SAVESCUM_ACTION)     = 0; // prevents TrollEngine::TriggerSaveScum

        if (_hasSavedProgression && IsReadable(progression, PROG_DIFF_C + 8))
        {
            *(int*)(progression + PROG_DIFF_A) = 0;
            *(int*)(progression + PROG_DIFF_B) = 0;
            *(int*)(progression + PROG_DIFF_C) = 0;
        }

        // Reseed combat RNG stream TLS + 0x178
        nint tlsRng = Hooker.MTM_GetTlsRngStream();
        if (tlsRng != 0 && GameResolver.RandomStateReseed != 0)
        {
            ((delegate* unmanaged[Cdecl]<nint, void>)GameResolver.RandomStateReseed)(tlsRng);
        }

        // Instantiate "Battle" scene -> Entity -> TacticsTest ("blank" 10x10 arena)
        nint battleScene = CallDirectorScenePtr(GameResolver.DirectorAddScene, director, "Battle"u8);
        if (!IsReadable(battleScene, 0x4E0))
        {
            RollbackFailedLaunch(md, director);
            error = "Director::AddScene(\"Battle\") returned null";
            _lastError = error;
            return false;
        }

        nint entity = ((delegate* unmanaged[Cdecl]<nint, nint>)GameResolver.SceneCreateEntity)(battleScene);
        if (!IsReadable(entity, 0x30))
        {
            CallDirectorSceneOp(GameResolver.DirectorDestroyScene, director, "Battle"u8);
            RollbackFailedLaunch(md, director);
            error = "Scene::CreateEntity on Battle scene returned null";
            _lastError = error;
            return false;
        }

        nint tt = ((delegate* unmanaged[Cdecl]<nint, nint, nint>)
            GameResolver.SceneCreateTacticsTest)(battleScene, entity);
        if (tt == 0)
        {
            CallDirectorSceneOp(GameResolver.DirectorDestroyScene, director, "Battle"u8);
            RollbackFailedLaunch(md, director);
            error = "Scene::CreateComponent<TacticsTest> returned null";
            _lastError = error;
            return false;
        }

        _vsSceneOwnedByMod = true;
        outTurnControl = GetFirstSceneComponent(battleScene, TYPEID_TURN_CONTROL);
        if (!IsReadable(outTurnControl, 0x178))
        {
            error = "TurnControl component (TypeId 2133) not found on new Battle scene";
            _lastError = error;
            return false;
        }

        // Seed CombatHooks & VsArena immediately so empty 0-cat Battle parks TurnControl cleanly
        // and VsArena.StartMatch can spawn retired cats in the exact same tick if desired.
        CombatHooks.RefreshFromTurnControl(outTurnControl, verbose: false);
        VsArena.SetPermanentPreventLoss(true);
        VsArena.ClearArena(preserveVsCats: false);

        if (showLobby)
            OpenLobbyOverlay();

        _lastError = "";
        ModTheMewCore.Log($"[InGameMenu] Opened zero-dev_mode VS Battle Arena (origin='{_originSceneName}', scene=0x{battleScene:X}, TC=0x{outTurnControl:X}, showLobby={showLobby})");
        return true;
    }

    private static void RollbackFailedLaunch(nint md, nint director)
    {
        *(byte*)(md + MD_COMBAT_DEBUG)        = 0;
        *(byte*)(md + MD_COMBAT_DEBUG_NOCATS) = 0;
        *(int*)(md + MD_CURRENT_ACT)          = _savedCurrentAct;
        RestoreProgressionIfSaved(md);

        if (_originSceneName == "House" && GetScene(director, "House"u8) != 0)
            CallDirectorSceneOp(GameResolver.DirectorResumeScene, director, "House"u8);
        else if (_originSceneName == "MainMenu" && GetScene(director, "MainMenu"u8) != 0)
            CallDirectorSceneOp(GameResolver.DirectorResumeScene, director, "MainMenu"u8);

        _originSceneName = "";
        _vsSceneOwnedByMod = false;
    }

    /// <summary>
    /// Request exiting the VS Battle Arena back to the suspended origin scene (`"House"` or `"MainMenu"`).
    /// Executes immediately if called on the game thread; otherwise queues asynchronously for the next frame.
    /// </summary>
    public static bool RequestLeaveVsArena()
    {
        if (IsOnGameThread)
            return LeaveVsArenaOnGameThread(out _);

        EnqueueOnGameThread(() => LeaveVsArenaOnGameThread(out _));
        return true;
    }

    /// <summary>
    /// Exit the VS Battle Arena synchronously (marshaling onto the game thread and waiting for completion
    /// if called from a background thread such as `DevRpc`).
    /// </summary>
    public static bool LeaveVsArenaNow()
        => LeaveVsArenaNow(out _);

    public static bool LeaveVsArenaNow(out string error)
    {
        if (IsOnGameThread)
            return LeaveVsArenaOnGameThread(out error);

        using var done = new ManualResetEventSlim(false);
        bool ok = false;
        string err = "";
        EnqueueOnGameThread(() =>
        {
            try
            {
                ok = LeaveVsArenaOnGameThread(out err);
            }
            catch (Exception ex)
            {
                ok = false;
                err = ex.Message;
            }
            finally
            {
                done.Set();
            }
        });

        if (!done.Wait(4000))
        {
            error = "Timed out waiting for game-thread frame to leave VS Arena (4000ms)";
            _lastError = error;
            return false;
        }

        error = err;
        return ok;
    }

    private static bool LeaveVsArenaOnGameThread(out string error)
    {
        RecordGameThread();
        error = "";

        nint md = ResolveMewDirector(0);
        if (!IsReadable(md, 0x790))
        {
            error = "MewDirector not initialized";
            _lastError = error;
            return false;
        }

        nint director = *(nint*)(md + COMP_DIRECTOR);
        if (!IsReadable(director, 0x30))
        {
            error = "Director* null on MewDirector";
            _lastError = error;
            return false;
        }

        nint battleScene = GetScene(director, "Battle"u8);
        bool isVs = _vsSceneOwnedByMod ||
                    VsArena.CurrentMatch.Active ||
                    *(byte*)(md + MD_COMBAT_DEBUG) != 0;

        if (battleScene != 0 && !isVs)
        {
            error = "Refusing to destroy an active non-VS campaign Battle scene";
            _lastError = error;
            return false;
        }

        UnpauseSharedPauseMenuIfOpen(md);
        if (LobbyBridge.IsVisible)
            LobbyBridge.SetVisible(false);

        VsArena.Reset();

        // Restore MewDirector campaign flags before resuming House or MainMenu
        *(byte*)(md + MD_COMBAT_DEBUG)        = 0;
        *(byte*)(md + MD_COMBAT_DEBUG_NOCATS) = 0;
        *(int*)(md + MD_CURRENT_ACT)          = _savedCurrentAct;
        *(int*)(md + MD_SAVESCUM_FLAG)        = 0;
        *(byte*)(md + MD_SAVESCUM_ACTION)     = 0;
        RestoreProgressionIfSaved(md);
        _vsSceneOwnedByMod = false;

        if (battleScene != 0)
            CallDirectorSceneOp(GameResolver.DirectorDestroyScene, director, "Battle"u8);

        string resumedScene;
        if (_originSceneName == "House" && GetScene(director, "House"u8) != 0)
        {
            CallDirectorSceneOp(GameResolver.DirectorResumeScene, director, "House"u8);
            nint houseScene = GetScene(director, "House"u8);
            nint houseComp = GetFirstSceneComponent(houseScene, TYPEID_HOUSE);
            if (!IsReadable(houseComp, 0x60) && IsReadable(_cachedHouse, 0x60))
                houseComp = _cachedHouse;

            nint cam = IsReadable(houseComp, 0x60) ? *(nint*)(houseComp + HOUSE_MAINCAM) : 0;
            if (!IsReadable(cam, 0x40))
                cam = GetFirstSceneComponent(houseScene, TYPEID_CAMERA);

            if (IsReadable(cam, 0x40) && GameResolver.CameraMakeMain != 0)
                ((delegate* unmanaged[Cdecl]<nint, void>)GameResolver.CameraMakeMain)(cam);

            resumedScene = "House";
        }
        else if (_originSceneName == "MainMenu" && GetScene(director, "MainMenu"u8) != 0)
        {
            CallDirectorSceneOp(GameResolver.DirectorResumeScene, director, "MainMenu"u8);
            nint menuScene = GetScene(director, "MainMenu"u8);
            nint cam = GetFirstSceneComponent(menuScene, TYPEID_CAMERA);
            if (IsReadable(cam, 0x40) && GameResolver.CameraMakeMain != 0)
                ((delegate* unmanaged[Cdecl]<nint, void>)GameResolver.CameraMakeMain)(cam);

            resumedScene = "MainMenu";
        }
        else
        {
            // Fallback: instantiate fresh MainMenu directly without replaying boot intro cutscene
            nint menuScene = CallDirectorScenePtr(GameResolver.DirectorAddScene, director, "MainMenu"u8);
            if (IsReadable(menuScene, 0x4E0) && GameResolver.SceneCreateMainMenu != 0)
            {
                ((delegate* unmanaged[Cdecl]<nint, nint>)GameResolver.SceneCreateMainMenu)(menuScene);
                resumedScene = "MainMenu";
            }
            else
            {
                // Ultimate fallback: ApplicationBase::soft_reset_requested = true (app == director - 0x180)
                nint app = director - APP_FROM_DIRECTOR_DISP;
                if (IsReadable(app + APP_SOFT_RESET_REQ, 1))
                    *(byte*)(app + APP_SOFT_RESET_REQ) = 1;
                resumedScene = "SoftReset";
            }
        }

        _originSceneName = "";
        _savedCurrentAct = 0;
        _lastError = "";
        ModTheMewCore.Log($"[InGameMenu] Exited VS Battle Arena -> resumed '{resumedScene}'");
        return true;
    }

    private static void RestoreProgressionIfSaved(nint md)
    {
        if (!_hasSavedProgression) return;
        _hasSavedProgression = false;

        nint progression = *(nint*)(md + MD_PROGRESSION);
        if (IsReadable(progression, PROG_DIFF_C + 8))
        {
            *(int*)(progression + PROG_DIFF_A) = _savedProg410;
            *(int*)(progression + PROG_DIFF_B) = _savedProg428;
            *(int*)(progression + PROG_DIFF_C) = _savedProg440;
        }
    }

    private static void OpenLobbyOverlay()
    {
        try
        {
            LobbyBridge.RefreshRoster();
            LobbyBridge.SetVisible(true);
        }
        catch (Exception ex)
        {
            ModTheMewCore.Log($"[InGameMenu] Lobby open warning: {ex.Message}");
        }
    }

    // ── 6. Thread-Safe Status Inspection (`GetMenuStateJson`) ────────

    public static Dictionary<string, object?> GetMenuState()
    {
        string activeScene = InspectSceneStateSafe(out bool hasDirector, out bool inVsBattle);
        bool hooksOk = HooksOk;
        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["installed"] = _installed,
            ["hooksOk"] = hooksOk,
            ["inVsBattle"] = inVsBattle,
            ["originScene"] = _originSceneName ?? "",
            ["titleButtonInjected"] = _titleButtonInjected,
            ["houseButtonInjected"] = _houseButtonInjected,
            ["pauseButtonInjected"] = _pauseButtonInjected,
            ["activeScene"] = activeScene,
            ["hasDirector"] = hasDirector,
        };
    }

    /// <summary>
    /// Returns `{ installed, hooksOk, inVsBattle, originScene, titleButtonInjected, pauseButtonInjected, activeScene, hasDirector }`
    /// using purely read-only `VirtualQuery`-guarded struct reads (safe from any thread).
    /// </summary>
    public static string GetMenuStateJson()
    {
        string activeScene = InspectSceneStateSafe(out bool hasDirector, out bool inVsBattle);
        bool hooksOk = HooksOk;

        var sb = new StringBuilder(256);
        sb.Append('{');
        sb.Append("\"installed\":").Append(_installed ? "true" : "false").Append(',');
        sb.Append("\"hooksOk\":").Append(hooksOk ? "true" : "false").Append(',');
        sb.Append("\"inVsBattle\":").Append(inVsBattle ? "true" : "false").Append(',');
        sb.Append("\"originScene\":\"").Append(EscapeJson(_originSceneName)).Append("\",");
        sb.Append("\"titleButtonInjected\":").Append(_titleButtonInjected ? "true" : "false").Append(',');
        sb.Append("\"houseButtonInjected\":").Append(_houseButtonInjected ? "true" : "false").Append(',');
        sb.Append("\"pauseButtonInjected\":").Append(_pauseButtonInjected ? "true" : "false").Append(',');
        sb.Append("\"activeScene\":\"").Append(EscapeJson(activeScene)).Append("\",");
        sb.Append("\"hasDirector\":").Append(hasDirector ? "true" : "false");
        sb.Append('}');
        return sb.ToString();
    }

    private static string InspectSceneStateSafe(out bool hasDirector, out bool inVsBattle)
    {
        hasDirector = false;
        inVsBattle = false;

        nint md = ResolveMewDirectorReadOnly();
        if (!IsReadable(md, 0x790))
            return "";

        hasDirector = true;
        nint director = *(nint*)(md + COMP_DIRECTOR);
        if (!IsReadable(director, 0x30))
            return "";

        bool battleActive = false;
        bool houseActive = false;
        bool menuActive = false;
        string otherActive = "";
        bool sharedActive = false;

        ScanSceneVectorSafe(director + DIRECTOR_SCENES_BEGIN,
            ref battleActive, ref houseActive, ref menuActive, ref otherActive, ref sharedActive);

        if (battleActive)
        {
            inVsBattle = _vsSceneOwnedByMod ||
                         VsArena.CurrentMatch.Active ||
                         *(byte*)(md + MD_COMBAT_DEBUG) != 0;
            return "Battle";
        }
        if (houseActive) return "House";
        if (menuActive) return "MainMenu";
        if (!string.IsNullOrEmpty(otherActive)) return otherActive;
        return sharedActive ? "Shared" : "";
    }

    private static void ScanSceneVectorSafe(
        nint vecAddr,
        ref bool battleActive,
        ref bool houseActive,
        ref bool menuActive,
        ref string otherActive,
        ref bool sharedActive)
    {
        if (!IsReadable(vecAddr, 16)) return;
        nint begin = *(nint*)(vecAddr + 0);
        nint end = *(nint*)(vecAddr + 8);
        if (begin == 0 || end <= begin) return;

        long byteLen = (long)(end - begin);
        if ((byteLen & 7) != 0) return;
        long count = byteLen / 8;
        if (count <= 0 || count > 32 || !IsReadable(begin, (int)byteLen))
            return;

        for (int i = 0; i < (int)count; i++)
        {
            nint scene = *(nint*)(begin + i * 8);
            if (!IsReadable(scene, 0x4E0)) continue;
            if (*(byte*)(scene + SCENE_DELETED) != 0) continue;
            if (*(byte*)(scene + SCENE_SUSPENDED) != 0) continue;

            string name = ModTheMewCore.SafeReadGStringPub(scene + SCENE_NAME);
            if (string.IsNullOrEmpty(name)) continue;

            if (string.Equals(name, "Battle", StringComparison.Ordinal))
                battleActive = true;
            else if (string.Equals(name, "House", StringComparison.Ordinal))
                houseActive = true;
            else if (string.Equals(name, "MainMenu", StringComparison.Ordinal))
                menuActive = true;
            else if (string.Equals(name, "Shared", StringComparison.Ordinal))
                sharedActive = true;
            else if (string.IsNullOrEmpty(otherActive))
                otherActive = name;
        }
    }

    // ── Internal Native Call & Safety Helpers ────────────────────────

    private static void RecordGameThread()
    {
        int cur = Environment.CurrentManagedThreadId;
        if (_gameThreadId != cur)
            _gameThreadId = cur;
    }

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

    private static bool HasRequiredLauncherTargets()
        => HasRequiredMenuTargets() &&
           GameResolver.DirectorAddScene != 0 &&
           GameResolver.DirectorGetScene != 0 &&
           GameResolver.DirectorGetActiveScene != 0 &&
           GameResolver.DirectorSuspendScene != 0 &&
           GameResolver.DirectorResumeScene != 0 &&
           GameResolver.DirectorDestroyScene != 0 &&
           GameResolver.SceneCreateTacticsTest != 0;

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

    private static nint ResolveMewDirectorReadOnly()
    {
        if (IsReadable(_cachedMewDirector, 0x790) && *(byte*)(_cachedMewDirector + COMP_DELETED) == 0)
            return _cachedMewDirector;

        nint md = ModTheMewCore.CapturedDirector;
        if (IsReadable(md, 0x790))
        {
            _cachedMewDirector = md;
            return md;
        }
        return 0;
    }

    private static nint ResolveMewDirector(nint anyComponent)
    {
        nint md = ResolveMewDirectorReadOnly();
        if (md != 0) return md;

        if (IsReadable(anyComponent, 0x38) && GameResolver.FindMewDirectorAnywhere != 0)
        {
            nint found = ((delegate* unmanaged[Cdecl]<nint, nint>)GameResolver.FindMewDirectorAnywhere)(anyComponent);
            if (IsReadable(found, 0x790))
            {
                _cachedMewDirector = found;
                ModTheMewCore.NotifyDirectorCaptured(found);
                return found;
            }
        }
        return 0;
    }

    private static void UnpauseSharedPauseMenuIfOpen(nint md)
    {
        if (!IsReadable(md, 0x40) || GameResolver.PauseMenuSceneUnpauseNow == 0)
            return;

        nint sharedScene = *(nint*)(md + COMP_SCENE);
        if (!IsReadable(sharedScene, 0x40))
            return;

        nint pms = GetFirstSceneComponent(sharedScene, TYPEID_PAUSE_MENU_SCENE);
        if (IsReadable(pms, PAUSE_SCENE_PAUSED + 4) && *(byte*)(pms + PAUSE_SCENE_PAUSED) != 0)
        {
            ((delegate* unmanaged[Cdecl]<nint, void>)GameResolver.PauseMenuSceneUnpauseNow)(pms);
        }
    }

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
        => CallDirectorScenePtr(GameResolver.DirectorGetActiveScene, director, name);

    private static nint GetScene(nint director, ReadOnlySpan<byte> name)
        => CallDirectorScenePtr(GameResolver.DirectorGetScene, director, name);

    private static nint CallDirectorScenePtr(nint fnAddr, nint director, ReadOnlySpan<byte> name)
    {
        if (fnAddr == 0 || !IsReadable(director, 0x30))
            return 0;

        SsoStdString s;
        InitSsoAscii(&s, name);
        return ((delegate* unmanaged[Cdecl]<nint, SsoStdString*, nint>)fnAddr)(director, &s);
    }

    private static void CallDirectorSceneOp(nint fnAddr, nint director, ReadOnlySpan<byte> name)
    {
        if (fnAddr == 0 || !IsReadable(director, 0x30))
            return;

        SsoStdString s;
        InitSsoAscii(&s, name);
        ((delegate* unmanaged[Cdecl]<nint, SsoStdString*, void>)fnAddr)(director, &s);
    }

    private static string EscapeJson(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length + 4);
        foreach (char c in s)
        {
            switch (c)
            {
                case '\\': sb.Append("\\\\"); break;
                case '"':  sb.Append("\\\""); break;
                case '\r': sb.Append("\\r"); break;
                case '\n': sb.Append("\\n"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (c < 0x20) sb.Append($"\\u{(int)c:X4}");
                    else sb.Append(c);
                    break;
            }
        }
        return sb.ToString();
    }
}
