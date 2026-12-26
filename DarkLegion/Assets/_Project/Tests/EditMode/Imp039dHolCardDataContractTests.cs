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
    /// IMP-039D (#194) HOL 카드 staging 계약과 RD-18 §6.8 (D-1 F11 확장·단일 Heal, D-2 F19, D-3 F20, FIX-01~07).
    /// 기대값은 RD-18 부록 §1(ID·이름·비용·참조·획득 풀)과 RD-15 R3-E(효과·수치·제약·Exhaust)에서 가져온다.
    /// 거부 사례 표는 tools/test_check_catalog_staging_hol_cards.py와 같다 (C# staging·전체 카탈로그·Python 판정 일치).
    /// 정적 데이터 계약만 검사한다. 회복 가능 대상 판정·Healed·다중 회복 선택·부활 필터·결과 Shield의 실행은 후속 런타임 책임이다.
    /// </summary>
    [Category("IMP_039D")]
    public class Imp039dHolCardDataContractTests
    {
        private const string CardsFile = "cards-hol.xlsx";
        private static readonly string[] ExhaustCodes = { "SK04", "SK05", "RK01", "RK02", "RK03", "RK04" };

        private static string Seq(string first, string second, string when = "{}") =>
            "[{\"target\":\"PreSelectedSequence\",\"when\":" + when + ",\"steps\":[" + first + "," + second + "]}]";

        private static string Revive(string step) => "[{\"target\":\"SelectedReviveCandidate\",\"when\":{},\"steps\":[" + step + "]}]";

        private static readonly string Sk02 = Seq("{\"op\":\"Damage\",\"to\":\"SelectedEnemy\",\"amount\":5,\"mode\":\"SkillDamageFormula\"}",
            "{\"op\":\"ApplyStatus\",\"to\":\"SelectedEnemy\",\"statusId\":\"STATUS_WEAK\",\"amount\":1,\"after\":\"Survived\"}");
        private static readonly string Sk06 = Seq("{\"op\":\"RemoveStatus\",\"to\":\"SelectedAlly\",\"statusId\":\"STATUS_POISON\",\"all\":true}",
            "{\"op\":\"Shield\",\"to\":\"SelectedAlly\",\"amount\":2}", "{\"precondition\":\"SelectedAllyHasStatus\"}");
        private static readonly string Sk07 = Seq("{\"op\":\"ApplyStatus\",\"to\":\"SelectedEnemy\",\"statusId\":\"STATUS_BIND\",\"amount\":1}",
            "{\"op\":\"Shield\",\"to\":\"SelectedAlly\",\"amount\":3}");
        private static readonly string Hk01 = Seq("{\"op\":\"Heal\",\"to\":\"SelectedHealableAlly\",\"amount\":3}",
            "{\"op\":\"Shield\",\"to\":\"SelectedHealableAlly\",\"amount\":2,\"after\":\"Healed\"}");
        private const string Hk03 = "[{\"target\":\"SelectedHealableAllies\",\"when\":{},\"minTargets\":1,\"maxTargets\":2,\"steps\":[{\"op\":\"Heal\",\"amount\":4}]}]";
        private static readonly string Hk04 = Seq("{\"op\":\"Heal\",\"to\":\"SelectedHealableAlly\",\"amount\":5}",
            "{\"op\":\"Draw\",\"to\":\"Player\",\"amount\":1,\"after\":\"Healed\"}");
        private static readonly string Rk01 = Revive("{\"op\":\"Revive\",\"candidateFilter\":\"EligibleOriginal\"}");
        private static readonly string Rk02 = Revive("{\"op\":\"Revive\",\"candidateFilter\":\"OriginalCostAtMost\",\"maxCost\":1}");
        private static readonly string Rk03 = Revive("{\"op\":\"Revive\",\"candidateFilter\":\"EligibleOriginal\",\"onRevived\":[{\"op\":\"Shield\",\"amount\":6}]}");
        private static readonly string Rk04 = Revive("{\"op\":\"Revive\",\"candidateFilter\":\"HasOwnOnReviveTrait\",\"onRevived\":[{\"op\":\"Shield\",\"amount\":3}]}");

        private static readonly Dictionary<string, string> Composites = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["EFF.HOL.SK02"] = Sk02, ["EFF.HOL.SK06"] = Sk06, ["EFF.HOL.SK07"] = Sk07,
            ["EFF.HOL.HK01"] = Hk01, ["EFF.HOL.HK03"] = Hk03, ["EFF.HOL.HK04"] = Hk04,
            ["EFF.HOL.RK01"] = Rk01, ["EFF.HOL.RK02"] = Rk02, ["EFF.HOL.RK03"] = Rk03, ["EFF.HOL.RK04"] = Rk04,
        };

        private static readonly Dictionary<string, (string kind, int amount, string scope, string filter)> Singles =
            new Dictionary<string, (string, int, string, string)>(StringComparer.Ordinal)
            {
                ["EFF.HOL.SK01"] = ("Shield", 2, "AllLivingAllyMonsters", "ShieldAbsorbAndExpire"),
                ["EFF.HOL.SK03"] = ("Damage", 7, "EnemyOne", "SkillDamageFormula"),
                ["EFF.HOL.SK04"] = ("Damage", 5, "AllEnemyMonsters", "SkillDamageFormula"),
                ["EFF.HOL.SK05"] = ("Shield", 5, "AllLivingAllyMonsters", "ShieldAbsorbAndExpire"),
                ["EFF.HOL.SK08"] = ("Shield", 7, "AllyOne", "ShieldAbsorbAndExpire"),
                ["EFF.HOL.HK02"] = ("Heal", 8, "SelectedHealableAlly", null),
            };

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

        private static CatalogStagingValidationResult ValidateAll(Action<Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>> edit = null)
        {
            var all = AllSheets();
            edit?.Invoke(all);
            return CatalogStagingValidator.Validate(all.Select(kv => ToDocument(kv.Key, kv.Value)).ToArray(), Imp039bEleCardDataContractTests.OfficialRegistry());
        }

        private static Dictionary<string, object> Row(Dictionary<string, List<Dictionary<string, object>>> t, string table, string id) =>
            t[table].First(r => (string)r["id"] == id);

        private static object ParseJson(string json) => Json.ParseExactIntegers(json);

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

        private static string Dump(IEnumerable<DataValidationError> errors) => string.Join(" | ", errors.Select(e => e.ToString()));

        private static bool Has(IEnumerable<DataValidationError> errors, string table, string id, string field, string fragment) =>
            errors.Any(e => e.Table == table && e.RecordId == id && (field == null || e.Field == field) && e.Reason.Contains(fragment));

        private static Dictionary<string, (string name, string kind, int cost, string reference, string pool)> AppendixHolCards()
        {
            var outMap = new Dictionary<string, (string, string, int, string, string)>(StringComparer.Ordinal);
            string section = "";
            foreach (string raw in File.ReadAllLines(Path.Combine(RepoRoot(), "docs", "redesign", "RD-18_부록_콘텐츠_ID_등록표.md")))
            {
                if (raw.StartsWith("## ", StringComparison.Ordinal)) { section = raw; continue; }
                if (!section.StartsWith("## 1.", StringComparison.Ordinal) || !raw.StartsWith("| `RD15_C_HOL_", StringComparison.Ordinal)) continue;
                string[] cols = raw.Trim().Trim('|').Split('|').Select(c => c.Trim()).ToArray();
                outMap[cols[0].Trim('`')] = (cols[1], cols[3], int.Parse(cols[4], CultureInfo.InvariantCulture), cols[5].Trim('`'), cols[6]);
            }
            return outMap;
        }

        // ---------- 1. 데이터 전수 대조 (T01·T14) ----------

        [Test]
        public void Workbook_MatchesRd18Appendix_34Cards_16Effects_2Pools_Exhaust6()
        {
            var official = AppendixHolCards();
            Assert.AreEqual(36, official.Count);
            var startIds = official.Where(kv => kv.Value.pool.StartsWith("시작 덱", StringComparison.Ordinal)).Select(kv => kv.Key).ToHashSet(StringComparer.Ordinal);
            CollectionAssert.AreEquivalent(new[] { "RD15_C_HOL_SM01", "RD15_C_HOL_SS01" }, startIds);

            var raw = Raw(CardsFile);
            CollectionAssert.AreEquivalent(new[] { "CardDef", "EffectDef", "PoolDef" }, raw.Keys);
            Assert.AreEqual(34, raw["CardDef"].Count);
            Assert.AreEqual(16, raw["EffectDef"].Count);
            Assert.AreEqual(2, raw["PoolDef"].Count);

            var cards = raw["CardDef"].ToDictionary(r => (string)r["id"], StringComparer.Ordinal);
            CollectionAssert.AreEquivalent(official.Keys.Except(startIds), cards.Keys);
            foreach (var kv in cards)
            {
                string cid = kv.Key;
                var row = kv.Value;
                var exp = official[cid];
                Assert.AreEqual(exp.name, row["displayName"], cid);
                Assert.AreEqual(exp.kind, row["kind"], cid);
                Assert.AreEqual("CLASS.HOL", row["classId"], cid);
                Assert.AreEqual(exp.cost, Convert.ToInt32(row["cost"], CultureInfo.InvariantCulture), cid);
                Assert.IsFalse(row.ContainsKey("effectIds"), cid);
                bool expectedExhaust = ExhaustCodes.Contains(cid.Substring("RD15_C_HOL_".Length));
                Assert.AreEqual(expectedExhaust, row.TryGetValue("exhaust", out object ex) && ex is bool b && b, cid);
                if (exp.kind == "Monster")
                {
                    Assert.AreEqual(exp.reference, row["monsterId"], cid);
                    Assert.IsFalse(row.ContainsKey("effectId"), cid);
                }
                else
                {
                    Assert.AreEqual(exp.reference, row["effectId"], cid);
                    Assert.IsFalse(row.ContainsKey("monsterId"), cid);
                }
            }
            Assert.AreEqual(6, cards.Values.Count(r => r.TryGetValue("exhaust", out object e) && e is bool x && x));

            var pools = raw["PoolDef"].ToDictionary(r => (string)r["id"], StringComparer.Ordinal);
            var classEntries = ((IReadOnlyList<object>)pools["POOL.CLASS.HOL"]["entries"]).Cast<string>().ToArray();
            var topEntries = ((IReadOnlyList<object>)pools["POOL.TOP.HOL"]["entries"]).Cast<string>().ToArray();
            Assert.AreEqual(32, classEntries.Length);
            Assert.AreEqual(32, classEntries.Distinct().Count());
            CollectionAssert.AreEquivalent(official.Where(kv => kv.Value.pool == "클래스 보상").Select(kv => kv.Key).Append("RD15_C_HOL_SS01"), classEntries);
            CollectionAssert.AreEqual(new[] { "RD15_C_HOL_TP01", "RD15_C_HOL_TP02", "RD15_C_HOL_TP03" }, topEntries);
        }

        [Test]
        public void Effects_16Rows_MatchOfficialSingleF11F19F20Contracts_AndStartCardsPreserved()
        {
            var effects = Raw(CardsFile)["EffectDef"].ToDictionary(r => (string)r["id"], StringComparer.Ordinal);
            CollectionAssert.AreEquivalent(Singles.Keys.Concat(Composites.Keys), effects.Keys);
            foreach (var kv in Singles)
            {
                var row = effects[kv.Key];
                var exp = kv.Value;
                Assert.AreEqual(exp.kind, row["kind"], kv.Key);
                Assert.AreEqual("Grant", row["applicationMode"], kv.Key);
                Assert.AreEqual(exp.amount, Convert.ToInt32(row["amount"], CultureInfo.InvariantCulture), kv.Key);
                Assert.AreEqual("CardPlayConfirmed", row["triggerEvent"], kv.Key);
                Assert.AreEqual(exp.scope, row["targetScope"], kv.Key);
                Assert.AreEqual(exp.filter, row.TryGetValue("sourceFilter", out object sf) ? sf : null, kv.Key);
                Assert.AreEqual(exp.filter == null ? 7 : 8, row.Count, kv.Key);
            }
            foreach (var kv in Composites)
            {
                var row = effects[kv.Key];
                Assert.AreEqual("Composite", row["kind"], kv.Key);
                Assert.AreEqual(ToJson(ParseJson(kv.Value)), ToJson(row["branches"]), kv.Key);
                Assert.AreEqual(4, row.Count, kv.Key);
            }

            var classes = Raw("classes.xlsx");
            Assert.AreEqual("EFF.HOL.LIGHT", Row(classes, "CardDef", "RD15_C_HOL_SS01")["effectId"]);
            Assert.AreEqual(ToJson(ParseJson("[{\"target\":\"SelectedLivingAlly\",\"when\":{\"hp\":\"Full\"},\"steps\":[{\"op\":\"Shield\",\"amount\":3}]},{\"target\":\"SelectedLivingAlly\",\"when\":{\"hp\":\"BelowMax\"},\"steps\":[{\"op\":\"Heal\",\"amount\":4}]}]")),
                ToJson(Row(classes, "EffectDef", "EFF.HOL.LIGHT")["branches"]));
            CollectionAssert.AreEqual(new[] { "RD15_C_HOL_SM01", "RD15_C_HOL_SS01", "RD15_C_COM_SS01", "RD15_C_COM_SS02", "RD15_C_COM_SS03" },
                ((IReadOnlyList<object>)Row(classes, "PoolDef", "POOL.START.HOL")["entries"]).Cast<string>().ToArray());
            Assert.IsTrue(ClassAbilityRules.Allows("NEU", ClassAbility.CombatHeal));
            Assert.IsFalse(ClassAbilityRules.Allows("NEU", ClassAbility.Revive));
            Assert.IsTrue(ClassAbilityRules.Allows("HOL", ClassAbility.Revive));
        }

        // ---------- 2. Staging 단독 · 전체 결합 산술 (T04·T07) ----------

        [Test]
        public void Staging_Alone_Pending56_Resolved50_And_Full_Pending20_Resolved727()
        {
            var alone = CatalogStagingValidator.Validate(new[] { ToDocument(CardsFile, Raw(CardsFile)) }, Imp039bEleCardDataContractTests.OfficialRegistry());
            Assert.IsTrue(alone.IsValid, Dump(alone.Errors));
            Assert.AreEqual(56, alone.PendingExternalReferences.Count);
            Assert.AreEqual(50, alone.ResolvedInternalReferenceCount); // effectId 16 + 클래스 풀 31 + TOP 3
            CollectionAssert.AreEquivalent(new Dictionary<string, int>
                {
                    ["classes.xlsx"] = 34 + 1, ["monsters-hol.xlsx"] = 18, ["statuses-buffs.xlsx"] = 3,
                },
                alone.PendingExternalReferences.GroupBy(p => p.OwnerDomain).ToDictionary(g => g.Key, g => g.Count()));

            var full = ValidateAll();
            Assert.AreEqual(17, AllSheets().Count); // IMP-039E: cards-common.xlsx, IMP-040E: monsters-common.xlsx, IMP-041A: enemies.xlsx, IMP-041B: bosses.xlsx, IMP-041C: encounters.xlsx, IMP-043B: run-events.xlsx 추가
            Assert.IsTrue(full.IsValid, Dump(full.Errors));
            // IMP-040D: 기존 20건 중 HOL 몬스터 19건 전량 해소 → CUR_001(cards-common.xlsx) 1건만 잔여
            // IMP-039E: CUR_001 해소, 공통 몬스터(monsters-common.xlsx) 7건 보류
            // IMP-040E: monsters-common.xlsx 제공으로 공통 몬스터 7건 해소 → 보류 0건
            CollectionAssert.IsEmpty(full.PendingExternalReferences);
            // IMP-040D: 기준 727 + HOL 몬스터 해소 19 + classId 19 + statusId 2 + 내부 16 = 783
            // IMP-039E: 783 + CUR_001 1 + 내부 44 + statusId 8 = 836, IMP-040E: 836 + 공통 몬스터 7 + 특성 참조 4 = 847
            // IMP-041A: 847 + 적 내부 11 + 적 외부 해소 8 = 866, IMP-041B: 866 + 보스 내부 9 + 보스 외부 해소 8 = 883
            // IMP-041C: 883 + 인카운터 원소 66(활성 42 + 대기 19 + 보스 본체 5) = 949
            Assert.AreEqual(727 + 19 + 19 + 2 + 16 + 1 + 44 + 8 + 7 + 4 + 11 + 8 + 9 + 8 + 66 + 49 + 6 + 30 + 11, full.ResolvedInternalReferenceCount); // IMP-043B: run-events 참조 49 → 998, FIX-QA-05 (#379): NodeBuff poolId 3·effectId 3 → 1004, IMP-109: +11 → 1045
        }

        // ---------- 3. 거부 사례 (staging, Python REJECTIONS와 같은 표) ----------

        private static Action<Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>> Card(string id, string key, object value) =>
            all => { var r = Row(all[CardsFile], "CardDef", id); if (value == null) r.Remove(key); else r[key] = value; };

        private static Action<Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>> Effect(string id, string key, object value) =>
            all => { var r = Row(all[CardsFile], "EffectDef", id); if (value == null) r.Remove(key); else r[key] = value; };

        private static Action<Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>> Branches(string id, string json) =>
            Effect(id, "branches", ParseJson(json));

        private static Action<Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>> ReplaceEffect(string id, params (string k, object v)[] fields) =>
            all =>
            {
                var effects = all[CardsFile]["EffectDef"];
                int i = effects.FindIndex(r => (string)r["id"] == id);
                var row = new Dictionary<string, object>(StringComparer.Ordinal) { ["id"] = id, ["displayName"] = effects[i]["displayName"] };
                foreach (var (k, v) in fields) row[k] = v;
                effects[i] = row;
            };

        private static readonly (string k, object v)[] SingleHeal =
            { ("kind", "Heal"), ("applicationMode", "Grant"), ("amount", 4.0), ("triggerEvent", "CardPlayConfirmed"), ("targetScope", "SelectedHealableAlly") };
        private static readonly (string k, object v)[] SingleShield =
            { ("kind", "Shield"), ("applicationMode", "Grant"), ("amount", 2.0), ("triggerEvent", "CardPlayConfirmed"), ("targetScope", "AllLivingAllyMonsters"), ("sourceFilter", "ShieldAbsorbAndExpire") };

        private sealed class Case
        {
            public string Name, Table, Id, Field, Fragment;
            public Action<Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>> Edit;
        }

        private static Case C(string name, Action<Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>> edit, string table, string id, string field, string fragment) =>
            new Case { Name = name, Edit = edit, Table = table, Id = id, Field = field, Fragment = fragment };

        private const string CardT = SchemaTableNames.CardDef;
        private const string EffT = SchemaTableNames.EffectDef;

        private static IEnumerable<Case> Rejections()
        {
            // 공식 ID·수치·비용 변경
            yield return C("card cost", Card("RD15_C_HOL_SK01", "cost", 2.0), CardT, "RD15_C_HOL_SK01", "cost", "공식 HOL 카드");
            yield return C("card name", Card("RD15_C_HOL_NM01", "displayName", "이단자"), CardT, "RD15_C_HOL_NM01", "displayName", "공식 HOL 카드");
            yield return C("card monsterId", Card("RD15_C_HOL_TP01", "monsterId", "RD15_M_HOL_TP02"), CardT, "RD15_C_HOL_TP01", "monsterId", "공식 HOL 카드");
            yield return C("unknown hol card", all => all[CardsFile]["CardDef"].Add(new Dictionary<string, object>(StringComparer.Ordinal)
                { ["id"] = "RD15_C_HOL_SK09", ["displayName"] = "임의", ["kind"] = "Skill", ["classId"] = "CLASS.HOL", ["cost"] = 1.0, ["effectId"] = "EFF.HOL.SK01" }),
                CardT, "RD15_C_HOL_SK09", "id", "공식 HOL 카드 34종");
            yield return C("single amount", Effect("EFF.HOL.SK03", "amount", 8.0), EffT, "EFF.HOL.SK03", "amount", "공식 HOL 효과");
            yield return C("single scope", Effect("EFF.HOL.SK01", "targetScope", "AllyOne"), EffT, "EFF.HOL.SK01", "targetScope", "공식 HOL 효과");
            yield return C("unknown hol effect", all =>
            {
                var row = new Dictionary<string, object>(StringComparer.Ordinal) { ["id"] = "EFF.HOL.SK09", ["displayName"] = "임의" };
                foreach (var (k, v) in SingleShield) row[k] = v;
                all[CardsFile]["EffectDef"].Add(row);
            }, EffT, "EFF.HOL.SK09", "id", "공식 HOL 효과 16종");
            // F11 형태 바꿔치기
            yield return C("SK02 as SK07 form", Branches("EFF.HOL.SK02", Sk07), EffT, "EFF.HOL.SK02", "branches", "공식 HOL 효과");
            yield return C("SK02 as ELE GK08 form", Branches("EFF.HOL.SK02", Sk02.Replace("\"when\":{}", "\"when\":{\"precondition\":\"LivingAllyFusionResult\"}")),
                EffT, "EFF.HOL.SK02", "branches", "공식 HOL 효과");
            yield return C("HK04 as HK01 form", Branches("EFF.HOL.HK04", Hk01), EffT, "EFF.HOL.HK04", "branches", "공식 HOL 효과");
            yield return C("SK02 weak amount", Branches("EFF.HOL.SK02", Sk02.Replace("\"amount\":1,", "\"amount\":2,")), EffT, "EFF.HOL.SK02", "branches", "공식 HOL 효과");
            yield return C("SK07 bind -> stun", Branches("EFF.HOL.SK07", Sk07.Replace("STATUS_BIND", "STATUS_STUN")), EffT, "EFF.HOL.SK07", "branches", "공식 HOL 효과");
            yield return C("SK06 poison -> burn", Branches("EFF.HOL.SK06", Sk06.Replace("STATUS_POISON", "STATUS_BURN")), EffT, "EFF.HOL.SK06", "branches", "공식 HOL 효과");
            // 잘못된 Healed·Survived 조건
            yield return C("SK02 after Healed", Branches("EFF.HOL.SK02", Sk02.Replace("Survived", "Healed")), EffT, "EFF.HOL.SK02", "branches[0].steps[1].after", "선행 피해 결과 조건");
            yield return C("HK01 after Survived", Branches("EFF.HOL.HK01", Hk01.Replace("Healed", "Survived")), EffT, "EFF.HOL.HK01", "branches[0].steps[1].after", "선행 회복 결과 조건");
            yield return C("HK04 after missing", Branches("EFF.HOL.HK04", Hk04.Replace(",\"after\":\"Healed\"", "")), EffT, "EFF.HOL.HK04", "branches[0].steps[1]", "필수·금지 필드");
            yield return C("SK07 after Healed", Branches("EFF.HOL.SK07", Sk07.Replace("\"amount\":3}", "\"amount\":3,\"after\":\"Healed\"}")), EffT, "EFF.HOL.SK07", "branches[0].steps[1]", "필수·금지 필드");
            yield return C("HK01 when precondition", Branches("EFF.HOL.HK01", Hk01.Replace("\"when\":{}", "\"when\":{\"precondition\":\"SelectedAllyHasStatus\"}")),
                EffT, "EFF.HOL.HK01", "branches[0].when", "분기 조건");
            // 잘못된 회복 대상
            yield return C("HK01 to SelectedAlly", Branches("EFF.HOL.HK01", Hk01.Replace("\"to\":\"SelectedHealableAlly\",\"amount\":3", "\"to\":\"SelectedAlly\",\"amount\":3")),
                EffT, "EFF.HOL.HK01", "branches[0].steps", "승인된 순차 효과 형태");
            yield return C("HK02 scope AllyOne", Effect("EFF.HOL.HK02", "targetScope", "AllyOne"), EffT, "EFF.HOL.HK02", "targetScope", "공식 HOL 효과");
            yield return C("healable scope on shield", Effect("EFF.HOL.SK08", "targetScope", "SelectedHealableAlly"), EffT, "EFF.HOL.SK08", "targetScope", "Heal 전용");
            yield return C("HK02 extra field", Effect("EFF.HOL.HK02", "sourceFilter", "ShieldAbsorbAndExpire"), EffT, "EFF.HOL.HK02", "sourceFilter", "승인되지 않은 필드");
            // F19 HK03
            yield return C("HK03 minTargets 0", Branches("EFF.HOL.HK03", Hk03.Replace("\"minTargets\":1", "\"minTargets\":0")), EffT, "EFF.HOL.HK03", "branches[0].minTargets", "minTargets");
            yield return C("HK03 maxTargets 3", Branches("EFF.HOL.HK03", Hk03.Replace("\"maxTargets\":2", "\"maxTargets\":3")), EffT, "EFF.HOL.HK03", "branches[0].maxTargets", "maxTargets");
            yield return C("HK03 maxTargets missing", Branches("EFF.HOL.HK03", Hk03.Replace("\"maxTargets\":2,", "")), EffT, "EFF.HOL.HK03", "branches[0].maxTargets", "maxTargets");
            yield return C("HK03 heal 5", Branches("EFF.HOL.HK03", Hk03.Replace("\"amount\":4", "\"amount\":5")), EffT, "EFF.HOL.HK03", "branches", "공식 HOL 효과");
            yield return C("HK03 op Shield", Branches("EFF.HOL.HK03", Hk03.Replace("\"op\":\"Heal\"", "\"op\":\"Shield\"")), EffT, "EFF.HOL.HK03", "branches[0].steps[0].op", "승인된 단계 연산");
            yield return C("HK03 extra step field", Branches("EFF.HOL.HK03", Hk03.Replace("\"op\":\"Heal\",", "\"op\":\"Heal\",\"to\":\"SelectedHealableAlly\",")),
                EffT, "EFF.HOL.HK03", "branches[0].steps[0]", "필수·금지 필드");
            yield return C("HK03 limit", Branches("EFF.HOL.HK03", Hk03.Replace("\"when\":{},", "\"when\":{},\"limit\":\"OncePerEntity\",")), EffT, "EFF.HOL.HK03", "branches[0]", "분기 객체 또는 필드");
            yield return C("HK03 extra branch", Branches("EFF.HOL.HK03", "[" + Hk03.Trim('[', ']') + "," + Hk03.Trim('[', ']') + "]"), EffT, "EFF.HOL.HK03", "branches", "분기 1개");
            yield return C("HK03 as single Heal", ReplaceEffect("EFF.HOL.HK03", SingleHeal), EffT, "EFF.HOL.HK03", "kind", "공식 HOL 효과");
            yield return C("HK03 as F11 heal", Branches("EFF.HOL.HK03", Seq("{\"op\":\"Heal\",\"to\":\"SelectedHealableAlly\",\"amount\":4}",
                "{\"op\":\"Shield\",\"to\":\"SelectedHealableAlly\",\"amount\":1,\"after\":\"Healed\"}")), EffT, "EFF.HOL.HK03", "branches", "공식 HOL 효과");
            // F20 RK01~04
            yield return C("RK02 maxCost 2", Branches("EFF.HOL.RK02", Rk02.Replace("\"maxCost\":1", "\"maxCost\":2")), EffT, "EFF.HOL.RK02", "branches", "공식 HOL 효과");
            yield return C("RK02 maxCost missing", Branches("EFF.HOL.RK02", Rk02.Replace(",\"maxCost\":1", "")), EffT, "EFF.HOL.RK02", "branches[0].steps[0].maxCost", "maxCost");
            yield return C("RK01 maxCost extra", Branches("EFF.HOL.RK01", Rk01.Replace("\"EligibleOriginal\"", "\"EligibleOriginal\",\"maxCost\":1")), EffT, "EFF.HOL.RK01", "branches[0].steps[0].maxCost", "maxCost");
            yield return C("RK04 filter swap", Branches("EFF.HOL.RK04", Rk04.Replace("HasOwnOnReviveTrait", "EligibleOriginal")), EffT, "EFF.HOL.RK04", "branches", "공식 HOL 효과");
            yield return C("RK01 unknown filter", Branches("EFF.HOL.RK01", Rk01.Replace("EligibleOriginal", "AnyRevive")), EffT, "EFF.HOL.RK01", "branches[0].steps[0].candidateFilter", "candidateFilter");
            yield return C("RK03 shield 5", Branches("EFF.HOL.RK03", Rk03.Replace("\"amount\":6", "\"amount\":5")), EffT, "EFF.HOL.RK03", "branches", "공식 HOL 효과");
            yield return C("RK04 shield 4", Branches("EFF.HOL.RK04", Rk04.Replace("\"amount\":3", "\"amount\":4")), EffT, "EFF.HOL.RK04", "branches", "공식 HOL 효과");
            yield return C("RK03 onRevived target", Branches("EFF.HOL.RK03", Rk03.Replace("{\"op\":\"Shield\",", "{\"op\":\"Shield\",\"to\":\"SelectedAlly\",")),
                EffT, "EFF.HOL.RK03", "branches[0].steps[0].onRevived", "부활한 결과 개체");
            yield return C("RK03 onRevived heal", Branches("EFF.HOL.RK03", Rk03.Replace("{\"op\":\"Shield\",", "{\"op\":\"Heal\",")),
                EffT, "EFF.HOL.RK03", "branches[0].steps[0].onRevived", "부활한 결과 개체");
            yield return C("RK01 onRevived extra", Branches("EFF.HOL.RK01", Rk03), EffT, "EFF.HOL.RK01", "branches", "공식 HOL 효과");
            yield return C("RK01 op", Branches("EFF.HOL.RK01", Rk01.Replace("\"op\":\"Revive\"", "\"op\":\"Summon\"")), EffT, "EFF.HOL.RK01", "branches[0].steps[0].op", "승인된 단계 연산");
            yield return C("RK01 as F19", Branches("EFF.HOL.RK01", Hk03), EffT, "EFF.HOL.RK01", "branches", "공식 HOL 효과");
            yield return C("RK01 card HandlerId", Card("RD15_C_HOL_RK01", "effectId", "Revive"), CardT, "RD15_C_HOL_RK01", "effectId", "공식 HOL 카드");
            yield return C("RK01 card effectIds", all =>
            {
                var r = Row(all[CardsFile], "CardDef", "RD15_C_HOL_RK01");
                r.Remove("effectId");
                r["effectIds"] = new List<object> { "Revive", "EFF.HOL.RK03" };
            }, CardT, "RD15_C_HOL_RK01", "effectIds", "승인되지 않은 필드");
            yield return C("SK01 as composite", ReplaceEffect("EFF.HOL.SK01", ("kind", "Composite"), ("branches", ParseJson(Hk03))), EffT, "EFF.HOL.SK01", "kind", "공식 HOL 효과");
            yield return C("SK06 as single", ReplaceEffect("EFF.HOL.SK06", SingleShield), EffT, "EFF.HOL.SK06", "kind", "공식 HOL 효과");
            // Exhaust (FIX-05)
            yield return C("RK01 exhaust missing", Card("RD15_C_HOL_RK01", "exhaust", null), CardT, "RD15_C_HOL_RK01", "exhaust", "exhaust");
            yield return C("SK04 exhaust missing", Card("RD15_C_HOL_SK04", "exhaust", null), CardT, "RD15_C_HOL_SK04", "exhaust", "exhaust");
            yield return C("SK01 exhaust added", Card("RD15_C_HOL_SK01", "exhaust", true), CardT, "RD15_C_HOL_SK01", "exhaust", "Exhaust");
            yield return C("NM01 exhaust added", Card("RD15_C_HOL_NM01", "exhaust", true), CardT, "RD15_C_HOL_NM01", "exhaust", "Exhaust");
            yield return C("RK01 swap effect no exhaust", all => { Card("RD15_C_HOL_RK01", "effectId", "EFF.HOL.SK01")(all); Card("RD15_C_HOL_RK01", "exhaust", null)(all); },
                CardT, "RD15_C_HOL_RK01", "exhaust", "공식 HOL 카드");
            yield return C("SK01 card references RK01", Card("RD15_C_HOL_SK01", "effectId", "EFF.HOL.RK01"), CardT, "RD15_C_HOL_SK01", "exhaust", "EFF.HOL.RK01");
            // 풀·시작 카드·도메인
            yield return C("TOP card in class pool", all => ((List<object>)Row(all[CardsFile], "PoolDef", "POOL.CLASS.HOL")["entries"]).Add("RD15_C_HOL_TP01"),
                SchemaTableNames.PoolDef, "POOL.CLASS.HOL", "entries[32]", "TOP");
        }

        [Test]
        public void Staging_Rejections_ReportExactLocationAndReason()
        {
            Assert.IsTrue(ValidateAll().IsValid);
            foreach (var c in Rejections())
            {
                var result = ValidateAll(c.Edit);
                Assert.IsFalse(result.IsValid, c.Name);
                Assert.IsTrue(Has(result.Errors, c.Table, c.Id, c.Field, c.Fragment), $"{c.Name}: " + Dump(result.Errors));
            }
        }

        [Test]
        public void Staging_RejectsStartCardDuplicate_And_AllyMonsterDefInCardsHol()
        {
            var dup = ValidateAll(all => all[CardsFile]["CardDef"].Add(new Dictionary<string, object>(StringComparer.Ordinal)
                { ["id"] = "RD15_C_HOL_SS01", ["displayName"] = "신성한 빛", ["kind"] = "Skill", ["classId"] = "CLASS.HOL", ["cost"] = 1.0, ["effectId"] = "EFF.HOL.LIGHT" }));
            Assert.IsFalse(dup.IsValid);
            Assert.IsTrue(dup.Errors.Any(e => e.Table == CardT && e.RecordId == "RD15_C_HOL_SS01"), Dump(dup.Errors));

            var monster = ValidateAll(all => all[CardsFile]["AllyMonsterDef"] = new List<Dictionary<string, object>>
            {
                new Dictionary<string, object>(StringComparer.Ordinal)
                { ["id"] = "RD15_M_HOL_NM01", ["displayName"] = "이단 심판관", ["kind"] = "Normal", ["classId"] = "CLASS.HOL", ["hp"] = 6.0, ["atk"] = 4.0, ["def"] = 0.0 },
            });
            Assert.IsFalse(monster.IsValid);
            Assert.IsTrue(monster.Errors.Any(e => e.Table == SchemaTableNames.AllyMonsterDef && e.RecordId == CardsFile && e.Field == "table"), Dump(monster.Errors));
        }

        // ---------- 4. FIX-06 소유권·능력 권한 독립 검증 (staging) ----------

        private static void SetNecEffect(Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>> all, string id, params (string k, object v)[] fields)
        {
            var effects = all["cards-nec.xlsx"]["EffectDef"];
            int i = effects.FindIndex(r => (string)r["id"] == id);
            var row = new Dictionary<string, object>(StringComparer.Ordinal) { ["id"] = id, ["displayName"] = effects[i]["displayName"] };
            foreach (var (k, v) in fields) row[k] = v;
            effects[i] = row;
        }

        [Test]
        public void Fix06_OwnershipAndAbility_CheckedIndependently_Staging()
        {
            var own = ValidateAll(all => Row(all["cards-nec.xlsx"], "CardDef", "RD15_C_NEC_SK01")["effectId"] = "EFF.HOL.HK02");
            Assert.IsTrue(Has(own.Errors, CardT, "RD15_C_NEC_SK01", "effectId", "'EFF.HOL.HK02'는 CLASS.HOL 카드만"), Dump(own.Errors));

            foreach (var fields in new[]
            {
                SingleHeal,
                new (string, object)[] { ("kind", "Composite"), ("branches", ParseJson(Hk03)) },
                new (string, object)[] { ("kind", "Composite"), ("branches", ParseJson(Hk01)) },
            })
            {
                var heal = ValidateAll(all => SetNecEffect(all, "EFF.NEC.SK01", fields));
                Assert.IsTrue(heal.Errors.Any(e => e.Table == CardT && e.RecordId == "RD15_C_NEC_SK01" && e.Reason.Contains("CombatHeal")), Dump(heal.Errors));
            }

            var revive = ValidateAll(all => SetNecEffect(all, "EFF.NEC.SK01", ("kind", "Composite"), ("branches", ParseJson(Rk03))));
            Assert.IsTrue(revive.Errors.Any(e => e.Table == CardT && e.RecordId == "RD15_C_NEC_SK01" && e.Reason.Contains("Revive")), Dump(revive.Errors));

            var neuRevive = ValidateAll(all =>
            {
                SetNecEffect(all, "EFF.NEC.SK01", ("kind", "Composite"), ("branches", ParseJson(Rk01)));
                Row(all["cards-nec.xlsx"], "CardDef", "RD15_C_NEC_SK01")["classId"] = "CLASS.NEU";
            });
            Assert.IsTrue(neuRevive.Errors.Any(e => e.Table == CardT && e.RecordId == "RD15_C_NEC_SK01" && e.Reason.Contains("Revive")), Dump(neuRevive.Errors));

            var neuHeal = ValidateAll(all =>
            {
                var card = Row(all["cards-nec.xlsx"], "CardDef", "RD15_C_NEC_SK01");
                card["classId"] = "CLASS.NEU";
                card["effectId"] = "EFF.HOL.HK02";
            });
            Assert.IsTrue(Has(neuHeal.Errors, CardT, "RD15_C_NEC_SK01", "effectId", "'EFF.HOL.HK02'는 CLASS.HOL 카드만"), Dump(neuHeal.Errors));
            Assert.IsFalse(neuHeal.Errors.Any(e => e.Table == CardT && e.RecordId == "RD15_C_NEC_SK01" && e.Reason.Contains("CombatHeal")), Dump(neuHeal.Errors));

            var ele = ValidateAll(all => Row(all["cards-ele.xlsx"], "CardDef", "RD15_C_ELE_SK01")["effectId"] = "EFF.HOL.SK01");
            Assert.IsTrue(Has(ele.Errors, CardT, "RD15_C_ELE_SK01", "effectId", "'EFF.HOL.SK01'는 CLASS.HOL 카드만"), Dump(ele.Errors));

            foreach (string eid in new[] { "EFF.HOL.HK01", "EFF.HOL.HK03", "EFF.HOL.RK01" })
            {
                var mon = ValidateAll(all => Row(all["monsters-ele.xlsx"], "AllyMonsterDef", "RD15_M_ELE_NM01")["effectId"] = eid);
                Assert.IsTrue(Has(mon.Errors, SchemaTableNames.AllyMonsterDef, "RD15_M_ELE_NM01", "effectId", "스킬 카드의 effectId 단독"), eid + ": " + Dump(mon.Errors));
                var mcard = ValidateAll(all => Row(all[CardsFile], "CardDef", "RD15_C_HOL_NM01")["effectId"] = eid);
                Assert.IsTrue(Has(mcard.Errors, CardT, "RD15_C_HOL_NM01", "effectId", "스킬 카드의 effectId 단독"), eid + ": " + Dump(mcard.Errors));
            }
        }

        // ---------- 5. 전체 카탈로그(DataSchemaValidator) 판정 일치 (FIX-07) ----------

        private static DataRow MakeRow(params (string k, object v)[] pairs)
        {
            var dict = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (var (k, v) in pairs) dict[k] = v;
            return new DataRow(dict);
        }

        private static DataRow EffectRow(string id, string json) => MakeRow(("id", id), ("displayName", id), ("kind", "Composite"), ("branches", ParseJson(json)));

        private static Dictionary<string, List<DataRow>> BuildFullWithHol()
        {
            var tables = DataSchemaValidationTests.BuildValidFullCatalogRows();
            tables[SchemaTableNames.StatusDef].AddRange(new[]
            {
                MakeRow(("id", "STATUS_WEAK"), ("displayName", "약화"), ("kind", "Weak")),
                MakeRow(("id", "STATUS_POISON"), ("displayName", "독"), ("kind", "Poison"), ("maxStacks", 20.0)),
                MakeRow(("id", "STATUS_BIND"), ("displayName", "속박"), ("kind", "Bind")),
            });
            tables[SchemaTableNames.EffectDef].AddRange(Composites.Select(kv => EffectRow(kv.Key, kv.Value)));
            tables[SchemaTableNames.EffectDef].Add(MakeRow(("id", "EFF.HOL.HK02"), ("displayName", "봉합의 성언"), ("kind", "Heal"), ("applicationMode", "Grant"),
                ("amount", 8.0), ("triggerEvent", "CardPlayConfirmed"), ("targetScope", "SelectedHealableAlly")));
            // 기존 유효 스킬 카드를 HOL 스킬로 치환 (총 카드 수 182 유지)
            int idx = tables[SchemaTableNames.CardDef].FindIndex(r => r.Str("kind") == "Skill");
            var hol = new (string id, string name, double cost, string effect, bool exhaust)[]
            {
                ("RD15_C_HOL_HK01", "응급 축도", 1, "EFF.HOL.HK01", false),
                ("RD15_C_HOL_HK02", "봉합의 성언", 2, "EFF.HOL.HK02", false),
                ("RD15_C_HOL_HK03", "나누는 은총", 2, "EFF.HOL.HK03", false),
                ("RD15_C_HOL_RK01", "부활의 기도", 2, "EFF.HOL.RK01", true),
                ("RD15_C_HOL_RK02", "새벽의 호명", 1, "EFF.HOL.RK02", true),
            };
            for (int i = 0; i < hol.Length; i++)
            {
                var pairs = new List<(string, object)> { ("id", hol[i].id), ("displayName", hol[i].name), ("kind", "Skill"), ("classId", "CLASS.HOL"), ("cost", hol[i].cost), ("effectId", hol[i].effect) };
                if (hol[i].exhaust) pairs.Add(("exhaust", true));
                tables[SchemaTableNames.CardDef][idx + i] = MakeRow(pairs.ToArray());
            }
            return tables;
        }

        private static SchemaValidationResult ValidateFull(Dictionary<string, List<DataRow>> tables)
        {
            var sheets = DataSchemaValidationTests.Sheets(tables);
            return DataSchemaValidator.Validate(new GameData(sheets), SchemaValidationOptions.LegacyFullCatalog);
        }

        private static void ReplaceRow(List<DataRow> rows, string id, DataRow row) => rows[rows.FindIndex(r => r.Str("id") == id)] = row;

        [Test]
        public void FullCatalog_AcceptsHolContracts_AndRejectsSameCasesAsStaging()
        {
            var ok = ValidateFull(BuildFullWithHol());
            Assert.IsTrue(ok.IsValid, Dump(ok.Errors));

            var effectCases = new (string name, string id, DataRow row, string field, string fragment)[]
            {
                ("HK01 after Survived", "EFF.HOL.HK01", EffectRow("EFF.HOL.HK01", Hk01.Replace("Healed", "Survived")), "branches[0].steps[1].after", "선행 회복 결과 조건"),
                ("SK02 after Healed", "EFF.HOL.SK02", EffectRow("EFF.HOL.SK02", Sk02.Replace("Survived", "Healed")), "branches[0].steps[1].after", "선행 피해 결과 조건"),
                ("SK02 as ELE GK08 form", "EFF.HOL.SK02", EffectRow("EFF.HOL.SK02", Sk02.Replace("\"when\":{}", "\"when\":{\"precondition\":\"LivingAllyFusionResult\"}")), "branches", "공식 HOL 효과"),
                ("HK03 minTargets 0", "EFF.HOL.HK03", EffectRow("EFF.HOL.HK03", Hk03.Replace("\"minTargets\":1", "\"minTargets\":0")), "branches[0].minTargets", "minTargets"),
                ("HK03 maxTargets 3", "EFF.HOL.HK03", EffectRow("EFF.HOL.HK03", Hk03.Replace("\"maxTargets\":2", "\"maxTargets\":3")), "branches[0].maxTargets", "maxTargets"),
                ("RK02 maxCost 2", "EFF.HOL.RK02", EffectRow("EFF.HOL.RK02", Rk02.Replace("\"maxCost\":1", "\"maxCost\":2")), "branches", "공식 HOL 효과"),
                ("RK01 maxCost extra", "EFF.HOL.RK01", EffectRow("EFF.HOL.RK01", Rk01.Replace("\"EligibleOriginal\"", "\"EligibleOriginal\",\"maxCost\":1")), "branches[0].steps[0].maxCost", "maxCost"),
                ("RK03 onRevived target", "EFF.HOL.RK03", EffectRow("EFF.HOL.RK03", Rk03.Replace("{\"op\":\"Shield\",", "{\"op\":\"Shield\",\"to\":\"SelectedAlly\",")), "branches[0].steps[0].onRevived", "부활한 결과 개체"),
                ("HK03 as single Heal", "EFF.HOL.HK03", MakeRow(new[] { ("id", (object)"EFF.HOL.HK03"), ("displayName", "나누는 은총") }.Concat(SingleHeal).ToArray()), "kind", "공식 HOL 효과"),
                ("HK02 scope AllyOne", "EFF.HOL.HK02", MakeRow(("id", "EFF.HOL.HK02"), ("displayName", "봉합의 성언"), ("kind", "Heal"), ("applicationMode", "Grant"),
                    ("amount", 8.0), ("triggerEvent", "CardPlayConfirmed"), ("targetScope", "AllyOne")), "targetScope", "공식 HOL 효과"),
            };
            foreach (var c in effectCases)
            {
                var t = BuildFullWithHol();
                ReplaceRow(t[SchemaTableNames.EffectDef], c.id, c.row);
                var r = ValidateFull(t);
                Assert.IsTrue(Has(r.Errors, EffT, c.id, c.field, c.fragment), $"full {c.name}: " + Dump(r.Errors));
            }

            // Exhaust 누락·추가, 비용 변경 (카드 고정)
            var tEx = BuildFullWithHol();
            ReplaceRow(tEx[CardT], "RD15_C_HOL_RK01", MakeRow(("id", "RD15_C_HOL_RK01"), ("displayName", "부활의 기도"), ("kind", "Skill"), ("classId", "CLASS.HOL"), ("cost", 2.0), ("effectId", "EFF.HOL.RK01")));
            Assert.IsTrue(Has(ValidateFull(tEx).Errors, CardT, "RD15_C_HOL_RK01", "exhaust", "exhaust"), "full RK01 exhaust");
            var tAdd = BuildFullWithHol();
            ReplaceRow(tAdd[CardT], "RD15_C_HOL_HK01", MakeRow(("id", "RD15_C_HOL_HK01"), ("displayName", "응급 축도"), ("kind", "Skill"), ("classId", "CLASS.HOL"), ("cost", 1.0), ("effectId", "EFF.HOL.HK01"), ("exhaust", true)));
            Assert.IsTrue(Has(ValidateFull(tAdd).Errors, CardT, "RD15_C_HOL_HK01", "exhaust", "Exhaust"), "full HK01 exhaust added");
            var tCost = BuildFullWithHol();
            ReplaceRow(tCost[CardT], "RD15_C_HOL_HK02", MakeRow(("id", "RD15_C_HOL_HK02"), ("displayName", "봉합의 성언"), ("kind", "Skill"), ("classId", "CLASS.HOL"), ("cost", 1.0), ("effectId", "EFF.HOL.HK02")));
            Assert.IsTrue(Has(ValidateFull(tCost).Errors, CardT, "RD15_C_HOL_HK02", "cost", "공식 HOL 카드"), "full HK02 cost");

            // 능력 권한: NEC 카드가 비HOL 소유 F20·F19 효과 사용 → Revive·CombatHeal 거부, NEU 카드도 Revive 불가
            foreach (var (classId, json, ability) in new[] { ("CLASS.NEC", Rk01, "Revive"), ("CLASS.NEU", Rk01, "Revive"), ("CLASS.NEC", Hk03, "CombatHeal") })
            {
                var t = BuildFullWithHol();
                t[EffT].Add(EffectRow("EFF.NEC.CUSTOM", json));
                int sIdx = t[CardT].FindIndex(r => r.Str("kind") == "Skill" && !r.Str("id").StartsWith("RD15_C_HOL_", StringComparison.Ordinal));
                string sid = t[CardT][sIdx].Str("id");
                t[CardT][sIdx] = MakeRow(("id", sid), ("displayName", "우회"), ("kind", "Skill"), ("classId", classId), ("cost", 1.0), ("effectId", "EFF.NEC.CUSTOM"));
                var r = ValidateFull(t);
                Assert.IsTrue(r.Errors.Any(e => e.Table == CardT && e.RecordId == sid && e.Reason.Contains(ability)), $"full {classId} {ability}: " + Dump(r.Errors));
            }

            // NEU의 CombatHeal 권한으로 HOL 전용 효과 참조 불가 (소유권)
            var tNeu = BuildFullWithHol();
            int nIdx = tNeu[CardT].FindIndex(r => r.Str("kind") == "Skill" && !r.Str("id").StartsWith("RD15_C_HOL_", StringComparison.Ordinal));
            string nid = tNeu[CardT][nIdx].Str("id");
            tNeu[CardT][nIdx] = MakeRow(("id", nid), ("displayName", "우회"), ("kind", "Skill"), ("classId", "CLASS.NEU"), ("cost", 1.0), ("effectId", "EFF.HOL.HK02"));
            var rNeu = ValidateFull(tNeu);
            Assert.IsTrue(Has(rNeu.Errors, CardT, nid, "effectId", "'EFF.HOL.HK02'는 CLASS.HOL 카드만"), Dump(rNeu.Errors));
        }
    }
}
