using System;
using System.Collections.Generic;

namespace DarkLegion.Core
{
    /// <summary>런 범위 인스턴스 ID 등록 기록 (`RD-03` §4, `RD-18` §10, `RD-19` §5).</summary>
    public sealed class RunInstanceRecord
    {
        public RunInstanceId Id { get; }
        public StaticContentId DefinitionId { get; }
        public bool Retired { get; internal set; }

        public RunInstanceRecord(RunInstanceId id, StaticContentId definitionId, bool retired = false)
        {
            if (!id.IsValid) throw new ArgumentException("invalid run instance id", nameof(id));
            if (!definitionId.IsValid) throw new ArgumentException("invalid static content id", nameof(definitionId));
            if (ExpectedStaticKind(id.Kind) != definitionId.Kind)
            {
                throw new ArgumentException(
                    $"static kind mismatch for {id.Kind}: expected {ExpectedStaticKind(id.Kind)}, got {definitionId.Kind}",
                    nameof(definitionId));
            }
            Id = id;
            DefinitionId = definitionId;
            Retired = retired;
        }

        internal static StaticContentKind ExpectedStaticKind(RunInstanceKind kind)
        {
            switch (kind)
            {
                case RunInstanceKind.Card: return StaticContentKind.Card;
                case RunInstanceKind.Relic: return StaticContentKind.Relic;
                case RunInstanceKind.NodeBuff: return StaticContentKind.NodeBuff;
                case RunInstanceKind.MapNode: return StaticContentKind.MapSlotTemplate;
                default: throw new ArgumentOutOfRangeException(nameof(kind), kind, "unknown run instance kind");
            }
        }
    }

    /// <summary>
    /// 런 범위 ID 발급·수명·복원 검증기 (`RD-03` §4·§10, `RD-18` §9~11, `RD-19` §5·§9).
    /// 발급은 단조 증가·결정적이며 폐기된 ID를 재할당하지 않는다.
    /// </summary>
    public sealed class RunIdRegistry
    {
        private readonly Dictionary<RunInstanceId, RunInstanceRecord> _records = new Dictionary<RunInstanceId, RunInstanceRecord>();
        private readonly List<RunInstanceId> _order = new List<RunInstanceId>();

        public RunLifetimeId RunId { get; }
        public int NextCardSequence { get; private set; } = 1;
        public int NextRelicSequence { get; private set; } = 1;
        public int NextNodeBuffSequence { get; private set; } = 1;
        public int NextMapNodeSequence { get; private set; } = 1;
        public int NextBattleSessionSequence { get; private set; } = 1;

        public RunIdRegistry(RunLifetimeId runId)
        {
            if (!runId.IsValid) throw new ArgumentException("invalid run lifetime id", nameof(runId));
            RunId = runId;
        }

        public RunInstanceId IssueCard(StaticContentId cardDefinition) => Issue(RunInstanceKind.Card, cardDefinition);
        public RunInstanceId IssueRelic(StaticContentId relicDefinition) => Issue(RunInstanceKind.Relic, relicDefinition);
        public RunInstanceId IssueNodeBuff(StaticContentId nodeBuffDefinition) => Issue(RunInstanceKind.NodeBuff, nodeBuffDefinition);
        public RunInstanceId IssueMapNode(StaticContentId mapSlotTemplate) => Issue(RunInstanceKind.MapNode, mapSlotTemplate);

