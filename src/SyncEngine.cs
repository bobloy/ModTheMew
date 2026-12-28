using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;

namespace ModTheMew;

/// <summary>
/// Deterministic combat synchronization, portable `0x88`-byte `TurnAction` injection,
/// and native deterministic soak-damage primitives for ModTheMew VS &amp; Co-op modes:
///   1. TLS+0x178 simulation RNG access &amp; isolation around UI '?' cost advancers
///      (SlotUpdateDynamicValue / Ability::ComputeX).
///   2. Aim-preview facing isolation (Character+0x388) around Brain::UpdateDecision
///      so backstab calculations never diverge across frame rates or peers.
///   3. Deterministic packed FNV-1a board-state hash (zero heap pointers).
///   4. Per-character PlayerBrain turn locking, pointer-free `PortableTurnAction`
///      resolution (`CatSpawner.FindAbilityByName` -&gt; `ActionCodec.TryResolveLiveAbility`),
///      direct `0x88`-byte `TurnControl::QueueAction` (`EnqueueAction`) submission with
///      verified `Ref&lt;Character&gt;` generation tokens, and native `Character::ReceiveDamage`
///      deterministic test damage.
/// </summary>
public static unsafe class SyncEngine
{
    // ── Verified v1.1.21239 Character / TacticsObject / Brain / TurnControl Offsets ──
    public const int CHAR_TOBJ          = 0x60;
    public const int CHAR_BRAIN         = 0x68;
    public const int CHAR_GRID          = 0x80;
    public const int CHAR_CAT_DATA      = 0x88;
    public const int CHAR_CURRENT_ABIL  = 0xC8;
    public const int CHAR_MOVE_ABIL     = 0xD0;
    public const int CHAR_ATTACK_ABIL   = 0xD8;
    public const int CHAR_BONUS_ABIL    = 0xE0;
    public const int CHAR_FACTION       = 0x350;
    public const int CHAR_FACING        = 0x388;
    public const int CHAR_DESIRE_FACING = 0x390;
    public const int CHAR_LOCK_FACING   = 0x3AC;
    public const int CHAR_HP            = 0x4B0;
    public const int CHAR_SHIELD        = 0x4B4;
    public const int CHAR_MAX_HP        = 0x4BC;
    public const int CHAR_DEAD          = 0x4C2;
    public const int CHAR_COUNT_AS_DEAD = 0x4C3;
    public const int CHAR_GUARD         = 0xEC0;

    public const int TOBJ_TILE            = 0x48;
    public const int TOBJ_PENDING_REMOVAL = 0x60;
    public const int TOBJ_OWNER           = 0x98;
    public const int BRAIN_CHAR           = 0x38;

    private const int GRID_WIDTH          = 0xB8;
    private const int GRID_HEIGHT         = 0xBC;
    private const int ABIL_OWNER_CHAR     = 0x10;
    private const int ABIL_ALLOW_OFFMAP   = 0x4B5;
    private const int TC_CURRENT_TURN     = 0x68;

    // ── Verified v1.1.21239 TurnAction Layout (sizeof = 0x88, TurnAction.h) ──
    public const int TA_KIND          = 0x00; // int32 Kind (0=NONE,1=WAITING,2=ABILITY,3=END_TURN,4=END_TURN_MANUAL)
    public const int TA_ABILITY       = 0x08; // Ability*
    public const int TA_TILE_X        = 0x10; // int32 tile.x
    public const int TA_TILE_Y        = 0x14; // int32 tile.y
    public const int TA_ORIENT_X      = 0x18; // int32 orientation.x
    public const int TA_ORIENT_Y      = 0x1C; // int32 orientation.y
    public const int TA_SOURCE_PTR    = 0x20; // Ref<Character>::ptr (Character*)
    public const int TA_SOURCE_GEN    = 0x28; // Ref<Character>::gen (*(ulong*)(charPtr - 8))
    public const int TA_NO_COST       = 0x30; // bool no_cost
    public const int TA_PRIME_TRIGGER = 0x31; // bool prime_trigger
    public const int TA_IS_CHAIN      = 0x32; // bool is_chain
    public const int TA_EVEN_IF_DEAD  = 0x33; // bool even_if_dead
    public const int TA_INTENTIONAL   = 0x37; // bool intentional
    public const int TA_CUSTOM_FN_PTR = 0x78; // std::function::_Mystorage._Ptrs[7] (must be 0 when empty)
    public const int TA_ANIMATE       = 0x80; // int32 Animate (0=DEFAULT)
    public const int TA_SIZE          = 0x88;

    // ── Verified v1.1.21239 DamageInstance Layout (sizeof = 0x150, DamageInstance.h) ──
    private const int DMG_SIZE             = 0x150;
    private const int DMG_SOURCE_TOBJ      = 0x00;
    private const int DMG_KILL_CREDIT      = 0x08;
    private const int DMG_STATUS_CREDIT    = 0x10;
    private const int DMG_CAST_ID          = 0x30;
    private const int DMG_ACCURACY         = 0x40;
    private const int DMG_CRIT_CHANCE      = 0x48;
    private const int DMG_CRIT_MULT        = 0x50;
    private const int DMG_FLAGS0           = 0x59; // 0x40 = exists
    private const int DMG_FLAGS1           = 0x5A; // 0x08 = piercing, 0x10 = cant_miss, 0x40 = force_no_knockback
    private const int DMG_FLAGS2           = 0x5B; // 0x01 = speculative (keep 0!), 0x04 = ignore_immunity, 0x08 = force_no_contact
    private const int DMG_FLAGS4           = 0x5D; // 0x01 = do_not_reduce_damage, 0x80 = is_specified_as_damage
    private const int DMG_BACKSTAB_MODE    = 0x88; // 2 = BackstabMode::NONE
    private const int DMG_TYPE             = 0x8C; // 1 = Type::PHYSICAL
    private const int DMG_AMOUNT           = 0x90;
    private const int DMG_TILE_X           = 0x9C;
    private const int DMG_TILE_Y           = 0xA0;
    private const int DMG_ADD_STATUS_CAP   = 0xB0; // TemporaryPodBuffer<32> (0, 0, null)
    private const int DMG_STATUSES_CAP     = 0xC0; // PodBufferPreallocated<StatusApplication,4> (cap = 4, count = 0)

