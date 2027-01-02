using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-064 EXEC-03 BAL-02: 승인된 마법 비용 인하 대안과 물어뜯기 피해.
    /// 기대값은 사용자 승인 표의 손계산 값이다. G02는 바꾸지 않는다.
    /// </summary>
    [Category("IMP_064")]
    public sealed class Imp064Exec03Bal02ContractTests
    {
        private static OfficialProductCatalog _catalog;

        [OneTimeSetUp]
        public void Init()
        {
            if (_catalog != null) return;
            var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "DarkLegion", "OfficialCatalog")))
                dir = dir.Parent;
            Assert.IsNotNull(dir, "DarkLegion/OfficialCatalog 폴더를 찾을 수 없습니다.");
            _catalog = OfficialProductCatalog.LoadRequired(Path.Combine(dir.FullName, "DarkLegion", "OfficialCatalog"));
        }

        [Test]
        public void ApprovedCostCuts_KeepDamage_AndLeaveG02Unchanged()
        {
            AssertCard("RD15_C_NEC_SK08", 1);
            AssertCard("RD15_C_ELE_SK05", 1);
            AssertCard("RD15_C_HOL_SK03", 1);
            AssertCard("RD15_C_BEA_SK01", 1);
            AssertCard("RD15_C_G02", 2);

            Assert.AreEqual(6, Amount("EFF.NEC.SK08"));
            Assert.AreEqual(7, Amount("EFF.HOL.SK03"));
            Assert.AreEqual(5, Amount("EFF.BEA.SK01"));
            Assert.AreEqual(5, Amount("EFF.COM.G02"));
            Assert.AreEqual(6, Amount("EFF.BEA.TR05"));

            var ele = Effect("EFF.ELE.SK05");
            ele.TryGetRaw("branches", out object branchesRaw);
            var branch = (IReadOnlyDictionary<string, object>)((IReadOnlyList<object>)branchesRaw)[0];
            var steps = (IReadOnlyList<object>)branch["steps"];
            var first = (IReadOnlyDictionary<string, object>)steps[0];
            var follow = (IReadOnlyDictionary<string, object>)steps[1];
            Assert.AreEqual(6, Convert.ToInt32(first["amount"]));
            Assert.AreEqual(3, Convert.ToInt32(follow["amount"]));
            Assert.AreEqual("Killed", follow["after"]);
        }

        [Test]
        public void CrystalOneEfficiency_UsesHandCalculatedRatios()
        {
            // Crystal 1당 기본 피해. G02는 공용 비용 2·피해 5라 2.5다. BEA_SK01(5) < BEA_TR05(지연 함정 6) 지연 프리미엄 유지.
            Assert.AreEqual(6.0, Amount("EFF.NEC.SK08") / (double)Cost("RD15_C_NEC_SK08"), 0.0001);
            Assert.AreEqual(6.0, 6 / (double)Cost("RD15_C_ELE_SK05"), 0.0001);
            Assert.AreEqual(7.0, Amount("EFF.HOL.SK03") / (double)Cost("RD15_C_HOL_SK03"), 0.0001);
            Assert.AreEqual(5.0, Amount("EFF.BEA.SK01") / (double)Cost("RD15_C_BEA_SK01"), 0.0001);
            Assert.AreEqual(6.0, Amount("EFF.BEA.TR05") / (double)Cost("RD15_C_BEA_TR05"), 0.0001);
            Assert.AreEqual(2.5, Amount("EFF.COM.G02") / (double)Cost("RD15_C_G02"), 0.0001);
        }

        [Test]
        public void Bite_DealsFive_AgainstFloorOneSkeleton()
        {
            var session = OfficialBattleFixture.Open("ENC.F1.N1", "BEA");
            var enemy = session.Context.Enemies[0];
            Assert.AreEqual(0, enemy.Defense.FinalValue, "전제: RD16-N11 DEF 0");
            Assert.AreEqual(0, enemy.EffectiveDefense, "전제: 이 전투의 실효 DEF 0");
            enemy.CurrentHP = 8;
            var card = OfficialBattleFixture.Give(session, "RD15_C_BEA_SK01");
            Assert.AreEqual(1, card.Cost);
            Assert.AreEqual(PlayResult.Ok, session.Context.PlayCard(card, enemy));
            Assert.AreEqual(3, enemy.CurrentHP, "8 − 5");
        }

        [Test]
        public void ChainExplosion_CostsOne_AndKeepsSplashOnlyOnKill()
        {
            var session = OfficialBattleFixture.Open("ENC.F2.N2", "ELE");
            Assert.AreEqual(2, session.Context.Enemies.Count, "전제: 적 2기");
            var target = session.Context.Enemies[0];
            var other = session.Context.Enemies[1];
            Assert.AreEqual(0, target.Defense.FinalValue, "전제: RD16-N21 DEF 0");
            Assert.AreEqual(0, target.EffectiveDefense, "전제: 이 전투의 실효 DEF 0");
            target.CurrentHP = 14;
            int otherHp = other.CurrentHP;
            var card = OfficialBattleFixture.Give(session, "RD15_C_ELE_SK05");
            Assert.AreEqual(1, card.Cost);
            Assert.AreEqual(PlayResult.Ok, session.Context.PlayCard(card, target));
            Assert.AreEqual(8, target.CurrentHP, "14 − 6, 처치 아님");
            Assert.AreEqual(otherHp, other.CurrentHP, "처치하지 않으면 후속 광역 없음");
        }

        [Test]
        public void ChainExplosion_CostsOne_OnKill_DealsThreeSplashToRemainingEnemyWithoutRecursion()
        {
            var session = OfficialBattleFixture.Open("ENC.F2.N2", "ELE");
            Assert.AreEqual(2, session.Context.Enemies.Count, "전제: 적 2기 (N21 DEF 0, N22 DEF 1)");
            var target = session.Context.Enemies[0];
            var other = session.Context.Enemies[1];
            Assert.AreEqual(0, target.EffectiveDefense, "전제: RD16-N21 실효 DEF 0");
            Assert.AreEqual(1, other.EffectiveDefense, "전제: RD16-N22 실효 DEF 1");
            target.CurrentHP = 6;
            other.CurrentHP = 10;
            var card = OfficialBattleFixture.Give(session, "RD15_C_ELE_SK05");
            Assert.AreEqual(1, card.Cost);
            Assert.AreEqual(PlayResult.Ok, session.Context.PlayCard(card, target));
            Assert.AreEqual(0, target.CurrentHP, "6 − 6 처치");
            Assert.AreEqual(8, other.CurrentHP, "처치 시 잔여 적 10 − (3 − DEF 1) = 8, 광역 1회 (재귀 없음)");
        }

        private static void AssertCard(string id, int cost)
        {
            var row = _catalog.Raw.Schema.RowsOf(SchemaTableNames.CardDef).Single(r => r.Str("id") == id);
            Assert.AreEqual(cost, row.Int("cost"), id);
        }

        private static int Cost(string id) =>
            _catalog.Raw.Schema.RowsOf(SchemaTableNames.CardDef).Single(r => r.Str("id") == id).Int("cost");

        private static int Amount(string id)
        {
            var row = _catalog.Raw.Schema.RowsOf(SchemaTableNames.EffectDef).Single(r => r.Str("id") == id);
            row.TryGetRaw("amount", out object amount);
            return Convert.ToInt32(amount);
        }

        private static DataRow Effect(string id) =>
            _catalog.Raw.Schema.RowsOf(SchemaTableNames.EffectDef).Single(r => r.Str("id") == id);
    }
}
