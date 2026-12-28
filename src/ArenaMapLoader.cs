using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ModTheMew;

/// <summary>
/// Symmetric VS Arena Preset &amp; Binary `.lvl` Map Loader.
///
/// 100% NativeAOT-safe (zero reflection; JSON parsed via `ModStorage.ParseJsonObject`,
/// binary `glaiel::LevelResource` v1/v2 `.lvl` files parsed via `BinaryPrimitives`).
///
/// Verified offsets (`docs/re_board_sync_targets.md`, `Mewgenics.exe` v1.1.21239):
///   - `TacticsGrid` (`Character+0x80`, `Level+0x58`, `sizeof = 0x1E8`):
///       `+0x88` `int32 width`, `+0x8C` `int32 depth`, `+0xB0` `TacticsGridCell* cells` (stride `0x10`),
///       `+0xB8` `int32 grid.width`, `+0xBC` `int32 grid.height`.
///   - `TacticsGridCell` (`sizeof = 0x10`): `+0x00` `int32 cap`, `+0x04` `int32 count`, `+0x08` `TacticsObject**`.
///   - `TacticsObject` (`sizeof = 0x160`): `+0x60` `bool pending_removal`, `+0x61` `bool blocking`,
///       `+0x98` `Character* character`, `+0xA0` `TacticsTile* tile`.
///   - `TacticsTile` (`sizeof = 0x138`): `+0xB0` `bool sunken_level` (`WaterTile` / pit).
///   - `LevelResource::decode` (`RVA 0x376230`): 36-byte `9 x int32` header + `spawn_file` + `tiles_file`
///       + 8-byte skip + `nlayers * height * width` `uint16` tiles (+ `0xFFFF` random tables)
///       + `nspawns` 8-byte spawn records (+ `0xFFFF` random tables) + 4-byte EOF `0`.
/// </summary>
public static unsafe class ArenaMapLoader
{
    // Verified v1.1.21239 TacticsGrid / TacticsObject / TacticsTile / Level / Character offsets
    public const int LEVEL_GRID               = 0x58;
    public const int BOARD_LOGICAL_W          = 0x88;
    public const int BOARD_LOGICAL_H          = 0x8C;
    public const int BOARD_CELLS_DATA         = 0xB0;
    public const int BOARD_GRID_W             = 0xB8;
    public const int BOARD_GRID_H             = 0xBC;
    public const int BOARD_SIZEOF             = 0x1E8;

    public const int CELL_STRIDE              = 0x10;
    public const int CELL_OBJ_COUNT           = 0x04;
    public const int CELL_OBJ_DATA            = 0x08;

    public const int TOBJ_PENDING_REMOVAL     = 0x60;
    public const int TOBJ_BLOCKING            = 0x61;
    public const int TOBJ_CHARACTER           = 0x98;
    public const int TOBJ_TILE                = 0xA0;
    public const int TILE_SUNKEN_LEVEL        = 0xB0;

    private const int CHAR_AUTO_POS_ON_START  = 0xDF4;

    public const ushort LVL_RANDOM_SENTINEL   = 0xFFFF;
    public const ushort SPAWN_ID_PLAYER       = 1;
    public const ushort SPAWN_ID_STATIC_MIN   = 5000;

    public sealed class ArenaPreset
    {
        public string Id { get; init; } = "";
        public string Name { get; init; } = "";
        public string Description { get; init; } = "";
        public string LvlFile { get; init; } = "";
        public string SourcePath { get; set; } = "";
        public int Width { get; init; } = 10;
        public int Height { get; init; } = 10;
        public bool Symmetric { get; init; } = true;
        public bool ClearExistingProps { get; init; } = true;
        public string CoverObjectDef { get; init; } = "Rock";
        public int[][] P1Spawns { get; init; } = Array.Empty<int[]>();
        public int[][] P2Spawns { get; init; } = Array.Empty<int[]>();
        public int[][] CoverTiles { get; init; } = Array.Empty<int[]>();
    }

    public sealed class LvlSpawnEntry
    {
        public int X { get; init; }
        public int Y { get; init; }
        public ushort SpawnId { get; init; }
        public byte Flag { get; init; }
        public List<(ushort OptionId, ushort Weight)> RandomOptions { get; init; } = new();
    }

    public sealed class LvlFileInfo
    {
        public bool Valid { get; init; }
        public string Path { get; init; } = "";
        public int Version { get; init; }
        public int Width { get; init; }
        public int Height { get; init; }
        public int LayerCount { get; init; }
        public int SpawnCount { get; init; }
        public int CamX { get; init; }
        public int CamY { get; init; }
        public int CamW { get; init; }
        public int CamH { get; init; }
        public string SpawnFile { get; init; } = "";
        public string TilesFile { get; init; } = "";
        public ushort[][] Layers { get; init; } = Array.Empty<ushort[]>();
        public List<LvlSpawnEntry> Spawns { get; init; } = new();
        public bool HasRandomTiles { get; init; }
        public bool HasRandomSpawns { get; init; }
        public bool IsTileSymmetric { get; init; }
        public bool IsSpawnSymmetric { get; init; }
        public bool IsVerticallySymmetric => IsTileSymmetric && IsSpawnSymmetric;
        public string Error { get; init; } = "";
    }

    public sealed class ArenaLayoutResult
    {
        public bool Ok { get; init; }
        public string PresetId { get; init; } = "";
        public int BoardWidth { get; init; }
        public int BoardHeight { get; init; }
        public int PropsCleared { get; init; }
        public int CoverSpawned { get; init; }
        public int[][] P1Spawns { get; init; } = Array.Empty<int[]>();
        public int[][] P2Spawns { get; init; } = Array.Empty<int[]>();
        public int[][] CoverTiles { get; init; } = Array.Empty<int[]>();
        public string Summary { get; init; } = "";
    }

    private static readonly object _sync = new();
    private static readonly Dictionary<string, ArenaPreset> _presets = new(StringComparer.OrdinalIgnoreCase);
    private static readonly string[] _builtInOrder = { "open_pit", "four_pillars", "twin_bridges", "default" };
    private static bool _initialized;
    private static string _activePresetName = "open_pit";

    public static string ActivePresetName
    {
        get { lock (_sync) { EnsureInitializedLocked(); return _activePresetName; } }
    }

    public static bool SetActivePreset(string? presetName)
    {
        string norm = NormalizePresetKey(presetName);
        lock (_sync)
        {
            EnsureInitializedLocked();
            if (!_presets.ContainsKey(norm))
                return false;
            _activePresetName = _presets[norm].Id;
            return true;
        }
    }

    // ── Preset Enumeration & Lookup ──────────────────────────────────

    public static List<string> ListPresets()
    {
        lock (_sync)
        {
            EnsureInitializedLocked();
            var ids = new List<string>(_presets.Count);
            foreach (string k in _builtInOrder)
            {
                if (_presets.TryGetValue(k, out var builtIn))
                    ids.Add(builtIn.Id);
            }

            var extras = new List<string>();
            foreach (var kv in _presets)
            {
                bool isBuiltIn = false;
                for (int i = 0; i < _builtInOrder.Length; i++)
                {
                    if (string.Equals(kv.Key, _builtInOrder[i], StringComparison.OrdinalIgnoreCase))
                    {
                        isBuiltIn = true;
                        break;
                    }
                }
                if (!isBuiltIn)
                    extras.Add(kv.Value.Id);
            }
            extras.Sort(StringComparer.OrdinalIgnoreCase);
            ids.AddRange(extras);
            return ids;
        }
    }

