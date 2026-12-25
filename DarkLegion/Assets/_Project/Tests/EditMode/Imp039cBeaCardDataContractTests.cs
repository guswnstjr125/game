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
    /// IMP-039C (#193) BEA 카드 staging 계약과 RD-18 §6.2·§6.4·§6.6 복합 효과(C1~C5, FIX-01~07).
    /// 기대값은 RD-18 부록 §1(ID·이름·비용·참조·획득 풀)과 RD-15 R3-D(효과·수치·제약)에서 가져온다.
    /// 거부 사례 표는 tools/test_check_catalog_staging_bea_cards.py와 같다 (C# staging·전체 카탈로그·Python 판정 일치).
    /// </summary>
    [Category("IMP_039C")]
    public class Imp039cBeaCardDataContractTests
    {
        private const string CardsFile = "cards-bea.xlsx";
        private static readonly string[] ExhaustCodes = { "GK01", "GK08" };

        private const string Sk02 = "[{\"target\":\"PreSelectedSequence\",\"when\":{},\"steps\":[{\"op\":\"Shield\",\"to\":\"SelectedAlly\",\"amount\":2},{\"op\":\"Draw\",\"to\":\"Player\",\"amount\":1}]}]";
        private const string Sk04 = "[{\"target\":\"SelectedLivingAlly\",\"when\":{},\"steps\":[{\"op\":\"AllyAtkAdd\",\"amount\":2,\"duration\":\"RoundEnd\"}],\"limit\":\"ActiveSameDefinition\"}]";
        private const string Sk08 = "[{\"target\":\"PreSelectedSequence\",\"when\":{},\"limit\":\"OncePerEntity\",\"steps\":[{\"op\":\"MaxHpAdd\",\"to\":\"SelectedAlly\",\"amount\":2,\"duration\":\"EntityOrBattleEnd\"},{\"op\":\"Shield\",\"to\":\"SelectedAlly\",\"amount\":3}]}]";
        private const string Gk01 = "[{\"target\":\"SelectedActiveIncompleteAlly\",\"when\":{},\"limit\":\"OncePerStage\",\"steps\":[{\"op\":\"AdvanceEvolutionProgress\",\"amount\":1}]}]";
        private const string Gk03 = "[{\"target\":\"SelectedEvolvedAlly\",\"when\":{},\"limit\":\"OncePerEntity\",\"steps\":[{\"op\":\"AllyAtkAdd\",\"amount\":3,\"duration\":\"EntityOrBattleEnd\"}]}]";
        private const string Gk04 = "[{\"target\":\"RoundAllyEvolution\",\"when\":{\"trigger\":\"FirstValidAllyEvolution\"},\"limit\":\"OncePerRoundRegistrationAndTrigger\",\"expireAt\":\"AfterRoundEndEvolution\",\"steps\":[{\"op\":\"Draw\",\"to\":\"Player\",\"amount\":2}]}]";
        private const string Gk06 = "[{\"target\":\"SelectedEnemy\",\"when\":{\"precondition\":\"LivingEvolvedAlly\"},\"steps\":[{\"op\":\"Damage\",\"amount\":8,\"mode\":\"SkillDamageFormula\"}]}]";
        private const string Gk07 = "[{\"target\":\"PreSelectedSequence\",\"when\":{},\"limit\":\"OncePerEntity\",\"steps\":[{\"op\":\"MaxHpAdd\",\"to\":\"SelectedEvolvableAlly\",\"amount\":3,\"duration\":\"EntityOrBattleEnd\"},{\"op\":\"Shield\",\"to\":\"SelectedEvolvableAlly\",\"amount\":3}]}]";
        private const string Gk08 = "[{\"target\":\"SelectedDiscardCard\",\"when\":{},\"steps\":[{\"op\":\"MoveToHand\",\"cardFilter\":\"OriginalMonsterCard\"}]}]";

        private static readonly Dictionary<string, string> Composites = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["EFF.BEA.SK02"] = Sk02,
            ["EFF.BEA.SK04"] = Sk04,
            ["EFF.BEA.SK08"] = Sk08,
            ["EFF.BEA.GK01"] = Gk01,
            ["EFF.BEA.GK03"] = Gk03,
            ["EFF.BEA.GK04"] = Gk04,
            ["EFF.BEA.GK06"] = Gk06,
            ["EFF.BEA.GK07"] = Gk07,
            ["EFF.BEA.GK08"] = Gk08,
        };

        private static readonly Dictionary<string, (string kind, int amount, string trigger, string scope, string filter, string status)> Singles =
            new Dictionary<string, (string, int, string, string, string, string)>(StringComparer.Ordinal)
            {
                ["EFF.BEA.SK01"] = ("Damage", 4, "CardPlayConfirmed", "EnemyOne", "SkillDamageFormula", null),
                ["EFF.BEA.SK03"] = ("ApplyStatus", 1, "CardPlayConfirmed", "AllEnemyMonsters", null, "STATUS_WEAK"),
                ["EFF.BEA.SK05"] = ("Shield", 5, "CardPlayConfirmed", "AllyOne", "ShieldAbsorbAndExpire", null),
                ["EFF.BEA.SK06"] = ("ApplyStatus", 2, "CardPlayConfirmed", "EnemyOne", null, "STATUS_POISON"),
                ["EFF.BEA.SK07"] = ("Damage", 3, "CardPlayConfirmed", "AllEnemyMonsters", "SkillDamageFormula", null),
                ["EFF.BEA.GK02"] = ("Shield", 7, "CardPlayConfirmed", "SelectedEvolvableAlly", "ShieldAbsorbAndExpire", null),
                ["EFF.BEA.GK05"] = ("Shield", 4, "CardPlayConfirmed", "AllEvolvableAllies", "ShieldAbsorbAndExpire", null),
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

        private static Dictionary<string, List<Dictionary<string, object>>> Raw(string file)
        {
            string path = Path.Combine(RepoRoot(), "DarkLegion", "CatalogStaging", file);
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

        private static CatalogStagingDocument Document(string file, Action<Dictionary<string, List<Dictionary<string, object>>>> edit = null)
        {
            var sheets = Raw(file);
            if (file == "relics.xlsx") NormalizeIntArrays(sheets);
            edit?.Invoke(sheets);
            var tables = new Dictionary<string, IReadOnlyList<DataRow>>(StringComparer.Ordinal);
            foreach (var kv in sheets)
                tables[kv.Key] = kv.Value.Select(r => new DataRow(new Dictionary<string, object>(r, StringComparer.Ordinal))).ToArray();
            return new CatalogStagingDocument(file, tables);
        }

        private static Dictionary<string, StaticContentKind> Registry() => Imp039bEleCardDataContractTests.OfficialRegistry();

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

        private static Dictionary<string, (string name, string kind, int cost, string reference, string pool)> AppendixBeaCards()
        {
            var outMap = new Dictionary<string, (string, string, int, string, string)>(StringComparer.Ordinal);
            string section = "";
            foreach (string raw in File.ReadAllLines(Path.Combine(RepoRoot(), "docs", "redesign", "RD-18_부록_콘텐츠_ID_등록표.md")))
            {
                if (raw.StartsWith("## ", StringComparison.Ordinal)) { section = raw; continue; }
                if (!section.StartsWith("## 1.", StringComparison.Ordinal) || !raw.StartsWith("| `RD15_C_BEA_", StringComparison.Ordinal)) continue;
                string[] cols = raw.Trim().Trim('|').Split('|').Select(c => c.Trim()).ToArray();
                outMap[cols[0].Trim('`')] = (cols[1], cols[3], int.Parse(cols[4], CultureInfo.InvariantCulture), cols[5].Trim('`'), cols[6]);
            }
            return outMap;
        }

        private static CatalogStagingValidationResult ValidateBeaWithClasses(
            Action<Dictionary<string, List<Dictionary<string, object>>>> editBea = null,
            Action<Dictionary<string, List<Dictionary<string, object>>>> editClasses = null,
            params CatalogStagingDocument[] extras)
        {
            var docs = new List<CatalogStagingDocument>
            {
                Document(CardsFile, editBea),
                Document("classes.xlsx", editClasses),
                Document("statuses-buffs.xlsx"),
            };
            docs.AddRange(extras);
            return CatalogStagingValidator.Validate(docs, Registry());
        }

        // ---------- 1. 데이터 전수 대조 (T01·T14) ----------

        [Test]
        public void Workbook_MatchesRd18Appendix_34Cards_16Effects_2Pools_AndNoEvoResultCards()
        {
            // 함정 6종은 Imp093TrapDataContractTests가 대조한다.
            var official = AppendixBeaCards().Where(kv => !TrapDataSchema.IsTrapCardId(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
            Assert.AreEqual(36, official.Count);
            var startIds = official.Where(kv => kv.Value.pool.StartsWith("시작 덱", StringComparison.Ordinal)).Select(kv => kv.Key).ToHashSet(StringComparer.Ordinal);
            CollectionAssert.AreEquivalent(new[] { "RD15_C_BEA_SM01", "RD15_C_BEA_SS01" }, startIds);

            var raw = Raw(CardsFile);
            CollectionAssert.AreEquivalent(new[] { "CardDef", "EffectDef", "PoolDef" }, raw.Keys);
            raw["CardDef"].RemoveAll(r => TrapDataSchema.IsTrapCardId((string)r["id"]));
            raw["EffectDef"].RemoveAll(r => TrapDataSchema.IsTrapEffectId((string)r["id"]));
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
                Assert.AreEqual("CLASS.BEA", row["classId"], cid);
                Assert.AreEqual(exp.cost, Convert.ToInt32(row["cost"], CultureInfo.InvariantCulture), cid);
                Assert.IsFalse(row.ContainsKey("effectIds"), cid);
                string suffix = cid.Substring("RD15_C_BEA_".Length);
                bool expectedExhaust = ExhaustCodes.Contains(suffix);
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

            // 진화 결과 EV01~07 독립 카드 미생성
            Assert.IsFalse(cards.Keys.Any(k => k.Contains("_EV")), "진화 결과 독립 카드 금지");

            // 보상 풀 2종
            var pools = raw["PoolDef"].ToDictionary(r => (string)r["id"], StringComparer.Ordinal);
            var classEntries = ((IReadOnlyList<object>)pools["POOL.CLASS.BEA"]["entries"]).Cast<string>().ToArray();
            var topEntries = ((IReadOnlyList<object>)pools["POOL.TOP.BEA"]["entries"]).Cast<string>().ToArray();
            Assert.AreEqual(38, classEntries.Length); // 32 + 함정 6 (DR-04)
            Assert.AreEqual(3, topEntries.Length);
            Assert.IsTrue(classEntries.Contains("RD15_C_BEA_SS01"));
            Assert.IsFalse(classEntries.Contains("RD15_C_BEA_SM01"));
            CollectionAssert.AreEquivalent(new[] { "RD15_C_BEA_TP01", "RD15_C_BEA_TP02", "RD15_C_BEA_TP03" }, topEntries);
            Assert.IsFalse(classEntries.Intersect(topEntries, StringComparer.Ordinal).Any());
        }

        [Test]
        public void Effects_16Rows_MatchApprovedSingleAndCompositeContracts()
        {
            var effects = Raw(CardsFile)["EffectDef"].Where(r => !TrapDataSchema.IsTrapEffectId((string)r["id"])).ToDictionary(r => (string)r["id"], StringComparer.Ordinal);
            Assert.AreEqual(16, effects.Count);
            CollectionAssert.AreEquivalent(Singles.Keys.Concat(Composites.Keys), effects.Keys);

            foreach (var kv in Singles)
            {
                var row = effects[kv.Key];
                var exp = kv.Value;
                Assert.AreEqual(exp.kind, row["kind"], kv.Key);
                Assert.AreEqual("Grant", row["applicationMode"], kv.Key);
                Assert.AreEqual(exp.amount, Convert.ToInt32(row["amount"], CultureInfo.InvariantCulture), kv.Key);
                Assert.AreEqual(exp.trigger, row["triggerEvent"], kv.Key);
                Assert.AreEqual(exp.scope, row["targetScope"], kv.Key);
                Assert.AreEqual(exp.filter, row.TryGetValue("sourceFilter", out object sf) ? sf : null, kv.Key);
                Assert.AreEqual(exp.status, row.TryGetValue("statusId", out object st) ? st : null, kv.Key);
                Assert.IsFalse(row.ContainsKey("branches"), kv.Key);
            }

            foreach (var kv in Composites)
            {
                var row = effects[kv.Key];
                Assert.AreEqual("Composite", row["kind"], kv.Key);
                Assert.AreEqual(ToJson(ParseJson(kv.Value)), ToJson(row["branches"]), kv.Key);
                Assert.IsFalse(row.ContainsKey("limitScope"), kv.Key);
                Assert.IsFalse(row.ContainsKey("limitCount"), kv.Key);
                Assert.IsFalse(row.ContainsKey("successRule"), kv.Key);
            }
        }

        // ---------- 2. Staging 단독 · 전체 결합 & PendingExternal 산술 (T04·T07) ----------

        [Test]
        public void Staging_Alone_And_FullDirectory_MatchExactPendingAndResolvedCounts()
        {
            var alone = CatalogStagingValidator.Validate(new[] { Document(CardsFile) }, Registry());
            Assert.IsTrue(alone.IsValid, Dump(alone.Errors));
            Assert.AreEqual(55 + 8, alone.PendingExternalReferences.Count);
            Assert.AreEqual(50 + 12, alone.ResolvedInternalReferenceCount); // IMP-093: 함정 카드→효과 6 + 풀→카드 6, 보류는 classId 6 + 상태 2
            Assert.AreEqual(18, alone.PendingExternalReferences.Count(p => p.OwnerDomain == "monsters-bea.xlsx"));

            string stagingDir = Path.Combine(RepoRoot(), "DarkLegion", "CatalogStaging");
            var allDocs = Directory.GetFiles(stagingDir, "*.xlsx").OrderBy(p => p, StringComparer.Ordinal)
                .Select(p => Document(Path.GetFileName(p))).ToArray();
            Assert.AreEqual(17, allDocs.Length); // IMP-040D: monsters-hol.xlsx, IMP-039E: cards-common.xlsx, IMP-040E: monsters-common.xlsx, IMP-041A: enemies.xlsx, IMP-041B: bosses.xlsx, IMP-041C: encounters.xlsx, IMP-043B: run-events.xlsx 추가
            var full = CatalogStagingValidator.Validate(allDocs, Registry());
            Assert.IsTrue(full.IsValid, Dump(full.Errors));
            // IMP-040D: 20 - HOL 몬스터 19 = 1 (CUR_001), 해소 727 + 19 + classId 19 + statusId 2 + 내부 16 = 783
            // IMP-039E: CUR_001 해소 → 공통 몬스터 7건 보류, 해소 783 + CUR_001 1 + 내부 44 + statusId 8 = 836
            // IMP-040E: 공통 몬스터 7건 해소 + 특성 참조 4건 → 보류 0, 해소 836 + 7 + 4 = 847
            // IMP-041A: 적 내부 참조 11 + 외부 해소 8 → 866, IMP-041B: 보스 내부 9 + 외부 해소 8 → 883
            // IMP-041C: 인카운터 enemyIds·queueEnemyIds 원소 66(활성 42 + 대기 19 + 보스 본체 5) 해소 → 949
            Assert.AreEqual(20 - 19 - 1 + 7 - 7, full.PendingExternalReferences.Count);
            Assert.AreEqual(727 + 19 + 19 + 2 + 16 + 1 + 44 + 8 + 7 + 4 + 11 + 8 + 9 + 8 + 66 + 49 + 6 + 30 + 11, full.ResolvedInternalReferenceCount); // IMP-109: startRelicId 4 + Starter effectId 4 + F3~F5 보스 하수인 3 = +11 -> 1045 // IMP-043B: run-events 참조 49 → 998, FIX-QA-05 (#379): NodeBuff poolId 3·effectId 3 → 1004
            Assert.AreEqual(0, full.PendingExternalReferences.Count(p => p.OwnerDomain == "monsters-bea.xlsx"));
        }

        // ---------- 3. C1~C5 & FIX-01~04 부정 검증 (staging) ----------

        [Test]
        public void Rejects_C1_Fix01_F7_ExhaustLimitAndFilterViolations()
        {
            // GK08 exhaust 누락 거부
            var noEx = ValidateBeaWithClasses(t => Row(t, "CardDef", "RD15_C_BEA_GK08").Remove("exhaust"));
            Assert.IsFalse(noEx.IsValid);
            Assert.IsTrue(noEx.Errors.Any(e => e.Table == SchemaTableNames.CardDef && e.RecordId == "RD15_C_BEA_GK08" && e.Field == "exhaust"), Dump(noEx.Errors));

            // GK08에 루트 한도/부분 한도 지정 거부
            var partialLimit = ValidateBeaWithClasses(t => Row(t, "EffectDef", "EFF.BEA.GK08")["limitScope"] = "Round");
            Assert.IsFalse(partialLimit.IsValid);
            Assert.IsTrue(partialLimit.Errors.Any(e => e.RecordId == "EFF.BEA.GK08"), Dump(partialLimit.Errors));

            var fullLimitOnGk08 = ValidateBeaWithClasses(t =>
            {
                var r = Row(t, "EffectDef", "EFF.BEA.GK08");
                r["limitScope"] = "Round";
                r["limitCount"] = 1.0;
                r["successRule"] = "CardMovedToHand";
            });
            Assert.IsFalse(fullLimitOnGk08.IsValid);
            Assert.IsTrue(fullLimitOnGk08.Errors.Any(e => e.RecordId == "EFF.BEA.GK08"), Dump(fullLimitOnGk08.Errors));

            // 잘못된 cardFilter 거부
            var badFilter = ValidateBeaWithClasses(t =>
                Row(t, "EffectDef", "EFF.BEA.GK08")["branches"] = ParseJson("[{\"target\":\"SelectedDiscardCard\",\"when\":{},\"steps\":[{\"op\":\"MoveToHand\",\"cardFilter\":\"FusionMaterialMonsterCard\"}]}]"));
            Assert.IsFalse(badFilter.IsValid);

            // FIX-01: 비-GK08 카드(NEC SK07)에 exhaust=true여도 F7 한도 생략 불가
            var necSk07NoLimit = CatalogStagingValidator.Validate(new[]
            {
                Document("cards-nec.xlsx", t =>
                {
                    Row(t, "CardDef", "RD15_C_NEC_SK07")["exhaust"] = true;
                    var eff = Row(t, "EffectDef", "EFF.NEC.SK07");
                    eff.Remove("limitScope");
                    eff.Remove("limitCount");
                    eff.Remove("successRule");
                }),
                Document("classes.xlsx"),
                Document("statuses-buffs.xlsx"),
                Document("monsters-nec.xlsx"),
            }, Registry());
            Assert.IsFalse(necSk07NoLimit.IsValid);
            Assert.IsTrue(necSk07NoLimit.Errors.Any(e => e.RecordId == "EFF.NEC.SK07" && e.Field == "limitScope"), Dump(necSk07NoLimit.Errors));
        }

        [Test]
        public void Rejects_C2_Fix02_F11_New3ShapesViolations()
        {
            // SK02: 잘못된 대상 / 음수 수치 / limit 추가 거부
            var badSk02Limit = ValidateBeaWithClasses(t =>
                Row(t, "EffectDef", "EFF.BEA.SK02")["branches"] = ParseJson("[{\"target\":\"PreSelectedSequence\",\"when\":{},\"limit\":\"OncePerEntity\",\"steps\":[{\"op\":\"Shield\",\"to\":\"SelectedAlly\",\"amount\":2},{\"op\":\"Draw\",\"to\":\"Player\",\"amount\":1}]}]"));
            Assert.IsFalse(badSk02Limit.IsValid);
            Assert.IsTrue(badSk02Limit.Errors.Any(e => e.RecordId == "EFF.BEA.SK02" && e.Field == "branches[0].limit"), Dump(badSk02Limit.Errors));

            // SK08: OncePerEntity 누락, ActiveSameDefinition 혼용, NextRoundEnd 수명 오기 거부
            var badSk08NoLimit = ValidateBeaWithClasses(t =>
                Row(t, "EffectDef", "EFF.BEA.SK08")["branches"] = ParseJson("[{\"target\":\"PreSelectedSequence\",\"when\":{},\"steps\":[{\"op\":\"MaxHpAdd\",\"to\":\"SelectedAlly\",\"amount\":2,\"duration\":\"EntityOrBattleEnd\"},{\"op\":\"Shield\",\"to\":\"SelectedAlly\",\"amount\":3}]}]"));
            Assert.IsFalse(badSk08NoLimit.IsValid);

            var badSk08Duration = ValidateBeaWithClasses(t =>
                Row(t, "EffectDef", "EFF.BEA.SK08")["branches"] = ParseJson("[{\"target\":\"PreSelectedSequence\",\"when\":{},\"limit\":\"OncePerEntity\",\"steps\":[{\"op\":\"MaxHpAdd\",\"to\":\"SelectedAlly\",\"amount\":2,\"duration\":\"NextRoundEnd\"},{\"op\":\"Shield\",\"to\":\"SelectedAlly\",\"amount\":3}]}]"));
            Assert.IsFalse(badSk08Duration.IsValid);

            // GK07: 대상 불일치(SelectedEvolvableAlly vs SelectedAlly) 거부
            var badGk07Target = ValidateBeaWithClasses(t =>
                Row(t, "EffectDef", "EFF.BEA.GK07")["branches"] = ParseJson("[{\"target\":\"PreSelectedSequence\",\"when\":{},\"limit\":\"OncePerEntity\",\"steps\":[{\"op\":\"MaxHpAdd\",\"to\":\"SelectedEvolvableAlly\",\"amount\":3,\"duration\":\"EntityOrBattleEnd\"},{\"op\":\"Shield\",\"to\":\"SelectedAlly\",\"amount\":3}]}]"));
            Assert.IsFalse(badGk07Target.IsValid);

            // MaxHpAdd 단일 kind 금지 유지
            var maxHpSingle = ValidateBeaWithClasses(t =>
            {
                var r = Row(t, "EffectDef", "EFF.BEA.SK08");
                r["kind"] = "MaxHpAdd";
                r.Remove("branches");
                r["amount"] = 2.0;
            });
            Assert.IsFalse(maxHpSingle.IsValid);
            Assert.IsTrue(maxHpSingle.Errors.Any(e => e.RecordId == "EFF.BEA.SK08" && e.Field == "kind"), Dump(maxHpSingle.Errors));
        }

        [Test]
        public void Rejects_C3_C4_C5_Fix03_Fix04_F16AndF17Violations()
        {
            // GK01 (F16): amount != 1, pathId 추가, OncePerStage 누락, exhaust 누락 거부
            Assert.IsFalse(ValidateBeaWithClasses(t => Row(t, "EffectDef", "EFF.BEA.GK01")["branches"] = ParseJson("[{\"target\":\"SelectedActiveIncompleteAlly\",\"when\":{},\"limit\":\"OncePerStage\",\"steps\":[{\"op\":\"AdvanceEvolutionProgress\",\"amount\":2}]}]")).IsValid);
            Assert.IsFalse(ValidateBeaWithClasses(t => Row(t, "EffectDef", "EFF.BEA.GK01")["branches"] = ParseJson("[{\"target\":\"SelectedActiveIncompleteAlly\",\"when\":{},\"limit\":\"OncePerStage\",\"steps\":[{\"op\":\"AdvanceEvolutionProgress\",\"amount\":1,\"pathId\":\"EVO.BEA.00\"}]}]")).IsValid);
            Assert.IsFalse(ValidateBeaWithClasses(t => Row(t, "EffectDef", "EFF.BEA.GK01")["branches"] = ParseJson("[{\"target\":\"SelectedActiveIncompleteAlly\",\"when\":{},\"steps\":[{\"op\":\"AdvanceEvolutionProgress\",\"amount\":1}]}]")).IsValid);
            var gk01NoEx = ValidateBeaWithClasses(t => Row(t, "CardDef", "RD15_C_BEA_GK01").Remove("exhaust"));
            Assert.IsFalse(gk01NoEx.IsValid);
            Assert.IsTrue(gk01NoEx.Errors.Any(e => e.Table == SchemaTableNames.CardDef && e.RecordId == "RD15_C_BEA_GK01" && e.Field == "exhaust"), Dump(gk01NoEx.Errors));

            // GK03 (F16): duration 오기, limit 누락, amount 오기 거부
            Assert.IsFalse(ValidateBeaWithClasses(t => Row(t, "EffectDef", "EFF.BEA.GK03")["branches"] = ParseJson("[{\"target\":\"SelectedEvolvedAlly\",\"when\":{},\"limit\":\"OncePerEntity\",\"steps\":[{\"op\":\"AllyAtkAdd\",\"amount\":3,\"duration\":\"RoundEnd\"}]}]")).IsValid);
            Assert.IsFalse(ValidateBeaWithClasses(t => Row(t, "EffectDef", "EFF.BEA.GK03")["branches"] = ParseJson("[{\"target\":\"SelectedEvolvedAlly\",\"when\":{},\"steps\":[{\"op\":\"AllyAtkAdd\",\"amount\":3,\"duration\":\"EntityOrBattleEnd\"}]}]")).IsValid);
            Assert.IsFalse(ValidateBeaWithClasses(t => Row(t, "EffectDef", "EFF.BEA.GK03")["branches"] = ParseJson("[{\"target\":\"SelectedEvolvedAlly\",\"when\":{},\"limit\":\"OncePerEntity\",\"steps\":[{\"op\":\"AllyAtkAdd\",\"amount\":4,\"duration\":\"EntityOrBattleEnd\"}]}]")).IsValid);

            // GK06 (F16): precondition 누락, limit 허용 금지, amount 오기 거부
            Assert.IsFalse(ValidateBeaWithClasses(t => Row(t, "EffectDef", "EFF.BEA.GK06")["branches"] = ParseJson("[{\"target\":\"SelectedEnemy\",\"when\":{},\"steps\":[{\"op\":\"Damage\",\"amount\":8,\"mode\":\"SkillDamageFormula\"}]}]")).IsValid);
            Assert.IsFalse(ValidateBeaWithClasses(t => Row(t, "EffectDef", "EFF.BEA.GK06")["branches"] = ParseJson("[{\"target\":\"SelectedEnemy\",\"when\":{\"precondition\":\"LivingEvolvedAlly\"},\"limit\":\"OncePerEntity\",\"steps\":[{\"op\":\"Damage\",\"amount\":8,\"mode\":\"SkillDamageFormula\"}]}]")).IsValid);
            Assert.IsFalse(ValidateBeaWithClasses(t => Row(t, "EffectDef", "EFF.BEA.GK06")["branches"] = ParseJson("[{\"target\":\"SelectedEnemy\",\"when\":{\"precondition\":\"LivingEvolvedAlly\"},\"steps\":[{\"op\":\"Damage\",\"amount\":7,\"mode\":\"SkillDamageFormula\"}]}]")).IsValid);

            // GK04 (F17): expireAt 누락, limit 오기, trigger 오기, 루트 한도 필드 추가, amount 오기 거부
            Assert.IsFalse(ValidateBeaWithClasses(t => Row(t, "EffectDef", "EFF.BEA.GK04")["branches"] = ParseJson("[{\"target\":\"RoundAllyEvolution\",\"when\":{\"trigger\":\"FirstValidAllyEvolution\"},\"limit\":\"OncePerRoundRegistrationAndTrigger\",\"steps\":[{\"op\":\"Draw\",\"to\":\"Player\",\"amount\":2}]}]")).IsValid);
            Assert.IsFalse(ValidateBeaWithClasses(t => Row(t, "EffectDef", "EFF.BEA.GK04")["branches"] = ParseJson("[{\"target\":\"RoundAllyEvolution\",\"when\":{\"trigger\":\"FirstValidAllyEvolution\"},\"limit\":\"OncePerRound\",\"expireAt\":\"AfterRoundEndEvolution\",\"steps\":[{\"op\":\"Draw\",\"to\":\"Player\",\"amount\":2}]}]")).IsValid);
            Assert.IsFalse(ValidateBeaWithClasses(t => Row(t, "EffectDef", "EFF.BEA.GK04")["branches"] = ParseJson("[{\"target\":\"RoundAllyEvolution\",\"when\":{},\"limit\":\"OncePerRoundRegistrationAndTrigger\",\"expireAt\":\"AfterRoundEndEvolution\",\"steps\":[{\"op\":\"Draw\",\"to\":\"Player\",\"amount\":2}]}]")).IsValid);
            Assert.IsFalse(ValidateBeaWithClasses(t => Row(t, "EffectDef", "EFF.BEA.GK04")["limitScope"] = "Round").IsValid);
            Assert.IsFalse(ValidateBeaWithClasses(t => Row(t, "EffectDef", "EFF.BEA.GK04")["branches"] = ParseJson("[{\"target\":\"RoundAllyEvolution\",\"when\":{\"trigger\":\"FirstValidAllyEvolution\"},\"limit\":\"OncePerRoundRegistrationAndTrigger\",\"expireAt\":\"AfterRoundEndEvolution\",\"steps\":[{\"op\":\"Draw\",\"to\":\"Player\",\"amount\":3}]}]")).IsValid);
        }

        // ---------- 4. FIX-05 (능력 권한 vs 소유권) & FIX-06 (7개 참조 위치) & FIX-07 (전체 카탈로그 동등성) ----------

        [Test]
        public void Rejects_Fix05_ClassAbilityVsOwnership_And_Fix06_StagingReferenceSites()
        {
            // FIX-05a: 타 클래스 카드(NEC)가 BEA 전용 효과(GK01) 참조 거부
            var necRef = ValidateBeaWithClasses(extras: new[]
            {
                Document("cards-nec.xlsx", t =>
                {
                    var card = Row(t, "CardDef", "RD15_C_NEC_SK01");
                    card["effectId"] = "EFF.BEA.GK01";
                    card["exhaust"] = true;
                }),
                Document("monsters-nec.xlsx"),
            });
            Assert.IsFalse(necRef.IsValid);
            Assert.IsTrue(necRef.Errors.Any(e => e.Table == SchemaTableNames.CardDef && e.RecordId == "RD15_C_NEC_SK01" && e.Field == "effectId" && e.ActualOrTargetValue == "EFF.BEA.GK01"), Dump(necRef.Errors));

            // FIX-05b: 비-BEA 도메인(cards-nec.xlsx)에서 AdvanceEvolutionProgress 정의 시 ClassAbility.Evolution 권한으로 거부
            var necEvoAbility = CatalogStagingValidator.Validate(new[]
            {
                Document("cards-nec.xlsx", t =>
                {
                    var card = Row(t, "CardDef", "RD15_C_NEC_SK01");
                    card["exhaust"] = true;
                    var eff = Row(t, "EffectDef", "EFF.NEC.SK01");
                    eff["kind"] = "Composite";
                    eff.Remove("applicationMode");
                    eff.Remove("amount");
                    eff.Remove("triggerEvent");
                    eff.Remove("targetScope");
                    eff.Remove("sourceFilter");
                    eff["branches"] = ParseJson(Gk01);
                }),
                Document("classes.xlsx"),
                Document("statuses-buffs.xlsx"),
                Document("monsters-nec.xlsx"),
            }, Registry());
            Assert.IsFalse(necEvoAbility.IsValid);
            Assert.IsTrue(necEvoAbility.Errors.Any(e => e.Table == SchemaTableNames.CardDef && e.RecordId == "RD15_C_NEC_SK01" && e.Field == "effectId" && e.Reason.Contains("Evolution")), Dump(necEvoAbility.Errors));

            // FIX-06 (staging): 신규 BEA 스킬 전용 효과(SK02/GK01/GK03/GK04/GK06/GK08)를 CardDef.effectIds, Monster CardDef, AllyMonsterDef, RelicDef, NodeBuffDef, FloorEffectDef에서 참조하면 정확히 참조 위치 제한 오류
            foreach (string eid in new[] { "EFF.BEA.SK02", "EFF.BEA.GK01", "EFF.BEA.GK03", "EFF.BEA.GK04", "EFF.BEA.GK06", "EFF.BEA.GK08" })
            {
                // 1) CardDef.effectIds
                var cardIdsRes = ValidateBeaWithClasses(t =>
                {
                    var c = Row(t, "CardDef", "RD15_C_BEA_SK01");
                    c.Remove("effectId");
                    c["effectIds"] = new List<object> { eid, "EFF.BEA.SK01" };
                });
                Assert.IsTrue(cardIdsRes.Errors.Any(e => IsSkillOnlyRefError(e, SchemaTableNames.CardDef, "RD15_C_BEA_SK01", "effectIds[0]", eid)), "CardDef.effectIds " + eid + ": " + Dump(cardIdsRes.Errors));

                // 2) Monster CardDef.effectId
                var monCardRes = ValidateBeaWithClasses(t => Row(t, "CardDef", "RD15_C_BEA_NM01")["effectId"] = eid);
                Assert.IsTrue(monCardRes.Errors.Any(e => IsSkillOnlyRefError(e, SchemaTableNames.CardDef, "RD15_C_BEA_NM01", "effectId", eid)), "MonsterCard " + eid + ": " + Dump(monCardRes.Errors));

                // 3) AllyMonsterDef.effectId
                var allyRes = ValidateBeaWithClasses(extras: new[]
                {
                    Document("monsters-ele.xlsx", t => Row(t, "AllyMonsterDef", "RD15_M_ELE_NM01")["effectId"] = eid),
                    Document("cards-ele.xlsx"),
                });
                Assert.IsTrue(allyRes.Errors.Any(e => IsSkillOnlyRefError(e, SchemaTableNames.AllyMonsterDef, "RD15_M_ELE_NM01", "effectId", eid)), "AllyMonsterDef " + eid + ": " + Dump(allyRes.Errors));

                // 4) RelicDef.effectId
                var relicRes = ValidateBeaWithClasses(extras: new[]
                {
                    Document("relics.xlsx", t => Row(t, "RelicDef", "RD17-N01")["effectId"] = eid),
                });
                Assert.IsTrue(relicRes.Errors.Any(e => IsSkillOnlyRefError(e, SchemaTableNames.RelicDef, "RD17-N01", "effectId", eid)), "RelicDef " + eid + ": " + Dump(relicRes.Errors));

                // 5) NodeBuffDef.effectId & 6) FloorEffectDef.effectId
                var nodeFloorRes = CatalogStagingValidator.Validate(new[]
                {
                    Document(CardsFile),
                    Document("classes.xlsx"),
                    Document("statuses-buffs.xlsx", t =>
                    {
                        Row(t, "NodeBuffDef", "NB.ALLY_ATK")["effectId"] = eid;
                        Row(t, "FloorEffectDef", "FD.CRUSADE_PRESSURE")["effectId"] = eid;
                    }),
                }, Registry());
                Assert.IsTrue(nodeFloorRes.Errors.Any(e => IsSkillOnlyRefError(e, SchemaTableNames.NodeBuffDef, "NB.ALLY_ATK", "effectId", eid)), "NodeBuffDef " + eid + ": " + Dump(nodeFloorRes.Errors));
                Assert.IsTrue(nodeFloorRes.Errors.Any(e => IsSkillOnlyRefError(e, SchemaTableNames.FloorEffectDef, "FD.CRUSADE_PRESSURE", "effectId", eid)), "FloorEffectDef " + eid + ": " + Dump(nodeFloorRes.Errors));
            }
        }

        private static bool IsSkillOnlyRefError(DataValidationError e, string table, string id, string field, string effectId) =>
            e.Table == table && e.RecordId == id && e.Field == field
            && e.ErrorKind == SchemaErrorKind.RuleInvariantViolation
            && e.ActualOrTargetValue == effectId
            && e.Reason.Contains("스킬 카드의 effectId 단독");

        private static Dictionary<string, List<DataRow>> BuildFullWithBeaEffects()
        {
            var tables = DataSchemaValidationTests.BuildValidFullCatalogRows();
            tables[SchemaTableNames.EffectDef].AddRange(new[]
            {
                MakeRow(("id", "EFF.BEA.SK02"), ("displayName", "야성의 감각"), ("kind", "Composite"), ("branches", ParseJson(Sk02))),
                MakeRow(("id", "EFF.BEA.SK08"), ("displayName", "생존 본능"), ("kind", "Composite"), ("branches", ParseJson(Sk08))),
                MakeRow(("id", "EFF.BEA.GK01"), ("displayName", "성장 촉진"), ("kind", "Composite"), ("branches", ParseJson(Gk01))),
                MakeRow(("id", "EFF.BEA.GK03"), ("displayName", "야생 각성"), ("kind", "Composite"), ("branches", ParseJson(Gk03))),
                MakeRow(("id", "EFF.BEA.GK04"), ("displayName", "성장의 울림"), ("kind", "Composite"), ("branches", ParseJson(Gk04))),
                MakeRow(("id", "EFF.BEA.GK06"), ("displayName", "진화의 발톱"), ("kind", "Composite"), ("branches", ParseJson(Gk06))),
                MakeRow(("id", "EFF.BEA.GK07"), ("displayName", "성장 전승"), ("kind", "Composite"), ("branches", ParseJson(Gk07))),
                MakeRow(("id", "EFF.BEA.GK08"), ("displayName", "야생의 집결"), ("kind", "Composite"), ("branches", ParseJson(Gk08))),
                MakeRow(("id", "EFF.ELE.GK05"), ("displayName", "접합 예비재"), ("kind", "Composite"), ("branches", ParseJson("[{\"target\":\"SelectedDiscardFusionMaterial\",\"when\":{},\"steps\":[{\"op\":\"MoveToHand\",\"cardFilter\":\"FusionMaterialMonsterCard\"}]}]"))),
            });
            // 기존 유효 스킬 카드를 BEA 스킬로 치환해 정상 참조 구성 (총 카드 수 182 유지)
            int skillIdx = tables[SchemaTableNames.CardDef].FindIndex(r => r.Str("kind") == "Skill");
            tables[SchemaTableNames.CardDef][skillIdx] = MakeRow(("id", "RD15_C_BEA_GK01"), ("displayName", "성장 촉진"), ("kind", "Skill"), ("classId", "CLASS.BEA"), ("cost", 1.0), ("effectId", "EFF.BEA.GK01"), ("exhaust", true));
            tables[SchemaTableNames.CardDef][skillIdx + 1] = MakeRow(("id", "RD15_C_BEA_GK08"), ("displayName", "야생의 집결"), ("kind", "Skill"), ("classId", "CLASS.BEA"), ("cost", 1.0), ("effectId", "EFF.BEA.GK08"), ("exhaust", true));
            tables[SchemaTableNames.CardDef][skillIdx + 2] = MakeRow(("id", "RD15_C_BEA_GK04"), ("displayName", "성장의 울림"), ("kind", "Skill"), ("classId", "CLASS.BEA"), ("cost", 1.0), ("effectId", "EFF.BEA.GK04"));
            return tables;
        }

        private static DataRow MakeRow(params (string k, object v)[] pairs)
        {
            var dict = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (var (k, v) in pairs) dict[k] = v;
            return new DataRow(dict);
        }

        private static SchemaValidationResult ValidateFull(Dictionary<string, List<DataRow>> tables)
        {
            var sheets = DataSchemaValidationTests.Sheets(tables);
            return DataSchemaValidator.Validate(new GameData(sheets), SchemaValidationOptions.LegacyFullCatalog);
        }

        [Test]
        public void FullCatalog_AcceptsValidBeaContracts_AndRejectsAll7ReferenceSites()
        {
            // 정상 통과 (기존 유물·노드·층·적·보스·HandlerId 유지)
            var ok = ValidateFull(BuildFullWithBeaEffects());
            Assert.IsTrue(ok.IsValid, Dump(ok.Errors));

            // FIX-01/FIX-03/FIX-07: 전체 카탈로그에서도 GK01·GK08 exhaust 누락 및 비-BEA AdvanceEvolutionProgress 거부
            var tNoEx = BuildFullWithBeaEffects();
            int gk08Idx = tNoEx[SchemaTableNames.CardDef].FindIndex(r => r.Str("id") == "RD15_C_BEA_GK08");
            tNoEx[SchemaTableNames.CardDef][gk08Idx] = MakeRow(("id", "RD15_C_BEA_GK08"), ("displayName", "야생의 집결"), ("kind", "Skill"), ("classId", "CLASS.BEA"), ("cost", 1.0), ("effectId", "EFF.BEA.GK08"));
            var rNoEx = ValidateFull(tNoEx);
            Assert.IsFalse(rNoEx.IsValid);
            Assert.IsTrue(rNoEx.Errors.Any(e => e.Table == SchemaTableNames.CardDef && e.RecordId == "RD15_C_BEA_GK08" && e.Field == "exhaust"), Dump(rNoEx.Errors));

            var tNecEvo = BuildFullWithBeaEffects();
            tNecEvo[SchemaTableNames.EffectDef].Add(MakeRow(("id", "EFF.NEC.CUSTOM_EVO"), ("displayName", "불법진화"), ("kind", "Composite"), ("branches", ParseJson(Gk01))));
            int necSkillIdx = tNecEvo[SchemaTableNames.CardDef].FindIndex(r => r.Str("kind") == "Skill" && !r.Str("id").StartsWith("RD15_C_BEA_", StringComparison.Ordinal));
            string necSid = tNecEvo[SchemaTableNames.CardDef][necSkillIdx].Str("id");
            tNecEvo[SchemaTableNames.CardDef][necSkillIdx] = MakeRow(("id", necSid), ("displayName", "불법스킬"), ("kind", "Skill"), ("classId", "CLASS.NEC"), ("cost", 1.0), ("effectId", "EFF.NEC.CUSTOM_EVO"), ("exhaust", true));
            var rNecEvo = ValidateFull(tNecEvo);
            Assert.IsFalse(rNecEvo.IsValid);
            Assert.IsTrue(rNecEvo.Errors.Any(e => e.Table == SchemaTableNames.CardDef && e.RecordId == necSid && e.Reason.Contains("Evolution")), Dump(rNecEvo.Errors));

            // FIX-06 & FIX-07: 전체 카탈로그 7개 효과 참조 위치 모두에서 스킬 전용 효과 거부 (BEA F16/F17 + ELE F12 포함)
            foreach (string eid in new[] { "EFF.BEA.GK01", "EFF.BEA.GK04", "EFF.BEA.GK06", "EFF.BEA.SK08", "EFF.BEA.GK08", "EFF.ELE.GK05" })
            {
                // 1) CardDef.effectIds
                var t1 = BuildFullWithBeaEffects();
                int sIdx = t1[SchemaTableNames.CardDef].FindIndex(r => r.Str("kind") == "Skill" && !r.Str("id").StartsWith("RD15_C_BEA_", StringComparison.Ordinal));
                string sid = t1[SchemaTableNames.CardDef][sIdx].Str("id");
                t1[SchemaTableNames.CardDef][sIdx] = MakeRow(("id", sid), ("displayName", "복수효과"), ("kind", "Skill"), ("classId", "CLASS.BEA"), ("cost", 1.0), ("effectIds", (IReadOnlyList<object>)new object[] { eid, "EFF.SHIELD" }));
                var r1 = ValidateFull(t1);
                Assert.IsTrue(r1.Errors.Any(e => IsSkillOnlyRefError(e, SchemaTableNames.CardDef, sid, "effectIds[0]", eid)), $"Full CardDef.effectIds {eid}: " + Dump(r1.Errors));

                // 2) AllyMonsterDef.effectId
                var t2 = BuildFullWithBeaEffects();
                string mid = t2[SchemaTableNames.AllyMonsterDef][0].Str("id");
                t2[SchemaTableNames.AllyMonsterDef][0] = MakeRow(("id", mid), ("displayName", "몬스터"), ("kind", "Normal"), ("classId", "CLASS.BEA"), ("hp", 6.0), ("atk", 2.0), ("def", 0.0), ("effectId", eid));
                var r2 = ValidateFull(t2);
                Assert.IsTrue(r2.Errors.Any(e => IsSkillOnlyRefError(e, SchemaTableNames.AllyMonsterDef, mid, "effectId", eid)), $"Full AllyMonsterDef {eid}: " + Dump(r2.Errors));

                // 3) RelicDef.effectId
                var t3 = BuildFullWithBeaEffects();
                string rid = t3[SchemaTableNames.RelicDef][0].Str("id");
                t3[SchemaTableNames.RelicDef][0] = MakeRow(("id", rid), ("displayName", "유물"), ("kind", "Normal"), ("poolId", "POOL.RELIC.NORMAL"), ("effectId", eid), ("limitScope", "Combat"), ("limitCount", 1.0), ("successRule", "ActualShieldGainAtLeastOne"));
                var r3 = ValidateFull(t3);
                Assert.IsTrue(r3.Errors.Any(e => IsSkillOnlyRefError(e, SchemaTableNames.RelicDef, rid, "effectId", eid)), $"Full RelicDef {eid}: " + Dump(r3.Errors));

                // 4) NodeBuffDef.effectId
                var t4 = BuildFullWithBeaEffects();
                string nid = t4[SchemaTableNames.NodeBuffDef][0].Str("id");
                t4[SchemaTableNames.NodeBuffDef][0] = MakeRow(("id", nid), ("displayName", "노드버프"), ("kind", "NodeBuff"), ("value", 1.0), ("poolId", "POOL.NODE_BUFF"), ("effectId", eid));
                var r4 = ValidateFull(t4);
                Assert.IsTrue(r4.Errors.Any(e => IsSkillOnlyRefError(e, SchemaTableNames.NodeBuffDef, nid, "effectId", eid)), $"Full NodeBuffDef {eid}: " + Dump(r4.Errors));

                // 5) FloorEffectDef.effectId
                var t5 = BuildFullWithBeaEffects();
                string fid = t5[SchemaTableNames.FloorEffectDef][0].Str("id");
                t5[SchemaTableNames.FloorEffectDef][0] = MakeRow(("id", fid), ("displayName", "층효과"), ("kind", "FloorDebuff"), ("floor", 4.0), ("effectId", eid));
                var r5 = ValidateFull(t5);
                Assert.IsTrue(r5.Errors.Any(e => IsSkillOnlyRefError(e, SchemaTableNames.FloorEffectDef, fid, "effectId", eid)), $"Full FloorEffectDef {eid}: " + Dump(r5.Errors));

                // 6) EnemyDef.effectId
                var t6 = BuildFullWithBeaEffects();
                string enid = t6[SchemaTableNames.EnemyDef][0].Str("id");
                t6[SchemaTableNames.EnemyDef][0] = MakeRow(("id", enid), ("displayName", "적"), ("kind", "Normal"), ("hp", 10.0), ("atk", 2.0), ("def", 0.0), ("actionClass", "OtherSpecial"), ("effectId", eid));
                var r6 = ValidateFull(t6);
                Assert.IsTrue(r6.Errors.Any(e => IsSkillOnlyRefError(e, SchemaTableNames.EnemyDef, enid, "effectId", eid)), $"Full EnemyDef {eid}: " + Dump(r6.Errors));

                // 7) BossPatternDef.effectId
                var t7 = BuildFullWithBeaEffects();
                string bpid = t7[SchemaTableNames.BossPatternDef][0].Str("id");
                string bossId = t7[SchemaTableNames.BossPatternDef][0].Str("bossId");
                t7[SchemaTableNames.BossPatternDef][0] = MakeRow(("id", bpid), ("displayName", "보스패턴"), ("kind", "Cycle"), ("bossId", bossId), ("actionClass", "OtherSpecial"), ("effectId", eid));
                var r7 = ValidateFull(t7);
                Assert.IsTrue(r7.Errors.Any(e => IsSkillOnlyRefError(e, SchemaTableNames.BossPatternDef, bpid, "effectId", eid)), $"Full BossPatternDef {eid}: " + Dump(r7.Errors));
            }
        }

        // ---------- 5. PM-FIX-01: 공식 ID ↔ 승인 패밀리·형태 결합 (Python PM_FIX01_BYPASSES와 같은 표) ----------

        private const string Life = "EntityOrBattleEnd";

        private static string Seq(string first, string second, string limit = null) =>
            "[{\"target\":\"PreSelectedSequence\",\"when\":{}," + (limit == null ? "" : $"\"limit\":\"{limit}\",") + $"\"steps\":[{first},{second}]}}]";

        // (공식 ID, 바꾼 branches JSON 또는 단일 kind 행, 오류 필드). 각 행은 그 패밀리 형태·공식 수치 검사는 통과한다.
        private static readonly (string id, string branches, (string k, object v)[] single, string field)[] PmFix01Bypasses =
        {
            // PM 발견 4건
            ("EFF.BEA.SK08", Seq("{\"op\":\"MaxHpAdd\",\"to\":\"SelectedEvolvableAlly\",\"amount\":2,\"duration\":\"" + Life + "\"}", "{\"op\":\"Shield\",\"to\":\"SelectedEvolvableAlly\",\"amount\":3}", "OncePerEntity"), null, "branches"),
            ("EFF.BEA.GK07", Seq("{\"op\":\"MaxHpAdd\",\"to\":\"SelectedAlly\",\"amount\":3,\"duration\":\"" + Life + "\"}", "{\"op\":\"Shield\",\"to\":\"SelectedAlly\",\"amount\":3}", "OncePerEntity"), null, "branches"),
            ("EFF.BEA.GK03", "[{\"target\":\"SelectedEnemy\",\"when\":{\"precondition\":\"LivingEvolvedAlly\"},\"steps\":[{\"op\":\"Damage\",\"amount\":3,\"mode\":\"SkillDamageFormula\"}]}]", null, "branches"),
            ("EFF.BEA.GK06", "[{\"target\":\"SelectedEvolvedAlly\",\"when\":{},\"limit\":\"OncePerEntity\",\"steps\":[{\"op\":\"AllyAtkAdd\",\"amount\":8,\"duration\":\"" + Life + "\"}]}]", null, "branches"),
            // 추가 우회: 다른 F11 형태, 패밀리 교차(F16↔F17, F7→F16, F16→F11), 단일 kind
            ("EFF.BEA.SK02", Seq("{\"op\":\"Draw\",\"to\":\"Player\",\"amount\":2}", "{\"op\":\"Shield\",\"to\":\"SelectedAlly\",\"amount\":1}"), null, "branches"),
            ("EFF.BEA.SK02", Seq("{\"op\":\"MaxHpAdd\",\"to\":\"SelectedAlly\",\"amount\":2,\"duration\":\"" + Life + "\"}", "{\"op\":\"Shield\",\"to\":\"SelectedAlly\",\"amount\":1}", "OncePerEntity"), null, "branches"),
            ("EFF.BEA.GK04", "[{\"target\":\"SelectedActiveIncompleteAlly\",\"when\":{},\"limit\":\"OncePerStage\",\"steps\":[{\"op\":\"AdvanceEvolutionProgress\",\"amount\":1}]}]", null, "branches"),
            ("EFF.BEA.GK01", "[{\"target\":\"RoundAllyEvolution\",\"when\":{\"trigger\":\"FirstValidAllyEvolution\"},\"limit\":\"OncePerRoundRegistrationAndTrigger\",\"expireAt\":\"AfterRoundEndEvolution\",\"steps\":[{\"op\":\"Draw\",\"to\":\"Player\",\"amount\":1}]}]", null, "branches"),
            ("EFF.BEA.GK08", "[{\"target\":\"SelectedEvolvedAlly\",\"when\":{},\"limit\":\"OncePerEntity\",\"steps\":[{\"op\":\"AllyAtkAdd\",\"amount\":3,\"duration\":\"" + Life + "\"}]}]", null, "branches"),
            ("EFF.BEA.GK06", Seq("{\"op\":\"Draw\",\"to\":\"Player\",\"amount\":8}", "{\"op\":\"Shield\",\"to\":\"SelectedAlly\",\"amount\":1}"), null, "branches"),
            ("EFF.BEA.SK02", null, new (string, object)[] { ("kind", "Shield"), ("applicationMode", "Grant"), ("amount", 2.0), ("triggerEvent", "CardPlayConfirmed"), ("targetScope", "AllyOne"), ("sourceFilter", "ShieldAbsorbAndExpire") }, "kind"),
            ("EFF.BEA.GK06", null, new (string, object)[] { ("kind", "Damage"), ("applicationMode", "Grant"), ("amount", 8.0), ("triggerEvent", "CardPlayConfirmed"), ("targetScope", "EnemyOne"), ("sourceFilter", "SkillDamageFormula") }, "kind"),
        };

        private static Dictionary<string, object> PmFix01Row(string id, string displayName, string branches, (string k, object v)[] single)
        {
            var row = new Dictionary<string, object>(StringComparer.Ordinal) { ["id"] = id, ["displayName"] = displayName };
            if (branches != null) { row["kind"] = "Composite"; row["branches"] = ParseJson(branches); }
            else foreach (var (k, v) in single) row[k] = v;
            return row;
        }

        private static bool IsPmFix01Error(DataValidationError e, string id, string field) =>
            e.Table == SchemaTableNames.EffectDef && e.RecordId == id && e.Field == field && e.Reason.Contains($"공식 BEA 효과 '{id}'");

        [Test]
        public void Rejects_PmFix01_OfficialIdsBoundToApprovedFamilyAndShape_StagingAndFullCatalog()
        {
            foreach (var (id, branches, single, field) in PmFix01Bypasses)
            {
                var staging = ValidateBeaWithClasses(t =>
                {
                    var effects = t["EffectDef"];
                    int i = effects.FindIndex(r => (string)r["id"] == id);
                    effects[i] = PmFix01Row(id, (string)effects[i]["displayName"], branches, single);
                });
                Assert.IsTrue(staging.Errors.Any(e => IsPmFix01Error(e, id, field)), $"staging {id}.{field}: " + Dump(staging.Errors));

                var full = BuildFullWithBeaEffects();
                var fullEffects = full[SchemaTableNames.EffectDef];
                int j = fullEffects.FindIndex(r => r.Str("id") == id);
                fullEffects[j] = new DataRow(PmFix01Row(id, fullEffects[j].Str("displayName"), branches, single));
                var result = ValidateFull(full);
                Assert.IsTrue(result.Errors.Any(e => IsPmFix01Error(e, id, field)), $"full {id}.{field}: " + Dump(result.Errors));
            }
            // 공식 형태 그대로면 PM-FIX-01 오류가 없다
            Assert.IsTrue(ValidateBeaWithClasses().IsValid);
            Assert.IsTrue(ValidateFull(BuildFullWithBeaEffects()).IsValid);
        }
    }
}