        /// <summary>런 범위 인스턴스 ID를 결정적으로 발급한다. 정의 종류가 맞지 않으면 거부한다.</summary>
        public RunInstanceId Issue(RunInstanceKind kind, StaticContentId definitionId)
        {
            if (!Enum.IsDefined(typeof(RunInstanceKind), kind))
            {
                throw new ArgumentOutOfRangeException(nameof(kind), kind, "unknown run instance kind");
            }
            if (!definitionId.IsValid)
            {
                throw new ArgumentException("static definition id is invalid", nameof(definitionId));
            }
            var expected = RunInstanceRecord.ExpectedStaticKind(kind);
            if (definitionId.Kind != expected)
            {
                throw new ArgumentException(
                    $"cannot issue {kind} with static kind {definitionId.Kind} (expected {expected})",
                    nameof(definitionId));
            }

            int seq = ConsumeNextSequence(kind);
            var id = new RunInstanceId(RunId, kind, seq);
            if (_records.ContainsKey(id))
            {
                throw new InvalidOperationException($"run instance id collision: {id}");
            }
            _records[id] = new RunInstanceRecord(id, definitionId, retired: false);
            _order.Add(id);
            return id;
        }

        /// <summary>
        /// 기존 `RunState.AddCard` 등 레거시 호출부와 동기화하기 위해 지정된 카드 시퀀스를 등록한다.
        /// 중복 시퀀스나 잘못된 정의는 거부하며 다음 발급 카운터를 충돌 없이 유지한다.
        /// </summary>
        internal RunInstanceId RegisterCardSequence(int sequence, StaticContentId cardDefinition)
        {
            if (!cardDefinition.IsValid || cardDefinition.Kind != StaticContentKind.Card)
            {
                throw new ArgumentException("card definition must be a valid StaticContentKind.Card", nameof(cardDefinition));
            }
            var id = new RunInstanceId(RunId, RunInstanceKind.Card, sequence);
            if (_records.ContainsKey(id))
            {
                throw new InvalidOperationException($"duplicate run card instance id: {id}");
            }
            _records[id] = new RunInstanceRecord(id, cardDefinition, retired: false);
            _order.Add(id);
            if (sequence >= NextCardSequence)
            {
                NextCardSequence = checked(sequence + 1);
            }
            return id;
        }

        internal void EnsureNextCardSequenceAtLeast(int minNextSequence)
        {
            if (minNextSequence > NextCardSequence)
            {
                NextCardSequence = minNextSequence;
            }
        }

        internal RunInstanceId RegisterInstanceSequence(RunInstanceKind kind, int sequence, StaticContentId definitionId)
        {
            if (!Enum.IsDefined(typeof(RunInstanceKind), kind))
                throw new ArgumentOutOfRangeException(nameof(kind));
            if (sequence < 1)
                throw new ArgumentOutOfRangeException(nameof(sequence));
            var expected = RunInstanceRecord.ExpectedStaticKind(kind);
            if (!definitionId.IsValid || definitionId.Kind != expected)
                throw new ArgumentException($"definition kind mismatch for {kind}", nameof(definitionId));
            var id = new RunInstanceId(RunId, kind, sequence);
            if (_records.ContainsKey(id))
                throw new InvalidOperationException($"duplicate run instance id: {id}");
            _records[id] = new RunInstanceRecord(id, definitionId, retired: false);
            _order.Add(id);
            switch (kind)
            {
                case RunInstanceKind.Card:
                    if (sequence >= NextCardSequence) NextCardSequence = checked(sequence + 1);
                    break;
                case RunInstanceKind.Relic:
                    if (sequence >= NextRelicSequence) NextRelicSequence = checked(sequence + 1);
                    break;
                case RunInstanceKind.NodeBuff:
                    if (sequence >= NextNodeBuffSequence) NextNodeBuffSequence = checked(sequence + 1);
                    break;
                case RunInstanceKind.MapNode:
                    if (sequence >= NextMapNodeSequence) NextMapNodeSequence = checked(sequence + 1);
                    break;
            }
            return id;
        }

        internal void EnsureNextBattleSessionSequenceAtLeast(int minNextSequence)
        {
            if (minNextSequence > NextBattleSessionSequence)
            {
                NextBattleSessionSequence = minNextSequence;
            }
        }

        /// <summary>전투 생성 카드의 번호만 소비한다. 런 덱에는 등록하지 않는다 (RD07-Z06).</summary>
        internal int ReserveCardSequence(int minSequence)
        {
            EnsureNextCardSequenceAtLeast(minSequence);
            return ConsumeNextSequence(RunInstanceKind.Card);
        }

