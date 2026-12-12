using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-076 이벤트 특수 전투 (`RD-12` §7.2 영혼 감옥·§8, `RD-21` §18 `ENC.F{층}.N3`, `RD-19` 진입 체크포인트·비상 중단,
    /// `RD-22` §9.1 동일 노드 자식 전투 실행 ID). 실제 파일 저장·복원은 IMP-045A/047/049A 책임이다.
    /// </summary>
    [Category("IMP-076")]
    public class Imp076SpecialEventBattleContractTests
    {
        private GameDataLoadResult _data;

        [SetUp]
        public void SetUp()
        {
            _data = GameDataLoader.Load(StageOneBattleSim.Data());
        }

        // ---------- helpers ----------

        private static RunState NewRun(string runId, long seed)
        {
            var meta = MetaSaveDTO.New();
            meta.UnlockedClasses.Add("ELE");
            meta.UnlockedClasses.Add("BEA");
            meta.UnlockedClasses.Add("HOL");
            var start = ClassSelectionFlow.TryStartNewRun(runId, seed, "NEC", RunStartProfile.FromMeta(meta));
            Assert.IsTrue(start.Started);
            var run = start.Run;
            for (int i = 0; i < 9; i++)
            {
                run.StageIndex = i;
                if (run.Map.KindAt(run.Floor, run.Node) == NodeKind.Event) break;
            }
            Assert.AreEqual(NodeKind.Event, run.Map.KindAt(run.Floor, run.Node));
            return run;
        }

        private RunState OpenBattle(string runId, int seedStart, GameDataLoadResult data = null)
        {
            data = data ?? _data;
            for (int seed = seedStart; seed < seedStart + 80; seed++)
            {
                var run = NewRun(runId + "-" + seed, seed);
                run.NodeEventIds[run.CurrentNodeId] = SpecialEventBattle.SoulPrisonEventId;
                var entered = OfficialEventFlow.Enter(run, data, run.RunId, run.CurrentNodeId);
                Assert.IsTrue(entered.Ok, entered.Reason);
                var selected = OfficialEventFlow.Select(run, data, new OfficialEventRequest { RunId = run.RunId, NodeId = run.CurrentNodeId, Option = 1 });
                if (selected.NeedsSpecialBattle) return run;
                if (selected.NeedsCardChoice)
                    Assert.IsTrue(OfficialEventFlow.Select(run, data, new OfficialEventRequest { RunId = run.RunId, NodeId = run.CurrentNodeId, Option = 1, SkipCard = true }).Ok);
            }
            Assert.Fail("battle branch missing");
            return null;
        }

        private SpecialEventBattleRequest RequestOf(RunState run, GameDataLoadResult data = null)
        {
            var view = OfficialEventFlow.Inspect(run, data ?? _data, run.RunId, run.CurrentNodeId);
            Assert.IsTrue(view.Ok, view.Reason);
            return new SpecialEventBattleRequest
            {
                RunId = run.RunId,
                NodeId = run.CurrentNodeId,
                Floor = run.Floor,
                EventId = view.EventId,
                EncounterId = view.EncounterId,
                BattleExecutionId = view.BattleExecutionId
            };
        }

        private SpecialEventBattleStart Start(RunState run)
        {
            var status = SpecialEventBattle.TryStart(run, _data, RequestOf(run), SpecialEventBattle.CoreOnlyCheckpoint, out var start);
            Assert.AreEqual(SpecialEventBattleStatus.Started, status);
            Assert.IsNotNull(start);
            return start;
        }

        private static void Win(RunState run, BattleContext battle)
        {
            int guard = 0;
            while (battle.Outcome == BattleOutcome.None && guard++ < 40)
            {
                var alive = battle.Enemies.ToArray();
                if (alive.Length == 0)
                {
                    if (!battle.HasPendingEnemies) break;
                    battle.EndRound(); // 대기 Wave 배치 (D-72)
                    continue;
                }
                foreach (var enemy in alive)
                    battle.Queue.EnqueueMain(new DamageAction { Source = battle.Player, Target = enemy, BaseDamage = enemy.CurrentHP + enemy.Shield + 999, IsStatusTick = true });
                battle.Queue.Process();
                battle.EvaluateOutcome();
            }
            Assert.AreEqual(BattleOutcome.Victory, battle.Outcome);
            RunBattle.Finish(run, battle);
        }

        private BattleContext SettleSpecialVictory(RunState run)
        {
            var start = Start(run);
            Win(run, start.Battle);
            return start.Battle;
        }

        private OfficialSpecialBattleResult ResultOf(RunState run, OfficialSpecialBattleOutcome outcome = OfficialSpecialBattleOutcome.Victory)
        {
            var view = OfficialEventFlow.Inspect(run, _data, run.RunId, run.CurrentNodeId);
            return new OfficialSpecialBattleResult
            {
                RunId = run.RunId,
                NodeId = run.CurrentNodeId,
                EncounterId = view.EncounterId,
                ExecutionId = view.BattleExecutionId,
                Outcome = outcome
            };
        }

        private OfficialEventResult Apply(RunState run, BattleContext settled, int? card = null, bool skip = true, OfficialSpecialBattleResult result = null) =>
            OfficialEventFlow.ApplySpecialBattleVictory(run, _data, run.RunId, run.CurrentNodeId, card, skip, result ?? ResultOf(run), settled);

        /// <summary>런 공통 난수(이벤트 0~7, 특수 전투 보상, 노드 버프, 맵) 소비량 합.</summary>
        private static long RunRngConsumed(RunState run)
        {
            var streams = run.EnsureRngStreams();
            var keys = new List<RngStreamKey>();
            for (int salt = 0; salt <= 7; salt++) keys.Add(new RngStreamKey(RngStreamKind.Event, run.Floor, run.StageIndex, salt));
            keys.Add(BattleRewards.StreamKeyFor(run.Floor, run.StageIndex, BattleRewardKind.SpecialEventBattle));
            keys.Add(BattleRewards.StreamKeyFor(run.Floor, run.StageIndex, BattleRewardKind.Normal));
            keys.Add(new RngStreamKey(RngStreamKind.NodeBuff, run.Floor, run.StageIndex, 0));
            return keys.Sum(k => streams.HasStream(k) ? streams.ConsumedCountOf(k) : 0L);
        }

        private sealed class RunSnapshot
        {
            public int Hp, MaxHp, Gold, Deck, Fusion, Floor, Node;
            public bool Pending, Effect, Completed;
            public long Rng;
            public string DeckIds;
        }

        private static RunSnapshot Snap(RunState run) => new RunSnapshot
        {
            Hp = run.CurrentHp,
            MaxHp = run.MaxHp,
            Gold = run.Gold,
            Deck = run.Deck.Count,
            Fusion = run.FusionCharge,
            Floor = run.Floor,
            Node = run.Node,
            Pending = OfficialEventFlow.HasPendingSpecialBattle(run, run.CurrentNodeId),
            Effect = run.HasConfirmedNodeEffect(run.CurrentNodeId),
            Completed = run.IsNodeCompleted(run.CurrentNodeId),
            Rng = RunRngConsumed(run),
            DeckIds = string.Join(",", run.Deck.Select(c => c.InstanceId + ":" + c.CardId))
        };

        private static void AssertSame(RunSnapshot a, RunSnapshot b)
        {
            Assert.AreEqual(a.Hp, b.Hp, "hp");
            Assert.AreEqual(a.MaxHp, b.MaxHp, "max hp");
            Assert.AreEqual(a.Gold, b.Gold, "gold");
            Assert.AreEqual(a.Deck, b.Deck, "deck");
            Assert.AreEqual(a.DeckIds, b.DeckIds, "deck ids");
            Assert.AreEqual(a.Fusion, b.Fusion, "fusion");
            Assert.AreEqual(a.Floor, b.Floor, "floor");
            Assert.AreEqual(a.Node, b.Node, "node");
            Assert.AreEqual(a.Pending, b.Pending, "pending battle");
            Assert.AreEqual(a.Effect, b.Effect, "node effect");
            Assert.AreEqual(a.Completed, b.Completed, "node completed");
            Assert.AreEqual(a.Rng, b.Rng, "rng");
        }

        private static string[] EnemyIds(BattleContext battle) => battle.Enemies.Select(e => e.DataId).ToArray();

        // ---------- CHECK-01 동일 이벤트 노드 내 특수 전투 연결 ----------

        [Test]
        public void C01_ValidSoulPrison_StartsOfficialN3Battle_OnSameEventNode()
        {
            var run = OpenBattle("RUN-076-START", 7600);
            string nodeId = run.CurrentNodeId;
            int node = run.Node;
            int completedBefore = run.CompletedNodeProgressionKeys.Count;
            var request = RequestOf(run);

            var status = SpecialEventBattle.TryStart(run, _data, request, SpecialEventBattle.CoreOnlyCheckpoint, out var start);

            Assert.AreEqual(SpecialEventBattleStatus.Started, status);
            var cp = start.Checkpoint;
            Assert.AreEqual(run.RunId, cp.RunId);
            Assert.AreEqual(nodeId, cp.NodeId);
            Assert.AreEqual(run.Floor, cp.Floor);
            Assert.AreEqual(SpecialEventBattle.SoulPrisonEventId, cp.EventId);
            Assert.AreEqual("ENC.F" + run.Floor + ".N3", cp.EncounterId);
            Assert.AreEqual(request.BattleExecutionId, cp.BattleExecutionId);
            Assert.AreEqual(request.BattleExecutionId, start.BattleExecutionId);
            Assert.AreEqual(1, start.Attempt);
            Assert.AreEqual(start.Battle.SessionId, start.AttemptSessionId);
            Assert.AreEqual(run.RunId, start.AttemptSessionId.RunId.Value);

            Assert.AreEqual(nodeId, start.Battle.BattleNodeId);
            Assert.AreEqual(run.Floor, start.Battle.BattleFloor);
            Assert.Greater(start.Battle.Enemies.Count(), 0);
            Assert.AreEqual(BattleOutcome.None, start.Battle.Outcome);

            // 같은 이벤트 노드: 노드 유형·위치·진행도 그대로, 별도 맵 노드 없음
            Assert.AreEqual(node, run.Node);
            Assert.AreEqual(nodeId, run.CurrentNodeId);
            Assert.AreEqual(NodeKind.Event, run.Map.KindAt(run.Floor, run.Node));
            Assert.AreEqual(completedBefore, run.CompletedNodeProgressionKeys.Count);
            Assert.IsFalse(run.IsNodeCompleted(nodeId));
            Assert.IsTrue(OfficialEventFlow.HasPendingSpecialBattle(run, nodeId));
            Assert.IsTrue(SpecialEventBattle.TryGetCheckpoint(run, nodeId, out var stored));
            Assert.AreSame(cp, stored);
        }

        [Test]
        public void C01_EventNodePosition_IsSeparatedFrom_N3EncounterSlot()
        {
            for (int seed = 7610; seed < 7616; seed++)
            {
                var run = OpenBattle("RUN-076-POS-" + seed, seed * 10);
                var start = Start(run);
                CollectionAssert.Contains(new[] { 3, 4, 6 }, run.Node, "event position");
                Assert.AreNotEqual(SpecialEventBattle.EncounterSourcePosition, run.Node);
                Assert.AreEqual("ENC.F" + run.Floor + ".N3", start.Checkpoint.EncounterId);
                Assert.AreEqual(SpecialEventBattle.EncounterSourcePosition, start.Checkpoint.EncounterSourcePosition);
                Assert.AreEqual(7, start.Checkpoint.EncounterSourcePosition, "N3 = third normal battle slot P7 (RD-18)");
                Assert.AreNotEqual(start.Checkpoint.EncounterId, run.CurrentNodeId);
                StringAssert.StartsWith(run.CurrentNodeId + ":", start.BattleExecutionId);
                Assert.AreEqual(run.CurrentNodeId, start.Battle.BattleNodeId);
            }
        }

        [Test]
        public void C01_InvalidRequests_AreRejected_WithoutStateChange()
        {
            var run = OpenBattle("RUN-076-BAD", 7620);
            var good = RequestOf(run);
            int sinkCalls = 0;
            Func<SpecialEventBattleCheckpoint, bool> sink = _ => { sinkCalls++; return true; };
            var before = Snap(run);

            void Reject(SpecialEventBattleRequest req, SpecialEventBattleStatus expected)
            {
                var status = SpecialEventBattle.TryStart(run, _data, req, sink, out var start);
                Assert.AreEqual(expected, status);
                Assert.IsNull(start);
            }

            SpecialEventBattleRequest Copy(Action<SpecialEventBattleRequest> edit)
            {
                var r = new SpecialEventBattleRequest
                {
                    RunId = good.RunId, NodeId = good.NodeId, Floor = good.Floor,
                    EventId = good.EventId, EncounterId = good.EncounterId, BattleExecutionId = good.BattleExecutionId
                };
                edit(r);
                return r;
            }

            Reject(null, SpecialEventBattleStatus.InvalidRequest);
            Reject(Copy(r => r.RunId = "OTHER"), SpecialEventBattleStatus.RunIdMismatch);
            Reject(Copy(r => r.NodeId = "F1-N9"), SpecialEventBattleStatus.NodeIdMismatch);
            Reject(Copy(r => r.Floor = run.Floor + 1), SpecialEventBattleStatus.FloorMismatch);
            Reject(Copy(r => r.EventId = "EVT_DARK_WAGER"), SpecialEventBattleStatus.EventMismatch);
            Reject(Copy(r => r.EncounterId = "ENC.F" + run.Floor + ".N1"), SpecialEventBattleStatus.EncounterMismatch);
            Reject(Copy(r => r.EncounterId = "ENC.F" + (run.Floor + 1) + ".N3"), SpecialEventBattleStatus.EncounterMismatch);
            Reject(Copy(r => r.EncounterId = run.CurrentNodeId), SpecialEventBattleStatus.EncounterMismatch);
            Reject(Copy(r => r.BattleExecutionId = "OTHER-EXEC"), SpecialEventBattleStatus.ExecutionIdMismatch);
            Reject(Copy(r => r.BattleExecutionId = null), SpecialEventBattleStatus.ExecutionIdMismatch);

            Assert.AreEqual(0, sinkCalls);
            Assert.IsFalse(SpecialEventBattle.TryGetCheckpoint(run, run.CurrentNodeId, out _));
            AssertSame(before, Snap(run));

            // 이벤트 선택 전(강제 전투 대기 없음)과 다른 이벤트는 진입 불가
            var fresh = NewRun("RUN-076-FRESH", 7629);
            fresh.NodeEventIds[fresh.CurrentNodeId] = SpecialEventBattle.SoulPrisonEventId;
            Assert.IsTrue(OfficialEventFlow.Enter(fresh, _data, fresh.RunId, fresh.CurrentNodeId).Ok);
            var notPending = new SpecialEventBattleRequest
            {
                RunId = fresh.RunId, NodeId = fresh.CurrentNodeId, Floor = fresh.Floor,
                EventId = SpecialEventBattle.SoulPrisonEventId, EncounterId = "ENC.F1.N3", BattleExecutionId = "X"
            };
            Assert.AreEqual(SpecialEventBattleStatus.NoPendingBattle, SpecialEventBattle.TryStart(fresh, _data, notPending, sink, out _));

            var wager = NewRun("RUN-076-WAGER", 7630);
            wager.NodeEventIds[wager.CurrentNodeId] = "EVT_DEVIL_PACT";
            Assert.IsTrue(OfficialEventFlow.Enter(wager, _data, wager.RunId, wager.CurrentNodeId).Ok);
            notPending.RunId = wager.RunId;
            notPending.NodeId = wager.CurrentNodeId;
            Assert.AreEqual(SpecialEventBattleStatus.EventMismatch, SpecialEventBattle.TryStart(wager, _data, notPending, sink, out _));

            var unentered = NewRun("RUN-076-UNENTERED", 7631);
            notPending.RunId = unentered.RunId;
            notPending.NodeId = unentered.CurrentNodeId;
            Assert.AreEqual(SpecialEventBattleStatus.EventNotEntered, SpecialEventBattle.TryStart(unentered, _data, notPending, sink, out _));
            Assert.AreEqual(0, sinkCalls);
        }

        // ---------- CHECK-02 진입 체크포인트 및 오류 보호 ----------

        [Test]
        public void C02_CheckpointFailure_RejectsEntry_AndLeavesStateUnchanged()
        {
            var run = OpenBattle("RUN-076-CPFAIL", 7640);
            var before = Snap(run);
            var victoryCards = OfficialEventFlow.Inspect(run, _data, run.RunId, run.CurrentNodeId).CardChoices.ToList();
            long sessionsBefore = run.EnsureIdRegistry().NextBattleSessionSequence;

            Assert.AreEqual(SpecialEventBattleStatus.CheckpointFailed,
                SpecialEventBattle.TryStart(run, _data, RequestOf(run), _ => false, out var refused));
            Assert.IsNull(refused);
            Assert.AreEqual(SpecialEventBattleStatus.CheckpointFailed,
                SpecialEventBattle.TryStart(run, _data, RequestOf(run), _ => throw new InvalidOperationException("disk full"), out refused));
            Assert.IsNull(refused);
            Assert.AreEqual(SpecialEventBattleStatus.CheckpointFailed,
                SpecialEventBattle.TryStart(run, _data, RequestOf(run), null, out refused));

            Assert.IsFalse(SpecialEventBattle.TryGetCheckpoint(run, run.CurrentNodeId, out _));
            Assert.AreEqual(sessionsBefore, run.EnsureIdRegistry().NextBattleSessionSequence, "no battle session created");
            AssertSame(before, Snap(run));
            CollectionAssert.AreEqual(victoryCards, OfficialEventFlow.Inspect(run, _data, run.RunId, run.CurrentNodeId).CardChoices);

            SpecialEventBattleCheckpoint secured = null;
            Assert.AreEqual(SpecialEventBattleStatus.Started,
                SpecialEventBattle.TryStart(run, _data, RequestOf(run), cp => { secured = cp; return true; }, out var started));
            Assert.AreSame(secured, started.Checkpoint);
            CollectionAssert.AreEqual(victoryCards, secured.VictoryCards);
            Assert.AreEqual(before.Hp, secured.CurrentHp);
            Assert.AreEqual(before.Gold, secured.Gold);
            Assert.AreEqual(before.DeckIds, secured.DeckSignature);
            Assert.AreEqual(run.NodeSeed, secured.BattleSeed);
            Assert.AreEqual("Event:" + run.CurrentNodeId + ":" + SpecialEventBattle.SoulPrisonEventId + ":Opt1", secured.SelectionKey);
        }

        [Test]
        public void C02_InitializationFailure_ProtectsEntryState_AndKeepsCheckpoint()
        {
            var broken = GameDataLoader.Load(StageOneBattleSim.Data());
            broken.Encounters.Add(1, SpecialEventBattle.EncounterSourcePosition, "Battle", "A", 1, "NO_SUCH_ENEMY_076", 1);
            var run = OpenBattle("RUN-076-INIT", 7650, broken);
            var before = Snap(run);
            var request = RequestOf(run, broken);

            Assert.AreEqual(SpecialEventBattleStatus.InitializationFailed,
                SpecialEventBattle.TryStart(run, broken, request, SpecialEventBattle.CoreOnlyCheckpoint, out var failed));
            Assert.IsNull(failed);
            Assert.IsTrue(SpecialEventBattle.TryGetCheckpoint(run, run.CurrentNodeId, out var cp), "secured checkpoint is retained");
            AssertSame(before, Snap(run));
            Assert.IsTrue(OfficialEventFlow.HasPendingSpecialBattle(run, run.CurrentNodeId));
            Assert.IsFalse(RunProgression.TryCompleteNode(run, run.RunId, run.CurrentNodeId, out _));
            Assert.IsFalse(run.TryGetFixedBattleReward(run.CurrentNodeId, out _));

            Assert.AreEqual(SpecialEventBattleStatus.InitializationFailed,
                SpecialEventBattle.TryStart(run, broken, request, SpecialEventBattle.CoreOnlyCheckpoint, out _));
            Assert.IsTrue(SpecialEventBattle.TryGetCheckpoint(run, run.CurrentNodeId, out var again));
            Assert.AreSame(cp, again, "re-entry reuses the checkpoint, no re-roll");
            AssertSame(before, Snap(run));
        }

        [Test]
        public void C02_EncounterDataMissing_IsRejectedBeforeCheckpoint()
        {
            var run = OpenBattle("RUN-076-NOENC", 7655);
            var before = Snap(run);
            var request = RequestOf(run);
            var empty = new GameDataLoadResult();
            int calls = 0;
            Assert.AreEqual(SpecialEventBattleStatus.EncounterUnavailable,
                SpecialEventBattle.TryStart(run, empty, request, _ => { calls++; return true; }, out var start));
            Assert.IsNull(start);
            Assert.AreEqual(0, calls);
            Assert.IsFalse(SpecialEventBattle.TryGetCheckpoint(run, run.CurrentNodeId, out _));
            AssertSame(before, Snap(run));
        }

        [Test]
        public void C02_ReentryAfterAbort_ReusesCheckpointSeedAndCandidates_WithoutRngOrRewardChange()
        {
            var run = OpenBattle("RUN-076-REENTRY", 7660);
            var before = Snap(run);
            var first = Start(run);
            var enemies = EnemyIds(first.Battle);
            var cards = first.Checkpoint.VictoryCards.ToList();

            Assert.IsTrue(OfficialEventFlow.NotifySpecialBattleAbort(run, _data, run.RunId, run.CurrentNodeId).Ok);
            Assert.IsTrue(first.Battle.IsSessionClosed, "aborted attempt is closed");
            AssertSame(before, Snap(run));

            var second = Start(run);
            Assert.AreEqual(2, second.Attempt);
            Assert.AreSame(first.Checkpoint, second.Checkpoint);
            Assert.AreEqual(first.BattleExecutionId, second.BattleExecutionId, "same special battle id");
            Assert.AreNotEqual(first.AttemptSessionId, second.AttemptSessionId, "new battle session per entry");
            CollectionAssert.AreEqual(enemies, EnemyIds(second.Battle));
            CollectionAssert.AreEqual(cards, second.Checkpoint.VictoryCards);

            // 비정상 종료(통지 없음): 새 진입이 이전 세션을 대체하고 닫는다
            var third = Start(run);
            Assert.AreEqual(3, third.Attempt);
            Assert.IsTrue(second.Battle.IsSessionClosed);
            CollectionAssert.AreEqual(enemies, EnemyIds(third.Battle));
            AssertSame(before, Snap(run));
            Assert.AreEqual(0, run.Gold - before.Gold);
        }

        [Test]
        public void C02_StateChangedOutsideBattle_RejectsStaleCheckpoint()
        {
            var run = OpenBattle("RUN-076-STALE", 7665);
            var first = Start(run);
            Assert.IsTrue(OfficialEventFlow.NotifySpecialBattleAbort(run, _data, run.RunId, run.CurrentNodeId).Ok);
            run.Gold += 5;
            Assert.AreEqual(SpecialEventBattleStatus.CheckpointMismatch,
                SpecialEventBattle.TryStart(run, _data, RequestOf(run), SpecialEventBattle.CoreOnlyCheckpoint, out var stale));
            Assert.IsNull(stale);
            run.Gold -= 5;
            var again = Start(run);
            Assert.AreSame(first.Checkpoint, again.Checkpoint);
        }

        [Test]
        public void C02_EmergencyStop_NoSettlement_ThenResumeFromCheckpoint()
        {
            var run = OpenBattle("RUN-076-EMERGENCY", 7670);
            var before = Snap(run);
            var first = Start(run);
            var battle = first.Battle;
            battle.ExecuteJudgment(
                new JudgmentInputRecord("Imp076Emergency", battle.Player.EntityId),
                c => c.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "Imp076Depth", _ => { })
                {
                    TriggerDepth = BattleLimits.MaxTriggerDepth + 1
                }),
                JudgmentInputKind.Player);
            Assert.AreEqual(BattleOutcome.EmergencyStopped, battle.Outcome);
            RunBattle.Finish(run, battle);
            Assert.IsFalse(Apply(run, battle).Ok);
            Assert.IsTrue(OfficialEventFlow.NotifySpecialBattleAbort(run, _data, run.RunId, run.CurrentNodeId).Ok);
            AssertSame(before, Snap(run));
            Assert.AreEqual(RunOutcome.InProgress, run.Outcome);

            var resumed = Start(run);
            Assert.AreSame(first.Checkpoint, resumed.Checkpoint);
            Win(run, resumed.Battle);
            var applied = Apply(run, resumed.Battle);
            Assert.IsTrue(applied.Ok, applied.Reason);
            Assert.AreEqual(before.Gold + BattleRewardEconomy.GoldFor(BattleRewardKind.SpecialEventBattle, run.Floor), run.Gold);
        }

        // ---------- CHECK-03 실제 전투 결과 및 실행 식별 ----------

        [Test]
        public void C03_OnlyTheActualSpecialBattleSession_CanPayReward()
        {
            var run = OpenBattle("RUN-076-ACTUAL", 7680);
            int gold = run.Gold;

            // 같은 노드에서 만든 다른 전투(레거시 F{층}-N1 강제 전투)의 정산 승리는 거부
            var legacy = RunBattle.StartForced(run, _data);
            Win(run, legacy);
            var wrong = Apply(run, legacy);
            Assert.IsFalse(wrong.Ok);
            Assert.AreEqual(gold, run.Gold);
            Assert.IsTrue(OfficialEventFlow.HasPendingSpecialBattle(run, run.CurrentNodeId));

            // 호출자가 넘긴 Victory 열거값만으로는 인정하지 않음
            Assert.IsFalse(OfficialEventFlow.ApplySpecialBattleVictory(run, _data, run.RunId, run.CurrentNodeId, null, true, ResultOf(run)).Ok);
            Assert.IsFalse(OfficialEventFlow.ApplySpecialBattleVictory(run, _data, run.RunId, run.CurrentNodeId, null, true, ResultOf(run), null).Ok);

            var start = Start(run);
            Assert.IsFalse(Apply(run, start.Battle).Ok, "incomplete battle");
            int settledGold = run.Gold;
            Win(run, start.Battle);
            var ok = Apply(run, start.Battle);
            Assert.IsTrue(ok.Ok, ok.Reason);
            Assert.AreEqual(settledGold + BattleRewardEconomy.GoldFor(BattleRewardKind.SpecialEventBattle, run.Floor), run.Gold);
            Assert.IsTrue(run.HasConfirmedBattleExecution(start.AttemptSessionId.ToString()));
            Assert.IsTrue(run.HasConfirmedBattleExecution(start.BattleExecutionId));
        }

        [Test]
        public void C03_ResultIdentityMismatches_AreRejected()
        {
            var run = OpenBattle("RUN-076-IDS", 7690);
            var settled = SettleSpecialVictory(run);
            int gold = run.Gold;

            void Reject(Action<OfficialSpecialBattleResult> edit)
            {
                var r = ResultOf(run);
                edit(r);
                Assert.IsFalse(Apply(run, settled, result: r).Ok);
                Assert.AreEqual(gold, run.Gold);
            }

            Reject(r => r.RunId = "OTHER");
            Reject(r => r.NodeId = "F1-N9");
            Reject(r => r.EncounterId = "ENC.F1.N1");
            Reject(r => r.EncounterId = run.CurrentNodeId);
            Reject(r => r.ExecutionId = "OTHER");
            Reject(r => r.ExecutionId = settled.SessionId.ToString());
            Reject(r => r.Outcome = OfficialSpecialBattleOutcome.Defeat);
            Reject(r => r.Outcome = OfficialSpecialBattleOutcome.Aborted);
            Reject(r => r.Outcome = OfficialSpecialBattleOutcome.Incomplete);

            // 다른 런(같은 구조)의 실제 특수 전투 승리는 이 런에 쓸 수 없음
            var other = OpenBattle("RUN-076-IDS-OTHER", 7690);
            var otherSettled = SettleSpecialVictory(other);
            Assert.IsFalse(Apply(run, otherSettled).Ok);
            Assert.AreEqual(gold, run.Gold);

            Assert.IsTrue(Apply(run, settled).Ok);
        }

        [Test]
        public void C03_PreviousAttemptAndOtherEventResults_CannotBeReused()
        {
            var run = OpenBattle("RUN-076-PREV", 7700);
            var request = RequestOf(run);
            var first = Start(run);
            Assert.IsTrue(OfficialEventFlow.NotifySpecialBattleAbort(run, _data, run.RunId, run.CurrentNodeId).Ok);
            var second = Start(run);

            // 이전 실행은 닫혀 결과를 낼 수 없고, 다음 실행 결과로도 인정되지 않는다
            Assert.IsTrue(first.Battle.IsSessionClosed);
            Assert.IsFalse(Apply(run, first.Battle).Ok);

            // 정산 끝난 승리가 있으면 새 진입으로 덮을 수 없다
            Win(run, second.Battle);
            Assert.AreEqual(SpecialEventBattleStatus.AttemptAlreadyEnded,
                SpecialEventBattle.TryStart(run, _data, RequestOf(run), SpecialEventBattle.CoreOnlyCheckpoint, out _));
            Assert.IsTrue(Apply(run, second.Battle).Ok);

            // 보상 확정 뒤에는 재진입·재정산 불가
            Assert.AreEqual(SpecialEventBattleStatus.NoPendingBattle,
                SpecialEventBattle.TryStart(run, _data, request, SpecialEventBattle.CoreOnlyCheckpoint, out _));
            Assert.IsFalse(Apply(run, second.Battle, result: new OfficialSpecialBattleResult
            {
                RunId = run.RunId, NodeId = run.CurrentNodeId, EncounterId = request.EncounterId,
                ExecutionId = request.BattleExecutionId, Outcome = OfficialSpecialBattleOutcome.Victory
            }).Ok);
        }

        // ---------- CHECK-04 보상·정산 책임 ----------

        [Test]
        public void C04_DefeatForfeitIncomplete_PayNoReward()
        {
            // 미완료
            var incomplete = OpenBattle("RUN-076-INCOMPLETE", 7710);
            int gold = incomplete.Gold;
            var live = Start(incomplete);
            Assert.IsFalse(Apply(incomplete, live.Battle).Ok);
            Assert.AreEqual(gold, incomplete.Gold);

            // 패배: 런 패배 경계, 승리 보상·이벤트 완료 없음
            var lost = OpenBattle("RUN-076-DEFEAT", 7720);
            int lostGold = lost.Gold;
            var lostStart = Start(lost);
            lostStart.Battle.Player.CurrentHP = 0;
            lostStart.Battle.EvaluateOutcome();
            Assert.AreEqual(BattleOutcome.Defeat, lostStart.Battle.Outcome);
            RunBattle.Finish(lost, lostStart.Battle);
            Assert.AreEqual(RunOutcome.Defeat, lost.Outcome);
            Assert.IsFalse(Apply(lost, lostStart.Battle).Ok);
            Assert.AreEqual(lostGold, lost.Gold);
            Assert.IsFalse(lost.HasConfirmedNodeEffect(lost.CurrentNodeId));
            Assert.IsFalse(lost.IsNodeCompleted(lost.CurrentNodeId));

            // 포기 (IMP-073): 런 포기, 보상 없음
            var quit = OpenBattle("RUN-076-FORFEIT", 7730);
            int quitGold = quit.Gold;
            var quitStart = Start(quit);
            quitStart.Battle.State = BattleState.PlayerPhase; // 플레이어 조작 가능 경계 (IMP-073 T5-67)
            Assert.AreEqual(BattleAbandonStatus.Accepted, RunBattle.Forfeit(quit, quitStart.Battle));
            Assert.AreEqual(RunOutcome.Forfeit, quit.Outcome);
            Assert.IsFalse(Apply(quit, quitStart.Battle).Ok);
            Assert.AreEqual(quitGold, quit.Gold);
            Assert.AreNotEqual(SpecialEventBattleStatus.Started,
                SpecialEventBattle.TryStart(quit, _data, new SpecialEventBattleRequest
                {
                    RunId = quit.RunId, NodeId = quit.CurrentNodeId, Floor = quit.Floor,
                    EventId = SpecialEventBattle.SoulPrisonEventId, EncounterId = quitStart.Checkpoint.EncounterId,
                    BattleExecutionId = quitStart.BattleExecutionId
                }, SpecialEventBattle.CoreOnlyCheckpoint, out _));
        }

        [Test]
        public void C04_SpecialRewardPaidOnce_NormalBattleRewardPathBlocked_BothDirections()
        {
            var run = OpenBattle("RUN-076-ONCE", 7740);
            var settled = SettleSpecialVictory(run);
            int gold = run.Gold;
            int deck = run.Deck.Count;

            // 특수 전투 세션을 일반 전투 보상 경로로 보내면 거부 (보상 등록 없음)
            Assert.IsFalse(BattleRewards.TryGenerateOrGetFromSettledBattle(run, settled, BattleRewardKind.Normal, RewardCards(), new RelicCatalog(), out _, out var normalStatus));
            Assert.AreEqual(BattleRewardStatus.InvalidNodeKind, normalStatus);
            Assert.IsFalse(run.TryGetFixedBattleReward(run.CurrentNodeId, out _));

            var applied = Apply(run, settled);
            Assert.IsTrue(applied.Ok, applied.Reason);
            int gain = BattleRewardEconomy.GoldFor(BattleRewardKind.SpecialEventBattle, run.Floor);
            Assert.AreEqual(gold + gain, run.Gold);
            Assert.AreEqual(deck, run.Deck.Count, "skip card");

            Assert.IsFalse(Apply(run, settled).Ok);
            Assert.IsFalse(BattleRewards.TryGenerateOrGetFromSettledBattle(run, settled, BattleRewardKind.Normal, RewardCards(), new RelicCatalog(), out _, out _));
            Assert.AreEqual(gold + gain, run.Gold);
            Assert.IsTrue(run.TryGetFixedBattleReward(run.CurrentNodeId, out var offer));
            Assert.IsTrue(offer.IsSpecialEventReward);
            Assert.IsTrue(offer.Confirmed);
        }

        [Test]
        public void C04_NodeCompletes_OnlyAfterRewardConfirm_ExactlyOnce()
        {
            var run = OpenBattle("RUN-076-COMPLETE", 7750);
            string nodeId = run.CurrentNodeId;
            int completed = run.CompletedNodeProgressionKeys.Count;
            var settled = SettleSpecialVictory(run);

            Assert.IsFalse(RunProgression.TryCompleteNode(run, run.RunId, nodeId, out _), "before effect");
            var waiting = Apply(run, settled, card: null, skip: false);
            Assert.IsTrue(waiting.NeedsCardChoice);
            Assert.AreEqual(3, waiting.CardChoices.Count);
            Assert.IsFalse(run.HasConfirmedNodeEffect(nodeId));
            Assert.IsFalse(RunProgression.TryCompleteNode(run, run.RunId, nodeId, out _), "waiting card choice");

            int deck = run.Deck.Count;
            var chosen = Apply(run, settled, card: 0, skip: false);
            Assert.IsTrue(chosen.Ok, chosen.Reason);
            Assert.AreEqual(deck + 1, run.Deck.Count);
            Assert.AreEqual(waiting.CardChoices[0], run.Deck.Last().CardId);
            Assert.IsTrue(run.HasConfirmedNodeEffect(nodeId));
            Assert.IsFalse(OfficialEventFlow.HasPendingSpecialBattle(run, nodeId));

            Assert.IsTrue(RunProgression.TryCompleteNode(run, run.RunId, nodeId, out var result));
            Assert.IsNotNull(result);
            Assert.AreEqual(completed + 1, run.CompletedNodeProgressionKeys.Count);
            Assert.IsFalse(RunProgression.TryCompleteNode(run, run.RunId, nodeId, out _));
            Assert.AreEqual(completed + 1, run.CompletedNodeProgressionKeys.Count);
            Assert.AreEqual(deck + 1, run.Deck.Count);
        }

        // ---------- PM-CHECK-02 공식 이벤트 노드 보상 우회 차단 ----------

        [Test]
        public void Pm02_OfficialEventNode_LegacyForcedBattle_GetsNoNormalOrEliteReward()
        {
            var run = OpenBattle("RUN-076-PM02-LEGACY", 7770);
            var legacy = RunBattle.StartForced(run, _data);
            Win(run, legacy);
            var before = Snap(run);

            foreach (var kind in new[] { BattleRewardKind.Normal, BattleRewardKind.Elite, BattleRewardKind.Boss })
            {
                Assert.IsFalse(BattleRewards.TryGenerateOrGetFromSettledBattle(run, legacy, kind, RewardCards(), new RelicCatalog(), out var viaBattle, out var battleStatus), kind.ToString());
                Assert.IsNull(viaBattle);
                Assert.AreEqual(BattleRewardStatus.InvalidNodeKind, battleStatus, kind.ToString());
                // 호출자가 넘긴 Victory 값만으로도 우회 불가
                Assert.IsFalse(BattleRewards.TryGenerateOrGet(run, run.RunId, run.CurrentNodeId, kind, BattleOutcome.Victory, RewardCards(), new RelicCatalog(), out _, out var directStatus), kind.ToString());
                Assert.AreEqual(BattleRewardStatus.InvalidNodeKind, directStatus, kind.ToString());
            }
            Assert.IsFalse(run.TryGetFixedBattleReward(run.CurrentNodeId, out _));
            AssertSame(before, Snap(run));

            // 공식 특수 전투 승리는 그대로 특수 보상을 받는다
            var settled = SettleSpecialVictory(run);
            int gold = run.Gold;
            var applied = Apply(run, settled);
            Assert.IsTrue(applied.Ok, applied.Reason);
            Assert.AreEqual(gold + BattleRewardEconomy.GoldFor(BattleRewardKind.SpecialEventBattle, run.Floor), run.Gold);
        }

        [Test]
        public void Pm02_SpecialRewardApis_RequireTheActualSettledSpecialVictory()
        {
            var run = OpenBattle("RUN-076-PM02-PROOF", 7780);
            var request = RequestOf(run);
            var cards = OfficialEventFlow.Inspect(run, _data, run.RunId, run.CurrentNodeId).CardChoices.ToList();
            int gold = BattleRewardEconomy.GoldFor(BattleRewardKind.SpecialEventBattle, run.Floor);
            int heal = BattleRewardEconomy.VictoryHealRequestFor(BattleRewardKind.SpecialEventBattle, run.Floor);

            void Rejected(string why, BattleRewardStatus expected, IReadOnlyList<string> choices = null, int? g = null, int? h = null, string exec = null)
            {
                var before = Snap(run);
                Assert.IsFalse(BattleRewards.TryRegisterFixedSpecialEventReward(run, run.RunId, run.CurrentNodeId, request.EventId, exec ?? request.BattleExecutionId,
                    BattleOutcome.Victory, choices ?? cards, out var offer, out var status, g ?? gold, h ?? heal), why);
                Assert.IsNull(offer, why);
                Assert.AreEqual(expected, status, why);
                Assert.IsFalse(BattleRewards.TryGenerateOrGetSpecialEventReward(run, run.RunId, run.CurrentNodeId, request.EventId, exec ?? request.BattleExecutionId,
                    BattleOutcome.Victory, RewardCards(), out _, out _), why);
                Assert.IsFalse(run.TryGetFixedBattleReward(run.CurrentNodeId, out _), why);
                AssertSame(before, Snap(run));
            }

            Rejected("no battle", BattleRewardStatus.InvalidBattleOutcome);
            var start = Start(run);
            Rejected("battle not finished", BattleRewardStatus.InvalidBattleOutcome);
            Win(run, start.Battle);
            Rejected("other execution", BattleRewardStatus.InvalidBattleExecutionId, exec: start.AttemptSessionId.ToString());
            Rejected("other candidates", BattleRewardStatus.InvalidRewardParameters, choices: new[] { cards[1], cards[0], cards[2] });
            Rejected("gold override", BattleRewardStatus.InvalidRewardParameters, g: gold + 100);
            Rejected("heal override", BattleRewardStatus.InvalidRewardParameters, h: heal + 10);

            // 실제 정산 승리와 체크포인트 후보·공식 수치로만 등록·확정된다 (1회)
            int goldBefore = run.Gold;
            var applied = Apply(run, start.Battle);
            Assert.IsTrue(applied.Ok, applied.Reason);
            Assert.AreEqual(goldBefore + gold, run.Gold);
            Assert.IsFalse(Apply(run, start.Battle).Ok);
            Assert.AreEqual(goldBefore + gold, run.Gold);
        }

        // ---------- CHECK-05 회귀 ----------

        [Test]
        public void C05_LegacyForcedBattleAndOtherEvents_KeepTheirContracts()
        {
            var run = OpenBattle("RUN-076-LEGACY", 7760);
            var legacy = RunBattle.StartForced(run, _data);
            var legacyEncounter = _data.Encounters.Variants(run.Floor, 1).First(e => e.Variant == "A");
            Assert.AreEqual(legacyEncounter.Waves.First().Value.Sum(x => x.count), legacy.Enemies.Count());
            Assert.AreEqual(NodeKind.Battle, legacy.BattleNodeKind);

            var heal = NewRun("RUN-076-HEAL", 7761);
            heal.NodeEventIds[heal.CurrentNodeId] = SpecialEventBattle.SoulPrisonEventId;
            Assert.IsTrue(OfficialEventFlow.Enter(heal, _data, heal.RunId, heal.CurrentNodeId).Ok);
            heal.CurrentHp = Math.Max(1, heal.MaxHp - 20);
            int hp = heal.CurrentHp;
            var healed = OfficialEventFlow.Select(heal, _data, new OfficialEventRequest { RunId = heal.RunId, NodeId = heal.CurrentNodeId, Option = 2 });
            Assert.IsTrue(healed.Ok, healed.Reason);
            Assert.AreEqual(Math.Min(heal.MaxHp, hp + 12), heal.CurrentHp);
            Assert.IsFalse(SpecialEventBattle.TryGetCheckpoint(heal, heal.CurrentNodeId, out _));
            Assert.IsTrue(RunProgression.TryCompleteNode(heal, heal.RunId, heal.CurrentNodeId, out _));
        }

        private static RewardCardCatalog RewardCards()
        {
            var cat = new RewardCardCatalog();
            cat.Add(new RewardCardDefinition("RD15_C_NEC_M01", "NEC", RewardCardScope.ClassObtainable));
            cat.Add(new RewardCardDefinition("RD15_C_NEC_M02", "NEC", RewardCardScope.ClassObtainable));
            cat.Add(new RewardCardDefinition("RD15_C_NEC_S01", "NEC", RewardCardScope.ClassObtainable));
            cat.Add(new RewardCardDefinition("RD15_C_NEC_S02", "NEC", RewardCardScope.ClassObtainable));
            return cat;
        }
    }
}
