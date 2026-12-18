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
    /// IMP-041A (#201) 일반·정예 적 staging 계약과 RD-18 §6.12 (D-1 데이터 표현, D-2 도발, D-3 L4 성공 조건, D-4 책임 경계, FIX-01~08).
    /// 기대값은 RD-16 §5·§6·§11(사용자 승인 수치), RD-18 부록 §3, IMP-041A CONTRACT-FIX-01 승인 스키마에서 가져온다.
    /// 거부 사례 표는 tools/test_check_catalog_staging_enemies.py와 같다 (C# staging·전체 카탈로그·Python 3경로 일치).
    /// 정적 데이터·스키마·연결 계약만 검증한다. 실행은 ENEMY-RT-01~03 (OWNER-UNRESOLVED, IMP-044 이전 필수 해결) 책임이다.
    /// </summary>
    [Category("IMP_041A")]
    public class Imp041aEnemyDataContractTests
    {
        private const string EnemiesFile = "enemies.xlsx";
        private const string EneT = SchemaTableNames.EnemyDef;
        private const string EffT = SchemaTableNames.EffectDef;
        private const string Official = "공식 일반·정예 적";
        private const string OffEff = "공식 적 효과";
        private const string Unapproved = "승인되지 않은 필드";

        private static Dictionary<string, object> Enemy(string id, string name, string kind, int floor, int hp, int atk, int def, int attackCount = 1,
            params (string key, object value)[] extra)
        {
            var row = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["id"] = id, ["displayName"] = name, ["kind"] = kind, ["floor"] = (double)floor, ["hp"] = (double)hp, ["atk"] = (double)atk,
                ["def"] = (double)def, ["actionClass"] = "DirectAttack", ["attackCount"] = (double)attackCount,
            };
            foreach (var (key, value) in extra) row[key] = value is int i ? (double)i : value;
            return row;
        }

        private static readonly (string, object)[] Summon = { ("summonCount", 1), ("summonCombatLimit", 1) };
        private static (string, object)[] With(params (string, object)[] a) => a;
        private static (string, object)[] Elite(string summon, params (string, object)[] a) =>
            new[] { ("summonEnemyId", (object)summon) }.Concat(Summon).Concat(a).ToArray();

        internal static readonly Dictionary<string, object>[] OfficialEnemies =
        {
            Enemy("RD16-N11", "해골 병사", "Normal", 1, 8, 2, 0),
            Enemy("RD16-N12", "시체 벌레", "Normal", 1, 10, 3, 0, 1, With(("combatSpawnLimit", 1))),
            Enemy("RD16-N13", "뼈 방패", "Normal", 1, 8, 2, 1, 1, With(("taunt", "Defensive"))),
            Enemy("RD16-N21", "독이끼", "Normal", 2, 10, 2, 0, 1, With(("effectId", "EFF.ENE.N21"))),
            Enemy("RD16-N22", "이끼 덩굴", "Normal", 2, 12, 3, 1),
            Enemy("RD16-N23", "가시 늑대", "Normal", 2, 14, 4, 0, 1, With(("combatSpawnLimit", 1))),
            Enemy("RD16-N31", "성소 망령", "Normal", 3, 14, 3, 0, 1, With(("effectId", "EFF.ENE.N31"))),
            Enemy("RD16-N32", "속박 수도사", "Normal", 3, 16, 3, 1, 1, With(("effectId", "EFF.ENE.N32"))),
            Enemy("RD16-N33", "저주 종", "Normal", 3, 12, 4, 0, 1, With(("fieldConcurrentLimit", 1))),
            Enemy("RD16-N41", "타락 기사", "Normal", 4, 16, 4, 1),
            Enemy("RD16-N42", "사슬 사제", "Normal", 4, 14, 3, 0, 1, With(("effectId", "EFF.ENE.N42"))),
            Enemy("RD16-N43", "성전 파수", "Normal", 4, 18, 5, 0, 1, With(("combatSpawnLimit", 1))),
            Enemy("RD16-N51", "심연 감시", "Normal", 5, 18, 4, 1),
            Enemy("RD16-N52", "공허 발톱", "Normal", 5, 16, 5, 0, 1, With(("combatSpawnLimit", 1))),
            Enemy("RD16-N53", "절망 신도", "Normal", 5, 22, 4, 1),
            Enemy("RD16-L1", "납골 문지기", "Elite", 1, 16, 3, 1, 1, Elite("RD16-N11", ("taunt", "Defensive"))),
            Enemy("RD16-L2", "독림 추적자", "Elite", 2, 18, 3, 0, 2, Elite("RD16-N21", ("effectId", "EFF.ENE.L2"))),
            Enemy("RD16-L3", "성소 심부름꾼", "Elite", 3, 20, 4, 1, 1, Elite("RD16-N33",
                ("curseEffectId", "CreateBattleCurse"), ("curseCardId", "CUR_001"), ("curseCount", 1), ("curseActionStep", 2))),
            Enemy("RD16-L4", "타락 집행관", "Elite", 4, 24, 4, 1, 1, Elite("RD16-N42", ("effectId", "EFF.ENE.L4"))),
            Enemy("RD16-L5", "심연 사냥꾼", "Elite", 5, 26, 3, 1, 2, Elite("RD16-N51")),
        };

        private static Dictionary<string, object> Rider(string name, string status, params (string key, object value)[] extra)
        {
            var row = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["displayName"] = name, ["kind"] = "ApplyStatus", ["statusId"] = status, ["amount"] = 1.0,
                ["triggerEvent"] = "OnOwnDirectAttack", ["targetScope"] = "AttackTargetMonster",
            };
            foreach (var (key, value) in extra) row[key] = value is int i ? (double)i : value;
            return row;
        }

        internal static readonly Dictionary<string, Dictionary<string, object>> OfficialEffects = new Dictionary<string, Dictionary<string, object>>(StringComparer.Ordinal)
        {
            ["EFF.ENE.N21"] = Rider("독이끼 · 직접 공격 대상 아군 몬스터 Poison 1", "STATUS_POISON"),
            ["EFF.ENE.N31"] = Rider("성소 망령 · 직접 공격 대상 아군 몬스터 Weak 1", "STATUS_WEAK"),
            ["EFF.ENE.N32"] = Rider("속박 수도사 · 직접 공격 대상 아군 몬스터 Bind 1", "STATUS_BIND"),
            ["EFF.ENE.N42"] = Rider("사슬 사제 · 직접 공격 대상 아군 몬스터 Weak 1", "STATUS_WEAK"),
            ["EFF.ENE.L2"] = Rider("독림 추적자 · 행동의 첫 공격 대상 아군 몬스터 Poison 1", "STATUS_POISON", ("sourceFilter", "FirstAttackOfAction")),
            // D-3 (A안): 그 직접 공격의 실제 대상(몬스터·플레이어), 생존·실제 지속 증가 성공만 전투당 1회, 성공 시 성전 압박
            ["EFF.ENE.L4"] = Rider("타락 집행관 · 직접 공격 대상 Vulnerable 1 · 성전 압박", "STATUS_VULNERABLE",
                ("targetScope", "DirectAttackTarget"), ("sourceFilter", "SurvivingTargetOnly"), ("successRule", "ActualVulnerableDurationIncrease"),
                ("limitScope", "Combat"), ("limitCount", 1), ("floorEffectId", "FD.CRUSADE_PRESSURE")),
        };

        private static readonly string[] EnemyIds = OfficialEnemies.Select(e => (string)e["id"]).OrderBy(x => x, StringComparer.Ordinal).ToArray();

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

        private static Dictionary<string, object> Row(Dictionary<string, List<Dictionary<string, object>>> t, string table, string id) =>
            t[table].First(r => (string)r["id"] == id);

        private static string Dump(IEnumerable<DataValidationError> errors) => string.Join(" | ", errors.Select(e => e.ToString()));

        private static bool Has(IEnumerable<DataValidationError> errors, string table, string id, string field, string fragment) =>
            errors.Any(e => e.Table == table && e.RecordId == id && (field == null || e.Field == field) && e.Reason.Contains(fragment));

        private static object Num(object v) => v is double d ? d : v is int i ? (double)i : v is long l ? (double)l : v;

        // ---------- F01. 공식 데이터 ----------

        [Test]
        public void F01_Workbook_MatchesApproved20Enemies_6Effects_AndAppendix()
        {
            var wb = Raw(EnemiesFile);
            CollectionAssert.AreEquivalent(new[] { EneT, EffT }, wb.Keys);
            CollectionAssert.AreEquivalent(EnemyIds, wb[EneT].Select(r => (string)r["id"]));
            CollectionAssert.AreEquivalent(OfficialEffects.Keys, wb[EffT].Select(r => (string)r["id"]));
            var appendix = File.ReadAllLines(Path.Combine(RepoRoot(), "docs", "redesign", "RD-18_부록_콘텐츠_ID_등록표.md"))
                .Where(l => l.StartsWith("| `RD16-N", StringComparison.Ordinal) || l.StartsWith("| `RD16-L", StringComparison.Ordinal))
                .Select(l => l.Trim().Trim('|').Split('|').Select(c => c.Trim()).ToArray())
                .ToDictionary(c => c[0].Trim('`'), StringComparer.Ordinal);
            CollectionAssert.AreEquivalent(EnemyIds, appendix.Keys);
            foreach (var expected in OfficialEnemies)
            {
                string id = (string)expected["id"];
                var row = Row(wb, EneT, id);
                CollectionAssert.AreEquivalent(expected.Keys, row.Keys, id);
                foreach (var f in expected) Assert.AreEqual(f.Value, Num(row[f.Key]), id + "." + f.Key);
                var a = appendix[id];
                Assert.AreEqual(((string)expected["displayName"], (double)expected["floor"], (string)expected["kind"] == "Normal" ? "일반" : "정예",
                        (double)expected["hp"], (double)expected["atk"], (double)expected["def"]),
                    (a[1], double.Parse(a[2], CultureInfo.InvariantCulture), a[3], double.Parse(a[4], CultureInfo.InvariantCulture),
                        double.Parse(a[5], CultureInfo.InvariantCulture), double.Parse(a[6], CultureInfo.InvariantCulture)), id);
            }
            foreach (var kv in OfficialEffects)
            {
                var row = Row(wb, EffT, kv.Key);
                CollectionAssert.AreEquivalent(kv.Value.Keys.Concat(new[] { "id" }), row.Keys, kv.Key);
                foreach (var f in kv.Value) Assert.AreEqual(f.Value, Num(row[f.Key]), kv.Key + "." + f.Key);
            }
        }

        // ---------- F16·수량 ----------

        [Test]
        public void F16_Staging_Alone_Pending8_Resolved11_And_Full14Files_554Rows_Pending0_Resolved866()
        {
            var alone = CatalogStagingValidator.Validate(new[] { ToDocument(EnemiesFile, Raw(EnemiesFile)) }, Imp039bEleCardDataContractTests.OfficialRegistry());
            Assert.IsTrue(alone.IsValid, Dump(alone.Errors));
            // statusId 6 + curseCardId 1 + floorEffectId 1 (curseEffectId HandlerId는 세지 않는다)
            CollectionAssert.AreEquivalent(new[]
            {
                "STATUS_POISON", "STATUS_WEAK", "STATUS_BIND", "STATUS_WEAK", "STATUS_POISON", "STATUS_VULNERABLE", "CUR_001", "FD.CRUSADE_PRESSURE",
            }, alone.PendingExternalReferences.Select(p => p.TargetId));
            // effectId 6 + summonEnemyId 5
            Assert.AreEqual(11, alone.ResolvedInternalReferenceCount);

            var all = AllSheets();
            Assert.AreEqual(17, all.Count); // IMP-041A: enemies.xlsx, IMP-041B: bosses.xlsx, IMP-041C: encounters.xlsx, IMP-043B: run-events.xlsx 추가
            Assert.AreEqual(528 + 26 + 12 + 25 + 53, all.Values.Sum(wb => wb.Values.Sum(rows => rows.Count))); // IMP-043B: EventDef 8 + MapSlotTemplate 45
            int Count(string table) => all.Values.Sum(wb => wb.TryGetValue(table, out var rows) ? rows.Count : 0);
            Assert.AreEqual((25, 195, 182, 100, 16),
                (Count(EneT), Count(EffT), Count(SchemaTableNames.CardDef), Count(SchemaTableNames.AllyMonsterDef), Count(SchemaTableNames.PoolDef)));
            var full = ValidateDocs(all);
            Assert.IsTrue(full.IsValid, Dump(full.Errors));
            Assert.AreEqual(0, full.PendingExternalReferences.Count);
            Assert.AreEqual(847 + 11 + 8 + 9 + 8 + 66 + 49 + 6, full.ResolvedInternalReferenceCount); // IMP-041C: 인카운터 원소 66, IMP-043B: run-events 참조 49, FIX-QA-05 (#379): NodeBuff poolId 3·effectId 3 +6
        }

        [Test]
        public void F16_Staging_WithoutEnemyDomain_IsUnchanged()
        {
            var all = AllSheets();
            all.Remove(EnemiesFile);
            all.Remove("bosses.xlsx"); // IMP-041B: bosses.xlsx는 enemies.xlsx 일반 적 5종을 소환 참조
            all.Remove("encounters.xlsx"); // IMP-041C: encounters.xlsx는 enemies.xlsx·bosses.xlsx 적을 배치 참조 (기존 조합 유지)
            all.Remove("run-events.xlsx"); // IMP-043B: run-events.xlsx는 encounters.xlsx 편성을 칸·영혼 감옥에서 참조 (기존 조합 유지)
            var res = ValidateDocs(all);
            Assert.IsTrue(res.IsValid, Dump(res.Errors));
            Assert.AreEqual(0, res.PendingExternalReferences.Count);
            Assert.AreEqual(847 + 6, res.ResolvedInternalReferenceCount); // FIX-QA-05 (#379): statuses-buffs.xlsx NodeBuff poolId 3·effectId 3 +6
        }

        // ---------- F02~F14·F17 거부 사례 (Python REJECTIONS와 같은 표) ----------

        private sealed class Case
        {
            public string Name, Table, Id, Field, Fragment;
            public Action<Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>> Edit;
        }

        private static Case C(string name, Action<Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>> edit,
            string table, string id, string field, string fragment) =>
            new Case { Name = name, Edit = edit, Table = table, Id = id, Field = field, Fragment = fragment };

        private static Action<Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>> Set(string file, string table, string id, params (string key, object value)[] changes) =>
            all =>
            {
                var r = Row(all[file], table, id);
                foreach (var (key, value) in changes)
                    if (value == null) r.Remove(key); else r[key] = value is int i ? (double)i : value;
            };

        private static Action<Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>> Ene(string id, params (string, object)[] c) => Set(EnemiesFile, EneT, id, c);
        private static Action<Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>> Eff(string id, params (string, object)[] c) => Set(EnemiesFile, EffT, id, c);

        private static Action<Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>> Both(
            params Action<Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>>[] edits) =>
            all => { foreach (var e in edits) e(all); };

        private static Action<Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>> Remove(string file, string table, params string[] ids) =>
            all => all[file][table].RemoveAll(r => ids.Contains((string)r["id"]));

        private static Action<Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>> Add(string file, string table, Dictionary<string, object> row) =>
            all => all[file][table].Add(new Dictionary<string, object>(row, StringComparer.Ordinal));

        private static Dictionary<string, object> EffectRow(string id, Dictionary<string, object> spec, params (string key, object value)[] changes)
        {
            var row = new Dictionary<string, object>(spec, StringComparer.Ordinal) { ["id"] = id };
            foreach (var (key, value) in changes) row[key] = value;
            return row;
        }

        private static Action<Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>> ReplaceEffect(string id, Dictionary<string, object> row) =>
            all => { var e = all[EnemiesFile][EffT]; e[e.FindIndex(r => (string)r["id"] == id)] = row; };

        private static Action<Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>> Rename(string id, string to) =>
            all => Row(all[EnemiesFile], EneT, id)["id"] = to;

        private static IEnumerable<Case> Rejections()
        {
            // F02
            yield return C("N11 hp 9", Ene("RD16-N11", ("hp", 9)), EneT, "RD16-N11", "hp", Official);
            yield return C("N12 displayName", Ene("RD16-N12", ("displayName", "시체 구더기")), EneT, "RD16-N12", "displayName", Official);
            yield return C("N13 kind Elite", Ene("RD16-N13", ("kind", "Elite")), EneT, "RD16-N13", "kind", Official);
            yield return C("L1 floor 2", Ene("RD16-L1", ("floor", 2)), EneT, "RD16-L1", "floor", Official);
            yield return C("L5 def 0", Ene("RD16-L5", ("def", 0)), EneT, "RD16-L5", "def", Official);
            yield return C("N53 atk 5", Ene("RD16-N53", ("atk", 5)), EneT, "RD16-N53", "atk", Official);
            yield return C("N21 actionClass SingleSpecial", Ene("RD16-N21", ("actionClass", "SingleSpecial")), EneT, "RD16-N21", "actionClass", "DirectAttack");
            yield return C("N22 floor missing", Ene("RD16-N22", ("floor", null)), EneT, "RD16-N22", "floor", Official);
            yield return C("N12 ID tampered to RD16-N14", Rename("RD16-N12", "RD16-N14"), EneT, "RD16-N14", "id", "20종에 등록되지 않은");
            yield return C("N11 ID tampered leaves L1 summon unresolved", Rename("RD16-N11", "RD16-N19"), EneT, "RD16-L1", "summonEnemyId", "'RD16-N11'");
            yield return C("unregistered RD16-L6", Add(EnemiesFile, EneT, Enemy("RD16-L6", "임의", "Elite", 5, 20, 3, 1)), EneT, "RD16-L6", "id", "20종에 등록되지 않은");
            // F03
            yield return C("L2 attackCount 1", Ene("RD16-L2", ("attackCount", 1)), EneT, "RD16-L2", "attackCount", Official);
            yield return C("N11 attackCount 2", Ene("RD16-N11", ("attackCount", 2)), EneT, "RD16-N11", "attackCount", Official);
            yield return C("L5 attackCount missing", Ene("RD16-L5", ("attackCount", null)), EneT, "RD16-L5", "attackCount", Official);
            // F04
            yield return C("L1 summons N12", Ene("RD16-L1", ("summonEnemyId", "RD16-N12")), EneT, "RD16-L1", "summonEnemyId", "RD16-N11");
            yield return C("L5 summons elite L1", Ene("RD16-L5", ("summonEnemyId", "RD16-L1")), EneT, "RD16-L5", "summonEnemyId", "RD16-N51");
            yield return C("L3 summonCount 2", Ene("RD16-L3", ("summonCount", 2)), EneT, "RD16-L3", "summonCount", Official);
            yield return C("L4 summonCombatLimit 2", Ene("RD16-L4", ("summonCombatLimit", 2)), EneT, "RD16-L4", "summonCombatLimit", Official);
            // F05
            yield return C("L2 summonEnemyId removed", Ene("RD16-L2", ("summonEnemyId", null)), EneT, "RD16-L2", "summonEnemyId", Official);
            yield return C("L1 summonCount removed", Ene("RD16-L1", ("summonCount", null)), EneT, "RD16-L1", "summonCount", Official);
            yield return C("N11 gets summon fields", Ene("RD16-N11", ("summonEnemyId", "RD16-N12"), ("summonCount", 1), ("summonCombatLimit", 1)),
                EneT, "RD16-N11", "summonEnemyId", Unapproved);
            // F06
            yield return C("L2 sourceFilter removed", Eff("EFF.ENE.L2", ("sourceFilter", null)), EffT, "EFF.ENE.L2", "sourceFilter", "FirstAttackOfAction");
            yield return C("N21 gets FirstAttackOfAction", Eff("EFF.ENE.N21", ("sourceFilter", "FirstAttackOfAction")), EffT, "EFF.ENE.N21", "sourceFilter", Unapproved);
            // F07
            yield return C("L3 curse handler CrusadePressure", Ene("RD16-L3", ("curseEffectId", "CrusadePressure")), EneT, "RD16-L3", "curseEffectId", "CreateBattleCurse");
            yield return C("L3 curse handler is an effect ID", Ene("RD16-L3", ("curseEffectId", "EFF.ENE.N21")), EneT, "RD16-L3", "curseEffectId", "CreateBattleCurse");
            yield return C("L3 curseCardId CUR_002", Ene("RD16-L3", ("curseCardId", "CUR_002")), EneT, "RD16-L3", "curseCardId", "CUR_001");
            yield return C("L3 curseCount 2", Ene("RD16-L3", ("curseCount", 2)), EneT, "RD16-L3", "curseCount", Official);
            yield return C("L3 curseActionStep 3", Ene("RD16-L3", ("curseActionStep", 3)), EneT, "RD16-L3", "curseActionStep", Official);
            yield return C("L3 curseCardId removed", Ene("RD16-L3", ("curseCardId", null)), EneT, "RD16-L3", "curseCardId", Official);
            yield return C("L2 gets curse fields", Ene("RD16-L2", ("curseEffectId", "CreateBattleCurse"), ("curseCardId", "CUR_001"), ("curseCount", 1), ("curseActionStep", 2)),
                EneT, "RD16-L2", "curseEffectId", Unapproved);
            // F08
            yield return C("L4 targetScope monster only", Eff("EFF.ENE.L4", ("targetScope", "AttackTargetMonster")), EffT, "EFF.ENE.L4", "targetScope", "DirectAttackTarget");
            yield return C("L4 successRule other", Eff("EFF.ENE.L4", ("successRule", "ActualGainAtLeastOne")), EffT, "EFF.ENE.L4", "successRule", "ActualVulnerableDurationIncrease");
            yield return C("L4 sourceFilter removed", Eff("EFF.ENE.L4", ("sourceFilter", null)), EffT, "EFF.ENE.L4", "sourceFilter", "SurvivingTargetOnly");
            yield return C("L4 limitCount 2", Eff("EFF.ENE.L4", ("limitCount", 2)), EffT, "EFF.ENE.L4", "limitCount", OffEff);
            yield return C("L4 limitScope Round", Eff("EFF.ENE.L4", ("limitScope", "Round")), EffT, "EFF.ENE.L4", "limitScope", "Combat");
            yield return C("L4 floorEffectId removed", Eff("EFF.ENE.L4", ("floorEffectId", null)), EffT, "EFF.ENE.L4", "floorEffectId", "FD.CRUSADE_PRESSURE");
            yield return C("L4 statusId Weak", Eff("EFF.ENE.L4", ("statusId", "STATUS_WEAK")), EffT, "EFF.ENE.L4", "statusId", "STATUS_VULNERABLE");
            // F09
            yield return C("N13 taunt removed", Ene("RD16-N13", ("taunt", null)), EneT, "RD16-N13", "taunt", "Defensive");
            yield return C("L1 taunt Offensive", Ene("RD16-L1", ("taunt", "Offensive")), EneT, "RD16-L1", "taunt", "Defensive");
            yield return C("N11 taunt added", Ene("RD16-N11", ("taunt", "Defensive")), EneT, "RD16-N11", "taunt", "도발이 없습니다");
            yield return C("L2 taunt added", Ene("RD16-L2", ("taunt", "Defensive")), EneT, "RD16-L2", "taunt", "도발이 없습니다");
            // F10
            yield return C("N12 combatSpawnLimit removed", Ene("RD16-N12", ("combatSpawnLimit", null)), EneT, "RD16-N12", "combatSpawnLimit", Official);
            yield return C("N33 fieldConcurrentLimit 2", Ene("RD16-N33", ("fieldConcurrentLimit", 2)), EneT, "RD16-N33", "fieldConcurrentLimit", Official);
            yield return C("N33 combat limit instead of field limit", Ene("RD16-N33", ("fieldConcurrentLimit", null), ("combatSpawnLimit", 1)),
                EneT, "RD16-N33", "combatSpawnLimit", Unapproved);
            yield return C("N11 combatSpawnLimit added", Ene("RD16-N11", ("combatSpawnLimit", 1)), EneT, "RD16-N11", "combatSpawnLimit", Unapproved);
            // F11
            yield return C("N21 effectId removed", Ene("RD16-N21", ("effectId", null)), EneT, "RD16-N21", "effectId", "EFF.ENE.N21");
            yield return C("N21 effectId not a string", Ene("RD16-N21", ("effectId", 5.0)), EneT, "RD16-N21", "effectId", "문자열이어야");
            yield return C("all 6 effects removed", Remove(EnemiesFile, EffT, OfficialEffects.Keys.ToArray()), EneT, "RD16-N21", "effectId", "'EFF.ENE.N21'");
            yield return C("N11 gets an effect", Ene("RD16-N11", ("effectId", "EFF.ENE.N21")), EneT, "RD16-N11", "effectId", Unapproved);
            // F12
            yield return C("N31 effect swapped to N42", Ene("RD16-N31", ("effectId", "EFF.ENE.N42")), EneT, "RD16-N31", "effectId", "EFF.ENE.N31");
            yield return C("N42 effect replaced by other valid ApplyStatus",
                ReplaceEffect("EFF.ENE.N42", EffectRow("EFF.ENE.N42", OfficialEffects["EFF.ENE.N42"], ("statusId", "STATUS_POISON"))),
                EffT, "EFF.ENE.N42", "statusId", "STATUS_WEAK");
            yield return C("N21 refs card effect", Ene("RD16-N21", ("effectId", "EFF.CUR_001")), EneT, "RD16-N21", "effectId", "EFF.ENE.N21");
            // F13
            yield return C("N12 row removed while domain loaded", Remove(EnemiesFile, EneT, "RD16-N12"), EneT, "RD16-N12", "id", Official);
            yield return C("L4 effect and its reference removed", Both(Remove(EnemiesFile, EffT, "EFF.ENE.L4"), Ene("RD16-L4", ("effectId", null))),
                EffT, "EFF.ENE.L4", "id", OffEff);
            // F14
            yield return C("unregistered EFF.ENE.N99", Add(EnemiesFile, EffT, EffectRow("EFF.ENE.N99", OfficialEffects["EFF.ENE.N21"])), EffT, "EFF.ENE.N99", "id", "6종에 등록되지 않은");
            yield return C("N21 effect extra limitScope", Eff("EFF.ENE.N21", ("limitScope", "Combat"), ("limitCount", 1)), EffT, "EFF.ENE.N21", "limitScope", Unapproved);
            yield return C("N11 extra cost field", Ene("RD16-N11", ("cost", 1)), EneT, "RD16-N11", "cost", Unapproved);
            yield return C("relic gets attackCount", Set("relics.xlsx", SchemaTableNames.RelicDef, "RD17-N01", ("attackCount", 2)),
                SchemaTableNames.RelicDef, "RD17-N01", "attackCount", "전용 필드");
            yield return C("monster gets summonEnemyId", Set("monsters-nec.xlsx", SchemaTableNames.AllyMonsterDef, "RD15_M_NEC_SM01", ("summonEnemyId", "RD16-N11")),
                SchemaTableNames.AllyMonsterDef, "RD15_M_NEC_SM01", "summonEnemyId", "전용 필드");
            yield return C("curse effect gets floorEffectId", Set("cards-common.xlsx", EffT, "EFF.CUR_001", ("floorEffectId", "FD.CRUSADE_PRESSURE")),
                EffT, "EFF.CUR_001", "floorEffectId", "EFF.ENE.L4");
            yield return C("NEC effect borrows OnOwnDirectAttack", Set("monsters-nec.xlsx", EffT, "EFF.MON.NEC.NM05", ("triggerEvent", "OnOwnDirectAttack")),
                EffT, "EFF.MON.NEC.NM05", "triggerEvent", "공식 일반·정예 적 효과 전용");
            yield return C("card effect borrows AttackTargetMonster", Set("cards-common.xlsx", EffT, "EFF.COM.G03", ("targetScope", "AttackTargetMonster")),
                EffT, "EFF.COM.G03", "targetScope", "공식 일반·정예 적 효과 전용");
            yield return C("N21 borrows L4 success rule", Eff("EFF.ENE.N21", ("successRule", "ActualVulnerableDurationIncrease")),
                EffT, "EFF.ENE.N21", "successRule", "공식 일반·정예 적 효과 전용");
            yield return C("relic refs enemy effect", Set("relics.xlsx", SchemaTableNames.RelicDef, "RD17-N01", ("effectId", "EFF.ENE.N21")),
                SchemaTableNames.RelicDef, "RD17-N01", "effectId", "EnemyDef만");
            yield return C("card refs enemy effect", Set("cards-common.xlsx", SchemaTableNames.CardDef, "RD15_C_G02", ("effectId", "EFF.ENE.L4")),
                SchemaTableNames.CardDef, "RD15_C_G02", "effectId", "EnemyDef만");
            // F17
            yield return C("STATUS_BIND removed while statuses loaded", Remove("statuses-buffs.xlsx", SchemaTableNames.StatusDef, "STATUS_BIND"),
                EffT, "EFF.ENE.N32", "statusId", "소유 도메인 'statuses-buffs.xlsx'");
            yield return C("FD.CRUSADE_PRESSURE removed while statuses loaded", Remove("statuses-buffs.xlsx", SchemaTableNames.FloorEffectDef, "FD.CRUSADE_PRESSURE"),
                EffT, "EFF.ENE.L4", "floorEffectId", "소유 도메인 'statuses-buffs.xlsx'");
            yield return C("L3 curse card is not a curse", Ene("RD16-L3", ("curseCardId", "RD15_C_G02")), EneT, "RD16-L3", "curseCardId", "저주 카드");
        }

        [Test]
        public void F02_F14_F17_Staging_Rejections_ReportExactLocationAndReason()
        {
            var baseline = AllSheets();
            foreach (var c in Rejections())
            {
                var all = AllSheets();
                c.Edit(all);
                var res = ValidateDocs(all);
                Assert.IsFalse(res.IsValid, c.Name + " should fail");
                Assert.IsTrue(Has(res.Errors, c.Table, c.Id, c.Field, c.Fragment), $"{c.Name}: " + Dump(res.Errors));
            }
            Assert.IsTrue(ValidateDocs(baseline).IsValid);
        }

        [Test]
        public void F13_Staging_Standalone_AlsoRejectsTamperingAndMissingRows()
        {
            var alone = Raw(EnemiesFile);
            Row(alone, EneT, "RD16-L2")["attackCount"] = 1.0;
            alone[EneT].RemoveAll(r => (string)r["id"] == "RD16-N53");
            alone[EffT].RemoveAll(r => (string)r["id"] == "EFF.ENE.N31");
            var res = CatalogStagingValidator.Validate(new[] { ToDocument(EnemiesFile, alone) }, Imp039bEleCardDataContractTests.OfficialRegistry());
            Assert.IsTrue(Has(res.Errors, EneT, "RD16-L2", "attackCount", Official), Dump(res.Errors));
            Assert.IsTrue(Has(res.Errors, EneT, "RD16-N53", "id", Official), Dump(res.Errors));
            Assert.IsTrue(Has(res.Errors, EneT, "RD16-N31", "effectId", "'EFF.ENE.N31'"), Dump(res.Errors));
        }

        // ---------- 전체 카탈로그(DataSchemaValidator) 경로: F13·F15·F18 ----------

        /// <summary>
        /// 공식 검증 경로(Official 문맥) 테스트 전용: 레거시 fixture 복사본의 합성 일반 적 15종(RD16-N001~N015)과 합성 정예 5종(RD16-E01~E05)을
        /// 승인된 enemies.xlsx 원본 행으로 같은 자리에서 교체하고, 편성 EncounterDef의 enemyIds를 같은 층·순번의 공식 적으로 바꾼다.
        /// 공식 적 효과 6종과 없는 상태(STATUS_POISON·STATUS_WEAK·STATUS_BIND·STATUS_VULNERABLE)만 더한다. 합성 보스 RD16-B01~B05는 IMP-041B까지 유지한다.
        /// EnemyDef 25(일반 15·정예 5·보스 5) 수량은 유지된다. 레거시 fixture 원본과 제품 데이터는 바꾸지 않는다.
        /// </summary>
        internal static void ApplyOfficialEnemies(Dictionary<string, List<DataRow>> tables)
        {
            var wb = Imp038ClassStartDeckDataContractTests.ReadWorkbook(Path.Combine(StagingDir(), EnemiesFile));
            Assert.AreEqual((20, 6), (wb[EneT].Count, wb[EffT].Count), "enemies.xlsx 원본 행 수");
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int f = 1; f <= 5; f++)
            {
                for (int n = 1; n <= 3; n++) map[$"RD16-N{(f - 1) * 3 + n:D3}"] = $"RD16-N{f}{n}";
                map[$"RD16-E{f:D2}"] = $"RD16-L{f}";
            }
            foreach (var kv in map)
            {
                int idx = tables[EneT].FindIndex(r => r.Str("id") == kv.Key);
                Assert.IsTrue(idx >= 0, kv.Key);
                tables[EneT][idx] = new DataRow(new Dictionary<string, object>(wb[EneT].Single(r => (string)r["id"] == kv.Value), StringComparer.Ordinal));
            }
            var encounters = tables[SchemaTableNames.EncounterDef];
            for (int i = 0; i < encounters.Count; i++)
            {
                var d = encounters[i].Columns.ToDictionary(c => c, c => encounters[i].TryGetRaw(c, out object v) ? v : null, StringComparer.Ordinal);
                foreach (string field in new[] { "enemyIds", "queueEnemyIds" })
                    if (d.TryGetValue(field, out object raw) && raw is IReadOnlyList<object> list)
                        d[field] = list.Select(x => x is string s && map.TryGetValue(s, out string to) ? to : x).ToList();
                encounters[i] = new DataRow(d);
            }
            tables[EffT].AddRange(wb[EffT].Select(r => new DataRow(new Dictionary<string, object>(r, StringComparer.Ordinal))));
            foreach (var (sid, kind) in new[] { ("STATUS_POISON", "Poison"), ("STATUS_WEAK", "Weak"), ("STATUS_BIND", "Bind"), ("STATUS_VULNERABLE", "Vulnerable") })
                if (!tables[SchemaTableNames.StatusDef].Any(r => r.Str("id") == sid))
                    tables[SchemaTableNames.StatusDef].Add(new DataRow(new Dictionary<string, object>(StringComparer.Ordinal)
                        { ["id"] = sid, ["displayName"] = sid, ["kind"] = kind }));
        }

        /// <summary><see cref="ApplyOfficialEnemies"/>의 역적용 (수량 보존 우회 재현): 공식 적 20종을 레거시 합성 행으로 되돌리고 효과 6종을 뺀다.</summary>
        private static void RevertOfficialEnemies(Dictionary<string, List<DataRow>> tables)
        {
            var legacy = DataSchemaValidationTests.BuildValidFullCatalogRows();
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int f = 1; f <= 5; f++)
            {
                for (int n = 1; n <= 3; n++) map[$"RD16-N{f}{n}"] = $"RD16-N{(f - 1) * 3 + n:D3}";
                map[$"RD16-L{f}"] = $"RD16-E{f:D2}";
            }
            foreach (var kv in map)
            {
                int idx = tables[EneT].FindIndex(r => r.Str("id") == kv.Key);
                tables[EneT][idx] = legacy[EneT].Single(r => r.Str("id") == kv.Value);
            }
            tables[SchemaTableNames.EncounterDef] = legacy[SchemaTableNames.EncounterDef];
            tables[EffT].RemoveAll(r => OfficialEffects.ContainsKey(r.Str("id")));
        }

        private static SchemaValidationResult ValidateFull(Dictionary<string, List<DataRow>> tables, SchemaValidationOptions options = null)
        {
            var sheets = tables.Select(kv => new DataSheet(kv.Key, "test", kv.Value)).ToArray();
            return DataSchemaValidator.Validate(new GameData(sheets), options);
        }

        private static DataRow WithField(DataRow row, string key, object value)
        {
            var d = row.Columns.ToDictionary(c => c, c => row.TryGetRaw(c, out object v) ? v : null, StringComparer.Ordinal);
            if (value == null) d.Remove(key); else d[key] = value is int i ? (double)i : value;
            return new DataRow(d);
        }

        private static Action<Dictionary<string, List<DataRow>>> FullSet(string table, string id, string key, object value) =>
            t => { int i = t[table].FindIndex(r => r.Str("id") == id); t[table][i] = WithField(t[table][i], key, value); };

        private static Dictionary<string, List<DataRow>> OfficialFull() => Imp039eCommonCurseCardDataContractTests.BuildValidOfficialFullCatalogRows();

        [Test]
        public void F18_FullCatalog_OfficialFixture_AcceptsEnemies_AndRejectsSameCasesAsStaging()
        {
            var baseline = OfficialFull();
            Assert.AreEqual(25, baseline[EneT].Count);
            foreach (string id in EnemyIds) Assert.IsTrue(baseline[EneT].Any(r => r.Str("id") == id), id);
            foreach (string id in new[] { "RD16-B1", "RD16-B5" }) Assert.IsTrue(baseline[EneT].Any(r => r.Str("id") == id), "공식 보스 " + id);
            Assert.AreEqual(new[] { "RD16-N11" }, baseline[SchemaTableNames.EncounterDef].Single(r => r.Str("id") == "ENC.F1.N1").TryGetRaw("enemyIds", out object f1) ? f1 : null);
            // IMP-041C FIX-06: 공식 fixture의 EncounterDef는 승인 encounters.xlsx 행이다 (ENC.F4.E1 = [L4, N41] + 대기 [N42]).
            Assert.AreEqual(new[] { "RD16-L4", "RD16-N41" }, baseline[SchemaTableNames.EncounterDef].Single(r => r.Str("id") == "ENC.F4.E1").TryGetRaw("enemyIds", out object f4) ? f4 : null);
            var ok = ValidateFull(baseline);
            Assert.IsTrue(ok.IsValid, Dump(ok.Errors));

            var cases = new (string name, Action<Dictionary<string, List<DataRow>>> edit, string table, string id, string field, string fragment)[]
            {
                ("N11 hp 9", FullSet(EneT, "RD16-N11", "hp", 9), EneT, "RD16-N11", "hp", Official),
                ("L2 attackCount 1", FullSet(EneT, "RD16-L2", "attackCount", 1), EneT, "RD16-L2", "attackCount", Official),
                ("L1 summons N12", FullSet(EneT, "RD16-L1", "summonEnemyId", "RD16-N12"), EneT, "RD16-L1", "summonEnemyId", "RD16-N11"),
                ("L3 curseActionStep 3", FullSet(EneT, "RD16-L3", "curseActionStep", 3), EneT, "RD16-L3", "curseActionStep", Official),
                ("L3 curse handler CrusadePressure", FullSet(EneT, "RD16-L3", "curseEffectId", "CrusadePressure"), EneT, "RD16-L3", "curseEffectId", "CreateBattleCurse"),
                ("L3 curse card is not a curse", FullSet(EneT, "RD16-L3", "curseCardId", "RD15_C_S001"), EneT, "RD16-L3", "curseCardId", "저주 카드"),
                ("L4 targetScope monster only", FullSet(EffT, "EFF.ENE.L4", "targetScope", "AttackTargetMonster"), EffT, "EFF.ENE.L4", "targetScope", "DirectAttackTarget"),
                ("L4 floorEffectId removed", FullSet(EffT, "EFF.ENE.L4", "floorEffectId", null), EffT, "EFF.ENE.L4", "floorEffectId", "FD.CRUSADE_PRESSURE"),
                ("N13 taunt removed", FullSet(EneT, "RD16-N13", "taunt", null), EneT, "RD16-N13", "taunt", "Defensive"),
                ("N11 taunt added", FullSet(EneT, "RD16-N11", "taunt", "Defensive"), EneT, "RD16-N11", "taunt", "도발이 없습니다"),
                ("boss gets taunt", FullSet(EneT, "RD16-B1", "taunt", "Defensive"), EneT, "RD16-B1", "taunt", "전용 필드"),
                ("boss gets attackCount", FullSet(EneT, "RD16-B2", "attackCount", 2), EneT, "RD16-B2", "attackCount", "전용 필드"),
                ("boss pattern gets summonEnemyId", FullSet(SchemaTableNames.BossPatternDef, "BP.BOSS.B1", "summonEnemyId", "RD16-N11"),
                    SchemaTableNames.BossPatternDef, "BP.BOSS.B1", "summonEnemyId", "전용 필드"),
                ("N33 fieldConcurrentLimit 2", FullSet(EneT, "RD16-N33", "fieldConcurrentLimit", 2), EneT, "RD16-N33", "fieldConcurrentLimit", Official),
                ("N31 effect swapped to N42", FullSet(EneT, "RD16-N31", "effectId", "EFF.ENE.N42"), EneT, "RD16-N31", "effectId", "EFF.ENE.N31"),
                ("relic refs enemy effect", FullSet(SchemaTableNames.RelicDef, "RD17-N01", "effectId", "EFF.ENE.N21"), SchemaTableNames.RelicDef, "RD17-N01", "effectId", "EnemyDef만"),
                ("card effect borrows AttackTargetMonster", FullSet(EffT, "EFF.CUR_001", "targetScope", "AttackTargetMonster"), EffT, "EFF.CUR_001", "targetScope", "공식 일반·정예 적 효과 전용"),
                ("curse effect gets floorEffectId", FullSet(EffT, "EFF.CUR_001", "floorEffectId", "FD.CRUSADE_PRESSURE"), EffT, "EFF.CUR_001", "floorEffectId", "EFF.ENE.L4"),
                ("unregistered RD16-N54", t => t[EneT].Add(new DataRow(Enemy("RD16-N54", "임의", "Normal", 5, 10, 2, 0))), EneT, "RD16-N54", "id", "20종에 등록되지 않은"),
                ("unregistered EFF.ENE.N99", t => t[EffT].Add(new DataRow(EffectRow("EFF.ENE.N99", OfficialEffects["EFF.ENE.N21"]))), EffT, "EFF.ENE.N99", "id", "6종에 등록되지 않은"),
                ("all 6 effects removed", t => t[EffT].RemoveAll(r => OfficialEffects.ContainsKey(r.Str("id"))), EffT, "EFF.ENE.L4", "id", "공식 전체 카탈로그"),
                ("N12 removed", t => t[EneT].RemoveAll(r => r.Str("id") == "RD16-N12"), EneT, "RD16-N12", "id", "공식 전체 카탈로그"),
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
        public void F13_F15_FullCatalog_Official_RejectsWholeEnemyDomainRemoval_EvenWhenCountsArePreserved()
        {
            var t = OfficialFull();
            RevertOfficialEnemies(t);
            Assert.AreEqual(25, t[EneT].Count);
            foreach (var options in new[] { (SchemaValidationOptions)null, SchemaValidationOptions.StrictFullCatalog })
            {
                var res = ValidateFull(t, options);
                Assert.IsFalse(res.IsValid, "공식 전체 카탈로그에서 일반·정예 적 도메인 제거는 거부");
                foreach (string id in EnemyIds)
                    Assert.IsTrue(Has(res.Errors, EneT, id, "id", "공식 전체 카탈로그"), id + ": " + Dump(res.Errors));
                foreach (string id in OfficialEffects.Keys)
                    Assert.IsTrue(Has(res.Errors, EffT, id, "id", "공식 전체 카탈로그"), id + ": " + Dump(res.Errors));
            }
            // F15: 부분 카탈로그(StructuralOnly)와 명시적 Legacy 문맥은 일반·정예 적 존재를 요구하지 않는다.
            var structural = ValidateFull(t, SchemaValidationOptions.StructuralOnly);
            Assert.IsFalse(Has(structural.Errors, EneT, "RD16-N11", "id", "공식 전체 카탈로그"), Dump(structural.Errors));
            Assert.IsFalse(structural.Errors.Any(e => e.Reason.Contains("20종에 등록되지 않은")), Dump(structural.Errors));
            var legacyOnly = ValidateFull(DataSchemaValidationTests.BuildValidFullCatalogRows(), SchemaValidationOptions.LegacyFullCatalog);
            Assert.IsTrue(legacyOnly.IsValid, "레거시 fixture 호환: " + Dump(legacyOnly.Errors));
        }

        [Test]
        public void F15_FullCatalog_LegacyContext_DoesNotDisableOfficialIdContracts()
        {
            foreach (var options in new[] { SchemaValidationOptions.LegacyFullCatalog, SchemaValidationOptions.LegacyStructuralOnly })
            {
                var t = DataSchemaValidationTests.BuildValidFullCatalogRows();
                ApplyOfficialEnemies(t);
                Assert.IsTrue(ValidateFull(t, options).IsValid, Dump(ValidateFull(t, options).Errors));
                FullSet(EneT, "RD16-N11", "hp", 9)(t);
                FullSet(EffT, "EFF.ENE.L4", "limitCount", 2)(t);
                var res = ValidateFull(t, options);
                Assert.IsTrue(Has(res.Errors, EneT, "RD16-N11", "hp", Official), Dump(res.Errors));
                Assert.IsTrue(Has(res.Errors, EffT, "EFF.ENE.L4", "limitCount", OffEff), Dump(res.Errors));
            }
        }

        [Test]
        public void F15_LegacyFixture_SyntheticEnemies_DoNotCollideWithOfficialIds()
        {
            var legacy = DataSchemaValidationTests.BuildValidFullCatalogRows();
            var official = new HashSet<string>(EnemyIds, StringComparer.Ordinal);
            Assert.IsFalse(legacy[EneT].Any(r => official.Contains(r.Str("id"))), "레거시 합성 적 ID는 공식 적 ID와 겹치지 않는다");
            Assert.AreEqual(25, legacy[EneT].Count);
        }

        // ---------- F20: curseEffectId HandlerId 연결 ----------

        [Test]
        public void F20_Loader_LinksCurseEffectIdAsHandler_AndEnemyRidersAsEffects()
        {
            var schema = ValidateFull(OfficialFull());
            Assert.IsTrue(schema.IsValid, Dump(schema.Errors));
            var errors = new List<DataValidationError>();
            var catalog = OfficialCatalog.Create(schema.Catalog, errors);
            Assert.IsNotNull(catalog, Dump(errors));
            Assert.IsTrue(catalog.TryGetEffectLink(EneT, "RD16-L3", out EffectLink curse));
            Assert.AreEqual((EffectLinkKind.Handler, "CreateBattleCurse"), (curse.Kind, curse.TargetId));
            CollectionAssert.Contains(catalog.HandlerIds, "CreateBattleCurse");
            foreach (var e in OfficialEnemies.Where(e => e.ContainsKey("effectId")))
            {
                Assert.IsTrue(catalog.TryGetEffectLink(EneT, (string)e["id"], out EffectLink link), (string)e["id"]);
                Assert.AreEqual((EffectLinkKind.EffectDef, (string)e["effectId"], "ApplyStatus"), (link.Kind, link.TargetId, link.EffectKind));
            }
            Assert.AreEqual(7, catalog.EffectLinks.Count(l => l.OwnerTable == EneT));
        }

        [Test]
        public void F20_CurseEffectId_RejectsNonHandlerValues_InEveryPath()
        {
            foreach (string bad in new[] { "NotAHandler", "EFF.ENE.N21", "CrusadePressure" })
            {
                var t = OfficialFull();
                FullSet(EneT, "RD16-L3", "curseEffectId", bad)(t);
                var res = ValidateFull(t);
                Assert.IsTrue(Has(res.Errors, EneT, "RD16-L3", "curseEffectId", "CreateBattleCurse"), bad + ": " + Dump(res.Errors));
            }
        }
    }
}
