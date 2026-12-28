"""VS polish offline tests: VS Lua rulesets, host-authoritative snapshot/desync wiring, and symmetric `.lvl` arenas."""

from __future__ import annotations

import copy
import json
import os
import re
import struct
import unittest

from tests.validators import REPO_ROOT, validate_lua_syntax_balance

REQUIRED_ARENA_PRESETS = ("open_pit", "four_pillars", "twin_bridges")
PLAYER_SPAWN_ID = 1
WATER_TILE_ID = 1
COVER_OBJECT_SPAWN_IDS = {
    "Rock": 5000,
    "StaticTallA": 5003,
    "Static1x1A": 5016,
    "Static1x1B": 5017,
    "Boulder": 5031,
    "LabSupportPillar": 5050,
}


# ── Binary `.lvl` (`glaiel::LevelResource`) & `arenas.json` Validators ────────

def build_synthetic_lvl_bytes(
    width: int = 10,
    height: int = 10,
    tiles: list[list[int]] | None = None,
    spawns: list[tuple[int, int, int, int]] | None = None,
    version: int = 2,
    spawn_file: str = "spawns.gon",
    tiles_file: str = "tiles.gon",
    footer: int = 0,
) -> bytes:
    """Construct a binary `glaiel::LevelResource` `.lvl` payload for positive/negative unit tests."""
    if tiles is None:
        tiles = [[2 for _ in range(width)] for _ in range(height)]
    if spawns is None:
        spawns = [
            (1, 3, PLAYER_SPAWN_ID, 0),
            (width - 2, 3, PLAYER_SPAWN_ID, 0),
        ]

    parts: list[bytes] = [
        struct.pack("<9i", version, width, height, 1, len(spawns), 0, 0, width, height),
    ]
    sb = spawn_file.encode("ascii")
    tb = tiles_file.encode("ascii")
    parts.append(struct.pack("<i", len(sb)) + sb)
    parts.append(struct.pack("<i", len(tb)) + tb)
    parts.append(b"\x00" * 8)

    for y in range(height):
        for x in range(width):
            parts.append(struct.pack("<H", tiles[y][x]))

    for sx, sy, sid, wave in spawns:
        parts.append(struct.pack("<HHHBB", sx, sy, sid, wave, 0))

    parts.append(struct.pack("<i", footer))
    return b"".join(parts)


