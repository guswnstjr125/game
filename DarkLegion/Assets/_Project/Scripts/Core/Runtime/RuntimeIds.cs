using System;

namespace DarkLegion.Core
{
    /// <summary>정적 콘텐츠 정의 ID의 종류 (`RD-03` §4, `RD-18` §4~5).</summary>
    public enum StaticContentKind
    {
        Class = 0,
        Card = 1,
        AllyMonster = 2,
        Enemy = 3,
        BossPattern = 4,
        Encounter = 5,
        Status = 6,
        FloorEffect = 7,
        Relic = 8,
        Effect = 9,
        NodeBuff = 10,
        MapSlotTemplate = 11,
        Event = 12,
        Pool = 13,
        Token = 14,
        EvolutionPath = 15,
        /// <summary>융합 레시피 정의(FusionRecipeDef). RD-18 §6.4 F10 <c>recipeIds</c>가 참조한다 (IMP-039B).</summary>
        FusionRecipe = 16
    }

    /// <summary>
    /// 정적 카탈로그 정의 참조 ID (`RD-03` §4, `RD-18` §4·§10).
    /// 실행 인스턴스 ID(<see cref="RunInstanceId"/>, <see cref="BattleEntityId"/>, <see cref="BattleCardInstanceId"/>)와
    /// 형식으로 분리해 정적 정의 ID만으로 특정 실행 개체를 지칭하는 혼용을 방지한다.
    /// </summary>
    public readonly struct StaticContentId : IEquatable<StaticContentId>
    {
        public StaticContentKind Kind { get; }
        public string Value { get; }

        public bool IsValid => Enum.IsDefined(typeof(StaticContentKind), Kind) && !string.IsNullOrWhiteSpace(Value);

        public StaticContentId(StaticContentKind kind, string value)
        {
            if (!Enum.IsDefined(typeof(StaticContentKind), kind))
            {
                throw new ArgumentOutOfRangeException(nameof(kind), kind, "unknown static content kind");
            }
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new ArgumentException("static content id must not be null or whitespace", nameof(value));
            }
            Kind = kind;
            Value = value;
        }

        public bool Equals(StaticContentId other) =>
            Kind == other.Kind && string.Equals(Value, other.Value, StringComparison.Ordinal);

