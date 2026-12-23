using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-036 데이터 스키마 및 공통 검증 계약 테스트 (`RD-18` §2~§12, `RD-03` §3~§4).
    /// 16개 논리 테이블, 타입/범위/열거형, ID/참조 무결성, 공식 수량 불변량, 실제 로딩 경계(`GameDataLoader`)를 검증한다.
    /// </summary>
    [Category("Stage1")]
    public class DataSchemaValidationTests
    {
        private static DataRow Row(params (string key, object value)[] pairs)
        {
            var dict = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (var (k, v) in pairs) dict[k] = v;
            return new DataRow(dict);
        }

        internal static Dictionary<string, List<DataRow>> BuildValidFullCatalogRows()
        {
            var tables = new Dictionary<string, List<DataRow>>(StringComparer.Ordinal);
            foreach (string name in SchemaTableNames.All) tables[name] = new List<DataRow>();

            // 1) ClassDef (기본 4클래스)
            string[] classIds = { "CLASS.NEC", "CLASS.ELE", "CLASS.BEA", "CLASS.HOL" };
            foreach (string cid in classIds)
            {
                tables[SchemaTableNames.ClassDef].Add(Row(
                    ("id", cid), ("displayName", cid), ("kind", "Playable"),
                    ("startDeckSize", 10.0), ("baseCrystal", 3.0), ("handLimit", 10.0)));
            }

            // 2) StatusDef (승인 8종)
            var statuses = new (string id, string kind, double? maxStacks)[]
            {
                ("ST.BURN", "Burn", 20.0),
                ("ST.POISON", "Poison", 20.0),
                ("ST.WEAK", "Weak", null),
                ("ST.VULN", "Vulnerable", null),
                ("ST.SHIELD", "Shield", 99.0),
                ("ST.BIND", "Bind", null),
                ("ST.STUN", "Stun", null),
                ("ST.CANNOT_HEAL", "CannotHeal", null)
            };
            foreach (var s in statuses)
            {
                var pairs = new List<(string, object)> { ("id", s.id), ("displayName", s.kind), ("kind", s.kind) };
                if (s.maxStacks.HasValue) pairs.Add(("maxStacks", s.maxStacks.Value));
                tables[SchemaTableNames.StatusDef].Add(Row(pairs.ToArray()));
            }

            // 3) AllyMonsterDef (100종: Normal 83, Token 3, Fusion 7, Evolution 7)
            for (int i = 1; i <= 83; i++)
            {
                tables[SchemaTableNames.AllyMonsterDef].Add(Row(
                    ("id", $"RD15_M_N{i:D2}"), ("displayName", $"아군 몬스터 {i}"), ("kind", "Normal"),
                    ("classId", classIds[(i - 1) % 4]), ("hp", 6.0), ("atk", 2.0), ("def", 0.0)));
            }
            for (int i = 1; i <= 3; i++)
            {
                tables[SchemaTableNames.AllyMonsterDef].Add(Row(
                    ("id", $"RD15_M_TOK{i:D2}"), ("displayName", $"토큰 {i}"), ("kind", "Token"),
                    ("classId", "CLASS.NEC"), ("hp", 3.0), ("atk", 1.0), ("def", 0.0)));
            }
            for (int i = 1; i <= 7; i++)
            {
                tables[SchemaTableNames.AllyMonsterDef].Add(Row(
                    ("id", $"RD15_M_FUS{i:D2}"), ("displayName", $"융합체 {i}"), ("kind", "Fusion"),
                    ("classId", "CLASS.ELE"), ("hp", 12.0), ("atk", 5.0), ("def", 1.0)));
            }
            for (int i = 1; i <= 7; i++)
            {
                tables[SchemaTableNames.AllyMonsterDef].Add(Row(
                    ("id", $"RD15_M_EVO{i:D2}"), ("displayName", $"진화체 {i}"), ("kind", "Evolution"),
                    ("classId", "CLASS.BEA"), ("hp", 14.0), ("atk", 6.0), ("def", 1.0)));
            }

            // 4) EffectDef
            tables[SchemaTableNames.EffectDef].Add(Row(("id", "EFF.DMG"), ("displayName", "피해"), ("kind", "Damage")));
            tables[SchemaTableNames.EffectDef].Add(Row(("id", "EFF.SHIELD"), ("displayName", "보호막"), ("kind", "Shield")));
            tables[SchemaTableNames.EffectDef].Add(Row(("id", "EFF.CRYSTAL"), ("displayName", "크리스탈"), ("kind", "CrystalGain")));
            tables[SchemaTableNames.EffectDef].Add(Row(("id", "EFF.ALLY_ATK"), ("displayName", "아군 공격력"), ("kind", "AllyAtkAdd")));
            tables[SchemaTableNames.EffectDef].Add(Row(("id", "EFF.TOKEN"), ("displayName", "토큰 생성"), ("kind", "CreateToken"), ("tokenId", "RD15_M_TOK01")));
            tables[SchemaTableNames.EffectDef].Add(Row(("id", "EFF.APPLY_VULN"), ("displayName", "취약 부여"), ("kind", "ApplyStatus"), ("statusId", "ST.VULN")));
            // RD-18 §6.17·§7 (FIX-QA-05 #379): 공식 노드 버프 3종은 전용 공식 효과(EFF.NB.*)와 공식 수치로 연결한다.
            tables[SchemaTableNames.EffectDef].Add(Row(("id", "EFF.NB.ALLY_ATK"), ("displayName", "전열의 기세"), ("kind", "AllyAtkAdd"), ("amount", 1.0)));
            tables[SchemaTableNames.EffectDef].Add(Row(("id", "EFF.NB.FIRST_CRYSTAL"), ("displayName", "여분의 수정"), ("kind", "CrystalGain"), ("amount", 1.0)));
            tables[SchemaTableNames.EffectDef].Add(Row(("id", "EFF.NB.PLAYER_SHIELD"), ("displayName", "얇은 장막"), ("kind", "Shield"), ("amount", 4.0)));

            // 5) FloorEffectDef
            tables[SchemaTableNames.FloorEffectDef].Add(Row(
                ("id", SchemaInvariants.CrusadePressureId), ("displayName", "성전 압박"),
                ("kind", "FloorDebuff"), ("floor", 5.0), ("effectId", "EFF.APPLY_VULN")));

            // 6) EnemyDef (25종: Normal 15, Elite 5, Boss 5)
            for (int i = 1; i <= 15; i++)
            {
                tables[SchemaTableNames.EnemyDef].Add(Row(
                    ("id", $"RD16-N{i:D3}"), ("displayName", $"일반 적 {i}"), ("kind", "Normal"),
                    ("hp", 12.0), ("atk", 4.0), ("def", 0.0)));
            }
            for (int i = 1; i <= 5; i++)
            {
                tables[SchemaTableNames.EnemyDef].Add(Row(
                    ("id", $"RD16-E{i:D2}"), ("displayName", $"정예 적 {i}"), ("kind", "Elite"),
                    ("hp", 28.0), ("atk", 7.0), ("def", 1.0)));
            }
            for (int i = 1; i <= 5; i++)
            {
                tables[SchemaTableNames.EnemyDef].Add(Row(
                    ("id", $"RD16-B{i:D2}"), ("displayName", $"보스 {i}"), ("kind", "Boss"),
                    ("hp", 60.0), ("atk", 10.0), ("def", 1.0)));
            }

            // 7) BossPatternDef (행동 정의: actionClass 필수 — FIX-08B-02)
            for (int i = 1; i <= 5; i++)
            {
                var pairs = new List<(string, object)>
                {
                    ("id", $"BP.F{i}"), ("displayName", $"{i}층 보스 패턴"), ("kind", "Cycle"),
                    ("bossId", $"RD16-B{i:D2}"), ("phaseTransitionCount", 1.0), ("effectId", "EFF.DMG"),
                    ("actionClass", "SingleSpecial")
                };
                if (i == 5) pairs.Add(("curseCardId", SchemaInvariants.BattleGeneratedCurseId));
                tables[SchemaTableNames.BossPatternDef].Add(Row(pairs.ToArray()));
            }

            // 8) EncounterDef (25개: 층별 N1,N2,N3,E1,B1)
            for (int f = 1; f <= 5; f++)
            {
                for (int n = 1; n <= 3; n++)
                {
                    tables[SchemaTableNames.EncounterDef].Add(Row(
                        ("id", $"ENC.F{f}.N{n}"), ("displayName", $"{f}층 일반 {n}"), ("kind", "Normal"),
                        ("floor", (double)f),
                        ("enemyIds", new List<object> { $"RD16-N{(f - 1) * 3 + n:D3}" })));
                }
                tables[SchemaTableNames.EncounterDef].Add(Row(
                    ("id", $"ENC.F{f}.E1"), ("displayName", $"{f}층 정예"), ("kind", "Elite"),
                    ("floor", (double)f), ("enemyIds", new List<object> { $"RD16-E{f:D2}" })));
                tables[SchemaTableNames.EncounterDef].Add(Row(
                    ("id", $"ENC.F{f}.B1"), ("displayName", $"{f}층 보스"), ("kind", "Boss"),
                    ("floor", (double)f), ("enemyIds", new List<object> { $"RD16-B{f:D2}" })));
            }

            // 9) NodeBuffDef (3종) & PoolDef (POOL.NODE_BUFF + 유물/카드/이벤트 풀)
            tables[SchemaTableNames.NodeBuffDef].Add(Row(
                ("id", "NB.ALLY_ATK"), ("displayName", "전열의 기세"), ("kind", "NodeBuff"),
                ("poolId", SchemaInvariants.NodeBuffPoolId), ("effectId", "EFF.NB.ALLY_ATK"), ("value", 1.0)));
            tables[SchemaTableNames.NodeBuffDef].Add(Row(
                ("id", "NB.FIRST_CRYSTAL"), ("displayName", "여분의 수정"), ("kind", "NodeBuff"),
                ("poolId", SchemaInvariants.NodeBuffPoolId), ("effectId", "EFF.NB.FIRST_CRYSTAL"), ("value", 1.0)));
            tables[SchemaTableNames.NodeBuffDef].Add(Row(
                ("id", "NB.PLAYER_SHIELD"), ("displayName", "얇은 장막"), ("kind", "NodeBuff"),
                ("poolId", SchemaInvariants.NodeBuffPoolId), ("effectId", "EFF.NB.PLAYER_SHIELD"), ("value", 4.0)));

            tables[SchemaTableNames.PoolDef].Add(Row(
                ("id", SchemaInvariants.NodeBuffPoolId), ("displayName", "노드 버프 풀"), ("kind", "NodeBuff"),
                ("entries", new List<object> { "NB.ALLY_ATK", "NB.FIRST_CRYSTAL", "NB.PLAYER_SHIELD" })));

            var normalRelicEntries = new List<object>();
            for (int i = 1; i <= 8; i++)
            {
                string rid = $"RD17-N{i:D2}";
                normalRelicEntries.Add(rid);
                tables[SchemaTableNames.RelicDef].Add(Row(
                    ("id", rid), ("displayName", $"일반 유물 {i}"), ("kind", "Normal"),
                    ("poolId", "POOL.RELIC.NORMAL"), ("effectId", "EFF.SHIELD"),
                    ("limitScope", "Combat"), ("limitCount", 1.0), ("successRule", "ActualGainAtLeastOne")));
            }
            var bossRelicEntries = new List<object>();
            for (int i = 1; i <= 4; i++)
            {
                string rid = $"RD17-B{i:D2}";
                bossRelicEntries.Add(rid);
                tables[SchemaTableNames.RelicDef].Add(Row(
                    ("id", rid), ("displayName", $"보스 유물 {i}"), ("kind", "Boss"),
                    ("poolId", "POOL.RELIC.BOSS"), ("effectId", "EFF.CRYSTAL")));
            }
            tables[SchemaTableNames.PoolDef].Add(Row(
                ("id", "POOL.RELIC.NORMAL"), ("displayName", "일반 유물 풀"), ("kind", "Relic"), ("entries", normalRelicEntries)));
            tables[SchemaTableNames.PoolDef].Add(Row(
                ("id", "POOL.RELIC.BOSS"), ("displayName", "보스 유물 풀"), ("kind", "Relic"), ("entries", bossRelicEntries)));

            // 10) CardDef (192장: Monster 90, Skill 97, Curse 5)
            for (int i = 1; i <= 90; i++)
            {
                string monsterRef = $"RD15_M_N{((i - 1) % 83) + 1:D2}";
                tables[SchemaTableNames.CardDef].Add(Row(
                    ("id", $"RD15_C_M{i:D3}"), ("displayName", $"몬스터 카드 {i}"), ("kind", "Monster"),
                    ("classId", classIds[(i - 1) % 4]), ("cost", 1.0), ("monsterId", monsterRef)));
            }
            for (int i = 1; i <= 97; i++)
            {
                tables[SchemaTableNames.CardDef].Add(Row(
                    ("id", $"RD15_C_S{i:D3}"), ("displayName", $"스킬 카드 {i}"), ("kind", "Skill"),
                    ("classId", i <= 75 ? classIds[(i - 1) % 4] : "COM"), ("cost", 1.0), ("effectId", "EFF.DMG")));
            }
            for (int i = 1; i <= 5; i++)
            {
                tables[SchemaTableNames.CardDef].Add(Row(
                    ("id", $"CUR_{i:D3}"), ("displayName", $"저주 {i}"), ("kind", "Curse"),
                    ("classId", "CUR"), ("cost", 1.0)));
            }

            // 11) FusionRecipeDef (7행)
            for (int i = 1; i <= 7; i++)
            {
                tables[SchemaTableNames.FusionRecipeDef].Add(Row(
                    ("id", $"FUS_{i:D2}"), ("displayName", $"융합 레시피 {i}"), ("kind", "Recipe"),
                    ("materialAId", "RD15_M_N01"), ("materialBId", "RD15_M_N02"),
                    ("resultMonsterId", $"RD15_M_FUS{i:D2}")));
            }

            // 12) EvolutionPathDef
            tables[SchemaTableNames.EvolutionPathDef].Add(Row(
                ("id", "EVO_01"), ("displayName", "진화 경로 1"), ("kind", "Evolution"),
                ("fromMonsterId", "RD15_M_N01"), ("toMonsterId", "RD15_M_EVO01"), ("weight", 90.0)));

            // 13) EventDef (피의 제단 HP 8 포함)
            tables[SchemaTableNames.EventDef].Add(Row(
                ("id", "EVT_BLOOD_ALTAR"), ("displayName", "피의 제단"), ("kind", "BloodAltar"),
                ("nodeBuffPoolId", SchemaInvariants.NodeBuffPoolId), ("option1HpCost", 8.0)));

            // 14) MapSlotTemplate (45개: 5층 x 9칸)
            for (int f = 1; f <= 5; f++)
            {
                for (int p = 1; p <= 9; p++)
                {
                    string kind;
                    string encId = null;
                    if (p == 1) { kind = "Battle"; encId = $"ENC.F{f}.N1"; }
                    else if (p == 2) { kind = "Battle"; encId = $"ENC.F{f}.N2"; }
                    else if (p == 7) { kind = "Battle"; encId = $"ENC.F{f}.N3"; }
                    else if (p == 5) { kind = "Elite"; encId = $"ENC.F{f}.E1"; }
                    else if (p == 9) { kind = "Boss"; encId = $"ENC.F{f}.B1"; }
                    else if (p == 6) { kind = "Shop"; }
                    else if (p == 8) { kind = "Rest"; }
                    else { kind = "Event"; }

                    var pairs = new List<(string, object)>
                    {
                        ("id", $"NODE.F{f}.P{p}"), ("displayName", $"{f}층 {p}칸"),
                        ("kind", kind), ("floor", (double)f), ("position", (double)p)
                    };
                    if (encId != null) pairs.Add(("encounterId", encId));
                    tables[SchemaTableNames.MapSlotTemplate].Add(Row(pairs.ToArray()));
                }
            }

            return tables;
        }

        /// <summary>합성 카탈로그의 시트. 공식 수량 검사(EffectDef 205행, DR-04)에 모자란 효과 행만 참조 없는 합성 행으로 채운다. 원본 표는 바꾸지 않는다.</summary>
        internal static DataSheet[] Sheets(Dictionary<string, List<DataRow>> tables) =>
            tables.Select(kv => new DataSheet(kv.Key, "test", kv.Key == SchemaTableNames.EffectDef ? WithFillerEffects(kv.Value) : kv.Value)).ToArray();

        internal static List<DataRow> WithFillerEffects(List<DataRow> effects) =>
            effects.Count == 0 ? effects : effects.Concat(Enumerable.Range(1, System.Math.Max(0, SchemaInvariants.TotalEffectCount - effects.Count))
                .Select(i => Row(("id", $"EFF.FILL.{i:D3}"), ("displayName", $"합성 효과 {i}"), ("kind", "Damage")))).ToList();

        private static GameData ToGameData(Dictionary<string, List<DataRow>> tables)
        {
            var sheets = DataSchemaValidationTests.Sheets(tables);
            return new GameData(sheets);
        }

        [Test]
        public void ValidFullCatalog_PassesStrictSchemaValidation_AndIndexesStaticIds()
        {
            var data = ToGameData(BuildValidFullCatalogRows());
            var result = GameDataLoader.ValidateSchema(data, SchemaValidationOptions.LegacyFullCatalog);

            Assert.IsTrue(result.IsValid, string.Join("\n", result.Errors));
            Assert.AreEqual(0, result.Errors.Count);
            Assert.IsNotNull(result.Catalog);
            Assert.AreEqual(192, result.Catalog.TableCounts[SchemaTableNames.CardDef]);
            Assert.AreEqual(100, result.Catalog.TableCounts[SchemaTableNames.AllyMonsterDef]);
            Assert.AreEqual(25, result.Catalog.TableCounts[SchemaTableNames.EnemyDef]);
            Assert.AreEqual(45, result.Catalog.TableCounts[SchemaTableNames.MapSlotTemplate]);
            Assert.IsTrue(result.Catalog.ContainsStaticId(new StaticContentId(StaticContentKind.Card, "RD15_C_M001")));
            Assert.IsTrue(result.Catalog.ContainsStaticId(new StaticContentId(StaticContentKind.NodeBuff, "NB.ALLY_ATK")));
            Assert.IsTrue(result.Catalog.ContainsStaticId(new StaticContentId(StaticContentKind.Token, "RD15_M_TOK01")));

            Assert.IsTrue(GameDataLoader.TryValidateSchema(data, out var catalog, out var errors, SchemaValidationOptions.LegacyFullCatalog));
            Assert.IsNotNull(catalog);
            Assert.AreEqual(0, errors.Count);
        }

        [Test]
        public void MissingRequiredTable_FailsAndReturnsNullCatalog()
        {
            var tables = BuildValidFullCatalogRows();
            tables.Remove(SchemaTableNames.NodeBuffDef);
            var result = GameDataLoader.ValidateSchema(ToGameData(tables), SchemaValidationOptions.StructuralOnly);

            Assert.IsFalse(result.IsValid);
            Assert.IsNull(result.Catalog, "검증 실패 시 정상 카탈로그를 반환하면 안 된다");
            Assert.IsTrue(result.Errors.Any(e =>
                e.Table == SchemaTableNames.NodeBuffDef && e.ErrorKind == SchemaErrorKind.MissingTable));
        }

        [Test]
        public void MissingFieldsAndImplicitTypeConversion_AreRejectedWithoutAutoCorrection()
        {
            var tables = BuildValidFullCatalogRows();
            // 1) 필수 필드 누락 (cost 생략 → 0으로 자동 보정 금지)
            tables[SchemaTableNames.CardDef][0] = Row(
                ("id", "RD15_C_M001"), ("displayName", "몬스터 카드 1"), ("kind", "Monster"),
                ("classId", "CLASS.NEC"), ("monsterId", "RD15_M_N01"));
            // 2) 문자열 숫자의 묵시적 정수 변환 금지
            tables[SchemaTableNames.CardDef][1] = Row(
                ("id", "RD15_C_M002"), ("displayName", "몬스터 카드 2"), ("kind", "Monster"),
                ("classId", "CLASS.ELE"), ("cost", "1"), ("monsterId", "RD15_M_N02"));
            // 3) 소수(float)의 정수 반올림 변환 금지
            tables[SchemaTableNames.EnemyDef][0] = Row(
                ("id", "RD16-N001"), ("displayName", "일반 적 1"), ("kind", "Normal"),
                ("hp", 12.5), ("atk", 4.0), ("def", 0.0));
            // 4) 숫자 → 문자열 묵시적 변환 금지
            tables[SchemaTableNames.ClassDef][0] = Row(
                ("id", "CLASS.NEC"), ("displayName", 123.0), ("kind", "Playable"));

            var result = GameDataLoader.ValidateSchema(ToGameData(tables), SchemaValidationOptions.StructuralOnly);

            Assert.IsFalse(result.IsValid);
            Assert.IsNull(result.Catalog);
            Assert.IsTrue(result.Errors.Any(e => e.Table == SchemaTableNames.CardDef && e.RecordId == "RD15_C_M001" && e.Field == "cost" && e.ErrorKind == SchemaErrorKind.MissingRequiredField));
            Assert.IsTrue(result.Errors.Any(e => e.Table == SchemaTableNames.CardDef && e.RecordId == "RD15_C_M002" && e.Field == "cost" && e.ErrorKind == SchemaErrorKind.InvalidType && e.ActualOrTargetValue == "1"));
            Assert.IsTrue(result.Errors.Any(e => e.Table == SchemaTableNames.EnemyDef && e.RecordId == "RD16-N001" && e.Field == "hp" && e.ErrorKind == SchemaErrorKind.InvalidType));
            Assert.IsTrue(result.Errors.Any(e => e.Table == SchemaTableNames.ClassDef && e.RecordId == "CLASS.NEC" && e.Field == "displayName" && e.ErrorKind == SchemaErrorKind.InvalidType));
        }

        [Test]
        public void RangesEnumsForbiddenFieldsAndDomainInvariants_AreEnforced()
        {
            var tables = BuildValidFullCatalogRows();
            // 범위 초과: cost < 0, NodeBuff value == 0, limitCount == 0, limitScope=None with limitCount=-1, enemyIds 5마리
            tables[SchemaTableNames.CardDef][0] = Row(
                ("id", "RD15_C_M001"), ("displayName", "카드1"), ("kind", "Monster"),
                ("classId", "CLASS.NEC"), ("cost", -1.0), ("monsterId", "RD15_M_N01"));
            tables[SchemaTableNames.NodeBuffDef][0] = Row(
                ("id", "NB.ALLY_ATK"), ("displayName", "전열의 기세"), ("kind", "NodeBuff"),
                ("poolId", SchemaInvariants.NodeBuffPoolId), ("effectId", "EFF.ALLY_ATK"),
                ("value", 0.0), ("classId", "CLASS.NEC"), ("durationProbs", new List<object> { 70.0, 25.0, 5.0 }));
            tables[SchemaTableNames.RelicDef][0] = Row(
                ("id", "RD17-N01"), ("displayName", "유물1"), ("kind", "Normal"),
                ("poolId", "POOL.RELIC.NORMAL"), ("effectId", "Sacrifice"),
                ("limitScope", "Combat"), ("limitCount", 0.0));
            tables[SchemaTableNames.RelicDef][1] = Row(
                ("id", "RD17-N02"), ("displayName", "유물2"), ("kind", "Normal"),
                ("poolId", "POOL.RELIC.NORMAL"), ("effectId", "EFF.SHIELD"),
                ("limitScope", "None"), ("limitCount", -1.0));
            tables[SchemaTableNames.EncounterDef][0] = Row(
                ("id", "ENC.F1.N1"), ("displayName", "1층 일반1"), ("kind", "Normal"), ("floor", 1.0),
                ("enemyIds", new List<object> { "RD16-N001", "RD16-N002", "RD16-N003", "RD16-N004", "RD16-N005" }));
            // 금지 상태(STATUS_TAUNT) 및 잘못된 열거형
            tables[SchemaTableNames.StatusDef].Add(Row(("id", "STATUS_TAUNT"), ("displayName", "도발"), ("kind", "Taunt")));
            // 피의 제단 비용 != 8
            tables[SchemaTableNames.EventDef][0] = Row(
                ("id", "EVT_BLOOD_ALTAR"), ("displayName", "피의 제단"), ("kind", "BloodAltar"),
                ("nodeBuffPoolId", SchemaInvariants.NodeBuffPoolId), ("option1HpCost", 20.0));
            // 전투 생성 저주 CUR_001 외 금지
            tables[SchemaTableNames.BossPatternDef][4] = Row(
                ("id", "BP.F5"), ("displayName", "5층 보스"), ("kind", "Cycle"),
                ("bossId", "RD16-B05"), ("phaseTransitionCount", 1.0), ("effectId", "EFF.DMG"),
                ("actionClass", "SingleSpecial"), ("curseCardId", "CUR_002"));
            // 스킬 카드에 monsterId 금지
            tables[SchemaTableNames.CardDef][90] = Row(
                ("id", "RD15_C_S001"), ("displayName", "스킬1"), ("kind", "Skill"),
                ("classId", "CLASS.NEC"), ("cost", 1.0), ("monsterId", "RD15_M_N01"), ("effectId", "EFF.DMG"));

            var result = GameDataLoader.ValidateSchema(ToGameData(tables), SchemaValidationOptions.StructuralOnly);

            Assert.IsFalse(result.IsValid);
            Assert.IsNull(result.Catalog);
            Assert.IsTrue(result.Errors.Any(e => e.RecordId == "RD15_C_M001" && e.Field == "cost" && e.ErrorKind == SchemaErrorKind.OutOfRange));
            Assert.IsTrue(result.Errors.Any(e => e.RecordId == "NB.ALLY_ATK" && e.Field == "value" && e.ErrorKind == SchemaErrorKind.OutOfRange));
            Assert.IsTrue(result.Errors.Any(e => e.RecordId == "NB.ALLY_ATK" && e.Field == "classId" && e.ErrorKind == SchemaErrorKind.ForbiddenField));
            Assert.IsTrue(result.Errors.Any(e => e.RecordId == "NB.ALLY_ATK" && e.Field == "durationProbs" && e.ErrorKind == SchemaErrorKind.ForbiddenField));
            Assert.IsTrue(result.Errors.Any(e => e.RecordId == "RD17-N01" && e.Field == "effectId" && e.ErrorKind == SchemaErrorKind.UnsupportedContent));
            Assert.IsTrue(result.Errors.Any(e => e.RecordId == "RD17-N01" && e.Field == "limitCount" && e.ErrorKind == SchemaErrorKind.OutOfRange));
            Assert.IsTrue(result.Errors.Any(e => e.RecordId == "RD17-N02" && e.Field == "limitCount" && e.ErrorKind == SchemaErrorKind.ForbiddenField));
            Assert.IsTrue(result.Errors.Any(e => e.RecordId == "ENC.F1.N1" && e.Field == "enemyIds" && e.ErrorKind == SchemaErrorKind.OutOfRange));
            Assert.IsTrue(result.Errors.Any(e => e.RecordId == "STATUS_TAUNT" && e.ErrorKind == SchemaErrorKind.UnsupportedContent));
            Assert.IsTrue(result.Errors.Any(e => e.RecordId == "EVT_BLOOD_ALTAR" && e.Field == "option1HpCost" && e.ErrorKind == SchemaErrorKind.RuleInvariantViolation));
            Assert.IsTrue(result.Errors.Any(e => e.RecordId == "BP.F5" && e.Field == "curseCardId" && e.ErrorKind == SchemaErrorKind.RuleInvariantViolation));
            Assert.IsTrue(result.Errors.Any(e => e.RecordId == "RD15_C_S001" && e.Field == "monsterId" && e.ErrorKind == SchemaErrorKind.ForbiddenField));
        }

        [Test]
        public void EmptyIdDuplicateIdMissingRefAndRefKindMismatch_AreCollectedWithFullLocation()
        {
            var tables = BuildValidFullCatalogRows();
            // 1) 빈 ID
            tables[SchemaTableNames.EffectDef].Add(Row(("id", ""), ("displayName", "빈효과"), ("kind", "Damage")));
            // 2) 테이블 내 중복 ID
            tables[SchemaTableNames.EffectDef].Add(Row(("id", "EFF.DMG"), ("displayName", "중복효과"), ("kind", "Damage")));
            // 3) 카탈로그 전역(타 테이블) 중복 ID
            tables[SchemaTableNames.EventDef].Add(Row(("id", "EFF.SHIELD"), ("displayName", "전역중복"), ("kind", "Standard")));
            // 4) 존재하지 않는 참조 대상
            tables[SchemaTableNames.CardDef][0] = Row(
                ("id", "RD15_C_M001"), ("displayName", "카드1"), ("kind", "Monster"),
                ("classId", "CLASS.NEC"), ("cost", 1.0), ("monsterId", "NO_SUCH_MONSTER"));
            // 5) 참조 종류 불일치: StatusDef ID를 NodeBuffDef.effectId에 넣음 (RD-18 §11)
            tables[SchemaTableNames.NodeBuffDef][0] = Row(
                ("id", "NB.ALLY_ATK"), ("displayName", "전열의 기세"), ("kind", "NodeBuff"),
                ("poolId", SchemaInvariants.NodeBuffPoolId), ("effectId", "ST.BURN"), ("value", 1.0));
            // 6) 참조 종류 불일치: Normal 적을 BossPatternDef.bossId에 넣음
            tables[SchemaTableNames.BossPatternDef][0] = Row(
                ("id", "BP.F1"), ("displayName", "1층 보스"), ("kind", "Cycle"),
                ("bossId", "RD16-N001"), ("phaseTransitionCount", 1.0));
            // 7) 참조 없음에 빈 문자열 금지 (RD-18 §5)
            tables[SchemaTableNames.CardDef][90] = Row(
                ("id", "RD15_C_S001"), ("displayName", "스킬1"), ("kind", "Skill"),
                ("classId", "CLASS.NEC"), ("cost", 1.0), ("effectId", "EFF.DMG"), ("poolId", ""));

            var result = GameDataLoader.ValidateSchema(ToGameData(tables), SchemaValidationOptions.StructuralOnly);

            Assert.IsFalse(result.IsValid);
            Assert.IsNull(result.Catalog);
            Assert.GreaterOrEqual(result.Errors.Count, 7, "복수 오류를 중단하지 않고 모두 수집해야 한다");
            Assert.IsTrue(result.Errors.Any(e => e.Table == SchemaTableNames.EffectDef && e.Field == "id" && e.ErrorKind == SchemaErrorKind.EmptyId));
            Assert.IsTrue(result.Errors.Any(e => e.Table == SchemaTableNames.EffectDef && e.RecordId == "EFF.DMG" && e.ErrorKind == SchemaErrorKind.DuplicateId));
            Assert.IsTrue(result.Errors.Any(e => e.Table == SchemaTableNames.EventDef && e.RecordId == "EFF.SHIELD" && e.ErrorKind == SchemaErrorKind.DuplicateId));
            Assert.IsTrue(result.Errors.Any(e => e.Table == SchemaTableNames.CardDef && e.RecordId == "RD15_C_M001" && e.Field == "monsterId" && e.ErrorKind == SchemaErrorKind.MissingReference && e.ActualOrTargetValue == "NO_SUCH_MONSTER"));
            Assert.IsTrue(result.Errors.Any(e => e.Table == SchemaTableNames.NodeBuffDef && e.RecordId == "NB.ALLY_ATK" && e.Field == "effectId" && e.ErrorKind == SchemaErrorKind.ReferenceKindMismatch && e.ActualOrTargetValue == "ST.BURN"));
            Assert.IsTrue(result.Errors.Any(e => e.Table == SchemaTableNames.BossPatternDef && e.RecordId == "BP.F1" && e.Field == "bossId" && e.ErrorKind == SchemaErrorKind.ReferenceKindMismatch && e.ActualOrTargetValue == "RD16-N001"));
            Assert.IsTrue(result.Errors.Any(e => e.Table == SchemaTableNames.CardDef && e.RecordId == "RD15_C_S001" && e.Field == "poolId" && e.ErrorKind == SchemaErrorKind.EmptyId));
        }

        [Test]
        public void CountInvariantsViolation_IsRejectedInStrictMode()
        {
            var tables = BuildValidFullCatalogRows();
            tables[SchemaTableNames.CardDef].RemoveAt(0); // 192 → 191, Monster 90 → 89
            tables[SchemaTableNames.MapSlotTemplate].RemoveAt(0); // 45 → 44

            var result = GameDataLoader.ValidateSchema(ToGameData(tables), SchemaValidationOptions.StrictFullCatalog);

            Assert.IsFalse(result.IsValid);
            Assert.IsNull(result.Catalog);
            Assert.IsTrue(result.Errors.Any(e => e.Table == SchemaTableNames.CardDef && e.Field == "total" && e.ErrorKind == SchemaErrorKind.CountInvariantViolation));
            Assert.IsTrue(result.Errors.Any(e => e.Table == SchemaTableNames.CardDef && e.Field == "kind=Monster" && e.ErrorKind == SchemaErrorKind.CountInvariantViolation));
            Assert.IsTrue(result.Errors.Any(e => e.Table == SchemaTableNames.MapSlotTemplate && e.Field == "total" && e.ErrorKind == SchemaErrorKind.CountInvariantViolation));
        }

        [Test]
        public void LoadingBoundary_LoadValidatedSchema_RejectsMalformedJsonAndInvalidSchemaWithoutLegacyFallback()
        {
            // 1) JSON 파싱 실패 시 구조화 오류 반환 및 Catalog == null
            var badJson = new Dictionary<string, string>
            {
                [SchemaTableNames.ClassDef] = "{ malformed json"
            };
            var badParseResult = GameDataLoader.LoadValidatedSchema(badJson, SchemaValidationOptions.StructuralOnly);
            Assert.IsFalse(badParseResult.IsValid);
            Assert.IsNull(badParseResult.Catalog);
            Assert.IsTrue(badParseResult.Errors.Any(e => e.Table == SchemaTableNames.ClassDef && e.ErrorKind == SchemaErrorKind.InvalidType));

            // 2) 유효한 JSON이지만 필수 테이블 누락 → 검증 실패, 레거시 폴백 없음
            var partialJson = new Dictionary<string, string>
            {
                [SchemaTableNames.ClassDef] = "{\"source\":\"test\",\"rows\":[{\"id\":\"CLASS.NEC\",\"displayName\":\"네크로맨서\",\"kind\":\"Playable\"}]}"
            };
            var partialResult = GameDataLoader.LoadValidatedSchema(partialJson, SchemaValidationOptions.StrictFullCatalog);
            Assert.IsFalse(partialResult.IsValid);
            Assert.IsNull(partialResult.Catalog);
            Assert.GreaterOrEqual(partialResult.Errors.Count, 15);

            // 3) 기존 레거시 로딩 경로는 영향 없이 정상 동작(회귀 유지)
            var legacyLoaded = StageOneBattleSim.Loaded();
            Assert.IsTrue(legacyLoaded.Ok);
            Assert.IsNotNull(legacyLoaded.Cards.Get("NEC_MON_001"));
        }

        [Test]
        public void ValidationOptions_AreImmutableAndIndependentAcrossValidations()
        {
            // StrictFullCatalog와 StructuralOnly의 EnforceExactCatalogCounts는 외부 변경(setter)이 불가해야 한다
            var prop = typeof(SchemaValidationOptions).GetProperty(nameof(SchemaValidationOptions.EnforceExactCatalogCounts));
            Assert.IsNotNull(prop);
            Assert.IsNull(prop.SetMethod, "SchemaValidationOptions.EnforceExactCatalogCounts는 불변이어야 한다");
            Assert.IsTrue(SchemaValidationOptions.StrictFullCatalog.EnforceExactCatalogCounts);
            Assert.IsFalse(SchemaValidationOptions.StructuralOnly.EnforceExactCatalogCounts);

            // 부분 검증(StructuralOnly)을 먼저 수행해도 이후 기본 엄격 검증이 오염되지 않는다
            var incomplete = BuildValidFullCatalogRows();
            incomplete[SchemaTableNames.CardDef].RemoveAt(0); // 192 -> 191
            var partialOk = GameDataLoader.ValidateSchema(ToGameData(incomplete), SchemaValidationOptions.LegacyStructuralOnly);
            Assert.IsTrue(partialOk.IsValid, string.Join("\n", partialOk.Errors));

            var defaultStrict = GameDataLoader.ValidateSchema(ToGameData(incomplete));
            Assert.IsFalse(defaultStrict.IsValid, "이전 부분 검증이 이후 기본 엄격 검증을 약화시키면 안 된다");
            Assert.IsNull(defaultStrict.Catalog);
            Assert.IsTrue(defaultStrict.Errors.Any(e => e.ErrorKind == SchemaErrorKind.CountInvariantViolation));

            // LoadValidatedSchema 기본 오버로드는 항상 StrictFullCatalog 적용
            var singleSheet = new Dictionary<string, string>
            {
                [SchemaTableNames.ClassDef] = "{\"source\":\"test\",\"rows\":[{\"id\":\"CLASS.NEC\",\"displayName\":\"네크로맨서\",\"kind\":\"Playable\"}]}"
            };
            var loadDefault = GameDataLoader.LoadValidatedSchema(singleSheet);
            Assert.IsFalse(loadDefault.IsValid);
            Assert.IsNull(loadDefault.Catalog);
        }

        [Test]
        public void ValidatedSchemaCatalog_IsDeeplyImmutableAgainstSourceAndCallerMutation()
        {
            var tables = BuildValidFullCatalogRows();
            // 원본 Dictionary와 중첩 배열 참조를 유지한 채 검증 수행
            var mutableEnemyList = new List<object> { "RD16-N001" };
            var mutableEncounterDict = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["id"] = "ENC.F1.N1",
                ["displayName"] = "1층 일반 1",
                ["kind"] = "Normal",
                ["floor"] = 1.0,
                ["enemyIds"] = mutableEnemyList
            };
            tables[SchemaTableNames.EncounterDef][0] = new DataRow(mutableEncounterDict);

            var result = GameDataLoader.ValidateSchema(ToGameData(tables), SchemaValidationOptions.LegacyFullCatalog);
            Assert.IsTrue(result.IsValid, string.Join("\n", result.Errors));
            var catalog = result.Catalog;

            // 1) 검증 후 원본 Dictionary·중첩 배열·원본 테이블 리스트를 변경해도 ValidatedSchemaCatalog는 불변이다
            mutableEncounterDict["id"] = "CORRUPTED_ID";
            mutableEncounterDict["floor"] = 999.0;
            mutableEnemyList.Clear();
            mutableEnemyList.Add("INVALID_ENEMY");
            tables[SchemaTableNames.EncounterDef].Clear();

            var validatedRow = catalog.RowsOf(SchemaTableNames.EncounterDef)[0];
            Assert.AreEqual("ENC.F1.N1", validatedRow.Str("id"));
            Assert.AreEqual(1, validatedRow.Int("floor"));
            Assert.IsTrue(validatedRow.TryGetRaw("enemyIds", out object rawEnemies));
            var readOnlyEnemies = rawEnemies as IReadOnlyList<object>;
            Assert.IsNotNull(readOnlyEnemies);
            Assert.AreEqual(1, readOnlyEnemies.Count);
            Assert.AreEqual("RD16-N001", readOnlyEnemies[0]);

            // 2) TryGetRaw로 반환된 중첩 배열·RowsOf·TableCounts 모두 외부 변조 불가
            Assert.IsNotInstanceOf<List<object>>(rawEnemies);
            Assert.Throws<NotSupportedException>(() => ((IList<object>)rawEnemies).Add("HACK"));
            Assert.Throws<NotSupportedException>(() => ((IList<DataRow>)catalog.RowsOf(SchemaTableNames.EncounterDef)).Clear());
            Assert.Throws<NotSupportedException>(() => ((IDictionary<string, int>)catalog.TableCounts)["CardDef"] = 0);
        }
    }
}
