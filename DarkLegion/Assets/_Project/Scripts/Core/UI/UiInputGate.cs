using System;

namespace DarkLegion.Core
{
    /// <summary>입력 허용을 가르는 14개 UI·게임 상태 (RD-20 §12.1). 값은 표의 번호와 같다.</summary>
    public enum UiInputState
    {
        Ready = 1,
        CardSelected = 2,
        TargetSelecting = 3,
        ChoicePending = 4,
        Confirmed = 5,
        Resolving = 6,
        Presenting = 7,
        EnemyActing = 8,
        Transitioning = 9,
        RewardProcessing = 10,
        RoomProcessing = 11,
        Saving = 12,
        SaveFailed = 13,
        Settled = 14
    }

    /// <summary>RD-20 §12.1 표의 6개 입력 열.</summary>
    public enum UiInputKind
    {
        Progress,
        Inspect,
        Cancel,
        Transition,
        Shortcut,
        Retry
    }

    /// <summary>표 한 칸의 값. Restricted는 칸에 적힌 요청만 받고, Conditional은 호출자가 조건 충족을 알릴 때만 받는다.</summary>
    public enum UiInputRule
    {
        NotApplicable,
        Allowed,
        Restricted,
        Blocked,
        Deferred,
        Conditional
    }

    /// <summary>화면이 내는 구체적인 입력 요청.</summary>
    public enum UiInputRequest
    {
        /// <summary>상태를 바꾸는 진행 입력.</summary>
        Progress,
        /// <summary>고른 카드·대상의 확정. 확정에 필요한 후보 고르기도 여기에 든다.</summary>
        ConfirmSelection,
        /// <summary>현재 중간 선택 요청의 제출.</summary>
        SubmitChoice,
        /// <summary>카드·아군을 새로 고르거나 다른 것으로 바꾸기. 진행 열로 판정한다 (상태 1·2만 받는다).</summary>
        Select,
        Inspect,
        CancelSelection,
        /// <summary>중간 선택 창 닫기. 요청은 유지된다.</summary>
        CloseChoiceWindow,
        Pause,
        /// <summary>연출 건너뛰기·속도 제어.</summary>
        PresentationControl,
        /// <summary>끝난 화면을 떠난다 (결과 보기·타이틀로).</summary>
        LeaveScreen,
        KeyEndTurn,
        KeyDigit,
        KeyPiles,
        KeyEscape,
        Retry,
        /// <summary>일시정지 메뉴의 런 포기·타이틀로.</summary>
        PauseMenu,
        /// <summary>전체 자동 공격 중지 요청 (RD-20 §7.1, RD05-R16).</summary>
        StopAutoAttack
    }

    /// <summary>요청 접수 결과. 거부 사유를 나눠 알린다 (RD-02 §5).</summary>
    public enum UiInputResult
    {
        Accepted,
        /// <summary>이전 화면·이전 세대의 요청.</summary>
        OwnershipExpired,
        /// <summary>처리 중인 명령이 있거나 이번 프레임의 진행 입력을 이미 썼다.</summary>
        Duplicate,
        Blocked,
        /// <summary>정착 경계까지 보류한다. 화면 전환 요청에만 쓴다.</summary>
        Deferred,
        /// <summary>접수했지만 규칙이 거부해 아무것도 바뀌지 않았다.</summary>
        Invalid
    }

    /// <summary>14개 상태 × 6개 입력 표 (RD-20 §12.1). 값을 바꾸려면 공식 문서를 먼저 개정한다.</summary>
    public static class UiInputMatrix
    {
        const UiInputRule O = UiInputRule.Allowed;
        const UiInputRule R = UiInputRule.Restricted;
        const UiInputRule X = UiInputRule.Blocked;
        const UiInputRule D = UiInputRule.Deferred;
        const UiInputRule C = UiInputRule.Conditional;
        const UiInputRule N = UiInputRule.NotApplicable;

