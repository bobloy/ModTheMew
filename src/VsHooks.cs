using System;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using MoonSharp.Interpreter;

namespace ModTheMew;

/// <summary>
/// Self-healing combat, determinism, and VS-mode hooks installed on functions located by
/// GameResolver (demangled-name anchors + multi-version AOB byte signatures).
///
/// EventBus hooks exposed to Lua mods:
///   combat.nextTurn         — TurnControl::NextTurn (instant fighter cache + board/RNG hashes)
///   combat.beginTurn        — Character::BeginTurn (cancellable)
///   combat.endTurn          — Character::EndTurn (cancellable)
///   combat.abilityTrigger   — Ability::trigger (cancellable; TurnAction fields mutable)
///   combat.enqueueAction    — TurnControl::QueueAction for kind > 1 (cancellable via ActionKind=0)
///   combat.requestAction    — PlayerBrain::OnRequestAction (lock/inject opponent turns + capture local)
///   combat.slotDynamicValue — Ability::ComputeX (wraps TLS+0x178 RNG isolation)
/// </summary>
public static unsafe class VsHooks
{
    public const int TA_KIND        = 0x00;
    public const int TA_ABILITY     = 0x08;
    public const int TA_TILE_X      = 0x10;
    public const int TA_TILE_Y      = 0x14;
    public const int TA_ORIENT_X    = 0x18;
    public const int TA_ORIENT_Y    = 0x1C;
    public const int TA_SOURCE_CHAR = 0x20;
    public const int TA_NO_COST     = 0x30;
    public const int TA_IS_CHAIN    = 0x32;
    public const int TA_INTENTIONAL = 0x37;
    public const int TA_SIZE        = 0x88;

    private static nint _beginTurnOrig;
    private static nint _endTurnOrig;
    private static nint _abilityTrigOrig;
    private static nint _enqueueActionOrig;
    private static nint _nextTurnOrig;
    private static nint _playerReqOrig;
    private static nint _slotDynOrig;
    private static nint _updateDecisionOrig;
    private static nint _levelUpdateOrig;
    private static nint _buttonSetupOrig;
    private static nint _buttonUpdateOrig;

    private static int _beginCount;
    private static int _endCount;
    private static int _abilityCount;
    private static int _enqueueCount;
    private static int _canceledCount;
    private static int _nextTurnCount;
    private static int _playerDecidedCount;
    private static int _slotDynCount;
    private static volatile bool _seenLevelTick;

    private static readonly ConcurrentQueue<Action> _mainThreadQueue = new();
    private static readonly ConcurrentQueue<Action> _nextFrameQueue = new();
    private static readonly ConcurrentQueue<Action> _afterNextFrameQueue = new();
    private static int _pumpingMainThread;
    private static long _levelTickSeq;

    public static bool HasMainThreadTick => _seenLevelTick;
    public static long LevelTickSeq => System.Threading.Volatile.Read(ref _levelTickSeq);

    public static void EnqueueMainThread(Action work)
    {
        if (work != null) _mainThreadQueue.Enqueue(work);
    }

    /// <summary>
    /// Schedule <paramref name="work"/> to execute after 2 full `Level::update` ticks so Mewgenics's own
    /// end-of-frame `Scene::FlushDeletedComponents()` finishes freeing and unlinking destroyed entities first.
    /// </summary>
    public static void EnqueueAfterFlush(Action work)
    {
        if (work != null) _nextFrameQueue.Enqueue(work);
    }

    public static bool RunOnMainThreadSync(Action work, int timeoutMs = 4000)
    {
        using var done = new System.Threading.ManualResetEventSlim(false);
        Exception? caught = null;
        _mainThreadQueue.Enqueue(() =>
        {
            try { work(); }
            catch (Exception ex) { caught = ex; }
            finally { done.Set(); }
        });
        if (!done.Wait(timeoutMs)) return false;
        if (caught != null) throw caught;
        return true;
    }

