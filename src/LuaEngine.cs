using System;
using System.IO;
using System.Collections.Generic;
using MoonSharp.Interpreter;

namespace ModTheMew;

/// <summary>
/// Lua scripting engine for ModTheMew.
/// Loads and executes Lua scripts from the lua_mods/ directory.
/// Provides the `mew` API table for game interaction.
/// </summary>
public static class LuaEngine
{
    private static readonly object _luaLock = new();
    private static Script? _lua;
    private static Table? _mewTable;
    private static int _gameSize;
    private static string _scriptsDir = "";
    private static readonly Dictionary<string, List<Closure>> _eventCallbacks = new();
    private static FileSystemWatcher? _watcher;

    // ── Initialize ───────────────────────────────────────────────────

    public static void Init(nint gameBase, int gameSize)
    {
        ModTheMewCore.Log("[Lua] Initializing MoonSharp...");
        _gameSize = gameSize;

        // Register CoreBridge API v2 callbacks with ModTheMewBoot.dll
        CoreBridge.RegisterWithBootHost();

        // Find scripts directory (next to the game exe; AppContext.BaseDirectory is NativeAOT-safe)
        _scriptsDir = Path.Combine(AppContext.BaseDirectory, "lua_mods");

        // Create directory if it doesn't exist
        if (!Directory.Exists(_scriptsDir))
        {
            try { Directory.CreateDirectory(_scriptsDir); }
            catch { }
        }

        ModTheMewCore.Log($"[Lua] Scripts directory: {_scriptsDir}");

        lock (_luaLock)
        {
            RebuildVmLocked(gameBase, gameSize);
        }

        // Set up hot-reload watcher (watches packaged folders + loose scripts)
        SetupWatcher();

        // Signal ModTheMewBoot.dll that core hooks & Lua VM are ready so <boot_dir>\plugins\*.dll load
        CoreBridge.NotifyBootHostReady();
        HudBridge.RefreshStatus();

        ModTheMewCore.Log("[Lua] Engine ready");
    }

    /// <summary>Thread-safe full Lua VM &amp; packaged mod reload (invoked by F8 HUD Reload button, C-ABI, or file watcher).</summary>
    public static void ReloadAll()
    {
        lock (_luaLock)
        {
            if (_lua == null && string.IsNullOrEmpty(_scriptsDir)) return;
            RebuildVmLocked(ModTheMewCore.GameBase, _gameSize);
        }
        HudBridge.RefreshStatus();
    }

    private static void RebuildVmLocked(nint gameBase, int gameSize)
    {
        _eventCallbacks.Clear();
        EventBus.Clear();

        _lua = new Script(CoreModules.Preset_Complete);
        // Note: MoonSharp UserData reflection doesn't work with NativeAOT.
        // All Lua objects use plain Tables with explicit field mapping instead.
        RegisterApi(gameBase, gameSize);
        ModRegistry.LoadAll(_lua, _scriptsDir);
    }

    // ── API Registration ─────────────────────────────────────────────

