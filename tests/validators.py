"""
Reusable offline validators and synthetic fixture builders for ModTheMew tests.

Covers:
  1. Packaged Lua mod manifests (`mod.json`) + Kahn topological dependency sort
  2. Mewtator v1.1+ `description.json` & Mewgenics v1.2 `modinfo.gon`
  3. Raw LZ4 literal/match compression & format-v19 `CatData` save blobs
  4. `hook_database.json` schema & unique-RVA integrity
  5. Pure CRLF (`\\r\\n`) batch-script line-ending verification
  6. C/C# comment-and-string-aware static guard against hardcoded RVAs in `src/`
  7. LuaLS / EmmyLua `---@meta` annotation & Lua block-syntax verification
"""

from __future__ import annotations

import os
import re
import struct
import sys

REPO_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
TOOLS_DIR = os.path.join(REPO_ROOT, "tools")
if TOOLS_DIR not in sys.path:
    sys.path.insert(0, TOOLS_DIR)

import gon_parser  # noqa: E402

SEMVER_RE = re.compile(r"^\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?(?:\+[0-9A-Za-z.-]+)?$")
GAME_VER_RE = re.compile(r"^\d+\.\d+(?:\.\d+)?$")
MOD_ID_RE = re.compile(r"^[a-z0-9][a-z0-9_-]*$")
HEX_RVA_RE = re.compile(r"^0x[0-9A-Fa-f]+$")
SHA256_RE = re.compile(r"^[0-9A-Fa-f]{64}$")
DATE_RE = re.compile(r"^\d{4}-\d{2}-\d{2}$")

# Retired March-2026 SDK RVAs that must never reappear in executable C#/C code
RETIRED_MARCH_2026_RVAS = frozenset({
    0x10DCD0,
    0x8DE9F0,
    0x8DD4C0,
    0x3D0BE0,
    0x962360,
    0x1F2C00,
    0x0D6310,
    0x8DBC20,
    0xA0B2B0,
})


# ── 1. Lua Mod Manifests & Kahn Dependency Graph ─────────────────────────────

def validate_lua_mod_manifest(
    manifest: dict,
    mod_dir: str,
    expected_id: str | None = None,
) -> dict:
    """Validate a packaged Lua mod's `mod.json` dictionary and entry script path."""
    if not isinstance(manifest, dict):
        raise ValueError("Manifest root must be a JSON object")

    for req in ("id", "title", "version", "author", "description", "entry"):
        val = manifest.get(req)
        if not isinstance(val, str) or not val.strip():
            raise ValueError(f"Manifest missing non-empty string field '{req}'")

    mod_id = manifest["id"]
    if not MOD_ID_RE.match(mod_id):
        raise ValueError(f"Invalid mod id '{mod_id}' (expected lowercase alphanumeric/underscore/hyphen)")
    if expected_id is not None and mod_id != expected_id:
        raise ValueError(f"Manifest id '{mod_id}' does not match folder name '{expected_id}'")

    if not SEMVER_RE.match(manifest["version"]):
        raise ValueError(f"Mod '{mod_id}' has invalid SemVer version '{manifest['version']}'")

    entry_rel = manifest["entry"]
    if ".." in entry_rel.replace("\\", "/").split("/"):
        raise ValueError(f"Mod '{mod_id}' entry escapes mod folder: '{entry_rel}'")
    entry_full = os.path.abspath(os.path.join(mod_dir, entry_rel))
    mod_root = os.path.abspath(mod_dir)
    if not entry_full.startswith(mod_root + os.sep) or not os.path.isfile(entry_full):
        raise ValueError(f"Mod '{mod_id}' entry file does not exist: '{entry_rel}'")

    for list_field in ("dependencies", "loadAfter", "requirements"):
        if list_field in manifest:
            raw = manifest[list_field]
            if not isinstance(raw, list) or any(not isinstance(x, str) or not x.strip() for x in raw):
                raise ValueError(f"Mod '{mod_id}' field '{list_field}' must be a list of non-empty strings")

    if "enabled" in manifest and not isinstance(manifest["enabled"], bool):
        raise ValueError(f"Mod '{mod_id}' field 'enabled' must be a boolean")

    return manifest


def kahn_topological_sort_mods(manifests: list[dict]) -> list[str]:
    """
    Validate cross-mod dependencies and return a deterministic topological load order
    using Kahn's algorithm (matching `ModRegistry.ResolveOrder`).
    """
    by_id: dict[str, dict] = {}
    for m in manifests:
        mid = m["id"]
        key = mid.lower()
        if key in by_id:
            raise ValueError(f"Duplicate mod id '{mid}'")
        by_id[key] = m

    enabled_ids: set[str] = set()
    for key, m in by_id.items():
        if m.get("enabled", True):
            enabled_ids.add(key)

    # Hard dependency validation (missing or disabled targets fail immediately)
    for key in sorted(enabled_ids):
        m = by_id[key]
        deps = list(m.get("dependencies", [])) + [
            r for r in m.get("requirements", []) if r not in m.get("dependencies", [])
        ]
        for dep in deps:
            dkey = dep.lower()
            if dkey not in by_id:
                raise ValueError(f"Mod '{m['id']}' declares missing dependency '{dep}'")
            if dkey not in enabled_ids:
                raise ValueError(f"Mod '{m['id']}' depends on disabled mod '{dep}'")

    in_deg: dict[str, int] = {k: 0 for k in enabled_ids}
    dependents: dict[str, list[str]] = {k: [] for k in enabled_ids}

    for key in sorted(enabled_ids):
        m = by_id[key]
        edges: set[str] = set()
        for d in m.get("dependencies", []):
            edges.add(d.lower())
        for r in m.get("requirements", []):
            edges.add(r.lower())
        for after in m.get("loadAfter", []):
            akey = after.lower()
            if akey in enabled_ids:
                edges.add(akey)

        if key in edges:
            raise ValueError(f"Mod '{m['id']}' has a self-dependency cycle")

        for pred in sorted(edges):
            dependents[pred].append(key)
            in_deg[key] += 1

    ready = [m["id"].lower() for m in manifests if m["id"].lower() in enabled_ids and in_deg[m["id"].lower()] == 0]
    ordered: list[str] = []
    while ready:
        cur = ready.pop(0)
        ordered.append(by_id[cur]["id"])
        for dep_key in dependents[cur]:
            in_deg[dep_key] -= 1
            if in_deg[dep_key] == 0:
                ready.append(dep_key)

    if len(ordered) != len(enabled_ids):
        stuck = sorted(by_id[k]["id"] for k, deg in in_deg.items() if deg > 0)
        raise ValueError(f"Circular dependency detected among mods: {stuck}")

    return ordered


