using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace DarkLegion.Core
{
    /// <summary>공식 런 저장(v4) 데이터가 손상됐거나 계약에 맞지 않을 때 던진다 (`RD-19` §9·§10). 복원 거부이며 패배가 아니다.</summary>
    public sealed class OfficialRunSaveFormatException : FormatException
    {
        public OfficialRunSaveFormatException(string message) : base(message) { }
        public OfficialRunSaveFormatException(string message, Exception inner) : base(message, inner) { }
    }

    /// <summary>공식 런 저장(v4) 체크포인트 단계 (`RD-19` §2·§4). 전투 중간 상태는 저장하지 않는다.</summary>
    public enum OfficialRunSavePhase
    {
        Map = 0,
        BattleEntry = 1,
        RewardPending = 2,
        ShopOpen = 3,
        EventPending = 4,
        RestPending = 5,
        SettlementPending = 6
    }

    /// <summary>공식 런 저장(v4) 덱 카드 항목 (`RD-19` §5). 레거시 UpgradeLevel은 포함하지 않는다.</summary>
    public sealed class OfficialRunCardDTO
    {
        public int InstanceId;
        public string CardId;
        public bool FromFusion;
    }

    /// <summary>공식 런 저장(v4) 5층 45노드 단일 경로 맵 상태 (`RD-19` §4, FIX-05).</summary>
    public sealed class OfficialRunMapDTO
    {
        public int RuleVersion = RunMapLayout.RuleVersion;
        public List<int> MidRestPositions = new List<int>();
        public string CurrentNodeId;
        public List<string> VisitedNodeIds = new List<string>();
        public Dictionary<string, string> NodeEventIds = new Dictionary<string, string>(StringComparer.Ordinal);
    }

    /// <summary>공식 런 저장(v4) 보유 유물 상세 기록 (`RD-12` L03, `RD-19` §5).</summary>
    public sealed class OfficialRunRelicRecordDTO
    {
        public int InstanceSequence;
        public string RelicId;
        public RelicAcquireChannel Source;
        public string GrantKey;
        public int AcquisitionOrder;
        public int AcquiredFloor;
        public string AcquiredNodeId;
    }

    /// <summary>공식 런 저장(v4) 노드 단위 지속 버프 (`RD-10` B01~B04, `RD-19` §4).</summary>
    public sealed class OfficialRunNodeBuffDTO
    {
        public int InstanceSequence;
        public string DefinitionId;
        public NodeBuffEffectKind EffectKind;
        public int Value;
        public int RemainingNodes;
        public string AcquiredNodeId;
        public int AcquiredFloor;
        public int AcquisitionOrder;
    }

    /// <summary>공식 런 저장(v4) 층 단위 지속 디버프 (`RD-10` D01~D04, `RD-19` §4).</summary>
    public sealed class OfficialRunFloorDebuffDTO
    {
        public int InstanceSequence;
        public string DefinitionId;
        public int Floor;
        public FloorDebuffSourceKind SourceKind;
        public string CauseId;
        public bool Purifiable;
        public FloorDebuffEffectKind EffectKind;
        public int Value;
    }

    /// <summary>공식 런 저장(v4) 임시 최대 HP 수정치 (`RD-11` F02).</summary>
    public sealed class OfficialTemporaryMaxHpModifierDTO
    {
        public string ModifierId;
        public int Bonus;
        public int ScopeFloor;
        public int? BoundNodeBuffInstanceSequence;
    }

    /// <summary>공식 런 저장(v4) 노드 효과 확정(①) 기록 (`RD-11` P03 ①).</summary>
    public sealed class OfficialNodeEffectConfirmationDTO
    {
        public int Floor;
        public string NodeId;
        public string EffectId;
        public string SourceTag;
        public string ConfirmationKey;
    }

    /// <summary>공식 런 저장(v4) 전투 보상 확정 후보 (`RD-12` R02·R03·S01, D-04).</summary>
    public sealed class OfficialFixedBattleRewardDTO
    {
        public string RewardKey;
        public int Floor;
        public string NodeId;
        public BattleRewardKind Kind;
        public string EventId;
        public string BattleExecutionId;
        public bool IsTopReward;
        public int Gold;
        public int VictoryHealRequested;
        public List<string> CardChoices = new List<string>();
        public string RelicOfferId;
        public RelicAcquireStatus RelicOfferStatus;
        public RelicAcquireChannel? RelicChannel;
        public bool Confirmed;
        public string ClaimedCardId;
        public int? ClaimedCardInstanceId;
        public int? VictoryHealAppliedRequested;
        public int? VictoryHealAppliedActual;
        public int? VictoryHealAppliedOverheal;
    }

    /// <summary>공식 런 저장(v4) 상점 개별 확정 상품 (`RD-12` §6.1, D-04).</summary>
    public sealed class OfficialShopOfferDTO
    {
        public string OfferId;
        public int Generation;
        public int Slot;
        public OfficialShopItemKind Kind;
        public string DefinitionId;
        public int Price;
        public bool Sold;
    }

    /// <summary>공식 런 저장(v4) 상점 방문 확정 후보 (`RD-12` §6.1~6.4, D-04).</summary>
    public sealed class OfficialShopVisitDTO
    {
        public string VisitId;
        public int Floor;
        public string NodeId;
        public int Generation;
        public int RefreshCount;
        public bool RemovalUsed;
        public bool Closed;
        public RelicAcquireStatus RelicSlotStatus;
        public List<OfficialShopOfferDTO> Offers = new List<OfficialShopOfferDTO>();
        public List<string> PurchasedDefinitionIds = new List<string>();
        public int NextBuffDurationSalt;
        public int NextConfirmationGeneration = 1;
    }

    /// <summary>공식 런 저장(v4) 휴식 세션 확정 후보 (`RD-11` §4~5, D-04).</summary>
    public sealed class OfficialRestSessionDTO
    {
        public string SessionId;
        public int Floor;
        public string NodeId;
        public List<string> BuffCandidateIds = new List<string>();
        public bool Consumed;
        public OfficialRestChoiceKind ConsumedChoice;
        public string ConsumedEffectKey;
    }

    /// <summary>공식 런 저장(v4) 이벤트 세션 확정 후보 (`RD-12` §7, D-04). 활성 전투 객체는 제외한다.</summary>
    public sealed class OfficialEventSessionDTO
    {
        public string NodeId;
        public string EventId;
        public int Generation;
        public bool Resolved;
        public List<string> Option1Cards = new List<string>();
        public List<string> Option2Cards = new List<string>();
        public string DevilRelic;
        public string ChestRelic;
        public string AltarBuff1;
        public string AltarBuff2;
        public List<string> VictoryCards = new List<string>();
        public bool AwaitingCard;
        public int AwaitOption;
        public bool AwaitingIntermediate;
        public bool BattlePending;
        public bool BattleRewardsDone;
        public bool BattleAborted;
        public string EncounterId;
        public string BattleExecutionId;
        public bool BranchRolled;
        public bool BranchBattle;
        public bool BranchSuccess;
        public bool BranchCard;
    }

    /// <summary>공식 런 저장(v4) 보스 처치 기록 (`RD-13` §6, D-03).</summary>
    public sealed class OfficialBossKillDTO
    {
        public string BossDefinitionId;
        public int Floor;
        public string BattleExecutionId;
    }

    /// <summary>공식 런 저장(v4) 런 영속 통계 (`RD-13` §6, D-03). 열린 타이머·미정산 전투 중간 상태는 제외한다.</summary>
    public sealed class OfficialRunStatisticsDTO
    {
        public long ActivePlayMilliseconds;
        public List<string> KillKeys = new List<string>();
        public List<string> SettledBattleKeys = new List<string>();
        public List<string> EnteredNodeKeys = new List<string>();
        public List<OfficialBossKillDTO> BossKills = new List<OfficialBossKillDTO>();
    }

    /// <summary>
    /// 공식 런 저장(v4) 런 범위 인스턴스 레지스트리 기록 (`RD-19` §5, `RD-10` §10, `RD-03` §4).
    /// 은퇴(제거·만료) 기록도 보존해 복원 뒤 같은 번호를 다시 발급하지 않는다. 전투 세션 내부 개체 기록은 담지 않는다.
    /// </summary>
    public sealed class OfficialRunInstanceRecordDTO
    {
        public RunInstanceKind Kind;
        public int Sequence;
        public string DefinitionId;
        public bool Retired;
    }

    /// <summary>공식 런 저장(v4) 런 범위 ID 발급 상태 (`RD-19` §5). <see cref="RunIdRegistry.TryRestore"/>로 복원한다.</summary>
    public sealed class OfficialRunIdRegistryDTO
    {
        public int NextCardSequence = 1;
        public int NextRelicSequence = 1;
        public int NextNodeBuffSequence = 1;
        public int NextMapNodeSequence = 1;
        /// <summary>다음 전투 세션 번호. 전투 세션 ID·전장 개체 ID 자체는 저장하지 않는다 (`RD-19` §5).</summary>
        public int NextBattleSessionSequence = 1;
        public List<OfficialRunInstanceRecordDTO> Records = new List<OfficialRunInstanceRecordDTO>();
    }

    /// <summary>공식 런 저장(v4) 확정 결과 카드 항목 (`RD-13` §5). 공식 런에는 강화가 없어 Upgraded를 담지 않는다 (`RD-19` §2).</summary>
    public sealed class OfficialRunResultCardDTO
    {
        public int InstanceId;
        public string CardId;
    }

    /// <summary>
    /// 공식 런 저장(v4) 확정 정산 대상 (`RD-19` §7 SAVE-P2 1단계, `RD-13` §5 S01·S02).
    /// <see cref="RunEndConfirmation"/>의 정산 키와 고정된 <see cref="RunResultSnapshot"/> 값만 담는다. 정산 진행·영수증·프로필 반영은 IMP-048 책임이다.
    /// </summary>
    public sealed class OfficialRunSettlementTargetDTO
    {
        public string RunId;
        public RunOutcome Outcome;
        public string EndNodeId;
        public RunDefeatCause DefeatCause;
        public string DefeatCauseKey;
        public string ClassId;
        public string DifficultyId;
        public int ReachedFloor;
        public int ReachedNode;
        public string ReachedNodeId;
        public List<string> CompletedNodeIds = new List<string>();
        public long ActivePlayMilliseconds;
        public int EnemyKillCount;
        public List<OfficialBossKillDTO> BossKills = new List<OfficialBossKillDTO>();
        public List<OfficialRunResultCardDTO> FinalDeck = new List<OfficialRunResultCardDTO>();
        public List<string> FinalRelicIds = new List<string>();
    }

    /// <summary>
    /// 공식 MVP 런 저장 스키마 DTO (IMP-045A, IMP-049A v4: SaveVersion = 4 + ContentFingerprint, `RD-19` §§2·4·5·6·9·10·11, `01` D-103).
    /// 레거시 <see cref="SaveData"/>(v1/v2)와 완전히 분리되며, 전투 중간 상태·레거시 전용 필드·비영속 카탈로그를 담지 않는다.
    /// </summary>
    public sealed class OfficialRunSaveDTO
    {
        public int SaveVersion = OfficialRunSave.CurrentVersion;
        /// <summary>런 시작 때 귀속한 공식 콘텐츠 판본 지문 (소문자 16진수 64자리, `01` D-101~D-106).</summary>
        public string ContentFingerprint;
        public string RunId;
        public string StartClass;
        public string DifficultyId = RunDifficulty.NormalId;
        public OfficialRunSavePhase Phase = OfficialRunSavePhase.Map;
        public RunOutcome Outcome = RunOutcome.InProgress;
        public bool TutorialEnabled;
        public bool TutorialCompleted;
        public long RngSeed;

        public int Floor = 1;
        public int StageIndex;
        public int CurrentHp;
        public int MaxHp;
        public int BaseMaxHp;
        public int PermanentMaxHpDelta;
        public bool MaxHpBaselineInitialized;
        public int LastComputedMaxHp;
        public int Gold;
        public int StartCrystal = RuntimePlayer.DefaultMaxCrystal;
        public List<string> UnlockedRelicsAtStart = new List<string>();

        public OfficialRunMapDTO Map = new OfficialRunMapDTO();

        public int NextCardInstanceId = 1;
        public List<OfficialRunCardDTO> Deck = new List<OfficialRunCardDTO>();

        public List<string> Relics = new List<string>();
        public List<OfficialRunRelicRecordDTO> OwnedRelicRecords = new List<OfficialRunRelicRecordDTO>();
        public int NextRelicAcquisitionOrder = 1;
        public List<string> AppliedRelicGrantKeys = new List<string>();
        public Dictionary<string, bool> RelicUsedThisRun = new Dictionary<string, bool>(StringComparer.Ordinal);
        public Dictionary<string, int> RelicCounters = new Dictionary<string, int>(StringComparer.Ordinal);

        public List<OfficialRunNodeBuffDTO> NodeBuffs = new List<OfficialRunNodeBuffDTO>();
        public int NextNodeBuffAcquisitionOrder = 1;
        public List<OfficialRunFloorDebuffDTO> FloorDebuffs = new List<OfficialRunFloorDebuffDTO>();
        public int NextFloorDebuffSequence = 1;
        public List<string> AppliedFloorDebuffSettlementKeys = new List<string>();
        public List<OfficialTemporaryMaxHpModifierDTO> TemporaryMaxHpModifiers = new List<OfficialTemporaryMaxHpModifierDTO>();
        public List<string> RetiredTemporaryMaxHpModifierIds = new List<string>();

        public List<OfficialNodeEffectConfirmationDTO> ConfirmedNodeEffects = new List<OfficialNodeEffectConfirmationDTO>();
        public List<string> CompletedNodeKeys = new List<string>();
        public List<string> CompletedNodeProgressionKeys = new List<string>();
        public List<string> CompletedFloorTransitionKeys = new List<string>();
        public List<string> CompletedFloorHealKeys = new List<string>();
        public List<string> ConsumedRestNodeIds = new List<string>();
        public List<string> ConfirmedRestCauseKeys = new List<string>();
        public List<string> ConfirmedBattleRewardKeys = new List<string>();
        public List<string> ConfirmedBattleExecutionKeys = new List<string>();
        public List<string> ConfirmedShopTransactionKeys = new List<string>();
        public List<string> ShopRemovalUsedNodes = new List<string>();
        public List<string> PendingForcedBattleNodeKeys = new List<string>();

        public string TopRewardClaimKey;
        public string ClaimedTopCardId;
        public int? ClaimedTopCardInstanceId;
        public string EmptyDeckDefeatCauseKey;
        /// <summary>RD17-N08 상점 인장으로 무료 갱신을 쓴 방문 노드. 미사용이면 null (F-03).</summary>
        public string ShopSealUsedNodeId;
        /// <summary>다음 런 효과 사건 순번 (`RD-10` §10). 사건 기록 자체는 저장하지 않는다 (A-02).</summary>
        public int NextRunEffectEventSequence = 1;
        public OfficialRunIdRegistryDTO IdRegistry = new OfficialRunIdRegistryDTO();

        public List<OfficialFixedBattleRewardDTO> FixedBattleRewards = new List<OfficialFixedBattleRewardDTO>();
        public List<OfficialShopVisitDTO> ShopVisits = new List<OfficialShopVisitDTO>();
        public List<OfficialRestSessionDTO> RestSessions = new List<OfficialRestSessionDTO>();
        public int NextEventGeneration = 1;
        public List<OfficialEventSessionDTO> EventSessions = new List<OfficialEventSessionDTO>();

        public RngStateSnapshot RngState;
        public OfficialRunStatisticsDTO Statistics = new OfficialRunStatisticsDTO();
        /// <summary>확정 정산 대상. <see cref="OfficialRunSavePhase.SettlementPending"/>에서만 존재한다 (A-01).</summary>
        public OfficialRunSettlementTargetDTO Settlement;
    }

    /// <summary>
    /// 공식 MVP 런 저장 스키마(v4)의 캡처·검증·인메모리 복원·결정적 JSON 직렬화/역직렬화 계약 (IMP-045A, IMP-049A).
    /// - SaveVersion = 4 (IMP-049A `01` D-103: v3 + 필수 ContentFingerprint. v3·레거시 v1/v2는 자동 변환·삭제·대체 금지)
    /// - ContentFingerprint는 현재 공식 카탈로그 지문과 같아야 복원한다 (`RD-19` §10, `01` D-105)
    /// - RngStateSnapshot.CurrentVersion = 1 (독립 버전 관리, 난수 0회 소비)
    /// - 실패 시 기존 RunState를 변경하지 않으며 부분 복원 객체를 반환하지 않는다 (원자적 복원)
    /// - 파일 I/O, UI 화면 전환, 전투 시작, 보상/후보 재생성, 프로필 정산을 수행하지 않는다.
    /// </summary>
    public static class OfficialRunSave
    {
        public const int CurrentVersion = 4;

        private static readonly string[] RootFields =
        {
            "SaveVersion", "ContentFingerprint", "RunId", "StartClass", "DifficultyId", "Phase", "Outcome",
            "TutorialEnabled", "TutorialCompleted", "RngSeed",
            "Floor", "StageIndex", "CurrentHp", "MaxHp", "BaseMaxHp", "PermanentMaxHpDelta",
            "MaxHpBaselineInitialized", "LastComputedMaxHp", "Gold", "StartCrystal", "UnlockedRelicsAtStart",
            "Map",
            "NextCardInstanceId", "Deck",
            "Relics", "OwnedRelicRecords", "NextRelicAcquisitionOrder", "AppliedRelicGrantKeys",
            "RelicUsedThisRun", "RelicCounters",
            "NodeBuffs", "NextNodeBuffAcquisitionOrder", "FloorDebuffs", "NextFloorDebuffSequence",
            "AppliedFloorDebuffSettlementKeys", "TemporaryMaxHpModifiers", "RetiredTemporaryMaxHpModifierIds",
            "ConfirmedNodeEffects", "CompletedNodeKeys", "CompletedNodeProgressionKeys",
            "CompletedFloorTransitionKeys", "CompletedFloorHealKeys", "ConsumedRestNodeIds",
            "ConfirmedRestCauseKeys", "ConfirmedBattleRewardKeys", "ConfirmedBattleExecutionKeys",
            "ConfirmedShopTransactionKeys", "ShopRemovalUsedNodes", "PendingForcedBattleNodeKeys",
            "TopRewardClaimKey", "ClaimedTopCardId", "ClaimedTopCardInstanceId", "EmptyDeckDefeatCauseKey",
            "ShopSealUsedNodeId", "NextRunEffectEventSequence", "IdRegistry",
            "FixedBattleRewards", "ShopVisits", "RestSessions", "NextEventGeneration", "EventSessions",
            "RngState", "Statistics", "Settlement"
        };

        private static readonly string[] IdRegistryFields =
        {
            "NextCardSequence", "NextRelicSequence", "NextNodeBuffSequence", "NextMapNodeSequence", "NextBattleSessionSequence", "Records"
        };
        private static readonly string[] InstanceRecordFields = { "Kind", "Sequence", "DefinitionId", "Retired" };
        private static readonly string[] ResultCardFields = { "InstanceId", "CardId" };
        private static readonly string[] SettlementFields =
        {
            "RunId", "Outcome", "EndNodeId", "DefeatCause", "DefeatCauseKey", "ClassId", "DifficultyId",
            "ReachedFloor", "ReachedNode", "ReachedNodeId", "CompletedNodeIds",
            "ActivePlayMilliseconds", "EnemyKillCount", "BossKills", "FinalDeck", "FinalRelicIds"
        };

        /// <summary>
        /// 발급 카운터 상한 (F-04). 다음 발급 1회가 <c>checked</c> 증가에서 넘치지 않도록 <c>int.MaxValue - 1</c>까지만 받는다.
        /// 인스턴스 번호는 카운터보다 작아야 하므로 자동으로 이 범위 안에 든다.
        /// </summary>
        private const int MaxNextCounter = int.MaxValue - 1;

        private static readonly string[] MapFields = { "RuleVersion", "MidRestPositions", "CurrentNodeId", "VisitedNodeIds", "NodeEventIds" };
        private static readonly string[] CardFields = { "InstanceId", "CardId", "FromFusion" };
        private static readonly string[] RelicRecordFields = { "InstanceSequence", "RelicId", "Source", "GrantKey", "AcquisitionOrder", "AcquiredFloor", "AcquiredNodeId" };
        private static readonly string[] NodeBuffFields = { "InstanceSequence", "DefinitionId", "EffectKind", "Value", "RemainingNodes", "AcquiredNodeId", "AcquiredFloor", "AcquisitionOrder" };
        private static readonly string[] FloorDebuffFields = { "InstanceSequence", "DefinitionId", "Floor", "SourceKind", "CauseId", "Purifiable", "EffectKind", "Value" };
        private static readonly string[] TempMaxHpFields = { "ModifierId", "Bonus", "ScopeFloor", "BoundNodeBuffInstanceSequence" };
        private static readonly string[] NodeEffectConfirmFields = { "Floor", "NodeId", "EffectId", "SourceTag", "ConfirmationKey" };
        private static readonly string[] FixedRewardFields =
        {
            "RewardKey", "Floor", "NodeId", "Kind", "EventId", "BattleExecutionId",
            "IsTopReward", "Gold", "VictoryHealRequested", "CardChoices",
            "RelicOfferId", "RelicOfferStatus", "RelicChannel", "Confirmed",
            "ClaimedCardId", "ClaimedCardInstanceId",
            "VictoryHealAppliedRequested", "VictoryHealAppliedActual", "VictoryHealAppliedOverheal"
        };
        private static readonly string[] ShopOfferFields = { "OfferId", "Generation", "Slot", "Kind", "DefinitionId", "Price", "Sold" };
        private static readonly string[] ShopVisitFields =
        {
            "VisitId", "Floor", "NodeId", "Generation", "RefreshCount", "RemovalUsed", "Closed",
            "RelicSlotStatus", "Offers", "PurchasedDefinitionIds", "NextBuffDurationSalt", "NextConfirmationGeneration"
        };
        private static readonly string[] RestSessionFields = { "SessionId", "Floor", "NodeId", "BuffCandidateIds", "Consumed", "ConsumedChoice", "ConsumedEffectKey" };
        private static readonly string[] EventSessionFields =
        {
            "NodeId", "EventId", "Generation", "Resolved",
            "Option1Cards", "Option2Cards", "DevilRelic", "ChestRelic", "AltarBuff1", "AltarBuff2",
            "VictoryCards", "AwaitingCard", "AwaitOption", "AwaitingIntermediate",
            "BattlePending", "BattleRewardsDone", "BattleAborted",
            "EncounterId", "BattleExecutionId",
            "BranchRolled", "BranchBattle", "BranchSuccess", "BranchCard"
        };
        private static readonly string[] BossKillFields = { "BossDefinitionId", "Floor", "BattleExecutionId" };
        private static readonly string[] StatisticsFields = { "ActivePlayMilliseconds", "KillKeys", "SettledBattleKeys", "EnteredNodeKeys", "BossKills" };

        /// <summary>
        /// 진행 중·체크포인트 <see cref="RunState"/>를 공식 런 저장 v4 DTO로 캡처한다.
        /// 난수를 소비하지 않으며, 런 상태·맵·후보·통계를 변경하지 않는다.
        /// </summary>
        public static OfficialRunSaveDTO Capture(RunState run, OfficialRunSavePhase phase = OfficialRunSavePhase.Map)
        {
            if (run == null) throw new ArgumentNullException(nameof(run));
            if (run.Mode != RunMode.FiveFloors)
                throw new OfficialRunSaveFormatException("OfficialRunSave v4 requires RunMode.FiveFloors");
            if (run.Map == null)
                throw new OfficialRunSaveFormatException("OfficialRunSave v4 requires an initialized 5-floor RunMapLayout");
            if (!Enum.IsDefined(typeof(OfficialRunSavePhase), phase))
                throw new ArgumentOutOfRangeException(nameof(phase));

            var midRests = new List<int>(RunMapLayout.FloorCount);
            for (int f = 1; f <= RunMapLayout.FloorCount; f++)
                midRests.Add(run.Map.MidRestPosition(f));

            var dto = new OfficialRunSaveDTO
            {
                SaveVersion = CurrentVersion,
                // 런에 귀속된 지문을 그대로 쓴다. 현재 카탈로그 값으로 덮지 않는다 (`01` D-106)
                ContentFingerprint = run.ContentFingerprint,
                RunId = run.RunId,
                StartClass = run.StartClass,
                DifficultyId = run.DifficultyId,
                Phase = phase,
                Outcome = run.Outcome,
                TutorialEnabled = run.TutorialEnabled,
                TutorialCompleted = run.TutorialCompleted,
                RngSeed = run.RngSeed,
                Floor = run.Floor,
                StageIndex = run.StageIndex,
                CurrentHp = run.CurrentHp,
                MaxHp = run.MaxHp,
                BaseMaxHp = run.MaxHpBaselineInitialized ? run.BaseMaxHp : Math.Max(1, run.MaxHp),
                PermanentMaxHpDelta = run.MaxHpBaselineInitialized ? run.PermanentMaxHpDelta : 0,
                MaxHpBaselineInitialized = run.MaxHpBaselineInitialized,
                LastComputedMaxHp = run.MaxHpBaselineInitialized ? run.LastComputedMaxHp : Math.Max(1, run.MaxHp),
                Gold = run.Gold,
                StartCrystal = run.StartCrystal,
                UnlockedRelicsAtStart = run.UnlockedRelicsAtStart.OrderBy(id => id, StringComparer.Ordinal).ToList(),
                Map = new OfficialRunMapDTO
                {
                    RuleVersion = RunMapLayout.RuleVersion,
                    MidRestPositions = midRests,
                    CurrentNodeId = run.CurrentNodeId,
                    VisitedNodeIds = run.VisitedNodeIds.ToList(),
                    NodeEventIds = SortedDict(run.NodeEventIds)
                },
                NextCardInstanceId = run.NextCardInstanceId,
                Deck = run.Deck.Select(c => new OfficialRunCardDTO
                {
                    InstanceId = c.InstanceId,
                    CardId = c.CardId,
                    FromFusion = c.FromFusion
                }).ToList(),
                Relics = run.Relics.ToList(),
                OwnedRelicRecords = run.OwnedRelicRecords.Select(r => new OfficialRunRelicRecordDTO
                {
                    InstanceSequence = r.InstanceId.Sequence,
                    RelicId = r.RelicId,
                    Source = r.Source,
                    GrantKey = r.GrantKey,
                    AcquisitionOrder = r.AcquisitionOrder,
                    AcquiredFloor = r.AcquiredFloor,
                    AcquiredNodeId = r.AcquiredNodeId
                }).ToList(),
                NextRelicAcquisitionOrder = run.NextRelicAcquisitionOrder,
                AppliedRelicGrantKeys = run.AppliedRelicGrantKeys.OrderBy(k => k, StringComparer.Ordinal).ToList(),
                RelicUsedThisRun = SortedDict(run.RelicUsedThisRun),
                RelicCounters = SortedDict(run.RelicCounters),
                NodeBuffs = run.NodeBuffs.Select(b => new OfficialRunNodeBuffDTO
                {
                    InstanceSequence = b.InstanceId.Sequence,
                    DefinitionId = b.DefinitionId,
                    EffectKind = b.EffectKind,
                    Value = b.Value,
                    RemainingNodes = b.RemainingNodes,
                    AcquiredNodeId = b.AcquiredNodeId,
                    AcquiredFloor = b.AcquiredFloor,
                    AcquisitionOrder = b.AcquisitionOrder
                }).ToList(),
                NextNodeBuffAcquisitionOrder = run.NextNodeBuffAcquisitionOrder,
                FloorDebuffs = run.FloorDebuffs.Select(d => new OfficialRunFloorDebuffDTO
                {
                    InstanceSequence = d.InstanceSequence,
                    DefinitionId = d.DefinitionId,
                    Floor = d.Floor,
                    SourceKind = d.SourceKind,
                    CauseId = d.CauseId,
                    Purifiable = d.Purifiable,
                    EffectKind = d.EffectKind,
                    Value = d.Value
                }).ToList(),
                NextFloorDebuffSequence = run.NextFloorDebuffSequence,
                AppliedFloorDebuffSettlementKeys = run.AppliedFloorDebuffSettlementKeys.OrderBy(k => k, StringComparer.Ordinal).ToList(),
                TemporaryMaxHpModifiers = run.TemporaryMaxHpModifiers.Select(m => new OfficialTemporaryMaxHpModifierDTO
                {
                    ModifierId = m.ModifierId,
                    Bonus = m.Bonus,
                    ScopeFloor = m.ScopeFloor,
                    BoundNodeBuffInstanceSequence = m.BoundNodeBuffInstanceId.HasValue ? (int?)m.BoundNodeBuffInstanceId.Value.Sequence : null
                }).ToList(),
                RetiredTemporaryMaxHpModifierIds = run.RetiredTemporaryMaxHpModifierIdsRaw.OrderBy(k => k, StringComparer.Ordinal).ToList(),
                ConfirmedNodeEffects = run.ConfirmedNodeEffectsRaw.Values
                    .OrderBy(c => c.Floor).ThenBy(c => c.NodeId, StringComparer.Ordinal)
                    .Select(c => new OfficialNodeEffectConfirmationDTO
                    {
                        Floor = c.Floor,
                        NodeId = c.NodeId,
                        EffectId = c.EffectId,
                        SourceTag = c.SourceTag,
                        ConfirmationKey = c.ConfirmationKey
                    }).ToList(),
                CompletedNodeKeys = run.CompletedNodeKeys.OrderBy(k => k, StringComparer.Ordinal).ToList(),
                CompletedNodeProgressionKeys = run.CompletedNodeProgressionKeys.OrderBy(k => k, StringComparer.Ordinal).ToList(),
                CompletedFloorTransitionKeys = run.CompletedFloorTransitionKeys.OrderBy(k => k, StringComparer.Ordinal).ToList(),
                CompletedFloorHealKeys = run.CompletedFloorHealKeys.OrderBy(k => k, StringComparer.Ordinal).ToList(),
                ConsumedRestNodeIds = run.ConsumedRestNodeIds.OrderBy(k => k, StringComparer.Ordinal).ToList(),
                ConfirmedRestCauseKeys = run.ConfirmedRestCauseKeys.OrderBy(k => k, StringComparer.Ordinal).ToList(),
                ConfirmedBattleRewardKeys = run.ConfirmedBattleRewardKeys.OrderBy(k => k, StringComparer.Ordinal).ToList(),
                ConfirmedBattleExecutionKeys = run.ConfirmedBattleExecutionKeys.OrderBy(k => k, StringComparer.Ordinal).ToList(),
                ConfirmedShopTransactionKeys = run.ConfirmedShopTransactionKeys.OrderBy(k => k, StringComparer.Ordinal).ToList(),
                ShopRemovalUsedNodes = run.ShopRemovalUsedNodesRaw.OrderBy(k => k, StringComparer.Ordinal).ToList(),
                PendingForcedBattleNodeKeys = run.PendingForcedBattleNodeKeysRaw.OrderBy(k => k, StringComparer.Ordinal).ToList(),
                TopRewardClaimKey = run.TopRewardClaimKey,
                ClaimedTopCardId = run.ClaimedTopCardId,
                ClaimedTopCardInstanceId = run.ClaimedTopCardInstanceId,
                EmptyDeckDefeatCauseKey = run.EmptyDeckDefeatCauseKey,
                ShopSealUsedNodeId = run.ShopSealUsedNodeId,
                NextRunEffectEventSequence = run.NextRunEffectEventSequence,
                IdRegistry = CaptureIdRegistry(run),
                FixedBattleRewards = run.FixedBattleRewardsRaw.Values
                    .OrderBy(r => r.Floor).ThenBy(r => r.NodeId, StringComparer.Ordinal)
                    .Select(r => new OfficialFixedBattleRewardDTO
                    {
                        RewardKey = r.RewardKey,
                        Floor = r.Floor,
                        NodeId = r.NodeId,
                        Kind = r.Kind,
                        EventId = r.EventId,
                        BattleExecutionId = r.BattleExecutionId,
                        IsTopReward = r.IsTopReward,
                        Gold = r.Gold,
                        VictoryHealRequested = r.VictoryHealRequested,
                        CardChoices = r.CardChoices.ToList(),
                        RelicOfferId = r.RelicOfferId,
                        RelicOfferStatus = r.RelicOfferStatus,
                        RelicChannel = r.RelicChannel,
                        Confirmed = r.Confirmed,
                        ClaimedCardId = r.ClaimedCardId,
                        ClaimedCardInstanceId = r.ClaimedCardInstanceId,
                        VictoryHealAppliedRequested = r.VictoryHealApplied != null ? (int?)r.VictoryHealApplied.Requested : null,
                        VictoryHealAppliedActual = r.VictoryHealApplied != null ? (int?)r.VictoryHealApplied.Actual : null,
                        VictoryHealAppliedOverheal = r.VictoryHealApplied != null ? (int?)r.VictoryHealApplied.Overheal : null
                    }).ToList(),
                ShopVisits = run.OfficialShopVisitsRaw.Values
                    .OrderBy(v => v.Floor).ThenBy(v => v.NodeId, StringComparer.Ordinal)
                    .Select(v => new OfficialShopVisitDTO
                    {
                        VisitId = v.VisitId,
                        Floor = v.Floor,
                        NodeId = v.NodeId,
                        Generation = v.Generation,
                        RefreshCount = v.RefreshCount,
                        RemovalUsed = v.RemovalUsed,
                        Closed = v.Closed,
                        RelicSlotStatus = v.RelicSlotStatus,
                        Offers = v.Offers.Select(o => new OfficialShopOfferDTO
                        {
                            OfferId = o.OfferId,
                            Generation = o.Generation,
                            Slot = o.Slot,
                            Kind = o.Kind,
                            DefinitionId = o.DefinitionId,
                            Price = o.Price,
                            Sold = o.Sold
                        }).ToList(),
                        PurchasedDefinitionIds = v.PurchasedDefinitionIds.OrderBy(id => id, StringComparer.Ordinal).ToList(),
                        NextBuffDurationSalt = v.NextBuffDurationSalt,
                        NextConfirmationGeneration = v.NextConfirmationGeneration
                    }).ToList(),
                RestSessions = run.OfficialRestSessionsRaw.Values
                    .OrderBy(s => s.Floor).ThenBy(s => s.NodeId, StringComparer.Ordinal)
                    .Select(s => new OfficialRestSessionDTO
                    {
                        SessionId = s.SessionId,
                        Floor = s.Floor,
                        NodeId = s.NodeId,
                        BuffCandidateIds = s.BuffCandidates.Select(b => b.Id).ToList(),
                        Consumed = s.Consumed,
                        ConsumedChoice = s.ConsumedChoice,
                        ConsumedEffectKey = s.ConsumedEffectKey
                    }).ToList(),
                NextEventGeneration = run.OfficialEvents != null ? run.OfficialEvents.NextGeneration : 1,
                EventSessions = run.OfficialEvents == null
                    ? new List<OfficialEventSessionDTO>()
                    : run.OfficialEvents.Sessions.Values
                        .OrderBy(s => s.NodeId, StringComparer.Ordinal)
                        .Select(s => new OfficialEventSessionDTO
                        {
                            NodeId = s.NodeId,
                            EventId = s.EventId,
                            Generation = s.Generation,
                            Resolved = s.Resolved,
                            Option1Cards = s.Option1Cards.ToList(),
                            Option2Cards = s.Option2Cards.ToList(),
                            DevilRelic = s.DevilRelic,
                            ChestRelic = s.ChestRelic,
                            AltarBuff1 = s.AltarBuff1,
                            AltarBuff2 = s.AltarBuff2,
                            VictoryCards = s.VictoryCards.ToList(),
                            AwaitingCard = s.AwaitingCard,
                            AwaitOption = s.AwaitOption,
                            AwaitingIntermediate = s.AwaitingIntermediate,
                            BattlePending = s.BattlePending,
                            BattleRewardsDone = s.BattleRewardsDone,
                            BattleAborted = s.BattleAborted,
                            EncounterId = s.EncounterId,
                            BattleExecutionId = s.BattleExecutionId,
                            BranchRolled = s.BranchRolled,
                            BranchBattle = s.BranchBattle,
                            BranchSuccess = s.BranchSuccess,
                            BranchCard = s.BranchCard
                        }).ToList(),
                RngState = run.CaptureRngState(),
                Statistics = new OfficialRunStatisticsDTO
                {
                    ActivePlayMilliseconds = run.Statistics.ActivePlayMilliseconds,
                    KillKeys = run.Statistics.KillKeysRaw.OrderBy(k => k, StringComparer.Ordinal).ToList(),
                    SettledBattleKeys = run.Statistics.SettledBattleKeysRaw.OrderBy(k => k, StringComparer.Ordinal).ToList(),
                    EnteredNodeKeys = run.Statistics.EnteredNodeKeysRaw.OrderBy(k => k, StringComparer.Ordinal).ToList(),
                    BossKills = run.Statistics.BossKills.Select(b => new OfficialBossKillDTO
                    {
                        BossDefinitionId = b.BossDefinitionId,
                        Floor = b.Floor,
                        BattleExecutionId = b.BattleExecutionId
                    }).ToList()
                },
                Settlement = CaptureSettlement(run.EndConfirmation)
            };

            return dto;
        }

        /// <summary>런 범위 ID 발급 상태와 은퇴 기록을 그대로 옮긴다. 레지스트리가 아직 없으면 덱 카드만 등록된 상태와 같다 (`RunState.EnsureIdRegistry`).</summary>
        private static OfficialRunIdRegistryDTO CaptureIdRegistry(RunState run)
        {
            var registry = run.IdRegistry;
            if (registry == null)
            {
                return new OfficialRunIdRegistryDTO
                {
                    NextCardSequence = run.NextCardInstanceId,
                    Records = run.Deck
                        .Where(c => c != null && c.InstanceId >= 1 && !string.IsNullOrWhiteSpace(c.CardId))
                        .Select(c => new OfficialRunInstanceRecordDTO { Kind = RunInstanceKind.Card, Sequence = c.InstanceId, DefinitionId = c.CardId })
                        .ToList()
                };
            }
            return new OfficialRunIdRegistryDTO
            {
                NextCardSequence = registry.NextCardSequence,
                NextRelicSequence = registry.NextRelicSequence,
                NextNodeBuffSequence = registry.NextNodeBuffSequence,
                NextMapNodeSequence = registry.NextMapNodeSequence,
                NextBattleSessionSequence = registry.NextBattleSessionSequence,
                Records = registry.SnapshotRecords().Select(r => new OfficialRunInstanceRecordDTO
                {
                    Kind = r.Id.Kind,
                    Sequence = r.Id.Sequence,
                    DefinitionId = r.DefinitionId.Value,
                    Retired = r.Retired
                }).ToList()
            };
        }

        /// <summary>확정된 정산 대상(키·결과 스냅숏)을 값으로 옮긴다. 다시 계산하지 않는다 (A-01).</summary>
        private static OfficialRunSettlementTargetDTO CaptureSettlement(RunEndConfirmation end)
        {
            if (end == null) return null;
            var s = end.Snapshot;
            return new OfficialRunSettlementTargetDTO
            {
                RunId = end.RunId,
                Outcome = end.Outcome,
                EndNodeId = end.EndNodeId,
                DefeatCause = end.DefeatCause,
                DefeatCauseKey = end.DefeatCauseKey,
                ClassId = s.ClassId,
                DifficultyId = s.DifficultyId,
                ReachedFloor = s.ReachedFloor,
                ReachedNode = s.ReachedNode,
                ReachedNodeId = s.ReachedNodeId,
                CompletedNodeIds = s.CompletedNodeIds.ToList(),
                ActivePlayMilliseconds = s.ActivePlayMilliseconds,
                EnemyKillCount = s.EnemyKillCount,
                BossKills = s.BossKills.Select(b => new OfficialBossKillDTO
                {
                    BossDefinitionId = b.BossDefinitionId,
                    Floor = b.Floor,
                    BattleExecutionId = b.BattleExecutionId
                }).ToList(),
                FinalDeck = s.FinalDeck.Select(c => new OfficialRunResultCardDTO { InstanceId = c.InstanceId, CardId = c.CardId }).ToList(),
                FinalRelicIds = s.FinalRelicIds.ToList()
            };
        }

        /// <summary>
        /// 공식 카탈로그 기준으로 <see cref="OfficialRunSaveDTO"/>의 버전·필수 필드·정의 참조·인스턴스 유일성·맵·통계·RNG 무결성을 엄격 검증한다.
        /// 값을 보정하거나 대체하지 않으며, 오류가 하나라도 있으면 false를 반환한다.
        /// </summary>
        public static bool Validate(OfficialRunSaveDTO dto, OfficialProductCatalog official, out IReadOnlyList<string> errors)
        {
            var err = new List<string>();
            if (dto == null)
            {
                err.Add("dto is null");
                errors = err.AsReadOnly();
                return false;
            }
            if (official == null)
            {
                err.Add("official catalog is null");
                errors = err.AsReadOnly();
                return false;
            }

            if (dto.SaveVersion != CurrentVersion)
                err.Add($"unsupported SaveVersion {dto.SaveVersion} (expected {CurrentVersion})");
            // 콘텐츠 판본 (`RD-19` §10, `01` D-105): 누락·형식 오류·불일치는 복원 거부. 값을 채우거나 현재 값으로 바꾸지 않는다.
            if (!OfficialContentFingerprint.IsWellFormed(dto.ContentFingerprint))
                err.Add("ContentFingerprint is missing or malformed");
            else if (!string.Equals(dto.ContentFingerprint, official.ContentFingerprint, StringComparison.Ordinal))
                err.Add($"ContentFingerprint {dto.ContentFingerprint} does not match the official catalog {official.ContentFingerprint}");
            if (string.IsNullOrWhiteSpace(dto.RunId))
                err.Add("RunId is required");
            if (string.IsNullOrWhiteSpace(dto.StartClass) || !official.Classes.ContainsKey(dto.StartClass))
                err.Add($"invalid StartClass '{dto.StartClass ?? "null"}'");
            if (!string.Equals(dto.DifficultyId, RunDifficulty.NormalId, StringComparison.Ordinal))
                err.Add($"unsupported DifficultyId '{dto.DifficultyId ?? "null"}'");
            if (!Enum.IsDefined(typeof(OfficialRunSavePhase), dto.Phase))
                err.Add($"invalid Phase {(int)dto.Phase}");
            if (!Enum.IsDefined(typeof(RunOutcome), dto.Outcome))
                err.Add($"invalid Outcome {(int)dto.Outcome}");

            if (dto.Floor < 1 || dto.Floor > RunMapLayout.FloorCount)
                err.Add($"Floor {dto.Floor} out of range [1, {RunMapLayout.FloorCount}]");
            if (dto.StageIndex < 0 || dto.StageIndex >= RunMap.NodesPerFloor)
                err.Add($"StageIndex {dto.StageIndex} out of range [0, {RunMap.NodesPerFloor - 1}]");
            if (dto.MaxHp < 1)
                err.Add($"MaxHp {dto.MaxHp} must be >= 1");
            if (dto.CurrentHp < 0 || dto.CurrentHp > dto.MaxHp)
                err.Add($"CurrentHp {dto.CurrentHp} out of range [0, {dto.MaxHp}]");
            if (dto.BaseMaxHp < 1)
                err.Add($"BaseMaxHp {dto.BaseMaxHp} must be >= 1");
            if (dto.LastComputedMaxHp < 1)
                err.Add($"LastComputedMaxHp {dto.LastComputedMaxHp} must be >= 1");
            if (dto.Gold < 0)
                err.Add($"Gold {dto.Gold} must be >= 0");
            if (dto.StartCrystal < 0)
                err.Add($"StartCrystal {dto.StartCrystal} must be >= 0");
            ValidateCounter(dto.NextCardInstanceId, "NextCardInstanceId", err);
            ValidateCounter(dto.NextRelicAcquisitionOrder, "NextRelicAcquisitionOrder", err);
            ValidateCounter(dto.NextNodeBuffAcquisitionOrder, "NextNodeBuffAcquisitionOrder", err);
            ValidateCounter(dto.NextFloorDebuffSequence, "NextFloorDebuffSequence", err);
            ValidateCounter(dto.NextEventGeneration, "NextEventGeneration", err);
            ValidateCounter(dto.NextRunEffectEventSequence, "NextRunEffectEventSequence", err);

            var officialCardSet = new HashSet<string>(official.OfficialCardIds, StringComparer.Ordinal);
            var nodeBuffSet = new HashSet<string>(official.NodeBuffIds, StringComparer.Ordinal);
            var floorEffectSet = new HashSet<string>(official.FloorEffectIds, StringComparer.Ordinal);
            var encounterIdSet = new HashSet<string>(official.Combat.Encounters.Select(e => e.Id), StringComparer.Ordinal);

            ValidateStringSet(dto.UnlockedRelicsAtStart, "UnlockedRelicsAtStart", err, id => official.Relics.TryGet(id, out _), "unknown relic");

            // Map validation (FIX-05)
            if (dto.Map == null)
            {
                err.Add("Map is required");
            }
            else
            {
                if (dto.Map.RuleVersion != RunMapLayout.RuleVersion)
                    err.Add($"Map.RuleVersion {dto.Map.RuleVersion} != {RunMapLayout.RuleVersion}");
                if (dto.Map.MidRestPositions == null || dto.Map.MidRestPositions.Count != RunMapLayout.FloorCount)
                {
                    err.Add("Map.MidRestPositions must have 5 entries");
                }
                else
                {
                    try { RunMapLayout.FromMidRestPositions(dto.Map.MidRestPositions); }
                    catch (ArgumentException ex) { err.Add("Map.MidRestPositions invalid: " + ex.Message); }
                }
                if (dto.Floor >= 1 && dto.Floor <= RunMapLayout.FloorCount && dto.StageIndex >= 0 && dto.StageIndex < RunMap.NodesPerFloor)
                {
                    string expectedNodeId = RunState.NodeId(dto.Floor, dto.StageIndex + 1);
                    if (!string.Equals(dto.Map.CurrentNodeId, expectedNodeId, StringComparison.Ordinal))
                        err.Add($"Map.CurrentNodeId '{dto.Map.CurrentNodeId ?? "null"}' does not match '{expectedNodeId}'");
                }
                ValidateStringSet(dto.Map.VisitedNodeIds, "Map.VisitedNodeIds", err, IsValidOfficialNodeId, "invalid node id");
                if (dto.Map.NodeEventIds == null)
                {
                    err.Add("Map.NodeEventIds is required");
                }
                else
                {
                    foreach (var kv in dto.Map.NodeEventIds)
                    {
                        if (!IsValidOfficialNodeId(kv.Key))
                            err.Add($"Map.NodeEventIds invalid node key '{kv.Key}'");
                        if (string.IsNullOrWhiteSpace(kv.Value) || !official.Events.ContainsKey(kv.Value))
                            err.Add($"Map.NodeEventIds unknown event '{kv.Value ?? "null"}' at '{kv.Key}'");
                    }
                }
            }

            // Deck validation (FIX-06: same CardId allowed, InstanceId unique and < NextCardInstanceId)
            if (dto.NextCardInstanceId < 1)
                err.Add($"NextCardInstanceId {dto.NextCardInstanceId} must be >= 1");
            if (dto.Deck == null)
            {
                err.Add("Deck is required");
            }
            else
            {
                var cardInstanceIds = new HashSet<int>();
                for (int i = 0; i < dto.Deck.Count; i++)
                {
                    var card = dto.Deck[i];
                    if (card == null)
                    {
                        err.Add($"Deck[{i}] is null");
                        continue;
                    }
                    if (card.InstanceId < 1)
                        err.Add($"Deck[{i}].InstanceId {card.InstanceId} must be >= 1");
                    else if (!cardInstanceIds.Add(card.InstanceId))
                        err.Add($"Deck[{i}] duplicate InstanceId {card.InstanceId}");
                    if (card.InstanceId >= dto.NextCardInstanceId)
                        err.Add($"Deck[{i}].InstanceId {card.InstanceId} >= NextCardInstanceId {dto.NextCardInstanceId}");
                    if (string.IsNullOrWhiteSpace(card.CardId) || !officialCardSet.Contains(card.CardId))
                        err.Add($"Deck[{i}].CardId '{card.CardId ?? "null"}' is not an official card");
                }
            }

            // Relics validation
            ValidateStringSet(dto.Relics, "Relics", err, id => official.Relics.TryGet(id, out _), "unknown relic");
            if (dto.NextRelicAcquisitionOrder < 1)
                err.Add($"NextRelicAcquisitionOrder {dto.NextRelicAcquisitionOrder} must be >= 1");
            if (dto.OwnedRelicRecords == null)
            {
                err.Add("OwnedRelicRecords is required");
            }
            else
            {
                var relicSeqs = new HashSet<int>();
                var relicOrders = new HashSet<int>();
                var recordRelicIds = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < dto.OwnedRelicRecords.Count; i++)
                {
                    var r = dto.OwnedRelicRecords[i];
                    if (r == null) { err.Add($"OwnedRelicRecords[{i}] is null"); continue; }
                    if (r.InstanceSequence < 1 || !relicSeqs.Add(r.InstanceSequence))
                        err.Add($"OwnedRelicRecords[{i}] invalid or duplicate InstanceSequence {r.InstanceSequence}");
                    if (string.IsNullOrWhiteSpace(r.RelicId) || !official.Relics.TryGet(r.RelicId, out _))
                        err.Add($"OwnedRelicRecords[{i}] unknown RelicId '{r.RelicId ?? "null"}'");
                    else if (!recordRelicIds.Add(r.RelicId))
                        err.Add($"OwnedRelicRecords[{i}] duplicate RelicId '{r.RelicId}'");
                    if (!Enum.IsDefined(typeof(RelicAcquireChannel), r.Source))
                        err.Add($"OwnedRelicRecords[{i}] invalid Source {(int)r.Source}");
                    if (r.AcquisitionOrder < 1 || !relicOrders.Add(r.AcquisitionOrder))
                        err.Add($"OwnedRelicRecords[{i}] invalid or duplicate AcquisitionOrder {r.AcquisitionOrder}");
                    if (r.AcquisitionOrder >= dto.NextRelicAcquisitionOrder)
                        err.Add($"OwnedRelicRecords[{i}].AcquisitionOrder {r.AcquisitionOrder} >= NextRelicAcquisitionOrder {dto.NextRelicAcquisitionOrder}");
                    if (r.AcquiredFloor < 1 || r.AcquiredFloor > RunMapLayout.FloorCount)
                        err.Add($"OwnedRelicRecords[{i}].AcquiredFloor {r.AcquiredFloor} out of range");
                    if (!IsValidOfficialNodeId(r.AcquiredNodeId))
                        err.Add($"OwnedRelicRecords[{i}].AcquiredNodeId '{r.AcquiredNodeId ?? "null"}' invalid");
                }
                if (dto.Relics != null && dto.OwnedRelicRecords.Count > 0)
                {
                    if (dto.OwnedRelicRecords.Count != dto.Relics.Count)
                        err.Add("OwnedRelicRecords count does not match Relics count");
                    else
                    {
                        for (int i = 0; i < dto.Relics.Count; i++)
                        {
                            if (!string.Equals(dto.Relics[i], dto.OwnedRelicRecords[i]?.RelicId, StringComparison.Ordinal))
                                err.Add($"OwnedRelicRecords[{i}].RelicId does not match Relics[{i}]");
                        }
                    }
                }
            }
            ValidateStringSet(dto.AppliedRelicGrantKeys, "AppliedRelicGrantKeys", err);
            ValidateRelicDict(dto.RelicUsedThisRun, "RelicUsedThisRun", official, err);
            ValidateRelicDict(dto.RelicCounters, "RelicCounters", official, err);

            // Persistent effects & CID1 validation
            if (dto.NextNodeBuffAcquisitionOrder < 1)
                err.Add($"NextNodeBuffAcquisitionOrder {dto.NextNodeBuffAcquisitionOrder} must be >= 1");
            var activeNodeBuffSeqs = new HashSet<int>();
            if (dto.NodeBuffs == null)
            {
                err.Add("NodeBuffs is required");
            }
            else
            {
                var buffOrders = new HashSet<int>();
                for (int i = 0; i < dto.NodeBuffs.Count; i++)
                {
                    var b = dto.NodeBuffs[i];
                    if (b == null) { err.Add($"NodeBuffs[{i}] is null"); continue; }
                    if (b.InstanceSequence < 1 || !activeNodeBuffSeqs.Add(b.InstanceSequence))
                        err.Add($"NodeBuffs[{i}] invalid or duplicate InstanceSequence {b.InstanceSequence}");
                    if (string.IsNullOrWhiteSpace(b.DefinitionId) || !nodeBuffSet.Contains(b.DefinitionId))
                        err.Add($"NodeBuffs[{i}] unknown DefinitionId '{b.DefinitionId ?? "null"}'");
                    if (!Enum.IsDefined(typeof(NodeBuffEffectKind), b.EffectKind))
                        err.Add($"NodeBuffs[{i}] invalid EffectKind {(int)b.EffectKind}");
                    if (b.Value < 1)
                        err.Add($"NodeBuffs[{i}].Value {b.Value} must be >= 1");
                    if (b.RemainingNodes < 1)
                        err.Add($"NodeBuffs[{i}].RemainingNodes {b.RemainingNodes} must be >= 1");
                    if (!IsValidOfficialNodeId(b.AcquiredNodeId))
                        err.Add($"NodeBuffs[{i}].AcquiredNodeId '{b.AcquiredNodeId ?? "null"}' invalid");
                    if (b.AcquiredFloor < 1 || b.AcquiredFloor > RunMapLayout.FloorCount)
                        err.Add($"NodeBuffs[{i}].AcquiredFloor {b.AcquiredFloor} out of range");
                    if (b.AcquisitionOrder < 1 || !buffOrders.Add(b.AcquisitionOrder))
                        err.Add($"NodeBuffs[{i}] invalid or duplicate AcquisitionOrder {b.AcquisitionOrder}");
                    if (b.AcquisitionOrder >= dto.NextNodeBuffAcquisitionOrder)
                        err.Add($"NodeBuffs[{i}].AcquisitionOrder {b.AcquisitionOrder} >= NextNodeBuffAcquisitionOrder {dto.NextNodeBuffAcquisitionOrder}");
                }
            }

            if (dto.NextFloorDebuffSequence < 1)
                err.Add($"NextFloorDebuffSequence {dto.NextFloorDebuffSequence} must be >= 1");
            if (dto.FloorDebuffs == null)
            {
                err.Add("FloorDebuffs is required");
            }
            else
            {
                var debuffSeqs = new HashSet<int>();
                for (int i = 0; i < dto.FloorDebuffs.Count; i++)
                {
                    var d = dto.FloorDebuffs[i];
                    if (d == null) { err.Add($"FloorDebuffs[{i}] is null"); continue; }
                    if (d.InstanceSequence < 1 || !debuffSeqs.Add(d.InstanceSequence))
                        err.Add($"FloorDebuffs[{i}] invalid or duplicate InstanceSequence {d.InstanceSequence}");
                    if (d.InstanceSequence >= dto.NextFloorDebuffSequence)
                        err.Add($"FloorDebuffs[{i}].InstanceSequence {d.InstanceSequence} >= NextFloorDebuffSequence {dto.NextFloorDebuffSequence}");
                    if (string.IsNullOrWhiteSpace(d.DefinitionId) || !floorEffectSet.Contains(d.DefinitionId))
                        err.Add($"FloorDebuffs[{i}] unknown DefinitionId '{d.DefinitionId ?? "null"}'");
                    if (d.Floor != dto.Floor)
                        err.Add($"FloorDebuffs[{i}].Floor {d.Floor} does not match current Floor {dto.Floor}");
                    if (!Enum.IsDefined(typeof(FloorDebuffSourceKind), d.SourceKind))
                        err.Add($"FloorDebuffs[{i}] invalid SourceKind {(int)d.SourceKind}");
                    if (string.IsNullOrWhiteSpace(d.CauseId))
                        err.Add($"FloorDebuffs[{i}].CauseId is required");
                    if (!Enum.IsDefined(typeof(FloorDebuffEffectKind), d.EffectKind))
                        err.Add($"FloorDebuffs[{i}] invalid EffectKind {(int)d.EffectKind}");
                    if (d.Value < 0)
                        err.Add($"FloorDebuffs[{i}].Value {d.Value} must be >= 0");
                }
            }

            ValidateStringSet(dto.AppliedFloorDebuffSettlementKeys, "AppliedFloorDebuffSettlementKeys", err);

            ValidateStringSet(dto.RetiredTemporaryMaxHpModifierIds, "RetiredTemporaryMaxHpModifierIds", err);
            var retiredSet = dto.RetiredTemporaryMaxHpModifierIds != null
                ? new HashSet<string>(dto.RetiredTemporaryMaxHpModifierIds, StringComparer.Ordinal)
                : new HashSet<string>(StringComparer.Ordinal);
            if (dto.TemporaryMaxHpModifiers == null)
            {
                err.Add("TemporaryMaxHpModifiers is required");
            }
            else
            {
                var modIds = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < dto.TemporaryMaxHpModifiers.Count; i++)
                {
                    var m = dto.TemporaryMaxHpModifiers[i];
                    if (m == null) { err.Add($"TemporaryMaxHpModifiers[{i}] is null"); continue; }
                    if (string.IsNullOrWhiteSpace(m.ModifierId) || !modIds.Add(m.ModifierId))
                        err.Add($"TemporaryMaxHpModifiers[{i}] invalid or duplicate ModifierId");
                    else if (retiredSet.Contains(m.ModifierId))
                        err.Add($"TemporaryMaxHpModifiers[{i}].ModifierId '{m.ModifierId}' is also in RetiredTemporaryMaxHpModifierIds");
                    if (m.ScopeFloor < 1 || m.ScopeFloor > RunMapLayout.FloorCount)
                        err.Add($"TemporaryMaxHpModifiers[{i}].ScopeFloor {m.ScopeFloor} out of range");
                    if (m.BoundNodeBuffInstanceSequence.HasValue && !activeNodeBuffSeqs.Contains(m.BoundNodeBuffInstanceSequence.Value))
                        err.Add($"TemporaryMaxHpModifiers[{i}].BoundNodeBuffInstanceSequence {m.BoundNodeBuffInstanceSequence.Value} not found in NodeBuffs");
                }
            }

            // Completion / Idempotency keys
            if (dto.ConfirmedNodeEffects == null)
            {
                err.Add("ConfirmedNodeEffects is required");
            }
            else
            {
                var confirmNodes = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < dto.ConfirmedNodeEffects.Count; i++)
                {
                    var c = dto.ConfirmedNodeEffects[i];
                    if (c == null) { err.Add($"ConfirmedNodeEffects[{i}] is null"); continue; }
                    if (c.Floor < 1 || c.Floor > RunMapLayout.FloorCount)
                        err.Add($"ConfirmedNodeEffects[{i}].Floor {c.Floor} out of range");
                    if (!IsValidOfficialNodeId(c.NodeId) || !confirmNodes.Add(c.NodeId))
                        err.Add($"ConfirmedNodeEffects[{i}] invalid or duplicate NodeId '{c.NodeId ?? "null"}'");
                    if (string.IsNullOrWhiteSpace(c.EffectId))
                        err.Add($"ConfirmedNodeEffects[{i}].EffectId is required");
                    if (string.IsNullOrWhiteSpace(c.ConfirmationKey))
                        err.Add($"ConfirmedNodeEffects[{i}].ConfirmationKey is required");
                }
            }

            ValidateStringSet(dto.CompletedNodeKeys, "CompletedNodeKeys", err);
            ValidateStringSet(dto.CompletedNodeProgressionKeys, "CompletedNodeProgressionKeys", err);
            ValidateStringSet(dto.CompletedFloorTransitionKeys, "CompletedFloorTransitionKeys", err);
            ValidateStringSet(dto.CompletedFloorHealKeys, "CompletedFloorHealKeys", err);
            ValidateStringSet(dto.ConsumedRestNodeIds, "ConsumedRestNodeIds", err, IsValidOfficialNodeId, "invalid node id");
            ValidateStringSet(dto.ConfirmedRestCauseKeys, "ConfirmedRestCauseKeys", err);
            ValidateStringSet(dto.ConfirmedBattleRewardKeys, "ConfirmedBattleRewardKeys", err);
            ValidateStringSet(dto.ConfirmedBattleExecutionKeys, "ConfirmedBattleExecutionKeys", err);
            ValidateStringSet(dto.ConfirmedShopTransactionKeys, "ConfirmedShopTransactionKeys", err);
            ValidateStringSet(dto.ShopRemovalUsedNodes, "ShopRemovalUsedNodes", err);
            ValidateStringSet(dto.PendingForcedBattleNodeKeys, "PendingForcedBattleNodeKeys", err);

            // TOP reward claim consistency
            bool hasTopKey = !string.IsNullOrWhiteSpace(dto.TopRewardClaimKey);
            bool hasTopCard = !string.IsNullOrWhiteSpace(dto.ClaimedTopCardId);
            bool hasTopInst = dto.ClaimedTopCardInstanceId.HasValue;
            if (hasTopKey || hasTopCard || hasTopInst)
            {
                if (!hasTopKey || !hasTopCard || !hasTopInst)
                    err.Add("TopRewardClaimKey, ClaimedTopCardId, and ClaimedTopCardInstanceId must all be set or all null");
                else
                {
                    if (!officialCardSet.Contains(dto.ClaimedTopCardId))
                        err.Add($"ClaimedTopCardId '{dto.ClaimedTopCardId}' is not an official card");
                    if (dto.ClaimedTopCardInstanceId.Value < 1 || dto.ClaimedTopCardInstanceId.Value >= dto.NextCardInstanceId)
                        err.Add($"ClaimedTopCardInstanceId {dto.ClaimedTopCardInstanceId.Value} out of range [1, {dto.NextCardInstanceId - 1}]");
                }
            }

            // Confirmed candidates (D-04)
            ValidateFixedBattleRewards(dto, official, officialCardSet, err);
            ValidateShopVisits(dto, official, officialCardSet, nodeBuffSet, err);
            ValidateRestSessions(dto, nodeBuffSet, err);
            ValidateEventSessions(dto, official, officialCardSet, nodeBuffSet, encounterIdSet, err);

            // RNG State (D-02 / FIX-07)
            if (dto.RngState == null)
            {
                err.Add("RngState is required");
            }
            else
            {
                if (dto.RngState.Version != RngStateSnapshot.CurrentVersion)
                    err.Add($"RngState.Version {dto.RngState.Version} != {RngStateSnapshot.CurrentVersion}");
                if (dto.RngState.RunSeed != dto.RngSeed)
                    err.Add($"RngState.RunSeed {dto.RngState.RunSeed} does not match Run.RngSeed {dto.RngSeed}");
                // Validate snapshot integrity without consuming RNG
                if (!RngStateSnapshot.TryFromJson(dto.RngState.ToJson(), out _, out string rngErr))
                    err.Add("RngState invalid: " + rngErr);
            }

            // Statistics (D-03)
            if (dto.Statistics == null)
            {
                err.Add("Statistics is required");
            }
            else
            {
                if (dto.Statistics.ActivePlayMilliseconds < 0)
                    err.Add($"Statistics.ActivePlayMilliseconds {dto.Statistics.ActivePlayMilliseconds} must be >= 0");
                ValidateStringSet(dto.Statistics.KillKeys, "Statistics.KillKeys", err);
                ValidateStringSet(dto.Statistics.SettledBattleKeys, "Statistics.SettledBattleKeys", err);
                ValidateStringSet(dto.Statistics.EnteredNodeKeys, "Statistics.EnteredNodeKeys", err);
                if (dto.Statistics.BossKills == null)
                {
                    err.Add("Statistics.BossKills is required");
                }
                else
                {
                    for (int i = 0; i < dto.Statistics.BossKills.Count; i++)
                    {
                        var bk = dto.Statistics.BossKills[i];
                        if (bk == null) { err.Add($"Statistics.BossKills[{i}] is null"); continue; }
                        if (!official.Combat.TryGetEnemy(bk.BossDefinitionId, out var enemyDef) || enemyDef.Kind != OfficialEnemyKind.Boss)
                            err.Add($"Statistics.BossKills[{i}].BossDefinitionId '{bk.BossDefinitionId ?? "null"}' is not an official boss");
                        if (bk.Floor < 1 || bk.Floor > RunMapLayout.FloorCount)
                            err.Add($"Statistics.BossKills[{i}].Floor {bk.Floor} out of range");
                        if (string.IsNullOrWhiteSpace(bk.BattleExecutionId))
                            err.Add($"Statistics.BossKills[{i}].BattleExecutionId is required");
                    }
                }
            }

            RunMapLayout layout = null;
            if (dto.Map?.MidRestPositions != null && dto.Map.MidRestPositions.Count == RunMapLayout.FloorCount)
            {
                try { layout = RunMapLayout.FromMidRestPositions(dto.Map.MidRestPositions); }
                catch (ArgumentException) { layout = null; } // 이미 위에서 오류로 기록했다
            }

            ValidateIdRegistry(dto, official, officialCardSet, nodeBuffSet, err);
            ValidateShopSeal(dto, layout, err);
            ValidatePhase(dto, layout, err);
            ValidateSettlement(dto, err);

            errors = err.AsReadOnly();
            return err.Count == 0;
        }

        private static void ValidateCounter(int value, string name, List<string> err)
        {
            if (value < 1 || value > MaxNextCounter)
                err.Add($"{name} {value} out of range [1, {MaxNextCounter}]");
        }

        /// <summary>
        /// F-01: 런 범위 ID 발급 상태와 은퇴 기록, 살아 있는 카드·유물·노드 버프와의 참조 무결성 (`RD-19` §5·§9, `RD-03` §4).
        /// 카운터 축소·중복·충돌·정의 불일치를 거부한다. 맵 노드 인스턴스는 공식 경로에서 발급하지 않으므로 기록을 받지 않는다.
        /// </summary>
        private static void ValidateIdRegistry(
            OfficialRunSaveDTO dto,
            OfficialProductCatalog official,
            HashSet<string> officialCardSet,
            HashSet<string> nodeBuffSet,
            List<string> err)
        {
            var reg = dto.IdRegistry;
            if (reg == null)
            {
                err.Add("IdRegistry is required");
                return;
            }
            ValidateCounter(reg.NextCardSequence, "IdRegistry.NextCardSequence", err);
            ValidateCounter(reg.NextRelicSequence, "IdRegistry.NextRelicSequence", err);
            ValidateCounter(reg.NextNodeBuffSequence, "IdRegistry.NextNodeBuffSequence", err);
            ValidateCounter(reg.NextMapNodeSequence, "IdRegistry.NextMapNodeSequence", err);
            ValidateCounter(reg.NextBattleSessionSequence, "IdRegistry.NextBattleSessionSequence", err);
            if (reg.NextCardSequence < dto.NextCardInstanceId)
                err.Add($"IdRegistry.NextCardSequence {reg.NextCardSequence} < NextCardInstanceId {dto.NextCardInstanceId}");
            if (reg.Records == null)
            {
                err.Add("IdRegistry.Records is required");
                return;
            }

            var byKey = new Dictionary<(RunInstanceKind, int), OfficialRunInstanceRecordDTO>();
            var indexOf = new Dictionary<OfficialRunInstanceRecordDTO, int>();
            for (int i = 0; i < reg.Records.Count; i++)
            {
                var r = reg.Records[i];
                string w = $"IdRegistry.Records[{i}]";
                if (r == null) { err.Add(w + " is null"); continue; }
                if (!Enum.IsDefined(typeof(RunInstanceKind), r.Kind)) { err.Add($"{w} invalid Kind {(int)r.Kind}"); continue; }
                if (r.Kind == RunInstanceKind.MapNode) { err.Add($"{w} MapNode records are not issued by the official run"); continue; }
                int next = r.Kind == RunInstanceKind.Card ? reg.NextCardSequence
                    : r.Kind == RunInstanceKind.Relic ? reg.NextRelicSequence
                    : reg.NextNodeBuffSequence;
                if (r.Sequence < 1 || r.Sequence >= next)
                    err.Add($"{w} {r.Kind} #{r.Sequence} collides with next counter {next}");
                bool knownDefinition =
                    r.Kind == RunInstanceKind.Card ? r.DefinitionId != null && officialCardSet.Contains(r.DefinitionId)
                    : r.Kind == RunInstanceKind.Relic ? !string.IsNullOrWhiteSpace(r.DefinitionId) && official.Relics.TryGet(r.DefinitionId, out _)
                    : r.DefinitionId != null && nodeBuffSet.Contains(r.DefinitionId);
                if (!knownDefinition)
                    err.Add($"{w} unknown {r.Kind} definition '{r.DefinitionId ?? "null"}'");
                if (byKey.ContainsKey((r.Kind, r.Sequence)))
                {
                    err.Add($"{w} duplicate {r.Kind} #{r.Sequence}");
                    continue;
                }
                byKey[(r.Kind, r.Sequence)] = r;
                indexOf[r] = i;
            }

            bool MatchesActive(RunInstanceKind kind, int sequence, string definitionId) =>
                byKey.TryGetValue((kind, sequence), out var rec) && !rec.Retired
                && string.Equals(rec.DefinitionId, definitionId, StringComparison.Ordinal);

            var liveCards = new HashSet<int>();
            if (dto.Deck != null)
            {
                for (int i = 0; i < dto.Deck.Count; i++)
                {
                    var c = dto.Deck[i];
                    if (c == null) continue;
                    liveCards.Add(c.InstanceId);
                    if (!MatchesActive(RunInstanceKind.Card, c.InstanceId, c.CardId))
                        err.Add($"Deck[{i}] has no matching active IdRegistry record (Card #{c.InstanceId} '{c.CardId ?? "null"}')");
                }
            }
            var liveRelics = new HashSet<int>();
            if (dto.OwnedRelicRecords != null)
            {
                for (int i = 0; i < dto.OwnedRelicRecords.Count; i++)
                {
                    var r = dto.OwnedRelicRecords[i];
                    if (r == null) continue;
                    liveRelics.Add(r.InstanceSequence);
                    if (!MatchesActive(RunInstanceKind.Relic, r.InstanceSequence, r.RelicId))
                        err.Add($"OwnedRelicRecords[{i}] has no matching active IdRegistry record (Relic #{r.InstanceSequence} '{r.RelicId ?? "null"}')");
                }
            }
            var liveBuffs = new HashSet<int>();
            if (dto.NodeBuffs != null)
            {
                for (int i = 0; i < dto.NodeBuffs.Count; i++)
                {
                    var b = dto.NodeBuffs[i];
                    if (b == null) continue;
                    liveBuffs.Add(b.InstanceSequence);
                    if (!MatchesActive(RunInstanceKind.NodeBuff, b.InstanceSequence, b.DefinitionId))
                        err.Add($"NodeBuffs[{i}] has no matching active IdRegistry record (NodeBuff #{b.InstanceSequence} '{b.DefinitionId ?? "null"}')");
                }
            }
            foreach (var kv in byKey)
            {
                var rec = kv.Value;
                if (rec.Retired) continue;
                bool live = rec.Kind == RunInstanceKind.Card ? liveCards.Contains(rec.Sequence)
                    : rec.Kind == RunInstanceKind.Relic ? liveRelics.Contains(rec.Sequence)
                    : liveBuffs.Contains(rec.Sequence);
                if (!live)
                    err.Add($"IdRegistry.Records[{indexOf[rec]}] active {rec.Kind} #{rec.Sequence} has no live instance");
            }
        }

        /// <summary>F-03: RD17-N08 상점 인장 사용 표식. 인장 보유·공식 상점 칸·그 칸의 갱신된 방문과 일치해야 한다. 값을 추정·보정하지 않는다.</summary>
        private static void ValidateShopSeal(OfficialRunSaveDTO dto, RunMapLayout layout, List<string> err)
        {
            string node = dto.ShopSealUsedNodeId;
            if (node == null) return;
            if (!IsValidOfficialNodeId(node))
            {
                err.Add($"ShopSealUsedNodeId '{node}' is not a valid node id");
                return;
            }
            if (dto.Relics == null || !dto.Relics.Contains(RelicIds.NormalShopSeal))
                err.Add($"ShopSealUsedNodeId '{node}' is set but {RelicIds.NormalShopSeal} is not owned");
            if (layout != null && layout.KindAt(node[1] - '0', node[4] - '0') != NodeKind.Shop)
                err.Add($"ShopSealUsedNodeId '{node}' is not a shop node");
            if (dto.ShopVisits == null || !dto.ShopVisits.Any(v => v != null && string.Equals(v.NodeId, node, StringComparison.Ordinal) && v.RefreshCount >= 1))
                err.Add($"ShopSealUsedNodeId '{node}' has no refreshed shop visit");
        }

        /// <summary>
        /// F-02: 저장 단계와 현재 칸·활성 후보·Outcome·정산 대상의 교차 검증 (`RD-19` §5·§9). 과거 칸의 완료 기록은 활성 후보로 보지 않는다.
        /// 단계를 바꾸거나 후보를 고치지 않는다.
        /// </summary>
        private static void ValidatePhase(OfficialRunSaveDTO dto, RunMapLayout layout, List<string> err)
        {
            var phase = dto.Phase;
            if (!Enum.IsDefined(typeof(OfficialRunSavePhase), phase)) return; // 위에서 기록했다
            bool ended = dto.Outcome != RunOutcome.InProgress;
            if (phase == OfficialRunSavePhase.SettlementPending)
            {
                if (!ended) err.Add("Phase SettlementPending requires an ended Outcome");
                if (dto.Settlement == null) err.Add("Phase SettlementPending requires Settlement");
                return;
            }
            if (ended) err.Add($"Phase {phase} requires Outcome InProgress (got {dto.Outcome})");
            if (dto.Settlement != null) err.Add($"Settlement is only allowed in Phase SettlementPending (got {phase})");

            if (layout == null || dto.Floor < 1 || dto.Floor > RunMapLayout.FloorCount
                || dto.StageIndex < 0 || dto.StageIndex >= RunMap.NodesPerFloor || string.IsNullOrWhiteSpace(dto.RunId))
                return; // 칸을 특정할 수 없다 (위에서 기록했다)

            string cur = RunState.NodeId(dto.Floor, dto.StageIndex + 1);
            string curKey = dto.RunId + ":" + cur;
            var kind = layout.KindAt(dto.Floor, dto.StageIndex + 1);
            bool combatKind = kind == NodeKind.Battle || kind == NodeKind.Elite || kind == NodeKind.Boss;

            var rewards = (dto.FixedBattleRewards ?? new List<OfficialFixedBattleRewardDTO>())
                .Where(r => r != null && string.Equals(r.NodeId, cur, StringComparison.Ordinal)).ToList();
            bool anyReward = rewards.Count > 0;
            bool rewardActive = rewards.Any(r => !r.Confirmed);
            bool shopActive = dto.ShopVisits != null && dto.ShopVisits.Any(v => v != null && string.Equals(v.NodeId, cur, StringComparison.Ordinal) && !v.Closed);
            bool restActive = dto.RestSessions != null && dto.RestSessions.Any(s => s != null && string.Equals(s.NodeId, cur, StringComparison.Ordinal) && !s.Consumed);
            // 특수 전투 보상·전투 실행이 확정된 세션은 다음 호출에서 해결로 정리되는 상태다 (OfficialEventFlow.ApplySpecialBattleVictory).
            var openEvents = (dto.EventSessions ?? new List<OfficialEventSessionDTO>())
                .Where(s => s != null && string.Equals(s.NodeId, cur, StringComparison.Ordinal) && !s.Resolved
                    && !(s.BattlePending && !string.IsNullOrWhiteSpace(s.BattleExecutionId)
                        && (rewards.Any(r => r.Confirmed && string.Equals(r.BattleExecutionId, s.BattleExecutionId, StringComparison.Ordinal))
                            || (dto.ConfirmedBattleExecutionKeys != null && dto.ConfirmedBattleExecutionKeys.Contains(s.BattleExecutionId)))))
                .ToList();
            bool eventActive = openEvents.Count > 0;
            bool eventBattlePending = openEvents.Any(s => s.BattlePending);
            bool forcedPending = dto.PendingForcedBattleNodeKeys != null && dto.PendingForcedBattleNodeKeys.Contains(curKey);
            bool completed = dto.CompletedNodeProgressionKeys != null && dto.CompletedNodeProgressionKeys.Contains(curKey);

            bool ok;
            switch (phase)
            {
                case OfficialRunSavePhase.Map:
                    ok = !rewardActive && !shopActive && !restActive && !eventActive && !forcedPending;
                    break;
                case OfficialRunSavePhase.BattleEntry:
                    ok = !rewardActive && !shopActive && !restActive && !completed
                        && ((combatKind && !eventActive && !anyReward)
                            || (kind == NodeKind.Event && eventBattlePending && forcedPending));
                    break;
                case OfficialRunSavePhase.RewardPending:
                    ok = rewardActive && (combatKind || kind == NodeKind.Event) && !shopActive && !restActive && !completed;
                    break;
                case OfficialRunSavePhase.ShopOpen:
                    ok = kind == NodeKind.Shop && shopActive && !rewardActive && !eventActive && !restActive && !completed;
                    break;
                case OfficialRunSavePhase.EventPending:
                    ok = kind == NodeKind.Event && eventActive && !eventBattlePending && !forcedPending
                        && !rewardActive && !shopActive && !restActive && !completed;
                    break;
                case OfficialRunSavePhase.RestPending:
                    ok = kind == NodeKind.Rest && restActive && !rewardActive && !shopActive && !eventActive && !completed;
                    break;
                default:
                    ok = false;
                    break;
            }
            if (!ok)
                err.Add($"Phase {phase} contradicts current node {cur} ({kind}): reward={rewardActive}, shop={shopActive}, event={eventActive}, eventBattle={eventBattlePending}, rest={restActive}, forcedBattle={forcedPending}, completed={completed}");
        }

        /// <summary>
        /// A-01: 확정 정산 대상과 런 상태의 정합성 (`RD-19` §7, `RD-13` §5). 확정값을 다시 계산해 쓰지 않으며, 저장된 값이 런 상태와 어긋나면 거부한다.
        /// </summary>
        private static void ValidateSettlement(OfficialRunSaveDTO dto, List<string> err)
        {
            var s = dto.Settlement;
            if (s == null) return;
            if (!string.Equals(s.RunId, dto.RunId, StringComparison.Ordinal))
                err.Add($"Settlement.RunId '{s.RunId ?? "null"}' does not match RunId '{dto.RunId ?? "null"}'");
            if (!Enum.IsDefined(typeof(RunOutcome), s.Outcome) || s.Outcome == RunOutcome.InProgress || s.Outcome != dto.Outcome)
                err.Add($"Settlement.Outcome {s.Outcome} does not match ended Outcome {dto.Outcome}");
            if (dto.Floor >= 1 && dto.Floor <= RunMapLayout.FloorCount && dto.StageIndex >= 0 && dto.StageIndex < RunMap.NodesPerFloor
                && !string.Equals(s.EndNodeId, RunState.NodeId(dto.Floor, dto.StageIndex + 1), StringComparison.Ordinal))
                err.Add($"Settlement.EndNodeId '{s.EndNodeId ?? "null"}' does not match current node");
            if (!string.Equals(s.ClassId, dto.StartClass, StringComparison.Ordinal))
                err.Add($"Settlement.ClassId '{s.ClassId ?? "null"}' does not match StartClass");
            if (!string.Equals(s.DifficultyId, dto.DifficultyId, StringComparison.Ordinal))
                err.Add($"Settlement.DifficultyId '{s.DifficultyId ?? "null"}' does not match DifficultyId");

            // 패배 원인: 런 덱 0장 우선, 그다음 HP 0 (RunStatisticsFlow.TryClassifyDefeat와 같은 계약)
            RunDefeatCause expectedCause;
            string expectedKey = null;
            if (dto.Outcome != RunOutcome.Defeat) expectedCause = RunDefeatCause.None;
            else if (!string.IsNullOrEmpty(dto.EmptyDeckDefeatCauseKey)) { expectedCause = RunDefeatCause.RunDeckEmpty; expectedKey = dto.EmptyDeckDefeatCauseKey; }
            else if (dto.CurrentHp <= 0) expectedCause = RunDefeatCause.PlayerHpZero;
            else { expectedCause = RunDefeatCause.None; err.Add("Settlement has an unclassified defeat (no empty-deck cause and HP > 0)"); }
            if (s.DefeatCause != expectedCause || !string.Equals(s.DefeatCauseKey, expectedKey, StringComparison.Ordinal))
                err.Add($"Settlement.DefeatCause {s.DefeatCause}/'{s.DefeatCauseKey ?? "null"}' does not match {expectedCause}/'{expectedKey ?? "null"}'");

            if (s.CompletedNodeIds == null)
            {
                err.Add("Settlement.CompletedNodeIds is required");
            }
            else
            {
                var expectedCompleted = new List<string>();
                for (int f = 1; f <= RunMapLayout.FloorCount; f++)
                    for (int n = 1; n <= RunMap.NodesPerFloor; n++)
                    {
                        string id = RunState.NodeId(f, n);
                        if (dto.CompletedNodeProgressionKeys != null && dto.CompletedNodeProgressionKeys.Contains(dto.RunId + ":" + id))
                            expectedCompleted.Add(id);
                    }
                if (!s.CompletedNodeIds.SequenceEqual(expectedCompleted, StringComparer.Ordinal))
                    err.Add("Settlement.CompletedNodeIds does not match CompletedNodeProgressionKeys");
            }

            bool reachedNone = s.ReachedFloor == 0 && s.ReachedNode == 0;
            bool reachedValid = reachedNone
                ? s.ReachedNodeId == null
                : s.ReachedFloor >= 1 && s.ReachedFloor <= RunMapLayout.FloorCount && s.ReachedNode >= 1 && s.ReachedNode <= RunMap.NodesPerFloor
                    && string.Equals(s.ReachedNodeId, RunState.NodeId(s.ReachedFloor, s.ReachedNode), StringComparison.Ordinal)
                    && (s.ReachedFloor < dto.Floor || (s.ReachedFloor == dto.Floor && s.ReachedNode <= dto.StageIndex + 1));
            if (!reachedValid)
                err.Add($"Settlement.Reached {s.ReachedFloor}/{s.ReachedNode}/'{s.ReachedNodeId ?? "null"}' is invalid");

            if (dto.Statistics != null)
            {
                if (s.ActivePlayMilliseconds != dto.Statistics.ActivePlayMilliseconds)
                    err.Add($"Settlement.ActivePlayMilliseconds {s.ActivePlayMilliseconds} does not match Statistics {dto.Statistics.ActivePlayMilliseconds}");
                int kills = dto.Statistics.KillKeys?.Count ?? 0;
                if (s.EnemyKillCount != kills)
                    err.Add($"Settlement.EnemyKillCount {s.EnemyKillCount} does not match Statistics kill keys {kills}");
                if (s.BossKills == null || dto.Statistics.BossKills == null
                    || !s.BossKills.Select(BossKillKey).SequenceEqual(dto.Statistics.BossKills.Select(BossKillKey), StringComparer.Ordinal))
                    err.Add("Settlement.BossKills does not match Statistics.BossKills");
            }
            if (s.FinalDeck == null || dto.Deck == null
                || !s.FinalDeck.Select(c => c == null ? null : c.InstanceId + "|" + c.CardId)
                    .SequenceEqual(dto.Deck.Where(c => c != null && !c.FromFusion).Select(c => c.InstanceId + "|" + c.CardId), StringComparer.Ordinal))
                err.Add("Settlement.FinalDeck does not match the run deck (fusion results excluded)");
            if (s.FinalRelicIds == null || dto.Relics == null
                || !s.FinalRelicIds.SequenceEqual(dto.Relics.Where(id => !string.IsNullOrEmpty(id)), StringComparer.Ordinal))
                err.Add("Settlement.FinalRelicIds does not match Relics");
        }

        private static string BossKillKey(OfficialBossKillDTO b) =>
            b == null ? null : b.BossDefinitionId + "|" + b.Floor.ToString(CultureInfo.InvariantCulture) + "|" + b.BattleExecutionId;

        /// <summary>
        /// 검증된 <see cref="OfficialRunSaveDTO"/>를 새 <see cref="RunState"/>로 원자적 인메모리 복원한다.
        /// 실패하면 <see cref="OfficialRunSaveFormatException"/>을 던지며, 어떤 외부 상태도 변경하지 않는다.
        /// 파일 I/O, UI 전환, 전투 시작, 보상/후보 재생성, 난수 소비를 수행하지 않는다.
        /// </summary>
        public static RunState Restore(OfficialRunSaveDTO dto, OfficialProductCatalog official)
        {
            if (TryRestore(dto, official, out var run, out var errors))
                return run;
            throw new OfficialRunSaveFormatException("OfficialRunSave restore rejected: " + string.Join("; ", errors));
        }

        /// <summary>
        /// <see cref="OfficialRunSaveDTO"/>를 원자적으로 검증·복원한다.
        /// 실패 시 <paramref name="run"/>은 null이며, 호출자의 기존 <see cref="RunState"/>는 건드리지 않는다.
        /// </summary>
        public static bool TryRestore(
            OfficialRunSaveDTO dto,
            OfficialProductCatalog official,
            out RunState run,
            out IReadOnlyList<string> errors)
        {
            run = null;
            if (!Validate(dto, official, out errors))
                return false;

            var candidate = new RunState(RunMode.FiveFloors)
            {
                ContentFingerprint = dto.ContentFingerprint,
                RunId = dto.RunId,
                RngSeed = dto.RngSeed,
                StartClass = dto.StartClass,
                Floor = dto.Floor,
                StageIndex = dto.StageIndex,
                CurrentHp = dto.CurrentHp,
                MaxHp = dto.MaxHp,
                BaseMaxHp = dto.BaseMaxHp,
                PermanentMaxHpDelta = dto.PermanentMaxHpDelta,
                MaxHpBaselineInitialized = dto.MaxHpBaselineInitialized,
                LastComputedMaxHp = dto.LastComputedMaxHp,
                Gold = dto.Gold,
                StartCrystal = dto.StartCrystal,
                TutorialEnabled = dto.TutorialEnabled,
                TutorialCompleted = dto.TutorialCompleted,
                NextCardInstanceId = dto.NextCardInstanceId,
                NextNodeBuffAcquisitionOrder = dto.NextNodeBuffAcquisitionOrder,
                NextFloorDebuffSequence = dto.NextFloorDebuffSequence,
                NextRunEffectEventSequence = dto.NextRunEffectEventSequence,
                ShopSealUsedNodeId = dto.ShopSealUsedNodeId
            };
            candidate.RestoreOutcomeDirect(dto.Outcome);
            candidate.UnlockedRelicsAtStart = dto.UnlockedRelicsAtStart.ToList();

            // 1. 45-node official map layout restored without re-rolling RNG (FIX-05)
            candidate.RestoreMapLayout(RunMapLayout.FromMidRestPositions(dto.Map.MidRestPositions));
            candidate.VisitedNodeIds.AddRange(dto.Map.VisitedNodeIds);
            foreach (var kv in dto.Map.NodeEventIds)
                candidate.NodeEventIds[kv.Key] = kv.Value;

            // 2. RunIdRegistry (F-01): 저장된 발급 카운터·은퇴 기록을 기존 RunIdRegistry.TryRestore로 복원한다. 번호를 다시 발급하지 않는다.
            var runLifetimeId = new RunLifetimeId(dto.RunId);
            var idRecords = dto.IdRegistry.Records.Select(r => new RunInstanceRecord(
                new RunInstanceId(runLifetimeId, r.Kind, r.Sequence),
                new StaticContentId(RunInstanceRecord.ExpectedStaticKind(r.Kind), r.DefinitionId),
                r.Retired)).ToList();
            var idCheck = RunIdRegistry.TryRestore(
                runLifetimeId,
                idRecords,
                dto.IdRegistry.NextCardSequence,
                dto.IdRegistry.NextRelicSequence,
                dto.IdRegistry.NextNodeBuffSequence,
                dto.IdRegistry.NextMapNodeSequence,
                dto.IdRegistry.NextBattleSessionSequence,
                out var registry);
            if (!idCheck.IsValid)
            {
                errors = new[] { "IdRegistry restore rejected: " + idCheck.Reason };
                return false;
            }

            foreach (var c in dto.Deck)
            {
                candidate.Deck.Add(new RunCard
                {
                    InstanceId = c.InstanceId,
                    CardId = c.CardId,
                    Upgraded = false,
                    FromFusion = c.FromFusion
                });
            }

            // 3. Relics
            candidate.Relics.AddRange(dto.Relics);
            var relicRecords = new List<RunRelicRecord>(dto.OwnedRelicRecords.Count);
            foreach (var r in dto.OwnedRelicRecords)
            {
                var instId = new RunInstanceId(runLifetimeId, RunInstanceKind.Relic, r.InstanceSequence);
                relicRecords.Add(new RunRelicRecord(instId, r.RelicId, r.Source, r.GrantKey, r.AcquisitionOrder, r.AcquiredFloor, r.AcquiredNodeId));
            }
            candidate.RestoreOwnedRelicState(relicRecords, dto.AppliedRelicGrantKeys, dto.NextRelicAcquisitionOrder);
            foreach (var kv in dto.RelicUsedThisRun) candidate.RelicUsedThisRun[kv.Key] = kv.Value;
            foreach (var kv in dto.RelicCounters) candidate.RelicCounters[kv.Key] = kv.Value;

            // 4. Persistent Effects & CID1
            foreach (var b in dto.NodeBuffs)
            {
                var instId = new RunInstanceId(runLifetimeId, RunInstanceKind.NodeBuff, b.InstanceSequence);
                candidate.NodeBuffs.Add(new RunNodeBuff(
                    instId, b.DefinitionId, b.EffectKind, b.Value, b.RemainingNodes,
                    b.AcquiredNodeId, b.AcquiredFloor, b.AcquisitionOrder));
            }
            foreach (var d in dto.FloorDebuffs)
            {
                candidate.FloorDebuffs.Add(new RunFloorDebuff(
                    d.InstanceSequence, dto.RunId, d.DefinitionId, d.Floor,
                    d.SourceKind, d.CauseId, d.Purifiable, d.EffectKind, d.Value));
            }
            foreach (var k in dto.AppliedFloorDebuffSettlementKeys)
                candidate.AppliedFloorDebuffSettlementKeys.Add(k);

            var tempMods = dto.TemporaryMaxHpModifiers.Select(m => new RunTemporaryMaxHpModifier(
                m.ModifierId,
                m.Bonus,
                m.ScopeFloor,
                m.BoundNodeBuffInstanceSequence.HasValue
                    ? (RunInstanceId?)new RunInstanceId(runLifetimeId, RunInstanceKind.NodeBuff, m.BoundNodeBuffInstanceSequence.Value)
                    : null)).ToList();

            // 5. Progression & completion keys
            foreach (var k in dto.CompletedNodeKeys) candidate.CompletedNodeKeys.Add(k);
            foreach (var k in dto.CompletedFloorTransitionKeys) candidate.CompletedFloorTransitionKeys.Add(k);
            foreach (var k in dto.ConsumedRestNodeIds) candidate.ConsumedRestNodeIds.Add(k);
            var confirmations = dto.ConfirmedNodeEffects.Select(c =>
                new NodeEffectConfirmation(dto.RunId, c.Floor, c.NodeId, c.EffectId, c.SourceTag, c.ConfirmationKey)).ToList();
            candidate.RestoreProgressionState(
                confirmations,
                dto.CompletedNodeProgressionKeys,
                dto.CompletedFloorHealKeys,
                tempMods,
                dto.RetiredTemporaryMaxHpModifierIds,
                dto.PendingForcedBattleNodeKeys);

            // 6. Confirmed Candidates (D-04 — restored in-memory without re-roll or re-execution)
            var rewards = new List<FixedBattleReward>(dto.FixedBattleRewards.Count);
            foreach (var r in dto.FixedBattleRewards)
            {
                var fixedReward = new FixedBattleReward(
                    r.RewardKey, dto.RunId, r.Floor, r.NodeId, r.Kind, r.IsTopReward,
                    r.Gold, r.VictoryHealRequested, r.CardChoices.ToArray(),
                    r.RelicOfferId, r.RelicOfferStatus, r.RelicChannel, r.EventId, r.BattleExecutionId)
                {
                    Confirmed = r.Confirmed,
                    ClaimedCardId = r.ClaimedCardId,
                    ClaimedCardInstanceId = r.ClaimedCardInstanceId,
                    VictoryHealApplied = r.VictoryHealAppliedRequested.HasValue
                        ? new VictoryHealRecord(
                            r.VictoryHealAppliedRequested.Value,
                            r.VictoryHealAppliedActual.Value,
                            r.VictoryHealAppliedOverheal.Value)
                        : null
                };
                rewards.Add(fixedReward);
            }

            var confirmedShopTxSet = new HashSet<string>(dto.ConfirmedShopTransactionKeys, StringComparer.Ordinal);
            var shopVisits = new List<OfficialShopVisit>(dto.ShopVisits.Count);
            foreach (var v in dto.ShopVisits)
            {
                int restoredRemovals = 0;
                for (int k = 1; k <= OfficialShopPrices.MaxRemovalsPerVisit; k++)
                {
                    if (confirmedShopTxSet.Contains(OfficialShopFlow.RemovalTransactionKey(v.VisitId, k)))
                        restoredRemovals++;
                }
                if (v.RemovalUsed && restoredRemovals < OfficialShopPrices.MaxRemovalsPerVisit)
                    restoredRemovals = OfficialShopPrices.MaxRemovalsPerVisit;
                bool restoredRemovalUsed = v.RemovalUsed || restoredRemovals >= OfficialShopPrices.MaxRemovalsPerVisit;

                var visit = new OfficialShopVisit(v.VisitId, dto.RunId, v.Floor, v.NodeId)
                {
                    Generation = v.Generation,
                    RefreshCount = v.RefreshCount,
                    RemovalCount = restoredRemovals,
                    RemovalUsed = restoredRemovalUsed,
                    Closed = v.Closed,
                    RelicSlotStatus = v.RelicSlotStatus,
                    NextBuffDurationSalt = v.NextBuffDurationSalt,
                    NextConfirmationGeneration = v.NextConfirmationGeneration
                };
                foreach (var o in v.Offers)
                    visit.MutableOffers.Add(new OfficialShopOffer(o.OfferId, v.VisitId, o.Generation, o.Slot, o.Kind, o.DefinitionId, o.Price, o.Sold));
                foreach (var p in v.PurchasedDefinitionIds)
                    visit._purchasedIds.Add(p);
                shopVisits.Add(visit);
            }

            var restSessions = new List<OfficialRestSession>(dto.RestSessions.Count);
            foreach (var s in dto.RestSessions)
            {
                var defs = new List<NodeBuffDefinition>(s.BuffCandidateIds.Count);
                foreach (var id in s.BuffCandidateIds)
                {
                    if (!NodeBuffDefinition.TryGetOfficial(id, out var def))
                    {
                        errors = new[] { $"RestSession '{s.SessionId}' unknown official node buff '{id}'" };
                        return false;
                    }
                    defs.Add(def);
                }
                var session = new OfficialRestSession(s.SessionId, dto.RunId, s.Floor, s.NodeId, defs.AsReadOnly())
                {
                    Consumed = s.Consumed,
                    ConsumedChoice = s.ConsumedChoice,
                    ConsumedEffectKey = s.ConsumedEffectKey
                };
                restSessions.Add(session);
            }

            candidate.RestoreConfirmedCandidatesAndKeys(
                rewards,
                dto.ConfirmedBattleRewardKeys,
                dto.ConfirmedBattleExecutionKeys,
                dto.TopRewardClaimKey,
                dto.ClaimedTopCardId,
                dto.ClaimedTopCardInstanceId,
                dto.EmptyDeckDefeatCauseKey,
                shopVisits,
                dto.ConfirmedShopTransactionKeys,
                dto.ShopRemovalUsedNodes,
                restSessions,
                dto.ConfirmedRestCauseKeys);

            if (dto.EventSessions.Count > 0 || dto.NextEventGeneration > 1)
            {
                var book = new OfficialEventBook { NextGeneration = dto.NextEventGeneration };
                foreach (var s in dto.EventSessions)
                {
                    book.Sessions[s.NodeId] = new OfficialEventSession
                    {
                        RunId = dto.RunId,
                        NodeId = s.NodeId,
                        EventId = s.EventId,
                        Generation = s.Generation,
                        Resolved = s.Resolved,
                        Option1Cards = s.Option1Cards.ToList(),
                        Option2Cards = s.Option2Cards.ToList(),
                        DevilRelic = s.DevilRelic,
                        ChestRelic = s.ChestRelic,
                        AltarBuff1 = s.AltarBuff1,
                        AltarBuff2 = s.AltarBuff2,
                        VictoryCards = s.VictoryCards.ToList(),
                        AwaitingCard = s.AwaitingCard,
                        AwaitOption = s.AwaitOption,
                        AwaitingIntermediate = s.AwaitingIntermediate,
                        BattlePending = s.BattlePending,
                        BattleRewardsDone = s.BattleRewardsDone,
                        BattleAborted = s.BattleAborted,
                        EncounterId = s.EncounterId,
                        BattleExecutionId = s.BattleExecutionId,
                        BranchRolled = s.BranchRolled,
                        BranchBattle = s.BranchBattle,
                        BranchSuccess = s.BranchSuccess,
                        BranchCard = s.BranchCard
                    };
                }
                candidate.OfficialEvents = book;
            }

            // 7. Restore RNG state without consuming RNG (FIX-07)
            if (!candidate.TryRestoreRngState(dto.RngState, out string rngError))
            {
                errors = new[] { "failed to restore RngState: " + rngError };
                return false;
            }

            // 8. Restore Statistics (D-03)
            var bossKills = dto.Statistics.BossKills.Select(b =>
                new RunBossKillRecord(b.BossDefinitionId, b.Floor, b.BattleExecutionId)).ToList();
            candidate.Statistics.RestorePersistentState(
                dto.Statistics.ActivePlayMilliseconds,
                dto.Statistics.KillKeys,
                dto.Statistics.SettledBattleKeys,
                dto.Statistics.EnteredNodeKeys,
                bossKills);

            // 8-1. 확정 정산 대상 (A-01): 저장된 값으로 결과 스냅숏을 고정하고 종료 확정을 연결한다. 다시 계산하지 않으며 프로필 정산을 실행하지 않는다.
            if (dto.Settlement != null)
            {
                var s = dto.Settlement;
                var snapshot = new RunResultSnapshot(
                    s.RunId,
                    s.ClassId,
                    s.DifficultyId,
                    candidate.Mode,
                    s.Outcome,
                    s.DefeatCause,
                    s.DefeatCauseKey,
                    s.ReachedFloor,
                    s.ReachedNode,
                    s.ReachedNodeId,
                    s.CompletedNodeIds,
                    s.ActivePlayMilliseconds,
                    s.EnemyKillCount,
                    s.BossKills.Select(b => new RunBossKillRecord(b.BossDefinitionId, b.Floor, b.BattleExecutionId)),
                    s.FinalDeck.Select(c => new RunResultCard(c.InstanceId, c.CardId, false)),
                    s.FinalRelicIds);
                candidate.Statistics.Seal(snapshot);
                candidate.EndConfirmation = new RunEndConfirmation(candidate, snapshot);
            }

            // 9. Attach IdRegistry & non-persisted OfficialProductCatalog
            candidate.RestoreIdRegistry(registry);
            candidate.AttachOfficialCatalog(official);

            run = candidate;
            errors = Array.Empty<string>();
            return true;
        }

        /// <summary>결정적 JSON 직렬화. 같은 상태는 항상 같은 문자열이며 난수를 소비하지 않는다.</summary>
        public static string ToJson(OfficialRunSaveDTO dto)
        {
            if (dto == null) throw new ArgumentNullException(nameof(dto));
            if (dto.RngState == null) throw new OfficialRunSaveFormatException("RngState is required for serialization");
            if (dto.Map == null) throw new OfficialRunSaveFormatException("Map is required for serialization");
            if (dto.Statistics == null) throw new OfficialRunSaveFormatException("Statistics is required for serialization");
            if (dto.IdRegistry == null || dto.IdRegistry.Records == null) throw new OfficialRunSaveFormatException("IdRegistry is required for serialization");

            var sb = new StringBuilder(2048);
            sb.Append('{');
            WriteInt(sb, "SaveVersion", dto.SaveVersion, first: true);
            WriteStr(sb, "ContentFingerprint", dto.ContentFingerprint);
            WriteStr(sb, "RunId", dto.RunId);
            WriteStr(sb, "StartClass", dto.StartClass);
            WriteStr(sb, "DifficultyId", dto.DifficultyId);
            WriteStr(sb, "Phase", dto.Phase.ToString());
            WriteStr(sb, "Outcome", dto.Outcome.ToString());
            WriteBool(sb, "TutorialEnabled", dto.TutorialEnabled);
            WriteBool(sb, "TutorialCompleted", dto.TutorialCompleted);
            WriteLong(sb, "RngSeed", dto.RngSeed);

            WriteInt(sb, "Floor", dto.Floor);
            WriteInt(sb, "StageIndex", dto.StageIndex);
            WriteInt(sb, "CurrentHp", dto.CurrentHp);
            WriteInt(sb, "MaxHp", dto.MaxHp);
            WriteInt(sb, "BaseMaxHp", dto.BaseMaxHp);
            WriteInt(sb, "PermanentMaxHpDelta", dto.PermanentMaxHpDelta);
            WriteBool(sb, "MaxHpBaselineInitialized", dto.MaxHpBaselineInitialized);
            WriteInt(sb, "LastComputedMaxHp", dto.LastComputedMaxHp);
            WriteInt(sb, "Gold", dto.Gold);
            WriteInt(sb, "StartCrystal", dto.StartCrystal);
            WriteStrList(sb, "UnlockedRelicsAtStart", dto.UnlockedRelicsAtStart);

            sb.Append(",\"Map\":{");
            WriteInt(sb, "RuleVersion", dto.Map.RuleVersion, first: true);
            WriteIntList(sb, "MidRestPositions", dto.Map.MidRestPositions);
            WriteStr(sb, "CurrentNodeId", dto.Map.CurrentNodeId);
            WriteStrList(sb, "VisitedNodeIds", dto.Map.VisitedNodeIds);
            WriteStrDict(sb, "NodeEventIds", dto.Map.NodeEventIds);
            sb.Append('}');

            WriteInt(sb, "NextCardInstanceId", dto.NextCardInstanceId);
            WriteArray(sb, "Deck", dto.Deck, (w, c) =>
            {
                w.Append('{');
                WriteInt(w, "InstanceId", c.InstanceId, first: true);
                WriteStr(w, "CardId", c.CardId);
                WriteBool(w, "FromFusion", c.FromFusion);
                w.Append('}');
            });

            WriteStrList(sb, "Relics", dto.Relics);
            WriteArray(sb, "OwnedRelicRecords", dto.OwnedRelicRecords, (w, r) =>
            {
                w.Append('{');
                WriteInt(w, "InstanceSequence", r.InstanceSequence, first: true);
                WriteStr(w, "RelicId", r.RelicId);
                WriteStr(w, "Source", r.Source.ToString());
                WriteStr(w, "GrantKey", r.GrantKey);
                WriteInt(w, "AcquisitionOrder", r.AcquisitionOrder);
                WriteInt(w, "AcquiredFloor", r.AcquiredFloor);
                WriteStr(w, "AcquiredNodeId", r.AcquiredNodeId);
                w.Append('}');
            });
            WriteInt(sb, "NextRelicAcquisitionOrder", dto.NextRelicAcquisitionOrder);
            WriteStrList(sb, "AppliedRelicGrantKeys", dto.AppliedRelicGrantKeys);
            WriteBoolDict(sb, "RelicUsedThisRun", dto.RelicUsedThisRun);
            WriteIntDict(sb, "RelicCounters", dto.RelicCounters);

            WriteArray(sb, "NodeBuffs", dto.NodeBuffs, (w, b) =>
            {
                w.Append('{');
                WriteInt(w, "InstanceSequence", b.InstanceSequence, first: true);
                WriteStr(w, "DefinitionId", b.DefinitionId);
                WriteStr(w, "EffectKind", b.EffectKind.ToString());
                WriteInt(w, "Value", b.Value);
                WriteInt(w, "RemainingNodes", b.RemainingNodes);
                WriteStr(w, "AcquiredNodeId", b.AcquiredNodeId);
                WriteInt(w, "AcquiredFloor", b.AcquiredFloor);
                WriteInt(w, "AcquisitionOrder", b.AcquisitionOrder);
                w.Append('}');
            });
            WriteInt(sb, "NextNodeBuffAcquisitionOrder", dto.NextNodeBuffAcquisitionOrder);
            WriteArray(sb, "FloorDebuffs", dto.FloorDebuffs, (w, d) =>
            {
                w.Append('{');
                WriteInt(w, "InstanceSequence", d.InstanceSequence, first: true);
                WriteStr(w, "DefinitionId", d.DefinitionId);
                WriteInt(w, "Floor", d.Floor);
                WriteStr(w, "SourceKind", d.SourceKind.ToString());
                WriteStr(w, "CauseId", d.CauseId);
                WriteBool(w, "Purifiable", d.Purifiable);
                WriteStr(w, "EffectKind", d.EffectKind.ToString());
                WriteInt(w, "Value", d.Value);
                w.Append('}');
            });
            WriteInt(sb, "NextFloorDebuffSequence", dto.NextFloorDebuffSequence);
            WriteStrList(sb, "AppliedFloorDebuffSettlementKeys", dto.AppliedFloorDebuffSettlementKeys);
            WriteArray(sb, "TemporaryMaxHpModifiers", dto.TemporaryMaxHpModifiers, (w, m) =>
            {
                w.Append('{');
                WriteStr(w, "ModifierId", m.ModifierId, first: true);
                WriteInt(w, "Bonus", m.Bonus);
                WriteInt(w, "ScopeFloor", m.ScopeFloor);
                WriteNullableInt(w, "BoundNodeBuffInstanceSequence", m.BoundNodeBuffInstanceSequence);
                w.Append('}');
            });
            WriteStrList(sb, "RetiredTemporaryMaxHpModifierIds", dto.RetiredTemporaryMaxHpModifierIds);

            WriteArray(sb, "ConfirmedNodeEffects", dto.ConfirmedNodeEffects, (w, c) =>
            {
                w.Append('{');
                WriteInt(w, "Floor", c.Floor, first: true);
                WriteStr(w, "NodeId", c.NodeId);
                WriteStr(w, "EffectId", c.EffectId);
                WriteStr(w, "SourceTag", c.SourceTag);
                WriteStr(w, "ConfirmationKey", c.ConfirmationKey);
                w.Append('}');
            });
            WriteStrList(sb, "CompletedNodeKeys", dto.CompletedNodeKeys);
            WriteStrList(sb, "CompletedNodeProgressionKeys", dto.CompletedNodeProgressionKeys);
            WriteStrList(sb, "CompletedFloorTransitionKeys", dto.CompletedFloorTransitionKeys);
            WriteStrList(sb, "CompletedFloorHealKeys", dto.CompletedFloorHealKeys);
            WriteStrList(sb, "ConsumedRestNodeIds", dto.ConsumedRestNodeIds);
            WriteStrList(sb, "ConfirmedRestCauseKeys", dto.ConfirmedRestCauseKeys);
            WriteStrList(sb, "ConfirmedBattleRewardKeys", dto.ConfirmedBattleRewardKeys);
            WriteStrList(sb, "ConfirmedBattleExecutionKeys", dto.ConfirmedBattleExecutionKeys);
            WriteStrList(sb, "ConfirmedShopTransactionKeys", dto.ConfirmedShopTransactionKeys);
            WriteStrList(sb, "ShopRemovalUsedNodes", dto.ShopRemovalUsedNodes);
            WriteStrList(sb, "PendingForcedBattleNodeKeys", dto.PendingForcedBattleNodeKeys);

            WriteStr(sb, "TopRewardClaimKey", dto.TopRewardClaimKey);
            WriteStr(sb, "ClaimedTopCardId", dto.ClaimedTopCardId);
            WriteNullableInt(sb, "ClaimedTopCardInstanceId", dto.ClaimedTopCardInstanceId);
            WriteStr(sb, "EmptyDeckDefeatCauseKey", dto.EmptyDeckDefeatCauseKey);
            WriteStr(sb, "ShopSealUsedNodeId", dto.ShopSealUsedNodeId);
            WriteInt(sb, "NextRunEffectEventSequence", dto.NextRunEffectEventSequence);
            sb.Append(",\"IdRegistry\":{");
            WriteInt(sb, "NextCardSequence", dto.IdRegistry.NextCardSequence, first: true);
            WriteInt(sb, "NextRelicSequence", dto.IdRegistry.NextRelicSequence);
            WriteInt(sb, "NextNodeBuffSequence", dto.IdRegistry.NextNodeBuffSequence);
            WriteInt(sb, "NextMapNodeSequence", dto.IdRegistry.NextMapNodeSequence);
            WriteInt(sb, "NextBattleSessionSequence", dto.IdRegistry.NextBattleSessionSequence);
            WriteArray(sb, "Records", dto.IdRegistry.Records, (w, r) =>
            {
                w.Append('{');
                WriteStr(w, "Kind", r.Kind.ToString(), first: true);
                WriteInt(w, "Sequence", r.Sequence);
                WriteStr(w, "DefinitionId", r.DefinitionId);
                WriteBool(w, "Retired", r.Retired);
                w.Append('}');
            });
            sb.Append('}');

            WriteArray(sb, "FixedBattleRewards", dto.FixedBattleRewards, (w, r) =>
            {
                w.Append('{');
                WriteStr(w, "RewardKey", r.RewardKey, first: true);
                WriteInt(w, "Floor", r.Floor);
                WriteStr(w, "NodeId", r.NodeId);
                WriteStr(w, "Kind", r.Kind.ToString());
                WriteStr(w, "EventId", r.EventId);
                WriteStr(w, "BattleExecutionId", r.BattleExecutionId);
                WriteBool(w, "IsTopReward", r.IsTopReward);
                WriteInt(w, "Gold", r.Gold);
                WriteInt(w, "VictoryHealRequested", r.VictoryHealRequested);
                WriteStrList(w, "CardChoices", r.CardChoices);
                WriteStr(w, "RelicOfferId", r.RelicOfferId);
                WriteStr(w, "RelicOfferStatus", r.RelicOfferStatus.ToString());
                WriteStr(w, "RelicChannel", r.RelicChannel.HasValue ? r.RelicChannel.Value.ToString() : null);
                WriteBool(w, "Confirmed", r.Confirmed);
                WriteStr(w, "ClaimedCardId", r.ClaimedCardId);
                WriteNullableInt(w, "ClaimedCardInstanceId", r.ClaimedCardInstanceId);
                WriteNullableInt(w, "VictoryHealAppliedRequested", r.VictoryHealAppliedRequested);
                WriteNullableInt(w, "VictoryHealAppliedActual", r.VictoryHealAppliedActual);
                WriteNullableInt(w, "VictoryHealAppliedOverheal", r.VictoryHealAppliedOverheal);
                w.Append('}');
            });

            WriteArray(sb, "ShopVisits", dto.ShopVisits, (w, v) =>
            {
                w.Append('{');
                WriteStr(w, "VisitId", v.VisitId, first: true);
                WriteInt(w, "Floor", v.Floor);
                WriteStr(w, "NodeId", v.NodeId);
                WriteInt(w, "Generation", v.Generation);
                WriteInt(w, "RefreshCount", v.RefreshCount);
                WriteBool(w, "RemovalUsed", v.RemovalUsed);
                WriteBool(w, "Closed", v.Closed);
                WriteStr(w, "RelicSlotStatus", v.RelicSlotStatus.ToString());
                WriteArray(w, "Offers", v.Offers, (ow, o) =>
                {
                    ow.Append('{');
                    WriteStr(ow, "OfferId", o.OfferId, first: true);
                    WriteInt(ow, "Generation", o.Generation);
                    WriteInt(ow, "Slot", o.Slot);
                    WriteStr(ow, "Kind", o.Kind.ToString());
                    WriteStr(ow, "DefinitionId", o.DefinitionId);
                    WriteInt(ow, "Price", o.Price);
                    WriteBool(ow, "Sold", o.Sold);
                    ow.Append('}');
                });
                WriteStrList(w, "PurchasedDefinitionIds", v.PurchasedDefinitionIds);
                WriteInt(w, "NextBuffDurationSalt", v.NextBuffDurationSalt);
                WriteInt(w, "NextConfirmationGeneration", v.NextConfirmationGeneration);
                w.Append('}');
            });

            WriteArray(sb, "RestSessions", dto.RestSessions, (w, s) =>
            {
                w.Append('{');
                WriteStr(w, "SessionId", s.SessionId, first: true);
                WriteInt(w, "Floor", s.Floor);
                WriteStr(w, "NodeId", s.NodeId);
                WriteStrList(w, "BuffCandidateIds", s.BuffCandidateIds);
                WriteBool(w, "Consumed", s.Consumed);
                WriteStr(w, "ConsumedChoice", s.ConsumedChoice.ToString());
                WriteStr(w, "ConsumedEffectKey", s.ConsumedEffectKey);
                w.Append('}');
            });

            WriteInt(sb, "NextEventGeneration", dto.NextEventGeneration);
            WriteArray(sb, "EventSessions", dto.EventSessions, (w, s) =>
            {
                w.Append('{');
                WriteStr(w, "NodeId", s.NodeId, first: true);
                WriteStr(w, "EventId", s.EventId);
                WriteInt(w, "Generation", s.Generation);
                WriteBool(w, "Resolved", s.Resolved);
                WriteStrList(w, "Option1Cards", s.Option1Cards);
                WriteStrList(w, "Option2Cards", s.Option2Cards);
                WriteStr(w, "DevilRelic", s.DevilRelic);
                WriteStr(w, "ChestRelic", s.ChestRelic);
                WriteStr(w, "AltarBuff1", s.AltarBuff1);
                WriteStr(w, "AltarBuff2", s.AltarBuff2);
                WriteStrList(w, "VictoryCards", s.VictoryCards);
                WriteBool(w, "AwaitingCard", s.AwaitingCard);
                WriteInt(w, "AwaitOption", s.AwaitOption);
                WriteBool(w, "AwaitingIntermediate", s.AwaitingIntermediate);
                WriteBool(w, "BattlePending", s.BattlePending);
                WriteBool(w, "BattleRewardsDone", s.BattleRewardsDone);
                WriteBool(w, "BattleAborted", s.BattleAborted);
                WriteStr(w, "EncounterId", s.EncounterId);
                WriteStr(w, "BattleExecutionId", s.BattleExecutionId);
                WriteBool(w, "BranchRolled", s.BranchRolled);
                WriteBool(w, "BranchBattle", s.BranchBattle);
                WriteBool(w, "BranchSuccess", s.BranchSuccess);
                WriteBool(w, "BranchCard", s.BranchCard);
                w.Append('}');
            });

            sb.Append(",\"RngState\":").Append(dto.RngState.ToJson());

            sb.Append(",\"Statistics\":{");
            WriteLong(sb, "ActivePlayMilliseconds", dto.Statistics.ActivePlayMilliseconds, first: true);
            WriteStrList(sb, "KillKeys", dto.Statistics.KillKeys);
            WriteStrList(sb, "SettledBattleKeys", dto.Statistics.SettledBattleKeys);
            WriteStrList(sb, "EnteredNodeKeys", dto.Statistics.EnteredNodeKeys);
            WriteArray(sb, "BossKills", dto.Statistics.BossKills, (w, b) =>
            {
                w.Append('{');
                WriteStr(w, "BossDefinitionId", b.BossDefinitionId, first: true);
                WriteInt(w, "Floor", b.Floor);
                WriteStr(w, "BattleExecutionId", b.BattleExecutionId);
                w.Append('}');
            });
            sb.Append('}');

            if (dto.Settlement == null)
            {
                sb.Append(",\"Settlement\":null");
            }
            else
            {
                var st = dto.Settlement;
                sb.Append(",\"Settlement\":{");
                WriteStr(sb, "RunId", st.RunId, first: true);
                WriteStr(sb, "Outcome", st.Outcome.ToString());
                WriteStr(sb, "EndNodeId", st.EndNodeId);
                WriteStr(sb, "DefeatCause", st.DefeatCause.ToString());
                WriteStr(sb, "DefeatCauseKey", st.DefeatCauseKey);
                WriteStr(sb, "ClassId", st.ClassId);
                WriteStr(sb, "DifficultyId", st.DifficultyId);
                WriteInt(sb, "ReachedFloor", st.ReachedFloor);
                WriteInt(sb, "ReachedNode", st.ReachedNode);
                WriteStr(sb, "ReachedNodeId", st.ReachedNodeId);
                WriteStrList(sb, "CompletedNodeIds", st.CompletedNodeIds);
                WriteLong(sb, "ActivePlayMilliseconds", st.ActivePlayMilliseconds);
                WriteInt(sb, "EnemyKillCount", st.EnemyKillCount);
                WriteArray(sb, "BossKills", st.BossKills, (w, b) =>
                {
                    w.Append('{');
                    WriteStr(w, "BossDefinitionId", b.BossDefinitionId, first: true);
                    WriteInt(w, "Floor", b.Floor);
                    WriteStr(w, "BattleExecutionId", b.BattleExecutionId);
                    w.Append('}');
                });
                WriteArray(sb, "FinalDeck", st.FinalDeck, (w, c) =>
                {
                    w.Append('{');
                    WriteInt(w, "InstanceId", c.InstanceId, first: true);
                    WriteStr(w, "CardId", c.CardId);
                    w.Append('}');
                });
                WriteStrList(sb, "FinalRelicIds", st.FinalRelicIds);
                sb.Append('}');
            }

            sb.Append('}');
            return sb.ToString();
        }

        /// <summary>엄격한 JSON 역직렬화. 손상·미지원 버전·누락·추가/금지 필드·중복 키가 있으면 예외.</summary>
        public static OfficialRunSaveDTO FromJson(string json)
        {
            if (TryFromJson(json, out var dto, out string error))
                return dto;
            throw new OfficialRunSaveFormatException("OfficialRunSave JSON rejected: " + error);
        }

        /// <summary>
        /// 엄격한 JSON 역직렬화 (`RD-19` §9·§10).
        /// 실패 시 <paramref name="dto"/>는 null이며, 기본값 보정이나 레거시 자동 변환을 수행하지 않는다.
        /// </summary>
        public static bool TryFromJson(string json, out OfficialRunSaveDTO dto, out string error)
        {
            dto = null;
            if (json == null)
            {
                error = "null text";
                return false;
            }

            object parsed;
            try { parsed = Json.ParseExactIntegers(json); }
            catch (FormatException ex)
            {
                error = "corrupted json: " + ex.Message;
                return false;
            }

            if (!(parsed is Dictionary<string, object> root))
            {
                error = "root is not a JSON object";
                return false;
            }
            if (!ExactFields(root, RootFields, "root", out error)) return false;

            if (!ReadInt(root, "SaveVersion", "root", out int saveVersion, out error)) return false;
            if (saveVersion != CurrentVersion)
            {
                error = $"unsupported SaveVersion {saveVersion} (expected {CurrentVersion})";
                return false;
            }

            if (!ReadRequiredStr(root, "ContentFingerprint", "root", out string contentFingerprint, out error)) return false;
            if (!OfficialContentFingerprint.IsWellFormed(contentFingerprint))
            {
                error = "root.ContentFingerprint must be 64 lowercase hex characters";
                return false;
            }

            if (!ReadRequiredStr(root, "RunId", "root", out string runId, out error)
                || !ReadRequiredStr(root, "StartClass", "root", out string startClass, out error)
                || !ReadRequiredStr(root, "DifficultyId", "root", out string difficultyId, out error)
                || !ReadEnum(root, "Phase", "root", out OfficialRunSavePhase phase, out error)
                || !ReadEnum(root, "Outcome", "root", out RunOutcome outcome, out error)
                || !ReadBool(root, "TutorialEnabled", "root", out bool tutorialEnabled, out error)
                || !ReadBool(root, "TutorialCompleted", "root", out bool tutorialCompleted, out error)
                || !ReadLong(root, "RngSeed", "root", out long rngSeed, out error)
                || !ReadInt(root, "Floor", "root", out int floor, out error)
                || !ReadInt(root, "StageIndex", "root", out int stageIndex, out error)
                || !ReadInt(root, "CurrentHp", "root", out int currentHp, out error)
                || !ReadInt(root, "MaxHp", "root", out int maxHp, out error)
                || !ReadInt(root, "BaseMaxHp", "root", out int baseMaxHp, out error)
                || !ReadInt(root, "PermanentMaxHpDelta", "root", out int permMaxHpDelta, out error)
                || !ReadBool(root, "MaxHpBaselineInitialized", "root", out bool maxHpBaseInit, out error)
                || !ReadInt(root, "LastComputedMaxHp", "root", out int lastComputedMaxHp, out error)
                || !ReadInt(root, "Gold", "root", out int gold, out error)
                || !ReadInt(root, "StartCrystal", "root", out int startCrystal, out error)
                || !ReadStrList(root, "UnlockedRelicsAtStart", "root", out var unlockedRelics, out error)
                || !ReadMap(root["Map"], out var mapDto, out error)
                || !ReadInt(root, "NextCardInstanceId", "root", out int nextCardId, out error)
                || !ReadDeck(root["Deck"], out var deckList, out error)
                || !ReadStrList(root, "Relics", "root", out var relics, out error)
                || !ReadRelicRecords(root["OwnedRelicRecords"], out var relicRecords, out error)
                || !ReadInt(root, "NextRelicAcquisitionOrder", "root", out int nextRelicOrder, out error)
                || !ReadStrList(root, "AppliedRelicGrantKeys", "root", out var relicGrantKeys, out error)
                || !ReadBoolDict(root, "RelicUsedThisRun", "root", out var relicUsed, out error)
                || !ReadIntDict(root, "RelicCounters", "root", out var relicCounters, out error)
                || !ReadNodeBuffs(root["NodeBuffs"], out var nodeBuffs, out error)
                || !ReadInt(root, "NextNodeBuffAcquisitionOrder", "root", out int nextNodeBuffOrder, out error)
                || !ReadFloorDebuffs(root["FloorDebuffs"], out var floorDebuffs, out error)
                || !ReadInt(root, "NextFloorDebuffSequence", "root", out int nextFloorDebuffSeq, out error)
                || !ReadStrList(root, "AppliedFloorDebuffSettlementKeys", "root", out var cid1Keys, out error)
                || !ReadTempMaxHpMods(root["TemporaryMaxHpModifiers"], out var tempMods, out error)
                || !ReadStrList(root, "RetiredTemporaryMaxHpModifierIds", "root", out var retiredMods, out error)
                || !ReadConfirmedNodeEffects(root["ConfirmedNodeEffects"], out var confirmedEffects, out error)
                || !ReadStrList(root, "CompletedNodeKeys", "root", out var completedNodeKeys, out error)
                || !ReadStrList(root, "CompletedNodeProgressionKeys", "root", out var completedProgKeys, out error)
                || !ReadStrList(root, "CompletedFloorTransitionKeys", "root", out var completedFloorTransKeys, out error)
                || !ReadStrList(root, "CompletedFloorHealKeys", "root", out var completedFloorHealKeys, out error)
                || !ReadStrList(root, "ConsumedRestNodeIds", "root", out var consumedRestNodes, out error)
                || !ReadStrList(root, "ConfirmedRestCauseKeys", "root", out var confirmedRestKeys, out error)
                || !ReadStrList(root, "ConfirmedBattleRewardKeys", "root", out var confirmedRewardKeys, out error)
                || !ReadStrList(root, "ConfirmedBattleExecutionKeys", "root", out var confirmedBattleExecKeys, out error)
                || !ReadStrList(root, "ConfirmedShopTransactionKeys", "root", out var confirmedShopTxKeys, out error)
                || !ReadStrList(root, "ShopRemovalUsedNodes", "root", out var shopRemovalNodes, out error)
                || !ReadStrList(root, "PendingForcedBattleNodeKeys", "root", out var pendingForcedKeys, out error)
                || !ReadNullableStr(root, "TopRewardClaimKey", "root", out string topKey, out error)
                || !ReadNullableStr(root, "ClaimedTopCardId", "root", out string topCardId, out error)
                || !ReadNullableInt(root, "ClaimedTopCardInstanceId", "root", out int? topCardInst, out error)
                || !ReadNullableStr(root, "EmptyDeckDefeatCauseKey", "root", out string emptyDeckKey, out error)
                || !ReadNullableStr(root, "ShopSealUsedNodeId", "root", out string shopSealNode, out error)
                || !ReadInt(root, "NextRunEffectEventSequence", "root", out int nextEffectEventSeq, out error)
                || !ReadIdRegistry(root["IdRegistry"], out var idRegistry, out error)
                || !ReadFixedBattleRewards(root["FixedBattleRewards"], out var fixedRewards, out error)
                || !ReadShopVisits(root["ShopVisits"], out var shopVisits, out error)
                || !ReadRestSessions(root["RestSessions"], out var restSessions, out error)
                || !ReadInt(root, "NextEventGeneration", "root", out int nextEventGen, out error)
                || !ReadEventSessions(root["EventSessions"], out var eventSessions, out error)
                || !ReadRngState(root["RngState"], out var rngSnapshot, out error)
                || !ReadStatistics(root["Statistics"], out var statsDto, out error)
                || !ReadSettlement(root["Settlement"], out var settlementDto, out error))
            {
                return false;
            }

            if (rngSnapshot.RunSeed != rngSeed)
            {
                error = $"RngState.RunSeed {rngSnapshot.RunSeed} does not match RngSeed {rngSeed}";
                return false;
            }

            dto = new OfficialRunSaveDTO
            {
                SaveVersion = saveVersion,
                ContentFingerprint = contentFingerprint,
                RunId = runId,
                StartClass = startClass,
                DifficultyId = difficultyId,
                Phase = phase,
                Outcome = outcome,
                TutorialEnabled = tutorialEnabled,
                TutorialCompleted = tutorialCompleted,
                RngSeed = rngSeed,
                Floor = floor,
                StageIndex = stageIndex,
                CurrentHp = currentHp,
                MaxHp = maxHp,
                BaseMaxHp = baseMaxHp,
                PermanentMaxHpDelta = permMaxHpDelta,
                MaxHpBaselineInitialized = maxHpBaseInit,
                LastComputedMaxHp = lastComputedMaxHp,
                Gold = gold,
                StartCrystal = startCrystal,
                UnlockedRelicsAtStart = unlockedRelics,
                Map = mapDto,
                NextCardInstanceId = nextCardId,
                Deck = deckList,
                Relics = relics,
                OwnedRelicRecords = relicRecords,
                NextRelicAcquisitionOrder = nextRelicOrder,
                AppliedRelicGrantKeys = relicGrantKeys,
                RelicUsedThisRun = relicUsed,
                RelicCounters = relicCounters,
                NodeBuffs = nodeBuffs,
                NextNodeBuffAcquisitionOrder = nextNodeBuffOrder,
                FloorDebuffs = floorDebuffs,
                NextFloorDebuffSequence = nextFloorDebuffSeq,
                AppliedFloorDebuffSettlementKeys = cid1Keys,
                TemporaryMaxHpModifiers = tempMods,
                RetiredTemporaryMaxHpModifierIds = retiredMods,
                ConfirmedNodeEffects = confirmedEffects,
                CompletedNodeKeys = completedNodeKeys,
                CompletedNodeProgressionKeys = completedProgKeys,
                CompletedFloorTransitionKeys = completedFloorTransKeys,
                CompletedFloorHealKeys = completedFloorHealKeys,
                ConsumedRestNodeIds = consumedRestNodes,
                ConfirmedRestCauseKeys = confirmedRestKeys,
                ConfirmedBattleRewardKeys = confirmedRewardKeys,
                ConfirmedBattleExecutionKeys = confirmedBattleExecKeys,
                ConfirmedShopTransactionKeys = confirmedShopTxKeys,
                ShopRemovalUsedNodes = shopRemovalNodes,
                PendingForcedBattleNodeKeys = pendingForcedKeys,
                TopRewardClaimKey = topKey,
                ClaimedTopCardId = topCardId,
                ClaimedTopCardInstanceId = topCardInst,
                EmptyDeckDefeatCauseKey = emptyDeckKey,
                ShopSealUsedNodeId = shopSealNode,
                NextRunEffectEventSequence = nextEffectEventSeq,
                IdRegistry = idRegistry,
                FixedBattleRewards = fixedRewards,
                ShopVisits = shopVisits,
                RestSessions = restSessions,
                NextEventGeneration = nextEventGen,
                EventSessions = eventSessions,
                RngState = rngSnapshot,
                Statistics = statsDto,
                Settlement = settlementDto
            };
            error = null;
            return true;
        }

        // --- Validation helpers ---

        private static bool IsValidOfficialNodeId(string nodeId)
        {
            if (string.IsNullOrEmpty(nodeId) || nodeId.Length != 5) return false;
            if (nodeId[0] != 'F' || nodeId[2] != '-' || nodeId[3] != 'N') return false;
            int floor = nodeId[1] - '0';
            int node = nodeId[4] - '0';
            return floor >= 1 && floor <= RunMapLayout.FloorCount && node >= 1 && node <= RunMap.NodesPerFloor;
        }

        private static void ValidateStringSet(
            List<string> list,
            string fieldName,
            List<string> err,
            Func<string, bool> elementCheck = null,
            string elementError = null)
        {
            if (list == null)
            {
                err.Add($"{fieldName} is required");
                return;
            }
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < list.Count; i++)
            {
                string v = list[i];
                if (string.IsNullOrWhiteSpace(v))
                {
                    err.Add($"{fieldName}[{i}] is null or whitespace");
                    continue;
                }
                if (!seen.Add(v))
                    err.Add($"{fieldName}[{i}] duplicate entry '{v}'");
                if (elementCheck != null && !elementCheck(v))
                    err.Add($"{fieldName}[{i}] {elementError}: '{v}'");
            }
        }

        private static void ValidateRelicDict<T>(Dictionary<string, T> dict, string fieldName, OfficialProductCatalog official, List<string> err)
        {
            if (dict == null)
            {
                err.Add($"{fieldName} is required");
                return;
            }
            foreach (var kv in dict)
            {
                if (string.IsNullOrWhiteSpace(kv.Key) || !official.Relics.TryGet(kv.Key, out _))
                    err.Add($"{fieldName} unknown relic key '{kv.Key ?? "null"}'");
            }
        }

        private static void ValidateFixedBattleRewards(
            OfficialRunSaveDTO dto,
            OfficialProductCatalog official,
            HashSet<string> officialCardSet,
            List<string> err)
        {
            if (dto.FixedBattleRewards == null) { err.Add("FixedBattleRewards is required"); return; }
            var keys = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < dto.FixedBattleRewards.Count; i++)
            {
                var r = dto.FixedBattleRewards[i];
                if (r == null) { err.Add($"FixedBattleRewards[{i}] is null"); continue; }
                if (string.IsNullOrWhiteSpace(r.RewardKey) || !keys.Add(r.RewardKey))
                    err.Add($"FixedBattleRewards[{i}] invalid or duplicate RewardKey");
                if (r.Floor < 1 || r.Floor > RunMapLayout.FloorCount)
                    err.Add($"FixedBattleRewards[{i}].Floor {r.Floor} out of range");
                if (!IsValidOfficialNodeId(r.NodeId))
                    err.Add($"FixedBattleRewards[{i}].NodeId invalid");
                if (!Enum.IsDefined(typeof(BattleRewardKind), r.Kind))
                    err.Add($"FixedBattleRewards[{i}].Kind invalid");
                if (r.Gold < 0 || r.VictoryHealRequested < 0)
                    err.Add($"FixedBattleRewards[{i}] negative Gold or VictoryHealRequested");
                if (r.CardChoices == null)
                    err.Add($"FixedBattleRewards[{i}].CardChoices is required");
                else
                {
                    foreach (var cid in r.CardChoices)
                        if (string.IsNullOrWhiteSpace(cid) || !officialCardSet.Contains(cid))
                            err.Add($"FixedBattleRewards[{i}] unknown card choice '{cid ?? "null"}'");
                }
                if (!string.IsNullOrEmpty(r.RelicOfferId) && !official.Relics.TryGet(r.RelicOfferId, out _))
                    err.Add($"FixedBattleRewards[{i}] unknown RelicOfferId '{r.RelicOfferId}'");
                if (!Enum.IsDefined(typeof(RelicAcquireStatus), r.RelicOfferStatus))
                    err.Add($"FixedBattleRewards[{i}].RelicOfferStatus invalid");
                if (r.RelicChannel.HasValue && !Enum.IsDefined(typeof(RelicAcquireChannel), r.RelicChannel.Value))
                    err.Add($"FixedBattleRewards[{i}].RelicChannel invalid");
                if (!string.IsNullOrEmpty(r.ClaimedCardId) && !officialCardSet.Contains(r.ClaimedCardId))
                    err.Add($"FixedBattleRewards[{i}] unknown ClaimedCardId '{r.ClaimedCardId}'");
                if (r.ClaimedCardInstanceId.HasValue && (r.ClaimedCardInstanceId.Value < 1 || r.ClaimedCardInstanceId.Value >= dto.NextCardInstanceId))
                    err.Add($"FixedBattleRewards[{i}].ClaimedCardInstanceId out of range");
                bool anyHeal = r.VictoryHealAppliedRequested.HasValue || r.VictoryHealAppliedActual.HasValue || r.VictoryHealAppliedOverheal.HasValue;
                if (anyHeal && (!r.VictoryHealAppliedRequested.HasValue || !r.VictoryHealAppliedActual.HasValue || !r.VictoryHealAppliedOverheal.HasValue))
                    err.Add($"FixedBattleRewards[{i}] partial VictoryHealApplied fields");
            }
        }

        private static void ValidateShopVisits(
            OfficialRunSaveDTO dto,
            OfficialProductCatalog official,
            HashSet<string> officialCardSet,
            HashSet<string> nodeBuffSet,
            List<string> err)
        {
            if (dto.ShopVisits == null) { err.Add("ShopVisits is required"); return; }
            var visitIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < dto.ShopVisits.Count; i++)
            {
                var v = dto.ShopVisits[i];
                if (v == null) { err.Add($"ShopVisits[{i}] is null"); continue; }
                if (string.IsNullOrWhiteSpace(v.VisitId) || !visitIds.Add(v.VisitId))
                    err.Add($"ShopVisits[{i}] invalid or duplicate VisitId");
                if (v.Floor < 1 || v.Floor > RunMapLayout.FloorCount)
                    err.Add($"ShopVisits[{i}].Floor out of range");
                if (!IsValidOfficialNodeId(v.NodeId))
                    err.Add($"ShopVisits[{i}].NodeId invalid");
                // 상점 방문은 세대 0으로 열린다 (OfficialShopFlow.TryEnterOrGetVisit). 갱신마다 1씩 오른다.
                if (v.Generation < 0 || v.Generation > MaxNextCounter || v.RefreshCount < 0 || v.RefreshCount > v.Generation
                    || v.NextBuffDurationSalt < 0 || v.NextConfirmationGeneration < 1 || v.NextConfirmationGeneration > MaxNextCounter)
                    err.Add($"ShopVisits[{i}] invalid counters");
                if (!Enum.IsDefined(typeof(RelicAcquireStatus), v.RelicSlotStatus))
                    err.Add($"ShopVisits[{i}].RelicSlotStatus invalid");
                if (v.Offers == null)
                    err.Add($"ShopVisits[{i}].Offers is required");
                else
                {
                    var offerIds = new HashSet<string>(StringComparer.Ordinal);
                    for (int j = 0; j < v.Offers.Count; j++)
                    {
                        var o = v.Offers[j];
                        if (o == null) { err.Add($"ShopVisits[{i}].Offers[{j}] is null"); continue; }
                        if (string.IsNullOrWhiteSpace(o.OfferId) || !offerIds.Add(o.OfferId))
                            err.Add($"ShopVisits[{i}].Offers[{j}] invalid or duplicate OfferId");
                        if (o.Generation < 0 || o.Generation > v.Generation || o.Slot < 0 || o.Price < 0)
                            err.Add($"ShopVisits[{i}].Offers[{j}] invalid slot/price/generation");
                        if (!Enum.IsDefined(typeof(OfficialShopItemKind), o.Kind))
                            err.Add($"ShopVisits[{i}].Offers[{j}] invalid Kind");
                        else
                        {
                            bool okDef = o.Kind == OfficialShopItemKind.Card ? officialCardSet.Contains(o.DefinitionId ?? "")
                                : o.Kind == OfficialShopItemKind.Relic ? official.Relics.TryGet(o.DefinitionId, out _)
                                : nodeBuffSet.Contains(o.DefinitionId ?? "");
                            if (!okDef)
                                err.Add($"ShopVisits[{i}].Offers[{j}] unknown {o.Kind} definition '{o.DefinitionId ?? "null"}'");
                        }
                    }
                }
                ValidateStringSet(v.PurchasedDefinitionIds, $"ShopVisits[{i}].PurchasedDefinitionIds", err);
            }
        }

        private static void ValidateRestSessions(OfficialRunSaveDTO dto, HashSet<string> nodeBuffSet, List<string> err)
        {
            if (dto.RestSessions == null) { err.Add("RestSessions is required"); return; }
            var sessionIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < dto.RestSessions.Count; i++)
            {
                var s = dto.RestSessions[i];
                if (s == null) { err.Add($"RestSessions[{i}] is null"); continue; }
                if (string.IsNullOrWhiteSpace(s.SessionId) || !sessionIds.Add(s.SessionId))
                    err.Add($"RestSessions[{i}] invalid or duplicate SessionId");
                if (s.Floor < 1 || s.Floor > RunMapLayout.FloorCount)
                    err.Add($"RestSessions[{i}].Floor out of range");
                if (!IsValidOfficialNodeId(s.NodeId))
                    err.Add($"RestSessions[{i}].NodeId invalid");
                ValidateStringSet(s.BuffCandidateIds, $"RestSessions[{i}].BuffCandidateIds", err, id => nodeBuffSet.Contains(id), "unknown node buff");
                if (!Enum.IsDefined(typeof(OfficialRestChoiceKind), s.ConsumedChoice))
                    err.Add($"RestSessions[{i}].ConsumedChoice invalid");
            }
        }

        private static void ValidateEventSessions(
            OfficialRunSaveDTO dto,
            OfficialProductCatalog official,
            HashSet<string> officialCardSet,
            HashSet<string> nodeBuffSet,
            HashSet<string> encounterIdSet,
            List<string> err)
        {
            if (dto.EventSessions == null) { err.Add("EventSessions is required"); return; }
            var nodeIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < dto.EventSessions.Count; i++)
            {
                var s = dto.EventSessions[i];
                if (s == null) { err.Add($"EventSessions[{i}] is null"); continue; }
                if (!IsValidOfficialNodeId(s.NodeId) || !nodeIds.Add(s.NodeId))
                    err.Add($"EventSessions[{i}] invalid or duplicate NodeId");
                if (string.IsNullOrWhiteSpace(s.EventId) || !official.Events.ContainsKey(s.EventId))
                    err.Add($"EventSessions[{i}] unknown EventId '{s.EventId ?? "null"}'");
                if (s.Generation < 1)
                    err.Add($"EventSessions[{i}].Generation must be >= 1");
                ValidateCardListAllowEmpty(s.Option1Cards, $"EventSessions[{i}].Option1Cards", officialCardSet, err);
                ValidateCardListAllowEmpty(s.Option2Cards, $"EventSessions[{i}].Option2Cards", officialCardSet, err);
                ValidateCardListAllowEmpty(s.VictoryCards, $"EventSessions[{i}].VictoryCards", officialCardSet, err);
                if (!string.IsNullOrEmpty(s.DevilRelic) && !official.Relics.TryGet(s.DevilRelic, out _))
                    err.Add($"EventSessions[{i}] unknown DevilRelic '{s.DevilRelic}'");
                if (!string.IsNullOrEmpty(s.ChestRelic) && !official.Relics.TryGet(s.ChestRelic, out _))
                    err.Add($"EventSessions[{i}] unknown ChestRelic '{s.ChestRelic}'");
                if (!string.IsNullOrEmpty(s.AltarBuff1) && !nodeBuffSet.Contains(s.AltarBuff1))
                    err.Add($"EventSessions[{i}] unknown AltarBuff1 '{s.AltarBuff1}'");
                if (!string.IsNullOrEmpty(s.AltarBuff2) && !nodeBuffSet.Contains(s.AltarBuff2))
                    err.Add($"EventSessions[{i}] unknown AltarBuff2 '{s.AltarBuff2}'");
                if (!string.IsNullOrEmpty(s.EncounterId) && !encounterIdSet.Contains(s.EncounterId))
                    err.Add($"EventSessions[{i}] unknown EncounterId '{s.EncounterId}'");
            }
        }

        private static void ValidateCardListAllowEmpty(List<string> cards, string fieldName, HashSet<string> officialCardSet, List<string> err)
        {
            if (cards == null) { err.Add($"{fieldName} is required"); return; }
            for (int i = 0; i < cards.Count; i++)
            {
                if (string.IsNullOrWhiteSpace(cards[i]) || !officialCardSet.Contains(cards[i]))
                    err.Add($"{fieldName}[{i}] unknown card '{cards[i] ?? "null"}'");
            }
        }

        // --- JSON Serialization helpers ---

        private static Dictionary<string, T> SortedDict<T>(Dictionary<string, T> source)
        {
            var dict = new Dictionary<string, T>(StringComparer.Ordinal);
            if (source == null) return dict;
            foreach (var k in source.Keys.OrderBy(x => x, StringComparer.Ordinal))
                dict[k] = source[k];
            return dict;
        }

        private static void WriteProp(StringBuilder sb, string name, bool first)
        {
            if (!first) sb.Append(',');
            WriteJsonString(sb, name);
            sb.Append(':');
        }

        private static void WriteInt(StringBuilder sb, string name, int value, bool first = false)
        {
            WriteProp(sb, name, first);
            sb.Append(value.ToString(CultureInfo.InvariantCulture));
        }

        private static void WriteNullableInt(StringBuilder sb, string name, int? value, bool first = false)
        {
            WriteProp(sb, name, first);
            if (value.HasValue) sb.Append(value.Value.ToString(CultureInfo.InvariantCulture));
            else sb.Append("null");
        }

        private static void WriteLong(StringBuilder sb, string name, long value, bool first = false)
        {
            WriteProp(sb, name, first);
            sb.Append(value.ToString(CultureInfo.InvariantCulture));
        }

        private static void WriteBool(StringBuilder sb, string name, bool value, bool first = false)
        {
            WriteProp(sb, name, first);
            sb.Append(value ? "true" : "false");
        }

        private static void WriteStr(StringBuilder sb, string name, string value, bool first = false)
        {
            WriteProp(sb, name, first);
            if (value == null) sb.Append("null");
            else WriteJsonString(sb, value);
        }

        private static void WriteStrList(StringBuilder sb, string name, List<string> values, bool first = false)
        {
            WriteProp(sb, name, first);
            sb.Append('[');
            if (values != null)
            {
                for (int i = 0; i < values.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    if (values[i] == null) sb.Append("null");
                    else WriteJsonString(sb, values[i]);
                }
            }
            sb.Append(']');
        }

        private static void WriteIntList(StringBuilder sb, string name, List<int> values, bool first = false)
        {
            WriteProp(sb, name, first);
            sb.Append('[');
            if (values != null)
            {
                for (int i = 0; i < values.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append(values[i].ToString(CultureInfo.InvariantCulture));
                }
            }
            sb.Append(']');
        }

        private static void WriteStrDict(StringBuilder sb, string name, Dictionary<string, string> dict, bool first = false)
        {
            WriteProp(sb, name, first);
            sb.Append('{');
            if (dict != null)
            {
                bool f = true;
                foreach (var k in dict.Keys.OrderBy(x => x, StringComparer.Ordinal))
                {
                    WriteStr(sb, k, dict[k], first: f);
                    f = false;
                }
            }
            sb.Append('}');
        }

        private static void WriteBoolDict(StringBuilder sb, string name, Dictionary<string, bool> dict, bool first = false)
        {
            WriteProp(sb, name, first);
            sb.Append('{');
            if (dict != null)
            {
                bool f = true;
                foreach (var k in dict.Keys.OrderBy(x => x, StringComparer.Ordinal))
                {
                    WriteBool(sb, k, dict[k], first: f);
                    f = false;
                }
            }
            sb.Append('}');
        }

        private static void WriteIntDict(StringBuilder sb, string name, Dictionary<string, int> dict, bool first = false)
        {
            WriteProp(sb, name, first);
            sb.Append('{');
            if (dict != null)
            {
                bool f = true;
                foreach (var k in dict.Keys.OrderBy(x => x, StringComparer.Ordinal))
                {
                    WriteInt(sb, k, dict[k], first: f);
                    f = false;
                }
            }
            sb.Append('}');
        }

        private static void WriteArray<T>(StringBuilder sb, string name, List<T> items, Action<StringBuilder, T> writeItem, bool first = false)
        {
            WriteProp(sb, name, first);
            sb.Append('[');
            if (items != null)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    writeItem(sb, items[i]);
                }
            }
            sb.Append(']');
        }

        private static void WriteJsonString(StringBuilder sb, string s)
        {
            sb.Append('"');
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < ' ')
                            sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else
                            sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        // --- JSON Deserialization helpers ---

        private static bool ExactFields(Dictionary<string, object> o, string[] fields, string where, out string error)
        {
            foreach (var f in fields)
            {
                if (!o.ContainsKey(f))
                {
                    error = $"{where} is missing required field '{f}'";
                    return false;
                }
            }
            if (o.Count != fields.Length)
            {
                foreach (var k in o.Keys)
                {
                    if (Array.IndexOf(fields, k) < 0)
                    {
                        error = $"{where} contains unknown or forbidden field '{k}'";
                        return false;
                    }
                }
            }
            error = null;
            return true;
        }

        private static bool ReadInt(Dictionary<string, object> o, string field, string where, out int value, out string error)
        {
            if (!(o[field] is long l) || l < int.MinValue || l > int.MaxValue)
            {
                value = 0;
                error = $"{where}.{field} must be an Int32";
                return false;
            }
            value = (int)l;
            error = null;
            return true;
        }

        private static bool ReadNullableInt(Dictionary<string, object> o, string field, string where, out int? value, out string error)
        {
            if (o[field] == null) { value = null; error = null; return true; }
            if (!(o[field] is long l) || l < int.MinValue || l > int.MaxValue)
            {
                value = null;
                error = $"{where}.{field} must be null or Int32";
                return false;
            }
            value = (int)l;
            error = null;
            return true;
        }

        private static bool ReadLong(Dictionary<string, object> o, string field, string where, out long value, out string error)
        {
            if (!(o[field] is long l))
            {
                value = 0;
                error = $"{where}.{field} must be an Int64";
                return false;
            }
            value = l;
            error = null;
            return true;
        }

        private static bool ReadBool(Dictionary<string, object> o, string field, string where, out bool value, out string error)
        {
            if (!(o[field] is bool b))
            {
                value = false;
                error = $"{where}.{field} must be a boolean";
                return false;
            }
            value = b;
            error = null;
            return true;
        }

        private static bool ReadRequiredStr(Dictionary<string, object> o, string field, string where, out string value, out string error)
        {
            if (!(o[field] is string s) || string.IsNullOrWhiteSpace(s))
            {
                value = null;
                error = $"{where}.{field} must be a non-empty string";
                return false;
            }
            value = s;
            error = null;
            return true;
        }

        private static bool ReadNullableStr(Dictionary<string, object> o, string field, string where, out string value, out string error)
        {
            if (o[field] == null) { value = null; error = null; return true; }
            if (!(o[field] is string s))
            {
                value = null;
                error = $"{where}.{field} must be null or string";
                return false;
            }
            value = s;
            error = null;
            return true;
        }

        private static bool ReadEnum<TEnum>(Dictionary<string, object> o, string field, string where, out TEnum value, out string error)
            where TEnum : struct
        {
            if (o[field] is string s)
            {
                foreach (TEnum candidate in Enum.GetValues(typeof(TEnum)))
                {
                    if (string.Equals(candidate.ToString(), s, StringComparison.Ordinal))
                    {
                        value = candidate;
                        error = null;
                        return true;
                    }
                }
            }
            value = default;
            error = $"{where}.{field} is not a valid {typeof(TEnum).Name}";
            return false;
        }

        private static bool ReadNullableEnum<TEnum>(Dictionary<string, object> o, string field, string where, out TEnum? value, out string error)
            where TEnum : struct
        {
            if (o[field] == null) { value = null; error = null; return true; }
            if (!ReadEnum(o, field, where, out TEnum parsed, out error)) { value = null; return false; }
            value = parsed;
            return true;
        }

        private static bool ReadStrList(Dictionary<string, object> o, string field, string where, out List<string> list, out string error)
        {
            list = null;
            if (!(o[field] is List<object> arr))
            {
                error = $"{where}.{field} must be a string array";
                return false;
            }
            var res = new List<string>(arr.Count);
            for (int i = 0; i < arr.Count; i++)
            {
                if (!(arr[i] is string s))
                {
                    error = $"{where}.{field}[{i}] must be a string";
                    return false;
                }
                res.Add(s);
            }
            list = res;
            error = null;
            return true;
        }

        private static bool ReadIntList(Dictionary<string, object> o, string field, string where, out List<int> list, out string error)
        {
            list = null;
            if (!(o[field] is List<object> arr))
            {
                error = $"{where}.{field} must be an integer array";
                return false;
            }
            var res = new List<int>(arr.Count);
            for (int i = 0; i < arr.Count; i++)
            {
                if (!(arr[i] is long l) || l < int.MinValue || l > int.MaxValue)
                {
                    error = $"{where}.{field}[{i}] must be an Int32";
                    return false;
                }
                res.Add((int)l);
            }
            list = res;
            error = null;
            return true;
        }

        private static bool ReadStrDict(Dictionary<string, object> o, string field, string where, out Dictionary<string, string> dict, out string error)
        {
            dict = null;
            if (!(o[field] is Dictionary<string, object> raw))
            {
                error = $"{where}.{field} must be an object";
                return false;
            }
            var res = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var kv in raw)
            {
                if (!(kv.Value is string s))
                {
                    error = $"{where}.{field}.{kv.Key} must be a string";
                    return false;
                }
                res[kv.Key] = s;
            }
            dict = res;
            error = null;
            return true;
        }

        private static bool ReadBoolDict(Dictionary<string, object> o, string field, string where, out Dictionary<string, bool> dict, out string error)
        {
            dict = null;
            if (!(o[field] is Dictionary<string, object> raw))
            {
                error = $"{where}.{field} must be an object";
                return false;
            }
            var res = new Dictionary<string, bool>(StringComparer.Ordinal);
            foreach (var kv in raw)
            {
                if (!(kv.Value is bool b))
                {
                    error = $"{where}.{field}.{kv.Key} must be a boolean";
                    return false;
                }
                res[kv.Key] = b;
            }
            dict = res;
            error = null;
            return true;
        }

        private static bool ReadIntDict(Dictionary<string, object> o, string field, string where, out Dictionary<string, int> dict, out string error)
        {
            dict = null;
            if (!(o[field] is Dictionary<string, object> raw))
            {
                error = $"{where}.{field} must be an object";
                return false;
            }
            var res = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var kv in raw)
            {
                if (!(kv.Value is long l) || l < int.MinValue || l > int.MaxValue)
                {
                    error = $"{where}.{field}.{kv.Key} must be an Int32";
                    return false;
                }
                res[kv.Key] = (int)l;
            }
            dict = res;
            error = null;
            return true;
        }

        private static bool ReadMap(object raw, out OfficialRunMapDTO map, out string error)
        {
            map = null;
            if (!(raw is Dictionary<string, object> o)) { error = "Map must be an object"; return false; }
            if (!ExactFields(o, MapFields, "Map", out error)) return false;
            if (!ReadInt(o, "RuleVersion", "Map", out int ruleVersion, out error)
                || !ReadIntList(o, "MidRestPositions", "Map", out var midRests, out error)
                || !ReadRequiredStr(o, "CurrentNodeId", "Map", out string currentNodeId, out error)
                || !ReadStrList(o, "VisitedNodeIds", "Map", out var visited, out error)
                || !ReadStrDict(o, "NodeEventIds", "Map", out var nodeEvents, out error))
                return false;
            map = new OfficialRunMapDTO
            {
                RuleVersion = ruleVersion,
                MidRestPositions = midRests,
                CurrentNodeId = currentNodeId,
                VisitedNodeIds = visited,
                NodeEventIds = nodeEvents
            };
            return true;
        }

        private static bool ReadDeck(object raw, out List<OfficialRunCardDTO> list, out string error)
        {
            list = null;
            if (!(raw is List<object> arr)) { error = "Deck must be an array"; return false; }
            var res = new List<OfficialRunCardDTO>(arr.Count);
            for (int i = 0; i < arr.Count; i++)
            {
                string w = $"Deck[{i}]";
                if (!(arr[i] is Dictionary<string, object> o)) { error = w + " must be an object"; return false; }
                if (!ExactFields(o, CardFields, w, out error)) return false;
                if (!ReadInt(o, "InstanceId", w, out int instId, out error)
                    || !ReadRequiredStr(o, "CardId", w, out string cardId, out error)
                    || !ReadBool(o, "FromFusion", w, out bool fromFusion, out error))
                    return false;
                res.Add(new OfficialRunCardDTO { InstanceId = instId, CardId = cardId, FromFusion = fromFusion });
            }
            list = res;
            error = null;
            return true;
        }

        private static bool ReadRelicRecords(object raw, out List<OfficialRunRelicRecordDTO> list, out string error)
        {
            list = null;
            if (!(raw is List<object> arr)) { error = "OwnedRelicRecords must be an array"; return false; }
            var res = new List<OfficialRunRelicRecordDTO>(arr.Count);
            for (int i = 0; i < arr.Count; i++)
            {
                string w = $"OwnedRelicRecords[{i}]";
                if (!(arr[i] is Dictionary<string, object> o)) { error = w + " must be an object"; return false; }
                if (!ExactFields(o, RelicRecordFields, w, out error)) return false;
                if (!ReadInt(o, "InstanceSequence", w, out int seq, out error)
                    || !ReadRequiredStr(o, "RelicId", w, out string relicId, out error)
                    || !ReadEnum(o, "Source", w, out RelicAcquireChannel source, out error)
                    || !ReadNullableStr(o, "GrantKey", w, out string grantKey, out error)
                    || !ReadInt(o, "AcquisitionOrder", w, out int order, out error)
                    || !ReadInt(o, "AcquiredFloor", w, out int floor, out error)
                    || !ReadRequiredStr(o, "AcquiredNodeId", w, out string nodeId, out error))
                    return false;
                res.Add(new OfficialRunRelicRecordDTO
                {
                    InstanceSequence = seq,
                    RelicId = relicId,
                    Source = source,
                    GrantKey = grantKey,
                    AcquisitionOrder = order,
                    AcquiredFloor = floor,
                    AcquiredNodeId = nodeId
                });
            }
            list = res;
            error = null;
            return true;
        }

        private static bool ReadNodeBuffs(object raw, out List<OfficialRunNodeBuffDTO> list, out string error)
        {
            list = null;
            if (!(raw is List<object> arr)) { error = "NodeBuffs must be an array"; return false; }
            var res = new List<OfficialRunNodeBuffDTO>(arr.Count);
            for (int i = 0; i < arr.Count; i++)
            {
                string w = $"NodeBuffs[{i}]";
                if (!(arr[i] is Dictionary<string, object> o)) { error = w + " must be an object"; return false; }
                if (!ExactFields(o, NodeBuffFields, w, out error)) return false;
                if (!ReadInt(o, "InstanceSequence", w, out int seq, out error)
                    || !ReadRequiredStr(o, "DefinitionId", w, out string defId, out error)
                    || !ReadEnum(o, "EffectKind", w, out NodeBuffEffectKind kind, out error)
                    || !ReadInt(o, "Value", w, out int val, out error)
                    || !ReadInt(o, "RemainingNodes", w, out int rem, out error)
                    || !ReadRequiredStr(o, "AcquiredNodeId", w, out string nodeId, out error)
                    || !ReadInt(o, "AcquiredFloor", w, out int floor, out error)
                    || !ReadInt(o, "AcquisitionOrder", w, out int order, out error))
                    return false;
                res.Add(new OfficialRunNodeBuffDTO
                {
                    InstanceSequence = seq,
                    DefinitionId = defId,
                    EffectKind = kind,
                    Value = val,
                    RemainingNodes = rem,
                    AcquiredNodeId = nodeId,
                    AcquiredFloor = floor,
                    AcquisitionOrder = order
                });
            }
            list = res;
            error = null;
            return true;
        }

        private static bool ReadFloorDebuffs(object raw, out List<OfficialRunFloorDebuffDTO> list, out string error)
        {
            list = null;
            if (!(raw is List<object> arr)) { error = "FloorDebuffs must be an array"; return false; }
            var res = new List<OfficialRunFloorDebuffDTO>(arr.Count);
            for (int i = 0; i < arr.Count; i++)
            {
                string w = $"FloorDebuffs[{i}]";
                if (!(arr[i] is Dictionary<string, object> o)) { error = w + " must be an object"; return false; }
                if (!ExactFields(o, FloorDebuffFields, w, out error)) return false;
                if (!ReadInt(o, "InstanceSequence", w, out int seq, out error)
                    || !ReadRequiredStr(o, "DefinitionId", w, out string defId, out error)
                    || !ReadInt(o, "Floor", w, out int floor, out error)
                    || !ReadEnum(o, "SourceKind", w, out FloorDebuffSourceKind src, out error)
                    || !ReadRequiredStr(o, "CauseId", w, out string causeId, out error)
                    || !ReadBool(o, "Purifiable", w, out bool purifiable, out error)
                    || !ReadEnum(o, "EffectKind", w, out FloorDebuffEffectKind kind, out error)
                    || !ReadInt(o, "Value", w, out int val, out error))
                    return false;
                res.Add(new OfficialRunFloorDebuffDTO
                {
                    InstanceSequence = seq,
                    DefinitionId = defId,
                    Floor = floor,
                    SourceKind = src,
                    CauseId = causeId,
                    Purifiable = purifiable,
                    EffectKind = kind,
                    Value = val
                });
            }
            list = res;
            error = null;
            return true;
        }

        private static bool ReadTempMaxHpMods(object raw, out List<OfficialTemporaryMaxHpModifierDTO> list, out string error)
        {
            list = null;
            if (!(raw is List<object> arr)) { error = "TemporaryMaxHpModifiers must be an array"; return false; }
            var res = new List<OfficialTemporaryMaxHpModifierDTO>(arr.Count);
            for (int i = 0; i < arr.Count; i++)
            {
                string w = $"TemporaryMaxHpModifiers[{i}]";
                if (!(arr[i] is Dictionary<string, object> o)) { error = w + " must be an object"; return false; }
                if (!ExactFields(o, TempMaxHpFields, w, out error)) return false;
                if (!ReadRequiredStr(o, "ModifierId", w, out string modId, out error)
                    || !ReadInt(o, "Bonus", w, out int bonus, out error)
                    || !ReadInt(o, "ScopeFloor", w, out int floor, out error)
                    || !ReadNullableInt(o, "BoundNodeBuffInstanceSequence", w, out int? boundSeq, out error))
                    return false;
                res.Add(new OfficialTemporaryMaxHpModifierDTO
                {
                    ModifierId = modId,
                    Bonus = bonus,
                    ScopeFloor = floor,
                    BoundNodeBuffInstanceSequence = boundSeq
                });
            }
            list = res;
            error = null;
            return true;
        }

        private static bool ReadConfirmedNodeEffects(object raw, out List<OfficialNodeEffectConfirmationDTO> list, out string error)
        {
            list = null;
            if (!(raw is List<object> arr)) { error = "ConfirmedNodeEffects must be an array"; return false; }
            var res = new List<OfficialNodeEffectConfirmationDTO>(arr.Count);
            for (int i = 0; i < arr.Count; i++)
            {
                string w = $"ConfirmedNodeEffects[{i}]";
                if (!(arr[i] is Dictionary<string, object> o)) { error = w + " must be an object"; return false; }
                if (!ExactFields(o, NodeEffectConfirmFields, w, out error)) return false;
                if (!ReadInt(o, "Floor", w, out int floor, out error)
                    || !ReadRequiredStr(o, "NodeId", w, out string nodeId, out error)
                    || !ReadRequiredStr(o, "EffectId", w, out string effectId, out error)
                    || !ReadNullableStr(o, "SourceTag", w, out string sourceTag, out error)
                    || !ReadRequiredStr(o, "ConfirmationKey", w, out string confirmKey, out error))
                    return false;
                res.Add(new OfficialNodeEffectConfirmationDTO
                {
                    Floor = floor,
                    NodeId = nodeId,
                    EffectId = effectId,
                    SourceTag = sourceTag,
                    ConfirmationKey = confirmKey
                });
            }
            list = res;
            error = null;
            return true;
        }

        private static bool ReadFixedBattleRewards(object raw, out List<OfficialFixedBattleRewardDTO> list, out string error)
        {
            list = null;
            if (!(raw is List<object> arr)) { error = "FixedBattleRewards must be an array"; return false; }
            var res = new List<OfficialFixedBattleRewardDTO>(arr.Count);
            for (int i = 0; i < arr.Count; i++)
            {
                string w = $"FixedBattleRewards[{i}]";
                if (!(arr[i] is Dictionary<string, object> o)) { error = w + " must be an object"; return false; }
                if (!ExactFields(o, FixedRewardFields, w, out error)) return false;
                if (!ReadRequiredStr(o, "RewardKey", w, out string rewardKey, out error)
                    || !ReadInt(o, "Floor", w, out int floor, out error)
                    || !ReadRequiredStr(o, "NodeId", w, out string nodeId, out error)
                    || !ReadEnum(o, "Kind", w, out BattleRewardKind kind, out error)
                    || !ReadNullableStr(o, "EventId", w, out string eventId, out error)
                    || !ReadNullableStr(o, "BattleExecutionId", w, out string battleExecId, out error)
                    || !ReadBool(o, "IsTopReward", w, out bool isTop, out error)
                    || !ReadInt(o, "Gold", w, out int gold, out error)
                    || !ReadInt(o, "VictoryHealRequested", w, out int healReq, out error)
                    || !ReadStrList(o, "CardChoices", w, out var cardChoices, out error)
                    || !ReadNullableStr(o, "RelicOfferId", w, out string relicOfferId, out error)
                    || !ReadEnum(o, "RelicOfferStatus", w, out RelicAcquireStatus relicStatus, out error)
                    || !ReadNullableEnum(o, "RelicChannel", w, out RelicAcquireChannel? relicChannel, out error)
                    || !ReadBool(o, "Confirmed", w, out bool confirmed, out error)
                    || !ReadNullableStr(o, "ClaimedCardId", w, out string claimedCardId, out error)
                    || !ReadNullableInt(o, "ClaimedCardInstanceId", w, out int? claimedCardInst, out error)
                    || !ReadNullableInt(o, "VictoryHealAppliedRequested", w, out int? healAppReq, out error)
                    || !ReadNullableInt(o, "VictoryHealAppliedActual", w, out int? healAppAct, out error)
                    || !ReadNullableInt(o, "VictoryHealAppliedOverheal", w, out int? healAppOver, out error))
                    return false;
                res.Add(new OfficialFixedBattleRewardDTO
                {
                    RewardKey = rewardKey,
                    Floor = floor,
                    NodeId = nodeId,
                    Kind = kind,
                    EventId = eventId,
                    BattleExecutionId = battleExecId,
                    IsTopReward = isTop,
                    Gold = gold,
                    VictoryHealRequested = healReq,
                    CardChoices = cardChoices,
                    RelicOfferId = relicOfferId,
                    RelicOfferStatus = relicStatus,
                    RelicChannel = relicChannel,
                    Confirmed = confirmed,
                    ClaimedCardId = claimedCardId,
                    ClaimedCardInstanceId = claimedCardInst,
                    VictoryHealAppliedRequested = healAppReq,
                    VictoryHealAppliedActual = healAppAct,
                    VictoryHealAppliedOverheal = healAppOver
                });
            }
            list = res;
            error = null;
            return true;
        }

        private static bool ReadShopVisits(object raw, out List<OfficialShopVisitDTO> list, out string error)
        {
            list = null;
            if (!(raw is List<object> arr)) { error = "ShopVisits must be an array"; return false; }
            var res = new List<OfficialShopVisitDTO>(arr.Count);
            for (int i = 0; i < arr.Count; i++)
            {
                string w = $"ShopVisits[{i}]";
                if (!(arr[i] is Dictionary<string, object> o)) { error = w + " must be an object"; return false; }
                if (!ExactFields(o, ShopVisitFields, w, out error)) return false;
                if (!ReadRequiredStr(o, "VisitId", w, out string visitId, out error)
                    || !ReadInt(o, "Floor", w, out int floor, out error)
                    || !ReadRequiredStr(o, "NodeId", w, out string nodeId, out error)
                    || !ReadInt(o, "Generation", w, out int gen, out error)
                    || !ReadInt(o, "RefreshCount", w, out int refreshCount, out error)
                    || !ReadBool(o, "RemovalUsed", w, out bool removalUsed, out error)
                    || !ReadBool(o, "Closed", w, out bool closed, out error)
                    || !ReadEnum(o, "RelicSlotStatus", w, out RelicAcquireStatus relicStatus, out error)
                    || !ReadStrList(o, "PurchasedDefinitionIds", w, out var purchased, out error)
                    || !ReadInt(o, "NextBuffDurationSalt", w, out int nextSalt, out error)
                    || !ReadInt(o, "NextConfirmationGeneration", w, out int nextConfirmGen, out error))
                    return false;
                if (!(o["Offers"] is List<object> offerArr)) { error = w + ".Offers must be an array"; return false; }
                var offers = new List<OfficialShopOfferDTO>(offerArr.Count);
                for (int j = 0; j < offerArr.Count; j++)
                {
                    string ow = $"{w}.Offers[{j}]";
                    if (!(offerArr[j] is Dictionary<string, object> oo)) { error = ow + " must be an object"; return false; }
                    if (!ExactFields(oo, ShopOfferFields, ow, out error)) return false;
                    if (!ReadRequiredStr(oo, "OfferId", ow, out string offerId, out error)
                        || !ReadInt(oo, "Generation", ow, out int ogen, out error)
                        || !ReadInt(oo, "Slot", ow, out int slot, out error)
                        || !ReadEnum(oo, "Kind", ow, out OfficialShopItemKind kind, out error)
                        || !ReadRequiredStr(oo, "DefinitionId", ow, out string defId, out error)
                        || !ReadInt(oo, "Price", ow, out int price, out error)
                        || !ReadBool(oo, "Sold", ow, out bool sold, out error))
                        return false;
                    offers.Add(new OfficialShopOfferDTO
                    {
                        OfferId = offerId,
                        Generation = ogen,
                        Slot = slot,
                        Kind = kind,
                        DefinitionId = defId,
                        Price = price,
                        Sold = sold
                    });
                }
                res.Add(new OfficialShopVisitDTO
                {
                    VisitId = visitId,
                    Floor = floor,
                    NodeId = nodeId,
                    Generation = gen,
                    RefreshCount = refreshCount,
                    RemovalUsed = removalUsed,
                    Closed = closed,
                    RelicSlotStatus = relicStatus,
                    Offers = offers,
                    PurchasedDefinitionIds = purchased,
                    NextBuffDurationSalt = nextSalt,
                    NextConfirmationGeneration = nextConfirmGen
                });
            }
            list = res;
            error = null;
            return true;
        }

        private static bool ReadRestSessions(object raw, out List<OfficialRestSessionDTO> list, out string error)
        {
            list = null;
            if (!(raw is List<object> arr)) { error = "RestSessions must be an array"; return false; }
            var res = new List<OfficialRestSessionDTO>(arr.Count);
            for (int i = 0; i < arr.Count; i++)
            {
                string w = $"RestSessions[{i}]";
                if (!(arr[i] is Dictionary<string, object> o)) { error = w + " must be an object"; return false; }
                if (!ExactFields(o, RestSessionFields, w, out error)) return false;
                if (!ReadRequiredStr(o, "SessionId", w, out string sessionId, out error)
                    || !ReadInt(o, "Floor", w, out int floor, out error)
                    || !ReadRequiredStr(o, "NodeId", w, out string nodeId, out error)
                    || !ReadStrList(o, "BuffCandidateIds", w, out var buffCands, out error)
                    || !ReadBool(o, "Consumed", w, out bool consumed, out error)
                    || !ReadEnum(o, "ConsumedChoice", w, out OfficialRestChoiceKind choice, out error)
                    || !ReadNullableStr(o, "ConsumedEffectKey", w, out string effectKey, out error))
                    return false;
                res.Add(new OfficialRestSessionDTO
                {
                    SessionId = sessionId,
                    Floor = floor,
                    NodeId = nodeId,
                    BuffCandidateIds = buffCands,
                    Consumed = consumed,
                    ConsumedChoice = choice,
                    ConsumedEffectKey = effectKey
                });
            }
            list = res;
            error = null;
            return true;
        }

        private static bool ReadEventSessions(object raw, out List<OfficialEventSessionDTO> list, out string error)
        {
            list = null;
            if (!(raw is List<object> arr)) { error = "EventSessions must be an array"; return false; }
            var res = new List<OfficialEventSessionDTO>(arr.Count);
            for (int i = 0; i < arr.Count; i++)
            {
                string w = $"EventSessions[{i}]";
                if (!(arr[i] is Dictionary<string, object> o)) { error = w + " must be an object"; return false; }
                if (!ExactFields(o, EventSessionFields, w, out error)) return false;
                if (!ReadRequiredStr(o, "NodeId", w, out string nodeId, out error)
                    || !ReadRequiredStr(o, "EventId", w, out string eventId, out error)
                    || !ReadInt(o, "Generation", w, out int gen, out error)
                    || !ReadBool(o, "Resolved", w, out bool resolved, out error)
                    || !ReadStrList(o, "Option1Cards", w, out var opt1, out error)
                    || !ReadStrList(o, "Option2Cards", w, out var opt2, out error)
                    || !ReadNullableStr(o, "DevilRelic", w, out string devilRelic, out error)
                    || !ReadNullableStr(o, "ChestRelic", w, out string chestRelic, out error)
                    || !ReadNullableStr(o, "AltarBuff1", w, out string altar1, out error)
                    || !ReadNullableStr(o, "AltarBuff2", w, out string altar2, out error)
                    || !ReadStrList(o, "VictoryCards", w, out var vicCards, out error)
                    || !ReadBool(o, "AwaitingCard", w, out bool awaitCard, out error)
                    || !ReadInt(o, "AwaitOption", w, out int awaitOpt, out error)
                    || !ReadBool(o, "AwaitingIntermediate", w, out bool awaitInter, out error)
                    || !ReadBool(o, "BattlePending", w, out bool battlePend, out error)
                    || !ReadBool(o, "BattleRewardsDone", w, out bool battleRewDone, out error)
                    || !ReadBool(o, "BattleAborted", w, out bool battleAborted, out error)
                    || !ReadNullableStr(o, "EncounterId", w, out string encId, out error)
                    || !ReadNullableStr(o, "BattleExecutionId", w, out string battleExecId, out error)
                    || !ReadBool(o, "BranchRolled", w, out bool branchRolled, out error)
                    || !ReadBool(o, "BranchBattle", w, out bool branchBattle, out error)
                    || !ReadBool(o, "BranchSuccess", w, out bool branchSuccess, out error)
                    || !ReadBool(o, "BranchCard", w, out bool branchCard, out error))
                    return false;
                res.Add(new OfficialEventSessionDTO
                {
                    NodeId = nodeId,
                    EventId = eventId,
                    Generation = gen,
                    Resolved = resolved,
                    Option1Cards = opt1,
                    Option2Cards = opt2,
                    DevilRelic = devilRelic,
                    ChestRelic = chestRelic,
                    AltarBuff1 = altar1,
                    AltarBuff2 = altar2,
                    VictoryCards = vicCards,
                    AwaitingCard = awaitCard,
                    AwaitOption = awaitOpt,
                    AwaitingIntermediate = awaitInter,
                    BattlePending = battlePend,
                    BattleRewardsDone = battleRewDone,
                    BattleAborted = battleAborted,
                    EncounterId = encId,
                    BattleExecutionId = battleExecId,
                    BranchRolled = branchRolled,
                    BranchBattle = branchBattle,
                    BranchSuccess = branchSuccess,
                    BranchCard = branchCard
                });
            }
            list = res;
            error = null;
            return true;
        }

        private static bool ReadRngState(object raw, out RngStateSnapshot snapshot, out string error)
        {
            snapshot = null;
            if (!(raw is Dictionary<string, object> o))
            {
                error = "RngState must be an object";
                return false;
            }
            // Re-serialize the parsed object cleanly and delegate 100% of RNG validation to IMP-078 RngStateSnapshot.TryFromJson
            var sb = new StringBuilder();
            WriteRawJsonValue(sb, o);
            if (!RngStateSnapshot.TryFromJson(sb.ToString(), out snapshot, out string rngErr))
            {
                error = "RngState rejected: " + rngErr;
                return false;
            }
            error = null;
            return true;
        }

        private static void WriteRawJsonValue(StringBuilder sb, object value)
        {
            if (value == null) { sb.Append("null"); return; }
            if (value is bool b) { sb.Append(b ? "true" : "false"); return; }
            if (value is long l) { sb.Append(l.ToString(CultureInfo.InvariantCulture)); return; }
            if (value is double d) { sb.Append(d.ToString("R", CultureInfo.InvariantCulture)); return; }
            if (value is string s) { WriteJsonString(sb, s); return; }
            if (value is List<object> arr)
            {
                sb.Append('[');
                for (int i = 0; i < arr.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    WriteRawJsonValue(sb, arr[i]);
                }
                sb.Append(']');
                return;
            }
            if (value is Dictionary<string, object> obj)
            {
                sb.Append('{');
                bool first = true;
                foreach (var kv in obj)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    WriteJsonString(sb, kv.Key);
                    sb.Append(':');
                    WriteRawJsonValue(sb, kv.Value);
                }
                sb.Append('}');
                return;
            }
            throw new OfficialRunSaveFormatException("unsupported JSON token type");
        }

        private static bool ReadIdRegistry(object raw, out OfficialRunIdRegistryDTO registry, out string error)
        {
            registry = null;
            if (!(raw is Dictionary<string, object> o)) { error = "IdRegistry must be an object"; return false; }
            if (!ExactFields(o, IdRegistryFields, "IdRegistry", out error)) return false;
            if (!ReadInt(o, "NextCardSequence", "IdRegistry", out int nextCard, out error)
                || !ReadInt(o, "NextRelicSequence", "IdRegistry", out int nextRelic, out error)
                || !ReadInt(o, "NextNodeBuffSequence", "IdRegistry", out int nextBuff, out error)
                || !ReadInt(o, "NextMapNodeSequence", "IdRegistry", out int nextMapNode, out error)
                || !ReadInt(o, "NextBattleSessionSequence", "IdRegistry", out int nextSession, out error))
                return false;
            if (!(o["Records"] is List<object> arr)) { error = "IdRegistry.Records must be an array"; return false; }
            var records = new List<OfficialRunInstanceRecordDTO>(arr.Count);
            for (int i = 0; i < arr.Count; i++)
            {
                string w = $"IdRegistry.Records[{i}]";
                if (!(arr[i] is Dictionary<string, object> ro)) { error = w + " must be an object"; return false; }
                if (!ExactFields(ro, InstanceRecordFields, w, out error)) return false;
                if (!ReadEnum(ro, "Kind", w, out RunInstanceKind kind, out error)
                    || !ReadInt(ro, "Sequence", w, out int sequence, out error)
                    || !ReadRequiredStr(ro, "DefinitionId", w, out string definitionId, out error)
                    || !ReadBool(ro, "Retired", w, out bool retired, out error))
                    return false;
                records.Add(new OfficialRunInstanceRecordDTO { Kind = kind, Sequence = sequence, DefinitionId = definitionId, Retired = retired });
            }
            registry = new OfficialRunIdRegistryDTO
            {
                NextCardSequence = nextCard,
                NextRelicSequence = nextRelic,
                NextNodeBuffSequence = nextBuff,
                NextMapNodeSequence = nextMapNode,
                NextBattleSessionSequence = nextSession,
                Records = records
            };
            error = null;
            return true;
        }

        private static bool ReadSettlement(object raw, out OfficialRunSettlementTargetDTO settlement, out string error)
        {
            settlement = null;
            if (raw == null) { error = null; return true; }
            if (!(raw is Dictionary<string, object> o)) { error = "Settlement must be null or an object"; return false; }
            if (!ExactFields(o, SettlementFields, "Settlement", out error)) return false;
            const string W = "Settlement";
            if (!ReadRequiredStr(o, "RunId", W, out string runId, out error)
                || !ReadEnum(o, "Outcome", W, out RunOutcome outcome, out error)
                || !ReadRequiredStr(o, "EndNodeId", W, out string endNodeId, out error)
                || !ReadEnum(o, "DefeatCause", W, out RunDefeatCause cause, out error)
                || !ReadNullableStr(o, "DefeatCauseKey", W, out string causeKey, out error)
                || !ReadRequiredStr(o, "ClassId", W, out string classId, out error)
                || !ReadRequiredStr(o, "DifficultyId", W, out string difficultyId, out error)
                || !ReadInt(o, "ReachedFloor", W, out int reachedFloor, out error)
                || !ReadInt(o, "ReachedNode", W, out int reachedNode, out error)
                || !ReadNullableStr(o, "ReachedNodeId", W, out string reachedNodeId, out error)
                || !ReadStrList(o, "CompletedNodeIds", W, out var completed, out error)
                || !ReadLong(o, "ActivePlayMilliseconds", W, out long activeMs, out error)
                || !ReadInt(o, "EnemyKillCount", W, out int kills, out error)
                || !ReadStrList(o, "FinalRelicIds", W, out var relicIds, out error))
                return false;
            if (!(o["BossKills"] is List<object> bkArr)) { error = "Settlement.BossKills must be an array"; return false; }
            var bossKills = new List<OfficialBossKillDTO>(bkArr.Count);
            for (int i = 0; i < bkArr.Count; i++)
            {
                string w = $"Settlement.BossKills[{i}]";
                if (!(bkArr[i] is Dictionary<string, object> bko)) { error = w + " must be an object"; return false; }
                if (!ExactFields(bko, BossKillFields, w, out error)) return false;
                if (!ReadRequiredStr(bko, "BossDefinitionId", w, out string bossId, out error)
                    || !ReadInt(bko, "Floor", w, out int floor, out error)
                    || !ReadRequiredStr(bko, "BattleExecutionId", w, out string execId, out error))
                    return false;
                bossKills.Add(new OfficialBossKillDTO { BossDefinitionId = bossId, Floor = floor, BattleExecutionId = execId });
            }
            if (!(o["FinalDeck"] is List<object> deckArr)) { error = "Settlement.FinalDeck must be an array"; return false; }
            var finalDeck = new List<OfficialRunResultCardDTO>(deckArr.Count);
            for (int i = 0; i < deckArr.Count; i++)
            {
                string w = $"Settlement.FinalDeck[{i}]";
                if (!(deckArr[i] is Dictionary<string, object> co)) { error = w + " must be an object"; return false; }
                if (!ExactFields(co, ResultCardFields, w, out error)) return false;
                if (!ReadInt(co, "InstanceId", w, out int instanceId, out error)
                    || !ReadRequiredStr(co, "CardId", w, out string cardId, out error))
                    return false;
                finalDeck.Add(new OfficialRunResultCardDTO { InstanceId = instanceId, CardId = cardId });
            }
            settlement = new OfficialRunSettlementTargetDTO
            {
                RunId = runId,
                Outcome = outcome,
                EndNodeId = endNodeId,
                DefeatCause = cause,
                DefeatCauseKey = causeKey,
                ClassId = classId,
                DifficultyId = difficultyId,
                ReachedFloor = reachedFloor,
                ReachedNode = reachedNode,
                ReachedNodeId = reachedNodeId,
                CompletedNodeIds = completed,
                ActivePlayMilliseconds = activeMs,
                EnemyKillCount = kills,
                BossKills = bossKills,
                FinalDeck = finalDeck,
                FinalRelicIds = relicIds
            };
            error = null;
            return true;
        }

        private static bool ReadStatistics(object raw, out OfficialRunStatisticsDTO stats, out string error)
        {
            stats = null;
            if (!(raw is Dictionary<string, object> o)) { error = "Statistics must be an object"; return false; }
            if (!ExactFields(o, StatisticsFields, "Statistics", out error)) return false;
            if (!ReadLong(o, "ActivePlayMilliseconds", "Statistics", out long activeMs, out error)
                || !ReadStrList(o, "KillKeys", "Statistics", out var killKeys, out error)
                || !ReadStrList(o, "SettledBattleKeys", "Statistics", out var settledKeys, out error)
                || !ReadStrList(o, "EnteredNodeKeys", "Statistics", out var enteredKeys, out error))
                return false;
            if (!(o["BossKills"] is List<object> bkArr)) { error = "Statistics.BossKills must be an array"; return false; }
            var bossKills = new List<OfficialBossKillDTO>(bkArr.Count);
            for (int i = 0; i < bkArr.Count; i++)
            {
                string w = $"Statistics.BossKills[{i}]";
                if (!(bkArr[i] is Dictionary<string, object> bko)) { error = w + " must be an object"; return false; }
                if (!ExactFields(bko, BossKillFields, w, out error)) return false;
                if (!ReadRequiredStr(bko, "BossDefinitionId", w, out string bossId, out error)
                    || !ReadInt(bko, "Floor", w, out int floor, out error)
                    || !ReadRequiredStr(bko, "BattleExecutionId", w, out string execId, out error))
                    return false;
                bossKills.Add(new OfficialBossKillDTO
                {
                    BossDefinitionId = bossId,
                    Floor = floor,
                    BattleExecutionId = execId
                });
            }
            stats = new OfficialRunStatisticsDTO
            {
                ActivePlayMilliseconds = activeMs,
                KillKeys = killKeys,
                SettledBattleKeys = settledKeys,
                EnteredNodeKeys = enteredKeys,
                BossKills = bossKills
            };
            error = null;
            return true;
        }
    }
}
