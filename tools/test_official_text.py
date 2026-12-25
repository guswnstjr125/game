#!/usr/bin/env python3
"""공식 문구 표의 필수 키·변환·검사 시험 (IMP-092 #388). 실행: python3 -m unittest tools/test_official_text.py"""
import collections
import copy
import json
import pathlib
import subprocess
import sys
import tempfile
import unittest

import openpyxl

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import official_text as text  # noqa: E402

EXPORTER = pathlib.Path(__file__).resolve().parent / "export_game_data.py"


def reasons(errors, key):
    return " | ".join(reason for k, reason in errors if k == key)


class RequiredKeysTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.catalog = text.Catalog.load()
        cls.keys = text.required_keys(cls.catalog)

    def test_counts_by_group(self):
        got = collections.Counter(group for group, _, _ in self.keys.values())
        self.assertEqual(got["카드"], 192)
        self.assertEqual(got["적"], 25)
        self.assertEqual(got["보스 단계"], 50)
        self.assertEqual(got["유물"], 16)
        self.assertEqual(got["화면"], 37)
        self.assertEqual(got["시작 유물·예약·할인 표시"], 11)
        self.assertEqual(got["상태"], 8 + 7)
        self.assertEqual(got["키워드"], 20)
        self.assertEqual(got["함정 발동 조건"], 7)
        self.assertEqual(got["안내"], 40)

    def test_every_key_has_basis_and_owner(self):
        for key, (group, basis, owner) in self.keys.items():
            self.assertTrue(group and basis and owner, key)

    def test_names_are_not_repeated(self):
        """이름의 정본은 displayName 하나다. 상태 7종과 카탈로그에 없는 이름만 둔다."""
        names = {k for k in self.keys if k.endswith((".name", ".title")) and not k.startswith(("keyword.", "guide.", "floor.", "ach."))}
        self.assertEqual(names, {f"status.STATUS_{s}.name" for s in
                                 ("BIND", "BURN", "POISON", "SHIELD", "STUN", "VULNERABLE", "WEAK")} | {"class.CLASS.NEU.name"})

    def test_new_catalog_row_requires_new_key(self):
        tables = copy.deepcopy(self.catalog.tables)
        tables["CardDef"].append({"id": "COM_TR01", "displayName": "시험", "kind": "Skill", "cost": 1, "effectId": "EFF.COM.G02"})
        self.assertIn("card.COM_TR01.desc", text.required_keys(text.Catalog(tables)))

    def test_neu_and_achievements_are_an_explicit_list(self):
        self.assertEqual(4, sum(".NEU." in k for k in self.keys))
        self.assertEqual({k.split(".")[1] for k in self.keys if k.startswith("ach.")}, {"ACH_CLEAR_F1", "ACH_CLEAR_F5"})


class ArgumentTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.catalog = text.Catalog.load()

    def value(self, source, names=None):
        return text.display(self.catalog, text.resolve(self.catalog, source), names or {})

    def test_same_kind_twice_is_told_apart(self):
        first = "EFF.HOL.LIGHT/branches.0:Full.steps.0:Shield.amount"
        second = "EFF.HOL.LIGHT/branches.1:BelowMax.steps.0:Heal.amount"
        self.assertEqual(("3", "4"), (self.value(first), self.value(second)))

    def test_moved_step_is_rejected(self):
        tables = copy.deepcopy(self.catalog.tables)
        effect = next(r for r in tables["EffectDef"] if r["id"] == "EFF.HOL.HK01")
        effect["branches"][0]["steps"].reverse()
        with self.assertRaisesRegex(ValueError, "확인자"):
            text.resolve(text.Catalog(tables), "EFF.HOL.HK01/branches.0.steps.0:Heal.amount")
        with self.assertRaisesRegex(ValueError, "확인자"):
            text.resolve(self.catalog, "EFF.HOL.HK01/branches.0.steps.0.amount")

    def test_ids_become_names_and_lists_are_joined(self):
        self.assertEqual("Burn", self.value("EFF.ELE.SK01/statusId"))
        self.assertEqual("이름", self.value("EFF.ELE.SK01/statusId", {"status.STATUS_BURN.name": "이름"}))
        self.assertEqual("마그마 정령·잿불 도깨비장·용암 비늘",
                         self.value("EFF.ELE.GK01/branches.0.steps.0:Fuse.recipeIds>resultMonsterId"))

    def test_bad_references(self):
        for source in ("EFF.NONE/amount", "EFF.ELE.SK01/none", "EFF.ELE.SK01/kind", "EFF.ELE.SK01", "RD15_C_G08/exhaust",
                       "EFF.HOL.HK01/branches.4"):
            with self.subTest(source), self.assertRaises(ValueError):
                self.value(source)


