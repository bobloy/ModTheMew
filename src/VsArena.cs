using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using MoonSharp.Interpreter;

namespace ModTheMew;

/// <summary>
/// Clean VS Arena, Human P2 Brain Controller, Turn-Ownership UI Lock, and
/// Campaign-Isolated Victory Manager.
///
/// Implements the exact v1.1.21239 disassembly recipes verified in `docs/re_phase5_phase6_targets.md`:
///   1. Silent default-unit removal (`TacticsObjectSafeDestroy(tobj, 0)` + `ComponentDestroy(tobj)`),
///      setting `Level + 0x1AC` (`permanent_prevent_loss = 1`) beforehand so clearing `Combat Debug`
///      units never triggers campaign loss.
///   2. Human P1 vs Human P2 brain assignment (`AttachBrain` hook rewriting `"PlayerBrain"` in-place
///      without perturbing game-heap `std::string` allocators, or `"GenericBrain"` for 4v4 AI Tournaments).
///   3. Turn-ownership UI button locking (`CombatMenuUpdate` hook setting `end_turn_disabled` at `+0x143`
///      and `Button+0x2F0 = 4` Disabled during remote/AI turns).
///   4. Live KO tracking &amp; clean battle win trigger (`Level + 0x1A9` `signal_win = 1`, `KaijuWinCon` pattern).
/// </summary>
public static unsafe class VsArena
{
    // Verified v1.1.21239 Level, Scene, Entity, Character & CombatMenu offsets
    private const int COMP_OBJ_ID                 = 0x08;
    private const int COMP_ENTITY_ENABLED         = 0x0E;
    private const int COMP_DELETED                = 0x0F;
    private const int COMP_ENABLED                = 0x10;
    private const int COMP_ENTITY                 = 0x18;
    private const int COMP_SCENE                  = 0x20;
    private const int ENTITY_SCENE                = 0x08;
    private const int ENTITY_DELETED              = 0x18;
    private const int ENTITY_COMP_COUNT           = 0x24;
    private const int ENTITY_COMP_DATA            = 0x28;
    private const int TOBJ_PENDING_REMOVAL        = 0x60;
    private const int SCENE_RAW_COMP_LISTS        = 0x18;
    private const int SCENE_CACHED_ACTIVE_LISTS   = 0x20;
    private const int SCENE_DELETED               = 0x4DB;
    private const int TYPEID_CHARACTER            = 505;   // 0x1F9 -> +0x1F90
    private const int TYPEID_COMBAT_MENU          = 546;   // 0x222 -> +0x2220
    private const int TYPEID_LEVEL                = 1214;  // 0x4BE -> +0x4BE0
    private const int CHARACTER_LIST_OFFSET       = TYPEID_CHARACTER * 0x10;
    private const int COMBAT_MENU_LIST_OFFSET     = TYPEID_COMBAT_MENU * 0x10;
    private const int LEVEL_ACTIVE_LIST_OFFSET    = TYPEID_LEVEL * 0x10;
    private const int LEVEL_END_TIMER             = 0x1A0;
    private const int LEVEL_WON                   = 0x1A8;
    private const int LEVEL_SIGNAL_WIN            = 0x1A9;
    private const int LEVEL_LOST                  = 0x1AA;
    private const int LEVEL_PREVENT_LOSS          = 0x1AB;
    private const int LEVEL_PERM_PREVENT_LOSS     = 0x1AC;
    private const int LEVEL_DID_COMBAT_END        = 0x1AE;

    private const int MENU_BUTTONS_FIRST          = 0xF0;
    private const int MENU_BUTTONS_LAST           = 0xF8;
    private const int MENU_CURRENT_CHAR           = 0x118;
    private const int MENU_SHOWING                = 0x140;
    private const int MENU_END_TURN_DISABLED      = 0x143;
    private const int BUTTON_STATE                = 0x2F0;
    private const int BUTTON_STATE_DISABLED       = 4;

    private const int TC_QUEUED_ACTIONS_SIZE      = 0x60;
    private const int TC_CURRENT_TURN_CHAR        = 0x68;
    private const int TC_PENDING_TURN_KIND        = 0x70;
    private const int TC_PENDING_TURN_PAD         = 0x74;
    private const int TC_PENDING_TURN_CHAR        = 0x78;
    private const int TC_PENDING_TURN_GEN         = 0x80;
    private const int TC_PENDING_TURN_UID         = 0x88;
    private const int TC_CURRENT_ACTION_KIND      = 0x90;
    private const int TC_CURRENT_ACTION_SRC_CHAR  = 0xB0;
    private const int TC_CURRENT_ACTION_SRC_GEN   = 0xB8;
    private const int TC_ROUND_COUNT              = 0x158;
    private const int TC_BATTLE_STARTED           = 0x168;
    private const int TC_BATTLE_START_DELAY       = 0x170;
    private const double FROZEN_TURN_DELAY_SEC    = 86400.0;

    public sealed class VsMatchState
    {
        public bool Active { get; set; }
        public bool MatchOver { get; set; }
        public string Mode { get; set; } = "hotseat";
        public string ArenaPreset { get; set; } = "open_pit";
        public List<nint> P1Chars { get; } = new();
        public List<nint> P2Chars { get; } = new();
        public List<ulong> P1SaveIds { get; } = new();
        public List<ulong> P2SaveIds { get; } = new();
        public int P1Alive { get; set; }
        public int P2Alive { get; set; }
        public int WinnerTeam { get; set; } // 0=none/ongoing, 1=P1, 2=P2, 3=draw
        public int RoundCount { get; set; }
        public bool AutoEndBattle { get; set; }
    }

    private static readonly object _lock = new();
    private static readonly VsMatchState _state = new();
    private static readonly HashSet<nint> _vsManagedChars = new();
    private static readonly HashSet<nint> _alreadyDestroyedChars = new();
    private static readonly Dictionary<nint, uint> _destroyedCharObjIds = new();

    private static nint _trackedDestroyTurnControl;
    private static volatile bool _arenaClearedIdle;
    private static volatile bool _loggedTurnHalt;

    private static nint _attachBrainOrig;
    private static nint _combatMenuUpdateOrig;
    private static nint _lastKnownCombatMenu;
    private static nint _pendingTurnKickoffTc;
    private static bool _installed;

    [ThreadStatic] private static int _combatMenuUpdateDepth;
    [ThreadStatic] private static nint _activeUpdatingMenu;
    [ThreadStatic] private static nint _savedUpdatingButtonsFirst;
    [ThreadStatic] private static nint _savedUpdatingButtonsLast;

    /// <summary>When true, forces `PlayerBrain` onto VS P2 (`faction = 2`) player cats.</summary>
    public static volatile bool HumanP2Enabled = true;

    /// <summary>When true, forces `GenericBrain` AI onto both P1 and P2 squads (4v4 Spectator Tournament).</summary>
    public static volatile bool TournamentAiMode = false;

    /// <summary>When true, sets `Level->signal_win = 1` automatically when a VS match concludes.</summary>
    public static volatile bool AutoEndBattleOnWin = false;

    /// <summary>
    /// Local player's owned faction (`0` = hotseat/both, `1` = online host P1, `2` = online client P2, `-1` = spectator/AI).
    /// </summary>
    public static volatile int LocalOwnedFaction = 0;

    [ThreadStatic] internal static int PendingSpawnFaction;

    public static VsMatchState CurrentMatch => _state;
    public static bool IsInstalled => _installed;

    /// <summary>
    /// True when an active VS match has resolved a winner (`WinnerTeam != 0`) and `AutoEndBattleOnWin`
    /// is disabled, freezing further `TurnControl::NextTurn` scheduling and status upkeep ticks until
    /// `StartMatch()`, `Rematch()`, `ClearArena()`, or `Reset()` runs.
    /// </summary>
    public static bool IsMatchFrozen
    {
        get
        {
            lock (_lock)
            {
                return _state.Active &&
                       (_state.MatchOver || _state.WinnerTeam != 0) &&
                       !(_state.AutoEndBattle || AutoEndBattleOnWin);
            }
        }
    }

    /// <summary>True when standalone `ClearArena()` left zero combatants on the board.</summary>
    public static bool IsArenaClearedIdle => _arenaClearedIdle;

    /// <summary>True whenever `TurnControl` should pause turn scheduling (match frozen after KO or empty cleared arena).</summary>
    public static bool ShouldHaltTurns => IsMatchFrozen || _arenaClearedIdle;

    // ── Hook Installation ────────────────────────────────────────────

    public static void Install()
    {
        if (_installed) return;
        _installed = true;

        nint attachAddr = GameResolver.AttachBrain;
        if (attachAddr != 0)
        {
            try
            {
                _attachBrainOrig = Hooker.Hook(
                    attachAddr,
                    (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, nint>)&AttachBrainDetour);
                ModTheMewCore.Log($"  [VsArena] AttachBrain hooked @ RVA 0x{GameResolver.GetRva("AttachBrain"):X}");
            }
            catch (Exception ex)
            {
                ModTheMewCore.Log($"  [VsArena] AttachBrain hook failed: {ex.Message}");
            }
        }

        nint menuUpdateAddr = GameResolver.CombatMenuUpdate;
        if (menuUpdateAddr != 0)
        {
            try
            {
                _combatMenuUpdateOrig = Hooker.Hook(
                    menuUpdateAddr,
                    (nint)(delegate* unmanaged[Cdecl]<nint, void>)&CombatMenuUpdateDetour);
                ModTheMewCore.Log($"  [VsArena] CombatMenuUpdate hooked @ RVA 0x{GameResolver.GetRva("CombatMenuUpdate"):X}");
            }
            catch (Exception ex)
            {
                ModTheMewCore.Log($"  [VsArena] CombatMenuUpdate hook failed: {ex.Message}");
            }
        }
    }

