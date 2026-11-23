using System;
using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    public sealed class ShopOfferView
    {
        public int Slot;
        public ShopItemKind Kind;
        public string Id;
        public int Price;
        public bool Sold;
        public bool CanBuy;
        /// <summary>구매할 수 없는 이유. 살 수 있거나 이미 팔렸으면 빈 문자열.</summary>
        public string Reason = "";
    }

    public sealed class ShopRemovableCard
    {
        public int InstanceId;
        public string CardId;
        public bool IsCurse;
        /// <summary>제거 가격. 제거할 수 없는 저주는 -1.</summary>
        public int Price = -1;
        public bool CanRemove;
        public string Reason = "";
    }

    public sealed class ShopSnapshot
    {
        public int Gold;
        public int RemovalsLeft;
        public int RemovalLimit;
        public int RefreshPrice;
        public bool RefreshFree;
        public bool CanRefresh;
        public string RefreshReason = "";
        public int ConsumableCount;
        public int ConsumableLimit;
        public ShopOfferView[] Offers = new ShopOfferView[0];
        public ShopRemovableCard[] Deck = new ShopRemovableCard[0];
    }

    /// <summary>
    /// 상점 화면용 읽기 전용 스냅샷 (`37` §2.8, D-62). 구매·새로고침·제거·떠나기의 규칙은 <see cref="ShopFlow"/>가 가지고
    /// 있고, 저장은 <see cref="SaveFileStore"/>의 *AndPersist가 한다. 여기서는 화면에 보일 가격·가능 여부·이유만 모은다.
    /// </summary>
    public static class ShopScreenSession
    {
        public const string NotEnoughGold = "골드가 부족합니다.";

        public static bool IsOpen(RunState run, GameDataLoadResult data) => ShopFlow.Offers(run, data).Count > 0;

        public static ShopSnapshot Capture(RunState run, GameDataLoadResult data)
        {
            if (run == null) throw new ArgumentNullException(nameof(run));
            if (data == null) throw new ArgumentNullException(nameof(data));
            var snap = new ShopSnapshot
            {
                Gold = run.Gold,
                RemovalLimit = ShopFlow.RemovalLimit,
                RemovalsLeft = Math.Max(0, ShopFlow.RemovalLimit - run.ShopRemovalsUsed),
                ConsumableCount = run.Consumables.Count,
                ConsumableLimit = ShopFlow.InventoryLimit
            };

            var offers = new List<ShopOfferView>();
            foreach (var offer in ShopFlow.Offers(run, data))
            {
                var view = new ShopOfferView { Slot = offer.Slot, Kind = offer.Kind, Id = offer.Id, Price = offer.Price, Sold = offer.Sold };
                if (!offer.Sold)
                {
                    if (run.Gold < offer.Price) view.Reason = NotEnoughGold;
                    else if (offer.Kind == ShopItemKind.Consumable && run.Consumables.Count >= ShopFlow.InventoryLimit)
                        view.Reason = "소모품 칸이 가득 찼습니다. (" + run.Consumables.Count + "/" + ShopFlow.InventoryLimit + ")";
                    else if (offer.Kind == ShopItemKind.Relic && run.Relics.Contains(offer.Id)) view.Reason = "이미 가진 유물입니다.";
                    view.CanBuy = view.Reason.Length == 0;
                }
                offers.Add(view);
            }
            snap.Offers = offers.ToArray();

            snap.RefreshFree = run.Shop != null && run.Shop.RefreshCount == 0;
            data.Shop.Prices.TryGetValue("SHOP_REFRESH", out int refreshPrice);
            snap.RefreshPrice = snap.RefreshFree ? 0 : refreshPrice;
            bool anyCardLeft = snap.Offers.Any(o => o.Kind == ShopItemKind.Card && !o.Sold);
            if (!anyCardLeft) snap.RefreshReason = "바꿀 카드가 없습니다.";
            else if (run.Gold < snap.RefreshPrice) snap.RefreshReason = NotEnoughGold;
            snap.CanRefresh = snap.Offers.Length > 0 && snap.RefreshReason.Length == 0;

            data.Shop.Prices.TryGetValue("SHOP_REMOVE", out int removePrice);
            var deck = new List<ShopRemovableCard>();
            foreach (var card in run.Deck)
            {
                var definition = data.Cards.Get(card.CardId);
                if (definition == null) continue;
                var row = new ShopRemovableCard { InstanceId = card.InstanceId, CardId = card.CardId, IsCurse = definition.Type == CardType.Curse };
                if (row.IsCurse)
                {
                    if (data.Shop.CurseRemovalPrices.TryGetValue(card.CardId, out int cursePrice)) row.Price = cursePrice;
                    else row.Reason = "제거할 수 없는 저주입니다.";
                }
                else row.Price = removePrice;
                if (row.Price >= 0)
                {
                    if (snap.RemovalsLeft == 0) row.Reason = "이번 런의 제거 횟수를 모두 썼습니다.";
                    else if (run.Gold < row.Price) row.Reason = NotEnoughGold;
                }
                row.CanRemove = row.Reason.Length == 0 && snap.Offers.Length > 0;
                deck.Add(row);
            }
            snap.Deck = deck.OrderBy(c => c.IsCurse ? 1 : 0).ThenBy(c => c.CardId, StringComparer.Ordinal).ThenBy(c => c.InstanceId).ToArray();
            return snap;
        }
    }

    public sealed class ConsumableSlotView
    {
        public int Slot;
        public string Id;
        public string Effect;
        /// <summary>효과 수치 (회복량 등).</summary>
        public int Value;
        public bool Usable;
        /// <summary>카드 선택이 필요한 소모품 (정화의 물).</summary>
        public bool NeedsTarget;
        /// <summary>사용할 수 없는 이유, 또는 사용은 되지만 알려 둘 주의. 없으면 빈 문자열.</summary>
        public string Note = "";
        public int[] TargetInstanceIds = new int[0];
    }

    public sealed class ConsumableSnapshot
    {
        public const int Limit = 3;
        public int Count;
        public ConsumableSlotView[] Slots = new ConsumableSlotView[0];
    }

    /// <summary>맵 화면의 소모품 칸 (`37` §2.10, D-62). 사용 규칙은 Core의 ConsumableFlow이고 여기서는 읽기만 한다.</summary>
    public static class ConsumableScreen
    {
        public static ConsumableSnapshot Capture(RunState run, GameDataLoadResult data)
        {
            if (run == null) throw new ArgumentNullException(nameof(run));
            if (data == null) throw new ArgumentNullException(nameof(data));
            var snap = new ConsumableSnapshot { Count = run.Consumables.Count };
            string blocked = run.Outcome != RunOutcome.InProgress ? "런이 끝나 사용할 수 없습니다."
                : run.Shop != null ? "상점 안에서는 사용할 수 없습니다." : "";
            var slots = new List<ConsumableSlotView>();
            for (int i = 0; i < run.Consumables.Count; i++)
            {
                var view = new ConsumableSlotView { Slot = i, Id = run.Consumables[i] };
                if (!data.Shop.Consumables.TryGetValue(view.Id, out var item)) view.Note = "알 수 없는 소모품입니다.";
                else
                {
                    view.Effect = item.effect;
                    view.Value = item.value;
                    view.NeedsTarget = item.effect == "RemoveCurseCard";
                    if (view.NeedsTarget)
                        view.TargetInstanceIds = run.Deck.Where(c => data.Shop.CurseRemovalPrices.ContainsKey(c.CardId))
                            .Select(c => c.InstanceId).ToArray();
                    if (blocked.Length > 0) view.Note = blocked;
                    else if (view.NeedsTarget && view.TargetInstanceIds.Length == 0) view.Note = "제거할 수 있는 저주 카드가 없습니다.";
                    else
                    {
                        view.Usable = true;
                        if (item.effect == "HealPlayer" && run.CurrentHp >= run.MaxHp) view.Note = "HP가 가득 차 있어 회복되지 않습니다.";
                    }
                }
                slots.Add(view);
            }
            snap.Slots = slots.ToArray();
            return snap;
        }
    }
}
