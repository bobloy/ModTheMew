"""Offline unit and contract tests for Open-Source Mod-Compatible Co-op Campaign (`coop_campaign`)."""

from __future__ import annotations

import json
import os
import re
import unittest
from typing import Any

from tests.validators import (
    REPO_ROOT,
    kahn_topological_sort_mods,
    validate_lua_mod_manifest,
    validate_lua_syntax_balance,
)

COOP_DIR = os.path.join(REPO_ROOT, "mod", "lua_mods", "coop_campaign")
COOP_MANIFEST_PATH = os.path.join(COOP_DIR, "mod.json")
COOP_PROTOCOL_PATH = os.path.join(COOP_DIR, "protocol.lua")
COOP_INIT_PATH = os.path.join(COOP_DIR, "init.lua")
COOP_GUIDE_PATH = os.path.join(REPO_ROOT, "docs", "coop_guide.md")

REQUIRED_WIRE_MESSAGES = (
    "COOP_HELLO",
    "COOP_SEAT",
    "COOP_CAT_BLOB",
    "COOP_ADVENTURE_BOX",
    "COOP_MAP_VOTE",
    "COOP_MAP_NODE",
    "COOP_SHOP_BUY",
    "COOP_LEVELUP",
    "COOP_WORLD_EVENT",
    "COOP_PASS_DAY",
    "COOP_ACTION",
    "COOP_SYNC_HASH",
    "COOP_SNAPSHOT",
    "COOP_RUN_RECONCILE",
    "COOP_MOD_SYNC",
)


# ── Pure-Python Reference Implementation of `coop_campaign/protocol.lua` Wire Spec ──

_RESERVED_BYTES = frozenset(b"%;=,:|")


def py_coop_escape(val: Any) -> str:
    """Reference percent-encoder matching `protocol.escape` in `protocol.lua`."""
    if val is None:
        return ""
    raw = str(val).encode("utf-8")
    out: list[str] = []
    for b in raw:
        if b < 32 or b == 127 or b in _RESERVED_BYTES:
            out.append(f"%{b:02X}")
        else:
            out.append(chr(b) if b < 128 else f"__BYTE_{b}__")
    # Preserve multi-byte UTF-8 sequences verbatim while escaping reserved ASCII bytes
    if "__BYTE_" not in "".join(out):
        return "".join(out)
    buf = bytearray()
    for b in raw:
        if b < 32 or b == 127 or b in _RESERVED_BYTES:
            buf.extend(f"%{b:02X}".encode("ascii"))
        else:
            buf.append(b)
    return buf.decode("utf-8")


def py_coop_unescape(val: str) -> str:
    """Reference percent-decoder matching `protocol.unescape` in `protocol.lua`."""
    if not val:
        return ""
    raw = val.encode("utf-8")
    out = bytearray()
    i = 0
    n = len(raw)
    while i < n:
        if raw[i] == ord("%") and i + 2 < n:
            hex_slice = raw[i + 1 : i + 3]
            try:
                out.append(int(hex_slice.decode("ascii"), 16))
                i += 3
                continue
            except ValueError:
                pass
        out.append(raw[i])
        i += 1
    return out.decode("utf-8")


def py_encode_kv(fields: dict[str, Any]) -> str:
    """Deterministic sorted-key KV wire encoder matching `protocol.encodeKv`."""
    chunks: list[str] = []
    for k in sorted(str(key) for key, v in fields.items() if v is not None):
        v = fields[k]
        if isinstance(v, bool):
            s_val = "1" if v else "0"
        else:
            s_val = str(v)
        chunks.append(f"{py_coop_escape(k)}={py_coop_escape(s_val)}")
    return ";".join(chunks)


def py_decode_kv(payload: str) -> dict[str, str]:
    """Deterministic KV wire decoder matching `protocol.decodeKv`."""
    out: dict[str, str] = {}
    if not payload:
        return out
    for pair in payload.split(";"):
        if not pair:
            continue
        eq = pair.find("=")
        if eq > 0:
            out[py_coop_unescape(pair[:eq])] = py_coop_unescape(pair[eq + 1 :])
    return out


