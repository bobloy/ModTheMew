using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace ModTheMew;

/// <summary>
/// ModTheMew — NativeAOT core runtime for Mewgenics.
/// Entry point `ModTheMew_Init` is invoked by ModTheMewBoot.dll.
/// </summary>
public static class ModTheMewCore
{
    public const string Version = "0.11.0";

    private static nint _gameBase;
    private static int _gameSize;
    private static StreamWriter? _log;

    private static Scanner.Section? _textSection;
    private static Scanner.Section? _rdataSection;

    private static nint _directorGlobalAddr;
    private static nint _capturedDirector;
    private static nint _consoleHandlerAddr;
    private static nint _consoleOriginal;
    private static int _consoleCallCount;

    private static nint _levelLoaderOriginal;
    private static int _levelLoaderCallCount;

    // ── Entry point called by ModTheMewBoot.dll ──────────────────────

    [UnmanagedCallersOnly(EntryPoint = "ModTheMew_Init")]
    public static void Init()
    {
        try
        {
            OpenLog();
            Log($"=== ModTheMew v{Version} ===");

            if (Mewjector.Init())
            {
                Log($"Mewjector detected (API v{Mewjector.ApiVersion}) — chainable hooks available");
                Mewjector.Log("ModTheMew core init starting");
            }
            else
            {
                Log("Mewjector not detected — standalone boot path active");
            }

            var proc = Process.GetCurrentProcess();
            _gameBase = proc.MainModule?.BaseAddress ?? 0;
            _gameSize = proc.MainModule?.ModuleMemorySize ?? 0;
            Log($"Game base: 0x{_gameBase:X}  Size: 0x{_gameSize:X} ({_gameSize / 1024 / 1024} MB)");

            ScanSections();

            // Self-healing function resolution (demangled-name anchors + multi-version AOBs)
            GameResolver.Resolve(_gameBase);

            if (Hooker.Init())
            {
                Log("[Core] MinHook initialized");
                UiAutomation.InitErrorCapture();
                InstallLevelLoaderHook();
            }
            else
            {
                Log("WARNING: MinHook init failed — hooking disabled");
            }

            // Locate MewDirector global pointer & save-load capture hook
            ResolveMewDirector();

            // Initialize combat state cache & console command processor hook
            CombatHooks.Init(_gameBase);

            // Install self-healing combat, determinism, UI automation, and VS sync hooks
            VsHooks.Install();

            // Install combat & campaign EventBus hooks, Lua SDK hooks, runtime GON/SWF injector, and VS Arena manager
            Phase5Hooks.Install();
            ModSdkExtensions.Install();
            GonInjector.Install();
            VsArena.Install();
            Phase5Hooks.OnCharacterDied += VsArena.OnCharacterDied;

            // Install built-in native "VERSUS / CO-OP" in-game menu & zero-dev_mode Battle Arena launcher
            InGameMenu.InstallHooks();

            // Probe optional MewUI C-ABI module, Steamworks P2P interfaces, and symmetric VS arena presets
            MewUiBridge.Probe();
            SteamP2pTransport.Probe();
            int arenaCount = ArenaMapLoader.ReloadArenas();
            Log($"[Arena] Loaded {arenaCount} VS arena preset(s) (active='{ArenaMapLoader.ActivePresetName}')");

            // Run lightweight self-tests on storage, multiplayer action/snapshot codecs, arenas & transport framing
            if (!ModStorage.SelfTest(out string storeErr))
                Log($"WARNING: ModStorage self-test failed: {storeErr}");
            if (!ActionCodec.SelfTest(out string codecErr))
                Log($"WARNING: ActionCodec self-test failed: {codecErr}");
            if (!BoardSync.SelfTest(out string boardSyncErr))
                Log($"WARNING: BoardSync self-test failed: {boardSyncErr}");
            if (!ArenaMapLoader.SelfTest(out string arenaErr))
                Log($"WARNING: ArenaMapLoader self-test failed: {arenaErr}");
            if (!VsTransport.SelfTest(out string netErr))
                Log($"WARNING: VsTransport self-test failed: {netErr}");
            if (!MatchmakerClient.SelfTest(out string mmErr))
                Log($"WARNING: MatchmakerClient self-test failed: {mmErr}");
            if (!ClassRegistry.SelfTest(out string clsErr))
                Log($"WARNING: ClassRegistry self-test failed: {clsErr}");

            // Initialize Lua scripting engine & load packaged mods
            LuaEngine.Init(_gameBase, _gameSize);

            // Launch native Win32 Status & Lua Console HUD (F8) and Retired-Cat VS Draft Lobby (F9)
            HudBridge.Start();
            Log("[HUD] Win32 Status & Lua Console ready (press F8 or call mew.ui.show())");
            LobbyBridge.Start();
            Log("[Lobby] Win32 Retired-Cat VS Draft & Match Lobby ready (press F9 or click VS Lobby in F8 HUD)");

            // Ensure ModTheMewBoot.dll API v2 bridge is registered and <boot_dir>\plugins\*.dll are initialized
            CoreBridge.RegisterWithBootHost();
            CoreBridge.NotifyBootHostReady();

            // Opt-in localhost Dev RPC (enabled only when MODTHEMEW_DEV_RPC=1)
            DevRpc.StartIfEnabled();

            Log("=== Init complete ===");
        }
        catch (Exception ex)
        {
            Log($"INIT ERROR: {ex}");
        }
    }