        // 열: 진행, 조회, 취소, 전환, 단축키, 재시도
        static readonly UiInputRule[,] Table =
        {
            { O, O, N, R, O, N }, // 1 일반 입력 가능
            { R, O, O, R, R, N }, // 2 카드 선택 중: 진행은 선택 확정만
            { R, O, O, R, R, N }, // 3 사전 대상 선택 중
            { R, O, R, R, R, N }, // 4 중간 선택 대기
            { X, O, X, X, X, N }, // 5 선택 확정
            { X, O, X, D, X, N }, // 6 전투 판정 중
            { X, O, X, R, R, N }, // 7 연출 재생 중
            { X, O, X, R, R, N }, // 8 적 행동 중
            { X, X, X, X, X, N }, // 9 화면 전환 중
            { X, O, X, X, X, N }, // 10 보상 처리 중
            { X, O, X, X, X, N }, // 11 이벤트·상점·휴식 처리 중
            { X, X, X, X, X, X }, // 12 저장 진행 중
            { X, X, X, C, X, O }, // 13 저장 실패
            { X, O, X, C, X, C }  // 14 정산 대기·종료 확정: 전환은 완료 후 [타이틀로]만
        };

        public static UiInputRule RuleOf(UiInputState state, UiInputKind kind) => Table[(int)state - 1, (int)kind];

        /// <summary>요청이 속한 열. 일시정지 메뉴와 자동 공격 중지는 표 밖의 규칙이라 <see cref="UiInputGate"/>가 따로 판정한다.</summary>
        public static UiInputKind KindOf(UiInputRequest request)
        {
            switch (request)
            {
                case UiInputRequest.Progress:
                case UiInputRequest.ConfirmSelection:
                case UiInputRequest.SubmitChoice:
                case UiInputRequest.Select:
                    return UiInputKind.Progress;
                case UiInputRequest.Inspect:
                    return UiInputKind.Inspect;
                case UiInputRequest.CancelSelection:
                case UiInputRequest.CloseChoiceWindow:
                    return UiInputKind.Cancel;
                case UiInputRequest.Pause:
                case UiInputRequest.PresentationControl:
                case UiInputRequest.LeaveScreen:
                    return UiInputKind.Transition;
                case UiInputRequest.KeyEndTurn:
                case UiInputRequest.KeyDigit:
                case UiInputRequest.KeyPiles:
                case UiInputRequest.KeyEscape:
                    return UiInputKind.Shortcut;
                case UiInputRequest.Retry:
                    return UiInputKind.Retry;
                default:
                    throw new ArgumentOutOfRangeException(nameof(request), request, "표에 없는 요청");
            }
        }

        /// <summary>표에 따른 판정. <paramref name="conditionMet"/>은 조건부 칸(13·14)의 조건을 호출자가 확인했는지다.</summary>
        public static UiInputResult Decide(UiInputState state, UiInputRequest request, bool conditionMet = false)
        {
            switch (RuleOf(state, KindOf(request)))
            {
                case UiInputRule.Allowed:
                    return UiInputResult.Accepted;
                case UiInputRule.Restricted:
                    return RestrictedAllows(state, request) ? UiInputResult.Accepted : UiInputResult.Blocked;
                case UiInputRule.Conditional:
                    return conditionMet && (request == UiInputRequest.LeaveScreen || request == UiInputRequest.Retry)
                        ? UiInputResult.Accepted : UiInputResult.Blocked;
                case UiInputRule.Deferred:
                    return UiInputResult.Deferred;
                default:
                    return UiInputResult.Blocked;
            }
        }

        static bool RestrictedAllows(UiInputState state, UiInputRequest request)
        {
            switch (state)
            {
                case UiInputState.Ready:
                    return request == UiInputRequest.Pause;
                case UiInputState.CardSelected:
                    // 손패 번호(1~0)를 받는 상태라 다른 카드로 바꾸기도 같은 길로 받는다.
                    return request == UiInputRequest.ConfirmSelection || request == UiInputRequest.Select || request == UiInputRequest.Pause
                        || request == UiInputRequest.KeyEscape || request == UiInputRequest.KeyDigit || request == UiInputRequest.KeyPiles;
                case UiInputState.TargetSelecting:
                    // 합법 대상 확정만 받는다. 새 카드·아군은 취소한 뒤에 고른다.
                    return request == UiInputRequest.ConfirmSelection || request == UiInputRequest.Pause
                        || request == UiInputRequest.KeyEscape || request == UiInputRequest.KeyPiles;
                case UiInputState.ChoicePending:
                    return request == UiInputRequest.SubmitChoice || request == UiInputRequest.CloseChoiceWindow || request == UiInputRequest.Pause
                        || request == UiInputRequest.KeyEscape || request == UiInputRequest.KeyPiles;
                case UiInputState.Presenting:
                case UiInputState.EnemyActing:
                    return request == UiInputRequest.Pause || request == UiInputRequest.PresentationControl || request == UiInputRequest.KeyEscape;
                default:
                    return false;
            }
        }

