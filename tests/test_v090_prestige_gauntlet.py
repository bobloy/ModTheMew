"""v0.9.0 offline tests: Opt-In Multiplayer Hub, Retired-Cat Prestige Gauntlet, House Entry & Breeding Guard."""

from __future__ import annotations

import json
import os
import unittest

from tests.test_mp_bridge import ManagedLocalRelay
from tests.validators import REPO_ROOT, validate_lua_mod_manifest, validate_lua_syntax_balance

from mp_bridge import (  # loaded via TOOLS_DIR in tests.validators / test_mp_bridge
    MatchmakerHttpError,
    http_request_json,
)


class TestV090PrestigeGauntletPackageAndNativeGuards(unittest.TestCase):
    def test_prestige_gauntlet_package_lf_manifest_protocol_and_exports(self) -> None:
        pg_dir = os.path.join(REPO_ROOT, "mod", "lua_mods", "prestige_gauntlet")
        manifest_path = os.path.join(pg_dir, "mod.json")
        proto_path = os.path.join(pg_dir, "protocol.lua")
        init_path = os.path.join(pg_dir, "init.lua")

        for p in (manifest_path, proto_path, init_path):
            self.assertTrue(os.path.isfile(p), f"Missing prestige_gauntlet file: {p}")

        with open(manifest_path, "r", encoding="utf-8") as f:
            manifest = json.load(f)
        validate_lua_mod_manifest(manifest, pg_dir, expected_id="prestige_gauntlet")
        self.assertEqual(manifest["version"], "0.1.0")
        self.assertIn("vs_roster_api", manifest.get("dependencies", []))

        for lua_path in (proto_path, init_path):
            with open(lua_path, "rb") as fb:
                raw = fb.read()
            self.assertNotIn(b"\r\n", raw, f"{os.path.basename(lua_path)} must use LF line endings")
            validate_lua_syntax_balance(raw.decode("utf-8"), label=os.path.relpath(lua_path, REPO_ROOT))

        with open(proto_path, "r", encoding="utf-8") as f:
            proto_src = f.read()
        for token in (
            "RANK_TITLES",
            "STAT_NAMES",
            "STAGE_ARENAS",
            "DEFAULT_OPT_IN_MODULES",
            "computeTier",
            "buildOfflineStages",
            "normalizeStatName",
        ):
            self.assertIn(token, proto_src, f"prestige_gauntlet/protocol.lua missing {token}")

        with open(init_path, "r", encoding="utf-8") as f:
            init_src = f.read()
        self.assertIn('mew.api.register("prestige_gauntlet", api)', init_src)
        self.assertIn('mod.include("protocol.lua")', init_src)
        self.assertIn('breedingUpgrades = "storage_only"', init_src)
        self.assertIn("mew.liveCats.applyPrestigeBoost", init_src)
        self.assertIn("mew.liveCats.clearInjuryStat", init_src)
        self.assertIn("house.gauntletButtonClicked", init_src)
        for fn_name in (
            "getOptInConfig",
            "setModuleEnabled",
            "isModuleEnabled",
            "setBreedingUpgradeMode",
            "setControlMode",
            "uploadDefender",
            "getUploadedDefender",
            "removeDefender",
            "enableLiveDefense",
            "disableLiveDefense",
            "listLeaderboard",
            "startGauntlet",
            "startNextStage",
            "recordStageResult",
            "getPrestigeProfile",
            "claimPrestigeUpgrade",
            "claimInjuryClear",
            "status",
            "getLog",
            "stop",
        ):
            self.assertRegex(
                init_src,
                rf"function\s+api\.{fn_name}\s*\(",
                f"prestige_gauntlet/init.lua missing api.{fn_name}",
            )

    def test_design_doc_and_csharp_house_and_save_guards_present(self) -> None:
        doc_path = os.path.join(REPO_ROOT, "docs", "prestige_gauntlet_design.md")
        self.assertTrue(os.path.isfile(doc_path), f"Missing {doc_path}")
        with open(doc_path, "r", encoding="utf-8") as f:
            doc = f.read()
        for tok in ("Opt-In", "Elite Four", "/api/gauntlet/defenders", "storage_only", "0x6F0"):
            self.assertIn(tok, doc)

        menu_cs = os.path.join(REPO_ROOT, "src", "InGameMenu.cs")
        with open(menu_cs, "r", encoding="utf-8") as f:
            menu_src = f.read()
        for tok in (
            "TryRetroactiveSceneButtons",
            "InjectHouseGauntletButton",
            "LABEL_GAUNTLET_MP",
            "GAUNTLET / MP",
            "house.gauntletButtonClicked",
            "houseButtonInjected",
        ):
            self.assertIn(tok, menu_src, f"src/InGameMenu.cs missing v0.9.0 symbol/guard '{tok}'")

        live_cs = os.path.join(REPO_ROOT, "src", "LiveGameState.cs")
        with open(live_cs, "r", encoding="utf-8") as f:
            live_src = f.read()
        for tok in (
            "EnsurePrePrestigeSaveBackup",
            "ApplyPrestigeStatBoost",
            "ClearOneInjuryStat",
            'InGameMenu.ActiveScene',
            "0x6F0",
            "0x728",
        ):
            self.assertIn(tok, live_src, f"src/LiveGameState.cs missing v0.9.0 symbol/guard '{tok}'")