        /// <summary>새 전투 세션을 시작하고 새 <see cref="BattleSessionId"/> 수명을 발급한다 (`RD-02` §8, `RD-03` §4, `RD-19` §5).</summary>
        public BattleIdRegistry BeginBattleSession()
        {
            var sessionId = new BattleSessionId(RunId, checked(NextBattleSessionSequence++));
            return new BattleIdRegistry(sessionId);
        }

        /// <summary>런 인스턴스를 폐기(제거/만료)한다. 폐기된 ID는 재할당하지 않는다.</summary>
        public IdValidationResult Retire(RunInstanceId id)
        {
            var check = Validate(id);
            if (!check.IsValid) return check;
            _records[id].Retired = true;
            return IdValidationResult.Ok();
        }

        /// <summary>런 인스턴스 참조를 검증한다 (빈/형식 오류, 타 런 수명, 종류 불일치, 미등록, 폐기).</summary>
        public IdValidationResult Validate(RunInstanceId id, RunInstanceKind? expectedKind = null)
        {
            if (!id.IsValid) return IdValidationResult.Fail(IdValidationError.EmptyOrInvalidFormat, "invalid run instance id");
            if (!id.RunId.Equals(RunId))
            {
                return IdValidationResult.Fail(IdValidationError.RunLifetimeMismatch, $"expected run {RunId}, got {id.RunId}");
            }
            if (expectedKind.HasValue && id.Kind != expectedKind.Value)
            {
                return IdValidationResult.Fail(IdValidationError.KindMismatch, $"expected {expectedKind.Value}, got {id.Kind}");
            }
            if (!_records.TryGetValue(id, out var record))
            {
                return IdValidationResult.Fail(IdValidationError.NotRegistered, $"run instance {id} is not registered");
            }
            if (record.Retired)
            {
                return IdValidationResult.Fail(IdValidationError.RetiredOrRemoved, $"run instance {id} is retired");
            }
            return IdValidationResult.Ok();
        }

        public bool TryGetRecord(RunInstanceId id, out RunInstanceRecord record) => _records.TryGetValue(id, out record);

        /// <summary>등록 순서(획득 순서)대로 현재 기록 스냅숏을 반환한다 (`RD-19` §5).</summary>
        public IReadOnlyList<RunInstanceRecord> SnapshotRecords()
        {
            var list = new List<RunInstanceRecord>(_order.Count);
            foreach (var id in _order)
            {
                list.Add(_records[id]);
            }
            return list;
        }