    // ── AttachBrain Detour (Human P2 PlayerBrain & 4v4 AI Tournament) ─

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static nint AttachBrainDetour(nint brainNameStdStrPtr, nint entityPtr, nint gonObjPtr)
    {
        try
        {
            if (brainNameStdStrPtr != 0 && (PendingSpawnFaction > 0 || _state.Active))
            {
                bool isVsSpawn = PendingSpawnFaction > 0;
                int faction = PendingSpawnFaction;
                bool isPlayerCat = isVsSpawn;

                if (!isVsSpawn && entityPtr != 0 && TryFindCharacterOnEntity(entityPtr, out nint charPtr))
                {
                    faction = SyncEngine.GetFaction(charPtr);
                    isPlayerCat = ModTheMewCore.IsReadablePub(charPtr + CombatHooks.CHAR_IS_PLAYER, 1)
                        && *(byte*)(charPtr + CombatHooks.CHAR_IS_PLAYER) != 0;
                    lock (_lock)
                    {
                        if (_vsManagedChars.Contains(charPtr))
                            isVsSpawn = true;
                    }
                }

                if (isVsSpawn || (isPlayerCat && (faction == 1 || faction == 2)))
                {
                    if (TournamentAiMode)
                    {
                        TryRewriteGameStdStringInPlace(brainNameStdStrPtr, "GenericBrain");
                    }
                    else if (HumanP2Enabled && (faction == 1 || faction == 2))
                    {
                        TryRewriteGameStdStringInPlace(brainNameStdStrPtr, "PlayerBrain");
                    }
                }
            }
        }
        catch (Exception ex)
        {
            ModTheMewCore.Log($"[VsArena] AttachBrain detour warning: {ex.Message}");
        }

        return ((delegate* unmanaged[Cdecl]<nint, nint, nint, nint>)_attachBrainOrig)(
            brainNameStdStrPtr, entityPtr, gonObjPtr);
    }

    /// <summary>
    /// Overwrites a C++ `std::string` argument in-place without allocating or freeing memory,
    /// preserving the exact original capacity so the callee's `_Tidy_deallocate` runs cleanly.
    /// (Both `"PlayerBrain"` = 11 chars and `"GenericBrain"` = 12 chars fit inside SSO `Cap = 15`
    /// AND inside any heap-allocated `Cap > 15` buffer.)
    /// </summary>
    private static bool TryRewriteGameStdStringInPlace(nint stdStrPtr, string replacementAscii)
    {
        if (stdStrPtr == 0 || replacementAscii.Length > 15 || !ModTheMewCore.IsReadablePub(stdStrPtr, 32))
            return false;

        ulong cap = *(ulong*)(stdStrPtr + 24);
        if (cap < (ulong)replacementAscii.Length)
            return false;

        byte* dst;
        if (cap <= 15)
        {
            dst = (byte*)stdStrPtr;
            *(ulong*)(stdStrPtr + 24) = 15;
        }
        else
        {
            nint heapPtr = *(nint*)stdStrPtr;
            if (heapPtr == 0 || !ModTheMewCore.IsReadablePub(heapPtr, replacementAscii.Length + 1))
                return false;
            dst = (byte*)heapPtr;
        }

        for (int i = 0; i < replacementAscii.Length; i++)
            dst[i] = (byte)replacementAscii[i];
        dst[replacementAscii.Length] = 0;
        *(ulong*)(stdStrPtr + 16) = (ulong)replacementAscii.Length;
        return true;
    }

    // ── CombatMenu::update Detour (Turn-Ownership UI Button Lock) ────

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void CombatMenuUpdateDetour(nint thisMenu)
    {
        if (thisMenu != 0)
            _lastKnownCombatMenu = thisMenu;

        nint prevMenu = _activeUpdatingMenu;
        _activeUpdatingMenu = thisMenu;
        _combatMenuUpdateDepth++;
        try
        {
            ((delegate* unmanaged[Cdecl]<nint, void>)_combatMenuUpdateOrig)(thisMenu);
        }
        finally
        {
            if (_savedUpdatingButtonsLast != 0 && thisMenu != 0 &&
                ModTheMewCore.IsReadablePub(thisMenu + MENU_BUTTONS_FIRST, 16))
            {
                if (*(nint*)(thisMenu + MENU_BUTTONS_FIRST) == _savedUpdatingButtonsFirst &&
                    *(nint*)(thisMenu + MENU_BUTTONS_LAST) == _savedUpdatingButtonsFirst)
                {
                    *(nint*)(thisMenu + MENU_BUTTONS_LAST) = _savedUpdatingButtonsLast;
                }
                _savedUpdatingButtonsFirst = 0;
                _savedUpdatingButtonsLast = 0;
            }
            _activeUpdatingMenu = prevMenu;
            _combatMenuUpdateDepth--;
        }

        if (_combatMenuUpdateDepth == 0 && _pendingTurnKickoffTc != 0)
        {
            nint kickoffTc = _pendingTurnKickoffTc;
            _pendingTurnKickoffTc = 0;
            KickoffFirstVsTurnNow(kickoffTc);
        }

        try
        {
            if (thisMenu == 0 || !ModTheMewCore.IsReadablePub(thisMenu, 0x148))
                return;

            if (ShouldHaltTurns)
            {
                if (*(byte*)(thisMenu + MENU_SHOWING) != 0)
                    HideAndQuiesceCombatMenu();
                DisableAllCombatMenuButtons(thisMenu);
                return;
            }

            if (*(byte*)(thisMenu + MENU_SHOWING) == 0)
                return;
            if (*(nint*)(thisMenu + MENU_CURRENT_CHAR) == 0)
                return;

            nint activeChar = GetCurrentTurnCharacter();
            if (activeChar == 0 || !IsUndestroyedCharacter(activeChar))
                return;

            bool lockUi = SyncEngine.IsControlLocked(activeChar, VsHooks.ActiveTurnTaker);
            if (!lockUi && _state.Active)
            {
                if (TournamentAiMode || LocalOwnedFaction < 0)
                {
                    lockUi = true;
                }
                else if (LocalOwnedFaction > 0)
                {
                    int activeFaction = SyncEngine.GetFaction(activeChar);
                    if (activeFaction > 0 && activeFaction != LocalOwnedFaction)
                        lockUi = true;
                }
            }

            if (lockUi)
            {
                DisableAllCombatMenuButtons(thisMenu);
            }
        }
        catch { }
    }

    // ── Silent Default-Unit Clearing (`unit_remove_silent`) ──────────