        /// <summary>잠긴 동안 상단 바에 보일 글자 (DC-UI-BTL-17). 잠금이 없거나 오류 창·결과 창이 대신 알리면 빈 글자다.</summary>
        public static string LockLabel(UiInputState state)
        {
            switch (state)
            {
                case UiInputState.Ready:
                case UiInputState.SaveFailed:
                case UiInputState.Settled:
                    return "";
                case UiInputState.CardSelected:
                case UiInputState.TargetSelecting:
                case UiInputState.ChoicePending:
                    return "선택 필요";
                case UiInputState.EnemyActing:
                    return "적 행동 중";
                case UiInputState.Saving:
                    return "저장 중";
                default:
                    return "처리 중";
            }
        }
    }

    /// <summary>
    /// 화면 하나의 입력 소유권. 화면이 바뀌면 새로 발급되고 이전 소유권의 요청은 모두 거부된다 (RD-02 §8).
    /// 수명은 IMP-050A의 읽기 모델 세션(<see cref="UiReadModelChannel{TSnapshot}"/>)을 그대로 쓴다. 세션이 닫히면 소유권도 끝난다.
    /// </summary>
    public sealed class UiInputOwner
    {
        readonly UiReadModelChannel<UiInputState> _session;

        /// <summary>아직 현재 화면의 소유권인지.</summary>
        public bool IsOpen => !_session.IsClosed;

        public string Screen { get; }
        public long Generation { get; }

        internal UiInputOwner(string screen, long generation, Func<UiInputState> restingState)
        {
            Screen = screen;
            Generation = generation;
            _session = new UiReadModelChannel<UiInputState>(screen + "#" + generation, restingState);
        }

        internal UiInputState RestingState() => _session.CaptureSnapshot();

        internal void Close() => _session.CloseSession();
    }

    /// <summary>
    /// 화면 입력의 단일 진입점 (IMP-050B, RC-UI03~05). 진행 입력을 직렬화해 프레임당 1건만 받고, 접수 즉시 잠그며,
    /// 막힌 입력은 예약하지 않는다. 표시 계층의 1차 방어이고 최종 합법성은 Core가 판정한다.
    /// 프레임 번호는 여기까지만 쓰고 전투 Core에 넘기지 않는다 (RD-02 §5).
    /// </summary>
    public sealed class UiInputGate
    {
        readonly Func<int> _frame;
        UiInputOwner _owner;
        long _generation;
        int? _usedFrame;
        bool _active;
        UiInputState _activeState;
        long _presentationSerial;
        long _presentation;
        UiInputState _presentationState;

        public UiInputGate(Func<int> frame)
        {
            _frame = frame ?? throw new ArgumentNullException(nameof(frame));
        }

        public UiInputOwner Owner => _owner;

        /// <summary>오류 뒤 동기화가 끝나지 않아 잠금을 유지하는 중.</summary>
        public bool Faulted { get; private set; }

        /// <summary>일시정지 메뉴가 거는 차단 사유. 다른 잠금과 독립이다.</summary>
        public bool Paused { get; set; }

        public bool AutoAttackRunning { get; private set; }

        /// <summary>자동 공격 실행자가 정착 경계에서 읽고 멈춘다. 게이트는 공격을 실행하지 않는다 (실행은 IMP-053).</summary>
        public bool AutoAttackStopRequested { get; private set; }

        public UiInputState State
        {
            get
            {
                if (_active) return _activeState;
                var resting = _owner == null ? UiInputState.Transitioning : _owner.RestingState();
                // 화면을 복구하지 못한 동안은 진행을 막고 안전한 이탈(일시정지)만 남긴다 (RD-02 §7). 오류 창이 떠 있으면 재시도만 받는다.
                if (Faulted) return resting == UiInputState.SaveFailed ? resting : UiInputState.Presenting;
                if (_presentation != 0) return _presentationState;
                // 자동 공격은 상태를 새로 만들지 않는다. 진행하는 동안 일반 입력 상태로 열지 않을 뿐이다.
                return AutoAttackRunning && resting == UiInputState.Ready ? UiInputState.Resolving : resting;
            }
        }