# ── 2. Mewtator `description.json` & Mewgenics v1.2 `modinfo.gon` ────────────

def validate_mewtator_description(desc: dict) -> dict:
    if not isinstance(desc, dict):
        raise ValueError("description.json root must be a JSON object")
    for key in ("title", "author", "version", "description"):
        val = desc.get(key)
        if not isinstance(val, str) or not val.strip():
            raise ValueError(f"description.json missing non-empty string '{key}'")
    if not SEMVER_RE.match(desc["version"]):
        raise ValueError(f"description.json invalid SemVer '{desc['version']}'")
    if "requirements" not in desc or not isinstance(desc["requirements"], list):
        raise ValueError("description.json must include a 'requirements' list")
    if any(not isinstance(r, str) for r in desc["requirements"]):
        raise ValueError("description.json 'requirements' entries must be strings")
    return desc


def _check_gon_lexical_balance(text: str) -> None:
    """Reject unclosed quotes, unclosed block comments, or unbalanced braces/brackets in GON."""
    i = 0
    n = len(text)
    stack: list[str] = []
    pairs = {"{": "}", "[": "]"}

    while i < n:
        c = text[i]
        if c == "/" and i + 1 < n and text[i + 1] == "/":
            i += 2
            while i < n and text[i] != "\n":
                i += 1
        elif c == "/" and i + 1 < n and text[i + 1] == "*":
            end = text.find("*/", i + 2)
            if end == -1:
                raise ValueError("Unclosed block comment '/*' in GON")
            i = end + 2
        elif c == "#":
            while i < n and text[i] != "\n":
                i += 1
        elif c == '"':
            i += 1
            closed = False
            while i < n:
                ch = text[i]
                if ch == "\\" and i + 1 < n:
                    i += 2
                    continue
                if ch == '"':
                    closed = True
                    i += 1
                    break
                i += 1
            if not closed:
                raise ValueError("Unclosed quoted string in GON")
        elif c in pairs:
            stack.append(pairs[c])
            i += 1
        elif c in ("}", "]"):
            if not stack or stack[-1] != c:
                raise ValueError(f"Unbalanced closing '{c}' in GON")
            stack.pop()
            i += 1
        else:
            i += 1

    if stack:
        raise ValueError(f"Unclosed delimiter(s) in GON, expecting {stack}")


def validate_modinfo_gon(text: str) -> dict:
    """Validate a Mewgenics v1.2 `modinfo.gon` manifest string."""
    if not isinstance(text, str) or not text.strip():
        raise ValueError("modinfo.gon is empty")

    _check_gon_lexical_balance(text)
    parsed = gon_parser.parse_gon(text)
    if not isinstance(parsed, dict) or not parsed:
        raise ValueError("modinfo.gon parsed to an empty object")

    # Support either top-level GON keys or a single root wrapper object if used
    root = parsed
    if len(parsed) == 1 and isinstance(next(iter(parsed.values())), dict) and "requires_version" not in parsed:
        inner = next(iter(parsed.values()))
        if "requires_version" in inner or "name" in inner:
            root = inner

    name_val = root.get("name") or root.get("title")
    if not isinstance(name_val, str) or not name_val.strip():
        raise ValueError("modinfo.gon missing non-empty 'name' field")

    author_val = root.get("author")
    if not isinstance(author_val, str) or not author_val.strip():
        raise ValueError("modinfo.gon missing non-empty 'author' field")

    ver_val = root.get("version")
    if not isinstance(ver_val, str) or not (SEMVER_RE.match(ver_val) or GAME_VER_RE.match(ver_val)):
        raise ValueError(f"modinfo.gon invalid 'version': {ver_val!r}")

    req_ver = root.get("requires_version")
    if isinstance(req_ver, str):
        if not GAME_VER_RE.match(req_ver):
            raise ValueError(f"modinfo.gon missing or invalid 'requires_version': {req_ver!r}")
    elif isinstance(req_ver, list):
        if not req_ver or any(not isinstance(v, str) or not GAME_VER_RE.match(v) for v in req_ver):
            raise ValueError(f"modinfo.gon missing or invalid 'requires_version': {req_ver!r}")
        if "1.2" not in req_ver:
            raise ValueError(f"modinfo.gon 'requires_version' array must include '1.2': {req_ver!r}")
    else:
        raise ValueError(f"modinfo.gon missing or invalid 'requires_version': {req_ver!r}")

    for dll_key in ("dll", "loaddll", "dlls"):
        if dll_key in root:
            dval = root[dll_key]
            items = [dval] if isinstance(dval, str) else dval if isinstance(dval, list) else None
            if not items or any(not isinstance(x, str) or not x.strip() or ".." in x for x in items):
                raise ValueError(f"modinfo.gon invalid '{dll_key}' entry: {dval!r}")

    return root


