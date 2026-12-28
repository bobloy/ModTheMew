#!/usr/bin/env python3
"""
inspect_save.py -- Read and inspect Mewgenics SQLite save files (.sav).

Decompresses LZ4-compressed CatData blobs from the `cats` table and parses the
format v19 binary layout (glaiel::SerializeCatData, cross-checked against
p0lymeric/mewgenics_analysis cat.hexpat) without external dependencies.

Usage:
    python tools/inspect_save.py [path/to/save.sav] [--retired] [--alive] [--json] [--verify]
"""

import argparse
import json
import os
import sqlite3
import struct
import sys

SEX_NAMES = {0: "Male", 1: "Female", 2: "Neutral"}
LIFESTAGE_NAMES = {0: "Young", 1: "Midage", 2: "Old"}
STAT_NAMES = ("STR", "DEX", "CON", "INT", "SPD", "CHA", "LCK")

# StatusFlags bitmasks (from glaiel::SerializeCatData / cat.hexpat)
FLAG_OWNED = 1 << 0
FLAG_RETIRED = 1 << 1
FLAG_STARVING = 1 << 2
FLAG_TRASHED = 1 << 4
FLAG_DEAD = 1 << 5
FLAG_DIED_OLD_AGE = 1 << 10
FLAG_DONATED_BEANIES = 1 << 11
FLAG_DONATED_BUTCH = 1 << 12
FLAG_DONATED_TINK = 1 << 13
FLAG_DONATED_TRACY = 1 << 14
FLAG_DONATED_ORGAN = 1 << 15
FLAG_DONATED_FRANK = 1 << 16
FLAG_DONATED_JACK = 1 << 17
FLAG_DIED_BATTLE = 1 << 18
FLAG_ON_ADVENTURE = 1 << 19
FLAG_DONATED_MASK = (
    FLAG_DONATED_BEANIES | FLAG_DONATED_BUTCH | FLAG_DONATED_TINK
    | FLAG_DONATED_TRACY | FLAG_DONATED_ORGAN | FLAG_DONATED_FRANK
    | FLAG_DONATED_JACK
)


def find_default_save() -> str | None:
    appdata = os.environ.get("APPDATA", "")
    mew_dir = os.path.join(appdata, "Glaiel Games", "Mewgenics")
    if not os.path.isdir(mew_dir):
        return None
    for sub in sorted(os.listdir(mew_dir)):
        saves_dir = os.path.join(mew_dir, sub, "saves")
        if not os.path.isdir(saves_dir):
            continue
        for name in ("steamcampaign01.sav", "campaign01.sav", "test00.sav"):
            cand = os.path.join(saves_dir, name)
            if os.path.isfile(cand):
                return cand
    return None


def lz4_decompress_block(src: bytes, expected_size: int) -> bytes:
    """Decompress a raw LZ4 block (matches Mewgenics cats.data payload after u32 length)."""
    out = bytearray()
    i = 0
    n = len(src)
    while i < n:
        token = src[i]
        i += 1
        lit_len = token >> 4
        if lit_len == 15:
            while i < n:
                b = src[i]
                i += 1
                lit_len += b
                if b != 255:
                    break
        if i + lit_len > n:
            raise ValueError(f"LZ4 literal overflow at offset {i}")
        out.extend(src[i:i + lit_len])
        i += lit_len
        if i >= n:
            break
        if i + 2 > n:
            raise ValueError(f"LZ4 truncated match offset at {i}")
        offset = src[i] | (src[i + 1] << 8)
        i += 2
        if offset == 0 or offset > len(out):
            raise ValueError(f"LZ4 invalid match offset {offset} (out_len={len(out)})")
        match_len = (token & 0x0F) + 4
        if (token & 0x0F) == 15:
            while i < n:
                b = src[i]
                i += 1
                match_len += b
                if b != 255:
                    break
        start = len(out) - offset
        for j in range(match_len):
            out.append(out[start + j])
    if len(out) != expected_size:
        raise ValueError(f"LZ4 size mismatch: expected {expected_size}, got {len(out)}")
    return bytes(out)


