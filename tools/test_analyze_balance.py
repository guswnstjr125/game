#!/usr/bin/env python3
"""analyze_balance.py 집계. 기대값은 손으로 센 것이다."""
import json
import tempfile
import unittest
from pathlib import Path

import analyze_balance as balance


def battle(floor, node, kind, outcome, turns, net):
    return {
        "floor": floor,
        "node": node,
        "kind": kind,
        "outcome": outcome,
        "turns": turns,
        "netHp": net,
    }


def metric(known, played, failed, summon, burn, poison, queue=False):
    return {
        "cardPlaysKnown": known,
        "played": played,
        "failed": failed,
        "summonCardPlays": summon,
        "sacrifices": 1,
        "fusions": 0,
        "allyDeaths": 0,
        "allySacrificeDeaths": 0,
        "enemyDeaths": 1,
        "burnDamage": burn,
        "poisonDamage": poison,
        "executeKills": 0,
        "queueEmergency": queue,
        "triggerDropped": False,
        "actionLimit": False,
    }


def sample_runs():
    victory = {
        "classId": "NEC",
        "seed": 2026,
        "policy": "nec-v1",
        "status": "RunVictory",
        "reason": None,
        "battles": [
            battle(1, 1, "Battle", "Victory", 4, -4),
            battle(1, 5, "Elite", "Victory", 8, -6),
            battle(1, 9, "Boss", "Victory", 6, -10),
            battle(5, 9, "Boss", "Victory", 1, -5),
        ],
        "run": {"floorReached": 5, "nodesCompleted": 45, "hp": 50, "gold": 100},
        "metrics": {
            "directDamage": None,
            "heal": None,
            "cardDamage": None,
            "tokenSummons": None,
            "revives": None,
            "ownedRelics": ["REL_BLOOD_CHALICE", "REL_BOSS_1F"],
            "battles": [
                metric(True, {"NEC_ACT_001": 2}, {"NEC_SKL_009": 1}, 2, 3, 4, True),
                metric(True, {}, {}, 0, 0, 0),
                metric(True, {}, {}, 0, 0, 0),
                metric(True, {}, {}, 0, 0, 0),
            ],
        },
        "_requestedPolicy": "class-v1",
        "_fileScope": "floor",
        "_fileMaxFloor": 5,
    }
    ele_hp = {
        "classId": "ELE",
        "seed": 2026,
        "policy": "ele-v1",
        "status": "Defeat",
        "reason": "HPDepleted",
        "battles": [
            battle(1, 1, "Battle", "Victory", 3, -2),
            battle(1, 5, "Elite", "Defeat", 6, -40),
        ],
        "run": {"floorReached": 1, "nodesCompleted": 4, "hp": 0, "gold": 10},
        "metrics": {
            "ownedRelics": ["REL_CORRUPT_CHALICE"],
            "battles": [
                metric(True, {"ELE_SKL_001": 4}, {}, 1, 10, 0),
                metric(True, {}, {}, 0, 0, 0),
            ],
        },
        "_requestedPolicy": "class-v1",
        "_fileScope": "floor",
        "_fileMaxFloor": 5,
    }
    ele_turn = {
        "classId": "ELE",
        "seed": 2027,
        "policy": "ele-v1",
        "status": "Defeat",
        "reason": "CoreTurnLimit",
        "battles": [
            battle(1, 1, "Battle", "Victory", 5, 0),
            battle(1, 5, "Elite", "Defeat", 30, -5),
        ],
        "run": {"floorReached": 1, "nodesCompleted": 4, "hp": 40, "gold": 12},
        "metrics": {
            "ownedRelics": ["REL_CORRUPT_CHALICE"],
            "battles": [
                metric(False, {}, {}, None, 1, 2),
                metric(False, {}, {}, None, 0, 0),
            ],
        },
        "_requestedPolicy": "class-v1",
        "_fileScope": "floor",
        "_fileMaxFloor": 5,
    }
    error = {
        "classId": "NEC",
        "seed": 2027,
        "policy": "nec-v1",
        "status": "Error",
        "reason": "IOException: disk",
        "battles": [],
        "run": {"floorReached": 0, "nodesCompleted": 0, "hp": 0, "gold": 0},
        "metrics": None,
        "_requestedPolicy": "class-v1",
        "_fileScope": "floor",
        "_fileMaxFloor": 5,
    }
    return [victory, ele_hp, ele_turn, error]


