using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    /// <summary>
    /// 맵 노드의 코어 호출. nec-bot은 상점 무구매와 이벤트 3번을 유지한다.
    /// 성소는 무료 융합권만 주고 맵으로 돌아간다. 재료 융합은 다음 전투의 코어 융합이다.
    /// </summary>
    public static class MapActions
    {
        public static RunState PlayShop(SimOptions options, GameDataLoadResult data, SaveFileStore store, IBattlePolicy policy, RunState run, out string status, out string reason, List<TraceEntry> trace = null)
        {
            status = null;
            reason = null;
            int floor = run.Floor;
            int node = run.Node;
            string nodeId = run.CurrentNodeId;
            var before = store.LoadRun();
            if (!store.EnterShopAndPersist(before, data))
            {
                status = "Stopped";
                reason = "UnsupportedNode:Shop";
                trace?.Add(new TraceEntry { Kind = "error", Floor = floor, Node = node, NodeId = nodeId, Action = "shop_enter", Outcome = status, Reason = reason });
                return run;
            }
            if (policy != null && PolicyFactory.IsOfficial(policy.Name))
            {
                PlayOfficialShop(data, store, floor, node, nodeId, trace);
            }
            else if (policy != null && policy.Name != "nec-bot")
            {
                var banned = new HashSet<int>();
                bool refreshed = false;
                for (int step = 0; step < 8; step++)
                {
                    var open = store.RestoreRun(store.LoadRun());
                    var offers = ShopFlow.Offers(open, data);
                    int slot = ChooseOffer(policy, open, data, offers, banned);
                    if (slot >= 0)
                    {
                        var bought = offers.FirstOrDefault(o => o.Slot == slot);
                        if (!store.BuyShopItemAndPersist(store.LoadRun(), data, slot)) banned.Add(slot);
                        else
                        {
                            banned.Clear();
                            if (bought != null)
                                trace?.Add(new TraceEntry { Kind = "shop_buy", Floor = floor, Node = node, NodeId = nodeId, Action = "buy_" + bought.Kind.ToString().ToLowerInvariant(), CardId = bought.Kind == ShopItemKind.Card ? bought.Id : null, ResultId = bought.Id, Option = slot });
                        }
                        continue;
                    }
                    if (!refreshed && open.Shop != null && open.Shop.RefreshCount == 0 && HasUnsoldCard(open))
                    {
                        refreshed = true;
                        if (!store.RefreshShopAndPersist(store.LoadRun(), data)) break;
                        trace?.Add(new TraceEntry { Kind = "shop_refresh", Floor = floor, Node = node, NodeId = nodeId, Action = "refresh", Option = 1 });
                        continue;
                    }
                    int remove = ChooseRemoval(open, data);
                    if (remove >= 0)
                    {
                        var removedCard = open.Deck.FirstOrDefault(c => c.InstanceId == remove);
                        if (store.RemoveShopCardAndPersist(store.LoadRun(), data, remove))
                        {
                            trace?.Add(new TraceEntry { Kind = "shop_remove", Floor = floor, Node = node, NodeId = nodeId, Action = "remove_curse", CardId = removedCard?.CardId, InstanceId = remove });
                            continue;
                        }
                    }
                    break;
                }
            }
            var opened = store.LoadRun();
            if (!store.LeaveShopAndPersist(opened))
            {
                status = "Error";
                reason = "SaveFailed";
                trace?.Add(new TraceEntry { Kind = "error", Floor = floor, Node = node, NodeId = nodeId, Action = "shop_leave", Outcome = status, Reason = reason });
                return run;
            }
            trace?.Add(new TraceEntry { Kind = "shop_leave", Floor = floor, Node = node, NodeId = nodeId, Action = "leave" });
            run = store.RestoreRun(store.LoadRun());
            if (options != null && options.Verbose) Console.WriteLine("  shop leave next=" + run.CurrentNodeId);
            return run;
        }

        public static RunState UseMapConsumables(SaveFileStore store, GameDataLoadResult data, IBattlePolicy policy, RunState run, List<TraceEntry> trace = null)
        {
            if (policy == null || policy.Name == "nec-bot" || run == null || run.Shop != null || run.Consumables.Count == 0) return run;
            for (int guard = 0; guard < 3; guard++)
            {
                int slot = ConsumableSlot(run, data);
                if (slot < 0) return run;
                int? target = null;
                string itemId = run.Consumables[slot];
                if (data.Shop.Consumables.TryGetValue(itemId, out var item) && item.effect == "RemoveCurseCard")
                {
                    var curse = run.Deck.FirstOrDefault(c => data.Shop.CurseRemovalPrices.ContainsKey(c.CardId));
                    if (curse == null) return run;
                    target = curse.InstanceId;
                }
                if (!store.SaveRun(RunSave.Capture(run, RunSavePhase.Map))) return run;
                if (!store.UseConsumableAndPersist(store.LoadRun(), data, slot, target)) return run;
                trace?.Add(new TraceEntry { Kind = "consumable", Floor = run.Floor, Node = run.Node, NodeId = run.CurrentNodeId, Action = "use_consumable", ResultId = itemId, InstanceId = target, Option = slot });
                run = store.RestoreRun(store.LoadRun());
            }
            return run;
        }

        public static RunState PlayEvent(SimOptions options, GameDataLoadResult data, SaveFileStore store, IBattlePolicy policy, RunState run, RunMapSession map, out bool forcedBattle, out string status, out string reason, List<TraceEntry> trace = null)
        {
            status = null;
            reason = null;
            forcedBattle = false;
            int floor = run.Floor;
            int node = run.Node;
            string nodeId = run.CurrentNodeId;
            var screen = map.EnterEvent(_ => { });
            if (!store.SaveRun(RunSave.CaptureEventPending(run, screen.CapturePending())))
            {
                status = "Error";
                reason = "SaveFailed";
                trace?.Add(new TraceEntry { Kind = "error", Floor = floor, Node = node, NodeId = nodeId, Action = "event_save", ResultId = screen.EventId, Outcome = status, Reason = reason });
                return run;
            }
            int option = EventOption(policy, screen.EventId, run, data);
            if (!screen.IsEnabled(option)) option = 3;
            if (!screen.Choose(option) && option != 3) option = screen.Choose(3) ? 3 : option;
            string pickedCard = null;
            string pickedRelic = null;
            int? pickedInstance = null;
            if (screen.Phase == EventScreenPhase.Picking)
            {
                if (!PickEvent(screen, policy, run, data, out pickedCard, out pickedRelic, out pickedInstance) || !screen.Confirm())
                {
                    if (screen.Phase == EventScreenPhase.Picking) screen.Back();
                    if (screen.Phase != EventScreenPhase.Choosing || !screen.Choose(3))
                    {
                        status = "Stopped";
                        reason = "InvalidChoice";
                        trace?.Add(new TraceEntry { Kind = "error", Floor = floor, Node = node, NodeId = nodeId, Action = "event_pick", ResultId = screen.EventId, Option = option, Outcome = status, Reason = reason });
                        return store.RestoreRun(store.LoadRun());
                    }
                    option = 3;
                    pickedCard = null;
                    pickedRelic = null;
                    pickedInstance = null;
                }
            }
            if (screen.Phase != EventScreenPhase.Result || screen.Result == null)
            {
                status = "Stopped";
                reason = "InvalidChoice";
                trace?.Add(new TraceEntry { Kind = "error", Floor = floor, Node = node, NodeId = nodeId, Action = "event_result", ResultId = screen.EventId, Option = option, Outcome = status, Reason = reason });
                return store.RestoreRun(store.LoadRun());
            }
            trace?.Add(new TraceEntry
            {
                Kind = "event",
                Floor = floor,
                Node = node,
                NodeId = nodeId,
                Action = screen.Result.ForcedBattle ? "event_forced_battle" : "event_choose",
                CardId = pickedCard,
                InstanceId = pickedInstance,
                ResultId = screen.EventId + (pickedRelic == null ? "" : ":" + pickedRelic),
                Option = screen.Result.Option,
                Outcome = run.Outcome.ToString()
            });
            if (run.Outcome != RunOutcome.InProgress)
            {
                if (!SaveTerminalEvent(store, run))
                {
                    status = "Error";
                    reason = "SaveFailed";
                    trace?.Add(new TraceEntry { Kind = "error", Floor = floor, Node = node, NodeId = nodeId, Action = "event_terminal_save", ResultId = screen.EventId, Outcome = status, Reason = reason });
                    return run;
                }
                status = "Defeat";
                reason = run.CurrentHp <= 0 ? "HPDepleted" : "RulesDefeat";
                if (options.Verbose) Console.WriteLine("  event defeat option=" + screen.Result.Option + " hp=" + run.CurrentHp);
                return run;
            }
            if (screen.Result.ForcedBattle)
            {
                if (!store.SaveEventResult(run, screen.CapturePending()) || !store.ContinueEventAndPersist(store.LoadRun()))
                {
                    status = "Error";
                    reason = "SaveFailed";
                    trace?.Add(new TraceEntry { Kind = "error", Floor = floor, Node = node, NodeId = nodeId, Action = "event_continue_save", ResultId = screen.EventId, Outcome = status, Reason = reason });
                    return run;
                }
                run = store.RestoreRun(store.LoadRun());
                run = UseMapConsumables(store, data, policy, run, trace);
                forcedBattle = true;
                if (options.Verbose) Console.WriteLine("  forced battle");
                return run;
            }
            if (!store.SaveEventResult(run, screen.CapturePending()) || !store.ContinueEventAndPersist(store.LoadRun()))
            {
                status = "Error";
                reason = "SaveFailed";
                trace?.Add(new TraceEntry { Kind = "error", Floor = floor, Node = node, NodeId = nodeId, Action = "event_continue_save", ResultId = screen.EventId, Outcome = status, Reason = reason });
                return run;
            }
            run = store.RestoreRun(store.LoadRun());
            if (options.Verbose) Console.WriteLine("  event option=" + screen.Result.Option + " next=" + run.CurrentNodeId);
            return run;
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

        public static RunState PlayRest(SaveFileStore store, GameDataLoadResult data, IBattlePolicy policy, RunState run, RunMapSession map, out string status, out string reason, List<TraceEntry> trace = null)
        {
            status = null;
            reason = null;
            int floor = run.Floor;
            int node = run.Node;
            string nodeId = run.CurrentNodeId;
            var screen = map.EnterRest();
            var options = screen.Capture();
            bool official = policy != null && PolicyFactory.IsOfficial(policy.Name);
            bool nec = policy == null || policy.Name == "nec-bot";
            int officialRestThreshold = policy?.Name == PolicyFactory.OfficialPolicyV3
                || policy?.Name == PolicyFactory.OfficialPolicyV4 ? 70 : 30;
            bool hurt = official
                ? run.MaxHp > 0 && (long)run.CurrentHp * 100L < (long)run.MaxHp * officialRestThreshold
                : run.MaxHp > 0 && run.CurrentHp * 100 / run.MaxHp < 70;
            bool ok;
            RestScreenResult restResult = null;
            if ((nec || hurt) && options.CanHeal)
            {
                ok = screen.ChooseHeal() && screen.Confirm();
                restResult = screen.Result;
            }
            else if (options.CanUpgrade)
            {
                ok = screen.ChooseUpgrade();
                var candidates = ok ? screen.Capture().UpgradeCandidates : null;
                int instance = nec || candidates == null || candidates.Length == 0
                    ? (candidates != null && candidates.Length > 0 ? candidates[0].InstanceId : -1)
                    : official
                        ? OfficialUpgradeInstance(candidates, run.StartClass, data)
                        : UpgradeInstance(candidates, run.StartClass, data);
                ok = ok && instance >= 0 && screen.SelectUpgrade(instance) && screen.Confirm();
                restResult = screen.Result;
            }
            else if (options.CanHeal)
            {
                ok = screen.ChooseHeal() && screen.Confirm();
                restResult = screen.Result;
            }
            else if (options.ContinueOnly)
            {
                var standalone = new RestScreenSession(run, data);
                ok = standalone.Continue();
                restResult = standalone.Result;
            }
            else ok = false;
            if (!ok || restResult == null)
            {
                status = "Stopped";
                reason = "InvalidChoice";
                trace?.Add(new TraceEntry { Kind = "error", Floor = floor, Node = node, NodeId = nodeId, Action = "rest", Outcome = status, Reason = reason });
                return run;
            }
            trace?.Add(new TraceEntry
            {
                Kind = "rest",
                Floor = floor,
                Node = node,
                NodeId = nodeId,
                Action = restResult.Healed ? "heal" : restResult.Upgraded ? "upgrade" : "continue",
                CardId = restResult.Upgraded ? restResult.UpgradedCardId : null,
                InstanceId = restResult.Upgraded ? restResult.UpgradedInstanceId : (int?)null
            });
            if (!store.SaveRestResult(run, restResult) || !store.ContinueRestAndPersist(store.LoadRun()))
            {
                status = "Error";
                reason = "SaveFailed";
                trace?.Add(new TraceEntry { Kind = "error", Floor = floor, Node = node, NodeId = nodeId, Action = "rest_save", Outcome = status, Reason = reason });
                return run;
            }
            return store.RestoreRun(store.LoadRun());
        }

        public static int EventOption(IBattlePolicy policy, string eventId, RunState run, GameDataLoadResult data)
        {
            if (policy == null || policy.Name == "nec-bot") return 3;
            if (PolicyFactory.IsOfficial(policy.Name))
                return OfficialEventOption(eventId, run, data);
            bool first = EventFlow.IsEnabled(run, data, eventId, 1);
            bool second = EventFlow.IsEnabled(run, data, eventId, 2);
            if (policy.Name == "random")
            {
                var enabled = new List<int>();
                if (first) enabled.Add(1);
                if (second) enabled.Add(2);
                enabled.Add(3);
                return enabled[Mix(run.NodeSeed, run.Floor, run.Node, enabled.Count)];
            }
            bool hurt = run.MaxHp > 0 && run.CurrentHp * 100 / run.MaxHp < 70;
            bool necro = policy.Name == "nec-v1";
            switch (eventId)
            {
                case "EVT_SOUL_PRISON":
                    if (hurt && second) return 2;
                    if (!hurt && first) return 1;
                    return 3;
                case "EVT_GRAVE_WHISPER":
                    return hurt && second ? 2 : 3;
                case "EVT_WANDER_MERCHANT":
                    if (first && run.Gold >= 8) return 1;
                    if (second && run.CurrentHp > 20) return 2;
                    return 3;
                case "EVT_CURSED_CHEST":
                    return second ? 2 : 3;
                case "EVT_FORGOTTEN_SHRINE":
                    if (first && (hurt || !necro)) return 1;
                    if (necro && second) return 2;
                    return first ? 1 : 3;
                case "EVT_BLOOD_ALTAR":
                    if (necro && second) return 2;
                    if (first && run.CurrentHp > 40) return 1;
                    return 3;
                default:
                    return 3;
            }
        }

        static bool PickEvent(EventScreenSession screen, IBattlePolicy policy, RunState run, GameDataLoadResult data, out string pickedCard, out string pickedRelic, out int? pickedInstance)
        {
            pickedCard = null;
            pickedRelic = null;
            pickedInstance = null;
            var snap = screen.Capture();
            if (snap.NeedsCard && snap.CardChoices != null && snap.CardChoices.Length > 0)
            {
                var deck = run.Deck.Select(c => c.CardId).ToList();
                int index = policy.ChooseRewardCard(data.Cards, run.StartClass, deck, snap.CardChoices);
                if (index < 0 || index >= snap.CardChoices.Length) index = 0;
                if (!screen.SelectCard(index)) return false;
                pickedCard = snap.CardChoices[index];
            }
            snap = screen.Capture();
            if (snap.NeedsRelic && snap.RelicChoices != null && snap.RelicChoices.Length > 0)
            {
                int index = policy.ChooseRewardRelic(run.StartClass, run.Relics, snap.RelicChoices);
                if (index < 0 || index >= snap.RelicChoices.Length || !screen.SelectRelic(index)) return false;
                pickedRelic = snap.RelicChoices[index];
            }
            snap = screen.Capture();
            if (snap.NeedsSacrifice)
            {
                int instance = policy != null && PolicyFactory.IsOfficial(policy.Name)
                    ? OfficialSacrificeInstance(snap.SacrificeCandidates, data.Cards, run.StartClass)
                    : SacrificeInstance(snap.SacrificeCandidates, data.Cards, run.StartClass);
                if (instance < 0 || !screen.SelectSacrifice(instance)) return false;
                pickedInstance = instance;
            }
            snap = screen.Capture();
            if (snap.NeedsUpgrade)
            {
                int instance = policy != null && PolicyFactory.IsOfficial(policy.Name)
                    ? OfficialUpgradeInstance(snap.UpgradeCandidates, run.StartClass, data)
                    : UpgradeInstance(snap.UpgradeCandidates, run.StartClass, data);
                if (instance < 0 || !screen.SelectUpgrade(instance)) return false;
                pickedInstance = instance;
            }
            return true;
        }

        public static int OfficialEventOption(string eventId, RunState run, GameDataLoadResult data)
        {
            var enabled = new List<int>();
            for (int opt = 1; opt <= 3; opt++)
            {
                if (EventFlow.IsEnabled(run, data, eventId, opt)) enabled.Add(opt);
            }
            if (enabled.Count == 0) return 3;
            var safe = enabled.Where(opt => !CanEventOptionBeLethal(eventId, opt, run)).ToList();
            return safe.Count > 0 ? safe[0] : enabled[0];
        }

        internal static bool CanEventOptionBeLethal(string eventId, int option, RunState run)
        {
            if (run == null) return false;
            switch (eventId)
            {
                case "EVT_DARK_WAGER": return option == 1 && run.CurrentHp <= 12;
                case "EVT_BLOOD_ALTAR": return option == 1 && run.CurrentHp <= 20;
                case "EVT_WANDER_MERCHANT": return option == 2 && run.CurrentHp <= 4;
                case "EVT_DEVIL_PACT": return option == 1 && run.MaxHp <= 10;
                default: return false;
            }
        }

        public static int OfficialUpgradeInstance(RestCardView[] cards, string classId, GameDataLoadResult data)
        {
            if (cards == null || cards.Length == 0 || data == null) return -1;
            RestCardView best = null;
            foreach (var card in cards)
            {
                if (best == null || CompareOfficialUpgrade(card.CardId, card.InstanceId, best.CardId, best.InstanceId, classId, data.Cards) < 0)
                    best = card;
            }
            return best == null ? -1 : best.InstanceId;
        }

        static int OfficialUpgradeInstance(EventCardView[] cards, string classId, GameDataLoadResult data)
        {
            if (cards == null || cards.Length == 0 || data == null) return -1;
            var views = cards.Select(c => new RestCardView { InstanceId = c.InstanceId, CardId = c.CardId }).ToArray();
            return OfficialUpgradeInstance(views, classId, data);
        }

        static int CompareOfficialUpgrade(string aCardId, int aInstanceId, string bCardId, int bInstanceId, string classId, CardCatalog cards)
        {
            var aDef = cards == null ? null : cards.Get(aCardId);
            var bDef = cards == null ? null : cards.Get(bCardId);
            int classA = aDef != null && aDef.Class == classId ? 0 : 1;
            int classB = bDef != null && bDef.Class == classId ? 0 : 1;
            if (classA != classB) return classA.CompareTo(classB);
            return aInstanceId.CompareTo(bInstanceId);
        }

        static int OfficialSacrificeInstance(EventCardView[] cards, CardCatalog catalog, string classId)
        {
            if (cards == null || cards.Length == 0) return -1;
            EventCardView best = null;
            foreach (var card in cards)
            {
                if (best == null || CompareOfficialSacrifice(card, best, catalog, classId) < 0)
                    best = card;
            }
            return best == null ? -1 : best.InstanceId;
        }

        static int CompareOfficialSacrifice(EventCardView a, EventCardView b, CardCatalog catalog, string classId)
        {
            var aDef = catalog == null ? null : catalog.Get(a.CardId);
            var bDef = catalog == null ? null : catalog.Get(b.CardId);
            int curseA = aDef != null && aDef.Type == CardType.Curse ? 0 : 1;
            int curseB = bDef != null && bDef.Type == CardType.Curse ? 0 : 1;
            if (curseA != curseB) return curseA.CompareTo(curseB);
            int nonClassA = aDef != null && aDef.Class != classId ? 0 : 1;
            int nonClassB = bDef != null && bDef.Class != classId ? 0 : 1;
            if (nonClassA != nonClassB) return nonClassA.CompareTo(nonClassB);
            int levelA = aDef == null ? int.MaxValue : aDef.Level;
            int levelB = bDef == null ? int.MaxValue : bDef.Level;
            if (levelA != levelB) return levelA.CompareTo(levelB);
            return a.InstanceId.CompareTo(b.InstanceId);
        }

        internal static void PlayOfficialShop(GameDataLoadResult data, SaveFileStore store, int floor = 0, int node = 0, string nodeId = null, List<TraceEntry> trace = null)
        {
            var banned = new HashSet<int>();
            bool refreshed = false;
            for (int step = 0; step < 16; step++)
            {
                var open = store.RestoreRun(store.LoadRun());
                var offers = ShopFlow.Offers(open, data);

                // 1) 클래스 카드 구매 (낮은 슬롯 우선)
                int classCardSlot = ChooseOfficialShopCardSlot(open, data, offers, banned);
                if (classCardSlot >= 0)
                {
                    var bought = offers.FirstOrDefault(o => o.Slot == classCardSlot);
                    if (!store.BuyShopItemAndPersist(store.LoadRun(), data, classCardSlot)) banned.Add(classCardSlot);
                    else
                    {
                        banned.Clear();
                        if (bought != null)
                            trace?.Add(new TraceEntry { Kind = "shop_buy", Floor = floor, Node = node, NodeId = nodeId, Action = "buy_card", CardId = bought.Id, ResultId = bought.Id, Option = classCardSlot });
                    }
                    continue;
                }

                // 2) 진열에 클래스 카드가 없고 무료 새로고침(RefreshCount == 0)이 가능하면 1회 실행
                bool hasUnsoldClassCard = offers.Any(o => !o.Sold && !banned.Contains(o.Slot)
                    && o.Kind == ShopItemKind.Card && data.Cards.Get(o.Id)?.Class == open.StartClass);
                if (!hasUnsoldClassCard && !refreshed && open.Shop != null && open.Shop.RefreshCount == 0 && HasUnsoldCard(open))
                {
                    refreshed = true;
                    if (store.RefreshShopAndPersist(store.LoadRun(), data))
                    {
                        banned.Clear();
                        trace?.Add(new TraceEntry { Kind = "shop_refresh", Floor = floor, Node = node, NodeId = nodeId, Action = "refresh", Option = 1 });
                        continue;
                    }
                }

                // 3) 저주 제거 (최저가 → 최소 숫자 인스턴스 ID)
                int remove = ChooseRemoval(open, data);
                if (remove >= 0)
                {
                    var removedCard = open.Deck.FirstOrDefault(c => c.InstanceId == remove);
                    if (store.RemoveShopCardAndPersist(store.LoadRun(), data, remove))
                    {
                        trace?.Add(new TraceEntry { Kind = "shop_remove", Floor = floor, Node = node, NodeId = nodeId, Action = "remove_curse", CardId = removedCard?.CardId, InstanceId = remove });
                        continue;
                    }
                }

                // 4) 미보유 유물 구매 (낮은 슬롯 우선)
                int relicSlot = ChooseOfficialShopRelicSlot(open, offers, banned);
                if (relicSlot >= 0)
                {
                    var boughtRelic = offers.FirstOrDefault(o => o.Slot == relicSlot);
                    if (!store.BuyShopItemAndPersist(store.LoadRun(), data, relicSlot)) banned.Add(relicSlot);
                    else
                    {
                        banned.Clear();
                        if (boughtRelic != null)
                            trace?.Add(new TraceEntry { Kind = "shop_buy", Floor = floor, Node = node, NodeId = nodeId, Action = "buy_relic", ResultId = boughtRelic.Id, Option = relicSlot });
                    }
                    continue;
                }

                break;
            }
        }

        static int ChooseOfficialShopCardSlot(RunState run, GameDataLoadResult data, IReadOnlyList<ShopOffer> offers, HashSet<int> banned)
        {
            int bestSlot = -1;
            var elitePool = CardPool.Candidates(data.Cards, run, NodeKind.Elite);
            foreach (var offer in offers)
            {
                if (offer.Sold || banned.Contains(offer.Slot) || offer.Kind != ShopItemKind.Card) continue;
                if (run.Gold < offer.Price || !CanTake(run, data, offer)) continue;
                var def = data.Cards.Get(offer.Id);
                if (def == null || def.Class != run.StartClass) continue;
                if (!elitePool.Any(c => c.Id == offer.Id)) continue;
                if (bestSlot < 0 || offer.Slot < bestSlot) bestSlot = offer.Slot;
            }
            return bestSlot;
        }

        static int ChooseOfficialShopRelicSlot(RunState run, IReadOnlyList<ShopOffer> offers, HashSet<int> banned)
        {
            int bestSlot = -1;
            foreach (var offer in offers)
            {
                if (offer.Sold || banned.Contains(offer.Slot) || offer.Kind != ShopItemKind.Relic) continue;
                if (run.Gold < offer.Price || run.Relics.Contains(offer.Id)) continue;
                if (bestSlot < 0 || offer.Slot < bestSlot) bestSlot = offer.Slot;
            }
            return bestSlot;
        }

        public static int SacrificeInstance(EventCardView[] cards, CardCatalog catalog, string classId)
        {
            EventCardView best = null;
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

        public static int UpgradeInstance(RestCardView[] cards, string classId, GameDataLoadResult data)
        {
            if (cards == null || cards.Length == 0 || data == null) return -1;
            RestCardView best = null;
            int bestScore = int.MinValue;
            foreach (var card in cards)
            {
                var def = data.Cards.Get(card.CardId);
                int score = def != null && def.Class == classId ? 1000 : 0;
                if (def != null) score += def.Level * 10;
                score = score * 10000 - card.InstanceId;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = card;
                }
            }
            return best == null ? -1 : best.InstanceId;
        }

        static int UpgradeInstance(EventCardView[] cards, string classId, GameDataLoadResult data)
        {
            if (cards == null) return -1;
            var views = cards.Select(c => new RestCardView { InstanceId = c.InstanceId, CardId = c.CardId }).ToArray();
            return UpgradeInstance(views, classId, data);
        }

        static int ChooseOffer(IBattlePolicy policy, RunState run, GameDataLoadResult data, IReadOnlyList<ShopOffer> offers, HashSet<int> banned)
        {
            var affordable = new List<ShopOffer>();
            foreach (var offer in offers)
            {
                if (offer.Sold || banned.Contains(offer.Slot) || run.Gold < offer.Price) continue;
                if (!CanTake(run, data, offer)) continue;
                affordable.Add(offer);
            }
            if (affordable.Count == 0) return -1;
            if (policy.Name == "random")
            {
                affordable.Sort((a, b) => a.Slot.CompareTo(b.Slot));
                return affordable[Mix(run.NodeSeed, run.Floor, run.Shop.RefreshCount, affordable.Count)].Slot;
            }
            ShopOffer best = null;
            int bestScore = int.MinValue;
            foreach (var offer in affordable)
            {
                int score = OfferScore(run, data, offer);
                if (best == null || score > bestScore || (score == bestScore && offer.Slot < best.Slot))
                {
                    best = offer;
                    bestScore = score;
                }
            }
            return best == null ? -1 : best.Slot;
        }

        static bool CanTake(RunState run, GameDataLoadResult data, ShopOffer offer)
        {
            if (offer.Kind == ShopItemKind.Relic) return !run.Relics.Contains(offer.Id);
            if (offer.Kind == ShopItemKind.Consumable) return run.Consumables.Count < 3;
            var def = data.Cards.Get(offer.Id);
            return def != null && def.Type != CardType.Curse;
        }

        static int OfferScore(RunState run, GameDataLoadResult data, ShopOffer offer)
        {
            if (offer.Kind == ShopItemKind.Card)
            {
                var def = data.Cards.Get(offer.Id);
                int score = 100 + (def.Class == run.StartClass ? 80 : 0) + def.Level * 5 + def.Atk;
                if (!run.Deck.Any(c => c.CardId == offer.Id)) score += 20;
                return score;
            }
            if (offer.Kind == ShopItemKind.Relic) return run.Relics.Contains(offer.Id) ? int.MinValue : 90;
            if (offer.Id == "CON_HP_SMALL") return run.CurrentHp < run.MaxHp ? 70 : 10;
            if (offer.Id == "CON_PURIFY") return run.Deck.Any(c => data.Shop.CurseRemovalPrices.ContainsKey(c.CardId)) ? 75 : 5;
            return 40;
        }

        static int ChooseRemoval(RunState run, GameDataLoadResult data)
        {
            if (run.ShopRemovalsUsed >= 2) return -1;
            RunCard best = null;
            int bestPrice = int.MaxValue;
            foreach (var card in run.Deck)
            {
                if (!data.Shop.CurseRemovalPrices.TryGetValue(card.CardId, out int price)) continue;
                if (run.Gold < price) continue;
                if (best == null || price < bestPrice || (price == bestPrice && card.InstanceId < best.InstanceId))
                {
                    best = card;
                    bestPrice = price;
                }
            }
            return best == null ? -1 : best.InstanceId;
        }

        static bool HasUnsoldCard(RunState run)
        {
            for (int i = 0; i < 5 && i < run.Shop.StockIds.Count; i++)
            {
                if (!run.Shop.PurchasedSlots.Contains(i) && run.Shop.StockIds[i].Length > 0) return true;
            }
            return false;
        }

        static int ConsumableSlot(RunState run, GameDataLoadResult data)
        {
            bool hurt = run.MaxHp > 0 && run.CurrentHp * 100 / run.MaxHp < 70;
            for (int i = 0; i < run.Consumables.Count; i++)
            {
                if (!data.Shop.Consumables.TryGetValue(run.Consumables[i], out var item)) continue;
                if (item.effect == "HealPlayer" && hurt && run.CurrentHp < run.MaxHp) return i;
            }
            for (int i = 0; i < run.Consumables.Count; i++)
            {
                if (!data.Shop.Consumables.TryGetValue(run.Consumables[i], out var item)) continue;
                if (item.effect == "RemoveCurseCard" && run.Deck.Any(c => data.Shop.CurseRemovalPrices.ContainsKey(c.CardId))) return i;
            }
            return -1;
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
