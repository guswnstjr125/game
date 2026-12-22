using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-050B (#234) 입력 잠금·소유권·복구. RC-UI03~05는 같은 계약 전체를 함께 검증하며 번호별 구분은 미확정이다 (rc-mapping.json).
    /// 기대값은 RD-20 §12.1 표에서 손으로 옮겼다. 제품 코드의 표를 읽어 만들지 않는다.
    /// 명령이 실제로 실행된 횟수와 전투 상태를 함께 본다.
    /// </summary>
    [Category("IMP_050B")]
    public class Imp050bInputGateTests
    {
        static readonly UiInputKind[] Columns =
        {
            UiInputKind.Progress, UiInputKind.Inspect, UiInputKind.Cancel, UiInputKind.Transition, UiInputKind.Shortcut, UiInputKind.Retry
        };

        int _frame;
        UiInputState _resting;
        UiInputGate _gate;
        UiInputOwner _owner;

        [SetUp]
        public void SetUp()
        {
            _frame = 100;
            _resting = UiInputState.Ready;
            _gate = new UiInputGate(() => _frame);
            _owner = _gate.Take("A", () => _resting);
        }

        UiInputResult Run(UiInputRequest request, Action count, UiInputOwner owner = null) =>
            _gate.Submit(owner ?? _owner, request, UiInputState.Resolving, () => { count(); return true; });

        // ---- F07: 14×6 표 ----

        // 진행·조회·취소·전환·단축키·재시도. 허=허용 제=제한 차=차단 보=보류 조=조건부 없=해당 없음
        [TestCase(1, "허허없제허없")]
        [TestCase(2, "제허허제제없")]
        [TestCase(3, "제허허제제없")]
        [TestCase(4, "제허제제제없")]
        [TestCase(5, "차허차차차없")]
        [TestCase(6, "차허차보차없")]
        [TestCase(7, "차허차제제없")]
        [TestCase(8, "차허차제제없")]
        [TestCase(9, "차차차차차없")]
        [TestCase(10, "차허차차차없")]
        [TestCase(11, "차허차차차없")]
        [TestCase(12, "차차차차차차")]
        [TestCase(13, "차차차조차허")]
        [TestCase(14, "차허차조차조")]
        public void F07_Matrix_EveryCellMatchesOfficialTable(int state, string row)
        {
            Assert.AreEqual(14, Enum.GetValues(typeof(UiInputState)).Length);
            Assert.AreEqual(6, Enum.GetValues(typeof(UiInputKind)).Length);
            for (int i = 0; i < Columns.Length; i++)
                Assert.AreEqual(Rule(row[i]), UiInputMatrix.RuleOf((UiInputState)state, Columns[i]), state + "행 " + Columns[i]);
        }

        static UiInputRule Rule(char c)
        {
            switch (c)
            {
                case '허': return UiInputRule.Allowed;
                case '제': return UiInputRule.Restricted;
                case '차': return UiInputRule.Blocked;
                case '보': return UiInputRule.Deferred;
                case '조': return UiInputRule.Conditional;
                case '없': return UiInputRule.NotApplicable;
                default: throw new ArgumentOutOfRangeException(nameof(c));
            }
        }

        const UiInputRequest Go = UiInputRequest.Progress;
        const UiInputRequest Ok = UiInputRequest.ConfirmSelection;
        const UiInputRequest Submit = UiInputRequest.SubmitChoice;
        const UiInputRequest Pick = UiInputRequest.Select;
        const UiInputRequest Look = UiInputRequest.Inspect;
        const UiInputRequest Cancel = UiInputRequest.CancelSelection;
        const UiInputRequest Shut = UiInputRequest.CloseChoiceWindow;
        const UiInputRequest Pause = UiInputRequest.Pause;
        const UiInputRequest Skip = UiInputRequest.PresentationControl;
        const UiInputRequest Leave = UiInputRequest.LeaveScreen;
        const UiInputRequest Space = UiInputRequest.KeyEndTurn;
        const UiInputRequest Digit = UiInputRequest.KeyDigit;
        const UiInputRequest D = UiInputRequest.KeyPiles;
        const UiInputRequest Esc = UiInputRequest.KeyEscape;
        const UiInputRequest Retry = UiInputRequest.Retry;

        static readonly UiInputRequest[] TableRequests =
            { Go, Ok, Submit, Pick, Look, Cancel, Shut, Pause, Skip, Leave, Space, Digit, D, Esc, Retry };

        static IEnumerable<TestCaseData> AcceptedByState()
        {
            // 칸에 적힌 요청만 받는다. 조건부 칸은 조건이 없으면 거부다.
            yield return Case(UiInputState.Ready, Go, Ok, Submit, Pick, Look, Pause, Space, Digit, D, Esc);
            yield return Case(UiInputState.CardSelected, Ok, Pick, Look, Cancel, Shut, Pause, Digit, D, Esc);
            yield return Case(UiInputState.TargetSelecting, Ok, Look, Cancel, Shut, Pause, D, Esc);
            yield return Case(UiInputState.ChoicePending, Submit, Look, Shut, Pause, D, Esc);
            yield return Case(UiInputState.Confirmed, Look);
            yield return Case(UiInputState.Resolving, Look);
            yield return Case(UiInputState.Presenting, Look, Pause, Skip, Esc);
            yield return Case(UiInputState.EnemyActing, Look, Pause, Skip, Esc);
            yield return Case(UiInputState.Transitioning);
            yield return Case(UiInputState.RewardProcessing, Look);
            yield return Case(UiInputState.RoomProcessing, Look);
            yield return Case(UiInputState.Saving);
            yield return Case(UiInputState.SaveFailed, Retry);
            yield return Case(UiInputState.Settled, Look);
        }

        static TestCaseData Case(UiInputState state, params UiInputRequest[] accepted) =>
            new TestCaseData(state, accepted).SetName("F07_State" + (int)state + "_AcceptsOnlyListedRequests");

        [TestCaseSource(nameof(AcceptedByState))]
        public void F07_EachState_AcceptsOnlyListedRequests(UiInputState state, UiInputRequest[] accepted)
        {
            _resting = state;
            foreach (var request in TableRequests)
            {
                _frame++;
                int runs = 0;
                var result = Run(request, () => runs++);
                bool allowed = accepted.Contains(request);
                Assert.AreEqual(allowed, result == UiInputResult.Accepted, state + " + " + request + " → " + result);
                Assert.AreEqual(allowed ? 1 : 0, runs, state + " + " + request + " 실행 횟수");
            }
        }

        [Test]
        public void F07_ConditionalCells_OpenOnlyWhenConditionIsMet()
        {
            Assert.AreEqual(UiInputResult.Blocked, UiInputMatrix.Decide(UiInputState.Settled, Leave));
            Assert.AreEqual(UiInputResult.Accepted, UiInputMatrix.Decide(UiInputState.Settled, Leave, conditionMet: true));
            Assert.AreEqual(UiInputResult.Blocked, UiInputMatrix.Decide(UiInputState.Settled, Pause, conditionMet: true), "종료 뒤 일시정지는 없다");
            Assert.AreEqual(UiInputResult.Blocked, UiInputMatrix.Decide(UiInputState.Settled, Retry));
            Assert.AreEqual(UiInputResult.Accepted, UiInputMatrix.Decide(UiInputState.Settled, Retry, conditionMet: true));
            Assert.AreEqual(UiInputResult.Accepted, UiInputMatrix.Decide(UiInputState.SaveFailed, Leave, conditionMet: true));
            Assert.AreEqual(UiInputResult.Deferred, UiInputMatrix.Decide(UiInputState.Resolving, Pause), "판정 중 일시정지는 정착 경계까지 보류");
        }

        [TestCase(UiInputState.Ready, "")]
        [TestCase(UiInputState.ChoicePending, "선택 필요")]
        [TestCase(UiInputState.Resolving, "처리 중")]
        [TestCase(UiInputState.EnemyActing, "적 행동 중")]
        [TestCase(UiInputState.Saving, "저장 중")]
        public void LockLabel_UsesOfficialWords(UiInputState state, string label) =>
            Assert.AreEqual(label, UiInputMatrix.LockLabel(state));

        // ---- F01~F03: 프레임당 1건·즉시 잠금 ----

        [Test]
        public void F01_SameFrame_OnlyFirstProgressRuns_NextFrameOpens()
        {
            int runs = 0;
            Assert.AreEqual(UiInputResult.Accepted, Run(Go, () => runs++));
            Assert.AreEqual(UiInputResult.Duplicate, Run(Go, () => runs++));
            Assert.AreEqual(UiInputResult.Duplicate, Run(Ok, () => runs++));
            Assert.AreEqual(1, runs);
            _frame++;
            Assert.AreEqual(1, runs, "막힌 입력은 다음 프레임에 저절로 실행되지 않는다");
            Assert.AreEqual(UiInputResult.Accepted, Run(Go, () => runs++));
            Assert.AreEqual(2, runs);
        }

        [Test]
        public void F01_InvalidCommand_DoesNotUseTheFrame()
        {
            int runs = 0;
            Assert.AreEqual(UiInputResult.Invalid, _gate.Submit(_owner, Go, UiInputState.Resolving, () => false));
            Assert.AreEqual(UiInputResult.Accepted, Run(Go, () => runs++), "처음으로 허용된 하나를 받는다 (RD-02 §5)");
            Assert.AreEqual(UiInputResult.Duplicate, Run(Go, () => runs++));
            Assert.AreEqual(1, runs);
        }

        [Test]
        public void F01_Inspect_HasNoFrameLimit()
        {
            int looks = 0;
            Assert.AreEqual(UiInputResult.Accepted, Run(Go, () => { }));
            for (int i = 0; i < 5; i++) Assert.AreEqual(UiInputResult.Accepted, Run(Look, () => looks++));
            Assert.AreEqual(UiInputResult.Accepted, Run(D, () => looks++));
            Assert.AreEqual(6, looks);
        }

        [Test]
        public void F02_ButtonAndKeyInSameFrame_EndRealBattleTurnOnce()
        {
            var session = Battle();
            int calls = 0;
            Func<bool> endTurn = () => { calls++; return session.TryEndTurn(); };
            Assert.AreEqual(UiInputResult.Accepted, _gate.Submit(_owner, Go, UiInputState.Resolving, endTurn));
            Assert.AreEqual(UiInputResult.Duplicate, _gate.Check(_owner, Space), "같은 프레임의 Space");
            Assert.AreEqual(UiInputResult.Duplicate, _gate.Submit(_owner, Go, UiInputState.Resolving, endTurn));
            Assert.AreEqual(1, calls);
            Assert.AreEqual(2, session.Context.Turn);
        }

        [Test]
        public void F03_InputWhileProcessing_IsRejectedAndNeverQueued()
        {
            int inner = 0;
            var seen = UiInputState.Ready;
            var nested = UiInputResult.Accepted;
            var look = UiInputResult.Blocked;
            Run(Go, () =>
            {
                seen = _gate.State;
                _frame++;
                nested = Run(Go, () => inner++);
                look = _gate.Check(_owner, Look);
            });
            Assert.AreEqual(UiInputState.Resolving, seen, "접수 즉시 잠긴다");
            Assert.AreEqual(UiInputResult.Duplicate, nested);
            Assert.AreEqual(UiInputResult.Accepted, look, "판정 중 조회는 허용");
            _frame += 10;
            Assert.AreEqual(UiInputState.Ready, _gate.State);
            Assert.AreEqual(0, inner);
        }

        // ---- F04~F06: 이전 화면·세션·세대 ----

        [Test]
        public void F04_ScreenChange_RejectsPreviousOwner()
        {
            int runs = 0;
            var old = _owner;
            var next = _gate.Take("B", () => UiInputState.Ready);
            Assert.Greater(next.Generation, old.Generation);
            Assert.IsFalse(old.IsOpen, "이전 화면의 IMP-050A 세션이 닫힌다");
            Assert.IsTrue(next.IsOpen);
            foreach (var request in TableRequests)
                Assert.AreEqual(UiInputResult.OwnershipExpired, Run(request, () => runs++, old), request.ToString());
            Assert.AreEqual(0, runs);
            Assert.AreEqual(UiInputResult.Accepted, Run(Go, () => runs++, next));
            Assert.AreEqual(1, runs);
        }

        [Test]
        public void F04_ScreenChangeInsideCommand_CarriesTheUsedFrame()
        {
            UiInputOwner next = null;
            var during = UiInputState.Ready;
            int runs = 0;
            Run(Go, () => { next = _gate.Take("B", () => UiInputState.Ready); during = _gate.State; });
            Assert.AreEqual(UiInputState.Transitioning, during);
            Assert.AreEqual(UiInputResult.Duplicate, Run(Go, () => runs++, next), "같은 클릭이 새 화면까지 이어지지 않는다");
            _frame++;
            Assert.AreEqual(UiInputResult.Accepted, Run(Go, () => runs++, next));
            Assert.AreEqual(1, runs);
        }

        [Test]
        public void F05_ClosedSession_RejectsEveryCommand_StateUnchanged()
        {
            var session = Battle();
            var monster = Give(session, "NEC_MON_001", 901);
            Assert.IsTrue(session.TrySummon(monster.InstanceId, SlotPosition.Front));
            var ally = session.Context.Allies.Single(a => !a.IsDead && a.SourceCard?.InstanceId == 901);
            var enemy = session.Context.Enemies.First(e => !e.IsDead);
            string before = Print(session);
            session.Close();
            Assert.IsTrue(session.IsClosed);
            Assert.AreEqual(UiInputState.Transitioning, session.InputState);
            foreach (BattleScreenInput input in Enum.GetValues(typeof(BattleScreenInput)))
                Assert.IsFalse(session.Allows(input), input.ToString());
            Assert.IsFalse(session.TryEndTurn());
            Assert.IsFalse(session.ToggleCommand(ally.UnitId));
            Assert.IsFalse(session.TrySetAttackTarget(ally.UnitId, enemy.UnitId));
            Assert.IsFalse(session.TryMove(ally.UnitId, SlotPosition.Back));
            Assert.IsFalse(session.TrySacrifice(ally.UnitId));
            session.Resume();
            Assert.IsFalse(session.Allows(BattleScreenInput.EndTurn), "닫힌 세션은 재개로 열리지 않는다");
            Assert.AreEqual(before, Print(session));
        }

        [Test]
        public void F06_ReenteringScreen_IssuesNewOwner_AndRunsOnce()
        {
            var owners = new List<UiInputOwner> { _owner };
            for (int i = 0; i < 3; i++) owners.Add(_gate.Take("A", () => UiInputState.Ready));
            int runs = 0;
            foreach (var owner in owners) Run(Go, () => runs++, owner);
            Assert.AreEqual(1, runs, "이름이 같아도 이전 진입의 구독은 실행되지 않는다");
            Assert.AreEqual(4, owners.Select(o => o.Generation).Distinct().Count());
        }

        [Test]
        public void V01_BattleSession_UsesImp050aBinding_CloseCutsSubscriptionAndUpdates()
        {
            var first = Battle();
            var second = Battle();
            Assert.AreNotEqual(first.ReadModel.SessionId, second.ReadModel.SessionId);
            var scope = new UiBindingScope<BattleScreenSnapshot>();
            int applied = 0;
            BattleScreenSnapshot shown = null;
            Action<BattleScreenSnapshot> apply = s => { applied++; shown = s; };
            for (int i = 0; i < 3; i++) scope.Bind(first.ReadModel, apply);
            Assert.AreEqual(1, first.ReadModel.ActiveSubscriberCount, "같은 화면을 다시 열어도 구독은 하나");
            Assert.IsTrue(first.TryEndTurn());
            Assert.IsTrue(scope.ReconcileWithCore());
            Assert.AreEqual(2, shown.Turn);

            scope.Bind(second.ReadModel, apply);
            Assert.AreEqual(0, first.ReadModel.ActiveSubscriberCount);
            Assert.AreEqual(1, shown.Turn, "새 전투의 값만 보인다");
            second.Close();
            Assert.IsFalse(scope.IsBoundToOpenSession);
            Assert.AreEqual(0, second.ReadModel.ActiveSubscriberCount);
            int before = applied;
            Assert.IsFalse(scope.ReconcileWithCore());
            Assert.AreEqual(before, applied, "닫힌 전투는 화면을 바꾸지 않는다");
            Assert.Throws<InvalidOperationException>(() => scope.Bind(second.ReadModel, apply));
        }

        // ---- F08·F09: 일시정지 ----

        [Test]
        public void F08_F09_Paused_AllowsOnlyInspect()
        {
            _gate.Paused = true;
            foreach (var request in TableRequests)
            {
                int runs = 0;
                _frame++;
                bool expected = request == Look || request == D;
                Assert.AreEqual(expected, Run(request, () => runs++) == UiInputResult.Accepted, request.ToString());
                Assert.AreEqual(expected ? 1 : 0, runs, request.ToString());
            }
            _frame++;
            _gate.Paused = false;
            Assert.AreEqual(UiInputResult.Accepted, _gate.Check(_owner, Go), "재개하면 일시정지 사유만 풀린다");
            _resting = UiInputState.ChoicePending;
            Assert.AreEqual(UiInputResult.Blocked, _gate.Check(_owner, Go), "선택 대기 잠금은 재개와 별개다");
        }

        [Test]
        public void F09_PausedBattle_InspectChangesNothing()
        {
            var session = Battle();
            session.Pause();
            string before = Print(session);
            Assert.IsTrue(session.Allows(BattleScreenInput.Inspect));
            for (int i = 0; i < 3; i++)
            {
                var snap = session.Capture();
                Assert.IsNotNull(snap.DrawPile);
                Assert.IsNotNull(snap.DiscardPile);
                Assert.IsNotNull(snap.ExhaustPile);
            }
            Assert.AreEqual(before, Print(session));
        }

        [Test]
        public void PauseMenu_NeedsPause_AndRunsOncePerFrame()
        {
            int runs = 0;
            Assert.AreEqual(UiInputResult.Blocked, Run(UiInputRequest.PauseMenu, () => runs++));
            _gate.Paused = true;
            Assert.AreEqual(UiInputResult.Accepted, Run(UiInputRequest.PauseMenu, () => runs++));
            Assert.AreEqual(UiInputResult.Duplicate, Run(UiInputRequest.PauseMenu, () => runs++));
            Assert.AreEqual(1, runs);
        }

        // ---- F10·F11: 자동 공격 ----

        [Test]
        public void F10_AutoAttackRunning_BlocksNormalInput_InspectStays()
        {
            Assert.IsTrue(_gate.BeginAutoAttack(_owner));
            Assert.IsFalse(_gate.BeginAutoAttack(_owner), "겹쳐 시작하지 않는다");
            int runs = 0;
            foreach (var request in new[] { Go, Ok, Submit, Pick, Space, Digit, D, Esc, Cancel })
            {
                _frame++;
                Assert.AreNotEqual(UiInputResult.Accepted, Run(request, () => runs++), request.ToString());
            }
            Assert.AreEqual(0, runs);
            Assert.AreEqual(UiInputResult.Accepted, _gate.Check(_owner, Look));
        }

        [Test]
        public void F11_StopRequest_AcceptedOnceDuringAutoAttack_WithoutUsingFrameOrGameState()
        {
            Assert.AreEqual(UiInputResult.Blocked, _gate.RequestAutoAttackStop(_owner), "진행 중이 아니면 받지 않는다");
            Assert.IsTrue(_gate.BeginAutoAttack(_owner));
            var old = _owner;
            Assert.AreEqual(UiInputResult.Accepted, _gate.RequestAutoAttackStop(_owner));
            Assert.AreEqual(UiInputResult.Duplicate, _gate.RequestAutoAttackStop(_owner));
            Assert.IsTrue(_gate.AutoAttackStopRequested);
            Assert.IsTrue(_gate.AutoAttackRunning, "요청은 진행 중인 판정을 끊지 않는다. 실행자가 정착 뒤 끝낸다");
            _gate.EndAutoAttack(_owner);
            Assert.IsFalse(_gate.AutoAttackStopRequested);
            Assert.AreEqual(UiInputResult.Accepted, _gate.Check(_owner, Go), "중지 요청은 프레임의 진행 입력을 쓰지 않는다");

            Assert.IsTrue(_gate.BeginAutoAttack(_owner));
            Assert.IsFalse(_gate.AutoAttackStopRequested, "이전 중지 요청이 다음 실행에 남지 않는다");
            _owner = _gate.Take("B", () => UiInputState.Ready);
            Assert.IsFalse(_gate.AutoAttackRunning);
            Assert.AreEqual(UiInputResult.OwnershipExpired, _gate.RequestAutoAttackStop(old));
        }

        [TestCase(UiInputState.Resolving, true)]
        [TestCase(UiInputState.Presenting, true)]
        [TestCase(UiInputState.ChoicePending, false)]
        [TestCase(UiInputState.EnemyActing, false)]
        [TestCase(UiInputState.Transitioning, false)]
        [TestCase(UiInputState.Settled, false)]
        public void F11_StopRequest_OnlyInStates6And7(UiInputState state, bool accepted)
        {
            Assert.IsTrue(_gate.BeginAutoAttack(_owner));
            _resting = state;
            Assert.AreEqual(accepted, _gate.RequestAutoAttackStop(_owner) == UiInputResult.Accepted);
        }

        // ---- F12·F13: 개방과 오류 잠금 ----

        [Test]
        public void F12_PresentationEnd_SyncsBeforeOpening_LateCompletionIgnored()
        {
            long first = _gate.BeginPresentation(_owner);
            Assert.AreEqual(UiInputResult.Blocked, _gate.Check(_owner, Go), "재생 중 진행 입력 차단 (P1-T03)");
            Assert.AreEqual(UiInputResult.Accepted, _gate.Check(_owner, Look));
            var during = UiInputState.Ready;
            int syncs = 0;
            Assert.IsTrue(_gate.EndPresentation(first, () => { syncs++; during = _gate.State; }));
            Assert.AreEqual(UiInputState.Presenting, during, "동기화가 끝나기 전에는 열지 않는다");
            Assert.AreEqual(UiInputResult.Accepted, _gate.Check(_owner, Go));

            long second = _gate.BeginPresentation(_owner);
            Assert.IsFalse(_gate.EndPresentation(first, () => syncs++), "이전 재생의 늦은 완료");
            Assert.AreEqual(UiInputResult.Blocked, _gate.Check(_owner, Go), "늦은 완료가 새 잠금을 풀지 않는다");
            Assert.IsTrue(_gate.EndPresentation(second, null));
            Assert.AreEqual(1, syncs);
        }

        [Test]
        public void F13_CommandException_KeepsLock_UntilSyncSucceeds_NoRerun()
        {
            int runs = 0;
            Assert.Throws<InvalidOperationException>(() => Run(Go, () => { runs++; throw new InvalidOperationException("x"); }));
            Assert.IsTrue(_gate.Faulted);
            _frame++;
            Assert.AreEqual(UiInputResult.Blocked, Run(Go, () => runs++));
            Assert.AreEqual(UiInputResult.Accepted, _gate.Check(_owner, Look));
            Assert.AreEqual(UiInputResult.Accepted, _gate.Check(_owner, Pause), "안전한 이탈은 남긴다");

            Assert.Throws<InvalidOperationException>(() => _gate.Recover(_owner, () => throw new InvalidOperationException("sync")));
            Assert.IsTrue(_gate.Faulted, "동기화가 실패하면 열지 않는다");
            Assert.AreEqual(UiInputResult.Blocked, _gate.Check(_owner, Go));

            int syncs = 0;
            Assert.IsTrue(_gate.Recover(_owner, () => syncs++));
            Assert.IsFalse(_gate.Faulted);
            Assert.AreEqual(UiInputResult.Accepted, _gate.Check(_owner, Go));
            Assert.AreEqual(1, runs, "복구가 명령을 다시 실행하지 않는다");
            Assert.AreEqual(1, syncs);
        }

        [Test]
        public void F13_FaultFromOldScreen_DoesNotTouchNewScreen()
        {
            var old = _owner;
            var next = _gate.Take("B", () => UiInputState.Ready);
            _gate.Fault(old);
            Assert.IsFalse(_gate.Faulted);
            _gate.Fault(next);
            Assert.IsFalse(_gate.Recover(old, null), "이전 화면은 새 화면의 잠금을 풀 수 없다");
            Assert.IsTrue(_gate.Faulted);
        }

        [Test]
        public void F13_Retry_IsTakenOnce_AndWorksWhileFaulted()
        {
            _gate.Fault(_owner);
            Assert.AreNotEqual(UiInputResult.Accepted, _gate.Check(_owner, Retry));
            _resting = UiInputState.SaveFailed;
            int runs = 0;
            Assert.AreEqual(UiInputResult.Accepted, Run(Retry, () => runs++));
            Assert.AreEqual(UiInputResult.Duplicate, Run(Retry, () => runs++));
            Assert.AreEqual(1, runs);
            Assert.AreNotEqual(UiInputResult.Accepted, _gate.Check(_owner, Go));
        }

        // ---- 전투 세션 잠금 ----

        [Test]
        public void F13_BattleSession_ExceptionKeepsLock_InspectStays()
        {
            var session = Battle();
            Assert.Throws<TargetInvocationException>(() => Commit(session, () => throw new InvalidOperationException("x")));
            Assert.IsTrue(session.Faulted);
            string before = Print(session);
            Assert.IsFalse(session.TryEndTurn());
            foreach (BattleScreenInput input in Enum.GetValues(typeof(BattleScreenInput)))
                Assert.AreEqual(input == BattleScreenInput.Inspect, session.Allows(input), input.ToString());
            session.Pause();
            session.Resume();
            Assert.IsFalse(session.Allows(BattleScreenInput.EndTurn), "일시정지 해제가 오류 잠금을 풀지 않는다");
            Assert.AreEqual(before, Print(session));
        }

        [Test]
        public void F03_BattleSession_WhileCommandRuns_RejectsReentry_InspectStays()
        {
            var session = Battle();
            var seen = UiInputState.Ready;
            bool inspect = false;
            bool reentered = true;
            Assert.IsFalse(Commit(session, () =>
            {
                seen = session.InputState;
                inspect = session.Allows(BattleScreenInput.Inspect);
                reentered = session.TryEndTurn();
                return false;
            }));
            Assert.AreEqual(UiInputState.Resolving, seen);
            Assert.IsTrue(inspect);
            Assert.IsFalse(reentered);
            Assert.AreEqual(1, session.Context.Turn);
            Assert.AreEqual(UiInputState.Ready, session.InputState, "거부된 명령 뒤에는 다시 열린다");
        }

        [Test]
        public void F03_RealEndTurn_InputDuringJudgment_IsDroppedByGate()
        {
            var session = Battle();
            int probes = 0;
            int ran = 0;
            session.Context.EventSink = new Probe(() =>
            {
                probes++;
                if (Run(Go, () => ran++) == UiInputResult.Accepted || session.TryEndTurn()) ran++;
            });
            Assert.AreEqual(UiInputResult.Accepted, _gate.Submit(_owner, Go, UiInputState.Resolving, () => session.TryEndTurn()));
            Assert.Greater(probes, 0, "판정 도중에 입력을 넣어야 의미가 있다");
            Assert.AreEqual(0, ran);
            Assert.AreEqual(2, session.Context.Turn);
        }

        sealed class Probe : IBattleEventSink
        {
            readonly Action _act;
            public Probe(Action act) { _act = act; }
            public void OnJudgmentSettled(JudgmentEventBatch batch) => _act();
        }

        [Test]
        public void F12_BattleSession_InputState_FollowsSettledCoreState()
        {
            var session = Battle();
            Assert.AreEqual(UiInputState.Ready, session.InputState);
            Give(session, "NEC_MON_001", 901);
            Give(session, "NEU_ACT_001", 900);
            Assert.IsTrue(session.TryPlay(900, null));
            Assert.AreEqual(UiInputState.ChoicePending, session.InputState);
            Assert.IsTrue(session.TryDiscard(901, session.Capture().ChoiceRequestId));
            while (session.Capture().Choice == BattleChoiceMode.Discard)
                Assert.IsTrue(session.TryDiscard(session.Capture().Hand[0].InstanceId, session.Capture().ChoiceRequestId));
            Assert.AreEqual(UiInputState.Ready, session.InputState);
            session.Context.Player.CurrentHP = 0;
            session.Context.EvaluateOutcome(0, 2);
            Assert.AreEqual(UiInputState.Settled, session.InputState);
        }

        static bool Commit(BattleScreenSession session, Func<bool> act) =>
            (bool)typeof(BattleScreenSession).GetMethod("Commit", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(session, new object[] { act, null });

        static BattleScreenSession Battle() => BattleScreenSession.Start(
            RunFlow.NewRun("RUN-T", 3, "NEC", BattleScreenSession.StartHp, BattleScreenSession.NecStartDeck,
                new[] { BattleScreenSession.StartRelicId }, tutorialEnabled: false), StageOneBattleSim.Loaded());

        static RuntimeCard Give(BattleScreenSession session, string cardId, int instanceId)
        {
            var card = session.Context.Cards.Get(cardId).CreateCard(instanceId, false);
            Assert.IsTrue(session.Context.Player.Deck.AddToHand(card));
            return card;
        }

        static string Print(BattleScreenSession session)
        {
            var c = session.Context;
            return string.Join("|", new[]
            {
                "HP " + c.Player.CurrentHP, "Crystal " + c.Player.CurrentCrystal, "Turn " + c.Turn, "State " + c.State,
                "Rng " + c.Random.ConsumedCount, "Ju " + c.Events.NextJuSequence, "Ev " + c.Events.NextEventSequence,
                "Hand " + string.Join(",", c.Player.Deck.Hand.Select(card => card.InstanceId.ToString()).ToArray()),
                "Allies " + string.Join(",", c.Allies.Select(a => a.UnitId + "@" + c.Field.PositionOf(a) + ":" + a.Command + ":" + a.CurrentHP).ToArray()),
                "Enemies " + string.Join(",", c.Enemies.Select(e => e.UnitId + ":" + e.CurrentHP).ToArray())
            });
        }
    }
}
