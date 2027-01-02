using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-093 (#389) 공식 함정 카드 10종 데이터 계약 (DR-01~04). 기대값은 상세 설계 §6.3.3 표에서 옮겨 적었다.
    /// 거부 사례는 staging 검증기와 전체 카탈로그 검증기가 같은 판정을 내야 한다. Python 쪽은 `check_catalog_staging.py --self-test`가 본다.
    /// </summary>
    [Category("IMP_093")]
    public class Imp093TrapDataContractTests
    {
        private const string CardT = SchemaTableNames.CardDef, EffT = SchemaTableNames.EffectDef;

        // 카드, 이름, 비용, 조건, 대상, 효과 (수치는 모두 PROVISIONAL)
        private static readonly (string id, string name, int cost, string trigger, string scope, string steps)[] Spec =
        {
            ("RD15_C_COM_TR01", "가시 덫", 1, "TrapEnemyAttack", "TriggerActor", "Damage 5"),
            ("RD15_C_COM_TR02", "버팀목 장치", 1, "TrapAllyLethal", "TriggerTarget", "Shield 7"),
            ("RD15_C_COM_TR03", "경보 종", 1, "TrapEnemySpawned", "TriggerActor", "Damage 3, ApplyStatus 1 STATUS_VULNERABLE"),
            ("RD15_C_COM_TR04", "연막 통", 1, "TrapEnemySpecial", "TriggerActor", "ApplyStatus 2 STATUS_WEAK"),
            ("RD15_C_BEA_TR01", "곰덫", 2, "TrapEnemyAttack", "TriggerActor", "Damage 11"),
            ("RD15_C_BEA_TR02", "독침 함정", 1, "TrapEnemyAttack", "TriggerActor", "ApplyStatus 3 STATUS_POISON"),
            ("RD15_C_BEA_TR03", "몰이 그물", 2, "TrapEnemySpecial", "AllEnemyMonsters", "Damage 4"),
            ("RD15_C_BEA_TR04", "피 냄새", 1, "TrapAllyDied", "Player", "Draw 2"),
            ("RD15_C_BEA_TR05", "역습 신호", 1, "TrapPlayerHpLost", "TriggerActor", "Damage 6"),
            ("RD15_C_BEA_TR06", "추적 표식", 1, "TrapEnemyStatusApplied", "TriggerActor", "Damage 5 STATUS_POISON"),
        };

        private static string Text(DataRow row, string field) => row.TryGetRaw(field, out object v) && v != null
            ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : null;

        private static string Steps(DataRow effect)
        {
            if (effect.Str("kind") != "Composite")
                return string.Join(" ", new[] { effect.Str("kind"), Text(effect, "amount"), Text(effect, "statusId") }.Where(x => x != null));
            var branch = (IReadOnlyDictionary<string, object>)OfficialRows.List(effect, "branches").Single();
            return string.Join(", ", ((IReadOnlyList<object>)branch["steps"]).Cast<IReadOnlyDictionary<string, object>>().Select(s =>
                string.Join(" ", new[] { "op", "amount", "statusId" }.Where(s.ContainsKey).Select(k => Convert.ToString(s[k], System.Globalization.CultureInfo.InvariantCulture)))));
        }

        [Test]
        public void TenTraps_MatchTheDesignTable()
        {
            CollectionAssert.AreEquivalent(Spec.Select(s => s.id),
                Imp088OfficialData.Rows(CardT).Where(r => r.TryGetRaw("delayed", out _)).Select(r => r.Str("id")));
            foreach (var s in Spec)
            {
                var card = Imp088OfficialData.Row(CardT, s.id);
                var effect = Imp088OfficialData.Row(EffT, card.Str("effectId"));
                Assert.AreEqual("EFF." + s.id.Substring("RD15_C_".Length).Replace('_', '.'), card.Str("effectId"), s.id);
                Assert.AreEqual((s.name, "Skill", s.cost.ToString()), (card.Str("displayName"), card.Str("kind"), Text(card, "cost")), s.id);
                Assert.AreEqual((s.trigger, s.scope, s.steps), (effect.Str("triggerEvent"), effect.Str("targetScope"), Steps(effect)), s.id);
                Assert.IsFalse(card.TryGetRaw("trapExpireRounds", out _), s.id + ": 초기 10종은 기한이 없다");
            }
        }

        [Test]
        public void Counts_AndPools_FollowDr04()
        {
            Assert.AreEqual(192, Imp088OfficialData.Rows(CardT).Count());
            Assert.AreEqual(209, Imp088OfficialData.Rows(EffT).Count());
            Assert.AreEqual(16, Imp088OfficialData.Rows(SchemaTableNames.PoolDef).Count());
            string[] Entries(string pool) => OfficialRows.List(Imp088OfficialData.Row(SchemaTableNames.PoolDef, pool), "entries").Cast<string>().ToArray();
            Assert.AreEqual(27, Entries("POOL.COMMON").Length);
            Assert.AreEqual(38, Entries("POOL.CLASS.BEA").Length);
            CollectionAssert.AreEquivalent(Spec.Where(s => s.id.Contains("_COM_")).Select(s => s.id), Entries("POOL.COMMON").Where(TrapDataSchema.IsTrapCardId));
            CollectionAssert.AreEquivalent(Spec.Where(s => s.id.Contains("_BEA_")).Select(s => s.id), Entries("POOL.CLASS.BEA").Where(TrapDataSchema.IsTrapCardId));
        }

        // ---------- 거부 사례 ----------

        private sealed class Rejection
        {
            public string Name, File, Table, Id, Fragment;
            public Action<List<DataRow>, List<DataRow>> Edit;
            public override string ToString() => Name;
        }

        private static void Change(List<DataRow> rows, string id, string field, object value)
        {
            int i = rows.FindIndex(r => r.Str("id") == id);
            Assert.GreaterOrEqual(i, 0, id);
            rows[i] = Imp088OfficialData.With(rows[i], (field, value));
        }

        private static IEnumerable<Rejection> Rejections()
        {
            Rejection Bad(string name, string table, string id, string fragment, Action<List<DataRow>, List<DataRow>> edit, string file = "cards-common.xlsx") =>
                new Rejection { Name = name, File = file, Table = table, Id = id, Fragment = fragment, Edit = edit };

            yield return Bad("고아 함정 효과", EffT, "EFF.COM.TR01", "가리키는 delayed 카드가 없는",
                (cards, effects) => cards.RemoveAll(r => r.Str("id") == "RD15_C_COM_TR01"));
            yield return Bad("일반 스킬이 함정 효과를 참조", CardT, "RD15_C_G02", "delayed 카드의 effectId만",
                (cards, effects) => Change(cards, "RD15_C_G02", "effectId", "EFF.COM.TR01"));
            yield return Bad("3단계 묶음", EffT, "EFF.COM.TR03", "정확히 2개", (cards, effects) =>
            {
                var row = effects.Single(r => r.Str("id") == "EFF.COM.TR03");
                var branch = ((IReadOnlyDictionary<string, object>)OfficialRows.List(row, "branches").Single()).ToDictionary(kv => kv.Key, kv => kv.Value);
                var steps = (IReadOnlyList<object>)branch["steps"];
                branch["steps"] = steps.Concat(new[] { steps[1] }).ToArray();
                Change(effects, "EFF.COM.TR03", "branches", new object[] { branch });
            });
            yield return Bad("허용하지 않은 TriggerTarget", EffT, "EFF.BEA.TR04", "TriggerTarget은",
                (cards, effects) => Change(effects, "EFF.BEA.TR04", "targetScope", "TriggerTarget"), "cards-bea.xlsx");
            yield return Bad("함정이 아닌 카드의 기한", CardT, "RD15_C_G02", "delayed: true 카드에만",
                (cards, effects) => Change(cards, "RD15_C_G02", "trapExpireRounds", 2.0));
            yield return Bad("기한 11", CardT, "RD15_C_COM_TR01", "1~10 정수",
                (cards, effects) => Change(cards, "RD15_C_COM_TR01", "trapExpireRounds", 11.0));
            yield return Bad("Echo와 함께 쓴 함정", CardT, "RD15_C_COM_TR01", "echo와 함께",
                (cards, effects) => Change(cards, "RD15_C_COM_TR01", "echo", true));
            yield return Bad("승인되지 않은 조건", EffT, "EFF.COM.TR01", "승인되지 않은 함정 발동 조건",
                (cards, effects) => Change(effects, "EFF.COM.TR01", "triggerEvent", "TrapRoundEnd"));
        }

        private static CatalogStagingValidationResult Staging(string file, Action<List<DataRow>, List<DataRow>> edit)
        {
            var tables = Imp038ClassStartDeckDataContractTests.ReadWorkbook(Path.Combine(Imp082OfficialData.RepoRoot(), "DarkLegion", "CatalogStaging", file))
                .ToDictionary(kv => kv.Key, kv => kv.Value.Select(r => new DataRow(new Dictionary<string, object>(r, StringComparer.Ordinal))).ToList());
            edit?.Invoke(tables[CardT], tables[EffT]);
            return CatalogStagingValidator.Validate(new[] { new CatalogStagingDocument(file, tables.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<DataRow>)kv.Value)) },
                Imp039bEleCardDataContractTests.OfficialRegistry());
        }

        private static SchemaValidationResult Full(Action<List<DataRow>, List<DataRow>> edit)
        {
            var schema = OfficialCatalogGate.Validate(Path.Combine(Imp082OfficialData.RepoRoot(), "DarkLegion", "OfficialCatalog"),
                OfficialCatalogGateMode.OfficialRequired).Catalog.Schema;
            var tables = SchemaTableNames.All.ToDictionary(t => t, t => schema.RowsOf(t).ToList());
            edit?.Invoke(tables[CardT], tables[EffT]);
            return DataSchemaValidator.Validate(new GameData(tables.Select(kv => new DataSheet(kv.Key, "test", kv.Value)).ToArray()));
        }

        private static string Dump(IEnumerable<DataValidationError> errors) => string.Join(" | ", errors.Select(e => e.ToString()));

        [Test]
        public void OfficialData_PassesBothValidators()
        {
            foreach (string file in new[] { "cards-common.xlsx", "cards-bea.xlsx" })
            {
                var staging = Staging(file, null);
                Assert.IsTrue(staging.IsValid, Dump(staging.Errors));
            }
            var full = Full(null);
            Assert.IsTrue(full.IsValid, Dump(full.Errors));
        }

        [TestCaseSource(nameof(Rejections))]
        public void Rejection_SameVerdict_InStagingAndFullCatalog(object raw)
        {
            var bad = (Rejection)raw;
            bool Hit(IEnumerable<DataValidationError> errors) => errors.Any(e => e.Table == bad.Table && e.RecordId == bad.Id && e.Reason.Contains(bad.Fragment));
            var staging = Staging(bad.File, bad.Edit);
            Assert.IsTrue(!staging.IsValid && Hit(staging.Errors), "staging: " + Dump(staging.Errors));
            var full = Full(bad.Edit);
            Assert.IsTrue(!full.IsValid && Hit(full.Errors), "full: " + Dump(full.Errors));
        }

        [Test]
        public void EffectCountOffByOne_IsRejected()
        {
            var filler = new DataRow(new Dictionary<string, object> { ["id"] = "EFF.FILL.001", ["displayName"] = "남는 효과", ["kind"] = "Damage" });
            var extra = Full((cards, effects) => effects.Add(filler));
            Assert.IsTrue(extra.Errors.Any(e => e.Table == EffT && e.ErrorKind == SchemaErrorKind.CountInvariantViolation), Dump(extra.Errors));
        }
    }
}
