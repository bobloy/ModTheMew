using System;
using MoonSharp.Interpreter;

namespace ModTheMew;

/// <summary>
/// Live read/write proxy for a combat Character struct in game memory.
/// All property reads/writes go directly to game memory — always current.
/// Exposed to Lua as a UserData type.
/// </summary>
[MoonSharpUserData]
public unsafe class CombatCharProxy
{
    private readonly nint _ptr;

    public CombatCharProxy(nint ptr) => _ptr = ptr;

    public bool IsValid => _ptr != 0 && ModTheMewCore.IsReadablePub(_ptr, 3400);

    // ── Identity ──────────────────────────────────────────────────
    public string name => GameData.ReadWString(_ptr + CombatHooks.CHAR_NAME);
    public string ptr => $"0x{_ptr:X}";

    // ── HP ────────────────────────────────────────────────────────
    public int hp
    {
        get => *(int*)(_ptr + CombatHooks.CHAR_HP);
        set => *(int*)(_ptr + CombatHooks.CHAR_HP) = value;
    }

    public int maxHp
    {
        get => *(int*)(_ptr + CombatHooks.CHAR_MAX_HP);
        set => *(int*)(_ptr + CombatHooks.CHAR_MAX_HP) = value;
    }

    public int barrierHp
    {
        get => *(int*)(_ptr + CombatHooks.CHAR_BARRIER_HP);
        set => *(int*)(_ptr + CombatHooks.CHAR_BARRIER_HP) = value;
    }

    public int lives
    {
        get => *(int*)(_ptr + CombatHooks.CHAR_LIVES);
        set => *(int*)(_ptr + CombatHooks.CHAR_LIVES) = value;
    }

    public bool isDead => *(byte*)(_ptr + CombatHooks.CHAR_IS_DEAD) != 0;
    public bool isPlayer => *(byte*)(_ptr + CombatHooks.CHAR_IS_PLAYER) != 0;

    // ── Type ──────────────────────────────────────────────────────
    public int type => *(int*)(_ptr + CombatHooks.CHAR_TYPE);
    public bool isEnemy => type == 0 || type == 1 || type == 2;
    public bool isCat => type == 3;
    public bool isObject => type == 4;
    public bool isStatic => *(byte*)(_ptr + CombatHooks.CHAR_IS_STATIC) != 0;
    public bool isChampion => *(byte*)(_ptr + CombatHooks.CHAR_IS_CHAMPION) != 0;
    public bool isElite => *(byte*)(_ptr + CombatHooks.CHAR_IS_ELITE) != 0;
    public bool isRealCombatant => !isStatic && !isObject && *(byte*)(_ptr + CombatHooks.CHAR_IS_INANIMATE) == 0;

    // ── Base Stats ────────────────────────────────────────────────
    public int str
    {
        get => *(int*)(_ptr + CombatHooks.CHAR_STR);
        set => *(int*)(_ptr + CombatHooks.CHAR_STR) = value;
    }

    public int dex
    {
        get => *(int*)(_ptr + CombatHooks.CHAR_DEX);
        set => *(int*)(_ptr + CombatHooks.CHAR_DEX) = value;
    }

    public int con
    {
        get => *(int*)(_ptr + CombatHooks.CHAR_CON);
        set => *(int*)(_ptr + CombatHooks.CHAR_CON) = value;
    }

    public int @int
    {
        get => *(int*)(_ptr + CombatHooks.CHAR_INT);
        set => *(int*)(_ptr + CombatHooks.CHAR_INT) = value;
    }

    public int spd
    {
        get => *(int*)(_ptr + CombatHooks.CHAR_SPD);
        set => *(int*)(_ptr + CombatHooks.CHAR_SPD) = value;
    }

    public int cha
    {
        get => *(int*)(_ptr + CombatHooks.CHAR_CHA);
        set => *(int*)(_ptr + CombatHooks.CHAR_CHA) = value;
    }

    public int lck
    {
        get => *(int*)(_ptr + CombatHooks.CHAR_LCK);
        set => *(int*)(_ptr + CombatHooks.CHAR_LCK) = value;
    }

    // ── Buffed Stats (runtime, includes active buffs) ─────────────
    public int buffedStr => *(int*)(_ptr + CombatHooks.CHAR_BUFFED_STR);
    public int buffedDex => *(int*)(_ptr + CombatHooks.CHAR_BUFFED_DEX);
    public int buffedCon => *(int*)(_ptr + CombatHooks.CHAR_BUFFED_CON);
    public int buffedInt => *(int*)(_ptr + CombatHooks.CHAR_BUFFED_INT);
    public int buffedSpd => *(int*)(_ptr + CombatHooks.CHAR_BUFFED_SPD);

    // ── Combat Attributes ─────────────────────────────────────────
    public int baseMovement
    {
        get => *(int*)(_ptr + CombatHooks.CHAR_BASE_MOVE);
        set => *(int*)(_ptr + CombatHooks.CHAR_BASE_MOVE) = value;
    }

    public int initiative
    {
        get => *(int*)(_ptr + CombatHooks.CHAR_INITIATIVE);
        set => *(int*)(_ptr + CombatHooks.CHAR_INITIATIVE) = value;
    }

    public int manaRegen
    {
        get => *(int*)(_ptr + CombatHooks.CHAR_MANA_REGEN);
        set => *(int*)(_ptr + CombatHooks.CHAR_MANA_REGEN) = value;
    }

    public int hpRegen
    {
        get => *(int*)(_ptr + CombatHooks.CHAR_HP_REGEN);
        set => *(int*)(_ptr + CombatHooks.CHAR_HP_REGEN) = value;
    }

    public int maxMana
    {
        get => *(int*)(_ptr + CombatHooks.CHAR_MAX_MANA);
        set => *(int*)(_ptr + CombatHooks.CHAR_MAX_MANA) = value;
    }

    public int critChance
    {
        get => *(int*)(_ptr + CombatHooks.CHAR_CRIT_CHANCE);
        set => *(int*)(_ptr + CombatHooks.CHAR_CRIT_CHANCE) = value;
    }

    // ── Methods ───────────────────────────────────────────────────
    public void heal(int amount)
    {
        int newHp = hp + amount;
        if (newHp > maxHp) newHp = maxHp;
        hp = newHp;
    }

    public void damage(int amount)
    {
        int newHp = hp - amount;
        if (newHp < 0) newHp = 0;
        hp = newHp;
    }

    public void kill()
    {
        hp = 0;
        *(byte*)(_ptr + CombatHooks.CHAR_IS_DEAD) = 1;
    }

    public void revive(int newHp = -1)
    {
        *(byte*)(_ptr + CombatHooks.CHAR_IS_DEAD) = 0;
        if (newHp < 0) newHp = maxHp;
        hp = newHp;
    }

    public override string ToString()
    {
        string typeStr = type switch { 0 => "Enemy", 1 => "Small", 2 => "Boss", 3 => "Cat", 4 => "Object", _ => $"T{type}" };
        return $"[{typeStr}] {name} HP:{hp}/{maxHp}";
    }
}
