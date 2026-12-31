"""Lean core framework polish offline tests: retained framework Lua mods and synthetic binary `.lvl` format parser."""

from __future__ import annotations

import json
import os
import re
import struct
import unittest

from tests.validators import REPO_ROOT, validate_lua_mod_manifest, validate_lua_syntax_balance

PLAYER_SPAWN_ID = 1
WATER_TILE_ID = 1
RETAINED_FRAMEWORK_MODS = (
    "combat_logger",
    "custom_class_chronomancer",
    "difficulty_rework_demo",
)


# ── Binary `.lvl` (`glaiel::LevelResource`) Format Validator ──────────────────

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


class TestCoreFrameworkPolishAndLevelFormat(unittest.TestCase):
    def test_retained_framework_lua_mods_lf_syntax_and_contracts(self) -> None:
        lua_mods_root = os.path.join(REPO_ROOT, "mod", "lua_mods")
        self.assertTrue(os.path.isdir(lua_mods_root), f"Missing {lua_mods_root}")

        for mod_id in RETAINED_FRAMEWORK_MODS:
            mod_dir = os.path.join(lua_mods_root, mod_id)
            manifest_path = os.path.join(mod_dir, "mod.json")
            init_path = os.path.join(mod_dir, "init.lua")
            self.assertTrue(os.path.isfile(manifest_path), f"Missing {manifest_path}")
            self.assertTrue(os.path.isfile(init_path), f"Missing {init_path}")

            with open(manifest_path, "r", encoding="utf-8") as f:
                manifest = json.load(f)
            validate_lua_mod_manifest(manifest, mod_dir, expected_id=mod_id)

            with open(init_path, "rb") as fb:
                raw = fb.read()
            self.assertNotIn(b"\r\n", raw, f"{mod_id}/init.lua must preserve pure LF line endings")
            src = raw.decode("utf-8")
            validate_lua_syntax_balance(src, label=f"mod/lua_mods/{mod_id}/init.lua")

        # Verify combat_logger listens to core EventBus hooks cleanly
        with open(os.path.join(lua_mods_root, "combat_logger", "init.lua"), "r", encoding="utf-8") as f:
            logger_src = f.read()
        for hook_name in ("combat.nextTurn", "combat.beginTurn", "combat.endTurn"):
            self.assertIn(f'"{hook_name}"', logger_src)

        # Verify difficulty_rework_demo and custom_class_chronomancer expose opt-in APIs
        with open(os.path.join(lua_mods_root, "custom_class_chronomancer", "init.lua"), "r", encoding="utf-8") as f:
            chrono_src = f.read()
        self.assertIn('mew.api.register("chronomancer_class", api)', chrono_src)
        self.assertRegex(chrono_src, r"function\s+api\.activate\s*\(")

        with open(os.path.join(lua_mods_root, "difficulty_rework_demo", "init.lua"), "r", encoding="utf-8") as f:
            diff_src = f.read()
        self.assertIn('mew.api.register("difficulty_rework", api)', diff_src)
        self.assertRegex(diff_src, r"function\s+api\.enable\s*\(")

    def test_synthetic_lvl_resource_format_positive_and_negative_cases(self) -> None:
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

        # 3. Asymmetric tile grid
        asym_tiles = [[2 for _ in range(10)] for _ in range(10)]
        asym_tiles[4][2] = WATER_TILE_ID
        bad_tile_lvl = build_synthetic_lvl_bytes(tiles=asym_tiles)
        with self.assertRaisesRegex(ValueError, "tile asymmetry"):
            parse_and_validate_lvl_bytes(bad_tile_lvl, label="asym_tiles.lvl")

        # 4. Asymmetric spawn placement
        bad_spawn_lvl = build_synthetic_lvl_bytes(
            spawns=[(1, 3, 1, 0), (8, 3, 1, 0), (3, 4, 5000, 0)]
        )
        with self.assertRaisesRegex(ValueError, "spawn asymmetry"):
            parse_and_validate_lvl_bytes(bad_spawn_lvl, label="asym_spawn.lvl")


if __name__ == "__main__":
    unittest.main()
