using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-002 결정적 RNG 기반 계약 검증 (`RD-01` §7, `RD-02` §6~7, `RD-19` §6 `SAVE-P1`, `RD-21` §20~21 `T21-16`).
    /// 신규 RngStreams 모듈과 기존 Core 실제 호출 경로(BattleContext·RuntimeDeck·BattleScreenSession·RewardFlow)를 함께 검증한다.
    /// </summary>
    [Category("Stage1")]
    public class DeterministicRngTests
    {
        private static GameDataLoadResult Data => StageOneBattleSim.Loaded();

        private static RunState NewNecRun(long seed, bool stage1 = true)
        {
            return RunFlow.NewRun("RUN-RNG", seed, "NEC", 80, StageOneBattleSim.NecStartDeck,
                new[] { "REL_BLOOD_CHALICE" }, tutorialEnabled: false,
                mode: stage1 ? RunMode.TwoFloors : RunMode.FiveFloors);
        }

        [Test]
        public void StreamSeed_PreservesLegacyBattleAndRewardFormulas()
        {
            long[] runSeeds = { 0L, 1L, 42L, 1000L, -123456789L, long.MaxValue, long.MinValue };
            foreach (long runSeed in runSeeds)
            {
                for (int floor = 1; floor <= 5; floor++)
                {
                    for (int stage = 0; stage < 9; stage++)
                    {
                        int nodeSeed = Seeds.NodeSeed(runSeed, floor, stage);
                        Assert.AreEqual(nodeSeed, Seeds.StreamSeed(runSeed, RngStreamKind.Battle, floor, stage));
                        Assert.AreEqual(Seeds.RewardSeed(nodeSeed), Seeds.StreamSeed(runSeed, RngStreamKind.Reward, floor, stage));
                    }
                }
            }
        }

        [Test]
        public void ConsumedCount_TracksExactStepUnitAndBoundaryConditions()
        {
            var rng = new BattleRandom(42);
            Assert.AreEqual(0L, rng.ConsumedCount);

            var initial = rng.CaptureState();
            Assert.AreEqual(0L, rng.ConsumedCount, "CaptureState는 난수를 소비하지 않는다");
            Assert.AreEqual(initial, rng.CaptureState());

            // Chance(p <= 0) / Chance(p >= 1)는 PRNG 전진 없음
            Assert.IsFalse(rng.Chance(0.0));
            Assert.IsFalse(rng.Chance(-0.25));
            Assert.IsTrue(rng.Chance(1.0));
            Assert.IsTrue(rng.Chance(1.5));
            Assert.AreEqual(0L, rng.ConsumedCount);

            // 잘못된 범위 예외 시 소비 없음
            Assert.Throws<ArgumentOutOfRangeException>(() => rng.Next(5, 5));
            Assert.Throws<ArgumentOutOfRangeException>(() => rng.Next(5, 3));
            Assert.AreEqual(0L, rng.ConsumedCount);

            // NextUInt 1회 → +1
            uint first = rng.NextUInt();
            Assert.AreEqual(1776835114u, first);
            Assert.AreEqual(1L, rng.ConsumedCount);

            // NextFloat 1회 → +1
            float f = rng.NextFloat();
            Assert.That(f, Is.GreaterThanOrEqualTo(0f).And.LessThan(1f));
            Assert.AreEqual(2L, rng.ConsumedCount);

            // Chance(0 < p < 1) 1회 → +1
            rng.Chance(0.5);
            Assert.AreEqual(3L, rng.ConsumedCount);

            // 2의 거듭제곱 범위(거부 표본 0회) → +1
            int v = rng.Next(-10, -2);
            Assert.That(v, Is.InRange(-10, -3));
            Assert.AreEqual(4L, rng.ConsumedCount);

            // 단일 값 범위 [k, k+1) → 항상 k, 1단계 소비
            Assert.AreEqual(7, rng.Next(7, 8));
            Assert.AreEqual(5L, rng.ConsumedCount);
        }

        [Test]
        public void PurposeStreams_AreIsolatedAndDeterministicAcrossSameSeed()
        {
            var streamsA = new RngStreams(20261206L);
            var streamsB = new RngStreams(20261206L);

            var keys = new[]
            {
                RngStreamKey.ForBattle(1, 0),
                RngStreamKey.ForReward(1, 0),
                RngStreamKey.ForMap(1),
                RngStreamKey.ForEvent(1, 2),
                RngStreamKey.ForShop(2, 5, refreshCount: 0),
                RngStreamKey.ForShop(2, 5, refreshCount: 1),
                RngStreamKey.ForNodeBuff(1, 2, salt: 0),
                RngStreamKey.ForNodeBuff(1, 2, salt: 1)
            };

            // 서로 다른 용도·salt는 서로 다른 파생 시드를 가진다
            var distinctSeeds = keys.Select(k => streamsA.SeedFor(k)).Distinct().Count();
            Assert.AreEqual(keys.Length, distinctSeeds);

            // A에서는 Battle 스트림을 먼저 50회 소비하고, B에서는 소비하지 않은 뒤 나머지 스트림 비교
            var battleA = streamsA.Get(RngStreamKey.ForBattle(1, 0));
            for (int i = 0; i < 50; i++) battleA.NextUInt();
            Assert.AreEqual(50L, streamsA.ConsumedCountOf(RngStreamKey.ForBattle(1, 0)));
            Assert.AreEqual(0L, streamsA.ConsumedCountOf(RngStreamKey.ForReward(1, 0)));

            foreach (var key in keys.Skip(1))
            {
                var ra = streamsA.Get(key);
                var rb = streamsB.Get(key);
                for (int i = 0; i < 20; i++)
                {
                    Assert.AreEqual(ra.NextUInt(), rb.NextUInt(), $"stream {key}, step {i}");
                }
                Assert.AreEqual(20L, streamsA.ConsumedCountOf(key));
                Assert.AreEqual(20L, streamsB.ConsumedCountOf(key));
            }
        }

        [Test]
        public void RngStreams_QueriesDoNotConsumeOrMaterializeUnusedStreams()
        {
            var streams = new RngStreams(98765L);
            var battleKey = RngStreamKey.ForBattle(1, 0);
            var rewardKey = RngStreamKey.ForReward(1, 0);

            int seed = streams.SeedFor(battleKey);
            Assert.AreEqual(Seeds.NodeSeed(98765L, 1, 0), seed);
            Assert.IsFalse(streams.HasStream(battleKey));
            Assert.AreEqual(0L, streams.ConsumedCountOf(battleKey));
            Assert.AreEqual(0L, streams.TotalConsumedCount);
            Assert.IsFalse(streams.TryCaptureState(battleKey, out _));
            Assert.AreEqual(0, streams.CaptureActiveStates().Count);

            // 역순 접근 후에도 CaptureActiveStates는 결정적 키 순서를 유지한다 (`RD01-D05`)
            streams.Get(rewardKey).NextUInt();
            streams.Get(battleKey).NextUInt();
            streams.Get(battleKey).NextUInt();

            var active = streams.CaptureActiveStates();
            Assert.AreEqual(2, active.Count);
            Assert.AreEqual(battleKey, active[0].Key);
            Assert.AreEqual(rewardKey, active[1].Key);
            Assert.AreEqual(2L, active[0].Value.ConsumedCount);
            Assert.AreEqual(1L, active[1].Value.ConsumedCount);
            Assert.AreEqual(3L, streams.TotalConsumedCount);

            // 반복 조회해도 소비 계수 변화 없음
            Assert.IsTrue(streams.TryCaptureState(battleKey, out var stateBefore));
            Assert.IsTrue(streams.TryCaptureState(battleKey, out var stateAfter));
            Assert.AreEqual(stateBefore, stateAfter);
            Assert.AreEqual(3L, streams.TotalConsumedCount);
        }

        [Test]
        public void StateRestoreCompatibility_ReproducesSequenceAndRejectsInvalidStates()
        {
            var streams = new RngStreams(7777L);
            var key = RngStreamKey.ForNodeBuff(2, 4, salt: 1);
            var live = streams.Get(key);
            for (int i = 0; i < 15; i++) live.NextUInt();

            Assert.IsTrue(streams.TryCaptureState(key, out var savedState));
            Assert.AreEqual(15L, savedState.ConsumedCount);

            // 복원 자체는 난수를 소비하지 않으며 이후 수열이 정확히 이어진다 (`RD-19` `SAVE-P1`)
            var restoredStreams = new RngStreams(7777L);
            restoredStreams.RestoreStream(key, savedState);
            Assert.AreEqual(15L, restoredStreams.ConsumedCountOf(key));

            var restored = restoredStreams.Get(key);
            for (int i = 0; i < 50; i++)
            {
                Assert.AreEqual(live.NextUInt(), restored.NextUInt(), "restored step " + i);
            }
            Assert.AreEqual(live.ConsumedCount, restored.ConsumedCount);

            // 0 상태·음수 소비·시드 불일치 거부
            var allZero = new RngStreamState(savedState.Seed, 0, 0, 0, 0, 0);
            Assert.IsFalse(allZero.IsValid);
            Assert.Throws<ArgumentException>(() => BattleRandom.FromState(allZero));
            Assert.Throws<ArgumentException>(() => restoredStreams.RestoreStream(key, allZero));

            var negativeCount = new RngStreamState(savedState.Seed, savedState.S0, savedState.S1, savedState.S2, savedState.S3, -1);
            Assert.IsFalse(negativeCount.IsValid);
            Assert.Throws<ArgumentException>(() => BattleRandom.FromState(negativeCount));

            var wrongSeed = new RngStreamState(savedState.Seed + 1, savedState.S0, savedState.S1, savedState.S2, savedState.S3, savedState.ConsumedCount);
            Assert.Throws<ArgumentException>(() => restoredStreams.RestoreStream(key, wrongSeed));

            // 스트림 리셋 시 초기 시드 수열 재현
            Assert.IsTrue(restoredStreams.ResetStream(key));
            Assert.AreEqual(0L, restoredStreams.ConsumedCountOf(key));
            var fresh = restoredStreams.Get(key);
            var expectedFresh = new RngStreams(7777L).CreateDetached(key);
            for (int i = 0; i < 10; i++)
            {
                Assert.AreEqual(expectedFresh.NextUInt(), fresh.NextUInt());
            }
        }

        [Test]
        public void StreamKeyAndSeed_RejectInvalidArguments()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new RngStreamKey((RngStreamKind)99));
            Assert.Throws<ArgumentOutOfRangeException>(() => new RngStreamKey(RngStreamKind.Battle, floor: -1));
            Assert.Throws<ArgumentOutOfRangeException>(() => new RngStreamKey(RngStreamKind.Battle, floor: 1, stageIndex: -1));
            Assert.Throws<ArgumentOutOfRangeException>(() => new RngStreamKey(RngStreamKind.Shop, floor: 1, stageIndex: 0, salt: -1));
            Assert.Throws<ArgumentOutOfRangeException>(() => Seeds.StreamSeed(1L, (RngStreamKind)99));
        }

        [Test]
        public void RealCorePath_BattleQueriesPreviewsAndInvalidInputs_ConsumeZeroRng()
        {
            var run = NewNecRun(seed: 12345L);
            var session = BattleScreenSession.Start(run, Data);
            var ctx = session.Context;

            // 전투 시작(편성 추첨 + 덱 셔플)에서 실제로 난수가 소비되었는지 확인
            Assert.Greater(ctx.Random.ConsumedCount, 0L, "실제 전투 시작 경로에서 난수가 소비되어야 한다");

            var stateBefore = ctx.Random.CaptureState();
            long consumedBefore = ctx.Random.ConsumedCount;

            // 1) 조회·미리보기·화면 스냅숏·시간 진행 (`RD01-J09`, `RD01-D02`, `RD01-D08`)
            for (int i = 0; i < 5; i++)
            {
                var snap = session.Capture();
                Assert.IsNotNull(snap);
                foreach (BattleScreenInput input in Enum.GetValues(typeof(BattleScreenInput)))
                {
                    session.Allows(input);
                }
                foreach (var card in ctx.Player.Deck.Hand)
                {
                    session.CardChoices(card.InstanceId);
                }
                if (ctx.Player.Deck.Hand.Count >= 2)
                {
                    session.PreviewFusion(ctx.Player.Deck.Hand[0].InstanceId, ctx.Player.Deck.Hand[1].InstanceId);
                }
                session.SacrificeGain("NON_EXISTENT");
                session.AdvanceTipClock(1.5f);
                ctx.Targetable(TeamType.Player);
                ctx.Targetable(TeamType.Enemy);
                foreach (var enemy in ctx.Enemies)
                {
                    ctx.IntentOf(enemy);
                    ctx.BossPhaseOf(enemy);
                }
                ctx.EvaluateOutcome();
                _ = ctx.LivingEnemyCount;
                ctx.CanReviveAlly(null);
            }

            Assert.AreEqual(consumedBefore, ctx.Random.ConsumedCount, "조회·미리보기·스냅숏에서 난수가 소비되면 안 된다");
            Assert.AreEqual(stateBefore, ctx.Random.CaptureState());

            // 2) 무효 입력·취소 경로 (`RD-01` `TP-06`, `RD-02` §6.1)
            Assert.IsFalse(session.TrySummon(-999, SlotPosition.Front));
            Assert.IsFalse(session.TryPlay(-999, "NO_TARGET"));
            Assert.IsFalse(session.TrySacrifice("NO_ALLY"));
            Assert.IsFalse(session.TryFuse(-1, -2));
            Assert.IsFalse(session.TryDiscard(-1));
            Assert.IsFalse(session.TryReplace("NO_ALLY"));
            Assert.IsFalse(session.ToggleCommand("NO_ALLY"));
            Assert.IsFalse(session.TrySetAttackTarget("NO_ALLY", "NO_ENEMY"));
            Assert.IsFalse(session.TryMove("NO_ALLY", SlotPosition.Middle));
            Assert.AreEqual(PlayResult.NotInHand, ctx.PlayCard(null, null));
            // IMP-024A: 직접 희생 API 제거 (RD08-S01). 무효 희생 선택은 카드 ①에서 거부되고 난수 소비 0 (T8-03).
            Assert.AreEqual(PlayResult.NotInHand, ctx.PlayCard(new CardPlay { Card = null, Sacrifices = new RuntimeMonster[] { null } }));
            Assert.IsFalse(ctx.Fuse(null, null).Ok);

            Assert.AreEqual(consumedBefore, ctx.Random.ConsumedCount, "무효 입력에서 난수가 소비되면 안 된다");
            Assert.AreEqual(stateBefore, ctx.Random.CaptureState());
        }

        [Test]
        public void RealCorePath_BattleRngConsumption_DoesNotAffectRewardStream()
        {
            var runA = NewNecRun(seed: 55555L);
            var runB = NewNecRun(seed: 55555L);

            var battleA = RunBattle.Start(runA, Data);
            var battleB = RunBattle.Start(runB, Data);

            // B 전투에서만 난수를 대량 소비 (전투 중 분기·카드 사용 차이 모사)
            for (int i = 0; i < 250; i++) battleB.Random.NextUInt();
            Assert.Greater(battleB.Random.ConsumedCount, battleA.Random.ConsumedCount);

            var rewardA = RewardFlow.ForBattle(runA, NodeKind.Battle, Data);
            var rewardB = RewardFlow.ForBattle(runB, NodeKind.Battle, Data);

            Assert.AreEqual(rewardA.Gold, rewardB.Gold, "전투 난수 소비량이 보상 골드에 영향을 주면 안 된다 (RD01-D04)");
            CollectionAssert.AreEqual(rewardA.CardChoices, rewardB.CardChoices, "전투 난수 소비량이 보상 카드에 영향을 주면 안 된다 (RD01-D04)");
            CollectionAssert.AreEqual(rewardA.RarityRolls, rewardB.RarityRolls);
        }

        [Test]
        public void RealCorePath_CrnAvsA_IdenticalSeedAndInputs_ZeroDiffEvenWithExtraQueries()
        {
            (BattleScreenSnapshot snap, RngStreamState rngState, PendingReward reward) RunScenario(bool injectQueriesAndInvalidInputs)
            {
                var run = NewNecRun(seed: 24680L);
                var session = BattleScreenSession.Start(run, Data);

                if (injectQueriesAndInvalidInputs)
                {
                    session.Capture();
                    session.Allows(BattleScreenInput.Summon);
                    session.TryPlay(-1, "BAD");
                    session.TrySacrifice("BAD");
                    session.AdvanceTipClock(5f);
                }

                // 손패 첫 몬스터 카드가 있으면 소환 시도
                var firstMonster = session.Context.Player.Deck.Hand
                    .FirstOrDefault(c => Data.Cards.Get(c.CardId)?.Type == CardType.Monster && c.Cost <= session.Context.Player.CurrentCrystal);
                if (firstMonster != null)
                {
                    Assert.IsTrue(session.TrySummon(firstMonster.InstanceId, SlotPosition.Back));
                }

                if (injectQueriesAndInvalidInputs)
                {
                    var snapMid = session.Capture();
                    if (snapMid.Allies.Length > 0) session.SacrificeGain(snapMid.Allies[0].UnitId);
                    session.TryFuse(1, 2);
                }

                // 턴 종료 2회 실행 (적 의도·행동·드로우·셔플 등 실제 Core 난수 경로 포함)
                Assert.IsTrue(session.TryEndTurn());
                if (session.Context.Outcome == BattleOutcome.None)
                {
                    if (injectQueriesAndInvalidInputs)
                    {
                        session.Capture();
                        session.TryDiscard(999);
                    }
                    Assert.IsTrue(session.TryEndTurn());
                }

                var reward = RewardFlow.ForBattle(run, NodeKind.Battle, Data);
                return (session.Capture(), session.Context.Random.CaptureState(), reward);
            }

            var a = RunScenario(injectQueriesAndInvalidInputs: false);
            var b = RunScenario(injectQueriesAndInvalidInputs: true);

            // CRN A vs A 차분 0 (`RD-21` `T21-16`, `RD-01` `TP-01`)
            Assert.AreEqual(0, a.snap.Hp - b.snap.Hp);
            Assert.AreEqual(0, a.snap.PlayerShield - b.snap.PlayerShield);
            Assert.AreEqual(0, a.snap.Crystal - b.snap.Crystal);
            Assert.AreEqual(0, a.snap.Turn - b.snap.Turn);
            Assert.AreEqual(0, a.snap.DrawCount - b.snap.DrawCount);
            Assert.AreEqual(0, a.snap.DiscardCount - b.snap.DiscardCount);
            CollectionAssert.AreEqual(a.snap.Hand.Select(h => (h.InstanceId, h.CardId)).ToArray(),
                b.snap.Hand.Select(h => (h.InstanceId, h.CardId)).ToArray());
            CollectionAssert.AreEqual(a.snap.Enemies.Select(e => (e.UnitId, e.Hp, e.Shield, e.Intent)).ToArray(),
                b.snap.Enemies.Select(e => (e.UnitId, e.Hp, e.Shield, e.Intent)).ToArray());
            Assert.AreEqual(a.rngState, b.rngState, "조회·무효 입력 유무와 관계없이 최종 난수 상태와 소비 횟수가 동일해야 한다");
            Assert.AreEqual(0, a.reward.Gold - b.reward.Gold);
            CollectionAssert.AreEqual(a.reward.CardChoices, b.reward.CardChoices);
        }
    }
}