def parse_and_validate_lvl_bytes(
    data: bytes,
    label: str = "<lvl>",
    require_vertical_symmetry: bool = True,
) -> dict:
    """
    Parse and validate a Mewgenics `glaiel::LevelResource` binary `.lvl` stream:
      1. Header (`version` in {1, 2}, `width`/`height` in 4..64, `nlayers` >= 1, camera bounds)
      2. Length-prefixed ASCII GON references (`spawns.gon`, `tiles.gon`) + 8-byte reserved skip
      3. Row-major tile layers (including `0xFFFF` weighted-random tile entries)
      4. Spawn records (`x`, `y` in bounds, including `0xFFFF` weighted-random spawn entries)
      5. Exact 4-byte zero EOF footer with 0 trailing bytes
      6. Optional vertical-axis mirror symmetry (`x <-> width - 1 - x`) across tiles and spawns
    """
    if not isinstance(data, (bytes, bytearray)) or len(data) < 56:
        raise ValueError(f"{label}: truncated .lvl header ({len(data) if isinstance(data, (bytes, bytearray)) else 0} B)")

    version, width, height, nlayers, nspawns, camx, camy, camw, camh = struct.unpack_from("<9i", data, 0)
    if version not in (1, 2):
        raise ValueError(f"{label}: unsupported .lvl version {version} (expected 1 or 2)")
    if not (4 <= width <= 64 and 4 <= height <= 64):
        raise ValueError(f"{label}: invalid board dimensions {width}x{height}")
    if not (1 <= nlayers <= 8):
        raise ValueError(f"{label}: invalid nlayers {nlayers}")
    if not (0 <= nspawns <= width * height * 2):
        raise ValueError(f"{label}: invalid nspawns {nspawns}")
    if (camx, camy, camw, camh) != (0, 0, width, height):
        raise ValueError(f"{label}: camera bounds {(camx, camy, camw, camh)} != (0, 0, {width}, {height})")

    pos = 36

    def read_ascii_ref(field_name: str, allow_empty: bool = False) -> str:
        nonlocal pos
        if pos + 4 > len(data):
            raise ValueError(f"{label}: EOF reading {field_name} length")
        slen = struct.unpack_from("<i", data, pos)[0]
        pos += 4
        if slen < 0 or slen > 128 or pos + slen > len(data):
            raise ValueError(f"{label}: invalid {field_name} length {slen}")
        if slen == 0 and not allow_empty:
            raise ValueError(f"{label}: empty {field_name}")
        try:
            s = bytes(data[pos : pos + slen]).decode("ascii")
        except UnicodeDecodeError as exc:
            raise ValueError(f"{label}: non-ASCII {field_name}") from exc
        pos += slen
        return s

    spawn_file = read_ascii_ref("spawn_file", allow_empty=False)
    tiles_file = read_ascii_ref("tiles_file", allow_empty=(version == 1))
    if not spawn_file.endswith(".gon"):
        raise ValueError(f"{label}: spawn_file '{spawn_file}' must reference a .gon file")
    if version >= 2 and not tiles_file.endswith(".gon"):
        raise ValueError(f"{label}: tiles_file '{tiles_file}' must reference a .gon file")

    if pos + 8 > len(data):
        raise ValueError(f"{label}: EOF in 8-byte reserved header skip")
    reserved0, reserved1 = struct.unpack_from("<2I", data, pos)
    pos += 8
    if reserved0 != 0 or reserved1 != 0:
        raise ValueError(f"{label}: non-zero reserved header dwords ({reserved0}, {reserved1})")

    layers: list[list[list[object]]] = []
    for layer_idx in range(nlayers):
        grid: list[list[object]] = []
        for y in range(height):
            row: list[object] = []
            for x in range(width):
                if pos + 2 > len(data):
                    raise ValueError(f"{label}: EOF in tile layer {layer_idx} at ({x}, {y})")
                tile_id = struct.unpack_from("<H", data, pos)[0]
                pos += 2
                if tile_id == 0xFFFF:
                    if pos + 2 > len(data):
                        raise ValueError(f"{label}: EOF in weighted tile header at ({x}, {y})")
                    opt_count, opt_flags = struct.unpack_from("<BB", data, pos)
                    pos += 2
                    extra = 4 * opt_count
                    if opt_count == 0 or pos + extra > len(data):
                        raise ValueError(f"{label}: invalid weighted tile options at ({x}, {y})")
                    opts = tuple(
                        struct.unpack_from("<HH", data, pos + 4 * k)
                        for k in range(opt_count)
                    )
                    pos += extra
                    row.append(("random", opt_flags, opts))
                else:
                    row.append(tile_id)
            grid.append(row)
        layers.append(grid)

    spawns: list[tuple[int, int, object, int]] = []
    occupied_spawns: set[tuple[int, int]] = set()
    for s_idx in range(nspawns):
        if pos + 8 > len(data):
            raise ValueError(f"{label}: EOF in spawn record #{s_idx}")
        sx, sy, sid, wave, _pad = struct.unpack_from("<HHHBB", data, pos)
        pos += 8
        if not (0 <= sx < width and 0 <= sy < height):
            raise ValueError(f"{label}: spawn #{s_idx} ({sx}, {sy}) outside {width}x{height} board")
        spawn_spec: object = sid
        if sid == 0xFFFF:
            if pos + 2 > len(data):
                raise ValueError(f"{label}: EOF in weighted spawn #{s_idx}")
            opt_count, opt_flags = struct.unpack_from("<BB", data, pos)
            pos += 2
            extra = 4 * opt_count
            if opt_count == 0 or pos + extra > len(data):
                raise ValueError(f"{label}: invalid weighted spawn options on #{s_idx}")
            opts = tuple(
                struct.unpack_from("<HH", data, pos + 4 * k)
                for k in range(opt_count)
            )
            pos += extra
            spawn_spec = ("random", opt_flags, opts)

        if (sx, sy) in occupied_spawns:
            raise ValueError(f"{label}: duplicate spawn record at tile ({sx}, {sy})")
        occupied_spawns.add((sx, sy))
        spawns.append((sx, sy, spawn_spec, wave))

    if pos + 4 != len(data):
        raise ValueError(f"{label}: expected 4-byte EOF footer at offset {pos}, file length is {len(data)}")
    footer = struct.unpack_from("<i", data, pos)[0]
    if footer != 0:
        raise ValueError(f"{label}: non-zero EOF footer {footer}")

    if require_vertical_symmetry:
        for layer_idx, grid in enumerate(layers):
            for y in range(height):
                for x in range(width):
                    mx = width - 1 - x
                    if grid[y][x] != grid[y][mx]:
                        raise ValueError(
                            f"{label}: tile asymmetry on layer {layer_idx} row {y}: "
                            f"x={x} ({grid[y][x]!r}) != mirror x={mx} ({grid[y][mx]!r})"
                        )

        spawn_map = {(sx, sy): (sid, wave) for sx, sy, sid, wave in spawns}
        for sx, sy, sid, wave in spawns:
            mx = width - 1 - sx
            mirror = spawn_map.get((mx, sy))
            if mirror != (sid, wave):
                raise ValueError(
                    f"{label}: spawn asymmetry at ({sx}, {sy})={(sid, wave)!r}; "
                    f"mirror ({mx}, {sy}) has {mirror!r}"
                )

    return {
        "version": version,
        "width": width,
        "height": height,
        "nlayers": nlayers,
        "nspawns": nspawns,
        "spawn_file": spawn_file,
        "tiles_file": tiles_file,
        "layers": layers,
        "spawns": spawns,
    }


