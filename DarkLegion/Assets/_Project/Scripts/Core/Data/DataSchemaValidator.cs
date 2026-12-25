using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;

namespace DarkLegion.Core
{
    /// <summary>
    /// RD-18 논리 테이블 16종 스키마 및 공통 검증기 (`RD-18` §2~§12, `RD-03` §3~§4).
    /// 누락 필드 자동 보정, 묵시적 타입 변환, 중복 ID 덮어쓰기, 잘못된 참조 대체, 레거시 폴백을 일체 금지한다.
    /// 오류가 1건이라도 수집되면 <see cref="SchemaValidationResult.Catalog"/>는 항상 null을 반환한다.
    /// </summary>
    public static class DataSchemaValidator
    {
        private static readonly HashSet<string> CardKinds = new HashSet<string>(StringComparer.Ordinal) { "Monster", "Skill", "Curse" };
        private static readonly HashSet<string> AllyMonsterKinds = new HashSet<string>(StringComparer.Ordinal) { "Normal", "Token", "Fusion", "Evolution" };
        private static readonly HashSet<string> EnemyKinds = new HashSet<string>(StringComparer.Ordinal) { "Normal", "Elite", "Boss" };
        private static readonly HashSet<string> RelicKinds = new HashSet<string>(StringComparer.Ordinal) { "Normal", "Boss", "Starter" };
        private static readonly HashSet<string> MapSlotKinds = new HashSet<string>(StringComparer.Ordinal) { "Battle", "Elite", "Boss", "Event", "Rest", "Shop", RunEventDataSchema.RestOrEventKind };
        private static readonly HashSet<string> PoolKinds = new HashSet<string>(StringComparer.Ordinal) { "Card", "Relic", "NodeBuff", "Event", "Enemy" };
        private static readonly HashSet<string> LimitScopes = new HashSet<string>(StringComparer.Ordinal) { "None", "Round", "Combat", "Visit", "OriginalCard" };
        private static readonly HashSet<string> ClassKinds = new HashSet<string>(StringComparer.Ordinal) { "Playable", "Reserved" };
        private static readonly HashSet<string> FloorEffectKinds = new HashSet<string>(StringComparer.Ordinal) { "FloorDebuff", "FloorRule" };
        private static readonly HashSet<string> EventKinds = new HashSet<string>(StringComparer.Ordinal) { "Standard", "BloodAltar", "SpecialCombat" };
        private static readonly HashSet<string> NodeBuffKinds = new HashSet<string>(StringComparer.Ordinal) { "NodeBuff" };
        private static readonly HashSet<string> BossPatternKinds = new HashSet<string>(StringComparer.Ordinal) { "Cycle", "Phase", "OfficialCycle" };
        private static readonly HashSet<string> FusionRecipeKinds = new HashSet<string>(StringComparer.Ordinal) { "Recipe" };
        private static readonly HashSet<string> EvolutionPathKinds = new HashSet<string>(StringComparer.Ordinal) { "Evolution" };

        /// <summary>RD-18 §6 승인 전투형 상태 8종. STATUS_TAUNT·Silenced·Frozen·CannotDraw는 금지된다.</summary>
        private static readonly HashSet<string> ApprovedStatusKinds = new HashSet<string>(StringComparer.Ordinal)
        {
            "Burn", "Poison", "Weak", "Vulnerable", "Shield", "Bind", "Stun", "CannotHeal"
        };

        /// <summary>RD-18 §6 금지 상태 키워드/ID.</summary>
        private static readonly HashSet<string> ForbiddenStatuses = new HashSet<string>(StringComparer.Ordinal)
        {
            "STATUS_TAUNT", "Taunt", "Silenced", "Frozen", "CannotDraw"
        };

        /// <summary>RD-18 §6·§16.3·§18(10) 승인 EffectDef 유형 (기존 15종, IMP-040B ExtraAttack, IMP-038 Composite, IMP-109 CardCostReduction).</summary>
        private static readonly HashSet<string> ApprovedEffectKinds = new HashSet<string>(StringComparer.Ordinal)
        {
            "Damage", "DirectAttackModify", "Shield", "Heal", "CrystalRefund", "CrystalGain",
            "Draw", "Discard", "Exhaust", "ApplyStatus", "RemoveStatus", "CreateToken", "AllyAtkAdd",
            "ShopRefreshFree", "IncomingFlatReduction", "ExtraAttack", "CardCostReduction", "Composite"
        };

        /// <summary>RD-18 §16.3 EffectDef.applicationMode 허용값 (생략 시 Grant).</summary>
        private static readonly HashSet<string> ApprovedApplicationModes = new HashSet<string>(StringComparer.Ordinal)
        {
            "Grant", "ModifyDelta"
        };

        /// <summary>RD-18 §6 특수 규칙 HandlerId (유물과 노드 버프는 호출 금지).</summary>
        private static readonly HashSet<string> ApprovedHandlerIds = new HashSet<string>(StringComparer.Ordinal)
        {
            "Sacrifice", "Fusion", "Evolution", "Revive", "Execute", "BossPhase", "CreateBattleCurse", "CrusadePressure"
        };

        /// <summary>
        /// RD-18 §6.17·§7 (FIX-QA-05 #379, PMD-A14-2): 공식 노드 버프 3종의 효과 ID·효과 kind·수치.
        /// NodeBuffDef.value와 연결된 EffectDef.amount는 각각 이 수치와 같아야 한다. 공식 3종 밖으로 일반화하지 않는다.
        /// 런타임 효과는 Core 상수(NodeBuffDefinition.Official*)가 계산하며 이 표는 데이터 검증에만 쓴다.
        /// </summary>
        internal static readonly IReadOnlyDictionary<string, (string EffectId, string EffectKind, int Value)> OfficialNodeBuffEffects =
            new Dictionary<string, (string EffectId, string EffectKind, int Value)>(StringComparer.Ordinal)
            {
                [NodeBuffIds.AllyAtk] = ("EFF.NB.ALLY_ATK", "AllyAtkAdd", 1),
                [NodeBuffIds.FirstCrystal] = ("EFF.NB.FIRST_CRYSTAL", "CrystalGain", 1),
                [NodeBuffIds.PlayerShield] = ("EFF.NB.PLAYER_SHIELD", "Shield", 4),
            };

        internal static bool IsApprovedHandlerId(string id) => id != null && ApprovedHandlerIds.Contains(id);
        internal static bool IsApprovedEffectKind(string kind) => kind != null && ApprovedEffectKinds.Contains(kind);
        internal static bool IsApprovedApplicationMode(string mode) => mode != null && ApprovedApplicationModes.Contains(mode);

        private static readonly HashSet<int> FixedNormalBattlePositions = new HashSet<int> { 1, 2, 7 };
        private static readonly HashSet<int> NonBattlePositions = new HashSet<int> { 3, 4, 6, 8 };

        public static SchemaValidationResult Validate(GameData data, SchemaValidationOptions options = null)
        {
            var errors = new List<DataValidationError>();
            var warnings = new List<DataValidationError>();
            if (data == null)
            {
                errors.Add(new DataValidationError("", "", "", SchemaErrorKind.MissingTable, "null", "GameData 입력이 null입니다."));
                return SchemaValidationResult.Failed(errors);
            }

            var effectiveOptions = options ?? SchemaValidationOptions.StrictFullCatalog;

            // 1) 필수 논리 테이블 16종 존재 검증
            var tableRows = new Dictionary<string, IReadOnlyList<DataRow>>(StringComparer.Ordinal);
            foreach (string tableName in SchemaTableNames.All)
            {
                if (!data.HasSheet(tableName))
                {
                    errors.Add(new DataValidationError(tableName, "", "table", SchemaErrorKind.MissingTable, tableName, "필수 RD-18 논리 테이블이 누락되었습니다."));
                }
                else
                {
                    tableRows[tableName] = data.Rows(tableName);
                }
            }

            // 2) 1차 패스: 모든 테이블의 ID 유일성(카탈로그 전역 + 테이블 내부), 필수 공통 필드, 기본 타입·범위·열거형 검증
            var globalIds = new Dictionary<string, string>(StringComparer.Ordinal);
            var globalIdKinds = new Dictionary<string, StaticContentKind?>(StringComparer.Ordinal);
            var staticIndex = new Dictionary<StaticContentId, string>();
            var indexedTables = new Dictionary<string, Dictionary<string, DataRow>>(StringComparer.Ordinal);
            var tableKinds = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);

            foreach (string tableName in SchemaTableNames.All)
            {
                indexedTables[tableName] = new Dictionary<string, DataRow>(StringComparer.Ordinal);
                tableKinds[tableName] = new Dictionary<string, string>(StringComparer.Ordinal);
                if (!tableRows.TryGetValue(tableName, out var rows)) continue;

                for (int i = 0; i < rows.Count; i++)
                {
                    var row = rows[i];
                    string fallbackId = $"row[{i}]";
                    if (!TryReadRequiredString(tableName, fallbackId, row, "id", errors, out string id, isIdField: true))
                    {
                        continue;
                    }

                    if (indexedTables[tableName].ContainsKey(id))
                    {
                        errors.Add(new DataValidationError(tableName, id, "id", SchemaErrorKind.DuplicateId, id, "테이블 내 중복 ID는 허용되지 않습니다."));
                        continue;
                    }
                    if (globalIds.TryGetValue(id, out string ownerTable))
                    {
                        errors.Add(new DataValidationError(tableName, id, "id", SchemaErrorKind.DuplicateId, id, $"카탈로그 전역 중복 ID입니다 (이미 {ownerTable}에 등록됨)."));
                        continue;
                    }

                    // displayName 필수(비어 있지 않은 문자열, ID와 별개)
                    TryReadRequiredString(tableName, id, row, "displayName", errors, out _);

                    if (tableName != SchemaTableNames.EffectDef && row.ContainsColumn("branches"))
                        errors.Add(new DataValidationError(tableName, id, "branches", SchemaErrorKind.RuleInvariantViolation,
                            "", "branches는 Composite EffectDef 전용 필드입니다."));

                    // kind 필수 + 테이블별 허용 열거형 검증
                    if (TryReadRequiredString(tableName, id, row, "kind", errors, out string kind))
                    {
                        ValidateTableKindEnum(tableName, id, kind, errors);
                        tableKinds[tableName][id] = kind;
                    }

                    indexedTables[tableName][id] = row;
                    globalIds[id] = tableName;

                    StaticContentKind? staticKind = StaticKindFor(tableName, tableKinds[tableName].TryGetValue(id, out string resolvedKind) ? resolvedKind : null);
                    globalIdKinds[id] = staticKind;
                    if (staticKind.HasValue)
                    {
                        staticIndex[new StaticContentId(staticKind.Value, id)] = tableName;
                    }
                }
            }

