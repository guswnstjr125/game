using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-040E (#200) 공용 몬스터 staging 계약과 RD-18 §6.11 (D-1 효과 ID, D-2 G11 보스 본체 제외, D-3 아군 자동 선택, FIX-01~08).
    /// 기대값은 RD-15 R4-A(A1~A7 사용자 승인), RD-18 부록 §1·§2에서 가져온다.
    /// 거부 사례 표는 tools/test_check_catalog_staging_common_monsters.py와 같다 (C# staging·전체 카탈로그·Python 3경로 일치).
    /// 정적 데이터 계약만 검증한다. 특성 4종 실행은 RUNTIME-DEFERRED 후속 런타임 책임이다.
    /// </summary>
    [Category("IMP_040E")]
    public class Imp040eCommonMonsterDataContractTests
    {
        private const string MonstersFile = "monsters-common.xlsx";
        private const string CardsFile = "cards-common.xlsx";
        private const string MonT = SchemaTableNames.AllyMonsterDef;
        private const string EffT = SchemaTableNames.EffectDef;
        private const string CardT = SchemaTableNames.CardDef;
        private const string RelicT = SchemaTableNames.RelicDef;

        // (코드, 이름, 카드 비용, HP, ATK, DEF, 도발, 특성)
        private static readonly (string code, string name, int cost, int hp, int atk, int def, bool taunt, string trait)[] OfficialMonsters =
        {
            ("G10", "예비 교대병", 1, 5, 2, 0, false, "EFF.MON.COM.G10"),
            ("G11", "쇠뇌 지원병", 2, 7, 4, 0, false, "EFF.MON.COM.G11"),
            ("G09", "전선 방벽병", 2, 8, 2, 2, true, null),
            ("G25", "중열 보병", 2, 8, 3, 1, false, null),
            ("G26", "전열 호위병", 2, 8, 2, 1, false, "EFF.MON.COM.G26"),
            ("G12", "포대 운반병", 3, 12, 3, 1, false, "EFF.MON.COM.G12"),
            ("G01", "중갑 수비병", 3, 14, 2, 2, false, null),
        };

        private static readonly Dictionary<string, Dictionary<string, object>> OfficialEffects = new Dictionary<string, Dictionary<string, object>>(StringComparer.Ordinal)
        {
            ["EFF.MON.COM.G10"] = new Dictionary<string, object> { ["displayName"] = "예비 교대병 · 소환 시 가장 이른 다른 아군 Shield", ["kind"] = "Shield",
                ["applicationMode"] = "Grant", ["amount"] = 1.0, ["triggerEvent"] = "OnSummon", ["targetScope"] = "EarliestOtherLivingAlly",
                ["sourceFilter"] = "ShieldAbsorbAndExpire" },
            ["EFF.MON.COM.G11"] = new Dictionary<string, object> { ["displayName"] = "쇠뇌 지원병 · 소환 시 가장 이른 적 몬스터 피해", ["kind"] = "Damage",
                ["applicationMode"] = "Grant", ["amount"] = 2.0, ["triggerEvent"] = "OnSummon", ["targetScope"] = "EarliestLivingEnemyMonster",
                ["sourceFilter"] = "SkillDamageFormula" },
            ["EFF.MON.COM.G26"] = new Dictionary<string, object> { ["displayName"] = "전열 호위병 · 턴 시작 가장 이른 다른 아군 Shield", ["kind"] = "Shield",
                ["applicationMode"] = "Grant", ["amount"] = 2.0, ["triggerEvent"] = "PlayerTurnStart", ["targetScope"] = "EarliestOtherLivingAlly",
                ["sourceFilter"] = "ShieldAbsorbAndExpire", ["originalCardCombatLimit"] = 2.0, ["successRule"] = "ActualShieldGainAtLeastOne" },
            ["EFF.MON.COM.G12"] = new Dictionary<string, object> { ["displayName"] = "포대 운반병 · 소환 시 적 몬스터 전체 피해", ["kind"] = "Damage",
                ["applicationMode"] = "Grant", ["amount"] = 2.0, ["triggerEvent"] = "OnSummon", ["targetScope"] = "AllEnemyMonsters",
                ["sourceFilter"] = "SkillDamageFormula" },
        };

        private static readonly string[] CommonMonsterIds = OfficialMonsters.Select(m => "RD15_M_" + m.code).OrderBy(x => x, StringComparer.Ordinal).ToArray();

        // ---------- 공통 도우미 ----------

        private static string RepoRoot()
        {
            foreach (string start in new[] { TestContext.CurrentContext.TestDirectory, Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
            {
                var dir = new DirectoryInfo(start);
                while (dir != null)
                {
                    if (File.Exists(Path.Combine(dir.FullName, "DarkLegion", "CatalogStaging", "classes.xlsx")))
                        return dir.FullName;
                    dir = dir.Parent;
                }
            }
            Assert.Fail("저장소 루트를 찾을 수 없습니다.");
            return null;
        }

        private static string StagingDir() => Path.Combine(RepoRoot(), "DarkLegion", "CatalogStaging");

        private static Dictionary<string, List<Dictionary<string, object>>> Raw(string file)
        {
            string path = Path.Combine(StagingDir(), file);
            Assert.IsTrue(File.Exists(path), file + " 파일이 없습니다.");
            return Imp038ClassStartDeckDataContractTests.ReadWorkbook(path);
        }

        private static void NormalizeIntArrays(Dictionary<string, List<Dictionary<string, object>>> sheets)
        {
            foreach (var row in sheets.Values.SelectMany(rows => rows))
                foreach (string key in row.Keys.ToList())
                    if (row[key] is IList<object> list && list.Count > 0 && list.All(v => v is string s && int.TryParse(s, out _)))
                        row[key] = list.Select(v => (object)(double)int.Parse((string)v, CultureInfo.InvariantCulture)).ToList();
        }

        private static CatalogStagingDocument ToDocument(string file, Dictionary<string, List<Dictionary<string, object>>> sheets)
        {
            var tables = new Dictionary<string, IReadOnlyList<DataRow>>(StringComparer.Ordinal);
            foreach (var kv in sheets)
                tables[kv.Key] = kv.Value.Select(r => new DataRow(new Dictionary<string, object>(r, StringComparer.Ordinal))).ToArray();
            return new CatalogStagingDocument(file, tables);
        }

        private static Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>> AllSheets()
        {
            var all = new Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>(StringComparer.Ordinal);
            foreach (string path in Directory.GetFiles(StagingDir(), "*.xlsx").OrderBy(p => p, StringComparer.Ordinal))
            {
                string file = Path.GetFileName(path);
                var sheets = Raw(file);
                if (file == "relics.xlsx") NormalizeIntArrays(sheets);
                all[file] = sheets;
            }
            return all;
        }

        private static CatalogStagingValidationResult ValidateDocs(Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>> all) =>
            CatalogStagingValidator.Validate(all.Select(kv => ToDocument(kv.Key, kv.Value)).ToArray(), Imp039bEleCardDataContractTests.OfficialRegistry());

        private static CatalogStagingValidationResult ValidateAll(Action<Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>> edit = null)
        {
            var all = AllSheets();
            edit?.Invoke(all);
            return ValidateDocs(all);
        }

        private static Dictionary<string, object> Row(Dictionary<string, List<Dictionary<string, object>>> t, string table, string id) =>
            t[table].First(r => (string)r["id"] == id);

        private static string Dump(IEnumerable<DataValidationError> errors) => string.Join(" | ", errors.Select(e => e.ToString()));

        private static bool Has(IEnumerable<DataValidationError> errors, string table, string id, string field, string fragment) =>
            errors.Any(e => e.Table == table && e.RecordId == id && (field == null || e.Field == field) && e.Reason.Contains(fragment));

        private static bool HasAny(IEnumerable<DataValidationError> errors, string table, string id, string field) =>
            errors.Any(e => e.Table == table && e.RecordId == id && (field == null || e.Field == field));

        private static object Num(object v) => v is double d ? d : v is int i ? (double)i : v is long l ? (double)l : v;

        // ---------- 1. 공식 데이터 ----------

        [Test]
        public void Workbook_MatchesOfficial7Monsters_4Effects_CardLinks_AndAppendix()
        {
            var wb = Raw(MonstersFile);
            CollectionAssert.AreEquivalent(new[] { MonT, EffT }, wb.Keys);
            Assert.AreEqual(7, wb[MonT].Count);
            Assert.AreEqual(4, wb[EffT].Count);
            var cards = Raw(CardsFile)[CardT].Where(r => (string)r["kind"] == "Monster").ToDictionary(r => (string)r["id"], StringComparer.Ordinal);
            Assert.AreEqual(7, cards.Count);
            var appendix = File.ReadAllLines(Path.Combine(RepoRoot(), "docs", "redesign", "RD-18_부록_콘텐츠_ID_등록표.md"))
                .Where(l => l.StartsWith("| `RD15_M_G", StringComparison.Ordinal))
                .Select(l => l.Trim().Trim('|').Split('|').Select(c => c.Trim()).ToArray())
                .ToDictionary(c => c[0].Trim('`'), StringComparer.Ordinal);
            CollectionAssert.AreEquivalent(CommonMonsterIds, appendix.Keys);

            foreach (var m in OfficialMonsters)
            {
                string mid = "RD15_M_" + m.code, cid = "RD15_C_" + m.code;
                var row = Row(wb, MonT, mid);
                Assert.AreEqual((m.name, "Normal", "COM"), ((string)row["displayName"], (string)row["kind"], (string)row["classId"]), mid);
                Assert.AreEqual(((double)m.hp, (double)m.atk, (double)m.def), ((double)Num(row["hp"]), (double)Num(row["atk"]), (double)Num(row["def"])), mid);
                Assert.AreEqual(m.taunt ? "Defensive" : null, row.TryGetValue("taunt", out object t) ? t : null, mid);
                Assert.AreEqual(m.trait, row.TryGetValue("effectId", out object e) ? e : null, mid);
                Assert.IsFalse(row.ContainsKey("effectIds") || row.ContainsKey("cost"), mid);
                Assert.AreEqual((mid, (double)m.cost, "COM"), ((string)cards[cid]["monsterId"], (double)Num(cards[cid]["cost"]), (string)cards[cid]["classId"]), cid);
                var a = appendix[mid];
                Assert.AreEqual((m.name, m.hp, m.atk, m.def, cid),
                    (a[1], int.Parse(a[4], CultureInfo.InvariantCulture), int.Parse(a[5], CultureInfo.InvariantCulture), int.Parse(a[6], CultureInfo.InvariantCulture), a[7].Trim('`')), mid);
            }
            foreach (var kv in OfficialEffects)
            {
                var row = Row(wb, EffT, kv.Key);
                CollectionAssert.AreEquivalent(kv.Value.Keys.Concat(new[] { "id" }), row.Keys, kv.Key);
                foreach (var f in kv.Value) Assert.AreEqual(f.Value, Num(row[f.Key]), kv.Key + "." + f.Key);
            }
        }

        // ---------- 2. 수량·PendingExternal (FIX-08) ----------

        [Test]
        public void Staging_Alone_Pending0_Resolved4_And_Full13Files_Pending0_Resolved847()
        {
            var alone = CatalogStagingValidator.Validate(new[] { ToDocument(MonstersFile, Raw(MonstersFile)) }, Imp039bEleCardDataContractTests.OfficialRegistry());
            Assert.IsTrue(alone.IsValid, Dump(alone.Errors));
            Assert.AreEqual(0, alone.PendingExternalReferences.Count);
            Assert.AreEqual(4, alone.ResolvedInternalReferenceCount);

            var all = AllSheets();
            Assert.AreEqual(17, all.Count); // IMP-040E: monsters-common.xlsx, IMP-041A: enemies.xlsx, IMP-041B: bosses.xlsx, IMP-041C: encounters.xlsx, IMP-043B: run-events.xlsx 추가
            Assert.AreEqual(517 + 11 + 26 + 12 + 25 + 53, all.Values.Sum(wb => wb.Values.Sum(rows => rows.Count))); // IMP-041A: 26, IMP-041B: 12, IMP-041C: 25, IMP-043B: 53
            int Count(string table) => all.Values.Sum(wb => wb.TryGetValue(table, out var rows) ? rows.Count : 0);
            Assert.AreEqual((182, 100, 187 + 6 + 2, 16), (Count(CardT), Count(MonT), Count(EffT), Count(SchemaTableNames.PoolDef))); // IMP-041A: 6, IMP-041B: 2
            var full = ValidateDocs(all);
            Assert.IsTrue(full.IsValid, Dump(full.Errors));
            Assert.AreEqual(0, full.PendingExternalReferences.Count);
            // 공용 몬스터 카드 monsterId 7건 해소 + 특성 참조 4건 (836 + 7 + 4 = 847), IMP-041A: +11+8 (866), IMP-041B: +9+8 (883), IMP-041C: +66 (949)
            Assert.AreEqual(836 + 7 + 4 + 11 + 8 + 9 + 8 + 66 + 49 + 6, full.ResolvedInternalReferenceCount); // IMP-043B: +49 (998), FIX-QA-05 (#379): NodeBuff poolId 3·effectId 3 +6 (1004)
        }

        [Test]
        public void Staging_WithoutCommonMonsterDomain_KeepsTrackedPendingExternalPolicy()
        {
            // FIX-06: 공용 몬스터 도메인 미적재는 오류가 아니라 TrackedPendingExternal 7건이다 (단일·부분 staging).
            var all = AllSheets();
            all.Remove(MonstersFile);
            var res = ValidateDocs(all);
            Assert.IsTrue(res.IsValid, Dump(res.Errors));
            CollectionAssert.AreEquivalent(CommonMonsterIds, res.PendingExternalReferences.Select(p => p.TargetId));
            Assert.IsTrue(res.PendingExternalReferences.All(p => p.OwnerDomain == MonstersFile));
            Assert.AreEqual(836 + 11 + 8 + 9 + 8 + 66 + 49 + 6, res.ResolvedInternalReferenceCount); /* FIX-QA-05 (#379): NodeBuff poolId 3·effectId 3 +6 */ // IMP-041A: +11+8, IMP-041B: +9+8, IMP-041C: +66 (인카운터 원소는 적·보스 도메인 소유), IMP-043B: +49 (run-events 참조는 공용 몬스터와 무관)
        }

        // ---------- 3. 거부 사례 (FIX-01~06, Python REJECTIONS와 동일) ----------

        private sealed class Case
        {
            public string Name, Table, Id, Field, Fragment;
            public Action<Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>> Edit;
        }

        private static Case C(string name, Action<Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>> edit,
            string table, string id, string field, string fragment) =>
            new Case { Name = name, Edit = edit, Table = table, Id = id, Field = field, Fragment = fragment };

        private static Action<Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>> Set(string file, string table, string id, string key, object value) =>
            all => { var r = Row(all[file], table, id); if (value == null) r.Remove(key); else r[key] = value; };

        private static Action<Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>> Mon(string id, string key, object value) => Set(MonstersFile, MonT, id, key, value);
        private static Action<Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>> Eff(string id, string key, object value) => Set(MonstersFile, EffT, id, key, value);

        private static Action<Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>> Both(
            params Action<Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>>[] edits) =>
            all => { foreach (var e in edits) e(all); };

        private static Action<Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>> RemoveRows(string table, params string[] ids) =>
            all => all[MonstersFile][table].RemoveAll(r => ids.Contains((string)r["id"]));

        private static IEnumerable<Case> Rejections()
        {
            // FIX-01: 공식 공용 몬스터 7종 고정
            yield return C("G10 hp 6", Mon("RD15_M_G10", "hp", 6.0), MonT, "RD15_M_G10", "hp", "공식 공용 몬스터");
            yield return C("G01 displayName", Mon("RD15_M_G01", "displayName", "중장 수비병"), MonT, "RD15_M_G01", "displayName", "공식 공용 몬스터");
            yield return C("G25 kind Token", Mon("RD15_M_G25", "kind", "Token"), MonT, "RD15_M_G25", "kind", "Normal");
            yield return C("G11 classId CLASS.ELE", Mon("RD15_M_G11", "classId", "CLASS.ELE"), MonT, "RD15_M_G11", "classId", "COM");
            yield return C("G09 taunt missing", Mon("RD15_M_G09", "taunt", null), MonT, "RD15_M_G09", "taunt", "Defensive");
            yield return C("G10 taunt extra", Mon("RD15_M_G10", "taunt", "Defensive"), MonT, "RD15_M_G10", "taunt", "도발이 없습니다");
            yield return C("G01 trait added", Mon("RD15_M_G01", "effectId", "EFF.MON.COM.G10"), MonT, "RD15_M_G01", "effectId", "특성 없는 공식 공용 몬스터");
            yield return C("G10 trait removed", Mon("RD15_M_G10", "effectId", null), MonT, "RD15_M_G10", "effectId", "EFF.MON.COM.G10");
            yield return C("G10 trait swapped to G26", Both(Mon("RD15_M_G10", "effectId", "EFF.MON.COM.G26"), Mon("RD15_M_G26", "effectId", "EFF.MON.COM.G10")),
                MonT, "RD15_M_G10", "effectId", "공식 특성은 EFF.MON.COM.G10");
            yield return C("G12 extra cost field", Mon("RD15_M_G12", "cost", 3.0), MonT, "RD15_M_G12", "cost", "승인되지 않은 필드");
            yield return C("G25 element Fire", Mon("RD15_M_G25", "element", "Fire"), MonT, "RD15_M_G25", "element", "CLASS.ELE");
            yield return C("unregistered RD15_M_G99", all => all[MonstersFile][MonT].Add(new Dictionary<string, object>(StringComparer.Ordinal)
                { ["id"] = "RD15_M_G99", ["displayName"] = "임의", ["kind"] = "Normal", ["classId"] = "COM", ["hp"] = 5.0, ["atk"] = 2.0, ["def"] = 0.0 }),
                MonT, "RD15_M_G99", "id", "공식 공용 몬스터 7종");
            // FIX-02: 공식 특성 효과 4종 고정
            yield return C("G10 amount 2", Eff("EFF.MON.COM.G10", "amount", 2.0), EffT, "EFF.MON.COM.G10", "amount", "공식 공용 몬스터 특성");
            yield return C("G10 displayName", Eff("EFF.MON.COM.G10", "displayName", "임의"), EffT, "EFF.MON.COM.G10", "displayName", "공식 공용 몬스터 특성");
            yield return C("G10 self target", Eff("EFF.MON.COM.G10", "targetScope", "Self"), EffT, "EFF.MON.COM.G10", "targetScope", "EarliestOtherLivingAlly");
            yield return C("G26 selectable target", Eff("EFF.MON.COM.G26", "targetScope", "OtherAllyOne"), EffT, "EFF.MON.COM.G26", "targetScope", "EarliestOtherLivingAlly");
            yield return C("G11 boss-inclusive target", Eff("EFF.MON.COM.G11", "targetScope", "EarliestLivingEnemy"), EffT, "EFF.MON.COM.G11", "targetScope", "EarliestLivingEnemyMonster");
            yield return C("G11 revive trigger", Eff("EFF.MON.COM.G11", "triggerEvent", "OnSummonOrSelfRevived"), EffT, "EFF.MON.COM.G11", "triggerEvent", "OnSummon");
            yield return C("G12 single target", Eff("EFF.MON.COM.G12", "targetScope", "EnemyOne"), EffT, "EFF.MON.COM.G12", "targetScope", "AllEnemyMonsters");
            yield return C("G12 fixed damage", Eff("EFF.MON.COM.G12", "sourceFilter", "FixedShieldable"), EffT, "EFF.MON.COM.G12", "sourceFilter", "SkillDamageFormula");
            yield return C("G12 extra statusId", Eff("EFF.MON.COM.G12", "statusId", "STATUS_BURN"), EffT, "EFF.MON.COM.G12", "statusId", "승인되지 않은 필드");
            yield return C("G26 limit 3", Eff("EFF.MON.COM.G26", "originalCardCombatLimit", 3.0), EffT, "EFF.MON.COM.G26", "originalCardCombatLimit", "2");
            yield return C("G26 successRule missing", Eff("EFF.MON.COM.G26", "successRule", null), EffT, "EFF.MON.COM.G26", "successRule", "ActualShieldGainAtLeastOne");
            yield return C("G26 entity limit", Both(Eff("EFF.MON.COM.G26", "originalCardCombatLimit", null), Eff("EFF.MON.COM.G26", "entityCombatLimit", 2.0)),
                EffT, "EFF.MON.COM.G26", "entityCombatLimit", "승인되지 않은 필드");
            yield return C("unregistered EFF.MON.COM.G99", all => all[MonstersFile][EffT].Add(new Dictionary<string, object>(StringComparer.Ordinal)
                { ["id"] = "EFF.MON.COM.G99", ["displayName"] = "임의", ["kind"] = "Shield", ["applicationMode"] = "Grant", ["amount"] = 1.0,
                  ["triggerEvent"] = "OnSummon", ["targetScope"] = "Self", ["sourceFilter"] = "ShieldAbsorbAndExpire" }),
                EffT, "EFF.MON.COM.G99", "id", "공식 공용 몬스터 특성 4종");
            yield return C("COM-only scope borrowed by ELE", Set("monsters-ele.xlsx", EffT, "EFF.MON.ELE.NM12", "targetScope", "EarliestOtherLivingAlly"),
                EffT, "EFF.MON.ELE.NM12", "targetScope", "공식 공용 몬스터 특성 전용");
            yield return C("COM-only scope borrowed by NEC", Set("monsters-nec.xlsx", EffT, "EFF.MON.NEC.NM05", "targetScope", "EarliestLivingEnemyMonster"),
                EffT, "EFF.MON.NEC.NM05", "targetScope", "공식 공용 몬스터 특성 전용");
            // FIX-03: 클래스 소유권
            yield return C("HOL monster refs COM trait", Both(Set("monsters-hol.xlsx", MonT, "RD15_M_HOL_NM05", "effectId", "EFF.MON.COM.G10"), Mon("RD15_M_G10", "effectId", null)),
                MonT, "RD15_M_HOL_NM05", "effectId", "COM 아군 몬스터만");
            yield return C("COM monster refs HOL trait", Both(Mon("RD15_M_G25", "effectId", "EFF.MON.HOL.NM06"), Set("monsters-hol.xlsx", MonT, "RD15_M_HOL_NM06", "effectId", null)),
                MonT, "RD15_M_G25", "effectId", "CLASS.HOL 아군 몬스터만");
            yield return C("COM trait as CombatHeal", Eff("EFF.MON.COM.G10", "kind", "Heal"), MonT, "RD15_M_G10", "effectId", "전투 중 전용 회복");
            // FIX-04: 카드 효과와 몬스터 특성 분리
            yield return C("COM monster refs EFF.COM card effect", Mon("RD15_M_G25", "effectId", "EFF.COM.G03"), MonT, "RD15_M_G25", "effectId", "카드만");
            yield return C("COM monster refs curse effect", Mon("RD15_M_G01", "effectId", "EFF.CUR_001"), MonT, "RD15_M_G01", "effectId", "카드만");
            yield return C("common card refs COM trait", Set(CardsFile, CardT, "RD15_C_G02", "effectId", "EFF.MON.COM.G11"), CardT, "RD15_C_G02", "effectId", "몬스터");
            yield return C("relic refs COM trait", Set("relics.xlsx", RelicT, "RD17-N01", "effectId", "EFF.MON.COM.G12"), RelicT, "RD17-N01", "effectId", "몬스터");
            // FIX-06: 공식 검증 우회 차단
            yield return C("all 4 official effects removed", RemoveRows(EffT, OfficialEffects.Keys.ToArray()), MonT, "RD15_M_G10", "effectId", "EFF.MON.COM.G10");
            yield return C("official effect replaced by other valid effect", all =>
            {
                var e = all[MonstersFile][EffT];
                e[e.FindIndex(r => (string)r["id"] == "EFF.MON.COM.G10")] = new Dictionary<string, object>(StringComparer.Ordinal)
                {
                    ["id"] = "EFF.MON.COM.G10", ["displayName"] = "예비 교대병 · 소환 시 가장 이른 다른 아군 Shield", ["kind"] = "Shield",
                    ["applicationMode"] = "Grant", ["amount"] = 2.0, ["triggerEvent"] = "OnSummon", ["targetScope"] = "Self", ["sourceFilter"] = "ShieldAbsorbAndExpire",
                };
            }, EffT, "EFF.MON.COM.G10", "targetScope", "EarliestOtherLivingAlly");
            yield return C("G26 trait reference removed", Mon("RD15_M_G26", "effectId", null), MonT, "RD15_M_G26", "effectId", "EFF.MON.COM.G26");
            yield return C("effect removed + stats/name/kind tampered",
                Both(RemoveRows(EffT, "EFF.MON.COM.G11"), Mon("RD15_M_G11", "atk", 5.0), Mon("RD15_M_G11", "displayName", "쇠뇌병"), Mon("RD15_M_G11", "kind", "Token")),
                MonT, "RD15_M_G11", "atk", "공식 공용 몬스터");
            yield return C("official monster ID tampered", Mon("RD15_M_G10", "id", "RD15_M_G13"), MonT, "RD15_M_G13", "id", "공식 공용 몬스터 7종");
            yield return C("official monster ID tampered leaves card reference unresolved", Mon("RD15_M_G10", "id", "RD15_M_G13"),
                CardT, "RD15_C_G10", "monsterId", "소유 도메인 'monsters-common.xlsx'");
            yield return C("official monster row removed while domain loaded", RemoveRows(MonT, "RD15_M_G25"),
                CardT, "RD15_C_G25", "monsterId", "소유 도메인 'monsters-common.xlsx'");
        }

        [Test]
        public void Staging_Rejections_ReportExactLocationAndReason()
        {
            foreach (var c in Rejections())
            {
                var res = ValidateAll(c.Edit);
                Assert.IsFalse(res.IsValid, c.Name + " should fail");
                Assert.IsTrue(Has(res.Errors, c.Table, c.Id, c.Field, c.Fragment), $"{c.Name}: " + Dump(res.Errors));
            }
        }

        [Test]
        public void Staging_Standalone_StillRejectsTamperedIdsAndMissingTraits()
        {
            // 단독 파일 검증에서도 공식 ID 계약과 같은 도메인 누락 참조는 활성화 조건 없이 거부한다.
            var alone = Raw(MonstersFile);
            Row(alone, MonT, "RD15_M_G12")["hp"] = 11.0;
            alone[EffT].RemoveAll(r => (string)r["id"] == "EFF.MON.COM.G26");
            var res = CatalogStagingValidator.Validate(new[] { ToDocument(MonstersFile, alone) }, Imp039bEleCardDataContractTests.OfficialRegistry());
            Assert.IsTrue(Has(res.Errors, MonT, "RD15_M_G12", "hp", "공식 공용 몬스터"), Dump(res.Errors));
            Assert.IsTrue(HasAny(res.Errors, MonT, "RD15_M_G26", "effectId"), Dump(res.Errors));
        }

        // ---------- 4. 전체 카탈로그(DataSchemaValidator) 판정 일치 (FIX-05·06·07) ----------

        /// <summary>
        /// 공식 검증 경로(Official 문맥) 테스트 전용: 레거시 fixture 복사본에 승인된 공용 몬스터 7종·특성 4종과
        /// 공용 몬스터 카드 7종(cards-common.xlsx 원본 행)을 그대로 적용한다. 합성 몬스터 RD15_M_N77~N83과 그 카드
        /// RD15_C_M077~M083을 같은 수만큼 교체하므로 AllyMonsterDef 100·CardDef 182·Monster 카드 90 수량은 유지된다.
        /// 레거시 fixture 원본과 제품 데이터는 바꾸지 않는다.
        /// </summary>
        internal static void ApplyOfficialCommonMonsters(Dictionary<string, List<DataRow>> tables)
        {
            var monsters = Imp038ClassStartDeckDataContractTests.ReadWorkbook(Path.Combine(StagingDir(), MonstersFile));
            var cards = Imp038ClassStartDeckDataContractTests.ReadWorkbook(Path.Combine(StagingDir(), CardsFile))[CardT]
                .Where(r => (string)r["kind"] == "Monster").ToList();
            Assert.AreEqual((7, 4, 7), (monsters[MonT].Count, monsters[EffT].Count, cards.Count), "공용 몬스터 원본 행 수");
            for (int i = 0; i < 7; i++)
            {
                string oldMonster = $"RD15_M_N{77 + i:D2}", oldCard = $"RD15_C_M{77 + i:D3}";
                int mIdx = tables[MonT].FindIndex(r => r.Str("id") == oldMonster);
                int cIdx = tables[CardT].FindIndex(r => r.Str("id") == oldCard);
                Assert.IsTrue(mIdx >= 0 && cIdx >= 0 && tables[CardT][cIdx].Str("monsterId") == oldMonster, oldMonster);
                Assert.AreEqual(1, tables[CardT].Count(r => r.Str("monsterId") == oldMonster), oldMonster + " 단일 참조");
                tables[MonT][mIdx] = new DataRow(new Dictionary<string, object>(monsters[MonT][i], StringComparer.Ordinal));
                tables[CardT][cIdx] = new DataRow(new Dictionary<string, object>(cards[i], StringComparer.Ordinal));
            }
            tables[EffT].AddRange(monsters[EffT].Select(r => new DataRow(new Dictionary<string, object>(r, StringComparer.Ordinal))));
        }

        /// <summary><see cref="ApplyOfficialCommonMonsters"/>의 역적용: 공용 몬스터 카드·몬스터를 레거시 합성 행으로 되돌리고 특성 4종을 뺀다.</summary>
        internal static void RevertOfficialCommonMonsters(Dictionary<string, List<DataRow>> tables)
        {
            var legacy = DataSchemaValidationTests.BuildValidFullCatalogRows();
            for (int i = 0; i < OfficialMonsters.Length; i++)
            {
                int mIdx = tables[MonT].FindIndex(r => r.Str("id") == "RD15_M_" + OfficialMonsters[i].code);
                int cIdx = tables[CardT].FindIndex(r => r.Str("id") == "RD15_C_" + OfficialMonsters[i].code);
                if (mIdx >= 0) tables[MonT][mIdx] = legacy[MonT].Single(r => r.Str("id") == $"RD15_M_N{77 + i:D2}");
                if (cIdx >= 0) tables[CardT][cIdx] = legacy[CardT].Single(r => r.Str("id") == $"RD15_C_M{77 + i:D3}");
            }
            tables[EffT].RemoveAll(r => OfficialEffects.ContainsKey(r.Str("id")));
        }

        private static SchemaValidationResult ValidateFull(Dictionary<string, List<DataRow>> tables, SchemaValidationOptions options = null)
        {
            var sheets = tables.Select(kv => new DataSheet(kv.Key, "test", kv.Value)).ToArray();
            return DataSchemaValidator.Validate(new GameData(sheets), options);
        }

        private static DataRow With(DataRow row, string key, object value)
        {
            var d = row.Columns.ToDictionary(c => c, c => row.TryGetRaw(c, out object v) ? v : null, StringComparer.Ordinal);
            if (value == null) d.Remove(key); else d[key] = value;
            return new DataRow(d);
        }

        private static Action<Dictionary<string, List<DataRow>>> FullSet(string table, string id, string key, object value) =>
            t => { int i = t[table].FindIndex(r => r.Str("id") == id); t[table][i] = With(t[table][i], key, value); };

        private static Dictionary<string, List<DataRow>> OfficialFull() => Imp039eCommonCurseCardDataContractTests.BuildValidOfficialFullCatalogRows();

        [Test]
        public void FullCatalog_OfficialFixture_AcceptsCommonMonsters_AndRejectsSameCasesAsStaging()
        {
            var baseline = OfficialFull();
            Assert.AreEqual((100, 182), (baseline[MonT].Count, baseline[CardT].Count));
            foreach (string mid in CommonMonsterIds) Assert.IsTrue(baseline[MonT].Any(r => r.Str("id") == mid), mid);
            var ok = ValidateFull(baseline);
            Assert.IsTrue(ok.IsValid, Dump(ok.Errors));

            var cases = new (string name, Action<Dictionary<string, List<DataRow>>> edit, string table, string id, string field, string fragment)[]
            {
                ("G10 hp 6", FullSet(MonT, "RD15_M_G10", "hp", 6.0), MonT, "RD15_M_G10", "hp", "공식 공용 몬스터"),
                ("G09 taunt missing", FullSet(MonT, "RD15_M_G09", "taunt", null), MonT, "RD15_M_G09", "taunt", "Defensive"),
                ("G01 trait added", FullSet(MonT, "RD15_M_G01", "effectId", "EFF.MON.COM.G10"), MonT, "RD15_M_G01", "effectId", "특성 없는 공식 공용 몬스터"),
                ("G11 boss-inclusive target", FullSet(EffT, "EFF.MON.COM.G11", "targetScope", "EarliestLivingEnemy"), EffT, "EFF.MON.COM.G11", "targetScope", "EarliestLivingEnemyMonster"),
                ("G26 limit 3", FullSet(EffT, "EFF.MON.COM.G26", "originalCardCombatLimit", 3.0), EffT, "EFF.MON.COM.G26", "originalCardCombatLimit", "2"),
                ("G12 fixed damage", FullSet(EffT, "EFF.MON.COM.G12", "sourceFilter", "FixedShieldable"), EffT, "EFF.MON.COM.G12", "sourceFilter", "SkillDamageFormula"),
                ("other class monster refs COM trait", t => { FullSet(MonT, "RD15_M_N01", "effectId", "EFF.MON.COM.G10")(t); FullSet(MonT, "RD15_M_G10", "effectId", null)(t); },
                    MonT, "RD15_M_N01", "effectId", "COM 아군 몬스터만"),
                ("COM monster refs curse effect", FullSet(MonT, "RD15_M_G25", "effectId", "EFF.CUR_001"), MonT, "RD15_M_G25", "effectId", "카드만"),
                ("unregistered EFF.MON.COM.G99", t => t[EffT].Add(new DataRow(new Dictionary<string, object>(StringComparer.Ordinal)
                    { ["id"] = "EFF.MON.COM.G99", ["displayName"] = "임의", ["kind"] = "Shield", ["applicationMode"] = "Grant", ["amount"] = 1.0,
                      ["triggerEvent"] = "OnSummon", ["targetScope"] = "Self", ["sourceFilter"] = "ShieldAbsorbAndExpire" })),
                    EffT, "EFF.MON.COM.G99", "id", "공식 공용 몬스터 특성 4종"),
                ("all 4 official effects removed", t => t[EffT].RemoveAll(r => OfficialEffects.ContainsKey(r.Str("id"))),
                    EffT, "EFF.MON.COM.G10", "id", "공식 전체 카탈로그"),
            };
            foreach (var c in cases)
            {
                var t = OfficialFull();
                c.edit(t);
                var res = ValidateFull(t);
                Assert.IsFalse(res.IsValid, c.name + " should fail");
                Assert.IsTrue(Has(res.Errors, c.table, c.id, c.field, c.fragment), $"{c.name}: " + Dump(res.Errors));
            }
        }

        [Test]
        public void FullCatalog_Official_RejectsWholeCommonMonsterDomainRemoval_EvenWhenCountsArePreserved()
        {
            // FIX-06: 공용 몬스터 7종·특성 4종을 모두 제거하고, 카드·몬스터를 합성 행으로 되돌려 수량·참조를 맞춘 우회도 거부한다.
            var t = OfficialFull();
            RevertOfficialCommonMonsters(t);
            Assert.AreEqual((100, 182), (t[MonT].Count, t[CardT].Count));
            foreach (var options in new[] { (SchemaValidationOptions)null, SchemaValidationOptions.StrictFullCatalog })
            {
                var res = ValidateFull(t, options);
                Assert.IsFalse(res.IsValid, "공식 전체 카탈로그에서 공용 몬스터 도메인 제거는 거부");
                foreach (string mid in CommonMonsterIds)
                    Assert.IsTrue(Has(res.Errors, MonT, mid, "id", "공식 전체 카탈로그"), mid + ": " + Dump(res.Errors));
                foreach (string eid in OfficialEffects.Keys)
                    Assert.IsTrue(Has(res.Errors, EffT, eid, "id", "공식 전체 카탈로그"), eid + ": " + Dump(res.Errors));
            }
            // 부분 카탈로그(수량 불변량 미강제)와 명시적 Legacy 문맥은 도메인 존재를 요구하지 않는다 (FIX-07: 기존 Legacy 정책 유지).
            Assert.IsFalse(Has(ValidateFull(t, SchemaValidationOptions.StructuralOnly).Errors, MonT, "RD15_M_G10", "id", "공식 전체 카탈로그"));
            var legacyOnly = ValidateFull(DataSchemaValidationTests.BuildValidFullCatalogRows(), SchemaValidationOptions.LegacyFullCatalog);
            Assert.IsTrue(legacyOnly.IsValid, "FIX-07 레거시 fixture 호환: " + Dump(legacyOnly.Errors));
        }

        [Test]
        public void FullCatalog_LegacyContext_DoesNotDisableOfficialIdContracts()
        {
            // FIX-07: 공식 RD15_M_G*·EFF.MON.COM.* ID 고정 계약은 Legacy 문맥에서도 해제되지 않는다.
            foreach (var options in new[] { SchemaValidationOptions.LegacyFullCatalog, SchemaValidationOptions.LegacyStructuralOnly })
            {
                var t = DataSchemaValidationTests.BuildValidFullCatalogRows();
                ApplyOfficialCommonMonsters(t);
                Assert.IsTrue(ValidateFull(t, options).IsValid, Dump(ValidateFull(t, options).Errors));
                FullSet(MonT, "RD15_M_G10", "hp", 6.0)(t);
                FullSet(EffT, "EFF.MON.COM.G11", "targetScope", "EarliestLivingEnemy")(t);
                var res = ValidateFull(t, options);
                Assert.IsTrue(Has(res.Errors, MonT, "RD15_M_G10", "hp", "공식 공용 몬스터"), Dump(res.Errors));
                Assert.IsTrue(Has(res.Errors, EffT, "EFF.MON.COM.G11", "targetScope", "EarliestLivingEnemyMonster"), Dump(res.Errors));
            }
        }
    }
}
