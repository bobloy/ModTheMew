using System;
using System.Runtime.InteropServices;

namespace ModTheMew;

/// <summary>
/// Canonical engine struct read helpers, active turn metadata, and direct toast-banner
/// routing used across ModTheMew framework modules without coupling to multiplayer classes.
/// </summary>
public static unsafe class CoreCombatUtil
{
    private const string BOOT = "ModTheMewBoot.dll";

    // Verified v1.1.21239 Character / TacticsObject / Ability / GonObject offsets
    public const int CHAR_TOBJ          = 0x60;
    public const int CHAR_MOVE_ABIL     = 0xD0;
    public const int CHAR_ATTACK_ABIL   = 0xD8;
    public const int CHAR_BONUS_ABIL    = 0xE0;
    public const int CHAR_SPELLS_COUNT  = 0xEC;
    public const int CHAR_SPELLS_DATA   = 0xF0;
    public const int CHAR_FACTION       = 0x350;
    public const int CHAR_FACING        = 0x388;
    public const int CHAR_DESIRE_FACING = 0x390;
    public const int CHAR_EQUIP_FIRST   = 0x408;
    public const int CHAR_EQUIP_LAST    = 0x410;
    public const int EQUIP_BIND_STRIDE  = 0x50;
    public const int EQUIP_BIND_ABILITY = 0x28;
    public const int TOBJ_TILE          = 0x48;
    public const int TOBJ_OWNER         = 0x98;
    public const int ABILITY_GON_DATA   = 0x28;
    public const int GON_OBJECT_NAME    = 0x88;

    [DllImport(BOOT, CallingConvention = CallingConvention.Cdecl)]
    private static extern void MTM_LobbySetBanner([MarshalAs(UnmanagedType.LPUTF8Str)] string utf8Text, int highlightKind);

    private static volatile string _activeTurnTaker = "";
    private static nint _activeTurnCharPtr;
    private static volatile bool _activeIsPlayer;

    private static int _beginCount;
    private static int _endCount;
    private static int _abilityCount;
    private static int _enqueueCount;
    private static int _canceledCount;

    /// <summary>Name of the character whose BeginTurn fired most recently.</summary>
    public static string ActiveTurnTaker => _activeTurnTaker;

    /// <summary>Pointer to the character whose BeginTurn fired most recently.</summary>
    public static nint ActiveTurnCharPtr => _activeTurnCharPtr;

    /// <summary>True if the current active turn-taker is a player cat.</summary>
    public static bool ActiveIsPlayer => _activeIsPlayer;

    public static void SetActiveTurn(string actorName, nint charPtr, bool isPlayer)
    {
        _activeTurnTaker = actorName ?? "";
        _activeTurnCharPtr = charPtr;
        _activeIsPlayer = isPlayer;
    }

    public static void UpdateTurnCounts(int begin, int end, int ability, int enqueue, int canceled)
    {
        _beginCount = begin;
        _endCount = end;
        _abilityCount = ability;
        _enqueueCount = enqueue;
        _canceledCount = canceled;
    }

    public static (int begin, int end, int ability, int enqueue, int canceled) GetTurnCounts()
        => (_beginCount, _endCount, _abilityCount, _enqueueCount, _canceledCount);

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

    public static bool SetFacing(nint charPtr, int fx, int fy, bool immediate = true)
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

    public static bool TryReadTlsRng(out ulong s0, out ulong s1, out ulong s2, out ulong s3)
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

    public static bool TryWriteTlsRng(ulong s0, ulong s1, ulong s2, ulong s3)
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

    public static string ReadAbilityGonName(nint abilityPtr)
    {
        if (abilityPtr == 0 || !ModTheMewCore.IsReadablePub(abilityPtr + ABILITY_GON_DATA, 8))
            return "";
        nint gonPtr = *(nint*)(abilityPtr + ABILITY_GON_DATA);
        if (gonPtr == 0 || !ModTheMewCore.IsReadablePub(gonPtr + GON_OBJECT_NAME, 32))
            return "";
        return ModTheMewCore.SafeReadGStringPub(gonPtr + GON_OBJECT_NAME);
    }