    public sealed class InjectedAction
    {
        public int Kind;         // 2=Ability/Move, 3=EndTurn, 4=EndTurnManual
        public nint AbilityPtr;  // optional Ability* (if 0 for Move/Attack, resolved by slot)
        public int TileX;
        public int TileY;
        public int OrientX;
        public int OrientY;
        public bool NoCost;
    }

    // ── RNG, Aim-Preview & Global Turn-Lock Toggles ──────────────────

    /// <summary>Isolate TLS+0x178 across SlotUpdateDynamicValue (on by default).</summary>
    public static volatile bool RngIsolationEnabled = true;

    /// <summary>Isolate Character+0x388 across Brain::UpdateDecision (enabled in VS sessions).</summary>
    public static volatile bool AimIsolationEnabled = false;

    /// <summary>Backwards-compatible alias for <see cref="AimIsolationEnabled"/>.</summary>
    public static bool AimFacingIsolationEnabled
    {
        get => AimIsolationEnabled;
        set => AimIsolationEnabled = value;
    }

    /// <summary>When true, locks local human input across all PlayerBrain units (remote/Co-op seat turn).</summary>
    public static volatile bool LocalTurnLocked = false;

    private static int _rngRestoredCount;
    private static int _aimRestoredCount;
    private static long _syntheticCastId = 0x4D544D0000L;

    public static int RngRestoredCount => _rngRestoredCount;
    public static int AimRestoredCount => _aimRestoredCount;

    public static void NoteRngRestored() => Interlocked.Increment(ref _rngRestoredCount);
    public static void NoteAimRestored() => Interlocked.Increment(ref _aimRestoredCount);

    // ── TLS+0x178 xoshiro256 RNG Stream ──────────────────────────────

    public static bool TryReadRng(out ulong s0, out ulong s1, out ulong s2, out ulong s3)
    {
        s0 = s1 = s2 = s3 = 0;
        try
        {
            nint ptr = Hooker.MTM_GetTlsRngStream();
            if (ptr == 0 || !ModTheMewCore.IsReadablePub(ptr, 32)) return false;
            ulong* u = (ulong*)ptr;
            s0 = u[0]; s1 = u[1]; s2 = u[2]; s3 = u[3];
            return true;
        }
        catch { return false; }
    }

    public static bool TryWriteRng(ulong s0, ulong s1, ulong s2, ulong s3)
    {
        try
        {
            nint ptr = Hooker.MTM_GetTlsRngStream();
            if (ptr == 0 || !ModTheMewCore.IsReadablePub(ptr, 32)) return false;
            ulong* u = (ulong*)ptr;
            u[0] = s0; u[1] = s1; u[2] = s2; u[3] = s3;
            return true;
        }
        catch { return false; }
    }

    /// <summary>Read the 32-byte TLS+0x178 xoshiro256 state as 8 little-endian uint32 words.</summary>
    public static bool TryReadRngWords(Span<uint> dst8)
    {
        if (dst8.Length < 8) return false;
        if (!TryReadRng(out ulong s0, out ulong s1, out ulong s2, out ulong s3))
        {
            dst8.Slice(0, 8).Clear();
            return false;
        }
        dst8[0] = (uint)s0;
        dst8[1] = (uint)(s0 >> 32);
        dst8[2] = (uint)s1;
        dst8[3] = (uint)(s1 >> 32);
        dst8[4] = (uint)s2;
        dst8[5] = (uint)(s2 >> 32);
        dst8[6] = (uint)s3;
        dst8[7] = (uint)(s3 >> 32);
        return true;
    }

    /// <summary>Return a fresh 8-element uint32 snapshot of the TLS+0x178 simulation RNG stream.</summary>
    public static uint[] GetRngState()
    {
        var words = new uint[8];
        TryReadRngWords(words);
        return words;
    }

    /// <summary>Restore the TLS+0x178 xoshiro256 simulation RNG stream from 8 little-endian uint32 words.</summary>
    public static bool SetRngState(ReadOnlySpan<uint> state)
    {
        if (state.Length < 8) return false;
        ulong s0 = state[0] | ((ulong)state[1] << 32);
        ulong s1 = state[2] | ((ulong)state[3] << 32);
        ulong s2 = state[4] | ((ulong)state[5] << 32);
        ulong s3 = state[6] | ((ulong)state[7] << 32);
        return TryWriteRng(s0, s1, s2, s3);
    }

    public static bool SetRngState(uint[]? state)
        => state != null && state.Length >= 8 && SetRngState(state.AsSpan());

    public static ulong ComputeRngHash()
    {
        if (!TryReadRng(out ulong s0, out ulong s1, out ulong s2, out ulong s3))
            return 0;
        ulong h = 0xCBF29CE484222325UL;
        MixU64(ref h, s0);
        MixU64(ref h, s1);
        MixU64(ref h, s2);
        MixU64(ref h, s3);
        return h;
    }

    /// <summary>Backwards-compatible alias for <see cref="ComputeRngHash"/>.</summary>
    public static ulong GetRngHash() => ComputeRngHash();

    public static string ComputeRngHashHex() => $"{ComputeRngHash():X16}";

    /// <summary>Compute the exact 64-bit FNV-1a RNG hash over 8 uint32 words (identical to <see cref="ComputeRngHash"/>).</summary>
    public static ulong ComputeRngHashFromWords(ReadOnlySpan<uint> words)
    {
        if (words.Length < 8) return 0;
        ulong h = 0xCBF29CE484222325UL;
        for (int i = 0; i < 8; i++)
            MixI32(ref h, (int)words[i]);
        return h;
    }

    // ── Aim-Preview Facing Guard (Character+0x388) ───────────────────

    [ThreadStatic] private static nint _pfChar;
    [ThreadStatic] private static int _pfFx, _pfFy;
    [ThreadStatic] private static bool _pfActive;

    public static void PreviewFacingBegin(nint brainPtr)
    {
        _pfActive = false;
        if (!AimIsolationEnabled || brainPtr == 0) return;
        if (!ModTheMewCore.IsReadablePub(brainPtr + BRAIN_CHAR, 8)) return;
        nint ch = *(nint*)(brainPtr + BRAIN_CHAR);
        if (ch == 0 || !ModTheMewCore.IsReadablePub(ch + CHAR_FACING, 8)) return;
        _pfChar = ch;
        _pfFx = *(int*)(ch + CHAR_FACING);
        _pfFy = *(int*)(ch + CHAR_FACING + 4);
        _pfActive = true;
    }