class _Reader:
    def __init__(self, buf: bytes):
        self.buf = buf
        self.pos = 0

    def remaining(self) -> int:
        return len(self.buf) - self.pos

    def read(self, fmt: str):
        sz = struct.calcsize(fmt)
        if self.pos + sz > len(self.buf):
            raise ValueError(f"Unexpected EOF reading {fmt} ({sz}B) at {self.pos}/{len(self.buf)}")
        vals = struct.unpack_from(fmt, self.buf, self.pos)
        self.pos += sz
        return vals[0] if len(vals) == 1 else vals

    def read_bytes(self, n: int) -> bytes:
        if self.pos + n > len(self.buf):
            raise ValueError(f"Unexpected EOF reading {n}B at {self.pos}/{len(self.buf)}")
        b = self.buf[self.pos:self.pos + n]
        self.pos += n
        return b

    def read_str(self) -> str:
        length = self.read("<Q")
        if length > 4096:
            raise ValueError(f"Implausible ASCII string length {length} at {self.pos}")
        return self.read_bytes(length).decode("utf-8", errors="replace")

    def read_wstr(self) -> str:
        length = self.read("<Q")
        if length > 4096:
            raise ValueError(f"Implausible UTF-16 string length {length} at {self.pos}")
        return self.read_bytes(length * 2).decode("utf-16-le", errors="replace")


def parse_cat_blob(cat_id: int, blob: bytes) -> dict:
    if len(blob) < 8:
        raise ValueError(f"Cat {cat_id}: blob too small ({len(blob)}B)")
    uncomp_size = struct.unpack_from("<I", blob, 0)[0]
    raw = lz4_decompress_block(blob[4:], uncomp_size)
    r = _Reader(raw)

    version = r.read("<I")
    entropy = r.read("<Q")
    name = r.read_wstr()
    nameplate = r.read_str()
    sex = r.read("<I")
    sex_dup = r.read("<I")
    flags = r.read("<Q")
    unknown_2 = r.read_str()
    unknown_3 = r.read("<I")
    libido, sexuality, lover_id, lover_aff, aggression, hater_id, hater_aff, fertility = r.read("<ddQdQddd")

    # BodyParts: 3*s32 + 14*(5*s32) + 2*s32 + String voice + double pitch
    r.read_bytes(3 * 4 + 14 * 20 + 2 * 4)
    voice = r.read_str()
    pitch = r.read("<d")

    stats_base = list(r.read("<7i"))
    stats_level = list(r.read("<7i"))
    stats_injury = list(r.read("<7i"))
    stats_total = [stats_base[i] + stats_level[i] + stats_injury[i] for i in range(7)]
    last_injury_stat = r.read_str()

    # CampaignStats
    campaign_hp = r.read("<i")
    campaign_dead = bool(r.read("<B"))
    _campaign_unk0 = r.read("<B")
    _campaign_unk1 = r.read("<i")
    mod_count = r.read("<I")
    event_mods = []
    for _ in range(mod_count):
        expr = r.read_str()
        rem = r.read("<I")
        event_mods.append({"expression": expr, "battles_remaining": rem})

    actives_basic = [r.read_str() for _ in range(2)]
    actives_accessible = [r.read_str() for _ in range(4)]
    actives_inherited = [r.read_str() for _ in range(4)]

    passives = []
    for _ in range(2):
        pname = r.read_str()
        plevel = r.read("<i")
        if pname and pname != "None":
            passives.append({"name": pname, "level": plevel})

    mutations = []
    for _ in range(2):
        mname = r.read_str()
        mlevel = r.read("<i")
        if mname and mname != "None":
            mutations.append({"name": mname, "level": mlevel})

    equip_slots = ("head", "face", "neck", "weapon", "trinket")
    equipment = {}
    for slot in equip_slots:
        eq_ver = r.read("<I")
        has_eq = bool(r.read("<B"))
        if has_eq:
            eq_name = r.read_str()
            eq_aux = r.read_str()
            uses_left, _u2, _u3, _u4, _u5, times_adv = r.read("<iiiiBB")
            equipment[slot] = {
                "name": eq_name,
                "aux": eq_aux,
                "uses_left": uses_left,
                "times_taken": times_adv,
                "version": eq_ver,
            }

    collar = r.read_str()
    level = r.read("<i")
    coi = r.read("<d")
    birthday = r.read("<q")
    deathday_house = r.read("<q")

    boss_count = r.read("<Q")
    house_boss_kills = list(r.read_bytes(boss_count))
    lifestage = r.read("<I")
    cleared_zones = r.read("<Q")
    completed_act, completed_chapter, completed_difficulty = r.read("<BBB")
    injuries = list(r.read("<16i"))

    return {
        "id": cat_id,
        "version": version,
        "name": name,
        "nameplate": nameplate,
        "sex": SEX_NAMES.get(sex, str(sex)),
        "flags": flags,
        "is_owned": bool(flags & FLAG_OWNED),
        "is_retired": bool(flags & FLAG_RETIRED),
        "is_dead": bool(flags & FLAG_DEAD) or campaign_dead,
        "is_trashed": bool(flags & FLAG_TRASHED),
        "is_donated": bool(flags & FLAG_DONATED_MASK),
        "on_adventure": bool(flags & FLAG_ON_ADVENTURE),
        "collar": collar,
        "level": level,
        "lifestage": LIFESTAGE_NAMES.get(lifestage, str(lifestage)),
        "birthday": birthday,
        "deathday_house": deathday_house,
        "coi": round(coi, 4),
        "voice": voice,
        "pitch": round(pitch, 3),
        "stats_base": dict(zip(STAT_NAMES, stats_base)),
        "stats_level": dict(zip(STAT_NAMES, stats_level)),
        "stats_injury": dict(zip(STAT_NAMES, stats_injury)),
        "stats_total": dict(zip(STAT_NAMES, stats_total)),
        "campaign_hp": campaign_hp,
        "actives_basic": [a for a in actives_basic if a and a != "None"],
        "spells": [a for a in actives_accessible if a and a != "None"],
        "inherited_spells": [a for a in actives_inherited if a and a != "None"],
        "passives": passives,
        "mutations": mutations,
        "equipment": equipment,
        "completed": {"act": completed_act, "chapter": completed_chapter, "difficulty": completed_difficulty},
        "house_boss_kills": len(house_boss_kills),
        "compressed_bytes": len(blob),
        "uncompressed_bytes": uncomp_size,
        "trailing_bytes": r.remaining(),
    }


