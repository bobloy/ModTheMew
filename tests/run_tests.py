#!/usr/bin/env python3
"""
run_tests.py -- Fast offline automated test runner for ModTheMew (< 10 seconds, zero game launch).

Usage:
    python tests/run_tests.py [-v]
"""

from __future__ import annotations

import argparse
import os
import sys
import time
import unittest

TESTS_DIR = os.path.dirname(os.path.abspath(__file__))
REPO_ROOT = os.path.dirname(TESTS_DIR)
if REPO_ROOT not in sys.path:
    sys.path.insert(0, REPO_ROOT)


REQUIRED_TEST_MODULES = (
    "test_abi_v3_and_core_split.py",
    "test_hooks_and_static_guards.py",
    "test_lua_types_and_mods.py",
    "test_manifests_and_gon.py",
    "test_native_swf_ui.py",
    "test_overlay_imgui.py",
    "test_phase6_polish.py",
    "test_save_lz4_parser.py",
    "test_v0100_custom_classes.py",
    "test_v0110_lua_sdk.py",
    "test_v0120_api_expansion.py",
    "test_v12_compatibility.py",
)


def main() -> int:
    ap = argparse.ArgumentParser(description="Run ModTheMew offline automated unit & static-guard tests")
    ap.add_argument("-v", "--verbose", action="store_true", help="Verbose per-test output")
    args = ap.parse_args()

    missing_modules = [
        mod_file for mod_file in REQUIRED_TEST_MODULES
        if not os.path.isfile(os.path.join(TESTS_DIR, mod_file))
    ]
    if missing_modules:
        print(f"ERROR: Missing required offline test module(s): {missing_modules}", file=sys.stderr)
        return 2

    t0 = time.perf_counter()
    loader = unittest.TestLoader()
    suite = loader.discover(start_dir=TESTS_DIR, pattern="test_*.py", top_level_dir=REPO_ROOT)

    runner = unittest.TextTestRunner(verbosity=2 if args.verbose else 1, stream=sys.stdout)
    result = runner.run(suite)
    elapsed = time.perf_counter() - t0

    if result.testsRun == 0:
        print("ERROR: 0 tests were discovered!", file=sys.stderr)
        return 2

    if result.skipped:
        print(f"ERROR: {len(result.skipped)} test(s) skipped (a skip is not a pass): {result.skipped}", file=sys.stderr)

    status = "PASS" if result.wasSuccessful() and not result.skipped else "FAIL"
    print(
        f"\n[ModTheMew Offline Suite] {status}: ran {result.testsRun} test(s) across "
        f"{len(REQUIRED_TEST_MODULES)}+ modules in {elapsed:.3f}s "
        f"(failures={len(result.failures)}, errors={len(result.errors)}, skipped={len(result.skipped)})"
    )
    if elapsed >= 10.0:
        print(f"ERROR: Offline suite exceeded 10.0s budget ({elapsed:.3f}s)", file=sys.stderr)
        return 1

    return 0 if (result.wasSuccessful() and not result.skipped) else 1


if __name__ == "__main__":
    sys.exit(main())
