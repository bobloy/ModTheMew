using System;
using System.Collections.Generic;
using System.IO;

namespace ModTheMew;

/// <summary>
/// Live game state reader — reads directly from game memory using v1.1 + v1.2
/// disassembly-verified offsets (MewDirector, CatDatabase, HouseInventory,
/// GlobalProgressionData +0x000..+0x450, and CatData +0x018..+0xC58 all verified identical
/// between v1.1 `ts=0x6A9C51E5` and v1.2 `ts=0x6B28A4D1`).
/// </summary>
public static unsafe class LiveGameState
{
    // ── MewDirector offsets (v1.1 + v1.2 verified identical) ─────
    public const int DIR_CURRENT_DAY = 0x580;           // 1408, int64
    public const int DIR_INVENTORY = 0x588;             // 1416, void*
    public const int DIR_TROLL_ENGINE = 0x590;          // 1424, void*
    public const int DIR_CATDB = 0x598;                 // 1432, CatDatabase*
    public const int DIR_FURNITURE = 0x5A0;             // 1440, HouseInventory*
    public const int DIR_PROGRESSION = 0x5A8;           // 1448, GlobalProgressionData*
    public const int DIR_BATTLE_CATS_COUNT = 0x5BC;     // 1468, int32 (podvector<int64_t> size)
    public const int DIR_BATTLE_CATS_PTR = 0x5C0;       // 1472, int64_t* cat UIDs
    public const int DIR_FAMILIARS_COUNT = 0x644;       // 1604, int32
    public const int DIR_FAMILIARS_PTR = 0x648;         // 1608, Character**
    public const int DIR_NEXT_EVENT_BONUS = 0x6D0;      // 1744, int32
    public const int DIR_EXTRA_EVENTS = 0x6D4;          // 1748, int32
    public const int DIR_NODE_TYPE = 0x6D8;             // 1752, MapNodeType (int32)
    public const int DIR_CURRENT_ACT = 0x6DC;           // 1756, int32
    public const int DIR_CURRENT_CHAPTER = 0x6E0;       // 1760, int32
    public const int DIR_CHAPTER_ID = 0x6E8;            // 1768, glaiel::string (32B)
    public const int DIR_HOUSE_BOSS = 0x70C;            // 1804, bool
    public const int DIR_SAVESCUM_LOCATION = 0x710;     // 1808, SaveScumLocation (int32)
    public const int DIR_SAVESCUM_TOOK_ACTION = 0x714;  // 1812, bool
    public const int DIR_IS_PRODUCTION = 0x715;         // 1813, bool (realsave)

    // Backward-compatible aliases
    public const int OFF_CATDB = DIR_CATDB;
    public const int OFF_SENTINEL = 240;                // catdb -> sentinel node
    public const int NODE_CAT_ID = 16;                  // node -> cat_id (int64)
    public const int NODE_CHAR_PTR = 24;                // node -> CatData* (nint)
    public const int DIR_GAME_PHASE = DIR_NODE_TYPE;
    public const int DIR_CHAPTER_NUM = DIR_CURRENT_CHAPTER;
    public const int DIR_CHAPTER_NAME = DIR_CHAPTER_ID;
    public const int DIR_COMBAT_TYPE = DIR_SAVESCUM_LOCATION;

    // ── HouseInventory offsets (MewDirector+0x5A0, v1.1 + v1.2 identical) ──
    public const int HOUSE_FOOD = 0xB0;                 // 176, int32
    public const int HOUSE_GOLD = 0xB4;                 // 180, int32
    public const int HOUSE_BLANK_COLLARS = 0xB8;        // 184, int32
    public const int HOUSE_STORAGE = 0xBC;              // 188, int32

    // ── GlobalProgressionData offsets (MewDirector+0x5A8) ────────
    // Verified identical on v1.1 and v1.2 across +0x000..+0x450 (v1.2 ButchQuest +0xD8/+0x110
    // insertions begin at +0x454, leaving PROG_ACT1/2/3_DIFF unchanged).
    // NOTE: `GlobalProgressionData` inherits `Component` (`0x38` bytes), so `+0x18..+0x1F` is
    // `Component::entity` (not a day field) and there is no separate `absolute_day` field on
    // `GlobalProgressionData`; `PROG_ABSOLUTE_DAY` is retained only for API constant compatibility,
    // and `GetAbsoluteDay()` reads `MewDirector + DIR_CURRENT_DAY` (`+0x580`, the engine's cumulative day).
    public const int PROG_ABSOLUTE_DAY = 0x01C;         // legacy constant; see GetAbsoluteDay()
    public const int PROG_ACT1_DIFF = 0x410;            // 1040, int32
    public const int PROG_ACT2_DIFF = 0x428;            // 1064, int32
    public const int PROG_ACT3_DIFF = 0x440;            // 1088, int32