def load_save(save_path: str) -> tuple[dict, list[dict]]:
    con = sqlite3.connect(f"file:{save_path}?mode=ro", uri=True)
    try:
        props = {}
        for k, v in con.execute("SELECT key, data FROM properties"):
            if isinstance(v, bytes):
                props[k] = f"<{len(v)}B blob>"
            else:
                props[k] = v
        cats = []
        for k, blob in con.execute("SELECT key, data FROM cats ORDER BY CAST(key AS INTEGER)"):
            cats.append(parse_cat_blob(int(k), blob))
        return props, cats
    finally:
        con.close()


def main():
    ap = argparse.ArgumentParser(description="Inspect Mewgenics SQLite save files (LZ4 CatData v19)")
    ap.add_argument("save", nargs="?", help="Path to .sav file (auto-detects Steam save if omitted)")
    ap.add_argument("--retired", action="store_true", help="Show only retired, alive, non-donated cats (VS eligible)")
    ap.add_argument("--alive", action="store_true", help="Show only living cats")
    ap.add_argument("--json", action="store_true", dest="as_json", help="Emit JSON output")
    ap.add_argument("--verify", action="store_true", help="Fail non-zero if any cat blob has trailing unparsed bytes")
    args = ap.parse_args()

    save_path = args.save or find_default_save()
    if not save_path or not os.path.isfile(save_path):
        print(f"ERROR: Save file not found: {args.save or 'default APPDATA Mewgenics saves'}", file=sys.stderr)
        return 2

    props, cats = load_save(save_path)
    total_cats = len(cats)
    trailing_nonzero = [c for c in cats if c["trailing_bytes"] != 0]

    filtered = cats
    if args.retired:
        filtered = [c for c in filtered if c["is_retired"] and not c["is_dead"] and not c["is_donated"] and not c["is_trashed"]]
    elif args.alive:
        filtered = [c for c in filtered if not c["is_dead"] and not c["is_trashed"]]

    if args.as_json:
        print(json.dumps({
            "save": save_path,
            "total_cats": total_cats,
            "shown": len(filtered),
            "trailing_nonzero": len(trailing_nonzero),
            "properties": {k: props[k] for k in sorted(props) if k in ("current_day", "house_food", "house_gold", "house_storage_upgrades")},
            "cats": filtered,
        }, indent=2))
    else:
        print(f"Save: {save_path}")
        day = props.get("current_day", "?")
        gold = props.get("house_gold", "?")
        food = props.get("house_food", "?")
        print(f"Day={day}  Gold={gold}  Food={food}  Cats={total_cats} (shown={len(filtered)}, trailing_nonzero={len(trailing_nonzero)})\n")
        for c in filtered:
            tags = []
            if c["is_retired"]: tags.append("RETIRED")
            if c["on_adventure"]: tags.append("ADV")
            if c["is_dead"]: tags.append("DEAD")
            if c["is_donated"]: tags.append("DONATED")
            if c["is_trashed"]: tags.append("TRASHED")
            if not tags: tags.append("HOME")
            st = "/".join(str(c["stats_total"][s]) for s in STAT_NAMES)
            eq = ",".join(v["name"] for v in c["equipment"].values())
            print(f"  #{c['id']:3} {c['name']:14} Lv{c['level']:2} {c['collar'] or 'Collarless':12} [{','.join(tags):15}] {c['lifestage']:6} stats={st}" + (f" eq=[{eq}]" if eq else ""))

    if args.verify and trailing_nonzero:
        print(f"ERROR: {len(trailing_nonzero)} cat(s) had trailing unparsed bytes", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