    private static unsafe void RegisterApi(nint gameBase, int gameSize)
    {
        if (_lua == null) return;

        // Create the mew table
        var mew = new Table(_lua);

        // mew.log(message)
        mew["log"] = (Action<string>)(msg =>
            ModTheMewCore.Log($"[Lua] {msg}"));

        // mew.gameBase — base address as hex string
        mew["gameBase"] = $"0x{gameBase:X}";
        mew["gameSize"] = gameSize;

        // mew.version
        mew["version"] = "0.11.0";

        // mew.json — NativeAOT reflection-free JSON encode/decode for Lua mods
        var jsonTbl = new Table(_lua);
        mew["json"] = jsonTbl;
        jsonTbl["encode"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            if (args.Count < 1 || args[0].IsNil())
                return DynValue.NewString("null");
            bool indented = args.Count >= 2 && args[1].Type == DataType.Boolean && args[1].Boolean;
            object? clr = ModStorage.FromDynValue(args[0]);
            return DynValue.NewString(ModStorage.ToJson(clr, indented));
        });
        jsonTbl["decode"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            if (args.Count < 1 || args[0].IsNil())
                return DynValue.Nil;
            try
            {
                object? clr = ModStorage.ParseJsonValue(args[0].CastToString() ?? "");
                return ModStorage.ToDynValue(_lua, clr);
            }
            catch
            {
                return DynValue.Nil;
            }
        });

        // mew.readInt(address) — read a 32-bit int from game memory
        mew["readInt"] = (Func<long, int>)(addr =>
        {
            unsafe { return *(int*)(nint)addr; }
        });

        // mew.readFloat(address) — read a float from game memory
        mew["readFloat"] = (Func<long, float>)(addr =>
        {
            unsafe { return *(float*)(nint)addr; }
        });

        // mew.readLong(address) — read a 64-bit int from game memory
        mew["readLong"] = (Func<long, long>)(addr =>
        {
            unsafe { return *(long*)(nint)addr; }
        });

        // mew.readString(address, maxLen) — read ASCII string from memory
        mew["readString"] = (Func<long, int, string>)((addr, maxLen) =>
        {
            unsafe
            {
                byte* ptr = (byte*)(nint)addr;
                int len = 0;
                while (len < maxLen && ptr[len] != 0) len++;
                return System.Text.Encoding.ASCII.GetString(ptr, len);
            }
        });

        // mew.writeInt(address, value)
        mew["writeInt"] = (Action<long, int>)((addr, val) =>
        {
            unsafe { *(int*)(nint)addr = val; }
        });

        // mew.writeFloat(address, value)
        mew["writeFloat"] = (Action<long, float>)((addr, val) =>
        {
            unsafe { *(float*)(nint)addr = val; }
        });

        // mew.probeCats() — scan for MewDirector and read cat data
        mew["probeCats"] = (Action)(() => ModTheMewCore.ProbeDirectorCandidates());

        // mew.findCats(name1, name2, ...) — search memory for cat name strings
        mew["findCats"] = (Action<string>)(names =>
        {
            var nameList = names.Split(',');
            for (int i = 0; i < nameList.Length; i++)
                nameList[i] = nameList[i].Trim();
            ModTheMewCore.SearchForCatNames(nameList);
        });

        // mew.console(command) — execute a debug console command via keystroke injection
        mew["console"] = (Action<string>)(cmd =>
            GameInput.ExecuteConsoleCommand(cmd));

        // mew.events table for registering callbacks
        var events = new Table(_lua);
        mew["events"] = events;

        // mew.events.on(eventName, callback) — register a Lua callback
        events["on"] = (Action<string, Closure>)((name, fn) =>
        {
            if (!_eventCallbacks.ContainsKey(name))
                _eventCallbacks[name] = new List<Closure>();
            _eventCallbacks[name].Add(fn);
            ModTheMewCore.Log($"[Lua] Registered callback for event '{name}'");
        });

        // mew.dumpMem(address, size) — hex dump of memory region
        mew["dumpMem"] = (Action<long, int>)((addr, size) =>
        {
            unsafe
            {
                byte* p = (byte*)(nint)addr;
                for (int row = 0; row < size; row += 16)
                {
                    string hex = $"0x{addr + row:X}: ";
                    string ascii = " |";
                    for (int col = 0; col < 16 && row + col < size; col++)
                    {
                        byte b = p[row + col];
                        hex += $"{b:X2} ";
                        ascii += (b >= 0x20 && b < 0x7F) ? (char)b : '.';
                    }
                    ModTheMewCore.Log($"[dump] {hex}{ascii}|");
                }
            }
        });

        // mew.readGString(address) — read a glaiel::string from memory
        mew["readGString"] = (Func<long, string>)(addr =>
            GameData.ReadGString((nint)addr));

        // mew.readWString(address) — read a glaiel::wstring from memory
        mew["readWString"] = (Func<long, string>)(addr =>
            GameData.ReadWString((nint)addr));

        // ── Cat Database API ──────────────────────────────────────────
        var cats = new Table(_lua);
        mew["cats"] = cats;

        // Helper: build a cat table from CatInfo (LZ4-decompressed v19 save data)
        Func<CatDatabase.CatInfo, Table> makeCatTable = (CatDatabase.CatInfo cat) =>
        {
            var cd = CatInfoToCatData(cat);
            var t = new Table(_lua);
            t["id"] = cd.id; t["name"] = cd.name; t["sprite"] = cd.sprite;
            t["color"] = cd.colorScheme; t["collar"] = cd.className;
            t["className"] = cd.className; t["level"] = cd.level;
            t["gender"] = cd.gender; t["lifestage"] = cd.lifestage;
            t["flags"] = (double)cd.flags;
            t["isRetired"] = cd.isRetired; t["isDead"] = cd.isDead;
            t["isDonated"] = cd.isDonated; t["isTrashed"] = cd.isTrashed;
            t["onAdventure"] = cd.onAdventure; t["isVsEligible"] = cd.isVsEligible;
            t["birthday"] = (double)cd.birthday; t["coi"] = cd.coi; t["voice"] = cd.voice;
            t["blobSize"] = cd.blobSize;
            t["str"] = cd.str; t["dex"] = cd.dex; t["con"] = cd.con;
            t["int"] = cd.@int; t["spd"] = cd.spd; t["cha"] = cd.cha; t["lck"] = cd.lck;
            t["totalStats"] = cd.totalStats;
            t["attack"] = cd.attack;
            t["spell0"] = cd.spell0; t["spell1"] = cd.spell1;
            t["spell2"] = cd.spell2; t["spell3"] = cd.spell3;
            t["passive0"] = cd.passive0; t["passive1"] = cd.passive1;
            t["disorder0"] = cd.disorder0; t["disorder1"] = cd.disorder1;
            t["spellCount"] = cd.spellCount; t["passiveCount"] = cd.passiveCount;
            var eqTable = new Table(_lua);
            foreach (var kv in cd.equipment) eqTable[kv.Key] = kv.Value;
            t["equipment"] = eqTable;
            return t;
        };

        // mew.cats.list() — all cats from save file
        cats["list"] = (Func<Table>)(() =>
        {
            var result = new Table(_lua);
            var catList = CatDatabase.ReadCats();
            for (int i = 0; i < catList.Count; i++)
                result[i + 1] = makeCatTable(catList[i]);
            return result;
        });

        // mew.cats.retired() — living, retired, non-donated cats eligible for VS mode
        cats["retired"] = (Func<Table>)(() =>
        {
            var result = new Table(_lua);
            var catList = CatDatabase.ReadRetiredCats();
            for (int i = 0; i < catList.Count; i++)
                result[i + 1] = makeCatTable(catList[i]);
            return result;
        });

        // mew.cats.count() — number of cats
        cats["count"] = (Func<int>)(() => CatDatabase.ReadCats().Count);

        // mew.cats.get(id) — get a specific cat by save ID
        cats["get"] = (Func<int, Table?>)((id) =>
        {
            foreach (var cat in CatDatabase.ReadCats())
                if (cat.Id == id) return makeCatTable(cat);
            return null;
        });

        // mew.cats.byName(name) — find cat by name
        cats["byName"] = (Func<string, Table?>)((name) =>
        {
            foreach (var cat in CatDatabase.ReadCats())
                if (cat.Name == name) return makeCatTable(cat);
            return null;
        });

        // mew.cats.savePath() — returns the save file path
        cats["savePath"] = (Func<string?>)(() => CatDatabase.FindSavePath());

        // mew.cats.rawBlobHex(catId) — read raw LZ4-decompressed v19 CatData blob as uppercase hex (or nil)
        cats["rawBlobHex"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            if (args.Count < 1 || args[0].IsNil())
                return DynValue.Nil;
            int catId = (int)ParseLuaU64(args[0], 0);
            if (catId <= 0)
                return DynValue.Nil;
            byte[]? raw = CatDatabase.ReadCatRawBlob(catId, out string _);
            return raw != null && raw.Length > 0 ? DynValue.NewString(Convert.ToHexString(raw)) : DynValue.Nil;
        });

        // ── Game State API ──────────────────────────────────────────
        var game = new Table(_lua);
        mew["game"] = game;

        // mew.game.properties() — read all game properties
        game["properties"] = (Func<Table>)(() =>
        {
            var result = new Table(_lua);
            var props = CatDatabase.ReadProperties();
            foreach (var kv in props)
                result[kv.Key] = kv.Value;
            return result;
        });

        // mew.game.inventory() — TODO: implement inventory reading

        // mew.cmd(command) — execute a console command directly (bypasses console UI!)
        mew["cmd"] = (Action<string>)((command) =>
        {
            bool ok = CombatHooks.ExecuteCommand(command);
            if (!ok) ModTheMewCore.Log("[Lua] mew.cmd failed — type any console command first to capture context");
        });

        // mew.cmdReady() — true if mew.cmd() is armed (console context captured)
        mew["cmdReady"] = (Func<bool>)(() => CombatHooks.IsCommandReady);

        // mew.delayCmd(command, seconds) — execute a command after a delay
        mew["delayCmd"] = (Action<string, int>)((command, seconds) =>
        {
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                System.Threading.Thread.Sleep(seconds * 1000);
                CombatHooks.ExecuteCommand(command);
            });
        });

        // mew.scanCombat(names) — scan heap for combat Character structs by name
        mew["scanCombat"] = (Action<string>)((names) =>
        {
            var nameList = names.Split(',');
            for (int i = 0; i < nameList.Length; i++)
                nameList[i] = nameList[i].Trim();
            ModTheMewCore.Log($"[Lua] Scanning for combat characters: {string.Join(", ", nameList)}");
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
                CombatHooks.ScanHeapForCombatCharsByName(nameList));
        });

        // ── Combat API (live proxy objects — read/write to game memory) ──
        var combat = new Table(_lua);
        mew["combat"] = combat;

        // Helper: build a fighter table from a CombatCharProxy + live Character*
        Func<nint, CombatCharProxy, Table> makeFighterTable = (nint addr, CombatCharProxy p) =>
        {
            var t = new Table(_lua);
            t["name"] = p.name; t["ptr"] = p.ptr;
            t["hp"] = p.hp; t["maxHp"] = p.maxHp;
            t["barrierHp"] = p.barrierHp; t["lives"] = p.lives;
            t["isDead"] = p.isDead; t["isPlayer"] = p.isPlayer;
            t["type"] = p.type; t["isEnemy"] = p.isEnemy;
            t["isCat"] = p.isCat; t["isObject"] = p.isObject;
            t["isStatic"] = p.isStatic; t["isRealCombatant"] = p.isRealCombatant;
            t["faction"] = SyncEngine.GetFaction(addr);
            if (SyncEngine.TryGetTile(addr, out int tx, out int ty))
            {
                t["tileX"] = tx; t["tileY"] = ty;
            }
            if (SyncEngine.TryGetFacing(addr, out int fx, out int fy))
            {
                t["facingX"] = fx; t["facingY"] = fy;
            }
            t["str"] = p.str; t["dex"] = p.dex; t["con"] = p.con;
            t["int"] = p.@int; t["spd"] = p.spd; t["cha"] = p.cha; t["lck"] = p.lck;
            t["buffedStr"] = p.buffedStr; t["buffedDex"] = p.buffedDex;
            t["buffedCon"] = p.buffedCon; t["buffedInt"] = p.buffedInt;
            t["buffedSpd"] = p.buffedSpd;
            t["baseMovement"] = p.baseMovement; t["initiative"] = p.initiative;
            t["manaRegen"] = p.manaRegen; t["hpRegen"] = p.hpRegen;
            t["maxMana"] = p.maxMana; t["critChance"] = p.critChance;
            t["isChampion"] = p.isChampion; t["isElite"] = p.isElite;
            return t;
        };

        // mew.combat.all() — snapshot all cached non-object combatants (ordered)
        combat["all"] = (Func<Table>)(() =>
        {
            var result = new Table(_lua);
            int idx = 1;
            foreach (nint addr in CombatHooks.GetOrderedFighterAddresses())
            {
                var p = new CombatCharProxy(addr);
                if (p.IsValid && p.isRealCombatant) result[idx++] = makeFighterTable(addr, p);
            }
            return result;
        });

        // mew.combat.count() — number of cached real combatants
        combat["count"] = (Func<int>)(() =>
        {
            int n = 0;
            foreach (nint addr in CombatHooks.GetOrderedFighterAddresses())
            {
                var p = new CombatCharProxy(addr);
                if (p.IsValid && p.isRealCombatant) n++;
            }
            return n;
        });

        // mew.combat.players() — only player cats
        combat["players"] = (Func<Table>)(() =>
        {
            var result = new Table(_lua);
            int idx = 1;
            foreach (nint addr in CombatHooks.GetOrderedFighterAddresses())
            {
                var p = new CombatCharProxy(addr);
                if (p.IsValid && p.isPlayer) result[idx++] = makeFighterTable(addr, p);
            }
            return result;
        });

        // mew.combat.enemies() — only enemies
        combat["enemies"] = (Func<Table>)(() =>
        {
            var result = new Table(_lua);
            int idx = 1;
            foreach (nint addr in CombatHooks.GetOrderedFighterAddresses())
            {
                var p = new CombatCharProxy(addr);
                if (p.IsValid && p.isEnemy) result[idx++] = makeFighterTable(addr, p);
            }
            return result;
        });

        // mew.combat.get(nameOrHexPtr) — snapshot a specific fighter
        combat["get"] = (Func<string, Table?>)((name) =>
        {
            var addr = CombatHooks.ResolveFighterPtr(name);
            if (addr == 0) return null;
            var p = new CombatCharProxy(addr);
            return p.IsValid ? makeFighterTable(addr, p) : null;
        });

        // ── Combat Write API ────────────────────────────────────────
        // mew.combat.setHp(nameOrPtr, value)
        combat["setHp"] = (Action<string, int>)((name, val) =>
        {
            var addr = CombatHooks.ResolveFighterPtr(name);
            if (addr != 0) new CombatCharProxy(addr).hp = val;
        });

        // mew.combat.setMaxHp(nameOrPtr, value)
        combat["setMaxHp"] = (Action<string, int>)((name, val) =>
        {
            var addr = CombatHooks.ResolveFighterPtr(name);
            if (addr != 0) new CombatCharProxy(addr).maxHp = val;
        });

        // mew.combat.setStat(nameOrPtr, stat, value) — stat is "str"/"dex"/"con"/etc
        combat["setStat"] = (Action<string, string, int>)((name, stat, val) =>
        {
            var addr = CombatHooks.ResolveFighterPtr(name);
            if (addr == 0) return;
            var p = new CombatCharProxy(addr);
            switch (stat.ToLower())
            {
                case "str": p.str = val; break;
                case "dex": p.dex = val; break;
                case "con": p.con = val; break;
                case "int": p.@int = val; break;
                case "spd": p.spd = val; break;
                case "cha": p.cha = val; break;
                case "lck": p.lck = val; break;
            }
        });

        // mew.combat.heal(nameOrPtr, amount)
        combat["heal"] = (Action<string, int>)((name, amount) =>
        {
            var addr = CombatHooks.ResolveFighterPtr(name);
            if (addr != 0) new CombatCharProxy(addr).heal(amount);
        });

        // mew.combat.damage(nameOrPtr, amount)
        combat["damage"] = (Action<string, int>)((name, amount) =>
        {
            var addr = CombatHooks.ResolveFighterPtr(name);
            if (addr != 0) new CombatCharProxy(addr).damage(amount);
        });

        // mew.combat.kill(nameOrPtr)
        combat["kill"] = (Action<string>)((name) =>
        {
            var addr = CombatHooks.ResolveFighterPtr(name);
            if (addr != 0) new CombatCharProxy(addr).kill();
        });

        // mew.combat.revive(nameOrPtr, hp?)
        combat["revive"] = (Action<string, int>)((name, hp) =>
        {
            var addr = CombatHooks.ResolveFighterPtr(name);
            if (addr != 0) new CombatCharProxy(addr).revive(hp);
        });

        // mew.combat.activeFighter() — who is currently acting
        combat["activeFighter"] = (Func<string>)(() =>
            string.IsNullOrEmpty(VsHooks.ActiveTurnTaker) ? CombatHooks.LastActiveFighterName : VsHooks.ActiveTurnTaker);

        // mew.combat.inspect([nameOrHexPtr]) — deep Character*, CatData*, Ability, and Entity ECS Component* inspection
        combat["inspect"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            nint targetPtr;
            if (args.Count >= 1 && args[0].Type != DataType.Nil && args[0].Type != DataType.Void)
            {
                string spec = args[0].CastToString();
                targetPtr = CombatHooks.ResolveFighterPtr(spec);
            }
            else
            {
                targetPtr = VsHooks.ActiveTurnCharPtr != 0
                    ? VsHooks.ActiveTurnCharPtr
                    : CombatHooks.ResolveFighterPtr(VsHooks.ActiveTurnTaker);
            }

            if (targetPtr == 0) return DynValue.Nil;
            var insp = CombatHooks.InspectCharacter((IntPtr)targetPtr);
            if (insp == null) return DynValue.Nil;

            return DynValue.NewTable(BuildInspectionTable(_lua, insp));
        });

        // mew.combat.recomputeStats(nameOrPtr) — force stat recalc after writes
        combat["recomputeStats"] = (Action<string>)((name) =>
        {
            var addr = CombatHooks.ResolveFighterPtr(name);
            if (addr != 0) CombatHooks.RecomputeStats(addr);
        });

        // mew.combat.tile(nameOrPtr) -> {x, y}
        combat["tile"] = (Func<string, Table?>)((name) =>
        {
            nint addr = CombatHooks.ResolveFighterPtr(name);
            if (addr == 0 || !SyncEngine.TryGetTile(addr, out int tx, out int ty)) return null;
            var t = new Table(_lua);
            t["x"] = tx; t["y"] = ty;
            return t;
        });

        // mew.combat.facing(nameOrPtr) -> {x, y}
        combat["facing"] = (Func<string, Table?>)((name) =>
        {
            nint addr = CombatHooks.ResolveFighterPtr(name);
            if (addr == 0 || !SyncEngine.TryGetFacing(addr, out int fx, out int fy)) return null;
            var t = new Table(_lua);
            t["x"] = fx; t["y"] = fy;
            return t;
        });

        // mew.combat.setFacing(nameOrPtr, dx, dy)
        combat["setFacing"] = (Func<string, int, int, bool>)((name, dx, dy) =>
        {
            nint addr = CombatHooks.ResolveFighterPtr(name);
            return addr != 0 && SyncEngine.SetFacing(addr, dx, dy);
        });

        // mew.combat.faction(nameOrPtr) -> int (1=allies, 2=enemies, ...)
        combat["faction"] = (Func<string, int>)((name) =>
        {
            nint addr = CombatHooks.ResolveFighterPtr(name);
            return addr != 0 ? SyncEngine.GetFaction(addr) : -1;
        });

        // mew.combat.setFaction(nameOrPtr, faction)
        combat["setFaction"] = (Func<string, int, bool>)((name, faction) =>
        {
            nint addr = CombatHooks.ResolveFighterPtr(name);
            return addr != 0 && SyncEngine.SetFaction(addr, faction);
        });

        // mew.combat.moveUnit(nameOrPtr, x, y)
        combat["moveUnit"] = (Func<string, int, int, bool>)((name, x, y) =>
        {
            nint addr = CombatHooks.ResolveFighterPtr(name);
            return addr != 0 && CatSpawner.MoveUnit(addr, x, y);
        });

        // mew.combat.boardSize() -> {width, height} or nil
        combat["boardSize"] = (Func<Table?>)(() =>
        {
            if (!CatSpawner.TryGetBoardSize(out int w, out int h)) return null;
            var t = new Table(_lua);
            t["width"] = w; t["height"] = h;
            return t;
        });

        // mew.combat.canSpawn() -> bool, missingKey
        combat["canSpawn"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments _) =>
        {
            bool ok = CatSpawner.IsReady(out string missing);
            return DynValue.NewTuple(DynValue.NewBoolean(ok), DynValue.NewString(missing));
        });

        // mew.combat.spawnRetiredCat(catId, tileX, tileY [, faction=1, faceX=1, faceY=0, immediate=false])
        // Queues safely on the battle main thread by default; pass immediate=true only inside a combat hook.
        combat["spawnRetiredCat"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            int catId = (int)args[0].Number;
            int tx = (int)args[1].Number;
            int ty = (int)args[2].Number;
            int faction = args.Count >= 4 && args[3].Type == DataType.Number ? (int)args[3].Number : 1;
            int fx = args.Count >= 5 && args[4].Type == DataType.Number ? (int)args[4].Number : 1;
            int fy = args.Count >= 6 && args[5].Type == DataType.Number ? (int)args[5].Number : 0;
            bool immediate = args.Count >= 7 && args[6].Type == DataType.Boolean && args[6].Boolean;

            if (immediate)
            {
                var r = CatSpawner.SpawnRetiredCatOnMainThread(catId, tx, ty, faction, fx, fy);
                var tbl = new Table(_lua);
                tbl["ok"] = r.Ok;
                tbl["ptr"] = $"0x{r.CharPtr:X}";
                tbl["name"] = r.Name;
                tbl["tileX"] = r.TileX;
                tbl["tileY"] = r.TileY;
                tbl["faction"] = r.Faction;
                tbl["error"] = r.Error;
                return DynValue.NewTable(tbl);
            }

            VsHooks.EnqueueMainThread(() =>
            {
                var r = CatSpawner.SpawnRetiredCatOnMainThread(catId, tx, ty, faction, fx, fy);
                DispatchHookPostfixFresh("combat.catSpawned", ctx =>
                {
                    ctx["ok"] = r.Ok;
                    ctx["catId"] = catId;
                    ctx["ptr"] = $"0x{r.CharPtr:X}";
                    ctx["name"] = r.Name;
                    ctx["tileX"] = r.TileX;
                    ctx["tileY"] = r.TileY;
                    ctx["faction"] = r.Faction;
                    ctx["error"] = r.Error;
                });
            });
            return DynValue.NewBoolean(true);
        });

        // mew.combat.hookCounts() — diagnostic: how many times each hook fired
        combat["hookCounts"] = (Func<Table>)(() =>
        {
            var t = new Table(_lua);
            var counts = CombatHooks.GetHookCounts();
            t["activeFighter"] = counts.activeFighter;
            t["damage"] = counts.damage;
            t["statRecompute"] = counts.statRecompute;
            t["turnStart"] = counts.turnStart;
            return t;
        });

        // ── Live Combat Mutators & Queries (v0.11.0) ────────
        combat["applyStatus"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            if (args.Count < 2)
                return DynValue.NewTuple(DynValue.NewBoolean(false), DynValue.NewString("Expected (char, statusName [, stacks, sourceChar])"));
            nint targetPtr = CombatHooks.ResolveFighterPtr(args[0].CastToString() ?? "");
            string statusName = args[1].CastToString() ?? "";
            int stacks = args.Count >= 3 && args[2].Type == DataType.Number ? (int)args[2].Number : 1;
            nint srcPtr = args.Count >= 4 && !args[3].IsNil() ? CombatHooks.ResolveFighterPtr(args[3].CastToString() ?? "") : 0;
            bool ok = ModSdkExtensions.TryApplyStatus(targetPtr, statusName, stacks, srcPtr, out nint ptr, out string err);
            return DynValue.NewTuple(DynValue.NewBoolean(ok), DynValue.NewString(ok ? $"0x{ptr:X}" : err));
        });

        combat["removeStatus"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            if (args.Count < 2)
                return DynValue.NewTuple(DynValue.NewBoolean(false), DynValue.NewString("Expected (char, statusName [, stacks, removeIfZero])"));
            nint targetPtr = CombatHooks.ResolveFighterPtr(args[0].CastToString() ?? "");
            string statusName = args[1].CastToString() ?? "";
            int stacks = args.Count >= 3 && args[2].Type == DataType.Number ? (int)args[2].Number : 0;
            bool remZero = args.Count < 4 || args[3].IsNil() || (args[3].Type == DataType.Boolean ? args[3].Boolean : args[3].CastToBool());
            bool ok = ModSdkExtensions.TryRemoveStatus(targetPtr, statusName, stacks, remZero, out string err);
            return DynValue.NewTuple(DynValue.NewBoolean(ok), DynValue.NewString(err));
        });

        combat["hasStatus"] = (Func<string, string, bool>)((who, statusName) =>
        {
            nint ptr = CombatHooks.ResolveFighterPtr(who);
            return ptr != 0 && ModSdkExtensions.GetStatusStacks(ptr, statusName) > 0;
        });

        combat["statusStacks"] = (Func<string, string, int>)((who, statusName) =>
        {
            nint ptr = CombatHooks.ResolveFighterPtr(who);
            return ptr != 0 ? ModSdkExtensions.GetStatusStacks(ptr, statusName) : 0;
        });

        combat["addPassive"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            if (args.Count < 2)
                return DynValue.NewTuple(DynValue.NewBoolean(false), DynValue.NewString("Expected (char, passiveName [, level])"));
            nint targetPtr = CombatHooks.ResolveFighterPtr(args[0].CastToString() ?? "");
            string passiveName = args[1].CastToString() ?? "";
            int level = args.Count >= 3 && args[2].Type == DataType.Number ? (int)args[2].Number : 1;
            bool ok = ModSdkExtensions.TryAddPassive(targetPtr, passiveName, level, out nint ptr, out string err);
            return DynValue.NewTuple(DynValue.NewBoolean(ok), DynValue.NewString(ok ? $"0x{ptr:X}" : err));
        });

        combat["removePassive"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            if (args.Count < 2)
                return DynValue.NewTuple(DynValue.NewBoolean(false), DynValue.NewString("Expected (char, passiveName)"));
            nint targetPtr = CombatHooks.ResolveFighterPtr(args[0].CastToString() ?? "");
            string passiveName = args[1].CastToString() ?? "";
            bool ok = ModSdkExtensions.TryRemoveStatus(targetPtr, passiveName, 0, true, out string err);
            return DynValue.NewTuple(DynValue.NewBoolean(ok), DynValue.NewString(err));
        });

        combat["addGlobalPassive"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            if (args.Count < 1)
                return DynValue.NewTuple(DynValue.NewBoolean(false), DynValue.NewString("Expected (passiveName [, level])"));
            string passiveName = args[0].CastToString() ?? "";
            int level = args.Count >= 2 && args[1].Type == DataType.Number ? (int)args[1].Number : 1;
            bool ok = ModSdkExtensions.TryAddGlobalPassive(passiveName, level, out nint ptr, out string err);
            return DynValue.NewTuple(DynValue.NewBoolean(ok), DynValue.NewString(ok ? $"0x{ptr:X}" : err));
        });

        combat["addAbility"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            if (args.Count < 2)
                return DynValue.NewTuple(DynValue.NewBoolean(false), DynValue.NewString("Expected (char, abilityName [, level])"));
            nint targetPtr = CombatHooks.ResolveFighterPtr(args[0].CastToString() ?? "");
            string abName = args[1].CastToString() ?? "";
            int level = args.Count >= 3 && args[2].Type == DataType.Number ? (int)args[2].Number : 0;
            bool ok = ModSdkExtensions.TryAddAbility(targetPtr, abName, level, out nint ptr, out string err);
            return DynValue.NewTuple(DynValue.NewBoolean(ok), DynValue.NewString(ok ? $"0x{ptr:X}" : err));
        });

        combat["hasAbility"] = (Func<string, string, bool>)((who, abName) =>
        {
            nint ptr = CombatHooks.ResolveFighterPtr(who);
            return ptr != 0 && ModSdkExtensions.HasAbility(ptr, abName);
        });

        combat["abilities"] = (Func<string, Table>)((who) =>
        {
            var res = new Table(_lua);
            nint ptr = CombatHooks.ResolveFighterPtr(who);
            if (ptr == 0) return res;
            var list = ModSdkExtensions.GetAbilities(ptr);
            for (int i = 0; i < list.Count; i++) res[i + 1] = list[i];
            return res;
        });

        combat["mana"] = (Func<string, int>)(who => ModSdkExtensions.GetMana(CombatHooks.ResolveFighterPtr(who)));
        combat["setMana"] = (Func<string, int, bool>)((who, v) => ModSdkExtensions.SetMana(CombatHooks.ResolveFighterPtr(who), v));
        combat["maxMana"] = (Func<string, int>)(who => ModSdkExtensions.GetMaxMana(CombatHooks.ResolveFighterPtr(who)));
        combat["setMaxMana"] = (Func<string, int, bool>)((who, v) => ModSdkExtensions.SetMaxMana(CombatHooks.ResolveFighterPtr(who), v));
        combat["shield"] = (Func<string, int>)(who => ModSdkExtensions.GetShield(CombatHooks.ResolveFighterPtr(who)));
        combat["setShield"] = (Func<string, int, bool>)((who, v) => ModSdkExtensions.SetShield(CombatHooks.ResolveFighterPtr(who), v));
        combat["divineShield"] = (Func<string, int>)(who => ModSdkExtensions.GetDivineShield(CombatHooks.ResolveFighterPtr(who)));
        combat["setDivineShield"] = (Func<string, int, bool>)((who, v) => ModSdkExtensions.SetDivineShield(CombatHooks.ResolveFighterPtr(who), v));
        combat["movePoints"] = (Func<string, int>)(who => ModSdkExtensions.GetMovePoints(CombatHooks.ResolveFighterPtr(who)));
        combat["setMovePoints"] = (Func<string, int, bool>)((who, v) => ModSdkExtensions.SetMovePoints(CombatHooks.ResolveFighterPtr(who), v));
        combat["actPoints"] = (Func<string, int>)(who => ModSdkExtensions.GetActPoints(CombatHooks.ResolveFighterPtr(who)));
        combat["setActPoints"] = (Func<string, int, bool>)((who, v) => ModSdkExtensions.SetActPoints(CombatHooks.ResolveFighterPtr(who), v));

        combat["spawnUnit"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            if (args.Count < 3)
                return DynValue.NewTuple(DynValue.NewBoolean(false), DynValue.NewString("Expected (defName, tileX, tileY [, faction])"));
            string defName = args[0].CastToString() ?? "";
            int x = (int)args[1].Number;
            int y = (int)args[2].Number;
            int faction = args.Count >= 4 && args[3].Type == DataType.Number ? (int)args[3].Number : 2;
            bool ok = ModSdkExtensions.TrySpawnUnit(defName, x, y, faction, out nint ptr, out string err);
            return DynValue.NewTuple(DynValue.NewBoolean(ok), DynValue.NewString(ok ? $"0x{ptr:X}" : err));
        });

        combat["spawnTile"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            if (args.Count < 3)
                return DynValue.NewTuple(DynValue.NewBoolean(false), DynValue.NewString("Expected (tileName, tileX, tileY)"));
            string tileName = args[0].CastToString() ?? "";
            int x = (int)args[1].Number;
            int y = (int)args[2].Number;
            bool ok = ModSdkExtensions.TrySpawnTile(tileName, x, y, out nint ptr, out string err);
            return DynValue.NewTuple(DynValue.NewBoolean(ok), DynValue.NewString(ok ? $"0x{ptr:X}" : err));
        });

        combat["unitAt"] = (Func<int, int, Table?>)((x, y) =>
        {
            nint addr = ModSdkExtensions.FindUnitAt(x, y);
            if (addr == 0) return null;
            var p = new CombatCharProxy(addr);
            return p.IsValid ? makeFighterTable(addr, p) : null;
        });

        combat["unitsInRadius"] = (Func<int, int, int, Table>)((x, y, radius) =>
        {
            var res = new Table(_lua);
            var addrs = ModSdkExtensions.FindUnitsInRadius(x, y, radius);
            int idx = 1;
            for (int i = 0; i < addrs.Count; i++)
            {
                var p = new CombatCharProxy(addrs[i]);
                if (p.IsValid) res[idx++] = makeFighterTable(addrs[i], p);
            }
            return res;
        });

        combat["combatSpeed"] = (Func<double>)(() => ModSdkExtensions.GetCombatSpeed());
        combat["setCombatSpeed"] = (Func<double, bool>)(mult => ModSdkExtensions.SetCombatSpeed(mult));

        // ── World State API ──────────────────────────────────────────
        var world = new Table(_lua);
        mew["world"] = world;

        // mew.world.currentDay() — days since start of run
        world["currentDay"] = (Func<long>)(() =>
        {
            nint dir = ModTheMewCore.CapturedDirector;
            if (dir == 0 || !ModTheMewCore.IsReadablePub(dir + 1408, 8)) return -1;
            return *(long*)(dir + 1408);
        });

        // mew.world.isInCombat() — true if fighters are cached
        world["isInCombat"] = (Func<bool>)(() =>
            CombatHooks.GetActiveFighterAddresses().Count > 0);

        // mew.world.directorPtr() — hex address of MewDirector
        world["directorPtr"] = (Func<string>)(() =>
        {
            nint dir = ModTheMewCore.CapturedDirector;
            return dir != 0 ? $"0x{dir:X}" : "nil";
        });

        // mew.world.readInt(offset) — read int32 from MewDirector+offset
        world["readInt"] = (Func<int, int>)((offset) =>
        {
            nint dir = ModTheMewCore.CapturedDirector;
            if (dir == 0 || !ModTheMewCore.IsReadablePub(dir + offset, 4)) return 0;
            return *(int*)(dir + offset);
        });

        // mew.world.gamePhase() — game phase enum
        world["gamePhase"] = (Func<int>)(() => LiveGameState.GamePhase);
        // mew.world.chapterNum() — current chapter/difficulty
        world["chapterNum"] = (Func<int>)(() => LiveGameState.ChapterNum);
        // mew.world.chapterName() — map identifier
        world["chapterName"] = (Func<string>)(() => LiveGameState.ChapterName);
        // mew.world.combatType() — 0=none, 1=battle, 2=houseboss, 3=event
        world["combatType"] = (Func<int>)(() => LiveGameState.CombatType);
        world["difficulty"] = (Func<int>)(() => ModSdkExtensions.GetWorldDifficulty());
        world["setDifficulty"] = (Func<int, bool>)(v => ModSdkExtensions.SetWorldDifficulty(v));
        world["act"] = (Func<int>)(() => ModSdkExtensions.GetWorldAct());
        world["isHouseBoss"] = (Func<bool>)(() => ModSdkExtensions.IsHouseBoss());
        world["isProductionSave"] = (Func<bool>)(() => ModSdkExtensions.IsProductionSave());
        world["elapsedMs"] = (Func<double>)(() => (double)ModSdkExtensions.ElapsedMs);
        world["frameCount"] = (Func<double>)(() => (double)ModSdkExtensions.FrameCount);

        // ── House Economy, Cattery & Breeding API (mew.house) ────────
        var houseTbl = new Table(_lua);
        mew["house"] = houseTbl;
        houseTbl["isAvailable"] = (Func<bool>)(() => ModSdkExtensions.IsHouseInventoryAvailable);
        houseTbl["gold"] = (Func<int>)(() => ModSdkExtensions.GetHouseGold());
        houseTbl["setGold"] = (Func<int, bool>)(v => ModSdkExtensions.SetHouseGold(v));
        houseTbl["addGold"] = (Func<int, int>)(delta =>
        {
            int next = Math.Max(0, ModSdkExtensions.GetHouseGold() + delta);
            ModSdkExtensions.SetHouseGold(next);
            return ModSdkExtensions.GetHouseGold();
        });
        houseTbl["food"] = (Func<int>)(() => ModSdkExtensions.GetHouseFood());
        houseTbl["setFood"] = (Func<int, bool>)(v => ModSdkExtensions.SetHouseFood(v));
        houseTbl["addFood"] = (Func<int, int>)(delta =>
        {
            int next = Math.Max(0, ModSdkExtensions.GetHouseFood() + delta);
            ModSdkExtensions.SetHouseFood(next);
            return ModSdkExtensions.GetHouseFood();
        });
        houseTbl["blankCollars"] = (Func<int>)(() => ModSdkExtensions.GetBlankCollars());
        houseTbl["setBlankCollars"] = (Func<int, bool>)(v => ModSdkExtensions.SetBlankCollars(v));
        houseTbl["storageUpgrades"] = (Func<int>)(() => ModSdkExtensions.GetStorageUpgrades());
        houseTbl["cats"] = (Func<Table>)(() =>
        {
            var res = new Table(_lua);
            var list = LiveGameState.ReadAllCatsLive();
            for (int i = 0; i < list.Count; i++)
            {
                var c = list[i];
                var extras = ModSdkExtensions.ReadCatBreedingExtras(c.CharPtr);
                var row = new Table(_lua);
                row["catId"] = (double)c.CatId;
                row["name"] = c.Name;
                row["gender"] = c.Gender;
                row["level"] = c.Level;
                row["className"] = c.ClassName;
                row["hp"] = c.Hp;
                row["isDead"] = c.IsDead;
                row["isRetired"] = c.IsRetired;
                row["isDonated"] = c.IsDonated;
                row["onAdventure"] = c.OnAdventure;
                row["state"] = LiveGameState.GetStateName(c.Flags);
                row["flags"] = (double)c.Flags;
                row["noBreed"] = extras.noBreed;
                row["fertility"] = c.Fertility;
                row["inbreeding"] = c.Inbreeding;
                row["libido"] = extras.libido;
                row["sexuality"] = extras.sexuality;
                row["aggression"] = extras.aggression;
                row["attack"] = c.Attack;
                row["spell0"] = c.Spell0; row["spell1"] = c.Spell1;
                row["spell2"] = c.Spell2; row["spell3"] = c.Spell3;
                row["passive0"] = c.Passive0; row["passive1"] = c.Passive1;
                row["disorder0"] = c.Disorder0; row["disorder1"] = c.Disorder1;
                string[] statNames = { "str", "dex", "con", "int", "spd", "cha", "lck" };
                for (int j = 0; j < 7; j++)
                    row[statNames[j]] = c.BaseStats[j] + c.BonusStats[j] + c.InjuryStats[j];
                row["ptr"] = $"0x{c.CharPtr:X}";
                res[i + 1] = row;
            }
            return res;
        });
        houseTbl["setNoBreed"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            if (args.Count < 2)
                return DynValue.NewTuple(DynValue.NewBoolean(false), DynValue.NewString("Expected (catId, blocked)"));
            long catId = (long)args[0].Number;
            bool blocked = args[1].Type == DataType.Boolean ? args[1].Boolean : args[1].CastToBool();
            bool ok = ModSdkExtensions.TrySetCatNoBreed(catId, blocked, out string msg);
            return DynValue.NewTuple(DynValue.NewBoolean(ok), DynValue.NewString(msg));
        });
        houseTbl["passDay"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments _) =>
        {
            bool ok = ModSdkExtensions.TryTriggerHousePassDay(out string msg);
            return DynValue.NewTuple(DynValue.NewBoolean(ok), DynValue.NewString(msg));
        });
        houseTbl["state"] = (Func<Table>)(() =>
        {
            var t = new Table(_lua);
            t["available"] = ModSdkExtensions.IsHouseInventoryAvailable;
            t["scene"] = InGameMenu.ActiveScene;
            t["day"] = (double)LiveGameState.CurrentDay;
            t["gold"] = ModSdkExtensions.GetHouseGold();
            t["food"] = ModSdkExtensions.GetHouseFood();
            t["blankCollars"] = ModSdkExtensions.GetBlankCollars();
            t["storageUpgrades"] = ModSdkExtensions.GetStorageUpgrades();
            t["housePtr"] = $"0x{InGameMenu.CachedHousePtr:X}";
            t["inventoryPtr"] = $"0x{ModSdkExtensions.CapturedHouseInventory:X}";
            t["furnitureGridPtr"] = $"0x{ModSdkExtensions.CapturedFurnitureGrid:X}";
            return t;
        });

        // ── Main-Thread Timers & Frame Clock API (mew.timers) ────────
        var timersTbl = new Table(_lua);
        mew["timers"] = timersTbl;
        timersTbl["after"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            if (args.Count < 2 || args[1].Type != DataType.Function) return DynValue.NewNumber(0);
            long ms = (long)Math.Max(0, args[0].Number);
            return DynValue.NewNumber(ModSdkExtensions.RegisterTimer(ms, repeating: false, args[1].Function));
        });
        timersTbl["every"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            if (args.Count < 2 || args[1].Type != DataType.Function) return DynValue.NewNumber(0);
            long ms = (long)Math.Max(16, args[0].Number);
            return DynValue.NewNumber(ModSdkExtensions.RegisterTimer(ms, repeating: true, args[1].Function));
        });
        timersTbl["nextTick"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            if (args.Count < 1 || args[0].Type != DataType.Function) return DynValue.NewNumber(0);
            return DynValue.NewNumber(ModSdkExtensions.RegisterTimer(0, repeating: false, args[0].Function));
        });
        timersTbl["cancel"] = (Func<int, bool>)(id => ModSdkExtensions.CancelTimer(id));
        timersTbl["count"] = (Func<int>)(() => ModSdkExtensions.ActiveTimerCount);
        timersTbl["nowMs"] = (Func<double>)(() => (double)ModSdkExtensions.ElapsedMs);
        timersTbl["frameCount"] = (Func<double>)(() => (double)ModSdkExtensions.FrameCount);

        // ── Live Cats API (from CatDB in memory) ────────────────────
        var liveCats = new Table(_lua);
        mew["liveCats"] = liveCats;

        // mew.liveCats.list() — all cats from live game memory
        liveCats["list"] = (Func<Table>)(() =>
        {
            var result = new Table(_lua);
            var cats2 = LiveGameState.ReadAllCatsLive();
            for (int i = 0; i < cats2.Count; i++)
            {
                var c = cats2[i];
                var t = new Table(_lua);
                t["catId"] = (double)c.CatId;
                t["name"] = c.Name;
                t["gender"] = c.Gender;
                t["level"] = c.Level;
                t["className"] = c.ClassName;
                t["hp"] = c.Hp;
                t["isDead"] = c.IsDead;
                t["isRetired"] = c.IsRetired;
                t["isDonated"] = c.IsDonated;
                t["onAdventure"] = c.OnAdventure;
                t["attack"] = c.Attack;
                t["spell0"] = c.Spell0; t["spell1"] = c.Spell1;
                t["spell2"] = c.Spell2; t["spell3"] = c.Spell3;
                t["passive0"] = c.Passive0; t["passive1"] = c.Passive1;
                t["disorder0"] = c.Disorder0; t["disorder1"] = c.Disorder1;
                t["state"] = LiveGameState.GetStateName(c.Flags);
                t["lifestage"] = c.Lifestage;
                t["birthDay"] = (double)c.BirthDay;
                t["fertility"] = c.Fertility;
                t["inbreeding"] = c.Inbreeding;
                // Stats
                string[] statNames = {"str","dex","con","int","spd","cha","lck"};
                for (int j = 0; j < 7; j++)
                {
                    t[statNames[j]] = c.BaseStats[j];
                    t["bonus_" + statNames[j]] = c.BonusStats[j];
                    t["injury_" + statNames[j]] = c.InjuryStats[j];
                    t["total_" + statNames[j]] = c.BaseStats[j] + c.BonusStats[j] + c.InjuryStats[j];
                }
                t["ptr"] = $"0x{c.CharPtr:X}";
                result[i + 1] = t;
            }
            return result;
        });

        // mew.liveCats.applyPrestigeBoost(catId, statNameOrIdx [, delta]) -> ok, detail, backupPath
        liveCats["applyPrestigeBoost"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            if (args.Count < 2)
                return DynValue.NewTuple(DynValue.NewBoolean(false), DynValue.NewString("Expected (catId, statNameOrIdx [, delta])"), DynValue.NewString(""));
            long catId = (long)args[0].Number;
            int statIdx = args[1].Type == DataType.Number ? (int)args[1].Number : LiveGameState.ParseStatIndex(args[1].CastToString());
            int delta = args.Count >= 3 && args[2].Type == DataType.Number ? (int)args[2].Number : 1;
            bool ok = LiveGameState.ApplyPrestigeStatBoost(catId, statIdx, delta, out string detail, out string backupPath);
            return DynValue.NewTuple(DynValue.NewBoolean(ok), DynValue.NewString(detail), DynValue.NewString(backupPath));
        });

        // mew.liveCats.clearInjuryStat(catId, statNameOrIdx) -> ok, detail, backupPath
        liveCats["clearInjuryStat"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            if (args.Count < 2)
                return DynValue.NewTuple(DynValue.NewBoolean(false), DynValue.NewString("Expected (catId, statNameOrIdx)"), DynValue.NewString(""));
            long catId = (long)args[0].Number;
            int statIdx = args[1].Type == DataType.Number ? (int)args[1].Number : LiveGameState.ParseStatIndex(args[1].CastToString());
            bool ok = LiveGameState.ClearOneInjuryStat(catId, statIdx, out string detail, out string backupPath);
            return DynValue.NewTuple(DynValue.NewBoolean(ok), DynValue.NewString(detail), DynValue.NewString(backupPath));
        });

        // ── Game Control API (drive the game programmatically) ────────
        var ctrl = new Table(_lua);
        mew["ctrl"] = ctrl;

        // Console command wrappers
        ctrl["console"] = (Action<string>)(cmd => GameControl.Console(cmd));
        ctrl["consoleWait"] = (Action<string, int>)((cmd, ms) => GameControl.ConsoleWait(cmd, ms));

        // Combat control
        ctrl["hp1"] = (Action)(() => GameControl.CombatSetHp1());
        ctrl["hp999"] = (Action)(() => GameControl.CombatSetHp999());

        // Economy
        ctrl["giveCoins"] = (Action<int>)(n => GameControl.GiveCoins(n));
        ctrl["giveFood"] = (Action<int>)(n => GameControl.GiveFood(n));
        ctrl["giveItem"] = (Action<string>)(s => GameControl.GiveItem(s));
        ctrl["giveItemSet"] = (Action<string>)(s => GameControl.GiveItemSet(s));
        ctrl["giveRandomItems"] = (Action)(() => GameControl.GiveRandomItems());

        // Game state
        ctrl["setDay"] = (Action<int>)(d => GameControl.SetDay(d));
        ctrl["skipTutorial"] = (Action)(() => GameControl.SkipTutorial());
        ctrl["softReset"] = (Action)(() => GameControl.SoftReset());
        ctrl["showDebug"] = (Action)(() => GameControl.ShowDebug());
        ctrl["hideDebug"] = (Action)(() => GameControl.HideDebug());

        // Progression
        ctrl["unlockAll"] = (Action)(() => GameControl.UnlockAll());
        ctrl["unlockAdventure"] = (Action)(() => GameControl.UnlockAdventure());
        ctrl["unlockClass"] = (Action<string>)(s => GameControl.UnlockClass(s));

        // Abilities
        ctrl["bind"] = (Action<string>)(s => GameControl.Bind(s));
        ctrl["bindPassive"] = (Action<string>)(s => GameControl.BindPassive(s));

        // Combat control
        ctrl["killAll"] = (Action)(() => GameControl.KillAll());
        ctrl["win"] = (Action)(() => GameControl.Win());
        ctrl["refreshTurn"] = (Action)(() => GameControl.RefreshTurn());
        ctrl["setSpeed"] = (Action<int>)(n => GameControl.SetSpeed(n));
        ctrl["aiTakeover"] = (Action)(() => GameControl.AITakeover());
        ctrl["spawnEnemy"] = (Action<string>)(s => GameControl.SpawnEnemy(s));
        ctrl["kill"] = (Action)(() => GameControl.Kill());

        // Macro system
        ctrl["macroRecord"] = (Action)(() => GameControl.MacroRecord());
        ctrl["macroStop"] = (Action)(() => GameControl.MacroStop());
        ctrl["macroRun"] = (Action)(() => GameControl.MacroRun());
        ctrl["macroPause"] = (Action)(() => GameControl.MacroPause());
        ctrl["replayTest"] = (Action)(() => GameControl.ReplayTest());
        ctrl["replayTestFast"] = (Action)(() => GameControl.ReplayTestFast());

        // Utility
        ctrl["clearEffects"] = (Action)(() => GameControl.ClearCatEffects());
        ctrl["refreshCombat"] = (Action)(() => GameControl.RefreshCombat());
        ctrl["currentDay"] = (Func<long>)(() => GameControl.GetCurrentDay());

        // ── Input API (mouse + keyboard) ─────────────────────────────
        var input = new Table(_lua);
        mew["input"] = input;

        // mew.input.click(x, y) — click at client pixel coordinates
        input["click"] = (Action<int, int>)((x, y) =>
        {
            GameInput.Click(x, y);
            ModTheMewCore.Log($"[Input] Click ({x}, {y})");
        });

        // mew.input.clickPct(xPct, yPct) — click at percentage of screen
        input["clickPct"] = (Action<double, double>)((x, y) =>
        {
            GameInput.ClickPercent(x, y);
            ModTheMewCore.Log($"[Input] ClickPct ({x:F2}, {y:F2})");
        });

        // mew.input.rightClick(x, y) — right-click at client coordinates
        input["rightClick"] = (Action<int, int>)((x, y) => GameInput.RightClick(x, y));

        // mew.input.key(name) — press a named key
        input["key"] = (Action<string>)((name) =>
        {
            switch (name.ToLower())
            {
                case "space": GameInput.PressSpace(); break;
                case "escape": case "esc": GameInput.PressEscape(); break;
                case "tab": GameInput.PressTab(); break;
                case "enter": case "return": GameInput.SendEnter(); break;
                case "1": GameInput.PressKey1(); break;
                case "2": GameInput.PressKey2(); break;
                case "3": GameInput.PressKey3(); break;
                case "4": GameInput.PressKey4(); break;
                case "5": GameInput.PressKey5(); break;
                default: ModTheMewCore.Log($"[Input] Unknown key: {name}"); break;
            }
        });

        // mew.input.screenSize() — returns client width, height
        input["screenSize"] = (Func<Table>)(() =>
        {
            var (w2, h2) = GameInput.GetClientSize();
            var t = new Table(_lua);
            t["width"] = w2;
            t["height"] = h2;
            return t;
        });

        // Event-driven Win32 hotkeys (`mew.input.onKey("Ctrl+Shift+D", fn)`)
        input["onKey"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            if (args.Count < 2 || args[1].Type != DataType.Function)
                return DynValue.NewTuple(DynValue.NewNumber(0), DynValue.NewString("Expected (spec, callback)"));
            string spec = args[0].CastToString() ?? "";
            int id = ModSdkExtensions.RegisterHotkey(spec, args[1].Function, out string err);
            return DynValue.NewTuple(DynValue.NewNumber(id), DynValue.NewString(err));
        });
        input["offKey"] = (Func<int, bool>)(id => ModSdkExtensions.UnregisterHotkey(id));
        input["isKeyDown"] = (Func<string, bool>)(spec => ModSdkExtensions.IsKeyDown(spec));
        input["listKeys"] = (Func<Table>)(() =>
        {
            var res = new Table(_lua);
            var list = ModSdkExtensions.ListHotkeys();
            for (int i = 0; i < list.Count; i++)
            {
                var row = new Table(_lua);
                row["id"] = list[i].id;
                row["spec"] = list[i].spec;
                row["owner"] = list[i].owner;
                res[i + 1] = row;
            }
            return res;
        });

        // mew.scanner table for memory scanning from Lua
        var scanner = new Table(_lua);
        mew["scanner"] = scanner;

        // mew.scanner.findString(target) — find string in .rdata
        scanner["findString"] = (Func<string, DynValue>)((target) =>
        {
            var section = Scanner.FindSection(ModTheMewCore.GameBase, ".rdata");
            if (section == null) return DynValue.Nil;
            var hits = Scanner.FindString(section.Value.Address, section.Value.Size, target);
            if (hits.Count == 0) return DynValue.Nil;
            return DynValue.NewNumber(hits[0]);
        });

        // ── Self-Healing Resolver API ────────────────────────────────
        var resolver = new Table(_lua);
        mew["resolver"] = resolver;

        resolver["status"] = (Func<Table>)(() =>
        {
            var result = new Table(_lua);
            foreach (var kv in GameResolver.Resolved)
            {
                var fn = kv.Value;
                var entry = new Table(_lua);
                entry["key"] = fn.Key;
                entry["method"] = fn.Method;
                entry["ok"] = fn.Ok;
                entry["rva"] = $"0x{fn.Rva:X}";
                entry["detail"] = fn.Detail;
                result[kv.Key] = entry;
            }
            return result;
        });

        resolver["get"] = (Func<string, Table?>)((key) =>
        {
            var fn = GameResolver.Get(key);
            if (fn == null) return null;
            var entry = new Table(_lua);
            entry["key"] = fn.Key;
            entry["method"] = fn.Method;
            entry["ok"] = fn.Ok;
            entry["rva"] = $"0x{fn.Rva:X}";
            entry["detail"] = fn.Detail;
            return entry;
        });

        // ── VS Arena, Human P2 & Diagnostics API (mew.vs) ────────────
        var vs = new Table(_lua);
        mew["vs"] = vs;
        vs["activeTurnTaker"] = (Func<string>)(() => VsHooks.ActiveTurnTaker);
        vs["activeIsPlayer"] = (Func<bool>)(() => VsHooks.ActiveIsPlayer);
        vs["counts"] = (Func<Table>)(() =>
        {
            var c = VsHooks.GetCounts();
            var t = new Table(_lua);
            t["beginTurn"] = c.begin;
            t["endTurn"] = c.end;
            t["ability"] = c.ability;
            t["enqueueAction"] = c.enqueue;
            t["canceled"] = c.canceled;
            return t;
        });

        vs["clearArena"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            bool preserve = args.Count >= 1 && args[0].Type == DataType.Boolean && args[0].Boolean;
            int removed = VsArena.ClearArena(preserve);
            return DynValue.NewNumber(removed);
        });
        vs["clear"] = vs["clearArena"];
        vs["isFrozen"] = (Func<bool>)(() => VsArena.IsMatchFrozen);
        vs["isClearedIdle"] = (Func<bool>)(() => VsArena.IsArenaClearedIdle);

        // Supports both mew.vs.startMatch(p1Ids, p2Ids [, mode [, arenaName]]) and mew.vs.startMatch(matchConfigTable [, arenaNameOrOpts])
        vs["startMatch"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            ulong[] p1;
            ulong[] p2;
            string mode = "hotseat";
            string? arenaName = null;

            if (args.Count >= 1 && args[0].Type == DataType.Table &&
                (!args[0].Table.Get("p1Ids").IsNil() || !args[0].Table.Get("p1Team").IsNil() ||
                 !args[0].Table.Get("p2Ids").IsNil() || !args[0].Table.Get("p2Team").IsNil()))
            {
                Table cfg = args[0].Table;
                DynValue p1Src = !cfg.Get("p1Ids").IsNil() ? cfg.Get("p1Ids") : cfg.Get("p1Team");
                DynValue p2Src = !cfg.Get("p2Ids").IsNil() ? cfg.Get("p2Ids") : cfg.Get("p2Team");
                p1 = ParseLuaSaveIdList(p1Src);
                p2 = ParseLuaSaveIdList(p2Src);
                if (cfg.Get("mode").Type == DataType.String)
                    mode = cfg.Get("mode").String;
                if (cfg.Get("arena").Type == DataType.String)
                    arenaName = cfg.Get("arena").String;
                else if (cfg.Get("arenaPreset").Type == DataType.String)
                    arenaName = cfg.Get("arenaPreset").String;

                if (args.Count >= 2)
                {
                    if (args[1].Type == DataType.String)
                        arenaName = args[1].String;
                    else if (args[1].Type == DataType.Table && args[1].Table.Get("arena").Type == DataType.String)
                        arenaName = args[1].Table.Get("arena").String;
                }
            }
            else
            {
                p1 = args.Count >= 1 ? ParseLuaSaveIdList(args[0]) : Array.Empty<ulong>();
                p2 = args.Count >= 2 ? ParseLuaSaveIdList(args[1]) : Array.Empty<ulong>();
                if (args.Count >= 3 && args[2].Type == DataType.String)
                    mode = args[2].String;
                if (args.Count >= 4 && args[3].Type == DataType.String)
                    arenaName = args[3].String;
            }

            bool ok = VsArena.StartMatch(p1, p2, mode, arenaPreset: arenaName);
            var st = VsArena.CurrentMatch;
            int spawnedTotal = st.P1Chars.Count + st.P2Chars.Count;
            return DynValue.NewTuple(DynValue.NewBoolean(ok), DynValue.NewNumber(spawnedTotal));
        });

        vs["listArenas"] = (Func<Table>)(() =>
        {
            var result = new Table(_lua);
            var ids = ArenaMapLoader.ListPresets();
            for (int i = 0; i < ids.Count; i++)
                result[i + 1] = ids[i];
            return result;
        });
        vs["setArena"] = (Func<string, bool>)(name => ArenaMapLoader.SetActivePreset(name));
        vs["getArena"] = (Func<string>)(() => ArenaMapLoader.ActivePresetName);
        vs["reloadArenas"] = (Func<int>)(() => ArenaMapLoader.ReloadArenas());
        vs["applyArena"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            string? name = args.Count >= 1 && args[0].Type == DataType.String ? args[0].String : ArenaMapLoader.ActivePresetName;
            ArenaMapLoader.TryFindActiveBoard(out nint boardPtr);
            var res = ArenaMapLoader.ApplyArenaLayout(boardPtr, name);
            var t = new Table(_lua);
            t["ok"] = res.Ok;
            t["preset"] = res.PresetId;
            t["arena"] = res.PresetId;
            t["boardWidth"] = res.BoardWidth;
            t["boardHeight"] = res.BoardHeight;
            t["propsCleared"] = res.PropsCleared;
            t["coverSpawned"] = res.CoverSpawned;
            t["summary"] = res.Summary;
            return DynValue.NewTable(t);
        });

        vs["rematch"] = (Func<bool>)(() => VsArena.Rematch());
        vs["reset"] = (Action)(() => VsArena.Reset());
        vs["state"] = (Func<Table>)(() =>
        {
            var st = VsArena.CurrentMatch;
            var t = new Table(_lua);
            t["active"] = st.Active;
            t["matchOver"] = st.MatchOver;
            t["isFrozen"] = VsArena.IsMatchFrozen;
            t["isClearedIdle"] = VsArena.IsArenaClearedIdle;
            t["shouldHaltTurns"] = VsArena.ShouldHaltTurns;
            t["mode"] = st.Mode;
            t["arenaPreset"] = st.ArenaPreset;
            t["arena"] = st.ArenaPreset;
            t["p1Count"] = st.P1Chars.Count;
            t["p2Count"] = st.P2Chars.Count;
            t["p1Alive"] = st.P1Alive;
            t["p2Alive"] = st.P2Alive;
            t["winnerTeam"] = st.WinnerTeam;
            t["roundCount"] = st.RoundCount;
            t["humanP2"] = VsArena.HumanP2Enabled;
            t["tournamentAi"] = VsArena.TournamentAiMode;
            t["autoEnd"] = VsArena.AutoEndBattleOnWin;
            t["localFaction"] = VsArena.LocalOwnedFaction;
            t["summary"] = VsArena.GetStateSummary();
            return t;
        });
        vs["setHumanP2"] = (Action<bool>)(enabled => VsArena.HumanP2Enabled = enabled);
        vs["setTournamentAi"] = (Action<bool>)(enabled => VsArena.TournamentAiMode = enabled);
        vs["setAutoEnd"] = (Action<bool>)(enabled => VsArena.AutoEndBattleOnWin = enabled);
        vs["triggerWin"] = (Func<bool>)(() => VsArena.TriggerCleanWin());
        vs["setPreventLoss"] = (Func<bool, bool>)(enabled => VsArena.SetPermanentPreventLoss(enabled));
        vs["refreshAbilityUi"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            if (args.Count < 1) return DynValue.NewBoolean(false);
            nint ptr = CombatHooks.ResolveFighterPtr(args[0].CastToString());
            bool keep = args.Count >= 2 && args[1].Type == DataType.Boolean && args[1].Boolean;
            return DynValue.NewBoolean(ptr != 0 && CatSpawner.RefreshAbilityUi(ptr, keep));
        });
        vs["findAbility"] = (Func<string, string, DynValue>)((charOrHex, gonName) =>
        {
            nint charPtr = CombatHooks.ResolveFighterPtr(charOrHex);
            if (charPtr == 0) return DynValue.Nil;
            nint abilPtr = CatSpawner.FindAbilityByName(charPtr, gonName);
            return abilPtr != 0 ? DynValue.NewString($"0x{abilPtr:X}") : DynValue.Nil;
        });
        vs["spawnFromBlob"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            var outTbl = new Table(_lua);
            if (args.Count < 4)
            {
                outTbl["ok"] = false;
                outTbl["error"] = "spawnFromBlob requires (blobHex, name, tileX, tileY [, faction, faceX, faceY])";
                return DynValue.NewTable(outTbl);
            }

            string hex = (args[0].CastToString() ?? "").Trim();
            if (hex.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) hex = hex.Substring(2);
            string catName = args[1].CastToString() ?? "RemoteCat";
            int tx = (int)args[2].Number;
            int ty = (int)args[3].Number;
            int faction = args.Count >= 5 && args[4].Type == DataType.Number ? (int)args[4].Number : 1;
            int fx = args.Count >= 6 && args[5].Type == DataType.Number ? (int)args[5].Number : (faction == 2 ? -1 : 1);
            int fy = args.Count >= 7 && args[6].Type == DataType.Number ? (int)args[6].Number : 0;

            byte[] rawBytes;
            try { rawBytes = Convert.FromHexString(hex); }
            catch (Exception ex)
            {
                outTbl["ok"] = false;
                outTbl["error"] = $"Invalid hex blob: {ex.Message}";
                return DynValue.NewTable(outTbl);
            }

            // Unwrap MTMC envelope automatically if caller passed a full VsTransport CatBlob frame
            int logId = 0;
            if (VsTransport.TryParseCatBlob(rawBytes, out ulong parsedSaveId, out string parsedName, out byte[] innerBlob))
            {
                rawBytes = innerBlob;
                logId = (int)parsedSaveId;
                if (!string.IsNullOrEmpty(parsedName)) catName = parsedName;
            }

            var sr = CatSpawner.SpawnCatFromRawBlobOnMainThread(rawBytes, catName, logId, tx, ty, faction, fx, fy);
            outTbl["ok"] = sr.Ok;
            outTbl["ptr"] = $"0x{sr.CharPtr:X}";
            outTbl["name"] = sr.Name;
            outTbl["tileX"] = sr.TileX;
            outTbl["tileY"] = sr.TileY;
            outTbl["faction"] = sr.Faction;
            outTbl["error"] = sr.Error;
            return DynValue.NewTable(outTbl);
        });

        // ── Hook Bus API (mew.hooks) ───────────────
        var hooks = new Table(_lua);
        mew["hooks"] = hooks;

        hooks["prefix"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            string ev = args[0].CastToString();
            Closure fn = args[1].Function;
            int pri = args.Count >= 3 && args[2].Type == DataType.Number ? (int)args[2].Number : EventBus.DefaultPriority;
            return DynValue.NewNumber(EventBus.Subscribe(ev, "prefix", fn, pri, ModRegistry.CurrentLoadingModId));
        });

        // Convenient alias matching docs/lua_types/mew.lua
        hooks["on"] = hooks["prefix"];

        hooks["postfix"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            string ev = args[0].CastToString();
            Closure fn = args[1].Function;
            int pri = args.Count >= 3 && args[2].Type == DataType.Number ? (int)args[2].Number : EventBus.DefaultPriority;
            return DynValue.NewNumber(EventBus.Subscribe(ev, "postfix", fn, pri, ModRegistry.CurrentLoadingModId));
        });

        hooks["off"] = (Func<int, bool>)(id => EventBus.Unsubscribe(id));

        hooks["nativeCount"] = (Func<int>)(() => CoreBridge.GetBootHookCount());

        hooks["phase5"] = (Func<Table>)(() =>
        {
            var c = Phase5Hooks.GetCounts();
            var t = new Table(_lua);
            t["installed"] = c.installed;
            t["damage"] = c.damage;
            t["applyStatus"] = c.applyStatus;
            t["removeStatus"] = c.removeStatus;
            t["die"] = c.die;
            t["corpsePop"] = c.corpsePop;
            t["spawn"] = c.spawn;
            t["fightEnd"] = c.fightEnd;
            t["meta"] = c.meta;
            t["canceled"] = c.canceled;
            t["lastScene"] = Phase5Hooks.LastSceneName;
            t["summary"] = Phase5Hooks.GetHookSummary();
            return t;
        });

        hooks["sdk"] = (Func<Table>)(() =>
        {
            var t = new Table(_lua);
            t["installed"] = ModSdkExtensions.InstalledCount;
            var arr = new Table(_lua);
            var names = ModSdkExtensions.InstalledHooks;
            for (int i = 0; i < names.Count; i++) arr[i + 1] = names[i];
            t["hooks"] = arr;
            return t;
        });

        hooks["nativeList"] = (Func<Table>)(() =>
        {
            var result = new Table(_lua);
            var nativeHooks = CoreBridge.GetBootHooks();
            for (int i = 0; i < nativeHooks.Count; i++)
            {
                var h = nativeHooks[i];
                var row = new Table(_lua);
                row["target"] = $"0x{h.Target:X}";
                row["detour"] = $"0x{h.Detour:X}";
                row["trampoline"] = $"0x{h.Trampoline:X}";
                row["priority"] = h.Priority;
                row["modId"] = h.ModId;
                row["targetName"] = h.TargetName;
                result[i + 1] = row;
            }
            return result;
        });

        hooks["emit"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            string ev = args[0].CastToString();
            Table ctx = args.Count >= 2 && args[1].Type == DataType.Table ? args[1].Table : new Table(_lua);
            return DynValue.NewBoolean(EventBus.EmitCustom(ev, ctx));
        });

        hooks["list"] = (Func<Table>)(() =>
        {
            var result = new Table(_lua);
            var subs = EventBus.SnapshotAll();
            for (int i = 0; i < subs.Count; i++)
            {
                var s = subs[i];
                var row = new Table(_lua);
                row["id"] = s.Id;
                row["event"] = s.EventName;
                row["phase"] = s.Phase;
                row["priority"] = s.Priority;
                row["owner"] = s.OwnerMod;
                row["disabled"] = s.Disabled;
                row["errors"] = s.ErrorCount;
                result[i + 1] = row;
            }
            return result;
        });

        // ── Packaged Mod & Cross-Mod API Registry (mew.mods / mew.api) ──
        var mods = new Table(_lua);
        mew["mods"] = mods;

        mods["list"] = (Func<Table>)(() =>
        {
            var result = new Table(_lua);
            var list = ModRegistry.Mods;
            for (int i = 0; i < list.Count; i++)
            {
                var m = list[i];
                var row = new Table(_lua);
                row["id"] = m.Id;
                row["title"] = m.Title;
                row["version"] = m.Version;
                row["author"] = m.Author;
                row["isPackage"] = m.IsPackage;
                row["status"] = m.Status;
                row["detail"] = m.Detail;
                result[i + 1] = row;
            }
            return result;
        });

        mods["isLoaded"] = (Func<string, bool>)(id =>
        {
            foreach (var m in ModRegistry.Mods)
                if (string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase) && m.Status == "loaded")
                    return true;
            return false;
        });

        mods["plugins"] = (Func<int>)(() => CoreBridge.GetBootPluginCount());

        mods["reload"] = (Action)(() => ModRegistry.ScheduleReloadOnMainThread());

        var api = new Table(_lua);
        mew["api"] = api;
        api["register"] = (Func<string, Table, bool>)((name, tbl) => ModRegistry.RegisterApi(name, tbl));
        api["get"] = (Func<string, DynValue>)(name =>
        {
            var t = ModRegistry.GetApi(name);
            return t != null ? DynValue.NewTable(t) : DynValue.Nil;
        });
        api["list"] = (Func<Table>)(() =>
        {
            var result = new Table(_lua);
            foreach (var kv in ModRegistry.ApiOwners)
                result[kv.Key] = kv.Value;
            return result;
        });

        // ── Determinism & TLS+0x178 RNG API (mew.rng) ────────────────
        var rng = new Table(_lua);
        mew["rng"] = rng;
        rng["get"] = (Func<Table?>)(() =>
        {
            if (!SyncEngine.TryReadRng(out ulong s0, out ulong s1, out ulong s2, out ulong s3)) return null;
            var t = new Table(_lua);
            t[1] = $"{s0:X16}"; t[2] = $"{s1:X16}"; t[3] = $"{s2:X16}"; t[4] = $"{s3:X16}";
            return t;
        });
        rng["set"] = (Func<string, string, string, string, bool>)((h0, h1, h2, h3) =>
        {
            if (!ulong.TryParse(h0, System.Globalization.NumberStyles.HexNumber, null, out ulong s0)) return false;
            if (!ulong.TryParse(h1, System.Globalization.NumberStyles.HexNumber, null, out ulong s1)) return false;
            if (!ulong.TryParse(h2, System.Globalization.NumberStyles.HexNumber, null, out ulong s2)) return false;
            if (!ulong.TryParse(h3, System.Globalization.NumberStyles.HexNumber, null, out ulong s3)) return false;
            return SyncEngine.TryWriteRng(s0, s1, s2, s3);
        });
        rng["hash"] = (Func<string>)(() => SyncEngine.ComputeRngHashHex());
        rng["setIsolation"] = (Action<bool>)(enabled => SyncEngine.RngIsolationEnabled = enabled);
        rng["getIsolation"] = (Func<bool>)(() => SyncEngine.RngIsolationEnabled);
        rng["restoredCount"] = (Func<int>)(() => SyncEngine.RngRestoredCount);

        // ── Combat Sync & Turn Control API (mew.sync) ────────────────
        var sync = new Table(_lua);
        mew["sync"] = sync;
        sync["boardHash"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments _) =>
        {
            ulong h = SyncEngine.ComputeBoardHash(out int count);
            return DynValue.NewTuple(DynValue.NewString($"{h:X16}"), DynValue.NewNumber(count));
        });
        sync["setAimIsolation"] = (Action<bool>)(enabled => SyncEngine.AimIsolationEnabled = enabled);
        sync["getAimIsolation"] = (Func<bool>)(() => SyncEngine.AimIsolationEnabled);
        sync["aimRestoredCount"] = (Func<int>)(() => SyncEngine.AimRestoredCount);
        sync["setControlLock"] = (Action<string, bool>)((nameOrPtr, locked) =>
        {
            if (nameOrPtr.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
                long.TryParse(nameOrPtr.Substring(2), System.Globalization.NumberStyles.HexNumber, null, out long p))
                SyncEngine.SetControlLockPtr((nint)p, locked);
            else
                SyncEngine.SetControlLock(nameOrPtr, locked);
        });
        sync["isControlLocked"] = (Func<string, bool>)(nameOrPtr =>
        {
            nint p = CombatHooks.ResolveFighterPtr(nameOrPtr);
            return SyncEngine.IsControlLocked(p, nameOrPtr);
        });
        sync["resetLocks"] = (Action)(() => SyncEngine.ResetCombatLocks());
        sync["injectAction"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            string target = args[0].CastToString();
            nint targetCharPtr = CombatHooks.ResolveFighterPtr(target);
            var act = new SyncEngine.InjectedAction
            {
                Kind = (int)args[1].Number,
                TileX = args.Count >= 3 && args[2].Type == DataType.Number ? (int)args[2].Number : 0,
                TileY = args.Count >= 4 && args[3].Type == DataType.Number ? (int)args[3].Number : 0,
                OrientX = args.Count >= 5 && args[4].Type == DataType.Number ? (int)args[4].Number : 0,
                OrientY = args.Count >= 6 && args[5].Type == DataType.Number ? (int)args[5].Number : 0,
                NoCost = args.Count >= 8 && args[7].Type == DataType.Boolean && args[7].Boolean,
            };
            if (args.Count >= 7 && args[6].Type == DataType.String)
            {
                string ap = args[6].String;
                if (ap.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
                    long.TryParse(ap.Substring(2), System.Globalization.NumberStyles.HexNumber, null, out long ptr))
                {
                    act.AbilityPtr = (nint)ptr;
                }
                else if (!string.IsNullOrWhiteSpace(ap) && ap != "0" && targetCharPtr != 0)
                {
                    var probe = new PortableTurnAction { ActionKind = act.Kind, SlotKind = ActionCodec.SLOT_NONE, AbilityGonName = ap };
                    if (ActionCodec.TryResolveLiveAbility(targetCharPtr, probe, out nint resolvedAbil))
                        act.AbilityPtr = resolvedAbil;
                }
            }
            if (target.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
                long.TryParse(target.Substring(2), System.Globalization.NumberStyles.HexNumber, null, out long cp))
                SyncEngine.QueueInjectedActionPtr((nint)cp, act);
            else
                SyncEngine.QueueInjectedAction(target, act);
            return DynValue.NewBoolean(true);
        });

        // mew.sync.encodeAction(actionTable) -> uppercase hex MTMA v1 packet
        sync["encodeAction"] = (Func<Table, string>)(tbl =>
        {
            var pta = LuaTableToPortableAction(tbl);
            return ActionCodec.EncodeHex(pta);
        });

        // mew.sync.decodeAction(hexPacket) -> PortableTurnAction table or nil
        sync["decodeAction"] = (Func<string, Table?>)(hex =>
        {
            if (!ActionCodec.TryDecodeHex(hex, out var pta) || pta == null)
                return null;
            return PortableActionToLuaTable(_lua, pta);
        });

        // mew.sync.setTurnLock(bool) / getTurnLock() — global PlayerBrain input lock for remote Co-op/VS turns
        sync["setTurnLock"] = (Func<bool, bool>)(locked =>
        {
            SyncEngine.LocalTurnLocked = locked;
            return SyncEngine.LocalTurnLocked;
        });
        sync["getTurnLock"] = (Func<bool>)(() => SyncEngine.LocalTurnLocked);

        // mew.sync.injectPortableAction(hexOrTable [, actorNameOrHex]) -> ok, detail
        sync["injectPortableAction"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            if (args.Count < 1 || args[0].IsNil())
                return DynValue.NewTuple(DynValue.NewBoolean(false), DynValue.NewString("Missing MTMA hex or action table"));

            nint actorPtr = 0;
            if (args.Count >= 2 && !args[1].IsNil())
            {
                string actorSpec = args[1].CastToString() ?? "";
                if (!string.IsNullOrWhiteSpace(actorSpec))
                    actorPtr = CombatHooks.ResolveFighterPtr(actorSpec);
            }

            bool ok;
            string detail;
            if (args[0].Type == DataType.Table)
            {
                var pta = LuaTableToPortableAction(args[0].Table);
                ok = SyncEngine.InjectPortableAction(pta, actorPtr, out detail);
            }
            else
            {
                string hex = args[0].CastToString() ?? "";
                ok = SyncEngine.InjectPortableActionHex(hex, actorPtr, out detail);
            }

            return DynValue.NewTuple(DynValue.NewBoolean(ok), DynValue.NewString(detail));
        });

        // mew.sync.captureSnapshot([turn]) -> BoardSnapshot table
        sync["captureSnapshot"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            int turn = args.Count >= 1 && args[0].Type == DataType.Number ? (int)args[0].Number : 0;
            var snap = BoardSync.CaptureSnapshot(turn);
            return DynValue.NewTable(BoardSnapshotToLuaTable(_lua, snap));
        });

        // mew.sync.encodeSnapshot([turnOrSnapshotTable]) -> uppercase MTMB v1 hex packet
        sync["encodeSnapshot"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            if (args.Count >= 1 && args[0].Type == DataType.Table)
            {
                Table tbl = args[0].Table;
                if (tbl.Get("hex").Type == DataType.String &&
                    BoardSync.TryDecodeSnapshotHex(tbl.Get("hex").String, out BoardSnapshot? _))
                {
                    return DynValue.NewString(tbl.Get("hex").String);
                }
                var fromTbl = LuaTableToBoardSnapshot(tbl);
                return DynValue.NewString(BoardSync.EncodeSnapshotHex(fromTbl));
            }

            int turn = args.Count >= 1 && args[0].Type == DataType.Number ? (int)args[0].Number : 0;
            var snap = BoardSync.CaptureSnapshot(turn);
            return DynValue.NewString(BoardSync.EncodeSnapshotHex(snap));
        });

        // mew.sync.decodeSnapshot(hex) -> BoardSnapshot table or nil
        sync["decodeSnapshot"] = (Func<string, Table?>)(hex =>
        {
            if (!BoardSync.TryDecodeSnapshotHex(hex, out var snap, out _) || snap == null)
                return null;
            return BoardSnapshotToLuaTable(_lua, snap);
        });

        // mew.sync.diffSnapshot(hostHex) -> BoardDiff table
        sync["diffSnapshot"] = (Func<string, Table>)(hostHex =>
        {
            var t = new Table(_lua);
            if (!BoardSync.TryDiffSnapshotHex(hostHex, out var diff, out string err) || diff == null)
            {
                t["inSync"] = false;
                t["error"] = err;
                var errs = new Table(_lua);
                errs[1] = err;
                t["diffs"] = errs;
                t["summary"] = err;
                return t;
            }

            t["inSync"] = diff.InSync;
            t["rngMismatch"] = diff.RngMismatch;
            t["boardHashMismatch"] = diff.BoardHashMismatch;
            t["unitCountMismatch"] = diff.UnitCountMismatch;
            t["driftedUnitCount"] = diff.DriftedUnitCount;
            t["summary"] = diff.Summary;
            var diffsTbl = new Table(_lua);
            for (int i = 0; i < diff.Diffs.Count; i++)
                diffsTbl[i + 1] = diff.Diffs[i];
            t["diffs"] = diffsTbl;
            return t;
        });

        // mew.sync.applyHostSnapshot(hostHex) -> CorrectionResult table (or nil, error on bad hex)
        sync["applyHostSnapshot"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            string hostHex = args.Count >= 1 && !args[0].IsNil() ? (args[0].CastToString() ?? "") : "";
            if (!BoardSync.TryApplyHostSnapshotHex(hostHex, out var res, out string err))
                return DynValue.NewTuple(DynValue.Nil, DynValue.NewString(err));

            var t = new Table(_lua);
            t["applied"] = res.Applied;
            t["converged"] = res.Converged;
            t["boardConverged"] = res.BoardConverged;
            t["rngConverged"] = res.RngConverged;
            t["unitsCorrected"] = res.UnitsCorrected;
            t["rngRestored"] = res.RngRestored;
            t["hashBefore"] = $"0x{res.HashBefore:X16}";
            t["hashAfter"] = $"0x{res.HashAfter:X16}";
            t["targetHash"] = $"0x{res.TargetHash:X16}";
            t["rngHashBefore"] = $"0x{res.RngHashBefore:X16}";
            t["rngHashAfter"] = $"0x{res.RngHashAfter:X16}";
            t["targetRngHash"] = $"0x{res.TargetRngHash:X16}";
            t["summary"] = res.Summary;
            return DynValue.NewTable(t);
        });

        // mew.sync.testInjectDrift(actorNameOrHex, hpDelta, tileDx, perturbRng) -> bool
        sync["testInjectDrift"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            string actorSpec = args.Count >= 1 && !args[0].IsNil() ? (args[0].CastToString() ?? "") : "";
            int hpDelta = args.Count >= 2 && args[1].Type == DataType.Number ? (int)args[1].Number : -5;
            int tileDx = args.Count >= 3 && args[2].Type == DataType.Number ? (int)args[2].Number : 1;
            bool perturbRng = args.Count < 4 || (args[3].Type == DataType.Boolean && args[3].Boolean);
            return DynValue.NewBoolean(BoardSync.TestInjectLocalDrift(actorSpec, hpDelta, tileDx, perturbRng));
        });

        // mew.sync.applyTestDamage(attackerNameOrHex, targetNameOrHex, damage) -> bool
        sync["applyTestDamage"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            if (args.Count < 3)
                return DynValue.NewBoolean(false);
            string attackerSpec = !args[0].IsNil() ? (args[0].CastToString() ?? "") : "";
            string targetSpec = !args[1].IsNil() ? (args[1].CastToString() ?? "") : "";
            int dmg = args[2].Type == DataType.Number ? (int)args[2].Number : 0;
            return DynValue.NewBoolean(SyncEngine.ApplyDeterministicTestDamage(attackerSpec, targetSpec, dmg));
        });

        // ── TCP VS Transport API (mew.net) ───────────────────────────
        var net = new Table(_lua);
        mew["net"] = net;
        net["host"] = (Func<int, bool>)(port => VsTransport.Host(port));
        net["connect"] = (Func<string, int, bool>)((host, port) => VsTransport.Connect(host, port));
        net["send"] = (Func<string, string, bool>)((msgType, payload) => VsTransport.Send(msgType, payload));
        net["sendTyped"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            if (args.Count < 2) return DynValue.NewBoolean(false);
            string msgType = args[0].CastToString();
            string payloadStr = args[1].CastToString() ?? "";
            bool isHex = args.Count < 3 || (args[2].Type == DataType.Boolean && args[2].Boolean);
            byte[] bytes;
            if (isHex)
            {
                string trimmed = payloadStr.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                    ? payloadStr.Substring(2) : payloadStr;
                try { bytes = trimmed.Length == 0 ? Array.Empty<byte>() : Convert.FromHexString(trimmed); }
                catch { return DynValue.NewBoolean(false); }
            }
            else
            {
                bytes = System.Text.Encoding.UTF8.GetBytes(payloadStr);
            }
            return DynValue.NewBoolean(VsTransport.SendTyped(msgType, bytes));
        });
        net["sendCatBlob"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            if (args.Count < 1) return DynValue.NewBoolean(false);
            // Overload 1: sendCatBlob(catId) — reads local SQLite save cat blob automatically
            if (args.Count == 1 && args[0].Type == DataType.Number)
            {
                int catId = (int)args[0].Number;
                byte[]? blob = CatDatabase.ReadCatRawBlob(catId, out string catName);
                if (blob == null || blob.Length == 0) return DynValue.NewBoolean(false);
                return DynValue.NewBoolean(VsTransport.SendCatBlob((ulong)(uint)catId, catName, blob));
            }
            // Overload 2: sendCatBlob(saveId, catName, blobHex)
            if (args.Count >= 3)
            {
                ulong saveId = ParseLuaU64(args[0], 0);
                string catName = args[1].CastToString() ?? "";
                string hex = (args[2].CastToString() ?? "").Trim();
                if (hex.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) hex = hex.Substring(2);
                byte[] blob;
                try { blob = Convert.FromHexString(hex); }
                catch { return DynValue.NewBoolean(false); }
                return DynValue.NewBoolean(VsTransport.SendCatBlob(saveId, catName, blob));
            }
            return DynValue.NewBoolean(false);
        });
        net["parseCatBlob"] = (Func<string, Table?>)(hexPayload =>
        {
            if (string.IsNullOrWhiteSpace(hexPayload)) return null;
            string trimmed = hexPayload.Trim();
            if (trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                trimmed = trimmed.Substring(2);
            byte[] bytes;
            try { bytes = Convert.FromHexString(trimmed); }
            catch { return null; }
            if (!VsTransport.TryParseCatBlob(bytes, out ulong saveId, out string catName, out byte[] blob, out _))
                return null;
            var t = new Table(_lua);
            t["saveId"] = saveId == ulong.MaxValue ? "~0ULL" : saveId.ToString();
            t["catId"] = saveId <= int.MaxValue ? (double)saveId : -1.0;
            t["name"] = catName;
            t["size"] = blob.Length;
            t["blobHex"] = Convert.ToHexString(blob);
            return t;
        });
        net["poll"] = (Func<int>)(() => VsTransport.Poll());
        net["disconnect"] = (Action)(() => VsTransport.Disconnect());
        net["status"] = (Func<string>)(() => VsTransport.StatusSummary());
        net["role"] = (Func<string>)(() => VsTransport.Role);
        net["isConnected"] = (Func<bool>)(() => VsTransport.IsConnected);

        // mew.net.p2p — Steamworks ISteamNetworkingMessages P2P with automatic TCP fallback
        var p2p = new Table(_lua);
        net["p2p"] = p2p;
        p2p["available"] = (Func<bool>)(() => SteamP2pTransport.IsSteamAvailable);
        p2p["status"] = (Func<string>)(() => SteamP2pTransport.StatusSummary());
        p2p["localSteamId"] = (Func<string>)(() => $"0x{SteamP2pTransport.LocalSteamId:X16}");
        p2p["lobbyCode"] = (Func<string>)(() => SteamP2pTransport.LobbyCode);
        p2p["createLobby"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            int maxMembers = args.Count >= 1 && args[0].Type == DataType.Number ? (int)args[0].Number : 2;
            int tcpPort = args.Count >= 2 && args[1].Type == DataType.Number ? (int)args[1].Number : 19450;
            bool pub = args.Count >= 3 && args[2].Type == DataType.Boolean && args[2].Boolean;
            bool ok = SteamP2pTransport.CreateLobby(maxMembers, tcpPort, pub);
            return DynValue.NewTuple(DynValue.NewBoolean(ok), DynValue.NewString(SteamP2pTransport.LobbyCode));
        });
        p2p["joinLobby"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            if (args.Count < 1) return DynValue.NewBoolean(false);
            string code = args[0].CastToString();
            string host = args.Count >= 2 && args[1].Type == DataType.String ? args[1].String : "127.0.0.1";
            int port = args.Count >= 3 && args[2].Type == DataType.Number ? (int)args[2].Number : 19450;
            return DynValue.NewBoolean(SteamP2pTransport.JoinLobby(code, host, port));
        });
        p2p["send"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            if (args.Count < 1) return DynValue.NewBoolean(false);
            string payloadStr = args[0].CastToString() ?? "";
            int ch = args.Count >= 2 && args[1].Type == DataType.Number ? (int)args[1].Number : 0;
            bool isHex = args.Count >= 3 && args[2].Type == DataType.Boolean && args[2].Boolean;
            byte[] bytes;
            if (isHex)
            {
                string trimmed = payloadStr.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                    ? payloadStr.Substring(2) : payloadStr;
                try { bytes = Convert.FromHexString(trimmed); }
                catch { return DynValue.NewBoolean(false); }
            }
            else
            {
                bytes = System.Text.Encoding.UTF8.GetBytes(payloadStr);
            }
            return DynValue.NewBoolean(SteamP2pTransport.SendPacket(bytes, ch));
        });
        p2p["poll"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            int ch = args.Count >= 1 && args[0].Type == DataType.Number ? (int)args[0].Number : 0;
            var pkts = SteamP2pTransport.PollPackets(ch);
            var outList = new Table(_lua);
            for (int i = 0; i < pkts.Count; i++)
            {
                var p = pkts[i];
                var row = new Table(_lua);
                row["senderSteamId"] = $"0x{p.SenderSteamId:X16}";
                row["senderEndpoint"] = p.SenderEndpoint;
                row["channel"] = p.Channel;
                row["size"] = p.Data.Length;
                row["payload"] = System.Text.Encoding.UTF8.GetString(p.Data);
                row["rawHex"] = Convert.ToHexString(p.Data);
                outList[i + 1] = row;
            }
            return DynValue.NewTable(outList);
        });
        p2p["disconnect"] = (Action)(() => SteamP2pTransport.Disconnect());

        // mew.net.matchmaker — NativeAOT HTTP + RFC 6455 WebSocket Internet Matchmaking & Relay
        var matchmaker = new Table(_lua);
        net["matchmaker"] = matchmaker;
        matchmaker["setServer"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            string url = args.Count >= 1 && !args[0].IsNil() ? (args[0].CastToString() ?? "") : "";
            MatchmakerClient.SetServerUrl(url);
            return DynValue.Nil;
        });
        matchmaker["getServer"] = (Func<string>)(() => MatchmakerClient.GetServerUrl());
        matchmaker["health"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            string? url = OptLuaString(args, 0);
            return DynValue.NewString(MatchmakerClient.CheckHealthJson(url));
        });
        matchmaker["quickMatch"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            string mode = OptLuaString(args, 0) ?? "vs_1v1";
            string arena = OptLuaString(args, 1) ?? "open_pit";
            string playerName = OptLuaString(args, 2) ?? "Player";
            string? url = OptLuaString(args, 3);
            string protocol = OptLuaString(args, 4) ?? "modthemew";
            return DynValue.NewBoolean(MatchmakerClient.QuickMatch(mode, arena, playerName, url, protocol));
        });
        matchmaker["createRoom"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            string mode = OptLuaString(args, 0) ?? "vs_1v1";
            string arena = OptLuaString(args, 1) ?? "open_pit";
            string playerName = OptLuaString(args, 2) ?? "Player";
            int maxPlayers = args.Count >= 4 && args[3].Type == DataType.Number ? (int)args[3].Number : 2;
            bool isPublic = args.Count < 5 || args[4].IsNil() || (args[4].Type == DataType.Boolean ? args[4].Boolean : args[4].CastToBool());
            string? url = OptLuaString(args, 5);
            string protocol = OptLuaString(args, 6) ?? "modthemew";
            bool allowSpectators = args.Count < 8 || args[7].IsNil() || (args[7].Type == DataType.Boolean ? args[7].Boolean : args[7].CastToBool());
            string roomCode = MatchmakerClient.CreateRoom(mode, arena, playerName, maxPlayers, isPublic, url, protocol, allowSpectators);
            return DynValue.NewString(roomCode ?? "");
        });
        matchmaker["joinRoom"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            if (args.Count < 1 || args[0].IsNil())
                return DynValue.NewBoolean(false);
            string roomCode = args[0].CastToString() ?? "";
            string playerName = OptLuaString(args, 1) ?? "Player";
            string? url = OptLuaString(args, 2);
            string protocol = OptLuaString(args, 3) ?? "modthemew";
            return DynValue.NewBoolean(MatchmakerClient.JoinRoom(roomCode, playerName, url, protocol));
        });
        matchmaker["spectateRoom"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            if (args.Count < 1 || args[0].IsNil())
                return DynValue.NewBoolean(false);
            string roomCode = args[0].CastToString() ?? "";
            string spectatorName = OptLuaString(args, 1) ?? "Spectator";
            string? url = OptLuaString(args, 2);
            string protocol = OptLuaString(args, 3) ?? "modthemew";
            return DynValue.NewBoolean(MatchmakerClient.SpectateRoom(roomCode, spectatorName, url, protocol));
        });
        matchmaker["leaveRoom"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            string? roomCode = OptLuaString(args, 0);
            string? url = OptLuaString(args, 1);
            string? hostToken = OptLuaString(args, 2);
            return DynValue.NewBoolean(MatchmakerClient.LeaveRoom(roomCode, url, hostToken));
        });
        matchmaker["isSpectator"] = (Func<bool>)(() => MatchmakerClient.IsSpectator);
        matchmaker["spectatorCount"] = (Func<int>)(() => MatchmakerClient.SpectatorCount);
        matchmaker["lobbies"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            string? mode = OptLuaString(args, 0);
            string? url = OptLuaString(args, 1);
            string protocol = OptLuaString(args, 2) ?? "modthemew";
            return DynValue.NewString(MatchmakerClient.ListLobbiesJson(mode, url, protocol));
        });
        matchmaker["cancelQueue"] = (Func<bool>)(() => MatchmakerClient.CancelQueue());
        matchmaker["disconnect"] = (Action)(() => MatchmakerClient.Disconnect());
        matchmaker["status"] = (Func<string>)(() => MatchmakerClient.GetStatusJson());
        matchmaker["sendJson"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            if (args.Count < 2 || args[0].IsNil())
                return DynValue.NewBoolean(false);
            string msgType = args[0].CastToString() ?? "";
            string jsonPayload = args[1].IsNil() ? "" : (args[1].CastToString() ?? "");
            int toSeat = args.Count >= 3 && args[2].Type == DataType.Number ? (int)args[2].Number : 0;
            return DynValue.NewBoolean(MatchmakerClient.SendRelayJson(msgType, jsonPayload, toSeat));
        });
        matchmaker["sendBinary"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            if (args.Count < 2 || args[0].IsNil())
                return DynValue.NewBoolean(false);
            string msgType = args[0].CastToString() ?? "";
            string rawPayload = args[1].IsNil() ? "" : (args[1].CastToString() ?? "");
            int toSeat = args.Count >= 3 && args[2].Type == DataType.Number ? (int)args[2].Number : 0;
            byte[] bytes = DecodeBase64OrUtf8Bytes(rawPayload);
            return DynValue.NewBoolean(MatchmakerClient.SendRelayBinary(msgType, bytes, toSeat));
        });

        // Shared-HP Raid Events API (`mew.net.raids.*`)
        Script luaInst = _lua;
        DynValue DecodeJsonTuple(string rawJson)
        {
            try
            {
                object? parsed = ModStorage.ParseJsonValue(rawJson);
                return DynValue.NewTuple(ModStorage.ToDynValue(luaInst, parsed), DynValue.NewString(rawJson));
            }
            catch
            {
                return DynValue.NewTuple(DynValue.Nil, DynValue.NewString(rawJson));
            }
        }
        string EncodeLuaArgToJson(CallbackArguments args, int index)
        {
            if (args.Count <= index || args[index].IsNil())
                return "{}";
            if (args[index].Type == DataType.String)
                return args[index].String;
            return ModStorage.ToJson(ModStorage.FromDynValue(args[index]), indented: false);
        }

        var raidsTbl = new Table(_lua);
        net["raids"] = raidsTbl;
        raidsTbl["create"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
            DecodeJsonTuple(MatchmakerClient.CreateRaidJson(EncodeLuaArgToJson(args, 0), OptLuaString(args, 1))));
        raidsTbl["list"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
            DecodeJsonTuple(MatchmakerClient.ListRaidsJson(OptLuaString(args, 0), OptLuaString(args, 1) ?? "modthemew")));
        raidsTbl["get"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
            DecodeJsonTuple(MatchmakerClient.GetRaidJson(OptLuaString(args, 0) ?? "", OptLuaString(args, 1))));
        raidsTbl["join"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
            DecodeJsonTuple(MatchmakerClient.JoinRaidJson(OptLuaString(args, 0) ?? "", EncodeLuaArgToJson(args, 1), OptLuaString(args, 2))));
        raidsTbl["reportDamage"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
            DecodeJsonTuple(MatchmakerClient.ReportRaidDamageJson(OptLuaString(args, 0) ?? "", EncodeLuaArgToJson(args, 1), OptLuaString(args, 2))));
        raidsTbl["close"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
            DecodeJsonTuple(MatchmakerClient.CloseRaidJson(OptLuaString(args, 0) ?? "", OptLuaString(args, 1) ?? "", OptLuaString(args, 2))));

        // Online Tournament Brackets API (`mew.net.tournaments.*`)
        var tournamentsTbl = new Table(_lua);
        net["tournaments"] = tournamentsTbl;
        tournamentsTbl["create"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
            DecodeJsonTuple(MatchmakerClient.CreateTournamentJson(EncodeLuaArgToJson(args, 0), OptLuaString(args, 1))));
        tournamentsTbl["list"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
            DecodeJsonTuple(MatchmakerClient.ListTournamentsJson(OptLuaString(args, 0), OptLuaString(args, 1) ?? "modthemew")));
        tournamentsTbl["get"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
            DecodeJsonTuple(MatchmakerClient.GetTournamentJson(OptLuaString(args, 0) ?? "", OptLuaString(args, 1))));
        tournamentsTbl["join"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
            DecodeJsonTuple(MatchmakerClient.JoinTournamentJson(OptLuaString(args, 0) ?? "", EncodeLuaArgToJson(args, 1), OptLuaString(args, 2))));
        tournamentsTbl["start"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
            DecodeJsonTuple(MatchmakerClient.StartTournamentJson(OptLuaString(args, 0) ?? "", OptLuaString(args, 1) ?? "", OptLuaString(args, 2))));
        tournamentsTbl["openMatchRoom"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            string code = OptLuaString(args, 0) ?? "";
            int matchId = args.Count >= 2 && args[1].Type == DataType.Number ? (int)args[1].Number : 1;
            string hostToken = OptLuaString(args, 2) ?? "";
            return DecodeJsonTuple(MatchmakerClient.CreateTournamentMatchRoomJson(code, matchId, hostToken, OptLuaString(args, 3)));
        });
        tournamentsTbl["reportResult"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            string code = OptLuaString(args, 0) ?? "";
            int matchId = args.Count >= 2 && args[1].Type == DataType.Number ? (int)args[1].Number : 1;
            return DecodeJsonTuple(MatchmakerClient.ReportTournamentMatchResultJson(code, matchId, EncodeLuaArgToJson(args, 2), OptLuaString(args, 3)));
        });

        // Retired-Cat Prestige Gauntlet API (`mew.net.gauntlet.*`)
        var gauntletTbl = new Table(_lua);
        net["gauntlet"] = gauntletTbl;
        gauntletTbl["uploadDefender"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
            DecodeJsonTuple(MatchmakerClient.UploadGauntletDefenderJson(EncodeLuaArgToJson(args, 0), OptLuaString(args, 1))));
        gauntletTbl["listDefenders"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
            DecodeJsonTuple(MatchmakerClient.ListGauntletDefendersJson(OptLuaString(args, 0), OptLuaString(args, 1), OptLuaString(args, 2) ?? "modthemew")));
        gauntletTbl["getDefender"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
            DecodeJsonTuple(MatchmakerClient.GetGauntletDefenderJson(OptLuaString(args, 0) ?? "", OptLuaString(args, 1))));
        gauntletTbl["removeDefender"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
            DecodeJsonTuple(MatchmakerClient.RemoveGauntletDefenderJson(OptLuaString(args, 0) ?? "", OptLuaString(args, 1) ?? "", OptLuaString(args, 2))));
        gauntletTbl["setLiveDefense"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
            DecodeJsonTuple(MatchmakerClient.SetGauntletLiveDefenseJson(OptLuaString(args, 0) ?? "", OptLuaString(args, 1) ?? "", OptLuaString(args, 2), OptLuaString(args, 3))));
        gauntletTbl["startRun"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
            DecodeJsonTuple(MatchmakerClient.StartGauntletRunJson(EncodeLuaArgToJson(args, 0), OptLuaString(args, 1))));
        gauntletTbl["getRun"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
            DecodeJsonTuple(MatchmakerClient.GetGauntletRunJson(OptLuaString(args, 0) ?? "", OptLuaString(args, 1))));
        gauntletTbl["reportStage"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
            DecodeJsonTuple(MatchmakerClient.ReportGauntletStageJson(OptLuaString(args, 0) ?? "", EncodeLuaArgToJson(args, 1), OptLuaString(args, 2))));

        // ── Runtime GON & SWF Asset Data-Plane API (mew.gon / mew.assets) ──
        var gon = new Table(_lua);
        mew["gon"] = gon;
        gon["append"] = (Func<string, string, DynValue>)((path, snippet) =>
        {
            int id = GonInjector.RegisterGonAppend(path, snippet, ModRegistry.CurrentLoadingModId);
            return id > 0 ? DynValue.NewNumber(id) : DynValue.Nil;
        });
        gon["patch"] = (Func<string, string, DynValue>)((path, snippet) =>
        {
            int id = GonInjector.RegisterGonPatch(path, snippet, ModRegistry.CurrentLoadingModId);
            return id > 0 ? DynValue.NewNumber(id) : DynValue.Nil;
        });
        gon["get"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            if (args.Count < 1) return DynValue.Nil;
            string path = args[0].CastToString();
            int maxDepth = args.Count >= 2 && args[1].Type == DataType.Number ? (int)args[1].Number : 4;
            var tree = GonInjector.TryInspectLiveGonObject(path, maxDepth);
            return tree != null ? ModStorage.ToDynValue(_lua, tree) : DynValue.Nil;
        });
        gon["list"] = (Func<Table>)(() =>
        {
            var result = new Table(_lua);
            var list = GonInjector.GetRegisteredGonPatches();
            for (int i = 0; i < list.Count; i++)
            {
                var e = list[i];
                var row = new Table(_lua);
                row["id"] = e.Id;
                row["path"] = e.TargetPath;
                row["key"] = e.NormalizedKey;
                row["kind"] = e.Kind.ToString().ToLowerInvariant();
                row["owner"] = e.OwnerMod;
                row["appliedCount"] = e.AppliedCount;
                result[i + 1] = row;
            }
            return result;
        });
        gon["applyLive"] = (Func<int>)(() => GonInjector.ApplyPendingToLiveSpawnDatabase());
        gon["status"] = (Func<string>)(() => GonInjector.GetStatusSummary());

        var assets = new Table(_lua);
        mew["assets"] = assets;
        assets["appendSwf"] = (Func<string, DynValue>)(swfSpec =>
        {
            int id = GonInjector.RegisterSwfAppend(swfSpec, ModRegistry.CurrentLoadingModId);
            return id > 0 ? DynValue.NewNumber(id) : DynValue.Nil;
        });
        assets["registerSwf"] = assets["appendSwf"];
        assets["list"] = (Func<Table>)(() =>
        {
            var result = new Table(_lua);
            var list = GonInjector.GetRegisteredSwfAppends();
            for (int i = 0; i < list.Count; i++)
            {
                var e = list[i];
                var row = new Table(_lua);
                row["id"] = e.Id;
                row["swf"] = e.SwfSpec;
                row["owner"] = e.OwnerMod;
                row["loaded"] = e.Loaded;
                result[i + 1] = row;
            }
            return result;
        });

        // ── Universal Custom Class Registry & Lua Custom Class SDK (mew.classes) ──
        var classesTbl = new Table(_lua);
        mew["classes"] = classesTbl;

        Table BuildScanTable(ClassRegistry.ScanSnapshot snap)
        {
            var t = new Table(luaInst);
            t["spawnDbReady"] = snap.SpawnDbReady;
            t["contentHash"] = snap.ContentHash;
            t["isVanilla"] = snap.IsVanilla;
            t["vanillaCount"] = snap.VanillaCount;
            t["customCount"] = snap.CustomCount;
            t["totalClasses"] = snap.TotalClasses;
            t["abilityCount"] = snap.AbilityCount;
            t["passiveCount"] = snap.PassiveCount;
            t["itemCount"] = snap.ItemCount;
            var customArr = new Table(luaInst);
            for (int i = 0; i < snap.CustomClasses.Length; i++) customArr[i + 1] = snap.CustomClasses[i];
            t["customClasses"] = customArr;
            var allArr = new Table(luaInst);
            for (int i = 0; i < snap.AllClasses.Length; i++) allArr[i + 1] = snap.AllClasses[i];
            t["allClasses"] = allArr;
            var luaArr = new Table(luaInst);
            for (int i = 0; i < snap.LuaClasses.Length; i++) luaArr[i + 1] = snap.LuaClasses[i];
            t["luaClasses"] = luaArr;
            return t;
        }

        Table BuildCompatTable(ClassRegistry.CatCompatibilityReport rep)
        {
            var t = new Table(luaInst);
            t["compatible"] = rep.Compatible;
            t["parseOk"] = rep.ParseOk;
            t["spawnDbChecked"] = rep.SpawnDbChecked;
            t["catName"] = rep.CatName;
            t["collar"] = rep.Collar;
            t["isCustomClass"] = rep.IsCustomClass;
            t["summary"] = rep.Summary;
            var mc = new Table(luaInst);
            for (int i = 0; i < rep.MissingClasses.Count; i++) mc[i + 1] = rep.MissingClasses[i];
            t["missingClasses"] = mc;
            var ma = new Table(luaInst);
            for (int i = 0; i < rep.MissingAbilities.Count; i++) ma[i + 1] = rep.MissingAbilities[i];
            t["missingAbilities"] = ma;
            var mp = new Table(luaInst);
            for (int i = 0; i < rep.MissingPassives.Count; i++) mp[i + 1] = rep.MissingPassives[i];
            t["missingPassives"] = mp;
            var mi = new Table(luaInst);
            for (int i = 0; i < rep.MissingItems.Count; i++) mi[i + 1] = rep.MissingItems[i];
            t["missingItems"] = mi;
            return t;
        }

        classesTbl["scan"] = (Func<Table>)(() => BuildScanTable(ClassRegistry.ScanLiveSpawnDatabase()));
        classesTbl["list"] = (Func<Table>)(() =>
        {
            var list = ClassRegistry.GetAllClasses();
            var res = new Table(luaInst);
            for (int i = 0; i < list.Count; i++)
            {
                var c = list[i];
                var row = new Table(luaInst);
                row["id"] = c.Id;
                row["displayName"] = c.DisplayName;
                row["description"] = c.Description;
                row["baseClass"] = c.BaseClass;
                row["source"] = c.Source;
                row["ownerMod"] = c.OwnerMod;
                row["version"] = c.Version;
                row["author"] = c.Author;
                row["hasHooks"] = c.HasLuaHooks;
                res[i + 1] = row;
            }
            return res;
        });
        classesTbl["custom"] = (Func<Table>)(() =>
        {
            var custom = ClassRegistry.GetCustomClasses();
            var res = new Table(luaInst);
            for (int i = 0; i < custom.Length; i++) res[i + 1] = custom[i];
            return res;
        });
        classesTbl["contentHash"] = (Func<string>)(() => ClassRegistry.ContentHash);
        classesTbl["isVanilla"] = (Func<bool>)(() => ClassRegistry.IsVanillaOnly);
        classesTbl["has"] = (Func<string, bool>)(id => ClassRegistry.HasClass(id));
        classesTbl["hasAbility"] = (Func<string, bool>)(ab => ClassRegistry.HasAbility(ab));
        classesTbl["hasPassive"] = (Func<string, bool>)(pas => ClassRegistry.HasPassive(pas));
        classesTbl["hasItem"] = (Func<string, bool>)(it => ClassRegistry.HasItem(it));
        classesTbl["getMissingPolicy"] = (Func<string>)(() => ClassRegistry.MissingClassPolicy);
        classesTbl["setMissingPolicy"] = (Func<string, bool>)(pol => ClassRegistry.SetMissingClassPolicy(pol));

        classesTbl["validateCat"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            if (args.Count < 1 || args[0].IsNil())
                return DynValue.NewTable(BuildCompatTable(new ClassRegistry.CatCompatibilityReport
                {
                    Compatible = false,
                    ParseOk = false,
                    Summary = "catId or rawBlobHex argument is required",
                }));

            byte[]? rawBlob = null;
            if (args[0].Type == DataType.Number)
            {
                int catId = (int)args[0].Number;
                rawBlob = CatDatabase.ReadCatRawBlob(catId, out string _catName);
            }
            else
            {
                string hex = (args[0].CastToString() ?? "").Trim();
                if (hex.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) hex = hex.Substring(2);
                try
                {
                    rawBlob = Convert.FromHexString(hex);
                }
                catch
                {
                    return DynValue.NewTable(BuildCompatTable(new ClassRegistry.CatCompatibilityReport
                    {
                        Compatible = false,
                        ParseOk = false,
                        Summary = "Invalid hex string for raw cat blob",
                    }));
                }
            }

            return DynValue.NewTable(BuildCompatTable(ClassRegistry.ValidateRawCatBlob(rawBlob)));
        });

        classesTbl["_registerNative"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            if (args.Count < 1 || args[0].Type != DataType.Table)
                return DynValue.NewTuple(DynValue.NewBoolean(false), DynValue.NewString("Expected spec table"));

            Table spec = args[0].Table;
            string id = spec.Get("id").Type == DataType.String ? spec.Get("id").String : "";
            string? displayName = spec.Get("displayName").Type == DataType.String ? spec.Get("displayName").String : null;
            string? description = spec.Get("description").Type == DataType.String ? spec.Get("description").String : null;
            string? baseClass = spec.Get("baseClass").Type == DataType.String ? spec.Get("baseClass").String : null;
            string? ownerMod = spec.Get("ownerMod").Type == DataType.String ? spec.Get("ownerMod").String : ModRegistry.CurrentLoadingModId;
            string? version = spec.Get("version").Type == DataType.String ? spec.Get("version").String : null;
            string? author = spec.Get("author").Type == DataType.String ? spec.Get("author").String : null;
            bool hasHooks = spec.Get("hooks").Type == DataType.Table;

            var gons = new List<(string path, string snippet)>();
            void TryAddGon(string field, string targetPath)
            {
                DynValue v = spec.Get(field);
                if (v.Type == DataType.String && !string.IsNullOrWhiteSpace(v.String))
                    gons.Add((targetPath, v.String));
            }
            TryAddGon("gon", "data/classes/classes.gon");
            TryAddGon("classesGon", "data/classes/classes.gon");
            TryAddGon("abilitiesGon", "data/abilities/abilities.gon");
            TryAddGon("abilityPoolsGon", "data/ability_pools.gon");
            TryAddGon("passivesGon", "data/passives/cat_passives.gon");
            TryAddGon("passivePoolsGon", "data/passive_pools.gon");
            TryAddGon("itemsGon", "data/items/items.gon");
            TryAddGon("tooltipsGon", "data/keyword_tooltips.gon");

            var swfs = new List<string>();
            DynValue swfVal = spec.Get("swf");
            if (swfVal.Type == DataType.String && !string.IsNullOrWhiteSpace(swfVal.String))
                swfs.Add(swfVal.String);
            else if (swfVal.Type == DataType.Table)
            {
                for (int i = 1; i <= swfVal.Table.Length; i++)
                {
                    DynValue item = swfVal.Table.Get(i);
                    if (item.Type == DataType.String && !string.IsNullOrWhiteSpace(item.String))
                        swfs.Add(item.String);
                }
            }

            if (!ClassRegistry.TryRegisterLuaClass(
                    id, displayName, description, baseClass, ownerMod, version, author,
                    hasHooks, gons, swfs, out var entry, out string err) || entry == null)
            {
                return DynValue.NewTuple(DynValue.NewBoolean(false), DynValue.NewString(err));
            }

            var outTbl = new Table(luaInst);
            outTbl["id"] = entry.Id;
            outTbl["displayName"] = entry.DisplayName;
            outTbl["baseClass"] = entry.BaseClass;
            outTbl["source"] = entry.Source;
            outTbl["ownerMod"] = entry.OwnerMod;
            outTbl["contentHash"] = ClassRegistry.ContentHash;
            outTbl["gonCount"] = entry.GonRegistrationIds.Count;
            outTbl["swfCount"] = entry.SwfRegistrationIds.Count;
            return DynValue.NewTuple(DynValue.NewBoolean(true), DynValue.NewTable(outTbl));
        });

        classesTbl["_markHooks"] = (Action<string, bool>)((id, has) => ClassRegistry.MarkClassHasLuaHooks(id, has));
        classesTbl["_unregisterNative"] = (Func<string, bool>)(id => ClassRegistry.UnregisterLuaClass(id));

        // ── Win32 Status & Lua Console HUD + VS Lobby + MewUI + Zero-Mouse UI API (mew.ui) ──
        var ui = new Table(_lua);
        mew["ui"] = ui;
        ui["show"] = (Action)(() => HudBridge.SetVisible(true));
        ui["hide"] = (Action)(() => HudBridge.SetVisible(false));
        ui["toggle"] = (Action)(() => HudBridge.Toggle());
        ui["isVisible"] = (Func<bool>)(() => HudBridge.IsVisible);
        ui["setStatus"] = (Action<string>)(text => HudBridge.SetCustomStatus(text));
        ui["log"] = (Action<string>)(line => HudBridge.AppendLog(line));
        ui["scriptToggle"] = (Action)(() => HudBridge.ScriptToggle());
        ui["scriptShow"] = (Action)(() => HudBridge.ScriptSetVisible(true));
        ui["scriptHide"] = (Action)(() => HudBridge.ScriptSetVisible(false));
        ui["lobbyToggle"] = (Action)(() => LobbyBridge.Toggle());
        ui["lobbyVisible"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            if (args.Count >= 1 && args[0].Type == DataType.Boolean)
                LobbyBridge.SetVisible(args[0].Boolean);
            return DynValue.NewBoolean(LobbyBridge.IsVisible);
        });
        ui["lobbyRefresh"] = (Func<int>)(() => LobbyBridge.RefreshRoster());
        ui["lobbyStatus"] = (Action<string>)(text => LobbyBridge.SetStatus(text));
        ui["lobbySetBanner"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            string text = args.Count >= 1 && !args[0].IsNil() ? (args[0].CastToString() ?? "") : "";
            int highlightKind = args.Count >= 2 && args[1].Type == DataType.Number ? (int)args[1].Number : 0;
            LobbyBridge.SetBanner(text, highlightKind);
            return DynValue.Nil;
        });
        ui["lobbySetRoomCode"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            string code = args.Count >= 1 && !args[0].IsNil() ? (args[0].CastToString() ?? "") : "";
            LobbyBridge.SetRoomCode(code);
            return DynValue.Nil;
        });

        var mewui = new Table(_lua);
        ui["mewui"] = mewui;
        mewui["available"] = (Func<bool>)(() => MewUiBridge.IsAvailable);
        mewui["status"] = (Func<string>)(() => MewUiBridge.StatusSummary());
        mewui["bindScene"] = (Func<string, bool>)(scene => MewUiBridge.BindScene(scene));
        mewui["log"] = (Func<string, bool>)(msg => MewUiBridge.LogMessage(msg));
        mewui["setText"] = (Func<string, string, bool>)((path, text) => MewUiBridge.SetText(path, text));
        mewui["setVisible"] = (Func<string, bool, bool>)((path, vis) => MewUiBridge.SetVisible(path, vis));
        ui["buttons"] = (Func<Table>)(() =>
        {
            var result = new Table(_lua);
            var list = UiAutomation.GetLiveButtons();
            for (int i = 0; i < list.Count; i++)
            {
                var row = new Table(_lua);
                row["name"] = list[i].Name;
                row["label"] = list[i].SetupLabel;
                row["ptr"] = $"0x{list[i].Ptr:X}";
                row["state"] = list[i].State;
                result[i + 1] = row;
            }
            return result;
        });
        ui["clickButton"] = (Func<string, bool>)(name =>
        {
            UiAutomation.ArmButtonClick(name, force: false);
            return true;
        });
        ui["errors"] = (Func<Table>)(() =>
        {
            var result = new Table(_lua);
            var errs = UiAutomation.GetErrors();
            for (int i = 0; i < errs.Count; i++)
            {
                var row = new Table(_lua);
                row["time"] = errs[i].Timestamp;
                row["kind"] = errs[i].Kind;
                row["title"] = errs[i].Title;
                row["text"] = errs[i].Text;
                result[i + 1] = row;
            }
            return result;
        });
        ui["setAutoDismissDialogs"] = (Action<bool>)(enabled => UiAutomation.SetAutoDismissDialogs(enabled));

        // Native SWF Custom Buttons, Toasts & Confirm Prompts
        ui["addButton"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            if (args.Count < 3 || args[2].Type != DataType.Function)
                return DynValue.NewNumber(0);
            string scene = args[0].CastToString() ?? "MainMenu";
            string label = args[1].CastToString() ?? "";
            int id = InGameMenu.AddCustomButton(scene, label, args[2].Function);
            return DynValue.NewNumber(id);
        });
        ui["removeButton"] = (Func<int, bool>)(id => InGameMenu.RemoveCustomButton(id));
        ui["listButtons"] = (Func<Table>)(() =>
        {
            var res = new Table(_lua);
            var list = InGameMenu.ListCustomButtons();
            for (int i = 0; i < list.Count; i++)
            {
                var row = new Table(_lua);
                row["id"] = list[i].id;
                row["scene"] = list[i].scene;
                row["label"] = list[i].label;
                row["owner"] = list[i].owner;
                row["injected"] = list[i].injected;
                res[i + 1] = row;
            }
            return res;
        });
        ui["toast"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            string msg = args.Count >= 1 && !args[0].IsNil() ? (args[0].CastToString() ?? "") : "";
            int durationMs = args.Count >= 2 && args[1].Type == DataType.Number ? (int)args[1].Number : 3500;
            int kind = args.Count >= 3 && args[2].Type == DataType.Number ? (int)args[2].Number : 3;
            ModSdkExtensions.ShowToast(msg, durationMs, kind);
            return DynValue.Nil;
        });
        ui["activeToast"] = (Func<string>)(() => ModSdkExtensions.ActiveToast);
        ui["confirm"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            string title = args.Count >= 1 && !args[0].IsNil() ? (args[0].CastToString() ?? "ModTheMew") : "ModTheMew";
            string msg = args.Count >= 2 && !args[1].IsNil() ? (args[1].CastToString() ?? "") : "";
            Closure? onYes = args.Count >= 3 && args[2].Type == DataType.Function ? args[2].Function : null;
            Closure? onNo = args.Count >= 4 && args[3].Type == DataType.Function ? args[3].Function : null;
            return DynValue.NewBoolean(ModSdkExtensions.ShowConfirmDialog(title, msg, onYes, onNo));
        });

        // ── Localization & String Overrides API (mew.text) ───────────
        var textTbl = new Table(_lua);
        mew["text"] = textTbl;
        textTbl["language"] = (Func<string>)(() => ModSdkExtensions.CurrentLanguage);
        textTbl["set"] = (Action<string, string>)((k, v) => ModSdkExtensions.SetTextOverride(k, v));
        textTbl["get"] = (Func<string, DynValue>)(k =>
        {
            string? v = ModSdkExtensions.GetTextOverride(k);
            return v != null ? DynValue.NewString(v) : DynValue.Nil;
        });
        textTbl["remove"] = (Func<string, bool>)(k => ModSdkExtensions.RemoveTextOverride(k));
        textTbl["all"] = (Func<Table>)(() =>
        {
            var res = new Table(_lua);
            foreach (var kv in ModSdkExtensions.GetAllTextOverrides())
                res[kv.Key] = kv.Value;
            return res;
        });
        textTbl["patch"] = (Func<Table, int>)(tbl =>
        {
            int count = 0;
            foreach (var pair in tbl.Pairs)
            {
                if (pair.Key.Type == DataType.String && !pair.Value.IsNil())
                {
                    ModSdkExtensions.SetTextOverride(pair.Key.String, pair.Value.CastToString() ?? "");
                    count++;
                }
            }
            return count;
        });

        // ── Audio & Radio Music API (mew.audio) ──────────────────────
        var audioTbl = new Table(_lua);
        mew["audio"] = audioTbl;
        audioTbl["nextSong"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            double fadeSec = args.Count >= 1 && args[0].Type == DataType.Number ? args[0].Number : 1.0;
            return DynValue.NewBoolean(ModSdkExtensions.TryNextRadioSong(fadeSec));
        });
        audioTbl["loadSfxSet"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            if (args.Count < 1) return DynValue.NewBoolean(false);
            string gonPath = args[0].CastToString() ?? "";
            bool preload = args.Count < 2 || args[1].IsNil() || (args[1].Type == DataType.Boolean ? args[1].Boolean : args[1].CastToBool());
            return DynValue.NewBoolean(ModSdkExtensions.TryLoadSfxSet(gonPath, preload));
        });
        audioTbl["playSfx"] = (Func<string, bool>)(sfxName =>
        {
            if (string.IsNullOrWhiteSpace(sfxName)) return false;
            EmitCustomDict("audio.playSfx", new Dictionary<string, object?> { ["name"] = sfxName.Trim() });
            return CombatHooks.IsCommandReady && CombatHooks.ExecuteCommand($"playsound {sfxName.Trim()}");
        });
        audioTbl["loadedSets"] = (Func<Table>)(() =>
        {
            var res = new Table(_lua);
            var list = ModSdkExtensions.GetLoadedSfxSets();
            for (int i = 0; i < list.Count; i++) res[i + 1] = list[i];
            return res;
        });
        audioTbl["status"] = (Func<Table>)(() =>
        {
            var t = new Table(_lua);
            var sets = ModSdkExtensions.GetLoadedSfxSets();
            t["audioCoreReady"] = ModSdkExtensions.CapturedAudioCore != 0;
            t["mewsicReady"] = ModSdkExtensions.CapturedMewsic != 0;
            t["loadedSetCount"] = sets.Count;
            var arr = new Table(_lua);
            for (int i = 0; i < sets.Count; i++) arr[i + 1] = sets[i];
            t["loadedSets"] = arr;
            return t;
        });

        // ── VFX & Combat Speed API (mew.vfx) ─────────────────────────
        var vfxTbl = new Table(_lua);
        mew["vfx"] = vfxTbl;
        vfxTbl["banner"] = ui["toast"];
        vfxTbl["combatSpeed"] = (Func<double>)(() => ModSdkExtensions.GetCombatSpeed());
        vfxTbl["setCombatSpeed"] = (Func<double, bool>)(mult => ModSdkExtensions.SetCombatSpeed(mult));
        vfxTbl["clearEffects"] = (Action)(() => GameControl.ClearCatEffects());

        // ── Built-In Native In-Game Menu & Zero-`-dev_mode` Arena API (mew.menu) ──
        var menu = new Table(_lua);
        mew["menu"] = menu;
        menu["openVsArena"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext _, CallbackArguments args) =>
        {
            bool showLobby = args.Count < 1 || args[0].IsNil() || (args[0].Type == DataType.Boolean ? args[0].Boolean : args[0].CastToBool());
            return DynValue.NewBoolean(InGameMenu.RequestOpenVsArena(showLobby));
        });
        menu["leaveVsArena"] = (Func<bool>)(() => InGameMenu.RequestLeaveVsArena());
        menu["state"] = (Func<Table>)(() =>
        {
            var st = InGameMenu.GetMenuState();
            var t = new Table(_lua);
            t["installed"] = st.TryGetValue("installed", out var vInst) && vInst is bool bInst ? bInst : InGameMenu.IsInstalled;
            t["hooksOk"] = st.TryGetValue("hooksOk", out var vHooks) && vHooks is bool bHooks ? bHooks : InGameMenu.HooksOk;
            t["inVsBattle"] = st.TryGetValue("inVsBattle", out var vVs) && vVs is bool bVs ? bVs : InGameMenu.IsInVsBattle;
            t["originScene"] = st.TryGetValue("originScene", out var vOrig) && vOrig is string sOrig ? sOrig : (InGameMenu.OriginScene ?? "");
            t["titleButtonInjected"] = st.TryGetValue("titleButtonInjected", out var vTitle) && vTitle is bool bTitle ? bTitle : InGameMenu.TitleButtonInjected;
            t["houseButtonInjected"] = st.TryGetValue("houseButtonInjected", out var vHouse) && vHouse is bool bHouse ? bHouse : InGameMenu.HouseButtonInjected;
            t["pauseButtonInjected"] = st.TryGetValue("pauseButtonInjected", out var vPause) && vPause is bool bPause ? bPause : InGameMenu.PauseButtonInjected;
            t["activeScene"] = st.TryGetValue("activeScene", out var vAct) && vAct is string sAct ? sAct : (InGameMenu.ActiveScene ?? "");
            t["hasDirector"] = st.TryGetValue("hasDirector", out var vDir) && vDir is bool bDir ? bDir : InGameMenu.HasDirector;
            t["lastError"] = st.TryGetValue("lastError", out var vErr) && vErr is string sErr ? sErr : (InGameMenu.LastError ?? "");
            return t;
        });

        // Bind any native C-ABI extensions registered via MTM_RegisterNativeFn
        _mewTable = mew;
        CoreBridge.BindAllToLua(_lua, mew);

        _lua.Globals["mew"] = mew;

        // Wire high-level class-scoped Lua combat hook router (`mew.classes.register`, `attachHooks`, `unregister`)
        // so both brand-new Lua custom classes and external NexusMods `.gon` classes share one clean EventBus API.
        _lua.DoString(@"
            do
                local cls = mew.classes
                local hookSubsByClass = {}

                local function clearHooks(classId)
                    local key = string.lower(tostring(classId or ''))
                    local subs = hookSubsByClass[key]
                    if type(subs) == 'table' then
                        for _, sid in ipairs(subs) do
                            pcall(mew.hooks.off, sid)
                        end
                        hookSubsByClass[key] = nil
                    end
                    cls._markHooks(classId, false)
                end

                local function matchesClass(ptr, targetLower)
                    if not ptr or ptr == '' or ptr == '0x0' then return false end
                    local insp = mew.combat and mew.combat.inspect and mew.combat.inspect(ptr) or nil
                    if not insp then return false, nil end
                    if targetLower == '*' then return true, insp end
                    local cname = string.lower(tostring(insp.className or (insp.catData and insp.catData.collar) or ''))
                    return cname == targetLower, insp
                end

                local HOOK_MAP = {
                    onBeginTurn      = { event = 'combat.beginTurn',       phase = 'postfix', ptrField = 'charPtr' },
                    onEndTurn        = { event = 'combat.endTurn',         phase = 'postfix', ptrField = 'charPtr' },
                    onDealDamage     = { event = 'combat.receiveDamage',   phase = 'prefix',  ptrField = 'sourcePtr', otherField = 'targetPtr' },
                    onReceiveDamage  = { event = 'combat.receiveDamage',   phase = 'prefix',  ptrField = 'targetPtr', otherField = 'sourcePtr' },
                    onHeal           = { event = 'combat.heal',            phase = 'postfix', ptrField = 'targetPtr', otherField = 'sourcePtr' },
                    onCrit           = { event = 'combat.crit',            phase = 'postfix', ptrField = 'sourcePtr', otherField = 'targetPtr' },
                    onMiss           = { event = 'combat.miss',            phase = 'postfix', ptrField = 'sourcePtr', otherField = 'targetPtr' },
                    onMove           = { event = 'combat.move',            phase = 'postfix', ptrField = 'charPtr' },
                    onFacingChanged  = { event = 'combat.facingChanged',   phase = 'postfix', ptrField = 'charPtr' },
                    onSpawn          = { event = 'combat.spawnCharacter',  phase = 'postfix', ptrField = 'spawnedPtr' },
                    onApplyStatus    = { event = 'combat.applyStatus',     phase = 'prefix',  ptrField = 'targetPtr' },
                    onAbilityTrigger = { event = 'combat.abilityTrigger',  phase = 'prefix',  ptrField = 'sourcePtr' },
                    onCharacterDie   = { event = 'combat.characterDie',    phase = 'prefix',  ptrField = 'charPtr' },
                }

                function cls.attachHooks(classId, hooksTbl, priority)
                    if type(classId) ~= 'string' or classId == '' or type(hooksTbl) ~= 'table' then
                        return false, 'classId and hooks table are required'
                    end
                    clearHooks(classId)
                    local targetLower = string.lower(classId)
                    local prio = tonumber(priority) or 90
                    local subs = {}
                    for hookName, fn in pairs(hooksTbl) do
                        local spec = HOOK_MAP[hookName]
                        if spec and type(fn) == 'function' then
                            local subFn = (spec.phase == 'prefix') and mew.hooks.prefix or mew.hooks.postfix
                            local sid = subFn(spec.event, function(ctx)
                                if type(ctx) ~= 'table' then return end
                                local okMatch, actorInsp = matchesClass(ctx[spec.ptrField], targetLower)
                                if not okMatch then return end
                                local otherInsp = nil
                                if spec.otherField and ctx[spec.otherField] and ctx[spec.otherField] ~= '0x0' then
                                    otherInsp = mew.combat.inspect(ctx[spec.otherField])
                                end
                                return fn(ctx, actorInsp, otherInsp)
                            end, prio)
                            table.insert(subs, sid)
                        end
                    end
                    if #subs > 0 then
                        hookSubsByClass[targetLower] = subs
                        cls._markHooks(classId, true)
                    end
                    return true, subs
                end

                function cls.register(spec)
                    if type(spec) ~= 'table' or type(spec.id) ~= 'string' or spec.id == '' then
                        return false, 'spec table with non-empty id is required'
                    end
                    clearHooks(spec.id)
                    local ok, entryOrErr = cls._registerNative(spec)
                    if not ok then
                        return false, entryOrErr
                    end
                    if type(spec.hooks) == 'table' then
                        cls.attachHooks(spec.id, spec.hooks, spec.priority)
                    end
                    pcall(mew.hooks.emit, 'classes.registered', {
                        id = spec.id,
                        contentHash = cls.contentHash(),
                    })
                    return true, entryOrErr
                end

                function cls.unregister(classId)
                    clearHooks(classId)
                    return cls._unregisterNative(classId)
                end
            end
        ");

        // Override print to route through our log
        _lua.Globals["print"] = CallbackFunction.FromDelegate(_lua, (ScriptExecutionContext ctx, CallbackArguments args) =>
        {
            var parts = new List<string>();
            for (int i = 0; i < args.Count; i++)
                parts.Add(args[i].ToPrintString());
            ModTheMewCore.Log($"[Lua] {string.Join("\t", parts)}");
            return DynValue.Nil;
        });
    }

    // ── Helpers ────────────────────────────────────────────────────

    private static string? OptLuaString(CallbackArguments args, int index)
    {
        if (index < 0 || index >= args.Count) return null;
        var v = args[index];
        if (v.IsNil() || v.Type == DataType.Void) return null;
        string? s = v.CastToString();
        return string.IsNullOrWhiteSpace(s) ? null : s;
    }

    private static byte[] DecodeBase64OrUtf8Bytes(string rawPayload)
    {
        if (string.IsNullOrEmpty(rawPayload))
            return Array.Empty<byte>();

        try
        {
            return Convert.FromBase64String(rawPayload);
        }
        catch
        {
            // Support URL-safe base64 (`-`/`_`, optional `=` padding) before falling back to raw UTF-8
            bool looksBase64Url = true;
            for (int i = 0; i < rawPayload.Length; i++)
            {
                char c = rawPayload[i];
                bool ok = (c >= 'A' && c <= 'Z') ||
                          (c >= 'a' && c <= 'z') ||
                          (c >= '0' && c <= '9') ||
                          c == '+' || c == '/' || c == '-' || c == '_' || c == '=';
                if (!ok) { looksBase64Url = false; break; }
            }

            if (looksBase64Url && (rawPayload.Contains('-') || rawPayload.Contains('_')) && (rawPayload.Length % 4 != 1))
            {
                string norm = rawPayload.Replace('-', '+').Replace('_', '/');
                int mod = norm.Length % 4;
                if (mod == 2) norm += "==";
                else if (mod == 3) norm += "=";
                try { return Convert.FromBase64String(norm); }
                catch { }
            }

            return System.Text.Encoding.UTF8.GetBytes(rawPayload);
        }
    }

    private static Table BuildInspectionTable(Script lua, CombatHooks.CharacterInspection insp)
    {
        var t = new Table(lua);
        t["name"] = insp.Name;
        t["internalName"] = insp.InternalName;
        t["className"] = insp.ClassName;
        t["ptr"] = $"0x{insp.CharPtr:X}";
        t["hp"] = insp.Hp;
        t["maxHp"] = insp.MaxHp;
        t["shield"] = insp.Shield;
        t["divineShield"] = insp.DivineShield;
        t["dead"] = insp.Dead;
        t["isPlayer"] = insp.IsPlayerCat;
        t["isSummon"] = insp.IsSummon;
        t["type"] = insp.Type;
        t["faction"] = insp.Faction;
        t["brainFaction"] = insp.BrainFaction;
        t["displayedFaction"] = insp.DisplayedFaction;
        t["hasTile"] = insp.HasTile;
        t["tileX"] = insp.TileX;
        t["tileY"] = insp.TileY;
        t["facingX"] = insp.FacingX;
        t["facingY"] = insp.FacingY;
        t["entityPtr"] = $"0x{insp.EntityPtr:X}";
        t["worldPtr"] = $"0x{insp.WorldPtr:X}";
        t["tacticsObjPtr"] = $"0x{insp.TacticsObjPtr:X}";
        t["brainPtr"] = $"0x{insp.BrainPtr:X}";
        t["brainType"] = insp.BrainTypeName;
        t["catDataPtr"] = $"0x{insp.CatDataPtr:X}";
        t["gonDefName"] = insp.GonDefName;

        if (insp.HasCatData)
        {
            string saveIdStr = insp.IsClone ? "~0ULL" : insp.CatSaveId.ToString();
            t["saveId"] = saveIdStr;
            t["catFlags"] = (double)insp.CatFlags;

            var cdTbl = new Table(lua);
            cdTbl["ptr"] = $"0x{insp.CatDataPtr:X}";
            cdTbl["saveId"] = saveIdStr;
            cdTbl["isClone"] = insp.IsClone;
            cdTbl["flags"] = (double)insp.CatFlags;
            cdTbl["level"] = insp.CatLevel;
            cdTbl["collar"] = insp.CatCollar;
            t["catData"] = cdTbl;
        }

        var abilTbl = new Table(lua);
        for (int i = 0; i < insp.Abilities.Count; i++)
            abilTbl[i + 1] = insp.Abilities[i];
        t["abilities"] = abilTbl;

        var compTbl = new Table(lua);
        var statusTbl = new Table(lua);
        var passiveTbl = new Table(lua);
        int statusIdx = 1;
        int passiveIdx = 1;

        for (int i = 0; i < insp.Components.Count; i++)
        {
            var c = insp.Components[i];
            var row = BuildComponentRow(lua, c);
            compTbl[i + 1] = row;

            if (!c.Deleted && !c.PendingRemoval)
            {
                if (c.IsStatus)
                    statusTbl[statusIdx++] = row;
                else if (c.IsPassive)
                    passiveTbl[passiveIdx++] = row;
            }
        }

        t["components"] = compTbl;
        t["statuses"] = statusTbl;
        t["passives"] = passiveTbl;
        return t;
    }

    private static Table BuildComponentRow(Script lua, CombatHooks.ComponentInspection c)
    {
        var row = new Table(lua);
        row["ptr"] = $"0x{c.Ptr:X}";
        row["vtablePtr"] = $"0x{c.VtablePtr:X}";
        row["vtableRva"] = $"0x{c.VtableRva:X}";
        row["typeId"] = c.TypeId;
        row["typeName"] = c.TypeName;
        row["rawRttiName"] = c.RawRttiName;
        row["objId"] = (double)c.ObjId;
        row["enabled"] = c.Enabled;
        row["deleted"] = c.Deleted;
        row["started"] = c.Started;
        row["isPassive"] = c.IsPassive;
        row["isStatus"] = c.IsStatus;
        row["isPassiveOrStatus"] = c.IsPassiveOrStatus;
        if (c.IsPassiveOrStatus)
        {
            row["priority"] = c.Priority;
            row["stacks"] = c.Stacks;
            row["pendingRemoval"] = c.PendingRemoval;
        }
        return row;
    }

    private static PortableTurnAction LuaTableToPortableAction(Table tbl)
    {
        int actionKind = ReadLuaInt(tbl, "actionKind", ReadLuaInt(tbl, "kind", 0));
        int slotKind = ReadLuaInt(tbl, "slotKind", ActionCodec.SLOT_NONE);
        int slotIndex = ReadLuaInt(tbl, "slotIndex", -1);
        string gonName = tbl.Get("abilityGonName").Type == DataType.String ? tbl.Get("abilityGonName").String : "";
        int actorIdx = ReadLuaInt(tbl, "actorIndex", -1);
        ulong actorSaveId = ParseLuaU64(tbl.Get("actorSaveId"), 0);
        int tileX = ReadLuaInt(tbl, "tileX", 0);
        int tileY = ReadLuaInt(tbl, "tileY", 0);

        int orient;
        if (tbl.Get("orient").Type == DataType.Number)
        {
            orient = (int)tbl.Get("orient").Number;
        }
        else
        {
            int ox = ReadLuaInt(tbl, "orientX", 0);
            int oy = ReadLuaInt(tbl, "orientY", 0);
            orient = ActionCodec.PackOrient(ox, oy);
        }

        int facingX = ReadLuaInt(tbl, "facingX", 0);
        int facingY = ReadLuaInt(tbl, "facingY", 0);
        ulong rngBefore = tbl.Get("rngHashBefore").IsNil()
            ? SyncEngine.ComputeRngHash()
            : ParseLuaHexOrU64(tbl.Get("rngHashBefore"), 0);
        ulong boardBefore = tbl.Get("boardHashBefore").IsNil()
            ? SyncEngine.ComputeBoardHash(out _)
            : ParseLuaHexOrU64(tbl.Get("boardHashBefore"), 0);

        return new PortableTurnAction
        {
            ActionKind = actionKind,
            SlotKind = slotKind,
            SlotIndex = slotIndex,
            AbilityGonName = gonName,
            ActorIndex = actorIdx,
            ActorSaveId = actorSaveId,
            TileX = tileX,
            TileY = tileY,
            Orient = orient,
            FacingX = facingX,
            FacingY = facingY,
            RngHashBefore = rngBefore,
            BoardHashBefore = boardBefore,
        };
    }

    private static Table PortableActionToLuaTable(Script lua, PortableTurnAction pta)
    {
        ActionCodec.UnpackOrient(pta.Orient, out int ox, out int oy);
        var t = new Table(lua);
        t["actionKind"] = pta.ActionKind;
        t["slotKind"] = pta.SlotKind;
        t["slotIndex"] = pta.SlotIndex;
        t["abilityGonName"] = pta.AbilityGonName;
        t["actorIndex"] = pta.ActorIndex;
        t["actorSaveId"] = pta.ActorSaveId == ulong.MaxValue ? "~0ULL" : pta.ActorSaveId.ToString();
        t["tileX"] = pta.TileX;
        t["tileY"] = pta.TileY;
        t["orient"] = pta.Orient;
        t["orientX"] = ox;
        t["orientY"] = oy;
        t["facingX"] = pta.FacingX;
        t["facingY"] = pta.FacingY;
        t["rngHashBefore"] = $"{pta.RngHashBefore:X16}";
        t["boardHashBefore"] = $"{pta.BoardHashBefore:X16}";
        return t;
    }

    private static Table BoardSnapshotToLuaTable(Script lua, BoardSnapshot snap)
    {
        var t = new Table(lua);
        t["turnNumber"] = snap.TurnNumber;
        t["boardHash"] = $"{snap.BoardHash:X16}";
        t["rngHash"] = $"{snap.RngHash:X16}";

        var rngTbl = new Table(lua);
        for (int i = 0; i < 8; i++)
            rngTbl[i + 1] = (double)(snap.RngState != null && i < snap.RngState.Length ? snap.RngState[i] : 0u);
        t["rngState"] = rngTbl;

        var unitsTbl = new Table(lua);
        for (int i = 0; i < snap.Units.Count; i++)
        {
            var u = snap.Units[i];
            var row = new Table(lua);
            row["saveId"] = u.SaveId == ulong.MaxValue ? "~0ULL" : u.SaveId.ToString();
            row["name"] = u.Name;
            row["faction"] = u.Faction;
            row["hp"] = u.Hp;
            row["maxHp"] = u.MaxHp;
            row["shield"] = u.Shield;
            row["dead"] = u.Dead;
            row["tileX"] = u.TileX;
            row["tileY"] = u.TileY;
            row["facingX"] = u.FacingX;
            row["facingY"] = u.FacingY;
            if (u.CharPtr != 0)
                row["ptr"] = $"0x{u.CharPtr:X}";
            unitsTbl[i + 1] = row;
        }
        t["unitCount"] = snap.Units.Count;
        t["units"] = unitsTbl;
        t["hex"] = BoardSync.EncodeSnapshotHex(snap);
        return t;
    }

    private static BoardSnapshot LuaTableToBoardSnapshot(Table tbl)
    {
        var rng = new uint[8];
        DynValue rngVal = tbl.Get("rngState");
        if (rngVal.Type == DataType.Table)
        {
            for (int i = 0; i < 8; i++)
            {
                DynValue w = rngVal.Table.Get(i + 1);
                if (w.Type == DataType.Number)
                    rng[i] = (uint)(long)w.Number;
                else if (w.Type == DataType.String)
                    rng[i] = (uint)ParseLuaHexOrU64(w, 0);
            }
        }

        var units = new List<UnitSyncState>();
        DynValue unitsVal = tbl.Get("units");
        if (unitsVal.Type == DataType.Table)
        {
            for (int i = 1; ; i++)
            {
                DynValue rowVal = unitsVal.Table.Get(i);
                if (rowVal.Type != DataType.Table) break;
                Table row = rowVal.Table;
                units.Add(new UnitSyncState
                {
                    SaveId = ParseLuaU64(row.Get("saveId"), 0),
                    Name = row.Get("name").Type == DataType.String ? row.Get("name").String : "",
                    Faction = ReadLuaInt(row, "faction", 0),
                    Hp = ReadLuaInt(row, "hp", 0),
                    MaxHp = ReadLuaInt(row, "maxHp", 0),
                    Shield = ReadLuaInt(row, "shield", 0),
                    Dead = row.Get("dead").Type == DataType.Boolean && row.Get("dead").Boolean,
                    TileX = ReadLuaInt(row, "tileX", 0),
                    TileY = ReadLuaInt(row, "tileY", 0),
                    FacingX = ReadLuaInt(row, "facingX", 0),
                    FacingY = ReadLuaInt(row, "facingY", 0),
                });
            }
        }

        ulong rngHash = ParseLuaHexOrU64(tbl.Get("rngHash"), 0);
        if (rngHash == 0)
            rngHash = SyncEngine.ComputeRngHashFromWords(rng);

        return new BoardSnapshot
        {
            TurnNumber = ReadLuaInt(tbl, "turnNumber", 0),
            BoardHash = ParseLuaHexOrU64(tbl.Get("boardHash"), 0),
            RngHash = rngHash,
            RngState = rng,
            Units = units,
        };
    }

    private static int ReadLuaInt(Table tbl, string key, int fallback)
    {
        DynValue v = tbl.Get(key);
        return v.Type == DataType.Number ? (int)v.Number : fallback;
    }

    private static ulong[] ParseLuaSaveIdList(DynValue val)
    {
        if (val == null || val.Type != DataType.Table)
            return Array.Empty<ulong>();

        var list = new List<ulong>();
        Table tbl = val.Table;
        for (int i = 1; ; i++)
        {
            DynValue elem = tbl.Get(i);
            if (elem.IsNil()) break;

            if (elem.Type == DataType.Table)
            {
                DynValue idField = !elem.Table.Get("id").IsNil() ? elem.Table.Get("id") : elem.Table.Get("catId");
                ulong parsed = ParseLuaU64(idField, 0);
                if (parsed > 0) list.Add(parsed);
            }
            else
            {
                ulong parsed = ParseLuaU64(elem, 0);
                if (parsed > 0) list.Add(parsed);
            }
        }
        return list.ToArray();
    }

    private static ulong ParseLuaU64(DynValue v, ulong fallback)
    {
        if (v.Type == DataType.Number)
            return v.Number < 0 ? ulong.MaxValue : (ulong)v.Number;
        if (v.Type == DataType.String)
        {
            string s = v.String.Trim();
            if (s == "~0ULL" || s == "-1") return ulong.MaxValue;
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
                ulong.TryParse(s.Substring(2), System.Globalization.NumberStyles.HexNumber, null, out ulong hexVal))
                return hexVal;
            if (ulong.TryParse(s, out ulong decVal))
                return decVal;
        }
        return fallback;
    }

    private static ulong ParseLuaHexOrU64(DynValue v, ulong fallback)
    {
        if (v.Type == DataType.Number)
            return (ulong)v.Number;
        if (v.Type == DataType.String)
        {
            string s = v.String.Trim();
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                s = s.Substring(2);
            if (ulong.TryParse(s, System.Globalization.NumberStyles.HexNumber, null, out ulong hv))
                return hv;
            if (ulong.TryParse(s, out ulong dv))
                return dv;
        }
        return fallback;
    }

    private static CatData CatInfoToCatData(CatDatabase.CatInfo cat)
    {
        var cd = new CatData
        {
            id = cat.Id,
            name = cat.Name,
            sprite = cat.Sprite,
            colorScheme = cat.ColorScheme,
            className = cat.Collar,
            level = cat.Level,
            gender = cat.Sex,
            lifestage = cat.Lifestage,
            flags = cat.Flags,
            isRetired = cat.IsRetired,
            isDead = cat.IsDead,
            isDonated = cat.IsDonated,
            isTrashed = cat.IsTrashed,
            onAdventure = cat.OnAdventure,
            isVsEligible = cat.IsVsEligible,
            birthday = cat.Birthday,
            coi = cat.Coi,
            voice = cat.Voice,
            blobSize = cat.BlobSize,
            str = cat.TotalStats[0],
            dex = cat.TotalStats[1],
            con = cat.TotalStats[2],
            @int = cat.TotalStats[3],
            spd = cat.TotalStats[4],
            cha = cat.TotalStats[5],
            lck = cat.TotalStats[6],
            equipment = new Dictionary<string, string>(cat.Equipment),
        };

        foreach (var a in cat.BasicAbilities)
        {
            if (a.StartsWith("Default")) continue;
            if (cd.attack == "") cd.attack = a;
        }
        if (cat.Spells.Count > 0) cd.spell0 = cat.Spells[0];
        if (cat.Spells.Count > 1) cd.spell1 = cat.Spells[1];
        if (cat.Spells.Count > 2) cd.spell2 = cat.Spells[2];
        if (cat.Spells.Count > 3) cd.spell3 = cat.Spells[3];
        if (cat.Passives.Count > 0) cd.passive0 = cat.Passives[0];
        if (cat.Passives.Count > 1) cd.passive1 = cat.Passives[1];
        if (cat.Mutations.Count > 0) cd.disorder0 = cat.Mutations[0];
        if (cat.Mutations.Count > 1) cd.disorder1 = cat.Mutations[1];

        return cd;
    }

    // ── Hot Reload ───────────────────────────────────────────────────

    private static void SetupWatcher()
    {
        if (!Directory.Exists(_scriptsDir)) return;

        try
        {
            _watcher = new FileSystemWatcher(_scriptsDir, "*.*");
            _watcher.IncludeSubdirectories = true;
            _watcher.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName;
            _watcher.Changed += OnScriptChanged;
            _watcher.Created += OnScriptChanged;
            _watcher.Renamed += OnScriptChanged;
            _watcher.EnableRaisingEvents = true;
            ModTheMewCore.Log("[Lua] Hot-reload watcher active (recursive: *.lua, *.json)");
        }
        catch (Exception ex)
        {
            ModTheMewCore.Log($"[Lua] Watcher setup failed: {ex.Message}");
        }
    }

    private static long _lastReloadTick;

    private static void OnScriptChanged(object sender, FileSystemEventArgs e)
    {
        string ext = Path.GetExtension(e.Name ?? "");
        if (!ext.Equals(".lua", StringComparison.OrdinalIgnoreCase) &&
            !ext.Equals(".json", StringComparison.OrdinalIgnoreCase))
            return;

        // Ignore self-triggered atomic writes to mod.config (`lua_mods/<id>/config.json`)
        long now = Environment.TickCount64;
        string baseName = Path.GetFileName(e.Name ?? "");
        if (baseName.Equals("config.json", StringComparison.OrdinalIgnoreCase) &&
            now - ModStorage.LastWriteTick < 2000)
            return;

        // Debounce — ignore events within 1.5 seconds of last reload
        if (now - _lastReloadTick < 1500) return;
        _lastReloadTick = now;

        // Extra delay for file to finish writing
        System.Threading.Thread.Sleep(300);

        ModTheMewCore.Log($"[Lua] Hot-reloading due to change: {e.Name}");

        ModRegistry.ScheduleReloadOnMainThread();
    }

    // ── Eval ─────────────────────────────────────────────────────────

    /// <summary>Execute arbitrary Lua code. Used by "lua &lt;code&gt;" console command and HUD.</summary>
    public static void Eval(string code)
    {
        string res = EvalWithResult(code, out string? err);
        if (err != null)
            ModTheMewCore.Log($"[Lua] Error: {err}");
        else if (!string.IsNullOrEmpty(res))
            ModTheMewCore.Log($"[Lua] = {res}");
    }

    /// <summary>Execute arbitrary Lua code and return its string result or error (used by DevRpc).</summary>
    public static string EvalWithResult(string code, out string? error)
    {
        error = null;
        lock (_luaLock)
        {
            if (_lua == null) { error = "Engine not ready"; return ""; }
            try
            {
                var result = _lua.DoString(code);
                if (result != null && result.Type != DataType.Void && result.Type != DataType.Nil)
                    return result.Type == DataType.String ? result.String : result.ToDebugPrintString();
                return "";
            }
            catch (ScriptRuntimeException ex)
            {
                error = ex.DecoratedMessage;
                UiAutomation.RecordLuaError("Eval", ex.DecoratedMessage);
                return "";
            }
            catch (SyntaxErrorException ex)
            {
                error = ex.DecoratedMessage;
                UiAutomation.RecordLuaError("EvalSyntax", ex.DecoratedMessage);
                return "";
            }
            catch (Exception ex)
            {
                error = ex.Message;
                UiAutomation.RecordLuaError("EvalEx", ex.Message);
                return "";
            }
        }
    }

    // ── Structured Hook Dispatch (EventBus prefix / postfix) ─────────

    public static bool DispatchHookPrefix(string eventName, Action<Table> populate, out Table? ctx)
    {
        ctx = null;
        if (!EventBus.HasSubscribers(eventName, postfix: false) &&
            !EventBus.HasSubscribers(eventName, postfix: true))
            return false;

        lock (_luaLock)
        {
            if (_lua == null) return false;
            ctx = new Table(_lua);
            populate(ctx);
            return EventBus.DispatchPrefix(eventName, ctx);
        }
    }

    public static void DispatchHookPostfix(string eventName, Table? ctx)
    {
        if (ctx == null || !EventBus.HasSubscribers(eventName, postfix: true)) return;
        lock (_luaLock)
        {
            if (_lua == null || ctx.OwnerScript != _lua) return;
            EventBus.DispatchPostfix(eventName, ctx);
        }
    }

    public static void DispatchHookPostfixFresh(string eventName, Action<Table> populate)
    {
        if (!EventBus.HasSubscribers(eventName, postfix: true)) return;
        lock (_luaLock)
        {
            if (_lua == null) return;
            var ctx = new Table(_lua);
            populate(ctx);
            EventBus.DispatchPostfix(eventName, ctx);
        }
    }

    public static void DispatchNetEvent(VsTransport.NetEvent ev)
    {
        string evName = ev.Kind switch
        {
            "connected"    => "net.connected",
            "disconnected" => "net.disconnected",
            _              => "net.message",
        };
        if (!EventBus.HasSubscribers(evName, postfix: false) &&
            !EventBus.HasSubscribers(evName, postfix: true))
            return;

        lock (_luaLock)
        {
            if (_lua == null) return;
            var ctx = new Table(_lua);
            ctx["kind"] = ev.Kind;
            ctx["type"] = ev.MsgType;
            ctx["payload"] = ev.Payload;
            ctx["isBinary"] = ev.IsBinary;
            if (ev.RawPayload.Length > 0 && ev.IsBinary)
                ctx["rawHex"] = Convert.ToHexString(ev.RawPayload);
            ctx["remote"] = ev.Remote;
            EventBus.EmitCustom(evName, ctx);
        }
    }

    public static void DispatchP2pPacket(SteamP2pTransport.P2pPacket pkt)
    {
        const string evName = "net.p2p";
        if (!EventBus.HasSubscribers(evName, postfix: false) &&
            !EventBus.HasSubscribers(evName, postfix: true))
            return;

        lock (_luaLock)
        {
            if (_lua == null) return;
            var ctx = new Table(_lua);
            ctx["senderSteamId"] = $"0x{pkt.SenderSteamId:X16}";
            ctx["remote"] = pkt.SenderEndpoint;
            ctx["channel"] = pkt.Channel;
            ctx["size"] = pkt.Data.Length;
            ctx["payload"] = System.Text.Encoding.UTF8.GetString(pkt.Data);
            ctx["rawHex"] = Convert.ToHexString(pkt.Data);
            EventBus.EmitCustom(evName, ctx);
        }
    }

    public static bool EmitNativeEvent(string eventName, string payload)
    {
        if (!EventBus.HasSubscribers(eventName, postfix: false) &&
            !EventBus.HasSubscribers(eventName, postfix: true))
            return true;

        lock (_luaLock)
        {
            if (_lua == null) return true;
            var ctx = new Table(_lua);
            ctx["payload"] = payload;
            return EventBus.EmitCustom(eventName, ctx);
        }
    }

    public static bool EmitCustomDict(string eventName, Dictionary<string, object?> fields)
    {
        if (!EventBus.HasSubscribers(eventName, postfix: false) &&
            !EventBus.HasSubscribers(eventName, postfix: true))
            return true;

        lock (_luaLock)
        {
            if (_lua == null) return true;
            var ctx = new Table(_lua);
            foreach (var kv in fields)
                ctx[kv.Key] = ModStorage.ToDynValue(_lua, kv.Value);
            return EventBus.EmitCustom(eventName, ctx);
        }
    }

    public static void BindNativeExtension(CoreBridge.NativeFnEntry entry)
    {
        lock (_luaLock)
        {
            if (_lua != null && _mewTable != null)
                CoreBridge.BindSingle(_lua, _mewTable, entry);
        }
    }

    public static void InvokeClosureSafe(Closure? cb, string ownerMod, params DynValue[] args)
    {
        if (cb == null) return;
        lock (_luaLock)
        {
            if (_lua == null || cb.OwnerScript != _lua) return;
            try
            {
                cb.Call(args);
            }
            catch (ScriptRuntimeException ex)
            {
                string msg = $"[{ownerMod}] {ex.DecoratedMessage}";
                ModTheMewCore.Log($"[Lua] Callback error: {msg}");
                UiAutomation.RecordLuaError("Callback", msg);
            }
            catch (Exception ex)
            {
                string msg = $"[{ownerMod}] {ex.Message}";
                ModTheMewCore.Log($"[Lua] Callback exception: {msg}");
                UiAutomation.RecordLuaError("CallbackEx", msg);
            }
        }
    }

    // ── Legacy Event Dispatch (mew.events.on) ────────────────────────

    /// <summary>Fire a named event, calling all registered legacy Lua callbacks.</summary>
    public static void FireEvent(string name, params object[] args)
    {
        lock (_luaLock)
        {
            if (_lua == null) return;
            if (!_eventCallbacks.TryGetValue(name, out var callbacks)) return;

            var dynArgs = new DynValue[args.Length];
            for (int i = 0; i < args.Length; i++)
                dynArgs[i] = DynValue.FromObject(_lua, args[i]);

            foreach (var cb in callbacks)
            {
                try
                {
                    cb.Call(dynArgs);
                }
                catch (ScriptRuntimeException ex)
                {
                    ModTheMewCore.Log($"[Lua] Event '{name}' error: {ex.DecoratedMessage}");
                }
            }
        }
    }
}