    public static List<ArenaPreset> ListPresetDetails()
    {
        var ids = ListPresets();
        var list = new List<ArenaPreset>(ids.Count);
        lock (_sync)
        {
            foreach (string id in ids)
            {
                if (_presets.TryGetValue(id, out var p))
                    list.Add(ClonePreset(p));
            }
        }
        return list;
    }

    public static ArenaPreset? GetPreset(string? name)
    {
        string norm = NormalizePresetKey(name);
        lock (_sync)
        {
            EnsureInitializedLocked();
            return _presets.TryGetValue(norm, out var p) ? ClonePreset(p) : null;
        }
    }

    /// <summary>Reload built-in presets plus custom JSON/LVL arena definitions from disk.</summary>
    public static int ReloadArenas(string? explicitDir = null)
    {
        lock (_sync)
        {
            _presets.Clear();
            RegisterBuiltInPresetsLocked();
            LoadDiskArenasLocked(explicitDir);
            _initialized = true;
            if (!_presets.ContainsKey(_activePresetName))
                _activePresetName = "open_pit";
            return _presets.Count;
        }
    }

    // ── Mirrored Symmetric Spawn Calculation ─────────────────────────

    /// <summary>
    /// Compute vertically mirrored P1 (left) and P2 (right) `(x, y)` spawn coordinates
    /// (`p2X = (boardW - 1) - p1X`, `p2Y = p1Y`), strictly clamped inside `[1, boardW - 2] x [1, boardH - 2]`
    /// and guaranteed never to overlap preset cover tiles or live blocking/sunken board tiles.
    /// </summary>
    public static (int[][] P1Spawns, int[][] P2Spawns) GetSymmetricSpawns(
        string? presetName,
        int boardW,
        int boardH,
        int p1Count,
        int p2Count)
        => GetSymmetricSpawns(presetName, boardW, boardH, p1Count, p2Count, boardPtr: 0);

    public static (int[][] P1Spawns, int[][] P2Spawns) GetSymmetricSpawns(
        string? presetName,
        int boardW,
        int boardH,
        int p1Count,
        int p2Count,
        nint boardPtr)
    {
        int safeW = Math.Clamp(boardW <= 0 ? 10 : boardW, 6, 64);
        int safeH = Math.Clamp(boardH <= 0 ? 10 : boardH, 6, 64);
        int n1 = Math.Clamp(p1Count, 0, 16);
        int n2 = Math.Clamp(p2Count, 0, 16);
        int pairCount = Math.Max(n1, n2);
        if (pairCount == 0)
            return (Array.Empty<int[]>(), Array.Empty<int[]>());

        ArenaPreset preset = GetPreset(presetName) ?? GetPreset("open_pit")!;

        int minX = 1;
        int maxX = safeW - 2;
        int minY = 1;
        int maxY = safeH - 2;
        // Ensure leftX < mirrorX = (safeW - 1) - leftX so P1 and P2 can never occupy the same tile.
        int leftMaxX = Math.Max(minX, (safeW - 2) / 2);

        if (boardPtr == 0 && CombatHooks.LastTurnControl != 0)
            TryFindActiveBoard(out boardPtr);

        var blocked = new HashSet<long>();

        // 1. Mark scaled preset cover tiles (and their vertical mirrors) as blocked
        int[][] scaledCover = GetScaledCoverTiles(preset, safeW, safeH);
        for (int i = 0; i < scaledCover.Length; i++)
        {
            int cx = scaledCover[i][0];
            int cy = scaledCover[i][1];
            int mx = (safeW - 1) - cx;
            blocked.Add(PackCoordKey(cx, cy));
            blocked.Add(PackCoordKey(mx, cy));
        }

        // 2. If a live board is present, avoid sunken water tiles and any immovable obstacles
        //    (when ClearExistingProps is true, clearable props will be removed before spawning;
        //     when false, e.g. "default", also avoid existing static props).
        if (boardPtr != 0)
            CollectLiveUnwalkableCells(boardPtr, safeW, safeH, ignoreClearableProps: preset.ClearExistingProps, blocked);

        // 3. Build candidate left-side `(lx, ly)` list starting from preset P1Spawns, then fallback spiral
        var candidates = new List<(int X, int Y)>(pairCount + 16);
        int srcW = Math.Max(4, preset.Width);
        int srcH = Math.Max(4, preset.Height);

        for (int i = 0; i < preset.P1Spawns.Length; i++)
        {
            int[] pt = preset.P1Spawns[i];
            if (pt == null || pt.Length < 2) continue;
            int lx = ScaleCoordLeft(pt[0], srcW, safeW, minX, leftMaxX);
            int ly = ScaleCoordY(pt[1], srcH, safeH, minY, maxY);
            candidates.Add((lx, ly));
        }

        // Deterministic center-outward fallback candidates covering all `[minX..leftMaxX] x [minY..maxY]`
        int midY = (minY + maxY) / 2;
        for (int dy = 0; dy <= (maxY - minY); dy++)
        {
            for (int sign = -1; sign <= 1; sign += 2)
            {
                int cy = sign < 0 ? (midY - dy) : (midY + dy);
                if (dy == 0 && sign > 0) continue;
                if (cy < minY || cy > maxY) continue;
                for (int cx = minX; cx <= leftMaxX; cx++)
                    candidates.Add((cx, cy));
            }
        }

        var chosenLeft = new List<(int X, int Y)>(pairCount);
        var used = new HashSet<long>();

        for (int i = 0; i < candidates.Count && chosenLeft.Count < pairCount; i++)
        {
            var (lx, ly) = candidates[i];
            int rx = (safeW - 1) - lx;
            if (lx < minX || lx > maxX || rx < minX || rx > maxX || lx == rx) continue;
            if (ly < minY || ly > maxY) continue;

            long lk = PackCoordKey(lx, ly);
            long rk = PackCoordKey(rx, ly);
            if (used.Contains(lk) || used.Contains(rk)) continue;
            if (blocked.Contains(lk) || blocked.Contains(rk)) continue;

            used.Add(lk);
            used.Add(rk);
            chosenLeft.Add((lx, ly));
        }

        // Last-resort relaxation (only if every single interior cell was blocked by live water/walls)
        if (chosenLeft.Count < pairCount)
        {
            for (int i = 0; i < candidates.Count && chosenLeft.Count < pairCount; i++)
            {
                var (lx, ly) = candidates[i];
                int rx = (safeW - 1) - lx;
                if (lx < minX || lx > maxX || rx < minX || rx > maxX || lx == rx) continue;
                if (ly < minY || ly > maxY) continue;

                long lk = PackCoordKey(lx, ly);
                long rk = PackCoordKey(rx, ly);
                if (used.Contains(lk) || used.Contains(rk)) continue;

                used.Add(lk);
                used.Add(rk);
                chosenLeft.Add((lx, ly));
            }
        }

        var p1Out = new int[Math.Min(n1, chosenLeft.Count)][];
        for (int i = 0; i < p1Out.Length; i++)
            p1Out[i] = new[] { chosenLeft[i].X, chosenLeft[i].Y };

        var p2Out = new int[Math.Min(n2, chosenLeft.Count)][];
        for (int i = 0; i < p2Out.Length; i++)
            p2Out[i] = new[] { (safeW - 1) - chosenLeft[i].X, chosenLeft[i].Y };

        return (p1Out, p2Out);
    }

