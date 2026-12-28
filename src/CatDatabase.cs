using System;
using System.IO;
using System.Collections.Generic;
using System.Text;
using System.Runtime.InteropServices;

namespace ModTheMew;

/// <summary>
/// Reads cat data from Mewgenics SQLite save files (.sav) using raw P/Invoke.
/// Decompresses the LZ4 block payload in `cats.data` (u32 uncompressed_size + LZ4 block)
/// and parses the glaiel::SerializeCatData v19 binary layout (cross-checked against
/// p0lymeric/mewgenics_analysis cat.hexpat and tools/inspect_save.py).
/// </summary>
public static class CatDatabase
{
    // ── SQLite3 P/Invoke ──────────────────────────────────────────────
    private const string SQLITE_DLL = "e_sqlite3";

    [DllImport(SQLITE_DLL)] private static extern int sqlite3_open_v2(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string filename, out nint db, int flags, nint vfs);
    [DllImport(SQLITE_DLL)] private static extern int sqlite3_close(nint db);
    [DllImport(SQLITE_DLL)] private static extern int sqlite3_prepare_v2(
        nint db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, int nByte, out nint stmt, out nint tail);
    [DllImport(SQLITE_DLL)] private static extern int sqlite3_step(nint stmt);
    [DllImport(SQLITE_DLL)] private static extern int sqlite3_finalize(nint stmt);
    [DllImport(SQLITE_DLL)] private static extern nint sqlite3_column_text(nint stmt, int col);
    [DllImport(SQLITE_DLL)] private static extern nint sqlite3_column_blob(nint stmt, int col);
    [DllImport(SQLITE_DLL)] private static extern int sqlite3_column_bytes(nint stmt, int col);
    [DllImport(SQLITE_DLL)] private static extern int sqlite3_column_type(nint stmt, int col);
    [DllImport(SQLITE_DLL)] private static extern nint sqlite3_errmsg(nint db);

    private const int SQLITE_OK = 0;
    private const int SQLITE_ROW = 100;
    private const int SQLITE_OPEN_READONLY = 1;

    // ── CatData StatusFlags bitmasks (verified against cat.hexpat) ────
    public const ulong FLAG_OWNED            = 1UL << 0;
    public const ulong FLAG_RETIRED          = 1UL << 1;
    public const ulong FLAG_STARVING         = 1UL << 2;
    public const ulong FLAG_TRASHED          = 1UL << 4;
    public const ulong FLAG_DEAD             = 1UL << 5;
    public const ulong FLAG_DIED_OLD_AGE     = 1UL << 10;
    public const ulong FLAG_DONATED_BEANIES  = 1UL << 11;
    public const ulong FLAG_DONATED_BUTCH    = 1UL << 12;
    public const ulong FLAG_DONATED_TINK     = 1UL << 13;
    public const ulong FLAG_DONATED_TRACY    = 1UL << 14;
    public const ulong FLAG_DONATED_ORGAN    = 1UL << 15;
    public const ulong FLAG_DONATED_FRANK    = 1UL << 16;
    public const ulong FLAG_DONATED_JACK     = 1UL << 17;
    public const ulong FLAG_DIED_BATTLE      = 1UL << 18;
    public const ulong FLAG_ON_ADVENTURE     = 1UL << 19;
    public const ulong FLAG_DONATED_MASK     =
        FLAG_DONATED_BEANIES | FLAG_DONATED_BUTCH | FLAG_DONATED_TINK |
        FLAG_DONATED_TRACY | FLAG_DONATED_ORGAN | FLAG_DONATED_FRANK | FLAG_DONATED_JACK;

    // ── Cat Data ──────────────────────────────────────────────────────