    /// <summary>
    /// Clear combat units from the board cleanly via `TacticsObject::SafeDestroy(tobj, false)` +
    /// `Component::Destroy(tobj)`, setting `Level->permanent_prevent_loss = true` beforehand so
    /// removing default `Combat Debug` units never triggers campaign death/loss.
    /// </summary>
    public static int ClearArena(bool preserveVsCats = false)
    {
        nint tc = CombatHooks.LastTurnControl;
        if (tc == 0) return 0;

        EnsureDestroyedSetMatchesTurnControl(tc);

        // Protect campaign/battle state and hide/quiesce CombatMenu BEFORE destroying active units.
        // (`VsHooks.ButtonUpdateDetour` pumps main-thread work from inside `CombatMenu::update`'s button
        // loop @ 0x2B27CE; hiding and clamping `buttons._Mylast` prevents `CombatMenu::update` @ 0x2B25DC
        // from continuing its loop onto `"bEnd"` after `CombatMenu::hide` zeroes `current_character` +0x118.)
        SetPermanentPreventLoss(true);
        HideAndQuiesceCombatMenu();
        LobbyBridge.SetBanner("", 0);

        if (!preserveVsCats)
        {
            lock (_lock)
            {
                _state.Active = false;
                _state.MatchOver = false;
                _state.WinnerTeam = 0;
                _state.P1Alive = 0;
                _state.P2Alive = 0;
            }
        }

        CombatHooks.RefreshFromTurnControl(tc);
        var fighters = CollectDestroyCandidateCharacters(tc, preserveVsCats);

        nint safeDestroyAddr = GameResolver.TacticsObjectSafeDestroy;
        nint compDestroyAddr = GameResolver.ComponentDestroy;
        nint tcRemoveAddr = GameResolver.TurnControlRemoveCharacter;

        if (safeDestroyAddr == 0 || compDestroyAddr == 0)
        {
            ModTheMewCore.Log("[VsArena] ClearArena skipped: TacticsObjectSafeDestroy or ComponentDestroy unresolved");
            return 0;
        }

        var safeDestroy = (delegate* unmanaged[Cdecl]<nint, byte, void>)safeDestroyAddr;
        var compDestroy = (delegate* unmanaged[Cdecl]<nint, void>)compDestroyAddr;
        var tcRemove = tcRemoveAddr != 0 ? (delegate* unmanaged[Cdecl]<nint, nint, void>)tcRemoveAddr : null;

        int removed = 0;
        foreach (nint ch in fighters)
        {
            // Strict pre-touch validation: verify readable generational arena header + Component + live Entity
            // (`!Component.deleted` at `ch + 0x0F`, `!Entity.deleted` at `entity + 0x18`, and not in `_alreadyDestroyedChars`)
            // so a freed/poisoned corpse pointer is NEVER passed to `TurnControlRemoveCharacter` or `TacticsObjectSafeDestroy`.
            if (!IsDestroyableLiveCharacter(ch, out nint entity, out uint objId))
                continue;

            // Leave static terrain/walls/pillars intact so arena geometry stays playable
            int charType = *(int*)(ch + CombatHooks.CHAR_TYPE);
            bool isStatic = *(byte*)(ch + CombatHooks.CHAR_IS_STATIC) != 0;
            if (charType == 4 || isStatic) continue;

            if (preserveVsCats)
            {
                lock (_lock)
                {
                    if (_vsManagedChars.Contains(ch))
                        continue;
                }
            }

            try
            {
                MarkCharacterDestroyed(ch, objId);

                // 1. Purge `ch` from TurnControl (`current_turn` +0x68 & `current_round` +0x118) BEFORE
                //    destroying its TacticsObject/Entity (including dead corpses), zeroing `current_turn`
                //    first so `TurnControl::RemoveCharacter` (`0x8E5A8D`) does not invoke `Character::EndTurn`
                //    status/passive callbacks during arena teardown.
                if (ModTheMewCore.IsReadablePub(tc, 0x178))
                {
                    if (*(nint*)(tc + TC_CURRENT_TURN_CHAR) == ch)
                        *(nint*)(tc + TC_CURRENT_TURN_CHAR) = 0;

                    if (tcRemove != null)
                    {
                        try { tcRemove(tc, ch); } catch { }
                    }

                    // 2. If `pending_next_turn` (`tc + 0x70..+0x8F`) points at `ch`, clear it immediately.
                    if (*(nint*)(tc + TC_PENDING_TURN_CHAR) == ch)
                        ClearPendingNextTurn(tc);
                }

                // 3. Destroy BOTH `TacticsObject` and `Character` cleanly:
                //    - `TacticsObjectSafeDestroy(tobj, 0)` (`0x832B80`) unregisters from `TacticsGrid` / `StatusMenu`
                //      when `tobj->pending_removal` (`+0x60`) is still 0.
                //    - `ComponentDestroy(tobj)` (`0x94EBA0`) sets `entity->deleted = 1` (`+0x18`),
                //      `scene->any_deleted_entities = 1` (`+0x468`), and destroys all components on `entity`
                //      (setting `comp->deleted = 1` at `+0x0F`, `CachedActiveComponentLists[505].changed = 1`,
                //      and incrementing `*(ulong*)(comp - 8)`).
                //    - Also invoke `ComponentDestroy(ch)` if `ch` was detached from `tobj` or still has
                //      `Component.deleted == 0` and `Entity.deleted == 0`, guaranteeing the corpse `Character`
                //      itself is always marked deleted.
                nint tobj = ModTheMewCore.IsReadablePub(ch + CatSpawner.CHAR_TOBJ, 8)
                    ? *(nint*)(ch + CatSpawner.CHAR_TOBJ)
                    : 0;

                if (tobj != 0 &&
                    ModTheMewCore.IsReadablePub(tobj - 8, 0x168) &&
                    *(byte*)(tobj + COMP_DELETED) == 0)
                {
                    nint tobjEntity = *(nint*)(tobj + COMP_ENTITY);
                    if (tobjEntity != 0 &&
                        ModTheMewCore.IsReadablePub(tobjEntity, 0x40) &&
                        *(byte*)(tobjEntity + ENTITY_DELETED) == 0)
                    {
                        if (*(byte*)(tobj + TOBJ_PENDING_REMOVAL) == 0)
                            safeDestroy(tobj, 0);
                        compDestroy(tobj);
                    }
                }

                if (ModTheMewCore.IsReadablePub(ch - 8, 0x40) &&
                    *(byte*)(ch + COMP_DELETED) == 0 &&
                    ModTheMewCore.IsReadablePub(entity, 0x40) &&
                    *(byte*)(entity + ENTITY_DELETED) == 0)
                {
                    compDestroy(ch);
                }

                lock (_lock)
                {
                    _vsManagedChars.Remove(ch);
                    _state.P1Chars.Remove(ch);
                    _state.P2Chars.Remove(ch);
                }
                removed++;
            }
            catch (Exception ex)
            {
                ModTheMewCore.Log($"[VsArena] Unit removal warning for 0x{ch:X}: {ex.Message}");
            }
        }

        if (!preserveVsCats)
        {
            lock (_lock)
            {
                _vsManagedChars.Clear();
                _state.P1Chars.Clear();
                _state.P2Chars.Clear();
            }
        }

        // 4. Sweep any remaining expired Ref<Character> nodes in `tc->current_round` (`rdx = 0` @ 0x8E5AB4)
        //    and explicitly clear stale `pending_next_turn` (`tc + 0x70..+0x8F`) / `current_turn` (`+0x68`)
        //    / stale `current_action` (`+0x90`) referencing a destroyed unit.
        if (ModTheMewCore.IsReadablePub(tc, 0x178))
        {
            if (tcRemove != null)
            {
                try { tcRemove(tc, 0); } catch { }
            }

            if (!preserveVsCats)
            {
                *(nint*)(tc + TC_CURRENT_TURN_CHAR) = 0;
                ClearPendingNextTurn(tc);
                ClearStaleCurrentActionIfSourceDestroyed(tc);
            }
            else if (*(int*)(tc + TC_PENDING_TURN_KIND) != 9)
            {
                nint pendChar = *(nint*)(tc + TC_PENDING_TURN_CHAR);
                ulong pendGen = *(ulong*)(tc + TC_PENDING_TURN_GEN);
                if (pendChar == 0 || !IsLiveEligibleTurnCharacter(pendChar, requireCurrentVsMatch: false) ||
                    *(ulong*)(pendChar - 8) != pendGen)
                {
                    ClearPendingNextTurn(tc);
                }
            }
        }

        // 5. If standalone `ClearArena()` left 0 live combatants on the board, pause `TurnControl::NextTurn`
        //    (`_arenaClearedIdle = true`) until `StartMatch()` / `Rematch()` spawns new fighters.
        int remainingCombatants = CountLiveSceneCombatants(tc);
        if (remainingCombatants == 0)
        {
            _arenaClearedIdle = true;
            _loggedTurnHalt = false;
            TryHaltNextTurn(tc);
        }
        else
        {
            _arenaClearedIdle = false;
            UnfreezeTurnControl(tc);
        }

        if (removed > 0)
            System.Threading.Volatile.Write(ref _lastClearLevelTick, VsHooks.LevelTickSeq);

        CombatHooks.RefreshFromTurnControl(tc);
        ModTheMewCore.Log($"[VsArena] Cleared {removed} arena unit(s) (preserveVsCats={preserveVsCats}, remainingCombatants={remainingCombatants}, idlePaused={_arenaClearedIdle})");
        return removed;
    }

    private static long _lastClearLevelTick = -100;

    // ── Full VS Match Launch, Victory Tracking & Rematch ─────────────

