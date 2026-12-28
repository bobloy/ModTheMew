using System;
using System.Collections.Generic;
using MoonSharp.Interpreter;

namespace ModTheMew;

/// <summary>
/// Live read/write proxy for a persistent CatData struct in game memory
/// (obtained via CatDB or Character+0x88). Verified against v1.1.21239.
/// </summary>
[MoonSharpUserData]
public unsafe class GameCharProxy
{
    private readonly nint _ptr;

    public const int NAME = LiveGameState.PCHAR_NAME;
    public const int BASE_STATS = LiveGameState.PCHAR_BASE_STATS;
    public const int BONUS_STATS = LiveGameState.PCHAR_BONUS_STATS;
    public const int INJURY_STATS = LiveGameState.PCHAR_INJURY_STATS;
    public const int FLAGS = LiveGameState.PCHAR_FLAGS;
    public const int CLASS = LiveGameState.PCHAR_CLASS;
    public const int LEVEL = LiveGameState.PCHAR_LEVEL;
    public const int LIFESTAGE = LiveGameState.PCHAR_LIFESTAGE;

    public GameCharProxy(nint ptr) => _ptr = ptr;
    public bool IsValid => _ptr != 0 && ModTheMewCore.IsReadablePub(_ptr, 0xC58);
    public string ptr => $"0x{_ptr:X}";

    public string name => GameData.ReadWString(_ptr + NAME);
    public string className => GameData.ReadGString(_ptr + CLASS);
    public int level => *(int*)(_ptr + LEVEL);
    public ulong flags => *(ulong*)(_ptr + FLAGS);
    public bool isRetired => (flags & CatDatabase.FLAG_RETIRED) != 0;
    public bool isDead => (flags & CatDatabase.FLAG_DEAD) != 0;

    public override string ToString() => $"CatData \"{name}\" Lv.{level} {className} at {ptr}";
}

/// <summary>
/// Unified cat model populated from LZ4-decompressed SQLite saves (CatDatabase)
/// or live memory. Primary API model exposed to Lua scripts and VS draft logic.
/// </summary>
[MoonSharpUserData]
public class CatData
{
    public int id;
    public string name = "";
    public string sprite = "";
    public string colorScheme = "";
    public int blobSize;

    // Abilities & passives
    public string attack = "";
    public string spell0 = "";
    public string spell1 = "";
    public string spell2 = "";
    public string spell3 = "";
    public string passive0 = "";
    public string passive1 = "";
    public string disorder0 = "";
    public string disorder1 = "";

    // Total stats (base + level + injury deltas)
    public int str, dex, con, @int, spd, cha, lck;

    // Metadata
    public string className = "";
    public int level;
    public int gender; // 0=Male, 1=Female, 2=Neutral
    public int lifestage; // 0=Young, 1=Midage, 2=Old
    public ulong flags;
    public bool isRetired;
    public bool isDead;
    public bool isDonated;
    public bool isTrashed;
    public bool onAdventure;
    public bool isVsEligible;
    public long birthday;
    public double coi;
    public string voice = "";
    public Dictionary<string, string> equipment = new();

    // Derived
    public int spellCount => (spell0 != "" ? 1 : 0) + (spell1 != "" ? 1 : 0) +
                             (spell2 != "" ? 1 : 0) + (spell3 != "" ? 1 : 0);
    public int passiveCount => (passive0 != "" ? 1 : 0) + (passive1 != "" ? 1 : 0);
    public int disorderCount => (disorder0 != "" ? 1 : 0) + (disorder1 != "" ? 1 : 0);
    public int totalStats => str + dex + con + @int + spd + cha + lck;

    public override string ToString() => $"#{id} {name} Lv.{level} {className}";
}