            // 3) 2차 패스: 테이블별 필수 필드, 타입, 범위, 참조 무결성, 종류 불일치 및 도메인 규칙 검증
            ValidateClassDefs(
                indexedTables[SchemaTableNames.ClassDef],
                tableKinds[SchemaTableNames.ClassDef],
                tableKinds[SchemaTableNames.RelicDef],
                effectiveOptions.Context == CatalogValidationContext.Official,
                staticIndex,
                globalIdKinds,
                errors);
            ValidateStatusDefs(indexedTables[SchemaTableNames.StatusDef], tableKinds[SchemaTableNames.StatusDef], errors);
            ValidateEffectDefs(indexedTables[SchemaTableNames.EffectDef], tableKinds[SchemaTableNames.EffectDef], tableKinds[SchemaTableNames.CardDef], staticIndex, globalIdKinds, errors);
            ValidateFloorEffectDefs(indexedTables[SchemaTableNames.FloorEffectDef], staticIndex, globalIdKinds, errors);
            ValidateAllyMonsterDefs(indexedTables[SchemaTableNames.AllyMonsterDef], indexedTables[SchemaTableNames.ClassDef], tableKinds[SchemaTableNames.EffectDef], staticIndex, globalIdKinds, errors);
            ValidateCardDefs(indexedTables[SchemaTableNames.CardDef], tableKinds[SchemaTableNames.CardDef], indexedTables[SchemaTableNames.ClassDef], tableKinds[SchemaTableNames.EffectDef], indexedTables[SchemaTableNames.EffectDef], staticIndex, globalIdKinds, errors, warnings);
            // RD-18 §6.2·§6.4·§6.6 FIX-06: 스킬 전용 복합 효과(F7·F10~F13·F16·F17)는 7개 효과 참조 테이블 전체에서 스킬 카드 effectId 단독만 허용한다.
            foreach (string table in CompositeEffectSchema.AllEffectReferenceTables)
                foreach (var kv in indexedTables[table])
                {
                    CompositeEffectSchema.ValidateSkillOnlyReferences(table, kv.Key, kv.Value, indexedTables[SchemaTableNames.EffectDef], errors);
                    // RD-18 §6.10 FIX-05: 공용·저주 카드 효과는 CardDef만 참조한다.
                    CompositeEffectSchema.ValidateCommonEffectReferences(table, kv.Key, kv.Value, errors);
                    // RD-18 §6.12 (IMP-041A D-1): 적 효과 EFF.ENE.*는 EnemyDef만 참조한다.
                    EnemyDataSchema.ValidateEnemyEffectReferences(table, kv.Key, kv.Value, errors);
                    // RD-18 §6.13 (IMP-041B FIX-06): 보스 효과 EFF.BOSS.*는 BossPatternDef만 참조한다.
                    BossPatternDataSchema.ValidateBossEffectReferences(table, kv.Key, kv.Value, errors);
                }
            // RD-18 §6.2·§6.4·§6.6·§6.8 (IMP-039B·039C·039D): 클래스 카드 도메인 소유 효과는 같은 클래스 카드만 참조, 공식 Exhaust 필수 및 공식 HOL 카드 34종 검사.
            // RD-18 §6.10 (IMP-039E FIX-02·04·05·07·PM-FIX-01·02): 카드 종류 계약과 공식 카드 고정. RD15_C_G*는 항상 고정 검증한다.
            // CUR_001~005 공식 저주 고정과 Curse effectId 필수는 호출자가 정한 검증 문맥(Official)으로만 켠다. 카탈로그 데이터로 추론하지 않는다.
            var effectRowsForCards = indexedTables[SchemaTableNames.EffectDef];
            bool commonOfficial = effectiveOptions.Context == CatalogValidationContext.Official;
            foreach (var kv in indexedTables[SchemaTableNames.CardDef])
            {
                ValidateCardEffectOwnership(kv.Key, kv.Value, errors);
                CompositeEffectSchema.ValidateRequiredCardExhaust(kv.Key, kv.Value, errors);
                CompositeEffectSchema.ValidateOfficialHolCardContract(kv.Key, kv.Value, errors);
                CompositeEffectSchema.ValidateCardKindContract(kv.Key, kv.Value, commonOfficial, errors);
                CompositeEffectSchema.ValidateOfficialCommonCardContract(kv.Key, kv.Value, commonOfficial, errors);
                TrapDataSchema.ValidateCard(kv.Key, kv.Value, errors);
                string cardClass = kv.Value.TryGetRaw("classId", out object rawCardClass) ? rawCardClass as string : null;
                if (cardClass == "COM" || cardClass == "CUR")
                    foreach (var (field, effectId) in CardEffectRefs(kv.Value))
                        CompositeEffectSchema.ValidateCommonCardCapabilities(kv.Key, field, effectId,
                            effectRowsForCards.TryGetValue(effectId, out DataRow effectRow) ? effectRow : null, errors);
            }
            TrapDataSchema.ValidateReferences(table => indexedTables[table], errors);
            // RD-18 §11 (IMP-039E FIX-01): curseCardId 대상은 저주 카드여야 한다. RD-12·RD-15 R4-C (FIX-03): 카드 풀 저주 금지·POOL.COMMON 27종
            DataRow LoadedCard(string cardId) => indexedTables[SchemaTableNames.CardDef].TryGetValue(cardId, out DataRow c) ? c : null;
            foreach (string curseTable in new[] { SchemaTableNames.EffectDef, SchemaTableNames.BossPatternDef, SchemaTableNames.EnemyDef })
                foreach (var kv in indexedTables[curseTable])
                    if (kv.Value.TryGetRaw("curseCardId", out object rawCurse) && rawCurse is string curse && !string.IsNullOrWhiteSpace(curse))
                        CompositeEffectSchema.ValidateCurseCardTarget(curseTable, kv.Key, curse, LoadedCard(curse), errors);
            foreach (var kv in indexedTables[SchemaTableNames.PoolDef])
                CompositeEffectSchema.ValidateCommonPoolRules(kv.Key, kv.Value, LoadedCard, errors);
            ValidateEnemyDefs(indexedTables[SchemaTableNames.EnemyDef], tableKinds[SchemaTableNames.EnemyDef], staticIndex, globalIdKinds, errors);
            // RD-18 §6.12 (IMP-041A D-1·D-2·FIX-01~05·07): 공식 일반·정예 적 20종 고정은 모든 문맥에서 ID로 켠다.
            // 공식 ID 공간의 미등록 ID 거부와 20종·효과 6종 존재(FIX-06)는 Official 문맥 + 수량 불변량 강제(공식 전체 카탈로그)일 때만 켠다.
            bool officialFullCatalog = effectiveOptions.Context == CatalogValidationContext.Official && effectiveOptions.EnforceExactCatalogCounts;
            foreach (var kv in indexedTables[SchemaTableNames.EnemyDef])
            {
                EnemyDataSchema.ValidateEnemyRow(kv.Key, kv.Value, officialFullCatalog, errors);
                BossPatternDataSchema.ValidateBossEnemyRow(kv.Key, kv.Value, officialFullCatalog, errors);
            }
            foreach (var table in indexedTables)
                foreach (var kv in table.Value)
                {
                    EnemyDataSchema.ValidateFieldPlacement(table.Key, kv.Key, kv.Value, errors);
                    BossPatternDataSchema.ValidateFieldPlacement(table.Key, kv.Key, kv.Value, errors);
                }
            if (officialFullCatalog)
            {
                EnemyDataSchema.ValidateOfficialPresence(indexedTables[SchemaTableNames.EnemyDef].Keys, indexedTables[SchemaTableNames.EffectDef].Keys, fullCatalog: true, errors);
                BossPatternDataSchema.ValidateOfficialPresence(
                    indexedTables[SchemaTableNames.EnemyDef].Keys,
                    indexedTables[SchemaTableNames.BossPatternDef].Keys,
                    indexedTables[SchemaTableNames.EffectDef].Keys,
                    fullCatalog: true, errors);
            }
            ValidateBossPatternDefs(indexedTables[SchemaTableNames.BossPatternDef], tableKinds[SchemaTableNames.EnemyDef], indexedTables[SchemaTableNames.CardDef], officialFullCatalog, staticIndex, globalIdKinds, errors);
            // RD-18 §6.14 (IMP-041C D-1·D-2a·D-2b·D-3·FIX-03~05): 편성 구조·생성 제한은 모든 문맥, 공식 25종 정확값·미등록 거부는 Official 문맥,
            // 25종 존재는 Official 문맥 + 수량 불변량 강제(공식 전체 카탈로그)일 때만 켠다. Legacy로 자동 강등하지 않는다.
            ValidateEncounterDefs(indexedTables[SchemaTableNames.EncounterDef], tableKinds[SchemaTableNames.EncounterDef], indexedTables[SchemaTableNames.EnemyDef],
                effectiveOptions.Context == CatalogValidationContext.Official, staticIndex, globalIdKinds, errors);
            if (officialFullCatalog)
                EncounterDataSchema.ValidateOfficialPresence(indexedTables[SchemaTableNames.EncounterDef].Keys, fullCatalog: true, errors);
            ValidateRelicDefs(indexedTables[SchemaTableNames.RelicDef], tableKinds[SchemaTableNames.RelicDef], tableKinds[SchemaTableNames.EffectDef], staticIndex, globalIdKinds, errors);
            ValidateNodeBuffDefs(indexedTables[SchemaTableNames.NodeBuffDef], indexedTables[SchemaTableNames.EffectDef], officialFullCatalog, staticIndex, globalIdKinds, errors);
            ValidateFusionRecipeDefs(indexedTables[SchemaTableNames.FusionRecipeDef], tableKinds[SchemaTableNames.AllyMonsterDef], staticIndex, globalIdKinds, errors);
            ValidateEvolutionPathDefs(indexedTables[SchemaTableNames.EvolutionPathDef], tableKinds[SchemaTableNames.AllyMonsterDef], staticIndex, globalIdKinds, errors);
            ValidatePoolDefs(indexedTables[SchemaTableNames.PoolDef], tableKinds[SchemaTableNames.PoolDef], tableKinds[SchemaTableNames.RelicDef], staticIndex, globalIdKinds, errors);
            ValidateEventDefs(indexedTables[SchemaTableNames.EventDef], tableKinds[SchemaTableNames.EventDef], staticIndex, globalIdKinds, errors);
            ValidateMapSlotTemplates(indexedTables[SchemaTableNames.MapSlotTemplate], tableKinds[SchemaTableNames.MapSlotTemplate], staticIndex, globalIdKinds, errors);
            // RD-18 §6.16 (IMP-043B D-01·D-02·D-03·FIX-05): 선택지 선언 구조·RestOrEvent 위치는 모든 문맥, 공식 8종·45칸 정확값·미등록 거부는 Official 문맥,
            // 8종·45칸 존재와 층별 후보 6종·가중치 합 100은 Official 문맥 + 수량 불변량 강제(공식 전체 카탈로그)일 때만 켠다.
            bool checkOfficialRunEvents = effectiveOptions.Context == CatalogValidationContext.Official;
            foreach (var kv in indexedTables[SchemaTableNames.EventDef])
            {
                var refs = new List<(string field, string targetId, StaticContentKind kind)>();
                RunEventDataSchema.ValidateEventRow(kv.Key, kv.Value, checkOfficialRunEvents, errors, refs);
                foreach (var r in refs)
                    ValidateStaticReferenceValue(SchemaTableNames.EventDef, kv.Key, r.field, r.targetId, r.kind, staticIndex, globalIdKinds, errors);
            }
            foreach (var kv in indexedTables[SchemaTableNames.MapSlotTemplate])
                RunEventDataSchema.ValidateMapSlotRow(kv.Key, kv.Value, checkOfficialRunEvents, errors);
            if (officialFullCatalog)
            {
                RunEventDataSchema.ValidateOfficialEventPresence(indexedTables[SchemaTableNames.EventDef], errors);
                RunEventDataSchema.ValidateOfficialSlotPresence(indexedTables[SchemaTableNames.MapSlotTemplate].Keys, errors);
            }
            // RD-18 §6.3·§6.9: 몬스터 특성·선택 희생 범위·비례 피해·전투 상한·7테이블 차단 (전체 카탈로그는 모든 도메인이 있으므로 미참조도 검사)
            MonsterTraitSchema.Validate(indexedTables[SchemaTableNames.CardDef], indexedTables[SchemaTableNames.AllyMonsterDef],
                indexedTables[SchemaTableNames.EffectDef], _ => true, errors,
                indexedTables[SchemaTableNames.RelicDef], indexedTables[SchemaTableNames.NodeBuffDef],
                indexedTables[SchemaTableNames.FloorEffectDef], indexedTables[SchemaTableNames.EnemyDef], indexedTables[SchemaTableNames.BossPatternDef]);
            // RD-18 §6.11 (IMP-040E FIX-06·07): 공식 전체 카탈로그(Official 문맥 + 수량 불변량 강제)는 공용 몬스터 7종·특성 4종 전체가 필수다.
            if (effectiveOptions.Context == CatalogValidationContext.Official && effectiveOptions.EnforceExactCatalogCounts)
                MonsterTraitSchema.ValidateOfficialCommonMonsterPresence(indexedTables[SchemaTableNames.AllyMonsterDef], indexedTables[SchemaTableNames.EffectDef], errors);
            // RD-18 §5 D1 (IMP-040B): 원소 변환 형태 카드의 몬스터 원소 = 시작 스킬 분기 원소
            MonsterTraitSchema.ValidateElementForms(indexedTables[SchemaTableNames.CardDef], indexedTables[SchemaTableNames.AllyMonsterDef],
                indexedTables[SchemaTableNames.EffectDef], errors);
            // RD-18 §6.7 (IMP-040C FIX-03·06): 진화 경로 간 관계·Evolution 몬스터 카드 금지·활성화 경로·공유 키 결합
            MonsterTraitSchema.ValidateEvolutionRelations(indexedTables[SchemaTableNames.EvolutionPathDef], indexedTables[SchemaTableNames.AllyMonsterDef],
                indexedTables[SchemaTableNames.CardDef], indexedTables[SchemaTableNames.EffectDef], errors);

            // 4) 3차 패스: 공식 수량 및 전역 관계 불변량 검증 (`RD-18` §3·§11)
            ValidateCatalogInvariants(tableRows, tableKinds, indexedTables, effectiveOptions, errors);

            // 5) AllAoE × EncounterDef 실제 배치 층 교차 검증 (F89 / FIX-10A)
            DataSchemaContentRules.ValidateAllAoEPlacementCrossCheck(
                indexedTables[SchemaTableNames.EnemyDef],
                indexedTables[SchemaTableNames.BossPatternDef],
                indexedTables[SchemaTableNames.EncounterDef],
                errors);

            if (errors.Count > 0)
            {
                return SchemaValidationResult.Failed(errors);
            }

            var readOnlyTables = new Dictionary<string, IReadOnlyList<DataRow>>(StringComparer.Ordinal);
            foreach (var kv in tableRows)
            {
                var frozenRows = new DataRow[kv.Value.Count];
                for (int i = 0; i < kv.Value.Count; i++)
                {
                    frozenRows[i] = kv.Value[i].DeepCopyFrozen();
                }
                readOnlyTables[kv.Key] = new ReadOnlyCollection<DataRow>(frozenRows);
            }
            return SchemaValidationResult.Succeeded(new ValidatedSchemaCatalog(readOnlyTables, staticIndex), warnings);
        }

