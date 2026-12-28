using System;
using System.Buffers.Binary;
using System.Text;

namespace ModTheMew;

/// <summary>
/// Portable, zero-pointer combat TurnAction representation for ModTheMew multiplayer
/// (Retired-Cat VS / Tournament &amp; Co-op).
/// Never transmits raw heap pointers (`Ability*` or `Character*`) across peers.
/// </summary>
public sealed class PortableTurnAction
{
    public int ActionKind { get; set; }
    public int SlotKind { get; set; }
    public int SlotIndex { get; set; } = -1;
    public string AbilityGonName { get; set; } = "";
    public int ActorIndex { get; set; } = -1;
    public ulong ActorSaveId { get; set; }
    public int TileX { get; set; }
    public int TileY { get; set; }
    public int Orient { get; set; }
    public int FacingX { get; set; }
    public int FacingY { get; set; }
    public ulong RngHashBefore { get; set; }
    public ulong BoardHashBefore { get; set; }
}

/// <summary>
/// Deterministic binary &amp; hex wire codec (`MTMA` v1 + IEEE 802.3 CRC32) plus safe live
/// ability-slot extraction/resolution helpers for `PortableTurnAction`.
///
/// Wire layout (little-endian, 72 + N bytes total):
///   [0..3]     Magic "MTMA" (0x4D, 0x54, 0x4D, 0x41)
///   [4]        Version = 1
///   [5]        Flags = 0
///   [6..7]     uint16 AbilityGonName UTF-8 byte length N (0..256)
///   [8..11]    int32  ActionKind
///   [12..15]   int32  SlotKind
///   [16..19]   int32  SlotIndex
///   [20..23]   int32  ActorIndex
///   [24..31]   uint64 ActorSaveId
///   [32..35]   int32  TileX
///   [36..39]   int32  TileY
///   [40..43]   int32  Orient
///   [44..47]   int32  FacingX
///   [48..51]   int32  FacingY
///   [52..59]   uint64 RngHashBefore
///   [60..67]   uint64 BoardHashBefore
///   [68..68+N) UTF-8  AbilityGonName
///   [68+N..72+N) uint32 CRC32 over bytes [0..68+N)
/// </summary>
public static unsafe class ActionCodec
{
    public const byte WireVersion = 1;
    public const int FixedHeaderBytes = 68;
    public const int CrcBytes = 4;
    public const int MinPacketBytes = FixedHeaderBytes + CrcBytes;
    public const int MaxAbilityNameBytes = 256;
    public const int MaxPacketBytes = MinPacketBytes + MaxAbilityNameBytes;

    // Portable SlotKind values (aligned with docs/lua_types/mew.lua MewPortableAction)
    public const int SLOT_NONE    = -1;
    public const int SLOT_MOVE    = 0;
    public const int SLOT_ATTACK  = 1;
    public const int SLOT_SPELL   = 2;
    public const int SLOT_ITEM    = 3;
    public const int SLOT_ENDTURN = 4;
    public const int SLOT_BONUS   = 5;

    // Verified v1.1.21239 Character & Ability offsets for pointer-free slot resolution
    private const int CHAR_CAT_DATA      = 0x88;
    private const int CHAR_MOVE_ABIL     = 0xD0;
    private const int CHAR_ATTACK_ABIL   = 0xD8;
    private const int CHAR_BONUS_ABIL    = 0xE0;
    private const int CHAR_SPELLS_COUNT  = 0xEC;
    private const int CHAR_SPELLS_DATA   = 0xF0;
    private const int CHAR_EQUIP_FIRST   = 0x408;
    private const int CHAR_EQUIP_LAST    = 0x410;
    private const int EQUIP_BIND_STRIDE  = 0x50;
    private const int EQUIP_BIND_ABILITY = 0x28;
    private const int ABILITY_GON_DATA   = 0x28;
    private const int GON_OBJECT_NAME    = 0x88;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly uint[] Crc32Table = BuildCrc32Table();

    // ── 2D Orientation Packing Helper ────────────────────────────────

    public static int PackOrient(int orientX, int orientY)
    {
        short sx = (short)Math.Clamp(orientX, short.MinValue, short.MaxValue);
        short sy = (short)Math.Clamp(orientY, short.MinValue, short.MaxValue);
        return ((ushort)sy << 16) | (ushort)sx;
    }

