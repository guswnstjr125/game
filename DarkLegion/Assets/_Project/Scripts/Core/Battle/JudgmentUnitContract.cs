using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace DarkLegion.Core
{
    /// <summary>전투 세션 안의 판정 단위(JU) 식별자 (`RD-01` §4.3, `RD-03` §4).</summary>
    public readonly struct JudgmentUnitId : IEquatable<JudgmentUnitId>
    {
        public BattleSessionId SessionId { get; }
        public int Sequence { get; }

        public bool IsValid => SessionId.IsValid && Sequence >= 1;

        public JudgmentUnitId(BattleSessionId sessionId, int sequence)
        {
            if (!sessionId.IsValid) throw new ArgumentException("invalid battle session id", nameof(sessionId));
            if (sequence < 1) throw new ArgumentOutOfRangeException(nameof(sequence), sequence, "JU sequence must be >= 1");
            SessionId = sessionId;
            Sequence = sequence;
        }

        public bool Equals(JudgmentUnitId other) => SessionId.Equals(other.SessionId) && Sequence == other.Sequence;
        public override bool Equals(object obj) => obj is JudgmentUnitId other && Equals(other);

        public override int GetHashCode()
        {
            unchecked { return (SessionId.GetHashCode() * 397) ^ Sequence; }
        }

        public static bool operator ==(JudgmentUnitId left, JudgmentUnitId right) => left.Equals(right);
        public static bool operator !=(JudgmentUnitId left, JudgmentUnitId right) => !left.Equals(right);
        public override string ToString() => $"{SessionId}/JU#{Sequence}";
    }

    /// <summary>전투 밖에서 특정 사건을 지시할 때 쓰는 전투 식별 + 순번 참조 (`RD-03` §4).</summary>
    public readonly struct BattleEventRef : IEquatable<BattleEventRef>
    {
        public BattleSessionId SessionId { get; }
        public int Sequence { get; }

        public bool IsValid => SessionId.IsValid && Sequence >= 1;

        public BattleEventRef(BattleSessionId sessionId, int sequence)
        {
            if (!sessionId.IsValid) throw new ArgumentException("invalid battle session id", nameof(sessionId));
            if (sequence < 1) throw new ArgumentOutOfRangeException(nameof(sequence), sequence, "event sequence must be >= 1");
            SessionId = sessionId;
            Sequence = sequence;
        }

        public bool Equals(BattleEventRef other) => SessionId.Equals(other.SessionId) && Sequence == other.Sequence;
        public override bool Equals(object obj) => obj is BattleEventRef other && Equals(other);

        public override int GetHashCode()
        {
            unchecked { return (SessionId.GetHashCode() * 397) ^ Sequence; }
        }

        public static bool operator ==(BattleEventRef left, BattleEventRef right) => left.Equals(right);
        public static bool operator !=(BattleEventRef left, BattleEventRef right) => !left.Equals(right);
        public override string ToString() => $"{SessionId}/EV#{Sequence}";
    }

    /// <summary>JU 정착 결과 코드 (`RD-01` §4.3).</summary>
    public enum JudgmentResultCode
    {
        Ok = 0,
        AwaitChoice = 1,
        BattleEndedVictory = 2,
        BattleEndedDefeat = 3,
        EmergencyStopped = 4
    }

    /// <summary>사건 단계 구분 (`RD-01` §4.3 `RD01-J05`).</summary>
    public enum BattleEventStage
    {
        Primary = 0,
        Derived = 1,
        Settled = 2
    }

    /// <summary>
    /// 사건 공통 종류 (`RD-01` §4.8 최소 공통 4종 + Core 행동 실행 경로 연결 및 T6-27 계약 수용).
    /// 개별 규칙 사건 확장은 각 후속 RD 담당 Issue에서 추가한다.
    /// </summary>
    public enum BattleEventKind
    {
        JuStarted = 0,
        ActionExecuted = 1,
        DamageApplied = 2,
        UnitDied = 3,
        UnitSummoned = 4,
        EnemyActionResolved = 5,
        Diagnostic = 6,
        EmergencyStopped = 7,
        Settled = 8,
        /// <summary>사망·제거로 인한 칸 해제 (`RD-05` §9.1·§16.2, `RD05-E01` 충원 예약 여부 기록).</summary>
        SlotReleased = 9,
        /// <summary>상태·Shield의 실제 변화 (`RD-10` §10). DetailCode = "종류#수명번호".</summary>
        StatusChanged = 10,
        /// <summary>적 행동 예고 확정 (`RD-06` §13.2, 단계 2). DetailCode = "예고ID:행동ID:분류" ("행동 불가"는 분류 Disabled).</summary>
        IntentFixed = 11,
        /// <summary>실행 직전 예고 대상 재선택 (`RD-06` §10, T6-10~12·T6-27). DetailCode = "예고ID:이전대상순번->새대상순번"(없으면 none), ResolutionReason = 변경 사유.</summary>
        EnemyTargetChanged = 12,
        /// <summary>보스 페이즈 전환 (`RD-16` §9). 피해 묶음·사망 처리 뒤 전투당 1회. DetailCode = "phase:N".</summary>
        BossPhaseChanged = 13,
        CardsDrawn = 14,
        DeckRecycled = 15,
        CardMoved = 16,
        HandOverflow = 17,
        /// <summary>토큰 생성 결과 (RD08-K02). 요청·실제 수량과 토큰 정의·생성 개체 ID를 담는다.</summary>
        TokensCreated = 18,
        EchoReserved = 19,
        EchoExecuted = 20,
        CardCreated = 21,
        CardRemoved = 22,
        CardUsed = 23,
        CrystalChanged = 24,
        /// <summary>희생 (`RD-08` §13.2). Target = 희생 개체, CardInstanceId = 희생시킨 카드, DetailCode = "Card:연결 카드" 또는 "Token".</summary>
        Sacrificed = 25,
        /// <summary>희생 건너뜀 (`RD08-S12`). DetailCode = 사유 (Dead·NoSlot).</summary>
        SacrificeSkipped = 26,
        /// <summary>아군 희생 소환 칸 예약 (`RD08-S13`). DetailCode = 칸.</summary>
        AllySummonSlotReserved = 27,
        /// <summary>아군 희생 소환 칸 예약 소비 (소환 성공).</summary>
        AllySummonSlotConsumed = 28,
        /// <summary>아군 희생 소환 칸 예약 해제 (소환 실패·정착 정리).</summary>
        AllySummonSlotReleased = 29,
        /// <summary>희생 카드의 예약 소환 실패 (예약 칸 없음).</summary>
        AllySummonFailed = 30,
        /// <summary>회복 (`RD-08` §13.2): 대상, 요청량·실제량·초과량, 원천.</summary>
        Healed = 31,
        /// <summary>부활 (`RD08-R06`·`Z01`): 카드 인스턴스 ID, 새 전장 개체 ID, 칸, 부활시킨 카드. 소환 사건이 아니다.</summary>
        Revived = 32,
        /// <summary>부활 실패 (`RD08-R07`): 사유 (대상 무효·빈 칸 없음). 카드는 이동하지 않는다.</summary>
        ReviveFailed = 33,
        /// <summary>사망 표식 부여 (`RD08-V03`).</summary>
        DeathMarkAdded = 34,
        /// <summary>사망 표식 삭제 (`RD08-V04`).</summary>
        DeathMarkRemoved = 35,
        /// <summary>융합 실행 (`RD-09` §8): 실행 직전 재검증 통과. DetailCode = "레시피:Field|Hand", CardInstanceId = 융합 카드.</summary>
        FusionExecuted = 36,
        /// <summary>융합 효과 전체 건너뜀 (`RD-09` F06): 실행 직전 재검증 실패. ResolutionReason = 사유. 부분 소비·환불 없음.</summary>
        FusionSkipped = 37,
        /// <summary>융합 재료 이탈 (`RD-09` F08): 사망·희생이 아니다. Target = 전장 재료 개체(손패 재료면 null), CardInstanceId = 재료 카드(토큰이면 null).</summary>
        FusionMaterialRemoved = 38,
        /// <summary>융합 결과 생성 (`RD-09` §8): Target = 전장 결과 개체, 또는 CardInstanceId = 손패 결과 카드. DetailCode = 결과 정의.</summary>
        FusionResultCreated = 39,
        /// <summary>생존 진행 (`RD-09` E02·E03, §8): Target = 개체, DetailCode = "정의:단계:이전>이후 진행도", AfterValue = 새 진행도.</summary>
        EvolutionProgressed = 40,
        /// <summary>진화 전이 (`RD-09` §7·§8): Target = 같은 개체, DetailCode = "이전 정의>새 정의", AfterValue = 추첨 값(분기 경로만),
        /// ResolutionReason = "Stage:이전>이후;Hp:현재/최대".</summary>
        Evolved = 41,
        /// <summary>성장 특성 활성화 (`RD-09` A-08): Target = 개체, CardInstanceId = 활성화 카드.</summary>
        EvolutionActivated = 42,
        /// <summary>원소 변환 (`RD-15` 원소 부여): Target = 같은 개체, CardInstanceId = 부여 카드, DetailCode = "이전 정의>새 정의:원소".</summary>
        ElementTransformed = 43,
        /// <summary>원소 강화 (`RD-15` R3-A 강화표, `RD-21` DEC-03): Target = 개체, CardInstanceId = 부여 카드, DetailCode = 원소.</summary>
        ElementEnhanced = 44,
        /// <summary>노드 버프 전투 효과 적용 (`RD-10` B04): DetailCode = "정의ID#순번".</summary>
        NodeBuffApplied = 45,
        /// <summary>정예·보스 전투 중 층 디버프 후보 기록 (`RD-10` D02): DetailCode = "정의ID:원인ID".</summary>
        FloorDebuffPending = 46,
        /// <summary>전투 한정 보스 전용 디버프 적용 (`RD-10` §8): DetailCode = "정의ID:행동ID".</summary>
        BossDebuffApplied = 47,
        /// <summary>전투 한정 보스 전용 디버프 만료 (`RD-10` §8): DetailCode = 정의ID.</summary>
        BossDebuffExpired = 48,
        /// <summary>적 하수인 소환 행동의 결과 (`RD-04` §10, RV-04-02): Actor = 소환한 적, DeltaValue = 요청 수, AfterValue = 실제 수,
        /// DetailCode = "정의ID:버린 수", ResolutionReason = 버린 사유 (빈 칸 부족 NoEmptySlot, 소환 한도 SpawnLimit, 전투 종료·중단 BattleStopped, 버리지 않았으면 null).</summary>
        EnemySummonResolved = 49,
        /// <summary>함정 설치 (DC-TRP-03): CardInstanceId = 함정 카드, DeltaValue = 설치 순번, AfterValue = 설치된 수, DetailCode = 카드 ID.</summary>
        TrapInstalled = 50,
        /// <summary>함정 발동 확정 (DC-TRP-13 S3): Actor = 원인 적, Target = 대상, DeltaValue = 설치 순번, DetailCode = "카드ID:조건".</summary>
        TrapFired = 51,
        /// <summary>함정이 설치 영역을 떠남 (DC-TRP-07): DeltaValue = 설치 순번, ResolutionReason = Fired·Expired·BattleEnd.</summary>
        TrapRemoved = 52
    }

    /// <summary>사건 원천 표시 (`RD-01` §4.3).</summary>
    public enum BattleEventSource
    {
        System = 0,
        DirectAttack = 1,
        Skill = 2,
        Area = 3,
        StatusTick = 4,
        Counter = 5,
        Trigger = 6,
        Summon = 7,
        Sacrifice = 8,
        EnemyAction = 9,
        Diagnostic = 10,
        Reflect = 11,
        Revive = 12,
        Heal = 13,
        /// <summary>융합 Main (`RD-09` §4·§8).</summary>
        Fusion = 14,
        /// <summary>진화 Main (`RD-09` §6·§8, 단계 9 시스템 처리).</summary>
        Evolution = 15,
        /// <summary>함정 효과 (상세 설계 §6.3.2). 처치자 개체가 없다.</summary>
        Trap = 16
    }

    /// <summary>JU를 만든 입력 기록 (`RD-01` §4.3). 불변 값이며 시각·프레임·객체 주소를 담지 않는다.</summary>
    public sealed class JudgmentInputRecord : IEquatable<JudgmentInputRecord>
    {
        public string ActionKind { get; }
        public BattleEntityId? ActorEntityId { get; }
        public BattleEntityId? TargetEntityId { get; }
        public int? CardInstanceId { get; }

        public JudgmentInputRecord(
            string actionKind,
            BattleEntityId? actorEntityId = null,
            BattleEntityId? targetEntityId = null,
            int? cardInstanceId = null)
        {
            if (string.IsNullOrWhiteSpace(actionKind))
            {
                throw new ArgumentException("actionKind must not be null or whitespace", nameof(actionKind));
            }
            if (actorEntityId.HasValue && !actorEntityId.Value.IsValid)
            {
                throw new ArgumentException("invalid actor entity id", nameof(actorEntityId));
            }
            if (targetEntityId.HasValue && !targetEntityId.Value.IsValid)
            {
                throw new ArgumentException("invalid target entity id", nameof(targetEntityId));
            }
            if (cardInstanceId.HasValue && cardInstanceId.Value < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(cardInstanceId), "cardInstanceId must be >= 1");
            }
            ActionKind = actionKind;
            ActorEntityId = actorEntityId;
            TargetEntityId = targetEntityId;
            CardInstanceId = cardInstanceId;
        }

        public bool Equals(JudgmentInputRecord other)
        {
            if (ReferenceEquals(other, null)) return false;
            return string.Equals(ActionKind, other.ActionKind, StringComparison.Ordinal)
                && Nullable.Equals(ActorEntityId, other.ActorEntityId)
                && Nullable.Equals(TargetEntityId, other.TargetEntityId)
                && CardInstanceId == other.CardInstanceId;
        }

        public override bool Equals(object obj) => Equals(obj as JudgmentInputRecord);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = StringComparer.Ordinal.GetHashCode(ActionKind);
                hash = (hash * 397) ^ ActorEntityId.GetHashCode();
                hash = (hash * 397) ^ TargetEntityId.GetHashCode();
                hash = (hash * 397) ^ CardInstanceId.GetHashCode();
                return hash;
            }
        }
    }

    /// <summary>
    /// 사건 1건의 불변 공통 기록 (`RD-01` §4.3~§4.4, `RD-03` §4, `RD-05` `T5-47`/`T5-48`, `RD-06` `T6-27` 공통 필드 계약).
    /// Unity 객체·Core 객체 참조·시스템 시각·프레임 번호를 일체 담지 않으며 외부에서 변경할 수 없다.
    /// </summary>
    public sealed class BattleEventRecord : IEquatable<BattleEventRecord>
    {
        public RunLifetimeId RunId => SessionId.RunId;
        public BattleSessionId SessionId { get; }
        public JudgmentUnitId JuId { get; }
        public int Sequence { get; }
        public BattleEventRef EventRef => new BattleEventRef(SessionId, Sequence);
        public int? CauseSequence { get; }
        public int RootSequence { get; }
        public BattleEventStage Stage { get; }
        public BattleEventKind Kind { get; }
        public BattleEventSource Source { get; }
        public BattleEntityId? ActorEntityId { get; }
        public BattleEntityId? TargetEntityId { get; }
        public int? CardInstanceId { get; }
        public int? DeltaValue { get; }
        public int? AfterValue { get; }
        public string DetailCode { get; }
        /// <summary>T6-27 공통 계약 필드: 적 행동 사건과 예고 확정 사건을 연결하는 예고 ID (`IMP-016A/B`에서 발행).</summary>
        public string IntentId { get; }
        /// <summary>T6-27 공통 계약 필드: 적 행동 변경·차단·대상 없음 사유 추적 코드 (`IMP-016A/B`에서 발행).</summary>
        public string ResolutionReason { get; }
        /// <summary>충원 사건에서 배치 뒤 남은 대기 적 수 (`RD04-Q05`, RV-01-01). 종류와 순서는 담지 않는다. 다른 사건은 null.</summary>
        public int? RemainingReserve { get; }

        internal BattleEventRecord(
            BattleSessionId sessionId,
            JudgmentUnitId juId,
            int sequence,
            int? causeSequence,
            int rootSequence,
            BattleEventStage stage,
            BattleEventKind kind,
            BattleEventSource source,
            BattleEntityId? actorEntityId,
            BattleEntityId? targetEntityId,
            int? cardInstanceId,
            int? deltaValue,
            int? afterValue,
            string detailCode,
            string intentId,
            string resolutionReason,
            int? remainingReserve = null)
        {
            SessionId = sessionId;
            JuId = juId;
            Sequence = sequence;
            CauseSequence = causeSequence;
            RootSequence = rootSequence;
            Stage = stage;
            Kind = kind;
            Source = source;
            ActorEntityId = actorEntityId;
            TargetEntityId = targetEntityId;
            CardInstanceId = cardInstanceId;
            DeltaValue = deltaValue;
            AfterValue = afterValue;
            DetailCode = detailCode ?? string.Empty;
            IntentId = intentId;
            ResolutionReason = resolutionReason;
            RemainingReserve = remainingReserve;
        }

        public bool Equals(BattleEventRecord other)
        {
            if (ReferenceEquals(other, null)) return false;
            return SessionId.Equals(other.SessionId)
                && JuId.Equals(other.JuId)
                && Sequence == other.Sequence
                && CauseSequence == other.CauseSequence
                && RootSequence == other.RootSequence
                && Stage == other.Stage
                && Kind == other.Kind
                && Source == other.Source
                && Nullable.Equals(ActorEntityId, other.ActorEntityId)
                && Nullable.Equals(TargetEntityId, other.TargetEntityId)
                && CardInstanceId == other.CardInstanceId
                && DeltaValue == other.DeltaValue
                && AfterValue == other.AfterValue
                && RemainingReserve == other.RemainingReserve
                && string.Equals(DetailCode, other.DetailCode, StringComparison.Ordinal)
                && string.Equals(IntentId, other.IntentId, StringComparison.Ordinal)
                && string.Equals(ResolutionReason, other.ResolutionReason, StringComparison.Ordinal);
        }

        public override bool Equals(object obj) => Equals(obj as BattleEventRecord);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = SessionId.GetHashCode();
                hash = (hash * 397) ^ JuId.GetHashCode();
                hash = (hash * 397) ^ Sequence;
                hash = (hash * 397) ^ CauseSequence.GetHashCode();
                hash = (hash * 397) ^ RootSequence;
                hash = (hash * 397) ^ (int)Stage;
                hash = (hash * 397) ^ (int)Kind;
                hash = (hash * 397) ^ (int)Source;
                hash = (hash * 397) ^ ActorEntityId.GetHashCode();
                hash = (hash * 397) ^ TargetEntityId.GetHashCode();
                hash = (hash * 397) ^ CardInstanceId.GetHashCode();
                hash = (hash * 397) ^ DeltaValue.GetHashCode();
                hash = (hash * 397) ^ AfterValue.GetHashCode();
                hash = (hash * 397) ^ RemainingReserve.GetHashCode();
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(DetailCode);
                hash = (hash * 397) ^ (IntentId != null ? StringComparer.Ordinal.GetHashCode(IntentId) : 0);
                hash = (hash * 397) ^ (ResolutionReason != null ? StringComparer.Ordinal.GetHashCode(ResolutionReason) : 0);
                return hash;
            }
        }
    }

    /// <summary>
    /// 닫힌 JU 1건의 불변 사건 목록 (`RD-01` §4.2~§4.3).
    /// 내부 이벤트 배열은 복제 후 <see cref="ReadOnlyCollection{T}"/>로 감싸 외부 변조가 원천 불가능하다.
    /// </summary>
    public sealed class JudgmentEventBatch : IEquatable<JudgmentEventBatch>
    {
        public RunLifetimeId RunId => SessionId.RunId;
        public BattleSessionId SessionId { get; }
        public int BattleSeed { get; }
        public JudgmentUnitId JuId { get; }
        public JudgmentInputRecord Input { get; }
        public string DataVersion { get; }
        public long RngConsumedStart { get; }
        public long RngConsumedEnd { get; }
        public long RngConsumedDelta => RngConsumedEnd - RngConsumedStart;
        public JudgmentResultCode ResultCode { get; }
        public IReadOnlyList<BattleEventRecord> Events { get; }

        internal JudgmentEventBatch(
            BattleSessionId sessionId,
            int battleSeed,
            JudgmentUnitId juId,
            JudgmentInputRecord input,
            string dataVersion,
            long rngConsumedStart,
            long rngConsumedEnd,
            JudgmentResultCode resultCode,
            BattleEventRecord[] closedEvents)
        {
            SessionId = sessionId;
            BattleSeed = battleSeed;
            JuId = juId;
            Input = input;
            DataVersion = dataVersion;
            RngConsumedStart = rngConsumedStart;
            RngConsumedEnd = rngConsumedEnd;
            ResultCode = resultCode;
            var copy = new BattleEventRecord[closedEvents.Length];
            Array.Copy(closedEvents, copy, closedEvents.Length);
            Events = new ReadOnlyCollection<BattleEventRecord>(copy);
        }

        public bool Equals(JudgmentEventBatch other)
        {
            if (ReferenceEquals(other, null)) return false;
            if (!SessionId.Equals(other.SessionId)
                || BattleSeed != other.BattleSeed
                || !JuId.Equals(other.JuId)
                || !Input.Equals(other.Input)
                || !string.Equals(DataVersion, other.DataVersion, StringComparison.Ordinal)
                || RngConsumedStart != other.RngConsumedStart
                || RngConsumedEnd != other.RngConsumedEnd
                || ResultCode != other.ResultCode
                || Events.Count != other.Events.Count)
            {
                return false;
            }
            for (int i = 0; i < Events.Count; i++)
            {
                if (!Events[i].Equals(other.Events[i])) return false;
            }
            return true;
        }

        public override bool Equals(object obj) => Equals(obj as JudgmentEventBatch);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = SessionId.GetHashCode();
                hash = (hash * 397) ^ BattleSeed;
                hash = (hash * 397) ^ JuId.GetHashCode();
                hash = (hash * 397) ^ Input.GetHashCode();
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(DataVersion);
                hash = (hash * 397) ^ RngConsumedStart.GetHashCode();
                hash = (hash * 397) ^ RngConsumedEnd.GetHashCode();
                hash = (hash * 397) ^ (int)ResultCode;
                hash = (hash * 397) ^ Events.Count;
                return hash;
            }
        }
    }

    /// <summary>
    /// 정착된 불변 사건 목록의 읽기 전용 수신부 (`RD-01` §4.1 `RD01-E03`, §4.7 `RD01-E11·E12`).
    /// Core는 판정 중 수신부에서 값을 읽지 않는다.
    /// </summary>
    public interface IBattleEventSink
    {
        void OnJudgmentSettled(JudgmentEventBatch batch);
    }

    /// <summary>사건을 폐기하는 수신부(시뮬레이터 고속 경로 등, `RD-01` `RD01-E12`·`TP-05`).</summary>
    public sealed class NullBattleEventSink : IBattleEventSink
    {
        public static readonly NullBattleEventSink Instance = new NullBattleEventSink();
        private NullBattleEventSink() { }
        public void OnJudgmentSettled(JudgmentEventBatch batch) { }
    }

    /// <summary>닫힌 불변 JU 사건 목록을 보관하고 방어적 읽기 전용 스냅숏으로 조회하는 수신부.</summary>
    public sealed class RecordingBattleEventSink : IBattleEventSink
    {
        private readonly List<JudgmentEventBatch> _batches = new List<JudgmentEventBatch>();

        public int BatchCount => _batches.Count;

        public void OnJudgmentSettled(JudgmentEventBatch batch)
        {
            if (batch != null) _batches.Add(batch);
        }

        public IReadOnlyList<JudgmentEventBatch> SnapshotBatches()
        {
            return new ReadOnlyCollection<JudgmentEventBatch>(_batches.ToArray());
        }

        public IReadOnlyList<BattleEventRecord> SnapshotAllEvents()
        {
            var all = new List<BattleEventRecord>();
            foreach (var b in _batches)
            {
                for (int i = 0; i < b.Events.Count; i++) all.Add(b.Events[i]);
            }
            return new ReadOnlyCollection<BattleEventRecord>(all.ToArray());
        }
    }
}
