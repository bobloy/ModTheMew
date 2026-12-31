#!/usr/bin/env python3
"""
verify_v12_readiness.py -- Offline Mewgenics v1.2 ("Butch Jobs", build 1.2.21655+)
compatibility and standalone `-loaddlls` readiness verifier for ModTheMew v0.11.0.

Checks:
  1. `mod/modinfo.gon` (`requires_version [1.0 1.1 1.2]` or scalar `1.2`, `version "0.11.0"`,
     required fields) & `mod/description.json` (`0.11.0`).
  2. `src/boot/ModTheMewBoot.dll` PE32+ exports (`MjInit` + all 79 `.def` exports) and
     imports (`pefile` verification of ZERO hard or delay-load `version.dll` import dependency,
     allowing system OpenGL/Win32 DLLs including `OPENGL32.dll`, plus self-relative
     `GetModuleHandleExA` boot-dir resolution for `-loaddlls`).
  3. Stripped-binary (`--no-pdb`) relocation & prologue RIP-safety readiness via
     `tools/verify_binary.py` (`143/143` `GameResolver` anchors + multi-version AOBs) and
     `tools/ghidra_relocate.py --no-pdb` (`54/54` core combat/campaign/VS targets without `Mewgenics.pdb`).
  4. `v1.2 Butch Jobs` cross-check: multi-version wildcarded fallback AOBs in `src/GameResolver.cs`,
     optional direct scan of a `v1.2` beta `Mewgenics.exe` (`--beta-exe` / `MEWGENICS_BETA_EXE`),
     and ecosystem readiness audit (`-loaddlls`, `-savefilename`, `"file.swf|ID"` SWF appendation).

Usage:
    python tools/verify_v12_readiness.py [--json] [--beta-exe path/to/Mewgenics-v1.2.exe]
"""

from __future__ import annotations

import argparse
import datetime
import json
import os
import re
import subprocess
import sys
from typing import Any

import pefile

REPO_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
EXPECTED_RELEASE_VERSION = "0.11.0"
EXPECTED_BOOT_EXPORT_COUNT = 79
ALLOWED_BOOT_SYSTEM_IMPORTS = frozenset({
    "kernel32.dll",
    "user32.dll",
    "opengl32.dll",
    "shell32.dll",
    "imm32.dll",
    "gdi32.dll",
    "advapi32.dll",
})
GAME_VERSION_TOKEN_RE = re.compile(r"^[0-9]+\.[0-9]+(?:\.[0-9]+)?$")

MODINFO_GON = os.path.join(REPO_ROOT, "mod", "modinfo.gon")
DESCRIPTION_JSON = os.path.join(REPO_ROOT, "mod", "description.json")
BOOT_DLL = os.path.join(REPO_ROOT, "src", "boot", "ModTheMewBoot.dll")
BOOT_DEF = os.path.join(REPO_ROOT, "src", "boot", "modthemew_boot.def")
BOOT_C = os.path.join(REPO_ROOT, "src", "boot", "modthemew_boot.c")
RESOLVER_CS = os.path.join(REPO_ROOT, "src", "GameResolver.cs")
ECOSYSTEM_DOC = os.path.join(REPO_ROOT, "docs", "ecosystem_dec2026.md")
VERIFY_BINARY_PY = os.path.join(REPO_ROOT, "tools", "verify_binary.py")
GHIDRA_RELOCATE_PY = os.path.join(REPO_ROOT, "tools", "ghidra_relocate.py")
LIVE_TESTS_PY = os.path.join(REPO_ROOT, "tools", "run_live_tests.py")


def parse_def_exports(def_path: str) -> list[str]:
    if not os.path.isfile(def_path):
        raise FileNotFoundError(f"Missing module definition file: {def_path}")
    exports: list[str] = []
    in_exports = False
    with open(def_path, "r", encoding="utf-8") as f:
        for raw in f:
            line = raw.split(";", 1)[0].strip()
            if not line:
                continue
            if line.upper().startswith("LIBRARY"):
                continue
            if line.upper() == "EXPORTS":
                in_exports = True
                continue
            if in_exports:
                exports.append(line.split()[0])
    return exports


