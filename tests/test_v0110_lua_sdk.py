"""v0.11.0 offline tests: Lua Modding SDK, 124-target resolver, Difficulty Rework sample mod, lean API Reference docs & public copy hygiene."""

from __future__ import annotations

import ast
import glob
import json
import os
import re
import subprocess
import sys
import unittest

from tests.validators import (
    REPO_ROOT,
    validate_emmylua_meta_file,
    validate_lua_mod_manifest,
    validate_lua_syntax_balance,
)


PHASE13_TARGETS = (
    "AttachPassive",
    "AttachGlobalPassive",
    "SpawnTile",
    "CreateCombatObject",
    "ToolTipInit",
    "ToolTipAutoscaleBg",
    "StringsSetLanguage",
    "HouseInventoryInit",
    "InventoryInsertItem",
    "ShopInit",
    "MewsicInit",
    "MewsicNextRadioSong",
    "AudioLoadSfxSet",
    "CatStatsMutate",
    "FurnitureGridInit",
    "MapSelectEvent",
    "MapSelectBossLevel",
    "TacticsPathfind",
)

EXPECTED_API_DOCS = (
    "index.md",
    "events.md",
    "recipes.md",
    "combat.md",
    "classes_and_gon.md",
    "house_and_campaign.md",
    "ui_audio_input.md",
    "core_and_mods.md",
)


