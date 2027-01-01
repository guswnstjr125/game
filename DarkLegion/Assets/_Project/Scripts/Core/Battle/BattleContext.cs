using System.Linq;
namespace DarkLegion.Core
{
    public enum BattleState
    {
        Idle = 0,
        PlayerPhase = 1,
        /// <summary>손패에서 버릴 카드 선택 대기 (기회 포착, D-63).</summary>
        WaitingDiscard = 3,
        Resolving = 5,
        EnemyPhase = 6,
        TurnEnd = 7,
        End = 8
    }

    public enum BattleOutcome
    {
        None = 0,
        Victory = 1,
        Defeat = 2,
        /// <summary>실행 예산·큐·깊이 한도 또는 내부 오류로 중단. 정상 승패가 아니다 (`RD-01` D-91, `RD-05` §15).</summary>
        EmergencyStopped = 3
    }

    /// <summary>
    /// 전투 하나의 런타임 상태 진입점 (`06` §14). 유닛·카드·트리거는 이후 이슈(#37·#38·#40)에서 붙인다.
    /// </summary>
    public sealed partial class BattleContext
    {
        public BattleRandom Random { get; }
        public QueueProcessor Queue { get; }
        /// <summary>전투 세션 범위의 개체·전투 생성 카드 ID 레지스트리 (`RD-02` §8, `RD-03` §4, `RD-04` §4.3).</summary>
        public BattleIdRegistry Ids { get; private set; }
        public BattleSessionId SessionId => Ids.SessionId;
        /// <summary>판정 사건 목록 헤더에 기록하는 데이터 버전 식별값 (`RD-01` §4.3).</summary>
        public string DataVersion { get; set; } = "DATA-V1";
        /// <summary>JU ID·사건 순번·원인/근원 사슬·RNG 소비 기록기 (`RD-01` §4, `IMP-071`).</summary>
        public JudgmentRecorder Events { get; private set; }
        /// <summary>정착된 불변 사건 목록의 읽기 전용 수신부 (`RD-01` `RD01-E11·E12`).</summary>
        public IBattleEventSink EventSink
        {
            get => Events.Sink;
            set => Events.Sink = value;
        }
        /// <summary>비침습적 측정 관측자 (IMP-063 §6.4). 기본 null이며 제품 동작·RNG·저장 DTO를 변경하지 않는다.</summary>
        public IBattleMeasurementObserver MeasurementObserver
        {
            get => _measurementObserver;
            set
            {
                _measurementObserver = value;
                Ids.UnitRegistered = value == null ? (System.Action<RuntimeUnit>)null : BeginMeasuring;
                Events.EventRecorded = value == null ? (System.Action<BattleEventRecord>)null : e => _measurementObserver?.OnEventRecorded(e, Turn);
                foreach (var unit in Allies) BindMeasurement(unit);
                foreach (var unit in Enemies) BindMeasurement(unit);
                if (Player != null) BindMeasurement(Player);
            }
        }
        private IBattleMeasurementObserver _measurementObserver;

        private void BindMeasurement(RuntimeUnit unit)
        {
            if (_measurementObserver == null) unit.MeasurementContext = null;
            else if (unit.EntityId.HasValue) BeginMeasuring(unit);
        }

        /// <summary>이 개체의 상태 전이를 관측자에게 알리기 시작한다. 새 개체 ID를 받으면 다시 부른다. 게임 상태는 바꾸지 않는다.</summary>
        private void BeginMeasuring(RuntimeUnit unit)
        {
            if (_measurementObserver == null || unit == null || !unit.EntityId.HasValue) return;
            unit.MeasurementContext = this;
            NotifyStateChange(unit, BattleStateChangeKind.UnitObserved, null, 0, unit.CurrentHP, "Observed");
        }

        /// <summary>실행 중인 효과의 측정용 원천. 관측자 전달에만 쓰고 규칙·사건·난수는 읽지 않는다 (IMP-063 EXEC-03 PM-F01).</summary>
        internal BattleMeasurementSource CurrentMeasurementSource { get; set; }

        internal void NotifyStateChange(RuntimeUnit unit, BattleStateChangeKind kind, StatusType? status, int before, int after, string reason,
            int bonusAmount = 0, BattleMeasurementSource bonusSource = default(BattleMeasurementSource))
        {
            var observer = _measurementObserver;
            if (observer == null || unit == null || !unit.EntityId.HasValue) return;
            observer.OnStateChanged(new BattleStateChange(
                Turn, kind, unit.EntityId.Value.Sequence, unit.DataId, unit is RuntimePlayer, unit is RuntimeEnemy,
                status, before, after, unit.Statuses.NormalShield, unit.Statuses.EnemyPhaseShield, reason,
                CurrentMeasurementSource, bonusAmount, bonusSource));
        }

        /// <summary>피해의 측정용 원천: 함정 → 피해를 낸 개체 → 실행 중인 효과 순으로 정한다.</summary>
        internal BattleMeasurementSource MeasuredDamageSource(RuntimeUnit source, BattleEventSource? eventSource, string attributionCardId)
        {
            if (eventSource == BattleEventSource.Trap)
                return new BattleMeasurementSource(BattleMeasurementSourceKind.TrapCard, attributionCardId ?? CurrentMeasurementSource.SourceId);
            var unit = BattleMeasurementSource.OfUnit(source);
            return unit.IsKnown ? unit : CurrentMeasurementSource;
        }
        internal bool IsDeliveringEvents => Events != null && Events.IsDeliveringToSink;
        internal bool IsReadOnlyCallback => IsDeliveringEvents || IsValidatingChoice;
        public BattleState State { get; set; } = BattleState.Idle;
        public BattleOutcome Outcome { get; private set; } = BattleOutcome.None;
        /// <summary>전투가 정상 종료 또는 비상 중단 상태인지 (`IMP-009`, `RD-02` §4).</summary>
        public bool IsBattleEnded => Outcome != BattleOutcome.None || Queue.EmergencyStopped;
        /// <summary>전투 세션이 닫혀 추가 실행과 참조가 영구 차단되었는지 (`IMP-009`, `RD-02` §8).</summary>
        public bool IsSessionClosed => _sessionClosed || !Ids.IsActive;
        /// <summary>활성 JU·큐 처리·대기 행동·읽기 전용 콜백이 없는 안정 경계인지 (`IMP-009`, `RD-05` §3·§11).</summary>
        public bool IsStableBoundary => !Events.HasActiveJu && !Queue.IsProcessing && !Queue.HasPendingActions && !IsReadOnlyCallback;
        /// <summary>정상 승패 정산이 Finish에 한 번 적용됐는지. 비상 중단은 정산하지 않으므로 켜지지 않는다 (`RD-01` §6.3).</summary>
        internal bool RunSettlementApplied { get; set; }
        private bool _sessionClosed;
        private bool _inJudgmentSettlement;

        /// <summary>
        /// 현재 라운드 번호 r. 플레이어 턴 시작(<see cref="BeginTurn"/>)에서만 1 증가한다 (`RD05-R12`).
        /// 전투 시작 배치 구간은 0이다.
        /// </summary>
        public int Turn { get; private set; }
        /// <summary><see cref="Turn"/>과 같다. RD-05 라운드 번호 별칭 (IMP-011).</summary>
        public int Round => Turn;

        private RuntimePlayer _player;

        /// <summary>플레이어. 넣을 때 덱의 드로우 알림을 구독하고 전투 세션에 등록한다 (드로우 시 저주, D-75).</summary>
        public RuntimePlayer Player
        {
            get => _player;
            set
            {
                if (_player?.Deck != null)
                {
                    _player.Deck.DrawResolved -= ResolveDraw;
                    _player.Deck.HandOverflow -= RecordHandOverflow;
                    _player.Deck.EchoUseFinished -= ReserveEcho;
                    _player.Deck.TemporaryCardRemoved -= RecordTemporaryCardRemoval;
                    _player.Deck.KeywordCardMoved -= RecordKeywordMove;
                    _player.Deck.DeathMarkCleared -= RecordDeathMarkRemoved;
                }
                _player = value;
                if (_player != null)
                {
                    if (_player.Deck != null)
                    {
                        _player.Deck.DrawResolved += ResolveDraw;
                        _player.Deck.HandOverflow += RecordHandOverflow;
                        _player.Deck.EchoUseFinished += ReserveEcho;
                        _player.Deck.TemporaryCardRemoved += RecordTemporaryCardRemoval;
                        _player.Deck.KeywordCardMoved += RecordKeywordMove;
                        _player.Deck.DeathMarkCleared += RecordDeathMarkRemoved;
                    }
                    Ids.RegisterUnit(_player, BattleEntityOrigin.Player);
                }
            }
        }

        internal void AttachIdRegistry(BattleIdRegistry registry)
        {
            Ids = registry ?? throw new System.ArgumentNullException(nameof(registry));
            if (_measurementObserver != null) Ids.UnitRegistered = BeginMeasuring;
            Events.RebindSession(Ids.SessionId);
            if (_player != null)
            {
                Ids.RegisterUnit(_player, BattleEntityOrigin.Player);
            }
        }

        /// <summary>
        /// 공식 JU 경계 안에서 행동을 실행하고 큐를 정착시킨 뒤 불변 <see cref="JudgmentEventBatch"/>를 반환한다 (`RD-01` §4.2~§4.3).
        /// 종료된 세션이나 읽기 전용 사건 수신부 전달 중 재진입은 거부하며, Core 자체 예외는 숨기지 않고 그대로 전파한다.
        /// </summary>
        public JudgmentEventBatch ExecuteJudgment(JudgmentInputRecord input, System.Action<BattleContext> execute)
            => ExecuteJudgment(input, execute, JudgmentInputKind.System);

        public JudgmentEventBatch ExecuteJudgment(JudgmentInputRecord input, System.Action<BattleContext> execute, JudgmentInputKind kind)
        {
            if (_submittingChoice) throw new System.InvalidOperationException("cannot execute another judgment during choice submission");
            return ExecuteJudgmentCore(input, execute, kind);
        }

        private JudgmentEventBatch ExecuteJudgmentCore(JudgmentInputRecord input, System.Action<BattleContext> execute, JudgmentInputKind kind)
        {
            if (execute == null) throw new System.ArgumentNullException(nameof(execute));
            if (IsReadOnlyCallback) throw new System.InvalidOperationException("cannot start a new judgment unit during read-only callback");
            if (IsSessionClosed || IsAbandoned) throw new System.InvalidOperationException($"battle session {SessionId} has ended");
            if (IsBattleEnded)
                throw new System.InvalidOperationException($"battle session {SessionId} has already ended with outcome {(Queue.EmergencyStopped ? BattleOutcome.EmergencyStopped : Outcome)}");

            if (_choice != null) throw new System.InvalidOperationException("an active choice must be submitted before starting a judgment");
            ClearActiveJuDeathRecords();
            var judgment = Events.BeginJudgment(input, DataVersion);
            int previousRoundEnd = _roundEndedOnTurn;
            bool hadCombatants = Player != null && (HasAnyEnemyRecord() || HasPendingEnemies);
            _choiceEnabledJudgment = kind == JudgmentInputKind.Player ? judgment : (JudgmentUnitId?)null;
            try
            {
                if (!ChoiceEmergencyStopped)
                {
                    execute(this);
                    Queue.Process();
                    if (!Queue.EmergencyStopped && _pendingChoice == null && !VerifyReinforcementInvariants(out var failure))
                        Queue.EmergencyCleanup(failure);
                    // FIX-QA-06 `PM-F06`: 일반 JU와 SubmitChoice 재개가 공유하는 정상 정착 경계 (비상 중단·선택 대기 제외).
                    // ① 정착 전 무결성 검사 → ② 기존 희생 세션 정착 → ③ 정착 후 잔존 예약·대기 검사. 위반은 비상 중단이다.
                    if (!Queue.EmergencyStopped && _pendingChoice == null)
                    {
                        if (!Field.VerifyAllyFieldInvariants(this, settled: false, out var allyFailure))
                        {
                            Queue.EmergencyCleanup(allyFailure);
                        }
                        else
                        {
                            SettleSacrificeSession();
                            if (!Field.VerifyAllyFieldInvariants(this, settled: true, out allyFailure))
                                Queue.EmergencyCleanup(allyFailure);
                        }
                    }
                    bool playerDeadOrZero = Player != null && (Player.IsDead || Player.CurrentHP <= 0);
                    bool hasCombatContext = hadCombatants || (Player != null && HasAnyEnemyRecord());
                    if (ChoiceEmergencyStopped || playerDeadOrZero || (hasCombatContext && !Queue.HasPendingActions))
                    {
                        _inJudgmentSettlement = true;
                        try
                        {
                            EvaluateOutcome();
                        }
                        finally
                        {
                            _inJudgmentSettlement = false;
                        }
                    }
                    if (_roundEndedOnTurn != previousRoundEnd) AdvanceWaveIfReady();
                }
            }
            catch
            {
                _pendingChoice = null;
                // RD08-S13: 실패한 JU의 희생 소환 예약은 남기지 않는다 (강제 소환·정착 없음).
                DiscardSacrificeSessionOnEmergency();
                ClearActiveJuDeathRecords();
                Events.AbortActiveJudgmentOnCoreError();
                throw;
            }

            finally
            {
                _choiceEnabledJudgment = null;
            }

            var resultCode = DetermineJudgmentResultCode();
            if (resultCode == JudgmentResultCode.AwaitChoice)
            {
                var id = new BattleChoiceId(SessionId, checked(++_choiceSequence));
                _choice = _pendingChoice(id);
            }
            else if (resultCode != JudgmentResultCode.EmergencyStopped && !IsAbandoned)
            {
                Player?.Deck?.FinishUses();
            }
            _pendingChoice = null;
            // RD05-X13 / T5-77: 사망 기록과 DeathEventSequence의 수명은 이 JU가 끝날 때까지다.
            ClearActiveJuDeathRecords();
            return Events.SettleJudgment(resultCode);
        }

        private JudgmentResultCode DetermineJudgmentResultCode()
        {
            if (ChoiceEmergencyStopped) return JudgmentResultCode.EmergencyStopped;
            if (Outcome == BattleOutcome.Defeat) return JudgmentResultCode.BattleEndedDefeat;
            if (Outcome == BattleOutcome.Victory) return JudgmentResultCode.BattleEndedVictory;
            if (_pendingChoice != null && !ChoiceBattleEnded) return JudgmentResultCode.AwaitChoice;
            return JudgmentResultCode.Ok;
        }

        private void ResolveDraw(int requested, System.Collections.Generic.IReadOnlyList<RuntimeDeck.DrawStep> steps)
        {
            if (IsReadOnlyCallback) return;
            if (!Events.HasActiveJu)
            {
                foreach (var step in steps)
                    if (step.EnteredHand) CurseEffects.OnDrawn(this, step.Card);
                return;
            }
            int? cause = Events.CurrentCauseSequence;
            var source = CurrentOrigin?.Source ?? BattleEventSource.System;
            var drawnIds = steps.Where(step => step.Card != null).Select(step => step.Card.InstanceId).ToArray();
            var draw = Events.RecordEvent(cause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary,
                BattleEventKind.CardsDrawn, source, cause, cardInstanceId: CurrentOrigin?.CardInstanceId,
                deltaValue: requested, afterValue: drawnIds.Length, detailCode: string.Join(",", drawnIds));
            var handEntries = new System.Collections.Generic.List<(RuntimeCard Card, int Sequence)>();
            foreach (var step in steps)
            {
                if (step.RecycledOrder != null)
                {
                    Events.RecordEvent(BattleEventStage.Derived, BattleEventKind.DeckRecycled, source, draw.Sequence,
                        afterValue: step.RecycledOrder.Length, detailCode: string.Join(",", step.RecycledOrder));
                }
                else
                {
                    var move = Events.RecordEvent(BattleEventStage.Derived, BattleEventKind.CardMoved, source, draw.Sequence,
                        cardInstanceId: step.Card.InstanceId, detailCode: step.EnteredHand ? "DrawPile>Hand" : "DrawPile>DiscardPile",
                        resolutionReason: step.EnteredHand ? "Draw" : "HandOverflow");
                    if (step.EnteredHand)
                        handEntries.Add((step.Card, move.Sequence));
                    else
                        Events.RecordEvent(BattleEventStage.Derived, BattleEventKind.HandOverflow, source, move.Sequence,
                            cardInstanceId: step.Card.InstanceId, detailCode: "DrawPile>DiscardPile");
                }
            }
            // 등록 한도로 비상 중단되더라도 이미 일어난 드로우 이동은 모두 먼저 기록한다.
            foreach (var entry in handEntries)
            {
                Events.PushCause(entry.Sequence);
                try
                {
                    CurseEffects.OnDrawn(this, entry.Card);
                }
                finally
                {
                    Events.PopCause(entry.Sequence);
                }
            }
        }

        private void RecordHandOverflow(RuntimeCard card, CardZone? from)
        {
            if (!Events.HasActiveJu || IsReadOnlyCallback) return;
            int? cause = Events.CurrentCauseSequence;
            Events.RecordEvent(cause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary,
                BattleEventKind.HandOverflow, CurrentOrigin?.Source ?? BattleEventSource.System, cause,
                cardInstanceId: card.InstanceId, detailCode: $"{from?.ToString() ?? "Created"}>{card.Zone}");
        }