class ValidationTest(unittest.TestCase):
    """실제 표의 사본 하나씩을 망가뜨린다. 원본 파일은 바꾸지 않는다."""

    @classmethod
    def setUpClass(cls):
        cls.catalog = text.Catalog.load()
        cls.rows = text.read_json()
        cls.glyphs = text.font_glyphs()

    def errors_after(self, change):
        rows = copy.deepcopy(self.rows)
        change(rows)
        return text.validate(rows, self.catalog, self.glyphs)

    def edit(self, key, **fields):
        def change(rows):
            row = next(r for r in rows if r["key"] == key)
            for name, value in fields.items():
                if value is None:
                    row.pop(name, None)
                else:
                    row[name] = value
        return reasons(self.errors_after(change), key)

    def test_table_is_complete(self):
        self.assertEqual([], text.validate(self.rows, self.catalog, self.glyphs))

    def test_any_removed_key_fails(self):
        for key in text.required_keys(self.catalog):
            with self.subTest(key):
                left = [r for r in self.rows if r["key"] != key]
                self.assertIn("필수 키가 없습니다", reasons(text.validate(left, self.catalog), key))

    def test_duplicate_and_unknown_keys(self):
        key = "card.RD15_C_G02.desc"
        self.assertIn("중복", reasons(self.errors_after(lambda rows: rows.append(dict(rows[0], key=key))), key))
        for extra in ("card.RD15_C_NONE.desc", "event.EVT_DEVIL_PACT.title", "ach.ACH_BURN_999.name", "class.CLASS.NEU.identity"):
            with self.subTest(extra):
                self.assertIn("허용되지 않은", reasons(self.errors_after(lambda rows: rows.append({"key": extra, "ko": "글"})), extra))

    def test_text_shape(self):
        key = "world.background"
        self.assertIn("비었거나", self.edit(key, ko="  "))
        self.assertIn("비었거나", self.edit(key, ko=3))
        self.assertIn("400자", self.edit(key, ko="가" * 401))
        self.assertIn("공백", self.edit(key, ko="글 "))
        self.assertIn("폰트에 없는", self.edit(key, ko="글\U0001F600"))
        self.assertIn("중괄호", self.edit(key, ko="글 {"))
        self.assertIn("모르는 필드", self.edit(key, en="text"))

    def test_arguments(self):
        key = "card.RD15_C_G02.desc"
        row = next(r for r in self.rows if r["key"] == key)
        self.assertIn("등록되지 않은", self.edit(key, ko=row["ko"] + " {other}"))
        self.assertIn("쓰지 않습니다", self.edit(key, args=row["args"] + ["other=EFF.COM.G02/amount"]))
        self.assertIn("형식이 아닙니다", self.edit(key, args=["amount"]))
        self.assertIn("두 번", self.edit(key, args=row["args"] * 2))
        self.assertIn("문자열 배열", self.edit(key, args="amount=EFF.COM.G02/amount"))
        self.assertIn("형식이 아닙니다", self.edit(key, args=[3]))
        self.assertIn("공식 ID", self.edit(key, args=["amount=EFF.NONE/amount"]))
        self.assertIn("데이터 값 EFF.COM.G02/amount", self.edit(key, args=["amount=EFF.COM.G03/amount"]))

    def test_missing_argument_value_and_condition(self):
        self.assertIn("문장에 없습니다", self.edit("card.RD15_C_G02.desc", ko="적 하나에게 피해.", args=None))
        self.assertIn("라운드당", self.edit("card.RD15_C_NEC_SK05.desc", ko="카드 {amount}장, {limit}회.",
                                          args=["amount=EFF.NEC.SK05/amount", "limit=EFF.NEC.SK05/limitCount"]))
        row = next(r for r in self.rows if r["key"] == "card.RD15_C_G08.desc")
        self.assertIn("keyword.Exhaust.name", self.edit(row["key"], args=[a for a in row["args"] if "Exhaust" not in a]
                                                       + ["exhaust=@소멸"]))

    def test_written_numbers_need_a_reason(self):
        self.assertIn("수치를 직접", self.edit("world.background", ko="글 3"))
        self.assertIn("사유", self.edit("world.background", ko="글 3", numeral_ok=True))
        self.assertEqual("", self.edit("world.background", ko="글 3", numeral_ok=True, note="시험 사유"))
        self.assertIn("true/false", self.edit("world.background", ko="글 3", numeral_ok="Y", note="사유"))
        self.assertIn("켜져", self.edit("world.background", ko="글", numeral_ok=True, note="사유"))

    def test_monster_card_and_monster_say_the_same(self):
        self.assertIn("특성 문장과 다릅니다", self.edit("card.RD15_C_BEA_NM01.desc", ko="다른 문장"))


