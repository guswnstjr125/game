using System;
using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>공식 이벤트 고정 상태. 저장 영속화는 후속 저장 Issue 책임이다.</summary>
    internal sealed class OfficialEventBook
    {
        public readonly Dictionary<string, OfficialEventSession> Sessions = new Dictionary<string, OfficialEventSession>(StringComparer.Ordinal);
        public int NextGeneration = 1;
    }

    internal sealed class OfficialEventSession
    {
        public string RunId;
        public string NodeId;
        public string EventId;
        public int Generation;
        public bool Resolved;
        public List<string> Option1Cards = new List<string>();
        public List<string> Option2Cards = new List<string>();
        public string DevilRelic;
        public string ChestRelic;
        public string AltarBuff1;
        public string AltarBuff2;
        public int PendingOption;
        public int PendingGeneration;
        public int SnapHp;
        public int SnapGold;
        public int SnapDeck;
        public int SnapMaxHp;
        public string SnapDeckIds;
        public int? PendingRemoveId;
        public string PendingRemoveCardId;
        public bool PendingSkip;
        public int? PendingCardIndex;
        public bool AwaitingCard;
        public int AwaitOption;
        public bool AwaitingIntermediate;
        public bool BattlePending;
        public bool BattleRewardsDone;
        public bool BattleAborted;
        public string EncounterId;
        public string BattleExecutionId;
        public List<string> VictoryCards = new List<string>();
        public bool BranchRolled;
        public bool BranchBattle;
        public bool BranchSuccess;
        public bool BranchCard;
        /// <summary>IMP-076 특수 전투 진입 체크포인트. 첫 확보 뒤 고정한다. 아래 진입 상태는 런타임 전용이며 저장·복원은 IMP-045A/047/049A 책임이다.</summary>
        public SpecialEventBattleCheckpoint SpecialCheckpoint;
        public int SpecialAttempts;
        /// <summary>결과로 인정할 수 있는 유일한 현재 특수 전투 세션.</summary>
        public BattleContext ActiveSpecialBattle;
        public readonly HashSet<string> SpecialAttemptSessionKeys = new HashSet<string>(StringComparer.Ordinal);
    }

    public sealed class OfficialEventRequest
    {
        public string RunId;
        public string NodeId;
        public int Option;
        public int? CardIndex;
        public bool SkipCard;
        public int? RemoveInstanceId;
        public int? IntermediateChoice;
        public int ConfirmationGeneration;
        public bool Cancel;
    }

    public sealed class OfficialEventResult
    {
        public bool Ok;
        public bool NeedsLethalConfirm;
        public bool NeedsCardChoice;
        public bool NeedsIntermediateChoice;
        public bool NeedsSpecialBattle;
        public bool Defeated;
        public string Reason;
        public int Generation;
        public string EventId;
        public List<string> CardChoices = new List<string>();
        public string AltarBuffOption1;
        public string AltarBuffOption2;
        public string EncounterId;
        public string BattleExecutionId;
    }

    public enum OfficialSpecialBattleOutcome
    {
        Incomplete = 0,
        Victory = 1,
        Defeat = 2,
        Aborted = 3
    }

    public sealed class OfficialSpecialBattleResult
    {
        public string RunId;
        public string NodeId;
        public string EncounterId;
        public string ExecutionId;
        public OfficialSpecialBattleOutcome Outcome;
    }

    public sealed class OfficialEventOptionView
    {
        public int Option;
        public bool Enabled;
        public string Reason;
    }

    /// <summary>RD-12 §7 공식 이벤트 8종의 Core 계약. 레거시 EventFlow와 분리한다.</summary>
    public static class OfficialEventFlow
    {
        /// <summary>어둠의 내기에서 이겼을 때 고르는 회복 요청량과 골드 (RD-21 PACKAGE-05).</summary>
        internal const int WagerHeal = 16;
        internal const int WagerGold = 20;

        public static readonly string[] OfficialIds =
        {
            "EVT_DEVIL_PACT", "EVT_BLOOD_ALTAR", "EVT_CURSED_CHEST", "EVT_SOUL_PRISON",
            "EVT_WANDER_MERCHANT", "EVT_FORGOTTEN_SHRINE", "EVT_DARK_WAGER", "EVT_GRAVE_WHISPER"
        };

        private static readonly HashSet<string> TopIds = new HashSet<string>(StringComparer.Ordinal)
        {
            "NEC_MON_011", "NEC_MON_012", "NEC_MON_015",
            "ELE_MON_011", "ELE_MON_012", "ELE_MON_007",
            "BEA_MON_011", "BEA_MON_012", "BEA_MON_009",
            "HOL_MON_011", "HOL_MON_012", "HOL_MON_013"
        };

        public static OfficialEventResult Enter(RunState run, GameDataLoadResult data, string runId, string nodeId)
        {
            var fail = Guard(run, data, runId, nodeId, false);
            if (fail != null) return fail;
            var book = Book(run);
            if (run.HasConfirmedNodeEffect(nodeId)) return Fail("already confirmed");
            if (book.Sessions.TryGetValue(nodeId, out var existing))
                return ViewOf(run, existing, true);

            string picked;
            if (run.NodeEventIds.TryGetValue(nodeId, out var saved) && OfficialIds.Contains(saved))
            {
                if (!FloorEligible(run, data, saved)) return Fail("floor");
                picked = saved;
            }
            else
            {
                var cands = EligibleEvents(run, data);
                if (cands.Count == 0)
                    return Fail("no legal event");
                var rng = EventRng(run, 0);
                double total = cands.Sum(e => e.weight);
                double x = rng.NextFloat() * total;
                picked = cands[cands.Count - 1].id;
                foreach (var (id, weight) in cands)
                {
                    if (x < weight) { picked = id; break; }
                    x -= weight;
                }
                run.NodeEventIds[nodeId] = picked;
            }

            var session = new OfficialEventSession
            {
                RunId = run.RunId,
                NodeId = nodeId,
                EventId = picked,
                Generation = book.NextGeneration++
            };
            PinCandidates(run, data, session);
            book.Sessions[nodeId] = session;
            return ViewOf(run, session, true);
        }

        public static OfficialEventResult Inspect(RunState run, GameDataLoadResult data, string runId, string nodeId)
        {
            var fail = Guard(run, data, runId, nodeId, true);
            if (fail != null) return fail;
            if (!Book(run).Sessions.TryGetValue(nodeId, out var session)) return Fail("not entered");
            return ViewOf(run, session, true);
        }

        public static List<OfficialEventOptionView> Options(RunState run, GameDataLoadResult data, string runId, string nodeId)
        {
            var list = new List<OfficialEventOptionView>();
            if (Guard(run, data, runId, nodeId, true) != null) return list;
            if (!Book(run).Sessions.TryGetValue(nodeId, out var session)) return list;
            for (int option = 1; option <= 3; option++)
            {
                string reason;
                bool enabled = IsEnabled(run, data, session, option, out reason);
                list.Add(new OfficialEventOptionView { Option = option, Enabled = enabled, Reason = reason });
            }
            return list;
        }

        public static OfficialEventResult Select(RunState run, GameDataLoadResult data, OfficialEventRequest request)
        {
            if (request == null) return Fail("missing request");
            if (request.Cancel) return Cancel(run, data, request.RunId, request.NodeId);
            var fail = Guard(run, data, request.RunId, request.NodeId, true);
            if (fail != null) return fail;
            if (!Book(run).Sessions.TryGetValue(request.NodeId, out var session)) return Fail("not entered");
            if (run.HasConfirmedNodeEffect(request.NodeId) && !session.AwaitingCard && !session.AwaitingIntermediate && !session.BattlePending)
                return Fail("already confirmed");
            if (session.AwaitingIntermediate)
                return ResolveIntermediate(run, data, session, request);
            if (session.AwaitingCard)
                return ResolveCard(run, data, session, request);
            if (run.HasPendingForcedBattle(request.NodeId) || session.Resolved || session.BattlePending) return Fail("already resolved");
            if (session.PendingGeneration != 0) return Fail("confirmation pending");
            string reason;
            if (!IsEnabled(run, data, session, request.Option, out reason)) return Fail(reason ?? "disabled");
            if (NeedsCardBeforeApply(session, request.Option) && !request.SkipCard && !request.CardIndex.HasValue)
            {
                session.AwaitingCard = true;
                session.AwaitOption = request.Option;
                var waiting = ViewOf(run, session, true);
                waiting.NeedsCardChoice = true;
                waiting.CardChoices = CardsFor(session, request.Option);
                return waiting;
            }
            if (request.CardIndex.HasValue && NeedsCardBeforeApply(session, request.Option))
            {
                var cards = CardsFor(session, request.Option);
                if (request.CardIndex.Value < 0 || request.CardIndex.Value >= cards.Count) return Fail("invalid card");
            }
            if (NeedsRemove(session, request.Option))
            {
                if (!request.RemoveInstanceId.HasValue || run.Deck.All(c => c.InstanceId != request.RemoveInstanceId.Value))
                    return Fail("invalid remove target");
            }
            if (IsLethal(run, session, request.Option))
            {
                session.PendingOption = request.Option;
                session.PendingGeneration = Book(run).NextGeneration++;
                session.SnapHp = run.CurrentHp;
                session.SnapGold = run.Gold;
                session.SnapDeck = run.Deck.Count;
                session.SnapMaxHp = run.MaxHp;
                session.SnapDeckIds = DeckIds(run);
                session.PendingRemoveId = request.RemoveInstanceId;
                session.PendingRemoveCardId = CardIdOf(run, request.RemoveInstanceId);
                session.PendingSkip = request.SkipCard;
                session.PendingCardIndex = request.CardIndex;
                var pending = ViewOf(run, session, true);
                pending.NeedsLethalConfirm = true;
                pending.Generation = session.PendingGeneration;
                return pending;
            }
            return Apply(run, data, session, request.Option, request.CardIndex, request.SkipCard, request.RemoveInstanceId);
        }

        public static OfficialEventResult ConfirmLethal(RunState run, GameDataLoadResult data, string runId, string nodeId, int generation)
        {
            var fail = Guard(run, data, runId, nodeId, true);
            if (fail != null) return fail;
            if (!Book(run).Sessions.TryGetValue(nodeId, out var session)) return Fail("not entered");
            if (run.HasConfirmedNodeEffect(nodeId)) return Fail("already confirmed");
            if (session.PendingGeneration == 0 || session.PendingGeneration != generation) return Fail("stale confirmation");
            if (session.SnapHp != run.CurrentHp || session.SnapGold != run.Gold || session.SnapDeck != run.Deck.Count || session.SnapMaxHp != run.MaxHp
                || !string.Equals(session.SnapDeckIds, DeckIds(run), StringComparison.Ordinal))
            {
                ClearPending(session);
                return Fail("state changed");
            }
            if (session.PendingRemoveId.HasValue)
            {
                var target = run.Deck.FirstOrDefault(c => c.InstanceId == session.PendingRemoveId.Value);
                if (target == null || !string.Equals(target.CardId, session.PendingRemoveCardId, StringComparison.Ordinal))
                {
                    ClearPending(session);
                    return Fail("stale target");
                }
            }
            string reason;
            if (!IsEnabled(run, data, session, session.PendingOption, out reason))
            {
                ClearPending(session);
                return Fail(reason ?? "disabled");
            }
            int option = session.PendingOption;
            int? card = session.PendingCardIndex;
            bool skip = session.PendingSkip;
            int? remove = session.PendingRemoveId;
            ClearPending(session);
            return Apply(run, data, session, option, card, skip, remove);
        }

        public static OfficialEventResult Cancel(RunState run, GameDataLoadResult data, string runId, string nodeId)
        {
            var fail = Guard(run, data, runId, nodeId, true);
            if (fail != null) return fail;
            if (!Book(run).Sessions.TryGetValue(nodeId, out var session)) return Fail("not entered");
            if (session.PendingGeneration != 0) ClearPending(session);
            if (session.AwaitingCard && !session.BranchRolled)
            {
                session.AwaitingCard = false;
                session.AwaitOption = 0;
            }
            return ViewOf(run, session, true);
        }

        public static OfficialEventResult ApplySpecialBattleVictory(RunState run, GameDataLoadResult data, string runId, string nodeId, int? cardIndex, bool skipCard)
        {
            return Fail("victory required");
        }

        public static OfficialEventResult ApplySpecialBattleVictory(RunState run, GameDataLoadResult data, string runId, string nodeId, int? cardIndex, bool skipCard, OfficialSpecialBattleResult result)
        {
            return ApplySpecialBattleVictory(run, data, runId, nodeId, cardIndex, skipCard, result, null);
        }

        /// <summary>
        /// 특수 이벤트 전투 보상은 <see cref="BattleRewards"/>가 단일 지급한다.
        /// 실제 승리는 정산 완료된 <see cref="BattleContext"/>로 확인한다.
        /// 특수 전투는 <see cref="SpecialEventBattle.TryStart"/>로 연 현재 세션만 인정한다 (IMP-076).
        /// </summary>
        public static OfficialEventResult ApplySpecialBattleVictory(RunState run, GameDataLoadResult data, string runId, string nodeId, int? cardIndex, bool skipCard, OfficialSpecialBattleResult result, BattleContext settledBattle)
        {
            var fail = Guard(run, data, runId, nodeId, true);
            if (fail != null) return fail;
            if (!Book(run).Sessions.TryGetValue(nodeId, out var session)) return Fail("not entered");
            if (run.TryGetFixedBattleReward(nodeId, out var confirmedOffer)
                && confirmedOffer.Confirmed
                && confirmedOffer.IsSpecialEventReward
                && string.Equals(confirmedOffer.BattleExecutionId, session.BattleExecutionId, StringComparison.Ordinal))
            {
                session.BattleRewardsDone = true;
                session.BattlePending = false;
                session.Resolved = true;
                return Fail("already confirmed");
            }
            if (!string.IsNullOrWhiteSpace(session.BattleExecutionId) && run.HasConfirmedBattleExecution(session.BattleExecutionId))
            {
                session.BattleRewardsDone = true;
                session.BattlePending = false;
                session.Resolved = true;
                return Fail("already confirmed");
            }
            if (!session.BattlePending || session.BattleRewardsDone || !run.HasPendingForcedBattle(nodeId)) return Fail("no pending battle");
            if (result == null || result.Outcome != OfficialSpecialBattleOutcome.Victory) return Fail("victory required");
            if (!string.Equals(result.RunId, run.RunId, StringComparison.Ordinal) || !string.Equals(result.NodeId, nodeId, StringComparison.Ordinal))
                return Fail("result id");
            if (!string.Equals(result.EncounterId, session.EncounterId, StringComparison.Ordinal) || !string.Equals(result.ExecutionId, session.BattleExecutionId, StringComparison.Ordinal))
                return Fail("result execution");
            if (!IsSettledVictory(run, nodeId, settledBattle)) return Fail("settled victory required");
            if (!IsActiveSpecialAttempt(session, settledBattle)) return Fail("battle execution");
            if (run.HasConfirmedNodeEffect(nodeId)) return Fail("already confirmed");
            // 보상 후보는 진입 체크포인트에 고정한 목록을 쓴다 (재추첨 금지)
            var victoryCards = session.SpecialCheckpoint.VictoryCards;
            if (!skipCard && !cardIndex.HasValue)
            {
                var waiting = ViewOf(run, session, true);
                waiting.NeedsCardChoice = true;
                waiting.CardChoices = new List<string>(victoryCards);
                return waiting;
            }
            if (!skipCard && (cardIndex.Value < 0 || cardIndex.Value >= victoryCards.Count)) return Fail("invalid card");
            if (!EligibleVictoryCards(run, data, victoryCards)) return Fail("reward candidates");

            int gold = BattleRewardEconomy.GoldFor(BattleRewardKind.SpecialEventBattle, run.Floor);
            int heal = BattleRewardEconomy.VictoryHealRequestFor(BattleRewardKind.SpecialEventBattle, run.Floor);
            if (!BattleRewards.TryRegisterFixedSpecialEventReward(
                run,
                run.RunId,
                nodeId,
                session.EventId,
                session.BattleExecutionId,
                BattleOutcome.Victory,
                victoryCards,
                out var offer,
                out _,
                gold,
                heal))
                return Fail("reward register");

            int? chosen = skipCard ? (int?)null : cardIndex;
            if (!BattleRewards.TryConfirm(run, run.RunId, offer, chosen, null, out _))
                return Fail("reward confirm");

            run.MarkBattleExecutionConfirmed(settledBattle.SessionId.ToString());
            session.ActiveSpecialBattle = null;
            session.BattleRewardsDone = true;
            session.BattlePending = false;
            session.Resolved = true;
            return ViewOf(run, session, true);
        }

        private static bool IsSettledVictory(RunState run, string nodeId, BattleContext settledBattle)
        {
            if (settledBattle == null
                || settledBattle.IsAbandoned
                || settledBattle.Queue.EmergencyStopped
                || settledBattle.Outcome != BattleOutcome.Victory
                || !settledBattle.RunSettlementApplied)
                return false;
            string battleRunId = settledBattle.SessionId.RunId.Value;
            if (string.IsNullOrWhiteSpace(battleRunId) || !string.Equals(run.RunId, battleRunId, StringComparison.Ordinal))
                return false;
            if (settledBattle.BattleFloor != run.Floor
                || !string.Equals(settledBattle.BattleNodeId, nodeId, StringComparison.Ordinal))
                return false;
            return true;
        }

        /// <summary>IMP-076: 정산된 전투가 이 이벤트 노드에서 <see cref="SpecialEventBattle.TryStart"/>로 연 현재 특수 전투 세션인가.</summary>
        private static bool IsActiveSpecialAttempt(OfficialEventSession session, BattleContext settledBattle)
        {
            var active = session.ActiveSpecialBattle;
            return session.SpecialCheckpoint != null
                && active != null
                && ReferenceEquals(active, settledBattle)
                && active.SessionId.Equals(settledBattle.SessionId)
                && settledBattle.BattleFloor == session.SpecialCheckpoint.Floor
                && string.Equals(settledBattle.BattleNodeId, session.SpecialCheckpoint.NodeId, StringComparison.Ordinal);
        }

        /// <summary>IMP-076: 공식 이벤트 세션이 열린 노드인가. 이 노드의 전투 보상은 특수 이벤트 보상 한 경로만 쓴다 (`RD-12` §8).</summary>
        internal static bool IsOfficialEventNode(RunState run, string nodeId) => FindSession(run, nodeId) != null;

        /// <summary>
        /// IMP-076: 공식 이벤트 노드에서 특수 이벤트 보상 등록 요청을 검증한다. 공식 세션이 없는 노드(레거시 이벤트)는 <see cref="BattleRewardStatus.Ok"/>로 통과시킨다.
        /// 현재 특수 전투 세션의 정산된 승리, 세션의 이벤트·특수 전투 ID, 체크포인트 고정 후보, 공식 골드·회복 수치가 모두 맞아야 한다.
        /// </summary>
        internal static BattleRewardStatus CheckOfficialSpecialReward(RunState run, string nodeId, string eventId, string battleExecutionId,
            IReadOnlyList<string> fixedCardChoices, int? gold, int? heal)
        {
            var session = FindSession(run, nodeId);
            if (session == null) return BattleRewardStatus.Ok;
            if (!string.Equals(eventId, session.EventId, StringComparison.Ordinal)
                || !string.Equals(battleExecutionId, session.BattleExecutionId, StringComparison.Ordinal))
                return BattleRewardStatus.InvalidBattleExecutionId;
            var active = session.ActiveSpecialBattle;
            if (active == null || !IsSettledVictory(run, nodeId, active) || !IsActiveSpecialAttempt(session, active))
                return BattleRewardStatus.InvalidBattleOutcome;
            if (fixedCardChoices == null || !fixedCardChoices.SequenceEqual(session.SpecialCheckpoint.VictoryCards, StringComparer.Ordinal))
                return BattleRewardStatus.InvalidRewardParameters;
            if ((gold.HasValue && gold.Value != BattleRewardEconomy.GoldFor(BattleRewardKind.SpecialEventBattle, run.Floor))
                || (heal.HasValue && heal.Value != BattleRewardEconomy.VictoryHealRequestFor(BattleRewardKind.SpecialEventBattle, run.Floor)))
                return BattleRewardStatus.InvalidRewardParameters;
            return BattleRewardStatus.Ok;
        }

        /// <summary>IMP-076: 이 런의 공식 특수 전투로 연 세션인가 (현재·이전 진입 모두). 일반 전투 보상 경로 차단에 쓴다.</summary>
        internal static bool IsSpecialBattleSession(RunState run, BattleContext battle)
        {
            if (run?.OfficialEvents == null || battle == null) return false;
            string key = battle.SessionId.ToString();
            foreach (var session in run.OfficialEvents.Sessions.Values)
                if (session.SpecialAttemptSessionKeys.Contains(key)) return true;
            return false;
        }

        internal static OfficialEventSession FindSession(RunState run, string nodeId)
        {
            if (run?.OfficialEvents == null || string.IsNullOrWhiteSpace(nodeId)) return null;
            return run.OfficialEvents.Sessions.TryGetValue(nodeId, out var session) ? session : null;
        }

        private static bool EligibleVictoryCards(RunState run, GameDataLoadResult data, IReadOnlyList<string> cards)
        {
            if (cards == null || cards.Count != BattleRewards.RequiredCardChoiceCount) return false;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < cards.Count; i++)
            {
                string id = cards[i];
                if (string.IsNullOrWhiteSpace(id) || !seen.Add(id)) return false;
                if (TopIds.Contains(id) || OfficialTopCardIds.IsAnyOfficialTop(id)) return false;
                var card = (run.OfficialCatalog?.Cards ?? data.Cards).Get(id); // 공식 런은 공식 카드 카탈로그
                if (card == null || card.Type == CardType.Curse) return false;
                if (!string.Equals(card.Class, run.StartClass, StringComparison.Ordinal)) return false;
            }
            return true;
        }

        public static OfficialEventResult NotifySpecialBattleAbort(RunState run, GameDataLoadResult data, string runId, string nodeId)
        {
            var fail = Guard(run, data, runId, nodeId, false);
            if (fail != null) return fail;
            if (!Book(run).Sessions.TryGetValue(nodeId, out var session)) return Fail("not entered");
            if (!session.BattlePending) return Fail("no pending battle");
            var active = session.ActiveSpecialBattle;
            if (active != null)
            {
                // 정상 승패로 끝난 실행은 중단으로 지울 수 없다 (승리는 보상, 패배는 런 패배 경계)
                if (!active.IsAbandoned && !active.Queue.EmergencyStopped
                    && (active.Outcome == BattleOutcome.Victory || active.Outcome == BattleOutcome.Defeat))
                    return Fail("battle ended");
                if (!active.IsSessionClosed)
                {
                    try { active.CloseSession(); }
                    catch (InvalidOperationException) { return Fail("battle busy"); }
                }
                session.ActiveSpecialBattle = null;
            }
            session.BattleAborted = true;
            return ViewOf(run, session, true);
        }

        public static bool HasPendingSpecialBattle(RunState run, string nodeId) =>
            run != null && run.HasPendingForcedBattle(nodeId);

        private static OfficialEventResult ResolveCard(RunState run, GameDataLoadResult data, OfficialEventSession session, OfficialEventRequest request)
        {
            if (!request.SkipCard && !request.CardIndex.HasValue) return Fail("card choice required");
            var cards = AwaitedCards(session);
            if (!request.SkipCard && (request.CardIndex.Value < 0 || request.CardIndex.Value >= cards.Count)) return Fail("invalid card");
            if (session.BranchRolled && session.BranchCard)
            {
                if (!request.SkipCard) run.AddCard(cards[request.CardIndex.Value]);
                session.AwaitingCard = false;
                session.Resolved = true;
                RunProgression.RecordProductEffectConfirmation(run, session.NodeId, "Event:" + session.NodeId + ":" + session.EventId + ":Opt1", "Event");
                return ViewOf(run, session, true);
            }
            int option = session.AwaitOption;
            session.AwaitingCard = false;
            string reason;
            if (!IsEnabled(run, data, session, option, out reason)) return Fail(reason ?? "disabled");
            if (IsLethal(run, session, option))
            {
                session.PendingOption = option;
                session.PendingGeneration = Book(run).NextGeneration++;
                session.SnapHp = run.CurrentHp;
                session.SnapGold = run.Gold;
                session.SnapDeck = run.Deck.Count;
                session.SnapMaxHp = run.MaxHp;
                session.SnapDeckIds = DeckIds(run);
                session.PendingRemoveId = request.RemoveInstanceId;
                session.PendingRemoveCardId = CardIdOf(run, request.RemoveInstanceId);
                session.PendingSkip = request.SkipCard;
                session.PendingCardIndex = request.CardIndex;
                var pending = ViewOf(run, session, true);
                pending.NeedsLethalConfirm = true;
                pending.Generation = session.PendingGeneration;
                return pending;
            }
            return Apply(run, data, session, option, request.CardIndex, request.SkipCard, request.RemoveInstanceId);
        }

        private static OfficialEventResult ResolveIntermediate(RunState run, GameDataLoadResult data, OfficialEventSession session, OfficialEventRequest request)
        {
            if (!request.IntermediateChoice.HasValue || (request.IntermediateChoice.Value != 0 && request.IntermediateChoice.Value != 1))
                return Fail("intermediate choice required");
            if (request.IntermediateChoice.Value == 0)
                run.CurrentHp = Math.Min(run.MaxHp, run.CurrentHp + WagerHeal);
            else
                run.Gold += WagerGold;
            session.AwaitingIntermediate = false;
            session.Resolved = true;
            RunProgression.RecordProductEffectConfirmation(run, session.NodeId, "Event:" + session.NodeId + ":" + session.EventId + ":Opt1", "Event");
            return ViewOf(run, session, true);
        }

        private static OfficialEventResult Apply(RunState run, GameDataLoadResult data, OfficialEventSession session, int option, int? cardIndex, bool skip, int? removeId)
        {
            var rng = EventRng(run, 7);
            string id = session.EventId;
            if (option == 3)
            {
                session.Resolved = true;
                RunProgression.RecordProductEffectConfirmation(run, session.NodeId, "Event:" + session.NodeId + ":" + id + ":Opt3", "Event");
                return ViewOf(run, session, true);
            }

            if (id == "EVT_DEVIL_PACT" && option == 1)
            {
                RunProgression.ApplyPermanentMaxHpDelta(run, -8);
                if (!skip && cardIndex.HasValue) run.AddCard(session.Option1Cards[cardIndex.Value]);
            }
            else if (id == "EVT_DEVIL_PACT" && option == 2)
            {
                string key = "Event:" + session.NodeId + ":" + id + ":Relic";
                if (string.IsNullOrEmpty(session.DevilRelic)
                    || !RelicAcquisition.CanAcquireForProductPath(run, session.DevilRelic, RelicAcquireChannel.Event, key, out _))
                    return Fail("relic");
                string curse = rng.Next(0, 2) == 0 ? "CUR_002" : "CUR_004";
                run.AddCard(curse);
                if (!RelicAcquisition.TryAcquireForProductPath(run, session.DevilRelic, RelicAcquireChannel.Event, key, out _, out _))
                {
                    var added = run.Deck.LastOrDefault(c => c.CardId == curse);
                    if (added != null) run.RemoveCard(added);
                    return Fail("relic");
                }
            }
            else if (id == "EVT_BLOOD_ALTAR" && option == 1)
            {
                if (string.IsNullOrEmpty(session.AltarBuff1)) return Fail("buff");
                int beforeHp = run.CurrentHp;
                run.CurrentHp -= 8;
                if (run.CurrentHp <= 0) return Defeat(run, session);
                if (!GrantBuff(run, session.AltarBuff1))
                {
                    run.CurrentHp = beforeHp;
                    return Fail("buff");
                }
            }
            else if (id == "EVT_BLOOD_ALTAR" && option == 2)
            {
                if (string.IsNullOrEmpty(session.AltarBuff2) || !removeId.HasValue) return Fail("target");
                var card = run.Deck.FirstOrDefault(c => c.InstanceId == removeId.Value);
                if (card == null) return Fail("stale target");
                run.RemoveCard(card);
                if (run.Deck.Count == 0) return EmptyDeckDefeat(run, session, option);
                if (!GrantBuff(run, session.AltarBuff2))
                {
                    run.Deck.Add(card);
                    return Fail("buff");
                }
            }
            else if (id == "EVT_CURSED_CHEST" && option == 1)
            {
                string key = "Event:" + session.NodeId + ":" + id + ":Auto";
                if (string.IsNullOrEmpty(session.ChestRelic)
                    || !RelicAcquisition.CanAcquireForProductPath(run, session.ChestRelic, RelicAcquireChannel.Event, key, out _)
                    || !RelicAcquisition.TryAcquireForProductPath(run, session.ChestRelic, RelicAcquireChannel.Event, key, out _, out _))
                    return Fail("relic");
                if (rng.Next(0, 100) < 40) run.AddCard("CUR_003");
            }
            else if (id == "EVT_CURSED_CHEST" && option == 2)
            {
                run.Gold += 20;
            }
            else if (id == "EVT_SOUL_PRISON" && option == 1)
            {
                session.BranchRolled = true;
                session.BranchBattle = rng.Next(0, 2) == 1;
                session.BranchCard = !session.BranchBattle;
                if (session.BranchBattle)
                {
                    session.BattlePending = true;
                    session.EncounterId = "ENC.F" + run.Floor + ".N3";
                    session.BattleExecutionId = session.NodeId + ":" + session.EncounterId + ":" + session.Generation;
                    session.VictoryCards = PickDistinct(EventRng(run, 1), ClassCards(run, data), 3);
                    run.MarkPendingForcedBattle(session.NodeId);
                    var battle = ViewOf(run, session, true);
                    battle.NeedsSpecialBattle = true;
                    battle.EncounterId = session.EncounterId;
                    battle.BattleExecutionId = session.BattleExecutionId;
                    return battle;
                }
                session.AwaitingCard = true;
                session.AwaitOption = 1;
                var wait = ViewOf(run, session, true);
                wait.NeedsCardChoice = true;
                wait.CardChoices = new List<string>(session.Option1Cards);
                return wait;
            }
            else if (id == "EVT_SOUL_PRISON" && option == 2)
            {
                run.CurrentHp = Math.Min(run.MaxHp, run.CurrentHp + 12);
            }
            else if (id == "EVT_WANDER_MERCHANT" && option == 1)
            {
                run.Gold -= 20;
                if (!skip && cardIndex.HasValue) run.AddCard(session.Option1Cards[cardIndex.Value]);
            }
            else if (id == "EVT_WANDER_MERCHANT" && option == 2)
            {
                run.CurrentHp -= 4;
                if (run.CurrentHp <= 0) return Defeat(run, session);
                var pool = ClassCards(run, data);
                if (pool.Count > 0) run.AddCard(pool[rng.Next(0, pool.Count)]);
            }
            else if (id == "EVT_FORGOTTEN_SHRINE" && option == 1)
            {
                run.CurrentHp = Math.Min(run.MaxHp, run.CurrentHp + 12);
            }
            else if (id == "EVT_FORGOTTEN_SHRINE" && option == 2)
            {
                var card = removeId.HasValue ? run.Deck.FirstOrDefault(c => c.InstanceId == removeId.Value) : null;
                if (card == null) return Fail("stale target");
                run.RemoveCard(card);
                if (run.Deck.Count == 0) return EmptyDeckDefeat(run, session, option);
                run.Gold += 15;
            }
            else if (id == "EVT_DARK_WAGER" && option == 1)
            {
                session.BranchRolled = true;
                session.BranchSuccess = rng.Next(0, 2) == 0;
                if (session.BranchSuccess)
                {
                    session.AwaitingIntermediate = true;
                    var wait = ViewOf(run, session, true);
                    wait.NeedsIntermediateChoice = true;
                    return wait;
                }
                run.CurrentHp -= 10;
                if (run.CurrentHp <= 0) return Defeat(run, session);
            }
            else if (id == "EVT_DARK_WAGER" && option == 2)
            {
                if (rng.Next(0, 2) == 0)
                {
                    var pool = ClassCards(run, data);
                    if (pool.Count > 0) run.AddCard(pool[rng.Next(0, pool.Count)]);
                }
                else run.AddCard("CUR_002");
            }
            else if (id == "EVT_GRAVE_WHISPER" && option == 1)
            {
                run.AddCard("CUR_005");
                if (!skip && cardIndex.HasValue) run.AddCard(session.Option1Cards[cardIndex.Value]);
            }
            else if (id == "EVT_GRAVE_WHISPER" && option == 2)
            {
                run.CurrentHp = Math.Min(run.MaxHp, run.CurrentHp + 10);
            }

            session.Resolved = true;
            RunProgression.RecordProductEffectConfirmation(run, session.NodeId, "Event:" + session.NodeId + ":" + id + ":Opt" + option, "Event");
            return ViewOf(run, session, true);
        }

        private static OfficialEventResult Defeat(RunState run, OfficialEventSession session)
        {
            run.CurrentHp = 0;
            run.Outcome = RunOutcome.Defeat;
            return Defeated(run, session);
        }

        /// <summary>마지막 카드 제거로 진 런. HP는 그대로 두고 원인 효과 키를 남긴다 (`RD-12` §6.4, 상점 제거와 같은 계약).</summary>
        private static OfficialEventResult EmptyDeckDefeat(RunState run, OfficialEventSession session, int option)
        {
            run.RecordEmptyDeckDefeat("Event:" + session.NodeId + ":" + session.EventId + ":Opt" + option);
            return Defeated(run, session);
        }

        private static OfficialEventResult Defeated(RunState run, OfficialEventSession session)
        {
            session.Resolved = true;
            var result = ViewOf(run, session, true);
            result.Defeated = true;
            return result;
        }

        private static bool GrantBuff(RunState run, string buffId)
        {
            if (string.IsNullOrEmpty(buffId)) return false;
            var rng = run.EnsureRngStreams().Get(RngStreamKind.NodeBuff, run.Floor, run.StageIndex);
            return RunPersistentEffects.TryAcquireNodeBuff(run, buffId, rng, out _, out _);
        }

        private static string DeckIds(RunState run) =>
            string.Join(",", run.Deck.Select(c => c.InstanceId + ":" + c.CardId));

        private static string CardIdOf(RunState run, int? instanceId)
        {
            if (!instanceId.HasValue) return null;
            var card = run.Deck.FirstOrDefault(c => c.InstanceId == instanceId.Value);
            return card != null ? card.CardId : null;
        }

        private static bool FloorEligible(RunState run, GameDataLoadResult data, string eventId)
        {
            if (run.OfficialCatalog != null)
                return run.OfficialCatalog.Events.TryGetValue(eventId, out var ev) && ev.IsEligibleOnFloor(run.Floor) && ev.Weight > 0;
            return data.Events.Floor(run.Floor).Any(e => string.Equals(e.id, eventId, StringComparison.Ordinal) && e.weight > 0);
        }

        internal static bool IsEventNode(RunState run)
        {
            if (run.Map != null && !run.Stage1Build)
                return run.Map.KindAt(run.Floor, run.Node) == NodeKind.Event;
            return RunMap.KindOf(run) == NodeKind.Event;
        }

        private static void PinCandidates(RunState run, GameDataLoadResult data, OfficialEventSession session)
        {
            var cards = ClassCards(run, data);
            session.Option1Cards = PickDistinct(EventRng(run, 1), cards, 3);
            session.Option2Cards = PickDistinct(EventRng(run, 2), cards, 3);
            var relicCatalog = run.OfficialCatalog != null ? run.OfficialCatalog.Relics : RelicAcquisition.OfficialCatalog;
            var relicRng = EventRng(run, 3);
            var rolled = RelicAcquisition.RollCandidate(run, relicCatalog, RelicAcquireChannel.Event, relicRng);
            session.DevilRelic = rolled.Selected != null ? rolled.Selected.Id : null;
            var chest = RelicAcquisition.RollCandidate(run, relicCatalog, RelicAcquireChannel.Event, EventRng(run, 4));
            session.ChestRelic = chest.Selected != null ? chest.Selected.Id : null;
            session.AltarBuff1 = PickBuff(EventRng(run, 5), run.OfficialCatalog);
            session.AltarBuff2 = PickBuff(EventRng(run, 6), run.OfficialCatalog);
        }

        private static string PickBuff(BattleRandom rng, OfficialProductCatalog official = null)
        {
            string[] ids = official != null && official.NodeBuffIds.Count > 0
                ? official.NodeBuffIds.ToArray()
                : new[] { NodeBuffIds.AllyAtk, NodeBuffIds.FirstCrystal, NodeBuffIds.PlayerShield };
            Array.Sort(ids, StringComparer.Ordinal);
            return ids[rng.Next(0, ids.Length)];
        }

        private static List<string> PickDistinct(BattleRandom rng, List<string> pool, int count)
        {
            var remain = new List<string>(pool);
            var picked = new List<string>();
            while (picked.Count < count && remain.Count > 0)
            {
                int i = rng.Next(0, remain.Count);
                picked.Add(remain[i]);
                remain.RemoveAt(i);
            }
            return picked;
        }

        private static List<string> ClassCards(RunState run, GameDataLoadResult data)
        {
            if (run.OfficialCatalog != null)
            {
                string poolId = "POOL.CLASS." + run.StartClass;
                if (run.OfficialCatalog.Pools.TryGetValue(poolId, out var poolEntries))
                {
                    var officialList = poolEntries
                        .Where(id => !run.OfficialCatalog.RewardCards.IsTopCard(id))
                        .OrderBy(id => id, StringComparer.Ordinal)
                        .ToList();
                    return officialList;
                }
                return new List<string>();
            }
            var list = new List<string>();
            foreach (var id in data.Cards.Ids)
            {
                var card = data.Cards.Get(id);
                if (card == null || card.Type == CardType.Curse) continue;
                if (!string.Equals(card.Class, run.StartClass, StringComparison.Ordinal)) continue;
                if (TopIds.Contains(id)) continue;
                int? unlock = card.UnlockFloorIfStartClass.HasValue ? card.UnlockFloorIfStartClass : card.UnlockFloor;
                if (!unlock.HasValue || unlock.Value > run.Floor) continue;
                if (!card.DropNormal && card.Type != CardType.Skill) continue;
                if (!run.Stage1Build)
                {
                    if (card.Rarity == "R" && !run.RareCardsUnlocked) continue;
                    if (card.Rarity == "L" && !run.LegendaryCardsUnlocked) continue;
                }
                list.Add(id);
            }
            list.Sort(StringComparer.Ordinal);
            return list;
        }

        private static List<(string id, double weight)> EligibleEvents(RunState run, GameDataLoadResult data)
        {
            var pool = run.OfficialCatalog != null
                ? run.OfficialCatalog.EventsForFloor(run.Floor)
                    .Where(e => e.Weight > 0 && OfficialIds.Contains(e.Id))
                    .Select(e => (id: e.Id, weight: (double)e.Weight))
                    .ToList()
                : data.Events.Floor(run.Floor)
                    .Where(e => e.weight > 0 && OfficialIds.Contains(e.id))
                    .Select(e => (id: e.id, weight: e.weight))
                    .ToList();
            var seen = new HashSet<string>(run.NodeEventIds.Where(kv => kv.Key != run.CurrentNodeId).Select(kv => kv.Value));
            var unseen = pool.Where(e => !seen.Contains(e.id)).ToList();
            return unseen.Count > 0 ? unseen : pool;
        }

        private static bool IsEnabled(RunState run, GameDataLoadResult data, OfficialEventSession session, int option, out string reason)
        {
            reason = null;
            if (option < 1 || option > 3) { reason = "unknown option"; return false; }
            if (option == 3) return true;
            var cards = ClassCards(run, data);
            string id = session.EventId;
            if (id == "EVT_DEVIL_PACT" && option == 1)
            {
                if (run.MaxHp < 30) { reason = "max hp"; return false; }
                if (session.Option1Cards.Count < 3) { reason = "cards"; return false; }
                return true;
            }
            if (id == "EVT_DEVIL_PACT" && option == 2)
            {
                if (!HasCard(run, data, "CUR_002") || !HasCard(run, data, "CUR_004")) { reason = "curse"; return false; }
                if (string.IsNullOrEmpty(session.DevilRelic) || run.HasRelic(session.DevilRelic)) { reason = "relic"; return false; }
                return RelicAcquisition.CanAcquireForProductPath(run, session.DevilRelic, RelicAcquireChannel.Event, "Event:" + session.NodeId + ":" + id + ":Relic", out _);
            }
            if (id == "EVT_BLOOD_ALTAR" && option == 1)
            {
                if (string.IsNullOrEmpty(session.AltarBuff1)) { reason = "buff"; return false; }
                if (run.CurrentHp < 8) { reason = "hp"; return false; }
                return true;
            }
            if (id == "EVT_BLOOD_ALTAR" && option == 2)
            {
                if (string.IsNullOrEmpty(session.AltarBuff2) || run.Deck.Count < 1) { reason = "target"; return false; }
                return true;
            }
            if (id == "EVT_CURSED_CHEST" && option == 1)
            {
                if (!HasCard(run, data, "CUR_003") || string.IsNullOrEmpty(session.ChestRelic)) { reason = "relic"; return false; }
                return RelicAcquisition.CanAcquireForProductPath(run, session.ChestRelic, RelicAcquireChannel.Event, "Event:" + session.NodeId + ":" + id + ":Auto", out _);
            }
            if (id == "EVT_SOUL_PRISON" && option == 1)
            {
                if (session.Option1Cards.Count < 3) { reason = "cards"; return false; }
                // 공식 런은 공식 편성 `ENC.F{층}.N3`으로 판단한다. 레거시 편성으로 대체하지 않는다 (`RD-18` §5, IMP-047 FIX-01)
                if (run.OfficialCatalog != null)
                {
                    if (!SpecialEventBattle.HasOfficialEncounter(run.OfficialCatalog, run.Floor)) { reason = "encounter"; return false; }
                }
                else if (data.Encounters.Variants(run.Floor, 7).Count == 0) { reason = "encounter"; return false; }
                return true;
            }
            if (id == "EVT_WANDER_MERCHANT" && option == 1)
            {
                if (run.Gold < 20) { reason = "gold"; return false; }
                if (session.Option1Cards.Count < 3) { reason = "cards"; return false; }
                return true;
            }
            if (id == "EVT_WANDER_MERCHANT" && option == 2)
            {
                if (run.CurrentHp < 4) { reason = "hp"; return false; }
                if (cards.Count < 1) { reason = "cards"; return false; }
                return true;
            }
            if (id == "EVT_FORGOTTEN_SHRINE" && option == 2)
            {
                if (run.Deck.Count < 1) { reason = "deck"; return false; }
                return true;
            }
            if (id == "EVT_DARK_WAGER" && option == 2)
            {
                if (cards.Count < 1 || !HasCard(run, data, "CUR_002")) { reason = "cards"; return false; }
                return true;
            }
            if (id == "EVT_GRAVE_WHISPER" && option == 1)
            {
                if (!HasCard(run, data, "CUR_005") || session.Option1Cards.Count < 3) { reason = "cards"; return false; }
                return true;
            }
            return option == 1 || option == 2;
        }

        /// <summary>공식 런은 공식 카드 카탈로그로 판단한다. 레거시 카드 자료가 없어도 저주 선택지가 막히지 않는다.</summary>
        private static bool HasCard(RunState run, GameDataLoadResult data, string cardId) =>
            (run.OfficialCatalog?.Cards ?? data.Cards).Get(cardId) != null;

        private static bool NeedsCardBeforeApply(OfficialEventSession session, int option)
        {
            if (option == 3) return false;
            string id = session.EventId;
            if (id == "EVT_DEVIL_PACT" && option == 1) return true;
            if (id == "EVT_WANDER_MERCHANT" && option == 1) return true;
            if (id == "EVT_GRAVE_WHISPER" && option == 1) return true;
            return false;
        }

        /// <summary>카드 선택을 기다리는 동안의 후보. 확률 분기로 열린 선택은 항상 첫 후보 목록이다.</summary>
        internal static List<string> AwaitedCards(OfficialEventSession session) =>
            session.BranchRolled && session.BranchCard ? new List<string>(session.Option1Cards) : CardsFor(session, session.AwaitOption);

        private static List<string> CardsFor(OfficialEventSession session, int option) =>
            new List<string>(option == 2 ? session.Option2Cards : session.Option1Cards);

        internal static bool NeedsRemove(OfficialEventSession session, int option)
        {
            if (session.EventId == "EVT_BLOOD_ALTAR" && option == 2) return true;
            if (session.EventId == "EVT_FORGOTTEN_SHRINE" && option == 2) return true;
            return false;
        }

        internal static bool IsLethal(RunState run, OfficialEventSession session, int option)
        {
            if (session.EventId == "EVT_BLOOD_ALTAR" && option == 1 && run.CurrentHp == 8) return true;
            if (session.EventId == "EVT_WANDER_MERCHANT" && option == 2 && run.CurrentHp == 4) return true;
            if (session.EventId == "EVT_DARK_WAGER" && option == 1 && run.CurrentHp <= 10) return true;
            if (NeedsRemove(session, option) && run.Deck.Count == 1) return true;
            return false;
        }

        private static OfficialEventResult Guard(RunState run, GameDataLoadResult data, string runId, string nodeId, bool allowResolvedDeath)
        {
            if (run == null || data == null) return Fail("missing");
            if (string.IsNullOrWhiteSpace(runId) || !string.Equals(run.RunId, runId, StringComparison.Ordinal)) return Fail("run id");
            if (string.IsNullOrWhiteSpace(nodeId) || !string.Equals(run.CurrentNodeId, nodeId, StringComparison.Ordinal)) return Fail("node id");
            if (run.Outcome != RunOutcome.InProgress || run.CurrentHp <= 0) return Fail("run over");
            if (run.IsNodeCompleted(nodeId)) return Fail("completed");
            if (allowResolvedDeath && run.HasConfirmedNodeEffect(nodeId) && run.OfficialEvents != null
                && run.OfficialEvents.Sessions.TryGetValue(nodeId, out var confirmed)
                && confirmed.Resolved && !confirmed.AwaitingCard && !confirmed.AwaitingIntermediate && !confirmed.BattlePending)
                return Fail("already confirmed");
            if (!IsEventNode(run)) return Fail("not event");
            return null;
        }

        private static OfficialEventBook Book(RunState run)
        {
            if (run.OfficialEvents == null) run.OfficialEvents = new OfficialEventBook();
            return run.OfficialEvents;
        }

        private static BattleRandom EventRng(RunState run, int salt) =>
            run.EnsureRngStreams().Get(RngStreamKind.Event, run.Floor, run.StageIndex, salt);

        private static void ClearPending(OfficialEventSession session)
        {
            session.PendingOption = 0;
            session.PendingGeneration = 0;
            session.PendingRemoveId = null;
            session.PendingRemoveCardId = null;
            session.SnapDeckIds = null;
            session.PendingCardIndex = null;
            session.PendingSkip = false;
        }

        private static OfficialEventResult ViewOf(RunState run, OfficialEventSession session, bool ok)
        {
            return new OfficialEventResult
            {
                Ok = ok,
                EventId = session.EventId,
                Generation = session.Generation,
                CardChoices = new List<string>(session.BattlePending ? session.VictoryCards : session.Option1Cards),
                AltarBuffOption1 = session.AltarBuff1,
                AltarBuffOption2 = session.AltarBuff2,
                EncounterId = session.EncounterId,
                BattleExecutionId = session.BattleExecutionId,
                NeedsSpecialBattle = session.BattlePending && !session.BattleRewardsDone,
                NeedsIntermediateChoice = session.AwaitingIntermediate
            };
        }

        private static OfficialEventResult Fail(string reason) => new OfficialEventResult { Ok = false, Reason = reason };
    }
}