# ── 3. Synthetic LZ4 & v19 CatData Blob Builders ─────────────────────────────

def _encode_lz4_len_ext(extra: int) -> bytes:
    out = bytearray()
    while extra >= 255:
        out.append(255)
        extra -= 255
    out.append(extra)
    return bytes(out)


def lz4_compress_literal_block(raw: bytes) -> bytes:
    """Encode `raw` as a valid single-sequence literal-only LZ4 block."""
    n = len(raw)
    if n < 15:
        return bytes([n << 4]) + raw
    return bytes([0xF0]) + _encode_lz4_len_ext(n - 15) + raw


def lz4_compress_with_match(prefix: bytes, match_offset: int, match_len: int, tail_literals: bytes) -> bytes:
    """Encode a 2-sequence LZ4 block (literal + back-reference match + final literals)."""
    if match_len < 4:
        raise ValueError("LZ4 match_len must be >= 4")
    out = bytearray()
    lit_tok = min(15, len(prefix))
    ml_tok = min(15, match_len - 4)
    out.append((lit_tok << 4) | ml_tok)
    if len(prefix) >= 15:
        out.extend(_encode_lz4_len_ext(len(prefix) - 15))
    out.extend(prefix)
    out.extend(struct.pack("<H", match_offset))
    if match_len - 4 >= 15:
        out.extend(_encode_lz4_len_ext(match_len - 4 - 15))
    out.extend(lz4_compress_literal_block(tail_literals))
    return bytes(out)


def build_synthetic_v19_cat_raw(
    name: str = "Sir Whiskers",
    collar: str = "Fighter",
    level: int = 7,
    flags: int = 0x03,  # FLAG_OWNED | FLAG_RETIRED
    sex: int = 0,
    lifestage: int = 2,
    stats_base: tuple[int, ...] = (6, 5, 7, 3, 5, 4, 4),
    stats_level: tuple[int, ...] = (3, 1, 2, 0, 1, 0, 1),
    stats_injury: tuple[int, ...] = (0, 0, -1, 0, 0, 0, 0),
    campaign_dead: bool = False,
    spells: tuple[str, str, str, str] = ("PowerPaw", "Leap", "None", "None"),
    passives: tuple[tuple[str, int], tuple[str, int]] = (("ThickFur", 2), ("None", 0)),
    mutations: tuple[tuple[str, int], tuple[str, int]] = (("SharpClaws", 1), ("None", 0)),
    weapon: str | None = "IronClaw",
) -> bytes:
    """Build an uncompressed format-v19 `CatData` byte payload with 0 trailing bytes."""
    parts: list[bytes] = []

    def p_str(s: str) -> None:
        b = s.encode("utf-8")
        parts.append(struct.pack("<Q", len(b)) + b)

    def p_wstr(s: str) -> None:
        b = s.encode("utf-16-le")
        parts.append(struct.pack("<Q", len(s)) + b)

    parts.append(struct.pack("<IQ", 19, 0xCAFEBABE12345678))
    p_wstr(name)
    p_str("default_plate")
    parts.append(struct.pack("<IIQ", sex, sex, flags))
    p_str("")
    parts.append(struct.pack("<I", 0))
    parts.append(struct.pack("<ddQdQddd", 0.5, 0.5, 0, 0.0, 0, 0.3, 0.0, 0.8))

    # BodyParts (300 bytes) + voice + pitch
    parts.append(b"\x00" * (3 * 4 + 14 * 20 + 2 * 4))
    p_str("cat_voice_02")
    parts.append(struct.pack("<d", 1.025))

    parts.append(struct.pack("<7i", *stats_base))
    parts.append(struct.pack("<7i", *stats_level))
    parts.append(struct.pack("<7i", *stats_injury))
    p_str("")

    # CampaignStats (with 1 event modifier)
    parts.append(struct.pack("<iBBiI", 28, 1 if campaign_dead else 0, 0, 0, 1))
    p_str("+1 STR")
    parts.append(struct.pack("<I", 2))

    # Abilities: 2 basic, 4 accessible, 4 inherited
    for bname in ("BasicMelee", "None"):
        p_str(bname)
    for sname in spells:
        p_str(sname)
    for iname in ("InheritedBite", "None", "None", "None"):
        p_str(iname)

    for pname, plevel in passives:
        p_str(pname)
        parts.append(struct.pack("<i", plevel))

    for mname, mlevel in mutations:
        p_str(mname)
        parts.append(struct.pack("<i", mlevel))

    # 5 equipment slots: head, face, neck, weapon, trinket
    for slot in ("head", "face", "neck", "weapon", "trinket"):
        if slot == "weapon" and weapon:
            parts.append(struct.pack("<IB", 1, 1))
            p_str(weapon)
            p_str("")
            parts.append(struct.pack("<iiiiBB", 3, 0, 0, 0, 0, 2))
        else:
            parts.append(struct.pack("<IB", 1, 0))

    p_str(collar)
    parts.append(struct.pack("<idqq", level, 0.0625, 12, -1))
    parts.append(struct.pack("<Q", 2) + b"\x01\x01")
    parts.append(struct.pack("<IQBBB", lifestage, 7, 2, 3, 1))
    parts.append(struct.pack("<16i", *([0] * 16)))

    return b"".join(parts)