def py_encode_list(items: list[Any]) -> str:
    if not items:
        return "0:"
    escaped = [py_coop_escape(str(x)) for x in items]
    return f"{len(escaped)}:" + ",".join(escaped)


def py_decode_list(encoded: str) -> list[str]:
    if not encoded or ":" not in encoded:
        return []
    cnt_str, body = encoded.split(":", 1)
    cnt = int(cnt_str)
    if cnt <= 0:
        return []
    parts = body.split(",")
    return [py_coop_unescape(p) for p in parts[:cnt]]


def py_encode_seat_players(players: dict[int, str]) -> str:
    entries: list[str] = []
    for seat in sorted(s for s in players if 1 <= int(s) <= 4):
        entries.append(f"{int(seat)}:{py_coop_escape(players[seat])}")
    return "|".join(entries)


def py_decode_seat_players(encoded: str) -> dict[int, str]:
    out: dict[int, str] = {}
    if not encoded:
        return out
    for chunk in encoded.split("|"):
        if ":" in chunk:
            s_str, name_enc = chunk.split(":", 1)
            seat = int(s_str)
            if 1 <= seat <= 4:
                out[seat] = py_coop_unescape(name_enc)
    return out


def py_encode_cat_ownership(owners: dict[int, list[Any]]) -> str:
    entries: list[str] = []
    for seat in sorted(s for s in owners if 1 <= int(s) <= 4):
        ids = ",".join(py_coop_escape(str(cid)) for cid in owners[seat])
        entries.append(f"{int(seat)}:{ids}")
    return "|".join(entries)


def py_decode_cat_ownership(encoded: str) -> tuple[dict[int, list[str]], dict[str, int]]:
    cat_owners: dict[int, list[str]] = {}
    owner_by_cat: dict[str, int] = {}
    if not encoded:
        return cat_owners, owner_by_cat
    for chunk in encoded.split("|"):
        if ":" in chunk:
            s_str, body = chunk.split(":", 1)
            seat = int(s_str)
            if 1 <= seat <= 4:
                ids: list[str] = []
                if body:
                    for tok in body.split(","):
                        cid = py_coop_unescape(tok)
                        if cid:
                            ids.append(cid)
                            owner_by_cat[cid] = seat
                cat_owners[seat] = ids
    return cat_owners, owner_by_cat


def py_encode_typed_value(val: Any, depth: int = 0) -> str:
    """Reference recursive typed value codec matching `protocol.encodeValue`."""
    if depth > 6:
        return "S:" + py_coop_escape(str(val))
    if val is None:
        return "N:"
    if isinstance(val, bool):
        return "B:1" if val else "B:0"
    if isinstance(val, (int, float)):
        return f"D:{val}"
    if isinstance(val, str):
        return "S:" + py_coop_escape(val)
    if isinstance(val, list):
        as_tbl = {i + 1: item for i, item in enumerate(val)}
        return py_encode_typed_value(as_tbl, depth)
    if isinstance(val, dict):
        tagged: list[tuple[str, Any]] = []
        for k, v in val.items():
            if isinstance(k, int):
                tagged.append((f"I:{k}", v))
            elif isinstance(k, str):
                tagged.append((f"K:{k}", v))
        tagged.sort(key=lambda pair: pair[0])
        encoded_pairs = [
            f"{py_coop_escape(tag)}={py_coop_escape(py_encode_typed_value(v, depth + 1))}"
            for tag, v in tagged
        ]
        return f"T:{len(encoded_pairs)}:" + ",".join(encoded_pairs)
    return "S:" + py_coop_escape(str(val))


