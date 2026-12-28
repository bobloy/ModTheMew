#!/usr/bin/env python3
"""
package_release.py -- Build and verify a self-contained Mewtator v1.1+ / v1.2 release zip for ModTheMew v0.11.0.

Layout inside dist/ModTheMew-v<version>-mewtator.zip:
    ModTheMew/
      description.json
      modinfo.gon
      LICENSE
      README.txt
      mods/
        ModTheMewBoot.dll     (55 exports: static MinHook + hook chain + TLS RNG + F8 HUD + Script Editor + F9 VS Lobby)
        ModTheMew.dll         (NativeAOT C# core: 124-target GameResolver + Lua SDK + ClassRegistry + combat/campaign/UI hooks + InGameMenu + MatchmakerClient + ArenaMapLoader + BoardSync)
        e_sqlite3.dll         (preloaded from mods/ by ModTheMewBoot.dll)
      arenas/
        arenas.json           (symmetric VS arena preset manifest)
        open_pit.lvl          (LevelResource v2 symmetric 10x10 arena)
        four_pillars.lvl      (LevelResource v2 symmetric 10x10 four-pillar arena)
        twin_bridges.lvl      (LevelResource v2 symmetric 10x10 twin-bridge arena)
      include/
        modthemew_api.h       (C99/C++17 header-only Native Plugin & Host SDK, MTM_API_VERSION = 2)
      docs/
        coop_guide.md              (Player + Third-Party Modder Guide for Open Co-op Campaign)
        custom_classes_guide.md    (Universal Custom Class Compatibility & Lua Class SDK Guide)
        multiplayer_host_ecosystem.md (Open Multi-Protocol Matchmaker & Relay Compatibility Guide)
        tournaments_and_raids.md   (Online Spectator Tournaments & Shared-HP Raid Events Guide)
        prestige_gauntlet_design.md (Opt-In Multiplayer Package & Retired-Cat Prestige Gauntlet Guide)
        lua_types/
          mew.lua                  (LuaLS / VS Code EmmyLua type definitions)
      tools/
        mp_bridge.py          (Zero-dependency multi-protocol TCP-to-WSS bridge for mgmp/CoMeow/etc.)
      samples/
        native_plugin_c/      (source-only MSVC C plugin sample; zero *.dll / *.obj artifacts)
        native_plugin_csharp/ (source-only .NET 8 NativeAOT C# plugin sample; zero *.dll / *.obj artifacts)
      lua_mods/
        combat_logger/
        coop_campaign/
        custom_class_chronomancer/
        hotseat_vs_rules/
        prestige_gauntlet/
        raid_events/
        retired_roster/
        tournament_arena/
        vs_roster_api/
        vs_turn_guard_demo/

Usage:
    python tools/package_release.py [--build] [--verify]
"""

import argparse
import json
import os
import struct
import subprocess
import sys
import zipfile

