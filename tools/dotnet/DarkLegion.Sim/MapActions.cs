using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    /// <summary>
    /// 맵 노드의 공식 Core 호출 (LG-04: OfficialShopFlow·OfficialEventFlow·OfficialRestFlow 사용).
    /// nec-bot은 상점 무구매와 이벤트 3번을 유지한다. 정책 우선순위는 변경하지 않는다.
    /// </summary>
    public static class MapActions
    {
        private static void EnsureOfficialMap(RunState run)
        {
            if (run != null && run.Mode == RunMode.FiveFloors && run.Map == null)
                run.InitializeMap();
        }

        private static RewardCardCatalog BuildSimShopCatalog(RunState run, GameDataLoadResult data, OfficialProductCatalog official)
        {
            if (run.OfficialCatalog != null) return run.OfficialCatalog.RewardCards;
            var cat = new RewardCardCatalog();
            foreach (var id in data.Cards.Ids)
            {
                var def = data.Cards.Get(id);
                if (def == null || def.Type == CardType.Curse) continue;
                var scope = def.Class == "NEU" ? RewardCardScope.CommonObtainable : RewardCardScope.ClassObtainable;
                if (scope == RewardCardScope.CommonObtainable)
                    cat.Add(new RewardCardDefinition(def.Id, "COM", RewardCardScope.CommonObtainable));
            }
            return cat;
        }

        public static RunState PlayShop(SimOptions options, GameDataLoadResult data, SaveFileStore store, IBattlePolicy policy, RunState run, out string status, out string reason)
        {
            status = null;
            reason = null;
            EnsureOfficialMap(run);
            var relics = run.OfficialCatalog != null ? run.OfficialCatalog.Relics : RelicCatalog.CreateOfficial();
            var shopCards = BuildSimShopCatalog(run, data, run.OfficialCatalog);
            var shopCardDefs = run.OfficialCatalog != null ? run.OfficialCatalog.Cards : data.Cards;
            string nodeId = run.CurrentNodeId;
            if (!OfficialShopFlow.TryEnterOrGetVisit(run, run.RunId, nodeId, shopCards, relics, out var visit, out _))
            {
                status = "Stopped";
                reason = "UnsupportedNode:Shop";
                return run;
            }
            if (policy != null && policy.Name != "nec-bot")
            {
                var banned = new HashSet<string>(StringComparer.Ordinal);
                for (int step = 0; step < 8; step++)
                {
                    var offer = ChooseOffer(policy, run, shopCardDefs, data, visit.Offers, banned);
                    if (offer != null)
                    {
                        if (!OfficialShopFlow.TryBuyOffer(run, run.RunId, nodeId, visit.VisitId, visit.Generation, offer.OfferId, relics, out _, out _))
                            banned.Add(offer.OfferId);
                        else
                            banned.Clear();
                        continue;
                    }
                    if (OfficialRelicEffects.ShopSealMakesRefreshFree(run) && visit.Offers.Any(o => !o.Sold))
                    {
                        if (OfficialShopFlow.TryRefresh(run, run.RunId, nodeId, visit.VisitId, visit.Generation, shopCards, relics, out _, out _))
                        {
                            banned.Clear();
                            continue;
                        }
                    }
                    int remove = ChooseRemoval(run, data, visit);
                    if (remove >= 0 && OfficialShopFlow.TryRemoveCard(run, run.RunId, nodeId, visit.VisitId, remove, out _, out _))
                        continue;
                    break;
                }
            }
            if (!OfficialShopFlow.TryLeaveShop(run, run.RunId, nodeId, visit.VisitId, out _)
                || !RunProgression.TryCompleteNode(run, run.RunId, nodeId, out _))
            {
                status = "Error";
                reason = "SaveFailed";
                return run;
            }
            if (!store.SaveRun(RunSave.Capture(run, RunSavePhase.Map)))
            {
                status = "Error";
                reason = "SaveFailed";
                return run;
            }
            if (options != null && options.Verbose) Console.WriteLine("  shop leave next=" + run.CurrentNodeId);
            return run;
        }

        public static RunState PlayEvent(SimOptions options, GameDataLoadResult data, SaveFileStore store, IBattlePolicy policy, RunState run, out bool forcedBattle, out string status, out string reason)
        {
            status = null;
            reason = null;
            forcedBattle = false;
            EnsureOfficialMap(run);
            string nodeId = run.CurrentNodeId;
            var entered = OfficialEventFlow.Enter(run, data, run.RunId, nodeId);
            if (!entered.Ok)
            {
                status = "Stopped";
                reason = "InvalidChoice";
                return run;
            }

            int safeOption = SafeLeaveOption(run, data, nodeId);
            int option = EventOption(policy, entered.EventId, run, data);
            var req = BuildEventRequest(run, data, nodeId, entered, policy, option);
            var res = OfficialEventFlow.Select(run, data, req);
            if (!res.Ok && option != safeOption)
            {
                option = safeOption;
                res = OfficialEventFlow.Select(run, data, new OfficialEventRequest { RunId = run.RunId, NodeId = nodeId, Option = safeOption });
            }
            if (res.Ok && res.NeedsLethalConfirm)
            {
                OfficialEventFlow.Select(run, data, new OfficialEventRequest { RunId = run.RunId, NodeId = nodeId, Cancel = true });
                option = safeOption;
                res = OfficialEventFlow.Select(run, data, new OfficialEventRequest { RunId = run.RunId, NodeId = nodeId, Option = safeOption });
            }
            if (res.Ok && res.NeedsCardChoice)
            {
                int cardIdx = 0;
                if (res.CardChoices != null && res.CardChoices.Count > 0 && policy != null)
                {
                    var deck = run.Deck.Select(c => c.CardId).ToList();
                    cardIdx = policy.ChooseRewardCard(data.Cards, run.StartClass, deck, res.CardChoices.ToArray());
                    if (cardIdx < 0 || cardIdx >= res.CardChoices.Count) cardIdx = 0;
                }
                res = OfficialEventFlow.Select(run, data, new OfficialEventRequest { RunId = run.RunId, NodeId = nodeId, Option = option, CardIndex = cardIdx });
            }
            if (res.Ok && res.NeedsIntermediateChoice)
            {
                int choice = run.CurrentHp < run.MaxHp ? 1 : 2;
                res = OfficialEventFlow.Select(run, data, new OfficialEventRequest { RunId = run.RunId, NodeId = nodeId, Option = option, IntermediateChoice = choice });
            }
            if (!res.Ok)
            {
                status = "Stopped";
                reason = "InvalidChoice";
                return run;
            }
            if (run.Outcome != RunOutcome.InProgress)
            {
                if (!SaveTerminalEvent(store, run))
                {
                    status = "Error";
                    reason = "SaveFailed";
                    return run;
                }
                status = "Defeat";
                reason = run.CurrentHp <= 0 ? "HPDepleted" : "RulesDefeat";
                if (options != null && options.Verbose) Console.WriteLine("  event defeat option=" + option + " hp=" + run.CurrentHp);
                return run;
            }
            if (res.NeedsSpecialBattle)
            {
                forcedBattle = true;
                if (options != null && options.Verbose) Console.WriteLine("  forced battle");
                return run;
            }
            if (!RunProgression.TryCompleteNode(run, run.RunId, nodeId, out _)
                || !store.SaveRun(RunSave.Capture(run, RunSavePhase.Map)))
            {
                status = "Error";
                reason = "SaveFailed";
                return run;
            }
            if (options != null && options.Verbose) Console.WriteLine("  event option=" + option + " next=" + run.CurrentNodeId);
            return run;
        }

        private static OfficialEventRequest BuildEventRequest(RunState run, GameDataLoadResult data, string nodeId, OfficialEventResult entered, IBattlePolicy policy, int option)
        {
            var req = new OfficialEventRequest { RunId = run.RunId, NodeId = nodeId, Option = option };
            if ((entered.EventId == "EVT_BLOOD_ALTAR" || entered.EventId == "EVT_FORGOTTEN_SHRINE") && option == 2)
            {
                int removeId = SacrificeInstance(run.Deck, data.Cards, run.StartClass);
                if (removeId >= 0) req.RemoveInstanceId = removeId;
            }
            return req;
        }

        static bool SaveTerminalEvent(SaveFileStore store, RunState run)
        {
            try
            {
                var settlement = MetaProgression.CreateSettlement(run, MetaSaveDTO.New());
                return store.SaveRun(RunSave.CaptureSettlement(run, settlement));
            }
            catch (InvalidOperationException)
            {
                return false;
            }
            catch (FormatException)
            {
                return false;
            }
        }

        public static RunState PlayRest(SaveFileStore store, GameDataLoadResult data, IBattlePolicy policy, RunState run, out string status, out string reason)
        {
            status = null;
            reason = null;
            EnsureOfficialMap(run);
            string nodeId = run.CurrentNodeId;
            if (!OfficialRestFlow.TryEnterOrGetSession(run, run.RunId, nodeId, out var session, out _))
            {
                status = "Stopped";
                reason = "InvalidChoice";
                return run;
            }
            var healPreview = OfficialRestFlow.PreviewHeal(run);
            bool acted = false;
            if (healPreview.CanHeal)
                acted = OfficialRestFlow.TryHeal(run, run.RunId, nodeId, session.SessionId, out _, out _);
            if (!acted && OfficialRestFlow.PurifiableDebuffs(run).Count > 0)
            {
                var debuff = OfficialRestFlow.PurifiableDebuffs(run)[0];
                acted = OfficialRestFlow.TryPurifyFloorDebuff(run, run.RunId, nodeId, session.SessionId, debuff.InstanceSequence, out _, out _);
            }
            if (!acted && session.BuffCandidates.Count > 0)
                acted = OfficialRestFlow.TryAcquireBuff(run, run.RunId, nodeId, session.SessionId, session.BuffCandidates[0].Id, out _, out _);

            if (!acted || !RunProgression.TryCompleteNode(run, run.RunId, nodeId, out _)
                || !store.SaveRun(RunSave.Capture(run, RunSavePhase.Map)))
            {
                status = "Error";
                reason = "SaveFailed";
                return run;
            }
            return run;
        }

        private static int SafeLeaveOption(RunState run, GameDataLoadResult data, string nodeId)
        {
            var opts = OfficialEventFlow.Options(run, data, run.RunId, nodeId);
            for (int i = opts.Count - 1; i >= 0; i--)
            {
                if (opts[i].Enabled) return opts[i].Option;
            }
            return 3;
        }

        public static int EventOption(IBattlePolicy policy, string eventId, RunState run, GameDataLoadResult data)
        {
            EnsureOfficialMap(run);
            if (policy == null || policy.Name == "nec-bot") return 3;
            var opts = OfficialEventFlow.Options(run, data, run.RunId, run.CurrentNodeId);
            int safe = SafeLeaveOption(run, data, run.CurrentNodeId);
            bool first = opts.Count >= 1 ? opts[0].Enabled : true;
            bool second = opts.Count >= 2 ? opts[1].Enabled : true;
            if (policy.Name == "random")
            {
                var enabled = opts.Where(o => o.Enabled).Select(o => o.Option).ToList();
                if (enabled.Count == 0) enabled.Add(safe);
                return enabled[Mix(run.NodeSeed, run.Floor, run.Node, enabled.Count)];
            }
            bool hurt = run.MaxHp > 0 && run.CurrentHp * 100 / run.MaxHp < 70;
            bool necro = policy.Name == "nec-v1";
            switch (eventId)
            {
                case "EVT_SOUL_PRISON":
                    if (hurt && second) return 2;
                    if (!hurt && first) return 1;
                    return safe;
                case "EVT_GRAVE_WHISPER":
                    return hurt && second ? 2 : safe;
                case "EVT_WANDER_MERCHANT":
                    if (first && run.Gold >= 8) return 1;
                    if (second && run.CurrentHp > 20) return 2;
                    return safe;
                case "EVT_CURSED_CHEST":
                    return second ? 2 : safe;
                case "EVT_FORGOTTEN_SHRINE":
                    if (first && (hurt || !necro)) return 1;
                    if (necro && second) return 2;
                    return first ? 1 : safe;
                case "EVT_BLOOD_ALTAR":
                    if (necro && second) return 2;
                    if (first && run.CurrentHp > 40) return 1;
                    return safe;
                default:
                    return safe;
            }
        }

        public static int SacrificeInstance(IEnumerable<RunCard> cards, CardCatalog catalog, string classId)
        {
            RunCard best = null;
            int bestScore = int.MinValue;
            if (cards == null) return -1;
            foreach (var card in cards)
            {
                var def = catalog == null ? null : catalog.Get(card.CardId);
                int score = 0;
                if (def != null && def.Type == CardType.Curse) score += 1000;
                if (def != null && def.Class != classId) score += 100;
                if (def != null) score -= def.Level * 10;
                score = score * 10000 - card.InstanceId;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = card;
                }
            }
            return best == null ? -1 : best.InstanceId;
        }

        static OfficialShopOffer ChooseOffer(IBattlePolicy policy, RunState run, CardCatalog officialCards, GameDataLoadResult data, IReadOnlyList<OfficialShopOffer> offers, HashSet<string> banned)
        {
            var affordable = new List<OfficialShopOffer>();
            foreach (var offer in offers)
            {
                if (offer.Sold || banned.Contains(offer.OfferId) || run.Gold < offer.Price) continue;
                if (!CanTake(run, officialCards, data, offer)) continue;
                affordable.Add(offer);
            }
            if (affordable.Count == 0) return null;
            if (policy.Name == "random")
            {
                affordable.Sort((a, b) => a.Slot.CompareTo(b.Slot));
                return affordable[Mix(run.NodeSeed, run.Floor, run.Node, affordable.Count)];
            }
            OfficialShopOffer best = null;
            int bestScore = int.MinValue;
            foreach (var offer in affordable)
            {
                int score = OfferScore(run, officialCards, data, offer);
                if (best == null || score > bestScore || (score == bestScore && offer.Slot < best.Slot))
                {
                    best = offer;
                    bestScore = score;
                }
            }
            return best;
        }

        static bool CanTake(RunState run, CardCatalog officialCards, GameDataLoadResult data, OfficialShopOffer offer)
        {
            if (offer.Kind == OfficialShopItemKind.Relic) return !run.Relics.Contains(offer.DefinitionId);
            if (offer.Kind == OfficialShopItemKind.NodeBuff) return true;
            var def = officialCards?.Get(offer.DefinitionId) ?? data.Cards.Get(offer.DefinitionId);
            return def != null && def.Type != CardType.Curse;
        }

        static int OfferScore(RunState run, CardCatalog officialCards, GameDataLoadResult data, OfficialShopOffer offer)
        {
            if (offer.Kind == OfficialShopItemKind.Card)
            {
                var def = officialCards?.Get(offer.DefinitionId) ?? data.Cards.Get(offer.DefinitionId);
                int score = 100 + (def.Class == run.StartClass ? 80 : 0) + def.Level * 5 + def.Atk;
                if (!run.Deck.Any(c => c.CardId == offer.DefinitionId)) score += 20;
                return score;
            }
            if (offer.Kind == OfficialShopItemKind.Relic) return run.Relics.Contains(offer.DefinitionId) ? int.MinValue : 90;
            return 70;
        }

        static int ChooseRemoval(RunState run, GameDataLoadResult data, OfficialShopVisit visit)
        {
            if (visit.RemovalUsed || run.Deck.Count <= 1 || run.Gold < OfficialShopPrices.CardRemoval) return -1;
            RunCard best = null;
            foreach (var card in run.Deck)
            {
                var def = data.Cards.Get(card.CardId);
                if (def == null || def.Type != CardType.Curse) continue;
                if (best == null || card.InstanceId < best.InstanceId) best = card;
            }
            return best == null ? -1 : best.InstanceId;
        }

        static int Mix(long seed, int a, int b, int count)
        {
            if (count <= 1) return 0;
            unchecked
            {
                ulong x = (ulong)seed;
                x ^= (ulong)(uint)a * 0x9E3779B97F4A7C15UL;
                x ^= (ulong)(uint)b * 0xBF58476D1CE4E5B9UL;
                x += 0x9E3779B97F4A7C15UL;
                ulong z = x;
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                z ^= z >> 31;
                return (int)(z % (uint)count);
            }
        }
    }
}
