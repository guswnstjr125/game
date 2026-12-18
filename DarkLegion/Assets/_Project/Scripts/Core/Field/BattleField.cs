namespace DarkLegion.Core
{
    /// <summary>
    /// 슬롯 위치. 실제 용량은 아군·적 각 0~3(4칸). <see cref="Extra2"/>는 호환용이며 점유할 수 없다 (`RD-04` RD04-S01·S08, IMP-010).
    /// </summary>
    public enum SlotPosition
    {
        Front = 0,
        Middle = 1,
        Back = 2,
        Extra1 = 3,
        Extra2 = 4
    }

    /// <summary>아군 소환 요청의 결과 (`09` §3, `RD-04`). 만석 토큰 자동 교체는 하지 않는다 (IMP-010).</summary>
    public enum SummonResult
    {
        /// <summary>칸을 잡았고 SummonAction을 큐에 넣었다.</summary>
        Placed,
        /// <summary>만석이거나 배치 불가. 비용·ID·사건을 소비하지 않는다.</summary>
        RejectedFullField,
        /// <summary>레거시 호환 값. IMP-010 신규 전장에서는 만석 소환이 이 값을 반환하지 않는다.</summary>
        WaitingReplace,
        /// <summary>지정한 칸이 차 있다.</summary>
        RejectedOccupied,
        /// <summary>아군/적 용량(0~3) 밖 칸을 지정했다.</summary>
        InvalidPosition
    }

    /// <summary>아군 소환 칸 예약의 종류 (FIX-QA-06 `PM-A7-F03`, `RD08-S13`). 예약 토큰과 활성 예약 레코드가 같은 종류여야 소비·해제할 수 있다.</summary>
    internal enum AllyReservationKind
    {
        None = 0,
        NormalSummon,
        SacrificeMonster,
        SacrificeSkillToken,
        FieldFusion,
        Revive,
        LegacyReplace
    }

    /// <summary>
    /// 아군 소환 칸 예약 토큰 (FIX-QA-06 `PM-F01`). 전투 세션·세션 안에서 재사용하지 않는 예약 ID·칸·종류를 담는다.
    /// 소유자(Owner)는 활성 예약 레코드가 참조로 가진다. 기본값 토큰은 예약 ID 0이라 무효다.
    /// </summary>
    internal readonly struct AllyReservationToken
    {
        public BattleSessionId SessionId { get; }
        public ulong Id { get; }
        public SlotPosition Slot { get; }
        public AllyReservationKind Kind { get; }

        internal AllyReservationToken(BattleSessionId sessionId, ulong id, SlotPosition slot, AllyReservationKind kind)
        {
            SessionId = sessionId;
            Id = id;
            Slot = slot;
            Kind = kind;
        }

        public bool IsValid => Id != 0 && SessionId.IsValid && Kind != AllyReservationKind.None;

        public override string ToString() => $"AllyReservation#{Id}({Kind}@{Slot})";
    }

    /// <summary>공통 아군 배치 관문의 결과 (FIX-QA-06 `PM-F05`·`F07`). 사전 거부는 상태·ID·난수 변화 0이다.</summary>
    internal enum AllyPlacementFailure
    {
        None = 0,
        /// <summary>전투 종료·비상 중단·세션 종료.</summary>
        BattleEnded,
        /// <summary>배치할 수 없는 개체 (null·사망·아군 몬스터 아님).</summary>
        UnitInvalid,
        /// <summary>이미 EntityId를 가졌거나 전장·Allies에 등록된 개체 (이전·현재·폐기 ID 포함, `PM-F02`).</summary>
        AlreadyRegistered,
        /// <summary>다른 소환 요청이 대기 중인 개체 (`PM-F02`).</summary>
        QueuedElsewhere,
        /// <summary>아군 용량 밖 칸.</summary>
        InvalidSlot,
        /// <summary>칸이 이미 점유되어 있다. 점유 개체는 덮어쓰지 않는다 (`PM-A7-F02`).</summary>
        SlotOccupied,
        /// <summary>다른 요청이 예약한 칸이다 (`PM-A7-F04`).</summary>
        SlotReserved,
        /// <summary>예약 토큰 소유권 검증 실패 (`PM-R01`).</summary>
        ReservationInvalid,
        /// <summary>사전 검증 통과 뒤 배치 확정 중 내부 예외. 비상 중단으로 처리했다 (`PM-F05` D).</summary>
        CommitFailed
    }

    /// <summary>
    /// 아군 4 / 일반 적·하수인 4 슬롯 + 슬롯 밖 독립 보스 본체 (`RD-04`, IMP-010).
    /// 자동 배치 = 가장 작은 번호의 빈 칸. 위치 DEF 보너스 없음. 사망 후 자동 당김 없음.
    /// </summary>
    public sealed class BattleField
    {
        public const int AllySlotCount = 4;
        public const int EnemySlotCount = 4;
        /// <summary>위치 DEF 보너스 제거 (`RD04-S07`, T5-21). 호환 상수로 0을 유지한다.</summary>
        public const int FrontDefBonus = 0;

        private readonly RuntimeUnit[] _allies = new RuntimeUnit[AllySlotCount];
        private readonly RuntimeUnit[] _enemies = new RuntimeUnit[EnemySlotCount];
        /// <summary>활성 아군 소환 예약 레코드 (칸당 최대 1, FIX-QA-06 `PM-A7-F03`). null이면 예약 없음.</summary>
        private readonly AllyReservationRecord[] _allyReservations = new AllyReservationRecord[AllySlotCount];
        /// <summary>단조 증가 예약 ID. 전투 RNG·EntityId 발급과 무관하며 같은 전장에서 재사용하지 않는다.</summary>
        private ulong _lastAllyReservationId;
        private readonly bool[] _enemyReserved = new bool[EnemySlotCount];
        private readonly System.Collections.Generic.List<SlotPosition> _reservedEnemySlotOrder =
            new System.Collections.Generic.List<SlotPosition>();
        private readonly System.Collections.Generic.Dictionary<SlotPosition, int?> _reservedSlotReleaseCauses =
            new System.Collections.Generic.Dictionary<SlotPosition, int?>();
        /// <summary>SummonAction 대기 중인 아군 개체 → 그 소환의 소유 예약 ID. 중복 예약·타 요청 실행 방지 (FINAL-010-02, FIX-QA-06 `PM-F02`).</summary>
        private readonly System.Collections.Generic.Dictionary<RuntimeMonster, ulong> _queuedAllySummons =
            new System.Collections.Generic.Dictionary<RuntimeMonster, ulong>();

        private sealed class AllyReservationRecord
        {
            public readonly ulong Id;
            public readonly BattleSessionId SessionId;
            public readonly AllyReservationKind Kind;
            public readonly object Owner;

            public AllyReservationRecord(ulong id, BattleSessionId sessionId, AllyReservationKind kind, object owner)
            {
                Id = id;
                SessionId = sessionId;
                Kind = kind;
                Owner = owner;
            }
        }
        private RuntimeMonster _pendingToken;

        /// <summary>슬롯 밖 독립 보스 본체. 일반 적 슬롯을 점유하지 않는다.</summary>
        public RuntimeEnemy Boss { get; private set; }

        /// <summary>그 칸의 유닛. 비었거나 용량 밖이면 null.</summary>
        public RuntimeUnit At(TeamType team, SlotPosition pos)
        {
            var slots = Slots(team);
            int i = (int)pos;
            return i >= 0 && i < slots.Length ? slots[i] : null;
        }

        /// <summary>유닛이 있는 칸. 필드에 없거나 독립 보스면 null.</summary>
        public SlotPosition? PositionOf(RuntimeUnit unit)
        {
            if (unit == null || ReferenceEquals(unit, Boss)) return null;
            var slots = Slots(unit.Team);
            for (int i = 0; i < slots.Length; i++)
            {
                if (slots[i] == unit) return (SlotPosition)i;
            }
            return null;
        }

        public bool HasFreeEnemySlot => FirstFreeEnemyIndex() >= 0;
        public bool HasFreeAllySlot => FirstFreeAllyIndex() >= 0;

        /// <summary>해당 적 슬롯이 대기열 충원(`R`)으로 예약되어 보호 중인지 (`RD04-Q13`, `RD05-F02`).</summary>
        public bool IsEnemySlotReserved(SlotPosition pos)
        {
            int i = (int)pos;
            return i >= 0 && i < EnemySlotCount && _enemyReserved[i];
        }

        /// <summary>현재 충원 예약된 적 슬롯 수(`R`). 정상 정착 시 `IMP-015` 충원 후 0이 된다 (`RD04-I04`).</summary>
        public int ReservedEnemySlotCount => _reservedEnemySlotOrder.Count;

        /// <summary>해제 순서대로 기록된 충원 예약 적 슬롯 목록 (`RD04-Q08`, `RD05-F03`).</summary>
        public System.Collections.Generic.IReadOnlyList<SlotPosition> ReservedEnemySlots => _reservedEnemySlotOrder.AsReadOnly();

        /// <summary>추가 소환이 사용할 수 있는 비예약 빈 적 슬롯 수(`K = 빈 적 칸 − R`, `RD04-Q12`).</summary>
        public int FreeUnreservedEnemySlotCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < EnemySlotCount; i++)
                    if (_enemies[i] == null && !_enemyReserved[i]) n++;
                return n;
            }
        }

        /// <summary>사망·칸 해제 시 대기열 충원 우선권을 위해 빈 적 슬롯을 예약한다 (`RD04-Q13`).</summary>
        internal bool TryReserveEnemySlot(SlotPosition pos, int? slotReleasedEventSequence = null)
        {
            int i = (int)pos;
            if (i < 0 || i >= EnemySlotCount || _enemies[i] != null || _enemyReserved[i]) return false;
            _enemyReserved[i] = true;
            _reservedEnemySlotOrder.Add(pos);
            _reservedSlotReleaseCauses[pos] = slotReleasedEventSequence;
            return true;
        }

        /// <summary>예약된 적 슬롯의 원인 칸 해제 사건 순번(`D`)을 연결한다 (`RD04-R01`).</summary>
        internal void SetReservedSlotReleaseCause(SlotPosition pos, int slotReleasedEventSequence)
        {
            if (IsEnemySlotReserved(pos))
            {
                _reservedSlotReleaseCauses[pos] = slotReleasedEventSequence;
            }
        }

        internal bool TryPeekReservedEnemySlot(out SlotPosition slot, out int? slotReleasedCause)
        {
            slot = default;
            slotReleasedCause = null;
            if (_reservedEnemySlotOrder.Count == 0) return false;
            slot = _reservedEnemySlotOrder[0];
            _reservedSlotReleaseCauses.TryGetValue(slot, out slotReleasedCause);
            return true;
        }

        /// <summary>충원 배치용으로 가장 먼저 해제·예약된 적 슬롯을 꺼내고 예약을 해제한다 (`RD04-Q08`, `RD05-F03`).</summary>
        internal bool TryDequeueReservedEnemySlot(out SlotPosition slot, out int? slotReleasedCause)
        {
            return TryPeekReservedEnemySlot(out slot, out slotReleasedCause)
                && ReleaseEnemySlotReservation(slot);
        }

        /// <summary>예약된 적 슬롯의 충원 예약을 해제한다 (`IMP-015` 충원 배치 진입 경계).</summary>
        internal bool ReleaseEnemySlotReservation(SlotPosition pos)
        {
            int i = (int)pos;
            if (i < 0 || i >= EnemySlotCount || !_enemyReserved[i]) return false;
            _enemyReserved[i] = false;
            _reservedEnemySlotOrder.Remove(pos);
            _reservedSlotReleaseCauses.Remove(pos);
            return true;
        }

        /// <summary>모든 적 슬롯 충원 예약을 비운다 (세션 종료·Wave 정리용).</summary>
        internal void ClearEnemySlotReservations()
        {
            for (int i = 0; i < EnemySlotCount; i++) _enemyReserved[i] = false;
            _reservedEnemySlotOrder.Clear();
            _reservedSlotReleaseCauses.Clear();
        }

        internal SlotPosition? FirstFreeEnemySlot()
        {
            int i = FirstFreeEnemyIndex();
            return i >= 0 ? (SlotPosition)i : (SlotPosition?)null;
        }

        /// <summary>앞줄 = 살아 있는 유닛이 있는 첫 칸(번호 작은 순, `RD04-S08`).</summary>
        public RuntimeUnit FrontLine(TeamType team)
        {
            var slots = Slots(team);
            for (int i = 0; i < slots.Length; i++)
            {
                if (slots[i] != null && !slots[i].IsDead) return slots[i];
            }
            return null;
        }

        /// <summary>지정 없는 소환 칸: 가장 작은 번호의 빈 칸 (`RD04-S08`).</summary>
        public SlotPosition? AutoAllySlot()
        {
            int i = FirstFreeAllyIndex();
            return i >= 0 ? (SlotPosition)i : (SlotPosition?)null;
        }

        /// <summary>그 칸의 옆 칸(슬롯 번호 ±1)에 있는 살아 있는 아군.</summary>
        public System.Collections.Generic.List<RuntimeMonster> AdjacentAllies(SlotPosition pos)
        {
            var list = new System.Collections.Generic.List<RuntimeMonster>();
            foreach (int i in new[] { (int)pos - 1, (int)pos + 1 })
            {
                if (i >= 0 && i < AllySlotCount && _allies[i] is RuntimeMonster m && !m.IsDead) list.Add(m);
            }
            return list;
        }

        /// <summary>
        /// 아군 소환 요청. 만석이면 몬스터·토큰 모두 거부하며 WaitingReplace에 들어가지 않는다 (IMP-010).
        /// </summary>
        public SummonResult TrySummonAlly(RuntimeMonster monster, SlotPosition? position, BattleContext context)
            => TrySummonAlly(monster, position, context, null);

        internal SummonResult TrySummonAlly(RuntimeMonster monster, SlotPosition? position, BattleContext context,
            System.Action<BattleEntityId> onPlaced, System.Action<AllyPlacementFailure> onFailed = null)
        {
            if (monster == null || context == null) return SummonResult.RejectedFullField;
            if (context.BlocksNormalInput || context.IsSessionClosed || !context.Ids.IsActive)
                return SummonResult.RejectedFullField;
            // 동일 개체 재배치·대기 중 재요청·이전 세션 EntityId 재사용 거부 (FINAL-010-02).
            if (PositionOf(monster).HasValue
                || context.Allies.Contains(monster)
                || _queuedAllySummons.ContainsKey(monster)
                || monster.EntityId.HasValue)
                return SummonResult.RejectedOccupied;
            var result = CheckAllySummonSlot(position, out var slot);
            if (result != SummonResult.Placed) return result;
            // 소환 Main이 예약 소유자다. 실행 때 같은 토큰·같은 소유자로만 예약 칸을 소비한다 (FIX-QA-06 `PM-A7-F03`·`F04`).
            var action = new SummonAction { Unit = monster, Position = slot, OnPlaced = onPlaced, OnFailed = onFailed };
            var token = Reserve(context, slot, AllyReservationKind.NormalSummon, action);
            action.Reservation = token;
            if (!context.Queue.TryEnqueueMain(action))
            {
                // 큐 등록 실패: 소유 예약을 즉시 해제하고 대기 상태를 남기지 않는다 (T20).
                TryReleaseAllyReservation(context, token, AllyReservationKind.NormalSummon, action);
                return SummonResult.RejectedFullField;
            }
            _queuedAllySummons[monster] = token.Id;
            return SummonResult.Placed;
        }

        /// <summary>예약된 아군 칸 수 (대기 중 소환·희생 소환·융합·부활 예약). 정상 JU 정착 뒤에는 0이다 (`RD08-S13`).</summary>
        public int ReservedAllySlotCount
        {
            get
            {
                int n = 0;
                foreach (var r in _allyReservations) if (r != null) n++;
                return n;
            }
        }

        /// <summary>그 아군 칸에 활성 소환 예약이 있는지.</summary>
        public bool IsAllySlotReserved(SlotPosition pos)
        {
            int i = (int)pos;
            return i >= 0 && i < AllySlotCount && _allyReservations[i] != null;
        }

        /// <summary>SummonAction 대기 중인 아군 소환 수. 정상 JU 정착 뒤에는 0이다 (`INV-07`).</summary>
        internal int QueuedAllySummonCount => _queuedAllySummons.Count;

        /// <summary>
        /// 예약되지 않은 빈 칸을 소유자 이름으로 예약한다. 지정 칸이 없으면 RD-04 순서의 첫 빈 칸 (`RD08-S13`, FIX-QA-06 `PM-A7-F03`).
        /// </summary>
        internal bool TryReserveAllySlot(BattleContext context, SlotPosition? position, AllyReservationKind kind, object owner,
            out AllyReservationToken token)
        {
            token = default;
            if (!CanReserve(context, kind, owner)) return false;
            if (CheckAllySummonSlot(position, out var slot) != SummonResult.Placed) return false;
            token = Reserve(context, slot, kind, owner);
            return true;
        }

        /// <summary>방금 해제된 칸(만석 희생·융합 첫 재료)을 소유자 이름으로 예약한다 (`RD08-S13`, `RD-09` F02).</summary>
        internal bool TryReserveReleasedAllySlot(BattleContext context, SlotPosition slot, AllyReservationKind kind, object owner,
            out AllyReservationToken token)
        {
            token = default;
            int index = (int)slot;
            if (!CanReserve(context, kind, owner) || index < 0 || index >= AllySlotCount || !IsAllyFree(index)) return false;
            token = Reserve(context, slot, kind, owner);
            return true;
        }

        /// <summary>
        /// 예약 소유권 공통 6조건 (FIX-QA-06 `PM-R01`): 유효한 예약 ID, SessionId 일치, 활성 예약 ID 일치,
        /// 토큰 칸 = 요청 칸, 예약 종류 일치, Owner 참조 일치. 칸 점유 여부는 보지 않는다 (소비 측이 따로 본다).
        /// </summary>
        internal bool IsOwnedAllyReservation(BattleContext context, AllyReservationToken token, SlotPosition slot,
            AllyReservationKind kind, object owner)
        {
            if (context == null || owner == null || !token.IsValid) return false;
            if (!token.SessionId.Equals(context.SessionId)) return false;
            int index = (int)token.Slot;
            if (index < 0 || index >= AllySlotCount) return false;
            var record = _allyReservations[index];
            if (record == null || record.Id != token.Id || !record.SessionId.Equals(token.SessionId)) return false;
            if (token.Slot != slot) return false;
            if (kind == AllyReservationKind.None || token.Kind != kind || record.Kind != kind) return false;
            return ReferenceEquals(record.Owner, owner);
        }

        /// <summary>
        /// 소유 예약 해제 (`PM-R01`): 6조건만 보고 칸 점유와 무관하게 해제한다. 점유 개체와 다른 요청의 예약은 그대로 둔다.
        /// 다른 소유자의 토큰·소비·해제된 토큰·이전 세션 토큰은 거부한다 (상태 변화 0).
        /// </summary>
        internal bool TryReleaseAllyReservation(BattleContext context, AllyReservationToken token, AllyReservationKind kind, object owner)
        {
            if (!IsOwnedAllyReservation(context, token, token.Slot, kind, owner)) return false;
            _allyReservations[(int)token.Slot] = null;
            ForgetQueuedSummons(token.Id);
            return true;
        }

        /// <summary>비상 중단·Core 오류: 강제 소환 없이 모든 아군 소환 예약과 대기를 버린다 (`RD08-S13`·`J08`).</summary>
        internal void DiscardAllySummonReservations()
        {
            for (int i = 0; i < AllySlotCount; i++) _allyReservations[i] = null;
            _queuedAllySummons.Clear();
        }

        private bool CanReserve(BattleContext context, AllyReservationKind kind, object owner) =>
            context != null && owner != null && kind != AllyReservationKind.None
            && !context.IsSessionClosed && context.Ids.IsActive && context.SessionId.IsValid;

        private AllyReservationToken Reserve(BattleContext context, SlotPosition slot, AllyReservationKind kind, object owner)
        {
            ulong id = checked(++_lastAllyReservationId);
            _allyReservations[(int)slot] = new AllyReservationRecord(id, context.SessionId, kind, owner);
            return new AllyReservationToken(context.SessionId, id, slot, kind);
        }

        private void ForgetQueuedSummons(ulong reservationId)
        {
            RuntimeMonster queued = null;
            foreach (var pair in _queuedAllySummons)
                if (pair.Value == reservationId) { queued = pair.Key; break; }
            if (queued != null) _queuedAllySummons.Remove(queued);
        }

        /// <summary>
        /// 공통 아군 배치 관문 A단계: 사전 검증만 한다 (FIX-QA-06 `PM-F05`, `INV-08`). 상태·ID·난수·사건 변화 0.
        /// 토큰이 있으면 그 소유 예약 칸에만, 토큰이 없으면 예약되지 않은 빈 칸에만 배치할 수 있다.
        /// </summary>
        internal AllyPlacementFailure CheckAllyPlacement(BattleContext context, RuntimeUnit unit, SlotPosition slot,
            AllyReservationToken? token, object owner)
        {
            if (context == null || context.IsSessionClosed || !context.Ids.IsActive || context.IsBattleEnded)
                return AllyPlacementFailure.BattleEnded;
            if (!(unit is RuntimeMonster monster) || monster.IsDead || monster.DeathConfirmed)
                return AllyPlacementFailure.UnitInvalid;
            // 이전·현재·폐기 EntityId 보유 개체와 이미 등록된 개체는 신규 배치가 아니다. 기존 상태를 건드리지 않고 거부한다 (`PM-F02`).
            if (monster.EntityId.HasValue || PositionOf(monster).HasValue || context.Allies.Contains(monster))
                return AllyPlacementFailure.AlreadyRegistered;
            if (_queuedAllySummons.TryGetValue(monster, out var queuedReservation)
                && (!token.HasValue || token.Value.Id != queuedReservation))
                return AllyPlacementFailure.QueuedElsewhere;
            int index = (int)slot;
            if (index < 0 || index >= AllySlotCount) return AllyPlacementFailure.InvalidSlot;
            if (_allies[index] != null) return AllyPlacementFailure.SlotOccupied;
            if (token.HasValue)
            {
                if (!IsOwnedAllyReservation(context, token.Value, slot, token.Value.Kind, owner))
                    return AllyPlacementFailure.ReservationInvalid;
            }
            else if (_allyReservations[index] != null)
            {
                return AllyPlacementFailure.SlotReserved;
            }
            return AllyPlacementFailure.None;
        }

        /// <summary>
        /// 공통 아군 배치 관문 (FIX-QA-06 `FIX-02`): A 사전 검증 → B 배치 확정(EntityId·슬롯·예약 소비·Allies·특성).
        /// 사전 거부는 0-delta다. 확정 중 내부 예외는 정상 거부로 위장하지 않고 비상 중단으로 바꾼다 (`PM-F05` D, `PM-R04`).
        /// 성공 사건·호출부 후속 효과(C)는 호출부가 결과를 보고 공개한다 (`PM-F07`).
        /// </summary>
        internal AllyPlacementFailure TryPlaceAlly(BattleContext context, RuntimeUnit unit, SlotPosition slot,
            AllyReservationToken? token, object owner, BattleEntityOrigin? originOverride = null,
            System.Action<SlotPosition> onReservationConsumed = null)
        {
            var failure = CheckAllyPlacement(context, unit, slot, token, owner);
            if (failure != AllyPlacementFailure.None) return failure;
            try
            {
                CommitAllyPlacement((int)slot, (RuntimeMonster)unit, context, originOverride, token.HasValue ? onReservationConsumed : null);
            }
            catch (System.Exception ex)
            {
                context.Queue.EmergencyCleanup($"ally placement commit failed in slot {slot}: {ex.GetType().Name}: {ex.Message}");
                return AllyPlacementFailure.CommitFailed;
            }
            return AllyPlacementFailure.None;
        }

        /// <param name="onReservationConsumed">
        /// 소유 예약을 실제로 소비한 바로 그 시점(슬롯 등록·예약 기록 제거 직후)에 한 번 부른다. 소비 사건을 실제 소비와 맞추는 데 쓴다
        /// (FIX-QA-06 EXEC-02 `PM-FIX-01`): 앞선 ID 등록이 실패하면 부르지 않고, 뒤의 특성 구독이 실패해도 이미 부른 사실은 남는다.
        /// </param>
        private void CommitAllyPlacement(int index, RuntimeMonster unit, BattleContext context, BattleEntityOrigin? originOverride,
            System.Action<SlotPosition> onReservationConsumed)
        {
            var origin = originOverride ?? (unit.IsToken ? BattleEntityOrigin.Token : BattleEntityOrigin.NormalSummon);
            // 기존 정상 경로와 같은 순서: EntityId 발급 → 슬롯 등록 → 예약 소비 → SpawnRound → 대기 정리 → Allies → 특성 구독.
            context.Ids.RegisterUnit(unit, origin, (SlotPosition)index);
            _allies[index] = unit;
            _allyReservations[index] = null; // 사전 검증에서 소유가 확인된 예약만 있을 수 있다
            onReservationConsumed?.Invoke((SlotPosition)index);
            unit.PositionDefBonus = 0;
            // 배치 시점의 라운드 번호 기록. 전투 시작 전(Turn=0) 배치는 라운드 0 (`RD05-R12`).
            unit.SpawnRound = context.Turn;
            _queuedAllySummons.Remove(unit);
            if (!context.Allies.Contains(unit)) context.Allies.Add(unit);
            // IMP-090: 배치된 개체마다 공식 특성 구독을 1회 등록한다 (소환·융합 결과·부활·토큰 공통, 재등록 없음).
            OfficialMonsterTraitRuntime.OnPlaced(context, unit);
        }

        /// <summary>
        /// 아군 전장 무결성 검사 (FIX-QA-06 `FIX-06`, `INV-01`~`07`·`INV-EX-01`·`02`). 정상 JU 정착 전(<paramref name="settled"/>=false)에는
        /// 구조 불변조건과 희생 세션 밖 예약 누수를, 정착 후에는 잔존 예약·대기·고아 세션 0을 본다.
        /// </summary>
        internal bool VerifyAllyFieldInvariants(BattleContext context, bool settled, out string failure)
        {
            failure = null;
            var seen = new System.Collections.Generic.HashSet<RuntimeUnit>();
            var ids = new System.Collections.Generic.HashSet<BattleEntityId>();
            for (int i = 0; i < AllySlotCount; i++)
            {
                var unit = _allies[i];
                if (unit == null) continue;
                if (!seen.Add(unit)) return Fail($"ally {unit.UnitId} occupies multiple slots", out failure);          // INV-03
                if (!(unit is RuntimeMonster m) || !context.Allies.Contains(m))
                    return Fail($"ally slot {(SlotPosition)i} unit {unit.UnitId} is not registered in Allies", out failure); // INV-02
                if (!unit.EntityId.HasValue || !context.Ids.ValidateUnitReference(unit).IsValid)
                    return Fail($"ally slot {(SlotPosition)i} unit {unit.UnitId} has no active entity id", out failure);    // INV-04
                if (!ids.Add(unit.EntityId.Value))
                    return Fail($"duplicate active ally entity id {unit.EntityId.Value}", out failure);                     // INV-05
                if (_allyReservations[i] != null)
                    return Fail($"ally slot {(SlotPosition)i} is occupied and reserved", out failure);                     // INV-EX-01
            }
            foreach (var ally in context.Allies)
            {
                // INV-01: 활성 등록된 생존 아군은 정확히 한 칸에 있다 (필드 밖 생존 아군 = 유령 금지).
                if (ally == null || ally.IsDead || ally.DeathConfirmed || !ally.EntityId.HasValue) continue;
                if (!context.Ids.ValidateUnitReference(ally).IsValid) continue;
                if (!seen.Contains(ally)) return Fail($"live ally {ally.UnitId} is registered but not on the field", out failure);
            }
            var session = context.ActiveSacrificeSession;
            if (!settled)
            {
                // 정착 전: 남아도 되는 예약은 아직 열린 희생 세션의 소유 예약뿐이다 (`PM-F06`, EX-11·EX-12).
                for (int i = 0; i < AllySlotCount; i++)
                {
                    var record = _allyReservations[i];
                    if (record == null) continue;
                    bool ownedBySession = session != null && !session.Closed && ReferenceEquals(record.Owner, session)
                        && session.Reservation.HasValue && session.Reservation.Value.Id == record.Id;
                    if (!ownedBySession) return Fail($"ally reservation leak in slot {(SlotPosition)i} ({record.Kind})", out failure);
                }
                if (_queuedAllySummons.Count > 0) return Fail($"queued ally summons remain after queue drain: {_queuedAllySummons.Count}", out failure);
                return true;
            }
            if (ReservedAllySlotCount > 0) return Fail($"ally reservations remain after settlement: {ReservedAllySlotCount}", out failure); // INV-06
            if (_queuedAllySummons.Count > 0) return Fail($"queued ally summons remain after settlement: {_queuedAllySummons.Count}", out failure); // INV-07
            if (session != null) return Fail("sacrifice session remains after settlement", out failure);                          // INV-EX-02
            return true;
        }

        private static bool Fail(string message, out string failure)
        {
            failure = "ally field invariant: " + message;
            return false;
        }

        internal SummonResult CheckAllySummonSlot(SlotPosition? position, out SlotPosition slot)
        {
            slot = position.GetValueOrDefault();
            if (position.HasValue)
            {
                int index = (int)slot;
                if (index < 0 || index >= AllySlotCount) return SummonResult.InvalidPosition;
                return IsAllyFree(index) ? SummonResult.Placed : SummonResult.RejectedOccupied;
            }
            var free = AutoAllySlot();
            if (!free.HasValue) return SummonResult.RejectedFullField;
            slot = free.Value;
            return SummonResult.Placed;
        }

        /// <summary>레거시 토큰 교체 API. IMP-010에서는 만석 소환이 WaitingReplace에 들어가지 않으므로 항상 false.</summary>
        public bool ResolveReplace(RuntimeUnit victim, BattleContext context)
        {
            if (!context.CanResolveLegacyChoice || !IsReplaceCandidate(victim, context)) return false;
            if (context.ActiveChoice is BattleChoiceRequest<RuntimeUnit> request && request.IsLegacy)
                return context.SubmitChoice(request.Id, victim).Status == ChoiceSubmissionStatus.Accepted;
            if (context.ActiveChoice != null) return false;
            ApplyReplace(victim, context);
            return true;
        }

        private bool IsReplaceCandidate(RuntimeUnit victim, BattleContext context)
        {
            return _pendingToken != null && context.State == BattleState.WaitingReplace
                && victim != null && victim == _allies[(int)SlotPosition.Front]
                && !victim.IsDead;
        }

        private void ApplyReplace(RuntimeUnit victim, BattleContext context)
        {
            var token = _pendingToken;
            _pendingToken = null;
            context.ConfirmDeath(
                victim,
                killer: null,
                causeEventSequence: context.Events.CurrentCauseSequence,
                kind: DeathKind.Damage);
            // 레거시 교체도 예약 배열을 직접 조작하지 않고 소유 예약으로 Front를 확보한다 (FIX-QA-06 PATH-13).
            var summon = new SummonAction { Unit = token, Position = SlotPosition.Front };
            if (TryReserveReleasedAllySlot(context, SlotPosition.Front, AllyReservationKind.LegacyReplace, summon, out var reservation))
            {
                summon.Reservation = reservation;
                if (!context.Queue.TryEnqueueMain(summon))
                    TryReleaseAllyReservation(context, reservation, AllyReservationKind.LegacyReplace, summon);
            }
            context.State = BattleState.PlayerPhase;
        }

        /// <summary>
        /// 일반 적·하수인 배치. 독립 보스(<see cref="RuntimeEnemy.IsBoss"/>)는 거부한다. 용량 밖(Extra2)·예약 칸·예산 초과 거부.
        /// 일반·정예 전투에서는 `A + Q ≤ 10` 예산(`RD04-Q10`·`Q12`)을 초과할 수 없다. 보스전 하수인은 예산에서 제외된다.
        /// 지정이 없으면 가장 작은 비예약 빈 칸 (`RD04-S08`).
        /// </summary>
        public bool PlaceEnemy(RuntimeEnemy enemy, SlotPosition? position, BattleContext context)
        {
            if (enemy == null || enemy.IsBoss || enemy.IsDead) return false;
            if (context == null || context.IsSessionClosed || !context.Ids.IsActive) return false;
            if (context.OfficialCombat?.Owns(enemy) == false) return false;
            if (ReferenceEquals(enemy, Boss) || PositionOf(enemy).HasValue) return false;
            if (enemy.EntityId.HasValue && enemy.EntityId.Value.SessionId.Equals(context.SessionId)) return false;
            if (context.IsInEnemyReserveQueue(enemy) || context.IsPendingWaveEnemy(enemy)) return false;
            // RD04-Q10 / Q12: 일반·정예 전투는 A + Q ≤ 10 예산을 초과하는 일반 배치·추가 소환을 허용하지 않는다.
            if (Boss == null && !context.HasRemainingNonBossEnemySummonBudget) return false;
            int index;
            if (position.HasValue)
            {
                index = (int)position.Value;
                if (index < 0 || index >= EnemySlotCount) return false;
                if (_enemies[index] != null || _enemyReserved[index]) return false;
            }
            else
            {
                index = FirstFreeEnemyIndex();
                if (index < 0) return false;
            }
            Put(index, enemy, context, Boss != null ? BattleEntityOrigin.BossMinion : BattleEntityOrigin.EnemySpawn);
            return true;
        }

        /// <summary>
        /// 적 대기열 충원 전용 배치 (`IMP-015`, `RD04-Q06`·`Q08`).
        /// 지정한 빈 슬롯에 배치한 뒤 호출측이 대기열을 소비한다.
        /// </summary>
        internal bool PlaceReinforcementEnemy(RuntimeEnemy enemy, SlotPosition slot, BattleContext context)
        {
            if (enemy == null || enemy.IsBoss || enemy.IsDead) return false;
            if (context == null || context.IsSessionClosed || !context.Ids.IsActive) return false;
            if (Boss != null) return false; // 보스전에는 대기열 충원이 없다 (`RD04-Q01`, `RD05-F06`)
            if (ReferenceEquals(enemy, Boss) || PositionOf(enemy).HasValue || enemy.EntityId.HasValue) return false;
            int index = (int)slot;
            if (index < 0 || index >= EnemySlotCount || _enemies[index] != null) return false;
            Put(index, enemy, context, BattleEntityOrigin.EnemySpawn);
            ReleaseEnemySlotReservation(slot);
            return true;
        }

        /// <summary>복수 하수인 배치. 가능한 수만큼만 성공하고 개수를 반환한다 (부분 배치).</summary>
        public int PlaceEnemies(System.Collections.Generic.IEnumerable<RuntimeEnemy> enemies, BattleContext context)
        {
            int placed = 0;
            if (enemies == null) return 0;
            foreach (var e in enemies)
            {
                if (!PlaceEnemy(e, null, context)) break;
                placed++;
            }
            return placed;
        }

        /// <summary>
        /// 슬롯 밖 독립 보스 본체 등록 (`RD-04`, IMP-010). Slot=null, BossSpawn. 중복 등록·슬롯 점유 금지.
        /// </summary>
        public bool PlaceBoss(RuntimeEnemy boss, BattleContext context)
        {
            if (boss == null || !boss.IsBoss) return false;
            if (context == null || context.IsSessionClosed || !context.Ids.IsActive) return false;
            if (Boss != null) return false;
            if (context.OfficialCombat?.Owns(boss) == false) return false;
            if (PositionOf(boss).HasValue) return false;
            if (boss.EntityId.HasValue) return false;
            context.Ids.RegisterUnit(boss, BattleEntityOrigin.BossSpawn, null);
            Boss = boss;
            boss.PositionDefBonus = 0;
            boss.SpawnRound = context.Turn;
            if (!context.Enemies.Contains(boss)) context.Enemies.Add(boss);
            return true;
        }

        /// <summary>세션 종료 시 독립 보스 필드 참조만 끊는다. 진단용 유닛·사건 기록은 호출측이 보존한다 (FIX-010-01).</summary>
        internal void ClearSessionBossReference()
        {
            Boss = null;
            ClearEnemySlotReservations();
        }

        /// <summary>아군을 인접한 빈 칸으로 옮길 수 있는지.</summary>
        public bool CanMoveAlly(RuntimeUnit unit, SlotPosition to)
        {
            var from = PositionOf(unit);
            int t = (int)to;
            return from.HasValue && unit.Team == TeamType.Player && t >= 0 && t < AllySlotCount
                && System.Math.Abs(t - (int)from.Value) == 1 && IsAllyFree(t);
        }

        /// <summary>위치 변경. EntityId 유지 (`RD04-S05`). 위치 DEF는 항상 0.</summary>
        internal void MoveAlly(RuntimeUnit unit, SlotPosition to, BattleContext context = null)
        {
            if (!CanMoveAlly(unit, to)) return;
            int from = (int)PositionOf(unit).Value;
            _allies[from] = null;
            _allies[(int)to] = unit;
            unit.PositionDefBonus = 0;
            if (context != null && unit.EntityId.HasValue)
                context.Ids.RecordMove(unit.EntityId.Value, to);
        }

        /// <summary>
        /// 적 배치와 내부 직접 배치용. 아군 몬스터는 공통 관문(<see cref="TryPlaceAlly"/>)을 거치며, 점유·예약 칸을 덮어쓰지 않는다
        /// (FIX-QA-06 `FIX-02`). 아군 사전 거부는 호출부의 계약 위반이므로 예외로 알린다.
        /// </summary>
        internal void Put(int index, RuntimeUnit unit, BattleContext context, BattleEntityOrigin? originOverride = null)
        {
            if (unit is RuntimeEnemy be && be.IsBoss)
                throw new System.InvalidOperationException("independent boss cannot occupy a field slot");
            if (index < 0 || index >= (unit.Team == TeamType.Enemy ? EnemySlotCount : AllySlotCount))
                throw new System.ArgumentOutOfRangeException(nameof(index));
            if (unit is RuntimeMonster)
            {
                var failure = TryPlaceAlly(context, unit, (SlotPosition)index, null, null, originOverride);
                if (failure != AllyPlacementFailure.None && failure != AllyPlacementFailure.CommitFailed)
                    throw new System.InvalidOperationException($"ally placement rejected in slot {(SlotPosition)index}: {failure}");
                return;
            }

            var origin = originOverride ?? (unit is RuntimeMonster rm
                ? (rm.IsToken ? BattleEntityOrigin.Token : BattleEntityOrigin.NormalSummon)
                : unit is RuntimeEnemy
                    ? BattleEntityOrigin.EnemySpawn
                    : BattleEntityOrigin.Player);
            context.Ids.RegisterUnit(unit, origin, (SlotPosition)index);

            var slots = Slots(unit.Team);
            slots[index] = unit;
            unit.PositionDefBonus = 0;
            // 배치 시점의 라운드 번호 기록. 전투 시작 전(Turn=0) 배치는 라운드 0 (`RD05-R12`).
            unit.SpawnRound = context.Turn;
            if (unit is RuntimeEnemy e)
            {
                if (!context.Enemies.Contains(e)) context.Enemies.Add(e);
                context.OfficialCombat?.ApplyInitialStatus(e, context);
                if (!e.IsBoss && Boss == null) context.RecordNonBossEnemySpawned();
            }
        }

        /// <summary>칸에서 뺀다. DeathAction·RemoveTokenAction이 부른다. 독립 보스도 해제한다.</summary>
        internal void Remove(RuntimeUnit unit)
        {
            Remove(unit, out _, out _);
        }

        /// <summary>칸(또는 독립 보스 자리)에서 실제로 제거했으면 true와 해제된 위치를 반환한다.</summary>
        internal bool Remove(RuntimeUnit unit, out SlotPosition? releasedSlot, out bool wasBoss)
        {
            releasedSlot = null;
            wasBoss = false;
            if (unit == null) return false;
            if (ReferenceEquals(unit, Boss))
            {
                Boss = null;
                unit.PositionDefBonus = 0;
                wasBoss = true;
                return true;
            }
            var slots = Slots(unit.Team);
            bool removed = false;
            for (int i = 0; i < slots.Length; i++)
            {
                if (slots[i] == unit)
                {
                    slots[i] = null;
                    unit.PositionDefBonus = 0;
                    if (!releasedSlot.HasValue) releasedSlot = (SlotPosition)i;
                    removed = true;
                }
            }
            return removed;
        }

        /// <summary>Wave 전환: 일반 적 칸만 비운다. 독립 보스는 유지한다.</summary>
        internal void ResetForNextWave(BattleContext context)
        {
            for (int i = 0; i < EnemySlotCount; i++) _enemies[i] = null;
            ClearEnemySlotReservations();
            _pendingToken = null;
            if (context.State == BattleState.WaitingReplace) context.State = BattleState.PlayerPhase;
        }

        /// <summary>일반 적 슬롯에 점유된 살아 있는 유닛 수(독립 보스 제외).</summary>
        public int OccupiedEnemySlotCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < EnemySlotCount; i++)
                    if (_enemies[i] != null) n++;
                return n;
            }
        }

        private int FirstFreeAllyIndex()
        {
            for (int i = 0; i < AllySlotCount; i++)
                if (IsAllyFree(i)) return i;
            return -1;
        }

        private int FirstFreeEnemyIndex()
        {
            for (int i = 0; i < EnemySlotCount; i++)
                if (_enemies[i] == null && !_enemyReserved[i]) return i;
            return -1;
        }

        private bool IsAllyFree(int index) => _allies[index] == null && _allyReservations[index] == null;

        private RuntimeUnit[] Slots(TeamType team) => team == TeamType.Enemy ? _enemies : _allies;
    }
}
