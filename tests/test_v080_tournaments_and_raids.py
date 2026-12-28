"""v0.8.0 offline tests: Read-Only Spectator Relay, Shared-HP Raid Events, and Online Tournament Brackets."""

from __future__ import annotations

import json
import os
import unittest

from tests.test_mp_bridge import ManagedLocalRelay
from tests.validators import REPO_ROOT, validate_lua_mod_manifest, validate_lua_syntax_balance

from mp_bridge import (  # loaded via TOOLS_DIR in tests.validators / test_mp_bridge
    MatchmakerHttpError,
    SimpleWebSocketClient,
    build_ws_url,
    http_request_json,
)


class TestV080LuaPackagesAndDocs(unittest.TestCase):
    def test_raid_events_package_lf_manifest_protocol_and_exports(self) -> None:
        raid_dir = os.path.join(REPO_ROOT, "mod", "lua_mods", "raid_events")
        manifest_path = os.path.join(raid_dir, "mod.json")
        proto_path = os.path.join(raid_dir, "protocol.lua")
        init_path = os.path.join(raid_dir, "init.lua")

        for p in (manifest_path, proto_path, init_path):
            self.assertTrue(os.path.isfile(p), f"Missing raid_events file: {p}")

        with open(manifest_path, "r", encoding="utf-8") as f:
            manifest = json.load(f)
        validate_lua_mod_manifest(manifest, raid_dir, expected_id="raid_events")
        self.assertEqual(manifest["version"], "0.1.0")
        self.assertIn("vs_roster_api", manifest.get("dependencies", []))

        for lua_path in (proto_path, init_path):
            with open(lua_path, "rb") as fb:
                raw = fb.read()
            self.assertNotIn(b"\r\n", raw, f"{os.path.basename(lua_path)} must use LF line endings")
            validate_lua_syntax_balance(raw.decode("utf-8"), label=os.path.relpath(lua_path, REPO_ROOT))

        with open(proto_path, "r", encoding="utf-8") as f:
            proto_src = f.read()
        for preset in ("mega_behemoth", "void_matriarch", "purrgatory_titan"):
            self.assertIn(preset, proto_src)
        for buff in ("rally_roar", "shatter_armor", "warding_bell"):
            self.assertIn(buff, proto_src)

        with open(init_path, "r", encoding="utf-8") as f:
            init_src = f.read()
        self.assertIn('mew.api.register("raid_events", api)', init_src)
        self.assertIn('mod.include("protocol.lua")', init_src)
        self.assertIn("mew.vs.setAutoEnd", init_src)
        for fn_name in (
            "listPresets",
            "getPreset",
            "listBuffs",
            "startLocalRaid",
            "hostOnlineRaid",
            "joinOnlineRaid",
            "pollOnlineRaid",
            "reportDamage",
            "sendSquadBuff",
            "closeOnlineRaid",
            "status",
            "getLog",
            "getHistory",
            "stop",
        ):
            self.assertRegex(
                init_src,
                rf"function\s+api\.{fn_name}\s*\(",
                f"raid_events/init.lua missing api.{fn_name}",
            )

    def test_tournament_arena_v020_seasonal_rulesets_and_online_exports(self) -> None:
        t_dir = os.path.join(REPO_ROOT, "mod", "lua_mods", "tournament_arena")
        manifest_path = os.path.join(t_dir, "mod.json")
        init_path = os.path.join(t_dir, "init.lua")

        with open(manifest_path, "r", encoding="utf-8") as f:
            manifest = json.load(f)
        validate_lua_mod_manifest(manifest, t_dir, expected_id="tournament_arena")
        self.assertEqual(manifest["version"], "0.2.0")

        with open(init_path, "rb") as fb:
            raw = fb.read()
        self.assertNotIn(b"\r\n", raw, "tournament_arena/init.lua must use LF line endings")
        src = raw.decode("utf-8")
        validate_lua_syntax_balance(src, label="mod/lua_mods/tournament_arena/init.lua")

        for ruleset in ("purrgatory_4v4", "draft_duel_1v1", "ironpaw_gauntlet", "chaos_blitz"):
            self.assertIn(ruleset, src)
        for fn_name in (
            "listRulesets",
            "getRuleset",
            "hostOnlineTournament",
            "joinOnlineTournament",
            "startOnlineTournament",
            "openOnlineMatchRoom",
            "spectateOnlineMatch",
            "reportOnlineMatchResult",
            "getOnlineTournament",
            "exportMatchReport",
        ):
            self.assertRegex(
                src,
                rf"function\s+api\.{fn_name}\s*\(",
                f"tournament_arena/init.lua missing v0.2.0 api.{fn_name}",
            )

    def test_tournaments_and_raids_doc_present(self) -> None:
        doc_path = os.path.join(REPO_ROOT, "docs", "tournaments_and_raids.md")
        self.assertTrue(os.path.isfile(doc_path), f"Missing {doc_path}")
        with open(doc_path, "r", encoding="utf-8") as f:
            doc = f.read()
        for token in (
            "SPECTATOR_READ_ONLY",
            "purrgatory_4v4",
            "mega_behemoth",
            "hostOnlineTournament",
            "hostOnlineRaid",
            "mod_storage/raid_events.json",
        ):
            self.assertIn(token, doc)


