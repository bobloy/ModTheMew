#!/usr/bin/env python3
"""
verify_binary.py -- Offline verifier and hook database generator for Mewgenics.exe.

Reads the live self-healing catalog (demangled-name anchors + AOB byte signatures)
directly from src/GameResolver.cs and verifies every target against a Mewgenics.exe
binary without launching the game.

Usage:
    python tools/verify_binary.py [path/to/Mewgenics.exe] [--write-db] [--json]

Exit codes:
    0  All GameResolver anchors and signatures resolved uniquely and passed prologue checks.
    1  One or more targets failed to resolve, were ambiguous, or failed prologue validation.
    2  Input binary or src/GameResolver.cs not found.
"""

import argparse
import datetime
import hashlib
import json
import os
import re
import struct
import sys

REPO_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
RESOLVER_CS = os.path.join(REPO_ROOT, "src", "GameResolver.cs")
HOOK_DB_PATH = os.path.join(REPO_ROOT, "hook_database.json")

KNOWN_BUILDS = {
    "4127CD6A792AE528BCA6F65A8873DD61789591937D87656C2B586A5E30EB77EA": "v1.1.21239 (Steam buildid 25143593, Sep 2026)",
}

DEFAULT_STEAM_PATHS = [
    r"C:\Program Files (x86)\Steam\steamapps\common\Mewgenics\Mewgenics.exe",
    r"C:\Program Files\Steam\steamapps\common\Mewgenics\Mewgenics.exe",
    r"D:\SteamLibrary\steamapps\common\Mewgenics\Mewgenics.exe",
    r"E:\SteamLibrary\steamapps\common\Mewgenics\Mewgenics.exe",
]


def find_default_exe() -> str | None:
    env_dir = os.environ.get("MEWGENICS_DIR")
    if env_dir:
        cand = env_dir if env_dir.lower().endswith(".exe") else os.path.join(env_dir, "Mewgenics.exe")
        if os.path.isfile(cand):
            return cand
    for p in DEFAULT_STEAM_PATHS:
        if os.path.isfile(p):
            return p
    return None