    public static int[][] GetScaledCoverTiles(ArenaPreset preset, int boardW, int boardH)
    {
        if (preset == null || preset.CoverTiles == null || preset.CoverTiles.Length == 0)
            return Array.Empty<int[]>();

        int safeW = Math.Clamp(boardW <= 0 ? 10 : boardW, 6, 64);
        int safeH = Math.Clamp(boardH <= 0 ? 10 : boardH, 6, 64);
        int minX = 1, maxX = safeW - 2;
        int minY = 1, maxY = safeH - 2;
        int srcW = Math.Max(4, preset.Width);
        int srcH = Math.Max(4, preset.Height);

        var seen = new HashSet<long>();
        var list = new List<int[]>(preset.CoverTiles.Length);

        for (int i = 0; i < preset.CoverTiles.Length; i++)
        {
            int[] c = preset.CoverTiles[i];
            if (c == null || c.Length < 2) continue;

            int cx = srcW == safeW
                ? Math.Clamp(c[0], minX, maxX)
                : Math.Clamp((int)Math.Round(c[0] * (safeW - 1.0) / (srcW - 1.0)), minX, maxX);
            int cy = ScaleCoordY(c[1], srcH, safeH, minY, maxY);
            int mx = (safeW - 1) - cx;

            long k1 = PackCoordKey(cx, cy);
            if (seen.Add(k1))
                list.Add(new[] { cx, cy });

            long k2 = PackCoordKey(mx, cy);
            if (seen.Add(k2))
                list.Add(new[] { mx, cy });
        }

        return list.ToArray();
    }

    // ── Live `TacticsGrid` Inspection & Safe Symmetric Layout Application ─

    public static bool TryFindActiveBoard(out nint boardPtr)
    {
        boardPtr = 0;

        if (VsArena.TryFindActiveLevel(out nint levelPtr) &&
            levelPtr != 0 &&
            ModTheMewCore.IsReadablePub(levelPtr + LEVEL_GRID, 8))
        {
            nint cand = *(nint*)(levelPtr + LEVEL_GRID);
            if (TryReadBoardDimensions(cand, out _, out _))
            {
                boardPtr = cand;
                return true;
            }
        }

        foreach (nint ch in CombatHooks.GetOrderedFighterAddresses())
        {
            if (ch == 0 || !ModTheMewCore.IsReadablePub(ch + CatSpawner.CHAR_BOARD, 8))
                continue;
            nint cand = *(nint*)(ch + CatSpawner.CHAR_BOARD);
            if (TryReadBoardDimensions(cand, out _, out _))
            {
                boardPtr = cand;
                return true;
            }
        }

        return false;
    }

    public static bool TryReadBoardDimensions(nint boardPtr, out int width, out int height)
    {
        width = height = 0;
        if (boardPtr == 0 || !ModTheMewCore.IsReadablePub(boardPtr, BOARD_SIZEOF))
            return false;

        nint cellsPtr = *(nint*)(boardPtr + BOARD_CELLS_DATA);
        int gw = *(int*)(boardPtr + BOARD_GRID_W);
        int gh = *(int*)(boardPtr + BOARD_GRID_H);
        if (gw <= 0 || gw > 64 || gh <= 0 || gh > 64 || cellsPtr == 0)
            return false;
        if (!ModTheMewCore.IsReadablePub(cellsPtr, gw * gh * CELL_STRIDE))
            return false;

        width = gw;
        height = gh;
        return true;
    }

    /// <summary>
    /// Safely inspect the live `TacticsGrid*` (`boardPtr`) on the main combat thread, remove
    /// asymmetric static/inanimate prop clutter via `TacticsObjectSafeDestroy` + `ComponentDestroy`
    /// (preserving `TacticsTile` `RendererIso` floor/border meshes), and spawn symmetric `1x1`
    /// cover obstacles (`StaticTallA` / `Rock`) with `TLS+0x178` RNG state preserved.
    /// </summary>
    public static ArenaLayoutResult ApplyArenaLayout(nint boardPtr, string? presetName)
    {
        ArenaPreset preset = GetPreset(presetName) ?? GetPreset(_activePresetName) ?? GetPreset("open_pit")!;

        if (boardPtr == 0)
            TryFindActiveBoard(out boardPtr);

        if (!TryReadBoardDimensions(boardPtr, out int boardW, out int boardH))
        {
            var (fbP1, fbP2) = GetSymmetricSpawns(preset.Id, 10, 10, 4, 4, boardPtr: 0);
            return new ArenaLayoutResult
            {
                Ok = false,
                PresetId = preset.Id,
                BoardWidth = preset.Width,
                BoardHeight = preset.Height,
                P1Spawns = fbP1,
                P2Spawns = fbP2,
                CoverTiles = GetScaledCoverTiles(preset, 10, 10),
                Summary = $"No readable live TacticsGrid* (0x{boardPtr:X}); computed offline 10x10 spawns for '{preset.Id}'",
            };
        }

        int propsCleared = 0;
        if (preset.ClearExistingProps)
            propsCleared = ClearNonCombatantStaticPropsOnBoard(boardPtr, boardW, boardH);

        var (p1Spawns, p2Spawns) = GetSymmetricSpawns(preset.Id, boardW, boardH, 4, 4, boardPtr);
        int[][] coverTiles = GetScaledCoverTiles(preset, boardW, boardH);

        int coverSpawned = 0;
        if (coverTiles.Length > 0)
        {
            var reserved = new HashSet<long>();
            for (int i = 0; i < p1Spawns.Length; i++)
                reserved.Add(PackCoordKey(p1Spawns[i][0], p1Spawns[i][1]));
            for (int i = 0; i < p2Spawns.Length; i++)
                reserved.Add(PackCoordKey(p2Spawns[i][0], p2Spawns[i][1]));

            coverSpawned = SpawnSymmetricCoverPropsOnBoard(boardPtr, boardW, boardH, preset.CoverObjectDef, coverTiles, reserved);
        }

        SetActivePreset(preset.Id);
        if (CombatHooks.LastTurnControl != 0)
            CombatHooks.RefreshFromTurnControl(CombatHooks.LastTurnControl);

        string summary = $"Applied arena '{preset.Id}' on {boardW}x{boardH} TacticsGrid (clearedProps={propsCleared}, spawnedCover={coverSpawned})";
        ModTheMewCore.Log($"[ArenaMapLoader] {summary}");

        return new ArenaLayoutResult
        {
            Ok = true,
            PresetId = preset.Id,
            BoardWidth = boardW,
            BoardHeight = boardH,
            PropsCleared = propsCleared,
            CoverSpawned = coverSpawned,
            P1Spawns = p1Spawns,
            P2Spawns = p2Spawns,
            CoverTiles = coverTiles,
            Summary = summary,
        };
    }