    public static void PreviewFacingEnd()
    {
        if (!_pfActive) return;
        _pfActive = false;
        if (_pfChar == 0 || !ModTheMewCore.IsReadablePub(_pfChar + CHAR_FACING, 8)) return;
        int curFx = *(int*)(_pfChar + CHAR_FACING);
        int curFy = *(int*)(_pfChar + CHAR_FACING + 4);
        if (curFx != _pfFx || curFy != _pfFy)
        {
            *(int*)(_pfChar + CHAR_FACING) = _pfFx;
            *(int*)(_pfChar + CHAR_FACING + 4) = _pfFy;
            NoteAimRestored();
        }
    }

    // ── Deterministic Packed Board State Hash (Zero Heap Pointers) ───

    public static ulong ComputeBoardHash() => ComputeBoardHash(out _);

    public static ulong ComputeBoardHash(out int unitCount)
    {
        ulong h = 0xCBF29CE484222325UL;
        var ptrs = CombatHooks.GetOrderedFighterAddresses();
        unitCount = 0;

        foreach (nint ch in ptrs)
        {
            if (ch == 0 || !ModTheMewCore.IsReadablePub(ch, 0xD20)) continue;
            int type = *(int*)(ch + CombatHooks.CHAR_TYPE);
            bool isStatic = *(byte*)(ch + CombatHooks.CHAR_IS_STATIC) != 0;
            if (type == 4 || isStatic) continue; // exclude static props/terrain

            int hp = *(int*)(ch + CHAR_HP);
            int shield = *(int*)(ch + CHAR_SHIELD);
            int maxHp = *(int*)(ch + CHAR_MAX_HP);
            int faction = *(int*)(ch + CHAR_FACTION);
            int fx = *(int*)(ch + CHAR_FACING);
            int fy = *(int*)(ch + CHAR_FACING + 4);
            byte dead = *(byte*)(ch + CHAR_DEAD);
            int tx = 0, ty = 0;
            TryGetTile(ch, out tx, out ty);

            MixI32(ref h, hp);
            MixI32(ref h, shield);
            MixI32(ref h, maxHp);
            MixI32(ref h, faction);
            MixI32(ref h, tx);
            MixI32(ref h, ty);
            MixI32(ref h, fx);
            MixI32(ref h, fy);
            MixByte(ref h, dead);
            unitCount++;
        }

        return h;
    }

    public static bool TryGetTile(nint charPtr, out int x, out int y)
    {
        x = y = 0;
        if (charPtr == 0 || !ModTheMewCore.IsReadablePub(charPtr + CHAR_TOBJ, 8)) return false;
        nint tobj = *(nint*)(charPtr + CHAR_TOBJ);
        if (tobj == 0 || !ModTheMewCore.IsReadablePub(tobj + TOBJ_OWNER, 8)) return false;
        if (*(nint*)(tobj + TOBJ_OWNER) != charPtr) return false;
        if (!ModTheMewCore.IsReadablePub(tobj + TOBJ_TILE, 8)) return false;
        x = *(int*)(tobj + TOBJ_TILE);
        y = *(int*)(tobj + TOBJ_TILE + 4);
        return true;
    }

    public static bool TryGetFacing(nint charPtr, out int fx, out int fy)
    {
        fx = fy = 0;
        if (charPtr == 0 || !ModTheMewCore.IsReadablePub(charPtr + CHAR_FACING, 8)) return false;
        fx = *(int*)(charPtr + CHAR_FACING);
        fy = *(int*)(charPtr + CHAR_FACING + 4);
        return true;
    }

    public static int GetFaction(nint charPtr)
    {
        if (charPtr == 0 || !ModTheMewCore.IsReadablePub(charPtr + CHAR_FACTION, 4)) return -1;
        return *(int*)(charPtr + CHAR_FACTION);
    }

    public static bool SetFaction(nint charPtr, int faction)
    {
        if (charPtr == 0 || !ModTheMewCore.IsReadablePub(charPtr + CHAR_FACTION, 4)) return false;
        *(int*)(charPtr + CHAR_FACTION) = faction;
        return true;
    }

    public static bool SetFacing(nint charPtr, int fx, int fy)
        => SetFacing(charPtr, fx, fy, immediate: true);

    public static bool SetFacing(nint charPtr, int fx, int fy, bool immediate)
    {
        if (charPtr == 0 || !ModTheMewCore.IsReadablePub(charPtr + CHAR_FACING, 16)) return false;
        var fn = GameResolver.Get("CharacterFace");
        if (fn != null && fn.Ok && (fx != 0 || fy != 0))
        {
            ulong packedDir = ((ulong)(uint)fy << 32) | (uint)fx;
            try
            {
                ((delegate* unmanaged[Cdecl]<nint, ulong, byte, byte, void>)fn.Addr)(
                    charPtr, packedDir, (byte)(immediate ? 1 : 0), 0);
            }
            catch { }
        }
        if (immediate || fn == null || !fn.Ok || (fx == 0 && fy == 0))
        {
            *(int*)(charPtr + CHAR_FACING) = fx;
            *(int*)(charPtr + CHAR_FACING + 4) = fy;
            *(int*)(charPtr + CHAR_DESIRE_FACING) = fx;
            *(int*)(charPtr + CHAR_DESIRE_FACING + 4) = fy;
        }
        return true;
    }

    // ── Per-Character Turn Control Locks & Action Injection ──────────

    private static readonly object _ctrlLock = new();
    private static readonly HashSet<string> _lockedNames = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<nint> _lockedPtrs = new();
    private static readonly Dictionary<string, Queue<InjectedAction>> _injectedByName = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<nint, Queue<InjectedAction>> _injectedByPtr = new();

    public static void ResetCombatLocks()
    {
        LocalTurnLocked = false;
        lock (_ctrlLock)
        {
            _lockedNames.Clear();
            _lockedPtrs.Clear();
            _injectedByName.Clear();
            _injectedByPtr.Clear();
        }
    }

    public static void SetControlLock(string actorName, bool locked)
    {
        lock (_ctrlLock)
        {
            if (locked) _lockedNames.Add(actorName);
            else _lockedNames.Remove(actorName);
        }
    }