REPO_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
MOD_DIR = os.path.join(REPO_ROOT, "mod")
ARENAS_DIR = os.path.join(MOD_DIR, "arenas")
DESC_PATH = os.path.join(MOD_DIR, "description.json")
MODINFO_GON_PATH = os.path.join(MOD_DIR, "modinfo.gon")
LICENSE_PATH = os.path.join(REPO_ROOT, "LICENSE")
LUA_TYPES_PATH = os.path.join(REPO_ROOT, "docs", "lua_types", "mew.lua")
COOP_GUIDE_PATH = os.path.join(REPO_ROOT, "docs", "coop_guide.md")
MP_ECOSYSTEM_DOC_PATH = os.path.join(REPO_ROOT, "docs", "multiplayer_host_ecosystem.md")
TOURNAMENTS_RAIDS_DOC_PATH = os.path.join(REPO_ROOT, "docs", "tournaments_and_raids.md")
PRESTIGE_GAUNTLET_DOC_PATH = os.path.join(REPO_ROOT, "docs", "prestige_gauntlet_design.md")
CUSTOM_CLASSES_DOC_PATH = os.path.join(REPO_ROOT, "docs", "custom_classes_guide.md")
COMMUNITY_COMPAT_DOC_PATH = os.path.join(REPO_ROOT, "docs", "community_mod_compat.md")
API_DOCS_DIR = os.path.join(REPO_ROOT, "docs", "api")
MKDOCS_YML_PATH = os.path.join(REPO_ROOT, "mkdocs.yml")
RTD_YAML_PATH = os.path.join(REPO_ROOT, ".readthedocs.yaml")
MP_BRIDGE_TOOL_PATH = os.path.join(REPO_ROOT, "tools", "mp_bridge.py")
API_HEADER_PATH = os.path.join(REPO_ROOT, "include", "modthemew_api.h")
SAMPLES_ROOT = os.path.join(REPO_ROOT, "samples")
BOOT_DLL = os.path.join(REPO_ROOT, "src", "boot", "ModTheMewBoot.dll")
PUBLISH_DIR = os.path.join(REPO_ROOT, "src", "bin", "Release", "net8.0", "win-x64", "publish")
CORE_DLL = os.path.join(PUBLISH_DIR, "ModTheMew.dll")
SQLITE_DLL = os.path.join(PUBLISH_DIR, "e_sqlite3.dll")
DIST_DIR = os.path.join(REPO_ROOT, "dist")

PACKAGED_EXAMPLES = [
    "combat_logger",
    "coop_campaign",
    "custom_class_chronomancer",
    "difficulty_rework_demo",
    "hotseat_vs_rules",
    "prestige_gauntlet",
    "raid_events",
    "retired_roster",
    "tournament_arena",
    "vs_roster_api",
    "vs_turn_guard_demo",
]

ARENA_FILES = [
    "arenas.json",
    "open_pit.lvl",
    "four_pillars.lvl",
    "twin_bridges.lvl",
]

SAMPLE_PROJECTS = {
    "native_plugin_c": ["sample_plugin.c", "build.bat", "README.md"],
    "native_plugin_csharp": ["SamplePluginCSharp.csproj", "Plugin.cs", "build.bat", "README.md"],
}

EXCLUDED_ARTIFACT_EXTS = (".dll", ".obj", ".exp", ".lib", ".pdb", ".exe", ".ilk", ".pyc", ".tmp")
EXCLUDED_DIRS = {"bin", "obj", ".vs", "__pycache__"}

REQUIRED_CORE_EXPORTS = [
    "ModTheMew_Init",
    "MTM_GetApiVersion",
    "MTM_GetSymbolRva",
    "MTM_GetSymbolAddr",
    "MTM_FireCustomEvent",
    "MTM_RegisterNativeFn",
]

REQUIRED_BOOT_EXPORTS = [
    "MjInit",
    "MH_Initialize",
    "MH_Uninitialize",
    "MH_CreateHook",
    "MH_EnableHook",
    "MH_DisableHook",
    "MH_RemoveHook",
    "MTM_GetTlsRngStream",
    "MTM_RegisterCoreBridge",
    "MTM_NotifyCoreReady",
    "MTM_InstallHookRaw",
    "MTM_InstallHookByName",
    "MTM_ResolveTarget",
    "MTM_UiStart",
    "MTM_UiToggle",
    "MTM_UiScriptToggle",
    "MTM_UiScriptSetVisible",
    "MTM_LobbyStart",
    "MTM_LobbyToggle",
    "MTM_LobbySetBanner",
    "MTM_LobbySetRoomCode",
    "MTM_InstallErrorCapture",
    "MTM_RequestGameQuit",
]

EXPECTED_BOOT_EXPORT_COUNT = 55
EXPECTED_RELEASE_VERSION = "0.11.0"

