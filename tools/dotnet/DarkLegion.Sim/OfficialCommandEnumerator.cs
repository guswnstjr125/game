using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    /// <summary>
    /// 공식 Core 상태와 합법성 검증기만으로 합법 명령 목록을 결정적으로 열거한다 (IMP-060).
    /// 카드 입력은 <see cref="CardInputFlow"/>, 공격은 <see cref="BattleContext.LegalAttackTargets"/>,
    /// 자동 공격은 <see cref="AutoAttackPlanner"/>, 비전투는 공식 Flow API만 사용한다.
    /// </summary>
    public static class OfficialCommandEnumerator
    {
        /// <summary>전투 세션에서 현재 실행 가능한 합법 명령을 결정적 순서로 열거한다.</summary>
        public static IReadOnlyList<OfficialSimCommand> EnumerateBattle(
            BattleScreenSession battleSession,
            bool includeForfeit = true,
            string previousAutoAttackerId = null)
        {
            if (battleSession == null) throw new ArgumentNullException(nameof(battleSession));
            var commands = new List<OfficialSimCommand>();
            var ctx = battleSession.Context;
            if (battleSession.IsClosed || battleSession.Faulted || ctx.Queue.EmergencyStopped
                || ctx.Outcome != BattleOutcome.None || ctx.IsAbandoned)
            {
                return commands.AsReadOnly();
            }

            // 1. 버리기 선택 대기 상태 (WaitingDiscard)
            if (ctx.State == BattleState.WaitingDiscard)
            {
                if (battleSession.Allows(BattleScreenInput.ChooseDiscard))
                {
                    foreach (var card in ctx.Player.Deck.Hand.OrderBy(c => c.InstanceId))
                    {
                        commands.Add(new OfficialSimCommand(
                            OfficialSimCommandKind.ResolveDiscard,
                            "battle:discard:" + card.InstanceId,
                            cardInstanceId: card.InstanceId,
                            cardId: card.CardId));
                    }
                }
                if (includeForfeit)
                    commands.Add(new OfficialSimCommand(OfficialSimCommandKind.Forfeit, "battle:forfeit"));
                return commands.AsReadOnly();
            }

            // 2. 기타 활성 선택 대기 상태: 일반 입력은 차단된다.
            if (ctx.ActiveChoice != null)
            {
                if (includeForfeit)
                    commands.Add(new OfficialSimCommand(OfficialSimCommandKind.Forfeit, "battle:forfeit"));
                return commands.AsReadOnly();
            }

            if (ctx.State != BattleState.PlayerPhase) return commands.AsReadOnly();

            // 3. 합법 카드 사용 명령 (공식 CardInputFlow 19유형 전체, 함정 DC-TRP-12 포함)
            var handOrdered = ctx.Player.Deck.Hand.OrderBy(c => c.InstanceId).ToList();
            foreach (var card in handOrdered)
            {
                var def = ctx.Cards?.Get(card.CardId);
                if (def == null) continue;
                var inputKind = def.Type == CardType.Monster ? BattleScreenInput.Summon : BattleScreenInput.PlaySkillOrAction;
                if (!battleSession.Allows(inputKind)) continue;
                var flow = battleSession.BeginCard(card.InstanceId);
                if (flow == null) continue;
                var seenKeys = new HashSet<string>(StringComparer.Ordinal);
                EnumerateCardFlow(flow, new List<string>(), seenKeys, commands);
            }

            // 4. 개별 공격 명령 (공식 CheckAttack / LegalAttackTargets)
            if (battleSession.Allows(BattleScreenInput.Attack))
            {
                var allies = ctx.Allies
                    .Where(ctx.CanStillAttack)
                    .OrderBy(a => a.EntityId.HasValue ? a.EntityId.Value.Sequence : int.MaxValue)
                    .ThenBy(a => a.UnitId, StringComparer.Ordinal)
                    .ToList();
                foreach (var ally in allies)
                {
                    var targets = ctx.LegalAttackTargets(ally)
                        .OrderBy(e => e.EntityId.HasValue ? e.EntityId.Value.Sequence : int.MaxValue)
                        .ThenBy(e => e.UnitId, StringComparer.Ordinal)
                        .ToList();
                    foreach (var enemy in targets)
                    {
                        commands.Add(new OfficialSimCommand(
                            OfficialSimCommandKind.Attack,
                            "battle:attack:" + ally.UnitId + "->" + enemy.UnitId,
                            attackerUnitId: ally.UnitId,
                            targetUnitId: enemy.UnitId));
                    }
                }

                // 5. 전체 자동 공격 / 단일 자동 공격 단계 (공식 AutoAttackPlanner)
                var autoNext = battleSession.NextAutoAttack(previousAutoAttackerId);
                if (autoNext.Stop == AutoAttackStop.None)
                {
                    commands.Add(new OfficialSimCommand(
                        OfficialSimCommandKind.AutoAttackStep,
                        "battle:auto_attack_step:" + autoNext.Attacker.UnitId + "->" + autoNext.Target.UnitId,
                        attackerUnitId: autoNext.Attacker.UnitId,
                        targetUnitId: autoNext.Target.UnitId));
                }
                if (battleSession.NextAutoAttack(null).Stop == AutoAttackStop.None)
                {
                    commands.Add(new OfficialSimCommand(
                        OfficialSimCommandKind.AutoAttackAll,
                        "battle:auto_attack_all"));
                }
            }

            // 6. 턴 종료 명령
            if (battleSession.Allows(BattleScreenInput.EndTurn))
            {
                commands.Add(new OfficialSimCommand(OfficialSimCommandKind.EndTurn, "battle:end_turn"));
            }

            // 7. 공식 포기 명령
            if (includeForfeit)
            {
                commands.Add(new OfficialSimCommand(OfficialSimCommandKind.Forfeit, "battle:forfeit"));
            }

            return commands.AsReadOnly();
        }

        private static void EnumerateCardFlow(
            CardInputFlow flow,
            List<string> currentPicks,
            HashSet<string> seenKeys,
            List<OfficialSimCommand> output)
        {
            if (flow.Ready)
            {
                string pickSuffix = currentPicks.Count == 0 ? "-" : string.Join(",", currentPicks);
                string key = "battle:play:" + flow.Card.InstanceId + ":" + flow.Card.CardId + ":" + pickSuffix;
                if (seenKeys.Add(key))
                {
                    output.Add(new OfficialSimCommand(
                        OfficialSimCommandKind.PlayCard,
                        key,
                        cardInstanceId: flow.Card.InstanceId,
                        cardId: flow.Card.CardId,
                        cardInputType: flow.Type,
                        pickKeys: currentPicks.ToArray()));
                }
                if (flow.Step == CardInputStep.Confirm) return;
            }

            var validOptions = flow.Options()
                .Where(o => o.Valid)
                .OrderBy(o => o.Key, StringComparer.Ordinal)
                .ToList();

            foreach (var option in validOptions)
            {
                if (!flow.Pick(option.Key)) continue;
                currentPicks.Add(option.Key);
                EnumerateCardFlow(flow, currentPicks, seenKeys, output);
                currentPicks.RemoveAt(currentPicks.Count - 1);
                flow.Undo();
            }
        }

        /// <summary>공식 <see cref="CardInputFlow"/>에 기록된 선택 경로를 그대로 재생하여 확정 가능한 흐름을 복원한다.</summary>
        public static CardInputFlow RebuildCardFlow(BattleScreenSession battleSession, OfficialSimCommand command)
        {
            if (battleSession == null || command == null || command.Kind != OfficialSimCommandKind.PlayCard) return null;
            var flow = battleSession.BeginCard(command.CardInstanceId);
            if (flow == null) return null;
            if (!string.Equals(flow.Card.CardId, command.CardId, StringComparison.Ordinal)) return null;
            foreach (string key in command.PickKeys)
            {
                if (!flow.Pick(key)) return null;
            }
            return flow.Ready ? flow : null;
        }

        /// <summary>런 세션의 비전투 단계(맵·보상·상점·휴식·이벤트)에서 합법 명령을 열거한다.</summary>
        public static IReadOnlyList<OfficialSimCommand> EnumerateRun(
            OfficialRunCheckpointSession checkpoint,
            OfficialProductCatalog catalog,
            GameDataLoadResult eventData,
            IReadOnlyList<string> pendingSpecialCards,
            int pendingEventLethalGeneration,
            out OfficialSimPhase phase,
            out OfficialSimRewardState rewardState,
            out OfficialSimShopState shopState,
            out OfficialSimRestState restState,
            out OfficialSimEventState eventState)
        {
            rewardState = null;
            shopState = null;
            restState = null;
            eventState = null;

            var commands = new List<OfficialSimCommand>();
            var run = checkpoint.Run;
            if (run == null || run.Outcome != RunOutcome.InProgress || !checkpoint.IsPlayable)
            {
                phase = OfficialSimPhase.Terminal;
                return commands.AsReadOnly();
            }

            string nodeId = run.CurrentNodeId;
            NodeKind nodeKind = run.Map.KindAt(run.Floor, run.Node);

            // 1. 특수 이벤트 전투 승리 후 카드 보상 선택 대기
            if (pendingSpecialCards != null)
            {
                phase = OfficialSimPhase.EventSpecialBattleReward;
                rewardState = new OfficialSimRewardState(
                    nodeId,
                    BattleRewardEconomy.GoldFor(BattleRewardKind.SpecialEventBattle, run.Floor),
                    canSkipCard: true,
                    isTopMandatory: false,
                    cardChoices: pendingSpecialCards,
                    autoRelicId: null);
                for (int i = 0; i < pendingSpecialCards.Count; i++)
                {
                    commands.Add(new OfficialSimCommand(
                        OfficialSimCommandKind.ConfirmSpecialRewardCard,
                        "special_reward:card:" + i + ":" + pendingSpecialCards[i],
                        cardId: pendingSpecialCards[i],
                        choiceIndex: i));
                }
                commands.Add(new OfficialSimCommand(OfficialSimCommandKind.SkipSpecialRewardCard, "special_reward:skip"));
                commands.Add(new OfficialSimCommand(OfficialSimCommandKind.Forfeit, "run:forfeit"));
                return commands.AsReadOnly();
            }

            // 2. 전투 보상 확정 대기
            if (checkpoint.TryGetRevealedReward(out var offer) && !offer.Confirmed)
            {
                phase = OfficialSimPhase.BattleReward;
                var choices = offer.CardChoices ?? Array.Empty<string>();
                bool isTop = offer.IsTopReward;
                bool canSkip = offer.CanSkipCard;
                rewardState = new OfficialSimRewardState(nodeId, offer.Gold, canSkip, isTop, choices, offer.RelicOfferId);
                for (int i = 0; i < choices.Count; i++)
                {
                    commands.Add(new OfficialSimCommand(
                        OfficialSimCommandKind.ConfirmRewardCard,
                        "reward:card:" + i + ":" + choices[i],
                        cardId: choices[i],
                        choiceIndex: i));
                }
                if (canSkip)
                {
                    commands.Add(new OfficialSimCommand(OfficialSimCommandKind.SkipRewardCard, "reward:skip"));
                }
                commands.Add(new OfficialSimCommand(OfficialSimCommandKind.Forfeit, "run:forfeit"));
                return commands.AsReadOnly();
            }

            // 3. 효과 ① 확정 완료 후 노드 완료 ② 대기
            if (run.HasConfirmedNodeEffect(nodeId) && !run.IsNodeCompleted(nodeId))
            {
                phase = nodeKind == NodeKind.Event ? OfficialSimPhase.Event
                    : nodeKind == NodeKind.Rest ? OfficialSimPhase.Rest
                    : OfficialSimPhase.Map;
                commands.Add(new OfficialSimCommand(OfficialSimCommandKind.CompleteNode, "node:complete:" + nodeId, targetId: nodeId));
                commands.Add(new OfficialSimCommand(OfficialSimCommandKind.Forfeit, "run:forfeit"));
                return commands.AsReadOnly();
            }

            // 4. 상점 진행 중
            if (checkpoint.Phase == OfficialRunSavePhase.ShopOpen && run.TryGetOfficialShopVisit(nodeId, out var visit) && !visit.Closed)
            {
                phase = OfficialSimPhase.Shop;
                var offerViews = visit.Offers
                    .OrderBy(o => o.Slot)
                    .Select(o => new OfficialSimShopOfferView(o.OfferId, o.Slot, o.Kind, o.DefinitionId, o.Price, o.Sold))
                    .ToList();
                shopState = new OfficialSimShopState(
                    nodeId,
                    visit.Generation,
                    visit.RemovalUsed,
                    visit.HasPendingLethalRemoval,
                    visit.PendingRemovalGeneration,
                    visit.PendingRemovalCardInstanceId,
                    offerViews.AsReadOnly());

                if (visit.HasPendingLethalRemoval)
                {
                    commands.Add(new OfficialSimCommand(
                        OfficialSimCommandKind.ShopConfirmLethalRemove,
                        "shop:confirm_lethal_remove:" + visit.PendingRemovalCardInstanceId.GetValueOrDefault() + ":" + visit.PendingRemovalGeneration,
                        removeCardInstanceId: visit.PendingRemovalCardInstanceId,
                        generation: visit.PendingRemovalGeneration));
                    commands.Add(new OfficialSimCommand(OfficialSimCommandKind.ShopCancelLethalRemove, "shop:cancel_lethal_remove"));
                }
                else
                {
                    foreach (var shopOffer in visit.Offers.OrderBy(o => o.Slot))
                    {
                        if (shopOffer.Sold || run.Gold < shopOffer.Price) continue;
                        if (shopOffer.Kind == OfficialShopItemKind.Relic && run.Relics.Contains(shopOffer.DefinitionId)) continue;
                        commands.Add(new OfficialSimCommand(
                            OfficialSimCommandKind.ShopBuyOffer,
                            "shop:buy:" + shopOffer.Slot + ":" + shopOffer.OfferId + ":" + shopOffer.DefinitionId,
                            targetId: shopOffer.OfferId,
                            cardId: shopOffer.DefinitionId));
                    }
                    if (OfficialRelicEffects.ShopSealMakesRefreshFree(run) && visit.Offers.Any(o => !o.Sold))
                    {
                        commands.Add(new OfficialSimCommand(OfficialSimCommandKind.ShopRefresh, "shop:refresh"));
                    }
                    if (!visit.RemovalUsed && run.Gold >= OfficialShopPrices.CardRemoval && run.Deck.Count > 0)
                    {
                        foreach (var card in run.Deck.OrderBy(c => c.InstanceId))
                        {
                            commands.Add(new OfficialSimCommand(
                                OfficialSimCommandKind.ShopRemoveCard,
                                "shop:remove:" + card.InstanceId + ":" + card.CardId,
                                cardInstanceId: card.InstanceId,
                                cardId: card.CardId,
                                removeCardInstanceId: card.InstanceId));
                        }
                    }
                    commands.Add(new OfficialSimCommand(OfficialSimCommandKind.ShopLeave, "shop:leave"));
                }
                commands.Add(new OfficialSimCommand(OfficialSimCommandKind.Forfeit, "run:forfeit"));
                return commands.AsReadOnly();
            }

            // 5. 휴식 진행 중
            if (checkpoint.Phase == OfficialRunSavePhase.RestPending && run.TryGetOfficialRestSession(nodeId, out var rest) && !rest.Consumed)
            {
                phase = OfficialSimPhase.Rest;
                var healPreview = OfficialRestFlow.PreviewHeal(run);
                var purifiable = OfficialRestFlow.PurifiableDebuffs(run);
                restState = new OfficialSimRestState(
                    nodeId,
                    healPreview.CanHeal,
                    healPreview.Actual,
                    rest.BuffCandidates.Select(b => b.Id).ToArray(),
                    purifiable.Select(d => d.InstanceSequence).ToArray(),
                    rest.Consumed);

                if (healPreview.CanHeal)
                {
                    commands.Add(new OfficialSimCommand(OfficialSimCommandKind.RestHeal, "rest:heal"));
                }
                foreach (var buff in rest.BuffCandidates.OrderBy(b => b.Id, StringComparer.Ordinal))
                {
                    commands.Add(new OfficialSimCommand(
                        OfficialSimCommandKind.RestAcquireBuff,
                        "rest:buff:" + buff.Id,
                        targetId: buff.Id));
                }
                foreach (var debuff in purifiable.OrderBy(d => d.InstanceSequence))
                {
                    commands.Add(new OfficialSimCommand(
                        OfficialSimCommandKind.RestPurifyDebuff,
                        "rest:purify:" + debuff.InstanceSequence,
                        choiceIndex: debuff.InstanceSequence));
                }
                commands.Add(new OfficialSimCommand(OfficialSimCommandKind.Forfeit, "run:forfeit"));
                return commands.AsReadOnly();
            }

            // 6. 이벤트 진행 중
            if (checkpoint.Phase == OfficialRunSavePhase.EventPending)
            {
                var inspect = OfficialEventFlow.Inspect(run, eventData, run.RunId, nodeId);
                var options = OfficialEventFlow.Options(run, eventData, run.RunId, nodeId);
                bool needsLethal = pendingEventLethalGeneration > 0;
                bool needsCard = inspect.Ok && inspect.NeedsCardChoice;
                bool needsIntermediate = inspect.Ok && inspect.NeedsIntermediateChoice;
                bool needsSpecial = inspect.Ok && inspect.NeedsSpecialBattle;

                eventState = new OfficialSimEventState(
                    nodeId,
                    inspect.EventId,
                    inspect.Generation,
                    needsCard,
                    needsIntermediate,
                    needsLethal,
                    needsSpecial,
                    run.HasConfirmedNodeEffect(nodeId),
                    options.AsReadOnly(),
                    (inspect.CardChoices ?? new List<string>()).AsReadOnly());

                if (needsSpecial)
                {
                    phase = OfficialSimPhase.Map;
                    commands.Add(new OfficialSimCommand(OfficialSimCommandKind.EnterNode, "node:enter_special_battle:" + nodeId, targetId: nodeId));
                    commands.Add(new OfficialSimCommand(OfficialSimCommandKind.Forfeit, "run:forfeit"));
                    return commands.AsReadOnly();
                }

                if (needsLethal)
                {
                    phase = OfficialSimPhase.EventLethalConfirm;
                    commands.Add(new OfficialSimCommand(
                        OfficialSimCommandKind.EventConfirmLethal,
                        "event:confirm_lethal:" + pendingEventLethalGeneration,
                        generation: pendingEventLethalGeneration));
                    commands.Add(new OfficialSimCommand(OfficialSimCommandKind.EventCancelLethal, "event:cancel_lethal"));
                    commands.Add(new OfficialSimCommand(OfficialSimCommandKind.Forfeit, "run:forfeit"));
                    return commands.AsReadOnly();
                }

                if (needsIntermediate)
                {
                    phase = OfficialSimPhase.EventIntermediateChoice;
                    commands.Add(new OfficialSimCommand(OfficialSimCommandKind.EventIntermediateChoice, "event:intermediate:1", choiceIndex: 1));
                    commands.Add(new OfficialSimCommand(OfficialSimCommandKind.EventIntermediateChoice, "event:intermediate:2", choiceIndex: 2));
                    commands.Add(new OfficialSimCommand(OfficialSimCommandKind.Forfeit, "run:forfeit"));
                    return commands.AsReadOnly();
                }

                if (needsCard)
                {
                    phase = OfficialSimPhase.EventCardChoice;
                    var choices = inspect.CardChoices ?? new List<string>();
                    for (int i = 0; i < choices.Count; i++)
                    {
                        commands.Add(new OfficialSimCommand(
                            OfficialSimCommandKind.EventChooseCard,
                            "event:card:" + i + ":" + choices[i],
                            cardId: choices[i],
                            choiceIndex: i));
                    }
                    commands.Add(new OfficialSimCommand(OfficialSimCommandKind.EventSkipCard, "event:card_skip"));
                    commands.Add(new OfficialSimCommand(OfficialSimCommandKind.Forfeit, "run:forfeit"));
                    return commands.AsReadOnly();
                }

                phase = OfficialSimPhase.Event;
                foreach (var opt in options.Where(o => o.Enabled).OrderBy(o => o.Option))
                {
                    bool needsRemove = (inspect.EventId == "EVT_BLOOD_ALTAR" || inspect.EventId == "EVT_FORGOTTEN_SHRINE") && opt.Option == 2;
                    if (needsRemove)
                    {
                        foreach (var card in run.Deck.OrderBy(c => c.InstanceId))
                        {
                            commands.Add(new OfficialSimCommand(
                                OfficialSimCommandKind.EventSelectOption,
                                "event:option:" + opt.Option + ":remove:" + card.InstanceId + ":" + card.CardId,
                                cardInstanceId: card.InstanceId,
                                cardId: card.CardId,
                                choiceIndex: opt.Option,
                                removeCardInstanceId: card.InstanceId));
                        }
                    }
                    else
                    {
                        commands.Add(new OfficialSimCommand(
                            OfficialSimCommandKind.EventSelectOption,
                            "event:option:" + opt.Option,
                            choiceIndex: opt.Option));
                    }
                }
                commands.Add(new OfficialSimCommand(OfficialSimCommandKind.Forfeit, "run:forfeit"));
                return commands.AsReadOnly();
            }

            // 7. 맵 대기 (현재 노드 진입)
            phase = OfficialSimPhase.Map;
            commands.Add(new OfficialSimCommand(OfficialSimCommandKind.EnterNode, "node:enter:" + nodeId + ":" + nodeKind, targetId: nodeId));
            commands.Add(new OfficialSimCommand(OfficialSimCommandKind.Forfeit, "run:forfeit"));
            return commands.AsReadOnly();
        }
    }
}
