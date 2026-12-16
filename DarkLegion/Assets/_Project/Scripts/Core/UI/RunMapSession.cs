using System;
using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    public enum MapNodeState
    {
        Visited,
        Current,
        Upcoming
    }

    public sealed class MapNodeView
    {
        public int Floor;
        public int Node;
        public string Id;
        public NodeKind Kind;
        public string KindLabel;
        public MapNodeState State;
        /// <summary>현재 노드이고 화면이 연결되어 있다.</summary>
        public bool Enterable;
    }

    public sealed class RunMapSnapshot
    {
        public int Floor;
        public int Node;
        /// <summary>런의 마지막 층 (2층 모드 2, 5층 모드 5).</summary>
        public int Floors;
        public int Hp;
        public int MaxHp;
        public int Gold;
        public int FusionCharge;
        /// <summary>융합 성소에서 받은 무료 융합이 다음 전투를 기다린다 (D-62).</summary>
        public bool FreeFusionPending;
        public int DeckCount;
        public string[] Relics = new string[0];
        public RunOutcome Outcome;
        public MapNodeView[] Nodes = new MapNodeView[0];
    }

    public sealed class BattleResultView
    {
        public BattleOutcome Battle;
        public RunOutcome Run;
        public string NodeId;
        public NodeKind Kind;
        public int HpBefore;
        public int HpAfter;
        public int MaxHp;
        /// <summary>승리 보상 골드 (`RewardFlow`, D-75). 패배면 0.</summary>
        public int RewardGold;
        /// <summary>카드 3택1 후보 (건너뛰기는 선택 없이 확정, D-37). 패배면 비어 있다.</summary>
        public string[] CardChoices = new string[0];
        /// <summary>엘리트 유물 후보. 하나를 골라야 확정된다.</summary>
        public string[] RelicChoices = new string[0];
        /// <summary>보스 유물 (자동 지급, D-16). 없으면 null.</summary>
        public string AutoRelic;
        public bool NeedsRelicChoice => RelicChoices.Length > 0;
        /// <summary>승리했고 아직 확정하지 않았다. 패배·이미 확정이면 false.</summary>
        public bool CanConfirm;
    }

    /// <summary>
    /// 18노드 맵 → 전투 → 결과·보상 선택 → 맵 (`37` §1·§2, D-37·D-66·D-67). 규칙은 <see cref="RunFlow"/>·<see cref="RunBattle"/>·
    /// <see cref="RewardFlow"/>를 그대로 부른다. 승리하면 보상 후보를 보여 주고, <see cref="ConfirmReward"/>가 마지막 확인(D-67)과
    /// 노드 완료를 한 번만 한다. 이벤트와 휴식은 각 화면의 계속 콜백에서 진행한다.
    /// </summary>
    public sealed class RunMapSession
    {
        readonly GameDataLoadResult _data;
        BattleScreenSession _active;
        bool _nodeScreenOpen;
        int _hpBefore;
        NodeKind _activeKind;
        string _activeNodeId;
        PendingReward _reward;

        public RunState Run { get; private set; }

        public RunMapSession(RunState run, GameDataLoadResult data)
        {
            Run = run ?? throw new ArgumentNullException(nameof(run));
            _data = data ?? throw new ArgumentNullException(nameof(data));
        }

        /// <summary>타이틀이 없을 때의 새 NEC 런: HP 80, 시작 덱 10장, 피의 잔 (`18` §2).</summary>
        public static RunMapSession NewNecRun(GameDataLoadResult data, long seed, bool tutorialEnabled)
        {
            return new RunMapSession(NewRun(seed, tutorialEnabled), data);
        }

        /// <summary>IMP-044 FIX-01: 공식 카탈로그 기반 신규 런 세션. 실패 시 예외(레거시 대체 금지).</summary>
        public static RunMapSession NewOfficialRun(
            OfficialProductCatalog official,
            GameDataLoadResult data,
            string runId,
            long seed,
            string classId,
            RunStartProfile profile,
            bool tutorialEnabled = false)
        {
            if (official == null) throw new ArgumentNullException(nameof(official));
            var started = official.TryStartOfficialRun(runId, seed, classId, profile, tutorialEnabled);
            if (!started.Started || started.Run == null)
                throw new InvalidOperationException($"공식 런을 시작할 수 없습니다: {started.Status}");
            return new RunMapSession(started.Run, data ?? new GameDataLoadResult());
        }

        static RunState NewRun(long seed, bool tutorialEnabled) =>
            RunFlow.NewRun("RUN-1", seed, "NEC", BattleScreenSession.StartHp, BattleScreenSession.NecStartDeck,
                new[] { BattleScreenSession.StartRelicId }, tutorialEnabled);

        public void Restart(long seed)
        {
            bool tutorial = Run.TutorialEnabled;
            Run = NewRun(seed, tutorial);
            _active = null;
            _nodeScreenOpen = false;
            _reward = null;
        }

        public static bool IsBattleKind(NodeKind kind) => kind == NodeKind.Battle || kind == NodeKind.Elite || kind == NodeKind.Boss;

        public static string KindLabel(NodeKind kind)
        {
            switch (kind)
            {
                case NodeKind.Battle: return "전투";
                case NodeKind.Elite: return "엘리트";
                case NodeKind.Boss: return "보스";
                case NodeKind.Event: return "이벤트";
                case NodeKind.Rest: return "휴식";
                case NodeKind.Shop: return "상점";
                case NodeKind.Sanctuary: return "융합 성소";
                default: return "보물";
            }
        }

        NodeKind CurrentKind => RunMap.KindOf(Run);

        bool CanEnterCurrent => Run.Outcome == RunOutcome.InProgress && _active == null && !_nodeScreenOpen
            && (IsBattleKind(CurrentKind) || CurrentKind == NodeKind.Rest || CurrentKind == NodeKind.Event || CurrentKind == NodeKind.Sanctuary
                || CurrentKind == NodeKind.Shop);

        public bool CanEnter(int floor, int node) => CanEnterCurrent && floor == Run.Floor && node == Run.Node;

        public RunMapSnapshot Capture()
        {
            var snap = new RunMapSnapshot
            {
                Floor = Run.Floor,
                Node = Run.Node,
                Floors = Run.LastFloor,
                Hp = Run.CurrentHp,
                MaxHp = Run.MaxHp,
                Gold = Run.Gold,
                FusionCharge = Run.FusionCharge,
                FreeFusionPending = Run.FreeFusionPending,
                DeckCount = Run.Deck.Count,
                Relics = Run.Relics.ToArray(),
                Outcome = Run.Outcome
            };
            int current = (Run.Floor - 1) * RunMap.NodesPerFloor + (Run.Node - 1);
            var nodes = new List<MapNodeView>();
            for (int f = 1; f <= Run.LastFloor; f++)
            {
                for (int n = 1; n <= RunMap.NodesPerFloor; n++)
                {
                    int index = (f - 1) * RunMap.NodesPerFloor + (n - 1);
                    var kind = RunMap.KindOf(Run, f, n);
                    var state = Run.Outcome == RunOutcome.Victory || index < current ? MapNodeState.Visited
                        : index == current ? MapNodeState.Current : MapNodeState.Upcoming;
                    nodes.Add(new MapNodeView
                    {
                        Floor = f,
                        Node = n,
                        Id = RunState.NodeId(f, n),
                        Kind = kind,
                        KindLabel = KindLabel(kind),
                        State = state,
                        Enterable = state == MapNodeState.Current && CanEnterCurrent
                    });
                }
            }
            snap.Nodes = nodes.ToArray();
            return snap;
        }

        /// <summary>현재 노드의 전투를 시작한다. 전투 화면은 이 세션을 그대로 쓴다.</summary>
        public BattleScreenSession EnterBattle()
        {
            if (!CanEnterCurrent || !IsBattleKind(CurrentKind))
                throw new InvalidOperationException($"{Run.CurrentNodeId}에는 전투로 들어갈 수 없다");
            return StartBattle(CurrentKind, forced: false);
        }

        public BattleScreenSession ResumeForcedBattle()
        {
            if (!CanEnterCurrent || CurrentKind != NodeKind.Event)
                throw new InvalidOperationException("강제 전투를 재개할 수 없습니다.");
            return StartBattle(NodeKind.Battle, forced: true);
        }

        public SaveData CaptureBattleReward()
        {
            if (!Result().CanConfirm) throw new InvalidOperationException("확정할 보상이 없습니다.");
            return RunSave.CaptureRewardPending(Run, _reward);
        }

        public bool VisitFusionSanctuary(Action onComplete = null)
        {
            if (!CanEnterCurrent || CurrentKind != NodeKind.Sanctuary) return false;
            if (!SanctuaryFlow.Visit(Run)) return false;
            onComplete?.Invoke();
            return true;
        }

        public EventScreenSession EnterEvent(Action<BattleScreenSession> onComplete, Func<string, string> nameOf = null)
        {
            if (!CanEnterCurrent || CurrentKind != NodeKind.Event)
                throw new InvalidOperationException($"{Run.CurrentNodeId}에는 이벤트로 들어갈 수 없다");

            var run = Run;
            if (onComplete == null) throw new ArgumentNullException(nameof(onComplete));
            string eventId = EventFlow.Enter(run, _data);
            var session = new EventScreenSession(run.Floor, eventId, run, _data, result =>
            {
                if (!IsCurrentScreen(run, result.NodeId)) return;
                BattleScreenSession forced = null;
                if (run.Outcome == RunOutcome.InProgress)
                {
                    if (result.ForcedBattle) forced = StartBattle(NodeKind.Battle, forced: true);
                    else RunProgression.TryCompleteNode(run, run.RunId, result.NodeId, out _);
                }
                _nodeScreenOpen = false;
                onComplete(forced);
            }, nameOf);
            _nodeScreenOpen = true;
            return session;
        }

        public RestScreenSession EnterRest(Action onComplete = null, Func<string, string> nameOf = null)
        {
            if (!CanEnterCurrent || CurrentKind != NodeKind.Rest)
                throw new InvalidOperationException($"{Run.CurrentNodeId}에는 휴식으로 들어갈 수 없다");

            var run = Run;
            var session = new RestScreenSession(run, _data, result =>
            {
                if (!IsCurrentScreen(run, result.NodeId) || run.Outcome != RunOutcome.InProgress) return;
                RunProgression.TryCompleteNode(run, run.RunId, result.NodeId, out _);
                _nodeScreenOpen = false;
                onComplete?.Invoke();
            }, nameOf);
            _nodeScreenOpen = true;
            return session;
        }

        bool IsCurrentScreen(RunState run, string nodeId) =>
            _nodeScreenOpen && ReferenceEquals(run, Run) && nodeId == Run.CurrentNodeId;

        BattleScreenSession StartBattle(NodeKind rewardKind, bool forced)
        {
            int hpBefore = Run.CurrentHp;
            var session = forced ? BattleScreenSession.StartForced(Run, _data) : BattleScreenSession.Start(Run, _data);
            _hpBefore = hpBefore;
            _activeKind = rewardKind;
            _activeNodeId = Run.CurrentNodeId;
            _reward = null;
            _active = session;
            return session;
        }

        /// <summary>끝난 전투의 결과. 아직 안 끝났으면 예외. 노드는 <see cref="ConfirmReward"/> 전까지 넘기지 않는다.</summary>
        public BattleResultView Result()
        {
            if (_active == null) throw new InvalidOperationException("전투 중이 아니다");
            _active.Settle();
            var outcome = _active.Context.Outcome;
            if (outcome == BattleOutcome.None) throw new InvalidOperationException("전투가 아직 끝나지 않았다");
            var view = new BattleResultView
            {
                Battle = outcome,
                Run = Run.Outcome,
                NodeId = _activeNodeId,
                Kind = _activeKind,
                HpBefore = _hpBefore,
                HpAfter = Run.CurrentHp,
                MaxHp = Run.MaxHp
            };
            if (outcome == BattleOutcome.Victory)
            {
                _reward = _reward ?? RewardFlow.ForBattle(Run, _activeKind, _data);
                view.RewardGold = _reward.Gold;
                view.CardChoices = _reward.CardChoices.ToArray();
                view.RelicChoices = _reward.RelicChoices.ToArray();
                view.AutoRelic = string.IsNullOrEmpty(_reward.AutoRelic) ? null : _reward.AutoRelic;
                view.CanConfirm = !_reward.Confirmed;
            }
            return view;
        }

        /// <summary>
        /// 보상 선택 확정 (D-67). cardIndex null = 카드 건너뛰기(D-37), 엘리트는 relicIndex가 필요하다.
        /// 성공하면 골드·카드·유물을 한 번만 받고 노드를 완료한다. 패배·입력 오류·이미 확정이면 아무것도 바꾸지 않고 false.
        /// </summary>
        public bool ConfirmReward(int? cardIndex, int? relicIndex)
        {
            if (_active == null) return false;
            var view = Result();
            if (!view.CanConfirm) return false;
            if (!RewardFlow.Confirm(Run, _reward, cardIndex, relicIndex)) return false;
            if (!RunProgression.TryCompleteNode(Run, Run.RunId, _activeNodeId, out _)) return false;
            _active = null;
            return true;
        }
    }
}