        private readonly System.Collections.Generic.Queue<(CardDefinition Definition, int OriginalId, int Round)> _echoReservations
            = new System.Collections.Generic.Queue<(CardDefinition, int, int)>();

        private void ReserveEcho(RuntimeCard original)
        {
            var definition = Cards?.Get(original.CardId);
            if (definition == null) return;
            int round = checked(Turn + 1);
            _echoReservations.Enqueue((definition, original.InstanceId, round));
            RecordKeywordEvent(BattleEventKind.EchoReserved, original, original.CardId,
                afterValue: round, causeSequence: GetKeywordUseCause(original));
        }

        internal bool IsApplyingCardUse { get; set; }
        private JudgmentUnitId? _cardUseJudgment;
        internal bool HasCardUseInActiveJudgment => Events.HasActiveJu && _cardUseJudgment.Equals(Events.ActiveJuId);

        internal void RecordCardUse(RuntimeCard card, int cost, RuntimeUnit target, SlotPosition? slot, BattleEventSource source)
        {
            if (!Events.HasActiveJu) return;
            _cardUseJudgment = Events.ActiveJuId;
            card.KeywordUseSequence = Events.RecordEvent(BattleEventStage.Primary, BattleEventKind.CardUsed,
                source, actorEntityId: Player.EntityId, targetEntityId: target?.EntityId,
                cardInstanceId: card.InstanceId, deltaValue: cost, detailCode: card.CardId,
                resolutionReason: slot?.ToString()).Sequence;
        }

        private int? GetKeywordUseCause(RuntimeCard card)
        {
            int? use = card.KeywordUseSequence;
            return use.HasValue && Events.ContainsEventInActiveJu(use.Value) ? use : Events.ActiveInputEventSequence;
        }

        internal void RecordKeywordMove(RuntimeCard card, CardZone from, string reason)
        {
            RecordKeywordEvent(BattleEventKind.CardMoved, card, $"{from}>{card.Zone}", reason,
                causeSequence: reason == "Use" ? GetKeywordUseCause(card) : null);
        }

        internal void RecordCardCost(RuntimeCard card, int before, int after)
        {
            RecordKeywordEvent(BattleEventKind.CrystalChanged, card, "Spend", "CardUse",
                afterValue: after, deltaValue: after - before);
        }

        internal void ExecuteEchoReservations()
        {
            var deck = Player.Deck;
            while (_echoReservations.Count > 0 && _echoReservations.Peek().Round <= Turn)
            {
                var reservation = _echoReservations.Dequeue();
                var copy = reservation.Definition.CreateCard(deck.NextInstanceId());
                copy.HasEcho = false;
                copy.EchoOriginalInstanceId = reservation.OriginalId;
                copy.BattleCardId = Ids.IssueBattleCard(copy.StaticCardId, copy.InstanceId);
                var destination = deck.HasHandSpace ? CardZone.Hand : CardZone.Removed;
                var executed = RecordKeywordEvent(BattleEventKind.EchoExecuted, copy,
                    $"{reservation.OriginalId}>{copy.InstanceId}", destination == CardZone.Hand ? null : "HandOverflow");
                if (executed != null) Events.PushCause(executed.Sequence);
                try
                {
                    var created = RecordKeywordEvent(BattleEventKind.CardCreated, copy,
                        $"Temporary:{copy.CardId}:{reservation.OriginalId}>{destination}");
                    if (created != null) Events.PushCause(created.Sequence);
                    try
                    {
                        deck.AddToHand(copy);
                    }
                    finally
                    {
                        if (created != null) Events.PopCause(created.Sequence);
                    }
                }
                finally
                {
                    if (executed != null) Events.PopCause(executed.Sequence);
                }
            }
        }

        private void RecordTemporaryCardRemoval(RuntimeCard card, string reason)
        {
            if (card.BattleCardId.HasValue) Ids.RetireBattleCard(card.BattleCardId.Value);
            RecordKeywordEvent(BattleEventKind.CardRemoved, card, card.CardId, reason,
                causeSequence: reason == "Use" ? GetKeywordUseCause(card) : null);
        }

        private BattleEventRecord RecordKeywordEvent(BattleEventKind kind, RuntimeCard card,
            string detail, string reason = null, int? afterValue = null, int? causeSequence = null, int? deltaValue = null)
        {
            if (!Events.HasActiveJu || IsReadOnlyCallback) return null;
            int? cause = causeSequence ?? Events.CurrentCauseSequence ?? Events.ActiveInputEventSequence;
            return Events.RecordEvent(cause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary,
                kind, CurrentOrigin?.Source ?? BattleEventSource.System, cause,
                cardInstanceId: card.InstanceId, afterValue: afterValue, deltaValue: deltaValue, detailCode: detail, resolutionReason: reason);
        }

        /// <summary>1층 노드 1 희생 안내 전투 (D-32). 화면이 안내 3단계를 띄울지 판단한다 (#46).</summary>
        public bool IsTutorial { get; set; }
        public int MetaSacrifices { get; internal set; }
        internal int PendingDeathCrownDamage { get; set; }
        public int MetaExecuteKills { get; internal set; }
        public int MetaBurnDamage { get; internal set; }
        public int MetaPoisonDamage { get; internal set; }
        /// <summary>플레이어 HP가 실제로 줄어든 양. 보호막으로 막힌 양과 순 HP 변화는 빠진다.</summary>
        public int MetaPlayerDirectDamage { get; internal set; }
        /// <summary>플레이어 Burn 틱으로 잃은 HP 중 타락한 성배 스택을 넘지 않는 양 (D-90). 적 화상 틱은 넣지 않는다.</summary>
        public int MetaChaliceTickDamage { get; internal set; }
        /// <summary>플레이어에게 적용된 회복. 최대 HP를 넘긴 양은 여기 넣지 않는다.</summary>
        public int MetaPlayerHeal { get; internal set; }
        /// <summary>회복 요청 중 최대 HP 때문에 적용되지 않은 양. 회복 불가·사망은 세지 않는다.</summary>
        public int MetaPlayerOverheal { get; internal set; }
        /// <summary>전장에 놓인 토큰 수. 소환 카드를 낸 횟수와 다르다.</summary>
        public int MetaTokenSummons { get; internal set; }
        /// <summary>아군 부활에 성공한 횟수.</summary>
        public int MetaRevives { get; internal set; }
        /// <summary>대천사 자동 부활을 쓴 원본 카드 인스턴스 ID (전투 수명, RD-08 §12.2).</summary>
        internal System.Collections.Generic.HashSet<int> ArchangelRevivalUsedCards { get; } = new System.Collections.Generic.HashSet<int>();
        /// <summary>플레이어 편이 적에게 준 피해 중 카드에 귀속하지 않은 양.</summary>
        public int MetaUnattributedDamage { get; internal set; }
        /// <summary>카드가 직접 넣은 적 HP 피해. 키는 카드 ID.</summary>
        public System.Collections.Generic.Dictionary<string, int> MetaCardDamage { get; } = new System.Collections.Generic.Dictionary<string, int>();
        public int MetaNonSacrificeAllyDeaths { get; internal set; }
        public bool MetaBossKilledOnFirstTurn { get; internal set; }
        public int MetaCardsPlayed { get; private set; }
        public int MetaZeroCostCardsPlayed { get; private set; }
        public System.Collections.Generic.Dictionary<string, bool> RelicUsedThisRun { get; } = new System.Collections.Generic.Dictionary<string, bool>();

        internal void RecordCardPlayed(int cost)
        {
            MetaCardsPlayed++;
            if (cost == 0) MetaZeroCostCardsPlayed++;
            OfficialRelicEffects.OnCardPlayed(this, cost);
        }

        internal bool TryNegatePlayerStatus(RuntimeUnit owner, StatusType type)
        {
            if (owner != Player || !Relics.Contains("REL_FORBIDDEN_CANDLE")
                || type == StatusType.Shield || type == StatusType.Taunt
                || RelicUsedThisRun.TryGetValue("REL_FORBIDDEN_CANDLE", out bool used) && used) return false;
            RelicUsedThisRun["REL_FORBIDDEN_CANDLE"] = true;
            return true;
        }

        internal bool IsAbyssHeartEmpowered(RuntimeUnit source) => source is RuntimeMonster
            && Relics.Contains("REL_ABYSS_HEART") && Player != null && Player.CurrentHP * 2 <= Player.MaxHP.FinalValue;

        /// <summary>이 전투의 유물 (런에서 가져온다, `24` §1). 동작은 RelicEffects.Attach가 붙인다.</summary>
        public System.Collections.Generic.List<string> Relics { get; } = new System.Collections.Generic.List<string>();
        /// <summary>이 전투의 공식 유물 발동 한도. 전투가 끝나면 비운다.</summary>
        internal OfficialRelicState OfficialRelics;
        private readonly System.Collections.Generic.HashSet<string> _officialTopCardIds =
            new System.Collections.Generic.HashSet<string>(System.StringComparer.Ordinal);

        /// <summary>공식 PoolDef(POOL.TOP.*) 기반 TOP 카드 ID 집합을 전투 세션에 등록한다 (PD-REV-05, D-116).</summary>
        internal void SetOfficialTopCardIds(System.Collections.Generic.IEnumerable<string> cardIds)
        {
            _officialTopCardIds.Clear();
            if (cardIds == null) return;
            foreach (string id in cardIds)
            {
                if (!string.IsNullOrWhiteSpace(id)) _officialTopCardIds.Add(id);
            }
        }

        /// <summary>공식 `POOL.TOP.*` 소속 카드 정의인지. `_TP` 문자열이 아니라 등록된 TOP 풀로만 판정한다 (D-116).</summary>
        public bool IsTopCard(string cardId) => !string.IsNullOrWhiteSpace(cardId) && _officialTopCardIds.Contains(cardId);

        /// <summary>카드 개체가 공식 `POOL.TOP.*` 소속인지 (전투 중 형태 변환·진화 뒤에도 원본 TOP 자격을 유지한다).</summary>
        public bool IsTopCard(RuntimeCard card) => card != null && (IsTopCard(card.CardId) || IsTopCard(card.OriginalCardId));

        /// <summary>이 전투 노드의 유형 (`RD-10` D01 출처 검증). 일반 전투에서는 신규 층 디버프 부여가 금지된다.</summary>
        public NodeKind BattleNodeKind { get; set; } = NodeKind.Battle;
        /// <summary>이 전투가 속한 층 번호.</summary>
        public int BattleFloor { get; set; } = 1;
        /// <summary>이 전투가 속한 노드 ID.</summary>
        public string BattleNodeId { get; set; } = "F1-N1";
        /// <summary>이번 전투에 활성 적용 중인 런 노드 버프 사본 참조 (`RD-10` B02·B04).</summary>
        public System.Collections.Generic.IReadOnlyList<RunNodeBuff> ActiveBattleNodeBuffs => _activeBattleNodeBuffs;
        /// <summary>이번 전투에 활성 적용 중인 확정 층 디버프 참조 (`RD-10` D01~D03).</summary>
        public System.Collections.Generic.IReadOnlyList<RunFloorDebuff> ActiveBattleFloorDebuffs => _activeBattleFloorDebuffs;
        /// <summary>정예·보스 전투 중 발생해 정상 정산을 기다리는 층 디버프 후보 (`RD-10` D02·D03).</summary>
        public System.Collections.Generic.IReadOnlyList<PendingFloorDebuffCandidate> PendingFloorDebuffCandidates => _pendingFloorDebuffCandidates;
        /// <summary>전투 한정 보스 전용 디버프 (`RD-10` §8, T10-29).</summary>
        public System.Collections.Generic.IReadOnlyList<BossBattleDebuff> ActiveBossDebuffs => _activeBossDebuffs;

        private readonly System.Collections.Generic.List<RunNodeBuff> _activeBattleNodeBuffs =
            new System.Collections.Generic.List<RunNodeBuff>();
        private readonly System.Collections.Generic.List<RunFloorDebuff> _activeBattleFloorDebuffs =
            new System.Collections.Generic.List<RunFloorDebuff>();
        private readonly System.Collections.Generic.List<PendingFloorDebuffCandidate> _pendingFloorDebuffCandidates =
            new System.Collections.Generic.List<PendingFloorDebuffCandidate>();
        private readonly System.Collections.Generic.HashSet<string> _processedFloorDebuffCauseIds =
            new System.Collections.Generic.HashSet<string>(System.StringComparer.Ordinal);
        private readonly System.Collections.Generic.List<BossBattleDebuff> _activeBossDebuffs =
            new System.Collections.Generic.List<BossBattleDebuff>();
        private int _nextBossDebuffSequence = 1;
        private bool _battleStartPersistentEffectsApplied;
        private bool _firstTurnCrystalNodeBuffsApplied;

        /// <summary>런의 현재 활성 노드 버프(획득 노드 제외)와 현재 층 확정 디버프를 전투 세션에 연결한다 (`RD-10` B02·B04·D01).</summary>
        public void AttachRunPersistentEffects(RunState run)
        {
            _activeBattleNodeBuffs.Clear();
            _activeBattleFloorDebuffs.Clear();
            if (run == null) return;
            BattleFloor = run.Floor;
            BattleNodeId = run.CurrentNodeId;
            foreach (var buff in run.NodeBuffs
                .Where(b => b.IsActiveAtNode(BattleNodeId))
                .OrderBy(b => b.DefinitionId, System.StringComparer.Ordinal)
                .ThenBy(b => b.AcquisitionOrder))
            {
                _activeBattleNodeBuffs.Add(buff);
            }
            foreach (var debuff in run.FloorDebuffs
                .Where(d => d.Floor == BattleFloor)
                .OrderBy(d => d.InstanceSequence))
            {
                _activeBattleFloorDebuffs.Add(debuff);
            }
        }

        /// <summary>전투 세션에서 특정 노드 버프 인스턴스의 기여분만 제거한다 (`RD-10` B03 효과 출처 독립성).</summary>
        public bool RemoveBattleNodeBuff(RunInstanceId instanceId)
        {
            int idx = _activeBattleNodeBuffs.FindIndex(b => b.InstanceId.Equals(instanceId));
            if (idx < 0) return false;
            _activeBattleNodeBuffs.RemoveAt(idx);
            return true;
        }

        /// <summary>
        /// 정예·보스 전투 중 층 디버프를 부여한다 (`RD-10` D01~D03, T10-16~18).
        /// 일반 전투에서는 거부하며, 확정·미정산 중복 정의 및 동일 원인 ID는 무시한다.
        /// </summary>
        public FloorDebuffAcquireResult TryInflictFloorDebuff(
            string definitionId,
            string causeId,
            FloorDebuffEffectKind effectKind = FloorDebuffEffectKind.BattleStartPlayerVulnerable,
            int value = 1,
            bool purifiable = true) =>
            TryInflictFloorDebuff(definitionId, causeId, effectKind, value, purifiable, applyImmediately: true);

        internal FloorDebuffAcquireResult TryInflictFloorDebuff(string definitionId, string causeId,
            FloorDebuffEffectKind effectKind, int value, bool purifiable, bool applyImmediately)
        {
            if (IsReadOnlyCallback || IsBattleEnded || IsSessionClosed)
                return FloorDebuffAcquireResult.BattleEndedOrInvalid;
            if (string.IsNullOrWhiteSpace(definitionId))
                return FloorDebuffAcquireResult.InvalidDefinition;
            if (string.IsNullOrWhiteSpace(causeId))
                return FloorDebuffAcquireResult.InvalidCause;
            if (BattleNodeKind != NodeKind.Elite && BattleNodeKind != NodeKind.Boss)
                return FloorDebuffAcquireResult.ForbiddenSource;

            if (_processedFloorDebuffCauseIds.Contains(causeId)
                || _activeBattleFloorDebuffs.Any(d => d.Floor == BattleFloor && string.Equals(d.DefinitionId, definitionId, System.StringComparison.Ordinal))
                || _pendingFloorDebuffCandidates.Any(c => c.Floor == BattleFloor && string.Equals(c.DefinitionId, definitionId, System.StringComparison.Ordinal)))
            {
                return FloorDebuffAcquireResult.AlreadyPresent;
            }

            var sourceKind = BattleNodeKind == NodeKind.Boss
                ? FloorDebuffSourceKind.BossBattle
                : FloorDebuffSourceKind.EliteBattle;
            _processedFloorDebuffCauseIds.Add(causeId);
            _pendingFloorDebuffCandidates.Add(new PendingFloorDebuffCandidate(
                definitionId, BattleFloor, sourceKind, causeId, purifiable, effectKind, value));

            if (applyImmediately && effectKind == FloorDebuffEffectKind.BattleStartPlayerVulnerable && Player != null && !Player.IsDead && value > 0)
            {
                RunWithOrigin(new StatusOrigin { Source = BattleEventSource.EnemyAction },
                    () => Player.Statuses.Apply(StatusType.Vulnerable, value, this));
            }

            if (Events.HasActiveJu)
            {
                int? cause = Events.CurrentCauseSequence ?? Events.ActiveInputEventSequence;
                Events.RecordEvent(cause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary,
                    BattleEventKind.FloorDebuffPending, BattleEventSource.EnemyAction, cause,
                    targetEntityId: Player?.EntityId, detailCode: $"{definitionId}:{causeId}");
            }
            return FloorDebuffAcquireResult.Ok;
        }

        internal void ClearPendingFloorDebuffCandidates()
        {
            _pendingFloorDebuffCandidates.Clear();
            _processedFloorDebuffCauseIds.Clear();
        }