class TestV090LocalRelayPrestigeGauntlet(unittest.TestCase):
    relay: ManagedLocalRelay

    @classmethod
    def setUpClass(cls) -> None:
        cls.relay = ManagedLocalRelay()
        try:
            cls.relay.start()
        except BaseException:
            cls.relay.stop()
            raise

    @classmethod
    def tearDownClass(cls) -> None:
        cls.relay.stop()

    def test_health_reports_gauntlet_capability_and_mode(self) -> None:
        status, health = http_request_json("GET", f"{self.relay.http_origin}/api/health")
        self.assertEqual(status, 200)
        self.assertTrue(health.get("ok"))
        self.assertIn("gauntlet", health.get("capabilities", []))
        self.assertIn("gauntlet", health.get("supportedModes", []))

    def test_gauntlet_defender_tiers_owner_token_and_5_stage_elite_four_ladder(self) -> None:
        # 1. Upload 5 distinct defenders (4 veteran + 1 prestige) and verify auto tier classification
        uploaded: list[dict] = []
        roster_defs = [
            ("AlleyWarden", "Alley Guard", 7, 62, 0, "veteran"),
            ("BaronWhiskers", "Iron Collar", 8, 66, 0, "veteran"),
            ("LadyPurr", "Velvet Claws", 9, 70, 0, "veteran"),
            ("GrandScratch", "Catnip Elite", 10, 74, 0, "veteran"),
            ("ChampionMew", "Hall of Fame", 11, 78, 2, "prestige"),
        ]
        for owner, squad, lvl, stats, prank, expected_tier in roster_defs:
            st, res = http_request_json(
                "POST",
                f"{self.relay.http_origin}/api/gauntlet/defenders",
                {
                    "ownerName": owner,
                    "squadName": squad,
                    "cats": [
                        {
                            "name": f"{owner}Cat",
                            "collar": "Fighter",
                            "level": lvl,
                            "totalStats": stats,
                            "prestigeRank": prank,
                            "blobHex": "4D544D4301020304",
                        }
                    ],
                },
            )
            self.assertEqual(st, 201)
            self.assertTrue(res.get("ok"))
            self.assertEqual(res.get("tier"), expected_tier)
            self.assertEqual(len(res["defenderCode"]), 4)
            self.assertTrue(len(res["ownerToken"]) >= 32)
            uploaded.append(res)

        champ_code = uploaded[4]["defenderCode"]
        champ_token = uploaded[4]["ownerToken"]

        # 2. List filtered by tier
        st_l, vet_list = http_request_json(
            "GET",
            f"{self.relay.http_origin}/api/gauntlet/defenders?tier=veteran",
        )
        self.assertEqual(st_l, 200)
        self.assertEqual(len(vet_list["defenders"]), 4)

        # 3. Get full defender snapshot with blobHex
        st_g, got = http_request_json(
            "GET",
            f"{self.relay.http_origin}/api/gauntlet/defenders/{champ_code}",
        )
        self.assertEqual(st_g, 200)
        self.assertEqual(got["defender"]["cats"][0]["blobHex"], "4D544D4301020304")

        # 4. Live defense toggle enforces ownerToken (401 missing, 403 wrong, 200 valid)
        with self.assertRaises(MatchmakerHttpError) as no_tok:
            http_request_json(
                "POST",
                f"{self.relay.http_origin}/api/gauntlet/defenders/{champ_code}/live",
                {"roomCode": "MEW9"},
            )
        self.assertEqual(no_tok.exception.status, 401)

        with self.assertRaises(MatchmakerHttpError) as bad_tok:
            http_request_json(
                "POST",
                f"{self.relay.http_origin}/api/gauntlet/defenders/{champ_code}/live",
                {"ownerToken": "wrong-token", "roomCode": "MEW9"},
            )
        self.assertEqual(bad_tok.exception.status, 403)

        st_live, live_res = http_request_json(
            "POST",
            f"{self.relay.http_origin}/api/gauntlet/defenders/{champ_code}/live",
            {"ownerToken": champ_token, "roomCode": "MEW9"},
        )
        self.assertEqual(st_live, 200)
        self.assertEqual(live_res["defender"]["liveDefenseRoom"], "MEW9")

        # 5. Start a 5-stage Elite Four + Champion run (4 elites + 1 champion)
        st_run, run_res = http_request_json(
            "POST",
            f"{self.relay.http_origin}/api/gauntlet/runs",
            {"challengerName": "ChallengerBob", "tier": "veteran", "stageCount": 5},
        )
        self.assertEqual(st_run, 201)
        run_id = run_res["runId"]
        stages = run_res["run"]["stages"]
        self.assertEqual(len(stages), 5)
        self.assertEqual(stages[0]["role"], "elite")
        self.assertEqual(stages[4]["role"], "champion")

        # 6. Clear Stage 1 -> advances to Stage 2 and records defender loss; lose Stage 2 -> autonomous defender wins + ELO rises
        s2_code = stages[1]["defenderCode"]
        s2_rating_before = stages[1]["rating"]

        st_r1, r1 = http_request_json(
            "POST",
            f"{self.relay.http_origin}/api/gauntlet/runs/{run_id}/stage",
            {"stage": 1, "won": True},
        )
        self.assertEqual(st_r1, 200)
        self.assertEqual(r1["run"]["currentStage"], 2)
        self.assertEqual(r1["run"]["status"], "active")
        self.assertFalse(r1["gauntletCleared"])
        self.assertEqual(r1["defenderLosses"], 1)

        st_r2, r2 = http_request_json(
            "POST",
            f"{self.relay.http_origin}/api/gauntlet/runs/{run_id}/stage",
            {"stage": 2, "won": False},
        )
        self.assertEqual(st_r2, 200)
        self.assertEqual(r2["run"]["status"], "failed")
        self.assertEqual(r2["defenderWins"], 1)
        self.assertGreater(r2["defenderRating"], s2_rating_before)

        # Verify persisted defender snapshot reflects the autonomous win & ELO increase
        _, s2_after = http_request_json("GET", f"{self.relay.http_origin}/api/gauntlet/defenders/{s2_code}")
        self.assertEqual(s2_after["defender"]["wins"], 1)
        self.assertEqual(s2_after["defender"]["rating"], r2["defenderRating"])

        # 7. Remove defender requires ownerToken (403 wrong, 200 valid, then 404 on GET)
        with self.assertRaises(MatchmakerHttpError) as rem_bad:
            http_request_json(
                "POST",
                f"{self.relay.http_origin}/api/gauntlet/defenders/{champ_code}/remove",
                {"ownerToken": "wrong-token"},
            )
        self.assertEqual(rem_bad.exception.status, 403)

        st_rem, rem = http_request_json(
            "POST",
            f"{self.relay.http_origin}/api/gauntlet/defenders/{champ_code}/remove",
            {"ownerToken": champ_token},
        )
        self.assertEqual(st_rem, 200)
        self.assertEqual(rem.get("status"), "removed")

        with self.assertRaises(MatchmakerHttpError) as gone:
            http_request_json("GET", f"{self.relay.http_origin}/api/gauntlet/defenders/{champ_code}")
        self.assertEqual(gone.exception.status, 404)


if __name__ == "__main__":
    unittest.main()
