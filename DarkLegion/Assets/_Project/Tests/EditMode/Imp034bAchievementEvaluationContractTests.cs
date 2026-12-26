using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-034B (#186) 업적 평가 계약 (`RD-13` §7 U13-6·PM-05·T13-17·19·27·28·30, §5 S01·S02, `RD-19` §4·§7 SAVE-P2, RP-06-F91·F95).
    /// 지원 업적은 `ACH_CLEAR_F1`(1층 정상 완료)과 `ACH_CLEAR_F5`(정상 런 승리) 두 종이다. 나머지 10종은 신규 지급하지 않는다.
    /// 결과 화면·업적 표시는 IMP-035, 파일 저장·복원은 IMP-048 책임이다.
    /// </summary>
    [Category("IMP_034B")]
    public class Imp034bAchievementEvaluationContractTests
    {
        private const string F1 = "ACH_CLEAR_F1";
        private const string F5 = "ACH_CLEAR_F5";

        /// <summary>검증·승인 대기 10종 (`RD-13` §7 표, U13-6). 신규 지급 0.</summary>
        private static readonly string[] Held =
        {
            "ACH_NO_DEATH_F2", "ACH_BOSS_1TURN", "ACH_SACRIFICE_50", "ACH_FUSION_30", "ACH_EXECUTE_100",
            "ACH_BURN_999", "ACH_POISON_999", "ACH_ZERO_COST_WIN", "ACH_NO_RELIC_WIN", "ACH_ALL_CLASS_WIN",
        };

        private GameDataLoadResult _data;

        [SetUp]
        public void SetUp()
        {
            _data = GameDataLoader.Load(StageOneBattleSim.Data());
        }

        // ---------- helpers ----------

        private static RunState Start(PlayerProfile profile, string classId, string runId, RunSettlementLedger ledger = null)
        {
            var start = ClassSelectionFlow.TryStartNewRun(runId, 3402, classId, RunStartProfile.FromProfile(profile, null, ledger));
            Assert.IsTrue(start.Started, classId + ": " + start.Status);
            start.Run.TutorialEnabled = false;
            return start.Run;
        }

        private static void ConfirmAndComplete(RunState run)
        {
            string nodeId = run.CurrentNodeId;
            Assert.IsTrue(RunProgression.TryConfirmNodeEffect(run, run.RunId, nodeId, "Imp034b:" + nodeId, out _, out var st, "Imp034b"), st.ToString());
            Assert.IsTrue(RunFlow.TryCompleteNode(run, run.RunId, nodeId, out var result), result?.Status.ToString());
        }

        private static void CompleteNodes(RunState run, int count)
        {
            for (int i = 0; i < count; i++) ConfirmAndComplete(run);
        }

        private static RunState Win(PlayerProfile profile, string classId, string runId)
        {
            var run = Start(profile, classId, runId);
            int guard = 0;
            while (run.Outcome == RunOutcome.InProgress && guard++ < 60) ConfirmAndComplete(run);
            Assert.AreEqual(RunOutcome.Victory, run.Outcome);
            return run;
        }

        private static RunSettlementReceipt Settle(PlayerProfile profile, RunState run, RunSettlementLedger ledger = null)
        {
            ledger = ledger ?? new RunSettlementLedger();
            if (run.EndConfirmation == null)
                Assert.AreEqual(RunEndStatus.Confirmed, RunEndFlow.TryConfirmEnd(run, run.RunId, out _));
            Assert.AreEqual(RunSettlementStatus.Pending, RunSettlementFlow.TryBegin(ledger, run, run.RunId, out _));
            Assert.AreEqual(RunSettlementStatus.Settled, RunSettlementFlow.TryComplete(ledger, profile, run.EndConfirmation.SettlementKey, out var receipt));
            return receipt;
        }

        private static RunSettlementTarget Target(RunState run)
        {
            if (run.EndConfirmation == null)
                Assert.AreEqual(RunEndStatus.Confirmed, RunEndFlow.TryConfirmEnd(run, run.RunId, out _));
            var ledger = new RunSettlementLedger();
            Assert.AreEqual(RunSettlementStatus.Pending, RunSettlementFlow.TryBegin(ledger, run, run.RunId, out var target));
            return target;
        }

        private static string Snapshot(PlayerProfile p) =>
            string.Join(",", p.UnlockedClassIds) + "|" + p.IsNeuConditionAchieved + "|"
            + string.Join(",", p.ClassClears.Select(c => c.ClassId + "/" + c.DifficultyId + "=" + c.VictoryCount)) + "|"
            + p.VictoryCount + "/" + p.DefeatCount + "/" + p.ForfeitCount + "|" + p.LastSettledRunId + "|" + p.SettledRunCount + "|"
            + string.Join(",", p.AchievementIds);

        // ========== A. 지원 범위 (U13-6, T13-30) ==========

        [Test]
        public void A01_NewProfile_HasNoAchievements_AndTheCollectionIsReadOnly()
        {
            var profile = PlayerProfile.New();
            Assert.IsEmpty(profile.AchievementIds);
            Assert.IsFalse(profile.HasAchievement(F1));
            Assert.IsFalse(profile.HasAchievement(null));
            Assert.Throws<NotSupportedException>(() => ((IList<string>)profile.AchievementIds).Add(F1));
        }

        // ========== B. 평가 조건과 경계 (PM-05, T13-27) ==========

        [Test]
        public void B01_FirstVictory_GrantsBothF1AndF5_OnTheApplicationAndReceipt()
        {
            var profile = PlayerProfile.New();
            var receipt = Settle(profile, Win(profile, "NEC", "RUN-034B-WIN"));
            CollectionAssert.AreEqual(new[] { F1, F5 }, receipt.NewAchievementIds.ToArray(), "복수 업적 동시 충족");
            CollectionAssert.AreEqual(new[] { "ELE" }, receipt.NewUnlockIds.ToArray(), "해금은 기존대로");
            CollectionAssert.AreEqual(new[] { F1, F5 }, profile.AchievementIds.ToArray());
            Assert.IsTrue(profile.HasAchievement(F1) && profile.HasAchievement(F5));
        }

        [Test]
        public void B02_DefeatBeforeFloorOneIsComplete_GrantsNothing_AtTheBoundary()
        {
            var profile = PlayerProfile.New();
            var run = Start(profile, "NEC", "RUN-034B-F1-8");
            CompleteNodes(run, RunMap.NodesPerFloor - 1); // 1층 9노드 중 8노드: 경계 직전
            run.RecordEmptyDeckDefeat("SHOP:F1-N9:REMOVE");
            Assert.AreEqual(RunOutcome.Defeat, run.Outcome);
            Assert.IsEmpty(Settle(profile, run).NewAchievementIds, "미완료 층 제외");
            Assert.IsEmpty(profile.AchievementIds);
            Assert.AreEqual(1, profile.DefeatCount, "누계는 기존대로");
        }

        [Test]
        public void B03_DefeatOrForfeitAfterFloorOneIsComplete_GrantsF1Only_NeverF5()
        {
            var lost = PlayerProfile.New();
            var deck = Start(lost, "NEC", "RUN-034B-F1-DEF");
            CompleteNodes(deck, RunMap.NodesPerFloor); // 1층 정상 완료
            deck.RecordEmptyDeckDefeat("SHOP:F2-N1:REMOVE");
            CollectionAssert.AreEqual(new[] { F1 }, Settle(lost, deck).NewAchievementIds.ToArray(), "이후 패배여도 완료 층 업적 인정");

            var quitter = PlayerProfile.New();
            var quit = Start(quitter, "NEC", "RUN-034B-F1-QUIT");
            CompleteNodes(quit, RunMap.NodesPerFloor + 3);
            RunLifecycle.Forfeit(quit);
            CollectionAssert.AreEqual(new[] { F1 }, Settle(quitter, quit).NewAchievementIds.ToArray(), "포기여도 완료 층 업적 인정");

            Assert.IsFalse(lost.HasAchievement(F5) || quitter.HasAchievement(F5), "최종 클리어 업적은 정상 승리만");
            Assert.IsEmpty(lost.ClassClears);
            CollectionAssert.AreEqual(new[] { "NEC" }, quitter.UnlockedClassIds.ToArray(), "업적은 해금을 만들지 않는다");
        }

        [Test]
        public void B04_HpZeroDefeatAndEarlyForfeit_GrantNothing()
        {
            var profile = PlayerProfile.New();
            var hp = Start(profile, "NEC", "RUN-034B-HP0");
            var ctx = RunBattle.Start(hp, _data);
            ctx.Player.CurrentHP = 1;
            ctx.ExecuteJudgment(new JudgmentInputRecord("Imp034bDie", ctx.Player.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction { Source = c.Enemies.First(), Target = c.Player, BaseDamage = 9999, IgnoreShield = true, IgnoreDefense = true }),
                JudgmentInputKind.System);
            RunBattle.Finish(hp, ctx);
            Assert.IsEmpty(Settle(profile, hp).NewAchievementIds);

            var quit = Start(profile, "NEC", "RUN-034B-QUIT0");
            RunLifecycle.Forfeit(quit);
            Assert.IsEmpty(Settle(profile, quit).NewAchievementIds);
            Assert.IsEmpty(profile.AchievementIds);
        }

        [Test]
        public void B05_EmergencyStop_IsNotSettled_AndGrantsNothing()
        {
            var profile = PlayerProfile.New();
            var run = Start(profile, "NEC", "RUN-034B-EMERG");
            CompleteNodes(run, RunMap.NodesPerFloor); // 1층 완료 뒤 비상 중단
            var ctx = RunBattle.Start(run, _data);
            ctx.ExecuteJudgment(new JudgmentInputRecord("Imp034bEmergency", ctx.Player.EntityId),
                c => c.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "Imp034bDepth", _ => { }) { TriggerDepth = BattleLimits.MaxTriggerDepth + 1 }),
                JudgmentInputKind.Player);
            Assert.AreEqual(BattleOutcome.EmergencyStopped, ctx.Outcome);
            Assert.AreEqual(RunSettlementStatus.RunNotEnded, RunSettlementFlow.TryBegin(new RunSettlementLedger(), run, run.RunId, out _));
            Assert.IsEmpty(profile.AchievementIds, "시스템 오류 자체로 업적 없음");
        }

        [Test]
        public void B06_FloorOneBossBeatenOrEffectConfirmed_WithoutNodeCompletion_GrantsNoF1()
        {
            // 보스 전투 승리만 확정되고 노드 완료(`RD-11` P03 ②)가 없으면 정상 완료 표식이 아니다 (PM-05)
            var bossOnly = PlayerProfile.New();
            var boss = Start(bossOnly, "NEC", "RUN-034B-F1-BOSS");
            CompleteNodes(boss, RunMap.NodesPerFloor - 1);
            Assert.AreEqual(RunMap.NodesPerFloor, boss.Node, "1층 보스 노드");
            var ctx = RunBattle.Start(boss, _data);
            ctx.ExecuteJudgment(new JudgmentInputRecord("Imp034bBossKill", ctx.Player.EntityId),
                c => { foreach (var e in c.Enemies.ToList()) c.Queue.EnqueueMain(new DamageAction { Source = c.Player, Target = e, BaseDamage = 9999, IgnoreShield = true, IgnoreDefense = true }); },
                JudgmentInputKind.System);
            Assert.AreEqual(BattleOutcome.Victory, ctx.Outcome);
            RunBattle.Finish(boss, ctx);
            Assert.IsFalse(boss.IsNodeCompleted(boss.CurrentNodeId), "보스 처치만, 노드 완료 미확정");
            RunLifecycle.Forfeit(boss);
            var bossReceipt = Settle(bossOnly, boss);
            CollectionAssert.IsEmpty(bossReceipt.RecordDiff.NormallyCompletedFloors);
            Assert.IsEmpty(bossReceipt.NewAchievementIds);

            // 마지막 노드 효과(①)만 확정되고 노드 완료(②)가 없으면 F1 미달성
            var effectOnly = PlayerProfile.New();
            var effect = Start(effectOnly, "NEC", "RUN-034B-F1-EFFECT");
            CompleteNodes(effect, RunMap.NodesPerFloor - 1);
            string last = effect.CurrentNodeId;
            Assert.IsTrue(RunProgression.TryConfirmNodeEffect(effect, effect.RunId, last, "Imp034b:" + last, out _, out var st, "Imp034b"), st.ToString());
            Assert.IsFalse(effect.IsNodeCompleted(last));
            RunLifecycle.Forfeit(effect);
            Assert.IsEmpty(Settle(effectOnly, effect).NewAchievementIds);
            Assert.IsEmpty(bossOnly.AchievementIds.Concat(effectOnly.AchievementIds));
        }

        // ========== C. 최초 1회와 보존 (U13-6, T13-17·30) ==========

        [Test]
        public void C01_LaterRuns_NeverRegrantAnAchievement_AndKeepEarlierOnes()
        {
            var profile = PlayerProfile.New();
            var deck = Start(profile, "NEC", "RUN-034B-C-DEF");
            CompleteNodes(deck, RunMap.NodesPerFloor);
            deck.RecordEmptyDeckDefeat("SHOP:F2-N1:REMOVE");
            CollectionAssert.AreEqual(new[] { F1 }, Settle(profile, deck).NewAchievementIds.ToArray());

            CollectionAssert.AreEqual(new[] { F5 }, Settle(profile, Win(profile, "NEC", "RUN-034B-C-W1")).NewAchievementIds.ToArray(), "F1은 이미 있어 F5만 신규");
            Assert.IsEmpty(Settle(profile, Win(profile, "NEC", "RUN-034B-C-W2")).NewAchievementIds, "재클리어는 신규 업적 없음");
            Assert.IsEmpty(Settle(profile, Win(profile, "ELE", "RUN-034B-C-W3")).NewAchievementIds, "다른 클래스 승리도 정의 ID당 최초 1회");
            CollectionAssert.AreEqual(new[] { F1, F5 }, profile.AchievementIds.ToArray(), "기존 달성 보존");
            Assert.AreEqual(3, profile.VictoryCount);
        }

        [Test]
        public void C02_HeldAchievements_AreNeverGranted_EvenAfterAllFourClassesWin()
        {
            var profile = PlayerProfile.New();
            foreach (var cls in new[] { "NEC", "ELE", "BEA", "HOL" })
                Settle(profile, Win(profile, cls, "RUN-034B-ALL-" + cls));
            Assert.IsTrue(profile.IsNeuConditionAchieved, "NEU 조건 기록 회귀");
            Assert.AreEqual(RunStartStatus.ClassNotPlayable, ClassSelectionFlow.CheckStart("R", "NEU", RunStartProfile.FromProfile(profile)));
            CollectionAssert.AreEqual(new[] { F1, F5 }, profile.AchievementIds.ToArray());
            foreach (var id in Held) Assert.IsFalse(profile.HasAchievement(id), id + " 검증·승인 전 신규 지급 0");
        }

        // ========== D. 정산 중복·충돌·원자성 (S02, SAVE-P2, T13-19) ==========

        [Test]
        public void D01_SameKeyReplay_ReturnsTheFirstAchievements_WithoutDoubling()
        {
            var profile = PlayerProfile.New();
            var run = Win(profile, "NEC", "RUN-034B-D1");
            var target = Target(run);
            Assert.IsTrue(profile.TryApply(target, out var first));
            CollectionAssert.AreEqual(new[] { F1, F5 }, first.NewAchievementIds.ToArray());
            string after = Snapshot(profile);

            Assert.IsTrue(profile.TryApply(target, out var again));
            Assert.AreSame(first, again, "같은 키는 최초 결과");
            Assert.IsTrue(profile.TryApply(Target(run), out var rebuilt), "새 장부의 같은 키");
            Assert.AreSame(first, rebuilt);
            Assert.AreEqual(after, Snapshot(profile), "업적·누계 중복 0");
        }

        [Test]
        public void D02_ConflictingKeyAndEarlierRunReuse_AreRefused_WithoutTouchingAchievements()
        {
            var profile = PlayerProfile.New();
            var deck = Start(profile, "NEC", "RUN-034B-D2-A");
            CompleteNodes(deck, RunMap.NodesPerFloor);
            deck.RecordEmptyDeckDefeat("SHOP:F2-N1:REMOVE");
            Settle(profile, deck);
            Settle(profile, Start(profile, "NEC", "RUN-034B-D2-B").Let(r => RunLifecycle.Forfeit(r)));
            string before = Snapshot(profile);

            // 같은 RunId로 다시 만든 승리 런(다른 종료 키)
            var conflict = ClassSelectionFlow.TryStartNewRun("RUN-034B-D2-A", 9, "NEC", RunStartProfile.FromMeta(MetaSaveDTO.New())).Run;
            conflict.TutorialEnabled = false;
            int guard = 0;
            while (conflict.Outcome == RunOutcome.InProgress && guard++ < 60) ConfirmAndComplete(conflict);
            Assert.AreEqual(RunOutcome.Victory, conflict.Outcome);
            Assert.IsFalse(profile.TryApply(Target(conflict), out var refused));
            Assert.IsNull(refused);
            Assert.AreEqual(before, Snapshot(profile), "이전 런 ID 재사용·상충 키는 F5를 만들지 않는다");
        }

        [Test]
        public void D03_CommitFailureOrException_KeepsAchievementsAndPending_AndTheRetryGrantsOnce()
        {
            int calls = 0;
            var profile = PlayerProfile.New(candidate =>
            {
                calls++;
                if (calls == 1) return false;
                if (calls == 2) throw new InvalidOperationException("Imp034b commit failure");
                return true;
            });
            var run = Win(profile, "NEC", "RUN-034B-D3");
            RunEndFlow.TryConfirmEnd(run, run.RunId, out var end);
            var ledger = new RunSettlementLedger();
            RunSettlementFlow.TryBegin(ledger, run, run.RunId, out var target);
            string before = Snapshot(profile);

            Assert.AreEqual(RunSettlementStatus.ProfileApplyFailed, RunSettlementFlow.TryComplete(ledger, profile, end.SettlementKey, out _));
            Assert.AreEqual(before, Snapshot(profile));
            Assert.Throws<InvalidOperationException>(() => RunSettlementFlow.TryComplete(ledger, profile, end.SettlementKey, out _));
            Assert.AreEqual(before, Snapshot(profile), "실패·예외 뒤 업적 부분 반영 없음");
            Assert.AreSame(target, ledger.PendingTarget);
            Assert.AreEqual(RunStartStatus.PendingSettlement, ClassSelectionFlow.CheckStart("RUN-NEXT", "NEC", RunStartProfile.FromProfile(profile, null, ledger)));

            Assert.AreEqual(RunSettlementStatus.Settled, RunSettlementFlow.TryComplete(ledger, profile, end.SettlementKey, out var receipt));
            CollectionAssert.AreEqual(new[] { F1, F5 }, receipt.NewAchievementIds.ToArray());
            CollectionAssert.AreEqual(new[] { F1, F5 }, profile.AchievementIds.ToArray(), "재시도 반영은 정확히 1회");
            Assert.AreEqual(1, profile.VictoryCount);
        }

        [Test]
        public void D04_ReentrantApplyDuringCommit_IsRefused_SoOuterAchievementsAreNotLost()
        {
            PlayerProfile profile = null;
            RunSettlementTarget inner = null;
            bool? innerResult = null;
            profile = PlayerProfile.New(candidate =>
            {
                if (innerResult == null) innerResult = profile.TryApply(inner, out _);
                return true;
            });
            var outer = Target(Win(profile, "NEC", "RUN-034B-D4-OUT"));
            var other = Start(profile, "NEC", "RUN-034B-D4-IN");
            CompleteNodes(other, RunMap.NodesPerFloor);
            RunLifecycle.Forfeit(other);
            inner = Target(other);

            Assert.IsTrue(profile.TryApply(outer, out var applied));
            Assert.AreEqual(false, innerResult, "커밋 중 재진입 반영 거부");
            CollectionAssert.AreEqual(new[] { F1, F5 }, applied.NewAchievementIds.ToArray());
            CollectionAssert.AreEqual(new[] { F1, F5 }, profile.AchievementIds.ToArray());
            Assert.AreEqual(1, profile.SettledRunCount);

            Assert.IsTrue(profile.TryApply(inner, out var later), "보호 해제 뒤 정상 정산");
            Assert.IsEmpty(later.NewAchievementIds, "F1은 이미 보유");
        }

        [Test]
        public void D05_LockedClassRunFromAnotherPath_GrantsNoAchievements()
        {
            var profile = PlayerProfile.New();
            var meta = MetaSaveDTO.New();
            meta.UnlockedClasses.Add("ELE");
            var start = ClassSelectionFlow.TryStartNewRun("RUN-034B-D5", 3402, "ELE", RunStartProfile.FromMeta(meta));
            Assert.IsTrue(start.Started);
            var run = start.Run;
            run.TutorialEnabled = false;
            int guard = 0;
            while (run.Outcome == RunOutcome.InProgress && guard++ < 60) ConfirmAndComplete(run);
            Assert.AreEqual(RunOutcome.Victory, run.Outcome);
            string before = Snapshot(profile);
            Assert.IsFalse(profile.TryApply(Target(run), out _));
            Assert.AreEqual(before, Snapshot(profile));
            Assert.IsEmpty(profile.AchievementIds);
        }
    }

    internal static class Imp034bTestExtensions
    {
        public static RunState Let(this RunState run, Action<RunState> action)
        {
            action(run);
            return run;
        }
    }
}