    public class CatInfo
    {
        public int Id;
        public uint Version;
        public string Name = "";
        public string Nameplate = "";
        public int Sex; // 0=Male, 1=Female, 2=Neutral
        public ulong Flags;
        public string Collar = "";
        public int Level;
        public int Lifestage; // 0=Young, 1=Midage, 2=Old
        public long Birthday;
        public long DeathdayHouse;
        public double Coi;
        public string Voice = "";
        public int CampaignHp;
        public bool CampaignDead;
        public int[] BaseStats = new int[7];    // STR,DEX,CON,INT,SPD,CHA,LCK
        public int[] LevelStats = new int[7];
        public int[] InjuryStats = new int[7];
        public int[] TotalStats = new int[7];
        public List<string> BasicAbilities = new();
        public List<string> Spells = new();
        public List<string> InheritedSpells = new();
        public List<string> Passives = new();
        public List<string> Mutations = new();
        public Dictionary<string, string> Equipment = new();
        public int BlobSize;
        public int UncompressedSize;
        public int TrailingBytes;

        // Backward-compatible accessors
        public string Sprite => Sex switch { 0 => "Male", 1 => "Female", 2 => "Neutral", _ => $"Sex{Sex}" };
        public string ColorScheme => Collar;
        public List<string> Abilities
        {
            get
            {
                var all = new List<string>(BasicAbilities.Count + Spells.Count);
                all.AddRange(BasicAbilities);
                all.AddRange(Spells);
                return all;
            }
        }

        public bool IsOwned => (Flags & FLAG_OWNED) != 0;
        public bool IsRetired => (Flags & FLAG_RETIRED) != 0;
        public bool IsDead => (Flags & FLAG_DEAD) != 0 || CampaignDead;
        public bool IsTrashed => (Flags & FLAG_TRASHED) != 0;
        public bool IsDonated => (Flags & FLAG_DONATED_MASK) != 0;
        public bool OnAdventure => (Flags & FLAG_ON_ADVENTURE) != 0;
        public bool IsVsEligible => IsRetired && !IsDead && !IsDonated && !IsTrashed;
    }

    private static string? _savePath;

    public static string? FindSavePath()
    {
        if (_savePath != null && File.Exists(_savePath)) return _savePath;

        string appdata = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string mewDir = Path.Combine(appdata, "Glaiel Games", "Mewgenics");
        if (!Directory.Exists(mewDir)) return null;

        string[] candidates = { "steamcampaign01.sav", "campaign01.sav", "test00.sav" };
        foreach (var dir in Directory.GetDirectories(mewDir))
        {
            string savesDir = Path.Combine(dir, "saves");
            if (!Directory.Exists(savesDir)) continue;
            foreach (var name in candidates)
            {
                string savePath = Path.Combine(savesDir, name);
                if (File.Exists(savePath))
                {
                    _savePath = savePath;
                    return savePath;
                }
            }
        }
        return null;
    }

    public static List<CatInfo> ReadCats()
    {
        var cats = new List<CatInfo>();
        string? path = FindSavePath();
        if (path == null) return cats;

        nint db = 0;
        try
        {
            int rc = sqlite3_open_v2(path, out db, SQLITE_OPEN_READONLY, 0);
            if (rc != SQLITE_OK)
            {
                ModTheMewCore.Log($"[CatDB] sqlite3_open failed: {rc}");
                return cats;
            }

            cats = QueryCats(db);
        }
        catch (Exception ex)
        {
            ModTheMewCore.Log($"[CatDB] Error: {ex.Message}");
        }
        finally
        {
            if (db != 0) sqlite3_close(db);
        }

        return cats;
    }

    /// <summary>Return living, retired, non-donated, non-trashed cats eligible for VS mode.</summary>
    public static List<CatInfo> ReadRetiredCats()
    {
        var result = new List<CatInfo>();
        foreach (var c in ReadCats())
            if (c.IsVsEligible) result.Add(c);
        return result;
    }