def py_decode_typed_value(encoded: str, depth: int = 0) -> Any:
    """Reference recursive typed value decoder matching `protocol.decodeValue`."""
    if not encoded or len(encoded) < 2 or depth > 7:
        return None
    prefix, rest = encoded[:2], encoded[2:]
    if prefix == "N:":
        return None
    if prefix == "B:":
        return rest == "1"
    if prefix == "D:":
        return int(rest) if re.fullmatch(r"-?\d+", rest) else float(rest)
    if prefix == "S:":
        return py_coop_unescape(rest)
    if prefix == "T:":
        cnt_str, body = rest.split(":", 1)
        cnt = int(cnt_str)
        if cnt <= 0:
            return {}
        out: dict[Any, Any] = {}
        for pair in body.split(",")[:cnt]:
            eq = pair.find("=")
            if eq > 0:
                k_tag = py_coop_unescape(pair[:eq])
                v_enc = py_coop_unescape(pair[eq + 1 :])
                key: Any = int(k_tag[2:]) if k_tag.startswith("I:") else k_tag[2:]
                out[key] = py_decode_typed_value(v_enc, depth + 1)
        return out
    return py_coop_unescape(encoded)


def py_pack_envelope(msg_type: str, payload: str) -> str:
    if not msg_type:
        raise ValueError("msgType required")
    return f"MTMCOOP/1|{msg_type}|{payload}"


def py_unpack_envelope(raw_frame: str) -> tuple[str | None, str]:
    p1 = raw_frame.find("|")
    if p1 == -1:
        return None, "missing envelope prefix separator"
    hdr = raw_frame[:p1]
    if hdr != "MTMCOOP/1":
        return None, f"unsupported envelope header: {hdr}"
    p2 = raw_frame.find("|", p1 + 1)
    if p2 == -1 or p2 == p1 + 1:
        return None, "missing envelope msgType"
    return raw_frame[p1 + 1 : p2], raw_frame[p2 + 1 :]


def py_resolve_map_vote(votes_by_seat: dict[int, str], host_seat: int = 1) -> dict[str, Any]:
    """Reference 2-4 player route vote resolver with deterministic host tiebreak."""
    tallies: dict[str, int] = {}
    lowest_seat: dict[str, int] = {}
    norm_votes: dict[int, str] = {}

    for seat, node in votes_by_seat.items():
        if 1 <= seat <= 4 and node:
            norm_votes[seat] = node
            tallies[node] = tallies.get(node, 0) + 1
            if node not in lowest_seat or seat < lowest_seat[node]:
                lowest_seat[node] = seat

    if not tallies:
        return {"winner": None, "votes": 0, "tiebroken": False, "tallies": tallies}

    max_votes = max(tallies.values())
    top_nodes = [n for n, c in tallies.items() if c == max_votes]
    if len(top_nodes) == 1:
        return {"winner": top_nodes[0], "votes": max_votes, "tiebroken": False, "tallies": tallies}

    host_vote = norm_votes.get(host_seat)
    if host_vote in top_nodes:
        return {"winner": host_vote, "votes": max_votes, "tiebroken": True, "tallies": tallies}

    top_nodes.sort(key=lambda n: (lowest_seat.get(n, 99), n))
    return {"winner": top_nodes[0], "votes": max_votes, "tiebroken": True, "tallies": tallies}


