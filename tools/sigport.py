#!/usr/bin/env python3
"""
sigport — derive byte-pattern signatures for known functions in an OLD Mewgenics
binary (where we have Ghidra-identified addresses) and locate the same functions
in a NEW binary by scanning for those signatures.

NOTE: For verifying ModTheMew's live self-healing catalog (demangled-name anchors +
AOB byte signatures in src/GameResolver.cs), use `python tools/verify_binary.py` instead.
sigport.py remains available as a helper when porting newly discovered Ghidra functions
from an archived binary to a newer Steam build.

Usage: python tools/sigport.py [--old <old.exe>] [--new <new.exe>]
"""
import argparse, os, struct, sys

REPO_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DEFAULT_OLD = os.path.join(REPO_ROOT, "game", "Mewgenics.exe")
DEFAULT_NEW = os.environ.get("MEWGENICS_DIR")
if DEFAULT_NEW and not DEFAULT_NEW.lower().endswith(".exe"):
    DEFAULT_NEW = os.path.join(DEFAULT_NEW, "Mewgenics.exe")
if not DEFAULT_NEW:
    DEFAULT_NEW = r"C:\Program Files (x86)\Steam\steamapps\common\Mewgenics\Mewgenics.exe"
IMAGE_BASE = 0x140000000

# name -> old-binary virtual address (from Ghidra decomp headers)
KNOWN = {
    "BeginTurn":      0x140107390,
    "EndTurn":        0x140108640,
    "AbilityTrigger": 0x140031e70,
    "ForceAbility":   0x1408e6a20,
    "AttachBrain":    0x1403ce8e0,
}

def load(path):
    data = open(path, "rb").read()
    pe = struct.unpack_from("<I", data, 0x3C)[0]
    nsec = struct.unpack_from("<H", data, pe + 6)[0]
    opt = struct.unpack_from("<H", data, pe + 20)[0]
    secs = []
    off = pe + 24 + opt
    for _ in range(nsec):
        name = data[off:off+8].rstrip(b"\0").decode("latin1")
        vs, va, rs, ra = struct.unpack_from("<IIII", data, off + 8)
        secs.append((name, va, vs, ra, rs))
        off += 40
    return data, secs

def rva_to_off(secs, rva):
    for name, va, vs, ra, rs in secs:
        if va <= rva < va + vs:
            return ra + (rva - va)
    return None

def text_section(secs):
    for name, va, vs, ra, rs in secs:
        if name == ".text":
            return va, vs, ra, rs
    return None

def make_signature(data, secs, rva, length=48):
    """Read `length` bytes at rva; return (sig_bytes, mask) wildcarding rel operands.
    Very light length-aware stepping for the two opcodes whose operands we wildcard;
    other bytes are matched literally (conservative — we only blank operands we are
    certain are position-dependent)."""
    off = rva_to_off(secs, rva)
    if off is None:
        return None, None
    raw = data[off:off+length]
    mask = [True] * len(raw)
    i = 0
    while i < len(raw) - 5:
        b = raw[i]
        # E8 rel32 call / E9 rel32 jmp
        if b in (0xE8, 0xE9):
            for k in range(1, 5):
                mask[i+k] = False
            i += 5
            continue
        # REX.W (48/4C) + 8D (LEA) + modrm with mod=00,rm=101 (rip-rel) -> 4-byte disp
        if b in (0x48, 0x4C) and raw[i+1] == 0x8D and (raw[i+2] & 0xC7) == 0x05:
            for k in range(3, 7):
                if i+k < len(mask):
                    mask[i+k] = False
            i += 7
            continue
        i += 1
    return raw, mask

def scan(data, secs, sig, mask):
    va, vs, ra, rs = text_section(secs)
    blob = data[ra:ra+rs]
    n = len(sig)
    hits = []
    rng = range(len(blob) - n)
    sig0 = sig[0]
    for i in rng:
        if blob[i] != sig0:
            continue
        ok = True
        for j in range(1, n):
            if mask[j] and blob[i+j] != sig[j]:
                ok = False
                break
        if ok:
            hits.append(va + i)  # RVA-ish (image-base-relative)
            if len(hits) > 4:
                break
    return hits

def fmt(sig, mask, n=24):
    return " ".join("??" if not mask[k] else f"{sig[k]:02X}" for k in range(min(n, len(sig))))

def main():
    ap = argparse.ArgumentParser(description="Port signatures between two Mewgenics.exe builds")
    ap.add_argument("--old", default=DEFAULT_OLD, help="Path to archived older Mewgenics.exe")
    ap.add_argument("--new", default=DEFAULT_NEW, help="Path to target newer Mewgenics.exe")
    args = ap.parse_args()
    if not os.path.isfile(args.old):
        print(f"ERROR: OLD binary not found: {args.old}", file=sys.stderr)
        sys.exit(2)
    if not os.path.isfile(args.new):
        print(f"ERROR: NEW binary not found: {args.new}", file=sys.stderr)
        sys.exit(2)
    old, osecs = load(args.old)
    new, nsecs = load(args.new)
    print(f"OLD {len(old)} bytes  NEW {len(new)} bytes\n")
    results = {}
    for name, oldva in KNOWN.items():
        rva = oldva - IMAGE_BASE
        # grow signature until unique in OLD, then test NEW
        chosen = None
        for length in (32, 48, 64, 96, 128):
            sig, mask = make_signature(old, osecs, rva, length)
            if sig is None:
                print(f"{name}: rva 0x{rva:X} not mapped in OLD"); break
            ohits = scan(old, osecs, sig, mask)
            if len(ohits) == 1:
                chosen = (length, sig, mask, ohits)
                break
        if not chosen:
            print(f"{name}: could NOT make a unique signature in OLD (len tried up to 128)")
            continue
        length, sig, mask, ohits = chosen
        nhits = scan(new, nsecs, sig, mask)
        status = "UNIQUE" if len(nhits) == 1 else ("NONE" if not nhits else f"{len(nhits)}x AMBIGUOUS")
        new_rva = (nhits[0]) if len(nhits) == 1 else None
        results[name] = (new_rva, length, sig, mask)
        nr = f"0x{new_rva:X}" if new_rva is not None else "-"
        print(f"{name:16} oldRVA=0x{rva:<8X} siglen={length:<3} NEW={status:14} newRVA={nr}")
        print(f"    sig: {fmt(sig, mask, length)}")
    # Emit C#-ready signature strings for the resolver
    print("\n// --- resolver signatures (paste into GameResolver) ---")
    for name, (new_rva, length, sig, mask) in results.items():
        s = " ".join("??" if not mask[k] else f"{sig[k]:02X}" for k in range(length))
        print(f'        ["{name}"] = "{s}",')

if __name__ == "__main__":
    main()