    /// <summary>
    /// Read and LZ4-decompress the raw glaiel::SerializeCatData binary blob for a specific cat ID
    /// directly from the local SQLite save (read-only). Used by CatSpawner for session cloning.
    /// </summary>
    public static byte[]? ReadCatRawBlob(int catId, out string catName)
    {
        catName = "";
        string? path = FindSavePath();
        if (path == null) return null;

        nint db = 0;
        try
        {
            if (sqlite3_open_v2(path, out db, SQLITE_OPEN_READONLY, 0) != SQLITE_OK) return null;
            string sql = $"SELECT data FROM cats WHERE CAST(key AS INTEGER) = {catId} LIMIT 1";
            if (sqlite3_prepare_v2(db, sql, -1, out nint stmt, out _) != SQLITE_OK) return null;

            try
            {
                if (sqlite3_step(stmt) != SQLITE_ROW) return null;
                int blobLen = sqlite3_column_bytes(stmt, 0);
                nint blobPtr = sqlite3_column_blob(stmt, 0);
                if (blobLen < 8 || blobPtr == 0) return null;

                byte[] compressed = new byte[blobLen];
                Marshal.Copy(blobPtr, compressed, 0, blobLen);

                int uncompressedSize = BitConverter.ToInt32(compressed, 0);
                byte[] raw = DecompressLz4Block(compressed, 4, uncompressedSize);
                try { catName = ParseCatBlob(catId, compressed).Name; } catch { }
                return raw;
            }
            finally
            {
                sqlite3_finalize(stmt);
            }
        }
        catch (Exception ex)
        {
            ModTheMewCore.Log($"[CatDB] ReadCatRawBlob({catId}) error: {ex.Message}");
            return null;
        }
        finally
        {
            if (db != 0) sqlite3_close(db);
        }
    }

    private static List<CatInfo> QueryCats(nint db)
    {
        var cats = new List<CatInfo>();

        int rc = sqlite3_prepare_v2(db, "SELECT key, data FROM cats ORDER BY CAST(key AS INTEGER)", -1, out nint stmt, out _);
        if (rc != SQLITE_OK)
        {
            var err = Marshal.PtrToStringUTF8(sqlite3_errmsg(db));
            ModTheMewCore.Log($"[CatDB] prepare failed: {err}");
            return cats;
        }

        while (sqlite3_step(stmt) == SQLITE_ROW)
        {
            string idStr = Marshal.PtrToStringUTF8(sqlite3_column_text(stmt, 0)) ?? "0";
            if (!int.TryParse(idStr, out int id)) continue;

            int blobLen = sqlite3_column_bytes(stmt, 1);
            nint blobPtr = sqlite3_column_blob(stmt, 1);

            if (blobLen > 0 && blobPtr != 0)
            {
                byte[] blob = new byte[blobLen];
                Marshal.Copy(blobPtr, blob, 0, blobLen);

                try
                {
                    var cat = ParseCatBlob(id, blob);
                    cats.Add(cat);
                }
                catch (Exception ex)
                {
                    ModTheMewCore.Log($"[CatDB] Cat {id} parse error: {ex.Message}");
                }
            }
        }

        sqlite3_finalize(stmt);
        return cats;
    }

    public static Dictionary<string, string> ReadProperties()
    {
        var props = new Dictionary<string, string>();
        string? path = FindSavePath();
        if (path == null) return props;

        nint db = 0;
        try
        {
            if (sqlite3_open_v2(path, out db, SQLITE_OPEN_READONLY, 0) != SQLITE_OK) return props;

            int rc = sqlite3_prepare_v2(db, "SELECT key, data FROM properties", -1, out nint stmt, out _);
            if (rc != SQLITE_OK) return props;

            while (sqlite3_step(stmt) == SQLITE_ROW)
            {
                string key = Marshal.PtrToStringUTF8(sqlite3_column_text(stmt, 0)) ?? "";
                int colType = sqlite3_column_type(stmt, 1);
                string val = colType == 5 ? "" : (Marshal.PtrToStringUTF8(sqlite3_column_text(stmt, 1)) ?? "");
                props[key] = val;
            }
            sqlite3_finalize(stmt);
        }
        catch (Exception ex)
        {
            ModTheMewCore.Log($"[CatDB] Props error: {ex.Message}");
        }
        finally
        {
            if (db != 0) sqlite3_close(db);
        }
        return props;
    }

    // ── LZ4 block decompressor + CatData v19 binary parser ───────────