def build_synthetic_v19_cat_blob(**kwargs) -> bytes:
    """Build a complete `<u32 uncomp_size> + <LZ4 block>` cat save blob."""
    raw = build_synthetic_v19_cat_raw(**kwargs)
    # Use a back-reference match over the zeroed BodyParts run to exercise match decompression too
    zero_run = b"\x00" * 64
    idx = raw.find(zero_run)
    if idx != -1 and idx >= 4:
        prefix = raw[: idx + 4]
        match_len = 60
        tail = raw[idx + 4 + match_len :]
        comp = lz4_compress_with_match(prefix, match_offset=4, match_len=match_len, tail_literals=tail)
    else:
        comp = lz4_compress_literal_block(raw)
    return struct.pack("<I", len(raw)) + comp


# ── 4. `hook_database.json` Schema Validator ─────────────────────────────────

def validate_hook_database(db: dict, min_targets: int = 29) -> dict:
    if not isinstance(db, dict):
        raise ValueError("hook_database.json root must be an object")

    if not isinstance(db.get("verified_date"), str) or not DATE_RE.match(db["verified_date"]):
        raise ValueError(f"Invalid verified_date: {db.get('verified_date')!r}")

    sha = db.get("sha256")
    if not isinstance(sha, str) or not SHA256_RE.match(sha):
        raise ValueError(f"Invalid or empty 64-hex sha256: {sha!r}")

    if not isinstance(db.get("image_base"), str) or not HEX_RVA_RE.match(db["image_base"]):
        raise ValueError(f"Invalid image_base: {db.get('image_base')!r}")
    if not isinstance(db.get("size_of_image"), str) or not HEX_RVA_RE.match(db["size_of_image"]):
        raise ValueError(f"Invalid size_of_image: {db.get('size_of_image')!r}")

    image_base = int(db["image_base"], 16)
    size_of_image = int(db["size_of_image"], 16)
    if image_base <= 0 or size_of_image <= 0:
        raise ValueError("image_base and size_of_image must be positive")

    total = db.get("total")
    passed = db.get("passed")
    hooks = db.get("hooks")
    if not isinstance(total, int) or total < min_targets:
        raise ValueError(f"Expected total >= {min_targets} targets, got {total!r}")
    if passed != total:
        raise ValueError(f"passed ({passed}) != total ({total})")
    if not isinstance(hooks, dict) or len(hooks) != total:
        raise ValueError(f"hooks count ({len(hooks) if isinstance(hooks, dict) else 'invalid'}) != total ({total})")

    seen_rvas: dict[int, str] = {}
    for name, entry in hooks.items():
        if not isinstance(entry, dict):
            raise ValueError(f"Hook '{name}' must be an object")
        if entry.get("ok") is not True:
            raise ValueError(f"Hook '{name}' is not ok: {entry!r}")
        if entry.get("method") not in ("anchor", "signature"):
            raise ValueError(f"Hook '{name}' has unknown method: {entry.get('method')!r}")

        rva_str = entry.get("rva")
        va_str = entry.get("va")
        if not isinstance(rva_str, str) or not HEX_RVA_RE.match(rva_str):
            raise ValueError(f"Hook '{name}' has invalid rva: {rva_str!r}")
        if not isinstance(va_str, str) or not HEX_RVA_RE.match(va_str):
            raise ValueError(f"Hook '{name}' has invalid va: {va_str!r}")

        rva = int(rva_str, 16)
        va = int(va_str, 16)
        if rva <= 0 or rva >= size_of_image:
            raise ValueError(f"Hook '{name}' RVA 0x{rva:X} out of image bounds 0x{size_of_image:X}")
        if va != image_base + rva:
            raise ValueError(f"Hook '{name}' VA 0x{va:X} != image_base + RVA (0x{image_base + rva:X})")

        if rva in seen_rvas:
            raise ValueError(f"Duplicate RVA 0x{rva:X} shared by '{seen_rvas[rva]}' and '{name}'")
        seen_rvas[rva] = name

        prologue = entry.get("prologue")
        if not isinstance(prologue, str) or len(prologue.split()) < 8:
            raise ValueError(f"Hook '{name}' prologue too short: {prologue!r}")
        for tok in prologue.split():
            if len(tok) != 2 or any(ch not in "0123456789ABCDEFabcdef" for ch in tok):
                raise ValueError(f"Hook '{name}' invalid prologue hex byte '{tok}'")

        if not isinstance(entry.get("detail"), str) or not entry["detail"].strip():
            raise ValueError(f"Hook '{name}' missing detail")

    return db


# ── 5. Pure CRLF Line-Ending Validator ───────────────────────────────────────

