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
    /// IMP-040D (#199) HOL 몬스터 staging 계약과 RD-18 §6.9 (D-1 F21, D-2 OnSummonOrSelfRevived, D-3 7테이블·부활 트리거 보완, FIX-01~07).
    /// 기대값은 RD-18 부록 §2, RD-15 R3-A·R3-E, RD-21 PACKAGE-02에서 가져온다.
    /// 거부 사례 표는 tools/test_check_catalog_staging_hol_monsters.py와 같다 (C# staging·전체 카탈로그·Python 3경로 일치).
    /// 정적 데이터 계약만 검증한다. 16종 특성 실행은 RUNTIME-DEFERRED 후속 런타임 책임이다.
    /// </summary>
    [Category("IMP_040D")]
    public class Imp040dHolMonsterDataContractTests
    {
        private const string MonstersFile = "monsters-hol.xlsx";
        private const string MonT = SchemaTableNames.AllyMonsterDef;
        private const string EffT = SchemaTableNames.EffectDef;
        private const string CardT = SchemaTableNames.CardDef;
        private const string RelicT = SchemaTableNames.RelicDef;
        private const string NodeBuffT = SchemaTableNames.NodeBuffDef;
        private const string FloorT = SchemaTableNames.FloorEffectDef;
        private const string EnemyT = SchemaTableNames.EnemyDef;
        private const string BossPatternT = SchemaTableNames.BossPatternDef;

        private const string F21BranchesJson =
            "[{\"target\":\"RevivedAllyBundle\",\"when\":{},\"limit\":\"OncePerEntity\"," +
            "\"steps\":[{\"op\":\"AllyAtkAdd\",\"to\":\"RevivedAlly\",\"amount\":2,\"duration\":\"EntityOrBattleEnd\"}," +
            "{\"op\":\"Shield\",\"to\":\"RevivedAlly\",\"amount\":3}]}]";

        private static readonly (string code, string name, int hp, int atk, int def, int cardCost, bool taunt, string[] traits)[] OfficialMonsters =
        {
            ("SM01", "견습 기사", 6, 2, 0, 1, false, Array.Empty<string>()),
            ("NM01", "이단 심판관", 6, 3, 0, 1, false, Array.Empty<string>()), // IMP-109 (UD-01 A, D-112): ATK 4 -> 3
            ("NM02", "철퇴병", 7, 2, 0, 1, false, Array.Empty<string>()), // IMP-109 (UD-01 A, D-112): ATK 3 -> 2
            ("NM03", "고위 심판관", 7, 6, 0, 2, false, Array.Empty<string>()),
            ("NM04", "빛의 창병", 9, 5, 0, 2, false, Array.Empty<string>()),
            ("NM05", "방패병", 9, 2, 2, 2, true, Array.Empty<string>()),
            ("NM06", "신성한 수도사", 5, 2, 1, 1, false, new[] { "EFF.MON.HOL.NM06" }),
            ("NM07", "견습 사제", 5, 2, 0, 1, false, new[] { "EFF.MON.HOL.NM07" }),
            ("NM08", "분향의 시종", 6, 2, 0, 1, false, new[] { "EFF.MON.HOL.NM08" }),
            ("NM09", "구원자", 8, 3, 1, 2, false, new[] { "EFF.MON.HOL.NM09" }),
            ("NM10", "성소 수호자", 8, 3, 1, 2, false, new[] { "EFF.MON.HOL.NM10" }),
            ("NM11", "축복받은 성기사", 7, 5, 0, 2, false, new[] { "EFF.MON.HOL.NM11" }),
            ("NM12", "성소 종지기", 6, 2, 0, 1, false, new[] { "EFF.MON.HOL.NM12" }),
            ("NM13", "전장의 부제", 8, 4, 0, 2, false, new[] { "EFF.MON.HOL.NM13" }),
            ("NM14", "순례의 수문장", 9, 2, 1, 2, true, new[] { "EFF.MON.HOL.NM14" }), // IMP-109 (UD-01 A, D-112): HP 10 -> 9
            ("NM15", "서임 기사", 8, 4, 0, 2, false, new[] { "EFF.MON.HOL.NM15" }),
            ("TP01", "발키리", 12, 8, 1, 3, false, new[] { "EFF.MON.HOL.TP01.A", "EFF.MON.HOL.TP01.B" }),
            ("TP02", "대천사", 14, 5, 2, 3, false, new[] { "EFF.MON.HOL.TP02.A", "EFF.MON.HOL.TP02.B" }),
            ("TP03", "성역 기사", 15, 4, 0, 3, true, new[] { "EFF.MON.HOL.TP03.A", "EFF.MON.HOL.TP03.B" }), // IMP-109 (UD-01 A, D-112): ATK 6->4, DEF 1->0
        };

        private static readonly string[] ExpectedRk04Eligible =
        {
            "RD15_M_HOL_NM10", "RD15_M_HOL_NM11", "RD15_M_HOL_NM14",
            "RD15_M_HOL_NM15", "RD15_M_HOL_TP01", "RD15_M_HOL_TP03",
        };

        private static readonly string[] ExpectedHealEffects =
        {
            "EFF.MON.HOL.NM06", "EFF.MON.HOL.NM07", "EFF.MON.HOL.NM09",
            "EFF.MON.HOL.NM15", "EFF.MON.HOL.TP01.A", "EFF.MON.HOL.TP02.A", "EFF.MON.HOL.TP02.B",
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

        private static Dictionary<string, (string name, int hp, int atk, int def, string cardId)> AppendixHolMonsters()
        {
            var outMap = new Dictionary<string, (string, int, int, int, string)>(StringComparer.Ordinal);
            string section = "";
            foreach (string raw in File.ReadAllLines(Path.Combine(RepoRoot(), "docs", "redesign", "RD-18_부록_콘텐츠_ID_등록표.md")))
            {
                if (raw.StartsWith("## ", StringComparison.Ordinal)) { section = raw; continue; }
                if (!section.StartsWith("## 2.", StringComparison.Ordinal) || !raw.StartsWith("| `RD15_M_HOL_", StringComparison.Ordinal)) continue;
                string[] cols = raw.Trim().Trim('|').Split('|').Select(c => c.Trim()).ToArray();
                outMap[cols[0].Trim('`')] = (cols[1], int.Parse(cols[4], CultureInfo.InvariantCulture), int.Parse(cols[5], CultureInfo.InvariantCulture),
                    int.Parse(cols[6], CultureInfo.InvariantCulture), cols[7].Trim('`'));
            }
            return outMap;
        }

        // ---------- 0. 기존 결함 2건 독립 Red/Green 검증 (D-3·FIX-05: monsters-hol.xlsx 무관) ----------

        [Test]
        public void ExistingDefect1_And_2_NonMonsterTables_MustRejectMonsterOnly_MonsterDomain_AndEntityCombatLimitEffects()
        {
            // 결함 1: FloorEffectDef·EnemyDef·BossPatternDef에서 몬스터 전용 효과(ExtraAttack / F15 / originalCardCombatLimit)와 몬스터 도메인 EFF.MON.* 참조 거부
            // 결함 2: entityCombatLimit 효과가 비몬스터 테이블(RelicDef·NodeBuffDef·FloorEffectDef·EnemyDef·BossPatternDef)에서 참조되는 우회 거부
            // 1) 전체 카탈로그(DataSchemaValidator) 경로: monsters-hol.xlsx 없이 순수 기존 BEA/ELE 효과 패턴으로 확인
            var cases = new (string name, string table, string effectId, DataRow effectRow, string expectedFragment)[]
            {
                ("FloorEffectDef refs ExtraAttack", FloorT, "EFF.MON.ELE.FS03",
                    MakeRow(("id", "EFF.MON.ELE.FS03"), ("displayName", "추가 공격"), ("kind", "ExtraAttack"), ("applicationMode", "Grant"),
                        ("amount", 1.0), ("triggerEvent", "OnKill"), ("targetScope", "Self"), ("sourceFilter", "OwnDirectAttackDamage"),
                        ("limitScope", "Round"), ("limitCount", 1.0), ("successRule", "ExtraAttackGranted")),
                    "몬스터"),
                ("EnemyDef refs F15 monster composite", EnemyT, "EFF.MON.ELE.TP03.B",
                    MakeRow(("id", "EFF.MON.ELE.TP03.B"), ("displayName", "융합 묶음"), ("kind", "Composite"),
                        ("triggerEvent", "FusionResultPlaced"), ("targetScope", "PlacedFusionResult"), ("entityCombatLimit", 2.0), ("successRule", "BundleTargetBuffed"),
                        ("branches", ParseJson("[{\"target\":\"FusionResultBundle\",\"when\":{},\"limit\":\"OncePerEntity\",\"steps\":[{\"op\":\"MaxHpAdd\",\"to\":\"PlacedFusionResult\",\"amount\":3,\"duration\":\"EntityOrBattleEnd\"},{\"op\":\"AllyAtkAdd\",\"to\":\"PlacedFusionResult\",\"amount\":2,\"duration\":\"EntityOrBattleEnd\"},{\"op\":\"Shield\",\"to\":\"PlacedFusionResult\",\"amount\":5}]}]"))),
                    "몬스터"),
                ("BossPatternDef refs monster-domain Shield", BossPatternT, "EFF.MON.BEA.NM06",
                    MakeRow(("id", "EFF.MON.BEA.NM06"), ("displayName", "소환 Shield"), ("kind", "Shield"), ("applicationMode", "Grant"),
                        ("amount", 2.0), ("triggerEvent", "OnSummon"), ("targetScope", "Self"), ("sourceFilter", "ShieldAbsorbAndExpire")),
                    "몬스터"),
                ("RelicDef refs entityCombatLimit", RelicT, "EFF.MON.BEA.NM09",
                    MakeRow(("id", "EFF.MON.BEA.NM09"), ("displayName", "처치 ATK"), ("kind", "AllyAtkAdd"), ("applicationMode", "Grant"),
                        ("amount", 1.0), ("triggerEvent", "OnKill"), ("targetScope", "Self"), ("sourceFilter", "OwnDirectAttackDamage"),
                        ("entityCombatLimit", 2.0), ("successRule", "ActualAtkGainAtLeastOne")),
                    "몬스터"),
                ("NodeBuffDef refs entityCombatLimit", NodeBuffT, "EFF.MON.BEA.NM09",
                    MakeRow(("id", "EFF.MON.BEA.NM09"), ("displayName", "처치 ATK"), ("kind", "AllyAtkAdd"), ("applicationMode", "Grant"),
                        ("amount", 1.0), ("triggerEvent", "OnKill"), ("targetScope", "Self"), ("sourceFilter", "OwnDirectAttackDamage"),
                        ("entityCombatLimit", 2.0), ("successRule", "ActualAtkGainAtLeastOne")),
                    "몬스터"),
                ("EnemyDef refs entityCombatLimit", EnemyT, "EFF.MON.BEA.NM09",
                    MakeRow(("id", "EFF.MON.BEA.NM09"), ("displayName", "처치 ATK"), ("kind", "AllyAtkAdd"), ("applicationMode", "Grant"),
                        ("amount", 1.0), ("triggerEvent", "OnKill"), ("targetScope", "Self"), ("sourceFilter", "OwnDirectAttackDamage"),
                        ("entityCombatLimit", 2.0), ("successRule", "ActualAtkGainAtLeastOne")),
                    "몬스터"),
            };

            foreach (var c in cases)
            {
                var tables = DataSchemaValidationTests.BuildValidFullCatalogRows();
                tables[EffT].Add(c.effectRow);
                string ownerClass = c.effectId.StartsWith("EFF.MON.ELE.", StringComparison.Ordinal) ? "CLASS.ELE" : "CLASS.BEA";
                int ownerIdx = c.effectId.EndsWith("FS03", StringComparison.Ordinal)
                    ? tables[MonT].FindIndex(r => r.Str("kind") == "Fusion")
                    : 20;
                string ownerMon = tables[MonT][ownerIdx].Str("id");
                string ownerKind = tables[MonT][ownerIdx].Str("kind");
                tables[MonT][ownerIdx] = MakeRow(("id", ownerMon), ("displayName", "소유자"), ("kind", ownerKind),
                    ("classId", ownerClass), ("hp", 6.0), ("atk", 2.0), ("def", 0.0), ("effectId", c.effectId));

                string targetId;
                if (c.table == FloorT)
                {
                    targetId = tables[FloorT][0].Str("id");
                    tables[FloorT][0] = MakeRow(("id", targetId), ("displayName", "층 효과"), ("kind", "FloorDebuff"), ("floor", 1.0), ("effectId", c.effectId));
                }
                else if (c.table == EnemyT)
                {
                    targetId = tables[EnemyT][0].Str("id");
                    tables[EnemyT][0] = MakeRow(("id", targetId), ("displayName", "적"), ("kind", "Normal"), ("hp", 10.0), ("atk", 3.0), ("def", 0.0),
                        ("actionClass", "OtherSpecial"), ("effectId", c.effectId));
                }
                else if (c.table == BossPatternT)
                {
                    targetId = tables[BossPatternT][0].Str("id");
                    string bossId = tables[BossPatternT][0].Str("bossId");
                    tables[BossPatternT][0] = MakeRow(("id", targetId), ("displayName", "보스 패턴"), ("kind", "Cycle"), ("bossId", bossId),
                        ("actionClass", "OtherSpecial"), ("effectId", c.effectId));
                }
                else if (c.table == RelicT)
                {
                    targetId = tables[RelicT][0].Str("id");
                    tables[RelicT][0] = MakeRow(("id", targetId), ("displayName", "유물"), ("kind", "Normal"), ("poolId", RelicPoolIds.Normal),
                        ("effectId", c.effectId), ("limitScope", "Combat"), ("limitCount", 1.0), ("successRule", "Any"));
                }
                else
                {
                    targetId = tables[NodeBuffT][0].Str("id");
                    tables[NodeBuffT][0] = MakeRow(("id", targetId), ("displayName", "노드 버프"), ("kind", "NodeBuff"),
                        ("poolId", SchemaInvariants.NodeBuffPoolId), ("value", 1.0), ("effectId", c.effectId));
                }

                var res = ValidateFull(tables);
                Assert.IsTrue(Has(res.Errors, c.table, targetId, "effectId", c.expectedFragment),
                    $"full {c.name}: " + Dump(res.Errors));
            }

            // 2) Staging 경로(CatalogStagingValidator): 기존 staging(monsters-hol 제외)에서 FloorEffectDef·RelicDef·NodeBuffDef 우회 차단
            var baseStaging = AllSheets();
            baseStaging.Remove(MonstersFile);
            CatalogStagingValidationResult RunBase(Action<Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>> edit)
            {
                var clone = baseStaging.ToDictionary(
                    f => f.Key,
                    f => f.Value.ToDictionary(
                        s => s.Key,
                        s => s.Value.Select(r => new Dictionary<string, object>(r, StringComparer.Ordinal)).ToList(),
                        StringComparer.Ordinal),
                    StringComparer.Ordinal);
                edit(clone);
                return CatalogStagingValidator.Validate(clone.Select(kv => ToDocument(kv.Key, kv.Value)).ToArray(), Imp039bEleCardDataContractTests.OfficialRegistry());
            }

            var rFloor = RunBase(all => Row(all["statuses-buffs.xlsx"], FloorT, "FD.CRUSADE_PRESSURE")["effectId"] = "EFF.MON.ELE.FS03");
            Assert.IsTrue(Has(rFloor.Errors, FloorT, "FD.CRUSADE_PRESSURE", "effectId", "몬스터"), "staging FloorEffectDef -> ExtraAttack: " + Dump(rFloor.Errors));

            var rNode = RunBase(all => Row(all["statuses-buffs.xlsx"], NodeBuffT, "NB.ALLY_ATK")["effectId"] = "EFF.MON.BEA.NM09");
            Assert.IsTrue(Has(rNode.Errors, NodeBuffT, "NB.ALLY_ATK", "effectId", "몬스터"), "staging NodeBuffDef -> entityCombatLimit: " + Dump(rNode.Errors));

            var rRelic = RunBase(all => Row(all["relics.xlsx"], RelicT, "RD17-N01")["effectId"] = "EFF.MON.BEA.NM09");
            Assert.IsTrue(Has(rRelic.Errors, RelicT, "RD17-N01", "effectId", "몬스터"), "staging RelicDef -> entityCombatLimit: " + Dump(rRelic.Errors));

            var rRelicMonDomain = RunBase(all => Row(all["relics.xlsx"], RelicT, "RD17-N01")["effectId"] = "EFF.MON.BEA.NM06");
            Assert.IsTrue(Has(rRelicMonDomain.Errors, RelicT, "RD17-N01", "effectId", "몬스터"), "staging RelicDef -> EFF.MON.*: " + Dump(rRelicMonDomain.Errors));
        }

        // ---------- 1. 공식 HOL 몬스터 19종 · 효과 16종 전수 검증 (T01·T14·T02·T04·T07) ----------

        [Test]
        public void Workbook_MatchesOfficial19Monsters_Package02_Taunt3_TraitsOrder_And1To1Cards()
        {
            var appendix = AppendixHolMonsters();
            Assert.AreEqual(19, appendix.Count);

            var raw = Raw(MonstersFile);
            CollectionAssert.AreEquivalent(new[] { MonT, EffT }, raw.Keys);
            Assert.AreEqual(19, raw[MonT].Count);
            Assert.AreEqual(16, raw[EffT].Count);

            var holCards = Raw("cards-hol.xlsx")[CardT].Concat(Raw("classes.xlsx")[CardT])
                .Where(r => ((string)r["id"]).StartsWith("RD15_C_HOL_", StringComparison.Ordinal) && (string)r["kind"] == "Monster")
                .ToDictionary(r => (string)r["id"], StringComparer.Ordinal);
            Assert.AreEqual(19, holCards.Count);

            var monsters = raw[MonT].ToDictionary(r => (string)r["id"], StringComparer.Ordinal);
            CollectionAssert.AreEquivalent(appendix.Keys, monsters.Keys);

            int tauntCount = 0, traitlessCount = 0, singleCount = 0, multiCount = 0;
            foreach (var spec in OfficialMonsters)
            {
                string mid = "RD15_M_HOL_" + spec.code;
                string cid = "RD15_C_HOL_" + spec.code;
                var row = monsters[mid];
                var app = appendix[mid];
                var card = holCards[cid];

                Assert.AreEqual(spec.name, app.name, mid);
                Assert.AreEqual(spec.hp, app.hp, mid);
                Assert.AreEqual(spec.atk, app.atk, mid);
                Assert.AreEqual(spec.def, app.def, mid);
                Assert.AreEqual(cid, app.cardId, mid);
                Assert.AreEqual(mid, card["monsterId"], cid);
                Assert.AreEqual(spec.cardCost, Convert.ToInt32(card["cost"], CultureInfo.InvariantCulture), cid);

                Assert.AreEqual(spec.name, row["displayName"], mid);
                Assert.AreEqual("Normal", row["kind"], mid);
                Assert.AreEqual("CLASS.HOL", row["classId"], mid);
                Assert.AreEqual(spec.hp, Convert.ToInt32(row["hp"], CultureInfo.InvariantCulture), mid);
                Assert.AreEqual(spec.atk, Convert.ToInt32(row["atk"], CultureInfo.InvariantCulture), mid);
                Assert.AreEqual(spec.def, Convert.ToInt32(row["def"], CultureInfo.InvariantCulture), mid);
                Assert.IsFalse(row.ContainsKey("cost"), mid);
                Assert.IsFalse(row.ContainsKey("element"), mid);

                if (spec.taunt)
                {
                    tauntCount++;
                    Assert.AreEqual("Defensive", row["taunt"], mid);
                }
                else
                {
                    Assert.IsFalse(row.ContainsKey("taunt"), mid);
                }

                if (spec.traits.Length == 0)
                {
                    traitlessCount++;
                    Assert.IsFalse(row.ContainsKey("effectId"), mid);
                    Assert.IsFalse(row.ContainsKey("effectIds"), mid);
                }
                else if (spec.traits.Length == 1)
                {
                    singleCount++;
                    Assert.AreEqual(spec.traits[0], row["effectId"], mid);
                    Assert.IsFalse(row.ContainsKey("effectIds"), mid);
                }
                else
                {
                    multiCount++;
                    Assert.IsFalse(row.ContainsKey("effectId"), mid);
                    CollectionAssert.AreEqual(spec.traits, ((IReadOnlyList<object>)row["effectIds"]).Cast<string>().ToArray(), mid);
                }
            }

            Assert.AreEqual(3, tauntCount);
            Assert.AreEqual(6, traitlessCount);
            Assert.AreEqual(10, singleCount);
            Assert.AreEqual(3, multiCount);
            Assert.AreEqual(6, Convert.ToInt32(monsters["RD15_M_HOL_NM01"]["hp"], CultureInfo.InvariantCulture));
        }

        [Test]
        public void Effects_16Rows_MatchOfficialHolContracts_F21_CombinedTrigger_RemoveAllStacks_Rk04Eligible6()
        {
            var raw = Raw(MonstersFile);
            var effects = raw[EffT].ToDictionary(r => (string)r["id"], StringComparer.Ordinal);
            var monsters = raw[MonT].ToDictionary(r => (string)r["id"], StringComparer.Ordinal);
            Assert.AreEqual(16, effects.Count);

            // 회복 7종 정확 일치
            var actualHeals = effects.Values.Where(r => (string)r["kind"] == "Heal").Select(r => (string)r["id"]).OrderBy(x => x, StringComparer.Ordinal).ToArray();
            CollectionAssert.AreEqual(ExpectedHealEffects, actualHeals);

            // 직접 Revive 실행 특성 0종
            Assert.IsFalse(effects.Values.Any(r => (string)r["kind"] == "Revive"));
            Assert.IsFalse(effects.Values.Any(r => CompositeEffectSchema.StepAbilities(new DataRow(r)).Contains(ClassAbility.Revive)));

            // NM08: RemoveStatus STATUS_POISON + RemoveAllStacks, amount 생략
            var nm08 = effects["EFF.MON.HOL.NM08"];
            Assert.AreEqual("RemoveStatus", nm08["kind"]);
            Assert.AreEqual("STATUS_POISON", nm08["statusId"]);
            Assert.AreEqual("OnSummon", nm08["triggerEvent"]);
            Assert.AreEqual("OptionalSelectedOtherPoisonedAlly", nm08["targetScope"]);
            Assert.AreEqual("RemoveAllStacks", nm08["sourceFilter"]);
            Assert.IsFalse(nm08.ContainsKey("amount"));

            // TP01.B: F21 RevivedAllyBundle
            var tp01b = effects["EFF.MON.HOL.TP01.B"];
            Assert.AreEqual("Composite", tp01b["kind"]);
            Assert.AreEqual("OtherAllyRevived", tp01b["triggerEvent"]);
            Assert.AreEqual("RevivedAlly", tp01b["targetScope"]);
            Assert.AreEqual(3, Convert.ToInt32(tp01b["originalCardCombatLimit"], CultureInfo.InvariantCulture));
            Assert.AreEqual("BundleTargetBuffed", tp01b["successRule"]);
            Assert.AreEqual(8, tp01b.Count);
            Assert.AreEqual(ToJson(ParseJson(F21BranchesJson)), ToJson(tp01b["branches"]));

            // TP03.A: 결합 트리거 OnSummonOrSelfRevived
            var tp03a = effects["EFF.MON.HOL.TP03.A"];
            Assert.AreEqual("Shield", tp03a["kind"]);
            Assert.AreEqual(3, Convert.ToInt32(tp03a["amount"], CultureInfo.InvariantCulture)); // IMP-109 (UD-01 A, D-112): Shield 5 -> 3
            Assert.AreEqual("OnSummonOrSelfRevived", tp03a["triggerEvent"]);
            Assert.AreEqual("Self", tp03a["targetScope"]);
            Assert.AreEqual("ShieldAbsorbAndExpire", tp03a["sourceFilter"]);
            Assert.AreEqual(2, Convert.ToInt32(tp03a["originalCardCombatLimit"], CultureInfo.InvariantCulture));
            Assert.AreEqual("ActualShieldGainAtLeastOne", tp03a["successRule"]);

            // RK04 HasOwnOnReviveTrait 정적 적격 몬스터 6종 정확 일치 (NM12/NM13 제외)
            var ownReviveTriggers = new HashSet<string>(StringComparer.Ordinal) { "OnSelfRevived", "OnSummonOrSelfRevived" };
            var eligible = new List<string>();
            foreach (var kv in monsters)
            {
                var effIds = MonsterTraitSchema.MonsterEffectFields(new DataRow(kv.Value)).Select(x => x.id);
                if (effIds.Any(eid => effects[eid].TryGetValue("triggerEvent", out object t) && t is string ts && ownReviveTriggers.Contains(ts)))
                    eligible.Add(kv.Key);
            }
            eligible.Sort(StringComparer.Ordinal);
            CollectionAssert.AreEqual(ExpectedRk04Eligible, eligible);
        }

        // ---------- 2. 단독 및 전체 staging 산술 (T01·T07) ----------

        [Test]
        public void Staging_Alone_Pending21_Resolved16_And_Full_Pending1_Resolved783()
        {
            var alone = CatalogStagingValidator.Validate(new[] { ToDocument(MonstersFile, Raw(MonstersFile)) }, Imp039bEleCardDataContractTests.OfficialRegistry());
            Assert.IsTrue(alone.IsValid, Dump(alone.Errors));
            Assert.AreEqual(21, alone.PendingExternalReferences.Count);
            Assert.AreEqual(16, alone.ResolvedInternalReferenceCount);
            CollectionAssert.AreEquivalent(
                new Dictionary<string, int> { ["classes.xlsx"] = 19, ["statuses-buffs.xlsx"] = 2 },
                alone.PendingExternalReferences.GroupBy(p => p.OwnerDomain).ToDictionary(g => g.Key, g => g.Count()));

            var all = AllSheets();
            Assert.AreEqual(17, all.Count); // IMP-039E: cards-common.xlsx, IMP-040E: monsters-common.xlsx, IMP-041A: enemies.xlsx, IMP-041B: bosses.xlsx, IMP-041C: encounters.xlsx, IMP-043B: run-events.xlsx 추가
            Assert.AreEqual(467 + 50 + 11 + 26 + 12 + 25 + 53 + 20 + 8, all.Values.Sum(wb => wb.Values.Sum(rows => rows.Count))); // IMP-109: +8 -> 672
            var full = ValidateAll();
            Assert.IsTrue(full.IsValid, Dump(full.Errors));
            // IMP-039E: CUR_001 해소, 공통 몬스터 7건 보류 (783 + 1 + 44 + 8 = 836)
            // IMP-040E: 공통 몬스터 7건(RD15_M_G01·G09·G10·G11·G12·G25·G26) 해소 + 특성 참조 4건 → 보류 0, 836 + 7 + 4 = 847
            CollectionAssert.IsEmpty(full.PendingExternalReferences);
            // IMP-041A: 847 + 적 내부 11 + 적 외부 해소 8 = 866, IMP-041B: 866 + 보스 내부 9 + 보스 외부 해소 8 = 883
            // IMP-041C: 883 + 인카운터 원소 66(활성 42 + 대기 19 + 보스 본체 5) = 949
            Assert.AreEqual(783 + 1 + 44 + 8 + 7 + 4 + 11 + 8 + 9 + 8 + 66 + 49 + 6 + 30 + 11, full.ResolvedInternalReferenceCount); // IMP-043B: run-events 참조 49 → 998, FIX-QA-05 (#379): statuses-buffs.xlsx NodeBuff poolId 3 + effectId 3 → 1004
        }

        // ---------- 3. 거부 사례 (FIX-01~07, Python REJECTIONS와 동일) ----------

        private sealed class Case
        {
            public string Name, Table, Id, Field, Fragment;
            public Action<Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>> Edit;
        }

        private static Case C(string name, Action<Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>> edit,
            string table, string id, string field, string fragment) =>
            new Case { Name = name, Edit = edit, Table = table, Id = id, Field = field, Fragment = fragment };

        private static Action<Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>> Mon(string id, string key, object value) =>
            all => { var r = Row(all[MonstersFile], MonT, id); if (value == null) r.Remove(key); else r[key] = value; };

        private static Action<Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>> Eff(string id, string key, object value) =>
            all => { var r = Row(all[MonstersFile], EffT, id); if (value == null) r.Remove(key); else r[key] = value; };

        private static IEnumerable<Case> Rejections()
        {
            // FIX-01: 공식 몬스터 19종 고정
            yield return C("NM01 HP 5 regression", Mon("RD15_M_HOL_NM01", "hp", 5.0), MonT, "RD15_M_HOL_NM01", "hp", "공식 HOL 몬스터");
            yield return C("NM05 taunt missing", Mon("RD15_M_HOL_NM05", "taunt", null), MonT, "RD15_M_HOL_NM05", "taunt", "Defensive");
            yield return C("NM01 taunt extra", Mon("RD15_M_HOL_NM01", "taunt", "Defensive"), MonT, "RD15_M_HOL_NM01", "taunt", "도발이 없습니다");
            yield return C("TP01 effectIds reversed", Mon("RD15_M_HOL_TP01", "effectIds", new List<object> { "EFF.MON.HOL.TP01.B", "EFF.MON.HOL.TP01.A" }),
                MonT, "RD15_M_HOL_TP01", "effectIds", "공식 특성 목록");
            yield return C("SM01 extra cost field", Mon("RD15_M_HOL_SM01", "cost", 1.0), MonT, "RD15_M_HOL_SM01", "cost", "승인되지 않은 필드");
            yield return C("NM01 HandlerId Revive", Mon("RD15_M_HOL_NM01", "effectId", "Revive"), MonT, "RD15_M_HOL_NM01", "effectId", "특성 없는 공식 HOL 몬스터");
            yield return C("unregistered RD15_M_HOL_NM16", all => all[MonstersFile][MonT].Add(new Dictionary<string, object>(StringComparer.Ordinal)
                { ["id"] = "RD15_M_HOL_NM16", ["displayName"] = "임의", ["kind"] = "Normal", ["classId"] = "CLASS.HOL", ["hp"] = 5.0, ["atk"] = 2.0, ["def"] = 0.0 }),
                MonT, "RD15_M_HOL_NM16", "id", "공식 HOL 몬스터 19종");
            yield return C("unregistered EFF.MON.HOL.NM99", all => all[MonstersFile][EffT].Add(new Dictionary<string, object>(StringComparer.Ordinal)
                { ["id"] = "EFF.MON.HOL.NM99", ["displayName"] = "임의", ["kind"] = "Shield", ["applicationMode"] = "Grant", ["amount"] = 1.0, ["triggerEvent"] = "OnSummon", ["targetScope"] = "Self" }),
                EffT, "EFF.MON.HOL.NM99", "id", "공식 HOL 몬스터 특성 16종");

            // FIX-02·03: F21 폐쇄 계약 및 루트·분기·단계 거부
            yield return C("F21 bad originalCardCombatLimit", Eff("EFF.MON.HOL.TP01.B", "originalCardCombatLimit", 2.0), EffT, "EFF.MON.HOL.TP01.B", "originalCardCombatLimit", "3");
            yield return C("F21 extra entityCombatLimit", Eff("EFF.MON.HOL.TP01.B", "entityCombatLimit", 3.0), EffT, "EFF.MON.HOL.TP01.B", "entityCombatLimit", "허용되지 않는 필드");
            yield return C("F21 extra limitScope", Eff("EFF.MON.HOL.TP01.B", "limitScope", "Round"), EffT, "EFF.MON.HOL.TP01.B", "limitScope", "허용되지 않는 필드");
            yield return C("F21 reversed steps", Eff("EFF.MON.HOL.TP01.B", "branches", ParseJson(
                "[{\"target\":\"RevivedAllyBundle\",\"when\":{},\"limit\":\"OncePerEntity\",\"steps\":[{\"op\":\"Shield\",\"to\":\"RevivedAlly\",\"amount\":3},{\"op\":\"AllyAtkAdd\",\"to\":\"RevivedAlly\",\"amount\":2,\"duration\":\"EntityOrBattleEnd\"}]}]")),
                EffT, "EFF.MON.HOL.TP01.B", "branches[0].steps", "AllyAtkAdd → Shield");
            yield return C("F21 missing OncePerEntity", Eff("EFF.MON.HOL.TP01.B", "branches", ParseJson(
                "[{\"target\":\"RevivedAllyBundle\",\"when\":{},\"steps\":[{\"op\":\"AllyAtkAdd\",\"to\":\"RevivedAlly\",\"amount\":2,\"duration\":\"EntityOrBattleEnd\"},{\"op\":\"Shield\",\"to\":\"RevivedAlly\",\"amount\":3}]}]")),
                EffT, "EFF.MON.HOL.TP01.B", "branches[0].limit", "한도");
            yield return C("F21 wrong step amount", Eff("EFF.MON.HOL.TP01.B", "branches", ParseJson(F21BranchesJson.Replace("\"amount\":3", "\"amount\":4"))),
                EffT, "EFF.MON.HOL.TP01.B", "branches[0].steps[1].amount", "3");
            yield return C("F21 replaced by single Shield", all =>
            {
                var e = all[MonstersFile][EffT];
                int i = e.FindIndex(r => (string)r["id"] == "EFF.MON.HOL.TP01.B");
                e[i] = new Dictionary<string, object>(StringComparer.Ordinal)
                {
                    ["id"] = "EFF.MON.HOL.TP01.B", ["displayName"] = "발키리", ["kind"] = "Shield", ["applicationMode"] = "Grant",
                    ["amount"] = 3.0, ["triggerEvent"] = "OtherAllyRevived", ["targetScope"] = "RevivedAlly",
                    ["originalCardCombatLimit"] = 3.0, ["successRule"] = "ActualShieldGainAtLeastOne",
                };
            }, EffT, "EFF.MON.HOL.TP01.B", "kind", "F21");
            yield return C("F21 used on another effect ID", all =>
            {
                var e = all["monsters-bea.xlsx"][EffT];
                int i = e.FindIndex(r => (string)r["id"] == "EFF.MON.BEA.NM06");
                e[i] = new Dictionary<string, object>(StringComparer.Ordinal)
                {
                    ["id"] = "EFF.MON.BEA.NM06", ["displayName"] = "우회", ["kind"] = "Composite",
                    ["triggerEvent"] = "OtherAllyRevived", ["targetScope"] = "RevivedAlly",
                    ["originalCardCombatLimit"] = 3.0, ["successRule"] = "BundleTargetBuffed",
                    ["branches"] = ParseJson(F21BranchesJson),
                };
            }, EffT, "EFF.MON.BEA.NM06", "branches", "EFF.MON.HOL.TP01.B");

            // FIX-04: TP03.A 결합 트리거 고정
            yield return C("TP03.A wrong triggerEvent", Eff("EFF.MON.HOL.TP03.A", "triggerEvent", "OnSummon"), EffT, "EFF.MON.HOL.TP03.A", "triggerEvent", "OnSummonOrSelfRevived");
            yield return C("TP03.A wrong limit", Eff("EFF.MON.HOL.TP03.A", "originalCardCombatLimit", 3.0), EffT, "EFF.MON.HOL.TP03.A", "originalCardCombatLimit", "2");

            // FIX-06: 회복 7종·NM08 RemoveAllStacks 고정
            yield return C("NM06 targetScope swapped to skill SelectedHealableAlly", Eff("EFF.MON.HOL.NM06", "targetScope", "SelectedHealableAlly"),
                EffT, "EFF.MON.HOL.NM06", "targetScope", "OptionalSelectedOtherHealableAlly");
            yield return C("NM08 amount added", Eff("EFF.MON.HOL.NM08", "amount", 1.0), EffT, "EFF.MON.HOL.NM08", "amount", "승인되지 않은 필드");
            yield return C("NM08 sourceFilter changed", Eff("EFF.MON.HOL.NM08", "sourceFilter", "AllyPoisonStackGtZero"), EffT, "EFF.MON.HOL.NM08", "sourceFilter", "RemoveAllStacks");

            // D-3: 비-HOL 부활 트리거 거부 · 비적격 클래스 Heal 거부 · F19/F20 스킬 전용 보존
            yield return C("non-HOL revive trigger in BEA monster", all => Row(all["monsters-bea.xlsx"], EffT, "EFF.MON.BEA.NM06")["triggerEvent"] = "OnSelfRevived",
                EffT, "EFF.MON.BEA.NM06", "triggerEvent", "CLASS.HOL");
            yield return C("non-HOL CombatHeal in NEC monster", all =>
            {
                var r = Row(all["monsters-nec.xlsx"], EffT, "EFF.MON.NEC.NM09");
                r["kind"] = "Heal";
            }, MonT, "RD15_M_NEC_NM09", "effectId", "전투 중 전용 회복");
            yield return C("HOL monster refs F20 skill effect", Mon("RD15_M_HOL_NM10", "effectId", "EFF.HOL.RK01"),
                MonT, "RD15_M_HOL_NM10", "effectId", "스킬 카드의 effectId 단독");
            yield return C("HOL card refs EFF.MON.HOL.TP01.B", all => Row(all["cards-hol.xlsx"], CardT, "RD15_C_HOL_SK01")["effectId"] = "EFF.MON.HOL.TP01.B",
                CardT, "RD15_C_HOL_SK01", "effectId", "몬스터");
            yield return C("Relic refs EFF.MON.HOL.NM06", all => Row(all["relics.xlsx"], RelicT, "RD17-N01")["effectId"] = "EFF.MON.HOL.NM06",
                RelicT, "RD17-N01", "effectId", "몬스터");
            yield return C("FloorEffect refs EFF.MON.HOL.TP01.B", all => Row(all["statuses-buffs.xlsx"], FloorT, "FD.CRUSADE_PRESSURE")["effectId"] = "EFF.MON.HOL.TP01.B",
                FloorT, "FD.CRUSADE_PRESSURE", "effectId", "몬스터");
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

        // ---------- 4. 전체 카탈로그(DataSchemaValidator) 판정 일치 (FIX-07) ----------

        private static Dictionary<string, List<DataRow>> BuildFullWithHolMonsters()
        {
            var tables = DataSchemaValidationTests.BuildValidFullCatalogRows();
            tables[SchemaTableNames.StatusDef].AddRange(new[]
            {
                MakeRow(("id", "STATUS_POISON"), ("displayName", "독"), ("kind", "Poison"), ("maxStacks", 20.0)),
                MakeRow(("id", "STATUS_WEAK"), ("displayName", "약화"), ("kind", "Weak")),
            });
            var raw = Raw(MonstersFile);
            tables[EffT].AddRange(raw[EffT].Select(r => new DataRow(new Dictionary<string, object>(r, StringComparer.Ordinal))));
            // 기존 유효 아군 몬스터(인덱스 10~28, Fusion/Evolution 미참조) 19행을 공식 HOL 몬스터 19종으로 치환 (총 AllyMonsterDef 100 유지)
            var remap = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < raw[MonT].Count; i++)
            {
                string oldId = tables[MonT][10 + i].Str("id");
                string newId = (string)raw[MonT][i]["id"];
                remap[oldId] = newId;
                tables[MonT][10 + i] = new DataRow(new Dictionary<string, object>(raw[MonT][i], StringComparer.Ordinal));
            }
            for (int i = 0; i < tables[CardT].Count; i++)
            {
                var c = tables[CardT][i];
                if (c.TryGetRaw("monsterId", out object rawM) && rawM is string m && remap.TryGetValue(m, out string nextM))
                {
                    var d = new Dictionary<string, object>(StringComparer.Ordinal);
                    foreach (string col in c.Columns)
                        if (c.TryGetRaw(col, out object val)) d[col] = col == "monsterId" ? nextM : val;
                    tables[CardT][i] = new DataRow(d);
                }
            }
            return tables;
        }

        [Test]
        public void FullCatalog_AcceptsHolMonsters_AndRejectsSameCasesAsStaging()
        {
            var ok = ValidateFull(BuildFullWithHolMonsters());
            Assert.IsTrue(ok.IsValid, Dump(ok.Errors));

            // F21 루트 필드 위반
            var tF21 = BuildFullWithHolMonsters();
            int bIdx = tF21[EffT].FindIndex(r => r.Str("id") == "EFF.MON.HOL.TP01.B");
            tF21[EffT][bIdx] = MakeRow(("id", "EFF.MON.HOL.TP01.B"), ("displayName", "발키리"), ("kind", "Composite"),
                ("triggerEvent", "OtherAllyRevived"), ("targetScope", "RevivedAlly"), ("originalCardCombatLimit", 2.0), ("successRule", "BundleTargetBuffed"),
                ("branches", ParseJson(F21BranchesJson)));
            Assert.IsTrue(Has(ValidateFull(tF21).Errors, EffT, "EFF.MON.HOL.TP01.B", "originalCardCombatLimit", "3"), "full F21 limit");

            // 비-HOL 몬스터가 OnSelfRevived 사용 거부
            var tRev = BuildFullWithHolMonsters();
            tRev[EffT].Add(MakeRow(("id", "EFF.MON.NEC.REV_BAD"), ("displayName", "우회"), ("kind", "Shield"), ("applicationMode", "Grant"),
                ("amount", 2.0), ("triggerEvent", "OnSelfRevived"), ("targetScope", "Self"), ("sourceFilter", "ShieldAbsorbAndExpire")));
            string necMonId = tRev[MonT][35].Str("id");
            tRev[MonT][35] = MakeRow(("id", necMonId), ("displayName", "테스트"), ("kind", "Normal"), ("classId", "CLASS.NEC"),
                ("hp", 5.0), ("atk", 2.0), ("def", 0.0), ("effectId", "EFF.MON.NEC.REV_BAD"));
            Assert.IsTrue(Has(ValidateFull(tRev).Errors, EffT, "EFF.MON.NEC.REV_BAD", "triggerEvent", "CLASS.HOL"), "full non-HOL revive trigger");

            // EnemyDef가 EFF.MON.HOL.TP01.B (F21) 참조 거부
            var tEne = BuildFullWithHolMonsters();
            string eneId = tEne[EnemyT][0].Str("id");
            tEne[EnemyT][0] = MakeRow(("id", eneId), ("displayName", "적"), ("kind", "Normal"), ("hp", 10.0), ("atk", 3.0), ("def", 0.0),
                ("actionClass", "OtherSpecial"), ("effectId", "EFF.MON.HOL.TP01.B"));
            Assert.IsTrue(Has(ValidateFull(tEne).Errors, EnemyT, eneId, "effectId", "몬스터"), "full EnemyDef -> F21");

            // NM01 HP 5 거부
            var tHp = BuildFullWithHolMonsters();
            int nm01Idx = tHp[MonT].FindIndex(r => r.Str("id") == "RD15_M_HOL_NM01");
            tHp[MonT][nm01Idx] = MakeRow(("id", "RD15_M_HOL_NM01"), ("displayName", "이단 심판관"), ("kind", "Normal"), ("classId", "CLASS.HOL"),
                ("hp", 5.0), ("atk", 4.0), ("def", 0.0));
            Assert.IsTrue(Has(ValidateFull(tHp).Errors, MonT, "RD15_M_HOL_NM01", "hp", "공식 HOL 몬스터"), "full NM01 HP 5");
        }
    }
}
