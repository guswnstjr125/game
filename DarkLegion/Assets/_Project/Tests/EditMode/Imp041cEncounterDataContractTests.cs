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
    /// IMP-041C (#203) 공식 전투 인카운터 25종 EncounterDef 정적 데이터 계약 및 RD-18 §6.14 검증
    /// (D-1 A·D-2a 수정 A·D-2b A·D-3 A, FIX-01~06, PM-01~10).
    /// 기대값은 RD-16 §5, RD-18 §9·부록 §4와 EXEC-01 승인 계약에서 가져온다.
    /// 거부 사례 표는 tools/test_check_catalog_staging_encounters.py와 1:1 동치다 (C# 전체 카탈로그·C# staging·Python staging 3경로 일치).
    /// 정적 데이터·스키마·전달 계약만 검증한다. 공식 EncounterDef의 실제 전투 초기화·대기열 충원·소환 실행은
    /// ENC-RT-A·ENEMY-RT·BOSS-RT (OWNER-UNRESOLVED, IMP-041C 직후 통합 검토·IMP-044 전 해결) 책임이며 이 테스트의 PASS는 전투 실행 PASS가 아니다.
    /// </summary>
    [Category("IMP_041C")]
    public class Imp041cEncounterDataContractTests
    {
        private const string EncountersFile = "encounters.xlsx";
        private const string EncT = SchemaTableNames.EncounterDef;
        private const string StructTag = "RD-04";
        private const string ExactTag = "공식 인카운터";
        private static readonly object Remove = new object();

        /// <summary>RD-16 §5 = RD-18 부록 §4 (D-1: Boss는 enemyIds[0] 본체 + 시작 하수인, D-2a: enemyIds 초기 활성·queueEnemyIds 초기 대기 명시).</summary>
        private static readonly (string id, int floor, string kind, string[] active, string[] queue)[] Official =
        {
            ("ENC.F1.N1", 1, "Normal", new[] { "N11" }, new string[0]),
            ("ENC.F1.N2", 1, "Normal", new[] { "N12" }, new string[0]),
            ("ENC.F1.N3", 1, "Normal", new[] { "N11", "N11" }, new string[0]),
            ("ENC.F1.E1", 1, "Elite", new[] { "L1", "N13" }, new[] { "N11" }),
            ("ENC.F1.B1", 1, "Boss", new[] { "B1", "N13" }, new string[0]),
            ("ENC.F2.N1", 2, "Normal", new[] { "N21" }, new string[0]),
            ("ENC.F2.N2", 2, "Normal", new[] { "N21", "N22" }, new string[0]),
            ("ENC.F2.N3", 2, "Normal", new[] { "N23", "N22" }, new[] { "N21", "N21" }),
            ("ENC.F2.E1", 2, "Elite", new[] { "L2", "N21" }, new[] { "N22" }),
            ("ENC.F2.B1", 2, "Boss", new[] { "B2", "N21" }, new string[0]),
            ("ENC.F3.N1", 3, "Normal", new[] { "N31", "N33" }, new string[0]),
            ("ENC.F3.N2", 3, "Normal", new[] { "N32", "N31" }, new[] { "N33", "N31" }),
            ("ENC.F3.N3", 3, "Normal", new[] { "N33", "N32" }, new[] { "N31", "N31" }),
            ("ENC.F3.E1", 3, "Elite", new[] { "L3", "N32" }, new[] { "N31" }),
            ("ENC.F3.B1", 3, "Boss", new[] { "B3", "N31", "N33" }, new string[0]),
            ("ENC.F4.N1", 4, "Normal", new[] { "N42", "N41" }, new string[0]),
            ("ENC.F4.N2", 4, "Normal", new[] { "N43", "N42" }, new[] { "N41", "N42" }),
            ("ENC.F4.N3", 4, "Normal", new[] { "N41", "N43" }, new[] { "N42", "N41" }),
            ("ENC.F4.E1", 4, "Elite", new[] { "L4", "N41" }, new[] { "N42" }),
            ("ENC.F4.B1", 4, "Boss", new[] { "B4", "N42", "N43" }, new string[0]),
            ("ENC.F5.N1", 5, "Normal", new[] { "N51", "N53" }, new string[0]),
            ("ENC.F5.N2", 5, "Normal", new[] { "N52", "N51" }, new[] { "N53", "N51" }),
            ("ENC.F5.N3", 5, "Normal", new[] { "N53", "N52" }, new[] { "N51", "N53" }),
            ("ENC.F5.E1", 5, "Elite", new[] { "L5", "N51" }, new[] { "N53" }),
            ("ENC.F5.B1", 5, "Boss", new[] { "B5", "N51", "N52" }, new string[0]),
        };

        private static List<object> Full(params string[] ids) => ids.Select(x => (object)("RD16-" + x)).ToList();

        private static string DisplayName(string id, int floor, string kind) =>
            kind == "Normal" ? $"{floor}층 일반 {id[id.Length - 1]}" : $"{floor}층 {(kind == "Elite" ? "정예" : "보스")}";

        internal static List<Dictionary<string, object>> ApprovedEncounterRows() =>
            Official.Select(o => new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["id"] = o.id, ["displayName"] = DisplayName(o.id, o.floor, o.kind), ["kind"] = o.kind, ["floor"] = (double)o.floor,
                ["enemyIds"] = Full(o.active), ["queueEnemyIds"] = Full(o.queue),
            }).ToList();

        // ---------- 파일·fixture 헬퍼 ----------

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

        /// <summary>테스트용 워크북 리더는 "[1,2]" 셀을 문자열 배열로 읽으므로 정수 배열(eligibleFloors 등)을 내보내기와 같은 수치로 맞춘다 (041B 테스트와 같은 처리).</summary>
        private static void NormalizeIntArrays(Dictionary<string, List<Dictionary<string, object>>> sheets)
        {
            foreach (var row in sheets.Values.SelectMany(rows => rows))
                foreach (string key in row.Keys.ToList())
                    if (row[key] is IList<object> list && list.Count > 0 && list.All(v => v is string s && int.TryParse(s, out _)))
                        row[key] = list.Select(v => (object)(double)int.Parse((string)v, CultureInfo.InvariantCulture)).ToList();
        }

        private static CatalogStagingDocument ToDocument(string file, Dictionary<string, List<Dictionary<string, object>>> sheets)
        {
            NormalizeIntArrays(sheets);
            return ToDocumentRaw(file, sheets);
        }

        private static CatalogStagingDocument ToDocumentRaw(string file, Dictionary<string, List<Dictionary<string, object>>> sheets) =>
            new CatalogStagingDocument(file, sheets.ToDictionary(
                kv => kv.Key, kv => (IReadOnlyList<DataRow>)kv.Value.Select(r => new DataRow(r)).ToList(), StringComparer.Ordinal));

        private static CatalogStagingDocument EncounterDoc(List<Dictionary<string, object>> rows) =>
            ToDocument(EncountersFile, new Dictionary<string, List<Dictionary<string, object>>>(StringComparer.Ordinal) { [EncT] = rows });

        private static CatalogStagingValidationResult Staging(params CatalogStagingDocument[] docs) =>
            CatalogStagingValidator.Validate(docs, Imp039bEleCardDataContractTests.OfficialRegistry());

        private static CatalogStagingDocument[] WithOwnerDomains(List<Dictionary<string, object>> encounters) => new[]
        {
            EncounterDoc(encounters), ToDocument("enemies.xlsx", Raw("enemies.xlsx")), ToDocument("bosses.xlsx", Raw("bosses.xlsx")),
        };

        private static object DeepClone(object value)
        {
            if (value is Dictionary<string, object> d) return d.ToDictionary(kv => kv.Key, kv => DeepClone(kv.Value), StringComparer.Ordinal);
            if (value is IReadOnlyList<object> l) return l.Select(DeepClone).ToList();
            return value;
        }

        /// <summary>
        /// 공식 검증 경로(Official 문맥) 테스트 전용: 레거시 fixture의 합성 EncounterDef 25행(공식 ID·합성 구성)을
        /// 승인된 encounters.xlsx 원본 행으로 같은 ID 자리에서 교체한다 (EncounterDef 25 유지, FIX-06).
        /// 적·보스 ID는 <see cref="Imp041aEnemyDataContractTests.ApplyOfficialEnemies"/>·<see cref="Imp041bBossDataContractTests.ApplyOfficialBosses"/>가
        /// 먼저 공식 ID로 바꿔 둔다. Python apply_official_encounter_fixture와 같은 규칙이다. 레거시 fixture 원본과 제품 데이터는 바꾸지 않는다.
        /// </summary>
        internal static void ApplyOfficialEncounters(Dictionary<string, List<DataRow>> tables)
        {
            var wb = Raw(EncountersFile);
            Assert.AreEqual(25, wb[EncT].Count, "encounters.xlsx 원본 행 수");
            ApplyEncounterRows(tables, wb[EncT]);
        }

        private static void ApplyEncounterRows(Dictionary<string, List<DataRow>> tables, IEnumerable<Dictionary<string, object>> rows)
        {
            foreach (var src in rows)
            {
                string id = (string)src["id"];
                int idx = tables[EncT].FindIndex(r => r.Str("id") == id);
                Assert.IsTrue(idx >= 0, id);
                tables[EncT][idx] = new DataRow((Dictionary<string, object>)DeepClone(src));
            }
        }

        /// <summary>공식 적·보스·저주·공용 몬스터 fixture에 승인 인카운터 25행(테스트 표)을 적용한 Official 전체 카탈로그.</summary>
        private static Dictionary<string, List<DataRow>> OfficialFull()
        {
            var tables = Imp039eCommonCurseCardDataContractTests.BuildValidOfficialFullCatalogRows();
            ApplyEncounterRows(tables, ApprovedEncounterRows());
            return tables;
        }

        private static SchemaValidationResult ValidateFull(Dictionary<string, List<DataRow>> tables, SchemaValidationOptions options = null) =>
            DataSchemaValidator.Validate(new GameData(DataSchemaValidationTests.Sheets(tables)), options);

        private static void EditRow(List<Dictionary<string, object>> rows, string id, (string key, object value)[] changes)
        {
            var row = rows.Single(r => (string)r["id"] == id);
            foreach (var (key, value) in changes)
            {
                if (ReferenceEquals(value, Remove)) row.Remove(key);
                else row[key] = DeepClone(value);
            }
        }

        private static void EditFull(Dictionary<string, List<DataRow>> tables, string id, (string key, object value)[] changes)
        {
            int idx = tables[EncT].FindIndex(r => r.Str("id") == id);
            var d = tables[EncT][idx].Columns.ToDictionary(c => c, c => tables[EncT][idx].TryGetRaw(c, out object v) ? DeepClone(v) : null, StringComparer.Ordinal);
            foreach (var (key, value) in changes)
            {
                if (ReferenceEquals(value, Remove)) d.Remove(key);
                else d[key] = DeepClone(value);
            }
            tables[EncT][idx] = new DataRow(d);
        }

        private static HashSet<(string id, string field)> Tagged(IEnumerable<DataValidationError> errors, string tag) =>
            new HashSet<(string, string)>(errors.Where(e => e.Table == EncT && e.Reason != null && e.Reason.Contains(tag)).Select(e => (e.RecordId, e.Field)));

        private static bool Has(IEnumerable<DataValidationError> errors, string table, string id, string field, string fragment = null) =>
            errors.Any(e => e.Table == table && e.RecordId == id && e.Field == field
                && (fragment == null || (e.Reason ?? "").Contains(fragment) || (e.ActualOrTargetValue ?? "").Contains(fragment)));

        private static string Dump(IEnumerable<DataValidationError> errors) =>
            string.Join("\n", errors.Select(e => $"{e.Table}/{e.RecordId}.{e.Field} [{e.ErrorKind}] ({e.ActualOrTargetValue}): {e.Reason}"));

        private static (string, object)[] C(params (string, object)[] changes) => changes;

        private static (string, string)[] Exp(params (string, string)[] expected) => expected;

        /// <summary>Python STRUCTURAL_CASES와 1:1. 기대값은 RD-04 태그 구조 오류의 (id, field) 집합이다.</summary>
        private static readonly (string name, string id, (string, object)[] changes, (string, string)[] expected)[] StructuralCases =
        {
            ("P1 normal active 4 allowed", "ENC.F2.N3", C(("enemyIds", Full("N23", "N22", "N21", "N21")), ("queueEnemyIds", Full())), Exp()),
            ("P2 active+queue 10 allowed", "ENC.F2.N3", C(("enemyIds", Full("N23", "N22")), ("queueEnemyIds", Full(Enumerable.Repeat("N21", 8).ToArray()))), Exp()),
            ("P3 boss body + 4 minions allowed", "ENC.F1.B1", C(("enemyIds", Full("B1", "N13", "N11", "N11", "N13"))), Exp()),
            ("P4 fieldConcurrentLimit ignores queue", "ENC.F3.N2", C(("queueEnemyIds", Full("N33", "N33"))), Exp()),
            ("P5 N33 active 1 + queue 1 allowed", "ENC.F3.N3", C(("queueEnemyIds", Full("N33", "N31"))), Exp()),
            ("N1 normal active 5", "ENC.F2.N3", C(("enemyIds", Full("N23", "N22", "N21", "N21", "N22")), ("queueEnemyIds", Full())), Exp(("ENC.F2.N3", "enemyIds"))),
            ("N2 active+queue 11", "ENC.F2.N3", C(("enemyIds", Full("N23", "N22")), ("queueEnemyIds", Full(Enumerable.Repeat("N21", 9).ToArray()))), Exp(("ENC.F2.N3", "queueEnemyIds"))),
            ("N3 boss 5 minions", "ENC.F1.B1", C(("enemyIds", Full("B1", "N13", "N11", "N11", "N13", "N11"))), Exp(("ENC.F1.B1", "enemyIds"))),
            ("N4 boss 2 bodies", "ENC.F1.B1", C(("enemyIds", Full("B1", "B2"))), Exp(("ENC.F1.B1", "enemyIds[1]"))),
            ("N5 boss not first", "ENC.F1.B1", C(("enemyIds", Full("N13", "B1"))), Exp(("ENC.F1.B1", "enemyIds[0]"), ("ENC.F1.B1", "enemyIds[1]"))),
            ("N6 boss fight queue", "ENC.F1.B1", C(("queueEnemyIds", Full("N13"))), Exp(("ENC.F1.B1", "queueEnemyIds"))),
            ("N7 boss in normal active", "ENC.F1.N1", C(("enemyIds", Full("N11", "B1"))), Exp(("ENC.F1.N1", "enemyIds[1]"))),
            ("N8 boss in normal queue", "ENC.F2.N3", C(("queueEnemyIds", Full("N21", "B2"))), Exp(("ENC.F2.N3", "queueEnemyIds[1]"))),
            ("N9 elite in normal", "ENC.F1.N1", C(("enemyIds", Full("N11", "L1"))), Exp(("ENC.F1.N1", "enemyIds[1]"))),
            ("N10 elite encounter without elite", "ENC.F1.E1", C(("enemyIds", Full("N13", "N11"))), Exp(("ENC.F1.E1", "enemyIds"))),
            ("N11 boss encounter without boss body", "ENC.F1.B1", C(("enemyIds", Full("N13"))), Exp(("ENC.F1.B1", "enemyIds[0]"))),
            ("L1 combatSpawnLimit N12 active 2", "ENC.F1.N2", C(("enemyIds", Full("N12", "N12"))), Exp(("ENC.F1.N2", "enemyIds[1]"))),
            ("L2 combatSpawnLimit N23 active+queue", "ENC.F2.N3", C(("queueEnemyIds", Full("N21", "N23"))), Exp(("ENC.F2.N3", "queueEnemyIds[1]"))),
            ("L3 combatSpawnLimit N43 active+queue", "ENC.F4.N2", C(("queueEnemyIds", Full("N41", "N43"))), Exp(("ENC.F4.N2", "queueEnemyIds[1]"))),
            ("L4 combatSpawnLimit N52 active 2", "ENC.F5.N2", C(("enemyIds", Full("N52", "N52"))), Exp(("ENC.F5.N2", "enemyIds[1]"))),
            ("L5 fieldConcurrentLimit N33 active 2", "ENC.F3.N1", C(("enemyIds", Full("N31", "N33", "N33"))), Exp(("ENC.F3.N1", "enemyIds[2]"))),
        };

        /// <summary>Python EXACT_CASES와 1:1. 기대값은 공식 인카운터 정확값 오류의 (id, field) 집합이다.</summary>
        private static readonly (string name, string id, (string, object)[] changes, (string, string)[] expected)[] ExactCases =
        {
            ("E1 active order swapped", "ENC.F2.N3", C(("enemyIds", Full("N22", "N23"))), Exp(("ENC.F2.N3", "enemyIds"))),
            ("E2 duplicate element removed", "ENC.F1.N3", C(("enemyIds", Full("N11"))), Exp(("ENC.F1.N3", "enemyIds"))),
            ("E3 queue order swapped", "ENC.F3.N2", C(("queueEnemyIds", Full("N31", "N33"))), Exp(("ENC.F3.N2", "queueEnemyIds"))),
            ("E4 displayName changed", "ENC.F1.N1", C(("displayName", "1층 일반1")), Exp(("ENC.F1.N1", "displayName"))),
            ("E5 floor changed", "ENC.F1.N1", C(("floor", 2.0)), Exp(("ENC.F1.N1", "floor"))),
            ("E6 kind changed", "ENC.F1.N2", C(("kind", "Elite")), Exp(("ENC.F1.N2", "kind"))),
            ("E7 official queue omitted", "ENC.F2.N3", C(("queueEnemyIds", Remove)), Exp(("ENC.F2.N3", "queueEnemyIds"))),
            ("E8 extra column", "ENC.F1.N1", C(("note", "x")), Exp(("ENC.F1.N1", "note"))),
            ("E9 synthetic composition", "ENC.F1.N1", C(("enemyIds", Full("N12"))), Exp(("ENC.F1.N1", "enemyIds"))),
            ("E10 empty official queue omitted is equal", "ENC.F1.N1", C(("queueEnemyIds", Remove)), Exp()),
        };

        // ---------- G01·G02·G13: encounters.xlsx 25행 정확 일치, 층·유형 수량, 순서·중복 ----------

        [Test]
        public void G01_EncountersWorkbook_25Rows_MatchRd16AndAppendixExactly()
        {
            var actual = Raw(EncountersFile);
            CollectionAssert.AreEquivalent(new[] { EncT }, actual.Keys);
            var rows = actual[EncT];
            Assert.AreEqual(25, rows.Count);
            var expected = ApprovedEncounterRows();
            CollectionAssert.AreEqual(expected.Select(r => r["id"]).ToArray(), rows.Select(r => r["id"]).ToArray(), "행 순서 (층·N1~N3·E1·B1)");
            foreach (var exp in expected)
            {
                string id = (string)exp["id"];
                var act = rows.Single(r => (string)r["id"] == id);
                CollectionAssert.AreEquivalent(exp.Keys, act.Keys, id);
                Assert.AreEqual(exp["displayName"], act["displayName"], id);
                Assert.AreEqual(exp["kind"], act["kind"], id);
                Assert.AreEqual(exp["floor"], act["floor"], id);
                CollectionAssert.AreEqual((IEnumerable<object>)exp["enemyIds"], (IEnumerable<object>)act["enemyIds"], id + ".enemyIds");
                CollectionAssert.AreEqual((IEnumerable<object>)exp["queueEnemyIds"], (IEnumerable<object>)act["queueEnemyIds"], id + ".queueEnemyIds");
            }
        }

        [Test]
        public void G02_G13_FloorKindCounts_ReferenceArithmetic_AndOrderDuplicatesPreserved()
        {
            var rows = Raw(EncountersFile)[EncT];
            for (int f = 1; f <= 5; f++) Assert.AreEqual(5, rows.Count(r => (double)r["floor"] == f), "floor " + f);
            CollectionAssert.AreEqual(new[] { 15, 5, 5 }, new[] { "Normal", "Elite", "Boss" }.Select(k => rows.Count(r => (string)r["kind"] == k)).ToArray());
            List<object> L(Dictionary<string, object> r, string f) => ((IEnumerable<object>)r[f]).ToList();
            int active = rows.Sum(r => L(r, "enemyIds").Count - ((string)r["kind"] == "Boss" ? 1 : 0));
            int queue = rows.Sum(r => L(r, "queueEnemyIds").Count);
            int bosses = rows.Count(r => (string)r["kind"] == "Boss");
            Assert.AreEqual((45, 19, 5), (active, queue, bosses)); // IMP-109 (UD-01 A, D-112): F3~F5 보스 시작 하수인 +3 (42 -> 45)
            Assert.AreEqual(25, rows.SelectMany(r => L(r, "enemyIds").Concat(L(r, "queueEnemyIds"))).Distinct().Count());
            var byId = rows.ToDictionary(r => (string)r["id"]);
            CollectionAssert.AreEqual(Full("N11", "N11"), L(byId["ENC.F1.N3"], "enemyIds"));
            CollectionAssert.AreEqual(Full("N31", "N31"), L(byId["ENC.F3.N3"], "queueEnemyIds"));
            CollectionAssert.AreEqual(Full("N23", "N22"), L(byId["ENC.F2.N3"], "enemyIds"));
            CollectionAssert.AreEqual(Full("B5", "N51", "N52"), L(byId["ENC.F5.B1"], "enemyIds"));
            Assert.AreEqual(0, L(byId["ENC.F5.B1"], "queueEnemyIds").Count);
        }

        // ---------- G21·G23: 단독/전체 staging 참조 수량 ----------

        [Test]
        public void G21_G23_Staging_Alone66Pending25Unique_And_Full16Files591Rows949Resolved()
        {
            var alone = Staging(ToDocument(EncountersFile, Raw(EncountersFile)));
            Assert.IsTrue(alone.IsValid, Dump(alone.Errors));
            Assert.AreEqual(0, alone.ResolvedInternalReferenceCount);
            Assert.AreEqual(69, alone.PendingExternalReferences.Count, "활성 45 + 대기 19 + 보스 본체 5 (IMP-109: +3)");
            Assert.AreEqual(25, alone.PendingExternalReferences.Select(p => p.TargetId).Distinct().Count());
            Assert.AreEqual(50, alone.PendingExternalReferences.Count(p => p.Field.StartsWith("enemyIds[", StringComparison.Ordinal)));
            Assert.AreEqual(19, alone.PendingExternalReferences.Count(p => p.Field.StartsWith("queueEnemyIds[", StringComparison.Ordinal)));
            CollectionAssert.AreEquivalent(new[] { "bosses.xlsx" },
                alone.PendingExternalReferences.Where(p => p.TargetId.StartsWith("RD16-B", StringComparison.Ordinal)).Select(p => p.OwnerDomain).Distinct().ToArray());

            string[] files = Directory.GetFiles(StagingDir(), "*.xlsx").OrderBy(p => p, StringComparer.Ordinal).ToArray();
            Assert.AreEqual(17, files.Length, "17개 staging 파일 (IMP-043B: run-events.xlsx 추가)");
            var docs = files.Select(p => ToDocument(Path.GetFileName(p), Imp038ClassStartDeckDataContractTests.ReadWorkbook(p))).ToArray();
            var full = Staging(docs);
            Assert.IsTrue(full.IsValid, Dump(full.Errors));
            Assert.AreEqual(591 + 53 + 20 + 8, docs.Sum(d => d.Tables.Values.Sum(r => r.Count))); // IMP-109: Starter Relic 4 + Effect 4 (+8 -> 672)
            Assert.AreEqual(25, docs.Sum(d => d.Tables.TryGetValue(EncT, out var r) ? r.Count : 0));
            Assert.AreEqual(0, full.PendingExternalReferences.Count);
            Assert.AreEqual(949 + 49 + 6 + 30 + 11, full.ResolvedInternalReferenceCount, "IMP-109: +11 -> 1045");
        }

        // ---------- FIX-03·04 / PM-02·03·05: 구조·생성 제한 (3경로 동치, 정확값과 분리) ----------

        [Test]
        public void StructuralCases_SameVerdict_CSharpStaging_FullOfficial_AndLegacyWithoutExactChecks()
        {
            var baseline = Staging(WithOwnerDomains(ApprovedEncounterRows()));
            Assert.IsTrue(baseline.IsValid, Dump(baseline.Errors));
            var fullOk = ValidateFull(OfficialFull());
            Assert.IsTrue(fullOk.IsValid, Dump(fullOk.Errors));

            foreach (var (name, id, changes, expected) in StructuralCases)
            {
                var exp = new HashSet<(string, string)>(expected);

                var rows = ApprovedEncounterRows();
                EditRow(rows, id, changes);
                var st = Staging(WithOwnerDomains(rows));
                CollectionAssert.AreEquivalent(exp, Tagged(st.Errors, StructTag), name + " [C# staging]\n" + Dump(st.Errors));

                var full = OfficialFull();
                EditFull(full, id, changes);
                var fr = ValidateFull(full);
                CollectionAssert.AreEquivalent(exp, Tagged(fr.Errors, StructTag), name + " [C# full Official]\n" + Dump(fr.Errors));

                // PM-02: 정확값 검사를 끈 Legacy 문맥에서도 같은 구조 판정 (구조 검사는 정확값 검사와 독립)
                var legacy = OfficialFull();
                EditFull(legacy, id, changes);
                var lr = ValidateFull(legacy, SchemaValidationOptions.LegacyStructuralOnly);
                CollectionAssert.AreEquivalent(exp, Tagged(lr.Errors, StructTag), name + " [C# Legacy]\n" + Dump(lr.Errors));
                Assert.AreEqual(0, Tagged(lr.Errors, ExactTag).Count, name + " Legacy 문맥은 공식 정확값 검사를 하지 않는다\n" + Dump(lr.Errors));
            }
        }

        // ---------- FIX-05 / PM-07: 정확값·존재 (Official/StructuralOnly/Legacy 문맥 분리) ----------

        [Test]
        public void ExactCases_SameVerdict_StagingFullOfficialAndStructuralOnly_LegacyIgnores()
        {
            foreach (var (name, id, changes, expected) in ExactCases)
            {
                var exp = new HashSet<(string, string)>(expected);

                var rows = ApprovedEncounterRows();
                EditRow(rows, id, changes);
                var st = Staging(EncounterDoc(rows));
                CollectionAssert.AreEquivalent(exp, Tagged(st.Errors, ExactTag), name + " [C# staging]\n" + Dump(st.Errors));
                Assert.AreEqual(exp.Count == 0, st.IsValid, name + "\n" + Dump(st.Errors));

                foreach (var opt in new[] { SchemaValidationOptions.StrictFullCatalog, SchemaValidationOptions.StructuralOnly })
                {
                    var full = OfficialFull();
                    EditFull(full, id, changes);
                    var fr = ValidateFull(full, opt);
                    CollectionAssert.AreEquivalent(exp, Tagged(fr.Errors, ExactTag),
                        $"{name} [C# full Official, counts={opt.EnforceExactCatalogCounts}]\n{Dump(fr.Errors)}");
                }

                var legacy = OfficialFull();
                EditFull(legacy, id, changes);
                Assert.AreEqual(0, Tagged(ValidateFull(legacy, SchemaValidationOptions.LegacyStructuralOnly).Errors, ExactTag).Count, name + " [Legacy]");
            }
        }

        [Test]
        public void PresenceDuplicateUnregisteredAndSyntheticReplacement_ByContext()
        {
            // staging: encounters.xlsx 적재 시 25종 존재 강제
            var missing = ApprovedEncounterRows();
            missing.RemoveAll(r => (string)r["id"] == "ENC.F3.E1");
            var st = Staging(EncounterDoc(missing));
            Assert.IsTrue(Has(st.Errors, EncT, "ENC.F3.E1", "id"), Dump(st.Errors));

            var dup = ApprovedEncounterRows();
            dup.Add((Dictionary<string, object>)DeepClone(dup[0]));
            st = Staging(EncounterDoc(dup));
            Assert.IsTrue(st.Errors.Any(e => e.Table == EncT && e.RecordId == "ENC.F1.N1" && e.ErrorKind == SchemaErrorKind.DuplicateId), Dump(st.Errors));

            var unreg = ApprovedEncounterRows();
            var extra = (Dictionary<string, object>)DeepClone(unreg[0]);
            extra["id"] = "ENC.F6.N1";
            extra["displayName"] = "6층 일반 1";
            unreg.Add(extra);
            st = Staging(EncounterDoc(unreg));
            Assert.IsTrue(Has(st.Errors, EncT, "ENC.F6.N1", "id", "등록되지 않은"), Dump(st.Errors));

            var renamed = ApprovedEncounterRows();
            renamed[0]["id"] = "ENC.X.N1";
            st = Staging(EncounterDoc(renamed));
            Assert.IsTrue(Has(st.Errors, EncT, "ENC.X.N1", "id", "등록되지 않은"), Dump(st.Errors));
            Assert.IsTrue(Has(st.Errors, EncT, "ENC.F1.N1", "id"), Dump(st.Errors));

            // encounters.xlsx 미적재 staging은 25종 존재를 강제하지 않는다
            var noEnc = Staging(ToDocument("enemies.xlsx", Raw("enemies.xlsx")), ToDocument("bosses.xlsx", Raw("bosses.xlsx")));
            Assert.IsTrue(noEnc.IsValid, Dump(noEnc.Errors));

            // 전체 카탈로그 Official: 합성 교체(수량 25 유지)는 정확값 위반, 행 누락·미등록 ID는 존재·등록 위반
            var synthetic = Imp039eCommonCurseCardDataContractTests.BuildValidOfficialFullCatalogRows();
            ApplyEncounterRows(synthetic, ApprovedEncounterRows());
            int i = synthetic[EncT].FindIndex(r => r.Str("id") == "ENC.F2.E1");
            synthetic[EncT][i] = new DataRow(new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["id"] = "ENC.F2.E9", ["displayName"] = "2층 정예", ["kind"] = "Elite", ["floor"] = 2.0,
                ["enemyIds"] = Full("L2", "N21"), ["queueEnemyIds"] = Full("N22"),
            });
            var strict = ValidateFull(synthetic);
            Assert.IsTrue(Has(strict.Errors, EncT, "ENC.F2.E1", "id", "공식 전체 카탈로그"), Dump(strict.Errors));
            Assert.IsTrue(Has(strict.Errors, EncT, "ENC.F2.E9", "id", "등록되지 않은"), Dump(strict.Errors));
            // StructuralOnly(Official): 존재 강제는 없지만 미등록 공식 공간 ID와 잘못된 공식 행은 거부
            var structural = ValidateFull(synthetic, SchemaValidationOptions.StructuralOnly);
            Assert.IsFalse(Has(structural.Errors, EncT, "ENC.F2.E1", "id", "공식 전체 카탈로그"), Dump(structural.Errors));
            Assert.IsTrue(Has(structural.Errors, EncT, "ENC.F2.E9", "id", "등록되지 않은"), Dump(structural.Errors));
            // Legacy: 명시적 Legacy 문맥의 합성 fixture(공식 ENC ID·합성 구성)는 통과 보존, 자동 강등 없음
            var legacy = ValidateFull(DataSchemaValidationTests.BuildValidFullCatalogRows(), SchemaValidationOptions.LegacyFullCatalog);
            Assert.IsTrue(legacy.IsValid, Dump(legacy.Errors));
            var legacyAsOfficial = ValidateFull(DataSchemaValidationTests.BuildValidFullCatalogRows(), SchemaValidationOptions.StructuralOnly);
            Assert.IsTrue(Tagged(legacyAsOfficial.Errors, ExactTag).Contains(("ENC.F1.N1", "enemyIds")), "Official 문맥은 합성 구성을 공식 행으로 허용하지 않는다\n" + Dump(legacyAsOfficial.Errors));
        }

        // ---------- PM-08: 자료형·필수 필드·참조 ----------

        [Test]
        public void TypesRequiredFieldsAndReferences_RejectedInStagingAndFullCatalog()
        {
            var cases = new (string name, (string, object)[] changes, string field)[]
            {
                ("enemyIds not array", C(("enemyIds", "RD16-N11")), "enemyIds"),
                ("enemyIds element not string", C(("enemyIds", new List<object> { 11.0 })), "enemyIds[0]"),
                ("enemyIds empty", C(("enemyIds", new List<object>())), "enemyIds"),
                ("enemyIds missing", C(("enemyIds", Remove)), "enemyIds"),
                ("enemyIds null", C(("enemyIds", null)), "enemyIds"),
                ("queue not array", C(("queueEnemyIds", "x")), "queueEnemyIds"),
                ("queue null", C(("queueEnemyIds", null)), "queueEnemyIds"),
                ("queue element not string", C(("queueEnemyIds", new List<object> { true })), "queueEnemyIds[0]"),
                ("queue element empty", C(("queueEnemyIds", new List<object> { " " })), "queueEnemyIds[0]"),
                ("floor string", C(("floor", "1")), "floor"),
                ("floor bool", C(("floor", true)), "floor"),
                ("floor float", C(("floor", 1.5)), "floor"),
                ("floor 0", C(("floor", 0.0)), "floor"),
                ("floor missing", C(("floor", Remove)), "floor"),
            };
            foreach (var (name, changes, field) in cases)
            {
                var rows = ApprovedEncounterRows();
                EditRow(rows, "ENC.F1.N1", changes);
                var st = Staging(EncounterDoc(rows));
                Assert.IsFalse(st.IsValid, name);
                Assert.IsTrue(Has(st.Errors, EncT, "ENC.F1.N1", field), name + " [staging]\n" + Dump(st.Errors));

                var full = OfficialFull();
                EditFull(full, "ENC.F1.N1", changes);
                var fr = ValidateFull(full);
                Assert.IsTrue(Has(fr.Errors, EncT, "ENC.F1.N1", field), name + " [full]\n" + Dump(fr.Errors));
            }

            // 읽기에 실패한 배열은 참조 검사를 하지 않는다 (3경로 동일, 원소 위치 어긋남 방지)
            {
                var rows = ApprovedEncounterRows();
                EditRow(rows, "ENC.F2.N3", C(("queueEnemyIds", new List<object> { 5.0, "RD16-N99" })));
                var st = Staging(EncounterDoc(rows));
                Assert.IsTrue(Has(st.Errors, EncT, "ENC.F2.N3", "queueEnemyIds[0]"), Dump(st.Errors));
                Assert.IsFalse(st.Errors.Any(e => e.ErrorKind != SchemaErrorKind.InvalidType && e.Field.StartsWith("queueEnemyIds[", StringComparison.Ordinal)), Dump(st.Errors));
                var full = OfficialFull();
                EditFull(full, "ENC.F2.N3", C(("queueEnemyIds", new List<object> { 5.0, "RD16-N99" })));
                var fr = ValidateFull(full);
                Assert.IsFalse(fr.Errors.Any(e => e.Field == "queueEnemyIds" && e.ErrorKind == SchemaErrorKind.MissingReference), Dump(fr.Errors));
            }

            // 참조 종류 불일치·미등록 적 ID: staging은 원소 위치, 전체 카탈로그는 기존 필드 위치(enemyIds)
            foreach (var (name, target, kind) in new[] { ("kind mismatch", "CUR_001", SchemaErrorKind.ReferenceKindMismatch), ("unregistered", "RD16-N99", SchemaErrorKind.MissingReference) })
            {
                var rows = ApprovedEncounterRows();
                EditRow(rows, "ENC.F1.N1", C(("enemyIds", new List<object> { target })));
                var st = Staging(EncounterDoc(rows));
                Assert.IsTrue(st.Errors.Any(e => e.Table == EncT && e.RecordId == "ENC.F1.N1" && e.Field == "enemyIds[0]"), name + "\n" + Dump(st.Errors));
                Assert.IsFalse(st.PendingExternalReferences.Any(p => p.TargetId == target), name);

                var full = OfficialFull();
                EditFull(full, "ENC.F1.N1", C(("enemyIds", new List<object> { target })));
                var fr = ValidateFull(full);
                Assert.IsTrue(fr.Errors.Any(e => e.Table == EncT && e.RecordId == "ENC.F1.N1" && e.Field == "enemyIds" && e.ErrorKind == kind), name + "\n" + Dump(fr.Errors));
            }
        }

        [Test]
        public void G22_LoadedOwnerDomainMissingTarget_IsInvalidReference_NotPendingExternal()
        {
            var enemies = Raw("enemies.xlsx");
            enemies[SchemaTableNames.EnemyDef].RemoveAll(r => (string)r["id"] == "RD16-N13");
            var res = Staging(EncounterDoc(ApprovedEncounterRows()), ToDocument("enemies.xlsx", enemies));
            Assert.IsFalse(res.IsValid);
            Assert.IsTrue(res.Errors.Any(e => e.Table == EncT && e.RecordId == "ENC.F1.E1" && e.Field == "enemyIds[1]" && e.ErrorKind == SchemaErrorKind.MissingReference), Dump(res.Errors));
            Assert.IsTrue(res.Errors.Any(e => e.Table == EncT && e.RecordId == "ENC.F1.B1" && e.Field == "enemyIds[1]" && e.ErrorKind == SchemaErrorKind.MissingReference), Dump(res.Errors));
            Assert.IsFalse(res.PendingExternalReferences.Any(p => p.TargetId == "RD16-N13"));
            CollectionAssert.AreEquivalent(Enumerable.Range(1, 5).Select(f => $"RD16-B{f}").ToArray(),
                res.PendingExternalReferences.Where(p => p.ExpectedKind == StaticContentKind.Enemy).Select(p => p.TargetId).ToArray(), "보스 도메인 미적재 → 보스 본체 5건 PendingExternal 유지");
        }

        // ---------- FIX-02 / PM-06: F89·FIX-10A 실제 배치 층 교차 검증 (정확값 거부와 독립) ----------

        [Test]
        public void G24_Fix10A_PlacementCrossCheck_RunsInStagingAndFullCatalog_Independently()
        {
            // B5(전체 광역)를 2층 보스 인카운터에 배치: 교차 검증이 BossPatternDef/BP.BOSS.B5에 별도 오류를 낸다
            var moved = ApprovedEncounterRows();
            EditRow(moved, "ENC.F2.B1", C(("enemyIds", Full("B5", "N21"))));
            var st = Staging(WithOwnerDomains(moved));
            Assert.IsTrue(Has(st.Errors, SchemaTableNames.BossPatternDef, "BP.BOSS.B5", "rangeType", "FIX-10A"), Dump(st.Errors));
            var full = OfficialFull();
            EditFull(full, "ENC.F2.B1", C(("enemyIds", Full("B5", "N21"))));
            var fr = ValidateFull(full);
            Assert.IsTrue(Has(fr.Errors, SchemaTableNames.BossPatternDef, "BP.BOSS.B5", "rangeType", "FIX-10A"), Dump(fr.Errors));
            // 정확값 검사를 끈 Legacy 문맥에서도 교차 검증은 동작한다
            var legacy = OfficialFull();
            EditFull(legacy, "ENC.F2.B1", C(("enemyIds", Full("B5", "N21"))));
            var lr = ValidateFull(legacy, SchemaValidationOptions.LegacyStructuralOnly);
            Assert.IsTrue(Has(lr.Errors, SchemaTableNames.BossPatternDef, "BP.BOSS.B5", "rangeType", "FIX-10A"), Dump(lr.Errors));

            // 실제 배치 층 변경 → 1~2층 배치·선언 floor 불일치 모두 교차 검증이 낸다
            var floor2 = ApprovedEncounterRows();
            EditRow(floor2, "ENC.F5.B1", C(("floor", 2.0)));
            st = Staging(WithOwnerDomains(floor2));
            Assert.IsTrue(Has(st.Errors, SchemaTableNames.BossPatternDef, "BP.BOSS.B5", "rangeType", "FIX-10A"), Dump(st.Errors));
            Assert.IsTrue(Has(st.Errors, SchemaTableNames.BossPatternDef, "BP.BOSS.B5", "floor", "FIX-10A"), Dump(st.Errors));

            // 배치 행이 없으면 ID/이름으로 추정하지 않고 오류
            var noPlacement = ApprovedEncounterRows();
            noPlacement.RemoveAll(r => (string)r["id"] == "ENC.F5.B1");
            st = Staging(WithOwnerDomains(noPlacement));
            Assert.IsTrue(Has(st.Errors, SchemaTableNames.BossPatternDef, "BP.BOSS.B5", "floor", "확인할 수 없습니다"), Dump(st.Errors));

            // encounters.xlsx 미적재 부분 staging은 기존 PendingExternal 계약대로 교차 검증을 하지 않는다
            var bossesOnly = Staging(ToDocument("bosses.xlsx", Raw("bosses.xlsx")));
            Assert.IsTrue(bossesOnly.IsValid, Dump(bossesOnly.Errors));
        }

        // ---------- T04 / PM-04: Excel → JSON → Core 전달 (순서·중복·빈 대기열 보존) ----------

        [Test]
        public void G25_OfficialCatalogLoader_PreservesEncounterArrayOrderDuplicatesAndEmptyQueue()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "dl_imp041c_loader_" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(tempDir);
                OfficialCatalogLoaderTests.WriteOfficialCatalogFixture(tempDir, OfficialFull());
                var result = OfficialCatalogLoader.LoadDirectory(tempDir);
                Assert.IsTrue(result.IsValid, string.Join("\n", result.Errors.Select(e => e.ToString())));
                var rows = result.Catalog.Schema.RowsOf(EncT);
                Assert.AreEqual(25, rows.Count);
                List<object> Arr(string id, string field) =>
                    rows.Single(r => r.Str("id") == id).TryGetRaw(field, out object v) ? ((IReadOnlyList<object>)v).ToList() : null;
                CollectionAssert.AreEqual(Full("N11", "N11"), Arr("ENC.F1.N3", "enemyIds"));
                CollectionAssert.AreEqual(Full("N23", "N22"), Arr("ENC.F2.N3", "enemyIds"));
                CollectionAssert.AreEqual(Full("N21", "N21"), Arr("ENC.F2.N3", "queueEnemyIds"));
                CollectionAssert.AreEqual(Full("N42", "N41"), Arr("ENC.F4.N3", "queueEnemyIds"));
                CollectionAssert.AreEqual(Full("B5", "N51", "N52"), Arr("ENC.F5.B1", "enemyIds"));
                Assert.AreEqual(0, Arr("ENC.F5.B1", "queueEnemyIds").Count);
                Assert.IsFalse(result.Catalog.EffectLinks.Any(l => l.OwnerTable == EncT), "EncounterDef는 효과 연결이 없다");
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }
    }
}