def validate_pure_crlf(raw: bytes, label: str = "<bytes>") -> int:
    """Verify `raw` is non-empty and uses pure CRLF (`\\r\\n`) with zero bare LF or bare CR."""
    if not raw:
        raise ValueError(f"{label}: file is empty")
    bare_lf = len(re.findall(rb"(?<!\r)\n", raw))
    bare_cr = len(re.findall(rb"\r(?!\n)", raw))
    crlf_count = raw.count(b"\r\n")
    if bare_lf > 0:
        raise ValueError(f"{label}: found {bare_lf} bare LF ('\\n') line ending(s); pure CRLF required")
    if bare_cr > 0:
        raise ValueError(f"{label}: found {bare_cr} bare CR ('\\r') line ending(s); pure CRLF required")
    if crlf_count == 0:
        raise ValueError(f"{label}: contains zero CRLF ('\\r\\n') line endings")
    return crlf_count


# ── 6. C / C# Comment & String Stripper + Hardcoded-RVA Static Guard ─────────

def strip_c_csharp_comments_and_strings(source: str) -> str:
    """
    Strip `//` comments, `/* ... */` comments, and string/char literal text from C or C# code
    while preserving exact line numbers and keeping `{ ... }` expressions inside C# interpolated
    strings (`$"..."` / `$@"..."` / `@$"..."`) intact for static code scanning.
    """
    out: list[str] = []
    i = 0
    n = len(source)

    def consume_interpolated(pos: int, verbatim: bool) -> int:
        out.append('"')
        while pos < n:
            ch = source[pos]
            if verbatim:
                if ch == '"':
                    if pos + 1 < n and source[pos + 1] == '"':
                        out.append("  ")
                        pos += 2
                        continue
                    out.append('"')
                    return pos + 1
            else:
                if ch == "\\" and pos + 1 < n:
                    out.append("  ")
                    pos += 2
                    continue
                if ch == '"':
                    out.append('"')
                    return pos + 1

            if ch == "{":
                if pos + 1 < n and source[pos + 1] == "{":
                    out.append("  ")
                    pos += 2
                    continue
                # Scan the interpolated C# expression hole recursively until matching '}'
                out.append("(")
                pos += 1
                depth = 1
                while pos < n and depth > 0:
                    c2 = source[pos]
                    if c2 == "/" and pos + 1 < n and source[pos + 1] == "/":
                        while pos < n and source[pos] != "\n":
                            out.append(" ")
                            pos += 1
                        continue
                    if c2 == "/" and pos + 1 < n and source[pos + 1] == "*":
                        out.append("  ")
                        pos += 2
                        while pos + 1 < n and not (source[pos] == "*" and source[pos + 1] == "/"):
                            out.append("\n" if source[pos] == "\n" else " ")
                            pos += 1
                        if pos + 1 < n:
                            out.append("  ")
                            pos += 2
                        continue
                    if c2 == '"':
                        out.append('"')
                        pos += 1
                        while pos < n:
                            if source[pos] == "\\" and pos + 1 < n:
                                out.append("  ")
                                pos += 2
                                continue
                            if source[pos] == '"':
                                out.append('"')
                                pos += 1
                                break
                            out.append("\n" if source[pos] == "\n" else " ")
                            pos += 1
                        continue
                    if c2 == "{":
                        depth += 1
                        out.append("{")
                    elif c2 == "}":
                        depth -= 1
                        out.append(")" if depth == 0 else "}")
                    else:
                        out.append(c2)
                    pos += 1
                continue

            out.append("\n" if ch == "\n" else " ")
            pos += 1
        return pos

    while i < n:
        c = source[i]
        # Line comment
        if c == "/" and i + 1 < n and source[i + 1] == "/":
            while i < n and source[i] != "\n":
                out.append(" ")
                i += 1
            continue
        # Block comment
        if c == "/" and i + 1 < n and source[i + 1] == "*":
            out.append("  ")
            i += 2
            while i + 1 < n and not (source[i] == "*" and source[i + 1] == "/"):
                out.append("\n" if source[i] == "\n" else " ")
                i += 1
            if i + 1 < n:
                out.append("  ")
                i += 2
            continue
        # C# interpolated verbatim string `$@"..."` or `@$"..."`
        if i + 2 < n and source[i : i + 3] in ('$@"', '@$"'):
            out.append("  ")
            i = consume_interpolated(i + 3, verbatim=True)
            continue
        # C# interpolated string `$"..."`
        if c == "$" and i + 1 < n and source[i + 1] == '"':
            out.append(" ")
            i = consume_interpolated(i + 2, verbatim=False)
            continue
        # C# verbatim string `@"..."`
        if c == "@" and i + 1 < n and source[i + 1] == '"':
            out.append(' "')
            i += 2
            while i < n:
                if source[i] == '"' and i + 1 < n and source[i + 1] == '"':
                    out.append("  ")
                    i += 2
                    continue
                if source[i] == '"':
                    out.append('"')
                    i += 1
                    break
                out.append("\n" if source[i] == "\n" else " ")
                i += 1
            continue
        # Standard string `"..."`
        if c == '"':
            out.append('"')
            i += 1
            while i < n:
                if source[i] == "\\" and i + 1 < n:
                    out.append("  ")
                    i += 2
                    continue
                if source[i] == '"':
                    out.append('"')
                    i += 1
                    break
                out.append("\n" if source[i] == "\n" else " ")
                i += 1
            continue
        # Character literal `'...'`
        if c == "'":
            out.append("'")
            i += 1
            while i < n:
                if source[i] == "\\" and i + 1 < n:
                    out.append("  ")
                    i += 2
                    continue
                if source[i] == "'":
                    out.append("'")
                    i += 1
                    break
                out.append(" ")
                i += 1
            continue

        out.append(c)
        i += 1

    return "".join(out)