README_TEXT = """ModTheMew v0.11.0 -- Lua & C-ABI Modding SDK and Opt-In Multiplayer Suite for Mewgenics
========================================================================================

Supported Loaders:
  - Mewtator v1.1.0+ (NexusMods #1, recommended mod manager)
  - Mewgenics v1.0 / v1.1: Mewjector v3.5+ (NexusMods #218, version.dll / MjInit)
  - Mewgenics v1.2+: Official `-loaddll` + `modinfo.gon` (`requires_version [1.0 1.1 1.2]`; zero version.dll proxy; optional `-savefilename`)

Install:
  1. Install this archive through Mewtator v1.1+, OR copy `mods/`
     (ModTheMewBoot.dll, ModTheMew.dll, e_sqlite3.dll) into `<Mewgenics>\\mods\\`,
     `arenas/` into `<Mewgenics>\\arenas\\`, and `lua_mods/` into `<Mewgenics>\\lua_mods\\`.
     No root MinHook.x64.dll or root e_sqlite3.dll is required.
  2. On Mewgenics v1.0 / v1.1, ensure Mewjector v3.5+ is installed.
     On Mewgenics v1.2+, pass `-modpaths "mods/ModTheMew" -loaddll "mods/ModTheMew/mods/ModTheMewBoot.dll"`.
  3. Launch Mewgenics (no `-dev_mode` required!):
     - Click `GAUNTLET / MP` directly in your House (next to End Day) or `VERSUS / CO-OP` on the
       Title Screen / House Pause Menu to enter a clean save-isolated arena, and click `LEAVE VS MATCH`
       in Pause to return cleanly.
     - Press F8 in-game to open the ModTheMew Status & Lua Console HUD (click `Script...` to open
       the resizable Pop-Out Multi-Line Lua Script Editor with built-in snippet presets).
     - Press F9 (or click `VS Lobby` in F8) to open the Retired-Cat VS Draft & Online Matchmaking Lobby
       (Hotseat, Quick Match, 4-char Room Code Create/Join, symmetric arenas `open_pit`, `four_pillars`, `twin_bridges`).
  4. Point VS Code LuaLS (`workspace.library`) at `docs/lua_types` for `mew.*` autocomplete,
     read `docs/prestige_gauntlet_design.md` for the Opt-In Multiplayer Hub & Retired-Cat Prestige Gauntlet,
     read `docs/tournaments_and_raids.md` for Online Spectator Tournaments & Shared-HP Raid Events on https://mp.mewvoice.com,
     read `docs/coop_guide.md` for 2-4 player Co-op Campaign & `COOP_MOD_SYNC` integration,
     read `docs/multiplayer_host_ecosystem.md` (and `tools/mp_bridge.py`) for zero-port-forward
     multi-protocol relay bridging (`mgmp`, `comeow`, etc.), or build native C/C++/C# plugins
     against `include/modthemew_api.h` (see `samples/`).

Included Lua packages (opt-in modular multiplayer & modding suite):
  - difficulty_rework_demo    : Opt-in pure-Lua Difficulty / NG+ Rework (enemy swaps, HP/shield/status scaling, rerolls, hotkeys; zero C++ DLL)
  - custom_class_chronomancer : Opt-in sample Lua custom class (`mew.classes.register`, GON + combat hooks; inactive by default)
  - prestige_gauntlet         : Opt-In Multiplayer Hub + 5-Stage Elite Four Retired-Cat Prestige Gauntlet & safe breeding upgrades
  - raid_events        : Slay-the-Spire-style Shared-HP Raid Boss Events (boss presets, phase shifts, cross-squad buffs)
  - tournament_arena   : Online Spectator Tournaments, seasonal rulesets, 4v4 brackets & 1v1 Draft VS
  - coop_campaign      : Open-source 2-4p Co-op Campaign (Shared/Separate-House, TCP + Steam P2P, COOP_MOD_SYNC)
  - vs_roster_api      : Shared retired-cat eligibility, mod.config prefs, squad inspector, pick/ban draft
  - hotseat_vs_rules   : Symmetric Retired-Cat VS ruleset (Human P1/P2, MTMA action sync, BoardSync recovery)
  - combat_logger      : Turn, action, tile, facing, and RNG hash logger
  - retired_roster     : Local SQLite retired-cat roster summary API
  - vs_turn_guard_demo : Prefix/postfix action cancellation example
"""


