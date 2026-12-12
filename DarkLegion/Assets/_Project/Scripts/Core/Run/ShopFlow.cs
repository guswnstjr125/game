using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace DarkLegion.Core
{
    public enum ShopItemKind { Card, Relic, Consumable }

    public sealed class ShopOffer
    {
        public int Slot { get; }
        public ShopItemKind Kind { get; }
        public string Id { get; }
        public int Price { get; }
        public bool Sold { get; }

        internal ShopOffer(int slot, ShopItemKind kind, string id, int price, bool sold)
        {
            Slot = slot;
            Kind = kind;
            Id = id;
            Price = price;
            Sold = sold;
        }
    }

    public sealed class ShopCatalog
    {
        internal readonly Dictionary<string, int> Prices = new Dictionary<string, int>();
        internal readonly Dictionary<string, (string effect, int value)> Consumables =
            new Dictionary<string, (string effect, int value)>();
        internal readonly Dictionary<string, int> CurseRemovalPrices = new Dictionary<string, int>();
        internal readonly HashSet<string> Relics = new HashSet<string>();

        internal void Load(GameData data, List<string> errors)
        {
            foreach (var row in data.Rows("Shop_Prices"))
            {
                string id = row.Str("Item_ID");
                int price = row.Int("Price", -1);
                if (id.Length == 0 || price < 0 || !Prices.TryAdd(id, price))
                    errors.Add($"Shop_Prices: invalid or duplicate price {id}");
            }
            foreach (var row in data.Rows("Consumables"))
            {
                string id = row.Str("CON_ID");
                string effect = row.Str("Effect");
                int value = row.Int("Value");
                if (id.Length == 0 || row.Str("UseTiming") != "Map"
                    || (effect != "HealPlayer" && effect != "RemoveCurseCard")
                    || (effect == "HealPlayer" ? value <= 0 : value != 1)
                    || !Prices.TryGetValue("SHOP_CONSUMABLE", out int price) || price != row.Int("Price", -1)
                    || !Consumables.TryAdd(id, (effect, value)))
                    errors.Add($"Consumables: invalid or duplicate item {id}");
            }
            foreach (var row in data.Rows("Curse_Cards").Where(r => r.Bool("Removable")))
            {
                string cost = row.Str("Remove_Cost");
                if (cost.EndsWith("G", StringComparison.Ordinal)) cost = cost.Substring(0, cost.Length - 1);
                string id = row.Str("Curse_ID");
                if (!int.TryParse(cost, NumberStyles.None, CultureInfo.InvariantCulture, out int price)
                    || !CurseRemovalPrices.TryAdd(id, price))
                    errors.Add($"Curse_Cards: invalid or duplicate removal price {id}");
            }
            foreach (var row in data.Rows("Relics_MVP")) Relics.Add(row.Str("Relic_ID"));
        }
    }

    /// <summary>D-34, D-62 and 24 section 3. Mutations are committed through SaveFileStore.</summary>
    public static class ShopFlow
    {
        internal const int CardSlots = 5;
        internal const int RelicSlot = 5;
        internal const int ConsumableSlot = 6;
        internal const int SlotCount = 7;
        internal const int InventoryLimit = 3;
        internal const int RemovalLimit = 2;

        private static bool IsShopNode(RunState run) =>
            run != null
            && run.Outcome == RunOutcome.InProgress
            && run.CurrentHp > 0
            && !run.IsNodeCompleted(run.CurrentNodeId)
            && !run.HasConfirmedNodeEffect(run.CurrentNodeId)
            && !run.TryGetOfficialShopVisit(run.CurrentNodeId, out _)
            && RunMap.KindOf(run.Floor, run.Node, run.Stage1Build) == NodeKind.Shop;

        private static bool IsOpen(RunState run) =>
            IsShopNode(run) && run.Shop?.NodeId == run.CurrentNodeId && run.Shop.StockIds.Count == SlotCount;

        internal static bool Enter(RunState run, GameDataLoadResult data)
        {
            if (!IsShopNode(run) || run.Shop != null || data.Shop.Consumables.Count == 0) return false;
            var rng = new BattleRandom(run.NodeSeed);
            var stock = DrawCards(run, data, rng, CardSlots, Array.Empty<string>());
            while (stock.Count < CardSlots) stock.Add("");

            stock.Add(PickRelic(run, data, rng));
            if (run.Map != null)
            {
                // RP-06-F83: 공식 5층 맵 런은 소비형 아이템 제외
                stock.Add("");
            }
            else
            {
                var consumables = data.Shop.Consumables.Keys.OrderBy(id => id, StringComparer.Ordinal).ToArray();
                stock.Add(consumables[rng.Next(0, consumables.Length)]);
            }
            run.Shop = new ShopVisitDTO { NodeId = run.CurrentNodeId, StockIds = stock };
            return true;
        }

        private static bool IsSellableRelic(GameDataLoadResult data, string id) =>
            !ClassSelectionFlow.IsBossRelic(id) && data.Shop.Relics.Contains(id);

        private static string PickRelic(RunState run, GameDataLoadResult data, BattleRandom rng)
        {
            bool Eligible(string id) => IsSellableRelic(data, id) && !run.Relics.Contains(id);
            var candidates = data.Rewards.EliteRelicPool(run.Floor).Where(Eligible).Distinct().ToArray();
            if (candidates.Length == 0)
                candidates = data.Shop.Relics.Where(Eligible).OrderBy(id => id, StringComparer.Ordinal).ToArray();
            return candidates.Length == 0 ? "" : candidates[rng.Next(0, candidates.Length)];
        }

        public static IReadOnlyList<ShopOffer> Offers(RunState run, GameDataLoadResult data)
        {
            if (!IsOpen(run)) return Array.Empty<ShopOffer>();
            var offers = new List<ShopOffer>();
            for (int slot = 0; slot < SlotCount; slot++)
            {
                string id = run.Shop.StockIds[slot];
                bool sold = run.Shop.PurchasedSlots.Contains(slot);
                // 이전 저장의 구매 불가 유물만 같은 노드 시드로 대체한다.
                if (slot == RelicSlot && !sold && ClassSelectionFlow.IsBossRelic(id))
                    id = PickRelic(run, data, new BattleRandom(run.NodeSeed));
                if (id.Length == 0) continue;
                var kind = slot < CardSlots ? ShopItemKind.Card : slot == RelicSlot ? ShopItemKind.Relic : ShopItemKind.Consumable;
                string priceKey;
                if (kind == ShopItemKind.Card)
                {
                    var card = data.Cards.Get(id);
                    if (card == null || card.Type == CardType.Curse) continue;
                    priceKey = "SHOP_CARD_" + card.Rarity;
                }
                else if (kind == ShopItemKind.Relic)
                {
                    if (!IsSellableRelic(data, id)) continue;
                    priceKey = "SHOP_RELIC";
                }
                else
                {
                    if (run.Map != null || !data.Shop.Consumables.ContainsKey(id)) continue;
                    priceKey = "SHOP_CONSUMABLE";
                }
                if (data.Shop.Prices.TryGetValue(priceKey, out int price))
                    offers.Add(new ShopOffer(slot, kind, id, price, sold));
            }
            return offers;
        }

        internal static bool Buy(RunState run, GameDataLoadResult data, int slot)
        {
            var offer = Offers(run, data).FirstOrDefault(o => o.Slot == slot);
            if (offer == null || offer.Sold || run.Gold < offer.Price) return false;

            switch (offer.Kind)
            {
                case ShopItemKind.Card:
                    if (run.NextCardInstanceId == int.MaxValue ||
                        !CardPool.Candidates(data.Cards, run, NodeKind.Elite).Any(c => c.Id == offer.Id)) return false;
                    run.AddCard(offer.Id);
                    break;
                case ShopItemKind.Relic:
                    if (!RelicAcquisition.TryAcquireForProductPath(run, offer.Id, RelicAcquireChannel.Shop, $"Shop:{run.CurrentNodeId}:Slot{slot}:{offer.Id}", out _, out _))
                        return false;
                    run.Shop.StockIds[slot] = offer.Id;
                    break;
                case ShopItemKind.Consumable:
                    if (run.Map != null || run.Consumables.Count >= InventoryLimit) return false;
                    run.Consumables.Add(offer.Id);
                    break;
                default:
                    return false;
            }

            run.Gold -= offer.Price;
            run.Shop.PurchasedSlots.Add(slot);
            return true;
        }

        internal static bool Refresh(RunState run, GameDataLoadResult data)
        {
            if (!IsOpen(run) || run.Shop.RefreshCount == int.MaxValue) return false;
            var slots = Enumerable.Range(0, CardSlots).Where(i => !run.Shop.PurchasedSlots.Contains(i)).ToArray();
            if (slots.Length == 0 || !data.Shop.Prices.TryGetValue("SHOP_REFRESH", out int price)) return false;
            if (run.Map != null)
            {
                // 공식 5층 맵 런(RD-12 §6.3, RD-17 N08): 기본 무료·유료 갱신 우회 차단, RD17-N08 방문당 1회 무료만 허용
                if (!OfficialRelicEffects.ShopSealMakesRefreshFree(run)) return false;
                price = 0;
            }
            bool legacyFree = run.Map == null && run.Shop.RefreshCount == 0;
            if (legacyFree) price = 0;
            bool sealFree = !legacyFree && OfficialRelicEffects.ShopSealMakesRefreshFree(run);
            if (sealFree) price = 0;
            if (run.Gold < price) return false;

            var soldCards = run.Shop.PurchasedSlots.Where(i => i < CardSlots).Select(i => run.Shop.StockIds[i]).ToArray();
            int refreshCount = run.Shop.RefreshCount + 1;
            var rng = new BattleRandom(unchecked(run.NodeSeed * 31 + refreshCount));
            var cards = DrawCards(run, data, rng, slots.Length, soldCards);
            if (cards.Count == 0) return false;
            for (int i = 0; i < slots.Length; i++)
                run.Shop.StockIds[slots[i]] = i < cards.Count ? cards[i] : "";
            run.Shop.RefreshCount = refreshCount;
            run.Gold -= price;
            if (sealFree) OfficialRelicEffects.ConsumeShopSeal(run);
            return true;
        }

        internal static bool RemoveCard(RunState run, GameDataLoadResult data, int instanceId)
        {
            if (!IsOpen(run)) return false;
            if (run.Map != null)
            {
                // 공식 5층 맵 런: 방문당 제거 1회 한도 공유 및 마지막 카드 치명 확인 우회 차단
                if (run.HasUsedShopRemovalOnNode(run.CurrentNodeId) || run.Deck.Count <= 1) return false;
            }
            else if (run.ShopRemovalsUsed >= RemovalLimit)
            {
                return false;
            }
            var card = run.Deck.FirstOrDefault(c => c.InstanceId == instanceId);
            var definition = data.Cards.Get(card?.CardId);
            if (definition == null) return false;
            int price;
            if (definition.Type == CardType.Curse)
            {
                if (!data.Shop.CurseRemovalPrices.TryGetValue(card.CardId, out price)) return false;
            }
            else if (!data.Shop.Prices.TryGetValue("SHOP_REMOVE", out price)) return false;
            if (run.Gold < price) return false;

            run.RemoveCard(card);
            run.Gold -= price;
            run.ShopRemovalsUsed++;
            if (run.Map != null) run.MarkShopRemovalUsedOnNode(run.CurrentNodeId);
            return true;
        }

        internal static bool Leave(RunState run)
        {
            if (!IsOpen(run) || run.CurrentHp <= 0) return false;
            string shopNodeId = run.Shop.NodeId;
            RunProgression.RecordProductEffectConfirmation(run, shopNodeId, $"Shop:{shopNodeId}:Leave", "Shop");
            if (!RunProgression.TryCompleteNode(run, run.RunId, shopNodeId, out _)) return false;
            run.Shop = null;
            return true;
        }

        private static List<string> DrawCards(RunState run, GameDataLoadResult data, BattleRandom rng, int count, IEnumerable<string> excluded)
        {
            var candidates = CardPool.Candidates(data.Cards, run, NodeKind.Elite).Where(c => !excluded.Contains(c.Id)).ToList();
            return CardRewardRoller.Roll(rng, candidates, data.Rewards.Row(NodeKind.Elite, run.Floor), count, distinctAcrossRolls: true);
        }
    }

    /// <summary>D-62 consumables are used on the map before battle, then persisted with the run.</summary>
    internal static class ConsumableFlow
    {
        internal static bool Use(RunState run, GameDataLoadResult data, int slot, int? targetCard)
        {
            if (run == null || run.Map != null || run.Outcome != RunOutcome.InProgress || run.Shop != null || slot < 0 || slot >= run.Consumables.Count
                || !data.Shop.Consumables.TryGetValue(run.Consumables[slot], out var item)) return false;

            if (item.effect == "HealPlayer")
            {
                if (targetCard.HasValue) return false;
                run.CurrentHp += Math.Min(item.value, run.MaxHp - run.CurrentHp);
            }
            else if (item.effect == "RemoveCurseCard")
            {
                var curse = run.Deck.FirstOrDefault(c => c.InstanceId == targetCard);
                if (curse == null || !data.Shop.CurseRemovalPrices.ContainsKey(curse.CardId)) return false;
                run.RemoveCard(curse);
            }
            else return false;

            run.Consumables.RemoveAt(slot);
            return true;
        }
    }
}