_RVA_PATTERNS: list[tuple[str, re.Pattern[str]]] = [
    (
        "base+hardcoded_rva",
        re.compile(r"\b(?:_?gameBase|GameBase|modBase|imageBase)\s*\+\s*0x[0-9A-Fa-f]{4,}\b"),
    ),
    (
        "hook_call_with_hex_rva",
        re.compile(
            r"\b(?:Hooker\.Hook\w*|TryHook\w*|InstallHook\w*|MH_CreateHook|MTM_InstallHookRaw)\s*"
            r"\([^;]*?\b0x[0-9A-Fa-f]{4,}\b",
            re.DOTALL,
        ),
    ),
    (
        "hardcoded_pe_va_0x140",
        re.compile(r"\b0x140[0-9A-Fa-f]{5,}\b"),
    ),
]


def scan_hardcoded_rvas_in_code(source: str, filename: str = "<mem>") -> list[str]:
    """Return human-readable violation strings for any hardcoded RVA hook installs in code."""
    stripped = strip_c_csharp_comments_and_strings(source)
    violations: list[str] = []

    def line_of(offset: int) -> int:
        return stripped.count("\n", 0, offset) + 1

    for rule_name, pat in _RVA_PATTERNS:
        for m in pat.finditer(stripped):
            ln = line_of(m.start())
            snippet = " ".join(m.group(0).split())[:90]
            violations.append(f"{filename}:{ln} [{rule_name}] {snippet}")

    for m in re.finditer(r"\b0x([0-9A-Fa-f]{5,8})\b", stripped):
        val = int(m.group(1), 16)
        if val in RETIRED_MARCH_2026_RVAS:
            ln = line_of(m.start())
            violations.append(f"{filename}:{ln} [retired_march_2026_rva] 0x{val:X}")

    return violations


# ── 7. LuaLS / EmmyLua Annotation & Lua Syntax Validator ─────────────────────

VALID_EMMYLUA_TAGS = frozenset({
    "meta",
    "class",
    "field",
    "param",
    "return",
    "alias",
    "overload",
    "type",
    "generic",
    "deprecated",
    "see",
    "diagnostic",
    "nodiscard",
    "async",
})

BUILTIN_LUALS_TYPES = frozenset({
    "nil",
    "any",
    "unknown",
    "never",
    "boolean",
    "true",
    "false",
    "string",
    "number",
    "integer",
    "function",
    "table",
    "thread",
    "userdata",
    "lightuserdata",
    "self",
})

LUA_OPEN_KEYWORDS = frozenset({"function", "if", "for", "while", "repeat"})


def _split_top_level_emmylua_type(rest: str) -> str:
    """Extract the leading LuaLS type expression from `<type> [description...]`."""
    rest = rest.lstrip()
    if not rest:
        return ""
    depth = 0
    in_quote: str | None = None
    i = 0
    n = len(rest)
    while i < n:
        c = rest[i]
        if in_quote:
            if c == "\\" and i + 1 < n:
                i += 2
                continue
            if c == in_quote:
                in_quote = None
            i += 1
            continue
        if c in ('"', "'"):
            in_quote = c
            i += 1
            continue
        if c in ("(", "<", "[", "{"):
            depth += 1
            i += 1
            continue
        if c in (")", ">", "]", "}"):
            depth -= 1
            if depth < 0:
                raise ValueError(f"Unbalanced '{c}' in EmmyLua type expression: {rest!r}")
            i += 1
            continue
        if depth == 0 and c in (" ", "\t"):
            # Allow `fun(...): RetType` continuation after `):`
            j = i
            while j < n and rest[j] in (" ", "\t"):
                j += 1
            if i > 0 and rest[i - 1] in ("|", ":", ","):
                i = j
                continue
            if j < n and rest[j] in ("|", ":"):
                i = j
                continue
            break
        i += 1

    if in_quote is not None or depth != 0:
        raise ValueError(f"Unclosed quote or bracket in EmmyLua type expression: {rest!r}")
    return rest[:i].strip()


def _extract_type_identifiers(type_expr: str) -> list[str]:
    """Return all referenced type names inside an EmmyLua type expression."""
    if not type_expr:
        raise ValueError("Empty EmmyLua type expression")
    # Remove quoted literal types
    no_str = re.sub(r'"(?:\\.|[^"\\])*"|\'(?:\\.|[^\'\\])*\'', " ", type_expr)
    # Remove `paramName:` or `paramName?:` or `...:` inside `fun(...)`
    no_params = re.sub(r"(?:\.{3}|[A-Za-z_][A-Za-z0-9_]*)\??\s*:", " ", no_str)
    idents = re.findall(r"\b[A-Za-z_][A-Za-z0-9_]*\b", no_params)
    return [tok for tok in idents if tok != "fun"]