def read_pe_exports(path: str) -> list[str]:
    data = open(path, "rb").read()
    if len(data) < 0x100 or data[:2] != b"MZ":
        raise ValueError(f"Not MZ: {path}")
    e_lfanew = struct.unpack_from("<I", data, 0x3C)[0]
    if data[e_lfanew:e_lfanew + 4] != b"PE\0\0":
        raise ValueError(f"Not PE: {path}")
    num_sec = struct.unpack_from("<H", data, e_lfanew + 6)[0]
    opt_size = struct.unpack_from("<H", data, e_lfanew + 20)[0]
    opt_off = e_lfanew + 24
    if struct.unpack_from("<H", data, opt_off)[0] != 0x20B:
        raise ValueError(f"Not PE32+: {path}")
    exp_rva, _ = struct.unpack_from("<II", data, opt_off + 112)
    sec_off = opt_off + opt_size
    sections = []
    for i in range(num_sec):
        s = sec_off + i * 40
        vsz, va, rsz, rp = struct.unpack_from("<IIII", data, s + 8)
        sections.append((va, max(vsz, rsz), rp))

    def rva_to_off(rva: int) -> int:
        for va, sz, rp in sections:
            if va <= rva < va + sz:
                return rp + (rva - va)
        raise ValueError(f"Unmapped RVA 0x{rva:X}")

    exp_off = rva_to_off(exp_rva)
    num_names = struct.unpack_from("<I", data, exp_off + 24)[0]
    names_rva = struct.unpack_from("<I", data, exp_off + 32)[0]
    names_off = rva_to_off(names_rva)
    out = []
    for i in range(num_names):
        nrva = struct.unpack_from("<I", data, names_off + i * 4)[0]
        noff = rva_to_off(nrva)
        end = data.index(b"\0", noff)
        out.append(data[noff:end].decode("ascii"))
    return out


def verify_exports(dll_path: str, required: list[str], min_count: int = 0) -> None:
    exps = read_pe_exports(dll_path)
    missing = [e for e in required if e not in exps]
    if missing:
        raise RuntimeError(f"{os.path.basename(dll_path)} missing exports: {missing}")
    if min_count > 0 and len(exps) < min_count:
        raise RuntimeError(
            f"{os.path.basename(dll_path)} has {len(exps)} exports, expected >= {min_count}"
        )


def build_binaries() -> None:
    cmd = ["cmd", "/c", "cd /d src && deploy.bat --build-only"]
    res = subprocess.run(cmd, cwd=REPO_ROOT)
    if res.returncode != 0:
        raise RuntimeError(f"Build failed with exit code {res.returncode}")


def _validate_lvl_bytes(raw: bytes, entry_name: str) -> None:
    if len(raw) < 44:
        raise RuntimeError(f"Truncated .lvl entry in archive ({len(raw)} B): {entry_name}")
    ver, w, h, nlayers, nspawns, _cx, _cy, _cw, _ch = struct.unpack_from("<9i", raw, 0)
    if ver not in (1, 2) or w <= 0 or h <= 0 or nlayers <= 0 or nspawns < 0:
        raise RuntimeError(
            f"Invalid LevelResource header in {entry_name}: ver={ver}, size={w}x{h}, layers={nlayers}, spawns={nspawns}"
        )
    footer = struct.unpack_from("<i", raw, len(raw) - 4)[0]
    if footer != 0:
        raise RuntimeError(f"Invalid .lvl EOF sentinel 0x{footer & 0xFFFFFFFF:08X} in {entry_name}")


