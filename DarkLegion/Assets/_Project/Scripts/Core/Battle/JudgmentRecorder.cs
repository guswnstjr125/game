using System;
using System.Collections.Generic;

namespace DarkLegion.Core
{
    /// <summary>
    /// 전투 세션의 JU ID·단조 사건 순번·인과 사슬·RNG 소비 기록을 관리한다 (`RD-01` §4·§7, `RD-02` §8, `RD-03` §4, `T5-47`/`T5-48`/`T6-27`).
    /// Core 판정은 이 기록기에 쓰기만 하며 수신부(<see cref="Sink"/>)의 보관 방식이나 유무에 영향을 받지 않는다.
    /// 조회 메서드는 난수를 소비하지 않는다.
    /// </summary>
    public sealed class JudgmentRecorder
    {
        private readonly BattleRandom _random;
        private readonly HashSet<int> _recordedSequences = new HashSet<int>();
        private readonly Dictionary<int, int> _activeJuEventRoots = new Dictionary<int, int>();
        private readonly List<BattleEventRecord> _activeJuEvents = new List<BattleEventRecord>();
        private readonly Stack<int> _causeStack = new Stack<int>();

        private JudgmentUnitId? _activeJuId;
        private JudgmentInputRecord _activeInput;
        private string _activeDataVersion;
        private long _activeRngStart;
        private IBattleEventSink _sink = NullBattleEventSink.Instance;

        public RunLifetimeId RunId => SessionId.RunId;
        public BattleSessionId SessionId { get; private set; }
        public int NextJuSequence { get; private set; } = 1;
        public int NextEventSequence { get; private set; } = 1;
        public bool HasActiveJu => _activeJuId.HasValue;
        internal JudgmentUnitId? ActiveJuId => _activeJuId;
        internal int? ActiveInputEventSequence => HasActiveJu ? _activeJuEvents[0].Sequence : (int?)null;
        public bool IsDeliveringToSink { get; private set; }
        public int? CurrentCauseSequence => _causeStack.Count > 0 ? (int?)_causeStack.Peek() : null;
        internal bool ContainsEventInActiveJu(int sequence) => HasActiveJu && _activeJuEventRoots.ContainsKey(sequence);

        /// <summary>활성 JU의 사건 조회 (읽기 전용, IMP-088 사망 원인 판정). 없거나 JU 밖이면 null.</summary>
        internal BattleEventRecord FindActiveEvent(int sequence)
        {
            if (!HasActiveJu) return null;
            foreach (var e in _activeJuEvents)
                if (e.Sequence == sequence) return e;
            return null;
        }

        /// <summary>가장 최근 수신부 전달 실패 예외(격리 기록, 무음 은폐 금지).</summary>
        public Exception LastSinkException { get; private set; }

        /// <summary>수신부 전달 중 예외가 발생했을 때 진단용으로 알린다. Core 판정 결과·상태·RNG에는 영향을 주지 않는다.</summary>
        public event Action<JudgmentEventBatch, Exception> SinkDeliveryFailed;

        /// <summary>정착 완료된 불변 사건 목록을 전달받을 수신부. null을 넣으면 <see cref="NullBattleEventSink.Instance"/>로 설정된다.</summary>
        public IBattleEventSink Sink
        {
            get => _sink;
            set => _sink = value ?? NullBattleEventSink.Instance;
        }

        public JudgmentRecorder(BattleSessionId sessionId, BattleRandom random)
        {
            if (!sessionId.IsValid) throw new ArgumentException("invalid battle session id", nameof(sessionId));
            SessionId = sessionId;
            _random = random ?? throw new ArgumentNullException(nameof(random));
        }

        /// <summary>전투 시작 전 세션 ID가 런 레지스트리 세션으로 교체될 때 호출한다. 이미 JU가 시작된 뒤에는 교체를 금지한다.</summary>
        internal void RebindSession(BattleSessionId sessionId)
        {
            if (IsDeliveringToSink) throw new InvalidOperationException("cannot rebind battle session during read-only event sink delivery");
            if (!sessionId.IsValid) throw new ArgumentException("invalid battle session id", nameof(sessionId));
            if (HasActiveJu || NextJuSequence > 1 || NextEventSequence > 1)
            {
                throw new InvalidOperationException("cannot rebind battle session after judgment recording has started");
            }
            SessionId = sessionId;
        }

