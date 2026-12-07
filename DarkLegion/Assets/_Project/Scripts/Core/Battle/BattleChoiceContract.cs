using System;

namespace DarkLegion.Core
{
    public enum JudgmentInputKind { System, Player }

    public readonly struct BattleChoiceId : IEquatable<BattleChoiceId>
    {
        public BattleSessionId SessionId { get; }
        public int Sequence { get; }

        internal BattleChoiceId(BattleSessionId sessionId, int sequence)
        {
            SessionId = sessionId;
            Sequence = sequence;
        }

        public bool Equals(BattleChoiceId other) => SessionId.Equals(other.SessionId) && Sequence == other.Sequence;
        public override bool Equals(object obj) => obj is BattleChoiceId other && Equals(other);
        public override int GetHashCode() => unchecked((SessionId.GetHashCode() * 397) ^ Sequence);
    }

    public enum ChoiceSubmissionStatus
    {
        Accepted,
        UnknownRequest,
        StaleRequest,
        WrongSession,
        InvalidSelection,
        Busy,
        BattleEnded,
        EmergencyStopped
    }

    public sealed class ChoiceSubmission
    {
        public ChoiceSubmissionStatus Status { get; }
        public JudgmentEventBatch Batch { get; }

        internal ChoiceSubmission(ChoiceSubmissionStatus status, JudgmentEventBatch batch = null)
        {
            Status = status;
            Batch = batch;
        }
    }

    public abstract class BattleChoiceRequest
    {
        public BattleChoiceId Id { get; }
        public JudgmentUnitId OpeningJudgment { get; }

        internal BattleChoiceRequest(BattleChoiceId id, JudgmentUnitId openingJudgment)
        {
            Id = id;
            OpeningJudgment = openingJudgment;
        }
    }

    public sealed class BattleChoiceRequest<T> : BattleChoiceRequest
    {
        internal bool IsLegacy { get; }
        internal Func<T, bool> Validate { get; }
        internal Action<BattleContext, T> Continue { get; }

        internal BattleChoiceRequest(BattleChoiceId id, JudgmentUnitId openingJudgment,
            Func<T, bool> validate, Action<BattleContext, T> continuation, bool legacy) : base(id, openingJudgment)
        {
            IsLegacy = legacy;
            Validate = validate;
            Continue = continuation;
        }
    }
}
