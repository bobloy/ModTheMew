"""Tests for `tools/inspect_save.py` LZ4 block decompression & CatData v19 binary parser."""

from __future__ import annotations

import os
import sqlite3
import struct
import tempfile
import unittest

from tests.validators import (
    build_synthetic_v19_cat_blob,
    build_synthetic_v19_cat_raw,
    lz4_compress_literal_block,
    lz4_compress_with_match,
)

import inspect_save  # loaded via TOOLS_DIR in tests.validators


class TestInspectSaveLz4Parser(unittest.TestCase):
    def test_lz4_decompress_literal_and_extended_match_blocks(self) -> None:
        # Short literal block (< 15 bytes)
        short = b"MeowGenics!"
        comp_short = lz4_compress_literal_block(short)
        self.assertEqual(inspect_save.lz4_decompress_block(comp_short, len(short)), short)

        # Long literal block (> 300 bytes, exercising 0xFF length extension loop)
        long_lit = bytes(i % 251 for i in range(620))
        comp_long = lz4_compress_literal_block(long_lit)
        self.assertEqual(inspect_save.lz4_decompress_block(comp_long, len(long_lit)), long_lit)

        # Overlapping RLE match + extended match length (>= 19 bytes) + trailing literals
        prefix = b"ABCD" * 5  # 20 bytes (>= 15 literal extension)
        # Repeat offset=4 for 40 bytes -> 10 more "ABCD", plus tail "TAIL!"
        tail = b"TAIL!"
        expected = prefix + (b"ABCD" * 10) + tail
        comp_match = lz4_compress_with_match(prefix, match_offset=4, match_len=40, tail_literals=tail)
        self.assertEqual(inspect_save.lz4_decompress_block(comp_match, len(expected)), expected)

    def test_synthetic_v19_cat_blob_roundtrip_and_status_flags(self) -> None:
        blob = build_synthetic_v19_cat_blob(
            name="Captain Mlem",
            collar="Mage",
            level=9,
            flags=inspect_save.FLAG_OWNED | inspect_save.FLAG_RETIRED,
            weapon="ArcaneWand",
        )
        cat = inspect_save.parse_cat_blob(42, blob)
        self.assertEqual(cat["id"], 42)
        self.assertEqual(cat["version"], 19)
        self.assertEqual(cat["name"], "Captain Mlem")
        self.assertEqual(cat["collar"], "Mage")
        self.assertEqual(cat["level"], 9)
        self.assertEqual(cat["trailing_bytes"], 0)
        self.assertTrue(cat["is_owned"])
        self.assertTrue(cat["is_retired"])
        self.assertFalse(cat["is_dead"])
        self.assertFalse(cat["is_donated"])
        self.assertFalse(cat["is_trashed"])
        self.assertEqual(cat["stats_total"]["STR"], 9)
        self.assertEqual(cat["stats_total"]["CON"], 8)
        self.assertEqual(cat["equipment"]["weapon"]["name"], "ArcaneWand")
        self.assertEqual(cat["spells"], ["PowerPaw", "Leap"])
        self.assertEqual(cat["passives"], [{"name": "ThickFur", "level": 2}])
        self.assertEqual(cat["mutations"], [{"name": "SharpClaws", "level": 1}])

        # Donated & dead flags must disqualify VS eligibility
        donated_blob = build_synthetic_v19_cat_blob(
            name="Donated Kitty",
            flags=inspect_save.FLAG_OWNED | inspect_save.FLAG_RETIRED | inspect_save.FLAG_DONATED_BUTCH,
        )
        donated = inspect_save.parse_cat_blob(43, donated_blob)
        self.assertTrue(donated["is_donated"])
        self.assertEqual(donated["trailing_bytes"], 0)

        dead_blob = build_synthetic_v19_cat_blob(
            name="Fallen Hero",
            flags=inspect_save.FLAG_OWNED | inspect_save.FLAG_RETIRED,
            campaign_dead=True,
        )
        dead = inspect_save.parse_cat_blob(44, dead_blob)
        self.assertTrue(dead["is_dead"])

    def test_corrupt_and_truncated_lz4_and_v19_frames_rejected(self) -> None:
        # 1. Blob < 8 bytes
        with self.assertRaisesRegex(ValueError, "blob too small"):
            inspect_save.parse_cat_blob(1, b"\x10\x00\x00\x00\x00")

        # 2. Literal overflow (token claims 10 literal bytes, only 3 supplied)
        with self.assertRaisesRegex(ValueError, "LZ4 literal overflow"):
            inspect_save.lz4_decompress_block(bytes([10 << 4]) + b"abc", expected_size=10)

        # 3. Truncated match offset (only 1 byte after literals instead of 2-byte LE offset)
        with self.assertRaisesRegex(ValueError, "LZ4 truncated match offset"):
            inspect_save.lz4_decompress_block(bytes([4 << 4]) + b"ABCD\x01", expected_size=8)

        # 4. Invalid match offset == 0
        with self.assertRaisesRegex(ValueError, "LZ4 invalid match offset"):
            inspect_save.lz4_decompress_block(bytes([4 << 4]) + b"ABCD\x00\x00", expected_size=8)

        # 5. Out-of-bounds match offset (> output length so far)
        with self.assertRaisesRegex(ValueError, "LZ4 invalid match offset"):
            inspect_save.lz4_decompress_block(bytes([4 << 4]) + b"ABCD\x10\x00", expected_size=8)

        # 6. Uncompressed size mismatch
        valid_comp = lz4_compress_literal_block(b"ABCDEFGH")
        with self.assertRaisesRegex(ValueError, "LZ4 size mismatch"):
            inspect_save.lz4_decompress_block(valid_comp, expected_size=99)

        # 7. Truncated v19 CatData payload mid-struct
        raw = build_synthetic_v19_cat_raw()
        half = raw[:90]
        trunc_blob = struct.pack("<I", len(half)) + lz4_compress_literal_block(half)
        with self.assertRaisesRegex(ValueError, "Unexpected EOF"):
            inspect_save.parse_cat_blob(99, trunc_blob)

        # 8. Implausible UTF-16 string length (> 4096 chars)
        corrupt_wstr = struct.pack("<IQQ", 19, 1, 99999) + b"\x00" * 32
        corrupt_blob = struct.pack("<I", len(corrupt_wstr)) + lz4_compress_literal_block(corrupt_wstr)
        with self.assertRaisesRegex(ValueError, "Implausible UTF-16 string length"):
            inspect_save.parse_cat_blob(100, corrupt_blob)

    def test_load_save_sqlite_roundtrip_and_live_save_if_present(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            sav_path = os.path.join(tmp, "synthetic.sav")
            con = sqlite3.connect(sav_path)
            try:
                con.execute("CREATE TABLE properties (key TEXT PRIMARY KEY, data BLOB)")
                con.execute("CREATE TABLE cats (key INTEGER PRIMARY KEY, data BLOB)")
                con.execute("INSERT INTO properties (key, data) VALUES (?, ?)", ("current_day", 15))
                con.execute("INSERT INTO properties (key, data) VALUES (?, ?)", ("house_gold", 240))
                con.execute(
                    "INSERT INTO cats (key, data) VALUES (?, ?)",
                    (1, build_synthetic_v19_cat_blob(name="Alpha", collar="Fighter", level=6)),
                )
                con.execute(
                    "INSERT INTO cats (key, data) VALUES (?, ?)",
                    (2, build_synthetic_v19_cat_blob(name="Omega", collar="Hunter", level=8)),
                )
                con.commit()
            finally:
                con.close()

            props, cats = inspect_save.load_save(sav_path)
            self.assertEqual(props["current_day"], 15)
            self.assertEqual(len(cats), 2)
            self.assertEqual([c["name"] for c in cats], ["Alpha", "Omega"])
            self.assertTrue(all(c["trailing_bytes"] == 0 for c in cats))

        # Also verify against the real local Steam save when present on this machine
        live_save = inspect_save.find_default_save()
        if live_save and os.path.isfile(live_save):
            _, live_cats = inspect_save.load_save(live_save)
            self.assertGreater(len(live_cats), 0)
            trailing = [c for c in live_cats if c["trailing_bytes"] != 0]
            self.assertEqual(
                len(trailing),
                0,
                f"Live save {live_save} had cats with non-zero trailing bytes: {trailing[:2]}",
            )
            retired = [
                c for c in live_cats
                if c["is_retired"] and not c["is_dead"] and not c["is_donated"] and not c["is_trashed"]
            ]
            for c in retired:
                self.assertGreaterEqual(c["level"], 1)
                self.assertIsInstance(c["name"], str)


if __name__ == "__main__":
    unittest.main()
