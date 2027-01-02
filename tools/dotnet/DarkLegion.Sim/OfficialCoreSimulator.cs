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
    /// 단일 공식 전투 세션에 대한 단계별 실행 어댑터 (IMP-060, PM-F05/F06/F07/F08).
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
        private readonly Func<(BattleAbandonStatus Status, string ErrorCode, string Detail)> _forfeitHandler;
        private readonly List<OfficialAutoAttackInvocationRecord> _autoAttackTrace = new List<OfficialAutoAttackInvocationRecord>();
        private readonly int _autoAttackStepLimit;
        private string _lastAutoAttackerId;

        public BattleScreenSession Session => _session;
        public BattleContext Context => _session.Context;
        public RecordingBattleEventSink Events => _events;
        public int AutoAttackStepsExecuted { get; private set; }
        public AutoAttackStop LastAutoAttackStop { get; private set; } = AutoAttackStop.None;
        public IReadOnlyList<OfficialAutoAttackInvocationRecord> AutoAttackTrace => _autoAttackTrace;
        public int CommandsExecuted { get; private set; }

        public OfficialBattleSessionAdapter(
            RunState run,
            BattleScreenSession session,
            string encounterId,
            string contentFingerprint,
            RecordingBattleEventSink preAttachedSink = null)
            : this(run, session, encounterId, contentFingerprint, preAttachedSink, forfeitHandler: null)
        {
        }

        internal OfficialBattleSessionAdapter(
            RunState run,
            BattleScreenSession session,
            string encounterId,
            string contentFingerprint,
            RecordingBattleEventSink preAttachedSink,
            Func<(BattleAbandonStatus Status, string ErrorCode, string Detail)> forfeitHandler,
            int autoAttackStepLimit = AutoAttackStepSafetyLimit)
        {
            _autoAttackStepLimit = autoAttackStepLimit;
            _run = run ?? throw new ArgumentNullException(nameof(run));
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _encounterId = encounterId ?? string.Empty;
            _contentFingerprint = contentFingerprint ?? string.Empty;
            _forfeitHandler = forfeitHandler;
            if (preAttachedSink != null)
            {
                _events = preAttachedSink;
            }
            else
            {
                _events = new RecordingBattleEventSink();
                var existingSink = _session.Context.EventSink;
                _session.Context.EventSink = (existingSink == null || ReferenceEquals(existingSink, NullBattleEventSink.Instance))
                    ? (IBattleEventSink)_events
                    : new FanoutEventSink(existingSink, _events);
            }
        }

        internal static RecordingBattleEventSink AttachPreOpenEventSink(BattleContext battle)
        {
            if (battle == null) throw new ArgumentNullException(nameof(battle));
            var sink = new RecordingBattleEventSink();
            var existingSink = battle.EventSink;
            battle.EventSink = (existingSink == null || ReferenceEquals(existingSink, NullBattleEventSink.Instance))
                ? (IBattleEventSink)sink
                : new FanoutEventSink(existingSink, sink);
            return sink;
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
        /// 현재 공식 Core 상태에서 직접 재열거한 권위 합법 명령 집합과 모든 실행 인자를 완전 대조한 뒤,
        /// 검증된 정식 명령 객체(<c>canonical</c>)만 실행한다 (PM-F05/PM-F08).
        /// 외부에서 위조한 <paramref name="legalCommands"/> 목록이나 동일 Key 변조 인자로 검증을 우회할 수 없다.
        /// 정책의 불법 명령은 <see cref="OfficialSimOutcome.IllegalCommand"/>(상태·RNG 무변경)로,
        /// 권위 합법 명령을 Core가 예기치 않게 거부한 경우는 <see cref="OfficialSimOutcome.SimulationError"/>로 분류한다.
        /// </summary>
        public OfficialSimOutcome TryExecute(
            OfficialSimCommand command,
            IReadOnlyList<OfficialSimCommand> legalCommands,
            out string detail) =>
            TryExecute(command, legalCommands, commandIndex: 0, out detail);

        internal OfficialSimOutcome TryExecute(
            OfficialSimCommand command,
            IReadOnlyList<OfficialSimCommand> legalCommands,
            int commandIndex,
            out string detail)
        {
            detail = null;
            if (IsEmergencyState())
            {
                detail = _session.Faulted ? "BATTLE_COMMAND_FAULT" : "BATTLE_EMERGENCY_STOPPED";
                return OfficialSimOutcome.SimulationError;
            }
            if (command == null)
            {
                detail = "NullCommand";
                return OfficialSimOutcome.IllegalCommand;
            }

            // PM-F05: 외부 주입 legalCommands를 신뢰하지 않고, 항상 현재 Core 상태에서 권위 합법 목록을 재열거한다.
            var authoritative = GetLegalCommands(includeForfeit: true);
            var canonical = authoritative.FirstOrDefault(c => c.Equals(command));
            if (canonical == null)
            {
                detail = "NotInAuthoritativeLegalCommands:" + command.Key;
                return OfficialSimOutcome.IllegalCommand;
            }
            if (legalCommands != null && !legalCommands.Any(c => c != null && c.Equals(canonical)))
            {
                detail = "NotInAllowedLegalCommands:" + canonical.Key;
                return OfficialSimOutcome.IllegalCommand;
            }

            try
            {
                // PM-F05: 정책이 반환한 command가 아니라 Core에서 열거·검증된 canonical 객체만 실행한다.
                switch (canonical.Kind)
                {
                    case OfficialSimCommandKind.PlayCard:
                    {
                        var flow = OfficialCommandEnumerator.RebuildCardFlow(_session, canonical);
                        if (flow == null || !_session.TryPlay(flow))
                        {
                            detail = "CoreRejectedEnumeratedPlayCard:" + canonical.Key;
                            return OfficialSimOutcome.SimulationError;
                        }
                        _lastAutoAttackerId = null;
                        CommandsExecuted++;
                        break;
                    }
                    case OfficialSimCommandKind.Attack:
                    {
                        if (!_session.TryAttack(canonical.AttackerUnitId, canonical.TargetUnitId))
                        {
                            detail = "CoreRejectedEnumeratedAttack:" + canonical.Key;
                            return OfficialSimOutcome.SimulationError;
                        }
                        _lastAutoAttackerId = canonical.AttackerUnitId;
                        CommandsExecuted++;
                        break;
                    }
                    case OfficialSimCommandKind.AutoAttackStep:
                    {
                        int firstJu = _session.Context.Events.NextJuSequence;
                        var step = _session.StepAutoAttack(_lastAutoAttackerId);
                        int lastJu = _session.Context.Events.NextJuSequence - 1;
                        LastAutoAttackStop = step.Stop;
                        if (step.Stop != AutoAttackStop.None)
                        {
                            _autoAttackTrace.Add(new OfficialAutoAttackInvocationRecord(
                                commandIndex: commandIndex,
                                isAutoAll: false,
                                stepCount: 0,
                                stopReason: step.Stop,
                                firstJuSequence: 0,
                                lastJuSequence: 0));
                            detail = step.Stop == AutoAttackStop.EmergencyStopped
                                ? "AutoAttackEmergencyStopped"
                                : "CoreRejectedEnumeratedAutoAttackStep:" + step.Stop;
                            return OfficialSimOutcome.SimulationError;
                        }
                        AutoAttackStepsExecuted++;
                        _autoAttackTrace.Add(new OfficialAutoAttackInvocationRecord(
                            commandIndex: commandIndex,
                            isAutoAll: false,
                            stepCount: 1,
                            stopReason: AutoAttackStop.None,
                            firstJuSequence: firstJu,
                            lastJuSequence: lastJu));
                        _lastAutoAttackerId = step.Attacker.UnitId;
                        CommandsExecuted++;
                        break;
                    }
                    case OfficialSimCommandKind.AutoAttackAll:
                    {
                        int firstJu = _session.Context.Events.NextJuSequence;
                        var autoRun = RunAutoAttackAll();
                        int lastJu = _session.Context.Events.NextJuSequence - 1;
                        LastAutoAttackStop = autoRun.StopReason;
                        int stepCount = autoRun.ExecutedPairs.Count;
                        _autoAttackTrace.Add(new OfficialAutoAttackInvocationRecord(
                            commandIndex: commandIndex,
                            isAutoAll: true,
                            stepCount: stepCount,
                            stopReason: autoRun.StopReason,
                            firstJuSequence: stepCount > 0 ? firstJu : 0,
                            lastJuSequence: stepCount > 0 ? lastJu : 0));
                        if (stepCount == 0 && autoRun.StopReason != AutoAttackStop.EmergencyStopped)
                        {
                            detail = "CoreRejectedEnumeratedAutoAttackAll:" + autoRun.StopReason;
                            return OfficialSimOutcome.SimulationError;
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
                            detail = "CoreRejectedEnumeratedEndTurn";
                            return OfficialSimOutcome.SimulationError;
                        }
                        _lastAutoAttackerId = null;
                        CommandsExecuted++;
                        break;
                    }
                    case OfficialSimCommandKind.ResolveDiscard:
                    {
                        if (!_session.TryDiscard(canonical.CardInstanceId))
                        {
                            detail = "CoreRejectedEnumeratedDiscard:" + canonical.CardInstanceId;
                            return OfficialSimOutcome.SimulationError;
                        }
                        _lastAutoAttackerId = null;
                        CommandsExecuted++;
                        break;
                    }
                    case OfficialSimCommandKind.Forfeit:
                    {
                        if (_forfeitHandler != null)
                        {
                            var res = _forfeitHandler();
                            if (res.Status != BattleAbandonStatus.Accepted)
                            {
                                detail = !string.IsNullOrEmpty(res.ErrorCode)
                                    ? res.ErrorCode + ":" + (res.Detail ?? res.Status.ToString())
                                    : "CoreRejectedEnumeratedForfeit:" + res.Status;
                                return OfficialSimOutcome.SimulationError;
                            }
                        }
                        else
                        {
                            var abandon = RunBattle.Forfeit(_run, _session.Context);
                            if (abandon != BattleAbandonStatus.Accepted)
                            {
                                detail = "CoreRejectedEnumeratedForfeit:" + abandon;
                                return OfficialSimOutcome.SimulationError;
                            }
                        }
                        _session.Close();
                        CommandsExecuted++;
                        return OfficialSimOutcome.Forfeited;
                    }
                    default:
                        detail = "UnsupportedBattleCommand:" + canonical.Kind;
                        return OfficialSimOutcome.SimulationError;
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
                if (guard >= _autoAttackStepLimit)
                {
                    // EXEC06-D02: 마지막 단계로 전투가 끝났거나 공격할 것이 없으면 그 공식 정지 사유가 먼저다.
                    // 한도 종료는 다음 공격이 실제로 남아 있을 때만 성립한다.
                    var pending = _session.NextAutoAttack(previous);
                    result.HitSafetyCap = pending.Stop == AutoAttackStop.None;
                    result.StopReason = result.HitSafetyCap ? AutoAttackStop.StopRequested : pending.Stop;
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

        /// <summary>
        /// 전투 중 실제 발생한 공식 이벤트·배치 전체의 내용·인자·순서 불변 기록을 캡처하고
        /// Core <see cref="JudgmentRecorder"/>의 독립 카운터와 교차 검증한다 (PM-F01 / EXEC-03 R04, 부작용 0).
        /// </summary>
        public OfficialBattleEventLog CaptureEventLog() =>
            OfficialBattleEventLog.FromSink(
                _events,
                expectedCoreJuCount: _session.Context.Events.NextJuSequence - 1,
                expectedCoreEventCount: _session.Context.Events.NextEventSequence - 1,
                hasActiveJu: _session.Context.Events.HasActiveJu,
                sinkException: _session.Context.Events.LastSinkException);

        /// <summary>결정적 상태 동등성 비교용 전체 전투 상태 스냅샷을 캡처한다 (PM-F07).</summary>
        public OfficialBattleStateSnapshot CaptureBattleStateSnapshot() => OfficialStateComparer.CaptureBattle(_session.Context);

        /// <summary>보고·식별용 요약 SHA-256 해시를 반환한다. 전체 상태 동등성 비교는 <see cref="CaptureBattleStateSnapshot"/>과 <see cref="OfficialStateComparer.CompareBattle"/>을 사용한다 (PM-F07).</summary>
        public string ComputeBattleStateHash() => CaptureBattleStateSnapshot().SummaryHash;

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
    /// Unity 비의존 공식 Core 시뮬레이터 실행 엔진 (IMP-060, PM-F05/F06/F07/F08).
    /// 공식 <see cref="OfficialProductCatalog"/>, <see cref="OfficialRunCheckpointSession"/>,
    /// <see cref="BattleScreenSession"/>, <see cref="CardInputFlow"/>, <see cref="AutoAttackPlanner"/>,
    /// <see cref="TrapZone"/>을 재사용하며 별도의 게임 규칙을 복제하지 않는다.
    /// </summary>
    public sealed class OfficialCoreSimulator
    {
        internal const string VirtualSaveDir = "mem://official-sim";
        private readonly OfficialProductCatalog _catalog;
        private OfficialRunTelemetryCollector _activeCollector;
        private OfficialBattleMeasurementCollector _lastStandaloneBattleCollector;
        private Action<RunState> _scenarioSetup;
        /// <summary>공식 런을 시작한 직후, 첫 명령 전에 한 번 부른다. 시작 유물 비교군(G0·G1)에만 쓰며 null이면 공식 시작 그대로다 (IMP-064).</summary>
        internal Action<OfficialRunCheckpointSession> RunStartSetup { get; set; }
        private IBattleMeasurementObserver _scenarioObserver;
        private OfficialBattleProgressMonitor _progress;
        private OfficialRunResumeProbe _resumeProbe;
        /// <summary>저장에서 이어 갈 수 없어 그 런의 복원 검증을 멈췄다. 제품 오류가 아니라 검증 실행의 종료 이유다.</summary>
        internal const string ResumeVerificationFailed = "RESUME_VERIFICATION_FAILED";

        public OfficialProductCatalog Catalog => _catalog;

        /// <summary>전체 자동 공격 1회의 기술적 단계 한도. 제품 값은 <see cref="OfficialBattleSessionAdapter.AutoAttackStepSafetyLimit"/>이며 시험만 줄인다.</summary>
        internal int AutoAttackStepLimit { get; set; } = OfficialBattleSessionAdapter.AutoAttackStepSafetyLimit;

        public OfficialCoreSimulator(OfficialProductCatalog catalog = null)
        {
            _catalog = catalog ?? DesignDataFiles.LoadOfficial();
        }

        /// <summary>공식 단일 전투를 실행할 수 있는 단계별 어댑터를 연다 (FV-01·함정·불법 명령 집중 검증용).</summary>
        public OfficialBattleSessionAdapter OpenBattle(OfficialBattleSimRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            return OpenBattle(request.ClassId, request.EncounterId, request.RunSeed, request.BattleSeed);
        }

        private OfficialBattleSessionAdapter OpenBattle(string classId, string encounterId, long runSeed, int battleSeed)
        {
            var profile = CreateUnlockedProfile(classId);
            string runId = StandaloneRunId(classId, runSeed);
            var started = _catalog.TryStartOfficialRun(runId, runSeed, classId, profile, tutorialEnabled: false);
            if (!started.Started || started.Run == null)
                throw new InvalidOperationException("공식 런 시작 실패: " + started.Status);
            _scenarioSetup?.Invoke(started.Run);
            var battle = DarkLegion.Core.RunBattle.StartOfficial(started.Run, _catalog, encounterId, battleSeed);
            if (_scenarioObserver != null) battle.MeasurementObserver = _scenarioObserver;
            if (_activeCollector != null)
            {
                _lastStandaloneBattleCollector = _activeCollector.BeginBattle(
                    battle, 0, battle.BattleFloor, encounterId, started.Run.Deck.Select(c => c.CardId), started.Run.Relics);
            }
            // EXEC-03 R04-D03: BattleScreenSession.Open 내부 BeginPlayerTurn()(JU#1) 이벤트 유실을 방지하기 위해 Open 직전에 Sink를 부착한다.
            var preSink = OfficialBattleSessionAdapter.AttachPreOpenEventSink(battle);
            var session = BattleScreenSession.Open(started.Run, battle);
            return new OfficialBattleSessionAdapter(started.Run, session, encounterId, _catalog.ContentFingerprint, preSink, forfeitHandler: null, autoAttackStepLimit: AutoAttackStepLimit);
        }

        internal static string StandaloneRunId(string classId, long seed) =>
            "SIM-BTL-" + classId + "-" + seed.ToString(CultureInfo.InvariantCulture);

        internal static string FullRunId(string classId, long seed) =>
            "SIM-RUN-" + classId + "-" + seed.ToString(CultureInfo.InvariantCulture);

        /// <summary>공식 단일 인카운터 전투를 실행하면서 비침습 측정 텔레메트리(TCR-1 반사실·유물 발동·S_def 등)를 함께 수집한다 (IMP-063 EXEC-02).</summary>
        public OfficialSimResult RunBattleWithTelemetry(
            OfficialBattleSimRequest request,
            IOfficialSimulationPolicy policy,
            out OfficialRunTelemetry telemetry)
        {
            var collector = new OfficialRunTelemetryCollector(_catalog);
            _activeCollector = collector;
            _lastStandaloneBattleCollector = null;
            try
            {
                var res = RunBattle(request, policy);
                telemetry = collector.Build(res);
                return res;
            }
            finally
            {
                _activeCollector = null;
                _lastStandaloneBattleCollector = null;
            }
        }

        /// <summary>
        /// 전투 시작 전의 런(덱·유물·노드 버프·층 디버프)만 시나리오대로 갖춘 뒤 공식 Core 전투를 그대로 실행한다 (IMP-063 EXEC-03 PM-F06·F08).
        /// 전투 규칙과 판정은 건드리지 않는다. 결과는 기믹·한도 감사용이며 밸런스 표본이 아니다.
        /// </summary>
        internal OfficialSimResult RunScenarioBattle(
            OfficialBattleSimRequest request, IOfficialSimulationPolicy policy, Action<RunState> scenarioSetup, out OfficialRunTelemetry telemetry)
        {
            _scenarioSetup = scenarioSetup ?? throw new ArgumentNullException(nameof(scenarioSetup));
            try { return RunBattleWithTelemetry(request, policy, out telemetry); }
            finally { _scenarioSetup = null; }
        }

        /// <summary>시나리오대로 갖춘 런으로 공식 전투를 열기만 한다. 관측자는 첫 플레이어 턴 전에 붙어 전투 시작 효과를 본다 (PM-F08).</summary>
        internal OfficialBattleSessionAdapter OpenScenarioBattle(OfficialBattleSimRequest request, Action<RunState> scenarioSetup, IBattleMeasurementObserver observer)
        {
            _scenarioSetup = scenarioSetup ?? throw new ArgumentNullException(nameof(scenarioSetup));
            _scenarioObserver = observer;
            try { return OpenBattle(request); }
            finally { _scenarioSetup = null; _scenarioObserver = null; }
        }

        /// <summary>공식 단일 인카운터 전투를 정책으로 실행한다.</summary>
        public OfficialSimResult RunBattle(OfficialBattleSimRequest request, IOfficialSimulationPolicy policy)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            if (policy == null) throw new ArgumentNullException(nameof(policy));

            // EXEC-06 PM-F05-01: 요청은 여기서 한 번만 읽고, 이후 실행은 불변 적용 설정만 사용한다.
            var settings = OfficialAppliedExecutionSettings.ForBattle(request, policy, _catalog.ContentFingerprint, AutoAttackStepLimit);
            var result = CreateBaseResult(settings);

            OfficialBattleSessionAdapter adapter = null;
            try
            {
                policy.BeginRun(new OfficialSimRunContext(settings.ClassId, settings.Seed, settings.AppliedPolicySeed, settings.ContentFingerprint, settings.Scope, settings.MaxFloor));
                adapter = OpenBattle(settings.ClassId, settings.EncounterId, settings.Seed, settings.BattleSeed.Value);
                int hpStart = adapter.Context.Player.CurrentHP;
                var initialBattleSnap = adapter.CaptureBattleStateSnapshot();
                policy.BeginBattle(new OfficialSimBattleContext(settings.EncounterId, adapter.Context.BattleFloor, 1, adapter.Context.BattleNodeKind, settings.BattleSeed.Value));

                if (settings.RecordBoundaryStates)
                {
                    AppendBattleBoundary(
                        result,
                        commandIndex: 0,
                        command: null,
                        phase: adapter.CaptureState().Phase,
                        nodeId: "F" + adapter.Context.BattleFloor.ToString(CultureInfo.InvariantCulture) + "-N1",
                        encounterId: settings.EncounterId,
                        battleIndex: 0,
                        kind: OfficialBoundaryKind.BattleInitial,
                        snapshot: initialBattleSnap,
                        executionOutcome: null);
                }

                var termination = DriveBattleLoop(
                    adapter,
                    policy,
                    settings,
                    battleIndex: 0,
                    nodeId: "F" + adapter.Context.BattleFloor.ToString(CultureInfo.InvariantCulture) + "-N1",
                    encounterId: settings.EncounterId,
                    result,
                    _progress,
                    out string errorCode);
                var battleOutcome = termination.Outcome;
                string endReason = termination.Reason;

                var (installed, fired) = adapter.CountTrapEvents();
                var battleSnap = adapter.CaptureBattleStateSnapshot();
                var eventLog = adapter.CaptureEventLog();
                if (settings.RecordBoundaryStates)
                {
                    AppendBattleBoundary(
                        result,
                        commandIndex: result.CommandsExecuted,
                        command: null,
                        phase: adapter.CaptureState().Phase,
                        nodeId: "F" + adapter.Context.BattleFloor.ToString(CultureInfo.InvariantCulture) + "-N1",
                        encounterId: settings.EncounterId,
                        battleIndex: 0,
                        kind: OfficialBoundaryKind.BattleFinal,
                        snapshot: battleSnap,
                        executionOutcome: battleOutcome);
                }
                var battleRecord = new OfficialSimBattleRecord
                {
                    EncounterId = settings.EncounterId,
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
                    CommandsExecuted = CountBattleCommands(result, 0),
                    EventCount = eventLog.Events.Count,
                    EventLog = eventLog,
                    BattleRngConsumed = adapter.Context.Random.ConsumedCount,
                    InitialBattleSnapshot = initialBattleSnap,
                    FinalStateHash = battleSnap.SummaryHash,
                    FinalBattleSnapshot = battleSnap,
                    EndReason = endReason,
                    Termination = termination
                };
                battleRecord.AutoAttackTrace.AddRange(adapter.AutoAttackTrace);
                result.Battles.Add(battleRecord);
                if (_activeCollector != null && _lastStandaloneBattleCollector != null)
                    _activeCollector.EndBattle(_lastStandaloneBattleCollector, adapter.Context, battleRecord, settings.ClassId, settings.Seed);

                result.Outcome = battleOutcome;
                result.Classification = ClassificationOf(battleOutcome);
                result.EndReason = endReason;
                result.Termination = termination;
                result.ErrorCode = errorCode;
                result.FloorReached = adapter.Context.BattleFloor;
                result.NodesCompleted = battleOutcome == OfficialSimOutcome.Victory ? 1 : 0;
                result.FinalNodeId = "F" + adapter.Context.BattleFloor.ToString(CultureInfo.InvariantCulture) + "-N1";
                result.FinalHp = adapter.Context.Player.CurrentHP;
                result.FinalMaxHp = adapter.Context.Player.MaxHP.FinalValue;
                result.FinalGold = adapter.Session.Run.Gold;
                result.FinalDeckCardIds.AddRange(adapter.Session.Run.Deck.Select(c => c.CardId));
                result.FinalRelicIds.AddRange(adapter.Session.Run.Relics);
                result.FinalRunSnapshot = OfficialStateComparer.CaptureRun(
                    adapter.Session.Run,
                    OfficialRunSavePhase.BattleEntry,
                    battleOutcome,
                    endReason);
                result.FinalBattleSnapshot = battleSnap;
                result.FinalStateHash = battleSnap.SummaryHash;
                return result;
            }
            catch (OfficialStateInspectionException ex)
            {
                return FailStandaloneBattleWithError(result, "STATE_INSPECTION_FAILED", ex.ErrorKind + ":" + ex.MemberLabel + ": " + ex.Message, adapter);
            }
            catch (Exception ex)
            {
                return FailStandaloneBattleWithError(result, "UNHANDLED_EXCEPTION", ex.GetType().Name + ": " + ex.Message, adapter);
            }
        }

        /// <summary>공식 5층 45노드 런을 실행하면서 비침습 측정 텔레메트리(TCR-1 반사실·카드 제시·유물 발동·S_def 등)를 함께 수집한다 (IMP-063 EXEC-02).</summary>
        public OfficialSimResult RunWithTelemetry(
            OfficialSimRequest request,
            IOfficialSimulationPolicy policy,
            out OfficialRunTelemetry telemetry)
        {
            var collector = new OfficialRunTelemetryCollector(_catalog);
            _activeCollector = collector;
            try
            {
                var res = Run(request, policy);
                telemetry = collector.Build(res);
                return res;
            }
            finally
            {
                _activeCollector = null;
            }
        }

        /// <summary>
        /// 공식 전체 런을 실행하면서 전투 길이와 상태 반복을 함께 관측한다 (IMP-062 W16). 관측은 결과·난수·해시를 바꾸지 않는다.
        /// <paramref name="resumeProbe"/>를 주면 모든 명령 경계에서 저장 파일로만 다시 이어 간다 (FV-16). 저장 규칙은 그대로 쓴다.
        /// </summary>
        internal OfficialSimResult RunWithProgress(
            OfficialSimRequest request,
            IOfficialSimulationPolicy policy,
            out OfficialRunTelemetry telemetry,
            out IReadOnlyList<OfficialBattleProgressRecord> progress,
            OfficialRunResumeProbe resumeProbe = null)
        {
            var monitor = new OfficialBattleProgressMonitor();
            _progress = monitor;
            _resumeProbe = resumeProbe;
            try
            {
                var result = RunWithTelemetry(request, policy, out telemetry);
                progress = OfficialSimFreeze.List(monitor.Battles);
                return result;
            }
            finally
            {
                _progress = null;
                _resumeProbe = null;
            }
        }

        /// <summary>단일 전투를 주어진 관측기로 지켜본다. 경계·반례 시험용이다.</summary>
        internal OfficialSimResult RunBattleWithProgress(OfficialBattleSimRequest request, IOfficialSimulationPolicy policy, OfficialBattleProgressMonitor monitor)
        {
            _progress = monitor ?? throw new ArgumentNullException(nameof(monitor));
            try { return RunBattle(request, policy); }
            finally { _progress = null; }
        }

        /// <summary>공식 5층 45노드 런(또는 지정 범위)을 인메모리 공식 체크포인트 세션과 정책으로 실행한다.</summary>
        public OfficialSimResult Run(OfficialSimRequest request, IOfficialSimulationPolicy policy)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            if (policy == null) throw new ArgumentNullException(nameof(policy));
            if (request.MaxFloor < 1 || request.MaxFloor > 5)
                throw new ArgumentOutOfRangeException(nameof(request), "MaxFloor must be 1..5");

            // EXEC-06 PM-F05-01: 요청은 여기서 한 번만 읽고, 이후 실행은 불변 적용 설정만 사용한다.
            var settings = OfficialAppliedExecutionSettings.ForRun(request, policy, _catalog.ContentFingerprint, AutoAttackStepLimit);
            var result = CreateBaseResult(settings);

            OfficialRunCheckpointSession checkpoint;
            GameDataLoadResult eventData;
            try
            {
                var memFs = request.MemoryFileSystem ?? new SimMemoryFileSystem();
                var store = new OfficialRunCheckpointStore(VirtualSaveDir, memFs);
                eventData = new GameDataLoadResult();
                var profile = CreateUnlockedProfile(settings.ClassId);
                string runId = FullRunId(settings.ClassId, settings.Seed);

                var startStatus = OfficialRunCheckpointSession.TryStartNew(
                    store,
                    _catalog,
                    runId,
                    settings.Seed,
                    settings.ClassId,
                    profile,
                    out checkpoint,
                    eventData);
                if (startStatus != OfficialCheckpointStatus.Ok || checkpoint == null)
                    return FailWithError(result, CheckpointErrorCode(startStatus, "OFFICIAL_START_FAILED"), startStatus.ToString(), null, OfficialRunSavePhase.Map);
                RunStartSetup?.Invoke(checkpoint);
                _resumeProbe?.Attach(memFs, _catalog, eventData);
            }
            catch (Exception ex)
            {
                return FailWithError(result, "UNHANDLED_EXCEPTION", ex.GetType().Name + ": " + ex.Message, null, OfficialRunSavePhase.Map);
            }
            return DriveRun(checkpoint, eventData, request, settings, policy, result);
        }

        /// <summary>
        /// 이미 시작된 공식 체크포인트 세션을 끝까지 실행한다. <see cref="Run"/>의 본체이며,
        /// 시험이 시작 상태만 준비한 세션으로 같은 실행 경로를 검증할 수 있도록 internal로 둔다.
        /// </summary>
        internal OfficialSimResult DriveRun(
            OfficialRunCheckpointSession checkpoint,
            GameDataLoadResult eventData,
            OfficialSimRequest request,
            OfficialAppliedExecutionSettings settings,
            IOfficialSimulationPolicy policy,
            OfficialSimResult result)
        {
            int pendingEventLethalGen = 0;
            IReadOnlyList<string> pendingSpecialCards = null;
            IReadOnlyList<string> pendingEventCardChoices = null;
            try
            {
                policy.BeginRun(new OfficialSimRunContext(settings.ClassId, settings.Seed, settings.AppliedPolicySeed, settings.ContentFingerprint, settings.Scope, settings.MaxFloor));

                if (settings.RecordBoundaryStates)
                {
                    AppendRunBoundary(
                        result,
                        commandIndex: 0,
                        command: null,
                        phase: OfficialSimPhase.Map,
                        run: checkpoint.Run,
                        savePhase: checkpoint.Phase,
                        outcome: OfficialSimOutcome.InProgress,
                        reason: "RunInitial",
                        pendingEventLethalGen: pendingEventLethalGen,
                        pendingSpecialCards: pendingSpecialCards,
                        pendingEventCardChoices: pendingEventCardChoices,
                        kind: OfficialBoundaryKind.RunInitial);
                }

                BattleContext pendingSpecialBattle = null;
                int totalSteps = 0;
                _activeCollector?.ObserveRun(checkpoint.Run, null, checkpoint.Run.CurrentNodeId);

                while (true)
                {
                    if (_resumeProbe != null)
                    {
                        // 저장되지 않는 확인 대기(치명 선택·특수 전투 보상)는 저장 경계가 아니므로 이어 가지 않는다.
                        bool atSavedBoundary = pendingEventLethalGen == 0 && pendingSpecialBattle == null;
                        if (atSavedBoundary && _resumeProbe.TryResumeAtBoundary(checkpoint, out var resumed))
                        {
                            checkpoint = resumed;
                            pendingEventCardChoices = null;
                        }
                        if (_resumeProbe.Failure != null) return FailWithError(result, ResumeVerificationFailed, _resumeProbe.Failure, checkpoint.Run, checkpoint.Phase, pendingEventLethalGen, pendingSpecialCards, pendingEventCardChoices);
                    }
                    var run = checkpoint.Run;
                    if (run.Outcome == RunOutcome.Victory)
                        return FinalizeRunResult(result, run, checkpoint.Phase, OfficialSimOutcome.Victory, "OfficialRunVictory", pendingEventLethalGen, pendingSpecialCards, pendingEventCardChoices);
                    if (run.Outcome == RunOutcome.Defeat)
                        return FinalizeRunResult(result, run, checkpoint.Phase, OfficialSimOutcome.Defeat, run.CurrentHp <= 0 ? "HPDepleted" : "RulesDefeat", pendingEventLethalGen, pendingSpecialCards, pendingEventCardChoices);
                    if (run.Outcome == RunOutcome.Forfeit)
                        return FinalizeRunResult(result, run, checkpoint.Phase, OfficialSimOutcome.Forfeited, "Forfeited", pendingEventLethalGen, pendingSpecialCards, pendingEventCardChoices);

                    if (settings.Scope == OfficialSimScope.SingleBattle && result.Battles.Count >= 1 && run.VisitedNodeIds.Count >= 1)
                        return FinalizeRunResult(result, run, checkpoint.Phase, OfficialSimOutcome.ScopeCompleted, "SingleBattleCompleted", pendingEventLethalGen, pendingSpecialCards, pendingEventCardChoices);
                    if (settings.Scope == OfficialSimScope.UpToFloor && run.Floor > settings.MaxFloor)
                        return FinalizeRunResult(result, run, checkpoint.Phase, OfficialSimOutcome.ScopeCompleted, "ReachedTargetFloor", pendingEventLethalGen, pendingSpecialCards, pendingEventCardChoices);

                    int runCommandLimit = settings.RunCommandLimit.Value;
                    if (++totalSteps > runCommandLimit)
                    {
                        var capEvidence = new OfficialTerminationEvidence(
                            OfficialSimOutcome.Unfinished,
                            OfficialTerminationEvidence.CapReason(OfficialSafetyCapKind.RunCommands, runCommandLimit),
                            OfficialSafetyCapKind.RunCommands,
                            runCommandLimit,
                            totalSteps,
                            result.CommandsExecuted,
                            originBattleIndex: -1,
                            turn: null);
                        return FinalizeRunResult(result, run, checkpoint.Phase, capEvidence, pendingEventLethalGen, pendingSpecialCards, pendingEventCardChoices);
                    }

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
                        out var eventState,
                        pendingEventCardChoices);

                    if (legalCommands.Count == 0)
                        return FailWithError(result, "NO_LEGAL_RUN_COMMANDS", "phase=" + phase + " node=" + run.CurrentNodeId, run, checkpoint.Phase, pendingEventLethalGen, pendingSpecialCards, pendingEventCardChoices);

                    var state = CaptureRunState(run, phase, rewardState, shopState, restState, eventState);
                    var chosen = policy.SelectCommand(state, legalCommands);

                    // PM-F05: 전체 실행 인자를 완전 대조해 권위 정식 명령(canonical)만 확정하고 실행한다.
                    var canonical = chosen == null ? null : legalCommands.FirstOrDefault(c => c.Equals(chosen));
                    if (canonical == null)
                    {
                        result.IllegalCommandAttempts++;
                        return FinalizeRunResult(
                            result,
                            run,
                            checkpoint.Phase,
                            OfficialSimOutcome.IllegalCommand,
                            chosen == null ? "NullCommand" : "IllegalRunCommand:" + chosen.Key,
                            pendingEventLethalGen,
                            pendingSpecialCards,
                            pendingEventCardChoices);
                    }

                    int runCmdIndex = ++result.CommandsExecuted;
                    if (settings.RecordCommandTrace)
                        result.CommandTrace.Add(canonical.Key);
                    if (settings.RecordCommandTrace || settings.RecordBoundaryStates)
                        result.ExecutedCommands.Add(canonical);
                    string runCmdNodeId = run.CurrentNodeId;
                    int runCmdSlot = result.CommandExecutions.Count;
                    int battlesBefore = result.Battles.Count;
                    result.CommandExecutions.Add(OfficialCommandExecutionRecord.StartedRunCommand(runCmdIndex, canonical, runCmdNodeId));
                    if (settings.RecordBoundaryStates)
                    {
                        AppendRunBoundary(
                            result,
                            commandIndex: runCmdIndex,
                            command: canonical,
                            phase: phase,
                            run: run,
                            savePhase: checkpoint.Phase,
                            outcome: OfficialSimOutcome.InProgress,
                            reason: "Before:" + canonical.Key,
                            pendingEventLethalGen: pendingEventLethalGen,
                            pendingSpecialCards: pendingSpecialCards,
                            pendingEventCardChoices: pendingEventCardChoices,
                            kind: OfficialBoundaryKind.BeforeRunCommand,
                            executionOutcome: null);
                    }

                    var execOutcome = ExecuteRunCommand(
                        checkpoint,
                        eventData,
                        canonical,
                        request,
                        policy,
                        result,
                        ref pendingSpecialCards,
                        ref pendingSpecialBattle,
                        ref pendingEventLethalGen,
                        ref pendingEventCardChoices,
                        out string stopReason,
                        out string errorCode);
                    if (_resumeProbe != null)
                    {
                        checkpoint = _resumeProbe.TakeReplacement(checkpoint);
                        if (_resumeProbe.Failure != null) return FailWithError(result, ResumeVerificationFailed, _resumeProbe.Failure, checkpoint.Run, checkpoint.Phase, pendingEventLethalGen, pendingSpecialCards, pendingEventCardChoices);
                    }
                    _activeCollector?.ObserveRun(checkpoint.Run, canonical.Kind, runCmdNodeId);

                    // EXEC05-D04: 명령 실행 결과로 공식 RunState.Outcome이 이미 종료 상태로 전이된 경우
                    // AfterRunCommand 경계와 RunFinal이 권위 RunOutcome과 불일치(InProgress 잔류)하지 않도록 즉시 동기화한다.
                    if (execOutcome == OfficialSimOutcome.InProgress && checkpoint.Run.Outcome != RunOutcome.InProgress)
                    {
                        switch (checkpoint.Run.Outcome)
                        {
                            case RunOutcome.Victory:
                                execOutcome = OfficialSimOutcome.Victory;
                                stopReason = "OfficialRunVictory";
                                break;
                            case RunOutcome.Defeat:
                                execOutcome = OfficialSimOutcome.Defeat;
                                stopReason = checkpoint.Run.CurrentHp <= 0 ? "HPDepleted" : "RulesDefeat";
                                break;
                            case RunOutcome.Forfeit:
                                execOutcome = OfficialSimOutcome.Forfeited;
                                stopReason = "Forfeited";
                                break;
                        }
                    }

                    bool openedBattle = result.Battles.Count > battlesBefore;
                    result.CommandExecutions[runCmdSlot] = new OfficialCommandExecutionRecord(
                        commandIndex: runCmdIndex,
                        command: canonical,
                        battleIndex: -1,
                        sessionSequence: 0,
                        nodeId: runCmdNodeId,
                        turn: 0,
                        actionOrdinal: 0,
                        firstJuSequence: 0,
                        lastJuSequence: 0,
                        autoAttackSteps: 0,
                        autoAttackBlockAfter: null,
                        executionOutcome: execOutcome,
                        openedBattleIndex: openedBattle ? battlesBefore : -1,
                        openedEncounterId: openedBattle ? result.Battles[battlesBefore].EncounterId : null,
                        lastCardSequence: LastRunCardSequence(checkpoint.Run));

                    if (settings.RecordBoundaryStates)
                    {
                        var postPhase = InferPostRunPhase(checkpoint, pendingSpecialCards, pendingEventLethalGen, pendingEventCardChoices);
                        AppendRunBoundary(
                            result,
                            commandIndex: runCmdIndex,
                            command: canonical,
                            phase: postPhase,
                            run: checkpoint.Run,
                            savePhase: checkpoint.Phase,
                            outcome: execOutcome,
                            reason: stopReason ?? ("After:" + canonical.Key),
                            pendingEventLethalGen: pendingEventLethalGen,
                            pendingSpecialCards: pendingSpecialCards,
                            pendingEventCardChoices: pendingEventCardChoices,
                            kind: OfficialBoundaryKind.AfterRunCommand,
                            executionOutcome: execOutcome);
                    }

                    if (execOutcome == OfficialSimOutcome.SimulationError)
                        return FailWithError(result, errorCode ?? "RUN_COMMAND_ERROR", stopReason, checkpoint.Run, checkpoint.Phase, pendingEventLethalGen, pendingSpecialCards, pendingEventCardChoices);
                    if (execOutcome != OfficialSimOutcome.InProgress)
                    {
                        // 전투 안에서 확정된 미완료·불법 명령은 그 전투의 종료 근거를 그대로 런 종료 근거로 쓴다.
                        var battleEvidence = openedBattle ? result.Battles[battlesBefore].Termination : null;
                        if (battleEvidence != null && battleEvidence.Outcome == execOutcome
                            && (execOutcome == OfficialSimOutcome.Unfinished || execOutcome == OfficialSimOutcome.IllegalCommand))
                            return FinalizeRunResult(result, checkpoint.Run, checkpoint.Phase, battleEvidence, pendingEventLethalGen, pendingSpecialCards, pendingEventCardChoices);
                        return FinalizeRunResult(result, checkpoint.Run, checkpoint.Phase, execOutcome, stopReason, pendingEventLethalGen, pendingSpecialCards, pendingEventCardChoices);
                    }
                }
            }
            catch (OfficialStateInspectionException ex)
            {
                return FailWithError(result, "STATE_INSPECTION_FAILED", ex.ErrorKind + ":" + ex.MemberLabel + ": " + ex.Message, checkpoint?.Run, checkpoint?.Phase ?? OfficialRunSavePhase.Map, pendingEventLethalGen, pendingSpecialCards, pendingEventCardChoices);
            }
            catch (Exception ex)
            {
                return FailWithError(result, "UNHANDLED_EXCEPTION", ex.GetType().Name + ": " + ex.Message, checkpoint?.Run, checkpoint?.Phase ?? OfficialRunSavePhase.Map, pendingEventLethalGen, pendingSpecialCards, pendingEventCardChoices);
            }
        }

        /// <summary>
        /// 이미 권위 합법 명령 집합과 완전 대조된 정식 명령(<paramref name="command"/>)을 실행한다 (PM-F05/PM-F08).
        /// 따라서 이 단계에서 공식 Core가 예기치 않게 거부하거나 체크포인트 저장이 실패(<c>SaveBlocked</c>)하면
        /// 정책 오류(<c>IllegalCommand</c>)나 패배(<c>Defeat</c>)가 아니라 <see cref="OfficialSimOutcome.SimulationError"/>로 분류한다.
        /// </summary>
        internal OfficialSimOutcome ExecuteRunCommand(
            OfficialRunCheckpointSession checkpoint,
            GameDataLoadResult eventData,
            OfficialSimCommand command,
            OfficialSimRequest request,
            IOfficialSimulationPolicy policy,
            OfficialSimResult result,
            ref IReadOnlyList<string> pendingSpecialCards,
            ref BattleContext pendingSpecialBattle,
            ref int pendingEventLethalGen,
            ref IReadOnlyList<string> pendingEventCardChoices,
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
                        errorCode = CheckpointErrorCode(st, "FORFEIT_FAILED");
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
                        var st = checkpoint.TryEnterEvent(out var entered);
                        if (st != OfficialCheckpointStatus.Ok)
                        {
                            errorCode = CheckpointErrorCode(st, "ENTER_EVENT_FAILED");
                            stopReason = st + ":" + checkpoint.LastActionStatus;
                            return OfficialSimOutcome.SimulationError;
                        }
                        _activeCollector?.RecordEventOpportunity(entered?.EventId, nodeId);
                        return OfficialSimOutcome.InProgress;
                    }
                    if (kind == NodeKind.Shop)
                    {
                        var st = checkpoint.TryEnterShop(out _);
                        if (st != OfficialCheckpointStatus.Ok)
                        {
                            errorCode = CheckpointErrorCode(st, "ENTER_SHOP_FAILED");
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
                            errorCode = CheckpointErrorCode(st, "ENTER_REST_FAILED");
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
                    string[] preRewardChoices = (_activeCollector != null && checkpoint.TryGetRevealedReward(out var preReward) && preReward.CardChoices != null)
                        ? preReward.CardChoices.ToArray()
                        : null;
                    int? cardIdx = command.Kind == OfficialSimCommandKind.ConfirmRewardCard ? command.ChoiceIndex : null;
                    string pickedCardId = (preRewardChoices != null && cardIdx.HasValue && cardIdx.Value >= 0 && cardIdx.Value < preRewardChoices.Length)
                        ? preRewardChoices[cardIdx.Value]
                        : null;
                    var st = checkpoint.TryConfirmReward(cardIdx);
                    if (st != OfficialCheckpointStatus.Ok)
                    {
                        errorCode = CheckpointErrorCode(st, "CORE_REJECTED_REWARD_CONFIRM");
                        stopReason = st + ":" + checkpoint.LastActionStatus;
                        return OfficialSimOutcome.SimulationError;
                    }
                    if (_activeCollector != null && preRewardChoices != null)
                        _activeCollector.RecordOffers(preRewardChoices, pickedCardId, "BattleReward");
                    var comp = checkpoint.TryCompleteNode(out _);
                    if (comp != OfficialCheckpointStatus.Ok)
                    {
                        errorCode = CheckpointErrorCode(comp, "COMPLETE_NODE_FAILED");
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
                        errorCode = CheckpointErrorCode(st, "CORE_REJECTED_SPECIAL_REWARD");
                        stopReason = st + ":" + checkpoint.LastActionStatus;
                        return OfficialSimOutcome.SimulationError;
                    }
                    if (_activeCollector != null && pendingSpecialCards != null && pendingSpecialCards.Count > 0)
                    {
                        string pickedSpecial = (!skip && idx.HasValue && idx.Value >= 0 && idx.Value < pendingSpecialCards.Count)
                            ? pendingSpecialCards[idx.Value]
                            : null;
                        _activeCollector.RecordOffers(pendingSpecialCards, pickedSpecial, "SpecialEventReward");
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
                        errorCode = CheckpointErrorCode(st, "COMPLETE_NODE_FAILED");
                        stopReason = st + ":" + checkpoint.LastActionStatus;
                        return OfficialSimOutcome.SimulationError;
                    }
                    pendingEventLethalGen = 0;
                    pendingEventCardChoices = null;
                    return OfficialSimOutcome.InProgress;
                }

                case OfficialSimCommandKind.ShopBuyOffer:
                {
                    var st = checkpoint.TryBuyShopOffer(command.TargetId, out _);
                    if (st != OfficialCheckpointStatus.Ok)
                    {
                        errorCode = CheckpointErrorCode(st, "CORE_REJECTED_SHOP_BUY");
                        stopReason = st + ":" + checkpoint.LastActionStatus;
                        return OfficialSimOutcome.SimulationError;
                    }
                    return OfficialSimOutcome.InProgress;
                }

                case OfficialSimCommandKind.ShopRefresh:
                {
                    bool sealOwned = run.Relics.Contains(RelicIds.NormalShopSeal);
                    bool sealFree = OfficialRelicEffects.ShopSealMakesRefreshFree(run);
                    var st = checkpoint.TryRefreshShop(out _);
                    if (st != OfficialCheckpointStatus.Ok)
                    {
                        errorCode = CheckpointErrorCode(st, "CORE_REJECTED_SHOP_REFRESH");
                        stopReason = st + ":" + checkpoint.LastActionStatus;
                        return OfficialSimOutcome.SimulationError;
                    }
                    _activeCollector?.RecordShopRefresh(sealOwned, sealFree);
                    return OfficialSimOutcome.InProgress;
                }

                case OfficialSimCommandKind.ShopRemoveCard:
                {
                    var st = checkpoint.TryRemoveShopCard(command.RemoveCardInstanceId.GetValueOrDefault(), out var rem);
                    if (st == OfficialCheckpointStatus.Ok)
                        return OfficialSimOutcome.InProgress;
                    // 마지막 카드 제거 시 치명 확인 요청은 공식 정상 전이(ActionRejected + NeedsLethalConfirmation)다 (PM-F08).
                    if (st == OfficialCheckpointStatus.ActionRejected && rem != null && rem.NeedsLethalConfirmation)
                        return OfficialSimOutcome.InProgress;

                    errorCode = CheckpointErrorCode(st, "CORE_REJECTED_SHOP_REMOVE");
                    stopReason = st + ":" + checkpoint.LastActionStatus;
                    return OfficialSimOutcome.SimulationError;
                }

                case OfficialSimCommandKind.ShopConfirmLethalRemove:
                {
                    var st = checkpoint.TryRemoveShopCard(command.RemoveCardInstanceId.GetValueOrDefault(), out _, confirmLethalRemoval: true, confirmationGeneration: command.Generation);
                    if (st != OfficialCheckpointStatus.Ok)
                    {
                        errorCode = CheckpointErrorCode(st, "CORE_REJECTED_SHOP_CONFIRM_LETHAL");
                        stopReason = st + ":" + checkpoint.LastActionStatus;
                        return OfficialSimOutcome.SimulationError;
                    }
                    return OfficialSimOutcome.InProgress;
                }

                case OfficialSimCommandKind.ShopCancelLethalRemove:
                {
                    // PM-F08: OfficialRunCheckpointSession.TryCancelShopRemoval()은 정상 취소 시
                    // 저장하지 않고 ActionRejected + LastActionStatus=="Cancelled"를 반환한다.
                    // SaveBlocked/NotPlayable/NoPendingConfirmation/ShopNotOpen 등 그 외 모든 결과는 SimulationError다.
                    var st = checkpoint.TryCancelShopRemoval();
                    if (st == OfficialCheckpointStatus.ActionRejected
                        && string.Equals(checkpoint.LastActionStatus, OfficialShopStatus.Cancelled.ToString(), StringComparison.Ordinal))
                    {
                        return OfficialSimOutcome.InProgress;
                    }
                    errorCode = CheckpointErrorCode(st, "SHOP_CANCEL_REMOVAL_FAILED");
                    stopReason = st + ":" + checkpoint.LastActionStatus;
                    return OfficialSimOutcome.SimulationError;
                }

                case OfficialSimCommandKind.ShopLeave:
                {
                    var st = checkpoint.TryLeaveShop();
                    if (st != OfficialCheckpointStatus.Ok)
                    {
                        errorCode = CheckpointErrorCode(st, "SHOP_LEAVE_FAILED");
                        stopReason = st + ":" + checkpoint.LastActionStatus;
                        return OfficialSimOutcome.SimulationError;
                    }
                    var comp = checkpoint.TryCompleteNode(out _);
                    if (comp != OfficialCheckpointStatus.Ok)
                    {
                        errorCode = CheckpointErrorCode(comp, "COMPLETE_NODE_FAILED");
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
                        errorCode = CheckpointErrorCode(st, "CORE_REJECTED_REST_HEAL");
                        stopReason = st + ":" + checkpoint.LastActionStatus;
                        return OfficialSimOutcome.SimulationError;
                    }
                    return OfficialSimOutcome.InProgress;
                }

                case OfficialSimCommandKind.RestAcquireBuff:
                {
                    var st = checkpoint.TryRestAcquireBuff(command.TargetId, out _);
                    if (st != OfficialCheckpointStatus.Ok)
                    {
                        errorCode = CheckpointErrorCode(st, "CORE_REJECTED_REST_BUFF");
                        stopReason = st + ":" + checkpoint.LastActionStatus;
                        return OfficialSimOutcome.SimulationError;
                    }
                    return OfficialSimOutcome.InProgress;
                }

                case OfficialSimCommandKind.RestPurifyDebuff:
                {
                    var st = checkpoint.TryRestPurifyFloorDebuff(command.ChoiceIndex.GetValueOrDefault(), out _);
                    if (st != OfficialCheckpointStatus.Ok)
                    {
                        errorCode = CheckpointErrorCode(st, "CORE_REJECTED_REST_PURIFY");
                        stopReason = st + ":" + checkpoint.LastActionStatus;
                        return OfficialSimOutcome.SimulationError;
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
                    // 치명 확인 요청은 선택이 아니라 대기다. Core는 이것을 Ok와 함께 돌려주므로 상태값이 아니라 요청 여부로 가른다 (EXEC-06 PM-R01).
                    if (evRes != null && evRes.NeedsLethalConfirm)
                    {
                        _activeCollector?.NoteLethalOption(nodeId, req.Option);
                        pendingEventLethalGen = evRes.Generation;
                        pendingEventCardChoices = null;
                        return OfficialSimOutcome.InProgress;
                    }
                    if (st != OfficialCheckpointStatus.Ok)
                    {
                        errorCode = CheckpointErrorCode(st, "CORE_REJECTED_EVENT_SELECT");
                        stopReason = st + ":" + checkpoint.LastActionStatus;
                        return OfficialSimOutcome.SimulationError;
                    }
                    if (_activeCollector != null && evRes != null)
                        _activeCollector.RecordEventSelection(evRes.EventId, nodeId, req.Option);
                    pendingEventCardChoices = (evRes != null && evRes.NeedsCardChoice)
                        ? OfficialSimFreeze.List(evRes.CardChoices)
                        : null;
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
                    var st = checkpoint.TrySelectEvent(req, out var evRes);
                    if (evRes != null && evRes.NeedsLethalConfirm)
                    {
                        pendingEventLethalGen = evRes.Generation;
                        pendingEventCardChoices = null;
                        return OfficialSimOutcome.InProgress;
                    }
                    if (st != OfficialCheckpointStatus.Ok)
                    {
                        errorCode = CheckpointErrorCode(st, "CORE_REJECTED_EVENT_CARD");
                        stopReason = st + ":" + checkpoint.LastActionStatus;
                        return OfficialSimOutcome.SimulationError;
                    }
                    if (_activeCollector != null && evRes != null)
                    {
                        if (pendingEventCardChoices != null)
                            _activeCollector.RecordOffers(pendingEventCardChoices,
                                !skip && command.ChoiceIndex.HasValue && command.ChoiceIndex.Value >= 0 && command.ChoiceIndex.Value < pendingEventCardChoices.Count
                                    ? pendingEventCardChoices[command.ChoiceIndex.Value] : null, "Event");
                    }
                    pendingEventCardChoices = (evRes != null && evRes.NeedsCardChoice)
                        ? OfficialSimFreeze.List(evRes.CardChoices)
                        : null;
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
                        errorCode = CheckpointErrorCode(st, "CORE_REJECTED_EVENT_INTERMEDIATE");
                        stopReason = st + ":" + checkpoint.LastActionStatus;
                        return OfficialSimOutcome.SimulationError;
                    }
                    return OfficialSimOutcome.InProgress;
                }

                case OfficialSimCommandKind.EventConfirmLethal:
                {
                    int gen = command.Generation > 0 ? command.Generation : pendingEventLethalGen;
                    var st = checkpoint.TryConfirmEventLethal(gen, out _);
                    pendingEventLethalGen = 0;
                    pendingEventCardChoices = null;
                    if (st != OfficialCheckpointStatus.Ok)
                    {
                        errorCode = CheckpointErrorCode(st, "CORE_REJECTED_EVENT_CONFIRM_LETHAL");
                        stopReason = st + ":" + checkpoint.LastActionStatus;
                        return OfficialSimOutcome.SimulationError;
                    }
                    _activeCollector?.ConfirmLethalOption(nodeId);
                    return OfficialSimOutcome.InProgress;
                }

                case OfficialSimCommandKind.EventCancelLethal:
                {
                    var st = checkpoint.TryCancelEvent(out _);
                    pendingEventLethalGen = 0;
                    pendingEventCardChoices = null;
                    if (st != OfficialCheckpointStatus.Ok)
                    {
                        errorCode = CheckpointErrorCode(st, "EVENT_CANCEL_FAILED");
                        stopReason = st + ":" + checkpoint.LastActionStatus;
                        return OfficialSimOutcome.SimulationError;
                    }
                    return OfficialSimOutcome.InProgress;
                }

                default:
                    errorCode = "UNSUPPORTED_RUN_COMMAND";
                    stopReason = command.Kind.ToString();
                    return OfficialSimOutcome.SimulationError;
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
            var settings = result.AppliedSettings
                ?? OfficialAppliedExecutionSettings.ForRun(request, policy, _catalog.ContentFingerprint, AutoAttackStepLimit);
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
                    errorCode = CheckpointErrorCode(st, "ENTER_SPECIAL_BATTLE_FAILED");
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
                    errorCode = CheckpointErrorCode(st, "ENTER_BATTLE_FAILED");
                    stopReason = st + ":" + checkpoint.LastActionStatus;
                    return OfficialSimOutcome.SimulationError;
                }
                encounterId = _catalog.EncounterIdAt(floor, node);
            }

            if (_resumeProbe != null)
            {
                // 전투 도중에 끄고 다시 켠 경우: 진입 저장에서 새 세션으로 같은 전투를 처음부터 다시 연다.
                checkpoint = _resumeProbe.InterruptBattle(checkpoint, battle, isSpecialEventBattle, out battle);
                if (_resumeProbe.Failure != null)
                {
                    errorCode = ResumeVerificationFailed;
                    stopReason = _resumeProbe.Failure;
                    return OfficialSimOutcome.SimulationError;
                }
                run = checkpoint.Run;
            }

            OfficialBattleMeasurementCollector battleCollector = null;
            if (_activeCollector != null)
            {
                battleCollector = _activeCollector.BeginBattle(
                    battle, result.Battles.Count, floor, encounterId, run.Deck.Select(c => c.CardId), run.Relics);
            }
            // EXEC-03 R04-D03: BattleScreenSession.Open 내부 BeginPlayerTurn()(JU#1) 이벤트 유실을 방지하기 위해 Open 직전에 Sink를 부착한다.
            var preSink = OfficialBattleSessionAdapter.AttachPreOpenEventSink(battle);
            var session = BattleScreenSession.Open(run, battle);
            // EXEC05-D01: 런 내부 전투 포기는 checkpoint.TryForfeit()를 경유해 SettlementPending 및 Settlement 확정을 공식 계약대로 기록한다.
            var adapter = new OfficialBattleSessionAdapter(
                run,
                session,
                encounterId,
                _catalog.ContentFingerprint,
                preSink,
                forfeitHandler: () =>
                {
                    var st = checkpoint.TryForfeit();
                    if (st == OfficialCheckpointStatus.Ok)
                        return (BattleAbandonStatus.Accepted, null, null);
                    return (BattleAbandonStatus.NotAllowedState, CheckpointErrorCode(st, "FORFEIT_FAILED"), st + ":" + checkpoint.LastActionStatus);
                },
                autoAttackStepLimit: settings.AutoAttackStepLimit);
            var initialBattleSnap = adapter.CaptureBattleStateSnapshot();
            int battleIndex = result.Battles.Count;
            string battleNodeId = run.CurrentNodeId;
            policy.BeginBattle(new OfficialSimBattleContext(encounterId, floor, node, kind, (int)run.NodeSeed));

            if (settings.RecordBoundaryStates)
            {
                AppendBattleBoundary(
                    result,
                    commandIndex: result.CommandsExecuted,
                    command: null,
                    phase: adapter.CaptureState().Phase,
                    nodeId: battleNodeId,
                    encounterId: encounterId,
                    battleIndex: battleIndex,
                    kind: OfficialBoundaryKind.BattleInitial,
                    snapshot: initialBattleSnap,
                    executionOutcome: null);
            }

            var termination = DriveBattleLoop(
                adapter,
                policy,
                settings,
                battleIndex,
                battleNodeId,
                encounterId,
                result,
                _progress,
                out string battleErrorCode);
            var battleOutcome = termination.Outcome;
            string battleEndReason = termination.Reason;

            var (installed, fired) = adapter.CountTrapEvents();
            var battleSnap = adapter.CaptureBattleStateSnapshot();
            var eventLog = adapter.CaptureEventLog();
            if (settings.RecordBoundaryStates)
            {
                AppendBattleBoundary(
                    result,
                    commandIndex: result.CommandsExecuted,
                    command: null,
                    phase: adapter.CaptureState().Phase,
                    nodeId: battleNodeId,
                    encounterId: encounterId,
                    battleIndex: battleIndex,
                    kind: OfficialBoundaryKind.BattleFinal,
                    snapshot: battleSnap,
                    executionOutcome: battleOutcome);
            }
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
                CommandsExecuted = CountBattleCommands(result, battleIndex),
                EventCount = eventLog.Events.Count,
                EventLog = eventLog,
                BattleRngConsumed = battle.Random.ConsumedCount,
                InitialBattleSnapshot = initialBattleSnap,
                FinalStateHash = battleSnap.SummaryHash,
                FinalBattleSnapshot = battleSnap,
                EndReason = battleEndReason,
                Termination = termination
            };
            battleRec.AutoAttackTrace.AddRange(adapter.AutoAttackTrace);
            result.Battles.Add(battleRec);
            if (_activeCollector != null && battleCollector != null)
                _activeCollector.EndBattle(battleCollector, battle, battleRec, settings.ClassId, settings.Seed);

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
                        errorCode = CheckpointErrorCode(st, "FINISH_SPECIAL_DEFEAT_FAILED");
                        stopReason = st + ":" + checkpoint.LastActionStatus;
                        return OfficialSimOutcome.SimulationError;
                    }
                    battleRec.HpEnd = checkpoint.Run.CurrentHp;
                    return OfficialSimOutcome.InProgress;
                }
                var waitStatus = checkpoint.TryFinishSpecialEventBattle(battle, null, false, out var waiting);
                if (waitStatus != OfficialCheckpointStatus.ActionRejected
                    || !string.Equals(checkpoint.LastActionStatus, "CardChoiceRequired", StringComparison.Ordinal)
                    || waiting == null
                    || !waiting.NeedsCardChoice
                    || waiting.CardChoices == null
                    || waiting.CardChoices.Count == 0)
                {
                    errorCode = CheckpointErrorCode(waitStatus, "SPECIAL_REWARD_UNAVAILABLE");
                    stopReason = waitStatus + ":" + (checkpoint.LastActionStatus ?? "NoSpecialReward");
                    return OfficialSimOutcome.SimulationError;
                }
                pendingSpecialCards = OfficialSimFreeze.List(waiting.CardChoices);
                pendingSpecialBattle = battle;
                return OfficialSimOutcome.InProgress;
            }

            var finishStatus = checkpoint.TryFinishBattle(battle, out _);
            if (finishStatus != OfficialCheckpointStatus.Ok)
            {
                errorCode = CheckpointErrorCode(finishStatus, "FINISH_BATTLE_FAILED");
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
                    errorCode = CheckpointErrorCode(comp, "FINAL_BOSS_COMPLETE_FAILED");
                    stopReason = comp + ":" + checkpoint.LastActionStatus;
                    return OfficialSimOutcome.SimulationError;
                }
            }
            return OfficialSimOutcome.InProgress;
        }

        private static OfficialTerminationEvidence DriveBattleLoop(
            OfficialBattleSessionAdapter adapter,
            IOfficialSimulationPolicy policy,
            OfficialAppliedExecutionSettings settings,
            int battleIndex,
            string nodeId,
            string encounterId,
            OfficialSimResult result,
            OfficialBattleProgressMonitor progress,
            out string errorCode)
        {
            progress?.BeginBattle();
            var evidence = DriveBattleCommands(adapter, policy, settings, battleIndex, nodeId, encounterId, result, progress, out errorCode);
            progress?.EndBattle(battleIndex, nodeId, encounterId, adapter.Context.Turn, evidence.Outcome);
            return evidence;
        }

        private static OfficialTerminationEvidence DriveBattleCommands(
            OfficialBattleSessionAdapter adapter,
            IOfficialSimulationPolicy policy,
            OfficialAppliedExecutionSettings settings,
            int battleIndex,
            string nodeId,
            string encounterId,
            OfficialSimResult result,
            OfficialBattleProgressMonitor progress,
            out string errorCode)
        {
            errorCode = null;
            bool recordTrace = settings.RecordCommandTrace;
            bool recordBoundaryStates = settings.RecordBoundaryStates;

            // 종료를 판정한 지점에서 그때의 값으로 근거를 만든다. 결과 요약에서 되돌려 복사하지 않는다 (PM-F05-01).
            OfficialTerminationEvidence End(OfficialSimOutcome outcome, string reason) =>
                new OfficialTerminationEvidence(outcome, reason, OfficialSafetyCapKind.None, null, null, result.CommandsExecuted, battleIndex, adapter.Context.Turn);
            OfficialTerminationEvidence EndByCap(OfficialSafetyCapKind kind, int limit, int counter) =>
                new OfficialTerminationEvidence(OfficialSimOutcome.Unfinished, OfficialTerminationEvidence.CapReason(kind, limit), kind, limit, counter, result.CommandsExecuted, battleIndex, adapter.Context.Turn);

            int currentTurn = adapter.Context.Turn;
            int actionsThisTurn = 0;

            while (true)
            {
                var pre = adapter.ClassifyCurrentBattleOutcome(out string preDetail);
                if (pre == OfficialSimOutcome.SimulationError)
                {
                    errorCode = "BATTLE_EMERGENCY_STOPPED";
                    return End(OfficialSimOutcome.SimulationError, preDetail);
                }
                if (pre == OfficialSimOutcome.Victory || pre == OfficialSimOutcome.Defeat || pre == OfficialSimOutcome.Forfeited)
                {
                    return End(pre, pre == OfficialSimOutcome.Defeat
                        ? (adapter.Context.Player.CurrentHP <= 0 ? "HPDepleted" : "RulesDefeat")
                        : (pre == OfficialSimOutcome.Victory ? "BattleVictory" : "Forfeited"));
                }

                if (adapter.Context.Turn > settings.BattleTurnLimit)
                    return EndByCap(OfficialSafetyCapKind.BattleTurn, settings.BattleTurnLimit, adapter.Context.Turn);
                if (adapter.Context.Turn != currentTurn)
                {
                    currentTurn = adapter.Context.Turn;
                    actionsThisTurn = 0;
                }
                if (actionsThisTurn >= settings.ActionsPerTurnLimit)
                    return EndByCap(OfficialSafetyCapKind.ActionsPerTurn, settings.ActionsPerTurnLimit, actionsThisTurn);

                var legal = adapter.GetLegalCommands(includeForfeit: true);
                if (legal.Count == 0)
                {
                    if (adapter.Context.ActiveChoice != null && adapter.Context.State != BattleState.WaitingDiscard)
                    {
                        errorCode = "UNSUPPORTED_ACTIVE_CHOICE";
                        return End(OfficialSimOutcome.SimulationError, "choiceSeq=" + adapter.Context.ActiveChoice.Id.Sequence + " state=" + adapter.Context.State);
                    }
                    errorCode = "NO_LEGAL_BATTLE_COMMANDS";
                    return End(OfficialSimOutcome.SimulationError, "state=" + adapter.Context.State + " turn=" + adapter.Context.Turn);
                }

                progress?.BeforeDecision(adapter.Context, actionsThisTurn);
                var state = adapter.CaptureState();
                var chosen = policy.SelectCommand(state, legal);
                var canonical = chosen == null ? null : legal.FirstOrDefault(c => c.Equals(chosen));
                progress?.AfterDecision(policy.PolicyId, state, legal, canonical);
                if (canonical == null)
                {
                    result.IllegalCommandAttempts++;
                    return End(OfficialSimOutcome.IllegalCommand, chosen == null ? "NullCommand" : "IllegalBattleCommand:" + chosen.Key);
                }

                int battleCmdIndex = ++result.CommandsExecuted;
                if (recordTrace)
                    result.CommandTrace.Add(canonical.Key);
                if (recordTrace || recordBoundaryStates)
                    result.ExecutedCommands.Add(canonical);
                if (recordBoundaryStates)
                {
                    AppendBattleBoundary(
                        result,
                        commandIndex: battleCmdIndex,
                        command: canonical,
                        phase: state.Phase,
                        nodeId: nodeId,
                        encounterId: encounterId,
                        battleIndex: battleIndex,
                        kind: OfficialBoundaryKind.BeforeBattleCommand,
                        snapshot: adapter.CaptureBattleStateSnapshot(),
                        executionOutcome: null);
                }
                actionsThisTurn++;

                int turnBefore = adapter.Context.Turn;
                int stepsBefore = adapter.AutoAttackStepsExecuted;
                int nextJuBefore = adapter.Context.Events.NextJuSequence;
                int sessionSequence = adapter.Context.SessionId.SessionSequence;

                var stepOutcome = adapter.TryExecute(canonical, legal, battleCmdIndex, out string stepDetail);

                int nextJuAfter = adapter.Context.Events.NextJuSequence;
                int stepsTaken = adapter.AutoAttackStepsExecuted - stepsBefore;
                result.CommandExecutions.Add(new OfficialCommandExecutionRecord(
                    commandIndex: battleCmdIndex,
                    command: canonical,
                    battleIndex: battleIndex,
                    sessionSequence: sessionSequence,
                    nodeId: nodeId,
                    turn: turnBefore,
                    actionOrdinal: actionsThisTurn,
                    firstJuSequence: nextJuAfter > nextJuBefore ? nextJuBefore : 0,
                    lastJuSequence: nextJuAfter > nextJuBefore ? nextJuAfter - 1 : 0,
                    autoAttackSteps: stepsTaken,
                    autoAttackBlockAfter: adapter.Session.NextAutoAttack(null).Stop,
                    executionOutcome: stepOutcome));
                if (recordBoundaryStates)
                {
                    AppendBattleBoundary(
                        result,
                        commandIndex: battleCmdIndex,
                        command: canonical,
                        phase: adapter.CaptureState().Phase,
                        nodeId: nodeId,
                        encounterId: encounterId,
                        battleIndex: battleIndex,
                        kind: OfficialBoundaryKind.AfterBattleCommand,
                        snapshot: adapter.CaptureBattleStateSnapshot(),
                        executionOutcome: stepOutcome);
                }
                if (stepOutcome == OfficialSimOutcome.SimulationError)
                {
                    errorCode = "BATTLE_EXECUTION_ERROR";
                    return End(OfficialSimOutcome.SimulationError, stepDetail);
                }
                if (stepOutcome == OfficialSimOutcome.IllegalCommand)
                {
                    result.IllegalCommandAttempts++;
                    return End(OfficialSimOutcome.IllegalCommand, stepDetail);
                }
                if (stepOutcome == OfficialSimOutcome.Unfinished)
                    return EndByCap(OfficialSafetyCapKind.AutoAttackSteps, settings.AutoAttackStepLimit, stepsTaken);
                if (stepOutcome == OfficialSimOutcome.Forfeited)
                    return End(OfficialSimOutcome.Forfeited, "Forfeited");
                if (stepOutcome == OfficialSimOutcome.Victory || stepOutcome == OfficialSimOutcome.Defeat)
                {
                    return End(stepOutcome, stepOutcome == OfficialSimOutcome.Defeat
                        ? (adapter.Context.Player.CurrentHP <= 0 ? "HPDepleted" : "RulesDefeat")
                        : "BattleVictory");
                }
            }
        }

        /// <summary>런에 등록된 마지막 카드 번호. 전투 안에서만 쓰는 임시 카드 번호는 등록되지 않으므로 세지 않는다.</summary>
        private static int LastRunCardSequence(RunState run) =>
            (run.IdRegistry == null ? Enumerable.Empty<int>() : run.IdRegistry.SnapshotRecords().Where(r => r.Id.Kind == RunInstanceKind.Card).Select(r => r.Id.Sequence)).DefaultIfEmpty(0).Max();

        /// <summary>실행 루프가 그 전투에서 실제로 내린 명령 수. 실행기가 거부한 마지막 명령도 센다 (EXEC06-D03).</summary>
        private static int CountBattleCommands(OfficialSimResult result, int battleIndex)
        {
            int count = 0;
            for (int i = result.CommandExecutions.Count - 1; i >= 0 && result.CommandExecutions[i].BattleIndex == battleIndex; i--) count++;
            return count;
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

        internal static OfficialSimResult CreateBaseResult(OfficialAppliedExecutionSettings settings)
        {
            return new OfficialSimResult
            {
                AppliedSettings = settings,
                ClassId = settings.ClassId,
                Seed = settings.Seed,
                PolicySeed = settings.AppliedPolicySeed,
                PolicyId = settings.PolicyId,
                PolicyVersion = settings.PolicyVersion,
                ContentFingerprint = settings.ContentFingerprint,
                Scope = settings.Scope,
                MaxFloor = settings.MaxFloor,
                IsStandaloneBattle = settings.IsStandaloneBattle,
                BoundaryStatesRecorded = settings.RecordBoundaryStates,
                Outcome = OfficialSimOutcome.InProgress,
                Classification = "InProgress"
            };
        }

        private static OfficialSimResult FinalizeRunResult(
            OfficialSimResult result,
            RunState run,
            OfficialRunSavePhase savePhase,
            OfficialSimOutcome outcome,
            string reason,
            int pendingEventLethalGen,
            IReadOnlyList<string> pendingSpecialCards,
            IReadOnlyList<string> pendingEventCardChoices) =>
            FinalizeRunResult(
                result,
                run,
                savePhase,
                new OfficialTerminationEvidence(outcome, reason, OfficialSafetyCapKind.None, null, null, result.CommandsExecuted, originBattleIndex: -1, turn: null),
                pendingEventLethalGen,
                pendingSpecialCards,
                pendingEventCardChoices);

        private static OfficialSimResult FinalizeRunResult(
            OfficialSimResult result,
            RunState run,
            OfficialRunSavePhase savePhase,
            OfficialTerminationEvidence termination,
            int pendingEventLethalGen,
            IReadOnlyList<string> pendingSpecialCards,
            IReadOnlyList<string> pendingEventCardChoices)
        {
            var outcome = termination.Outcome;
            string reason = termination.Reason;
            result.Termination = termination;
            result.Outcome = outcome;
            result.Classification = ClassificationOf(outcome);
            result.EndReason = reason;
            PopulateRunSummary(result, run);
            var snapshot = OfficialStateComparer.CaptureRun(run, savePhase, outcome, reason, pendingEventLethalGen, pendingSpecialCards, pendingEventCardChoices);
            result.FinalRunSnapshot = snapshot;
            result.FinalStateHash = snapshot.SummaryHash;
            if (result.BoundaryStatesRecorded)
            {
                result.BoundaryStates.Add(new OfficialBoundaryStateRecord(
                    sequence: result.BoundaryStates.Count,
                    commandIndex: result.CommandsExecuted,
                    command: null,
                    phase: OfficialSimPhase.Terminal,
                    nodeId: run?.CurrentNodeId ?? string.Empty,
                    encounterId: string.Empty,
                    battleIndex: -1,
                    boundaryKind: OfficialBoundaryKind.RunFinal,
                    runSnapshot: snapshot,
                    executionOutcome: outcome));
            }
            return result;
        }

        private static OfficialSimResult FailStandaloneBattleWithError(
            OfficialSimResult result,
            string errorCode,
            string detail,
            OfficialBattleSessionAdapter adapter)
        {
            result.Outcome = OfficialSimOutcome.SimulationError;
            result.Classification = BattleOutcomeClassification.SimulationError;
            result.ErrorCode = errorCode;
            result.ErrorDetail = detail;
            result.EndReason = errorCode;
            result.Termination = new OfficialTerminationEvidence(OfficialSimOutcome.SimulationError, errorCode, OfficialSafetyCapKind.None, null, null, result.CommandsExecuted, originBattleIndex: -1, turn: null);
            OfficialBattleStateSnapshot snap = null;
            if (adapter != null)
            {
                try { snap = adapter.CaptureBattleStateSnapshot(); }
                catch (OfficialStateInspectionException ex)
                {
                    snap = OfficialBattleStateSnapshot.CreateUncomparableFailure("STATE_INSPECTION_FAILED", ex.Message);
                }
                try
                {
                    result.FinalRunSnapshot = OfficialStateComparer.CaptureRun(
                        adapter.Session.Run,
                        OfficialRunSavePhase.BattleEntry,
                        OfficialSimOutcome.SimulationError,
                        errorCode);
                }
                catch (OfficialStateInspectionException ex)
                {
                    result.FinalRunSnapshot = OfficialRunStateSnapshot.CreateUncomparableFailure("STATE_INSPECTION_FAILED", ex.Message);
                }
            }
            else
            {
                snap = OfficialBattleStateSnapshot.CreateUncomparableFailure(errorCode, detail);
            }
            result.FinalBattleSnapshot = snap;
            result.FinalStateHash = snap.SummaryHash;
            return result;
        }

        private static OfficialSimResult FailWithError(
            OfficialSimResult result,
            string errorCode,
            string detail,
            RunState run,
            OfficialRunSavePhase savePhase,
            int pendingEventLethalGen = 0,
            IReadOnlyList<string> pendingSpecialCards = null,
            IReadOnlyList<string> pendingEventCardChoices = null)
        {
            result.Outcome = OfficialSimOutcome.SimulationError;
            result.Classification = BattleOutcomeClassification.SimulationError;
            result.ErrorCode = errorCode;
            result.ErrorDetail = detail;
            result.EndReason = errorCode;
            result.Termination = new OfficialTerminationEvidence(OfficialSimOutcome.SimulationError, errorCode, OfficialSafetyCapKind.None, null, null, result.CommandsExecuted, originBattleIndex: -1, turn: null);
            PopulateRunSummary(result, run);
            OfficialRunStateSnapshot snapshot;
            try
            {
                snapshot = OfficialStateComparer.CaptureRun(run, savePhase, OfficialSimOutcome.SimulationError, errorCode, pendingEventLethalGen, pendingSpecialCards, pendingEventCardChoices);
            }
            catch (OfficialStateInspectionException ex)
            {
                snapshot = OfficialRunStateSnapshot.CreateUncomparableFailure("STATE_INSPECTION_FAILED", ex.Message);
            }
            result.FinalRunSnapshot = snapshot;
            result.FinalStateHash = snapshot.SummaryHash;
            if (result.BoundaryStatesRecorded && run != null)
            {
                result.BoundaryStates.Add(new OfficialBoundaryStateRecord(
                    sequence: result.BoundaryStates.Count,
                    commandIndex: result.CommandsExecuted,
                    command: null,
                    phase: OfficialSimPhase.Terminal,
                    nodeId: run.CurrentNodeId ?? string.Empty,
                    encounterId: string.Empty,
                    battleIndex: -1,
                    boundaryKind: OfficialBoundaryKind.RunFinal,
                    runSnapshot: snapshot,
                    executionOutcome: OfficialSimOutcome.SimulationError));
            }
            return result;
        }

        private static void AppendRunBoundary(
            OfficialSimResult result,
            int commandIndex,
            OfficialSimCommand command,
            OfficialSimPhase phase,
            RunState run,
            OfficialRunSavePhase savePhase,
            OfficialSimOutcome outcome,
            string reason,
            int pendingEventLethalGen,
            IReadOnlyList<string> pendingSpecialCards,
            IReadOnlyList<string> pendingEventCardChoices,
            OfficialBoundaryKind kind,
            OfficialSimOutcome? executionOutcome = null)
        {
            var snap = OfficialStateComparer.CaptureRun(run, savePhase, outcome, reason, pendingEventLethalGen, pendingSpecialCards, pendingEventCardChoices);
            result.BoundaryStates.Add(new OfficialBoundaryStateRecord(
                sequence: result.BoundaryStates.Count,
                commandIndex: commandIndex,
                command: command,
                phase: phase,
                nodeId: run?.CurrentNodeId ?? string.Empty,
                encounterId: string.Empty,
                battleIndex: -1,
                boundaryKind: kind,
                runSnapshot: snap,
                executionOutcome: executionOutcome));
        }

        private static void AppendBattleBoundary(
            OfficialSimResult result,
            int commandIndex,
            OfficialSimCommand command,
            OfficialSimPhase phase,
            string nodeId,
            string encounterId,
            int battleIndex,
            OfficialBoundaryKind kind,
            OfficialBattleStateSnapshot snapshot,
            OfficialSimOutcome? executionOutcome = null)
        {
            result.BoundaryStates.Add(new OfficialBoundaryStateRecord(
                sequence: result.BoundaryStates.Count,
                commandIndex: commandIndex,
                command: command,
                phase: phase,
                nodeId: nodeId,
                encounterId: encounterId,
                battleIndex: battleIndex,
                boundaryKind: kind,
                battleSnapshot: snapshot,
                executionOutcome: executionOutcome));
        }

        private static OfficialSimPhase InferPostRunPhase(
            OfficialRunCheckpointSession checkpoint,
            IReadOnlyList<string> pendingSpecialCards,
            int pendingEventLethalGen,
            IReadOnlyList<string> pendingEventCardChoices)
        {
            var run = checkpoint?.Run;
            if (run == null || run.Outcome != RunOutcome.InProgress || !checkpoint.IsPlayable)
                return OfficialSimPhase.Terminal;
            if (pendingSpecialCards != null) return OfficialSimPhase.EventSpecialBattleReward;
            if (checkpoint.TryGetRevealedReward(out var offer) && !offer.Confirmed) return OfficialSimPhase.BattleReward;
            if (checkpoint.Phase == OfficialRunSavePhase.ShopOpen) return OfficialSimPhase.Shop;
            if (checkpoint.Phase == OfficialRunSavePhase.RestPending) return OfficialSimPhase.Rest;
            if (checkpoint.Phase == OfficialRunSavePhase.EventPending)
            {
                if (pendingEventLethalGen > 0) return OfficialSimPhase.EventLethalConfirm;
                if (pendingEventCardChoices != null && pendingEventCardChoices.Count > 0) return OfficialSimPhase.EventCardChoice;
                return OfficialSimPhase.Event;
            }
            return OfficialSimPhase.Map;
        }

        private static string CheckpointErrorCode(OfficialCheckpointStatus status, string fallbackCode)
        {
            if (status == OfficialCheckpointStatus.SaveFailed) return "CHECKPOINT_SAVE_FAILED";
            if (status == OfficialCheckpointStatus.SaveBlocked) return "CHECKPOINT_SAVE_BLOCKED";
            return fallbackCode;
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
            if (run == null) return OfficialSimFreeze.List<int>(null);
            var floors = new List<int>();
            for (int f = 1; f <= 5; f++)
            {
                if (run.VisitedNodeIds.Contains("F" + f.ToString(CultureInfo.InvariantCulture) + "-N9"))
                    floors.Add(f);
            }
            return OfficialSimFreeze.List(floors);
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

        /// <summary>보고·식별용 전투 요약 해시. 실제 상태 동등성 판정은 <see cref="OfficialStateComparer.CompareBattle"/>을 사용한다 (PM-F07).</summary>
        public static string ComputeBattleStateHash(BattleContext c) =>
            OfficialStateComparer.CaptureBattle(c).SummaryHash;

        /// <summary>보고·식별용 런 요약 해시. 실제 상태 동등성 판정은 <see cref="OfficialStateComparer.CompareRun"/>을 사용한다 (PM-F07).</summary>
        public static string ComputeRunStateHash(RunState run, OfficialSimOutcome outcome, string reason, OfficialRunSavePhase savePhase = OfficialRunSavePhase.Map) =>
            OfficialStateComparer.CaptureRun(run, savePhase, outcome, reason).SummaryHash;

        private static RunStartProfile CreateUnlockedProfile(string classId)
        {
            var meta = MetaSaveDTO.New();
            if (!string.IsNullOrEmpty(classId) && classId != "NEC" && !meta.UnlockedClasses.Contains(classId))
                meta.UnlockedClasses.Add(classId);
            return RunStartProfile.FromMeta(meta);
        }
    }
}