def validate_arenas_manifest(
    manifest: dict,
    lvl_blobs: dict[str, bytes] | None = None,
    required_presets: tuple[str, ...] = REQUIRED_ARENA_PRESETS,
) -> dict:
    """Validate `mod/arenas/arenas.json` schema, vertical-axis symmetry, and optional `.lvl` cross-checks."""
    if not isinstance(manifest, dict):
        raise ValueError("arenas.json root must be a JSON object")
    if manifest.get("version") != 1:
        raise ValueError(f"arenas.json unsupported version: {manifest.get('version')!r}")
    if manifest.get("format") != "modthemew.arenas.v1":
        raise ValueError(f"arenas.json unexpected format: {manifest.get('format')!r}")

    arenas = manifest.get("arenas")
    if not isinstance(arenas, dict) or not arenas:
        raise ValueError("arenas.json 'arenas' must be a non-empty object")

    default_arena = manifest.get("defaultArena")
    if not isinstance(default_arena, str) or default_arena not in arenas:
        raise ValueError(f"arenas.json 'defaultArena' ({default_arena!r}) must exist in 'arenas'")

    for req_id in required_presets:
        if req_id not in arenas:
            raise ValueError(f"arenas.json missing required symmetric preset '{req_id}'")

    for arena_key, entry in arenas.items():
        if not isinstance(entry, dict):
            raise ValueError(f"Arena '{arena_key}' must be an object")
        if entry.get("id") != arena_key:
            raise ValueError(f"Arena '{arena_key}' id mismatch: {entry.get('id')!r}")
        for str_field in ("name", "lvlFile", "description", "coverObject"):
            val = entry.get(str_field)
            if not isinstance(val, str) or not val.strip():
                raise ValueError(f"Arena '{arena_key}' missing non-empty '{str_field}'")
        if ".." in entry["lvlFile"] or "/" in entry["lvlFile"] or "\\" in entry["lvlFile"]:
            raise ValueError(f"Arena '{arena_key}' invalid lvlFile '{entry['lvlFile']}'")

        width = entry.get("width")
        height = entry.get("height")
        if not isinstance(width, int) or not isinstance(height, int) or width < 6 or height < 6:
            raise ValueError(f"Arena '{arena_key}' invalid dimensions {width!r}x{height!r}")

        if entry.get("symmetric") is not True or entry.get("symmetryAxis") != "vertical":
            raise ValueError(f"Arena '{arena_key}' must declare symmetric=true and symmetryAxis='vertical'")

        def parse_coord_list(field: str, min_len: int) -> list[tuple[int, int]]:
            raw = entry.get(field)
            if not isinstance(raw, list) or len(raw) < min_len:
                raise ValueError(f"Arena '{arena_key}' field '{field}' must be a list of >= {min_len} [x, y] pairs")
            coords: list[tuple[int, int]] = []
            seen: set[tuple[int, int]] = set()
            for pair in raw:
                if (
                    not isinstance(pair, list)
                    or len(pair) != 2
                    or not isinstance(pair[0], int)
                    or not isinstance(pair[1], int)
                    or isinstance(pair[0], bool)
                    or isinstance(pair[1], bool)
                ):
                    raise ValueError(f"Arena '{arena_key}' invalid coordinate {pair!r} in '{field}'")
                pt = (pair[0], pair[1])
                if not (1 <= pt[0] <= width - 2 and 1 <= pt[1] <= height - 2):
                    raise ValueError(
                        f"Arena '{arena_key}' coordinate {pt} in '{field}' outside safe interior "
                        f"[1..{width - 2}]x[1..{height - 2}]"
                    )
                if pt in seen:
                    raise ValueError(f"Arena '{arena_key}' duplicate coordinate {pt} in '{field}'")
                seen.add(pt)
                coords.append(pt)
            return coords

        p1_spawns = parse_coord_list("p1Spawns", min_len=4)
        p2_spawns = parse_coord_list("p2Spawns", min_len=4)
        cover_tiles = parse_coord_list("coverTiles", min_len=0)

        if len(p1_spawns) != len(p2_spawns):
            raise ValueError(f"Arena '{arena_key}' p1Spawns count ({len(p1_spawns)}) != p2Spawns ({len(p2_spawns)})")

        # Verify P1 sits on left half, P2 sits on right half, and every slot i mirrors X across vertical axis
        for idx, (p1, p2) in enumerate(zip(p1_spawns, p2_spawns)):
            expected_p2 = (width - 1 - p1[0], p1[1])
            if p2 != expected_p2:
                raise ValueError(
                    f"Arena '{arena_key}' spawn slot #{idx} not vertically symmetric: "
                    f"P1={p1} -> expected P2={expected_p2}, got {p2}"
                )
            if p1[0] * 2 >= width - 1:
                raise ValueError(f"Arena '{arena_key}' P1 spawn {p1} must lie on left half of {width}x{height} board")

        cover_set = set(cover_tiles)
        for cx, cy in cover_tiles:
            mirror_cover = (width - 1 - cx, cy)
            if mirror_cover not in cover_set:
                raise ValueError(
                    f"Arena '{arena_key}' coverTile {(cx, cy)} missing mirrored coverTile {mirror_cover}"
                )

        overlap_p1_p2 = set(p1_spawns) & set(p2_spawns)
        if overlap_p1_p2:
            raise ValueError(f"Arena '{arena_key}' p1Spawns and p2Spawns overlap at {sorted(overlap_p1_p2)}")
        overlap_cover = (set(p1_spawns) | set(p2_spawns)) & cover_set
        if overlap_cover:
            raise ValueError(f"Arena '{arena_key}' spawns overlap coverTiles at {sorted(overlap_cover)}")

        if lvl_blobs is not None:
            lvl_name = entry["lvlFile"]
            if lvl_name not in lvl_blobs:
                raise ValueError(f"Arena '{arena_key}' references missing .lvl file '{lvl_name}'")
            parsed_lvl = parse_and_validate_lvl_bytes(
                lvl_blobs[lvl_name],
                label=lvl_name,
                require_vertical_symmetry=True,
            )
            if (parsed_lvl["width"], parsed_lvl["height"]) != (width, height):
                raise ValueError(
                    f"Arena '{arena_key}' dimensions {width}x{height} != {lvl_name} "
                    f"{parsed_lvl['width']}x{parsed_lvl['height']}"
                )

            base_grid = parsed_lvl["layers"][0]
            for sx, sy in p1_spawns + p2_spawns:
                if base_grid[sy][sx] == WATER_TILE_ID:
                    raise ValueError(f"Arena '{arena_key}' spawn {(sx, sy)} lands on sunken WaterTile in {lvl_name}")

            lvl_player_spawns = {(sx, sy) for sx, sy, sid, _w in parsed_lvl["spawns"] if sid == PLAYER_SPAWN_ID}
            expected_player_spawns = set(p1_spawns) | set(p2_spawns)
            if lvl_player_spawns != expected_player_spawns:
                raise ValueError(
                    f"Arena '{arena_key}' PlayerSpawn mismatch vs {lvl_name}: "
                    f"json={sorted(expected_player_spawns)} lvl={sorted(lvl_player_spawns)}"
                )

            expected_cover_id = COVER_OBJECT_SPAWN_IDS.get(entry["coverObject"])
            lvl_cover_spawns = {(sx, sy): sid for sx, sy, sid, _w in parsed_lvl["spawns"] if sid != PLAYER_SPAWN_ID}
            if set(lvl_cover_spawns.keys()) != cover_set:
                raise ValueError(
                    f"Arena '{arena_key}' coverTiles mismatch vs {lvl_name}: "
                    f"json={sorted(cover_set)} lvl={sorted(lvl_cover_spawns.keys())}"
                )
            if expected_cover_id is not None:
                for pt, sid in lvl_cover_spawns.items():
                    if sid != expected_cover_id:
                        raise ValueError(
                            f"Arena '{arena_key}' cover spawn at {pt} has id {sid}, "
                            f"expected {expected_cover_id} ({entry['coverObject']})"
                        )

    return manifest


