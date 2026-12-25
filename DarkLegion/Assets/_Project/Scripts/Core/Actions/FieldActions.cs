namespace DarkLegion.Core
{
    /// <summary>희생 요청의 결과 (`13` §2.5).</summary>
    public enum SacrificeResult
    {
        Ok,
        /// <summary>Player Phase가 아니다 (INVALID_PHASE).</summary>
        InvalidPhase,
        /// <summary>필드의 아군 몬스터가 아니다.</summary>
        NotAlly,
        /// <summary>이미 죽었다 (TARGET_DEAD).</summary>
        TargetDead,
        /// <summary>이미 희생이 예약되어 있다.</summary>
        AlreadyReserved,
        /// <summary>Soulbound 몬스터 (SOULBOUND).</summary>
        Soulbound
    }

    /// <summary>
    /// 예약한 칸에 유닛을 놓는다 (`06` §8 SummonAction, `09` §2). 아군은 공통 배치 관문을 거친다 (FIX-QA-06 `FIX-02`·`FIX-04`):
    /// 토큰이 있으면 그 소유 예약 칸에만, 토큰 없는 직접 호출은 예약되지 않은 빈 칸에만 배치하며 점유 개체를 덮어쓰지 않는다.
    /// 배치하지 못하면 실패 사건만 남기고 성공 사건·OnPlaced·소환 트리거를 내지 않는다.
    /// </summary>
    public sealed class SummonAction : BattleAction
    {
        public RuntimeUnit Unit;
        public SlotPosition Position;
        internal System.Action<BattleEntityId> OnPlaced;
        /// <summary>배치 실패 시 호출된다 (생성 결과 확정용). 비상 중단으로 끝난 확정 실패에는 부르지 않는다.</summary>
        internal System.Action<AllyPlacementFailure> OnFailed;
        /// <summary>이 소환이 소비할 소유 예약. 없으면 예약되지 않은 빈 칸만 쓸 수 있다.</summary>
        internal AllyReservationToken? Reservation;
        /// <summary>예약 소유자. null이면 이 소환 Main 자신이다 (`TrySummonAlly`).</summary>
        internal object ReservationOwner;
        /// <summary><see cref="Reservation"/>을 실제로 소비한 시점에 한 번 불린다 (희생·GK06 소비 사건 기록, EXEC-02 `PM-FIX-01`).</summary>
        internal System.Action<SlotPosition> OnReservationConsumed;

        public override BattleActionType Type => BattleActionType.Summon;

        public override void Execute(BattleContext context)
        {
            if (Unit is RuntimeMonster)
            {
                var owner = ReservationOwner ?? this;
                var failure = context.Field.TryPlaceAlly(context, Unit, Position, Reservation, owner,
                    onReservationConsumed: OnReservationConsumed);
                if (failure != AllyPlacementFailure.None)
                {
                    // 확정 중 내부 예외는 이미 비상 중단으로 처리했다. 정상 실패로 공개하지 않는다 (`PM-F05` D).
                    if (failure == AllyPlacementFailure.CommitFailed) return;
                    if (Reservation.HasValue)
                        context.Field.TryReleaseAllyReservation(context, Reservation.Value, Reservation.Value.Kind, owner);
                    if (context.Events.HasActiveJu)
                    {
                        int? failCause = CauseEventSequence ?? context.Events.CurrentCauseSequence;
                        context.Events.RecordEvent(failCause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary,
                            BattleEventKind.AllySummonFailed, BattleEventSource.Summon, failCause,
                            detailCode: failure.ToString());
                    }
                    OnFailed?.Invoke(failure);
                    return;
                }
            }
            else
            {
                context.Field.Put((int)Position, Unit, context);
            }
            int? summonEventSeq = null;
            if (context.Events.HasActiveJu)
            {
                int? cause = CauseEventSequence ?? context.Events.CurrentCauseSequence;
                var ev = context.Events.RecordEvent(
                    stage: cause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary,
                    kind: BattleEventKind.UnitSummoned,
                    source: BattleEventSource.Summon,
                    causeSequence: cause,
                    targetEntityId: Unit?.EntityId,
                    detailCode: Position.ToString());
                context.Events.PushCause(ev.Sequence);
                summonEventSeq = ev.Sequence;
            }
            try
            {
                try
                {
                    OnPlaced?.Invoke(Unit.EntityId.Value);
                }
                catch (System.Exception ex)
                {
                    // 배치 확정 콜백(카드 연결·생성 결과) 내부 예외: 정상 정착·저장을 막는 비상 중단 (EX-10, `PM-R04`).
                    context.Queue.EmergencyCleanup($"summon placement callback failed: {ex.GetType().Name}: {ex.Message}");
                    return;
                }
                if (Unit is RuntimeMonster m)
                {
                    if (m.IsToken) context.MetaTokenSummons++;
                    context.Triggers.RaiseAllySummoned(context, m);
                }
            }
            finally
            {
                if (summonEventSeq.HasValue) context.Events.PopCause(summonEventSeq.Value);
            }
        }

        public override string ToString() => $"Summon {Unit?.UnitId} → {Position}";
    }

    /// <summary>
    /// 부활 Main (`RD08-Z01`): ① 대상 재검증(버린 더미·사망 표식·선택 때와 같은 표식) → ② 칸 확보(배치 순서의 첫 빈 칸)
    /// → ③ 카드 이동 버린 더미 → 전장 연결(같은 인스턴스, 표식 삭제) → ④ 새 전장 개체 발급·배치 → ⑤ 부활 사건.
    /// ①·②가 실패하면 부활 실패 사건만 남기고 카드는 이동하지 않는다 (`RD08-R07`). 사망 개체를 되살리지 않는다 (`RD08-Z03`).
    /// </summary>
    public sealed class ReviveAction : BattleAction
    {
        public RuntimeCard Card;
        /// <summary>사전 선택 때의 사망 표식. 다르면(재사망·이동 뒤 새 표식) 대상 무효다 (`RD08-Z06`).</summary>
        internal CardDeathMark ExpectedMark;
        /// <summary>부활시킨 카드. 트리거 부활이면 null.</summary>
        internal RuntimeCard Reviver;
        /// <summary>기존 충돌 콘텐츠(대천사·불사의 촛불)의 개별 HP. 카드 부활은 최대 HP (`RD08-Z04`).</summary>
        internal int? HpOverride;
        /// <summary>실제로 부활한 새 개체. 실패하면 null.</summary>
        public RuntimeMonster Revived { get; private set; }

        /// <summary>큐 분류상 전장 배치 행동이다. 소환 사건·OnSummon은 내지 않고(RD08-R06) 부활은 Revived 사건으로 따로 남긴다.</summary>
        public override BattleActionType Type => BattleActionType.Summon;

        public override void Execute(BattleContext context)
        {
            int? cause = CauseEventSequence ?? context.Events.CurrentCauseSequence;
            if (!context.CanReviveCard(Card) || (ExpectedMark != null && !ReferenceEquals(Card.DeathMark, ExpectedMark)))
            {
                Fail(context, cause, "TargetInvalid");
                return;
            }
            // ② 칸 확보: 카드 이동·표식 제거·Graveyard 정리 전에 단기 소유 예약을 잡는다 (FIX-QA-06 `PM-F03`).
            // 실패하면 기존 NoSlot 사건만 남기고 카드·표식·Graveyard는 그대로다 (`PM-R03`).
            if (!context.Field.TryReserveAllySlot(context, null, AllyReservationKind.Revive, this, out var reservation))
            {
                Fail(context, cause, "NoSlot");
                return;
            }
            var slot = reservation.Slot;
            var def = context.Cards.Get(Card.CardId);
            var mark = Card.DeathMark;
            bool restored;
            context.DeferDeathMarkRemovedEvent = true;
            try { restored = context.Player.Deck.RestoreFromDiscardToField(Card); }
            finally { context.DeferDeathMarkRemovedEvent = false; }
            if (!restored)
            {
                context.Field.TryReleaseAllyReservation(context, reservation, AllyReservationKind.Revive, this);
                Fail(context, cause, "TargetInvalid");
                return;
            }
            int? moveSeq = null;
            if (context.Events.HasActiveJu)
            {
                moveSeq = context.Events.RecordEvent(cause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary,
                    BattleEventKind.CardMoved, BattleEventSource.Revive, cause, targetEntityId: mark.LastEntityId,
                    cardInstanceId: Card.InstanceId, detailCode: "DiscardPile>OnField", resolutionReason: "Revive").Sequence;
            }
            // 카드 이동 → 표식 제거 → 새 개체 순서 (RD08-Z01 ③, V04)
            context.RecordDeathMarkRemoved(Card, mark, CardZone.OnField, moveSeq ?? cause);
            // 이 카드의 직전 사망 개체는 "사망한 유닛" 목록에서 뺀다 (기존 부활의 Graveyard 의미 유지)
            context.Graveyard.RemoveAll(u => ReferenceEquals((u as RuntimeMonster)?.SourceCard, Card)
                && u.EntityId.HasValue && mark.LastEntityId.HasValue && u.EntityId.Value.Equals(mark.LastEntityId.Value));
            var monster = MonsterFactory.FromCard(context, def, Card);
            if (HpOverride.HasValue)
                monster.CurrentHP = System.Math.Max(1, System.Math.Min(monster.MaxHP.FinalValue, HpOverride.Value));
            monster.RevivedRound = context.Turn;
            var placed = context.Field.TryPlaceAlly(context, monster, slot, reservation, this, BattleEntityOrigin.Revive);
            if (placed != AllyPlacementFailure.None)
            {
                // 카드 이동 뒤의 배치 실패는 정상 부활 실패가 아니다: 소유 예약을 정리하고 비상 중단한다 (EX-06, 임의 롤백 없음).
                context.Field.TryReleaseAllyReservation(context, reservation, AllyReservationKind.Revive, this);
                if (placed != AllyPlacementFailure.CommitFailed)
                    context.Queue.EmergencyCleanup($"revive placement rejected after card move: {placed}");
                return;
            }
            Revived = monster;
            int? reviveSeq = null;
            if (context.Events.HasActiveJu)
            {
                reviveSeq = context.Events.RecordEvent(BattleEventStage.Derived, BattleEventKind.Revived, BattleEventSource.Revive,
                    moveSeq ?? cause, actorEntityId: mark.LastEntityId, targetEntityId: monster.EntityId, cardInstanceId: Card.InstanceId,
                    afterValue: monster.CurrentHP,
                    detailCode: $"{slot};By=" + (Reviver != null ? Reviver.InstanceId.ToString() : "Effect")).Sequence;
                context.Events.PushCause(reviveSeq.Value);
            }
            try
            {
                MonsterEffects.ResetExtraActions(context, monster);
                context.MetaRevives++;
                context.Triggers.RaiseAllyRevived(context, monster);
                if (monster.Team == TeamType.Player) OfficialRelicEffects.NoteAllyRevive(context, monster);
            }
            finally
            {
                if (reviveSeq.HasValue) context.Events.PopCause(reviveSeq.Value);
            }
        }

        private void Fail(BattleContext context, int? cause, string reason)
        {
            if (!context.Events.HasActiveJu) return;
            context.Events.RecordEvent(cause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary,
                BattleEventKind.ReviveFailed, BattleEventSource.Revive, cause, cardInstanceId: Card?.InstanceId, detailCode: reason,
                resolutionReason: reason);
        }

        public override string ToString() => $"Revive {Card}";
    }

    /// <summary>
    /// 카드 사용 JU 하나의 희생 상태 (`RD-08` §5.4). 선택 순서의 대상, 실제 희생 수, 아군 희생 소환 칸 예약을 가진다.
    /// 예약은 이 카드 사용 JU에만 속하며 정착·비상 중단 때 남지 않는다 (`RD08-S13`).
    /// </summary>
    internal sealed class CardSacrificeSession
    {
        public RuntimeCard Card;
        /// <summary>이 카드가 소환할 몬스터. 스킬 카드면 null.</summary>
        public RuntimeMonster Summon;
        public readonly System.Collections.Generic.List<RuntimeMonster> Targets = new System.Collections.Generic.List<RuntimeMonster>();
        public int ActualCount;
        /// <summary>카드의 최소 희생 수 (`def.SacrificeMin ?? handler.SacrificeMin ?? 0`). 1 이상이면 필수 희생 (AMB-01, `RD08-S13`).</summary>
        public int SacrificeMin;
        /// <summary>이 세션이 소유한 아군 소환 예약 토큰 (FIX-QA-06 `PM-F01`). 예약 레코드의 Owner는 이 세션이다.</summary>
        public AllyReservationToken? Reservation;
        /// <summary>예약 종류: 몬스터 카드 <see cref="AllyReservationKind.SacrificeMonster"/>, 후열 교대 <see cref="AllyReservationKind.SacrificeSkillToken"/>.</summary>
        public AllyReservationKind ReservationKind;
        public SlotPosition? ReservedSlot => Reservation?.Slot;
        /// <summary>만석 경로: 첫 실제 희생으로 칸이 해제되면 그 칸을 예약한다 (`RD08-S13`·`S14`).</summary>
        public bool AwaitingReleasedSlot;
        public bool Closed;
    }

    /// <summary>
    /// 희생 Main (`RD-08` §5.4 ③-a·③-b, `RD08-S12`·`D01`·`D06`). 대상을 다시 검증하고 사망 확정(희생)을 한다.
    /// 대상이 이미 사망·이탈했으면 건너뜀 사건만 남긴다 (대체 대상·환불 없음). 공통 Crystal은 없다.
    /// </summary>
    public sealed class SacrificeAction : BattleAction
    {
        public RuntimeMonster Target;
        internal BattleEntityId? ExpectedEntityId;
        internal CardSacrificeSession Session;

        public override BattleActionType Type => BattleActionType.Sacrifice;

        public override void Execute(BattleContext context)
        {
            if (Target == null) return;
            int? cause = CauseEventSequence ?? context.Events.CurrentCauseSequence;
            string skip = SkipReason(context);
            if (skip != null)
            {
                if (context.Events.HasActiveJu)
                {
                    context.Events.RecordEvent(cause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary,
                        BattleEventKind.SacrificeSkipped, BattleEventSource.Sacrifice, cause,
                        targetEntityId: ExpectedEntityId ?? Target.EntityId, cardInstanceId: Session?.Card?.InstanceId,
                        detailCode: skip);
                }
                return;
            }

            int? deathCause = cause;
            if (context.Events.HasActiveJu)
            {
                var ev = context.Events.RecordEvent(cause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary,
                    BattleEventKind.Sacrificed, BattleEventSource.Sacrifice, cause,
                    targetEntityId: Target.EntityId, cardInstanceId: Session?.Card?.InstanceId,
                    detailCode: Target.SourceCard != null ? $"Card:{Target.SourceCard.InstanceId}" : "Token");
                deathCause = ev.Sequence;
            }
            if (Session != null) Session.ActualCount++;
            context.MetaSacrifices++;
            // RD08-D01: 희생은 사망이며 처치자는 비움. 중복 사망 확정 없이 DeathRecord를 생성한다.
            context.ConfirmDeath(Target, killer: null, causeEventSequence: deathCause, kind: DeathKind.Sacrifice);
        }

        /// <summary>③-a 대상 재검증: ①과 같은 유효성(RD08-S05·S06)에 같은 개체(전장 개체 ID)인지를 더한다.</summary>
        private string SkipReason(BattleContext context)
        {
            if (Target.IsDead || Target.DeathConfirmed) return "Dead";
            if (ExpectedEntityId.HasValue && (!Target.EntityId.HasValue || !Target.EntityId.Value.Equals(ExpectedEntityId.Value)))
                return "NoSlot";
            switch (context.ValidateSacrificeTarget(Target))
            {
                case SacrificeResult.Ok: return null;
                case SacrificeResult.TargetDead: return "Dead";
                case SacrificeResult.Soulbound: return "Soulbound";
                default: return "NoSlot";
            }
        }

        public override string ToString() => $"Sacrifice {Target?.UnitId}";
    }

    /// <summary>
    /// 희생 카드의 소환 Main (`RD-08` §5.4 ③-c, FIX-QA-06 `FIX-01`). 실행 직전에 전투 종료 → 예약 유무 → 실제 희생 최소 수량
    /// → 예약 칸 점유 → 예약 소유권을 차례로 다시 본다. 실패하면 소유 예약을 해제하고 실패 사건을 남기며(환불 없음),
    /// 카드는 정착 때 사용 후 이동을 한 번 한다 (`RD07` §8.1). 성공하면 예약을 소비하며 배치한다.
    /// </summary>
    internal sealed class SacrificeSummonAction : BattleAction
    {
        public CardSacrificeSession Session;
        public System.Action<BattleEntityId> OnPlaced;

        public override BattleActionType Type => BattleActionType.Summon;

        public override void Execute(BattleContext context)
        {
            int? cause = CauseEventSequence ?? context.Events.CurrentCauseSequence;
            var session = Session;
            if (session == null || session.Closed || session.Summon == null) return;
            var reservation = session.Reservation;
            string failure = null;
            if (context.IsBattleEnded || context.IsSessionClosed || !context.Ids.IsActive) failure = "BattleEnded";
            else if (!reservation.HasValue) failure = "NoReservedSlot";
            else if (session.SacrificeMin >= 1 && session.ActualCount < session.SacrificeMin) failure = "InsufficientActualSacrifice";
            else if (context.Field.At(TeamType.Player, reservation.Value.Slot) != null) failure = "ReservedSlotOccupied";
            else if (context.Field.CheckAllyPlacement(context, session.Summon, reservation.Value.Slot, reservation, session)
                     != AllyPlacementFailure.None) failure = "ReservationInvalid";
            if (failure != null)
            {
                session.AwaitingReleasedSlot = false;
                context.ReleaseSacrificeReservation(session, cause);
                context.CloseSacrificeSession(session);
                if (context.Events.HasActiveJu)
                    context.Events.RecordEvent(cause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary,
                        BattleEventKind.AllySummonFailed, BattleEventSource.Summon, cause,
                        cardInstanceId: session.Card?.InstanceId, detailCode: failure);
                return;
            }
            var slot = reservation.Value.Slot;
            session.Reservation = null;
            context.CloseSacrificeSession(session);
            // 소비 사건은 실제 예약 소비 시점에 기록한다 (EXEC-02 `PM-FIX-01`). 정상 경로 순서(소비 → 배치)는 같다.
            new SummonAction
            {
                Unit = session.Summon, Position = slot, Reservation = reservation, ReservationOwner = session,
                OnPlaced = OnPlaced, CauseEventSequence = cause,
                OnReservationConsumed = consumed =>
                {
                    if (context.Events.HasActiveJu)
                        context.Events.RecordEvent(cause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary,
                            BattleEventKind.AllySummonSlotConsumed, BattleEventSource.Summon, cause,
                            cardInstanceId: session.Card?.InstanceId, detailCode: consumed.ToString());
                }
            }.Execute(context);
        }

        public override string ToString() => $"SacrificeSummon {Session?.Summon?.UnitId}";
    }

    /// <summary>Wave 전환 때 토큰 제거 (`09` §6). 사망이 아니라서 묘지·트리거·보상이 없다.</summary>
    public sealed class RemoveTokenAction : BattleAction
    {
        public RuntimeMonster Token;

        public override BattleActionType Type => BattleActionType.Destroy;

        public override void Execute(BattleContext context)
        {
            context.Field.Remove(Token);
            context.RetireUnitAndReleaseSources(Token);
            context.Allies.Remove(Token);
        }

        public override string ToString() => $"RemoveToken {Token?.UnitId}";
    }
}
