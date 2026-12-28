"""v0.10.0 offline tests: Custom Class Compatibility, Lua Class SDK & Vanilla/Modded Pool Isolation."""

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


class TestV0100CustomClassesPackageAndGuards(unittest.TestCase):
    def test_sample_chronomancer_lua_class_package_lf_and_opt_in_default(self) -> None:
        cls_dir = os.path.join(REPO_ROOT, "mod", "lua_mods", "custom_class_chronomancer")
        manifest_path = os.path.join(cls_dir, "mod.json")
        init_path = os.path.join(cls_dir, "init.lua")

        for p in (manifest_path, init_path):
            self.assertTrue(os.path.isfile(p), f"Missing custom_class_chronomancer file: {p}")

        with open(manifest_path, "r", encoding="utf-8") as f:
            manifest = json.load(f)
        validate_lua_mod_manifest(manifest, cls_dir, expected_id="custom_class_chronomancer")
        self.assertEqual(manifest["version"], "0.1.0")

        with open(init_path, "rb") as fb:
            raw = fb.read()
        self.assertNotIn(b"\r\n", raw, "custom_class_chronomancer/init.lua must use LF line endings")
        src = raw.decode("utf-8")
        validate_lua_syntax_balance(src, label="mod/lua_mods/custom_class_chronomancer/init.lua")

        self.assertIn("active = false", src, "Sample custom class must default to inactive to keep vanilla pool clean")
        self.assertIn("mew.classes.register(", src)
        self.assertIn("mew.classes.unregister(", src)
        self.assertIn('mew.api.register("chronomancer_class", api)', src)
        for fn_name in ("activate", "deactivate", "status"):
            self.assertRegex(src, rf"function\s+api\.{fn_name}\s*\(")

    def test_csharp_class_registry_spawner_guard_and_guide(self) -> None:
        doc_path = os.path.join(REPO_ROOT, "docs", "custom_classes_guide.md")
        self.assertTrue(os.path.isfile(doc_path), f"Missing {doc_path}")
        with open(doc_path, "r", encoding="utf-8") as f:
            doc = f.read()
        for tok in ("mew.classes.register", "mew.classes.attachHooks", "CONTENT_MISMATCH", "Medic", "Colorless"):
            self.assertIn(tok, doc)

        reg_path = os.path.join(REPO_ROOT, "src", "ClassRegistry.cs")
        self.assertTrue(os.path.isfile(reg_path), f"Missing {reg_path}")
        with open(reg_path, "r", encoding="utf-8") as f:
            reg_src = f.read()
        # Authoritative 14 vanilla keys verified from resources.gpak
        for vanilla in (
            '"Fighter"',
            '"Hunter"',
            '"Mage"',
            '"Medic"',
            '"Tank"',
            '"Thief"',
            '"Colorless"',
            '"Monk"',
            '"Butcher"',
            '"Druid"',
            '"Tinkerer"',
            '"Necromancer"',
            '"Psychic"',
            '"Jester"',
        ):
            self.assertIn(vanilla, reg_src, f"src/ClassRegistry.cs missing vanilla class {vanilla}")
        for sym in ("ScanLiveSpawnDatabase", "ValidateRawCatBlob", "ComputeContentHash", "TryRegisterLuaClass"):
            self.assertIn(sym, reg_src)

        spawner_path = os.path.join(REPO_ROOT, "src", "CatSpawner.cs")
        with open(spawner_path, "r", encoding="utf-8") as f:
            spawner_src = f.read()
        self.assertIn("ClassRegistry.ValidateRawCatBlob", spawner_src)
        self.assertIn("classes.missingModDetected", spawner_src)


