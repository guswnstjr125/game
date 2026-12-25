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
    /// IMP-040B (#197) ELE 몬스터·융합 staging 계약과 RD-18 §5·§6.3·§6.5·§16.2 (D1~D6, FIX-01~06) 데이터 계약.
    /// 기대값은 RD-18 부록 §2·§6(ID·이름·유형·HP/ATK/DEF·레시피)과 RD-15 R3-C(원소·도발·특성 조건·수치·한도)에서 가져온다.
    /// 거부 사례 표는 tools/test_check_catalog_staging_ele_monsters.py와 같다 (C#·Python 검증 결과 일치).
    /// 데이터 표현만 검증한다. 추가 공격 부여·순차 피해·결과 강화·원본 카드 한도 저장 같은 런타임 실행은 검증하지 않는다 (RD-18 §6.5 책임).
    /// </summary>
    [Category("IMP_040B")]
    public class Imp040bEleMonsterFusionDataContractTests
    {
        private const string M = "RD15_M_ELE_";
        private const string E = "EFF.MON.ELE.";
        private const string Monsters = "monsters-ele.xlsx";
        private const string Cards = "cards-ele.xlsx";
        private const string Classes = "classes.xlsx";

        // D1 (FIX-01) RD-15 R3-C 일반 몬스터 15종 원소, D2 도발
        private static readonly Dictionary<string, string> Elements = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["NM01"] = "Fire", ["NM02"] = "Wind", ["NM03"] = "Earth", ["NM04"] = "Earth", ["NM05"] = "Fire",
            ["NM06"] = "Water", ["NM07"] = "Wind", ["NM08"] = "Fire", ["NM09"] = "Fire", ["NM10"] = "Fire",
            ["NM11"] = "Fire", ["NM12"] = "Fire", ["NM13"] = "Fire", ["NM14"] = "Earth", ["NM15"] = "Wind",
        };
        private static readonly string[] Taunts = { "FS02", "FS05", "NM14" };

        private static readonly string[] EffectOrder =
        {
            "NM05", "NM06", "NM07", "NM08", "NM09", "NM10", "NM11", "NM12", "NM13", "NM15", "TP01.A", "TP01.B",
            "TP02.A", "TP02.B", "TP03.A", "TP03.B", "FS01.A", "FS01.B", "FS02", "FS03", "FS04", "FS05", "FS06", "FS07"
        };

        private static readonly Dictionary<string, object> MonsterTraits = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["NM05"] = "NM05", ["NM06"] = "NM06", ["NM07"] = "NM07", ["NM08"] = "NM08", ["NM09"] = "NM09", ["NM10"] = "NM10",
            ["NM11"] = "NM11", ["NM12"] = "NM12", ["NM13"] = "NM13", ["NM15"] = "NM15",
            ["TP01"] = new[] { "TP01.A", "TP01.B" }, ["TP02"] = new[] { "TP02.A", "TP02.B" }, ["TP03"] = new[] { "TP03.A", "TP03.B" },
            ["FS01"] = new[] { "FS01.A", "FS01.B" }, ["FS02"] = "FS02", ["FS03"] = "FS03", ["FS04"] = "FS04", ["FS05"] = "FS05",
            ["FS06"] = "FS06", ["FS07"] = "FS07",
        };

        private const string Burn = "STATUS_BURN";
        private const string Life = "ShieldAbsorbAndExpire";

        private static Dictionary<string, object> Spec(params (string key, object value)[] pairs) =>
            pairs.Where(p => p.value != null).ToDictionary(p => p.key, p => p.value, StringComparer.Ordinal);

        private static Dictionary<string, object> BurnSpec(int amount, string trig, string scope, string src = null, string scopeLimit = null,
            int? count = null, string rule = null, int? original = null) =>
            Spec(("kind", "ApplyStatus"), ("amount", amount), ("triggerEvent", trig), ("targetScope", scope), ("sourceFilter", src),
                ("statusId", Burn), ("limitScope", scopeLimit), ("limitCount", count), ("originalCardCombatLimit", original), ("successRule", rule));

        private static Dictionary<string, object> ShieldSpec(int amount, string trig, string scope, string src = Life, string scopeLimit = null,
            int? count = null, string rule = null, int? entity = null, int? original = null) =>
            Spec(("kind", "Shield"), ("amount", amount), ("triggerEvent", trig), ("targetScope", scope), ("sourceFilter", src),
                ("limitScope", scopeLimit), ("limitCount", count), ("entityCombatLimit", entity), ("originalCardCombatLimit", original), ("successRule", rule));

        // 기존 계약 19종 + 신규 단일 특성 3종 (FS03 ExtraAttack, TP02.A·B originalCardCombatLimit). F14·F15는 Composite 표에서 따로 본다.
        private static readonly Dictionary<string, Dictionary<string, object>> SingleEffects = new Dictionary<string, Dictionary<string, object>>(StringComparer.Ordinal)
        {
            ["NM05"] = BurnSpec(1, "OnAttack", "DirectAttackTarget"),
            ["NM06"] = ShieldSpec(2, "OnSummon", "Self"),
            ["NM07"] = Spec(("kind", "ApplyStatus"), ("amount", 1), ("triggerEvent", "OnSummon"), ("targetScope", "EnemyOne"), ("statusId", "STATUS_WEAK")),
            ["NM08"] = BurnSpec(2, "AfterDirectAttack", "DirectAttackTarget", "SurvivingTargetOnly", "Round", 1, "ActualBurnGainAtLeastOne"),
            ["NM09"] = BurnSpec(2, "OnDeath", "EarliestAppearedEnemy"),
            ["NM10"] = BurnSpec(1, "OnSummon", "EnemyOne"),
            ["NM11"] = ShieldSpec(3, "OnSummon", "Self", "AnyEnemyHasBurn"),
            ["NM12"] = ShieldSpec(3, "OnSummon", "OtherAllyOne"),
            ["NM13"] = BurnSpec(2, "OnSummon", "EnemyOne"),
            ["NM15"] = ShieldSpec(3, "FusionResultPlaced", "PlacedFusionResult", Life, "Round", 1, "ActualShieldGainAtLeastOne"),
            ["TP01.A"] = BurnSpec(3, "OnSummon", "AllEnemyMonsters"),
            ["TP01.B"] = BurnSpec(2, "FusionResultPlaced", "AllEnemyMonsters", null, "Round", 1, "ActualBurnGainAtLeastOne"),
            ["TP02.A"] = BurnSpec(3, "AfterDirectAttackReceived", "DirectAttacker", "SurvivingSelfAndAttacker", "Round", 2, "ActualBurnGainAtLeastOne", 3),
            ["TP02.B"] = ShieldSpec(4, "PlayerTurnStart", "Self", Life, null, null, "ActualShieldGainAtLeastOne", null, 3),
            ["TP03.A"] = ShieldSpec(5, "OnSummon", "Self"),
            ["FS01.A"] = BurnSpec(3, "OnSummon", "EnemyOne"),
            ["FS01.B"] = BurnSpec(1, "AfterDirectAttack", "DirectAttackTarget", "SurvivingTargetOnly", "Round", 1, "ActualBurnGainAtLeastOne"),
            ["FS02"] = ShieldSpec(5, "OnSummon", "Self"),
            ["FS03"] = Spec(("kind", "ExtraAttack"), ("amount", 1), ("triggerEvent", "OnKill"), ("targetScope", "Self"), ("sourceFilter", "OwnDirectAttackDamage"),
                ("limitScope", "Round"), ("limitCount", 1), ("successRule", "ExtraAttackGranted")),
            ["FS04"] = BurnSpec(2, "AfterDirectAttackReceived", "DirectAttacker", "SurvivingSelfAndAttacker", "Round", 2, "ActualBurnGainAtLeastOne"),
            ["FS05"] = ShieldSpec(3, "PlayerTurnStart", "Self", Life, null, null, "ActualShieldGainAtLeastOne", 3),
            ["FS06"] = ShieldSpec(3, "OnSummon", "AllOtherAllyMonsters"),
        };

        // D4 F14 · D6 F15 승인 JSON (EXEC-02 원문)
        private const string Fs07Json =
            "{\"id\":\"EFF.MON.ELE.FS07\",\"displayName\":\"분출하는 화령\",\"kind\":\"Composite\",\"triggerEvent\":\"OnSummon\",\"targetScope\":\"EnemyOne\"," +
            "\"branches\":[{\"target\":\"MonsterSummonSequence\",\"when\":{},\"steps\":[{\"op\":\"Damage\",\"to\":\"SelectedEnemy\",\"amount\":6,\"mode\":\"SkillDamageFormula\"}," +
            "{\"op\":\"ApplyStatus\",\"to\":\"SelectedEnemy\",\"statusId\":\"STATUS_BURN\",\"amount\":3,\"after\":\"Survived\"}]}]}";
        private const string Tp03bJson =
            "{\"id\":\"EFF.MON.ELE.TP03.B\",\"displayName\":\"흑요석 골렘 결과 강화\",\"kind\":\"Composite\",\"triggerEvent\":\"FusionResultPlaced\"," +
            "\"targetScope\":\"PlacedFusionResult\",\"entityCombatLimit\":2,\"successRule\":\"BundleTargetBuffed\",\"branches\":[{\"target\":\"FusionResultBundle\",\"when\":{}," +
            "\"limit\":\"OncePerEntity\",\"steps\":[{\"op\":\"MaxHpAdd\",\"to\":\"PlacedFusionResult\",\"amount\":3,\"duration\":\"EntityOrBattleEnd\"}," +
            "{\"op\":\"AllyAtkAdd\",\"to\":\"PlacedFusionResult\",\"amount\":2,\"duration\":\"EntityOrBattleEnd\"},{\"op\":\"Shield\",\"to\":\"PlacedFusionResult\",\"amount\":5}]}]}";

        private static readonly string[] EffectFields =
        {
            "kind", "amount", "triggerEvent", "targetScope", "sourceFilter", "statusId", "tokenId", "amountPerSacrifice",
            "limitScope", "limitCount", "entityCombatLimit", "originalCardCombatLimit", "successRule"
        };

        private static readonly string[] Materials = { "NM01", "NM03", "NM04", "NM05", "NM06", "NM08", "NM09", "NM10", "NM11", "NM12", "NM13", "NM14" };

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

        private static CatalogStagingDocument Document(string file, Action<Dictionary<string, List<Dictionary<string, object>>>> edit = null)
        {
            var sheets = Raw(file);
            edit?.Invoke(sheets);
            var tables = new Dictionary<string, IReadOnlyList<DataRow>>(StringComparer.Ordinal);
            foreach (var kv in sheets)
                tables[kv.Key] = kv.Value.Select(r => new DataRow(new Dictionary<string, object>(r, StringComparer.Ordinal))).ToArray();
            return new CatalogStagingDocument(file, tables);
        }

        private static string AppendixPath() => Path.Combine(RepoRoot(), "docs", "redesign", "RD-18_부록_콘텐츠_ID_등록표.md");

        private static IReadOnlyDictionary<string, StaticContentKind> Registry() => Imp039bEleCardDataContractTests.OfficialRegistry();

        private static Dictionary<string, Dictionary<string, object>> ById(List<Dictionary<string, object>> rows) =>
            rows.ToDictionary(r => (string)r["id"], StringComparer.Ordinal);

        private static object Norm(object value) => value is double d ? (object)(int)d : value;

        private static Dictionary<string, object> Row(Dictionary<string, List<Dictionary<string, object>>> t, string table, string id) =>
            t[table].First(r => (string)r["id"] == id);

        private static Dictionary<string, object> MonsterRow(Dictionary<string, List<Dictionary<string, object>>> t, string code) => Row(t, "AllyMonsterDef", M + code);
        private static Dictionary<string, object> EffectRow(Dictionary<string, List<Dictionary<string, object>>> t, string code) => Row(t, "EffectDef", E + code);
        private static Dictionary<string, object> RecipeRow(Dictionary<string, List<Dictionary<string, object>>> t, string id) => Row(t, "FusionRecipeDef", id);

        private static void SetBranches(Dictionary<string, List<Dictionary<string, object>>> t, string code, string effectJson)
        {
            var parsed = (IReadOnlyDictionary<string, object>)Json.ParseExactIntegers(effectJson);
            EffectRow(t, code)["branches"] = parsed["branches"];
        }

        private static string Dump(IEnumerable<DataValidationError> errors) => string.Join(" | ", errors.Select(e => e.ToString()));

        private static IReadOnlyList<DataValidationError> ErrorsFor(
            Action<Dictionary<string, List<Dictionary<string, object>>>> monsters = null,
            Action<Dictionary<string, List<Dictionary<string, object>>>> cards = null)
        {
            var result = CatalogStagingValidator.Validate(new[] { Document(Monsters, monsters), Document(Cards, cards), Document(Classes) }, Registry());
            Assert.IsFalse(result.IsValid, "변형 데이터가 통과했습니다");
            return result.Errors;
        }

        private static void AssertRejects(string recordId, string field,
            Action<Dictionary<string, List<Dictionary<string, object>>>> monsters = null,
            Action<Dictionary<string, List<Dictionary<string, object>>>> cards = null)
        {
            var errors = ErrorsFor(monsters, cards);
            Assert.IsTrue(errors.Any(e => e.RecordId == recordId && e.Field.StartsWith(field, StringComparison.Ordinal)),
                $"{recordId}.{field} 오류가 없습니다: " + Dump(errors));
        }

        // ---------- 공식 자료 대조 (T01·T14) ----------

        [Test]
        public void Workbook_HasApprovedTablesAndCounts()
        {
            var t = Raw(Monsters);
            CollectionAssert.AreEqual(new[] { "AllyMonsterDef", "FusionRecipeDef", "EffectDef" }, t.Keys.ToArray());
            Assert.AreEqual(26, t["AllyMonsterDef"].Count);
            Assert.AreEqual(7, t["FusionRecipeDef"].Count);
            Assert.AreEqual(24, t["EffectDef"].Count);
        }

        [Test]
        public void MonsterRows_MatchAppendixStatsAndKinds()
        {
            var official = new List<(string id, string name, string type, int hp, int atk, int def)>();
            string section = "";
            foreach (string raw in File.ReadAllLines(AppendixPath()))
            {
                if (raw.StartsWith("## ", StringComparison.Ordinal)) { section = raw; continue; }
                if (!section.StartsWith("## 2.", StringComparison.Ordinal) || !raw.StartsWith("| `" + M, StringComparison.Ordinal)) continue;
                string[] c = raw.Trim().Trim('|').Split('|').Select(x => x.Trim()).ToArray();
                official.Add((c[0].Trim('`'), c[1], c[3], int.Parse(c[4], CultureInfo.InvariantCulture),
                    int.Parse(c[5], CultureInfo.InvariantCulture), int.Parse(c[6], CultureInfo.InvariantCulture)));
            }
            var rows = Raw(Monsters)["AllyMonsterDef"];
            CollectionAssert.AreEqual(official.Select(o => o.id).ToArray(), rows.Select(r => (string)r["id"]).ToArray());
            foreach (var (o, row) in official.Zip(rows, (o, r) => (o, r)))
            {
                Assert.AreEqual(o.name, row["displayName"], o.id);
                Assert.AreEqual(o.type == "융합 결과" ? "Fusion" : "Normal", row["kind"], o.id);
                Assert.AreEqual("CLASS.ELE", row["classId"], o.id);
                Assert.AreEqual((o.hp, o.atk, o.def), ((int)Norm(row["hp"]), (int)Norm(row["atk"]), (int)Norm(row["def"])), o.id);
            }
            var counts = official.GroupBy(o => o.type).ToDictionary(g => g.Key, g => g.Count());
            CollectionAssert.AreEquivalent(new Dictionary<string, int> { ["시작"] = 1, ["일반"] = 15, ["TOP"] = 3, ["융합 결과"] = 7 }, counts);
        }

        [Test]
        public void ElementsAndTaunts_MatchRd15()
        {
            var rows = ById(Raw(Monsters)["AllyMonsterDef"]);
            CollectionAssert.AreEquivalent(Elements, rows.Where(kv => kv.Value.ContainsKey("element"))
                .ToDictionary(kv => kv.Key.Substring(M.Length), kv => (string)kv.Value["element"]));
            CollectionAssert.AreEquivalent(Taunts, rows.Where(kv => kv.Value.ContainsKey("taunt")).Select(kv => kv.Key.Substring(M.Length)));
            Assert.IsTrue(rows.Values.Where(r => r.ContainsKey("taunt")).All(r => (string)r["taunt"] == "Defensive"));
        }

        [Test]
        public void MonsterTraitReferences_MatchContract()
        {
            foreach (var kv in ById(Raw(Monsters)["AllyMonsterDef"]))
            {
                string code = kv.Key.Substring(M.Length);
                MonsterTraits.TryGetValue(code, out object expected);
                if (expected == null)
                    Assert.IsFalse(kv.Value.ContainsKey("effectId") || kv.Value.ContainsKey("effectIds"), code);
                else if (expected is string single)
                {
                    Assert.AreEqual(E + single, kv.Value["effectId"], code);
                    Assert.IsFalse(kv.Value.ContainsKey("effectIds"), code);
                }
                else
                {
                    CollectionAssert.AreEqual(((string[])expected).Select(x => E + x).ToArray(),
                        ((IReadOnlyList<object>)kv.Value["effectIds"]).Cast<string>().ToArray(), code);
                    Assert.IsFalse(kv.Value.ContainsKey("effectId"), code);
                }
            }
        }

        [Test]
        public void EffectRows_MatchContract()
        {
            var t = Raw(Monsters);
            CollectionAssert.AreEqual(EffectOrder.Select(c => E + c).ToArray(), t["EffectDef"].Select(r => (string)r["id"]).ToArray());
            Assert.AreEqual(22, SingleEffects.Count);
            foreach (var kv in SingleEffects)
            {
                var row = EffectRow(t, kv.Key);
                Assert.AreEqual("Grant", row["applicationMode"], kv.Key);
                foreach (string field in EffectFields)
                    Assert.AreEqual(kv.Value.TryGetValue(field, out object v) ? v : null, row.TryGetValue(field, out object a) ? Norm(a) : null, $"{kv.Key}.{field}");
            }
            foreach (var (code, json) in new[] { ("FS07", Fs07Json), ("TP03.B", Tp03bJson) })
            {
                var expected = (IReadOnlyDictionary<string, object>)Json.ParseExactIntegers(json);
                var row = EffectRow(t, code);
                CollectionAssert.AreEquivalent(expected.Keys.Where(k => k != "displayName"), row.Keys.Where(k => k != "displayName"), code);
                foreach (var pair in expected.Where(p => p.Key != "branches" && p.Key != "displayName"))
                    Assert.AreEqual(Convert.ToString(pair.Value, CultureInfo.InvariantCulture), Convert.ToString(Norm(row[pair.Key]), CultureInfo.InvariantCulture), $"{code}.{pair.Key}");
                Assert.AreEqual(Canonical(expected["branches"]), Canonical(row["branches"]), code);
            }
        }

        private static string Canonical(object value)
        {
            switch (value)
            {
                case IReadOnlyDictionary<string, object> map:
                    return "{" + string.Join(",", map.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => k.Key + ":" + Canonical(k.Value))) + "}";
                case IReadOnlyList<object> list: return "[" + string.Join(",", list.Select(Canonical)) + "]";
                case double d: return ((long)d).ToString(CultureInfo.InvariantCulture);
                default: return Convert.ToString(value, CultureInfo.InvariantCulture);
            }
        }

        [Test]
        public void Recipes_MatchAppendixAndNeverUseFusionResultsAsMaterials()
        {
            var official = new Dictionary<string, (string, string, string)>(StringComparer.Ordinal);
            foreach (string raw in File.ReadAllLines(AppendixPath()))
            {
                if (!raw.StartsWith("| `FUS.ELE.", StringComparison.Ordinal)) continue;
                string[] c = raw.Trim().Trim('|').Split('|').Select(x => x.Trim()).ToArray();
                string[] ab = c[2].Split('+').Select(x => x.Trim().Trim('`')).ToArray();
                official[c[0].Trim('`')] = (ab[0], ab[1], c[3].Split(' ')[0].Trim('`'));
            }
            var t = Raw(Monsters);
            var monsters = ById(t["AllyMonsterDef"]);
            var actual = t["FusionRecipeDef"].ToDictionary(r => (string)r["id"], r => ((string)r["materialAId"], (string)r["materialBId"], (string)r["resultMonsterId"]), StringComparer.Ordinal);
            CollectionAssert.AreEquivalent(official, actual);
            var materials = new HashSet<string>(StringComparer.Ordinal);
            foreach (var r in t["FusionRecipeDef"])
            {
                Assert.AreEqual("Recipe", r["kind"]);
                Assert.AreNotEqual(r["materialAId"], r["materialBId"]);
                Assert.AreEqual("Fusion", monsters[(string)r["resultMonsterId"]]["kind"]);
                materials.Add((string)r["materialAId"]);
                materials.Add((string)r["materialBId"]);
            }
            Assert.IsTrue(materials.All(m => (string)monsters[m]["kind"] == "Normal"));
            CollectionAssert.AreEquivalent(Materials.Select(x => M + x), materials);
        }

        // ---------- staging 결합과 PendingExternal (T04·T07) ----------

        [Test]
        public void Staging_CardsAndClassesWithMonsters_AreValidAndResolveImp039b()
        {
            var result = CatalogStagingValidator.Validate(new[] { Document(Monsters), Document(Cards), Document(Classes) }, Registry());
            Assert.IsTrue(result.IsValid, Dump(result.Errors));
            Assert.IsFalse(result.PendingExternalReferences.Any(p => p.OwnerDomain == Monsters));
        }

        [Test]
        public void Staging_FullCatalog_PendingFormula()
        {
            string dir = Path.Combine(RepoRoot(), "DarkLegion", "CatalogStaging");
            // relics.xlsx 결합은 Python 전체 staging 테스트가 맡는다 (이 공용 xlsx 읽기 도우미는 정수 배열을 문자열로 읽는다, IMP-040A 선례).
            var docs = Directory.GetFiles(dir, "*.xlsx").Select(Path.GetFileName).Where(f => f != "relics.xlsx")
                .OrderBy(f => f, StringComparer.Ordinal).Select(f => Document(f)).ToArray();
            var result = CatalogStagingValidator.Validate(docs, Registry());
            Assert.IsTrue(result.IsValid, Dump(result.Errors));
            // 전체 staging: IMP-039D 시점 20건에서 IMP-040D(monsters-hol.xlsx)로 HOL 몬스터 19건 전량 해소 → relics.xlsx의 CUR_001 1건만 남는다.
            // relics.xlsx 제외 조합이므로 잔여 보류는 0건이다. monsters-ele 보류는 0건이다.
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

        // ---------- 거부 사례 (Python EleMonsterMutationTests와 같은 표) ----------

        [Test]
        public void Rejects_D1_Element()
        {
            AssertRejects(M + "NM01", "element", monsters: t => MonsterRow(t, "NM01")["element"] = "Fire2");
            AssertRejects(M + "NM01", "element", monsters: t => MonsterRow(t, "NM01")["element"] = "None");
            AssertRejects(M + "NM01", "element", monsters: t => MonsterRow(t, "NM01").Remove("element"));
            AssertRejects(M + "NM02", "element", monsters: t => MonsterRow(t, "NM02")["element"] = "Fire");
            AssertRejects(M + "FS01", "element", monsters: t => MonsterRow(t, "FS01")["element"] = "Fire");
            AssertRejects(M + "TP01", "element", monsters: t => MonsterRow(t, "TP01")["element"] = "Fire");
            AssertRejects(M + "SM01", "element", monsters: t => MonsterRow(t, "SM01")["element"] = "Fire");
            AssertRejects(M + "NM01", "element", monsters: t => MonsterRow(t, "NM01")["kind"] = "Token");
        }

        [Test]
        public void Rejects_D1_ElementTransformFormMismatch()
        {
            var errors = ErrorsFor(monsters: t => MonsterRow(t, "NM06")["element"] = "Fire");
            Assert.IsTrue(errors.Any(e => e.RecordId == M + "NM06" && e.Field == "element" && e.Reason.Contains("Water")), Dump(errors));
        }

        [Test]
        public void Rejects_D2_Taunt()
        {
            AssertRejects(M + "NM14", "taunt", monsters: t => MonsterRow(t, "NM14")["taunt"] = "Offensive");
            AssertRejects(M + "NM14", "taunt", monsters: t => MonsterRow(t, "NM14")["taunt"] = true);
            AssertRejects(M + "NM14", "taunt", monsters: t => MonsterRow(t, "NM14").Remove("taunt"));
            AssertRejects(M + "NM01", "taunt", monsters: t => MonsterRow(t, "NM01")["taunt"] = "Defensive");
        }

        [Test]
        public void Rejects_D3_ExtraAttack()
        {
            string fs03 = E + "FS03";
            AssertRejects(fs03, "triggerEvent", monsters: t => EffectRow(t, "FS03")["triggerEvent"] = "OnAttack");
            AssertRejects(fs03, "sourceFilter", monsters: t => EffectRow(t, "FS03").Remove("sourceFilter"));
            AssertRejects(fs03, "targetScope", monsters: t => EffectRow(t, "FS03")["targetScope"] = "AllyOne");
            AssertRejects(fs03, "amount", monsters: t => EffectRow(t, "FS03")["amount"] = 0.0);
            AssertRejects(fs03, "limitCount", monsters: t => EffectRow(t, "FS03")["limitCount"] = 2.0);
            AssertRejects(fs03, "limitScope", monsters: t => EffectRow(t, "FS03")["limitScope"] = "Combat");
            AssertRejects(fs03, "successRule", monsters: t => EffectRow(t, "FS03")["successRule"] = "X");
            AssertRejects(fs03, "statusId", monsters: t => EffectRow(t, "FS03")["statusId"] = Burn);
        }

        [Test]
        public void Rejects_D4_F14()
        {
            string fs07 = E + "FS07";
            void Branches(string from, string to, string field) =>
                AssertRejects(fs07, field, monsters: t => SetBranches(t, "FS07", Fs07Json.Replace(from, to)));
            const string step0 = "{\"op\":\"Damage\",\"to\":\"SelectedEnemy\",\"amount\":6,\"mode\":\"SkillDamageFormula\"}";
            const string step1 = "{\"op\":\"ApplyStatus\",\"to\":\"SelectedEnemy\",\"statusId\":\"STATUS_BURN\",\"amount\":3,\"after\":\"Survived\"}";
            Branches(step1 + "]", step1 + ",{\"op\":\"Shield\",\"to\":\"SelectedEnemy\",\"amount\":1}]", "branches[0].steps");
            Branches(step0 + "," + step1, step1 + "," + step0, "branches[0].steps");
            Branches("\"to\":\"SelectedEnemy\",\"statusId\"", "\"to\":\"RemainingEnemyMonsters\",\"statusId\"", "branches[0].steps");
            Branches("\"after\":\"Survived\"", "\"after\":\"Killed\"", "branches[0].steps[1].after");
            Branches("\"mode\":\"SkillDamageFormula\"}", "\"mode\":\"SkillDamageFormula\",\"after\":\"Survived\"}", "branches[0].steps[0]");
            Branches("\"SkillDamageFormula\"", "\"FixedShieldable\"", "branches[0].steps[0].mode");
            Branches("\"amount\":6", "\"amount\":5", "branches[0].steps[0].amount");
            Branches("\"amount\":3", "\"amount\":2", "branches[0].steps[1].amount");
            Branches("\"when\":{}", "\"when\":{\"precondition\":\"LivingAllyFusionResult\"}", "branches[0].when");
            AssertRejects(fs07, "limitScope", monsters: t => { EffectRow(t, "FS07")["limitScope"] = "Round"; EffectRow(t, "FS07")["limitCount"] = 1.0; });
            AssertRejects(fs07, "triggerEvent", monsters: t => EffectRow(t, "FS07").Remove("triggerEvent"));
            AssertRejects(fs07, "targetScope", monsters: t => EffectRow(t, "FS07")["targetScope"] = "AllEnemyMonsters");
            AssertRejects(fs07, "branches", monsters: t =>
            {
                var branches = (IReadOnlyList<object>)((IReadOnlyDictionary<string, object>)Json.ParseExactIntegers(Fs07Json))["branches"];
                EffectRow(t, "FS07")["branches"] = new List<object> { branches[0], branches[0] };
            });
        }

        [Test]
        public void Rejects_D5_OriginalCardCombatLimit()
        {
            string a = E + "TP02.A", b = E + "TP02.B";
            AssertRejects(a, "originalCardCombatLimit", monsters: t => EffectRow(t, "TP02.A")["entityCombatLimit"] = 3.0);
            AssertRejects(a, "originalCardCombatLimit", monsters: t => EffectRow(t, "TP02.A")["originalCardCombatLimit"] = 0.0);
            AssertRejects(a, "originalCardCombatLimit", monsters: t => EffectRow(t, "TP02.A")["originalCardCombatLimit"] = "3");
            AssertRejects(a, "originalCardCombatLimit", monsters: t => EffectRow(t, "TP02.A")["originalCardCombatLimit"] = 2.0);
            AssertRejects(a, "limitScope", monsters: t => EffectRow(t, "TP02.A")["limitScope"] = "Combat");
            AssertRejects(b, "successRule", monsters: t => EffectRow(t, "TP02.B").Remove("successRule"));
            AssertRejects(b, "originalCardCombatLimit", monsters: t => EffectRow(t, "TP02.B").Remove("originalCardCombatLimit"));
            AssertRejects(M + "FS02", "effectId", monsters: t =>
            {
                MonsterRow(t, "TP02").Remove("effectIds");
                MonsterRow(t, "TP02")["effectId"] = a;
                MonsterRow(t, "FS02")["effectId"] = b;
                MonsterRow(t, "TP03")["effectIds"] = new List<object> { E + "TP03.A", E + "TP03.B", E + "FS02" };
            });
        }

        [Test]
        public void Rejects_D6_F15()
        {
            string tp = E + "TP03.B";
            void Branches(string from, string to, string field) =>
                AssertRejects(tp, field, monsters: t => SetBranches(t, "TP03.B", Tp03bJson.Replace(from, to)));
            const string s0 = "{\"op\":\"MaxHpAdd\",\"to\":\"PlacedFusionResult\",\"amount\":3,\"duration\":\"EntityOrBattleEnd\"}";
            const string s1 = "{\"op\":\"AllyAtkAdd\",\"to\":\"PlacedFusionResult\",\"amount\":2,\"duration\":\"EntityOrBattleEnd\"}";
            const string s2 = "{\"op\":\"Shield\",\"to\":\"PlacedFusionResult\",\"amount\":5}";
            Branches(s0 + "," + s1 + "," + s2, s2 + "," + s1 + "," + s0, "branches[0].steps");
            Branches("," + s2, "", "branches[0].steps");
            Branches("\"amount\":3,\"duration\":\"EntityOrBattleEnd\"", "\"amount\":3,\"duration\":\"RoundEnd\"", "branches[0].steps[0].duration");
            Branches(s2, s2.Replace("PlacedFusionResult", "Self"), "branches[0].steps[2]");
            Branches("\"limit\":\"OncePerEntity\",", "", "branches[0].limit");
            Branches("\"amount\":5", "\"amount\":4", "branches[0].steps[2].amount");
            AssertRejects(tp, "originalCardCombatLimit", monsters: t => EffectRow(t, "TP03.B")["originalCardCombatLimit"] = 2.0);
            AssertRejects(tp, "successRule", monsters: t => EffectRow(t, "TP03.B")["successRule"] = "ActualShieldGainAtLeastOne");
            AssertRejects(tp, "entityCombatLimit", monsters: t => EffectRow(t, "TP03.B").Remove("entityCombatLimit"));
            AssertRejects(tp, "triggerEvent", monsters: t => EffectRow(t, "TP03.B")["triggerEvent"] = "OnSummon");
        }

        [Test]
        public void Rejects_Fix05_MonsterOnlyEffectsReferencedByCards()
        {
            foreach (string code in new[] { "FS03", "FS07", "TP03.B", "TP02.B" })
                AssertRejects("RD15_C_ELE_SK01", "effectId", cards: t => Row(t, "CardDef", "RD15_C_ELE_SK01")["effectId"] = E + code);
            AssertRejects("RD15_C_ELE_NM01", "effectIds[1]", cards: t =>
            {
                var card = Row(t, "CardDef", "RD15_C_ELE_NM01");
                card["effectIds"] = new List<object> { "Sacrifice", E + "FS03" };
                card["sacrificeMin"] = 0.0;
                card["sacrificeMax"] = 1.0;
            });
        }

        [Test]
        public void Rejects_Fix05_SkillFamilyBypass()
        {
            var errors = ErrorsFor(monsters: t => SetBranches(t, "FS07", Fs07Json.Replace("MonsterSummonSequence", "PreSelectedSequence")));
            Assert.IsTrue(errors.Any(e => e.RecordId == E + "FS07" || e.ActualOrTargetValue == E + "FS07"), Dump(errors));
        }

        // FIX-05 (PM-FIX-01): 유물·노드 버프의 effectId가 몬스터 특성 전용 효과를 참조하면 참조 위치 제한으로 거부한다 (Python 같은 표).
        private static readonly string[] MonsterOnlyCodes = { "FS03", "FS07", "TP03.B", "TP02.B" }; // ExtraAttack, F14, F15, originalCardCombatLimit

        // 공용 xlsx 읽기 도우미는 정수 배열(eligibleFloors)의 요소를 문자열로 읽으므로 테스트 쪽에서만 숫자로 되돌린다 (읽기 도우미는 바꾸지 않는다).
        private static void NormalizeIntArrays(Dictionary<string, List<Dictionary<string, object>>> t)
        {
            foreach (var row in t.Values.SelectMany(rows => rows))
                foreach (string key in row.Keys.ToList())
                    if (row[key] is IList<object> list && list.Count > 0 && list.All(v => v is string s && int.TryParse(s, out _)))
                        row[key] = list.Select(v => (object)(double)int.Parse((string)v)).ToList();
        }

        private static CatalogStagingValidationResult ValidateWithRelicsAndNodes(
            Action<Dictionary<string, List<Dictionary<string, object>>>> relics = null,
            Action<Dictionary<string, List<Dictionary<string, object>>>> nodes = null) =>
            CatalogStagingValidator.Validate(new[]
            {
                Document(Monsters), Document(Cards), Document(Classes), Document("statuses-buffs.xlsx", nodes),
                Document("relics.xlsx", t => { NormalizeIntArrays(t); relics?.Invoke(t); }),
            }, Registry());

        private static bool IsFix05SourceError(DataValidationError e, string table, string id, string effectId) =>
            e.Table == table && e.RecordId == id && e.Field == "effectId" && e.ErrorKind == SchemaErrorKind.RuleInvariantViolation
            && e.ActualOrTargetValue == effectId && e.Reason.Contains("몬스터 특성 전용");

        [Test]
        public void Staging_RelicsAndNodes_WithSameClassMonsterTraits_AreValid()
        {
            var result = ValidateWithRelicsAndNodes();
            Assert.IsTrue(result.IsValid, Dump(result.Errors));
        }

        [Test]
        public void Rejects_Fix05_MonsterOnlyEffectsReferencedByRelicsAndNodes()
        {
            foreach (string code in MonsterOnlyCodes)
            {
                var relic = ValidateWithRelicsAndNodes(relics: t => Row(t, "RelicDef", "RD17-N01")["effectId"] = E + code);
                Assert.IsTrue(relic.Errors.Any(e => IsFix05SourceError(e, SchemaTableNames.RelicDef, "RD17-N01", E + code)), code + ": " + Dump(relic.Errors));
                var node = ValidateWithRelicsAndNodes(nodes: t => Row(t, "NodeBuffDef", "NB.ALLY_ATK")["effectId"] = E + code);
                Assert.IsTrue(node.Errors.Any(e => IsFix05SourceError(e, SchemaTableNames.NodeBuffDef, "NB.ALLY_ATK", E + code)), code + ": " + Dump(node.Errors));
            }
        }

        [Test]
        public void Rejects_FusionRecipes()
        {
            AssertRejects("FUS.ELE.01", "materialAId", monsters: t => RecipeRow(t, "FUS.ELE.01")["materialAId"] = M + "FS02");
            AssertRejects("FUS.ELE.01", "materialBId", monsters: t => RecipeRow(t, "FUS.ELE.01")["materialBId"] = M + "NM10");
            AssertRejects("FUS.ELE.01", "resultMonsterId", monsters: t => RecipeRow(t, "FUS.ELE.01")["resultMonsterId"] = M + "NM01");
            AssertRejects("FUS.ELE.01", "materialAId", monsters: t => RecipeRow(t, "FUS.ELE.01")["materialAId"] = M + "NM99");
            AssertRejects("FUS.ELE.01", "resultMonsterId", monsters: t => RecipeRow(t, "FUS.ELE.01").Remove("resultMonsterId"));
            var dup = ErrorsFor(monsters: t => t["FusionRecipeDef"].Add(new Dictionary<string, object>(RecipeRow(t, "FUS.ELE.01"), StringComparer.Ordinal)));
            Assert.IsTrue(dup.Any(e => e.RecordId == "FUS.ELE.01"), Dump(dup));
        }

        // ---------- 전체 카탈로그 (FIX-05: staging과 같은 판정, IMP-039B 누락 재발 방지) ----------

        private static DataRow FullRow(params (string key, object value)[] pairs) =>
            new DataRow(pairs.ToDictionary(p => p.key, p => p.value, StringComparer.Ordinal));

        private static DataRow ToRow(string json)
        {
            var map = (IReadOnlyDictionary<string, object>)Json.ParseExactIntegers(json);
            return new DataRow(map.ToDictionary(kv => kv.Key, kv => kv.Value is int i ? (double)i : kv.Value is long l ? (double)l : kv.Value, StringComparer.Ordinal));
        }

        private static object Branches(string json)
        {
            ToRow(json).TryGetRaw("branches", out object branches);
            return branches;
        }

        private static SchemaValidationResult ValidateFull(Action<Dictionary<string, List<DataRow>>> mutate)
        {
            var tables = DataSchemaValidationTests.BuildValidFullCatalogRows();
            mutate(tables);
            var sheets = DataSchemaValidationTests.Sheets(tables);
            return GameDataLoader.ValidateSchema(new GameData(sheets), SchemaValidationOptions.StructuralOnly);
        }

        private static void ReplaceRow(Dictionary<string, List<DataRow>> tables, string table, string id, params (string key, object value)[] extra)
        {
            var list = tables[table];
            int index = list.FindIndex(r => r.Str("id") == id);
            var dict = list[index].Columns.ToDictionary(c => c, c => { list[index].TryGetRaw(c, out object v); return v; }, StringComparer.Ordinal);
            foreach (var (k, v) in extra)
            {
                if (v == null) dict.Remove(k); else dict[k] = v;
            }
            list[index] = new DataRow(dict);
        }

        // 전체 카탈로그 고정물: RD15_M_FUS0i는 CLASS.ELE Fusion, RD15_M_N02는 CLASS.ELE Normal이다.
        private static void AddEleMonsterTraits(Dictionary<string, List<DataRow>> t)
        {
            // 고정물의 상태 ID는 ST.*이다. F14 공식 상태(STATUS_BURN) 참조를 해소하도록 상태 행을 더한다.
            t[SchemaTableNames.StatusDef].Add(FullRow(("id", Burn), ("displayName", "Burn"), ("kind", "Burn"), ("maxStacks", 20.0)));
            t[SchemaTableNames.EffectDef].Add(FullRow(("id", E + "FS03"), ("displayName", "추가 공격"), ("kind", "ExtraAttack"), ("applicationMode", "Grant"),
                ("amount", 1.0), ("triggerEvent", "OnKill"), ("targetScope", "Self"), ("sourceFilter", "OwnDirectAttackDamage"),
                ("limitScope", "Round"), ("limitCount", 1.0), ("successRule", "ExtraAttackGranted")));
            t[SchemaTableNames.EffectDef].Add(ToRow(Fs07Json));
            t[SchemaTableNames.EffectDef].Add(ToRow(Tp03bJson));
            t[SchemaTableNames.EffectDef].Add(FullRow(("id", E + "TP02.B"), ("displayName", "턴 시작 Shield"), ("kind", "Shield"), ("applicationMode", "Grant"),
                ("amount", 4.0), ("triggerEvent", "PlayerTurnStart"), ("targetScope", "Self"), ("sourceFilter", Life),
                ("originalCardCombatLimit", 3.0), ("successRule", "ActualShieldGainAtLeastOne")));
            ReplaceRow(t, SchemaTableNames.AllyMonsterDef, "RD15_M_FUS03", ("effectId", E + "FS03"));
            ReplaceRow(t, SchemaTableNames.AllyMonsterDef, "RD15_M_FUS07", ("effectId", E + "FS07"));
            ReplaceRow(t, SchemaTableNames.AllyMonsterDef, "RD15_M_N02", ("effectIds", new List<object> { E + "TP02.B", E + "TP03.B" }), ("element", "Fire"), ("taunt", "Defensive"));
        }

        private static string[] NewContractErrors(SchemaValidationResult result) =>
            result.Errors.Where(e => e.RecordId.StartsWith(E, StringComparison.Ordinal) || e.ActualOrTargetValue.StartsWith(E, StringComparison.Ordinal) ||
                                     e.Field == "element" || e.Field == "taunt" || e.Table == SchemaTableNames.FusionRecipeDef)
                .Select(e => e.ToString()).ToArray();

        [Test]
        public void FullCatalog_AcceptsNewMonsterContracts()
        {
            var result = ValidateFull(AddEleMonsterTraits);
            CollectionAssert.IsEmpty(NewContractErrors(result));
            // 기존 유물·노드 버프 효과 참조(EFF.SHIELD·EFF.CRYSTAL·EFF.ALLY_ATK)는 그대로 허용된다 (FIX-05 PM-FIX-01)
            CollectionAssert.IsEmpty(result.Errors.Where(e => e.Table == SchemaTableNames.RelicDef || e.Table == SchemaTableNames.NodeBuffDef).Select(e => e.ToString()));
        }

        [Test]
        public void FullCatalog_RejectsLikeStaging()
        {
            void Expect(string table, string id, string field, Action<Dictionary<string, List<DataRow>>> mutate)
            {
                var result = ValidateFull(t => { AddEleMonsterTraits(t); mutate(t); });
                Assert.IsTrue(result.Errors.Any(e => e.Table == table && e.RecordId == id && e.Field.StartsWith(field, StringComparison.Ordinal)),
                    $"{table}/{id}.{field}: " + Dump(result.Errors));
            }
            const string ally = SchemaTableNames.AllyMonsterDef, effect = SchemaTableNames.EffectDef, card = SchemaTableNames.CardDef, recipe = SchemaTableNames.FusionRecipeDef;
            // D1·D2
            Expect(ally, "RD15_M_N02", "element", t => ReplaceRow(t, ally, "RD15_M_N02", ("element", "Fire2")));
            Expect(ally, "RD15_M_FUS01", "element", t => ReplaceRow(t, ally, "RD15_M_FUS01", ("element", "Fire")));
            Expect(ally, "RD15_M_N01", "element", t => ReplaceRow(t, ally, "RD15_M_N01", ("element", "Fire")));
            Expect(ally, "RD15_M_N02", "taunt", t => ReplaceRow(t, ally, "RD15_M_N02", ("taunt", "Offensive")));
            // D3·D5
            Expect(effect, E + "FS03", "triggerEvent", t => ReplaceRow(t, effect, E + "FS03", ("triggerEvent", "OnAttack")));
            Expect(effect, E + "FS03", "statusId", t => ReplaceRow(t, effect, E + "FS03", ("statusId", Burn)));
            Expect(effect, E + "TP02.B", "originalCardCombatLimit", t => ReplaceRow(t, effect, E + "TP02.B", ("entityCombatLimit", 3.0)));
            Expect(effect, E + "TP02.B", "successRule", t => ReplaceRow(t, effect, E + "TP02.B", ("successRule", null)));
            Expect(ally, "RD15_M_FUS01", "effectId", t =>
            {
                ReplaceRow(t, ally, "RD15_M_N02", ("effectIds", null), ("effectId", E + "TP03.B"));
                ReplaceRow(t, ally, "RD15_M_FUS01", ("effectId", E + "TP02.B"));
            });
            // D4·D6
            Expect(effect, E + "FS07", "branches[0].steps[0].amount", t => ReplaceRow(t, effect, E + "FS07", ("branches", Branches(Fs07Json.Replace("\"amount\":6", "\"amount\":5")))));
            Expect(effect, E + "TP03.B", "branches[0].steps", t => ReplaceRow(t, effect, E + "TP03.B", ("branches", Branches(Tp03bJson.Replace("MaxHpAdd", "AllyAtkAdd")))));
            Expect(effect, E + "TP03.B", "originalCardCombatLimit", t => ReplaceRow(t, effect, E + "TP03.B", ("originalCardCombatLimit", 2.0)));
            // FIX-05: 카드·희생 후속 참조 거부
            foreach (string code in new[] { "FS03", "FS07", "TP03.B", "TP02.B" })
                Expect(card, "RD15_C_S001", "effectId", t => ReplaceRow(t, card, "RD15_C_S001", ("effectId", E + code)));
            // FIX-05 (PM-FIX-01): 유물·노드 버프 참조 거부 (참조 위치 제한 오류로 확인)
            foreach (string code in MonsterOnlyCodes)
                foreach (var (table, id) in new[] { (SchemaTableNames.RelicDef, "RD17-N01"), (SchemaTableNames.NodeBuffDef, "NB.ALLY_ATK") })
                {
                    var result = ValidateFull(t => { AddEleMonsterTraits(t); ReplaceRow(t, table, id, ("effectId", E + code)); });
                    Assert.IsTrue(result.Errors.Any(e => IsFix05SourceError(e, table, id, E + code)), $"{table}/{id} {code}: " + Dump(result.Errors));
                }
            // §16.2: 융합 결과는 재료가 될 수 없고, 재료 A≠B
            Expect(recipe, "FUS_01", "materialAId", t => ReplaceRow(t, recipe, "FUS_01", ("materialAId", "RD15_M_FUS02")));
            Expect(recipe, "FUS_01", "materialBId", t => ReplaceRow(t, recipe, "FUS_01", ("materialBId", "RD15_M_N01")));
        }
    }
}
