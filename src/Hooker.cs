using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace ModTheMew;

/// <summary>
/// Hook manager backed by MinHook statically linked into ModTheMewBoot.dll
/// (proper instruction-aware x64 trampolines with RIP-relative relocation,
/// zero external MinHook.x64.dll required in the game root directory).
/// Also supports Mewjector MJ_InstallHook chaining for sites whose first
/// 14 bytes contain no RIP-relative instructions or short branches.
/// </summary>
public static class Hooker
{
    // ── Embedded MinHook P/Invoke (exported by ModTheMewBoot.dll) ────

    private const string MH = "ModTheMewBoot.dll";

    [DllImport(MH, CallingConvention = CallingConvention.Winapi)]
    private static extern int MH_Initialize();

    [DllImport(MH, CallingConvention = CallingConvention.Winapi)]
    private static extern int MH_Uninitialize();

    [DllImport(MH, CallingConvention = CallingConvention.Winapi)]
    private static extern int MH_CreateHook(nint target, nint detour, out nint original);

    [DllImport(MH, CallingConvention = CallingConvention.Winapi)]
    private static extern int MH_EnableHook(nint target);

    [DllImport(MH, CallingConvention = CallingConvention.Winapi)]
    private static extern int MH_DisableHook(nint target);

    [DllImport(MH, CallingConvention = CallingConvention.Winapi)]
    private static extern int MH_RemoveHook(nint target);