    public static void SetControlLockPtr(nint charPtr, bool locked)
    {
        lock (_ctrlLock)
        {
            if (locked) _lockedPtrs.Add(charPtr);
            else _lockedPtrs.Remove(charPtr);
        }
    }

    public static bool IsControlLocked(nint charPtr, string actorName)
    {
        if (LocalTurnLocked) return true;
        lock (_ctrlLock)
        {
            if (charPtr != 0 && _lockedPtrs.Contains(charPtr)) return true;
            if (!string.IsNullOrEmpty(actorName) && _lockedNames.Contains(actorName)) return true;
            return false;
        }
    }

    public static void QueueInjectedAction(string actorName, InjectedAction action)
    {
        lock (_ctrlLock)
        {
            if (!_injectedByName.TryGetValue(actorName, out var q))
            {
                q = new Queue<InjectedAction>();
                _injectedByName[actorName] = q;
            }
            q.Enqueue(action);
        }
    }

    public static void QueueInjectedActionPtr(nint charPtr, InjectedAction action)
    {
        lock (_ctrlLock)
        {
            if (!_injectedByPtr.TryGetValue(charPtr, out var q))
            {
                q = new Queue<InjectedAction>();
                _injectedByPtr[charPtr] = q;
            }
            q.Enqueue(action);
        }
    }

    public static bool TryDequeueInjectedAction(nint charPtr, string actorName, out InjectedAction? action)
    {
        lock (_ctrlLock)
        {
            if (charPtr != 0 && _injectedByPtr.TryGetValue(charPtr, out var qp) && qp.Count > 0)
            {
                action = qp.Dequeue();
                return true;
            }
            if (!string.IsNullOrEmpty(actorName) && _injectedByName.TryGetValue(actorName, out var qn) && qn.Count > 0)
            {
                action = qn.Dequeue();
                return true;
            }
        }
        action = null;
        return false;
    }

    /// <summary>Queue or directly enqueue an <see cref="InjectedAction"/> for <paramref name="actorCharPtr"/>.</summary>
    public static bool InjectAction(nint actorCharPtr, InjectedAction action)
    {
        if (action == null) return false;
        nint actor = actorCharPtr != 0 ? actorCharPtr : GetActiveTurnCharacter();
        if (actor == 0) return false;
        QueueInjectedActionPtr(actor, action);
        return true;
    }

    /// <summary>Queue an <see cref="InjectedAction"/> for a named or hex-pointer combatant.</summary>
    public static bool InjectAction(string actorNameOrHex, InjectedAction action)
    {
        if (action == null || string.IsNullOrWhiteSpace(actorNameOrHex)) return false;
        if (actorNameOrHex.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
            long.TryParse(actorNameOrHex.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out long ptr) &&
            ptr != 0)
        {
            QueueInjectedActionPtr((nint)ptr, action);
            return true;
        }
        QueueInjectedAction(actorNameOrHex, action);
        return true;
    }

    public static bool InjectAction(
        nint actorCharPtr,
        int kind,
        int tileX = 0,
        int tileY = 0,
        int orientX = 0,
        int orientY = 0,
        nint abilityPtr = 0,
        bool noCost = false)
    {
        return InjectAction(actorCharPtr, new InjectedAction
        {
            Kind = kind,
            AbilityPtr = abilityPtr,
            TileX = tileX,
            TileY = tileY,
            OrientX = orientX,
            OrientY = orientY,
            NoCost = noCost,
        });
    }

    // ── Portable `MTMA` TurnAction Injection (`0x88`-Byte TurnControl::QueueAction) ──

    /// <summary>
    /// Read the Glaiel `Ref&lt;T&gt;` generation token stored at `*(ulong*)(objPtr - 8)`
    /// (verified in `TurnControl::DoAction` @ `0x8E4E56` &amp; `0x8E5440`).
    /// </summary>
    public static bool TryReadSafeRefGen(nint objPtr, out ulong refGen)
    {
        refGen = 0;
        if (objPtr == 0 || !ModTheMewCore.IsReadablePub(objPtr - 8, 16))
            return false;
        refGen = *(ulong*)(objPtr - 8);
        return true;
    }

    public static ulong ReadSafeRefGen(nint objPtr)
        => TryReadSafeRefGen(objPtr, out ulong gen) ? gen : 0;

    /// <summary>
    /// Decode an `MTMA` v1 hex packet and inject the resolved portable `TurnAction`.
    /// </summary>
    public static bool InjectPortableActionHex(string mtmaHex, nint actorCharPtr = 0)
        => InjectPortableActionHex(mtmaHex, actorCharPtr, out _);

    public static bool InjectPortableActionHex(string mtmaHex, nint actorCharPtr, out string detail)
    {
        if (!ActionCodec.TryDecodeHex(mtmaHex, out PortableTurnAction? pta, out string err) || pta == null)
        {
            detail = $"MTMA decode failed: {err}";
            return false;
        }
        return InjectPortableAction(pta, actorCharPtr, out detail);
    }

    /// <summary>
    /// Resolve a pointer-free <see cref="PortableTurnAction"/> against live game memory (NEVER trusting
    /// raw wire pointers), validate its local `Ability*` and target board coordinates, orient the actor,
    /// and enqueue the exact `0x88`-byte `glaiel::TurnAction` via `GameResolver.EnqueueAction`
    /// (`TurnControl::QueueAction`, falling back to `QueueInjectedActionPtr` when outside `TurnControl`).
    /// </summary>
    public static bool InjectPortableAction(PortableTurnAction action, nint actorCharPtr = 0)
        => InjectPortableAction(action, actorCharPtr, out _);

    public static bool InjectPortableAction(PortableTurnAction action, nint actorCharPtr, out string detail)
    {
        detail = "";
        if (action == null)
        {
            detail = "Null PortableTurnAction";
            return false;
        }

        // Marshal onto the game main thread if invoked from a background thread while the game is ticking
        if (!IsLikelyMainThread() && VsHooks.HasMainThreadTick)
        {
            bool ok = false;
            string innerDetail = "";
            bool ran = VsHooks.RunOnMainThreadSync(() =>
            {
                ok = InjectPortableActionOnMainThread(action, actorCharPtr, out innerDetail);
            });
            detail = ran ? innerDetail : "Timed out marshaling InjectPortableAction onto main thread";
            return ran && ok;
        }

        return InjectPortableActionOnMainThread(action, actorCharPtr, out detail);
    }

