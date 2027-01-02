using System;
using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>공식 MVP 상점 품목 종류 (`RD-12` §6.1, `RP-06-F83` 소비형 아이템 제외).</summary>
    public enum OfficialShopItemKind
    {
        Card = 0,
        Relic = 1,
        NodeBuff = 2
    }

    public enum OfficialShopStatus
    {
        Ok = 0,
        RunNotInProgress = 1,
        RunIdMismatch = 2,
        NodeIdMismatch = 3,
        InvalidNodeKind = 4,
        NodeAlreadyCompleted = 5,
        VisitNotFound = 6,
        VisitMismatch = 7,
        VisitAlreadyClosed = 8,
        StaleGeneration = 9,
        InvalidCatalogData = 10,
        InvalidOfferId = 11,
        OfferAlreadySold = 12,
        InsufficientGold = 13,
        RelicGrantFailed = 14,
        BuffGrantFailed = 15,
        DuplicateTransaction = 16,
        RefreshNotAllowed = 17,
        RefreshLimitReached = 18,
        NoUnsoldSlotsToRefresh = 19,
        NoRefreshCandidates = 20,
        RemovalLimitReached = 21,
        InvalidCardInstance = 22,
        NeedsLethalConfirmation = 23,
        StaleConfirmation = 24,
        Cancelled = 25,
        NoPendingConfirmation = 26
    }

    /// <summary>공식 MVP 상점 가격·슬롯 기준 (`RD-12` §5·§6.1~6.3, `RD-17` N08).</summary>
    public static class OfficialShopPrices
    {
        public const int Card = 35;
        public const int Relic = 60;
        public const int NodeBuff = 25;
        public const int CardRemoval = 30;
        public const int MaxRemovalsPerVisit = 2;
        public const int ShopSealRefresh = 0;
        public const int CardSlotCount = 3;
        public const int RelicSlotIndex = 3;
        public const int BuffSlotIndex = 4;
        public const int TotalSlotCount = 5;
    }

    /// <summary>방문·세대에 귀속되는 공식 상점 개별 상품 (`RD-12` §6.1).</summary>
    public sealed class OfficialShopOffer
    {
        public string OfferId { get; }
        public string VisitId { get; }
        public int Generation { get; }
        public int Slot { get; }
        public OfficialShopItemKind Kind { get; }
        public string DefinitionId { get; }
        public int Price { get; }
        public bool Sold { get; internal set; }

        internal OfficialShopOffer(string offerId, string visitId, int generation, int slot, OfficialShopItemKind kind, string definitionId, int price, bool sold = false)
        {
            OfferId = offerId;
            VisitId = visitId;
            Generation = generation;
            Slot = slot;
            Kind = kind;
            DefinitionId = definitionId;
            Price = price;
            Sold = sold;
        }
    }

    /// <summary>방문 단위로 고정되는 공식 상점 상태 (`RD-12` §6.1~6.4).</summary>
    public sealed class OfficialShopVisit
    {
        public string VisitId { get; }
        public string RunId { get; }
        public int Floor { get; }
        public string NodeId { get; }
        public int Generation { get; internal set; }
        public int RefreshCount { get; internal set; }
        public int RemovalCount { get; internal set; }
        public int RemovalsRemaining => Math.Max(0, OfficialShopPrices.MaxRemovalsPerVisit - RemovalCount);
        public bool RemovalUsed { get; internal set; }
        public bool Closed { get; internal set; }
        public RelicAcquireStatus RelicSlotStatus { get; internal set; }
        public IReadOnlyList<OfficialShopOffer> Offers => _offersView;
        public IReadOnlyCollection<string> PurchasedDefinitionIds => _purchasedIds;
        public bool HasPendingLethalRemoval => PendingRemovalGeneration > 0;
        public int PendingRemovalGeneration { get; internal set; }
        public int? PendingRemovalCardInstanceId { get; internal set; }
        public string PendingRemovalCardId { get; internal set; }

        internal readonly List<OfficialShopOffer> MutableOffers = new List<OfficialShopOffer>();
        private readonly IReadOnlyList<OfficialShopOffer> _offersView;
        internal readonly HashSet<string> _purchasedIds = new HashSet<string>(StringComparer.Ordinal);
        internal int NextBuffDurationSalt { get; set; }
        internal int NextConfirmationGeneration { get; set; } = 1;
        internal int SnapRemovalGold { get; set; }
        internal int SnapRemovalDeckCount { get; set; }
        internal string SnapRemovalDeckSignature { get; set; }

        internal OfficialShopVisit(string visitId, string runId, int floor, string nodeId)
        {
            VisitId = visitId;
            RunId = runId;
            Floor = floor;
            NodeId = nodeId;
            _offersView = MutableOffers.AsReadOnly();
        }

        internal void ClearPendingRemoval()
        {
            PendingRemovalGeneration = 0;
            PendingRemovalCardInstanceId = null;
            PendingRemovalCardId = null;
            SnapRemovalGold = 0;
            SnapRemovalDeckCount = 0;
            SnapRemovalDeckSignature = null;
        }
    }

    public sealed class OfficialShopBuyResult
    {
        public string TransactionKey { get; }
        public OfficialShopOffer Offer { get; }
        public int GoldSpent { get; }
        public RunCard AddedCard { get; }
        public RunRelicRecord AcquiredRelic { get; }
        public RunNodeBuff AcquiredNodeBuff { get; }

        internal OfficialShopBuyResult(string txKey, OfficialShopOffer offer, int goldSpent, RunCard card, RunRelicRecord relic, RunNodeBuff buff)
        {
            TransactionKey = txKey;
            Offer = offer;
            GoldSpent = goldSpent;
            AddedCard = card;
            AcquiredRelic = relic;
            AcquiredNodeBuff = buff;
        }
    }

    public sealed class OfficialShopRefreshResult
    {
        public string VisitId { get; }
        public int NewGeneration { get; }
        public int GoldSpent { get; }
        public bool UsedShopSeal { get; }
        public IReadOnlyList<int> RefreshedSlotIndices { get; }

        internal OfficialShopRefreshResult(string visitId, int newGen, int goldSpent, bool usedShopSeal, IReadOnlyList<int> slots)
        {
            VisitId = visitId;
            NewGeneration = newGen;
            GoldSpent = goldSpent;
            UsedShopSeal = usedShopSeal;
            RefreshedSlotIndices = slots;
        }
    }

    public sealed class OfficialShopRemoveResult
    {
        public string TransactionKey { get; }
        public string RemovedCardId { get; }
        public int RemovedInstanceId { get; }
        public int GoldSpent { get; }
        public bool NeedsLethalConfirmation { get; }
        public int ConfirmationGeneration { get; }
        public bool DefeatedByEmptyDeck { get; }

        internal OfficialShopRemoveResult(string txKey, string cardId, int instanceId, int goldSpent, bool needsLethal, int confirmGen, bool defeated)
        {
            TransactionKey = txKey;
            RemovedCardId = cardId;
            RemovedInstanceId = instanceId;
            GoldSpent = goldSpent;
            NeedsLethalConfirmation = needsLethal;
            ConfirmationGeneration = confirmGen;
            DefeatedByEmptyDeck = defeated;
        }
    }

    /// <summary>
    /// 공식 MVP 상점·경제·카드 제거 Core 계약 (`RD-12` §5·§6.1~6.4, `RD-17` N08, `RP-06-F83`).
    /// 유물은 `IMP-030B` <see cref="RelicAcquisition"/>을, 버프는 `IMP-026B` <see cref="RunPersistentEffects"/>를,
    /// 상점 인장 한도는 `IMP-077` <see cref="OfficialRelicEffects"/>를, 진행 ①/② 분리는 `IMP-029B` <see cref="RunProgression"/>을 재사용한다.
    /// </summary>
    public static class OfficialShopFlow
    {
        private static readonly IReadOnlyList<NodeBuffDefinition> OfficialBuffPool = Array.AsReadOnly(new[]
        {
            NodeBuffDefinition.OfficialAllyAtk,
            NodeBuffDefinition.OfficialFirstCrystal,
            NodeBuffDefinition.OfficialPlayerShield
        });

        public static string RemovalTransactionKey(string visitId, int removalIndex) =>
            removalIndex <= 1
                ? $"ShopRemove:{visitId}"
                : $"ShopRemove:{visitId}:{removalIndex}";

        public static bool CanRemoveCard(RunState run, OfficialShopVisit visit, string nodeId)
        {
            if (run == null || visit == null || visit.Closed || string.IsNullOrEmpty(nodeId)) return false;
            if (visit.RemovalUsed || visit.RemovalCount >= OfficialShopPrices.MaxRemovalsPerVisit || run.HasUsedShopRemovalOnNode(nodeId))
                return false;
            int nextIndex = visit.RemovalCount + 1;
            if (run.HasConfirmedShopTransaction(RemovalTransactionKey(visit.VisitId, nextIndex)))
                return false;
            return run.Gold >= OfficialShopPrices.CardRemoval && run.Deck.Count > 0;
        }

        /// <summary>공식 5층 확정 맵 기준 상점 노드(2~5층 `NodeKind.Shop`) 여부를 판정한다 (`RD-11`, `RD-12` §5·§6.1).</summary>
        public static bool IsOfficialShopNode(RunState run, string expectedNodeId)
        {
            if (run == null || run.Map == null || string.IsNullOrWhiteSpace(expectedNodeId)) return false;
            if (run.Floor < 2 || run.Floor > 5 || run.Node < 1 || run.Node > RunMap.NodesPerFloor) return false;
            if (!string.Equals(run.CurrentNodeId, expectedNodeId, StringComparison.Ordinal)) return false;
            return run.Map.KindAt(run.Floor, run.Node) == NodeKind.Shop;
        }

        /// <summary>
        /// 공식 상점에 합법 진입해 방문 세대 0 상품을 1회 고정하거나, 이미 열린 방문을 RNG 소비 0으로 재조회한다 (`RD-12` §6.1).
        /// </summary>
        public static bool TryEnterOrGetVisit(
            RunState run,
            string expectedRunId,
            string expectedNodeId,
            RewardCardCatalog cardCatalog,
            RelicCatalog relicCatalog,
            out OfficialShopVisit visit,
            out OfficialShopStatus status,
            IReadOnlyList<NodeBuffDefinition> buffPool = null)
        {
            visit = null;
            if (!ValidateNodeAccess(run, expectedRunId, expectedNodeId, out status))
                return false;

            if (run.TryGetOfficialShopVisit(expectedNodeId, out var existing))
            {
                if (existing.Closed || run.HasConfirmedNodeEffect(expectedNodeId))
                {
                    status = OfficialShopStatus.VisitAlreadyClosed;
                    return false;
                }
                visit = existing;
                status = OfficialShopStatus.Ok;
                return true;
            }

            if (run.HasConfirmedNodeEffect(expectedNodeId)
                || (run.Shop != null && string.Equals(run.Shop.NodeId, expectedNodeId, StringComparison.Ordinal)))
            {
                status = OfficialShopStatus.VisitAlreadyClosed;
                return false;
            }

            // 사전 카탈로그·유물 풀·버프 풀 검증 (데이터 오류 시 RNG 소비 0)
            if (!ValidateShopSources(run, cardCatalog, relicCatalog, buffPool, out var eligibleCards, out var effectiveRelics, out var relicCandidates, out var eligibleBuffs, out status))
                return false;

            var rng = run.EnsureRngStreams().Get(RngStreamKey.ForShop(run.Floor, run.StageIndex, refreshCount: 0));
            string visitId = $"ShopVisit:{run.RunId}:{expectedNodeId}";
            var created = new OfficialShopVisit(visitId, run.RunId, run.Floor, expectedNodeId)
            {
                Generation = 0,
                RelicSlotStatus = relicCandidates.Status
            };

            // 1) 카드 3슬롯 (획득 가능 공통, 중복 정의 제외, 실제 적격 수만 채움)
            int cardTake = Math.Min(OfficialShopPrices.CardSlotCount, eligibleCards.Length);
            var rolledCards = RollDistinctCards(eligibleCards, cardTake, rng);
            for (int slot = 0; slot < rolledCards.Length; slot++)
            {
                created.MutableOffers.Add(CreateOffer(visitId, 0, slot, OfficialShopItemKind.Card, rolledCards[slot], OfficialShopPrices.Card));
            }

            // 2) 유물 1슬롯 (미보유 일반 1개, 정상 고갈 시 빈 슬롯 유지)
            if (relicCandidates.Status == RelicAcquireStatus.Ok)
            {
                var relicRoll = RelicAcquisition.RollCandidate(run, effectiveRelics, RelicAcquireChannel.Shop, rng, floorOverride: run.Floor);
                created.RelicSlotStatus = relicRoll.Status;
                if (relicRoll.Status == RelicAcquireStatus.Ok && relicRoll.Selected != null)
                {
                    created.MutableOffers.Add(CreateOffer(visitId, 0, OfficialShopPrices.RelicSlotIndex, OfficialShopItemKind.Relic, relicRoll.Selected.Id, OfficialShopPrices.Relic));
                }
            }

            // 3) 버프 1슬롯 (POOL.NODE_BUFF 적격 정의 균등 1개, 상품에 정의 공개 U12-7)
            var pickedBuff = eligibleBuffs[rng.Next(0, eligibleBuffs.Length)];
            created.MutableOffers.Add(CreateOffer(visitId, 0, OfficialShopPrices.BuffSlotIndex, OfficialShopItemKind.NodeBuff, pickedBuff.Id, OfficialShopPrices.NodeBuff));

            run.RecordOfficialShopVisit(expectedNodeId, created);
            visit = created;
            status = OfficialShopStatus.Ok;
            return true;
        }

        /// <summary>
        /// 공식 상점 상품(카드 35G·유물 60G·버프 25G)을 원자적으로 구매한다 (`RD-12` §6.2).
        /// 실패 가능한 지급(유물·버프)을 골드 차감보다 먼저 실행·검증하며, 실패 시 골드·덱·유물·버프·상품·RNG를 일체 변경하지 않는다.
        /// </summary>
        public static bool TryBuyOffer(
            RunState run,
            string expectedRunId,
            string expectedNodeId,
            string expectedVisitId,
            int expectedGeneration,
            string offerId,
            RelicCatalog relicCatalog,
            out OfficialShopBuyResult result,
            out OfficialShopStatus status,
            BattleRandom buffDurationRngOverride = null)
        {
            result = null;
            if (!ValidateActiveVisit(run, expectedRunId, expectedNodeId, expectedVisitId, out var visit, out status))
                return false;
            if (expectedGeneration != visit.Generation)
            {
                status = OfficialShopStatus.StaleGeneration;
                return false;
            }
            if (string.IsNullOrWhiteSpace(offerId))
            {
                status = OfficialShopStatus.InvalidOfferId;
                return false;
            }

            var offer = visit.MutableOffers.FirstOrDefault(o => string.Equals(o.OfferId, offerId, StringComparison.Ordinal));
            if (offer == null)
            {
                status = OfficialShopStatus.InvalidOfferId;
                return false;
            }
            if (offer.Generation != visit.Generation)
            {
                status = OfficialShopStatus.StaleGeneration;
                return false;
            }
            if (offer.Sold)
            {
                status = OfficialShopStatus.OfferAlreadySold;
                return false;
            }

            string txKey = $"ShopBuy:{offer.OfferId}";
            if (run.HasConfirmedShopTransaction(txKey))
            {
                status = OfficialShopStatus.DuplicateTransaction;
                return false;
            }
            if (offer.Price < 0 || run.Gold < offer.Price)
            {
                status = OfficialShopStatus.InsufficientGold;
                return false;
            }

            RunCard addedCard = null;
            RunRelicRecord acquiredRelic = null;
            RunNodeBuff acquiredBuff = null;

            switch (offer.Kind)
            {
                case OfficialShopItemKind.Card:
                    if (offer.Price != OfficialShopPrices.Card
                        || string.IsNullOrWhiteSpace(offer.DefinitionId)
                        || OfficialTopCardIds.IsAnyOfficialTop(offer.DefinitionId)
                        || run.NextCardInstanceId == int.MaxValue)
                    {
                        status = OfficialShopStatus.InvalidOfferId;
                        return false;
                    }
                    addedCard = run.AddCard(offer.DefinitionId);
                    break;

                case OfficialShopItemKind.Relic:
                    if (offer.Price != OfficialShopPrices.Relic)
                    {
                        status = OfficialShopStatus.InvalidOfferId;
                        return false;
                    }
                    var effectiveRelics = relicCatalog ?? RelicAcquisition.OfficialCatalog;
                    string relicGrantKey = $"{txKey}:Relic";
                    if (!RelicAcquisition.CanGrant(run, effectiveRelics, offer.DefinitionId, RelicAcquireChannel.Shop, relicGrantKey, out _, floorOverride: run.Floor))
                    {
                        status = OfficialShopStatus.RelicGrantFailed;
                        return false;
                    }
                    if (!RelicAcquisition.TryGrant(run, effectiveRelics, offer.DefinitionId, RelicAcquireChannel.Shop, relicGrantKey, out acquiredRelic, out _, floorOverride: run.Floor))
                    {
                        status = OfficialShopStatus.RelicGrantFailed;
                        return false;
                    }
                    break;

                case OfficialShopItemKind.NodeBuff:
                    if (offer.Price != OfficialShopPrices.NodeBuff
                        || !NodeBuffDefinition.TryGetOfficial(offer.DefinitionId, out var buffDef)
                        || buffDef.Value <= 0)
                    {
                        status = OfficialShopStatus.BuffGrantFailed;
                        return false;
                    }
                    var buffKey = RngStreamKey.ForNodeBuff(run.Floor, run.StageIndex, visit.NextBuffDurationSalt);
                    var streams = run.EnsureRngStreams();
                    bool buffStreamExisted = buffDurationRngOverride == null && streams.HasStream(buffKey);
                    RngStreamState savedBuffStreamState = default;
                    if (buffStreamExisted) streams.TryCaptureState(buffKey, out savedBuffStreamState);
                    var buffRng = buffDurationRngOverride ?? streams.Get(buffKey);
                    if (!RunPersistentEffects.TryAcquireNodeBuff(run, offer.DefinitionId, buffRng, out acquiredBuff, out _, causeId: txKey))
                    {
                        if (buffDurationRngOverride == null)
                        {
                            if (buffStreamExisted) streams.RestoreStream(buffKey, savedBuffStreamState);
                            else streams.ResetStream(buffKey);
                        }
                        status = OfficialShopStatus.BuffGrantFailed;
                        return false;
                    }
                    visit.NextBuffDurationSalt++;
                    break;

                default:
                    status = OfficialShopStatus.InvalidOfferId;
                    return false;
            }

            // 지급 성공 이후 골드 차감·판매 표식·구매 정의·거래 완료 키 확정 (노드 완료② 미실행)
            run.Gold -= offer.Price;
            offer.Sold = true;
            visit._purchasedIds.Add(offer.DefinitionId);
            run.MarkShopTransactionConfirmed(txKey);
            visit.ClearPendingRemoval();

            result = new OfficialShopBuyResult(txKey, offer, offer.Price, addedCard, acquiredRelic, acquiredBuff);
            status = OfficialShopStatus.Ok;
            return true;
        }

        /// <summary>
        /// 공식 상점 상품 갱신 (`RD-12` §6.3, `RD-17` N08 상점 인장).
        /// 기본 갱신은 없으며 `RD17-N08` 보유 시 방문당 성공 1회·비용 0으로 미판매 슬롯만 다음 세대로 교체한다.
        /// 실패·미판매 0·후보 부족 시 혜택·세대·골드·RNG를 전혀 소비하지 않는다.
        /// </summary>
        public static bool TryRefresh(
            RunState run,
            string expectedRunId,
            string expectedNodeId,
            string expectedVisitId,
            int expectedGeneration,
            RewardCardCatalog cardCatalog,
            RelicCatalog relicCatalog,
            out OfficialShopRefreshResult result,
            out OfficialShopStatus status,
            IReadOnlyList<NodeBuffDefinition> buffPool = null)
        {
            result = null;
            if (!ValidateActiveVisit(run, expectedRunId, expectedNodeId, expectedVisitId, out var visit, out status))
                return false;
            if (expectedGeneration != visit.Generation)
            {
                status = OfficialShopStatus.StaleGeneration;
                return false;
            }

            // RD-12 §6.3 & RD-17 N08: 기본 갱신 없음, RD17-N08 상점 인장 보유 시 방문당 성공 1회 비용 0
            if (!run.HasRelic(RelicIds.NormalShopSeal))
            {
                status = OfficialShopStatus.RefreshNotAllowed;
                return false;
            }
            if (!OfficialRelicEffects.ShopSealMakesRefreshFree(run))
            {
                status = OfficialShopStatus.RefreshLimitReached;
                return false;
            }

            // 실제 존재하는 미판매 상품 슬롯만 갱신 대상 (판매 완료 슬롯은 복원 금지, 빈 슬롯을 미판매 상품으로 오인 금지)
            var unsoldCardSlots = visit.MutableOffers
                .Where(o => !o.Sold && o.Kind == OfficialShopItemKind.Card)
                .Select(o => o.Slot)
                .OrderBy(s => s)
                .ToList();
            bool refreshRelicSlot = visit.MutableOffers.Any(o => !o.Sold && o.Kind == OfficialShopItemKind.Relic);
            bool refreshBuffSlot = visit.MutableOffers.Any(o => !o.Sold && o.Kind == OfficialShopItemKind.NodeBuff);

            if (unsoldCardSlots.Count == 0 && !refreshRelicSlot && !refreshBuffSlot)
            {
                status = OfficialShopStatus.NoUnsoldSlotsToRefresh;
                return false;
            }

            // 카탈로그·유물 풀·버프 풀 사전 검증 (오류 시 혜택·세대·RNG 무소비)
            if (!ValidateShopSources(run, cardCatalog, relicCatalog, buffPool, out var baseCards, out var effectiveRelics, out var relicCandidates, out var baseBuffs, out status))
                return false;

            // U12-9: 이번 방문에서 구매한 정의는 다음 세대 후보에서 제외
            var nextCards = baseCards.Where(c => !visit._purchasedIds.Contains(c.Id)).ToArray();
            var nextBuffs = baseBuffs.Where(b => !visit._purchasedIds.Contains(b.Id)).ToArray();
            bool hasCardWork = unsoldCardSlots.Count > 0 && nextCards.Length > 0;
            bool hasRelicWork = refreshRelicSlot && relicCandidates.Status == RelicAcquireStatus.Ok;
            bool hasBuffWork = refreshBuffSlot && nextBuffs.Length > 0;

            if (!hasCardWork && !hasRelicWork && !hasBuffWork)
            {
                status = OfficialShopStatus.NoRefreshCandidates;
                return false;
            }

            int nextGeneration = checked(visit.Generation + 1);
            var rng = run.EnsureRngStreams().Get(RngStreamKey.ForShop(run.Floor, run.StageIndex, refreshCount: nextGeneration));

            var keptSoldOffers = visit.MutableOffers.Where(o => o.Sold).ToList();
            var newOffers = new List<OfficialShopOffer>(keptSoldOffers);
            var refreshedSlots = new List<int>();

            if (unsoldCardSlots.Count > 0)
            {
                int take = Math.Min(unsoldCardSlots.Count, nextCards.Length);
                var rolled = RollDistinctCards(nextCards, take, rng);
                for (int i = 0; i < rolled.Length; i++)
                {
                    int slot = unsoldCardSlots[i];
                    newOffers.Add(CreateOffer(visit.VisitId, nextGeneration, slot, OfficialShopItemKind.Card, rolled[i], OfficialShopPrices.Card));
                    refreshedSlots.Add(slot);
                }
            }

            if (refreshRelicSlot)
            {
                visit.RelicSlotStatus = relicCandidates.Status;
                if (relicCandidates.Status == RelicAcquireStatus.Ok)
                {
                    var relicRoll = RelicAcquisition.RollCandidate(run, effectiveRelics, RelicAcquireChannel.Shop, rng, floorOverride: run.Floor);
                    visit.RelicSlotStatus = relicRoll.Status;
                    if (relicRoll.Status == RelicAcquireStatus.Ok && relicRoll.Selected != null)
                    {
                        newOffers.Add(CreateOffer(visit.VisitId, nextGeneration, OfficialShopPrices.RelicSlotIndex, OfficialShopItemKind.Relic, relicRoll.Selected.Id, OfficialShopPrices.Relic));
                        refreshedSlots.Add(OfficialShopPrices.RelicSlotIndex);
                    }
                }
            }

            if (refreshBuffSlot && nextBuffs.Length > 0)
            {
                var pickedBuff = nextBuffs[rng.Next(0, nextBuffs.Length)];
                newOffers.Add(CreateOffer(visit.VisitId, nextGeneration, OfficialShopPrices.BuffSlotIndex, OfficialShopItemKind.NodeBuff, pickedBuff.Id, OfficialShopPrices.NodeBuff));
                refreshedSlots.Add(OfficialShopPrices.BuffSlotIndex);
            }

            visit.MutableOffers.Clear();
            visit.MutableOffers.AddRange(newOffers.OrderBy(o => o.Slot));
            visit.Generation = nextGeneration;
            visit.RefreshCount++;
            visit.ClearPendingRemoval();
            OfficialRelicEffects.ConsumeShopSeal(run);

            result = new OfficialShopRefreshResult(visit.VisitId, nextGeneration, OfficialShopPrices.ShopSealRefresh, usedShopSeal: true, Array.AsReadOnly(refreshedSlots.ToArray()));
            status = OfficialShopStatus.Ok;
            return true;
        }

        /// <summary>
        /// 상점 영구 카드 제거 (30G, 방문당 성공 2회; `RD-12` §6.2·§6.4).
        /// 마지막 영구 런 카드 제거는 2단계 확인(`NeedsLethalConfirmation` → 유효 `confirmationGeneration`)을 요구하며,
        /// 확정 직후 런 덱 0장이면 비용·제거를 보존한 채 즉시 공식 패배(`RunOutcome.Defeat`)를 확정한다.
        /// </summary>
        public static bool TryRemoveCard(
            RunState run,
            string expectedRunId,
            string expectedNodeId,
            string expectedVisitId,
            int cardInstanceId,
            out OfficialShopRemoveResult result,
            out OfficialShopStatus status,
            bool confirmLethalRemoval = false,
            int confirmationGeneration = 0,
            bool cancel = false)
        {
            result = null;
            if (!ValidateActiveVisit(run, expectedRunId, expectedNodeId, expectedVisitId, out var visit, out status))
                return false;

            if (cancel)
            {
                visit.ClearPendingRemoval();
                status = OfficialShopStatus.Cancelled;
                return false;
            }
            if (visit.RemovalUsed
                || visit.RemovalCount >= OfficialShopPrices.MaxRemovalsPerVisit
                || run.HasUsedShopRemovalOnNode(expectedNodeId))
            {
                status = OfficialShopStatus.RemovalLimitReached;
                return false;
            }

            int nextRemovalIndex = visit.RemovalCount + 1;
            string txKey = RemovalTransactionKey(visit.VisitId, nextRemovalIndex);
            if (run.HasConfirmedShopTransaction(txKey))
            {
                status = OfficialShopStatus.RemovalLimitReached;
                return false;
            }

            var targetCard = run.Deck.FirstOrDefault(c => c != null && c.InstanceId == cardInstanceId);
            if (targetCard == null)
            {
                status = OfficialShopStatus.InvalidCardInstance;
                return false;
            }
            if (run.Gold < OfficialShopPrices.CardRemoval)
            {
                status = OfficialShopStatus.InsufficientGold;
                return false;
            }

            bool isLethal = run.Deck.Count <= 1;
            bool hasConfirmAttempt = confirmLethalRemoval || confirmationGeneration != 0;
            string currentDeckSig = CaptureDeckSignature(run);

            if (hasConfirmAttempt)
            {
                // 치명적 제거 확인은 반드시 활성 대기(덱 1장 유지, 동일 세대·대상 InstanceId/CardId·골드·덱 구성)일 때만 허용.
                // 덱이 비치명 상태로 변경됐거나 세대·대상·구성이 불일치하거나 취소·거래 이후 재제출 시 일반 제거로 자동 전환하지 않고 거부한다.
                if (!isLethal
                    || !confirmLethalRemoval
                    || confirmationGeneration <= 0
                    || !visit.HasPendingLethalRemoval
                    || confirmationGeneration != visit.PendingRemovalGeneration
                    || visit.PendingRemovalCardInstanceId != targetCard.InstanceId
                    || !string.Equals(visit.PendingRemovalCardId, targetCard.CardId, StringComparison.Ordinal)
                    || visit.SnapRemovalGold != run.Gold
                    || visit.SnapRemovalDeckCount != run.Deck.Count
                    || !string.Equals(visit.SnapRemovalDeckSignature, currentDeckSig, StringComparison.Ordinal))
                {
                    status = OfficialShopStatus.StaleConfirmation;
                    return false;
                }
            }
            else if (isLethal)
            {
                int gen = checked(visit.NextConfirmationGeneration++);
                visit.PendingRemovalGeneration = gen;
                visit.PendingRemovalCardInstanceId = targetCard.InstanceId;
                visit.PendingRemovalCardId = targetCard.CardId;
                visit.SnapRemovalGold = run.Gold;
                visit.SnapRemovalDeckCount = run.Deck.Count;
                visit.SnapRemovalDeckSignature = currentDeckSig;
                result = new OfficialShopRemoveResult(null, targetCard.CardId, targetCard.InstanceId, 0, needsLethal: true, confirmGen: gen, defeated: false);
                status = OfficialShopStatus.NeedsLethalConfirmation;
                return false;
            }

            if (!run.RemoveCard(targetCard))
            {
                status = OfficialShopStatus.InvalidCardInstance;
                return false;
            }

            run.Gold -= OfficialShopPrices.CardRemoval;
            visit.RemovalCount = nextRemovalIndex;
            bool limitReached = visit.RemovalCount >= OfficialShopPrices.MaxRemovalsPerVisit;
            visit.RemovalUsed = limitReached;
            visit.ClearPendingRemoval();
            if (limitReached)
                run.MarkShopRemovalUsedOnNode(expectedNodeId);
            run.MarkShopTransactionConfirmed(txKey);

            bool defeated = run.Deck.Count == 0;
            if (defeated)
            {
                // RD-12 §6.4: 영구 제거 확정 직후 런 덱 0장이면 비용·제거를 보존하고 즉시 정상 패배 확정
                run.RecordEmptyDeckDefeat(txKey);
            }

            result = new OfficialShopRemoveResult(txKey, targetCard.CardId, targetCard.InstanceId, OfficialShopPrices.CardRemoval, needsLethal: false, confirmGen: 0, defeated: defeated);
            status = OfficialShopStatus.Ok;
            return true;
        }

        /// <summary>치명적 마지막 카드 제거 확인 대기를 취소한다. 상태·골드·덱·제거 횟수·RNG 변화 0.</summary>
        public static bool TryCancelPendingRemoval(
            RunState run,
            string expectedRunId,
            string expectedNodeId,
            string expectedVisitId,
            out OfficialShopStatus status)
        {
            if (!ValidateActiveVisit(run, expectedRunId, expectedNodeId, expectedVisitId, out var visit, out status))
                return false;
            if (!visit.HasPendingLethalRemoval)
            {
                status = OfficialShopStatus.NoPendingConfirmation;
                return false;
            }
            visit.ClearPendingRemoval();
            status = OfficialShopStatus.Cancelled;
            return true;
        }

        /// <summary>
        /// 상점 이용 종료(효과①)를 1회 확정한다 (`RD-12` §6.3, `RD-11` P03 ①).
        /// 구매 없이 떠나도 허용하며, 노드 완료②(`RunProgression.TryCompleteNode`)는 호출자가 별도 실행한다.
        /// </summary>
        public static bool TryLeaveShop(
            RunState run,
            string expectedRunId,
            string expectedNodeId,
            string expectedVisitId,
            out OfficialShopStatus status)
        {
            if (!ValidateActiveVisit(run, expectedRunId, expectedNodeId, expectedVisitId, out var visit, out status))
                return false;

            visit.ClearPendingRemoval();
            visit.Closed = true;
            string leaveKey = $"ShopLeave:{visit.VisitId}";
            RunProgression.RecordProductEffectConfirmation(run, expectedNodeId, leaveKey, "OfficialShopLeave");
            status = OfficialShopStatus.Ok;
            return true;
        }

        private static bool ValidateNodeAccess(RunState run, string expectedRunId, string expectedNodeId, out OfficialShopStatus status)
        {
            if (run == null || run.Outcome != RunOutcome.InProgress || run.CurrentHp <= 0)
            {
                status = OfficialShopStatus.RunNotInProgress;
                return false;
            }
            if (string.IsNullOrWhiteSpace(expectedRunId) || !string.Equals(run.RunId, expectedRunId, StringComparison.Ordinal))
            {
                status = OfficialShopStatus.RunIdMismatch;
                return false;
            }
            if (string.IsNullOrWhiteSpace(expectedNodeId))
            {
                status = OfficialShopStatus.NodeIdMismatch;
                return false;
            }
            if (run.IsNodeCompleted(expectedNodeId))
            {
                status = OfficialShopStatus.NodeAlreadyCompleted;
                return false;
            }
            if (!string.Equals(run.CurrentNodeId, expectedNodeId, StringComparison.Ordinal))
            {
                status = OfficialShopStatus.NodeIdMismatch;
                return false;
            }
            if (!IsOfficialShopNode(run, expectedNodeId))
            {
                status = OfficialShopStatus.InvalidNodeKind;
                return false;
            }
            status = OfficialShopStatus.Ok;
            return true;
        }

        private static bool ValidateActiveVisit(
            RunState run,
            string expectedRunId,
            string expectedNodeId,
            string expectedVisitId,
            out OfficialShopVisit visit,
            out OfficialShopStatus status)
        {
            visit = null;
            if (!ValidateNodeAccess(run, expectedRunId, expectedNodeId, out status))
                return false;
            if (!run.TryGetOfficialShopVisit(expectedNodeId, out var stored))
            {
                status = OfficialShopStatus.VisitNotFound;
                return false;
            }
            if (string.IsNullOrWhiteSpace(expectedVisitId) || !string.Equals(stored.VisitId, expectedVisitId, StringComparison.Ordinal))
            {
                status = OfficialShopStatus.VisitMismatch;
                return false;
            }
            if (stored.Closed
                || run.HasConfirmedNodeEffect(expectedNodeId)
                || (run.Shop != null && string.Equals(run.Shop.NodeId, expectedNodeId, StringComparison.Ordinal)))
            {
                status = OfficialShopStatus.VisitAlreadyClosed;
                return false;
            }
            visit = stored;
            status = OfficialShopStatus.Ok;
            return true;
        }

        private static bool ValidateShopSources(
            RunState run,
            RewardCardCatalog cardCatalog,
            RelicCatalog relicCatalog,
            IReadOnlyList<NodeBuffDefinition> buffPool,
            out RewardCardDefinition[] eligibleCards,
            out RelicCatalog effectiveRelics,
            out RelicCandidateResult relicCandidates,
            out NodeBuffDefinition[] eligibleBuffs,
            out OfficialShopStatus status)
        {
            eligibleCards = null;
            effectiveRelics = null;
            relicCandidates = null;
            eligibleBuffs = null;

            if (cardCatalog == null)
            {
                status = OfficialShopStatus.InvalidCatalogData;
                return false;
            }

            // RD-12 §6.1: 상점 카드 후보는 획득 가능 공통(CommonObtainable, COM) 전용. TOP·시작·생성·융합·진화·저주·클래스 전용 제외.
            eligibleCards = cardCatalog.All
                .Where(d => d.MinFloor <= run.Floor && run.Floor <= d.MaxFloor
                    && !OfficialTopCardIds.IsAnyOfficialTop(d.Id)
                    && string.Equals(d.OwnerClass, "COM", StringComparison.Ordinal)
                    && d.Scope == RewardCardScope.CommonObtainable)
                .OrderBy(d => d.Id, StringComparer.Ordinal)
                .ToArray();
            if (eligibleCards.Length == 0)
            {
                status = OfficialShopStatus.InvalidCatalogData;
                return false;
            }

            effectiveRelics = relicCatalog ?? RelicAcquisition.OfficialCatalog;
            relicCandidates = RelicAcquisition.GetCandidates(run, effectiveRelics, RelicAcquireChannel.Shop, floorOverride: run.Floor);
            if (relicCandidates.Status != RelicAcquireStatus.Ok
                && relicCandidates.Status != RelicAcquireStatus.PoolExhausted
                && relicCandidates.Status != RelicAcquireStatus.FloorIneligible)
            {
                status = OfficialShopStatus.InvalidCatalogData;
                return false;
            }

            var rawBuffs = buffPool ?? OfficialBuffPool;
            if (rawBuffs == null || rawBuffs.Count == 0)
            {
                status = OfficialShopStatus.InvalidCatalogData;
                return false;
            }
            var dedupBuffs = new Dictionary<string, NodeBuffDefinition>(StringComparer.Ordinal);
            foreach (var b in rawBuffs)
            {
                if (b == null || string.IsNullOrWhiteSpace(b.Id)
                    || !string.Equals(b.PoolId, NodeBuffIds.PoolId, StringComparison.Ordinal)
                    || !NodeBuffDefinition.TryGetOfficial(b.Id, out _))
                {
                    status = OfficialShopStatus.InvalidCatalogData;
                    return false;
                }
                if (!dedupBuffs.ContainsKey(b.Id)) dedupBuffs[b.Id] = b;
            }
            eligibleBuffs = dedupBuffs.Values.OrderBy(b => b.Id, StringComparer.Ordinal).ToArray();
            if (eligibleBuffs.Length == 0)
            {
                status = OfficialShopStatus.InvalidCatalogData;
                return false;
            }

            status = OfficialShopStatus.Ok;
            return true;
        }

        private static string CaptureDeckSignature(RunState run) =>
            string.Join(",", run.Deck.Where(c => c != null).OrderBy(c => c.InstanceId).Select(c => $"{c.InstanceId}:{c.CardId}"));

        private static OfficialShopOffer CreateOffer(string visitId, int generation, int slot, OfficialShopItemKind kind, string definitionId, int price)
        {
            string offerId = $"{visitId}:Gen{generation}:Slot{slot}:{kind}:{definitionId}";
            return new OfficialShopOffer(offerId, visitId, generation, slot, kind, definitionId, price);
        }

        private static string[] RollDistinctCards(IReadOnlyList<RewardCardDefinition> eligible, int count, BattleRandom rng)
        {
            if (count <= 0) return Array.Empty<string>();
            var remaining = new List<RewardCardDefinition>(eligible);
            var picked = new string[count];
            for (int slot = 0; slot < count; slot++)
            {
                int totalWeight = 0;
                for (int i = 0; i < remaining.Count; i++)
                    totalWeight = checked(totalWeight + remaining[i].Weight);

                int roll = rng.Next(0, totalWeight);
                int acc = 0;
                int chosenIndex = remaining.Count - 1;
                for (int i = 0; i < remaining.Count; i++)
                {
                    acc += remaining[i].Weight;
                    if (roll < acc)
                    {
                        chosenIndex = i;
                        break;
                    }
                }
                picked[slot] = remaining[chosenIndex].Id;
                remaining.RemoveAt(chosenIndex);
            }
            return picked;
        }
    }
}
