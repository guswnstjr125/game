using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>공식 유물의 한도 범위 (`RD-17` §3~§5, RD-20 §7).</summary>
    public enum RelicLimitScope
    {
        /// <summary>한도 표시가 없는 유물.</summary>
        None,
        Round,
        Battle,
        ShopVisit
    }

    /// <summary>유물 한 개의 발동 한도 표시 값. 공식 유물은 범위마다 1회다. 읽기만 한다.</summary>
    public sealed class RelicUseView
    {
        public string RelicId { get; private set; }
        public RelicLimitScope Scope { get; private set; }
        /// <summary>클래스 전용 고정 시작 유물인지 (`RD-17` §3.5, `RD-20` §10.5).</summary>
        public bool IsStarter { get; private set; }
        /// <summary>지금 범위에서 이미 발동했다. 범위 밖(전투 유물을 맵에서 볼 때)이면 false.</summary>
        public bool Used { get; private set; }

        internal static RelicUseView Of(RunState run, BattleContext battle, string relicId)
        {
            var view = new RelicUseView { RelicId = relicId, IsStarter = RelicIds.IsStarter(relicId) };
            if (!OfficialRelicEffects.IsOfficial(relicId)) return view;
            if (relicId == RelicIds.NormalShopSeal)
            {
                view.Scope = RelicLimitScope.ShopVisit;
                view.Used = run.ShopSealUsedNodeId == run.CurrentNodeId;
                return view;
            }
            view.Scope = relicId == RelicIds.NormalThornRing || relicId == RelicIds.NormalIronShard ? RelicLimitScope.Round : RelicLimitScope.Battle;
            view.Used = battle?.OfficialRelics != null && battle.OfficialRelics.IsUsed(relicId);
            return view;
        }
    }

    public enum ShopSlotState
    {
        OnSale,
        Sold,
        /// <summary>채울 후보가 없어 상품이 없는 칸. 판매 완료와 다르다.</summary>
        Empty
    }

    public sealed class ShopSlotView
    {
        public int Slot { get; internal set; }
        public OfficialShopItemKind Kind { get; internal set; }
        public ShopSlotState State { get; internal set; }
        public string OfferId { get; internal set; }
        public string DefinitionId { get; internal set; }
        public int Price { get; internal set; }
        /// <summary>노드 버프 상품의 수치. 다른 상품은 0.</summary>
        public int BuffValue { get; internal set; }
        public bool CanAfford { get; internal set; }
        public bool CanBuy => State == ShopSlotState.OnSale && CanAfford;
    }

    /// <summary>공식 상점 방문의 표시 값 (SCR-07). 거래 판정은 명령이 다시 한다.</summary>
    public sealed class RunShopView
    {
        public IReadOnlyList<ShopSlotView> Slots { get; private set; }
        public int RemovalPrice => OfficialShopPrices.CardRemoval;
        public int RemovalLimit => OfficialShopPrices.MaxRemovalsPerVisit;
        public int RemovalsUsedCount { get; private set; }
        public int RemovalsRemaining => System.Math.Max(0, RemovalLimit - RemovalsUsedCount);
        public bool RemovalUsed { get; private set; }
        public bool CanAffordRemoval { get; private set; }
        public bool CanRemove => !RemovalUsed && RemovalsRemaining > 0 && CanAffordRemoval;
        /// <summary>상점 인장이 있을 때만 새로고침을 보인다.</summary>
        public bool HasSeal { get; private set; }
        public bool RefreshUsed { get; private set; }
        public bool CanRefresh => HasSeal && !RefreshUsed && Slots.Any(s => s.State == ShopSlotState.OnSale);
        /// <summary>남은 골드로 살 수 있는 상품이 있다 (나가기 확인 조건).</summary>
        public bool CanStillBuy => Slots.Any(s => s.CanBuy);

        internal static RunShopView Of(RunState run, OfficialShopVisit visit) => new RunShopView
        {
            Slots = Enumerable.Range(0, OfficialShopPrices.TotalSlotCount).Select(slot => SlotOf(run, visit, slot)).ToList().AsReadOnly(),
            RemovalsUsedCount = visit.RemovalCount,
            RemovalUsed = visit.RemovalUsed || visit.RemovalCount >= OfficialShopPrices.MaxRemovalsPerVisit,
            CanAffordRemoval = run.Gold >= OfficialShopPrices.CardRemoval,
            HasSeal = run.HasRelic(RelicIds.NormalShopSeal),
            RefreshUsed = !OfficialRelicEffects.ShopSealMakesRefreshFree(run)
        };

        static ShopSlotView SlotOf(RunState run, OfficialShopVisit visit, int slot)
        {
            var kind = slot == OfficialShopPrices.RelicSlotIndex ? OfficialShopItemKind.Relic
                : slot == OfficialShopPrices.BuffSlotIndex ? OfficialShopItemKind.NodeBuff : OfficialShopItemKind.Card;
            var offer = visit.Offers.FirstOrDefault(o => o.Slot == slot);
            if (offer == null) return new ShopSlotView { Slot = slot, Kind = kind, State = ShopSlotState.Empty };
            return new ShopSlotView
            {
                Slot = slot,
                Kind = offer.Kind,
                State = offer.Sold ? ShopSlotState.Sold : ShopSlotState.OnSale,
                OfferId = offer.OfferId,
                DefinitionId = offer.DefinitionId,
                Price = offer.Price,
                BuffValue = offer.Kind == OfficialShopItemKind.NodeBuff ? NodeBuffDefinition.Official(offer.DefinitionId)?.Value ?? 0 : 0,
                CanAfford = run.Gold >= offer.Price
            };
        }
    }
}