        /// <summary>유효 검증 통과 직후 JU를 연다 (`RD-01` §4.2). 무효 입력이나 수신부 전달 중 재진입은 거부한다.</summary>
        public JudgmentUnitId BeginJudgment(JudgmentInputRecord input, string dataVersion)
        {
            if (IsDeliveringToSink) throw new InvalidOperationException("cannot start a new judgment unit during read-only event sink delivery");
            if (HasActiveJu) throw new InvalidOperationException($"judgment unit {_activeJuId} is already active");
            if (input == null) throw new ArgumentNullException(nameof(input));
            if (string.IsNullOrWhiteSpace(dataVersion))
            {
                throw new ArgumentException("dataVersion must not be null or whitespace", nameof(dataVersion));
            }
            ValidateOptionalSessionEntity(input.ActorEntityId, nameof(input));
            ValidateOptionalSessionEntity(input.TargetEntityId, nameof(input));

            var juId = new JudgmentUnitId(SessionId, checked(NextJuSequence++));
            _activeJuId = juId;
            _activeInput = input;
            _activeDataVersion = dataVersion;
            _activeRngStart = _random.ConsumedCount;
            _activeJuEvents.Clear();
            _activeJuEventRoots.Clear();
            _causeStack.Clear();

            RecordInternal(
                stage: BattleEventStage.Primary,
                kind: BattleEventKind.JuStarted,
                source: BattleEventSource.System,
                causeSequence: null,
                actorEntityId: input.ActorEntityId,
                targetEntityId: input.TargetEntityId,
                cardInstanceId: input.CardInstanceId,
                deltaValue: null,
                afterValue: null,
                detailCode: input.ActionKind,
                intentId: null,
                resolutionReason: null);

            return juId;
        }

        /// <summary>활성 JU 안에 사건 1건을 기록한다. 잘못된 원인 순번이나 타 세션 개체 참조는 거부한다.</summary>
        /// <summary>기록이 끝난 사건 알림. 측정 관측자가 붙은 전투만 쓴다 (IMP-063 EXEC-03).</summary>
        internal Action<BattleEventRecord> EventRecorded { get; set; }

        public BattleEventRecord RecordEvent(
            BattleEventStage stage,
            BattleEventKind kind,
            BattleEventSource source,
            int? causeSequence = null,
            BattleEntityId? actorEntityId = null,
            BattleEntityId? targetEntityId = null,
            int? cardInstanceId = null,
            int? deltaValue = null,
            int? afterValue = null,
            string detailCode = null,
            string intentId = null,
            string resolutionReason = null,
            int? remainingReserve = null)
        {
            if (IsDeliveringToSink) throw new InvalidOperationException("cannot record events during read-only event sink delivery");
            if (!HasActiveJu) throw new InvalidOperationException("no active judgment unit");
            if (!Enum.IsDefined(typeof(BattleEventStage), stage)) throw new ArgumentOutOfRangeException(nameof(stage));
            if (!Enum.IsDefined(typeof(BattleEventKind), kind)) throw new ArgumentOutOfRangeException(nameof(kind));
            if (!Enum.IsDefined(typeof(BattleEventSource), source)) throw new ArgumentOutOfRangeException(nameof(source));
            if (kind == BattleEventKind.Settled)
            {
                throw new ArgumentException("use SettleJudgment to emit Settled event", nameof(kind));
            }
            if (stage == BattleEventStage.Derived && !causeSequence.HasValue)
            {
                throw new ArgumentException("derived event requires a valid causeSequence (T5-48)", nameof(causeSequence));
            }
            if (cardInstanceId.HasValue && cardInstanceId.Value < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(cardInstanceId), "cardInstanceId must be >= 1");
            }
            ValidateOptionalSessionEntity(actorEntityId, nameof(actorEntityId));
            ValidateOptionalSessionEntity(targetEntityId, nameof(targetEntityId));

            return RecordInternal(
                stage, kind, source, causeSequence, actorEntityId, targetEntityId,
                cardInstanceId, deltaValue, afterValue, detailCode, intentId, resolutionReason, remainingReserve);
        }

        /// <summary>
        /// T6-27 공통 필드 계약(`RD-06` §15): 적 행동 사건을 예고 ID·해결 사유와 함께 기록한다.
        /// 실제 적 AI 예고 생성·행동 규칙 발행은 후속 `IMP-016A/B` 범위다.
        /// </summary>
        public BattleEventRecord RecordEnemyActionEvent(
            BattleEntityId enemyEntityId,
            string intentId,
            BattleEntityId? targetEntityId = null,
            string resolutionReason = null,
            string detailCode = null,
            int? causeSequence = null)
        {
            if (!enemyEntityId.IsValid) throw new ArgumentException("invalid enemy entity id", nameof(enemyEntityId));
            if (string.IsNullOrWhiteSpace(intentId)) throw new ArgumentException("intentId must not be null or whitespace", nameof(intentId));

            var stage = causeSequence.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary;
            return RecordEvent(
                stage: stage,
                kind: BattleEventKind.EnemyActionResolved,
                source: BattleEventSource.EnemyAction,
                causeSequence: causeSequence,
                actorEntityId: enemyEntityId,
                targetEntityId: targetEntityId,
                detailCode: detailCode ?? "EnemyAction",
                intentId: intentId,
                resolutionReason: resolutionReason);
        }