        /// <summary>
        /// 복원 계약(`RD-19` §5·§9) 호환성 검증 및 복원.
        /// 기존 런 인스턴스 ID를 재발급 없이 보존하고, 중복 ID·수명/종류 불일치·카운터 충돌을 거부한다.
        /// </summary>
        public static IdValidationResult TryRestore(
            RunLifetimeId runId,
            IEnumerable<RunInstanceRecord> records,
            int nextCardSequence,
            int nextRelicSequence,
            int nextNodeBuffSequence,
            int nextMapNodeSequence,
            int nextBattleSessionSequence,
            out RunIdRegistry registry)
        {
            registry = null;
            if (!runId.IsValid)
            {
                return IdValidationResult.Fail(IdValidationError.EmptyOrInvalidFormat, "invalid run lifetime id");
            }
            if (nextCardSequence < 1 || nextRelicSequence < 1 || nextNodeBuffSequence < 1
                || nextMapNodeSequence < 1 || nextBattleSessionSequence < 1)
            {
                return IdValidationResult.Fail(IdValidationError.CounterCollision, "next sequence counters must be >= 1");
            }

            var candidate = new RunIdRegistry(runId)
            {
                NextCardSequence = nextCardSequence,
                NextRelicSequence = nextRelicSequence,
                NextNodeBuffSequence = nextNodeBuffSequence,
                NextMapNodeSequence = nextMapNodeSequence,
                NextBattleSessionSequence = nextBattleSessionSequence
            };

            if (records != null)
            {
                foreach (var rec in records)
                {
                    if (rec == null || !rec.Id.IsValid || !rec.DefinitionId.IsValid)
                    {
                        return IdValidationResult.Fail(IdValidationError.EmptyOrInvalidFormat, "null or invalid run instance record");
                    }
                    if (!rec.Id.RunId.Equals(runId))
                    {
                        return IdValidationResult.Fail(IdValidationError.RunLifetimeMismatch, $"record {rec.Id} does not belong to run {runId}");
                    }
                    if (RunInstanceRecord.ExpectedStaticKind(rec.Id.Kind) != rec.DefinitionId.Kind)
                    {
                        return IdValidationResult.Fail(IdValidationError.KindMismatch, $"record {rec.Id} has incompatible static kind {rec.DefinitionId.Kind}");
                    }
                    if (candidate._records.ContainsKey(rec.Id))
                    {
                        return IdValidationResult.Fail(IdValidationError.DuplicateId, $"duplicate run instance id on restore: {rec.Id}");
                    }
                    if (rec.Id.Sequence >= candidate.NextSequenceFor(rec.Id.Kind))
                    {
                        return IdValidationResult.Fail(
                            IdValidationError.CounterCollision,
                            $"next counter for {rec.Id.Kind} ({candidate.NextSequenceFor(rec.Id.Kind)}) collides with restored id {rec.Id}");
                    }
                    candidate._records[rec.Id] = new RunInstanceRecord(rec.Id, rec.DefinitionId, rec.Retired);
                    candidate._order.Add(rec.Id);
                }
            }

            registry = candidate;
            return IdValidationResult.Ok();
        }

        private int NextSequenceFor(RunInstanceKind kind)
        {
            switch (kind)
            {
                case RunInstanceKind.Card: return NextCardSequence;
                case RunInstanceKind.Relic: return NextRelicSequence;
                case RunInstanceKind.NodeBuff: return NextNodeBuffSequence;
                case RunInstanceKind.MapNode: return NextMapNodeSequence;
                default: throw new ArgumentOutOfRangeException(nameof(kind), kind, "unknown run instance kind");
            }
        }

        private int ConsumeNextSequence(RunInstanceKind kind)
        {
            switch (kind)
            {
                case RunInstanceKind.Card: return checked(NextCardSequence++);
                case RunInstanceKind.Relic: return checked(NextRelicSequence++);
                case RunInstanceKind.NodeBuff: return checked(NextNodeBuffSequence++);
                case RunInstanceKind.MapNode: return checked(NextMapNodeSequence++);
                default: throw new ArgumentOutOfRangeException(nameof(kind), kind, "unknown run instance kind");
            }
        }
    }

    /// <summary>전투 세션 안의 전장 개체 기록 (`RD-04` §4.3, `RD-18` §10).</summary>
    public sealed class BattleEntityRecord
    {
        public BattleEntityId Id { get; }
        public StaticContentId DefinitionId { get; internal set; }
        public BattleEntityOrigin Origin { get; }
        public int? SourceCardInstanceId { get; }
        public SlotPosition? Slot { get; internal set; }
        public bool Retired { get; internal set; }
        public RuntimeUnit Unit { get; }

        internal BattleEntityRecord(
            BattleEntityId id,
            StaticContentId definitionId,
            BattleEntityOrigin origin,
            int? sourceCardInstanceId,
            SlotPosition? slot,
            RuntimeUnit unit)
        {
            Id = id;
            DefinitionId = definitionId;
            Origin = origin;
            SourceCardInstanceId = sourceCardInstanceId;
            Slot = slot;
            Unit = unit;
        }
    }

