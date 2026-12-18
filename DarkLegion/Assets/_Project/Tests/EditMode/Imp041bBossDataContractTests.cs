using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-041B (#202) 공식 보스 5종·BossPatternDef 5종·EFF.BOSS 2종 정적 데이터 계약 및 RD-18 §6.13 검증 (D-1~D-4, FIX-01~09, PM-01~06).
    /// 기대값은 RD-16 §7~§10, RD-18 부록 §3·§3.2, CONTRACT-FIX-01 승인 계약에서 가져온다.
    /// 거부 사례 표는 tools/test_check_catalog_staging_bosses.py와 1:1 동치다 (C# staging·전체 카탈로그·Python 3경로 일치).
    /// 정적 데이터·스키마·연결 계약만 검증한다. 실제 보스 전투 실행과 BossPatternDef→BossStep 변환은
    /// BOSS-RT-01~05 (OWNER-UNRESOLVED, IMP-041C 직후 통합 검토·IMP-044 전 해결) 책임이다.
    /// </summary>
    [Category("IMP_041B")]
    public class Imp041bBossDataContractTests
    {
        private const string BossesFile = "bosses.xlsx";
        private const string EneT = SchemaTableNames.EnemyDef;
        private const string PatT = SchemaTableNames.BossPatternDef;
        private const string EffT = SchemaTableNames.EffectDef;
        private const string OfficialBoss = "공식 보스";
        private const string OfficialPattern = "공식 보스 패턴";
        private const string OfficialEffect = "공식 보스 효과";

        private static Dictionary<string, object> StepBasic(int step) =>
            new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["step"] = (double)step, ["stepKind"] = "BasicAttack", ["actionClass"] = "DirectAttack",
            };

        private static Dictionary<string, object> StepPoison(int step) =>
            new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["step"] = (double)step, ["stepKind"] = "DirectAttackWithEffect", ["actionClass"] = "DirectAttack",
                ["effectId"] = "EFF.BOSS.B2_POISON",
            };

        private static Dictionary<string, object> StepSummon(int step, string spawnEnemyId) =>
            new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["step"] = (double)step, ["stepKind"] = "Summon", ["actionClass"] = "Summon",
                ["spawnEnemyId"] = spawnEnemyId, ["spawnCount"] = 1.0, ["spawnCombatLimit"] = 1.0,
            };

        private static Dictionary<string, object> StepCurse(int step) =>
            new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["step"] = (double)step, ["stepKind"] = "CreateCurse", ["actionClass"] = "OtherSpecial",
                ["handlerId"] = "CreateBattleCurse", ["curseCardId"] = "CUR_001", ["createCount"] = 1.0,
                ["curseDestination"] = "DiscardPile", ["curseBattleSafetyCap"] = 3.0,
            };

        private static Dictionary<string, object> StepExecute(int step) =>
            new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["step"] = (double)step, ["stepKind"] = "ExecuteAttack", ["actionClass"] = "DirectAttack",
                ["handlerId"] = "Execute", ["executeThresholdNum"] = 1.0, ["executeThresholdDen"] = 2.0,
                ["executeEligibleTarget"] = "AllyMonsterOnly", ["executeFallbackAction"] = "BasicAttack",
            };

        private static Dictionary<string, object> StepPhaseAoE(int step) =>
            new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["step"] = (double)step, ["stepKind"] = "PhaseAoE", ["actionClass"] = "AllAoE", ["rangeType"] = "AllAoE",
                ["effectId"] = "EFF.BOSS.B5_AOE", ["requiredPhase"] = 1.0, ["discardIfPhasePassed"] = true,
            };

        private static List<object> BuildSteps(Func<int, Dictionary<string, object>> custom)
        {
            var list = new List<object>(10);
            for (int s = 1; s <= 10; s++) list.Add(custom(s) ?? StepBasic(s));
            return list;
        }

        private static Dictionary<string, object> BossEnemy(string id, string name, int floor, int hp, int atk, int def) =>
            new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["id"] = id, ["displayName"] = name, ["kind"] = "Boss",
                ["floor"] = (double)floor, ["hp"] = (double)hp, ["atk"] = (double)atk, ["def"] = (double)def,
            };

        private static Dictionary<string, object> BossPattern(
            string id, string name, string bossId, int floor, bool twoPhase, List<object> steps)
        {
            var row = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["id"] = id, ["displayName"] = name, ["kind"] = "OfficialCycle",
                ["bossId"] = bossId, ["floor"] = (double)floor,
                ["postStepsRepeat"] = "BasicAttack", ["recoveryRule"] = "UndoOnZeroExecution",
                ["phaseMode"] = twoPhase ? "TwoPhase" : "SinglePhase",
                ["steps"] = steps,
            };
            if (twoPhase)
            {
                row["phaseTransitionCount"] = 1.0;
                row["phaseTransitionHpThreshold"] = 25.0;
                row["phaseHandlerId"] = "BossPhase";
                row["phase2EffectId"] = "EFF.BOSS.B5_AOE";
                row["phase2ActionClass"] = "AllAoE";
                row["phase2RangeType"] = "AllAoE";
                row["phase2ReplacePolicy"] = "NextBasicAttackKeepAfterFixedSteps";
            }
            return row;
        }

        internal static Dictionary<string, List<Dictionary<string, object>>> BuildApprovedBossTables() =>
            new Dictionary<string, List<Dictionary<string, object>>>(StringComparer.Ordinal)
            {
                [EneT] = new List<Dictionary<string, object>>
                {
                    BossEnemy("RD16-B1", "묘지 파수꾼", 1, 28, 3, 1),
                    BossEnemy("RD16-B2", "독림의 어미", 2, 32, 3, 1),
                    BossEnemy("RD16-B3", "성소의 저주술사", 3, 36, 4, 1),
                    BossEnemy("RD16-B4", "타락한 심판관", 4, 42, 4, 1),
                    BossEnemy("RD16-B5", "심연의 왕", 5, 50, 5, 1),
                },
                [PatT] = new List<Dictionary<string, object>>
                {
                    BossPattern("BP.BOSS.B1", "묘지 파수꾼 패턴", "RD16-B1", 1, false,
                        BuildSteps(s => s == 5 ? StepSummon(5, "RD16-N13") : null)),
                    BossPattern("BP.BOSS.B2", "독림의 어미 패턴", "RD16-B2", 2, false,
                        BuildSteps(s => s == 1 || s == 3 ? StepPoison(s) : s == 5 ? StepSummon(5, "RD16-N21") : null)),
                    BossPattern("BP.BOSS.B3", "성소의 저주술사 패턴", "RD16-B3", 3, false,
                        BuildSteps(s => s == 2 || s == 4 ? StepCurse(s) : s == 5 ? StepSummon(5, "RD16-N31") : null)),
                    BossPattern("BP.BOSS.B4", "타락한 심판관 패턴", "RD16-B4", 4, false,
                        BuildSteps(s => s == 3 || s == 6 || s == 9 ? StepExecute(s) : s == 5 ? StepSummon(5, "RD16-N42") : null)),
                    BossPattern("BP.BOSS.B5", "심연의 왕 패턴", "RD16-B5", 5, true,
                        BuildSteps(s => s == 4 ? StepPhaseAoE(4) : s == 6 ? StepSummon(6, "RD16-N51") : null)),
                },
                [EffT] = new List<Dictionary<string, object>>
                {
                    new Dictionary<string, object>(StringComparer.Ordinal)
                    {
                        ["id"] = "EFF.BOSS.B2_POISON",
                        ["displayName"] = "독림의 어미 · 직접 공격 대상 아군 몬스터 Poison 2",
                        ["kind"] = "ApplyStatus", ["amount"] = 2.0, ["statusId"] = "STATUS_POISON",
                        ["triggerEvent"] = "OnOwnDirectAttack", ["targetScope"] = "AttackTargetMonster",
                    },
                    new Dictionary<string, object>(StringComparer.Ordinal)
                    {
                        ["id"] = "EFF.BOSS.B5_AOE",
                        ["displayName"] = "심연의 왕 · 페이즈별 전체 광역 피해 4",
                        ["kind"] = "Damage", ["amount"] = 4.0,
                        ["triggerEvent"] = "BossPhaseAoEAction",
                        ["targetScope"] = "LivingAlliesAndPlayerInSpawnOrder",
                        ["sourceFilter"] = "EnemyAreaDamageNoCounter",
                    },
                },
            };

        private static readonly string[] BossIds = { "RD16-B1", "RD16-B2", "RD16-B3", "RD16-B4", "RD16-B5" };
        private static readonly string[] PatternIds = { "BP.BOSS.B1", "BP.BOSS.B2", "BP.BOSS.B3", "BP.BOSS.B4", "BP.BOSS.B5" };
        private static readonly string[] BossEffectIds = { "EFF.BOSS.B2_POISON", "EFF.BOSS.B5_AOE" };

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
            NormalizeIntArrays(sheets);
            var map = new Dictionary<string, IReadOnlyList<DataRow>>(StringComparer.Ordinal);
            foreach (var kv in sheets)
                map[kv.Key] = kv.Value.Select(r => new DataRow(r)).ToList();
            return new CatalogStagingDocument(file, map);
        }

        private static object DeepClone(object value)
        {
            if (value is Dictionary<string, object> d)
                return d.ToDictionary(kv => kv.Key, kv => DeepClone(kv.Value), StringComparer.Ordinal);
            if (value is IReadOnlyDictionary<string, object> rd)
                return rd.ToDictionary(kv => kv.Key, kv => DeepClone(kv.Value), StringComparer.Ordinal);
            if (value is List<object> l) return l.Select(DeepClone).ToList();
            if (value is IReadOnlyList<object> rl) return rl.Select(DeepClone).ToList();
            return value;
        }

        private static Dictionary<string, List<Dictionary<string, object>>> CloneTables(Dictionary<string, List<Dictionary<string, object>>> src) =>
            src.ToDictionary(kv => kv.Key, kv => kv.Value.Select(r => (Dictionary<string, object>)DeepClone(r)).ToList(), StringComparer.Ordinal);

        private static Dictionary<string, object> Row(Dictionary<string, List<Dictionary<string, object>>> tables, string table, string id) =>
            tables[table].Single(r => string.Equals((string)r["id"], id, StringComparison.Ordinal));

        private static List<object> StepsOf(Dictionary<string, object> patternRow) => (List<object>)patternRow["steps"];

        private static Dictionary<string, object> StepAt(Dictionary<string, List<Dictionary<string, object>>> tables, string patternId, int index) =>
            (Dictionary<string, object>)StepsOf(Row(tables, PatT, patternId))[index];

        private static bool Has(IReadOnlyList<DataValidationError> errors, string table, string id, string field, string fragment) =>
            errors.Any(e => e.Table == table && e.RecordId == id && e.Field == field
                && (e.Reason != null && e.Reason.Contains(fragment) || e.ActualOrTargetValue != null && e.ActualOrTargetValue.Contains(fragment)));

        private static string Dump(IEnumerable<DataValidationError> errors) =>
            string.Join("\n", errors.Select(e => $"{e.Table}/{e.RecordId}.{e.Field} [{e.ErrorKind}] ({e.ActualOrTargetValue}): {e.Reason}"));

        private static SchemaValidationResult ValidateFull(Dictionary<string, List<DataRow>> tables, SchemaValidationOptions options = null)
        {
            var sheets = tables.Select(kv => new DataSheet(kv.Key, "test", kv.Value)).ToArray();
            return DataSchemaValidator.Validate(new GameData(sheets), options);
        }

        private static Dictionary<string, List<DataRow>> BuildFullWithApprovedBosses(bool includeOfficialBosses = true)
        {
            var tables = Imp039eCommonCurseCardDataContractTests.BuildValidOfficialFullCatalogRows();
            if (!includeOfficialBosses) return tables;
            ApplyBossRows(tables, BuildApprovedBossTables());
            return tables;
        }

        /// <summary>
        /// 공식 검증 경로(Official 문맥) 테스트 전용: 승인된 bosses.xlsx 원본 행으로 합성 보스 RD16-B01~B05,
        /// 합성 패턴 BP.F1~F5, 보스 EncounterDef enemyIds를 같은 자리에서 교체하고 EFF.BOSS 2종을 추가한다.
        /// EnemyDef 25·BossPatternDef 5 수량은 유지된다. 레거시 fixture 원본과 제품 데이터는 바꾸지 않는다.
        /// </summary>
        internal static void ApplyOfficialBosses(Dictionary<string, List<DataRow>> tables)
        {
            var wb = Raw(BossesFile);
            Assert.AreEqual((5, 5, 2), (wb[EneT].Count, wb[PatT].Count, wb[EffT].Count), "bosses.xlsx 원본 행 수");
            ApplyBossRows(tables, wb);
        }

        private static void ApplyBossRows(Dictionary<string, List<DataRow>> tables, Dictionary<string, List<Dictionary<string, object>>> bossTables)
        {
            var bossMap = new Dictionary<string, string>(StringComparer.Ordinal);
            var patMap = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int f = 1; f <= 5; f++)
            {
                bossMap[$"RD16-B{f:D2}"] = $"RD16-B{f}";
                patMap[$"BP.F{f}"] = $"BP.BOSS.B{f}";
            }
            foreach (var kv in bossMap)
            {
                int idx = tables[EneT].FindIndex(r => r.Str("id") == kv.Key || r.Str("id") == kv.Value);
                Assert.IsTrue(idx >= 0, kv.Key);
                var src = bossTables[EneT].Single(r => (string)r["id"] == kv.Value);
                tables[EneT][idx] = new DataRow((Dictionary<string, object>)DeepClone(src));
            }
            foreach (var kv in patMap)
            {
                int idx = tables[PatT].FindIndex(r => r.Str("id") == kv.Key || r.Str("id") == kv.Value);
                Assert.IsTrue(idx >= 0, kv.Key);
                var src = bossTables[PatT].Single(r => (string)r["id"] == kv.Value);
                tables[PatT][idx] = new DataRow((Dictionary<string, object>)DeepClone(src));
            }
            var encounters = tables[SchemaTableNames.EncounterDef];
            for (int i = 0; i < encounters.Count; i++)
            {
                var d = encounters[i].Columns.ToDictionary(c => c, c => encounters[i].TryGetRaw(c, out object v) ? v : null, StringComparer.Ordinal);
                foreach (string field in new[] { "enemyIds", "queueEnemyIds" })
                    if (d.TryGetValue(field, out object raw) && raw is IReadOnlyList<object> list)
                        d[field] = list.Select(x => x is string s && bossMap.TryGetValue(s, out string to) ? to : x).ToList();
                encounters[i] = new DataRow(d);
            }
            foreach (var eff in bossTables[EffT])
                if (!tables[EffT].Any(r => r.Str("id") == (string)eff["id"]))
                    tables[EffT].Add(new DataRow((Dictionary<string, object>)DeepClone(eff)));
        }

        private static void RevertOfficialBossesToLegacy(Dictionary<string, List<DataRow>> tables)
        {
            var legacy = DataSchemaValidationTests.BuildValidFullCatalogRows();
            var bossMap = new Dictionary<string, string>(StringComparer.Ordinal);
            var patMap = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int f = 1; f <= 5; f++)
            {
                bossMap[$"RD16-B{f}"] = $"RD16-B{f:D2}";
                patMap[$"BP.BOSS.B{f}"] = $"BP.F{f}";
            }
            foreach (var kv in bossMap)
            {
                int idx = tables[EneT].FindIndex(r => r.Str("id") == kv.Key);
                if (idx >= 0) tables[EneT][idx] = legacy[EneT].Single(r => r.Str("id") == kv.Value);
            }
            foreach (var kv in patMap)
            {
                int idx = tables[PatT].FindIndex(r => r.Str("id") == kv.Key);
                if (idx >= 0) tables[PatT][idx] = legacy[PatT].Single(r => r.Str("id") == kv.Value);
            }
            var encounters = tables[SchemaTableNames.EncounterDef];
            for (int i = 0; i < encounters.Count; i++)
            {
                var d = encounters[i].Columns.ToDictionary(c => c, c => encounters[i].TryGetRaw(c, out object v) ? v : null, StringComparer.Ordinal);
                foreach (string field in new[] { "enemyIds", "queueEnemyIds" })
                    if (d.TryGetValue(field, out object raw) && raw is IReadOnlyList<object> list)
                        d[field] = list.Select(x => x is string s && bossMap.TryGetValue(s, out string to) ? to : x).ToList();
                encounters[i] = new DataRow(d);
            }
            tables[EffT].RemoveAll(r => BossEffectIds.Contains(r.Str("id")));
        }

        // ---------- 그룹 1~2 & 14: bosses.xlsx 12행 정확 일치 및 단독/전체 staging 수량 ----------

        [Test]
        public void G01_G02_BossesWorkbook_12Rows_MatchApprovedDataAnd50Steps()
        {
            var actual = Raw(BossesFile);
            var expected = BuildApprovedBossTables();
            CollectionAssert.AreEquivalent(new[] { EneT, PatT, EffT }, actual.Keys);
            Assert.AreEqual(5, actual[EneT].Count);
            Assert.AreEqual(5, actual[PatT].Count);
            Assert.AreEqual(2, actual[EffT].Count);

            foreach (var exp in expected[EneT])
            {
                var act = Row(actual, EneT, (string)exp["id"]);
                CollectionAssert.AreEquivalent(exp.Keys, act.Keys, (string)exp["id"]);
                foreach (var kv in exp)
                    Assert.AreEqual(kv.Value, act[kv.Key], $"{exp["id"]}.{kv.Key}");
            }
            foreach (var exp in expected[EffT])
            {
                var act = Row(actual, EffT, (string)exp["id"]);
                CollectionAssert.AreEquivalent(exp.Keys, act.Keys, (string)exp["id"]);
                foreach (var kv in exp)
                    Assert.AreEqual(kv.Value, act[kv.Key], $"{exp["id"]}.{kv.Key}");
            }
            int totalSteps = 0;
            foreach (var exp in expected[PatT])
            {
                string pid = (string)exp["id"];
                var act = Row(actual, PatT, pid);
                CollectionAssert.AreEquivalent(exp.Keys, act.Keys, pid);
                foreach (var kv in exp)
                {
                    if (kv.Key == "steps") continue;
                    Assert.AreEqual(kv.Value, act[kv.Key], $"{pid}.{kv.Key}");
                }
                var expSteps = (IReadOnlyList<object>)exp["steps"];
                var actSteps = act["steps"] as IReadOnlyList<object>;
                Assert.IsNotNull(actSteps, pid + ".steps must be parsed as list");
                Assert.AreEqual(10, actSteps.Count, pid);
                for (int i = 0; i < 10; i++)
                {
                    var es = (IReadOnlyDictionary<string, object>)expSteps[i];
                    var ac = actSteps[i] as IReadOnlyDictionary<string, object>;
                    Assert.IsNotNull(ac, $"{pid}.steps[{i}]");
                    CollectionAssert.AreEquivalent(es.Keys, ac.Keys, $"{pid}.steps[{i}]");
                    foreach (var skv in es)
                    {
                        object av = ac[skv.Key];
                        if (skv.Value is double d && av is long l) av = (double)l;
                        Assert.AreEqual(skv.Value, av, $"{pid}.steps[{i}].{skv.Key}");
                    }
                    totalSteps++;
                }
            }
            Assert.AreEqual(50, totalSteps);
        }

        [Test]
        public void G14_Staging_Alone_9Internal_8Pending_And_Full15Files_566Rows_883Resolved_0Pending()
        {
            var reg = Imp039bEleCardDataContractTests.OfficialRegistry();
            var alone = CatalogStagingValidator.Validate(new[] { ToDocument(BossesFile, Raw(BossesFile)) }, reg);
            Assert.IsTrue(alone.IsValid, Dump(alone.Errors));
            Assert.AreEqual(9, alone.ResolvedInternalReferenceCount, "bossId 5 + steps.effectId 3 + phase2EffectId 1");
            Assert.AreEqual(8, alone.PendingExternalReferences.Count, "spawnEnemyId 5 + CUR_001 2 + STATUS_POISON 1");
            CollectionAssert.AreEquivalent(
                new[] { "RD16-N13", "RD16-N21", "RD16-N31", "RD16-N42", "RD16-N51", "CUR_001", "CUR_001", "STATUS_POISON" },
                alone.PendingExternalReferences.Select(p => p.TargetId).ToArray());

            string[] files = Directory.GetFiles(StagingDir(), "*.xlsx").OrderBy(p => p, StringComparer.Ordinal).ToArray();
            Assert.AreEqual(17, files.Length, "17개 staging 파일 (IMP-041C: encounters.xlsx, IMP-043B: run-events.xlsx 추가)");
            var docs = files.Select(p => ToDocument(Path.GetFileName(p), Imp038ClassStartDeckDataContractTests.ReadWorkbook(p))).ToArray();
            var full = CatalogStagingValidator.Validate(docs, reg);
            Assert.IsTrue(full.IsValid, Dump(full.Errors));
            Assert.AreEqual(566 + 25 + 53, docs.Sum(d => d.Tables.Values.Sum(r => r.Count))); // IMP-041C: EncounterDef 25, IMP-043B: EventDef 8 + MapSlotTemplate 45
            Assert.AreEqual(25, docs.Sum(d => d.Tables.TryGetValue(EneT, out var r) ? r.Count : 0));
            Assert.AreEqual(5, docs.Sum(d => d.Tables.TryGetValue(PatT, out var r) ? r.Count : 0));
            Assert.AreEqual(195, docs.Sum(d => d.Tables.TryGetValue(EffT, out var r) ? r.Count : 0));
            Assert.AreEqual(0, full.PendingExternalReferences.Count);
            Assert.AreEqual(883 + 66 + 49 + 6, full.ResolvedInternalReferenceCount, "866 + 9 + 8 = 883, IMP-041C: + 인카운터 원소 66 = 949, IMP-043B: + run-events 참조 49 = 998, FIX-QA-05: + NodeBuff poolId 3·effectId 3 = 1004");
        }

        // ---------- 그룹 3~12 & PM-01/PM-02: 인메모리 계약 검증 (TDD Red→Green) ----------

        [Test]
        public void G03_G10_PM01_StrictTypesAndStepsOrderValidation()
        {
            var reg = Imp039bEleCardDataContractTests.OfficialRegistry();
            // PM-01: 정상 정수 1, 정수값 실수 1.0은 허용; 1.5, true, "1", null, [], {}는 거부
            var valid1 = BuildApprovedBossTables();
            StepAt(valid1, "BP.BOSS.B1", 0)["step"] = 1; // int 1
            StepAt(valid1, "BP.BOSS.B1", 4)["spawnCount"] = 1.0; // double 1.0
            var ok = CatalogStagingValidator.Validate(new[] { ToDocument(BossesFile, valid1) }, reg);
            Assert.IsTrue(ok.IsValid, Dump(ok.Errors));

            var typeCases = new (string name, object badValue)[]
            {
                ("non-int float 1.5", 1.5),
                ("bool true", true),
                ("string '1'", "1"),
                ("null", null),
                ("array [1]", new List<object> { 1.0 }),
                ("object {}", new Dictionary<string, object>()),
            };
            foreach (var (name, bad) in typeCases)
            {
                var t = BuildApprovedBossTables();
                StepAt(t, "BP.BOSS.B1", 4)["spawnCount"] = bad;
                var r = CatalogStagingValidator.Validate(new[] { ToDocument(BossesFile, t) }, reg);
                Assert.IsFalse(r.IsValid, name + " should fail");
                Assert.IsTrue(r.Errors.Any(e => e.Table == PatT && e.RecordId == "BP.BOSS.B1" && e.Field == "steps[4].spawnCount"),
                    name + ": " + Dump(r.Errors));
            }

            // discardIfPhasePassed must be strict bool
            foreach (object badBool in new object[] { 1.0, "true", null, new List<object>() })
            {
                var t = BuildApprovedBossTables();
                StepAt(t, "BP.BOSS.B5", 3)["discardIfPhasePassed"] = badBool;
                var r = CatalogStagingValidator.Validate(new[] { ToDocument(BossesFile, t) }, reg);
                Assert.IsFalse(r.IsValid);
                Assert.IsTrue(r.Errors.Any(e => e.Table == PatT && e.RecordId == "BP.BOSS.B5" && e.Field == "steps[3].discardIfPhasePassed"), Dump(r.Errors));
            }

            // steps 길이/중복/역순/누락/범위초과/비객체
            var stepCases = new (string name, Action<Dictionary<string, List<Dictionary<string, object>>>> edit, string field)[]
            {
                ("length 9", t => StepsOf(Row(t, PatT, "BP.BOSS.B1")).RemoveAt(9), "steps"),
                ("duplicate step 2", t => StepAt(t, "BP.BOSS.B1", 2)["step"] = 2.0, "steps[2].step"),
                ("reversed steps 1 and 2", t => { StepAt(t, "BP.BOSS.B1", 0)["step"] = 2.0; StepAt(t, "BP.BOSS.B1", 1)["step"] = 1.0; }, "steps[0].step"),
                ("step out of range 11", t => StepAt(t, "BP.BOSS.B1", 9)["step"] = 11.0, "steps[9].step"),
                ("non-object step element", t => StepsOf(Row(t, PatT, "BP.BOSS.B1"))[0] = "BasicAttack", "steps[0]"),
                ("unknown nested key", t => StepAt(t, "BP.BOSS.B1", 0)["extraKey"] = 1.0, "steps[0].extraKey"),
            };
            foreach (var (name, edit, field) in stepCases)
            {
                var t = BuildApprovedBossTables();
                edit(t);
                var r = CatalogStagingValidator.Validate(new[] { ToDocument(BossesFile, t) }, reg);
                Assert.IsFalse(r.IsValid, name);
                Assert.IsTrue(r.Errors.Any(e => e.Table == PatT && e.RecordId == "BP.BOSS.B1" && e.Field == field), name + ": " + Dump(r.Errors));
            }
        }

        [Test]
        public void G04_To_G12_All16ViolationCasesAndF89CrossCheck()
        {
            var cases = new (string name, Action<Dictionary<string, List<DataRow>>> edit, string table, string id, string field)[]
            {
                // #1: 비공식 보스가 EFF.BOSS 참조 (unregistered BP.BOSS.B9)
                ("V01 unofficial boss refs EFF.BOSS", t => t[PatT].Add(new DataRow(BossPattern("BP.BOSS.B9", "임의", "RD16-B1", 1, false,
                    BuildSteps(s => s == 1 ? StepPoison(1) : null)))), PatT, "BP.BOSS.B9", "id"),
                // #2: 타 테이블이 EFF.BOSS 참조
                ("V02 relic refs EFF.BOSS", t => { int i = t[SchemaTableNames.RelicDef].FindIndex(r => r.Str("id") == "RD17-N01");
                    var d = ToDict(t[SchemaTableNames.RelicDef][i]); d["effectId"] = "EFF.BOSS.B2_POISON"; t[SchemaTableNames.RelicDef][i] = new DataRow(d); },
                    SchemaTableNames.RelicDef, "RD17-N01", "effectId"),
                // #3: B2가 B5 효과 참조
                ("V03 B2 refs B5 effect", t => EditStep(t, "BP.BOSS.B2", 0, s => s["effectId"] = "EFF.BOSS.B5_AOE"), PatT, "BP.BOSS.B2", "steps[0].effectId"),
                // #4: 비승인 단계(B2 2단계)에 EFF.BOSS.B2_POISON 배치
                ("V04 unapproved step B2 step2", t => EditSteps(t, "BP.BOSS.B2", l => l[1] = StepPoison(2)), PatT, "BP.BOSS.B2", "steps[1].stepKind"),
                // #5: 보스 단계에서 EFF.ENE 참조
                ("V05 boss step refs EFF.ENE", t => EditStep(t, "BP.BOSS.B2", 0, s => s["effectId"] = "EFF.ENE.N21"), PatT, "BP.BOSS.B2", "steps[0].effectId"),
                // #6: 보스 단계에서 클래스/저주/유물 효과 참조
                ("V06 boss step refs EFF.CUR_001", t => EditStep(t, "BP.BOSS.B2", 0, s => s["effectId"] = "EFF.CUR_001"), PatT, "BP.BOSS.B2", "steps[0].effectId"),
                // #7: 타 층 일반 적 소환
                ("V07 B1 summons floor 2 N21", t => EditStep(t, "BP.BOSS.B1", 4, s => s["spawnEnemyId"] = "RD16-N21"), PatT, "BP.BOSS.B1", "steps[4].spawnEnemyId"),
                // #8: 정예/보스 소환
                ("V08 B1 summons elite L1", t => EditStep(t, "BP.BOSS.B1", 4, s => s["spawnEnemyId"] = "RD16-L1"), PatT, "BP.BOSS.B1", "steps[4].spawnEnemyId"),
                // #9: CUR_001 이외 저주 참조
                ("V09 B3 creates CUR_002", t => EditStep(t, "BP.BOSS.B3", 1, s => s["curseCardId"] = "CUR_002"), PatT, "BP.BOSS.B3", "steps[1].curseCardId"),
                // #10: 미승인 HandlerId 또는 effectId/handlerId 혼용
                ("V10a bad handlerId", t => EditStep(t, "BP.BOSS.B4", 2, s => s["handlerId"] = "Sacrifice"), PatT, "BP.BOSS.B4", "steps[2].handlerId"),
                ("V10b handlerId in effectId", t => EditStep(t, "BP.BOSS.B2", 0, s => s["effectId"] = "Execute"), PatT, "BP.BOSS.B2", "steps[0].effectId"),
                // #11: 필수 참조/필드 누락 (postStepsRepeat, recoveryRule, phaseHandlerId, statusId)
                ("V11a missing postStepsRepeat", t => EditRow(t, PatT, "BP.BOSS.B1", d => d.Remove("postStepsRepeat")), PatT, "BP.BOSS.B1", "postStepsRepeat"),
                ("V11b missing recoveryRule", t => EditRow(t, PatT, "BP.BOSS.B1", d => d.Remove("recoveryRule")), PatT, "BP.BOSS.B1", "recoveryRule"),
                ("V11c missing B5 phaseHandlerId", t => EditRow(t, PatT, "BP.BOSS.B5", d => d.Remove("phaseHandlerId")), PatT, "BP.BOSS.B5", "phaseHandlerId"),
                ("V11d B1 SinglePhase gets phaseTransitionCount", t => EditRow(t, PatT, "BP.BOSS.B1", d => d["phaseTransitionCount"] = 1.0), PatT, "BP.BOSS.B1", "phaseTransitionCount"),
                // #12: 참조 자료형 오류
                ("V12 non-string spawnEnemyId", t => EditStep(t, "BP.BOSS.B1", 4, s => s["spawnEnemyId"] = 13.0), PatT, "BP.BOSS.B1", "steps[4].spawnEnemyId"),
                // #13: 최상위 actionClass/effectId와 OfficialCycle 혼재
                ("V13 top-level effectId on OfficialCycle", t => EditRow(t, PatT, "BP.BOSS.B1", d => d["effectId"] = "EFF.DMG"), PatT, "BP.BOSS.B1", "effectId"),
                // #14: 중첩 EnemyOnlyFields / effectIds / 별칭 우회
                ("V14a nested summonEnemyId", t => EditStep(t, "BP.BOSS.B1", 4, s => s["summonEnemyId"] = "RD16-N13"), PatT, "BP.BOSS.B1", "steps[4].summonEnemyId"),
                ("V14b nested effectIds", t => EditStep(t, "BP.BOSS.B1", 0, s => s["effectIds"] = new List<object> { "EFF.BOSS.B2_POISON" }), PatT, "BP.BOSS.B1", "steps[0].effectIds"),
                ("V14c nested isAoe alias", t => EditStep(t, "BP.BOSS.B5", 3, s => s["isAoe"] = true), PatT, "BP.BOSS.B5", "steps[3].isAoe"),
                ("V14d boss EnemyDef gets taunt", t => EditRow(t, EneT, "RD16-B1", d => d["taunt"] = "Defensive"), EneT, "RD16-B1", "taunt"),
                // #15: 공식 효과 또는 패턴 제거
                ("V15a remove EFF.BOSS.B5_AOE", t => t[EffT].RemoveAll(r => r.Str("id") == "EFF.BOSS.B5_AOE"), EffT, "EFF.BOSS.B5_AOE", "id"),
                ("V15b remove BP.BOSS.B3", t => t[PatT].RemoveAll(r => r.Str("id") == "BP.BOSS.B3"), PatT, "BP.BOSS.B3", "id"),
                // #16: 다른 유효 ID로 교체 우회 (수량 유지)
                ("V16 revert all bosses to legacy RD16-B01~05/BP.F1~5", RevertOfficialBossesToLegacy, EneT, "RD16-B1", "id"),
                // 어휘 소유권: B5 전용 신규 어휘를 타 효과가 차용
                ("Vocab borrow BossPhaseAoEAction", t => EditRow(t, EffT, "EFF.CUR_001", d => d["triggerEvent"] = "BossPhaseAoEAction"), EffT, "EFF.CUR_001", "triggerEvent"),
                ("Vocab borrow LivingAlliesAndPlayerInSpawnOrder", t => EditRow(t, EffT, "EFF.CUR_001", d => d["targetScope"] = "LivingAlliesAndPlayerInSpawnOrder"), EffT, "EFF.CUR_001", "targetScope"),
                ("Vocab borrow EnemyAreaDamageNoCounter", t => EditRow(t, EffT, "EFF.CUR_001", d => d["sourceFilter"] = "EnemyAreaDamageNoCounter"), EffT, "EFF.CUR_001", "sourceFilter"),
                // B2_POISON 외 다른 효과의 OnOwnDirectAttack 차용은 계속 차단
                ("Vocab B5_AOE cannot borrow OnOwnDirectAttack", t => EditRow(t, EffT, "EFF.BOSS.B5_AOE", d => d["triggerEvent"] = "OnOwnDirectAttack"), EffT, "EFF.BOSS.B5_AOE", "triggerEvent"),
                // F89 / FIX-10A: 1층 보스 steps[]에 AllAoE 숨김 차단 + EncounterDef 층 불일치 차단
                ("F89 nested AllAoE on floor 1 boss", t => EditSteps(t, "BP.BOSS.B1", l => l[3] = StepPhaseAoE(4)), PatT, "BP.BOSS.B1", "steps[3].rangeType"),
                ("FIX-10A B5 placed on floor 2 in EncounterDef", t => {
                    int idx = t[SchemaTableNames.EncounterDef].FindIndex(r => r.Str("id") == "ENC.F5.B1");
                    var d = ToDict(t[SchemaTableNames.EncounterDef][idx]); d["floor"] = 2.0;
                    t[SchemaTableNames.EncounterDef][idx] = new DataRow(d);
                }, PatT, "BP.BOSS.B5", "rangeType"),
                // B3 저주 목적지/안전상한/수량 및 B4 처형 조건 변조
                ("B3 curseDestination DrawPile", t => EditStep(t, "BP.BOSS.B3", 1, s => s["curseDestination"] = "DrawPile"), PatT, "BP.BOSS.B3", "steps[1].curseDestination"),
                ("B3 curseBattleSafetyCap 2", t => EditStep(t, "BP.BOSS.B3", 1, s => s["curseBattleSafetyCap"] = 2.0), PatT, "BP.BOSS.B3", "steps[1].curseBattleSafetyCap"),
                ("B4 executeThresholdDen 3", t => EditStep(t, "BP.BOSS.B4", 2, s => s["executeThresholdDen"] = 3.0), PatT, "BP.BOSS.B4", "steps[2].executeThresholdDen"),
                ("B5 phaseTransitionHpThreshold 26", t => EditRow(t, PatT, "BP.BOSS.B5", d => d["phaseTransitionHpThreshold"] = 26.0), PatT, "BP.BOSS.B5", "phaseTransitionHpThreshold"),
                ("B5 phase2ReplacePolicy tampered", t => EditRow(t, PatT, "BP.BOSS.B5", d => d["phase2ReplacePolicy"] = "Immediate"), PatT, "BP.BOSS.B5", "phase2ReplacePolicy"),
            };

            var baseline = BuildFullWithApprovedBosses();
            var ok = ValidateFull(baseline);
            Assert.IsTrue(ok.IsValid, "Baseline official full catalog with bosses must pass:\n" + Dump(ok.Errors));

            foreach (var (name, edit, table, id, field) in cases)
            {
                var t = BuildFullWithApprovedBosses();
                edit(t);
                var res = ValidateFull(t);
                Assert.IsFalse(res.IsValid, name + " must fail");
                Assert.IsTrue(res.Errors.Any(e => e.Table == table && e.RecordId == id && e.Field == field),
                    $"{name}: expected {table}/{id}.{field}\n{Dump(res.Errors)}");
            }
        }

        [Test]
        public void G13_PM04_OfficialLegacyStructuralOnlyBoundaries()
        {
            // Official 문맥: 공식 보스·패턴·효과 누락(합성 보스 대체 포함) 거부, Legacy로 자동 강등 금지
            var reverted = BuildFullWithApprovedBosses();
            RevertOfficialBossesToLegacy(reverted);
            Assert.AreEqual(25, reverted[EneT].Count);
            Assert.AreEqual(5, reverted[PatT].Count);
            foreach (var opt in new[] { (SchemaValidationOptions)null, SchemaValidationOptions.StrictFullCatalog })
            {
                var r = ValidateFull(reverted, opt);
                Assert.IsFalse(r.IsValid, "Official 문맥에서 보스 도메인 제거/교체 거부");
                foreach (string id in BossIds)
                    Assert.IsTrue(Has(r.Errors, EneT, id, "id", OfficialBoss), id + ": " + Dump(r.Errors));
                foreach (string id in PatternIds)
                    Assert.IsTrue(Has(r.Errors, PatT, id, "id", OfficialPattern), id + ": " + Dump(r.Errors));
                foreach (string id in BossEffectIds)
                    Assert.IsTrue(Has(r.Errors, EffT, id, "id", OfficialEffect), id + ": " + Dump(r.Errors));
            }
            // StructuralOnly: 공식 보스 전체 존재를 요구하지 않음
            var structural = ValidateFull(reverted, SchemaValidationOptions.StructuralOnly);
            Assert.IsFalse(Has(structural.Errors, EneT, "RD16-B1", "id", "공식 전체 카탈로그"), Dump(structural.Errors));
            // LegacyFullCatalog: 레거시 합성 fixture 통과 보존
            var legacy = ValidateFull(DataSchemaValidationTests.BuildValidFullCatalogRows(), SchemaValidationOptions.LegacyFullCatalog);
            Assert.IsTrue(legacy.IsValid, Dump(legacy.Errors));
        }

        [Test]
        public void PM02_LoadedOwnerDomainMissingTargetIsInvalidReference_NotPendingExternal()
        {
            var reg = Imp039bEleCardDataContractTests.OfficialRegistry();
            var bosses = BuildApprovedBossTables();
            var enemies = Imp038ClassStartDeckDataContractTests.ReadWorkbook(Path.Combine(StagingDir(), "enemies.xlsx"));
            enemies[EneT].RemoveAll(r => (string)r["id"] == "RD16-N13");
            var res = CatalogStagingValidator.Validate(
                new[] { ToDocument(BossesFile, bosses), ToDocument("enemies.xlsx", enemies) }, reg);
            Assert.IsFalse(res.IsValid);
            Assert.IsTrue(res.Errors.Any(e => e.Table == PatT && e.RecordId == "BP.BOSS.B1"
                && e.Field == "steps[4].spawnEnemyId" && e.ErrorKind == SchemaErrorKind.MissingReference), Dump(res.Errors));
            Assert.IsFalse(res.PendingExternalReferences.Any(p => p.TargetId == "RD16-N13"));

            // 미등록 ID 역시 MissingReference (PendingExternal 아님)
            var unreg = BuildApprovedBossTables();
            StepAt(unreg, "BP.BOSS.B1", 4)["spawnEnemyId"] = "RD16-N99";
            var r2 = CatalogStagingValidator.Validate(new[] { ToDocument(BossesFile, unreg) }, reg);
            Assert.IsFalse(r2.IsValid);
            Assert.IsTrue(r2.Errors.Any(e => e.Table == PatT && e.RecordId == "BP.BOSS.B1"
                && e.Field == "steps[4].spawnEnemyId" && e.ErrorKind == SchemaErrorKind.MissingReference), Dump(r2.Errors));
            Assert.IsFalse(r2.PendingExternalReferences.Any(p => p.TargetId == "RD16-N99"));
        }

        [Test]
        public void G15_PM03_OfficialCatalogLoader_PreservesNestedStepsEffectsAndHandlers()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "dl_imp041b_loader_" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(tempDir);
                var tables = BuildFullWithApprovedBosses();
                OfficialCatalogLoaderTests.WriteOfficialCatalogFixture(tempDir, tables);
                var result = OfficialCatalogLoader.LoadDirectory(tempDir);
                Assert.IsTrue(result.IsValid, string.Join("\n", result.Errors.Select(e => e.ToString())));

                var cat = result.Catalog;
                var bossLinks = cat.EffectLinks.Where(l => l.OwnerTable == PatT).ToList();
                // EffectDef links: B2 steps[0], steps[2] (2) + B5 steps[3], phase2EffectId (2) = 4 (PM-03 참조 위치 보존)
                var effLinks = bossLinks.Where(l => l.Kind == EffectLinkKind.EffectDef).ToList();
                Assert.AreEqual(4, effLinks.Count, string.Join(", ", effLinks.Select(l => $"{l.OwnerId}.{l.SourceField}->{l.TargetId}")));
                Assert.IsTrue(effLinks.Any(l => l.OwnerId == "BP.BOSS.B2" && l.SourceField == "steps[0].effectId" && l.TargetId == "EFF.BOSS.B2_POISON"));
                Assert.IsTrue(effLinks.Any(l => l.OwnerId == "BP.BOSS.B2" && l.SourceField == "steps[2].effectId" && l.TargetId == "EFF.BOSS.B2_POISON"));
                Assert.IsTrue(effLinks.Any(l => l.OwnerId == "BP.BOSS.B5" && l.SourceField == "steps[3].effectId" && l.TargetId == "EFF.BOSS.B5_AOE"));
                Assert.IsTrue(effLinks.Any(l => l.OwnerId == "BP.BOSS.B5" && l.SourceField == "phase2EffectId" && l.TargetId == "EFF.BOSS.B5_AOE"));
                Assert.AreEqual(2, effLinks.Select(l => l.TargetId).Distinct(StringComparer.Ordinal).Count());

                // Handler links: B3 steps[1], steps[3] (CreateBattleCurse x2) + B4 steps[2], steps[5], steps[8] (Execute x3) + B5 phaseHandlerId (BossPhase x1) = 6
                var hLinks = bossLinks.Where(l => l.Kind == EffectLinkKind.Handler).ToList();
                Assert.AreEqual(6, hLinks.Count, string.Join(", ", hLinks.Select(l => $"{l.OwnerId}.{l.SourceField}->{l.TargetId}")));
                Assert.IsTrue(hLinks.Any(l => l.OwnerId == "BP.BOSS.B3" && l.SourceField == "steps[1].handlerId" && l.TargetId == "CreateBattleCurse"));
                Assert.IsTrue(hLinks.Any(l => l.OwnerId == "BP.BOSS.B3" && l.SourceField == "steps[3].handlerId" && l.TargetId == "CreateBattleCurse"));
                Assert.IsTrue(hLinks.Any(l => l.OwnerId == "BP.BOSS.B4" && l.SourceField == "steps[2].handlerId" && l.TargetId == "Execute"));
                Assert.IsTrue(hLinks.Any(l => l.OwnerId == "BP.BOSS.B4" && l.SourceField == "steps[5].handlerId" && l.TargetId == "Execute"));
                Assert.IsTrue(hLinks.Any(l => l.OwnerId == "BP.BOSS.B4" && l.SourceField == "steps[8].handlerId" && l.TargetId == "Execute"));
                Assert.IsTrue(hLinks.Any(l => l.OwnerId == "BP.BOSS.B5" && l.SourceField == "phaseHandlerId" && l.TargetId == "BossPhase"));
                CollectionAssert.AreEquivalent(new[] { "CreateBattleCurse", "Execute", "BossPhase" },
                    hLinks.Select(l => l.TargetId).Distinct(StringComparer.Ordinal).ToArray());
                Assert.IsTrue(cat.HandlerIds.Contains("CreateBattleCurse"));
                Assert.IsTrue(cat.HandlerIds.Contains("Execute"));
                Assert.IsTrue(cat.HandlerIds.Contains("BossPhase"));

                // steps 배열 손실 없이 보존 확인
                var b5 = cat.Schema.RowsOf(PatT).Single(r => r.Str("id") == "BP.BOSS.B5");
                Assert.IsTrue(b5.TryGetRaw("steps", out object rawSteps));
                var steps = rawSteps as IReadOnlyList<object>;
                Assert.IsNotNull(steps);
                Assert.AreEqual(10, steps.Count);
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }

        // ---------- 편집 헬퍼 ----------

        private static Dictionary<string, object> ToDict(DataRow row) =>
            row.Columns.ToDictionary(c => c, c => row.TryGetRaw(c, out object v) ? DeepClone(v) : null, StringComparer.Ordinal);

        private static void EditRow(Dictionary<string, List<DataRow>> tables, string table, string id, Action<Dictionary<string, object>> edit)
        {
            int idx = tables[table].FindIndex(r => r.Str("id") == id);
            Assert.IsTrue(idx >= 0, $"{table}/{id} not found");
            var d = ToDict(tables[table][idx]);
            edit(d);
            tables[table][idx] = new DataRow(d);
        }

        private static void EditSteps(Dictionary<string, List<DataRow>> tables, string patternId, Action<List<object>> edit) =>
            EditRow(tables, PatT, patternId, d => edit((List<object>)d["steps"]));

        private static void EditStep(Dictionary<string, List<DataRow>> tables, string patternId, int index, Action<Dictionary<string, object>> edit) =>
            EditSteps(tables, patternId, list => edit((Dictionary<string, object>)list[index]));
    }
}
