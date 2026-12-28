using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace ModTheMew;

/// <summary>
/// Retired-cat session cloning and arena spawning engine for VS mode.
///
/// Pipeline (verified against v1.1.21239 MewSaveFile::Load disassembly &amp; Character::IsEnemy):
///   1. Read raw LZ4-decompressed v19 cat blob from SQLite save (or remote peer transfer).
///   2. Allocate CatData (0xC58 B) on game heap via CatDataAlloc + CatDataCtor.
///   3. Deserialize via glaiel::SerializeCatData using a borrowed ByteStream
///      (readOwns = 0 so the game never frees our managed buffer) + CatVisuals::refresh_face
///      at `catData + 0x60` (`&amp;catData-&gt;appearance`).
///   4. Stamp SaveId (+0xC48) = ~0ULL (summon-clone marker) and clear dead/adventure
///      flags so battle settlement never mutates or deletes the player's saved cat.
///   5. Spawn Character via SpawnWithCatData(null, "PlayerCat", catData, world), assign
///      all three faction fields (+0x350/+0x354/+0x358) + kill_required (+0x365), place on tile
///      via TacticsMove (with move guard +0xEC0), orient via CharacterFace, RecomputeStats,
///      EntityStart, and TurnOrderAdd.
/// </summary>
public static unsafe class CatSpawner
{
    public const int CATDATA_SIZE       = 0xC58;
    public const int CATDATA_APPEARANCE = 0x60;  // glaiel::CatVisuals appearance (`this` for CatDataPostLoad!)
    public const int CATDATA_KILLED     = 0x7AC;
    public const int CATDATA_FLAGS      = 0xBF8;
    public const int CATDATA_SAVE_ID    = 0xC48;

    private const int BS_SIZE           = 0x200;
    private const int BS_MODE           = 0x00;
    private const int BS_READ_BUF       = 0x18;
    private const int BS_READ_OWNS      = 0x20;
    private const int BS_READ_LEN       = 0x24;
    private const int BS_READ_POS       = 0x28;
    private const int BS_OFSTREAM       = 0x30;
    private const int BS_SWAP_ELEM      = 0x140;

    public const int CHAR_ENTITY        = 0x18;
    public const int CHAR_WORLD         = 0x20;
    public const int CHAR_TOBJ          = 0x60;
    public const int CHAR_BRAIN         = 0x68;
    public const int CHAR_BOARD         = 0x80;
    public const int CHAR_DEF_GON       = 0x240;
    public const int GON_NAME           = 0x88;
    public const int CHAR_FACTION       = 0x350;
    public const int CHAR_BRAIN_FACTION = 0x354;
    public const int CHAR_DISP_FACTION  = 0x358;
    public const int CHAR_DISG_FACTION  = 0x35C;
    public const int CHAR_KILL_REQ      = 0x365;
    public const int CHAR_GUARD         = 0xEC0;
    private const int BOARD_W           = 0xB8;
    private const int BOARD_H           = 0xBC;

    private const int TYPEID_PLAYER_BRAIN = 1491;

    [StructLayout(LayoutKind.Sequential, Size = 32)]
    internal struct GameStdString
    {
        public fixed byte Buf[16];
        public ulong Size;
        public ulong Cap;
    }

    public sealed class SpawnResult
    {
        public bool Ok;
        public nint CharPtr;
        public string Name = "";
        public int TileX, TileY;
        public int Faction;
        public string Error = "";
    }

    /// <summary>Check if all required GameResolver targets for cloning/spawning are ready.</summary>
    public static bool IsReady(out string missing)
    {
        string[] req = {
            "CatDataAlloc", "CatDataCtor", "SerializeCatData", "OfstreamCtor", "ByteStreamDtor",
            "CatDataPostLoad", "SpawnWithCatData", "TacticsMove", "CharacterFace",
            "RecomputeStats", "EntityStart", "TurnOrderAdd"
        };
        foreach (var k in req)
        {
            var fn = GameResolver.Get(k);
            if (fn == null || !fn.Ok)
            {
                missing = k;
                return false;
            }
        }
        missing = "";
        return true;
    }