        public override bool Equals(object obj) => obj is StaticContentId other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                return ((int)Kind * 397) ^ (Value != null ? StringComparer.Ordinal.GetHashCode(Value) : 0);
            }
        }

        public static bool operator ==(StaticContentId left, StaticContentId right) => left.Equals(right);
        public static bool operator !=(StaticContentId left, StaticContentId right) => !left.Equals(right);

        public override string ToString() => $"{Kind}:{Value}";
    }

    /// <summary>런 실행 수명 식별자 (`RD-02` §8, `RD-03` §4·§10, `RD-19` §4).</summary>
    public readonly struct RunLifetimeId : IEquatable<RunLifetimeId>
    {
        public string Value { get; }

        public bool IsValid => !string.IsNullOrWhiteSpace(Value);

        public RunLifetimeId(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new ArgumentException("run lifetime id must not be null or whitespace", nameof(value));
            }
            Value = value;
        }

        public bool Equals(RunLifetimeId other) => string.Equals(Value, other.Value, StringComparison.Ordinal);
        public override bool Equals(object obj) => obj is RunLifetimeId other && Equals(other);
        public override int GetHashCode() => Value != null ? StringComparer.Ordinal.GetHashCode(Value) : 0;
        public static bool operator ==(RunLifetimeId left, RunLifetimeId right) => left.Equals(right);
        public static bool operator !=(RunLifetimeId left, RunLifetimeId right) => !left.Equals(right);
        public override string ToString() => Value ?? string.Empty;
    }

    /// <summary>런 수명에 귀속되는 인스턴스 ID 종류 (`RD-03` §4, `RD-18` §9~10, `RD-19` §4~5).</summary>
    public enum RunInstanceKind
    {
        Card = 0,
        Relic = 1,
        NodeBuff = 2,
        MapNode = 3
    }

    /// <summary>
    /// 런 범위 실행 인스턴스 ID (`RD-03` §4, `RD-18` §10, `RD-19` §5).
    /// 동일 정의에서 만든 복수 카드·노드 버프도 런 안에서 고유한 <see cref="Sequence"/>를 가진다.
    /// </summary>
    public readonly struct RunInstanceId : IEquatable<RunInstanceId>
    {
        public RunLifetimeId RunId { get; }
        public RunInstanceKind Kind { get; }
        public int Sequence { get; }

        public bool IsValid => RunId.IsValid && Enum.IsDefined(typeof(RunInstanceKind), Kind) && Sequence >= 1;

        public RunInstanceId(RunLifetimeId runId, RunInstanceKind kind, int sequence)
        {
            if (!runId.IsValid) throw new ArgumentException("invalid run lifetime id", nameof(runId));
            if (!Enum.IsDefined(typeof(RunInstanceKind), kind)) throw new ArgumentOutOfRangeException(nameof(kind), kind, "unknown run instance kind");
            if (sequence < 1) throw new ArgumentOutOfRangeException(nameof(sequence), sequence, "sequence must be >= 1");

            RunId = runId;
            Kind = kind;
            Sequence = sequence;
        }

        public bool Equals(RunInstanceId other) =>
            RunId.Equals(other.RunId) && Kind == other.Kind && Sequence == other.Sequence;

        public override bool Equals(object obj) => obj is RunInstanceId other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = RunId.GetHashCode();
                hash = (hash * 397) ^ (int)Kind;
                hash = (hash * 397) ^ Sequence;
                return hash;
            }
        }

        public static bool operator ==(RunInstanceId left, RunInstanceId right) => left.Equals(right);
        public static bool operator !=(RunInstanceId left, RunInstanceId right) => !left.Equals(right);
        public override string ToString() => $"{RunId}/{Kind}#{Sequence}";
    }

    /// <summary>
    /// 전투 실행 세션 ID (`RD-02` §8, `RD-03` §4, `RD-19` §5).
    /// 같은 노드를 체크포인트에서 재시작해도 새 <see cref="SessionSequence"/>를 부여한다.
    /// </summary>
    public readonly struct BattleSessionId : IEquatable<BattleSessionId>
    {
        public RunLifetimeId RunId { get; }
        public int SessionSequence { get; }

        public bool IsValid => RunId.IsValid && SessionSequence >= 1;

        public BattleSessionId(RunLifetimeId runId, int sessionSequence)
        {
            if (!runId.IsValid) throw new ArgumentException("invalid run lifetime id", nameof(runId));
            if (sessionSequence < 1) throw new ArgumentOutOfRangeException(nameof(sessionSequence), sessionSequence, "session sequence must be >= 1");

            RunId = runId;
            SessionSequence = sessionSequence;
        }

        public bool Equals(BattleSessionId other) =>
            RunId.Equals(other.RunId) && SessionSequence == other.SessionSequence;

        public override bool Equals(object obj) => obj is BattleSessionId other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                return (RunId.GetHashCode() * 397) ^ SessionSequence;
            }
        }

        public static bool operator ==(BattleSessionId left, BattleSessionId right) => left.Equals(right);
        public static bool operator !=(BattleSessionId left, BattleSessionId right) => !left.Equals(right);
        public override string ToString() => $"{RunId}/B{SessionSequence}";
    }

    /// <summary>전장 개체 생성 경로 (`RD-03` §4, `RD-04` §4.3, `RD-18` §10·§12).</summary>
    public enum BattleEntityOrigin
    {
        Player = 0,
        NormalSummon = 1,
        Resummon = 2,
        Revive = 3,
        FusionResult = 4,
        Token = 5,
        EnemySpawn = 6,
        BossSpawn = 7,
        BossMinion = 8
    }

    /// <summary>
    /// 전투 세션 범위의 전장 개체 ID (`RD-03` §4, `RD-04` `RD04-S03~S06`, `RD-18` §10).
    /// 소환·재소환·부활·융합 결과·토큰·슬롯 재사용마다 새로 발급하며 진화·자리 이동에서는 유지한다.
    /// </summary>
    public readonly struct BattleEntityId : IEquatable<BattleEntityId>
    {
        public BattleSessionId SessionId { get; }
        public int Sequence { get; }

        public bool IsValid => SessionId.IsValid && Sequence >= 1;

        public BattleEntityId(BattleSessionId sessionId, int sequence)
        {
            if (!sessionId.IsValid) throw new ArgumentException("invalid battle session id", nameof(sessionId));
            if (sequence < 1) throw new ArgumentOutOfRangeException(nameof(sequence), sequence, "sequence must be >= 1");

            SessionId = sessionId;
            Sequence = sequence;
        }

        public bool Equals(BattleEntityId other) =>
            SessionId.Equals(other.SessionId) && Sequence == other.Sequence;

        public override bool Equals(object obj) => obj is BattleEntityId other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                return (SessionId.GetHashCode() * 397) ^ Sequence;
            }
        }

        public static bool operator ==(BattleEntityId left, BattleEntityId right) => left.Equals(right);
        public static bool operator !=(BattleEntityId left, BattleEntityId right) => !left.Equals(right);
        public override string ToString() => $"{SessionId}/E#{Sequence}";
    }

    /// <summary>전투 세션 범위의 임시/전투 생성 저주 카드 인스턴스 ID (`RD-03` §4, `RD-18` §10).</summary>
    public readonly struct BattleCardInstanceId : IEquatable<BattleCardInstanceId>
    {
        public BattleSessionId SessionId { get; }
        public int Sequence { get; }

        public bool IsValid => SessionId.IsValid && Sequence >= 1;

        public BattleCardInstanceId(BattleSessionId sessionId, int sequence)
        {
            if (!sessionId.IsValid) throw new ArgumentException("invalid battle session id", nameof(sessionId));
            if (sequence < 1) throw new ArgumentOutOfRangeException(nameof(sequence), sequence, "sequence must be >= 1");

            SessionId = sessionId;
            Sequence = sequence;
        }

        public bool Equals(BattleCardInstanceId other) =>
            SessionId.Equals(other.SessionId) && Sequence == other.Sequence;

        public override bool Equals(object obj) => obj is BattleCardInstanceId other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                return (SessionId.GetHashCode() * 397) ^ Sequence;
            }
        }

        public static bool operator ==(BattleCardInstanceId left, BattleCardInstanceId right) => left.Equals(right);
        public static bool operator !=(BattleCardInstanceId left, BattleCardInstanceId right) => !left.Equals(right);
        public override string ToString() => $"{SessionId}/C#{Sequence}";
    }

    /// <summary>ID·참조·복원 검증 실패 사유 (`RD-02` §8, `RD-04` `RD04-S06`, `RD-18` §11, `RD-19` §9).</summary>
    public enum IdValidationError
    {
        None = 0,
        EmptyOrInvalidFormat = 1,
        KindMismatch = 2,
        RunLifetimeMismatch = 3,
        BattleSessionMismatch = 4,
        NotRegistered = 5,
        RetiredOrRemoved = 6,
        DuplicateId = 7,
        CounterCollision = 8,
        TargetNotAliveOrUntargetable = 9
    }

    /// <summary>ID·참조 검증 결과.</summary>
    public readonly struct IdValidationResult
    {
        public bool IsValid => Error == IdValidationError.None;
        public IdValidationError Error { get; }
        public string Reason { get; }

        private IdValidationResult(IdValidationError error, string reason)
        {
            Error = error;
            Reason = reason ?? string.Empty;
        }

        public static IdValidationResult Ok() => new IdValidationResult(IdValidationError.None, string.Empty);

        public static IdValidationResult Fail(IdValidationError error, string reason)
        {
            if (error == IdValidationError.None) throw new ArgumentException("failure error must not be None", nameof(error));
            return new IdValidationResult(error, reason);
        }
    }
}