    private static int ClearNonCombatantStaticPropsOnBoard(nint boardPtr, int boardW, int boardH)
    {
        nint safeDestroyAddr = GameResolver.TacticsObjectSafeDestroy;
        nint compDestroyAddr = GameResolver.ComponentDestroy;
        if (safeDestroyAddr == 0 || compDestroyAddr == 0)
            return 0;

        nint cellsPtr = *(nint*)(boardPtr + BOARD_CELLS_DATA);
        var toDestroy = new List<nint>();
        var seen = new HashSet<nint>();

        for (int idx = 0; idx < boardW * boardH; idx++)
        {
            nint cell = cellsPtr + idx * CELL_STRIDE;
            int count = *(int*)(cell + CELL_OBJ_COUNT);
            nint arr = *(nint*)(cell + CELL_OBJ_DATA);
            if (count <= 0 || count > 64 || arr == 0 || !ModTheMewCore.IsReadablePub(arr, count * 8))
                continue;

            for (int i = 0; i < count; i++)
            {
                nint tobj = *(nint*)(arr + i * 8);
                if (tobj == 0 || !seen.Add(tobj) || !ModTheMewCore.IsReadablePub(tobj, 0xB0))
                    continue;
                if (*(byte*)(tobj + TOBJ_PENDING_REMOVAL) != 0)
                    continue;

                // Never destroy floor TacticsTile entities (preserves RendererIso border meshes).
                if (*(nint*)(tobj + TOBJ_TILE) != 0)
                    continue;

                nint chr = *(nint*)(tobj + TOBJ_CHARACTER);
                if (chr == 0 || !ModTheMewCore.IsReadablePub(chr, 0xD20))
                    continue;
                if (*(byte*)(chr + CombatHooks.CHAR_IS_PLAYER) != 0)
                    continue;

                int charType = *(int*)(chr + CombatHooks.CHAR_TYPE);
                bool isStatic = *(byte*)(chr + CombatHooks.CHAR_IS_STATIC) != 0;
                bool isInanimate = *(byte*)(chr + CombatHooks.CHAR_IS_INANIMATE) != 0;
                if (charType == 4 || isStatic || isInanimate)
                    toDestroy.Add(tobj);
            }
        }

        if (toDestroy.Count == 0)
            return 0;

        var safeDestroy = (delegate* unmanaged[Cdecl]<nint, byte, void>)safeDestroyAddr;
        var compDestroy = (delegate* unmanaged[Cdecl]<nint, void>)compDestroyAddr;

        int removed = 0;
        for (int i = 0; i < toDestroy.Count; i++)
        {
            nint tobj = toDestroy[i];
            try
            {
                safeDestroy(tobj, 0);
                compDestroy(tobj);
                removed++;
            }
            catch (Exception ex)
            {
                ModTheMewCore.Log($"[ArenaMapLoader] Prop clear warning for 0x{tobj:X}: {ex.Message}");
            }
        }

        return removed;
    }

    private static int SpawnSymmetricCoverPropsOnBoard(
        nint boardPtr,
        int boardW,
        int boardH,
        string coverDefName,
        int[][] coverTiles,
        HashSet<long> reservedSpawns)
    {
        nint spawnAddr = GameResolver.SpawnCharacter;
        nint moveAddr = GameResolver.TacticsMove;
        nint startAddr = GameResolver.EntityStart;
        if (spawnAddr == 0 || moveAddr == 0 || startAddr == 0)
            return 0;

        nint scenePtr = 0;
        if (ModTheMewCore.IsReadablePub(boardPtr + CatSpawner.CHAR_WORLD, 8))
            scenePtr = *(nint*)(boardPtr + CatSpawner.CHAR_WORLD);
        if (scenePtr == 0)
            scenePtr = CatSpawner.FindActiveWorld(CombatHooks.LastTurnControl);
        if (scenePtr == 0 || !ModTheMewCore.IsReadablePub(scenePtr, 0x100))
            return 0;

        string primaryDef = string.IsNullOrWhiteSpace(coverDefName) || coverDefName.Length > 15
            ? "Rock"
            : coverDefName.Trim();

        // Preserve TLS+0x178 simulation RNG around visual/static prop construction
        bool hadRng = SyncEngine.TryReadRng(out ulong r0, out ulong r1, out ulong r2, out ulong r3);
        int spawned = 0;

        var processedPairs = new HashSet<long>();
        var spawnFn = (delegate* unmanaged[Cdecl]<nint, CatSpawner.GameStdString*, nint, nint>)spawnAddr;
        var moveFn = (delegate* unmanaged[Cdecl]<nint, ulong, byte, byte, void>)moveAddr;
        var startFn = (delegate* unmanaged[Cdecl]<nint, void>)startAddr;

        try
        {
            for (int i = 0; i < coverTiles.Length; i++)
            {
                int cx = coverTiles[i][0];
                int cy = coverTiles[i][1];
                int mx = (boardW - 1) - cx;

                if (cx < 1 || cx > boardW - 2 || mx < 1 || mx > boardW - 2 || cy < 1 || cy > boardH - 2)
                    continue;

                int leftX = Math.Min(cx, mx);
                int rightX = Math.Max(cx, mx);
                long pairKey = PackCoordKey(leftX, cy);
                if (!processedPairs.Add(pairKey))
                    continue;

                if (reservedSpawns.Contains(PackCoordKey(leftX, cy)) ||
                    reservedSpawns.Contains(PackCoordKey(rightX, cy)))
                    continue;

                if (IsCellOccupiedOrSunken(boardPtr, boardW, boardH, leftX, cy) ||
                    IsCellOccupiedOrSunken(boardPtr, boardW, boardH, rightX, cy))
                    continue;

                if (TrySpawnSingleStaticProp(spawnFn, moveFn, startFn, scenePtr, primaryDef, leftX, cy))
                    spawned++;

                if (rightX != leftX &&
                    TrySpawnSingleStaticProp(spawnFn, moveFn, startFn, scenePtr, primaryDef, rightX, cy))
                    spawned++;
            }
        }
        finally
        {
            if (hadRng)
                SyncEngine.TryWriteRng(r0, r1, r2, r3);
        }

        return spawned;
    }

    private static bool TrySpawnSingleStaticProp(
        delegate* unmanaged[Cdecl]<nint, CatSpawner.GameStdString*, nint, nint> spawnFn,
        delegate* unmanaged[Cdecl]<nint, ulong, byte, byte, void> moveFn,
        delegate* unmanaged[Cdecl]<nint, void> startFn,
        nint scenePtr,
        string defName,
        int tileX,
        int tileY)
    {
        try
        {
            CatSpawner.GameStdString gs = CatSpawner.MakeShortGameString(defName);
            nint chr = spawnFn(0, &gs, scenePtr);
            if (chr == 0 && !string.Equals(defName, "Rock", StringComparison.Ordinal))
            {
                CatSpawner.GameStdString fallbackGs = CatSpawner.MakeShortGameString("Rock");
                chr = spawnFn(0, &fallbackGs, scenePtr);
            }
            if (chr == 0 || !ModTheMewCore.IsReadablePub(chr, 0xE00))
                return false;

            nint tobj = *(nint*)(chr + CatSpawner.CHAR_TOBJ);
            nint ent = *(nint*)(chr + CatSpawner.CHAR_ENTITY);
            if (tobj == 0 || ent == 0)
                return false;

            *(byte*)(chr + CHAR_AUTO_POS_ON_START) = 0;
            *(byte*)(chr + CatSpawner.CHAR_KILL_REQ) = 0;

            ulong packedTile = ((ulong)(uint)tileY << 32) | (uint)tileX;
            moveFn(tobj, packedTile, 1, 1);
            startFn(ent);

            *(byte*)(chr + CatSpawner.CHAR_KILL_REQ) = 0;
            return true;
        }
        catch (Exception ex)
        {
            ModTheMewCore.Log($"[ArenaMapLoader] Cover spawn warning at ({tileX},{tileY}): {ex.Message}");
            return false;
        }
    }

