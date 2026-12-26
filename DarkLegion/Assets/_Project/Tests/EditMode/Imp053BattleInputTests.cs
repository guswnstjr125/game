using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>IMP-053 (#239) 개별·자동 공격, 턴 종료 분리, 카드 입력 단계 (RC-UI14~16, FV-01).</summary>
    [Category("IMP_053")]
    public sealed class Imp053BattleInputTests
    {
        static BattleScreenSession Open(string encounter = "ENC.F1.N3", string cls = "NEC", int seed = 100) => OfficialBattleFixture.Open(encounter, cls, seed);

        /// <summary>아군 셋을 놓고 한 라운드 뒤로 가 공격할 수 있게 한다.</summary>
        static BattleScreenSession Ready(string encounter = "ENC.F1.N3", int seed = 100, int allies = 3)
        {
            var s = Open(encounter, "NEC", seed);
            for (int i = 0; i < allies; i++)
            {
                var card = OfficialBattleFixture.Give(s, "RD15_C_NEC_NM01");
                Assert.IsTrue(s.TryPlay(s.BeginCard(card.InstanceId)));
            }
            Assert.IsTrue(s.TryEndTurn());
            return s;
        }

        static IEnumerable<CardDefinition> AllCards()
        {
            var cards = OfficialBattleFixture.Catalog.Cards;
            return cards.Ids.Where(id => id.StartsWith("RD15_C_") || id.StartsWith("CUR_")).Select(cards.Get);
        }

        static string Print(BattleScreenSession s)
        {
            var c = s.Context;
            return string.Join("|", c.Turn, c.State, c.Outcome, c.Random.ConsumedCount, c.Player.CurrentHP, c.Player.Shield, c.Player.CurrentCrystal,
                Units(c.Allies), Units(c.Enemies), c.EnemyReserveQueueCount,
                string.Join(",", c.Player.Deck.Hand.Select(x => x.InstanceId)), string.Join(",", c.Player.Deck.DrawPile.Select(x => x.InstanceId)),
                string.Join(",", c.Player.Deck.DiscardPile.Select(x => x.InstanceId)), string.Join(",", c.Player.Deck.ExhaustPile.Select(x => x.InstanceId)));
        }

        static string Units(IEnumerable<RuntimeUnit> units) => string.Join(",", units.Select(u => u.UnitId + ":" + u.CurrentHP + ":" + u.Shield
            + ":" + ((u as RuntimeMonster)?.RemainingAttacks ?? 0) + ":" + string.Join("/", Enum.GetValues(typeof(StatusType)).Cast<StatusType>().Select(t => u.Statuses.Stacks(t)))));

        // 전투 ID는 전투마다 새로 만들므로 비교에서 뺀다.
        static string Events(RecordingBattleEventSink sink) => System.Text.RegularExpressions.Regex.Replace(string.Join("\n", sink.SnapshotBatches().SelectMany(b => b.Events)
            .Select(e => e.Sequence + " " + e.Kind + " " + e.Source + " " + e.ActorEntityId + ">" + e.TargetEntityId + " " + e.DeltaValue + " " + e.AfterValue + " " + e.DetailCode)), "BATTLE-[0-9a-f]{32}", "BATTLE");

        // ===== 공격 =====

        [Test]
        public void AutoAttack_EqualsTheSameManualAttacks([Values("ENC.F1.N3", "ENC.F2.N3", "ENC.F3.E1", "ENC.F5.B1")] string encounter, [Values(3, 17, 101)] int seed)
        {
            BattleScreenSession auto = Ready(encounter, seed), manual = Ready(encounter, seed);
            Assert.AreEqual(Print(auto), Print(manual));
            RecordingBattleEventSink a = new RecordingBattleEventSink(), m = new RecordingBattleEventSink();
            auto.Context.EventSink = a;
            manual.Context.EventSink = m;
            var plan = new List<(string, string)>();
            string previous = null;
            for (int i = 0; ; i++)
            {
                Assert.Less(i, 100);
                var step = auto.StepAutoAttack(previous);
                if (step.Stop != AutoAttackStop.None) break;
                previous = step.Attacker.UnitId;
                plan.Add((step.Attacker.UnitId, step.Target.UnitId));
            }
            Assert.IsNotEmpty(plan);
            foreach (var (ally, enemy) in plan) Assert.IsTrue(manual.TryAttack(ally, enemy));
            Assert.AreEqual(Print(auto), Print(manual));
            Assert.AreEqual(Events(a), Events(m));
            Assert.AreEqual(2, auto.Context.Turn, "자동 공격은 턴을 끝내지 않는다");
        }

        [Test]
        public void Planner_KeepsTheAttacker_ThenFollowsArrival_AndPicksTheWeakestTarget()
        {
            var s = Ready();
            var allies = s.Context.Allies.OrderBy(x => x.EntityId.Value.Sequence).ToArray();
            var enemies = s.Context.Enemies.ToArray();
            Assert.GreaterOrEqual(enemies.Length, 2);
            enemies[0].CurrentHP = 5;
            enemies[1].CurrentHP = 3;
            enemies[1].Statuses.Apply(StatusType.Shield, 4, s.Context);
            var first = s.NextAutoAttack(null);
            Assert.AreSame(allies[0], first.Attacker);
            Assert.AreSame(enemies[0], first.Target, "HP와 보호막을 더한 값이 작은 적");
            Assert.AreSame(allies[2], s.NextAutoAttack(allies[2].UnitId).Attacker, "공격할 수 있는 직전 공격자를 이어 쓴다");
            enemies[1].Statuses.Apply(StatusType.Taunt, 1, s.Context);
            Assert.AreSame(enemies[1], s.NextAutoAttack(null).Target, "도발이 먼저다");
        }

        [Test]
        public void Planner_PicksTheBossBodyLast()
        {
            var s = Ready("ENC.F5.B1");
            var boss = s.Context.Field.Boss;
            boss.CurrentHP = 1;
            Assert.AreNotSame(boss, s.NextAutoAttack(null).Target);
        }

        [Test]
        public void Planner_ReportsWhyItStops()
        {
            var s = Open();
            Assert.AreEqual(AutoAttackStop.NoAttacker, s.NextAutoAttack(null).Stop);
            Assert.AreEqual(AutoAttackStop.NoAttacker, s.Capture().AutoAttackBlock);
            s = Ready();
            Assert.AreEqual(AutoAttackStop.None, s.Capture().AutoAttackBlock);
            s.Pause();
            Assert.AreEqual(AutoAttackStop.Busy, s.StepAutoAttack(null).Stop);
            s.Resume();
            s.Close();
            Assert.AreEqual(AutoAttackStop.SessionClosed, s.StepAutoAttack(null).Stop);
            s = Ready();
            Imp057bRunScreenSessionTests.Judge(s.Context, c => c.Player.CurrentHP = 0);
            s.Context.EvaluateOutcome();
            Assert.AreEqual(AutoAttackStop.BattleEnded, s.StepAutoAttack(null).Stop);
        }

        /// <summary>
        /// 멈춤 사유 (§6.1.1): NoAttacker·BattleEnded·SessionClosed는 위에서, StopRequested는 화면 입력이라 PlayMode와 IMP-050B 시험에서 본다.
        /// 어느 사유든 멈춘 뒤에는 공격이 더 일어나지 않는다.
        /// </summary>
        [Test]
        public void AutoAttack_StopsWithoutAttacking([Values(AutoAttackStop.NoTarget, AutoAttackStop.AwaitChoice, AutoAttackStop.EmergencyStopped, AutoAttackStop.Busy)] AutoAttackStop expected)
        {
            var s = Ready();
            var c = s.Context;
            if (expected == AutoAttackStop.NoTarget) foreach (var e in c.Enemies) e.Flags.Untargetable = true;
            if (expected == AutoAttackStop.AwaitChoice) c.ExecuteJudgment(new JudgmentInputRecord("Play"), x => Assert.IsTrue(x.RequestChoice<int>(_ => true, (_, __) => { })), JudgmentInputKind.Player);
            if (expected == AutoAttackStop.EmergencyStopped) Imp057bRunScreenSessionTests.Judge(c, x => x.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "Deep", _ => { })
                { TriggerDepth = BattleLimits.MaxTriggerDepth + 1 }));
            string before = Print(s);
            AutoAttackStop stop = AutoAttackStop.None;
            if (expected == AutoAttackStop.Busy)
            {
                // 적 행동 중 입력: 적 행동 판정이 끝나는 순간에 자동 공격을 요청한다.
                var probe = new ProbeSink(e => { if (e.Source == BattleEventSource.EnemyAction && stop == AutoAttackStop.None) stop = s.StepAutoAttack(null).Stop; });
                c.EventSink = probe;
                Assert.IsTrue(s.TryEndTurn());
                Assert.AreEqual(expected, stop);
                return;
            }
            Assert.AreEqual(expected, s.StepAutoAttack(null).Stop);
            Assert.AreEqual(before, Print(s));
        }

        sealed class ProbeSink : IBattleEventSink
        {
            readonly Action<BattleEventRecord> _seen;
            internal ProbeSink(Action<BattleEventRecord> seen) => _seen = seen;
            public void OnJudgmentSettled(JudgmentEventBatch batch) { foreach (var e in batch.Events) _seen(e); }
        }

        [Test]
        public void Preview_MatchesTheRealAttack_AndChangesNothing([Values(0, 3)] int shield, [Values(0, 2)] int allyShield, [Values(null, StatusType.Weak, StatusType.Vulnerable)] StatusType? status, [Values(1, 20)] int hp)
        {
            var s = Ready();
            var ally = s.Context.Allies[0];
            var enemy = s.Context.Enemies[0];
            enemy.CurrentHP = Math.Min(hp, enemy.MaxHP.FinalValue);
            if (shield > 0) enemy.Statuses.Apply(StatusType.Shield, shield, s.Context);
            if (allyShield > 0) ally.Statuses.Apply(StatusType.Shield, allyShield, s.Context);
            if (status.HasValue)
            {
                ally.Statuses.Apply(status.Value, 1, s.Context);
                enemy.Statuses.Apply(status.Value, 1, s.Context);
            }
            string before = Print(s);
            var p = s.PreviewAttack(ally.UnitId, enemy.UnitId);
            Assert.AreEqual(before, Print(s));
            int enemyHp = enemy.CurrentHP, allyHp = ally.CurrentHP, enemyShield = enemy.Shield, ownShield = ally.Shield;
            var sink = new RecordingBattleEventSink();
            s.Context.EventSink = sink;
            Assert.IsTrue(s.TryAttack(ally.UnitId, enemy.UnitId));
            // 죽은 개체가 남기는 효과가 섞이지 않게 첫 피해 두 건(공격과 반격)만 비교한다.
            var hits = sink.SnapshotBatches().SelectMany(b => b.Events).Where(e => e.Kind == BattleEventKind.DamageApplied).ToArray();
            Assert.AreEqual(enemyHp - (p.Damage - p.ShieldUsed), hits[0].AfterValue);
            Assert.AreEqual(p.TargetDies, hits[0].AfterValue <= 0);
            Assert.AreEqual(p.ShieldUsed, Math.Min(enemyShield, p.Damage));
            var counter = hits.FirstOrDefault(e => e.Source == BattleEventSource.Counter);
            Assert.AreEqual(p.CounterDamage > 0, counter != null);
            if (counter != null) Assert.AreEqual(allyHp - (p.CounterDamage - Math.Min(ownShield, p.CounterDamage)), counter.AfterValue);
            if (counter != null) Assert.AreEqual(p.AttackerDies, counter.AfterValue <= 0);
        }

        [Test]
        public void InvalidAttack_ChangesNothing()
        {
            var s = Ready();
            var enemies = s.Context.Enemies.ToArray();
            enemies[0].Statuses.Apply(StatusType.Taunt, 1, s.Context);
            string before = Print(s);
            string ally = s.Context.Allies[0].UnitId;
            Assert.IsFalse(s.TryAttack(ally, enemies[1].UnitId));
            Assert.AreEqual(AttackRejection.TauntRestricted, s.PreviewAttack(ally, enemies[1].UnitId).Rejection);
            Assert.IsFalse(s.TryAttack(ally, ally));
            Assert.IsFalse(s.TryAttack("없음", enemies[0].UnitId));
            Assert.AreEqual(before, Print(s));
        }

        // ===== 턴 종료 =====

        [Test]
        public void EndTurn_MakesNoAttackAndNoDefence()
        {
            var s = Ready();
            foreach (var ally in s.Context.Allies) ally.Command = ally == s.Context.Allies[0] ? UnitCommand.Defend : UnitCommand.Attack;
            Assert.Greater(s.Capture().AttacksLeft, 0);
            var sink = new RecordingBattleEventSink();
            s.Context.EventSink = sink;
            Assert.IsTrue(s.TryEndTurn());
            var own = new HashSet<BattleEntityId?>(s.Context.Allies.Select(a => a.EntityId));
            Assert.IsEmpty(sink.SnapshotBatches().SelectMany(b => b.Events).Where(e => e.Kind == BattleEventKind.ActionExecuted && own.Contains(e.ActorEntityId)));
            Assert.IsTrue(s.Context.Allies.All(a => a.Shield == 0));
            Assert.AreEqual(3, s.Context.Turn);
        }

        // ===== 카드 입력 =====

        // §7.6 표. 카드 ID는 접두사 RD15_C_를 뺀 것이다. 여기 없는 몬스터 카드는 유형 17이다.
        static readonly Dictionary<int, string> Table = new Dictionary<int, string>
        {
            [1] = "COM_SS01 G02 G13 G16 G17 NEC_SK02 NEC_SK04 NEC_SK08 ELE_SK01 ELE_SK05 ELE_GK08 BEA_SK01 BEA_SK06 BEA_GK06 HOL_SK02 HOL_SK03",
            [2] = "COM_SS02 COM_SS03 G04 G05 G06 G14 G19 NEC_SK01 NEC_SS01 ELE_SK02 ELE_SK04 ELE_SK07 ELE_SK08 ELE_GK07 BEA_GK01 BEA_GK02 BEA_GK03 BEA_GK07 BEA_SK02 BEA_SK04 BEA_SK05 BEA_SK08 BEA_SS01 HOL_SK06 HOL_SK08 HOL_SS01 HOL_HK01 HOL_HK02 HOL_HK04",
            [3] = "ELE_SS01", [4] = "G15 ELE_SK03 HOL_SK07", [5] = "HOL_HK03",
            [6] = "G03 G07 G08 G18 NEC_SK03 NEC_SK05 NEC_SK06 NEC_GK02 ELE_SK06 BEA_SK03 BEA_SK07 BEA_GK04 BEA_GK05 HOL_SK01 HOL_SK04 HOL_SK05",
            [7] = "ELE_GK06", [8] = "G22", [9] = "G23 NEC_SK07 BEA_GK08 ELE_GK05", [10] = "HOL_RK01 HOL_RK02 HOL_RK03 HOL_RK04",
            [11] = "NEC_GK08", [12] = "NEC_GK01 NEC_GK03 NEC_GK04 NEC_GK07", [13] = "NEC_GK05", [14] = "NEC_GK06",
            [15] = "NEC_NM12 NEC_NM13 NEC_TP03", [16] = "ELE_GK01 ELE_GK02 ELE_GK03 ELE_GK04", [18] = "CUR_001 CUR_002 CUR_003 CUR_004 CUR_005",
            [19] = "COM_TR01 COM_TR02 COM_TR03 COM_TR04 BEA_TR01 BEA_TR02 BEA_TR03 BEA_TR04 BEA_TR05 BEA_TR06"
        };

        [Test]
        public void EveryOfficialCard_HasExactlyTheTypeInTheTable()
        {
            var types = Table.SelectMany(p => p.Value.Split(' ').Select(id => (id: id.StartsWith("CUR_") ? id : "RD15_C_" + id, type: p.Key))).ToDictionary(p => p.id, p => p.type);
            var cards = AllCards().ToArray();
            Assert.AreEqual(192, cards.Length);
            foreach (var card in cards)
                Assert.AreEqual(types.TryGetValue(card.Id, out int type) ? type : card.Type == CardType.Monster ? 17 : -1, (int)CardInputFlow.TypeOf(card), card.Id);
            Assert.AreEqual(87, cards.Count(c => CardInputFlow.TypeOf(c) == CardInputType.Summon));
            CollectionAssert.IsSubsetOf(types.Keys, cards.Select(c => c.Id));
        }

        [Test]
        public void EnemyCard_PaysOnce_AndCancelChangesNothing()
        {
            var s = Open();
            var card = OfficialBattleFixture.Give(s, "RD15_C_COM_SS01");
            string before = Print(s);
            var flow = s.BeginCard(card.InstanceId);
            Assert.AreEqual(CardInputStep.Enemy, flow.Step);
            Assert.IsFalse(flow.Ready);
            Assert.IsFalse(s.TryPlay(flow), "대상을 고르기 전에는 쓸 수 없다");
            Assert.IsFalse(flow.Pick("없는 적"));
            Assert.IsTrue(flow.Pick(s.Context.Enemies[0].UnitId));
            Assert.IsTrue(flow.Undo());
            Assert.AreEqual(before, Print(s), "확정 전에는 변화가 없다");
            Assert.IsTrue(flow.Pick(s.Context.Enemies[0].UnitId));
            Assert.IsTrue(s.TryPlay(flow));
            Assert.AreEqual(8, s.Context.Player.CurrentCrystal);
            string after = Print(s);
            Assert.IsFalse(s.TryPlay(flow), "같은 선택을 다시 내면 거부한다");
            Assert.AreEqual(after, Print(s));
        }

        [Test]
        public void TwoStepAndOptionalTargets()
        {
            var s = Ready();
            var both = OfficialBattleFixture.Give(s, "RD15_C_G15");
            var flow = s.BeginCard(both.InstanceId);
            Assert.AreEqual(CardInputStep.Enemy, flow.Step);
            Assert.IsTrue(flow.Pick(s.Context.Enemies[0].UnitId));
            Assert.AreEqual(CardInputStep.Ally, flow.Step);
            Assert.IsTrue(flow.Pick(s.Context.Allies[1].UnitId));
            Assert.IsTrue(s.TryPlay(flow));

            s = OfficialBattleFixture.Open("ENC.F1.N3", "HOL");
            for (int i = 0; i < 2; i++) Assert.IsTrue(s.TryPlay(s.BeginCard(OfficialBattleFixture.Give(s, "RD15_C_HOL_NM01").InstanceId)));
            var heal = OfficialBattleFixture.Give(s, "RD15_C_HOL_HK03");
            Assert.IsNull(s.BeginCard(heal.InstanceId), "다친 아군이 없다");
            Assert.AreEqual("대상 없음", s.Capture().Hand.Single(c => c.InstanceId == heal.InstanceId).BlockedReason);
            foreach (var ally in s.Context.Allies) ally.CurrentHP = 1;
            flow = s.BeginCard(heal.InstanceId);
            string first = s.Context.Allies[0].UnitId;
            Assert.IsTrue(flow.Pick(first));
            Assert.IsTrue(flow.Ready, "한 마리만으로도 확정할 수 있다");
            Assert.AreEqual("이미 골랐습니다", flow.Options().Single(o => o.Key == first).Reason);
            Assert.IsTrue(flow.Pick(s.Context.Allies[1].UnitId));
            Assert.IsTrue(s.TryPlay(flow));
            Assert.IsTrue(s.Context.Allies.All(a => a.CurrentHP > 1));
        }

        [Test]
        public void HandDiscardAndTokenChoices()
        {
            var s = Open();
            var g22 = OfficialBattleFixture.Give(s, "RD15_C_G22");
            var common = OfficialBattleFixture.Give(s, "RD15_C_COM_SS01");
            var monster = OfficialBattleFixture.Give(s, "RD15_C_NEC_NM01");
            var flow = s.BeginCard(g22.InstanceId);
            Assert.AreEqual(CardInputStep.HandCard, flow.Step);
            Assert.IsFalse(flow.Pick(monster.InstanceId.ToString()));
            Assert.IsTrue(flow.Pick(common.InstanceId.ToString()));
            Assert.IsTrue(s.TryPlay(flow));
            Assert.AreEqual(CardZone.DiscardPile, common.Zone);

            var g23 = OfficialBattleFixture.Give(s, "RD15_C_G23");
            flow = s.BeginCard(g23.InstanceId);
            Assert.AreEqual(CardInputStep.DiscardCard, flow.Step);
            Assert.IsTrue(flow.Pick(common.InstanceId.ToString()));
            Assert.IsTrue(s.TryPlay(flow));
            Assert.AreEqual(CardZone.Hand, common.Zone);

            flow = s.BeginCard(OfficialBattleFixture.Give(s, "RD15_C_NEC_GK08").InstanceId);
            Assert.AreEqual(3, flow.Options().Count);
            Assert.IsTrue(flow.Pick("RD15_M_NEC_TK02"));
            Assert.IsTrue(s.TryPlay(flow));
            Assert.AreEqual("RD15_M_NEC_TK02", s.Context.Allies.Single().DataId);
        }

        [Test]
        public void Summon_UsesTheLowestFreeSlot_AndSaysWhyItCannot()
        {
            var s = Ready(allies: 4);
            var card = OfficialBattleFixture.Give(s, "RD15_C_NEC_NM01");
            Assert.AreEqual("빈 칸 없음", s.Capture().Hand.Single(c => c.InstanceId == card.InstanceId).BlockedReason);
            var gone = (RuntimeMonster)s.Context.Field.At(TeamType.Player, (SlotPosition)1);
            Imp057bRunScreenSessionTests.Judge(s.Context, c => c.Queue.EnqueueMain(new DamageGroupAction(new[] { new DamageGroupHit
                { Source = c.Player, Target = gone, BaseDamage = 999, Multiplier = 1, IgnoreDefense = true, IgnoreShield = true, EventSource = BattleEventSource.Skill } })));
            Assert.IsTrue(s.TryPlay(s.BeginCard(card.InstanceId)));
            Assert.AreEqual(card, ((RuntimeMonster)s.Context.Field.At(TeamType.Player, (SlotPosition)1)).SourceCard);
            var skill = OfficialBattleFixture.Give(s, "RD15_C_COM_SS01", 0);
            Assert.AreEqual("크리스탈 부족", s.Capture().Hand.Single(c => c.InstanceId == skill.InstanceId).BlockedReason);
        }

        [Test]
        public void EverySummonWithATarget_CanBePlayedFromTheScreen()
        {
            var ids = AllCards().Where(c => OfficialMonsterTraitRuntime.PreselectionOf(c) != OfficialTraitPreselection.None).Select(c => c.Id).ToArray();
            Assert.IsNotEmpty(ids);
            foreach (var id in ids)
            {
                if (CardInputFlow.TypeOf(OfficialBattleFixture.Catalog.Cards.Get(id)) != CardInputType.Summon) continue;
                var s = Ready();
                foreach (var ally in s.Context.Allies)
                {
                    ally.CurrentHP = 1;
                    ally.Statuses.Apply(StatusType.Poison, 2, s.Context);
                }
                var flow = s.BeginCard(OfficialBattleFixture.Give(s, id).InstanceId);
                Assert.NotNull(flow, id);
                Assert.AreNotEqual(CardInputStep.Confirm, flow.Step, id);
                Assert.IsTrue(flow.Pick(flow.Options().First(o => o.Valid).Key), id);
                Assert.IsTrue(s.TryPlay(flow), id);
            }
        }

        [Test]
        public void Queries_ChangeNothing()
        {
            var s = Ready();
            foreach (var id in new[] { "RD15_C_G15", "RD15_C_NEC_GK08", "RD15_C_G22", "RD15_C_NEC_NM02" }) OfficialBattleFixture.Give(s, id);
            string before = Print(s);
            for (int i = 0; i < 3; i++)
                foreach (var card in s.Context.Player.Deck.Hand.ToArray())
                {
                    var flow = new CardInputFlow(s.Context, card);
                    flow.Options();
                    flow.BlockedReason();
                }
            s.Capture();
            Assert.AreEqual(before, Print(s));
        }

        // ===== 안내 =====

        [Test]
        public void Guides_ExplainAttack_ThenAutoAttack()
        {
            var s = Ready();
            var view = new RunViewModel { Screen = RunScreen.Battle };
            var settings = new AppSettings { TutorialEnabled = true };
            foreach (var id in new[] { "T01", "T02", "T03", "T04", "T08" }) settings.TutorialSeen.Add(id);
            Assert.AreEqual("T05", GuideFlow.Next(settings, view, s));
            settings.TutorialSeen.Add("T05");
            Assert.AreEqual("T06", GuideFlow.Next(settings, view, s));
        }
    }
}
