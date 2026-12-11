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

    /// <summary>예약한 칸에 유닛을 놓는다 (`06` §8 SummonAction, `09` §2).</summary>
    public sealed class SummonAction : BattleAction
    {
        public RuntimeUnit Unit;
        public SlotPosition Position;
        internal System.Action<BattleEntityId> OnPlaced;

        public override BattleActionType Type => BattleActionType.Summon;

        public override void Execute(BattleContext context)
        {
            context.Field.Put((int)Position, Unit, context);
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
                OnPlaced?.Invoke(Unit.EntityId.Value);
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
        public SlotPosition? ReservedSlot;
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
    /// 희생 카드의 소환 Main (`RD-08` §5.4 ③-c). 예약 칸이 있으면 소비하며 배치하고, 없으면 실패 사건을 남긴다.
    /// 실패한 카드는 정착 때 사용 후 이동을 한 번 한다 (`RD07` §8.1).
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
            if (!session.ReservedSlot.HasValue)
            {
                session.AwaitingReleasedSlot = false;
                context.CloseSacrificeSession(session);
                if (context.Events.HasActiveJu)
                    context.Events.RecordEvent(cause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary,
                        BattleEventKind.AllySummonFailed, BattleEventSource.Summon, cause,
                        cardInstanceId: session.Card?.InstanceId, detailCode: "NoReservedSlot");
                return;
            }
            var slot = session.ReservedSlot.Value;
            session.ReservedSlot = null;
            context.CloseSacrificeSession(session);
            if (context.Events.HasActiveJu)
                context.Events.RecordEvent(cause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary,
                    BattleEventKind.AllySummonSlotConsumed, BattleEventSource.Summon, cause,
                    cardInstanceId: session.Card?.InstanceId, detailCode: slot.ToString());
            new SummonAction { Unit = session.Summon, Position = slot, OnPlaced = OnPlaced, CauseEventSequence = cause }.Execute(context);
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
            context.Ids.RetireUnit(Token);
            context.Allies.Remove(Token);
        }

        public override string ToString() => $"RemoveToken {Token?.UnitId}";
    }
}
