using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace ModTheMew;

/// <summary>
/// Memory pattern scanner for finding functions and data in the game binary.
/// Scans PE sections (.text, .rdata) for byte patterns and string references,
/// with an automatic verified on-disk PE `.text` fallback when another mod
/// (e.g. Custom Status Framework, RoomCatList, Terminatrix) hooks a function
/// prologue before ModTheMew finishes startup resolution.
/// </summary>
public static unsafe class Scanner
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetModuleFileNameW(nint hModule, char* lpFilename, uint nSize);

    private static readonly object _diskTextLock = new();
    private static bool _diskTextAttempted;
    private static nint _diskTextModuleBase;
    private static byte[]? _diskTextBytes;
    private static int _diskTextVirtualAddr;

    /// <summary>
    /// Lazily read the pristine on-disk `.text` section of `moduleBase` (verifying
    /// COFF TimeDateStamp &amp; SizeOfImage against the live in-memory PE header) so
    /// AOB signatures still resolve cleanly even if another DLL mod already overwrote
    /// the first 14 bytes of a function in live RAM with a hook trampoline.
    /// </summary>
    private static bool TryGetCleanDiskText(nint moduleBase, out byte[] diskText, out int textVirtualAddr)
    {
        lock (_diskTextLock)
        {
            if (_diskTextAttempted && _diskTextModuleBase == moduleBase)
            {
                diskText = _diskTextBytes!;
                textVirtualAddr = _diskTextVirtualAddr;
                return _diskTextBytes != null;
            }

            _diskTextAttempted = true;
            _diskTextModuleBase = moduleBase;
            _diskTextBytes = null;
            _diskTextVirtualAddr = 0;

            try
            {
                char* pathBuf = stackalloc char[1024];
                uint len = GetModuleFileNameW(moduleBase, pathBuf, 1024);
                if (len == 0 || len >= 1024)
                {
                    diskText = Array.Empty<byte>();
                    textVirtualAddr = 0;
                    return false;
                }

                string exePath = new string(pathBuf, 0, (int)len);
                if (!File.Exists(exePath))
                {
                    diskText = Array.Empty<byte>();
                    textVirtualAddr = 0;
                    return false;
                }

                // Read live PE timestamp & SizeOfImage for exact binary identity verification
                byte* memBase = (byte*)moduleBase;
                int memPeOff = *(int*)(memBase + 0x3C);
                uint memStamp = *(uint*)(memBase + memPeOff + 8);
                uint memImgSize = *(uint*)(memBase + memPeOff + 24 + 56);

                using var fs = new FileStream(exePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var br = new BinaryReader(fs);

                if (fs.Length < 0x200)
                {
                    diskText = Array.Empty<byte>();
                    textVirtualAddr = 0;
                    return false;
                }

                fs.Seek(0x3C, SeekOrigin.Begin);
                int diskPeOff = br.ReadInt32();
                if (diskPeOff <= 0 || diskPeOff + 0x100 > fs.Length)
                {
                    diskText = Array.Empty<byte>();
                    textVirtualAddr = 0;
                    return false;
                }

                fs.Seek(diskPeOff, SeekOrigin.Begin);
                if (br.ReadUInt32() != 0x00004550) // "PE\0\0"
                {
                    diskText = Array.Empty<byte>();
                    textVirtualAddr = 0;
                    return false;
                }

                ushort machine = br.ReadUInt16();
                short numSections = br.ReadInt16();
                uint diskStamp = br.ReadUInt32();
                fs.Seek(8, SeekOrigin.Current); // PointerToSymbolTable, NumberOfSymbols
                short sizeOfOptHeader = br.ReadInt16();
                fs.Seek(2, SeekOrigin.Current); // Characteristics

                long optStart = fs.Position;
                fs.Seek(optStart + 56, SeekOrigin.Begin);
                uint diskImgSize = br.ReadUInt32();

                if (machine != 0x8664 || diskStamp != memStamp || diskImgSize != memImgSize)
                {
                    diskText = Array.Empty<byte>();
                    textVirtualAddr = 0;
                    return false;
                }

                long secTableStart = optStart + sizeOfOptHeader;
                for (int i = 0; i < numSections; i++)
                {
                    fs.Seek(secTableStart + i * 40, SeekOrigin.Begin);
                    byte[] nameBytes = br.ReadBytes(8);
                    string secName = System.Text.Encoding.ASCII.GetString(nameBytes).TrimEnd('\0');
                    int virtSize = br.ReadInt32();
                    int virtAddr = br.ReadInt32();
                    int rawSize = br.ReadInt32();
                    int rawPtr = br.ReadInt32();

                    if (secName == ".text" && rawSize > 0 && rawPtr > 0 && rawPtr + rawSize <= fs.Length)
                    {
                        int readLen = Math.Min(rawSize, virtSize > 0 ? virtSize : rawSize);
                        fs.Seek(rawPtr, SeekOrigin.Begin);
                        _diskTextBytes = br.ReadBytes(readLen);
                        _diskTextVirtualAddr = virtAddr;
                        ModTheMewCore.Log($"  [Scanner] Loaded clean on-disk .text fallback ({readLen / 1024} KB @ RVA 0x{virtAddr:X}) for pre-hooked targets");
                        diskText = _diskTextBytes;
                        textVirtualAddr = _diskTextVirtualAddr;
                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                ModTheMewCore.Log($"  [Scanner] Clean on-disk .text fallback unavailable: {ex.Message}");
            }

            diskText = Array.Empty<byte>();
            textVirtualAddr = 0;
            return false;
        }
    }
    // ── PE section info ──────────────────────────────────────────────

    public struct Section
    {
        public string Name;
        public nint Address;
        public int Size;
    }

    /// <summary>Parse PE headers to find section addresses and sizes.</summary>
    public static List<Section> GetSections(nint moduleBase)
    {
        var sections = new List<Section>();

        byte* basePtr = (byte*)moduleBase;
        int peOffset = *(int*)(basePtr + 0x3C); // e_lfanew
        byte* peHeader = basePtr + peOffset;

        // COFF header is at PE + 4
        short numSections = *(short*)(peHeader + 6);
        short sizeOfOptionalHeader = *(short*)(peHeader + 20);

        // Section headers start after optional header
        byte* sectionStart = peHeader + 24 + sizeOfOptionalHeader;

        for (int i = 0; i < numSections; i++)
        {
            byte* sec = sectionStart + (i * 40);
            // Name is first 8 bytes
            string name = Marshal.PtrToStringAnsi((nint)sec, 8)?.TrimEnd('\0') ?? "";
            int virtualSize = *(int*)(sec + 8);
            int virtualAddr = *(int*)(sec + 12);

            sections.Add(new Section
            {
                Name = name,
                Address = moduleBase + virtualAddr,
                Size = virtualSize
            });
        }

        return sections;
    }

    /// <summary>Find a section by name.</summary>
    public static Section? FindSection(nint moduleBase, string name)
    {
        foreach (var s in GetSections(moduleBase))
            if (s.Name == name) return s;
        return null;
    }

    // ── String scanning ──────────────────────────────────────────────

    /// <summary>
    /// Find all occurrences of an ASCII string in the given memory range.
    /// Returns the addresses where the string starts.
    /// </summary>
    public static List<nint> FindString(nint start, int size, string target)
    {
        var results = new List<nint>();
        byte[] pattern = System.Text.Encoding.ASCII.GetBytes(target);
        int patLen = pattern.Length;

        byte* mem = (byte*)start;
        int limit = size - patLen;

        for (int i = 0; i <= limit; i++)
        {
            bool match = true;
            for (int j = 0; j < patLen; j++)
            {
                if (mem[i + j] != pattern[j])
                {
                    match = false;
                    break;
                }
            }
            if (match)
                results.Add(start + i);
        }

        return results;
    }

    /// <summary>
    /// Find all xrefs (LEA instructions) in .text that reference a given address.
    /// On x64, LEA rXX, [rip+disp32] is encoded as: 48 8D XX DDDDDDDD
    /// where DD is the 32-bit RIP-relative displacement.
    /// </summary>
    public static List<nint> FindXrefs(nint textBase, int textSize, nint targetAddr)
    {
        var results = new List<nint>();
        byte* code = (byte*)textBase;

        // Scan for LEA instructions with RIP-relative addressing
        // Common patterns: 48 8D 0D/15/05/35/3D (LEA rcx/rdx/rax/rsi/rdi, [rip+disp32])
        for (int i = 0; i < textSize - 7; i++)
        {
            // Check for REX.W prefix (0x48 or 0x4C)
            byte rex = code[i];
            if (rex != 0x48 && rex != 0x4C) continue;

            // Check for LEA opcode (0x8D)
            if (code[i + 1] != 0x8D) continue;

            // ModR/M byte: mod=00, r/m=101 (RIP-relative)
            byte modrm = code[i + 2];
            if ((modrm & 0xC7) != 0x05) continue;

            // Read the 32-bit displacement
            int disp = *(int*)(code + i + 3);

            // RIP-relative: target = instruction_address + 7 + displacement
            nint instrAddr = textBase + i;
            nint refTarget = instrAddr + 7 + disp;

            if (refTarget == targetAddr)
                results.Add(instrAddr);
        }

        return results;
    }

    // ── Byte pattern scanning ────────────────────────────────────────

    /// <summary>
    /// Scan for a byte pattern with wildcards.
    /// Pattern format: "48 8B ?? 0F 84" where ?? is a wildcard.
    /// Returns the first match address, or 0 if not found.
    /// </summary>
    public static nint FindPattern(nint start, int size, string pattern)
    {
        var (bytes, mask) = ParsePattern(pattern);
        int patLen = bytes.Length;
        byte* mem = (byte*)start;
        int limit = size - patLen;

        for (int i = 0; i <= limit; i++)
        {
            bool match = true;
            for (int j = 0; j < patLen; j++)
            {
                if (mask[j] && mem[i + j] != bytes[j])
                {
                    match = false;
                    break;
                }
            }
            if (match)
                return start + i;
        }

        return 0;
    }

    /// <summary>Find all occurrences of a byte pattern.</summary>
    public static List<nint> FindPatternAll(nint start, int size, string pattern)
    {
        var results = new List<nint>();
        var (bytes, mask) = ParsePattern(pattern);
        int patLen = bytes.Length;
        byte* mem = (byte*)start;
        int limit = size - patLen;

        for (int i = 0; i <= limit; i++)
        {
            bool match = true;
            for (int j = 0; j < patLen; j++)
            {
                if (mask[j] && mem[i + j] != bytes[j])
                {
                    match = false;
                    break;
                }
            }
            if (match)
                results.Add(start + i);
        }

        return results;
    }

    private static (byte[] bytes, bool[] mask) ParsePattern(string pattern)
    {
        string[] parts = pattern.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        byte[] bytes = new byte[parts.Length];
        bool[] mask = new bool[parts.Length]; // true = must match, false = wildcard

        for (int i = 0; i < parts.Length; i++)
        {
            if (parts[i] == "??" || parts[i] == "?")
            {
                mask[i] = false;
                bytes[i] = 0;
            }
            else
            {
                mask[i] = true;
                bytes[i] = Convert.ToByte(parts[i], 16);
            }
        }

        return (bytes, mask);
    }

    // ── CALL instruction scanning ───────────────────────────────────

    /// <summary>
    /// Find all CALL instructions in the given range that call targetAddr.
    /// On x64, near CALL is E8 + 32-bit RIP-relative displacement.
    /// </summary>
    public static List<nint> FindCallsTo(nint start, int size, nint targetAddr)
    {
        var results = new List<nint>();
        byte* code = (byte*)start;

        for (int i = 0; i < size - 5; i++)
        {
            if (code[i] != 0xE8) continue;

            int disp = *(int*)(code + i + 1);
            nint callAddr = start + i;
            nint callTarget = callAddr + 5 + disp;

            if (callTarget == targetAddr)
                results.Add(callAddr);
        }

        return results;
    }

    // ── Function-start resolution ────────────────────────────────────

    /// <summary>
    /// Walk backwards from an address (typically an xref site) to the enclosing
    /// function's prologue. A function boundary is int3/nop padding or a ret
    /// followed by padding; the first byte after it must look like an x64 prologue.
    /// Returns 0 if no boundary found within maxBack bytes.
    /// </summary>
    public static nint FindFunctionStart(nint addr, int maxBack = 8192)
    {
        byte* ptr = (byte*)addr;
        for (int i = 1; i < maxBack; i++)
        {
            byte* c = ptr - i;
            bool isPadding = (c[0] == 0xCC || c[0] == 0x90) && (c[-1] == 0xCC || c[-1] == 0x90);
            bool isRetBoundary = c[0] == 0xC3 && (c[-1] == 0xCC || c[-1] == 0x90 || c[-1] == 0xC3);
            if (isPadding || isRetBoundary)
            {
                byte b = c[1];
                if (b == 0x48 || b == 0x40 || b == 0x41 || b == 0x55 || b == 0x53 ||
                    b == 0x56 || b == 0x57 || b == 0x4C || b == 0x44 || b == 0x45 || b == 0x4D ||
                    b == 0xE9 || (b == 0xFF && c[2] == 0x25))
                    return (nint)(c + 1);
            }
        }
        return 0;
    }

    /// <summary>
    /// Resolve a function by a near-unique string it references (ideally its own
    /// demangled name, which the engine embeds as a profiler/assert literal).
    /// Chain: find string in .rdata → find LEA xrefs in .text → walk to function
    /// start → require a single agreed start. Build-independent: survives game
    /// updates because the string content, not its address, is the anchor.
    /// Returns the function start (absolute), or 0 with a reason in `detail`.
    /// </summary>
    public static nint ResolveByAnchor(nint moduleBase, string anchor, out string detail)
    {
        var rdata = FindSection(moduleBase, ".rdata");
        var text = FindSection(moduleBase, ".text");
        if (rdata == null || text == null) { detail = "no .rdata/.text"; return 0; }

        var strHits = FindString(rdata.Value.Address, rdata.Value.Size, anchor);
        if (strHits.Count == 0) { detail = "string not found"; return 0; }

        var starts = new HashSet<nint>();
        int xrefTotal = 0;
        foreach (var s in strHits)
        {
            var xrefs = FindXrefs(text.Value.Address, text.Value.Size, s);
            xrefTotal += xrefs.Count;
            foreach (var x in xrefs)
            {
                nint fs = FindFunctionStart(x);
                if (fs != 0) starts.Add(fs);
            }
        }
        if (starts.Count == 0) { detail = $"{xrefTotal} xref(s), no function start"; return 0; }
        if (starts.Count > 1)
        {
            // Multiple candidate enclosing functions — ambiguous, refuse rather than guess.
            detail = $"ambiguous ({starts.Count} candidate starts)";
            return 0;
        }
        nint result = 0; foreach (var f in starts) result = f;
        detail = $"{xrefTotal} xref(s)";
        return result;
    }

    /// <summary>
    /// Resolve a function by a unique AOB byte signature in .text (for functions
    /// lacking embedded demangled-name profiler strings). Refuses ambiguous matches.
    /// If another mod already overwrote the live prologue in RAM with a hook stub,
    /// transparently retries against the verified clean on-disk `.text` image.
    /// </summary>
    public static nint ResolveBySignature(nint moduleBase, string pattern, out string detail)
    {
        var text = FindSection(moduleBase, ".text");
        if (text == null) { detail = "no .text"; return 0; }

        var hits = FindPatternAll(text.Value.Address, text.Value.Size, pattern);
        if (hits.Count == 1)
        {
            detail = "unique signature";
            return hits[0];
        }
        if (hits.Count > 1)
        {
            detail = $"ambiguous ({hits.Count} signature matches)";
            return 0;
        }

        // Live-RAM miss: another mod (e.g. CSF / RoomCatList / Terminatrix) may have
        // already hooked the function's first 14 bytes before ModTheMew scanned.
        if (TryGetCleanDiskText(moduleBase, out byte[] diskText, out int diskTextRva) && diskText.Length > 0)
        {
            List<nint> diskHits;
            fixed (byte* pDisk = diskText)
            {
                diskHits = FindPatternAll((nint)pDisk, diskText.Length, pattern);
                if (diskHits.Count == 1)
                {
                    int off = (int)(diskHits[0] - (nint)pDisk);
                    nint liveAddr = moduleBase + diskTextRva + off;
                    detail = "unique signature [clean-PE fallback: pre-hooked]";
                    return liveAddr;
                }
                if (diskHits.Count > 1)
                {
                    detail = $"ambiguous on disk ({diskHits.Count} signature matches)";
                    return 0;
                }
            }
        }

        detail = "signature not found";
        return 0;
    }

    // ── MSVC x64 RTTI Component TypeID Resolution ────────────────────

    /// <summary>
    /// Resolve a `glaiel::Component` subclass's build-specific numeric TypeID at runtime
    /// directly from MSVC x64 RTTI without hardcoded IDs or RVAs:
    ///   1. Locate null-terminated mangled TypeDescriptor name (e.g. `.?AVHouse@glaiel@@`)
    ///      in `.data` (`TypeDescriptor` starts 0x10 bytes before the name string).
    ///   2. Scan `.rdata` for primary `RTTICompleteObjectLocator` (`sig=1, offset=0,
    ///      cdOffset=0, pTypeDescriptor=tdRva, pSelf=colRva`).
    ///   3. Scan `.rdata` for the relocated `COL*` pointer immediately preceding the class
    ///      vtable (`vtable[-1]`), then inspect `vtable[1]` (`Component::GetTypeId()`),
    ///      which compiles to `B8 &lt;imm32&gt; C3` (`mov eax, typeId; ret`).
    /// </summary>
    public static bool TryResolveComponentTypeId(nint moduleBase, string rttiMangledName, out int typeId, out string detail)
    {
        typeId = 0;
        if (moduleBase == 0 || string.IsNullOrEmpty(rttiMangledName))
        {
            detail = "invalid input";
            return false;
        }

        var dataSec = FindSection(moduleBase, ".data");
        var rdataSec = FindSection(moduleBase, ".rdata");
        var textSec = FindSection(moduleBase, ".text");
        if (dataSec == null || rdataSec == null || textSec == null)
        {
            detail = "missing PE section (.data/.rdata/.text)";
            return false;
        }

        var data = dataSec.Value;
        var rdata = rdataSec.Value;
        var text = textSec.Value;

        byte[] needle = System.Text.Encoding.ASCII.GetBytes(rttiMangledName);
        int patLen = needle.Length;
        if (patLen == 0 || data.Size < 0x10 + patLen + 1 || rdata.Size < 24)
        {
            detail = "section too small";
            return false;
        }

        byte* dataPtr = (byte*)data.Address;
        byte* rdataPtr = (byte*)rdata.Address;
        nint rdataEnd = rdata.Address + rdata.Size;
        nint textEnd = text.Address + text.Size;
        int rdataRva = ToRva(rdata.Address, moduleBase);

        // Step 1: Locate exact null-terminated TypeDescriptor in .data
        int tdRva = -1;
        int dataLimit = data.Size - patLen - 1;
        for (int i = 0x10; i <= dataLimit; i++)
        {
            if (dataPtr[i] != needle[0] || dataPtr[i + patLen] != 0) continue;

            bool match = true;
            for (int j = 1; j < patLen; j++)
            {
                if (dataPtr[i + j] != needle[j])
                {
                    match = false;
                    break;
                }
            }
            if (!match) continue;

            nint tdAddr = data.Address + i - 0x10;
            if (((long)tdAddr & 7) != 0) continue;

            // Sanity-check TypeDescriptor.pVFTable points into .rdata (type_info::vftable)
            nint pVfTable = *(nint*)tdAddr;
            if (pVfTable < rdata.Address || pVfTable >= rdataEnd) continue;

            tdRva = ToRva(tdAddr, moduleBase);
            break;
        }

        if (tdRva < 0)
        {
            detail = "TypeDescriptor not found in .data";
            return false;
        }

        // Step 2 & 3: Find primary RTTICompleteObjectLocator -> vtable[-1] -> vtable[1] (`B8 imm32 C3`)
        int foundTypeId = -1;
        int matchCount = 0;
        int colLimit = rdata.Size - 24;
        int vrefLimit = rdata.Size - 24;

        for (int off = 0; off <= colLimit; off += 4)
        {
            if (*(int*)(rdataPtr + off + 12) != tdRva) continue;
            if (*(uint*)(rdataPtr + off) != 1) continue;       // signature == COL_SIG_REV1 (x64)
            if (*(uint*)(rdataPtr + off + 4) != 0) continue;   // offset == 0 (primary vtable)
            if (*(uint*)(rdataPtr + off + 8) != 0) continue;   // cdOffset == 0

            int colRva = rdataRva + off;
            if (*(int*)(rdataPtr + off + 20) != colRva) continue; // pSelf == colRva

            int pClassDesc = *(int*)(rdataPtr + off + 16);
            if (pClassDesc < rdataRva || pClassDesc >= rdataRva + rdata.Size) continue;

            nint colAddr = moduleBase + colRva;
            for (int voff = 0; voff <= vrefLimit; voff += 8)
            {
                if (*(nint*)(rdataPtr + voff) != colAddr) continue;

                // vtable starts at voff + 8; virtual slot 1 (GetTypeId) is at voff + 16
                nint slot1 = *(nint*)(rdataPtr + voff + 16);
                if (slot1 < text.Address || slot1 + 6 > textEnd) continue;

                byte* code = (byte*)slot1;
                // Follow single relative jmp thunk if present
                if (code[0] == 0xE9 && slot1 + 5 <= textEnd)
                {
                    int rel = *(int*)(code + 1);
                    nint thunkTarget = slot1 + 5 + rel;
                    if (thunkTarget < text.Address || thunkTarget + 6 > textEnd) continue;
                    code = (byte*)thunkTarget;
                }

                int candidate;
                if (code[0] == 0xB8 && code[5] == 0xC3)
                {
                    candidate = *(int*)(code + 1);
                }
                else if (code[0] == 0x33 && code[1] == 0xC0 && code[2] == 0xC3)
                {
                    candidate = 0;
                }
                else
                {
                    continue;
                }

                if (matchCount == 0)
                {
                    foundTypeId = candidate;
                    matchCount = 1;
                }
                else if (candidate != foundTypeId)
                {
                    detail = $"ambiguous RTTI TypeID ({foundTypeId} vs {candidate})";
                    return false;
                }
                else
                {
                    matchCount++;
                }
            }
        }

        if (matchCount == 0 || foundTypeId < 0)
        {
            detail = $"no vtable[1] GetTypeId stub for tdRva=0x{tdRva:X}";
            return false;
        }

        typeId = foundTypeId;
        detail = $"RTTI tdRva=0x{tdRva:X}";
        return true;
    }

    // ── Utility ──────────────────────────────────────────────────────

    /// <summary>Compute RVA from absolute address.</summary>
    public static int ToRva(nint address, nint moduleBase)
        => (int)(address - moduleBase);

    /// <summary>Compute absolute address from RVA.</summary>
    public static nint FromRva(int rva, nint moduleBase)
        => moduleBase + rva;
}