        private static void ValidateClassDefs(
            Dictionary<string, DataRow> rows,
            Dictionary<string, string> classKinds,
            Dictionary<string, string> relicKinds,
            bool officialContext,
            Dictionary<StaticContentId, string> staticIndex,
            Dictionary<string, StaticContentKind?> globalIdKinds,
            List<DataValidationError> errors)
        {
            var seenStartRelics = new HashSet<string>(StringComparer.Ordinal);
            foreach (var kv in rows)
            {
                string id = kv.Key;
                var row = kv.Value;
                classKinds.TryGetValue(id, out string classKind);
                if (!id.StartsWith("CLASS.", StringComparison.Ordinal))
                {
                    errors.Add(new DataValidationError(SchemaTableNames.ClassDef, id, "id", SchemaErrorKind.RuleInvariantViolation, id, "ClassDef ID는 'CLASS.' 접두사여야 합니다."));
                }
                if (row.ContainsColumn("startDeckSize"))
                {
                    if (TryReadRequiredInt(SchemaTableNames.ClassDef, id, row, "startDeckSize", 1, int.MaxValue, errors, out int deckSize)
                        && deckSize != SchemaInvariants.StartDeckSize)
                    {
                        errors.Add(new DataValidationError(SchemaTableNames.ClassDef, id, "startDeckSize", SchemaErrorKind.RuleInvariantViolation, deckSize.ToString(CultureInfo.InvariantCulture), $"시작 덱 크기는 {SchemaInvariants.StartDeckSize}이어야 합니다."));
                    }
                }
                if (row.ContainsColumn("baseCrystal"))
                {
                    if (TryReadRequiredInt(SchemaTableNames.ClassDef, id, row, "baseCrystal", 0, int.MaxValue, errors, out int crystal)
                        && crystal != SchemaInvariants.BaseCrystal)
                    {
                        errors.Add(new DataValidationError(SchemaTableNames.ClassDef, id, "baseCrystal", SchemaErrorKind.RuleInvariantViolation, crystal.ToString(CultureInfo.InvariantCulture), $"기본 Crystal은 {SchemaInvariants.BaseCrystal}이어야 합니다."));
                    }
                }
                if (row.ContainsColumn("handLimit"))
                {
                    if (TryReadRequiredInt(SchemaTableNames.ClassDef, id, row, "handLimit", 1, int.MaxValue, errors, out int hand)
                        && hand != SchemaInvariants.HandLimit)
                    {
                        errors.Add(new DataValidationError(SchemaTableNames.ClassDef, id, "handLimit", SchemaErrorKind.RuleInvariantViolation, hand.ToString(CultureInfo.InvariantCulture), $"손패 상한은 {SchemaInvariants.HandLimit}이어야 합니다."));
                    }
                }

                // PD-REV-01 A (D-114, RD-18 §12·§18): Playable 클래스의 고정 시작 유물 연결 (startRelicId)
                if (row.ContainsColumn("startRelicId"))
                {
                    if (id == "CLASS.NEU" || classKind != "Playable")
                    {
                        errors.Add(new DataValidationError(SchemaTableNames.ClassDef, id, "startRelicId", SchemaErrorKind.ForbiddenField, DescribeRaw(row, "startRelicId"),
                            "Playable 클래스만 startRelicId를 가질 수 있습니다 (CLASS.NEU·Reserved 금지, PD-REV-01 A)."));
                    }
                    else if (TryReadNonEmptyOptionalString(SchemaTableNames.ClassDef, id, row, "startRelicId", errors, out string startRelicId))
                    {
                        ValidateStaticReferenceValue(SchemaTableNames.ClassDef, id, "startRelicId", startRelicId, StaticContentKind.Relic, staticIndex, globalIdKinds, errors);
                        if (relicKinds.TryGetValue(startRelicId, out string rk) && rk != "Starter")
                        {
                            errors.Add(new DataValidationError(SchemaTableNames.ClassDef, id, "startRelicId", SchemaErrorKind.RuleInvariantViolation, startRelicId,
                                $"ClassDef.startRelicId는 Starter 종류의 RelicDef여야 합니다 (실제: {rk}, PD-REV-01 A)."));
                        }
                        if (!seenStartRelics.Add(startRelicId))
                        {
                            errors.Add(new DataValidationError(SchemaTableNames.ClassDef, id, "startRelicId", SchemaErrorKind.DuplicateId, startRelicId,
                                $"시작 유물 '{startRelicId}'가 다른 클래스와 중복 연결되었습니다 (PD-REV-01 A)."));
                        }
                    }
                }
                else if (officialContext && classKind == "Playable")
                {
                    errors.Add(new DataValidationError(SchemaTableNames.ClassDef, id, "startRelicId", SchemaErrorKind.MissingRequiredField, "",
                        "Playable ClassDef는 startRelicId가 필수입니다 (PD-REV-01 A, RD-18 §18)."));
                }
            }

            // 연결되지 않은 시작 유물(Starter) 거부 (Official 문맥 및 ClassDef 존재 시)
            if (officialContext && rows.Count > 0)
            {
                foreach (var kv in relicKinds)
                {
                    if (kv.Value == "Starter" && !seenStartRelics.Contains(kv.Key))
                    {
                        errors.Add(new DataValidationError(SchemaTableNames.RelicDef, kv.Key, "id", SchemaErrorKind.RuleInvariantViolation, kv.Key,
                            $"시작 유물 '{kv.Key}'가 어떤 Playable ClassDef.startRelicId에도 연결되지 않았습니다 (PD-REV-01 A)."));
                    }
                }
            }
        }

        private static void ValidateStatusDefs(
            Dictionary<string, DataRow> rows,
            Dictionary<string, string> kinds,
            List<DataValidationError> errors)
        {
            foreach (var kv in rows)
            {
                string id = kv.Key;
                var row = kv.Value;
                if (ForbiddenStatuses.Contains(id))
                {
                    errors.Add(new DataValidationError(SchemaTableNames.StatusDef, id, "id", SchemaErrorKind.UnsupportedContent, id, "RD-18 §6 금지 상태 ID는 등록할 수 없습니다."));
                }
                if (kinds.TryGetValue(id, out string kind))
                {
                    ValidateStatusMaxStacks(id, row, kind, errors);
                }
            }
        }

        /// <summary>
        /// RD-18 §11 (PMD-A14-1): maxStacks는 선택 필드다. 있으면 1 이상 정수이고 Burn·Poison은 20, Shield는 99다.
        /// 전체 스키마와 staging(CatalogStagingValidator, FIX-QA-05)이 함께 쓴다.
        /// </summary>
        internal static void ValidateStatusMaxStacks(string id, DataRow row, string kind, List<DataValidationError> errors)
        {
            if (kind == null || !row.ContainsColumn("maxStacks")) return;
            if (!TryReadRequiredInt(SchemaTableNames.StatusDef, id, row, "maxStacks", 1, int.MaxValue, errors, out int maxStacks)) return;
            if ((kind == "Burn" || kind == "Poison") && maxStacks != SchemaInvariants.MaxBurnOrPoisonStacks)
            {
                errors.Add(new DataValidationError(SchemaTableNames.StatusDef, id, "maxStacks", SchemaErrorKind.RuleInvariantViolation, maxStacks.ToString(CultureInfo.InvariantCulture), $"{kind} 최대 스택은 {SchemaInvariants.MaxBurnOrPoisonStacks}이어야 합니다."));
            }
            else if (kind == "Shield" && maxStacks != SchemaInvariants.MaxShield)
            {
                errors.Add(new DataValidationError(SchemaTableNames.StatusDef, id, "maxStacks", SchemaErrorKind.RuleInvariantViolation, maxStacks.ToString(CultureInfo.InvariantCulture), $"Shield 최대치는 {SchemaInvariants.MaxShield}이어야 합니다."));
            }
        }