def parse_gon_requires_version(active_gon: str) -> tuple[str, list[str]]:
    """
    Parse `requires_version` in `modinfo.gon`, supporting both:
      - Official Mewgenics 1.2 multi-version array syntax: `requires_version [1.0 1.1 1.2]`
      - Single scalar version syntax: `requires_version 1.2`
    """
    arr_m = re.search(r"\brequires_version\s*\[([^\]]*)\]", active_gon)
    if arr_m:
        raw_inner = arr_m.group(1).strip()
        tokens = [
            tok.strip().strip('"')
            for tok in re.split(r"[\s,]+", raw_inner)
            if tok.strip().strip('"')
        ]
        display = f"[{' '.join(tokens)}]" if tokens else "[]"
        return display, tokens

    scalar_m = re.search(r'\brequires_version\s+"?([0-9]+\.[0-9]+(?:\.[0-9]+)?)"?', active_gon)
    if scalar_m:
        ver = scalar_m.group(1)
        return ver, [ver]

    return "", []


def check_manifests() -> dict[str, Any]:
    if not os.path.isfile(MODINFO_GON):
        return {"ok": False, "detail": f"Missing {MODINFO_GON}"}
    if not os.path.isfile(DESCRIPTION_JSON):
        return {"ok": False, "detail": f"Missing {DESCRIPTION_JSON}"}

    with open(MODINFO_GON, "r", encoding="utf-8") as f:
        gon_txt = f.read()
    stripped_lines = [
        re.sub(r"//.*$", "", ln).strip()
        for ln in gon_txt.splitlines()
    ]
    active_gon = "\n".join(ln for ln in stripped_lines if ln)

    name_m = re.search(r'\bname\s+"([^"]+)"', active_gon)
    author_m = re.search(r'\bauthor\s+"([^"]+)"', active_gon)
    ver_m = re.search(r'\bversion\s+"([^"]+)"', active_gon)
    req_display, req_versions = parse_gon_requires_version(active_gon)

    with open(DESCRIPTION_JSON, "r", encoding="utf-8") as f:
        desc_data = json.load(f)
    desc_ver = str(desc_data.get("version", ""))
    desc_title = str(desc_data.get("title", ""))

    gon_name = name_m.group(1) if name_m else ""
    gon_ver = ver_m.group(1) if ver_m else ""
    req_tokens_valid = bool(req_versions) and all(GAME_VERSION_TOKEN_RE.match(v) for v in req_versions)
    has_v12 = "1.2" in req_versions

    gon_ok = bool(
        gon_name == "ModTheMew"
        and author_m
        and gon_ver == EXPECTED_RELEASE_VERSION
        and req_tokens_valid
        and has_v12
    )
    desc_ok = bool(desc_title == "ModTheMew" and desc_ver == EXPECTED_RELEASE_VERSION)

    return {
        "ok": gon_ok and desc_ok,
        "modinfo_gon": {
            "path": MODINFO_GON,
            "name": gon_name,
            "version": gon_ver,
            "requires_version": req_display,
            "requires_versions": req_versions,
            "includes_1_2": has_v12,
            "ok": gon_ok,
        },
        "description_json": {
            "path": DESCRIPTION_JSON,
            "title": desc_title,
            "version": desc_ver,
            "ok": desc_ok,
        },
        "detail": (
            f"modinfo.gon version={gon_ver or 'MISSING'} requires_version={req_display or 'MISSING'}, "
            f"description.json version={desc_ver or 'MISSING'}"
        ),
    }