    [DllImport(MH, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint MTM_GetTlsRngStream();

    // MH_ALL_HOOKS = 0
    private static readonly nint MH_ALL_HOOKS = 0;
    private const int MH_OK = 0;

    // ── Public API ───────────────────────────────────────────────────

    private static bool _initialized;

    public static bool Init()
    {
        if (_initialized) return true;
        int result = MH_Initialize();
        _initialized = (result == MH_OK);
        return _initialized;
    }

    public static void Shutdown()
    {
        if (!_initialized) return;
        MH_DisableHook(MH_ALL_HOOKS);
        MH_Uninitialize();
        _initialized = false;
    }

    /// <summary>
    /// Detect a 14-byte x64 RIP+0 indirect jump stub (`FF 25 00 00 00 00 &lt;addr64&gt;`),
    /// used by Mewjector v3, SafetyHook, and Detours when another mod hooks a site first.
    /// </summary>
    public static unsafe bool IsRipZeroJumpStub(nint target)
    {
        byte* p = (byte*)target;
        return p[0] == 0xFF && p[1] == 0x25 &&
               p[2] == 0x00 && p[3] == 0x00 && p[4] == 0x00 && p[5] == 0x00;
    }

    /// <summary>
    /// Detect common 12-byte x64 absolute jump trampolines (`mov rax/r11, imm64; jmp rax/r11`).
    /// </summary>
    private static unsafe bool IsMovRegJumpStub(nint target)
    {
        byte* p = (byte*)target;
        // 48 B8 <imm64> FF E0  (mov rax, imm64; jmp rax)
        if (p[0] == 0x48 && p[1] == 0xB8 && p[10] == 0xFF && p[11] == 0xE0) return true;
        // 49 BB <imm64> 41 FF E3 (mov r11, imm64; jmp r11)
        if (p[0] == 0x49 && p[1] == 0xBB && p[10] == 0x41 && p[11] == 0xFF && p[12] == 0xE3) return true;
        return false;
    }

    /// <summary>
    /// Reject targets whose first bytes can't plausibly be a function entry.
    /// Catches stale RVAs pointing mid-instruction after a game update while
    /// accepting pre-existing mod hook trampolines (Mewjector `FF 25 00 00 00 00`,
    /// MinHook `E9`, or `mov reg, imm64; jmp reg`).
    /// </summary>
    public static unsafe bool LooksLikeFunctionStart(nint target)
    {
        byte* p = (byte*)target;
        byte b0 = p[0], b1 = p[1], b2 = p[2], b3 = p[3];
        if (b0 >= 0x50 && b0 <= 0x57) return true;                    // push r64
        if (b0 == 0x40 && b1 >= 0x50 && b1 <= 0x57) return true;     // rex push
        if (b0 == 0x41 && b1 >= 0x50 && b1 <= 0x57) return true;     // push r8-r15
        if (b0 == 0x48 && (b1 == 0x81 || b1 == 0x83)) return true;   // sub rsp, imm
        if (b0 == 0x48 && b1 == 0x89) return true;                    // mov [rsp+..], reg
        if (b0 == 0x48 && b1 == 0x8B && b2 == 0xC4) return true;     // mov rax, rsp (MSVC frame save)
        if (b0 == 0x4C && b1 == 0x89) return true;                    // mov [rsp+..], r8-r15
        if (b0 == 0x4C && b1 == 0x8B && b2 == 0xDC) return true;     // mov r11, rsp (MSVC frame save)
        if ((b0 == 0x88 || b0 == 0x89) && (b1 == 0x4C || b1 == 0x54) && b2 == 0x24) return true; // mov [rsp+..], cl/dl/ecx/edx
        if (b0 == 0x44 && (b1 == 0x88 || b1 == 0x89) && (b2 == 0x44 || b2 == 0x4C) && b3 == 0x24) return true; // mov [rsp+..], r8/r9 (8/32-bit)
        if (b0 == 0x48 && b1 == 0x8B && ((b2 & 0xC7) == 0x41 || (b2 & 0xC7) == 0x81)) return true; // frameless leaf mov reg, [rcx+disp]
        if ((b0 == 0x80 || b0 == 0x83) && (b1 == 0x79 || b1 == 0xB9)) return true; // frameless leaf cmp [rcx+disp], imm
        if (b0 == 0x48 && b1 == 0x85 && (b2 & 0xC0) == 0xC0 &&
            (b3 == 0x74 || b3 == 0x75 || (b3 == 0x0F && (p[4] == 0x84 || p[4] == 0x85)))) return true; // shrink-wrapped test r64, r64; jz/jnz
        if (b0 == 0x33 && (b1 & 0xC0) == 0xC0) return true;          // xor r32,r32 (tiny funcs)
        if (b0 == 0xB8 || b0 == 0xB0) return true;                    // mov eax/al, imm
        if (b0 == 0xF3 && b1 == 0x0F && b2 == 0x10) return true;      // movss xmm, [rip+disp] (leaf float funcs)
        if (b0 == 0xE9) return true;                                  // jmp rel32 (MinHook / hotpatch thunk)
        if (IsRipZeroJumpStub(target)) return true;                   // jmp qword ptr [rip+0] (Mewjector / Detours / SafetyHook)
        if (IsMovRegJumpStub(target)) return true;                    // mov rax/r11, imm64; jmp reg
        return false;
    }

    /// <summary>
    /// Conservative check for whether a prologue's first 14 bytes are free of
    /// RIP-relative memory operands or PC-relative branches (required before
    /// using Mewjector's MJ_InstallHook, which does not relocate RIP-relative ops).
    /// </summary>
    public static unsafe bool IsMewjectorChainSafe(nint target)
    {
        byte* p = (byte*)target;
        for (int i = 0; i < 14; i++)
        {
            byte b = p[i];
            // Relative branches/calls (E8/E9/EB, Jcc 70-7F, 0F 80-8F)
            if (b == 0xE8 || b == 0xE9 || b == 0xEB || (b >= 0x70 && b <= 0x7F))
                return false;
            if (b == 0x0F && i + 1 < 14 && (p[i + 1] & 0xF0) == 0x80)
                return false;
            // Common RIP-relative ModRM patterns (LEA/MOV/CMP with Mod=00 RM=101: xx 05/0D/15/1D/25/2D/35/3D)
            if ((b == 0x8D || b == 0x8B || b == 0x89 || b == 0xFF) &&
                i + 1 < 14 && (p[i + 1] & 0xC7) == 0x05)
                return false;
        }
        return true;
    }

    /// <summary>
    /// Create and enable an inline hook via statically-linked MinHook, publishing
    /// the trampoline into `original` with release semantics BEFORE enabling the
    /// hook so concurrent hot-function callers entering `detour` never observe 0.
    /// </summary>
    public static unsafe void Hook(nint target, nint detour, out nint original)
    {
        original = 0;
        if (!_initialized) throw new Exception("Hooker not initialized");

        if (!LooksLikeFunctionStart(target))
        {
            byte* p = (byte*)target;
            throw new Exception($"refusing to hook 0x{target:X}: bytes " +
                $"{p[0]:X2} {p[1]:X2} {p[2]:X2} {p[3]:X2} don't look like a function entry " +
                "(stale RVA after a game update?)");
        }

        nint tramp;
        int status = MH_CreateHook(target, detour, out tramp);
        if (status != MH_OK)
            throw new Exception($"MH_CreateHook failed: status {status}");

        // Publish trampoline BEFORE enabling so concurrent callers never observe 0.
        Volatile.Write(ref original, tramp);

        status = MH_EnableHook(target);
        if (status != MH_OK)
        {
            Volatile.Write(ref original, 0);
            MH_RemoveHook(target);
            throw new Exception($"MH_EnableHook failed: status {status}");
        }
    }

    /// <summary>
    /// Create and enable an inline hook via statically-linked MinHook.
    /// Returns the trampoline pointer (prefer the `out nint original` overload for hot functions).
    /// </summary>
    public static nint Hook(nint target, nint detour)
    {
        Hook(target, detour, out nint original);
        return original;
    }

    /// <summary>
    /// Install a hook that chains via Mewjector MJ_InstallHook when available and
    /// RIP-relative safe (or when Mewjector already installed a RIP+0 jump stub on
    /// this site for another mod), automatically falling back to MinHook otherwise.
    /// Publishes `original` BEFORE enabling the hook.
    /// </summary>
    public static void HookPreferChain(nint target, nint gameBase, nint detour, int priority, out nint original, out string backend)
    {
        original = 0;
        backend = "MinHook";
        if (!LooksLikeFunctionStart(target))
        {
            Hook(target, detour, out original); // throws descriptive error
            return;
        }

        if (Mewjector.IsAvailable && gameBase != 0 && (IsRipZeroJumpStub(target) || IsMewjectorChainSafe(target)))
        {
            nint rva = target - gameBase;
            if (Mewjector.InstallHook(rva, detour, out original, priority))
            {
                backend = "Mewjector";
                return;
            }
        }

        backend = "MinHook";
        Hook(target, detour, out original);
    }

    /// <summary>
    /// Compatibility return-value overload (prefer the `out nint original` overload for hot functions).
    /// </summary>
    public static nint HookPreferChain(nint target, nint gameBase, nint detour, int priority, out string backend)
    {
        HookPreferChain(target, gameBase, detour, priority, out nint original, out backend);
        return original;
    }

    /// <summary>Disable and remove a MinHook hook.</summary>
    public static void Unhook(nint target)
    {
        MH_DisableHook(target);
        MH_RemoveHook(target);
    }
}