    /// <summary>
    /// Pure memory slot-scan fallback resolving an `Ability*` on `charPtr` by its GON ability name
    /// across move, basic attack, bonus, active spell, and equipment ability slots.
    /// </summary>
    public static bool TryFindAbilityBySlotScan(nint charPtr, string gonName, out nint abilityPtr)
    {
        abilityPtr = 0;
        if (charPtr == 0 || string.IsNullOrEmpty(gonName) || !ModTheMewCore.IsReadablePub(charPtr, 0x420))
            return false;

        nint movePtr = *(nint*)(charPtr + CHAR_MOVE_ABIL);
        if (movePtr != 0 && string.Equals(ReadAbilityGonName(movePtr), gonName, StringComparison.Ordinal))
        {
            abilityPtr = movePtr;
            return true;
        }

        nint atkPtr = *(nint*)(charPtr + CHAR_ATTACK_ABIL);
        if (atkPtr != 0 && string.Equals(ReadAbilityGonName(atkPtr), gonName, StringComparison.Ordinal))
        {
            abilityPtr = atkPtr;
            return true;
        }

        nint bonusPtr = *(nint*)(charPtr + CHAR_BONUS_ABIL);
        if (bonusPtr != 0 && string.Equals(ReadAbilityGonName(bonusPtr), gonName, StringComparison.Ordinal))
        {
            abilityPtr = bonusPtr;
            return true;
        }

        int spellCount = *(int*)(charPtr + CHAR_SPELLS_COUNT);
        nint spellData = *(nint*)(charPtr + CHAR_SPELLS_DATA);
        if (spellCount > 0 && spellCount <= 32 && spellData != 0 && ModTheMewCore.IsReadablePub(spellData, spellCount * 8))
        {
            for (int i = 0; i < spellCount; i++)
            {
                nint cand = *(nint*)(spellData + i * 8);
                if (cand != 0 && string.Equals(ReadAbilityGonName(cand), gonName, StringComparison.Ordinal))
                {
                    abilityPtr = cand;
                    return true;
                }
            }
        }

        nint eqFirst = *(nint*)(charPtr + CHAR_EQUIP_FIRST);
        nint eqLast = *(nint*)(charPtr + CHAR_EQUIP_LAST);
        if (eqFirst != 0 && eqLast > eqFirst)
        {
            long byteLen = (long)(eqLast - eqFirst);
            int eqCount = (int)(byteLen / EQUIP_BIND_STRIDE);
            if (eqCount > 0 && eqCount <= 16 && ModTheMewCore.IsReadablePub(eqFirst, (int)byteLen))
            {
                for (int i = 0; i < eqCount; i++)
                {
                    nint cand = *(nint*)(eqFirst + i * EQUIP_BIND_STRIDE + EQUIP_BIND_ABILITY);
                    if (cand != 0 && string.Equals(ReadAbilityGonName(cand), gonName, StringComparison.Ordinal))
                    {
                        abilityPtr = cand;
                        return true;
                    }
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Display or clear a status/toast banner directly through `ModTheMewBoot.dll`'s
    /// `MTM_OverlayShowToast` export, falling back gracefully to `MTM_LobbySetBanner`
    /// when the in-game OpenGL overlay is unavailable or running against an older boot DLL.
    /// </summary>
    public static void ShowToastBanner(string text, int highlightKind = 0, int durationMs = 3500)
    {
        string msg = text ?? "";
        bool overlayOk = false;
        if (!string.IsNullOrEmpty(msg))
            overlayOk = HudBridge.OverlayShowToast(msg, durationMs, highlightKind);

        if (!overlayOk || !HudBridge.OverlayAvailable)
        {
            try
            {
                MTM_LobbySetBanner(msg, highlightKind);
            }
            catch
            {
                // Graceful degradation if ModTheMewBoot.dll is unavailable
            }
        }
    }
}