    private static bool InjectPortableActionOnMainThread(PortableTurnAction action, nint actorCharPtr, out string detail)
    {
        detail = "";
        nint actor = ResolvePortableActor(action, actorCharPtr);
        if (actor == 0 || !ModTheMewCore.IsReadablePub(actor, 0x4D0))
        {
            detail = "Could not resolve live target Character* for PortableTurnAction";
            ModTheMewCore.Log($"[SyncEngine] InjectPortableAction rejected: {detail}");
            return false;
        }

        if (*(byte*)(actor + CHAR_DEAD) != 0)
        {
            detail = $"Actor 0x{actor:X} is dead";
            ModTheMewCore.Log($"[SyncEngine] InjectPortableAction rejected: {detail}");
            return false;
        }

        bool isEndTurn = action.ActionKind == 3 || action.ActionKind == 4 || action.SlotKind == ActionCodec.SLOT_ENDTURN;
        int nativeKind;
        nint abilityPtr = 0;

        ActionCodec.UnpackOrient(action.Orient, out int orientX, out int orientY);

        if (isEndTurn)
        {
            nativeKind = action.ActionKind == 4 ? 4 : 3;
            if (action.FacingX != 0 || action.FacingY != 0)
                SetFacing(actor, action.FacingX, action.FacingY, immediate: true);
            else if (orientX != 0 || orientY != 0)
                SetFacing(actor, orientX, orientY, immediate: true);
        }
        else if (action.ActionKind == 2 ||
                 (action.ActionKind == 0 && action.SlotKind >= ActionCodec.SLOT_MOVE && action.SlotKind <= ActionCodec.SLOT_BONUS))
        {
            nativeKind = 2; // TurnAction::Kind::ABILITY (used for Move, BasicAttack, Bonus, Spells, Items)

            // 1. Primary resolution: Character::FindAbility by GON name (never accepts raw hex pointers!)
            if (!string.IsNullOrWhiteSpace(action.AbilityGonName) &&
                !action.AbilityGonName.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                abilityPtr = CatSpawner.FindAbilityByName(actor, action.AbilityGonName, includeTemporary: true);
            }

            // 2. Fallback resolution: pointer-free slot & GON name scan on the local Character*
            if (abilityPtr == 0)
            {
                ActionCodec.TryResolveLiveAbility(actor, action, out abilityPtr);
            }

            if (abilityPtr == 0 || !ModTheMewCore.IsReadablePub(abilityPtr, 0x500))
            {
                detail = $"Failed to resolve live Ability* on 0x{actor:X} (slot={action.SlotKind}:{action.SlotIndex}, gon='{action.AbilityGonName}')";
                ModTheMewCore.Log($"[SyncEngine] InjectPortableAction rejected: {detail}");
                return false;
            }

            // Verify Ability::character (+0x10) belongs to this actor (or 0 for shared/unowned definitions)
            nint abilOwner = *(nint*)(abilityPtr + ABIL_OWNER_CHAR);
            if (abilOwner != 0 && abilOwner != actor)
            {
                detail = $"Resolved Ability* 0x{abilityPtr:X} owner 0x{abilOwner:X} != actor 0x{actor:X}";
                ModTheMewCore.Log($"[SyncEngine] InjectPortableAction rejected: {detail}");
                return false;
            }

            // Validate target board tile coordinates unless the ability explicitly permits off-map casts (+0x4B5)
            bool allowOffmap = *(byte*)(abilityPtr + ABIL_ALLOW_OFFMAP) != 0;
            if (!allowOffmap && !IsValidBoardTileForActor(actor, action.TileX, action.TileY, out int bw, out int bh))
            {
                detail = $"Target tile ({action.TileX},{action.TileY}) out of arena bounds ({bw}x{bh})";
                ModTheMewCore.Log($"[SyncEngine] InjectPortableAction rejected: {detail}");
                return false;
            }

            if (action.FacingX != 0 || action.FacingY != 0)
                SetFacing(actor, action.FacingX, action.FacingY, immediate: true);
            else if (orientX != 0 || orientY != 0)
                SetFacing(actor, orientX, orientY, immediate: true);
        }
        else
        {
            detail = $"Unsupported TurnAction::Kind {action.ActionKind}";
            ModTheMewCore.Log($"[SyncEngine] InjectPortableAction rejected: {detail}");
            return false;
        }

        return EnqueueOrStageNativeTurnAction(
            actor,
            nativeKind,
            abilityPtr,
            action.TileX,
            action.TileY,
            orientX,
            orientY,
            noCost: false,
            out detail);
    }

    /// <summary>
    /// Directly inject either a Move (`Character::move` @ `+0xD0`, `Kind = 2`) or an `EndTurn` (`Kind = 3`)
    /// `0x88`-byte `TurnAction` for <paramref name="actorCharPtr"/> (or the current active turn-taker when `0`).
    /// </summary>
    public static bool InjectDirectMoveOrEndTurn(
        nint actorCharPtr,
        bool isMove,
        int tileX = 0,
        int tileY = 0,
        int facingX = 0,
        int facingY = 0,
        bool noCost = false)
    {
        if (!IsLikelyMainThread() && VsHooks.HasMainThreadTick)
        {
            bool ok = false;
            bool ran = VsHooks.RunOnMainThreadSync(() =>
            {
                ok = InjectDirectMoveOrEndTurnOnMainThread(actorCharPtr, isMove, tileX, tileY, facingX, facingY, noCost);
            });
            return ran && ok;
        }

        return InjectDirectMoveOrEndTurnOnMainThread(actorCharPtr, isMove, tileX, tileY, facingX, facingY, noCost);
    }

    public static bool InjectDirectEndTurn(nint actorCharPtr = 0, int facingX = 0, int facingY = 0)
        => InjectDirectMoveOrEndTurn(actorCharPtr, isMove: false, 0, 0, facingX, facingY, noCost: false);

