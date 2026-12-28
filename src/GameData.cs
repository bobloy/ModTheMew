using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace ModTheMew;

/// <summary>
/// Read game data structures from live memory.
/// Struct offsets derived from the MewgenicsModSdk XML documentation.
/// These are struct-relative offsets (stable across game updates).
/// </summary>
public static unsafe class GameData
{
    // ── glaiel::wstring layout (UTF-16, 32 bytes) ────────────────────
    // +0:  inline buffer (16 bytes) OR char* heap pointer
    // +16: uint64 length (character count)
    // +24: uint64 capacity (if > 7, data is on heap)

    public static string ReadWString(nint addr)
    {
        if (addr == 0) return "";
        long len = *(long*)(addr + 16);
        long cap = *(long*)(addr + 24);
        if (len <= 0 || len > 1024) return "";

        char* data;
        if (cap <= 7) // SSO inline
            data = (char*)addr;
        else // heap allocated
            data = *(char**)addr;

        return new string(data, 0, (int)len);
    }

    // ── glaiel::string layout (ASCII, 32 bytes) ──────────────────────
    // +0:  inline buffer (16 bytes) OR char* heap pointer
    // +16: uint64 length
    // +24: uint64 capacity (if > 15, data is on heap)

    public static string ReadGString(nint addr)
    {
        if (addr == 0) return "";
        long len = *(long*)(addr + 16);
        long cap = *(long*)(addr + 24);
        if (len <= 0 || len > 1024) return "";

        byte* data;
        if (cap <= 15)
            data = (byte*)addr;
        else
            data = *(byte**)addr;

        return Encoding.ASCII.GetString(data, (int)len);
    }

    // ── Cat Database traversal ───────────────────────────────────────
    // The CatDB is a linked list / tree map accessible from MewDirector.
    // We need to discover the correct offsets by probing.

    /// <summary>
    /// Probe the MewDirector structure to find cat data.
    /// Scans for recognizable patterns (cat names, stat values).
    /// </summary>
    public static void ProbeCatData(nint directorPtr)
    {
        if (directorPtr == 0) return;
        ModTheMewCore.Log("[GameData] Probing MewDirector for cat database...");
        ModTheMewCore.Log($"[GameData] Director at 0x{directorPtr:X}");

        // From SDK XML: OFF_CATDB is an offset from world_ptr to CatDatabase pointer.
        // The SDK had MewDirector+1408 as current_day (int64).
        // Let's verify by reading around that offset.

        // First: scan for current_day. It should be a small positive number
        // (number of in-game days since start, probably 0-1000).
        ModTheMewCore.Log("[GameData] Scanning for current_day (expected small positive int64)...");
        for (int offset = 1400; offset <= 1500; offset += 8)
        {
            long val = *(long*)(directorPtr + offset);
            if (val >= 0 && val < 10000)
            {
                ModTheMewCore.Log($"[GameData]   Director+{offset}: {val} (possible current_day)");
            }
        }

        // Scan for pointers that could be the CatDatabase
        // CatDB pointer should be a valid heap pointer (non-null, aligned)
        ModTheMewCore.Log("[GameData] Scanning for CatDB pointer candidates...");
        for (int offset = 0; offset <= 2000; offset += 8)
        {
            nint val = *(nint*)(directorPtr + offset);
            // Valid heap pointer: non-null, aligned, in reasonable range
            if ((long)val > 0x10000L && ((long)val & 0x7L) == 0 && (long)val < 0x7FFFFFFFFFFFL)
            {
                // Try to read the first few fields of what might be a CatDB
                // A CatDB would have a count field and a pointer to cat entries
                // Peek at the candidate
                try
                {
                    int possibleCount = *(int*)(val + 0);
                    int possibleCount2 = *(int*)(val + 4);
                    nint possiblePtr = *(nint*)(val + 8);

                    // If count is 1-100 and ptr looks valid, log it
                    if (possibleCount >= 1 && possibleCount <= 200 &&
                        (long)possiblePtr > 0x10000L && (long)possiblePtr < 0x7FFFFFFFFFFFL)
                    {
                        ModTheMewCore.Log($"[GameData]   Director+{offset}: ptr 0x{val:X} " +
                            $"(+0: {possibleCount}, +4: {possibleCount2}, +8: 0x{possiblePtr:X})");
                    }
                }
                catch { }
            }
        }

        // Also try to find cat names by scanning memory near the director
        // The petList is at world_ptr+1468 (count) and +1472 (ptr) per SDK
        ModTheMewCore.Log("[GameData] Checking petList offsets (1468/1472)...");
        try
        {
            int petCount = *(int*)(directorPtr + 1468);
            nint petPtr = *(nint*)(directorPtr + 1472);
            ModTheMewCore.Log($"[GameData]   Director+1468 (petList count): {petCount}");
            ModTheMewCore.Log($"[GameData]   Director+1472 (petList ptr):   0x{petPtr:X}");

            if (petCount > 0 && petCount < 200 && petPtr != 0)
            {
                ModTheMewCore.Log($"[GameData]   Found {petCount} pets! Reading entries...");

                // petList is likely an array of pointers to Character structs
                // or an array of CatIds
                for (int i = 0; i < Math.Min(petCount, 5); i++)
                {
                    // Try as array of 8-byte entries (pointers or IDs)
                    long entry = *(long*)(petPtr + i * 8);
                    ModTheMewCore.Log($"[GameData]     pet[{i}] = 0x{entry:X} ({entry})");

                    // If it looks like a pointer, try reading cat name at +24
                    if (entry > 0x10000 && entry < (long)0x7FFFFFFFFFFF)
                    {
                        string name = ReadWString((nint)entry + 24);
                        if (name.Length > 0)
                            ModTheMewCore.Log($"[GameData]     -> name: \"{name}\"");
                    }
                }
            }
        }
        catch (Exception ex)
        {
            ModTheMewCore.Log($"[GameData]   petList probe failed: {ex.Message}");
        }
    }
}
