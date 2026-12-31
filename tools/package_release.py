#!/usr/bin/env python3
"""
package_release.py -- Build and verify a self-contained Mewtator v1.1+ / v1.2 release zip for ModTheMew v0.11.0.

Layout inside dist/ModTheMew-v<version>-mewtator.zip:
    ModTheMew/
      description.json
      modinfo.gon
      LICENSE
      THIRD_PARTY_IMGUI_LICENSE.txt
      README.txt
      mods/
        ModTheMewBoot.dll     (79 exports: static MinHook + hook chain + TLS RNG + OpenGL Dear ImGui dev overlay + native Flash/SWF player UI bridge + F8 HUD + Script Editor + C-ABI v3 host bridge)
        ModTheMew.dll         (lean NativeAOT C# core: 143-target GameResolver + dual v1.1/v1.2 RTTI Component TypeIDs & offsets + Lua SDK (61 EventBus hooks) + ClassRegistry + combat/campaign/UI hooks + CoreMenuRegistry + 18-op CoreServiceDispatcher)
        e_sqlite3.dll         (preloaded from mods/ by ModTheMewBoot.dll)
      include/
        modthemew_api.h       (C99/C++17 header-only Native Plugin & Host SDK, MTM_API_VERSION = 3)
      docs/
        custom_classes_guide.md    (Universal Custom Class Compatibility & Lua Class SDK Guide)
        community_mod_compat.md    (Community Mod Coexistence & Pre-Hooked Scanner Guide)
        api/
          *.md                     (Generated ModTheMew Lua API Reference pages)
        lua_types/
          mew.lua                  (LuaLS / VS Code EmmyLua type definitions)
      samples/
        native_plugin_c/      (source-only MSVC C plugin sample; zero *.dll / *.obj artifacts)
        native_plugin_csharp/ (source-only .NET 8 NativeAOT C# plugin sample; zero *.dll / *.obj artifacts)
      lua_mods/
        combat_logger/
        custom_class_chronomancer/
        difficulty_rework_demo/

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
DESC_PATH = os.path.join(MOD_DIR, "description.json")
MODINFO_GON_PATH = os.path.join(MOD_DIR, "modinfo.gon")
LICENSE_PATH = os.path.join(REPO_ROOT, "LICENSE")
IMGUI_LICENSE_PATH = os.path.join(REPO_ROOT, "src", "imgui", "LICENSE.txt")
LUA_TYPES_PATH = os.path.join(REPO_ROOT, "docs", "lua_types", "mew.lua")
CUSTOM_CLASSES_DOC_PATH = os.path.join(REPO_ROOT, "docs", "custom_classes_guide.md")
COMMUNITY_COMPAT_DOC_PATH = os.path.join(REPO_ROOT, "docs", "community_mod_compat.md")
API_DOCS_DIR = os.path.join(REPO_ROOT, "docs", "api")
MKDOCS_YML_PATH = os.path.join(REPO_ROOT, "mkdocs.yml")
RTD_YAML_PATH = os.path.join(REPO_ROOT, ".readthedocs.yaml")
API_HEADER_PATH = os.path.join(REPO_ROOT, "include", "modthemew_api.h")
SAMPLES_ROOT = os.path.join(REPO_ROOT, "samples")
BOOT_DLL = os.path.join(REPO_ROOT, "src", "boot", "ModTheMewBoot.dll")
PUBLISH_DIR = os.path.join(REPO_ROOT, "src", "bin", "Release", "net8.0", "win-x64", "publish")
CORE_DLL = os.path.join(PUBLISH_DIR, "ModTheMew.dll")
SQLITE_DLL = os.path.join(PUBLISH_DIR, "e_sqlite3.dll")
DIST_DIR = os.path.join(REPO_ROOT, "dist")

PACKAGED_EXAMPLES = [
    "combat_logger",
    "custom_class_chronomancer",
    "difficulty_rework_demo",
]

DISALLOWED_MP_PREFIXES = (
    "ModTheMew/arenas/",
    "ModTheMew/tools/mp_bridge.py",
    "ModTheMew/docs/coop_guide.md",
    "ModTheMew/docs/multiplayer_host_ecosystem.md",
    "ModTheMew/docs/tournaments_and_raids.md",
    "ModTheMew/docs/prestige_gauntlet_design.md",
    "ModTheMew/docs/re_board_sync_targets.md",
    "ModTheMew/lua_mods/coop_campaign/",
    "ModTheMew/lua_mods/hotseat_vs_rules/",
    "ModTheMew/lua_mods/prestige_gauntlet/",
    "ModTheMew/lua_mods/raid_events/",
    "ModTheMew/lua_mods/retired_roster/",
    "ModTheMew/lua_mods/tournament_arena/",
    "ModTheMew/lua_mods/vs_roster_api/",
    "ModTheMew/lua_mods/vs_turn_guard_demo/",
)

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
    "MTM_EnqueueMainThread",
    "MTM_RegisterTick",
    "MTM_UnregisterTick",
    "MTM_SubscribeEvent",
    "MTM_UnsubscribeEvent",
    "MTM_GetCoreContext",
    "MTM_RegisterMenuAction",
    "MTM_UnregisterMenuAction",
    "MTM_RegisterDevRpcHandler",
    "MTM_UnregisterDevRpcHandler",
    "MTM_CallCoreService",
    "MTM_OverlayIsAvailable",
    "MTM_OverlayUpsertPanel",
    "MTM_OverlaySetPanelVisible",
    "MTM_OverlayIsPanelVisible",
    "MTM_OverlayRemovePanel",
    "MTM_OverlaySetActionCallback",
    "MTM_OverlayShowToast",
    "MTM_SwfIsAvailable",
    "MTM_SwfLoadSwf",
    "MTM_SwfShowConfirm",
    "MTM_SwfRegisterBridge",
    "MTM_SwfSetTextCapture",
    "MTM_SwfLobbyCommand",
    "MTM_UiStart",
    "MTM_UiToggle",
    "MTM_UiScriptToggle",
    "MTM_UiScriptSetVisible",
    "MTM_InstallErrorCapture",
    "MTM_RequestGameQuit",
]

EXPECTED_BOOT_EXPORT_COUNT = 79
EXPECTED_RELEASE_VERSION = "0.11.0"

README_TEXT = """ModTheMew v0.11.0 -- Lua & C-ABI v3 Modding Framework for Mewgenics (v1.0 / v1.1 / v1.2 beta)
==============================================================================================