    private static byte[] DecompressLz4Block(byte[] src, int srcOffset, int expectedSize)
    {
        if (expectedSize < 0 || expectedSize > 4 * 1024 * 1024)
            throw new InvalidDataException($"Implausible LZ4 output size: {expectedSize}");

        byte[] dst = new byte[expectedSize];
        int i = srcOffset;
        int n = src.Length;
        int o = 0;

        while (i < n)
        {
            byte token = src[i++];
            int litLen = token >> 4;
            if (litLen == 15)
            {
                while (i < n)
                {
                    byte b = src[i++];
                    litLen += b;
                    if (b != 255) break;
                }
            }
            if (i + litLen > n || o + litLen > expectedSize)
                throw new InvalidDataException("LZ4 literal overflow");
            Buffer.BlockCopy(src, i, dst, o, litLen);
            i += litLen;
            o += litLen;
            if (i >= n) break;

            if (i + 2 > n) throw new InvalidDataException("LZ4 truncated match offset");
            int offset = src[i] | (src[i + 1] << 8);
            i += 2;
            if (offset == 0 || offset > o)
                throw new InvalidDataException($"LZ4 invalid offset {offset}");

            int matchLen = (token & 0x0F) + 4;
            if ((token & 0x0F) == 15)
            {
                while (i < n)
                {
                    byte b = src[i++];
                    matchLen += b;
                    if (b != 255) break;
                }
            }
            if (o + matchLen > expectedSize)
                throw new InvalidDataException("LZ4 match overflow");

            int matchStart = o - offset;
            for (int j = 0; j < matchLen; j++)
                dst[o++] = dst[matchStart + j];
        }

        if (o != expectedSize)
            throw new InvalidDataException($"LZ4 size mismatch: expected {expectedSize}, got {o}");
        return dst;
    }

    private struct BlobReader
    {
        private readonly byte[] _buf;
        public int Pos;
        public int Remaining => _buf.Length - Pos;

        public BlobReader(byte[] buf) { _buf = buf; Pos = 0; }

        public byte ReadU8() => _buf[Pos++];
        public int ReadI32() { int v = BitConverter.ToInt32(_buf, Pos); Pos += 4; return v; }
        public uint ReadU32() { uint v = BitConverter.ToUInt32(_buf, Pos); Pos += 4; return v; }
        public long ReadI64() { long v = BitConverter.ToInt64(_buf, Pos); Pos += 8; return v; }
        public ulong ReadU64() { ulong v = BitConverter.ToUInt64(_buf, Pos); Pos += 8; return v; }
        public double ReadF64() { double v = BitConverter.ToDouble(_buf, Pos); Pos += 8; return v; }
        public void Skip(int n) { Pos += n; }

        public string ReadAscii()
        {
            ulong len = ReadU64();
            if (len > 4096) throw new InvalidDataException($"String length {len}");
            string s = Encoding.UTF8.GetString(_buf, Pos, (int)len);
            Pos += (int)len;
            return s;
        }

        public string ReadUtf16()
        {
            ulong len = ReadU64();
            if (len > 4096) throw new InvalidDataException($"WString length {len}");
            int bytes = (int)len * 2;
            string s = Encoding.Unicode.GetString(_buf, Pos, bytes);
            Pos += bytes;
            return s;
        }
    }

    public static CatInfo ParseCatBlob(int id, byte[] blob)
    {
        if (blob.Length < 8)
            throw new InvalidDataException($"Blob too small ({blob.Length}B)");

        int uncompSize = BitConverter.ToInt32(blob, 0);
        byte[] raw = DecompressLz4Block(blob, 4, uncompSize);
        return ParseRawCatBlob(id, raw, blob.Length);
    }