    private static bool InjectDirectMoveOrEndTurnOnMainThread(
        nint actorCharPtr,
        bool isMove,
        int tileX,
        int tileY,
        int facingX,
        int facingY,
        bool noCost)
    {
        nint actor = actorCharPtr != 0 ? actorCharPtr : GetActiveTurnCharacter();
        if (actor == 0 || !ModTheMewCore.IsReadablePub(actor, 0x4D0))
            return false;
        if (*(byte*)(actor + CHAR_DEAD) != 0)
            return false;

        if (facingX != 0 || facingY != 0)
            SetFacing(actor, facingX, facingY, immediate: true);

        if (!isMove)
        {
            return EnqueueOrStageNativeTurnAction(
                actor,
                kind: 3,
                abilityPtr: 0,
                tileX: 0,
                tileY: 0,
                orientX: facingX,
                orientY: facingY,
                noCost: false,
                out _);
        }

        nint moveAbil = *(nint*)(actor + CHAR_MOVE_ABIL);
        if (moveAbil == 0 || !ModTheMewCore.IsReadablePub(moveAbil, 0x500))
            return false;
        if (!IsValidBoardTileForActor(actor, tileX, tileY, out _, out _))
            return false;

        return EnqueueOrStageNativeTurnAction(
            actor,
            kind: 2,
            abilityPtr: moveAbil,
            tileX: tileX,
            tileY: tileY,
            orientX: facingX,
            orientY: facingY,
            noCost: noCost,
            out _);
    }

    private static bool EnqueueOrStageNativeTurnAction(
        nint actorPtr,
        int kind,
        nint abilityPtr,
        int tileX,
        int tileY,
        int orientX,
        int orientY,
        bool noCost,
        out string detail)
    {
        nint tc = CombatHooks.LastTurnControl;
        nint enqueueAddr = GameResolver.EnqueueAction;
        nint curTurn = (tc != 0 && ModTheMewCore.IsReadablePub(tc + TC_CURRENT_TURN, 8))
            ? *(nint*)(tc + TC_CURRENT_TURN)
            : 0;

        // TurnControl::DoAction @ 0x8E4E63 requires `ta.source == tc->current_turn` for Kind == 3 (EndTurn).
        // If an EndTurn arrives early before `actorPtr` becomes `tc->current_turn`, stage it into the
        // PlayerBrain queue so it fires on the exact frame `actorPtr`'s turn begins.
        bool canEnqueueNow = tc != 0 && enqueueAddr != 0 &&
            ModTheMewCore.IsReadablePub(tc, 0x170) &&
            (kind == 2 || curTurn == 0 || curTurn == actorPtr);

        if (canEnqueueNow)
        {
            // NOTE: First-generation arena allocations in VirtualGenerationalArenaAllocator have gen == 0,
            // which is 100% valid (`TurnControl::DoAction` compares `*(ulong*)(ch - 8) == ta.source.gen`).
            bool refGenOk = TryReadSafeRefGen(actorPtr, out ulong refGen);
            nint tobj = ModTheMewCore.IsReadablePub(actorPtr + CHAR_TOBJ, 8) ? *(nint*)(actorPtr + CHAR_TOBJ) : 0;
            bool pendingRemoval = tobj == 0 ||
                !ModTheMewCore.IsReadablePub(tobj + TOBJ_PENDING_REMOVAL, 1) ||
                *(byte*)(tobj + TOBJ_PENDING_REMOVAL) != 0;

            if (refGenOk && !pendingRemoval)
            {
                byte* ta = stackalloc byte[TA_SIZE];
                NativeMemory.Clear(ta, TA_SIZE);

                *(int*)(ta + TA_KIND)        = kind;
                *(nint*)(ta + TA_ABILITY)    = kind == 2 ? abilityPtr : 0;
                *(int*)(ta + TA_TILE_X)      = tileX;
                *(int*)(ta + TA_TILE_Y)      = tileY;
                *(int*)(ta + TA_ORIENT_X)    = (kind == 3 || kind == 4) ? 0 : orientX;
                *(int*)(ta + TA_ORIENT_Y)    = (kind == 3 || kind == 4) ? 0 : orientY;
                *(nint*)(ta + TA_SOURCE_PTR) = actorPtr;
                *(ulong*)(ta + TA_SOURCE_GEN) = refGen;
                *(byte*)(ta + TA_NO_COST)    = (byte)(noCost ? 1 : 0);
                *(byte*)(ta + TA_INTENTIONAL) = 1;
                // ta + 0x40..0x7F (`std::function<void()> CustomAction`) is zeroed (`_Ptrs[7]` @ +0x78 == 0),
                // so `TurnControl::QueueAction`'s callee destructor cleanup @ 0x8E390D is a safe no-op.

                ((delegate* unmanaged[Cdecl]<nint, nint, nint>)enqueueAddr)(tc, (nint)ta);
                string abilLabel = kind == 2 ? ActionCodec.ReadAbilityGonName(abilityPtr) : "EndTurn";
                detail = $"Enqueued TurnAction kind={kind} abil='{abilLabel}' (0x{abilityPtr:X}) tile=({tileX},{tileY}) actor=0x{actorPtr:X}";
                ModTheMewCore.Log($"[SyncEngine] {detail}");
                return true;
            }
        }

        // Fallback: stage into per-pointer PlayerBrain injection queue (`VsHooks.PlayerRequestActionDetour`)
        double tcDelay = (tc != 0 && ModTheMewCore.IsReadablePub(tc + 0x170, 8)) ? *(double*)(tc + 0x170) : double.NaN;
        int tcActKind = (tc != 0 && ModTheMewCore.IsReadablePub(tc + 0x90, 4)) ? *(int*)(tc + 0x90) : -1;
        ulong tcQSize = (tc != 0 && ModTheMewCore.IsReadablePub(tc + 0x60, 8)) ? *(ulong*)(tc + 0x60) : 0;
        byte tcStarted = (tc != 0 && ModTheMewCore.IsReadablePub(tc + 0x168, 1)) ? *(byte*)(tc + 0x168) : (byte)0;
        ulong dbgRefGen = ReadSafeRefGen(actorPtr);
        nint dbgTobj = (actorPtr != 0 && ModTheMewCore.IsReadablePub(actorPtr + CHAR_TOBJ, 8)) ? *(nint*)(actorPtr + CHAR_TOBJ) : 0;
        byte dbgPendRem = (dbgTobj != 0 && ModTheMewCore.IsReadablePub(dbgTobj + TOBJ_PENDING_REMOVAL, 1)) ? *(byte*)(dbgTobj + TOBJ_PENDING_REMOVAL) : (byte)255;

        QueueInjectedActionPtr(actorPtr, new InjectedAction
        {
            Kind = kind,
            AbilityPtr = kind == 2 ? abilityPtr : 0,
            TileX = tileX,
            TileY = tileY,
            OrientX = orientX,
            OrientY = orientY,
            NoCost = noCost,
        });
        detail = $"Staged InjectedAction kind={kind} abil=0x{abilityPtr:X} tile=({tileX},{tileY}) actor=0x{actorPtr:X} " +
                 $"(tc=0x{tc:X} curTurn=0x{curTurn:X} refGen=0x{dbgRefGen:X} tobj=0x{dbgTobj:X} pendRem={dbgPendRem} " +
                 $"delay={tcDelay:F1} actKind={tcActKind} q={tcQSize} started={tcStarted} halt={VsArena.ShouldHaltTurns})";
        ModTheMewCore.Log($"[SyncEngine] {detail}");
        return true;
    }

