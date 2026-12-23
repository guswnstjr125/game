using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>노드 종류 (`03` §2). Treasure는 Mimic 폴백 전용이고 MVP 템플릿은 만들지 않는다 (`25` §4, D-73).</summary>
    public enum NodeKind
    {
        Battle,
        Elite,
        Boss,
        Event,
        Rest,
        Shop,
        Treasure,
        Sanctuary
    }

    public enum RunMode
    {
        TwoFloors,
        FiveFloors
    }

    public enum RunOutcome
    {
        InProgress,
        Victory,
        Defeat,
        Forfeit
    }

    /// <summary>런 덱의 카드 개체 (`14` §2 CardSaveDTO). 개체 ID는 런 안에서 고유하고 전투에 들어가도 그대로다.</summary>
    public sealed class RunCard
    {
        public int InstanceId;
        public string CardId;
        public bool Upgraded;
        /// <summary>융합으로 만든 카드 (D-38).</summary>
        public bool FromFusion;
    }

    /// <summary>
    /// 런 상태 (`14` §2 SaveData의 런 부분). 저장(#47)은 이 필드를 DTO로 옮긴다.
    /// 위치는 Floor(1~) + StageIndex(0~8, 노드 − 1). 노드 시드는 저장하지 않고 <see cref="Seeds.NodeSeed"/>로 계산한다.
    /// </summary>
    public sealed class RunState
    {
        public RunState(RunMode mode = RunMode.TwoFloors)
        {
            if (mode != RunMode.TwoFloors && mode != RunMode.FiveFloors)
                throw new System.ArgumentOutOfRangeException(nameof(mode));
            Mode = mode;
            _ownedRelicRecordsView = _ownedRelicRecords.AsReadOnly();
            _appliedRelicGrantKeysView = new ReadOnlyStringSet(_appliedRelicGrantKeys);
            _completedNodeProgressionKeysView = new ReadOnlyStringSet(_completedNodeProgressionKeys);
            _completedFloorHealKeysView = new ReadOnlyStringSet(_completedFloorHealKeys);
            _temporaryMaxHpModifiersView = _temporaryMaxHpModifiers.AsReadOnly();
            _confirmedBattleRewardKeysView = new ReadOnlyStringSet(_confirmedBattleRewardKeys);
            _confirmedBattleExecutionKeysView = new ReadOnlyStringSet(_confirmedBattleExecutionKeys);
            _confirmedShopTransactionKeysView = new ReadOnlyStringSet(_confirmedShopTransactionKeys);
            _confirmedRestCauseKeysView = new ReadOnlyStringSet(_confirmedRestCauseKeys);
        }

        /// <summary>
        /// 공식 카탈로그 제품 연결 참조 (IMP-044, 메모리 런타임 전용·비영속). 외부 설정자는 없다:
        /// 런 시작 귀속(<see cref="BindOfficialCatalogAtStart"/>)과 판본을 검사하는 <see cref="AttachOfficialCatalog"/>로만 바뀐다 (IMP-049A FIX-01 F01, `01` D-106).
        /// </summary>
        public OfficialProductCatalog OfficialCatalog { get; private set; }

        /// <summary>
        /// 폐기된 융합 충전(D-03)과 레거시 메타 누계를 적용하는 런인지. 공식 런은 희생·융합·보상 계약이 따로 있어 쓰지 않는다
        /// (`IP-01` §65, `IP-07` §2 공통 #4). 레거시 화면의 런만 참이다.
        /// </summary>
        internal bool UsesLegacyProgress => OfficialCatalog == null;

        /// <summary>새 공식 런을 시작할 때 카탈로그를 연결하고 그 콘텐츠 판본을 런에 귀속한다 (`01` D-106).</summary>
        internal void BindOfficialCatalogAtStart(OfficialProductCatalog official)
        {
            if (official == null) throw new System.ArgumentNullException(nameof(official));
            OfficialCatalog = official;
            ContentFingerprint = official.ContentFingerprint;
        }

        /// <summary>
        /// 이 런이 시작된 공식 콘텐츠 판본 지문 (IMP-049A, `01` D-101~D-106, `RD-19` §10). 런 시작 때 귀속하고 복원 때 파일 값을 그대로 쓴다.
        /// 공개 설정자는 없다: 저장할 때 현재 카탈로그 값으로 다시 지정하지 않는다.
        /// </summary>
        public string ContentFingerprint { get; internal set; }
        /// <summary>
        /// 저장 복원 등 런 재개 시 공식 카탈로그를 메모리에 재연결하고 5층 공식 맵을 보장한다 (RD-19 비영속 계약, FIX-07).
        /// 공식 카탈로그와 호환되지 않는 레거시 클래스·카드·유물 ID가 있으면 연결하지 않고 예외로 차단한다 (원본 저장 삭제·변환 금지).
        /// 런에 귀속된 판본 또는 이미 연결된 카탈로그의 판본과 다른 판본은 연결하지 않는다. 런 판본을 새 판본으로 바꾸거나 새로 귀속하지 않는다
        /// (IMP-049A FIX-01 F01, `01` D-105·D-106). 거부는 런 상태를 바꾸기 전에 한다.
        /// </summary>
        public void AttachOfficialCatalog(OfficialProductCatalog official)
        {
            if (official == null) throw new System.ArgumentNullException(nameof(official));
            foreach (string edition in new[] { ContentFingerprint, OfficialCatalog?.ContentFingerprint })
            {
                if (edition != null && !string.Equals(edition, official.ContentFingerprint, System.StringComparison.Ordinal))
                    throw new System.InvalidOperationException($"런 콘텐츠 판본 {edition}과 다른 판본 카탈로그({official.ContentFingerprint ?? "null"})는 연결하지 않습니다");
            }
            if (string.IsNullOrWhiteSpace(StartClass) || !official.Classes.ContainsKey(StartClass))
                throw new System.InvalidOperationException($"공식 카탈로그와 호환되지 않는 클래스 저장입니다: {StartClass ?? "null"}");
            foreach (var card in Deck)
            {
                if (card == null || official.Cards.Get(card.CardId) == null)
                    throw new System.InvalidOperationException($"공식 카탈로그에 없는 카드 ID가 저장에 포함되어 있습니다: {card?.CardId ?? "null"}");
            }
            foreach (var relicId in Relics)
            {
                if (string.IsNullOrWhiteSpace(relicId) || !official.Relics.TryGet(relicId, out _))
                    throw new System.InvalidOperationException($"공식 카탈로그에 없는 유물 ID가 저장에 포함되어 있습니다: {relicId ?? "null"}");
            }
            OfficialCatalog = official;
            if (Map == null && Mode == RunMode.FiveFloors)
                InitializeMap();
        }
        public string RunId;
        public long RngSeed;
        public string StartClass;
        public int Floor = 1;
        public int StageIndex;
        /// <summary>런 승리 판정 층: 1단계 빌드 2 (D-66), 최종 5.</summary>
        public int LastFloor => Stage1Build ? 2 : 5;
        public RunMode Mode { get; }
        public bool Stage1Build => Mode == RunMode.TwoFloors;
        public bool RareCardsUnlocked { get; internal set; }
        public bool LegendaryCardsUnlocked { get; internal set; }
        internal bool FinalJudgmentUsed { get; set; }
        public int CurrentHp;
        public int MaxHp;
        public int Gold;
        /// <summary>클래스 시작 Crystal. 첫 전투의 첫 턴에 한 번만 적용한다.</summary>
        public int StartCrystal = RuntimePlayer.DefaultMaxCrystal;
        private System.Collections.Generic.IReadOnlyList<string> _unlockedRelicsAtStart = System.Array.Empty<string>();
        /// <summary>런 시작 시 고정한 읽기 전용 해금 유물 스냅샷 (`IMP-028`, `RD-12` L01).</summary>
        public System.Collections.Generic.IReadOnlyList<string> UnlockedRelicsAtStart
        {
            get => _unlockedRelicsAtStart;
            internal set => _unlockedRelicsAtStart = value == null
                ? (System.Collections.Generic.IReadOnlyList<string>)System.Array.Empty<string>()
                : System.Array.AsReadOnly(value
                    .Where(id => !string.IsNullOrEmpty(id))
                    .Distinct(System.StringComparer.Ordinal)
                    .OrderBy(id => id, System.StringComparer.Ordinal)
                    .ToArray());
        }
        /// <summary>정산 전까지 누적하는 메타 진행도.</summary>
        public RunMetaProgressDTO MetaProgress = new RunMetaProgressDTO();
        /// <summary>융합 충전 0~3, 층 이동 시 유지 (D-03).</summary>
        public int FusionCharge;
        public List<RunCard> Deck = new List<RunCard>();
        /// <summary>새 카드에만 발급하는 다음 개체 ID. 재사용하지 않는다 (`14` §2, D-73).</summary>
        public int NextCardInstanceId = 1;
        public List<string> Relics = new List<string>();
        /// <summary>상점 인장이 무료 갱신을 쓴 방문 노드. 레거시 RunSave는 저장하지 않고, 공식 런 저장 v4는 RD17-N08 방문당 1회를 지키려고 저장한다 (IMP-045A F-03).</summary>
        internal string ShopSealUsedNodeId;
        private readonly List<RunRelicRecord> _ownedRelicRecords = new List<RunRelicRecord>();
        private readonly System.Collections.ObjectModel.ReadOnlyCollection<RunRelicRecord> _ownedRelicRecordsView;
        private readonly HashSet<string> _appliedRelicGrantKeys = new HashSet<string>(System.StringComparer.Ordinal);
        private readonly ReadOnlyStringSet _appliedRelicGrantKeysView;
        /// <summary>런 유물 소유 상세 기록 (읽기 전용; 획득 순서·출처·지급 키, `RD-12` L03).</summary>
        public IReadOnlyList<RunRelicRecord> OwnedRelicRecords => _ownedRelicRecordsView;
        /// <summary>완료된 유물 지급 키 집합 (읽기 전용; `RD-12` L03 중복 지급 방지).</summary>
        public IReadOnlyCollection<string> AppliedRelicGrantKeys => _appliedRelicGrantKeysView;
        internal int NextRelicAcquisitionOrder = 1;

        private sealed class ReadOnlyStringSet : IReadOnlyCollection<string>
        {
            private readonly HashSet<string> _inner;
            public ReadOnlyStringSet(HashSet<string> inner) { _inner = inner; }
            public int Count => _inner.Count;
            public bool Contains(string value) => _inner.Contains(value);
            public IEnumerator<string> GetEnumerator() => _inner.GetEnumerator();
            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => _inner.GetEnumerator();
        }
        /// <summary>런 단위 유물 상태 (`14` §2). 실제 효과를 가진 유물만 갱신한다.</summary>
        public Dictionary<string, bool> RelicUsedThisRun = new Dictionary<string, bool>();
        public Dictionary<string, int> RelicCounters = new Dictionary<string, int>();
        public List<string> VisitedNodeIds = new List<string>();
        /// <summary>이벤트 노드 ID → 나온 이벤트 ID (D-69). 이벤트는 2-3에서 채운다.</summary>
        public Dictionary<string, string> NodeEventIds = new Dictionary<string, string>();
        /// <summary>공식 이벤트 고정 후보와 선택 상태. 저장 스키마에는 넣지 않는다.</summary>
        internal OfficialEventBook OfficialEvents;
        private RunOutcome _outcome = RunOutcome.InProgress;

        /// <summary>
        /// 런 결과. 진행 중에서 종료 결과로 바뀌는 순간의 시각을 활성 플레이 통계에 기록해 실제 종료 시각에 시간을 고정한다
        /// (IMP-033A PM-CHECK-01, `RD-13` U13-8). 결과 확정·정산은 <see cref="RunEndFlow"/>가 한다.
        /// </summary>
        public RunOutcome Outcome
        {
            get => _outcome;
            set
            {
                bool ending = _outcome == RunOutcome.InProgress && value != RunOutcome.InProgress;
                _outcome = value;
                if (ending) Statistics.RecordRunEnd();
            }
        }
        /// <summary>런 단위 공식 통계·플레이 시간 (`RD-13` §6, IMP-033B). 변경은 <see cref="RunStatisticsFlow"/>만 한다.</summary>
        public RunStatistics Statistics { get; } = new RunStatistics();
        /// <summary>런 시작 때 고정한 난이도 정의 ID. MVP는 기본 난이도 하나다 (`RD-13` D01·D02, IMP-033B A-03).</summary>
        public string DifficultyId { get; } = RunDifficulty.NormalId;
        /// <summary>정상 종료 뒤 한 번 고정한 결과 스냅샷 (`RD-13` §5 S01). 확정 전에는 null.</summary>
        public RunResultSnapshot ResultSnapshot => Statistics.ResultSnapshot;
        /// <summary>정상 종료 확정 (IMP-033A, `RD-13` §5 S01). 런당 1회, 확정 전 null.</summary>
        public RunEndConfirmation EndConfirmation { get; internal set; }
        /// <summary>새 런을 만들 때 `!Meta.TutorialDone` (`14` §2·§3). 1층 노드 1 희생 안내 전투 (D-32·D-76).</summary>
        public bool TutorialEnabled;
        /// <summary>안내 전투의 승리 또는 패배를 기록했다. 앱 종료·포기는 완료가 아니다 (`14` §3).</summary>
        public bool TutorialCompleted;
        public bool FreeFusionUsed;
        public bool FreeFusionPending;
        public List<string> Consumables = new List<string>();
        public int ShopRemovalsUsed;
        public ShopVisitDTO Shop;
        /// <summary>런 보유 노드 단위 지속형 버프 (`RD-10` §6 B01~B04).</summary>
        public List<RunNodeBuff> NodeBuffs = new List<RunNodeBuff>();
        /// <summary>런 현재 층에 확정된 층 단위 지속형 디버프 (`RD-10` §7 D01~D04).</summary>
        public List<RunFloorDebuff> FloorDebuffs = new List<RunFloorDebuff>();
        /// <summary>완료 처리된 노드 키 집합 (`RD-10` B03, `RD-11` P03 ② 중복 차감 방지).</summary>
        public HashSet<string> CompletedNodeKeys = new HashSet<string>(System.StringComparer.Ordinal);
        /// <summary>완료 처리된 층 이동 키 집합 (중복 층 이동 제거 방지).</summary>
        public HashSet<string> CompletedFloorTransitionKeys = new HashSet<string>(System.StringComparer.Ordinal);
        /// <summary>반영 완료된 층 디버프 원인·정산 키 집합 (`RD-10` D02·D03 중복 반영 방지).</summary>
        public HashSet<string> AppliedFloorDebuffSettlementKeys = new HashSet<string>(System.StringComparer.Ordinal);
        /// <summary>휴식 기회(정화 등)를 소비한 노드 ID 집합 (`RD-10` D04, `RD-11` P03).</summary>
        public HashSet<string> ConsumedRestNodeIds = new HashSet<string>(System.StringComparer.Ordinal);
        /// <summary>런 지속 효과 결정적 사건 기록 (`RD-10` §10, T10-25).</summary>
        public List<RunEffectEventRecord> EffectEvents = new List<RunEffectEventRecord>();
        internal int NextNodeBuffAcquisitionOrder = 1;
        internal int NextFloorDebuffSequence = 1;
        internal int NextRunEffectEventSequence = 1;
        internal int BaseMaxHp;
        internal int PermanentMaxHpDelta;
        internal bool MaxHpBaselineInitialized;
        internal int LastComputedMaxHp;
        private readonly Dictionary<string, NodeEffectConfirmation> _confirmedNodeEffects =
            new Dictionary<string, NodeEffectConfirmation>(System.StringComparer.Ordinal);
        private readonly HashSet<string> _completedNodeProgressionKeys =
            new HashSet<string>(System.StringComparer.Ordinal);
        private readonly ReadOnlyStringSet _completedNodeProgressionKeysView;
        private readonly HashSet<string> _completedFloorHealKeys =
            new HashSet<string>(System.StringComparer.Ordinal);
        private readonly ReadOnlyStringSet _completedFloorHealKeysView;
        private readonly List<RunTemporaryMaxHpModifier> _temporaryMaxHpModifiers =
            new List<RunTemporaryMaxHpModifier>();
        private readonly System.Collections.ObjectModel.ReadOnlyCollection<RunTemporaryMaxHpModifier> _temporaryMaxHpModifiersView;
        private readonly HashSet<string> _retiredTemporaryMaxHpModifierIds =
            new HashSet<string>(System.StringComparer.Ordinal);
        private readonly HashSet<string> _pendingForcedBattleNodeKeys =
            new HashSet<string>(System.StringComparer.Ordinal);
        private readonly Dictionary<string, FixedBattleReward> _fixedBattleRewards =
            new Dictionary<string, FixedBattleReward>(System.StringComparer.Ordinal);
        private readonly HashSet<string> _confirmedBattleRewardKeys =
            new HashSet<string>(System.StringComparer.Ordinal);
        private readonly ReadOnlyStringSet _confirmedBattleRewardKeysView;
        private readonly HashSet<string> _confirmedBattleExecutionKeys =
            new HashSet<string>(System.StringComparer.Ordinal);
        private readonly ReadOnlyStringSet _confirmedBattleExecutionKeysView;
        private readonly Dictionary<string, OfficialShopVisit> _officialShopVisits =
            new Dictionary<string, OfficialShopVisit>(System.StringComparer.Ordinal);
        private readonly HashSet<string> _confirmedShopTransactionKeys =
            new HashSet<string>(System.StringComparer.Ordinal);
        private readonly ReadOnlyStringSet _confirmedShopTransactionKeysView;
        private readonly HashSet<string> _shopRemovalUsedNodes =
            new HashSet<string>(System.StringComparer.Ordinal);
        private readonly Dictionary<string, OfficialRestSession> _officialRestSessions =
            new Dictionary<string, OfficialRestSession>(System.StringComparer.Ordinal);
        private readonly HashSet<string> _confirmedRestCauseKeys =
            new HashSet<string>(System.StringComparer.Ordinal);
        private readonly ReadOnlyStringSet _confirmedRestCauseKeysView;
        /// <summary>확정 완료된 공식 휴식 원인 키 집합 (읽기 전용; `RD-11` P03·§5).</summary>
        public IReadOnlyCollection<string> ConfirmedRestCauseKeys => _confirmedRestCauseKeysView;
        /// <summary>확정 완료된 공식 전투 보상 키 집합 (읽기 전용; `RD-12` S01·J01).</summary>
        public IReadOnlyCollection<string> ConfirmedBattleRewardKeys => _confirmedBattleRewardKeysView;
        /// <summary>보상 확정이 완료된 전투 실행 ID 집합 (읽기 전용; `RD-12` §8·§9 동일 실행 단위 중복 지급 방지).</summary>
        public IReadOnlyCollection<string> ConfirmedBattleExecutionKeys => _confirmedBattleExecutionKeysView;
        /// <summary>확정 완료된 공식 상점 거래·제거 키 집합 (읽기 전용; `RD-12` §6·§9).</summary>
        public IReadOnlyCollection<string> ConfirmedShopTransactionKeys => _confirmedShopTransactionKeysView;
        /// <summary>영구 런 덱 0장 도달로 패배가 확정된 원인 효과 키 (`RD-12` §6.4).</summary>
        public string EmptyDeckDefeatCauseKey { get; private set; }
        /// <summary>이번 런에서 3층 TOP 보상을 이미 수령했는지 여부 (`RD-12` R03; TOP 카드 제거 후에도 유지).</summary>
        public bool HasClaimedTopReward => !string.IsNullOrEmpty(TopRewardClaimKey);
        /// <summary>3층 TOP 보상 수령 완료 키 (`RD-12` R03).</summary>
        public string TopRewardClaimKey { get; private set; }
        /// <summary>3층 TOP 보상으로 수령한 카드 정의 ID (`RD-12` R03).</summary>
        public string ClaimedTopCardId { get; private set; }
        /// <summary>3층 TOP 보상으로 발급된 런 카드 인스턴스 ID (`RD-12` R03).</summary>
        public int? ClaimedTopCardInstanceId { get; private set; }
        /// <summary>완료 확정된 노드 진행 키 집합 (읽기 전용; `RD-11` P03 ②).</summary>
        public IReadOnlyCollection<string> CompletedNodeProgressionKeys => _completedNodeProgressionKeysView;
        /// <summary>완전 회복이 1회 적용된 층 이동 전이 키 집합 (읽기 전용; `RD-11` F01·F03).</summary>
        public IReadOnlyCollection<string> CompletedFloorHealKeys => _completedFloorHealKeysView;
        /// <summary>활성 임시 최대 HP 수정치 목록 (읽기 전용; `RD-11` F02).</summary>
        public IReadOnlyList<RunTemporaryMaxHpModifier> TemporaryMaxHpModifiers => _temporaryMaxHpModifiersView;
        private RngStreams _rngStreams;

        /// <summary>런 시드 기반 용도별 난수 스트림 (`RD-01` §7, `RD-10` B01).</summary>
        public RngStreams EnsureRngStreams() => _rngStreams ?? (_rngStreams = new RngStreams(RngSeed));

        /// <summary>
        /// 체크포인트용 난수 상태 (IMP-078, `RD-19` §6 SAVE-P1). 아직 스트림이 없으면 빈 스냅숏이다.
        /// 난수를 소비하지 않고 스트림을 만들지 않는다. 파일 저장·런 저장 스키마 연결은 IMP-045A다.
        /// </summary>
        public RngStateSnapshot CaptureRngState() =>
            _rngStreams != null ? _rngStreams.CaptureSnapshot() : new RngStreams(RngSeed).CaptureSnapshot();

        /// <summary>
        /// 체크포인트 난수 상태로 되돌린다. RunSeed가 이 런과 다르거나 스냅숏이 없으면 거부하고 기존 상태를 그대로 둔다.
        /// 확정된 후보·결과는 다시 뽑지 않는다 (저장된 값은 각 런 상태가 보유). 난수를 소비하지 않는다.
        /// </summary>
        public bool TryRestoreRngState(RngStateSnapshot snapshot, out string error)
        {
            // 같은 인스턴스 안에서 교체한다 (기존 참조도 복원 상태를 본다). RunSeed 불일치·null은 변경 없이 거부.
            return EnsureRngStreams().TryRestoreSnapshot(snapshot, out error);
        }

        /// <summary>런 시작 때 한 번 확정한 5층 맵 (`RD-11` §3 M01). 5층 런 시작 전에는 null이며 조회는 재생성하지 않는다.</summary>
        public RunMapLayout Map { get; private set; }

        /// <summary>런의 맵 용도 스트림으로 전체 맵을 한 번 만든다. 이미 있으면 거부한다 (IMP-029A).</summary>
        internal void InitializeMap()
        {
            if (Map != null) throw new System.InvalidOperationException("run map is already initialized");
            Map = RunMapLayout.Generate(EnsureRngStreams());
        }

        public int Node => StageIndex + 1;
        public string CurrentNodeId => IdAt(Floor, Node);

        /// <summary>맵이 정한 노드 ID. 맵이 없는 레거시 런만 위치로 만든다.</summary>
        internal string IdAt(int floor, int node) =>
            Map != null && floor >= 1 && floor <= RunMapLayout.FloorCount && node >= 1 && node <= RunMap.NodesPerFloor ? Map.NodeAt(floor, node).Id : NodeId(floor, node);
        public int NodeSeed => Seeds.NodeSeed(RngSeed, Floor, StageIndex);

        /// <summary>런 범위 ID 수명 레지스트리 (`RD-03` §4, `RD-18` §10, `RD-19` §5).</summary>
        public RunIdRegistry IdRegistry { get; private set; }

        /// <summary>런 ID 레지스트리를 반환한다. 미초기화 상태이면 현재 덱과 카운터를 반영해 생성한다.</summary>
        public RunIdRegistry EnsureIdRegistry()
        {
            if (IdRegistry != null) return IdRegistry;
            string effectiveRunId = string.IsNullOrWhiteSpace(RunId) ? "RUN-UNASSIGNED" : RunId;
            var registry = new RunIdRegistry(new RunLifetimeId(effectiveRunId));
            foreach (var card in Deck)
            {
                if (card != null && card.InstanceId >= 1 && !string.IsNullOrWhiteSpace(card.CardId))
                {
                    registry.RegisterCardSequence(card.InstanceId, new StaticContentId(StaticContentKind.Card, card.CardId));
                }
            }
            registry.EnsureNextCardSequenceAtLeast(NextCardInstanceId);
            IdRegistry = registry;
            return IdRegistry;
        }

        /// <summary>노드 ID `F{층}-N{노드}` (D-73).</summary>
        public static string NodeId(int floor, int node) => $"F{floor}-N{node}";

        public RunCard AddCard(string cardId, bool upgraded = false, bool fromFusion = false)
        {
            if (string.IsNullOrWhiteSpace(cardId))
                throw new System.ArgumentException("cardId must not be null or whitespace", nameof(cardId));
            int maxExisting = 0;
            foreach (var existing in Deck)
            {
                if (existing != null && existing.InstanceId > maxExisting) maxExisting = existing.InstanceId;
            }
            if (NextCardInstanceId <= maxExisting) NextCardInstanceId = maxExisting + 1;
            int instanceId = NextCardInstanceId++;
            var card = new RunCard { InstanceId = instanceId, CardId = cardId, Upgraded = upgraded, FromFusion = fromFusion };
            Deck.Add(card);
            if (IdRegistry != null)
            {
                IdRegistry.RegisterCardSequence(instanceId, new StaticContentId(StaticContentKind.Card, cardId));
                IdRegistry.EnsureNextCardSequenceAtLeast(NextCardInstanceId);
            }
            return card;
        }

        /// <summary>런이 해당 유물을 현재 보유 중인지 확인한다 (`RD-12` L03).</summary>
        public bool HasRelic(string relicId) =>
            !string.IsNullOrWhiteSpace(relicId) && Relics.Contains(relicId);

        /// <summary>해당 유물 지급 키가 이미 완료 처리되었는지 확인한다 (`RD-12` L03).</summary>
        public bool HasAppliedRelicGrantKey(string grantKey) =>
            !string.IsNullOrWhiteSpace(grantKey) && _appliedRelicGrantKeys.Contains(grantKey);

        internal void RecordAcquiredRelic(RunRelicRecord record, string grantKey)
        {
            if (!string.IsNullOrWhiteSpace(grantKey))
                _appliedRelicGrantKeys.Add(grantKey);
            Relics.Add(record.RelicId);
            _ownedRelicRecords.Add(record);
        }

        /// <summary>
        /// 공식 유물 카탈로그 기준으로 채널·층·해금 스냅샷·중복·지급 키를 모두 검증하고 유물을 획득한다 (`RD-12` L01·L03).
        /// </summary>
        public bool TryAcquireRelic(
            string relicId,
            RelicAcquireChannel source,
            out RunRelicRecord record,
            out RelicAcquireStatus status,
            string grantKey = null,
            RelicCatalog catalog = null,
            int? floorOverride = null) =>
            RelicAcquisition.TryGrant(
                this,
                catalog ?? RelicAcquisition.OfficialCatalog,
                relicId,
                source,
                grantKey,
                out record,
                out status,
                floorOverride);

        /// <summary>런 덱에서 카드를 제거하고 활성 <see cref="IdRegistry"/>에도 폐기 상태를 동기화한다.</summary>
        public bool RemoveCard(RunCard card)
        {
            if (card == null || !Deck.Remove(card)) return false;
            if (IdRegistry != null && card.InstanceId >= 1)
            {
                IdRegistry.Retire(new RunInstanceId(IdRegistry.RunId, RunInstanceKind.Card, card.InstanceId));
            }
            return true;
        }

        /// <summary>해당 노드의 효과 확정(①)이 기록되었는지 확인한다 (`RD-11` P03 ①).</summary>
        public bool HasConfirmedNodeEffect(string nodeId) =>
            !string.IsNullOrWhiteSpace(nodeId) && _confirmedNodeEffects.ContainsKey(RunProgression.NodeKey(this, nodeId));

        /// <summary>해당 노드의 효과 확정(①) 기록을 조회한다 (`RD-11` P03 ①).</summary>
        public bool TryGetConfirmedNodeEffect(string nodeId, out NodeEffectConfirmation confirmation)
        {
            if (string.IsNullOrWhiteSpace(nodeId))
            {
                confirmation = null;
                return false;
            }
            return _confirmedNodeEffects.TryGetValue(RunProgression.NodeKey(this, nodeId), out confirmation);
        }

        /// <summary>해당 노드가 이미 완료(②) 처리되었는지 확인한다 (`RD-11` P02·P03 ②).</summary>
        public bool IsNodeCompleted(string nodeId) =>
            !string.IsNullOrWhiteSpace(nodeId) && _completedNodeProgressionKeys.Contains(RunProgression.NodeKey(this, nodeId));

        internal void RecordNodeEffectConfirmation(string nodeId, NodeEffectConfirmation confirmation) =>
            _confirmedNodeEffects[RunProgression.NodeKey(this, nodeId)] = confirmation;

        internal bool MarkNodeProgressionCompleted(string nodeId) =>
            _completedNodeProgressionKeys.Add(RunProgression.NodeKey(this, nodeId));

        internal bool MarkFloorHealApplied(string transitionKey) =>
            _completedFloorHealKeys.Add(transitionKey);

        internal void SyncMaxHpBaseline()
        {
            if (!MaxHpBaselineInitialized)
            {
                BaseMaxHp = System.Math.Max(1, MaxHp);
                PermanentMaxHpDelta = 0;
                LastComputedMaxHp = BaseMaxHp;
                MaxHpBaselineInitialized = true;
                return;
            }
            if (MaxHp != LastComputedMaxHp)
            {
                PermanentMaxHpDelta += MaxHp - LastComputedMaxHp;
                LastComputedMaxHp = MaxHp;
            }
        }

        internal bool HasPendingForcedBattle(string nodeId) =>
            !string.IsNullOrWhiteSpace(nodeId) && _pendingForcedBattleNodeKeys.Contains(RunProgression.NodeKey(this, nodeId));

        internal void MarkPendingForcedBattle(string nodeId)
        {
            if (!string.IsNullOrWhiteSpace(nodeId))
                _pendingForcedBattleNodeKeys.Add(RunProgression.NodeKey(this, nodeId));
        }

        internal void ClearPendingForcedBattle(string nodeId)
        {
            if (!string.IsNullOrWhiteSpace(nodeId))
                _pendingForcedBattleNodeKeys.Remove(RunProgression.NodeKey(this, nodeId));
        }

        public bool TryGetFixedBattleReward(string nodeId, out FixedBattleReward reward)
        {
            if (string.IsNullOrWhiteSpace(nodeId))
            {
                reward = null;
                return false;
            }
            return _fixedBattleRewards.TryGetValue(RunProgression.NodeKey(this, nodeId), out reward);
        }

        internal void RecordFixedBattleReward(string nodeId, FixedBattleReward reward) =>
            _fixedBattleRewards[RunProgression.NodeKey(this, nodeId)] = reward;

        public bool HasConfirmedBattleRewardKey(string rewardKey) =>
            !string.IsNullOrWhiteSpace(rewardKey) && _confirmedBattleRewardKeys.Contains(rewardKey);

        internal bool MarkBattleRewardConfirmed(string rewardKey) =>
            !string.IsNullOrWhiteSpace(rewardKey) && _confirmedBattleRewardKeys.Add(rewardKey);

        public bool HasConfirmedBattleExecution(string battleExecutionId) =>
            !string.IsNullOrWhiteSpace(battleExecutionId)
            && _confirmedBattleExecutionKeys.Contains($"{RunId}:{battleExecutionId}");

        internal bool MarkBattleExecutionConfirmed(string battleExecutionId) =>
            !string.IsNullOrWhiteSpace(battleExecutionId)
            && _confirmedBattleExecutionKeys.Add($"{RunId}:{battleExecutionId}");

        internal void RecordTopRewardClaimed(string rewardKey, string cardId, int cardInstanceId)
        {
            TopRewardClaimKey = rewardKey;
            ClaimedTopCardId = cardId;
            ClaimedTopCardInstanceId = cardInstanceId;
        }

        public bool TryGetOfficialShopVisit(string nodeId, out OfficialShopVisit visit)
        {
            if (string.IsNullOrWhiteSpace(nodeId))
            {
                visit = null;
                return false;
            }
            return _officialShopVisits.TryGetValue(RunProgression.NodeKey(this, nodeId), out visit);
        }

        internal void RecordOfficialShopVisit(string nodeId, OfficialShopVisit visit) =>
            _officialShopVisits[RunProgression.NodeKey(this, nodeId)] = visit;

        public bool HasConfirmedShopTransaction(string transactionKey) =>
            !string.IsNullOrWhiteSpace(transactionKey) && _confirmedShopTransactionKeys.Contains(transactionKey);

        internal bool MarkShopTransactionConfirmed(string transactionKey) =>
            !string.IsNullOrWhiteSpace(transactionKey) && _confirmedShopTransactionKeys.Add(transactionKey);

        public bool HasUsedShopRemovalOnNode(string nodeId) =>
            !string.IsNullOrWhiteSpace(nodeId) && _shopRemovalUsedNodes.Contains(RunProgression.NodeKey(this, nodeId));

        internal bool MarkShopRemovalUsedOnNode(string nodeId) =>
            !string.IsNullOrWhiteSpace(nodeId) && _shopRemovalUsedNodes.Add(RunProgression.NodeKey(this, nodeId));

        public bool TryGetOfficialRestSession(string nodeId, out OfficialRestSession session)
        {
            if (string.IsNullOrWhiteSpace(nodeId))
            {
                session = null;
                return false;
            }
            return _officialRestSessions.TryGetValue(RunProgression.NodeKey(this, nodeId), out session);
        }

        internal void RecordOfficialRestSession(string nodeId, OfficialRestSession session) =>
            _officialRestSessions[RunProgression.NodeKey(this, nodeId)] = session;

        public bool HasConfirmedRestCauseKey(string causeKey) =>
            !string.IsNullOrWhiteSpace(causeKey) && _confirmedRestCauseKeys.Contains(causeKey);

        internal bool MarkRestCauseConfirmed(string causeKey) =>
            !string.IsNullOrWhiteSpace(causeKey) && _confirmedRestCauseKeys.Add(causeKey);

        internal void RecordEmptyDeckDefeat(string causeKey)
        {
            if (string.IsNullOrEmpty(EmptyDeckDefeatCauseKey))
                EmptyDeckDefeatCauseKey = causeKey;
            Outcome = RunOutcome.Defeat;
        }

        internal bool HasOrRetiredTemporaryMaxHpModifier(string modifierId) =>
            _retiredTemporaryMaxHpModifierIds.Contains(modifierId)
            || _temporaryMaxHpModifiers.Any(m => string.Equals(m.ModifierId, modifierId, System.StringComparison.Ordinal));

        internal void AddTemporaryMaxHpModifier(RunTemporaryMaxHpModifier modifier) =>
            _temporaryMaxHpModifiers.Add(modifier);

        internal void PruneExpiredBoundTemporaryMaxHpModifiers()
        {
            if (_temporaryMaxHpModifiers.Count == 0) return;
            for (int i = _temporaryMaxHpModifiers.Count - 1; i >= 0; i--)
            {
                var m = _temporaryMaxHpModifiers[i];
                if (m.BoundNodeBuffInstanceId.HasValue
                    && !NodeBuffs.Any(b => b.InstanceId.Equals(m.BoundNodeBuffInstanceId.Value)))
                {
                    _retiredTemporaryMaxHpModifierIds.Add(m.ModifierId);
                    _temporaryMaxHpModifiers.RemoveAt(i);
                }
            }
        }

        internal void ClearTemporaryMaxHpModifiersForFloor(int floor)
        {
            for (int i = _temporaryMaxHpModifiers.Count - 1; i >= 0; i--)
            {
                var m = _temporaryMaxHpModifiers[i];
                if (m.ScopeFloor <= floor || m.BoundNodeBuffInstanceId.HasValue)
                {
                    _retiredTemporaryMaxHpModifierIds.Add(m.ModifierId);
                    _temporaryMaxHpModifiers.RemoveAt(i);
                }
            }
        }

        // IMP-045A 공식 런 저장(v3) 전용 내부 조회·복원 훅. 레거시 RunSave와 분리한다.
        internal IReadOnlyDictionary<string, NodeEffectConfirmation> ConfirmedNodeEffectsRaw => _confirmedNodeEffects;
        internal IReadOnlyCollection<string> RetiredTemporaryMaxHpModifierIdsRaw => _retiredTemporaryMaxHpModifierIds;
        internal IReadOnlyCollection<string> PendingForcedBattleNodeKeysRaw => _pendingForcedBattleNodeKeys;
        internal IReadOnlyDictionary<string, FixedBattleReward> FixedBattleRewardsRaw => _fixedBattleRewards;
        internal IReadOnlyDictionary<string, OfficialShopVisit> OfficialShopVisitsRaw => _officialShopVisits;
        internal IReadOnlyCollection<string> ShopRemovalUsedNodesRaw => _shopRemovalUsedNodes;
        internal IReadOnlyDictionary<string, OfficialRestSession> OfficialRestSessionsRaw => _officialRestSessions;

        internal void RestoreMapLayout(RunMapLayout map) => Map = map;
        internal void RestoreOutcomeDirect(RunOutcome outcome) => _outcome = outcome;
        internal void RestoreIdRegistry(RunIdRegistry registry) => IdRegistry = registry;

        internal void RestoreOwnedRelicState(
            IEnumerable<RunRelicRecord> records,
            IEnumerable<string> grantKeys,
            int nextOrder)
        {
            _ownedRelicRecords.Clear();
            if (records != null) _ownedRelicRecords.AddRange(records);
            _appliedRelicGrantKeys.Clear();
            if (grantKeys != null)
            {
                foreach (var k in grantKeys) _appliedRelicGrantKeys.Add(k);
            }
            NextRelicAcquisitionOrder = nextOrder;
        }

        internal void RestoreProgressionState(
            IEnumerable<NodeEffectConfirmation> confirmations,
            IEnumerable<string> completedProgressionKeys,
            IEnumerable<string> completedFloorHealKeys,
            IEnumerable<RunTemporaryMaxHpModifier> tempMods,
            IEnumerable<string> retiredTempModIds,
            IEnumerable<string> pendingForcedBattleKeys)
        {
            _confirmedNodeEffects.Clear();
            if (confirmations != null)
            {
                foreach (var c in confirmations)
                    _confirmedNodeEffects[RunProgression.NodeKey(this, c.NodeId)] = c;
            }
            _completedNodeProgressionKeys.Clear();
            if (completedProgressionKeys != null)
            {
                foreach (var k in completedProgressionKeys) _completedNodeProgressionKeys.Add(k);
            }
            _completedFloorHealKeys.Clear();
            if (completedFloorHealKeys != null)
            {
                foreach (var k in completedFloorHealKeys) _completedFloorHealKeys.Add(k);
            }
            _temporaryMaxHpModifiers.Clear();
            if (tempMods != null) _temporaryMaxHpModifiers.AddRange(tempMods);
            _retiredTemporaryMaxHpModifierIds.Clear();
            if (retiredTempModIds != null)
            {
                foreach (var k in retiredTempModIds) _retiredTemporaryMaxHpModifierIds.Add(k);
            }
            _pendingForcedBattleNodeKeys.Clear();
            if (pendingForcedBattleKeys != null)
            {
                foreach (var k in pendingForcedBattleKeys) _pendingForcedBattleNodeKeys.Add(k);
            }
        }

        internal void RestoreConfirmedCandidatesAndKeys(
            IEnumerable<FixedBattleReward> rewards,
            IEnumerable<string> confirmedRewardKeys,
            IEnumerable<string> confirmedBattleExecKeys,
            string topClaimKey,
            string topCardId,
            int? topCardInstanceId,
            string emptyDeckCauseKey,
            IEnumerable<OfficialShopVisit> shopVisits,
            IEnumerable<string> confirmedShopTxKeys,
            IEnumerable<string> shopRemovalUsedNodes,
            IEnumerable<OfficialRestSession> restSessions,
            IEnumerable<string> confirmedRestCauseKeys)
        {
            _fixedBattleRewards.Clear();
            if (rewards != null)
            {
                foreach (var r in rewards)
                    _fixedBattleRewards[RunProgression.NodeKey(this, r.NodeId)] = r;
            }
            _confirmedBattleRewardKeys.Clear();
            if (confirmedRewardKeys != null)
            {
                foreach (var k in confirmedRewardKeys) _confirmedBattleRewardKeys.Add(k);
            }
            _confirmedBattleExecutionKeys.Clear();
            if (confirmedBattleExecKeys != null)
            {
                foreach (var k in confirmedBattleExecKeys) _confirmedBattleExecutionKeys.Add(k);
            }
            TopRewardClaimKey = topClaimKey;
            ClaimedTopCardId = topCardId;
            ClaimedTopCardInstanceId = topCardInstanceId;
            EmptyDeckDefeatCauseKey = emptyDeckCauseKey;
            _officialShopVisits.Clear();
            if (shopVisits != null)
            {
                foreach (var v in shopVisits)
                    _officialShopVisits[RunProgression.NodeKey(this, v.NodeId)] = v;
            }
            _confirmedShopTransactionKeys.Clear();
            if (confirmedShopTxKeys != null)
            {
                foreach (var k in confirmedShopTxKeys) _confirmedShopTransactionKeys.Add(k);
            }
            _shopRemovalUsedNodes.Clear();
            if (shopRemovalUsedNodes != null)
            {
                foreach (var k in shopRemovalUsedNodes) _shopRemovalUsedNodes.Add(k);
            }
            _officialRestSessions.Clear();
            if (restSessions != null)
            {
                foreach (var s in restSessions)
                    _officialRestSessions[RunProgression.NodeKey(this, s.NodeId)] = s;
            }
            _confirmedRestCauseKeys.Clear();
            if (confirmedRestCauseKeys != null)
            {
                foreach (var k in confirmedRestCauseKeys) _confirmedRestCauseKeys.Add(k);
            }
        }
    }

    /// <summary>층당 9노드 단일 경로 (`03` §2, D-11). 1단계 빌드는 2층 노드 6도 이벤트 (D-34).</summary>
    public static class RunMap
    {
        public const int NodesPerFloor = 9;
        /// <summary>융합 충전 +1 노드 (D-03·D-73).</summary>
        public static bool GivesFusionCharge(int node) => node % 3 == 0;

        public static NodeKind KindOf(int floor, int node, bool stage1Build)
        {
            switch (node)
            {
                case 1:
                case 2:
                case 4:
                case 7: return NodeKind.Battle;
                case 3: return NodeKind.Event;
                case 5: return NodeKind.Elite;
                case 6: return floor == 1 || stage1Build ? NodeKind.Event : NodeKind.Shop;
                case 8: return NodeKind.Rest;
                case 9: return NodeKind.Boss;
                default: throw new System.ArgumentOutOfRangeException(nameof(node), "node is 1~9");
            }
        }

        /// <summary>현재 런의 노드 종류. F3-N3은 노드 시드 첫 추첨으로 이벤트/성소를 고른다 (`03` §5, D-62).</summary>
        public static NodeKind KindOf(RunState run)
        {
            if (run == null) throw new System.ArgumentNullException(nameof(run));
            return KindOf(run, run.Floor, run.Node);
        }

        /// <summary>특정 런 맵 칸의 종류. 공식 카탈로그가 결합된 런은 공식 45슬롯 맵(`RunMapLayout`)을 권위 기준으로 사용하고, 레거시 런은 기존 고정·성소 규칙을 유지한다.</summary>
        public static NodeKind KindOf(RunState run, int floor, int node)
        {
            if (run == null) throw new System.ArgumentNullException(nameof(run));
            if (run.OfficialCatalog != null && run.Map != null)
                return run.Map.KindAt(floor, node);
            if (!run.Stage1Build && floor == 3 && node == 3)
            {
                int seed = Seeds.NodeSeed(run.RngSeed, floor, node - 1);
                return new BattleRandom(seed).Chance(0.5) ? NodeKind.Sanctuary : NodeKind.Event;
            }
            return KindOf(floor, node, run.Stage1Build);
        }

        internal static bool IsSanctuaryBranchNode(RunState run) =>
            run != null && !run.Stage1Build && run.Floor == 3 && run.Node == 3;

        /// <summary>데이터의 노드 종류 문자열. Mimic은 Treasure로 폴백한다 (`25` §4, PROG-04). 모르는 값은 예외.</summary>
        public static NodeKind Parse(string s)
        {
            switch (s)
            {
                case "Battle": return NodeKind.Battle;
                case "Elite": return NodeKind.Elite;
                case "Boss": return NodeKind.Boss;
                case "Event": return NodeKind.Event;
                case "Rest": return NodeKind.Rest;
                case "Shop": return NodeKind.Shop;
                case "Sanctuary": return NodeKind.Sanctuary;
                case "Treasure":
                case "Mimic": return NodeKind.Treasure;
                default: throw new System.ArgumentException($"unknown node kind '{s}'");
            }
        }
    }

    /// <summary>3층 노드 3 융합 성소 (`03` §5, D-03·D-62). 무료 융합권을 지급하고 노드를 완료한다.</summary>
    public static class SanctuaryFlow
    {
        public static bool Visit(RunState run)
        {
            if (run == null || run.Outcome != RunOutcome.InProgress || run.CurrentHp <= 0 || run.Stage1Build
                || RunMap.KindOf(run) != NodeKind.Sanctuary || run.FreeFusionUsed || run.FreeFusionPending
                || run.VisitedNodeIds.Contains(run.CurrentNodeId) || run.IsNodeCompleted(run.CurrentNodeId)) return false;
            string nodeId = run.CurrentNodeId;
            run.FreeFusionUsed = true;
            run.FreeFusionPending = true;
            RunProgression.RecordProductEffectConfirmation(run, nodeId, $"Sanctuary:{nodeId}:Visit", "Sanctuary");
            return RunProgression.TryCompleteNode(run, run.RunId, nodeId, out _);
        }
    }

    /// <summary>런 진행: 새 런, 노드 완료(충전·층 이동·승리, D-03·D-66), 포기.</summary>
    public static class RunFlow
    {
        public static RunState NewRun(string runId, long rngSeed, string startClass, int maxHp, IEnumerable<string> startDeck, IEnumerable<string> startRelics, bool tutorialEnabled = false, RunMode mode = RunMode.TwoFloors, MetaSaveDTO meta = null)
        {
            ClassSelectionFlow.RequireMvpClass(startClass, nameof(startClass));
            var run = new RunState(mode) { RunId = runId, RngSeed = rngSeed, StartClass = startClass, MaxHp = maxHp, CurrentHp = maxHp, TutorialEnabled = tutorialEnabled };
            run.SyncMaxHpBaseline();
            run.EnsureIdRegistry();
            if (!run.Stage1Build)
            {
                run.RareCardsUnlocked = meta?.UnlockedCards?.Contains("UNL_CARD_RARE_T1") == true;
                run.LegendaryCardsUnlocked = meta?.UnlockedCards?.Contains("UNL_CARD_LEG") == true;
                run.UnlockedRelicsAtStart = meta?.UnlockedRelics == null ? new List<string>() : meta.UnlockedRelics.Distinct().OrderBy(id => id, System.StringComparer.Ordinal).ToList();
            }
            foreach (var id in startDeck) run.AddCard(id);
            RelicAcquisition.RegisterStartingRelics(run, startRelics);
            return run;
        }

        /// <summary>
        /// 현재 노드를 완료한다. 노드 3·6·9는 종류와 상관없이 충전 +1(최대 3). 노드 9 뒤 다음 층 노드 1, 마지막 층이면 승리 (D-66, `RD-11` P03·F01~F03).
        /// 보상 확정(2-2)·이벤트(2-3)는 이 호출 전에 끝낸다.
        /// </summary>
        public static void CompleteNode(RunState run) =>
            RunProgression.CompleteCurrentNodeLegacy(run);

        /// <summary>런 ID·대상 노드 ID·효과 확정(①)을 검증해 노드를 1회 완료한다 (`RD-11` P02·P03·F01~F03).</summary>
        public static bool TryCompleteNode(RunState run, string expectedRunId, string expectedNodeId, out NodeCompletionResult result) =>
            RunProgression.TryCompleteNode(run, expectedRunId, expectedNodeId, out result);

        public static void Forfeit(RunState run)
        {
            if (run.Outcome == RunOutcome.InProgress) run.Outcome = RunOutcome.Forfeit;
        }
    }

    /// <summary>
    /// 런 → 전투, 전투 → 런 (`14` §2·§3, D-61·D-72·D-73).
    /// </summary>
    public static class RunBattle
    {
        /// <summary>
        /// 현재 노드의 전투를 만든다. 노드 시드의 전투 난수에서 먼저 엘리트 A/B, 그다음 Wave 2를 굴리고(D-73) 같은 난수로 덱을 섞는다.
        /// 적은 Enemies_Master × 스테이지 인덱스 스케일, 보스는 그대로 (`16` §2).
        /// </summary>
        public static BattleContext Start(RunState run, GameDataLoadResult data)
        {
            var ctx = NewContext(run, data);
            var variants = data.Encounters.Variants(run.Floor, run.Node);
            if (variants.Count == 0) throw new System.InvalidOperationException($"no encounter for {run.CurrentNodeId}");
            var enc = variants.Count > 1 && ctx.Random.Chance(0.5) ? variants[1] : variants[0];
            bool wave2 = enc.Waves.Count > 1 && ctx.Random.Chance(0.5);
            ctx.IsTutorial = IsTutorialBattle(run);
            AttachPlayer(run, data, ctx, ctx.IsTutorial);
            EncounterFactory.Spawn(ctx, enc, wave2, run.StageIndex);
            return ctx;
        }

        /// <summary>
        /// 영혼 감옥 강제 전투 (D-68): 그 층 노드 1 A/Wave 1 편성, 이벤트 위치의 스테이지 인덱스·노드 시드. 튜토리얼 없음.
        /// 승리 뒤 RewardFlow.ForBattle(run, NodeKind.Battle, …)로 일반 전투 보상 1회 (D-75 보상 난수).
        /// </summary>
        public static BattleContext StartForced(RunState run, GameDataLoadResult data)
        {
            var ctx = NewContext(run, data, forced: true);
            var enc = data.Encounters.Variants(run.Floor, 1).FirstOrDefault(e => e.Variant == "A")
                ?? throw new System.InvalidOperationException($"no F{run.Floor}-N1 A encounter");
            AttachPlayer(run, data, ctx);
            EncounterFactory.Spawn(ctx, enc, false, run.StageIndex);
            return ctx;
        }

        /// <summary>
        /// IMP-076 영혼 감옥 공식 특수 전투 (`RD-12` §8): 진입 체크포인트에 고정한 편성·Wave·시드로 이벤트 노드 아래 새 전투 세션을 연다. 튜토리얼 없음.
        /// 초기화가 실패하면 만든 세션을 닫고 예외를 다시 던진다. 진입 검증과 체크포인트는 <see cref="SpecialEventBattle.TryStart"/>가 맡는다.
        /// </summary>
        internal static BattleContext StartSpecialEvent(RunState run, GameDataLoadResult data, Encounter encounter, bool includeSecondWave, int seed)
        {
            BattleContext ctx = null;
            try
            {
                ctx = NewContext(run, data, forced: true, seed: seed);
                AttachPlayer(run, data, ctx);
                EncounterFactory.Spawn(ctx, encounter, includeSecondWave, run.StageIndex);
                return ctx;
            }
            catch
            {
                if (ctx != null && !ctx.IsSessionClosed)
                {
                    try { ctx.CloseSession(); }
                    catch (System.InvalidOperationException) { }
                }
                throw;
            }
        }

        /// <summary>
        /// IMP-044 공식 카탈로그 전투 진입점 (`RD-18` §6.15, IMP-087 인수 계약).
        /// 공식 인카운터·적 25·보스 5·카드 182·특성·융합·진화·성전 압박을 연결한다.
        /// 초기화가 실패하면 할당한 <see cref="BattleIdRegistry"/>를 즉시 닫고 예외를 던지며, 부분 초기화 전투·레지스트리 재사용·레거시 자동 대체를 금지한다.
        /// </summary>
        public static BattleContext StartOfficial(RunState run, OfficialProductCatalog official, string encounterId = null, int? seed = null)
        {
            if (run == null) throw new System.ArgumentNullException(nameof(run));
            if (official == null) throw new System.ArgumentNullException(nameof(official));
            if (run.Outcome != RunOutcome.InProgress)
                throw new System.InvalidOperationException("run has ended: " + run.Outcome);
            ClassSelectionFlow.RequireMvpClass(run.StartClass, nameof(run.StartClass));

            string resolvedEncounterId = !string.IsNullOrWhiteSpace(encounterId)
                ? encounterId
                : official.EncounterIdAt(run.Floor, run.Node);
            return CreateOfficialBattleCore(run, official, resolvedEncounterId, seed ?? run.NodeSeed, forced: false);
        }

        /// <summary>
        /// IMP-044 영혼 감옥 공식 특수 전투 진입점 (`RD-12` §8, `RD-18` §6.16): 해당 층 `ENC.F{floor}.N3` 공식 인카운터를 연결한다.
        /// </summary>
        public static BattleContext StartOfficialSpecialEvent(RunState run, OfficialProductCatalog official, int seed)
        {
            if (run == null) throw new System.ArgumentNullException(nameof(run));
            if (official == null) throw new System.ArgumentNullException(nameof(official));
            if (run.Outcome != RunOutcome.InProgress)
                throw new System.InvalidOperationException("run has ended: " + run.Outcome);
            ClassSelectionFlow.RequireMvpClass(run.StartClass, nameof(run.StartClass));

            string encounterId = $"ENC.F{run.Floor}.N3";
            return CreateOfficialBattleCore(run, official, encounterId, seed, forced: true);
        }

        private static BattleContext CreateOfficialBattleCore(
            RunState run,
            OfficialProductCatalog official,
            string encounterId,
            int seed,
            bool forced)
        {
            var battleIds = run.EnsureIdRegistry().BeginBattleSession();
            BattleContext ctx = null;
            try
            {
                ctx = OfficialCombatSession.Create(official.Raw, encounterId, seed, battleIds);
                ctx.Cards = official.Cards;
                ctx.FinalJudgmentUsed = run.FinalJudgmentUsed;
                ctx.Fusion = official.Fusion;
                ctx.Evolution = official.Evolutions;
                ctx.BattleNodeId = run.CurrentNodeId;
                ctx.IsTutorial = !forced && IsTutorialBattle(run);
                if (forced) ctx.BattleNodeKind = NodeKind.Battle;
                AttachPlayerWithCards(run, official.Cards, ctx, tutorial: false);
                RunStatisticsFlow.NoteBattleEntry(run);
                return ctx;
            }
            catch
            {
                if (ctx != null && !ctx.IsSessionClosed)
                {
                    try { ctx.CloseSession(); }
                    catch (System.InvalidOperationException) { }
                }
                if (battleIds.IsActive)
                {
                    try { battleIds.EndSession(); }
                    catch (System.InvalidOperationException) { }
                }
                throw;
            }
        }

        /// <summary>D-32 첫 턴 고정 손패: 파편·뼈 병사·굶주린 구울·영혼 추출·피의 의식.</summary>
        public static readonly IReadOnlyList<string> TutorialHand = new[] { "NEU_MON_001", "NEC_MON_001", "NEC_MON_002", "NEC_SKL_001", "NEC_ACT_001" };

        /// <summary>이 노드가 희생 안내 전투인가: 1층 노드 1, 안내 켜짐, 아직 완료 아님 (D-32·D-76).</summary>
        public static bool IsTutorialBattle(RunState run) => run.TutorialEnabled && !run.TutorialCompleted && run.Floor == 1 && run.Node == 1;

        private static BattleContext NewContext(RunState run, GameDataLoadResult data, bool forced = false, int? seed = null)
        {
            if (run.Outcome != RunOutcome.InProgress)
                throw new System.InvalidOperationException("run has ended: " + run.Outcome); // 종료 런의 새 전투 없음 (IMP-033A)
            ClassSelectionFlow.RequireMvpClass(run.StartClass, nameof(run.StartClass));
            var ctx = new BattleContext(seed ?? run.NodeSeed)
            {
                Cards = data.Cards,
                FinalJudgmentUsed = run.FinalJudgmentUsed,
                EnemyKits = data.EnemyKits,
                BossPatterns = data.BossPatterns,
                Fusion = data.Fusion,
                BattleFloor = run.Floor,
                BattleNodeId = run.CurrentNodeId,
                BattleNodeKind = forced ? NodeKind.Battle : RunMap.KindOf(run)
            };
            ctx.AttachIdRegistry(run.EnsureIdRegistry().BeginBattleSession());
            RunStatisticsFlow.NoteBattleEntry(run);
            return ctx;
        }

        private static void AttachPlayer(RunState run, GameDataLoadResult data, BattleContext ctx, bool tutorial = false) =>
            AttachPlayerWithCards(run, data.Cards, ctx, tutorial);

        private static void AttachPlayerWithCards(RunState run, CardCatalog cardCatalog, BattleContext ctx, bool tutorial = false)
        {
            var cards = run.Deck.OrderBy(c => c.InstanceId).Select(c =>
            {
                var def = cardCatalog.Get(c.CardId) ?? throw new System.InvalidOperationException($"card definition not found: {c.CardId}");
                var rc = def.CreateCard(c.InstanceId, c.Upgraded);
                rc.IsFromRunDeck = true;
                rc.FromFusion = c.FromFusion;
                return rc;
            }).ToList();
            // 안내 전투: 고정 5장은 그 카드 ID의 첫 개체, 나머지는 섞는다. 고정 5장을 뽑을 더미 맨 위에 둬 첫 턴 드로우가 그 5장이다 (D-76)
            var fixedHand = new List<RuntimeCard>();
            if (tutorial)
            {
                foreach (var id in TutorialHand)
                {
                    var first = cards.Where(c => c.CardId == id && !fixedHand.Contains(c)).OrderBy(c => c.InstanceId).FirstOrDefault();
                    if (first != null) fixedHand.Add(first);
                }
            }
            var deck = new RuntimeDeck(cards.Where(c => !fixedHand.Contains(c)), ctx.Random)
            {
                MinNextInstanceId = run.NextCardInstanceId,
                ReserveRunInstanceId = minimum =>
                {
                    if (!ctx.Ids.IsActive) throw new System.InvalidOperationException("battle session has ended");
                    int sequence = run.IdRegistry.ReserveCardSequence(System.Math.Max(minimum, run.NextCardInstanceId));
                    run.NextCardInstanceId = run.IdRegistry.NextCardSequence;
                    return sequence;
                }
            };
            deck.PlaceOnTop(fixedHand);
            ctx.Player = new RuntimePlayer("P", run.MaxHp, deck, run.StartClass)
            {
                CurrentHP = run.CurrentHp,
                FusionCharge = run.FusionCharge,
                FreeFusionAvailable = run.FreeFusionPending
            };
            ctx.Relics.AddRange(run.Relics);
            foreach (var pair in run.RelicUsedThisRun) ctx.RelicUsedThisRun[pair.Key] = pair.Value;
            ctx.AttachRunPersistentEffects(run);
            RelicEffects.Attach(ctx); // 플레이어를 넣은 뒤 (낡은 뼈조각이 Crystal 사용을 구독)
        }

        /// <summary>
        /// 전투 중 런 포기 (`RD-05` §13.6, RD05-L03·L06). 기존 <see cref="RunFlow.Forfeit"/>와 같은 결과(<c>RunOutcome.Forfeit</c>)를 한 번만 기록한다.
        /// 전투 요청이 허용되지 않으면 런 결과는 바뀌지 않는다. 승리 보상·정상 전투 정산·이어하기 대상은 없다.
        /// </summary>
        public static BattleAbandonStatus Forfeit(RunState run, BattleContext ctx)
        {
            if (run == null) throw new System.ArgumentNullException(nameof(run));
            if (ctx == null) throw new System.ArgumentNullException(nameof(ctx));
            if (run.Outcome != RunOutcome.InProgress) return BattleAbandonStatus.RunNotInProgress;
            return ctx.Abandon(() =>
            {
                RunStatisticsFlow.ApplyAbandonedBattle(run, ctx); // 포기 전 정착한 JU의 처치만 런 기록 (`RD-13` §5 S01·§6.1, IMP-033B)
                RunFlow.Forfeit(run);
            });
        }

        /// <summary>
        /// 전투 결과를 런에 반영한다. HP·충전은 항상, 융합 결과는 승리일 때만 개체 ID로 (D-73). 패배면 런 패배.
        /// 비상 중단은 정상 승패 정산·메타 누적·런 진행을 하지 않는다 (`RD-01` §6.3, IMP-006).
        /// 전투 중 소멸·버림은 런 덱에 반영하지 않는다 (`14` §2).
        /// </summary>
        public static void Finish(RunState run, BattleContext ctx)
        {
            if (ctx.IsAbandoned) return; // 포기한 전투는 정상 정산·보상이 없다 (RD05-L08)
            if (ctx.Outcome == BattleOutcome.None) throw new System.InvalidOperationException("battle is not over");
            if (ctx.Outcome == BattleOutcome.EmergencyStopped || ctx.Queue.EmergencyStopped)
            {
                ctx.EvaluateOutcome();
                ctx.CloseSession();
                return;
            }
            if (ctx.RunSettlementApplied) return;
            run.CurrentHp = System.Math.Max(0, ctx.Player.CurrentHP);
            if (run.UsesLegacyProgress) AddLegacyProgress(run, ctx);
            run.FinalJudgmentUsed = ctx.FinalJudgmentUsed;
            run.RelicUsedThisRun = new Dictionary<string, bool>(ctx.RelicUsedThisRun);
            if (ctx.IsTutorial && ctx.Outcome != BattleOutcome.None) run.TutorialCompleted = true; // 승리·패배 기록 (`14` §3)
            RunStatisticsFlow.ApplySettledBattle(run, ctx); // 정상 정산된 처치만 런 통계로 (`RD-13` §6.1, IMP-033B)
            if (ctx.Outcome == BattleOutcome.Defeat)
            {
                run.Outcome = RunOutcome.Defeat;
                run.FreeFusionPending = false;
                ctx.RunSettlementApplied = true;
                ctx.CloseSession();
                return;
            }
            run.FreeFusionPending = false;
            RunPersistentEffects.SettleBattleFloorDebuffs(run, ctx);
            foreach (var f in ctx.FusionHistory)
            {
                run.Deck.RemoveAll(c => c.InstanceId == f.MaterialAInstance || c.InstanceId == f.MaterialBInstance);
                run.Deck.Add(new RunCard { InstanceId = f.ResultInstance, CardId = f.Result, FromFusion = true });
                run.NextCardInstanceId = System.Math.Max(run.NextCardInstanceId, f.ResultInstance + 1);
                if (run.IdRegistry != null)
                {
                    run.IdRegistry.Retire(new RunInstanceId(run.IdRegistry.RunId, RunInstanceKind.Card, f.MaterialAInstance));
                    run.IdRegistry.Retire(new RunInstanceId(run.IdRegistry.RunId, RunInstanceKind.Card, f.MaterialBInstance));
                    run.IdRegistry.RegisterCardSequence(f.ResultInstance, new StaticContentId(StaticContentKind.Card, f.Result));
                    run.IdRegistry.EnsureNextCardSequenceAtLeast(run.NextCardInstanceId);
                }
            }
            // 공식 맵 5층 최종 보스는 보상이 없으므로(`RD-12` §2) 정상 승리 정산이 그 노드의 효과 ①이다 (`RD-11` P03 보스 행, F03).
            // 이 기록이 없으면 제품 경로에서 최종 보스 노드를 완료할 수 없다 (IMP-035). 일반·정예·1~4층 보스는 보상 확정이 ①을 기록한다.
            if (IsCurrentOfficialFinalBossSession(run, ctx))
                RunProgression.RecordProductEffectConfirmation(run, run.CurrentNodeId, $"Battle:{run.CurrentNodeId}:FinalBossVictory", "FinalBossVictory");
            ctx.RunSettlementApplied = true;
            ctx.CloseSession();
        }

        /// <summary>레거시 런의 남은 융합 충전과 메타 목표 누계 (`41` §4.1).</summary>
        private static void AddLegacyProgress(RunState run, BattleContext ctx)
        {
            run.FusionCharge = ctx.Player.FusionCharge;
            run.MetaProgress.TotalSacrifice += ctx.MetaSacrifices;
            run.MetaProgress.TotalFusion += ctx.FusionHistory.Count;
            run.MetaProgress.TotalExecuteKill += ctx.MetaExecuteKills;
            run.MetaProgress.TotalBurnDamage += ctx.MetaBurnDamage;
            run.MetaProgress.TotalPoisonDamage += ctx.MetaPoisonDamage;
            run.MetaProgress.CardsPlayed += ctx.MetaCardsPlayed;
            run.MetaProgress.ZeroCostCardsPlayed += ctx.MetaZeroCostCardsPlayed;
            if (run.Floor <= 2 && ctx.MetaNonSacrificeAllyDeaths > 0) run.MetaProgress.NoAllyDeathThroughFloor2 = false;
            if (ctx.MetaBossKilledOnFirstTurn) run.MetaProgress.BossKilledOnFirstTurn = true;
        }

        /// <summary>
        /// 이 런·현재 노드(공식 맵 최종 층 보스)에서 가장 최근에 연 전투 세션인지 확인한다.
        /// 다른 런의 세션이나 같은 노드의 이전 세션은 효과 ①을 기록하지 않는다 (IMP-035 PM-CHECK-01).
        /// </summary>
        private static bool IsCurrentOfficialFinalBossSession(RunState run, BattleContext ctx)
        {
            if (run.Map == null || run.Floor < run.LastFloor || run.Map.KindAt(run.Floor, run.Node) != NodeKind.Boss) return false;
            if (ctx.BattleNodeKind != NodeKind.Boss || ctx.BattleFloor != run.Floor
                || !string.Equals(ctx.BattleNodeId, run.CurrentNodeId, System.StringComparison.Ordinal)) return false;
            var registry = run.IdRegistry;
            var session = ctx.SessionId;
            return registry != null && session.IsValid
                && session.RunId.Equals(registry.RunId)
                && session.SessionSequence == registry.NextBattleSessionSequence - 1;
        }
    }

    /// <summary>Encounters 편성 → 적 배치 (D-61·D-72). 첫 Wave는 칸에, 다음 Wave는 예약.</summary>
    public static class EncounterFactory
    {
        public static void Spawn(BattleContext ctx, Encounter enc, bool includeWave2, int stageIndex)
        {
            bool bossFight = RunMap.Parse(enc.NodeType) == NodeKind.Boss;
            int id = 0;
            bool first = true;
            bool bossPlaced = false;
            foreach (var kv in enc.Waves)
            {
                if (kv.Key >= 2 && !includeWave2) continue;
                var enemies = new List<RuntimeEnemy>();
                foreach (var (eid, count) in kv.Value)
                {
                    var stats = ctx.EnemyKits?.SpawnStats(eid) ?? throw new System.InvalidOperationException($"no Enemies_Master stats for {eid}");
                    for (int i = 0; i < count; i++)
                    {
                        bool asBossBody = bossFight && first && !bossPlaced;
                        var (hp, atk, def) = EnemyScaler.Scale(stats.hp, stats.atk, stats.def, stageIndex, asBossBody);
                        enemies.Add(new RuntimeEnemy($"E{++id}", eid, hp, atk, def, asBossBody));
                        if (asBossBody) bossPlaced = true;
                    }
                }
                if (first)
                {
                    if (bossFight)
                    {
                        foreach (var e in enemies)
                        {
                            if (e.IsBoss)
                            {
                                if (!ctx.Field.PlaceBoss(e, ctx))
                                    throw new System.InvalidOperationException("failed to place independent boss body");
                            }
                            else if (!ctx.Field.PlaceEnemy(e, null, ctx))
                                throw new System.InvalidOperationException("failed to place enemy minion on 4-slot field");
                        }
                    }
                    else
                    {
                        // RD-04 §6.1 / IMP-015: 일반·정예 편성은 앞 4마리 초기 배치, 5~10번째는 공식 적 대기열에 적재한다.
                        ctx.InitializeEnemyFormation(enemies);
                    }
                    first = false;
                }
                else ctx.QueueWave(enemies.ToArray());
            }
        }

        /// <summary>
        /// 공식 단일 편성 목록(일반·정예 1~10마리 또는 보스전)을 전투에 배치·대기열 초기화한다 (`RD-04` §6.1, `IMP-015`).
        /// </summary>
        public static void SpawnFormation(
            BattleContext ctx,
            IReadOnlyList<(string enemyId, int count)> formation,
            int stageIndex,
            bool bossFight = false)
        {
            if (ctx == null) throw new System.ArgumentNullException(nameof(ctx));
            if (formation == null || formation.Count == 0)
                throw new System.ArgumentException("formation must not be empty", nameof(formation));
            var enemies = new List<RuntimeEnemy>();
            int id = 0;
            bool bossPlaced = false;
            foreach (var (eid, count) in formation)
            {
                var stats = ctx.EnemyKits?.SpawnStats(eid) ?? throw new System.InvalidOperationException($"no Enemies_Master stats for {eid}");
                for (int i = 0; i < count; i++)
                {
                    bool asBossBody = bossFight && !bossPlaced;
                    var (hp, atk, def) = EnemyScaler.Scale(stats.hp, stats.atk, stats.def, stageIndex, asBossBody);
                    enemies.Add(new RuntimeEnemy($"E{++id}", eid, hp, atk, def, asBossBody));
                    if (asBossBody) bossPlaced = true;
                }
            }
            ctx.InitializeEnemyFormation(enemies);
        }
    }
}