    // ── CatData offsets (sizeof=0xC58, v1.1 + v1.2 identical) ────
    public const int PCHAR_NAME = 0x018;                // 24,   glaiel::wstring
    public const int PCHAR_GENDER = 0x058;              // 88,   int32 (0=Male,1=Female,2=Neutral)
    public const int PCHAR_VOICE = 0x6C8;               // 1736, std::string (32B, SerializeCatData verified)
    public const int PCHAR_VOICE_PITCH = 0x6E8;         // 1768, double (8B, SerializeCatData verified)
    public const int PCHAR_BASE_STATS = 0x6F0;          // 1776, int32[7] (heritable)
    public const int PCHAR_BONUS_STATS = 0x70C;         // 1804, int32[7] (level/event bonus)
    public const int PCHAR_INJURY_STATS = 0x728;        // 1832, int32[7] (injury deltas)
    public const int PCHAR_CAMPAIGN_HP = 0x7A8;         // 1960, int32 (CampaignStats.hp)
    public const int PCHAR_CAMPAIGN_DEAD = 0x7AC;       // 1964, byte  (CampaignStats.dead)
    public const int PCHAR_ATTACK = 0x7F0;              // 2032, glaiel::string (actives_basic[1])
    public const int PCHAR_SPELL0 = 0x810;              // 2064, glaiel::string
    public const int PCHAR_SPELL1 = 0x830;              // 2096
    public const int PCHAR_SPELL2 = 0x850;              // 2128
    public const int PCHAR_SPELL3 = 0x870;              // 2160
    public const int PCHAR_PASSIVE0 = 0x910;            // 2320, glaiel::string
    public const int PCHAR_PASSIVE1 = 0x938;            // 2360
    public const int PCHAR_DISORDER0 = 0x960;           // 2400, glaiel::string
    public const int PCHAR_DISORDER1 = 0x988;           // 2440
    public const int PCHAR_LIBIDO = 0xBB8;              // 3000, double
    public const int PCHAR_SEXUALITY = 0xBC0;           // 3008, double
    public const int PCHAR_AGGRESSION = 0xBE8;          // 3048, double
    public const int PCHAR_FERTILITY = 0xBF0;           // 3056, double
    public const int PCHAR_FLAGS = 0xBF8;               // 3064, uint64 (CatDatabase.FLAG_*)
    public const int PCHAR_CLASS = 0xC10;               // 3088, glaiel::string (collar)
    public const int PCHAR_LEVEL = 0xC30;               // 3120, int32
    public const int PCHAR_LIFESTAGE = 0xC34;           // 3124, int32 (0=Young,1=Midage,2=Old)
    public const int PCHAR_BIRTH_DAY = 0xC38;           // 3128, int64
    public const int PCHAR_DEATH_DAY = 0xC40;           // 3136, int64
    public const int PCHAR_CAT_ID = 0xC48;              // 3144, int64
    public const int PCHAR_INBREED = 0xC50;             // 3152, double

    public const ulong FLAG_NO_BREED = 0x200000UL;      // bit 21: breed-excluded

    // ── MewDirector access ───────────────────────────────────────

    private static nint Director => ModTheMewCore.CapturedDirector;

    public static bool IsDirectorValid => Director != 0 && ModTheMewCore.IsReadablePub(Director, 2000);

    public static long CurrentDay => IsDirectorValid ? *(long*)(Director + DIR_CURRENT_DAY) : -1;

    public static bool IsInCombat => CombatHooks.GetActiveFighterAddresses().Count > 0;

    public static bool SaveScumTookAction => IsDirectorValid && *(byte*)(Director + DIR_SAVESCUM_TOOK_ACTION) != 0;

    public static int CombatType => IsDirectorValid ? *(int*)(Director + DIR_SAVESCUM_LOCATION) : 0;

    public static int GamePhase => IsDirectorValid ? *(int*)(Director + DIR_NODE_TYPE) : -1;

    public static int ChapterNum => IsDirectorValid ? *(int*)(Director + DIR_CURRENT_CHAPTER) : -1;

    public static string ChapterName => IsDirectorValid ? GameData.ReadGString(Director + DIR_CHAPTER_ID) : "";

    // ── World & GlobalProgressionData helpers ────────────────────

    private static nint ResolveProgressionPtr()
    {
        if (!IsDirectorValid) return 0;
        nint prog = *(nint*)(Director + DIR_PROGRESSION);
        return (prog != 0 && ModTheMewCore.IsReadablePub(prog, 0x20)) ? prog : 0;
    }

    public static int GetNextEventBonus()
        => IsDirectorValid ? *(int*)(Director + DIR_NEXT_EVENT_BONUS) : 0;

    public static bool SetNextEventBonus(int value)
    {
        if (!IsDirectorValid) return false;
        *(int*)(Director + DIR_NEXT_EVENT_BONUS) = Math.Clamp(value, 0, 999);
        return true;
    }

    public static int GetExtraEvents()
        => IsDirectorValid ? *(int*)(Director + DIR_EXTRA_EVENTS) : 0;

    public static bool SetExtraEvents(int value)
    {
        if (!IsDirectorValid) return false;
        *(int*)(Director + DIR_EXTRA_EVENTS) = Math.Clamp(value, 0, 99);
        return true;
    }