Dual v1.1 + v1.2 Beta ("Butch Jobs") Compatibility:
  - One build runs across Mewgenics v1.0, v1.1, and v1.2 beta ("Butch Jobs") via
    143 self-healing engine targets, runtime MSVC RTTI Component TypeIDs, dual struct
    offsets (including v1.2's `butchstorage` inventory bucket and Butch quest GON tables),
    61 EventBus hooks, and 79 C-ABI v3 boot exports.

Supported Loaders:
  - Mewtator v1.1.0+ (NexusMods #1, recommended mod manager)
  - Mewgenics v1.0 / v1.1: Mewjector v3.5+ (NexusMods #218, version.dll / MjInit)
  - Mewgenics v1.2+ ("Butch Jobs"): Official `-loaddlls <count> <dll>` + `modinfo.gon`
    (`requires_version [1.0 1.1 1.2]`; zero version.dll proxy; isolate beta saves with `-savefilename`)

Install:
  1. Install this archive through Mewtator v1.1+, OR copy `mods/`
     (ModTheMewBoot.dll, ModTheMew.dll, e_sqlite3.dll) into `<Mewgenics>\\mods\\`
     and `lua_mods/` into `<Mewgenics>\\lua_mods\\`.
     No root MinHook.x64.dll or root e_sqlite3.dll is required.
  2. On Mewgenics v1.0 / v1.1, ensure Mewjector v3.5+ is installed.
     On Mewgenics v1.2+ ("Butch Jobs"), extract `ModTheMew/` into `<Mewgenics>\\mods\\ModTheMew\\`
     and add Steam Launch Options:
       -savefilename v12test -loaddlls 1 "mods/ModTheMew/mods/ModTheMewBoot.dll"
     (or include `-modpaths 1 "mods/ModTheMew"` alongside `-loaddlls`).
     Notes for v1.2+:
       - Mewgenics validates `modinfo.gon` (`requires_version [1.0 1.1 1.2]`, no `#include`)
         in either the DLL's parent or grandparent folder before loading the DLL.
       - Click "Yes" on the mandatory startup "WARNING" confirmation modal to load native DLLs.
       - Place `-savefilename <name>` before `-loaddlls` to keep beta saves isolated from
         your v1.1 `steamcampaign01.sav` slots.
  3. Launch Mewgenics (no `-dev_mode` required):
     - Press F8 in-game to open the ModTheMew Status & Lua Console HUD (click `Script...` to open
       the resizable Pop-Out Multi-Line Lua Script Editor with built-in snippet presets).
  4. Point VS Code LuaLS (`workspace.library`) at `docs/lua_types` for `mew.*` autocomplete,
     read `docs/custom_classes_guide.md` for custom classes and `mew.classes`,
     read `docs/community_mod_compat.md` for coexistence with community DLL mods,
     or build native C/C++/C# plugins against `include/modthemew_api.h` v3 (see `samples/`).
  5. Online multiplayer features (Retired-Cat VS, Co-op, Tournaments, Raids, Prestige Gauntlet)
     are distributed separately in the `ModTheMew-MP` companion plugin built on C-ABI v3.

Included example Lua mods:
  - combat_logger             : Turn, action, tile, and combat EventBus logger
  - custom_class_chronomancer : Opt-in sample Lua custom class (`mew.classes.register`, GON + combat hooks; inactive by default)
  - difficulty_rework_demo    : Opt-in pure-Lua Difficulty / NG+ Rework (enemy swaps, HP/shield/status scaling, rerolls, hotkeys)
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


def verify_zip(
    zip_path: str,
    expect_modinfo: bool = True,
    expect_license: bool = False,
    expect_api_header: bool = True,
    expect_samples: bool = True,
    expect_docs: bool = False,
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
            required.append("ModTheMew/THIRD_PARTY_IMGUI_LICENSE.txt")
        if expect_api_header:
            required.append("ModTheMew/include/modthemew_api.h")
        if expect_docs:
            required.append("ModTheMew/docs/custom_classes_guide.md")
            required.append("ModTheMew/docs/community_mod_compat.md")
            required.append("ModTheMew/docs/api/index.md")
            required.append("ModTheMew/docs/api/events.md")
            required.append("ModTheMew/docs/api/recipes.md")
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

        # Enforce clean single-folder structure, zero root DLLs, zero sample build artifacts, zero migrated MP assets
        for n in sorted(names):
            if not n.startswith("ModTheMew/") or "\\" in n or ".." in n.split("/"):
                raise RuntimeError(f"Invalid archive entry path outside ModTheMew/: {n}")
            for mp_prefix in DISALLOWED_MP_PREFIXES:
                if n == mp_prefix or n.startswith(mp_prefix):
                    raise RuntimeError(f"Disallowed migrated multiplayer asset in core archive: {n}")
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

        desc = json.loads(zf.read("ModTheMew/description.json").decode("utf-8"))
        for key in ("title", "author", "version", "description"):
            if not isinstance(desc.get(key), str) or not desc[key].strip():
                raise RuntimeError(f"description.json missing valid '{key}'")
        if "requirements" in desc and not isinstance(desc["requirements"], list):
            raise RuntimeError("description.json 'requirements' must be a list")

        print(f"Verified archive ({len(names)} entries, {os.path.getsize(zip_path):,} bytes): {zip_path}")


def main() -> int:
    ap = argparse.ArgumentParser(description="Build & verify lean ModTheMew Mewtator v1.1+ / v1.2 release zip")
    ap.add_argument("--build", action="store_true", help="Run deploy.bat --build-only first")
    ap.add_argument("--verify", action="store_true", help="Verify archive contents and JSON manifests")
    args = ap.parse_args()

    if args.build:
        build_binaries()

    required_inputs = [
        DESC_PATH,
        MODINFO_GON_PATH,
        LICENSE_PATH,
        IMGUI_LICENSE_PATH,
        API_HEADER_PATH,
        LUA_TYPES_PATH,
        CUSTOM_CLASSES_DOC_PATH,
        COMMUNITY_COMPAT_DOC_PATH,
        MKDOCS_YML_PATH,
        RTD_YAML_PATH,
        BOOT_DLL,
        CORE_DLL,
        SQLITE_DLL,
    ]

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
        zf.write(IMGUI_LICENSE_PATH, "ModTheMew/THIRD_PARTY_IMGUI_LICENSE.txt")
        zf.writestr("ModTheMew/README.txt", README_TEXT)
        zf.write(BOOT_DLL, "ModTheMew/mods/ModTheMewBoot.dll")
        zf.write(CORE_DLL, "ModTheMew/mods/ModTheMew.dll")
        zf.write(SQLITE_DLL, "ModTheMew/mods/e_sqlite3.dll")
        zf.write(CUSTOM_CLASSES_DOC_PATH, "ModTheMew/docs/custom_classes_guide.md")
        zf.write(COMMUNITY_COMPAT_DOC_PATH, "ModTheMew/docs/community_mod_compat.md")
        zf.write(LUA_TYPES_PATH, "ModTheMew/docs/lua_types/mew.lua")
        if os.path.isdir(API_DOCS_DIR):
            for fname in sorted(os.listdir(API_DOCS_DIR)):
                if fname.lower().endswith(".md"):
                    zf.write(os.path.join(API_DOCS_DIR, fname), f"ModTheMew/docs/api/{fname}")
        zf.write(API_HEADER_PATH, "ModTheMew/include/modthemew_api.h")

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

        # Package lean core example Lua mods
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
        f"Packaged lean ModTheMew v{version} -> {zip_path} ({os.path.getsize(zip_path):,} bytes) "
        "[+LICENSE, modinfo.gon, lua_mods/{combat_logger,custom_class_chronomancer,difficulty_rework_demo}, docs/*, include/modthemew_api.h, samples/*]"
    )
    if args.verify:
        verify_zip(
            zip_path,
            expect_modinfo=True,
            expect_license=True,
            expect_api_header=True,
            expect_samples=True,
            expect_docs=True,
        )
    return 0


if __name__ == "__main__":
    sys.exit(main())
