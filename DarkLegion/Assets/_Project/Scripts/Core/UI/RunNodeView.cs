using System;
using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    public enum RunEventStep
    {
        Options,
        /// <summary>카드 3택 1. 후보는 <see cref="RunEventView.Cards"/>.</summary>
        Cards,
        /// <summary>어둠의 내기에서 이긴 뒤 회복과 골드 중 하나.</summary>
        WagerPrize
    }

    public sealed class RunEventOptionView
    {
        public int Option { get; internal set; }
        public bool Enabled { get; internal set; }
        /// <summary>고를 수 없는 이유의 공식 문구 키. 고를 수 있으면 null.</summary>
        public string DisabledKey { get; internal set; }
        /// <summary>미리 공개하는 노드 버프 (피의 제단). 없으면 null.</summary>
        public NodeBuffDefinition Buff { get; internal set; }
        /// <summary>제거할 런 카드를 함께 보내야 한다.</summary>
        public bool NeedsRemoval { get; internal set; }
        /// <summary>지금 고르면 런이 끝나거나 끝날 수 있다.</summary>
        public bool Lethal { get; internal set; }
    }

    /// <summary>
    /// 이벤트 화면의 표시 값 (SCR-06). 활성 여부와 치명 판정은 <see cref="OfficialEventFlow"/>가 정한다.
    /// 아직 확정하지 않은 확률 결과는 담지 않는다 (RD-20 §10.3).
    /// </summary>
    public sealed class RunEventView
    {
        public string EventId { get; private set; }
        public RunEventStep Step { get; private set; }
        public IReadOnlyList<RunEventOptionView> Options { get; private set; }
        public IReadOnlyList<string> Cards { get; private set; }
        /// <summary>카드 단계가 속한 선택지.</summary>
        public int CardOption { get; private set; }
        /// <summary>카드 단계를 선택지로 되돌릴 수 있다. 확률 분기가 정해진 뒤에는 false.</summary>
        public bool CanCancelCards { get; private set; }
        /// <summary>치명 선택 확인을 기다리는 세대. 없으면 0.</summary>
        public int LethalGeneration { get; private set; }
        public int LethalOption { get; private set; }
        /// <summary>내기에서 이겼을 때의 회복 요청량·실제량과 골드.</summary>
        public int PrizeHeal { get; private set; }
        public int PrizeHealActual { get; private set; }
        public int PrizeGold { get; private set; }

        internal static RunEventView Of(RunState run, GameDataLoadResult data)
        {
            var session = OfficialEventFlow.FindSession(run, run.CurrentNodeId);
            if (session == null) return null;
            return new RunEventView
            {
                EventId = session.EventId,
                Step = session.AwaitingIntermediate ? RunEventStep.WagerPrize : session.AwaitingCard ? RunEventStep.Cards : RunEventStep.Options,
                Options = OfficialEventFlow.Options(run, data, run.RunId, run.CurrentNodeId).Select(o => new RunEventOptionView
                {
                    Option = o.Option,
                    Enabled = o.Enabled,
                    DisabledKey = o.Enabled ? null : "event." + session.EventId + ".disabled." + Condition(session, o),
                    Buff = session.EventId == "EVT_BLOOD_ALTAR" && o.Option < 3 ? NodeBuffDefinition.Official(o.Option == 1 ? session.AltarBuff1 : session.AltarBuff2) : null,
                    NeedsRemoval = OfficialEventFlow.NeedsRemove(session, o.Option),
                    Lethal = o.Enabled && OfficialEventFlow.IsLethal(run, session, o.Option)
                }).ToList().AsReadOnly(),
                Cards = session.AwaitingCard ? OfficialEventFlow.AwaitedCards(session).AsReadOnly() : null,
                CardOption = session.AwaitOption,
                CanCancelCards = session.AwaitingCard && !session.BranchRolled,
                LethalGeneration = session.PendingGeneration,
                LethalOption = session.PendingOption,
                PrizeHeal = OfficialEventFlow.WagerHeal,
                PrizeHealActual = Math.Min(OfficialEventFlow.WagerHeal, Math.Max(0, run.MaxHp - run.CurrentHp)),
                PrizeGold = OfficialEventFlow.WagerGold
            };
        }

        /// <summary>규칙이 준 사유를 공식 문구 표의 조건 이름으로 바꾼다. 이유 코드가 없는 거부는 유물 지급 불가뿐이다.</summary>
        static string Condition(OfficialEventSession session, OfficialEventOptionView option)
        {
            switch (option.Reason)
            {
                case "max hp": return "MaxHpAtLeast";
                case "hp": return "CurrentHpAtLeast";
                case "gold": return "GoldAtLeast";
                case "cards": return "ClassCardCandidates";
                case "encounter": return "EncounterAvailable";
                case "buff": return "NodeBuffCandidate";
                case "deck": return "RunDeckAtLeast";
                case "target": return string.IsNullOrEmpty(session.AltarBuff2) ? "NodeBuffCandidate" : "RunDeckAtLeast";
                default: return "RelicCandidate";
            }
        }
    }

    /// <summary>확정된 이벤트·휴식의 결과. 저장이 끝난 앞뒤 값의 차이만 담고 규칙을 다시 계산하지 않는다.</summary>
    public sealed class NodeOutcomeView
    {
        public string NodeId { get; private set; }
        /// <summary>공식 이벤트 결과 문구 키. 휴식과 특수 전투 뒤에는 null.</summary>
        public string TextKey { get; private set; }
        public int HpDelta { get; private set; }
        public int MaxHpDelta { get; private set; }
        public int GoldDelta { get; private set; }
        public IReadOnlyList<string> AddedCards { get; private set; }
        public IReadOnlyList<string> RemovedCards { get; private set; }
        public IReadOnlyList<string> AddedRelics { get; private set; }
        /// <summary>새로 얻은 노드 버프. 기간은 얻은 뒤에만 공개한다 (DC-EVT-06).</summary>
        public IReadOnlyList<RunBuffView> AddedBuffs { get; private set; }
        public IReadOnlyList<string> PurifiedDebuffs { get; private set; }

        internal static NodeOutcomeView Of(RunSummaryView before, RunSummaryView after, string eventId, int option, bool wagerWon)
        {
            var had = new HashSet<int>(before.Deck.Select(c => c.InstanceId));
            var has = new HashSet<int>(after.Deck.Select(c => c.InstanceId));
            var oldBuffs = before.NodeBuffs.Select(Mark).ToList();
            var outcome = new NodeOutcomeView
            {
                NodeId = before.NodeId,
                HpDelta = after.Hp - before.Hp,
                MaxHpDelta = after.MaxHp - before.MaxHp,
                GoldDelta = after.Gold - before.Gold,
                AddedCards = after.Deck.Where(c => !had.Contains(c.InstanceId)).Select(c => c.CardId).ToList().AsReadOnly(),
                RemovedCards = before.Deck.Where(c => !has.Contains(c.InstanceId)).Select(c => c.CardId).ToList().AsReadOnly(),
                AddedRelics = after.Relics.Except(before.Relics).ToList().AsReadOnly(),
                AddedBuffs = after.NodeBuffs.Where(b => !oldBuffs.Remove(Mark(b))).ToList().AsReadOnly(),
                PurifiedDebuffs = before.FloorDebuffs.Where(d => after.FloorDebuffs.All(x => x.InstanceSequence != d.InstanceSequence)).Select(d => d.DefinitionId).ToList().AsReadOnly()
            };
            if (eventId != null) outcome.TextKey = "event." + eventId + ".opt" + option + ".result." + Branch(eventId, option, outcome.AddedCards, wagerWon);
            return outcome;
        }

        static string Mark(RunBuffView buff) => buff.DefinitionId + ":" + buff.RemainingNodes;

        static string Branch(string eventId, int option, IReadOnlyList<string> added, bool wagerWon)
        {
            switch (eventId + option)
            {
                case "EVT_DEVIL_PACT2": return added.Contains("CUR_002") ? "branch1" : "branch2";
                case "EVT_CURSED_CHEST1": return added.Contains("CUR_003") ? "branch1" : "branch2";
                case "EVT_SOUL_PRISON1": return "branch1";
                case "EVT_DARK_WAGER1": return wagerWon ? "branch1" : "branch2";
                case "EVT_DARK_WAGER2": return added.Contains("CUR_002") ? "branch2" : "branch1";
                default: return "done";
            }
        }
    }
}
