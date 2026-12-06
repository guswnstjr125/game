"""IMP-037A CLI 검증. 픽스처는 임시 디렉터리에서만 만든다."""
import json
import os
import pathlib
import subprocess
import sys
import tempfile
import unittest

import openpyxl

EXPORTER = pathlib.Path(__file__).with_name("export_game_data.py")
REPO = EXPORTER.parent.parent
TABLES = (
    "ClassDef", "CardDef", "AllyMonsterDef", "EnemyDef", "BossPatternDef",
    "EncounterDef", "StatusDef", "FloorEffectDef", "RelicDef", "EffectDef",
    "FusionRecipeDef", "EvolutionPathDef", "PoolDef", "EventDef",
    "MapSlotTemplate", "NodeBuffDef",
)
ENV = dict(os.environ, PYTHONIOENCODING="utf-8")


def write_fixture(path, change=lambda book: None):
    book = openpyxl.Workbook()
    book.remove(book.active)
    data = {name: [] for name in TABLES}

    def add(table, identifier, kind, **fields):
        data[table].append(dict(id=identifier, displayName=f"시험 {identifier}", kind=kind, **fields))

    for class_id in ("CLASS.NEC", "CLASS.ELE", "CLASS.BEA", "CLASS.HOL"):
        add("ClassDef", class_id, "Playable", startDeckSize=10, baseCrystal=3, handLimit=10)
    for identifier, kind, count in [
        ("BURN", "Burn", 20), ("POISON", "Poison", 20), ("SHIELD", "Shield", 99),
        ("WEAK", "Weak", None), ("VULN", "Vulnerable", None), ("BIND", "Bind", None),
        ("STUN", "Stun", None), ("CANNOT_HEAL", "CannotHeal", None),
    ]:
        add("StatusDef", f"ST.{identifier}", kind, maxStacks=count)
    for code, kind, count in [("N", "Normal", 83), ("TOK", "Token", 3),
                              ("FUS", "Fusion", 7), ("EVO", "Evolution", 7)]:
        for i in range(1, count + 1):
            add("AllyMonsterDef", f"RD15_M_{code}{i:02}", kind, classId="CLASS.NEC", hp=6, atk=2, def_=0)

    add("EffectDef", "EFF.DMG", "Damage")
    add("EffectDef", "EFF.SHIELD", "Shield")
    add("EffectDef", "EFF.CRYSTAL", "CrystalGain")
    add("EffectDef", "EFF.ALLY_ATK", "AllyAtkAdd")
    add("EffectDef", "EFF.APPLY_VULN", "ApplyStatus", statusId="ST.VULN")
    add("FloorEffectDef", "FD.CRUSADE_PRESSURE", "FloorDebuff", floor=5, effectId="EFF.APPLY_VULN")
    for code, kind, count in [("N", "Normal", 15), ("E", "Elite", 5), ("B", "Boss", 5)]:
        for i in range(1, count + 1):
            add("EnemyDef", f"RD16-{code}{i:02}", kind, hp=12, atk=4, def_=0)

    for floor in range(1, 6):
        boss_fields = {"curseCardId": "CUR_001"} if floor == 5 else {}
        add("BossPatternDef", f"BP.F{floor}", "Cycle", bossId=f"RD16-B{floor:02}",
            phaseTransitionCount=1, effectId="EFF.DMG", **boss_fields)
        for pos, enc, kind, enemy in [
            (1, "N1", "Battle", f"N{(floor-1)*3+1:02}"), (2, "N2", "Battle", f"N{(floor-1)*3+2:02}"),
            (7, "N3", "Battle", f"N{(floor-1)*3+3:02}"), (5, "E1", "Elite", f"E{floor:02}"),
            (9, "B1", "Boss", f"B{floor:02}"), (3, None, "Event", None),
            (4, None, "Event", None), (6, None, "Shop", None), (8, None, "Rest", None),
        ]:
            enc_id = f"ENC.F{floor}.{enc}" if enc else None
            if enc:
                add("EncounterDef", enc_id, "Normal" if kind == "Battle" else kind,
                    floor=floor, enemyIds=[f"RD16-{enemy}"], queueEnemyIds=[])
            add("MapSlotTemplate", f"NODE.F{floor}.P{pos}", kind, floor=floor, position=pos, encounterId=enc_id)

    buff_ids = []
    for name, effect in [("ALLY_ATK", "ALLY_ATK"), ("FIRST_CRYSTAL", "CRYSTAL"), ("PLAYER_SHIELD", "SHIELD")]:
        buff_ids.append(f"NB.{name}")
        add("NodeBuffDef", f"NB.{name}", "NodeBuff", poolId="POOL.NODE_BUFF",
            effectId=f"EFF.{effect}", value=4 if name == "PLAYER_SHIELD" else 1)
    add("PoolDef", "POOL.NODE_BUFF", "NodeBuff", entries=buff_ids)
    for code, kind, count in [("N", "Normal", 8), ("B", "Boss", 4)]:
        pool = f"POOL.RELIC.{kind.upper()}"
        refs = [f"RD17-{code}{i:02}" for i in range(1, count+1)]
        for identifier in refs:
            limits = dict(limitScope="Combat", limitCount=1, successRule="ActualGainAtLeastOne") if kind == "Normal" else {}
            add("RelicDef", identifier, kind, poolId=pool, effectId="EFF.SHIELD", **limits)
        add("PoolDef", pool, "Relic", entries=refs)
    for i in range(1, 91):
        add("CardDef", f"RD15_C_M{i:03}", "Monster", classId="CLASS.NEC", cost=1,
            monsterId=f"RD15_M_N{(i-1)%83+1:02}")
    for i in range(1, 88):
        add("CardDef", f"RD15_C_S{i:03}", "Skill", classId="COM" if i > 75 else "CLASS.NEC",
            cost=1, effectId="EFF.DMG")
    for i in range(1, 6):
        add("CardDef", f"CUR_{i:03}", "Curse", classId="CUR", cost=1)
    for i in range(1, 8):
        add("FusionRecipeDef", f"FUS_{i:02}", "Recipe", materialAId="RD15_M_N01",
            materialBId="RD15_M_N02", resultMonsterId=f"RD15_M_FUS{i:02}")
    add("EvolutionPathDef", "EVO_01", "Evolution", fromMonsterId="RD15_M_N01", toMonsterId="RD15_M_EVO01", weight=90)
    add("EventDef", "EVT_BLOOD_ALTAR", "BloodAltar", nodeBuffPoolId="POOL.NODE_BUFF", option1HpCost=8)

    for name, rows in data.items():
        sheet = book.create_sheet(name)
        columns = list(dict.fromkeys(key for row in rows for key in row))
        sheet.append(["def" if key == "def_" else key for key in columns])
        for row in rows:
            values = [row.get(key) for key in columns]
            sheet.append([json.dumps(value) if isinstance(value, list) else value for value in values])
    change(book)
    book.save(path)
    book.close()


class CatalogExportTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = pathlib.Path(temporary.name)
        self.workbook = self.root / "fixture.xlsx"
        self.output = self.root / "json"

    def invoke(self, *args, output=None):
        return subprocess.run(
            [sys.executable, str(EXPORTER), "--catalog", "--input", str(self.workbook),
             "--out", str(output or self.output), *args],
            capture_output=True, text=True, encoding="utf-8", timeout=120, env=ENV,
        )

    def test_missing_workbook_does_not_create_output(self):
        result = self.invoke()
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("fixture.xlsx", result.stderr)
        self.assertFalse(self.output.exists())

    def test_mapping_order_optional_fields_and_deterministic_bytes(self):
        write_fixture(self.workbook)
        first = self.invoke()
        self.assertEqual(first.returncode, 0, first.stderr)
        files = {f.name: f.read_bytes() for f in self.output.glob("*.json")}
        self.assertEqual(set(files), {f"{name}.json" for name in TABLES})
        other = self.root / "other"
        second = self.invoke(output=other)
        self.assertEqual(second.returncode, 0, second.stderr)
        self.assertEqual(files, {f.name: f.read_bytes() for f in other.glob("*.json")})
        self.assertTrue(all(payload.endswith(b"\n") and b"\r" not in payload for payload in files.values()))
        doc = json.loads(files["CardDef.json"])
        self.assertEqual(doc["source"], "fixture.xlsx/CardDef")
        self.assertEqual(doc["rows"][0], dict(classId="CLASS.NEC", cost=1, displayName="시험 RD15_C_M001",
                                             id="RD15_C_M001", kind="Monster", monsterId="RD15_M_N01"))
        self.assertEqual(list(doc["rows"][0]), sorted(doc["rows"][0]))
        self.assertEqual(doc["rows"][1]["id"], "RD15_C_M002")
        encounter = json.loads(files["EncounterDef.json"])["rows"][0]
        self.assertEqual((encounter["enemyIds"], encounter["queueEnemyIds"]), (["RD16-N01"], []))

    def test_validation_errors_keep_previous_output_even_in_check(self):
        self.output.mkdir()
        existing = self.output / "ClassDef.json"
        existing.write_bytes(b"previous")
        for marker, change in [
            ("필수 시트 누락", lambda b: b.remove(b["CardDef"])),
            ("필수 필드 누락", lambda b: setattr(b["CardDef"]["A1"], "value", "unknown")),
            ("DuplicateId", lambda b: setattr(b["CardDef"]["A3"], "value", "RD15_C_M001")),
            ("MissingReference", lambda b: setattr(b["CardDef"]["F2"], "value", "RD15_M_MISSING")),
            ("ReferenceKindMismatch", lambda b: setattr(b["CardDef"]["F2"], "value", "EFF.DMG")),
            ("InvalidType", lambda b: setattr(b["CardDef"]["E2"], "value", "1")),
            ("CountInvariantViolation", lambda b: b["CardDef"].delete_rows(2)),
            ("Excel 수식 또는 오류", lambda b: setattr(b["CardDef"]["B2"], "value", "#REF!")),
            ("Excel 수식 또는 오류", lambda b: setattr(b["CardDef"]["G2"], "value", "=1/0")),
        ]:
            with self.subTest(error=marker):
                write_fixture(self.workbook, change)
                for flag in ((), ("--check",)):
                    result = self.invoke(*flag)
                    self.assertNotEqual(result.returncode, 0, result.stdout)
                    self.assertIn(marker, result.stderr)
                self.assertEqual(list(self.output.iterdir()), [existing])
                self.assertEqual(existing.read_bytes(), b"previous")

    def test_check_is_read_only_for_current_missing_and_mismatched_output(self):
        write_fixture(self.workbook)
        self.assertNotEqual(self.invoke("--check").returncode, 0)
        self.assertFalse(self.output.exists())
        result = self.invoke()
        self.assertEqual(result.returncode, 0, result.stderr)
        class_file = self.output / "ClassDef.json"
        before = class_file.stat().st_mtime_ns
        self.assertEqual(self.invoke("--check").returncode, 0)
        self.assertEqual(class_file.stat().st_mtime_ns, before)
        class_file.write_bytes(b"mismatch")
        (self.output / "CardDef.json").unlink()
        result = self.invoke("--check")
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("[STALE] CardDef.json", result.stdout)
        self.assertIn("[STALE] ClassDef.json", result.stdout)
        self.assertEqual(class_file.read_bytes(), b"mismatch")
        self.assertFalse((self.output / "CardDef.json").exists())

    def test_legacy_32_outputs_remain_separate_and_unchanged(self):
        default_output = REPO / "DarkLegion" / "DesignData"
        self.assertNotEqual(self.invoke(output=default_output).returncode, 0)
        legacy = self.root / "legacy"
        result = subprocess.run([sys.executable, str(EXPORTER), "--out", str(legacy)],
                                capture_output=True, text=True, encoding="utf-8", env=ENV, timeout=120)
        self.assertEqual(result.returncode, 0, result.stderr)
        files = list(legacy.glob("*.json"))
        self.assertEqual(len(files), 32)
        for path in files:
            self.assertEqual(path.read_text(encoding="utf-8"),
                             (default_output / path.name).read_text(encoding="utf-8"))
        self.assertFalse((legacy / "ClassDef.json").exists())


if __name__ == "__main__":
    unittest.main()