    public static int GetAbsoluteDay()
    {
        // `MewDirector + DIR_CURRENT_DAY` (+0x580, int64) is the engine's sole cumulative campaign day
        // counter (0 = Jun 1, 3 = Jun 4, incremented each day in `HouseEndDay`, saved as `"current_day"`).
        long day = CurrentDay;
        if (day < 0) return -1;
        return day > int.MaxValue ? int.MaxValue : (int)day;
    }

    public static List<long> GetPartyCatIds()
    {
        var ids = new List<long>();
        if (!IsDirectorValid) return ids;
        int count = *(int*)(Director + DIR_BATTLE_CATS_COUNT);
        nint ptr = *(nint*)(Director + DIR_BATTLE_CATS_PTR);
        if (count <= 0 || count > 32 || ptr == 0 || !ModTheMewCore.IsReadablePub(ptr, count * 8))
            return ids;
        for (int i = 0; i < count; i++)
            ids.Add(*(long*)(ptr + i * 8));
        return ids;
    }

    public static int GetActDifficulty(int act)
    {
        int off = act switch
        {
            1 => PROG_ACT1_DIFF,
            2 => PROG_ACT2_DIFF,
            3 => PROG_ACT3_DIFF,
            _ => -1,
        };
        if (off < 0) return -1;
        nint prog = ResolveProgressionPtr();
        if (prog == 0 || !ModTheMewCore.IsReadablePub(prog + off, 4)) return -1;
        return *(int*)(prog + off);
    }

    public static bool SetActDifficulty(int act, int diff)
    {
        int off = act switch
        {
            1 => PROG_ACT1_DIFF,
            2 => PROG_ACT2_DIFF,
            3 => PROG_ACT3_DIFF,
            _ => -1,
        };
        if (off < 0) return false;
        nint prog = ResolveProgressionPtr();
        if (prog == 0 || !ModTheMewCore.IsReadablePub(prog + off, 4)) return false;
        *(int*)(prog + off) = Math.Clamp(diff, 0, 99);
        return true;
    }

    // ── CatDB traversal ──────────────────────────────────────────

    public class LiveCatInfo
    {
        public long CatId;
        public nint CharPtr;
        public string Name = "";
        public int Gender;
        public int Level;
        public string ClassName = "";
        public int Hp;
        public bool IsDead;
        public bool IsRetired;
        public bool IsDonated;
        public bool OnAdventure;
        public int[] BaseStats = new int[7];    // STR,DEX,CON,INT,SPD,CHA,LCK
        public int[] BonusStats = new int[7];
        public int[] InjuryStats = new int[7];
        public string Attack = "", Spell0 = "", Spell1 = "", Spell2 = "", Spell3 = "";
        public string Passive0 = "", Passive1 = "";
        public string Disorder0 = "", Disorder1 = "";
        public string Voice = "";
        public double VoicePitch;
        public ulong Flags;
        public int Lifestage;
        public long BirthDay;
        public double Fertility;
        public double Inbreeding;
        public double Libido;
        public double Sexuality;
        public double Aggression;
    }

    /// <summary>Walk the CatDB red-black tree and read all CatData entries from live memory.</summary>
    public static List<LiveCatInfo> ReadAllCatsLive() => ReadAllCatsLiveInternal(verbose: true);

    private static List<LiveCatInfo> ReadAllCatsLiveInternal(bool verbose)
    {
        var cats = new List<LiveCatInfo>();
        if (!IsDirectorValid) return cats;

        nint catdbPtr = *(nint*)(Director + OFF_CATDB);
        if (!ModTheMewCore.IsReadablePub(catdbPtr, OFF_SENTINEL + 8))
        {
            if (verbose) ModTheMewCore.Log("[LiveState] CatDB pointer invalid");
            return cats;
        }

        nint sentinel = *(nint*)(catdbPtr + OFF_SENTINEL);
        if (!ModTheMewCore.IsReadablePub(sentinel, 32))
        {
            if (verbose) ModTheMewCore.Log("[LiveState] Sentinel node invalid");
            return cats;
        }

        var visited = new HashSet<nint>();
        WalkCatTree(sentinel, cats, visited, 0);
        if (verbose) ModTheMewCore.Log($"[LiveState] Found {cats.Count} cats in CatDB");
        return cats;
    }

    private static void WalkCatTree(nint node, List<LiveCatInfo> cats, HashSet<nint> visited, int depth)
    {
        if (depth > 100) return;
        if (node == 0 || !ModTheMewCore.IsReadablePub(node, 32)) return;
        if (!visited.Add(node)) return;

        nint left = *(nint*)(node + 0);
        nint right = *(nint*)(node + 8);
        long catId = *(long*)(node + NODE_CAT_ID);
        nint catDataPtr = *(nint*)(node + NODE_CHAR_PTR);

        if (catDataPtr != 0 && ModTheMewCore.IsReadablePub(catDataPtr, 0xC58) && catId > 0 && catId < 100000)
        {
            var cat = ReadPersistentCat(catId, catDataPtr);
            if (cat != null && cat.Name.Length > 0)
                cats.Add(cat);
        }

        WalkCatTree(left, cats, visited, depth + 1);
        WalkCatTree(right, cats, visited, depth + 1);
    }