    /// <summary>
    /// 전투 세션 범위의 개체·전투 생성 카드 ID 발급·수명·참조 검증기 (`RD-02` §8, `RD-03` §4, `RD-04` `RD04-S03~S06`, `RD-18` §10).
    /// </summary>
    public sealed class BattleIdRegistry
    {
        private readonly Dictionary<BattleEntityId, BattleEntityRecord> _entities = new Dictionary<BattleEntityId, BattleEntityRecord>();
        private readonly Dictionary<BattleCardInstanceId, StaticContentId> _battleCards = new Dictionary<BattleCardInstanceId, StaticContentId>();

        public BattleSessionId SessionId { get; }
        public bool IsActive { get; private set; } = true;
        public int NextEntitySequence { get; private set; } = 1;
        public int NextBattleCardSequence { get; private set; } = 1;

        public BattleIdRegistry(BattleSessionId sessionId)
        {
            if (!sessionId.IsValid) throw new ArgumentException("invalid battle session id", nameof(sessionId));
            SessionId = sessionId;
        }

        /// <summary>런 객체 없이 단독 전투 테스트 등을 구성할 때 쓰는 독립 세션 레지스트리.</summary>
        public static BattleIdRegistry CreateStandalone(string runId = "STANDALONE", int sessionSequence = 1)
        {
            return new BattleIdRegistry(new BattleSessionId(new RunLifetimeId(runId), sessionSequence));
        }

        /// <summary>
        /// 새 전장 개체 ID를 발급한다.
        /// 일반 소환·재소환·부활·융합 결과·토큰·적/보스 배치·슬롯 재사용은 모두 새 <see cref="BattleEntityId"/>를 받는다.
        /// </summary>
        public BattleEntityId IssueEntity(
            StaticContentId definitionId,
            BattleEntityOrigin origin,
            int? sourceCardInstanceId = null,
            SlotPosition? slot = null,
            RuntimeUnit unit = null)
        {
            if (!IsActive)
            {
                throw new InvalidOperationException($"battle session {SessionId} is no longer active");
            }
            if (!Enum.IsDefined(typeof(BattleEntityOrigin), origin))
            {
                throw new ArgumentOutOfRangeException(nameof(origin), origin, "unknown battle entity origin");
            }
            if (!definitionId.IsValid)
            {
                throw new ArgumentException("invalid static definition id", nameof(definitionId));
            }
            ValidateOriginStaticKind(origin, definitionId.Kind);
            if (origin == BattleEntityOrigin.Token && sourceCardInstanceId.HasValue)
            {
                throw new ArgumentException("token entity must not reference a run source card", nameof(sourceCardInstanceId));
            }
            if (sourceCardInstanceId.HasValue && sourceCardInstanceId.Value < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(sourceCardInstanceId), "sourceCardInstanceId must be >= 1");
            }

            if (unit != null && unit.EntityId.HasValue)
            {
                var existing = unit.EntityId.Value;
                if (!existing.SessionId.Equals(SessionId))
                {
                    throw new InvalidOperationException(
                        $"unit {unit.UnitId} belongs to battle session {existing.SessionId}, not {SessionId}");
                }
                if (_entities.TryGetValue(existing, out var existingRec) && !existingRec.Retired)
                {
                    throw new InvalidOperationException($"unit {unit.UnitId} already has active entity id {existing}");
                }
            }

            var id = new BattleEntityId(SessionId, checked(NextEntitySequence++));
            var record = new BattleEntityRecord(id, definitionId, origin, sourceCardInstanceId, slot, unit);
            _entities[id] = record;
            if (unit != null)
            {
                unit.EntityId = id;
            }
            return id;
        }