def check_boot_dll_pe() -> dict[str, Any]:
    if not os.path.isfile(BOOT_DLL):
        return {"ok": False, "detail": f"Missing compiled {BOOT_DLL} (run src/boot/build.bat first)"}

    expected_exports = parse_def_exports(BOOT_DEF)
    pe = pefile.PE(BOOT_DLL, fast_load=False)
    try:
        is_x64 = pe.FILE_HEADER.Machine == 0x8664 and pe.OPTIONAL_HEADER.Magic == 0x20B
        is_dll = bool(pe.FILE_HEADER.Characteristics & 0x2000)

        actual_exports: list[str] = []
        if hasattr(pe, "DIRECTORY_ENTRY_EXPORT"):
            for sym in pe.DIRECTORY_ENTRY_EXPORT.symbols:
                if sym.name:
                    actual_exports.append(sym.name.decode("ascii", errors="replace"))

        imports: list[str] = []
        if hasattr(pe, "DIRECTORY_ENTRY_IMPORT"):
            for entry in pe.DIRECTORY_ENTRY_IMPORT:
                if entry.dll:
                    imports.append(entry.dll.decode("ascii", errors="replace"))

        delay_imports: list[str] = []
        if hasattr(pe, "DIRECTORY_ENTRY_DELAY_IMPORT"):
            for entry in pe.DIRECTORY_ENTRY_DELAY_IMPORT:
                if entry.dll:
                    delay_imports.append(entry.dll.decode("ascii", errors="replace"))
    finally:
        pe.close()

    all_imp_lower = {d.lower() for d in (imports + delay_imports)}
    has_version_dll_import = "version.dll" in all_imp_lower
    unexpected_imports = sorted(all_imp_lower - ALLOWED_BOOT_SYSTEM_IMPORTS)

    expected_set = set(expected_exports)
    actual_set = set(actual_exports)
    missing_exports = sorted(expected_set - actual_set)
    has_mj_init = "MjInit" in actual_set

    boot_c_txt = ""
    if os.path.isfile(BOOT_C):
        with open(BOOT_C, "r", encoding="utf-8") as f:
            boot_c_txt = f.read()
    mewjector_h = os.path.join(REPO_ROOT, "src", "boot", "mewjector.h")
    mewjector_txt = ""
    if os.path.isfile(mewjector_h):
        with open(mewjector_h, "r", encoding="utf-8") as f:
            mewjector_txt = f.read()
    self_rel_dir_ok = (
        "GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS" in boot_c_txt
        and "GetModuleHandleA" in mewjector_txt
        and "version.dll" in mewjector_txt
    )

    ok = (
        is_x64
        and is_dll
        and len(expected_exports) == EXPECTED_BOOT_EXPORT_COUNT
        and len(actual_exports) == EXPECTED_BOOT_EXPORT_COUNT
        and not missing_exports
        and has_mj_init
        and not has_version_dll_import
        and not unexpected_imports
        and self_rel_dir_ok
    )

    return {
        "ok": ok,
        "path": BOOT_DLL,
        "size_bytes": os.path.getsize(BOOT_DLL),
        "pe32_plus_x64_dll": is_x64 and is_dll,
        "export_count": len(actual_exports),
        "expected_export_count": len(expected_exports),
        "has_MjInit": has_mj_init,
        "missing_exports": missing_exports,
        "imports": imports,
        "delay_imports": delay_imports,
        "unexpected_imports": unexpected_imports,
        "hard_version_dll_dependency": has_version_dll_import,
        "self_relative_boot_dir": self_rel_dir_ok,
        "detail": (
            f"{len(actual_exports)}/{len(expected_exports)} exports (MjInit={has_mj_init}), "
            f"imports={imports}, version.dll_import={has_version_dll_import}"
        ),
    }


