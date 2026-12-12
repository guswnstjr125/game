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
            "EFF.RELIC.N01", "EFF.RELIC.N02", "EFF.RELIC.N03", "EFF.RELIC.N04",
            "EFF.RELIC.N05", "EFF.RELIC.N06", "EFF.RELIC.N07", "EFF.RELIC.N08",
            "EFF.RELIC.B01", "EFF.RELIC.B02", "EFF.RELIC.B03", "EFF.RELIC.B04"
        });

        private static readonly HashSet<string> LimitScopes =
            new HashSet<string>(StringComparer.Ordinal) { "None", "Round", "Combat", "Visit", "OriginalCard" };

        private static readonly HashSet<string> LegacyPrefixes =
            new HashSet<string>(StringComparer.Ordinal) { "REL_", "NEC_MON_", "ELE_MON_", "BEA_MON_", "HOL_MON_" };

        private static readonly HashSet<string> ForbiddenIds =
            new HashSet<string>(StringComparer.Ordinal) { "STATUS_TAUNT", "RD15_C_G20", "RD15_C_G21", "RD15_C_G24" };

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

        /// <summary>공유 테이블 행의 공식 소유 도메인 파일명을 반환한다. 특정 도메인에 고정되지 않는 경우 null.</summary>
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
                case SchemaTableNames.EffectDef:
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
                case SchemaTableNames.CardDef:
                    if (id.StartsWith("CUR_", StringComparison.Ordinal) || id.StartsWith("RD15_C_G", StringComparison.Ordinal)) return "cards-common.xlsx";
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
                case StaticContentKind.Status:
                case StaticContentKind.FloorEffect:
                case StaticContentKind.NodeBuff:
                    return "statuses-buffs.xlsx";
                case StaticContentKind.Relic:
                    return RelicsDomainFile;
                case StaticContentKind.Card:
                    if (targetId.StartsWith("CUR_", StringComparison.Ordinal) || targetId.StartsWith("RD15_C_G", StringComparison.Ordinal))
                        return "cards-common.xlsx";
                    if (targetId.StartsWith("RD15_C_NEC_", StringComparison.Ordinal)) return "cards-nec.xlsx";
                    if (targetId.StartsWith("RD15_C_ELE_", StringComparison.Ordinal)) return "cards-ele.xlsx";
                    if (targetId.StartsWith("RD15_C_BEA_", StringComparison.Ordinal)) return "cards-bea.xlsx";
                    if (targetId.StartsWith("RD15_C_HOL_", StringComparison.Ordinal)) return "cards-hol.xlsx";
                    return "cards-common.xlsx";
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
        /// 미등록 ID·동일 도메인 누락·종류 불일치·소유권 충돌·중복 ID는 모두 실패 처리한다.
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
                            effectRowsById[id] = row;
                    }
                }
            }

            // 2차 패스: 도메인별 스키마 및 내부·외부 참조 3상태 검증
            if (tableRowsById.TryGetValue(SchemaTableNames.EffectDef, out var effects))
            {
                foreach (var kv in effects)
                {
                    ValidateStagingEffect(kv.Value.domain, kv.Key, kv.Value.row, globalIdOwners, registry, errors, pendingExternals, ref resolvedInternalCount);
                }
            }

            if (tableRowsById.TryGetValue(SchemaTableNames.RelicDef, out var relics))
            {
                foreach (var kv in relics)
                {
                    ValidateStagingRelic(kv.Value.domain, kv.Key, kv.Value.row, effectRowsById, globalIdOwners, registry, errors, pendingExternals, ref resolvedInternalCount);
                }
            }

            if (tableRowsById.TryGetValue(SchemaTableNames.PoolDef, out var pools))
            {
                foreach (var kv in pools)
                {
                    ValidateStagingPool(kv.Value.domain, kv.Key, kv.Value.row, globalIdOwners, registry, errors, pendingExternals, ref resolvedInternalCount);
                }
            }

            return new CatalogStagingValidationResult(errors, pendingExternals, resolvedInternalCount);
        }

        private static void ValidateStagingEffect(
            string domain,
            string id,
            DataRow row,
            Dictionary<string, (string domain, string table, StaticContentKind kind)> globalIdOwners,
            IReadOnlyDictionary<string, StaticContentKind> registry,
            List<DataValidationError> errors,
            List<StagingPendingExternalReference> pendingExternals,
            ref int resolvedInternalCount)
        {
            if (!row.TryGetRaw("kind", out object rawKind) || !(rawKind is string kind) || string.IsNullOrWhiteSpace(kind))
                return;

            if (!DataSchemaValidator.IsApprovedEffectKind(kind))
            {
                errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "kind", SchemaErrorKind.InvalidEnum, kind,
                    $"승인되지 않은 EffectDef.kind '{kind}'입니다 (RD-18 §6·§16.3)."));
            }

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

            if (row.ContainsColumn("amount"))
                TryReadRequiredInt(SchemaTableNames.EffectDef, id, row, "amount", 0, int.MaxValue, errors, out _);

            if (row.ContainsColumn("minFinalDamage"))
                TryReadRequiredInt(SchemaTableNames.EffectDef, id, row, "minFinalDamage", 1, int.MaxValue, errors, out _);

            if (kind == "IncomingFlatReduction" && !row.ContainsColumn("minFinalDamage"))
            {
                errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "minFinalDamage", SchemaErrorKind.MissingRequiredField, "",
                    "IncomingFlatReduction 효과는 최소 피해 하한(minFinalDamage >= 1)이 필수입니다 (RD-17 B01, RD-18 §16.3)."));
            }

            // 유물 N05/N06 증분 수정 의미 보존 검증 (RD-18 §16.3, IMP-043A A-04)
            if (id == "EFF.RELIC.N05" && (kind != "Shield" || appMode != "ModifyDelta"))
            {
                errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "applicationMode", SchemaErrorKind.RuleInvariantViolation, $"{kind}/{appMode}",
                    "EFF.RELIC.N05(철 파편)는 Shield + ModifyDelta로 증분 수정 의미를 보존해야 합니다."));
            }
            if (id == "EFF.RELIC.N06" && (kind != "ApplyStatus" || appMode != "ModifyDelta"))
            {
                errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "applicationMode", SchemaErrorKind.RuleInvariantViolation, $"{kind}/{appMode}",
                    "EFF.RELIC.N06(독안개 병)는 ApplyStatus + ModifyDelta로 증분 수정 의미를 보존해야 합니다."));
            }

            if (row.ContainsColumn("statusId") && TryReadRequiredString(SchemaTableNames.EffectDef, id, row, "statusId", errors, out string statusId))
            {
                CheckReference(domain, SchemaTableNames.EffectDef, id, "statusId", statusId, StaticContentKind.Status, globalIdOwners, registry, errors, pendingExternals, ref resolvedInternalCount);
            }

            if (row.ContainsColumn("curseCardId") && TryReadRequiredString(SchemaTableNames.EffectDef, id, row, "curseCardId", errors, out string curseId))
            {
                CheckReference(domain, SchemaTableNames.EffectDef, id, "curseCardId", curseId, StaticContentKind.Card, globalIdOwners, registry, errors, pendingExternals, ref resolvedInternalCount);
                if (curseId != SchemaInvariants.BattleGeneratedCurseId)
                {
                    errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "curseCardId", SchemaErrorKind.RuleInvariantViolation, curseId,
                        $"전투 생성 저주는 {SchemaInvariants.BattleGeneratedCurseId}만 허용됩니다 (RD-18 §11)."));
                }
            }
        }

        private static void ValidateStagingRelic(
            string domain,
            string id,
            DataRow row,
            Dictionary<string, DataRow> effectRowsById,
            Dictionary<string, (string domain, string table, StaticContentKind kind)> globalIdOwners,
            IReadOnlyDictionary<string, StaticContentKind> registry,
            List<DataValidationError> errors,
            List<StagingPendingExternalReference> pendingExternals,
            ref int resolvedInternalCount)
        {
            if (!row.TryGetRaw("kind", out object rawKind) || !(rawKind is string kind))
                return;
            if (kind != "Normal" && kind != "Boss")
            {
                errors.Add(new DataValidationError(SchemaTableNames.RelicDef, id, "kind", SchemaErrorKind.InvalidEnum, kind,
                    "RelicDef.kind는 Normal 또는 Boss여야 합니다."));
            }

            if (!row.ContainsColumn("poolId"))
            {
                errors.Add(new DataValidationError(SchemaTableNames.RelicDef, id, "poolId", SchemaErrorKind.MissingRequiredField, "", "RelicDef는 poolId가 필수입니다."));
            }
            else if (TryReadRequiredString(SchemaTableNames.RelicDef, id, row, "poolId", errors, out string poolId))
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

            if (!row.ContainsColumn("effectId"))
            {
                errors.Add(new DataValidationError(SchemaTableNames.RelicDef, id, "effectId", SchemaErrorKind.MissingRequiredField, "", "RelicDef는 effectId가 필수입니다."));
            }
            else if (TryReadRequiredString(SchemaTableNames.RelicDef, id, row, "effectId", errors, out string effectId))
            {
                if (DataSchemaValidator.IsApprovedHandlerId(effectId))
                {
                    errors.Add(new DataValidationError(SchemaTableNames.RelicDef, id, "effectId", SchemaErrorKind.UnsupportedContent, effectId,
                        "유물은 특수 HandlerId를 호출할 수 없습니다 (RD-18 §6)."));
                }
                else
                {
                    CheckReference(domain, SchemaTableNames.RelicDef, id, "effectId", effectId, StaticContentKind.Effect, globalIdOwners, registry, errors, pendingExternals, ref resolvedInternalCount);
                }
            }

            // 한도 규칙 검증 (RD-18 §5)
            if (row.ContainsColumn("limitScope") || row.ContainsColumn("limitCount"))
            {
                if (TryReadRequiredString(SchemaTableNames.RelicDef, id, row, "limitScope", errors, out string scope))
                {
                    if (!LimitScopes.Contains(scope))
                    {
                        errors.Add(new DataValidationError(SchemaTableNames.RelicDef, id, "limitScope", SchemaErrorKind.InvalidEnum, scope,
                            "허용되지 않은 limitScope입니다."));
                    }
                    else if (scope != "None")
                    {
                        TryReadRequiredInt(SchemaTableNames.RelicDef, id, row, "limitCount", 1, int.MaxValue, errors, out _);
                        TryReadRequiredString(SchemaTableNames.RelicDef, id, row, "successRule", errors, out _);
                    }
                    else if (row.ContainsColumn("limitCount"))
                    {
                        errors.Add(new DataValidationError(SchemaTableNames.RelicDef, id, "limitCount", SchemaErrorKind.ForbiddenField, "",
                            "limitScope=None이면 limitCount를 지정할 수 없습니다."));
                    }
                }
            }

            // 층별 자격 검증 (RD-18 §16.3, IMP-043A A-05): 보스 유물은 staging에서 eligibleFloors 필수(1~4층)
            if (kind == "Boss")
            {
                if (!row.ContainsColumn("eligibleFloors"))
                {
                    errors.Add(new DataValidationError(SchemaTableNames.RelicDef, id, "eligibleFloors", SchemaErrorKind.MissingRequiredField, "",
                        "보스 유물은 eligibleFloors(1~4층 배열)가 필수입니다 (RD-18 §16.3)."));
                }
                else
                {
                    DataSchemaValidator.TryReadDistinctIntArray(SchemaTableNames.RelicDef, id, row, "eligibleFloors", 1, 4, errors, out _);
                }
            }
            else if (row.ContainsColumn("eligibleFloors"))
            {
                DataSchemaValidator.TryReadDistinctIntArray(SchemaTableNames.RelicDef, id, row, "eligibleFloors", 1, SchemaInvariants.FloorCount, errors, out _);
            }

            // N08 Visit 한도 검증
            if (row.TryGetRaw("effectId", out object rawEff) && rawEff is string effKey
                && effectRowsById.TryGetValue(effKey, out var effRow)
                && effRow.TryGetRaw("kind", out object rawEffKind) && rawEffKind is string effKind)
            {
                if (effKind == "ShopRefreshFree")
                {
                    if (!row.TryGetRaw("limitScope", out object sc) || !(sc is string s) || s != "Visit")
                    {
                        errors.Add(new DataValidationError(SchemaTableNames.RelicDef, id, "limitScope", SchemaErrorKind.RuleInvariantViolation, sc?.ToString() ?? "",
                            "ShopRefreshFree 유물은 limitScope=Visit이어야 합니다 (RD-17 N08, RD-18 §16.3)."));
                    }
                }
            }
        }

        private static void ValidateStagingPool(
            string domain,
            string id,
            DataRow row,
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