class TestV080LocalRelaySpectatorsRaidsAndTournaments(unittest.TestCase):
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

    def test_health_reports_v080_capabilities(self) -> None:
        status, health = http_request_json("GET", f"{self.relay.http_origin}/api/health")
        self.assertEqual(status, 200)
        self.assertTrue(health.get("ok"))
        caps = health.get("capabilities", [])
        for cap in ("matchmaking", "rooms", "spectators", "raids", "tournaments"):
            self.assertIn(cap, caps)

    def test_read_only_spectator_relay_receives_frames_and_rejects_spoofed_relay(self) -> None:
        # 1. Room with allowSpectators=true
        st, created = http_request_json(
            "POST",
            f"{self.relay.http_origin}/api/rooms",
            {
                "protocol": "modthemew",
                "mode": "tournament_4v4",
                "arena": "four_pillars",
                "hostName": "HostP1",
                "maxPlayers": 2,
                "isPublic": True,
                "allowSpectators": True,
                "gameVersion": "v1.1",
            },
        )
        self.assertEqual(st, 201)
        code = created["roomCode"]
        host_token = created["hostToken"]

        st_j, joined = http_request_json(
            "POST",
            f"{self.relay.http_origin}/api/rooms/{code}/join",
            {"playerName": "ChallengerP2", "protocol": "modthemew", "gameVersion": "v1.1"},
        )
        self.assertEqual(st_j, 200)

        st_sp, spec_info = http_request_json(
            "POST",
            f"{self.relay.http_origin}/api/rooms/{code}/spectate",
            {"playerName": "PurrgatoryCaster", "protocol": "modthemew", "gameVersion": "v1.1"},
        )
        self.assertEqual(st_sp, 200)
        self.assertEqual(spec_info["seat"], 0)
        self.assertEqual(spec_info["role"], "spectator")

        ws1_url = build_ws_url(self.relay.http_origin, created["wsPath"])
        ws2_url = build_ws_url(self.relay.http_origin, joined["wsPath"])
        ws_spec_url = build_ws_url(self.relay.http_origin, spec_info["wsPath"])

        with (
            SimpleWebSocketClient(ws1_url, auto_connect=True) as ws1,
            SimpleWebSocketClient(ws2_url, auto_connect=True) as ws2,
            SimpleWebSocketClient(ws_spec_url, auto_connect=True) as ws_spec,
        ):
            w1 = ws1.recv_json()
            w2 = ws2.recv_json()
            w_spec = ws_spec.recv_json()
            self.assertEqual(w1["op"], "welcome")
            self.assertEqual(w1.get("role"), "player")
            self.assertEqual(w2["op"], "welcome")
            self.assertEqual(w_spec["op"], "welcome")
            self.assertEqual(w_spec.get("role"), "spectator")
            self.assertEqual(w_spec.get("seat"), 0)

            # Drain join notifications on ws1 / ws2
            p1_notif = ws1.recv_json()
            self.assertEqual(p1_notif["op"], "peer_joined")
            s1_notif = ws1.recv_json()
            self.assertEqual(s1_notif["op"], "spectator_joined")
            self.assertEqual(s1_notif["spectatorCount"], 1)
            s2_notif = ws2.recv_json()
            self.assertEqual(s2_notif["op"], "spectator_joined")

            # Player 1 sends unicast relay frame to seat 2 -> both seat 2 AND spectator receive it
            ws1.send_json({
                "op": "relay",
                "type": "VS_HELLO",
                "payload": '{"ver":"0.8.0","from":"HostP1"}',
                "isBinary": False,
                "toSeat": 2,
            })
            rx_p2 = ws2.recv_json()
            rx_spec = ws_spec.recv_json()
            self.assertEqual(rx_p2["op"], "relay")
            self.assertEqual(rx_p2["type"], "VS_HELLO")
            self.assertEqual(rx_spec["op"], "relay")
            self.assertEqual(rx_spec["type"], "VS_HELLO")
            self.assertEqual(rx_spec["fromSeat"], 1)

            # Spectator attempts to spoof an outbound gameplay relay frame -> MUST be rejected with SPECTATOR_READ_ONLY
            ws_spec.send_json({
                "op": "relay",
                "type": "VS_ACTION",
                "payload": "SPOOF",
                "isBinary": False,
                "toSeat": 0,
            })
            err_frame = ws_spec.recv_json()
            self.assertEqual(err_frame["op"], "error")
            self.assertEqual(err_frame["code"], "SPECTATOR_READ_ONLY")

            # Verify players did NOT receive the spoofed frame by sending a sentinel ping on ws1
            ws1.send_json({"op": "ping", "ts": 9901})
            pong1 = ws1.recv_json()
            self.assertEqual(pong1, {"op": "pong", "ts": 9901})

        # Once all players disconnect, the room auto-closes cleanly (404 ROOM_NOT_FOUND)
        with self.assertRaises(MatchmakerHttpError) as closed_ctx:
            http_request_json("GET", f"{self.relay.http_origin}/api/rooms/{code}")
        self.assertEqual(closed_ctx.exception.status, 404)

        # 2. Room with allowSpectators=false rejects /spectate with 403 SPECTATORS_DISABLED
        st_priv, priv_room = http_request_json(
            "POST",
            f"{self.relay.http_origin}/api/rooms",
            {
                "protocol": "modthemew",
                "mode": "vs_1v1",
                "hostName": "PrivateHost",
                "maxPlayers": 2,
                "isPublic": False,
                "allowSpectators": False,
                "gameVersion": "v1.1",
            },
        )
        self.assertEqual(st_priv, 201)
        with self.assertRaises(MatchmakerHttpError) as ctx:
            http_request_json(
                "POST",
                f"{self.relay.http_origin}/api/rooms/{priv_room['roomCode']}/spectate",
                {"playerName": "Snooper"},
            )
        self.assertEqual(ctx.exception.status, 403)
        self.assertEqual(ctx.exception.code, "SPECTATORS_DISABLED")

        # Clean up unconnected private room via hostToken-authenticated /leave
        st_lv, lv = http_request_json(
            "POST",
            f"{self.relay.http_origin}/api/rooms/{priv_room['roomCode']}/leave",
            {"hostToken": priv_room["hostToken"]},
        )
        self.assertEqual(st_lv, 200)
        self.assertTrue(lv.get("ok"))

    def test_shared_hp_raid_lifecycle_phase_shift_defeat_and_host_close(self) -> None:
        st, created = http_request_json(
            "POST",
            f"{self.relay.http_origin}/api/raids",
            {
                "protocol": "modthemew",
                "bossPreset": "mega_behemoth",
                "maxHp": 300,
                "hostName": "RaidHost",
                "isPublic": True,
                "gameVersion": "v1.1",
            },
        )
        self.assertEqual(st, 201)
        code = created["raidCode"]
        host_token = created["hostToken"]
        self.assertEqual(created["raid"]["currentHp"], 300)
        self.assertEqual(created["raid"]["phaseIndex"], 0)

        # Public listing includes created raid
        st_l, listed = http_request_json("GET", f"{self.relay.http_origin}/api/raids?protocol=modthemew")
        self.assertEqual(st_l, 200)
        self.assertTrue(any(r["raidCode"] == code for r in listed["raids"]))

        # Second squad joins
        st_j, joined = http_request_json(
            "POST",
            f"{self.relay.http_origin}/api/raids/{code}/join",
            {"playerName": "Bob", "squadName": "Iron Paws"},
        )
        self.assertEqual(st_j, 200)
        self.assertEqual(joined["raid"]["participantCount"], 2)

        # Hit 120 dmg + cross-squad rally_roar buff -> HP drops 300 -> 180 (60% <= 66% threshold -> Phase 1 Armored Shell)
        st_d1, d1 = http_request_json(
            "POST",
            f"{self.relay.http_origin}/api/raids/{code}/damage",
            {
                "playerName": "Bob",
                "squadName": "Iron Paws",
                "damage": 120,
                "catName": "Mittens",
                "abilityName": "PowerPaw",
                "buff": {"type": "rally_roar", "label": "Rally Roar", "value": 4},
            },
        )
        self.assertEqual(st_d1, 200)
        self.assertEqual(d1["appliedDamage"], 120)
        self.assertTrue(d1["phaseChanged"])
        self.assertEqual(d1["newPhaseIndex"], 1)
        self.assertEqual(d1["newPhaseName"], "Armored Shell")
        self.assertFalse(d1["defeated"])
        self.assertEqual(d1["raid"]["currentHp"], 180)
        self.assertEqual(len(d1["raid"]["squadBuffs"]), 1)

        # Finishing hit 250 dmg -> clamps to remaining 180, defeats boss!
        st_d2, d2 = http_request_json(
            "POST",
            f"{self.relay.http_origin}/api/raids/{code}/damage",
            {"playerName": "RaidHost", "damage": 250, "catName": "Rex"},
        )
        self.assertEqual(st_d2, 200)
        self.assertEqual(d2["appliedDamage"], 180)
        self.assertTrue(d2["defeated"])
        self.assertEqual(d2["raid"]["currentHp"], 0)
        self.assertEqual(d2["raid"]["status"], "defeated")
        self.assertEqual(d2["raid"]["defeatedBy"], "RaidHost")

        # Close requires valid hostToken (missing -> 401, wrong -> 403, valid -> 200)
        with self.assertRaises(MatchmakerHttpError) as no_tok:
            http_request_json("POST", f"{self.relay.http_origin}/api/raids/{code}/close", {})
        self.assertEqual(no_tok.exception.status, 401)

        with self.assertRaises(MatchmakerHttpError) as bad_tok:
            http_request_json(
                "POST",
                f"{self.relay.http_origin}/api/raids/{code}/close",
                {"hostToken": "wrong-token"},
            )
        self.assertEqual(bad_tok.exception.status, 403)

        st_cl, closed = http_request_json(
            "POST",
            f"{self.relay.http_origin}/api/raids/{code}/close",
            {"hostToken": host_token},
        )
        self.assertEqual(st_cl, 200)
        self.assertTrue(closed.get("ok"))

    def test_online_tournament_4_entrant_bracket_room_and_champion(self) -> None:
        st, created = http_request_json(
            "POST",
            f"{self.relay.http_origin}/api/tournaments",
            {
                "protocol": "modthemew",
                "name": "Purrgatory Test Cup",
                "format": "tournament_4v4",
                "ruleset": "purrgatory_4v4",
                "hostName": "Organizer",
                "maxEntrants": 4,
                "isPublic": True,
                "gameVersion": "v1.1",
            },
        )
        self.assertEqual(st, 201)
        code = created["tournamentCode"]
        host_token = created["hostToken"]

        # Register 4 squads
        for idx, (pname, tname) in enumerate(
            [
                ("Alice", "Catnip Kings"),
                ("Bob", "Alley Bruisers"),
                ("Cara", "Void Whiskers"),
                ("Dan", "Iron Claws"),
            ],
            start=1,
        ):
            st_j, joined = http_request_json(
                "POST",
                f"{self.relay.http_origin}/api/tournaments/{code}/join",
                {"playerName": pname, "teamName": tname},
            )
            self.assertEqual(st_j, 200)
            self.assertEqual(joined["seed"], idx)

        # Unauthorized /start rejected
        with self.assertRaises(MatchmakerHttpError) as unauth:
            http_request_json("POST", f"{self.relay.http_origin}/api/tournaments/{code}/start", {})
        self.assertEqual(unauth.exception.status, 401)

        # Organizer starts tournament -> 3 matches seeded (R1M1 1v4, R1M2 2v3, R2M3 final)
        st_s, started = http_request_json(
            "POST",
            f"{self.relay.http_origin}/api/tournaments/{code}/start",
            {"hostToken": host_token},
        )
        self.assertEqual(st_s, 200)
        self.assertEqual(started["tournament"]["status"], "in_progress")
        self.assertEqual(len(started["tournament"]["matches"]), 3)

        # Open spectator-enabled match room for Match #1
        st_r, room_res = http_request_json(
            "POST",
            f"{self.relay.http_origin}/api/tournaments/{code}/match/1/room",
            {"hostToken": host_token},
        )
        self.assertEqual(st_r, 201)
        self.assertTrue(room_res["room"]["allowSpectators"])
        self.assertIn("role=spectator", room_res["room"]["spectateWsPath"])
        match_room_code = room_res["room"]["roomCode"]
        match_room_token = room_res["room"]["hostToken"]

        # Report R1M1 (seed 4 beats seed 1), R1M2 (seed 2 beats seed 3), and Final M3 (seed 4 wins champion)
        st_m1, r1 = http_request_json(
            "POST",
            f"{self.relay.http_origin}/api/tournaments/{code}/match/1/result",
            {"hostToken": host_token, "winnerSeed": 4, "turns": 7, "reason": "ko_elimination"},
        )
        self.assertEqual(st_m1, 200)
        self.assertFalse(r1["championCrowned"])

        st_m2, r2 = http_request_json(
            "POST",
            f"{self.relay.http_origin}/api/tournaments/{code}/match/2/result",
            {"hostToken": host_token, "winnerSeed": 2, "turns": 9, "reason": "ko_elimination"},
        )
        self.assertEqual(st_m2, 200)
        self.assertFalse(r2["championCrowned"])

        st_m3, r3 = http_request_json(
            "POST",
            f"{self.relay.http_origin}/api/tournaments/{code}/match/3/result",
            {"hostToken": host_token, "winnerSeed": 4, "turns": 11, "reason": "ko_elimination"},
        )
        self.assertEqual(st_m3, 200)
        self.assertTrue(r3["championCrowned"])
        self.assertEqual(r3["tournament"]["status"], "completed")
        self.assertEqual(r3["tournament"]["championSeed"], 4)
        self.assertEqual(r3["tournament"]["championTeam"], "Iron Claws")

        # Clean up match room
        http_request_json(
            "POST",
            f"{self.relay.http_origin}/api/rooms/{match_room_code}/leave",
            {"hostToken": match_room_token},
        )


if __name__ == "__main__":
    unittest.main()