        /// <summary>정착 사건을 기록하고 JU를 닫아 불변 <see cref="JudgmentEventBatch"/>를 반환·전달한다 (`RD-01` §4.2).</summary>
        public JudgmentEventBatch SettleJudgment(JudgmentResultCode resultCode, string detailCode = null)
        {
            if (IsDeliveringToSink) throw new InvalidOperationException("cannot settle a judgment unit during read-only event sink delivery");
            if (!HasActiveJu) throw new InvalidOperationException("no active judgment unit to settle");
            if (!Enum.IsDefined(typeof(JudgmentResultCode), resultCode))
            {
                throw new ArgumentOutOfRangeException(nameof(resultCode), resultCode, "unknown judgment result code");
            }

            RecordInternal(
                stage: BattleEventStage.Settled,
                kind: BattleEventKind.Settled,
                source: BattleEventSource.System,
                causeSequence: null,
                actorEntityId: null,
                targetEntityId: null,
                cardInstanceId: null,
                deltaValue: null,
                afterValue: null,
                detailCode: detailCode ?? resultCode.ToString(),
                intentId: null,
                resolutionReason: null);

            long rngEnd = _random.ConsumedCount;
            var batch = new JudgmentEventBatch(
                sessionId: SessionId,
                battleSeed: _random.Seed,
                juId: _activeJuId.Value,
                input: _activeInput,
                dataVersion: _activeDataVersion,
                rngConsumedStart: _activeRngStart,
                rngConsumedEnd: rngEnd,
                resultCode: resultCode,
                closedEvents: _activeJuEvents.ToArray());

            _activeJuId = null;
            _activeInput = null;
            _activeDataVersion = null;
            _activeJuEvents.Clear();
            _activeJuEventRoots.Clear();
            _causeStack.Clear();

            // 수신부 전달은 JU가 완전히 닫힌 뒤 1회만 수행한다 (`RD01-E03`, `RD01-E11`).
            // 수신부 예외와 재진입 시도는 격리하되 LastSinkException·SinkDeliveryFailed로 명시적으로 관측 가능하게 남긴다.
            LastSinkException = null;
            IsDeliveringToSink = true;
            try
            {
                _sink.OnJudgmentSettled(batch);
            }
            catch (Exception ex)
            {
                LastSinkException = ex;
                var handler = SinkDeliveryFailed;
                if (handler != null)
                {
                    try { handler(batch, ex); } catch { /* 진단 콜백 예외로 이미 정착된 Core 배치를 손실시키지 않는다 */ }
                }
            }
            finally
            {
                IsDeliveringToSink = false;
            }
            return batch;
        }

        /// <summary>Core 판정 실행 자체에서 예외가 발생했을 때 반열린 JU 상태를 정리한다(Core 예외 자체는 호출자에게 그대로 전파).</summary>
        internal void AbortActiveJudgmentOnCoreError()
        {
            _activeJuId = null;
            _activeInput = null;
            _activeDataVersion = null;
            _activeJuEvents.Clear();
            _activeJuEventRoots.Clear();
            _causeStack.Clear();
        }

        /// <summary>사건 참조가 현재 전투 세션에 실제로 기록된 사건인지 난수 소비 없이 검증한다.</summary>
        public IdValidationResult ValidateEventRef(BattleEventRef eventRef)
        {
            if (!eventRef.IsValid)
            {
                return IdValidationResult.Fail(IdValidationError.EmptyOrInvalidFormat, "invalid battle event ref");
            }
            if (!eventRef.SessionId.RunId.Equals(SessionId.RunId))
            {
                return IdValidationResult.Fail(IdValidationError.RunLifetimeMismatch, $"event belongs to run {eventRef.SessionId.RunId}, not {SessionId.RunId}");
            }
            if (!eventRef.SessionId.Equals(SessionId))
            {
                return IdValidationResult.Fail(IdValidationError.BattleSessionMismatch, $"event belongs to session {eventRef.SessionId}, not {SessionId}");
            }
            if (!_recordedSequences.Contains(eventRef.Sequence))
            {
                return IdValidationResult.Fail(IdValidationError.NotRegistered, $"event {eventRef} is not recorded in this session");
            }
            return IdValidationResult.Ok();
        }