    private static void PumpMainThread()
    {
        if (System.Threading.Interlocked.CompareExchange(ref _pumpingMainThread, 1, 0) != 0)
            return;
        try
        {
            _seenLevelTick = true;
            ModSdkExtensions.PumpMainThreadTick();
            int ran = 0;
            while (ran < 16 && _mainThreadQueue.TryDequeue(out var work))
            {
                ran++;
                try { work(); }
                catch (Exception ex) { ModTheMewCore.Log($"[MainThread] Task error: {ex.Message}"); }
            }
            VsTransport.Poll();
            if (SteamP2pTransport.ActiveBackend == "steam_p2p")
            {
                var pkts = SteamP2pTransport.PollPackets();
                for (int i = 0; i < pkts.Count; i++)
                    LuaEngine.DispatchP2pPacket(pkts[i]);
            }
        }
        finally
        {
            System.Threading.Interlocked.Exchange(ref _pumpingMainThread, 0);
        }
    }

    /// <summary>Name of the character whose BeginTurn fired most recently.</summary>
    public static string ActiveTurnTaker { get; private set; } = "";
    public static nint ActiveTurnCharPtr { get; private set; }
    public static bool ActiveIsPlayer { get; private set; }

    public static (int begin, int end, int ability, int enqueue, int canceled) GetCounts()
        => (_beginCount, _endCount, _abilityCount, _enqueueCount, _canceledCount);