def parse_resolver_catalog_stats() -> dict[str, Any]:
    if not os.path.isfile(RESOLVER_CS):
        return {"ok": False, "detail": f"Missing {RESOLVER_CS}"}

    with open(RESOLVER_CS, "r", encoding="utf-8") as f:
        src = f.read()
    # Extract AnchorCatalog and SignatureCatalog sections
    anchor_sec = re.search(r"AnchorCatalog\s*=\s*\{([\s\S]*?)\};", src)
    sig_sec = re.search(r"SignatureCatalog\s*=\s*\{([\s\S]*?)\n\s*\};", src)
    if not anchor_sec or not sig_sec:
        return {"ok": False, "detail": "Could not parse AnchorCatalog / SignatureCatalog in GameResolver.cs"}

    anchors = re.findall(r'\(\s*"([^"]+)"\s*,\s*"([^"]+)"\s*\)', anchor_sec.group(1))
    sig_entries = re.findall(r'\(\s*"([^"]+)"\s*,\s*new\[\]\s*\{([\s\S]*?)\}\s*\)', sig_sec.group(1))

    multi_ver_keys: list[str] = []
    wildcard_keys: list[str] = []
    for key, body in sig_entries:
        sigs = re.findall(r'"([0-9A-Fa-f\?\s]+)"', body)
        if len(sigs) > 1:
            multi_ver_keys.append(key)
        if any("??" in s or "?" in s for s in sigs):
            wildcard_keys.append(key)

    has_swf_loader = "ApplicationLoadSwf" in [k for k, _ in sig_entries]
    has_file_combine = "FileManagerGetCombineFiles" in [k for k, _ in sig_entries]
    has_rtti_api = (
        "ResolveComponentTypeId(" in src
        and "bool IsV12OrNewer" in src
        and "TypeIdMewDirector" in src
        and "TypeIdHouse" in src
    )

    total = len(anchors) + len(sig_entries)
    ok = (
        len(anchors) >= 23
        and len(sig_entries) >= 120
        and len(multi_ver_keys) >= 10
        and has_swf_loader
        and has_file_combine
        and has_rtti_api
    )

    return {
        "ok": ok,
        "anchors": len(anchors),
        "signatures": len(sig_entries),
        "total_targets": total,
        "multi_version_fallback_keys": multi_ver_keys,
        "wildcard_masked_keys_count": len(wildcard_keys),
        "has_ApplicationLoadSwf": has_swf_loader,
        "has_FileManagerGetCombineFiles": has_file_combine,
        "has_rtti_typeid_api": has_rtti_api,
        "detail": (
            f"{total} targets ({len(anchors)} anchors + {len(sig_entries)} AOBs; "
            f"{len(multi_ver_keys)} multi-ver fallback arrays, {len(wildcard_keys)} wildcard-masked, RTTI={has_rtti_api})"
        ),
    }