def verify_zip(
    zip_path: str,
    expect_modinfo: bool = True,
    expect_license: bool = False,
    expect_api_header: bool = True,
    expect_samples: bool = True,
    expect_arenas: bool = False,
    expect_coop_guide: bool = False,
    expect_mp_bridge: bool = False,
) -> None:
    with zipfile.ZipFile(zip_path, "r") as zf:
        names = set(zf.namelist())
        bad = zf.testzip()
        if bad is not None:
            raise RuntimeError(f"Corrupt zip member: {bad}")

        required = [
            "ModTheMew/description.json",
            "ModTheMew/README.txt",
            "ModTheMew/mods/ModTheMewBoot.dll",
            "ModTheMew/mods/ModTheMew.dll",
            "ModTheMew/mods/e_sqlite3.dll",
            "ModTheMew/docs/lua_types/mew.lua",
        ]
        if expect_modinfo:
            required.append("ModTheMew/modinfo.gon")
        if expect_license:
            required.append("ModTheMew/LICENSE")
        if expect_api_header:
            required.append("ModTheMew/include/modthemew_api.h")
        if expect_coop_guide:
            required.append("ModTheMew/docs/coop_guide.md")
            required.append("ModTheMew/lua_mods/coop_campaign/protocol.lua")
            required.append("ModTheMew/docs/tournaments_and_raids.md")
            required.append("ModTheMew/lua_mods/raid_events/protocol.lua")
            required.append("ModTheMew/docs/prestige_gauntlet_design.md")
            required.append("ModTheMew/docs/custom_classes_guide.md")
            required.append("ModTheMew/docs/community_mod_compat.md")
            required.append("ModTheMew/docs/api/index.md")
            required.append("ModTheMew/docs/api/events.md")
            required.append("ModTheMew/docs/api/recipes.md")
            required.append("ModTheMew/lua_mods/prestige_gauntlet/protocol.lua")
        if expect_mp_bridge:
            required.append("ModTheMew/docs/multiplayer_host_ecosystem.md")
            required.append("ModTheMew/tools/mp_bridge.py")
        if expect_arenas:
            for af in ARENA_FILES:
                required.append(f"ModTheMew/arenas/{af}")
        if expect_samples:
            for sample_dir, req_files in SAMPLE_PROJECTS.items():
                for rf in req_files:
                    required.append(f"ModTheMew/samples/{sample_dir}/{rf}")
        for ex in PACKAGED_EXAMPLES:
            required.append(f"ModTheMew/lua_mods/{ex}/mod.json")
            required.append(f"ModTheMew/lua_mods/{ex}/init.lua")

        missing = [r for r in required if r not in names]
        if missing:
            raise RuntimeError(f"Release zip missing required files: {missing}")

        # Enforce clean single-folder structure, zero root DLLs, and zero sample build artifacts
        for n in sorted(names):
            if not n.startswith("ModTheMew/") or "\\" in n or ".." in n.split("/"):
                raise RuntimeError(f"Invalid archive entry path outside ModTheMew/: {n}")
            lower = n.lower()
            if lower.endswith(".dll") and not n.startswith("ModTheMew/mods/"):
                raise RuntimeError(f"Disallowed root or non-mods/ DLL in archive: {n}")
            if lower.endswith((".obj", ".exp", ".lib", ".pdb", ".ilk", ".pyc")):
                raise RuntimeError(f"Disallowed build artifact in archive: {n}")
            if n.startswith("ModTheMew/samples/") and lower.endswith(EXCLUDED_ARTIFACT_EXTS):
                raise RuntimeError(f"Disallowed binary artifact inside samples/: {n}")
            info = zf.getinfo(n)
            if info.file_size == 0 and not n.endswith("/"):
                raise RuntimeError(f"Empty file in archive: {n}")
            if lower.endswith(".json"):
                json.loads(zf.read(n).decode("utf-8"))
            elif lower.endswith(".lvl"):
                _validate_lvl_bytes(zf.read(n), n)

        desc = json.loads(zf.read("ModTheMew/description.json").decode("utf-8"))
        for key in ("title", "author", "version", "description"):
            if not isinstance(desc.get(key), str) or not desc[key].strip():
                raise RuntimeError(f"description.json missing valid '{key}'")
        if "requirements" in desc and not isinstance(desc["requirements"], list):
            raise RuntimeError("description.json 'requirements' must be a list")

        print(f"Verified archive ({len(names)} entries, {os.path.getsize(zip_path):,} bytes): {zip_path}")


