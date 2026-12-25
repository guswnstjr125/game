using System;
using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>공식 유물 풀 ID (`RD-18` §12·부록).</summary>
    public static class RelicPoolIds
    {
        public const string Normal = "POOL.RELIC.NORMAL";
        public const string Boss = "POOL.RELIC.BOSS";
    }

    /// <summary>공식 유물 16종 정식 ID (시작 4 + 일반 8 + 보스 4, `RD-17`, `RD-18` 부록 §5, `01` D-113·D-114).</summary>
    public static class RelicIds
    {
        public const string StarterCrown = "RD17-S01";
        public const string StarterCore = "RD17-S02";
        public const string StarterToken = "RD17-S03";
        public const string StarterScripture = "RD17-S04";

        public const string NormalBoneCharm = "RD17-N01";
        public const string NormalDrySpring = "RD17-N02";
        public const string NormalOldMap = "RD17-N03";
        public const string NormalThornRing = "RD17-N04";
        public const string NormalIronShard = "RD17-N05";
        public const string NormalPoisonVial = "RD17-N06";
        public const string NormalAshPouch = "RD17-N07";
        public const string NormalShopSeal = "RD17-N08";

        public const string BossGraveKey = "RD17-B01";
        public const string BossAntidoteMoss = "RD17-B02";
        public const string BossSealPouch = "RD17-B03";
        public const string BossCrownShard = "RD17-B04";

        public static bool IsStarter(string relicId) =>
            relicId == StarterCrown || relicId == StarterCore || relicId == StarterToken || relicId == StarterScripture;

        public static bool IsBoss(string relicId) =>
            relicId == BossGraveKey || relicId == BossAntidoteMoss || relicId == BossSealPouch || relicId == BossCrownShard;

        public static string StarterForClass(string classCode)
        {
            switch (classCode)
            {
                case "NEC":
                case "CLASS.NEC": return StarterCrown;
                case "ELE":
                case "CLASS.ELE": return StarterCore;
                case "BEA":
                case "CLASS.BEA": return StarterToken;
                case "HOL":
                case "CLASS.HOL": return StarterScripture;
                default: return null;
            }
        }

        public static bool TryGetStarterClass(string relicId, out string classCode)
        {
            switch (relicId)
            {
                case StarterCrown: classCode = "NEC"; return true;
                case StarterCore: classCode = "ELE"; return true;
                case StarterToken: classCode = "BEA"; return true;
                case StarterScripture: classCode = "HOL"; return true;
                default: classCode = null; return false;
            }
        }
    }

    public enum RelicCategory
    {
        Normal = 0,
        Boss = 1,
        Starter = 2
    }

    public enum RelicAcquireChannel
    {
        RunStart = 0,
        EliteReward = 1,
        BossReward = 2,
        Shop = 3,
        Event = 4
    }

    public enum RelicAcquireStatus
    {
        Ok = 0,
        RunNotInProgress = 1,
        InvalidRelicId = 2,
        UnknownDefinition = 3,
        ChannelMismatch = 4,
        FloorIneligible = 5,
        LockedByProfileSnapshot = 6,
        AlreadyOwned = 7,
        DuplicateGrantKey = 8,
        PoolExhausted = 9,
        InvalidPoolData = 10
    }

    /// <summary>유물 정적 정의 (`RD-12` L01, `RD-17` §1·§3, `RD-18` §5·부록 §5).</summary>
    public sealed class RelicDefinition
    {
        private readonly HashSet<int> _eligibleFloorSet;

        public string Id { get; }
        public RelicCategory Category { get; }
        public string PoolId { get; }
        public IReadOnlyList<int> EligibleFloors { get; }
        public int Weight { get; }
        public string RequiredUnlockId { get; }

        public RelicDefinition(
            string id,
            RelicCategory category,
            string poolId,
            IEnumerable<int> eligibleFloors,
            int weight = 1,
            string requiredUnlockId = null)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("relic id must not be empty", nameof(id));
            if (!Enum.IsDefined(typeof(RelicCategory), category)) throw new ArgumentOutOfRangeException(nameof(category));
            if (weight <= 0) throw new ArgumentOutOfRangeException(nameof(weight), "weight must be >= 1");

            var floors = (eligibleFloors ?? Array.Empty<int>()).Distinct().OrderBy(f => f).ToList();
            if (category == RelicCategory.Starter)
            {
                if (!string.IsNullOrWhiteSpace(poolId))
                    throw new ArgumentException("starter relic must not belong to a reward pool", nameof(poolId));
                if (floors.Count > 0)
                    throw new ArgumentException("starter relic must not declare eligible floors", nameof(eligibleFloors));
                poolId = null;
            }
            else if (string.IsNullOrWhiteSpace(poolId))
            {
                throw new ArgumentException("pool id must not be empty", nameof(poolId));
            }

            Id = id;
            Category = category;
            PoolId = poolId;
            EligibleFloors = floors.AsReadOnly();
            _eligibleFloorSet = new HashSet<int>(floors);
            Weight = weight;
            RequiredUnlockId = string.IsNullOrWhiteSpace(requiredUnlockId) ? null : requiredUnlockId;
        }

        public bool IsEligibleOnFloor(int floor) => _eligibleFloorSet.Contains(floor);
    }

    /// <summary>유물 정적 카탈로그 (`RD-12` L01, `RD-17` §3, `RD-21` PACKAGE-04).</summary>
    public sealed class RelicCatalog
    {
        private static readonly int[] AllFloors = { 1, 2, 3, 4, 5 };
        private static readonly int[] BossFloors1To4 = { 1, 2, 3, 4 };
        private static readonly int[] BossFloor1Only = { 1 };
        private static readonly int[] BossFloors1To2 = { 1, 2 };

        private readonly Dictionary<string, RelicDefinition> _defs =
            new Dictionary<string, RelicDefinition>(StringComparer.Ordinal);

        /// <summary>정의 ID 오름차순(Ordinal) 안정 정렬된 전체 유물 목록 (`RD-12` L01).</summary>
        public IReadOnlyList<RelicDefinition> All =>
            _defs.Values.OrderBy(d => d.Id, StringComparer.Ordinal).ToArray();

        /// <summary>공식 MVP 유물 16종(시작 4 + 일반 8 + 보스 4) 및 `PACKAGE-04` 층 적격 풀을 구성한다 (`RD-17` §3·§3.5, `RD-18` 부록 §5).</summary>
        public static RelicCatalog CreateOfficial()
        {
            var catalog = new RelicCatalog();
            // 클래스 전용 시작 유물 4종 (RelicCategory.Starter, 보상 풀·층 자격 없음, PD-REV-01 A)
            catalog.Add(new RelicDefinition(RelicIds.StarterCrown, RelicCategory.Starter, null, null));
            catalog.Add(new RelicDefinition(RelicIds.StarterCore, RelicCategory.Starter, null, null));
            catalog.Add(new RelicDefinition(RelicIds.StarterToken, RelicCategory.Starter, null, null));
            catalog.Add(new RelicDefinition(RelicIds.StarterScripture, RelicCategory.Starter, null, null));

            // 일반 유물 8종 (POOL.RELIC.NORMAL, 1~5층)
            catalog.Add(new RelicDefinition(RelicIds.NormalBoneCharm, RelicCategory.Normal, RelicPoolIds.Normal, AllFloors));
            catalog.Add(new RelicDefinition(RelicIds.NormalDrySpring, RelicCategory.Normal, RelicPoolIds.Normal, AllFloors));
            catalog.Add(new RelicDefinition(RelicIds.NormalOldMap, RelicCategory.Normal, RelicPoolIds.Normal, AllFloors));
            catalog.Add(new RelicDefinition(RelicIds.NormalThornRing, RelicCategory.Normal, RelicPoolIds.Normal, AllFloors));
            catalog.Add(new RelicDefinition(RelicIds.NormalIronShard, RelicCategory.Normal, RelicPoolIds.Normal, AllFloors));
            catalog.Add(new RelicDefinition(RelicIds.NormalPoisonVial, RelicCategory.Normal, RelicPoolIds.Normal, AllFloors));
            catalog.Add(new RelicDefinition(RelicIds.NormalAshPouch, RelicCategory.Normal, RelicPoolIds.Normal, AllFloors));
            catalog.Add(new RelicDefinition(RelicIds.NormalShopSeal, RelicCategory.Normal, RelicPoolIds.Normal, AllFloors));

            // 보스 유물 4종 (POOL.RELIC.BOSS, RD-21 PACKAGE-04 층별 적격 풀; 5층 미연결)
            catalog.Add(new RelicDefinition(RelicIds.BossGraveKey, RelicCategory.Boss, RelicPoolIds.Boss, BossFloors1To4));
            catalog.Add(new RelicDefinition(RelicIds.BossAntidoteMoss, RelicCategory.Boss, RelicPoolIds.Boss, BossFloor1Only));
            catalog.Add(new RelicDefinition(RelicIds.BossSealPouch, RelicCategory.Boss, RelicPoolIds.Boss, BossFloors1To2));
            catalog.Add(new RelicDefinition(RelicIds.BossCrownShard, RelicCategory.Boss, RelicPoolIds.Boss, BossFloors1To4));
            return catalog;
        }

        public void Add(RelicDefinition definition)
        {
            if (definition == null) throw new ArgumentNullException(nameof(definition));
            if (_defs.ContainsKey(definition.Id))
                throw new InvalidOperationException($"duplicate relic definition id: {definition.Id}");
            _defs[definition.Id] = definition;
        }

        public bool TryGet(string relicId, out RelicDefinition definition)
        {
            if (string.IsNullOrWhiteSpace(relicId))
            {
                definition = null;
                return false;
            }
            return _defs.TryGetValue(relicId, out definition);
        }

        /// <summary>
        /// 해당 층 보스 보상의 정적 적격 보스 유물 풀 (`RD-12` L01, `RD-17` §3, `RD-21` PACKAGE-04).
        /// F1: B01~04, F2: B01/B03/B04, F3~F4: B01/B04, F5: 없음.
        /// </summary>
        public IReadOnlyList<RelicDefinition> FloorEligibleBossRelics(int floor)
        {
            if (floor < 1 || floor > 4) return Array.Empty<RelicDefinition>();
            return _defs.Values
                .Where(d => d.Category == RelicCategory.Boss
                    && string.Equals(d.PoolId, RelicPoolIds.Boss, StringComparison.Ordinal)
                    && d.IsEligibleOnFloor(floor))
                .OrderBy(d => d.Id, StringComparer.Ordinal)
                .ToArray();
        }
    }

    /// <summary>런 유물 소유 기록 (`RD-12` L03, `RD-18` §10).</summary>
    public sealed class RunRelicRecord
    {
        public RunInstanceId InstanceId { get; }
        public string RelicId { get; }
        public RelicAcquireChannel Source { get; }
        public string GrantKey { get; }
        public int AcquisitionOrder { get; }
        public int AcquiredFloor { get; }
        public string AcquiredNodeId { get; }

        public RunRelicRecord(
            RunInstanceId instanceId,
            string relicId,
            RelicAcquireChannel source,
            string grantKey,
            int acquisitionOrder,
            int acquiredFloor,
            string acquiredNodeId)
        {
            InstanceId = instanceId;
            RelicId = relicId;
            Source = source;
            GrantKey = grantKey;
            AcquisitionOrder = acquisitionOrder;
            AcquiredFloor = acquiredFloor;
            AcquiredNodeId = acquiredNodeId;
        }
    }

    /// <summary>유물 획득 후보 조회 결과 (`RD-12` L01·L02). 고갈 시 대체 골드 0.</summary>
    public sealed class RelicCandidateResult
    {
        public RelicAcquireStatus Status { get; }
        public IReadOnlyList<RelicDefinition> Candidates { get; }
        public bool IsExhausted => Status == RelicAcquireStatus.PoolExhausted;
        public int FallbackGold => 0;

        public RelicCandidateResult(RelicAcquireStatus status, IReadOnlyList<RelicDefinition> candidates)
        {
            Status = status;
            Candidates = candidates ?? Array.Empty<RelicDefinition>();
        }
    }

    /// <summary>유물 추첨 및 지급 결과 (`RD-12` L01~L03). 고갈·거부 시 대체 골드 0.</summary>
    public sealed class RelicRollResult
    {
        public RelicAcquireStatus Status { get; }
        public RelicDefinition Selected { get; }
        public RunRelicRecord GrantedRecord { get; }
        public int FallbackGold => 0;

        public RelicRollResult(RelicAcquireStatus status, RelicDefinition selected, RunRelicRecord grantedRecord = null)
        {
            Status = status;
            Selected = selected;
            GrantedRecord = grantedRecord;
        }
    }

    /// <summary>
    /// 유물 소유권·획득 후보·층별 보스 풀·중복 및 고갈 처리 계약 (`RD-12` L01~L03, `RD-17` §1·§3, `RD-21` PACKAGE-04·T21-12).
    /// 유물 효과 실행 및 발동 한도(`IMP-077`)와 분리된다.
    /// </summary>
    public static class RelicAcquisition
    {
        internal static readonly RelicCatalog OfficialCatalog = RelicCatalog.CreateOfficial();
        private static readonly HashSet<string> LegacyRelicIds =
            new HashSet<string>(RelicEffects.Implemented, StringComparer.Ordinal);

        private static RelicCategory RequiredCategoryFor(RelicAcquireChannel channel) =>
            channel == RelicAcquireChannel.RunStart ? RelicCategory.Starter
            : channel == RelicAcquireChannel.BossReward ? RelicCategory.Boss
            : RelicCategory.Normal;

        private static string RequiredPoolFor(RelicAcquireChannel channel) =>
            channel == RelicAcquireChannel.RunStart ? null
            : channel == RelicAcquireChannel.BossReward ? RelicPoolIds.Boss
            : RelicPoolIds.Normal;

        private static bool MatchesRunClassForStarter(RunState run, RelicDefinition definition) =>
            !RelicIds.TryGetStarterClass(definition.Id, out string ownerClass)
            || string.IsNullOrWhiteSpace(run.StartClass)
            || string.Equals(ownerClass, run.StartClass, StringComparison.Ordinal);

        private static bool IsUnlockedForRun(RunState run, RelicDefinition definition) =>
            string.IsNullOrEmpty(definition.RequiredUnlockId)
            || (run.UnlockedRelicsAtStart != null && run.UnlockedRelicsAtStart.Contains(definition.RequiredUnlockId));

        /// <summary>
        /// 획득 가능 유물 후보를 읽기 전용으로 조회한다 (`RD-12` L01·L02).
        /// 난수·상태를 변경하지 않으며, 정의 ID 오름차순(Ordinal)으로 안정 정렬한다.
        /// </summary>
        public static RelicCandidateResult GetCandidates(
            RunState run,
            RelicCatalog catalog,
            RelicAcquireChannel channel,
            int? floorOverride = null)
        {
            if (run == null || run.Outcome != RunOutcome.InProgress)
                return new RelicCandidateResult(RelicAcquireStatus.RunNotInProgress, Array.Empty<RelicDefinition>());
            if (catalog == null)
                return new RelicCandidateResult(RelicAcquireStatus.InvalidPoolData, Array.Empty<RelicDefinition>());

            int floor = floorOverride ?? run.Floor;
            if (channel == RelicAcquireChannel.BossReward && (floor < 1 || floor > 4))
                return new RelicCandidateResult(RelicAcquireStatus.FloorIneligible, Array.Empty<RelicDefinition>());

            var requiredCategory = RequiredCategoryFor(channel);
            var requiredPool = RequiredPoolFor(channel);

            var staticPool = channel == RelicAcquireChannel.RunStart
                ? catalog.All.Where(d => d.Category == RelicCategory.Starter && string.IsNullOrEmpty(d.PoolId)).ToArray()
                : catalog.All.Where(d => d.Category == requiredCategory
                    && string.Equals(d.PoolId, requiredPool, StringComparison.Ordinal)).ToArray();

            if (staticPool.Length == 0)
                return new RelicCandidateResult(RelicAcquireStatus.InvalidPoolData, Array.Empty<RelicDefinition>());

            var candidates = channel == RelicAcquireChannel.RunStart
                ? staticPool
                    .Where(d => MatchesRunClassForStarter(run, d)
                        && IsUnlockedForRun(run, d)
                        && !run.HasRelic(d.Id))
                    .ToArray()
                : staticPool
                    .Where(d => d.IsEligibleOnFloor(floor)
                        && IsUnlockedForRun(run, d)
                        && !run.HasRelic(d.Id))
                    .ToArray();

            if (candidates.Length == 0)
            {
                // 시작 유물 풀 자체가 비어 있거나 해금 후 적격 후보가 0이면 데이터 오류 (RD-12 L02, RD-17 §1)
                var status = channel == RelicAcquireChannel.RunStart && run.Relics.Count == 0
                    ? RelicAcquireStatus.InvalidPoolData
                    : RelicAcquireStatus.PoolExhausted;
                return new RelicCandidateResult(status, Array.Empty<RelicDefinition>());
            }

            return new RelicCandidateResult(RelicAcquireStatus.Ok, candidates);
        }

        /// <summary>
        /// 적격 유물 후보 중 1개를 데이터 가중치로 결정적 추첨한다 (`RD-12` L01·L02).
        /// 후보가 없으면(고갈·층 부적격·오류) 난수를 소비하지 않고 빈 결과를 반환한다.
        /// </summary>
        public static RelicRollResult RollCandidate(
            RunState run,
            RelicCatalog catalog,
            RelicAcquireChannel channel,
            BattleRandom rng,
            int? floorOverride = null)
        {
            if (rng == null) throw new ArgumentNullException(nameof(rng));
            var candidateResult = GetCandidates(run, catalog, channel, floorOverride);
            if (candidateResult.Status != RelicAcquireStatus.Ok || candidateResult.Candidates.Count == 0)
                return new RelicRollResult(candidateResult.Status, null);

            var candidates = candidateResult.Candidates;
            int totalWeight = 0;
            for (int i = 0; i < candidates.Count; i++) totalWeight = checked(totalWeight + candidates[i].Weight);

            int roll = rng.Next(0, totalWeight);
            int acc = 0;
            RelicDefinition chosen = candidates[candidates.Count - 1];
            for (int i = 0; i < candidates.Count; i++)
            {
                acc += candidates[i].Weight;
                if (roll < acc)
                {
                    chosen = candidates[i];
                    break;
                }
            }
            return new RelicRollResult(RelicAcquireStatus.Ok, chosen);
        }

        private static bool ValidateGrant(
            RunState run,
            RelicCatalog catalog,
            string relicId,
            RelicAcquireChannel channel,
            string grantKey,
            int? floorOverride,
            out RelicDefinition def,
            out int floor,
            out RelicAcquireStatus status)
        {
            def = null;
            floor = 0;
            if (run == null || run.Outcome != RunOutcome.InProgress)
            {
                status = RelicAcquireStatus.RunNotInProgress;
                return false;
            }
            if (catalog == null)
            {
                status = RelicAcquireStatus.InvalidPoolData;
                return false;
            }
            if (string.IsNullOrWhiteSpace(relicId))
            {
                status = RelicAcquireStatus.InvalidRelicId;
                return false;
            }
            if (run.HasAppliedRelicGrantKey(grantKey))
            {
                status = RelicAcquireStatus.DuplicateGrantKey;
                return false;
            }
            if (!catalog.TryGet(relicId, out def))
            {
                status = RelicAcquireStatus.UnknownDefinition;
                return false;
            }
            if (def.Category != RequiredCategoryFor(channel))
            {
                status = RelicAcquireStatus.ChannelMismatch;
                return false;
            }
            if (channel == RelicAcquireChannel.RunStart)
            {
                if (!string.IsNullOrEmpty(def.PoolId) || def.EligibleFloors.Count > 0 || !MatchesRunClassForStarter(run, def))
                {
                    status = RelicAcquireStatus.ChannelMismatch;
                    return false;
                }
                floor = floorOverride ?? run.Floor;
            }
            else
            {
                if (!string.Equals(def.PoolId, RequiredPoolFor(channel), StringComparison.Ordinal))
                {
                    status = RelicAcquireStatus.ChannelMismatch;
                    return false;
                }
                floor = floorOverride ?? run.Floor;
                if ((channel == RelicAcquireChannel.BossReward && (floor < 1 || floor > 4)) || !def.IsEligibleOnFloor(floor))
                {
                    status = RelicAcquireStatus.FloorIneligible;
                    return false;
                }
            }
            if (!IsUnlockedForRun(run, def))
            {
                status = RelicAcquireStatus.LockedByProfileSnapshot;
                return false;
            }
            if (run.HasRelic(def.Id))
            {
                status = RelicAcquireStatus.AlreadyOwned;
                return false;
            }

            status = RelicAcquireStatus.Ok;
            return true;
        }

        /// <summary>공식 카탈로그 기준 유물 지급 가능 여부를 상태 변경 없이 사전 검증한다 (`RD-12` L01·L03).</summary>
        internal static bool CanGrant(
            RunState run,
            RelicCatalog catalog,
            string relicId,
            RelicAcquireChannel channel,
            string grantKey,
            out RelicAcquireStatus status,
            int? floorOverride = null) =>
            ValidateGrant(run, catalog, relicId, channel, grantKey, floorOverride, out _, out _, out status);

        /// <summary>
        /// 카탈로그·채널·층·해금 스냅샷·중복·지급 키를 모두 검증하고 유물을 1회 부여한다 (`RD-12` L01·L03).
        /// 실패 시 런·프로필·골드·지급 키를 바꾸지 않는다.
        /// </summary>
        public static bool TryGrant(
            RunState run,
            RelicCatalog catalog,
            string relicId,
            RelicAcquireChannel channel,
            string grantKey,
            out RunRelicRecord record,
            out RelicAcquireStatus status,
            int? floorOverride = null)
        {
            record = null;
            if (!ValidateGrant(run, catalog, relicId, channel, grantKey, floorOverride, out var def, out int floor, out status))
                return false;

            return CommitOwnership(run, def.Id, channel, grantKey, floor, out record, out status);
        }

        /// <summary>
        /// 적격 유물을 추첨해 즉시 지급한다 (`RD-12` L01~L03).
        /// 런 종료 상태·중복 지급 키·고갈·층 부적격 시 난수를 소비하지 않으며 대체 골드(0)와 임의 대체 유물을 지급하지 않는다.
        /// </summary>
        public static RelicRollResult RollAndGrant(
            RunState run,
            RelicCatalog catalog,
            RelicAcquireChannel channel,
            BattleRandom rng,
            string grantKey,
            int? floorOverride = null)
        {
            if (rng == null) throw new ArgumentNullException(nameof(rng));
            if (run == null || run.Outcome != RunOutcome.InProgress)
                return new RelicRollResult(RelicAcquireStatus.RunNotInProgress, null);
            if (run.HasAppliedRelicGrantKey(grantKey))
                return new RelicRollResult(RelicAcquireStatus.DuplicateGrantKey, null);

            var rolled = RollCandidate(run, catalog, channel, rng, floorOverride);
            if (rolled.Status != RelicAcquireStatus.Ok || rolled.Selected == null)
                return rolled;

            if (!TryGrant(run, catalog, rolled.Selected.Id, channel, grantKey, out var record, out var grantStatus, floorOverride))
                return new RelicRollResult(grantStatus, null);

            return new RelicRollResult(RelicAcquireStatus.Ok, rolled.Selected, record);
        }

        /// <summary>런 시작 시 전달된 시작 유물을 중복 없이 소유 기록과 레지스트리에 등록한다 (공식·레거시 경계 준수).</summary>
        internal static void RegisterStartingRelics(RunState run, IEnumerable<string> startRelics)
        {
            if (run == null || startRelics == null) return;
            int idx = 0;
            foreach (var relicId in startRelics)
            {
                if (string.IsNullOrWhiteSpace(relicId)) continue;
                TryAcquireForProductPath(run, relicId, RelicAcquireChannel.RunStart, $"RunStart:{idx++}:{relicId}", out _, out _);
            }
        }

        /// <summary>
        /// 기존 보상·이벤트·상점·시작 제품 경로의 유물 지급 가능 여부를 상태 변경 없이 사전 검증한다 (`RD-12` L01~L03).
        /// 공식 카탈로그에 등록된 유물은 공식 채널·층·해금·중복·지급 키 검증을 모두 적용하고,
        /// 기존 레거시 유물(`RelicEffects.Implemented`)은 호환 중복·지급 키 검증만 적용하며, 미등록 ID는 거부한다.
        /// </summary>
        internal static bool CanAcquireForProductPath(
            RunState run,
            string relicId,
            RelicAcquireChannel source,
            string grantKey,
            out RelicAcquireStatus status)
        {
            if (run == null || run.Outcome != RunOutcome.InProgress)
            {
                status = RelicAcquireStatus.RunNotInProgress;
                return false;
            }
            if (string.IsNullOrWhiteSpace(relicId))
            {
                status = RelicAcquireStatus.InvalidRelicId;
                return false;
            }
            if (OfficialCatalog.TryGet(relicId, out _))
            {
                return ValidateGrant(run, OfficialCatalog, relicId, source, grantKey, null, out _, out _, out status);
            }
            if (!LegacyRelicIds.Contains(relicId))
            {
                status = RelicAcquireStatus.UnknownDefinition;
                return false;
            }
            if (run.HasAppliedRelicGrantKey(grantKey))
            {
                status = RelicAcquireStatus.DuplicateGrantKey;
                return false;
            }
            if (run.HasRelic(relicId))
            {
                status = RelicAcquireStatus.AlreadyOwned;
                return false;
            }

            status = RelicAcquireStatus.Ok;
            return true;
        }

        /// <summary>
        /// 기존 보상·이벤트·상점·시작 제품 경로에서 유물을 획득한다 (`RD-12` L01~L03).
        /// 공식 유물은 공식 전체 검증을 거치고, 레거시 유물은 호환 경계를 유지하며, 미등록 ID는 거부한다.
        /// </summary>
        internal static bool TryAcquireForProductPath(
            RunState run,
            string relicId,
            RelicAcquireChannel source,
            string grantKey,
            out RunRelicRecord record,
            out RelicAcquireStatus status)
        {
            record = null;
            if (!CanAcquireForProductPath(run, relicId, source, grantKey, out status))
                return false;

            return CommitOwnership(run, relicId, source, grantKey, run.Floor, out record, out status);
        }

        private static bool CommitOwnership(
            RunState run,
            string relicId,
            RelicAcquireChannel source,
            string grantKey,
            int floor,
            out RunRelicRecord record,
            out RelicAcquireStatus status)
        {
            var instanceId = run.EnsureIdRegistry().IssueRelic(new StaticContentId(StaticContentKind.Relic, relicId));
            int order = checked(Math.Max(run.NextRelicAcquisitionOrder, run.Relics.Count + 1));
            run.NextRelicAcquisitionOrder = checked(order + 1);
            record = new RunRelicRecord(instanceId, relicId, source, grantKey, order, floor, run.CurrentNodeId);
            run.RecordAcquiredRelic(record, grantKey);
            status = RelicAcquireStatus.Ok;
            return true;
        }
    }
}
