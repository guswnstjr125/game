using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>
    /// RD-18 §6.12 일반·정예 적 정적 데이터 계약 (IMP-041A, 사용자 승인 D-1~D-4). staging 검증과 전체 카탈로그 검증이 함께 쓴다.
    /// Python tools/check_catalog_staging.py의 enemy_attribute_errors·enemy_effect_contract_errors와 같은 판정이다.
    /// 행동 데이터(공격 횟수·부가 효과·소환·저주·편성 제한·도발)는 enemies.xlsx 행이 원본이다. 여기 값은 승인 값 대조에만 쓴다 (D-1).
    /// 실행(공격 횟수·부가 효과·소환·저주·도발)과 전투 원인 ID 발급은 이 클래스의 범위가 아니다 (ENEMY-RT-01~03, D-4).
    /// </summary>
    public static class EnemyDataSchema
    {
        internal const string EnemyDomain = "enemies.xlsx";
        internal const string EffectPrefix = "EFF.ENE.";
        private const string L4Effect = EffectPrefix + "L4";

        private static Dictionary<string, object> Enemy(string name, string kind, int floor, int hp, int atk, int def, int attackCount,
            params (string key, object value)[] extra)
        {
            var row = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["displayName"] = name, ["kind"] = kind, ["floor"] = floor, ["hp"] = hp, ["atk"] = atk, ["def"] = def,
                ["actionClass"] = "DirectAttack", ["attackCount"] = attackCount,
            };
            foreach (var (key, value) in extra) row[key] = value;
            return row;
        }

        private static (string, object)[] Elite(string summon, params (string, object)[] extra) =>
            new (string, object)[] { ("summonEnemyId", summon), ("summonCount", 1), ("summonCombatLimit", 1) }.Concat(extra).ToArray();

        /// <summary>RD-16 §5·§6, RD-18 부록 §3: 공식 일반 15종·정예 5종 (id 제외 승인 필드 전체).</summary>
        private static readonly Dictionary<string, Dictionary<string, object>> OfficialEnemies = new Dictionary<string, Dictionary<string, object>>(StringComparer.Ordinal)
        {
            ["RD16-N11"] = Enemy("해골 병사", "Normal", 1, 8, 2, 0, 1),
            ["RD16-N12"] = Enemy("시체 벌레", "Normal", 1, 10, 3, 0, 1, ("combatSpawnLimit", 1)),
            ["RD16-N13"] = Enemy("뼈 방패", "Normal", 1, 8, 2, 1, 1, ("taunt", "Defensive")),
            ["RD16-N21"] = Enemy("독이끼", "Normal", 2, 14, 4, 0, 1, ("effectId", EffectPrefix + "N21")),
            ["RD16-N22"] = Enemy("이끼 덩굴", "Normal", 2, 16, 7, 1, 1),
            ["RD16-N23"] = Enemy("가시 늑대", "Normal", 2, 19, 8, 0, 1, ("combatSpawnLimit", 1)),
            ["RD16-N31"] = Enemy("성소 망령", "Normal", 3, 17, 4, 0, 1, ("effectId", EffectPrefix + "N31")),
            ["RD16-N32"] = Enemy("속박 수도사", "Normal", 3, 19, 7, 1, 1, ("effectId", EffectPrefix + "N32")),
            ["RD16-N33"] = Enemy("저주 종", "Normal", 3, 14, 8, 0, 1, ("fieldConcurrentLimit", 1)),
            ["RD16-N41"] = Enemy("타락 기사", "Normal", 4, 20, 8, 1, 1),
            ["RD16-N42"] = Enemy("사슬 사제", "Normal", 4, 18, 4, 0, 1, ("effectId", EffectPrefix + "N42")),
            ["RD16-N43"] = Enemy("성전 파수", "Normal", 4, 23, 10, 0, 1, ("combatSpawnLimit", 1)),
            ["RD16-N51"] = Enemy("심연 감시", "Normal", 5, 23, 7, 1, 1),
            ["RD16-N52"] = Enemy("공허 발톱", "Normal", 5, 20, 8, 0, 1, ("combatSpawnLimit", 1)),
            ["RD16-N53"] = Enemy("절망 신도", "Normal", 5, 27, 4, 1, 1),
            ["RD16-L1"] = Enemy("납골 문지기", "Elite", 1, 16, 3, 1, 1, Elite("RD16-N11", ("taunt", "Defensive"))),
            ["RD16-L2"] = Enemy("독림 추적자", "Elite", 2, 27, 4, 0, 2, Elite("RD16-N21", ("effectId", EffectPrefix + "L2"))),
            ["RD16-L3"] = Enemy("성소 심부름꾼", "Elite", 3, 24, 7, 1, 1, Elite("RD16-N33",
                ("curseEffectId", "CreateBattleCurse"), ("curseCardId", SchemaInvariants.BattleGeneratedCurseId), ("curseCount", 1), ("curseActionStep", 2))),
            ["RD16-L4"] = Enemy("타락 집행관", "Elite", 4, 30, 9, 1, 1, Elite("RD16-N42", ("effectId", L4Effect))),
            ["RD16-L5"] = Enemy("심연 사냥꾼", "Elite", 5, 32, 4, 1, 2, Elite("RD16-N51")),
        };

        private static Dictionary<string, object> Rider(string name, string status, params (string key, object value)[] extra)
        {
            var row = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["displayName"] = name, ["kind"] = "ApplyStatus", ["statusId"] = status, ["amount"] = 1,
                ["triggerEvent"] = "OnOwnDirectAttack", ["targetScope"] = "AttackTargetMonster",
            };
            foreach (var (key, value) in extra) row[key] = value;
            return row;
        }

        /// <summary>RD-16 §6·§11, D-1·D-3: 공식 적 효과 6종 (id 제외 승인 필드 전체).</summary>
        private static readonly Dictionary<string, Dictionary<string, object>> OfficialEffects = new Dictionary<string, Dictionary<string, object>>(StringComparer.Ordinal)
        {
            [EffectPrefix + "N21"] = Rider("독이끼 · 직접 공격 대상 아군 몬스터 Poison 1", "STATUS_POISON"),
            [EffectPrefix + "N31"] = Rider("성소 망령 · 직접 공격 대상 아군 몬스터 Weak 1", "STATUS_WEAK"),
            [EffectPrefix + "N32"] = Rider("속박 수도사 · 직접 공격 대상 아군 몬스터 Bind 1", "STATUS_BIND"),
            [EffectPrefix + "N42"] = Rider("사슬 사제 · 직접 공격 대상 아군 몬스터 Weak 1", "STATUS_WEAK"),
            [EffectPrefix + "L2"] = Rider("독림 추적자 · 행동의 첫 공격 대상 아군 몬스터 Poison 1", "STATUS_POISON", ("sourceFilter", "FirstAttackOfAction")),
            // D-3 (A안): 그 직접 공격의 실제 대상(몬스터·플레이어). 생존 대상의 실제 지속 증가만 성공, 전투당 1회, 성공 시 성전 압박.
            [L4Effect] = Rider("타락 집행관 · 직접 공격 대상 Vulnerable 1 · 성전 압박", "STATUS_VULNERABLE",
                ("targetScope", "DirectAttackTarget"), ("sourceFilter", "SurvivingTargetOnly"), ("successRule", "ActualVulnerableDurationIncrease"),
                ("limitScope", "Combat"), ("limitCount", 1), ("floorEffectId", SchemaInvariants.CrusadePressureId)),
        };

        /// <summary>D-1: EnemyDef 공식 일반·정예 행 전용 새 필드. 다른 테이블과 보스·기타 EnemyDef 행에는 둘 수 없다.</summary>
        internal static readonly string[] EnemyOnlyFields =
        {
            "attackCount", "summonEnemyId", "summonCount", "summonCombatLimit", "curseEffectId", "curseCount", "curseActionStep",
            "combatSpawnLimit", "fieldConcurrentLimit",
        };

        /// <summary>EnemyDef 공식 행만 쓰는 기존 이름 필드 (AllyMonsterDef taunt, EffectDef·BossPatternDef curseCardId는 원래 계약 그대로).</summary>
        private static readonly string[] OfficialEnemyRowOnlyFields = { "taunt", "curseCardId" };

        /// <summary>D-1·D-3·IMP-041B FIX-05: 공식 적 효과 전용 어휘. OnOwnDirectAttack·AttackTargetMonster만 EFF.BOSS.B2_POISON 1건을 명시 허용한다.</summary>
        private static readonly (string field, string value, string[] owners)[] EnemyOnlyVocabulary =
        {
            ("triggerEvent", "OnOwnDirectAttack", OfficialEffects.Keys.Concat(new[] { BossPatternDataSchema.B2PoisonEffect }).ToArray()),
            ("targetScope", "AttackTargetMonster", OfficialEffects.Where(kv => (string)kv.Value["targetScope"] == "AttackTargetMonster").Select(kv => kv.Key).Concat(new[] { BossPatternDataSchema.B2PoisonEffect }).ToArray()),
            ("sourceFilter", "FirstAttackOfAction", new[] { EffectPrefix + "L2" }),
            ("successRule", "ActualVulnerableDurationIncrease", new[] { L4Effect }),
        };

        internal static IEnumerable<string> OfficialEnemyIds => OfficialEnemies.Keys;
        internal static IEnumerable<string> OfficialEffectIds => OfficialEffects.Keys;

        /// <summary>공식 일반·정예 적 ID 공간 (enemies.xlsx 소유). 보스 RD16-B*는 IMP-041B 범위다.</summary>
        internal static bool IsEnemyNamespace(string id) =>
            id != null && (id.StartsWith("RD16-N", StringComparison.Ordinal) || id.StartsWith("RD16-L", StringComparison.Ordinal));

        private static string Describe(object value) =>
            value is string s ? s : value is IFormattable f ? f.ToString(null, CultureInfo.InvariantCulture) : value?.ToString() ?? "null";

        private static bool SameScalar(object raw, object expected)
        {
            if (expected is string s) return raw is string actual && actual == s;
            if (expected is int n) return raw is double d && d == n || raw is int i && i == n || raw is long l && l == n;
            return false;
        }

        private static string RawOf(DataRow row, string field) => row.TryGetRaw(field, out object v) ? Describe(v) : "<missing>";

        /// <summary>
        /// D-1·D-2·FIX-01~05: EnemyDef 행. 공식 20종은 승인 필드 집합·값과 정확히 같아야 한다 (모든 문맥, ID로 켠다).
        /// 공식 ID 공간(RD16-N*·RD16-L*)의 미등록 ID는 <paramref name="rejectUnregistered"/>일 때 거부한다 (staging 항상, 전체 카탈로그는 Official 수량 강제).
        /// 공식 행이 아닌 EnemyDef(보스·합성 행)에는 적 전용 새 필드와 도발·curseCardId를 둘 수 없다.
        /// </summary>
        internal static void ValidateEnemyRow(string id, DataRow row, bool rejectUnregistered, List<DataValidationError> errors)
        {
            if (row == null) return;
            if (OfficialEnemies.TryGetValue(id, out var spec))
            {
                foreach (var f in spec)
                {
                    if (row.TryGetRaw(f.Key, out object raw) && SameScalar(raw, f.Value)) continue;
                    errors.Add(new DataValidationError(SchemaTableNames.EnemyDef, id, f.Key, SchemaErrorKind.RuleInvariantViolation, RawOf(row, f.Key),
                        $"공식 일반·정예 적 '{id}'의 {f.Key}는 {Describe(f.Value)}여야 합니다 (RD-16 §5·§6, RD-18 §6.12)."));
                }
                foreach (string field in row.Columns.Where(c => c != "id" && !spec.ContainsKey(c)).OrderBy(c => c, StringComparer.Ordinal))
                {
                    string reason = field == "taunt"
                        ? "이 공식 적은 도발이 없습니다. 도발 Defensive는 RD16-N13·RD16-L1만 가집니다 (RD-16 §5·§6, RD-18 §6.12 D-2)."
                        : $"공식 일반·정예 적 '{id}'에 승인되지 않은 필드입니다 (RD-18 §6.12 D-1).";
                    errors.Add(new DataValidationError(SchemaTableNames.EnemyDef, id, field, SchemaErrorKind.ForbiddenField, RawOf(row, field), reason));
                }
                return;
            }
            if (rejectUnregistered && IsEnemyNamespace(id))
                errors.Add(new DataValidationError(SchemaTableNames.EnemyDef, id, "id", SchemaErrorKind.RuleInvariantViolation, id,
                    "공식 일반·정예 적 20종에 등록되지 않은 ID입니다 (RD-18 §6.12, RD-18 부록 §3)."));
            foreach (string field in EnemyOnlyFields.Concat(OfficialEnemyRowOnlyFields))
                if (row.ContainsColumn(field))
                    errors.Add(new DataValidationError(SchemaTableNames.EnemyDef, id, field, SchemaErrorKind.ForbiddenField, RawOf(row, field),
                        $"{field}는 공식 일반·정예 적(EnemyDef Normal·Elite 20종) 전용 필드입니다 (RD-18 §6.12 D-1·D-2)."));
        }

        /// <summary>D-1: 적 전용 새 필드는 EnemyDef 밖 모든 테이블에서 금지한다 (새 논리 테이블·다른 테이블 확장 없음).</summary>
        internal static void ValidateFieldPlacement(string table, string id, DataRow row, List<DataValidationError> errors)
        {
            if (row == null || table == SchemaTableNames.EnemyDef) return;
            foreach (string field in EnemyOnlyFields)
                if (row.ContainsColumn(field))
                    errors.Add(new DataValidationError(table, id, field, SchemaErrorKind.ForbiddenField, RawOf(row, field),
                        $"{field}는 공식 일반·정예 적(EnemyDef Normal·Elite 20종) 전용 필드입니다 (RD-18 §6.12 D-1)."));
        }

        /// <summary>
        /// D-1·D-3·FIX-06·07: EffectDef 행. 적 전용 어휘·floorEffectId는 승인된 적 효과만 쓴다.
        /// EFF.ENE.*는 공식 6종만 등록되며 승인 필드 집합·값과 정확히 같아야 한다 (모든 문맥, ID로 켠다).
        /// </summary>
        internal static void ValidateEnemyEffectContract(string id, DataRow row, List<DataValidationError> errors)
        {
            if (row == null) return;
            foreach (var (field, value, owners) in EnemyOnlyVocabulary)
                if (row.TryGetRaw(field, out object raw) && raw is string s && s == value && !owners.Contains(id))
                    errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, field, SchemaErrorKind.RuleInvariantViolation, value,
                        $"{field} {value}는 공식 일반·정예 적 효과 전용입니다 ({string.Join(", ", owners)}, RD-18 §6.12 D-1·D-3)."));
            if (row.ContainsColumn("floorEffectId") && id != L4Effect)
                errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "floorEffectId", SchemaErrorKind.ForbiddenField, RawOf(row, "floorEffectId"),
                    $"floorEffectId는 공식 적 효과 {L4Effect}만 가질 수 있습니다 (성전 압박 연결, RD-16 §11, RD-18 §6.12 D-3)."));
            if (!id.StartsWith(EffectPrefix, StringComparison.Ordinal)) return;
            if (!OfficialEffects.TryGetValue(id, out var spec))
            {
                errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "id", SchemaErrorKind.RuleInvariantViolation, id,
                    "공식 적 효과 6종에 등록되지 않은 ID입니다 (RD-18 §6.12)."));
                return;
            }
            foreach (var f in spec)
            {
                if (row.TryGetRaw(f.Key, out object raw) && SameScalar(raw, f.Value)) continue;
                errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, f.Key, SchemaErrorKind.RuleInvariantViolation, RawOf(row, f.Key),
                    $"공식 적 효과 '{id}'의 {f.Key}는 {Describe(f.Value)}여야 합니다 (RD-16 §6·§11, RD-18 §6.12)."));
            }
            foreach (string field in row.Columns.Where(c => c != "id" && !spec.ContainsKey(c)).OrderBy(c => c, StringComparer.Ordinal))
                errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, field, SchemaErrorKind.ForbiddenField, RawOf(row, field),
                    $"공식 적 효과 '{id}'에 승인되지 않은 필드입니다 (RD-18 §6.12)."));
        }

        /// <summary>D-1: 적 효과 EFF.ENE.*는 EnemyDef만 참조한다 (7개 효과 참조 테이블 중 EnemyDef 밖 전부 금지).</summary>
        internal static void ValidateEnemyEffectReferences(string table, string id, DataRow row, List<DataValidationError> errors)
        {
            if (row == null || table == SchemaTableNames.EnemyDef) return;
            var refs = new List<(string field, string effectId)>();
            if (row.TryGetRaw("effectId", out object single) && single is string s) refs.Add(("effectId", s));
            if (row.TryGetRaw("effectIds", out object rawList) && rawList is IReadOnlyList<object> list)
                for (int i = 0; i < list.Count; i++)
                    if (list[i] is string item) refs.Add(($"effectIds[{i}]", item));
            if (table == SchemaTableNames.BossPatternDef && row.TryGetRaw("phase2EffectId", out object p2Raw) && p2Raw is string p2s)
                refs.Add(("phase2EffectId", p2s));
            foreach (var (field, effectId) in refs)
                if (effectId.StartsWith(EffectPrefix, StringComparison.Ordinal))
                    errors.Add(new DataValidationError(table, id, field, SchemaErrorKind.RuleInvariantViolation, effectId,
                        $"적 효과 '{effectId}'는 EnemyDef만 참조할 수 있습니다 (RD-18 §6.12 D-1)."));
        }

        /// <summary>
        /// FIX-06: 공식 일반·정예 적 20종·적 효과 6종 전체 존재. 전체 카탈로그는 Official 문맥 + 수량 불변량 강제일 때,
        /// staging은 소유 도메인 enemies.xlsx가 적재됐을 때 호출한다 (행 삭제·ID 변조·수량 보존 우회 차단).
        /// </summary>
        internal static void ValidateOfficialPresence(ICollection<string> enemyIds, ICollection<string> effectIds, bool fullCatalog, List<DataValidationError> errors)
        {
            string where = fullCatalog ? "공식 전체 카탈로그" : $"적재된 적 도메인({EnemyDomain})";
            foreach (string id in OfficialEnemies.Keys)
                if (!enemyIds.Contains(id))
                    errors.Add(new DataValidationError(SchemaTableNames.EnemyDef, id, "id", SchemaErrorKind.MissingReference, id,
                        $"{where}에 공식 일반·정예 적 '{id}'가 없습니다 (RD-18 §6.12 FIX-06)."));
            foreach (string id in OfficialEffects.Keys)
                if (!effectIds.Contains(id))
                    errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "id", SchemaErrorKind.MissingReference, id,
                        $"{where}에 공식 적 효과 '{id}'가 없습니다 (RD-18 §6.12 FIX-06)."));
        }
    }
}
