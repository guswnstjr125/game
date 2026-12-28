using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    /// <summary>
    /// 단일 공식 전투 세션에 대한 단계별 실행 어댑터 (IMP-060).
    /// 공식 <see cref="BattleScreenSession"/>·<see cref="CardInputFlow"/>·<see cref="AutoAttackPlanner"/>·<see cref="TrapZone"/>을
    /// 직접 호출하며 Core 규칙을 복제하거나 우회하지 않는다.
    /// </summary>
    public sealed class OfficialBattleSessionAdapter
    {
        public const int AutoAttackStepSafetyLimit = 1000;

        private readonly RunState _run;
        private readonly BattleScreenSession _session;
        private readonly string _encounterId;
        private readonly string _contentFingerprint;
        private readonly RecordingBattleEventSink _events;
        private string _lastAutoAttackerId;

        public BattleScreenSession Session => _session;
        public BattleContext Context => _session.Context;
        public RecordingBattleEventSink Events => _events;
        public int AutoAttackStepsExecuted { get; private set; }
        public AutoAttackStop LastAutoAttackStop { get; private set; } = AutoAttackStop.None;
        public int CommandsExecuted { get; private set; }

        public OfficialBattleSessionAdapter(RunState run, BattleScreenSession session, string encounterId, string contentFingerprint)
        {
            _run = run ?? throw new ArgumentNullException(nameof(run));
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _encounterId = encounterId ?? string.Empty;
            _contentFingerprint = contentFingerprint ?? string.Empty;
            _events = new RecordingBattleEventSink();
            var existingSink = _session.Context.EventSink;
            _session.Context.EventSink = existingSink == null
                ? (IBattleEventSink)_events
                : new FanoutEventSink(existingSink, _events);
        }

        public OfficialSimState CaptureState()
        {
            var snap = _session.Capture();
            var battleState = new OfficialSimBattleState(_encounterId, snap);
            var phase = snap.Outcome != BattleOutcome.None || _session.IsClosed
                ? OfficialSimPhase.Terminal
                : (snap.WaitingDiscard || snap.ChoiceRequestId.HasValue)
                    ? OfficialSimPhase.BattleChoice
                    : OfficialSimPhase.Battle;

            return new OfficialSimState(
                phase: phase,
                classId: _run.StartClass,
                seed: _run.RngSeed,
                contentFingerprint: _contentFingerprint,
                floor: _run.Floor,
                node: _run.Node,
                currentNodeId: _run.CurrentNodeId,
                currentNodeKind: _run.Map != null ? _run.Map.KindAt(_run.Floor, _run.Node) : NodeKind.Battle,
                hp: snap.Hp,
                maxHp: snap.MaxHp,
                gold: _run.Gold,
                runOutcome: _run.Outcome,
                deck: _run.Deck.Select(c => new OfficialSimCardView(c.InstanceId, c.CardId)).ToArray(),
                relics: _run.Relics.ToArray(),
                visitedNodeIds: _run.VisitedNodeIds.ToArray(),
                clearedFloors: OfficialCoreSimulator.OfficialClearedFloors(_run),
                battle: battleState);
        }

        public IReadOnlyList<OfficialSimCommand> GetLegalCommands(bool includeForfeit = true) =>
            OfficialCommandEnumerator.EnumerateBattle(_session, includeForfeit, _lastAutoAttackerId);

        /// <summary>
        /// 현재 합법 명령 집합에 속한 명령만 실행한다.
        /// 합법 명령 목록에 없거나 Core가 거부하면 상태를 변경하지 않고 <see cref="OfficialSimOutcome.IllegalCommand"/>를 반환한다.
        /// </summary>
        public OfficialSimOutcome TryExecute(
            OfficialSimCommand command,
            IReadOnlyList<OfficialSimCommand> legalCommands,
            out string detail)
        {
            detail = null;
            if (IsEmergencyState())
            {
                detail = _session.Faulted ? "BATTLE_COMMAND_FAULT" : "BATTLE_EMERGENCY_STOPPED";
                return OfficialSimOutcome.SimulationError;
            }
            if (command == null || legalCommands == null || !legalCommands.Any(c => c.Equals(command)))
            {
                detail = command == null ? "NullCommand" : "NotInLegalCommands:" + command.Key;
                return OfficialSimOutcome.IllegalCommand;
            }

            try
            {
                switch (command.Kind)
                {
                    case OfficialSimCommandKind.PlayCard:
                    {
                        var flow = OfficialCommandEnumerator.RebuildCardFlow(_session, command);
                        if (flow == null || !_session.TryPlay(flow))
                        {
                            detail = "CoreRejectedPlayCard:" + command.Key;
                            return OfficialSimOutcome.IllegalCommand;
                        }
                        _lastAutoAttackerId = null;
                        CommandsExecuted++;
                        break;
                    }
                    case OfficialSimCommandKind.Attack:
                    {
                        if (!_session.TryAttack(command.AttackerUnitId, command.TargetUnitId))
                        {
                            detail = "CoreRejectedAttack:" + command.Key;
                            return OfficialSimOutcome.IllegalCommand;
                        }
                        _lastAutoAttackerId = command.AttackerUnitId;
                        CommandsExecuted++;
                        break;
                    }
                    case OfficialSimCommandKind.AutoAttackStep:
                    {
                        var step = _session.StepAutoAttack(_lastAutoAttackerId);
                        LastAutoAttackStop = step.Stop;
                        if (step.Stop != AutoAttackStop.None)
                        {
                            if (step.Stop == AutoAttackStop.EmergencyStopped)
                            {
                                detail = "AutoAttackEmergencyStopped";
                                return OfficialSimOutcome.SimulationError;
                            }
                            detail = "AutoAttackRejected:" + step.Stop;
                            return OfficialSimOutcome.IllegalCommand;
                        }
                        AutoAttackStepsExecuted++;
                        _lastAutoAttackerId = step.Attacker.UnitId;
                        CommandsExecuted++;
                        break;
                    }
                    case OfficialSimCommandKind.AutoAttackAll:
                    {
                        var autoRun = RunAutoAttackAll();
                        LastAutoAttackStop = autoRun.StopReason;
                        if (autoRun.ExecutedPairs.Count == 0 && autoRun.StopReason != AutoAttackStop.EmergencyStopped)
                        {
                            detail = "AutoAttackNoStep:" + autoRun.StopReason;
                            return OfficialSimOutcome.IllegalCommand;
                        }
                        CommandsExecuted++;
                        if (autoRun.StopReason == AutoAttackStop.EmergencyStopped)
                        {
                            detail = "AutoAttackEmergencyStopped";
                            return OfficialSimOutcome.SimulationError;
                        }
                        if (autoRun.HitSafetyCap)
                        {
                            detail = "AutoAttackSafetyCap";
                            return OfficialSimOutcome.Unfinished;
                        }
                        break;
                    }
                    case OfficialSimCommandKind.EndTurn:
                    {
                        if (!_session.TryEndTurn())
                        {
                            detail = "CoreRejectedEndTurn";
                            return OfficialSimOutcome.IllegalCommand;
                        }
                        _lastAutoAttackerId = null;
                        CommandsExecuted++;
                        break;
                    }
                    case OfficialSimCommandKind.ResolveDiscard:
                    {
                        if (!_session.TryDiscard(command.CardInstanceId))
                        {
                            detail = "CoreRejectedDiscard:" + command.CardInstanceId;
                            return OfficialSimOutcome.IllegalCommand;
                        }
                        _lastAutoAttackerId = null;
                        CommandsExecuted++;
                        break;
                    }
                    case OfficialSimCommandKind.Forfeit:
                    {
                        var abandon = RunBattle.Forfeit(_run, _session.Context);
                        if (abandon != BattleAbandonStatus.Accepted)
                        {
                            detail = "CoreRejectedForfeit:" + abandon;
                            return OfficialSimOutcome.IllegalCommand;
                        }
                        _session.Close();
                        CommandsExecuted++;
                        return OfficialSimOutcome.Forfeited;
                    }
                    default:
                        detail = "UnsupportedBattleCommand:" + command.Kind;
                        return OfficialSimOutcome.IllegalCommand;
                }
            }
            catch (Exception ex)
            {
                detail = ex.GetType().Name + ": " + ex.Message;
                return OfficialSimOutcome.SimulationError;
            }

            return ClassifyCurrentBattleOutcome(out detail);
        }

        /// <summary>
        /// 공식 <see cref="AutoAttackPlanner"/>와 <see cref="BattleScreenSession.StepAutoAttack"/>으로 전체 자동 공격을 수행한다 (§6.1.1, FV-01).
        /// 턴을 종료하지 않으며, 선택적 <paramref name="stopRequested"/> 콜백이 true를 반환하면 다음 단계 전 안정 경계에서 <see cref="AutoAttackStop.StopRequested"/>로 중지한다.
        /// </summary>
        public OfficialAutoAttackRunResult RunAutoAttackAll(Func<int, bool> stopRequested = null)
        {
            var result = new OfficialAutoAttackRunResult
            {
                TurnBefore = _session.Context.Turn
            };
            string previous = null;
            for (int guard = 0; ; guard++)
            {
                if (stopRequested != null && stopRequested(guard))
                {
                    result.StopReason = AutoAttackStop.StopRequested;
                    break;
                }
                if (guard >= AutoAttackStepSafetyLimit)
                {
                    result.StopReason = AutoAttackStop.StopRequested;
                    result.HitSafetyCap = true;
                    break;
                }
                var step = _session.StepAutoAttack(previous);
                if (step.Stop != AutoAttackStop.None)
                {
                    result.StopReason = step.Stop;
                    break;
                }
                AutoAttackStepsExecuted++;
                previous = step.Attacker.UnitId;
                result.ExecutedPairs.Add((step.Attacker.UnitId, step.Target.UnitId));
            }
            _lastAutoAttackerId = previous;
            LastAutoAttackStop = result.StopReason;
            result.TurnAfter = _session.Context.Turn;
            result.StateAfter = _session.Context.State;
            result.OutcomeAfter = _session.Context.Outcome;
            return result;
        }

        public OfficialSimOutcome ClassifyCurrentBattleOutcome(out string detail)
        {
            detail = null;
            if (IsEmergencyState())
            {
                detail = _session.Faulted ? "BATTLE_COMMAND_FAULT" : "BATTLE_EMERGENCY_STOPPED";
                return OfficialSimOutcome.SimulationError;
            }
            if (_session.Context.IsAbandoned)
                return OfficialSimOutcome.Forfeited;
            switch (_session.Context.Outcome)
            {
                case BattleOutcome.Victory:
                    return OfficialSimOutcome.Victory;
                case BattleOutcome.Defeat:
                    return OfficialSimOutcome.Defeat;
                case BattleOutcome.EmergencyStopped:
                    detail = "BATTLE_EMERGENCY_STOPPED";
                    return OfficialSimOutcome.SimulationError;
                default:
                    if (_session.Context.ActiveChoice != null || _session.Context.State == BattleState.WaitingDiscard)
                        return OfficialSimOutcome.AwaitingChoice;
                    return OfficialSimOutcome.InProgress;
            }
        }

        public (int Installed, int Fired) CountTrapEvents()
        {
            int installed = 0;
            int fired = 0;
            foreach (var batch in _events.SnapshotBatches())
            {
                foreach (var ev in batch.Events)
                {
                    if (ev.Kind == BattleEventKind.TrapInstalled) installed++;
                    else if (ev.Kind == BattleEventKind.TrapFired) fired++;
                }
            }
            return (installed, fired);
        }

        public int CountAllEvents() => _events.SnapshotBatches().Sum(b => b.Events.Count);

        public string ComputeBattleStateHash() => OfficialCoreSimulator.ComputeBattleStateHash(_session.Context);

        private bool IsEmergencyState() =>
            _session.Faulted || _session.Context.Queue.EmergencyStopped || _session.Context.Outcome == BattleOutcome.EmergencyStopped;

        private sealed class FanoutEventSink : IBattleEventSink
        {
            private readonly IBattleEventSink _first;
            private readonly IBattleEventSink _second;

            public FanoutEventSink(IBattleEventSink first, IBattleEventSink second)
            {
                _first = first;
                _second = second;
            }

            public void OnJudgmentSettled(JudgmentEventBatch batch)
            {
                _first.OnJudgmentSettled(batch);
                _second.OnJudgmentSettled(batch);
            }
        }
    }

    /// <summary>
    /// Unity 비의존 공식 Core 시뮬레이터 실행 엔진 (IMP-060).
    /// 공식 <see cref="OfficialProductCatalog"/>, <see cref="OfficialRunCheckpointSession"/>,
    /// <see cref="BattleScreenSession"/>, <see cref="CardInputFlow"/>, <see cref="AutoAttackPlanner"/>,
    /// <see cref="TrapZone"/>을 재사용하며 별도의 게임 규칙을 복제하지 않는다.
    /// </summary>
    public sealed class OfficialCoreSimulator
    {
        private const string VirtualSaveDir = "mem://official-sim";
        private readonly OfficialProductCatalog _catalog;

        public OfficialProductCatalog Catalog => _catalog;

        public OfficialCoreSimulator(OfficialProductCatalog catalog = null)
        {
            _catalog = catalog ?? DesignDataFiles.LoadOfficial();
        }

        /// <summary>공식 단일 전투를 실행할 수 있는 단계별 어댑터를 연다 (FV-01·함정·불법 명령 집중 검증용).</summary>
        public OfficialBattleSessionAdapter OpenBattle(OfficialBattleSimRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            var profile = CreateUnlockedProfile(request.ClassId);
            string runId = "SIM-BTL-" + request.ClassId + "-" + request.RunSeed.ToString(CultureInfo.InvariantCulture);
            var started = _catalog.TryStartOfficialRun(runId, request.RunSeed, request.ClassId, profile, tutorialEnabled: false);
            if (!started.Started || started.Run == null)
                throw new InvalidOperationException("공식 런 시작 실패: " + started.Status);
            var battle = DarkLegion.Core.RunBattle.StartOfficial(started.Run, _catalog, request.EncounterId, request.BattleSeed);
            var session = BattleScreenSession.Open(started.Run, battle);
            return new OfficialBattleSessionAdapter(started.Run, session, request.EncounterId, _catalog.ContentFingerprint);
        }

        /// <summary>공식 단일 인카운터 전투를 정책으로 실행한다.</summary>
        public OfficialSimResult RunBattle(OfficialBattleSimRequest request, IOfficialSimulationPolicy policy)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            if (policy == null) throw new ArgumentNullException(nameof(policy));

            long policySeed = request.PolicySeed ?? DerivePolicySeed(request.RunSeed, request.ClassId, policy.PolicyId);
            var result = CreateBaseResult(
                request.ClassId,
                request.RunSeed,
                policySeed,
                policy,
                OfficialSimScope.SingleBattle,
                maxFloor: 1);

            try
            {
                policy.BeginRun(new OfficialSimRunContext(request.ClassId, request.RunSeed, policySeed, _catalog.ContentFingerprint, OfficialSimScope.SingleBattle, 1));
                var adapter = OpenBattle(request);
                int hpStart = adapter.Context.Player.CurrentHP;
                policy.BeginBattle(new OfficialSimBattleContext(request.EncounterId, adapter.Context.BattleFloor, 1, adapter.Context.BattleNodeKind, request.BattleSeed));

                var battleOutcome = DriveBattleLoop(
                    adapter,
                    policy,
                    request.MaxBattleTurnsSafetyLimit,
                    request.MaxActionsPerTurnSafetyLimit,
                    request.RecordCommandTrace,
                    result,
                    out string endReason,
                    out string errorCode);

                var (installed, fired) = adapter.CountTrapEvents();
                string stateHash = adapter.ComputeBattleStateHash();
                result.Battles.Add(new OfficialSimBattleRecord
                {
                    EncounterId = request.EncounterId,
                    Floor = adapter.Context.BattleFloor,
                    Node = 1,
                    Kind = adapter.Context.BattleNodeKind,
                    CoreOutcome = adapter.Context.Outcome,
                    SimOutcome = battleOutcome,
                    Classification = ClassificationOf(battleOutcome),
                    Turns = adapter.Context.Turn,
                    HpStart = hpStart,
                    HpEnd = adapter.Context.Player.CurrentHP,
                    TrapsInstalled = installed,
                    TrapsFired = fired,
                    AutoAttackSteps = adapter.AutoAttackStepsExecuted,
                    LastAutoAttackStop = adapter.LastAutoAttackStop,
                    CommandsExecuted = adapter.CommandsExecuted,
                    EventCount = adapter.CountAllEvents(),
                    FinalStateHash = stateHash,
                    EndReason = endReason
                });

                result.Outcome = battleOutcome;
                result.Classification = ClassificationOf(battleOutcome);
                result.EndReason = endReason;
                result.ErrorCode = errorCode;
                result.FloorReached = adapter.Context.BattleFloor;
                result.NodesCompleted = battleOutcome == OfficialSimOutcome.Victory ? 1 : 0;
                result.FinalNodeId = "F" + adapter.Context.BattleFloor.ToString(CultureInfo.InvariantCulture) + "-N1";
                result.FinalHp = adapter.Context.Player.CurrentHP;
                result.FinalMaxHp = adapter.Context.Player.MaxHP.FinalValue;
                result.FinalGold = adapter.Session.Run.Gold;
                result.FinalDeckCardIds.AddRange(adapter.Session.Run.Deck.Select(c => c.CardId));
                result.FinalRelicIds.AddRange(adapter.Session.Run.Relics);
                result.FinalStateHash = stateHash;
                return result;
            }
            catch (Exception ex)
            {
                return FailWithError(result, "UNHANDLED_EXCEPTION", ex.GetType().Name + ": " + ex.Message, null);
            }
        }

        /// <summary>공식 5층 45노드 런(또는 지정 범위)을 인메모리 공식 체크포인트 세션과 정책으로 실행한다.</summary>
        public OfficialSimResult Run(OfficialSimRequest request, IOfficialSimulationPolicy policy)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            if (policy == null) throw new ArgumentNullException(nameof(policy));
            if (request.MaxFloor < 1 || request.MaxFloor > 5)
                throw new ArgumentOutOfRangeException(nameof(request), "MaxFloor must be 1..5");

            long policySeed = request.PolicySeed ?? DerivePolicySeed(request.Seed, request.ClassId, policy.PolicyId);
            var result = CreateBaseResult(request.ClassId, request.Seed, policySeed, policy, request.Scope, request.MaxFloor);

            OfficialRunCheckpointSession checkpoint = null;
            try
            {
                var memFs = new SimMemoryFileSystem();
                var store = new OfficialRunCheckpointStore(VirtualSaveDir, memFs);
                var eventData = new GameDataLoadResult();
                var profile = CreateUnlockedProfile(request.ClassId);
                string runId = "SIM-RUN-" + request.ClassId + "-" + request.Seed.ToString(CultureInfo.InvariantCulture);

                var startStatus = OfficialRunCheckpointSession.TryStartNew(
                    store,
                    _catalog,
                    runId,
                    request.Seed,
                    request.ClassId,
                    profile,
                    out checkpoint,
                    eventData);
                if (startStatus != OfficialCheckpointStatus.Ok || checkpoint == null)
                    return FailWithError(result, "OFFICIAL_START_FAILED", startStatus.ToString(), null);

                policy.BeginRun(new OfficialSimRunContext(request.ClassId, request.Seed, policySeed, _catalog.ContentFingerprint, request.Scope, request.MaxFloor));

                IReadOnlyList<string> pendingSpecialCards = null;
                BattleContext pendingSpecialBattle = null;
                int pendingEventLethalGen = 0;
                int totalSteps = 0;

                while (true)
                {
                    var run = checkpoint.Run;
                    if (run.Outcome == RunOutcome.Victory)
                        return FinalizeRunResult(result, run, OfficialSimOutcome.Victory, "OfficialRunVictory");
                    if (run.Outcome == RunOutcome.Defeat)
                        return FinalizeRunResult(result, run, OfficialSimOutcome.Defeat, run.CurrentHp <= 0 ? "HPDepleted" : "RulesDefeat");
                    if (run.Outcome == RunOutcome.Forfeit)
                        return FinalizeRunResult(result, run, OfficialSimOutcome.Forfeited, "Forfeited");

                    if (request.Scope == OfficialSimScope.SingleBattle && result.Battles.Count >= 1 && run.VisitedNodeIds.Count >= 1)
                        return FinalizeRunResult(result, run, OfficialSimOutcome.ScopeCompleted, "SingleBattleCompleted");
                    if (request.Scope == OfficialSimScope.UpToFloor && run.Floor > request.MaxFloor)
                        return FinalizeRunResult(result, run, OfficialSimOutcome.ScopeCompleted, "ReachedTargetFloor");

                    if (++totalSteps > request.MaxRunCommandsSafetyLimit)
                        return FinalizeRunResult(result, run, OfficialSimOutcome.Unfinished, "RunCommandSafetyCap");

                    var legalCommands = OfficialCommandEnumerator.EnumerateRun(
                        checkpoint,
                        _catalog,
                        eventData,
                        pendingSpecialCards,
                        pendingEventLethalGen,
                        out var phase,
                        out var rewardState,
                        out var shopState,
                        out var restState,
                        out var eventState);

                    if (legalCommands.Count == 0)
                        return FailWithError(result, "NO_LEGAL_RUN_COMMANDS", "phase=" + phase + " node=" + run.CurrentNodeId, run);

                    var state = CaptureRunState(run, phase, rewardState, shopState, restState, eventState);
                    var chosen = policy.SelectCommand(state, legalCommands);
                    if (chosen == null || !legalCommands.Any(c => c.Equals(chosen)))
                    {
                        result.IllegalCommandAttempts++;
                        return FinalizeRunResult(
                            result,
                            run,
                            OfficialSimOutcome.IllegalCommand,
                            chosen == null ? "NullCommand" : "IllegalRunCommand:" + chosen.Key);
                    }

                    if (request.RecordCommandTrace) result.CommandTrace.Add(chosen.Key);
                    result.CommandsExecuted++;

                    var execOutcome = ExecuteRunCommand(
                        checkpoint,
                        eventData,
                        chosen,
                        request,
                        policy,
                        result,
                        ref pendingSpecialCards,
                        ref pendingSpecialBattle,
                        ref pendingEventLethalGen,
                        out string stopReason,
                        out string errorCode);

                    if (execOutcome == OfficialSimOutcome.SimulationError)
                        return FailWithError(result, errorCode ?? "RUN_COMMAND_ERROR", stopReason, checkpoint.Run);
                    if (execOutcome != OfficialSimOutcome.InProgress)
                        return FinalizeRunResult(result, checkpoint.Run, execOutcome, stopReason);
                }
            }
            catch (Exception ex)
            {
                return FailWithError(result, "UNHANDLED_EXCEPTION", ex.GetType().Name + ": " + ex.Message, checkpoint?.Run);
            }
        }

        private OfficialSimOutcome ExecuteRunCommand(
            OfficialRunCheckpointSession checkpoint,
            GameDataLoadResult eventData,
            OfficialSimCommand command,
            OfficialSimRequest request,
            IOfficialSimulationPolicy policy,
            OfficialSimResult result,
            ref IReadOnlyList<string> pendingSpecialCards,
            ref BattleContext pendingSpecialBattle,
            ref int pendingEventLethalGen,
            out string stopReason,
            out string errorCode)
        {
            stopReason = null;
            errorCode = null;
            var run = checkpoint.Run;
            string nodeId = run.CurrentNodeId;
            NodeKind kind = run.Map.KindAt(run.Floor, run.Node);

            switch (command.Kind)
            {
                case OfficialSimCommandKind.Forfeit:
                {
                    var st = checkpoint.TryForfeit();
                    if (st != OfficialCheckpointStatus.Ok)
                    {
                        errorCode = "FORFEIT_FAILED";
                        stopReason = st + ":" + checkpoint.LastActionStatus;
                        return OfficialSimOutcome.SimulationError;
                    }
                    stopReason = "Forfeited";
                    return OfficialSimOutcome.Forfeited;
                }

                case OfficialSimCommandKind.EnterNode:
                {
                    if (kind == NodeKind.Battle || kind == NodeKind.Elite || kind == NodeKind.Boss)
                    {
                        return RunNodeBattle(checkpoint, isSpecialEventBattle: false, request, policy, result, ref pendingSpecialCards, ref pendingSpecialBattle, out stopReason, out errorCode);
                    }
                    if (kind == NodeKind.Event)
                    {
                        var inspect = OfficialEventFlow.Inspect(run, eventData, run.RunId, nodeId);
                        if (inspect.Ok && inspect.NeedsSpecialBattle)
                        {
                            return RunNodeBattle(checkpoint, isSpecialEventBattle: true, request, policy, result, ref pendingSpecialCards, ref pendingSpecialBattle, out stopReason, out errorCode);
                        }
                        var st = checkpoint.TryEnterEvent(out _);
                        if (st != OfficialCheckpointStatus.Ok)
                        {
                            errorCode = "ENTER_EVENT_FAILED";
                            stopReason = st + ":" + checkpoint.LastActionStatus;
                            return OfficialSimOutcome.SimulationError;
                        }
                        return OfficialSimOutcome.InProgress;
                    }
                    if (kind == NodeKind.Shop)
                    {
                        var st = checkpoint.TryEnterShop(out _);
                        if (st != OfficialCheckpointStatus.Ok)
                        {
                            errorCode = "ENTER_SHOP_FAILED";
                            stopReason = st + ":" + checkpoint.LastActionStatus;
                            return OfficialSimOutcome.SimulationError;
                        }
                        return OfficialSimOutcome.InProgress;
                    }
                    if (kind == NodeKind.Rest)
                    {
                        var st = checkpoint.TryEnterRest(out _);
                        if (st != OfficialCheckpointStatus.Ok)
                        {
                            errorCode = "ENTER_REST_FAILED";
                            stopReason = st + ":" + checkpoint.LastActionStatus;
                            return OfficialSimOutcome.SimulationError;
                        }
                        return OfficialSimOutcome.InProgress;
                    }
                    errorCode = "UNSUPPORTED_NODE_KIND";
                    stopReason = kind.ToString();
                    return OfficialSimOutcome.SimulationError;
                }

                case OfficialSimCommandKind.ConfirmRewardCard:
                case OfficialSimCommandKind.SkipRewardCard:
                {
                    int? cardIdx = command.Kind == OfficialSimCommandKind.ConfirmRewardCard ? command.ChoiceIndex : null;
                    var st = checkpoint.TryConfirmReward(cardIdx);
                    if (st != OfficialCheckpointStatus.Ok)
                    {
                        result.IllegalCommandAttempts++;
                        stopReason = "ConfirmRewardRejected:" + st + ":" + checkpoint.LastActionStatus;
                        return OfficialSimOutcome.IllegalCommand;
                    }
                    var comp = checkpoint.TryCompleteNode(out _);
                    if (comp != OfficialCheckpointStatus.Ok)
                    {
                        errorCode = "COMPLETE_NODE_FAILED";
                        stopReason = comp + ":" + checkpoint.LastActionStatus;
                        return OfficialSimOutcome.SimulationError;
                    }
                    return OfficialSimOutcome.InProgress;
                }

                case OfficialSimCommandKind.ConfirmSpecialRewardCard:
                case OfficialSimCommandKind.SkipSpecialRewardCard:
                {
                    bool skip = command.Kind == OfficialSimCommandKind.SkipSpecialRewardCard;
                    int? idx = skip ? (int?)null : command.ChoiceIndex;
                    var st = checkpoint.TryFinishSpecialEventBattle(pendingSpecialBattle, idx, skip, out _);
                    if (st != OfficialCheckpointStatus.Ok)
                    {
                        result.IllegalCommandAttempts++;
                        stopReason = "SpecialRewardRejected:" + st + ":" + checkpoint.LastActionStatus;
                        return OfficialSimOutcome.IllegalCommand;
                    }
                    pendingSpecialCards = null;
                    pendingSpecialBattle = null;
                    return OfficialSimOutcome.InProgress;
                }

                case OfficialSimCommandKind.CompleteNode:
                {
                    var st = checkpoint.TryCompleteNode(out _);
                    if (st != OfficialCheckpointStatus.Ok)
                    {
                        errorCode = "COMPLETE_NODE_FAILED";
                        stopReason = st + ":" + checkpoint.LastActionStatus;
                        return OfficialSimOutcome.SimulationError;
                    }
                    return OfficialSimOutcome.InProgress;
                }

                case OfficialSimCommandKind.ShopBuyOffer:
                {
                    var st = checkpoint.TryBuyShopOffer(command.TargetId, out _);
                    if (st != OfficialCheckpointStatus.Ok)
                    {
                        result.IllegalCommandAttempts++;
                        stopReason = "ShopBuyRejected:" + st + ":" + checkpoint.LastActionStatus;
                        return OfficialSimOutcome.IllegalCommand;
                    }
                    return OfficialSimOutcome.InProgress;
                }

                case OfficialSimCommandKind.ShopRefresh:
                {
                    var st = checkpoint.TryRefreshShop(out _);
                    if (st != OfficialCheckpointStatus.Ok)
                    {
                        result.IllegalCommandAttempts++;
                        stopReason = "ShopRefreshRejected:" + st + ":" + checkpoint.LastActionStatus;
                        return OfficialSimOutcome.IllegalCommand;
                    }
                    return OfficialSimOutcome.InProgress;
                }

                case OfficialSimCommandKind.ShopRemoveCard:
                {
                    var st = checkpoint.TryRemoveShopCard(command.RemoveCardInstanceId.GetValueOrDefault(), out var rem);
                    if (st != OfficialCheckpointStatus.Ok && (rem == null || !rem.NeedsLethalConfirmation))
                    {
                        result.IllegalCommandAttempts++;
                        stopReason = "ShopRemoveRejected:" + st + ":" + checkpoint.LastActionStatus;
                        return OfficialSimOutcome.IllegalCommand;
                    }
                    return OfficialSimOutcome.InProgress;
                }

                case OfficialSimCommandKind.ShopConfirmLethalRemove:
                {
                    var st = checkpoint.TryRemoveShopCard(command.RemoveCardInstanceId.GetValueOrDefault(), out _, confirmLethalRemoval: true, confirmationGeneration: command.Generation);
                    if (st != OfficialCheckpointStatus.Ok)
                    {
                        result.IllegalCommandAttempts++;
                        stopReason = "ShopConfirmLethalRejected:" + st + ":" + checkpoint.LastActionStatus;
                        return OfficialSimOutcome.IllegalCommand;
                    }
                    return OfficialSimOutcome.InProgress;
                }

                case OfficialSimCommandKind.ShopCancelLethalRemove:
                {
                    checkpoint.TryCancelShopRemoval();
                    return OfficialSimOutcome.InProgress;
                }

                case OfficialSimCommandKind.ShopLeave:
                {
                    var st = checkpoint.TryLeaveShop();
                    if (st != OfficialCheckpointStatus.Ok)
                    {
                        errorCode = "SHOP_LEAVE_FAILED";
                        stopReason = st + ":" + checkpoint.LastActionStatus;
                        return OfficialSimOutcome.SimulationError;
                    }
                    var comp = checkpoint.TryCompleteNode(out _);
                    if (comp != OfficialCheckpointStatus.Ok)
                    {
                        errorCode = "COMPLETE_NODE_FAILED";
                        stopReason = comp + ":" + checkpoint.LastActionStatus;
                        return OfficialSimOutcome.SimulationError;
                    }
                    return OfficialSimOutcome.InProgress;
                }

                case OfficialSimCommandKind.RestHeal:
                {
                    var st = checkpoint.TryRestHeal(out _);
                    if (st != OfficialCheckpointStatus.Ok)
                    {
                        result.IllegalCommandAttempts++;
                        stopReason = "RestHealRejected:" + st + ":" + checkpoint.LastActionStatus;
                        return OfficialSimOutcome.IllegalCommand;
                    }
                    return OfficialSimOutcome.InProgress;
                }

                case OfficialSimCommandKind.RestAcquireBuff:
                {
                    var st = checkpoint.TryRestAcquireBuff(command.TargetId, out _);
                    if (st != OfficialCheckpointStatus.Ok)
                    {
                        result.IllegalCommandAttempts++;
                        stopReason = "RestBuffRejected:" + st + ":" + checkpoint.LastActionStatus;
                        return OfficialSimOutcome.IllegalCommand;
                    }
                    return OfficialSimOutcome.InProgress;
                }

                case OfficialSimCommandKind.RestPurifyDebuff:
                {
                    var st = checkpoint.TryRestPurifyFloorDebuff(command.ChoiceIndex.GetValueOrDefault(), out _);
                    if (st != OfficialCheckpointStatus.Ok)
                    {
                        result.IllegalCommandAttempts++;
                        stopReason = "RestPurifyRejected:" + st + ":" + checkpoint.LastActionStatus;
                        return OfficialSimOutcome.IllegalCommand;
                    }
                    return OfficialSimOutcome.InProgress;
                }

                case OfficialSimCommandKind.EventSelectOption:
                {
                    var req = new OfficialEventRequest
                    {
                        RunId = run.RunId,
                        NodeId = nodeId,
                        Option = command.ChoiceIndex.GetValueOrDefault(),
                        RemoveInstanceId = command.RemoveCardInstanceId
                    };
                    var st = checkpoint.TrySelectEvent(req, out var evRes);
                    if (evRes != null && evRes.NeedsLethalConfirm)
                    {
                        pendingEventLethalGen = evRes.Generation;
                        return OfficialSimOutcome.InProgress;
                    }
                    if (st != OfficialCheckpointStatus.Ok)
                    {
                        result.IllegalCommandAttempts++;
                        stopReason = "EventSelectRejected:" + st + ":" + checkpoint.LastActionStatus;
                        return OfficialSimOutcome.IllegalCommand;
                    }
                    return OfficialSimOutcome.InProgress;
                }

                case OfficialSimCommandKind.EventChooseCard:
                case OfficialSimCommandKind.EventSkipCard:
                {
                    bool skip = command.Kind == OfficialSimCommandKind.EventSkipCard;
                    var req = new OfficialEventRequest
                    {
                        RunId = run.RunId,
                        NodeId = nodeId,
                        CardIndex = skip ? (int?)null : command.ChoiceIndex,
                        SkipCard = skip
                    };
                    var st = checkpoint.TrySelectEvent(req, out _);
                    if (st != OfficialCheckpointStatus.Ok)
                    {
                        result.IllegalCommandAttempts++;
                        stopReason = "EventCardRejected:" + st + ":" + checkpoint.LastActionStatus;
                        return OfficialSimOutcome.IllegalCommand;
                    }
                    return OfficialSimOutcome.InProgress;
                }

                case OfficialSimCommandKind.EventIntermediateChoice:
                {
                    var req = new OfficialEventRequest
                    {
                        RunId = run.RunId,
                        NodeId = nodeId,
                        IntermediateChoice = command.ChoiceIndex
                    };
                    var st = checkpoint.TrySelectEvent(req, out _);
                    if (st != OfficialCheckpointStatus.Ok)
                    {
                        result.IllegalCommandAttempts++;
                        stopReason = "EventIntermediateRejected:" + st + ":" + checkpoint.LastActionStatus;
                        return OfficialSimOutcome.IllegalCommand;
                    }
                    return OfficialSimOutcome.InProgress;
                }

                case OfficialSimCommandKind.EventConfirmLethal:
                {
                    int gen = command.Generation > 0 ? command.Generation : pendingEventLethalGen;
                    var st = checkpoint.TryConfirmEventLethal(gen, out _);
                    pendingEventLethalGen = 0;
                    if (st != OfficialCheckpointStatus.Ok)
                    {
                        result.IllegalCommandAttempts++;
                        stopReason = "EventConfirmLethalRejected:" + st + ":" + checkpoint.LastActionStatus;
                        return OfficialSimOutcome.IllegalCommand;
                    }
                    return OfficialSimOutcome.InProgress;
                }

                case OfficialSimCommandKind.EventCancelLethal:
                {
                    checkpoint.TryCancelEvent(out _);
                    pendingEventLethalGen = 0;
                    return OfficialSimOutcome.InProgress;
                }

                default:
                    result.IllegalCommandAttempts++;
                    stopReason = "UnsupportedRunCommand:" + command.Kind;
                    return OfficialSimOutcome.IllegalCommand;
            }
        }

        private OfficialSimOutcome RunNodeBattle(
            OfficialRunCheckpointSession checkpoint,
            bool isSpecialEventBattle,
            OfficialSimRequest request,
            IOfficialSimulationPolicy policy,
            OfficialSimResult result,
            ref IReadOnlyList<string> pendingSpecialCards,
            ref BattleContext pendingSpecialBattle,
            out string stopReason,
            out string errorCode)
        {
            stopReason = null;
            errorCode = null;
            var run = checkpoint.Run;
            int floor = run.Floor;
            int node = run.Node;
            NodeKind kind = run.Map.KindAt(floor, node);
            int hpStart = run.CurrentHp;

            BattleContext battle;
            string encounterId;
            if (isSpecialEventBattle)
            {
                var st = checkpoint.TryEnterSpecialEventBattle(out var special);
                if (st != OfficialCheckpointStatus.Ok || special == null || special.Battle == null)
                {
                    errorCode = "ENTER_SPECIAL_BATTLE_FAILED";
                    stopReason = st + ":" + checkpoint.LastActionStatus;
                    return OfficialSimOutcome.SimulationError;
                }
                battle = special.Battle;
                encounterId = special.Checkpoint != null ? special.Checkpoint.EncounterId : string.Empty;
            }
            else
            {
                var st = checkpoint.TryEnterBattle(out battle);
                if (st != OfficialCheckpointStatus.Ok || battle == null)
                {
                    errorCode = "ENTER_BATTLE_FAILED";
                    stopReason = st + ":" + checkpoint.LastActionStatus;
                    return OfficialSimOutcome.SimulationError;
                }
                encounterId = _catalog.EncounterIdAt(floor, node);
            }

            var session = BattleScreenSession.Open(run, battle);
            var adapter = new OfficialBattleSessionAdapter(run, session, encounterId, _catalog.ContentFingerprint);
            policy.BeginBattle(new OfficialSimBattleContext(encounterId, floor, node, kind, (int)run.NodeSeed));

            var battleOutcome = DriveBattleLoop(
                adapter,
                policy,
                request.MaxBattleTurnsSafetyLimit,
                request.MaxActionsPerTurnSafetyLimit,
                request.RecordCommandTrace,
                result,
                out string battleEndReason,
                out string battleErrorCode);

            var (installed, fired) = adapter.CountTrapEvents();
            string stateHash = adapter.ComputeBattleStateHash();
            var battleRec = new OfficialSimBattleRecord
            {
                EncounterId = encounterId,
                Floor = floor,
                Node = node,
                Kind = kind,
                CoreOutcome = battle.Outcome,
                SimOutcome = battleOutcome,
                Classification = ClassificationOf(battleOutcome),
                Turns = battle.Turn,
                HpStart = hpStart,
                HpEnd = battle.Player.CurrentHP,
                TrapsInstalled = installed,
                TrapsFired = fired,
                AutoAttackSteps = adapter.AutoAttackStepsExecuted,
                LastAutoAttackStop = adapter.LastAutoAttackStop,
                CommandsExecuted = adapter.CommandsExecuted,
                EventCount = adapter.CountAllEvents(),
                FinalStateHash = stateHash,
                EndReason = battleEndReason
            };
            result.Battles.Add(battleRec);

            if (battleOutcome == OfficialSimOutcome.SimulationError)
            {
                session.Close();
                errorCode = battleErrorCode ?? "BATTLE_EMERGENCY_STOPPED";
                stopReason = battleEndReason;
                return OfficialSimOutcome.SimulationError;
            }
            if (battleOutcome == OfficialSimOutcome.IllegalCommand || battleOutcome == OfficialSimOutcome.Unfinished)
            {
                session.Close();
                stopReason = battleEndReason;
                return battleOutcome;
            }
            if (battleOutcome == OfficialSimOutcome.Forfeited)
            {
                session.Close();
                stopReason = "ForfeitedInBattle";
                return OfficialSimOutcome.Forfeited;
            }

            session.Close();

            if (isSpecialEventBattle)
            {
                if (battle.Outcome == BattleOutcome.Defeat)
                {
                    var st = checkpoint.TryFinishSpecialEventBattle(battle, null, true, out _);
                    if (st != OfficialCheckpointStatus.Ok)
                    {
                        errorCode = "FINISH_SPECIAL_DEFEAT_FAILED";
                        stopReason = st + ":" + checkpoint.LastActionStatus;
                        return OfficialSimOutcome.SimulationError;
                    }
                    battleRec.HpEnd = checkpoint.Run.CurrentHp;
                    return OfficialSimOutcome.InProgress;
                }
                checkpoint.TryFinishSpecialEventBattle(battle, null, false, out var waiting);
                if (waiting == null || !waiting.NeedsCardChoice)
                {
                    errorCode = "SPECIAL_REWARD_UNAVAILABLE";
                    stopReason = checkpoint.LastActionStatus ?? "NoSpecialReward";
                    return OfficialSimOutcome.SimulationError;
                }
                pendingSpecialCards = waiting.CardChoices.AsReadOnly();
                pendingSpecialBattle = battle;
                return OfficialSimOutcome.InProgress;
            }

            var finishStatus = checkpoint.TryFinishBattle(battle, out _);
            if (finishStatus != OfficialCheckpointStatus.Ok)
            {
                errorCode = "FINISH_BATTLE_FAILED";
                stopReason = finishStatus + ":" + checkpoint.LastActionStatus;
                return OfficialSimOutcome.SimulationError;
            }
            battleRec.HpEnd = checkpoint.Run.CurrentHp;

            // 5층 최종 보스 승리처럼 보상이 없는 전투 승리는 바로 노드 완료로 이어진다.
            if (checkpoint.Run.Outcome == RunOutcome.InProgress
                && battle.Outcome == BattleOutcome.Victory
                && !checkpoint.TryGetRevealedReward(out _)
                && checkpoint.Run.HasConfirmedNodeEffect(checkpoint.Run.CurrentNodeId))
            {
                var comp = checkpoint.TryCompleteNode(out _);
                if (comp != OfficialCheckpointStatus.Ok)
                {
                    errorCode = "FINAL_BOSS_COMPLETE_FAILED";
                    stopReason = comp + ":" + checkpoint.LastActionStatus;
                    return OfficialSimOutcome.SimulationError;
                }
            }
            return OfficialSimOutcome.InProgress;
        }

        private static OfficialSimOutcome DriveBattleLoop(
            OfficialBattleSessionAdapter adapter,
            IOfficialSimulationPolicy policy,
            int maxTurnsSafety,
            int maxActionsPerTurnSafety,
            bool recordTrace,
            OfficialSimResult result,
            out string endReason,
            out string errorCode)
        {
            endReason = null;
            errorCode = null;
            int currentTurn = adapter.Context.Turn;
            int actionsThisTurn = 0;

            while (true)
            {
                var pre = adapter.ClassifyCurrentBattleOutcome(out string preDetail);
                if (pre == OfficialSimOutcome.SimulationError)
                {
                    errorCode = "BATTLE_EMERGENCY_STOPPED";
                    endReason = preDetail;
                    return OfficialSimOutcome.SimulationError;
                }
                if (pre == OfficialSimOutcome.Victory || pre == OfficialSimOutcome.Defeat || pre == OfficialSimOutcome.Forfeited)
                {
                    endReason = pre == OfficialSimOutcome.Defeat
                        ? (adapter.Context.Player.CurrentHP <= 0 ? "HPDepleted" : "RulesDefeat")
                        : pre.ToString();
                    return pre;
                }

                if (adapter.Context.Turn > maxTurnsSafety)
                {
                    endReason = "TurnSafetyCap:" + maxTurnsSafety.ToString(CultureInfo.InvariantCulture);
                    return OfficialSimOutcome.Unfinished;
                }
                if (adapter.Context.Turn != currentTurn)
                {
                    currentTurn = adapter.Context.Turn;
                    actionsThisTurn = 0;
                }
                if (actionsThisTurn >= maxActionsPerTurnSafety)
                {
                    endReason = "ActionSafetyCap:" + maxActionsPerTurnSafety.ToString(CultureInfo.InvariantCulture);
                    return OfficialSimOutcome.Unfinished;
                }

                var legal = adapter.GetLegalCommands(includeForfeit: true);
                if (legal.Count == 0)
                {
                    errorCode = "NO_LEGAL_BATTLE_COMMANDS";
                    endReason = "state=" + adapter.Context.State + " turn=" + adapter.Context.Turn;
                    return OfficialSimOutcome.SimulationError;
                }

                var state = adapter.CaptureState();
                var chosen = policy.SelectCommand(state, legal);
                if (chosen == null || !legal.Any(c => c.Equals(chosen)))
                {
                    result.IllegalCommandAttempts++;
                    endReason = chosen == null ? "NullCommand" : "IllegalBattleCommand:" + chosen.Key;
                    return OfficialSimOutcome.IllegalCommand;
                }

                if (recordTrace) result.CommandTrace.Add(chosen.Key);
                result.CommandsExecuted++;
                actionsThisTurn++;

                var stepOutcome = adapter.TryExecute(chosen, legal, out string stepDetail);
                if (stepOutcome == OfficialSimOutcome.SimulationError)
                {
                    errorCode = "BATTLE_EXECUTION_ERROR";
                    endReason = stepDetail;
                    return OfficialSimOutcome.SimulationError;
                }
                if (stepOutcome == OfficialSimOutcome.IllegalCommand)
                {
                    result.IllegalCommandAttempts++;
                    endReason = stepDetail;
                    return OfficialSimOutcome.IllegalCommand;
                }
                if (stepOutcome == OfficialSimOutcome.Unfinished)
                {
                    endReason = stepDetail;
                    return OfficialSimOutcome.Unfinished;
                }
                if (stepOutcome == OfficialSimOutcome.Forfeited)
                {
                    endReason = "Forfeited";
                    return OfficialSimOutcome.Forfeited;
                }
                if (stepOutcome == OfficialSimOutcome.Victory || stepOutcome == OfficialSimOutcome.Defeat)
                {
                    endReason = stepOutcome == OfficialSimOutcome.Defeat
                        ? (adapter.Context.Player.CurrentHP <= 0 ? "HPDepleted" : "RulesDefeat")
                        : "BattleVictory";
                    return stepOutcome;
                }
            }
        }

        private OfficialSimState CaptureRunState(
            RunState run,
            OfficialSimPhase phase,
            OfficialSimRewardState reward,
            OfficialSimShopState shop,
            OfficialSimRestState rest,
            OfficialSimEventState ev)
        {
            return new OfficialSimState(
                phase: phase,
                classId: run.StartClass,
                seed: run.RngSeed,
                contentFingerprint: _catalog.ContentFingerprint,
                floor: run.Floor,
                node: run.Node,
                currentNodeId: run.CurrentNodeId,
                currentNodeKind: run.Map != null ? run.Map.KindAt(run.Floor, run.Node) : NodeKind.Battle,
                hp: run.CurrentHp,
                maxHp: run.MaxHp,
                gold: run.Gold,
                runOutcome: run.Outcome,
                deck: run.Deck.Select(c => new OfficialSimCardView(c.InstanceId, c.CardId)).ToArray(),
                relics: run.Relics.ToArray(),
                visitedNodeIds: run.VisitedNodeIds.ToArray(),
                clearedFloors: OfficialClearedFloors(run),
                battle: null,
                reward: reward,
                shop: shop,
                rest: rest,
                ev: ev);
        }

        private OfficialSimResult CreateBaseResult(
            string classId,
            long seed,
            long policySeed,
            IOfficialSimulationPolicy policy,
            OfficialSimScope scope,
            int maxFloor)
        {
            return new OfficialSimResult
            {
                ClassId = classId,
                Seed = seed,
                PolicySeed = policySeed,
                PolicyId = policy.PolicyId,
                PolicyVersion = policy.PolicyVersion,
                ContentFingerprint = _catalog.ContentFingerprint,
                Scope = scope,
                MaxFloor = maxFloor,
                Outcome = OfficialSimOutcome.InProgress,
                Classification = "InProgress"
            };
        }

        private static OfficialSimResult FinalizeRunResult(OfficialSimResult result, RunState run, OfficialSimOutcome outcome, string reason)
        {
            result.Outcome = outcome;
            result.Classification = ClassificationOf(outcome);
            result.EndReason = reason;
            PopulateRunSummary(result, run);
            result.FinalStateHash = ComputeRunStateHash(run, outcome, reason);
            return result;
        }

        private static OfficialSimResult FailWithError(OfficialSimResult result, string errorCode, string detail, RunState run)
        {
            result.Outcome = OfficialSimOutcome.SimulationError;
            result.Classification = BattleOutcomeClassification.SimulationError;
            result.ErrorCode = errorCode;
            result.ErrorDetail = detail;
            result.EndReason = errorCode;
            PopulateRunSummary(result, run);
            result.FinalStateHash = run == null
                ? Sha256("ERROR|" + errorCode + "|" + detail)
                : ComputeRunStateHash(run, OfficialSimOutcome.SimulationError, errorCode);
            return result;
        }

        private static void PopulateRunSummary(OfficialSimResult result, RunState run)
        {
            if (run == null) return;
            result.FloorReached = run.Floor;
            result.NodesCompleted = run.VisitedNodeIds.Count;
            result.FinalNodeId = run.CurrentNodeId;
            result.FinalHp = run.CurrentHp;
            result.FinalMaxHp = run.MaxHp;
            result.FinalGold = run.Gold;
            result.FinalDeckCardIds.Clear();
            result.FinalDeckCardIds.AddRange(run.Deck.Select(c => c.CardId));
            result.FinalRelicIds.Clear();
            result.FinalRelicIds.AddRange(run.Relics);
            result.VisitedNodeIds.Clear();
            result.VisitedNodeIds.AddRange(run.VisitedNodeIds);
            result.ClearedFloors.Clear();
            result.ClearedFloors.AddRange(OfficialClearedFloors(run));
        }

        public static IReadOnlyList<int> OfficialClearedFloors(RunState run)
        {
            if (run == null) return Array.Empty<int>();
            var floors = new List<int>();
            for (int f = 1; f <= 5; f++)
            {
                if (run.VisitedNodeIds.Contains("F" + f.ToString(CultureInfo.InvariantCulture) + "-N9"))
                    floors.Add(f);
            }
            return floors.AsReadOnly();
        }

        public static string ClassificationOf(OfficialSimOutcome outcome)
        {
            switch (outcome)
            {
                case OfficialSimOutcome.Victory: return BattleOutcomeClassification.ForSimulation(BattleOutcome.Victory);
                case OfficialSimOutcome.Defeat: return BattleOutcomeClassification.ForSimulation(BattleOutcome.Defeat);
                case OfficialSimOutcome.SimulationError: return BattleOutcomeClassification.SimulationError;
                case OfficialSimOutcome.Forfeited: return "Forfeited";
                case OfficialSimOutcome.ScopeCompleted: return "ScopeCompleted";
                case OfficialSimOutcome.Unfinished: return "Unfinished";
                case OfficialSimOutcome.IllegalCommand: return "IllegalCommand";
                case OfficialSimOutcome.AwaitingChoice: return "AwaitingChoice";
                default: return "InProgress";
            }
        }

        public static long DerivePolicySeed(long runSeed, string classId, string policyId)
        {
            string input = runSeed.ToString(CultureInfo.InvariantCulture) + "|" + (classId ?? "") + "|" + (policyId ?? "");
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(input));
            return BitConverter.ToInt64(hash, 0);
        }

        public static string ComputeBattleStateHash(BattleContext c)
        {
            if (c == null) return string.Empty;
            string Units(IEnumerable<RuntimeUnit> units) => string.Join(",", units.Select(u =>
                string.Join(":",
                    u.UnitId,
                    u.DataId,
                    u.CurrentHP.ToString(CultureInfo.InvariantCulture),
                    u.MaxHP.FinalValue.ToString(CultureInfo.InvariantCulture),
                    u.IsDead ? "1" : "0",
                    ((u as RuntimeMonster)?.RemainingAttacks ?? 0).ToString(CultureInfo.InvariantCulture),
                    string.Join("/", Enum.GetValues(typeof(StatusType)).Cast<StatusType>().Select(t => u.Statuses.Stacks(t).ToString(CultureInfo.InvariantCulture))))));
            string Cards(IEnumerable<RuntimeCard> cards) => string.Join(",", cards.Select(x => x.InstanceId.ToString(CultureInfo.InvariantCulture) + ":" + x.CardId));
            var deck = c.Player?.Deck;
            string canonical = string.Join("|",
                c.Turn.ToString(CultureInfo.InvariantCulture),
                c.State.ToString(),
                c.Outcome.ToString(),
                c.IsAbandoned ? "1" : "0",
                c.Queue.EmergencyStopped ? "1" : "0",
                c.Random.ConsumedCount.ToString(CultureInfo.InvariantCulture),
                (c.Player?.CurrentCrystal ?? 0).ToString(CultureInfo.InvariantCulture),
                c.Player != null ? Units(new RuntimeUnit[] { c.Player }) : "",
                Units(c.Allies),
                Units(c.Enemies),
                c.EnemyReserveQueueCount.ToString(CultureInfo.InvariantCulture),
                deck != null ? Cards(deck.Hand) : "",
                deck != null ? Cards(deck.DrawPile) : "",
                deck != null ? Cards(deck.DiscardPile) : "",
                deck != null ? Cards(deck.ExhaustPile) : "",
                c.Traps != null ? string.Join(",", c.Traps.Installed.Select(t => t.InstallSeq.ToString(CultureInfo.InvariantCulture) + ":" + t.Card.InstanceId.ToString(CultureInfo.InvariantCulture))) : "",
                string.Join(",", c.Relics.Select(r => r + ":" + (c.OfficialRelics != null && c.OfficialRelics.IsUsed(r) ? "1" : "0"))));
            return Sha256(canonical);
        }

        public static string ComputeRunStateHash(RunState run, OfficialSimOutcome outcome, string reason)
        {
            if (run == null) return Sha256("NULL|" + outcome + "|" + reason);
            string canonical = string.Join("|",
                run.StartClass,
                run.RngSeed.ToString(CultureInfo.InvariantCulture),
                run.ContentFingerprint ?? "",
                outcome.ToString(),
                reason ?? "",
                run.Outcome.ToString(),
                run.Floor.ToString(CultureInfo.InvariantCulture),
                run.Node.ToString(CultureInfo.InvariantCulture),
                run.CurrentNodeId ?? "",
                run.CurrentHp.ToString(CultureInfo.InvariantCulture),
                run.MaxHp.ToString(CultureInfo.InvariantCulture),
                run.Gold.ToString(CultureInfo.InvariantCulture),
                string.Join(",", run.Deck.Select(c => c.InstanceId.ToString(CultureInfo.InvariantCulture) + ":" + c.CardId)),
                string.Join(",", run.Relics),
                string.Join(",", run.VisitedNodeIds),
                string.Join(",", OfficialClearedFloors(run).Select(f => f.ToString(CultureInfo.InvariantCulture))));
            return Sha256(canonical);
        }

        private static string Sha256(string text)
        {
            byte[] bytes = SHA256.HashData(Encoding.UTF8.GetBytes(text ?? string.Empty));
            var sb = new StringBuilder(bytes.Length * 2);
            for (int i = 0; i < bytes.Length; i++) sb.Append(bytes[i].ToString("x2", CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        private static RunStartProfile CreateUnlockedProfile(string classId)
        {
            var meta = MetaSaveDTO.New();
            if (!string.IsNullOrEmpty(classId) && classId != "NEC" && !meta.UnlockedClasses.Contains(classId))
                meta.UnlockedClasses.Add(classId);
            return RunStartProfile.FromMeta(meta);
        }
    }
}