    /// <summary>Read a CatData struct from live memory using verified v1.1.21239 offsets.</summary>
    public static LiveCatInfo? ReadPersistentCat(long catId, nint ptr)
    {
        if (!ModTheMewCore.IsReadablePub(ptr, 0xC58)) return null;

        ulong flags = *(ulong*)(ptr + PCHAR_FLAGS);
        bool campaignDead = *(byte*)(ptr + PCHAR_CAMPAIGN_DEAD) != 0;

        var cat = new LiveCatInfo
        {
            CatId = catId,
            CharPtr = ptr,
            Name = GameData.ReadWString(ptr + PCHAR_NAME),
            Gender = *(int*)(ptr + PCHAR_GENDER),
            Level = *(int*)(ptr + PCHAR_LEVEL),
            ClassName = GameData.ReadGString(ptr + PCHAR_CLASS),
            Hp = *(int*)(ptr + PCHAR_CAMPAIGN_HP),
            IsDead = ((flags & CatDatabase.FLAG_DEAD) != 0) || campaignDead,
            IsRetired = (flags & CatDatabase.FLAG_RETIRED) != 0,
            IsDonated = (flags & CatDatabase.FLAG_DONATED_MASK) != 0,
            OnAdventure = (flags & CatDatabase.FLAG_ON_ADVENTURE) != 0,
            Attack = GameData.ReadGString(ptr + PCHAR_ATTACK),
            Spell0 = GameData.ReadGString(ptr + PCHAR_SPELL0),
            Spell1 = GameData.ReadGString(ptr + PCHAR_SPELL1),
            Spell2 = GameData.ReadGString(ptr + PCHAR_SPELL2),
            Spell3 = GameData.ReadGString(ptr + PCHAR_SPELL3),
            Passive0 = GameData.ReadGString(ptr + PCHAR_PASSIVE0),
            Passive1 = GameData.ReadGString(ptr + PCHAR_PASSIVE1),
            Disorder0 = GameData.ReadGString(ptr + PCHAR_DISORDER0),
            Disorder1 = GameData.ReadGString(ptr + PCHAR_DISORDER1),
            Voice = ModTheMewCore.SafeReadGStringPub(ptr + PCHAR_VOICE),
            VoicePitch = *(double*)(ptr + PCHAR_VOICE_PITCH),
            Flags = flags,
            Lifestage = *(int*)(ptr + PCHAR_LIFESTAGE),
            BirthDay = *(long*)(ptr + PCHAR_BIRTH_DAY),
            Fertility = *(double*)(ptr + PCHAR_FERTILITY),
            Inbreeding = *(double*)(ptr + PCHAR_INBREED),
            Libido = *(double*)(ptr + PCHAR_LIBIDO),
            Sexuality = *(double*)(ptr + PCHAR_SEXUALITY),
            Aggression = *(double*)(ptr + PCHAR_AGGRESSION),
        };

        for (int i = 0; i < 7; i++)
        {
            cat.BaseStats[i] = *(int*)(ptr + PCHAR_BASE_STATS + i * 4);
            cat.BonusStats[i] = *(int*)(ptr + PCHAR_BONUS_STATS + i * 4);
            cat.InjuryStats[i] = *(int*)(ptr + PCHAR_INJURY_STATS + i * 4);
        }

        return cat;
    }

    /// <summary>Decode CatData.flags bitfield (verified against cat.hexpat).</summary>
    public static string GetStateName(ulong flags)
    {
        if ((flags & CatDatabase.FLAG_DEAD) != 0) return "Dead";
        if ((flags & CatDatabase.FLAG_TRASHED) != 0) return "Trashed";
        if ((flags & CatDatabase.FLAG_DONATED_MASK) != 0) return "Donated";
        if ((flags & CatDatabase.FLAG_ON_ADVENTURE) != 0) return "Adventure";
        if ((flags & CatDatabase.FLAG_RETIRED) != 0) return "Retired";
        if ((flags & CatDatabase.FLAG_OWNED) != 0) return "Home";
        return "Stray";
    }

    // ── Safe House-Only Prestige Breeding Stat Upgrades (v0.9.0) ────

    private static readonly string[] StatNames = { "str", "dex", "con", "int", "spd", "cha", "lck" };
    private static bool _sessionSaveBackedUp;
    private static string _lastBackupPath = "";

    public static int ParseStatIndex(string? statNameOrIdx)
    {
        if (string.IsNullOrWhiteSpace(statNameOrIdx)) return -1;
        string s = statNameOrIdx.Trim().ToLowerInvariant();
        for (int i = 0; i < StatNames.Length; i++)
            if (StatNames[i] == s) return i;
        if (int.TryParse(s, out int idx) && idx >= 0 && idx < 7)
            return idx;
        return -1;
    }