        /// <summary>전투 한정 보스 전용 디버프 적용 (`RD-10` §8, U10-7, T10-29). 전투 종료 시 제거되며 런으로 승계하지 않는다.</summary>
        public BossBattleDebuff ApplyBossExclusiveDebuff(
            string definitionId,
            string sourceActionId,
            bool expireOnPhaseTransition = false,
            int? expireOnPhase = null)
        {
            if (IsReadOnlyCallback || IsBattleEnded || IsSessionClosed || string.IsNullOrWhiteSpace(definitionId))
                return null;
            var debuff = new BossBattleDebuff(
                checked(_nextBossDebuffSequence++),
                definitionId,
                sourceActionId ?? "",
                Turn,
                expireOnPhaseTransition,
                expireOnPhase);
            _activeBossDebuffs.Add(debuff);
            if (Events.HasActiveJu)
            {
                int? cause = Events.CurrentCauseSequence ?? Events.ActiveInputEventSequence;
                Events.RecordEvent(cause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary,
                    BattleEventKind.BossDebuffApplied, BattleEventSource.EnemyAction, cause,
                    detailCode: $"{definitionId}:{debuff.SourceActionId}");
            }
            return debuff;
        }

        /// <summary>보스 페이즈 전환 시 해당 조건의 보스 전용 디버프를 만료한다 (`RD-10` §8).</summary>
        public int ExpireBossExclusiveDebuffsForPhase(int newPhase)
        {
            int removed = 0;
            for (int i = _activeBossDebuffs.Count - 1; i >= 0; i--)
            {
                var d = _activeBossDebuffs[i];
                if (!d.ExpireOnPhaseTransition) continue;
                if (d.ExpireOnPhase.HasValue && d.ExpireOnPhase.Value != newPhase) continue;
                _activeBossDebuffs.RemoveAt(i);
                removed++;
                if (Events.HasActiveJu)
                {
                    int? cause = Events.CurrentCauseSequence ?? Events.ActiveInputEventSequence;
                    Events.RecordEvent(cause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary,
                        BattleEventKind.BossDebuffExpired, BattleEventSource.System, cause,
                        detailCode: d.DefinitionId, resolutionReason: $"Phase:{newPhase}");
                }
            }
            return removed;
        }

        /// <summary>
        /// 전투 시작 지속 효과 적용 (`RD-10` B04, `RD-18` §7).
        /// 순서: 층 유지 효과(성전 압박 등) → 노드 버프 전투 시작 효과(정의 ID 오름차순, 동일 정의 획득 순) → 유물 전투 시작 효과.
        /// </summary>
        public void ApplyBattleStartPersistentEffects()
        {
            if (_battleStartPersistentEffectsApplied || Player == null || Player.IsDead) return;
            _battleStartPersistentEffectsApplied = true;

            foreach (var debuff in _activeBattleFloorDebuffs)
            {
                if (debuff.EffectKind == FloorDebuffEffectKind.BattleStartPlayerVulnerable && debuff.Value > 0)
                {
                    RunWithOrigin(new StatusOrigin { Source = BattleEventSource.System },
                        new BattleMeasurementSource(BattleMeasurementSourceKind.FloorDebuff, debuff.DefinitionId),
                        () => Player.Statuses.Apply(StatusType.Vulnerable, debuff.Value, this));
                }
            }

            foreach (var buff in _activeBattleNodeBuffs)
            {
                if (buff.EffectKind == NodeBuffEffectKind.BattleStartPlayerShield && buff.Value > 0)
                {
                    int before = Player.Shield;
                    RunWithOrigin(new StatusOrigin { Source = BattleEventSource.System },
                        new BattleMeasurementSource(BattleMeasurementSourceKind.NodeBuff, buff.DefinitionId),
                        () => Player.Statuses.Apply(StatusType.Shield, buff.Value, this));
                    RecordNodeBuffApplied(buff, Player.EntityId, Player.Shield - before, Player.Shield);
                }
            }

            OfficialRelicEffects.ApplyBattleStart(this);
        }

        /// <summary>첫 플레이어 턴 전용 노드 버프(`NB.FIRST_CRYSTAL`)를 단계 2 Crystal 설정 직후 1회 적용한다 (`RD-10` B04, `RD-18` §7).</summary>
        internal void ApplyFirstTurnCrystalNodeBuffs()
        {
            if (_firstTurnCrystalNodeBuffsApplied || Turn != 1 || Player == null || Player.IsDead) return;
            _firstTurnCrystalNodeBuffsApplied = true;
            foreach (var buff in _activeBattleNodeBuffs)
            {
                if (buff.EffectKind == NodeBuffEffectKind.FirstTurnCrystal && buff.Value > 0)
                {
                    Player.CurrentCrystal += buff.Value;
                    RecordNodeBuffApplied(buff, Player.EntityId, buff.Value, Player.CurrentCrystal);
                }
            }
        }

        private void RecordNodeBuffApplied(RunNodeBuff buff, BattleEntityId? targetEntityId, int deltaValue, int afterValue)
        {
            if (!Events.HasActiveJu) return;
            int? cause = Events.CurrentCauseSequence ?? Events.ActiveInputEventSequence;
            Events.RecordEvent(cause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary,
                BattleEventKind.NodeBuffApplied, BattleEventSource.System, cause,
                targetEntityId: targetEntityId, deltaValue: deltaValue, afterValue: afterValue,
                detailCode: $"{buff.DefinitionId}#{buff.InstanceId.Sequence}");
        }

        internal System.Collections.Generic.List<System.Func<BattleContext, RuntimeMonster, int>> AttackBonuses { get; } =
            new System.Collections.Generic.List<System.Func<BattleContext, RuntimeMonster, int>>();

        /// <summary>아군 몬스터의 공격력 = ATK + 기간제 ATK + 활성 노드 버프(NB.ALLY_ATK) + 읽을 때 계산하는 보너스(재앙의 인장, D-76).</summary>
        public int EffectiveAttack(RuntimeMonster m)
        {
            int atk = m.Attack.FinalValue + m.Statuses.TimedAttackBonus;
            if (m != null && !m.IsDead && Allies.Contains(m))
            {
                foreach (var buff in _activeBattleNodeBuffs)
                {
                    if (buff.EffectKind == NodeBuffEffectKind.AllyAttackBonus && buff.Value > 0)
                        atk += buff.Value;
                }
            }
            foreach (var bonus in AttackBonuses) atk += bonus(this, m);
            return atk;
        }

        /// <summary>유효 공격력의 내역 (`RD-20` §6.2). 더하면 아군은 <see cref="EffectiveAttack"/>, 적은 공격에 쓰는 ATK와 같다. 읽기만 한다.</summary>
        internal System.Collections.Generic.List<StatPartView> AttackParts(RuntimeUnit unit)
        {
            var parts = StatPartView.Of(unit.Attack);
            if (!(unit is RuntimeMonster m)) return parts;
            m.Statuses.AddTimedParts(parts, attack: true);
            if (!m.IsDead && Allies.Contains(m))
                foreach (var buff in _activeBattleNodeBuffs)
                    if (buff.EffectKind == NodeBuffEffectKind.AllyAttackBonus && buff.Value > 0)
                        parts.Add(new StatPartView { Kind = StatPartKind.NodeBuff, Amount = buff.Value, DefinitionId = buff.DefinitionId });
            foreach (var bonus in AttackBonuses)
                if (bonus(this, m) is int amount && amount != 0) parts.Add(new StatPartView { Kind = StatPartKind.Relic, Amount = amount });
            return parts;
        }

        /// <summary>유효 방어의 내역. 더하면 <see cref="RuntimeUnit.EffectiveDefense"/>와 같다.</summary>
        internal static System.Collections.Generic.List<StatPartView> DefenseParts(RuntimeUnit unit)
        {
            var parts = StatPartView.Of(unit.Defense);
            if (unit.PositionDefBonus != 0) parts.Add(new StatPartView { Kind = StatPartKind.Position, Amount = unit.PositionDefBonus });
            unit.Statuses.AddTimedParts(parts, attack: false);
            return parts;
        }
        public BattleField Field { get; } = new BattleField();
        /// <summary>플레이어의 함정 설치 영역 (DC-TRP-02).</summary>
        public TrapZone Traps { get; }
        public TriggerBus Triggers { get; } = new TriggerBus();
        /// <summary>카드 정의 (임포터가 채운다). 없으면 카드를 쓸 수 없다.</summary>
        public CardCatalog Cards { get; set; }
        internal bool FinalJudgmentUsed { get; set; }
        /// <summary>적 행동표 (임포터가 채운다, `10` Enemy_Actions).</summary>
        public EnemyKitCatalog EnemyKits { get; set; }
        internal OfficialEnemyRuntime OfficialCombat { get; set; }
        /// <summary>공식 적·인카운터·보스 전투 런타임 연결 여부 (IMP-044 제품 검증용 읽기 전용 속성).</summary>
        public bool UsesOfficialCombat => OfficialCombat != null;
        /// <summary>융합 레시피·랜덤 풀 (임포터가 채운다, `09` Fusion_Recipes·Fusion_RandomPool).</summary>
        public FusionCatalog Fusion { get; set; }
        /// <summary>진화 단계·경로 (`RD-09` E01, RD-15 공급). null이면 이 전투에서 진화가 없다.</summary>
        public EvolutionCatalog Evolution { get; set; }
        /// <summary>이번 전투의 융합 기록. 런 계층이 전투 뒤 런 덱에 반영한다.</summary>
        private readonly System.Collections.Generic.HashSet<(RuntimeEnemy, string, int)> _bossCurseExecutions =
            new System.Collections.Generic.HashSet<(RuntimeEnemy, string, int)>();

        internal void AddOfficialBattleCurse(OfficialCurseSpec curse)
        {
            var deck = Player.Deck;
            var card = curse.Card.CreateCard(deck.NextInstanceId());
            card.BattleCardId = Ids.IssueBattleCard(new StaticContentId(StaticContentKind.Card, card.CardId), card.InstanceId);
            card.CreationEffectId = curse.HandlerId;
            deck.AddGeneratedToDiscard(card);
            RecordKeywordEvent(BattleEventKind.CardCreated, card, $"BattleGenerated:{card.CardId}>DiscardPile", curse.HandlerId);
            deck.EnteredDiscard?.Invoke(card);
        }

        internal void AddBossCurse(RuntimeEnemy boss, string actionId, int turn, string curseId)
        {
            var definition = Cards?.Get(curseId);
            if (definition == null || definition.Type != CardType.Curse || Player == null
                || !_bossCurseExecutions.Add((boss, actionId, turn))) return;
            var deck = Player.Deck;
            var card = definition.CreateCard(deck.NextInstanceId());
            card.BattleCardId = Ids.IssueBattleCard(new StaticContentId(StaticContentKind.Card, definition.Id), card.InstanceId);
            card.CreationEffectId = actionId;
            deck.InsertAtRandomInDrawPile(card);
            RecordKeywordEvent(BattleEventKind.CardCreated, card, $"BattleGenerated:{card.CardId}>DrawPile", actionId);
        }

        /// <summary>보스 턴 사이클 (임포터가 채운다, `14` Boss_TurnCycle).</summary>
        public BossPatternCatalog BossPatterns { get; set; }
        /// <summary>이번 턴 확정된 적 행동 (D-28). 플레이어 턴 시작에 정한다. 보스는 한 턴에 여럿일 수 있다.</summary>
        public System.Collections.Generic.IReadOnlyDictionary<RuntimeEnemy, System.Collections.Generic.IReadOnlyList<EnemyActionDef>> Intents
        {
            get
            {
                var map = new System.Collections.Generic.Dictionary<RuntimeEnemy, System.Collections.Generic.IReadOnlyList<EnemyActionDef>>();
                foreach (var g in _intentEntries.Where(x => x.Intent.State == IntentState.Pending).GroupBy(x => x.Enemy))
                    map[g.Key] = System.Array.AsReadOnly(g.Select(x => x.Def.Clone()).ToArray()); // 호출마다 사본: 수정해도 예고·원본·행동 계획 불변
                return new System.Collections.ObjectModel.ReadOnlyDictionary<RuntimeEnemy, System.Collections.Generic.IReadOnlyList<EnemyActionDef>>(map);
            }
        }

        internal sealed class IntentEntry
        {
            public EnemyIntent Intent;
            public RuntimeEnemy Enemy;
            public EnemyActionDef Def;
            public IntentExecutionStatus Status;
        }

        /// <summary>예고의 실행 결과 상태. 모르는 ID는 Pending (`RD06-§9`·§13).</summary>
        public IntentExecutionStatus IntentStatusOf(int intentId)
        {
            foreach (var x in _intentEntries) if (x.Intent.IntentId == intentId) return x.Status;
            return IntentExecutionStatus.Pending;
        }

        private readonly System.Collections.Generic.List<IntentEntry> _intentEntries = new System.Collections.Generic.List<IntentEntry>();
        private int _lastIntentId;

        internal System.Collections.Generic.IReadOnlyList<IntentEntry> IntentEntries => _intentEntries;

        /// <summary>
        /// 이번 라운드 예고 목록 (`RD-06` §9). 만든 뒤 바뀌지 않는 값의 사본이며 조회는 상태·난수를 바꾸지 않는다 (`RD06-I02`, `RD01-J09`).
        /// </summary>
        public System.Collections.Generic.IReadOnlyList<EnemyIntent> IntentList =>
            System.Array.AsReadOnly(_intentEntries.Select(x => x.Intent).ToArray());

        /// <summary>
        /// 한 예고의 현재 상태 기준 조회 (`RD06-§9.2` 2번). 부작용·난수 없음. 알 수 없는 ID는 기본값(둘 다 false).
        /// </summary>
        public IntentPreview PreviewIntent(int intentId)
        {
            var entry = _intentEntries.FirstOrDefault(x => x.Intent.IntentId == intentId);
            if (entry == null || entry.Intent.State != IntentState.Pending) return new IntentPreview(false, false, null, null, 0);
            bool blocked = !entry.Enemy.Statuses.CanUseAbility
                || (entry.Intent.Category == IntentCategory.DirectAttack && !entry.Enemy.Statuses.CanDirectAttack);
            bool valid = false;
            if (entry.Intent.TargetId.HasValue)
            {
                var id = entry.Intent.TargetId;
                valid = EnemyAi.Candidates(this, entry.Enemy, entry.Def).Any(u => u.EntityId.Equals(id));
            }
            var hits = new System.Collections.Generic.List<IntentExpectedHit>();
            var area = new System.Collections.Generic.List<BattleEntityId>();
            EnemyAi.Preview(this, entry.Enemy, entry.Def, valid ? entry.Intent.TargetId : null, entry.Intent.Scope, hits, area, out int summons);
            return new IntentPreview(valid, blocked, hits, area, summons);
        }

        /// <summary>
        /// 남은 예고가 모두 실행되면 플레이어가 받을 피해의 합 (DC-UI-BTL-01, `01` D-107). 상태·난수·사건을 바꾸지 않는다.
        /// 예고마다 <see cref="PreviewIntent"/>와 같은 현재 상태 기준이지만, 전투당 1회 피해 감소는 실제 행동 순서에서 처음 맞는 피해에만 넣는다.
        /// 막힐 행동과 대상이 바뀔 예고의 피해는 더하지 않는다. 대상이 바뀌어도 누군가는 맞으므로 그 공격이 1회를 쓴 것으로 본다.
        /// </summary>
        public int PreviewIncomingDamage()
        {
            int total = 0;
            bool spent = false;
            foreach (var entry in _intentEntries)
            {
                if (entry.Status != IntentExecutionStatus.Pending || entry.Intent.State != IntentState.Pending || entry.Enemy.IsDead) continue;
                var preview = PreviewIntent(entry.Intent.IntentId);
                if (preview.WillBeBlocked) continue;
                foreach (var hit in preview.ExpectedHits)
                {
                    if (hit.TargetId.Equals(Player?.EntityId)) total += spent ? hit.DamageOnceSpent : hit.Damage;
                    spent |= hit.SpendsLimitedReduction;
                }
                if (!spent && entry.Intent.TargetId.HasValue && !preview.TargetStillValid) spent = RetargetSpendsReduction(entry);
            }
            return total;
        }

        /// <summary>다시 고를 수 있는 대상이 누구든 1회 감소를 쓰는지. 대상에 따라 다르면 정해지지 않은 것이라 거짓이다.</summary>
        private bool RetargetSpendsReduction(IntentEntry entry)
        {
            var candidates = EnemyAi.Candidates(this, entry.Enemy, entry.Def);
            return candidates.Count > 0 && candidates.All(unit =>
            {
                var hits = new System.Collections.Generic.List<IntentExpectedHit>();
                EnemyAi.Preview(this, entry.Enemy, entry.Def, unit.EntityId, entry.Intent.Scope, hits, new System.Collections.Generic.List<BattleEntityId>(), out _);
                return hits.Any(h => h.SpendsLimitedReduction);
            });
        }