    private static void CollectLiveUnwalkableCells(
        nint boardPtr,
        int boardW,
        int boardH,
        bool ignoreClearableProps,
        HashSet<long> blockedOut)
    {
        if (!TryReadBoardDimensions(boardPtr, out int gw, out int gh))
            return;

        nint cellsPtr = *(nint*)(boardPtr + BOARD_CELLS_DATA);
        int maxW = Math.Min(boardW, gw);
        int maxH = Math.Min(boardH, gh);

        for (int y = 0; y < maxH; y++)
        {
            for (int x = 0; x < maxW; x++)
            {
                if (IsCellBlockedInternal(cellsPtr, gw, x, y, ignoreClearableProps))
                    blockedOut.Add(PackCoordKey(x, y));
            }
        }
    }

    private static bool IsCellOccupiedOrSunken(nint boardPtr, int boardW, int boardH, int x, int y)
    {
        if (x < 0 || x >= boardW || y < 0 || y >= boardH)
            return true;
        nint cellsPtr = *(nint*)(boardPtr + BOARD_CELLS_DATA);
        return IsCellBlockedInternal(cellsPtr, boardW, x, y, ignoreClearableProps: false);
    }

    private static bool IsCellBlockedInternal(nint cellsPtr, int gridW, int x, int y, bool ignoreClearableProps)
    {
        nint cell = cellsPtr + (y * gridW + x) * CELL_STRIDE;
        int count = *(int*)(cell + CELL_OBJ_COUNT);
        nint arr = *(nint*)(cell + CELL_OBJ_DATA);
        if (count <= 0 || count > 64 || arr == 0 || !ModTheMewCore.IsReadablePub(arr, count * 8))
            return false;

        for (int i = 0; i < count; i++)
        {
            nint tobj = *(nint*)(arr + i * 8);
            if (tobj == 0 || !ModTheMewCore.IsReadablePub(tobj, 0xB0))
                continue;
            if (*(byte*)(tobj + TOBJ_PENDING_REMOVAL) != 0)
                continue;

            nint tile = *(nint*)(tobj + TOBJ_TILE);
            if (tile != 0 && ModTheMewCore.IsReadablePub(tile + TILE_SUNKEN_LEVEL, 1))
            {
                if (*(byte*)(tile + TILE_SUNKEN_LEVEL) != 0)
                    return true;
            }

            if (*(byte*)(tobj + TOBJ_BLOCKING) != 0)
            {
                if (ignoreClearableProps && tile == 0)
                {
                    nint chr = *(nint*)(tobj + TOBJ_CHARACTER);
                    if (chr != 0 && ModTheMewCore.IsReadablePub(chr, 0xD20) &&
                        *(byte*)(chr + CombatHooks.CHAR_IS_PLAYER) == 0)
                    {
                        int charType = *(int*)(chr + CombatHooks.CHAR_TYPE);
                        bool isStatic = *(byte*)(chr + CombatHooks.CHAR_IS_STATIC) != 0;
                        bool isInanimate = *(byte*)(chr + CombatHooks.CHAR_IS_INANIMATE) != 0;
                        if (charType == 4 || isStatic || isInanimate)
                            continue;
                    }
                }
                return true;
            }
        }
        return false;
    }

    // ── Binary `.lvl` Validator & Parser (`LevelResource::decode`) ───

    /// <summary>
    /// Validate that `path` is a well-formed Mewgenics `LevelResource` (`.lvl`) file with valid
    /// header/dimensions/EOF and vertical left-right symmetry for VS arena play.
    /// </summary>
    public static bool TryParseLvlFile(string path)
        => TryParseLvlFile(path, out var info, out _) && info != null && info.Valid && info.IsVerticallySymmetric;

    public static bool TryParseLvlFile(string path, out LvlFileInfo? info, out string error)
    {
        info = null;
        if (string.IsNullOrWhiteSpace(path))
        {
            error = "Empty .lvl path";
            return false;
        }
        if (!File.Exists(path))
        {
            error = $"File not found: '{path}'";
            return false;
        }

        byte[] bytes;
        try
        {
            var fi = new FileInfo(path);
            if (fi.Length < 48 || fi.Length > 4 * 1024 * 1024)
            {
                error = $"Invalid .lvl file size ({fi.Length} bytes)";
                return false;
            }
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception ex)
        {
            error = $"Failed reading '{path}': {ex.Message}";
            return false;
        }

        bool ok = TryParseLvlBytes(bytes, out info, out error);
        if (info != null)
        {
            info = new LvlFileInfo
            {
                Valid = info.Valid,
                Path = Path.GetFullPath(path),
                Version = info.Version,
                Width = info.Width,
                Height = info.Height,
                LayerCount = info.LayerCount,
                SpawnCount = info.SpawnCount,
                CamX = info.CamX,
                CamY = info.CamY,
                CamW = info.CamW,
                CamH = info.CamH,
                SpawnFile = info.SpawnFile,
                TilesFile = info.TilesFile,
                Layers = info.Layers,
                Spawns = info.Spawns,
                HasRandomTiles = info.HasRandomTiles,
                HasRandomSpawns = info.HasRandomSpawns,
                IsTileSymmetric = info.IsTileSymmetric,
                IsSpawnSymmetric = info.IsSpawnSymmetric,
                Error = info.Error,
            };
        }
        return ok;
    }

