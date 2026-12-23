using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>
    /// 제품 런의 화면 단계 조정자 (IMP-057B, DC-ARC-02·03, §7.10). 규칙 판정과 저장은 <see cref="OfficialRunCheckpointSession"/>,
    /// 정산은 <see cref="OfficialSettlementRecovery"/>가 맡는다. 여기서는 어느 화면을 보일지, 저장이 어느 시점에 실패했는지,
    /// 재시도 뒤 어디로 이어 갈지만 정한다. 완료 키를 만들거나 저장 순서를 바꾸지 않는다.
    /// 런 세션은 새 런·이어하기 때 하나만 만들고 타이틀로 가거나 정산이 끝나면 버린다.
    /// </summary>
    public sealed class RunScreenSession
    {
        static int _serial;

        readonly string _directory;
        readonly ISaveFileSystem _files;
        readonly OfficialProductCatalog _official;
        readonly GameDataLoadResult _eventData;
        readonly OfficialRunCheckpointStore _runs;
        readonly OfficialProfileFileStore _profiles;
        readonly IRunPlayClock _clock;
        readonly Func<string> _newRunId;
        readonly Func<long> _newSeed;
        readonly UiReadModelChannel<RunViewModel> _readModel;

        OfficialRunCheckpointSession _run;
        BattleScreenSession _battle;
        RunScreen _screen;
        RunTitleView _title;
        RunError _error;
        Action _afterRetry;
        Func<bool> _retry;
        bool _battleResumed;
        IReadOnlyList<string> _specialCards;
        NodeCompletionResult _completion;
        NodeOutcomeView _outcome;
        RunSummaryView _leftFloor;
        RunSettlementReceipt _receipt;
        volatile bool _settling;
        string _rejected;
        bool _inactive;

        public RunScreenSession(
            string directory,
            OfficialProductCatalog official,
            GameDataLoadResult eventData = null,
            ISaveFileSystem files = null,
            IRunPlayClock clock = null,
            Func<string> newRunId = null,
            Func<long> newSeed = null)
        {
            _directory = directory;
            _files = files ?? new PhysicalSaveFileSystem();
            _official = official ?? throw new ArgumentNullException(nameof(official));
            _eventData = eventData ?? new GameDataLoadResult();
            _runs = new OfficialRunCheckpointStore(directory, _files);
            _profiles = new OfficialProfileFileStore(directory, _files);
            _clock = clock ?? new StopwatchRunPlayClock();
            _newRunId = newRunId ?? (() => "RUN-" + Guid.NewGuid().ToString("N"));
            _newSeed = newSeed ?? (() => BitConverter.ToInt64(Guid.NewGuid().ToByteArray(), 0));
            _readModel = new UiReadModelChannel<RunViewModel>("Run#" + System.Threading.Interlocked.Increment(ref _serial), Capture);
            CleanUpTemporaryFiles();
            _title = ReadTitle();
        }

        public IUiReadModelSource<RunViewModel> ReadModel => _readModel;

        public RunScreen Screen => _screen;

        public RunError Error => _error;

        /// <summary>비상 중단으로 바꾼 마지막 예외. 화면이 기록에 남긴다.</summary>
        public Exception LastException { get; private set; }

        /// <summary>열려 있는 전투의 화면 세션. 전투 화면이 아니면 null.</summary>
        public BattleScreenSession Battle => _battle;

        // ===== 타이틀 =====

        /// <summary>새 런. 첫 실행이면 새 프로필을 먼저 만든다. 저장에 성공해야 맵을 연다.</summary>
        public bool StartNew(string classId)
        {
            if (!Ready(RunScreen.Title)) return false;
            string runId = _newRunId();
            long seed = _newSeed();
            return StartNew(classId, runId, seed);
        }

        bool StartNew(string classId, string runId, long seed)
        {
            // 진행 중·정산 대기·이어 할 수 없는 저장이 있으면 프로필도 만들지 않는다.
            if (!ReadTitle().CanStartNew) return Reject("StartBlocked");
            if (!_profiles.HasProfile)
            {
                var created = _profiles.TryCreateNew(out _, out _, out var failure);
                if (created != OfficialProfileStoreStatus.Ok)
                    return Fail(RunErrorKind.SaveFailed, RunSavePoint.StartRun, CodeOf(failure), () => StartNew(classId, runId, seed));
            }
            var profile = OfficialSettlementRecovery.ReadOfficialRunStartProfile(_runs, _profiles, _official);
            var status = OfficialRunCheckpointSession.TryStartNew(_runs, _official, runId, seed, classId, profile, out var run, _eventData);
            if (run == null) return Reject(status.ToString());
            _run = run;
            return Settle(status, RunSavePoint.StartRun, Route);
        }

        /// <summary>이어하기 또는 정산 재개. 이어 할 수 없는 저장은 이유를 알리고 파일을 그대로 둔다.</summary>
        public bool Resume()
        {
            if (!Ready(RunScreen.Title)) return false;
            var status = OfficialRunCheckpointSession.TryResume(_runs, _official, out var run, out _, out string error, _eventData);
            if (status == OfficialCheckpointStatus.SettlementPending)
            {
                _screen = RunScreen.Settlement;
                return SettleRun();
            }
            if (status != OfficialCheckpointStatus.Ok)
            {
                if (status == OfficialCheckpointStatus.NoCheckpoint) return Reject(status.ToString());
                _error = SaveProblem(status, error);
                Publish();
                return false;
            }
            _run = run;
            Route();
            _battleResumed = _battle != null;
            Resumed();
            return true;
        }

        /// <summary>
        /// 타이틀로 간다. 마지막 체크포인트는 그대로 남고, 진행 중 전투는 버린다. 포기나 패배로 처리하지 않는다.
        /// 저장 실패 중에는 표가 허용한 시점에만 받는다 (RD-20 §11.2).
        /// </summary>
        public bool ReturnToTitle()
        {
            if (_error != null && !_error.CanReturnToTitle) return false;
            if (_screen == RunScreen.Settlement && _error == null) return false;
            PauseClock();
            CloseBattle();
            _run = null;
            _error = null;
            _retry = null;
            _afterRetry = null;
            _completion = null;
            _leftFloor = null;
            _outcome = null;
            _receipt = null;
            _rejected = null;
            _battleResumed = false;
            _title = ReadTitle();
            _screen = RunScreen.Title;
            Publish();
            return true;
        }

        // ===== 노드 =====

        /// <summary>현재 노드에 들어간다. 유형에 맞는 화면은 진입 저장이 끝난 뒤에만 열린다.</summary>
        public bool EnterNode()
        {
            if (!Ready(RunScreen.Map)) return false;
            switch (_run.Run.Map.KindAt(_run.Run.Floor, _run.Run.Node))
            {
                case NodeKind.Battle:
                case NodeKind.Elite:
                case NodeKind.Boss:
                    return Do(RunSavePoint.EnterNode, OpenBattle, Route);
                case NodeKind.Event:
                    return Do(RunSavePoint.EnterNode, () => _run.TryEnterEvent(out _), Route) || Unavailable();
                case NodeKind.Shop:
                    return Do(RunSavePoint.EnterNode, () => _run.TryEnterShop(out _), Route);
                case NodeKind.Rest:
                    return Do(RunSavePoint.EnterNode, () => _run.TryEnterRest(out _), Route) || Unavailable();
                default:
                    return Reject("UnknownNodeKind");
            }
        }

        /// <summary>진입이 거부됐으면 후보를 만들 수 없는 데이터 오류다. 임의 보상이나 강제 완료로 넘기지 않는다.</summary>
        bool Unavailable()
        {
            if (_error != null || _rejected == null) return false;
            _error = new RunError(RunErrorKind.NodeUnavailable, null, _rejected);
            PauseClock();
            Publish();
            return false;
        }

        /// <summary>효과가 확정된 이벤트·휴식을 끝내고 다음 노드로 간다 (②).</summary>
        public bool CompleteNode()
        {
            if (!Ready(RunScreen.Event) && !Ready(RunScreen.Rest)) return false;
            return Complete();
        }

        bool Complete()
        {
            NodeCompletionResult done = null;
            // 재시도로 저장됐을 때도 층 이동 표시가 남도록 결과를 먼저 받아 둔다. 저장 실패 중에는 화면에 넘기지 않는다.
            var before = RunSummaryView.Of(_run.Run);
            return Do(RunSavePoint.CompleteNode, () => _run.TryCompleteNode(out done), () =>
            {
                _completion = done ?? CompletionAfterRetry(before);
                _leftFloor = _completion.FloorTransitioned ? before : null;
                Route();
            });
        }

        /// <summary>저장 재시도로 끝난 노드 완료의 표시 값. 이미 확정된 런 상태만 읽고 전이를 다시 실행하지 않는다.</summary>
        NodeCompletionResult CompletionAfterRetry(RunSummaryView before)
        {
            var run = _run.Run;
            bool moved = run.Floor != before.Floor;
            return new NodeCompletionResult(NodeCompleteStatus.Ok, before.NodeId, before.Floor, run.Floor, run.CurrentNodeId, moved,
                maxHpBefore: before.MaxHp, maxHpAfter: run.MaxHp, currentHpBefore: before.Hp, currentHpAfter: run.CurrentHp,
                fullHealApplied: moved, runWon: run.Outcome == RunOutcome.Victory);
        }

        // ===== 전투 =====

        /// <summary>끝난 전투를 정산한다. 승리는 보상, 패배는 정산으로 이어지고 비상 중단은 패배로 처리하지 않는다.</summary>
        public bool FinishBattle()
        {
            if (!Ready(RunScreen.Battle) || _battle == null || _specialCards != null) return false;
            var context = _battle.Context;
            if (_battle.Faulted || context.Queue.EmergencyStopped || context.Outcome == BattleOutcome.EmergencyStopped)
                return EmergencyStop(_battle.Faulted ? "BATTLE_COMMAND_FAULT" : "BATTLE_EMERGENCY_STOPPED");
            if (context.Outcome == BattleOutcome.None) return false;
            if (!OfficialEventFlow.IsSpecialBattleSession(_run.Run, context))
                return Do(RunSavePoint.VictoryReward, () => _run.TryFinishBattle(context, out _), LeaveBattle);
            if (context.Outcome == BattleOutcome.Defeat)
                return Do(RunSavePoint.EndRun, () => _run.TryFinishSpecialEventBattle(context, null, true, out _), LeaveBattle);
            _run.TryFinishSpecialEventBattle(context, null, false, out var waiting);
            if (waiting == null || !waiting.NeedsCardChoice) return Reject(_run.LastActionStatus);
            _specialCards = waiting.CardChoices.AsReadOnly();
            _screen = RunScreen.Reward;
            Publish();
            return true;
        }

        /// <summary>비상 중단된 전투를 진입 체크포인트에서 새 세션으로 다시 시작한다 (RD-20 §11.3).</summary>
        public bool RetryBattle()
        {
            if (_error == null || !_error.CanRetryBattle) return false;
            CloseBattle();
            _error = null;
            var status = _run.TryReturnToCheckpoint();
            if (status != OfficialCheckpointStatus.Ok) return EmergencyStop("CHECKPOINT_" + status);
            Route();
            _battleResumed = _battle != null;
            Resumed();
            return _error == null;
        }

        /// <summary>전투 화면이 정착을 확인하지 못한 오류를 비상 중단으로 알린다.</summary>
        public bool EmergencyStop(string code)
        {
            if (_run == null || _error != null) return false;
            PauseClock();
            _error = new RunError(RunErrorKind.EmergencyStopped, null, code);
            Publish();
            return false;
        }

        /// <summary>런 포기를 확정하고 정산한다. 확인 창은 화면이 먼저 띄운다.</summary>
        public bool Forfeit()
        {
            if (_run == null || _error != null || _screen == RunScreen.Settlement || _screen == RunScreen.Result || _specialCards != null) return false;
            return Do(RunSavePoint.EndRun, _run.TryForfeit, LeaveBattle);
        }

        // ===== 보상 =====

        /// <summary>전투 보상을 확정(①)하고 노드를 끝낸다(②). null은 카드 건너뛰기다.</summary>
        public bool ConfirmReward(int? cardIndex)
        {
            if (!Ready(RunScreen.Reward)) return false;
            if (_specialCards != null)
            {
                if (cardIndex.HasValue && (cardIndex.Value < 0 || cardIndex.Value >= _specialCards.Count)) return Reject("InvalidCard");
                return DoEffect(() => _run.TryFinishSpecialEventBattle(_battle.Context, cardIndex, !cardIndex.HasValue, out _), LeaveBattle, null, 0);
            }
            return Do(RunSavePoint.ConfirmEffect, () => _run.TryConfirmReward(cardIndex), Route);
        }

        // ===== 상점 =====

        public bool BuyShopOffer(string offerId) => InShop(() => _run.TryBuyShopOffer(offerId, out _));

        public bool RefreshShop() => InShop(() => _run.TryRefreshShop(out _));

        /// <summary>카드 1장을 제거한다. 마지막 카드면 규칙이 확인을 요구하고, 같은 세대로 다시 불러야 확정된다.</summary>
        public bool RemoveShopCard(int cardInstanceId, bool confirmLethal = false, int confirmationGeneration = 0) =>
            InShop(() => _run.TryRemoveShopCard(cardInstanceId, out _, confirmLethal, confirmationGeneration));

        /// <summary>마지막 카드 제거 확인을 취소한다. 골드·덱·제거 횟수·저장이 바뀌지 않는다.</summary>
        public void CancelShopRemoval() => InShop(() => _run.TryCancelShopRemoval());

        public bool LeaveShop() => InShop(_run == null ? (Func<OfficialCheckpointStatus>)null : _run.TryLeaveShop);

        bool InShop(Func<OfficialCheckpointStatus> command) => Ready(RunScreen.Shop) && Do(RunSavePoint.ConfirmEffect, command, Route);

        // ===== 휴식 =====

        public bool RestHeal() => InRest(() => _run.TryRestHeal(out _));

        public bool RestAcquireBuff(string buffDefinitionId) => InRest(() => _run.TryRestAcquireBuff(buffDefinitionId, out _));

        public bool RestPurify(int targetInstanceSequence) => InRest(() => _run.TryRestPurifyFloorDebuff(targetInstanceSequence, out _));

        bool InRest(Func<OfficialCheckpointStatus> command) => Ready(RunScreen.Rest) && DoEffect(command, Route, null, 0);

        /// <summary>이벤트·휴식의 효과를 확정한다. 결과 표시는 저장이 끝난 뒤 앞뒤 값을 비교해 만든다.</summary>
        bool DoEffect(Func<OfficialCheckpointStatus> command, Action then, string eventId, int option)
        {
            var before = Summary();
            return Do(RunSavePoint.ConfirmEffect, command, () =>
            {
                if (_run.Run.HasConfirmedNodeEffect(before.NodeId))
                    _outcome = NodeOutcomeView.Of(before, RunSummaryView.Of(_run.Run), eventId, option, OfficialEventFlow.FindSession(_run.Run, before.NodeId)?.BranchSuccess == true);
                then();
            });
        }

        /// <summary>런의 표시 값. 특수 전투 보상을 고르는 동안의 HP는 아직 런에 정산되지 않아 전투 값을 쓴다.</summary>
        RunSummaryView Summary()
        {
            var summary = RunSummaryView.Of(_run.Run, _battle?.Context);
            if (_specialCards != null) summary.Hp = Math.Max(0, _battle.Context.Player.CurrentHP);
            return summary;
        }

        // ===== 이벤트 =====

        /// <summary>이벤트 선택. 런·노드 식별자는 현재 노드로 채운다. 강제 전투가 정해지면 저장 뒤 바로 전투로 간다.</summary>
        public bool SelectEvent(OfficialEventRequest request)
        {
            if (request == null || !Ready(RunScreen.Event)) return false;
            request.RunId = _run.Run.RunId;
            request.NodeId = _run.Run.CurrentNodeId;
            var session = OfficialEventFlow.FindSession(_run.Run, request.NodeId);
            int option = session == null ? request.Option : session.AwaitingIntermediate ? 1 : session.AwaitingCard ? session.AwaitOption : request.Option;
            return DoEffect(() => _run.TrySelectEvent(request, out _), Route, session?.EventId, option);
        }

        public bool ConfirmEventLethal(int generation)
        {
            if (!Ready(RunScreen.Event)) return false;
            var session = OfficialEventFlow.FindSession(_run.Run, _run.Run.CurrentNodeId);
            return DoEffect(() => _run.TryConfirmEventLethal(generation, out _), Route, session?.EventId, session?.PendingOption ?? 0);
        }

        public bool CancelEvent() =>
            Ready(RunScreen.Event) && Do(RunSavePoint.ConfirmEffect, () => _run.TryCancelEvent(out _), Route);

        // ===== 재시도 =====

        /// <summary>저장이나 정산을 다시 시도한다. 확정된 상태를 다시 쓸 뿐 비용·보상·난수를 다시 실행하지 않는다.</summary>
        public bool Retry()
        {
            if (_error == null || !_error.CanRetrySave) return false;
            if (_retry != null)
            {
                var again = _retry;
                int failed = _error.FailedRetries + 1;
                _error = null;
                _retry = null;
                bool ok = again();
                if (_error != null)
                {
                    _error = new RunError(_error.Kind, _error.Point, _error.Code, failed);
                    Publish();
                }
                return ok;
            }
            if (_run.RetrySave() != OfficialCheckpointStatus.Ok)
            {
                _error = new RunError(_error.Kind, _error.Point, CodeOf(_run.LastSaveFailure), _error.FailedRetries + 1);
                Publish();
                return false;
            }
            var then = _afterRetry ?? Route;
            _error = null;
            _afterRetry = null;
            return Advance(then);
        }

        // ===== 플레이 시간 =====

        /// <summary>일시정지·포기 확인·앱 비활성 동안 플레이 시간을 멈춘다 (RD-13 U13-8).</summary>
        public void SetInactive(bool inactive)
        {
            _inactive = inactive;
            if (inactive) PauseClock();
            else ResumeClock();
        }

        void PauseClock()
        {
            var run = _run?.Run;
            if (run != null && run.Statistics.IsActivePlayOpen) RunStatisticsFlow.EndActivePlay(run, run.RunId, _clock);
        }

        void ResumeClock()
        {
            var run = _run?.Run;
            if (run == null || _inactive || _error != null || !_run.IsPlayable) return;
            RunStatisticsFlow.BeginActivePlay(run, run.RunId, _clock);
        }

        // ===== 내부 =====

        bool Ready(RunScreen screen) => _error == null && _screen == screen && (screen == RunScreen.Title || _run != null);

        /// <summary>명령 하나를 실행한다. 저장 경계 밖에서 시간이 섞이지 않도록 플레이 시간을 먼저 닫는다.</summary>
        bool Do(RunSavePoint point, Func<OfficialCheckpointStatus> command, Action then)
        {
            _completion = null;
            _leftFloor = null;
            PauseClock();
            OfficialCheckpointStatus status;
            try { status = command(); }
            catch (Exception ex)
            {
                // 화면까지 예외를 올리지 않는다 (DC-ARC-06). 마지막 체크포인트는 그대로 있다.
                LastException = ex;
                return EmergencyStop("RUN_COMMAND_FAULT:" + ex.GetType().Name);
            }
            return Settle(status, point, then);
        }

        bool Settle(OfficialCheckpointStatus status, RunSavePoint point, Action then)
        {
            _rejected = null;
            if (status == OfficialCheckpointStatus.Ok) return Advance(then);
            if (status == OfficialCheckpointStatus.SaveFailed)
            {
                // 런이 끝났으면 어느 명령에서 왔든 종료 결과를 저장하던 중이다 (⑥).
                if (_run.Run.Outcome != RunOutcome.InProgress) point = RunSavePoint.EndRun;
                _afterRetry = then;
                _error = new RunError(RunErrorKind.SaveFailed, point, CodeOf(_run.LastSaveFailure));
                Publish();
                return false;
            }
            _rejected = _run.LastActionStatus ?? status.ToString();
            Resumed();
            return false;
        }

        bool Advance(Action then)
        {
            if (_run.Phase == OfficialRunSavePhase.SettlementPending)
            {
                CloseBattle();
                _screen = RunScreen.Settlement;
                return SettleRun();
            }
            then();
            Resumed();
            return _error == null;
        }

        void Resumed()
        {
            ResumeClock();
            Publish();
        }

        bool Reject(string reason)
        {
            _rejected = reason;
            Publish();
            return false;
        }

        bool Fail(RunErrorKind kind, RunSavePoint point, string code, Func<bool> retry)
        {
            _error = new RunError(kind, point, code);
            _retry = retry;
            Publish();
            return false;
        }

        /// <summary>저장된 단계와 노드 상태로 화면을 정한다. 이어하기와 명령 성공이 같은 길을 쓴다.</summary>
        void Route()
        {
            var run = _run.Run;
            string node = run.CurrentNodeId;
            var kind = run.Map.KindAt(run.Floor, run.Node);
            if (_battle != null)
            {
                _screen = RunScreen.Battle;
                return;
            }
            if (_run.TryGetRevealedReward(out var offer) && !offer.Confirmed)
            {
                _screen = RunScreen.Reward;
                return;
            }
            if (run.HasConfirmedNodeEffect(node) && !run.IsNodeCompleted(node))
            {
                // 이벤트·휴식은 결과를 보인 뒤 [계속]으로 끝낸다. 나머지는 남은 완료(②)만 이어서 한다.
                if (kind == NodeKind.Event || kind == NodeKind.Rest) _screen = kind == NodeKind.Event ? RunScreen.Event : RunScreen.Rest;
                else Complete();
                return;
            }
            switch (_run.Phase)
            {
                case OfficialRunSavePhase.BattleEntry:
                    Do(RunSavePoint.EnterNode, OpenBattle, Route);
                    return;
                case OfficialRunSavePhase.EventPending:
                    _screen = RunScreen.Event;
                    return;
                case OfficialRunSavePhase.ShopOpen:
                    _screen = RunScreen.Shop;
                    return;
                case OfficialRunSavePhase.RestPending:
                    _screen = RunScreen.Rest;
                    return;
                default:
                    _screen = RunScreen.Map;
                    return;
            }
        }

        /// <summary>현재 칸의 전투를 연다. 진입 저장이 끝난 전투만 화면 세션으로 감싼다.</summary>
        OfficialCheckpointStatus OpenBattle()
        {
            BattleContext context;
            OfficialCheckpointStatus status;
            if (_run.Run.Map.KindAt(_run.Run.Floor, _run.Run.Node) == NodeKind.Event)
            {
                status = _run.TryEnterSpecialEventBattle(out var special);
                context = special?.Battle;
            }
            else status = _run.TryEnterBattle(out context);
            if (status == OfficialCheckpointStatus.Ok) _battle = BattleScreenSession.Open(_run.Run, context);
            return status;
        }

        void LeaveBattle()
        {
            CloseBattle();
            Route();
        }

        void CloseBattle()
        {
            _battle?.Close();
            _battle = null;
            _battleResumed = false;
            _specialCards = null;
        }

        /// <summary>정산을 처리하는 중이다. 저장 스레드 밖에서 진행 표시(OVL-02)만 읽는다.</summary>
        public bool IsSettling => _settling;

        /// <summary>프로필을 읽을 수 없는 이유를 오류 창으로 알린다 (PNL-01). 파일은 건드리지 않는다.</summary>
        public bool ReportProfileProblem()
        {
            if (!Ready(RunScreen.Title) || _title?.ProfileProblem == null) return false;
            _error = _title.ProfileProblem;
            Publish();
            return true;
        }

        bool SettleRun()
        {
            _settling = true;
            try { return SettleOnce(); }
            finally { _settling = false; }
        }

        /// <summary>정산을 한 번 진행한다 (§9.5). 같은 키는 정산 조정자가 기존 영수증으로 돌려준다.</summary>
        bool SettleOnce()
        {
            OfficialSettlementRecoveryResult result;
            if (_run == null) OfficialSettlementRecovery.TrySettlePendingFromFiles(_runs, _profiles, _official, out result);
            else OfficialSettlementRecovery.TrySettleSession(_run, _runs, _profiles, _official, out result);
            switch (result.Status)
            {
                case OfficialSettlementRecoveryStatus.Settled:
                    _receipt = result.Receipt;
                    _run = null;
                    _screen = RunScreen.Result;
                    Publish();
                    return true;
                case OfficialSettlementRecoveryStatus.ProfileSaveFailed:
                case OfficialSettlementRecoveryStatus.RunFinalizeFailed:
                    return Fail(RunErrorKind.SettlementFailed, RunSavePoint.Settlement, CodeOf(result.Failure) ?? result.Status.ToString(), SettleRun);
                default:
                    _error = new RunError(
                        result.Status == OfficialSettlementRecoveryStatus.ProfileUnavailable ? RunErrorKind.ProfileUnreadable : RunErrorKind.SettlementConflict,
                        null, result.Status.ToString());
                    Publish();
                    return false;
            }
        }

        RunTitleView ReadTitle()
        {
            var view = new RunTitleView { HasLegacySave = HasLegacySave() };
            var profile = _profiles.TryLoad(out var state, out _, out string profileError);
            if (profile == OfficialProfileStoreStatus.Ok)
            {
                view.Profile = state;
                foreach (var applied in state.SnapshotAppliedSettlements())
                {
                    if (applied.Key.RunId != state.LastSettledRunId) continue;
                    view.LastRunOutcome = applied.Key.Outcome;
                    view.LastRunPerformance = applied.Value.Performance;
                }
            }
            else if (profile == OfficialProfileStoreStatus.NotFound) view.Profile = PlayerProfileState.New();
            else view.Problem = view.ProfileProblem = new RunError(RunErrorKind.ProfileUnreadable, null, "PROFILE_" + profile + (profileError == null ? "" : ":" + Short(profileError)));

            var status = _runs.TryLoad(_official, out var dto, out _, out string error);
            if (status == OfficialCheckpointStatus.NoCheckpoint) return view;
            if (status != OfficialCheckpointStatus.Ok)
            {
                view.Slot = RunSlotState.Blocked;
                view.Problem = SaveProblem(status, error);
                return view;
            }
            view.Slot = dto.Phase == OfficialRunSavePhase.SettlementPending ? RunSlotState.SettlementPending : RunSlotState.InProgress;
            view.ClassId = dto.StartClass;
            view.Floor = dto.Floor;
            view.Node = dto.StageIndex + 1;
            view.Hp = dto.CurrentHp;
            view.MaxHp = dto.MaxHp;
            return view;
        }

        bool HasLegacySave()
        {
            try
            {
                return _files.Exists(Path.Combine(_directory, SaveFileStore.RunFileName)) || _files.Exists(Path.Combine(_directory, SaveFileStore.MetaFileName));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException) { return false; }
        }

        void CleanUpTemporaryFiles()
        {
            try
            {
                _runs.CleanupTemporaryFiles();
                _profiles.CleanupTemporaryFiles();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException) { }
        }

        static RunError SaveProblem(OfficialCheckpointStatus status, string error)
        {
            switch (status)
            {
                case OfficialCheckpointStatus.RestoreRejected:
                    bool content = error != null && error.StartsWith("ContentFingerprint ", StringComparison.Ordinal) && error.Contains("does not match");
                    bool definition = error != null && (error.Contains(" unknown ") || error.Contains("is not an official card"));
                    return new RunError(content ? RunErrorKind.ContentChanged : definition ? RunErrorKind.DefinitionMismatch : RunErrorKind.SaveDamaged, null, status.ToString());
                case OfficialCheckpointStatus.LegacyFormat:
                    return new RunError(RunErrorKind.PreviousVersion, null, status.ToString());
                case OfficialCheckpointStatus.UnsupportedVersion:
                    bool previous = error != null && error.StartsWith(OfficialRunCheckpointStore.PreviousVersionFileName, StringComparison.Ordinal);
                    return new RunError(previous ? RunErrorKind.PreviousVersion : RunErrorKind.UnsupportedVersion, null, status.ToString());
                default:
                    return new RunError(RunErrorKind.SaveDamaged, null, status.ToString());
            }
        }

        static string CodeOf(SaveFileStore.CheckpointDiagnostic failure) => failure == null ? null : Short(failure.Code) + "@" + failure.Stage;

        static string Short(string text) => text == null || text.Length <= 60 ? text : text.Substring(0, 60);

        void Publish() => _readModel.PublishSettled();

        RunViewModel Capture()
        {
            var view = new RunViewModel
            {
                Screen = _screen,
                Title = _screen == RunScreen.Title ? _title : null,
                Error = _error,
                Receipt = _receipt,
                RejectedReason = _rejected
            };
            var run = _run?.Run;
            // 저장하지 못한 동안의 런 값은 아직 확정 결과가 아니므로 넘기지 않는다.
            if (run == null || _run.IsSaveBlocked) return view;
            view.Run = Summary();
            view.Completion = _completion;
            view.LeftFloor = _leftFloor;
            view.BattleResumed = _battleResumed;
            view.SpecialCards = _specialCards;
            view.NodeEffectConfirmed = run.HasConfirmedNodeEffect(run.CurrentNodeId);
            if (view.NodeEffectConfirmed && _outcome?.NodeId == run.CurrentNodeId) view.Outcome = _outcome;
            switch (_screen)
            {
                case RunScreen.Reward:
                    if (_specialCards == null && _run.TryGetRevealedReward(out var offer))
                    {
                        view.Reward = offer;
                        view.RewardHealActual = Math.Min(offer.VictoryHealRequested, Math.Max(0, run.MaxHp - run.CurrentHp));
                    }
                    if (_specialCards != null)
                    {
                        view.SpecialGold = BattleRewardEconomy.GoldFor(BattleRewardKind.SpecialEventBattle, run.Floor);
                        view.SpecialHeal = BattleRewardEconomy.VictoryHealRequestFor(BattleRewardKind.SpecialEventBattle, run.Floor);
                        view.RewardHealActual = Math.Min(view.SpecialHeal, Math.Max(0, run.MaxHp - view.Run.Hp));
                    }
                    break;
                case RunScreen.Shop:
                    if (run.TryGetOfficialShopVisit(run.CurrentNodeId, out var visit))
                    {
                        view.Shop = visit;
                        view.ShopSlots = RunShopView.Of(run, visit);
                    }
                    break;
                case RunScreen.Rest:
                    if (run.TryGetOfficialRestSession(run.CurrentNodeId, out var rest)) view.Rest = rest;
                    view.RestHeal = OfficialRestFlow.PreviewHeal(run);
                    break;
                case RunScreen.Event:
                    view.Event = OfficialEventFlow.Inspect(run, _eventData, run.RunId, run.CurrentNodeId);
                    view.EventOptions = OfficialEventFlow.Options(run, _eventData, run.RunId, run.CurrentNodeId).AsReadOnly();
                    if (!view.NodeEffectConfirmed) view.EventScreen = RunEventView.Of(run, _eventData);
                    break;
            }
            return view;
        }
    }
}
