using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>
    /// RD-18 §6.14 공식 전투 인카운터 EncounterDef 정적 데이터 계약 (IMP-041C, PM 확정 D-1 A·D-2a 수정 A·D-2b A·D-3 A).
    /// 전체 카탈로그 검증(<see cref="DataSchemaValidator"/>)과 staging 검증(<see cref="CatalogStagingValidator"/>)이 함께 쓴다.
    /// Python tools/check_catalog_staging.py의 encounter_row_errors·encounter_composition_errors와 같은 판정이다 (PM-05).
    /// <list type="bullet">
    /// <item>enemyIds = 명시적 초기 전장 배치, queueEnemyIds = 명시적 초기 대기열. 두 배열을 이어 붙여 앞 4기를 활성화하는 해석을 하지 않는다 (D-2a).</item>
    /// <item>Boss 유형은 enemyIds[0]이 보스 본체 1기이고 그 뒤가 시작 하수인(최대 4)이다. 본체는 하수인 칸·A+Q 10 계산에서 뺀다. 보스전 대기열은 금지한다 (D-1).</item>
    /// <item>combatSpawnLimit은 초기 활성+대기 등장 수, fieldConcurrentLimit은 초기 활성 등장 수만 센다 (D-3).</item>
    /// </list>
    /// 실제 전투 초기화·대기열 충원 시점·전투 중 소환/생성 제한 실행은 이 클래스의 범위가 아니다 (ENC-RT-A, ENEMY-RT, BOSS-RT).
    /// </summary>
    public static class EncounterDataSchema
    {
        internal const string EncounterDomain = "encounters.xlsx";
        /// <summary>구조 규칙 오류 사유의 공통 표식. 정확값 오류(<see cref="ExactTag"/>)와 구분한다 (PM-02).</summary>
        internal const string StructTag = "RD-04";
        /// <summary>공식 행 정확값·등록·존재 오류 사유의 공통 표식.</summary>
        internal const string ExactTag = "공식 인카운터";

        private static readonly string[] OfficialFields = { "id", "displayName", "kind", "floor", "enemyIds", "queueEnemyIds" };

        private sealed class Spec
        {
            public string DisplayName;
            public string Kind;
            public int Floor;
            public string[] EnemyIds;
            public string[] QueueEnemyIds;
        }

        private static string[] Ids(string csv) =>
            string.IsNullOrEmpty(csv) ? new string[0] : csv.Split(',').Select(x => "RD16-" + x.Trim()).ToArray();

        private static Spec S(string name, string kind, int floor, string active, string queue = "") =>
            new Spec { DisplayName = name, Kind = kind, Floor = floor, EnemyIds = Ids(active), QueueEnemyIds = Ids(queue) };

        /// <summary>RD-16 §5 = RD-18 부록 §4: 공식 전투 인카운터 25종. 표시명은 EXEC-01 확정 규칙("{층}층 일반 {번호}"·"{층}층 정예"·"{층}층 보스").</summary>
        private static readonly Dictionary<string, Spec> OfficialEncounters = new Dictionary<string, Spec>(StringComparer.Ordinal)
        {
            ["ENC.F1.N1"] = S("1층 일반 1", "Normal", 1, "N11"),
            ["ENC.F1.N2"] = S("1층 일반 2", "Normal", 1, "N12"),
            ["ENC.F1.N3"] = S("1층 일반 3", "Normal", 1, "N11,N11"),
            ["ENC.F1.E1"] = S("1층 정예", "Elite", 1, "L1,N13", "N11"),
            ["ENC.F1.B1"] = S("1층 보스", "Boss", 1, "B1,N13"),
            ["ENC.F2.N1"] = S("2층 일반 1", "Normal", 2, "N21"),
            ["ENC.F2.N2"] = S("2층 일반 2", "Normal", 2, "N21,N22"),
            ["ENC.F2.N3"] = S("2층 일반 3", "Normal", 2, "N23,N22", "N21,N21"),
            ["ENC.F2.E1"] = S("2층 정예", "Elite", 2, "L2,N21", "N22"),
            ["ENC.F2.B1"] = S("2층 보스", "Boss", 2, "B2,N21"),
            ["ENC.F3.N1"] = S("3층 일반 1", "Normal", 3, "N31,N33"),
            ["ENC.F3.N2"] = S("3층 일반 2", "Normal", 3, "N32,N31", "N33,N31"),
            ["ENC.F3.N3"] = S("3층 일반 3", "Normal", 3, "N33,N32", "N31,N31"),
            ["ENC.F3.E1"] = S("3층 정예", "Elite", 3, "L3,N32", "N31"),
            ["ENC.F3.B1"] = S("3층 보스", "Boss", 3, "B3,N31,N33"),
            ["ENC.F4.N1"] = S("4층 일반 1", "Normal", 4, "N42,N41"),
            ["ENC.F4.N2"] = S("4층 일반 2", "Normal", 4, "N43,N42", "N41,N42"),
            ["ENC.F4.N3"] = S("4층 일반 3", "Normal", 4, "N41,N43", "N42,N41"),
            ["ENC.F4.E1"] = S("4층 정예", "Elite", 4, "L4,N41", "N42"),
            ["ENC.F4.B1"] = S("4층 보스", "Boss", 4, "B4,N42,N43"),
            ["ENC.F5.N1"] = S("5층 일반 1", "Normal", 5, "N51,N53"),
            ["ENC.F5.N2"] = S("5층 일반 2", "Normal", 5, "N52,N51", "N53,N51"),
            ["ENC.F5.N3"] = S("5층 일반 3", "Normal", 5, "N53,N52", "N51,N53"),
            ["ENC.F5.E1"] = S("5층 정예", "Elite", 5, "L5,N51", "N53"),
            ["ENC.F5.B1"] = S("5층 보스", "Boss", 5, "B5,N51,N52"),
        };

        internal static IEnumerable<string> OfficialEncounterIds => OfficialEncounters.Keys;

        private static string Describe(object raw)
        {
            if (raw == null) return "null";
            if (raw is bool b) return b ? "true" : "false";
            if (raw is double d) return d.ToString(CultureInfo.InvariantCulture);
            if (raw is IReadOnlyList<object> list) return "[" + string.Join(", ", list.Select(Describe)) + "]";
            return raw.ToString();
        }

        private static string Seq(IEnumerable<string> ids) => "[" + string.Join(", ", ids) + "]";

        private static void Add(List<DataValidationError> errors, string id, string field, SchemaErrorKind kind, string actual, string reason) =>
            errors.Add(new DataValidationError(SchemaTableNames.EncounterDef, id, field, kind, actual, reason));

        // ---------- 자료형 (기존 전체 카탈로그 판정·문구와 같다, PM-08) ----------

        private static bool TryReadFloor(string id, DataRow row, List<DataValidationError> errors, out int floor)
        {
            floor = 0;
            if (!row.TryGetRaw("floor", out object raw) || raw == null)
            {
                Add(errors, id, "floor", SchemaErrorKind.MissingRequiredField, "null", "필수 정수 필드 'floor'가 누락되었습니다.");
                return false;
            }
            if (!(raw is double d) || double.IsNaN(d) || double.IsInfinity(d) || Math.Floor(d) != d || d < int.MinValue || d > int.MaxValue)
            {
                Add(errors, id, "floor", SchemaErrorKind.InvalidType, Describe(raw), "필드 'floor'는 정수여야 합니다 (문자열·소수·불리언 묵시적 변환 금지).");
                return false;
            }
            int parsed = (int)d;
            if (parsed < 1 || parsed > SchemaInvariants.FloorCount)
            {
                Add(errors, id, "floor", SchemaErrorKind.OutOfRange, parsed.ToString(CultureInfo.InvariantCulture),
                    $"필드 'floor' 값 {parsed}가 허용 범위 [1, {SchemaInvariants.FloorCount}] 밖입니다.");
                return false;
            }
            floor = parsed;
            return true;
        }

        private static bool TryReadIdArray(string id, DataRow row, string field, bool requireNonEmpty, List<DataValidationError> errors, out List<string> values)
        {
            values = new List<string>();
            if (!row.TryGetRaw(field, out object raw) || raw == null)
            {
                Add(errors, id, field, SchemaErrorKind.MissingRequiredField, "null", $"필수 배열 필드 '{field}'가 누락되었습니다.");
                return false;
            }
            if (!(raw is IReadOnlyList<object> list))
            {
                Add(errors, id, field, SchemaErrorKind.InvalidType, Describe(raw), $"필드 '{field}'는 배열이어야 합니다.");
                return false;
            }
            if (requireNonEmpty && list.Count == 0)
            {
                Add(errors, id, field, SchemaErrorKind.OutOfRange, "[]", $"배열 필드 '{field}'는 비어 있을 수 없습니다.");
                return false;
            }
            bool ok = true;
            for (int i = 0; i < list.Count; i++)
            {
                if (!(list[i] is string s))
                {
                    Add(errors, id, $"{field}[{i}]", SchemaErrorKind.InvalidType, Describe(list[i]), "배열 요소는 문자열이어야 합니다.");
                    ok = false;
                }
                else if (string.IsNullOrWhiteSpace(s))
                {
                    Add(errors, id, $"{field}[{i}]", SchemaErrorKind.EmptyId, s, "배열 요소 ID가 비어 있습니다.");
                    ok = false;
                }
                else
                {
                    values.Add(s);
                }
            }
            return ok;
        }

        private static bool TryReadLimit(DataRow enemy, string field, out int limit)
        {
            limit = 0;
            if (enemy == null || !enemy.TryGetRaw(field, out object raw) || !(raw is double d) || Math.Floor(d) != d || d < 1 || d > int.MaxValue) return false;
            limit = (int)d;
            return true;
        }

        /// <summary>
        /// EncounterDef 한 행: 자료형(floor·enemyIds·queueEnemyIds) → 구조(FIX-03) → 생성 제한(FIX-04) → 공식 정확값·등록(FIX-05).
        /// <paramref name="checkOfficial"/>이면 공식 25종 행의 정확값과 미등록 ID를 거부한다 (Official 문맥·staging; Legacy 문맥은 끈다, D-2b).
        /// 적 종류·제한 값이 필요한 교차 규칙은 <paramref name="enemyRowOf"/>가 대상 EnemyDef를 돌려줄 때만 판정한다 (미적재 도메인은 참조 3상태 계약 유지).
        /// 성공적으로 읽힌 enemyIds·queueEnemyIds는 참조 검사를 위해 돌려준다 (순서·중복 보존, PM-04).
        /// </summary>
        internal static void ValidateEncounterRow(
            string id, DataRow row, bool checkOfficial, Func<string, DataRow> enemyRowOf, List<DataValidationError> errors,
            out List<string> enemyIds, out List<string> queueIds)
        {
            enemyIds = null;
            queueIds = null;
            if (row == null) return;
            TryReadFloor(id, row, errors, out _);
            bool enemyOk = TryReadIdArray(id, row, "enemyIds", requireNonEmpty: true, errors, out var active);
            bool queueOk = true;
            var queue = new List<string>();
            if (row.ContainsColumn("queueEnemyIds"))
                queueOk = TryReadIdArray(id, row, "queueEnemyIds", requireNonEmpty: false, errors, out queue);
            if (enemyOk) enemyIds = active;
            if (row.ContainsColumn("queueEnemyIds") && queueOk) queueIds = queue; // 읽기 실패 배열은 참조 검사하지 않는다 (Python과 동일)

            if (enemyOk && queueOk)
                ValidateComposition(id, row.Str("kind"), active, queue, enemyRowOf ?? (_ => null), errors);
            if (checkOfficial)
                ValidateOfficialRow(id, row, errors);
        }

        /// <summary>FIX-03·FIX-04 (D-1·D-2a·D-3): 편성 구조와 생성 제한. 모든 문맥 공통이며 정확값 검사와 독립이다 (PM-02).</summary>
        private static void ValidateComposition(
            string id, string kind, List<string> active, List<string> queue, Func<string, DataRow> enemyRowOf, List<DataValidationError> errors)
        {
            bool bossFight = kind == "Boss";
            int slots = bossFight ? active.Count - 1 : active.Count;
            if (slots > SchemaInvariants.MaxSimultaneousSlots)
                Add(errors, id, "enemyIds", SchemaErrorKind.OutOfRange, active.Count.ToString(CultureInfo.InvariantCulture), bossFight
                    ? $"보스 시작 하수인은 하수인 칸 {SchemaInvariants.MaxSimultaneousSlots}을 초과할 수 없습니다 (보스 본체 제외, D-1, RD-04 RD04-B02, RD-18 §9)."
                    : $"초기 전장 적 수는 동시 상한 {SchemaInvariants.MaxSimultaneousSlots}을 초과할 수 없습니다 (RD-04 RD04-Q03, RD-18 §9).");
            if (bossFight && queue.Count > 0)
                Add(errors, id, "queueEnemyIds", SchemaErrorKind.RuleInvariantViolation, Seq(queue),
                    "보스전에는 적 대기열이 없습니다 (D-1, RD-04 RD04-Q01).");
            if (!bossFight && active.Count + queue.Count > SchemaInvariants.MaxFormationLength)
                Add(errors, id, "queueEnemyIds", SchemaErrorKind.OutOfRange, (active.Count + queue.Count).ToString(CultureInfo.InvariantCulture),
                    $"일반·정예 편성(초기 활성 + 대기)은 {SchemaInvariants.MaxFormationLength}기를 초과할 수 없습니다 (D-2a, RD-04 RD04-Q02·Q10).");

            // 적 종류 교차 규칙: 대상 EnemyDef가 적재된 원소만 판정한다.
            string KindOf(string enemyId) => enemyRowOf(enemyId)?.Str("kind");
            int knownElites = 0;
            bool allKnown = true;
            for (int i = 0; i < active.Count; i++)
            {
                string k = KindOf(active[i]);
                if (k == null) { allKnown = false; continue; }
                if (k == "Elite") knownElites++;
                if (bossFight)
                {
                    if (i == 0)
                    {
                        if (k != "Boss")
                            Add(errors, id, "enemyIds[0]", SchemaErrorKind.RuleInvariantViolation, active[0],
                                $"보스 전투의 enemyIds[0]은 보스 본체(Boss 종류 EnemyDef)여야 합니다 (실제: {k}, D-1, RD-04 RD04-B01).");
                    }
                    else if (k == "Boss")
                        Add(errors, id, $"enemyIds[{i}]", SchemaErrorKind.RuleInvariantViolation, active[i],
                            "보스 본체는 enemyIds[0]의 정확히 1기여야 합니다 (D-1, RD-04 RD04-I01).");
                    else if (k != "Normal")
                        Add(errors, id, $"enemyIds[{i}]", SchemaErrorKind.RuleInvariantViolation, active[i],
                            $"보스 시작 하수인은 일반 적이어야 합니다 (실제: {k}, RD-04 RD04-B02, RD-18 §9).");
                }
                else if (k == "Boss")
                    Add(errors, id, $"enemyIds[{i}]", SchemaErrorKind.RuleInvariantViolation, active[i],
                        "일반·정예 전투에는 보스를 둘 수 없습니다 (D-1, RD-04 RD04-B01).");
                else if (k == "Elite" && kind == "Normal")
                    Add(errors, id, $"enemyIds[{i}]", SchemaErrorKind.RuleInvariantViolation, active[i],
                        "일반 전투에는 정예 적을 둘 수 없습니다 (RD-04 §6, RD-16 §5).");
            }
            for (int i = 0; i < queue.Count; i++)
            {
                string k = KindOf(queue[i]);
                if (k == null) { allKnown = false; continue; }
                if (k == "Elite") knownElites++;
                if (k == "Boss")
                    Add(errors, id, $"queueEnemyIds[{i}]", SchemaErrorKind.RuleInvariantViolation, queue[i],
                        "적 대기열에는 보스를 둘 수 없습니다 (D-1, RD-04 RD04-Q01·RD04-B01).");
                else if (k == "Elite" && kind == "Normal")
                    Add(errors, id, $"queueEnemyIds[{i}]", SchemaErrorKind.RuleInvariantViolation, queue[i],
                        "일반 전투에는 정예 적을 둘 수 없습니다 (RD-04 §6, RD-16 §5).");
            }
            if (kind == "Elite" && allKnown && knownElites == 0)
                Add(errors, id, "enemyIds", SchemaErrorKind.RuleInvariantViolation, Seq(active),
                    "정예 전투에는 정예 적이 있어야 합니다 (RD-04 §6, RD-16 §5).");

            // D-3: combatSpawnLimit = 초기 활성 + 대기 등장 수, fieldConcurrentLimit = 초기 활성 등장 수 (대기열 제외). 초과 첫 원소 위치에 보고한다.
            var combatSeen = new Dictionary<string, int>(StringComparer.Ordinal);
            var fieldSeen = new Dictionary<string, int>(StringComparer.Ordinal);
            void Count(string field, int index, string enemyId, bool onField)
            {
                var enemy = enemyRowOf(enemyId);
                if (enemy == null) return;
                combatSeen[enemyId] = combatSeen.TryGetValue(enemyId, out int c) ? c + 1 : 1;
                if (TryReadLimit(enemy, "combatSpawnLimit", out int combatLimit) && combatSeen[enemyId] == combatLimit + 1)
                    Add(errors, id, $"{field}[{index}]", SchemaErrorKind.RuleInvariantViolation, enemyId,
                        $"'{enemyId}'의 combatSpawnLimit {combatLimit}을 초기 활성 + 대기 등장 수가 초과합니다 (D-3, RD-04 §6, RD-16 §5).");
                if (!onField) return;
                fieldSeen[enemyId] = fieldSeen.TryGetValue(enemyId, out int f) ? f + 1 : 1;
                if (TryReadLimit(enemy, "fieldConcurrentLimit", out int fieldLimit) && fieldSeen[enemyId] == fieldLimit + 1)
                    Add(errors, id, $"{field}[{index}]", SchemaErrorKind.RuleInvariantViolation, enemyId,
                        $"'{enemyId}'의 fieldConcurrentLimit {fieldLimit}을 초기 활성 전장 등장 수가 초과합니다 (대기열 제외, D-3, RD-04 §6, RD-16 §5).");
            }
            for (int i = 0; i < active.Count; i++) Count("enemyIds", i, active[i], onField: true);
            for (int i = 0; i < queue.Count; i++) Count("queueEnemyIds", i, queue[i], onField: false);
        }

        /// <summary>FIX-05 (D-2b): 공식 25종 행의 필드 집합·값 정확 일치(순서·중복 포함)와 미등록 ID 거부. queueEnemyIds 생략은 빈 대기열과 같다.</summary>
        private static void ValidateOfficialRow(string id, DataRow row, List<DataValidationError> errors)
        {
            if (!OfficialEncounters.TryGetValue(id, out var spec))
            {
                Add(errors, id, "id", SchemaErrorKind.RuleInvariantViolation, id,
                    $"{ExactTag} 25종에 등록되지 않은 ID입니다 (RD-16 §5, RD-18 부록 §4·§6.14).");
                return;
            }
            string Where(string field) => $"{ExactTag} '{id}'의 {field}";
            if (!(row.TryGetRaw("displayName", out object name) && name is string s && s == spec.DisplayName))
                Add(errors, id, "displayName", SchemaErrorKind.RuleInvariantViolation, Describe(name),
                    $"{Where("displayName")}은 '{spec.DisplayName}'여야 합니다 (RD-18 §6.14 표시명 규칙).");
            if (!(row.TryGetRaw("kind", out object kind) && kind is string k && k == spec.Kind))
                Add(errors, id, "kind", SchemaErrorKind.RuleInvariantViolation, Describe(kind),
                    $"{Where("kind")}는 {spec.Kind}여야 합니다 (RD-16 §5, RD-18 부록 §4).");
            if (!(row.TryGetRaw("floor", out object floor) && floor is double d && d == spec.Floor))
                Add(errors, id, "floor", SchemaErrorKind.RuleInvariantViolation, Describe(floor),
                    $"{Where("floor")}는 {spec.Floor}여야 합니다 (RD-16 §5, RD-18 부록 §4).");
            CheckArray(id, row, "enemyIds", spec.EnemyIds, allowOmitted: false, errors);
            CheckArray(id, row, "queueEnemyIds", spec.QueueEnemyIds, allowOmitted: spec.QueueEnemyIds.Length == 0, errors);
            foreach (string field in row.Columns.Where(c => !OfficialFields.Contains(c)).OrderBy(c => c, StringComparer.Ordinal))
                Add(errors, id, field, SchemaErrorKind.ForbiddenField, row.TryGetRaw(field, out object extra) ? Describe(extra) : "<missing>",
                    $"{ExactTag} '{id}'에 승인되지 않은 필드입니다 (RD-18 §6.14: id·displayName·kind·floor·enemyIds·queueEnemyIds).");
        }

        private static void CheckArray(string id, DataRow row, string field, string[] expected, bool allowOmitted, List<DataValidationError> errors)
        {
            if (!row.ContainsColumn(field))
            {
                if (!allowOmitted)
                    Add(errors, id, field, SchemaErrorKind.RuleInvariantViolation, "<missing>",
                        $"{ExactTag} '{id}'의 {field}는 {Seq(expected)}여야 합니다 (순서·중복 포함, RD-16 §5, RD-18 부록 §4).");
                return;
            }
            row.TryGetRaw(field, out object raw);
            bool same = raw is IReadOnlyList<object> list && list.Count == expected.Length
                && list.Select((v, i) => v is string str && str == expected[i]).All(x => x);
            if (!same)
                Add(errors, id, field, SchemaErrorKind.RuleInvariantViolation, Describe(raw),
                    $"{ExactTag} '{id}'의 {field}는 {Seq(expected)}여야 합니다 (순서·중복 포함, RD-16 §5, RD-18 부록 §4).");
        }

        /// <summary>
        /// FIX-05 (PM-07): 공식 인카운터 25종 전체 존재. 전체 카탈로그는 Official 문맥 + 수량 불변량 강제일 때,
        /// staging은 소유 도메인 encounters.xlsx가 적재됐을 때만 호출한다 (정확값 검사와 별도 조건).
        /// </summary>
        internal static void ValidateOfficialPresence(ICollection<string> encounterIds, bool fullCatalog, List<DataValidationError> errors)
        {
            string where = fullCatalog ? "공식 전체 카탈로그" : $"적재된 인카운터 도메인({EncounterDomain})";
            foreach (string id in OfficialEncounters.Keys)
                if (!encounterIds.Contains(id))
                    Add(errors, id, "id", SchemaErrorKind.MissingReference, id,
                        $"{where}에 {ExactTag} '{id}'가 없습니다 (RD-18 §6.14 FIX-05).");
        }
    }
}
