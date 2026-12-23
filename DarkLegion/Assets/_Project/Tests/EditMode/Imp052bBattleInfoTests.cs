using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>IMP-052B (#238) 전투 정보·예고·대기 적 수가 Core 조회와 같다 (RC-UI12·RC-UI13).</summary>
    [Category("IMP_052B")]
    public sealed class Imp052bBattleInfoTests
    {
        static BattleScreenSession Open(string id, string classId = "NEC") => OfficialBattleFixture.Open(id, classId);

        static void Kill(BattleScreenSession s, params RuntimeEnemy[] enemies)
        {
            void Hit() => s.Context.Queue.EnqueueMain(new DamageGroupAction(enemies.Select(e => new DamageGroupHit
                { Source = s.Context.Player, Target = e, BaseDamage = 999, Multiplier = 1, IgnoreDefense = true, IgnoreShield = true, EventSource = BattleEventSource.Skill })));
            if (s.Context.Events.HasActiveJu) Hit();
            else s.Context.ExecuteJudgment(new JudgmentInputRecord("Kill"), _ => Hit());
        }

        [Test]
        public void Intent_MatchesTheCorePreview_AndUsesNoRandom()
        {
            var s = Open("ENC.F1.N1");
            var enemy = s.Context.Enemies[0];
            var core = s.Context.IntentList.Single(i => i.ActorId.Equals(enemy.EntityId));
            var hit = s.Context.PreviewIntent(core.IntentId).ExpectedHits.Single();
            var rng = s.Context.Random.ConsumedCount;
            var snap = s.Capture();
            var view = snap.Enemies[0].IntentInfo;
            Assert.AreEqual(IntentAction.Attack, view.Action);
            Assert.AreEqual((hit.Damage, core.RepeatCount), (view.Damage, view.Repeat));
            Assert.IsTrue(view.TargetsPlayer, "아군이 없으면 플레이어");
            Assert.AreEqual(hit.Damage * core.RepeatCount, snap.IncomingDamage);
            Assert.IsTrue(view.CanChange);
            Assert.IsFalse(view.Blocked);
            Assert.AreEqual(rng, s.Context.Random.ConsumedCount);
        }

        [Test]
        public void Intent_IsRecalculated_WhenStatusesChange()
        {
            var s = Open("ENC.F1.N1");
            var enemy = s.Context.Enemies[0];
            int before = s.Capture().Enemies[0].IntentInfo.Damage;
            enemy.Statuses.Apply(StatusType.Weak, 1, s.Context);
            Assert.Less(s.Capture().Enemies[0].IntentInfo.Damage, before);
            enemy.Statuses.Apply(StatusType.Bind, 1, s.Context);
            var snap = s.Capture();
            Assert.IsTrue(snap.Enemies[0].IntentInfo.Blocked);
            Assert.AreEqual(0, snap.IncomingDamage, "막힐 행동은 받을 피해에 넣지 않는다");
        }

        [Test]
        public void Boss_ShowsStepPhaseAndLimits()
        {
            foreach (var (id, summons, areas, phases) in new[] { ("ENC.F1.B1", 1, 0, 1), ("ENC.F2.B1", 1, 0, 1), ("ENC.F3.B1", 1, 0, 1), ("ENC.F4.B1", 1, 0, 1), ("ENC.F5.B1", 1, 1, 2) })
            {
                var boss = Open(id).Capture().Boss.BossInfo;
                Assert.AreEqual((1, 1, phases), (boss.Step, boss.Phase, boss.PhaseCount), id);
                Assert.AreEqual((summons, summons), (boss.SummonsLeft, boss.SummonLimit), id);
                Assert.AreEqual((areas, areas), (boss.AreasLeft, boss.AreaLimit), id);
                Assert.AreEqual(phases == 2 ? 25 : 0, boss.PhaseHp, id);
            }
        }

        [Test]
        public void FifthBoss_AreaLimitRenews_WhenThePhaseChanges()
        {
            var s = Open("ENC.F5.B1");
            Survive(s);
            while (s.Capture().Boss.BossInfo.Step < 4) EndTurn(s);
            var snap = s.Capture();
            Assert.AreEqual(IntentAction.Area, snap.Boss.IntentInfo.Action);
            Assert.AreEqual((1, 1), (snap.Boss.BossInfo.AreasLeft, snap.Boss.BossInfo.AreaLimit), "예고만으로는 쓰지 않는다");
            EndTurn(s);
            Assert.AreEqual(0, s.Capture().Boss.BossInfo.AreasLeft);
        }

        [Test]
        public void DefensiveMinion_BlocksDirectAttacksOnTheBoss()
        {
            var s = Open("ENC.F1.B1");
            Assert.AreEqual(s.Context.Enemies.Any(e => !e.IsBoss && e.Statuses.Has(StatusType.Taunt)), s.Capture().Boss.BossInfo.DirectAttackBlocked);
            Assert.IsTrue(s.Capture().Boss.BossInfo.DirectAttackBlocked);
        }

        [Test]
        public void QueueCount_FollowsTheCoreQueue_AndEachReinforcementCarriesTheRemainder()
        {
            var s = Open("ENC.F2.N3");
            Assert.AreEqual(2, s.Capture().QueuedEnemyCount);
            var recorded = Watch(s, () => Kill(s, s.Context.Enemies.ToArray()));
            CollectionAssert.AreEqual(new int?[] { 1, 0 }, recorded.Where(e => e.DetailCode.StartsWith("Reinforce:")).Select(e => e.RemainingReserve));
            Assert.AreEqual(0, s.Capture().QueuedEnemyCount);
        }

        [Test]
        public void QueueCount_IsOneForElites_ZeroWhenEmpty_AndAbsentForBosses()
        {
            Assert.AreEqual(Open("ENC.F1.E1").Context.EnemyReserveQueueCount, Open("ENC.F1.E1").Capture().QueuedEnemyCount);
            Assert.AreEqual(0, Open("ENC.F1.N2").Capture().QueuedEnemyCount);
            foreach (int f in new[] { 1, 2, 3, 4, 5 }) Assert.IsNull(Open("ENC.F" + f + ".B1").Capture().QueuedEnemyCount);
        }

        [Test]
        public void NewlyArrivedEnemy_WaitsForTheNextRound()
        {
            var s = Open("ENC.F2.N3");
            Kill(s, s.Context.Enemies[0]);
            var arrived = s.Capture().Enemies.First(e => e.Occupied && e.IntentInfo.Action == IntentAction.Waiting);
            Assert.AreEqual(0, arrived.IntentInfo.Damage);
        }

        [Test]
        public void MinionSummon_RecordsRequestedActualAndReason()
        {
            foreach (var (free, requested, actual) in new[] { (3, 1, 1), (0, 1, 0), (2, 3, 2) })
            {
                var s = Open("ENC.F3.B1");
                var runtime = s.Context.OfficialCombat;
                while (s.Context.Field.FreeUnreservedEnemySlotCount > free)
                    Assert.IsTrue(s.Context.TrySummonEnemy(null, runtime.CreateEnemy("RD16-N31")));
                var result = Watch(s, () => runtime.SummonMinions(s.Context, s.Context.Field.Boss, "RD16-N31", requested, 1))
                    .Single(e => e.Kind == BattleEventKind.EnemySummonResolved);
                Assert.AreEqual(((int?)requested, (int?)actual), (result.DeltaValue, result.AfterValue));
                Assert.AreEqual(actual < requested ? "NoEmptySlot" : null, result.ResolutionReason);
                Assert.AreEqual(0, s.Context.EnemyReserveQueueCount, "버린 소환은 대기열로 가지 않는다");
                Assert.AreEqual(1, runtime.SummonAttemptsOf(s.Context.Field.Boss), "한 마리도 못 나와도 횟수를 쓴다");
            }
        }

        [Test]
        public void Allies_ShowWhetherTheyCanAttack()
        {
            var s = Open("ENC.F1.N1");
            var card = OfficialBattleFixture.Give(s, "RD15_C_NEC_NM01");
            Assert.IsTrue(s.TrySummon(card.InstanceId, SlotPosition.Front));
            Assert.AreEqual(AttackReadiness.Waiting, s.Capture().Allies[0].Readiness);
            EndTurn(s);
            if (!s.Capture().Allies[0].Occupied) Assert.Inconclusive("아군이 살아남지 못함");
            Assert.AreEqual((AttackReadiness.Ready, 1), (s.Capture().Allies[0].Readiness, s.Capture().Allies[0].AttacksLeft));
            s.Context.Allies[0].Statuses.Apply(StatusType.Stun, 1, s.Context);
            Assert.AreEqual(AttackReadiness.Blocked, s.Capture().Allies[0].Readiness);
        }

        /// <summary>도발은 적이든 아군이든 공식 문구로 보이고, 있고 없음뿐이라 수치가 없다 (RD-20 §6.2).</summary>
        [Test]
        public void Taunt_IsShownByTheOfficialKeyword_ForEnemiesAndAllies()
        {
            var s = Open("ENC.F1.B1");
            var shield = s.Context.Enemies.Single(e => e.Statuses.Has(StatusType.Taunt));
            var card = OfficialBattleFixture.Give(s, "RD15_C_G09");
            Assert.IsTrue(s.Context.Cards.Get(card.CardId).DefensiveTaunt);
            Assert.IsTrue(s.TrySummon(card.InstanceId, SlotPosition.Front));
            var snap = s.Capture();
            foreach (var slot in new[] { snap.Enemies.Single(e => e.UnitId == shield.UnitId), snap.Allies[0] })
            {
                var taunt = slot.Statuses.Single();
                Assert.AreEqual((StatusView.TauntTextKey, (string)null, 0), (taunt.TextKey, taunt.OfficialId, taunt.Amount));
            }
            Assert.IsEmpty(snap.Boss.Statuses);
        }

        [Test]
        public void RelicsAndBuffs_AreInTheSnapshot()
        {
            var s = Open("ENC.F1.N1");
            var snap = s.Capture();
            Assert.IsNotEmpty(snap.Relics, "시작 유물");
            Assert.IsTrue(snap.Relics.All(r => !string.IsNullOrEmpty(r.RelicId)));
            Assert.NotNull(snap.NodeBuffs);
            Assert.NotNull(snap.FloorDebuffs);
        }

        static void Survive(BattleScreenSession s) => s.Context.Player.Statuses.Apply(StatusType.Shield, 99, s.Context);

        static void EndTurn(BattleScreenSession s)
        {
            Survive(s);
            Assert.IsTrue(s.TryEndTurn());
        }

        /// <summary>한 판정 안에서 실행하고 그 판정의 사건을 돌려준다.</summary>
        static List<BattleEventRecord> Watch(BattleScreenSession s, Action action) => s.Context.ExecuteJudgment(new JudgmentInputRecord("Test"), _ => action()).Events.ToList();
    }
}