    public static bool EnsurePrePrestigeSaveBackup(out string backupPath, out string error)
    {
        backupPath = _lastBackupPath;
        error = "";
        if (_sessionSaveBackedUp && !string.IsNullOrEmpty(_lastBackupPath) && File.Exists(_lastBackupPath))
            return true;

        string? savePath = CatDatabase.FindSavePath();
        if (string.IsNullOrEmpty(savePath) || !File.Exists(savePath))
        {
            error = "Active .sav file not found on disk; refusing live CatData mutation without backup";
            return false;
        }

        try
        {
            string backupDir = Path.Combine(AppContext.BaseDirectory, "mod_storage", "backups");
            Directory.CreateDirectory(backupDir);
            string baseName = Path.GetFileNameWithoutExtension(savePath);
            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            string dest = Path.Combine(backupDir, $"{baseName}_pre_prestige_{stamp}.sav");
            File.Copy(savePath, dest, overwrite: true);
            var fi = new FileInfo(dest);
            if (!fi.Exists || fi.Length == 0)
            {
                error = "Save backup file was empty";
                return false;
            }

            // Retain latest 10 pre-prestige backups
            var allBackups = Directory.GetFiles(backupDir, $"{baseName}_pre_prestige_*.sav");
            Array.Sort(allBackups, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < allBackups.Length - 10; i++)
            {
                try { File.Delete(allBackups[i]); } catch { }
            }

            _sessionSaveBackedUp = true;
            _lastBackupPath = dest;
            backupPath = dest;
            ModTheMewCore.Log($"[Prestige] Created pre-mutation save backup: {dest} ({fi.Length} B)");
            return true;
        }
        catch (Exception ex)
        {
            error = $"Backup failed: {ex.Message}";
            return false;
        }
    }

    /// <summary>
    /// Apply a capped (+1/-1) breeding-inheritable base stat upgrade directly to a living, retired
    /// cat's live `CatData.BaseStats` (`+0x6F0`) strictly while inside `"House"`, after taking an
    /// automatic verified `.sav` backup. Persisted naturally by Mewgenics's own `MewSaveFile::EndSave`.
    /// </summary>
    public static bool ApplyPrestigeStatBoost(
        long catId,
        int statIndex,
        int delta,
        out string detail,
        out string backupPath)
    {
        backupPath = "";
        if (statIndex < 0 || statIndex >= 7)
        {
            detail = "statIndex must be 0..6 (str..lck)";
            return false;
        }
        if (delta != 1 && delta != -1)
        {
            detail = "delta must be +1 or -1";
            return false;
        }
        string activeScene = CoreThread.ActiveScene;
        if (!string.Equals(activeScene, "House", StringComparison.Ordinal))
        {
            detail = $"Prestige breeding upgrades are only allowed inside 'House' (activeScene='{activeScene}')";
            return false;
        }
        if (!IsDirectorValid)
        {
            detail = "MewDirector is not available";
            return false;
        }

        LiveCatInfo? target = null;
        foreach (var c in ReadAllCatsLive())
        {
            if (c.CatId == catId) { target = c; break; }
        }
        if (target == null || !ModTheMewCore.IsReadablePub(target.CharPtr, 0xC58))
        {
            detail = $"Cat #{catId} not found in live CatDB";
            return false;
        }
        if (!target.IsRetired || target.IsDead || target.IsDonated || target.OnAdventure ||
            (target.Flags & CatDatabase.FLAG_TRASHED) != 0)
        {
            detail = $"Cat #{catId} ('{target.Name}') is not an eligible living retired House cat";
            return false;
        }

        int curVal = *(int*)(target.CharPtr + PCHAR_BASE_STATS + statIndex * 4);
        int nextVal = curVal + delta;
        if (nextVal < 1 || nextVal > 20)
        {
            detail = $"Base {StatNames[statIndex]}={curVal} + ({delta}) out of safe range [1..20]";
            return false;
        }

        if (!EnsurePrePrestigeSaveBackup(out backupPath, out string bErr))
        {
            detail = bErr;
            return false;
        }

        *(int*)(target.CharPtr + PCHAR_BASE_STATS + statIndex * 4) = nextVal;
        detail = $"Updated retired cat '{target.Name}' (#{catId}) heritable base {StatNames[statIndex].ToUpperInvariant()} {curVal} -> {nextVal}";
        ModTheMewCore.Log($"[Prestige] {detail}");
        return true;
    }