        private void AddIntent(RuntimeEnemy enemy, EnemyActionDef source, IntentState state, int repeatIndex = 1)
        {
            bool disabled = state == IntentState.Disabled;
            var def = disabled ? null : source.Clone(); // 확정 시점의 사본. 원본·외부 참조와 분리한다
            var category = disabled ? IntentCategory.Disabled : EnemyAi.CategoryOf(def);
            RuntimeUnit target = null;
            if (!disabled && EnemyAi.HasSingleTarget(def)) target = EnemyAi.ChooseTarget(this, enemy, def);
            var st = disabled ? (null, 0, null, 0) : EnemyAi.StatusOf(def);
            var rider = def?.OfficialAttackEffect;
            if (rider != null && (!rider.FirstAttackOfActionOnly || repeatIndex == 1)
                && (target is RuntimeMonster || (target != null && rider.TargetScope == OfficialEffectTargetScope.DirectAttackTarget)))
                st = (rider.Status, rider.Amount, null, 0);
            var intent = new EnemyIntent(++_lastIntentId, Turn, _intentEntries.Count + 1, enemy.EntityId ?? default(BattleEntityId),
                disabled ? null : def.ActionId, category, state, target?.EntityId, disabled ? 0 : def.Value,
                disabled ? 0f : def.PenetrationRate, disabled ? IntentScope.None : EnemyAi.ScopeOf(def),
                st.Item1, st.Item2, st.Item3, st.Item4, !disabled && def.ActionType == "Summon" ? EnemyAi.SummonRequestPerAction : 0,
                disabled ? 1 : System.Math.Max(1, def.RepeatCount), repeatIndex);
            _intentEntries.Add(new IntentEntry { Intent = intent, Enemy = enemy, Def = def, Status = disabled ? IntentExecutionStatus.Disabled : IntentExecutionStatus.Pending });
            if (Events.HasActiveJu && !IsReadOnlyCallback)
                Events.RecordEvent(BattleEventStage.Primary, BattleEventKind.IntentFixed, BattleEventSource.EnemyAction, null,
                    actorEntityId: enemy.EntityId, targetEntityId: target?.EntityId,
                    detailCode: $"{intent.IntentId}:{intent.ActionId}:{category}", intentId: intent.IntentId.ToString());
        }

        /// <summary>
        /// 플레이어 턴 시작(단계 2)에 행동 자격이 있는 적마다 예고를 확정한다 (`RD06-O01~O03`, `RD05-R11`).
        /// 등장 순서대로 만들고, 전체 행동 차단이면 행동을 정하지 않고(난수·패턴 진행 없음) "행동 불가" 예고 1건을 만든다 (`RD06-B02`).
        /// </summary>
        internal void FixIntents()
        {
            _intentEntries.Clear();
            var eligible = Enemies.Where(e => !e.IsDead && e.SpawnRound < Turn)
                .OrderBy(e => e.EntityId?.Sequence ?? int.MaxValue).ToList();
            foreach (var e in eligible)
            {
                if (OfficialCombat == null && BossBrainOf(e) == null && BrainOf(e) == null) continue;
                if (!e.Statuses.CanUseAbility)
                {
                    AddIntent(e, null, IntentState.Disabled);
                    continue;
                }
                var actions = DecideIntent(e);
                if (actions == null) continue;
                EnemyActionDef previous = null;
                int repeat = 0;
                foreach (var d in actions)
                {
                    repeat = ReferenceEquals(d, previous) ? repeat + 1 : 1;
                    previous = d;
                    AddIntent(e, d, IntentState.Pending, repeat);
                }
            }
        }
        private readonly System.Collections.Generic.Dictionary<RuntimeEnemy, EnemyBrain> _brains =
            new System.Collections.Generic.Dictionary<RuntimeEnemy, EnemyBrain>();
        private readonly System.Collections.Generic.Dictionary<RuntimeEnemy, BossBrain> _bossBrains =
            new System.Collections.Generic.Dictionary<RuntimeEnemy, BossBrain>();

        /// <summary>보스 페이즈가 바뀌었다 (연출·UI 페이즈 아이콘, `22` §2.4·`28` §4). 새 행동은 다음 턴부터 (D-28).</summary>
        public event System.Action<RuntimeEnemy, int> BossPhaseChanged;

        internal EnemyBrain BrainOf(RuntimeEnemy e)
        {
            if (_brains.TryGetValue(e, out var b)) return b;
            var kit = EnemyKits?.Get(e.DataId);
            if (kit == null) return null;
            return _brains[e] = EnemyAi.BuildBrain(kit);
        }

        private BossBrain BossBrainOf(RuntimeEnemy e)
        {
            if (!e.IsBoss) return null;
            if (_bossBrains.TryGetValue(e, out var b)) return b;
            var steps = BossPatterns?.Get(e.DataId);
            if (steps == null) return null;
            return _bossBrains[e] = new BossBrain(e.DataId, steps);
        }

        /// <summary>
        /// 공식 보스 페이즈 전환 점검 (`RD16 §9`). 본체 HP를 바꾼 피해 묶음과 그 사망 처리가 끝난 뒤 호출된다.
        /// 전투당 1회, 보스가 죽었으면 전환하지 않는다. 확정된 예고는 바꾸지 않는다 (RD06-I02).
        /// </summary>
        internal void CheckBossPhases()
        {
            if (IsBattleEnded) return;
            // 플레이어 사망이 확정되면 승패는 패배로 정해진다 (RD05-V08): 불필요한 페이즈 전환을 만들지 않는다.
            if (Player != null && (Player.IsDead || Player.DeathConfirmed)) return;
            foreach (var e in Enemies.ToList())
            {
                bool advanced = OfficialCombat != null
                    ? OfficialCombat.TryAdvancePhase(e)
                    : BossBrainOf(e)?.TryAdvancePhase(e) == true;
                if (!advanced) continue;
                int phase = BossPhaseOf(e);
                Log($"[BOSS] {e.UnitId} Phase {phase}");
                if (Events.HasActiveJu && !IsReadOnlyCallback)
                    Events.RecordEvent(BattleEventStage.Primary, BattleEventKind.BossPhaseChanged, BattleEventSource.System, null,
                        actorEntityId: e.EntityId, detailCode: $"phase:{phase}");
                BossPhaseChanged?.Invoke(e, phase);
            }
        }

        /// <summary>이번 턴 행동을 정한다 (D-28). 보스 패턴이 있으면 보스 사이클, 없으면 행동표.</summary>
        internal System.Collections.Generic.IReadOnlyList<EnemyActionDef> DecideIntent(RuntimeEnemy e)
        {
            if (OfficialCombat != null) return OfficialCombat.Decide(e);
            var boss = BossBrainOf(e);
            if (boss != null)
            {
                var actions = boss.Decide(e, out var changed);
                if (changed.HasValue)
                {
                    Log($"[BOSS] {e.UnitId} Phase {changed.Value}");
                    BossPhaseChanged?.Invoke(e, changed.Value);
                }
                return actions;
            }
            var pick = BrainOf(e)?.Decide(e, this);
            return pick?.Tag is EnemyActionDef d ? d.RepeatCount == 1 ? new[] { d } : System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Repeat(d, d.RepeatCount)) : null;
        }

        /// <summary>확정한 행동을 Bind·Stun으로 실행하지 못했을 때 결정을 되돌린다 (D-55 #4).</summary>
        internal void UndoIntent(RuntimeEnemy e)
        {
            if (OfficialCombat != null)
            {
                OfficialCombat.Undo(e);
                return;
            }
            var boss = BossBrainOf(e);
            if (boss != null) boss.UndoLastDecision();
            else BrainOf(e)?.UndoLastDecision();
        }

        /// <summary>보스의 현재 페이즈 (1~3). 보스 패턴이 없으면 0.</summary>
        public int BossPhaseOf(RuntimeEnemy e) => OfficialCombat?.PhaseOf(e) ?? BossBrainOf(e)?.Phase ?? 0;

        /// <summary>그 적의 이번 턴 의도 종류 (화면은 종류만 보여 준다, D-28). 행동이 여럿이면 D-52 규칙.</summary>
        public IntentKind IntentOf(RuntimeEnemy e) =>
            EnemyAi.KindOf(_intentEntries.Where(x => x.Enemy == e && x.Intent.State == IntentState.Pending).Select(x => x.Def).ToList());

        private int _spawnIndex;
        internal int NextSpawnIndex() => ++_spawnIndex;

        private int _nextUnitNameSequence;
        /// <summary>아군 몬스터·토큰 개체 이름 순번 (세션 범위). 사건 DetailCode의 결정성을 위해 프로세스 전역 순번을 쓰지 않는다 (IMP-027).</summary>
        internal int NextUnitNameSequence() => checked(++_nextUnitNameSequence);

        public void StartPlayerTurn()
        {
            if (IsReadOnlyCallback) throw new System.InvalidOperationException("cannot start player turn during read-only callback");
            // FIX-011-01: 중복·비적격 시작은 JU·상태 모두 불변
            if (!CanStartPlayerTurn()) return;
            // 단계 2: 플레이어 턴 시작 시스템 JU (`RD05` §3.2, SAFE-011-08)
            RunSystemPhase("PlayerTurnStart", TurnFlow.ApplyPlayerTurnStart);
        }

        /// <summary>
        /// 플레이어 턴 시작 적격성 (FIX-011-01).
        /// 최초(r=0)는 Idle·셋업 PlayerPhase 허용. 이후에는 TurnEnd만 허용해 진행 중 중복 시작을 거부한다.
        /// </summary>
        internal bool CanStartPlayerTurn()
        {
            if (Events.HasActiveJu || Queue.IsProcessing || IsReadOnlyCallback || BlocksNormalInput) return false;
            if (Turn == 0)
                return State == BattleState.Idle || State == BattleState.PlayerPhase || State == BattleState.TurnEnd;
            return State == BattleState.TurnEnd || State == BattleState.Idle;
        }

        /// <summary>공격을 실행하지 않는 플레이어 턴 종료 (DC-BTL-03, RD05-R05). 남은 공격과 크리스탈이 있어도 끝난다.</summary>
        public BattleOutcome EndPlayerTurn()
        {
            if (IsReadOnlyCallback) throw new System.InvalidOperationException("cannot end player turn during read-only callback");
            return BlocksNormalInput ? Outcome : TurnFlow.EndPlayerTurn(this);
        }

        /// <summary>
        /// 시스템 단계 JU. 이미 JU 안이면 본문만 실행하고 결과 코드 정착은 바깥 JU에 맡긴다 (`RD05-R01·R03`).
        /// </summary>
        internal void RunSystemPhase(string phaseName, System.Action<BattleContext> body)
        {
            if (body == null) throw new System.ArgumentNullException(nameof(body));
            if (IsBattleEnded || IsSessionClosed) return;
            if (Events.HasActiveJu)
            {
                body(this);
                return;
            }
            ExecuteJudgment(new JudgmentInputRecord(phaseName), body);
        }