    public static void UnpackOrient(int packedOrient, out int orientX, out int orientY)
    {
        orientX = (short)(packedOrient & 0xFFFF);
        orientY = (short)((packedOrient >> 16) & 0xFFFF);
    }

    // ── Binary & Hex Serialization ───────────────────────────────────

    public static byte[] Encode(PortableTurnAction action)
    {
        if (action == null)
            throw new ArgumentNullException(nameof(action));

        string gonName = action.AbilityGonName ?? "";
        byte[] nameBytes = StrictUtf8.GetBytes(gonName);
        if (nameBytes.Length > MaxAbilityNameBytes)
            throw new ArgumentOutOfRangeException(nameof(action), $"AbilityGonName UTF-8 length ({nameBytes.Length}) exceeds {MaxAbilityNameBytes} bytes");

        byte[] buf = new byte[MinPacketBytes + nameBytes.Length];
        Span<byte> span = buf;

        span[0] = (byte)'M';
        span[1] = (byte)'T';
        span[2] = (byte)'M';
        span[3] = (byte)'A';
        span[4] = WireVersion;
        span[5] = 0;
        BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(6, 2), (ushort)nameBytes.Length);

        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(8, 4), action.ActionKind);
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(12, 4), action.SlotKind);
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(16, 4), action.SlotIndex);
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(20, 4), action.ActorIndex);
        BinaryPrimitives.WriteUInt64LittleEndian(span.Slice(24, 8), action.ActorSaveId);
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(32, 4), action.TileX);
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(36, 4), action.TileY);
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(40, 4), action.Orient);
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(44, 4), action.FacingX);
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(48, 4), action.FacingY);
        BinaryPrimitives.WriteUInt64LittleEndian(span.Slice(52, 8), action.RngHashBefore);
        BinaryPrimitives.WriteUInt64LittleEndian(span.Slice(60, 8), action.BoardHashBefore);

        if (nameBytes.Length > 0)
            nameBytes.AsSpan().CopyTo(span.Slice(FixedHeaderBytes, nameBytes.Length));

        int crcOffset = FixedHeaderBytes + nameBytes.Length;
        uint crc = ComputeCrc32(span.Slice(0, crcOffset));
        BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(crcOffset, CrcBytes), crc);

        return buf;
    }

    public static string EncodeHex(PortableTurnAction action)
        => Convert.ToHexString(Encode(action));

    public static bool TryDecode(byte[]? packet, out PortableTurnAction? action)
        => TryDecode(packet == null ? ReadOnlySpan<byte>.Empty : packet.AsSpan(), out action, out _);

    public static bool TryDecode(ReadOnlySpan<byte> packet, out PortableTurnAction? action, out string error)
    {
        action = null;
        if (packet.Length < MinPacketBytes)
        {
            error = $"Packet truncated ({packet.Length} < {MinPacketBytes} bytes)";
            return false;
        }
        if (packet.Length > MaxPacketBytes)
        {
            error = $"Packet oversized ({packet.Length} > {MaxPacketBytes} bytes)";
            return false;
        }
        if (packet[0] != (byte)'M' || packet[1] != (byte)'T' || packet[2] != (byte)'M' || packet[3] != (byte)'A')
        {
            error = "Invalid packet magic (expected MTMA)";
            return false;
        }
        if (packet[4] != WireVersion)
        {
            error = $"Unsupported MTMA wire version {packet[4]} (expected {WireVersion})";
            return false;
        }
        if (packet[5] != 0)
        {
            error = $"Unsupported MTMA flags 0x{packet[5]:X2}";
            return false;
        }

        ushort nameLen = BinaryPrimitives.ReadUInt16LittleEndian(packet.Slice(6, 2));
        if (nameLen > MaxAbilityNameBytes)
        {
            error = $"AbilityGonName length {nameLen} exceeds cap {MaxAbilityNameBytes}";
            return false;
        }

        int expectedTotal = MinPacketBytes + nameLen;
        if (packet.Length != expectedTotal)
        {
            error = $"Packet length mismatch (got {packet.Length}, expected {expectedTotal})";
            return false;
        }

        int crcOffset = FixedHeaderBytes + nameLen;
        uint expectedCrc = BinaryPrimitives.ReadUInt32LittleEndian(packet.Slice(crcOffset, CrcBytes));
        uint actualCrc = ComputeCrc32(packet.Slice(0, crcOffset));
        if (actualCrc != expectedCrc)
        {
            error = $"CRC32 integrity mismatch (got 0x{actualCrc:X8}, expected 0x{expectedCrc:X8})";
            return false;
        }

        string gonName = "";
        if (nameLen > 0)
        {
            try
            {
                gonName = StrictUtf8.GetString(packet.Slice(FixedHeaderBytes, nameLen));
            }
            catch
            {
                error = "Invalid UTF-8 bytes in AbilityGonName";
                return false;
            }
        }

        action = new PortableTurnAction
        {
            ActionKind = BinaryPrimitives.ReadInt32LittleEndian(packet.Slice(8, 4)),
            SlotKind = BinaryPrimitives.ReadInt32LittleEndian(packet.Slice(12, 4)),
            SlotIndex = BinaryPrimitives.ReadInt32LittleEndian(packet.Slice(16, 4)),
            ActorIndex = BinaryPrimitives.ReadInt32LittleEndian(packet.Slice(20, 4)),
            ActorSaveId = BinaryPrimitives.ReadUInt64LittleEndian(packet.Slice(24, 8)),
            TileX = BinaryPrimitives.ReadInt32LittleEndian(packet.Slice(32, 4)),
            TileY = BinaryPrimitives.ReadInt32LittleEndian(packet.Slice(36, 4)),
            Orient = BinaryPrimitives.ReadInt32LittleEndian(packet.Slice(40, 4)),
            FacingX = BinaryPrimitives.ReadInt32LittleEndian(packet.Slice(44, 4)),
            FacingY = BinaryPrimitives.ReadInt32LittleEndian(packet.Slice(48, 4)),
            RngHashBefore = BinaryPrimitives.ReadUInt64LittleEndian(packet.Slice(52, 8)),
            BoardHashBefore = BinaryPrimitives.ReadUInt64LittleEndian(packet.Slice(60, 8)),
            AbilityGonName = gonName,
        };
        error = "";
        return true;
    }

    public static bool TryDecodeHex(string? hex, out PortableTurnAction? action)
        => TryDecodeHex(hex, out action, out _);

    public static bool TryDecodeHex(string? hex, out PortableTurnAction? action, out string error)
    {
        action = null;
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
            error = $"Invalid hex payload length ({trimmed.Length} chars)";
            return false;
        }

        byte[] raw;
        try
        {
            raw = Convert.FromHexString(trimmed);
        }
        catch
        {
            error = "Malformed hexadecimal character in payload";
            return false;
        }

        return TryDecode(raw, out action, out error);
    }

    // ── Live Character / Ability Slot Helpers (Zero Wire Pointers) ───

    public static string ReadAbilityGonName(nint abilityPtr)
    {
        if (abilityPtr == 0 || !ModTheMewCore.IsReadablePub(abilityPtr + ABILITY_GON_DATA, 8))
            return "";
        nint gonPtr = *(nint*)(abilityPtr + ABILITY_GON_DATA);
        if (gonPtr == 0 || !ModTheMewCore.IsReadablePub(gonPtr + GON_OBJECT_NAME, 32))
            return "";
        return ModTheMewCore.SafeReadGStringPub(gonPtr + GON_OBJECT_NAME);
    }

    /// <summary>Map a local `Ability*` on `charPtr` into portable `(slotKind, slotIndex, abilityGonName)`.</summary>
    public static bool TryDescribeLiveAbility(
        nint charPtr,
        nint abilityPtr,
        int actionKind,
        out int slotKind,
        out int slotIndex,
        out string abilityGonName)
    {
        slotIndex = -1;
        abilityGonName = ReadAbilityGonName(abilityPtr);

        if (actionKind == 3 || actionKind == 4)
        {
            slotKind = SLOT_ENDTURN;
            return true;
        }

        slotKind = SLOT_NONE;
        if (charPtr == 0 || abilityPtr == 0 || !ModTheMewCore.IsReadablePub(charPtr, 0x420))
            return !string.IsNullOrEmpty(abilityGonName);

        if (*(nint*)(charPtr + CHAR_MOVE_ABIL) == abilityPtr)
        {
            slotKind = SLOT_MOVE;
            slotIndex = 0;
            return true;
        }
        if (*(nint*)(charPtr + CHAR_ATTACK_ABIL) == abilityPtr)
        {
            slotKind = SLOT_ATTACK;
            slotIndex = 0;
            return true;
        }
        if (*(nint*)(charPtr + CHAR_BONUS_ABIL) == abilityPtr)
        {
            slotKind = SLOT_BONUS;
            slotIndex = 0;
            return true;
        }

        // Active spells vector at Character+0xE8 (count @ +0xEC, Ability** @ +0xF0)
        int spellCount = *(int*)(charPtr + CHAR_SPELLS_COUNT);
        nint spellData = *(nint*)(charPtr + CHAR_SPELLS_DATA);
        if (spellCount > 0 && spellCount <= 32 && spellData != 0 && ModTheMewCore.IsReadablePub(spellData, spellCount * 8))
        {
            for (int i = 0; i < spellCount; i++)
            {
                if (*(nint*)(spellData + i * 8) == abilityPtr)
                {
                    slotKind = SLOT_SPELL;
                    slotIndex = i;
                    return true;
                }
            }
        }

        // Equipment ability bindings std::vector at Character+0x408 (stride 0x50, Ability* @ +0x28)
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
                    nint entry = eqFirst + i * EQUIP_BIND_STRIDE;
                    if (*(nint*)(entry + EQUIP_BIND_ABILITY) == abilityPtr)
                    {
                        slotKind = SLOT_ITEM;
                        slotIndex = i;
                        return true;
                    }
                }
            }
        }

        return !string.IsNullOrEmpty(abilityGonName);
    }

    /// <summary>Resolve a decoded `PortableTurnAction` back to the receiver's local `Ability*` on `charPtr`.</summary>
    public static bool TryResolveLiveAbility(nint charPtr, PortableTurnAction action, out nint abilityPtr)
    {
        abilityPtr = 0;
        if (action == null) return false;
        if (action.SlotKind == SLOT_ENDTURN || action.ActionKind == 3 || action.ActionKind == 4)
            return true;
        if (charPtr == 0 || !ModTheMewCore.IsReadablePub(charPtr, 0x420))
            return false;

        switch (action.SlotKind)
        {
            case SLOT_MOVE:
                abilityPtr = *(nint*)(charPtr + CHAR_MOVE_ABIL);
                if (abilityPtr != 0) return true;
                break;
            case SLOT_ATTACK:
                abilityPtr = *(nint*)(charPtr + CHAR_ATTACK_ABIL);
                if (abilityPtr != 0) return true;
                break;
            case SLOT_BONUS:
                abilityPtr = *(nint*)(charPtr + CHAR_BONUS_ABIL);
                if (abilityPtr != 0) return true;
                break;
            case SLOT_SPELL:
            {
                int count = *(int*)(charPtr + CHAR_SPELLS_COUNT);
                nint data = *(nint*)(charPtr + CHAR_SPELLS_DATA);
                if (action.SlotIndex >= 0 && action.SlotIndex < count && count <= 32 &&
                    data != 0 && ModTheMewCore.IsReadablePub(data, count * 8))
                {
                    nint cand = *(nint*)(data + action.SlotIndex * 8);
                    if (cand != 0 && (string.IsNullOrEmpty(action.AbilityGonName) ||
                        string.Equals(ReadAbilityGonName(cand), action.AbilityGonName, StringComparison.Ordinal)))
                    {
                        abilityPtr = cand;
                        return true;
                    }
                }
                break;
            }
            case SLOT_ITEM:
            {
                nint eqFirst = *(nint*)(charPtr + CHAR_EQUIP_FIRST);
                nint eqLast = *(nint*)(charPtr + CHAR_EQUIP_LAST);
                if (eqFirst != 0 && eqLast > eqFirst)
                {
                    long byteLen = (long)(eqLast - eqFirst);
                    int eqCount = (int)(byteLen / EQUIP_BIND_STRIDE);
                    if (action.SlotIndex >= 0 && action.SlotIndex < eqCount && eqCount <= 16 &&
                        ModTheMewCore.IsReadablePub(eqFirst, (int)byteLen))
                    {
                        nint cand = *(nint*)(eqFirst + action.SlotIndex * EQUIP_BIND_STRIDE + EQUIP_BIND_ABILITY);
                        if (cand != 0 && (string.IsNullOrEmpty(action.AbilityGonName) ||
                            string.Equals(ReadAbilityGonName(cand), action.AbilityGonName, StringComparison.Ordinal)))
                        {
                            abilityPtr = cand;
                            return true;
                        }
                    }
                }
                break;
            }
        }

        // Fallback: match by AbilityGonName across move / attack / bonus / spells / items
        if (!string.IsNullOrEmpty(action.AbilityGonName))
        {
            nint[] fixedSlots =
            {
                *(nint*)(charPtr + CHAR_MOVE_ABIL),
                *(nint*)(charPtr + CHAR_ATTACK_ABIL),
                *(nint*)(charPtr + CHAR_BONUS_ABIL),
            };
            foreach (nint cand in fixedSlots)
            {
                if (cand != 0 && string.Equals(ReadAbilityGonName(cand), action.AbilityGonName, StringComparison.Ordinal))
                {
                    abilityPtr = cand;
                    return true;
                }
            }

            int count = *(int*)(charPtr + CHAR_SPELLS_COUNT);
            nint data = *(nint*)(charPtr + CHAR_SPELLS_DATA);
            if (count > 0 && count <= 32 && data != 0 && ModTheMewCore.IsReadablePub(data, count * 8))
            {
                for (int i = 0; i < count; i++)
                {
                    nint cand = *(nint*)(data + i * 8);
                    if (cand != 0 && string.Equals(ReadAbilityGonName(cand), action.AbilityGonName, StringComparison.Ordinal))
                    {
                        abilityPtr = cand;
                        return true;
                    }
                }
            }
        }

        return false;
    }

    public static PortableTurnAction BuildFromLiveAction(
        nint charPtr,
        int actionKind,
        nint abilityPtr,
        int tileX,
        int tileY,
        int orientX,
        int orientY,
        int facingX,
        int facingY)
    {
        TryDescribeLiveAbility(charPtr, abilityPtr, actionKind, out int slotKind, out int slotIndex, out string gonName);

        int actorIdx = -1;
        var ordered = CombatHooks.GetOrderedFighterAddresses();
        for (int i = 0; i < ordered.Count; i++)
        {
            if (ordered[i] == charPtr) { actorIdx = i; break; }
        }

        ulong saveId = 0;
        if (charPtr != 0 && ModTheMewCore.IsReadablePub(charPtr + CHAR_CAT_DATA, 8))
        {
            nint catData = *(nint*)(charPtr + CHAR_CAT_DATA);
            if (catData != 0 && ModTheMewCore.IsReadablePub(catData + LiveGameState.PCHAR_CAT_ID, 8))
                saveId = *(ulong*)(catData + LiveGameState.PCHAR_CAT_ID);
        }

        return new PortableTurnAction
        {
            ActionKind = actionKind,
            SlotKind = slotKind,
            SlotIndex = slotIndex,
            AbilityGonName = gonName,
            ActorIndex = actorIdx,
            ActorSaveId = saveId,
            TileX = tileX,
            TileY = tileY,
            Orient = PackOrient(orientX, orientY),
            FacingX = facingX,
            FacingY = facingY,
            RngHashBefore = SyncEngine.ComputeRngHash(),
            BoardHashBefore = SyncEngine.ComputeBoardHash(out _),
        };
    }

    // ── Checksums (IEEE 802.3 CRC32 & FNV-1a 64) ─────────────────────

    public static uint ComputeCrc32(ReadOnlySpan<byte> data)
    {
        uint crc = 0xFFFFFFFFu;
        for (int i = 0; i < data.Length; i++)
            crc = (crc >> 8) ^ Crc32Table[(crc ^ data[i]) & 0xFF];
        return ~crc;
    }

    public static ulong ComputeFnv1a64(ReadOnlySpan<byte> data)
    {
        ulong h = 0xCBF29CE484222325UL;
        for (int i = 0; i < data.Length; i++)
        {
            h ^= data[i];
            h *= 0x100000001B3UL;
        }
        return h;
    }

    private static uint[] BuildCrc32Table()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i;
            for (int bit = 0; bit < 8; bit++)
                c = (c & 1) != 0 ? (0xEDB88320u ^ (c >> 1)) : (c >> 1);
            table[i] = c;
        }
        return table;
    }

    // ── Deterministic Self-Test ──────────────────────────────────────

    public static bool SelfTest() => SelfTest(out _);

    public static bool SelfTest(out string detail)
    {
        detail = "";
        try
        {
            var sample = new PortableTurnAction
            {
                ActionKind = 2,
                SlotKind = SLOT_SPELL,
                SlotIndex = 2,
                AbilityGonName = "HairballBarrage",
                ActorIndex = 3,
                ActorSaveId = ulong.MaxValue,
                TileX = 7,
                TileY = 4,
                Orient = PackOrient(-1, 1),
                FacingX = -1,
                FacingY = 0,
                RngHashBefore = 0x1122334455667788UL,
                BoardHashBefore = 0xAABBCCDDEEFF0011UL,
            };

            // 1. Binary & hex round-trip fidelity
            byte[] bin = Encode(sample);
            string hex = EncodeHex(sample);
            if (!TryDecode(bin, out var decBin, out string err1) || decBin == null)
            {
                detail = $"Valid binary decode failed: {err1}";
                return false;
            }
            if (!TryDecodeHex(hex, out var decHex, out string err2) || decHex == null)
            {
                detail = $"Valid hex decode failed: {err2}";
                return false;
            }

            UnpackOrient(decHex.Orient, out int ox, out int oy);
            if (decHex.ActionKind != 2 ||
                decHex.SlotKind != SLOT_SPELL ||
                decHex.SlotIndex != 2 ||
                decHex.AbilityGonName != "HairballBarrage" ||
                decHex.ActorIndex != 3 ||
                decHex.ActorSaveId != ulong.MaxValue ||
                decHex.TileX != 7 ||
                decHex.TileY != 4 ||
                ox != -1 || oy != 1 ||
                decHex.FacingX != -1 || decHex.FacingY != 0 ||
                decHex.RngHashBefore != 0x1122334455667788UL ||
                decHex.BoardHashBefore != 0xAABBCCDDEEFF0011UL)
            {
                detail = "Decoded field mismatch";
                return false;
            }

            // 2. Empty ability name (EndTurn) round-trip
            var endTurn = new PortableTurnAction { ActionKind = 3, SlotKind = SLOT_ENDTURN, FacingX = 0, FacingY = 1 };
            if (!TryDecode(Encode(endTurn), out var decEnd, out string errEnd) || decEnd == null || decEnd.AbilityGonName != "")
            {
                detail = $"EndTurn round-trip failed: {errEnd}";
                return false;
            }

            // 3. Invalid payload rejection: truncated, trailing byte, bad magic, bad version, bit-flip
            if (TryDecode(bin.AsSpan(0, bin.Length - 1), out _, out _))
            {
                detail = "Accepted truncated packet";
                return false;
            }

            byte[] trailing = new byte[bin.Length + 1];
            Buffer.BlockCopy(bin, 0, trailing, 0, bin.Length);
            if (TryDecode(trailing, out _, out _))
            {
                detail = "Accepted packet with trailing byte";
                return false;
            }

            byte[] badMagic = (byte[])bin.Clone();
            badMagic[3] = (byte)'X';
            if (TryDecode(badMagic, out _, out _))
            {
                detail = "Accepted packet with bad magic";
                return false;
            }

            byte[] badVer = (byte[])bin.Clone();
            badVer[4] = 99;
            if (TryDecode(badVer, out _, out _))
            {
                detail = "Accepted packet with unsupported version";
                return false;
            }

            byte[] corrupted = (byte[])bin.Clone();
            corrupted[32] ^= 0x01; // flip 1 bit in TileX
            if (TryDecode(corrupted, out _, out _))
            {
                detail = "Accepted CRC-corrupted packet";
                return false;
            }

            if (TryDecodeHex("ZZZZ", out _, out _) || TryDecodeHex("ABC", out _, out _))
            {
                detail = "Accepted malformed hex payload";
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
}
