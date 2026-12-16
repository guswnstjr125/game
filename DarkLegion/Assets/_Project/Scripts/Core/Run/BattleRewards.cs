using System;
using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    public enum BattleRewardKind
    {
        Normal = 0,
        Elite = 1,
        Boss = 2,
        SpecialEventBattle = 3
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
        InvalidNodeKind = 15,
        InvalidBattleExecutionId = 16,
        InvalidRewardParameters = 17
    }

    /// <summary>공식 3층 보스 TOP 카드 정식 ID (`RD-18` 부록).</summary>
    public static class OfficialTopCardIds
    {
        public static readonly IReadOnlyList<string> Nec = Array.AsReadOnly(new[] { "RD15_C_NEC_TP01", "RD15_C_NEC_TP02", "RD15_C_NEC_TP03" });
        public static readonly IReadOnlyList<string> Ele = Array.AsReadOnly(new[] { "RD15_C_ELE_TP01", "RD15_C_ELE_TP02", "RD15_C_ELE_TP03" });
        public static readonly IReadOnlyList<string> Bea = Array.AsReadOnly(new[] { "RD15_C_BEA_TP01", "RD15_C_BEA_TP02", "RD15_C_BEA_TP03" });
        public static readonly IReadOnlyList<string> Hol = Array.AsReadOnly(new[] { "RD15_C_HOL_TP01", "RD15_C_HOL_TP02", "RD15_C_HOL_TP03" });

        private static readonly HashSet<string> AllSet = new HashSet<string>(
            Nec.Concat(Ele).Concat(Bea).Concat(Hol),
            StringComparer.Ordinal);

        public static IReadOnlyList<string> ForClass(string startClass)
        {
            switch (startClass)
            {
                case "NEC": return Nec;
                case "ELE": return Ele;
                case "BEA": return Bea;
                case "HOL": return Hol;
                default: return Array.Empty<string>();
            }
        }

        public static bool IsOfficialTopForClass(string startClass, string cardId)
        {
            if (string.IsNullOrWhiteSpace(cardId)) return false;
            var expected = ForClass(startClass);
            for (int i = 0; i < expected.Count; i++)
            {
                if (string.Equals(expected[i], cardId, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        public static bool IsAnyOfficialTop(string cardId) =>
            !string.IsNullOrWhiteSpace(cardId) && AllSet.Contains(cardId);
    }

    /// <summary>공식 전투 보상 경제·승리 회복 기준 (`RD-12` §2·§4 S02·§5·§7.2).</summary>
    public static class BattleRewardEconomy
    {
        public const int VictoryHealRequestAmount = 3;
        public const int NormalBattlesPerFloor = 3;
        public const int EliteBattlesPerFloor = 1;

        private static readonly int[] NormalGoldByFloor = { 0, 8, 12, 16, 20, 24 };
        private static readonly int[] EliteGoldByFloor = { 0, 16, 24, 32, 40, 48 };

        /// <summary>전투 유형×층별 공식 골드 (`RD-12` §5·§7.2: 일반/특수이벤트 8/12/16/20/24, 정예 16/24/32/40/48, 보스 0).</summary>
        public static int GoldFor(BattleRewardKind kind, int floor)
        {
            if (floor < 1 || floor > 5) throw new ArgumentOutOfRangeException(nameof(floor), "floor must be 1..5");
            switch (kind)
            {
                case BattleRewardKind.Normal:
                case BattleRewardKind.SpecialEventBattle:
                    return NormalGoldByFloor[floor];
                case BattleRewardKind.Elite:
                    return EliteGoldByFloor[floor];
                case BattleRewardKind.Boss:
                    return 0;
                default:
                    throw new ArgumentOutOfRangeException(nameof(kind));
            }
        }

        /// <summary>층별 기본 전투 골드 공급 합계 (`RD-12` §5: F1 40 / F2 60 / F3 80 / F4 100 / F5 120, 총 400G).</summary>
        public static int FloorBaselineSupply(int floor) =>
            NormalBattlesPerFloor * GoldFor(BattleRewardKind.Normal, floor)
            + EliteBattlesPerFloor * GoldFor(BattleRewardKind.Elite, floor);

        /// <summary>전투 승리 회복 요청량 (`RD-12` S02·§7.2: 일반·정예·특수이벤트 3 HP, 보스 0 HP).</summary>
        public static int VictoryHealRequestFor(BattleRewardKind kind, int floor)
        {
            if (floor < 1 || floor > 5) throw new ArgumentOutOfRangeException(nameof(floor), "floor must be 1..5");
            return kind == BattleRewardKind.Normal
                || kind == BattleRewardKind.Elite
                || kind == BattleRewardKind.SpecialEventBattle
                ? VictoryHealRequestAmount
                : 0;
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

    /// <summary>공식 보상 카드 후보 카탈로그 (`RD-12` R01·A-08·R03, `RD-18` 부록).</summary>
    public sealed class RewardCardCatalog
    {
        private readonly Dictionary<string, RewardCardDefinition> _defs =
            new Dictionary<string, RewardCardDefinition>(StringComparer.Ordinal);
        private Dictionary<string, HashSet<string>> _officialTopByClass;
        private HashSet<string> _officialTopAll;

        /// <summary>공식 PoolDef(POOL.TOP.{class}) 기반 TOP 카드 집합을 등록한다 (IMP-044).</summary>
        public void SetOfficialTopPool(string classCode, IEnumerable<string> cardIds)
        {
            if (string.IsNullOrWhiteSpace(classCode)) throw new ArgumentException("classCode required", nameof(classCode));
            if (cardIds == null) throw new ArgumentNullException(nameof(cardIds));
            if (_officialTopByClass == null) _officialTopByClass = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            if (_officialTopAll == null) _officialTopAll = new HashSet<string>(StringComparer.Ordinal);
            var set = new HashSet<string>(cardIds.Where(id => !string.IsNullOrWhiteSpace(id)), StringComparer.Ordinal);
            _officialTopByClass[classCode] = set;
            foreach (string id in set) _officialTopAll.Add(id);
        }

        public bool IsTopCard(string cardId) =>
            !string.IsNullOrWhiteSpace(cardId) && (_officialTopAll != null
                ? _officialTopAll.Contains(cardId)
                : OfficialTopCardIds.IsAnyOfficialTop(cardId));

        public bool IsTopCardForClass(string classCode, string cardId)
        {
            if (string.IsNullOrWhiteSpace(classCode) || string.IsNullOrWhiteSpace(cardId)) return false;
            if (_officialTopByClass != null)
                return _officialTopByClass.TryGetValue(classCode, out var set) && set.Contains(cardId);
            return OfficialTopCardIds.IsOfficialTopForClass(classCode, cardId);
        }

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

        private bool MatchesPool(RewardCardDefinition d, string startClass, BattleRewardKind kind, int floor)
        {
            switch (kind)
            {
                case BattleRewardKind.Normal:
                case BattleRewardKind.Elite:
                case BattleRewardKind.SpecialEventBattle:
                    // RD-12 R01 & A-08: 시작 클래스의 획득 가능 전용 카드 + 전용 시작 스킬 예외. 공식 TOP·시작 몬스터·공통·생성/융합/진화/저주 제외.
                    return !IsTopCard(d.Id)
                        && string.Equals(d.OwnerClass, startClass, StringComparison.Ordinal)
                        && (d.Scope == RewardCardScope.ClassObtainable || d.Scope == RewardCardScope.ClassStartSkill);

                case BattleRewardKind.Boss:
                    if (floor == 3)
                    {
                        // RD-12 R03 & RD-18 부록: 3층 보스는 해당 클래스 공식 TOP 몬스터 3종만 허용.
                        return string.Equals(d.OwnerClass, startClass, StringComparison.Ordinal)
                            && d.Scope == RewardCardScope.TopMonster
                            && IsTopCardForClass(startClass, d.Id);
                    }
                    // RD-12 §2 U12-1: 1·2·4층 보스는 획득 가능 공통 카드 풀 전용(공식 TOP 제외).
                    return !IsTopCard(d.Id)
                        && string.Equals(d.OwnerClass, "COM", StringComparison.Ordinal)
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

    /// <summary>생성 후 고정되는 공식 전투 보상 후보 및 확정 기록 (`RD-12` R02·R03·S01·§8).</summary>
    public sealed class FixedBattleReward
    {
        public string RewardKey { get; }
        public string RunId { get; }
        public int Floor { get; }
        public string NodeId { get; }
        public BattleRewardKind Kind { get; }
        public string EventId { get; }
        public string BattleExecutionId { get; }
        public bool IsSpecialEventReward => Kind == BattleRewardKind.SpecialEventBattle;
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
            RelicAcquireChannel? relicChannel,
            string eventId = null,
            string battleExecutionId = null)
        {
            RewardKey = rewardKey;
            RunId = runId;
            Floor = floor;
            NodeId = nodeId;
            Kind = kind;
            EventId = eventId;
            BattleExecutionId = battleExecutionId;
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
    /// 공식 전투 보상(일반·정예·보스·TOP·특수 이벤트 전투 명시 보상·골드·승리 회복·후보 고정·원자적 확정) Core 계약 (`RD-12` §§2~5·§7.2·§8).
    /// 유물 후보·지급은 `IMP-030B` <see cref="RelicAcquisition"/>을, 효과①·완료② 분리는 `IMP-029B` <see cref="RunProgression"/>을,
    /// 공식 보상 난수 스트림은 <see cref="RunState.EnsureRngStreams"/>를 재사용한다.
    /// </summary>
    public static class BattleRewards
    {
        public const int RequiredCardChoiceCount = 3;

        /// <summary>노드·보상 종류별 공식 보상 난수 스트림 키 (`RD-01` §7, `RD-12` J01).</summary>
        public static RngStreamKey StreamKeyFor(int floor, int stageIndex, BattleRewardKind kind) =>
            new RngStreamKey(RngStreamKind.Reward, floor, stageIndex, (int)kind);

        /// <summary>
        /// 정산 완료된 실제 <see cref="BattleContext"/>에서 정규 전투 보상을 생성·조회한다 (`RD-12` S01 ①~④).
        /// 포기·비상중단·미승리·미정산·세션/노드 불일치 전투는 거부한다.
        /// </summary>
        public static bool TryGenerateOrGetFromSettledBattle(
            RunState run,
            BattleContext settledBattle,
            BattleRewardKind kind,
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
            if (settledBattle == null
                || settledBattle.IsAbandoned
                || settledBattle.Queue.EmergencyStopped
                || settledBattle.Outcome != BattleOutcome.Victory
                || !settledBattle.RunSettlementApplied)
            {
                status = BattleRewardStatus.InvalidBattleOutcome;
                return false;
            }
            string battleRunId = settledBattle.SessionId.RunId.Value;
            if (string.IsNullOrWhiteSpace(battleRunId) || !string.Equals(run.RunId, battleRunId, StringComparison.Ordinal))
            {
                status = BattleRewardStatus.RunIdMismatch;
                return false;
            }
            if (settledBattle.BattleFloor != run.Floor
                || !string.Equals(settledBattle.BattleNodeId, run.CurrentNodeId, StringComparison.Ordinal))
            {
                status = BattleRewardStatus.NodeIdMismatch;
                return false;
            }
            // IMP-076: 공식 특수 이벤트 전투 세션은 이벤트 명시 보상만 받는다 (`RD-12` §8, 일반 전투 보상 묶음 중복 금지)
            if (OfficialEventFlow.IsSpecialBattleSession(run, settledBattle))
            {
                status = BattleRewardStatus.InvalidNodeKind;
                return false;
            }

            return TryGenerateOrGet(
                run,
                run.RunId,
                settledBattle.BattleNodeId,
                kind,
                settledBattle.Outcome,
                cardCatalog,
                relicCatalog,
                out offer,
                out status,
                rngOverride,
                battleExecutionId: settledBattle.SessionId.ToString());
        }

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
            BattleRandom rngOverride = null,
            string battleExecutionId = null)
        {
            offer = null;
            if (kind == BattleRewardKind.SpecialEventBattle)
            {
                status = BattleRewardStatus.InvalidNodeKind;
                return false;
            }
            if (!ValidateCommonEntry(run, expectedRunId, expectedNodeId, battleOutcome, battleExecutionId, out status))
                return false;

            if (run.Map != null && !MatchesNodeKind(run, expectedNodeId, kind))
            {
                status = BattleRewardStatus.InvalidNodeKind;
                return false;
            }
            // IMP-076: 공식 이벤트 노드의 전투 보상은 특수 이벤트 보상 한 경로뿐이다. 같은 노드의 다른 전투(레거시 강제 전투 등)로 일반·정예·보스 보상을 받지 못한다 (`RD-12` §8)
            if (OfficialEventFlow.IsOfficialEventNode(run, expectedNodeId))
            {
                status = run.TryGetFixedBattleReward(expectedNodeId, out _) ? BattleRewardStatus.RewardKeyMismatch : BattleRewardStatus.InvalidNodeKind;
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
                if (existing.Kind != kind
                    || (!string.IsNullOrWhiteSpace(battleExecutionId)
                        && !string.Equals(existing.BattleExecutionId, battleExecutionId, StringComparison.Ordinal)))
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

            // 정예·보스 유물 풀 사전 검증: 데이터 오류(InvalidPoolData 등)는 정상 소진으로 숨기지 않고 RNG 소비 전에 거부 (RD-12 L02)
            RelicAcquireChannel? relicChannel = null;
            RelicCatalog effectiveRelicCatalog = null;
            RelicCandidateResult preCheckedRelicCandidates = null;
            if (kind == BattleRewardKind.Elite || kind == BattleRewardKind.Boss)
            {
                var channel = kind == BattleRewardKind.Boss ? RelicAcquireChannel.BossReward : RelicAcquireChannel.EliteReward;
                relicChannel = channel;
                effectiveRelicCatalog = relicCatalog ?? RelicAcquisition.OfficialCatalog;
                preCheckedRelicCandidates = RelicAcquisition.GetCandidates(run, effectiveRelicCatalog, channel, floorOverride: run.Floor);
                if (preCheckedRelicCandidates.Status != RelicAcquireStatus.Ok
                    && preCheckedRelicCandidates.Status != RelicAcquireStatus.PoolExhausted
                    && preCheckedRelicCandidates.Status != RelicAcquireStatus.FloorIneligible)
                {
                    status = BattleRewardStatus.RelicGrantFailed;
                    return false;
                }
            }

            // 추첨 순서: 골드(확정표) -> 카드 3택1(비복원 가중치) -> 유물(정예 일반 1 / 1~4층 보스 1) (RD-12 S01 ④)
            var rng = rngOverride ?? run.EnsureRngStreams().Get(StreamKeyFor(run.Floor, run.StageIndex, kind));
            int gold = BattleRewardEconomy.GoldFor(kind, run.Floor);
            int healReq = BattleRewardEconomy.VictoryHealRequestFor(kind, run.Floor);
            var rolledCards = RollDistinctCards(eligibleCards, RequiredCardChoiceCount, rng);

            string relicOfferId = null;
            var relicOfferStatus = RelicAcquireStatus.Ok;
            if (relicChannel.HasValue)
            {
                relicOfferStatus = preCheckedRelicCandidates.Status;
                if (preCheckedRelicCandidates.Status == RelicAcquireStatus.Ok)
                {
                    var relicRoll = RelicAcquisition.RollCandidate(run, effectiveRelicCatalog, relicChannel.Value, rng, floorOverride: run.Floor);
                    relicOfferStatus = relicRoll.Status;
                    if (relicRoll.Status == RelicAcquireStatus.Ok && relicRoll.Selected != null)
                        relicOfferId = relicRoll.Selected.Id;
                }
                // PoolExhausted / FloorIneligible: 유물 없음, 대체 골드 0, 임의 대체 없음 (RD-12 L02)
            }

            string execSuffix = string.IsNullOrWhiteSpace(battleExecutionId) ? string.Empty : $":{battleExecutionId}";
            string rewardKey = $"BattleReward:{run.RunId}:{expectedNodeId}:{kind}{execSuffix}";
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
                relicChannel,
                eventId: null,
                battleExecutionId: string.IsNullOrWhiteSpace(battleExecutionId) ? null : battleExecutionId);

            run.RecordFixedBattleReward(expectedNodeId, offer);
            status = BattleRewardStatus.Ok;
            return true;
        }

        /// <summary>
        /// 특수 이벤트 전투(예: `EVT_SOUL_PRISON`) 승리 시 공식 카탈로그에서 명시 보상 후보를 1회 생성·고정한다 (`RD-12` §7.2·§8).
        /// 동일 이벤트 노드에서 일반 전투 보상과 이중 등록·지급되는 것을 차단하며, 강제 전투 대기가 있는 이벤트 노드에서만 허용한다.
        /// </summary>
        public static bool TryGenerateOrGetSpecialEventReward(
            RunState run,
            string expectedRunId,
            string expectedNodeId,
            string eventId,
            string battleExecutionId,
            BattleOutcome battleOutcome,
            RewardCardCatalog cardCatalog,
            out FixedBattleReward offer,
            out BattleRewardStatus status,
            int? explicitGoldOverride = null,
            int? explicitHealOverride = null,
            BattleRandom rngOverride = null)
        {
            offer = null;
            // 공식 이벤트 노드는 체크포인트에 고정한 후보만 쓰므로 새 후보 추첨 경로는 통과하지 못한다 (fixedCardChoices: null)
            if (!ValidateSpecialEventEntry(run, expectedRunId, expectedNodeId, eventId, battleExecutionId, battleOutcome, explicitGoldOverride, explicitHealOverride, null, out status))
                return false;

            if (run.TryGetFixedBattleReward(expectedNodeId, out var existing))
            {
                if (existing.Kind == BattleRewardKind.SpecialEventBattle
                    && string.Equals(existing.EventId, eventId, StringComparison.Ordinal)
                    && string.Equals(existing.BattleExecutionId, battleExecutionId, StringComparison.Ordinal))
                {
                    offer = existing;
                    status = BattleRewardStatus.Ok;
                    return true;
                }
                status = BattleRewardStatus.RewardKeyMismatch;
                return false;
            }

            if (cardCatalog == null)
            {
                status = BattleRewardStatus.InsufficientCardCandidates;
                return false;
            }
            var eligibleCards = cardCatalog.EligibleFor(run.StartClass, BattleRewardKind.SpecialEventBattle, run.Floor);
            if (eligibleCards.Count < RequiredCardChoiceCount)
            {
                status = BattleRewardStatus.InsufficientCardCandidates;
                return false;
            }

            var rng = rngOverride ?? run.EnsureRngStreams().Get(StreamKeyFor(run.Floor, run.StageIndex, BattleRewardKind.SpecialEventBattle));
            var rolledCards = RollDistinctCards(eligibleCards, RequiredCardChoiceCount, rng);

            int gold = explicitGoldOverride ?? BattleRewardEconomy.GoldFor(BattleRewardKind.SpecialEventBattle, run.Floor);
            int healReq = explicitHealOverride ?? BattleRewardEconomy.VictoryHealRequestFor(BattleRewardKind.SpecialEventBattle, run.Floor);
            string rewardKey = $"SpecialEventReward:{run.RunId}:{expectedNodeId}:{eventId}:{battleExecutionId}";

            offer = new FixedBattleReward(
                rewardKey,
                run.RunId,
                run.Floor,
                expectedNodeId,
                BattleRewardKind.SpecialEventBattle,
                isTopReward: false,
                gold,
                healReq,
                Array.AsReadOnly(rolledCards),
                relicOfferId: null,
                relicOfferStatus: RelicAcquireStatus.Ok,
                relicChannel: null,
                eventId: eventId,
                battleExecutionId: battleExecutionId);

            run.RecordFixedBattleReward(expectedNodeId, offer);
            status = BattleRewardStatus.Ok;
            return true;
        }

        /// <summary>
        /// 이벤트 진입/선택 시 이미 결정적으로 고정된 특수 이벤트 전투 카드 후보(3장)를 단일 보상 계약에 등록한다 (`RD-12` §7.2·§8).
        /// 추가 난수를 소비하지 않으며, 실제 지급·강제 전투 대기 해제·효과① 기록은 <see cref="TryConfirm"/>으로 단일화한다.
        /// </summary>
        public static bool TryRegisterFixedSpecialEventReward(
            RunState run,
            string expectedRunId,
            string expectedNodeId,
            string eventId,
            string battleExecutionId,
            BattleOutcome battleOutcome,
            IReadOnlyList<string> fixedCardChoices,
            out FixedBattleReward offer,
            out BattleRewardStatus status,
            int? explicitGoldOverride = null,
            int? explicitHealOverride = null)
        {
            offer = null;
            if (!ValidateSpecialEventEntry(run, expectedRunId, expectedNodeId, eventId, battleExecutionId, battleOutcome, explicitGoldOverride, explicitHealOverride, fixedCardChoices, out status))
                return false;

            if (run.TryGetFixedBattleReward(expectedNodeId, out var existing))
            {
                if (existing.Kind == BattleRewardKind.SpecialEventBattle
                    && string.Equals(existing.EventId, eventId, StringComparison.Ordinal)
                    && string.Equals(existing.BattleExecutionId, battleExecutionId, StringComparison.Ordinal))
                {
                    offer = existing;
                    status = BattleRewardStatus.Ok;
                    return true;
                }
                status = BattleRewardStatus.RewardKeyMismatch;
                return false;
            }

            if (fixedCardChoices == null || fixedCardChoices.Count != RequiredCardChoiceCount)
            {
                status = BattleRewardStatus.InsufficientCardCandidates;
                return false;
            }
            var distinctCheck = new HashSet<string>(StringComparer.Ordinal);
            var copiedChoices = new string[RequiredCardChoiceCount];
            for (int i = 0; i < RequiredCardChoiceCount; i++)
            {
                string id = fixedCardChoices[i];
                if (string.IsNullOrWhiteSpace(id)
                    || OfficialTopCardIds.IsAnyOfficialTop(id)
                    || !distinctCheck.Add(id))
                {
                    status = BattleRewardStatus.InvalidRewardParameters;
                    return false;
                }
                copiedChoices[i] = id;
            }

            int gold = explicitGoldOverride ?? BattleRewardEconomy.GoldFor(BattleRewardKind.SpecialEventBattle, run.Floor);
            int healReq = explicitHealOverride ?? BattleRewardEconomy.VictoryHealRequestFor(BattleRewardKind.SpecialEventBattle, run.Floor);
            string rewardKey = $"SpecialEventReward:{run.RunId}:{expectedNodeId}:{eventId}:{battleExecutionId}";

            offer = new FixedBattleReward(
                rewardKey,
                run.RunId,
                run.Floor,
                expectedNodeId,
                BattleRewardKind.SpecialEventBattle,
                isTopReward: false,
                gold,
                healReq,
                Array.AsReadOnly(copiedChoices),
                relicOfferId: null,
                relicOfferStatus: RelicAcquireStatus.Ok,
                relicChannel: null,
                eventId: eventId,
                battleExecutionId: battleExecutionId);

            run.RecordFixedBattleReward(expectedNodeId, offer);
            status = BattleRewardStatus.Ok;
            return true;
        }

        /// <summary>
        /// 고정된 전투 보상(정규 및 특수 이벤트 전투 공통)을 원자적으로 확정하고 효과①을 기록한다 (`RD-12` S01·R02·R03·L02·L03·§8, `RD-11` P03 ①).
        /// 검증 또는 유물 지급 실패 시 골드·HP·덱·유물·TOP 키·확정 키·강제 전투 대기를 전혀 변경하지 않으며, 노드 완료②는 자동 실행하지 않는다.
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
            if (offer.Confirmed
                || run.HasConfirmedBattleRewardKey(offer.RewardKey)
                || (!string.IsNullOrWhiteSpace(offer.BattleExecutionId) && run.HasConfirmedBattleExecution(offer.BattleExecutionId)))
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
            if (offer.IsSpecialEventReward && !run.HasPendingForcedBattle(offer.NodeId))
            {
                status = BattleRewardStatus.InvalidNodeKind;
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

            // 유물 지급 사전 검증 (자동 지급 경로 EliteReward/BossReward 한정 AlreadyOwned 허용; 그 외 실패는 원자적 거부)
            bool willGrantRelic = false;
            string relicGrantKey = $"{offer.RewardKey}:Relic";
            var effectiveRelicCatalog = relicCatalog ?? RelicAcquisition.OfficialCatalog;
            if (!string.IsNullOrEmpty(offer.RelicOfferId))
            {
                if (!offer.RelicChannel.HasValue
                    || (offer.RelicChannel.Value != RelicAcquireChannel.EliteReward
                        && offer.RelicChannel.Value != RelicAcquireChannel.BossReward))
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

            // --- 원자적 확정 적용: 실패 가능성이 있는 유물 지급을 가장 먼저 실행하고 반환값을 반드시 검증한다 ---
            RunRelicRecord relicRecord = null;
            if (willGrantRelic)
            {
                if (!RelicAcquisition.TryGrant(
                    run,
                    effectiveRelicCatalog,
                    offer.RelicOfferId,
                    offer.RelicChannel.Value,
                    relicGrantKey,
                    out relicRecord,
                    out _,
                    floorOverride: offer.Floor))
                {
                    status = BattleRewardStatus.RelicGrantFailed;
                    return false;
                }
            }

            run.Gold += offer.Gold;
            offer.ClaimedRelicRecord = relicRecord;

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
            if (!string.IsNullOrWhiteSpace(offer.BattleExecutionId))
                run.MarkBattleExecutionConfirmed(offer.BattleExecutionId);
            run.ClearPendingForcedBattle(offer.NodeId);
            RunProgression.RecordProductEffectConfirmation(
                run,
                offer.NodeId,
                offer.RewardKey,
                offer.IsTopReward
                    ? "BossTopReward"
                    : (offer.IsSpecialEventReward ? "SpecialEventBattleReward" : "BattleReward"));

            status = BattleRewardStatus.Ok;
            return true;
        }

        private static bool ValidateCommonEntry(
            RunState run,
            string expectedRunId,
            string expectedNodeId,
            BattleOutcome battleOutcome,
            string battleExecutionId,
            out BattleRewardStatus status)
        {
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
            if (!string.IsNullOrWhiteSpace(battleExecutionId) && run.HasConfirmedBattleExecution(battleExecutionId))
            {
                status = BattleRewardStatus.RewardAlreadyConfirmed;
                return false;
            }
            status = BattleRewardStatus.Ok;
            return true;
        }

        private static bool ValidateSpecialEventEntry(
            RunState run,
            string expectedRunId,
            string expectedNodeId,
            string eventId,
            string battleExecutionId,
            BattleOutcome battleOutcome,
            int? explicitGoldOverride,
            int? explicitHealOverride,
            IReadOnlyList<string> fixedCardChoices,
            out BattleRewardStatus status)
        {
            if (!ValidateCommonEntry(run, expectedRunId, expectedNodeId, battleOutcome, battleExecutionId, out status))
                return false;
            if (string.IsNullOrWhiteSpace(eventId) || string.IsNullOrWhiteSpace(battleExecutionId))
            {
                status = BattleRewardStatus.InvalidBattleExecutionId;
                return false;
            }
            if ((explicitGoldOverride.HasValue && explicitGoldOverride.Value < 0)
                || (explicitHealOverride.HasValue && explicitHealOverride.Value < 0))
            {
                status = BattleRewardStatus.InvalidRewardParameters;
                return false;
            }
            if ((run.Map != null && (run.Node < 1 || run.Node > RunMap.NodesPerFloor || run.Map.KindAt(run.Floor, run.Node) != NodeKind.Event))
                || !run.HasPendingForcedBattle(expectedNodeId))
            {
                status = BattleRewardStatus.InvalidNodeKind;
                return false;
            }
            if (run.HasConfirmedNodeEffect(expectedNodeId))
            {
                status = BattleRewardStatus.RewardAlreadyConfirmed;
                return false;
            }
            // IMP-076: 공식 이벤트 노드는 현재 특수 전투 세션의 실제 정산 승리·고정 후보·공식 수치로만 등록한다 (호출자가 넘긴 Victory 값만으로는 불가)
            status = OfficialEventFlow.CheckOfficialSpecialReward(run, expectedNodeId, eventId, battleExecutionId, fixedCardChoices, explicitGoldOverride, explicitHealOverride);
            return status == BattleRewardStatus.Ok;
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