def validate_lua_syntax_balance(lua_text: str, label: str = "<lua>") -> None:
    """
    Pure-Python Lua 5.2+ lexical & block-balance check:
      - Verifies closed quotes, closed `--[[ ... ]]` comments, and closed `[[ ... ]]` strings
      - Verifies balanced `()`, `{}`, `[]` delimiters
      - Verifies balanced `function` / `if` / `do` / `repeat` vs `end` / `until` blocks
    """
    i = 0
    n = len(lua_text)
    delim_stack: list[tuple[str, int]] = []
    block_stack: list[tuple[str, int]] = []
    line = 1
    # Track `for ... do` / `while ... do` headers so `do` after `for`/`while` opens one block, not two
    awaiting_loop_do = False

    def match_long_bracket(pos: int) -> int:
        if pos >= n or lua_text[pos] != "[":
            return -1
        eq = 0
        k = pos + 1
        while k < n and lua_text[k] == "=":
            eq += 1
            k += 1
        if k < n and lua_text[k] == "[":
            return eq
        return -1

    while i < n:
        c = lua_text[i]
        if c == "\n":
            line += 1
            i += 1
            continue
        if c in (" ", "\t", "\r"):
            i += 1
            continue

        # Comment `--...` or `--[=[ ... ]=]`
        if c == "-" and i + 1 < n and lua_text[i + 1] == "-":
            eq = match_long_bracket(i + 2)
            if eq >= 0:
                close_pat = "]" + ("=" * eq) + "]"
                end = lua_text.find(close_pat, i + 4 + eq)
                if end == -1:
                    raise ValueError(f"{label}:{line}: unclosed Lua long comment")
                line += lua_text.count("\n", i, end + len(close_pat))
                i = end + len(close_pat)
            else:
                while i < n and lua_text[i] != "\n":
                    i += 1
            continue

        # Long string `[=[ ... ]=]`
        eq = match_long_bracket(i)
        if eq >= 0:
            close_pat = "]" + ("=" * eq) + "]"
            end = lua_text.find(close_pat, i + 2 + eq)
            if end == -1:
                raise ValueError(f"{label}:{line}: unclosed Lua long string")
            line += lua_text.count("\n", i, end + len(close_pat))
            i = end + len(close_pat)
            continue

        # Quoted string
        if c in ('"', "'"):
            quote = c
            i += 1
            closed = False
            while i < n:
                ch = lua_text[i]
                if ch == "\\" and i + 1 < n:
                    if lua_text[i + 1] == "\n":
                        line += 1
                    i += 2
                    continue
                if ch == "\n":
                    raise ValueError(f"{label}:{line}: unclosed string literal")
                if ch == quote:
                    closed = True
                    i += 1
                    break
                i += 1
            if not closed:
                raise ValueError(f"{label}:{line}: unclosed string literal at EOF")
            continue

        # Delimiters
        if c in ("(", "{", "["):
            expect = { "(": ")", "{": "}", "[": "]" }[c]
            delim_stack.append((expect, line))
            i += 1
            continue
        if c in (")", "}", "]"):
            if not delim_stack or delim_stack[-1][0] != c:
                raise ValueError(f"{label}:{line}: unexpected closing '{c}'")
            delim_stack.pop()
            i += 1
            continue

        # Identifiers & keywords (ignore field accesses like `.end` or `.repeat` after `.` or `:`)
        if c.isalpha() or c == "_":
            prev_non_ws = i - 1
            while prev_non_ws >= 0 and lua_text[prev_non_ws] in (" ", "\t", "\r"):
                prev_non_ws -= 1
            is_member_name = prev_non_ws >= 0 and lua_text[prev_non_ws] in (".", ":")
            start = i
            while i < n and (lua_text[i].isalnum() or lua_text[i] == "_"):
                i += 1
            word = lua_text[start:i]
            if is_member_name:
                continue

            # Also ignore table key assignment `{ end = 1 }` when immediately followed by `=` (not `==`)
            nxt = i
            while nxt < n and lua_text[nxt] in (" ", "\t", "\r"):
                nxt += 1
            if nxt < n and lua_text[nxt] == "=" and (nxt + 1 >= n or lua_text[nxt + 1] != "="):
                if delim_stack and delim_stack[-1][0] == "}":
                    continue

            if word in ("for", "while"):
                awaiting_loop_do = True
                block_stack.append((word, line))
            elif word == "do":
                if awaiting_loop_do:
                    awaiting_loop_do = False
                else:
                    block_stack.append(("do", line))
            elif word in ("function", "if"):
                block_stack.append((word, line))
            elif word == "repeat":
                block_stack.append(("repeat", line))
            elif word == "end":
                if not block_stack or block_stack[-1][0] == "repeat":
                    raise ValueError(f"{label}:{line}: unmatched 'end'")
                block_stack.pop()
            elif word == "until":
                if not block_stack or block_stack[-1][0] != "repeat":
                    raise ValueError(f"{label}:{line}: unmatched 'until'")
                block_stack.pop()
            continue

        i += 1

    if delim_stack:
        exp, ln = delim_stack[-1]
        raise ValueError(f"{label}:{ln}: unclosed delimiter expecting '{exp}'")
    if block_stack:
        kw, ln = block_stack[-1]
        raise ValueError(f"{label}:{ln}: unclosed Lua '{kw}' block")


