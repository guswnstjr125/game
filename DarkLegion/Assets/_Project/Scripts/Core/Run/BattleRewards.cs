using System;
using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    public enum BattleRewardKind
    {
        Normal = 0,
        Elite = 1,
        Boss = 2
    }

    /// <summary>카드 획득 범위 분류 (`RD-07` Y06, `RD-12` R01·A-08·R03).</summary>
    public enum RewardCardScope
    {
        BasicStartMonster = 0,
        CommonStartCard = 1,
        ClassStartSkill = 2,
        ClassObtainable = 3,
        CommonObtainable = 4,
        TopMonster = 5,
        BattleGenerated = 6,
        FusionResult = 7,
        EvolutionResult = 8,
        Curse = 9
    }

    public enum BattleRewardStatus
    {
        Ok = 0,
        NoRewardFinalBoss = 1,
        RunNotInProgress = 2,
        RunIdMismatch = 3,
        NodeIdMismatch = 4,
        NodeAlreadyCompleted = 5,
        InvalidBattleOutcome = 6,
        InvalidFloor = 7,
        InsufficientCardCandidates = 8,
        InvalidCardChoice = 9,
        SkipNotAllowedForTop = 10,
        TopAlreadyClaimedInRun = 11,
        RewardAlreadyConfirmed = 12,
        RewardKeyMismatch = 13,
        RelicGrantFailed = 14,
        InvalidNodeKind = 15
    }

    /// <summary>공식 3층 보스 TOP 카드 정식 ID (`RD-18` 부록).</summary>
    public static class OfficialTopCardIds
    {
        public static readonly IReadOnlyList<string> Nec = Array.AsReadOnly(new[] { "RD15_C_NEC_TP01", "RD15_C_NEC_TP02", "RD15_C_NEC_TP03" });
        public static readonly IReadOnlyList<string> Ele = Array.AsReadOnly(new[] { "RD15_C_ELE_TP01", "RD15_C_ELE_TP02", "RD15_C_ELE_TP03" });
        public static readonly IReadOnlyList<string> Bea = Array.AsReadOnly(new[] { "RD15_C_BEA_TP01", "RD15_C_BEA_TP02", "RD15_C_BEA_TP03" });
        public static readonly IReadOnlyList<string> Hol = Array.AsReadOnly(new[] { "RD15_C_HOL_TP01", "RD15_C_HOL_TP02", "RD15_C_HOL_TP03" });
    }

    /// <summary>공식 전투 보상 경제·승리 회복 기준 (`RD-12` §2·§4 S02·§5).</summary>
    public static class BattleRewardEconomy
    {
        public const int VictoryHealRequestAmount = 3;
        public const int NormalBattlesPerFloor = 3;
        public const int EliteBattlesPerFloor = 1;

        private static readonly int[] NormalGoldByFloor = { 0, 8, 12, 16, 20, 24 };
        private static readonly int[] EliteGoldByFloor = { 0, 16, 24, 32, 40, 48 };

        /// <summary>전투 유형×층별 공식 골드 (`RD-12` §5: 일반 8/12/16/20/24, 정예 16/24/32/40/48, 보스 0).</summary>
        public static int GoldFor(BattleRewardKind kind, int floor)
        {
            if (floor < 1 || floor > 5) throw new ArgumentOutOfRangeException(nameof(floor), "floor must be 1..5");
            switch (kind)
            {
                case BattleRewardKind.Normal: return NormalGoldByFloor[floor];
                case BattleRewardKind.Elite: return EliteGoldByFloor[floor];
                case BattleRewardKind.Boss: return 0;
                default: throw new ArgumentOutOfRangeException(nameof(kind));
            }
        }

        /// <summary>층별 기본 전투 골드 공급 합계 (`RD-12` §5: F1 40 / F2 60 / F3 80 / F4 100 / F5 120, 총 400G).</summary>
        public static int FloorBaselineSupply(int floor) =>
            NormalBattlesPerFloor * GoldFor(BattleRewardKind.Normal, floor)
            + EliteBattlesPerFloor * GoldFor(BattleRewardKind.Elite, floor);

        /// <summary>전투 승리 회복 요청량 (`RD-12` S02: 일반·정예 3 HP, 보스 0 HP).</summary>
        public static int VictoryHealRequestFor(BattleRewardKind kind, int floor)
        {
            if (floor < 1 || floor > 5) throw new ArgumentOutOfRangeException(nameof(floor), "floor must be 1..5");
            return kind == BattleRewardKind.Normal || kind == BattleRewardKind.Elite ? VictoryHealRequestAmount : 0;
        }
    }

    /// <summary>보상 후보 카드 정적 정의 (`RD-07` Y06, `RD-12` R01·A-08·R03).</summary>
    public sealed class RewardCardDefinition
    {
        public string Id { get; }
        public string OwnerClass { get; }
        public RewardCardScope Scope { get; }
        public int Weight { get; }
        public int MinFloor { get; }
        public int MaxFloor { get; }

        public RewardCardDefinition(
            string id,
            string ownerClass,
            RewardCardScope scope,
            int weight = 1,
            int minFloor = 1,
            int maxFloor = 5)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("card id must not be empty", nameof(id));
            if (string.IsNullOrWhiteSpace(ownerClass)) throw new ArgumentException("owner class must not be empty", nameof(ownerClass));
            if (weight <= 0) throw new ArgumentOutOfRangeException(nameof(weight), "weight must be >= 1");
            if (minFloor < 1 || maxFloor < minFloor) throw new ArgumentOutOfRangeException(nameof(minFloor));
            Id = id;
            OwnerClass = ownerClass;
            Scope = scope;
            Weight = weight;
            MinFloor = minFloor;
            MaxFloor = maxFloor;
        }
    }

    /// <summary>공식 보상 카드 후보 카탈로그 (`RD-12` R01·A-08·R03).</summary>
    public sealed class RewardCardCatalog
    {
        private readonly Dictionary<string, RewardCardDefinition> _defs =
            new Dictionary<string, RewardCardDefinition>(StringComparer.Ordinal);

        public IReadOnlyList<RewardCardDefinition> All =>
            _defs.Values.OrderBy(d => d.Id, StringComparer.Ordinal).ToArray();

        public void Add(RewardCardDefinition definition)
        {
            if (definition == null) throw new ArgumentNullException(nameof(definition));
            if (_defs.ContainsKey(definition.Id))
                throw new InvalidOperationException($"duplicate reward card id: {definition.Id}");
            _defs[definition.Id] = definition;
        }

        /// <summary>
        /// 시작 클래스·전투 종류·층에 대한 공식 적격 카드 후보 목록을 정의 ID 오름차순(Ordinal)으로 반환한다 (`RD-12` R01·A-08·R03).
        /// </summary>
        public IReadOnlyList<RewardCardDefinition> EligibleFor(string startClass, BattleRewardKind kind, int floor)
        {
            if (string.IsNullOrWhiteSpace(startClass) || floor < 1 || floor > 5)
                return Array.Empty<RewardCardDefinition>();
            if (kind == BattleRewardKind.Boss && floor == 5)
                return Array.Empty<RewardCardDefinition>();

            return _defs.Values
                .Where(d => d.MinFloor <= floor && floor <= d.MaxFloor && MatchesPool(d, startClass, kind, floor))
                .OrderBy(d => d.Id, StringComparer.Ordinal)
                .ToArray();
        }

        private static bool MatchesPool(RewardCardDefinition d, string startClass, BattleRewardKind kind, int floor)
        {
            switch (kind)
            {
                case BattleRewardKind.Normal:
                case BattleRewardKind.Elite:
                    // RD-12 R01 & A-08: 시작 클래스의 획득 가능 전용 카드 + 전용 시작 스킬 예외. 시작 몬스터·공통·TOP·생성/융합/진화/저주 제외.
                    return string.Equals(d.OwnerClass, startClass, StringComparison.Ordinal)
                        && (d.Scope == RewardCardScope.ClassObtainable || d.Scope == RewardCardScope.ClassStartSkill);

                case BattleRewardKind.Boss:
                    if (floor == 3)
                    {
                        // RD-12 R03: 3층 보스는 해당 클래스 TOP 몬스터 풀 전용.
                        return string.Equals(d.OwnerClass, startClass, StringComparison.Ordinal)
                            && d.Scope == RewardCardScope.TopMonster;
                    }
                    // RD-12 §2 U12-1: 1·2·4층 보스는 획득 가능 공통 카드 풀 전용.
                    return string.Equals(d.OwnerClass, "COM", StringComparison.Ordinal)
                        && d.Scope == RewardCardScope.CommonObtainable;

                default:
                    return false;
            }
        }
    }

    /// <summary>전투 승리 회복 적용 결과 (`RD-12` S02, `RD-08` H2·H05).</summary>
    public sealed class VictoryHealRecord
    {
        public int Requested { get; }
        public int Actual { get; }
        public int Overheal { get; }

        public VictoryHealRecord(int requested, int actual, int overheal)
        {
            Requested = requested;
            Actual = actual;
            Overheal = overheal;
        }
    }

    /// <summary>생성 후 고정되는 공식 전투 보상 후보 및 확정 기록 (`RD-12` R02·R03·S01).</summary>
    public sealed class FixedBattleReward
    {
        public string RewardKey { get; }
        public string RunId { get; }
        public int Floor { get; }
        public string NodeId { get; }
        public BattleRewardKind Kind { get; }
        public bool IsTopReward { get; }
        public bool CanSkipCard => !IsTopReward;
        public int Gold { get; }
        public int VictoryHealRequested { get; }
        public IReadOnlyList<string> CardChoices { get; }
        public string RelicOfferId { get; }
        public RelicAcquireStatus RelicOfferStatus { get; }
        public RelicAcquireChannel? RelicChannel { get; }
        public bool Confirmed { get; internal set; }
        public string ClaimedCardId { get; internal set; }
        public int? ClaimedCardInstanceId { get; internal set; }
        public RunRelicRecord ClaimedRelicRecord { get; internal set; }
        public VictoryHealRecord VictoryHealApplied { get; internal set; }

        internal FixedBattleReward(
            string rewardKey,
            string runId,
            int floor,
            string nodeId,
            BattleRewardKind kind,
            bool isTopReward,
            int gold,
            int victoryHealRequested,
            IReadOnlyList<string> cardChoices,
            string relicOfferId,
            RelicAcquireStatus relicOfferStatus,
            RelicAcquireChannel? relicChannel)
        {
            RewardKey = rewardKey;
            RunId = runId;
            Floor = floor;
            NodeId = nodeId;
            Kind = kind;
            IsTopReward = isTopReward;
            Gold = gold;
            VictoryHealRequested = victoryHealRequested;
            CardChoices = cardChoices ?? Array.Empty<string>();
            RelicOfferId = relicOfferId;
            RelicOfferStatus = relicOfferStatus;
            RelicChannel = relicChannel;
        }
    }

    /// <summary>
    /// 공식 전투 보상(일반·정예·보스·TOP·골드·승리 회복·후보 고정·원자적 확정) Core 계약 (`RD-12` §§2~5).
    /// 유물 후보·지급은 `IMP-030B` <see cref="RelicAcquisition"/>을, 효과①·완료② 분리는 `IMP-029B` <see cref="RunProgression"/>을 재사용한다.
    /// </summary>
    public static class BattleRewards
    {
        public const int RequiredCardChoiceCount = 3;

        /// <summary>
        /// 정상 전투 승리의 고정 보상 후보를 1회 생성하고 런에 고정한다 (`RD-12` R02·R03·S01·J01).
        /// 이미 고정된 보상 재조회 시 추가 난수 소비 없이 기존 고정 후보를 그대로 반환한다.
        /// 5층 최종 보스 승리는 보상을 생성하지 않고 <see cref="BattleRewardStatus.NoRewardFinalBoss"/>를 반환한다.
        /// </summary>
        public static bool TryGenerateOrGet(
            RunState run,
            string expectedRunId,
            string expectedNodeId,
            BattleRewardKind kind,
            BattleOutcome battleOutcome,
            RewardCardCatalog cardCatalog,
            RelicCatalog relicCatalog,
            out FixedBattleReward offer,
            out BattleRewardStatus status,
            BattleRandom rngOverride = null)
        {
            offer = null;
            if (run == null || run.Outcome != RunOutcome.InProgress || run.CurrentHp <= 0)
            {
                status = BattleRewardStatus.RunNotInProgress;
                return false;
            }
            if (battleOutcome != BattleOutcome.Victory)
            {
                status = BattleRewardStatus.InvalidBattleOutcome;
                return false;
            }
            if (string.IsNullOrWhiteSpace(expectedRunId) || !string.Equals(run.RunId, expectedRunId, StringComparison.Ordinal))
            {
                status = BattleRewardStatus.RunIdMismatch;
                return false;
            }
            if (string.IsNullOrWhiteSpace(expectedNodeId))
            {
                status = BattleRewardStatus.NodeIdMismatch;
                return false;
            }
            if (run.IsNodeCompleted(expectedNodeId))
            {
                status = BattleRewardStatus.NodeAlreadyCompleted;
                return false;
            }
            if (!string.Equals(run.CurrentNodeId, expectedNodeId, StringComparison.Ordinal))
            {
                status = BattleRewardStatus.NodeIdMismatch;
                return false;
            }
            if (run.Floor < 1 || run.Floor > 5)
            {
                status = BattleRewardStatus.InvalidFloor;
                return false;
            }
            if (run.Map != null && !MatchesNodeKind(run, expectedNodeId, kind))
            {
                status = BattleRewardStatus.InvalidNodeKind;
                return false;
            }

            // 5층 최종 보스 승리: 추가 카드·유물·골드·승리 회복 없음 (RD-12 §2, RD-13)
            if (kind == BattleRewardKind.Boss && run.Floor == 5)
            {
                status = BattleRewardStatus.NoRewardFinalBoss;
                return false;
            }

            // 이미 고정된 후보가 있으면 재추첨·추가 난수 소비 없이 그대로 반환 (RD-12 R02·J01)
            if (run.TryGetFixedBattleReward(expectedNodeId, out var existing))
            {
                if (existing.Kind != kind)
                {
                    status = BattleRewardStatus.RewardKeyMismatch;
                    return false;
                }
                offer = existing;
                status = BattleRewardStatus.Ok;
                return true;
            }

            bool isTopReward = kind == BattleRewardKind.Boss && run.Floor == 3;
            if (isTopReward && run.HasClaimedTopReward)
            {
                status = BattleRewardStatus.TopAlreadyClaimedInRun;
                return false;
            }

            if (cardCatalog == null)
            {
                status = BattleRewardStatus.InsufficientCardCandidates;
                return false;
            }

            var eligibleCards = cardCatalog.EligibleFor(run.StartClass, kind, run.Floor);
            if (eligibleCards.Count < RequiredCardChoiceCount)
            {
                status = BattleRewardStatus.InsufficientCardCandidates;
                return false;
            }

            // 추첨 순서: 골드(확정표) -> 카드 3택1(비복원 가중치) -> 유물(정예 일반 1 / 1~4층 보스 1) (RD-12 S01 ④)
            var rng = rngOverride ?? new BattleRandom(Seeds.StreamSeed(run.RngSeed, RngStreamKind.Reward, run.Floor, run.StageIndex));
            int gold = BattleRewardEconomy.GoldFor(kind, run.Floor);
            int healReq = BattleRewardEconomy.VictoryHealRequestFor(kind, run.Floor);
            var rolledCards = RollDistinctCards(eligibleCards, RequiredCardChoiceCount, rng);

            string relicOfferId = null;
            var relicOfferStatus = RelicAcquireStatus.Ok;
            RelicAcquireChannel? relicChannel = null;
            if (kind == BattleRewardKind.Elite || kind == BattleRewardKind.Boss)
            {
                var channel = kind == BattleRewardKind.Boss ? RelicAcquireChannel.BossReward : RelicAcquireChannel.EliteReward;
                relicChannel = channel;
                var effectiveRelicCatalog = relicCatalog ?? RelicAcquisition.OfficialCatalog;
                var relicRoll = RelicAcquisition.RollCandidate(run, effectiveRelicCatalog, channel, rng, floorOverride: run.Floor);
                relicOfferStatus = relicRoll.Status;
                if (relicRoll.Status == RelicAcquireStatus.Ok && relicRoll.Selected != null)
                    relicOfferId = relicRoll.Selected.Id;
                // PoolExhausted / FloorIneligible: 유물 없음, 대체 골드 0, 임의 대체 없음 (RD-12 L02)
            }

            string rewardKey = $"BattleReward:{run.RunId}:{expectedNodeId}:{kind}";
            offer = new FixedBattleReward(
                rewardKey,
                run.RunId,
                run.Floor,
                expectedNodeId,
                kind,
                isTopReward,
                gold,
                healReq,
                Array.AsReadOnly(rolledCards),
                relicOfferId,
                relicOfferStatus,
                relicChannel);

            run.RecordFixedBattleReward(expectedNodeId, offer);
            status = BattleRewardStatus.Ok;
            return true;
        }

        /// <summary>
        /// 고정된 전투 보상을 원자적으로 확정하고 효과①을 기록한다 (`RD-12` S01·R02·R03·L02·L03, `RD-11` P03 ①).
        /// 검증 실패 시 골드·HP·덱·유물·TOP 키·확정 키를 전혀 변경하지 않으며, 노드 완료②는 자동 실행하지 않는다.
        /// </summary>
        public static bool TryConfirm(
            RunState run,
            string expectedRunId,
            FixedBattleReward offer,
            int? cardIndex,
            RelicCatalog relicCatalog,
            out BattleRewardStatus status)
        {
            if (run == null || run.Outcome != RunOutcome.InProgress || run.CurrentHp <= 0)
            {
                status = BattleRewardStatus.RunNotInProgress;
                return false;
            }
            if (string.IsNullOrWhiteSpace(expectedRunId) || !string.Equals(run.RunId, expectedRunId, StringComparison.Ordinal))
            {
                status = BattleRewardStatus.RunIdMismatch;
                return false;
            }
            if (offer == null || !string.Equals(offer.RunId, run.RunId, StringComparison.Ordinal) || offer.Floor != run.Floor)
            {
                status = BattleRewardStatus.RewardKeyMismatch;
                return false;
            }
            if (offer.Confirmed || run.HasConfirmedBattleRewardKey(offer.RewardKey))
            {
                status = BattleRewardStatus.RewardAlreadyConfirmed;
                return false;
            }
            if (run.IsNodeCompleted(offer.NodeId))
            {
                status = BattleRewardStatus.NodeAlreadyCompleted;
                return false;
            }
            if (!string.Equals(offer.NodeId, run.CurrentNodeId, StringComparison.Ordinal))
            {
                status = BattleRewardStatus.NodeIdMismatch;
                return false;
            }
            if (!run.TryGetFixedBattleReward(offer.NodeId, out var stored) || !ReferenceEquals(stored, offer))
            {
                status = BattleRewardStatus.RewardKeyMismatch;
                return false;
            }
            if (run.HasConfirmedNodeEffect(offer.NodeId))
            {
                status = BattleRewardStatus.RewardAlreadyConfirmed;
                return false;
            }

            // 카드 선택 및 3층 TOP 필수 선택 검증
            if (offer.IsTopReward)
            {
                if (run.HasClaimedTopReward)
                {
                    status = BattleRewardStatus.TopAlreadyClaimedInRun;
                    return false;
                }
                if (!cardIndex.HasValue)
                {
                    status = BattleRewardStatus.SkipNotAllowedForTop;
                    return false;
                }
            }
            if (cardIndex.HasValue && (cardIndex.Value < 0 || cardIndex.Value >= offer.CardChoices.Count))
            {
                status = BattleRewardStatus.InvalidCardChoice;
                return false;
            }

            // 유물 지급 사전 검증 (실패 시 골드·HP·덱·확정 키 일체 무변경)
            bool willGrantRelic = false;
            string relicGrantKey = $"{offer.RewardKey}:Relic";
            var effectiveRelicCatalog = relicCatalog ?? RelicAcquisition.OfficialCatalog;
            if (!string.IsNullOrEmpty(offer.RelicOfferId))
            {
                if (!offer.RelicChannel.HasValue)
                {
                    status = BattleRewardStatus.RelicGrantFailed;
                    return false;
                }
                if (RelicAcquisition.CanGrant(run, effectiveRelicCatalog, offer.RelicOfferId, offer.RelicChannel.Value, relicGrantKey, out var relicStatus, floorOverride: offer.Floor))
                {
                    willGrantRelic = true;
                }
                else if (relicStatus != RelicAcquireStatus.AlreadyOwned)
                {
                    status = BattleRewardStatus.RelicGrantFailed;
                    return false;
                }
            }

            // --- 원자적 확정 적용 (RD-12 S01 ④⑤: 골드 -> 자동 유물 -> 일반·정예 승리 회복 -> 카드 선택 -> 효과① 기록) ---
            run.Gold += offer.Gold;

            if (willGrantRelic)
            {
                RelicAcquisition.TryGrant(
                    run,
                    effectiveRelicCatalog,
                    offer.RelicOfferId,
                    offer.RelicChannel.Value,
                    relicGrantKey,
                    out var relicRecord,
                    out _,
                    floorOverride: offer.Floor);
                offer.ClaimedRelicRecord = relicRecord;
            }

            if (offer.VictoryHealRequested > 0)
            {
                int missing = Math.Max(0, run.MaxHp - run.CurrentHp);
                int actual = Math.Min(offer.VictoryHealRequested, missing);
                int overheal = offer.VictoryHealRequested - actual;
                run.CurrentHp += actual;
                offer.VictoryHealApplied = new VictoryHealRecord(offer.VictoryHealRequested, actual, overheal);
            }
            else
            {
                offer.VictoryHealApplied = new VictoryHealRecord(0, 0, 0);
            }

            if (cardIndex.HasValue)
            {
                var addedCard = run.AddCard(offer.CardChoices[cardIndex.Value]);
                offer.ClaimedCardId = addedCard.CardId;
                offer.ClaimedCardInstanceId = addedCard.InstanceId;
                if (offer.IsTopReward)
                    run.RecordTopRewardClaimed(offer.RewardKey, addedCard.CardId, addedCard.InstanceId);
            }

            offer.Confirmed = true;
            run.MarkBattleRewardConfirmed(offer.RewardKey);
            run.ClearPendingForcedBattle(offer.NodeId);
            RunProgression.RecordProductEffectConfirmation(
                run,
                offer.NodeId,
                offer.RewardKey,
                offer.IsTopReward ? "BossTopReward" : "BattleReward");

            status = BattleRewardStatus.Ok;
            return true;
        }

        private static bool MatchesNodeKind(RunState run, string expectedNodeId, BattleRewardKind kind)
        {
            if (run.Node < 1 || run.Node > RunMap.NodesPerFloor) return false;
            var nodeKind = run.Map.KindAt(run.Floor, run.Node);
            switch (nodeKind)
            {
                case NodeKind.Battle:
                    return kind == BattleRewardKind.Normal;
                case NodeKind.Elite:
                    return kind == BattleRewardKind.Elite;
                case NodeKind.Boss:
                    return kind == BattleRewardKind.Boss;
                case NodeKind.Event:
                    return run.HasPendingForcedBattle(expectedNodeId)
                        && (kind == BattleRewardKind.Normal || kind == BattleRewardKind.Elite);
                default:
                    return false;
            }
        }

        private static string[] RollDistinctCards(IReadOnlyList<RewardCardDefinition> eligible, int count, BattleRandom rng)
        {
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