    /// <summary>
    /// Resolve the local live `Character*` targeted by a <see cref="PortableTurnAction"/> without
    /// ever trusting remote pointers.
    /// </summary>
    public static nint ResolvePortableActor(PortableTurnAction? action, nint explicitActorPtr = 0)
    {
        if (explicitActorPtr != 0 && ModTheMewCore.IsReadablePub(explicitActorPtr, 0x4D0))
            return explicitActorPtr;

        nint activeTurn = GetActiveTurnCharacter();
        if (action == null)
            return activeTurn;

        // 1. Specific SaveId match (VsArena P1/P2 mapping first, since session clones stamp CatData+0xC48 = ~0ULL)
        if (action.ActorSaveId != 0 && action.ActorSaveId != ulong.MaxValue)
        {
            var match = VsArena.CurrentMatch;
            if (match.Active)
            {
                int n1 = Math.Min(match.P1SaveIds.Count, match.P1Chars.Count);
                for (int i = 0; i < n1; i++)
                {
                    if (match.P1SaveIds[i] == action.ActorSaveId &&
                        match.P1Chars[i] != 0 &&
                        ModTheMewCore.IsReadablePub(match.P1Chars[i], 0x4D0))
                        return match.P1Chars[i];
                }
                int n2 = Math.Min(match.P2SaveIds.Count, match.P2Chars.Count);
                for (int i = 0; i < n2; i++)
                {
                    if (match.P2SaveIds[i] == action.ActorSaveId &&
                        match.P2Chars[i] != 0 &&
                        ModTheMewCore.IsReadablePub(match.P2Chars[i], 0x4D0))
                        return match.P2Chars[i];
                }
            }

            foreach (nint ch in CombatHooks.GetOrderedFighterAddresses())
            {
                if (ch == 0 || !ModTheMewCore.IsReadablePub(ch + CHAR_CAT_DATA, 8)) continue;
                nint catData = *(nint*)(ch + CHAR_CAT_DATA);
                if (catData != 0 && ModTheMewCore.IsReadablePub(catData + LiveGameState.PCHAR_CAT_ID, 8) &&
                    *(ulong*)(catData + LiveGameState.PCHAR_CAT_ID) == action.ActorSaveId)
                    return ch;
            }
        }

        // 2. For EndTurn, TurnControl::DoAction only honors the current turn-taker
        if ((action.ActionKind == 3 || action.ActionKind == 4 || action.SlotKind == ActionCodec.SLOT_ENDTURN) &&
            activeTurn != 0)
        {
            return activeTurn;
        }

        // 3. Ordered fighter / real-combatant index match
        if (action.ActorIndex >= 0)
        {
            var ordered = CombatHooks.GetOrderedFighterAddresses();
            var combatants = new List<nint>(ordered.Count);
            foreach (nint ch in ordered)
            {
                if (ch == 0 || !ModTheMewCore.IsReadablePub(ch, 0xD20)) continue;
                int type = *(int*)(ch + CombatHooks.CHAR_TYPE);
                bool isStatic = *(byte*)(ch + CombatHooks.CHAR_IS_STATIC) != 0;
                if (type != 4 && !isStatic)
                    combatants.Add(ch);
            }

            if (action.ActorIndex < combatants.Count)
                return combatants[action.ActorIndex];
            if (action.ActorIndex < ordered.Count && ordered[action.ActorIndex] != 0)
                return ordered[action.ActorIndex];
        }

        return activeTurn;
    }

    // ── Native Deterministic Test Damage (`Character::ReceiveDamage` @ `0x110120`) ──

    public static bool ApplyDeterministicTestDamage(string attackerNameOrHex, string targetNameOrHex, int damage)
    {
        nint attacker = string.IsNullOrWhiteSpace(attackerNameOrHex) ? 0 : CombatHooks.ResolveFighterPtr(attackerNameOrHex);
        nint target = CombatHooks.ResolveFighterPtr(targetNameOrHex);
        return ApplyDeterministicTestDamage(attacker, target, damage);
    }

    /// <summary>
    /// Apply real, deterministic, non-speculative combat damage through `GameResolver.CharacterReceiveDamage`
    /// (`void glaiel::Character::ReceiveDamage(const glaiel::DamageInstance&amp;)`, RVA `0x110120` on v1.1.21239),
    /// driving the full native pipeline:
    ///   `Character::ReceiveDamage` -&gt; `Character::receive_damage_passives` (`combat.receiveDamage`)
    ///   -&gt; HP reduction -&gt; `Character::Die` (`combat.characterDie`) -&gt; `VsArena.OnCharacterDied` (`vs.matchEnded`).
    /// </summary>
    public static bool ApplyDeterministicTestDamage(nint attackerPtr, nint targetPtr, int damage)
    {
        if (targetPtr == 0 || damage <= 0)
            return false;

        if (!IsLikelyMainThread() && VsHooks.HasMainThreadTick)
        {
            bool ok = false;
            bool ran = VsHooks.RunOnMainThreadSync(() =>
            {
                ok = ApplyDeterministicTestDamageOnMainThread(attackerPtr, targetPtr, damage);
            });
            return ran && ok;
        }

        return ApplyDeterministicTestDamageOnMainThread(attackerPtr, targetPtr, damage);
    }