def validate_emmylua_meta_file(lua_text: str, label: str = "mew.lua") -> dict:
    """
    Validate a LuaLS `---@meta` definition file:
      1. First non-empty line is `---@meta`
      2. Every `---@<tag>` uses a valid LuaLS tag and well-formed syntax
      3. Every custom type referenced in `@field`, `@param`, `@return`, `@type`, `@overload`, `@class`
         resolves to a declared `@class` or `@alias` in the file
      4. Underlying Lua stub code has balanced strings, comments, delimiters, and blocks
    """
    lines = lua_text.splitlines()
    non_empty = [ln.strip() for ln in lines if ln.strip()]
    if not non_empty or not non_empty[0].startswith("---@meta"):
        raise ValueError(f"{label}: first non-empty line must be '---@meta'")

    validate_lua_syntax_balance(lua_text, label=label)

    declared_classes: set[str] = set()
    declared_aliases: set[str] = set()
    parent_refs: list[tuple[int, str]] = []
    type_checks: list[tuple[int, str]] = []

    for idx, raw_line in enumerate(lines, 1):
        stripped = raw_line.strip()
        if not stripped.startswith("---"):
            continue
        body = stripped[3:].lstrip()
        if not body.startswith("@"):
            # Continuation of a multiline `@alias` union (`---| "foo"`)
            if body.startswith("|"):
                t_expr = _split_top_level_emmylua_type(body[1:])
                type_checks.append((idx, t_expr))
            continue

        m_tag = re.match(r"^@([A-Za-z_][A-Za-z0-9_]*)\b(.*)$", body)
        if not m_tag:
            raise ValueError(f"{label}:{idx}: malformed EmmyLua annotation '{stripped}'")
        tag, rest = m_tag.group(1), m_tag.group(2).strip()
        if tag not in VALID_EMMYLUA_TAGS:
            raise ValueError(f"{label}:{idx}: unknown EmmyLua tag '@{tag}'")

        if tag == "class":
            m_cls = re.match(r"^(?:\(exact\)\s+)?([A-Za-z_][A-Za-z0-9_.]*)(?:\s*:\s*([A-Za-z_][A-Za-z0-9_.,\s]*))?$", rest)
            if not m_cls:
                raise ValueError(f"{label}:{idx}: malformed @class declaration '{stripped}'")
            cls_name = m_cls.group(1)
            if cls_name in declared_classes:
                raise ValueError(f"{label}:{idx}: duplicate @class '{cls_name}'")
            declared_classes.add(cls_name)
            if m_cls.group(2):
                for parent in m_cls.group(2).split(","):
                    p = parent.strip()
                    if p:
                        parent_refs.append((idx, p))

        elif tag == "alias":
            parts = rest.split(None, 1)
            if not parts or not re.match(r"^[A-Za-z_][A-Za-z0-9_.]*$", parts[0]):
                raise ValueError(f"{label}:{idx}: malformed @alias declaration '{stripped}'")
            declared_aliases.add(parts[0])
            if len(parts) > 1:
                t_expr = _split_top_level_emmylua_type(parts[1])
                type_checks.append((idx, t_expr))

        elif tag == "field":
            # Optional scope modifier
            f_rest = re.sub(r"^(?:public|private|protected|package)\s+", "", rest)
            if f_rest.startswith("["):
                close_b = f_rest.find("]")
                if close_b == -1:
                    raise ValueError(f"{label}:{idx}: unclosed index field in '{stripped}'")
                idx_type = f_rest[1:close_b].strip()
                type_checks.append((idx, idx_type))
                after_key = f_rest[close_b + 1 :].strip()
            else:
                m_fk = re.match(r"^([A-Za-z_][A-Za-z0-9_]*)\??\s+(.+)$", f_rest)
                if not m_fk:
                    raise ValueError(f"{label}:{idx}: malformed @field '{stripped}'")
                after_key = m_fk.group(2)
            t_expr = _split_top_level_emmylua_type(after_key)
            if not t_expr:
                raise ValueError(f"{label}:{idx}: missing field type in '{stripped}'")
            type_checks.append((idx, t_expr))

        elif tag == "param":
            m_pm = re.match(r"^(?:\.{3}|[A-Za-z_][A-Za-z0-9_]*)\??\s+(.+)$", rest)
            if not m_pm:
                raise ValueError(f"{label}:{idx}: malformed @param '{stripped}'")
            t_expr = _split_top_level_emmylua_type(m_pm.group(1))
            type_checks.append((idx, t_expr))

        elif tag in ("return", "type"):
            t_expr = _split_top_level_emmylua_type(rest)
            if not t_expr:
                raise ValueError(f"{label}:{idx}: missing type in '@{tag}'")
            type_checks.append((idx, t_expr))

        elif tag == "overload":
            t_expr = _split_top_level_emmylua_type(rest)
            if not t_expr.startswith("fun("):
                raise ValueError(f"{label}:{idx}: @overload must start with 'fun('")
            type_checks.append((idx, t_expr))

    known_types = BUILTIN_LUALS_TYPES | declared_classes | declared_aliases

    for idx, parent in parent_refs:
        if parent not in known_types:
            raise ValueError(f"{label}:{idx}: @class inherits from undefined type '{parent}'")

    for idx, t_expr in type_checks:
        for ident in _extract_type_identifiers(t_expr):
            if ident not in known_types:
                raise ValueError(
                    f"{label}:{idx}: undefined EmmyLua type '{ident}' in expression '{t_expr}'"
                )

    return {
        "classes": declared_classes,
        "aliases": declared_aliases,
        "checked_expressions": len(type_checks),
    }


def extract_documented_mew_namespaces(markdown_text: str) -> set[str]:
    """Extract all built-in `mew.<namespace>` identifiers documented in `docs/modding_api.md`."""
    # Exclude top-level scalar/function members and third-party native sample plugin demo namespaces
    excluded = {
        "version",
        "log",
        "gameBase",
        "gameSize",
        "cmd",
        "cmdReady",
        "delayCmd",
        "console",
        "sample",
        "csharp_sample",
        "my_mod",
        "lua",
    }
    found: set[str] = set()
    for m in re.finditer(r"\bmew\.([A-Za-z_][A-Za-z0-9_]*)\b", markdown_text):
        name = m.group(1)
        if name not in excluded:
            found.add(name)
    return found