    /// <summary>
    /// Clear default debug units, apply symmetric arena layout/cover, and spawn P1 (`faction = 1`)
    /// and P2 (`faction = 2`) retired-cat squads onto mirrored arena tiles in one atomic main-thread pass.
    /// </summary>
    public static bool StartMatch(
        ulong[] p1SaveIds,
        ulong[] p2SaveIds,
        string mode = "hotseat",
        int[][]? p1Spawns = null,
        int[][]? p2Spawns = null,
        string? arenaPreset = null)
    {
        if (p1SaveIds == null || p2SaveIds == null || (p1SaveIds.Length == 0 && p2SaveIds.Length == 0))
        {
            ModTheMewCore.Log("[VsArena] StartMatch rejected: empty P1 and P2 squads");
            return false;
        }

        nint tc = CombatHooks.LastTurnControl;
        if (tc == 0)
        {
            ModTheMewCore.Log("[VsArena] StartMatch failed: no active TurnControl (enter Combat Debug / Battle first)");
            return false;
        }

        string normMode = NormalizeMode(mode);
        ApplyModeFlags(normMode);

        string effectiveArena = !string.IsNullOrWhiteSpace(arenaPreset)
            ? arenaPreset.Trim()
            : ArenaMapLoader.ActivePresetName;
        var presetObj = ArenaMapLoader.GetPreset(effectiveArena);
        if (presetObj != null)
        {
            effectiveArena = presetObj.Id;
            ArenaMapLoader.SetActivePreset(effectiveArena);
        }

        SyncEngine.RngIsolationEnabled = true;
        SyncEngine.AimIsolationEnabled = true;
        SyncEngine.ResetCombatLocks();
        EnsureDestroyedSetMatchesTurnControl(tc);

        lock (_lock)
        {
            _state.WinnerTeam = 0;
            _state.MatchOver = false;
        }
        _arenaClearedIdle = false;
        _loggedTurnHalt = false;
        HudBridge.SetCustomStatus("");
        LobbyBridge.SetBanner("", 0);

        // Capture Scene*, TacticsGrid*, and board size BEFORE clearing default units so we keep the handles
        // even while 0 fighters remain momentarily on the board.
        nint scenePtr = CatSpawner.FindActiveWorld(tc);
        ArenaMapLoader.TryFindActiveBoard(out nint boardPtr);
        if (!CatSpawner.TryGetBoardSize(out int boardW, out int boardH))
        {
            boardW = 10;
            boardH = 10;
        }

        string playerCatDef = FindPlayerCatDefOrDefault();
        ResetLevelEndStateForMatch();

        // Clear all existing units (both previous VS clones and default Combat Debug cats/enemies)
        int removed = ClearArena(preserveVsCats: false);

        // CRITICAL ENGINE SAFETY: Component::Destroy marks old entities `deleted = 1` for end-of-frame
        // `Scene::FlushDeletedComponents()`. Spawning new cats in the SAME tick causes `OnSpawnCharacter`
        // to fire on doomed `deleted = 1` cats and queue `kind = 7` callbacks capturing freed arena slots!
        // When units were just cleared (< 2 Level::update frames ago), let Mewgenics's own end-of-frame
        // flush run first before spawning the new match.
        long lastClearTick = System.Threading.Volatile.Read(ref _lastClearLevelTick);
        bool needsFlushWait = VsHooks.HasMainThreadTick &&
            (removed > 0 || (lastClearTick >= 0 && (VsHooks.LevelTickSeq - lastClearTick) < 2));

        ulong[] p1Copy = (ulong[])p1SaveIds.Clone();
        ulong[] p2Copy = (ulong[])p2SaveIds.Clone();

        if (needsFlushWait)
        {
            // Keep requested squads in _state so status/rematch stay consistent during the ~32ms flush gap.
            lock (_lock)
            {
                _state.Active = false;
                _state.WinnerTeam = 0;
                _state.MatchOver = false;
                _state.P1SaveIds.Clear();
                _state.P1SaveIds.AddRange(p1Copy);
                _state.P2SaveIds.Clear();
                _state.P2SaveIds.AddRange(p2Copy);
                _state.Mode = normMode;
                _state.ArenaPreset = effectiveArena;
            }

            if (!SyncEngine.IsLikelyMainThread())
            {
                long targetTick = System.Threading.Volatile.Read(ref _lastClearLevelTick) + 2;
                long deadline = Environment.TickCount64 + 800;
                while (VsHooks.LevelTickSeq < targetTick && Environment.TickCount64 < deadline)
                    System.Threading.Thread.Sleep(5);

                bool deferredOk = false;
                bool ran = VsHooks.RunOnMainThreadSync(() =>
                {
                    deferredOk = SpawnMatchPhaseOnMainThread(
                        tc, scenePtr, boardPtr, boardW, boardH, playerCatDef,
                        p1Copy, p2Copy, normMode, effectiveArena, p1Spawns, p2Spawns);
                });
                return ran && deferredOk;
            }

            VsHooks.EnqueueAfterFlush(() =>
            {
                SpawnMatchPhaseOnMainThread(
                    tc, scenePtr, boardPtr, boardW, boardH, playerCatDef,
                    p1Copy, p2Copy, normMode, effectiveArena, p1Spawns, p2Spawns);
            });
            return true;
        }

        return SpawnMatchPhaseOnMainThread(
            tc, scenePtr, boardPtr, boardW, boardH, playerCatDef,
            p1Copy, p2Copy, normMode, effectiveArena, p1Spawns, p2Spawns);
    }

    private static bool SpawnMatchPhaseOnMainThread(
        nint tc,
        nint scenePtr,
        nint boardPtr,
        int boardW,
        int boardH,
        string playerCatDef,
        ulong[] p1SaveIds,
        ulong[] p2SaveIds,
        string normMode,
        string effectiveArena,
        int[][]? p1Spawns,
        int[][]? p2Spawns)
    {
        if (tc == 0) tc = CombatHooks.LastTurnControl;
        if (tc == 0) return false;
        if (scenePtr == 0) scenePtr = CatSpawner.FindActiveWorld(tc);
        if (boardPtr == 0) ArenaMapLoader.TryFindActiveBoard(out boardPtr);

        // Apply symmetric arena layout (clear asymmetric props + spawn mirrored cover pillars/rocks)
        var layout = ArenaMapLoader.ApplyArenaLayout(boardPtr, effectiveArena);
        if (layout.Ok && layout.BoardWidth > 0 && layout.BoardHeight > 0)
        {
            boardW = layout.BoardWidth;
            boardH = layout.BoardHeight;
        }

        if (p1Spawns == null || p2Spawns == null)
        {
            var (symP1, symP2) = ArenaMapLoader.GetSymmetricSpawns(
                effectiveArena, boardW, boardH, p1SaveIds.Length, p2SaveIds.Length, boardPtr);
            p1Spawns ??= symP1;
            p2Spawns ??= symP2;
        }

        var spawnedP1 = new List<nint>(p1SaveIds.Length);
        var spawnedP2 = new List<nint>(p2SaveIds.Length);

        int maxX = Math.Max(2, boardW - 2);
        int maxY = Math.Max(2, boardH - 2);
        int leftX = Math.Clamp(2, 1, maxX);
        int rightX = Math.Clamp(boardW >= 10 ? boardW - 3 : 8, leftX + 1, Math.Max(leftX + 1, boardW - 1));

        for (int i = 0; i < p1SaveIds.Length; i++)
        {
            int tx = p1Spawns != null && i < p1Spawns.Length && p1Spawns[i].Length >= 2
                ? p1Spawns[i][0]
                : leftX;
            int ty = p1Spawns != null && i < p1Spawns.Length && p1Spawns[i].Length >= 2
                ? p1Spawns[i][1]
                : Math.Clamp(2 + i * 2, 1, maxY);

            int catId = (int)p1SaveIds[i];
            byte[]? blob = CatDatabase.ReadCatRawBlob(catId, out string catName);
            if (blob == null) continue;

            var sr = CatSpawner.SpawnCatFromRawBlobOnMainThread(
                blob, catName, catId, tx, ty, faction: 1, faceX: 1, faceY: 0, defName: playerCatDef, explicitWorld: scenePtr);
            if (sr.Ok && sr.CharPtr != 0)
            {
                UnmarkCharacterDestroyedOnReuse(sr.CharPtr);
                spawnedP1.Add(sr.CharPtr);
                if (LocalOwnedFaction == 2 || TournamentAiMode)
                    SyncEngine.SetControlLockPtr(sr.CharPtr, true);
            }
        }

        for (int i = 0; i < p2SaveIds.Length; i++)
        {
            int tx = p2Spawns != null && i < p2Spawns.Length && p2Spawns[i].Length >= 2
                ? p2Spawns[i][0]
                : rightX;
            int ty = p2Spawns != null && i < p2Spawns.Length && p2Spawns[i].Length >= 2
                ? p2Spawns[i][1]
                : Math.Clamp(2 + i * 2, 1, maxY);

            int catId = (int)p2SaveIds[i];
            byte[]? blob = CatDatabase.ReadCatRawBlob(catId, out string catName);
            if (blob == null) continue;

            var sr = CatSpawner.SpawnCatFromRawBlobOnMainThread(
                blob, catName, catId, tx, ty, faction: 2, faceX: -1, faceY: 0, defName: playerCatDef, explicitWorld: scenePtr);
            if (sr.Ok && sr.CharPtr != 0)
            {
                UnmarkCharacterDestroyedOnReuse(sr.CharPtr);
                spawnedP2.Add(sr.CharPtr);
                if (LocalOwnedFaction == 1 || TournamentAiMode)
                    SyncEngine.SetControlLockPtr(sr.CharPtr, true);
            }
        }

        if (spawnedP1.Count == 0 && spawnedP2.Count == 0)
        {
            ModTheMewCore.Log("[VsArena] StartMatch failed: zero cats spawned");
            return false;
        }

        lock (_lock)
        {
            _vsManagedChars.Clear();
            foreach (nint p in spawnedP1) _vsManagedChars.Add(p);
            foreach (nint p in spawnedP2) _vsManagedChars.Add(p);

            _state.P1Chars.Clear();
            _state.P1Chars.AddRange(spawnedP1);
            _state.P2Chars.Clear();
            _state.P2Chars.AddRange(spawnedP2);

            _state.P1SaveIds.Clear();
            _state.P1SaveIds.AddRange(p1SaveIds);
            _state.P2SaveIds.Clear();
            _state.P2SaveIds.AddRange(p2SaveIds);

            _state.Mode = normMode;
            _state.ArenaPreset = effectiveArena;
            _state.P1Alive = CountLivingLocked(_state.P1Chars, dyingExclude: 0);
            _state.P2Alive = CountLivingLocked(_state.P2Chars, dyingExclude: 0);
            _state.WinnerTeam = 0;
            _state.MatchOver = false;
            _state.RoundCount = ReadTurnControlRound(tc);
            _state.AutoEndBattle = AutoEndBattleOnWin;
            _state.Active = true;
        }

        _arenaClearedIdle = false;
        _loggedTurnHalt = false;
        UnfreezeTurnControl(tc);
        ResetLevelEndStateForMatch();
        CombatHooks.RefreshFromTurnControl(tc);
        RequestOrRunFirstVsTurn(tc);

        EmitArenaEvent("vs.matchStarted", ctx =>
        {
            ctx["mode"] = normMode;
            ctx["arena"] = effectiveArena;
            ctx["arenaPreset"] = effectiveArena;
            ctx["p1Count"] = spawnedP1.Count;
            ctx["p2Count"] = spawnedP2.Count;
            ctx["p1Alive"] = _state.P1Alive;
            ctx["p2Alive"] = _state.P2Alive;
            ctx["humanP2"] = HumanP2Enabled;
            ctx["tournamentAi"] = TournamentAiMode;
        });

        ModTheMewCore.Log($"[VsArena] Match started ({normMode}, arena={effectiveArena}): P1={spawnedP1.Count} vs P2={spawnedP2.Count} (HumanP2={HumanP2Enabled}, AI={TournamentAiMode})");
        return true;
    }

