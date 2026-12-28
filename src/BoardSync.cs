using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;

namespace ModTheMew;

/// <summary>
/// Per-combatant synchronized state entry inside a <see cref="BoardSnapshot"/>.
/// <see cref="CharPtr"/> is local-only and is never transmitted over the wire.
/// </summary>
public sealed class UnitSyncState
{
    public nint CharPtr { get; set; }
    public ulong SaveId { get; set; }
    public string Name { get; set; } = "";
    public int Faction { get; set; }
    public int Hp { get; set; }
    public int MaxHp { get; set; }
    public int Shield { get; set; }
    public bool Dead { get; set; }
    public int TileX { get; set; }
    public int TileY { get; set; }
    public int FacingX { get; set; }
    public int FacingY { get; set; }
}

/// <summary>
/// Host-authoritative deterministic combat board &amp; TLS+0x178 simulation RNG snapshot.
/// <see cref="Units"/> is sorted deterministically by `(Faction, SaveId, Name)`.
/// </summary>
public sealed class BoardSnapshot
{
    public int TurnNumber { get; set; }
    public ulong BoardHash { get; set; }
    public ulong RngHash { get; set; }
    public uint[] RngState { get; set; } = new uint[8];
    public List<UnitSyncState> Units { get; set; } = new();
}

/// <summary>
/// Deterministic divergence comparison between a local and a host <see cref="BoardSnapshot"/>.
/// </summary>
public sealed class BoardDiff
{
    public bool InSync { get; set; }
    public bool RngMismatch { get; set; }
    public bool BoardHashMismatch { get; set; }
    public bool UnitCountMismatch { get; set; }
    public int DriftedUnitCount { get; set; }
    public List<string> Diffs { get; set; } = new();
    public string Summary => InSync ? "IN_SYNC" : string.Join("; ", Diffs);
}

/// <summary>
/// Telemetry returned by <see cref="BoardSync.ApplyHostSnapshot"/> after applying
/// host-authoritative RNG and unit state corrections on the game main thread.
/// </summary>
public sealed class CorrectionResult
{
    public bool Applied { get; set; }
    public int UnitsCorrected { get; set; }
    public bool RngRestored { get; set; }
    public ulong HashBefore { get; set; }
    public ulong HashAfter { get; set; }
    public ulong TargetHash { get; set; }
    public ulong RngHashBefore { get; set; }
    public ulong RngHashAfter { get; set; }
    public ulong TargetRngHash { get; set; }
    public bool BoardConverged { get; set; }
    public bool RngConverged { get; set; }
    public bool Converged { get; set; }
    public string Summary { get; set; } = "";
}

/// <summary>
/// Host-authoritative board-state snapshot capture, compact `MTMB` v1 binary/hex wire codec
/// (with IEEE 802.3 CRC32), deterministic divergence detection, main-thread board/RNG correction,
/// and automated live soak drift injection (100% NativeAOT safe, zero reflection).
///
/// `MTMB` v1 wire layout (little-endian):
///   Header (60 bytes):
///     [0..3]     Magic "MTMB" (0x4D, 0x54, 0x4D, 0x42)
///     [4]        Version = 1
///     [5]        Flags = 0
///     [6..7]     uint16 UnitCount (0..128)
///     [8..11]    int32  TurnNumber
///     [12..19]   uint64 BoardHash
///     [20..27]   uint64 RngHash
///     [28..59]   uint32[8] RngState (TLS+0x178 xoshiro256 words)
///   Per-Unit Record (43 + N bytes, repeated UnitCount times):
///     [+0..7]    uint64 SaveId
///     [+8..11]   int32  Faction
///     [+12..15]  int32  Hp
///     [+16..19]  int32  MaxHp
///     [+20..23]  int32  Shield
///     [+24..27]  int32  TileX
///     [+28..31]  int32  TileY
///     [+32..35]  int32  FacingX
///     [+36..39]  int32  FacingY
///     [+40]      uint8  UnitFlags (bit 0 = Dead)
///     [+41..42]  uint16 NameByteLen N (0..128)
///     [+43..43+N) UTF-8 Name
///   Trailer (4 bytes):
///     [end-4..end) uint32 IEEE 802.3 CRC32 over bytes [0..end-4)
/// </summary>
public static unsafe class BoardSync
{
    public const byte WireVersion = 1;
    public const int HeaderBytes = 60;
    public const int UnitFixedBytes = 43;
    public const int CrcBytes = 4;
    public const int MinPacketBytes = HeaderBytes + CrcBytes;
    public const int MaxUnits = 128;
    public const int MaxUnitNameBytes = 128;
    public const int MaxPacketBytes = MinPacketBytes + MaxUnits * (UnitFixedBytes + MaxUnitNameBytes);

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    // ── Snapshot Capture ─────────────────────────────────────────────

    /// <summary>
    /// Capture a deterministic snapshot of all live non-static combatants, the 8x uint32
    /// `TLS+0x178` simulation RNG words, and the packed FNV-1a board/RNG hashes.
    /// </summary>
    public static BoardSnapshot CaptureSnapshot(int turnNumber = 0)
    {
        if (CombatHooks.LastTurnControl != 0)
            CombatHooks.RefreshFromTurnControl(CombatHooks.LastTurnControl, verbose: false);

        uint[] rngWords = SyncEngine.GetRngState();
        ulong rngHash = SyncEngine.ComputeRngHash();
        if (rngHash == 0 && HasAnyNonZeroWord(rngWords))
            rngHash = SyncEngine.ComputeRngHashFromWords(rngWords);

        ulong boardHash = SyncEngine.ComputeBoardHash(out _);
        List<UnitSyncState> units = CaptureLiveUnits();
        units.Sort(CompareUnits);

        return new BoardSnapshot
        {
            TurnNumber = turnNumber,
            BoardHash = boardHash,
            RngHash = rngHash,
            RngState = rngWords,
            Units = units,
        };
    }

    // ── `MTMB` v1 Binary & Hex Wire Codec ────────────────────────────

