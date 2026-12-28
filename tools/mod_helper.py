"""
Mewgenics Mod Helper - Utilities for creating and managing mods.

Usage:
    python mod_helper.py diff <original_file> <modified_file>    Compare two GON files
    python mod_helper.py init <mod_name>                         Create a new mod scaffold
    python mod_helper.py inspect <gon_file>                      Pretty-print a GON file
    python mod_helper.py search <unpacked_dir> <pattern>         Search for text in game files
"""

import sys
import os
import json
import re
import shutil

# Add tools dir to path for gon_parser
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from gon_parser import parse_gon_file, dump_gon


REPO_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
MODS_DIR = os.path.join(REPO_ROOT, "mods")
UNPACKED_DIR = os.path.join(REPO_ROOT, "game", "unpacked")


def cmd_init(mod_name: str):
    """Create a new Mewtator-compatible mod directory structure."""
    mod_path = os.path.join(MODS_DIR, mod_name)
    if os.path.exists(mod_path):
        print(f"Mod '{mod_name}' already exists at {mod_path}")
        return

    dirs = ["data", "textures", "levels", "audio", "swfs"]
    for d in dirs:
        os.makedirs(os.path.join(mod_path, d), exist_ok=True)

    desc = {
        "title": mod_name,
        "author": "Unknown",
        "version": "0.1.0",
        "description": f"{mod_name} mod for Mewgenics.",
        "requirements": []
    }
    with open(os.path.join(mod_path, "description.json"), 'w', encoding='utf-8') as f:
        json.dump(desc, f, indent=2)
        f.write("\n")

    readme = f"""# {mod_name}
A Mewgenics mod (Mewtator v1.1+ / `-modpaths` compatible).

## Structure
- description.json - Mod metadata and dependencies for Mewtator
- data/            - GON overrides (`.gon.append`, `.gon.patch`, `.gon.merge`)
- textures/        - PNG texture overrides
- levels/          - Level files (`.lvl`, edit with LitterBox)
- audio/           - Sound overrides (`.ogg`, `.wav`)
- swfs/            - SWF animation overrides

## How to install
1. Install **Mewtator** (Nexus Mods #1) and place this folder in Mewtator's `mods/` directory, OR
2. Launch Mewgenics with `-modpaths "<path-to-this-mod>"` (no `resources.gpak` repacking needed).

## Reference docs
- GON & ActionScript formats: https://github.com/ombrellus/MewgenicsScriptResources
- Level editor: https://github.com/Pseudonym-Tim/LitterBox
- Mewtator author guide: https://github.com/dancomstock/mewtator/blob/main/MOD_AUTHOR_GUIDE.md
"""
    with open(os.path.join(mod_path, "README.md"), 'w', encoding='utf-8') as f:
        f.write(readme)

    print(f"Created Mewtator mod scaffold: {mod_path}")
    print(f"  description.json")
    for d in dirs:
        print(f"  {d}/")
    print(f"  README.md")


def cmd_inspect(gon_path: str):
    """Parse and pretty-print a GON file as JSON."""
    data = parse_gon_file(gon_path)
    print(json.dumps(data, indent=2, ensure_ascii=False))


def cmd_diff(original: str, modified: str):
    """Show differences between two GON files."""
    orig = parse_gon_file(original)
    mod = parse_gon_file(modified)

    def _diff(a, b, path=""):
        if type(a) != type(b):
            print(f"  CHANGED {path}: {type(a).__name__} -> {type(b).__name__}")
            return

        if isinstance(a, dict):
            all_keys = set(list(a.keys()) + list(b.keys()))
            for key in sorted(all_keys):
                sub = f"{path}.{key}" if path else key
                if key not in a:
                    print(f"  ADDED   {sub}")
                elif key not in b:
                    print(f"  REMOVED {sub}")
                else:
                    _diff(a[key], b[key], sub)
        elif isinstance(a, list):
            if len(a) != len(b):
                print(f"  CHANGED {path}: list length {len(a)} -> {len(b)}")
            for i in range(min(len(a), len(b))):
                _diff(a[i], b[i], f"{path}[{i}]")
        else:
            if a != b:
                print(f"  CHANGED {path}: {a!r} -> {b!r}")

    _diff(orig, mod)


def cmd_search(unpacked_dir: str, pattern: str):
    """Search for a regex pattern across all text-based game files."""
    extensions = {'.gon', '.txt', '.csv', '.ini', '.data'}
    regex = re.compile(pattern, re.IGNORECASE)
    matches = 0

    for root, dirs, files in os.walk(unpacked_dir):
        for fname in files:
            _, ext = os.path.splitext(fname)
            if ext.lower() not in extensions:
                continue
            fpath = os.path.join(root, fname)
            try:
                with open(fpath, 'r', encoding='utf-8', errors='replace') as f:
                    for line_num, line in enumerate(f, 1):
                        if regex.search(line):
                            rel = os.path.relpath(fpath, unpacked_dir)
                            print(f"  {rel}:{line_num}: {line.rstrip()}")
                            matches += 1
            except Exception:
                pass

    print(f"\n{matches} match(es) found.")


def main():
    if len(sys.argv) < 2:
        print(__doc__)
        sys.exit(1)

    cmd = sys.argv[1].lower()

    if cmd == 'init' and len(sys.argv) >= 3:
        cmd_init(sys.argv[2])
    elif cmd == 'inspect' and len(sys.argv) >= 3:
        cmd_inspect(sys.argv[2])
    elif cmd == 'diff' and len(sys.argv) >= 4:
        cmd_diff(sys.argv[2], sys.argv[3])
    elif cmd == 'search' and len(sys.argv) >= 4:
        cmd_search(sys.argv[2], sys.argv[3])
    else:
        print(__doc__)
        sys.exit(1)


if __name__ == '__main__':
    main()