    /// <summary>Callback invoked when any Character dies (`Phase5Hooks.OnCharacterDied` compatible).</summary>
    public static void OnCharacterDied(nint charPtr, int faction)
    {
        lock (_lock)
        {
            if (!_state.Active) return;
            _state.P1Alive = CountLivingLocked(_state.P1Chars, dyingExclude: charPtr);
            _state.P2Alive = CountLivingLocked(_state.P2Chars, dyingExclude: charPtr);
            _state.RoundCount = ReadTurnControlRound(CombatHooks.LastTurnControl);
        }
        CheckVictory(dyingCharExclude: charPtr);
    }

    /// <summary>Re-evaluate living P1/P2 squad counts and fire `vs.matchEnded` if a team has won.</summary>
    public static int CheckVictory(nint dyingCharExclude = 0)
    {
        int winner = 0;
        int p1Alive, p2Alive, round;
        string mode;
        bool autoEnd;

        lock (_lock)
        {
            if (!_state.Active) return _state.WinnerTeam;
            if (_state.WinnerTeam != 0) return _state.WinnerTeam;

            _state.P1Alive = CountLivingLocked(_state.P1Chars, dyingCharExclude);
            _state.P2Alive = CountLivingLocked(_state.P2Chars, dyingCharExclude);
            _state.RoundCount = ReadTurnControlRound(CombatHooks.LastTurnControl);

            bool hadBothSides = _state.P1Chars.Count > 0 && _state.P2Chars.Count > 0;
            if (hadBothSides)
            {
                if (_state.P1Alive <= 0 && _state.P2Alive <= 0)
                    winner = 3; // draw
                else if (_state.P2Alive <= 0)
                    winner = 1; // P1 wins
                else if (_state.P1Alive <= 0)
                    winner = 2; // P2 wins
            }

            if (winner == 0)
                return 0;

            _state.WinnerTeam = winner;
            _state.MatchOver = true;
            p1Alive = _state.P1Alive;
            p2Alive = _state.P2Alive;
            round = _state.RoundCount;
            mode = _state.Mode;
            autoEnd = _state.AutoEndBattle || AutoEndBattleOnWin;
        }

        string label = winner == 1 ? "P1" : (winner == 2 ? "P2" : "DRAW");
        string victoryStatus = winner switch
        {
            1 => "MATCH OVER — Player 1 Wins! Click Rematch or Clear Arena.",
            2 => "MATCH OVER — Player 2 Wins! Click Rematch or Clear Arena.",
            _ => "MATCH OVER — Draw! Click Rematch or Clear Arena.",
        };

        ModTheMewCore.Log($"[VsArena] MATCH ENDED — Winner: {label} (mode={mode}, P1Alive={p1Alive}, P2Alive={p2Alive}, round={round})");
        ModTheMewCore.Log($"[VsArena] {victoryStatus}");

        string victoryBanner = (winner == 1 || winner == 2)
            ? $"PLAYER {winner} WINS! Click Rematch or Clear Arena."
            : "DRAW! Click Rematch or Clear Arena.";
        LobbyBridge.SetBanner(victoryBanner, winner);

        if (!autoEnd)
        {
            _loggedTurnHalt = false;
            FreezeTurnControlOnMatchEnd(CombatHooks.LastTurnControl);
            HudBridge.SetCustomStatus(victoryStatus);
            HudBridge.AppendLog($"[VS] {victoryStatus}");
            LobbyBridge.SetStatus(victoryStatus);
            LobbyBridge.SetVisible(true);
        }

        EmitArenaEvent("vs.matchEnded", ctx =>
        {
            ctx["winnerTeam"] = winner;
            ctx["winnerLabel"] = label;
            ctx["matchOver"] = true;
            ctx["mode"] = mode;
            ctx["p1Alive"] = p1Alive;
            ctx["p2Alive"] = p2Alive;
            ctx["roundCount"] = round;
        });

        if (autoEnd)
            TriggerCleanWin();

        return winner;
    }

    /// <summary>
    /// Set `Level->signal_win = true` (`Level + 0x1A9 = 1`), matching `KaijuWinCon::OnCharacterDies`'s
    /// verified native battle-victory trigger.
    /// </summary>
    public static bool TriggerCleanWin()
    {
        if (!TryFindActiveLevel(out nint levelPtr))
            return false;
        if (!ModTheMewCore.IsReadablePub(levelPtr + LEVEL_SIGNAL_WIN, 4))
            return false;

        *(byte*)(levelPtr + LEVEL_PERM_PREVENT_LOSS) = 1;
        *(byte*)(levelPtr + LEVEL_SIGNAL_WIN) = 1;
        ModTheMewCore.Log($"[VsArena] Triggered clean Level->signal_win on Level* 0x{levelPtr:X}");
        return true;
    }

    /// <summary>Restart the most recently configured VS match with fresh retired-cat clones.</summary>
    public static bool Rematch()
    {
        ulong[] p1;
        ulong[] p2;
        string mode;
        string arena;
        lock (_lock)
        {
            if (_state.P1SaveIds.Count == 0 && _state.P2SaveIds.Count == 0)
                return false;
            _state.WinnerTeam = 0;
            _state.MatchOver = false;
            p1 = _state.P1SaveIds.ToArray();
            p2 = _state.P2SaveIds.ToArray();
            mode = _state.Mode;
            arena = _state.ArenaPreset;
        }
        _arenaClearedIdle = false;
        _loggedTurnHalt = false;
        LobbyBridge.SetBanner("", 0);
        return StartMatch(p1, p2, mode, arenaPreset: arena);
    }

    /// <summary>Reset VS match tracking state and clear turn locks.</summary>
    public static void Reset()
    {
        lock (_lock)
        {
            _state.Active = false;
            _state.MatchOver = false;
            _state.P1Chars.Clear();
            _state.P2Chars.Clear();
            _state.P1Alive = 0;
            _state.P2Alive = 0;
            _state.WinnerTeam = 0;
            _state.RoundCount = 0;
            _vsManagedChars.Clear();
        }
        _arenaClearedIdle = false;
        _loggedTurnHalt = false;
        LocalOwnedFaction = 0;
        TournamentAiMode = false;
        SyncEngine.ResetCombatLocks();
        UnfreezeTurnControl(CombatHooks.LastTurnControl);
        HudBridge.SetCustomStatus("");
        LobbyBridge.SetBanner("", 0);
    }

    public static string GetStateSummary()
    {
        lock (_lock)
        {
            if (!_state.Active)
                return $"VS:idle (arena={ArenaMapLoader.ActivePresetName}, HumanP2={HumanP2Enabled}, AI={TournamentAiMode})";
            string win = _state.WinnerTeam switch { 1 => "P1", 2 => "P2", 3 => "DRAW", _ => "ongoing" };
            return $"VS:{_state.Mode} arena={_state.ArenaPreset} P1={_state.P1Alive}/{_state.P1Chars.Count} vs P2={_state.P2Alive}/{_state.P2Chars.Count} round={_state.RoundCount} winner={win}";
        }
    }

    // ── Internal Scene / Level / Character Helpers ───────────────────

    public static bool SetPermanentPreventLoss(bool enabled)
    {
        if (!TryFindActiveLevel(out nint levelPtr)) return false;
        if (!ModTheMewCore.IsReadablePub(levelPtr + LEVEL_PERM_PREVENT_LOSS, 2)) return false;
        byte v = (byte)(enabled ? 1 : 0);
        *(byte*)(levelPtr + LEVEL_PREVENT_LOSS) = v;
        *(byte*)(levelPtr + LEVEL_PERM_PREVENT_LOSS) = v;
        return true;
    }

    /// <summary>
    /// Locate active `glaiel::Level*` in O(1) via `Scene->CachedActiveComponentLists[0x4BE]`
    /// (verified from `Component::FindObjectOfType&lt;Level&gt;` @ RVA `0x49B40`).
    /// </summary>
    public static bool TryFindActiveLevel(out nint levelPtr)
    {
        levelPtr = 0;
        nint tc = CombatHooks.LastTurnControl;
        nint scene = CatSpawner.FindActiveWorld(tc);
        if (scene == 0 || !ModTheMewCore.IsReadablePub(scene, 0x30))
            return false;

        // Primary path: Scene + 0x20 (`CachedActiveComponentLists`) -> +0x4BE0 (`Level` typeId 1214)
        nint cachedLists = *(nint*)(scene + SCENE_CACHED_ACTIVE_LISTS);
        if (cachedLists != 0 && ModTheMewCore.IsReadablePub(cachedLists + LEVEL_ACTIVE_LIST_OFFSET, 8))
        {
            nint entry = *(nint*)(cachedLists + LEVEL_ACTIVE_LIST_OFFSET);
            if (entry != 0 && ModTheMewCore.IsReadablePub(entry, 0x18))
            {
                int count = *(int*)(entry + 0x0C);
                nint data = *(nint*)(entry + 0x10);
                if (count > 0 && data != 0 && ModTheMewCore.IsReadablePub(data, 8))
                {
                    nint cand = *(nint*)data;
                    if (cand != 0 && ModTheMewCore.IsReadablePub(cand, 0x1C0))
                    {
                        levelPtr = cand;
                        return true;
                    }
                }
            }
        }

        // Secondary path: Scene + 0x18 (`ComponentLists`, CustomVectorInterface<Component*>[typeId])
        nint rawLists = *(nint*)(scene + SCENE_RAW_COMP_LISTS);
        if (rawLists != 0 && ModTheMewCore.IsReadablePub(rawLists + LEVEL_ACTIVE_LIST_OFFSET, 0x10))
        {
            nint vec = rawLists + LEVEL_ACTIVE_LIST_OFFSET;
            int count = *(int*)(vec + 0x04);
            nint data = *(nint*)(vec + 0x08);
            if (count > 0 && data != 0 && ModTheMewCore.IsReadablePub(data, 8))
            {
                nint cand = *(nint*)data;
                if (cand != 0 && ModTheMewCore.IsReadablePub(cand, 0x1C0))
                {
                    levelPtr = cand;
                    return true;
                }
            }
        }

        return false;
    }

