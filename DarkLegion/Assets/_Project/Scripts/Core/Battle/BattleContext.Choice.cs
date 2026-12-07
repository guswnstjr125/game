using System;

namespace DarkLegion.Core
{
    public sealed partial class BattleContext
    {
        private JudgmentUnitId? _choiceEnabledJudgment;
        private BattleChoiceRequest _choice;
        private Func<BattleChoiceId, BattleChoiceRequest> _pendingChoice;
        private int _choiceSequence;
        private bool _submittingChoice;

        private bool ChoiceBattleEnded => !Ids.IsActive || State == BattleState.End || Outcome != BattleOutcome.None;
        private bool ChoiceEmergencyStopped => Queue.EmergencyStopped || Outcome == BattleOutcome.EmergencyStopped;
        internal bool BlocksNormalInput => _choice != null && !Events.HasActiveJu;
        internal bool CanOpenLegacyChoice => !ChoiceEmergencyStopped && !ChoiceBattleEnded
            && !IsDeliveringEvents && (Events.HasActiveJu ? _choiceEnabledJudgment.HasValue && _pendingChoice == null : _choice == null);
        internal bool CanResolveLegacyChoice => !IsDeliveringEvents && !ChoiceEmergencyStopped && !ChoiceBattleEnded
            && !Events.HasActiveJu && !_submittingChoice;

        public BattleChoiceRequest ActiveChoice => Events.HasActiveJu || ChoiceEmergencyStopped || ChoiceBattleEnded ? null : _choice;

        /// <summary>사용자 JU에서 다음 선택을 예약한다. 검증 함수는 현재 상태를 읽기만 해야 한다.</summary>
        public bool RequestChoice<T>(Func<T, bool> validate, Action<BattleContext, T> continuation)
            => RequestChoice(validate, continuation, legacy: false);

        internal bool RequestChoice<T>(Func<T, bool> validate, Action<BattleContext, T> continuation, bool legacy)
        {
            if (validate == null) throw new ArgumentNullException(nameof(validate));
            if (continuation == null) throw new ArgumentNullException(nameof(continuation));
            if (!_choiceEnabledJudgment.HasValue || !Events.HasActiveJu || IsDeliveringEvents
                || _pendingChoice != null || ChoiceEmergencyStopped || ChoiceBattleEnded) return false;

            var openingJudgment = _choiceEnabledJudgment.Value;
            _pendingChoice = id => new BattleChoiceRequest<T>(id, openingJudgment, validate, continuation, legacy);
            return true;
        }

        /// <summary>현재 후보를 읽기 전용 스냅숏으로 가져온다. 조회와 검증은 JU를 열지 않는다.</summary>
        public System.Collections.Generic.IReadOnlyList<T> QueryPreselection<T>(
            System.Collections.Generic.IEnumerable<T> candidates, Func<T, bool> validate)
        {
            var valid = new System.Collections.Generic.List<T>();
            if (CanPreselect)
                foreach (var candidate in candidates)
                    if (validate(candidate)) valid.Add(candidate);
            return valid.AsReadOnly();
        }

        /// <summary>활성 중간 선택에서 현재 유효한 후보만 조회한다.</summary>
        public System.Collections.Generic.IReadOnlyList<T> QueryChoice<T>(BattleChoiceId id,
            System.Collections.Generic.IEnumerable<T> candidates)
        {
            var valid = new System.Collections.Generic.List<T>();
            if (ActiveChoice is BattleChoiceRequest<T> request && request.Id.Equals(id))
                foreach (var candidate in candidates)
                    if (request.Validate(candidate)) valid.Add(candidate);
            return valid.AsReadOnly();
        }

        private bool CanPreselect => State == BattleState.PlayerPhase && !ChoiceBattleEnded && !ChoiceEmergencyStopped
            && !IsDeliveringEvents && !Events.HasActiveJu && !_submittingChoice && _choice == null;

        /// <summary>후보 조건을 다시 검사한 뒤 사용자 JU를 열고 비용 및 효과 실행을 호출한다.</summary>
        public ChoiceSubmission SubmitPreselection<T>(JudgmentInputRecord input, T selection,
            Func<T, bool> validate, Action<BattleContext, T> execute)
        {
            if (ChoiceEmergencyStopped) return new ChoiceSubmission(ChoiceSubmissionStatus.EmergencyStopped);
            if (ChoiceBattleEnded) return new ChoiceSubmission(ChoiceSubmissionStatus.BattleEnded);
            if (!CanPreselect) return new ChoiceSubmission(ChoiceSubmissionStatus.Busy);
            _submittingChoice = true;
            try
            {
                if (!validate(selection)) return new ChoiceSubmission(ChoiceSubmissionStatus.InvalidSelection);
                return new ChoiceSubmission(ChoiceSubmissionStatus.Accepted,
                    ExecuteJudgmentCore(input, context => execute(context, selection), JudgmentInputKind.Player));
            }
            finally
            {
                _submittingChoice = false;
            }
        }

        public ChoiceSubmission SubmitChoice<T>(BattleChoiceId id, T selection)
        {
            if (ChoiceEmergencyStopped) return new ChoiceSubmission(ChoiceSubmissionStatus.EmergencyStopped);
            if (ChoiceBattleEnded) return new ChoiceSubmission(ChoiceSubmissionStatus.BattleEnded);
            if (_submittingChoice || Events.HasActiveJu || IsDeliveringEvents)
                return new ChoiceSubmission(ChoiceSubmissionStatus.Busy);
            if (id.Sequence < 1) return new ChoiceSubmission(ChoiceSubmissionStatus.UnknownRequest);
            if (!id.SessionId.Equals(SessionId)) return new ChoiceSubmission(ChoiceSubmissionStatus.WrongSession);
            if (_choice == null || !_choice.Id.Equals(id))
                return new ChoiceSubmission(id.Sequence <= _choiceSequence
                    ? ChoiceSubmissionStatus.StaleRequest : ChoiceSubmissionStatus.UnknownRequest);

            _submittingChoice = true;
            try
            {
                if (!(_choice is BattleChoiceRequest<T> request) || !request.Validate(selection))
                    return new ChoiceSubmission(ChoiceSubmissionStatus.InvalidSelection);

                _choice = null;
                var input = new JudgmentInputRecord("SubmitChoice");
                var batch = ExecuteJudgmentCore(input, context => request.Continue(context, selection), JudgmentInputKind.Player);
                return new ChoiceSubmission(ChoiceSubmissionStatus.Accepted, batch);
            }
            finally
            {
                _submittingChoice = false;
            }
        }
    }
}
