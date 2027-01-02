"""IMP-093 (#389) 함정 카드 10종 데이터 계약 (DR-01~04).

기대값은 전체 재설계 상세 설계 §6.3.3 표에서 옮겨 적었다. C# Imp093TrapDataContractTests와 같은 사례다.
"""
from __future__ import annotations

import pathlib
import sys
import tempfile
import unittest

ROOT = pathlib.Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "tools"))

import check_catalog_staging as staging  # noqa: E402
from test_check_catalog_staging_nec import by_id, read_rows, write_tables  # noqa: E402

STAGING = ROOT / "DarkLegion" / "CatalogStaging"
COMMON, BEA = "cards-common.xlsx", "cards-bea.xlsx"

# 카드: (이름, 비용, 조건, 대상, kind, amount, statusId). Composite는 단계 목록을 amount 자리에 적는다.
SPEC = {
    "COM_TR01": ("가시 덫", 1, "TrapEnemyAttack", "TriggerActor", "Damage", 5, None),
    "COM_TR02": ("버팀목 장치", 1, "TrapAllyLethal", "TriggerTarget", "Shield", 7, None),
    "COM_TR03": ("경보 종", 1, "TrapEnemySpawned", "TriggerActor", "Composite",
                 [("Damage", 3, None), ("ApplyStatus", 1, "STATUS_VULNERABLE")], None),
    "COM_TR04": ("연막 통", 1, "TrapEnemySpecial", "TriggerActor", "ApplyStatus", 2, "STATUS_WEAK"),
    "BEA_TR01": ("곰덫", 2, "TrapEnemyAttack", "TriggerActor", "Damage", 11, None),
    "BEA_TR02": ("독침 함정", 1, "TrapEnemyAttack", "TriggerActor", "ApplyStatus", 3, "STATUS_POISON"),
    "BEA_TR03": ("몰이 그물", 2, "TrapEnemySpecial", "AllEnemyMonsters", "Damage", 4, None),
    "BEA_TR04": ("피 냄새", 1, "TrapAllyDied", "Player", "Draw", 2, None),
    "BEA_TR05": ("역습 신호", 1, "TrapPlayerHpLost", "TriggerActor", "Damage", 6, None),
    "BEA_TR06": ("추적 표식", 1, "TrapEnemyStatusApplied", "TriggerActor", "Damage", 5, "STATUS_POISON"),
}


def validate(name, change):
    tables = read_rows(STAGING / name)
    change(tables)
    with tempfile.TemporaryDirectory() as tmp:
        return staging.validate_workbooks([write_tables(pathlib.Path(tmp) / name, tables)])


class TrapDataTests(unittest.TestCase):
    def test_ten_traps_match_the_design_table(self):
        cards, effects = {}, {}
        for name in (COMMON, BEA):
            tables = read_rows(STAGING / name)
            cards.update({k: v for k, v in by_id(tables["CardDef"]).items() if "delayed" in v})
            effects.update(by_id(tables["EffectDef"]))
        self.assertEqual(set(cards), {f"RD15_C_{code}" for code in SPEC})
        for code, (name, cost, trigger, scope, kind, amount, status) in SPEC.items():
            card = cards[f"RD15_C_{code}"]
            self.assertEqual((card["displayName"], card["cost"], card["kind"], card["effectId"]),
                             (name, cost, "Skill", "EFF." + code.replace("_", ".")))
            self.assertIs(card["delayed"], True)
            self.assertNotIn("trapExpireRounds", card)
            effect = effects[card["effectId"]]
            self.assertEqual((effect["triggerEvent"], effect["targetScope"], effect["kind"]), (trigger, scope, kind), code)
            if kind == "Composite":
                got = [(s["op"], s["amount"], s.get("statusId")) for s in effect["branches"][0]["steps"]]
            else:
                got = effect["amount"]
            self.assertEqual((got, effect.get("statusId")), (amount, status), code)

    def test_rejections(self):
        def orphan(t):
            t["CardDef"] = [r for r in t["CardDef"] if r["id"] != "RD15_C_COM_TR01"]

        def normal_skill(t):
            by_id(t["CardDef"])["RD15_C_G02"]["effectId"] = "EFF.COM.TR01"

        def three_steps(t):
            steps = by_id(t["EffectDef"])["EFF.COM.TR03"]["branches"][0]["steps"]
            steps.append(dict(steps[1]))

        def bad_target(t):
            by_id(t["EffectDef"])["EFF.BEA.TR04"]["targetScope"] = "TriggerTarget"

        def expire_on_normal(t):
            by_id(t["CardDef"])["RD15_C_G02"]["trapExpireRounds"] = 2

        def expire_range(t):
            by_id(t["CardDef"])["RD15_C_COM_TR01"]["trapExpireRounds"] = 11

        def with_echo(t):
            by_id(t["CardDef"])["RD15_C_COM_TR01"]["echo"] = True

        for name, change, location in (
                (COMMON, orphan, "EffectDef/EFF.COM.TR01"), (COMMON, normal_skill, "CardDef/RD15_C_G02.effectId"),
                (COMMON, three_steps, "EffectDef/EFF.COM.TR03.branches"), (BEA, bad_target, "EffectDef/EFF.BEA.TR04.targetScope"),
                (COMMON, expire_on_normal, "CardDef/RD15_C_G02.trapExpireRounds"),
                (COMMON, expire_range, "CardDef/RD15_C_COM_TR01.trapExpireRounds"), (COMMON, with_echo, "CardDef/RD15_C_COM_TR01.echo")):
            with self.subTest(change.__name__):
                report = validate(name, change)
                self.assertFalse(report["ok"])
                self.assertTrue(any(e.startswith(f"{name}/{location}") for e in report["errors"]), report["errors"])


if __name__ == "__main__":
    unittest.main()