    private static bool TryFindCharacterOnEntity(nint entityPtr, out nint charPtr)
    {
        charPtr = 0;
        if (entityPtr == 0 || !ModTheMewCore.IsReadablePub(entityPtr, 0x30))
            return false;
        if (*(byte*)(entityPtr + ENTITY_DELETED) != 0)
            return false;

        int count = *(int*)(entityPtr + ENTITY_COMP_COUNT);
        nint data = *(nint*)(entityPtr + ENTITY_COMP_DATA);
        if (count <= 0 || count > 64 || data == 0 || !ModTheMewCore.IsReadablePub(data, count * 8))
            return false;

        for (int i = 0; i < count; i++)
        {
            nint comp = *(nint*)(data + i * 8);
            if (comp == 0 || !ModTheMewCore.IsReadablePub(comp, 0x40)) continue;
            if (*(byte*)(comp + COMP_DELETED) != 0) continue;
            nint vt = *(nint*)comp;
            if (vt == 0 || !ModTheMewCore.IsReadablePub(vt, 0x10)) continue;
            nint getTypeFn = *(nint*)(vt + 0x08); // Component::GetObjectType()
            if (getTypeFn == 0) continue;
            try
            {
                int typeId = ((delegate* unmanaged[Cdecl]<nint, int>)getTypeFn)(comp);
                if (typeId == TYPEID_CHARACTER)
                {
                    charPtr = comp;
                    return true;
                }
            }
            catch { }
        }
        return false;
    }

    private static void DisableAllCombatMenuButtons(nint thisMenu)
    {
        if (thisMenu == 0 || !ModTheMewCore.IsReadablePub(thisMenu, 0x148))
            return;

        *(byte*)(thisMenu + MENU_END_TURN_DISABLED) = 1;
        nint first = *(nint*)(thisMenu + MENU_BUTTONS_FIRST);
        nint last = *(nint*)(thisMenu + MENU_BUTTONS_LAST);
        if (first != 0 && last > first)
        {
            int count = (int)((last - first) / 8);
            if (count > 0 && count <= 32 && ModTheMewCore.IsReadablePub(first, count * 8))
            {
                for (int i = 0; i < count; i++)
                {
                    nint btn = *(nint*)(first + i * 8);
                    if (btn != 0 && ModTheMewCore.IsReadablePub(btn + BUTTON_STATE, 4))
                        *(int*)(btn + BUTTON_STATE) = BUTTON_STATE_DISABLED;
                }
            }
        }
    }

    /// <summary>
    /// Invoked from `VsHooks.NextTurnDetour` (and `BeginTurnDetour` / `ClearArena`). When `ShouldHaltTurns`
    /// is true, clears any active/pending turn and parks `TurnControl::battle_start_delay` (`tc + 0x170`)
    /// so `TurnControl::AnyPendingAnimations` (`0x8E343C`) cleanly pauses `TurnControl::update` without
    /// spinning `NextTurn` or ticking bleed/status upkeep on surviving fighters.
    /// </summary>
    public static bool TryHaltNextTurn(nint tc)
    {
        if (!ShouldHaltTurns)
            return false;

        if (tc == 0)
            tc = CombatHooks.LastTurnControl;

        if (tc != 0 && ModTheMewCore.IsReadablePub(tc, 0x178))
        {
            *(nint*)(tc + TC_CURRENT_TURN_CHAR) = 0;
            ClearPendingNextTurn(tc);
            *(double*)(tc + TC_BATTLE_START_DELAY) = FROZEN_TURN_DELAY_SEC;
        }

        HideAndQuiesceCombatMenu();

        if (!_loggedTurnHalt)
        {
            _loggedTurnHalt = true;
            string reason = IsMatchFrozen ? "VS match over (winner resolved)" : "arena cleared (0 combatants)";
            ModTheMewCore.Log($"[VsArena] Halted TurnControl::NextTurn ({reason})");
        }

        return true;
    }

    private static void FreezeTurnControlOnMatchEnd(nint tc)
    {
        if (tc != 0 && ModTheMewCore.IsReadablePub(tc, 0x178))
        {
            // Zero `current_turn` and `pending_next_turn` immediately so the surviving winner cannot take
            // extra actions or suffer `Character::EndTurn` status/bleed damage ticks; let any in-flight
            // killing-blow animation finish before `TryHaltNextTurn` parks `battle_start_delay`.
            *(nint*)(tc + TC_CURRENT_TURN_CHAR) = 0;
            ClearPendingNextTurn(tc);
            if (*(int*)(tc + TC_CURRENT_ACTION_KIND) == 0 && *(ulong*)(tc + TC_QUEUED_ACTIONS_SIZE) == 0)
            {
                *(double*)(tc + TC_BATTLE_START_DELAY) = FROZEN_TURN_DELAY_SEC;
            }
        }
        HideAndQuiesceCombatMenu();
    }

    private static void UnfreezeTurnControl(nint tc)
    {
        if (tc != 0 && ModTheMewCore.IsReadablePub(tc + TC_BATTLE_START_DELAY, 8))
        {
            if (*(double*)(tc + TC_BATTLE_START_DELAY) >= 0.0)
                *(double*)(tc + TC_BATTLE_START_DELAY) = -1.0;
        }
    }

    private static void EnsureDestroyedSetMatchesTurnControl(nint tc)
    {
        lock (_lock)
        {
            if (_trackedDestroyTurnControl != tc)
            {
                _trackedDestroyTurnControl = tc;
                _alreadyDestroyedChars.Clear();
                _destroyedCharObjIds.Clear();
            }
        }
    }

    private static void MarkCharacterDestroyed(nint ch, uint objId)
    {
        if (ch == 0) return;
        lock (_lock)
        {
            _alreadyDestroyedChars.Add(ch);
            _destroyedCharObjIds[ch] = objId;
        }
    }

    private static void UnmarkCharacterDestroyedOnReuse(nint ch)
    {
        if (ch == 0) return;
        lock (_lock)
        {
            _alreadyDestroyedChars.Remove(ch);
            _destroyedCharObjIds.Remove(ch);
        }
    }

    private static bool IsUndestroyedCharacter(nint ch)
    {
        return IsDestroyableLiveCharacter(ch, out _, out _);
    }

    private static bool IsDestroyableLiveCharacter(nint ch, out nint entity, out uint objId)
    {
        entity = 0;
        objId = 0;

        if (ch == 0 || !ModTheMewCore.IsReadablePub(ch - 8, 0xD30))
            return false;

        if (*(byte*)(ch + COMP_DELETED) != 0)
            return false;

        objId = *(uint*)(ch + COMP_OBJ_ID);
        lock (_lock)
        {
            if (_alreadyDestroyedChars.Contains(ch))
            {
                // `Character::Character()` (`0x367269..0x367278`) assigns a strictly monotonic `Component::_objid`
                // (`ch + 0x08`) from `Component::_objid_counter`. If `VirtualGenerationalArenaAllocator` later
                // reuses slot `ch` for a newly constructed `Character` (`deleted == 0` and fresh `objId`), unmark
                // it; otherwise reject the already-destroyed slot so it is never destroyed twice.
                if (!_destroyedCharObjIds.TryGetValue(ch, out uint prevObjId) || prevObjId == objId)
                    return false;
                _alreadyDestroyedChars.Remove(ch);
                _destroyedCharObjIds.Remove(ch);
            }
        }

        nint vt = *(nint*)ch;
        if (vt == 0 || !ModTheMewCore.IsReadablePub(vt, 0x40))
            return false;

        entity = *(nint*)(ch + COMP_ENTITY);
        if (entity == 0 || !ModTheMewCore.IsReadablePub(entity, 0x40))
            return false;

        if (*(byte*)(entity + ENTITY_DELETED) != 0)
            return false;

        nint scene = *(nint*)(entity + ENTITY_SCENE);
        if (scene == 0 || !ModTheMewCore.IsReadablePub(scene, 0x4E0) || *(byte*)(scene + SCENE_DELETED) != 0)
            return false;

        int compCount = *(int*)(entity + ENTITY_COMP_COUNT);
        nint compData = *(nint*)(entity + ENTITY_COMP_DATA);
        if (compCount <= 0 || compCount > 128 || compData == 0 || !ModTheMewCore.IsReadablePub(compData, compCount * 8))
            return false;

        return true;
    }

