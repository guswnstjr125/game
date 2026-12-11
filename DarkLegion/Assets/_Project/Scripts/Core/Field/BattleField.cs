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
        private readonly bool[] _allyReserved = new bool[AllySlotCount];
        private readonly bool[] _enemyReserved = new bool[EnemySlotCount];
        private readonly System.Collections.Generic.List<SlotPosition> _reservedEnemySlotOrder =
            new System.Collections.Generic.List<SlotPosition>();
        private readonly System.Collections.Generic.Dictionary<SlotPosition, int?> _reservedSlotReleaseCauses =
            new System.Collections.Generic.Dictionary<SlotPosition, int?>();
        /// <summary>SummonAction 대기 중인 동일 아군 개체. 중복 예약 방지 (FINAL-010-02).</summary>
        private readonly System.Collections.Generic.HashSet<RuntimeMonster> _queuedAllySummons =
            new System.Collections.Generic.HashSet<RuntimeMonster>();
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
            System.Action<BattleEntityId> onPlaced)
        {
            if (monster == null || context == null) return SummonResult.RejectedFullField;
            if (context.BlocksNormalInput || context.IsSessionClosed || !context.Ids.IsActive)
                return SummonResult.RejectedFullField;
            // 동일 개체 재배치·대기 중 재요청·이전 세션 EntityId 재사용 거부 (FINAL-010-02).
            if (PositionOf(monster).HasValue
                || context.Allies.Contains(monster)
                || _queuedAllySummons.Contains(monster)
                || monster.EntityId.HasValue)
                return SummonResult.RejectedOccupied;
            var result = CheckAllySummonSlot(position, out var slot);
            if (result != SummonResult.Placed) return result;
            if (!context.Queue.TryEnqueueMain(new SummonAction
                { Unit = monster, Position = slot, OnPlaced = onPlaced }))
                return SummonResult.RejectedFullField;
            _allyReserved[(int)slot] = true;
            _queuedAllySummons.Add(monster);
            return SummonResult.Placed;
        }

        /// <summary>예약된 아군 칸 수 (대기 중 소환과 희생 소환 예약). 정상 JU 정착 뒤에는 0이다 (`RD08-S13`).</summary>
        public int ReservedAllySlotCount
        {
            get
            {
                int n = 0;
                foreach (bool r in _allyReserved) if (r) n++;
                return n;
            }
        }

        /// <summary>희생 카드 ②: 소환 Main 없이 칸만 예약한다 (`RD08-S13`).</summary>
        internal bool TryReserveAllySummonSlot(SlotPosition? position, out SlotPosition slot)
        {
            if (CheckAllySummonSlot(position, out slot) != SummonResult.Placed) return false;
            _allyReserved[(int)slot] = true;
            return true;
        }

        /// <summary>만석 경로: 희생으로 방금 해제된 칸을 예약한다 (`RD08-S13`).</summary>
        internal bool TryReserveReleasedAllySlot(SlotPosition slot)
        {
            int index = (int)slot;
            if (index < 0 || index >= AllySlotCount || !IsAllyFree(index)) return false;
            _allyReserved[index] = true;
            return true;
        }

        internal void ReleaseAllySummonSlot(SlotPosition slot)
        {
            int index = (int)slot;
            if (index >= 0 && index < AllySlotCount && _allies[index] == null) _allyReserved[index] = false;
        }

        /// <summary>비상 중단: 강제 소환 없이 아군 소환 예약을 버린다 (`RD08-S13`·`J08`).</summary>
        internal void DiscardAllySummonReservations()
        {
            for (int i = 0; i < AllySlotCount; i++)
                if (_allies[i] == null) _allyReserved[i] = false;
            _queuedAllySummons.Clear();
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
            _allyReserved[(int)SlotPosition.Front] = true;
            context.ConfirmDeath(
                victim,
                killer: null,
                causeEventSequence: context.Events.CurrentCauseSequence,
                kind: DeathKind.Damage);
            context.Queue.EnqueueMain(new SummonAction { Unit = token, Position = SlotPosition.Front });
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

        internal SlotPosition? ReviveSlot(RuntimeMonster monster)
        {
            if (monster.LastDeathPosition.HasValue)
            {
                int i = (int)monster.LastDeathPosition.Value;
                if (i >= 0 && i < AllySlotCount && IsAllyFree(i)) return monster.LastDeathPosition;
            }
            return AutoAllySlot();
        }

        internal bool RestoreRevivedAlly(RuntimeMonster monster, SlotPosition position, BattleContext context)
        {
            int index = (int)position;
            if (index < 0 || index >= AllySlotCount || !IsAllyFree(index)) return false;
            Put(index, monster, context, BattleEntityOrigin.Revive);
            return true;
        }

        /// <summary>SummonAction이 부른다: 예약한 칸에 유닛을 놓고 전투 개체 ID를 발급·등록한다.</summary>
        internal void Put(int index, RuntimeUnit unit, BattleContext context, BattleEntityOrigin? originOverride = null)
        {
            if (unit is RuntimeEnemy be && be.IsBoss)
                throw new System.InvalidOperationException("independent boss cannot occupy a field slot");
            if (index < 0 || index >= (unit.Team == TeamType.Enemy ? EnemySlotCount : AllySlotCount))
                throw new System.ArgumentOutOfRangeException(nameof(index));

            var origin = originOverride ?? (unit is RuntimeMonster rm
                ? (rm.IsToken ? BattleEntityOrigin.Token : BattleEntityOrigin.NormalSummon)
                : unit is RuntimeEnemy
                    ? BattleEntityOrigin.EnemySpawn
                    : BattleEntityOrigin.Player);
            context.Ids.RegisterUnit(unit, origin, (SlotPosition)index);

            var slots = Slots(unit.Team);
            slots[index] = unit;
            if (unit.Team != TeamType.Enemy) _allyReserved[index] = false;
            unit.PositionDefBonus = 0;
            // 배치 시점의 라운드 번호 기록. 전투 시작 전(Turn=0) 배치는 라운드 0 (`RD05-R12`).
            unit.SpawnRound = context.Turn;
            if (unit is RuntimeMonster m)
            {
                _queuedAllySummons.Remove(m);
                if (!context.Allies.Contains(m)) context.Allies.Add(m);
            }
            if (unit is RuntimeEnemy e)
            {
                if (!context.Enemies.Contains(e)) context.Enemies.Add(e);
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

        private bool IsAllyFree(int index) => _allies[index] == null && !_allyReserved[index];

        private RuntimeUnit[] Slots(TeamType team) => team == TeamType.Enemy ? _enemies : _allies;
    }
}