        /// <summary>
        /// 화면 전환을 수락한다. 이전 소유권·연출 세대·자동 공격·일시정지·오류 잠금이 모두 끝난다.
        /// 이번 프레임에 쓴 진행 입력은 새 화면으로 이어진다.
        /// </summary>
        public UiInputOwner Take(string screen, Func<UiInputState> restingState)
        {
            if (restingState == null) throw new ArgumentNullException(nameof(restingState));
            _presentation = 0;
            AutoAttackRunning = false;
            AutoAttackStopRequested = false;
            Paused = false;
            Faulted = false;
            if (_active) _activeState = UiInputState.Transitioning;
            var next = new UiInputOwner(screen, _generation + 1, restingState);
            _owner?.Close();
            _generation++;
            _owner = next;
            return _owner;
        }

        public bool Owns(UiInputOwner owner) => owner != null && ReferenceEquals(owner, _owner) && owner.IsOpen;

        /// <summary>지금 이 요청을 받을 수 있는지 본다. 아무것도 바꾸지 않는다.</summary>
        public UiInputResult Check(UiInputOwner owner, UiInputRequest request, bool conditionMet = false)
        {
            if (!Owns(owner)) return UiInputResult.OwnershipExpired;
            var state = State;
            if (request == UiInputRequest.StopAutoAttack)
            {
                if (!AutoAttackRunning || Paused || (state != UiInputState.Resolving && state != UiInputState.Presenting))
                    return UiInputResult.Blocked;
                return AutoAttackStopRequested ? UiInputResult.Duplicate : UiInputResult.Accepted;
            }
            if (request == UiInputRequest.PauseMenu)
            {
                if (_active || FrameUsed) return UiInputResult.Duplicate;
                return Paused && state != UiInputState.SaveFailed ? UiInputResult.Accepted : UiInputResult.Blocked;
            }
            if (Paused)
            {
                // 일시정지 중에는 조회만 남는다 (RD-20 §2). 더미 단축키도 조회다.
                if (request == UiInputRequest.KeyPiles) request = UiInputRequest.Inspect;
                else if (request != UiInputRequest.Inspect && request != UiInputRequest.Retry) return UiInputResult.Blocked;
            }

            var decided = UiInputMatrix.Decide(state, request, conditionMet);
            if (request == UiInputRequest.Inspect || decided == UiInputResult.Deferred) return decided;
            if (_active) return UiInputResult.Duplicate;
            if (decided != UiInputResult.Accepted) return decided;
            // 조회에는 프레임당 1건 제한을 걸지 않는다 (RD-20 §12.2).
            return FrameUsed && request != UiInputRequest.KeyPiles ? UiInputResult.Duplicate : UiInputResult.Accepted;
        }

        /// <summary>
        /// 명령 하나를 접수해 실행한다. 접수하는 순간 잠그므로 실행 중 다시 들어온 요청은 거부된다.
        /// 규칙이 거부하면(false) 프레임을 쓰지 않는다. 예외가 나면 잠금을 유지한 채 예외를 그대로 던진다.
        /// </summary>
        public UiInputResult Submit(UiInputOwner owner, UiInputRequest request, UiInputState workState, Func<bool> command, bool conditionMet = false)
        {
            if (command == null) throw new ArgumentNullException(nameof(command));
            var checkedResult = Check(owner, request, conditionMet);
            if (checkedResult != UiInputResult.Accepted) return checkedResult;

            var previousFrame = _usedFrame;
            _active = true;
            _activeState = workState;
            if (ConsumesFrame(request)) _usedFrame = _frame();
            bool done = false;
            bool ok = false;
            try
            {
                ok = command();
                done = true;
            }
            finally
            {
                _active = false;
                if (!done) Faulted = true;
            }
            if (ok) return UiInputResult.Accepted;
            _usedFrame = previousFrame;
            return UiInputResult.Invalid;
        }

        /// <summary>표시 작업이 실패했다. 동기화가 끝날 때까지 잠근다. 이전 소유권의 신고는 무시한다.</summary>
        public void Fault(UiInputOwner owner)
        {
            if (!Owns(owner)) return;
            _presentation = 0;
            Faulted = true;
        }

