using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-034A (#185) 프로필·클래스 해금 계약 (RP-06-F50·F91·F92·F98·F110, `RD-13` §2 C01~C03·§3 D02·§5 S02·§7 U13-5, `RD-19` §4·§7 SAVE-P2).
    /// 업적 평가는 IMP-034B, 실제 파일 저장·복구는 IMP-048 책임이다.
    /// </summary>
    [Category("IMP_034A")]
    public class Imp034aProfileClassUnlockContractTests
    {
        private GameDataLoadResult _data;

        [SetUp]
        public void SetUp()
        {
            _data = GameDataLoader.Load(StageOneBattleSim.Data());
        }

        // ---------- helpers ----------

        private static RunState Start(PlayerProfile profile, string classId, string runId, RunSettlementLedger ledger = null)
        {
            var start = ClassSelectionFlow.TryStartNewRun(runId, 3401, classId, RunStartProfile.FromProfile(profile, null, ledger));
            Assert.IsTrue(start.Started, classId + ": " + start.Status);
            start.Run.TutorialEnabled = false;
            return start.Run;
        }

        private static void ConfirmAndComplete(RunState run)
        {
            string nodeId = run.CurrentNodeId;
            Assert.IsTrue(RunProgression.TryConfirmNodeEffect(run, run.RunId, nodeId, "Imp034a:" + nodeId, out _, out var st, "Imp034a"), st.ToString());
            Assert.IsTrue(RunFlow.TryCompleteNode(run, run.RunId, nodeId, out var result), result?.Status.ToString());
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
            + p.VictoryCount + "/" + p.DefeatCount + "/" + p.ForfeitCount + "|" + p.LastSettledRunId + "|" + p.SettledRunCount;

        // ========== A. 신규 프로필 (C01, F91) ==========

        [Test]
        public void A01_NewProfile_OpensOnlyNec_WithNoRecords_AndRefusesLockedAndNeuStarts()
        {
            var profile = PlayerProfile.New();
            CollectionAssert.AreEqual(new[] { "NEC" }, profile.UnlockedClassIds.ToArray());
            Assert.IsFalse(profile.IsNeuConditionAchieved);
            Assert.IsEmpty(profile.ClassClears);
            Assert.AreEqual(0, profile.VictoryCount + profile.DefeatCount + profile.ForfeitCount);
            Assert.IsNull(profile.LastSettledRunId);
            Assert.AreEqual(0, profile.SettledRunCount);

            var start = RunStartProfile.FromProfile(profile);
            Assert.AreEqual(RunStartStatus.Started, ClassSelectionFlow.CheckStart("R1", "NEC", start));
            foreach (var locked in new[] { "ELE", "BEA", "HOL" })
                Assert.AreEqual(RunStartStatus.ClassLocked, ClassSelectionFlow.CheckStart("R1", locked, start));
            Assert.AreEqual(RunStartStatus.ClassNotPlayable, ClassSelectionFlow.CheckStart("R1", "NEU", start));
            Assert.IsEmpty(start.UnlockedCards, "카드 해금 없음 (F91)");
            Assert.IsEmpty(start.UnlockedRelics, "유물 해금 없음 (F91)");

            Assert.Throws<NotSupportedException>(() => ((IList<string>)profile.UnlockedClassIds).Add("ELE"));
            Assert.Throws<NotSupportedException>(() => ((IList<PlayerClassClearRecord>)profile.ClassClears).Clear());
            Assert.AreEqual(RunStartStatus.ProfileUnavailable, ClassSelectionFlow.CheckStart("R1", "NEC", RunStartProfile.FromProfile(null)));
        }

        // ========== B. 종료 유형별 기록 (U13-5, C02, E03) ==========

        [Test]
        public void B01_NecVictory_RecordsTheClear_AndOpensEleOnce()
        {
            var profile = PlayerProfile.New();
            var run = Win(profile, "NEC", "RUN-034A-NEC-1");
            var receipt = Settle(profile, run);

            CollectionAssert.AreEqual(new[] { "ELE" }, receipt.NewUnlockIds.ToArray());
            CollectionAssert.AreEqual(new[] { "ACH_CLEAR_F1", "ACH_CLEAR_F5" }, receipt.NewAchievementIds.ToArray(), "첫 정상 승리의 업적 (IMP-034B, U13-6·PM-05)");
            CollectionAssert.AreEqual(new[] { "NEC", "ELE" }, profile.UnlockedClassIds.ToArray());
            Assert.AreEqual(1, profile.GetClearCount("NEC", RunDifficulty.NormalId));
            Assert.AreEqual(0, profile.GetClearCount("NEC", "DIFF.OTHER"));
            Assert.AreEqual(1, profile.VictoryCount);
            Assert.AreEqual(run.RunId, profile.LastSettledRunId);
            Assert.IsTrue(profile.IsRunSettled(run.RunId));
        }

        [Test]
        public void B02_HpZeroDeckZeroAndForfeit_AreTalliedByType_WithoutClearsOrUnlocks()
        {
            var profile = PlayerProfile.New();

            var hp = Start(profile, "NEC", "RUN-034A-HP0");
            var ctx = RunBattle.Start(hp, _data);
            ctx.Player.CurrentHP = 1;
            ctx.ExecuteJudgment(new JudgmentInputRecord("Imp034aDie", ctx.Player.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction { Source = c.Enemies.First(), Target = c.Player, BaseDamage = 9999, IgnoreShield = true, IgnoreDefense = true }),
                JudgmentInputKind.System);
            RunBattle.Finish(hp, ctx);
            Assert.IsEmpty(Settle(profile, hp).NewUnlockIds);

            var deck = Start(profile, "NEC", "RUN-034A-DECK0");
            for (int i = 0; i < 9; i++) ConfirmAndComplete(deck); // 1층 정상 완료 뒤 패배
            deck.RecordEmptyDeckDefeat("SHOP:F2-N1:REMOVE");
            Assert.IsEmpty(Settle(profile, deck).NewUnlockIds);

            var quit = Start(profile, "NEC", "RUN-034A-QUIT");
            RunLifecycle.Forfeit(quit);
            Assert.IsEmpty(Settle(profile, quit).NewUnlockIds);

            Assert.AreEqual(0, profile.VictoryCount);
            Assert.AreEqual(2, profile.DefeatCount);
            Assert.AreEqual(1, profile.ForfeitCount);
            Assert.IsEmpty(profile.ClassClears, "승리 전용 기록은 정상 승리만");
            CollectionAssert.AreEqual(new[] { "NEC" }, profile.UnlockedClassIds.ToArray(), "패배·포기는 해금 없음");
            Assert.AreEqual(3, profile.SettledRunCount);
        }

        [Test]
        public void B03_EmergencyStop_IsNotSettled_AndLeavesTheProfileUnchanged()
        {
            var profile = PlayerProfile.New();
            var run = Start(profile, "NEC", "RUN-034A-EMERG");
            var ctx = RunBattle.Start(run, _data);
            ctx.ExecuteJudgment(new JudgmentInputRecord("Imp034aEmergency", ctx.Player.EntityId),
                c => c.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "Imp034aDepth", _ => { }) { TriggerDepth = BattleLimits.MaxTriggerDepth + 1 }),
                JudgmentInputKind.Player);
            Assert.AreEqual(BattleOutcome.EmergencyStopped, ctx.Outcome);
            string before = Snapshot(profile);
            Assert.AreEqual(RunSettlementStatus.RunNotEnded, RunSettlementFlow.TryBegin(new RunSettlementLedger(), run, run.RunId, out _));
            Assert.AreEqual(before, Snapshot(profile));
        }

        // ========== C. 순차 해금과 NEU (F92·F50·F110, C02·C03, T13-02~04) ==========

        [Test]
        public void C01_SequentialUnlock_NecEleBeaHol_ThenNeuConditionIsKept_ButNeuCannotStart()
        {
            var profile = PlayerProfile.New();
            CollectionAssert.AreEqual(new[] { "ELE" }, Settle(profile, Win(profile, "NEC", "RUN-034A-C-NEC")).NewUnlockIds.ToArray());
            Assert.AreEqual(RunStartStatus.ClassLocked, ClassSelectionFlow.CheckStart("R", "BEA", RunStartProfile.FromProfile(profile)), "ELE 클리어 전 BEA 잠김");
            CollectionAssert.AreEqual(new[] { "BEA" }, Settle(profile, Win(profile, "ELE", "RUN-034A-C-ELE")).NewUnlockIds.ToArray());
            CollectionAssert.AreEqual(new[] { "HOL" }, Settle(profile, Win(profile, "BEA", "RUN-034A-C-BEA")).NewUnlockIds.ToArray());
            Assert.IsFalse(profile.IsNeuConditionAchieved, "HOL 클리어 전 NEU 미달성");
            var hol = Settle(profile, Win(profile, "HOL", "RUN-034A-C-HOL"));
            CollectionAssert.AreEqual(new[] { "NEU" }, hol.NewUnlockIds.ToArray(), "NEU 최초 달성은 영수증에 한 번");

            Assert.IsTrue(profile.IsNeuConditionAchieved);
            CollectionAssert.AreEqual(new[] { "NEC", "ELE", "BEA", "HOL", "NEU" }, profile.UnlockedClassIds.ToArray());
            var start = RunStartProfile.FromProfile(profile);
            Assert.AreEqual(RunStartStatus.ClassNotPlayable, ClassSelectionFlow.CheckStart("R", "NEU", start), "MVP NEU 플레이 불가");
            foreach (var c in new[] { "NEC", "ELE", "BEA", "HOL" })
            {
                Assert.AreEqual(RunStartStatus.Started, ClassSelectionFlow.CheckStart("R", c, start));
                Assert.AreEqual(1, profile.GetClearCount(c, RunDifficulty.NormalId));
            }

            // 반복 클리어는 횟수만 늘고 신규 해금·NEU 신규 표시가 없다 (T13-03·04)
            var again = Settle(profile, Win(profile, "HOL", "RUN-034A-C-HOL2"));
            Assert.IsEmpty(again.NewUnlockIds);
            Assert.AreEqual(2, profile.GetClearCount("HOL", RunDifficulty.NormalId));
            Assert.AreEqual(5, profile.VictoryCount);
        }

        [Test]
        public void C02_ReclearingAnUnlockedChainStep_AddsNoUnlock_AndWinningAgainBeforeTheNextStepDoesNothingExtra()
        {
            var profile = PlayerProfile.New();
            Settle(profile, Win(profile, "NEC", "RUN-034A-R1"));
            var second = Settle(profile, Win(profile, "NEC", "RUN-034A-R2"));
            Assert.IsEmpty(second.NewUnlockIds, "ELE 이미 개방");
            Assert.AreEqual(2, profile.GetClearCount("NEC", RunDifficulty.NormalId));
            CollectionAssert.AreEqual(new[] { "NEC", "ELE" }, profile.UnlockedClassIds.ToArray(), "NEC만 반복 클리어해도 BEA·NEU 없음");
            Assert.IsFalse(profile.IsNeuConditionAchieved);
        }

        // ========== D. 중복 정산·원자성 (S02 PM-04, SAVE-P2, T13-19) ==========

        [Test]
        public void D01_SameKeyApplies_RecordOnce_AndReturnTheFirstApplication()
        {
            var profile = PlayerProfile.New();
            var target = Target(Win(profile, "NEC", "RUN-034A-D1"));
            Assert.IsTrue(profile.TryApply(target, out var first));
            string after = Snapshot(profile);
            Assert.IsTrue(profile.TryApply(target, out var second));
            Assert.AreSame(first, second);
            Assert.IsTrue(profile.TryGetApplied(target.Key, out var stored));
            Assert.AreSame(first, stored);
            Assert.AreEqual(after, Snapshot(profile), "기록·해금 한 번만");
            CollectionAssert.AreEqual(new[] { "ELE" }, second.NewUnlockIds.ToArray());
            Assert.IsFalse(profile.TryGetApplied(new RunSettlementKey("RUN-034A-NONE", RunOutcome.Victory, "F5-N9"), out var none));
            Assert.IsNull(none);
        }

        [Test]
        public void D02_TheSameRunIdWithAnotherEnd_AndInvalidInput_AreRefusedWithoutChange()
        {
            var profile = PlayerProfile.New();
            var won = Win(profile, "NEC", "RUN-034A-D2");
            Assert.IsTrue(profile.TryApply(Target(won), out _));
            string before = Snapshot(profile);

            var sameId = ClassSelectionFlow.TryStartNewRun("RUN-034A-D2", 9, "NEC", RunStartProfile.FromMeta(MetaSaveDTO.New())).Run; // 이전 콜백 등 같은 ID의 다른 종료
            RunLifecycle.Forfeit(sameId);
            Assert.IsFalse(profile.TryApply(Target(sameId), out var conflict));
            Assert.IsNull(conflict);
            Assert.IsFalse(profile.TryApply(null, out _));
            Assert.AreEqual(before, Snapshot(profile));
        }

        [Test]
        public void D03_CommitFailure_LeavesTheProfileAndPendingSettlementIntact_ThenTheSameKeyRetriesOnce()
        {
            bool allow = false;
            int commits = 0;
            var profile = PlayerProfile.New(candidate =>
            {
                commits++;
                Assert.IsTrue(candidate.IsClassUnlocked("ELE"), "후보에는 기록·해금·완료 키가 함께 있다");
                Assert.AreEqual(1, candidate.VictoryCount);
                Assert.AreEqual(1, candidate.SettledRunCount);
                return allow;
            });
            var run = Win(profile, "NEC", "RUN-034A-D3");
            RunEndFlow.TryConfirmEnd(run, run.RunId, out var end);
            var ledger = new RunSettlementLedger();
            RunSettlementFlow.TryBegin(ledger, run, run.RunId, out var target);
            string before = Snapshot(profile);

            Assert.AreEqual(RunSettlementStatus.ProfileApplyFailed, RunSettlementFlow.TryComplete(ledger, profile, end.SettlementKey, out var failed));
            Assert.IsNull(failed);
            Assert.AreEqual(before, Snapshot(profile), "부분 반영 없음");
            Assert.IsFalse(profile.TryGetApplied(end.SettlementKey, out _));
            Assert.AreSame(target, ledger.PendingTarget);
            Assert.AreEqual(RunStartStatus.PendingSettlement, ClassSelectionFlow.CheckStart("RUN-NEXT", "NEC", RunStartProfile.FromProfile(profile, null, ledger)));

            allow = true;
            Assert.AreEqual(RunSettlementStatus.Settled, RunSettlementFlow.TryComplete(ledger, profile, end.SettlementKey, out var receipt));
            CollectionAssert.AreEqual(new[] { "ELE" }, receipt.NewUnlockIds.ToArray());
            Assert.AreEqual(1, profile.VictoryCount);
            Assert.AreEqual(2, commits);
        }

        [Test]
        public void D04_AfterSeveralRuns_AnEarlierRunsRepeat_RestoresItsFirstUnlockList_WithoutReapplying()
        {
            var profile = PlayerProfile.New();
            var first = Win(profile, "NEC", "RUN-034A-D4-1");
            Settle(profile, first);
            var second = Start(profile, "ELE", "RUN-034A-D4-2");
            RunLifecycle.Forfeit(second);
            Settle(profile, second);
            string before = Snapshot(profile);

            // 영수증 기록이 없는 새 장부(예: 프로필 반영 후·런 종료 기록 전 중단, SAVE-P2)로 같은 키를 다시 정산
            var ledger = new RunSettlementLedger();
            Assert.AreEqual(RunSettlementStatus.Pending, RunSettlementFlow.TryBegin(ledger, first, first.RunId, out _));
            Assert.AreEqual(RunSettlementStatus.Settled, RunSettlementFlow.TryComplete(ledger, profile, first.EndConfirmation.SettlementKey, out var restored));
            CollectionAssert.AreEqual(new[] { "ELE" }, restored.NewUnlockIds.ToArray(), "최초 확정 목록 복원");
            Assert.AreEqual(before, Snapshot(profile), "재지급 없음");
            Assert.AreEqual(2, profile.SettledRunCount);
            Assert.AreEqual(second.RunId, profile.LastSettledRunId);
            Assert.AreEqual(RunStartStatus.RunIdInUse, ClassSelectionFlow.CheckStart(first.RunId, "NEC", RunStartProfile.FromProfile(profile)),
                "마지막이 아닌 이전 정산 런 ID도 재사용 거부 (LastSettledRunId 하나로는 부족)");
        }

        // ========== E. 런 시작 연계 (IMP-028, C01) ==========

        [Test]
        public void E01_StartProfilesSnapshotUnlocks_WhileSettledIdsAndPendingSettlementsAreLive()
        {
            var profile = PlayerProfile.New();
            var ledger = new RunSettlementLedger();
            var early = RunStartProfile.FromProfile(profile, null, ledger);
            var running = Start(profile, "NEC", "RUN-034A-E1", ledger);
            var relicsAtStart = running.UnlockedRelicsAtStart.ToArray();

            int guard = 0;
            while (running.Outcome == RunOutcome.InProgress && guard++ < 60) ConfirmAndComplete(running);
            RunEndFlow.TryConfirmEnd(running, running.RunId, out var end);
            RunSettlementFlow.TryBegin(ledger, running, running.RunId, out _);
            Assert.AreEqual(RunStartStatus.PendingSettlement, ClassSelectionFlow.CheckStart("RUN-NEXT", "NEC", early), "이전 프로필도 정산 대기 차단");
            var blocked = ClassSelectionFlow.TryStartNewRun("RUN-NEXT", 1, "NEC", early);
            Assert.IsNull(blocked.Run);

            RunSettlementFlow.TryComplete(ledger, profile, end.SettlementKey, out _);
            Assert.AreEqual(RunStartStatus.ClassLocked, ClassSelectionFlow.CheckStart("RUN-NEXT", "ELE", early), "이전 스냅샷의 해금은 불변");
            var fresh = RunStartProfile.FromProfile(profile, null, new RunSettlementLedger());
            Assert.AreEqual(RunStartStatus.Started, ClassSelectionFlow.CheckStart("RUN-NEXT", "ELE", fresh), "새 조회는 최신 해금");
            Assert.AreEqual(RunStartStatus.RunIdInUse, ClassSelectionFlow.CheckStart(running.RunId, "NEC", fresh), "장부가 없어도 프로필의 정산 런 ID 재사용 거부");
            CollectionAssert.AreEqual(relicsAtStart, running.UnlockedRelicsAtStart.ToArray(), "진행했던 런의 시작 스냅샷 불변");
            var beforeSettle = RunStartProfile.FromProfile(profile);
            var quit = Start(profile, "NEC", "RUN-034A-E1-QUIT");
            RunLifecycle.Forfeit(quit);
            Settle(profile, quit);
            Assert.AreEqual(quit.RunId, beforeSettle.LastSettledRunId, "마지막 정산 런 ID는 조회 시점 값");

            var ele = ClassSelectionFlow.TryStartNewRun("RUN-034A-E1-ELE", 2, "ELE", fresh);
            Assert.IsTrue(ele.Started);
            Assert.AreEqual("ELE", ele.Run.StartClass);
            Assert.AreEqual(80, ele.Run.MaxHp);
            Assert.AreEqual(10, ele.Run.Deck.Count);
            Assert.AreEqual(RunDifficulty.NormalId, ele.Run.DifficultyId);
        }
        // ========== PM-CHECK-01: 이 프로필에서 잠긴 클래스의 정산 (F92, C01·C02, SAVE-P2 불일치 → 지급 없음) ==========

        /// <summary>다른 프로필·레거시 메타 경로로 시작한 런. 이 프로필의 개방 자격 없이 만들어진 실제 정산 대상이다.</summary>
        private static RunState StartElsewhere(string classId, string runId)
        {
            var meta = MetaSaveDTO.New();
            meta.UnlockedClasses.AddRange(new[] { "ELE", "BEA", "HOL" });
            var start = ClassSelectionFlow.TryStartNewRun(runId, 3402, classId, RunStartProfile.FromMeta(meta));
            Assert.IsTrue(start.Started, classId + ": " + start.Status);
            start.Run.TutorialEnabled = false;
            return start.Run;
        }

        [Test]
        public void PM01_LockedClassVictories_FromAnotherProfile_AreRefused_WithoutAnyChange()
        {
            foreach (var cls in new[] { "ELE", "BEA", "HOL" })
            {
                var profile = PlayerProfile.New();
                var run = StartElsewhere(cls, "RUN-034A-PM01-" + cls);
                int guard = 0;
                while (run.Outcome == RunOutcome.InProgress && guard++ < 60) ConfirmAndComplete(run);
                Assert.AreEqual(RunOutcome.Victory, run.Outcome);
                RunEndFlow.TryConfirmEnd(run, run.RunId, out var end);
                var ledger = new RunSettlementLedger();
                RunSettlementFlow.TryBegin(ledger, run, run.RunId, out var target);
                string before = Snapshot(profile);

                Assert.AreEqual(RunSettlementStatus.ProfileApplyFailed, RunSettlementFlow.TryComplete(ledger, profile, end.SettlementKey, out var receipt), cls);
                Assert.IsNull(receipt);
                Assert.AreEqual(before, Snapshot(profile), cls + ": 해금·클리어·누계·완료 키·마지막 정산 런 ID 불변");
                Assert.IsFalse(profile.TryGetApplied(end.SettlementKey, out _));
                Assert.AreSame(target, ledger.PendingTarget, "미완료 정산 대상 유지");
            }
        }

        [Test]
        public void PM01_LockedClassDefeatAndForfeit_AreRefused_WhileUnlockedClassesStillSettle()
        {
            var profile = PlayerProfile.New();
            var lost = StartElsewhere("ELE", "RUN-034A-PM01-LOST");
            lost.RecordEmptyDeckDefeat("SHOP:F1-N1:REMOVE");
            var quit = StartElsewhere("BEA", "RUN-034A-PM01-QUIT");
            RunLifecycle.Forfeit(quit);
            string before = Snapshot(profile);
            Assert.IsFalse(profile.TryApply(Target(lost), out var a1));
            Assert.IsFalse(profile.TryApply(Target(quit), out var a2));
            Assert.IsNull(a1);
            Assert.IsNull(a2);
            Assert.AreEqual(before, Snapshot(profile));

            // 공식 순차 경로는 그대로 허용된다
            CollectionAssert.AreEqual(new[] { "ELE" }, Settle(profile, Win(profile, "NEC", "RUN-034A-PM01-NEC")).NewUnlockIds.ToArray());
            CollectionAssert.AreEqual(new[] { "BEA" }, Settle(profile, Win(profile, "ELE", "RUN-034A-PM01-ELE")).NewUnlockIds.ToArray());
        }

        // ========== PM-CHECK-03: 커밋 경계 예외·재진입 (S02, SAVE-P2) ==========

        [Test]
        public void PM03_CommitException_LeavesEverythingIntact_AndTheSameKeyRetriesOnce()
        {
            int calls = 0;
            PlayerProfile profile = null;
            profile = PlayerProfile.New(candidate =>
            {
                if (++calls == 1) throw new InvalidOperationException("Imp034a commit failure");
                return true;
            });
            var run = Win(profile, "NEC", "RUN-034A-PM03-EX");
            RunEndFlow.TryConfirmEnd(run, run.RunId, out var end);
            var ledger = new RunSettlementLedger();
            RunSettlementFlow.TryBegin(ledger, run, run.RunId, out var target);
            string before = Snapshot(profile);

            Assert.Throws<InvalidOperationException>(() => RunSettlementFlow.TryComplete(ledger, profile, end.SettlementKey, out _));
            Assert.AreEqual(before, Snapshot(profile));
            Assert.IsFalse(profile.TryGetApplied(end.SettlementKey, out _));
            Assert.AreSame(target, ledger.PendingTarget);
            Assert.IsFalse(ledger.TryGetReceipt(run.RunId, out _));
            Assert.AreEqual(RunStartStatus.PendingSettlement, ClassSelectionFlow.CheckStart("RUN-NEXT", "NEC", RunStartProfile.FromProfile(profile, null, ledger)));

            Assert.AreEqual(RunSettlementStatus.Settled, RunSettlementFlow.TryComplete(ledger, profile, end.SettlementKey, out var receipt));
            CollectionAssert.AreEqual(new[] { "ELE" }, receipt.NewUnlockIds.ToArray());
            Assert.AreEqual(1, profile.VictoryCount);
            Assert.AreEqual(1, profile.GetClearCount("NEC", RunDifficulty.NormalId));
        }

        [Test]
        public void PM03_ReentrantApplyDuringCommit_IsRefused_SoNoSettlementIsLostOrDoubled()
        {
            PlayerProfile profile = null;
            RunSettlementTarget outer = null, other = null, sameRunOtherEnd = null;
            var inner = new List<bool>();
            int depth = 0, observedVictories = -1;
            profile = PlayerProfile.New(candidate =>
            {
                if (++depth > 3) return false; // 제한된 콜백: 무한 재귀 방지
                if (depth == 1)
                {
                    observedVictories = profile.VictoryCount; // 커밋 중 조회 허용 (반영 전 값)
                    inner.Add(profile.TryApply(outer, out _));
                    inner.Add(profile.TryApply(other, out _));
                    inner.Add(profile.TryApply(sameRunOtherEnd, out _));
                }
                return true;
            });
            outer = Target(Win(profile, "NEC", "RUN-034A-PM03-OUT"));
            var otherRun = Start(profile, "NEC", "RUN-034A-PM03-OTHER");
            RunLifecycle.Forfeit(otherRun);
            other = Target(otherRun);
            var conflictRun = ClassSelectionFlow.TryStartNewRun("RUN-034A-PM03-OUT", 7, "NEC", RunStartProfile.FromMeta(MetaSaveDTO.New())).Run;
            RunLifecycle.Forfeit(conflictRun);
            sameRunOtherEnd = Target(conflictRun);

            Assert.IsTrue(profile.TryApply(outer, out var applied));
            CollectionAssert.AreEqual(new[] { false, false, false }, inner.ToArray(), "커밋 중 재진입 반영은 거부");
            Assert.AreEqual(0, observedVictories);
            Assert.AreEqual(1, profile.SettledRunCount);
            Assert.AreEqual(1, profile.VictoryCount);
            Assert.AreEqual(0, profile.ForfeitCount);
            Assert.IsTrue(profile.TryGetApplied(outer.Key, out var stored));
            Assert.AreSame(applied, stored);

            depth = 10; // 이후 커밋은 콜백이 거부 → 보호 해제 뒤 실패 처리 확인
            Assert.IsFalse(profile.TryApply(other, out _));
            depth = 1; // 정상 커밋
            Assert.IsTrue(profile.TryApply(other, out _), "보호 상태가 풀려 다음 정산이 가능하다");
            Assert.AreEqual(1, profile.ForfeitCount);
            Assert.AreEqual(2, profile.SettledRunCount);
        }

        [Test]
        public void PM03_CommitFailureInsideTheCallback_AfterAnInnerAttempt_LeavesNoPartialState()
        {
            PlayerProfile profile = null;
            RunSettlementTarget outer = null, other = null;
            bool inside = false;
            profile = PlayerProfile.New(candidate =>
            {
                if (inside) return true;
                inside = true;
                try { profile.TryApply(other, out _); } finally { inside = false; }
                throw new InvalidOperationException("outer commit failure");
            });
            outer = Target(Win(profile, "NEC", "RUN-034A-PM03-F1"));
            var otherRun = Start(profile, "NEC", "RUN-034A-PM03-F2");
            RunLifecycle.Forfeit(otherRun);
            other = Target(otherRun);
            string before = Snapshot(profile);
            Assert.Throws<InvalidOperationException>(() => profile.TryApply(outer, out _));
            Assert.AreEqual(before, Snapshot(profile), "내부 시도·외부 실패 뒤 부분 상태 없음");
        }
    }
}