    public static byte[] EncodeSnapshot(BoardSnapshot snap)
    {
        if (snap == null)
            throw new ArgumentNullException(nameof(snap));

        var srcUnits = snap.Units ?? new List<UnitSyncState>();
        if (srcUnits.Count > MaxUnits)
            throw new ArgumentOutOfRangeException(nameof(snap), $"Snapshot unit count ({srcUnits.Count}) exceeds {MaxUnits}");

        var sorted = new List<UnitSyncState>(srcUnits.Count);
        for (int i = 0; i < srcUnits.Count; i++)
        {
            if (srcUnits[i] != null)
                sorted.Add(srcUnits[i]);
        }
        sorted.Sort(CompareUnits);

        var encodedNames = new byte[sorted.Count][];
        int payloadLen = HeaderBytes;
        for (int i = 0; i < sorted.Count; i++)
        {
            byte[] nb = StrictUtf8.GetBytes(sorted[i].Name ?? "");
            if (nb.Length > MaxUnitNameBytes)
                throw new ArgumentOutOfRangeException(nameof(snap), $"Unit '{sorted[i].Name}' UTF-8 length ({nb.Length}) exceeds {MaxUnitNameBytes}");
            encodedNames[i] = nb;
            payloadLen += UnitFixedBytes + nb.Length;
        }

        byte[] buf = new byte[payloadLen + CrcBytes];
        Span<byte> span = buf;

        span[0] = (byte)'M';
        span[1] = (byte)'T';
        span[2] = (byte)'M';
        span[3] = (byte)'B';
        span[4] = WireVersion;
        span[5] = 0;
        BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(6, 2), (ushort)sorted.Count);
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(8, 4), snap.TurnNumber);
        BinaryPrimitives.WriteUInt64LittleEndian(span.Slice(12, 8), snap.BoardHash);
        BinaryPrimitives.WriteUInt64LittleEndian(span.Slice(20, 8), snap.RngHash);

        uint[]? rng = snap.RngState;
        for (int w = 0; w < 8; w++)
        {
            uint word = (rng != null && w < rng.Length) ? rng[w] : 0u;
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(28 + w * 4, 4), word);
        }

        int cursor = HeaderBytes;
        for (int i = 0; i < sorted.Count; i++)
        {
            UnitSyncState u = sorted[i];
            byte[] nb = encodedNames[i];

            BinaryPrimitives.WriteUInt64LittleEndian(span.Slice(cursor + 0, 8), u.SaveId);
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(cursor + 8, 4), u.Faction);
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(cursor + 12, 4), u.Hp);
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(cursor + 16, 4), u.MaxHp);
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(cursor + 20, 4), u.Shield);
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(cursor + 24, 4), u.TileX);
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(cursor + 28, 4), u.TileY);
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(cursor + 32, 4), u.FacingX);
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(cursor + 36, 4), u.FacingY);
            span[cursor + 40] = (byte)(u.Dead ? 0x01 : 0x00);
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(cursor + 41, 2), (ushort)nb.Length);

            if (nb.Length > 0)
                nb.AsSpan().CopyTo(span.Slice(cursor + UnitFixedBytes, nb.Length));

            cursor += UnitFixedBytes + nb.Length;
        }

        uint crc = ActionCodec.ComputeCrc32(span.Slice(0, cursor));
        BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(cursor, CrcBytes), crc);
        return buf;
    }

    public static string EncodeSnapshotHex(BoardSnapshot snap)
        => Convert.ToHexString(EncodeSnapshot(snap));

    public static bool TryDecodeSnapshot(byte[]? data, out BoardSnapshot? snap)
        => TryDecodeSnapshot(data == null ? ReadOnlySpan<byte>.Empty : data.AsSpan(), out snap, out _);

    public static bool TryDecodeSnapshot(ReadOnlySpan<byte> data, out BoardSnapshot? snap, out string error)
    {
        snap = null;
        if (data.Length < MinPacketBytes)
        {
            error = $"Snapshot truncated ({data.Length} < {MinPacketBytes} bytes)";
            return false;
        }
        if (data.Length > MaxPacketBytes)
        {
            error = $"Snapshot oversized ({data.Length} > {MaxPacketBytes} bytes)";
            return false;
        }
        if (data[0] != (byte)'M' || data[1] != (byte)'T' || data[2] != (byte)'M' || data[3] != (byte)'B')
        {
            error = "Invalid snapshot magic (expected MTMB)";
            return false;
        }
        if (data[4] != WireVersion)
        {
            error = $"Unsupported MTMB wire version {data[4]} (expected {WireVersion})";
            return false;
        }
        if (data[5] != 0)
        {
            error = $"Unsupported MTMB flags 0x{data[5]:X2}";
            return false;
        }

        int crcOffset = data.Length - CrcBytes;
        uint expectedCrc = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(crcOffset, CrcBytes));
        uint actualCrc = ActionCodec.ComputeCrc32(data.Slice(0, crcOffset));
        if (actualCrc != expectedCrc)
        {
            error = $"CRC32 integrity mismatch (got 0x{actualCrc:X8}, expected 0x{expectedCrc:X8})";
            return false;
        }

        ushort unitCount = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(6, 2));
        if (unitCount > MaxUnits)
        {
            error = $"UnitCount {unitCount} exceeds cap {MaxUnits}";
            return false;
        }

        int turnNumber = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(8, 4));
        ulong boardHash = BinaryPrimitives.ReadUInt64LittleEndian(data.Slice(12, 8));
        ulong rngHash = BinaryPrimitives.ReadUInt64LittleEndian(data.Slice(20, 8));

        var rngState = new uint[8];
        for (int w = 0; w < 8; w++)
            rngState[w] = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(28 + w * 4, 4));

        var units = new List<UnitSyncState>(unitCount);
        int cursor = HeaderBytes;

        for (int i = 0; i < unitCount; i++)
        {
            if (cursor + UnitFixedBytes > crcOffset)
            {
                error = $"Truncated unit record #{i} at byte {cursor}";
                return false;
            }

            ulong saveId = BinaryPrimitives.ReadUInt64LittleEndian(data.Slice(cursor + 0, 8));
            int faction = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(cursor + 8, 4));
            int hp = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(cursor + 12, 4));
            int maxHp = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(cursor + 16, 4));
            int shield = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(cursor + 20, 4));
            int tileX = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(cursor + 24, 4));
            int tileY = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(cursor + 28, 4));
            int facingX = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(cursor + 32, 4));
            int facingY = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(cursor + 36, 4));
            byte unitFlags = data[cursor + 40];
            ushort nameLen = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(cursor + 41, 2));

            if ((unitFlags & ~0x01) != 0)
            {
                error = $"Unsupported unit flags 0x{unitFlags:X2} in record #{i}";
                return false;
            }
            if (nameLen > MaxUnitNameBytes)
            {
                error = $"Unit #{i} name length {nameLen} exceeds cap {MaxUnitNameBytes}";
                return false;
            }
            if (cursor + UnitFixedBytes + nameLen > crcOffset)
            {
                error = $"Truncated unit #{i} name payload at byte {cursor}";
                return false;
            }

            string name = "";
            if (nameLen > 0)
            {
                try
                {
                    name = StrictUtf8.GetString(data.Slice(cursor + UnitFixedBytes, nameLen));
                }
                catch
                {
                    error = $"Invalid UTF-8 bytes in unit #{i} name";
                    return false;
                }
            }

            units.Add(new UnitSyncState
            {
                CharPtr = 0, // wire-decoded snapshots never carry raw pointers
                SaveId = saveId,
                Name = name,
                Faction = faction,
                Hp = hp,
                MaxHp = maxHp,
                Shield = shield,
                Dead = (unitFlags & 0x01) != 0,
                TileX = tileX,
                TileY = tileY,
                FacingX = facingX,
                FacingY = facingY,
            });

            cursor += UnitFixedBytes + nameLen;
        }

        if (cursor != crcOffset)
        {
            error = $"Snapshot trailing bytes mismatch (parsed {cursor}, expected {crcOffset})";
            return false;
        }

        units.Sort(CompareUnits);

        snap = new BoardSnapshot
        {
            TurnNumber = turnNumber,
            BoardHash = boardHash,
            RngHash = rngHash,
            RngState = rngState,
            Units = units,
        };
        error = "";
        return true;
    }

    public static bool TryDecodeSnapshotHex(string? hex, out BoardSnapshot? snap)
        => TryDecodeSnapshotHex(hex, out snap, out _);

    public static bool TryDecodeSnapshotHex(string? hex, out BoardSnapshot? snap, out string error)
    {
        snap = null;
        if (string.IsNullOrWhiteSpace(hex))
        {
            error = "Empty hex string";
            return false;
        }

        string trimmed = hex.Trim();
        if (trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed.Substring(2);

        if ((trimmed.Length & 1) != 0 || trimmed.Length < MinPacketBytes * 2 || trimmed.Length > MaxPacketBytes * 2)
        {
            error = $"Invalid hex snapshot length ({trimmed.Length} chars)";
            return false;
        }

        byte[] raw;
        try
        {
            raw = Convert.FromHexString(trimmed);
        }
        catch
        {
            error = "Malformed hexadecimal character in snapshot payload";
            return false;
        }

        return TryDecodeSnapshot(raw, out snap, out error);
    }

    // ── Deterministic Divergence Detector ────────────────────────────

    public static BoardDiff DiffSnapshots(BoardSnapshot local, BoardSnapshot host)
    {
        var diff = new BoardDiff();
        if (local == null || host == null)
        {
            diff.InSync = false;
            diff.BoardHashMismatch = true;
            diff.Diffs.Add(local == null ? "Local snapshot is null" : "Host snapshot is null");
            return diff;
        }

        // 1. RNG comparison (hash + 8x uint32 xoshiro256 words)
        bool rngWordsDiffer = !RngWordsEqual(local.RngState, host.RngState);
        if (local.RngHash != host.RngHash || rngWordsDiffer)
        {
            diff.RngMismatch = true;
            diff.Diffs.Add($"RNG mismatch: local=0x{local.RngHash:X16} host=0x{host.RngHash:X16}");
        }

        // 2. Board hash comparison
        if (local.BoardHash != host.BoardHash)
        {
            diff.BoardHashMismatch = true;
        }

        var localUnits = local.Units ?? new List<UnitSyncState>();
        var hostUnits = host.Units ?? new List<UnitSyncState>();

        // 3. Unit count comparison
        if (localUnits.Count != hostUnits.Count)
        {
            diff.UnitCountMismatch = true;
            diff.Diffs.Add($"UnitCount mismatch: local={localUnits.Count} host={hostUnits.Count}");
        }

        // 4. Deterministic per-unit matching & field-level drift report
        var claimedLocal = new bool[localUnits.Count];
        int driftedCount = 0;

        for (int i = 0; i < hostUnits.Count; i++)
        {
            UnitSyncState hu = hostUnits[i];
            int matchIdx = FindBestLocalUnitMatch(hu, localUnits, claimedLocal);
            if (matchIdx < 0)
            {
                driftedCount++;
                diff.Diffs.Add($"Missing local unit: F{hu.Faction} '{hu.Name}' (id={FormatSaveId(hu.SaveId)}) @ ({hu.TileX},{hu.TileY})");
                continue;
            }

            claimedLocal[matchIdx] = true;
            UnitSyncState lu = localUnits[matchIdx];
            var unitChanges = new List<string>(6);

            if (lu.Hp != hu.Hp)
                unitChanges.Add($"HP {lu.Hp}->{hu.Hp}");
            if (lu.MaxHp != hu.MaxHp)
                unitChanges.Add($"MaxHP {lu.MaxHp}->{hu.MaxHp}");
            if (lu.Shield != hu.Shield)
                unitChanges.Add($"Shield {lu.Shield}->{hu.Shield}");
            if (lu.Dead != hu.Dead)
                unitChanges.Add($"Dead {lu.Dead}->{hu.Dead}");
            if (lu.Faction != hu.Faction)
                unitChanges.Add($"Faction {lu.Faction}->{hu.Faction}");
            if (lu.TileX != hu.TileX || lu.TileY != hu.TileY)
                unitChanges.Add($"Tile ({lu.TileX},{lu.TileY})->({hu.TileX},{hu.TileY})");
            if (lu.FacingX != hu.FacingX || lu.FacingY != hu.FacingY)
                unitChanges.Add($"Facing ({lu.FacingX},{lu.FacingY})->({hu.FacingX},{hu.FacingY})");

            if (unitChanges.Count > 0)
            {
                driftedCount++;
                diff.Diffs.Add($"Unit F{hu.Faction} '{hu.Name}' (id={FormatSaveId(hu.SaveId)}): {string.Join(", ", unitChanges)}");
            }
        }

        for (int j = 0; j < localUnits.Count; j++)
        {
            if (!claimedLocal[j])
            {
                UnitSyncState extra = localUnits[j];
                driftedCount++;
                diff.Diffs.Add($"Extra local unit: F{extra.Faction} '{extra.Name}' (id={FormatSaveId(extra.SaveId)}) @ ({extra.TileX},{extra.TileY})");
            }
        }

        if (diff.BoardHashMismatch && driftedCount == 0 && !diff.UnitCountMismatch)
        {
            diff.Diffs.Add($"BoardHash mismatch: local=0x{local.BoardHash:X16} host=0x{host.BoardHash:X16}");
        }

        diff.DriftedUnitCount = driftedCount;
        diff.InSync = !diff.RngMismatch && !diff.BoardHashMismatch && !diff.UnitCountMismatch && diff.Diffs.Count == 0;
        return diff;
    }

    public static bool TryDiffSnapshotHex(string? hostHex, out BoardDiff? diff, out string error, int turnNumber = 0)
    {
        diff = null;
        if (!TryDecodeSnapshotHex(hostHex, out BoardSnapshot? hostSnap, out error) || hostSnap == null)
            return false;

        BoardSnapshot localSnap = CaptureSnapshot(turnNumber != 0 ? turnNumber : hostSnap.TurnNumber);
        diff = DiffSnapshots(localSnap, hostSnap);
        return true;
    }

    // ── Host-Authoritative Board Correction (`ApplyHostSnapshot`) ────

    public static bool TryApplyHostSnapshotHex(string? hostHex, out CorrectionResult result, out string error)
    {
        if (!TryDecodeSnapshotHex(hostHex, out BoardSnapshot? hostSnap, out error) || hostSnap == null)
        {
            result = new CorrectionResult { Applied = false, Converged = false, Summary = $"Decode failed: {error}" };
            return false;
        }
        result = ApplyHostSnapshot(hostSnap);
        return true;
    }

    /// <summary>
    /// Apply a host-authoritative <see cref="BoardSnapshot"/> onto the local combat state on the game
    /// main thread: restores `TLS+0x178` RNG state, reconciles every matched unit's HP, MaxHP, Shield,
    /// Dead flag, Faction, Tile (`GameResolver.TacticsMove`), and Facing (`GameResolver.CharacterFace`
    /// + immediate `+0x388` write), and verifies post-correction `BoardHash` &amp; `RngHash` convergence.
    /// </summary>
    public static CorrectionResult ApplyHostSnapshot(BoardSnapshot host)
    {
        if (host == null)
        {
            return new CorrectionResult
            {
                Applied = false,
                Converged = false,
                Summary = "Rejected null host BoardSnapshot",
            };
        }

        // Marshal onto the game main thread if invoked from a background thread while the game is ticking
        if (!SyncEngine.IsLikelyMainThread() && VsHooks.HasMainThreadTick)
        {
            CorrectionResult? marshaled = null;
            bool ran = VsHooks.RunOnMainThreadSync(() =>
            {
                marshaled = ApplyHostSnapshotOnMainThread(host);
            });
            if (!ran || marshaled == null)
            {
                return new CorrectionResult
                {
                    Applied = false,
                    TargetHash = host.BoardHash,
                    TargetRngHash = host.RngHash,
                    Converged = false,
                    Summary = "Timed out marshaling ApplyHostSnapshot onto game main thread",
                };
            }
            return marshaled;
        }

        return ApplyHostSnapshotOnMainThread(host);
    }

    private static CorrectionResult ApplyHostSnapshotOnMainThread(BoardSnapshot host)
    {
        if (CombatHooks.LastTurnControl != 0)
            CombatHooks.RefreshFromTurnControl(CombatHooks.LastTurnControl, verbose: false);

        ulong hashBefore = SyncEngine.ComputeBoardHash(out _);
        ulong rngBefore = SyncEngine.ComputeRngHash();
        uint[] localRngBefore = SyncEngine.GetRngState();

        bool rngRestored = false;
        if (host.RngState != null && host.RngState.Length >= 8)
        {
            bool rngDrifted = (rngBefore != host.RngHash) || !RngWordsEqual(localRngBefore, host.RngState);
            if (SyncEngine.SetRngState(host.RngState) && rngDrifted)
                rngRestored = true;
        }

        List<UnitSyncState> liveLocalUnits = CaptureLiveUnits();
        liveLocalUnits.Sort(CompareUnits);

        var hostUnits = host.Units ?? new List<UnitSyncState>();
        var claimedLocal = new bool[liveLocalUnits.Count];
        int unitsCorrected = 0;

        for (int i = 0; i < hostUnits.Count; i++)
        {
            UnitSyncState hu = hostUnits[i];
            int matchIdx = FindBestLocalUnitMatch(hu, liveLocalUnits, claimedLocal);
            if (matchIdx < 0)
                continue;

            claimedLocal[matchIdx] = true;
            UnitSyncState lu = liveLocalUnits[matchIdx];
            nint ch = lu.CharPtr;
            if (ch == 0 || !ModTheMewCore.IsReadablePub(ch, 0xD20))
                continue;

            bool unitChanged = false;

            // 1. MaxHP (+0x4BC), HP (+0x4B0), Shield (+0x4B4), Dead (+0x4C2)
            int curMaxHp = *(int*)(ch + SyncEngine.CHAR_MAX_HP);
            if (curMaxHp != hu.MaxHp && hu.MaxHp > 0)
            {
                *(int*)(ch + SyncEngine.CHAR_MAX_HP) = hu.MaxHp;
                unitChanged = true;
            }

            int curHp = *(int*)(ch + SyncEngine.CHAR_HP);
            if (curHp != hu.Hp)
            {
                *(int*)(ch + SyncEngine.CHAR_HP) = hu.Hp;
                unitChanged = true;
            }

            int curShield = *(int*)(ch + SyncEngine.CHAR_SHIELD);
            if (curShield != hu.Shield)
            {
                *(int*)(ch + SyncEngine.CHAR_SHIELD) = hu.Shield;
                unitChanged = true;
            }

            bool curDead = *(byte*)(ch + SyncEngine.CHAR_DEAD) != 0;
            if (curDead != hu.Dead)
            {
                *(byte*)(ch + SyncEngine.CHAR_DEAD) = (byte)(hu.Dead ? 1 : 0);
                if (!hu.Dead && ModTheMewCore.IsReadablePub(ch + SyncEngine.CHAR_COUNT_AS_DEAD, 1))
                    *(byte*)(ch + SyncEngine.CHAR_COUNT_AS_DEAD) = 0;
                unitChanged = true;
            }

            // 2. Faction (+0x350/+0x354/+0x358)
            int curFaction = SyncEngine.GetFaction(ch);
            if (curFaction != hu.Faction && hu.Faction >= 0)
            {
                if (!CatSpawner.ApplyVsFactionAndKillRequired(ch, hu.Faction, killRequired: true))
                    SyncEngine.SetFaction(ch, hu.Faction);
                unitChanged = true;
            }

            // 3. Board Tile (TacticsObject::Move @ GameResolver.TacticsMove)
            if (SyncEngine.TryGetTile(ch, out int curTx, out int curTy) &&
                (curTx != hu.TileX || curTy != hu.TileY))
            {
                if (InvokeTacticsMoveImmediate(ch, hu.TileX, hu.TileY))
                    unitChanged = true;
            }

            // 4. Facing Orientation (Character::Face + immediate Character+0x388 write)
            if (SyncEngine.TryGetFacing(ch, out int curFx, out int curFy) &&
                (curFx != hu.FacingX || curFy != hu.FacingY))
            {
                if (SyncEngine.SetFacing(ch, hu.FacingX, hu.FacingY, immediate: true))
                    unitChanged = true;
            }

            if (unitChanged)
                unitsCorrected++;
        }

        // Re-assert host TLS+0x178 RNG state after native TacticsMove / CharacterFace calls so
        // no engine movement/visual helper can leave a stray RNG advance behind.
        if (host.RngState != null && host.RngState.Length >= 8)
            SyncEngine.SetRngState(host.RngState);

        ulong hashAfter = SyncEngine.ComputeBoardHash(out _);
        ulong rngAfter = SyncEngine.ComputeRngHash();

        bool boardConverged = hashAfter == host.BoardHash;
        bool rngConverged = host.RngHash == 0 || rngAfter == host.RngHash;
        bool converged = boardConverged && rngConverged;

        string summary =
            $"Applied=True Converged={converged} UnitsCorrected={unitsCorrected} RngRestored={rngRestored} " +
            $"Board=0x{hashBefore:X16}->0x{hashAfter:X16} (target=0x{host.BoardHash:X16}) " +
            $"Rng=0x{rngBefore:X16}->0x{rngAfter:X16} (target=0x{host.RngHash:X16})";

        ModTheMewCore.Log($"[BoardSync] {summary}");

        return new CorrectionResult
        {
            Applied = true,
            UnitsCorrected = unitsCorrected,
            RngRestored = rngRestored,
            HashBefore = hashBefore,
            HashAfter = hashAfter,
            TargetHash = host.BoardHash,
            RngHashBefore = rngBefore,
            RngHashAfter = rngAfter,
            TargetRngHash = host.RngHash,
            BoardConverged = boardConverged,
            RngConverged = rngConverged,
            Converged = converged,
            Summary = summary,
        };
    }

    // ── Intentional Local Drift Injection for Automated Live Soak Tests ──

    public static bool TestInjectLocalDrift(string actorNameOrHex, int hpDelta, int tileDx, bool perturbRng)
    {
        nint ptr = string.IsNullOrWhiteSpace(actorNameOrHex) ? 0 : CombatHooks.ResolveFighterPtr(actorNameOrHex);
        return TestInjectLocalDrift(ptr, hpDelta, tileDx, perturbRng);
    }

    /// <summary>
    /// Intentionally perturb a local combatant's HP, board tile, and/or the `TLS+0x178` simulation RNG
    /// on the game main thread so automated live soak tests can prove `DiffSnapshots` detects the drift
    /// and `ApplyHostSnapshot` reconverges `BoardHash` and `RngHash` back to the host snapshot.
    /// </summary>
    public static bool TestInjectLocalDrift(nint charPtr, int hpDelta, int tileDx, bool perturbRng)
    {
        if (!SyncEngine.IsLikelyMainThread() && VsHooks.HasMainThreadTick)
        {
            bool ok = false;
            bool ran = VsHooks.RunOnMainThreadSync(() =>
            {
                ok = TestInjectLocalDriftOnMainThread(charPtr, hpDelta, tileDx, perturbRng);
            });
            return ran && ok;
        }

        return TestInjectLocalDriftOnMainThread(charPtr, hpDelta, tileDx, perturbRng);
    }

    private static bool TestInjectLocalDriftOnMainThread(nint charPtr, int hpDelta, int tileDx, bool perturbRng)
    {
        if (CombatHooks.LastTurnControl != 0)
            CombatHooks.RefreshFromTurnControl(CombatHooks.LastTurnControl, verbose: false);

        nint target = charPtr;
        if (target == 0)
        {
            foreach (nint ch in CombatHooks.GetOrderedFighterAddresses())
            {
                if (!IsLiveCombatant(ch)) continue;
                if (*(byte*)(ch + SyncEngine.CHAR_DEAD) == 0)
                {
                    target = ch;
                    break;
                }
            }
        }

        bool mutated = false;

        if (target != 0 && ModTheMewCore.IsReadablePub(target, 0xD20))
        {
            if (hpDelta != 0)
            {
                int curHp = *(int*)(target + SyncEngine.CHAR_HP);
                int newHp = Math.Max(1, curHp + hpDelta);
                if (newHp == curHp)
                    newHp = curHp + Math.Max(1, Math.Abs(hpDelta));
                *(int*)(target + SyncEngine.CHAR_HP) = newHp;
                mutated = true;
            }

            if (tileDx != 0 && SyncEngine.TryGetTile(target, out int curTx, out int curTy))
            {
                if (!CatSpawner.TryGetBoardSize(out int bw, out int bh))
                {
                    bw = 11;
                    bh = 11;
                }

                int minX = 1;
                int maxX = Math.Max(1, bw - 2);
                int minY = 1;
                int maxY = Math.Max(1, bh - 2);

                int candX = Math.Clamp(curTx + tileDx, minX, maxX);
                int candY = curTy;
                if (candX == curTx)
                    candX = Math.Clamp(curTx - tileDx, minX, maxX);

                if (IsTileOccupiedByOther(target, candX, candY) || (candX == curTx && candY == curTy))
                {
                    FindNearbyUnoccupiedDriftTile(target, curTx, curTy, minX, maxX, minY, maxY, out candX, out candY);
                }

                if ((candX != curTx || candY != curTy) && InvokeTacticsMoveImmediate(target, candX, candY))
                    mutated = true;
            }
        }

        if (perturbRng && SyncEngine.TryReadRng(out ulong s0, out ulong s1, out ulong s2, out ulong s3))
        {
            s0 ^= 0x9E3779B97F4A7C15UL;
            s1 ^= 0xBF58476D1CE4E5B9UL;
            if (s0 == 0 && s1 == 0 && s2 == 0 && s3 == 0)
                s0 = 1UL;
            if (SyncEngine.TryWriteRng(s0, s1, s2, s3))
                mutated = true;
        }

        return mutated;
    }

    // ── Deterministic Offline & Startup Self-Test ────────────────────

    public static bool SelfTest() => SelfTest(out _);

    public static bool SelfTest(out string detail)
    {
        detail = "";
        try
        {
            uint[] rngA =
            {
                0x11223344u, 0x55667788u, 0x99AABBCCu, 0xDDEEFF00u,
                0xCAFEBABEu, 0x0BADF00Du, 0x13579BDFu, 0x2468ACE0u,
            };
            ulong rngHashA = SyncEngine.ComputeRngHashFromWords(rngA);

            // Deliberately unsorted input to verify canonical (Faction, SaveId, Name) sorting
            var snapA = new BoardSnapshot
            {
                TurnNumber = 12,
                BoardHash = 0xA1B2C3D4E5F60718UL,
                RngHash = rngHashA,
                RngState = rngA,
                Units = new List<UnitSyncState>
                {
                    new UnitSyncState
                    {
                        CharPtr = (nint)0x7FF00020,
                        SaveId = 42,
                        Name = "Tui",
                        Faction = 2,
                        Hp = 19,
                        MaxHp = 24,
                        Shield = 3,
                        Dead = false,
                        TileX = 8,
                        TileY = 4,
                        FacingX = -1,
                        FacingY = 0,
                    },
                    new UnitSyncState
                    {
                        CharPtr = (nint)0x7FF00010,
                        SaveId = 7,
                        Name = "Hopscotch",
                        Faction = 1,
                        Hp = 22,
                        MaxHp = 22,
                        Shield = 0,
                        Dead = false,
                        TileX = 2,
                        TileY = 3,
                        FacingX = 1,
                        FacingY = 0,
                    },
                    new UnitSyncState
                    {
                        CharPtr = (nint)0x7FF00030,
                        SaveId = ulong.MaxValue,
                        Name = "Luscious Lisa",
                        Faction = 2,
                        Hp = 0,
                        MaxHp = 18,
                        Shield = 0,
                        Dead = true,
                        TileX = 8,
                        TileY = 6,
                        FacingX = -1,
                        FacingY = 0,
                    },
                },
            };

            // 1. Binary & hex encode/decode round-trip
            byte[] raw = EncodeSnapshot(snapA);
            string hex = EncodeSnapshotHex(snapA);

            if (!TryDecodeSnapshot(raw, out BoardSnapshot? decBin, out string errBin) || decBin == null)
            {
                detail = $"Binary snapshot decode failed: {errBin}";
                return false;
            }
            if (!TryDecodeSnapshotHex(hex, out BoardSnapshot? decHex, out string errHex) || decHex == null)
            {
                detail = $"Hex snapshot decode failed: {errHex}";
                return false;
            }

            if (decHex.TurnNumber != 12 ||
                decHex.BoardHash != 0xA1B2C3D4E5F60718UL ||
                decHex.RngHash != rngHashA ||
                !RngWordsEqual(decHex.RngState, rngA) ||
                decHex.Units.Count != 3)
            {
                detail = "Snapshot header or RNG state mismatch after decode";
                return false;
            }

            // Verify canonical sort: F1 Hopscotch (7), F2 Tui (42), F2 Luscious Lisa (~0ULL)
            if (decHex.Units[0].Name != "Hopscotch" ||
                decHex.Units[1].Name != "Tui" ||
                decHex.Units[2].Name != "Luscious Lisa" ||
                decHex.Units[0].CharPtr != 0 ||
                decHex.Units[1].Shield != 3 ||
                decHex.Units[1].FacingX != -1 ||
                !decHex.Units[2].Dead ||
                decHex.Units[2].SaveId != ulong.MaxValue)
            {
                detail = "Decoded unit ordering or field fidelity mismatch";
                return false;
            }

            // 2. Identical snapshots must report InSync == true
            BoardDiff sameDiff = DiffSnapshots(decBin, decHex);
            if (!sameDiff.InSync || sameDiff.RngMismatch || sameDiff.BoardHashMismatch || sameDiff.UnitCountMismatch || sameDiff.Diffs.Count != 0)
            {
                detail = $"Identical snapshots reported drift: {sameDiff.Summary}";
                return false;
            }

            // 3. CRC32 & framing rejection checks
            byte[] bitFlip = (byte[])raw.Clone();
            bitFlip[HeaderBytes + 12] ^= 0x01; // flip 1 bit in Unit[0].Hp
            if (TryDecodeSnapshot(bitFlip, out _, out _))
            {
                detail = "Accepted CRC-corrupted MTMB snapshot";
                return false;
            }

            byte[] badMagic = (byte[])raw.Clone();
            badMagic[3] = (byte)'X';
            if (TryDecodeSnapshot(badMagic, out _, out _))
            {
                detail = "Accepted snapshot with invalid magic";
                return false;
            }

            byte[] badVer = (byte[])raw.Clone();
            badVer[4] = 99;
            if (TryDecodeSnapshot(badVer, out _, out _))
            {
                detail = "Accepted snapshot with unsupported version";
                return false;
            }

            if (TryDecodeSnapshot(raw.AsSpan(0, raw.Length - 1), out _, out _))
            {
                detail = "Accepted truncated snapshot";
                return false;
            }

            byte[] trailing = new byte[raw.Length + 1];
            Buffer.BlockCopy(raw, 0, trailing, 0, raw.Length);
            if (TryDecodeSnapshot(trailing, out _, out _))
            {
                detail = "Accepted snapshot with trailing garbage (CRC failure expected)";
                return false;
            }

            if (TryDecodeSnapshotHex("ZZZZ", out _, out _) || TryDecodeSnapshotHex("ABC", out _, out _))
            {
                detail = "Accepted malformed hex snapshot";
                return false;
            }

            // 4. Divergence detection (HP + Tile + Facing + RNG drift)
            TryDecodeSnapshot(raw, out BoardSnapshot? drifted, out _);
            drifted!.BoardHash ^= 0x1UL;
            drifted.RngState[0] ^= 0xFFu;
            drifted.RngHash = SyncEngine.ComputeRngHashFromWords(drifted.RngState);
            drifted.Units[0].Hp -= 5;
            drifted.Units[0].TileX += 2;
            drifted.Units[0].FacingX = -1;

            BoardDiff driftDiff = DiffSnapshots(drifted, decHex);
            if (driftDiff.InSync || !driftDiff.RngMismatch || !driftDiff.BoardHashMismatch || driftDiff.UnitCountMismatch || driftDiff.DriftedUnitCount != 1)
            {
                detail = $"Failed to classify drifted snapshot accurately: {driftDiff.Summary}";
                return false;
            }

            // 5. Unit count mismatch detection
            drifted.Units.RemoveAt(drifted.Units.Count - 1);
            BoardDiff countDiff = DiffSnapshots(drifted, decHex);
            if (countDiff.InSync || !countDiff.UnitCountMismatch)
            {
                detail = "Failed to detect unit count mismatch";
                return false;
            }

            detail = "OK";
            return true;
        }
        catch (Exception ex)
        {
            detail = ex.Message;
            return false;
        }
    }

    // ── Internal Live Capture & Native Movement Helpers ──────────────

    private static List<UnitSyncState> CaptureLiveUnits()
    {
        var ptrs = CombatHooks.GetOrderedFighterAddresses();
        var units = new List<UnitSyncState>(ptrs.Count);

        foreach (nint ch in ptrs)
        {
            if (!IsLiveCombatant(ch))
                continue;

            int hp = *(int*)(ch + SyncEngine.CHAR_HP);
            int maxHp = *(int*)(ch + SyncEngine.CHAR_MAX_HP);
            int shield = *(int*)(ch + SyncEngine.CHAR_SHIELD);
            int faction = *(int*)(ch + SyncEngine.CHAR_FACTION);
            bool dead = *(byte*)(ch + SyncEngine.CHAR_DEAD) != 0;

            SyncEngine.TryGetTile(ch, out int tx, out int ty);
            SyncEngine.TryGetFacing(ch, out int fx, out int fy);

            ulong saveId = ResolveCharacterSaveId(ch);
            string name = ReadSafeCharacterName(ch);

            units.Add(new UnitSyncState
            {
                CharPtr = ch,
                SaveId = saveId,
                Name = name,
                Faction = faction,
                Hp = hp,
                MaxHp = maxHp,
                Shield = shield,
                Dead = dead,
                TileX = tx,
                TileY = ty,
                FacingX = fx,
                FacingY = fy,
            });
        }

        return units;
    }

    private static bool IsLiveCombatant(nint ch)
    {
        if (ch == 0 || !ModTheMewCore.IsReadablePub(ch, 0xD20))
            return false;
        int type = *(int*)(ch + CombatHooks.CHAR_TYPE);
        bool isStatic = *(byte*)(ch + CombatHooks.CHAR_IS_STATIC) != 0;
        return type != 4 && !isStatic;
    }

    private static ulong ResolveCharacterSaveId(nint ch)
    {
        // Session-cloned VS cats stamp CatData+0xC48 = ~0ULL to isolate the player's SQLite save;
        // recover their true drafted SaveId from VsArena.CurrentMatch when active.
        var match = VsArena.CurrentMatch;
        if (match.Active)
        {
            int n1 = Math.Min(match.P1Chars.Count, match.P1SaveIds.Count);
            for (int i = 0; i < n1; i++)
            {
                if (match.P1Chars[i] == ch && match.P1SaveIds[i] != 0)
                    return match.P1SaveIds[i];
            }
            int n2 = Math.Min(match.P2Chars.Count, match.P2SaveIds.Count);
            for (int i = 0; i < n2; i++)
            {
                if (match.P2Chars[i] == ch && match.P2SaveIds[i] != 0)
                    return match.P2SaveIds[i];
            }
        }

        if (ModTheMewCore.IsReadablePub(ch + CombatHooks.CHAR_CAT_DATA, 8))
        {
            nint catData = *(nint*)(ch + CombatHooks.CHAR_CAT_DATA);
            if (catData != 0 && ModTheMewCore.IsReadablePub(catData + LiveGameState.PCHAR_CAT_ID, 8))
                return *(ulong*)(catData + LiveGameState.PCHAR_CAT_ID);
        }

        return 0;
    }

    private static string ReadSafeCharacterName(nint ch)
    {
        string display = SafeReadWString(ch + CombatHooks.CHAR_NAME);
        if (!string.IsNullOrEmpty(display))
            return display;

        string internalName = ModTheMewCore.SafeReadGStringPub(ch + CombatHooks.CHAR_INTERNAL_NAME);
        if (!string.IsNullOrEmpty(internalName))
            return internalName;

        if (ModTheMewCore.IsReadablePub(ch + CombatHooks.CHAR_CAT_DATA, 8))
        {
            nint catData = *(nint*)(ch + CombatHooks.CHAR_CAT_DATA);
            if (catData != 0)
            {
                string catName = SafeReadWString(catData + LiveGameState.PCHAR_NAME);
                if (!string.IsNullOrEmpty(catName))
                    return catName;
            }
        }

        return "";
    }

    private static string SafeReadWString(nint addr)
    {
        if (addr == 0 || !ModTheMewCore.IsReadablePub(addr, 32))
            return "";
        long len = *(long*)(addr + 16);
        long cap = *(long*)(addr + 24);
        if (len <= 0 || len > 128 || cap < len)
            return "";

        char* data;
        if (cap <= 7)
        {
            data = (char*)addr;
        }
        else
        {
            nint heapPtr = *(nint*)addr;
            if (heapPtr == 0 || !ModTheMewCore.IsReadablePub(heapPtr, (int)len * 2))
                return "";
            data = (char*)heapPtr;
        }

        return new string(data, 0, (int)len);
    }

    /// <summary>
    /// Invoke `TacticsObject::Move(TacticsObject*, iVec2D packedTile, bool suppressCallbacks = true, bool syncTransform = true)`
    /// (`GameResolver.TacticsMove`, RVA `0x832160`) under the `Character+0xEC0` ability-lock re-entrancy guard.
    /// </summary>
    private static bool InvokeTacticsMoveImmediate(nint charPtr, int tileX, int tileY)
    {
        nint moveAddr = GameResolver.TacticsMove;
        if (moveAddr == 0 || charPtr == 0 || !ModTheMewCore.IsReadablePub(charPtr + SyncEngine.CHAR_TOBJ, 8))
            return false;

        nint tobj = *(nint*)(charPtr + SyncEngine.CHAR_TOBJ);
        if (tobj == 0 || !ModTheMewCore.IsReadablePub(tobj, 0xA0))
            return false;

        int guard = 0;
        bool hasGuard = ModTheMewCore.IsReadablePub(charPtr + SyncEngine.CHAR_GUARD, 4);
        if (hasGuard)
        {
            guard = *(int*)(charPtr + SyncEngine.CHAR_GUARD);
            *(int*)(charPtr + SyncEngine.CHAR_GUARD) = guard + 1;
        }

        try
        {
            ulong packedTile = ((ulong)(uint)tileY << 32) | (uint)tileX;
            ((delegate* unmanaged[Cdecl]<nint, ulong, byte, byte, void>)moveAddr)(tobj, packedTile, 1, 1);
            return true;
        }
        catch (Exception ex)
        {
            ModTheMewCore.Log($"[BoardSync] TacticsMove(0x{charPtr:X} -> {tileX},{tileY}) warning: {ex.Message}");
            return false;
        }
        finally
        {
            if (hasGuard)
                *(int*)(charPtr + SyncEngine.CHAR_GUARD) = guard;
        }
    }

    private static bool IsTileOccupiedByOther(nint selfPtr, int tx, int ty)
    {
        foreach (nint ch in CombatHooks.GetOrderedFighterAddresses())
        {
            if (ch == 0 || ch == selfPtr || !IsLiveCombatant(ch))
                continue;
            if (*(byte*)(ch + SyncEngine.CHAR_DEAD) != 0)
                continue;
            if (SyncEngine.TryGetTile(ch, out int ox, out int oy) && ox == tx && oy == ty)
                return true;
        }
        return false;
    }

    private static void FindNearbyUnoccupiedDriftTile(
        nint selfPtr,
        int curTx,
        int curTy,
        int minX,
        int maxX,
        int minY,
        int maxY,
        out int outX,
        out int outY)
    {
        ReadOnlySpan<int> dxs = stackalloc int[] { 1, -1, 2, -2, 0, 0, 1, -1 };
        ReadOnlySpan<int> dys = stackalloc int[] { 0, 0, 0, 0, 1, -1, 1, -1 };

        for (int i = 0; i < dxs.Length; i++)
        {
            int cx = Math.Clamp(curTx + dxs[i], minX, maxX);
            int cy = Math.Clamp(curTy + dys[i], minY, maxY);
            if (cx == curTx && cy == curTy)
                continue;
            if (!IsTileOccupiedByOther(selfPtr, cx, cy))
            {
                outX = cx;
                outY = cy;
                return;
            }
        }

        outX = curTx < maxX ? curTx + 1 : Math.Max(minX, curTx - 1);
        outY = curTy;
    }

    private static int FindBestLocalUnitMatch(UnitSyncState hostUnit, List<UnitSyncState> localUnits, bool[] claimed)
    {
        bool hasSpecificSaveId = hostUnit.SaveId != 0 && hostUnit.SaveId != ulong.MaxValue;

        // Pass 1: exact specific SaveId + Faction
        if (hasSpecificSaveId)
        {
            for (int i = 0; i < localUnits.Count; i++)
            {
                if (!claimed[i] && localUnits[i].SaveId == hostUnit.SaveId && localUnits[i].Faction == hostUnit.Faction)
                    return i;
            }
            for (int i = 0; i < localUnits.Count; i++)
            {
                if (!claimed[i] && localUnits[i].SaveId == hostUnit.SaveId)
                    return i;
            }
        }

        // Pass 2: (Faction, Name) ordinal then case-insensitive fallback (for ~0ULL session clones & debug units)
        if (!string.IsNullOrEmpty(hostUnit.Name))
        {
            for (int i = 0; i < localUnits.Count; i++)
            {
                if (!claimed[i] &&
                    localUnits[i].Faction == hostUnit.Faction &&
                    string.Equals(localUnits[i].Name, hostUnit.Name, StringComparison.Ordinal))
                    return i;
            }
            for (int i = 0; i < localUnits.Count; i++)
            {
                if (!claimed[i] &&
                    localUnits[i].Faction == hostUnit.Faction &&
                    string.Equals(localUnits[i].Name, hostUnit.Name, StringComparison.OrdinalIgnoreCase))
                    return i;
            }
        }

        // Pass 3: same-faction unclaimed fallback in deterministic sorted order when SaveId is non-specific
        if (!hasSpecificSaveId)
        {
            for (int i = 0; i < localUnits.Count; i++)
            {
                if (!claimed[i] && localUnits[i].Faction == hostUnit.Faction)
                    return i;
            }
        }

        return -1;
    }

    private static int CompareUnits(UnitSyncState a, UnitSyncState b)
    {
        int c = a.Faction.CompareTo(b.Faction);
        if (c != 0) return c;
        c = a.SaveId.CompareTo(b.SaveId);
        if (c != 0) return c;
        c = string.CompareOrdinal(a.Name ?? "", b.Name ?? "");
        if (c != 0) return c;
        c = a.TileX.CompareTo(b.TileX);
        if (c != 0) return c;
        return a.TileY.CompareTo(b.TileY);
    }

    private static bool RngWordsEqual(uint[]? a, uint[]? b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a == null || b == null || a.Length < 8 || b.Length < 8) return false;
        for (int i = 0; i < 8; i++)
        {
            if (a[i] != b[i]) return false;
        }
        return true;
    }

    private static bool HasAnyNonZeroWord(uint[] words)
    {
        for (int i = 0; i < words.Length; i++)
        {
            if (words[i] != 0) return true;
        }
        return false;
    }

    private static string FormatSaveId(ulong saveId)
        => saveId == ulong.MaxValue ? "~0ULL" : saveId.ToString();
}