        /// <summary>
        /// 최신 정착 스냅숏으로 동기화한 뒤에만 오류 잠금을 푼다. 동기화가 다시 실패하면 잠금이 남는다.
        /// Core 명령을 다시 실행하는 곳이 아니다 (RD-02 §7).
        /// </summary>
        public bool Recover(UiInputOwner owner, Action sync)
        {
            if (!Owns(owner) || _active) return false;
            if (!Faulted) return true;
            RunSync(sync);
            return true;
        }

        /// <summary>연출 재생을 시작한다. 돌려준 번호는 이 재생의 세대이며 끝낼 때 다시 낸다. 시작할 수 없으면 0이다.</summary>
        public long BeginPresentation(UiInputOwner owner, UiInputState state = UiInputState.Presenting)
        {
            if (state != UiInputState.Presenting && state != UiInputState.EnemyActing)
                throw new ArgumentOutOfRangeException(nameof(state));
            if (!Owns(owner) || Faulted) return 0;
            _presentationState = state;
            return _presentation = ++_presentationSerial;
        }

        /// <summary>
        /// 재생을 끝낸다. 정상 종료·취소·건너뛰기가 같은 길을 쓴다: 세대를 먼저 닫고, 동기화하고, 잠금을 정리한다.
        /// 이미 닫힌 세대의 늦은 완료는 false이며 화면도 잠금도 바꾸지 않는다.
        /// </summary>
        public bool EndPresentation(long presentation, Action sync)
        {
            if (presentation == 0 || presentation != _presentation) return false;
            _presentation = 0;
            RunSync(sync);
            return true;
        }

        /// <summary>자동 공격 실행자가 시작을 알린다 (IMP-053). 새로 시작하면 이전 중지 요청은 남지 않는다.</summary>
        public bool BeginAutoAttack(UiInputOwner owner)
        {
            if (AutoAttackRunning || Check(owner, UiInputRequest.Progress) != UiInputResult.Accepted) return false;
            AutoAttackRunning = true;
            AutoAttackStopRequested = false;
            return true;
        }

        /// <summary>
        /// 자동 공격의 공격 하나를 실행한다. 중지를 요청했거나 화면·일시정지·오류로 멈춘 동안에는 실행하지 않는다.
        /// 예외가 나면 다른 명령과 같이 잠금을 유지한 채 그대로 던진다.
        /// </summary>
        public bool RunAutoAttackStep(UiInputOwner owner, Func<bool> attack)
        {
            if (attack == null) throw new ArgumentNullException(nameof(attack));
            if (!Owns(owner) || !AutoAttackRunning || AutoAttackStopRequested || Paused || _active || State != UiInputState.Resolving) return false;
            _active = true;
            _activeState = UiInputState.Resolving;
            bool done = false;
            try
            {
                bool ok = attack();
                done = true;
                return ok;
            }
            finally
            {
                _active = false;
                if (!done) Faulted = true;
            }
        }

        public void EndAutoAttack(UiInputOwner owner)
        {
            if (!Owns(owner)) return;
            AutoAttackRunning = false;
            AutoAttackStopRequested = false;
        }

        /// <summary>
        /// 진행 중인 자동 공격에 중지를 요청한다. 게임 상태를 바꾸지 않고 표시만 남기며, 진행 중인 판정을 끊지 않는다.
        /// 상태 6·7에서만 받는 유일한 예외이고 프레임당 1건 제한을 쓰지 않는다.
        /// </summary>
        public UiInputResult RequestAutoAttackStop(UiInputOwner owner)
        {
            var result = Check(owner, UiInputRequest.StopAutoAttack);
            if (result == UiInputResult.Accepted) AutoAttackStopRequested = true;
            return result;
        }

        bool FrameUsed => _usedFrame.HasValue && _usedFrame.Value == _frame();

        /// <summary>게임 상태를 바꾸는 요청만 프레임을 쓴다. 고르기·조회·화면 떠나기는 쓰지 않는다.</summary>
        static bool ConsumesFrame(UiInputRequest request) =>
            request == UiInputRequest.Progress || request == UiInputRequest.ConfirmSelection || request == UiInputRequest.SubmitChoice
            || request == UiInputRequest.PauseMenu || request == UiInputRequest.Retry;

        void RunSync(Action sync)
        {
            bool nested = _active;
            var outer = _activeState;
            _active = true;
            _activeState = UiInputState.Presenting;
            Faulted = true;
            try
            {
                sync?.Invoke();
                Faulted = false;
            }
            finally
            {
                _active = nested;
                _activeState = outer;
            }
        }
    }
}