        /// <summary>
        /// 실제 <see cref="RuntimeUnit"/>을 현재 전투 세션에 등록·바인딩한다.
        /// 같은 세션에 이미 활성 등록된 유닛이면 기존 ID를 유지하고 슬롯만 갱신하며,
        /// 사망·제거된 유닛의 부활/재배치이면 기존 ID는 폐기 상태로 두고 새 <see cref="BattleEntityId"/>를 발급한다.
        /// 다른 전투 세션에 묶인 유닛은 거부한다.
        /// </summary>
        public BattleEntityId RegisterUnit(RuntimeUnit unit, BattleEntityOrigin origin, SlotPosition? slot = null)
        {
            if (unit == null) throw new ArgumentNullException(nameof(unit));
            if (!IsActive) throw new InvalidOperationException($"battle session {SessionId} is no longer active");

            if (unit.EntityId.HasValue)
            {
                var existing = unit.EntityId.Value;
                if (!existing.SessionId.Equals(SessionId))
                {
                    throw new InvalidOperationException(
                        $"cannot register unit {unit.UnitId} from session {existing.SessionId} into session {SessionId}");
                }
                if (_entities.TryGetValue(existing, out var existingRecord) && !existingRecord.Retired)
                {
                    if (origin == BattleEntityOrigin.Revive || origin == BattleEntityOrigin.Resummon)
                    {
                        existingRecord.Retired = true;
                    }
                    else
                    {
                        existingRecord.Slot = slot ?? existingRecord.Slot;
                        return existing;
                    }
                }
            }

            int? sourceCardId = null;
            if (unit is RuntimeMonster monster && !monster.IsToken && monster.SourceCard != null)
            {
                sourceCardId = monster.SourceCard.InstanceId;
            }
            var staticId = StaticIdForUnit(unit, origin);
            return IssueEntity(staticId, origin, sourceCardId, slot, unit);
        }

        /// <summary>진화 계약 (`RD-18` §10·§12): 기존 <see cref="BattleEntityId"/>를 유지한 채 정의 ID만 갱신한다.</summary>
        public IdValidationResult EvolveEntity(BattleEntityId entityId, StaticContentId evolvedDefinitionId)
        {
            var check = ValidateEntityReference(entityId);
            if (!check.IsValid) return check;
            if (!evolvedDefinitionId.IsValid)
            {
                return IdValidationResult.Fail(IdValidationError.EmptyOrInvalidFormat, "invalid evolved static id");
            }
            if (evolvedDefinitionId.Kind != StaticContentKind.AllyMonster)
            {
                return IdValidationResult.Fail(IdValidationError.KindMismatch, $"evolution requires AllyMonster, got {evolvedDefinitionId.Kind}");
            }
            _entities[entityId].DefinitionId = evolvedDefinitionId;
            return IdValidationResult.Ok();
        }

        /// <summary>자리 이동 계약 (`RD-04` `RD04-S05`): 기존 <see cref="BattleEntityId"/>를 유지한 채 슬롯만 갱신한다.</summary>
        public IdValidationResult RecordMove(BattleEntityId entityId, SlotPosition newSlot)
        {
            var check = ValidateEntityReference(entityId);
            if (!check.IsValid) return check;
            _entities[entityId].Slot = newSlot;
            return IdValidationResult.Ok();
        }

        /// <summary>사망·희생·융합 재료 제거·토큰 제거 시 개체 ID를 폐기한다. 폐기 ID는 재할당하지 않는다 (`RD04-S03`).</summary>
        public IdValidationResult RetireEntity(BattleEntityId entityId)
        {
            if (!entityId.IsValid)
            {
                return IdValidationResult.Fail(IdValidationError.EmptyOrInvalidFormat, "invalid battle entity id");
            }
            if (!entityId.SessionId.RunId.Equals(SessionId.RunId))
            {
                return IdValidationResult.Fail(IdValidationError.RunLifetimeMismatch, $"entity belongs to run {entityId.SessionId.RunId}, not {SessionId.RunId}");
            }
            if (!entityId.SessionId.Equals(SessionId))
            {
                return IdValidationResult.Fail(IdValidationError.BattleSessionMismatch, $"entity belongs to session {entityId.SessionId}, not {SessionId}");
            }
            if (!IsActive)
            {
                return IdValidationResult.Fail(IdValidationError.RetiredOrRemoved, $"battle session {SessionId} has ended");
            }
            if (!_entities.TryGetValue(entityId, out var rec))
            {
                return IdValidationResult.Fail(IdValidationError.NotRegistered, $"entity {entityId} is not registered");
            }
            if (rec.Retired)
            {
                return IdValidationResult.Fail(IdValidationError.RetiredOrRemoved, $"entity {entityId} is already retired");
            }
            rec.Retired = true;
            rec.Slot = null;
            return IdValidationResult.Ok();
        }