    /// <summary>
    /// Parse an already-decompressed v19 `glaiel::SerializeCatData` binary blob
    /// (used both by SQLite save reading and pre-spawn multiplayer custom-class validation).
    /// </summary>
    public static CatInfo ParseRawCatBlob(int id, byte[] raw, int compressedBlobSize = 0)
    {
        if (raw == null || raw.Length < 16)
            throw new InvalidDataException($"Raw cat blob too small ({raw?.Length ?? 0}B)");

        var r = new BlobReader(raw);

        var cat = new CatInfo
        {
            Id = id,
            BlobSize = compressedBlobSize > 0 ? compressedBlobSize : raw.Length,
            UncompressedSize = raw.Length,
        };

        cat.Version = r.ReadU32();
        _ = r.ReadU64(); // entropy
        cat.Name = r.ReadUtf16();
        cat.Nameplate = r.ReadAscii();
        cat.Sex = (int)r.ReadU32();
        _ = r.ReadU32(); // sex_dup
        cat.Flags = r.ReadU64();
        _ = r.ReadAscii(); // unknown_2
        _ = r.ReadU32();   // unknown_3
        r.Skip(8 * 8);     // libido, sexuality, lover_id, lover_aff, aggression, hater_id, hater_aff, fertility

        // BodyParts: 3*s32 + 14*(5*s32) + 2*s32 + voice + pitch
        r.Skip(3 * 4 + 14 * 20 + 2 * 4);
        cat.Voice = r.ReadAscii();
        _ = r.ReadF64(); // pitch

        for (int i = 0; i < 7; i++) cat.BaseStats[i] = r.ReadI32();
        for (int i = 0; i < 7; i++) cat.LevelStats[i] = r.ReadI32();
        for (int i = 0; i < 7; i++) cat.InjuryStats[i] = r.ReadI32();
        for (int i = 0; i < 7; i++)
            cat.TotalStats[i] = cat.BaseStats[i] + cat.LevelStats[i] + cat.InjuryStats[i];
        _ = r.ReadAscii(); // last_injury_debuffed_stat

        // CampaignStats
        cat.CampaignHp = r.ReadI32();
        cat.CampaignDead = r.ReadU8() != 0;
        r.Skip(1 + 4); // unknown_0, unknown_1
        uint modCount = r.ReadU32();
        for (uint i = 0; i < modCount; i++)
        {
            _ = r.ReadAscii();
            _ = r.ReadU32();
        }

        for (int i = 0; i < 2; i++)
        {
            string a = r.ReadAscii();
            if (!string.IsNullOrEmpty(a) && a != "None") cat.BasicAbilities.Add(a);
        }
        for (int i = 0; i < 4; i++)
        {
            string a = r.ReadAscii();
            if (!string.IsNullOrEmpty(a) && a != "None") cat.Spells.Add(a);
        }
        for (int i = 0; i < 4; i++)
        {
            string a = r.ReadAscii();
            if (!string.IsNullOrEmpty(a) && a != "None") cat.InheritedSpells.Add(a);
        }

        for (int i = 0; i < 2; i++)
        {
            string p = r.ReadAscii();
            int lvl = r.ReadI32();
            if (!string.IsNullOrEmpty(p) && p != "None")
                cat.Passives.Add(lvl > 1 ? $"{p}+" : p);
        }
        for (int i = 0; i < 2; i++)
        {
            string m = r.ReadAscii();
            int lvl = r.ReadI32();
            if (!string.IsNullOrEmpty(m) && m != "None")
                cat.Mutations.Add(lvl > 1 ? $"{m}+" : m);
        }

        string[] slots = { "head", "face", "neck", "weapon", "trinket" };
        foreach (string slot in slots)
        {
            _ = r.ReadU32(); // eq version
            bool hasEq = r.ReadU8() != 0;
            if (hasEq)
            {
                string eqName = r.ReadAscii();
                _ = r.ReadAscii(); // aux_string
                r.Skip(4 * 4 + 2); // uses_left, unk2, unk3, unk4, unk5, times_taken
                cat.Equipment[slot] = eqName;
            }
        }

        cat.Collar = r.ReadAscii();
        cat.Level = r.ReadI32();
        cat.Coi = r.ReadF64();
        cat.Birthday = r.ReadI64();
        cat.DeathdayHouse = r.ReadI64();

        ulong bossCount = r.ReadU64();
        r.Skip((int)bossCount);
        cat.Lifestage = (int)r.ReadU32();
        _ = r.ReadU64(); // cleared_zones
        r.Skip(3 + 16 * 4); // completed_act/chapter/difficulty + 16 injury counts
        cat.TrailingBytes = r.Remaining;
        return cat;
    }
}