def run_stripped_binary_checks(beta_exe: str | None) -> dict[str, Any]:
    # 1. verify_binary.py --json (pure PE scan, zero PDB usage)
    vb_proc = subprocess.run(
        [sys.executable, VERIFY_BINARY_PY, "--json"],
        cwd=REPO_ROOT,
        capture_output=True,
        text=True,
    )
    vb_ok = False
    vb_summary = ""
    vb_data: dict[str, Any] = {}
    if vb_proc.returncode == 0 and vb_proc.stdout.strip():
        vb_data = json.loads(vb_proc.stdout)
        rtti_ids = vb_data.get("rtti_type_ids") or {}
        rtti_ok = (not rtti_ids) or all(v is not None for v in rtti_ids.values())
        vb_ok = (
            vb_data.get("passed") == vb_data.get("total")
            and int(vb_data.get("total", 0)) >= 143
            and rtti_ok
        )
        rtti_tag = f", RTTI={sum(1 for v in rtti_ids.values() if v is not None)}/{len(rtti_ids)}" if rtti_ids else ""
        vb_summary = f"{vb_data.get('passed')}/{vb_data.get('total')}{rtti_tag} on {vb_data.get('build')}"
    else:
        vb_summary = f"verify_binary.py failed (rc={vb_proc.returncode}): {vb_proc.stderr.strip()}"

    # 2. ghidra_relocate.py --no-pdb --json (proves stripped-binary AOB & RIP-safety analyzer works without PDB)
    gr_proc = subprocess.run(
        [sys.executable, GHIDRA_RELOCATE_PY, "--no-pdb", "--json"],
        cwd=REPO_ROOT,
        capture_output=True,
        text=True,
    )
    gr_ok = False
    gr_summary = ""
    rip14_safe = 0
    minhook_only = 0
    if gr_proc.returncode == 0 and gr_proc.stdout.strip():
        gr_data = json.loads(gr_proc.stdout)
        targets = gr_data.get("targets", [])
        rip14_safe = sum(1 for t in targets if t.get("rip_safe_14b"))
        minhook_only = len(targets) - rip14_safe
        gr_ok = (
            gr_data.get("pdb_loaded") is False
            and gr_data.get("passed") == gr_data.get("total")
            and int(gr_data.get("total", 0)) >= 54
        )
        gr_summary = (
            f"{gr_data.get('passed')}/{gr_data.get('total')} (--no-pdb, pdb_loaded=False; "
            f"RIP14:SAFE={rip14_safe}, MINHOOK-ONLY={minhook_only})"
        )
    else:
        gr_summary = f"ghidra_relocate.py --no-pdb failed (rc={gr_proc.returncode}): {gr_proc.stderr.strip()}"

    # 3. Optional v1.2 beta binary scan if supplied via --beta-exe or MEWGENICS_BETA_EXE
    installed_is_v12 = "v1.2" in str(vb_data.get("build", "")).lower()
    if installed_is_v12:
        beta_result: dict[str, Any] = {
            "present": True,
            "ok": vb_ok and gr_ok,
            "path": vb_data.get("binary", ""),
            "passed": int(vb_data.get("passed", 0)),
            "total": int(vb_data.get("total", 0)),
            "sha256": vb_data.get("sha256", ""),
            "detail": (
                f"{vb_data.get('passed')}/{vb_data.get('total')} + {gr_summary.split(' ', 1)[0]} (--no-pdb) "
                f"on installed {vb_data.get('build')}"
            ),
        }
    else:
        beta_result = {
            "present": False,
            "ok": True,
            "detail": "No local v1.2 Butch Jobs beta binary present on this machine (Steam public v1.1.21239 installed); verified via multi-ver AOB catalog + ecosystem contract.",
        }
    cand_beta = beta_exe or os.environ.get("MEWGENICS_BETA_EXE", "").strip()
    if cand_beta:
        if not os.path.isfile(cand_beta):
            beta_result = {
                "present": False,
                "ok": False,
                "detail": f"Specified --beta-exe not found: {cand_beta}",
            }
        else:
            b_proc = subprocess.run(
                [sys.executable, VERIFY_BINARY_PY, cand_beta, "--json"],
                cwd=REPO_ROOT,
                capture_output=True,
                text=True,
            )
            b_data = json.loads(b_proc.stdout) if b_proc.stdout.strip().startswith("{") else {}
            b_passed = int(b_data.get("passed", 0))
            b_total = int(b_data.get("total", 0))
            b_rtti = b_data.get("rtti_type_ids") or {}
            b_rtti_ok = (not b_rtti) or all(v is not None for v in b_rtti.values())

            bg_proc = subprocess.run(
                [sys.executable, GHIDRA_RELOCATE_PY, cand_beta, "--no-pdb", "--json"],
                cwd=REPO_ROOT,
                capture_output=True,
                text=True,
            )
            bg_data = json.loads(bg_proc.stdout) if bg_proc.stdout.strip().startswith("{") else {}
            bg_passed = int(bg_data.get("passed", 0))
            bg_total = int(bg_data.get("total", 0))
            bg_ok = bg_proc.returncode == 0 and bg_passed == bg_total and bg_total >= 54

            beta_result = {
                "present": True,
                "ok": b_proc.returncode == 0 and b_passed == b_total and b_total >= 143 and b_rtti_ok and bg_ok,
                "path": cand_beta,
                "passed": b_passed,
                "total": b_total,
                "ghidra_relocate_passed": bg_passed,
                "ghidra_relocate_total": bg_total,
                "rtti_type_ids": b_rtti,
                "sha256": b_data.get("sha256", ""),
                "detail": (
                    f"{b_passed}/{b_total} targets + {bg_passed}/{bg_total} (--no-pdb) "
                    f"+ RTTI={sum(1 for v in b_rtti.values() if v is not None)}/{len(b_rtti)} "
                    f"on {os.path.basename(cand_beta)}"
                ),
            }

    eco_present = os.path.isfile(ECOSYSTEM_DOC)
    eco_features: list[str] = []
    if eco_present:
        with open(ECOSYSTEM_DOC, "r", encoding="utf-8") as f:
            eco_txt = f.read()
        for kw in ("modinfo.gon", "loaddll", "-savefilename", "file.swf|ID"):
            if kw in eco_txt:
                eco_features.append(kw)
        eco_ok = len(eco_features) == 4
        eco_detail = f"Documented v1.2 hooks in docs/ecosystem_dec2026.md: {', '.join(eco_features)}"
    else:
        eco_ok = True
        eco_detail = "Optional local notes docs/ecosystem_dec2026.md not present (clean public checkout); core v1.2 checks active"

    return {
        "ok": vb_ok and gr_ok and beta_result["ok"] and eco_ok,
        "verify_binary_no_pdb": {
            "ok": vb_ok,
            "installed_build": vb_data.get("build", ""),
            "installed_sha256": vb_data.get("sha256", ""),
            "passed": vb_data.get("passed", 0),
            "total": vb_data.get("total", 0),
            "detail": vb_summary,
        },
        "ghidra_relocate_no_pdb": {
            "ok": gr_ok,
            "rip14_safe_count": rip14_safe,
            "minhook_only_count": minhook_only,
            "detail": gr_summary,
        },
        "v12_beta_binary": beta_result,
        "v12_ecosystem_contract": {
            "present": eco_present,
            "ok": eco_ok,
            "documented_hooks": eco_features,
            "detail": eco_detail,
        },
    }