class TestCoopCampaignPackage(unittest.TestCase):
    def test_coop_manifest_schema_and_standalone_topological_load(self) -> None:
        self.assertTrue(os.path.isfile(COOP_MANIFEST_PATH), f"Missing {COOP_MANIFEST_PATH}")
        with open(COOP_MANIFEST_PATH, "r", encoding="utf-8") as f:
            manifest = json.load(f)

        validate_lua_mod_manifest(manifest, COOP_DIR, expected_id="coop_campaign")
        self.assertEqual(manifest["id"], "coop_campaign")
        self.assertEqual(manifest["title"], "ModTheMew Open Co-op Campaign")
        self.assertEqual(manifest["version"], "0.1.0")
        self.assertEqual(manifest["entry"], "init.lua")
        self.assertEqual(
            manifest["dependencies"],
            [],
            "coop_campaign must have dependencies=[] so players can run Co-op standalone without VS mods",
        )
        self.assertTrue(manifest.get("enabled", True))

        # Must load standalone with zero other mods installed
        self.assertEqual(kahn_topological_sort_mods([manifest]), ["coop_campaign"])

        # Must also sort cleanly when third-party gameplay mods declare loadAfter=["coop_campaign"]
        third_party = {
            "id": "weather_plus",
            "dependencies": [],
            "loadAfter": ["coop_campaign"],
            "enabled": True,
        }
        self.assertEqual(
            kahn_topological_sort_mods([third_party, manifest]),
            ["coop_campaign", "weather_plus"],
        )

    def test_lua_syntax_balance_and_moonsharp_lua52_compatibility(self) -> None:
        for path in (COOP_PROTOCOL_PATH, COOP_INIT_PATH):
            self.assertTrue(os.path.isfile(path), f"Missing {path}")
            with open(path, "r", encoding="utf-8") as f:
                src = f.read()
            validate_lua_syntax_balance(src, label=os.path.relpath(path, REPO_ROOT))

            # Guard against Lua 5.3+ integer division (`//`) or hex string escapes (`\x1F`) unsupported by MoonSharp
            stripped_comments = re.sub(r"--[^\n]*", "", src)
            self.assertNotIn(r"\x", stripped_comments, f"Avoid \\xNN escapes in MoonSharp Lua 5.2: {path}")
            self.assertNotIn("//", stripped_comments, f"Avoid Lua 5.3 '//' operator in MoonSharp Lua 5.2: {path}")

    def test_protocol_lua_declares_all_15_wire_messages_builders_and_parsers(self) -> None:
        with open(COOP_PROTOCOL_PATH, "r", encoding="utf-8") as f:
            proto_src = f.read()

        for wire_msg in REQUIRED_WIRE_MESSAGES:
            self.assertIn(f'"{wire_msg}"', proto_src, f"protocol.lua missing wire constant {wire_msg}")

        expected_fn_pairs = (
            ("buildHello", "parseHello"),
            ("buildSeat", "parseSeat"),
            ("buildCatBlob", "parseCatBlob"),
            ("buildAdventureBox", "parseAdventureBox"),
            ("buildMapVote", "parseMapVote"),
            ("buildMapNode", "parseMapNode"),
            ("buildShopBuy", "parseShopBuy"),
            ("buildLevelUp", "parseLevelUp"),
            ("buildWorldEvent", "parseWorldEvent"),
            ("buildPassDay", "parsePassDay"),
            ("buildAction", "parseAction"),
            ("buildSyncHash", "parseSyncHash"),
            ("buildSnapshot", "parseSnapshot"),
            ("buildRunReconcile", "parseRunReconcile"),
            ("buildModSync", "parseModSync"),
        )
        for build_fn, parse_fn in expected_fn_pairs:
            self.assertRegex(
                proto_src,
                rf"function\s+protocol\.{build_fn}\s*\(",
                f"protocol.lua missing builder {build_fn}",
            )
            self.assertRegex(
                proto_src,
                rf"function\s+protocol\.{parse_fn}\s*\(",
                f"protocol.lua missing parser {parse_fn}",
            )

        for helper_fn in (
            "escape",
            "unescape",
            "encodeKv",
            "decodeKv",
            "encodeList",
            "decodeList",
            "encodeSeatPlayers",
            "decodeSeatPlayers",
            "encodeCatOwnership",
            "decodeCatOwnership",
            "resolveMapVote",
            "packEnvelope",
            "unpackEnvelope",
            "build",
            "parse",
        ):
            self.assertRegex(
                proto_src,
                rf"(?:function\s+protocol\.{helper_fn}\s*\(|protocol\.{helper_fn}\s*=)",
                f"protocol.lua missing helper {helper_fn}",
            )

        # Verify integrations with C# codecs inside protocol.lua
        self.assertIn("mew.sync.encodeAction", proto_src)
        self.assertIn("mew.sync.decodeAction", proto_src)
        self.assertIn("mew.sync.encodeSnapshot", proto_src)
        self.assertIn("mew.net.parseCatBlob", proto_src)

    def test_init_lua_public_api_hooks_sync_and_mod_compatibility_contracts(self) -> None:
        with open(COOP_INIT_PATH, "r", encoding="utf-8") as f:
            init_src = f.read()

        # Module loading & cross-mod API registration
        self.assertIn('mod.include("protocol.lua")', init_src)
        self.assertIn('mew.api.register("coop_campaign", api)', init_src)

        # Required exported API functions
        required_api_methods = (
            # Session lifecycle
            "host",
            "join",
            "disconnect",
            "getState",
            "status",
            # Seat & cat ownership
            "assignCat",
            "autoAssignParty",
            "getCatOwner",
            "sendLocalCat",
            "spawnRemoteCat",
            # Campaign voting, snapshot recovery & post-run reconciliation
            "voteMapNode",
            "broadcastSnapshot",
            "reconcileRun",
            "getReconcileHistory",
            "clearReconcileHistory",
            "getPreferences",
            "setPreferences",
            "handleWireMessage",
            # Mod-Compatible Multiplayer API
            "registerModSync",
            "unregisterModSync",
            "broadcastModSync",
            "listModSyncChannels",
        )
        for fn_name in required_api_methods:
            self.assertRegex(
                init_src,
                rf"function\s+api\.{fn_name}\s*\(",
                f"coop_campaign/init.lua missing required API method api.{fn_name}",
            )

        # Required Combat, Campaign & Network hook subscriptions
        required_hooks = (
            "combat.beginTurn",
            "combat.enqueueAction",
            "combat.endTurn",
            "combat.nextTurn",
            "combat.characterDie",
            "combat.fightEnd",
            "adventureBox.placeCat",
            "adventureBox.depart",
            "map.enterNode",
            "shop.buyItem",
            "levelUp.selectOption",
            "worldEvent.doResult",
            "house.passDay",
            "save.afterSave",
            "ui.sceneChanged",
            "net.connected",
            "net.disconnected",
            "net.message",
            "net.p2p",
        )
        for hook_name in required_hooks:
            self.assertIn(f'"{hook_name}"', init_src, f"init.lua missing hook subscription for '{hook_name}'")

        # Turn lock, MTMA injection + fallback, BoardSync snapshot healing, separate-house blobs, storage & fault isolation
        required_runtime_calls = (
            "mew.sync.setTurnLock",
            "mew.sync.setControlLock",
            "mew.sync.injectPortableAction",
            "mew.sync.injectAction",
            "mew.sync.encodeSnapshot",
            "mew.sync.applyHostSnapshot",
            "mew.net.sendCatBlob",
            "mew.net.parseCatBlob",
            "mew.net.p2p.createLobby",
            "mew.net.p2p.joinLobby",
            "mew.vs.spawnFromBlob",
            "mod.config",
            "mod.storage",
            "applyingRemote",
            "withRemoteGuard",
            "19460",
            "houseMode",
            "defaultPort",
            "playerName",
            "autoCorrectDesync",
        )
        for token in required_runtime_calls:
            self.assertIn(token, init_src, f"init.lua missing required Co-op integration token '{token}'")

    def test_wire_protocol_escaping_determinism_and_envelope_roundtrip(self) -> None:
        # Adversarial strings containing every reserved wire delimiter, percent signs, newlines, and UTF-8
        tricky_values = [
            "",
            "%",
            "%%",
            "a=1;b=2,c:3|d%25\ne\rf\t",
            "Señor Whiskers;Lv=9|100% Crit, #1:Boss",
            '{"ability":"Furball","tags":["fire","aoe;2"],"mult":1.5}',
        ]
        for s in tricky_values:
            enc = py_coop_escape(s)
            for forbidden in (";", "=", ",", ":", "|", "\n", "\r", "\t"):
                self.assertNotIn(forbidden, enc)
            self.assertEqual(py_coop_unescape(enc), s)

        # Deterministic sorted-key KV encoding regardless of insertion order
        pkt_a = py_encode_kv({"playerName": "Alice;Host=1", "houseMode": "separate", "maxPlayers": 4, "protoVer": 1})
        pkt_b = py_encode_kv({"maxPlayers": 4, "protoVer": 1, "houseMode": "separate", "playerName": "Alice;Host=1"})
        self.assertEqual(pkt_a, pkt_b)
        decoded_kv = py_decode_kv(pkt_a)
        self.assertEqual(decoded_kv["playerName"], "Alice;Host=1")
        self.assertEqual(decoded_kv["houseMode"], "separate")
        self.assertEqual(decoded_kv["maxPlayers"], "4")

        # Empty list vs single-empty-string list vs delimiter-heavy list bijection
        self.assertEqual(py_decode_list(py_encode_list([])), [])
        self.assertEqual(py_decode_list(py_encode_list([""])), [""])
        self.assertEqual(py_decode_list(py_encode_list(["", ""])), ["", ""])
        loot = ["IronClaw", "Collar:Mage,Lv=3", "Potion|Heal;50%"]
        self.assertEqual(py_decode_list(py_encode_list(loot)), loot)

        # Seat roster & cat ownership map round-trip (2-4 players)
        players = {3: "Charlie|P3", 1: "Alice:Host", 2: "Bob;2", 4: "Dana=4"}
        self.assertEqual(py_decode_seat_players(py_encode_seat_players(players)), players)

        owners = {1: ["101", "102"], 2: ["205"], 3: [], 4: ["409", "410"]}
        dec_owners, by_cat = py_decode_cat_ownership(py_encode_cat_ownership(owners))
        self.assertEqual(dec_owners, owners)
        self.assertEqual(by_cat, {"101": 1, "102": 1, "205": 2, "409": 4, "410": 4})

        # Nested typed Lua table round-trip for COOP_MOD_SYNC and COOP_RUN_RECONCILE catDeltas
        mod_payload = {
            "hazard": "acid_rain;tier=2",
            "turnsLeft": 3,
            "active": True,
            "affixes": {1: "corrosive,50%", 2: "slippery|wet"},
            "bonus": -4,
        }
        mod_wire = py_encode_kv({
            "modId": "weather_plus",
            "senderSeat": 1,
            "seq": 7,
            "event": "weather_tick",
            "dataType": "table",
            "data": py_encode_typed_value(mod_payload),
        })
        env = py_pack_envelope("COOP_MOD_SYNC", mod_wire)
        unpacked_type, unpacked_body = py_unpack_envelope(env)
        self.assertEqual(unpacked_type, "COOP_MOD_SYNC")
        parsed_mod_kv = py_decode_kv(unpacked_body)
        self.assertEqual(parsed_mod_kv["modId"], "weather_plus")
        self.assertEqual(py_decode_typed_value(parsed_mod_kv["data"]), mod_payload)

        # Malformed P2P envelope rejection
        bad_type, _ = py_unpack_envelope("GARBAGE|COOP_HELLO|x=1")
        self.assertIsNone(bad_type)
        bad_type2, _ = py_unpack_envelope("MTMCOOP/1||x=1")
        self.assertIsNone(bad_type2)

    def test_route_voting_plurality_and_host_tiebreak_2_to_4_players(self) -> None:
        # 3-player plurality win (2 vs 1, no tiebreak needed)
        res_plurality = py_resolve_map_vote({1: "shop_2", 2: "boss_3", 3: "boss_3"}, host_seat=1)
        self.assertEqual(res_plurality["winner"], "boss_3")
        self.assertEqual(res_plurality["votes"], 2)
        self.assertFalse(res_plurality["tiebroken"])

        # 2-player 1v1 tie -> host (seat 1) wins tiebreak
        res_2p_tie = py_resolve_map_vote({1: "event_left", 2: "elite_right"}, host_seat=1)
        self.assertEqual(res_2p_tie["winner"], "event_left")
        self.assertEqual(res_2p_tie["votes"], 1)
        self.assertTrue(res_2p_tie["tiebroken"])

        # 4-player 2v2 tie -> host's side (seats 1 & 4 vs seats 2 & 3) wins tiebreak
        res_4p_tie = py_resolve_map_vote(
            {1: "cat_shrine", 2: "hard_fight", 3: "hard_fight", 4: "cat_shrine"},
            host_seat=1,
        )
        self.assertEqual(res_4p_tie["winner"], "cat_shrine")
        self.assertEqual(res_4p_tie["votes"], 2)
        self.assertTrue(res_4p_tie["tiebroken"])

        # 3-player tie where host voted C (1 vote) and seats 2 & 3 voted A and B -> lowest seat (seat 1 = C)
        res_3way = py_resolve_map_vote({1: "node_c", 2: "node_a", 3: "node_b"}, host_seat=1)
        self.assertEqual(res_3way["winner"], "node_c")
        self.assertTrue(res_3way["tiebroken"])

        # Non-host tie (host abstained; seats 2 and 3 tied 1-1) -> lowest voter seat (seat 2) breaks tie deterministically
        res_no_host = py_resolve_map_vote({2: "route_west", 3: "route_east"}, host_seat=1)
        self.assertEqual(res_no_host["winner"], "route_west")
        self.assertTrue(res_no_host["tiebroken"])

        # Empty vote table returns winner=None cleanly
        res_empty = py_resolve_map_vote({}, host_seat=1)
        self.assertIsNone(res_empty["winner"])
        self.assertEqual(res_empty["votes"], 0)
        self.assertFalse(res_empty["tiebroken"])

    def test_negative_lua_and_manifest_mutations_caught(self) -> None:
        with open(COOP_MANIFEST_PATH, "r", encoding="utf-8") as f:
            manifest = json.load(f)

        # Manifest with missing entry script fails validation
        bad_manifest = dict(manifest, entry="missing_entry.lua")
        with self.assertRaisesRegex(ValueError, "entry file does not exist"):
            validate_lua_mod_manifest(bad_manifest, COOP_DIR, expected_id="coop_campaign")

        # Unbalanced Lua block in protocol/init fails validation
        with self.assertRaisesRegex(ValueError, "unclosed Lua 'function' block"):
            validate_lua_syntax_balance("function protocol.broken()\n  local x = 1\n", label="protocol.lua")

    def test_coop_guide_documentation_completeness(self) -> None:
        self.assertTrue(os.path.isfile(COOP_GUIDE_PATH), f"Missing {COOP_GUIDE_PATH}")
        with open(COOP_GUIDE_PATH, "r", encoding="utf-8") as f:
            guide = f.read()

        self.assertGreater(len(guide), 2500)
        # Verify balanced fenced code blocks
        fence_count = len(re.findall(r"^```", guide, flags=re.MULTILINE))
        self.assertEqual(fence_count % 2, 0, f"Unbalanced markdown code fences in {COOP_GUIDE_PATH}")

        required_topics = (
            "Shared-House",
            "Separate-House",
            "19460",
            "MTM-S-",
            "coop.host",
            "coop.join",
            "coop.assignCat",
            "coop.autoAssignParty",
            "coop.sendLocalCat",
            "coop.spawnRemoteCat",
            "coop.voteMapNode",
            "coop.registerModSync",
            "coop.broadcastModSync",
            "coop.unregisterModSync",
            "coop.listModSyncChannels",
            "mod.storage",
            "mod.config",
            "COOP_RUN_RECONCILE",
            "COOP_MOD_SYNC",
            "COOP_SNAPSHOT",
        )
        for topic in required_topics:
            self.assertIn(topic, guide, f"docs/coop_guide.md missing coverage of '{topic}'")


if __name__ == "__main__":
    unittest.main()