    /// <summary>
    /// Heal one negative injury stat delta (`CatData.InjuryStats` at `+0x728`) back toward 0 on a
    /// living retired cat strictly inside `"House"`, with automatic pre-mutation `.sav` backup.
    /// </summary>
    public static bool ClearOneInjuryStat(long catId, int statIndex, out string detail, out string backupPath)
    {
        backupPath = "";
        if (statIndex < 0 || statIndex >= 7)
        {
            detail = "statIndex must be 0..6 (str..lck)";
            return false;
        }
        string activeScene = CoreThread.ActiveScene;
        if (!string.Equals(activeScene, "House", StringComparison.Ordinal))
        {
            detail = $"Injury recovery is only allowed inside 'House' (activeScene='{activeScene}')";
            return false;
        }

        LiveCatInfo? target = null;
        foreach (var c in ReadAllCatsLive())
        {
            if (c.CatId == catId) { target = c; break; }
        }
        if (target == null || !ModTheMewCore.IsReadablePub(target.CharPtr, 0xC58))
        {
            detail = $"Cat #{catId} not found in live CatDB";
            return false;
        }
        if (!target.IsRetired || target.IsDead || target.IsDonated || target.OnAdventure)
        {
            detail = $"Cat #{catId} ('{target.Name}') is not an eligible living retired House cat";
            return false;
        }

        int curInj = *(int*)(target.CharPtr + PCHAR_INJURY_STATS + statIndex * 4);
        if (curInj >= 0)
        {
            detail = $"Cat '{target.Name}' has no negative injury penalty on {StatNames[statIndex].ToUpperInvariant()} (injury={curInj})";
            return false;
        }

        if (!EnsurePrePrestigeSaveBackup(out backupPath, out string bErr))
        {
            detail = bErr;
            return false;
        }

        *(int*)(target.CharPtr + PCHAR_INJURY_STATS + statIndex * 4) = 0;
        detail = $"Cleared injury penalty on '{target.Name}' (#{catId}) {StatNames[statIndex].ToUpperInvariant()} ({curInj} -> 0)";
        ModTheMewCore.Log($"[Prestige] {detail}");
        return true;
    }

    // ── Safe Live C++ std::string / std::wstring Mutators ────────

    /// <summary>
    /// Safely assign an MSVC x64 `std::string` in live game memory using the game's own
    /// `std::string::assign(const char*, size_t)` (`GameResolver.StdStringAssign`).
    /// </summary>
    public static bool TryAssignStdString(nint stdStrPtr, string value, out string err)
    {
        err = "";
        nint assignAddr = GameResolver.StdStringAssign;
        if (assignAddr == 0) { err = "StdStringAssign not resolved"; return false; }
        if (stdStrPtr == 0 || !ModTheMewCore.IsReadablePub(stdStrPtr, 32))
        {
            err = "Target std::string address unreadable";
            return false;
        }
        byte[] utf8 = System.Text.Encoding.UTF8.GetBytes(value ?? "");
        if (utf8.Length > 256)
        {
            err = "String exceeds 256-byte limit";
            return false;
        }

        bool ok = false;
        string localErr = "";
        void DoAssign()
        {
            try
            {
                var fn = (delegate* unmanaged[Cdecl]<nint, byte*, nuint, nint>)assignAddr;
                if (utf8.Length == 0)
                {
                    byte zero = 0;
                    fn(stdStrPtr, &zero, 0);
                }
                else
                {
                    fixed (byte* p = utf8)
                        fn(stdStrPtr, p, (nuint)utf8.Length);
                }
                ok = true;
            }
            catch (Exception ex)
            {
                localErr = ex.Message;
            }
        }

        if (!CoreThread.IsLikelyMainThread() && CoreThread.HasMainThreadTick)
        {
            if (!CoreThread.RunOnMainThreadSync(DoAssign, 4000))
            {
                err = "Timed out marshaling StdStringAssign to main thread";
                return false;
            }
        }
        else
        {
            DoAssign();
        }

        if (!ok) err = string.IsNullOrEmpty(localErr) ? "StdStringAssign failed" : localErr;
        return ok;
    }

    /// <summary>
    /// Safely assign an MSVC x64 `std::wstring` in live game memory using the game's own
    /// `std::wstring::assign(const wchar_t*, size_t)` (`GameResolver.StdWStringAssign`).
    /// </summary>
    public static bool TryAssignStdWString(nint stdWStrPtr, string value, out string err)
    {
        err = "";
        nint assignAddr = GameResolver.StdWStringAssign;
        if (assignAddr == 0) { err = "StdWStringAssign not resolved"; return false; }
        if (stdWStrPtr == 0 || !ModTheMewCore.IsReadablePub(stdWStrPtr, 32))
        {
            err = "Target std::wstring address unreadable";
            return false;
        }
        string text = value ?? "";
        if (text.Length > 128)
        {
            err = "Wide string exceeds 128-character limit";
            return false;
        }

        bool ok = false;
        string localErr = "";
        void DoAssign()
        {
            try
            {
                var fn = (delegate* unmanaged[Cdecl]<nint, char*, nuint, nint>)assignAddr;
                if (text.Length == 0)
                {
                    char zero = '\0';
                    fn(stdWStrPtr, &zero, 0);
                }
                else
                {
                    fixed (char* p = text)
                        fn(stdWStrPtr, p, (nuint)text.Length);
                }
                ok = true;
            }
            catch (Exception ex)
            {
                localErr = ex.Message;
            }
        }

        if (!CoreThread.IsLikelyMainThread() && CoreThread.HasMainThreadTick)
        {
            if (!CoreThread.RunOnMainThreadSync(DoAssign, 4000))
            {
                err = "Timed out marshaling StdWStringAssign to main thread";
                return false;
            }
        }
        else
        {
            DoAssign();
        }

        if (!ok) err = string.IsNullOrEmpty(localErr) ? "StdWStringAssign failed" : localErr;
        return ok;
    }

