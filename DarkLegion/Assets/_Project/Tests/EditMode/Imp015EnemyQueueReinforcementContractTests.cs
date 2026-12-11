using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-015 (#154) 적 대기열 및 즉시 충원 공식 계약 테스트 (`RD-04` §§6~7, `RD-05` §10·§11, `RD-06` `T6-22`).
    /// 충원 계약과 IMP-018의 피해·사망·충원 통합 경계를 검증한다.
    /// </summary>
    public class Imp015EnemyQueueReinforcementContractTests
    {
        private BattleContext _ctx;

        [SetUp]
        public void SetUp()
        {
            _ctx = new BattleContext(2026015);
            var loaded = StageOneBattleSim.Loaded();
            _ctx.Cards = loaded.Cards;
            _ctx.EnemyKits = loaded.EnemyKits;
            _ctx.BossPatterns = loaded.BossPatterns;
            var deck = new RuntimeDeck(new RuntimeCard[0], _ctx.Random, shuffle: false);
            _ctx.Player = new RuntimePlayer("P", 40, deck);
        }

        private RuntimeMonster SummonAlly(
            SlotPosition slot,
            int hp = 20,
            int atk = 6,
            int def = 0,
            string id = "A1",
            string dataId = "NEC_MON_001")
        {
            var defCard = _ctx.Cards.Get(dataId) ?? _ctx.Cards.Get("NEC_MON_001");
            var card = defCard.CreateCard(_ctx.Player.Deck.NextInstanceId(), upgraded: false);
            _ctx.Player.Deck.PlaceOnTop(new[] { card });
            _ctx.Player.Deck.AddToHand(card);
            _ctx.Player.Deck.MoveAfterUse(card, isMonster: true);
            var m = new RuntimeMonster(id, dataId, hp, atk, def, card) { SpawnRound = 0 };
            Assert.AreEqual(SummonResult.Placed, _ctx.Field.TrySummonAlly(m, slot, _ctx));
            _ctx.Queue.Process();
            m.SpawnRound = 0;
            return m;
        }

        [Test]
        public void Fix015_01_PendingLegacyWaveKeepsItsPlaceInTheEnemyBudget()
        {
            var active = Enumerable.Range(1, 4).Select(i => NewEnemy($"E{i}")).ToArray();
            var waiting = Enumerable.Range(1, 6).Select(i => NewEnemy($"W{i}")).ToArray();
            _ctx.InitializeEnemyFormation(active);
            _ctx.QueueWave(waiting.Take(4).ToArray());
            _ctx.QueueWave(waiting.Skip(4).ToArray());
            _ctx.ExecuteJudgment(new JudgmentInputRecord("VacateEnemySlot", active[0].EntityId),
                c => c.Queue.EnqueueMain(new DamageAction { Target = active[0], BaseDamage = 99 }),
                JudgmentInputKind.System);

            Assert.AreEqual(4, _ctx.TotalSpawnedNonBossEnemies);
            Assert.AreEqual(0, _ctx.RemainingEnemySummonBudget);
            Assert.IsFalse(_ctx.TrySummonEnemy(active[1], NewEnemy("Extra")));
            foreach (var enemy in active.Skip(1))
                _ctx.Queue.EnqueueMain(new DamageAction { Target = enemy, BaseDamage = 99 });
            _ctx.EndRound();

            Assert.AreEqual(8, _ctx.TotalSpawnedNonBossEnemies);
            Assert.AreEqual(2, _ctx.PendingEnemyCount);
            CollectionAssert.AreEqual(waiting.Take(4).ToArray(), _ctx.Enemies);
            _ctx.StartPlayerTurn();
            foreach (var enemy in waiting.Take(4))
                _ctx.Queue.EnqueueMain(new DamageAction { Target = enemy, BaseDamage = 99 });
            _ctx.EndRound();

            Assert.AreEqual(10, _ctx.TotalSpawnedNonBossEnemies);
            Assert.AreEqual(0, _ctx.PendingEnemyCount);
            CollectionAssert.AreEqual(waiting.Skip(4).ToArray(), _ctx.Enemies);
        }

        [Test]
        public void Fix015_02_ReserveEntryPlacedByAnotherSessionStopsInsteadOfWinning()
        {
            var active = Enumerable.Range(1, 4).Select(i => NewEnemy($"E{i}")).ToArray();
            var waiting = NewEnemy("Q1");
            _ctx.InitializeEnemyFormation(active.Append(waiting).ToArray());
            var other = new BattleContext(99);
            Assert.IsTrue(other.Field.PlaceEnemy(waiting, null, other));

            var batch = _ctx.ExecuteJudgment(new JudgmentInputRecord("ClearEnemyField", _ctx.Player.EntityId),
                c => c.Queue.EnqueueMain(DamageGroupAction.CreateArea(c.Player, TeamType.Enemy, baseDamage: 99)),
                JudgmentInputKind.System);

            Assert.AreEqual(JudgmentResultCode.EmergencyStopped, batch.ResultCode);
            Assert.AreEqual(4, _ctx.TotalSpawnedNonBossEnemies);
            Assert.IsFalse(batch.Events.Any(e => e.Kind == BattleEventKind.UnitSummoned));
            Assert.AreEqual(1, _ctx.EnemyReserveQueueCount);
            Assert.AreEqual(1, _ctx.Field.ReservedEnemySlotCount);
            _ctx.CloseSession();
            Assert.AreEqual(0, _ctx.EnemyReserveQueueCount);
            Assert.AreEqual(0, _ctx.Field.ReservedEnemySlotCount);
        }

        [Test]
        public void Fix015_04_NestedProcessDoesNotReinforceDuringOuterAction()
        {
            var active = Enumerable.Range(1, 4).Select(i => NewEnemy($"E{i}")).ToArray();
            var waiting = NewEnemy("Q1");
            _ctx.InitializeEnemyFormation(active.Append(waiting).ToArray());
            bool observedDuringOuterAction = false;

            _ctx.ExecuteJudgment(new JudgmentInputRecord("NestedProcess", active[0].EntityId),
                c => c.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "Nested", x =>
                {
                    x.Queue.EnqueueMain(new DamageAction { Target = active[0], BaseDamage = 99 });
                    x.Queue.Process();
                    observedDuringOuterAction = waiting.EntityId.HasValue;
                })), JudgmentInputKind.System);

            Assert.IsFalse(observedDuringOuterAction);
            Assert.IsTrue(waiting.EntityId.HasValue);
        }

        [Test]
        public void Fix015_03_DefeatWaitsForReinforcementAndItsDerivedActions()
        {
            var active = Enumerable.Range(1, 4).Select(i => NewEnemy($"E{i}")).ToArray();
            var first = NewEnemy("Q1");
            var second = NewEnemy("Q2");
            _ctx.InitializeEnemyFormation(active.Append(first).Append(second).Append(NewEnemy("Q3")).ToArray());
            _ctx.Triggers.Register(TriggerEventKind.EnemySpawned, TriggerEffectClass.Other, null, (c, info) =>
                ReferenceEquals(info.Subject, first)
                    ? new EffectAction(BattleActionType.Trigger, "FatalAppearance", x =>
                    {
                        x.Queue.EnqueueMain(new DamageAction { Target = x.Player, BaseDamage = 99 });
                        x.Queue.EnqueueMain(new DamageAction { Target = active[1], BaseDamage = 99 });
                    })
                    : null);

            var batch = _ctx.ExecuteJudgment(new JudgmentInputRecord("FatalAppearance", active[0].EntityId),
                c => c.Queue.EnqueueMain(new DamageAction { Target = active[0], BaseDamage = 99 }),
                JudgmentInputKind.System);

            Assert.AreEqual(JudgmentResultCode.BattleEndedDefeat, batch.ResultCode);
            Assert.IsTrue(second.EntityId.HasValue);
            // T5-64: 패배로 정착하더라도 Q가 남으면 적 칸은 가득 차고 R은 0이다.
            Assert.AreEqual(6, _ctx.TotalSpawnedNonBossEnemies);
            Assert.AreEqual(4, _ctx.Field.OccupiedEnemySlotCount);
            Assert.AreEqual(1, _ctx.EnemyReserveQueueCount);
            Assert.AreEqual(0, _ctx.Field.ReservedEnemySlotCount);
            Assert.IsTrue(_ctx.VerifyReinforcementInvariants(out var failure), failure);
        }

        [Test]
        public void Fix015_04_RejectsMixedReserveFormationBeforePlacingEnemies()
        {
            _ctx.SetPendingEnemyQueueCount(1);
            var formation = Enumerable.Range(1, 5).Select(i => NewEnemy($"E{i}")).ToArray();

            Assert.Throws<InvalidOperationException>(() => _ctx.InitializeEnemyFormation(formation));
            Assert.AreEqual(0, _ctx.TotalSpawnedNonBossEnemies);
            Assert.AreEqual(1, _ctx.PendingReserveEnemyCount);
            Assert.IsEmpty(_ctx.Enemies);
        }

        [Test]
        public void Fix015_01_InvalidLegacyWaveRemainsPendingAndEndRoundReportsEmergency()
        {
            var active = NewEnemy("E1");
            var waiting = NewEnemy("W1");
            _ctx.InitializeEnemyFormation(new[] { active });
            _ctx.QueueWave(waiting);
            var other = new BattleContext(99);
            Assert.IsTrue(other.Field.PlaceEnemy(waiting, null, other));
            _ctx.Queue.EnqueueMain(new DamageAction { Target = active, BaseDamage = 99 });

            Assert.AreEqual(BattleOutcome.EmergencyStopped, _ctx.EndRound());
            Assert.AreEqual(1, _ctx.PendingEnemyCount);
            Assert.AreEqual(1, _ctx.TotalSpawnedNonBossEnemies);
        }

        [Test]
        public void T5_27_DeathAreaResolvesBeforeReservedSlotsReinforce()
        {
            var enemy = NewEnemy("E1", hp: 5, atk: 4);
            var areaVictim = NewEnemy("E2", hp: 2);
            var left = NewEnemy("E3", hp: 5);
            var right = NewEnemy("E4", hp: 5);
            var first = NewEnemy("Q1");
            var second = NewEnemy("Q2");
            _ctx.InitializeEnemyFormation(new[] { enemy, areaVictim, left, right, first, second });
            _ctx.StartPlayerTurn();
            var ally = SummonAlly(SlotPosition.Front, hp: 3, atk: 5);
            int kills = 0;
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Kill, ally, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "AllyKill", _ => kills++));
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, ally, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "DeathArea", x =>
                    DamageGroupAction.CreateArea(ally, TeamType.Enemy, 2).Execute(x)));

            var result = _ctx.TryAttack(ally, enemy);

            Assert.IsTrue(result.Accepted);
            Assert.AreEqual(JudgmentResultCode.Ok, result.Events.ResultCode);
            Assert.AreEqual(1, kills);
            Assert.AreEqual(3, left.CurrentHP);
            Assert.AreEqual(3, right.CurrentHP);
            Assert.AreEqual(10, first.CurrentHP);
            Assert.AreEqual(10, second.CurrentHP);
            Assert.AreSame(first, _ctx.Field.At(TeamType.Enemy, SlotPosition.Front));
            Assert.AreSame(second, _ctx.Field.At(TeamType.Enemy, SlotPosition.Middle));
            Assert.AreEqual(0, _ctx.Field.ReservedEnemySlotCount);
            var actual = result.Events.Events.Where(e => e.Kind != BattleEventKind.JuStarted).ToArray();
            // IMP-024B: RD-08 §13.2 사망 표식 부여 사건이 아군 카드 이동 직후에 하나 더 기록된다 (RD08-V03). 공식 표 대조에서는 카드 이동과 함께 뺀다.
            Assert.AreEqual(19, actual.Length);
            var cardMove = actual[7];
            Assert.AreEqual(BattleEventKind.CardMoved, cardMove.Kind);
            Assert.AreEqual(ally.SourceCard.InstanceId, cardMove.CardInstanceId);
            Assert.AreEqual(actual[6].Sequence, cardMove.CauseSequence);
            Assert.AreEqual(actual[0].Sequence, cardMove.RootSequence);
            var deathMark = actual[8];
            Assert.AreEqual(BattleEventKind.DeathMarkAdded, deathMark.Kind);
            Assert.AreEqual(ally.SourceCard.InstanceId, deathMark.CardInstanceId);
            Assert.AreEqual(cardMove.Sequence, deathMark.CauseSequence);
            var trace = actual.Where(e => e.Sequence != cardMove.Sequence && e.Sequence != deathMark.Sequence).ToArray();
            CollectionAssert.AreEqual(new[]
            {
                BattleEventKind.ActionExecuted, BattleEventKind.DamageApplied, BattleEventKind.DamageApplied,
                BattleEventKind.UnitDied, BattleEventKind.UnitDied, BattleEventKind.SlotReleased, BattleEventKind.SlotReleased,
                BattleEventKind.ActionExecuted, BattleEventKind.ActionExecuted,
                BattleEventKind.DamageApplied, BattleEventKind.DamageApplied, BattleEventKind.DamageApplied,
                BattleEventKind.UnitDied, BattleEventKind.SlotReleased,
                BattleEventKind.UnitSummoned, BattleEventKind.UnitSummoned, BattleEventKind.Settled
            }, trace.Select(e => e.Kind).ToArray());
            Assert.AreEqual(areaVictim.EntityId, trace[9].TargetEntityId);
            Assert.AreEqual("AllyKill", trace[7].DetailCode);
            Assert.AreEqual("DeathArea", trace[8].DetailCode);
            CollectionAssert.AreEqual(new int?[]
            {
                null, 1, 1, 2, 3, 4, 5, 4, 5, 9, 9, 9, 10, 13, 6, 14, null
            }, trace.Select(e => e.CauseSequence.HasValue
                ? (int?)(Array.FindIndex(trace, parent => parent.Sequence == e.CauseSequence.Value) + 1) : null).ToArray());
            Assert.IsTrue(trace.Take(16).All(e => e.RootSequence == trace[0].Sequence));
        }

        [Test]
        public void T5_72_OfficialTwentyThreeEventTrace()
        {
            _ctx.Player.CurrentHP = 30;
            var enemy = NewEnemy("E", hp: 4, atk: 5);
            var victim = NewEnemy("Y", hp: 1);
            var left = NewEnemy("Z", hp: 5);
            var right = NewEnemy("W", hp: 5);
            var reserve = NewEnemy("Q1");
            var summoned = NewEnemy("S");
            _ctx.InitializeEnemyFormation(new[] { enemy, victim, left, right, reserve });
            _ctx.StartPlayerTurn();
            var ally = SummonAlly(SlotPosition.Front, hp: 3, atk: 4);
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Kill, ally, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "t1", x =>
                    DamageGroupAction.CreateArea(ally, TeamType.Enemy, 1).Execute(x)));
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, enemy, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "t2", x =>
                {
                    Assert.AreEqual(4, x.TotalSpawnedNonBossEnemies);
                    Assert.AreEqual(1, x.EnemyReserveQueueCount);
                    Assert.AreEqual(1, x.Field.ReservedEnemySlotCount);
                    Assert.AreEqual(1, x.CalculateEnemySummonAllowance(1));
                    Assert.IsTrue(x.TrySummonEnemy(enemy, summoned));
                }));
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Kill, enemy, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "t3", x => Assert.IsFalse(x.TryModifyAttack(enemy, 1))));
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, ally, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "t4", x => x.Player.Statuses.Apply(StatusType.Shield, 2, x)));
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, victim, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "t5", x =>
                    new DamageAction { Source = victim, Target = x.Player, BaseDamage = 2 }.Execute(x)));

            var result = _ctx.TryAttack(ally, enemy);
            Assert.IsTrue(result.Accepted);
            Assert.AreEqual(JudgmentResultCode.Ok, result.Events.ResultCode);
            var actualEvents = result.Events.Events.Where(e => e.Kind != BattleEventKind.JuStarted).ToArray();
            // IMP-024B: RD-08 §13.2 사망 표식 부여 사건이 아군 카드 이동 직후에 하나 더 기록된다 (RD08-V03). 공식 23 사건 표 대조에서는 카드 이동과 함께 뺀다.
            Assert.AreEqual(26, actualEvents.Length);
            // RD07-C11은 아군 칸 해제 직후 연결 카드의 이동을 기록한다.
            var cardMove = actualEvents[7];
            Assert.AreEqual(BattleEventKind.CardMoved, cardMove.Kind);
            Assert.AreEqual(ally.SourceCard.InstanceId, cardMove.CardInstanceId);
            Assert.AreEqual(actualEvents[6].Sequence, cardMove.CauseSequence);
            Assert.AreEqual(actualEvents[0].Sequence, cardMove.RootSequence);
            var deathMark = actualEvents[8];
            Assert.AreEqual(BattleEventKind.DeathMarkAdded, deathMark.Kind);
            Assert.AreEqual(cardMove.Sequence, deathMark.CauseSequence);
            // RD-10 §10은 표의 21번 피해가 소비한 Shield 변화도 별도 기록한다.
            var absorption = actualEvents[22];
            Assert.AreEqual(BattleEventKind.StatusChanged, absorption.Kind);
            Assert.AreEqual(-2, absorption.DeltaValue);
            Assert.AreEqual(0, absorption.AfterValue);
            Assert.AreEqual(_ctx.Player.EntityId, absorption.TargetEntityId);
            Assert.AreEqual(actualEvents[21].Sequence, absorption.CauseSequence);
            Assert.AreEqual(actualEvents[0].Sequence, absorption.RootSequence);

            var trace = actualEvents.Where(e => e.Sequence != absorption.Sequence && e.Sequence != cardMove.Sequence && e.Sequence != deathMark.Sequence).ToArray();
            CollectionAssert.AreEqual(new[]
            {
                BattleEventKind.ActionExecuted, BattleEventKind.DamageApplied, BattleEventKind.DamageApplied,
                BattleEventKind.UnitDied, BattleEventKind.UnitDied, BattleEventKind.SlotReleased, BattleEventKind.SlotReleased,
                BattleEventKind.ActionExecuted, BattleEventKind.DamageApplied, BattleEventKind.DamageApplied,
                BattleEventKind.DamageApplied, BattleEventKind.UnitDied, BattleEventKind.SlotReleased,
                BattleEventKind.ActionExecuted, BattleEventKind.UnitSummoned, BattleEventKind.ActionExecuted,
                BattleEventKind.Diagnostic, BattleEventKind.ActionExecuted, BattleEventKind.StatusChanged,
                BattleEventKind.ActionExecuted, BattleEventKind.DamageApplied, BattleEventKind.UnitSummoned,
                BattleEventKind.Settled
            }, trace.Select(e => e.Kind).ToArray());
            CollectionAssert.AreEqual(new int?[]
            {
                null, 1, 1, 2, 3, 4, 5, 4, 8, 8, 8, 9, 12, 4, 14, 5, 16, 5, 18, 12, 20, 6, null
            }, trace.Select(e => e.CauseSequence.HasValue
                ? (int?)(Array.FindIndex(trace, parent => parent.Sequence == e.CauseSequence.Value) + 1) : null).ToArray());
            Assert.IsTrue(trace.Take(22).All(e => e.RootSequence == trace[0].Sequence));
            CollectionAssert.AreEqual(new[] { "t1", "t2", "t3", "t4", "t5" },
                trace.Skip(1).Where(e => e.Kind == BattleEventKind.ActionExecuted).Select(e => e.DetailCode).ToArray());
            Assert.AreEqual("InvalidTarget:ModifyAttack", trace[16].DetailCode);
            Assert.AreEqual(2, trace[18].AfterValue);
            Assert.AreEqual(30, _ctx.Player.CurrentHP);
            Assert.AreEqual(0, _ctx.Player.Shield);
            Assert.AreEqual(4, left.CurrentHP);
            Assert.AreEqual(4, right.CurrentHP);
            Assert.AreSame(reserve, _ctx.Field.At(TeamType.Enemy, SlotPosition.Front));
            Assert.AreSame(summoned, _ctx.Field.At(TeamType.Enemy, SlotPosition.Middle));
            Assert.AreEqual(6, _ctx.TotalSpawnedNonBossEnemies);
            Assert.AreEqual(4, _ctx.Field.OccupiedEnemySlotCount);
            Assert.AreEqual(trace[22].Sequence, trace[22].RootSequence);
            Assert.AreEqual(0, _ctx.EnemyReserveQueueCount);
            Assert.AreEqual(0, _ctx.Field.ReservedEnemySlotCount);
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(result.Events).IsValid);
        }

        [TestCase(false, TestName = "T5_38_BossDeathDrainsPendingMinionEffectsBeforeVictory")]
        [TestCase(true, TestName = "T5_63_MinionDeathEffectAfterBossDeathSettlesDefeat")]
        public void BossDeathWaitsForMinionDeathEffect(bool lethal)
        {
            var boss = NewEnemy("Boss", hp: 4, isBoss: true);
            var dying = NewEnemy("M1", hp: 1);
            var survivor = NewEnemy("M2");
            _ctx.InitializeEnemyFormation(new[] { boss, dying, survivor });
            _ctx.StartPlayerTurn();
            var ally = SummonAlly(SlotPosition.Front, hp: 20, atk: 5);
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, boss, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "BossDeath", x =>
                    new DamageAction { Source = boss, Target = dying, BaseDamage = 1 }.Execute(x)));
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, dying, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "MinionDeath", x =>
                    new DamageAction { Source = dying, Target = x.Player, BaseDamage = lethal ? 40 : 2 }.Execute(x)));

            var result = _ctx.TryAttack(ally, boss);

            Assert.IsTrue(result.Accepted);
            Assert.AreEqual(lethal ? JudgmentResultCode.BattleEndedDefeat : JudgmentResultCode.BattleEndedVictory, result.Events.ResultCode);
            Assert.AreEqual(lethal ? 0 : 38, _ctx.Player.CurrentHP);
            Assert.IsFalse(survivor.IsDead);
            var trace = result.Events.Events;
            Assert.Less(trace.Single(e => e.Kind == BattleEventKind.UnitDied && e.TargetEntityId == boss.EntityId).Sequence,
                trace.Single(e => e.Kind == BattleEventKind.UnitDied && e.TargetEntityId == dying.EntityId).Sequence);
            var effect = trace.Single(e => e.DetailCode == "MinionDeath");
            var hit = trace.Single(e => e.Kind == BattleEventKind.DamageApplied && e.TargetEntityId == _ctx.Player.EntityId);
            Assert.AreEqual(effect.Sequence, hit.CauseSequence);
            Assert.Less(hit.Sequence, trace.Single(e => e.Kind == BattleEventKind.Settled).Sequence);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void T5_41_LastEnemyDeathWaitsForPendingSummon(bool budgetExhausted)
        {
            var last = NewEnemy("Last", hp: 1);
            _ctx.InitializeEnemyFormation(new[] { last });
            if (budgetExhausted)
            {
                for (int i = 0; i < 9; i++)
                {
                    var temporary = NewEnemy($"Previous{i}", hp: 1);
                    Assert.IsTrue(_ctx.TrySummonEnemy(last, temporary));
                    _ctx.ExecuteJudgment(new JudgmentInputRecord("PreviousDeath", temporary.EntityId),
                        c => c.Queue.EnqueueMain(new DamageAction { Target = temporary, BaseDamage = 1 }),
                        JudgmentInputKind.System);
                }
            }
            _ctx.StartPlayerTurn();
            var ally = SummonAlly(SlotPosition.Front, hp: 20, atk: 5);
            var summon = NewEnemy("Replacement");
            bool? success = null;
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, last, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "DeathSummon", x => success = x.TrySummonEnemy(last, summon)));

            var result = _ctx.TryAttack(ally, last);

            Assert.IsTrue(result.Accepted);
            Assert.AreEqual(!budgetExhausted, success);
            Assert.AreEqual(budgetExhausted ? JudgmentResultCode.BattleEndedVictory : JudgmentResultCode.Ok, result.Events.ResultCode);
            Assert.AreEqual(budgetExhausted ? 10 : 2, _ctx.TotalSpawnedNonBossEnemies);
            Assert.AreEqual(!budgetExhausted, summon.EntityId.HasValue);
            Assert.AreEqual(0, _ctx.Field.ReservedEnemySlotCount);
        }


        private static RuntimeEnemy NewEnemy(string id, int hp = 10, int atk = 3, int def = 0, string dataId = "ENE_1F_GHO_001", bool isBoss = false)
        {
            return new RuntimeEnemy(id, dataId, hp, atk, def, isBoss);
        }

        // =========================================================================
        // 역사 테스트 6건 (T5-26, T5-32, T5-33, T5-50, T5-55, T6-22)
        // =========================================================================

        [Test]
        public void T5_26_AreaDamageKillsEnemies_NoMidAreaReinforcement_ReinforcedEnemyNotHitByArea()
        {
            var e1 = NewEnemy("E1", hp: 4);
            var e2 = NewEnemy("E2", hp: 4);
            var e3 = NewEnemy("E3", hp: 20);
            var e4 = NewEnemy("E4", hp: 20);
            var q1 = NewEnemy("Q1", hp: 15);
            var q2 = NewEnemy("Q2", hp: 15);
            _ctx.InitializeEnemyFormation(new[] { e1, e2, e3, e4, q1, q2 });
            _ctx.StartPlayerTurn();
            var ally = SummonAlly(SlotPosition.Front, hp: 20, atk: 5);

            Assert.AreEqual(4, _ctx.TotalSpawnedNonBossEnemies);
            Assert.AreEqual(2, _ctx.EnemyReserveQueueCount);

            var batch = _ctx.ExecuteJudgment(
                new JudgmentInputRecord("AreaKillWithQueue", ally.EntityId),
                c => c.Queue.EnqueueMain(DamageGroupAction.CreateArea(ally, TeamType.Enemy, baseDamage: 10)),
                JudgmentInputKind.Player);

            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(batch).IsValid);
            Assert.IsTrue(e1.IsDead);
            Assert.IsTrue(e2.IsDead);
            Assert.AreEqual(10, e3.CurrentHP);
            Assert.AreEqual(10, e4.CurrentHP);

            // 충원된 q1·q2는 광역 도중 나오지 않아 진행 중 광역 피해를 받지 않는다 (`T5-26`, `RD05-W04`)
            Assert.IsFalse(q1.IsDead);
            Assert.IsFalse(q2.IsDead);
            Assert.AreEqual(15, q1.CurrentHP, "충원된 적은 진행 중 광역에 맞지 않는다");
            Assert.AreEqual(15, q2.CurrentHP, "충원된 적은 진행 중 광역에 맞지 않는다");
            Assert.AreEqual(SlotPosition.Front, _ctx.Field.PositionOf(q1));
            Assert.AreEqual(SlotPosition.Middle, _ctx.Field.PositionOf(q2));
            Assert.AreEqual(6, _ctx.TotalSpawnedNonBossEnemies);
            Assert.AreEqual(0, _ctx.EnemyReserveQueueCount);
            Assert.AreEqual(0, _ctx.Field.ReservedEnemySlotCount);
            Assert.IsTrue(_ctx.VerifyReinforcementInvariants(out var reason), reason);

            int lastAreaDmg = batch.Events.Last(e => e.Kind == BattleEventKind.DamageApplied).Sequence;
            int firstReinforce = batch.Events.First(e => e.Kind == BattleEventKind.UnitSummoned && e.DetailCode.StartsWith("Reinforce:")).Sequence;
            Assert.Less(lastAreaDmg, firstReinforce);
        }

        [Test]
        public void T5_32_ReservedSlotAndDeathEffectSummonOverlap_SummonBlockedOnReserved_SettlesWithRZero()
        {
            var e1 = NewEnemy("E1", hp: 5, atk: 0);
            var e2 = NewEnemy("E2", hp: 20, atk: 0);
            var e3 = NewEnemy("E3", hp: 20, atk: 0);
            var e4 = NewEnemy("E4", hp: 20, atk: 0);
            var q1 = NewEnemy("Q1", hp: 12, atk: 2);
            _ctx.InitializeEnemyFormation(new[] { e1, e2, e3, e4, q1 });
            _ctx.StartPlayerTurn();
            var ally = SummonAlly(SlotPosition.Front, hp: 20, atk: 6);

            bool summonSucceeded = true;
            int reservedDuringDeath = -1;
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, e1, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "DeathSummonOnReservedSlot", x =>
                {
                    reservedDuringDeath = x.Field.ReservedEnemySlotCount;
                    var minion = NewEnemy("S_BLOCKED", hp: 5);
                    summonSucceeded = x.TrySummonEnemy(e1, minion);
                }));

            var res = _ctx.TryAttack(ally, e1);

            Assert.IsTrue(res.Accepted);
            Assert.AreEqual(1, reservedDuringDeath, "사망 효과 시점에 비워진 칸은 충원 예약 상태여야 한다");
            Assert.IsFalse(summonSucceeded, "추가 소환은 예약된 충원 칸을 쓸 수 없다 (RD04-Q13)");
            Assert.AreSame(q1, _ctx.Field.At(TeamType.Enemy, SlotPosition.Front), "예약 칸에는 대기열 1번 적이 즉시 충원되어야 한다");
            Assert.AreEqual(0, _ctx.Field.ReservedEnemySlotCount, "정착 시 R = 0");
            Assert.AreEqual(5, _ctx.TotalSpawnedNonBossEnemies);
            Assert.AreEqual(0, _ctx.EnemyReserveQueueCount);
            Assert.IsTrue(_ctx.VerifyReinforcementInvariants(out var reason), reason);
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(res.Events).IsValid);
        }

        [Test]
        public void T5_33_NonBossEnemyBudgetCap10_MaintainsAPlusQAtMost10()
        {
            // 11마리 편성은 즉시 거부 (`RD04-Q02`·`Q10`)
            var eleven = Enumerable.Range(1, 11).Select(i => NewEnemy($"TOO_MANY_{i}")).ToArray();
            Assert.Throws<ArgumentOutOfRangeException>(() => _ctx.InitializeEnemyFormation(eleven));

            // 10마리 편성: A = 4, Q = 6 → A + Q = 10, 추가 소환 예산 = 0
            var ten = Enumerable.Range(1, 10).Select(i => NewEnemy($"E{i}", hp: 4, atk: 0)).ToArray();
            _ctx.InitializeEnemyFormation(ten);
            _ctx.StartPlayerTurn();
            var ally = SummonAlly(SlotPosition.Front, hp: 30, atk: 10);

            Assert.AreEqual(4, _ctx.TotalSpawnedNonBossEnemies);
            Assert.AreEqual(6, _ctx.EnemyReserveQueueCount);
            Assert.AreEqual(0, _ctx.RemainingEnemySummonBudget);
            Assert.IsFalse(_ctx.TryEnqueueReserveEnemy(NewEnemy("E11")), "A + Q = 10에서는 대기열 추가 불가");

            // 8마리 처치 → 대기열 6마리 모두 충원되고 빈 칸 2개가 생겨도 A = 10, Q = 0이므로 추가 소환 예산은 여전히 0
            for (int wave = 0; wave < 2; wave++)
            {
                var batch = _ctx.ExecuteJudgment(
                    new JudgmentInputRecord($"WipeFour_{wave}", ally.EntityId),
                    c => c.Queue.EnqueueMain(DamageGroupAction.CreateArea(ally, TeamType.Enemy, baseDamage: 10)),
                    JudgmentInputKind.Player);
                Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(batch).IsValid);
                Assert.LessOrEqual(_ctx.TotalSpawnedNonBossEnemies + _ctx.EnemyReserveQueueCount, 10);
                Assert.IsTrue(_ctx.VerifyReinforcementInvariants(out var reason), reason);
            }

            Assert.AreEqual(10, _ctx.TotalSpawnedNonBossEnemies, "사망해도 누적 등장 수 A는 줄지 않는다");
            Assert.AreEqual(0, _ctx.EnemyReserveQueueCount);
            Assert.AreEqual(2, _ctx.Field.OccupiedEnemySlotCount);
            Assert.AreEqual(2, _ctx.Field.FreeUnreservedEnemySlotCount, "빈 칸 2개가 남아 있음");
            Assert.AreEqual(0, _ctx.RemainingEnemySummonBudget);
            Assert.AreEqual(0, _ctx.CalculateEnemySummonAllowance(2));
            Assert.IsFalse(_ctx.TrySummonEnemy(null, NewEnemy("EXTRA_OVER_10")), "빈 칸이 있어도 A+Q=10 예산 한도로 소환 불가");
            Assert.IsFalse(_ctx.Field.PlaceEnemy(NewEnemy("PLACE_OVER_10"), null, _ctx));
            Assert.AreEqual(10, _ctx.TotalSpawnedNonBossEnemies);
        }

        [Test]
        public void T5_50_EnemyDiesByAllyCounterDuringEnemyTurn_ReinforcesInSameJu_NotInCurrentTurnActionList()
        {
            const string atkKitId = "ENE_TEST_T550_ATK";
            _ctx.EnemyKits.Add(atkKitId, new EnemyActionDef
            {
                ActionId = "BASIC_ATK",
                ActionType = "Attack",
                Value = 1.0,
                Target = "Front"
            });

            var e1 = NewEnemy("E1_DIES", hp: 5, atk: 2, def: 0, dataId: atkKitId);
            var e2 = NewEnemy("E2_ALIVE", hp: 20, atk: 2, def: 0, dataId: atkKitId);
            var e3 = NewEnemy("E3_ALIVE", hp: 20, atk: 2, def: 0, dataId: atkKitId);
            var e4 = NewEnemy("E4_ALIVE", hp: 20, atk: 2, def: 0, dataId: atkKitId);
            var q1 = NewEnemy("Q1_REINF", hp: 20, atk: 3, def: 0, dataId: atkKitId);

            _ctx.InitializeEnemyFormation(new[] { e1, e2, e3, e4, q1 });
            _ctx.StartPlayerTurn(); // Round 1: 초기 4마리 예고 확정 (SpawnRound 0 < 1)
            var ally = SummonAlly(SlotPosition.Front, hp: 50, atk: 8, def: 0);
            ally.Command = UnitCommand.Defend; // 플레이어 일괄 공격 건너뛰고 적 턴에서 반격으로 처치
            // IMP-016B / RD06-M01·M02: 예고 뒤 소환한 아군은 도발일 때만 예고 대상을 바꾼다 (이전에는 매번 앞줄 아군을 쳤다).
            ally.Statuses.Apply(StatusType.Taunt, 1, _ctx);

            var sink = new RecordingBattleEventSink();
            _ctx.EventSink = sink;

            // 라운드 1 종료 → 적 턴: E1 공격 → 아군 반격(ATK 8)으로 E1 사망 → 같은 JU에서 Q1 즉시 충원(SpawnRound = 1)
            Assert.AreEqual(BattleOutcome.None, _ctx.EndPlayerTurn());

            Assert.IsTrue(e1.IsDead);
            Assert.IsFalse(q1.IsDead);
            Assert.AreSame(q1, _ctx.Field.At(TeamType.Enemy, SlotPosition.Front), "E1이 죽은 바로 그 적 행동 JU에서 Q1이 충원되어야 한다");
            Assert.AreEqual(1, q1.SpawnRound, "라운드 1에 충원된 적의 등장 라운드는 1");
            Assert.IsFalse(_ctx.Intents.ContainsKey(q1), "같은 라운드에 충원된 적은 이번 라운드 예고·행동 목록에 없다");

            // Q1이 라운드 1 적 턴에 직접 공격하지 않았음을 사건 기록으로 증명
            var allR1Events = sink.SnapshotAllEvents();
            Assert.IsTrue(allR1Events.Any(ev => ev.Kind == BattleEventKind.UnitSummoned && ev.TargetEntityId == q1.EntityId));
            Assert.IsFalse(allR1Events.Any(ev => ev.Kind == BattleEventKind.DamageApplied && ev.ActorEntityId == q1.EntityId),
                "적 턴 도중 충원된 Q1은 이번 라운드에 행동해서는 안 된다 (T5-50)");

            // 라운드 2 시작: Q1의 SpawnRound(1) < Turn(2) → 첫 예고 확정 및 정상 행동 가능!
            _ctx.StartPlayerTurn();
            Assert.AreEqual(2, _ctx.Turn);
            Assert.IsTrue(_ctx.Intents.ContainsKey(q1), "다음 라운드(2)부터 Q1의 행동 예고가 확정되어야 한다 (T6-13)");

            var sinkR2 = new RecordingBattleEventSink();
            _ctx.EventSink = sinkR2;
            ally.Command = UnitCommand.Defend;
            Assert.AreEqual(BattleOutcome.None, _ctx.EndPlayerTurn());
            Assert.IsTrue(sinkR2.SnapshotAllEvents().Any(ev => ev.Kind == BattleEventKind.DamageApplied && ev.ActorEntityId == q1.EntityId),
                "다음 라운드에는 충원된 Q1이 정상적으로 행동해야 한다");
        }

        [TestCase(2)]
        [TestCase(3)]
        public void T5_55_Q1_AreaKillsThree_DeathEffectSummons2Or3_MatchesRD05Section10_5(int requestedSummonCount)
        {
            // RD-05 §10.5 PM-02: 최초 편성 5 (A=4, Q=1, R=0). 광역으로 E1·E2·E3 동시 사망.
            // E1 칸 예약(R=1), E2·E3 비예약(K=2). E1 사망 효과로 N=2 또는 N=3 소환 → min(N, K=2, 예산=5) = 2만 E2·E3 칸에 소환.
            // 3큐 소진 후 E1 예약 칸에 Q1 충원 → 정착 시 A=7, Q=0, R=0, 적 칸 4 점유!
            var e1 = NewEnemy("E1", hp: 4);
            var e2 = NewEnemy("E2", hp: 4);
            var e3 = NewEnemy("E3", hp: 4);
            var e4 = NewEnemy("E4", hp: 30);
            var q1 = NewEnemy("Q1", hp: 15);
            _ctx.InitializeEnemyFormation(new[] { e1, e2, e3, e4, q1 });
            _ctx.StartPlayerTurn();
            var ally = SummonAlly(SlotPosition.Front, hp: 20, atk: 5);

            int actualSummoned = -1;
            int observedR = -1;
            int observedK = -1;

            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, e1, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "E1DeathSummon", x =>
                {
                    observedR = x.Field.ReservedEnemySlotCount;
                    observedK = x.Field.FreeUnreservedEnemySlotCount;
                    var batchSummons = Enumerable.Range(1, requestedSummonCount)
                        .Select(i => NewEnemy($"SUM_{i}", hp: 8))
                        .ToArray();
                    actualSummoned = x.TrySummonEnemies(e1, batchSummons);
                }));

            var batch = _ctx.ExecuteJudgment(
                new JudgmentInputRecord("T5_55_PM02", ally.EntityId),
                c => c.Queue.EnqueueMain(DamageGroupAction.CreateArea(ally, TeamType.Enemy, baseDamage: 10)),
                JudgmentInputKind.Player);

            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(batch).IsValid);
            Assert.AreEqual(1, observedR, "R 최대값 = 1 (첫 해제 칸 E1만 예약)");
            Assert.AreEqual(2, observedK, "K = 빈 칸 3 − R 1 = 2");
            Assert.AreEqual(2, actualSummoned, "N=2 또는 N=3 모두 K=2 한도로 정확히 2마리만 소환되고 이월 없음");
            Assert.AreSame(q1, _ctx.Field.At(TeamType.Enemy, SlotPosition.Front), "예약된 E1 칸에 대기열 Q1이 충원되어야 한다");
            Assert.AreEqual(7, _ctx.TotalSpawnedNonBossEnemies, "정착 시 A = 4(초기) + 2(소환) + 1(충원) = 7");
            Assert.AreEqual(0, _ctx.EnemyReserveQueueCount, "정착 시 Q = 0");
            Assert.AreEqual(0, _ctx.Field.ReservedEnemySlotCount, "정착 시 R = 0");
            Assert.AreEqual(4, _ctx.Field.OccupiedEnemySlotCount, "정착 시 적 칸 4개 모두 점유 (E4 + 소환 2 + 충원 1)");
            Assert.IsTrue(_ctx.VerifyReinforcementInvariants(out var reason), reason);
        }

        [Test]
        public void T6_22_BossSummonFullMinionsAndNonBossSummonZeroBudget_SummonZeroActionKeepsPatternAdvances()
        {
            // (A) 보스전: 하수인 4칸 만석 시 보스 Summon → 소환 0, 행동 유지, 보스 패턴 진행; 보스는 10 예산 제외
            var bossCtx = new BattleContext(20260151)
            {
                Cards = _ctx.Cards,
                EnemyKits = _ctx.EnemyKits,
                BossPatterns = _ctx.BossPatterns,
                Player = new RuntimePlayer("PB", 60, new RuntimeDeck(new RuntimeCard[0], new BattleRandom(20260151), shuffle: false))
            };
            const string bossId = "ENE_1F_BOS_T622";
            bossCtx.BossPatterns.Add(bossId, new[]
            {
                new BossStep(1, 0, "Summon", 0, null, "EnemySlot", false, note: "GHO_001 ×1"),
                new BossStep(1, 1, "GainShield", 5, null, "Self", false)
            });

            var boss = NewEnemy("BOSS", hp: 100, atk: 5, def: 0, dataId: bossId, isBoss: true);
            bossCtx.InitializeEnemyFormation(new[]
            {
                boss,
                NewEnemy("M1", hp: 10),
                NewEnemy("M2", hp: 10),
                NewEnemy("M3", hp: 10),
                NewEnemy("M4", hp: 10)
            });
            bossCtx.StartPlayerTurn();
            Assert.AreEqual(IntentKind.Summon, bossCtx.IntentOf(boss));
            Assert.AreEqual(0, bossCtx.CalculateEnemySummonAllowance(1), "하수인 4칸 만석이면 보스 소환 허용 수 0");

            // 보스 1턴(Summon) 실행 → 소환 0, 예외 없이 완료
            Assert.AreEqual(BattleOutcome.None, bossCtx.EndPlayerTurn());
            Assert.AreEqual(4, bossCtx.Field.OccupiedEnemySlotCount);

            // 라운드 2 → 보스 패턴이 다음 단계(GainShield)로 정상 진행!
            bossCtx.StartPlayerTurn();
            Assert.AreEqual(IntentKind.Buff, bossCtx.IntentOf(boss), "소환 0이어도 보스 패턴은 다음 단계로 정상 진행해야 한다 (RD04-M06)");
            Assert.AreEqual(BattleOutcome.None, bossCtx.EndPlayerTurn());
            Assert.AreEqual(5, boss.Shield);

            // 보스전은 일반·정예 10마리 예산에서 제외: 하수인을 11마리 이상 순차 소환 가능
            for (int i = 0; i < 12; i++)
            {
                var victim = bossCtx.Enemies.First(e => !e.IsBoss && !e.IsDead);
                bossCtx.Queue.EnqueueMain(new DamageAction { Source = bossCtx.Player, Target = victim, BaseDamage = 50, IgnoreDefense = true });
                bossCtx.Queue.Process();
                Assert.IsTrue(bossCtx.TrySummonEnemy(boss, NewEnemy($"BM_{i}", hp: 5)), $"보스전 {i + 1}번째 하수인 소환은 10마리 예산에 막히지 않는다");
            }
            Assert.AreEqual(0, bossCtx.TotalSpawnedNonBossEnemies, "보스전 개체는 일반·정예 A 예산에 합산하지 않는다");

            // (B) 일반·정예 전투: A + Q = 10 (예산 0) 상태에서 정예 Summon 실행 → 소환 0, 행동 유지, 예산 불변
            var eliteCtx = new BattleContext(20260152)
            {
                Cards = _ctx.Cards,
                EnemyKits = _ctx.EnemyKits,
                Player = new RuntimePlayer("PE", 60, new RuntimeDeck(new RuntimeCard[0], new BattleRandom(20260152), shuffle: false))
            };
            var ten = Enumerable.Range(1, 10).Select(i => NewEnemy($"EL_{i}", hp: 10)).ToArray();
            eliteCtx.InitializeEnemyFormation(ten);
            eliteCtx.StartPlayerTurn();

            // 빈 칸을 1개 만들기 위해 7마리 처치 (A=10, Q=0, 빈 칸 1)
            for (int i = 0; i < 7; i++)
            {
                var target = eliteCtx.Enemies.First(e => !e.IsDead);
                eliteCtx.Queue.EnqueueMain(new DamageAction { Source = eliteCtx.Player, Target = target, BaseDamage = 50, IgnoreDefense = true });
                eliteCtx.Queue.Process();
            }
            Assert.AreEqual(10, eliteCtx.TotalSpawnedNonBossEnemies);
            Assert.AreEqual(0, eliteCtx.EnemyReserveQueueCount);
            Assert.AreEqual(1, eliteCtx.Field.FreeUnreservedEnemySlotCount);
            Assert.AreEqual(0, eliteCtx.RemainingEnemySummonBudget);

            var summoner = eliteCtx.Enemies.First(e => !e.IsDead);
            var batch = eliteCtx.ExecuteJudgment(
                new JudgmentInputRecord("EliteSummonZeroBudget", summoner.EntityId),
                c => EnemyAi.Execute(c, summoner, new EnemyActionDef { ActionType = "Summon", SpawnId = "ENE_1F_GHO_001" }));

            Assert.AreEqual(3, eliteCtx.Field.OccupiedEnemySlotCount, "예산 0이면 빈 칸이 있어도 소환 0");
            Assert.AreEqual(10, eliteCtx.TotalSpawnedNonBossEnemies);
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(batch).IsValid);
        }

        // =========================================================================
        // 추가 필수 회귀 14건 (§7 전수 검증)
        // =========================================================================

        [Test]
        public void QueueBudget_DuplicateUnitOrDeadUnitOrBossRejected_AndQueueOrderPreserved()
        {
            var e1 = NewEnemy("E1", hp: 4);
            var q1 = NewEnemy("Q1", hp: 10);
            var q2 = NewEnemy("Q2", hp: 10);
            var boss = NewEnemy("B1", hp: 100, isBoss: true);

            _ctx.InitializeEnemyFormation(new[] { e1, NewEnemy("E2"), NewEnemy("E3"), NewEnemy("E4") });
            Assert.IsTrue(_ctx.TryEnqueueReserveEnemy(q1));
            Assert.IsFalse(_ctx.TryEnqueueReserveEnemy(q1), "동일 인스턴스 중복 대기열 등록 거부");
            Assert.IsFalse(_ctx.TryEnqueueReserveEnemy(e1), "이미 배치된 개체 대기열 등록 거부");
            Assert.IsFalse(_ctx.TryEnqueueReserveEnemy(boss), "보스 개체 대기열 등록 거부");
            Assert.IsTrue(_ctx.TryEnqueueReserveEnemy(q2));
            Assert.AreEqual(2, _ctx.EnemyReserveQueueCount);

            _ctx.StartPlayerTurn();
            var ally = SummonAlly(SlotPosition.Front, hp: 30, atk: 10);

            // E1 사망 → Q1 먼저 충원
            var r1 = _ctx.TryAttack(ally, e1);
            Assert.IsTrue(r1.Accepted);
            Assert.AreSame(q1, _ctx.Field.At(TeamType.Enemy, SlotPosition.Front));
            Assert.AreEqual(1, _ctx.EnemyReserveQueueCount);

            // Q1 사망 → Q2 다음 충원, EntityId는 모두 고유
            var q1Id = q1.EntityId.Value;
            q1.CurrentHP = 4;
            ally.BonusAttacksThisTurn++;
            var r2 = _ctx.TryAttack(ally, q1);
            Assert.IsTrue(r2.Accepted);
            Assert.AreSame(q2, _ctx.Field.At(TeamType.Enemy, SlotPosition.Front));
            Assert.AreNotEqual(q1Id, q2.EntityId.Value);
            Assert.AreEqual(0, _ctx.EnemyReserveQueueCount);
            Assert.AreEqual(6, _ctx.TotalSpawnedNonBossEnemies);
        }

        [Test]
        public void SingleEnemyDeath_ReinforcesImmediatelyInSameJu_WithSlotReleasedCauseAndNoQLeak()
        {
            var e1 = NewEnemy("E1", hp: 4, atk: 0);
            var q1 = NewEnemy("Q1", hp: 12, atk: 2, dataId: "ENE_1F_NRM_001");
            _ctx.InitializeEnemyFormation(new[] { e1, NewEnemy("E2"), NewEnemy("E3"), NewEnemy("E4"), q1, NewEnemy("Q2") });
            _ctx.StartPlayerTurn();
            var ally = SummonAlly(SlotPosition.Front, hp: 20, atk: 6);

            var res = _ctx.TryAttack(ally, e1);

            Assert.IsTrue(res.Accepted);
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(res.Events).IsValid);

            var slotReleased = res.Events.Events.Single(e => e.Kind == BattleEventKind.SlotReleased && e.TargetEntityId == e1.EntityId);
            var reinforced = res.Events.Events.Single(e => e.Kind == BattleEventKind.UnitSummoned && e.TargetEntityId == q1.EntityId);

            Assert.AreEqual(slotReleased.Sequence, reinforced.CauseSequence, "충원의 원인은 그 칸을 비운 칸 해제 사건(D)이어야 한다 (RD04-R01)");
            Assert.AreEqual(slotReleased.RootSequence, reinforced.RootSequence);
            Assert.AreEqual("Reinforce:Front:ENE_1F_NRM_001", reinforced.DetailCode, "대기열 남은 수(Q)는 사건에 담지 않는다 (RD04-Q05)");
            Assert.AreEqual(1, reinforced.AfterValue, "등장 라운드 r 기록");
            Assert.IsTrue(_ctx.VerifyReinforcementInvariants(out var reason), reason);
        }

        [Test]
        public void MultipleSimultaneousDeaths_ReinforceInSlotReleaseOrder_WhenQExceedsDeaths()
        {
            var eFirst = NewEnemy("E_FIRST", hp: 4);
            var eSecond = NewEnemy("E_SECOND", hp: 4);
            var eThird = NewEnemy("E_THIRD", hp: 30);
            var eFourth = NewEnemy("E_FOURTH", hp: 30);
            // 슬롯 순서와 다르게 배치: eFirst→Back, eSecond→Front
            Assert.IsTrue(_ctx.Field.PlaceEnemy(eFirst, SlotPosition.Back, _ctx));
            Assert.IsTrue(_ctx.Field.PlaceEnemy(eSecond, SlotPosition.Front, _ctx));
            Assert.IsTrue(_ctx.Field.PlaceEnemy(eThird, SlotPosition.Middle, _ctx));
            Assert.IsTrue(_ctx.Field.PlaceEnemy(eFourth, SlotPosition.Extra1, _ctx));

            var q1 = NewEnemy("Q1", hp: 10);
            var q2 = NewEnemy("Q2", hp: 10);
            var q3 = NewEnemy("Q3", hp: 10);
            Assert.AreEqual(3, _ctx.EnqueueReserveEnemies(new[] { q1, q2, q3 }));
            _ctx.StartPlayerTurn();
            var ally = SummonAlly(SlotPosition.Front, hp: 20, atk: 5);

            var batch = _ctx.ExecuteJudgment(
                new JudgmentInputRecord("Simultaneous2DeathsQ3", ally.EntityId),
                c => c.Queue.EnqueueMain(DamageGroupAction.CreateArea(ally, TeamType.Enemy, baseDamage: 10)),
                JudgmentInputKind.Player);

            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(batch).IsValid);
            // 해제 순서(Back → Front)대로 Q1 → Back, Q2 → Front 배정 (`RD04-Q08`, `RD05-F03`)
            Assert.AreSame(q1, _ctx.Field.At(TeamType.Enemy, SlotPosition.Back));
            Assert.AreSame(q2, _ctx.Field.At(TeamType.Enemy, SlotPosition.Front));
            Assert.AreEqual(1, _ctx.EnemyReserveQueueCount);
            Assert.AreEqual(0, _ctx.Field.ReservedEnemySlotCount);
            Assert.AreEqual(4, _ctx.Field.OccupiedEnemySlotCount);
            Assert.IsTrue(_ctx.VerifyReinforcementInvariants(out var reason), reason);
        }

        [Test]
        public void AllFourEnemiesWipedWithQ3_ReinforcesThree_NoPrematureVictory_ThenVictoryAfterAllCleared()
        {
            // RD-04 §6.4 #6~#7: 전장 4 + Q = 3 → 4마리 전멸 → 3마리 충원, 승리 아님 → 남은 3마리 전멸 후 승리!
            var seven = Enumerable.Range(1, 7).Select(i => NewEnemy($"E{i}", hp: 4)).ToArray();
            _ctx.InitializeEnemyFormation(seven);
            _ctx.StartPlayerTurn();
            var ally = SummonAlly(SlotPosition.Front, hp: 20, atk: 5);

            var b1 = _ctx.ExecuteJudgment(
                new JudgmentInputRecord("WipeFirstFour", ally.EntityId),
                c => c.Queue.EnqueueMain(DamageGroupAction.CreateArea(ally, TeamType.Enemy, baseDamage: 10)),
                JudgmentInputKind.Player);

            Assert.AreEqual(JudgmentResultCode.Ok, b1.ResultCode, "대기열이 남아 충원되었으므로 조기 승리하면 안 된다");
            Assert.AreEqual(BattleOutcome.None, _ctx.Outcome);
            Assert.AreEqual(3, _ctx.LivingEnemyCount);
            Assert.AreEqual(3, _ctx.Field.OccupiedEnemySlotCount);
            Assert.AreEqual(0, _ctx.EnemyReserveQueueCount);
            Assert.AreEqual(0, _ctx.Field.ReservedEnemySlotCount);
            Assert.AreEqual(7, _ctx.TotalSpawnedNonBossEnemies);
            Assert.IsTrue(_ctx.VerifyReinforcementInvariants(out var r1), r1);

            var b2 = _ctx.ExecuteJudgment(
                new JudgmentInputRecord("WipeRemainingThree", ally.EntityId),
                c => c.Queue.EnqueueMain(DamageGroupAction.CreateArea(ally, TeamType.Enemy, baseDamage: 10)),
                JudgmentInputKind.Player);

            Assert.AreEqual(JudgmentResultCode.BattleEndedVictory, b2.ResultCode);
            Assert.AreEqual(BattleOutcome.Victory, _ctx.Outcome);
            Assert.AreEqual(0, _ctx.LivingEnemyCount);
            Assert.AreEqual(0, _ctx.EnemyReserveQueueCount);
            Assert.AreEqual(0, _ctx.Field.ReservedEnemySlotCount);
            Assert.AreEqual(7, _ctx.TotalSpawnedNonBossEnemies);
            Assert.IsTrue(_ctx.VerifyReinforcementInvariants(out var r2), r2);
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(b2).IsValid);
        }

        [Test]
        public void Order_KillThenDeathThenOther_ThenReinforcement_ThenSpawnEffect()
        {
            var e1 = NewEnemy("E1", hp: 4, atk: 0);
            var q1 = NewEnemy("Q1", hp: 12, atk: 2);
            _ctx.InitializeEnemyFormation(new[] { e1, NewEnemy("E2"), NewEnemy("E3"), NewEnemy("E4"), q1 });
            _ctx.StartPlayerTurn();
            var ally = SummonAlly(SlotPosition.Front, hp: 20, atk: 6);
            var order = new List<string>();

            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Kill, ally, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "KillStep", _ => order.Add("kill")));
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, e1, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "DeathStep", _ => order.Add("death")));
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Other, ally, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "OtherStep", _ => order.Add("other")));
            _ctx.Triggers.Register(TriggerEventKind.EnemySpawned, TriggerEffectClass.Other, null, (c, info) =>
                ReferenceEquals(info.Subject, q1) && info.IsReinforcement
                    ? new EffectAction(BattleActionType.Trigger, "SpawnEffectStep", _ => order.Add("spawn_effect"))
                    : null);

            var res = _ctx.TryAttack(ally, e1);

            Assert.IsTrue(res.Accepted);
            CollectionAssert.AreEqual(new[] { "kill", "death", "other", "spawn_effect" }, order);

            var evs = res.Events.Events;
            int seqOther = evs.Single(e => e.Kind == BattleEventKind.ActionExecuted && e.DetailCode == "OtherStep").Sequence;
            int seqReinforce = evs.Single(e => e.Kind == BattleEventKind.UnitSummoned && e.TargetEntityId == q1.EntityId).Sequence;
            int seqSpawnFx = evs.Single(e => e.Kind == BattleEventKind.ActionExecuted && e.DetailCode == "SpawnEffectStep").Sequence;

            Assert.Less(seqOther, seqReinforce, "충원은 Kill·Death·Other 트리거가 모두 끝난 뒤에 실행되어야 한다");
            Assert.Less(seqReinforce, seqSpawnFx, "등장 효과는 충원 배치 직후 실행되어야 한다");
            Assert.AreEqual(seqReinforce, evs.Single(e => e.Sequence == seqSpawnFx).CauseSequence);
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(res.Events).IsValid);
        }

        [Test]
        public void DerivedMainBeforeReinforcement_WaitsUntilAllThreeQueuesEmpty()
        {
            // RD05-F10·F11: 사망 트리거가 파생 Main 행동(E2 공격)을 등록 → 파생 Main 완료 뒤 예약 칸 2개 일괄 충원!
            var e1 = NewEnemy("E1", hp: 4, atk: 0);
            var e2 = NewEnemy("E2", hp: 4, atk: 0);
            var q1 = NewEnemy("Q1", hp: 10);
            var q2 = NewEnemy("Q2", hp: 10);
            _ctx.InitializeEnemyFormation(new[] { e1, e2, NewEnemy("E3"), NewEnemy("E4"), q1, q2 });
            _ctx.StartPlayerTurn();
            var ally = SummonAlly(SlotPosition.Front, hp: 20, atk: 6);

            int reservedWhenDerivedMainRuns = -1;
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, e1, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "SpawnDerivedMainHitE2", x =>
                {
                    x.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "CheckBeforeHitE2", y =>
                    {
                        reservedWhenDerivedMainRuns = y.Field.ReservedEnemySlotCount;
                        Assert.IsNull(y.Field.At(TeamType.Enemy, SlotPosition.Front), "파생 Main 실행 전에는 아직 충원되면 안 된다 (RD05-F11)");
                    }));
                    x.Queue.EnqueueMain(new DamageAction
                    {
                        Source = ally,
                        Target = e2,
                        BaseDamage = 10,
                        EventSource = BattleEventSource.Trigger
                    });
                }));

            var res = _ctx.TryAttack(ally, e1);

            Assert.IsTrue(res.Accepted);
            Assert.AreEqual(1, reservedWhenDerivedMainRuns);
            Assert.IsTrue(e1.IsDead);
            Assert.IsTrue(e2.IsDead);
            Assert.AreSame(q1, _ctx.Field.At(TeamType.Enemy, SlotPosition.Front));
            Assert.AreSame(q2, _ctx.Field.At(TeamType.Enemy, SlotPosition.Middle));
            Assert.AreEqual(0, _ctx.Field.ReservedEnemySlotCount);
            Assert.IsTrue(_ctx.VerifyReinforcementInvariants(out var reason), reason);
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(res.Events).IsValid);
        }

        [Test]
        public void ReinforcementSpawnEffect_CausesAdditionalDeath_AndChainsReinforcementInSameJu()
        {
            var e1 = NewEnemy("E1", hp: 4, atk: 0);
            var e2 = NewEnemy("E2", hp: 4, atk: 0);
            var q1 = NewEnemy("Q1", hp: 10, atk: 2);
            var q2 = NewEnemy("Q2", hp: 10, atk: 2);
            _ctx.InitializeEnemyFormation(new[] { e1, e2, NewEnemy("E3"), NewEnemy("E4"), q1, q2 });
            _ctx.StartPlayerTurn();
            var ally = SummonAlly(SlotPosition.Front, hp: 20, atk: 6);

            // Q1의 등장 효과가 E2를 처치 → 같은 JU 안에서 Q2가 연쇄 충원!
            _ctx.Triggers.Register(TriggerEventKind.EnemySpawned, TriggerEffectClass.Other, null, (c, info) =>
                ReferenceEquals(info.Subject, q1)
                    ? new DamageAction
                    {
                        Source = q1,
                        Target = e2,
                        BaseDamage = 10,
                        IsStatusTick = true,
                        EventSource = BattleEventSource.Trigger
                    }
                    : null);

            var res = _ctx.TryAttack(ally, e1);

            Assert.IsTrue(res.Accepted);
            Assert.IsTrue(e1.IsDead);
            Assert.IsTrue(e2.IsDead);
            Assert.AreSame(q1, _ctx.Field.At(TeamType.Enemy, SlotPosition.Front));
            Assert.AreSame(q2, _ctx.Field.At(TeamType.Enemy, SlotPosition.Middle));
            Assert.AreEqual(0, _ctx.EnemyReserveQueueCount);
            Assert.AreEqual(0, _ctx.Field.ReservedEnemySlotCount);
            Assert.AreEqual(6, _ctx.TotalSpawnedNonBossEnemies);
            Assert.IsTrue(_ctx.VerifyReinforcementInvariants(out var reason), reason);
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(res.Events).IsValid);
        }

        [Test]
        public void ReinforcedEnemy_CannotActSameRound_CanCounterSameRound_ActsNextRound()
        {
            const string atkKitId = "ENE_TEST_R1_BLOCK";
            _ctx.EnemyKits.Add(atkKitId, new EnemyActionDef { ActionId = "ATK", ActionType = "Attack", Value = 1.0, Target = "Front" });

            var e1 = NewEnemy("E1", hp: 4, atk: 0, dataId: atkKitId);
            var q1 = NewEnemy("Q1", hp: 20, atk: 4, dataId: atkKitId);
            _ctx.InitializeEnemyFormation(new[] { e1, NewEnemy("E2", hp: 30, atk: 0), NewEnemy("E3", hp: 30, atk: 0), NewEnemy("E4", hp: 30, atk: 0), q1 });
            _ctx.StartPlayerTurn(); // Round 1
            var ally1 = SummonAlly(SlotPosition.Front, hp: 30, atk: 6, id: "A1");
            var ally2 = SummonAlly(SlotPosition.Middle, hp: 30, atk: 5, id: "A2");

            // 라운드 1 플레이어 턴: ally1이 E1 처치 → Q1 즉시 충원(SpawnRound = 1)
            Assert.IsTrue(_ctx.TryAttack(ally1, e1).Accepted);
            Assert.AreSame(q1, _ctx.Field.At(TeamType.Enemy, SlotPosition.Front));
            Assert.AreEqual(1, q1.SpawnRound);

            // 같은 라운드 1에 ally2가 Q1을 직접 공격 → 반격 자격은 유지되어 ally2가 반격 피해(4)를 받는다 (`RD05-C02`)
            Assert.IsTrue(_ctx.TryAttack(ally2, q1).Accepted);
            Assert.AreEqual(26, ally2.CurrentHP, "충원된 적도 같은 라운드 직접 공격에 대한 공식 반격은 정상 발동해야 한다");

            // 같은 라운드 1 적 턴: Q1은 SpawnRound(1) == Turn(1)이므로 일반 행동 금지!
            var sinkR1 = new RecordingBattleEventSink();
            _ctx.EventSink = sinkR1;
            Assert.AreEqual(BattleOutcome.None, _ctx.EndPlayerTurn());
            Assert.IsFalse(sinkR1.SnapshotAllEvents().Any(ev => ev.Kind == BattleEventKind.DamageApplied && ev.ActorEntityId == q1.EntityId),
                "등장 라운드에는 Q1이 일반 행동을 하지 않는다");

            // 라운드 2: Q1 정상 예고 및 행동!
            _ctx.StartPlayerTurn();
            Assert.IsTrue(_ctx.Intents.ContainsKey(q1));
            var sinkR2 = new RecordingBattleEventSink();
            _ctx.EventSink = sinkR2;
            ally1.Command = UnitCommand.Defend;
            ally2.Command = UnitCommand.Defend;
            Assert.AreEqual(BattleOutcome.None, _ctx.EndPlayerTurn());
            Assert.IsTrue(sinkR2.SnapshotAllEvents().Any(ev => ev.Kind == BattleEventKind.DamageApplied && ev.ActorEntityId == q1.EntityId));
        }

        [Test]
        public void PlayerLethalDamageAndEnemyDeathWithQueue_FinishesReinforcementThenConfirmsDefeat()
        {
            // RD05-V04 / V06 (U05-9 A): 플레이어와 적이 같은 묶음에서 사망해도 연쇄 충원(R=0) 완료 후 ④에서 패배 확정
            var e1 = NewEnemy("E1", hp: 4);
            var q1 = NewEnemy("Q1", hp: 10);
            _ctx.InitializeEnemyFormation(new[] { e1, NewEnemy("E2"), NewEnemy("E3"), NewEnemy("E4"), q1 });
            _ctx.StartPlayerTurn();
            _ctx.Player.CurrentHP = 3;

            var hits = new[]
            {
                new DamageGroupHit { Source = _ctx.Player, Target = e1, BaseDamage = 10, IsArea = true, EventSource = BattleEventSource.Area },
                new DamageGroupHit { Source = e1, Target = _ctx.Player, BaseDamage = 10, IsArea = true, EventSource = BattleEventSource.Area }
            };

            var batch = _ctx.ExecuteJudgment(
                new JudgmentInputRecord("MutualPlayerAndEnemyWithQueue", _ctx.Player.EntityId),
                c => c.Queue.EnqueueMain(new DamageGroupAction(hits)),
                JudgmentInputKind.Player);

            Assert.AreEqual(JudgmentResultCode.BattleEndedDefeat, batch.ResultCode);
            Assert.AreEqual(BattleOutcome.Defeat, _ctx.Outcome);
            Assert.AreEqual(0, _ctx.Field.ReservedEnemySlotCount, "U05-9 A: 연쇄 충원까지 마쳐 R = 0");
            Assert.AreSame(q1, _ctx.Field.At(TeamType.Enemy, SlotPosition.Front));
            Assert.AreEqual(5, _ctx.TotalSpawnedNonBossEnemies);
            Assert.AreEqual(0, _ctx.EnemyReserveQueueCount);
            Assert.IsTrue(_ctx.VerifyReinforcementInvariants(out var failure), failure);
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(batch).IsValid);
        }

        [Test]
        public void EncounterFactory_RealProductPath_SpawnsInitial4AndQueuesRemainder_AndSpawnFormationWorks()
        {
            // 1) EncounterFactory.SpawnFormation 실제 제품 진입점으로 6마리 편성
            EncounterFactory.SpawnFormation(
                _ctx,
                new[] { ("ENE_1F_GHO_001", 6) },
                stageIndex: 0,
                bossFight: false);

            Assert.AreEqual(4, _ctx.Field.OccupiedEnemySlotCount);
            Assert.AreEqual(4, _ctx.TotalSpawnedNonBossEnemies);
            Assert.AreEqual(2, _ctx.EnemyReserveQueueCount);
            Assert.AreEqual(4, _ctx.RemainingEnemySummonBudget);

            _ctx.StartPlayerTurn();
            var ally = SummonAlly(SlotPosition.Front, hp: 30, atk: 50);
            var firstEnemy = _ctx.Enemies[0];

            var res = _ctx.TryAttack(ally, firstEnemy);
            Assert.IsTrue(res.Accepted);
            Assert.IsTrue(firstEnemy.IsDead);
            Assert.AreEqual(4, _ctx.Field.OccupiedEnemySlotCount, "실제 EncounterFactory 편성에서도 사망 즉시 충원 작동");
            Assert.AreEqual(5, _ctx.TotalSpawnedNonBossEnemies);
            Assert.AreEqual(1, _ctx.EnemyReserveQueueCount);
            Assert.AreEqual(0, _ctx.Field.ReservedEnemySlotCount);
            Assert.IsTrue(_ctx.VerifyReinforcementInvariants(out var reason), reason);

            // 2) EncounterFactory.Spawn에 Wave1 5마리 편성이 들어올 때도 4 배치 + 1 대기열로 연결
            var ctx2 = new BattleContext(20260153)
            {
                Cards = _ctx.Cards,
                EnemyKits = _ctx.EnemyKits,
                Player = new RuntimePlayer("P2", 40, new RuntimeDeck(new RuntimeCard[0], new BattleRandom(20260153), shuffle: false))
            };
            var enc = new Encounter
            {
                Floor = 1,
                Node = 1,
                NodeType = "Battle",
                Variant = "A",
                Waves = new SortedDictionary<int, List<(string id, int count)>> { [1] = new List<(string id, int count)> { ("ENE_1F_GHO_001", 5) } }
            };
            EncounterFactory.Spawn(ctx2, enc, includeWave2: false, stageIndex: 0);
            Assert.AreEqual(4, ctx2.Field.OccupiedEnemySlotCount);
            Assert.AreEqual(1, ctx2.EnemyReserveQueueCount);
            Assert.AreEqual(4, ctx2.TotalSpawnedNonBossEnemies);
        }

        [Test]
        public void ZeroQueueBattle_ExistingDeathBehaviorPreserved_AndNoReservationsCreated()
        {
            var e1 = NewEnemy("E1", hp: 4);
            var e2 = NewEnemy("E2", hp: 20);
            _ctx.InitializeEnemyFormation(new[] { e1, e2 });
            _ctx.StartPlayerTurn();
            var ally = SummonAlly(SlotPosition.Front, hp: 20, atk: 10);

            var r1 = _ctx.TryAttack(ally, e1);
            Assert.IsTrue(r1.Accepted);
            Assert.AreEqual(0, _ctx.Field.ReservedEnemySlotCount);
            Assert.AreEqual(1, _ctx.Field.OccupiedEnemySlotCount);
            Assert.IsNull(_ctx.Field.At(TeamType.Enemy, SlotPosition.Front));
            Assert.IsTrue(_ctx.VerifyReinforcementInvariants(out var reason), reason);
        }

        [Test]
        public void SessionCloseAndNewSession_ClearsReserveQueueAndReservations_NoCrossSessionLeak()
        {
            var e1 = NewEnemy("E1", hp: 10);
            var q1 = NewEnemy("Q1", hp: 10);
            _ctx.InitializeEnemyFormation(new[] { e1, NewEnemy("E2"), NewEnemy("E3"), NewEnemy("E4"), q1 });
            Assert.AreEqual(1, _ctx.EnemyReserveQueueCount);

            _ctx.CloseSession();
            Assert.AreEqual(0, _ctx.EnemyReserveQueueCount);
            Assert.AreEqual(0, _ctx.PendingReserveEnemyCount);
            Assert.AreEqual(0, _ctx.Field.ReservedEnemySlotCount);

            // 새 세션은 독립된 빈 대기열과 예산으로 시작
            var next = new BattleContext(20260154)
            {
                Cards = _ctx.Cards,
                EnemyKits = _ctx.EnemyKits,
                Player = new RuntimePlayer("PN", 40, new RuntimeDeck(new RuntimeCard[0], new BattleRandom(20260154), shuffle: false))
            };
            Assert.AreEqual(0, next.TotalSpawnedNonBossEnemies);
            Assert.AreEqual(0, next.EnemyReserveQueueCount);
            Assert.AreEqual(10, next.RemainingEnemySummonBudget);
        }

        [Test]
        public void InfiniteReinforcementSpawnChain_TriggersEmergencyCleanupWithinBudget()
        {
            var e1 = NewEnemy("E1", hp: 4, atk: 0);
            var q1 = NewEnemy("Q1", hp: 10, atk: 0);
            _ctx.InitializeEnemyFormation(new[] { e1, NewEnemy("E2"), NewEnemy("E3"), NewEnemy("E4"), q1 });
            _ctx.StartPlayerTurn();
            var ally = SummonAlly(SlotPosition.Front, hp: 20, atk: 6);

            void EndlessSpawnTrigger(BattleContext c)
            {
                c.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "SpawnChainLoop", EndlessSpawnTrigger));
            }
            _ctx.Triggers.Register(TriggerEventKind.EnemySpawned, TriggerEffectClass.Other, null, (c, info) =>
                info.IsReinforcement
                    ? new EffectAction(BattleActionType.Trigger, "StartEndlessSpawnChain", EndlessSpawnTrigger)
                    : null);

            var res = _ctx.TryAttack(ally, e1);

            Assert.IsTrue(res.Accepted);
            Assert.IsTrue(_ctx.Queue.EmergencyStopped, "충원 등장 효과 무한 연쇄 시 비상 중단 안전 상한이 작동해야 한다");
            Assert.AreEqual(JudgmentResultCode.EmergencyStopped, res.Events.ResultCode);
            Assert.AreEqual(BattleOutcome.EmergencyStopped, _ctx.Outcome);
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(res.Events).IsValid);
        }

        [Test]
        public void ReadOnlyCallbackAndEndedSession_RejectsReserveQueueAndFormationMutations()
        {
            var e1 = NewEnemy("E1", hp: 10);
            _ctx.InitializeEnemyFormation(new[] { e1 });
            _ctx.StartPlayerTurn();

            bool threwInSink = false;
            _ctx.EventSink = new CallbackSink(_ =>
            {
                try
                {
                    _ctx.TryEnqueueReserveEnemy(NewEnemy("IN_SINK"));
                }
                catch (InvalidOperationException)
                {
                    threwInSink = true;
                }
            });

            _ctx.ExecuteJudgment(new JudgmentInputRecord("NoopForSink"), _ => { });
            Assert.IsTrue(threwInSink, "EventSink 전달 중 대기열 변경 시도는 거부되어야 한다");

            _ctx.CloseSession();
            Assert.Throws<InvalidOperationException>(() => _ctx.TryEnqueueReserveEnemy(NewEnemy("AFTER_CLOSE")));
            Assert.Throws<InvalidOperationException>(() => _ctx.InitializeEnemyFormation(new[] { NewEnemy("AFTER_CLOSE_2") }));
        }

        private sealed class CallbackSink : IBattleEventSink
        {
            private readonly Action<JudgmentEventBatch> _onSettled;
            public CallbackSink(Action<JudgmentEventBatch> onSettled) => _onSettled = onSettled;
            public void OnJudgmentSettled(JudgmentEventBatch batch) => _onSettled(batch);
        }
    }
}