        public IdValidationResult RetireUnit(RuntimeUnit unit)
        {
            if (unit == null || !unit.EntityId.HasValue)
            {
                return IdValidationResult.Fail(IdValidationError.NotRegistered, "unit has no registered entity id");
            }
            return RetireEntity(unit.EntityId.Value);
        }

        /// <summary>전투 생성 임시 카드·저주(`CUR_001`)에 전투 범위 고유 카드 ID를 발급한다 (`RD-18` §10).</summary>
        public BattleCardInstanceId IssueBattleCard(StaticContentId cardDefinition, int minSequence = 1)
        {
            if (!IsActive) throw new InvalidOperationException($"battle session {SessionId} is no longer active");
            if (!cardDefinition.IsValid || cardDefinition.Kind != StaticContentKind.Card)
            {
                throw new ArgumentException("battle card requires valid StaticContentKind.Card", nameof(cardDefinition));
            }
            if (minSequence < 1) throw new ArgumentOutOfRangeException(nameof(minSequence), "minSequence must be >= 1");

            int seq = Math.Max(NextBattleCardSequence, minSequence);
            NextBattleCardSequence = checked(seq + 1);
            var id = new BattleCardInstanceId(SessionId, seq);
            _battleCards[id] = cardDefinition;
            return id;
        }

        /// <summary>전투 세션을 종료한다. 이후 이 세션의 개체·카드 참조는 모두 거부된다 (`RD-02` §8).</summary>
        public void EndSession()
        {
            IsActive = false;
        }

        /// <summary>전장 개체 ID 참조를 검증한다 (`RD-02` §8, `RD-04` `RD04-S06`).</summary>
        public IdValidationResult ValidateEntityReference(BattleEntityId entityId, bool requireTargetable = false)
        {
            if (!entityId.IsValid)
            {
                return IdValidationResult.Fail(IdValidationError.EmptyOrInvalidFormat, "invalid battle entity id");
            }
            if (!entityId.SessionId.RunId.Equals(SessionId.RunId))
            {
                return IdValidationResult.Fail(IdValidationError.RunLifetimeMismatch, $"entity belongs to run {entityId.SessionId.RunId}, not {SessionId.RunId}");
            }
            if (!entityId.SessionId.Equals(SessionId))
            {
                return IdValidationResult.Fail(IdValidationError.BattleSessionMismatch, $"entity belongs to session {entityId.SessionId}, not {SessionId}");
            }
            if (!IsActive)
            {
                return IdValidationResult.Fail(IdValidationError.RetiredOrRemoved, $"battle session {SessionId} has ended");
            }
            if (!_entities.TryGetValue(entityId, out var record))
            {
                return IdValidationResult.Fail(IdValidationError.NotRegistered, $"entity {entityId} is not registered");
            }
            if (record.Retired)
            {
                return IdValidationResult.Fail(IdValidationError.RetiredOrRemoved, $"entity {entityId} has been retired");
            }
            if (record.Unit != null)
            {
                if (record.Unit.IsDead || (requireTargetable && !record.Unit.IsTargetable))
                {
                    return IdValidationResult.Fail(IdValidationError.TargetNotAliveOrUntargetable, $"entity {entityId} is dead or untargetable");
                }
            }
            return IdValidationResult.Ok();
        }

