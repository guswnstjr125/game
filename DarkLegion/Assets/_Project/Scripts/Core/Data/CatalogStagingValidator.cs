using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>도메인별 staging 참조 검증 3상태 (`RD-18` §16.2).</summary>
    public enum StagingReferenceStatus
    {
        ResolvedInternal = 0,
        TrackedPendingExternal = 1,
        InvalidReference = 2
    }

    /// <summary>공식 등록표에 존재하지만 담당 도메인이 미완성이라 staging 단계에서 명시적으로 추적하는 외부 참조.</summary>
    public sealed class StagingPendingExternalReference
    {
        public string SourceDomain { get; }
        public string SourceTable { get; }
        public string SourceId { get; }
        public string Field { get; }
        public string TargetId { get; }
        public StaticContentKind ExpectedKind { get; }
        public string OwnerDomain { get; }

        public StagingPendingExternalReference(
            string sourceDomain,
            string sourceTable,
            string sourceId,
            string field,
            string targetId,
            StaticContentKind expectedKind,
            string ownerDomain)
        {
            SourceDomain = sourceDomain;
            SourceTable = sourceTable;
            SourceId = sourceId;
            Field = field;
            TargetId = targetId;
            ExpectedKind = expectedKind;
            OwnerDomain = ownerDomain;
        }
    }

    /// <summary>MS-05 도메인별 staging 단일 원본 문서 (`DarkLegion/CatalogStaging/&lt;domain&gt;.xlsx` 논리 표현).</summary>
    public sealed class CatalogStagingDocument
    {
        public string DomainFileName { get; }
        public IReadOnlyDictionary<string, IReadOnlyList<DataRow>> Tables { get; }

        public CatalogStagingDocument(string domainFileName, IDictionary<string, IReadOnlyList<DataRow>> tables)
        {
            DomainFileName = domainFileName ?? "";
            var copy = new Dictionary<string, IReadOnlyList<DataRow>>(StringComparer.Ordinal);
            if (tables != null)
            {
                foreach (var kv in tables)
                    copy[kv.Key] = new ReadOnlyCollection<DataRow>((kv.Value ?? Array.Empty<DataRow>()).ToArray());
            }
            Tables = new ReadOnlyDictionary<string, IReadOnlyList<DataRow>>(copy);
        }
    }

    /// <summary>도메인 staging 검증 결과. 제품 공식 카탈로그 검증 통과를 대체하지 않는다 (`RD-18` §16.2).</summary>
    public sealed class CatalogStagingValidationResult
    {
        public bool IsValid => Errors.Count == 0;
        /// <summary>staging 검증은 16종 전체 공식 카탈로그 검증이 아니므로 항상 false.</summary>
        public bool IsFullOfficialCatalogValidated => false;
        public IReadOnlyList<DataValidationError> Errors { get; }
        public IReadOnlyList<StagingPendingExternalReference> PendingExternalReferences { get; }
        public int ResolvedInternalReferenceCount { get; }

        internal CatalogStagingValidationResult(
            List<DataValidationError> errors,
            List<StagingPendingExternalReference> pendingExternals,
            int resolvedInternalCount)
        {
            Errors = new ReadOnlyCollection<DataValidationError>(errors ?? new List<DataValidationError>());
            PendingExternalReferences = new ReadOnlyCollection<StagingPendingExternalReference>(pendingExternals ?? new List<StagingPendingExternalReference>());
            ResolvedInternalReferenceCount = resolvedInternalCount;
        }
    }

    /// <summary>MS-05 도메인별 staging 소유권 명세 (`RD-18` §16.1).</summary>
    public sealed class CatalogStagingDomainSpec
    {
        public string FileName { get; }
        public string IssueId { get; }
        public IReadOnlyCollection<string> AllowedTables { get; }

        internal CatalogStagingDomainSpec(string fileName, string issueId, params string[] allowedTables)
        {
            FileName = fileName;
            IssueId = issueId;
            AllowedTables = new ReadOnlyCollection<string>(allowedTables ?? Array.Empty<string>());
        }
    }

    /// <summary>공식 유물 16종(시작 4 + 일반 8 + 보스 4) 정적 의미 명세 (`RD-17` §3~§5, `RD-18` §16.3, `RD-18 부록` §5.1).</summary>
    internal sealed class OfficialRelicSemanticSpec
    {
        public string RelicId { get; }
        public string RelicKind { get; }
        public string PoolId { get; }
        public string EffectId { get; }
        public string EffectKind { get; }
        public string ApplicationMode { get; }
        public int Amount { get; }
        public string TriggerEvent { get; }
        public string TargetScope { get; }
        public string SourceFilter { get; }
        public string LimitScope { get; }
        public int LimitCount { get; }
        public string SuccessRule { get; }
        public int[] EligibleFloors { get; }
        public string RequiredStatusId { get; }
        public string RequiredCurseCardId { get; }
        public int? RequiredMinFinalDamage { get; }
        public int? RequiredDrawnCardCostReduction { get; }
        public int? RequiredHpThresholdNumerator { get; }
        public int? RequiredHpThresholdDenominator { get; }
        public string RequiredOverflow { get; }

        public OfficialRelicSemanticSpec(
            string relicId, string relicKind, string poolId, string effectId,
            string effectKind, string applicationMode, int amount,
            string triggerEvent, string targetScope, string sourceFilter,
            string limitScope, int limitCount, string successRule, int[] eligibleFloors,
            string requiredStatusId = null, string requiredCurseCardId = null, int? requiredMinFinalDamage = null,
            int? requiredDrawnCardCostReduction = null, int? requiredHpThresholdNumerator = null,
            int? requiredHpThresholdDenominator = null, string requiredOverflow = null)
        {
            RelicId = relicId;
            RelicKind = relicKind;
            PoolId = poolId;
            EffectId = effectId;
            EffectKind = effectKind;
            ApplicationMode = applicationMode;
            Amount = amount;
            TriggerEvent = triggerEvent;
            TargetScope = targetScope;
            SourceFilter = sourceFilter;
            LimitScope = limitScope;
            LimitCount = limitCount;
            SuccessRule = successRule;
            EligibleFloors = eligibleFloors;
            RequiredStatusId = requiredStatusId;
            RequiredCurseCardId = requiredCurseCardId;
            RequiredMinFinalDamage = requiredMinFinalDamage;
            RequiredDrawnCardCostReduction = requiredDrawnCardCostReduction;
            RequiredHpThresholdNumerator = requiredHpThresholdNumerator;
            RequiredHpThresholdDenominator = requiredHpThresholdDenominator;
            RequiredOverflow = requiredOverflow;
        }
    }

    /// <summary>
    /// MS-05 도메인별 staging 정적 검증기 (`RD-18` §16, `IMP-043A` A-01~A-06).
    /// 런타임 경로(<see cref="OfficialCatalogGate"/>, <see cref="RunFlow"/>, <see cref="BattleContext"/>)에서는 호출하지 않으며,
    /// 전체 16종 fail-closed 검증(<see cref="DataSchemaValidator"/>)을 약화하거나 대체하지 않는다.
    /// </summary>
    public static class CatalogStagingValidator
    {
        public const string StagingRootRelativePath = "DarkLegion/CatalogStaging";
        public const string RelicsDomainFile = "relics.xlsx";

        public static readonly IReadOnlyList<string> OfficialRelicEffectIds = Array.AsReadOnly(new[]
        {
            "EFF.RELIC.S01", "EFF.RELIC.S02", "EFF.RELIC.S03", "EFF.RELIC.S04",
            "EFF.RELIC.N01", "EFF.RELIC.N02", "EFF.RELIC.N03", "EFF.RELIC.N04",
            "EFF.RELIC.N05", "EFF.RELIC.N06", "EFF.RELIC.N07", "EFF.RELIC.N08",
            "EFF.RELIC.B01", "EFF.RELIC.B02", "EFF.RELIC.B03", "EFF.RELIC.B04"
        });

        internal static readonly IReadOnlyDictionary<string, string> OfficialClassStarterRelics =
            new ReadOnlyDictionary<string, string>(
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["CLASS.NEC"] = "RD17-S01",
                    ["CLASS.ELE"] = "RD17-S02",
                    ["CLASS.BEA"] = "RD17-S03",
                    ["CLASS.HOL"] = "RD17-S04",
                });

        private static readonly HashSet<string> StartDeckCardIds = new HashSet<string>(StringComparer.Ordinal)
        {
            "RD15_C_NEC_SM01", "RD15_C_ELE_SM01", "RD15_C_BEA_SM01", "RD15_C_HOL_SM01",
            "RD15_C_NEC_SS01", "RD15_C_ELE_SS01", "RD15_C_BEA_SS01", "RD15_C_HOL_SS01",
            "RD15_C_COM_SS01", "RD15_C_COM_SS02", "RD15_C_COM_SS03"
        };

        private static readonly HashSet<string> StartSkillEffectIds = new HashSet<string>(StringComparer.Ordinal)
        {
            "EFF.NEC.BLOOD_MARK", "EFF.ELE.IMBUE", "EFF.BEA.SEED", "EFF.HOL.LIGHT",
            "EFF.DAMAGE.BASE3", "EFF.SHIELD.ALLY4", "EFF.ATK.ROUND1"
        };

        private static readonly HashSet<string> LimitScopes =
            new HashSet<string>(StringComparer.Ordinal) { "None", "Round", "Combat", "Visit", "OriginalCard" };

        private static readonly HashSet<string> LegacyPrefixes =
            new HashSet<string>(StringComparer.Ordinal) { "REL_", "NEC_MON_", "ELE_MON_", "BEA_MON_", "HOL_MON_" };

        private static readonly HashSet<string> ForbiddenIds =
            new HashSet<string>(StringComparer.Ordinal) { "STATUS_TAUNT", "RD15_C_G20", "RD15_C_G21", "RD15_C_G24" };

        private static readonly IReadOnlyDictionary<string, OfficialRelicSemanticSpec> OfficialRelicSpecs =
            new[]
            {
                new OfficialRelicSemanticSpec("RD17-S01", "Starter", null, "EFF.RELIC.S01", "CardCostReduction", "Grant", 1, "AllyDeathOrSacrifice", "NextPaidMonsterSummon", "AllyMonsterIncludingToken", "Combat", 1, "DiscountAppliedToSummonSuccess", null),
                new OfficialRelicSemanticSpec("RD17-S02", "Starter", null, "EFF.RELIC.S02", "CrystalGain", "Grant", 1, "ElementTransformOrFusionSucceeded", "PlayerNextTurnCrystal", "TransformOrFusionNotBurn", "Combat", 1, "NextTurnCrystalReserved", null),
                new OfficialRelicSemanticSpec("RD17-S03", "Starter", null, "EFF.RELIC.S03", "Draw", "Grant", 1, "EnemyActualHpDamageAfterHit", "PlayerHandDrawnCard", "DirectAttackOrDirectDamageTrapOnly", "Combat", 1, "CardEnteredHand", null, requiredDrawnCardCostReduction: 1, requiredHpThresholdNumerator: 1, requiredHpThresholdDenominator: 3),
                new OfficialRelicSemanticSpec("RD17-S04", "Starter", null, "EFF.RELIC.S04", "Heal", "Grant", 4, "AfterAllAllyHealOrReviveResolved", "MostDamagedHealableAllyTieByOrder", "AllyHealOrReviveNotSelfRelic", "Combat", 1, "ActualHealOrShieldAtLeastOne", null, requiredOverflow: "Shield"),
                new OfficialRelicSemanticSpec("RD17-N01", "Normal", RelicPoolIds.Normal, "EFF.RELIC.N01", "Shield", "Grant", 4, "BattleStartAfterCrusadePressure", "Player", "System", "Combat", 1, "ActualShieldGainAtLeastOne", new[] { 1, 2, 3, 4, 5 }),
                new OfficialRelicSemanticSpec("RD17-N02", "Normal", RelicPoolIds.Normal, "EFF.RELIC.N02", "CrystalRefund", "Grant", 1, "CardCrystalPaidConfirmed", "PlayerCurrentTurnCrystal", "PaidCardCostGtZero", "Combat", 1, "ActualCrystalRefundAtLeastOne", new[] { 1, 2, 3, 4, 5 }),
                new OfficialRelicSemanticSpec("RD17-N03", "Normal", RelicPoolIds.Normal, "EFF.RELIC.N03", "Draw", "Grant", 1, "CardPlayConfirmed", "PlayerHand", "AnyConfirmedCardPlay", "Combat", 1, "CardEnteredHand", new[] { 1, 2, 3, 4, 5 }),
                new OfficialRelicSemanticSpec("RD17-N04", "Normal", RelicPoolIds.Normal, "EFF.RELIC.N04", "DirectAttackModify", "ModifyDelta", 1, "AllyDirectAttackBaseDamage", "AttackBaseDamage", "AllyDirectAttackOnly", "Round", 1, "BaseDamageModifierApplied", new[] { 1, 2, 3, 4, 5 }),
                new OfficialRelicSemanticSpec("RD17-N05", "Normal", RelicPoolIds.Normal, "EFF.RELIC.N05", "Shield", "ModifyDelta", 1, "CardShieldGrant", "PlayerOrFirstEligibleAlly", "CardSkillOrSummonOnly", "Round", 1, "ActualShieldDeltaAtLeastOne", new[] { 1, 2, 3, 4, 5 }),
                new OfficialRelicSemanticSpec("RD17-N06", "Normal", RelicPoolIds.Normal, "EFF.RELIC.N06", "ApplyStatus", "ModifyDelta", 1, "AllyPoisonGrant", "PoisonGrantEvent", "AllyPoisonSourceOnly", "Combat", 1, "ActualPoisonDeltaAtLeastOne", new[] { 1, 2, 3, 4, 5 }, requiredStatusId: "STATUS_POISON"),
                new OfficialRelicSemanticSpec("RD17-N07", "Normal", RelicPoolIds.Normal, "EFF.RELIC.N07", "Draw", "Grant", 1, "AllyDamageDeath", "PlayerHand", "DamageDeathNotSacrifice", "Combat", 1, "CardEnteredHand", new[] { 1, 2, 3, 4, 5 }),
                new OfficialRelicSemanticSpec("RD17-N08", "Normal", RelicPoolIds.Normal, "EFF.RELIC.N08", "ShopRefreshFree", "Grant", 0, "ShopRefresh", "UnsoldShopSlots", "OfficialShopVisit", "Visit", 1, "ShopRefreshExecuted", new[] { 1, 2, 3, 4, 5 }),
                new OfficialRelicSemanticSpec("RD17-B01", "Boss", RelicPoolIds.Boss, "EFF.RELIC.B01", "IncomingFlatReduction", "ModifyDelta", 1, "IncomingFormulaDamage", "PlayerOrAllyIncomingHit", "EnemyFormulaHitOnly", "Combat", 1, "FlatReductionApplied", new[] { 1, 2, 3, 4 }, requiredMinFinalDamage: 1),
                new OfficialRelicSemanticSpec("RD17-B02", "Boss", RelicPoolIds.Boss, "EFF.RELIC.B02", "RemoveStatus", "Grant", 1, "BeforeAllyPoisonTick", "HighestPoisonAllyTieByOrder", "AllyPoisonStackGtZero", "Combat", 1, "ActualPoisonReducedByOne", new[] { 1 }, requiredStatusId: "STATUS_POISON"),
                new OfficialRelicSemanticSpec("RD17-B03", "Boss", RelicPoolIds.Boss, "EFF.RELIC.B03", "Exhaust", "Grant", 1, "BattleCreatedCurseEnterDiscard", "CreatedCurseCard", "BattleCreatedCur001Only", "Combat", 1, "CurseCardExhausted", new[] { 1, 2 }, requiredCurseCardId: SchemaInvariants.BattleGeneratedCurseId),
                new OfficialRelicSemanticSpec("RD17-B04", "Boss", RelicPoolIds.Boss, "EFF.RELIC.B04", "Shield", "Grant", 4, "BeforeEnemyAreaDamage", "Player", "EnemyAreaDamageAlivePlayer", "Combat", 1, "ActualShieldGainAtLeastOne", new[] { 1, 2, 3, 4 }),
            }.ToDictionary(s => s.RelicId, StringComparer.Ordinal);

        private static readonly IReadOnlyDictionary<string, OfficialRelicSemanticSpec> OfficialRelicSpecsByEffect =
            OfficialRelicSpecs.Values.ToDictionary(s => s.EffectId, StringComparer.Ordinal);

        public static readonly IReadOnlyDictionary<string, CatalogStagingDomainSpec> DomainSpecs =
            new ReadOnlyDictionary<string, CatalogStagingDomainSpec>(
                new[]
                {
                    new CatalogStagingDomainSpec("classes.xlsx", "IMP-038", SchemaTableNames.ClassDef, SchemaTableNames.CardDef, SchemaTableNames.EffectDef, SchemaTableNames.PoolDef),
                    new CatalogStagingDomainSpec("cards-nec.xlsx", "IMP-039A", SchemaTableNames.CardDef, SchemaTableNames.EffectDef, SchemaTableNames.PoolDef),
                    new CatalogStagingDomainSpec("cards-ele.xlsx", "IMP-039B", SchemaTableNames.CardDef, SchemaTableNames.EffectDef, SchemaTableNames.PoolDef),
                    new CatalogStagingDomainSpec("cards-bea.xlsx", "IMP-039C", SchemaTableNames.CardDef, SchemaTableNames.EffectDef, SchemaTableNames.PoolDef),
                    new CatalogStagingDomainSpec("cards-hol.xlsx", "IMP-039D", SchemaTableNames.CardDef, SchemaTableNames.EffectDef, SchemaTableNames.PoolDef),
                    new CatalogStagingDomainSpec("cards-common.xlsx", "IMP-039E", SchemaTableNames.CardDef, SchemaTableNames.EffectDef, SchemaTableNames.PoolDef),
                    new CatalogStagingDomainSpec("monsters-nec.xlsx", "IMP-040A", SchemaTableNames.AllyMonsterDef, SchemaTableNames.EffectDef),
                    new CatalogStagingDomainSpec("monsters-ele.xlsx", "IMP-040B", SchemaTableNames.AllyMonsterDef, SchemaTableNames.FusionRecipeDef, SchemaTableNames.EffectDef),
                    new CatalogStagingDomainSpec("monsters-bea.xlsx", "IMP-040C", SchemaTableNames.AllyMonsterDef, SchemaTableNames.EvolutionPathDef, SchemaTableNames.EffectDef),
                    new CatalogStagingDomainSpec("monsters-hol.xlsx", "IMP-040D", SchemaTableNames.AllyMonsterDef, SchemaTableNames.EffectDef),
                    new CatalogStagingDomainSpec("monsters-common.xlsx", "IMP-040E", SchemaTableNames.AllyMonsterDef, SchemaTableNames.EffectDef),
                    new CatalogStagingDomainSpec("enemies.xlsx", "IMP-041A", SchemaTableNames.EnemyDef, SchemaTableNames.EffectDef),
                    new CatalogStagingDomainSpec("bosses.xlsx", "IMP-041B", SchemaTableNames.EnemyDef, SchemaTableNames.BossPatternDef, SchemaTableNames.EffectDef),
                    new CatalogStagingDomainSpec("encounters.xlsx", "IMP-041C", SchemaTableNames.EncounterDef),
                    new CatalogStagingDomainSpec("statuses-buffs.xlsx", "IMP-042", SchemaTableNames.StatusDef, SchemaTableNames.FloorEffectDef, SchemaTableNames.NodeBuffDef, SchemaTableNames.PoolDef, SchemaTableNames.EffectDef),
                    new CatalogStagingDomainSpec(RelicsDomainFile, "IMP-043A", SchemaTableNames.RelicDef, SchemaTableNames.EffectDef, SchemaTableNames.PoolDef),
                    new CatalogStagingDomainSpec("run-events.xlsx", "IMP-043B", SchemaTableNames.EventDef, SchemaTableNames.MapSlotTemplate, SchemaTableNames.EffectDef, SchemaTableNames.PoolDef),
                }.ToDictionary(s => s.FileName, StringComparer.Ordinal));

        /// <summary>공유 테이블 포함 전 도메인 행의 공식 단일 소유 도메인 파일명을 반환한다 (`RD-18` §16.1).</summary>
        public static string ResolveRowOwnerDomain(string table, string id)
        {
            if (string.IsNullOrWhiteSpace(table) || string.IsNullOrWhiteSpace(id)) return null;
            switch (table)
            {
                case SchemaTableNames.RelicDef:
                    return RelicsDomainFile;
                case SchemaTableNames.StatusDef:
                case SchemaTableNames.FloorEffectDef:
                case SchemaTableNames.NodeBuffDef:
                    return "statuses-buffs.xlsx";
                case SchemaTableNames.ClassDef:
                    return "classes.xlsx";
                case SchemaTableNames.EncounterDef:
                    return "encounters.xlsx";
                case SchemaTableNames.BossPatternDef:
                    return "bosses.xlsx";
                case SchemaTableNames.FusionRecipeDef:
                    return "monsters-ele.xlsx";
                case SchemaTableNames.EvolutionPathDef:
                    return "monsters-bea.xlsx";
                case SchemaTableNames.EventDef:
                case SchemaTableNames.MapSlotTemplate:
                    return "run-events.xlsx";
                case SchemaTableNames.CardDef:
                    if (StartDeckCardIds.Contains(id)) return "classes.xlsx";
                    if (id.StartsWith("RD15_C_NEC_", StringComparison.Ordinal)) return "cards-nec.xlsx";
                    if (id.StartsWith("RD15_C_ELE_", StringComparison.Ordinal)) return "cards-ele.xlsx";
                    if (id.StartsWith("RD15_C_BEA_", StringComparison.Ordinal)) return "cards-bea.xlsx";
                    if (id.StartsWith("RD15_C_HOL_", StringComparison.Ordinal)) return "cards-hol.xlsx";
                    if (id.StartsWith("RD15_C_COM_", StringComparison.Ordinal)
                        || id.StartsWith("RD15_C_G", StringComparison.Ordinal)
                        || id.StartsWith("CUR_", StringComparison.Ordinal))
                        return "cards-common.xlsx";
                    return null;
                case SchemaTableNames.AllyMonsterDef:
                    if (id.StartsWith("RD15_M_NEC_", StringComparison.Ordinal)) return "monsters-nec.xlsx";
                    if (id.StartsWith("RD15_M_ELE_", StringComparison.Ordinal)) return "monsters-ele.xlsx";
                    if (id.StartsWith("RD15_M_BEA_", StringComparison.Ordinal)) return "monsters-bea.xlsx";
                    if (id.StartsWith("RD15_M_HOL_", StringComparison.Ordinal)) return "monsters-hol.xlsx";
                    if (id.StartsWith("RD15_M_G", StringComparison.Ordinal)) return "monsters-common.xlsx";
                    return null;
                case SchemaTableNames.EnemyDef:
                    if (id.StartsWith("RD16-B", StringComparison.Ordinal)) return "bosses.xlsx";
                    if (id.StartsWith("RD16-N", StringComparison.Ordinal) || id.StartsWith("RD16-L", StringComparison.Ordinal))
                        return "enemies.xlsx";
                    return null;
                case SchemaTableNames.EffectDef:
                    if (StartSkillEffectIds.Contains(id)) return "classes.xlsx";
                    if (id.StartsWith("EFF.RELIC.", StringComparison.Ordinal)) return RelicsDomainFile;
                    if (id.StartsWith("EFF.NB.", StringComparison.Ordinal)) return "statuses-buffs.xlsx";
                    if (id.StartsWith("EFF.EVT.", StringComparison.Ordinal)) return "run-events.xlsx";
                    if (id.StartsWith("EFF.MON.NEC.", StringComparison.Ordinal)) return "monsters-nec.xlsx";
                    if (id.StartsWith("EFF.MON.ELE.", StringComparison.Ordinal)) return "monsters-ele.xlsx";
                    if (id.StartsWith("EFF.MON.BEA.", StringComparison.Ordinal)) return "monsters-bea.xlsx";
                    if (id.StartsWith("EFF.MON.HOL.", StringComparison.Ordinal)) return "monsters-hol.xlsx";
                    if (id.StartsWith("EFF.MON.COM.", StringComparison.Ordinal)) return "monsters-common.xlsx";
                    if (id.StartsWith("EFF.ENE.", StringComparison.Ordinal)) return "enemies.xlsx";
                    if (id.StartsWith("EFF.BOSS.", StringComparison.Ordinal)) return "bosses.xlsx";
                    if (id.StartsWith("EFF.NEC.", StringComparison.Ordinal)) return "cards-nec.xlsx";
                    if (id.StartsWith("EFF.ELE.", StringComparison.Ordinal)) return "cards-ele.xlsx";
                    if (id.StartsWith("EFF.BEA.", StringComparison.Ordinal)) return "cards-bea.xlsx";
                    if (id.StartsWith("EFF.HOL.", StringComparison.Ordinal)) return "cards-hol.xlsx";
                    if (id.StartsWith("EFF.COM.", StringComparison.Ordinal) || id.StartsWith("EFF.CUR_", StringComparison.Ordinal))
                        return "cards-common.xlsx";
                    return null;
                case SchemaTableNames.PoolDef:
                    if (id == RelicPoolIds.Normal || id == RelicPoolIds.Boss) return RelicsDomainFile;
                    if (id == SchemaInvariants.NodeBuffPoolId) return "statuses-buffs.xlsx";
                    if (id.StartsWith("POOL.START.", StringComparison.Ordinal)) return "classes.xlsx";
                    if (id == "POOL.CLASS.NEC" || id == "POOL.TOP.NEC") return "cards-nec.xlsx";
                    if (id == "POOL.CLASS.ELE" || id == "POOL.TOP.ELE") return "cards-ele.xlsx";
                    if (id == "POOL.CLASS.BEA" || id == "POOL.TOP.BEA") return "cards-bea.xlsx";
                    if (id == "POOL.CLASS.HOL" || id == "POOL.TOP.HOL") return "cards-hol.xlsx";
                    if (id == "POOL.COMMON") return "cards-common.xlsx";
                    return null;
                default:
                    return null;
            }
        }

        /// <summary>외부 참조 대상 ID와 종류로 담당 도메인 파일명을 추정한다 (`RD-18` §16.1~§16.2).</summary>
        public static string ResolveExternalOwnerDomain(string targetId, StaticContentKind kind)
        {
            switch (kind)
            {
                case StaticContentKind.EvolutionPath:
                    return ResolveRowOwnerDomain(SchemaTableNames.EvolutionPathDef, targetId) ?? "external-domain";
                case StaticContentKind.FusionRecipe:
                    return ResolveRowOwnerDomain(SchemaTableNames.FusionRecipeDef, targetId) ?? "external-domain";
                case StaticContentKind.Class:
                    return "classes.xlsx";
                case StaticContentKind.Status:
                case StaticContentKind.FloorEffect:
                case StaticContentKind.NodeBuff:
                    return "statuses-buffs.xlsx";
                case StaticContentKind.Relic:
                    return RelicsDomainFile;
                case StaticContentKind.Card:
                    return ResolveRowOwnerDomain(SchemaTableNames.CardDef, targetId) ?? "cards-common.xlsx";
                case StaticContentKind.AllyMonster:
                case StaticContentKind.Token:
                    return ResolveRowOwnerDomain(SchemaTableNames.AllyMonsterDef, targetId) ?? "monsters-common.xlsx";
                case StaticContentKind.Enemy:
                    return ResolveRowOwnerDomain(SchemaTableNames.EnemyDef, targetId) ?? "enemies.xlsx";
                case StaticContentKind.BossPattern:
                    return "bosses.xlsx";
                case StaticContentKind.Encounter:
                    return "encounters.xlsx";
                case StaticContentKind.Event:
                case StaticContentKind.MapSlotTemplate:
                    return "run-events.xlsx";
                case StaticContentKind.Pool:
                    return ResolveRowOwnerDomain(SchemaTableNames.PoolDef, targetId) ?? "run-events.xlsx";
                case StaticContentKind.Effect:
                    return ResolveRowOwnerDomain(SchemaTableNames.EffectDef, targetId) ?? "unknown-effect-owner";
                default:
                    return "external-domain";
            }
        }

        /// <summary>
        /// 도메인 staging 문서 집합을 검증한다.
        /// 공식 등록표(<paramref name="officialRegistry"/>)에 등록된 타 도메인 ID만 <see cref="StagingReferenceStatus.TrackedPendingExternal"/>로 추적하며,
        /// 미등록 ID·동일 도메인 누락·종류 불일치·소유권 충돌·중복 ID·의미 규칙 위반은 모두 실패 처리한다.
        /// </summary>
        public static CatalogStagingValidationResult Validate(
            IReadOnlyList<CatalogStagingDocument> documents,
            IReadOnlyDictionary<string, StaticContentKind> officialRegistry)
        {
            var errors = new List<DataValidationError>();
            var pendingExternals = new List<StagingPendingExternalReference>();
            int resolvedInternalCount = 0;

            if (documents == null || documents.Count == 0)
            {
                errors.Add(new DataValidationError("", "", "documents", SchemaErrorKind.MissingRequiredField, "0", "검증할 staging 문서가 비어 있습니다."));
                return new CatalogStagingValidationResult(errors, pendingExternals, 0);
            }

            var registry = officialRegistry ?? new Dictionary<string, StaticContentKind>(StringComparer.Ordinal);
            var seenDomainFiles = new HashSet<string>(StringComparer.Ordinal);
            var globalIdOwners = new Dictionary<string, (string domain, string table, StaticContentKind kind)>(StringComparer.Ordinal);
            var tableRowsById = new Dictionary<string, Dictionary<string, (string domain, DataRow row)>>(StringComparer.Ordinal);
            var effectRowsById = new Dictionary<string, DataRow>(StringComparer.Ordinal);
            var effectKindsById = new Dictionary<string, string>(StringComparer.Ordinal);

            // 1차 패스: 도메인명, 허용 테이블, 행 소유권, 필수 필드(id/displayName/kind), 중복 ID 검증
            foreach (var doc in documents)
            {
                if (doc == null || string.IsNullOrWhiteSpace(doc.DomainFileName))
                {
                    errors.Add(new DataValidationError("", "", "domainFileName", SchemaErrorKind.MissingRequiredField, "", "staging 도메인 파일명이 비어 있습니다."));
                    continue;
                }
                if (!DomainSpecs.TryGetValue(doc.DomainFileName, out var spec))
                {
                    errors.Add(new DataValidationError("", doc.DomainFileName, "domainFileName", SchemaErrorKind.UnsupportedContent, doc.DomainFileName,
                        "RD-18 §16.1에 승인되지 않은 staging 도메인 파일명입니다."));
                    continue;
                }
                if (!seenDomainFiles.Add(doc.DomainFileName))
                {
                    errors.Add(new DataValidationError("", doc.DomainFileName, "domainFileName", SchemaErrorKind.DuplicateId, doc.DomainFileName,
                        "동일한 staging 도메인 파일이 중복 전달되었습니다."));
                    continue;
                }
                if (doc.Tables.Count == 0)
                {
                    errors.Add(new DataValidationError("", doc.DomainFileName, "tables", SchemaErrorKind.MissingRequiredField, "0",
                        "staging 문서에 논리 테이블이 없습니다."));
                    continue;
                }

                foreach (var kv in doc.Tables)
                {
                    string table = kv.Key;
                    if (!spec.AllowedTables.Contains(table))
                    {
                        errors.Add(new DataValidationError(table, doc.DomainFileName, "table", SchemaErrorKind.RuleInvariantViolation, table,
                            $"도메인 '{doc.DomainFileName}'({spec.IssueId})는 테이블 '{table}'의 소유권이 없습니다 (RD-18 §16.1)."));
                        continue;
                    }

                    if (!tableRowsById.TryGetValue(table, out var indexed))
                        tableRowsById[table] = indexed = new Dictionary<string, (string, DataRow)>(StringComparer.Ordinal);

                    foreach (var row in kv.Value)
                    {
                        if (!TryReadRequiredString(table, "<row>", row, "id", errors, out string id))
                            continue;
                        TryReadRequiredString(table, id, row, "displayName", errors, out _);
                        TryReadRequiredString(table, id, row, "kind", errors, out string kind);

                        if (IsLegacyOrForbiddenId(id))
                        {
                            errors.Add(new DataValidationError(table, id, "id", SchemaErrorKind.UnsupportedContent, id,
                                $"레거시 또는 금지 ID('{id}')는 공식 staging에 포함할 수 없습니다 (RD-18 §2·§4)."));
                            continue;
                        }

                        if (table != SchemaTableNames.EffectDef && row.ContainsColumn("branches"))
                        errors.Add(new DataValidationError(table, id, "branches", SchemaErrorKind.RuleInvariantViolation,
                            "", "branches는 Composite EffectDef 전용 필드입니다."));

                    string expectedOwner = ResolveRowOwnerDomain(table, id);
                        if (expectedOwner != null && !string.Equals(expectedOwner, doc.DomainFileName, StringComparison.Ordinal))
                        {
                            errors.Add(new DataValidationError(table, id, "ownerDomain", SchemaErrorKind.RuleInvariantViolation, doc.DomainFileName,
                                $"행 '{table}/{id}'는 '{expectedOwner}' 소유이며 '{doc.DomainFileName}'에서 정의할 수 없습니다 (RD-18 §16.1)."));
                            continue;
                        }

                        if (indexed.TryGetValue(id, out var existingInTable))
                        {
                            errors.Add(new DataValidationError(table, id, "id", SchemaErrorKind.DuplicateId, id,
                                $"동일 테이블 '{table}'에 중복 ID '{id}'가 존재합니다 ({existingInTable.domain} vs {doc.DomainFileName})."));
                            continue;
                        }

                        if (globalIdOwners.TryGetValue(id, out var existingGlobal))
                        {
                            errors.Add(new DataValidationError(table, id, "id", SchemaErrorKind.DuplicateId, id,
                                $"전역 중복 ID '{id}' 충돌 ({existingGlobal.domain}/{existingGlobal.table} vs {doc.DomainFileName}/{table})."));
                            continue;
                        }

                        var staticKind = StaticKindFor(table, kind);
                        indexed[id] = (doc.DomainFileName, row);
                        if (staticKind.HasValue)
                            globalIdOwners[id] = (doc.DomainFileName, table, staticKind.Value);
                        if (table == SchemaTableNames.EffectDef)
                        {
                            effectRowsById[id] = row;
                            if (!string.IsNullOrEmpty(kind)) effectKindsById[id] = kind;
                        }
                    }
                }
            }

            // 2차 패스: 도메인별 스키마, 클래스 시작 유물 연결, 유물 16종 공식 의미 규칙 및 내부·외부 참조 3상태 검증
            ValidateStagingClasses(tableRowsById, globalIdOwners, registry, errors, pendingExternals, ref resolvedInternalCount);

            if (tableRowsById.TryGetValue(SchemaTableNames.EffectDef, out var effects))
            {
                foreach (var kv in effects)
                {
                    ValidateStagingEffect(kv.Value.domain, kv.Key, kv.Value.row, tableRowsById, globalIdOwners, registry,
                        errors, pendingExternals, ref resolvedInternalCount);
                }
            }

            if (tableRowsById.TryGetValue(SchemaTableNames.RelicDef, out var relics))
            {
                foreach (var kv in relics)
                {
                    ValidateStagingRelic(kv.Value.domain, kv.Key, kv.Value.row, effectRowsById, effectKindsById, globalIdOwners, registry, errors, pendingExternals, ref resolvedInternalCount);
                }
            }

            if (tableRowsById.TryGetValue(SchemaTableNames.PoolDef, out var pools))
            {
                tableRowsById.TryGetValue(SchemaTableNames.RelicDef, out var loadedRelicsForPool);
                foreach (var kv in pools)
                {
                    ValidateStagingPool(kv.Value.domain, kv.Key, kv.Value.row, loadedRelicsForPool, globalIdOwners, registry, errors, pendingExternals, ref resolvedInternalCount);
                }
            }

            // RD-18 §6·§7·§11·§16.2 (FIX-QA-05 #379, IMP-042 PM-CHECK-01 이행): 상태이상·층 효과·노드 버프 행.
            // Python check_catalog_staging.validate_status_buff_rows와 같은 판정이며 참조는 CheckReference 3상태를 그대로 쓴다.
            ValidateStagingStatusBuffRows(tableRowsById, effectRowsById, globalIdOwners, registry, errors, pendingExternals, ref resolvedInternalCount);

            if (tableRowsById.TryGetValue(SchemaTableNames.CardDef, out var cards))
            {
                foreach (var kv in cards)
                {
                    ValidateStagingCard(kv.Value.domain, kv.Key, kv.Value.row, globalIdOwners, registry, errors, pendingExternals, ref resolvedInternalCount);
                }
            }

            if (tableRowsById.TryGetValue(SchemaTableNames.AllyMonsterDef, out var monsters))
            {
                foreach (var kv in monsters)
                {
                    ValidateStagingAllyMonster(kv.Value.domain, kv.Key, kv.Value.row, globalIdOwners, registry, errors, pendingExternals, ref resolvedInternalCount);
                }
            }

            // RD-18 §6.12 (IMP-041A D-1·D-2·FIX-01~05): 일반·정예 적 행 — 능력치, 효과·소환 참조, 공식 20종 고정, 공식 ID 공간 미등록 거부
            if (tableRowsById.TryGetValue(SchemaTableNames.EnemyDef, out var enemies))
            {
                foreach (var kv in enemies)
                {
                    ValidateStagingEnemy(kv.Value.domain, kv.Key, kv.Value.row, globalIdOwners, registry, errors, pendingExternals, ref resolvedInternalCount);
                }
            }

            // RD-18 §6.13 (IMP-041B FIX-01~06·PM-01~02): 공식 BossPatternDef 5종·steps[] 중첩 참조·1:1 연결·소환/저주 검증
            tableRowsById.TryGetValue(SchemaTableNames.BossPatternDef, out var bossPatterns);
            if (bossPatterns != null)
            {
                var seenBossIds = new HashSet<string>(StringComparer.Ordinal);
                foreach (var kv in bossPatterns)
                {
                    var row = kv.Value.row;
                    var refs = new List<(string field, string targetId, StaticContentKind kind)>();
                    var handlers = new List<(string field, string handlerId)>();
                    BossPatternDataSchema.ValidateBossPatternRow(kv.Key, row, rejectUnregistered: true, refs, handlers, errors);
                    foreach (var (field, targetId, kind) in refs)
                    {
                        CheckReference(kv.Value.domain, SchemaTableNames.BossPatternDef, kv.Key, field, targetId, kind,
                            globalIdOwners, registry, errors, pendingExternals, ref resolvedInternalCount);
                        if (field == "bossId")
                        {
                            if (!seenBossIds.Add(targetId))
                                errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, kv.Key, "bossId", SchemaErrorKind.DuplicateId, targetId,
                                    $"bossId '{targetId}'가 다른 BossPatternDef와 중복됩니다 (1:1 연결, RD-18 §6.13 FIX-01)."));
                            if (enemies != null && enemies.TryGetValue(targetId, out var bossRow) && bossRow.row.Str("kind") != "Boss")
                                errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, kv.Key, "bossId", SchemaErrorKind.ReferenceKindMismatch, targetId,
                                    $"bossId는 Boss 종류의 EnemyDef여야 합니다 (실제: {bossRow.row.Str("kind")})."));
                        }
                        else if (field.EndsWith(".spawnEnemyId", StringComparison.Ordinal))
                        {
                            if (enemies != null && enemies.TryGetValue(targetId, out var spawnRow) && spawnRow.row.Str("kind") != "Normal")
                                errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, kv.Key, field, SchemaErrorKind.ReferenceKindMismatch, targetId,
                                    $"보스 소환 대상은 Normal 종류의 EnemyDef여야 합니다 (실제: {spawnRow.row.Str("kind")}, RD-18 §6.13 FIX-04)."));
                        }
                        else if (field.EndsWith(".curseCardId", StringComparison.Ordinal))
                        {
                            if (cards != null && cards.TryGetValue(targetId, out var cRow))
                                CompositeEffectSchema.ValidateCurseCardTarget(SchemaTableNames.BossPatternDef, kv.Key, targetId, cRow.row, errors);
                        }
                    }
                    DataSchemaContentRules.ValidateBossPatternContent(kv.Key, row, errors);
                }
            }

            // RD-18 §6.14 (IMP-041C FIX-01·03~05): 공식 EncounterDef 25종 — 자료형·편성 구조·생성 제한·정확값·미등록 거부(전체 카탈로그와 같은 판정)와
            // enemyIds/queueEnemyIds 모든 원소의 EnemyDef 참조 3상태(발생 횟수 단위, 원소 위치 field). 적 종류·제한 교차 규칙은 대상 EnemyDef가 적재된 원소만 판정한다.
            tableRowsById.TryGetValue(SchemaTableNames.EncounterDef, out var encounters);
            if (encounters != null)
            {
                DataRow LoadedEnemy(string enemyId) => enemies != null && enemies.TryGetValue(enemyId, out var e) ? e.row : null;
                foreach (var kv in encounters)
                {
                    EncounterDataSchema.ValidateEncounterRow(kv.Key, kv.Value.row, checkOfficial: true, LoadedEnemy, errors, out var enemyIds, out var queueIds);
                    foreach (var (field, list) in new[] { ("enemyIds", enemyIds), ("queueEnemyIds", queueIds) })
                        if (list != null)
                            for (int i = 0; i < list.Count; i++)
                                CheckReference(kv.Value.domain, SchemaTableNames.EncounterDef, kv.Key, $"{field}[{i}]", list[i], StaticContentKind.Enemy,
                                    globalIdOwners, registry, errors, pendingExternals, ref resolvedInternalCount);
                    DataSchemaContentRules.ValidateEncounterContent(kv.Key, kv.Value.row, kv.Value.row.Str("kind"), errors);
                }
            }

            // RD-18 §6.16 (IMP-043B D-01·D-02·D-03·FIX-05): 공식 EventDef 8종·MapSlotTemplate 45칸 — 선언 구조·정확값·미등록 거부(전체 카탈로그와 같은 판정)와
            // 선택지 참조(PoolDef·Curse CardDef·ENC.F{floor}.N3를 적격 층으로 펼친 EncounterDef)·칸 encounterId 참조 3상태(발생 횟수 단위).
            tableRowsById.TryGetValue(SchemaTableNames.EventDef, out var events);
            if (events != null)
                foreach (var kv in events)
                {
                    var refs = new List<(string field, string targetId, StaticContentKind kind)>();
                    RunEventDataSchema.ValidateEventRow(kv.Key, kv.Value.row, checkOfficial: true, errors, refs);
                    foreach (var r in refs)
                        CheckReference(kv.Value.domain, SchemaTableNames.EventDef, kv.Key, r.field, r.targetId, r.kind,
                            globalIdOwners, registry, errors, pendingExternals, ref resolvedInternalCount);
                    if (kv.Value.row.TryGetRaw("nodeBuffPoolId", out object nb) && nb is string nbs && nbs.Length > 0)
                        CheckReference(kv.Value.domain, SchemaTableNames.EventDef, kv.Key, "nodeBuffPoolId", nbs, StaticContentKind.Pool,
                            globalIdOwners, registry, errors, pendingExternals, ref resolvedInternalCount);
                }
            tableRowsById.TryGetValue(SchemaTableNames.MapSlotTemplate, out var slots);
            if (slots != null)
                foreach (var kv in slots)
                {
                    RunEventDataSchema.ValidateMapSlotRow(kv.Key, kv.Value.row, checkOfficial: true, errors);
                    if (kv.Value.row.TryGetRaw("encounterId", out object enc) && enc is string encId && encId.Length > 0)
                        CheckReference(kv.Value.domain, SchemaTableNames.MapSlotTemplate, kv.Key, "encounterId", encId, StaticContentKind.Encounter,
                            globalIdOwners, registry, errors, pendingExternals, ref resolvedInternalCount);
                }

            tableRowsById.TryGetValue(SchemaTableNames.AllyMonsterDef, out var loadedMonsters);
            string MonsterKind(string monsterId) =>
                loadedMonsters != null && loadedMonsters.TryGetValue(monsterId, out var m) ? m.row.Str("kind") : null;

            // RD-18 §16.2 (IMP-040B): 융합 레시피 행 — 재료·결과 참조, 재료 A≠B, 재료는 융합 결과가 아니고 결과는 Fusion
            if (tableRowsById.TryGetValue(SchemaTableNames.FusionRecipeDef, out var recipes))
            {
                foreach (var kv in recipes)
                {
                    foreach (string field in new[] { "materialAId", "materialBId", "resultMonsterId" })
                        if (TryReadRequiredString(SchemaTableNames.FusionRecipeDef, kv.Key, kv.Value.row, field, errors, out string target))
                            CheckReference(kv.Value.domain, SchemaTableNames.FusionRecipeDef, kv.Key, field, target, StaticContentKind.AllyMonster,
                                globalIdOwners, registry, errors, pendingExternals, ref resolvedInternalCount);
                    string result = kv.Value.row.TryGetRaw("resultMonsterId", out object rawResult) ? rawResult as string : null;
                    string resultKind = string.IsNullOrEmpty(result) ? null : MonsterKind(result);
                    if (resultKind != null && resultKind != "Fusion")
                        errors.Add(new DataValidationError(SchemaTableNames.FusionRecipeDef, kv.Key, "resultMonsterId", SchemaErrorKind.ReferenceKindMismatch, result,
                            $"융합 결과는 Fusion 종류의 AllyMonsterDef여야 합니다 (실제: {resultKind})."));
                    MonsterTraitSchema.ValidateFusionRecipeRelation(kv.Key, kv.Value.row, MonsterKind, errors);
                }
            }

            // RD-18 §5·§6.7·§16.2 (IMP-040C): 진화 경로 행 — 출발·결과 참조, 단일 결과(toMonsterId·weight)와 outcomes 배타, 단계 정보, 공식 경로 결합
            if (tableRowsById.TryGetValue(SchemaTableNames.EvolutionPathDef, out var evolutionPaths))
            {
                foreach (var kv in evolutionPaths)
                {
                    var row = kv.Value.row;
                    if (row.Str("kind") != "Evolution")
                        errors.Add(new DataValidationError(SchemaTableNames.EvolutionPathDef, kv.Key, "kind", SchemaErrorKind.InvalidEnum, row.Str("kind") ?? "",
                            "EvolutionPathDef.kind는 Evolution이어야 합니다 (RD-18 §5)."));
                    if (TryReadRequiredString(SchemaTableNames.EvolutionPathDef, kv.Key, row, "fromMonsterId", errors, out string from))
                        CheckReference(kv.Value.domain, SchemaTableNames.EvolutionPathDef, kv.Key, "fromMonsterId", from, StaticContentKind.AllyMonster,
                            globalIdOwners, registry, errors, pendingExternals, ref resolvedInternalCount);
                    if (!row.ContainsColumn("outcomes"))
                    {
                        if (TryReadRequiredString(SchemaTableNames.EvolutionPathDef, kv.Key, row, "toMonsterId", errors, out string to))
                            CheckReference(kv.Value.domain, SchemaTableNames.EvolutionPathDef, kv.Key, "toMonsterId", to, StaticContentKind.AllyMonster,
                                globalIdOwners, registry, errors, pendingExternals, ref resolvedInternalCount);
                        TryReadRequiredInt(SchemaTableNames.EvolutionPathDef, kv.Key, row, "weight", 1, int.MaxValue, errors, out _);
                    }
                    foreach (var (field, target) in MonsterTraitSchema.ValidateEvolutionPathRow(kv.Key, row, MonsterKind, errors))
                        CheckReference(kv.Value.domain, SchemaTableNames.EvolutionPathDef, kv.Key, field, target, StaticContentKind.AllyMonster,
                            globalIdOwners, registry, errors, pendingExternals, ref resolvedInternalCount);
                }
            }

            ValidateCardPermissions(tableRowsById, errors);
            TrapDataSchema.ValidateReferences(table => tableRowsById.TryGetValue(table, out var stagedRows)
                ? stagedRows.Select(kv => new KeyValuePair<string, DataRow>(kv.Key, kv.Value.row))
                : Enumerable.Empty<KeyValuePair<string, DataRow>>(), errors);
            // RD-18 §6.2·§6.4·§6.6 FIX-06: 스킬 전용 복합 효과(F7·F10~F13·F16·F17)는 7개 효과 참조 테이블 전체에서 스킬 카드 effectId 단독만 허용한다.
            foreach (string table in CompositeEffectSchema.AllEffectReferenceTables)
                if (tableRowsById.TryGetValue(table, out var sourceRows))
                    foreach (var kv in sourceRows)
                    {
                        CompositeEffectSchema.ValidateSkillOnlyReferences(table, kv.Key, kv.Value.row, effectRowsById, errors);
                        // RD-18 §6.10 FIX-05: 공용·저주 카드 효과는 CardDef만 참조한다.
                        CompositeEffectSchema.ValidateCommonEffectReferences(table, kv.Key, kv.Value.row, errors);
                        // RD-18 §6.12 (IMP-041A D-1): 적 효과 EFF.ENE.*는 EnemyDef만 참조한다.
                        EnemyDataSchema.ValidateEnemyEffectReferences(table, kv.Key, kv.Value.row, errors);
                        // RD-18 §6.13 (IMP-041B FIX-06): 보스 효과 EFF.BOSS.*는 BossPatternDef만 참조한다.
                        BossPatternDataSchema.ValidateBossEffectReferences(table, kv.Key, kv.Value.row, errors);
                    }
            // RD-18 §6.12 (IMP-041A D-1): 적 전용 새 필드는 EnemyDef 밖 모든 테이블에서 금지
            foreach (var table in tableRowsById)
                foreach (var kv in table.Value)
                {
                    EnemyDataSchema.ValidateFieldPlacement(table.Key, kv.Key, kv.Value.row, errors);
                    BossPatternDataSchema.ValidateFieldPlacement(table.Key, kv.Key, kv.Value.row, errors);
                }
            // RD-18 §6.12 (IMP-041A FIX-06): 소유 도메인 enemies.xlsx가 적재되면 공식 20종·효과 6종이 모두 있어야 한다 (행 삭제·ID 변조 우회 차단).
            if (seenDomainFiles.Contains(EnemyDataSchema.EnemyDomain))
                EnemyDataSchema.ValidateOfficialPresence(
                    enemies != null ? (ICollection<string>)enemies.Keys : Array.Empty<string>(),
                    effects != null ? (ICollection<string>)effects.Keys : Array.Empty<string>(), fullCatalog: false, errors);
            // RD-18 §6.13 (IMP-041B FIX-01): 소유 도메인 bosses.xlsx가 적재되면 공식 보스 5종·패턴 5종·효과 2종이 모두 있어야 한다.
            if (seenDomainFiles.Contains(BossPatternDataSchema.BossDomain))
                BossPatternDataSchema.ValidateOfficialPresence(
                    enemies != null ? (ICollection<string>)enemies.Keys : Array.Empty<string>(),
                    bossPatterns != null ? (ICollection<string>)bossPatterns.Keys : Array.Empty<string>(),
                    effects != null ? (ICollection<string>)effects.Keys : Array.Empty<string>(), fullCatalog: false, errors);
            // RD-18 §6.14 (IMP-041C FIX-05): 소유 도메인 encounters.xlsx가 적재되면 공식 인카운터 25종이 모두 있어야 한다 (미적재 staging은 강제하지 않는다).
            if (seenDomainFiles.Contains(EncounterDataSchema.EncounterDomain))
                EncounterDataSchema.ValidateOfficialPresence(
                    encounters != null ? (ICollection<string>)encounters.Keys : Array.Empty<string>(), fullCatalog: false, errors);
            // RD-18 §6.16 (IMP-043B FIX-05): 소유 도메인 run-events.xlsx가 적재되면 공식 이벤트 8종(층별 6종·가중치 합 100)과 칸 템플릿 45칸이 모두 있어야 한다.
            if (seenDomainFiles.Contains(RunEventDataSchema.RunEventDomain))
            {
                RunEventDataSchema.ValidateOfficialEventPresence(
                    events != null ? events.ToDictionary(kv => kv.Key, kv => kv.Value.row, StringComparer.Ordinal) : new Dictionary<string, DataRow>(StringComparer.Ordinal), errors);
                RunEventDataSchema.ValidateOfficialSlotPresence(
                    slots != null ? (ICollection<string>)slots.Keys : Array.Empty<string>(), errors);
            }
            ValidateCardPoolPermissions(tableRowsById, errors);
            ValidateCurseCardIds(tableRowsById, globalIdOwners, registry, errors, pendingExternals, ref resolvedInternalCount);

            // RD-18 §6.3: 몬스터 특성 교차 규칙. 미참조 효과는 같은 클래스 카드 도메인을 함께 검증할 때만 오류다.
            IReadOnlyDictionary<string, DataRow> RowsOf(string table) =>
                tableRowsById.TryGetValue(table, out var rows)
                    ? rows.ToDictionary(kv => kv.Key, kv => kv.Value.row, StringComparer.Ordinal)
                    : new Dictionary<string, DataRow>(StringComparer.Ordinal);
            MonsterTraitSchema.Validate(RowsOf(SchemaTableNames.CardDef), RowsOf(SchemaTableNames.AllyMonsterDef), RowsOf(SchemaTableNames.EffectDef),
                owner => MonsterTraitSchema.MonsterCardDomains.TryGetValue(owner, out string cardDomain) && seenDomainFiles.Contains(cardDomain), errors,
                RowsOf(SchemaTableNames.RelicDef), RowsOf(SchemaTableNames.NodeBuffDef),
                RowsOf(SchemaTableNames.FloorEffectDef), RowsOf(SchemaTableNames.EnemyDef), RowsOf(SchemaTableNames.BossPatternDef));
            // RD-18 §5 D1 (IMP-040B): 원소 변환 형태 카드의 몬스터 원소 = 시작 스킬 분기 원소 (카드·몬스터가 적재된 경우)
            MonsterTraitSchema.ValidateElementForms(RowsOf(SchemaTableNames.CardDef), RowsOf(SchemaTableNames.AllyMonsterDef), RowsOf(SchemaTableNames.EffectDef), errors);
            // RD-18 §6.7 (IMP-040C FIX-03·06): 진화 경로 간 관계·Evolution 몬스터 카드 금지·활성화 경로·공유 키 결합
            MonsterTraitSchema.ValidateEvolutionRelations(RowsOf(SchemaTableNames.EvolutionPathDef), RowsOf(SchemaTableNames.AllyMonsterDef),
                RowsOf(SchemaTableNames.CardDef), RowsOf(SchemaTableNames.EffectDef), errors);

            // F89 / FIX-10A (IMP-041C FIX-02·PM-06): 배치 원본 encounters.xlsx가 적재되면 전체 카탈로그와 같은 AllAoE × 실제 배치 층 교차 검증을
            // 적재된 EnemyDef·BossPatternDef(steps[*]·phase2 포함)에 수행한다. 미적재 부분 staging은 기존 PendingExternal 계약을 유지한다.
            if (seenDomainFiles.Contains(EncounterDataSchema.EncounterDomain))
                DataSchemaContentRules.ValidateAllAoEPlacementCrossCheck(
                    RowsOf(SchemaTableNames.EnemyDef), RowsOf(SchemaTableNames.BossPatternDef), RowsOf(SchemaTableNames.EncounterDef), errors);

            // RD-18 §16.2·§6.11 (IMP-040E FIX-06·08): TrackedPendingExternal은 미적재 도메인 소유 참조만이다.
            // 소유 도메인이 함께 적재됐는데 대상 행이 없으면 InvalidReference다 (공식 행 삭제·ID 변조 우회 차단).
            foreach (var pending in pendingExternals.Where(p => seenDomainFiles.Contains(p.OwnerDomain)).ToList())
            {
                errors.Add(new DataValidationError(pending.SourceTable, pending.SourceId, pending.Field, SchemaErrorKind.MissingReference, pending.TargetId,
                    $"소유 도메인 '{pending.OwnerDomain}'이 적재되었으나 참조 대상 '{pending.TargetId}'({pending.ExpectedKind})이 없습니다 (InvalidReference, RD-18 §16.2)."));
                pendingExternals.Remove(pending);
            }

            return new CatalogStagingValidationResult(errors, pendingExternals, resolvedInternalCount);
        }

        private static void ValidateStagingEffect(
            string domain,
            string id,
            DataRow row,
            Dictionary<string, Dictionary<string, (string domain, DataRow row)>> tableRowsById,
            Dictionary<string, (string domain, string table, StaticContentKind kind)> globalIdOwners,
            IReadOnlyDictionary<string, StaticContentKind> registry,
            List<DataValidationError> errors,
            List<StagingPendingExternalReference> pendingExternals,
            ref int resolvedInternalCount)
        {
            if (!row.TryGetRaw("kind", out object rawKind) || !(rawKind is string kind) || string.IsNullOrWhiteSpace(kind))
                return;

            // RD-18 §6.7 (IMP-040C FIX-01·03·05): 공식 BEA 몬스터 특성 형태와 공유 키 (복합 효과 포함)
            MonsterTraitSchema.ValidateBeaEffectContract(id, row, errors);
            // RD-18 §6.9 (IMP-040D FIX-01·02·04·06·D-3): 공식 HOL 몬스터 특성 16종 고정 검증 및 부활 이벤트 트리거 HOL 소유 제한
            MonsterTraitSchema.ValidateHolEffectContract(id, row, errors);
            // RD-18 §6.11 (IMP-040E D-1~D-3·FIX-02): 공식 공용 몬스터 특성 4종 고정 검증 및 공용 전용 대상 범위 차용 금지
            MonsterTraitSchema.ValidateCommonMonsterEffectContract(id, row, errors);
            // RD-18 §6.12 (IMP-041A D-1·D-3·FIX-06·07): 공식 적 효과 6종 고정 검증, 적 전용 어휘·floorEffectId 차용 금지
            EnemyDataSchema.ValidateEnemyEffectContract(id, row, errors);
            // RD-18 §6.13 (IMP-041B FIX-05): 공식 보스 효과 2종 고정 검증 및 B5 전용 어휘 3종 소유권 제한
            BossPatternDataSchema.ValidateBossEffectContract(id, row, errors);
            // RD-18 §6.8 (IMP-039D D-1·FIX-01~04): SelectedHealableAlly Heal 전용 검사 및 공식 HOL 효과 16종 고정 검증
            CompositeEffectSchema.ValidateOfficialHolEffectContract(id, row, errors);
            // RD-18 §6.10 (IMP-039E FIX-04·08·D-1~3): 공식 공용·저주 효과 21종 고정 검증 (단일·복합)
            CompositeEffectSchema.ValidateOfficialCommonEffectContract(id, row, errors);
            // DR-03 (IMP-093): 함정 효과 10종과 함정 전용 대상
            TrapDataSchema.ValidateEffect(id, row, errors);
            foreach (var reference in CompositeEffectSchema.Validate(id, row, errors))
            {
                CheckReference(domain, SchemaTableNames.EffectDef, id, reference.field, reference.id, reference.kind,
                    globalIdOwners, registry, errors, pendingExternals, ref resolvedInternalCount);
                if (reference.kind == StaticContentKind.Card && tableRowsById.TryGetValue(SchemaTableNames.CardDef, out var cards) &&
                    cards.TryGetValue(reference.id, out var card) && card.row.Str("kind") != "Monster")
                    errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, reference.field,
                        SchemaErrorKind.ReferenceKindMismatch, reference.id, "몬스터 카드가 필요합니다."));
            }
            if (kind == "Composite")
            {
                if (domain == RelicsDomainFile)
                    errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "kind",
                        SchemaErrorKind.RuleInvariantViolation, kind, "유물은 복합 효과를 사용할 수 없습니다."));
                return;
            }

            if (!DataSchemaValidator.IsApprovedEffectKind(kind))
            {
                errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "kind", SchemaErrorKind.InvalidEnum, kind,
                    $"승인되지 않은 EffectDef.kind '{kind}'입니다 (RD-18 §6·§16.3)."));
            }

            ValidateLimitFields(SchemaTableNames.EffectDef, id, row, errors, requireSuccessRuleWhenLimited: false);
            MonsterTraitSchema.ValidateEffectFields(id, row, errors);

            string appMode = "Grant";
            if (row.ContainsColumn("applicationMode"))
            {
                if (TryReadRequiredString(SchemaTableNames.EffectDef, id, row, "applicationMode", errors, out string parsedMode))
                {
                    if (!DataSchemaValidator.IsApprovedApplicationMode(parsedMode))
                    {
                        errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "applicationMode", SchemaErrorKind.InvalidEnum, parsedMode,
                            "허용되지 않은 applicationMode입니다 (Grant/ModifyDelta)."));
                    }
                    else
                    {
                        appMode = parsedMode;
                    }
                }
            }

            int? parsedAmount = null;
            if (row.ContainsColumn("amount") && TryReadRequiredInt(SchemaTableNames.EffectDef, id, row, "amount", 0, int.MaxValue, errors, out int amt))
                parsedAmount = amt;

            int? parsedMinFinal = null;
            if (row.ContainsColumn("minFinalDamage") && TryReadRequiredInt(SchemaTableNames.EffectDef, id, row, "minFinalDamage", 1, int.MaxValue, errors, out int mfd))
                parsedMinFinal = mfd;

            int? parsedDrawnCostRed = null;
            if (row.ContainsColumn("drawnCardCostReduction"))
            {
                if (kind != "Draw")
                    errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "drawnCardCostReduction", SchemaErrorKind.ForbiddenField, kind,
                        "drawnCardCostReduction은 Draw 효과 전용 필드입니다 (RD-18 §18(10))."));
                if (TryReadRequiredInt(SchemaTableNames.EffectDef, id, row, "drawnCardCostReduction", 1, int.MaxValue, errors, out int dcr))
                    parsedDrawnCostRed = dcr;
            }

            int? parsedHpNum = null;
            int? parsedHpDen = null;
            bool hasHpNum = row.ContainsColumn("hpThresholdNumerator");
            bool hasHpDen = row.ContainsColumn("hpThresholdDenominator");
            if (hasHpNum || hasHpDen)
            {
                if (!hasHpNum)
                    errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "hpThresholdNumerator", SchemaErrorKind.MissingRequiredField, "",
                        "hpThresholdDenominator를 지정하면 hpThresholdNumerator가 필수입니다 (RD-18 §18(10))."));
                if (!hasHpDen)
                    errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "hpThresholdDenominator", SchemaErrorKind.MissingRequiredField, "",
                        "hpThresholdNumerator를 지정하면 hpThresholdDenominator가 필수입니다 (RD-18 §18(10))."));
                if (hasHpNum && TryReadRequiredInt(SchemaTableNames.EffectDef, id, row, "hpThresholdNumerator", 1, int.MaxValue, errors, out int hn))
                    parsedHpNum = hn;
                if (hasHpDen && TryReadRequiredInt(SchemaTableNames.EffectDef, id, row, "hpThresholdDenominator", 2, int.MaxValue, errors, out int hd))
                    parsedHpDen = hd;
                if (parsedHpNum.HasValue && parsedHpDen.HasValue && parsedHpNum.Value >= parsedHpDen.Value)
                    errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "hpThresholdNumerator", SchemaErrorKind.OutOfRange, $"{parsedHpNum}/{parsedHpDen}",
                        "hpThresholdNumerator는 hpThresholdDenominator보다 작아야 합니다 (RD-18 §18(10))."));
            }

            string overflow = null;
            if (row.ContainsColumn("overflow"))
            {
                if (kind != "Heal")
                    errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "overflow", SchemaErrorKind.ForbiddenField, kind,
                        "overflow는 Heal 효과 전용 필드입니다 (RD-18 §18(10))."));
                if (TryReadRequiredString(SchemaTableNames.EffectDef, id, row, "overflow", errors, out overflow) && overflow != "Shield")
                    errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "overflow", SchemaErrorKind.InvalidEnum, overflow,
                        "overflow는 'Shield'만 허용됩니다 (RD-18 §18(10))."));
            }

            string triggerEvent = null;
            if (row.ContainsColumn("triggerEvent"))
                TryReadRequiredString(SchemaTableNames.EffectDef, id, row, "triggerEvent", errors, out triggerEvent);

            string targetScope = null;
            if (row.ContainsColumn("targetScope"))
                TryReadRequiredString(SchemaTableNames.EffectDef, id, row, "targetScope", errors, out targetScope);

            string sourceFilter = null;
            if (row.ContainsColumn("sourceFilter"))
                TryReadRequiredString(SchemaTableNames.EffectDef, id, row, "sourceFilter", errors, out sourceFilter);

            if (kind == "IncomingFlatReduction" && !row.ContainsColumn("minFinalDamage"))
            {
                errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "minFinalDamage", SchemaErrorKind.MissingRequiredField, "",
                    "IncomingFlatReduction 효과는 최소 피해 하한(minFinalDamage >= 1)이 필수입니다 (RD-17 B01, RD-18 §16.3)."));
            }

            string statusId = null;
            if (row.ContainsColumn("statusId") && TryReadRequiredString(SchemaTableNames.EffectDef, id, row, "statusId", errors, out statusId))
            {
                CheckReference(domain, SchemaTableNames.EffectDef, id, "statusId", statusId, StaticContentKind.Status, globalIdOwners, registry, errors, pendingExternals, ref resolvedInternalCount);
            }
            // RD-18 §6.12 (IMP-041A D-3): 적 효과의 성전 압박 연결 (FloorEffectDef 참조, 미적재면 TrackedPendingExternal)
            if (row.ContainsColumn("floorEffectId") && TryReadRequiredString(SchemaTableNames.EffectDef, id, row, "floorEffectId", errors, out string floorEffectId))
            {
                CheckReference(domain, SchemaTableNames.EffectDef, id, "floorEffectId", floorEffectId, StaticContentKind.FloorEffect, globalIdOwners, registry, errors, pendingExternals, ref resolvedInternalCount);
            }

            if (row.ContainsColumn("tokenId"))
            {
                if (kind != "CreateToken")
                    errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "tokenId", SchemaErrorKind.ForbiddenField, kind,
                        "tokenId는 CreateToken 전용 필드입니다 (RD-18 §5)."));
                else if (TryReadRequiredString(SchemaTableNames.EffectDef, id, row, "tokenId", errors, out string tokenId))
                    CheckReference(domain, SchemaTableNames.EffectDef, id, "tokenId", tokenId, StaticContentKind.Token, globalIdOwners, registry, errors, pendingExternals, ref resolvedInternalCount);
            }
            else if (kind == "CreateToken")
            {
                errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "tokenId", SchemaErrorKind.MissingRequiredField, "",
                    "CreateToken 효과는 tokenId가 필수입니다 (RD-18 §5)."));
            }

            string curseId = null;
            if (row.ContainsColumn("curseCardId") && TryReadRequiredString(SchemaTableNames.EffectDef, id, row, "curseCardId", errors, out curseId))
            {
                CheckReference(domain, SchemaTableNames.EffectDef, id, "curseCardId", curseId, StaticContentKind.Card, globalIdOwners, registry, errors, pendingExternals, ref resolvedInternalCount);
                if (curseId != SchemaInvariants.BattleGeneratedCurseId)
                {
                    errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "curseCardId", SchemaErrorKind.RuleInvariantViolation, curseId,
                        $"전투 생성 저주는 {SchemaInvariants.BattleGeneratedCurseId}만 허용됩니다 (RD-18 §11)."));
                }
            }

            // PM-CHECK-03: 공식 유물 12종 EffectDef 의미 검증 (kind, applicationMode, amount, triggerEvent, targetScope, sourceFilter, 참조 ID, minFinalDamage)
            if (OfficialRelicSpecsByEffect.TryGetValue(id, out var spec))
            {
                if (kind != spec.EffectKind)
                    errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "kind", SchemaErrorKind.RuleInvariantViolation, kind, $"공식 유물 효과 '{id}'의 kind는 '{spec.EffectKind}'여야 합니다 (RD-18 부록 §5.1)."));
                if (appMode != spec.ApplicationMode)
                    errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "applicationMode", SchemaErrorKind.RuleInvariantViolation, appMode, $"공식 유물 효과 '{id}'의 applicationMode는 '{spec.ApplicationMode}'여야 합니다 (RD-18 부록 §5.1)."));
                if (!parsedAmount.HasValue || parsedAmount.Value != spec.Amount)
                    errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "amount", SchemaErrorKind.RuleInvariantViolation, parsedAmount?.ToString(CultureInfo.InvariantCulture) ?? "<missing>", $"공식 유물 효과 '{id}'의 amount는 {spec.Amount}이어야 합니다 (RD-17, RD-18 부록 §5.1)."));
                if (triggerEvent != spec.TriggerEvent)
                    errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "triggerEvent", SchemaErrorKind.RuleInvariantViolation, triggerEvent ?? "<missing>", $"공식 유물 효과 '{id}'의 triggerEvent는 '{spec.TriggerEvent}'여야 합니다 (RD-18 부록 §5.1)."));
                if (targetScope != spec.TargetScope)
                    errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "targetScope", SchemaErrorKind.RuleInvariantViolation, targetScope ?? "<missing>", $"공식 유물 효과 '{id}'의 targetScope는 '{spec.TargetScope}'여야 합니다 (RD-18 부록 §5.1)."));
                if (sourceFilter != spec.SourceFilter)
                    errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "sourceFilter", SchemaErrorKind.RuleInvariantViolation, sourceFilter ?? "<missing>", $"공식 유물 효과 '{id}'의 sourceFilter는 '{spec.SourceFilter}'여야 합니다 (RD-18 부록 §5.1)."));
                if (spec.RequiredStatusId != null && statusId != spec.RequiredStatusId)
                    errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "statusId", SchemaErrorKind.RuleInvariantViolation, statusId ?? "<missing>", $"공식 유물 효과 '{id}'의 statusId는 '{spec.RequiredStatusId}'여야 합니다."));
                if (spec.RequiredCurseCardId != null && curseId != spec.RequiredCurseCardId)
                    errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "curseCardId", SchemaErrorKind.RuleInvariantViolation, curseId ?? "<missing>", $"공식 유물 효과 '{id}'의 curseCardId는 '{spec.RequiredCurseCardId}'여야 합니다."));
                if (spec.RequiredMinFinalDamage.HasValue && (!parsedMinFinal.HasValue || parsedMinFinal.Value != spec.RequiredMinFinalDamage.Value))
                    errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "minFinalDamage", SchemaErrorKind.RuleInvariantViolation, parsedMinFinal?.ToString(CultureInfo.InvariantCulture) ?? "<missing>", $"공식 유물 효과 '{id}'의 minFinalDamage는 {spec.RequiredMinFinalDamage.Value}이어야 합니다."));
                if (spec.RequiredDrawnCardCostReduction.HasValue && (!parsedDrawnCostRed.HasValue || parsedDrawnCostRed.Value != spec.RequiredDrawnCardCostReduction.Value))
                    errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "drawnCardCostReduction", SchemaErrorKind.RuleInvariantViolation, parsedDrawnCostRed?.ToString(CultureInfo.InvariantCulture) ?? "<missing>", $"공식 유물 효과 '{id}'의 drawnCardCostReduction은 {spec.RequiredDrawnCardCostReduction.Value}이어야 합니다."));
                if (spec.RequiredHpThresholdNumerator.HasValue && (!parsedHpNum.HasValue || parsedHpNum.Value != spec.RequiredHpThresholdNumerator.Value))
                    errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "hpThresholdNumerator", SchemaErrorKind.RuleInvariantViolation, parsedHpNum?.ToString(CultureInfo.InvariantCulture) ?? "<missing>", $"공식 유물 효과 '{id}'의 hpThresholdNumerator는 {spec.RequiredHpThresholdNumerator.Value}이어야 합니다."));
                if (spec.RequiredHpThresholdDenominator.HasValue && (!parsedHpDen.HasValue || parsedHpDen.Value != spec.RequiredHpThresholdDenominator.Value))
                    errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "hpThresholdDenominator", SchemaErrorKind.RuleInvariantViolation, parsedHpDen?.ToString(CultureInfo.InvariantCulture) ?? "<missing>", $"공식 유물 효과 '{id}'의 hpThresholdDenominator는 {spec.RequiredHpThresholdDenominator.Value}이어야 합니다."));
                if (spec.RequiredOverflow != null && overflow != spec.RequiredOverflow)
                    errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "overflow", SchemaErrorKind.RuleInvariantViolation, overflow ?? "<missing>", $"공식 유물 효과 '{id}'의 overflow는 '{spec.RequiredOverflow}'여야 합니다."));
            }
        }

        private static void ValidateStagingClasses(
            Dictionary<string, Dictionary<string, (string domain, DataRow row)>> tableRowsById,
            Dictionary<string, (string domain, string table, StaticContentKind kind)> globalIdOwners,
            IReadOnlyDictionary<string, StaticContentKind> registry,
            List<DataValidationError> errors,
            List<StagingPendingExternalReference> pendingExternals,
            ref int resolvedInternalCount)
        {
            if (!tableRowsById.TryGetValue(SchemaTableNames.ClassDef, out var classes)) return;
            tableRowsById.TryGetValue(SchemaTableNames.RelicDef, out var loadedRelics);
            var seenStartRelics = new HashSet<string>(StringComparer.Ordinal);
            foreach (var kv in classes)
            {
                string id = kv.Key;
                string domain = kv.Value.domain;
                var row = kv.Value.row;
                string classKind = row.TryGetRaw("kind", out object rawKind) ? rawKind as string : null;
                if (!id.StartsWith("CLASS.", StringComparison.Ordinal))
                    errors.Add(new DataValidationError(SchemaTableNames.ClassDef, id, "id", SchemaErrorKind.RuleInvariantViolation, id, "ClassDef ID는 'CLASS.' 접두사여야 합니다."));
                if (classKind != "Playable" && classKind != "Reserved")
                    errors.Add(new DataValidationError(SchemaTableNames.ClassDef, id, "kind", SchemaErrorKind.InvalidEnum, classKind ?? "", "ClassDef.kind는 Playable 또는 Reserved여야 합니다."));
                if (row.ContainsColumn("startDeckSize") && TryReadRequiredInt(SchemaTableNames.ClassDef, id, row, "startDeckSize", 1, int.MaxValue, errors, out int deckSize) && deckSize != SchemaInvariants.StartDeckSize)
                    errors.Add(new DataValidationError(SchemaTableNames.ClassDef, id, "startDeckSize", SchemaErrorKind.RuleInvariantViolation, deckSize.ToString(CultureInfo.InvariantCulture), $"시작 덱 크기는 {SchemaInvariants.StartDeckSize}이어야 합니다."));
                if (row.ContainsColumn("baseCrystal") && TryReadRequiredInt(SchemaTableNames.ClassDef, id, row, "baseCrystal", 0, int.MaxValue, errors, out int crystal) && crystal != SchemaInvariants.BaseCrystal)
                    errors.Add(new DataValidationError(SchemaTableNames.ClassDef, id, "baseCrystal", SchemaErrorKind.RuleInvariantViolation, crystal.ToString(CultureInfo.InvariantCulture), $"기본 Crystal은 {SchemaInvariants.BaseCrystal}이어야 합니다."));
                if (row.ContainsColumn("handLimit") && TryReadRequiredInt(SchemaTableNames.ClassDef, id, row, "handLimit", 1, int.MaxValue, errors, out int hand) && hand != SchemaInvariants.HandLimit)
                    errors.Add(new DataValidationError(SchemaTableNames.ClassDef, id, "handLimit", SchemaErrorKind.RuleInvariantViolation, hand.ToString(CultureInfo.InvariantCulture), $"손패 상한은 {SchemaInvariants.HandLimit}이어야 합니다."));

                if (row.ContainsColumn("startRelicId"))
                {
                    if (id == "CLASS.NEU" || classKind != "Playable")
                    {
                        errors.Add(new DataValidationError(SchemaTableNames.ClassDef, id, "startRelicId", SchemaErrorKind.ForbiddenField, row.Str("startRelicId") ?? "",
                            "Playable 클래스만 startRelicId를 가질 수 있습니다 (CLASS.NEU·Reserved 금지, PD-REV-01 A)."));
                    }
                    else if (TryReadRequiredString(SchemaTableNames.ClassDef, id, row, "startRelicId", errors, out string startRelicId))
                    {
                        CheckReference(domain, SchemaTableNames.ClassDef, id, "startRelicId", startRelicId, StaticContentKind.Relic, globalIdOwners, registry, errors, pendingExternals, ref resolvedInternalCount);
                        if (loadedRelics != null && loadedRelics.TryGetValue(startRelicId, out var loadedRelic))
                        {
                            string rk = loadedRelic.row.Str("kind");
                            if (rk != "Starter")
                                errors.Add(new DataValidationError(SchemaTableNames.ClassDef, id, "startRelicId", SchemaErrorKind.RuleInvariantViolation, startRelicId,
                                    $"ClassDef.startRelicId는 Starter 종류의 RelicDef여야 합니다 (실제: {rk}, PD-REV-01 A)."));
                        }
                        else if (OfficialRelicSpecs.TryGetValue(startRelicId, out var knownSpec) && knownSpec.RelicKind != "Starter")
                        {
                            errors.Add(new DataValidationError(SchemaTableNames.ClassDef, id, "startRelicId", SchemaErrorKind.RuleInvariantViolation, startRelicId,
                                $"ClassDef.startRelicId는 Starter 종류의 RelicDef여야 합니다 (실제: {knownSpec.RelicKind}, PD-REV-01 A)."));
                        }
                        if (!seenStartRelics.Add(startRelicId))
                        {
                            errors.Add(new DataValidationError(SchemaTableNames.ClassDef, id, "startRelicId", SchemaErrorKind.DuplicateId, startRelicId,
                                $"시작 유물 '{startRelicId}'가 다른 클래스와 중복 연결되었습니다 (PD-REV-01 A)."));
                        }
                        if (OfficialClassStarterRelics.TryGetValue(id, out string expectedStartRelic) && startRelicId != expectedStartRelic)
                        {
                            errors.Add(new DataValidationError(SchemaTableNames.ClassDef, id, "startRelicId", SchemaErrorKind.RuleInvariantViolation, startRelicId,
                                $"공식 클래스 '{id}'의 startRelicId는 '{expectedStartRelic}'여야 합니다 (PD-REV-01 A)."));
                        }
                    }
                }
                else if (classKind == "Playable")
                {
                    errors.Add(new DataValidationError(SchemaTableNames.ClassDef, id, "startRelicId", SchemaErrorKind.MissingRequiredField, "",
                        "Playable ClassDef는 startRelicId가 필수입니다 (PD-REV-01 A, RD-18 §18)."));
                }
            }

            if (loadedRelics != null)
            {
                foreach (var kv in loadedRelics)
                {
                    if (kv.Value.row.Str("kind") == "Starter" && !seenStartRelics.Contains(kv.Key))
                    {
                        errors.Add(new DataValidationError(SchemaTableNames.RelicDef, kv.Key, "id", SchemaErrorKind.RuleInvariantViolation, kv.Key,
                            $"시작 유물 '{kv.Key}'가 어떤 Playable ClassDef.startRelicId에도 연결되지 않았습니다 (PD-REV-01 A)."));
                    }
                }
            }
        }

        /// <summary>
        /// RD-18 §6·§7·§11 (FIX-QA-05 #379, C01~C17): StatusDef·FloorEffectDef·NodeBuffDef 행 판정. 필수 id·displayName·kind·소유권·중복은
        /// 1차 패스가 보고하므로 여기서는 그 뒤의 필드 규칙만 본다. kind 허용값·maxStacks·노드 버프 금지 필드·공식 3종 대응은
        /// 전체 스키마(DataSchemaValidator)와 같은 판정 함수를 쓴다.
        /// </summary>
        private static void ValidateStagingStatusBuffRows(
            Dictionary<string, Dictionary<string, (string domain, DataRow row)>> tableRowsById,
            Dictionary<string, DataRow> effectRowsById,
            Dictionary<string, (string domain, string table, StaticContentKind kind)> globalIdOwners,
            IReadOnlyDictionary<string, StaticContentKind> registry,
            List<DataValidationError> errors,
            List<StagingPendingExternalReference> pendingExternals,
            ref int resolvedInternalCount)
        {
            string NonEmptyKind(DataRow row) =>
                row.TryGetRaw("kind", out object raw) && raw is string k && !string.IsNullOrWhiteSpace(k) ? k : null;

            if (tableRowsById.TryGetValue(SchemaTableNames.StatusDef, out var statuses))
            {
                foreach (var kv in statuses)
                {
                    string kind = NonEmptyKind(kv.Value.row);
                    if (kind == null) continue;
                    DataSchemaValidator.ValidateTableKindEnum(SchemaTableNames.StatusDef, kv.Key, kind, errors);
                    DataSchemaValidator.ValidateStatusMaxStacks(kv.Key, kv.Value.row, kind, errors);
                }
            }

            if (tableRowsById.TryGetValue(SchemaTableNames.FloorEffectDef, out var floorEffects))
            {
                foreach (var kv in floorEffects)
                {
                    string id = kv.Key;
                    var row = kv.Value.row;
                    string kind = NonEmptyKind(row);
                    if (kind != null)
                        DataSchemaValidator.ValidateTableKindEnum(SchemaTableNames.FloorEffectDef, id, kind, errors);
                    TryReadRequiredInt(SchemaTableNames.FloorEffectDef, id, row, "floor", 1, SchemaInvariants.FloorCount, errors, out _);
                    if (row.ContainsColumn("effectId")
                        && TryReadRequiredString(SchemaTableNames.FloorEffectDef, id, row, "effectId", errors, out string effectId)
                        && !DataSchemaValidator.IsApprovedHandlerId(effectId))
                    {
                        CheckReference(kv.Value.domain, SchemaTableNames.FloorEffectDef, id, "effectId", effectId, StaticContentKind.Effect,
                            globalIdOwners, registry, errors, pendingExternals, ref resolvedInternalCount);
                    }
                }
            }

            if (tableRowsById.TryGetValue(SchemaTableNames.NodeBuffDef, out var nodeBuffs))
            {
                foreach (var kv in nodeBuffs)
                {
                    string id = kv.Key;
                    var row = kv.Value.row;
                    string kind = NonEmptyKind(row);
                    if (kind != null)
                        DataSchemaValidator.ValidateTableKindEnum(SchemaTableNames.NodeBuffDef, id, kind, errors);
                    DataSchemaValidator.ValidateNodeBuffForbiddenFields(id, row, errors);
                    TryReadRequiredInt(SchemaTableNames.NodeBuffDef, id, row, "value", 1, int.MaxValue, errors, out _);
                    if (TryReadRequiredString(SchemaTableNames.NodeBuffDef, id, row, "poolId", errors, out string poolId))
                    {
                        CheckReference(kv.Value.domain, SchemaTableNames.NodeBuffDef, id, "poolId", poolId, StaticContentKind.Pool,
                            globalIdOwners, registry, errors, pendingExternals, ref resolvedInternalCount);
                        if (!string.Equals(poolId, SchemaInvariants.NodeBuffPoolId, StringComparison.Ordinal))
                            errors.Add(new DataValidationError(SchemaTableNames.NodeBuffDef, id, "poolId", SchemaErrorKind.RuleInvariantViolation, poolId,
                                $"노드 버프 풀은 '{SchemaInvariants.NodeBuffPoolId}'여야 합니다 (RD-18 §7)."));
                    }
                    if (TryReadRequiredString(SchemaTableNames.NodeBuffDef, id, row, "effectId", errors, out string effectId))
                    {
                        if (DataSchemaValidator.IsApprovedHandlerId(effectId))
                            errors.Add(new DataValidationError(SchemaTableNames.NodeBuffDef, id, "effectId", SchemaErrorKind.UnsupportedContent, effectId,
                                "노드 버프는 특수 HandlerId를 호출할 수 없습니다 (RD-18 §6·§11)."));
                        else
                            CheckReference(kv.Value.domain, SchemaTableNames.NodeBuffDef, id, "effectId", effectId, StaticContentKind.Effect,
                                globalIdOwners, registry, errors, pendingExternals, ref resolvedInternalCount);
                    }
                    DataSchemaValidator.ValidateOfficialNodeBuffCorrespondence(id, row, effectRowsById, errors);
                }
            }
        }

        private static void ValidateStagingRelic(
            string domain,
            string id,
            DataRow row,
            Dictionary<string, DataRow> effectRowsById,
            Dictionary<string, string> effectKindsById,
            Dictionary<string, (string domain, string table, StaticContentKind kind)> globalIdOwners,
            IReadOnlyDictionary<string, StaticContentKind> registry,
            List<DataValidationError> errors,
            List<StagingPendingExternalReference> pendingExternals,
            ref int resolvedInternalCount)
        {
            if (!row.TryGetRaw("kind", out object rawKind) || !(rawKind is string kind))
                return;
            if (kind != "Normal" && kind != "Boss" && kind != "Starter")
            {
                errors.Add(new DataValidationError(SchemaTableNames.RelicDef, id, "kind", SchemaErrorKind.InvalidEnum, kind,
                    "RelicDef.kind는 Normal, Boss 또는 Starter여야 합니다."));
            }

            // DataSchemaValidator와 동일한 금지 별칭 및 effectIds 차단 (PM-CHECK-01 일치)
            DataSchemaContentRules.ValidateRelicContent(id, row, effectKindsById, errors);

            string poolId = null;
            if (kind == "Starter")
            {
                if (row.ContainsColumn("poolId"))
                {
                    errors.Add(new DataValidationError(SchemaTableNames.RelicDef, id, "poolId", SchemaErrorKind.ForbiddenField, row.Str("poolId") ?? "",
                        "시작 유물(kind=Starter)에는 poolId를 둘 수 없습니다 (PD-REV-01 A, RD-18 §16.3)."));
                }
            }
            else if (!row.ContainsColumn("poolId"))
            {
                errors.Add(new DataValidationError(SchemaTableNames.RelicDef, id, "poolId", SchemaErrorKind.MissingRequiredField, "", "RelicDef는 poolId가 필수입니다."));
            }
            else if (TryReadRequiredString(SchemaTableNames.RelicDef, id, row, "poolId", errors, out poolId))
            {
                CheckReference(domain, SchemaTableNames.RelicDef, id, "poolId", poolId, StaticContentKind.Pool, globalIdOwners, registry, errors, pendingExternals, ref resolvedInternalCount);
                if (kind == "Normal" && poolId != RelicPoolIds.Normal)
                {
                    errors.Add(new DataValidationError(SchemaTableNames.RelicDef, id, "poolId", SchemaErrorKind.RuleInvariantViolation, poolId,
                        "일반 유물의 poolId는 POOL.RELIC.NORMAL이어야 합니다."));
                }
                else if (kind == "Boss" && poolId != RelicPoolIds.Boss)
                {
                    errors.Add(new DataValidationError(SchemaTableNames.RelicDef, id, "poolId", SchemaErrorKind.RuleInvariantViolation, poolId,
                        "보스 유물의 poolId는 POOL.RELIC.BOSS여야 합니다."));
                }
            }

            string effectId = null;
            if (!row.ContainsColumn("effectId"))
            {
                errors.Add(new DataValidationError(SchemaTableNames.RelicDef, id, "effectId", SchemaErrorKind.MissingRequiredField, "", "RelicDef는 effectId가 필수입니다."));
            }
            else if (TryReadRequiredString(SchemaTableNames.RelicDef, id, row, "effectId", errors, out effectId))
            {
                if (DataSchemaValidator.IsApprovedHandlerId(effectId))
                {
                    errors.Add(new DataValidationError(SchemaTableNames.RelicDef, id, "effectId", SchemaErrorKind.UnsupportedContent, effectId,
                        "유물은 특수 HandlerId를 호출할 수 없습니다 (RD-18 §6)."));
                }
                else
                {
                    CheckReference(domain, SchemaTableNames.RelicDef, id, "effectId", effectId, StaticContentKind.Effect, globalIdOwners, registry, errors, pendingExternals, ref resolvedInternalCount);
                    if (effectKindsById.TryGetValue(effectId, out string effectKind) && effectKind == "Composite")
                        errors.Add(new DataValidationError(SchemaTableNames.RelicDef, id, "effectId",
                            SchemaErrorKind.RuleInvariantViolation, effectId, "유물은 복합 효과를 사용할 수 없습니다."));
                }
            }

            ValidateLimitFields(SchemaTableNames.RelicDef, id, row, errors, requireSuccessRuleWhenLimited: true);

            List<int> parsedFloors = null;
            if (kind == "Starter")
            {
                if (row.ContainsColumn("eligibleFloors"))
                {
                    errors.Add(new DataValidationError(SchemaTableNames.RelicDef, id, "eligibleFloors", SchemaErrorKind.ForbiddenField, "",
                        "시작 유물(kind=Starter)에는 eligibleFloors를 둘 수 없습니다 (PD-REV-01 A, RD-18 §16.3)."));
                }
            }
            else if (kind == "Boss")
            {
                if (!row.ContainsColumn("eligibleFloors"))
                {
                    errors.Add(new DataValidationError(SchemaTableNames.RelicDef, id, "eligibleFloors", SchemaErrorKind.MissingRequiredField, "",
                        "보스 유물은 eligibleFloors(1~4층 배열)가 필수입니다 (RD-18 §16.3)."));
                }
                else if (DataSchemaValidator.TryReadDistinctIntArray(SchemaTableNames.RelicDef, id, row, "eligibleFloors", 1, 4, errors, out var bossFloors))
                {
                    parsedFloors = bossFloors;
                }
            }
            else if (row.ContainsColumn("eligibleFloors")
                && DataSchemaValidator.TryReadDistinctIntArray(SchemaTableNames.RelicDef, id, row, "eligibleFloors", 1, SchemaInvariants.FloorCount, errors, out var normFloors))
            {
                parsedFloors = normFloors;
            }

            if (effectId != null && effectRowsById.TryGetValue(effectId, out var effRow)
                && effRow.TryGetRaw("kind", out object rawEffKind) && rawEffKind is string effKind
                && effKind == "ShopRefreshFree")
            {
                if (!row.TryGetRaw("limitScope", out object sc) || !(sc is string s) || s != "Visit")
                {
                    errors.Add(new DataValidationError(SchemaTableNames.RelicDef, id, "limitScope", SchemaErrorKind.RuleInvariantViolation, sc?.ToString() ?? "",
                        "ShopRefreshFree 유물은 limitScope=Visit이어야 합니다 (RD-17 N08, RD-18 §16.3)."));
                }
            }

            // PM-CHECK-03: 공식 유물 16종 RelicDef 의미 검증 (1:1 effectId, kind, poolId, 한도, 층별 자격)
            if (OfficialRelicSpecs.TryGetValue(id, out var spec))
            {
                if (kind != spec.RelicKind)
                    errors.Add(new DataValidationError(SchemaTableNames.RelicDef, id, "kind", SchemaErrorKind.RuleInvariantViolation, kind, $"공식 유물 '{id}'의 kind는 '{spec.RelicKind}'여야 합니다."));
                if (spec.PoolId != null && poolId != spec.PoolId)
                    errors.Add(new DataValidationError(SchemaTableNames.RelicDef, id, "poolId", SchemaErrorKind.RuleInvariantViolation, poolId ?? "<missing>", $"공식 유물 '{id}'의 poolId는 '{spec.PoolId}'여야 합니다."));
                if (effectId != spec.EffectId)
                    errors.Add(new DataValidationError(SchemaTableNames.RelicDef, id, "effectId", SchemaErrorKind.RuleInvariantViolation, effectId ?? "<missing>", $"공식 유물 '{id}'는 1:1 대응 EffectDef '{spec.EffectId}'를 참조해야 합니다 (RD-18 부록 §5.1)."));

                string scope = row.TryGetRaw("limitScope", out object scObj) && scObj is string scStr ? scStr : null;
                int? count = row.TryGetRaw("limitCount", out object cntObj) && cntObj is double cntD && Math.Floor(cntD) == cntD ? (int?)cntD : null;
                string sRule = row.TryGetRaw("successRule", out object srObj) && srObj is string srStr ? srStr : null;

                if (scope != spec.LimitScope)
                    errors.Add(new DataValidationError(SchemaTableNames.RelicDef, id, "limitScope", SchemaErrorKind.RuleInvariantViolation, scope ?? "<missing>", $"공식 유물 '{id}'의 limitScope는 '{spec.LimitScope}'여야 합니다."));
                if (!count.HasValue || count.Value != spec.LimitCount)
                    errors.Add(new DataValidationError(SchemaTableNames.RelicDef, id, "limitCount", SchemaErrorKind.RuleInvariantViolation, count?.ToString(CultureInfo.InvariantCulture) ?? "<missing>", $"공식 유물 '{id}'의 limitCount는 {spec.LimitCount}이어야 합니다."));
                if (sRule != spec.SuccessRule)
                    errors.Add(new DataValidationError(SchemaTableNames.RelicDef, id, "successRule", SchemaErrorKind.RuleInvariantViolation, sRule ?? "<missing>", $"공식 유물 '{id}'의 successRule은 '{spec.SuccessRule}'여야 합니다."));

                if (spec.EligibleFloors != null && parsedFloors != null)
                {
                    var actualSorted = parsedFloors.OrderBy(x => x).ToArray();
                    if (!actualSorted.SequenceEqual(spec.EligibleFloors))
                    {
                        errors.Add(new DataValidationError(SchemaTableNames.RelicDef, id, "eligibleFloors", SchemaErrorKind.RuleInvariantViolation,
                            "[" + string.Join(",", actualSorted) + "]",
                            $"공식 유물 '{id}'의 eligibleFloors는 [{string.Join(",", spec.EligibleFloors)}]여야 합니다 (RD-17 §3, PACKAGE-04)."));
                    }
                }
            }
        }

        private static void ValidateStagingCard(
            string domain,
            string id,
            DataRow row,
            Dictionary<string, (string domain, string table, StaticContentKind kind)> globalIdOwners,
            IReadOnlyDictionary<string, StaticContentKind> registry,
            List<DataValidationError> errors,
            List<StagingPendingExternalReference> pendingExternals,
            ref int resolvedInternalCount)
        {
            if (row.ContainsColumn("classId"))
            {
                if (!row.TryGetRaw("classId", out object rawClass) || !(rawClass is string classId) || string.IsNullOrWhiteSpace(classId))
                {
                    errors.Add(new DataValidationError(SchemaTableNames.CardDef, id, "classId", SchemaErrorKind.InvalidType, rawClass?.ToString() ?? "null",
                        "classId는 비어 있지 않은 문자열이어야 합니다 (RD-18 §5)."));
                }
                else if (classId == "COM" || classId == "CUR")
                {
                    // RD-18 §5: 공통 카드 COM, 저주 카드 CUR. ClassDef 참조가 아니다.
                }
                else if (classId == "CLASS.NEU")
                {
                    errors.Add(new DataValidationError(SchemaTableNames.CardDef, id, "classId", SchemaErrorKind.UnsupportedContent, classId,
                        "CLASS.NEU는 MVP 플레이 제외이며 시작·플레이 카드의 classId로 쓸 수 없습니다 (RD-13 §2, RP-06 F50·F110)."));
                }
                else if (classId.StartsWith("CLASS.", StringComparison.Ordinal))
                {
                    CheckReference(domain, SchemaTableNames.CardDef, id, "classId", classId, StaticContentKind.Class, globalIdOwners, registry, errors, pendingExternals, ref resolvedInternalCount);
                }
                else
                {
                    errors.Add(new DataValidationError(SchemaTableNames.CardDef, id, "classId", SchemaErrorKind.InvalidEnum, classId,
                        "classId는 CLASS.* / COM / CUR 형식이어야 합니다 (RD-18 §5)."));
                }
            }
            if (row.TryGetRaw("monsterId", out object rawMonster) && rawMonster is string monsterId && !string.IsNullOrWhiteSpace(monsterId))
            {
                CheckReference(domain, SchemaTableNames.CardDef, id, "monsterId", monsterId, StaticContentKind.AllyMonster, globalIdOwners, registry, errors, pendingExternals, ref resolvedInternalCount);
            }
            if (row.TryGetRaw("effectId", out object rawEffect) && rawEffect is string effectId && !string.IsNullOrWhiteSpace(effectId))
            {
                if (!DataSchemaValidator.IsApprovedHandlerId(effectId))
                    CheckReference(domain, SchemaTableNames.CardDef, id, "effectId", effectId, StaticContentKind.Effect, globalIdOwners, registry, errors, pendingExternals, ref resolvedInternalCount);
            }
            if (row.TryGetRaw("effectIds", out object rawEffects) && rawEffects is IReadOnlyList<object> effectList)
            {
                for (int i = 0; i < effectList.Count; i++)
                {
                    if (effectList[i] is string item && !string.IsNullOrWhiteSpace(item) && !DataSchemaValidator.IsApprovedHandlerId(item))
                        CheckReference(domain, SchemaTableNames.CardDef, id, $"effectIds[{i}]", item, StaticContentKind.Effect, globalIdOwners, registry, errors, pendingExternals, ref resolvedInternalCount);
                }
            }
            if (row.TryGetRaw("poolId", out object rawPool) && rawPool is string poolId && !string.IsNullOrWhiteSpace(poolId))
            {
                CheckReference(domain, SchemaTableNames.CardDef, id, "poolId", poolId, StaticContentKind.Pool, globalIdOwners, registry, errors, pendingExternals, ref resolvedInternalCount);
            }
        }

        private static readonly HashSet<string> AllyMonsterKinds = new HashSet<string>(StringComparer.Ordinal) { "Normal", "Token", "Fusion", "Evolution" };

        /// <summary>AllyMonsterDef staging 검증 (RD-18 §5·§6.3): 종류·클래스·능력치·한도와 특성 참조.</summary>
        private static void ValidateStagingAllyMonster(
            string domain,
            string id,
            DataRow row,
            Dictionary<string, (string domain, string table, StaticContentKind kind)> globalIdOwners,
            IReadOnlyDictionary<string, StaticContentKind> registry,
            List<DataValidationError> errors,
            List<StagingPendingExternalReference> pendingExternals,
            ref int resolvedInternalCount)
        {
            const string table = SchemaTableNames.AllyMonsterDef;
            string kind = row.TryGetRaw("kind", out object rawKind) ? rawKind as string : null;
            if (kind == null || !AllyMonsterKinds.Contains(kind))
                errors.Add(new DataValidationError(table, id, "kind", SchemaErrorKind.InvalidEnum, rawKind?.ToString() ?? "null",
                    "AllyMonsterDef.kind는 Normal/Token/Fusion/Evolution 중 하나여야 합니다 (RD-18 §5)."));
            string classId = row.TryGetRaw("classId", out object rawClass) ? rawClass as string : null;
            if (string.IsNullOrWhiteSpace(classId))
                errors.Add(new DataValidationError(table, id, "classId", SchemaErrorKind.MissingRequiredField, rawClass?.ToString() ?? "null", "classId는 필수 문자열입니다."));
            else if (classId != "COM")
            {
                if (classId.StartsWith("CLASS.", StringComparison.Ordinal))
                    CheckReference(domain, table, id, "classId", classId, StaticContentKind.Class, globalIdOwners, registry, errors, pendingExternals, ref resolvedInternalCount);
                else
                    errors.Add(new DataValidationError(table, id, "classId", SchemaErrorKind.InvalidEnum, classId, "classId는 CLASS.* / COM 형식이어야 합니다."));
            }
            TryReadRequiredInt(table, id, row, "hp", 1, int.MaxValue, errors, out _);
            TryReadRequiredInt(table, id, row, "atk", 0, int.MaxValue, errors, out _);
            TryReadRequiredInt(table, id, row, "def", 0, int.MaxValue, errors, out _);
            ValidateLimitFields(table, id, row, errors, requireSuccessRuleWhenLimited: false);
            MonsterTraitSchema.ValidateMonsterAttributes(id, row, errors);
            var effectIds = MonsterTraitSchema.ValidateMonsterEffectIdsShape(id, row, errors);
            if (row.ContainsColumn("effectId") && TryReadRequiredString(table, id, row, "effectId", errors, out string effectId))
            {
                if (DataSchemaValidator.IsApprovedHandlerId(effectId))
                {
                    if (!DataSchemaContentRules.AllowsHandler(DataSchemaContentRules.ClassCode(classId ?? ""), effectId))
                        errors.Add(new DataValidationError(table, id, "effectId", SchemaErrorKind.RuleInvariantViolation, effectId,
                            $"'{effectId}'는 HandlerId 권한 클래스 아군만 가질 수 있습니다 (RD-08·09)."));
                }
                else
                {
                    CheckReference(domain, table, id, "effectId", effectId, StaticContentKind.Effect, globalIdOwners, registry, errors, pendingExternals, ref resolvedInternalCount);
                }
            }
            foreach (var (field, target) in effectIds)
                CheckReference(domain, table, id, field, target, StaticContentKind.Effect, globalIdOwners, registry, errors, pendingExternals, ref resolvedInternalCount);
        }

        private static readonly Dictionary<string, string> ClassCardDomains = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["cards-nec.xlsx"] = "CLASS.NEC", ["cards-ele.xlsx"] = "CLASS.ELE",
            ["cards-bea.xlsx"] = "CLASS.BEA", ["cards-hol.xlsx"] = "CLASS.HOL",
        };

        /// <summary>
        /// RD-18 §6.2·§16.1: 클래스 카드 도메인(`cards-nec/ele/bea/hol.xlsx`)이 소유한 EffectDef를 참조할 수 있는 카드 classId.
        /// HandlerId와 클래스 카드 도메인 밖의 효과(시작 효과·공용·몬스터·유물 등)와 레거시 ID는 null이다.
        /// staging과 전체 카탈로그 검증이 같은 판정을 쓴다 (IMP-039B PM-FIX-01).
        /// </summary>
        internal static string RequiredCardClassForEffect(string effectId)
        {
            if (string.IsNullOrEmpty(effectId) || DataSchemaValidator.IsApprovedHandlerId(effectId)) return null;
            string owner = ResolveRowOwnerDomain(SchemaTableNames.EffectDef, effectId);
            if (owner != null && ClassCardDomains.TryGetValue(owner, out string requiredClass)) return requiredClass;
            // RD-18 §6.10 (IMP-039E FIX-05): EFF.COM.*은 COM 카드, EFF.CUR_*은 CUR 카드만 참조한다.
            return CompositeEffectSchema.CommonEffectCardClass(effectId);
        }

        private static readonly System.Text.RegularExpressions.Regex ClassPoolPattern =
            new System.Text.RegularExpressions.Regex(@"^POOL\.(CLASS|TOP)\.(NEC|ELE|BEA|HOL)$");

        private static List<(string field, string id)> CardEffectFields(DataRow row)
        {
            var fields = new List<(string, string)>();
            if (row.TryGetRaw("effectIds", out object rawList) && rawList is IReadOnlyList<object> list)
            {
                for (int i = 0; i < list.Count; i++)
                    if (list[i] is string item) fields.Add(($"effectIds[{i}]", item));
            }
            else if (row.TryGetRaw("effectId", out object raw) && raw is string single)
            {
                fields.Add(("effectId", single));
            }
            return fields;
        }

        /// <summary>
        /// 희생 위치, HandlerId·클래스 효과 권한, 희생 전용 효과의 공용 우회 금지 (RD-08 S02·R3-C, RD-15 R3-B, RD-18 §6.2).
        /// 희생 전용 효과는 Sacrifice 뒤에 참조된 효과와 희생 예약 슬롯 복합 효과다.
        /// </summary>
        private static void ValidateCardPermissions(
            Dictionary<string, Dictionary<string, (string domain, DataRow row)>> tableRowsById,
            List<DataValidationError> errors)
        {
            if (!tableRowsById.TryGetValue(SchemaTableNames.CardDef, out var cards)) return;
            var sacrificeOnly = new HashSet<string>(StringComparer.Ordinal);
            if (tableRowsById.TryGetValue(SchemaTableNames.EffectDef, out var effects))
                foreach (var kv in effects)
                    if (CompositeEffectSchema.UsesSacrificeReservedSlot(kv.Value.row)) sacrificeOnly.Add(kv.Key);
            foreach (var kv in cards)
            {
                var refs = CardEffectFields(kv.Value.row);
                if (refs.Count > 0 && refs[0].id == "Sacrifice")
                    foreach (var r in refs.Skip(1))
                    {
                        // 클래스 카드 도메인 소유 효과만 희생 전용으로 본다. 공용·시작 효과를 함께 쓰는 카드는 막지 않는다.
                        string owner = ResolveRowOwnerDomain(SchemaTableNames.EffectDef, r.id);
                        if (!DataSchemaValidator.IsApprovedHandlerId(r.id) && owner != null && ClassCardDomains.ContainsKey(owner))
                            sacrificeOnly.Add(r.id);
                    }
            }

            foreach (var kv in cards)
            {
                string id = kv.Key;
                var row = kv.Value.row;
                string classId = row.TryGetRaw("classId", out object rawClass) ? rawClass as string : null;
                CompositeEffectSchema.ValidateRequiredCardExhaust(id, row, errors);
                CompositeEffectSchema.ValidateOfficialHolCardContract(id, row, errors);
                // RD-18 §6.10 (IMP-039E PM-FIX-01): staging은 공식 도메인 문맥이다. 공식 효과 적재 여부와 무관하게 공식 카드 28종 고정과 Curse effectId 필수를 적용한다.
                CompositeEffectSchema.ValidateCardKindContract(id, row, true, errors);
                CompositeEffectSchema.ValidateOfficialCommonCardContract(id, row, true, errors);
                TrapDataSchema.ValidateCard(id, row, errors);
                var fields = CardEffectFields(row);
                bool leadsWithSacrifice = fields.Count > 0 && fields[0].id == "Sacrifice";
                int sacrifices = fields.Count(f => f.id == "Sacrifice");
                if (row.ContainsColumn("effectIds") && sacrifices > 0)
                {
                    if (!leadsWithSacrifice || sacrifices > 1 || fields.Count < 2)
                        errors.Add(new DataValidationError(SchemaTableNames.CardDef, id, "effectIds", SchemaErrorKind.RuleInvariantViolation, "Sacrifice",
                            "Sacrifice는 effectIds 맨 앞에 한 번만 오고 뒤에 추가 효과가 필요합니다 (RD-08 S02, RD-18 §6.2)."));
                }
                else if (!row.ContainsColumn("effectIds") && fields.Count == 1 && fields[0].id == "Sacrifice" &&
                         !(row.Str("kind") == "Monster" && row.TryGetRaw("monsterId", out object monster) && monster is string m && !string.IsNullOrWhiteSpace(m)))
                {
                    errors.Add(new DataValidationError(SchemaTableNames.CardDef, id, "effectId", SchemaErrorKind.RuleInvariantViolation, "Sacrifice",
                        "희생만 하는 카드는 허용되지 않습니다 (RD-08 S02)."));
                }

                foreach (var (field, effectId) in fields)
                {
                    string ownerClass = null;
                    if (DataSchemaValidator.IsApprovedHandlerId(effectId))
                    {
                        if (!DataSchemaContentRules.AllowsHandler(DataSchemaContentRules.ClassCode(classId ?? ""), effectId))
                            ownerClass = "HandlerId 권한 클래스";
                    }
                    else
                    {
                        string requiredClass = RequiredCardClassForEffect(effectId);
                        if (requiredClass != null && classId != requiredClass)
                            ownerClass = requiredClass;
                    }
                    if (ownerClass != null)
                        errors.Add(new DataValidationError(SchemaTableNames.CardDef, id, field, SchemaErrorKind.RuleInvariantViolation, effectId,
                            $"'{effectId}'는 {ownerClass} 카드만 사용할 수 있습니다 (RD-08·09, RD-18 §16.1)."));
                    // PM-CHECK-01: 효과가 실행하는 전용 능력(전투 중 회복·진화)은 카드 클래스 권한을 따른다. 전체 카탈로그 검증과 같은 판정이다.
                    if (effects != null && effects.TryGetValue(effectId, out var effect))
                    {
                        string classCode = DataSchemaContentRules.ClassCode(classId ?? "");
                        var abilities = CompositeEffectSchema.StepAbilities(effect.row).ToList();
                        if (effect.row.Str("kind") == "Heal") abilities.Add(ClassAbility.CombatHeal);
                        foreach (ClassAbility ability in abilities.Distinct())
                        {
                            if (!ClassAbilityRules.Allows(classCode, ability))
                                errors.Add(new DataValidationError(SchemaTableNames.CardDef, id, field, SchemaErrorKind.RuleInvariantViolation, effectId,
                                    $"클래스 '{classCode}'는 효과 '{effectId}'의 전용 능력 '{ability}'를 가질 수 없습니다 (RD-08 §4.1·P03·P04)."));
                        }
                    }
                    // RD-18 §6.10 (IMP-039E FIX-05): COM·CUR 카드의 HandlerId·몬스터 특성·토큰 생성·Poison 부여 우회 금지
                    if (classId == "COM" || classId == "CUR")
                        CompositeEffectSchema.ValidateCommonCardCapabilities(id, field, effectId,
                            effects != null && effects.TryGetValue(effectId, out var commonEffect) ? commonEffect.row : null, errors);
                    if (sacrificeOnly.Contains(effectId) && !leadsWithSacrifice)
                        errors.Add(new DataValidationError(SchemaTableNames.CardDef, id, field, SchemaErrorKind.RuleInvariantViolation, effectId,
                            $"희생 전용 효과 '{effectId}'는 Sacrifice로 시작하는 카드만 사용할 수 있습니다 (RD-15 R3-B, RD-18 §6.2)."));
                }
            }
        }

        /// <summary>클래스·TOP·공통 카드 풀 권한 (RD12-R01, RD07-Y06 A-08). 적재된 카드만 판정하고 외부 보류는 그대로 둔다.</summary>
        private static void ValidateCardPoolPermissions(
            Dictionary<string, Dictionary<string, (string domain, DataRow row)>> tableRowsById,
            List<DataValidationError> errors)
        {
            if (!tableRowsById.TryGetValue(SchemaTableNames.PoolDef, out var pools)) return;
            tableRowsById.TryGetValue(SchemaTableNames.CardDef, out var loadedCards);
            // RD-12·RD-15 R4-C (IMP-039E FIX-03): 카드 풀 저주 금지, POOL.COMMON 공식 27종
            foreach (var kv in pools)
                CompositeEffectSchema.ValidateCommonPoolRules(kv.Key, kv.Value.row,
                    entry => loadedCards != null && loadedCards.TryGetValue(entry, out var c) ? c.row : null, errors);
            if (loadedCards == null) return;
            var cards = loadedCards;
            IReadOnlyList<string> Entries(DataRow row) =>
                row.TryGetRaw("entries", out object raw) && raw is IReadOnlyList<object> list ? list.OfType<string>().ToArray() : Array.Empty<string>();
            var topEntries = pools.Where(kv => kv.Key.StartsWith("POOL.TOP.", StringComparison.Ordinal))
                .ToDictionary(kv => kv.Key, kv => new HashSet<string>(Entries(kv.Value.row), StringComparer.Ordinal), StringComparer.Ordinal);
            foreach (var kv in pools)
            {
                var match = ClassPoolPattern.Match(kv.Key);
                if (!match.Success && kv.Key != "POOL.COMMON") continue;
                string classId = match.Success ? "CLASS." + match.Groups[2].Value : "COM";
                bool isTop = match.Success && match.Groups[1].Value == "TOP";
                if (!kv.Value.row.TryGetRaw("entries", out object rawEntries) || !(rawEntries is IReadOnlyList<object> entries)) continue;
                for (int i = 0; i < entries.Count; i++)
                {
                    if (!(entries[i] is string entry) || !cards.TryGetValue(entry, out var card)) continue;
                    string cardClass = card.row.TryGetRaw("classId", out object rawClass) ? rawClass as string : null;
                    string reason = null;
                    if (cardClass != classId) reason = $"'{entry}'는 {classId} 카드가 아닙니다.";
                    else if (isTop && card.row.Str("kind") != "Monster") reason = "TOP 풀은 몬스터 카드만 허용됩니다.";
                    else if (StartDeckCardIds.Contains(entry) && (isTop || !match.Success || card.row.Str("kind") != "Skill"))
                        reason = "시작 덱 카드는 해당 클래스 시작 스킬만 클래스 풀에 넣을 수 있습니다 (RD07-Y06 A-08).";
                    else if (!isTop && match.Success && topEntries.TryGetValue("POOL.TOP." + match.Groups[2].Value, out var tops) && tops.Contains(entry))
                        reason = "TOP 카드는 클래스 보상 풀에 넣을 수 없습니다 (RD12-R01).";
                    if (reason != null)
                        errors.Add(new DataValidationError(SchemaTableNames.PoolDef, kv.Key, $"entries[{i}]", SchemaErrorKind.RuleInvariantViolation, entry, reason));
                }
            }
        }

        /// <summary>
        /// RD-18 §11 (IMP-039E FIX-01): EffectDef·BossPatternDef curseCardId 대상은 적재된 경우 kind Curse·classId CUR여야 한다.
        /// BossPatternDef는 전체 카탈로그와 같이 참조·CUR_001 고정도 검사한다 (EffectDef 참조·고정은 ValidateStagingEffect가 맡는다).
        /// </summary>
        private static void ValidateCurseCardIds(
            Dictionary<string, Dictionary<string, (string domain, DataRow row)>> tableRowsById,
            Dictionary<string, (string domain, string table, StaticContentKind kind)> globalIdOwners,
            IReadOnlyDictionary<string, StaticContentKind> registry,
            List<DataValidationError> errors,
            List<StagingPendingExternalReference> pendingExternals,
            ref int resolvedInternalCount)
        {
            tableRowsById.TryGetValue(SchemaTableNames.CardDef, out var cards);
            DataRow Card(string cardId) => cards != null && cards.TryGetValue(cardId, out var c) ? c.row : null;
            // RD-18 §11·§6.12 (IMP-041A): BossPatternDef와 정예 L3 EnemyDef의 전투 생성 저주 참조
            foreach (string curseTable in new[] { SchemaTableNames.BossPatternDef, SchemaTableNames.EnemyDef })
            {
                if (!tableRowsById.TryGetValue(curseTable, out var patterns)) continue;
                foreach (var kv in patterns)
                {
                    if (!kv.Value.row.ContainsColumn("curseCardId") ||
                        !TryReadRequiredString(curseTable, kv.Key, kv.Value.row, "curseCardId", errors, out string curse))
                        continue;
                    CheckReference(kv.Value.domain, curseTable, kv.Key, "curseCardId", curse, StaticContentKind.Card,
                        globalIdOwners, registry, errors, pendingExternals, ref resolvedInternalCount);
                    if (curse != SchemaInvariants.BattleGeneratedCurseId)
                        errors.Add(new DataValidationError(curseTable, kv.Key, "curseCardId", SchemaErrorKind.RuleInvariantViolation, curse,
                            $"전투 생성 저주는 {SchemaInvariants.BattleGeneratedCurseId}만 허용됩니다 (RD-18 §11)."));
                    CompositeEffectSchema.ValidateCurseCardTarget(curseTable, kv.Key, curse, Card(curse), errors);
                }
            }
            if (tableRowsById.TryGetValue(SchemaTableNames.EffectDef, out var effects))
                foreach (var kv in effects)
                    if (kv.Value.row.TryGetRaw("curseCardId", out object raw) && raw is string target && !string.IsNullOrWhiteSpace(target))
                        CompositeEffectSchema.ValidateCurseCardTarget(SchemaTableNames.EffectDef, kv.Key, target, Card(target), errors);
        }

        /// <summary>
        /// RD-18 §6.12 (IMP-041A): EnemyDef 일반·정예 행. 능력치 정수, effectId(EffectDef 또는 승인 HandlerId)·summonEnemyId 참조,
        /// 행동 분류 계약(DataSchemaContentRules), 공식 20종 고정과 공식 ID 공간 미등록 거부 (staging은 enemies.xlsx가 공식 소유 도메인이다).
        /// curseCardId는 <see cref="ValidateCurseCardIds"/>가 검사한다.
        /// </summary>
        private static void ValidateStagingEnemy(
            string domain,
            string id,
            DataRow row,
            Dictionary<string, (string domain, string table, StaticContentKind kind)> globalIdOwners,
            IReadOnlyDictionary<string, StaticContentKind> registry,
            List<DataValidationError> errors,
            List<StagingPendingExternalReference> pendingExternals,
            ref int resolvedInternalCount)
        {
            TryReadRequiredInt(SchemaTableNames.EnemyDef, id, row, "hp", 1, int.MaxValue, errors, out _);
            TryReadRequiredInt(SchemaTableNames.EnemyDef, id, row, "atk", 0, int.MaxValue, errors, out _);
            TryReadRequiredInt(SchemaTableNames.EnemyDef, id, row, "def", 0, int.MaxValue, errors, out _);
            if (row.ContainsColumn("effectId") && TryReadRequiredString(SchemaTableNames.EnemyDef, id, row, "effectId", errors, out string effectId)
                && !DataSchemaValidator.IsApprovedHandlerId(effectId))
                CheckReference(domain, SchemaTableNames.EnemyDef, id, "effectId", effectId, StaticContentKind.Effect, globalIdOwners, registry, errors, pendingExternals, ref resolvedInternalCount);
            if (row.ContainsColumn("summonEnemyId") && TryReadRequiredString(SchemaTableNames.EnemyDef, id, row, "summonEnemyId", errors, out string summon))
                CheckReference(domain, SchemaTableNames.EnemyDef, id, "summonEnemyId", summon, StaticContentKind.Enemy, globalIdOwners, registry, errors, pendingExternals, ref resolvedInternalCount);
            DataSchemaContentRules.ValidateEnemyContent(id, row, row.Str("kind"), errors);
            EnemyDataSchema.ValidateEnemyRow(id, row, rejectUnregistered: true, errors);
            BossPatternDataSchema.ValidateBossEnemyRow(id, row, rejectUnregistered: true, errors);
        }

        private static void ValidateStagingPool(
            string domain,
            string id,
            DataRow row,
            Dictionary<string, (string domain, DataRow row)> loadedRelics,
            Dictionary<string, (string domain, string table, StaticContentKind kind)> globalIdOwners,
            IReadOnlyDictionary<string, StaticContentKind> registry,
            List<DataValidationError> errors,
            List<StagingPendingExternalReference> pendingExternals,
            ref int resolvedInternalCount)
        {
            if (row.ContainsColumn("eligibleFloors"))
            {
                errors.Add(new DataValidationError(SchemaTableNames.PoolDef, id, "eligibleFloors", SchemaErrorKind.ForbiddenField, "",
                    "층별 자격(eligibleFloors)은 RelicDef 단일 소유이며 PoolDef에 정의할 수 없습니다 (RD-18 §16.3)."));
            }

            if (!row.TryGetRaw("kind", out object rawKind) || !(rawKind is string poolKind))
                return;

            StaticContentKind? entryKind = PoolEntryKindFor(poolKind);
            if (!entryKind.HasValue)
            {
                errors.Add(new DataValidationError(SchemaTableNames.PoolDef, id, "kind", SchemaErrorKind.InvalidEnum, poolKind, "허용되지 않은 PoolDef.kind입니다."));
                return;
            }

            if (!row.TryGetRaw("entries", out object rawEntries) || !(rawEntries is IReadOnlyList<object> list) || list.Count == 0)
            {
                errors.Add(new DataValidationError(SchemaTableNames.PoolDef, id, "entries", SchemaErrorKind.MissingRequiredField, "", "PoolDef.entries는 비어 있지 않은 문자열 배열이어야 합니다."));
                return;
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < list.Count; i++)
            {
                if (!(list[i] is string entry) || string.IsNullOrWhiteSpace(entry))
                {
                    errors.Add(new DataValidationError(SchemaTableNames.PoolDef, id, $"entries[{i}]", SchemaErrorKind.InvalidType, list[i]?.ToString() ?? "null", "PoolDef.entries 요소는 비어 있지 않은 문자열이어야 합니다."));
                    continue;
                }
                if (!seen.Add(entry))
                {
                    errors.Add(new DataValidationError(SchemaTableNames.PoolDef, id, $"entries[{i}]", SchemaErrorKind.DuplicateId, entry, $"PoolDef.entries에 중복 ID '{entry}'가 있습니다."));
                    continue;
                }
                CheckReference(domain, SchemaTableNames.PoolDef, id, $"entries[{i}]", entry, entryKind.Value, globalIdOwners, registry, errors, pendingExternals, ref resolvedInternalCount);
                if (poolKind == "Relic"
                    && ((loadedRelics != null && loadedRelics.TryGetValue(entry, out var rel) && rel.row.Str("kind") == "Starter")
                        || entry.StartsWith("RD17-S", StringComparison.Ordinal)))
                {
                    errors.Add(new DataValidationError(SchemaTableNames.PoolDef, id, $"entries[{i}]", SchemaErrorKind.RuleInvariantViolation, entry,
                        $"시작 유물 '{entry}'는 유물 획득 풀({id})에 넣을 수 없습니다 (PD-REV-01 A, RD-18 §12)."));
                }
            }

            // PM-CHECK-03: 공식 유물 풀 2종의 일반/보스 채널 분리 및 정확성 검증
            if (id == RelicPoolIds.Normal)
            {
                var expectedNormal = OfficialRelicSpecs.Values.Where(s => s.RelicKind == "Normal").Select(s => s.RelicId).OrderBy(x => x, StringComparer.Ordinal).ToArray();
                var actualNormal = seen.OrderBy(x => x, StringComparer.Ordinal).ToArray();
                if (!actualNormal.SequenceEqual(expectedNormal))
                {
                    errors.Add(new DataValidationError(SchemaTableNames.PoolDef, id, "entries", SchemaErrorKind.RuleInvariantViolation, string.Join(",", actualNormal),
                        "POOL.RELIC.NORMAL은 공식 일반 유물 8종(RD17-N01~N08)만 정확히 포함해야 합니다."));
                }
            }
            else if (id == RelicPoolIds.Boss)
            {
                var expectedBoss = OfficialRelicSpecs.Values.Where(s => s.RelicKind == "Boss").Select(s => s.RelicId).OrderBy(x => x, StringComparer.Ordinal).ToArray();
                var actualBoss = seen.OrderBy(x => x, StringComparer.Ordinal).ToArray();
                if (!actualBoss.SequenceEqual(expectedBoss))
                {
                    errors.Add(new DataValidationError(SchemaTableNames.PoolDef, id, "entries", SchemaErrorKind.RuleInvariantViolation, string.Join(",", actualBoss),
                        "POOL.RELIC.BOSS는 공식 보스 유물 4종(RD17-B01~B04)만 정확히 포함해야 합니다."));
                }
            }
        }

        private static void ValidateLimitFields(string table, string id, DataRow row, List<DataValidationError> errors, bool requireSuccessRuleWhenLimited)
        {
            if (!row.ContainsColumn("limitScope") && !row.ContainsColumn("limitCount")) return;
            if (!row.ContainsColumn("limitScope") && row.ContainsColumn("limitCount"))
            {
                errors.Add(new DataValidationError(table, id, "limitScope", SchemaErrorKind.MissingRequiredField, "", "limitCount를 지정하면 limitScope가 필수입니다."));
                return;
            }
            if (TryReadRequiredString(table, id, row, "limitScope", errors, out string scope))
            {
                if (!LimitScopes.Contains(scope))
                {
                    errors.Add(new DataValidationError(table, id, "limitScope", SchemaErrorKind.InvalidEnum, scope, "허용되지 않은 limitScope입니다."));
                }
                else if (scope != "None")
                {
                    TryReadRequiredInt(table, id, row, "limitCount", 1, int.MaxValue, errors, out _);
                    if (requireSuccessRuleWhenLimited || row.ContainsColumn("successRule"))
                        TryReadRequiredString(table, id, row, "successRule", errors, out _);
                }
                else if (row.ContainsColumn("limitCount"))
                {
                    errors.Add(new DataValidationError(table, id, "limitCount", SchemaErrorKind.ForbiddenField, "", "limitScope=None이면 limitCount를 지정할 수 없습니다."));
                }
            }
        }

        private static StagingReferenceStatus CheckReference(
            string sourceDomain,
            string sourceTable,
            string sourceId,
            string field,
            string targetId,
            StaticContentKind expectedKind,
            Dictionary<string, (string domain, string table, StaticContentKind kind)> globalIdOwners,
            IReadOnlyDictionary<string, StaticContentKind> registry,
            List<DataValidationError> errors,
            List<StagingPendingExternalReference> pendingExternals,
            ref int resolvedInternalCount)
        {
            if (IsLegacyOrForbiddenId(targetId))
            {
                errors.Add(new DataValidationError(sourceTable, sourceId, field, SchemaErrorKind.UnsupportedContent, targetId,
                    $"레거시 또는 금지 ID '{targetId}'를 참조할 수 없습니다."));
                return StagingReferenceStatus.InvalidReference;
            }

            if (globalIdOwners.TryGetValue(targetId, out var found))
            {
                if (found.kind != expectedKind)
                {
                    errors.Add(new DataValidationError(sourceTable, sourceId, field, SchemaErrorKind.ReferenceKindMismatch, targetId,
                        $"참조 '{targetId}'의 종류가 일치하지 않습니다 (기대: {expectedKind}, 실제: {found.kind})."));
                    return StagingReferenceStatus.InvalidReference;
                }
                resolvedInternalCount++;
                return StagingReferenceStatus.ResolvedInternal;
            }

            // 동일 도메인이 소유해야 하는 참조가 누락된 경우 즉시 실패 (외부 미완성 추적으로 우회 금지)
            string ownerDomain = ResolveExternalOwnerDomain(targetId, expectedKind);
            if (string.Equals(ownerDomain, sourceDomain, StringComparison.Ordinal))
            {
                errors.Add(new DataValidationError(sourceTable, sourceId, field, SchemaErrorKind.MissingReference, targetId,
                    $"동일 도메인('{sourceDomain}') 내부 참조 대상 '{targetId}'({expectedKind})이 누락되었습니다."));
                return StagingReferenceStatus.InvalidReference;
            }

            // 타 도메인 참조: 공식 등록표에 일치하는 종류로 등록된 경우에만 TrackedPendingExternal 허용
            if (registry.TryGetValue(targetId, out var registeredKind))
            {
                if (registeredKind != expectedKind)
                {
                    errors.Add(new DataValidationError(sourceTable, sourceId, field, SchemaErrorKind.ReferenceKindMismatch, targetId,
                        $"공식 등록표의 '{targetId}' 종류가 일치하지 않습니다 (기대: {expectedKind}, 등록: {registeredKind})."));
                    return StagingReferenceStatus.InvalidReference;
                }
                pendingExternals.Add(new StagingPendingExternalReference(sourceDomain, sourceTable, sourceId, field, targetId, expectedKind, ownerDomain));
                return StagingReferenceStatus.TrackedPendingExternal;
            }

            errors.Add(new DataValidationError(sourceTable, sourceId, field, SchemaErrorKind.MissingReference, targetId,
                $"참조 대상 '{targetId}'이 현재 staging에도 없고 RD-18 공식 등록표에도 존재하지 않습니다."));
            return StagingReferenceStatus.InvalidReference;
        }

        private static bool IsLegacyOrForbiddenId(string id)
        {
            if (ForbiddenIds.Contains(id)) return true;
            foreach (var p in LegacyPrefixes)
                if (id.StartsWith(p, StringComparison.Ordinal)) return true;
            return false;
        }

        private static StaticContentKind? StaticKindFor(string table, string rowKind)
        {
            switch (table)
            {
                case SchemaTableNames.ClassDef: return StaticContentKind.Class;
                case SchemaTableNames.CardDef: return StaticContentKind.Card;
                case SchemaTableNames.AllyMonsterDef: return rowKind == "Token" ? StaticContentKind.Token : StaticContentKind.AllyMonster;
                case SchemaTableNames.EnemyDef: return StaticContentKind.Enemy;
                case SchemaTableNames.BossPatternDef: return StaticContentKind.BossPattern;
                case SchemaTableNames.EncounterDef: return StaticContentKind.Encounter;
                case SchemaTableNames.StatusDef: return StaticContentKind.Status;
                case SchemaTableNames.FloorEffectDef: return StaticContentKind.FloorEffect;
                case SchemaTableNames.RelicDef: return StaticContentKind.Relic;
                case SchemaTableNames.EffectDef: return StaticContentKind.Effect;
                case SchemaTableNames.EvolutionPathDef: return StaticContentKind.EvolutionPath;
                case SchemaTableNames.FusionRecipeDef: return StaticContentKind.FusionRecipe;
                case SchemaTableNames.PoolDef: return StaticContentKind.Pool;
                case SchemaTableNames.EventDef: return StaticContentKind.Event;
                case SchemaTableNames.MapSlotTemplate: return StaticContentKind.MapSlotTemplate;
                case SchemaTableNames.NodeBuffDef: return StaticContentKind.NodeBuff;
                default: return null;
            }
        }

        private static StaticContentKind? PoolEntryKindFor(string poolKind)
        {
            switch (poolKind)
            {
                case "Card": return StaticContentKind.Card;
                case "Relic": return StaticContentKind.Relic;
                case "NodeBuff": return StaticContentKind.NodeBuff;
                case "Event": return StaticContentKind.Event;
                case "Enemy": return StaticContentKind.Enemy;
                default: return null;
            }
        }

        private static bool TryReadRequiredString(string table, string recordId, DataRow row, string field, List<DataValidationError> errors, out string value)
        {
            value = null;
            if (!row.TryGetRaw(field, out object raw) || raw == null)
            {
                errors.Add(new DataValidationError(table, recordId, field, SchemaErrorKind.MissingRequiredField, "null", $"필수 문자열 필드 '{field}'가 누락되었습니다."));
                return false;
            }
            if (!(raw is string s))
            {
                errors.Add(new DataValidationError(table, recordId, field, SchemaErrorKind.InvalidType, raw.ToString(), $"필드 '{field}'는 문자열이어야 합니다."));
                return false;
            }
            if (string.IsNullOrWhiteSpace(s))
            {
                errors.Add(new DataValidationError(table, recordId, field, SchemaErrorKind.EmptyId, s, $"필수 문자열 필드 '{field}'가 비어 있습니다."));
                return false;
            }
            value = s;
            return true;
        }

        private static bool TryReadRequiredInt(string table, string recordId, DataRow row, string field, int min, int max, List<DataValidationError> errors, out int value)
        {
            value = 0;
            if (!row.TryGetRaw(field, out object raw) || raw == null)
            {
                errors.Add(new DataValidationError(table, recordId, field, SchemaErrorKind.MissingRequiredField, "null", $"필수 정수 필드 '{field}'가 누락되었습니다."));
                return false;
            }
            if (!(raw is double d) || double.IsNaN(d) || double.IsInfinity(d) || Math.Floor(d) != d || d < int.MinValue || d > int.MaxValue)
            {
                errors.Add(new DataValidationError(table, recordId, field, SchemaErrorKind.InvalidType, raw.ToString(), $"필드 '{field}'는 정수여야 합니다."));
                return false;
            }
            int parsed = (int)d;
            if (parsed < min || parsed > max)
            {
                errors.Add(new DataValidationError(table, recordId, field, SchemaErrorKind.OutOfRange, parsed.ToString(CultureInfo.InvariantCulture), $"필드 '{field}' 값 {parsed}가 허용 범위 [{min}, {max}] 밖입니다."));
                return false;
            }
            value = parsed;
            return true;
        }
    }
}