class ConverterTest(unittest.TestCase):
    def setUp(self):
        self.folder = tempfile.TemporaryDirectory()
        self.root = pathlib.Path(self.folder.name)
        self.book = self.root / "OfficialText.xlsx"
        self.out = self.root / "OfficialText"

    def tearDown(self):
        self.folder.cleanup()

    def write(self, *lines, header=text.COLUMNS, sheet=text.SHEET):
        book = openpyxl.Workbook()
        book.active.title = sheet
        for line in (header, *lines):
            book.active.append(line)
        book.save(self.book)

    def run_tool(self, *args):
        return subprocess.run([sys.executable, "-X", "utf8", str(EXPORTER), "--text", "--input", str(self.book),
                               "--out", str(self.out), *args], capture_output=True, encoding="utf-8")

    def test_sorted_utf8_and_escapes_are_stable(self):
        self.write(("world.z", "둘째\n줄 \"따옴표\" \\ 역슬래시", None, None, None),
                   ("world.a", "값 {n}", '["n=@횟수"]', False, "메모"))
        first = self.run_tool()
        self.assertEqual(0, first.returncode, first.stderr)
        payload = (self.out / text.FILE_NAME).read_bytes()
        self.assertNotIn(b"\r", payload)
        self.assertIn("둘째\\n줄 \\\"따옴표\\\" \\\\ 역슬래시".encode("utf-8"), payload)
        rows = json.loads(payload)["rows"]
        self.assertEqual(["world.a", "world.z"], [r["key"] for r in rows])
        self.assertEqual({"key": "world.a", "ko": "값 {n}", "args": ["n=@횟수"], "note": "메모"}, rows[0])
        self.assertEqual(0, self.run_tool("--check").returncode)
        self.assertEqual(0, self.run_tool().returncode)
        self.assertEqual(payload, (self.out / text.FILE_NAME).read_bytes())

    def test_windows_checkout_keeps_lf(self):
        """바이트로 비교하므로 core.autocrlf=true인 Windows 체크아웃에서도 LF여야 한다."""
        got = subprocess.run(["git", "check-attr", "text", "eol", "--", "DarkLegion/OfficialText/official_text_ko.json"],
                             cwd=EXPORTER.parent.parent, capture_output=True, text=True, check=True).stdout
        self.assertRegex(got, r"text: set\n")
        self.assertRegex(got, r"eol: lf\n")

    def test_check_reports_difference_without_writing(self):
        self.write(("world.a", "글", None, None, None))
        missing = self.run_tool("--check")
        self.assertEqual((1, False), (missing.returncode, self.out.exists()))
        self.run_tool()
        target = self.out / text.FILE_NAME
        target.write_bytes(target.read_bytes() + b" ")
        changed = target.read_bytes()
        self.assertEqual(1, self.run_tool("--check").returncode)
        self.assertEqual(changed, target.read_bytes())

    def test_bad_workbooks_leave_old_json_alone(self):
        self.write(("world.a", "글", None, None, None))
        self.run_tool()
        before = (self.out / text.FILE_NAME).read_bytes()
        cases = {
            "중복": [("world.a", "글", None, None, None)] * 2,
            "비었거나": [("world.a", None, None, None, None)],
            "JSON 배열": [("world.a", "글", "n=1", None, None)],
            "키 형식": [("World", "글", None, None, None)],
            "수식": [("world.a", "=1+1", None, None, None)],
            "true/false": [("world.a", "글 1", None, "Y", "사유")],
            "필드 이름 없는": [("world.a", "글", None, None, None, "덤")],
        }
        for reason, lines in cases.items():
            with self.subTest(reason):
                self.write(*lines)
                result = self.run_tool()
                self.assertEqual(1, result.returncode)
                self.assertIn(reason, result.stderr)
                self.assertEqual(before, (self.out / text.FILE_NAME).read_bytes())
        self.write(header=("key", "ko"))
        self.assertIn("열은", self.run_tool().stderr)
        self.write(sheet="Other")
        self.assertIn("시트", self.run_tool().stderr)

    def test_output_never_enters_the_catalog(self):
        self.write(("world.a", "글", None, None, None))
        for folder in (text.CATALOG, text.CATALOG / "Text", text.ROOT / "DarkLegion" / "DesignData"):
            result = subprocess.run([sys.executable, "-X", "utf8", str(EXPORTER), "--text", "--input", str(self.book),
                                     "--out", str(folder)], capture_output=True, encoding="utf-8")
            self.assertIn("분리해야", result.stderr)
        self.assertEqual(16, len(list(text.CATALOG.iterdir())))

    def test_damaged_json_is_rejected(self):
        path = self.root / "bad.json"
        for content in ("{", '{"source": "a", "source": "b", "rows": []}', '{"rows": []}', '{"source": "a", "rows": [1]}', "[]"):
            with self.subTest(content):
                path.write_text(content, encoding="utf-8")
                with self.assertRaises(ValueError):
                    text.read_json(path)

    def test_catalog_publish_keeps_text(self):
        """카탈로그를 통째로 교체해도 옆 폴더의 문구 파일은 남는다."""
        import export_game_data
        self.write(("world.a", "글", None, None, None))
        self.run_tool()
        before = (self.out / text.FILE_NAME).read_bytes()
        catalog = self.root / "OfficialCatalog"
        export_game_data.publish_catalog(catalog, {"CardDef.json": b"{}\n"})
        export_game_data.publish_catalog(catalog, {"CardDef.json": b"{ }\n"})
        self.assertEqual(before, (self.out / text.FILE_NAME).read_bytes())


if __name__ == "__main__":
    unittest.main()
