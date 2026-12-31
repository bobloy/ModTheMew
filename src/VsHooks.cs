using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using MoonSharp.Interpreter;

namespace ModTheMew;

/// <summary>
/// Self-healing core combat, main-thread tick, and UI automation hooks installed on functions
/// located by GameResolver (demangled-name anchors + multi-version AOB byte signatures).
///
/// EventBus hooks exposed to Lua mods and ABI v3 plugins:
///   combat.nextTurn         — TurnControl::NextTurn (instant fighter cache refresh)
///   combat.beginTurn        — Character::BeginTurn (cancellable)
///   combat.endTurn          — Character::EndTurn (cancellable)
///   combat.abilityTrigger   — Ability::trigger (cancellable; TurnAction fields mutable)
///   combat.enqueueAction    — TurnControl::QueueAction for kind > 1 (cancellable via ActionKind=0)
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
    private static nint _levelUpdateOrig;
    private static nint _buttonSetupOrig;
    private static nint _buttonUpdateOrig;

    private static int _beginCount;
    private static int _endCount;
    private static int _abilityCount;
    private static int _enqueueCount;
    private static int _canceledCount;
    private static int _nextTurnCount;

    public static bool HasMainThreadTick => CoreThread.HasMainThreadTick;
    public static long LevelTickSeq => CoreThread.LevelTickSeq;

    public static void EnqueueMainThread(Action work) => CoreThread.EnqueueMainThread(work);

    /// <summary>
    /// Schedule <paramref name="work"/> to execute after 2 full `Level::update` ticks so Mewgenics's own
    /// end-of-frame `Scene::FlushDeletedComponents()` finishes freeing and unlinking destroyed entities first.
    /// </summary>
    public static void EnqueueAfterFlush(Action work) => CoreThread.EnqueueAfterFlush(work);

    public static bool RunOnMainThreadSync(Action work, int timeoutMs = 4000)
        => CoreThread.RunOnMainThreadSync(work, timeoutMs);

    private static void PumpMainThread()
    {
        CoreThread.PumpMainThread();
    }

    private static void SyncCountsToCore()
        => CoreCombatUtil.UpdateTurnCounts(_beginCount, _endCount, _abilityCount, _enqueueCount, _canceledCount);

    /// <summary>Name of the character whose BeginTurn fired most recently.</summary>
    public static string ActiveTurnTaker => CoreCombatUtil.ActiveTurnTaker;
    public static nint ActiveTurnCharPtr => CoreCombatUtil.ActiveTurnCharPtr;
    public static bool ActiveIsPlayer => CoreCombatUtil.ActiveIsPlayer;

    public static (int begin, int end, int ability, int enqueue, int canceled) GetCounts()
        => (_beginCount, _endCount, _abilityCount, _enqueueCount, _canceledCount);

    public static void Install()
    {
        ModTheMewCore.Log("");
        ModTheMewCore.Log("=== CoreCombatHooks: installing self-healing combat & UI hooks ===");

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
        HookResolved("LevelUpdate",
            (nint)(delegate* unmanaged[Cdecl]<nint, void>)&LevelUpdateDetour, out _levelUpdateOrig);
        HookResolved("ButtonSetup",
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, nint, nint>)&ButtonSetupDetour, out _buttonSetupOrig);
        HookResolved("ButtonUpdate",
            (nint)(delegate* unmanaged[Cdecl]<nint, void>)&ButtonUpdateDetour, out _buttonUpdateOrig);

        ModTheMewCore.Log("=== CoreCombatHooks: ready ===");
    }

    private static void HookResolved(string key, nint detour, out nint original)
    {
        original = 0;
        var fn = GameResolver.Get(key);
        if (fn == null || !fn.Ok)
        {
            ModTheMewCore.Log($"  [CoreHook] {key} not resolved — hook skipped");
            return;
        }
        try
        {
            // All 8 core hook targets are verified RIP14:SAFE (zero RIP-relative ops or short branches in first 14+ bytes),
            // so HookPreferChain chains cooperatively via Mewjector MJ_InstallHook when present and falls back to MinHook.
            Hooker.HookPreferChain(fn.Addr, ModTheMewCore.GameBase, detour, 50, out original, out string backend);
            ModTheMewCore.Log($"  [CoreHook] {key,-26} hooked @ RVA 0x{fn.Rva:X} ({fn.Method}, {backend})");
        }
        catch (Exception ex)
        {
            ModTheMewCore.Log($"  [CoreHook] {key} hook FAILED: {ex.Message}");
        }
    }

    // ── Main-thread tick (Level::update) ─────────────────────────────

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void LevelUpdateDetour(nint thisLevel)
    {
        CoreThread.OnLevelUpdateTick();
        ((delegate* unmanaged[Cdecl]<nint, void>)_levelUpdateOrig)(thisLevel);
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
        CoreThread.TryCaptureDirectorFromComponent(thisBtn);
        CoreThread.PumpMainThread();
        ((delegate* unmanaged[Cdecl]<nint, void>)_buttonUpdateOrig)(thisBtn);
        UiAutomation.OnButtonUpdate(thisBtn);
    }

    // ── TurnControl::NextTurn (instant fighter cache refresh) ────────

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void NextTurnDetour(nint turnControl)
    {
        _nextTurnCount++;
        int cached = CombatHooks.RefreshFromTurnControl(turnControl, verbose: _nextTurnCount == 1);
        int unitCount = CombatHooks.GetCachedFighterCount();

        if (_nextTurnCount <= 20 || _nextTurnCount % 20 == 0)
            ModTheMewCore.Log($"[Combat.NextTurn] #{_nextTurnCount} TC=0x{turnControl:X} entities={cached} combatants={unitCount}");

        bool canceled = LuaEngine.DispatchHookPrefix("combat.nextTurn", ctx =>
        {
            ctx["turnIndex"] = _nextTurnCount;
            ctx["turnControlPtr"] = $"0x{turnControl:X}";
            ctx["entityCount"] = cached;
            ctx["combatantCount"] = unitCount;
        }, out Table? hookCtx);

        if (canceled)
        {
            _canceledCount++;
            SyncCountsToCore();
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
        _beginCount++;
        CombatHooks.RegisterLiveCharacter(thisChar);

        string name = ReadName(thisChar, out bool isPlayer, out int hp, out int maxHp);
        int faction = CoreCombatUtil.GetFaction(thisChar);
        CoreCombatUtil.SetActiveTurn(name, thisChar, isPlayer);
        SyncCountsToCore();

        if (_beginCount <= 60 || _beginCount % 20 == 0)
            ModTheMewCore.Log($"[Combat.BeginTurn] #{_beginCount} {(isPlayer ? "CAT" : "ENEMY")} \"{name}\" " +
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
        }, out Table? hookCtx);

        try { LuaEngine.FireEvent("onBeginTurn", name, isPlayer, turnKind); } catch { }

        if (canceled)
        {
            _canceledCount++;
            SyncCountsToCore();
            ModTheMewCore.Log($"[Combat.BeginTurn] CANCELED by Lua prefix hook for \"{name}\"");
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
        SyncCountsToCore();
        CombatHooks.RegisterLiveCharacter(thisChar);

        string name = ReadName(thisChar, out bool isPlayer, out _, out _);
        int faction = CoreCombatUtil.GetFaction(thisChar);

        if (_endCount <= 60 || _endCount % 20 == 0)
            ModTheMewCore.Log($"[Combat.EndTurn] #{_endCount} \"{name}\"");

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
            SyncCountsToCore();
            ModTheMewCore.Log($"[Combat.EndTurn] CANCELED by Lua prefix hook for \"{name}\"");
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
        SyncCountsToCore();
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
            SyncCountsToCore();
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
            SyncCountsToCore();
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
                SyncCountsToCore();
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

    // ── TurnAction helpers ───────────────────────────────────────────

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