    private static bool ApplyDeterministicTestDamageOnMainThread(nint attackerPtr, nint targetPtr, int damage)
    {
        if (targetPtr == 0 || damage <= 0 || !ModTheMewCore.IsReadablePub(targetPtr, 0xD20))
            return false;
        if (*(byte*)(targetPtr + CHAR_DEAD) != 0)
            return false;

        nint recvDmgAddr = GameResolver.CharacterReceiveDamage;
        if (recvDmgAddr == 0)
        {
            ModTheMewCore.Log("[SyncEngine] ApplyDeterministicTestDamage skipped: CharacterReceiveDamage unresolved");
            return false;
        }

        nint attackerValid = (attackerPtr != 0 && ModTheMewCore.IsReadablePub(attackerPtr, 0x4D0)) ? attackerPtr : 0;
        nint attackerTobj = (attackerValid != 0 && ModTheMewCore.IsReadablePub(attackerValid + CHAR_TOBJ, 8))
            ? *(nint*)(attackerValid + CHAR_TOBJ)
            : 0;
        if (attackerTobj != 0 && !ModTheMewCore.IsReadablePub(attackerTobj - 8, 0xB0))
            attackerTobj = 0;

        byte* dmg = stackalloc byte[DMG_SIZE];
        NativeMemory.Clear(dmg, DMG_SIZE);

        *(nint*)(dmg + DMG_SOURCE_TOBJ)   = attackerTobj;
        *(nint*)(dmg + DMG_KILL_CREDIT)   = attackerValid;
        *(nint*)(dmg + DMG_STATUS_CREDIT) = attackerValid;
        *(long*)(dmg + DMG_CAST_ID)       = Interlocked.Increment(ref _syntheticCastId);
        *(double*)(dmg + DMG_ACCURACY)    = 1.0;
        *(double*)(dmg + DMG_CRIT_CHANCE) = 0.0;
        *(double*)(dmg + DMG_CRIT_MULT)   = 1.0;

        // Disassembly-verified deterministic flags (DamageInstance.h + 0x110120 / 0x31220 / 0x481C0):
        //   +0x59: 0x40 = exists (missed=0, blocked=0, crit=0, backstab=0)
        //   +0x5A: 0x58 = piercing (0x08) | cant_miss (0x10) | force_no_knockback (0x40)
        //   +0x5B: 0x0C = ignore_immunity (0x04) | force_no_contact (0x08) (speculative=0, non_lethal=0)
        //   +0x5D: 0x81 = do_not_reduce_damage (0x01) | is_specified_as_damage (0x80)
        *(byte*)(dmg + DMG_FLAGS0)        = 0x40;
        *(byte*)(dmg + DMG_FLAGS1)        = 0x58;
        *(byte*)(dmg + DMG_FLAGS2)        = 0x0C;
        *(byte*)(dmg + DMG_FLAGS4)        = 0x81;
        *(int*)(dmg + DMG_BACKSTAB_MODE)  = 2; // BackstabMode::NONE
        *(int*)(dmg + DMG_TYPE)           = 1; // DamageInstance::Type::PHYSICAL
        *(int*)(dmg + DMG_AMOUNT)         = damage;

        if (TryGetTile(targetPtr, out int tx, out int ty))
        {
            *(int*)(dmg + DMG_TILE_X) = tx;
            *(int*)(dmg + DMG_TILE_Y) = ty;
        }

        // Empty TemporaryPodBuffer<32> at +0xB0 and preallocated capacity=4 inline buffer at +0xC0
        *(int*)(dmg + DMG_ADD_STATUS_CAP)     = 0;
        *(int*)(dmg + DMG_ADD_STATUS_CAP + 4) = 0;
        *(nint*)(dmg + DMG_ADD_STATUS_CAP + 8) = 0;
        *(int*)(dmg + DMG_STATUSES_CAP)       = 4;
        *(int*)(dmg + DMG_STATUSES_CAP + 4)   = 0;

        ((delegate* unmanaged[Cdecl]<nint, nint, void>)recvDmgAddr)(targetPtr, (nint)dmg);
        return true;
    }

    // ── Internal Helpers ─────────────────────────────────────────────

    internal static bool IsLikelyMainThread()
    {
        try { return Hooker.MTM_GetTlsRngStream() != 0; }
        catch { return false; }
    }

    internal static nint GetActiveTurnCharacter()
    {
        nint tc = CombatHooks.LastTurnControl;
        if (tc != 0 && ModTheMewCore.IsReadablePub(tc + TC_CURRENT_TURN, 8))
        {
            nint cur = *(nint*)(tc + TC_CURRENT_TURN);
            if (cur != 0) return cur;
        }
        return VsHooks.ActiveTurnCharPtr;
    }

    private static bool IsValidBoardTileForActor(nint actorPtr, int tileX, int tileY, out int width, out int height)
    {
        width = 0;
        height = 0;

        if (actorPtr != 0 && ModTheMewCore.IsReadablePub(actorPtr + CHAR_GRID, 8))
        {
            nint grid = *(nint*)(actorPtr + CHAR_GRID);
            if (grid != 0 && ModTheMewCore.IsReadablePub(grid + GRID_WIDTH, 8))
            {
                int w = *(int*)(grid + GRID_WIDTH);
                int h = *(int*)(grid + GRID_HEIGHT);
                if (w > 0 && w <= 64 && h > 0 && h <= 64)
                {
                    width = w;
                    height = h;
                }
            }
        }

        if (width <= 0 && !CatSpawner.TryGetBoardSize(out width, out height))
        {
            return tileX >= -16 && tileX <= 64 && tileY >= -16 && tileY <= 64;
        }

        return tileX >= 0 && tileX < width && tileY >= 0 && tileY < height;
    }

    // ── FNV-1a Helpers ───────────────────────────────────────────────

    private static void MixByte(ref ulong h, byte b)
    {
        h ^= b;
        h *= 0x100000001B3UL;
    }

    private static void MixI32(ref ulong h, int v)
    {
        uint u = (uint)v;
        MixByte(ref h, (byte)(u & 0xFF));
        MixByte(ref h, (byte)((u >> 8) & 0xFF));
        MixByte(ref h, (byte)((u >> 16) & 0xFF));
        MixByte(ref h, (byte)((u >> 24) & 0xFF));
    }

    private static void MixU64(ref ulong h, ulong u)
    {
        for (int i = 0; i < 8; i++)
            MixByte(ref h, (byte)((u >> (i * 8)) & 0xFF));
    }
}
