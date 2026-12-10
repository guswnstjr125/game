namespace DarkLegion.Core
{
    /// <summary>전투 중 런 포기 요청 결과 (`RD-05` §13.6, RD05-L03~L10).</summary>
    public enum BattleAbandonStatus
    {
        /// <summary>접수·처리 완료. 전투 세션이 폐기됐다.</summary>
        Accepted = 0,
        /// <summary>허용 상태가 아니다 (판정·적 행동·화면 전환 등). 상태는 바뀌지 않는다 (RD05-L04).</summary>
        NotAllowedState = 1,
        /// <summary>같은 포기 요청의 중복 또는 이미 포기된 전투 (RD05-L05).</summary>
        AlreadyAbandoned = 2,
        /// <summary>이미 정상 종료(승패 확정)된 전투. 정상 종료 인계와 포기는 배타다 (RD05-L06).</summary>
        AlreadyEnded = 3,
        /// <summary>비상 중단된 전투. 재시도·타이틀 복귀만 가능하다 (RD05-L04).</summary>
        EmergencyStopped = 4,
        /// <summary>이미 닫힌 세션의 요청 (이전 수명의 콜백 등, RD-02 §8).</summary>
        SessionClosed = 5,
        /// <summary>런이 진행 중이 아니라 포기 결과를 기록할 수 없다 (RunBattle.Forfeit 전용).</summary>
        RunNotInProgress = 6
    }

    public sealed partial class BattleContext
    {
        /// <summary>사용자가 전투를 포기해 세션이 폐기됐는지. 정상 승패(<see cref="Outcome"/>)와 별개다 (RD05-L07).</summary>
        public bool IsAbandoned { get; private set; }

        /// <summary>
        /// 전투 중 런 포기 처리 (`RD-05` §13.6). 런 결과 기록 없이 세션만 폐기되지 않도록 외부 진입점은 <c>RunBattle.Forfeit</c> 하나다.
        /// 플레이어 행동 가능·사전 선택·중간 선택 대기의 안정 상태에서만 받는다.
        /// 포기는 JU가 아니다: 사건·난수·실행 예산을 쓰지 않고, 정착한 JU의 결과를 되돌리지 않으며, <c>BattleEnded</c>로 정착하지 않는다.
        /// RD05-L06 순서: ① 입력 영구 차단·수명 종료 → ② 선택 요청 폐기 → ③ 런 결과 기록 → ④ 구독 해제·세션 폐기.
        /// 각 단계는 한 번만 실행된다.
        /// </summary>
        internal BattleAbandonStatus Abandon(System.Action recordRunResult)
        {
            if (recordRunResult == null) throw new System.ArgumentNullException(nameof(recordRunResult));
            if (IsAbandoned) return BattleAbandonStatus.AlreadyAbandoned;
            if (IsSessionClosed) return BattleAbandonStatus.SessionClosed;
            if (Queue.EmergencyStopped || Outcome == BattleOutcome.EmergencyStopped) return BattleAbandonStatus.EmergencyStopped;
            if (Outcome != BattleOutcome.None || State == BattleState.End) return BattleAbandonStatus.AlreadyEnded;
            bool stable = !Events.HasActiveJu && !Queue.IsProcessing && !Queue.HasPendingActions
                && !IsReadOnlyCallback && !IsDeliveringEvents && !_submittingChoice && !_validatingChoice;
            bool allowedState = State == BattleState.PlayerPhase
                || State == BattleState.WaitingReplace || State == BattleState.WaitingDiscard;
            if (!stable || !allowedState) return BattleAbandonStatus.NotAllowedState;

            IsAbandoned = true;       // ① 이후 모든 입력·콜백은 거부된다
            ClearPendingChoices();    // ② 효과 취소·환불·JU 롤백이 아니다
            PendingDiscards = 0;
            recordRunResult();        // ③
            CloseSession();           // ④ 구독·워처·세션 ID 수명 정리 (Outcome·Events는 보존)
            return BattleAbandonStatus.Accepted;
        }
    }
}
