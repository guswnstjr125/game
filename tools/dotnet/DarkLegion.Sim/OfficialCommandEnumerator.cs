using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    /// <summary>
    /// 공식 Core 상태와 합법성 검증기만으로 합법 명령 목록을 결정적으로 열거한다 (IMP-060, PM-F06/PM-F08).
    /// 카드 입력은 <see cref="CardInputFlow"/>, 공격은 <see cref="BattleContext.LegalAttackTargets"/>,
    /// 자동 공격은 <see cref="AutoAttackPlanner"/>, 선택 대기는 <see cref="BattleContext.QueryChoice{T}"/>,
    /// 비전투는 공식 Flow API(<see cref="OfficialShopFlow"/>·<see cref="OfficialRestFlow"/>·<see cref="OfficialEventFlow"/>·<see cref="BattleRewards"/>·<see cref="RelicAcquisition"/>)만 사용한다.
    /// 열거 행위는 Core 상태·RNG·자원·카드·선택 진행·저장을 일절 변경하지 않는다.
    /// </summary>
    public static class OfficialCommandEnumerator
    {
        private static readonly string[] OfficialNodeBuffIds =
        {
            NodeBuffIds.AllyAtk,
            NodeBuffIds.FirstCrystal,
            NodeBuffIds.PlayerShield
        };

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
                return OfficialSimFreeze.List(commands);
            }

            // 1. 공식 전투 버리기 선택 대기 상태 (WaitingDiscard — 공식 Core 유일의 BattleChoiceMode.Discard)
            if (ctx.State == BattleState.WaitingDiscard)
            {
                if (battleSession.Allows(BattleScreenInput.ChooseDiscard))
                {
                    IEnumerable<RuntimeCard> candidates = ctx.ActiveChoice != null
                        ? ctx.QueryChoice<RuntimeCard>(ctx.ActiveChoice.Id, ctx.Player.Deck.Hand)
                        : ctx.Player.Deck.Hand;
                    foreach (var card in candidates.OrderBy(c => c.InstanceId))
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
                return OfficialSimFreeze.List(commands);
            }

            // 2. WaitingDiscard 이외의 ActiveChoice 상태:
            // 공식 BattleScreenSession에는 Discard 이외의 전투 선택 입력이 없다.
            // 포기 명령만 남겨 정상 진행 불가 상태를 은폐하지 않고 빈 목록을 반환해 호출부가 선택 대기/오류로 감지하게 한다 (PM-F08).
            if (ctx.ActiveChoice != null)
            {
                return OfficialSimFreeze.List(commands);
            }

            if (ctx.State != BattleState.PlayerPhase) return OfficialSimFreeze.List(commands);

            // 3. 합법 카드 사용 명령 (공식 CardInputFlow 19유형 전체, 함정 DC-TRP-12 포함; Pick/Undo 부작용 0)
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

            return OfficialSimFreeze.List(commands);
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
            if (flow.Type != command.CardInputType) return null;
            foreach (string key in command.PickKeys)
            {
                if (!flow.Pick(key)) return null;
            }
            return flow.Ready ? flow : null;
        }

        /// <summary>런 세션의 비전투 단계(맵·보상·상점·휴식·이벤트)에서 합법 명령을 열거한다 (PM-F08).</summary>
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
            out OfficialSimEventState eventState,
            IReadOnlyList<string> pendingEventCardChoices = null)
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
                return OfficialSimFreeze.List(commands);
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
                return OfficialSimFreeze.List(commands);
            }

            // 2. 전투 보상 확정 대기 (TOP 필수 보상 시 SkipRewardCard 열거 금지)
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
                return OfficialSimFreeze.List(commands);
            }

            // 3. 효과 ① 확정 완료 후 노드 완료 ② 대기
            if (run.HasConfirmedNodeEffect(nodeId) && !run.IsNodeCompleted(nodeId))
            {
                phase = nodeKind == NodeKind.Event ? OfficialSimPhase.Event
                    : nodeKind == NodeKind.Rest ? OfficialSimPhase.Rest
                    : OfficialSimPhase.Map;
                commands.Add(new OfficialSimCommand(OfficialSimCommandKind.CompleteNode, "node:complete:" + nodeId, targetId: nodeId));
                commands.Add(new OfficialSimCommand(OfficialSimCommandKind.Forfeit, "run:forfeit"));
                return OfficialSimFreeze.List(commands);
            }

            // 4. 상점 진행 중 (OfficialShopFlow·RelicAcquisition 계약과 정확히 일치)
            if (checkpoint.Phase == OfficialRunSavePhase.ShopOpen
                && run.TryGetOfficialShopVisit(nodeId, out var visit)
                && !visit.Closed
                && !run.HasConfirmedNodeEffect(nodeId))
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
                    offerViews);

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
                        if (!CanBuyShopOffer(run, catalog, visit, shopOffer)) continue;
                        commands.Add(new OfficialSimCommand(
                            OfficialSimCommandKind.ShopBuyOffer,
                            "shop:buy:" + shopOffer.Slot + ":" + shopOffer.OfferId + ":" + shopOffer.DefinitionId,
                            targetId: shopOffer.OfferId,
                            cardId: shopOffer.DefinitionId,
                            generation: visit.Generation));
                    }
                    if (CanRefreshShop(run, catalog, visit))
                    {
                        commands.Add(new OfficialSimCommand(
                            OfficialSimCommandKind.ShopRefresh,
                            "shop:refresh:" + visit.Generation,
                            generation: visit.Generation));
                    }
                    if (CanRemoveShopCard(run, visit, nodeId))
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
                return OfficialSimFreeze.List(commands);
            }

            // 5. 휴식 진행 중 (OfficialRestFlow 계약 사용)
            if (checkpoint.Phase == OfficialRunSavePhase.RestPending
                && run.TryGetOfficialRestSession(nodeId, out var rest)
                && !rest.Consumed
                && !run.ConsumedRestNodeIds.Contains(nodeId)
                && !run.HasConfirmedNodeEffect(nodeId))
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
                return OfficialSimFreeze.List(commands);
            }

            // 6. 이벤트 진행 중 (OfficialEventFlow 계약 및 OfficialRunSave 세션 상태 교차 확인)
            if (checkpoint.Phase == OfficialRunSavePhase.EventPending)
            {
                var inspect = OfficialEventFlow.Inspect(run, eventData, run.RunId, nodeId);
                var rawOptions = OfficialEventFlow.Options(run, eventData, run.RunId, nodeId);
                var optionViews = rawOptions.Select(OfficialSimEventOptionView.FromCore).ToList();

                // OfficialEventFlow.Inspect(ViewOf)는 session.AwaitingCard를 NeedsCardChoice에 채우지 않으므로
                // 공식 저장 캡처 DTO의 EventSessions.AwaitingCard 및 직전 선택 결과로 정확히 판정한다 (PM-F08).
                var savedEventSession = FindSavedEventSession(run, checkpoint.Phase, nodeId);
                bool awaitingCardFromCore = savedEventSession != null && savedEventSession.AwaitingCard;
                IReadOnlyList<string> awaitedCardChoices = ResolveEventCardChoices(inspect, savedEventSession, pendingEventCardChoices);

                bool needsLethal = pendingEventLethalGeneration > 0;
                bool needsCard = (inspect.Ok && inspect.NeedsCardChoice) || awaitingCardFromCore || (pendingEventCardChoices != null && pendingEventCardChoices.Count > 0);
                bool needsIntermediate = (inspect.Ok && inspect.NeedsIntermediateChoice) || (savedEventSession != null && savedEventSession.AwaitingIntermediate);
                bool needsSpecial = (inspect.Ok && inspect.NeedsSpecialBattle) || (savedEventSession != null && savedEventSession.BattlePending && !savedEventSession.BattleRewardsDone);

                eventState = new OfficialSimEventState(
                    nodeId,
                    inspect.EventId,
                    inspect.Generation,
                    needsCard,
                    needsIntermediate,
                    needsLethal,
                    needsSpecial,
                    run.HasConfirmedNodeEffect(nodeId),
                    optionViews,
                    awaitedCardChoices);

                if (needsSpecial)
                {
                    phase = OfficialSimPhase.Map;
                    commands.Add(new OfficialSimCommand(OfficialSimCommandKind.EnterNode, "node:enter_special_battle:" + nodeId, targetId: nodeId));
                    commands.Add(new OfficialSimCommand(OfficialSimCommandKind.Forfeit, "run:forfeit"));
                    return OfficialSimFreeze.List(commands);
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
                    return OfficialSimFreeze.List(commands);
                }

                if (needsIntermediate)
                {
                    // OfficialEventFlow.ResolveIntermediate 계약: 0 = 회복(WagerHeal 16), 1 = 골드(WagerGold 20) (PM-F08)
                    phase = OfficialSimPhase.EventIntermediateChoice;
                    commands.Add(new OfficialSimCommand(OfficialSimCommandKind.EventIntermediateChoice, "event:intermediate:0:heal", choiceIndex: 0));
                    commands.Add(new OfficialSimCommand(OfficialSimCommandKind.EventIntermediateChoice, "event:intermediate:1:gold", choiceIndex: 1));
                    commands.Add(new OfficialSimCommand(OfficialSimCommandKind.Forfeit, "run:forfeit"));
                    return OfficialSimFreeze.List(commands);
                }

                if (needsCard)
                {
                    phase = OfficialSimPhase.EventCardChoice;
                    for (int i = 0; i < awaitedCardChoices.Count; i++)
                    {
                        commands.Add(new OfficialSimCommand(
                            OfficialSimCommandKind.EventChooseCard,
                            "event:card:" + i + ":" + awaitedCardChoices[i],
                            cardId: awaitedCardChoices[i],
                            choiceIndex: i));
                    }
                    commands.Add(new OfficialSimCommand(OfficialSimCommandKind.EventSkipCard, "event:card_skip"));
                    commands.Add(new OfficialSimCommand(OfficialSimCommandKind.Forfeit, "run:forfeit"));
                    return OfficialSimFreeze.List(commands);
                }

                phase = OfficialSimPhase.Event;
                foreach (var opt in rawOptions.Where(o => o.Enabled).OrderBy(o => o.Option))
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
                return OfficialSimFreeze.List(commands);
            }

            // 7. 맵 대기 (현재 노드 진입)
            phase = OfficialSimPhase.Map;
            commands.Add(new OfficialSimCommand(OfficialSimCommandKind.EnterNode, "node:enter:" + nodeId + ":" + nodeKind, targetId: nodeId));
            commands.Add(new OfficialSimCommand(OfficialSimCommandKind.Forfeit, "run:forfeit"));
            return OfficialSimFreeze.List(commands);
        }

        private static bool CanBuyShopOffer(RunState run, OfficialProductCatalog catalog, OfficialShopVisit visit, OfficialShopOffer offer)
        {
            if (offer == null || offer.Sold || offer.Generation != visit.Generation) return false;
            if (offer.Price < 0 || run.Gold < offer.Price) return false;
            string txKey = "ShopBuy:" + offer.OfferId;
            if (run.HasConfirmedShopTransaction(txKey)) return false;

            switch (offer.Kind)
            {
                case OfficialShopItemKind.Card:
                    return offer.Price == OfficialShopPrices.Card
                        && !string.IsNullOrWhiteSpace(offer.DefinitionId)
                        && !OfficialTopCardIds.IsAnyOfficialTop(offer.DefinitionId)
                        && run.NextCardInstanceId != int.MaxValue;

                case OfficialShopItemKind.Relic:
                    if (offer.Price != OfficialShopPrices.Relic) return false;
                    var effectiveRelics = catalog?.Relics ?? RelicAcquisition.OfficialCatalog;
                    return RelicAcquisition.CanGrant(run, effectiveRelics, offer.DefinitionId, RelicAcquireChannel.Shop, txKey + ":Relic", out _, floorOverride: run.Floor);

                case OfficialShopItemKind.NodeBuff:
                    return offer.Price == OfficialShopPrices.NodeBuff
                        && NodeBuffDefinition.TryGetOfficial(offer.DefinitionId, out var buffDef)
                        && buffDef.Value > 0;

                default:
                    return false;
            }
        }

        private static bool CanRefreshShop(RunState run, OfficialProductCatalog catalog, OfficialShopVisit visit)
        {
            if (!run.HasRelic(RelicIds.NormalShopSeal) || !OfficialRelicEffects.ShopSealMakesRefreshFree(run))
                return false;
            bool hasUnsoldCard = visit.Offers.Any(o => !o.Sold && o.Kind == OfficialShopItemKind.Card);
            bool hasUnsoldRelic = visit.Offers.Any(o => !o.Sold && o.Kind == OfficialShopItemKind.Relic);
            bool hasUnsoldBuff = visit.Offers.Any(o => !o.Sold && o.Kind == OfficialShopItemKind.NodeBuff);
            if (!hasUnsoldCard && !hasUnsoldRelic && !hasUnsoldBuff) return false;

            var purchased = visit.PurchasedDefinitionIds;
            bool hasCardWork = hasUnsoldCard && catalog?.RewardCards != null && catalog.RewardCards.All.Any(d =>
                d.MinFloor <= run.Floor && run.Floor <= d.MaxFloor
                && !OfficialTopCardIds.IsAnyOfficialTop(d.Id)
                && string.Equals(d.OwnerClass, "COM", StringComparison.Ordinal)
                && d.Scope == RewardCardScope.CommonObtainable
                && !purchased.Contains(d.Id));
            var effectiveRelics = catalog?.Relics ?? RelicAcquisition.OfficialCatalog;
            bool hasRelicWork = hasUnsoldRelic
                && RelicAcquisition.GetCandidates(run, effectiveRelics, RelicAcquireChannel.Shop, floorOverride: run.Floor).Status == RelicAcquireStatus.Ok;
            bool hasBuffWork = hasUnsoldBuff && OfficialNodeBuffIds.Any(id => !purchased.Contains(id));
            return hasCardWork || hasRelicWork || hasBuffWork;
        }

        private static bool CanRemoveShopCard(RunState run, OfficialShopVisit visit, string nodeId)
        {
            if (visit.RemovalUsed || run.HasUsedShopRemovalOnNode(nodeId)) return false;
            if (run.HasConfirmedShopTransaction("ShopRemove:" + visit.VisitId)) return false;
            return run.Gold >= OfficialShopPrices.CardRemoval && run.Deck.Count > 0;
        }

        private static OfficialEventSessionDTO FindSavedEventSession(RunState run, OfficialRunSavePhase phase, string nodeId)
        {
            if (run == null || run.Mode != RunMode.FiveFloors || run.Map == null) return null;
            var dto = OfficialRunSave.Capture(run, phase);
            return dto.EventSessions?.FirstOrDefault(s => string.Equals(s.NodeId, nodeId, StringComparison.Ordinal));
        }

        private static IReadOnlyList<string> ResolveEventCardChoices(
            OfficialEventResult inspect,
            OfficialEventSessionDTO saved,
            IReadOnlyList<string> tracked)
        {
            if (tracked != null && tracked.Count > 0) return OfficialSimFreeze.List(tracked);
            if (saved != null && saved.AwaitingCard)
            {
                var list = (saved.BranchRolled && saved.BranchCard)
                    ? saved.Option1Cards
                    : (saved.AwaitOption == 2 ? saved.Option2Cards : saved.Option1Cards);
                return OfficialSimFreeze.List(list);
            }
            return OfficialSimFreeze.List(inspect?.CardChoices);
        }
    }
}