def main() -> int:
    ap = argparse.ArgumentParser(description="Build & verify ModTheMew Mewtator v1.1+ / v1.2 release zip")
    ap.add_argument("--build", action="store_true", help="Run deploy.bat --build-only first")
    ap.add_argument("--verify", action="store_true", help="Verify archive contents and JSON/LVL manifests")
    args = ap.parse_args()

    if args.build:
        build_binaries()

    required_inputs = [
        DESC_PATH,
        MODINFO_GON_PATH,
        LICENSE_PATH,
        API_HEADER_PATH,
        LUA_TYPES_PATH,
        COOP_GUIDE_PATH,
        MP_ECOSYSTEM_DOC_PATH,
        TOURNAMENTS_RAIDS_DOC_PATH,
        PRESTIGE_GAUNTLET_DOC_PATH,
        CUSTOM_CLASSES_DOC_PATH,
        COMMUNITY_COMPAT_DOC_PATH,
        MKDOCS_YML_PATH,
        RTD_YAML_PATH,
        MP_BRIDGE_TOOL_PATH,
        BOOT_DLL,
        CORE_DLL,
        SQLITE_DLL,
    ]
    for af in ARENA_FILES:
        required_inputs.append(os.path.join(ARENAS_DIR, af))

    for p in required_inputs:
        if not os.path.isfile(p):
            print(f"ERROR: Required input missing: {p}", file=sys.stderr)
            return 2

    verify_exports(BOOT_DLL, REQUIRED_BOOT_EXPORTS, min_count=EXPECTED_BOOT_EXPORT_COUNT)
    verify_exports(CORE_DLL, REQUIRED_CORE_EXPORTS)

    meta = json.loads(open(DESC_PATH, encoding="utf-8").read())
    version = meta.get("version", "0.0.0")
    if version != EXPECTED_RELEASE_VERSION:
        print(
            f"ERROR: description.json version is {version!r}, expected {EXPECTED_RELEASE_VERSION!r}",
            file=sys.stderr,
        )
        return 2
    modinfo_text = open(MODINFO_GON_PATH, encoding="utf-8").read()
    if f'version "{EXPECTED_RELEASE_VERSION}"' not in modinfo_text or "1.2" not in modinfo_text:
        print(
            f"ERROR: modinfo.gon missing version \"{EXPECTED_RELEASE_VERSION}\" or 1.2 compatibility",
            file=sys.stderr,
        )
        return 2
    os.makedirs(DIST_DIR, exist_ok=True)
    zip_path = os.path.join(DIST_DIR, f"ModTheMew-v{version}-mewtator.zip")

    with zipfile.ZipFile(zip_path, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=9) as zf:
        zf.write(DESC_PATH, "ModTheMew/description.json")
        zf.write(MODINFO_GON_PATH, "ModTheMew/modinfo.gon")
        zf.write(LICENSE_PATH, "ModTheMew/LICENSE")
        zf.writestr("ModTheMew/README.txt", README_TEXT)
        zf.write(BOOT_DLL, "ModTheMew/mods/ModTheMewBoot.dll")
        zf.write(CORE_DLL, "ModTheMew/mods/ModTheMew.dll")
        zf.write(SQLITE_DLL, "ModTheMew/mods/e_sqlite3.dll")
        zf.write(COOP_GUIDE_PATH, "ModTheMew/docs/coop_guide.md")
        zf.write(MP_ECOSYSTEM_DOC_PATH, "ModTheMew/docs/multiplayer_host_ecosystem.md")
        zf.write(TOURNAMENTS_RAIDS_DOC_PATH, "ModTheMew/docs/tournaments_and_raids.md")
        zf.write(PRESTIGE_GAUNTLET_DOC_PATH, "ModTheMew/docs/prestige_gauntlet_design.md")
        zf.write(CUSTOM_CLASSES_DOC_PATH, "ModTheMew/docs/custom_classes_guide.md")
        zf.write(COMMUNITY_COMPAT_DOC_PATH, "ModTheMew/docs/community_mod_compat.md")
        zf.write(LUA_TYPES_PATH, "ModTheMew/docs/lua_types/mew.lua")
        if os.path.isdir(API_DOCS_DIR):
            for fname in sorted(os.listdir(API_DOCS_DIR)):
                if fname.lower().endswith(".md"):
                    zf.write(os.path.join(API_DOCS_DIR, fname), f"ModTheMew/docs/api/{fname}")
        zf.write(MP_BRIDGE_TOOL_PATH, "ModTheMew/tools/mp_bridge.py")
        zf.write(API_HEADER_PATH, "ModTheMew/include/modthemew_api.h")

        # Package symmetric VS arenas (arenas.json + LevelResource v2 *.lvl maps)
        for root, dirs, files in os.walk(ARENAS_DIR):
            dirs[:] = sorted(d for d in dirs if d not in EXCLUDED_DIRS and not d.startswith("."))
            for fname in sorted(files):
                if fname.lower().endswith(EXCLUDED_ARTIFACT_EXTS):
                    continue
                full = os.path.join(root, fname)
                rel = os.path.relpath(full, ARENAS_DIR).replace("\\", "/")
                zf.write(full, f"ModTheMew/arenas/{rel}")

        # Package C & NativeAOT C# sample plugin sources (filtering out *.dll, *.obj, bin/, obj/, etc.)
        for sample_name, req_files in SAMPLE_PROJECTS.items():
            s_dir = os.path.join(SAMPLES_ROOT, sample_name)
            if not os.path.isdir(s_dir):
                raise RuntimeError(f"Missing sample project directory: {s_dir}")
            for req in req_files:
                if not os.path.isfile(os.path.join(s_dir, req)):
                    raise RuntimeError(f"Missing required sample file: {os.path.join(s_dir, req)}")
            for root, dirs, files in os.walk(s_dir):
                dirs[:] = sorted(d for d in dirs if d not in EXCLUDED_DIRS and not d.startswith("."))
                for fname in sorted(files):
                    if fname.lower().endswith(EXCLUDED_ARTIFACT_EXTS):
                        continue
                    full = os.path.join(root, fname)
                    rel = os.path.relpath(full, SAMPLES_ROOT).replace("\\", "/")
                    zf.write(full, f"ModTheMew/samples/{rel}")

        # Package Lua mods (including multi-file coop_campaign/init.lua + protocol.lua)
        lua_root = os.path.join(MOD_DIR, "lua_mods")
        for ex in PACKAGED_EXAMPLES:
            ex_dir = os.path.join(lua_root, ex)
            if not os.path.isdir(ex_dir):
                raise RuntimeError(f"Missing packaged example mod folder: {ex_dir}")
            for root, dirs, files in os.walk(ex_dir):
                dirs[:] = sorted(d for d in dirs if d not in EXCLUDED_DIRS and not d.startswith("."))
                for fname in sorted(files):
                    if fname.lower().endswith(EXCLUDED_ARTIFACT_EXTS) or fname.lower() == "config.json":
                        continue
                    full = os.path.join(root, fname)
                    rel = os.path.relpath(full, lua_root).replace("\\", "/")
                    zf.write(full, f"ModTheMew/lua_mods/{rel}")

    print(
        f"Packaged ModTheMew v{version} -> {zip_path} ({os.path.getsize(zip_path):,} bytes) "
        "[+LICENSE, modinfo.gon, arenas/*.lvl, lua_mods/{prestige_gauntlet,raid_events,tournament_arena,coop_campaign}, docs/*, tools/mp_bridge.py, include/modthemew_api.h, samples/*]"
    )
    if args.verify:
        verify_zip(
            zip_path,
            expect_modinfo=True,
            expect_license=True,
            expect_api_header=True,
            expect_samples=True,
            expect_arenas=True,
            expect_coop_guide=True,
            expect_mp_bridge=True,
        )
    return 0


if __name__ == "__main__":
    sys.exit(main())