class TestPhase6LuaRulesetsAndSymmetricArenas(unittest.TestCase):
    def test_hotseat_vs_rules_phase6_exports_telemetry_and_backwards_compat(self) -> None:
        path = os.path.join(REPO_ROOT, "mod", "lua_mods", "hotseat_vs_rules", "init.lua")
        self.assertTrue(os.path.isfile(path), f"Missing {path}")
        with open(path, "rb") as fb:
            raw = fb.read()
        self.assertNotIn(b"\r\n", raw, "hotseat_vs_rules/init.lua must preserve LF line endings")

        src = raw.decode("utf-8")
        validate_lua_syntax_balance(src, label="mod/lua_mods/hotseat_vs_rules/init.lua")

        self.assertIn('mew.api.get("vs_roster")', src)
        self.assertIn('mod.registerApi("hotseat_vs", api)', src)

        # Required backwards-compatible + VS API functions and aliases
        required_functions = (
            "getState",
            "listArenas",
            "getArena",
            "setArena",
            "prepareAutoDraft",
            "clearArena",
            "spawnTeam",
            "spawnDraftedTeams",
            "startMatch",
            "startHotseat",
            "startNetHost",
            "startNetClient",
            "rematch",
            "stop",
            "broadcastSnapshot",
            "handleSnapshot",
            "encodeDecision",
            "applyPortableAction",
            "checkWinner",
        )
        for fn_name in required_functions:
            self.assertRegex(
                src,
                rf"function\s+api\.{fn_name}\s*\(",
                f"hotseat_vs_rules missing required function api.{fn_name}",
            )

        required_aliases = (
            r"api\.status\s*=\s*api\.getState",
            r"api\.launchArena\s*=\s*api\.startMatch",
            r"api\.joinNetHost\s*=\s*api\.startNetClient",
        )
        for alias_pat in required_aliases:
            self.assertRegex(src, alias_pat, f"hotseat_vs_rules missing required alias matching {alias_pat}")

        # Arena presets + snapshot healing + portable action injection contracts
        for preset in REQUIRED_ARENA_PRESETS:
            self.assertIn(f'"{preset}"', src)
        for token in (
            "mew.vs.listArenas",
            "mew.vs.setArena",
            "mew.vs.startMatch",
            "mew.sync.encodeSnapshot",
            "mew.sync.captureSnapshot",
            "mew.sync.diffSnapshot",
            "mew.sync.applyHostSnapshot",
            "mew.sync.injectPortableAction",
            '"VS_SNAPSHOT"',
            '"VS_SYNC_HASH"',
        ):
            self.assertIn(token, src, f"hotseat_vs_rules missing VS integration token {token}")

        # Rich telemetry fields in state / getState() and combat/VS event subscriptions
        for telemetry_key in (
            "arena",
            "roundsCompleted",
            "damageEvents",
            "kos",
            "desyncRecoveries",
            "winnerTeam",
            "rematchCount",
        ):
            self.assertRegex(
                src,
                rf"\b{telemetry_key}\s*=",
                f"hotseat_vs_rules missing telemetry field '{telemetry_key}'",
            )

        for hook_ev in ("combat.receiveDamage", "combat.characterDie", "vs.matchEnded", "vs.matchStarted"):
            self.assertIn(f'"{hook_ev}"', src, f"hotseat_vs_rules missing hook listener for '{hook_ev}'")

    def test_tournament_arena_phase6_rotation_summary_and_rematch(self) -> None:
        path = os.path.join(REPO_ROOT, "mod", "lua_mods", "tournament_arena", "init.lua")
        self.assertTrue(os.path.isfile(path), f"Missing {path}")
        with open(path, "rb") as fb:
            raw = fb.read()
        self.assertNotIn(b"\r\n", raw, "tournament_arena/init.lua must preserve LF line endings")

        src = raw.decode("utf-8")
        validate_lua_syntax_balance(src, label="mod/lua_mods/tournament_arena/init.lua")

        self.assertIn('mew.api.get("vs_roster")', src)
        self.assertIn('mew.api.register("tournament_arena", api)', src)
        self.assertIn("Outside active combat", src)

        required_functions = (
            "getArenaPool",
            "getArenaForRound",
            "draftTeams",
            "create1v1Draft",
            "createBracket",
            "startMatch",
            "rematchCurrent",
            "getMatchSummary",
            "recordResult",
            "checkWinner",
            "bracketSummary",
            "getLog",
            "status",
            "stop",
        )
        for fn_name in required_functions:
            self.assertRegex(
                src,
                rf"function\s+api\.{fn_name}\s*\(",
                f"tournament_arena missing required function api.{fn_name}",
            )

        # Verify canonical round rotation order open_pit -> four_pillars -> twin_bridges + bracket.arenaPool
        pool_match = re.search(
            r'DEFAULT_ARENA_POOL\s*=\s*\{\s*"open_pit"\s*,\s*"four_pillars"\s*,\s*"twin_bridges"\s*\}',
            src,
        )
        self.assertIsNotNone(pool_match, "tournament_arena must define DEFAULT_ARENA_POOL rotation order")
        self.assertRegex(src, r"\barenaPool\s*=\s*arenaPool\b")
        self.assertIn("mew.vs.startMatch", src)

    def test_real_mod_arenas_manifest_and_binary_lvl_files_symmetric(self) -> None:
        arenas_dir = os.path.join(REPO_ROOT, "mod", "arenas")
        manifest_path = os.path.join(arenas_dir, "arenas.json")
        self.assertTrue(os.path.isdir(arenas_dir), f"Missing directory: {arenas_dir}")
        self.assertTrue(os.path.isfile(manifest_path), f"Missing manifest: {manifest_path}")

        with open(manifest_path, "r", encoding="utf-8") as f:
            manifest = json.load(f)

        lvl_blobs: dict[str, bytes] = {}
        for fn in sorted(os.listdir(arenas_dir)):
            if fn.lower().endswith(".lvl"):
                full = os.path.join(arenas_dir, fn)
                with open(full, "rb") as fb:
                    lvl_blobs[fn] = fb.read()

        self.assertGreaterEqual(len(lvl_blobs), 3, f"Expected >= 3 .lvl files in {arenas_dir}")
        for preset in REQUIRED_ARENA_PRESETS:
            self.assertIn(f"{preset}.lvl", lvl_blobs)

        validated = validate_arenas_manifest(manifest, lvl_blobs=lvl_blobs)
        self.assertEqual(validated["defaultArena"], "open_pit")

    def test_synthetic_lvl_and_arena_symmetry_negative_cases(self) -> None:
        good_lvl = build_synthetic_lvl_bytes(
            width=10,
            height=10,
            spawns=[
                (3, 3, 5003, 0),
                (6, 3, 5003, 0),
                (1, 2, 1, 0),
                (1, 7, 1, 0),
                (2, 4, 1, 0),
                (2, 5, 1, 0),
                (8, 2, 1, 0),
                (8, 7, 1, 0),
                (7, 4, 1, 0),
                (7, 5, 1, 0),
            ],
        )
        parsed = parse_and_validate_lvl_bytes(good_lvl, label="good.lvl")
        self.assertEqual((parsed["width"], parsed["height"]), (10, 10))
        self.assertEqual(parsed["nspawns"], 10)

        # 1. Truncated binary .lvl
        with self.assertRaisesRegex(ValueError, "expected 4-byte EOF footer|EOF"):
            parse_and_validate_lvl_bytes(good_lvl[:-3], label="truncated.lvl")

        # 2. Non-zero footer
        bad_footer = build_synthetic_lvl_bytes(footer=99)
        with self.assertRaisesRegex(ValueError, "non-zero EOF footer"):
            parse_and_validate_lvl_bytes(bad_footer, label="bad_footer.lvl")

        # 3. Asymmetric tile grid (water at (2, 4) but grass at mirror (7, 4))
        asym_tiles = [[2 for _ in range(10)] for _ in range(10)]
        asym_tiles[4][2] = WATER_TILE_ID
        bad_tile_lvl = build_synthetic_lvl_bytes(tiles=asym_tiles)
        with self.assertRaisesRegex(ValueError, "tile asymmetry"):
            parse_and_validate_lvl_bytes(bad_tile_lvl, label="asym_tiles.lvl")

        # 4. Asymmetric spawn placement (cover prop at (3, 4) without mirror at (6, 4))
        bad_spawn_lvl = build_synthetic_lvl_bytes(
            spawns=[(1, 3, 1, 0), (8, 3, 1, 0), (3, 4, 5000, 0)]
        )
        with self.assertRaisesRegex(ValueError, "spawn asymmetry"):
            parse_and_validate_lvl_bytes(bad_spawn_lvl, label="asym_spawn.lvl")

        # 5. Negative arenas.json schema & mirror/overlap violations
        base_manifest = {
            "version": 1,
            "format": "modthemew.arenas.v1",
            "defaultArena": "open_pit",
            "arenas": {
                name: {
                    "id": name,
                    "name": name,
                    "lvlFile": f"{name}.lvl",
                    "width": 10,
                    "height": 10,
                    "symmetric": True,
                    "symmetryAxis": "vertical",
                    "coverObject": "StaticTallA",
                    "description": "Synthetic symmetric fixture",
                    "p1Spawns": [[1, 2], [1, 7], [2, 4], [2, 5]],
                    "p2Spawns": [[8, 2], [8, 7], [7, 4], [7, 5]],
                    "coverTiles": [[3, 3], [6, 3]],
                }
                for name in REQUIRED_ARENA_PRESETS
            },
        }
        validate_arenas_manifest(base_manifest, lvl_blobs=None)

        # Broken P2 mirror X coordinate
        bad_mirror = copy.deepcopy(base_manifest)
        bad_mirror["arenas"]["open_pit"]["p2Spawns"][0] = [7, 2]
        with self.assertRaisesRegex(ValueError, "not vertically symmetric"):
            validate_arenas_manifest(bad_mirror, lvl_blobs=None)

        # Unmirrored cover tile
        bad_cover = copy.deepcopy(base_manifest)
        bad_cover["arenas"]["four_pillars"]["coverTiles"] = [[3, 3]]
        with self.assertRaisesRegex(ValueError, "missing mirrored coverTile"):
            validate_arenas_manifest(bad_cover, lvl_blobs=None)

        # Spawn overlapping cover tile
        bad_overlap = copy.deepcopy(base_manifest)
        bad_overlap["arenas"]["twin_bridges"]["coverTiles"] = [[1, 2], [8, 2]]
        with self.assertRaisesRegex(ValueError, "spawns overlap coverTiles"):
            validate_arenas_manifest(bad_overlap, lvl_blobs=None)

        # Out-of-interior-bounds spawn on outer border x=0
        bad_bounds = copy.deepcopy(base_manifest)
        bad_bounds["arenas"]["open_pit"]["p1Spawns"][0] = [0, 2]
        bad_bounds["arenas"]["open_pit"]["p2Spawns"][0] = [9, 2]
        with self.assertRaisesRegex(ValueError, "outside safe interior"):
            validate_arenas_manifest(bad_bounds, lvl_blobs=None)


if __name__ == "__main__":
    unittest.main()