        /// <summary>
        /// 닫힌 사건 목록의 순번 단조성 및 원인·근원 사슬 무결성을 검증한다 (`RD-01` §4.4, `T5-48`).
        /// </summary>
        public static IdValidationResult VerifyBatchIntegrity(JudgmentEventBatch batch)
        {
            if (batch == null)
            {
                return IdValidationResult.Fail(IdValidationError.EmptyOrInvalidFormat, "batch is null");
            }
            if (batch.Events.Count == 0 || batch.Events[batch.Events.Count - 1].Kind != BattleEventKind.Settled)
            {
                return IdValidationResult.Fail(IdValidationError.EmptyOrInvalidFormat, "batch must end with a Settled event");
            }

            var bySeq = new Dictionary<int, BattleEventRecord>(batch.Events.Count);
            int prevSeq = 0;
            for (int i = 0; i < batch.Events.Count; i++)
            {
                var ev = batch.Events[i];
                if (!ev.SessionId.Equals(batch.SessionId) || !ev.JuId.Equals(batch.JuId))
                {
                    return IdValidationResult.Fail(IdValidationError.BattleSessionMismatch, $"event seq {ev.Sequence} session/JU mismatch");
                }
                if (ev.Sequence <= prevSeq)
                {
                    return IdValidationResult.Fail(IdValidationError.DuplicateId, $"non-monotonic event sequence {ev.Sequence} after {prevSeq}");
                }
                prevSeq = ev.Sequence;
                bySeq[ev.Sequence] = ev;

                if (ev.CauseSequence.HasValue)
                {
                    if (!bySeq.TryGetValue(ev.CauseSequence.Value, out var cause) || ev.CauseSequence.Value >= ev.Sequence)
                    {
                        return IdValidationResult.Fail(IdValidationError.NotRegistered, $"event {ev.Sequence} references invalid cause {ev.CauseSequence.Value}");
                    }
                    if (ev.RootSequence != cause.RootSequence)
                    {
                        return IdValidationResult.Fail(IdValidationError.KindMismatch, $"event {ev.Sequence} root {ev.RootSequence} does not match cause root {cause.RootSequence}");
                    }
                }
                else
                {
                    if (ev.Stage == BattleEventStage.Derived)
                    {
                        return IdValidationResult.Fail(IdValidationError.NotRegistered, $"derived event {ev.Sequence} has no causeSequence");
                    }
                    if (ev.RootSequence != ev.Sequence)
                    {
                        return IdValidationResult.Fail(IdValidationError.KindMismatch, $"root event {ev.Sequence} must have RootSequence == Sequence");
                    }
                }
            }
            return IdValidationResult.Ok();
        }

        internal void PushCause(int sequence)
        {
            if (HasActiveJu && _activeJuEventRoots.ContainsKey(sequence))
            {
                _causeStack.Push(sequence);
            }
        }

        internal void PopCause(int sequence)
        {
            if (_causeStack.Count > 0 && _causeStack.Peek() == sequence)
            {
                _causeStack.Pop();
            }
        }

        private BattleEventRecord RecordInternal(
            BattleEventStage stage,
            BattleEventKind kind,
            BattleEventSource source,
            int? causeSequence,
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
            int seq = checked(NextEventSequence++);
            int rootSeq;
            if (causeSequence.HasValue)
            {
                if (!_activeJuEventRoots.TryGetValue(causeSequence.Value, out int inheritedRoot))
                {
                    NextEventSequence--; // 무효 원인 순번은 사건 순번을 전진시키지 않는다
                    throw new ArgumentException(
                        $"causeSequence {causeSequence.Value} does not exist in active JU {_activeJuId}",
                        nameof(causeSequence));
                }
                rootSeq = inheritedRoot;
            }
            else
            {
                rootSeq = seq;
            }

            var record = new BattleEventRecord(
                sessionId: SessionId,
                juId: _activeJuId.Value,
                sequence: seq,
                causeSequence: causeSequence,
                rootSequence: rootSeq,
                stage: stage,
                kind: kind,
                source: source,
                actorEntityId: actorEntityId,
                targetEntityId: targetEntityId,
                cardInstanceId: cardInstanceId,
                deltaValue: deltaValue,
                afterValue: afterValue,
                detailCode: detailCode,
                intentId: intentId,
                resolutionReason: resolutionReason,
                remainingReserve: remainingReserve);

            _recordedSequences.Add(seq);
            _activeJuEventRoots[seq] = rootSeq;
            _activeJuEvents.Add(record);
            EventRecorded?.Invoke(record);
            return record;
        }

        private void ValidateOptionalSessionEntity(BattleEntityId? entityId, string paramName)
        {
            if (!entityId.HasValue) return;
            if (!entityId.Value.IsValid)
            {
                throw new ArgumentException("invalid battle entity id", paramName);
            }
            if (!entityId.Value.SessionId.RunId.Equals(SessionId.RunId))
            {
                throw new ArgumentException(
                    $"entity {entityId.Value} belongs to run {entityId.Value.SessionId.RunId}, not {SessionId.RunId}",
                    paramName);
            }
            if (!entityId.Value.SessionId.Equals(SessionId))
            {
                throw new ArgumentException(
                    $"entity {entityId.Value} belongs to battle session {entityId.Value.SessionId}, not {SessionId}",
                    paramName);
            }
        }
    }
}
