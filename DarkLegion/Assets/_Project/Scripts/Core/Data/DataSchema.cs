using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace DarkLegion.Core
{
    /// <summary>RD-18 승인 논리 테이블 16종 이름 상수 (`RD-18` §5).</summary>
    public static class SchemaTableNames
    {
        public const string ClassDef = "ClassDef";
        public const string CardDef = "CardDef";
        public const string AllyMonsterDef = "AllyMonsterDef";
        public const string EnemyDef = "EnemyDef";
        public const string BossPatternDef = "BossPatternDef";
        public const string EncounterDef = "EncounterDef";
        public const string StatusDef = "StatusDef";
        public const string FloorEffectDef = "FloorEffectDef";
        public const string RelicDef = "RelicDef";
        public const string EffectDef = "EffectDef";
        public const string FusionRecipeDef = "FusionRecipeDef";
        public const string EvolutionPathDef = "EvolutionPathDef";
        public const string PoolDef = "PoolDef";
        public const string EventDef = "EventDef";
        public const string MapSlotTemplate = "MapSlotTemplate";
        public const string NodeBuffDef = "NodeBuffDef";

        public static readonly IReadOnlyList<string> All = new ReadOnlyCollection<string>(new[]
        {
            ClassDef,
            CardDef,
            AllyMonsterDef,
            EnemyDef,
            BossPatternDef,
            EncounterDef,
            StatusDef,
            FloorEffectDef,
            RelicDef,
            EffectDef,
            FusionRecipeDef,
            EvolutionPathDef,
            PoolDef,
            EventDef,
            MapSlotTemplate,
            NodeBuffDef
        });
    }

    /// <summary>RD-18 공식 수량 및 수치 불변량 상수 (`RD-18` §3·§7~§12).</summary>
    public static class SchemaInvariants
    {
        public const int MonsterCardCount = 90;
        public const int SkillCardCount = 97;
        public const int CurseCardCount = 5;
        public const int TotalCardCount = 192;
        /// <summary>EffectDef 행 수 = 195 + 함정 고유 효과 10 (DR-04) + 시작 유물 고유 효과 4 (PD-REV-01 A, D-114).</summary>
        public const int TotalEffectCount = 209;
        public const int AllyMonsterCount = 100;
        public const int NormalEnemyCount = 15;
        public const int EliteEnemyCount = 5;
        public const int BossEnemyCount = 5;
        public const int TotalEnemyCount = 25;
        public const int EncounterCount = 25;
        public const int StarterRelicCount = 4;
        public const int NormalRelicCount = 8;
        public const int BossRelicCount = 4;
        public const int TotalRelicCount = 16;
        public const int NodeBuffCount = 3;
        public const int NodeBuffPoolCount = 1;
        public const int FloorCount = 5;
        public const int NodesPerFloor = 9;
        public const int MapSlotTemplateCount = 45;
        public const int FusionRecipeCount = 7;

        public const int MaxSimultaneousSlots = 4;
        /// <summary>일반·정예 편성 목록(초기 활성 + 대기) 최대 길이 (RD-04 RD04-Q02·Q10, IMP-041C D-2a). 보스 본체는 세지 않는다.</summary>
        public const int MaxFormationLength = 10;
        public const int StartDeckSize = 10;
        public const int HandLimit = 10;
        public const int MaxShield = 99;
        public const int BaseCrystal = 3;
        public const int MaxBurnOrPoisonStacks = 20;
        public const int BloodAltarOption1HpCost = 8;
        public const int BossPhaseTransitionCount = 1;
        public const string NodeBuffPoolId = "POOL.NODE_BUFF";
        public const string BattleGeneratedCurseId = "CUR_001";
        public const string CrusadePressureId = "FD.CRUSADE_PRESSURE";
    }

    /// <summary>데이터 스키마 검증 오류 유형 (`RD-18` §11).</summary>
    public enum SchemaErrorKind
    {
        MissingTable = 0,
        MissingRequiredField = 1,
        InvalidType = 2,
        OutOfRange = 3,
        InvalidEnum = 4,
        EmptyId = 5,
        DuplicateId = 6,
        MissingReference = 7,
        ReferenceKindMismatch = 8,
        ForbiddenField = 9,
        UnsupportedContent = 10,
        CountInvariantViolation = 11,
        RuleInvariantViolation = 12
    }

    /// <summary>구조화된 스키마 검증 오류 기록 (`RD-18` §11).</summary>
    public sealed class DataValidationError
    {
        public string Table { get; }
        public string RecordId { get; }
        public string Field { get; }
        public SchemaErrorKind ErrorKind { get; }
        public string ActualOrTargetValue { get; }
        public string Reason { get; }

        public DataValidationError(
            string table,
            string recordId,
            string field,
            SchemaErrorKind errorKind,
            string actualOrTargetValue,
            string reason)
        {
            Table = table ?? string.Empty;
            RecordId = recordId ?? string.Empty;
            Field = field ?? string.Empty;
            ErrorKind = errorKind;
            ActualOrTargetValue = actualOrTargetValue ?? string.Empty;
            Reason = reason ?? string.Empty;
        }

        public override string ToString() =>
            $"[{ErrorKind}] {Table}/{RecordId}.{Field} (value='{ActualOrTargetValue}'): {Reason}";
    }

    /// <summary>
    /// RD-18 §6.10 (IMP-039E PM-FIX-02): 전체 카탈로그 검증 목적. 검증 대상 데이터가 아니라 호출자가 정한다.
    /// 데이터가 누락·변조되어도 문맥은 바뀌지 않는다.
    /// </summary>
    public enum CatalogValidationContext
    {
        /// <summary>공식 카탈로그 검증 (기본값). 공식 저주 CUR_001~005 고정 계약과 Curse effectId 필수를 적용한다.</summary>
        Official = 0,

        /// <summary>
        /// 레거시 카탈로그 호환 검증. 레거시 검증 데이터가 공식 저주와 같은 ID(CUR_001~005)를 다른 내용으로 쓰므로,
        /// 그 두 규칙만 적용하지 않는다. 나머지 규칙(RD15_C_G* 공식 카드 고정 포함)은 Official과 같다.
        /// </summary>
        Legacy = 1,
    }

    /// <summary>불변 스키마 검증 옵션. 기본값은 전체 공식 수량 불변량과 공식 검증 문맥까지 강제하며 외부에서 변경할 수 없다.</summary>
    public sealed class SchemaValidationOptions
    {
        public static readonly SchemaValidationOptions StrictFullCatalog = new SchemaValidationOptions(enforceExactCatalogCounts: true);

        public static readonly SchemaValidationOptions StructuralOnly = new SchemaValidationOptions(enforceExactCatalogCounts: false);

        /// <summary>레거시 전체 카탈로그 호환 검증 (수량 불변량 강제, <see cref="CatalogValidationContext.Legacy"/>).</summary>
        public static readonly SchemaValidationOptions LegacyFullCatalog =
            new SchemaValidationOptions(enforceExactCatalogCounts: true, context: CatalogValidationContext.Legacy);

        /// <summary>레거시 카탈로그 구조 검증 (수량 불변량 미강제, <see cref="CatalogValidationContext.Legacy"/>).</summary>
        public static readonly SchemaValidationOptions LegacyStructuralOnly =
            new SchemaValidationOptions(enforceExactCatalogCounts: false, context: CatalogValidationContext.Legacy);

        /// <summary>true이면 RD-18 §3·§11의 정확한 전체 카탈로그 수량(192/100/25/25/12/3/1/45/7)을 강제한다.</summary>
        public bool EnforceExactCatalogCounts { get; }

        /// <summary>공식/레거시 검증 문맥. 기본값은 <see cref="CatalogValidationContext.Official"/>이다.</summary>
        public CatalogValidationContext Context { get; }

        public SchemaValidationOptions(bool enforceExactCatalogCounts = true, CatalogValidationContext context = CatalogValidationContext.Official)
        {
            if (context != CatalogValidationContext.Official && context != CatalogValidationContext.Legacy)
                throw new ArgumentOutOfRangeException(nameof(context), context, "정의되지 않은 카탈로그 검증 문맥입니다.");
            EnforceExactCatalogCounts = enforceExactCatalogCounts;
            Context = context;
        }
    }

    /// <summary>
    /// 검증을 통과한 읽기 전용 공식 스키마 카탈로그.
    /// 오류가 0건일 때만 <see cref="DataSchemaValidator"/>가 생성한다.
    /// </summary>
    public sealed class ValidatedSchemaCatalog
    {
        private readonly Dictionary<string, IReadOnlyList<DataRow>> _tables;
        private readonly Dictionary<StaticContentId, string> _staticIndex;
        private readonly Dictionary<string, int> _counts;

        internal ValidatedSchemaCatalog(
            Dictionary<string, IReadOnlyList<DataRow>> tables,
            Dictionary<StaticContentId, string> staticIndex)
        {
            _tables = tables;
            _staticIndex = staticIndex;
            _counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var kv in tables)
            {
                _counts[kv.Key] = kv.Value.Count;
            }
        }

        public IReadOnlyDictionary<string, int> TableCounts => new ReadOnlyDictionary<string, int>(_counts);

        public bool ContainsStaticId(StaticContentId id) => id.IsValid && _staticIndex.ContainsKey(id);

        public IReadOnlyList<DataRow> RowsOf(string tableName)
        {
            if (tableName == null || !_tables.TryGetValue(tableName, out var rows))
            {
                throw new KeyNotFoundException($"table '{tableName}' is not in validated catalog");
            }
            return rows;
        }
    }

    /// <summary>RD-18 스키마 검증 결과. 오류가 1건이라도 있으면 <see cref="Catalog"/>는 항상 null이다. 경고만 있으면 카탈로그는 유효하다.</summary>
    public sealed class SchemaValidationResult
    {
        public bool IsValid => Errors.Count == 0 && Catalog != null;
        public IReadOnlyList<DataValidationError> Errors { get; }
        public IReadOnlyList<DataValidationError> Warnings { get; }
        public ValidatedSchemaCatalog Catalog { get; }

        private SchemaValidationResult(
            IReadOnlyList<DataValidationError> errors,
            IReadOnlyList<DataValidationError> warnings,
            ValidatedSchemaCatalog catalog)
        {
            Errors = errors;
            Warnings = warnings ?? new ReadOnlyCollection<DataValidationError>(Array.Empty<DataValidationError>());
            Catalog = catalog;
        }

        internal static SchemaValidationResult Succeeded(
            ValidatedSchemaCatalog catalog,
            IReadOnlyList<DataValidationError> warnings = null)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            var warn = warnings == null || warnings.Count == 0
                ? (IReadOnlyList<DataValidationError>)new ReadOnlyCollection<DataValidationError>(Array.Empty<DataValidationError>())
                : new ReadOnlyCollection<DataValidationError>(new List<DataValidationError>(warnings));
            return new SchemaValidationResult(
                new ReadOnlyCollection<DataValidationError>(Array.Empty<DataValidationError>()),
                warn,
                catalog);
        }

        public static SchemaValidationResult Failed(IReadOnlyList<DataValidationError> errors)
        {
            if (errors == null || errors.Count == 0)
            {
                throw new ArgumentException("failed validation result must contain at least one error", nameof(errors));
            }
            var copy = new List<DataValidationError>(errors.Count);
            copy.AddRange(errors);
            return new SchemaValidationResult(
                new ReadOnlyCollection<DataValidationError>(copy),
                new ReadOnlyCollection<DataValidationError>(Array.Empty<DataValidationError>()),
                null);
        }
    }
}