    public static void Install()
    {
        ModTheMewCore.Log("");
        ModTheMewCore.Log("=== VsHooks: installing self-healing combat & sync hooks ===");

        HookResolved("BeginTurn",
            (nint)(delegate* unmanaged[Cdecl]<nint, int, void>)&BeginTurnDetour, out _beginTurnOrig);
        HookResolved("EndTurn",
            (nint)(delegate* unmanaged[Cdecl]<nint, void>)&EndTurnDetour, out _endTurnOrig);
        HookResolved("AbilityTrigger",
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, void>)&AbilityTriggerDetour, out _abilityTrigOrig);
        HookResolved("EnqueueAction",
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint>)&EnqueueActionDetour, out _enqueueActionOrig);
        HookResolved("TurnControlNextTurn",
            (nint)(delegate* unmanaged[Cdecl]<nint, void>)&NextTurnDetour, out _nextTurnOrig);
        HookResolved("PlayerBrainRequestAction",
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint>)&PlayerRequestActionDetour, out _playerReqOrig);
        HookResolved("SlotUpdateDynamicValue",
            (nint)(delegate* unmanaged[Cdecl]<nint, void>)&SlotDynamicValueDetour, out _slotDynOrig);
        HookResolved("BrainUpdateDecision",
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint>)&UpdateDecisionDetour, out _updateDecisionOrig);
        HookResolved("LevelUpdate",
            (nint)(delegate* unmanaged[Cdecl]<nint, void>)&LevelUpdateDetour, out _levelUpdateOrig);
        HookResolved("ButtonSetup",
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, nint, nint>)&ButtonSetupDetour, out _buttonSetupOrig);
        HookResolved("ButtonUpdate",
            (nint)(delegate* unmanaged[Cdecl]<nint, void>)&ButtonUpdateDetour, out _buttonUpdateOrig);

        ModTheMewCore.Log("=== VsHooks: ready ===");
    }

    private static void HookResolved(string key, nint detour, out nint original)
    {
        original = 0;
        var fn = GameResolver.Get(key);
        if (fn == null || !fn.Ok)
        {
            ModTheMewCore.Log($"  [VS] {key} not resolved — hook skipped");
            return;
        }
        try
        {
            // All 11 VsHooks targets are verified RIP14:SAFE (zero RIP-relative ops or short branches in first 14+ bytes),
            // so HookPreferChain chains cooperatively via Mewjector MJ_InstallHook when present and falls back to MinHook.
            original = Hooker.HookPreferChain(fn.Addr, ModTheMewCore.GameBase, detour, 50, out string backend);
            ModTheMewCore.Log($"  [VS] {key,-26} hooked @ RVA 0x{fn.Rva:X} ({fn.Method}, {backend})");
        }
        catch (Exception ex)
        {
            ModTheMewCore.Log($"  [VS] {key} hook FAILED: {ex.Message}");
        }
    }

    // ── Main-thread tick (Level::update) ─────────────────────────────

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void LevelUpdateDetour(nint thisLevel)
    {
        System.Threading.Interlocked.Increment(ref _levelTickSeq);

        // Promote 2-frame post-flush callbacks: _afterNextFrameQueue -> _mainThreadQueue, then _nextFrameQueue -> _afterNextFrameQueue
        while (_afterNextFrameQueue.TryDequeue(out var ready))
            _mainThreadQueue.Enqueue(ready);
        while (_nextFrameQueue.TryDequeue(out var staged))
            _afterNextFrameQueue.Enqueue(staged);

        PumpMainThread();
        ((delegate* unmanaged[Cdecl]<nint, void>)_levelUpdateOrig)(thisLevel);

        // In ModTheMew VS Battle arenas (when AutoEndBattleOnWin is off), keep Level::update from
        // silently flipping `level->won` (+0x1A8) or `level->lost` (+0x1AA) — e.g. on an empty arena
        // or whenever vanilla wave_cleared() finishes after spawn animations — which otherwise causes
        // `TurnControl::update` @ 0x8E2B1A to abort permanently.
        if (thisLevel != 0 &&
            (InGameMenu.IsInVsBattle || VsArena.CurrentMatch.Active) &&
            !VsArena.AutoEndBattleOnWin &&
            ModTheMewCore.IsReadablePub(thisLevel + 0x1A0, 0x10))
        {
            *(double*)(thisLevel + 0x1A0) = 0.0; // end_timer
            *(byte*)(thisLevel + 0x1A8) = 0;     // won
            *(byte*)(thisLevel + 0x1A9) = 0;     // signal_win
            *(byte*)(thisLevel + 0x1AA) = 0;     // lost
            *(byte*)(thisLevel + 0x1AB) = 1;     // prevent_loss
            *(byte*)(thisLevel + 0x1AC) = 1;     // permanent_prevent_loss
            *(byte*)(thisLevel + 0x1AE) = 0;     // did_combatendstuff
        }
    }

    // ── Button::Setup & Button::update (zero-mouse UI + cross-screen tick) ─

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static nint ButtonSetupDetour(nint thisBtn, nint a2, nint callbackPtr, nint labelStdStrPtr)
    {
        UiAutomation.OnButtonSetup(thisBtn, labelStdStrPtr);
        return ((delegate* unmanaged[Cdecl]<nint, nint, nint, nint, nint>)_buttonSetupOrig)(thisBtn, a2, callbackPtr, labelStdStrPtr);
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void ButtonUpdateDetour(nint thisBtn)
    {
        InGameMenu.TryCaptureDirectorFromComponent(thisBtn);
        PumpMainThread();
        ((delegate* unmanaged[Cdecl]<nint, void>)_buttonUpdateOrig)(thisBtn);
        UiAutomation.OnButtonUpdate(thisBtn);
    }

    // ── TurnControl::NextTurn (instant fighter cache + turn checksums) ─

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void NextTurnDetour(nint turnControl)
    {
        if (VsArena.TryHaltNextTurn(turnControl))
        {
            HudBridge.RefreshStatus();
            return;
        }

        _nextTurnCount++;
        int cached = CombatHooks.RefreshFromTurnControl(turnControl, verbose: _nextTurnCount == 1);
        ulong boardHash = SyncEngine.ComputeBoardHash(out int unitCount);
        string rngHex = SyncEngine.ComputeRngHashHex();

        if (_nextTurnCount <= 20 || _nextTurnCount % 20 == 0)
            ModTheMewCore.Log($"[VS.NextTurn] #{_nextTurnCount} TC=0x{turnControl:X} entities={cached} combatants={unitCount} board={boardHash:X16} rng={rngHex}");

        bool canceled = LuaEngine.DispatchHookPrefix("combat.nextTurn", ctx =>
        {
            ctx["turnIndex"] = _nextTurnCount;
            ctx["turnControlPtr"] = $"0x{turnControl:X}";
            ctx["entityCount"] = cached;
            ctx["combatantCount"] = unitCount;
            ctx["boardHash"] = $"{boardHash:X16}";
            ctx["rngHash"] = rngHex;
        }, out Table? hookCtx);

        if (canceled)
        {
            _canceledCount++;
            return;
        }

        ((delegate* unmanaged[Cdecl]<nint, void>)_nextTurnOrig)(turnControl);
        CombatHooks.RefreshFromTurnControl(turnControl, verbose: false);
        LuaEngine.DispatchHookPostfix("combat.nextTurn", hookCtx);
        HudBridge.RefreshStatus();
    }

    // ── BeginTurn / EndTurn ──────────────────────────────────────────

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void BeginTurnDetour(nint thisChar, int turnKind)
    {
        if (VsArena.ShouldHaltTurns)
        {
            VsArena.TryHaltNextTurn(CombatHooks.LastTurnControl);
            HudBridge.RefreshStatus();
            return;
        }

        _beginCount++;
        CombatHooks.RegisterLiveCharacter(thisChar);

        string name = ReadName(thisChar, out bool isPlayer, out int hp, out int maxHp);
        int faction = SyncEngine.GetFaction(thisChar);
        ActiveTurnTaker = name;
        ActiveTurnCharPtr = thisChar;
        ActiveIsPlayer = isPlayer;

        if (_beginCount <= 60 || _beginCount % 20 == 0)
            ModTheMewCore.Log($"[VS.BeginTurn] #{_beginCount} {(isPlayer ? "CAT" : "ENEMY")} \"{name}\" " +
                $"HP={hp}/{maxHp} faction={faction} kind={turnKind}");

        bool canceled = LuaEngine.DispatchHookPrefix("combat.beginTurn", ctx =>
        {
            ctx["actor"] = name;
            ctx["isPlayer"] = isPlayer;
            ctx["hp"] = hp;
            ctx["maxHp"] = maxHp;
            ctx["faction"] = faction;
            ctx["turnKind"] = turnKind;
            ctx["charPtr"] = $"0x{thisChar:X}";
            ctx["rngHash"] = SyncEngine.ComputeRngHashHex();
        }, out Table? hookCtx);

        try { LuaEngine.FireEvent("onBeginTurn", name, isPlayer, turnKind); } catch { }

        if (canceled)
        {
            _canceledCount++;
            ModTheMewCore.Log($"[VS.BeginTurn] CANCELED by Lua prefix hook for \"{name}\"");
            return;
        }

        ((delegate* unmanaged[Cdecl]<nint, int, void>)_beginTurnOrig)(thisChar, turnKind);
        LuaEngine.DispatchHookPostfix("combat.beginTurn", hookCtx);
        HudBridge.RefreshStatus();
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void EndTurnDetour(nint thisChar)
    {
        _endCount++;
        CombatHooks.RegisterLiveCharacter(thisChar);

        string name = ReadName(thisChar, out bool isPlayer, out _, out _);
        int faction = SyncEngine.GetFaction(thisChar);

        if (_endCount <= 60 || _endCount % 20 == 0)
            ModTheMewCore.Log($"[VS.EndTurn] #{_endCount} \"{name}\"");

        bool canceled = LuaEngine.DispatchHookPrefix("combat.endTurn", ctx =>
        {
            ctx["actor"] = name;
            ctx["isPlayer"] = isPlayer;
            ctx["faction"] = faction;
            ctx["charPtr"] = $"0x{thisChar:X}";
        }, out Table? hookCtx);

        try { LuaEngine.FireEvent("onEndTurn", name); } catch { }

        if (canceled)
        {
            _canceledCount++;
            ModTheMewCore.Log($"[VS.EndTurn] CANCELED by Lua prefix hook for \"{name}\"");
            return;
        }

        ((delegate* unmanaged[Cdecl]<nint, void>)_endTurnOrig)(thisChar);
        LuaEngine.DispatchHookPostfix("combat.endTurn", hookCtx);
    }

    // ── Ability::trigger & TurnControl::QueueAction ──────────────────

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void AbilityTriggerDetour(nint thisAbility, nint turnAction)
    {
        _abilityCount++;
        var ta = ReadTurnAction(turnAction);
        string actor = ta.SourceName.Length > 0 ? ta.SourceName : ActiveTurnTaker;

        if (_abilityCount <= 40 || _abilityCount % 25 == 0)
            ModTheMewCore.Log($"[VS.Ability] #{_abilityCount} kind={ta.Kind} tile=({ta.TileX},{ta.TileY}) " +
                $"intentional={ta.Intentional} src=\"{ta.SourceName}\" (turn=\"{ActiveTurnTaker}\")");

        bool canceled = LuaEngine.DispatchHookPrefix("combat.abilityTrigger", ctx =>
        {
            PopulateTurnActionContext(ctx, actor, ta, thisAbility, turnAction);
        }, out Table? hookCtx);

        try { LuaEngine.FireEvent("onAbility", actor, ta.Kind, ta.TileX, ta.TileY, ta.Intentional); } catch { }

        if (canceled)
        {
            _canceledCount++;
            ModTheMewCore.Log($"[VS.Ability] CANCELED by Lua prefix hook (actor=\"{actor}\" kind={ta.Kind})");
            return;
        }

        ApplyTurnActionMutations(turnAction, ta, hookCtx);
        ((delegate* unmanaged[Cdecl]<nint, nint, void>)_abilityTrigOrig)(thisAbility, turnAction);
        LuaEngine.DispatchHookPostfix("combat.abilityTrigger", hookCtx);
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static nint EnqueueActionDetour(nint queue, nint turnAction)
    {
        PumpMainThread();
        var ta = ReadTurnAction(turnAction);

        if (ta.Kind > 1)
        {
            _enqueueCount++;
            string actor = ta.SourceName.Length > 0 ? ta.SourceName : ActiveTurnTaker;

            if (_enqueueCount <= 60 || _enqueueCount % 25 == 0)
                ModTheMewCore.Log($"[VS.Enqueue] #{_enqueueCount} kind={ta.Kind} tile=({ta.TileX},{ta.TileY}) " +
                    $"intentional={ta.Intentional} src=\"{ta.SourceName}\"");

            bool canceled = LuaEngine.DispatchHookPrefix("combat.enqueueAction", ctx =>
            {
                PopulateTurnActionContext(ctx, actor, ta, ta.AbilityPtr, turnAction);
            }, out Table? hookCtx);

            try { LuaEngine.FireEvent("onEnqueueAction", actor, ta.Kind, ta.TileX, ta.TileY, ta.Intentional); } catch { }

            if (canceled)
            {
                _canceledCount++;
                ModTheMewCore.Log($"[VS.Enqueue] CANCELED by Lua prefix hook (actor=\"{actor}\" kind={ta.Kind} tile=({ta.TileX},{ta.TileY}))");
                if (turnAction != 0 && ModTheMewCore.IsReadablePub(turnAction, 4))
                    *(int*)(turnAction + TA_KIND) = 0;
                return ((delegate* unmanaged[Cdecl]<nint, nint, nint>)_enqueueActionOrig)(queue, turnAction);
            }

            ApplyTurnActionMutations(turnAction, ta, hookCtx);
            nint result = ((delegate* unmanaged[Cdecl]<nint, nint, nint>)_enqueueActionOrig)(queue, turnAction);
            LuaEngine.DispatchHookPostfix("combat.enqueueAction", hookCtx);
            return result;
        }

        return ((delegate* unmanaged[Cdecl]<nint, nint, nint>)_enqueueActionOrig)(queue, turnAction);
    }

    // ── PlayerBrain::OnRequestAction (turn lock + remote action inject) ─

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static nint PlayerRequestActionDetour(nint brain, nint outTurnAction)
    {
        if (outTurnAction != 0 && VsArena.ShouldHaltTurns)
        {
            WriteTurnActionWait(outTurnAction);
            return outTurnAction;
        }

        nint actorPtr = (brain != 0 && ModTheMewCore.IsReadablePub(brain + SyncEngine.BRAIN_CHAR, 8))
            ? *(nint*)(brain + SyncEngine.BRAIN_CHAR) : 0;
        string actorName = actorPtr != 0 ? ReadName(actorPtr, out _, out _, out _) : ActiveTurnTaker;

        // 1. If a remote/Lua-scripted TurnAction is queued for this actor, inject it directly!
        if (outTurnAction != 0 && SyncEngine.TryDequeueInjectedAction(actorPtr, actorName, out var inj) && inj != null)
        {
            WriteInjectedTurnAction(outTurnAction, inj);
            if (inj.Kind == 3 && (inj.OrientX != 0 || inj.OrientY != 0) && actorPtr != 0)
                SyncEngine.SetFacing(actorPtr, inj.OrientX, inj.OrientY);
            ModTheMewCore.Log($"[VS.ReqAction] INJECTED action for \"{actorName}\" kind={inj.Kind} tile=({inj.TileX},{inj.TileY})");
            return outTurnAction;
        }

        // 2. If this character is turn-locked (waiting on peer/other player), suppress local input
        if (outTurnAction != 0 && SyncEngine.IsControlLocked(actorPtr, actorName))
        {
            WriteTurnActionWait(outTurnAction);
            return outTurnAction;
        }

        // 3. Prefix hook (only allocated when Lua has subscribers to keep 60 FPS polling zero-cost)
        if (EventBus.HasSubscribers("combat.requestAction", postfix: false))
        {
            bool canceled = LuaEngine.DispatchHookPrefix("combat.requestAction", ctx =>
            {
                ctx["actor"] = actorName;
                ctx["charPtr"] = $"0x{actorPtr:X}";
                ctx["brainPtr"] = $"0x{brain:X}";
                ctx["faction"] = SyncEngine.GetFaction(actorPtr);
            }, out _);

            if (canceled && outTurnAction != 0)
            {
                WriteTurnActionWait(outTurnAction);
                return outTurnAction;
            }
        }

        nint ret = ((delegate* unmanaged[Cdecl]<nint, nint, nint>)_playerReqOrig)(brain, outTurnAction);

        // 4. Postfix fires ONLY when the player commits a real action (kind > 1: Ability=2, EndTurn=3/4)
        var decided = ReadTurnAction(ret);
        if (decided.Kind > 1)
        {
            _playerDecidedCount++;
            int fx = 0, fy = 0;
            SyncEngine.TryGetFacing(actorPtr, out fx, out fy);

            if (EventBus.HasSubscribers("combat.requestAction", postfix: true))
            {
                LuaEngine.DispatchHookPostfixFresh("combat.requestAction", ctx =>
                {
                    PopulateTurnActionContext(ctx, actorName, decided, decided.AbilityPtr, ret);
                    ctx["charPtr"] = $"0x{actorPtr:X}";
                    ctx["facingX"] = fx;
                    ctx["facingY"] = fy;
                    ctx["rngHash"] = SyncEngine.ComputeRngHashHex();
                });
            }
        }

        return ret;
    }

    // ── SlotUpdateDynamicValue (Ability::ComputeX — TLS+0x178 RNG guard) ─

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void SlotDynamicValueDetour(nint thisAbility)
    {
        _slotDynCount++;
        bool iso = SyncEngine.RngIsolationEnabled;
        ulong r0 = 0, r1 = 0, r2 = 0, r3 = 0;
        bool hadRng = iso && SyncEngine.TryReadRng(out r0, out r1, out r2, out r3);

        bool canceled = false;
        Table? hookCtx = null;
        if (EventBus.HasSubscribers("combat.slotDynamicValue", postfix: false) ||
            EventBus.HasSubscribers("combat.slotDynamicValue", postfix: true))
        {
            canceled = LuaEngine.DispatchHookPrefix("combat.slotDynamicValue", ctx =>
            {
                ctx["abilityPtr"] = $"0x{thisAbility:X}";
                ctx["rngIsolated"] = iso;
                ctx["callCount"] = _slotDynCount;
            }, out hookCtx);
        }

        if (!canceled)
            ((delegate* unmanaged[Cdecl]<nint, void>)_slotDynOrig)(thisAbility);

        bool restored = false;
        if (hadRng && SyncEngine.TryReadRng(out ulong a0, out ulong a1, out ulong a2, out ulong a3))
        {
            if (a0 != r0 || a1 != r1 || a2 != r2 || a3 != r3)
            {
                SyncEngine.TryWriteRng(r0, r1, r2, r3);
                SyncEngine.NoteRngRestored();
                restored = true;
            }
        }

        if (hookCtx != null)
        {
            hookCtx["rngRestored"] = restored;
            LuaEngine.DispatchHookPostfix("combat.slotDynamicValue", hookCtx);
        }
    }

    // ── Brain::UpdateDecision (Character+0x388 aim-preview facing guard) ─

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static nint UpdateDecisionDetour(nint brain, nint outTurnAction)
    {
        SyncEngine.PreviewFacingBegin(brain);
        nint ret = ((delegate* unmanaged[Cdecl]<nint, nint, nint>)_updateDecisionOrig)(brain, outTurnAction);
        SyncEngine.PreviewFacingEnd();
        return ret;
    }

    // ── TurnAction helpers ───────────────────────────────────────────

    private static void WriteTurnActionWait(nint outTurnAction)
    {
        if (!ModTheMewCore.IsReadablePub(outTurnAction, TA_SIZE)) return;
        NativeMemory.Clear((void*)outTurnAction, TA_SIZE);
        *(int*)(outTurnAction + TA_KIND) = 1; // Wait/Thinking (no decision yet)
    }

    private static void WriteInjectedTurnAction(nint outTurnAction, SyncEngine.InjectedAction inj)
    {
        if (!ModTheMewCore.IsReadablePub(outTurnAction, TA_SIZE)) return;
        NativeMemory.Clear((void*)outTurnAction, TA_SIZE);
        *(int*)(outTurnAction + TA_KIND) = inj.Kind;
        *(nint*)(outTurnAction + TA_ABILITY) = inj.AbilityPtr;
        *(int*)(outTurnAction + TA_TILE_X) = inj.TileX;
        *(int*)(outTurnAction + TA_TILE_Y) = inj.TileY;
        *(int*)(outTurnAction + TA_ORIENT_X) = inj.Kind == 3 ? 0 : inj.OrientX;
        *(int*)(outTurnAction + TA_ORIENT_Y) = inj.Kind == 3 ? 0 : inj.OrientY;
        *(byte*)(outTurnAction + TA_NO_COST) = (byte)(inj.NoCost ? 1 : 0);
        *(byte*)(outTurnAction + TA_INTENTIONAL) = 1;
    }

    private struct TurnActionData
    {
        public int Kind;
        public nint AbilityPtr;
        public int TileX, TileY;
        public int OrientX, OrientY;
        public nint SourcePtr;
        public bool NoCost;
        public bool IsChain;
        public bool Intentional;
        public string SourceName;
    }

    private static TurnActionData ReadTurnAction(nint turnAction)
    {
        var d = new TurnActionData { Kind = -1, SourceName = "" };
        if (turnAction == 0 || !ModTheMewCore.IsReadablePub(turnAction, 0x40)) return d;
        try
        {
            d.Kind = *(int*)(turnAction + TA_KIND);
            d.AbilityPtr = *(nint*)(turnAction + TA_ABILITY);
            d.TileX = *(int*)(turnAction + TA_TILE_X);
            d.TileY = *(int*)(turnAction + TA_TILE_Y);
            d.OrientX = *(int*)(turnAction + TA_ORIENT_X);
            d.OrientY = *(int*)(turnAction + TA_ORIENT_Y);
            d.SourcePtr = *(nint*)(turnAction + TA_SOURCE_CHAR);
            d.NoCost = *(byte*)(turnAction + TA_NO_COST) != 0;
            d.IsChain = *(byte*)(turnAction + TA_IS_CHAIN) != 0;
            d.Intentional = *(byte*)(turnAction + TA_INTENTIONAL) != 0;
            if (d.SourcePtr != 0)
                d.SourceName = ReadName(d.SourcePtr, out _, out _, out _);
        }
        catch { }
        return d;
    }

    private static void PopulateTurnActionContext(Table ctx, string actor, TurnActionData ta, nint abilityPtr, nint actionPtr)
    {
        ctx["actor"] = actor;
        ctx["kind"] = ta.Kind;
        ctx["tileX"] = ta.TileX;
        ctx["tileY"] = ta.TileY;
        ctx["orientX"] = ta.OrientX;
        ctx["orientY"] = ta.OrientY;
        ctx["noCost"] = ta.NoCost;
        ctx["isChain"] = ta.IsChain;
        ctx["intentional"] = ta.Intentional;
        ctx["abilityPtr"] = $"0x{abilityPtr:X}";
        ctx["actionPtr"] = $"0x{actionPtr:X}";
        ctx["sourcePtr"] = $"0x{ta.SourcePtr:X}";
    }

    private static void ApplyTurnActionMutations(nint turnAction, TurnActionData orig, Table? ctx)
    {
        if (ctx == null || turnAction == 0 || !ModTheMewCore.IsReadablePub(turnAction, 0x40)) return;
        try
        {
            if (TryGetInt(ctx, "tileX", out int tx) && tx != orig.TileX) *(int*)(turnAction + TA_TILE_X) = tx;
            if (TryGetInt(ctx, "tileY", out int ty) && ty != orig.TileY) *(int*)(turnAction + TA_TILE_Y) = ty;
            if (TryGetInt(ctx, "orientX", out int ox) && ox != orig.OrientX) *(int*)(turnAction + TA_ORIENT_X) = ox;
            if (TryGetInt(ctx, "orientY", out int oy) && oy != orig.OrientY) *(int*)(turnAction + TA_ORIENT_Y) = oy;
            var nc = ctx.Get("noCost");
            if (nc.Type == DataType.Boolean && nc.Boolean != orig.NoCost)
                *(byte*)(turnAction + TA_NO_COST) = (byte)(nc.Boolean ? 1 : 0);
        }
        catch { }
    }

    private static bool TryGetInt(Table t, string key, out int value)
    {
        var v = t.Get(key);
        if (v.Type == DataType.Number) { value = (int)v.Number; return true; }
        value = 0;
        return false;
    }

    private static string ReadName(nint charPtr, out bool isPlayer, out int hp, out int maxHp)
    {
        isPlayer = false; hp = 0; maxHp = 0;
        if (charPtr == 0) return "";
        try
        {
            if (ModTheMewCore.IsReadablePub(charPtr + CombatHooks.CHAR_HP, 4))
                hp = *(int*)(charPtr + CombatHooks.CHAR_HP);
            if (ModTheMewCore.IsReadablePub(charPtr + CombatHooks.CHAR_MAX_HP, 4))
                maxHp = *(int*)(charPtr + CombatHooks.CHAR_MAX_HP);
            if (ModTheMewCore.IsReadablePub(charPtr + CombatHooks.CHAR_IS_PLAYER, 1))
                isPlayer = *(byte*)(charPtr + CombatHooks.CHAR_IS_PLAYER) != 0;
            if (ModTheMewCore.IsReadablePub(charPtr + CombatHooks.CHAR_NAME, 32))
            {
                string n = GameData.ReadWString(charPtr + CombatHooks.CHAR_NAME);
                if (n.Length > 0 && n.Length < 64) return n;
            }
        }
        catch { }
        return "";
    }
}