class AggregateTests(unittest.TestCase):
    def setUp(self):
        self.result = balance.aggregate(sample_runs())
        self.by = {
            (row["resolvedPolicy"], row["classId"]): row
            for row in self.result["classPolicy"]
        }

    def test_denominator_includes_error_and_separates_victory(self):
        nec = self.by[("nec-v1", "NEC")]
        self.assertEqual(nec["runs"], 2)
        self.assertEqual(nec["denominator"], 2)
        self.assertEqual(nec["victories"], 1)
        self.assertEqual(nec["errors"], 1)
        self.assertEqual(nec["scopeCompleted"], 0)
        self.assertEqual(nec["defeats"], 0)
        self.assertAlmostEqual(nec["runClearRate"], 0.5)
        self.assertEqual(nec["clearBand"], "high")
        self.assertEqual(nec["d14"], "판정불가")
        self.assertAlmostEqual(nec["avgNodes"], 22.5)
        self.assertAlmostEqual(nec["avgEndHp"], 25)
        self.assertEqual(nec["otkBattles"], 1)
        self.assertEqual(nec["turn30Defeats"], 0)
        ele = self.by[("ele-v1", "ELE")]
        self.assertEqual(ele["runs"], 2)
        self.assertEqual(ele["defeats"], 2)
        self.assertEqual(ele["victories"], 0)
        self.assertAlmostEqual(ele["runClearRate"], 0)
        self.assertEqual(ele["clearBand"], "low")
        self.assertEqual(ele["coreTurnLimit"], 1)
        self.assertEqual(ele["hpDepleted"], 1)
        self.assertEqual(ele["turn30Defeats"], 1)
        self.assertAlmostEqual(ele["avgEndHp"], 20)
        self.assertEqual(self.result["runs"], 4)

    def test_floor_reach_does_not_count_unplayed_error(self):
        floors = {
            (row["classId"], row["floor"]): row for row in self.result["floors"]
        }
        self.assertEqual(floors[("NEC", 1)]["reached"], 1)
        self.assertEqual(floors[("NEC", 1)]["denominator"], 2)
        self.assertEqual(floors[("NEC", 5)]["reached"], 1)
        self.assertEqual(floors[("NEC", 5)]["cleared"], 1)
        self.assertEqual(floors[("ELE", 1)]["reached"], 2)
        self.assertEqual(floors[("ELE", 1)]["cleared"], 0)
        self.assertEqual(floors[("ELE", 2)]["reached"], 0)

    def test_node_and_kind_rates(self):
        node = [row for row in self.result["nodes"] if row["node"] == "F1-N5"]
        self.assertEqual(len(node), 2)
        ele = [row for row in node if row["classId"] == "ELE"][0]
        self.assertEqual(ele["entries"], 2)
        self.assertEqual(ele["defeats"], 2)
        self.assertAlmostEqual(ele["defeatRate"], 1)
        kinds = {(row["classId"], row["kind"]): row for row in self.result["kinds"]}
        self.assertEqual(kinds[("ELE", "Elite")]["victories"], 0)
        self.assertEqual(kinds[("ELE", "Elite")]["defeats"], 2)
        self.assertEqual(kinds[("ELE", "Elite")]["turn30Defeats"], 1)
        self.assertAlmostEqual(kinds[("NEC", "Battle")]["avgTurns"], 4)
        self.assertAlmostEqual(kinds[("NEC", "Battle")]["avgNetHp"], -4)
        self.assertEqual(kinds[("NEC", "Battle")]["d14"], "판정불가")
        self.assertEqual(kinds[("NEC", "Boss")]["otk"], 1)

    def test_unknown_card_plays_are_not_zero_counts(self):
        cards = {(row["classId"], row["cardId"]): row for row in self.result["cards"]}
        self.assertEqual(cards[("NEC", "NEC_ACT_001")]["played"], 2)
        self.assertEqual(cards[("NEC", "NEC_SKL_009")]["failed"], 1)
        self.assertEqual(cards[("ELE", "ELE_SKL_001")]["played"], 4)
        self.assertNotIn(("ELE", "ELE_UNKNOWN"), cards)
        ele = self.by[("ele-v1", "ELE")]
        self.assertEqual(ele["cardPlaysKnownBattles"], 2)
        self.assertEqual(ele["cardPlaysUnknownBattles"], 2)
        self.assertEqual(ele["summonCardPlays"], 1)
        self.assertEqual(ele["summonKnownBattles"], 2)
        self.assertEqual(ele["sumBurnDamage"], 11)
        self.assertEqual(ele["sumPoisonDamage"], 2)
        self.assertEqual(ele["queueEmergencies"], 0)
        nec = self.by[("nec-v1", "NEC")]
        self.assertEqual(nec["summonCardPlays"], 2)
        self.assertEqual(nec["queueEmergencies"], 1)

    def test_relic_correlation_excludes_runs_without_metrics(self):
        relics = {(row["classId"], row["relicId"]): row for row in self.result["relics"]}
        boss = relics[("NEC", "REL_BOSS_1F")]
        self.assertEqual(boss["knownRuns"], 1)
        self.assertEqual(boss["holders"], 1)
        self.assertEqual(boss["holderVictories"], 1)
        self.assertEqual(boss["nonHolders"], 0)
        self.assertEqual(boss["relation"], "correlation")
        chalice = relics[("ELE", "REL_CORRUPT_CHALICE")]
        self.assertEqual(chalice["holders"], 2)
        self.assertEqual(chalice["holderVictories"], 0)
        self.assertAlmostEqual(chalice["holderClearRate"], 0)

    def test_floor1_scope_has_no_run_clear_rate(self):
        run = {
            "classId": "NEC",
            "policy": "nec-bot",
            "status": "ScopeCompleted",
            "reason": None,
            "battles": [battle(1, 9, "Boss", "Victory", 5, 0)],
            "run": {"floorReached": 2, "nodesCompleted": 9, "hp": 80, "gold": 74},
            "metrics": {"ownedRelics": ["REL_BLOOD_CHALICE"], "battles": []},
            "_requestedPolicy": "nec-bot",
            "_fileScope": "floor",
            "_fileMaxFloor": 1,
        }
        result = balance.aggregate([run])
        row = result["classPolicy"][0]
        self.assertIsNone(row["runClearRate"])
        self.assertEqual(row["clearBand"], "")
        self.assertEqual(row["scopeCompleted"], 1)
        self.assertEqual(row["victories"], 0)
        floors = {item["floor"]: item for item in result["floors"]}
        self.assertEqual(floors[1]["reached"], 1)
        self.assertEqual(floors[1]["cleared"], 1)
        self.assertEqual(floors[2]["reached"], 0)

    def test_simulator_csv_counts_match(self):
        text = (
            "classId,runs,completed,victories,defeats,stopped,errors\n"
            "NEC,2,0,1,0,0,1\n"
            "ELE,2,0,0,2,0,0\n"
        )
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / "sim.csv"
            path.write_text(text, encoding="utf-8")
            self.assertEqual(balance.compare_simulator_csv(sample_runs(), path), [])
            path.write_text(text.replace("ELE,2,0,0,2,0,0", "ELE,2,0,1,1,0,0"), encoding="utf-8")
            mismatches = balance.compare_simulator_csv(sample_runs(), path)
            self.assertTrue(any("ELE victories" in line for line in mismatches))

    def test_load_batch_keeps_requested_policy(self):
        payload = {
            "policy": "class-v1",
            "scope": "floor",
            "maxFloor": 5,
            "seedStart": 2026,
            "count": 1,
            "runs": [
                {
                    "classId": "ELE",
                    "policy": "ele-v1",
                    "status": "Defeat",
                    "reason": "HPDepleted",
                    "battles": [],
                    "run": {"floorReached": 1, "nodesCompleted": 4, "hp": 0, "gold": 0},
                }
            ],
        }
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / "batch.json"
            path.write_text(json.dumps(payload), encoding="utf-8")
            runs = balance.load_documents([path])
            self.assertEqual(runs[0]["_requestedPolicy"], "class-v1")
            self.assertEqual(runs[0]["policy"], "ele-v1")
            row = balance.aggregate(runs)["classPolicy"][0]
            self.assertEqual(row["requestedPolicy"], "class-v1")
            self.assertEqual(row["resolvedPolicy"], "ele-v1")
            self.assertEqual(row["summonCardPlays"], None)


if __name__ == "__main__":
    unittest.main()