    /// <summary>Read active arena board dimensions (width, height) from any live fighter.</summary>
    public static bool TryGetBoardSize(out int width, out int height)
    {
        width = height = 0;
        foreach (nint ch in CombatHooks.GetOrderedFighterAddresses())
        {
            if (ch == 0 || !ModTheMewCore.IsReadablePub(ch + CHAR_BOARD, 8)) continue;
            nint board = *(nint*)(ch + CHAR_BOARD);
            if (board == 0 || !ModTheMewCore.IsReadablePub(board + BOARD_W, 8)) continue;
            int w = *(int*)(board + BOARD_W);
            int h = *(int*)(board + BOARD_H);
            if (w > 0 && w <= 64 && h > 0 && h <= 64)
            {
                width = w; height = h;
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Assign faction, brain_faction, displayed_faction, disguised_faction (-1), and kill_required
    /// so `Character::IsEnemy` (which compares brain_faction vs displayed_faction) lets P1 (faction 1)
    /// and P2 (faction 2) target and damage each other cleanly.
    /// </summary>
    public static bool ApplyVsFactionAndKillRequired(nint charPtr, int faction, bool killRequired = true)
    {
        if (charPtr == 0 || faction < 0) return false;
        if (!ModTheMewCore.IsReadablePub(charPtr + CHAR_FACTION, 0x18)) return false;

        *(int*)(charPtr + CHAR_FACTION) = faction;
        *(int*)(charPtr + CHAR_BRAIN_FACTION) = faction;
        *(int*)(charPtr + CHAR_DISP_FACTION) = faction;
        *(int*)(charPtr + CHAR_DISG_FACTION) = -1;
        *(byte*)(charPtr + CHAR_KILL_REQ) = (byte)(killRequired ? 1 : 0);
        return true;
    }

    /// <summary>
    /// Rebuild CombatMenu ability buttons for a PlayerBrain-controlled unit
    /// (`glaiel::PlayerBrain::RefreshButtons(bool)` / `C_AbilityUiBuild`).
    /// </summary>
    public static bool RefreshAbilityUi(nint charPtr, bool keepSelection = false)
    {
        if (charPtr == 0 || !ModTheMewCore.IsReadablePub(charPtr + CHAR_BRAIN, 8))
            return false;

        nint fnAddr = GameResolver.AbilityUiBuild;
        if (fnAddr == 0)
            return false;

        nint brain = *(nint*)(charPtr + CHAR_BRAIN);
        if (brain == 0 || !IsPlayerBrainInstance(brain))
            return false;

        try
        {
            ((delegate* unmanaged[Cdecl]<nint, byte, void>)fnAddr)(brain, (byte)(keepSelection ? 1 : 0));
            return true;
        }
        catch (Exception ex)
        {
            ModTheMewCore.Log($"[CatSpawner] RefreshAbilityUi warning: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Resolve a live `Ability*` on `charPtr` by its GON ability name via `Character::FindAbility`
    /// (`const std::string&amp;`, non-destructive), with automatic fallback to `ActionCodec.TryResolveLiveAbility`.
    /// </summary>
    public static nint FindAbilityByName(nint charPtr, string gonName, bool includeTemporary = true)
    {
        if (charPtr == 0 || string.IsNullOrWhiteSpace(gonName))
            return 0;

        nint findAddr = GameResolver.CharacterFindAbility;
        if (findAddr != 0 && ModTheMewCore.IsReadablePub(charPtr, 0x250))
        {
            byte[] utf8 = Encoding.ASCII.GetBytes(gonName);
            byte* sso = stackalloc byte[32];
            NativeMemory.Clear(sso, 32);
            nint heapBuf = 0;
            try
            {
                if (utf8.Length <= 15)
                {
                    for (int i = 0; i < utf8.Length; i++) sso[i] = utf8[i];
                    sso[utf8.Length] = 0;
                    *(ulong*)(sso + 16) = (ulong)utf8.Length;
                    *(ulong*)(sso + 24) = 15;
                }
                else
                {
                    heapBuf = Marshal.AllocHGlobal(utf8.Length + 1);
                    Marshal.Copy(utf8, 0, heapBuf, utf8.Length);
                    *(byte*)(heapBuf + utf8.Length) = 0;
                    *(nint*)(sso + 0) = heapBuf;
                    *(ulong*)(sso + 16) = (ulong)utf8.Length;
                    *(ulong*)(sso + 24) = (ulong)utf8.Length;
                }

                nint found = ((delegate* unmanaged[Cdecl]<nint, nint, byte, nint>)findAddr)(
                    charPtr, (nint)sso, (byte)(includeTemporary ? 1 : 0));
                if (found != 0)
                    return found;
            }
            catch
            {
                // Fall through to pure memory slot scan
            }
            finally
            {
                if (heapBuf != 0)
                    Marshal.FreeHGlobal(heapBuf);
            }
        }

        var probe = new PortableTurnAction
        {
            ActionKind = 2,
            SlotKind = ActionCodec.SLOT_NONE,
            SlotIndex = -1,
            AbilityGonName = gonName,
        };
        return ActionCodec.TryResolveLiveAbility(charPtr, probe, out nint fallbackPtr) ? fallbackPtr : 0;
    }

    /// <summary>Move an existing live fighter to (tileX, tileY) with re-entrancy guard.</summary>
    public static bool MoveUnit(nint charPtr, int tileX, int tileY)
    {
        var moveFn = GameResolver.Get("TacticsMove");
        if (moveFn == null || !moveFn.Ok || charPtr == 0) return false;
        if (!ModTheMewCore.IsReadablePub(charPtr + CHAR_TOBJ, 8)) return false;
        nint tobj = *(nint*)(charPtr + CHAR_TOBJ);
        if (tobj == 0) return false;

        int guard = 0;
        bool hasGuard = ModTheMewCore.IsReadablePub(charPtr + CHAR_GUARD, 4);
        if (hasGuard) { guard = *(int*)(charPtr + CHAR_GUARD); *(int*)(charPtr + CHAR_GUARD) = guard + 1; }
        try
        {
            ulong packed = ((ulong)(uint)tileY << 32) | (uint)tileX;
            ((delegate* unmanaged[Cdecl]<nint, ulong, byte, byte, void>)moveFn.Addr)(tobj, packed, 1, 0);
            return true;
        }
        catch { return false; }
        finally
        {
            if (hasGuard) *(int*)(charPtr + CHAR_GUARD) = guard;
        }
    }

    /// <summary>
    /// Spawn a session-cloned retired cat (from SQLite save by cat ID) onto the live
    /// combat arena. MUST be called on the main combat thread (use VsHooks.EnqueueMainThread
    /// when invoking from a console/network thread).
    /// </summary>
    public static SpawnResult SpawnRetiredCatOnMainThread(
        int catId, int tileX, int tileY, int faction = 1, int faceX = 1, int faceY = 0, string defName = "PlayerCat")
    {
        byte[]? rawBlob = CatDatabase.ReadCatRawBlob(catId, out string catName);
        if (rawBlob == null || rawBlob.Length < 16)
        {
            return new SpawnResult
            {
                Ok = false,
                TileX = tileX,
                TileY = tileY,
                Faction = faction,
                Error = $"Cat #{catId} not found or failed LZ4 decompression",
            };
        }

        return SpawnCatFromRawBlobOnMainThread(rawBlob, catName, catId, tileX, tileY, faction, faceX, faceY, defName);
    }

    /// <summary>
    /// Spawn a session-cloned cat directly from a raw v19 `CatData` byte blob (either read from local
    /// SQLite save or transferred from a remote peer via `VsTransport.SendCatBlob`).
    /// </summary>
    public static SpawnResult SpawnCatFromRawBlobOnMainThread(
        byte[] rawBlob, string catName, int logCatId, int tileX, int tileY,
        int faction = 1, int faceX = 1, int faceY = 0, string defName = "PlayerCat", nint explicitWorld = 0)
    {
        var res = new SpawnResult { Name = catName ?? "", TileX = tileX, TileY = tileY, Faction = faction };

        if (rawBlob == null || rawBlob.Length < 16)
        {
            res.Error = "Invalid or empty v19 CatData blob";
            return res;
        }

        if (string.IsNullOrWhiteSpace(defName) || defName == "Cat")
            defName = FindLivePlayerCatDefName() ?? "PlayerCat";

        if (!IsReady(out string missing))
        {
            res.Error = $"Resolver missing '{missing}'";
            return res;
        }

        nint tc = CombatHooks.LastTurnControl;
        if (tc == 0)
        {
            res.Error = "No active TurnControl (not in combat yet)";
            return res;
        }

        nint world = explicitWorld != 0 ? explicitWorld : FindActiveWorld(tc);
        if (world == 0)
        {
            res.Error = "Could not locate active combat World*/Scene*";
            return res;
        }

        // 0. Tier 1 Pre-Spawn Custom-Class Compatibility Guard (prevents crashes on missing mod classes/abilities)
        var compat = ClassRegistry.ValidateRawCatBlob(rawBlob);
        if (compat.SpawnDbChecked && !compat.Compatible)
        {
            string policy = ClassRegistry.MissingClassPolicy;
            ModTheMewCore.Log($"[CatSpawner] Mod-compatibility warning for '{catName}' (policy={policy}): {compat.Summary}");
            try
            {
                LuaEngine.EmitCustomDict("classes.missingModDetected", new Dictionary<string, object?>
                {
                    ["name"] = string.IsNullOrEmpty(catName) ? compat.CatName : catName,
                    ["collar"] = compat.Collar,
                    ["summary"] = compat.Summary,
                    ["policy"] = policy,
                    ["missingClasses"] = string.Join(",", compat.MissingClasses),
                    ["missingAbilities"] = string.Join(",", compat.MissingAbilities),
                    ["missingPassives"] = string.Join(",", compat.MissingPassives),
                });
            }
            catch { }

            if (string.Equals(policy, ClassRegistry.PolicyStrict, StringComparison.OrdinalIgnoreCase))
            {
                res.Error = $"Missing custom class/mod content ({compat.Summary})";
                return res;
            }
        }

        // 1. Allocate & construct session-only CatData on the game heap
        nint catData = CreateSessionCatDataFromBlob(rawBlob, out string err);
        if (catData == 0)
        {
            res.Error = err;
            return res;
        }

        // 2. Spawn Character from cloned CatData (tag thread-local pending faction so VsArena.AttachBrain sees it)
        nint made = 0;
        int prevPending = VsArena.PendingSpawnFaction;
        VsArena.PendingSpawnFaction = faction;
        try
        {
            GameStdString gs = MakeShortGameString(defName);
            var spawnFn = (delegate* unmanaged[Cdecl]<nint, GameStdString*, nint, nint, nint>)
                GameResolver.Get("SpawnWithCatData")!.Addr;
            made = spawnFn(0, &gs, catData, world);
        }
        catch (Exception ex)
        {
            VsArena.PendingSpawnFaction = prevPending;
            res.Error = $"SpawnWithCatData faulted: {ex.Message}";
            return res;
        }

        if (made == 0)
        {
            VsArena.PendingSpawnFaction = prevPending;
            res.Error = "SpawnWithCatData returned null";
            return res;
        }

        try
        {
            // 3. Assign all 3 VS faction fields + kill_required before Start/TurnOrderAdd
            ApplyVsFactionAndKillRequired(made, faction, killRequired: true);

            // 4. Place unit on tile, orient, recompute stats, run Entity::start_all, add to TurnControl
            if (!PlaceSpawnedCharacter(made, tc, tileX, tileY, faceX, faceY, out string placeErr))
            {
                res.Error = placeErr;
                res.CharPtr = made;
                return res;
            }

            // Re-assert all 3 faction fields + kill_required after EntityStart/RecomputeStats
            ApplyVsFactionAndKillRequired(made, faction, killRequired: true);
        }
        finally
        {
            VsArena.PendingSpawnFaction = prevPending;
        }

        CombatHooks.RegisterLiveCharacter(made);
        res.Ok = true;
        res.CharPtr = made;
        ModTheMewCore.Log($"[CatSpawner] Spawned session clone of #{logCatId} '{res.Name}' at ({tileX},{tileY}) faction={faction} ptr=0x{made:X}");
        return res;
    }

    private static nint CreateSessionCatDataFromBlob(byte[] blob, out string error)
    {
        error = "";
        var allocFn = (delegate* unmanaged[Cdecl]<nuint, nint>)GameResolver.Get("CatDataAlloc")!.Addr;
        var ctorFn = (delegate* unmanaged[Cdecl]<nint, nint>)GameResolver.Get("CatDataCtor")!.Addr;
        var ofCtor = (delegate* unmanaged[Cdecl]<nint, nint>)GameResolver.Get("OfstreamCtor")!.Addr;
        var serFn = (delegate* unmanaged[Cdecl]<nint, nint, byte, void>)GameResolver.Get("SerializeCatData")!.Addr;
        var bsDtor = (delegate* unmanaged[Cdecl]<nint, void>)GameResolver.Get("ByteStreamDtor")!.Addr;
        var postFn = (delegate* unmanaged[Cdecl]<nint, void>)GameResolver.Get("CatDataPostLoad")!.Addr;

        nint catData = allocFn((nuint)CATDATA_SIZE);
        if (catData == 0) { error = "CatDataAlloc returned null"; return 0; }
        NativeMemory.Clear((void*)catData, (nuint)CATDATA_SIZE);
        ctorFn(catData);

        byte* bs = stackalloc byte[BS_SIZE];
        NativeMemory.Clear(bs, BS_SIZE);
        ofCtor((nint)(bs + BS_OFSTREAM));

        // Save/restore TLS RNG around CatDataPostLoad so spawning never perturbs sim RNG
        bool hadRng = SyncEngine.TryReadRng(out ulong r0, out ulong r1, out ulong r2, out ulong r3);

        try
        {
            fixed (byte* pBlob = blob)
            {
                *(uint*)(bs + BS_MODE) = 0; // read mode
                *(nint*)(bs + BS_READ_BUF) = (nint)pBlob;
                *(byte*)(bs + BS_READ_OWNS) = 0; // CRITICAL: borrowed buffer, game must NOT free
                *(uint*)(bs + BS_READ_LEN) = (uint)blob.Length;
                *(uint*)(bs + BS_READ_POS) = 0;
                *(uint*)(bs + BS_SWAP_ELEM) = 8;

                serFn(catData, (nint)bs, 0);
            }
        }
        catch (Exception ex)
        {
            error = $"SerializeCatData failed: {ex.Message}";
            if (hadRng) SyncEngine.TryWriteRng(r0, r1, r2, r3);
            return 0;
        }
        finally
        {
            bsDtor((nint)bs);
        }

        // Mark as session summon-clone (~0ULL) so save settlement never touches the real cat
        *(ulong*)(catData + CATDATA_SAVE_ID) = ulong.MaxValue;
        *(byte*)(catData + CATDATA_KILLED) = 0;
        ulong flags = *(ulong*)(catData + CATDATA_FLAGS);
        flags &= ~(CatDatabase.FLAG_DEAD | CatDatabase.FLAG_ON_ADVENTURE | CatDatabase.FLAG_TRASHED);
        *(ulong*)(catData + CATDATA_FLAGS) = flags;

        // Disassembly-verified fix (MewSaveFile::Load @ 0x230177):
        // CatDataPostLoad is glaiel::CatVisuals::refresh_face(CatVisuals* this), where
        // `appearance` lives at `catData + 0x60` (`CATDATA_APPEARANCE`), NOT `catData + 0x00`!
        try { postFn(catData + CATDATA_APPEARANCE); }
        catch (Exception ex) { ModTheMewCore.Log($"[CatSpawner] CatDataPostLoad warning: {ex.Message}"); }

        if (hadRng) SyncEngine.TryWriteRng(r0, r1, r2, r3);
        return catData;
    }

    private static bool PlaceSpawnedCharacter(
        nint chr, nint tc, int tileX, int tileY, int faceX, int faceY, out string error)
    {
        error = "";
        nint tobj = ModTheMewCore.IsReadablePub(chr + CHAR_TOBJ, 8) ? *(nint*)(chr + CHAR_TOBJ) : 0;
        nint ent = ModTheMewCore.IsReadablePub(chr + CHAR_ENTITY, 8) ? *(nint*)(chr + CHAR_ENTITY) : 0;
        if (tobj == 0 || ent == 0)
        {
            error = $"Spawned Character missing tobj (0x{tobj:X}) or entity (0x{ent:X})";
            return false;
        }

        var moveFn = (delegate* unmanaged[Cdecl]<nint, ulong, byte, byte, void>)GameResolver.Get("TacticsMove")!.Addr;
        var faceFn = (delegate* unmanaged[Cdecl]<nint, ulong, byte, byte, void>)GameResolver.Get("CharacterFace")!.Addr;
        var recFn = (delegate* unmanaged[Cdecl]<nint, nint, byte, void>)GameResolver.Get("RecomputeStats")!.Addr;
        var startFn = (delegate* unmanaged[Cdecl]<nint, void>)GameResolver.Get("EntityStart")!.Addr;
        var addFn = (delegate* unmanaged[Cdecl]<nint, nint, int, nint, void>)GameResolver.Get("TurnOrderAdd")!.Addr;

        int guard = *(int*)(chr + CHAR_GUARD);
        try
        {
            *(int*)(chr + CHAR_GUARD) = guard + 1;
            ulong tilePacked = ((ulong)(uint)tileY << 32) | (uint)tileX;
            moveFn(tobj, tilePacked, 1, 0);
            if (faceX != 0 || faceY != 0)
            {
                ulong dirPacked = ((ulong)(uint)faceY << 32) | (uint)faceX;
                faceFn(chr, dirPacked, 1, 0);
            }
            recFn(chr, 0, 1);
            *(int*)(chr + CHAR_GUARD) = guard;

            startFn(ent);
            addFn(tc, chr, 3, 0);
            return true;
        }
        catch (Exception ex)
        {
            *(int*)(chr + CHAR_GUARD) = guard;
            error = $"Placement failed: {ex.Message}";
            return false;
        }
    }

    internal static bool IsPlayerBrainInstance(nint brainPtr)
    {
        if (brainPtr == 0 || !ModTheMewCore.IsReadablePub(brainPtr, 0x3E0)) return false;
        nint vtable = *(nint*)brainPtr;
        if (vtable == 0 || !ModTheMewCore.IsReadablePub(vtable, 0x20)) return false;

        try
        {
            // Component vtable[3] (+0x18): const ConstEvalArray<int, 16>* GetObjectHierarchy() const
            nint fnHier = *(nint*)(vtable + 0x18);
            if (fnHier == 0) return false;
            nint arr = ((delegate* unmanaged[Cdecl]<nint, nint>)fnHier)(brainPtr);
            if (arr == 0 || !ModTheMewCore.IsReadablePub(arr, 64)) return false;
            int* ids = (int*)arr;
            for (int i = 0; i < 16; i++)
            {
                int id = ids[i];
                if (id == TYPEID_PLAYER_BRAIN) return true;
                if (id < 0) break;
            }
        }
        catch { }
        return false;
    }

    private static string? FindLivePlayerCatDefName()
    {
        foreach (nint ch in CombatHooks.GetOrderedFighterAddresses())
        {
            if (ch == 0 || !ModTheMewCore.IsReadablePub(ch + CHAR_DEF_GON, 8)) continue;
            if (*(byte*)(ch + CombatHooks.CHAR_IS_PLAYER) == 0) continue;
            nint gon = *(nint*)(ch + CHAR_DEF_GON);
            if (gon == 0 || !ModTheMewCore.IsReadablePub(gon + GON_NAME, 32)) continue;
            string name = GameData.ReadGString(gon + GON_NAME);
            if (!string.IsNullOrEmpty(name) && name.Length <= 15 && !name.EndsWith("_NAME", StringComparison.Ordinal))
                return name;
        }
        return null;
    }

    internal static nint FindActiveWorld(nint tcFallback = 0)
    {
        foreach (nint ch in CombatHooks.GetOrderedFighterAddresses())
        {
            if (ch == 0 || !ModTheMewCore.IsReadablePub(ch + CHAR_WORLD, 8)) continue;
            nint world = *(nint*)(ch + CHAR_WORLD);
            if (world != 0 && ModTheMewCore.IsReadablePub(world, 0x100))
                return world;
        }

        // Fallback to TurnControl->scene (+0x20 on Component base) when board has just been cleared!
        if (tcFallback != 0 && ModTheMewCore.IsReadablePub(tcFallback + CHAR_WORLD, 8))
        {
            nint scene = *(nint*)(tcFallback + CHAR_WORLD);
            if (scene != 0 && ModTheMewCore.IsReadablePub(scene, 0x100))
                return scene;
        }
        return 0;
    }

    internal static GameStdString MakeShortGameString(string text)
    {
        if (text.Length > 15) text = text.Substring(0, 15);
        byte[] bytes = Encoding.ASCII.GetBytes(text);
        var gs = new GameStdString { Size = (ulong)bytes.Length, Cap = 15 };
        for (int i = 0; i < bytes.Length; i++)
            gs.Buf[i] = bytes[i];
        gs.Buf[bytes.Length] = 0;
        return gs;
    }
}
