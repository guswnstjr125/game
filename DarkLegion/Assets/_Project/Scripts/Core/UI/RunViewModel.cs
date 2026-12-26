using System;
using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>제품 화면 단계 (RD-20 §3.1). 저장·정산·오류 오버레이는 이 위에 겹친다.</summary>
    public enum RunScreen
    {
        Title,
        Map,
        Battle,
        Reward,
        Event,
        Shop,
        Rest,
        Settlement,
        Result
    }

    /// <summary>타이틀이 보는 저장 슬롯 상태 (RD-20 §4.1).</summary>
    public enum RunSlotState
    {
        Empty,
        InProgress,
        SettlementPending,
        /// <summary>이어 할 수 없는 공식 저장. 이유는 <see cref="RunTitleView.Problem"/>.</summary>
        Blocked
    }

    /// <summary>타이틀 표시 값. 파일을 읽기만 하고 바꾸지 않는다.</summary>
    public sealed class RunTitleView
    {
        public RunSlotState Slot { get; internal set; }
        public string ClassId { get; internal set; }
        public int Floor { get; internal set; }
        public int Node { get; internal set; }
        public int Hp { get; internal set; }
        public int MaxHp { get; internal set; }
        /// <summary>이전 버전(v1·v2) 저장이나 메타 파일이 남아 있다. 읽지 않고 그대로 둔다.</summary>
        public bool HasLegacySave { get; internal set; }
        /// <summary>이어 할 수 없는 이유 또는 프로필을 읽을 수 없는 이유. 없으면 null.</summary>
        public RunError Problem { get; internal set; }
        /// <summary>프로필을 읽을 수 없는 이유. 런 저장 문제와 따로 둔다. 읽었으면 null.</summary>
        public RunError ProfileProblem { get; internal set; }
        /// <summary>마지막으로 정산한 런의 결과와 실적. 없으면 둘 다 null.</summary>
        public RunOutcome? LastRunOutcome { get; internal set; }
        public RunSettlementPerformance LastRunPerformance { get; internal set; }
        /// <summary>프로필 스냅숏. 파일이 없으면 새 프로필 기본값, 읽을 수 없으면 null.</summary>
        public PlayerProfileState Profile { get; internal set; }

        public bool CanStartNew => Slot == RunSlotState.Empty && Profile != null;
        public bool CanContinue => Slot == RunSlotState.InProgress;
        public bool CanResumeSettlement => Slot == RunSlotState.SettlementPending;
    }

    public sealed class RunMapNodeView
    {
        public int Floor { get; internal set; }
        public int Node { get; internal set; }
        public NodeKind Kind { get; internal set; }
        public bool Completed { get; internal set; }
        public bool Current { get; internal set; }
    }

    public sealed class RunBuffView
    {
        public string DefinitionId { get; internal set; }
        public int Value { get; internal set; }
        /// <summary>노드 버프의 남은 노드 수. 층 디버프는 0.</summary>
        public int RemainingNodes { get; internal set; }
        /// <summary>이 층의 다음 전투까지 남아 있어 그 전투에 적용된다. 노드 버프만 쓴다.</summary>
        public bool AppliesNextBattle { get; internal set; }
        /// <summary>정화 대상 지정에 쓰는 번호. 노드 버프는 0.</summary>
        public int InstanceSequence { get; internal set; }
        public bool Purifiable { get; internal set; }
    }

    public sealed class RunCardView
    {
        public int InstanceId { get; internal set; }
        public string CardId { get; internal set; }
    }

    /// <summary>진행 중 런의 표시 값. 복사본이라 화면이 바꿔도 런에 영향이 없다.</summary>
    public sealed class RunSummaryView
    {
        public string RunId { get; internal set; }
        public string ClassId { get; internal set; }
        public int Floor { get; internal set; }
        public int Node { get; internal set; }
        public string NodeId { get; internal set; }
        public NodeKind NodeKind { get; internal set; }
        public int CompletedNodes { get; internal set; }
        public int TotalNodes { get; internal set; }
        public int Hp { get; internal set; }
        public int MaxHp { get; internal set; }
        public int Gold { get; internal set; }
        public IReadOnlyList<RunMapNodeView> FloorNodes { get; internal set; }
        public IReadOnlyList<RunCardView> Deck { get; internal set; }
        public IReadOnlyList<string> Relics { get; internal set; }
        /// <summary><see cref="Relics"/>와 같은 순서의 발동 한도.</summary>
        public IReadOnlyList<RelicUseView> RelicUses { get; internal set; }
        public IReadOnlyList<RunBuffView> NodeBuffs { get; internal set; }
        public IReadOnlyList<RunBuffView> FloorDebuffs { get; internal set; }

        /// <summary>모든 노드가 완료 때 1씩 차감하고 얻은 노드는 빼 준다 (RD-10 B03). 층을 옮기면 사라지므로 이 층만 본다.</summary>
        static bool AppliesNextBattle(RunState run, RunNodeBuff buff)
        {
            foreach (var node in run.Map.Nodes.Where(n => n.Floor == run.Floor && n.Position >= run.Node).OrderBy(n => n.Position))
            {
                bool battle = node.Kind == NodeKind.Battle || node.Kind == NodeKind.Elite || node.Kind == NodeKind.Boss;
                if (!battle || run.HasConfirmedNodeEffect(node.Id) || run.TryGetFixedBattleReward(node.Id, out _)) continue;
                int passed = node.Position - run.Node - (buff.AcquiredNodeId == run.CurrentNodeId ? 1 : 0);
                return buff.RemainingNodes > passed;
            }
            return false;
        }

        internal static RunSummaryView Of(RunState run, BattleContext battle = null)
        {
            var nodes = run.Map.Nodes;
            return new RunSummaryView
            {
                RunId = run.RunId,
                ClassId = run.StartClass,
                Floor = run.Floor,
                Node = run.Node,
                NodeId = run.CurrentNodeId,
                NodeKind = run.Map.KindAt(run.Floor, run.Node),
                CompletedNodes = nodes.Count(n => run.IsNodeCompleted(n.Id)),
                TotalNodes = nodes.Count,
                Hp = run.CurrentHp,
                MaxHp = run.MaxHp,
                Gold = run.Gold,
                FloorNodes = nodes.Where(n => n.Floor == run.Floor).Select(n => new RunMapNodeView
                {
                    Floor = n.Floor,
                    Node = n.Position,
                    Kind = n.Kind,
                    Completed = run.IsNodeCompleted(n.Id),
                    Current = n.Position == run.Node
                }).ToList().AsReadOnly(),
                Deck = run.Deck.Select(c => new RunCardView { InstanceId = c.InstanceId, CardId = c.CardId }).ToList().AsReadOnly(),
                Relics = run.Relics.ToList().AsReadOnly(),
                RelicUses = RelicsOf(run, battle),
                NodeBuffs = NodeBuffsOf(run),
                FloorDebuffs = FloorDebuffsOf(run)
            };
        }

        internal static IReadOnlyList<RelicUseView> RelicsOf(RunState run, BattleContext battle) =>
            run.Relics.Select(id => RelicUseView.Of(run, battle, id)).ToList().AsReadOnly();

        internal static IReadOnlyList<RunBuffView> NodeBuffsOf(RunState run) =>
            run.NodeBuffs.Select(b => new RunBuffView { DefinitionId = b.DefinitionId, Value = b.Value, RemainingNodes = b.RemainingNodes, AppliesNextBattle = AppliesNextBattle(run, b) }).ToList().AsReadOnly();

        internal static IReadOnlyList<RunBuffView> FloorDebuffsOf(RunState run) =>
            run.FloorDebuffs.Select(d => new RunBuffView
            {
                DefinitionId = d.DefinitionId, Value = d.Value, InstanceSequence = d.InstanceSequence, Purifiable = d.Purifiable
            }).ToList().AsReadOnly();
    }

    /// <summary>
    /// 제품 화면 한 장에 필요한 값의 읽기 전용 묶음 (DC-ARC-03). 상태를 보관하거나 규칙을 계산하지 않는다.
    /// 저장에 실패한 동안에는 새 결과(보상 후보·상점 상품·이벤트 결과·휴식 결과)를 담지 않는다 (RD-20 §11.1).
    /// </summary>
    public sealed class RunViewModel
    {
        public RunScreen Screen { get; internal set; }
        public RunTitleView Title { get; internal set; }
        /// <summary>런이 없는 화면(타이틀)이면 null.</summary>
        public RunSummaryView Run { get; internal set; }
        public RunError Error { get; internal set; }
        /// <summary>전투 진입 체크포인트에서 다시 시작한 전투다 (§11.3 배너).</summary>
        public bool BattleResumed { get; internal set; }
        /// <summary>특수 전투 승리 뒤 카드 선택을 기다린다. 후보는 <see cref="SpecialCards"/>.</summary>
        public IReadOnlyList<string> SpecialCards { get; internal set; }
        /// <summary>특수 전투 승리의 골드와 회복 요청량. 실제량은 <see cref="RewardHealActual"/>.</summary>
        public int SpecialGold { get; internal set; }
        public int SpecialHeal { get; internal set; }
        public FixedBattleReward Reward { get; internal set; }
        /// <summary>보상을 확정하면 실제로 회복할 HP. 요청량은 <see cref="FixedBattleReward.VictoryHealRequested"/>.</summary>
        public int RewardHealActual { get; internal set; }
        public OfficialShopVisit Shop { get; internal set; }
        /// <summary>상점 화면의 칸·제거·새로고침 상태.</summary>
        public RunShopView ShopSlots { get; internal set; }
        public OfficialRestSession Rest { get; internal set; }
        public OfficialEventResult Event { get; internal set; }
        public IReadOnlyList<OfficialEventOptionView> EventOptions { get; internal set; }
        /// <summary>이벤트 화면의 단계와 선택지. 효과가 확정됐으면 null.</summary>
        public RunEventView EventScreen { get; internal set; }
        /// <summary>휴식 회복의 요청량·실제량과 비활성 사유.</summary>
        public OfficialRestHealPreview RestHeal { get; internal set; }
        /// <summary>방금 확정한 이벤트·휴식의 결과. 이어하기 뒤에는 남아 있지 않다.</summary>
        public NodeOutcomeView Outcome { get; internal set; }
        /// <summary>현재 이벤트·휴식의 효과가 확정돼 [계속]만 남았다.</summary>
        public bool NodeEffectConfirmed { get; internal set; }
        /// <summary>직전에 완료한 노드. 층 이동 표시에 쓴다. 다음 명령을 접수하면 비운다.</summary>
        public NodeCompletionResult Completion { get; internal set; }
        /// <summary>직전에 떠난 층의 마지막 값. 층을 옮겼을 때만 있다 (OVL-01).</summary>
        public RunSummaryView LeftFloor { get; internal set; }
        public RunSettlementReceipt Receipt { get; internal set; }
        /// <summary>마지막 명령을 규칙이 거부한 이유. 성공하면 null.</summary>
        public string RejectedReason { get; internal set; }
    }
}
