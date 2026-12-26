using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-040C (#198) BEA 몬스터·진화 staging 계약과 RD-18 §5·§6.7·§16.2 (D-1~D-6, FIX-01~07) 데이터 계약.
    /// 기대값은 RD-18 부록 §2·§6(ID·이름·유형·HP/ATK/DEF·진화 경로)과 RD-15 R3-A·R3-D(도발·특성 수치·한도·90:10)에서 가져온다.
    /// 거부 사례 표는 tools/test_check_catalog_staging_bea_monsters.py와 같고, 같은 표를 staging과 전체 카탈로그 검증에 함께 돌린다.
    /// 데이터 표현만 검증한다. 진화 처리·OtherAllyEvolved 발동·공유 한도 카운터·F18 실행은 검증하지 않는다 (IMP-044·후속 런타임 책임).
    /// </summary>
    [Category("IMP_040C")]
    public class Imp040cBeaMonsterEvolutionDataContractTests
    {
        private const string M = "RD15_M_BEA_";
        private const string E = "EFF.MON.BEA.";
        private const string Monsters = "monsters-bea.xlsx";
        private const string Cards = "cards-bea.xlsx";
        private const string Classes = "classes.xlsx";
        private const string Seed = "EFF.BEA.SEED";
        private const string Life = "ShieldAbsorbAndExpire";
        private const string Direct = "OwnDirectAttackDamage";
        private const string Atk = "ActualAtkGainAtLeastOne";
        private const string ShieldRule = "ActualShieldGainAtLeastOne";
        private const string K1 = "LIMIT.MON.BEA.TP01_EV05", K2 = "LIMIT.MON.BEA.TP02_EV06", K3 = "LIMIT.MON.BEA.TP03A_EV07A", K4 = "LIMIT.MON.BEA.TP03B_EV07B";
        private const string Ally = SchemaTableNames.AllyMonsterDef, Effect = SchemaTableNames.EffectDef, Path_ = SchemaTableNames.EvolutionPathDef;

        private static readonly string[] Taunts = { "NM08", "TP02", "EV06" };

        private static string F18Json(int shield) =>
            "[{\"target\":\"EvolvedAllyBundle\",\"when\":{},\"steps\":[{\"op\":\"AllyAtkAdd\",\"to\":\"EvolvedAlly\",\"amount\":2,\"duration\":\"EntityOrBattleEnd\"}," +
            "{\"op\":\"Shield\",\"to\":\"EvolvedAlly\",\"amount\":" + shield.ToString(CultureInfo.InvariantCulture) + "}]}]";

        private static Dictionary<string, object> Spec(params (string key, object value)[] pairs) =>
            pairs.Where(p => p.value != null).ToDictionary(p => p.key, p => p.value, StringComparer.Ordinal);

        private static Dictionary<string, object> Grant(string kind, int amount, string trig, string scope, string src = null, string limitScope = null,
            int? limitCount = null, int? entity = null, string rule = null, string key = null, string status = null) =>
            Spec(("kind", kind), ("applicationMode", "Grant"), ("amount", amount), ("triggerEvent", trig), ("targetScope", scope), ("sourceFilter", src),
                ("statusId", status), ("limitScope", limitScope), ("limitCount", limitCount), ("entityCombatLimit", entity), ("successRule", rule), ("limitShareKey", key));

        private static Dictionary<string, object> Poison(int amount) =>
            Grant("ApplyStatus", amount, "AfterDirectAttack", "DirectAttackTarget", "SurvivingTargetOnly", "Round", 1, rule: "ActualPoisonGainAtLeastOne", status: "STATUS_POISON");

        private static Dictionary<string, object> Bundle() =>
            Spec(("kind", "Composite"), ("triggerEvent", "OtherAllyEvolved"), ("targetScope", "EvolvedAlly"), ("entityCombatLimit", 3),
                ("successRule", "BundleTargetBuffed"), ("limitShareKey", K1));

        // EXEC-02 §4.2 공식 특성 18종의 루트 필드 (id·displayName·branches 제외). 적힌 필드 외에는 행에 없어야 한다.
        private static readonly Dictionary<string, Dictionary<string, object>> Effects = new Dictionary<string, Dictionary<string, object>>(StringComparer.Ordinal)
        {
            ["NM05"] = Poison(1),
            ["NM06"] = Grant("Shield", 2, "OnSummon", "Self", Life),
            ["NM07"] = Grant("Shield", 3, "OnKill", "Self", Direct, "Round", 1, rule: ShieldRule),
            ["NM09"] = Grant("AllyAtkAdd", 1, "OnKill", "Self", Direct, entity: 2, rule: Atk),
            ["NM14"] = Grant("Shield", 3, "OtherAllyEvolved", "EvolvedAlly", Life, "Round", 1, rule: ShieldRule),
            ["NM15"] = Grant("Shield", 2, "PlayerTurnStart", "EarliestOtherLivingActiveIncompleteAlly", Life),
            ["TP01"] = Bundle(),
            ["TP02"] = Grant("Shield", 4, "PlayerTurnStart", "Self", Life, entity: 2, rule: ShieldRule, key: K2),
            ["TP03.A"] = Grant("AllyAtkAdd", 2, "OnKill", "Self", Direct, entity: 2, rule: Atk, key: K3),
            ["TP03.B"] = Grant("ExtraAttack", 1, "OnKill", "Self", Direct, "Round", 1, rule: "ExtraAttackGranted", key: K4),
            ["EV01"] = Grant("Shield", 2, "PlayerTurnStart", "Self", Life),
            ["EV02"] = Grant("AllyAtkAdd", 1, "OnKill", "Self", Direct, entity: 2, rule: Atk),
            ["EV03"] = Poison(2),
            ["EV04"] = Grant("ExtraAttack", 1, "OnKill", "Self", Direct, "Round", 1, rule: "ExtraAttackGranted"),
            ["EV05"] = Bundle(),
            ["EV06"] = Grant("Shield", 6, "PlayerTurnStart", "Self", Life, entity: 3, rule: ShieldRule, key: K2),
            ["EV07.A"] = Grant("AllyAtkAdd", 2, "OnKill", "Self", Direct, entity: 2, rule: Atk, key: K3),
            ["EV07.B"] = Grant("ExtraAttack", 1, "OnKill", "Self", Direct, "Round", 1, rule: "ExtraAttackGranted", key: K4),
        };

        // ---------- 공용 도우미 ----------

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

        private static Dictionary<string, List<Dictionary<string, object>>> Raw(string file)
        {
            string path = Path.Combine(RepoRoot(), "DarkLegion", "CatalogStaging", file);
            Assert.IsTrue(File.Exists(path), file + " 파일이 없습니다.");
            return Imp038ClassStartDeckDataContractTests.ReadWorkbook(path);
        }

        private static CatalogStagingDocument ToDocument(string file, Dictionary<string, List<Dictionary<string, object>>> sheets)
        {
            var tables = new Dictionary<string, IReadOnlyList<DataRow>>(StringComparer.Ordinal);
            foreach (var kv in sheets)
                tables[kv.Key] = kv.Value.Select(r => new DataRow(new Dictionary<string, object>(r, StringComparer.Ordinal))).ToArray();
            return new CatalogStagingDocument(file, tables);
        }

        private static CatalogStagingDocument Document(string file, Action<Dictionary<string, List<Dictionary<string, object>>>> edit = null)
        {
            var sheets = Raw(file);
            edit?.Invoke(sheets);
            return ToDocument(file, sheets);
        }

        private static IReadOnlyDictionary<string, StaticContentKind> Registry() => Imp039bEleCardDataContractTests.OfficialRegistry();
        private static object J(string json) => Json.ParseExactIntegers(json);
        private static object Norm(object value) => value is double d ? (object)(int)d : value is long l ? (object)(int)l : value;
        private static string Dump(IEnumerable<DataValidationError> errors) => string.Join(" | ", errors.Select(e => e.ToString()));

        private static Dictionary<string, object> Row(Dictionary<string, List<Dictionary<string, object>>> t, string table, string id) =>
            t[table].First(r => (string)r["id"] == id);
        private static Dictionary<string, object> Mon(Dictionary<string, List<Dictionary<string, object>>> t, string code) => Row(t, "AllyMonsterDef", M + code);
        private static Dictionary<string, object> Eff(Dictionary<string, List<Dictionary<string, object>>> t, string code) => Row(t, "EffectDef", E + code);
        private static Dictionary<string, object> Evo(Dictionary<string, List<Dictionary<string, object>>> t, string pid) => Row(t, "EvolutionPathDef", pid);

        private static string Canon(object value)
        {
            switch (value)
            {
                case null: return "null";
                case string s: return "\"" + s + "\"";
                case bool b: return b ? "true" : "false";
                case IDictionary<string, object> d: return "{" + string.Join(",", d.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + ":" + Canon(kv.Value))) + "}";
                case IReadOnlyDictionary<string, object> r: return "{" + string.Join(",", r.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + ":" + Canon(kv.Value))) + "}";
                case IEnumerable e: return "[" + string.Join(",", e.Cast<object>().Select(Canon)) + "]";
                default: return Convert.ToDouble(value, CultureInfo.InvariantCulture).ToString("R", CultureInfo.InvariantCulture);
            }
        }

        private static List<string[]> AppendixRows(string prefix, string section)
        {
            var rows = new List<string[]>();
            string current = "";
            foreach (string raw in File.ReadAllLines(Path.Combine(RepoRoot(), "docs", "redesign", "RD-18_부록_콘텐츠_ID_등록표.md")))
            {
                if (raw.StartsWith("## ", StringComparison.Ordinal)) { current = raw; continue; }
                if (current.StartsWith(section, StringComparison.Ordinal) && raw.StartsWith("| `" + prefix, StringComparison.Ordinal))
                    rows.Add(raw.Trim().Trim('|').Split('|').Select(x => x.Trim()).ToArray());
            }
            return rows;
        }

        // ---------- 공식 자료 대조 (T01·T14): 몬스터 26·특성 18·진화 경로 8 = 52행 ----------

        [Test]
        public void Workbook_HasApprovedTablesAndCounts()
        {
            var t = Raw(Monsters);
            CollectionAssert.AreEqual(new[] { "AllyMonsterDef", "EvolutionPathDef", "EffectDef" }, t.Keys.ToArray());
            Assert.AreEqual((26, 8, 18), (t["AllyMonsterDef"].Count, t["EvolutionPathDef"].Count, t["EffectDef"].Count));
        }

        [Test]
        public void MonsterRows_MatchAppendixStatsKindsAndTaunts()
        {
            var official = AppendixRows(M, "## 2.");
            var rows = Raw(Monsters)["AllyMonsterDef"];
            CollectionAssert.AreEqual(official.Select(c => c[0].Trim('`')).ToArray(), rows.Select(r => (string)r["id"]).ToArray());
            foreach (var (c, row) in official.Zip(rows, (c, r) => (c, r)))
            {
                string id = c[0].Trim('`');
                Assert.AreEqual(c[1], row["displayName"], id);
                Assert.AreEqual(c[3] == "진화 전용" ? "Evolution" : "Normal", row["kind"], id);
                Assert.AreEqual("CLASS.BEA", row["classId"], id);
                Assert.AreEqual((int.Parse(c[4], CultureInfo.InvariantCulture), int.Parse(c[5], CultureInfo.InvariantCulture), int.Parse(c[6], CultureInfo.InvariantCulture)),
                    ((int)Norm(row["hp"]), (int)Norm(row["atk"]), (int)Norm(row["def"])), id);
                Assert.IsFalse(row.ContainsKey("element"), id);
            }
            CollectionAssert.AreEquivalent(new Dictionary<string, int> { ["시작"] = 1, ["일반"] = 15, ["TOP"] = 3, ["진화 전용"] = 7 },
                official.GroupBy(c => c[3]).ToDictionary(g => g.Key, g => g.Count()));
            CollectionAssert.AreEquivalent(Taunts, rows.Where(r => r.ContainsKey("taunt")).Select(r => ((string)r["id"]).Substring(M.Length)));
            Assert.IsTrue(rows.Where(r => r.ContainsKey("taunt")).All(r => (string)r["taunt"] == "Defensive"));
        }

        [Test]
        public void MonsterTraitReferences_MatchContract()
        {
            foreach (var row in Raw(Monsters)["AllyMonsterDef"])
            {
                string code = ((string)row["id"]).Substring(M.Length);
                var expected = Effects.Keys.Where(k => k == code || k.StartsWith(code + ".", StringComparison.Ordinal)).Select(k => E + k).ToArray();
                if (expected.Length == 0)
                    Assert.IsFalse(row.ContainsKey("effectId") || row.ContainsKey("effectIds"), code);
                else if (expected.Length == 1)
                {
                    Assert.AreEqual(expected[0], row["effectId"], code);
                    Assert.IsFalse(row.ContainsKey("effectIds"), code);
                }
                else
                {
                    CollectionAssert.AreEqual(expected, ((IReadOnlyList<object>)row["effectIds"]).Cast<string>().ToArray(), code);
                    Assert.IsFalse(row.ContainsKey("effectId"), code);
                }
            }
        }

        [Test]
        public void EffectRows_MatchContract()
        {
            var t = Raw(Monsters);
            CollectionAssert.AreEqual(Effects.Keys.Select(c => E + c).ToArray(), t["EffectDef"].Select(r => (string)r["id"]).ToArray());
            foreach (var kv in Effects)
            {
                var row = Eff(t, kv.Key);
                Assert.IsFalse(string.IsNullOrWhiteSpace((string)row["displayName"]), kv.Key);
                var expectedKeys = kv.Value.Keys.Concat(new[] { "id", "displayName" }).Concat(kv.Value["kind"].Equals("Composite") ? new[] { "branches" } : new string[0]);
                CollectionAssert.AreEquivalent(expectedKeys, row.Keys, kv.Key);
                foreach (var pair in kv.Value)
                    Assert.AreEqual(pair.Value, Norm(row[pair.Key]), $"{kv.Key}.{pair.Key}");
            }
            Assert.AreEqual(Canon(J(F18Json(3))), Canon(Eff(t, "TP01")["branches"]));
            Assert.AreEqual(Canon(J(F18Json(5))), Canon(Eff(t, "EV05")["branches"]));
            CollectionAssert.AreEquivalent(new[] { "TP03.B", "EV04", "EV07.B" }, Effects.Where(kv => (string)kv.Value["kind"] == "ExtraAttack").Select(kv => kv.Key));
        }

        [Test]
        public void LimitShareKeys_AreExactlyFourOfficialPairs()
        {
            var used = Raw(Monsters)["EffectDef"].Where(r => r.ContainsKey("limitShareKey"))
                .GroupBy(r => (string)r["limitShareKey"]).ToDictionary(g => g.Key, g => string.Join(",", g.Select(r => ((string)r["id"]).Substring(E.Length))));
            CollectionAssert.AreEquivalent(new Dictionary<string, string>
            {
                [K1] = "TP01,EV05", [K2] = "TP02,EV06", [K3] = "TP03.A,EV07.A", [K4] = "TP03.B,EV07.B",
            }, used);
            CollectionAssert.AreEquivalent(new Dictionary<string, (string, string, string)>
            {
                [K1] = (E + "TP01", E + "EV05", "EVO.BEA.05"), [K2] = (E + "TP02", E + "EV06", "EVO.BEA.06"),
                [K3] = (E + "TP03.A", E + "EV07.A", "EVO.BEA.07"), [K4] = (E + "TP03.B", E + "EV07.B", "EVO.BEA.07"),
            }, MonsterTraitSchema.OfficialLimitShareKeys.ToDictionary(kv => kv.Key, kv => kv.Value));
        }

        [Test]
        public void EvolutionPaths_MatchAppendixAndD1D3()
        {
            var official = AppendixRows("EVO.BEA.", "## 6.");
            var rows = Raw(Monsters)["EvolutionPathDef"];
            CollectionAssert.AreEqual(official.Select(c => c[0].Trim('`')).ToArray(), rows.Select(r => (string)r["id"]).ToArray());
            foreach (var (c, row) in official.Zip(rows, (c, r) => (c, r)))
            {
                string pid = c[0].Trim('`');
                Assert.AreEqual(("Evolution", c[2].Trim('`'), 2), ((string)row["kind"], (string)row["fromMonsterId"], (int)Norm(row["requiredRounds"])), pid);
                Assert.AreEqual(pid == "EVO.BEA.00", row["requiresActivation"], pid);
                var results = System.Text.RegularExpressions.Regex.Matches(c[3], @"(RD15_M_BEA_\w+)(?: (\d+)%)?").Cast<System.Text.RegularExpressions.Match>()
                    .Select(m => (m.Groups[1].Value, m.Groups[2].Success ? int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) : 100)).ToArray();
                if (pid == "EVO.BEA.00")
                {
                    Assert.AreEqual(Canon(results.Select(r => new Dictionary<string, object> { ["monsterId"] = r.Item1, ["weight"] = r.Item2 }).ToList()), Canon(row["outcomes"]));
                    Assert.IsFalse(row.ContainsKey("toMonsterId") || row.ContainsKey("weight"), pid);
                }
                else
                {
                    Assert.AreEqual(results.Single(), ((string)row["toMonsterId"], (int)Norm(row["weight"])), pid);
                    Assert.IsFalse(row.ContainsKey("outcomes"), pid);
                }
            }
        }

        [Test]
        public void YoungWolfOutcomes_FeedExistingCoreRngRanges()
        {
            // 데이터 순서 그대로 기존 Core EvolutionCatalog(IMP-025B)에 넣으면 누적 구간 0~89 NM10, 90~99 NM11이다. Core 동작은 바꾸지 않는다.
            var row = Evo(Raw(Monsters), "EVO.BEA.00");
            var catalog = new EvolutionCatalog();
            catalog.AddStage((string)row["fromMonsterId"], (int)Norm(row["requiredRounds"]), (bool)row["requiresActivation"]);
            foreach (IReadOnlyDictionary<string, object> outcome in (IEnumerable)row["outcomes"])
                catalog.AddPath((string)row["fromMonsterId"], (string)outcome["monsterId"], (int)Norm(outcome["weight"]));
            Assert.AreEqual(100, catalog.TotalWeight(M + "SM01"));
            Assert.IsTrue(catalog.IsBranching(M + "SM01"));
            Assert.IsTrue(catalog.RequiresActivation(M + "SM01"));
            CollectionAssert.AreEqual(new[] { M + "NM10", M + "NM10", M + "NM11", M + "NM11" },
                new[] { 0, 89, 90, 99 }.Select(roll => catalog.SelectPath(M + "SM01", roll)).ToArray());
        }

        [Test]
        public void EvolutionMonsters_HaveNoCardsOrPools()
        {
            var evolution = new HashSet<string>(Raw(Monsters)["AllyMonsterDef"].Where(r => (string)r["kind"] == "Evolution").Select(r => (string)r["id"]));
            Assert.AreEqual(7, evolution.Count);
            var cards = Raw(Cards);
            Assert.IsFalse(cards["CardDef"].Any(c => c.TryGetValue("monsterId", out object m) && evolution.Contains(m as string)));
            Assert.IsFalse(cards["PoolDef"].SelectMany(p => ((IEnumerable)p["entries"]).Cast<object>()).Any(e => evolution.Contains(e as string)));
        }

        // ---------- staging 단독·결합 (T04·T07, EXEC-02 §12) ----------

        [Test]
        public void Staging_MonstersAlone_Pending28_Resolved35()
        {
            var result = CatalogStagingValidator.Validate(new[] { Document(Monsters) }, Registry());
            Assert.IsTrue(result.IsValid, Dump(result.Errors));
            CollectionAssert.AreEquivalent(new Dictionary<string, int> { ["classId|classes.xlsx"] = 26, ["statusId|statuses-buffs.xlsx"] = 2 },
                result.PendingExternalReferences.GroupBy(p => p.Field + "|" + p.OwnerDomain).ToDictionary(g => g.Key, g => g.Count()));
            Assert.AreEqual(18 + 8 + 7 + 2, result.ResolvedInternalReferenceCount); // 특성 18 + 출발 8 + 단일 결과 7 + outcomes 2
        }

        [Test]
        public void Staging_WithCardsAndClasses_ResolvesMonsterAndPathReferences()
        {
            var result = CatalogStagingValidator.Validate(new[] { Document(Monsters), Document(Cards), Document(Classes) }, Registry());
            Assert.IsTrue(result.IsValid, Dump(result.Errors));
            Assert.IsFalse(result.PendingExternalReferences.Any(p => p.OwnerDomain == Monsters));
        }

        [Test]
        public void Staging_FullCatalog_PendingOnlyHolStartMonster()
        {
            string dir = Path.Combine(RepoRoot(), "DarkLegion", "CatalogStaging");
            // relics.xlsx 결합은 Python 전체 staging 테스트가 맡는다 (IMP-040A·040B 선례). IMP-040D로 HOL 몬스터 19건 전량 해소 → relics 제외 시 0건.
            var docs = Directory.GetFiles(dir, "*.xlsx").Select(Path.GetFileName).Where(f => f != "relics.xlsx")
                .OrderBy(f => f, StringComparer.Ordinal).Select(f => Document(f)).ToArray();
            var result = CatalogStagingValidator.Validate(docs, Registry());
            Assert.IsTrue(result.IsValid, Dump(result.Errors));
            // IMP-039E: cards-common.xlsx 추가로 공통 몬스터(monsters-common.xlsx, IMP-040E) 7건만 보류된다.
            // IMP-040E: monsters-common.xlsx 제공으로 공통 몬스터 7건(RD15_M_G01·G09·G10·G11·G12·G25·G26)이 해소되어 보류 0건이다.
            // IMP-043B: run-events.xlsx의 POOL.RELIC.NORMAL 참조 4건(악마 ②·저주 상자 ① 조건·지급)은 relics.xlsx 제외 조합이므로 보류(TrackedPendingExternal)다.
            // IMP-109 (PD-REV-01 A): classes.xlsx의 ClassDef.startRelicId 4건(RD17-S01~S04 -> relics.xlsx)도 relics.xlsx 제외 조합이므로 보류(4 + 4 = 8건).
            Assert.AreEqual(8, result.PendingExternalReferences.Count);
            Assert.IsTrue(result.PendingExternalReferences.All(p => p.OwnerDomain == "relics.xlsx"));
            Assert.AreEqual(4, result.PendingExternalReferences.Count(p => p.SourceTable == SchemaTableNames.EventDef && p.TargetId == "POOL.RELIC.NORMAL"));
            CollectionAssert.AreEquivalent(new[] { "RD17-S01", "RD17-S02", "RD17-S03", "RD17-S04" },
                result.PendingExternalReferences.Where(p => p.SourceTable == SchemaTableNames.ClassDef && p.Field == "startRelicId").Select(p => p.TargetId).ToArray());
        }

        // ---------- 거부 사례: staging·전체 카탈로그 같은 표 (Python BeaMonsterMutationTests와 같다) ----------

        private sealed class Case
        {
            public string Table, Id, Field;
            public Action<Dictionary<string, List<Dictionary<string, object>>>> Monsters, Cards, Classes;
            public bool Full = true; // 전체 카탈로그 고정물에 같은 변형을 적용할 수 있는가 (cards-bea.xlsx 변형은 staging 전용)
            public override string ToString() => $"{Table}/{Id}.{Field}";
        }

        private static Case C(string table, string id, string field, Action<Dictionary<string, List<Dictionary<string, object>>>> monsters) =>
            new Case { Table = table, Id = id, Field = field, Monsters = monsters };

        private static void SetF18(Dictionary<string, List<Dictionary<string, object>>> t, string code, int shield, Func<string, string> transform) =>
            Eff(t, code)["branches"] = J(transform(F18Json(shield)));

        private static void SetOutcomes(Dictionary<string, List<Dictionary<string, object>>> t, string pid, string json) => Evo(t, pid)["outcomes"] = J(json);

        private static string Outcomes(params (string code, int weight)[] items) =>
            "[" + string.Join(",", items.Select(i => "{\"monsterId\":\"" + M + i.code + "\",\"weight\":" + i.weight.ToString(CultureInfo.InvariantCulture) + "}")) + "]";

        private static Action<Dictionary<string, List<Dictionary<string, object>>>> SeedPath(string pathId) => t =>
        {
            var branch = (IDictionary<string, object>)((IList<object>)Row(t, "EffectDef", Seed)["branches"])[0];
            ((IDictionary<string, object>)((IList<object>)branch["steps"])[0])["pathId"] = pathId;
        };

        private static IEnumerable<Case> Cases()
        {
            // FIX-01 공식 경로 ID와 다른 유효 경로 교체·공식 ID 분할
            Action<Dictionary<string, List<Dictionary<string, object>>>> swap = t =>
            {
                foreach (string f in new[] { "fromMonsterId", "toMonsterId" })
                {
                    object a = Evo(t, "EVO.BEA.01")[f];
                    Evo(t, "EVO.BEA.01")[f] = Evo(t, "EVO.BEA.02")[f];
                    Evo(t, "EVO.BEA.02")[f] = a;
                }
            };
            yield return C(Path_, "EVO.BEA.01", "fromMonsterId", swap);
            yield return C(Path_, "EVO.BEA.02", "toMonsterId", swap);
            yield return C(Path_, "EVO.BEA.08", "id", t => t["EvolutionPathDef"].Add(new Dictionary<string, object>(Evo(t, "EVO.BEA.03")) { ["id"] = "EVO.BEA.08" }));
            // D-1 90/10 순서·가중치
            yield return C(Path_, "EVO.BEA.00", "outcomes", t => SetOutcomes(t, "EVO.BEA.00", Outcomes(("NM11", 10), ("NM10", 90))));
            yield return C(Path_, "EVO.BEA.00", "outcomes", t => SetOutcomes(t, "EVO.BEA.00", Outcomes(("NM10", 80), ("NM11", 10))));
            yield return C(Path_, "EVO.BEA.00", "outcomes[1].weight", t => SetOutcomes(t, "EVO.BEA.00", Outcomes(("NM10", 90), ("NM11", 0))));
            yield return C(Path_, "EVO.BEA.00", "outcomes", t => SetOutcomes(t, "EVO.BEA.00", Outcomes(("NM10", 90))));
            yield return C(Path_, "EVO.BEA.00", "outcomes[1].monsterId", t => SetOutcomes(t, "EVO.BEA.00", Outcomes(("NM10", 90), ("NM10", 10))));
            // FIX-02 outcomes와 기존 형식 혼용·부분 필드
            yield return C(Path_, "EVO.BEA.00", "toMonsterId", t => Evo(t, "EVO.BEA.00")["toMonsterId"] = M + "NM10");
            yield return C(Path_, "EVO.BEA.00", "weight", t => Evo(t, "EVO.BEA.00")["weight"] = 100);
            yield return C(Path_, "EVO.BEA.01", "outcomes", t => SetOutcomes(t, "EVO.BEA.01", Outcomes(("EV01", 50), ("EV02", 50))));
            yield return C(Path_, "EVO.BEA.01", "weight", t => Evo(t, "EVO.BEA.01").Remove("weight"));
            yield return C(Path_, "EVO.BEA.01", "toMonsterId", t => Evo(t, "EVO.BEA.01").Remove("toMonsterId"));
            yield return C(Path_, "EVO.BEA.00", "outcomes[0]", t => SetOutcomes(t, "EVO.BEA.00",
                "[{\"monsterId\":\"" + M + "NM10\",\"weight\":90,\"note\":\"x\"},{\"monsterId\":\"" + M + "NM11\",\"weight\":10}]"));
            // D-2 Normal 결과 예외 오용, 잘못된 출발·결과 종류
            yield return C(Path_, "EVO.BEA.03", "toMonsterId", t => Evo(t, "EVO.BEA.03")["toMonsterId"] = M + "NM15");
            yield return C(Path_, "EVO.BEA.03", "outcomes[0].monsterId", t =>
            {
                Evo(t, "EVO.BEA.03").Remove("toMonsterId");
                Evo(t, "EVO.BEA.03").Remove("weight");
                SetOutcomes(t, "EVO.BEA.03", Outcomes(("NM14", 50), ("NM15", 50)));
            });
            yield return C(Path_, "EVO.BEA.01", "fromMonsterId", t => Evo(t, "EVO.BEA.01")["fromMonsterId"] = M + "EV02");
            yield return C(Path_, "EVO.BEA.04", "toMonsterId", t => Evo(t, "EVO.BEA.04")["toMonsterId"] = "RD15_M_ELE_FS01");
            yield return C(Path_, "EVO.BEA.01", "kind", t => Evo(t, "EVO.BEA.01")["kind"] = "Fusion");
            // D-3 requiredRounds·requiresActivation
            yield return C(Path_, "EVO.BEA.01", "requiredRounds", t => Evo(t, "EVO.BEA.01")["requiredRounds"] = 3);
            yield return C(Path_, "EVO.BEA.01", "requiredRounds", t => Evo(t, "EVO.BEA.01")["requiredRounds"] = 0);
            yield return C(Path_, "EVO.BEA.02", "requiredRounds", t => Evo(t, "EVO.BEA.02").Remove("requiredRounds"));
            yield return C(Path_, "EVO.BEA.05", "requiresActivation", t => Evo(t, "EVO.BEA.05")["requiresActivation"] = true);
            yield return C(Path_, "EVO.BEA.00", "requiresActivation", t => Evo(t, "EVO.BEA.00").Remove("requiresActivation"));
            yield return C(Path_, "EVO.BEA.06", "requiresActivation", t => Evo(t, "EVO.BEA.06")["requiresActivation"] = "false");
            // FIX-06 중복 경로·결과 누락
            yield return C(Path_, "EVO.BEA.03", "id", t => t["EvolutionPathDef"].Remove(Evo(t, "EVO.BEA.03")));
            yield return C(Path_, "EVO.BEA.02", "toMonsterId", t => Evo(t, "EVO.BEA.02")["toMonsterId"] = M + "EV01");
            yield return C(Path_, "EVO.BEA.04", "fromMonsterId", t => Evo(t, "EVO.BEA.04")["fromMonsterId"] = M + "NM12");
            // FIX-06 Evolution 몬스터 카드·풀 참조 (cards-bea.xlsx 변형: staging 전용, 전체 카탈로그는 FullCatalog_RejectsEvolutionMonsterCard)
            yield return new Case { Table = SchemaTableNames.CardDef, Id = "RD15_C_BEA_NM10", Field = "monsterId", Full = false,
                Cards = t => Row(t, "CardDef", "RD15_C_BEA_NM10")["monsterId"] = M + "EV01" };
            yield return new Case { Table = SchemaTableNames.PoolDef, Id = "POOL.CLASS.BEA", Field = "entries", Full = false,
                Cards = t => Row(t, "PoolDef", "POOL.CLASS.BEA")["entries"] = ((IEnumerable)Row(t, "PoolDef", "POOL.CLASS.BEA")["entries"]).Cast<object>().Concat(new object[] { M + "EV01" }).ToList() };
            // FIX-06 SEED 경로 오연결
            yield return new Case { Table = Effect, Id = "EFF.BEA.SEED", Field = "branches[0].steps[0].pathId", Classes = SeedPath("EVO.BEA.01") };
            yield return C(Effect, "EFF.BEA.SEED", "branches[0].steps[0].pathId", t => Evo(t, "EVO.BEA.00")["requiresActivation"] = false);
            yield return C(Path_, "EVO.BEA.00", "fromMonsterId", t => Evo(t, "EVO.BEA.00")["fromMonsterId"] = M + "NM01");
            // D-4·FIX-03 공유 키·소유 몬스터·한도 교체
            yield return C(Effect, E + "TP01", "limitShareKey", t => { Eff(t, "TP01")["limitShareKey"] = K2; Eff(t, "TP02")["limitShareKey"] = K1; });
            yield return C(Effect, E + "TP02", "limitShareKey", t => Eff(t, "TP02")["limitShareKey"] = "LIMIT.MON.BEA.X");
            yield return C(Effect, E + "EV07.B", "limitShareKey", t => Eff(t, "EV07.B").Remove("limitShareKey"));
            yield return C(Effect, E + "NM09", "limitShareKey", t => Eff(t, "NM09")["limitShareKey"] = K3);
            yield return C(Effect, E + "EV06", "entityCombatLimit", t => Eff(t, "EV06")["entityCombatLimit"] = 2);
            yield return C(Effect, E + "TP02", "entityCombatLimit", t => Eff(t, "TP02")["entityCombatLimit"] = 3);
            yield return C(Effect, E + "EV07.B", "limitCount", t => Eff(t, "EV07.B")["limitCount"] = 2);
            Action<Dictionary<string, List<Dictionary<string, object>>>> moveOwner = t => { Mon(t, "TP01")["effectId"] = E + "NM14"; Mon(t, "NM14")["effectId"] = E + "TP01"; };
            yield return C(Ally, M + "TP01", "effectId", moveOwner);
            yield return C(Effect, E + "EV05", "limitShareKey", moveOwner);
            // D-5·FIX-04 F18 다른 패밀리·형태 우회
            yield return C(Effect, E + "TP01", "kind", t => { Eff(t, "TP01")["kind"] = "Shield"; Eff(t, "TP01")["applicationMode"] = "Grant"; Eff(t, "TP01")["amount"] = 3; });
            yield return C(Effect, E + "TP01", "branches", t => SetF18(t, "TP01", 3, j => j.Replace("EvolvedAllyBundle\",", "FusionResultBundle\",\"limit\":\"OncePerEntity\",")));
            yield return C(Effect, E + "TP01", "branches", t => SetF18(t, "TP01", 3, j => j.Replace("EvolvedAllyBundle", "SelectedEvolvedAlly")));
            yield return C(Effect, E + "TP01", "branches[0]", t => SetF18(t, "TP01", 3, j => j.Replace("\"when\":{},", "\"when\":{},\"limit\":\"OncePerEntity\",")));
            Action<Dictionary<string, List<Dictionary<string, object>>>> split = t =>
            {
                var tp = Eff(t, "TP01");
                tp.Clear();
                foreach (var kv in new Dictionary<string, object>(Grant("Shield", 3, "OtherAllyEvolved", "EvolvedAlly", Life, entity: 3, rule: ShieldRule, key: K1))
                         { ["id"] = E + "TP01", ["displayName"] = "숲의 군주" })
                    tp[kv.Key] = kv.Value;
                t["EffectDef"].Add(new Dictionary<string, object>(Grant("AllyAtkAdd", 2, "OtherAllyEvolved", "EvolvedAlly", entity: 3, rule: Atk, key: K1))
                    { ["id"] = E + "TP01.B", ["displayName"] = "숲의 군주 ATK" });
                Mon(t, "TP01").Remove("effectId");
                Mon(t, "TP01")["effectIds"] = new List<object> { E + "TP01", E + "TP01.B" };
            };
            yield return C(Effect, E + "TP01", "kind", split);
            yield return C(Effect, E + "TP01.B", "limitShareKey", split);
            // D-5 F18 수치·순서·발동 조건
            yield return C(Effect, E + "EV05", "branches[0].steps", t => SetF18(t, "EV05", 5, j =>
                "[{\"target\":\"EvolvedAllyBundle\",\"when\":{},\"steps\":[{\"op\":\"Shield\",\"to\":\"EvolvedAlly\",\"amount\":5}," +
                "{\"op\":\"AllyAtkAdd\",\"to\":\"EvolvedAlly\",\"amount\":2,\"duration\":\"EntityOrBattleEnd\"}]}]"));
            yield return C(Effect, E + "EV05", "branches[0].steps[1].amount", t => SetF18(t, "EV05", 3, j => j));
            yield return C(Effect, E + "EV05", "branches[0].steps[0].amount", t => SetF18(t, "EV05", 5, j => j.Replace("\"amount\":2", "\"amount\":3")));
            yield return C(Effect, E + "EV05", "branches[0].steps[0].duration", t => SetF18(t, "EV05", 5, j => j.Replace("EntityOrBattleEnd", "RoundEnd")));
            yield return C(Effect, E + "EV05", "branches[0].steps[1].to", t => SetF18(t, "EV05", 5, j => j.Replace("\"to\":\"EvolvedAlly\",\"amount\":5", "\"to\":\"Self\",\"amount\":5")));
            yield return C(Effect, E + "EV05", "triggerEvent", t => Eff(t, "EV05")["triggerEvent"] = "FusionResultPlaced");
            yield return C(Effect, E + "EV05", "targetScope", t => Eff(t, "EV05")["targetScope"] = "Self");
            yield return C(Effect, E + "EV05", "entityCombatLimit", t => Eff(t, "EV05")["entityCombatLimit"] = 2);
            yield return C(Effect, E + "EV05", "successRule", t => Eff(t, "EV05")["successRule"] = ShieldRule);
            // FIX-05 공식 도발·ExtraAttack·특성 목록
            yield return C(Ally, M + "NM08", "taunt", t => Mon(t, "NM08").Remove("taunt"));
            yield return C(Ally, M + "NM01", "taunt", t => Mon(t, "NM01")["taunt"] = "Defensive");
            yield return C(Ally, M + "EV07", "kind", t => Mon(t, "EV07")["kind"] = "Normal");
            yield return C(Ally, M + "TP03", "effectIds", t => Mon(t, "TP03")["effectIds"] = new List<object> { E + "TP03.B", E + "TP03.A" });
            yield return C(Ally, M + "SM01", "effectId", t => Mon(t, "SM01")["effectId"] = E + "NM06");
            yield return C(Effect, E + "EV04", "limitCount", t => Eff(t, "EV04")["limitCount"] = 2);
            yield return C(Effect, E + "EV04", "triggerEvent", t => Eff(t, "EV04")["triggerEvent"] = "OnAttack");
            yield return C(Effect, E + "NM07", "sourceFilter", t => Eff(t, "NM07")["sourceFilter"] = Life);
            yield return C(Effect, E + "NM15", "targetScope", t => Eff(t, "NM15")["targetScope"] = "OtherAllyOne");
            yield return C(Effect, E + "NM05", "amount", t => Eff(t, "NM05")["amount"] = 2);
            yield return C(Effect, E + "NM06", "limitScope", t => { Eff(t, "NM06")["limitScope"] = "Round"; Eff(t, "NM06")["limitCount"] = 1; });
            yield return C(Effect, E + "NM99", "id", t => t["EffectDef"].Add(new Dictionary<string, object>(Eff(t, "NM06")) { ["id"] = E + "NM99" }));
            // 다른 클래스 및 잘못된 효과 참조
            yield return C(Ally, M + "NM05", "effectId", t => Mon(t, "NM05")["classId"] = "CLASS.ELE");
            foreach (string code in new[] { "TP01", "TP02", "TP03.B" })
                yield return new Case { Table = SchemaTableNames.CardDef, Id = "RD15_C_BEA_SK01", Field = "effectId", Full = false,
                    Cards = t => Row(t, "CardDef", "RD15_C_BEA_SK01")["effectId"] = E + code };
        }

        private static IReadOnlyList<DataValidationError> StagingErrors(Case c) =>
            CatalogStagingValidator.Validate(new[] { Document(Monsters, c.Monsters), Document(Cards, c.Cards), Document(Classes, c.Classes) }, Registry()).Errors;

        private static bool Hit(IEnumerable<DataValidationError> errors, Case c) =>
            errors.Any(e => e.Table == c.Table && e.RecordId == c.Id && e.Field.StartsWith(c.Field, StringComparison.Ordinal));

        [Test]
        public void Staging_RejectsMutationTable()
        {
            var cases = Cases().ToList();
            Assert.AreEqual(73, cases.Count);
            var misses = cases.Select(c => (c, errors: StagingErrors(c))).Where(x => !Hit(x.errors, x.c))
                .Select(x => x.c + " <- " + Dump(x.errors)).ToArray();
            CollectionAssert.IsEmpty(misses);
        }

        [Test]
        public void Staging_RejectsMonsterOnlyEffectsFromRelicsAndNodes()
        {
            foreach (string code in new[] { "TP01", "TP02", "EV04" }) // F18, limitShareKey, ExtraAttack
            {
                foreach (var (file, table, id) in new[] { ("relics.xlsx", "RelicDef", "RD17-N01"), ("statuses-buffs.xlsx", "NodeBuffDef", "NB.ALLY_ATK") })
                {
                    var docs = new[] { Monsters, Cards, Classes, "relics.xlsx", "statuses-buffs.xlsx" }.Select(f => Document(f, t =>
                    {
                        if (f == "relics.xlsx") NormalizeIntArrays(t);
                        if (f == file) Row(t, table, id)["effectId"] = E + code;
                    })).ToArray();
                    var errors = CatalogStagingValidator.Validate(docs, Registry()).Errors;
                    Assert.IsTrue(errors.Any(e => e.Table == table && e.RecordId == id && e.Field == "effectId" && e.Reason.Contains("몬스터 특성 전용")),
                        $"{table}/{id} {code}: " + Dump(errors));
                }
            }
        }

        private static void NormalizeIntArrays(Dictionary<string, List<Dictionary<string, object>>> t)
        {
            foreach (var row in t.Values.SelectMany(rows => rows))
                foreach (string key in row.Keys.ToList())
                    if (row[key] is IList<object> list && list.Count > 0 && list.All(v => v is string s && int.TryParse(s, out _)))
                        row[key] = list.Select(v => (object)(double)int.Parse((string)v)).ToList();
        }

        // ---------- 전체 카탈로그 (GameDataLoader.ValidateSchema): staging과 같은 판정 ----------

        private static object FullValue(object value, bool nested)
        {
            switch (value)
            {
                case int i: return (double)i;
                case long l: return (double)l;
                case string _:
                case bool _:
                case null: return value;
                case IReadOnlyDictionary<string, object> d when nested:
                    return d.ToDictionary(kv => kv.Key, kv => FullValue(kv.Value, true), StringComparer.Ordinal);
                case IDictionary<string, object> d when nested:
                    return d.ToDictionary(kv => kv.Key, kv => FullValue(kv.Value, true), StringComparer.Ordinal);
                case IEnumerable e when nested: return e.Cast<object>().Select(v => FullValue(v, true)).ToList();
                default: return value;
            }
        }

        // 전체 카탈로그 JSON 읽기: EffectDef 이외 시트의 중첩 숫자는 double, EffectDef(branches)는 정확한 정수, 최상위 숫자는 double이다.
        private static DataRow ToFullRow(string table, Dictionary<string, object> row) =>
            new DataRow(row.ToDictionary(kv => kv.Key, kv => table == "EffectDef" && kv.Key == "branches" ? kv.Value : FullValue(kv.Value, table != "EffectDef"),
                StringComparer.Ordinal));

        private static SchemaValidationResult ValidateFull(Case c = null)
        {
            var monsters = Raw(Monsters);
            var classes = Raw(Classes);
            c?.Monsters?.Invoke(monsters);
            c?.Classes?.Invoke(classes);
            var tables = DataSchemaValidationTests.BuildValidFullCatalogRows();
            foreach (var kv in monsters)
                tables[kv.Key].AddRange(kv.Value.Select(r => ToFullRow(kv.Key, r)));
            tables[SchemaTableNames.EffectDef].Add(ToFullRow("EffectDef", Row(classes, "EffectDef", Seed)));
            // 고정물의 상태 ID는 ST.*이다. 공식 BEA 특성 Poison(STATUS_POISON) 참조를 해소하도록 상태 행을 더한다.
            tables[SchemaTableNames.StatusDef].Add(new DataRow(new Dictionary<string, object>(StringComparer.Ordinal)
                { ["id"] = "STATUS_POISON", ["displayName"] = "Poison", ["kind"] = "Poison", ["maxStacks"] = 20.0 }));
            var sheets = DataSchemaValidationTests.Sheets(tables);
            return GameDataLoader.ValidateSchema(new GameData(sheets), SchemaValidationOptions.StructuralOnly);
        }

        private static bool IsBeaRelated(DataValidationError e) =>
            e.RecordId.StartsWith(M, StringComparison.Ordinal) || e.RecordId.StartsWith(E, StringComparison.Ordinal) ||
            e.RecordId.StartsWith("EVO.BEA.", StringComparison.Ordinal) || e.RecordId == Seed ||
            e.ActualOrTargetValue.StartsWith(M, StringComparison.Ordinal) || e.ActualOrTargetValue.StartsWith(E, StringComparison.Ordinal) ||
            e.Table == SchemaTableNames.EvolutionPathDef;

        [Test]
        public void FullCatalog_AcceptsOfficialBeaRows()
        {
            var result = ValidateFull();
            CollectionAssert.IsEmpty(result.Errors.Where(IsBeaRelated).Select(e => e.ToString()));
        }

        [Test]
        public void FullCatalog_RejectsLikeStaging()
        {
            var cases = Cases().Where(c => c.Full).ToList();
            Assert.AreEqual(68, cases.Count);
            var misses = cases.Select(c => (c, errors: ValidateFull(c).Errors)).Where(x => !Hit(x.errors, x.c))
                .Select(x => x.c + " <- " + Dump(x.errors.Where(IsBeaRelated))).ToArray();
            CollectionAssert.IsEmpty(misses);
        }

        [Test]
        public void FullCatalog_RejectsEvolutionMonsterCard()
        {
            // 고정물 RD15_C_M003은 CLASS.BEA 몬스터 카드다. cards-bea.xlsx 변형과 같은 판정을 전체 카탈로그에서 확인한다.
            var monsters = Raw(Monsters);
            var tables = DataSchemaValidationTests.BuildValidFullCatalogRows();
            foreach (var kv in monsters)
                tables[kv.Key].AddRange(kv.Value.Select(r => ToFullRow(kv.Key, r)));
            tables[SchemaTableNames.StatusDef].Add(new DataRow(new Dictionary<string, object>(StringComparer.Ordinal)
                { ["id"] = "STATUS_POISON", ["displayName"] = "Poison", ["kind"] = "Poison", ["maxStacks"] = 20.0 }));
            var cards = tables[SchemaTableNames.CardDef];
            int index = cards.FindIndex(r => r.Str("id") == "RD15_C_M003");
            Assert.AreEqual("CLASS.BEA", cards[index].Str("classId"));
            var dict = cards[index].Columns.ToDictionary(col => col, col => { cards[index].TryGetRaw(col, out object v); return v; }, StringComparer.Ordinal);
            dict["monsterId"] = M + "EV01";
            cards[index] = new DataRow(dict);
            var result = GameDataLoader.ValidateSchema(new GameData(DataSchemaValidationTests.Sheets(tables)), SchemaValidationOptions.StructuralOnly);
            Assert.IsTrue(result.Errors.Any(e => e.Table == SchemaTableNames.CardDef && e.RecordId == "RD15_C_M003" && e.Field == "monsterId"
                                                 && e.ErrorKind == SchemaErrorKind.ReferenceKindMismatch), Dump(result.Errors.Where(IsBeaRelated)));
        }
    }
}
