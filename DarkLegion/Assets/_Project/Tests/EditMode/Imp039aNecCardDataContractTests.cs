using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-039A (#191) NEC 카드 staging 계약과 RD-18 §6.2 복합 효과 F6~F9.
    /// 기대값은 RD-18 부록 §1·§2(ID·이름·비용·참조·획득 풀)와 RD-15 R3-B(효과 수치)에서 가져온다.
    /// 거부 사례 표는 tools/test_check_catalog_staging_nec.py와 같다 (C#·Python 검증 결과 일치).
    /// </summary>
    [Category("IMP_039A")]
    public class Imp039aNecCardDataContractTests
    {
        private static readonly string[] SacrificeCards = { "GK01", "GK03", "GK04", "GK05", "GK06", "GK07" };

        // IMP-040A P-2 (RD-18 §6.3): 몬스터 카드 중 희생 특성을 가진 3장과 그 후속 효과
        private static readonly Dictionary<string, string> MonsterSacrificeCards = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["NM12"] = "EFF.MON.NEC.NM12", ["NM13"] = "EFF.MON.NEC.NM13", ["TP03"] = "EFF.MON.NEC.TP03.A",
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

        private static string StagingPath(string file) => Path.Combine(RepoRoot(), "DarkLegion", "CatalogStaging", file);

        private static Dictionary<string, List<Dictionary<string, object>>> Raw(string file)
        {
            string path = StagingPath(file);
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

        /// <summary>RD-18 부록에서 정적 ID → 종류를 읽는다 (Python load_official_registry와 같은 규칙).</summary>
        private static Dictionary<string, StaticContentKind> OfficialRegistry()
        {
            var registry = new Dictionary<string, StaticContentKind>(StringComparer.Ordinal);
            string section = "";
            var code = new Regex("`([^`]+)`");
            foreach (string raw in File.ReadAllLines(AppendixPath()))
            {
                string line = raw.Trim();
                if (line.StartsWith("## ", StringComparison.Ordinal) || line.StartsWith("### ", StringComparison.Ordinal)) { section = line; continue; }
                if (!line.StartsWith("|", StringComparison.Ordinal) || line.StartsWith("|---", StringComparison.Ordinal)) continue;
                string[] cols = line.Trim('|').Split('|').Select(c => c.Trim()).ToArray();
                var m = code.Match(cols[0]);
                if (!m.Success) continue;
                string id = m.Groups[1].Value;
                if (section.StartsWith("## 1.", StringComparison.Ordinal))
                {
                    registry[id] = StaticContentKind.Card;
                    if (cols.Length >= 6)
                        foreach (Match t in code.Matches(cols[5]))
                            if (t.Groups[1].Value.StartsWith("EFF.", StringComparison.Ordinal)) registry[t.Groups[1].Value] = StaticContentKind.Effect;
                }
                else if (section.StartsWith("## 2.", StringComparison.Ordinal))
                    registry[id] = line.Contains("토큰") ? StaticContentKind.Token : StaticContentKind.AllyMonster;
                else if (section.StartsWith("## 5.", StringComparison.Ordinal))
                    registry[id] = StaticContentKind.Relic;
                else if (section.StartsWith("### 5.1", StringComparison.Ordinal))
                {
                    registry[id] = StaticContentKind.Relic;
                    if (cols.Length >= 2)
                    {
                        var effM = code.Match(cols[1]);
                        if (effM.Success && effM.Groups[1].Value.StartsWith("EFF.", StringComparison.Ordinal))
                            registry[effM.Groups[1].Value] = StaticContentKind.Effect;
                    }
                }
                else if (section.StartsWith("## 6.", StringComparison.Ordinal) && id.StartsWith("EVO.", StringComparison.Ordinal))
                    registry[id] = StaticContentKind.EvolutionPath;
                else if (section.StartsWith("## 7.", StringComparison.Ordinal))
                {
                    if (id.StartsWith("CLASS.", StringComparison.Ordinal)) registry[id] = StaticContentKind.Class;
                    else if (id.StartsWith("STATUS_", StringComparison.Ordinal)) registry[id] = StaticContentKind.Status;
                    else if (id.StartsWith("POOL.", StringComparison.Ordinal)) registry[id] = StaticContentKind.Pool;
                }
            }
            return registry;
        }

        private static string AppendixPath() => Path.Combine(RepoRoot(), "docs", "redesign", "RD-18_부록_콘텐츠_ID_등록표.md");

        private sealed class OfficialCard
        {
            public string Name, Kind, Ref, Pool;
            public int Cost;
        }

        private static Dictionary<string, OfficialCard> AppendixNecCards()
        {
            var cards = new Dictionary<string, OfficialCard>(StringComparer.Ordinal);
            string section = "";
            foreach (string raw in File.ReadAllLines(AppendixPath()))
            {
                if (raw.StartsWith("## ", StringComparison.Ordinal)) { section = raw; continue; }
                if (!section.StartsWith("## 1.", StringComparison.Ordinal) || !raw.StartsWith("| `RD15_C_NEC_", StringComparison.Ordinal)) continue;
                string[] cols = raw.Trim().Trim('|').Split('|').Select(c => c.Trim()).ToArray();
                cards[cols[0].Trim('`')] = new OfficialCard
                {
                    Name = cols[1], Kind = cols[3], Cost = int.Parse(cols[4], CultureInfo.InvariantCulture),
                    Ref = cols[5].Trim('`'), Pool = cols[6]
                };
            }
            return cards;
        }

        private static Dictionary<string, Dictionary<string, object>> ById(List<Dictionary<string, object>> rows) =>
            rows.ToDictionary(r => (string)r["id"], StringComparer.Ordinal);

        private static int Int(object value) => Convert.ToInt32(value, CultureInfo.InvariantCulture);

        private static List<string> Strings(object value) => ((IReadOnlyList<object>)value).Cast<string>().ToList();

        private static string ToJson(object value)
        {
            switch (value)
            {
                case null: return "null";
                case string s: return "\"" + s + "\"";
                case bool b: return b ? "true" : "false";
                case IReadOnlyDictionary<string, object> map:
                    return "{" + string.Join(",", map.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => "\"" + k.Key + "\":" + ToJson(k.Value))) + "}";
                case IReadOnlyList<object> list: return "[" + string.Join(",", list.Select(ToJson)) + "]";
                default: return Convert.ToString(value, CultureInfo.InvariantCulture);
            }
        }

        // ---------- 공식 데이터 대조 (T01·T14) ----------

        [Test]
        public void CardRows_MatchAppendixIdsNamesCostsAndReferences()
        {
            var official = AppendixNecCards();
            Assert.AreEqual(36, official.Count);
            var start = official.Where(kv => kv.Value.Pool.StartsWith("시작 덱", StringComparison.Ordinal)).Select(kv => kv.Key).ToArray();
            CollectionAssert.AreEquivalent(new[] { "RD15_C_NEC_SM01", "RD15_C_NEC_SS01" }, start);

            var cards = ById(Raw("cards-nec.xlsx")["CardDef"]);
            CollectionAssert.AreEquivalent(official.Keys.Except(start), cards.Keys);
            Assert.AreEqual(34, cards.Count);
            Assert.AreEqual(18, cards.Values.Count(c => (string)c["kind"] == "Monster"));
            Assert.AreEqual(16, cards.Values.Count(c => (string)c["kind"] == "Skill"));
            foreach (var kv in cards)
            {
                var expected = official[kv.Key];
                var card = kv.Value;
                Assert.AreEqual(expected.Name, card["displayName"], kv.Key);
                Assert.AreEqual(expected.Kind, card["kind"], kv.Key);
                Assert.AreEqual(expected.Cost, Int(card["cost"]), kv.Key);
                Assert.AreEqual("CLASS.NEC", card["classId"], kv.Key);
                if ((string)card["kind"] == "Monster")
                {
                    Assert.AreEqual(expected.Ref, card["monsterId"], kv.Key);
                    Assert.IsFalse(card.ContainsKey("effectId"), kv.Key);
                    // IMP-040A P-2: NM12·NM13·TP03만 몬스터 특성 희생 효과를 가진다 (RD-18 §6.3).
                    if (MonsterSacrificeCards.TryGetValue(kv.Key.Substring(kv.Key.LastIndexOf('_') + 1), out string trait))
                        CollectionAssert.AreEqual(new[] { "Sacrifice", trait }, Strings(card["effectIds"]), kv.Key);
                    else
                        Assert.IsFalse(card.ContainsKey("effectIds"), kv.Key);
                    continue;
                }
                Assert.IsFalse(card.ContainsKey("monsterId"), kv.Key);
                var effects = card.ContainsKey("effectIds") ? Strings(card["effectIds"]) : new List<string> { (string)card["effectId"] };
                CollectionAssert.AreEqual(new[] { expected.Ref }, effects.Where(e => e != "Sacrifice").ToArray(), kv.Key);
            }
        }

        [Test]
        public void SacrificeCards_LeadWithHandler_AndOnlyTombPactExhausts()
        {
            foreach (var kv in ById(Raw("cards-nec.xlsx")["CardDef"]))
            {
                string suffix = kv.Key.Substring(kv.Key.LastIndexOf('_') + 1);
                var card = kv.Value;
                if (SacrificeCards.Contains(suffix))
                {
                    Assert.IsFalse(card.ContainsKey("effectId"), kv.Key);
                    CollectionAssert.AreEqual(new[] { "Sacrifice", "EFF.NEC." + suffix }, Strings(card["effectIds"]), kv.Key);
                }
                else if (MonsterSacrificeCards.TryGetValue(suffix, out string trait))
                {
                    Assert.IsFalse(card.ContainsKey("effectId"), kv.Key);
                    CollectionAssert.AreEqual(new[] { "Sacrifice", trait }, Strings(card["effectIds"]), kv.Key);
                }
                else
                {
                    Assert.IsFalse(card.ContainsKey("effectIds") && Strings(card["effectIds"]).Contains("Sacrifice"), kv.Key);
                    Assert.AreNotEqual("Sacrifice", card.ContainsKey("effectId") ? card["effectId"] : null, kv.Key);
                }
                bool exhaust = card.TryGetValue("exhaust", out object raw) && raw is bool b && b;
                Assert.AreEqual(suffix == "GK04", exhaust, kv.Key);
            }
        }

        [Test]
        public void EffectRows_MatchRd15R3b()
        {
            var effects = ById(Raw("cards-nec.xlsx")["EffectDef"]);
            Assert.AreEqual(16, effects.Count);
            var single = new Dictionary<string, (string kind, int amount, string status, string token, string scope)>(StringComparer.Ordinal)
            {
                ["EFF.NEC.SK01"] = ("Shield", 5, null, null, null),
                ["EFF.NEC.SK02"] = ("ApplyStatus", 2, "STATUS_POISON", null, null),
                ["EFF.NEC.SK04"] = ("ApplyStatus", 1, "STATUS_BIND", null, null),
                ["EFF.NEC.SK05"] = ("Draw", 2, null, null, "Round"),
                ["EFF.NEC.SK06"] = ("Shield", 3, null, null, null),
                ["EFF.NEC.SK08"] = ("Damage", 6, null, null, null),
                ["EFF.NEC.GK01"] = ("Draw", 2, null, null, "Round"),
                ["EFF.NEC.GK02"] = ("CreateToken", 2, null, "RD15_M_NEC_TK01", null),
                ["EFF.NEC.GK03"] = ("Damage", 4, null, null, null),
                ["EFF.NEC.GK04"] = ("CrystalGain", 2, null, null, null),
                ["EFF.NEC.GK05"] = ("ApplyStatus", 3, "STATUS_POISON", null, null),
            };
            foreach (var kv in single)
            {
                var row = effects[kv.Key];
                Assert.AreEqual(kv.Value.kind, row["kind"], kv.Key);
                Assert.AreEqual(kv.Value.amount, Int(row["amount"]), kv.Key);
                Assert.AreEqual(kv.Value.status, row.TryGetValue("statusId", out var st) ? st : null, kv.Key);
                Assert.AreEqual(kv.Value.token, row.TryGetValue("tokenId", out var tk) ? tk : null, kv.Key);
                Assert.AreEqual(kv.Value.scope, row.TryGetValue("limitScope", out var sc) ? sc : null, kv.Key);
                if (kv.Value.scope != null) Assert.AreEqual(1, Int(row["limitCount"]), kv.Key);
                Assert.IsFalse(row.ContainsKey("branches"), kv.Key);
            }

            var composite = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["EFF.NEC.SK03"] = "[{\"steps\":[{\"amount\":1,\"op\":\"ApplyStatus\",\"statusId\":\"STATUS_POISON\"}],\"target\":\"LockedEnemyMonsters\",\"when\":{\"lockedCount\":\"One\"}}," +
                                   "{\"steps\":[{\"amount\":2,\"op\":\"ApplyStatus\",\"statusId\":\"STATUS_POISON\"}],\"target\":\"LockedEnemyMonsters\",\"when\":{\"lockedCount\":\"TwoOrMore\"}}]",
                ["EFF.NEC.SK07"] = "[{\"steps\":[{\"cardFilter\":\"OriginalMonsterCard\",\"op\":\"MoveToHand\"}],\"target\":\"SelectedDiscardCard\",\"when\":{}}]",
                ["EFF.NEC.GK06"] = "[{\"steps\":[{\"amount\":1,\"onCreated\":[{\"amount\":2,\"op\":\"Shield\"}],\"op\":\"CreateToken\",\"slot\":\"SacrificeReserved\",\"tokenId\":\"RD15_M_NEC_TK02\"}],\"target\":\"AllySlots\",\"when\":{}}]",
                ["EFF.NEC.GK07"] = "[{\"limit\":\"ActiveSameDefinition\",\"steps\":[{\"amount\":1,\"duration\":\"NextRoundEnd\",\"op\":\"AllyAtkAdd\"}],\"target\":\"OtherLivingAllies\",\"when\":{}}]",
                ["EFF.NEC.GK08"] = "[{\"steps\":[{\"amount\":1,\"onCreated\":[{\"amount\":1,\"op\":\"Shield\"}],\"op\":\"CreateToken\",\"slot\":\"FirstEmpty\",\"tokenChoices\":[\"RD15_M_NEC_TK01\",\"RD15_M_NEC_TK02\",\"RD15_M_NEC_TK03\"]}],\"target\":\"AllySlots\",\"when\":{}}]",
            };
            foreach (var kv in composite)
            {
                Assert.AreEqual("Composite", effects[kv.Key]["kind"], kv.Key);
                Assert.AreEqual(kv.Value, ToJson(effects[kv.Key]["branches"]), kv.Key);
            }
            var sk07 = effects["EFF.NEC.SK07"];
            Assert.AreEqual(("Round", 1, "CardMovedToHand"), ((string)sk07["limitScope"], Int(sk07["limitCount"]), (string)sk07["successRule"]));
            CollectionAssert.AreEquivalent(single.Keys.Concat(composite.Keys), effects.Keys);
        }

        [Test]
        public void Pools_FollowAcquisitionColumn_AndStartSkillException()
        {
            var official = AppendixNecCards();
            var pools = ById(Raw("cards-nec.xlsx")["PoolDef"]);
            CollectionAssert.AreEquivalent(new[] { "POOL.CLASS.NEC", "POOL.TOP.NEC" }, pools.Keys);
            var classPool = Strings(pools["POOL.CLASS.NEC"]["entries"]);
            var topPool = Strings(pools["POOL.TOP.NEC"]["entries"]);
            CollectionAssert.AreEquivalent(official.Where(kv => kv.Value.Pool == "클래스 보상" || kv.Value.Pool == "시작 덱·클래스 추가 획득").Select(kv => kv.Key), classPool);
            Assert.AreEqual(32, classPool.Count);
            Assert.Contains("RD15_C_NEC_SS01", classPool);
            CollectionAssert.DoesNotContain(classPool, "RD15_C_NEC_SM01");
            CollectionAssert.AreEquivalent(official.Where(kv => kv.Value.Pool == "3층 TOP").Select(kv => kv.Key), topPool);
            CollectionAssert.IsEmpty(classPool.Intersect(topPool));
        }

        // ---------- staging 검증 (T02·T04) ----------

        [Test]
        public void StagingValidation_Alone_TracksExactPendingExternals()
        {
            var result = CatalogStagingValidator.Validate(new[] { Document("cards-nec.xlsx") }, OfficialRegistry());
            // IMP-040A (RD-18 §6.3): 몬스터 특성 효과 3건은 공식 등록표에 없으므로 monsters-nec.xlsx 없이는 미등록 참조다 (fail-closed).
            CollectionAssert.AreEquivalent(new[]
            {
                ("RD15_C_NEC_NM12", "effectIds[1]", "EFF.MON.NEC.NM12"),
                ("RD15_C_NEC_NM13", "effectIds[1]", "EFF.MON.NEC.NM13"),
                ("RD15_C_NEC_TP03", "effectIds[1]", "EFF.MON.NEC.TP03.A"),
            }, result.Errors.Select(e => (e.RecordId, e.Field, e.ActualOrTargetValue)).ToArray());
            var grouped = result.PendingExternalReferences
                .GroupBy(p => Regex.Replace(p.Field, @"\[\d+\]", "[]") + "@" + p.OwnerDomain)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
            var expected = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["classId@classes.xlsx"] = 34,
                ["monsterId@monsters-nec.xlsx"] = 18,
                ["entries[]@classes.xlsx"] = 1,
                ["statusId@statuses-buffs.xlsx"] = 3,
                ["tokenId@monsters-nec.xlsx"] = 1,
                ["branches[].steps[].statusId@statuses-buffs.xlsx"] = 2,
                ["branches[].steps[].tokenId@monsters-nec.xlsx"] = 1,
                ["branches[].steps[].tokenChoices[]@monsters-nec.xlsx"] = 3,
            };
            CollectionAssert.AreEquivalent(expected, grouped);
            Assert.AreEqual(63, result.PendingExternalReferences.Count);
        }

        [Test]
        public void StagingValidation_WithClasses_ResolvesStartSkillAndClass()
        {
            // relics.xlsx 결합 검증은 Python 테스트가 맡는다 (이 공용 xlsx 읽기 도우미는 정수 배열을 문자열로 읽는다).
            var result = CatalogStagingValidator.Validate(new[] { Document("classes.xlsx"), Document("cards-nec.xlsx"), Document("monsters-nec.xlsx") }, OfficialRegistry());
            Assert.IsTrue(result.IsValid, string.Join(" | ", result.Errors.Select(e => e.ToString())));
            Assert.AreEqual(8 + 4 + 5 + 6, result.PendingExternalReferences.Count); // classes 8 + startRelicId 4 (IMP-109), NEC 카드 5, NEC 몬스터 6 (IMP-040A)
            Assert.IsFalse(result.PendingExternalReferences.Any(p => p.OwnerDomain == "classes.xlsx"));
        }

        private static Dictionary<string, object> Row(Dictionary<string, List<Dictionary<string, object>>> t, string table, string id) =>
            t[table].First(r => (string)r["id"] == id);

        private static void SetBranches(Dictionary<string, List<Dictionary<string, object>>> t, string effectId, string json) =>
            Row(t, "EffectDef", effectId)["branches"] = DarkLegion.Core.Json.ParseExactIntegers(json);

        private static void AssertRejects(Action<Dictionary<string, List<Dictionary<string, object>>>> edit, string recordId, string fieldPrefix, params string[] extra)
        {
            var docs = extra.Select(f => Document(f)).ToList();
            docs.Add(Document("cards-nec.xlsx", edit));
            var result = CatalogStagingValidator.Validate(docs, OfficialRegistry());
            Assert.IsFalse(result.IsValid, "변형 데이터가 통과했습니다.");
            Assert.IsTrue(result.Errors.Any(e => e.RecordId == recordId && (e.Field ?? "").StartsWith(fieldPrefix, StringComparison.Ordinal)),
                string.Join(" | ", result.Errors.Select(e => e.ToString())));
        }

        private const string Sk03 = "[{\"target\":\"LockedEnemyMonsters\",\"when\":{\"lockedCount\":\"One\"},\"steps\":[{\"op\":\"ApplyStatus\",\"statusId\":\"STATUS_POISON\",\"amount\":1}]}," +
                                    "{\"target\":\"LockedEnemyMonsters\",\"when\":{\"lockedCount\":\"TwoOrMore\"},\"steps\":[{\"op\":\"ApplyStatus\",\"statusId\":\"STATUS_POISON\",\"amount\":2}]}]";
        private const string Gk06Step = "{\"op\":\"CreateToken\",\"tokenId\":\"RD15_M_NEC_TK02\",\"amount\":1,\"slot\":\"SacrificeReserved\",\"onCreated\":[{\"op\":\"Shield\",\"amount\":2}]}";
        private const string Gk08Choices = "\"tokenChoices\":[\"RD15_M_NEC_TK01\",\"RD15_M_NEC_TK02\",\"RD15_M_NEC_TK03\"]";

        private static string AllySlots(string step) => "[{\"target\":\"AllySlots\",\"when\":{},\"steps\":[" + step + "]}]";

        [Test]
        public void F6_RejectsMissingBranchWrongCountAndMixedStatus()
        {
            AssertRejects(t => SetBranches(t, "EFF.NEC.SK03", "[{\"target\":\"LockedEnemyMonsters\",\"when\":{\"lockedCount\":\"One\"},\"steps\":[{\"op\":\"ApplyStatus\",\"statusId\":\"STATUS_POISON\",\"amount\":1}]}]"), "EFF.NEC.SK03", "branches");
            AssertRejects(t => SetBranches(t, "EFF.NEC.SK03", Sk03.Replace("\"One\"", "\"Two\"")), "EFF.NEC.SK03", "branches[0].when");
            AssertRejects(t => SetBranches(t, "EFF.NEC.SK03", Sk03.Replace("\"STATUS_POISON\",\"amount\":2", "\"STATUS_BURN\",\"amount\":2")), "EFF.NEC.SK03", "branches");
            AssertRejects(t => SetBranches(t, "EFF.NEC.SK03", Sk03.Replace("\"statusId\":\"STATUS_POISON\",\"amount\":1", "\"amount\":1")), "EFF.NEC.SK03", "branches[0].steps[0]");
            AssertRejects(t => SetBranches(t, "EFF.NEC.SK03", Sk03.Replace("{\"target\":\"LockedEnemyMonsters\",\"when\":{\"lockedCount\":\"One\"}", "{\"target\":\"SelectedLivingAlly\",\"when\":{\"lockedCount\":\"One\"}")), "EFF.NEC.SK03", "branches");
        }

        [Test]
        public void F7_RejectsFilterAndRoundLimitChanges()
        {
            AssertRejects(t => SetBranches(t, "EFF.NEC.SK07", "[{\"target\":\"SelectedDiscardCard\",\"when\":{},\"steps\":[{\"op\":\"MoveToHand\",\"cardFilter\":\"AnyCard\"}]}]"), "EFF.NEC.SK07", "branches[0].steps[0].cardFilter");
            AssertRejects(t => Row(t, "EffectDef", "EFF.NEC.SK07").Remove("limitScope"), "EFF.NEC.SK07", "limitScope");
            AssertRejects(t => Row(t, "EffectDef", "EFF.NEC.SK07")["limitScope"] = "Combat", "EFF.NEC.SK07", "limitScope");
            AssertRejects(t => Row(t, "EffectDef", "EFF.NEC.SK07")["limitCount"] = 2.0, "EFF.NEC.SK07", "limitCount");
            AssertRejects(t =>
            {
                var gk07 = Row(t, "EffectDef", "EFF.NEC.GK07");
                gk07["limitScope"] = "Round"; gk07["limitCount"] = 1.0; gk07["successRule"] = "CardMovedToHand";
            }, "EFF.NEC.GK07", "limitScope");
        }

        [Test]
        public void F8_RejectsTokenShapeSlotAndFollowUpChanges()
        {
            AssertRejects(t => SetBranches(t, "EFF.NEC.GK06", AllySlots(Gk06Step.Replace("\"amount\":1,", "\"tokenChoices\":[\"RD15_M_NEC_TK01\",\"RD15_M_NEC_TK02\"],\"amount\":1,"))), "EFF.NEC.GK06", "branches[0].steps[0]");
            AssertRejects(t => SetBranches(t, "EFF.NEC.GK06", AllySlots(Gk06Step.Replace("\"tokenId\":\"RD15_M_NEC_TK02\",", ""))), "EFF.NEC.GK06", "branches[0].steps[0]");
            AssertRejects(t => SetBranches(t, "EFF.NEC.GK08", AllySlots("{\"op\":\"CreateToken\",\"tokenChoices\":[\"RD15_M_NEC_TK01\",\"RD15_M_NEC_TK01\"],\"amount\":1,\"slot\":\"FirstEmpty\",\"onCreated\":[{\"op\":\"Shield\",\"amount\":1}]}")), "EFF.NEC.GK08", "branches[0].steps[0].tokenChoices");
            AssertRejects(t => SetBranches(t, "EFF.NEC.GK08", AllySlots("{\"op\":\"CreateToken\",\"tokenChoices\":[\"RD15_M_NEC_TK01\"],\"amount\":1,\"slot\":\"FirstEmpty\",\"onCreated\":[{\"op\":\"Shield\",\"amount\":1}]}")), "EFF.NEC.GK08", "branches[0].steps[0].tokenChoices");
            AssertRejects(t => SetBranches(t, "EFF.NEC.GK06", AllySlots(Gk06Step.Replace("SacrificeReserved", "Anywhere"))), "EFF.NEC.GK06", "branches[0].steps[0].slot");
            AssertRejects(t => SetBranches(t, "EFF.NEC.GK06", AllySlots(Gk06Step.Replace("\"op\":\"Shield\"", "\"op\":\"Heal\""))), "EFF.NEC.GK06", "branches[0].steps[0].onCreated");
            AssertRejects(t => SetBranches(t, "EFF.NEC.GK06", AllySlots(Gk06Step.Replace("[{\"op\":\"Shield\",\"amount\":2}]", "[]"))), "EFF.NEC.GK06", "branches[0].steps[0].onCreated");
            AssertRejects(t => SetBranches(t, "EFF.NEC.GK08", AllySlots("{\"op\":\"CreateToken\"," + Gk08Choices + ",\"amount\":0,\"slot\":\"FirstEmpty\",\"onCreated\":[{\"op\":\"Shield\",\"amount\":1}]}")), "EFF.NEC.GK08", "branches[0].steps[0].amount");
        }

        [Test]
        public void F9_RejectsLifetimeAndStackingChanges()
        {
            const string ok = "[{\"target\":\"OtherLivingAllies\",\"when\":{},\"limit\":\"ActiveSameDefinition\",\"steps\":[{\"op\":\"AllyAtkAdd\",\"amount\":1,\"duration\":\"NextRoundEnd\"}]}]";
            AssertRejects(t => SetBranches(t, "EFF.NEC.GK07", ok.Replace("NextRoundEnd", "RoundEnd")), "EFF.NEC.GK07", "branches[0].steps[0].duration");
            AssertRejects(t => SetBranches(t, "EFF.NEC.GK07", ok.Replace("\"limit\":\"ActiveSameDefinition\",", "")), "EFF.NEC.GK07", "branches[0].limit");
            AssertRejects(t => SetBranches(t, "EFF.NEC.GK07", ok.Replace("\"NextRoundEnd\"}]", "\"NextRoundEnd\"},{\"op\":\"Shield\",\"amount\":1}]")), "EFF.NEC.GK07", "branches[0].steps");
        }

        [Test]
        public void NewVocabulary_StaysOutOfExistingFamilies()
        {
            AssertRejects(t => SetBranches(t, "EFF.NEC.GK07", "[{\"target\":\"SelectedLivingAlly\",\"when\":{},\"limit\":\"ActiveSameDefinition\",\"steps\":[{\"op\":\"AllyAtkAdd\",\"amount\":1,\"duration\":\"NextRoundEnd\"}]}]"), "EFF.NEC.GK07", "branches[0].steps[0].duration");
            AssertRejects(t => SetBranches(t, "EFF.NEC.GK07", "[{\"target\":\"SelectedLivingAlly\",\"when\":{},\"limit\":\"ActiveSameDefinition\",\"steps\":[{\"op\":\"MoveToHand\",\"cardFilter\":\"OriginalMonsterCard\"}]}]"), "EFF.NEC.GK07", "branches[0].steps");
        }

        [Test]
        public void CreateToken_RequiresRegisteredTokenReference()
        {
            AssertRejects(t => Row(t, "EffectDef", "EFF.NEC.GK02").Remove("tokenId"), "EFF.NEC.GK02", "tokenId");
            AssertRejects(t => Row(t, "EffectDef", "EFF.NEC.GK02")["tokenId"] = "RD15_M_NEC_NM01", "EFF.NEC.GK02", "tokenId");
            AssertRejects(t => Row(t, "EffectDef", "EFF.NEC.GK02")["tokenId"] = "RD15_M_NEC_TK99", "EFF.NEC.GK02", "tokenId");
            AssertRejects(t => SetBranches(t, "EFF.NEC.GK08", AllySlots("{\"op\":\"CreateToken\",\"tokenChoices\":[\"RD15_M_NEC_TK01\",\"RD15_C_NEC_NM01\"],\"amount\":1,\"slot\":\"FirstEmpty\",\"onCreated\":[{\"op\":\"Shield\",\"amount\":1}]}")), "EFF.NEC.GK08", "branches[0].steps[0].tokenChoices[1]");
            AssertRejects(t => Row(t, "EffectDef", "EFF.NEC.SK01")["tokenId"] = "RD15_M_NEC_TK01", "EFF.NEC.SK01", "tokenId");
        }

        [Test]
        public void Sacrifice_PositionAndCompanion()
        {
            AssertRejects(t => Row(t, "CardDef", "RD15_C_NEC_GK01")["effectIds"] = new List<object> { "EFF.NEC.GK01", "Sacrifice" }, "RD15_C_NEC_GK01", "effectIds");
            AssertRejects(t => Row(t, "CardDef", "RD15_C_NEC_GK01")["effectIds"] = new List<object> { "Sacrifice", "Sacrifice", "EFF.NEC.GK01" }, "RD15_C_NEC_GK01", "effectIds");
            AssertRejects(t =>
            {
                var card = Row(t, "CardDef", "RD15_C_NEC_GK01");
                card.Remove("effectIds");
                card["effectId"] = "Sacrifice";
            }, "RD15_C_NEC_GK01", "effectId");
        }

        [Test]
        public void SacrificeOnlyEffects_CannotBeReachedWithoutSacrifice()
        {
            AssertRejects(t => Row(t, "CardDef", "RD15_C_NEC_SK01")["effectId"] = "EFF.NEC.GK01", "RD15_C_NEC_SK01", "effectId");
            AssertRejects(t =>
            {
                var card = Row(t, "CardDef", "RD15_C_NEC_GK06");
                card.Remove("effectIds");
                card["effectId"] = "EFF.NEC.GK06";
            }, "RD15_C_NEC_GK06", "effectId");
        }

        [Test]
        public void SharedCommonEffectAfterSacrifice_DoesNotBlockOtherCards()
        {
            var nec = Document("cards-nec.xlsx", t => Row(t, "CardDef", "RD15_C_NEC_GK01")["effectIds"] = new List<object> { "Sacrifice", "EFF.DAMAGE.BASE3" });
            var result = CatalogStagingValidator.Validate(new[] { Document("classes.xlsx"), nec }, OfficialRegistry());
            Assert.IsFalse(result.Errors.Any(e => e.RecordId == "RD15_C_COM_SS01"), string.Join(" | ", result.Errors.Select(e => e.ToString())));
        }

        [Test]
        public void ClassPermission_ForCardsEffectsAndHandlers()
        {
            AssertRejects(t => Row(t, "CardDef", "RD15_C_NEC_GK01")["classId"] = "CLASS.ELE", "RD15_C_NEC_GK01", "effectIds");
            AssertRejects(t => Row(t, "CardDef", "RD15_C_NEC_SK01")["classId"] = "COM", "RD15_C_NEC_SK01", "effectId");
        }

        // PM-CHECK-01: 시작 스킬 복합 효과 안의 전용 능력(회복·진화)도 RD-08 §4.1·P03·P04 클래스 권한을 따른다.
        private static IReadOnlyList<DataValidationError> StagingErrors(CatalogStagingDocument classes, CatalogStagingDocument nec) =>
            CatalogStagingValidator.Validate(new[] { classes, nec }, OfficialRegistry()).Errors;

        [Test]
        public void StartSkillAbilityEffects_FollowRd08ClassPermission()
        {
            foreach (string effectId in new[] { "EFF.HOL.LIGHT", "EFF.BEA.SEED" })
            {
                var errors = StagingErrors(Document("classes.xlsx"), Document("cards-nec.xlsx", t => Row(t, "CardDef", "RD15_C_NEC_SK01")["effectId"] = effectId));
                Assert.IsTrue(errors.Any(e => e.RecordId == "RD15_C_NEC_SK01" && e.Field == "effectId" && e.ActualOrTargetValue == effectId),
                    effectId + ": " + string.Join(" | ", errors.Select(e => e.ToString())));
            }
            var common = StagingErrors(Document("classes.xlsx", t => Row(t, "CardDef", "RD15_C_COM_SS01")["effectId"] = "EFF.HOL.LIGHT"), Document("cards-nec.xlsx"));
            Assert.IsTrue(common.Any(e => e.RecordId == "RD15_C_COM_SS01" && e.Field == "effectId" && e.ActualOrTargetValue == "EFF.HOL.LIGHT"),
                string.Join(" | ", common.Select(e => e.ToString())));
            var topLevelHeal = StagingErrors(Document("classes.xlsx"), Document("cards-nec.xlsx", t => Row(t, "EffectDef", "EFF.NEC.SK01")["kind"] = "Heal"));
            Assert.IsTrue(topLevelHeal.Any(e => e.RecordId == "RD15_C_NEC_SK01" && e.Field == "effectId" && e.ActualOrTargetValue == "EFF.NEC.SK01"),
                string.Join(" | ", topLevelHeal.Select(e => e.ToString())));
        }

        [Test]
        public void StartSkillEffectsWithoutClassAbility_StayReusable()
        {
            foreach (string effectId in new[] { "EFF.NEC.BLOOD_MARK", "EFF.ATK.ROUND1", "EFF.SHIELD.ALLY4" })
            {
                var errors = StagingErrors(Document("classes.xlsx"), Document("cards-nec.xlsx", t => Row(t, "CardDef", "RD15_C_NEC_SK01")["effectId"] = effectId));
                Assert.IsFalse(errors.Any(e => e.RecordId == "RD15_C_NEC_SK01"), effectId + ": " + string.Join(" | ", errors.Select(e => e.ToString())));
            }
            Assert.IsTrue(CatalogStagingValidator.Validate(new[] { Document("classes.xlsx"), Document("cards-nec.xlsx"), Document("monsters-nec.xlsx") }, OfficialRegistry()).IsValid);
        }

        [Test]
        public void FullSchema_RejectsCompositeAbilityOutsideOwningClass()
        {
            const string light = "[{\"target\":\"SelectedLivingAlly\",\"when\":{\"hp\":\"Full\"},\"steps\":[{\"op\":\"Shield\",\"amount\":3}]}," +
                                 "{\"target\":\"SelectedLivingAlly\",\"when\":{\"hp\":\"BelowMax\"},\"steps\":[{\"op\":\"Heal\",\"amount\":4}]}]";
            string Card(string classId) =>
                "{\"rows\":[{\"id\":\"CARD.X\",\"displayName\":\"신성한 빛\",\"kind\":\"Skill\",\"classId\":\"" + classId + "\",\"cost\":1,\"effectId\":\"EFF.HOL.LIGHT\"}]}";
            IReadOnlyList<DataValidationError> Errors(string classId) => GameDataLoader.LoadValidatedSchema(new[]
            {
                new KeyValuePair<string, string>(SchemaTableNames.EffectDef, EffectJson("EFF.HOL.LIGHT", light)),
                new KeyValuePair<string, string>(SchemaTableNames.CardDef, Card(classId)),
            }, SchemaValidationOptions.StructuralOnly).Errors;
            foreach (string classId in new[] { "CLASS.NEC", "COM" })
                Assert.IsTrue(Errors(classId).Any(e => e.RecordId == "CARD.X" && e.Field == "effectId" && e.ActualOrTargetValue == "EFF.HOL.LIGHT"),
                    classId + ": " + string.Join(" | ", Errors(classId).Select(e => e.ToString())));
            Assert.IsFalse(Errors("CLASS.HOL").Any(e => e.RecordId == "CARD.X" && e.ActualOrTargetValue == "EFF.HOL.LIGHT"),
                string.Join(" | ", Errors("CLASS.HOL").Select(e => e.ToString())));
        }

        [Test]
        public void CommonCard_CannotBorrowNecSacrificeEffect()
        {
            var classes = Document("classes.xlsx", t => Row(t, "CardDef", "RD15_C_COM_SS01")["effectId"] = "EFF.NEC.GK05");
            var result = CatalogStagingValidator.Validate(new[] { classes, Document("cards-nec.xlsx") }, OfficialRegistry());
            Assert.IsFalse(result.IsValid);
            Assert.IsTrue(result.Errors.Any(e => e.RecordId == "RD15_C_COM_SS01" && e.Field == "effectId"),
                string.Join(" | ", result.Errors.Select(e => e.ToString())));
        }

        [Test]
        public void Pools_EnforceClassTopAndStartCardRules()
        {
            void Add(Dictionary<string, List<Dictionary<string, object>>> t, string pool, string entry)
            {
                var row = Row(t, "PoolDef", pool);
                row["entries"] = Strings(row["entries"]).Cast<object>().Concat(new object[] { entry }).ToList();
            }
            AssertRejects(t => Add(t, "POOL.CLASS.NEC", "RD15_C_NEC_TP01"), "POOL.CLASS.NEC", "entries");
            AssertRejects(t => Add(t, "POOL.TOP.NEC", "RD15_C_NEC_SK01"), "POOL.TOP.NEC", "entries");
            AssertRejects(t => Add(t, "POOL.CLASS.NEC", "RD15_C_NEC_SM01"), "POOL.CLASS.NEC", "entries", "classes.xlsx");
            AssertRejects(t => Add(t, "POOL.CLASS.NEC", "RD15_C_ELE_SS01"), "POOL.CLASS.NEC", "entries", "classes.xlsx");
            AssertRejects(t => Row(t, "CardDef", "RD15_C_NEC_NM01")["classId"] = "CLASS.ELE", "POOL.CLASS.NEC", "entries");
        }

        [Test]
        public void OwnershipAndDuplicateStartCards_AreRejected()
        {
            AssertRejects(t => t["CardDef"].Add(new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["id"] = "RD15_C_NEC_SS01", ["displayName"] = "피의 의식", ["kind"] = "Skill",
                ["classId"] = "CLASS.NEC", ["cost"] = 1.0, ["effectId"] = "EFF.NEC.BLOOD_MARK"
            }), "RD15_C_NEC_SS01", "");
            AssertRejects(t => t["EffectDef"].Add(new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["id"] = "EFF.NEC.BLOOD_MARK", ["displayName"] = "피의 의식", ["kind"] = "Shield", ["amount"] = 1.0
            }), "EFF.NEC.BLOOD_MARK", "");
            AssertRejects(t => Row(t, "CardDef", "RD15_C_NEC_NM01")["monsterId"] = "NEC_MON_001", "RD15_C_NEC_NM01", "monsterId");
        }

        // ---------- 전체 스키마 검증기 (DataSchemaValidator) ----------

        private static string EffectJson(string id, string branchesJson, string extra = "") =>
            "{\"rows\":[{\"id\":\"" + id + "\",\"displayName\":\"x\",\"kind\":\"Composite\"" + extra + ",\"branches\":" + branchesJson + "}]}";

        [Test]
        public void FullSchema_AcceptsNecFamiliesStructurally()
        {
            var effects = ById(Raw("cards-nec.xlsx")["EffectDef"]).Values.Where(r => (string)r["kind"] == "Composite").ToArray();
            Assert.AreEqual(5, effects.Length);
            foreach (var row in effects)
            {
                string extra = row.ContainsKey("limitScope")
                    ? ",\"limitScope\":\"" + row["limitScope"] + "\",\"limitCount\":" + Int(row["limitCount"]) + ",\"successRule\":\"" + row["successRule"] + "\""
                    : "";
                var input = new[] { new KeyValuePair<string, string>(SchemaTableNames.EffectDef, EffectJson((string)row["id"], ToJson(row["branches"]), extra)) };
                var result = GameDataLoader.LoadValidatedSchema(input, SchemaValidationOptions.StructuralOnly);
                var shape = result.Errors.Where(e => e.RecordId == (string)row["id"] && e.ErrorKind == SchemaErrorKind.RuleInvariantViolation).ToArray();
                CollectionAssert.IsEmpty(shape, string.Join(" | ", shape.Select(e => e.ToString())));
            }
        }

        [Test]
        public void FullSchema_RejectsTokenIdOutsideCreateToken()
        {
            const string json = "{\"rows\":[{\"id\":\"EFF.NEC.SK01\",\"displayName\":\"어둠의 방벽\",\"kind\":\"Shield\",\"amount\":5,\"tokenId\":\"RD15_M_NEC_TK01\"}]}";
            var result = GameDataLoader.LoadValidatedSchema(new[] { new KeyValuePair<string, string>(SchemaTableNames.EffectDef, json) }, SchemaValidationOptions.StructuralOnly);
            Assert.IsTrue(result.Errors.Any(e => e.RecordId == "EFF.NEC.SK01" && e.Field == "tokenId" && e.ErrorKind == SchemaErrorKind.ForbiddenField),
                string.Join(" | ", result.Errors.Select(e => e.ToString())));
        }

        [Test]
        public void FullSchema_RejectsReservedSlotEffectWithoutLeadingSacrifice()
        {
            string effect = EffectJson("EFF.NEC.GK06", AllySlots(Gk06Step));
            string Card(string effects) =>
                "{\"rows\":[{\"id\":\"RD15_C_NEC_GK06\",\"displayName\":\"후열 교대\",\"kind\":\"Skill\",\"classId\":\"CLASS.NEC\",\"cost\":1," + effects + "}]}";
            var bad = GameDataLoader.LoadValidatedSchema(new[]
            {
                new KeyValuePair<string, string>(SchemaTableNames.EffectDef, effect),
                new KeyValuePair<string, string>(SchemaTableNames.CardDef, Card("\"effectId\":\"EFF.NEC.GK06\"")),
            }, SchemaValidationOptions.StructuralOnly);
            Assert.IsTrue(bad.Errors.Any(e => e.RecordId == "RD15_C_NEC_GK06" && e.Field == "effectId" && e.ActualOrTargetValue == "EFF.NEC.GK06"),
                string.Join(" | ", bad.Errors.Select(e => e.ToString())));

            var good = GameDataLoader.LoadValidatedSchema(new[]
            {
                new KeyValuePair<string, string>(SchemaTableNames.EffectDef, effect),
                new KeyValuePair<string, string>(SchemaTableNames.CardDef, Card("\"effectIds\":[\"Sacrifice\",\"EFF.NEC.GK06\"]")),
            }, SchemaValidationOptions.StructuralOnly);
            Assert.IsFalse(good.Errors.Any(e => e.RecordId == "RD15_C_NEC_GK06" && e.ActualOrTargetValue == "EFF.NEC.GK06"),
                string.Join(" | ", good.Errors.Select(e => e.ToString())));
        }
    }
}