        /// <summary>
        /// 아군을 인접한 빈 칸으로 옮긴다 (`04` §3, `06` §13.1, `09` §4). Main Phase에서만.
        /// 추가 행동·Crystal 비용은 없다. 그 효과는 신속한 지휘(NEU_SKL_001)만 가진다.
        /// </summary>
        public bool TryMoveAlly(RuntimeMonster unit, SlotPosition to)
        {
            if (IsReadOnlyCallback || BlocksNormalInput || State != BattleState.PlayerPhase || !IsValidLiveUnit(unit, requireTargetable: false) || !Field.CanMoveAlly(unit, to)) return false;
            Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "MoveAlly", c => c.Field.MoveAlly(unit, to, c)));
            return true;
        }

        internal bool IsValidLiveUnit(RuntimeUnit unit, bool requireTargetable)
        {
            if (unit == null || unit.IsDead) return false;
            if (requireTargetable && !unit.IsTargetable) return false;
            return Ids.ValidateUnitReference(unit, requireTargetable).IsValid;
        }

        bool AcceptsCommandInput => State == BattleState.PlayerPhase;

        public System.Collections.Generic.List<RuntimeMonster> Allies { get; } = new System.Collections.Generic.List<RuntimeMonster>();
        public System.Collections.Generic.List<RuntimeEnemy> Enemies { get; } = new System.Collections.Generic.List<RuntimeEnemy>();
        /// <summary>
        /// 부활 대상 카드인지 (`RD08-V02`~`V08`, §10.2): 플레이어 덱의 버린 더미에 있고, 사망 표식이 있는 몬스터 카드이며,
        /// 임시 카드·융합 결과가 아니다. 빈 칸은 보지 않는다 (빈 칸은 ① 검증·부활 Main이 따로 본다). 부작용·난수 없음 (`RD08-Z02`).
        /// </summary>
        public bool CanReviveCard(RuntimeCard card)
        {
            if (Player?.Deck == null || card == null || card.OwnerDeck != Player.Deck) return false;
            if (card.Zone != CardZone.DiscardPile || card.DeathMark == null || card.IsTemporary || card.FromFusion) return false;
            return Cards?.Get(card.CardId)?.Type == CardType.Monster;
        }

        /// <summary>부활 사전 선택 후보 조회 (`RD08-Z02`). 버린 더미 순서. 상태·사건·난수 변화 없음.</summary>
        public System.Collections.Generic.IReadOnlyList<RuntimeCard> ReviveCandidates()
        {
            if (Player?.Deck == null) return new RuntimeCard[0];
            return Player.Deck.DiscardPile.Where(CanReviveCard).ToArray();
        }

        /// <summary>
        /// 화면·기존 콘텐츠 호환: 사망한 개체가 그 카드의 최신 생애(사망 표식의 마지막 전장 개체 ID)이고, 카드가 부활 대상이며, 빈 칸이 있는지.
        /// 이전 생애의 개체 ID로는 참이 되지 않는다 (`RD08-V05`).
        /// </summary>
        public bool CanReviveAlly(RuntimeMonster monster)
        {
            if (monster == null || !monster.IsDead || monster.IsToken || monster.SourceCard == null) return false;
            var mark = monster.SourceCard.DeathMark;
            if (mark == null || !mark.LastEntityId.HasValue || !monster.EntityId.HasValue || !mark.LastEntityId.Value.Equals(monster.EntityId.Value))
                return false;
            return CanReviveCard(monster.SourceCard) && Field.AutoAllySlot().HasValue;
        }

        /// <summary>
        /// 기존 충돌 콘텐츠(대천사 자동 부활 `RD-08` §15 #14, 불사의 촛불 `REL_RARE_001` P07)의 부활 경로.
        /// 개별 HP는 콘텐츠 정리(RD-15·RD-17) 전까지 유지하고, 실행은 공통 부활 Main(새 개체·OnSummon 미발동·부활 라운드 공격 불가)을 쓴다.
        /// </summary>
        internal bool TryReviveAlly(RuntimeMonster monster, int hp)
        {
            if (!CanReviveAlly(monster)) return false;
            var revive = new ReviveAction { Card = monster.SourceCard, ExpectedMark = monster.SourceCard.DeathMark, HpOverride = hp };
            revive.Execute(this);
            return revive.Revived != null;
        }

        /// <summary>RD08-V03: 사망 이탈로 버린 더미에 들어간 일반 몬스터 카드에 사망 표식을 붙이고 사건을 남긴다.</summary>
        internal void MarkCardDeath(RuntimeMonster monster, DeathRecord record, bool isSacrifice, int? cause)
        {
            var card = monster?.SourceCard;
            if (card == null || monster.IsToken || monster.Team != TeamType.Player || Player?.Deck == null || card.OwnerDeck != Player.Deck
                || card.Zone != CardZone.DiscardPile || card.IsTemporary || card.FromFusion)
                return;
            var kind = record?.Kind ?? (isSacrifice ? DeathKind.Sacrifice : DeathKind.Damage);
            card.DeathMark = new CardDeathMark(kind, monster.EntityId, record?.DeathEventSequence);
            if (Events.HasActiveJu)
            {
                int? c = cause ?? Events.CurrentCauseSequence;
                Events.RecordEvent(c.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary, BattleEventKind.DeathMarkAdded,
                    isSacrifice ? BattleEventSource.Sacrifice : BattleEventSource.System, c,
                    targetEntityId: monster.EntityId, cardInstanceId: card.InstanceId, detailCode: kind.ToString());
            }
        }

        /// <summary>부활 Main이 카드 이동 사건 뒤에 표식 제거 사건을 직접 남기는 동안 덱 훅 기록을 멈춘다 (RD08-Z01 ③ 순서).</summary>
        internal bool DeferDeathMarkRemovedEvent;

        private void RecordDeathMarkRemoved(RuntimeCard card, CardDeathMark mark, CardZone to)
        {
            if (DeferDeathMarkRemovedEvent) return;
            RecordDeathMarkRemoved(card, mark, to, Events.CurrentCauseSequence);
        }

        internal void RecordDeathMarkRemoved(RuntimeCard card, CardDeathMark mark, CardZone to, int? cause)
        {
            if (!Events.HasActiveJu || mark == null) return;
            Events.RecordEvent(cause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary, BattleEventKind.DeathMarkRemoved,
                BattleEventSource.System, cause, targetEntityId: mark.LastEntityId, cardInstanceId: card.InstanceId,
                detailCode: $"DiscardPile>{to}");
        }

        /// <summary>사망한 유닛 (`06` §12.2 Graveyard). 순서 = 사망 순서.</summary>
        public System.Collections.Generic.List<RuntimeUnit> Graveyard { get; } = new System.Collections.Generic.List<RuntimeUnit>();

        private int _nextDamageGroupId;
        private readonly System.Collections.Generic.List<DeathRecord> _activeJuDeathRecords =
            new System.Collections.Generic.List<DeathRecord>();
        private readonly System.Collections.Generic.Dictionary<BattleEntityId, DeathRecord> _activeJuDeathByEntity =
            new System.Collections.Generic.Dictionary<BattleEntityId, DeathRecord>();
        private readonly System.Collections.Generic.List<RuntimeUnit> _activeJuDeadUnits =
            new System.Collections.Generic.List<RuntimeUnit>();

        internal bool SuppressLegacyDeathInUnitDied { get; set; }
        /// <summary>정상 정산 때 런 통계로 옮길 플레이어 측 귀속 처치 후보 (`RD-13` §6.1, IMP-033B). 전투 세션 수명.</summary>
        internal System.Collections.Generic.List<PendingRunKill> PendingRunKills { get; } = new System.Collections.Generic.List<PendingRunKill>();
        /// <summary>피해 묶음(`RD05-W01`) 식별자를 전투 범위 단조 증가 순번으로 발급한다.</summary>
        internal int NextDamageGroupId() => checked(++_nextDamageGroupId);

        /// <summary>현재 활성 JU 안에서 생성된 사망 기록 목록 (`RD05-X02`·`X13`). JU 종료 뒤에는 비어 있다 (`T5-77`).</summary>
        public System.Collections.Generic.IReadOnlyList<DeathRecord> ActiveJuDeathRecords => _activeJuDeathRecords.AsReadOnly();

        /// <summary>현재 활성 JU의 사망 기록을 전장 개체 ID로 조회한다 (`RD05-X13`, `T5-77`). JU 종료 뒤에는 항상 false.</summary>
        public bool TryGetActiveJuDeathRecord(BattleEntityId entityId, out DeathRecord record)
        {
            return _activeJuDeathByEntity.TryGetValue(entityId, out record);
        }

        /// <summary>현재 활성 JU의 사망 기록을 조회한다. 없거나 JU가 끝났으면 null (`T5-77`).</summary>
        public DeathRecord FindActiveJuDeathRecord(BattleEntityId entityId)
        {
            return _activeJuDeathByEntity.TryGetValue(entityId, out var rec) ? rec : null;
        }

        /// <summary>JU 정착·중단·세션 종료 시 활성 JU의 사망 기록과 DeathEventSequence 수명을 종료한다 (`RD05-X13`).</summary>
        private readonly System.Collections.Generic.HashSet<BattleEntityId> _damageDeaths = new System.Collections.Generic.HashSet<BattleEntityId>();
        /// <summary>피해로 사망 확정된 개체 ID (재선택 사유 구분용, 희생·융합 제거와 구분).</summary>
        internal bool DiedByDamage(BattleEntityId id) => _damageDeaths.Contains(id);

        internal void ClearActiveJuDeathRecords()
        {
            for (int i = 0; i < _activeJuDeadUnits.Count; i++)
            {
                _activeJuDeadUnits[i].DeathEventSequence = null;
            }
            _activeJuDeadUnits.Clear();
            _activeJuDeathRecords.Clear();
            _activeJuDeathByEntity.Clear();
        }

        /// <summary>
        /// 공식 사망 확정 (`RD-05` `RD05-X01`·`X02`·`X04`·`X05`, `RD-08` `RD08-D01`).
        /// 개체당 정확히 1회만 사망 확정하고, 사망 직전 스냅샷으로 <see cref="DeathRecord"/>를 만든 뒤
        /// UnitDied 사건을 기록하고 칸 해제용 <see cref="DeathAction"/>을 Death 큐에 등록한다.
        /// </summary>
        internal DeathRecord ConfirmDeath(
            RuntimeUnit unit,
            RuntimeUnit killer,
            int? causeEventSequence,
            DeathKind kind,
            int? damageGroupId = null,
            bool isExecute = false,
            bool enqueueDeathAction = true,
            StatusDamageAttribution statusTickAttribution = StatusDamageAttribution.None)
        {
            if (unit == null || !unit.TryConfirmDeath()) return null;
            if (kind == DeathKind.Damage && unit.EntityId.HasValue) _damageDeaths.Add(unit.EntityId.Value);
            OfficialRelicEffects.OnDamageDeath(this, unit, kind);

            int groupId = damageGroupId ?? NextDamageGroupId();
            bool isSacrifice = kind == DeathKind.Sacrifice;
            RuntimeUnit effectiveKiller = isSacrifice ? null : killer;
            RunStatisticsFlow.NoteDeath(this, unit, effectiveKiller, kind, statusTickAttribution);

            int atkAtDeath = unit is RuntimeMonster monster ? EffectiveAttack(monster) : unit.Attack.FinalValue;
            int maxHpAtDeath = unit.MaxHP.FinalValue;
            var statusesAtDeath = unit.Statuses.Snapshot();
            var slotAtDeath = Field.PositionOf(unit);
            int spawnRound = unit.SpawnRound;

            if (unit is RuntimeMonster dm) dm.LastDeathPosition = slotAtDeath;

            int? deathEventSeq = null;
            if (Events.HasActiveJu)
            {
                int? cause = causeEventSequence ?? Events.CurrentCauseSequence;
                var ev = Events.RecordEvent(
                    stage: cause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary,
                    kind: BattleEventKind.UnitDied,
                    source: isSacrifice ? BattleEventSource.Sacrifice : BattleEventSource.System,
                    causeSequence: cause,
                    actorEntityId: effectiveKiller?.EntityId,
                    targetEntityId: unit.EntityId,
                    afterValue: 0,
                    detailCode: isSacrifice ? "SacrificeDeath" : "Death");
                deathEventSeq = ev.Sequence;
                unit.DeathEventSequence = ev.Sequence;
            }

            var record = new DeathRecord(
                dataId: unit.DataId,
                staticDefinitionId: unit.StaticDefinitionId,
                entityId: unit.EntityId,
                team: unit.Team,
                attackAtDeath: atkAtDeath,
                maxHpAtDeath: maxHpAtDeath,
                statusesAtDeath: statusesAtDeath,
                slotAtDeath: slotAtDeath,
                spawnRound: spawnRound,
                causeDamageEventSequence: causeEventSequence,
                deathEventSequence: deathEventSeq,
                killerEntityId: effectiveKiller?.EntityId,
                kind: kind,
                damageGroupId: groupId,
                juId: Events.ActiveJuId);

            _activeJuDeathRecords.Add(record);
            if (record.EntityId.HasValue) _activeJuDeathByEntity[record.EntityId.Value] = record;
            _activeJuDeadUnits.Add(unit);

            if (unit is RuntimeEnemy deadBoss && deadBoss.IsBoss && Turn == 1 && State != BattleState.EnemyPhase)
                MetaBossKilledOnFirstTurn = true;
            if (isExecute && effectiveKiller != null && effectiveKiller.Team == TeamType.Player && unit is RuntimeEnemy)
                MetaExecuteKills++;

            if (enqueueDeathAction)
            {
                Queue.EnqueueDeath(new DeathAction
                {
                    Unit = unit,
                    ExpectedEntityId = unit.EntityId,
                    IsSacrifice = isSacrifice,
                    DeathRecord = record,
                    Killer = effectiveKiller,
                    CauseEventSequence = deathEventSeq ?? causeEventSequence
                });
            }
            return record;
        }

        public BattleContext(int seed)
        {
            Random = new BattleRandom(seed);
            Ids = BattleIdRegistry.CreateStandalone();
            Events = new JudgmentRecorder(Ids.SessionId, Random);
            Queue = new QueueProcessor(this);
            Traps = new TrapZone(this);
            Triggers._idRegistry = () => Ids;
            MonsterEffects.Attach(this);
            Triggers.UnitDied += FireDeathDrawWatchers;
        }

        public void Log(string message) => Queue.WriteLog(message);

        /// <summary>
        /// 카드 사용 입력을 검증하고 독립 판정으로 처리한다 (RD-07 §8).
        /// target: 대상 유닛, position: 몬스터 소환 칸·이동 칸, chosenCard: 카드를 고르는 효과의 선택.
        /// </summary>
        public PlayResult PlayCard(RuntimeCard card, RuntimeUnit target, SlotPosition? position = null, RuntimeCard chosenCard = null)
        {
            if (IsReadOnlyCallback || BlocksNormalInput) return PlayResult.InvalidPhase;
            return CardPlayer.Play(this, new CardPlay { Card = card, Target = target, Position = position, ChosenCard = chosenCard });
        }

        /// <summary>
        /// 사전 선택(희생 대상 등)을 함께 넘기는 카드 사용 (`RD08-S08`). 희생은 이 카드 사용 JU 안에서만 일어난다 (`RD08-S01`).
        /// </summary>
        public PlayResult PlayCard(CardPlay request)
        {
            if (IsReadOnlyCallback || BlocksNormalInput) return PlayResult.InvalidPhase;
            return CardPlayer.Play(this, request);
        }

        public int PendingDiscards { get; private set; }

        /// <summary>손패에서 n장을 골라 버리게 한다 (효과 실행 중에 부른다). 손패가 비면 아무것도 하지 않는다.</summary>
        internal void RequestDiscard(int n)
        {
            if (!CanOpenLegacyChoice || Player.Deck.Hand.Count == 0 || n <= 0) return;
            PendingDiscards = System.Math.Min(n, Player.Deck.Hand.Count);
            State = BattleState.WaitingDiscard;
            if (Events.HasActiveJu) OpenJudgmentDiscard();
        }

        /// <summary>버릴 카드 선택. 손패의 카드만. 다 고르면 Player Phase로 돌아간다.</summary>
        public bool ResolveDiscard(RuntimeCard card)
        {
            if (!CanResolveLegacyChoice || !IsDiscardCandidate(card)) return false;
            if (ActiveChoice is BattleChoiceRequest<RuntimeCard> request && request.IsLegacy)
                return SubmitChoice(request.Id, card).Status == ChoiceSubmissionStatus.Accepted;
            if (ActiveChoice != null) return false;
            ApplyDiscard(card);
            return true;
        }

        private bool IsDiscardCandidate(RuntimeCard card)
        {
            return State == BattleState.WaitingDiscard && card != null && card.Zone == CardZone.Hand
                && System.Linq.Enumerable.Contains(Player.Deck.Hand, card);
        }

        private void OpenJudgmentDiscard()
        {
            RequestChoice<RuntimeCard>(IsDiscardCandidate, (context, card) =>
            {
                context.ApplyDiscard(card);
                if (context.PendingDiscards > 0) context.OpenJudgmentDiscard();
            }, legacy: true);
        }

        private void ApplyDiscard(RuntimeCard card)
        {
            Player.Deck.DiscardFromHand(card);
            if (card.Zone == CardZone.DiscardPile) RecordKeywordMove(card, CardZone.Hand, "ChoiceDiscard");
            if (--PendingDiscards <= 0 || Player.Deck.Hand.Count == 0)
            {
                PendingDiscards = 0;
                State = BattleState.PlayerPhase;
            }
        }

        internal void RecordInvalidTarget(string actionCode, RuntimeUnit target, int? explicitCause = null,
            BattleEntityId? expectedTargetId = null)
        {
            RecordDiagnostic($"InvalidTarget:{actionCode}", target, explicitCause, expectedTargetId);
        }

        internal void RecordDiagnostic(string detailCode, RuntimeUnit target = null, int? explicitCause = null,
            BattleEntityId? expectedTargetId = null)
        {
            if (!Events.HasActiveJu) return;
            int? cause = explicitCause ?? Events.CurrentCauseSequence;
            var targetId = expectedTargetId ?? target?.EntityId;
            if (targetId.HasValue && !targetId.Value.SessionId.Equals(SessionId)) targetId = null;
            Events.RecordEvent(
                stage: cause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary,
                kind: BattleEventKind.Diagnostic,
                source: BattleEventSource.Diagnostic,
                causeSequence: cause,
                targetEntityId: targetId,
                afterValue: target?.CurrentHP,
                detailCode: detailCode);
        }

        /// <summary>
        /// 공용 공격력 변경 헬퍼 (`RD05-X10`·`X12`, `T5-58`·`T5-73`).
        /// 사망 확정·제거된 개체를 대상으로 지정하면 변경하지 않고 대상 무효 진단 사건을 기록한다.
        /// </summary>
        public bool TryModifyAttack(RuntimeUnit unit, int delta)
        {
            if (unit == null || unit.IsDead || !Ids.ValidateUnitReference(unit, requireTargetable: false).IsValid)
            {
                RecordInvalidTarget("ModifyAttack", unit);
                return false;
            }
            unit.Attack.AdditiveModifier += delta;
            return true;
        }

        /// <summary>
        /// 회복: 최대 HP를 넘지 않는다. CannotHeal이면 무시.
        /// 사망 확정된 개체(특히 HP ≤ 0 플레이어)에 대한 회복은 무효이며, 활성 JU 안에서는 대상 무효 진단 사건을 기록한다 (`RD-05` `RD05-V07`·`X12`, `T5-40`·`T5-62`).
        /// </summary>
        public void Heal(RuntimeUnit unit, int amount) => Heal(unit, amount, null);

        /// <summary>
        /// 회복 (`RD08-H05`~`H09`). 최대 HP를 넘지 않고 넘친 양은 사라진다. 활성 JU 안이면 회복 사건에 요청량·실제량·초과량·원천을 남긴다.
        /// 사망 확정 대상·칸 없는 아군은 실행하지 않고 회복 사건도 없다 (대상 무효 진단만, H09). 플레이어 HP 0 확정 뒤에는 적용하지 않는다 (H07).
        /// 회복 불가 대상은 실제량 0으로 사건을 남긴다 (H08). 요청량 0 이하는 회복 요청이 아니므로 아무것도 하지 않는다.
        /// 돌려주는 값은 실제 회복량이다.
        /// </summary>
        internal int Heal(RuntimeUnit unit, int amount, string source)
        {
            if (amount <= 0) return 0;
            if (unit is RuntimePlayer && unit.CurrentHP <= 0) unit.MarkDead();
            if (unit == null || unit.IsDead || unit.DeathConfirmed
                || (unit is RuntimeMonster ally && ally.Team == TeamType.Player && !Field.PositionOf(ally).HasValue))
            {
                RecordInvalidTarget("Heal", unit);
                return 0;
            }
            int before = unit.CurrentHP;
            bool blocked = unit.Flags.CannotHeal;
            int after = blocked ? before : System.Math.Min(unit.MaxHP.FinalValue, before + amount);
            int actual = after - before;
            int overflow = blocked ? 0 : amount - actual;
            unit.CurrentHP = after;
            if (unit is RuntimePlayer && !blocked)
            {
                MetaPlayerHeal += actual;
                MetaPlayerOverheal += overflow;
            }
            int? healSequence = null;
            if (Events.HasActiveJu)
            {
                int? cause = Events.CurrentCauseSequence;
                healSequence = Events.RecordEvent(cause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary, BattleEventKind.Healed,
                    BattleEventSource.Heal, cause, targetEntityId: unit.EntityId, deltaValue: actual, afterValue: after,
                    detailCode: $"Requested={amount};Actual={actual};Overflow={overflow}" + (blocked ? ";CannotHeal" : "")
                        + (string.IsNullOrEmpty(source) ? "" : ";Source=" + source)).Sequence;
            }
            if (actual > 0 && MeasurementObserver != null)
            {
                MeasurementObserver.OnHealApplied(new BattleHealMeasurement(
                    Turn, unit.Team, unit is RuntimePlayer, actual, overflow, source,
                    unit.EntityId?.Sequence, CurrentMeasurementSource));
            }
            if (actual > 0 && unit is RuntimeMonster healedAlly && healedAlly.Team == TeamType.Player && !healedAlly.IsDead)
            {
                OfficialRelicEffects.NoteAllyHeal(this, healedAlly);
                if (healSequence.HasValue) Events.PushCause(healSequence.Value);
                try { Triggers.Dispatch(this, new TriggerEventInfo(TriggerEventKind.AllyActualHealed, healedAlly)); }
                finally { if (healSequence.HasValue) Events.PopCause(healSequence.Value); }
            }
            return actual;
        }

        /// <summary>
        /// 피해 계산이 끝난 뒤 HP 변화만 기록한다. 피해량 공식은 바꾸지 않는다.
        /// 카드 ID가 있으면 그 카드의 직접 피해다. 플레이어 편의 다른 피해는 미귀속으로 둔다.
        /// 턴 종료 지속 피해는 출처가 없어 카드 합계와 미귀속 합계 어디에도 넣지 않는다.
        /// </summary>
        internal void ObserveDamage(RuntimeUnit target, int hpBefore, string cardId, TeamType? sourceTeam)
        {
            if (target == null) return;
            int actual = System.Math.Max(0, hpBefore - System.Math.Max(0, target.CurrentHP));
            if (actual <= 0) return;
            if (target is RuntimePlayer)
            {
                NotePlayerDirectDamage(actual);
                return;
            }
            if (!(target is RuntimeEnemy)) return;
            if (!string.IsNullOrEmpty(cardId)) NoteCardDamage(cardId, actual);
            else if (sourceTeam == TeamType.Player) NoteUnattributedDamage(actual);
        }

        internal void NotePlayerDirectDamage(int amount)
        {
            if (amount > 0) MetaPlayerDirectDamage += amount;
        }

        internal void NoteCardDamage(string cardId, int amount)
        {
            if (amount <= 0 || string.IsNullOrEmpty(cardId)) return;
            MetaCardDamage.TryGetValue(cardId, out int current);
            MetaCardDamage[cardId] = current + amount;
        }

        internal void NoteUnattributedDamage(int amount)
        {
            if (amount > 0) MetaUnattributedDamage += amount;
        }

        private readonly System.Collections.Generic.List<(RuntimeUnit unit, int draw, int turn)> _deathDrawWatchers =
            new System.Collections.Generic.List<(RuntimeUnit, int, int)>();

        /// <summary>영혼 추출 (D-42): 이번 턴 그 유닛이 죽으면(희생 포함) draw장 드로우.</summary>
        internal void WatchDeathDraw(RuntimeUnit unit, int draw) => _deathDrawWatchers.Add((unit, draw, Turn));

        private void FireDeathDrawWatchers(BattleContext c, RuntimeUnit dead, bool isSacrifice)
        {
            foreach (var w in _deathDrawWatchers.ToArray())
            {
                if (w.unit == dead && w.turn == Turn)
                {
                    _deathDrawWatchers.Remove(w);
                    Queue.EnqueueTrigger(new EffectAction(BattleActionType.Draw, "SoulExtractDraw", x => x.Player.Deck.Draw(w.draw)));
                }
            }
        }

        /// <summary>살아 있고 타겟 가능한 유닛 (팀 필터). 사망 처리 대기 중(IsDead)인 유닛은 빠진다.</summary>
        public System.Collections.Generic.List<RuntimeUnit> Targetable(TeamType team)
        {
            var list = new System.Collections.Generic.List<RuntimeUnit>();
            if (team == TeamType.Player)
            {
                foreach (var a in Allies) if (a.IsTargetable) list.Add(a);
            }
            else if (team == TeamType.Enemy)
            {
                foreach (var e in Enemies) if (e.IsTargetable) list.Add(e);
            }
            return list;
        }

        public int LivingEnemyCount
        {
            get
            {
                int n = 0;
                foreach (var e in Enemies) if (!e.IsDead) n++;
                // Field.Boss가 Enemies에 누락된 경우에도 독립 보스를 빠뜨리지 않는다 (이중 가산 방지: Contains).
                if (Field.Boss != null && !Field.Boss.IsDead && !Enemies.Contains(Field.Boss)) n++;
                return n;
            }
        }

        /// <summary>일반 적 슬롯 점유 수(독립 보스 제외).</summary>
        public int OccupiedEnemySlotCount => Field.OccupiedEnemySlotCount;

        /// <summary>
        /// 희생 대상 유효성 (`RD08-S05`·`S06`, `RD-08` §15 #4 EXTEND): 살아 있는 아군 전장 개체, 희생 불가 아님.
        /// 카드 사용 ①과 희생 Main 재검증에 쓴다. 독립 희생 명령은 없다 (`RD08-S01`).
        /// </summary>
        internal SacrificeResult ValidateSacrificeTarget(RuntimeMonster target)
        {
            if (target == null || !Allies.Contains(target) || !Field.PositionOf(target).HasValue) return SacrificeResult.NotAlly;
            if (target.IsDead || target.DeathConfirmed) return SacrificeResult.TargetDead;
            if (!Ids.ValidateUnitReference(target).IsValid) return SacrificeResult.NotAlly;
            if (target.IsSoulbound) return SacrificeResult.Soulbound;
            return SacrificeResult.Ok;
        }

        /// <summary>지금 카드 사용 JU의 희생 상태 (`RD-08` §5.4). 카드 사용 JU 밖에서는 null.</summary>
        internal CardSacrificeSession ActiveSacrificeSession { get; private set; }

        internal void BeginSacrificeSession(CardSacrificeSession session) => ActiveSacrificeSession = session;

        internal void CloseSacrificeSession(CardSacrificeSession session)
        {
            if (session == null) return;
            session.Closed = true;
            session.AwaitingReleasedSlot = false;
            if (ReferenceEquals(ActiveSacrificeSession, session)) ActiveSacrificeSession = null;
        }

        /// <summary>
        /// 희생 사망의 칸 해제 직후, 카드 이동과 사망 트리거보다 먼저 부른다 (`RD-08` §5.4 ③-b).
        /// 만석 경로의 카드는 선택 대상의 첫 실제 희생 칸 하나만 예약한다 (`RD08-S13`).
        /// </summary>
        internal void OnSacrificeSlotReleased(RuntimeUnit unit, SlotPosition slot, int? cause)
        {
            var session = ActiveSacrificeSession;
            if (session == null || session.Closed || !session.AwaitingReleasedSlot || session.ReservedSlot.HasValue) return;
            if (!(unit is RuntimeMonster m) || !session.Targets.Contains(m)) return;
            if (!Field.TryReserveReleasedAllySlot(this, slot, session.ReservationKind, session, out var reservation)) return;
            session.AwaitingReleasedSlot = false;
            session.Reservation = reservation;
            if (Events.HasActiveJu)
                Events.RecordEvent(cause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary,
                    BattleEventKind.AllySummonSlotReserved, BattleEventSource.Sacrifice, cause,
                    cardInstanceId: session.Card?.InstanceId, detailCode: slot.ToString());
        }

        /// <summary>정상 JU 정착: 남은 희생 소환 예약을 해제한다. 잔존 예약 0 (`RD08-S13`).</summary>
        private void SettleSacrificeSession()
        {
            var session = ActiveSacrificeSession;
            if (session == null) return;
            // 다른 예약 해제 경로와 같은 규칙: 원인 사건이 있으면 Derived, 없으면 Primary (T5-48). 실제 해제 때만 기록한다.
            // 카드 사용 원인은 큐 처리 전에 닫히므로 정착 시점 원인이 없을 수 있다 (FIX-QA-06 EXEC-02 `PM-CHECK-02`, EX-11).
            ReleaseSacrificeReservation(session, Events.CurrentCauseSequence);
            CloseSacrificeSession(session);
        }

        /// <summary>
        /// 희생 세션의 소유 예약을 해제하고 실제로 해제했을 때만 해제 사건을 남긴다 (FIX-QA-06 `PM-R01`·`FIX-05`).
        /// 칸 점유와 무관하게 정당한 소유자는 해제할 수 있고, 점유 개체·다른 요청의 예약은 그대로 둔다.
        /// </summary>
        internal bool ReleaseSacrificeReservation(CardSacrificeSession session, int? cause)
        {
            if (session?.Reservation == null) return false;
            var token = session.Reservation.Value;
            session.Reservation = null;
            if (!Field.TryReleaseAllyReservation(this, token, session.ReservationKind, session)) return false;
            if (Events.HasActiveJu)
                Events.RecordEvent(cause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary,
                    BattleEventKind.AllySummonSlotReleased, BattleEventSource.Summon, cause,
                    cardInstanceId: session.Card?.InstanceId, detailCode: token.Slot.ToString());
            return true;
        }

        /// <summary>비상 중단: 실패 세션의 예약을 강제 소환·정착 없이 버린다 (`RD08-J08`).</summary>
        internal void DiscardSacrificeSessionOnEmergency()
        {
            Field.DiscardAllySummonReservations();
            CloseSacrificeSession(ActiveSacrificeSession);
        }

        /// <summary>일반·정예 전투의 전체 누적 등장 + 대기 한도 (`RD-04` `RD04-Q02`·`Q10`).</summary>
        public const int MaxNonBossEnemyBudget = 10;

        private readonly System.Collections.Generic.List<RuntimeEnemy[]> _pendingWaves = new System.Collections.Generic.List<RuntimeEnemy[]>();
        private readonly System.Collections.Generic.Queue<RuntimeEnemy> _enemyReserveQueue = new System.Collections.Generic.Queue<RuntimeEnemy>();
        private readonly System.Collections.Generic.HashSet<RuntimeEnemy> _enemyReserveSet = new System.Collections.Generic.HashSet<RuntimeEnemy>();
        private int _pendingReserveEnemyCount;
        private int _totalSpawnedNonBossEnemies;

        /// <summary>아직 나오지 않은 Wave 수. 0보다 크면 적이 모두 죽어도 승리가 아니다 (D-72, CORE-03).</summary>
        public int PendingWaveCount => _pendingWaves.Count;

        /// <summary>이번 전투에서 전장 개체로 실제 등장한 일반·정예 적의 누적 수 `A` (`RD-04` §6.6). 사망해도 감소하지 않으며 보스는 제외한다.</summary>
        public int TotalSpawnedNonBossEnemies => _totalSpawnedNonBossEnemies;

        /// <summary>실제 대기열에 적재된 남은 적 개체 수 (`RD-04` §6.6 `Q`).</summary>
        public int EnemyReserveQueueCount => _enemyReserveQueue.Count;

        /// <summary>적 대기열(`Q`) 잔존 수 (실제 대기열 + 카운트 전용 호환 경계).</summary>
        public int PendingReserveEnemyCount => _enemyReserveQueue.Count + _pendingReserveEnemyCount;

        /// <summary>기존 Wave 대기 적과 대기열(`Q`) 잔존 적 수의 합.</summary>
        public int PendingEnemyCount
        {
            get
            {
                int total = PendingReserveEnemyCount;
                foreach (var wave in _pendingWaves)
                {
                    if (wave != null) total += wave.Length;
                }
                return total;
            }
        }

        /// <summary>아직 나오지 않은 Wave 또는 적 대기열(`Q`)이 남아 있는지 (`RD-05` `RD05-V02`, `T5-37`).</summary>
        public bool HasPendingEnemies => _pendingWaves.Count > 0 || PendingReserveEnemyCount > 0;

        /// <summary>일반·정예 추가 소환 예산 `max(0, 10 − A − Q)` (`RD04-Q11`). 보스전은 예산 제외(`int.MaxValue`).</summary>
        public int RemainingEnemySummonBudget => Field.Boss != null
            ? int.MaxValue
            : System.Math.Max(0, MaxNonBossEnemyBudget - _totalSpawnedNonBossEnemies - PendingEnemyCount);

        /// <summary>일반·정예 전투에서 추가 소환·배치 예산이 1 이상 남아 있는지 (`RD04-Q10`·`Q11`).</summary>
        public bool HasRemainingNonBossEnemySummonBudget => Field.Boss != null
            || (_totalSpawnedNonBossEnemies + PendingEnemyCount) < MaxNonBossEnemyBudget;

        /// <summary>
        /// 요청 수 <paramref name="requestedCount"/>에 대해 현재 소환 가능한 성공 수를 계산한다 (`RD04-Q12`, `RD04-M01`, `T6-22`).
        /// 일반·정예: `min(N, K, max(0, 10 − A − Q))`, 보스전: `min(N, K)`.
        /// </summary>
        public int CalculateEnemySummonAllowance(int requestedCount)
        {
            if (requestedCount <= 0) return 0;
            int k = Field.FreeUnreservedEnemySlotCount;
            if (k <= 0) return 0;
            if (Field.Boss != null) return System.Math.Min(requestedCount, k);
            return System.Math.Min(requestedCount, System.Math.Min(k, RemainingEnemySummonBudget));
        }

        internal void RecordNonBossEnemySpawned() => _totalSpawnedNonBossEnemies++;

        internal bool IsInEnemyReserveQueue(RuntimeEnemy enemy) => enemy != null && _enemyReserveSet.Contains(enemy);

        /// <summary>적 대기열(`Q`) 카운트 전용 경계를 설정한다 (`IMP-009` A안 호환). 일반·정예 전투에서는 `A + Q ≤ 10`을 유지한다.</summary>
        public void SetPendingEnemyQueueCount(int count)
        {
            if (IsReadOnlyCallback)
                throw new System.InvalidOperationException("cannot modify pending enemy queue count during read-only callback");
            if (IsSessionClosed || IsBattleEnded)
                throw new System.InvalidOperationException($"cannot modify pending enemy queue count after battle session {SessionId} has ended");
            if (count < 0) throw new System.ArgumentOutOfRangeException(nameof(count), count, "pending enemy queue count must be >= 0");
            if (count > RemainingEnemySummonBudget + (long)_pendingReserveEnemyCount)
            {
                throw new System.ArgumentOutOfRangeException(
                    nameof(count),
                    count,
                    $"non-boss enemy budget exceeded: A({_totalSpawnedNonBossEnemies}) + pending ({PendingEnemyCount - _pendingReserveEnemyCount + (long)count}) > {MaxNonBossEnemyBudget}");
            }
            if (count > 0 && _enemyReserveQueue.Count > 0)
                throw new System.InvalidOperationException("cannot mix count-only and actual enemy reserves");
            _pendingReserveEnemyCount = count;
            // RD04-Q13: 언제나 R ≤ Q 불변조건을 유지한다.
            while (Field.ReservedEnemySlotCount > PendingReserveEnemyCount)
            {
                if (!Field.TryDequeueReservedEnemySlot(out _, out _)) break;
            }
        }

        /// <summary>
        /// 일반·정예 전투의 적 대기열 뒤에 개체 1마리를 추가한다 (`RD04-Q01`·`Q02`·`Q10`, `IMP-015`).
        /// 보스전·보스 개체·사망/기등록/중복 개체·`A + Q ≥ 10` 초과 시 false로 거부한다.
        /// </summary>
        public bool TryEnqueueReserveEnemy(RuntimeEnemy enemy)
        {
            if (IsReadOnlyCallback)
                throw new System.InvalidOperationException("cannot enqueue reserve enemy during read-only callback");
            if (IsSessionClosed || IsBattleEnded)
                throw new System.InvalidOperationException($"cannot enqueue reserve enemy after battle session {SessionId} has ended");
            if (enemy == null || enemy.IsBoss || enemy.IsDead || Field.Boss != null || _pendingReserveEnemyCount > 0) return false;
            if (OfficialCombat?.Owns(enemy) == false) return false;
            if (enemy.EntityId.HasValue || Enemies.Contains(enemy) || _enemyReserveSet.Contains(enemy) || IsPendingWaveEnemy(enemy)) return false;
            if (_totalSpawnedNonBossEnemies + PendingEnemyCount >= MaxNonBossEnemyBudget) return false;
            _enemyReserveQueue.Enqueue(enemy);
            _enemyReserveSet.Add(enemy);
            return true;
        }

        /// <summary>순서를 유지해 여러 적을 대기열에 추가하고 성공 개수를 반환한다 (`RD04-Q02`·`Q10`).</summary>
        public int EnqueueReserveEnemies(System.Collections.Generic.IEnumerable<RuntimeEnemy> enemies)
        {
            if (enemies == null) return 0;
            int added = 0;
            foreach (var enemy in enemies)
            {
                if (TryEnqueueReserveEnemy(enemy)) added++;
            }
            return added;
        }

        /// <summary>
        /// 공식 편성 목록(일반·정예 1~10마리 또는 보스전)으로 전투 초기 배치 및 대기열을 초기화한다 (`RD04-Q01`·`Q02`·`Q10`, `IMP-015`).
        /// 일반·정예는 앞 `min(4, 편성 길이)`마리를 슬롯에 배치하고 나머지를 순서대로 대기열에 적재한다.
        /// </summary>
        public void InitializeEnemyFormation(System.Collections.Generic.IReadOnlyList<RuntimeEnemy> formation)
        {
            if (IsReadOnlyCallback)
                throw new System.InvalidOperationException("cannot initialize enemy formation during read-only callback");
            if (IsSessionClosed || IsBattleEnded)
                throw new System.InvalidOperationException($"cannot initialize enemy formation after battle session {SessionId} has ended");
            if (formation == null || formation.Count == 0)
                throw new System.ArgumentException("enemy formation must contain at least 1 enemy", nameof(formation));

            bool hasBoss = Field.Boss != null;
            var seen = new System.Collections.Generic.HashSet<RuntimeEnemy>();
            int nonBossCount = 0;
            for (int i = 0; i < formation.Count; i++)
            {
                var e = formation[i];
                if (e == null) throw new System.ArgumentException("enemy formation contains null entry", nameof(formation));
                if (!seen.Add(e)) throw new System.ArgumentException($"duplicate enemy instance {e.UnitId} in formation", nameof(formation));
                if (e.IsDead || e.EntityId.HasValue || Enemies.Contains(e) || _enemyReserveSet.Contains(e) || IsPendingWaveEnemy(e))
                    throw new System.ArgumentException($"enemy {e.UnitId} is already dead, placed, or queued", nameof(formation));
                if (e.IsBoss) hasBoss = true;
                else nonBossCount++;
            }

            if (!hasBoss && _pendingReserveEnemyCount > 0 && nonBossCount > Field.FreeUnreservedEnemySlotCount)
                throw new System.InvalidOperationException("cannot mix count-only and actual enemy reserves");

            if (!hasBoss && _totalSpawnedNonBossEnemies + PendingEnemyCount + nonBossCount > MaxNonBossEnemyBudget)
            {
                throw new System.ArgumentOutOfRangeException(
                    nameof(formation),
                    nonBossCount,
                    $"non-boss enemy formation exceeds budget {MaxNonBossEnemyBudget}: A({_totalSpawnedNonBossEnemies}) + pending ({PendingEnemyCount}) + new({nonBossCount})");
            }

            if (hasBoss)
            {
                // 보스전: 보스 본체 독립 배치 + 일반 하수인은 빈 슬롯(최대 4)만 배치, 대기열 없음 (`RD04-Q01`).
                for (int i = 0; i < formation.Count; i++)
                {
                    var e = formation[i];
                    if (e.IsBoss)
                    {
                        if (!Field.PlaceBoss(e, this))
                            throw new System.InvalidOperationException($"failed to place boss {e.UnitId}");
                    }
                    else
                    {
                        Field.PlaceEnemy(e, null, this);
                    }
                }
                return;
            }

            // 일반·정예 전투: 앞 min(빈 칸, 편성) 초기 배치 → 나머지 순서대로 대기열 적재 (`RD-04` §6.1).
            for (int i = 0; i < formation.Count; i++)
            {
                var e = formation[i];
                if (Field.HasFreeEnemySlot)
                {
                    if (!Field.PlaceEnemy(e, null, this))
                        throw new System.InvalidOperationException($"failed to place initial enemy {e.UnitId}");
                }
                else
                {
                    if (!TryEnqueueReserveEnemy(e))
                        throw new System.InvalidOperationException($"failed to enqueue reserve enemy {e.UnitId}");
                }
            }
        }

        /// <summary>
        /// 전투 중 적 추가 소환 1건 (`RD04-Q12`, `RD04-M01`·`M04`·`M06`, `T6-22`).
        /// 예약 슬롯을 침범하지 않으며 일반·정예는 `A + Q ≤ 10` 예산 안에서만 성공한다. 실패 시 이월 없이 false 반환.
        /// </summary>
        public bool TrySummonEnemy(RuntimeEnemy summoner, RuntimeEnemy minion)
        {
            if (IsReadOnlyCallback || IsSessionClosed || IsBattleEnded || Queue.EmergencyStopped) return false;
            if (minion == null || CalculateEnemySummonAllowance(1) <= 0) return false;
            if (!Field.PlaceEnemy(minion, null, this)) return false;

            var slot = Field.PositionOf(minion);
            int? summonSeq = null;
            if (Events.HasActiveJu && slot.HasValue)
            {
                int? cause = Events.CurrentCauseSequence;
                var ev = Events.RecordEvent(
                    stage: cause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary,
                    kind: BattleEventKind.UnitSummoned,
                    source: BattleEventSource.Summon,
                    causeSequence: cause,
                    actorEntityId: summoner?.EntityId,
                    targetEntityId: minion.EntityId,
                    afterValue: Turn,
                    detailCode: $"Summon:{slot.Value}:{minion.DataId}");
                summonSeq = ev.Sequence;
                Events.PushCause(ev.Sequence);
            }
            try
            {
                if (slot.HasValue) Triggers.RaiseEnemySpawned(this, minion, isReinforcement: false, slot.Value);
            }
            finally
            {
                if (summonSeq.HasValue) Events.PopCause(summonSeq.Value);
            }
            return true;
        }

        /// <summary>
        /// 복수 적 추가 소환 요청 (`RD04-Q12`, `T5-55`). `min(N, K, 예산)`만큼만 성공하고 나머지는 이월하지 않는다.
        /// </summary>
        public int TrySummonEnemies(RuntimeEnemy summoner, System.Collections.Generic.IReadOnlyList<RuntimeEnemy> minions)
        {
            if (minions == null || minions.Count == 0) return 0;
            int allowed = CalculateEnemySummonAllowance(minions.Count);
            int placed = 0;
            for (int i = 0; i < minions.Count && placed < allowed; i++)
            {
                if (TrySummonEnemy(summoner, minions[i])) placed++;
            }
            return placed;
        }

        /// <summary>
        /// 공식 즉시 충원 단계 (`RD05-F01~F06`, `RD05-F11`, `RD04-Q06~Q09`·`Q13`·`R01`, `IMP-015`).
        /// Main·Death·Trigger 3개 큐가 모두 비었을 때만 호출되며, 예약된 적 슬롯을 해제 순서대로 대기열 앞에서부터 채운다.
        /// 충원된 적은 등장 라운드 r을 기록해 이번 라운드에 일반 행동하지 않으며, 등장 효과만 Trigger 큐에 등록한다.
        /// </summary>
        internal void ProcessPendingReinforcements()
        {
            if (Queue.EmergencyStopped || IsSessionClosed || IsBattleEnded || Field.Boss != null || _enemyReserveQueue.Count == 0)
                return;

            // 1순위: 사망·칸 해제로 예약된 적 슬롯 전부를 해제 순서대로 충원 (`RD04-Q08`·`Q13`, `RD05-F03`).
            while (_enemyReserveQueue.Count > 0 && Field.ReservedEnemySlotCount > 0 && !Queue.EmergencyStopped)
            {
                if (!Queue.TryConsumeExecutionBudget("reinforcement")) return;
                if (!Field.TryPeekReservedEnemySlot(out var slot, out int? releaseCause)) break;
                if (!CompleteReinforcementPlacement(slot, releaseCause)) return;
            }

            if (OfficialCombat != null) return;

            // 예약 배치 뒤에 남은 대기열로 비예약 빈 슬롯을 채운다 (RD04-Q09·I03).
            while (_enemyReserveQueue.Count > 0 && Field.HasFreeEnemySlot && !Queue.EmergencyStopped)
            {
                if (!Queue.TryConsumeExecutionBudget("reinforcement")) return;
                var freeSlot = Field.FirstFreeEnemySlot();
                if (!freeSlot.HasValue || !CompleteReinforcementPlacement(freeSlot.Value, releaseCause: null)) return;
            }
        }

        private bool CompleteReinforcementPlacement(SlotPosition slot, int? releaseCause)
        {
            var enemy = _enemyReserveQueue.Peek();
            if (OfficialCombat?.CanEnterField(this, enemy.DataId) == false || !Field.PlaceReinforcementEnemy(enemy, slot, this))
            {
                Queue.EmergencyCleanup($"invalid reinforcement placement in slot {slot}");
                return false;
            }

            _enemyReserveQueue.Dequeue();
            _enemyReserveSet.Remove(enemy);

            int? reinforceSeq = null;
            if (Events.HasActiveJu)
            {
                // RD04-R01: 충원의 원인은 그 칸을 비운 칸 해제 사건(D). RD04-Q05: 배치 뒤 남은 수만 담고 대기 적의 종류와 순서는 담지 않는다.
                int? cause = (releaseCause.HasValue && Events.ContainsEventInActiveJu(releaseCause.Value))
                    ? releaseCause
                    : Events.CurrentCauseSequence;
                var ev = Events.RecordEvent(
                    stage: cause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary,
                    kind: BattleEventKind.UnitSummoned,
                    source: BattleEventSource.Summon,
                    causeSequence: cause,
                    targetEntityId: enemy.EntityId,
                    afterValue: Turn,
                    detailCode: $"Reinforce:{slot}:{enemy.DataId}",
                    remainingReserve: _enemyReserveQueue.Count);
                reinforceSeq = ev.Sequence;
                Events.PushCause(ev.Sequence);
            }
            try
            {
                Triggers.RaiseEnemySpawned(this, enemy, isReinforcement: true, slot);
            }
            finally
            {
                if (reinforceSeq.HasValue) Events.PopCause(reinforceSeq.Value);
            }
            return true;
        }

        /// <summary>
        /// 일반·정예 전투의 정상 정착 불변조건(`RD04-I01`·`I03`·`I04`, `RD04-Q09`·`Q10`)을 검증한다.
        /// 비상 중단·세션 종료 정리 상태에는 적용하지 않는다 (`RD04-I00`).
        /// </summary>
        public bool VerifyReinforcementInvariants(out string failureReason)
        {
            failureReason = null;
            if (Field.Boss != null) return true; // 보스전은 대기열·A+Q≤10 예산 제외
            if (_totalSpawnedNonBossEnemies + PendingEnemyCount > MaxNonBossEnemyBudget)
            {
                failureReason = $"A({_totalSpawnedNonBossEnemies}) + pending enemies ({PendingEnemyCount}) > {MaxNonBossEnemyBudget}";
                return false;
            }
            if (Field.OccupiedEnemySlotCount > BattleField.EnemySlotCount)
            {
                failureReason = $"occupied enemy slots {Field.OccupiedEnemySlotCount} > {BattleField.EnemySlotCount}";
                return false;
            }
            if (Field.ReservedEnemySlotCount > PendingReserveEnemyCount)
            {
                failureReason = $"reserved enemy slots R={Field.ReservedEnemySlotCount} exceed Q={PendingReserveEnemyCount}";
                return false;
            }
            if (_pendingReserveEnemyCount == 0 && Field.ReservedEnemySlotCount != 0)
            {
                failureReason = $"reserved enemy slots R={Field.ReservedEnemySlotCount} must be 0 at settlement";
                return false;
            }
            if (OfficialCombat == null && _enemyReserveQueue.Count > 0 && Field.OccupiedEnemySlotCount != BattleField.EnemySlotCount)
            {
                failureReason = $"Q={_enemyReserveQueue.Count} > 0 requires all {BattleField.EnemySlotCount} enemy slots occupied (actual {Field.OccupiedEnemySlotCount})";
                return false;
            }
            return true;
        }

        /// <summary>다음 Wave 적을 예약한다 (전투를 만드는 쪽이 Encounters 순서대로). 배치는 중간 Wave를 끝낸 턴 종료 뒤 (D-72).</summary>
        public void QueueWave(params RuntimeEnemy[] enemies)
        {
            if (BlocksNormalInput || IsReadOnlyCallback)
                throw new System.InvalidOperationException("cannot queue a wave outside active battle setup or execution");
            if (enemies == null || enemies.Length == 0 || enemies.Length > BattleField.EnemySlotCount)
                throw new System.ArgumentException("wave must fit on the enemy field", nameof(enemies));
            if (enemies.Length > RemainingEnemySummonBudget)
                throw new System.ArgumentException("wave exceeds enemy budget", nameof(enemies));
            var seen = new System.Collections.Generic.HashSet<RuntimeEnemy>();
            foreach (var enemy in enemies)
            {
                if (enemy == null || enemy.IsBoss || enemy.IsDead || enemy.EntityId.HasValue
                    || IsInEnemyReserveQueue(enemy) || IsPendingWaveEnemy(enemy) || !seen.Add(enemy))
                    throw new System.ArgumentException("wave contains an invalid or already queued enemy", nameof(enemies));
            }
            _pendingWaves.Add((RuntimeEnemy[])enemies.Clone());
        }

        internal bool IsPendingWaveEnemy(RuntimeEnemy enemy)
        {
            foreach (var wave in _pendingWaves)
                if (System.Array.IndexOf(wave, enemy) >= 0) return true;
            return false;
        }

        /// <summary>D-72: 토큰 제거·적 칸 비우기(StartNextWave) → 예약한 적을 빈 칸 앞쪽부터 배치.</summary>
        private void AdvanceWaveIfReady()
        {
            if (IsBattleEnded || IsSessionClosed || LivingEnemyCount != 0 || PendingReserveEnemyCount != 0 || _pendingWaves.Count == 0) return;
            StartNextWave();
            if (Queue.EmergencyStopped)
            {
                EvaluateOutcome();
                return;
            }
            var next = _pendingWaves[0];
            foreach (var enemy in next)
            {
                if (!enemy.IsDead && !enemy.EntityId.HasValue) continue;
                Queue.EmergencyCleanup($"invalid legacy wave enemy {enemy.UnitId}");
                EvaluateOutcome();
                return;
            }
            _pendingWaves.RemoveAt(0);
            for (int i = 0; i < next.Length; i++)
            {
                if (Field.PlaceEnemy(next[i], null, this)) continue;
                var unplaced = new RuntimeEnemy[next.Length - i];
                System.Array.Copy(next, i, unplaced, 0, unplaced.Length);
                _pendingWaves.Insert(0, unplaced);
                Queue.EmergencyCleanup($"invalid placement for legacy wave enemy {next[i].UnitId}");
                EvaluateOutcome();
                return;
            }
            Log($"[WAVE] next wave {next.Length} enemies, {_pendingWaves.Count} left");
        }

        /// <summary>
        /// Wave 정리 (`09` §6, `03` §2): 토큰은 RemoveTokenAction으로 제거(사망 아님), 몬스터는 HP·상태·위치 유지, 적 칸 비움.
        /// 예약한 Wave(<see cref="QueueWave"/>)는 턴 종료가 이것을 부른 뒤 배치한다. Crystal 리셋·Draw 5는 다음 턴 시작이 한다 (D-72).
        /// </summary>
        public void StartNextWave()
        {
            if (BlocksNormalInput) return;
            foreach (var a in Allies.ToArray())
            {
                if (a.IsToken) Queue.EnqueueMain(new RemoveTokenAction { Token = a });
            }
            Queue.Process();
            if (Queue.EmergencyStopped) return;
            Field.ResetForNextWave(this);
            var boss = Field.Boss;
            Enemies.Clear();
            if (boss != null) Enemies.Add(boss);
        }

        /// <summary>
        /// 전장 개체를 퇴역시키고 그 원천의 구독 몫을 해제한다 (`RD-10` S03). 사망 경로면 이미 정해진 사망·처치 효과 구독은 남기고
        /// 살아 있는 지속 구독만 해제한다. 비사망 제거(융합 재료 `RD-09` F08, 토큰 제거)는 사망 사건이 없으므로 원천 구독을 모두 해제한다.
        /// 다른 원천의 구독과 대상의 독립 상태는 건드리지 않는다.
        /// </summary>
        internal void RetireUnitAndReleaseSources(RuntimeUnit unit)
        {
            Ids.RetireUnit(unit);
            Triggers.ReleaseSource(unit, livingOnly: unit.IsDead);
        }

        internal void RemoveUnit(RuntimeUnit unit)
        {
            RemoveUnitAndReleaseSlot(unit, out _, out _, out _);
        }

        /// <summary>
        /// 전장에서 개체를 제거하고 슬롯을 해제한다 (`RD05-F08` 3, `RD04-Q13`).
        /// 일반·정예 전투에서 적 슬롯이 비워지고 대기열 `Q - R > 0`이면 해당 칸을 충원 예약(`R`)으로 보호한다.
        /// 이미 제거된 개체의 중복 제거·중복 Graveyard 등록을 방지한다.
        /// </summary>
        internal bool RemoveUnitAndReleaseSlot(
            RuntimeUnit unit,
            out SlotPosition? releasedSlot,
            out bool wasBoss,
            out bool reservedForReinforcement)
        {
            releasedSlot = null;
            wasBoss = false;
            reservedForReinforcement = false;
            if (unit == null) return false;

            bool removedFromField = Field.Remove(unit, out releasedSlot, out wasBoss);
            if (removedFromField && !wasBoss && releasedSlot.HasValue
                && unit is RuntimeEnemy enemy && !enemy.IsBoss
                && Field.Boss == null
                && PendingReserveEnemyCount - Field.ReservedEnemySlotCount > 0)
            {
                reservedForReinforcement = Field.TryReserveEnemySlot(releasedSlot.Value);
            }
            RetireUnitAndReleaseSources(unit);
            bool removedFromList = unit is RuntimeMonster m ? Allies.Remove(m) : unit is RuntimeEnemy e && Enemies.Remove(e);
            if ((removedFromList || removedFromField) && !(unit is RuntimeMonster token && token.IsToken)
                && !Graveyard.Contains(unit))
            {
                Graveyard.Add(unit);
            }
            return removedFromField || removedFromList;
        }

        /// <summary>현재 상태로 승패 판정 (플레이어·적 목록 사용).</summary>
        public BattleOutcome EvaluateOutcome()
        {
            int playerHp = Player != null ? (Player.IsDead ? 0 : Player.CurrentHP) : 1;
            return EvaluateOutcome(playerHp, LivingEnemyCount);
        }

        /// <summary>
        /// RD05-V02 종료 조건이 이미 충족됐는지 (결과를 확정하지 않는 조회, `RD-09` E02·E03). 플레이어 사망, 비상 중단,
        /// 보스 본체 처치, 또는 남은 적·대기열·충원 예약이 모두 없음. 결과 확정은 JU ④만 한다.
        /// </summary>
        internal bool IsEndConditionMet()
        {
            if (Outcome != BattleOutcome.None || Queue.EmergencyStopped) return true;
            if (Player != null && (Player.IsDead || Player.CurrentHP <= 0)) return true;
            if (IsBossDefeated()) return true;
            return HasAnyEnemyRecord() && LivingEnemyCount <= 0 && !HasPendingEnemies && Field.ReservedEnemySlotCount == 0;
        }

        private bool HasAnyEnemyRecord()
        {
            if (Field.Boss != null) return true;
            if (Enemies.Count > 0) return true;
            foreach (var u in Graveyard)
                if (u is RuntimeEnemy) return true;
            return false;
        }

        /// <summary>
        /// 보스 전투에서 독립 보스 본체가 사망 확정되었는지 (`IMP-009` C안, `RD-05` `RD05-V02`, IMP-010).
        /// 일반 적 전투에서는 항상 false. 하수인 생존과 무관하게 본체 사망이면 true.
        /// </summary>
        private bool IsBossDefeated()
        {
            if (Field.Boss != null) return Field.Boss.IsDead;
            bool hasBoss = false;
            foreach (var e in Enemies)
            {
                if (!e.IsBoss) continue;
                hasBoss = true;
                if (!e.IsDead) return false;
            }
            if (!hasBoss)
            {
                foreach (var u in Graveyard)
                {
                    if (u is RuntimeEnemy deadEnemy && deadEnemy.IsBoss)
                    {
                        hasBoss = true;
                        break;
                    }
                }
            }
            return hasBoss;
        }

        private int _playerPhaseEndedOnTurn = -1;
        private int _roundEndedOnTurn = -1;

        public void BeginTurn()
        {
            if (BlocksNormalInput) return;
            // 라운드 번호는 플레이어 턴 시작에서만 증가 (SAFE-011-01, RD05-R12).
            Turn++;
            OfficialRelicEffects.OnRoundStart(this);
            _deathDrawWatchers.RemoveAll(w => w.turn < Turn);
            // U·X 초기화. M(InherentMultiAttackBonus)은 유지 (`RD05-N05`).
            // X는 플레이어 턴 종료에서도 소멸한다 (`RD05-N06`, FIX-011-02).
            foreach (var a in Allies)
            {
                a.AttacksConsumedThisTurn = 0;
                a.BonusAttacksThisTurn = 0;
            }
            foreach (var u in LivingUnits()) u.Statuses.PromoteEnemyPhaseShield();
            State = BattleState.PlayerPhase;
        }

        /// <summary>전투에 있는 살아 있는 유닛 전부 (아군 Front→Back 순서는 슬롯 구현 #42에서, 지금은 목록 순서).</summary>
        private System.Collections.Generic.List<RuntimeUnit> LivingUnits()
        {
            var list = new System.Collections.Generic.List<RuntimeUnit>();
            foreach (var a in Allies) if (!a.IsDead) list.Add(a);
            foreach (var e in Enemies) if (!e.IsDead) list.Add(e);
            if (Player != null && !Player.IsDead) list.Add(Player);
            return list;
        }

        /// <summary>
        /// 턴 종료 (`06` §13.1): Burn·Poison 틱 → Burn −1·Shield 소멸·지속 턴 감소 → 손패 버림 → 승패 판정.
        /// </summary>
        /// <summary>
        /// 지속 피해 (`RD-10` T01). 시작 시점의 대상·수명 번호·피해량을 고정하고 아군 → 적(등장 순) → 플레이어,
        /// 개체별 Burn → Poison 순으로 하나씩 처리한다. 실제 적용한 Burn의 수명 번호를 돌려준다.
        /// </summary>
        private System.Collections.Generic.Dictionary<RuntimeUnit, int> RunStatusTicks(System.Collections.Generic.List<RuntimeUnit> units)
        {
            var candidates = units
                .OrderBy(u => u is RuntimeMonster ? 0 : u is RuntimeEnemy ? 1 : 2)
                .ThenBy(u => u.EntityId?.Sequence ?? int.MaxValue)
                .SelectMany(u => new[] { StatusType.Burn, StatusType.Poison }
                    .Where(u.Statuses.Has)
                    .Select(dot => (unit: u, id: u.EntityId, dot, key: u.Statuses.LifetimeKey(dot), damage: u.Statuses.Stacks(dot),
                        attribution: u.Statuses.DamageAttribution(dot))))
                .ToList();
            var tickedBurn = new System.Collections.Generic.Dictionary<RuntimeUnit, int>();
            foreach (var c in candidates)
            {
                if (Queue.EmergencyStopped) break;
                // 대상 실행 ID와 상태 수명 키가 모두 후보 때와 같아야 한다 (`RD-10` T01, S03).
                if (c.unit.IsDead || !Equals(c.unit.EntityId, c.id) || c.unit.Statuses.LifetimeKey(c.dot) != c.key) continue;
                Queue.EnqueueMain(new DamageAction { Target = c.unit, BaseDamage = c.damage, IsStatusTick = true, DotType = c.dot, StatusTickAttribution = c.attribution });
                if (c.dot == StatusType.Burn) tickedBurn[c.unit] = c.key;
                Queue.Process();
            }
            return tickedBurn;
        }

        /// <summary>상태·Shield 변화 사건. 판정 단위 밖(셋업·테스트)에서는 남기지 않는다.</summary>
        internal void RecordStatusChanged(RuntimeUnit target, string detail, int delta, int after)
        {
            if (!Events.HasActiveJu || IsReadOnlyCallback) return;
            int? cause = Events.CurrentCauseSequence;
            var origin = CurrentOrigin; // 출처를 알면 그대로, 모르면 System
            Events.RecordEvent(cause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary,
                BattleEventKind.StatusChanged, origin?.Source ?? BattleEventSource.System, cause,
                actorEntityId: origin?.Actor?.EntityId, targetEntityId: target.EntityId,
                cardInstanceId: origin?.CardInstanceId, deltaValue: delta, afterValue: after, detailCode: detail);
        }

        /// <summary>실행 중인 효과의 출처 (<see cref="StatusOrigin"/>).</summary>
        internal StatusOrigin CurrentOrigin { get; set; }

        internal void RunWithOrigin(StatusOrigin origin, System.Action body) =>
            RunWithOrigin(origin, origin?.Source == BattleEventSource.EnemyAction
                ? new BattleMeasurementSource(BattleMeasurementSourceKind.Enemy, origin.Actor?.DataId, origin.Actor?.EntityId?.Sequence)
                : CurrentMeasurementSource, body);

        /// <summary><paramref name="measured"/>는 관측자에게만 전달하는 이름표다. 사건 출처와 규칙은 <paramref name="origin"/>만 쓴다.</summary>
        internal void RunWithOrigin(StatusOrigin origin, BattleMeasurementSource measured, System.Action body)
        {
            var previous = CurrentOrigin;
            var previousMeasured = CurrentMeasurementSource;
            CurrentOrigin = origin;
            CurrentMeasurementSource = measured;
            try { body(); }
            finally
            {
                CurrentOrigin = previous;
                CurrentMeasurementSource = previousMeasured;
            }
        }

        /// <summary>
        /// 기간형 ATK 버프 (`RD-10` §2 전투형 버프, T21-09). 살아 있는 아군에게 같은 정의는 하나만 걸린다.
        /// </summary>
        public bool TryApplyTimedAttackBuff(RuntimeMonster target, string definitionId, int amount, int rounds)
        {
            if (amount <= 0 || rounds <= 0 || string.IsNullOrEmpty(definitionId) || IsBattleEnded
                || !IsValidLiveUnit(target, requireTargetable: false) || !Allies.Contains(target)) return false;
            return target.Statuses.AddTimedAttackBuff(definitionId, amount, rounds, this);
        }

        private readonly System.Collections.Generic.List<System.Action> _beforeTurnEndTicks = new System.Collections.Generic.List<System.Action>();
        private readonly System.Collections.Generic.List<System.Action> _afterTurnEndTicks = new System.Collections.Generic.List<System.Action>();

        internal void BeforeTurnEndTicks(System.Action action) => _beforeTurnEndTicks.Add(action);
        internal void AfterTurnEndTicks(System.Action action) => _afterTurnEndTicks.Add(action);

        /// <summary>
        /// 플레이어 턴 종료 효과 (단계 6): 손패 처리 + X 소멸. DoT·Shield 만료는 <see cref="EndRound"/> (`RD05` §3.2, TURN-011-05, FIX-011-02).
        /// 동일 라운드 중복 호출은 무시한다 (FIX-011-01, SAFE-011-09).
        /// </summary>
        public BattleOutcome EndPlayerPhase()
        {
            if (BlocksNormalInput) return Outcome;
            if (_playerPhaseEndedOnTurn == Turn) return Outcome;
            _playerPhaseEndedOnTurn = Turn;
            // RD05-N06: 추가 공격 X는 획득한 플레이어 턴 종료 시 소멸. M·U는 유지(U는 다음 턴 시작에 초기화).
            foreach (var a in Allies)
                a.BonusAttacksThisTurn = 0;
            Queue.Process();
            if (!Queue.EmergencyStopped && Player != null) Player.Deck.EndTurn();
            bool canResolveOutcome = Queue.EmergencyStopped
                || (Player != null && (Player.IsDead || Player.CurrentHP <= 0))
                || HasAnyEnemyRecord();
            return canResolveOutcome ? EvaluateOutcome() : Outcome;
        }

        /// <summary>
        /// 라운드 종료 효과 (단계 9): Burn·Poison 틱 → Shield 소멸·지속 턴 감소 (`RD05` §3.2).
        /// 손패 처리는 <see cref="EndPlayerPhase"/>에서만 한다 (SAFE-011-09).
        /// 동일 라운드 중복 호출은 무시한다 (FIX-011-01).
        /// </summary>
        public BattleOutcome EndRound()
        {
            if (BlocksNormalInput) return Outcome;
            if (_roundEndedOnTurn == Turn) return Outcome;
            _roundEndedOnTurn = Turn;
            State = BattleState.TurnEnd;
            OfficialRelicEffects.BeforePoisonTicks(this);
            MonsterEffects.BeforeStatusTicks(this);
            foreach (var action in _beforeTurnEndTicks) action();
            _beforeTurnEndTicks.Clear();
            Queue.Process();
            var units = LivingUnits();
            var tickedBurn = RunStatusTicks(units);
            foreach (var u in units)
                if (!u.IsDead) u.Statuses.ExpireAtTurnEnd(tickedBurn.TryGetValue(u, out int key) ? key : 0);
            foreach (var e in Enemies) e.ExpireExecuteAura(Turn);
            foreach (var action in _afterTurnEndTicks) action();
            _afterTurnEndTicks.Clear();
            // RD-09 E02·E03: 지속 피해·만료와 그 파생 Death·Trigger를 모두 처리한 뒤 진화 후보를 정한다.
            Queue.Process();
            EvolutionRules.RunRoundEndPhase(this);
            // IMP-089 F17: 진화 판정과 파생 처리 뒤 미소비 등록 만료 (`AfterRoundEndEvolution`).
            ExpireRoundEvolutionRegistrations();
            Traps.ExpireAtRoundEnd();
            // 라운드 수만으로 승패를 열지 않는다 (RD05-L01). HP·적·비상 중단만 본다.
            bool canResolveOutcome = Queue.EmergencyStopped
                || (Player != null && (Player.IsDead || Player.CurrentHP <= 0))
                || HasAnyEnemyRecord();
            if (canResolveOutcome) EvaluateOutcome();
            // JU 경로는 최종 큐 처리와 승패 판정 뒤에 다음 Wave를 배치한다 (D-72).
            if (!Events.HasActiveJu) AdvanceWaveIfReady();
            return Outcome;
        }

        /// <summary>
        /// 레거시 호환: 손패 처리(<see cref="EndPlayerPhase"/>) + 라운드 종료(<see cref="EndRound"/>).
        /// TurnFlow는 단계를 나눠 각각 호출한다.
        /// </summary>
        public BattleOutcome EndTurn()
        {
            if (BlocksNormalInput) return Outcome;
            EndPlayerPhase();
            if (IsBattleEnded) return Outcome;
            return EndRound();
        }

        /// <summary>
        /// 전투가 끝나면 상태이상을 전부 지운다 (Poison 포함, D-08). Wave 전환에서는 부르지 않는다.
        /// 전투가 이미 종료(승리·패배·비상 중단)된 상태이면 세션 수명 정리(<see cref="CloseSession"/>)도 멱등하게 수행한다 (`IMP-009`).
        /// 활성 JU·큐 처리·읽기 전용 콜백 중 재진입은 거부한다 (`FIX-009-03`).
        /// </summary>
        public void EndBattleCleanup()
        {
            if (IsReadOnlyCallback)
                throw new System.InvalidOperationException("cannot run battle cleanup during read-only callback");
            if (Events.HasActiveJu)
                throw new System.InvalidOperationException("cannot run battle cleanup while a judgment unit is active");
            if (Queue.IsProcessing)
                throw new System.InvalidOperationException("cannot run battle cleanup while action queue is processing");
            ClearBattleTemporaryState();
            if (IsBattleEnded) CloseSession();
        }

        private void ClearBattleTemporaryState()
        {
            foreach (var a in Allies) a.Statuses.ClearAll();
            foreach (var e in Enemies) e.Statuses.ClearAll();
            // 사망해 Graveyard로 옮긴 독립 보스·유닛 상태이상도 전투 종료 시 정리 (FIX-010-01, D-08).
            foreach (var u in Graveyard) u.Statuses.ClearAll();
            if (Player != null)
            {
                Player.Statuses.ClearAll();
                Player.NextTurnCrystal = 0; // 다음 턴 Crystal은 전투 안에서만 (D-70)
                Player.CorruptChaliceBurn = 0;
                Player.Deck?.ClearBattleCardModifiers();
            }
            OfficialRelicEffects.ClearBattleReservations(this);
            PendingDeathCrownDamage = 0;
            _activeBossDebuffs.Clear();
            ClearPendingChoices();
            PendingDiscards = 0;
        }

        private void CleanupVolatileBattleHooks()
        {
            ClearPendingChoices();
            PendingDiscards = 0;
            _deathDrawWatchers.Clear();
            _beforeTurnEndTicks.Clear();
            _afterTurnEndTicks.Clear();
            _intentEntries.Clear();
            _brains.Clear();
            _bossBrains.Clear();
            OfficialCombat = null;
            _pendingWaves.Clear();
            _enemyReserveQueue.Clear();
            _enemyReserveSet.Clear();
            _pendingReserveEnemyCount = 0;
            Field.ClearEnemySlotReservations();
            Queue.ClearPending();
        }

        /// <summary>
        /// 전투 세션을 멱등하게 종료하고 구독·워처·대기 큐·선택 요청·세션 ID 수명을 정리한다 (`IMP-009`, `RD-02` §4·§8).
        /// 결과 화면·진단·최종 JU 배치 조회에 필요한 Outcome·State·HP·Events 기록은 보존한다.
        /// 활성 JU·큐 처리·읽기 전용 콜백 중 재진입은 거부한다 (`FIX-009-03`).
        /// </summary>
        public void CloseSession()
        {
            if (IsReadOnlyCallback)
                throw new System.InvalidOperationException("cannot close battle session during read-only callback");
            if (Events.HasActiveJu)
                throw new System.InvalidOperationException("cannot close battle session while a judgment unit is active");
            if (Queue.IsProcessing)
                throw new System.InvalidOperationException("cannot close battle session while action queue is processing");
            if (_sessionClosed) return;
            _sessionClosed = true;
            Traps.Clear(); // 포기처럼 승패 확정 없이 끝난 전투 (DC-TRP-07 ③)
            ClearBattleTemporaryState();
            _echoReservations.Clear();
            _bossCurseExecutions.Clear();
            if (_player != null && _player.Deck != null)
            {
                _player.Deck.DrawResolved -= ResolveDraw;
                _player.Deck.HandOverflow -= RecordHandOverflow;
                _player.Deck.EchoUseFinished -= ReserveEcho;
                _player.Deck.TemporaryCardRemoved -= RecordTemporaryCardRemoval;
                _player.Deck.KeywordCardMoved -= RecordKeywordMove;
                _player.Deck.DeathMarkCleared -= RecordDeathMarkRemoved;
                _player.Deck.ClearDeathMarks();
                _player.Deck.RemoveBattleGeneratedCards();
            }
            CleanupVolatileBattleHooks();
            ClearActiveJuDeathRecords();
            ClearPendingFloorDebuffCandidates();
            _activeBattleNodeBuffs.Clear();
            _activeBattleFloorDebuffs.Clear();
            _activeBossDebuffs.Clear();
            AttackBonuses.Clear();
            OfficialRelicEffects.Clear(this);
            Triggers.ClearAllSubscriptions();
            // 독립 보스 필드 참조 정리. Enemies/Graveyard·Events·Outcome은 진단·결과 화면용으로 유지 (FIX-010-01).
            Field.ClearSessionBossReference();
            Ids.EndSession();
        }

        private void ConfirmOutcome(BattleOutcome outcome)
        {
            Outcome = outcome;
            State = BattleState.End;
            ClearPendingChoices();
            PendingDiscards = 0;
            Traps.Clear();
        }

        /// <summary>
        /// 승패 판정 진입점 (`06` §13.1 끝, `RD-01` D-91, `RD-05` §11).
        /// 우선순위: EmergencyStopped → Defeat(플레이어 사망 확정) → Victory(보스 본체 사망 또는 일반 적 전멸·대기열 0).
        /// 라운드 수 강제 패배는 없다 (`RP-06` F26, `RD05-L01`, IMP-011).
        /// 읽기 전용 콜백이나 큐 처리·JU ④ 이전의 불안정 경계에서는 정상 승패를 조기 확정하지 않는다 (`IMP-009` `LIFE-009-02`, `FIX-009-01`).
        /// </summary>
        public BattleOutcome EvaluateOutcome(int playerHp, int livingEnemies)
        {
            if (IsReadOnlyCallback || IsAbandoned) return Outcome;
            if (Queue.EmergencyStopped)
            {
                ConfirmOutcome(BattleOutcome.EmergencyStopped);
                return Outcome;
            }
            if (Outcome != BattleOutcome.None) return Outcome;
            if (Queue.HasPendingActions || Queue.IsProcessing || (Events.HasActiveJu && !_inJudgmentSettlement))
                return Outcome;
            if (playerHp <= 0 || (Player != null && Player.IsDead))
            {
                if (Player != null && playerHp <= 0) Player.MarkDead();
                ConfirmOutcome(BattleOutcome.Defeat);
                return Outcome;
            }
            if (IsBossDefeated() || (livingEnemies <= 0 && !HasPendingEnemies && Field.ReservedEnemySlotCount == 0))
            {
                ConfirmOutcome(BattleOutcome.Victory);
                return Outcome;
            }
            return Outcome;
        }
    }
}
