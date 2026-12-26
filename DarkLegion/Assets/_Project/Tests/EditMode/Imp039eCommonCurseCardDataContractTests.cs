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
    /// IMP-039E (#195) 공용 카드·저주 staging 계약과 RD-18 §6.10 (D-1 F1 공식 ID 확장, D-2 F11 G22 형태·F22, D-3 사용 불가 저주, FIX-01~09).
    /// 기대값은 RD-18 부록 §1(ID·이름·비용·참조·획득)과 RD-15 R4-A·R4-B·R4-C, RD-21 PACKAGE-03에서 가져온다.
    /// 거부 사례 표는 tools/test_check_catalog_staging_common_cards.py와 같다 (C# staging·전체 카탈로그·Python 판정 일치).
    /// 정적 데이터 계약만 검사한다. 공통 스킬·저주의 실제 실행은 후속 런타임 책임이다.
    /// </summary>
    [Category("IMP_039E")]
    public class Imp039eCommonCurseCardDataContractTests
    {
        private const string CardsFile = "cards-common.xlsx";
        private static readonly string[] MonsterCodes = { "G10", "G11", "G09", "G25", "G26", "G12", "G01" };
        private static readonly string[] SkillCodes = { "G02", "G03", "G04", "G05", "G06", "G07", "G08", "G13", "G14", "G15", "G16", "G17", "G18", "G19", "G22", "G23" };
        private static readonly string[] ExhaustIds = { "RD15_C_G08", "RD15_C_G23", "CUR_001", "CUR_003", "CUR_005" };
        private static readonly string[] EtherealIds = { "CUR_002", "CUR_004" };

        private static string Seq(string first, string second) =>
            "[{\"target\":\"PreSelectedSequence\",\"when\":{},\"steps\":[" + first + "," + second + "]}]";

        private static string F1(string op, string duration) =>
            "[{\"target\":\"SelectedLivingAlly\",\"when\":{},\"steps\":[{\"op\":\"" + op + "\",\"amount\":2,\"duration\":\"" + duration + "\"}],\"limit\":\"ActiveSameDefinition\"}]";

        private const string G22Step1 = "{\"op\":\"Discard\",\"to\":\"SelectedHandCard\",\"cardFilter\":\"CommonNonMonsterSkillCard\"}";
        private const string G22Step2 = "{\"op\":\"Draw\",\"to\":\"Player\",\"amount\":2}";
        private static readonly string G05 = F1("AllyAtkAdd", "NextRoundEnd");
        private static readonly string G19 = F1("DefAdd", "RoundEnd");
        private static readonly string G13 = Seq("{\"op\":\"Damage\",\"to\":\"SelectedEnemy\",\"amount\":2,\"mode\":\"SkillDamageFormula\"}",
            "{\"op\":\"ApplyStatus\",\"to\":\"SelectedEnemy\",\"statusId\":\"STATUS_BURN\",\"amount\":1,\"after\":\"Survived\"}");
        private static readonly string G15 = Seq("{\"op\":\"ApplyStatus\",\"to\":\"SelectedEnemy\",\"statusId\":\"STATUS_BIND\",\"amount\":1}",
            "{\"op\":\"Shield\",\"to\":\"SelectedAlly\",\"amount\":2}");
        private static readonly string G22 = Seq(G22Step1, G22Step2);
        private const string G23 = "[{\"target\":\"SelectedDiscardCommonSkill\",\"when\":{},\"steps\":[{\"op\":\"MoveToHand\",\"cardFilter\":\"CommonNonMonsterSkillCard\"}]}]";
        private const string F7 = "[{\"target\":\"SelectedDiscardCard\",\"when\":{},\"steps\":[{\"op\":\"MoveToHand\",\"cardFilter\":\"OriginalMonsterCard\"}]}]";

        private static readonly Dictionary<string, string> Composites = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["EFF.COM.G05"] = G05, ["EFF.COM.G19"] = G19, ["EFF.COM.G13"] = G13,
            ["EFF.COM.G15"] = G15, ["EFF.COM.G22"] = G22, ["EFF.COM.G23"] = G23,
        };

        // RD-15 R4-B·R4-C 단일 효과 15종 (id·displayName을 뺀 전체 필드)
        private static readonly Dictionary<string, string> Singles = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["EFF.COM.G02"] = "{\"kind\":\"Damage\",\"applicationMode\":\"Grant\",\"amount\":5,\"triggerEvent\":\"CardPlayConfirmed\",\"targetScope\":\"EnemyOne\",\"sourceFilter\":\"SkillDamageFormula\"}",
            ["EFF.COM.G03"] = "{\"kind\":\"Damage\",\"applicationMode\":\"Grant\",\"amount\":2,\"triggerEvent\":\"CardPlayConfirmed\",\"targetScope\":\"AllEnemyMonsters\",\"sourceFilter\":\"SkillDamageFormula\"}",
            ["EFF.COM.G04"] = "{\"kind\":\"Shield\",\"applicationMode\":\"Grant\",\"amount\":6,\"triggerEvent\":\"CardPlayConfirmed\",\"targetScope\":\"AllyOne\",\"sourceFilter\":\"ShieldAbsorbAndExpire\"}",
            ["EFF.COM.G06"] = "{\"kind\":\"RemoveStatus\",\"applicationMode\":\"Grant\",\"triggerEvent\":\"CardPlayConfirmed\",\"targetScope\":\"SelectedAllyWithStatus\",\"sourceFilter\":\"RemoveAllStacks\",\"statusId\":\"STATUS_POISON\"}",
            ["EFF.COM.G07"] = "{\"kind\":\"Draw\",\"applicationMode\":\"Grant\",\"amount\":2,\"triggerEvent\":\"CardPlayConfirmed\",\"targetScope\":\"PlayerHand\"}",
            ["EFF.COM.G08"] = "{\"kind\":\"CrystalGain\",\"applicationMode\":\"Grant\",\"amount\":1,\"triggerEvent\":\"CardPlayConfirmed\",\"targetScope\":\"NextPlayerTurnCrystal\"}",
            ["EFF.COM.G14"] = "{\"kind\":\"RemoveStatus\",\"applicationMode\":\"Grant\",\"triggerEvent\":\"CardPlayConfirmed\",\"targetScope\":\"SelectedAllyWithStatus\",\"sourceFilter\":\"RemoveAllStacks\",\"statusId\":\"STATUS_BURN\"}",
            ["EFF.COM.G16"] = "{\"kind\":\"ApplyStatus\",\"applicationMode\":\"Grant\",\"amount\":2,\"triggerEvent\":\"CardPlayConfirmed\",\"targetScope\":\"EnemyOne\",\"statusId\":\"STATUS_WEAK\"}",
            ["EFF.COM.G17"] = "{\"kind\":\"ApplyStatus\",\"applicationMode\":\"Grant\",\"amount\":1,\"triggerEvent\":\"CardPlayConfirmed\",\"targetScope\":\"EnemyOne\",\"statusId\":\"STATUS_VULNERABLE\"}",
            ["EFF.COM.G18"] = "{\"kind\":\"Shield\",\"applicationMode\":\"Grant\",\"amount\":3,\"triggerEvent\":\"CardPlayConfirmed\",\"targetScope\":\"AllLivingAllyMonsters\",\"sourceFilter\":\"ShieldAbsorbAndExpire\"}",
            ["EFF.CUR_001"] = "{\"kind\":\"Damage\",\"applicationMode\":\"Grant\",\"amount\":1,\"triggerEvent\":\"CardPlayConfirmed\",\"targetScope\":\"Player\",\"sourceFilter\":\"CurseDamageShieldable\"}",
            ["EFF.CUR_002"] = "{\"kind\":\"ApplyStatus\",\"applicationMode\":\"Grant\",\"amount\":2,\"triggerEvent\":\"OnDraw\",\"targetScope\":\"Player\",\"sourceFilter\":\"ActualHandDrawOnly\",\"statusId\":\"STATUS_BURN\"}",
            ["EFF.CUR_003"] = "{\"kind\":\"ApplyStatus\",\"applicationMode\":\"Grant\",\"amount\":2,\"triggerEvent\":\"CardPlayConfirmed\",\"targetScope\":\"AllyOne\",\"statusId\":\"STATUS_WEAK\"}",
            ["EFF.CUR_004"] = "{\"kind\":\"Damage\",\"applicationMode\":\"Grant\",\"amount\":3,\"triggerEvent\":\"OnDraw\",\"targetScope\":\"Player\",\"sourceFilter\":\"CurseDamageShieldable\"}",
            ["EFF.CUR_005"] = "{\"kind\":\"Exhaust\",\"applicationMode\":\"Grant\",\"amount\":1,\"triggerEvent\":\"CardPlayConfirmed\",\"targetScope\":\"RandomOtherEligibleHandCardByIdAsc\",\"sourceFilter\":\"EligibleHandExhaustRequireAtLeastOne\"}",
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


        private static Dictionary<string, (string name, string classId, string kind, int cost, string reference, string pool)> AppendixCommonCards()
        {
            var outMap = new Dictionary<string, (string, string, string, int, string, string)>(StringComparer.Ordinal);
            string section = "";
            foreach (string raw in File.ReadAllLines(Path.Combine(RepoRoot(), "docs", "redesign", "RD-18_부록_콘텐츠_ID_등록표.md")))
            {
                if (raw.StartsWith("## ", StringComparison.Ordinal)) { section = raw; continue; }
                if (!section.StartsWith("## 1.", StringComparison.Ordinal)) continue;
                if (!raw.StartsWith("| `RD15_C_G", StringComparison.Ordinal) && !raw.StartsWith("| `CUR_", StringComparison.Ordinal)) continue;
                string[] cols = raw.Trim().Trim('|').Split('|').Select(c => c.Trim()).ToArray();
                outMap[cols[0].Trim('`')] = (cols[1], cols[2], cols[3], int.Parse(cols[4], CultureInfo.InvariantCulture), cols[5].Trim('`'), cols[6]);
            }
            return outMap;
        }

        private static bool Flag(Dictionary<string, object> row, string key) => row.TryGetValue(key, out object v) && v is bool b && b;

        // ---------- 1. 데이터 전수 대조 (T01·T14) ----------

        [Test]
        public void Workbook_MatchesRd18Appendix_28Cards_21Effects_PoolCommon23_Exhaust5_Ethereal2()
        {
            var official = AppendixCommonCards();
            Assert.AreEqual(28, official.Count);
            var raw = Raw(CardsFile);
            CollectionAssert.AreEquivalent(new[] { "CardDef", "EffectDef", "PoolDef" }, raw.Keys);
            raw["CardDef"].RemoveAll(r => TrapDataSchema.IsTrapCardId((string)r["id"])); // Imp093TrapDataContractTests가 대조한다
            raw["EffectDef"].RemoveAll(r => TrapDataSchema.IsTrapEffectId((string)r["id"]));
            Assert.AreEqual(28, raw["CardDef"].Count);
            Assert.AreEqual(21, raw["EffectDef"].Count);
            Assert.AreEqual(1, raw["PoolDef"].Count);
            var cards = raw["CardDef"].ToDictionary(r => (string)r["id"], StringComparer.Ordinal);
            CollectionAssert.AreEquivalent(official.Keys, cards.Keys);
            foreach (var kv in cards)
            {
                var exp = official[kv.Key];
                var row = kv.Value;
                Assert.AreEqual(exp.name, row["displayName"], kv.Key);
                Assert.AreEqual(exp.kind, row["kind"], kv.Key);
                Assert.AreEqual(exp.classId, row["classId"], kv.Key);
                Assert.AreEqual(exp.cost, Convert.ToInt32(row["cost"], CultureInfo.InvariantCulture), kv.Key);
                Assert.IsFalse(row.ContainsKey("effectIds") || row.ContainsKey("echo"), kv.Key);
                Assert.AreEqual(ExhaustIds.Contains(kv.Key), Flag(row, "exhaust"), kv.Key);
                Assert.AreEqual(EtherealIds.Contains(kv.Key), Flag(row, "ethereal"), kv.Key);
                string refField = exp.kind == "Monster" ? "monsterId" : "effectId";
                Assert.AreEqual(exp.reference, row[refField], kv.Key);
                Assert.IsFalse(row.ContainsKey(exp.kind == "Monster" ? "effectId" : "monsterId"), kv.Key);
            }
            Assert.AreEqual(5, cards.Values.Count(r => Flag(r, "exhaust")));
            Assert.AreEqual(2, cards.Values.Count(r => Flag(r, "ethereal")));
            var entries = ((IReadOnlyList<object>)raw["PoolDef"][0]["entries"]).Cast<string>().ToArray();
            Assert.AreEqual("POOL.COMMON", raw["PoolDef"][0]["id"]);
            Assert.AreEqual("Card", raw["PoolDef"][0]["kind"]);
            CollectionAssert.AreEqual(MonsterCodes.Concat(SkillCodes).Select(c => "RD15_C_" + c).ToArray(), entries.Where(id => !TrapDataSchema.IsTrapCardId(id)).ToArray());
        }

        [Test]
        public void Effects_21Rows_MatchOfficialSingleF1F11F22Contracts_AndStartCardsPreserved()
        {
            var effects = Raw(CardsFile)["EffectDef"].Where(r => !TrapDataSchema.IsTrapEffectId((string)r["id"])).ToDictionary(r => (string)r["id"], StringComparer.Ordinal);
            CollectionAssert.AreEquivalent(Singles.Keys.Concat(Composites.Keys), effects.Keys);
            foreach (var kv in Singles)
            {
                var row = effects[kv.Key];
                var spec = (IReadOnlyDictionary<string, object>)ParseJson(kv.Value);
                CollectionAssert.AreEquivalent(spec.Keys.Concat(new[] { "id", "displayName" }), row.Keys, kv.Key);
                foreach (var field in spec)
                    Assert.AreEqual(ToJson(field.Value), ToJson(row[field.Key]), kv.Key + "." + field.Key);
            }
            foreach (var kv in Composites)
            {
                Assert.AreEqual("Composite", effects[kv.Key]["kind"], kv.Key);
                Assert.AreEqual(4, effects[kv.Key].Count, kv.Key);
                Assert.AreEqual(ToJson(ParseJson(kv.Value)), ToJson(effects[kv.Key]["branches"]), kv.Key);
            }
            // FIX-07: 시작 덱 COM 스킬(classes.xlsx)은 기존 F1 EFF.ATK.ROUND1을 그대로 쓴다.
            var classes = Raw("classes.xlsx");
            Assert.AreEqual("[{\"limit\":\"ActiveSameDefinition\",\"steps\":[{\"amount\":1,\"duration\":\"RoundEnd\",\"op\":\"AllyAtkAdd\"}],\"target\":\"SelectedLivingAlly\",\"when\":{}}]",
                ToJson(Row(classes, "EffectDef", "EFF.ATK.ROUND1")["branches"]));
        }

        // ---------- 2. Staging 단독 · 전체 결합 산술 (T04·T07) ----------

        [Test]
        public void Staging_Alone_Pending15_Resolved44_And_Full_Pending7_Resolved836()
        {
            var alone = CatalogStagingValidator.Validate(new[] { ToDocument(CardsFile, Raw(CardsFile)) }, Imp039bEleCardDataContractTests.OfficialRegistry());
            Assert.IsTrue(alone.IsValid, Dump(alone.Errors));
            Assert.AreEqual(15 + 2, alone.PendingExternalReferences.Count); // IMP-093: 함정 상태 2
            Assert.AreEqual(44 + 8, alone.ResolvedInternalReferenceCount); // 카드→효과 21 + 풀→카드 23, IMP-093: + 함정 4 + 4
            var byOwner = alone.PendingExternalReferences.GroupBy(p => p.OwnerDomain).ToDictionary(g => g.Key, g => g.Count());
            Assert.AreEqual(2, byOwner.Count);
            Assert.AreEqual(7, byOwner["monsters-common.xlsx"]);
            Assert.AreEqual(8 + 2, byOwner["statuses-buffs.xlsx"]);

            Assert.AreEqual(17, AllSheets().Count); // IMP-040E: monsters-common.xlsx, IMP-041A: enemies.xlsx, IMP-041B: bosses.xlsx, IMP-041C: encounters.xlsx, IMP-043B: run-events.xlsx 추가
            var full = ValidateAll();
            Assert.IsTrue(full.IsValid, Dump(full.Errors));
            // IMP-040E: 공통 몬스터 7건(MonsterCodes)이 monsters-common.xlsx로 해소되어 보류 0건
            CollectionAssert.IsEmpty(full.PendingExternalReferences);
            // 783 + CUR_001 해소 1 + 내부 44 + statusId 8 = 836 (보류 7 + 해소 836 = 843), IMP-040E: 836 + 7 + 특성 참조 4 = 847
            // IMP-041A: 847 + 적 내부 11 + 적 외부 해소 8 = 866, IMP-041B: 866 + 보스 내부 9 + 보스 외부 해소 8 = 883
            // IMP-041C: 883 + 인카운터 원소 66(활성 42 + 대기 19 + 보스 본체 5) = 949
            // IMP-043B: + run-events 참조 49 (칸 encounterId 25·영혼 감옥 N3 10·풀 9·저주 5) = 998
            // FIX-QA-05 (#379): + statuses-buffs.xlsx NodeBuff poolId 3·effectId 3 = 1004
            Assert.AreEqual(783 + 1 + 44 + 8 + 7 + 4 + 11 + 8 + 9 + 8 + 66 + 49 + 6 + 30 + 11, full.ResolvedInternalReferenceCount); // IMP-109: +startRelicId 4 + Starter effectId 4 + F3~F5 보스 하수인 3 = 1045
        }

        // ---------- 3. 거부 사례 (staging, Python REJECTIONS와 같은 표) ----------

        private static Action<Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>> Set(string file, string table, string id, string key, object value) =>
            all => { var r = Row(all[file], table, id); if (value == null) r.Remove(key); else r[key] = value; };

        private static Action<Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>> Card(string id, string key, object value) =>
            Set(CardsFile, "CardDef", id, key, value);

        private static Action<Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>> Effect(string id, string key, object value) =>
            Set(CardsFile, "EffectDef", id, key, value);

        private static Action<Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>> Branches(string id, string json) =>
            Effect(id, "branches", ParseJson(json));

        private static Action<Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>> Pool(string file, string id, string entry) =>
            all => ((List<object>)Row(all[file], "PoolDef", id)["entries"]).Add(entry);

        private static Dictionary<string, object> SpecRow(string id, string name, string json)
        {
            var row = new Dictionary<string, object>(StringComparer.Ordinal) { ["id"] = id, ["displayName"] = name };
            foreach (var kv in (IReadOnlyDictionary<string, object>)ParseJson(json)) row[kv.Key] = kv.Value;
            return row;
        }

        private static Action<Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>> SingleAs(string id, string json) =>
            all =>
            {
                var effects = all[CardsFile]["EffectDef"];
                int i = effects.FindIndex(r => (string)r["id"] == id);
                effects[i] = SpecRow(id, (string)effects[i]["displayName"], json);
            };

        private static Action<Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>> AddCard(string json) =>
            all =>
            {
                var spec = (IReadOnlyDictionary<string, object>)ParseJson(json);
                all[CardsFile]["CardDef"].Add(spec.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal));
            };

        private static Action<Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>> Both(
            params Action<Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>>[] edits) =>
            all => { foreach (var e in edits) e(all); };

        private sealed class Case
        {
            public string Name, Table, Id, Field, Fragment;
            public Action<Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>> Edit;
        }

        private static Case C(string name, Action<Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>> edit, string table, string id, string field, string fragment) =>
            new Case { Name = name, Edit = edit, Table = table, Id = id, Field = field, Fragment = fragment };

        private const string CardT = SchemaTableNames.CardDef;
        private const string EffT = SchemaTableNames.EffectDef;
        private const string PoolT = SchemaTableNames.PoolDef;

        private static IEnumerable<Case> Rejections()
        {
            // FIX-04 공식 카드 고정
            yield return C("card cost", Card("RD15_C_G02", "cost", 1L), CardT, "RD15_C_G02", "cost", "공식 공용·저주 카드");
            yield return C("card name", Card("RD15_C_G10", "displayName", "교대병"), CardT, "RD15_C_G10", "displayName", "공식 공용·저주 카드");
            yield return C("monster ref", Card("RD15_C_G01", "monsterId", "RD15_M_G09"), CardT, "RD15_C_G01", "monsterId", "공식 공용·저주 카드");
            yield return C("skill effect swap", Card("RD15_C_G02", "effectId", "EFF.COM.G03"), CardT, "RD15_C_G02", "effectId", "공식 공용·저주 카드");
            yield return C("unknown G card", AddCard("{\"id\":\"RD15_C_G27\",\"displayName\":\"임의\",\"kind\":\"Skill\",\"classId\":\"COM\",\"cost\":1,\"effectId\":\"EFF.COM.G02\"}"),
                CardT, "RD15_C_G27", "id", "공식 공용·저주 카드 28종");
            yield return C("unknown curse", AddCard("{\"id\":\"CUR_006\",\"displayName\":\"임의\",\"kind\":\"Curse\",\"classId\":\"CUR\",\"cost\":1,\"effectId\":\"EFF.CUR_001\",\"exhaust\":true}"),
                CardT, "CUR_006", "id", "공식 공용·저주 카드 28종");
            yield return C("forbidden G20", AddCard("{\"id\":\"RD15_C_G20\",\"displayName\":\"보류\",\"kind\":\"Skill\",\"classId\":\"COM\",\"cost\":1,\"effectId\":\"EFF.COM.G02\"}"),
                CardT, "RD15_C_G20", null, "금지 ID");
            yield return C("monster echo", Card("RD15_C_G10", "echo", true), CardT, "RD15_C_G10", "echo", "승인되지 않은 필드");
            yield return C("skill echo", Card("RD15_C_G07", "echo", true), CardT, "RD15_C_G07", "echo", "승인되지 않은 필드");
            yield return C("skill monsterId", Card("RD15_C_G07", "monsterId", "RD15_M_G10"), CardT, "RD15_C_G07", "monsterId", "Monster 카드 전용");
            yield return C("curse monsterId", Card("CUR_003", "monsterId", "RD15_M_G10"), CardT, "CUR_003", "monsterId", "Monster 카드 전용");
            // FIX-02 종류·소유
            yield return C("curse class COM", Card("CUR_003", "classId", "COM"), CardT, "CUR_003", "classId", "Curse");
            yield return C("skill class CUR", Card("RD15_C_G07", "classId", "CUR"), CardT, "RD15_C_G07", "classId", "Curse");
            yield return C("curse kind Skill", Card("CUR_003", "kind", "Skill"), CardT, "CUR_003", "kind", "Curse");
            yield return C("unknown kind", Card("RD15_C_G07", "kind", "Power"), CardT, "RD15_C_G07", "kind", "Monster/Skill/Curse");
            yield return C("curse effectId missing", Card("CUR_003", "effectId", null), CardT, "CUR_003", "effectId", "Curse");
            yield return C("curse effectIds", Both(Card("CUR_003", "effectId", null), Card("CUR_003", "effectIds", new List<object> { "Execute", "EFF.CUR_003" })),
                CardT, "CUR_003", "effectIds", "Curse");
            yield return C("curse handler", Card("CUR_001", "effectId", "CreateBattleCurse"), CardT, "CUR_001", "effectId", "HandlerId");
            // D-3 사용 불가 저주 결합
            yield return C("unplayable cost 1", Card("CUR_002", "cost", 1L), CardT, "CUR_002", "cost", "공식 공용·저주 카드");
            yield return C("unplayable ethereal missing", Card("CUR_004", "ethereal", null), CardT, "CUR_004", "ethereal", "ethereal");
            yield return C("unplayable exhaust", Card("CUR_004", "exhaust", true), CardT, "CUR_004", "exhaust", "Exhaust");
            yield return C("playable ethereal", Card("CUR_001", "ethereal", true), CardT, "CUR_001", "ethereal", "Ethereal");
            yield return C("playable cost 0", Card("CUR_005", "cost", 0L), CardT, "CUR_005", "cost", "공식 공용·저주 카드");
            yield return C("onDraw trigger swap", Effect("EFF.CUR_004", "triggerEvent", "CardPlayConfirmed"), EffT, "EFF.CUR_004", "triggerEvent", "공식 공용·저주 효과");
            yield return C("playable trigger OnDraw", Effect("EFF.CUR_001", "triggerEvent", "OnDraw"), EffT, "EFF.CUR_001", "triggerEvent", "공식 공용·저주 효과");
            // FIX-04 Exhaust 정확히 5종
            yield return C("G08 exhaust missing", Card("RD15_C_G08", "exhaust", null), CardT, "RD15_C_G08", "exhaust", "exhaust");
            yield return C("G23 exhaust missing", Card("RD15_C_G23", "exhaust", null), CardT, "RD15_C_G23", "exhaust", "exhaust");
            yield return C("CUR_005 exhaust missing", Card("CUR_005", "exhaust", null), CardT, "CUR_005", "exhaust", "exhaust");
            yield return C("G07 exhaust added", Card("RD15_C_G07", "exhaust", true), CardT, "RD15_C_G07", "exhaust", "Exhaust");
            yield return C("G10 exhaust added", Card("RD15_C_G10", "exhaust", true), CardT, "RD15_C_G10", "exhaust", "Exhaust");
            yield return C("G07 references G23 no exhaust", Card("RD15_C_G07", "effectId", "EFF.COM.G23"), CardT, "RD15_C_G07", "exhaust", "EFF.COM.G23");
            // FIX-04 공식 효과 고정
            yield return C("single amount", Effect("EFF.COM.G02", "amount", 7L), EffT, "EFF.COM.G02", "amount", "공식 공용·저주 효과");
            yield return C("G03 boss scope", Effect("EFF.COM.G03", "targetScope", "AllEnemies"), EffT, "EFF.COM.G03", "targetScope", "공식 공용·저주 효과");
            yield return C("G06 status swap", Effect("EFF.COM.G06", "statusId", "STATUS_BURN"), EffT, "EFF.COM.G06", "statusId", "공식 공용·저주 효과");
            yield return C("G08 immediate crystal", Effect("EFF.COM.G08", "targetScope", "PlayerCurrentTurnCrystal"), EffT, "EFF.COM.G08", "targetScope", "공식 공용·저주 효과");
            yield return C("G16 weak 1", Effect("EFF.COM.G16", "amount", 1L), EffT, "EFF.COM.G16", "amount", "공식 공용·저주 효과");
            yield return C("G18 extra field", Effect("EFF.COM.G18", "statusId", "STATUS_SHIELD"), EffT, "EFF.COM.G18", "statusId", "승인되지 않은 필드");
            yield return C("CUR_004 filter", Effect("EFF.CUR_004", "sourceFilter", "ActualHandDrawOnly"), EffT, "EFF.CUR_004", "sourceFilter", "공식 공용·저주 효과");
            yield return C("CUR_005 scope", Effect("EFF.CUR_005", "targetScope", "SelectedHandCard"), EffT, "EFF.CUR_005", "targetScope", "공식 공용·저주 효과");
            yield return C("unknown COM effect", all => all[CardsFile]["EffectDef"].Add(SpecRow("EFF.COM.G27", "임의", Singles["EFF.COM.G02"])),
                EffT, "EFF.COM.G27", "id", "공식 공용·저주 효과 21종");
            yield return C("single as composite", Both(Effect("EFF.COM.G02", "kind", "Composite"), Branches("EFF.COM.G02", G13)), EffT, "EFF.COM.G02", "kind", "공식 공용·저주 효과");
            yield return C("composite as single", SingleAs("EFF.COM.G13", Singles["EFF.COM.G02"]), EffT, "EFF.COM.G13", "kind", "공식 공용·저주 효과");
            // D-1 F1 공식 ID 확장
            yield return C("G05 duration RoundEnd", Branches("EFF.COM.G05", F1("AllyAtkAdd", "RoundEnd")), EffT, "EFF.COM.G05", "branches[0].steps[0].duration", "능력치 강화 수명");
            yield return C("G05 as DefAdd", Branches("EFF.COM.G05", F1("DefAdd", "NextRoundEnd")), EffT, "EFF.COM.G05", "branches[0].steps", "효과 단계와 순서");
            yield return C("G19 as AllyAtkAdd", Branches("EFF.COM.G19", F1("AllyAtkAdd", "RoundEnd")), EffT, "EFF.COM.G19", "branches[0].steps", "효과 단계와 순서");
            yield return C("G19 NextRoundEnd", Branches("EFF.COM.G19", F1("DefAdd", "NextRoundEnd")), EffT, "EFF.COM.G19", "branches[0].steps[0].duration", "능력치 강화 수명");
            yield return C("G05 limit missing", Branches("EFF.COM.G05", G05.Replace(",\"limit\":\"ActiveSameDefinition\"", "")), EffT, "EFF.COM.G05", "branches[0].limit", "분기 적용 한도");
            yield return C("G05 amount 3", Branches("EFF.COM.G05", G05.Replace("\"amount\":2", "\"amount\":3")), EffT, "EFF.COM.G05", "branches", "공식 공용·저주 효과");
            // F1 기존 효과 누수 차단
            yield return C("ROUND1 NextRoundEnd", Set("classes.xlsx", "EffectDef", "EFF.ATK.ROUND1", "branches",
                ParseJson("[{\"target\":\"SelectedLivingAlly\",\"when\":{},\"steps\":[{\"op\":\"AllyAtkAdd\",\"amount\":1,\"duration\":\"NextRoundEnd\"}],\"limit\":\"ActiveSameDefinition\"}]")),
                EffT, "EFF.ATK.ROUND1", "branches[0].steps[0].duration", "능력치 강화 수명");
            yield return C("ROUND1 DefAdd", Set("classes.xlsx", "EffectDef", "EFF.ATK.ROUND1", "branches",
                ParseJson("[{\"target\":\"SelectedLivingAlly\",\"when\":{},\"steps\":[{\"op\":\"DefAdd\",\"amount\":1,\"duration\":\"RoundEnd\"}],\"limit\":\"ActiveSameDefinition\"}]")),
                EffT, "EFF.ATK.ROUND1", "branches[0].steps", "효과 단계와 순서");
            // D-2 F11 G13·G15 고정, G22 신규 형태
            yield return C("G13 damage 3", Branches("EFF.COM.G13", G13.Replace("\"amount\":2,", "\"amount\":3,")), EffT, "EFF.COM.G13", "branches", "공식 공용·저주 효과");
            yield return C("G13 burn 2", Branches("EFF.COM.G13", G13.Replace("\"amount\":1,", "\"amount\":2,")), EffT, "EFF.COM.G13", "branches", "공식 공용·저주 효과");
            yield return C("G13 after missing", Branches("EFF.COM.G13", G13.Replace(",\"after\":\"Survived\"", "")), EffT, "EFF.COM.G13", "branches[0].steps[1]", "필수·금지 필드");
            yield return C("G15 shield 3", Branches("EFF.COM.G15", G15.Replace("\"amount\":2", "\"amount\":3")), EffT, "EFF.COM.G15", "branches", "공식 공용·저주 효과");
            yield return C("G15 order swap", Branches("EFF.COM.G15", Seq("{\"op\":\"Shield\",\"to\":\"SelectedAlly\",\"amount\":2}",
                "{\"op\":\"ApplyStatus\",\"to\":\"SelectedEnemy\",\"statusId\":\"STATUS_BIND\",\"amount\":1}")), EffT, "EFF.COM.G15", "branches[0].steps", "승인된 순차 효과 형태");
            yield return C("G22 order swap", Branches("EFF.COM.G22", Seq(G22Step2, G22Step1)), EffT, "EFF.COM.G22", "branches[0].steps", "승인된 순차 효과 형태");
            yield return C("G22 filter", Branches("EFF.COM.G22", G22.Replace("CommonNonMonsterSkillCard", "AnyHandCard")), EffT, "EFF.COM.G22", "branches[0].steps[0].cardFilter", "CommonNonMonsterSkillCard");
            yield return C("G22 draw 3", Branches("EFF.COM.G22", G22.Replace("\"amount\":2", "\"amount\":3")), EffT, "EFF.COM.G22", "branches", "공식 공용·저주 효과");
            yield return C("G22 extra step field", Branches("EFF.COM.G22", G22.Replace("\"cardFilter\"", "\"amount\":1,\"cardFilter\"")), EffT, "EFF.COM.G22", "branches[0].steps[0]", "필수·금지 필드");
            yield return C("G22 limit", Branches("EFF.COM.G22", G22.Replace("\"when\":{}", "\"when\":{},\"limit\":\"ActiveSameDefinition\"")), EffT, "EFF.COM.G22", "branches[0].limit", "분기 적용 한도");
            yield return C("G22 shape on other effect", Branches("EFF.COM.G15", G22), EffT, "EFF.COM.G15", "branches[0].steps", "EFF.COM.G22 전용");
            // D-2 F22 G23
            yield return C("G23 filter", Branches("EFF.COM.G23", G23.Replace("CommonNonMonsterSkillCard", "OriginalMonsterCard")), EffT, "EFF.COM.G23", "branches[0].steps[0].cardFilter", "CommonNonMonsterSkillCard");
            yield return C("G23 op", Branches("EFF.COM.G23", G23.Replace("MoveToHand", "Draw")), EffT, "EFF.COM.G23", "branches[0].steps[0].op", "승인된 단계 연산");
            yield return C("G23 extra step field", Branches("EFF.COM.G23", G23.Replace("\"cardFilter\"", "\"amount\":1,\"cardFilter\"")), EffT, "EFF.COM.G23", "branches[0].steps[0]", "필수·금지 필드");
            yield return C("G23 extra branch", Branches("EFF.COM.G23", "[" + G23.Trim('[', ']') + "," + G23.Trim('[', ']') + "]"), EffT, "EFF.COM.G23", "branches", "분기 1개");
            yield return C("G23 limit", Branches("EFF.COM.G23", G23.Replace("\"when\":{}", "\"when\":{},\"limit\":\"OncePerEntity\"")), EffT, "EFF.COM.G23", "branches[0]", "분기 객체 또는 필드");
            yield return C("G23 root limit", Effect("EFF.COM.G23", "limitScope", "Round"), EffT, "EFF.COM.G23", "limitScope", "허용되지 않는 필드");
            yield return C("F22 on other effect", Branches("EFF.COM.G22", G23), EffT, "EFF.COM.G22", "branches", "EFF.COM.G23 전용");
            yield return C("G23 as F7", Branches("EFF.COM.G23", F7), EffT, "EFF.COM.G23", "branches", "공식 공용·저주 효과");
            // FIX-03 풀
            yield return C("curse in POOL.COMMON", Pool(CardsFile, "POOL.COMMON", "CUR_002"), PoolT, "POOL.COMMON", "entries[27]", "저주");
            yield return C("start skill in POOL.COMMON", Pool(CardsFile, "POOL.COMMON", "RD15_C_COM_SS01"), PoolT, "POOL.COMMON", "entries", "공식 공통 획득 카드 27종");
            yield return C("POOL.COMMON missing entry", all => { var e = (List<object>)Row(all[CardsFile], "PoolDef", "POOL.COMMON")["entries"]; e.RemoveAt(e.Count - 1); },
                PoolT, "POOL.COMMON", "entries", "공식 공통 획득 카드 27종");
            yield return C("POOL.COMMON duplicate", Pool(CardsFile, "POOL.COMMON", "RD15_C_G02"), PoolT, "POOL.COMMON", "entries[27]", "중복");
            yield return C("POOL.COMMON forbidden", Pool(CardsFile, "POOL.COMMON", "RD15_C_G21"), PoolT, "POOL.COMMON", "entries[27]", "금지 ID");
            yield return C("class card in POOL.COMMON", Pool(CardsFile, "POOL.COMMON", "RD15_C_HOL_SK01"), PoolT, "POOL.COMMON", "entries[27]", "COM 카드가 아닙니다");
            yield return C("curse in class pool", Pool("cards-hol.xlsx", "POOL.CLASS.HOL", "CUR_003"), PoolT, "POOL.CLASS.HOL", "entries[32]", "저주");
            yield return C("curse in start pool", Pool("classes.xlsx", "POOL.START.NEC", "CUR_002"), PoolT, "POOL.START.NEC", null, "저주");
            // FIX-01 curseCardId 무결성
            yield return C("relic curse -> skill", Set("relics.xlsx", "EffectDef", "EFF.RELIC.B03", "curseCardId", "RD15_C_G02"), EffT, "EFF.RELIC.B03", "curseCardId", "CUR_001");
            yield return C("relic curse -> CUR_002", Set("relics.xlsx", "EffectDef", "EFF.RELIC.B03", "curseCardId", "CUR_002"), EffT, "EFF.RELIC.B03", "curseCardId", "CUR_001");
            yield return C("CUR_001 not curse", Both(Card("CUR_001", "kind", "Skill"), Card("CUR_001", "classId", "COM")), EffT, "EFF.RELIC.B03", "curseCardId", "저주 카드");
            // FIX-05 COM/CUR 권한
            yield return C("COM card handler", Card("RD15_C_G07", "effectId", "Execute"), CardT, "RD15_C_G07", "effectId", "HandlerId");
            yield return C("COM card sacrifice list", Both(Card("RD15_C_G07", "effectId", null), Card("RD15_C_G07", "effectIds", new List<object> { "Sacrifice", "EFF.COM.G07" })),
                CardT, "RD15_C_G07", "effectIds[0]", "Sacrifice");
            yield return C("COM card class effect", Card("RD15_C_G07", "effectId", "EFF.NEC.SK02"), CardT, "RD15_C_G07", "effectId", "CLASS.NEC 카드만");
            yield return C("COM card monster trait", Card("RD15_C_G07", "effectId", "EFF.MON.NEC.NM05"), CardT, "RD15_C_G07", "effectId", "몬스터");
            yield return C("COM card heal ability", Effect("EFF.COM.G07", "kind", "Heal"), CardT, "RD15_C_G07", "effectId", "CombatHeal");
            yield return C("COM poison grant", Effect("EFF.COM.G16", "statusId", "STATUS_POISON"), CardT, "RD15_C_G16", "effectId", "Poison");
            yield return C("COM token", SingleAs("EFF.COM.G07", "{\"kind\":\"CreateToken\",\"applicationMode\":\"Grant\",\"amount\":1,\"triggerEvent\":\"CardPlayConfirmed\",\"targetScope\":\"AllySlots\",\"tokenId\":\"RD15_M_NEC_TK01\"}"),
                CardT, "RD15_C_G07", "effectId", "토큰");
            yield return C("class card uses COM effect", Set("cards-hol.xlsx", "CardDef", "RD15_C_HOL_SK01", "effectId", "EFF.COM.G02"), CardT, "RD15_C_HOL_SK01", "effectId", "'EFF.COM.G02'는 COM 카드만");
            yield return C("COM card uses curse effect", Card("RD15_C_G07", "effectId", "EFF.CUR_003"), CardT, "RD15_C_G07", "effectId", "'EFF.CUR_003'는 CUR 카드만");
            yield return C("curse uses COM effect", Card("CUR_003", "effectId", "EFF.COM.G16"), CardT, "CUR_003", "effectId", "'EFF.COM.G16'는 COM 카드만");
            yield return C("monster refs COM effect", Set("monsters-hol.xlsx", "AllyMonsterDef", "RD15_M_HOL_NM01", "effectId", "EFF.COM.G02"),
                SchemaTableNames.AllyMonsterDef, "RD15_M_HOL_NM01", "effectId", "카드만");
            yield return C("relic refs curse effect", Set("relics.xlsx", "RelicDef", "RD17-N01", "effectId", "EFF.CUR_001"), SchemaTableNames.RelicDef, "RD17-N01", "effectId", "카드만");
            yield return C("F22 from monster card", Card("RD15_C_G10", "effectId", "EFF.COM.G23"), CardT, "RD15_C_G10", "effectId", "스킬 카드의 effectId 단독");
            yield return C("F22 from ally monster", Set("monsters-hol.xlsx", "AllyMonsterDef", "RD15_M_HOL_NM01", "effectId", "EFF.COM.G23"),
                SchemaTableNames.AllyMonsterDef, "RD15_M_HOL_NM01", "effectId", "스킬 카드의 effectId 단독");
        }

        [Test]
        public void Staging_Rejections_ReportExactLocationAndReason()
        {
            Assert.IsTrue(ValidateAll().IsValid);
            var failures = new List<string>();
            foreach (var c in Rejections())
            {
                var result = ValidateAll(c.Edit);
                if (result.IsValid || !Has(result.Errors, c.Table, c.Id, c.Field, c.Fragment))
                    failures.Add($"{c.Name}: " + Dump(result.Errors));
            }
            Assert.IsEmpty(failures, string.Join("\n", failures));
        }

        // ---------- 4. 전체 카탈로그(DataSchemaValidator) 판정 일치 (FIX-06·07) ----------

        private static DataRow MakeRow(params (string k, object v)[] pairs)
        {
            var dict = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (var (k, v) in pairs) dict[k] = v;
            return new DataRow(dict);
        }

        private static object Num(object v) => v is long l ? (object)(double)l : v;

        private static DataRow EffectRow(string id, string json) => MakeRow(("id", id), ("displayName", id), ("kind", "Composite"), ("branches", ParseJson(json)));

        private static DataRow SingleRow(string id, string json)
        {
            var dict = new Dictionary<string, object>(StringComparer.Ordinal) { ["id"] = id, ["displayName"] = id };
            foreach (var kv in (IReadOnlyDictionary<string, object>)ParseJson(json)) dict[kv.Key] = Num(kv.Value);
            return new DataRow(dict);
        }

        private static DataRow OfficialCardRow(string id, Func<string, object, object> change = null)
        {
            var exp = AppendixCommonCards()[id];
            var dict = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["id"] = id, ["displayName"] = exp.name, ["kind"] = exp.kind, ["classId"] = exp.classId, ["cost"] = (double)exp.cost, ["effectId"] = exp.reference,
            };
            if (ExhaustIds.Contains(id)) dict["exhaust"] = true;
            if (EtherealIds.Contains(id)) dict["ethereal"] = true;
            if (change != null)
                foreach (string key in dict.Keys.Concat(new[] { "exhaust", "ethereal" }).Distinct().ToList())
                {
                    dict.TryGetValue(key, out object current);
                    object next = change(key, current);
                    if (next == null) dict.Remove(key); else dict[key] = next;
                }
            return new DataRow(dict);
        }

        private static readonly string[] FullSkillIds = { "RD15_C_G05", "RD15_C_G07", "RD15_C_G13", "RD15_C_G15", "RD15_C_G16", "RD15_C_G19", "RD15_C_G22", "RD15_C_G23" };

        private static Dictionary<string, List<DataRow>> BuildFullWithCommon()
        {
            var tables = DataSchemaValidationTests.BuildValidFullCatalogRows();
            foreach (var (sid, kind) in new[] { ("STATUS_BURN", "Burn"), ("STATUS_WEAK", "Weak"), ("STATUS_BIND", "Bind"), ("STATUS_POISON", "Poison") })
                tables[SchemaTableNames.StatusDef].Add(MakeRow(("id", sid), ("displayName", sid), ("kind", kind)));
            tables[EffT].AddRange(Composites.Select(kv => EffectRow(kv.Key, kv.Value)));
            foreach (string eid in new[] { "EFF.COM.G07", "EFF.COM.G16", "EFF.CUR_001", "EFF.CUR_002", "EFF.CUR_003", "EFF.CUR_004", "EFF.CUR_005" })
                tables[EffT].Add(SingleRow(eid, Singles[eid]));
            // 레거시 저주 5행을 공식 저주로, 레거시 COM 스킬 8행을 공식 공용 스킬로 치환 (총 카드 182·저주 5 유지)
            foreach (string cid in new[] { "CUR_001", "CUR_002", "CUR_003", "CUR_004", "CUR_005" })
                ReplaceRow(tables[CardT], cid, OfficialCardRow(cid));
            for (int i = 0; i < FullSkillIds.Length; i++)
                ReplaceRow(tables[CardT], $"RD15_C_S{76 + i:D3}", OfficialCardRow(FullSkillIds[i]));
            // IMP-040E FIX-06: 공식 전체 카탈로그(Official 문맥)는 공용 몬스터 7종·특성 4종이 필수다.
            Imp040eCommonMonsterDataContractTests.ApplyOfficialCommonMonsters(tables);
            // IMP-041A (RD-18 §6.12): 공식 전체 카탈로그는 일반·정예 적 20종·적 효과 6종이 필수다 (승인 원본 행 적용, 수량 유지).
            Imp041aEnemyDataContractTests.ApplyOfficialEnemies(tables);
            // IMP-041B (RD-18 §6.13): 공식 전체 카탈로그는 보스 5종·패턴 5종·보스 효과 2종이 필수다 (승인 원본 행 적용, 수량 유지).
            Imp041bBossDataContractTests.ApplyOfficialBosses(tables);
            // IMP-041C (RD-18 §6.14): 공식 전체 카탈로그는 인카운터 25종의 정확한 행이 필수다 (승인 원본 행 적용, 수량 유지).
            Imp041cEncounterDataContractTests.ApplyOfficialEncounters(tables);
            // IMP-043B (RD-18 §6.16): 공식 전체 카탈로그는 이벤트 8종·칸 템플릿 45칸의 정확한 행이 필수다 (승인 원본 행 적용, 칸 수량 유지).
            Imp043bRunEventDataContractTests.ApplyOfficialRunEvents(tables);
            // IMP-109 (PD-REV-01 A, D-113·D-114): 공식 전체 카탈로그는 ClassDef.startRelicId 4개 + Starter RelicDef 4행 + EffectDef 4행이 필수다.
            var classesWb = Raw("classes.xlsx");
            foreach (var row in classesWb[SchemaTableNames.ClassDef])
                ReplaceRow(tables[SchemaTableNames.ClassDef], (string)row["id"], new DataRow(new Dictionary<string, object>(row, StringComparer.Ordinal)));
            var relicsWb = Raw("relics.xlsx");
            foreach (var row in relicsWb[SchemaTableNames.RelicDef].Where(r => (string)r["kind"] == "Starter"))
                tables[SchemaTableNames.RelicDef].Add(new DataRow(new Dictionary<string, object>(row, StringComparer.Ordinal)));
            foreach (var row in relicsWb[EffT].Where(r => ((string)r["id"]).StartsWith("EFF.RELIC.S", StringComparison.Ordinal)))
                tables[EffT].Add(new DataRow(new Dictionary<string, object>(row, StringComparer.Ordinal)));
            return tables;
        }

        private static readonly string[] OfficialCurseIds = { "CUR_001", "CUR_002", "CUR_003", "CUR_004", "CUR_005" };

        /// <summary>
        /// PM-FIX-02 RESUME-01: 공식 검증 경로(Official 문맥) 테스트 전용 전체 카탈로그.
        /// 레거시 fixture(<see cref="DataSchemaValidationTests.BuildValidFullCatalogRows"/>)를 매번 새로 만든 복사본에
        /// 승인된 cards-common.xlsx의 공식 저주 CardDef 5행과 EffectDef 5행(EFF.CUR_001~005)을 그대로 적용한다.
        /// 레거시 CUR_001~005 행은 같은 ID의 공식 행으로 교체하므로 카드 182·저주 5 수량은 유지된다.
        /// 공식 저주 효과가 참조하는 상태(STATUS_BURN·STATUS_WEAK)만 추가한다. 레거시 fixture 원본과 제품 데이터는 바꾸지 않는다.
        /// </summary>
        internal static Dictionary<string, List<DataRow>> BuildValidOfficialFullCatalogRows()
        {
            var tables = DataSchemaValidationTests.BuildValidFullCatalogRows();
            var workbook = Raw(CardsFile);
            var curseCards = workbook[CardT].Where(r => OfficialCurseIds.Contains((string)r["id"])).ToList();
            var curseEffects = workbook[EffT].Where(r => ((string)r["id"]).StartsWith("EFF.CUR_", StringComparison.Ordinal)).ToList();
            Assert.AreEqual(5, curseCards.Count, "cards-common.xlsx 공식 저주 CardDef 5행");
            Assert.AreEqual(5, curseEffects.Count, "cards-common.xlsx 공식 저주 EffectDef 5행");
            foreach (var row in curseCards)
                ReplaceRow(tables[CardT], (string)row["id"], new DataRow(new Dictionary<string, object>(row, StringComparer.Ordinal)));
            tables[EffT].AddRange(curseEffects.Select(r => new DataRow(new Dictionary<string, object>(r, StringComparer.Ordinal))));
            foreach (var (sid, kind) in new[] { ("STATUS_BURN", "Burn"), ("STATUS_WEAK", "Weak") })
                if (!tables[SchemaTableNames.StatusDef].Any(r => r.Str("id") == sid))
                    tables[SchemaTableNames.StatusDef].Add(MakeRow(("id", sid), ("displayName", sid), ("kind", kind)));
            // IMP-040E FIX-06: 공식 전체 카탈로그(Official 문맥)는 공용 몬스터 7종·특성 4종이 필수다 (승인 원본 행 적용, 수량 유지).
            Imp040eCommonMonsterDataContractTests.ApplyOfficialCommonMonsters(tables);
            // IMP-041A (RD-18 §6.12): 공식 전체 카탈로그는 일반·정예 적 20종·적 효과 6종이 필수다 (승인 원본 행 적용, 수량 유지).
            Imp041aEnemyDataContractTests.ApplyOfficialEnemies(tables);
            // IMP-041B (RD-18 §6.13): 공식 전체 카탈로그는 보스 5종·패턴 5종·보스 효과 2종이 필수다 (승인 원본 행 적용, 수량 유지).
            Imp041bBossDataContractTests.ApplyOfficialBosses(tables);
            // IMP-041C (RD-18 §6.14): 공식 전체 카탈로그는 인카운터 25종의 정확한 행이 필수다 (승인 원본 행 적용, 수량 유지).
            Imp041cEncounterDataContractTests.ApplyOfficialEncounters(tables);
            // IMP-043B (RD-18 §6.16): 공식 전체 카탈로그는 이벤트 8종·칸 템플릿 45칸의 정확한 행이 필수다 (승인 원본 행 적용, 칸 수량 유지).
            Imp043bRunEventDataContractTests.ApplyOfficialRunEvents(tables);
            // IMP-109 (PD-REV-01 A, D-113·D-114): 공식 전체 카탈로그는 ClassDef.startRelicId 4개 + Starter RelicDef 4행 + EffectDef 4행이 필수다.
            var classesWb = Raw("classes.xlsx");
            foreach (var row in classesWb[SchemaTableNames.ClassDef])
                ReplaceRow(tables[SchemaTableNames.ClassDef], (string)row["id"], new DataRow(new Dictionary<string, object>(row, StringComparer.Ordinal)));
            var relicsWb = Raw("relics.xlsx");
            foreach (var row in relicsWb[SchemaTableNames.RelicDef].Where(r => (string)r["kind"] == "Starter"))
                tables[SchemaTableNames.RelicDef].Add(new DataRow(new Dictionary<string, object>(row, StringComparer.Ordinal)));
            foreach (var row in relicsWb[EffT].Where(r => ((string)r["id"]).StartsWith("EFF.RELIC.S", StringComparison.Ordinal)))
                tables[EffT].Add(new DataRow(new Dictionary<string, object>(row, StringComparer.Ordinal)));
            return tables;
        }

        [Test]
        public void PmFix2_OfficialTestFixture_AppliesApprovedCurseRows_AndPassesOfficialContext()
        {
            var t = BuildValidOfficialFullCatalogRows();
            foreach (var (id, name, cost, exhaust, ethereal, trigger) in new[]
            {
                ("CUR_001", "허무", 1.0, true, false, "CardPlayConfirmed"), ("CUR_002", "저주의 낙인", 0.0, false, true, "OnDraw"),
                ("CUR_003", "타락한 의지", 2.0, true, false, "CardPlayConfirmed"), ("CUR_004", "피의 대가", 0.0, false, true, "OnDraw"),
                ("CUR_005", "망각", 1.0, true, false, "CardPlayConfirmed"),
            })
            {
                var card = t[CardT].Single(r => r.Str("id") == id);
                Assert.AreEqual(name, card.Str("displayName"), id);
                Assert.AreEqual("Curse", card.Str("kind"), id);
                Assert.AreEqual("CUR", card.Str("classId"), id);
                Assert.AreEqual(cost, card.TryGetRaw("cost", out object c) ? c : null, id);
                Assert.AreEqual(exhaust, card.TryGetRaw("exhaust", out object ex) && ex is bool bx && bx, id);
                Assert.AreEqual(ethereal, card.TryGetRaw("ethereal", out object et) && et is bool be && be, id);
                Assert.AreEqual("EFF." + id, card.Str("effectId"), id);
                Assert.AreEqual(trigger, t[EffT].Single(r => r.Str("id") == "EFF." + id).Str("triggerEvent"), id);
            }
            Assert.AreEqual(192, t[CardT].Count);
            Assert.AreEqual(t[CardT].Count, t[CardT].Select(r => r.Str("id")).Distinct(StringComparer.Ordinal).Count());
            Assert.AreEqual(t[EffT].Count, t[EffT].Select(r => r.Str("id")).Distinct(StringComparer.Ordinal).Count());
            Assert.IsFalse(t[PoolT].Any(p => p.TryGetRaw("entries", out object e) && e is IEnumerable<object> list && list.Any(x => OfficialCurseIds.Contains(x as string))));
            foreach (var options in new[] { (SchemaValidationOptions)null, SchemaValidationOptions.StrictFullCatalog, SchemaValidationOptions.StructuralOnly })
            {
                var r = ValidateFull(BuildValidOfficialFullCatalogRows(), options);
                Assert.IsTrue(r.IsValid, Dump(r.Errors));
            }
            // 레거시 fixture 원본은 그대로다: 공식 적용은 복사본에만 일어난다.
            var legacy = DataSchemaValidationTests.BuildValidFullCatalogRows();
            Assert.IsFalse(legacy[CardT].Single(r => r.Str("id") == "CUR_001").TryGetRaw("effectId", out _));
            Assert.IsFalse(legacy[EffT].Any(r => r.Str("id").StartsWith("EFF.CUR_", StringComparison.Ordinal)));
        }

        private static SchemaValidationResult ValidateFull(Dictionary<string, List<DataRow>> tables, SchemaValidationOptions options = null)
        {
            var sheets = DataSchemaValidationTests.Sheets(tables);
            return DataSchemaValidator.Validate(new GameData(sheets), options);
        }

        private static void ReplaceRow(List<DataRow> rows, string id, DataRow row) => rows[rows.FindIndex(r => r.Str("id") == id)] = row;

        private static DataRow WithField(DataRow row, string key, object value)
        {
            var dict = row.Columns.ToDictionary(c => c, c => row.TryGetRaw(c, out object v) ? v : null, StringComparer.Ordinal);
            if (value == null) dict.Remove(key); else dict[key] = value;
            return new DataRow(dict);
        }

        private static Action<Dictionary<string, List<DataRow>>> FullCard(string id, string key, object value) =>
            t => ReplaceRow(t[CardT], id, WithField(t[CardT].First(r => r.Str("id") == id), key, value));

        private static Action<Dictionary<string, List<DataRow>>> FullEffect(string id, string json) =>
            t => ReplaceRow(t[EffT], id, json.StartsWith("[", StringComparison.Ordinal) ? EffectRow(id, json) : SingleRow(id, json));

        [Test]
        public void FullCatalog_LegacyFixturePreserved_AcceptsCommonCurseContracts_AndRejectsSameCasesAsStaging()
        {
            var legacy = ValidateFull(DataSchemaValidationTests.BuildValidFullCatalogRows(), SchemaValidationOptions.LegacyFullCatalog);
            Assert.IsTrue(legacy.IsValid, "FIX-07 레거시 검증 데이터 보존: " + Dump(legacy.Errors));
            var ok = ValidateFull(BuildFullWithCommon());
            Assert.IsTrue(ok.IsValid, Dump(ok.Errors));

            var cases = new (string name, Action<Dictionary<string, List<DataRow>>> edit, string table, string id, string field, string fragment)[]
            {
                ("G05 duration RoundEnd", FullEffect("EFF.COM.G05", F1("AllyAtkAdd", "RoundEnd")), EffT, "EFF.COM.G05", "branches[0].steps[0].duration", "능력치 강화 수명"),
                ("G19 as AllyAtkAdd", FullEffect("EFF.COM.G19", F1("AllyAtkAdd", "RoundEnd")), EffT, "EFF.COM.G19", "branches[0].steps", "효과 단계와 순서"),
                ("G22 order swap", FullEffect("EFF.COM.G22", Seq(G22Step2, G22Step1)), EffT, "EFF.COM.G22", "branches[0].steps", "승인된 순차 효과 형태"),
                ("G22 shape on other effect", FullEffect("EFF.COM.G15", G22), EffT, "EFF.COM.G15", "branches[0].steps", "EFF.COM.G22 전용"),
                ("G23 filter", FullEffect("EFF.COM.G23", G23.Replace("CommonNonMonsterSkillCard", "OriginalMonsterCard")), EffT, "EFF.COM.G23", "branches[0].steps[0].cardFilter", "CommonNonMonsterSkillCard"),
                ("F22 on other effect", FullEffect("EFF.COM.G22", G23), EffT, "EFF.COM.G22", "branches", "EFF.COM.G23 전용"),
                ("G13 burn 2", FullEffect("EFF.COM.G13", G13.Replace("\"amount\":1,", "\"amount\":2,")), EffT, "EFF.COM.G13", "branches", "공식 공용·저주 효과"),
                ("onDraw trigger swap", FullEffect("EFF.CUR_004", Singles["EFF.CUR_004"].Replace("OnDraw", "CardPlayConfirmed")), EffT, "EFF.CUR_004", "triggerEvent", "공식 공용·저주 효과"),
                ("unplayable ethereal missing", FullCard("CUR_004", "ethereal", null), CardT, "CUR_004", "ethereal", "ethereal"),
                ("unplayable cost 1", FullCard("CUR_002", "cost", 1.0), CardT, "CUR_002", "cost", "공식 공용·저주 카드"),
                ("CUR_005 exhaust missing", FullCard("CUR_005", "exhaust", null), CardT, "CUR_005", "exhaust", "exhaust"),
                ("G23 exhaust missing", FullCard("RD15_C_G23", "exhaust", null), CardT, "RD15_C_G23", "exhaust", "exhaust"),
                ("curse effectId missing", FullCard("CUR_003", "effectId", null), CardT, "CUR_003", "effectId", "Curse"),
                ("curse class COM", FullCard("CUR_003", "classId", "COM"), CardT, "CUR_003", "classId", "Curse"),
                ("COM card handler", FullCard("RD15_C_G07", "effectId", "Execute"), CardT, "RD15_C_G07", "effectId", "HandlerId"),
                ("COM card uses curse effect", FullCard("RD15_C_G07", "effectId", "EFF.CUR_003"), CardT, "RD15_C_G07", "effectId", "'EFF.CUR_003'는 CUR 카드만"),
                ("COM poison grant", FullEffect("EFF.COM.G16", Singles["EFF.COM.G16"].Replace("STATUS_WEAK", "STATUS_POISON")), CardT, "RD15_C_G16", "effectId", "Poison"),
                ("CUR_001 not curse", t => { FullCard("CUR_001", "kind", "Skill")(t); FullCard("CUR_001", "classId", "COM")(t); },
                    SchemaTableNames.BossPatternDef, "BP.BOSS.B3", "curseCardId", "저주 카드"),
                ("curse card pool", t => t[PoolT].Add(MakeRow(("id", "POOL.CLASS.NEC"), ("displayName", "풀"), ("kind", "Card"), ("entries", new List<object> { "CUR_002" }))),
                    PoolT, "POOL.CLASS.NEC", "entries[0]", "저주"),
            };
            var failures = new List<string>();
            foreach (var c in cases)
            {
                var t = BuildFullWithCommon();
                c.edit(t);
                var r = ValidateFull(t);
                if (!Has(r.Errors, c.table, c.id, c.field, c.fragment)) failures.Add($"full {c.name}: " + Dump(r.Errors));
            }
            Assert.IsEmpty(failures, string.Join("\n", failures));
        }

        // ---------- 5. PM-FIX-01·02: 공식 효과 존재 여부와 무관한 공식 카드 계약 (우회 차단 F01~F09) ----------

        private static Action<Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>> StripCommonEffects(params string[] keep) =>
            all => all[CardsFile]["EffectDef"].RemoveAll(r => !keep.Contains((string)r["id"]));

        private static void DropCommonEffectSheet(Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>> all) =>
            all[CardsFile].Remove("EffectDef");

        private static IEnumerable<(string name, Action<Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>> edit, (string id, string field, string fragment)[] expected)> BypassCases()
        {
            yield return ("F01", Both(StripCommonEffects(), Card("RD15_C_G02", "effectId", "EFF.ATK.ROUND1")),
                new[] { ("RD15_C_G02", "effectId", "공식 공용·저주 카드") });
            yield return ("F02", Both(StripCommonEffects(), Card("CUR_003", "effectId", null)),
                new[] { ("CUR_003", "effectId", "Curse") });
            yield return ("F03", Both(DropCommonEffectSheet, Card("RD15_C_G02", "cost", 1L), Card("CUR_002", "cost", 1L)),
                new[] { ("RD15_C_G02", "cost", "공식 공용·저주 카드"), ("CUR_002", "cost", "공식 공용·저주 카드") });
            yield return ("F04", Both(DropCommonEffectSheet, Card("CUR_003", "kind", "Skill"), Card("CUR_003", "classId", "COM"), Card("RD15_C_G07", "classId", "CLASS.NEC")),
                new[] { ("CUR_003", "kind", "공식 공용·저주 카드"), ("CUR_003", "classId", "공식 공용·저주 카드"), ("RD15_C_G07", "classId", "공식 공용·저주 카드") });
            yield return ("F05", Both(DropCommonEffectSheet, Card("CUR_004", "ethereal", null), Card("CUR_004", "exhaust", true), Card("RD15_C_G07", "exhaust", true), Card("CUR_001", "exhaust", null)),
                new[] { ("CUR_004", "ethereal", "ethereal"), ("CUR_004", "exhaust", "Exhaust"), ("RD15_C_G07", "exhaust", "Exhaust"), ("CUR_001", "exhaust", "exhaust") });
            yield return ("F06", Both(StripCommonEffects("EFF.COM.G02"), Card("CUR_005", "cost", 2L)),
                new[] { ("CUR_005", "cost", "공식 공용·저주 카드") });
        }

        [Test]
        public void PmFix_F01_F06_Staging_OfficialCardContractEnforcedWithoutOfficialEffects()
        {
            var failures = new List<string>();
            foreach (var c in BypassCases())
            {
                var full = ValidateAll(c.edit);
                var aloneSheets = new Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>(StringComparer.Ordinal) { [CardsFile] = Raw(CardsFile) };
                c.edit(aloneSheets);
                var alone = CatalogStagingValidator.Validate(new[] { ToDocument(CardsFile, aloneSheets[CardsFile]) }, Imp039bEleCardDataContractTests.OfficialRegistry());
                foreach (var (scope, result) in new[] { ("full", full), ("alone", alone) })
                    foreach (var (id, field, fragment) in c.expected)
                        if (result.IsValid || !Has(result.Errors, CardT, id, field, fragment))
                            failures.Add($"{c.name}/{scope} {id}.{field}: " + Dump(result.Errors));
            }
            Assert.IsEmpty(failures, string.Join("\n", failures));
        }

        [Test]
        public void PmFix_F07_F08_Staging_PendingPolicyAndPreCommonCombinationUnchanged()
        {
            // F07: 정상 공식 staging 외부 참조 보류는 계약 위반이 아니다 (단독 15/44). IMP-040E: 전체는 공통 몬스터 해소로 보류 0/해결 847.
            var alone = CatalogStagingValidator.Validate(new[] { ToDocument(CardsFile, Raw(CardsFile)) }, Imp039bEleCardDataContractTests.OfficialRegistry());
            Assert.IsTrue(alone.IsValid, Dump(alone.Errors));
            Assert.AreEqual((17, 52), (alone.PendingExternalReferences.Count, alone.ResolvedInternalReferenceCount));
            var full = ValidateAll();
            Assert.IsTrue(full.IsValid, Dump(full.Errors));
            // IMP-041A: enemies.xlsx 적 내부 11 + 적 외부 해소 8 → 866, IMP-041B: bosses.xlsx 보스 내부 9 + 외부 해소 8 → 883, IMP-041C: encounters.xlsx 원소 66 → 949
            Assert.AreEqual((0, 836 + 7 + 4 + 11 + 8 + 9 + 8 + 66 + 49 + 6 + 30 + 11), (full.PendingExternalReferences.Count, full.ResolvedInternalReferenceCount)); // IMP-043B: +49, FIX-QA-05 (#379): NodeBuff poolId 3·effectId 3 +6, IMP-109: +11 (1045)
            // F08: 공통 도메인(cards-common.xlsx, IMP-040E monsters-common.xlsx)이 없는 기존 staging 조합은 IMP-040D 결과(보류 CUR_001 1건, 해결 783)를 유지한다.
            // IMP-041A·041B·041C·043B: 그 뒤에 추가된 enemies.xlsx·bosses.xlsx·encounters.xlsx·run-events.xlsx도 기존 조합에서 뺀다 (CUR_001 보류 추가).
            var withoutCommon = AllSheets().Where(kv => kv.Key != CardsFile && kv.Key != "monsters-common.xlsx" && kv.Key != "enemies.xlsx" && kv.Key != "bosses.xlsx" && kv.Key != "encounters.xlsx" && kv.Key != "run-events.xlsx").Select(kv => ToDocument(kv.Key, kv.Value)).ToArray();
            var pre = CatalogStagingValidator.Validate(withoutCommon, Imp039bEleCardDataContractTests.OfficialRegistry());
            Assert.IsTrue(pre.IsValid, Dump(pre.Errors));
            CollectionAssert.AreEqual(new[] { "CUR_001" }, pre.PendingExternalReferences.Select(p => p.TargetId).ToArray());
            Assert.AreEqual(783 + 6 + 20 + 8, pre.ResolvedInternalReferenceCount); // FIX-QA-05 (#379): +6, IMP-093: +20, IMP-109: startRelicId 4 + Starter effectId 4 = +8 (보류 CUR_001 1건 유지)
        }

        private static void RemoveCommonEffects(Dictionary<string, List<DataRow>> t, params string[] keep) =>
            t[EffT].RemoveAll(r => CompositeEffectSchema.CommonEffectCardClass(r.Str("id")) != null && !keep.Contains(r.Str("id")));

        [Test]
        public void PmFix_F01_F09_FullCatalog_SameVerdictAsStaging_AndLegacyFixturePreserved()
        {
            var cases = new (string name, Action<Dictionary<string, List<DataRow>>> edit, (string id, string field, string fragment)[] expected)[]
            {
                ("F01", t => { RemoveCommonEffects(t); FullCard("RD15_C_G07", "effectId", "EFF.DMG")(t); },
                    new[] { ("RD15_C_G07", "effectId", "공식 공용·저주 카드") }),
                ("F02", t => { RemoveCommonEffects(t); FullCard("CUR_003", "effectId", null)(t); },
                    new[] { ("CUR_003", "effectId", "Curse") }),
                ("F03", t => { RemoveCommonEffects(t); FullCard("RD15_C_G05", "cost", 1.0)(t); FullCard("CUR_002", "cost", 1.0)(t); },
                    new[] { ("RD15_C_G05", "cost", "공식 공용·저주 카드"), ("CUR_002", "cost", "공식 공용·저주 카드") }),
                ("F04", t => { RemoveCommonEffects(t); FullCard("CUR_003", "kind", "Skill")(t); FullCard("CUR_003", "classId", "COM")(t); FullCard("RD15_C_G07", "classId", "CLASS.NEC")(t); },
                    new[] { ("CUR_003", "kind", "공식 공용·저주 카드"), ("CUR_003", "classId", "공식 공용·저주 카드"), ("RD15_C_G07", "classId", "공식 공용·저주 카드") }),
                ("F05", t => { RemoveCommonEffects(t); FullCard("CUR_004", "ethereal", null)(t); FullCard("CUR_004", "exhaust", true)(t); FullCard("RD15_C_G07", "exhaust", true)(t); FullCard("CUR_001", "exhaust", null)(t); },
                    new[] { ("CUR_004", "ethereal", "ethereal"), ("CUR_004", "exhaust", "Exhaust"), ("RD15_C_G07", "exhaust", "Exhaust"), ("CUR_001", "exhaust", "exhaust") }),
                ("F06", t => { RemoveCommonEffects(t, "EFF.COM.G07"); FullCard("CUR_005", "cost", 2.0)(t); },
                    new[] { ("CUR_005", "cost", "공식 공용·저주 카드") }),
            };
            var failures = new List<string>();
            foreach (var c in cases)
            {
                var t = BuildFullWithCommon();
                c.edit(t);
                var r = ValidateFull(t);
                foreach (var (id, field, fragment) in c.expected)
                    if (r.IsValid || !Has(r.Errors, CardT, id, field, fragment))
                        failures.Add($"full {c.name} {id}.{field}: " + Dump(r.Errors));
            }
            Assert.IsEmpty(failures, string.Join("\n", failures));

            // F08: 공용 도메인 공식 ID가 하나도 없는 레거시 전체 카탈로그(효과 없는 CUR_001~005, EFF.DMG COM 스킬)는 기존대로 통과한다.
            var legacy = ValidateFull(DataSchemaValidationTests.BuildValidFullCatalogRows(), SchemaValidationOptions.LegacyFullCatalog);
            Assert.IsTrue(legacy.IsValid, Dump(legacy.Errors));
            Assert.IsTrue(ValidateFull(BuildFullWithCommon()).IsValid);
        }

        // ---------- 6. PM-FIX-02: 전체 카탈로그 공식/레거시 검증 문맥 (F10~F16) ----------

        /// <summary>공식 공통 도메인(RD15_C_G* 카드, EFF.COM.*·EFF.CUR_* 효과, POOL.COMMON)을 모두 뺀 전체 카탈로그. 공식 저주 5행은 남긴다.</summary>
        private static Dictionary<string, List<DataRow>> BuildFullWithoutCommonDomain()
        {
            var legacy = DataSchemaValidationTests.BuildValidFullCatalogRows();
            var t = BuildFullWithCommon();
            t[EffT].RemoveAll(r => CompositeEffectSchema.CommonEffectCardClass(r.Str("id")) != null);
            t[PoolT].RemoveAll(r => r.Str("id") == "POOL.COMMON");
            for (int i = 0; i < FullSkillIds.Length; i++)
                ReplaceRow(t[CardT], FullSkillIds[i], legacy[CardT].First(r => r.Str("id") == $"RD15_C_S{76 + i:D3}"));
            // IMP-040E: 공식 빌더가 적용한 공용 몬스터 카드 7종·몬스터 7종·특성 4종도 공통 도메인이므로 함께 뺀다.
            Imp040eCommonMonsterDataContractTests.RevertOfficialCommonMonsters(t);
            Assert.IsFalse(t[CardT].Any(r => r.Str("id").StartsWith("RD15_C_G", StringComparison.Ordinal)));
            return t;
        }

        private static readonly (string name, Action<Dictionary<string, List<DataRow>>> edit, (string id, string field, string fragment)[] expected)[] CurseContextCases =
        {
            // F10: 공통 도메인 전체 제거 후 공식 저주 효과 참조를 다른 유효 효과로 교체
            ("F10", FullCard("CUR_003", "effectId", "EFF.DMG"), new[] { ("CUR_003", "effectId", "공식 공용·저주 카드") }),
            // F11: 같은 조건에서 공식 저주 effectId 제거
            ("F11", FullCard("CUR_003", "effectId", null), new[] { ("CUR_003", "effectId", "Curse") }),
            // F12: 같은 조건에서 비용·종류·소유권·키워드 변조
            ("F12", t => { FullCard("CUR_002", "cost", 1.0)(t); FullCard("CUR_003", "kind", "Skill")(t); FullCard("CUR_003", "classId", "COM")(t);
                           FullCard("CUR_004", "ethereal", null)(t); FullCard("CUR_004", "exhaust", true)(t); FullCard("CUR_001", "exhaust", null)(t); },
                new[] { ("CUR_002", "cost", "공식 공용·저주 카드"), ("CUR_003", "kind", "공식 공용·저주 카드"), ("CUR_003", "classId", "공식 공용·저주 카드"),
                        ("CUR_004", "ethereal", "ethereal"), ("CUR_004", "exhaust", "Exhaust"), ("CUR_001", "exhaust", "exhaust") }),
            // F15: 공식 데이터가 레거시 형태(효과 없는 저주 5행)로 누락·변조되어도 Official 문맥은 Legacy로 바뀌지 않는다
            ("F15", t => { var legacy = DataSchemaValidationTests.BuildValidFullCatalogRows();
                           foreach (string cid in new[] { "CUR_001", "CUR_002", "CUR_003", "CUR_004", "CUR_005" }) ReplaceRow(t[CardT], cid, legacy[CardT].First(r => r.Str("id") == cid)); },
                new[] { ("CUR_001", "effectId", "Curse"), ("CUR_002", "cost", "공식 공용·저주 카드"), ("CUR_005", "displayName", "공식 공용·저주 카드") }),
        };

        [Test]
        public void PmFix2_F10_F12_F15_FullCatalog_OfficialContext_EnforcesCurseContractWithoutCommonDomain()
        {
            var failures = new List<string>();
            foreach (var c in CurseContextCases)
                foreach (var (label, options) in new[] { ("default", (SchemaValidationOptions)null), ("strict", SchemaValidationOptions.StrictFullCatalog) })
                {
                    var t = BuildFullWithoutCommonDomain();
                    c.edit(t);
                    var r = DataSchemaValidator.Validate(new GameData(DataSchemaValidationTests.Sheets(t)), options);
                    foreach (var (id, field, fragment) in c.expected)
                        if (r.IsValid || !Has(r.Errors, CardT, id, field, fragment))
                            failures.Add($"{c.name}/{label} {id}.{field}: " + Dump(r.Errors));
                }
            // F15: 레거시 전체 카탈로그 fixture를 공식 문맥(기본값)으로 검증하면 공식 저주 계약 위반으로 거부한다.
            var legacyAsOfficial = ValidateFull(DataSchemaValidationTests.BuildValidFullCatalogRows());
            foreach (string cid in new[] { "CUR_001", "CUR_002", "CUR_003", "CUR_004", "CUR_005" })
                if (legacyAsOfficial.IsValid || !Has(legacyAsOfficial.Errors, CardT, cid, "effectId", "Curse"))
                    failures.Add($"F15/legacy-as-official {cid}.effectId: " + Dump(legacyAsOfficial.Errors));
            Assert.IsEmpty(failures, string.Join("\n", failures));
        }

        [Test]
        public void PmFix2_F13_FullCatalog_OfficialContext_AcceptsOfficialCurseData()
        {
            Assert.IsTrue(ValidateFull(BuildFullWithCommon()).IsValid, Dump(ValidateFull(BuildFullWithCommon()).Errors));
            var strict = DataSchemaValidator.Validate(new GameData(DataSchemaValidationTests.Sheets(BuildFullWithCommon())), SchemaValidationOptions.StrictFullCatalog);
            Assert.IsTrue(strict.IsValid, Dump(strict.Errors));
        }

        [Test]
        public void PmFix2_F16_OfficialCallPaths_LoadValidatedSchemaAndOfficialCatalogLoader_ApplyOfficialContext()
        {
            var t = BuildFullWithoutCommonDomain();
            FullCard("CUR_003", "effectId", "EFF.DMG")(t);
            var docs = OfficialCatalogLoaderTests.ExporterDocuments(t);
            var schema = GameDataLoader.LoadValidatedSchema(docs.Select(kv => new KeyValuePair<string, string>(kv.Key.Substring(0, kv.Key.Length - ".json".Length), kv.Value)));
            Assert.IsFalse(schema.IsValid, "LoadValidatedSchema");
            Assert.IsTrue(Has(schema.Errors, CardT, "CUR_003", "effectId", "공식 공용·저주 카드"), Dump(schema.Errors));

            string dir = Path.Combine(Path.GetTempPath(), "imp039e-pmfix2-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                OfficialCatalogLoaderTests.WriteOfficialCatalogFixture(dir, t);
                var load = OfficialCatalogLoader.LoadDirectory(dir);
                Assert.IsFalse(load.IsValid, "OfficialCatalogLoader");
                Assert.IsTrue(Has(load.Errors, CardT, "CUR_003", "effectId", "공식 공용·저주 카드"), Dump(load.Errors));
            }
            finally { Directory.Delete(dir, true); }
        }

        [Test]
        public void PmFix2_F14_FullCatalog_LegacyContext_PreservesLegacyFixture_AndKeepsOtherContracts()
        {
            // 레거시 fixture 데이터는 그대로다. Legacy 문맥(수량 강제·미강제)에서 기존대로 통과한다.
            foreach (var options in new[] { SchemaValidationOptions.LegacyFullCatalog, SchemaValidationOptions.LegacyStructuralOnly })
            {
                var r = ValidateFull(DataSchemaValidationTests.BuildValidFullCatalogRows(), options);
                Assert.IsTrue(r.IsValid, Dump(r.Errors));
                Assert.AreEqual(CatalogValidationContext.Legacy, options.Context);
            }
            Assert.AreEqual(CatalogValidationContext.Official, new SchemaValidationOptions().Context);
            Assert.AreEqual(CatalogValidationContext.Official, SchemaValidationOptions.StrictFullCatalog.Context);
            Assert.AreEqual(CatalogValidationContext.Official, SchemaValidationOptions.StructuralOnly.Context);
            Assert.Throws<ArgumentOutOfRangeException>(() => new SchemaValidationOptions(true, (CatalogValidationContext)7));

            // Legacy 문맥도 검증 전체를 건너뛰지 않는다: 공식 RD15_C_G* 고정, Curse⇔CUR, 저주 카드 풀 금지는 그대로 거부한다.
            var failures = new List<string>();
            var legacyCases = new (string name, Action<Dictionary<string, List<DataRow>>> edit, string table, string id, string field, string fragment)[]
            {
                ("G card cost", FullCard("RD15_C_G05", "cost", 3.0), CardT, "RD15_C_G05", "cost", "공식 공용·저주 카드"),
                ("curse kind", FullCard("CUR_002", "classId", "COM"), CardT, "CUR_002", "classId", "CUR"),
                ("curse pool", t => t[PoolT].Add(MakeRow(("id", "POOL.CLASS.NEC"), ("displayName", "풀"), ("kind", "Card"), ("entries", new List<object> { "CUR_002" }))),
                    PoolT, "POOL.CLASS.NEC", "entries[0]", "저주"),
            };
            foreach (var c in legacyCases)
            {
                var t = BuildFullWithCommon();
                c.edit(t);
                var r = ValidateFull(t, SchemaValidationOptions.LegacyFullCatalog);
                if (r.IsValid || !Has(r.Errors, c.table, c.id, c.field, c.fragment)) failures.Add($"legacy {c.name}: " + Dump(r.Errors));
            }
            Assert.IsEmpty(failures, string.Join("\n", failures));
        }
    }
}