    // ── Live Cat Lookup & Direct CatData Mutators ────────────────

    public static LiveCatInfo? FindCatById(long catId)
    {
        if (catId <= 0 || !IsDirectorValid) return null;
        var all = ReadAllCatsLiveInternal(verbose: false);
        for (int i = 0; i < all.Count; i++)
            if (all[i].CatId == catId) return all[i];
        return null;
    }

    public static LiveCatInfo? FindCatByName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || !IsDirectorValid) return null;
        string needle = name.Trim();
        var all = ReadAllCatsLiveInternal(verbose: false);
        for (int i = 0; i < all.Count; i++)
            if (string.Equals(all[i].Name, needle, StringComparison.OrdinalIgnoreCase))
                return all[i];
        return null;
    }

    private static LiveCatInfo? ResolveMutableCat(long catId, out string err)
    {
        err = "";
        if (!IsDirectorValid)
        {
            err = "MewDirector is not available";
            return null;
        }
        if (catId <= 0)
        {
            err = "catId must be positive";
            return null;
        }
        var cat = FindCatById(catId);
        if (cat == null || cat.CharPtr == 0 || !ModTheMewCore.IsReadablePub(cat.CharPtr, 0xC58))
        {
            err = $"Cat #{catId} not found in live CatDB";
            return null;
        }
        return cat;
    }

    public static bool TryGetCatVoice(long catId, out string name, out string voice, out double pitch, out string err)
    {
        name = "";
        voice = "";
        pitch = 1.0;
        var cat = ResolveMutableCat(catId, out err);
        if (cat == null) return false;
        name = cat.Name;
        voice = cat.Voice;
        pitch = cat.VoicePitch;
        return true;
    }

    public static bool TrySetCatVoice(long catId, string voiceName, double? pitch, out string err)
    {
        var cat = ResolveMutableCat(catId, out err);
        if (cat == null) return false;
        bool hasVoice = !string.IsNullOrWhiteSpace(voiceName);
        if (!hasVoice && !pitch.HasValue)
        {
            err = "voiceName or pitch is required";
            return false;
        }
        if (pitch.HasValue && (double.IsNaN(pitch.Value) || double.IsInfinity(pitch.Value)))
        {
            err = "pitch must be a finite number";
            return false;
        }
        if (hasVoice && !TryAssignStdString(cat.CharPtr + PCHAR_VOICE, voiceName.Trim(), out err))
            return false;
        if (pitch.HasValue)
            *(double*)(cat.CharPtr + PCHAR_VOICE_PITCH) = Math.Clamp(pitch.Value, 0.1, 5.0);
        return true;
    }

    public static bool TrySetCatBaseStat(long catId, string stat, int val, out string err)
    {
        var cat = ResolveMutableCat(catId, out err);
        if (cat == null) return false;
        int idx = ParseStatIndex(stat);
        if (idx < 0)
        {
            err = $"Unknown stat '{stat}' (expected str, dex, con, int, spd, cha, lck or 0..6)";
            return false;
        }
        if (val < 0 || val > 99)
        {
            err = $"Base stat value {val} out of safe range [0..99]";
            return false;
        }
        *(int*)(cat.CharPtr + PCHAR_BASE_STATS + idx * 4) = val;
        return true;
    }

    public static bool TrySetCatBonusStat(long catId, string stat, int val, out string err)
    {
        var cat = ResolveMutableCat(catId, out err);
        if (cat == null) return false;
        int idx = ParseStatIndex(stat);
        if (idx < 0)
        {
            err = $"Unknown stat '{stat}' (expected str, dex, con, int, spd, cha, lck or 0..6)";
            return false;
        }
        if (val < -99 || val > 99)
        {
            err = $"Bonus stat value {val} out of safe range [-99..99]";
            return false;
        }
        *(int*)(cat.CharPtr + PCHAR_BONUS_STATS + idx * 4) = val;
        return true;
    }

    public static bool TrySetCatLevel(long catId, int level, out string err)
    {
        var cat = ResolveMutableCat(catId, out err);
        if (cat == null) return false;
        if (level < 1 || level > 999)
        {
            err = $"Level {level} out of safe range [1..999]";
            return false;
        }
        *(int*)(cat.CharPtr + PCHAR_LEVEL) = level;
        return true;
    }

    public static bool TrySetCatClass(long catId, string className, out string err)
    {
        var cat = ResolveMutableCat(catId, out err);
        if (cat == null) return false;
        if (string.IsNullOrWhiteSpace(className))
        {
            err = "className is required";
            return false;
        }
        return TryAssignStdString(cat.CharPtr + PCHAR_CLASS, className.Trim(), out err);
    }

    public static bool TrySetCatName(long catId, string newName, out string err)
    {
        var cat = ResolveMutableCat(catId, out err);
        if (cat == null) return false;
        if (string.IsNullOrWhiteSpace(newName))
        {
            err = "newName is required";
            return false;
        }
        string trimmed = newName.Trim();
        if (trimmed.Length > 64)
        {
            err = "Cat name exceeds 64-character limit";
            return false;
        }
        return TryAssignStdWString(cat.CharPtr + PCHAR_NAME, trimmed, out err);
    }

    public static bool TrySetCatLifestage(long catId, int stage, out string err)
    {
        var cat = ResolveMutableCat(catId, out err);
        if (cat == null) return false;
        if (stage < 0 || stage > 2)
        {
            err = $"Lifestage {stage} out of range (0=Young, 1=Midage, 2=Old)";
            return false;
        }
        *(int*)(cat.CharPtr + PCHAR_LIFESTAGE) = stage;
        return true;
    }

    public static bool TrySetCatFlags(long catId, bool? retired, bool? noBreed, bool? starving, out string err)
    {
        var cat = ResolveMutableCat(catId, out err);
        if (cat == null) return false;
        ulong flags = *(ulong*)(cat.CharPtr + PCHAR_FLAGS);
        if (retired.HasValue)
            flags = retired.Value ? (flags | CatDatabase.FLAG_RETIRED) : (flags & ~CatDatabase.FLAG_RETIRED);
        if (noBreed.HasValue)
            flags = noBreed.Value ? (flags | FLAG_NO_BREED) : (flags & ~FLAG_NO_BREED);
        if (starving.HasValue)
            flags = starving.Value ? (flags | CatDatabase.FLAG_STARVING) : (flags & ~CatDatabase.FLAG_STARVING);
        *(ulong*)(cat.CharPtr + PCHAR_FLAGS) = flags;
        return true;
    }

    public static bool TrySetCatBreeding(
        long catId,
        double? fertility,
        double? libido,
        double? sexuality,
        double? aggression,
        double? inbreeding,
        bool? noBreed,
        out string err)
    {
        var cat = ResolveMutableCat(catId, out err);
        if (cat == null) return false;

        static bool IsFinite(double? v) => !v.HasValue || (!double.IsNaN(v.Value) && !double.IsInfinity(v.Value));
        if (!IsFinite(fertility) || !IsFinite(libido) || !IsFinite(sexuality) || !IsFinite(aggression) || !IsFinite(inbreeding))
        {
            err = "All breeding numeric fields must be finite";
            return false;
        }

        if (fertility.HasValue) *(double*)(cat.CharPtr + PCHAR_FERTILITY) = fertility.Value;
        if (libido.HasValue) *(double*)(cat.CharPtr + PCHAR_LIBIDO) = libido.Value;
        if (sexuality.HasValue) *(double*)(cat.CharPtr + PCHAR_SEXUALITY) = sexuality.Value;
        if (aggression.HasValue) *(double*)(cat.CharPtr + PCHAR_AGGRESSION) = aggression.Value;
        if (inbreeding.HasValue) *(double*)(cat.CharPtr + PCHAR_INBREED) = Math.Clamp(inbreeding.Value, 0.0, 1.0);
        if (noBreed.HasValue)
        {
            ulong flags = *(ulong*)(cat.CharPtr + PCHAR_FLAGS);
            flags = noBreed.Value ? (flags | FLAG_NO_BREED) : (flags & ~FLAG_NO_BREED);
            *(ulong*)(cat.CharPtr + PCHAR_FLAGS) = flags;
        }
        return true;
    }

    public static bool TrySetCatSpell(long catId, int slot0to3, string abilityName, out string err)
    {
        var cat = ResolveMutableCat(catId, out err);
        if (cat == null) return false;
        int off = slot0to3 switch
        {
            0 => PCHAR_SPELL0,
            1 => PCHAR_SPELL1,
            2 => PCHAR_SPELL2,
            3 => PCHAR_SPELL3,
            _ => -1,
        };
        if (off < 0)
        {
            err = $"Spell slot {slot0to3} out of range [0..3]";
            return false;
        }
        return TryAssignStdString(cat.CharPtr + off, (abilityName ?? "").Trim(), out err);
    }

    public static bool TrySetCatPassive(long catId, int slot0to1, string passiveName, out string err)
    {
        var cat = ResolveMutableCat(catId, out err);
        if (cat == null) return false;
        int off = slot0to1 switch
        {
            0 => PCHAR_PASSIVE0,
            1 => PCHAR_PASSIVE1,
            _ => -1,
        };
        if (off < 0)
        {
            err = $"Passive slot {slot0to1} out of range [0..1]";
            return false;
        }
        return TryAssignStdString(cat.CharPtr + off, (passiveName ?? "").Trim(), out err);
    }
}