    private static List<nint> CollectDestroyCandidateCharacters(nint tc, bool preserveVsCats)
    {
        var result = new List<nint>();
        var seen = new HashSet<nint>();

        // 1. Direct ground-truth enumeration from `Scene->ComponentLists[505]` (`scene + 0x18 + 0x1F90`),
        //    independent of lazy `CachedActiveComponentLists[505]` rebuilds.
        nint scene = CatSpawner.FindActiveWorld(tc);
        if (scene != 0 && ModTheMewCore.IsReadablePub(scene, 0x30))
        {
            nint rawLists = *(nint*)(scene + SCENE_RAW_COMP_LISTS);
            if (rawLists != 0 && ModTheMewCore.IsReadablePub(rawLists + CHARACTER_LIST_OFFSET, 0x10))
            {
                nint vec = rawLists + CHARACTER_LIST_OFFSET;
                int count = *(int*)(vec + 0x04);
                nint data = *(nint*)(vec + 0x08);
                if (count > 0 && count <= 512 && data != 0 && ModTheMewCore.IsReadablePub(data, count * 8))
                {
                    for (int i = 0; i < count; i++)
                    {
                        nint cand = *(nint*)(data + i * 8);
                        if (cand != 0 && seen.Add(cand))
                            result.Add(cand);
                    }
                }
            }
        }

        // 2. Any pointers cached in `CombatHooks` or `_vsManagedChars` (each validated by `IsDestroyableLiveCharacter`
        //    before touching, so stale freed entries are safely ignored).
        foreach (nint p in CombatHooks.GetOrderedFighterAddresses())
        {
            if (p != 0 && seen.Add(p))
                result.Add(p);
        }

        if (!preserveVsCats)
        {
            lock (_lock)
            {
                foreach (nint p in _vsManagedChars)
                {
                    if (p != 0 && seen.Add(p))
                        result.Add(p);
                }
            }
        }

        return result;
    }

    private static int CountLiveSceneCombatants(nint tc)
    {
        nint scene = CatSpawner.FindActiveWorld(tc);
        if (scene == 0 || !ModTheMewCore.IsReadablePub(scene, 0x30))
            return 0;

        nint rawLists = *(nint*)(scene + SCENE_RAW_COMP_LISTS);
        if (rawLists == 0 || !ModTheMewCore.IsReadablePub(rawLists + CHARACTER_LIST_OFFSET, 0x10))
            return 0;

        nint vec = rawLists + CHARACTER_LIST_OFFSET;
        int count = *(int*)(vec + 0x04);
        nint data = *(nint*)(vec + 0x08);
        if (count <= 0 || count > 512 || data == 0 || !ModTheMewCore.IsReadablePub(data, count * 8))
            return 0;

        int liveCombatants = 0;
        for (int i = 0; i < count; i++)
        {
            nint ch = *(nint*)(data + i * 8);
            if (!IsDestroyableLiveCharacter(ch, out _, out _))
                continue;
            if (*(byte*)(ch + COMP_ENABLED) == 0 || *(byte*)(ch + COMP_ENTITY_ENABLED) == 0)
                continue;

            int charType = *(int*)(ch + CombatHooks.CHAR_TYPE);
            bool isStatic = *(byte*)(ch + CombatHooks.CHAR_IS_STATIC) != 0;
            if (charType == 4 || isStatic)
                continue;

            liveCombatants++;
        }

        return liveCombatants;
    }

    private static void ClearStaleCurrentActionIfSourceDestroyed(nint tc)
    {
        if (tc == 0 || !ModTheMewCore.IsReadablePub(tc, 0x120))
            return;
        if (*(int*)(tc + TC_CURRENT_ACTION_KIND) != 2)
            return;

        nint srcChar = *(nint*)(tc + TC_CURRENT_ACTION_SRC_CHAR);
        ulong srcGen = *(ulong*)(tc + TC_CURRENT_ACTION_SRC_GEN);
        if (srcChar == 0 ||
            !IsDestroyableLiveCharacter(srcChar, out _, out _) ||
            *(ulong*)(srcChar - 8) != srcGen)
        {
            *(int*)(tc + TC_CURRENT_ACTION_KIND) = 0;
        }
    }

    private static void HideAndQuiesceCombatMenu()
    {
        nint menu = _activeUpdatingMenu != 0 ? _activeUpdatingMenu : TryFindActiveCombatMenu();
        if (menu == 0 || !ModTheMewCore.IsReadablePub(menu, 0x148))
            return;

        try
        {
            nint hideAddr = GameResolver.CombatMenuHide;
            if (hideAddr != 0 && *(byte*)(menu + MENU_SHOWING) != 0)
            {
                ((delegate* unmanaged[Cdecl]<nint, void>)hideAddr)(menu);
            }
            else
            {
                *(nint*)(menu + MENU_CURRENT_CHAR) = 0;
                *(nint*)(menu + MENU_CURRENT_CHAR + 8) = 0;
                *(byte*)(menu + MENU_SHOWING) = 0;
            }
        }
        catch (Exception ex)
        {
            ModTheMewCore.Log($"[VsArena] CombatMenuHide warning: {ex.Message}");
        }

        // If invoked re-entrantly while `CombatMenu::update` is iterating `buttons` (`0x2B1EE0..0x2B2800`),
        // clamp `_Mylast = _Myfirst` so `0x2B27EC..0x2B2800` terminates the loop cleanly on return from
        // `Button::update` (`0x2B27CE`); `CombatMenuUpdateDetour`'s `finally` restores `_Mylast` immediately.
        if (_combatMenuUpdateDepth > 0 && _activeUpdatingMenu == menu &&
            ModTheMewCore.IsReadablePub(menu + MENU_BUTTONS_FIRST, 16))
        {
            nint first = *(nint*)(menu + MENU_BUTTONS_FIRST);
            nint last = *(nint*)(menu + MENU_BUTTONS_LAST);
            if (first != 0 && last > first)
            {
                if (_savedUpdatingButtonsLast == 0)
                {
                    _savedUpdatingButtonsFirst = first;
                    _savedUpdatingButtonsLast = last;
                }
                *(nint*)(menu + MENU_BUTTONS_LAST) = first;
            }
        }
    }

    private static nint TryFindActiveCombatMenu()
    {
        if (_lastKnownCombatMenu != 0 && ModTheMewCore.IsReadablePub(_lastKnownCombatMenu, 0x148))
            return _lastKnownCombatMenu;

        nint scene = CatSpawner.FindActiveWorld(CombatHooks.LastTurnControl);
        if (scene == 0 || !ModTheMewCore.IsReadablePub(scene, 0x30))
            return 0;

        nint cachedLists = *(nint*)(scene + SCENE_CACHED_ACTIVE_LISTS);
        if (cachedLists != 0 && ModTheMewCore.IsReadablePub(cachedLists + COMBAT_MENU_LIST_OFFSET, 8))
        {
            nint entry = *(nint*)(cachedLists + COMBAT_MENU_LIST_OFFSET);
            if (entry != 0 && ModTheMewCore.IsReadablePub(entry, 0x18))
            {
                int count = *(int*)(entry + 0x0C);
                nint data = *(nint*)(entry + 0x10);
                if (count > 0 && data != 0 && ModTheMewCore.IsReadablePub(data, 8))
                {
                    nint cand = *(nint*)data;
                    if (cand != 0 && ModTheMewCore.IsReadablePub(cand, 0x148))
                    {
                        _lastKnownCombatMenu = cand;
                        return cand;
                    }
                }
            }
        }

        return 0;
    }

    private static void RequestOrRunFirstVsTurn(nint tc)
    {
        if (tc == 0) return;
        if (_combatMenuUpdateDepth > 0)
        {
            _pendingTurnKickoffTc = tc;
            return;
        }
        KickoffFirstVsTurnNow(tc);
    }

    /// <summary>
    /// Reset `glaiel::Turn` `pending_next_turn` (`tc + 0x70..+0x8F`, pure 32-byte POD struct) to its exact
    /// `Turn::clear()` state (`0x8E4C71..0x8E4CA5`: `kind = 9`, `character = {0, 0}`, `uid = -1`).
    /// </summary>
    private static void ClearPendingNextTurn(nint tc)
    {
        if (tc == 0 || !ModTheMewCore.IsReadablePub(tc + TC_PENDING_TURN_KIND, 0x20))
            return;
        *(int*)(tc + TC_PENDING_TURN_KIND) = 9;
        *(int*)(tc + TC_PENDING_TURN_PAD) = 0;
        *(nint*)(tc + TC_PENDING_TURN_CHAR) = 0;
        *(ulong*)(tc + TC_PENDING_TURN_GEN) = 0;
        *(long*)(tc + TC_PENDING_TURN_UID) = -1L;
    }

    private static void ResetLevelEndStateForMatch()
    {
        if (!TryFindActiveLevel(out nint levelPtr))
            return;
        if (!ModTheMewCore.IsReadablePub(levelPtr + LEVEL_END_TIMER, 0x10))
            return;

        *(double*)(levelPtr + LEVEL_END_TIMER) = 0.0;
        *(byte*)(levelPtr + LEVEL_WON) = 0;
        *(byte*)(levelPtr + LEVEL_SIGNAL_WIN) = 0;
        *(byte*)(levelPtr + LEVEL_LOST) = 0;
        *(byte*)(levelPtr + LEVEL_PREVENT_LOSS) = 1;
        *(byte*)(levelPtr + LEVEL_PERM_PREVENT_LOSS) = 1;
        *(byte*)(levelPtr + LEVEL_DID_COMBAT_END) = 0;
    }

    private static bool IsLiveEligibleTurnCharacter(nint ch, bool requireCurrentVsMatch)
    {
        if (ch == 0 || !ModTheMewCore.IsReadablePub(ch - 8, 0xD30))
            return false;
        if (*(byte*)(ch + COMP_DELETED) != 0 || *(byte*)(ch + COMP_ENABLED) == 0)
            return false;

        nint ent = *(nint*)(ch + COMP_ENTITY);
        if (ent == 0 || !ModTheMewCore.IsReadablePub(ent, 0x20) || *(byte*)(ent + ENTITY_DELETED) != 0)
            return false;

        nint tobj = *(nint*)(ch + CatSpawner.CHAR_TOBJ);
        if (tobj != 0 && ModTheMewCore.IsReadablePub(tobj, 0xA0) && *(byte*)(tobj + TOBJ_PENDING_REMOVAL) != 0)
            return false;

        if (*(byte*)(ch + SyncEngine.CHAR_DEAD) != 0 || *(int*)(ch + SyncEngine.CHAR_HP) <= 0)
            return false;

        if (requireCurrentVsMatch)
        {
            lock (_lock)
            {
                if (_state.Active && !_vsManagedChars.Contains(ch))
                    return false;
            }
        }

        return true;
    }