def parse_pe(data: bytes):
    if len(data) < 0x100 or data[:2] != b"MZ":
        raise ValueError("Not a valid PE binary (missing MZ header)")
    pe_off = struct.unpack_from("<I", data, 0x3C)[0]
    if data[pe_off:pe_off + 4] != b"PE\0\0":
        raise ValueError("Not a valid PE binary (missing PE signature)")
    num_sec = struct.unpack_from("<H", data, pe_off + 6)[0]
    timestamp = struct.unpack_from("<I", data, pe_off + 8)[0]
    opt_size = struct.unpack_from("<H", data, pe_off + 20)[0]
    opt_magic = struct.unpack_from("<H", data, pe_off + 24)[0]
    if opt_magic != 0x20B:
        raise ValueError(f"Expected PE32+ (x64), got magic 0x{opt_magic:X}")
    image_base = struct.unpack_from("<Q", data, pe_off + 24 + 24)[0]
    size_of_image = struct.unpack_from("<I", data, pe_off + 24 + 56)[0]

    sections = {}
    off = pe_off + 24 + opt_size
    for _ in range(num_sec):
        name = data[off:off + 8].split(b"\0", 1)[0].decode("ascii", errors="replace")
        vsize, vaddr, rsize, rptr = struct.unpack_from("<IIII", data, off + 8)
        sections[name] = (vaddr, vsize, rptr, rsize)
        off += 40

    return {
        "timestamp": timestamp,
        "timestamp_utc": datetime.datetime.fromtimestamp(timestamp, tz=datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
        "image_base": image_base,
        "size_of_image": size_of_image,
        "sections": sections,
    }


def looks_like_fn_start(buf: bytes, off: int) -> bool:
    """Mirror Hooker.LooksLikeFunctionStart() in src/Hooker.cs."""
    if off < 0 or off + 4 > len(buf):
        return False
    b0, b1, b2, b3 = buf[off], buf[off + 1], buf[off + 2], buf[off + 3]
    if 0x50 <= b0 <= 0x57:
        return True                                     # push r64
    if b0 == 0x40 and 0x50 <= b1 <= 0x57:
        return True                                     # rex push
    if b0 == 0x41 and 0x50 <= b1 <= 0x57:
        return True                                     # push r8-r15
    if b0 == 0x48 and b1 in (0x81, 0x83):
        return True                                     # sub rsp, imm
    if b0 == 0x48 and b1 == 0x89:
        return True                                     # mov [rsp+..], reg
    if b0 == 0x48 and b1 == 0x8B and b2 == 0xC4:
        return True                                     # mov rax, rsp
    if b0 == 0x4C and b1 == 0x89:
        return True                                     # mov [rsp+..], r8-r15
    if b0 == 0x4C and b1 == 0x8B and b2 == 0xDC:
        return True                                     # mov r11, rsp
    if b0 in (0x88, 0x89) and b1 in (0x4C, 0x54) and b2 == 0x24:
        return True                                     # mov [rsp+..], cl/dl/ecx/edx
    if b0 == 0x44 and b1 in (0x88, 0x89) and b2 in (0x44, 0x4C) and b3 == 0x24:
        return True                                     # mov [rsp+..], r8/r9 (8/32-bit)
    if b0 == 0x48 and b1 == 0x8B and (b2 & 0xC7) in (0x41, 0x81):
        return True                                     # frameless leaf mov reg, [rcx+disp]
    if b0 in (0x80, 0x83) and b1 in (0x79, 0xB9):
        return True                                     # frameless leaf cmp [rcx+disp], imm
    if b0 == 0x33 and (b1 & 0xC0) == 0xC0:
        return True                                     # xor r32, r32
    if b0 in (0xB8, 0xB0, 0xE9):
        return True                                     # mov eax/al, imm / jmp rel32
    return False


def find_xrefs(text: bytes, text_va: int, target_rva: int) -> list[int]:
    hits = []
    # Scan for 48/4C 8D modrm(mod=00, rm=101) disp32
    n = len(text) - 7
    for prefix in (b"\x48\x8d", b"\x4c\x8d"):
        start = 0
        while True:
            idx = text.find(prefix, start, n)
            if idx < 0:
                break
            if (text[idx + 2] & 0xC7) == 0x05:
                disp = struct.unpack_from("<i", text, idx + 3)[0]
                instr_rva = text_va + idx
                if instr_rva + 7 + disp == target_rva:
                    hits.append(instr_rva)
            start = idx + 1
    return sorted(hits)


def find_fn_start(text: bytes, text_va: int, xref_rva: int, max_back: int = 0x2000) -> int:
    off = xref_rva - text_va
    for back in range(1, min(max_back, off)):
        pos = off - back
        prev = text[pos - 1]
        if prev in (0xCC, 0x90):
            if text[pos] not in (0xCC, 0x90) and looks_like_fn_start(text, pos):
                if pos >= 2 and text[pos - 2] in (0xCC, 0x90, 0xC3):
                    return text_va + pos
    return 0


def scan_signature(text: bytes, text_va: int, pattern: str) -> list[int]:
    tokens = pattern.split()
    bs = [0 if t in ("?", "??") else int(t, 16) for t in tokens]
    mask = [t not in ("?", "??") for t in tokens]
    if not bs or not mask[0]:
        raise ValueError(f"Signature must begin with a concrete byte: {pattern!r}")
    n = len(bs)
    b0 = bytes([bs[0]])
    hits = []
    start = 0
    limit = len(text) - n
    while True:
        idx = text.find(b0, start, limit)
        if idx < 0:
            break
        ok = True
        for j in range(1, n):
            if mask[j] and text[idx + j] != bs[j]:
                ok = False
                break
        if ok:
            hits.append(text_va + idx)
            if len(hits) > 5:
                break
        start = idx + 1
    return hits


def parse_resolver_catalog(cs_path: str):
    if not os.path.isfile(cs_path):
        raise FileNotFoundError(f"Resolver source not found: {cs_path}")
    src = open(cs_path, encoding="utf-8").read()

    def extract_pairs(var_name: str):
        m = re.search(rf"{var_name}\s*=\s*\{{(.*?)\n\s*\}};", src, re.S)
        if not m:
            return []
        return re.findall(r'\(\s*"([^"]+)"\s*,\s*"([^"]+)"\s*\)', m.group(1))

    def extract_multi_sigs(var_name: str):
        m = re.search(rf"{var_name}\s*=\s*\{{(.*?)\n\s*\}};", src, re.S)
        if not m:
            return []
        block = m.group(1)
        out = []
        # Support both ("Key", new[] { "sig1", "sig2" }) and legacy ("Key", "sig1")
        for km in re.finditer(r'\(\s*"([^"]+)"\s*,\s*(?:new\[\]\s*\{(.*?)\}|"([^"]+)")\s*\)', block, re.S):
            key = km.group(1)
            if km.group(2) is not None:
                pats = re.findall(r'"([^"]+)"', km.group(2))
            else:
                pats = [km.group(3)]
            out.append((key, pats))
        return out

    anchors = extract_pairs("AnchorCatalog")
    if not anchors:
        anchors = extract_pairs("Catalog")
    signatures = extract_multi_sigs("SignatureCatalog")
    return anchors, signatures


def main():
    ap = argparse.ArgumentParser(description="Verify ModTheMew self-healing anchors & signatures against Mewgenics.exe")
    ap.add_argument("exe", nargs="?", help="Path to Mewgenics.exe (auto-detects Steam install if omitted)")
    ap.add_argument("--write-db", action="store_true", help="Write verified RVAs to hook_database.json")
    ap.add_argument("--json", action="store_true", dest="as_json", help="Emit JSON output")
    args = ap.parse_args()

    exe_path = args.exe or find_default_exe()
    if not exe_path or not os.path.isfile(exe_path):
        print(f"ERROR: Mewgenics.exe not found (searched: {args.exe or 'MEWGENICS_DIR + default Steam paths'})", file=sys.stderr)
        return 2

    if not os.path.isfile(RESOLVER_CS):
        print(f"ERROR: {RESOLVER_CS} not found", file=sys.stderr)
        return 2

    data = open(exe_path, "rb").read()
    sha256 = hashlib.sha256(data).hexdigest().upper()
    pe = parse_pe(data)
    secs = pe["sections"]
    if ".text" not in secs or ".rdata" not in secs:
        print("ERROR: PE binary missing .text or .rdata section", file=sys.stderr)
        return 2

    t_va, t_vs, t_rp, t_rs = secs[".text"]
    r_va, r_vs, r_rp, r_rs = secs[".rdata"]
    text = data[t_rp:t_rp + t_rs]
    rdata = data[r_rp:r_rp + r_rs]

    anchors, signatures = parse_resolver_catalog(RESOLVER_CS)
    if not anchors and not signatures:
        print(f"ERROR: No catalog entries parsed from {RESOLVER_CS}", file=sys.stderr)
        return 2

    results = []
    failed = 0

    for key, anchor in anchors:
        needle = anchor.encode("ascii") + b"\0"
        idx = rdata.find(needle)
        if idx < 0:
            results.append({"key": key, "method": "anchor", "ok": False, "rva": None, "detail": "anchor string not in .rdata"})
            failed += 1
            continue
        str_rva = r_va + idx
        xrefs = find_xrefs(text, t_va, str_rva)
        starts = sorted(set(find_fn_start(text, t_va, x) for x in xrefs if find_fn_start(text, t_va, x)))
        if len(starts) == 1:
            rva = starts[0]
            off = rva - t_va
            ok = looks_like_fn_start(text, off)
            b_hex = " ".join(f"{b:02X}" for b in text[off:off + 12])
            results.append({"key": key, "method": "anchor", "ok": ok, "rva": rva, "bytes": b_hex, "detail": f"{len(xrefs)} xref(s)"})
            if not ok:
                failed += 1
        else:
            results.append({"key": key, "method": "anchor", "ok": False, "rva": None, "detail": f"xrefs={len(xrefs)}, candidate starts={[hex(s) for s in starts]}"})
            failed += 1

    for key, sigs in signatures:
        matched = False
        last_detail = "no signatures"
        for idx_sig, sig in enumerate(sigs):
            hits = scan_signature(text, t_va, sig)
            if len(hits) == 1:
                rva = hits[0]
                off = rva - t_va
                ok = looks_like_fn_start(text, off)
                b_hex = " ".join(f"{b:02X}" for b in text[off:off + 12])
                fb = f" [fallback #{idx_sig}]" if idx_sig > 0 else ""
                results.append({"key": key, "method": "signature", "ok": ok, "rva": rva, "bytes": b_hex, "detail": f"unique ({len(sig.split())}B sig{fb})"})
                if not ok:
                    failed += 1
                matched = True
                break
            last_detail = f"matches={len(hits)} {[hex(h) for h in hits]}"
        if not matched:
            results.append({"key": key, "method": "signature", "ok": False, "rva": None, "detail": last_detail})
            failed += 1

    # Also verify CombatHooks string-xref sentinels
    sentinels = {}
    for label, s in [
        ("MewDirector_ctor", "More than one mew director"),
        ("ConsoleProcessor", "Executed: "),
        ("InsertUnitTurnOrder", "next_turn"),
        ("ComponentRegistry", "AIControlNextTurn"),
    ]:
        idx = rdata.find(s.encode("ascii"))
        if idx >= 0:
            xrefs = find_xrefs(text, t_va, r_va + idx)
            sentinels[label] = {"found": True, "xrefs": [f"0x{x:X}" for x in xrefs[:5]]}
        else:
            sentinels[label] = {"found": False, "xrefs": []}

    verified_date = datetime.date.today().isoformat()
    build_label = KNOWN_BUILDS.get(sha256, "unknown build")
    summary = {
        "verified_date": verified_date,
        "binary": exe_path,
        "size_bytes": len(data),
        "sha256": sha256,
        "build": build_label,
        "pe_timestamp_utc": pe["timestamp_utc"],
        "image_base": f"0x{pe['image_base']:X}",
        "size_of_image": f"0x{pe['size_of_image']:X}",
        "scanned": {"anchors": len(anchors), "signatures": len(signatures)},
        "passed": len(results) - failed,
        "total": len(results),
        "hooks": {
            r["key"]: {
                "rva": f"0x{r['rva']:X}" if r["rva"] is not None else None,
                "va": f"0x{pe['image_base'] + r['rva']:X}" if r["rva"] is not None else None,
                "method": r["method"],
                "ok": r["ok"],
                "prologue": r.get("bytes", ""),
                "detail": r["detail"],
            }
            for r in results
        },
        "string_sentinels": sentinels,
    }

    if args.write_db:
        nl = "\n"
        if os.path.isfile(HOOK_DB_PATH) and b"\r\n" in open(HOOK_DB_PATH, "rb").read():
            nl = "\r\n"
        with open(HOOK_DB_PATH, "w", encoding="utf-8", newline=nl) as f:
            json.dump(summary, f, indent=2)
            f.write("\n")

    if args.as_json:
        print(json.dumps(summary, indent=2))
    else:
        print(f"Binary:       {exe_path}")
        print(f"Size / Build: {len(data):,} bytes | {build_label}")
        print(f"SHA256:       {sha256}")
        print(f"PE Timestamp: {pe['timestamp_utc']} | ImageBase: 0x{pe['image_base']:X} | SizeOfImage: 0x{pe['size_of_image']:X}")
        print(f"Catalog:      {len(anchors)} anchor(s) + {len(signatures)} signature(s) from src/GameResolver.cs\n")
        for r in results:
            tag = "OK  " if r["ok"] else "FAIL"
            rva_s = f"0x{r['rva']:06X}" if r["rva"] is not None else "--------"
            print(f"  [{tag}] {r['key']:26} {r['method']:9} RVA={rva_s}  ({r['detail']})")
        print("\nString-xref sentinels:")
        for label, info in sentinels.items():
            tag = "HIT " if info["found"] and info["xrefs"] else "MISS"
            print(f"  [{tag}] {label:22} xrefs={info['xrefs']}")
        print(f"\nResult: {summary['passed']}/{summary['total']} resolved and prologue-validated.")
        if args.write_db:
            print(f"Wrote {HOOK_DB_PATH}")

    return 0 if failed == 0 else 1


if __name__ == "__main__":
    sys.exit(main())