    // ── PE section discovery ─────────────────────────────────────────

    private static void ScanSections()
    {
        _textSection = Scanner.FindSection(_gameBase, ".text");
        _rdataSection = Scanner.FindSection(_gameBase, ".rdata");
        var dataSection = Scanner.FindSection(_gameBase, ".data");

        if (_textSection == null || _rdataSection == null)
        {
            Log("WARNING: Missing required .text or .rdata PE section");
            return;
        }

        int textRva = Scanner.ToRva(_textSection.Value.Address, _gameBase);
        int rdataRva = Scanner.ToRva(_rdataSection.Value.Address, _gameBase);
        int dataRva = dataSection != null ? Scanner.ToRva(dataSection.Value.Address, _gameBase) : 0;
        Log($"[PE] .text=0x{textRva:X} ({_textSection.Value.Size / 1024} KB)  " +
            $".rdata=0x{rdataRva:X} ({_rdataSection.Value.Size / 1024} KB)  " +
            $".data=0x{dataRva:X}");
    }

    // ── MewDirector global pointer & save-load capture ───────────────

    private static unsafe void ResolveMewDirector()
    {
        if (_textSection == null || _rdataSection == null) return;
        var text = _textSection.Value;
        var rdata = _rdataSection.Value;
        var data = Scanner.FindSection(_gameBase, ".data");

        // 1. Locate MewDirector global slot in .data via singleton check in MewDirector::MewDirector
        if (data != null)
        {
            var hits = Scanner.FindString(rdata.Address, rdata.Size, "More than one mew director");
            if (hits.Count > 0)
            {
                var xrefs = Scanner.FindXrefs(text.Address, text.Size, hits[0]);
                if (xrefs.Count > 0)
                {
                    nint ctorStart = Scanner.FindFunctionStart(xrefs[0]);
                    if (ctorStart != 0)
                    {
                        byte* code = (byte*)ctorStart;
                        var dataVal = data.Value;
                        for (int i = 0; i < 3000; i++)
                        {
                            // MOV [rip+disp32], rcx (48 89 0D disp32) stores `this` into the global slot
                            if (code[i] == 0x48 && code[i + 1] == 0x89 && code[i + 2] == 0x0D)
                            {
                                int disp = *(int*)(code + i + 3);
                                nint targetAddr = ctorStart + i + 7 + disp;
                                if (targetAddr >= dataVal.Address && targetAddr < dataVal.Address + dataVal.Size)
                                {
                                    _directorGlobalAddr = targetAddr;
                                    int globalRva = Scanner.ToRva(targetAddr, _gameBase);
                                    nint liveVal = IsReadable(targetAddr, 8) ? *(nint*)targetAddr : 0;
                                    if (liveVal != 0 && IsReadable(liveVal, 0x720))
                                        _capturedDirector = liveVal;
                                    Log($"[Core] MewDirector global slot @ RVA 0x{globalRva:X}" +
                                        (_capturedDirector != 0 ? $" (live=0x{_capturedDirector:X})" : ""));
                                    break;
                                }
                            }
                        }
                    }
                }
            }
        }

        // 2. Hook MewDirector handler referencing "ObtainItem" for runtime capture & onConsoleReady event
        var obtainHits = Scanner.FindString(rdata.Address, rdata.Size, "ObtainItem");
        foreach (var hit in obtainHits)
        {
            var xrefs = Scanner.FindXrefs(text.Address, text.Size, hit);
            if (xrefs.Count > 0)
            {
                nint fnStart = Scanner.FindFunctionStart(xrefs[0]);
                if (fnStart != 0)
                {
                    _consoleHandlerAddr = fnStart;
                    break;
                }
            }
        }

        if (_consoleHandlerAddr != 0)
        {
            try
            {
                _consoleOriginal = Hooker.Hook(_consoleHandlerAddr,
                    (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, nint, nint>)&ConsoleHandlerDetour);
                Log($"[Core] MewDirector capture hook @ RVA 0x{Scanner.ToRva(_consoleHandlerAddr, _gameBase):X}");
            }
            catch (Exception ex)
            {
                Log($"[Core] MewDirector capture hook skipped: {ex.Message}");
            }
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static unsafe nint ConsoleHandlerDetour(nint thisPtr, nint a2, nint a3, nint a4)
    {
        _consoleCallCount++;

        if (_capturedDirector == 0 && thisPtr != 0)
        {
            _capturedDirector = thisPtr;
            Log($"[Core] Captured MewDirector* = 0x{thisPtr:X}");
        }

        var original = (delegate* unmanaged[Cdecl]<nint, nint, nint, nint, nint>)_consoleOriginal;
        nint result = original(thisPtr, a2, a3, a4);

        if (_consoleCallCount == 2)
        {
            try { LuaEngine.FireEvent("onConsoleReady"); }
            catch { }
        }

        return result;
    }

    internal static unsafe bool ExecuteConsoleCommand(string command)
    {
        nint dir = CapturedDirector;
        if (dir == 0 || _consoleOriginal == 0) return false;

        nint cmdPtr = Marshal.StringToHGlobalAnsi(command);
        try
        {
            var fn = (delegate* unmanaged[Cdecl]<nint, nint, nint, nint, nint>)_consoleOriginal;
            fn(dir, cmdPtr, 0, 0);
            return true;
        }
        catch (Exception ex)
        {
            Log($"[Console] Error: {ex.Message}");
            return false;
        }
        finally
        {
            Marshal.FreeHGlobal(cmdPtr);
        }
    }

    // ── Battle level loader hook ("spawns.gon" xref) ─────────────────

    private static unsafe void InstallLevelLoaderHook()
    {
        if (_rdataSection == null || _textSection == null) return;
        var rdata = _rdataSection.Value;
        var text = _textSection.Value;

        var gonStr = Scanner.FindString(rdata.Address, rdata.Size, "spawns.gon");
        foreach (var strHit in gonStr)
        {
            var xrefs = Scanner.FindXrefs(text.Address, text.Size, strHit);
            if (xrefs.Count == 0) continue;

            nint funcStart = Scanner.FindFunctionStart(xrefs[0]);
            if (funcStart == 0) continue;

            try
            {
                _levelLoaderOriginal = Hooker.Hook(funcStart,
                    (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, nint, nint>)&LevelLoaderDetour);
                Log($"[Core] Level loader hook @ RVA 0x{Scanner.ToRva(funcStart, _gameBase):X}");
                return;
            }
            catch (Exception ex)
            {
                Log($"[Core] Level loader hook failed: {ex.Message}");
            }
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static unsafe nint LevelLoaderDetour(nint a1, nint a2, nint a3, nint a4)
    {
        _levelLoaderCallCount++;
        var original = (delegate* unmanaged[Cdecl]<nint, nint, nint, nint, nint>)_levelLoaderOriginal;
        nint result = original(a1, a2, a3, a4);

        try { CombatHooks.OnCombatEntered(a1, a2, a3, a4); }
        catch { }

        try { LuaEngine.FireEvent("onLevelLoad", _levelLoaderCallCount); }
        catch { }

        return result;
    }

    // ── Live Cat Diagnostics (backwards-compatible Lua helpers) ──────

    internal static void ProbeDirectorCandidates()
    {
        nint dir = CapturedDirector;
        if (dir == 0)
        {
            Log("[Probe] MewDirector not yet initialized");
            return;
        }
        var cats = LiveGameState.ReadAllCatsLive();
        Log($"[Probe] MewDirector=0x{dir:X} day={LiveGameState.CurrentDay} liveCats={cats.Count}");
    }

    internal static void SearchForCatNames(string[] names)
    {
        if (names == null || names.Length == 0) return;
        var wanted = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
        var live = LiveGameState.ReadAllCatsLive();
        int matched = 0;
        foreach (var cat in live)
        {
            if (wanted.Contains(cat.Name))
            {
                matched++;
                Log($"[CatSearch] Matched #{cat.CatId} \"{cat.Name}\" Lv.{cat.Level} {cat.ClassName} @ 0x{cat.CharPtr:X}");
            }
        }
        Log($"[CatSearch] Checked {live.Count} live CatDB entries; matched {matched}.");
    }

    // ── Memory Safety Helpers ────────────────────────────────────────

    [DllImport("kernel32.dll")]
    private static extern nuint VirtualQuery(nint lpAddress, out MEMORY_BASIC_INFORMATION lpBuffer, nuint dwLength);

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORY_BASIC_INFORMATION
    {
        public nint BaseAddress;
        public nint AllocationBase;
        public uint AllocationProtect;
        public ushort PartitionId;
        public nuint RegionSize;
        public uint State;
        public uint Protect;
        public uint Type;
    }

    private static unsafe bool IsReadable(nint addr, int size)
    {
        if (size <= 0) return false;
        long raw = (long)addr;
        if (raw <= 0x10000L || raw > 0x7FFFFFFEFFFFL) return false;

        nint cur = addr;
        long remaining = size;
        while (remaining > 0)
        {
            if (VirtualQuery(cur, out MEMORY_BASIC_INFORMATION mbi, (nuint)sizeof(MEMORY_BASIC_INFORMATION)) == 0)
                return false;
            if (mbi.State != 0x1000) return false;          // MEM_COMMIT
            if ((mbi.Protect & 0x100) != 0) return false;   // PAGE_GUARD
            if ((mbi.Protect & 0xEE) == 0) return false;    // readable protection mask

            long avail = (long)mbi.RegionSize - (long)(cur - mbi.BaseAddress);
            if (avail <= 0) return false;
            if (remaining <= avail) return true;

            remaining -= avail;
            cur += (nint)avail;
        }
        return true;
    }

    private static unsafe string SafeReadGString(nint addr)
    {
        if (!IsReadable(addr, 32)) return "";
        long len = *(long*)(addr + 16);
        long cap = *(long*)(addr + 24);
        if (len <= 0 || len > 200 || cap < len) return "";

        byte* data;
        if (cap <= 15)
        {
            data = (byte*)addr;
        }
        else
        {
            nint heapPtr = *(nint*)addr;
            if (!IsReadable(heapPtr, (int)len)) return "";
            data = (byte*)heapPtr;
        }

        for (int i = 0; i < (int)len; i++)
        {
            if (data[i] < 0x20 || data[i] > 0x7E) return "";
        }

        return Encoding.ASCII.GetString(data, (int)len);
    }

    private static unsafe void DumpSafe(nint addr, int size)
    {
        for (int row = 0; row < size; row += 16)
        {
            if (!IsReadable(addr + row, 16))
            {
                Log($"    [unreadable at +{row}]");
                break;
            }
            byte* p = (byte*)(addr + row);
            var hex = new StringBuilder(64);
            var asc = new StringBuilder(20);
            hex.Append($"    +{row,4}: ");
            asc.Append(" |");
            for (int c = 0; c < 16; c++)
            {
                hex.Append($"{p[c]:X2} ");
                asc.Append((p[c] >= 0x20 && p[c] < 0x7F) ? (char)p[c] : '.');
            }
            asc.Append('|');
            Log(hex.ToString() + asc.ToString());
        }
    }

    // ── Logging ──────────────────────────────────────────────────────

    private static void OpenLog()
    {
        try
        {
            _log = new StreamWriter("modthemew.log", append: false) { AutoFlush = true };
        }
        catch { }
    }

    private static readonly object _logRingLock = new();
    private static readonly Queue<string> _logRing = new();

    internal static void Log(string message)
    {
        string line = $"[{DateTime.Now:HH:mm:ss.fff}] {message}";
        lock (_logRingLock)
        {
            _log?.WriteLine(line);
            if (_logRing.Count >= 500) _logRing.Dequeue();
            _logRing.Enqueue(line);
        }
        HudBridge.AppendLog(line);
    }

    internal static List<string> GetRecentLogs(int count)
    {
        lock (_logRingLock)
        {
            var arr = _logRing.ToArray();
            int start = Math.Max(0, arr.Length - count);
            var outList = new List<string>(arr.Length - start);
            for (int i = start; i < arr.Length; i++) outList.Add(arr[i]);
            return outList;
        }
    }

    internal static nint GameBase => _gameBase;

    internal static void NotifyDirectorCaptured(nint directorPtr)
    {
        if (directorPtr != 0 && _capturedDirector == 0)
        {
            _capturedDirector = directorPtr;
            Log($"[Core] Captured MewDirector* = 0x{directorPtr:X} (via MewDirector::init / FindObjectOfTypeAnywhere)");
        }
    }

    internal static void OnGameThreadTick()
    {
        InGameMenu.PumpGameThreadQueue();
    }

    internal static unsafe nint CapturedDirector
    {
        get
        {
            if (_capturedDirector != 0) return _capturedDirector;
            if (_directorGlobalAddr != 0 && IsReadable(_directorGlobalAddr, 8))
            {
                nint val = *(nint*)_directorGlobalAddr;
                if (val != 0 && IsReadable(val, 0x720))
                {
                    _capturedDirector = val;
                    return val;
                }
            }
            return 0;
        }
    }

    internal static unsafe bool IsReadablePub(nint addr, int size) => IsReadable(addr, size);
    internal static unsafe string SafeReadGStringPub(nint addr) => SafeReadGString(addr);
    internal static unsafe void DumpSafePub(nint addr, int size) => DumpSafe(addr, size);
}