        private static void ValidateEffectDefs(
            Dictionary<string, DataRow> rows,
            Dictionary<string, string> kinds,
            Dictionary<string, string> cardKinds,
            Dictionary<StaticContentId, string> staticIndex,
            Dictionary<string, StaticContentKind?> globalIdKinds,
            List<DataValidationError> errors)
        {
            foreach (var kv in rows)
            {
                string id = kv.Key;
                var row = kv.Value;
                foreach (var reference in CompositeEffectSchema.Validate(id, row, errors))
                {
                    ValidateStaticReferenceValue(SchemaTableNames.EffectDef, id, reference.field, reference.id,
                        reference.kind, staticIndex, globalIdKinds, errors);
                    if (reference.kind == StaticContentKind.Card && cardKinds.TryGetValue(reference.id, out string cardKind) && cardKind != "Monster")
                        errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, reference.field,
                            SchemaErrorKind.ReferenceKindMismatch, reference.id, "몬스터 카드가 필요합니다."));
                }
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
                if (row.Str("kind") == "Composite") continue;
                ValidateLimitFields(SchemaTableNames.EffectDef, id, row, errors);
                MonsterTraitSchema.ValidateEffectFields(id, row, errors);
                if (row.ContainsColumn("amount"))
                {
                    TryReadRequiredInt(SchemaTableNames.EffectDef, id, row, "amount", 0, int.MaxValue, errors, out _);
                }
                string appMode = "Grant";
                if (row.ContainsColumn("applicationMode"))
                {
                    if (TryReadNonEmptyOptionalString(SchemaTableNames.EffectDef, id, row, "applicationMode", errors, out string parsedMode))
                    {
                        if (!ApprovedApplicationModes.Contains(parsedMode))
                        {
                            errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "applicationMode", SchemaErrorKind.InvalidEnum, parsedMode,
                                "허용되지 않은 applicationMode 열거형입니다 (Grant/ModifyDelta, RD-18 §16.3)."));
                        }
                        else
                        {
                            appMode = parsedMode;
                        }
                    }
                }
                if (row.ContainsColumn("minFinalDamage"))
                {
                    TryReadRequiredInt(SchemaTableNames.EffectDef, id, row, "minFinalDamage", 1, int.MaxValue, errors, out _);
                }
                if (row.ContainsColumn("drawnCardCostReduction"))
                {
                    if (kinds.TryGetValue(id, out string dKind) && dKind != "Draw")
                        errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "drawnCardCostReduction", SchemaErrorKind.ForbiddenField, DescribeRaw(row, "drawnCardCostReduction"),
                            "drawnCardCostReduction은 Draw 효과 전용 필드입니다 (RD-18 §18(10))."));
                    TryReadRequiredInt(SchemaTableNames.EffectDef, id, row, "drawnCardCostReduction", 1, int.MaxValue, errors, out _);
                }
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
                    int hpNum = 0;
                    int hpDen = 0;
                    bool numOk = hasHpNum && TryReadRequiredInt(SchemaTableNames.EffectDef, id, row, "hpThresholdNumerator", 1, int.MaxValue, errors, out hpNum);
                    bool denOk = hasHpDen && TryReadRequiredInt(SchemaTableNames.EffectDef, id, row, "hpThresholdDenominator", 2, int.MaxValue, errors, out hpDen);
                    if (numOk && denOk && hpNum >= hpDen)
                        errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "hpThresholdNumerator", SchemaErrorKind.OutOfRange, $"{hpNum}/{hpDen}",
                            "hpThresholdNumerator는 hpThresholdDenominator보다 작아야 합니다 (RD-18 §18(10))."));
                }
                if (row.ContainsColumn("overflow"))
                {
                    if (kinds.TryGetValue(id, out string oKind) && oKind != "Heal")
                        errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "overflow", SchemaErrorKind.ForbiddenField, DescribeRaw(row, "overflow"),
                            "overflow는 Heal 효과 전용 필드입니다 (RD-18 §18(10))."));
                    if (TryReadNonEmptyOptionalString(SchemaTableNames.EffectDef, id, row, "overflow", errors, out string ovf) && ovf != "Shield")
                        errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "overflow", SchemaErrorKind.InvalidEnum, ovf,
                            "overflow는 'Shield'만 허용됩니다 (RD-18 §18(10))."));
                }
                if (row.ContainsColumn("triggerEvent"))
                {
                    TryReadNonEmptyOptionalString(SchemaTableNames.EffectDef, id, row, "triggerEvent", errors, out _);
                }
                if (row.ContainsColumn("targetScope"))
                {
                    TryReadNonEmptyOptionalString(SchemaTableNames.EffectDef, id, row, "targetScope", errors, out _);
                }
                if (row.ContainsColumn("sourceFilter"))
                {
                    TryReadNonEmptyOptionalString(SchemaTableNames.EffectDef, id, row, "sourceFilter", errors, out _);
                }
                if (kinds.TryGetValue(id, out string effKindForRules))
                {
                    if (effKindForRules == "IncomingFlatReduction" && !row.ContainsColumn("minFinalDamage"))
                    {
                        errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "minFinalDamage", SchemaErrorKind.MissingRequiredField, "",
                            "IncomingFlatReduction 효과는 최소 피해 하한(minFinalDamage >= 1)이 필수입니다 (RD-17 B01, RD-18 §16.3)."));
                    }
                    if (id == "EFF.RELIC.N05" && (effKindForRules != "Shield" || appMode != "ModifyDelta"))
                    {
                        errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "applicationMode", SchemaErrorKind.RuleInvariantViolation, $"{effKindForRules}/{appMode}",
                            "EFF.RELIC.N05(철 파편)는 Shield + ModifyDelta로 증분 수정 의미를 보존해야 합니다 (RD-18 §16.3)."));
                    }
                    if (id == "EFF.RELIC.N06" && (effKindForRules != "ApplyStatus" || appMode != "ModifyDelta"))
                    {
                        errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "applicationMode", SchemaErrorKind.RuleInvariantViolation, $"{effKindForRules}/{appMode}",
                            "EFF.RELIC.N06(독안개 병)는 ApplyStatus + ModifyDelta로 증분 수정 의미를 보존해야 합니다 (RD-18 §16.3)."));
                    }
                }

                if (row.ContainsColumn("statusId"))
                {
                    ValidateReferenceField(SchemaTableNames.EffectDef, id, row, "statusId", StaticContentKind.Status, staticIndex, globalIdKinds, errors);
                }
                // RD-18 §6.12 (IMP-041A D-3): 적 효과의 성전 압박 연결 (FloorEffectDef 참조)
                if (row.ContainsColumn("floorEffectId"))
                {
                    ValidateReferenceField(SchemaTableNames.EffectDef, id, row, "floorEffectId", StaticContentKind.FloorEffect, staticIndex, globalIdKinds, errors);
                }
                if (row.ContainsColumn("tokenId"))
                {
                    ValidateReferenceField(SchemaTableNames.EffectDef, id, row, "tokenId", StaticContentKind.Token, staticIndex, globalIdKinds, errors);
                    if (kinds.TryGetValue(id, out string tokenKind) && tokenKind != "CreateToken")
                        errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "tokenId", SchemaErrorKind.ForbiddenField, tokenKind,
                            "tokenId는 CreateToken 전용 필드입니다 (RD-18 §5)."));
                }
                if (row.ContainsColumn("curseCardId"))
                {
                    if (TryReadNonEmptyOptionalString(SchemaTableNames.EffectDef, id, row, "curseCardId", errors, out string curseId))
                    {
                        ValidateStaticReferenceValue(SchemaTableNames.EffectDef, id, "curseCardId", curseId, StaticContentKind.Card, staticIndex, globalIdKinds, errors);
                        if (curseId != SchemaInvariants.BattleGeneratedCurseId)
                        {
                            errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "curseCardId", SchemaErrorKind.RuleInvariantViolation, curseId, $"전투 생성 저주는 {SchemaInvariants.BattleGeneratedCurseId}만 허용됩니다 (RD-18 §11)."));
                        }
                    }
                }
                if (kinds.TryGetValue(id, out string kind) && kind == "CreateToken" && !row.ContainsColumn("tokenId"))
                {
                    errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "tokenId", SchemaErrorKind.MissingRequiredField, "", "CreateToken 효과는 tokenId가 필수입니다."));
                }
            }
        }

        private static void ValidateFloorEffectDefs(
            Dictionary<string, DataRow> rows,
            Dictionary<StaticContentId, string> staticIndex,
            Dictionary<string, StaticContentKind?> globalIdKinds,
            List<DataValidationError> errors)
        {
            foreach (var kv in rows)
            {
                string id = kv.Key;
                var row = kv.Value;
                TryReadRequiredInt(SchemaTableNames.FloorEffectDef, id, row, "floor", 1, SchemaInvariants.FloorCount, errors, out _);
                if (row.ContainsColumn("effectId"))
                {
                    ValidateEffectOrHandlerReference(SchemaTableNames.FloorEffectDef, id, row, "effectId", allowHandlerId: true, staticIndex, globalIdKinds, errors);
                }
            }
        }

        private static void ValidateAllyMonsterDefs(
            Dictionary<string, DataRow> rows,
            Dictionary<string, DataRow> classRows,
            Dictionary<string, string> effectKinds,
            Dictionary<StaticContentId, string> staticIndex,
            Dictionary<string, StaticContentKind?> globalIdKinds,
            List<DataValidationError> errors)
        {
            foreach (var kv in rows)
            {
                string id = kv.Key;
                var row = kv.Value;
                ValidateClassScopeField(SchemaTableNames.AllyMonsterDef, id, row, allowCurseScope: false, classRows, errors);
                TryReadRequiredInt(SchemaTableNames.AllyMonsterDef, id, row, "hp", 1, int.MaxValue, errors, out _);
                TryReadRequiredInt(SchemaTableNames.AllyMonsterDef, id, row, "atk", 0, int.MaxValue, errors, out _);
                TryReadRequiredInt(SchemaTableNames.AllyMonsterDef, id, row, "def", 0, int.MaxValue, errors, out _);
                if (row.ContainsColumn("effectId"))
                {
                    ValidateEffectOrHandlerReference(SchemaTableNames.AllyMonsterDef, id, row, "effectId", allowHandlerId: true, staticIndex, globalIdKinds, errors);
                }
                // RD-18 §6.3 SCHEMA-01: 복수 특성 effectIds (원소 2개 이상, HandlerId 금지)
                foreach (var (field, target) in MonsterTraitSchema.ValidateMonsterEffectIdsShape(id, row, errors))
                {
                    ValidateEffectOrHandlerValue(SchemaTableNames.AllyMonsterDef, id, field, target, allowHandlerId: false, staticIndex, globalIdKinds, errors);
                }
                ValidateLimitFields(SchemaTableNames.AllyMonsterDef, id, row, errors);
                MonsterTraitSchema.ValidateMonsterAttributes(id, row, errors);
                DataSchemaContentRules.ValidateAllyMonsterContent(id, row, effectKinds, errors);
            }
        }

        private static void ValidateCardDefs(
            Dictionary<string, DataRow> rows,
            Dictionary<string, string> kinds,
            Dictionary<string, DataRow> classRows,
            Dictionary<string, string> effectKinds,
            Dictionary<string, DataRow> effectRows,
            Dictionary<StaticContentId, string> staticIndex,
            Dictionary<string, StaticContentKind?> globalIdKinds,
            List<DataValidationError> errors,
            List<DataValidationError> warnings)
        {
            foreach (var kv in rows)
            {
                string id = kv.Key;
                var row = kv.Value;
                ValidateClassScopeField(SchemaTableNames.CardDef, id, row, allowCurseScope: true, classRows, errors);
                TryReadRequiredInt(SchemaTableNames.CardDef, id, row, "cost", 0, int.MaxValue, errors, out _);
                ValidateLimitFields(SchemaTableNames.CardDef, id, row, errors);

                kinds.TryGetValue(id, out string kind);
                if (kind == "Monster")
                {
                    if (!row.ContainsColumn("monsterId"))
                    {
                        errors.Add(new DataValidationError(SchemaTableNames.CardDef, id, "monsterId", SchemaErrorKind.MissingRequiredField, "", "몬스터 카드는 monsterId가 필수입니다."));
                    }
                    else
                    {
                        ValidateReferenceField(SchemaTableNames.CardDef, id, row, "monsterId", StaticContentKind.AllyMonster, staticIndex, globalIdKinds, errors);
                    }
                }
                else if (kind == "Skill" || kind == "Curse")
                {
                    if (row.ContainsColumn("monsterId"))
                    {
                        errors.Add(new DataValidationError(SchemaTableNames.CardDef, id, "monsterId", SchemaErrorKind.ForbiddenField, DescribeRaw(row, "monsterId"), $"{kind} 카드에는 monsterId를 둘 수 없습니다 (RD-18 §5)."));
                    }
                }

                bool hasEffectId = row.ContainsColumn("effectId");
                bool hasEffectIds = row.ContainsColumn("effectIds");
                if (hasEffectId && hasEffectIds)
                {
                    // 상세 메시지는 ContentRules. FIX-08B-03.
                }
                else if (hasEffectId)
                {
                    ValidateEffectOrHandlerReference(SchemaTableNames.CardDef, id, row, "effectId", allowHandlerId: true, staticIndex, globalIdKinds, errors);
                }
                else if (hasEffectIds)
                {
                    ValidateEffectIdsArray(SchemaTableNames.CardDef, id, row, allowHandlerId: true, staticIndex, globalIdKinds, errors);
                }

                if (row.ContainsColumn("poolId"))
                {
                    ValidateReferenceField(SchemaTableNames.CardDef, id, row, "poolId", StaticContentKind.Pool, staticIndex, globalIdKinds, errors);
                }

                DataSchemaContentRules.ValidateCardContent(id, row, kind, effectKinds, effectRows, errors, warnings);
                ValidateSacrificeReservedSlotCard(id, row, effectRows, errors);
            }
        }

        /// <summary>
        /// RD-18 §6.2·§16.1 (IMP-039B PM-FIX-01): 클래스 카드 도메인이 소유한 EffectDef는 같은 classId 카드만 effectId·effectIds로 참조한다.
        /// 소유 판정은 staging과 같은 CatalogStagingValidator.RequiredCardClassForEffect다. 전용 능력 권한(ClassAbilityRules)과 별개로 검사한다.
        /// </summary>
        private static List<(string field, string effectId)> CardEffectRefs(DataRow row)
        {
            var refs = new List<(string, string)>();
            if (row.TryGetRaw("effectId", out object single) && single is string effectId) refs.Add(("effectId", effectId));
            if (row.TryGetRaw("effectIds", out object rawList) && rawList is IReadOnlyList<object> list)
                for (int i = 0; i < list.Count; i++)
                    if (list[i] is string item) refs.Add(($"effectIds[{i}]", item));
            return refs;
        }

        private static void ValidateCardEffectOwnership(string id, DataRow row, List<DataValidationError> errors)
        {
            string classId = row.TryGetRaw("classId", out object rawClass) ? rawClass as string : null;
            var refs = new List<(string field, string effectId)>();
            if (row.TryGetRaw("effectId", out object single) && single is string effectId) refs.Add(("effectId", effectId));
            if (row.TryGetRaw("effectIds", out object rawList) && rawList is IReadOnlyList<object> list)
                for (int i = 0; i < list.Count; i++)
                    if (list[i] is string item) refs.Add(($"effectIds[{i}]", item));
            foreach (var (field, target) in refs)
            {
                string requiredClass = CatalogStagingValidator.RequiredCardClassForEffect(target);
                if (requiredClass != null && classId != requiredClass)
                    errors.Add(new DataValidationError(SchemaTableNames.CardDef, id, field, SchemaErrorKind.RuleInvariantViolation, target,
                        $"'{target}'는 {requiredClass} 카드만 사용할 수 있습니다 (RD-08·09, RD-18 §16.1)."));
            }
        }

        /// <summary>
        /// RD-18 §6.2 F8 / RD-08 R3-C: 희생 예약 슬롯 복합 효과는 effectIds가 Sacrifice로 시작하는 카드만 참조한다.
        /// </summary>
        private static void ValidateSacrificeReservedSlotCard(string id, DataRow row, Dictionary<string, DataRow> effectRows, List<DataValidationError> errors)
        {
            var refs = new List<(string field, string effectId)>();
            if (row.TryGetRaw("effectIds", out object rawList) && rawList is IReadOnlyList<object> list)
            {
                for (int i = 0; i < list.Count; i++)
                    if (list[i] is string item) refs.Add(($"effectIds[{i}]", item));
            }
            else if (row.TryGetRaw("effectId", out object raw) && raw is string single)
            {
                refs.Add(("effectId", single));
            }
            bool leadsWithSacrifice = refs.Count > 0 && refs[0].effectId == "Sacrifice";
            foreach (var (field, effectId) in refs)
            {
                if (!leadsWithSacrifice && effectRows.TryGetValue(effectId, out DataRow effect) && CompositeEffectSchema.UsesSacrificeReservedSlot(effect))
                    errors.Add(new DataValidationError(SchemaTableNames.CardDef, id, field, SchemaErrorKind.RuleInvariantViolation, effectId,
                        "희생 예약 슬롯 효과는 effectIds가 Sacrifice로 시작하는 카드만 사용할 수 있습니다 (RD-08 R3-C, RD-18 §6.2)."));
            }
        }

        private static void ValidateEnemyDefs(
            Dictionary<string, DataRow> rows,
            Dictionary<string, string> kinds,
            Dictionary<StaticContentId, string> staticIndex,
            Dictionary<string, StaticContentKind?> globalIdKinds,
            List<DataValidationError> errors)
        {
            foreach (var kv in rows)
            {
                string id = kv.Key;
                var row = kv.Value;
                TryReadRequiredInt(SchemaTableNames.EnemyDef, id, row, "hp", 1, int.MaxValue, errors, out _);
                TryReadRequiredInt(SchemaTableNames.EnemyDef, id, row, "atk", 0, int.MaxValue, errors, out _);
                TryReadRequiredInt(SchemaTableNames.EnemyDef, id, row, "def", 0, int.MaxValue, errors, out _);
                if (row.ContainsColumn("effectId"))
                {
                    ValidateEffectOrHandlerReference(SchemaTableNames.EnemyDef, id, row, "effectId", allowHandlerId: true, staticIndex, globalIdKinds, errors);
                }
                // RD-18 §6.12 (IMP-041A D-1): 정예 소환 대상과 L3 전투 생성 저주 카드 참조 (값 고정은 EnemyDataSchema.ValidateEnemyRow)
                if (row.ContainsColumn("summonEnemyId"))
                {
                    ValidateReferenceField(SchemaTableNames.EnemyDef, id, row, "summonEnemyId", StaticContentKind.Enemy, staticIndex, globalIdKinds, errors);
                }
                if (row.ContainsColumn("curseCardId"))
                {
                    ValidateReferenceField(SchemaTableNames.EnemyDef, id, row, "curseCardId", StaticContentKind.Card, staticIndex, globalIdKinds, errors);
                }
                kinds.TryGetValue(id, out string kind);
                DataSchemaContentRules.ValidateEnemyContent(id, row, kind, errors);
            }
        }

        private static void ValidateBossPatternDefs(
            Dictionary<string, DataRow> rows,
            Dictionary<string, string> enemyKinds,
            Dictionary<string, DataRow> cardRows,
            bool rejectUnregisteredOfficial,
            Dictionary<StaticContentId, string> staticIndex,
            Dictionary<string, StaticContentKind?> globalIdKinds,
            List<DataValidationError> errors)
        {
            var seenBossIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var kv in rows)
            {
                string id = kv.Key;
                var row = kv.Value;
                if (BossPatternDataSchema.IsOfficialCycleRow(id, row))
                {
                    var refs = new List<(string field, string targetId, StaticContentKind kind)>();
                    var handlers = new List<(string field, string handlerId)>();
                    BossPatternDataSchema.ValidateBossPatternRow(id, row, rejectUnregisteredOfficial, refs, handlers, errors);
                    foreach (var (field, targetId, kind) in refs)
                    {
                        ValidateStaticReferenceValue(SchemaTableNames.BossPatternDef, id, field, targetId, kind, staticIndex, globalIdKinds, errors);
                        if (field == "bossId")
                        {
                            if (!seenBossIds.Add(targetId))
                                errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, id, "bossId", SchemaErrorKind.DuplicateId, targetId,
                                    $"bossId '{targetId}'가 다른 BossPatternDef와 중복됩니다 (1:1 연결, RD-18 §6.13 FIX-01)."));
                            if (enemyKinds.TryGetValue(targetId, out string enemyKind) && enemyKind != "Boss")
                                errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, id, "bossId", SchemaErrorKind.ReferenceKindMismatch, targetId,
                                    $"bossId는 Boss 종류의 EnemyDef여야 합니다 (실제: {enemyKind})."));
                        }
                        else if (field.EndsWith(".spawnEnemyId", StringComparison.Ordinal))
                        {
                            if (enemyKinds.TryGetValue(targetId, out string spawnKind) && spawnKind != "Normal")
                                errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, id, field, SchemaErrorKind.ReferenceKindMismatch, targetId,
                                    $"보스 소환 대상은 Normal 종류의 EnemyDef여야 합니다 (실제: {spawnKind}, RD-18 §6.13 FIX-04)."));
                        }
                        else if (field.EndsWith(".curseCardId", StringComparison.Ordinal))
                        {
                            cardRows.TryGetValue(targetId, out DataRow curseCard);
                            CompositeEffectSchema.ValidateCurseCardTarget(SchemaTableNames.BossPatternDef, id, targetId, curseCard, errors);
                        }
                    }
                    DataSchemaContentRules.ValidateBossPatternContent(id, row, errors);
                    continue;
                }

                // 레거시 Cycle 행: OfficialCycle 전용 필드 혼용 차단 후 기존 검증 유지
                var legacyRefs = new List<(string field, string targetId, StaticContentKind kind)>();
                var legacyHandlers = new List<(string field, string handlerId)>();
                BossPatternDataSchema.ValidateBossPatternRow(id, row, rejectUnregisteredOfficial, legacyRefs, legacyHandlers, errors);

                if (!row.ContainsColumn("bossId"))
                {
                    errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, id, "bossId", SchemaErrorKind.MissingRequiredField, "", "BossPatternDef는 bossId가 필수입니다."));
                }
                else if (TryReadNonEmptyOptionalString(SchemaTableNames.BossPatternDef, id, row, "bossId", errors, out string bossId))
                {
                    if (!seenBossIds.Add(bossId))
                    {
                        errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, id, "bossId", SchemaErrorKind.DuplicateId, bossId,
                            $"bossId '{bossId}'가 다른 BossPatternDef와 중복됩니다 (1:1 연결)."));
                    }
                    ValidateStaticReferenceValue(SchemaTableNames.BossPatternDef, id, "bossId", bossId, StaticContentKind.Enemy, staticIndex, globalIdKinds, errors);
                    if (enemyKinds.TryGetValue(bossId, out string enemyKind) && enemyKind != "Boss")
                    {
                        errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, id, "bossId", SchemaErrorKind.ReferenceKindMismatch, bossId, $"bossId는 Boss 종류의 EnemyDef여야 합니다 (실제: {enemyKind})."));
                    }
                }
                if (row.ContainsColumn("phaseTransitionCount"))
                {
                    if (TryReadRequiredInt(SchemaTableNames.BossPatternDef, id, row, "phaseTransitionCount", 0, int.MaxValue, errors, out int phases)
                        && phases != SchemaInvariants.BossPhaseTransitionCount)
                    {
                        errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, id, "phaseTransitionCount", SchemaErrorKind.RuleInvariantViolation, phases.ToString(CultureInfo.InvariantCulture), $"보스 페이즈 전환은 {SchemaInvariants.BossPhaseTransitionCount}회여야 합니다 (RD-18 §11)."));
                    }
                }
                if (row.ContainsColumn("effectId"))
                {
                    ValidateEffectOrHandlerReference(SchemaTableNames.BossPatternDef, id, row, "effectId", allowHandlerId: true, staticIndex, globalIdKinds, errors);
                }
                if (row.ContainsColumn("curseCardId"))
                {
                    if (TryReadNonEmptyOptionalString(SchemaTableNames.BossPatternDef, id, row, "curseCardId", errors, out string curseId))
                    {
                        ValidateStaticReferenceValue(SchemaTableNames.BossPatternDef, id, "curseCardId", curseId, StaticContentKind.Card, staticIndex, globalIdKinds, errors);
                        if (curseId != SchemaInvariants.BattleGeneratedCurseId)
                        {
                            errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, id, "curseCardId", SchemaErrorKind.RuleInvariantViolation, curseId, $"전투 생성 저주는 {SchemaInvariants.BattleGeneratedCurseId}만 허용됩니다 (RD-18 §11)."));
                        }
                    }
                }
                DataSchemaContentRules.ValidateBossPatternContent(id, row, errors);
            }
        }

        private static void ValidateEncounterDefs(
            Dictionary<string, DataRow> rows,
            Dictionary<string, string> kinds,
            Dictionary<string, DataRow> enemyRows,
            bool checkOfficial,
            Dictionary<StaticContentId, string> staticIndex,
            Dictionary<string, StaticContentKind?> globalIdKinds,
            List<DataValidationError> errors)
        {
            foreach (var kv in rows)
            {
                string id = kv.Key;
                var row = kv.Value;
                // 자료형·편성 구조·생성 제한·공식 정확값은 staging과 같은 EncounterDataSchema 판정을 쓴다 (PM-05).
                EncounterDataSchema.ValidateEncounterRow(id, row, checkOfficial,
                    enemyId => enemyRows.TryGetValue(enemyId, out DataRow enemy) ? enemy : null, errors,
                    out var enemyIds, out var queueIds);
                if (enemyIds != null)
                {
                    foreach (string enemyId in enemyIds)
                    {
                        ValidateStaticReferenceValue(SchemaTableNames.EncounterDef, id, "enemyIds", enemyId, StaticContentKind.Enemy, staticIndex, globalIdKinds, errors);
                    }
                }
                if (queueIds != null)
                {
                    foreach (string qid in queueIds)
                    {
                        ValidateStaticReferenceValue(SchemaTableNames.EncounterDef, id, "queueEnemyIds", qid, StaticContentKind.Enemy, staticIndex, globalIdKinds, errors);
                    }
                }
                kinds.TryGetValue(id, out string kind);
                DataSchemaContentRules.ValidateEncounterContent(id, row, kind, errors);
            }
        }

        private static void ValidateRelicDefs(
            Dictionary<string, DataRow> rows,
            Dictionary<string, string> relicKinds,
            Dictionary<string, string> effectKinds,
            Dictionary<StaticContentId, string> staticIndex,
            Dictionary<string, StaticContentKind?> globalIdKinds,
            List<DataValidationError> errors)
        {
            foreach (var kv in rows)
            {
                string id = kv.Key;
                var row = kv.Value;
                relicKinds.TryGetValue(id, out string relicKind);
                if (relicKind == "Starter")
                {
                    if (row.ContainsColumn("poolId"))
                    {
                        errors.Add(new DataValidationError(SchemaTableNames.RelicDef, id, "poolId", SchemaErrorKind.ForbiddenField, DescribeRaw(row, "poolId"),
                            "시작 유물(kind=Starter)에는 poolId를 둘 수 없습니다 (PD-REV-01 A, RD-18 §16.3)."));
                    }
                }
                else if (!row.ContainsColumn("poolId"))
                {
                    errors.Add(new DataValidationError(SchemaTableNames.RelicDef, id, "poolId", SchemaErrorKind.MissingRequiredField, "", "RelicDef는 poolId가 필수입니다."));
                }
                else
                {
                    ValidateReferenceField(SchemaTableNames.RelicDef, id, row, "poolId", StaticContentKind.Pool, staticIndex, globalIdKinds, errors);
                    if (row.TryGetRaw("poolId", out object rawPool) && rawPool is string poolId)
                    {
                        if (relicKind == "Normal" && string.Equals(poolId, RelicPoolIds.Boss, StringComparison.Ordinal))
                        {
                            errors.Add(new DataValidationError(SchemaTableNames.RelicDef, id, "poolId", SchemaErrorKind.RuleInvariantViolation, poolId,
                                "일반 유물은 POOL.RELIC.BOSS에 속할 수 없습니다 (RD-17 §1, RD-18 §12)."));
                        }
                        else if (relicKind == "Boss" && string.Equals(poolId, RelicPoolIds.Normal, StringComparison.Ordinal))
                        {
                            errors.Add(new DataValidationError(SchemaTableNames.RelicDef, id, "poolId", SchemaErrorKind.RuleInvariantViolation, poolId,
                                "보스 유물은 POOL.RELIC.NORMAL에 속할 수 없습니다 (RD-17 §1, RD-18 §12)."));
                        }
                    }
                }

                if (!row.ContainsColumn("effectId"))
                {
                    errors.Add(new DataValidationError(SchemaTableNames.RelicDef, id, "effectId", SchemaErrorKind.MissingRequiredField, "", "RelicDef는 effectId가 필수입니다."));
                }
                else
                {
                    // RD-18 §6: 유물과 노드 버프는 특수 HandlerId 호출 금지
                    ValidateEffectOrHandlerReference(SchemaTableNames.RelicDef, id, row, "effectId", allowHandlerId: false, staticIndex, globalIdKinds, errors);
                    if (effectKinds.TryGetValue(row.Str("effectId") ?? "", out string effectKind) && effectKind == "Composite")
                        errors.Add(new DataValidationError(SchemaTableNames.RelicDef, id, "effectId",
                            SchemaErrorKind.RuleInvariantViolation, row.Str("effectId"), "유물은 복합 효과를 사용할 수 없습니다."));
                }

                if (row.ContainsColumn("eligibleFloors"))
                {
                    if (relicKind == "Starter")
                    {
                        errors.Add(new DataValidationError(SchemaTableNames.RelicDef, id, "eligibleFloors", SchemaErrorKind.ForbiddenField, DescribeRaw(row, "eligibleFloors"),
                            "시작 유물(kind=Starter)에는 eligibleFloors를 둘 수 없습니다 (PD-REV-01 A, RD-18 §16.3)."));
                    }
                    else
                    {
                        int maxFloor = relicKind == "Boss" ? 4 : SchemaInvariants.FloorCount;
                        TryReadDistinctIntArray(SchemaTableNames.RelicDef, id, row, "eligibleFloors", 1, maxFloor, errors, out _);
                    }
                }

                ValidateLimitFields(SchemaTableNames.RelicDef, id, row, errors, requireSuccessRuleWhenLimited: true);
                if (row.TryGetRaw("effectId", out object rawEffId) && rawEffId is string linkedEffId
                    && effectKinds.TryGetValue(linkedEffId, out string linkedEffKind)
                    && linkedEffKind == "ShopRefreshFree")
                {
                    if (!row.TryGetRaw("limitScope", out object rawScope) || !(rawScope is string scopeStr) || scopeStr != "Visit")
                    {
                        errors.Add(new DataValidationError(SchemaTableNames.RelicDef, id, "limitScope", SchemaErrorKind.RuleInvariantViolation, rawScope?.ToString() ?? "",
                            "ShopRefreshFree 유물은 limitScope=Visit이어야 합니다 (RD-17 N08, RD-18 §16.3)."));
                    }
                }
                DataSchemaContentRules.ValidateRelicContent(id, row, effectKinds, errors);
            }
        }

        private static void ValidateNodeBuffDefs(
            Dictionary<string, DataRow> rows,
            Dictionary<string, DataRow> effectRows,
            bool officialFullCatalog,
            Dictionary<StaticContentId, string> staticIndex,
            Dictionary<string, StaticContentKind?> globalIdKinds,
            List<DataValidationError> errors)
        {
            foreach (var kv in rows)
            {
                string id = kv.Key;
                var row = kv.Value;
                ValidateNodeBuffForbiddenFields(id, row, errors);
                TryReadRequiredInt(SchemaTableNames.NodeBuffDef, id, row, "value", 1, int.MaxValue, errors, out _);

                if (!row.ContainsColumn("poolId"))
                {
                    errors.Add(new DataValidationError(SchemaTableNames.NodeBuffDef, id, "poolId", SchemaErrorKind.MissingRequiredField, "", "NodeBuffDef는 poolId가 필수입니다."));
                }
                else if (TryReadNonEmptyOptionalString(SchemaTableNames.NodeBuffDef, id, row, "poolId", errors, out string poolId))
                {
                    ValidateStaticReferenceValue(SchemaTableNames.NodeBuffDef, id, "poolId", poolId, StaticContentKind.Pool, staticIndex, globalIdKinds, errors);
                    if (poolId != SchemaInvariants.NodeBuffPoolId)
                    {
                        errors.Add(new DataValidationError(SchemaTableNames.NodeBuffDef, id, "poolId", SchemaErrorKind.RuleInvariantViolation, poolId, $"노드 버프 풀은 '{SchemaInvariants.NodeBuffPoolId}'여야 합니다 (RD-18 §7)."));
                    }
                }

                if (!row.ContainsColumn("effectId"))
                {
                    errors.Add(new DataValidationError(SchemaTableNames.NodeBuffDef, id, "effectId", SchemaErrorKind.MissingRequiredField, "", "NodeBuffDef는 effectId가 필수입니다."));
                }
                else
                {
                    // RD-18 §6·§11: StatusDef, FloorEffectDef, HandlerId 참조 금지 (EffectDef만 허용)
                    ValidateEffectOrHandlerReference(SchemaTableNames.NodeBuffDef, id, row, "effectId", allowHandlerId: false, staticIndex, globalIdKinds, errors);
                }

                // RD-18 §6.17·§7 (FIX-QA-05 #379, PMD-A14-3 B안): staging을 거치지 않는 공식 전체 카탈로그 경로(OfficialCatalogLoader·
                // CatalogCheck·빌드 게이트의 StrictFullCatalog)도 공식 대응을 검사한다. 적 20종 미등록 거부(IMP-041A FIX-06)와 같이
                // Official 문맥 + 수량 불변량 강제일 때만 켠다. 공식 ID를 빌려 쓰는 구조 검증·레거시 fixture는 공식 데이터가 아니다.
                if (officialFullCatalog)
                    ValidateOfficialNodeBuffCorrespondence(id, row, effectRows, errors);
            }
        }

        /// <summary>RD-18 §11·FIX-10D: 노드 버프 행 금지 필드 (classId·durationProbs·effectIds). 전체 스키마와 staging이 함께 쓴다.</summary>
        internal static void ValidateNodeBuffForbiddenFields(string id, DataRow row, List<DataValidationError> errors)
        {
            if (row.ContainsColumn("classId"))
            {
                errors.Add(new DataValidationError(SchemaTableNames.NodeBuffDef, id, "classId", SchemaErrorKind.ForbiddenField, DescribeRaw(row, "classId"), "노드 버프에는 클래스 제한(classId)을 둘 수 없습니다 (RD-18 §11)."));
            }
            if (row.ContainsColumn("durationProbs"))
            {
                errors.Add(new DataValidationError(SchemaTableNames.NodeBuffDef, id, "durationProbs", SchemaErrorKind.ForbiddenField, DescribeRaw(row, "durationProbs"), "기간 확률 표는 노드 버프 행에 중복 복사할 수 없습니다 (RD-18 §7·§11)."));
            }
            if (row.ContainsColumn("effectIds"))
            {
                errors.Add(new DataValidationError(SchemaTableNames.NodeBuffDef, id, "effectIds", SchemaErrorKind.ForbiddenField, DescribeRaw(row, "effectIds"),
                    "effectIds는 CardDef 전용입니다. 노드 버프에서 콘텐츠 제한을 우회할 수 없습니다 (RD-18 / FIX-10D)."));
            }
        }

        /// <summary>
        /// RD-18 §6.17·§7 (FIX-QA-05 #379, PMD-A14-2·PM-01·PM-02): 공식 노드 버프 3종의 effectId·EffectDef.kind·NodeBuffDef.value·EffectDef.amount가
        /// <see cref="OfficialNodeBuffEffects"/>와 정확히 같은지 본다. 같은 kind의 다른 효과, value와 amount를 같은 잘못된 값으로 바꾼 경우도 거부한다.
        /// 참조 존재·종류·자료형 오류는 각 경로의 참조·필드 검사가 따로 보고한다. 전체 스키마와 staging이 함께 쓴다.
        /// </summary>
        internal static void ValidateOfficialNodeBuffCorrespondence(
            string id,
            DataRow row,
            IReadOnlyDictionary<string, DataRow> effectRowsById,
            List<DataValidationError> errors)
        {
            if (!OfficialNodeBuffEffects.TryGetValue(id, out var spec)) return;

            string effectId = row.TryGetRaw("effectId", out object rawEffect) ? rawEffect as string : null;
            if (!string.IsNullOrWhiteSpace(effectId) && !string.Equals(effectId, spec.EffectId, StringComparison.Ordinal))
            {
                errors.Add(new DataValidationError(SchemaTableNames.NodeBuffDef, id, "effectId", SchemaErrorKind.RuleInvariantViolation, effectId,
                    $"공식 노드 버프는 '{spec.EffectId}'를 참조해야 합니다 (RD-18 §6.17)."));
            }
            if (row.TryGetRaw("value", out object rawValue) && TryAsExactInt(rawValue, out int value) && value >= 1 && value != spec.Value)
            {
                errors.Add(new DataValidationError(SchemaTableNames.NodeBuffDef, id, "value", SchemaErrorKind.RuleInvariantViolation, value.ToString(CultureInfo.InvariantCulture),
                    $"공식 노드 버프 수치는 {spec.Value}입니다 (RD-18 §7)."));
            }

            if (!string.Equals(effectId, spec.EffectId, StringComparison.Ordinal) || effectRowsById == null
                || !effectRowsById.TryGetValue(spec.EffectId, out var effect))
                return;

            if (effect.TryGetRaw("kind", out object rawKind) && rawKind is string effectKind && !string.IsNullOrWhiteSpace(effectKind)
                && !string.Equals(effectKind, spec.EffectKind, StringComparison.Ordinal))
            {
                errors.Add(new DataValidationError(SchemaTableNames.EffectDef, spec.EffectId, "kind", SchemaErrorKind.RuleInvariantViolation, effectKind,
                    $"공식 노드 버프 '{id}' 효과 kind는 '{spec.EffectKind}'여야 합니다 (RD-18 §6.17)."));
            }
            if (!effect.TryGetRaw("amount", out object rawAmount) || rawAmount == null)
            {
                errors.Add(new DataValidationError(SchemaTableNames.EffectDef, spec.EffectId, "amount", SchemaErrorKind.MissingRequiredField, "null",
                    $"공식 노드 버프 '{id}' 효과 수치 {spec.Value}가 필요합니다 (RD-18 §7)."));
            }
            else if (TryAsExactInt(rawAmount, out int amount) && amount != spec.Value)
            {
                errors.Add(new DataValidationError(SchemaTableNames.EffectDef, spec.EffectId, "amount", SchemaErrorKind.RuleInvariantViolation, amount.ToString(CultureInfo.InvariantCulture),
                    $"공식 노드 버프 '{id}' 효과 수치는 {spec.Value}입니다 (RD-18 §7)."));
            }
        }

        private static bool TryAsExactInt(object raw, out int value)
        {
            value = 0;
            if (!(raw is double d) || double.IsNaN(d) || double.IsInfinity(d) || Math.Floor(d) != d || d < int.MinValue || d > int.MaxValue) return false;
            value = (int)d;
            return true;
        }

        private static void ValidateFusionRecipeDefs(
            Dictionary<string, DataRow> rows,
            Dictionary<string, string> allyMonsterKinds,
            Dictionary<StaticContentId, string> staticIndex,
            Dictionary<string, StaticContentKind?> globalIdKinds,
            List<DataValidationError> errors)
        {
            foreach (var kv in rows)
            {
                string id = kv.Key;
                var row = kv.Value;
                if (!row.ContainsColumn("materialAId"))
                    errors.Add(new DataValidationError(SchemaTableNames.FusionRecipeDef, id, "materialAId", SchemaErrorKind.MissingRequiredField, "", "materialAId가 필수입니다."));
                else
                    ValidateReferenceField(SchemaTableNames.FusionRecipeDef, id, row, "materialAId", StaticContentKind.AllyMonster, staticIndex, globalIdKinds, errors);

                if (!row.ContainsColumn("materialBId"))
                    errors.Add(new DataValidationError(SchemaTableNames.FusionRecipeDef, id, "materialBId", SchemaErrorKind.MissingRequiredField, "", "materialBId가 필수입니다."));
                else
                    ValidateReferenceField(SchemaTableNames.FusionRecipeDef, id, row, "materialBId", StaticContentKind.AllyMonster, staticIndex, globalIdKinds, errors);

                if (!row.ContainsColumn("resultMonsterId"))
                {
                    errors.Add(new DataValidationError(SchemaTableNames.FusionRecipeDef, id, "resultMonsterId", SchemaErrorKind.MissingRequiredField, "", "resultMonsterId가 필수입니다."));
                }
                else if (TryReadNonEmptyOptionalString(SchemaTableNames.FusionRecipeDef, id, row, "resultMonsterId", errors, out string resultId))
                {
                    ValidateStaticReferenceValue(SchemaTableNames.FusionRecipeDef, id, "resultMonsterId", resultId, StaticContentKind.AllyMonster, staticIndex, globalIdKinds, errors);
                    if (allyMonsterKinds.TryGetValue(resultId, out string resultKind) && resultKind != "Fusion")
                    {
                        errors.Add(new DataValidationError(SchemaTableNames.FusionRecipeDef, id, "resultMonsterId", SchemaErrorKind.ReferenceKindMismatch, resultId, $"융합 결과는 Fusion 종류의 AllyMonsterDef여야 합니다 (실제: {resultKind})."));
                    }
                }
                MonsterTraitSchema.ValidateFusionRecipeRelation(id, row, m => allyMonsterKinds.TryGetValue(m, out string k) ? k : null, errors);
            }
        }

        private static void ValidateEvolutionPathDefs(
            Dictionary<string, DataRow> rows,
            Dictionary<string, string> allyMonsterKinds,
            Dictionary<StaticContentId, string> staticIndex,
            Dictionary<string, StaticContentKind?> globalIdKinds,
            List<DataValidationError> errors)
        {
            foreach (var kv in rows)
            {
                string id = kv.Key;
                var row = kv.Value;
                if (!row.ContainsColumn("fromMonsterId"))
                    errors.Add(new DataValidationError(SchemaTableNames.EvolutionPathDef, id, "fromMonsterId", SchemaErrorKind.MissingRequiredField, "", "fromMonsterId가 필수입니다."));
                else
                    ValidateReferenceField(SchemaTableNames.EvolutionPathDef, id, row, "fromMonsterId", StaticContentKind.AllyMonster, staticIndex, globalIdKinds, errors);

                // RD-18 §6.7 D-1: outcomes가 없으면 기존 단일 결과 형식(toMonsterId·weight)이 필수다.
                if (!row.ContainsColumn("outcomes"))
                {
                    if (!row.ContainsColumn("toMonsterId"))
                        errors.Add(new DataValidationError(SchemaTableNames.EvolutionPathDef, id, "toMonsterId", SchemaErrorKind.MissingRequiredField, "", "toMonsterId가 필수입니다."));
                    else if (TryReadNonEmptyOptionalString(SchemaTableNames.EvolutionPathDef, id, row, "toMonsterId", errors, out string toId))
                        ValidateStaticReferenceValue(SchemaTableNames.EvolutionPathDef, id, "toMonsterId", toId, StaticContentKind.AllyMonster, staticIndex, globalIdKinds, errors);
                    TryReadRequiredInt(SchemaTableNames.EvolutionPathDef, id, row, "weight", 1, int.MaxValue, errors, out _);
                }

                // 결과 종류(Evolution, EVO.BEA.00의 Normal 예외)·outcomes·단계 정보·공식 경로 결합 (staging과 같은 판정)
                foreach (var (field, target) in MonsterTraitSchema.ValidateEvolutionPathRow(id, row, m => allyMonsterKinds.TryGetValue(m, out string k) ? k : null, errors))
                    ValidateStaticReferenceValue(SchemaTableNames.EvolutionPathDef, id, field, target, StaticContentKind.AllyMonster, staticIndex, globalIdKinds, errors);
            }
        }

        private static void ValidatePoolDefs(
            Dictionary<string, DataRow> rows,
            Dictionary<string, string> kinds,
            Dictionary<string, string> relicKinds,
            Dictionary<StaticContentId, string> staticIndex,
            Dictionary<string, StaticContentKind?> globalIdKinds,
            List<DataValidationError> errors)
        {
            foreach (var kv in rows)
            {
                string id = kv.Key;
                var row = kv.Value;
                if (row.ContainsColumn("eligibleFloors"))
                {
                    errors.Add(new DataValidationError(SchemaTableNames.PoolDef, id, "eligibleFloors", SchemaErrorKind.ForbiddenField, DescribeRaw(row, "eligibleFloors"),
                        "층별 유물 자격(eligibleFloors)은 RelicDef 단일 소유이며 PoolDef에 중복 정의할 수 없습니다 (RD-18 §16.3)."));
                }
                if (!TryReadRequiredStringArray(SchemaTableNames.PoolDef, id, row, "entries", requireNonEmpty: true, errors, out var entries))
                {
                    continue;
                }
                if (!kinds.TryGetValue(id, out string poolKind)) continue;
                StaticContentKind? targetKind = PoolEntryKindFor(poolKind);
                if (!targetKind.HasValue) continue;
                foreach (string entry in entries)
                {
                    ValidateStaticReferenceValue(SchemaTableNames.PoolDef, id, "entries", entry, targetKind.Value, staticIndex, globalIdKinds, errors);
                    if (poolKind == "Relic"
                        && ((relicKinds != null && relicKinds.TryGetValue(entry, out string rk) && rk == "Starter")
                            || entry.StartsWith("RD17-S", StringComparison.Ordinal)))
                    {
                        errors.Add(new DataValidationError(SchemaTableNames.PoolDef, id, "entries", SchemaErrorKind.RuleInvariantViolation, entry,
                            $"시작 유물 '{entry}'는 유물 획득 풀({id})에 넣을 수 없습니다 (PD-REV-01 A, RD-18 §12)."));
                    }
                }
            }
        }

        private static void ValidateEventDefs(
            Dictionary<string, DataRow> rows,
            Dictionary<string, string> kinds,
            Dictionary<StaticContentId, string> staticIndex,
            Dictionary<string, StaticContentKind?> globalIdKinds,
            List<DataValidationError> errors)
        {
            foreach (var kv in rows)
            {
                string id = kv.Key;
                var row = kv.Value;
                if (row.ContainsColumn("poolId"))
                {
                    ValidateReferenceField(SchemaTableNames.EventDef, id, row, "poolId", StaticContentKind.Pool, staticIndex, globalIdKinds, errors);
                }
                if (row.ContainsColumn("nodeBuffPoolId"))
                {
                    ValidateReferenceField(SchemaTableNames.EventDef, id, row, "nodeBuffPoolId", StaticContentKind.Pool, staticIndex, globalIdKinds, errors);
                }

                kinds.TryGetValue(id, out string kind);
                bool isBloodAltar = kind == "BloodAltar" || id == "EVT_BLOOD_ALTAR";
                if (isBloodAltar)
                {
                    if (TryReadRequiredInt(SchemaTableNames.EventDef, id, row, "option1HpCost", 1, int.MaxValue, errors, out int cost)
                        && cost != SchemaInvariants.BloodAltarOption1HpCost)
                    {
                        errors.Add(new DataValidationError(SchemaTableNames.EventDef, id, "option1HpCost", SchemaErrorKind.RuleInvariantViolation, cost.ToString(CultureInfo.InvariantCulture), $"피의 제단 ① 비용은 {SchemaInvariants.BloodAltarOption1HpCost}이어야 합니다 (RD-18 §8·§11)."));
                    }
                }
            }
        }

        private static void ValidateMapSlotTemplates(
            Dictionary<string, DataRow> rows,
            Dictionary<string, string> kinds,
            Dictionary<StaticContentId, string> staticIndex,
            Dictionary<string, StaticContentKind?> globalIdKinds,
            List<DataValidationError> errors)
        {
            var seenCoords = new HashSet<(int floor, int pos)>();
            foreach (var kv in rows)
            {
                string id = kv.Key;
                var row = kv.Value;
                bool floorOk = TryReadRequiredInt(SchemaTableNames.MapSlotTemplate, id, row, "floor", 1, SchemaInvariants.FloorCount, errors, out int floor);
                bool posOk = TryReadRequiredInt(SchemaTableNames.MapSlotTemplate, id, row, "position", 1, SchemaInvariants.NodesPerFloor, errors, out int pos);
                if (floorOk && posOk && !seenCoords.Add((floor, pos)))
                {
                    errors.Add(new DataValidationError(SchemaTableNames.MapSlotTemplate, id, "position", SchemaErrorKind.DuplicateId, $"F{floor}.P{pos}", "동일 (floor, position) 칸 템플릿이 중복되었습니다."));
                }

                if (posOk && kinds.TryGetValue(id, out string kind))
                {
                    if (FixedNormalBattlePositions.Contains(pos))
                    {
                        if (kind != "Battle")
                            errors.Add(new DataValidationError(SchemaTableNames.MapSlotTemplate, id, "kind", SchemaErrorKind.RuleInvariantViolation, kind, $"위치 {pos}는 일반 전투(Battle) 칸이어야 합니다 (RD-18 §9)."));
                        RequireEncounterId(id, row, staticIndex, globalIdKinds, errors);
                    }
                    else if (pos == 5)
                    {
                        if (kind != "Elite")
                            errors.Add(new DataValidationError(SchemaTableNames.MapSlotTemplate, id, "kind", SchemaErrorKind.RuleInvariantViolation, kind, "위치 5는 정예(Elite) 칸이어야 합니다 (RD-18 §9)."));
                        RequireEncounterId(id, row, staticIndex, globalIdKinds, errors);
                    }
                    else if (pos == 9)
                    {
                        if (kind != "Boss")
                            errors.Add(new DataValidationError(SchemaTableNames.MapSlotTemplate, id, "kind", SchemaErrorKind.RuleInvariantViolation, kind, "위치 9는 보스(Boss) 칸이어야 합니다 (RD-18 §9)."));
                        RequireEncounterId(id, row, staticIndex, globalIdKinds, errors);
                    }
                    else if (NonBattlePositions.Contains(pos) && row.ContainsColumn("encounterId"))
                    {
                        errors.Add(new DataValidationError(SchemaTableNames.MapSlotTemplate, id, "encounterId", SchemaErrorKind.ForbiddenField, DescribeRaw(row, "encounterId"), $"비전투 위치 {pos}에는 encounterId를 둘 수 없습니다 (RD-18 §9)."));
                    }
                }
            }
        }

        private static void RequireEncounterId(
            string id,
            DataRow row,
            Dictionary<StaticContentId, string> staticIndex,
            Dictionary<string, StaticContentKind?> globalIdKinds,
            List<DataValidationError> errors)
        {
            if (!row.ContainsColumn("encounterId"))
            {
                errors.Add(new DataValidationError(SchemaTableNames.MapSlotTemplate, id, "encounterId", SchemaErrorKind.MissingRequiredField, "", "고정 전투 칸은 encounterId가 필수입니다 (RD-18 §9)."));
            }
            else
            {
                ValidateReferenceField(SchemaTableNames.MapSlotTemplate, id, row, "encounterId", StaticContentKind.Encounter, staticIndex, globalIdKinds, errors);
            }
        }

        private static void ValidateCatalogInvariants(
            Dictionary<string, IReadOnlyList<DataRow>> tableRows,
            Dictionary<string, Dictionary<string, string>> tableKinds,
            Dictionary<string, Dictionary<string, DataRow>> indexedTables,
            SchemaValidationOptions options,
            List<DataValidationError> errors)
        {
            // POOL.NODE_BUFF 존재 여부 (테이블이 있을 때 항상 확인)
            if (indexedTables.TryGetValue(SchemaTableNames.PoolDef, out var pools)
                && tableRows.ContainsKey(SchemaTableNames.PoolDef)
                && !pools.ContainsKey(SchemaInvariants.NodeBuffPoolId))
            {
                errors.Add(new DataValidationError(SchemaTableNames.PoolDef, SchemaInvariants.NodeBuffPoolId, "id", SchemaErrorKind.RuleInvariantViolation, SchemaInvariants.NodeBuffPoolId, "필수 노드 버프 풀 'POOL.NODE_BUFF'가 누락되었습니다 (RD-18 §7·§11)."));
            }

            if (!options.EnforceExactCatalogCounts) return;

            CheckCount(SchemaTableNames.CardDef, "total", indexedTables[SchemaTableNames.CardDef].Count, SchemaInvariants.TotalCardCount, errors);
            CheckCount(SchemaTableNames.CardDef, "kind=Monster", CountKind(tableKinds[SchemaTableNames.CardDef], "Monster"), SchemaInvariants.MonsterCardCount, errors);
            CheckCount(SchemaTableNames.CardDef, "kind=Skill", CountKind(tableKinds[SchemaTableNames.CardDef], "Skill"), SchemaInvariants.SkillCardCount, errors);
            CheckCount(SchemaTableNames.CardDef, "kind=Curse", CountKind(tableKinds[SchemaTableNames.CardDef], "Curse"), SchemaInvariants.CurseCardCount, errors);

            // DR-04: 카드 수에서 짐작하지 않고 고유 효과 ID 수를 따로 센다 (공식 전체 카탈로그만)
            if (options.Context == CatalogValidationContext.Official)
                CheckCount(SchemaTableNames.EffectDef, "total", indexedTables[SchemaTableNames.EffectDef].Count, SchemaInvariants.TotalEffectCount, errors);

            CheckCount(SchemaTableNames.AllyMonsterDef, "total", indexedTables[SchemaTableNames.AllyMonsterDef].Count, SchemaInvariants.AllyMonsterCount, errors);

            CheckCount(SchemaTableNames.EnemyDef, "total", indexedTables[SchemaTableNames.EnemyDef].Count, SchemaInvariants.TotalEnemyCount, errors);
            CheckCount(SchemaTableNames.EnemyDef, "kind=Normal", CountKind(tableKinds[SchemaTableNames.EnemyDef], "Normal"), SchemaInvariants.NormalEnemyCount, errors);
            CheckCount(SchemaTableNames.EnemyDef, "kind=Elite", CountKind(tableKinds[SchemaTableNames.EnemyDef], "Elite"), SchemaInvariants.EliteEnemyCount, errors);
            CheckCount(SchemaTableNames.EnemyDef, "kind=Boss", CountKind(tableKinds[SchemaTableNames.EnemyDef], "Boss"), SchemaInvariants.BossEnemyCount, errors);

            CheckCount(SchemaTableNames.EncounterDef, "total", indexedTables[SchemaTableNames.EncounterDef].Count, SchemaInvariants.EncounterCount, errors);

            if (options.Context == CatalogValidationContext.Official)
            {
                CheckCount(SchemaTableNames.RelicDef, "total", indexedTables[SchemaTableNames.RelicDef].Count, SchemaInvariants.TotalRelicCount, errors);
                CheckCount(SchemaTableNames.RelicDef, "kind=Starter", CountKind(tableKinds[SchemaTableNames.RelicDef], "Starter"), SchemaInvariants.StarterRelicCount, errors);
            }
            else
            {
                CheckCount(SchemaTableNames.RelicDef, "total", indexedTables[SchemaTableNames.RelicDef].Count, SchemaInvariants.NormalRelicCount + SchemaInvariants.BossRelicCount, errors);
            }
            CheckCount(SchemaTableNames.RelicDef, "kind=Normal", CountKind(tableKinds[SchemaTableNames.RelicDef], "Normal"), SchemaInvariants.NormalRelicCount, errors);
            CheckCount(SchemaTableNames.RelicDef, "kind=Boss", CountKind(tableKinds[SchemaTableNames.RelicDef], "Boss"), SchemaInvariants.BossRelicCount, errors);

            CheckCount(SchemaTableNames.NodeBuffDef, "total", indexedTables[SchemaTableNames.NodeBuffDef].Count, SchemaInvariants.NodeBuffCount, errors);
            CheckCount(SchemaTableNames.PoolDef, "kind=NodeBuff", CountKind(tableKinds[SchemaTableNames.PoolDef], "NodeBuff"), SchemaInvariants.NodeBuffPoolCount, errors);
            CheckCount(SchemaTableNames.MapSlotTemplate, "total", indexedTables[SchemaTableNames.MapSlotTemplate].Count, SchemaInvariants.MapSlotTemplateCount, errors);
            CheckCount(SchemaTableNames.FusionRecipeDef, "total", indexedTables[SchemaTableNames.FusionRecipeDef].Count, SchemaInvariants.FusionRecipeCount, errors);
        }

        private static void CheckCount(string table, string field, int actual, int expected, List<DataValidationError> errors)
        {
            if (actual != expected)
            {
                errors.Add(new DataValidationError(table, "*", field, SchemaErrorKind.CountInvariantViolation, actual.ToString(CultureInfo.InvariantCulture), $"공식 수량 불변량 위반: 기대 {expected}, 실제 {actual} (RD-18 §3·§11)."));
            }
        }

        private static int CountKind(Dictionary<string, string> kinds, string target)
        {
            int n = 0;
            foreach (var v in kinds.Values) if (v == target) n++;
            return n;
        }

        private static void ValidateClassScopeField(
            string table,
            string id,
            DataRow row,
            bool allowCurseScope,
            Dictionary<string, DataRow> classRows,
            List<DataValidationError> errors)
        {
            if (!TryReadRequiredString(table, id, row, "classId", errors, out string classId)) return;
            if (classId == "COM") return;
            if (allowCurseScope && classId == "CUR") return;
            if (classId.StartsWith("CLASS.", StringComparison.Ordinal))
            {
                if (!classRows.ContainsKey(classId))
                {
                    errors.Add(new DataValidationError(table, id, "classId", SchemaErrorKind.MissingReference, classId, $"존재하지 않는 ClassDef 참조 '{classId}'입니다."));
                }
                return;
            }
            string allowed = allowCurseScope ? "CLASS.* / COM / CUR" : "CLASS.* / COM";
            errors.Add(new DataValidationError(table, id, "classId", SchemaErrorKind.InvalidEnum, classId, $"classId는 {allowed} 형식이어야 합니다 (RD-18 §5)."));
        }

        private static void ValidateLimitFields(
            string table,
            string id,
            DataRow row,
            List<DataValidationError> errors,
            bool requireSuccessRuleWhenLimited = false)
        {
            bool hasScope = row.ContainsColumn("limitScope");
            bool hasCount = row.ContainsColumn("limitCount");
            if (!hasScope && !hasCount) return;

            if (!hasScope && hasCount)
            {
                errors.Add(new DataValidationError(table, id, "limitScope", SchemaErrorKind.MissingRequiredField, "", "limitCount를 지정하면 limitScope가 필수입니다."));
                return;
            }

            if (!TryReadRequiredString(table, id, row, "limitScope", errors, out string scope)) return;
            if (!LimitScopes.Contains(scope))
            {
                errors.Add(new DataValidationError(table, id, "limitScope", SchemaErrorKind.InvalidEnum, scope, "허용되지 않은 limitScope 열거형입니다 (None/Round/Combat/Visit/OriginalCard)."));
                return;
            }

            if (scope == "None")
            {
                if (hasCount)
                {
                    errors.Add(new DataValidationError(table, id, "limitCount", SchemaErrorKind.ForbiddenField, DescribeRaw(row, "limitCount"), "limitScope가 None이면 limitCount를 지정할 수 없습니다 (무제한에 -1 금지, RD-18 §5)."));
                }
            }
            else
            {
                TryReadRequiredInt(table, id, row, "limitCount", 1, int.MaxValue, errors, out _);
                if (requireSuccessRuleWhenLimited && !row.ContainsColumn("successRule"))
                {
                    errors.Add(new DataValidationError(table, id, "successRule", SchemaErrorKind.MissingRequiredField, "", "한도가 있는 유물/효과는 successRule이 필수입니다 (RD-18 §5)."));
                }
                else if (row.ContainsColumn("successRule"))
                {
                    TryReadRequiredString(table, id, row, "successRule", errors, out _);
                }
            }
        }

        private static void ValidateEffectOrHandlerReference(
            string table,
            string id,
            DataRow row,
            string field,
            bool allowHandlerId,
            Dictionary<StaticContentId, string> staticIndex,
            Dictionary<string, StaticContentKind?> globalIdKinds,
            List<DataValidationError> errors)
        {
            if (!TryReadNonEmptyOptionalString(table, id, row, field, errors, out string target)) return;
            ValidateEffectOrHandlerValue(table, id, field, target, allowHandlerId, staticIndex, globalIdKinds, errors);
        }

        private static void ValidateEffectIdsArray(
            string table,
            string id,
            DataRow row,
            bool allowHandlerId,
            Dictionary<StaticContentId, string> staticIndex,
            Dictionary<string, StaticContentKind?> globalIdKinds,
            List<DataValidationError> errors)
        {
            if (!TryReadRequiredStringArray(table, id, row, "effectIds", requireNonEmpty: true, errors, out var ids))
                return;
            for (int i = 0; i < ids.Count; i++)
            {
                ValidateEffectOrHandlerValue(table, id, $"effectIds[{i}]", ids[i], allowHandlerId, staticIndex, globalIdKinds, errors);
            }
        }

        private static void ValidateEffectOrHandlerValue(
            string table,
            string id,
            string field,
            string target,
            bool allowHandlerId,
            Dictionary<StaticContentId, string> staticIndex,
            Dictionary<string, StaticContentKind?> globalIdKinds,
            List<DataValidationError> errors)
        {
            if (ApprovedHandlerIds.Contains(target))
            {
                if (!allowHandlerId)
                {
                    errors.Add(new DataValidationError(table, id, field, SchemaErrorKind.UnsupportedContent, target, $"{table}은 특수 HandlerId('{target}')를 호출할 수 없습니다 (RD-18 §6)."));
                }
                return;
            }

            ValidateStaticReferenceValue(table, id, field, target, StaticContentKind.Effect, staticIndex, globalIdKinds, errors);
        }

        private static void ValidateReferenceField(
            string table,
            string id,
            DataRow row,
            string field,
            StaticContentKind expectedKind,
            Dictionary<StaticContentId, string> staticIndex,
            Dictionary<string, StaticContentKind?> globalIdKinds,
            List<DataValidationError> errors)
        {
            if (!TryReadNonEmptyOptionalString(table, id, row, field, errors, out string target)) return;
            ValidateStaticReferenceValue(table, id, field, target, expectedKind, staticIndex, globalIdKinds, errors);
        }

        private static void ValidateStaticReferenceValue(
            string table,
            string id,
            string field,
            string targetId,
            StaticContentKind expectedKind,
            Dictionary<StaticContentId, string> staticIndex,
            Dictionary<string, StaticContentKind?> globalIdKinds,
            List<DataValidationError> errors)
        {
            if (string.IsNullOrWhiteSpace(targetId))
            {
                errors.Add(new DataValidationError(table, id, field, SchemaErrorKind.EmptyId, targetId ?? "", "참조 없음은 빈 문자열이 아니라 필드를 생략해야 합니다 (RD-18 §5)."));
                return;
            }
            var expected = new StaticContentId(expectedKind, targetId);
            if (staticIndex.ContainsKey(expected)) return;

            if (globalIdKinds.TryGetValue(targetId, out var actualKind))
            {
                string actualLabel = actualKind.HasValue ? actualKind.Value.ToString() : "Unknown";
                errors.Add(new DataValidationError(table, id, field, SchemaErrorKind.ReferenceKindMismatch, targetId, $"참조 종류 불일치: 기대 {expectedKind}, 실제 {actualLabel} ('{targetId}')."));
            }
            else
            {
                errors.Add(new DataValidationError(table, id, field, SchemaErrorKind.MissingReference, targetId, $"존재하지 않는 {expectedKind} 참조 '{targetId}'입니다."));
            }
        }

        internal static void ValidateTableKindEnum(string table, string id, string kind, List<DataValidationError> errors)
        {
            HashSet<string> allowed;
            switch (table)
            {
                case SchemaTableNames.ClassDef: allowed = ClassKinds; break;
                case SchemaTableNames.CardDef: allowed = CardKinds; break;
                case SchemaTableNames.AllyMonsterDef: allowed = AllyMonsterKinds; break;
                case SchemaTableNames.EnemyDef: allowed = EnemyKinds; break;
                case SchemaTableNames.BossPatternDef: allowed = BossPatternKinds; break;
                case SchemaTableNames.EncounterDef: allowed = EnemyKinds; break;
                case SchemaTableNames.StatusDef: allowed = ApprovedStatusKinds; break;
                case SchemaTableNames.FloorEffectDef: allowed = FloorEffectKinds; break;
                case SchemaTableNames.RelicDef: allowed = RelicKinds; break;
                case SchemaTableNames.EffectDef: allowed = ApprovedEffectKinds; break;
                case SchemaTableNames.FusionRecipeDef: allowed = FusionRecipeKinds; break;
                case SchemaTableNames.EvolutionPathDef: allowed = EvolutionPathKinds; break;
                case SchemaTableNames.PoolDef: allowed = PoolKinds; break;
                case SchemaTableNames.EventDef: allowed = EventKinds; break;
                case SchemaTableNames.MapSlotTemplate: allowed = MapSlotKinds; break;
                case SchemaTableNames.NodeBuffDef: allowed = NodeBuffKinds; break;
                default: return;
            }

            if (!allowed.Contains(kind))
            {
                var errorKind = table == SchemaTableNames.StatusDef && ForbiddenStatuses.Contains(kind)
                    ? SchemaErrorKind.UnsupportedContent
                    : SchemaErrorKind.InvalidEnum;
                errors.Add(new DataValidationError(table, id, "kind", errorKind, kind, $"{table}에서 지원하지 않는 kind 값 '{kind}'입니다."));
            }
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

        private static bool TryReadRequiredString(
            string table,
            string recordId,
            DataRow row,
            string field,
            List<DataValidationError> errors,
            out string value,
            bool isIdField = false)
        {
            value = string.Empty;
            if (!row.TryGetRaw(field, out object raw) || raw == null)
            {
                errors.Add(new DataValidationError(table, recordId, field, isIdField ? SchemaErrorKind.EmptyId : SchemaErrorKind.MissingRequiredField, "null", $"필수 문자열 필드 '{field}'가 누락되었습니다."));
                return false;
            }
            if (!(raw is string s))
            {
                errors.Add(new DataValidationError(table, recordId, field, SchemaErrorKind.InvalidType, DescribeValue(raw), $"필드 '{field}'는 문자열이어야 합니다 (묵시적 변환 금지)."));
                return false;
            }
            if (string.IsNullOrWhiteSpace(s))
            {
                errors.Add(new DataValidationError(table, recordId, field, isIdField ? SchemaErrorKind.EmptyId : SchemaErrorKind.MissingRequiredField, s, $"필드 '{field}'가 비어 있습니다."));
                return false;
            }
            value = s;
            return true;
        }

        private static bool TryReadNonEmptyOptionalString(
            string table,
            string recordId,
            DataRow row,
            string field,
            List<DataValidationError> errors,
            out string value)
        {
            value = string.Empty;
            if (!row.TryGetRaw(field, out object raw)) return false;
            if (raw == null)
            {
                errors.Add(new DataValidationError(table, recordId, field, SchemaErrorKind.EmptyId, "null", $"참조 필드 '{field}'는 null 대신 생략해야 합니다 (RD-18 §5)."));
                return false;
            }
            if (!(raw is string s))
            {
                errors.Add(new DataValidationError(table, recordId, field, SchemaErrorKind.InvalidType, DescribeValue(raw), $"필드 '{field}'는 문자열이어야 합니다."));
                return false;
            }
            if (string.IsNullOrWhiteSpace(s))
            {
                errors.Add(new DataValidationError(table, recordId, field, SchemaErrorKind.EmptyId, s, $"참조 없음은 빈 문자열이 아니라 필드 '{field}'를 생략해야 합니다 (RD-18 §5)."));
                return false;
            }
            value = s;
            return true;
        }

        private static bool TryReadRequiredInt(
            string table,
            string recordId,
            DataRow row,
            string field,
            int min,
            int max,
            List<DataValidationError> errors,
            out int value)
        {
            value = 0;
            if (!row.TryGetRaw(field, out object raw) || raw == null)
            {
                errors.Add(new DataValidationError(table, recordId, field, SchemaErrorKind.MissingRequiredField, "null", $"필수 정수 필드 '{field}'가 누락되었습니다."));
                return false;
            }
            if (!(raw is double d) || double.IsNaN(d) || double.IsInfinity(d) || Math.Floor(d) != d || d < int.MinValue || d > int.MaxValue)
            {
                errors.Add(new DataValidationError(table, recordId, field, SchemaErrorKind.InvalidType, DescribeValue(raw), $"필드 '{field}'는 정수여야 합니다 (문자열·소수·불리언 묵시적 변환 금지)."));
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

        private static bool TryReadRequiredStringArray(
            string table,
            string recordId,
            DataRow row,
            string field,
            bool requireNonEmpty,
            List<DataValidationError> errors,
            out List<string> values)
        {
            values = new List<string>();
            if (!row.TryGetRaw(field, out object raw) || raw == null)
            {
                errors.Add(new DataValidationError(table, recordId, field, SchemaErrorKind.MissingRequiredField, "null", $"필수 배열 필드 '{field}'가 누락되었습니다."));
                return false;
            }
            if (!(raw is IReadOnlyList<object> list))
            {
                errors.Add(new DataValidationError(table, recordId, field, SchemaErrorKind.InvalidType, DescribeValue(raw), $"필드 '{field}'는 배열이어야 합니다."));
                return false;
            }
            if (requireNonEmpty && list.Count == 0)
            {
                errors.Add(new DataValidationError(table, recordId, field, SchemaErrorKind.OutOfRange, "[]", $"배열 필드 '{field}'는 비어 있을 수 없습니다."));
                return false;
            }
            bool ok = true;
            for (int i = 0; i < list.Count; i++)
            {
                if (!(list[i] is string s))
                {
                    errors.Add(new DataValidationError(table, recordId, $"{field}[{i}]", SchemaErrorKind.InvalidType, DescribeValue(list[i]), "배열 요소는 문자열이어야 합니다."));
                    ok = false;
                }
                else if (string.IsNullOrWhiteSpace(s))
                {
                    errors.Add(new DataValidationError(table, recordId, $"{field}[{i}]", SchemaErrorKind.EmptyId, s, "배열 요소 ID가 비어 있습니다."));
                    ok = false;
                }
                else
                {
                    values.Add(s);
                }
            }
            return ok;
        }

        internal static bool TryReadDistinctIntArray(
            string table,
            string recordId,
            DataRow row,
            string field,
            int min,
            int max,
            List<DataValidationError> errors,
            out List<int> values)
        {
            values = new List<int>();
            if (!row.TryGetRaw(field, out object raw) || raw == null)
            {
                errors.Add(new DataValidationError(table, recordId, field, SchemaErrorKind.MissingRequiredField, "null", $"배열 필드 '{field}'는 null 대신 생략하거나 정수 배열이어야 합니다."));
                return false;
            }
            if (!(raw is IReadOnlyList<object> list))
            {
                errors.Add(new DataValidationError(table, recordId, field, SchemaErrorKind.InvalidType, DescribeValue(raw), $"필드 '{field}'는 정수 배열이어야 합니다."));
                return false;
            }
            if (list.Count == 0)
            {
                errors.Add(new DataValidationError(table, recordId, field, SchemaErrorKind.OutOfRange, "[]", $"배열 필드 '{field}'는 비어 있을 수 없습니다."));
                return false;
            }
            var seen = new HashSet<int>();
            bool ok = true;
            for (int i = 0; i < list.Count; i++)
            {
                if (!(list[i] is double d) || double.IsNaN(d) || double.IsInfinity(d) || Math.Floor(d) != d || d < int.MinValue || d > int.MaxValue)
                {
                    errors.Add(new DataValidationError(table, recordId, $"{field}[{i}]", SchemaErrorKind.InvalidType, DescribeValue(list[i]), $"배열 필드 '{field}'의 요소는 정수여야 합니다."));
                    ok = false;
                    continue;
                }
                int parsed = (int)d;
                if (parsed < min || parsed > max)
                {
                    errors.Add(new DataValidationError(table, recordId, $"{field}[{i}]", SchemaErrorKind.OutOfRange, parsed.ToString(CultureInfo.InvariantCulture), $"배열 필드 '{field}' 값 {parsed}가 허용 범위 [{min}, {max}] 밖입니다."));
                    ok = false;
                    continue;
                }
                if (!seen.Add(parsed))
                {
                    errors.Add(new DataValidationError(table, recordId, $"{field}[{i}]", SchemaErrorKind.DuplicateId, parsed.ToString(CultureInfo.InvariantCulture), $"배열 필드 '{field}'에 중복 층 값 {parsed}가 있습니다."));
                    ok = false;
                    continue;
                }
                values.Add(parsed);
            }
            return ok;
        }

        private static string DescribeRaw(DataRow row, string field)
        {
            return row.TryGetRaw(field, out object raw) ? DescribeValue(raw) : "<missing>";
        }

        private static string DescribeValue(object raw)
        {
            if (raw == null) return "null";
            if (raw is bool b) return b ? "true" : "false";
            if (raw is double d) return d.ToString(CultureInfo.InvariantCulture);
            if (raw is IReadOnlyList<object> list) return $"Array({list.Count})";
            if (raw is IReadOnlyDictionary<string, object> dict) return $"Object({dict.Count})";
            return raw.ToString();
        }
    }
}