    private static nint PickFirstLiveMatchCharacter()
    {
        List<nint> candidates;
        lock (_lock)
        {
            candidates = new List<nint>(_state.P1Chars.Count + _state.P2Chars.Count);
            candidates.AddRange(_state.P1Chars);
            candidates.AddRange(_state.P2Chars);
        }

        for (int i = 0; i < candidates.Count; i++)
        {
            nint ch = candidates[i];
            if (IsLiveEligibleTurnCharacter(ch, requireCurrentVsMatch: true))
                return ch;
        }
        return 0;
    }

    /// <summary>
    /// Advance `TurnControl` onto the first spawned VS fighter immediately (`TurnControl::NextTurn` +
    /// `TurnControl::update`'s `pending_next_turn` pop @ `0x8E2B4E..0x8E2BB2`), validating that any
    /// popped `Character*` belongs to the live active VS match before invoking `BeginTurn`.
    /// </summary>
    private static void KickoffFirstVsTurnNow(nint tc)
    {
        if (tc == 0 || !ModTheMewCore.IsReadablePub(tc, 0x170))
            return;

        try
        {
            nint curTurn = *(nint*)(tc + TC_CURRENT_TURN_CHAR);
            if (curTurn != 0)
            {
                if (IsLiveEligibleTurnCharacter(curTurn, requireCurrentVsMatch: true))
                {
                    CatSpawner.RefreshAbilityUi(curTurn, keepSelection: false);
                    return;
                }
                *(nint*)(tc + TC_CURRENT_TURN_CHAR) = 0;
            }

            // Discard any stale / destroyed / previous-match unit lingering in `pending_next_turn` (+0x70..+0x8F)
            if (*(int*)(tc + TC_PENDING_TURN_KIND) != 9)
            {
                nint staleCand = *(nint*)(tc + TC_PENDING_TURN_CHAR);
                ulong staleGen = *(ulong*)(tc + TC_PENDING_TURN_GEN);
                if (staleCand == 0 ||
                    !IsLiveEligibleTurnCharacter(staleCand, requireCurrentVsMatch: true) ||
                    *(ulong*)(staleCand - 8) != staleGen)
                {
                    ClearPendingNextTurn(tc);
                }
            }

            nint nextTurnAddr = GameResolver.TurnControlNextTurn;
            for (int attempt = 0; attempt < 4 && *(int*)(tc + TC_PENDING_TURN_KIND) == 9; attempt++)
            {
                if (*(int*)(tc + TC_CURRENT_ACTION_KIND) != 0 || *(ulong*)(tc + TC_QUEUED_ACTIONS_SIZE) != 0)
                    break;
                if (nextTurnAddr == 0)
                    break;

                ((delegate* unmanaged[Cdecl]<nint, void>)nextTurnAddr)(tc);

                if (*(int*)(tc + TC_PENDING_TURN_KIND) != 9)
                {
                    nint cand = *(nint*)(tc + TC_PENDING_TURN_CHAR);
                    ulong candGen = *(ulong*)(tc + TC_PENDING_TURN_GEN);
                    if (cand != 0 &&
                        IsLiveEligibleTurnCharacter(cand, requireCurrentVsMatch: true) &&
                        *(ulong*)(cand - 8) == candGen)
                    {
                        break;
                    }
                    ClearPendingNextTurn(tc);
                }
            }

            if (*(nint*)(tc + TC_CURRENT_TURN_CHAR) == 0)
            {
                int turnKind = 0;
                nint nextChar = 0;

                if (*(int*)(tc + TC_PENDING_TURN_KIND) != 9)
                {
                    int pKind = *(int*)(tc + TC_PENDING_TURN_KIND);
                    nint pChar = *(nint*)(tc + TC_PENDING_TURN_CHAR);
                    ulong pGen = *(ulong*)(tc + TC_PENDING_TURN_GEN);
                    ClearPendingNextTurn(tc);

                    if (pChar != 0 &&
                        IsLiveEligibleTurnCharacter(pChar, requireCurrentVsMatch: true) &&
                        *(ulong*)(pChar - 8) == pGen)
                    {
                        nextChar = pChar;
                        turnKind = pKind;
                    }
                }

                // Fallback: if `pending_next_turn` did not yield a current-match fighter and no upkeep action
                // is in flight, select the first live fighter from CurrentMatch.P1Chars / P2Chars directly.
                if (nextChar == 0 &&
                    *(int*)(tc + TC_CURRENT_ACTION_KIND) == 0 &&
                    *(ulong*)(tc + TC_QUEUED_ACTIONS_SIZE) == 0)
                {
                    nextChar = PickFirstLiveMatchCharacter();
                    turnKind = 0;
                }

                if (nextChar != 0)
                {
                    *(byte*)(tc + TC_BATTLE_STARTED) = 1;
                    *(nint*)(tc + TC_CURRENT_TURN_CHAR) = nextChar;
                    nint beginAddr = GameResolver.BeginTurn;
                    if (beginAddr != 0)
                        ((delegate* unmanaged[Cdecl]<nint, int, void>)beginAddr)(nextChar, turnKind);
                    CatSpawner.RefreshAbilityUi(nextChar, keepSelection: false);
                }
            }
        }
        catch (Exception ex)
        {
            ModTheMewCore.Log($"[VsArena] KickoffFirstVsTurn warning: {ex.Message}");
        }
    }

    private static nint GetCurrentTurnCharacter()
    {
        nint tc = CombatHooks.LastTurnControl;
        if (tc != 0 && ModTheMewCore.IsReadablePub(tc + TC_CURRENT_TURN_CHAR, 8))
        {
            return *(nint*)(tc + TC_CURRENT_TURN_CHAR);
        }
        return VsHooks.ActiveTurnCharPtr;
    }

    private static int ReadTurnControlRound(nint tc)
    {
        if (tc != 0 && ModTheMewCore.IsReadablePub(tc + TC_ROUND_COUNT, 4))
            return *(int*)(tc + TC_ROUND_COUNT);
        return 0;
    }

    private static int CountLivingLocked(List<nint> squad, nint dyingExclude)
    {
        int alive = 0;
        foreach (nint ch in squad)
        {
            if (ch == 0 || ch == dyingExclude) continue;
            if (!ModTheMewCore.IsReadablePub(ch - 8, 0x4E0)) continue;
            if (*(byte*)(ch + COMP_DELETED) != 0) continue;
            nint ent = *(nint*)(ch + COMP_ENTITY);
            if (ent == 0 || !ModTheMewCore.IsReadablePub(ent, 0x20) || *(byte*)(ent + ENTITY_DELETED) != 0) continue;
            bool dead = *(byte*)(ch + SyncEngine.CHAR_DEAD) != 0;
            int hp = *(int*)(ch + SyncEngine.CHAR_HP);
            if (!dead && hp > 0)
                alive++;
        }
        return alive;
    }

    private static string FindPlayerCatDefOrDefault()
    {
        foreach (nint ch in CombatHooks.GetOrderedFighterAddresses())
        {
            if (!IsDestroyableLiveCharacter(ch, out _, out _)) continue;
            if (*(byte*)(ch + CombatHooks.CHAR_IS_PLAYER) == 0) continue;
            nint gon = *(nint*)(ch + CatSpawner.CHAR_DEF_GON);
            if (gon == 0 || !ModTheMewCore.IsReadablePub(gon + CatSpawner.GON_NAME, 32)) continue;
            string name = GameData.ReadGString(gon + CatSpawner.GON_NAME);
            if (!string.IsNullOrEmpty(name) && name.Length <= 15 && !name.EndsWith("_NAME", StringComparison.Ordinal))
                return name;
        }
        return "PlayerCat";
    }

    private static string NormalizeMode(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "hotseat";
        string m = raw.Trim().ToLowerInvariant();
        if (m.Contains("tourney") || m.Contains("tournament") || m.Contains("4v4") || m.Contains("ai"))
            return "tournament_ai";
        if (m.Contains("host"))
            return "online_host";
        if (m.Contains("client") || m.Contains("join"))
            return "online_client";
        return "hotseat";
    }

    private static void ApplyModeFlags(string normMode)
    {
        switch (normMode)
        {
            case "tournament_ai":
                TournamentAiMode = true;
                HumanP2Enabled = false;
                LocalOwnedFaction = -1;
                break;
            case "online_host":
                TournamentAiMode = false;
                HumanP2Enabled = true;
                LocalOwnedFaction = 1;
                break;
            case "online_client":
                TournamentAiMode = false;
                HumanP2Enabled = true;
                LocalOwnedFaction = 2;
                break;
            default:
                TournamentAiMode = false;
                HumanP2Enabled = true;
                LocalOwnedFaction = 0;
                break;
        }
    }

    private static void EmitArenaEvent(string eventName, Action<Table> populate)
    {
        try
        {
            bool canceled = LuaEngine.DispatchHookPrefix(eventName, populate, out Table? ctx);
            if (!canceled)
                LuaEngine.DispatchHookPostfix(eventName, ctx);
        }
        catch { }
    }
}