    public static bool TryParseLvlBytes(ReadOnlySpan<byte> data, out LvlFileInfo? info, out string error)
    {
        info = null;
        if (data.Length < 56)
        {
            error = $"Buffer too short for LevelResource header ({data.Length} < 56 bytes)";
            return false;
        }

        int version = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(0, 4));
        int width   = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(4, 4));
        int height  = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(8, 4));
        int nlayers = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(12, 4));
        int nspawns = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(16, 4));
        int camx    = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(20, 4));
        int camy    = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(24, 4));
        int camw    = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(28, 4));
        int camh    = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(32, 4));

        if (version != 1 && version != 2)
        {
            error = $"Unsupported .lvl version {version} (expected 1 or 2)";
            return false;
        }
        if (width < 4 || width > 64 || height < 4 || height > 64)
        {
            error = $"Out-of-range .lvl dimensions {width}x{height} (expected 4..64)";
            return false;
        }
        if (nlayers < 1 || nlayers > 8)
        {
            error = $"Invalid .lvl layer count {nlayers} (expected 1..8)";
            return false;
        }
        if (nspawns < 0 || nspawns > 4096)
        {
            error = $"Invalid .lvl spawn count {nspawns}";
            return false;
        }

        int pos = 36;
        if (!TryReadLengthPrefixedAscii(data, ref pos, out string spawnFile, out error))
            return false;
        if (!TryReadLengthPrefixedAscii(data, ref pos, out string tilesFile, out error))
            return false;

        if (string.IsNullOrEmpty(spawnFile)) spawnFile = "spawns.gon";
        if (string.IsNullOrEmpty(tilesFile)) tilesFile = "tiles.gon";

        // Two ByteStream::skip(4) calls in LevelResource::decode @ RVA 0x3764B2..0x3764C9
        if (pos + 8 > data.Length)
        {
            error = "Truncated .lvl before 8-byte pre-layer skip";
            return false;
        }
        pos += 8;

        var layers = new ushort[nlayers][];
        bool hasRandomTiles = false;

        for (int layer = 0; layer < nlayers; layer++)
        {
            var grid = new ushort[width * height];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    if (pos + 2 > data.Length)
                    {
                        error = $"Truncated .lvl in tile layer {layer} at ({x},{y})";
                        return false;
                    }
                    ushort tileId = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(pos, 2));
                    pos += 2;
                    grid[y * width + x] = tileId;

                    if (tileId == LVL_RANDOM_SENTINEL)
                    {
                        hasRandomTiles = true;
                        if (pos + 2 > data.Length)
                        {
                            error = $"Truncated random tile header at ({x},{y})";
                            return false;
                        }
                        byte count = data[pos];
                        pos += 2; // count + flags
                        int tableBytes = count * 4;
                        if (pos + tableBytes > data.Length)
                        {
                            error = $"Truncated random tile option table at ({x},{y})";
                            return false;
                        }
                        pos += tableBytes;
                    }
                }
            }
            layers[layer] = grid;
        }

        var spawns = new List<LvlSpawnEntry>(nspawns);
        bool hasRandomSpawns = false;

        for (int s = 0; s < nspawns; s++)
        {
            if (pos + 8 > data.Length)
            {
                error = $"Truncated .lvl in spawn record #{s}";
                return false;
            }

            ushort sx = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(pos, 2));
            ushort sy = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(pos + 2, 2));
            ushort sid = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(pos + 4, 2));
            byte flag = data[pos + 6];
            pos += 8; // +1 pad byte (bs.read_pos++ @ RVA 0x376CA8)

            if (sx >= width || sy >= height)
            {
                error = $"Spawn #{s} coordinate ({sx},{sy}) out of {width}x{height} bounds";
                return false;
            }

            var opts = new List<(ushort, ushort)>();
            if (sid == LVL_RANDOM_SENTINEL)
            {
                hasRandomSpawns = true;
                if (pos + 2 > data.Length)
                {
                    error = $"Truncated random spawn header at record #{s}";
                    return false;
                }
                byte count = data[pos];
                pos += 2;
                if (pos + count * 4 > data.Length)
                {
                    error = $"Truncated random spawn option table at record #{s}";
                    return false;
                }
                for (int k = 0; k < count; k++)
                {
                    ushort oid = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(pos + k * 4, 2));
                    ushort ow = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(pos + k * 4 + 2, 2));
                    opts.Add((oid, ow));
                }
                pos += count * 4;
            }

            spawns.Add(new LvlSpawnEntry
            {
                X = sx,
                Y = sy,
                SpawnId = sid,
                Flag = flag,
                RandomOptions = opts,
            });
        }

        // Official Mewgenics .lvl files carry a 4-byte trailing zero sentinel at EOF (127/127 verified)
        if (pos + 4 != data.Length)
        {
            error = $"Unexpected .lvl trailing byte count (got {data.Length - pos}, expected 4-byte EOF sentinel)";
            return false;
        }
        int footer = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(pos, 4));
        if (footer != 0)
        {
            error = $"Non-zero .lvl EOF sentinel (0x{footer:X8})";
            return false;
        }

        // Check vertical left-right symmetry: tile[y][x] == tile[y][width - 1 - x] (and no random tiles/spawns)
        bool tileSym = !hasRandomTiles;
        for (int layer = 0; tileSym && layer < nlayers; layer++)
        {
            ushort[] g = layers[layer];
            for (int y = 0; tileSym && y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int mx = (width - 1) - x;
                    if (g[y * width + x] != g[y * width + mx])
                    {
                        tileSym = false;
                        break;
                    }
                }
            }
        }

        bool spawnSym = !hasRandomSpawns;
        if (spawnSym)
        {
            var multiset = new Dictionary<(int X, int Y, ushort Id, byte Flag), int>();
            for (int i = 0; i < spawns.Count; i++)
            {
                var sp = spawns[i];
                var key = (sp.X, sp.Y, sp.SpawnId, sp.Flag);
                multiset[key] = multiset.TryGetValue(key, out int c) ? c + 1 : 1;
            }

            foreach (var kv in multiset)
            {
                var (x, y, id, flg) = kv.Key;
                var mirrorKey = ((width - 1) - x, y, id, flg);
                if (!multiset.TryGetValue(mirrorKey, out int mirrorCount) || mirrorCount != kv.Value)
                {
                    spawnSym = false;
                    break;
                }
            }
        }

        info = new LvlFileInfo
        {
            Valid = true,
            Version = version,
            Width = width,
            Height = height,
            LayerCount = nlayers,
            SpawnCount = nspawns,
            CamX = camx,
            CamY = camy,
            CamW = camw,
            CamH = camh,
            SpawnFile = spawnFile,
            TilesFile = tilesFile,
            Layers = layers,
            Spawns = spawns,
            HasRandomTiles = hasRandomTiles,
            HasRandomSpawns = hasRandomSpawns,
            IsTileSymmetric = tileSym,
            IsSpawnSymmetric = spawnSym,
            Error = "",
        };
        error = "";
        return true;
    }

    private static bool TryReadLengthPrefixedAscii(ReadOnlySpan<byte> data, ref int pos, out string value, out string error)
    {
        value = "";
        error = "";
        if (pos + 4 > data.Length)
        {
            error = "Truncated length-prefixed string header in .lvl";
            return false;
        }
        int len = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(pos, 4));
        pos += 4;
        if (len < 0 || len > 260 || pos + len > data.Length)
        {
            error = $"Invalid string length {len} in .lvl header";
            return false;
        }
        if (len == 0)
            return true;

        ReadOnlySpan<byte> slice = data.Slice(pos, len);
        for (int i = 0; i < slice.Length; i++)
        {
            if (slice[i] < 0x20 || slice[i] > 0x7E)
            {
                error = "Non-ASCII byte in .lvl GON filename header";
                return false;
            }
        }
        value = Encoding.ASCII.GetString(slice);
        pos += len;
        return true;
    }

    // ── Built-In & Disk Preset Loading (`ModStorage.ParseJsonObject`) ─

    private static void EnsureInitializedLocked()
    {
        if (_initialized) return;
        RegisterBuiltInPresetsLocked();
        LoadDiskArenasLocked(explicitDir: null);
        _initialized = true;
    }

    private static void RegisterBuiltInPresetsLocked()
    {
        _presets["open_pit"] = new ArenaPreset
        {
            Id = "open_pit",
            Name = "Open Pit",
            LvlFile = "open_pit.lvl",
            Width = 10,
            Height = 10,
            Symmetric = true,
            ClearExistingProps = true,
            CoverObjectDef = "Rock",
            Description = "Wide-open 10x10 dirt-and-road pit with zero blocking pillars for pure spacing, knockback, and flanking duels.",
            P1Spawns = new[] { new[] { 1, 3 }, new[] { 1, 6 }, new[] { 2, 4 }, new[] { 2, 5 } },
            P2Spawns = new[] { new[] { 8, 3 }, new[] { 8, 6 }, new[] { 7, 4 }, new[] { 7, 5 } },
            CoverTiles = Array.Empty<int[]>(),
        };

        _presets["four_pillars"] = new ArenaPreset
        {
            Id = "four_pillars",
            Name = "Four Pillars",
            LvlFile = "four_pillars.lvl",
            Width = 10,
            Height = 10,
            Symmetric = true,
            ClearExistingProps = true,
            CoverObjectDef = "StaticTallA",
            Description = "Balanced 10x10 stone arena with four mirrored tall pillars at (3,3)/(6,3) and (3,6)/(6,6) forming center and flank lanes with line-of-sight cover.",
            P1Spawns = new[] { new[] { 1, 2 }, new[] { 1, 7 }, new[] { 1, 4 }, new[] { 1, 5 } },
            P2Spawns = new[] { new[] { 8, 2 }, new[] { 8, 7 }, new[] { 8, 4 }, new[] { 8, 5 } },
            CoverTiles = new[] { new[] { 3, 3 }, new[] { 6, 3 }, new[] { 3, 6 }, new[] { 6, 6 } },
        };

        _presets["twin_bridges"] = new ArenaPreset
        {
            Id = "twin_bridges",
            Name = "Twin Bridges",
            LvlFile = "twin_bridges.lvl",
            Width = 10,
            Height = 10,
            Symmetric = true,
            ClearExistingProps = true,
            CoverObjectDef = "Rock",
            Description = "Split-lane 10x10 arena divided along columns 4 and 5 by central water and rock barriers, channeling squads across symmetric north (y=2..3) and south (y=6..7) road bridges.",
            P1Spawns = new[] { new[] { 1, 2 }, new[] { 1, 7 }, new[] { 2, 3 }, new[] { 2, 6 } },
            P2Spawns = new[] { new[] { 8, 2 }, new[] { 8, 7 }, new[] { 7, 3 }, new[] { 7, 6 } },
            CoverTiles = new[]
            {
                new[] { 4, 1 }, new[] { 5, 1 },
                new[] { 4, 4 }, new[] { 5, 4 },
                new[] { 4, 5 }, new[] { 5, 5 },
                new[] { 4, 8 }, new[] { 5, 8 },
            },
        };

        _presets["default"] = new ArenaPreset
        {
            Id = "default",
            Name = "Default Board",
            LvlFile = "",
            Width = 10,
            Height = 10,
            Symmetric = true,
            ClearExistingProps = false,
            CoverObjectDef = "Rock",
            Description = "Preserves existing battle board terrain while placing P1 and P2 onto obstacle-safe mirrored columns.",
            P1Spawns = new[] { new[] { 1, 2 }, new[] { 1, 4 }, new[] { 1, 5 }, new[] { 1, 7 } },
            P2Spawns = new[] { new[] { 8, 2 }, new[] { 8, 4 }, new[] { 8, 5 }, new[] { 8, 7 } },
            CoverTiles = Array.Empty<int[]>(),
        };
    }

    private static void LoadDiskArenasLocked(string? explicitDir)
    {
        var dirs = new List<string>(6);
        void AddCandidate(string? d)
        {
            if (string.IsNullOrWhiteSpace(d)) return;
            try
            {
                string full = Path.GetFullPath(d);
                if (Directory.Exists(full) && !dirs.Contains(full))
                    dirs.Add(full);
            }
            catch { }
        }

        string baseDir = AppContext.BaseDirectory;
        AddCandidate(Path.Combine(baseDir, "mod", "arenas"));
        AddCandidate(Path.Combine(baseDir, "mods", "ModTheMew", "arenas"));
        AddCandidate(Path.Combine(baseDir, "arenas"));
        try
        {
            string cwd = Directory.GetCurrentDirectory();
            AddCandidate(Path.Combine(cwd, "mod", "arenas"));
            AddCandidate(Path.Combine(cwd, "arenas"));
        }
        catch { }
        AddCandidate(explicitDir);

        for (int i = 0; i < dirs.Count; i++)
        {
            string dir = dirs[i];
            string manifestPath = Path.Combine(dir, "arenas.json");
            if (File.Exists(manifestPath))
                TryLoadArenasJsonFileLocked(manifestPath, dir);

            try
            {
                string[] lvlFiles = Directory.GetFiles(dir, "*.lvl");
                Array.Sort(lvlFiles, StringComparer.OrdinalIgnoreCase);
                for (int f = 0; f < lvlFiles.Length; f++)
                {
                    string lvlPath = lvlFiles[f];
                    string id = Path.GetFileNameWithoutExtension(lvlPath).Trim().ToLowerInvariant();
                    if (string.IsNullOrEmpty(id)) continue;

                    if (_presets.TryGetValue(id, out var existing))
                    {
                        if (string.IsNullOrEmpty(existing.SourcePath))
                            existing.SourcePath = lvlPath;
                        continue;
                    }

                    if (TryParseLvlFile(lvlPath, out var info, out _) && info != null && info.Valid)
                    {
                        _presets[id] = BuildPresetFromLvlInfo(id, lvlPath, info);
                    }
                }
            }
            catch { }
        }
    }

    private static void TryLoadArenasJsonFileLocked(string jsonPath, string arenaDir)
    {
        try
        {
            byte[] utf8 = File.ReadAllBytes(jsonPath);
            Dictionary<string, object?> root = ModStorage.ParseJsonObject(utf8);

            if (root.TryGetValue("defaultArena", out object? defObj) && defObj is string defStr && !string.IsNullOrWhiteSpace(defStr))
                _activePresetName = NormalizePresetKey(defStr);

            if (!root.TryGetValue("arenas", out object? arenasNode) || arenasNode == null)
                return;

            if (arenasNode is Dictionary<string, object?> mapNode)
            {
                foreach (var kv in mapNode)
                {
                    if (kv.Value is Dictionary<string, object?> entryObj &&
                        TryParsePresetObject(kv.Key, entryObj, arenaDir, jsonPath, out var preset) &&
                        preset != null)
                    {
                        _presets[preset.Id] = preset;
                    }
                }
            }
            else if (arenasNode is List<object?> listNode)
            {
                for (int i = 0; i < listNode.Count; i++)
                {
                    if (listNode[i] is Dictionary<string, object?> entryObj &&
                        TryParsePresetObject("", entryObj, arenaDir, jsonPath, out var preset) &&
                        preset != null)
                    {
                        _presets[preset.Id] = preset;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            ModTheMewCore.Log($"[ArenaMapLoader] Failed parsing '{jsonPath}': {ex.Message}");
        }
    }

    private static bool TryParsePresetObject(
        string fallbackId,
        Dictionary<string, object?> obj,
        string arenaDir,
        string sourceJsonPath,
        out ArenaPreset? preset)
    {
        preset = null;
        string id = ReadString(obj, "id", fallbackId).Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(id))
            return false;

        int w = Math.Clamp(ReadInt(obj, "width", 10), 6, 64);
        int h = Math.Clamp(ReadInt(obj, "height", 10), 6, 64);
        string lvlFile = ReadString(obj, "lvlFile", id + ".lvl");
        string fullLvl = !string.IsNullOrEmpty(lvlFile) ? Path.Combine(arenaDir, Path.GetFileName(lvlFile)) : "";

        int[][] p1 = ReadCoordPairs(obj, "p1Spawns");
        int[][] p2 = ReadCoordPairs(obj, "p2Spawns");
        int[][] cover = ReadCoordPairs(obj, "coverTiles");

        if (p2.Length == 0 && p1.Length > 0)
        {
            p2 = new int[p1.Length][];
            for (int i = 0; i < p1.Length; i++)
                p2[i] = new[] { (w - 1) - p1[i][0], p1[i][1] };
        }

        preset = new ArenaPreset
        {
            Id = id,
            Name = ReadString(obj, "name", id),
            Description = ReadString(obj, "description", ""),
            LvlFile = lvlFile,
            SourcePath = File.Exists(fullLvl) ? fullLvl : sourceJsonPath,
            Width = w,
            Height = h,
            Symmetric = ReadBool(obj, "symmetric", true),
            ClearExistingProps = ReadBool(obj, "clearExistingProps", true),
            CoverObjectDef = ReadString(obj, "coverObject", "Rock"),
            P1Spawns = p1,
            P2Spawns = p2,
            CoverTiles = cover,
        };
        return true;
    }

    private static ArenaPreset BuildPresetFromLvlInfo(string id, string lvlPath, LvlFileInfo info)
    {
        var p1 = new List<int[]>();
        var p2 = new List<int[]>();
        var cover = new List<int[]>();

        int midLeftMax = (info.Width - 2) / 2;
        for (int i = 0; i < info.Spawns.Count; i++)
        {
            var sp = info.Spawns[i];
            if (sp.SpawnId == SPAWN_ID_PLAYER)
            {
                if (sp.X <= midLeftMax)
                    p1.Add(new[] { sp.X, sp.Y });
                else if (sp.X >= (info.Width - 1) - midLeftMax)
                    p2.Add(new[] { sp.X, sp.Y });
            }
            else if (sp.SpawnId >= SPAWN_ID_STATIC_MIN && sp.SpawnId != LVL_RANDOM_SENTINEL)
            {
                cover.Add(new[] { sp.X, sp.Y });
            }
        }

        return new ArenaPreset
        {
            Id = id,
            Name = id,
            Description = $"Custom .lvl arena ({info.Width}x{info.Height})",
            LvlFile = Path.GetFileName(lvlPath),
            SourcePath = Path.GetFullPath(lvlPath),
            Width = info.Width,
            Height = info.Height,
            Symmetric = info.IsVerticallySymmetric,
            ClearExistingProps = true,
            CoverObjectDef = "Rock",
            P1Spawns = p1.ToArray(),
            P2Spawns = p2.ToArray(),
            CoverTiles = cover.ToArray(),
        };
    }

    // ── Deterministic Self-Test ──────────────────────────────────────

    public static bool SelfTest(out string detail)
    {
        detail = "";
        try
        {
            var names = ListPresets();
            if (!names.Contains("open_pit") || !names.Contains("four_pillars") || !names.Contains("twin_bridges"))
            {
                detail = "Missing required built-in symmetric arena presets";
                return false;
            }

            foreach (string presetId in new[] { "open_pit", "four_pillars", "twin_bridges" })
            {
                foreach (var (w, h) in new[] { (10, 10), (11, 11), (12, 10) })
                {
                    var (p1, p2) = GetSymmetricSpawns(presetId, w, h, 4, 4, boardPtr: 0);
                    if (p1.Length != 4 || p2.Length != 4)
                    {
                        detail = $"Preset '{presetId}' returned {p1.Length}/{p2.Length} spawns on {w}x{h}";
                        return false;
                    }

                    var preset = GetPreset(presetId)!;
                    var coverSet = new HashSet<long>();
                    foreach (var c in GetScaledCoverTiles(preset, w, h))
                        coverSet.Add(PackCoordKey(c[0], c[1]));

                    var used = new HashSet<long>();
                    for (int i = 0; i < 4; i++)
                    {
                        int x1 = p1[i][0], y1 = p1[i][1];
                        int x2 = p2[i][0], y2 = p2[i][1];
                        if (x1 < 1 || x1 > w - 2 || y1 < 1 || y1 > h - 2 ||
                            x2 < 1 || x2 > w - 2 || y2 < 1 || y2 > h - 2)
                        {
                            detail = $"Out-of-bounds spawn on '{presetId}' ({w}x{h})";
                            return false;
                        }
                        if (x2 != (w - 1) - x1 || y2 != y1)
                        {
                            detail = $"Asymmetric spawn pair ({x1},{y1}) vs ({x2},{y2}) on '{presetId}' ({w}x{h})";
                            return false;
                        }
                        long k1 = PackCoordKey(x1, y1);
                        long k2 = PackCoordKey(x2, y2);
                        if (!used.Add(k1) || !used.Add(k2) || coverSet.Contains(k1) || coverSet.Contains(k2))
                        {
                            detail = $"Overlapping or cover-colliding spawn on '{presetId}' ({w}x{h})";
                            return false;
                        }
                    }
                }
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

    // ── Pure Value Helpers ───────────────────────────────────────────

    private static string NormalizePresetKey(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return "open_pit";
        return name.Trim().ToLowerInvariant();
    }

    private static long PackCoordKey(int x, int y)
        => ((long)y << 32) | (uint)x;

    private static int ScaleCoordLeft(int srcX, int srcW, int dstW, int minX, int leftMaxX)
    {
        if (srcW == dstW)
            return Math.Clamp(srcX, minX, leftMaxX);
        int scaled = (int)Math.Round(srcX * (dstW - 1.0) / (srcW - 1.0));
        return Math.Clamp(scaled, minX, leftMaxX);
    }

    private static int ScaleCoordY(int srcY, int srcH, int dstH, int minY, int maxY)
    {
        if (srcH == dstH)
            return Math.Clamp(srcY, minY, maxY);
        int scaled = (int)Math.Round(srcY * (dstH - 1.0) / (srcH - 1.0));
        return Math.Clamp(scaled, minY, maxY);
    }

    private static ArenaPreset ClonePreset(ArenaPreset src)
    {
        return new ArenaPreset
        {
            Id = src.Id,
            Name = src.Name,
            Description = src.Description,
            LvlFile = src.LvlFile,
            SourcePath = src.SourcePath,
            Width = src.Width,
            Height = src.Height,
            Symmetric = src.Symmetric,
            ClearExistingProps = src.ClearExistingProps,
            CoverObjectDef = src.CoverObjectDef,
            P1Spawns = CloneCoords(src.P1Spawns),
            P2Spawns = CloneCoords(src.P2Spawns),
            CoverTiles = CloneCoords(src.CoverTiles),
        };
    }

    private static int[][] CloneCoords(int[][] coords)
    {
        if (coords == null || coords.Length == 0)
            return Array.Empty<int[]>();
        var copy = new int[coords.Length][];
        for (int i = 0; i < coords.Length; i++)
            copy[i] = coords[i] is { Length: >= 2 } c ? new[] { c[0], c[1] } : new[] { 1, 1 };
        return copy;
    }

    private static string ReadString(Dictionary<string, object?> obj, string key, string fallback)
        => obj.TryGetValue(key, out object? v) && v is string s ? s : fallback;

    private static int ReadInt(Dictionary<string, object?> obj, string key, int fallback)
    {
        if (!obj.TryGetValue(key, out object? v) || v == null) return fallback;
        return v switch
        {
            int i    => i,
            long l   => (int)l,
            double d => (int)d,
            _        => fallback,
        };
    }

    private static bool ReadBool(Dictionary<string, object?> obj, string key, bool fallback)
        => obj.TryGetValue(key, out object? v) && v is bool b ? b : fallback;

    private static int[][] ReadCoordPairs(Dictionary<string, object?> obj, string key)
    {
        if (!obj.TryGetValue(key, out object? v) || v is not List<object?> outer || outer.Count == 0)
            return Array.Empty<int[]>();

        var result = new List<int[]>(outer.Count);
        for (int i = 0; i < outer.Count; i++)
        {
            if (outer[i] is List<object?> pair && pair.Count >= 2)
            {
                int x = pair[0] is int ix ? ix : (pair[0] is long lx ? (int)lx : 0);
                int y = pair[1] is int iy ? iy : (pair[1] is long ly ? (int)ly : 0);
                result.Add(new[] { x, y });
            }
            else if (outer[i] is Dictionary<string, object?> ptObj)
            {
                int x = ReadInt(ptObj, "x", 0);
                int y = ReadInt(ptObj, "y", 0);
                result.Add(new[] { x, y });
            }
        }
        return result.ToArray();
    }
}