class TestV0110UniversalLuaSdk(unittest.TestCase):
    def test_hook_database_includes_all_18_phase13_targets(self) -> None:
        db_path = os.path.join(REPO_ROOT, "hook_database.json")
        with open(db_path, "r", encoding="utf-8") as f:
            db = json.load(f)
        self.assertGreaterEqual(len(db["hooks"]), 124)
        for key in PHASE13_TARGETS:
            self.assertIn(key, db["hooks"], f"Missing v0.11.0 SDK target '{key}' in hook_database.json")
            self.assertTrue(db["hooks"][key]["ok"], f"v0.11.0 SDK target '{key}' is not ok")

    def test_difficulty_rework_demo_package_lf_opt_in_and_api(self) -> None:
        mod_dir = os.path.join(REPO_ROOT, "mod", "lua_mods", "difficulty_rework_demo")
        manifest_path = os.path.join(mod_dir, "mod.json")
        init_path = os.path.join(mod_dir, "init.lua")
        for p in (manifest_path, init_path):
            self.assertTrue(os.path.isfile(p), f"Missing {p}")

        with open(manifest_path, "r", encoding="utf-8") as f:
            manifest = json.load(f)
        validate_lua_mod_manifest(manifest, mod_dir, expected_id="difficulty_rework_demo")

        with open(init_path, "rb") as fb:
            raw = fb.read()
        self.assertNotIn(b"\r\n", raw, "difficulty_rework_demo/init.lua must use pure LF line endings")
        src = raw.decode("utf-8")
        validate_lua_syntax_balance(src, label="mod/lua_mods/difficulty_rework_demo/init.lua")

        self.assertIn("active = false", src, "difficulty_rework_demo must default to inactive")
        for required_tok in (
            "combat.spawnDef",
            "combat.spawnCharacter",
            "levelUp.generateOptions",
            "mew.combat.applyStatus",
            "mew.combat.setShield",
            "mew.input.onKey",
            "mew.ui.toast",
            'mew.api.register("difficulty_rework", api)',
        ):
            self.assertIn(required_tok, src)
        for fn_name in ("enable", "disable", "setTier", "addVariantSwap", "status"):
            self.assertRegex(src, rf"function\s+api\.{fn_name}\s*\(")

    def test_emmylua_and_csharp_sdk_surface_complete(self) -> None:
        mew_lua_path = os.path.join(REPO_ROOT, "docs", "lua_types", "mew.lua")
        with open(mew_lua_path, "r", encoding="utf-8") as f:
            mew_lua = f.read()

        report = validate_emmylua_meta_file(mew_lua, label="docs/lua_types/mew.lua")
        self.assertGreaterEqual(len(report["classes"]), 50)

        for pat in (
            r"---@class\s+MewHouseApi",
            r"---@class\s+MewTimersApi",
            r"---@class\s+MewTextApi",
            r"---@class\s+MewAudioApi",
            r"---@class\s+MewVfxApi",
            r"function\s+MewCombatApi\.applyStatus\s*\(",
            r"function\s+MewCombatApi\.removeStatus\s*\(",
            r"function\s+MewCombatApi\.addPassive\s*\(",
            r"function\s+MewCombatApi\.addGlobalPassive\s*\(",
            r"function\s+MewCombatApi\.addAbility\s*\(",
            r"function\s+MewCombatApi\.setShield\s*\(",
            r"function\s+MewCombatApi\.setMana\s*\(",
            r"function\s+MewCombatApi\.setMovePoints\s*\(",
            r"function\s+MewCombatApi\.setActPoints\s*\(",
            r"function\s+MewCombatApi\.spawnUnit\s*\(",
            r"function\s+MewCombatApi\.spawnTile\s*\(",
            r"function\s+MewCombatApi\.unitAt\s*\(",
            r"function\s+MewCombatApi\.unitsInRadius\s*\(",
            r"function\s+MewCombatApi\.setCombatSpeed\s*\(",
            r"function\s+MewHouseApi\.gold\s*\(",
            r"function\s+MewHouseApi\.setNoBreed\s*\(",
            r"function\s+MewTimersApi\.after\s*\(",
            r"function\s+MewTimersApi\.every\s*\(",
            r"function\s+MewInputApi\.onKey\s*\(",
            r"function\s+MewUiApi\.addButton\s*\(",
            r"function\s+MewUiApi\.toast\s*\(",
            r"function\s+MewUiApi\.confirm\s*\(",
            r"function\s+MewTextApi\.patch\s*\(",
            r"function\s+MewAudioApi\.nextSong\s*\(",
            r"function\s+MewVfxApi\.setCombatSpeed\s*\(",
            r"function\s+MewHooksApi\.sdk\s*\(",
        ):
            self.assertRegex(mew_lua, pat, f"docs/lua_types/mew.lua missing {pat}")

        self.assertFalse(
            os.path.exists(os.path.join(REPO_ROOT, "src", "MatchmakerClient.cs")),
            "Migrated src/MatchmakerClient.cs must not exist in lean ModTheMew",
        )

    def test_read_the_docs_mkdocs_config_and_generated_api_docs_fresh(self) -> None:
        rtd_path = os.path.join(REPO_ROOT, ".readthedocs.yaml")
        mkdocs_path = os.path.join(REPO_ROOT, "mkdocs.yml")
        req_path = os.path.join(REPO_ROOT, "docs", "requirements.txt")
        gen_script = os.path.join(REPO_ROOT, "tools", "generate_api_docs.py")
        for p in (rtd_path, mkdocs_path, req_path, gen_script):
            self.assertTrue(os.path.isfile(p), f"Missing Read the Docs / API doc file: {p}")

        with open(rtd_path, "r", encoding="utf-8") as f:
            rtd_txt = f.read()
        self.assertIn("version: 2", rtd_txt)
        self.assertIn("configuration: mkdocs.yml", rtd_txt)

        with open(mkdocs_path, "r", encoding="utf-8") as f:
            mk_txt = f.read()
        self.assertIn("name: material", mk_txt)

        # Verify every .md nav target referenced in mkdocs.yml exists inside docs/
        nav_targets = re.findall(r":\s+([A-Za-z0-9_./-]+\.md)\s*$", mk_txt, flags=re.MULTILINE)
        self.assertGreaterEqual(len(nav_targets), 12, f"Expected >= 12 mkdocs nav pages, found {nav_targets}")
        for rel_md in nav_targets:
            full_md = os.path.join(REPO_ROOT, "docs", rel_md)
            self.assertTrue(os.path.isfile(full_md), f"mkdocs.yml nav target missing: docs/{rel_md}")

        actual_api_docs = sorted(
            os.path.basename(p) for p in glob.glob(os.path.join(REPO_ROOT, "docs", "api", "*.md"))
        )
        self.assertEqual(actual_api_docs, sorted(EXPECTED_API_DOCS))
        for fname in EXPECTED_API_DOCS:
            p = os.path.join(REPO_ROOT, "docs", "api", fname)
            self.assertTrue(os.path.isfile(p), f"Missing generated API page: {p}")
            self.assertGreater(os.path.getsize(p), 500, f"Generated API page unexpectedly tiny: {p}")

        # Run --check to guarantee docs/api/*.md are synchronized with docs/lua_types/mew.lua
        proc = subprocess.run(
            [sys.executable, gen_script, "--check"],
            cwd=REPO_ROOT,
            capture_output=True,
            text=True,
        )
        self.assertEqual(
            proc.returncode,
            0,
            f"generate_api_docs.py --check failed:\nSTDOUT:\n{proc.stdout}\nSTDERR:\n{proc.stderr}",
        )

    def test_public_copy_hygiene(self) -> None:
        # Build denylist tokens dynamically so this test file never trips repo-wide hygiene greps
        tok_pct = "8" + "0%"
        tok_fork = "not a " + "fork"
        tok_persona = "Kas" + "ane"
        tok_echo = "echo-" + "chamber"
        tok_dec = "DEC" + "-0002"
        tok_mail = "MAIL" + "-0051"

        forbidden: tuple[tuple[str, re.Pattern[str]], ...] = (
            ("chat percentage claim", re.compile(re.escape(tok_pct))),
            ("defensive fork disclaimer", re.compile(re.escape(tok_fork), re.IGNORECASE)),
            ("chat reference", re.compile(re.escape(tok_persona), re.IGNORECASE)),
            ("chat channel reference", re.compile(re.escape(tok_echo), re.IGNORECASE)),
            ("internal decision ID", re.compile(r"\b" + "DEC" + r"-\d{4}\b")),
            ("internal mail ID", re.compile(r"\b" + "MAIL" + r"-\d{4}\b")),
            ("internal milestone label", re.compile(r"\b" + "Phase" + r"\s+\d+\b", re.IGNORECASE)),
            ("internal wave label", re.compile(r"\b" + "Wave" + r"\s+\d+\b", re.IGNORECASE)),
            ("singular -loaddll typo", re.compile(r"(?<![A-Za-z0-9_])-" + "loaddll" + r"\b")),
            ("conversational phrasing", re.compile(r"\byou\s+" + "asked" + r"\b", re.IGNORECASE)),
        )

        # Sanity-check every regex against a synthetic bad sample so the gate cannot silently pass
        probe = " ".join([
            tok_pct + "+", tok_fork, tok_persona, tok_echo, tok_dec, tok_mail,
            "Phase" + " 13", "Wave" + " 2", "-" + "loaddll foo.dll", "you " + "asked",
        ])
        for label, rx in forbidden:
            self.assertIsNotNone(rx.search(probe), f"Hygiene regex failed sanity check: {label}")
        # Confirm valid plural `-loaddlls` does not trip the singular `-loaddll` rule
        self.assertIsNone(forbidden[8][1].search('-savefilename v12test -loaddlls 1 "mods/ModTheMewBoot.dll"'))

        explicit_files = [
            "README.md",
            os.path.join("mod", "description.json"),
            os.path.join("mod", "modinfo.gon"),
            os.path.join("docs", "lua_types", "mew.lua"),
            os.path.join("docs", "index.md"),
            os.path.join("docs", "modding_api.md"),
            os.path.join("docs", "custom_classes_guide.md"),
            os.path.join("docs", "community_mod_compat.md"),
        ]
        targets: list[tuple[str, str]] = []
        for rel in explicit_files:
            full = os.path.join(REPO_ROOT, rel)
            self.assertTrue(os.path.isfile(full), f"Missing public copy target: {rel}")
            with open(full, "r", encoding="utf-8") as f:
                targets.append((rel.replace("\\", "/"), f.read()))

        glob_specs = (
            os.path.join("docs", "getting_started", "*.md"),
            os.path.join("docs", "guides", "*.md"),
            os.path.join("docs", "api", "*.md"),
            os.path.join("mod", "lua_mods", "**", "mod.json"),
        )
        for pattern in glob_specs:
            matches = sorted(glob.glob(os.path.join(REPO_ROOT, pattern), recursive=True))
            self.assertGreater(len(matches), 0, f"Public copy glob matched zero files: {pattern}")
            for full in matches:
                rel = os.path.relpath(full, REPO_ROOT).replace("\\", "/")
                with open(full, "r", encoding="utf-8") as f:
                    targets.append((rel, f.read()))

        # Extract README_TEXT string literal directly from tools/package_release.py
        pkg_path = os.path.join(REPO_ROOT, "tools", "package_release.py")
        self.assertTrue(os.path.isfile(pkg_path), f"Missing {pkg_path}")
        with open(pkg_path, "r", encoding="utf-8") as f:
            tree = ast.parse(f.read(), filename=pkg_path)
        readme_text = None
        for node in tree.body:
            if isinstance(node, ast.Assign):
                for tgt in node.targets:
                    if isinstance(tgt, ast.Name) and tgt.id == "README_TEXT":
                        readme_text = ast.literal_eval(node.value)
        self.assertIsInstance(readme_text, str, "Could not extract README_TEXT from tools/package_release.py")
        self.assertGreater(len(readme_text), 100)
        targets.append(("tools/package_release.py:README_TEXT", readme_text))

        self.assertGreaterEqual(len(targets), 20, f"Expected >= 20 public copy targets, scanned {len(targets)}")

        violations: list[str] = []
        for name, content in targets:
            for lineno, line in enumerate(content.splitlines(), 1):
                for label, rx in forbidden:
                    if rx.search(line):
                        violations.append(f"{name}:{lineno} [{label}]: {line.strip()[:140]}")

        self.assertEqual(
            violations,
            [],
            "Public copy hygiene violations found:\n  " + "\n  ".join(violations),
        )


if __name__ == "__main__":
    unittest.main()
