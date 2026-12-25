using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;
using Runs = DarkLegion.Tests.EditMode.Imp057bRunScreenSessionTests;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// 피의 낙인의 고정 피해 2는 칸 밖의 보스 본체에도 들어간다 (PRQ-F01. `RD-15` 피의 의식 표, `RD-04` RD04-B01·B05, `RD-05` RD05-K01 6).
    /// 실제 카드 사용, 직접 공격, 적 차례로만 확인한다. 기대 HP는 공식 수치에서 손으로 계산했다.
    /// </summary>
    [Category("IMP_109")]
    public sealed class Imp109BloodMarkBossTests
    {
        readonly List<string> _dirs = new List<string>();

        [TearDown]
        public void CleanDirectories()
        {
            foreach (var dir in _dirs) if (Directory.Exists(dir)) Directory.Delete(dir, true);
            _dirs.Clear();
        }

        // ---------- 도우미 ----------

        static RuntimeCard Give(BattleScreenSession s, string id) => OfficialBattleFixture.Give(s, "RD15_C_" + id);

        static void Judge(BattleContext ctx, Action<BattleContext> body) => ctx.ExecuteJudgment(new JudgmentInputRecord("Test"), c =>
        {
            body(c);
            c.Queue.Process();
        }, JudgmentInputKind.System);

        /// <summary>1라운드의 보스전을 2라운드로 넘긴다. 해골 병사(6/2/0) 하나가 피의 낙인을 받고 HP 1로 서 있다. 보스는 최대 HP다.</summary>
        static (BattleScreenSession Session, RuntimeEnemy Boss, RuntimeMonster Ally) Mark(BattleScreenSession s)
        {
            var ctx = s.Context;
            var card = Give(s, "NEC_SM01");
            Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(ctx, new CardPlay { Card = card, Position = SlotPosition.Front }));
            var ally = ctx.Allies.Single();
            ally.Statuses.Apply(StatusType.Shield, 99, ctx); // 소환한 라운드에는 공격하지 못하므로 적 차례 한 번을 버틴다
            Assert.IsTrue(s.TryEndTurn());
            var boss = ctx.Field.Boss;
            boss.CurrentHP = boss.MaxHP.FinalValue;
            Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(ctx, new CardPlay { Card = Give(s, "NEC_SS01"), Target = ally }));
            ally.CurrentHP = 1;
            return (s, boss, ally);
        }

        /// <summary>하수인을 모두 치워 보스만 남긴다. 1층의 뼈 방패는 도발이라 먼저 없애야 보스를 공격할 수 있다.</summary>
        static (BattleScreenSession Session, RuntimeEnemy Boss, RuntimeMonster Ally) MarkAgainstOnlyTheBoss(BattleScreenSession s)
        {
            var (_, boss, ally) = Mark(s);
            foreach (var minion in s.Context.Enemies.Where(e => e != boss).ToArray())
                Judge(s.Context, c => c.Queue.EnqueueMain(new DamageAction { Source = c.Player, Target = minion, BaseDamage = 999, IgnoreDefense = true }));
            Assert.AreSame(boss, s.Context.Enemies.Single());
            return (s, boss, ally);
        }

        static BattleScreenSession Open(string encounter = "ENC.F1.B1") => OfficialBattleFixture.Open(encounter);

        static BattleEventRecord[] LastEvents(BattleScreenSession s) => s.Log.RecentJudgments.Last().Events.ToArray();

        /// <summary>마지막 판정에서 피의 낙인이 준 피해.</summary>
        static BattleEventRecord[] MarkHits(BattleScreenSession s) =>
            LastEvents(s).Where(e => e.Kind == BattleEventKind.DamageApplied && e.Source == BattleEventSource.Trigger).ToArray();

        static bool Refused(BattleScreenSession s) => LastEvents(s).Any(e => e.DetailCode == "InvalidTarget:EFF.NEC.BLOOD_MARK");

        // ---------- 보스 때문에 죽은 아군 ----------

        // 해골 병사의 ATK 2에서 보스의 DEF 1을 빼면 공격 피해 1이다. 피의 낙인 2는 DEF를 무시한다.
        [TestCase("ENC.F1.B1", 28 - 1 - 2)]
        [TestCase("ENC.F2.B1", 35 - 1 - 2)]
        [TestCase("ENC.F3.B1", 40 - 1 - 2)]
        [TestCase("ENC.F4.B1", 46 - 1 - 2)]
        [TestCase("ENC.F5.B1", 55 - 1 - 2)]
        public void R01_DeathByTheBossCounterattack_DealsTwoToTheBoss(string encounter, int expected)
        {
            var (s, boss, ally) = MarkAgainstOnlyTheBoss(Open(encounter));
            Assert.IsTrue(s.TryAttack(ally.UnitId, boss.UnitId));
            Assert.IsTrue(ally.IsDead, "보스의 반격에 죽는다");
            Assert.AreEqual(expected, boss.CurrentHP, "공격 1, 피의 낙인 2");
        }

        [Test]
        public void R02_DeathByTheBossAttack_DealsTwoToTheBoss()
        {
            var (s, boss, ally) = MarkAgainstOnlyTheBoss(Open());
            Assert.IsTrue(s.TryEndTurn());
            Assert.IsTrue(ally.IsDead, "보스의 공격에 죽는다");
            Assert.AreEqual(28 - 1 - 2, boss.CurrentHP, "반격 1, 피의 낙인 2");
        }

        [Test]
        public void R03_DeathByAMinionCounterattack_DealsTwoToThatMinionOnly()
        {
            var (s, boss, ally) = Mark(Open());
            var minion = s.Context.Enemies.Single(e => e != boss); // 뼈 방패 8/2/1
            Assert.IsTrue(s.TryAttack(ally.UnitId, minion.UnitId));
            Assert.IsTrue(ally.IsDead, "뼈 방패의 반격에 죽는다");
            Assert.AreEqual((8 - 1 - 2, 28), (minion.CurrentHP, boss.CurrentHP), "공격 1, 피의 낙인 2. 보스는 맞지 않는다");
        }

        // ---------- 맞을 수 없는 상대 ----------

        [Test]
        public void R04_ABossKilledInTheSameExchange_IsNotHitAgain_AndNobodyElseIs()
        {
            var (s, boss, ally) = Mark(Open("ENC.F2.B1"));
            var minion = s.Context.Enemies.Single(e => e != boss);
            int minionHp = minion.CurrentHP;
            boss.CurrentHP = 1;
            Assert.IsTrue(s.TryAttack(ally.UnitId, boss.UnitId));
            Assert.AreEqual((true, true), (ally.IsDead, boss.IsDead), "공격과 반격에 함께 죽는다");
            Assert.IsEmpty(MarkHits(s));
            Assert.IsTrue(Refused(s));
            Assert.AreEqual(minionHp, minion.CurrentHP, "다른 적으로 바꾸지 않는다");
            Assert.AreEqual(1, LastEvents(s).Count(e => e.Kind == BattleEventKind.UnitDied && e.TargetEntityId.Equals(boss.EntityId)));
        }

        [Test]
        public void R05_AnOpponentThatHasLeftTheField_IsNotHit([Values(true, false)] bool isBoss)
        {
            var (s, boss, ally) = Mark(Open("ENC.F2.B1"));
            var enemy = isBoss ? boss : s.Context.Enemies.Single(e => e != boss);
            // 처치 효과는 사망 효과보다 먼저 처리한다 (RD05-X07). 피의 낙인 차례가 오기 전에 상대를 전장에서 뺀다.
            s.Context.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Kill, enemy, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "Leave", x => Assert.IsTrue(x.Field.Remove(enemy, out _, out _))));
            Assert.IsTrue(s.TryAttack(ally.UnitId, enemy.UnitId));
            Assert.AreEqual((true, false), (ally.IsDead, enemy.IsDead), "상대는 살아 있지만 전장에 없다");
            Assert.IsEmpty(MarkHits(s));
            Assert.IsTrue(Refused(s));
        }

        // ---------- 발동하지 않는 사망 ----------

        [Test]
        public void R06_SacrificeInABossBattle_DoesNotTrigger()
        {
            var (s, boss, ally) = Mark(Open());
            Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(s.Context, new CardPlay { Card = Give(s, "NEC_GK01"), Target = ally, Sacrifices = new[] { ally } }));
            Assert.AreEqual((true, 28), (ally.IsDead, boss.CurrentHP));
        }

        [Test]
        public void R07_OtherDeathsCausedByTheBoss_DoNotTrigger([Values("Area", "Poison", "Skill")] string cause)
        {
            var (s, boss, ally) = Mark(Open());
            Judge(s.Context, c => c.Queue.EnqueueMain(
                cause == "Area" ? DamageGroupAction.CreateArea(boss, TeamType.Player, 9, isEnemyAttack: true)
                : cause == "Poison" ? new DamageAction { Source = boss, Target = ally, BaseDamage = 9, IsStatusTick = true, DotType = StatusType.Poison }
                : (BattleAction)new DamageAction { Source = boss, Target = ally, BaseDamage = 9, EventSource = BattleEventSource.Skill }));
            Assert.AreEqual((true, 28), (ally.IsDead, boss.CurrentHP));
        }

        // ---------- 고정 피해 ----------

        [Test]
        public void R08_TheBossShieldAbsorbsIt_ButDefenseWeakAndVulnerableDoNotChangeIt()
        {
            var (s, boss, ally) = MarkAgainstOnlyTheBoss(Open());
            boss.Statuses.Apply(StatusType.Shield, 2, s.Context);
            Assert.IsTrue(s.TryAttack(ally.UnitId, boss.UnitId));
            Assert.AreEqual((28 - 1, 0), (boss.CurrentHP, boss.Shield), "공격 1과 피의 낙인 2 가운데 보호막이 2를 막는다");

            (s, boss, ally) = MarkAgainstOnlyTheBoss(Open());
            ally.Statuses.Apply(StatusType.Weak, 2, s.Context);
            boss.Statuses.Apply(StatusType.Vulnerable, 2, s.Context);
            Assert.IsTrue(s.TryAttack(ally.UnitId, boss.UnitId));
            Assert.AreEqual(-2, MarkHits(s).Single().DeltaValue);
        }

        // ---------- 승리와 보상 ----------

        [Test]
        public void R09_TheMarkKillsTheBoss_AndWinsWithAMinionStillAlive()
        {
            var (s, boss, ally) = Mark(Open("ENC.F2.B1"));
            var minion = s.Context.Enemies.Single(e => e != boss);
            boss.CurrentHP = 1 + 2;
            Assert.IsTrue(s.TryAttack(ally.UnitId, boss.UnitId));
            Assert.AreEqual((true, true, false), (ally.IsDead, boss.IsDead, minion.IsDead));
            Assert.AreEqual((BattleOutcome.Victory, BattleState.End), (s.Context.Outcome, s.Context.State));
            var events = LastEvents(s);
            int At(BattleEventKind kind, RuntimeUnit unit) => Array.FindIndex(events, e => e.Kind == kind && e.TargetEntityId.Equals(unit.EntityId));
            int hit = Array.IndexOf(events, MarkHits(s).Single());
            Assert.That(new[] { At(BattleEventKind.UnitDied, ally), At(BattleEventKind.SlotReleased, ally), hit, At(BattleEventKind.UnitDied, boss) },
                Is.Ordered.And.All.GreaterThanOrEqualTo(0), "아군 사망, 칸 해제, 피의 낙인, 보스 사망 순서");
            Assert.AreEqual(1, events.Count(e => e.Kind == BattleEventKind.UnitDied && e.TargetEntityId.Equals(boss.EntityId)));
        }

        /// <summary>1층 보스를 피의 낙인으로 잡은 런과 보통 방법으로 잡은 런을 같은 시드로 견준다.</summary>
        [Test]
        public void R10_ABossKilledByTheMark_GivesTheUsualRewardExactlyOnce()
        {
            string Finish(bool byMark)
            {
                string dir = Path.Combine(Path.GetTempPath(), "dl-imp109-" + Guid.NewGuid().ToString("N"));
                _dirs.Add(dir);
                Directory.CreateDirectory(dir);
                var run = Runs.Open(dir);
                Assert.IsTrue(run.StartNew("NEC"));
                Runs.PlayTo(run, r => r.NodeKind == NodeKind.Boss);
                int gold = Runs.View(run).Run.Gold;
                Assert.IsTrue(run.EnterNode());
                if (byMark)
                {
                    var (s, boss, ally) = MarkAgainstOnlyTheBoss(run.Battle);
                    boss.CurrentHP = 1 + 2;
                    Assert.IsTrue(s.TryAttack(ally.UnitId, boss.UnitId));
                    Assert.AreEqual(1, MarkHits(s).Length);
                    Assert.IsFalse(s.TryAttack(ally.UnitId, boss.UnitId) || s.TryEndTurn(), "끝난 전투는 더 진행하지 않는다");
                }
                else Runs.Win(run.Battle.Context);
                Assert.AreEqual(BattleOutcome.Victory, run.Battle.Context.Outcome);
                Assert.IsTrue(run.FinishBattle());
                Assert.IsFalse(run.FinishBattle(), "같은 승리를 다시 정산하지 않는다");
                var reward = Runs.View(run).Reward;
                Assert.IsNotNull(reward);
                Assert.IsTrue(run.ConfirmReward(reward.CanSkipCard ? (int?)null : 0));
                Assert.IsFalse(run.ConfirmReward(reward.CanSkipCard ? (int?)null : 0), "같은 보상을 다시 받지 않는다");
                var after = Runs.View(run).Run;
                return string.Join(" / ", after.Floor, after.CompletedNodes, after.Gold - gold, string.Join(",", after.Relics), string.Join(",", after.Deck.Select(c => c.CardId)));
            }

            string usual = Finish(false);
            StringAssert.StartsWith("2 / 9 / ", usual, "2층으로 넘어간다");
            StringAssert.Contains("RD17-B", usual, "1층 보스 유물");
            Assert.AreEqual(usual, Finish(true));
        }

        // ---------- 망자의 왕관, 전투 기록, 자동 공격, 보스의 자리 ----------

        [Test]
        public void R11_TheSameDeathArmsTheCrownOnce_AndASuccessfulSummonSpendsIt()
        {
            var (s, boss, ally) = MarkAgainstOnlyTheBoss(Open());
            var golem = Give(s, "NEC_NM03"); // 비용 2
            var next = Give(s, "NEC_NM03");
            Assert.AreEqual(2, CardPlayer.ResolveCost(s.Context, golem));
            Assert.IsTrue(s.TryAttack(ally.UnitId, boss.UnitId));
            Assert.AreEqual((25, 1), (boss.CurrentHP, CardPlayer.ResolveCost(s.Context, golem)), "피의 낙인과 왕관이 함께 발동한다");
            Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(s.Context, new CardPlay { Card = golem, Position = SlotPosition.Front }));
            Assert.AreEqual((9 - 1, 2), (s.Context.Player.CurrentCrystal, CardPlayer.ResolveCost(s.Context, next)), "할인은 한 번이다");
            Assert.AreEqual(1, LastEvents(s).Count(e => e.Kind == BattleEventKind.ActionExecuted && e.DetailCode == RelicIds.StarterCrown), "할인을 쓴 소환에 기록한다");
        }

        [Test]
        public void R12_TheBattleLogShowsTheDamageTheBossActuallyTook()
        {
            var (s, boss, ally) = MarkAgainstOnlyTheBoss(Open());
            Assert.IsTrue(s.TryAttack(ally.UnitId, boss.UnitId));
            var lines = s.Log.Last.Lines.ToList();
            var hits = lines.Where(l => l.Key == "log.damage" && l.TargetUnitId == boss.UnitId).ToArray();
            CollectionAssert.AreEqual(new[] { "1", "2" }, hits.Select(l => l.Args.Single(a => a.Name == "amount").Text), "공격 1, 피의 낙인 2");
            Assert.Greater(lines.IndexOf(hits[1]), lines.FindIndex(l => l.Key == "log.death" && l.TargetUnitId == ally.UnitId), "아군이 죽은 줄 다음");
            Assert.AreEqual(28 - 1 - 2, s.Capture().Boss.Hp, "화면의 보스 HP");
            Assert.IsFalse(Refused(s));
        }

        [Test]
        public void R13_AutoAttackAndTheSameManualAttack_GiveTheSameEvents()
        {
            var (auto, autoBoss, _) = MarkAgainstOnlyTheBoss(Open());
            var (manual, boss, ally) = MarkAgainstOnlyTheBoss(Open());
            Assert.AreEqual(AutoAttackStop.None, auto.StepAutoAttack(null).Stop);
            Assert.IsTrue(manual.TryAttack(ally.UnitId, boss.UnitId));
            Assert.AreEqual((25, 25), (autoBoss.CurrentHP, boss.CurrentHP));
            string Print(BattleScreenSession s) => string.Join("\n", LastEvents(s).Select(e =>
                string.Join(" ", e.Sequence, e.CauseSequence, e.Kind, e.Source, e.ActorEntityId?.Sequence, e.TargetEntityId?.Sequence, e.DeltaValue, e.AfterValue)));
            Assert.AreEqual(Print(manual), Print(auto));
        }

        [Test]
        public void R14_TheBossStaysOutsideTheSlots()
        {
            var (s, boss, ally) = Mark(Open("ENC.F2.B1"));
            var field = s.Context.Field;
            for (int i = 0; i < 2; i++)
            {
                Assert.AreSame(boss, field.Boss);
                Assert.IsNull(field.PositionOf(boss));
                Assert.AreEqual((1, true), (s.Capture().Enemies.Count(e => e.Occupied), s.Capture().BossBattle), "칸에는 하수인만 있다");
                if (i == 0) Assert.IsTrue(s.TryAttack(ally.UnitId, boss.UnitId));
            }
            Assert.AreEqual(1, MarkHits(s).Length);
        }
    }
}