class TestV0100LocalRelayCustomClassPoolIsolation(unittest.TestCase):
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

    def test_health_reports_custom_classes_capability(self) -> None:
        status, health = http_request_json("GET", f"{self.relay.http_origin}/api/health")
        self.assertEqual(status, 200)
        self.assertIn("custom_classes", health.get("capabilities", []))

    def test_vanilla_vs_modded_quickmatch_rooms_lobbies_and_gauntlet_isolation(self) -> None:
        # 1. Quick Match isolates vanilla vs modded:Tactician+Chronomancer
        st_v, q_van = http_request_json(
            "POST",
            f"{self.relay.http_origin}/api/matchmake",
            {"playerName": "VanAlice", "mode": "vs_1v1", "gameVersion": "v1.1", "contentHash": "vanilla"},
        )
        self.assertEqual(st_v, 200)
        self.assertEqual(q_van["status"], "queued")
        self.assertEqual(q_van["contentHash"], "vanilla")

        st_m1, q_m1 = http_request_json(
            "POST",
            f"{self.relay.http_origin}/api/matchmake",
            {
                "playerName": "ModBob",
                "mode": "vs_1v1",
                "gameVersion": "v1.1",
                "customClasses": ["Tactician", "Chronomancer"],
            },
        )
        self.assertEqual(st_m1, 200)
        self.assertEqual(q_m1["status"], "queued")
        self.assertRegex(q_m1["contentHash"], r"^modded:[0-9a-f]{12}$")

        st_m2, q_m2 = http_request_json(
            "POST",
            f"{self.relay.http_origin}/api/matchmake",
            {
                "playerName": "ModCara",
                "mode": "vs_1v1",
                "gameVersion": "v1.1",
                "customClasses": ["chronomancer", "tactician"],
            },
        )
        self.assertEqual(st_m2, 200)
        self.assertEqual(q_m2["status"], "matched")
        self.assertEqual(q_m2["contentHash"], q_m1["contentHash"])

        http_request_json("POST", f"{self.relay.http_origin}/api/queue/cancel", {"ticketId": q_van["ticketId"]})

        # 2. Modded Room rejects vanilla joiner with 409 CONTENT_MISMATCH and filters cleanly in /api/lobbies
        st_r, mod_room = http_request_json(
            "POST",
            f"{self.relay.http_origin}/api/rooms",
            {
                "hostName": "TacticianHost",
                "mode": "vs_1v1",
                "isPublic": True,
                "gameVersion": "v1.1",
                "customClasses": ["Tactician"],
            },
        )
        self.assertEqual(st_r, 201)
        code = mod_room["roomCode"]
        mod_hash = mod_room["contentHash"]
        self.assertRegex(mod_hash, r"^modded:[0-9a-f]{12}$")

        _, van_lobbies = http_request_json(
            "GET", f"{self.relay.http_origin}/api/lobbies?protocol=modthemew&contentHash=vanilla"
        )
        self.assertFalse(any(r["roomCode"] == code for r in van_lobbies["lobbies"]))

        _, mod_lobbies = http_request_json(
            "GET", f"{self.relay.http_origin}/api/lobbies?protocol=modthemew&contentHash={mod_hash}"
        )
        self.assertTrue(any(r["roomCode"] == code and "Tactician" in r["customClasses"] for r in mod_lobbies["lobbies"]))

        with self.assertRaises(MatchmakerHttpError) as mismatch:
            http_request_json(
                "POST",
                f"{self.relay.http_origin}/api/rooms/{code}/join",
                {"playerName": "VanGuest", "gameVersion": "v1.1", "contentHash": "vanilla"},
            )
        self.assertEqual(mismatch.exception.status, 409)
        self.assertEqual(mismatch.exception.code, "CONTENT_MISMATCH")

        st_ok, joined = http_request_json(
            "POST",
            f"{self.relay.http_origin}/api/rooms/{code}/join",
            {"playerName": "ModGuest", "gameVersion": "v1.1", "contentHash": mod_hash},
        )
        self.assertEqual(st_ok, 200)
        self.assertEqual(joined["contentHash"], mod_hash)

        http_request_json(
            "POST",
            f"{self.relay.http_origin}/api/rooms/{code}/leave",
            {"hostToken": mod_room["hostToken"]},
        )

        # 3. Prestige Gauntlet auto-tags custom collar defenders and blocks vanilla challengers from pulling them
        st_up, def_mod = http_request_json(
            "POST",
            f"{self.relay.http_origin}/api/gauntlet/defenders",
            {
                "ownerName": "ModTrainer",
                "squadName": "Tactician Squad",
                "cats": [{"name": "Strategist", "collar": "Tactician", "level": 6, "totalStats": 50, "prestigeRank": 0}],
            },
        )
        self.assertEqual(st_up, 201)
        self.assertEqual(def_mod["contentHash"], mod_hash)
        self.assertEqual(def_mod["customClasses"], ["Tactician"])

        with self.assertRaises(MatchmakerHttpError) as van_blocked:
            http_request_json(
                "POST",
                f"{self.relay.http_origin}/api/gauntlet/runs",
                {"challengerName": "PureVan", "tier": "standard", "stageCount": 1, "contentHash": "vanilla"},
            )
        self.assertEqual(van_blocked.exception.status, 409)

        st_run, mod_run = http_request_json(
            "POST",
            f"{self.relay.http_origin}/api/gauntlet/runs",
            {
                "challengerName": "ModChallenger",
                "tier": "standard",
                "stageCount": 1,
                "contentHash": mod_hash,
                "strictContentMatch": True,
            },
        )
        self.assertEqual(st_run, 201)
        self.assertEqual(mod_run["run"]["stages"][0]["defenderCode"], def_mod["defenderCode"])

    def test_multi_mod_prehooked_scanner_and_hooker_guards(self):
        """Regression guard for community DLL coexistence (RoomCatList, CSF csf_core.dll, Terminatrix)."""
        with open(os.path.join(REPO_ROOT, "src", "Hooker.cs"), encoding="utf-8") as f:
            hooker_cs = f.read()
        self.assertIn("IsRipZeroJumpStub", hooker_cs)
        self.assertIn("p[0] == 0xFF && p[1] == 0x25", hooker_cs)
        self.assertIn("if (IsRipZeroJumpStub(target)) return true;", hooker_cs)
        self.assertIn("(IsRipZeroJumpStub(target) || IsMewjectorChainSafe(target))", hooker_cs)

        with open(os.path.join(REPO_ROOT, "src", "Scanner.cs"), encoding="utf-8") as f:
            scanner_cs = f.read()
        self.assertIn("GetModuleFileNameW", scanner_cs)
        self.assertIn("TryGetCleanDiskText", scanner_cs)
        self.assertIn("diskStamp != memStamp || diskImgSize != memImgSize", scanner_cs)
        self.assertIn("clean-PE fallback: pre-hooked", scanner_cs)
        self.assertIn("b == 0xE9 || (b == 0xFF && c[2] == 0x25)", scanner_cs)

        compat_doc = os.path.join(REPO_ROOT, "docs", "community_mod_compat.md")
        self.assertTrue(os.path.isfile(compat_doc), "Missing docs/community_mod_compat.md")
        with open(compat_doc, encoding="utf-8") as f:
            doc_txt = f.read()
        for mod_name in ("Sanguinary", "Scratchpost", "RoomCatList", "csf_core.dll", "Combat Speed+", "Collar Crash Fix"):
            self.assertIn(mod_name, doc_txt)


if __name__ == "__main__":
    unittest.main()