        /// <summary>실제 <see cref="RuntimeUnit"/> 참조가 현재 활성 전투 세션의 유효한 개체인지 검증한다.</summary>
        public IdValidationResult ValidateUnitReference(RuntimeUnit unit, bool requireTargetable = false)
        {
            if (unit == null)
            {
                return IdValidationResult.Fail(IdValidationError.EmptyOrInvalidFormat, "unit is null");
            }
            if (!unit.EntityId.HasValue)
            {
                return IdValidationResult.Fail(IdValidationError.NotRegistered, $"unit {unit.UnitId} is not bound to a battle entity id");
            }
            var check = ValidateEntityReference(unit.EntityId.Value, requireTargetable);
            if (!check.IsValid) return check;
            if (_entities[unit.EntityId.Value].Unit != null && !ReferenceEquals(_entities[unit.EntityId.Value].Unit, unit))
            {
                return IdValidationResult.Fail(IdValidationError.DuplicateId, $"entity id {unit.EntityId.Value} is bound to a different unit instance");
            }
            return IdValidationResult.Ok();
        }

        internal void RetireBattleCard(BattleCardInstanceId cardId) => _battleCards.Remove(cardId);

        /// <summary>전투 생성 카드 ID가 현재 활성 세션에 속하는지 검증한다.</summary>
        public IdValidationResult ValidateBattleCardReference(BattleCardInstanceId cardId)
        {
            if (!cardId.IsValid)
            {
                return IdValidationResult.Fail(IdValidationError.EmptyOrInvalidFormat, "invalid battle card id");
            }
            if (!cardId.SessionId.RunId.Equals(SessionId.RunId))
            {
                return IdValidationResult.Fail(IdValidationError.RunLifetimeMismatch, $"card belongs to run {cardId.SessionId.RunId}, not {SessionId.RunId}");
            }
            if (!cardId.SessionId.Equals(SessionId))
            {
                return IdValidationResult.Fail(IdValidationError.BattleSessionMismatch, $"card belongs to session {cardId.SessionId}, not {SessionId}");
            }
            if (!IsActive)
            {
                return IdValidationResult.Fail(IdValidationError.RetiredOrRemoved, $"battle session {SessionId} has ended");
            }
            if (!_battleCards.ContainsKey(cardId))
            {
                return IdValidationResult.Fail(IdValidationError.NotRegistered, $"battle card {cardId} is not registered");
            }
            return IdValidationResult.Ok();
        }

        public bool TryGetEntity(BattleEntityId entityId, out BattleEntityRecord record) => _entities.TryGetValue(entityId, out record);

        private static StaticContentId StaticIdForUnit(RuntimeUnit unit, BattleEntityOrigin origin)
        {
            if (origin == BattleEntityOrigin.Token) return new StaticContentId(StaticContentKind.Token, unit.DataId);
            if (unit is RuntimePlayer) return new StaticContentId(StaticContentKind.Class, unit.DataId);
            if (unit is RuntimeEnemy) return new StaticContentId(StaticContentKind.Enemy, unit.DataId);
            return new StaticContentId(StaticContentKind.AllyMonster, unit.DataId);
        }

        private static void ValidateOriginStaticKind(BattleEntityOrigin origin, StaticContentKind kind)
        {
            bool valid;
            switch (origin)
            {
                case BattleEntityOrigin.Player:
                    valid = kind == StaticContentKind.Class;
                    break;
                case BattleEntityOrigin.Token:
                    valid = kind == StaticContentKind.Token;
                    break;
                case BattleEntityOrigin.NormalSummon:
                case BattleEntityOrigin.Resummon:
                case BattleEntityOrigin.Revive:
                case BattleEntityOrigin.FusionResult:
                    valid = kind == StaticContentKind.AllyMonster;
                    break;
                case BattleEntityOrigin.EnemySpawn:
                case BattleEntityOrigin.BossSpawn:
                case BattleEntityOrigin.BossMinion:
                    valid = kind == StaticContentKind.Enemy;
                    break;
                default:
                    valid = false;
                    break;
            }
            if (!valid)
            {
                throw new ArgumentException($"battle entity origin {origin} is incompatible with static kind {kind}", nameof(kind));
            }
        }
    }
}