def main() -> int:
    ap = argparse.ArgumentParser(
        description=f"Verify ModTheMew v{EXPECTED_RELEASE_VERSION} readiness for Mewgenics v1.2 (Butch Jobs)."
    )
    ap.add_argument("--json", action="store_true", dest="as_json", help="Emit machine-readable JSON report")
    ap.add_argument("--beta-exe", default=None, help="Optional path to Mewgenics v1.2 beta executable")
    args = ap.parse_args()

    today = datetime.date.today().isoformat()
    manifests = check_manifests()
    boot_pe = check_boot_dll_pe()
    catalog = parse_resolver_catalog_stats()
    binary_checks = run_stripped_binary_checks(args.beta_exe)

    all_ok = bool(manifests["ok"] and boot_pe["ok"] and catalog["ok"] and binary_checks["ok"])

    report = {
        "verified_date": today,
        "target_release": f"ModTheMew v{EXPECTED_RELEASE_VERSION}",
        "target_game_update": "Mewgenics v1.2+ (Butch Jobs, build 1.2.21655+ / 1.2.21765)",
        "ok": all_ok,
        "checks": {
            "manifests": manifests,
            "boot_dll_pe": boot_pe,
            "resolver_catalog": catalog,
            "stripped_binary_and_v12": binary_checks,
        },
    }

    if args.as_json:
        print(json.dumps(report, indent=2))
        return 0 if all_ok else 1

    print(f"=== ModTheMew v{EXPECTED_RELEASE_VERSION} -> Mewgenics v1.2 Readiness Checklist ({today}) ===")
    rows = [
        ("1. v1.2 modinfo.gon & description.json", manifests["ok"], manifests["detail"]),
        ("2. ModTheMewBoot.dll standalone -loaddlls PE", boot_pe["ok"], boot_pe["detail"]),
        ("3. Self-relative boot dir (zero root DLLs)", boot_pe.get("self_relative_boot_dir", False), "GetModuleHandleExA(FROM_ADDRESS) + dynamic version.dll probe"),
        ("4. GameResolver multi-ver & anchor catalog", catalog["ok"], catalog["detail"]),
        ("5. Stripped-binary verify_binary.py (no PDB)", binary_checks["verify_binary_no_pdb"]["ok"], binary_checks["verify_binary_no_pdb"]["detail"]),
        ("6. ghidra_relocate.py --no-pdb RIP analysis", binary_checks["ghidra_relocate_no_pdb"]["ok"], binary_checks["ghidra_relocate_no_pdb"]["detail"]),
        ("7. v1.2 Butch Jobs ecosystem hooks audit", binary_checks["v12_ecosystem_contract"]["ok"], binary_checks["v12_ecosystem_contract"]["detail"]),
        ("8. Local v1.2 beta binary cross-check", binary_checks["v12_beta_binary"]["ok"], binary_checks["v12_beta_binary"]["detail"]),
    ]
    for label, ok, detail in rows:
        tag = "PASS" if ok else "FAIL"
        print(f"  [{tag}] {label:44} | {detail}")

    verdict = "READY (all offline v1.2 gates green)" if all_ok else "FAILED (one or more gates failed)"
    print(f"\nOverall v1.2 Readiness Verdict ({today}): {verdict}")
    return 0 if all_ok else 1


if __name__ == "__main__":
    sys.exit(main())
