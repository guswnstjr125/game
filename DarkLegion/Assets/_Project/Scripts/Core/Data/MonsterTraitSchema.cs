using System;
using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>
    /// RD-18 §6.3 몬스터 특성 데이터 계약 (IMP-040A). staging 검증과 전체 카탈로그 검증이 함께 쓴다.
    /// Python tools/check_catalog_staging.py의 validate_monster_traits·monster_trait_sources와 같은 판정이다.
    /// 정적 표현만 다룬다. 트리거 실행·개체별 한도 카운터·비례 피해 실행은 이 클래스의 범위가 아니다.
    /// </summary>
    public static class MonsterTraitSchema
    {
        private static readonly Dictionary<string, string> MonsterDomainClasses = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["monsters-nec.xlsx"] = "CLASS.NEC", ["monsters-ele.xlsx"] = "CLASS.ELE",
            ["monsters-bea.xlsx"] = "CLASS.BEA", ["monsters-hol.xlsx"] = "CLASS.HOL",
            // IMP-040E FIX-03: 공용 몬스터 특성 EFF.MON.COM.*은 classId COM 아군 몬스터만 참조한다.
            ["monsters-common.xlsx"] = "COM",
        };

        /// <summary>몬스터 도메인 → 같은 클래스 카드 도메인 (미참조 효과 검사를 켜는 조건).</summary>
        public static readonly IReadOnlyDictionary<string, string> MonsterCardDomains = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["monsters-nec.xlsx"] = "cards-nec.xlsx", ["monsters-ele.xlsx"] = "cards-ele.xlsx",
            ["monsters-bea.xlsx"] = "cards-bea.xlsx", ["monsters-hol.xlsx"] = "cards-hol.xlsx",
            ["monsters-common.xlsx"] = "cards-common.xlsx",
        };

        private static readonly HashSet<string> ClassCardDomains = new HashSet<string>(StringComparer.Ordinal)
        {
            "cards-nec.xlsx", "cards-ele.xlsx", "cards-bea.xlsx", "cards-hol.xlsx",
        };

        private const string Sacrifice = "Sacrifice";

        public static bool IsMonsterDomain(string domain) => domain != null && MonsterCardDomains.ContainsKey(domain);

        private static string EffectOwner(string effectId) => CatalogStagingValidator.ResolveRowOwnerDomain(SchemaTableNames.EffectDef, effectId);

        private static string MonsterOwner(string monsterId) =>
            string.IsNullOrEmpty(monsterId) ? null : CatalogStagingValidator.ResolveRowOwnerDomain(SchemaTableNames.AllyMonsterDef, monsterId);

        internal static bool TryInt(object raw, out int value)
        {
            value = 0;
            if (!(raw is double d) || double.IsNaN(d) || double.IsInfinity(d) || Math.Floor(d) != d || d < int.MinValue || d > int.MaxValue)
                return false;
            value = (int)d;
            return true;
        }

        private static bool TryIntField(DataRow row, string field, out int value)
        {
            value = 0;
            return row.TryGetRaw(field, out object raw) && TryInt(raw, out value);
        }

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

        /// <summary>아군 몬스터 행의 직접 특성 참조 (effectIds 배열, 또는 비어 있지 않은 effectId).</summary>
        public static List<(string field, string id)> MonsterEffectFields(DataRow row)
        {
            var fields = new List<(string, string)>();
            if (row.TryGetRaw("effectIds", out object rawList) && rawList is IReadOnlyList<object> list)
            {
                for (int i = 0; i < list.Count; i++)
                    if (list[i] is string item) fields.Add(($"effectIds[{i}]", item));
            }
            else if (row.TryGetRaw("effectId", out object raw) && raw is string single && !string.IsNullOrWhiteSpace(single))
            {
                fields.Add(("effectId", single));
            }
            return fields;
        }

        private static bool LeadsWithSacrificeArray(DataRow row) =>
            row.TryGetRaw("effectIds", out object raw) && raw is IReadOnlyList<object> list && list.Count > 0 && list[0] is string first && first == Sacrifice;

        public static bool HasSacrificeRange(DataRow row) => TryIntField(row, "sacrificeMin", out _) && TryIntField(row, "sacrificeMax", out _);

        /// <summary>몬스터 카드의 희생 특성 (P-3 (2)): Sacrifice로 시작하고 범위가 있으며 같은 몬스터 도메인이 소유한 후속 효과.</summary>
        public static List<(string field, string id)> LinkedSacrificeTraits(DataRow card)
        {
            var linked = new List<(string, string)>();
            if (card.Str("kind") != "Monster" || !card.TryGetRaw("monsterId", out object rawMonster) || !(rawMonster is string monsterId))
                return linked;
            if (!LeadsWithSacrificeArray(card) || !HasSacrificeRange(card)) return linked;
            string owner = MonsterOwner(monsterId);
            if (owner == null) return linked;
            foreach (var (field, id) in CardEffectFields(card).Skip(1))
                if (!DataSchemaValidator.IsApprovedHandlerId(id) && EffectOwner(id) == owner) linked.Add((field, id));
            return linked;
        }

        /// <summary>
        /// 특성 보유 판정 (RD-18 §6.3 P-3). 몬스터 ID → (테이블, 행 ID, 필드, 효과 ID) 목록. 빈 목록은 특성 없음이다.
        /// 카드의 Sacrifice 존재만으로는 특성으로 보지 않는다.
        /// </summary>
        public static Dictionary<string, List<(string table, string ownerId, string field, string effectId)>> TraitSources(
            IReadOnlyDictionary<string, DataRow> cards, IReadOnlyDictionary<string, DataRow> monsters)
        {
            var sources = new Dictionary<string, List<(string, string, string, string)>>(StringComparer.Ordinal);
            foreach (var kv in monsters)
                sources[kv.Key] = MonsterEffectFields(kv.Value).Select(f => (SchemaTableNames.AllyMonsterDef, kv.Key, f.field, f.id)).ToList();
            foreach (var kv in cards)
            {
                if (!kv.Value.TryGetRaw("monsterId", out object raw) || !(raw is string monsterId) || !sources.TryGetValue(monsterId, out var found)) continue;
                found.AddRange(LinkedSacrificeTraits(kv.Value).Select(f => (SchemaTableNames.CardDef, kv.Key, f.field, f.id)));
            }
            return sources;
        }

        /// <summary>AllyMonsterDef effectIds 형식 (SCHEMA-01). 참조 검사를 할 (필드, 효과 ID)를 돌려준다.</summary>
        internal static List<(string field, string id)> ValidateMonsterEffectIdsShape(string id, DataRow row, List<DataValidationError> errors)
        {
            var valid = new List<(string, string)>();
            if (row.ContainsColumn("effectId") && row.ContainsColumn("effectIds"))
                errors.Add(new DataValidationError(SchemaTableNames.AllyMonsterDef, id, "effectIds", SchemaErrorKind.RuleInvariantViolation, "effectId+effectIds",
                    "effectId와 effectIds를 동시에 지정할 수 없습니다 (RD-18 §6.3)."));
            if (!row.ContainsColumn("effectIds")) return valid;
            row.TryGetRaw("effectIds", out object raw);
            if (!(raw is IReadOnlyList<object> list) || list.Count < 2)
            {
                errors.Add(new DataValidationError(SchemaTableNames.AllyMonsterDef, id, "effectIds", SchemaErrorKind.InvalidType, raw?.ToString() ?? "null",
                    "원소 2개 이상의 배열이어야 합니다. 특성 1개는 effectId를 씁니다 (RD-18 §6.3)."));
                return valid;
            }
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < list.Count; i++)
            {
                string field = $"effectIds[{i}]";
                if (!(list[i] is string item) || string.IsNullOrWhiteSpace(item))
                    errors.Add(new DataValidationError(SchemaTableNames.AllyMonsterDef, id, field, SchemaErrorKind.InvalidType, list[i]?.ToString() ?? "null", "비어 있지 않은 문자열이어야 합니다."));
                else if (DataSchemaValidator.IsApprovedHandlerId(item))
                    errors.Add(new DataValidationError(SchemaTableNames.AllyMonsterDef, id, field, SchemaErrorKind.UnsupportedContent, item, $"HandlerId '{item}'는 effectIds에 넣을 수 없습니다 (RD-18 §6.3)."));
                else if (!seen.Add(item))
                    errors.Add(new DataValidationError(SchemaTableNames.AllyMonsterDef, id, field, SchemaErrorKind.DuplicateId, item, $"중복 효과 '{item}'."));
                else
                    valid.Add((field, item));
            }
            return valid;
        }

        /// <summary>EffectDef amountPerSacrifice·entityCombatLimit 형식 (SCHEMA-04·03). 위치 규칙은 <see cref="Validate"/>.</summary>
        internal static void ValidateEffectFields(string id, DataRow row, List<DataValidationError> errors)
        {
            string kind = row.Str("kind");
            if (row.ContainsColumn("amountPerSacrifice"))
            {
                row.TryGetRaw("amountPerSacrifice", out object raw);
                if (!TryInt(raw, out int per) || per < 1)
                    errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "amountPerSacrifice", SchemaErrorKind.InvalidType, raw?.ToString() ?? "null", "1 이상 정수여야 합니다."));
                if (row.ContainsColumn("amount"))
                    errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "amountPerSacrifice", SchemaErrorKind.RuleInvariantViolation, "amount+amountPerSacrifice", "amount와 동시에 지정할 수 없습니다."));
                if (kind != "Damage")
                    errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "amountPerSacrifice", SchemaErrorKind.RuleInvariantViolation, kind ?? "", "Damage 효과만 가질 수 있습니다."));
            }
            if (row.ContainsColumn("entityCombatLimit"))
            {
                row.TryGetRaw("entityCombatLimit", out object raw);
                if (!TryInt(raw, out int limit) || limit < 1)
                    errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "entityCombatLimit", SchemaErrorKind.InvalidType, raw?.ToString() ?? "null", "1 이상 정수여야 합니다."));
                if (row.ContainsColumn("limitScope") && row.Str("limitScope") != "Round")
                    errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "limitScope", SchemaErrorKind.RuleInvariantViolation, row.Str("limitScope") ?? "",
                        "entityCombatLimit와 함께 쓰는 한도는 Round만 허용됩니다 (RD-18 §6.3)."));
                if (!(row.TryGetRaw("successRule", out object rule) && rule is string s && !string.IsNullOrWhiteSpace(s)))
                    errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "successRule", SchemaErrorKind.MissingRequiredField, "",
                        "entityCombatLimit에는 successRule이 필수입니다 (RD-18 §6.3)."));
            }
            ValidateOriginalCardCombatLimit(id, row, errors);
            if (kind == "ExtraAttack") ValidateExtraAttack(id, row, errors);
        }

        // ---------- RD-18 §5·§6.3 (IMP-040B 사용자 A안 승인): 원소·도발·추가 공격·원본 카드 전투 한도 ----------

        private static readonly string[] MonsterElements = { "Fire", "Water", "Wind", "Earth" };
        private const string EleMonsterPrefix = "RD15_M_ELE_";

        // FIX-01: RD-15 R3-C 일반 몬스터 15종의 고유 원소. 그 밖의 공식 ELE 몬스터(시작·TOP·융합 결과)는 원소가 없다.
        private static readonly Dictionary<string, string> OfficialEleElements = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["NM01"] = "Fire", ["NM02"] = "Wind", ["NM03"] = "Earth", ["NM04"] = "Earth", ["NM05"] = "Fire",
            ["NM06"] = "Water", ["NM07"] = "Wind", ["NM08"] = "Fire", ["NM09"] = "Fire", ["NM10"] = "Fire",
            ["NM11"] = "Fire", ["NM12"] = "Fire", ["NM13"] = "Fire", ["NM14"] = "Earth", ["NM15"] = "Wind",
        };

        // D2: 고유 방어형 도발 (RD-15 R3-C)
        private static readonly HashSet<string> OfficialEleTaunts = new HashSet<string>(StringComparer.Ordinal) { "NM14", "FS02", "FS05" };

        // FIX-06: 복수 특성 순서가 정해진 공식 몬스터
        private static readonly Dictionary<string, string[]> OfficialTraitLists = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["RD15_M_ELE_TP03"] = new[] { "EFF.MON.ELE.TP03.A", "EFF.MON.ELE.TP03.B" },
        };

        // D5: 공식 원본 카드 전투 한도, D3: 공식 추가 공격 (amount, limitCount)
        private static readonly Dictionary<string, int> OfficialOriginalCardLimits = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["EFF.MON.ELE.TP02.A"] = 3, ["EFF.MON.ELE.TP02.B"] = 3,
        };
        private static readonly Dictionary<string, (int amount, int limitCount)> OfficialExtraAttacks = new Dictionary<string, (int, int)>(StringComparer.Ordinal)
        {
            ["EFF.MON.ELE.FS03"] = (1, 1),
            // IMP-040C FIX-05: 공식 BEA ExtraAttack 3종 (RD-15 R3-D)
            ["EFF.MON.BEA.EV04"] = (1, 1), ["EFF.MON.BEA.TP03.B"] = (1, 1), ["EFF.MON.BEA.EV07.B"] = (1, 1),
        };

        private static readonly string[] ExtraAttackForbiddenFields = { "statusId", "tokenId", "amountPerSacrifice", "entityCombatLimit", "originalCardCombatLimit" };

        /// <summary>D3: 추가 공격은 자신의 직접 공격 피해로 적을 처치했을 때 라운드당 한도 안에서 자신에게 부여한다 (FIX-02).</summary>
        private static void ValidateExtraAttack(string id, DataRow row, List<DataValidationError> errors)
        {
            void Error(string field, string reason)
            {
                row.TryGetRaw(field, out object raw);
                errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, field, SchemaErrorKind.RuleInvariantViolation, raw?.ToString() ?? "", reason));
            }
            foreach (var (field, expected) in new[] { ("triggerEvent", "OnKill"), ("sourceFilter", "OwnDirectAttackDamage"), ("targetScope", "Self"),
                                                      ("limitScope", "Round"), ("successRule", "ExtraAttackGranted") })
                if (!(row.TryGetRaw(field, out object raw) && raw as string == expected))
                    Error(field, $"ExtraAttack은 {field} {expected}가 필요합니다 (RD-18 §6).");
            bool amountOk = TryIntField(row, "amount", out int amount) && amount >= 1;
            if (!amountOk) Error("amount", "ExtraAttack은 1 이상 정수 amount가 필요합니다.");
            bool countOk = TryIntField(row, "limitCount", out int count) && count >= 1;
            if (!countOk) Error("limitCount", "ExtraAttack은 1 이상 정수 limitCount가 필요합니다.");
            foreach (string field in ExtraAttackForbiddenFields.Where(row.ContainsColumn))
                Error(field, "ExtraAttack에는 허용되지 않는 필드입니다 (RD-18 §6).");
            if (OfficialExtraAttacks.TryGetValue(id, out var official))
            {
                if (amountOk && amount != official.amount) Error("amount", $"공식 수치 {official.amount}와 다릅니다 (RD-15 R3-C).");
                if (countOk && count != official.limitCount) Error("limitCount", $"공식 수치 {official.limitCount}와 다릅니다 (RD-15 R3-C).");
            }
        }

        /// <summary>D5: 원본 카드 인스턴스 기준 전투 한도. 1 이상 정수, successRule 필수, entityCombatLimit와 배타, limitScope는 생략 또는 Round.</summary>
        private static void ValidateOriginalCardCombatLimit(string id, DataRow row, List<DataValidationError> errors)
        {
            const string field = "originalCardCombatLimit";
            OfficialOriginalCardLimits.TryGetValue(id, out int officialLimit);
            if (!row.ContainsColumn(field))
            {
                if (officialLimit > 0)
                    errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, field, SchemaErrorKind.MissingRequiredField, "",
                        $"공식 원본 카드 전투 한도 {officialLimit}가 필요합니다 (RD-15 R3-C)."));
                return;
            }
            row.TryGetRaw(field, out object raw);
            if (!TryInt(raw, out int limit) || limit < 1)
                errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, field, SchemaErrorKind.InvalidType, raw?.ToString() ?? "null", "1 이상 정수여야 합니다."));
            else if (officialLimit > 0 && limit != officialLimit)
                errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, field, SchemaErrorKind.RuleInvariantViolation, limit.ToString(),
                    $"공식 수치 {officialLimit}와 다릅니다 (RD-15 R3-C)."));
            if (row.ContainsColumn("entityCombatLimit"))
                errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, field, SchemaErrorKind.RuleInvariantViolation, "entityCombatLimit",
                    "entityCombatLimit와 함께 지정할 수 없습니다 (RD-18 §6.3)."));
            if (row.ContainsColumn("limitScope") && row.Str("limitScope") != "Round")
                errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "limitScope", SchemaErrorKind.RuleInvariantViolation, row.Str("limitScope") ?? "",
                    "originalCardCombatLimit와 함께 쓰는 한도는 Round만 허용됩니다 (RD-18 §6.3)."));
            if (!(row.TryGetRaw("successRule", out object rule) && rule is string s && !string.IsNullOrWhiteSpace(s)))
                errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "successRule", SchemaErrorKind.MissingRequiredField, "",
                    "originalCardCombatLimit에는 successRule이 필수입니다 (RD-18 §6.3)."));
        }

        /// <summary>
        /// D1 element·D2 taunt·FIX-06 (RD-18 §5): 원소는 ELE 일반 몬스터만, 도발은 Defensive만. 공식 ELE 몬스터는 RD-15 R3-C 값과 정확히 같아야 한다.
        /// staging과 전체 카탈로그가 같은 판정을 쓴다.
        /// </summary>
        internal static void ValidateMonsterAttributes(string id, DataRow row, List<DataValidationError> errors)
        {
            void Error(string field, SchemaErrorKind kind, string reason)
            {
                row.TryGetRaw(field, out object raw);
                errors.Add(new DataValidationError(SchemaTableNames.AllyMonsterDef, id, field, kind, raw?.ToString() ?? "", reason));
            }
            bool official = id.StartsWith(EleMonsterPrefix, StringComparison.Ordinal);
            string code = official ? id.Substring(EleMonsterPrefix.Length) : null;
            if (row.TryGetRaw("element", out object element))
            {
                if (!(element is string e) || !MonsterElements.Contains(e))
                    Error("element", SchemaErrorKind.InvalidEnum, "element는 Fire/Water/Wind/Earth 중 하나여야 합니다 (생략 = 원소 없음).");
                else if (official && (!OfficialEleElements.TryGetValue(code, out string expected) || expected != e))
                    Error("element", SchemaErrorKind.RuleInvariantViolation,
                        expected == null ? "이 공식 ELE 몬스터는 원소가 없습니다 (RD-15 R3-C)." : $"공식 원소는 {expected}입니다 (RD-15 R3-C).");
                if (row.Str("classId") != "CLASS.ELE" || row.Str("kind") != "Normal")
                    Error("element", SchemaErrorKind.RuleInvariantViolation, "element는 CLASS.ELE 일반(Normal) 몬스터만 가질 수 있습니다 (RD-18 §5).");
            }
            else if (official && OfficialEleElements.TryGetValue(code, out string required))
                Error("element", SchemaErrorKind.MissingRequiredField, $"공식 원소 {required}가 필요합니다 (RD-15 R3-C).");

            if (row.TryGetRaw("taunt", out object taunt))
            {
                if (!(taunt is string t) || t != "Defensive")
                    Error("taunt", SchemaErrorKind.InvalidEnum, "taunt는 Defensive만 허용됩니다 (생략 = 도발 없음).");
                else if (official && !OfficialEleTaunts.Contains(code))
                    Error("taunt", SchemaErrorKind.RuleInvariantViolation, "이 공식 ELE 몬스터는 도발이 없습니다 (RD-15 R3-C).");
            }
            else if (official && OfficialEleTaunts.Contains(code))
                Error("taunt", SchemaErrorKind.MissingRequiredField, "공식 방어형 도발 Defensive가 필요합니다 (RD-15 R3-C).");

            if (OfficialTraitLists.TryGetValue(id, out string[] traits) &&
                !(row.TryGetRaw("effectIds", out object rawList) && rawList is IReadOnlyList<object> list && list.Select(v => v as string).SequenceEqual(traits)))
                Error("effectIds", SchemaErrorKind.RuleInvariantViolation, $"공식 특성 목록은 [{string.Join(", ", traits)}]입니다 (FIX-06).");

            // IMP-040C FIX-05·D-2: 공식 BEA 몬스터 26종의 종류·도발·특성 목록 (RD-15 R3-A·R3-D)
            if (id.StartsWith(BeaMonsterPrefix, StringComparison.Ordinal) &&
                OfficialBeaMonsters.TryGetValue(id.Substring(BeaMonsterPrefix.Length), out var bea))
            {
                string beaCode = id.Substring(BeaMonsterPrefix.Length);
                if (row.Str("kind") != bea.kind)
                    Error("kind", SchemaErrorKind.RuleInvariantViolation, $"공식 종류는 {bea.kind}입니다 (RD-15 R3-D, RD-18 §6.7 D-2).");
                bool hasTaunt = row.ContainsColumn("taunt");
                if (hasTaunt && !OfficialBeaTaunts.Contains(beaCode))
                    Error("taunt", SchemaErrorKind.RuleInvariantViolation, "이 공식 BEA 몬스터는 도발이 없습니다 (RD-15 R3-D).");
                else if (!hasTaunt && OfficialBeaTaunts.Contains(beaCode))
                    Error("taunt", SchemaErrorKind.MissingRequiredField, "공식 방어형 도발 Defensive가 필요합니다 (RD-15 R3-D).");
                string expected = $"[{string.Join(", ", bea.traits)}]";
                if (bea.traits.Length == 0)
                {
                    foreach (string field in new[] { "effectId", "effectIds" }.Where(row.ContainsColumn))
                        Error(field, SchemaErrorKind.RuleInvariantViolation, "특성 없는 공식 BEA 몬스터는 효과를 참조할 수 없습니다 (RD-18 §6.7 FIX-05).");
                }
                else if (bea.traits.Length == 1)
                {
                    if (row.ContainsColumn("effectIds"))
                        Error("effectIds", SchemaErrorKind.RuleInvariantViolation, $"공식 특성은 effectId {bea.traits[0]} 하나입니다 (RD-18 §6.7 FIX-05).");
                    if (!(row.TryGetRaw("effectId", out object single) && single as string == bea.traits[0]))
                        Error("effectId", SchemaErrorKind.RuleInvariantViolation, $"공식 특성은 {bea.traits[0]}입니다 (RD-18 §6.7 FIX-05).");
                }
                else
                {
                    if (row.ContainsColumn("effectId"))
                        Error("effectId", SchemaErrorKind.RuleInvariantViolation, $"공식 특성 목록은 effectIds {expected}입니다 (RD-18 §6.7 FIX-05).");
                    if (!(row.TryGetRaw("effectIds", out object rawBea) && rawBea is IReadOnlyList<object> beaList &&
                          beaList.Select(v => v as string).SequenceEqual(bea.traits)))
                        Error("effectIds", SchemaErrorKind.RuleInvariantViolation, $"공식 특성 목록은 {expected}입니다 (ATK 증가 → 추가 공격 순서, RD-18 §6.7 FIX-05).");
                }
            }

            // IMP-040D FIX-01: 공식 HOL 몬스터 19종의 이름·종류·클래스·HP/ATK/DEF·도발·특성 목록·허용 필드 고정 (RD-15 R3-A·R3-E, RD-21 PACKAGE-02)
            if (id.StartsWith(HolMonsterPrefix, StringComparison.Ordinal))
            {
                string holCode = id.Substring(HolMonsterPrefix.Length);
                if (!OfficialHolMonsters.TryGetValue(holCode, out var hol))
                {
                    Error("id", SchemaErrorKind.RuleInvariantViolation, "공식 HOL 몬스터 19종에 등록되지 않은 ID입니다 (RD-18 §6.9 FIX-01).");
                }
                else
                {
                    if (row.Str("displayName") != hol.name)
                        Error("displayName", SchemaErrorKind.RuleInvariantViolation, $"공식 HOL 몬스터 '{id}'의 displayName은 '{hol.name}'여야 합니다 (RD-18 §6.9 FIX-01).");
                    if (row.Str("kind") != "Normal")
                        Error("kind", SchemaErrorKind.RuleInvariantViolation, $"공식 HOL 몬스터 '{id}'의 kind는 Normal이어야 합니다 (RD-18 §6.9 FIX-01).");
                    if (row.Str("classId") != "CLASS.HOL")
                        Error("classId", SchemaErrorKind.RuleInvariantViolation, $"공식 HOL 몬스터 '{id}'의 classId는 CLASS.HOL이어야 합니다 (RD-18 §6.9 FIX-01).");
                    if (!TryIntField(row, "hp", out int hp) || hp != hol.hp)
                        Error("hp", SchemaErrorKind.RuleInvariantViolation, $"공식 HOL 몬스터 '{id}'의 hp는 {hol.hp}여야 합니다 (RD-15 R3-E·RD-21 PACKAGE-02, FIX-01).");
                    if (!TryIntField(row, "atk", out int atk) || atk != hol.atk)
                        Error("atk", SchemaErrorKind.RuleInvariantViolation, $"공식 HOL 몬스터 '{id}'의 atk는 {hol.atk}여야 합니다 (RD-15 R3-E, FIX-01).");
                    if (!TryIntField(row, "def", out int def) || def != hol.def)
                        Error("def", SchemaErrorKind.RuleInvariantViolation, $"공식 HOL 몬스터 '{id}'의 def는 {hol.def}여야 합니다 (RD-15 R3-E, FIX-01).");
                    bool hasTaunt = row.ContainsColumn("taunt");
                    if (hasTaunt && !hol.taunt)
                        Error("taunt", SchemaErrorKind.RuleInvariantViolation, "이 공식 HOL 몬스터는 도발이 없습니다 (RD-15 R3-E, FIX-01).");
                    else if (!hasTaunt && hol.taunt)
                        Error("taunt", SchemaErrorKind.MissingRequiredField, "공식 방어형 도발 Defensive가 필요합니다 (RD-15 R3-E, FIX-01).");
                    var allowed = new HashSet<string>(StringComparer.Ordinal) { "id", "displayName", "kind", "classId", "hp", "atk", "def" };
                    if (hol.taunt) allowed.Add("taunt");
                    if (hol.traits.Length == 0)
                    {
                        foreach (string field in new[] { "effectId", "effectIds" }.Where(row.ContainsColumn))
                            Error(field, SchemaErrorKind.RuleInvariantViolation, "특성 없는 공식 HOL 몬스터는 효과를 참조할 수 없습니다 (RD-18 §6.9 FIX-01).");
                    }
                    else if (hol.traits.Length == 1)
                    {
                        allowed.Add("effectId");
                        if (row.ContainsColumn("effectIds"))
                            Error("effectIds", SchemaErrorKind.RuleInvariantViolation, $"공식 특성은 effectId {hol.traits[0]} 하나입니다 (RD-18 §6.9 FIX-01).");
                        if (!(row.TryGetRaw("effectId", out object single) && single as string == hol.traits[0]))
                            Error("effectId", SchemaErrorKind.RuleInvariantViolation, $"공식 특성은 {hol.traits[0]}입니다 (RD-18 §6.9 FIX-01).");
                    }
                    else
                    {
                        allowed.Add("effectIds");
                        string expectedHol = $"[{string.Join(", ", hol.traits)}]";
                        if (row.ContainsColumn("effectId"))
                            Error("effectId", SchemaErrorKind.RuleInvariantViolation, $"공식 특성 목록은 effectIds {expectedHol}입니다 (RD-18 §6.9 FIX-01).");
                        if (!(row.TryGetRaw("effectIds", out object rawHol) && rawHol is IReadOnlyList<object> holList &&
                              holList.Select(v => v as string).SequenceEqual(hol.traits)))
                            Error("effectIds", SchemaErrorKind.RuleInvariantViolation, $"공식 특성 목록은 {expectedHol}입니다 (RD-18 §6.9 FIX-01).");
                    }
                    foreach (string extra in row.Columns.Except(allowed).OrderBy(c => c, StringComparer.Ordinal))
                        if (extra != "taunt" && extra != "effectId" && extra != "effectIds")
                            Error(extra, SchemaErrorKind.ForbiddenField, $"공식 HOL 몬스터 '{id}'에 승인되지 않은 필드입니다 (RD-18 §6.9 FIX-01).");
                }
            }

            // IMP-040E FIX-01: 공식 공용 몬스터 7종의 이름·종류·클래스·HP/ATK/DEF·도발·특성·허용 필드 고정 (RD-15 R4-A, RD-18 §6.11)
            ValidateCommonMonsterAttributes(id, row, errors);
        }

        // ---------- RD-18 §6.11 (IMP-040E 사용자 A안 승인 D-1~D-3, FIX-01~08): 공용 몬스터 7종·특성 4종 ----------

        private const string CommonMonsterPrefix = "RD15_M_G";
        private const string CommonMonsterEffectPrefix = "EFF.MON.COM.";

        /// <summary>FIX-01: 공식 공용 몬스터 7종 (RD-15 R4-A, RD-18 부록 §2). 키는 G 번호다.</summary>
        internal static readonly IReadOnlyDictionary<string, (string name, int hp, int atk, int def, bool taunt, string[] traits)> OfficialCommonMonsters =
            new Dictionary<string, (string, int, int, int, bool, string[])>(StringComparer.Ordinal)
            {
                ["G10"] = ("예비 교대병", 5, 2, 0, false, new[] { CommonMonsterEffectPrefix + "G10" }),
                ["G11"] = ("쇠뇌 지원병", 7, 4, 0, false, new[] { CommonMonsterEffectPrefix + "G11" }),
                ["G09"] = ("전선 방벽병", 8, 2, 2, true, Array.Empty<string>()),
                ["G25"] = ("중열 보병", 8, 3, 1, false, Array.Empty<string>()),
                ["G26"] = ("전열 호위병", 8, 2, 1, false, new[] { CommonMonsterEffectPrefix + "G26" }),
                ["G12"] = ("포대 운반병", 12, 3, 1, false, new[] { CommonMonsterEffectPrefix + "G12" }),
                ["G01"] = ("중갑 수비병", 14, 2, 2, false, Array.Empty<string>()),
            };

        /// <summary>FIX-02·D-1~D-3: 공식 공용 몬스터 특성 4종의 루트 필드 집합과 값 (id 제외, displayName 포함).</summary>
        internal static readonly IReadOnlyDictionary<string, Dictionary<string, object>> OfficialCommonMonsterEffects = BuildOfficialCommonMonsterEffects();

        /// <summary>D-2·D-3: 공용 몬스터 특성 전용 대상 범위와 그 범위를 쓸 수 있는 공식 효과.</summary>
        private static readonly Dictionary<string, string[]> CommonOnlyTargetScopes = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["EarliestOtherLivingAlly"] = new[] { CommonMonsterEffectPrefix + "G10", CommonMonsterEffectPrefix + "G26" },
            ["EarliestLivingEnemyMonster"] = new[] { CommonMonsterEffectPrefix + "G11" },
        };

        private static Dictionary<string, Dictionary<string, object>> BuildOfficialCommonMonsterEffects()
        {
            Dictionary<string, object> Spec(params (string field, object value)[] pairs)
            {
                var d = new Dictionary<string, object>(StringComparer.Ordinal);
                foreach (var (field, value) in pairs) d[field] = value;
                return d;
            }
            return new Dictionary<string, Dictionary<string, object>>(StringComparer.Ordinal)
            {
                [CommonMonsterEffectPrefix + "G10"] = Spec(("displayName", "예비 교대병 · 소환 시 가장 이른 다른 아군 Shield"), ("kind", "Shield"),
                    ("applicationMode", "Grant"), ("amount", 1), ("triggerEvent", "OnSummon"),
                    ("targetScope", "EarliestOtherLivingAlly"), ("sourceFilter", "ShieldAbsorbAndExpire")),
                [CommonMonsterEffectPrefix + "G11"] = Spec(("displayName", "쇠뇌 지원병 · 소환 시 가장 이른 적 몬스터 피해"), ("kind", "Damage"),
                    ("applicationMode", "Grant"), ("amount", 2), ("triggerEvent", "OnSummon"),
                    ("targetScope", "EarliestLivingEnemyMonster"), ("sourceFilter", "SkillDamageFormula")),
                [CommonMonsterEffectPrefix + "G26"] = Spec(("displayName", "전열 호위병 · 턴 시작 가장 이른 다른 아군 Shield"), ("kind", "Shield"),
                    ("applicationMode", "Grant"), ("amount", 2), ("triggerEvent", "PlayerTurnStart"),
                    ("targetScope", "EarliestOtherLivingAlly"), ("sourceFilter", "ShieldAbsorbAndExpire"),
                    ("originalCardCombatLimit", 2), ("successRule", "ActualShieldGainAtLeastOne")),
                [CommonMonsterEffectPrefix + "G12"] = Spec(("displayName", "포대 운반병 · 소환 시 적 몬스터 전체 피해"), ("kind", "Damage"),
                    ("applicationMode", "Grant"), ("amount", 2), ("triggerEvent", "OnSummon"),
                    ("targetScope", "AllEnemyMonsters"), ("sourceFilter", "SkillDamageFormula")),
            };
        }

        /// <summary>
        /// FIX-01 (RD-18 §6.11): 공식 공용 몬스터 7종 고정. ID 자체로 계약을 켠다 (데이터 존재·검증 문맥으로 추론하지 않는다).
        /// classId COM 아군 몬스터는 공식 7종뿐이다. staging과 전체 카탈로그가 같은 판정을 쓴다.
        /// </summary>
        private static void ValidateCommonMonsterAttributes(string id, DataRow row, List<DataValidationError> errors)
        {
            void Error(string field, SchemaErrorKind kind, string reason)
            {
                row.TryGetRaw(field, out object raw);
                errors.Add(new DataValidationError(SchemaTableNames.AllyMonsterDef, id, field, kind, raw?.ToString() ?? "", reason));
            }
            if (!id.StartsWith(CommonMonsterPrefix, StringComparison.Ordinal))
            {
                if (row.Str("classId") == "COM")
                    Error("classId", SchemaErrorKind.RuleInvariantViolation, "classId COM 아군 몬스터는 공식 공용 몬스터 7종(RD15_M_G*)뿐입니다 (RD-18 §6.11 FIX-01).");
                return;
            }
            string code = id.Substring(CommonMonsterPrefix.Length - 1);
            if (!OfficialCommonMonsters.TryGetValue(code, out var com))
            {
                Error("id", SchemaErrorKind.RuleInvariantViolation, "공식 공용 몬스터 7종에 등록되지 않은 ID입니다 (RD-18 §6.11 FIX-01).");
                return;
            }
            if (row.Str("displayName") != com.name)
                Error("displayName", SchemaErrorKind.RuleInvariantViolation, $"공식 공용 몬스터 '{id}'의 displayName은 '{com.name}'여야 합니다 (RD-18 §6.11 FIX-01).");
            if (row.Str("kind") != "Normal")
                Error("kind", SchemaErrorKind.RuleInvariantViolation, $"공식 공용 몬스터 '{id}'의 kind는 Normal이어야 합니다 (RD-18 §6.11 FIX-01).");
            if (row.Str("classId") != "COM")
                Error("classId", SchemaErrorKind.RuleInvariantViolation, $"공식 공용 몬스터 '{id}'의 classId는 COM이어야 합니다 (RD-18 §6.11 FIX-01).");
            foreach (var (stat, expected) in new[] { ("hp", com.hp), ("atk", com.atk), ("def", com.def) })
                if (!row.TryGetRaw(stat, out object rawStat) || !SameScalar(rawStat, expected))
                    Error(stat, SchemaErrorKind.RuleInvariantViolation, $"공식 공용 몬스터 '{id}'의 {stat}는 {expected}여야 합니다 (RD-15 R4-A, RD-18 §6.11 FIX-01).");
            bool hasTaunt = row.ContainsColumn("taunt");
            if (hasTaunt && !com.taunt)
                Error("taunt", SchemaErrorKind.RuleInvariantViolation, "이 공식 공용 몬스터는 도발이 없습니다 (RD-15 R4-A, RD-18 §6.11 FIX-01).");
            else if (!hasTaunt && com.taunt)
                Error("taunt", SchemaErrorKind.MissingRequiredField, "공식 방어형 도발 Defensive가 필요합니다 (RD-15 R4-A, RD-18 §6.11 FIX-01).");
            var allowed = new HashSet<string>(StringComparer.Ordinal) { "id", "displayName", "kind", "classId", "hp", "atk", "def" };
            if (com.taunt) allowed.Add("taunt");
            if (row.ContainsColumn("effectIds"))
                Error("effectIds", SchemaErrorKind.RuleInvariantViolation, "공식 공용 몬스터는 effectIds를 쓰지 않습니다 (특성 최대 1개, RD-18 §6.11 FIX-01).");
            if (com.traits.Length == 0)
            {
                if (row.ContainsColumn("effectId"))
                    Error("effectId", SchemaErrorKind.RuleInvariantViolation, "특성 없는 공식 공용 몬스터는 효과를 참조할 수 없습니다 (RD-18 §6.11 FIX-01).");
            }
            else
            {
                allowed.Add("effectId");
                if (!(row.TryGetRaw("effectId", out object single) && single as string == com.traits[0]))
                    Error("effectId", SchemaErrorKind.RuleInvariantViolation, $"공식 특성은 {com.traits[0]}입니다 (RD-18 §6.11 FIX-01).");
            }
            foreach (string extra in row.Columns.Except(allowed).OrderBy(c => c, StringComparer.Ordinal))
                if (extra != "taunt" && extra != "effectId" && extra != "effectIds")
                    Error(extra, SchemaErrorKind.ForbiddenField, $"공식 공용 몬스터 '{id}'에 승인되지 않은 필드입니다 (RD-18 §6.11 FIX-01).");
        }

        /// <summary>
        /// FIX-02·D-1~D-3 (RD-18 §6.11): 공식 공용 몬스터 특성 4종 고정, 미등록 EFF.MON.COM.* 거부, 공용 전용 대상 범위 차용 금지.
        /// staging과 전체 카탈로그가 같은 판정을 쓴다.
        /// </summary>
        internal static void ValidateCommonMonsterEffectContract(string id, DataRow row, List<DataValidationError> errors)
        {
            if (row == null) return;
            void Error(string field, SchemaErrorKind kind, string reason)
            {
                row.TryGetRaw(field, out object raw);
                errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, field, kind, raw == null ? "" : Describe(raw), reason));
            }
            if (row.TryGetRaw("targetScope", out object rawScope) && rawScope is string scope &&
                CommonOnlyTargetScopes.TryGetValue(scope, out string[] owners) && !owners.Contains(id))
                Error("targetScope", SchemaErrorKind.RuleInvariantViolation,
                    $"대상 범위 {scope}는 공식 공용 몬스터 특성 전용입니다 ({string.Join(", ", owners)}, RD-18 §6.11 D-2·D-3).");
            if (!OfficialCommonMonsterEffects.TryGetValue(id, out var spec))
            {
                if (id.StartsWith(CommonMonsterEffectPrefix, StringComparison.Ordinal))
                    Error("id", SchemaErrorKind.RuleInvariantViolation, "공식 공용 몬스터 특성 4종에 등록되지 않은 ID입니다 (RD-18 §6.11 FIX-02).");
                return;
            }
            foreach (var kv in spec)
            {
                string reason = $"공식 공용 몬스터 특성 '{id}'의 {kv.Key}는 {Describe(kv.Value)}여야 합니다 (RD-15 R4-A, RD-18 §6.11 FIX-02).";
                if (!row.TryGetRaw(kv.Key, out object raw))
                    Error(kv.Key, SchemaErrorKind.MissingRequiredField, reason);
                else if (!SameScalar(raw, kv.Value))
                    Error(kv.Key, SchemaErrorKind.RuleInvariantViolation, reason);
            }
            foreach (string field in row.Columns.Where(c => c != "id" && !spec.ContainsKey(c)).OrderBy(c => c, StringComparer.Ordinal))
                Error(field, SchemaErrorKind.ForbiddenField, $"공식 공용 몬스터 특성 '{id}'에 승인되지 않은 필드입니다 (RD-18 §6.11 FIX-02).");
        }

        /// <summary>
        /// FIX-06 (RD-18 §6.11): 공식 전체 카탈로그(Official 문맥·수량 불변량 강제)는 공용 몬스터 7종과 특성 4종을 모두 포함해야 한다.
        /// 호출자가 정한 검증 문맥으로만 켠다. 데이터 존재 여부로 추론하지 않는다.
        /// </summary>
        internal static void ValidateOfficialCommonMonsterPresence(
            IReadOnlyDictionary<string, DataRow> monsters, IReadOnlyDictionary<string, DataRow> effects, List<DataValidationError> errors)
        {
            foreach (string code in OfficialCommonMonsters.Keys)
            {
                string monsterId = "RD15_M_" + code;
                if (!monsters.ContainsKey(monsterId))
                    errors.Add(new DataValidationError(SchemaTableNames.AllyMonsterDef, monsterId, "id", SchemaErrorKind.MissingReference, monsterId,
                        $"공식 전체 카탈로그에 공식 공용 몬스터 '{monsterId}'가 없습니다 (RD-18 §6.11 FIX-06)."));
            }
            foreach (string effectId in OfficialCommonMonsterEffects.Keys)
                if (!effects.ContainsKey(effectId))
                    errors.Add(new DataValidationError(SchemaTableNames.EffectDef, effectId, "id", SchemaErrorKind.MissingReference, effectId,
                        $"공식 전체 카탈로그에 공식 공용 몬스터 특성 '{effectId}'가 없습니다 (RD-18 §6.11 FIX-06)."));
        }

        /// <summary>F14·F15·F18·F21·ExtraAttack·originalCardCombatLimit·limitShareKey: 같은 클래스 몬스터 도메인의 AllyMonsterDef만 참조하는 몬스터 특성 전용 효과 (FIX-05).</summary>
        internal static bool IsMonsterOnlyEffect(DataRow row) =>
            row != null && (row.Str("kind") == "ExtraAttack" || row.ContainsColumn("originalCardCombatLimit") || row.ContainsColumn("limitShareKey") ||
                            CompositeEffectSchema.IsMonsterOnlyComposite(row));

        // ---------- RD-18 §6.9 (IMP-040D 사용자 A안 승인 D-1~D-3, FIX-01~07): HOL 몬스터·효과·부활 이벤트 트리거 ----------

        private const string HolMonsterPrefix = "RD15_M_HOL_";
        private const string HolEffectPrefix = "EFF.MON.HOL.";
        private const string HolMonsterDomain = "monsters-hol.xlsx";
        private const string ValkyrieMonsterId = "RD15_M_HOL_TP01";
        private const string ValkyrieBundleEffectId = "EFF.MON.HOL.TP01.B";

        /// <summary>RD-08 R06·§4.3 G2 (IMP-040D D-3): 부활 이벤트 수신 트리거 3종 (ClassAbility.Revive 실행과 구분, CLASS.HOL 소유 몬스터 전용).</summary>
        private static readonly HashSet<string> ReviveTriggerEvents = new HashSet<string>(StringComparer.Ordinal)
        {
            "OnSelfRevived", "OtherAllyRevived", "OnSummonOrSelfRevived",
        };

        internal static bool IsReviveTriggerEffect(DataRow row) =>
            row != null && row.TryGetRaw("triggerEvent", out object raw) && raw is string trig && ReviveTriggerEvents.Contains(trig);

        // FIX-01: 공식 HOL 몬스터 19종 (RD-15 R3-A·R3-E, RD-21 PACKAGE-02)
        private static readonly Dictionary<string, (string name, int hp, int atk, int def, bool taunt, string[] traits)> OfficialHolMonsters =
            new Dictionary<string, (string, int, int, int, bool, string[])>(StringComparer.Ordinal)
            {
                ["SM01"] = ("견습 기사", 6, 2, 0, false, Array.Empty<string>()),
                ["NM01"] = ("이단 심판관", 6, 4, 0, false, Array.Empty<string>()),
                ["NM02"] = ("철퇴병", 7, 3, 0, false, Array.Empty<string>()),
                ["NM03"] = ("고위 심판관", 7, 6, 0, false, Array.Empty<string>()),
                ["NM04"] = ("빛의 창병", 9, 5, 0, false, Array.Empty<string>()),
                ["NM05"] = ("방패병", 9, 2, 2, true, Array.Empty<string>()),
                ["NM06"] = ("신성한 수도사", 5, 2, 1, false, new[] { HolEffectPrefix + "NM06" }),
                ["NM07"] = ("견습 사제", 5, 2, 0, false, new[] { HolEffectPrefix + "NM07" }),
                ["NM08"] = ("분향의 시종", 6, 2, 0, false, new[] { HolEffectPrefix + "NM08" }),
                ["NM09"] = ("구원자", 8, 3, 1, false, new[] { HolEffectPrefix + "NM09" }),
                ["NM10"] = ("성소 수호자", 8, 3, 1, false, new[] { HolEffectPrefix + "NM10" }),
                ["NM11"] = ("축복받은 성기사", 7, 5, 0, false, new[] { HolEffectPrefix + "NM11" }),
                ["NM12"] = ("성소 종지기", 6, 2, 0, false, new[] { HolEffectPrefix + "NM12" }),
                ["NM13"] = ("전장의 부제", 8, 4, 0, false, new[] { HolEffectPrefix + "NM13" }),
                ["NM14"] = ("순례의 수문장", 10, 2, 1, true, new[] { HolEffectPrefix + "NM14" }),
                ["NM15"] = ("서임 기사", 8, 4, 0, false, new[] { HolEffectPrefix + "NM15" }),
                ["TP01"] = ("발키리", 12, 8, 1, false, new[] { HolEffectPrefix + "TP01.A", HolEffectPrefix + "TP01.B" }),
                ["TP02"] = ("대천사", 14, 5, 2, false, new[] { HolEffectPrefix + "TP02.A", HolEffectPrefix + "TP02.B" }),
                ["TP03"] = ("성역 기사", 15, 6, 1, true, new[] { HolEffectPrefix + "TP03.A", HolEffectPrefix + "TP03.B" }),
            };

        // FIX-01·02·04·06: 공식 HOL 몬스터 특성 16종의 루트 필드 집합과 값 (id·displayName·branches 제외)
        private static readonly Dictionary<string, Dictionary<string, object>> OfficialHolEffects = BuildOfficialHolEffects();

        private static Dictionary<string, Dictionary<string, object>> BuildOfficialHolEffects()
        {
            const string shieldLife = "ShieldAbsorbAndExpire";
            const string shieldRule = "ActualShieldGainAtLeastOne";
            const string healRule = "ActualHealAtLeastOne";
            const string aoeHealRule = "AnyTargetActualHealAtLeastOne";

            Dictionary<string, object> Spec(params (string field, object value)[] pairs)
            {
                var d = new Dictionary<string, object>(StringComparer.Ordinal);
                foreach (var (field, value) in pairs) d[field] = value;
                return d;
            }
            return new Dictionary<string, Dictionary<string, object>>(StringComparer.Ordinal)
            {
                [HolEffectPrefix + "NM06"] = Spec(("kind", "Heal"), ("applicationMode", "Grant"), ("amount", 2),
                    ("triggerEvent", "OnSummon"), ("targetScope", "OptionalSelectedOtherHealableAlly")),
                [HolEffectPrefix + "NM07"] = Spec(("kind", "Heal"), ("applicationMode", "Grant"), ("amount", 2),
                    ("triggerEvent", "PlayerTurnStart"), ("targetScope", "MostDamagedOtherHealableAllyTieByOrder"),
                    ("entityCombatLimit", 2), ("successRule", healRule)),
                [HolEffectPrefix + "NM08"] = Spec(("kind", "RemoveStatus"), ("applicationMode", "Grant"),
                    ("triggerEvent", "OnSummon"), ("targetScope", "OptionalSelectedOtherPoisonedAlly"),
                    ("sourceFilter", "RemoveAllStacks"), ("statusId", "STATUS_POISON")),
                [HolEffectPrefix + "NM09"] = Spec(("kind", "Heal"), ("applicationMode", "Grant"), ("amount", 4),
                    ("triggerEvent", "OnSummon"), ("targetScope", "OptionalSelectedOtherHealableAlly")),
                [HolEffectPrefix + "NM10"] = Spec(("kind", "Shield"), ("applicationMode", "Grant"), ("amount", 5),
                    ("triggerEvent", "OnSelfRevived"), ("targetScope", "Self"), ("sourceFilter", shieldLife)),
                [HolEffectPrefix + "NM11"] = Spec(("kind", "ApplyStatus"), ("applicationMode", "Grant"), ("amount", 1),
                    ("triggerEvent", "OnSelfRevived"), ("targetScope", "AllEnemyMonsters"), ("statusId", "STATUS_WEAK")),
                [HolEffectPrefix + "NM12"] = Spec(("kind", "Shield"), ("applicationMode", "Grant"), ("amount", 3),
                    ("triggerEvent", "OtherAllyRevived"), ("targetScope", "RevivedAlly"), ("sourceFilter", shieldLife),
                    ("limitScope", "Round"), ("limitCount", 1), ("successRule", shieldRule)),
                [HolEffectPrefix + "NM13"] = Spec(("kind", "Damage"), ("applicationMode", "Grant"), ("amount", 3),
                    ("triggerEvent", "OtherAllyRevived"), ("targetScope", "EarliestLivingEnemy"), ("sourceFilter", "SkillDamageFormula"),
                    ("limitScope", "Round"), ("limitCount", 1), ("successRule", "DamageEventRecorded")),
                [HolEffectPrefix + "NM14"] = Spec(("kind", "Shield"), ("applicationMode", "Grant"), ("amount", 4),
                    ("triggerEvent", "OnSelfRevived"), ("targetScope", "Self"), ("sourceFilter", shieldLife)),
                [HolEffectPrefix + "NM15"] = Spec(("kind", "Heal"), ("applicationMode", "Grant"), ("amount", 4),
                    ("triggerEvent", "OnSelfRevived"), ("targetScope", "MostDamagedOtherHealableAllyTieByOrder")),
                [HolEffectPrefix + "TP01.A"] = Spec(("kind", "Heal"), ("applicationMode", "Grant"), ("amount", 3),
                    ("triggerEvent", "OnSelfRevived"), ("targetScope", "OtherLivingAllyMonsters"),
                    ("originalCardCombatLimit", 1), ("successRule", aoeHealRule)),
                [HolEffectPrefix + "TP01.B"] = Spec(("kind", "Composite"),
                    ("triggerEvent", "OtherAllyRevived"), ("targetScope", "RevivedAlly"),
                    ("originalCardCombatLimit", 3), ("successRule", "BundleTargetBuffed")),
                [HolEffectPrefix + "TP02.A"] = Spec(("kind", "Heal"), ("applicationMode", "Grant"), ("amount", 3),
                    ("triggerEvent", "OnSummon"), ("targetScope", "OtherLivingAllyMonsters"),
                    ("originalCardCombatLimit", 1), ("successRule", aoeHealRule)),
                [HolEffectPrefix + "TP02.B"] = Spec(("kind", "Heal"), ("applicationMode", "Grant"), ("amount", 4),
                    ("triggerEvent", "PlayerTurnStart"), ("targetScope", "MostDamagedOtherHealableAllyTieByOrder"),
                    ("originalCardCombatLimit", 3), ("successRule", healRule)),
                [HolEffectPrefix + "TP03.A"] = Spec(("kind", "Shield"), ("applicationMode", "Grant"), ("amount", 5),
                    ("triggerEvent", "OnSummonOrSelfRevived"), ("targetScope", "Self"), ("sourceFilter", shieldLife),
                    ("originalCardCombatLimit", 2), ("successRule", shieldRule)),
                [HolEffectPrefix + "TP03.B"] = Spec(("kind", "Shield"), ("applicationMode", "Grant"), ("amount", 3),
                    ("triggerEvent", "OtherAllyActualHealed"), ("targetScope", "Self"), ("sourceFilter", "OtherAllyPositiveHealNotRevive"),
                    ("limitScope", "Round"), ("limitCount", 1), ("originalCardCombatLimit", 3), ("successRule", shieldRule)),
            };
        }

        /// <summary>
        /// IMP-040D FIX-01·02·04·06·D-3 (RD-18 §6.9): 공식 HOL 몬스터 특성 16종 고정 검증 및 부활 이벤트 트리거 3종의 HOL 소유 제한.
        /// staging과 전체 카탈로그가 같은 판정을 쓴다.
        /// </summary>
        internal static void ValidateHolEffectContract(string id, DataRow row, List<DataValidationError> errors)
        {
            if (row == null) return;
            void Error(string field, SchemaErrorKind kind, string reason)
            {
                row.TryGetRaw(field, out object raw);
                errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, field, kind, raw == null ? "" : Describe(raw), reason));
            }
            if (IsReviveTriggerEffect(row) && EffectOwner(id) != HolMonsterDomain)
            {
                Error("triggerEvent", SchemaErrorKind.RuleInvariantViolation,
                    "부활 이벤트 수신 트리거(OnSelfRevived/OtherAllyRevived/OnSummonOrSelfRevived)는 CLASS.HOL 소유 아군 몬스터 효과(monsters-hol.xlsx)만 사용할 수 있습니다 (RD08-R06, RD-08 §4.3 G2).");
            }
            if (!OfficialHolEffects.TryGetValue(id, out var spec))
            {
                if (id.StartsWith(HolEffectPrefix, StringComparison.Ordinal))
                    Error("id", SchemaErrorKind.RuleInvariantViolation, "공식 HOL 몬스터 특성 16종에 등록되지 않은 ID입니다 (RD-18 §6.9 FIX-01).");
                return;
            }
            foreach (var kv in spec)
            {
                string reason = $"공식 HOL 몬스터 특성 '{id}'의 {kv.Key}는 {Describe(kv.Value)}여야 합니다 (RD-15 R3-E, RD-18 §6.9 FIX-01).";
                if (!row.TryGetRaw(kv.Key, out object raw))
                    Error(kv.Key, SchemaErrorKind.MissingRequiredField, reason);
                else if (!SameScalar(raw, kv.Value))
                    Error(kv.Key, SchemaErrorKind.RuleInvariantViolation, reason);
            }
            foreach (string field in row.Columns.Where(c => c != "id" && c != "displayName" && c != "branches" && !spec.ContainsKey(c))
                         .OrderBy(c => c, StringComparer.Ordinal))
                Error(field, SchemaErrorKind.ForbiddenField, $"공식 HOL 몬스터 특성 '{id}'에 승인되지 않은 필드입니다 (RD-18 §6.9 FIX-01).");
        }

        // ---------- RD-18 §5·§6.7 (IMP-040C 사용자 A안 승인 D-1~D-6, FIX-01~07): BEA 몬스터·진화 경로·공유 한도 ----------

        private const string BeaMonsterPrefix = "RD15_M_BEA_";
        private const string BeaEffectPrefix = "EFF.MON.BEA.";
        private const string BeaPathPrefix = "EVO.BEA.";
        private const string BeaMonsterDomain = "monsters-bea.xlsx";
        /// <summary>D-2: Normal 결과를 허용하는 유일한 경로 (어린 늑대 첫 전이).</summary>
        internal const string NormalOutcomePathId = "EVO.BEA.00";
        private const string SeedEffectId = "EFF.BEA.SEED";

        // FIX-05·D-2: 공식 BEA 몬스터 26종의 종류와 직접 특성 목록. 빈 목록은 특성 없음이다.
        private static readonly Dictionary<string, (string kind, string[] traits)> OfficialBeaMonsters = BuildOfficialBeaMonsters();
        // FIX-05: 고유 방어형 도발 3종
        private static readonly HashSet<string> OfficialBeaTaunts = new HashSet<string>(StringComparer.Ordinal) { "NM08", "TP02", "EV06" };

        private static Dictionary<string, (string, string[])> BuildOfficialBeaMonsters()
        {
            var map = new Dictionary<string, (string, string[])>(StringComparer.Ordinal);
            foreach (string code in new[] { "SM01", "NM01", "NM02", "NM03", "NM04", "NM08", "NM10", "NM11", "NM12", "NM13" })
                map[code] = ("Normal", new string[0]);
            foreach (string code in new[] { "NM05", "NM06", "NM07", "NM09", "NM14", "NM15", "TP01", "TP02" })
                map[code] = ("Normal", new[] { BeaEffectPrefix + code });
            map["TP03"] = ("Normal", new[] { BeaEffectPrefix + "TP03.A", BeaEffectPrefix + "TP03.B" });
            foreach (string code in new[] { "EV01", "EV02", "EV03", "EV04", "EV05", "EV06" })
                map[code] = ("Evolution", new[] { BeaEffectPrefix + code });
            map["EV07"] = ("Evolution", new[] { BeaEffectPrefix + "EV07.A", BeaEffectPrefix + "EV07.B" });
            return map;
        }

        /// <summary>D-4·FIX-03: 공식 공유 한도 키 4종 → (진화 전 효과, 진화 후 효과, 연결 경로). RD-18 §6.7 GROUP-01~04.</summary>
        internal static readonly IReadOnlyDictionary<string, (string pre, string post, string pathId)> OfficialLimitShareKeys =
            new Dictionary<string, (string, string, string)>(StringComparer.Ordinal)
            {
                ["LIMIT.MON.BEA.TP01_EV05"] = (BeaEffectPrefix + "TP01", BeaEffectPrefix + "EV05", "EVO.BEA.05"),
                ["LIMIT.MON.BEA.TP02_EV06"] = (BeaEffectPrefix + "TP02", BeaEffectPrefix + "EV06", "EVO.BEA.06"),
                ["LIMIT.MON.BEA.TP03A_EV07A"] = (BeaEffectPrefix + "TP03.A", BeaEffectPrefix + "EV07.A", "EVO.BEA.07"),
                ["LIMIT.MON.BEA.TP03B_EV07B"] = (BeaEffectPrefix + "TP03.B", BeaEffectPrefix + "EV07.B", "EVO.BEA.07"),
            };

        // FIX-01·03·04·05: 공식 BEA 몬스터 특성 18종의 루트 필드 집합과 값 (id·displayName·branches 제외). 다른 필드는 둘 수 없다.
        private static readonly Dictionary<string, Dictionary<string, object>> OfficialBeaEffects = BuildOfficialBeaEffects();

        private static Dictionary<string, Dictionary<string, object>> BuildOfficialBeaEffects()
        {
            const string life = "ShieldAbsorbAndExpire", directKill = "OwnDirectAttackDamage";
            Dictionary<string, object> Grant(string kind, int amount, string trigger, string scope, string source, params (string field, object value)[] extra)
            {
                var spec = new Dictionary<string, object>(StringComparer.Ordinal)
                {
                    ["kind"] = kind, ["applicationMode"] = "Grant", ["amount"] = amount, ["triggerEvent"] = trigger, ["targetScope"] = scope,
                };
                if (source != null) spec["sourceFilter"] = source;
                foreach (var (field, value) in extra) spec[field] = value;
                return spec;
            }
            Dictionary<string, object> Bundle(string key) => new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["kind"] = "Composite", ["triggerEvent"] = "OtherAllyEvolved", ["targetScope"] = "EvolvedAlly",
                ["entityCombatLimit"] = 3, ["successRule"] = "BundleTargetBuffed", ["limitShareKey"] = key,
            };
            (string, object)[] Round1(string rule) => new (string, object)[] { ("limitScope", "Round"), ("limitCount", 1), ("successRule", rule) };
            (string, object)[] Poison(string rule) => new (string, object)[] { ("statusId", "STATUS_POISON"), ("limitScope", "Round"), ("limitCount", 1), ("successRule", rule) };
            (string, object)[] Entity(int limit, string rule, string key = null) => key == null
                ? new (string, object)[] { ("entityCombatLimit", limit), ("successRule", rule) }
                : new (string, object)[] { ("entityCombatLimit", limit), ("successRule", rule), ("limitShareKey", key) };
            (string, object)[] Extra(string key = null) => key == null
                ? Round1("ExtraAttackGranted")
                : Round1("ExtraAttackGranted").Append(("limitShareKey", (object)key)).ToArray();

            const string poisonRule = "ActualPoisonGainAtLeastOne", shieldRule = "ActualShieldGainAtLeastOne", atkRule = "ActualAtkGainAtLeastOne";
            const string k1 = "LIMIT.MON.BEA.TP01_EV05", k2 = "LIMIT.MON.BEA.TP02_EV06", k3 = "LIMIT.MON.BEA.TP03A_EV07A", k4 = "LIMIT.MON.BEA.TP03B_EV07B";
            return new Dictionary<string, Dictionary<string, object>>(StringComparer.Ordinal)
            {
                [BeaEffectPrefix + "NM05"] = Grant("ApplyStatus", 1, "AfterDirectAttack", "DirectAttackTarget", "SurvivingTargetOnly", Poison(poisonRule)),
                [BeaEffectPrefix + "NM06"] = Grant("Shield", 2, "OnSummon", "Self", life),
                [BeaEffectPrefix + "NM07"] = Grant("Shield", 3, "OnKill", "Self", directKill, Round1(shieldRule)),
                [BeaEffectPrefix + "NM09"] = Grant("AllyAtkAdd", 1, "OnKill", "Self", directKill, Entity(2, atkRule)),
                [BeaEffectPrefix + "NM14"] = Grant("Shield", 3, "OtherAllyEvolved", "EvolvedAlly", life, Round1(shieldRule)),
                [BeaEffectPrefix + "NM15"] = Grant("Shield", 2, "PlayerTurnStart", "EarliestOtherLivingActiveIncompleteAlly", life),
                [BeaEffectPrefix + "TP01"] = Bundle(k1),
                [BeaEffectPrefix + "TP02"] = Grant("Shield", 4, "PlayerTurnStart", "Self", life, Entity(2, shieldRule, k2)),
                [BeaEffectPrefix + "TP03.A"] = Grant("AllyAtkAdd", 2, "OnKill", "Self", directKill, Entity(2, atkRule, k3)),
                [BeaEffectPrefix + "TP03.B"] = Grant("ExtraAttack", 1, "OnKill", "Self", directKill, Extra(k4)),
                [BeaEffectPrefix + "EV01"] = Grant("Shield", 2, "PlayerTurnStart", "Self", life),
                [BeaEffectPrefix + "EV02"] = Grant("AllyAtkAdd", 1, "OnKill", "Self", directKill, Entity(2, atkRule)),
                [BeaEffectPrefix + "EV03"] = Grant("ApplyStatus", 2, "AfterDirectAttack", "DirectAttackTarget", "SurvivingTargetOnly", Poison(poisonRule)),
                [BeaEffectPrefix + "EV04"] = Grant("ExtraAttack", 1, "OnKill", "Self", directKill, Extra()),
                [BeaEffectPrefix + "EV05"] = Bundle(k1),
                [BeaEffectPrefix + "EV06"] = Grant("Shield", 6, "PlayerTurnStart", "Self", life, Entity(3, shieldRule, k2)),
                [BeaEffectPrefix + "EV07.A"] = Grant("AllyAtkAdd", 2, "OnKill", "Self", directKill, Entity(2, atkRule, k3)),
                [BeaEffectPrefix + "EV07.B"] = Grant("ExtraAttack", 1, "OnKill", "Self", directKill, Extra(k4)),
            };
        }

        private static bool SameScalar(object raw, object expected)
        {
            if (expected is string s) return raw is string actual && actual == s;
            if (expected is int n) return raw is double d && d == n || raw is int i && i == n || raw is long l && l == n;
            return false;
        }

        private static string Describe(object value) => value is string s ? s : value is IFormattable f ? f.ToString(null, System.Globalization.CultureInfo.InvariantCulture) : value?.ToString() ?? "null";

        /// <summary>
        /// FIX-01·03·04·05 (RD-18 §6.7): 공식 BEA 몬스터 특성 18종은 승인 필드 집합·값과 정확히 같아야 한다 (복합 효과 분기는 F18 검사).
        /// limitShareKey는 공식 키 4종을 그 효과 쌍에만 쓴다. staging·전체 카탈로그가 같은 판정을 쓴다.
        /// </summary>
        internal static void ValidateBeaEffectContract(string id, DataRow row, List<DataValidationError> errors)
        {
            void Error(string field, SchemaErrorKind kind, string reason)
            {
                row.TryGetRaw(field, out object raw);
                errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, field, kind, raw == null ? "" : Describe(raw), reason));
            }
            if (row.ContainsColumn("limitShareKey"))
            {
                row.TryGetRaw("limitShareKey", out object rawKey);
                if (!(rawKey is string key) || !OfficialLimitShareKeys.TryGetValue(key, out var pair))
                    Error("limitShareKey", SchemaErrorKind.InvalidEnum, "limitShareKey는 공식 공유 키 4종 중 하나여야 합니다 (RD-18 §6.7 D-4).");
                else if (pair.pre != id && pair.post != id)
                    Error("limitShareKey", SchemaErrorKind.RuleInvariantViolation, $"공유 키 '{key}'는 {pair.pre}·{pair.post}만 쓸 수 있습니다 (RD-18 §6.7 FIX-03).");
            }
            if (!OfficialBeaEffects.TryGetValue(id, out var spec))
            {
                if (id.StartsWith(BeaEffectPrefix, StringComparison.Ordinal))
                    Error("id", SchemaErrorKind.RuleInvariantViolation, "공식 BEA 몬스터 특성 18종이 아닌 효과 ID입니다 (RD-18 §6.7 FIX-05).");
                return;
            }
            foreach (var kv in spec)
            {
                string reason = $"공식 BEA 특성 '{id}'의 {kv.Key}는 {Describe(kv.Value)}여야 합니다 (RD-15 R3-D, RD-18 §6.7 FIX-05).";
                if (!row.TryGetRaw(kv.Key, out object raw))
                    Error(kv.Key, SchemaErrorKind.MissingRequiredField, reason);
                else if (!SameScalar(raw, kv.Value))
                    Error(kv.Key, SchemaErrorKind.RuleInvariantViolation, reason);
            }
            foreach (string field in row.Columns.Where(c => c != "id" && c != "displayName" && c != "branches" && !spec.ContainsKey(c))
                         .OrderBy(c => c, StringComparer.Ordinal))
                Error(field, SchemaErrorKind.ForbiddenField, $"공식 BEA 특성 '{id}'에 승인되지 않은 필드입니다 (RD-18 §6.7 FIX-05).");
        }

        private sealed class OfficialPath
        {
            public string From, To;
            public (string monster, int weight)[] Outcomes;
            public bool Activation;
        }

        // FIX-01·D-1~D-3: 공식 BEA 진화 경로 8종 (RD-18 부록 §6, RD-15 R3-A·R3-D). requiredRounds는 모두 2다.
        private static readonly Dictionary<string, OfficialPath> OfficialBeaPaths = new Dictionary<string, OfficialPath>(StringComparer.Ordinal)
        {
            ["EVO.BEA.00"] = new OfficialPath { From = BeaMonsterPrefix + "SM01", Activation = true,
                Outcomes = new[] { (BeaMonsterPrefix + "NM10", 90), (BeaMonsterPrefix + "NM11", 10) } },
            ["EVO.BEA.01"] = new OfficialPath { From = BeaMonsterPrefix + "NM10", To = BeaMonsterPrefix + "EV01" },
            ["EVO.BEA.02"] = new OfficialPath { From = BeaMonsterPrefix + "NM11", To = BeaMonsterPrefix + "EV02" },
            ["EVO.BEA.03"] = new OfficialPath { From = BeaMonsterPrefix + "NM12", To = BeaMonsterPrefix + "EV03" },
            ["EVO.BEA.04"] = new OfficialPath { From = BeaMonsterPrefix + "NM13", To = BeaMonsterPrefix + "EV04" },
            ["EVO.BEA.05"] = new OfficialPath { From = BeaMonsterPrefix + "TP01", To = BeaMonsterPrefix + "EV05" },
            ["EVO.BEA.06"] = new OfficialPath { From = BeaMonsterPrefix + "TP02", To = BeaMonsterPrefix + "EV06" },
            ["EVO.BEA.07"] = new OfficialPath { From = BeaMonsterPrefix + "TP03", To = BeaMonsterPrefix + "EV07" },
        };
        private const int OfficialRequiredRounds = 2, OfficialSingleWeight = 100;

        private static bool TryPositiveInt(object raw, out int value)
        {
            value = 0;
            if (raw is int i) value = i;
            else if (raw is long l && l <= int.MaxValue) value = (int)l;
            else if (!TryInt(raw, out value)) return false;
            return value >= 1;
        }

        /// <summary>진화 경로의 결과 (필드, 몬스터 ID). outcomes가 있으면 outcomes[i].monsterId, 없으면 toMonsterId.</summary>
        private static List<(string field, string monsterId)> PathResults(DataRow row)
        {
            var results = new List<(string, string)>();
            if (row.ContainsColumn("outcomes"))
            {
                if (row.TryGetRaw("outcomes", out object raw) && raw is IReadOnlyList<object> list)
                    for (int i = 0; i < list.Count; i++)
                        if (list[i] is IReadOnlyDictionary<string, object> o && o.TryGetValue("monsterId", out object m) && m is string s && !string.IsNullOrWhiteSpace(s))
                            results.Add(($"outcomes[{i}].monsterId", s));
            }
            else if (row.TryGetRaw("toMonsterId", out object to) && to is string t && !string.IsNullOrWhiteSpace(t))
            {
                results.Add(("toMonsterId", t));
            }
            return results;
        }

        /// <summary>
        /// D-1~D-3·FIX-01·02·06 (RD-18 §5·§6.7): EvolutionPathDef 한 행의 outcomes 형식·배타성, requiredRounds·requiresActivation,
        /// 출발·결과 종류와 도메인, 공식 경로 8종 결합 형태. fromMonsterId·단일 형식 toMonsterId·weight의 필수·참조 검사는 호출자가 한다.
        /// 참조 검사를 할 outcomes[i].monsterId를 돌려준다. <paramref name="monsterKind"/>는 적재되지 않은 ID에 null을 돌려준다.
        /// </summary>
        internal static List<(string field, string monsterId)> ValidateEvolutionPathRow(
            string id, DataRow row, Func<string, string> monsterKind, List<DataValidationError> errors)
        {
            void Error(string field, SchemaErrorKind kind, string actual, string reason) =>
                errors.Add(new DataValidationError(SchemaTableNames.EvolutionPathDef, id, field, kind, actual ?? "", reason));
            var refs = new List<(string, string)>();
            if (id.StartsWith(BeaPathPrefix, StringComparison.Ordinal) && !OfficialBeaPaths.ContainsKey(id))
                Error("id", SchemaErrorKind.RuleInvariantViolation, id, "공식 BEA 진화 경로 8종이 아닌 ID입니다 (공식 경로 ID 분할 금지, RD-18 §6.7 FIX-01).");

            bool hasOutcomes = row.ContainsColumn("outcomes");
            if (hasOutcomes)
            {
                foreach (string field in new[] { "toMonsterId", "weight" }.Where(row.ContainsColumn))
                    Error(field, SchemaErrorKind.RuleInvariantViolation, field, "outcomes와 toMonsterId·weight는 함께 쓸 수 없습니다 (RD-18 §6.7 D-1).");
                row.TryGetRaw("outcomes", out object raw);
                if (!(raw is IReadOnlyList<object> list) || list.Count < 2)
                {
                    Error("outcomes", SchemaErrorKind.InvalidType, raw == null ? "null" : Describe(raw), "결과 2개 이상의 배열이어야 합니다. 결과 1개는 toMonsterId·weight를 씁니다 (RD-18 §6.7 D-1).");
                }
                else
                {
                    var seen = new HashSet<string>(StringComparer.Ordinal);
                    for (int i = 0; i < list.Count; i++)
                    {
                        string path = $"outcomes[{i}]";
                        if (!(list[i] is IReadOnlyDictionary<string, object> outcome) || outcome.Count != 2 ||
                            !outcome.ContainsKey("monsterId") || !outcome.ContainsKey("weight"))
                        {
                            Error(path, SchemaErrorKind.InvalidType, "", "{monsterId, weight} 객체여야 합니다 (RD-18 §6.7 D-1).");
                            continue;
                        }
                        if (!(outcome["monsterId"] is string monster) || string.IsNullOrWhiteSpace(monster))
                            Error(path + ".monsterId", SchemaErrorKind.InvalidType, "", "비어 있지 않은 문자열이어야 합니다.");
                        else if (!seen.Add(monster))
                            Error(path + ".monsterId", SchemaErrorKind.DuplicateId, monster, $"중복 결과 '{monster}' (RD-18 §6.7 D-1).");
                        else
                            refs.Add((path + ".monsterId", monster));
                        if (!TryPositiveInt(outcome["weight"], out _))
                            Error(path + ".weight", SchemaErrorKind.InvalidType, Describe(outcome["weight"]), "양의 정수 가중치가 필요합니다 (RD-18 §6.7 D-1).");
                    }
                }
            }

            if (row.ContainsColumn("requiredRounds") && !(row.TryGetRaw("requiredRounds", out object rounds) && TryPositiveInt(rounds, out _)))
                Error("requiredRounds", SchemaErrorKind.InvalidType, row.TryGetRaw("requiredRounds", out object r) ? Describe(r) : "", "양의 정수여야 합니다 (RD-18 §6.7 D-3).");
            if (row.ContainsColumn("requiresActivation") && !(row.TryGetRaw("requiresActivation", out object activation) && activation is bool))
                Error("requiresActivation", SchemaErrorKind.InvalidType, row.TryGetRaw("requiresActivation", out object a) ? Describe(a) : "", "boolean이어야 합니다 (생략 = false, RD-18 §6.7 D-3).");

            // D-2: 출발은 Normal, 결과는 Evolution. Normal 결과는 EVO.BEA.00의 outcomes만 허용한다.
            string from = row.TryGetRaw("fromMonsterId", out object rawFrom) ? rawFrom as string : null;
            string fromKind = string.IsNullOrEmpty(from) ? null : monsterKind(from);
            if (fromKind != null && fromKind != "Normal")
                Error("fromMonsterId", SchemaErrorKind.ReferenceKindMismatch, from, $"진화 출발은 Normal 몬스터여야 합니다 (실제: {fromKind}, RD-18 §6.7 D-2).");
            var results = PathResults(row);
            foreach (var (field, monster) in results)
            {
                string kind = monsterKind(monster);
                if (kind == null || kind == "Evolution") continue;
                if (kind == "Normal" && hasOutcomes && id == NormalOutcomePathId) continue;
                Error(field, SchemaErrorKind.ReferenceKindMismatch, monster, kind == "Normal"
                    ? $"Normal 결과는 {NormalOutcomePathId}만 허용됩니다 (RD-18 §6.7 D-2)."
                    : $"진화 결과는 Evolution 종류의 AllyMonsterDef여야 합니다 (실제: {kind}).");
            }
            // FIX-06: 진화 경로는 BEA 몬스터 도메인 몬스터만 연결한다 (도메인을 정할 수 없는 ID는 판정하지 않는다).
            foreach (var (field, monster) in new[] { ("fromMonsterId", from) }.Concat(results))
            {
                string owner = MonsterOwner(monster);
                if (owner != null && owner != BeaMonsterDomain)
                    Error(field, SchemaErrorKind.RuleInvariantViolation, monster, $"진화 경로는 {BeaMonsterDomain} 몬스터만 연결합니다 (실제: {owner}, RD-18 §6.7 FIX-06).");
            }

            if (OfficialBeaPaths.TryGetValue(id, out var official))
                ValidateOfficialPath(id, row, official, hasOutcomes, results, Error);
            return refs;
        }

        // FIX-01: 공식 경로 ID와 출발·결과·순서·가중치·requiredRounds·requiresActivation·필드 집합을 결합해 강제한다.
        private static void ValidateOfficialPath(string id, DataRow row, OfficialPath official, bool hasOutcomes,
            List<(string field, string monsterId)> results, Action<string, SchemaErrorKind, string, string> error)
        {
            string Actual(string field) => row.TryGetRaw(field, out object raw) && raw != null ? Describe(raw) : "";
            string from = row.TryGetRaw("fromMonsterId", out object rawFrom) ? rawFrom as string : null;
            if (from != official.From)
                error("fromMonsterId", SchemaErrorKind.RuleInvariantViolation, from, $"공식 경로 '{id}'의 출발은 {official.From}입니다 (RD-18 부록 §6, FIX-01).");
            var allowed = new List<string> { "id", "displayName", "kind", "fromMonsterId", "requiredRounds", "requiresActivation" };
            if (official.Outcomes != null)
            {
                allowed.Add("outcomes");
                string expected = string.Join(", ", official.Outcomes.Select(o => $"{o.monster} {o.weight}"));
                bool same = hasOutcomes && row.TryGetRaw("outcomes", out object raw) && raw is IReadOnlyList<object> list &&
                            list.Count == official.Outcomes.Length &&
                            list.Select((o, i) => o is IReadOnlyDictionary<string, object> d && d.TryGetValue("monsterId", out object m) &&
                                                  m as string == official.Outcomes[i].monster && d.TryGetValue("weight", out object w) &&
                                                  TryPositiveInt(w, out int weight) && weight == official.Outcomes[i].weight).All(ok => ok);
                if (!same)
                    error("outcomes", hasOutcomes ? SchemaErrorKind.RuleInvariantViolation : SchemaErrorKind.MissingRequiredField, Actual("outcomes"),
                        $"공식 경로 '{id}'의 결과 순서·가중치는 [{expected}]입니다 (RNG 구간 0~89·90~99, RD-18 §6.7 D-1·FIX-01).");
            }
            else
            {
                allowed.Add("toMonsterId");
                allowed.Add("weight");
                if (results.Count != 1 || results[0].field != "toMonsterId" || results[0].monsterId != official.To)
                    error("toMonsterId", SchemaErrorKind.RuleInvariantViolation, Actual("toMonsterId"), $"공식 경로 '{id}'의 결과는 toMonsterId {official.To}입니다 (RD-18 부록 §6, FIX-01).");
                if (!(row.TryGetRaw("weight", out object w) && TryPositiveInt(w, out int weight) && weight == OfficialSingleWeight))
                    error("weight", SchemaErrorKind.RuleInvariantViolation, Actual("weight"), $"공식 단일 결과 경로 '{id}'의 weight는 {OfficialSingleWeight}입니다 (RD-18 §6.7 FIX-01).");
            }
            if (!(row.TryGetRaw("requiredRounds", out object rounds) && TryPositiveInt(rounds, out int r) && r == OfficialRequiredRounds))
                error("requiredRounds", SchemaErrorKind.RuleInvariantViolation, Actual("requiredRounds"), $"공식 경로 '{id}'의 requiredRounds는 {OfficialRequiredRounds}입니다 (RD-15 R3-D, RD-18 §6.7 D-3).");
            if (!(row.TryGetRaw("requiresActivation", out object act) && act is bool b && b == official.Activation))
                error("requiresActivation", SchemaErrorKind.RuleInvariantViolation, Actual("requiresActivation"),
                    $"공식 경로 '{id}'의 requiresActivation은 {(official.Activation ? "true" : "false")}입니다 (RD-18 §6.7 D-3).");
            foreach (string field in row.Columns.Except(allowed).OrderBy(c => c, StringComparer.Ordinal))
                error(field, SchemaErrorKind.ForbiddenField, Actual(field), $"공식 경로 '{id}'에 승인되지 않은 필드입니다 (RD-18 §6.7 FIX-02).");
        }

        private static bool SameRaw(object a, object b)
        {
            if (a == null || b == null) return a == null && b == null;
            if (a is string sa || b is string) return a as string == b as string;
            if (a is bool ba) return b is bool bb && ba == bb;
            try { return Convert.ToDouble(a, System.Globalization.CultureInfo.InvariantCulture) == Convert.ToDouble(b, System.Globalization.CultureInfo.InvariantCulture); }
            catch (Exception) { return false; }
        }

        private static readonly string[] SharedLimitFields = { "kind", "triggerEvent", "targetScope", "sourceFilter", "successRule", "limitScope", "limitCount" };

        /// <summary>
        /// FIX-03·FIX-06 (RD-18 §6.7): 경로 간 관계. 출발당 경로 1개, 결과 몬스터당 경로 1개, 공식 BEA 몬스터가 있으면 공식 경로 8종 필수,
        /// Evolution 몬스터의 독립 카드 금지, 활성화 효과는 requiresActivation 경로만 참조 (EFF.BEA.SEED → EVO.BEA.00),
        /// 공유 키 효과 쌍은 같은 진화 경로의 출발·결과 몬스터 특성이며 kind·발동·성공 판정·한도가 맞물린다.
        /// 적재된 행만 판정한다. staging·전체 카탈로그가 같은 판정을 쓴다.
        /// </summary>
        internal static void ValidateEvolutionRelations(
            IReadOnlyDictionary<string, DataRow> paths,
            IReadOnlyDictionary<string, DataRow> monsters,
            IReadOnlyDictionary<string, DataRow> cards,
            IReadOnlyDictionary<string, DataRow> effects,
            List<DataValidationError> errors)
        {
            void Error(string table, string id, string field, SchemaErrorKind kind, string actual, string reason) =>
                errors.Add(new DataValidationError(table, id, field, kind, actual ?? "", reason));

            var fromOwners = new Dictionary<string, string>(StringComparer.Ordinal);
            var resultOwners = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string pathId in paths.Keys.OrderBy(k => k, StringComparer.Ordinal))
            {
                var row = paths[pathId];
                if (row.TryGetRaw("fromMonsterId", out object rawFrom) && rawFrom is string from && !string.IsNullOrWhiteSpace(from))
                {
                    if (fromOwners.TryGetValue(from, out string first))
                        Error(SchemaTableNames.EvolutionPathDef, pathId, "fromMonsterId", SchemaErrorKind.DuplicateId, from,
                            $"출발 몬스터당 진화 경로는 1개입니다 (이미 {first}, RD-18 §6.7 FIX-06).");
                    else fromOwners[from] = pathId;
                }
                foreach (var (field, monster) in PathResults(row))
                {
                    if (resultOwners.TryGetValue(monster, out string first))
                        Error(SchemaTableNames.EvolutionPathDef, pathId, field, SchemaErrorKind.DuplicateId, monster,
                            $"결과 몬스터는 한 진화 경로의 결과만 될 수 있습니다 (이미 {first}, RD-18 §6.7 FIX-06).");
                    else resultOwners[monster] = pathId;
                }
            }

            if (monsters.Keys.Any(m => m.StartsWith(BeaMonsterPrefix, StringComparison.Ordinal) && OfficialBeaMonsters.ContainsKey(m.Substring(BeaMonsterPrefix.Length))))
                foreach (string pathId in OfficialBeaPaths.Keys.Where(p => !paths.ContainsKey(p)))
                    Error(SchemaTableNames.EvolutionPathDef, pathId, "id", SchemaErrorKind.MissingRequiredField, "",
                        "공식 BEA 몬스터가 적재되면 공식 진화 경로 8종이 모두 필요합니다 (RD-18 부록 §6, FIX-06).");

            foreach (var kv in cards)
                if (kv.Value.TryGetRaw("monsterId", out object rawMonster) && rawMonster is string monsterId &&
                    monsters.TryGetValue(monsterId, out DataRow monster) && monster.Str("kind") == "Evolution")
                    Error(SchemaTableNames.CardDef, kv.Key, "monsterId", SchemaErrorKind.ReferenceKindMismatch, monsterId,
                        "진화 전용(Evolution) 몬스터는 독립 카드·보상 풀에 들어갈 수 없습니다 (RD-15 R3-D, RD-18 §6.7 FIX-06).");

            foreach (var kv in effects)
            {
                if (kv.Value.Str("kind") != "Composite" || !kv.Value.TryGetRaw("branches", out object rawBranches) || !(rawBranches is IReadOnlyList<object> branches))
                    continue;
                for (int i = 0; i < branches.Count; i++)
                {
                    if (!(branches[i] is IReadOnlyDictionary<string, object> branch) || !branch.TryGetValue("steps", out object rawSteps) ||
                        !(rawSteps is IReadOnlyList<object> steps))
                        continue;
                    for (int j = 0; j < steps.Count; j++)
                    {
                        if (!(steps[j] is IReadOnlyDictionary<string, object> step) || !(step.TryGetValue("op", out object op) && op as string == "ActivateEvolution") ||
                            !(step.TryGetValue("pathId", out object rawPath) && rawPath is string pathId))
                            continue;
                        string field = $"branches[{i}].steps[{j}].pathId";
                        if (kv.Key == SeedEffectId && pathId != NormalOutcomePathId)
                            Error(SchemaTableNames.EffectDef, kv.Key, field, SchemaErrorKind.RuleInvariantViolation, pathId,
                                $"{SeedEffectId}는 {NormalOutcomePathId}를 활성화합니다 (RD-18 부록 §6·§6.7 FIX-06).");
                        if (paths.TryGetValue(pathId, out DataRow path) && !(path.TryGetRaw("requiresActivation", out object act) && act is bool b && b))
                            Error(SchemaTableNames.EffectDef, kv.Key, field, SchemaErrorKind.RuleInvariantViolation, pathId,
                                "진화 활성화 효과는 requiresActivation=true 경로만 참조합니다 (RD-18 §6.7 D-3·FIX-06).");
                    }
                }
            }

            // FIX-03: 공유 키 효과 쌍의 결합 검증
            var traitOwners = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var kv in monsters)
                foreach (var (_, effectId) in MonsterEffectFields(kv.Value))
                    if (!traitOwners.ContainsKey(effectId)) traitOwners[effectId] = kv.Key;
            foreach (var kv in OfficialLimitShareKeys)
            {
                if (!effects.TryGetValue(kv.Value.pre, out DataRow pre) || !effects.TryGetValue(kv.Value.post, out DataRow post)) continue;
                string Raw(DataRow row, string field) => row.TryGetRaw(field, out object raw) && raw != null ? Describe(raw) : "";
                foreach (string field in SharedLimitFields)
                {
                    pre.TryGetRaw(field, out object a);
                    post.TryGetRaw(field, out object b);
                    if (!SameRaw(a, b))
                        Error(SchemaTableNames.EffectDef, kv.Value.post, field, SchemaErrorKind.RuleInvariantViolation, Raw(post, field),
                            $"공유 키 '{kv.Key}'의 두 효과는 {field}가 같아야 합니다 ({kv.Value.pre}: {Raw(pre, field)}, RD-18 §6.7 D-4·FIX-03).");
                }
                int preLimit = 0, postLimit = 0;
                bool preEntity = pre.TryGetRaw("entityCombatLimit", out object pe) && TryPositiveInt(pe, out preLimit);
                bool postEntity = post.TryGetRaw("entityCombatLimit", out object po) && TryPositiveInt(po, out postLimit);
                if (preEntity != postEntity || preEntity && postLimit < preLimit)
                    Error(SchemaTableNames.EffectDef, kv.Value.post, "entityCombatLimit", SchemaErrorKind.RuleInvariantViolation, Raw(post, "entityCombatLimit"),
                        $"공유 키 '{kv.Key}'의 진화 후 개체당 전투 한도는 진화 전 한도 이상의 합산 한도여야 합니다 (RD-18 §6.7 D-4).");
                if (!traitOwners.TryGetValue(kv.Value.pre, out string preMonster) || !traitOwners.TryGetValue(kv.Value.post, out string postMonster)) continue;
                bool linked = paths.Values.Any(p => p.TryGetRaw("fromMonsterId", out object f) && f as string == preMonster &&
                                                    PathResults(p).Any(r => r.monsterId == postMonster));
                if (!linked)
                    Error(SchemaTableNames.EffectDef, kv.Value.post, "limitShareKey", SchemaErrorKind.RuleInvariantViolation, kv.Key,
                        $"공유 키 '{kv.Key}'는 한 진화 경로의 출발({preMonster})·결과({postMonster}) 몬스터 특성끼리만 공유합니다 (RD-18 §6.7 D-4·FIX-03).");
            }
        }

        /// <summary>
        /// D1 일관성: 시작 스킬 TransformElement.formCardId → CardDef.monsterId → AllyMonsterDef.element가 분기 when.element와 같아야 한다.
        /// 연결된 카드·몬스터가 모두 적재된 경우만 판정한다 (미적재 공식 외부 도메인은 참조 검사가 PendingExternal로 추적).
        /// </summary>
        internal static void ValidateElementForms(
            IReadOnlyDictionary<string, DataRow> cards,
            IReadOnlyDictionary<string, DataRow> monsters,
            IReadOnlyDictionary<string, DataRow> effects,
            List<DataValidationError> errors)
        {
            foreach (var kv in effects)
            {
                if (kv.Value.Str("kind") != "Composite" || !kv.Value.TryGetRaw("branches", out object rawBranches) || !(rawBranches is IReadOnlyList<object> branches))
                    continue;
                foreach (var branch in branches.OfType<IReadOnlyDictionary<string, object>>())
                {
                    if (!(branch.TryGetValue("when", out object rawWhen) && rawWhen is IReadOnlyDictionary<string, object> when &&
                          when.TryGetValue("element", out object rawElement) && rawElement is string element) ||
                        !(branch.TryGetValue("steps", out object rawSteps) && rawSteps is IReadOnlyList<object> steps))
                        continue;
                    foreach (var step in steps.OfType<IReadOnlyDictionary<string, object>>())
                    {
                        if (!(step.TryGetValue("op", out object op) && op as string == "TransformElement" &&
                              step.TryGetValue("formCardId", out object rawCard) && rawCard is string cardId &&
                              cards.TryGetValue(cardId, out DataRow card) && card.TryGetRaw("monsterId", out object rawMonster) &&
                              rawMonster is string monsterId && monsters.TryGetValue(monsterId, out DataRow monster)))
                            continue;
                        string actual = monster.TryGetRaw("element", out object rawActual) ? rawActual as string : null;
                        if (actual != element)
                            errors.Add(new DataValidationError(SchemaTableNames.AllyMonsterDef, monsterId, "element", SchemaErrorKind.RuleInvariantViolation, actual ?? "",
                                $"시작 스킬 '{kv.Key}'의 원소 변환 형태 '{cardId}'는 원소 {element}여야 합니다 (RD-18 §5 D1)."));
                    }
                }
            }
        }

        /// <summary>RD-18 §16.2: 레시피 재료 A·B는 서로 다르고 융합 결과가 아니며, 결과는 Fusion 종류다. 종류를 모르는 ID(미적재)는 판정하지 않는다.</summary>
        internal static void ValidateFusionRecipeRelation(string id, DataRow row, Func<string, string> monsterKind, List<DataValidationError> errors)
        {
            string a = row.TryGetRaw("materialAId", out object rawA) ? rawA as string : null;
            string b = row.TryGetRaw("materialBId", out object rawB) ? rawB as string : null;
            if (!string.IsNullOrEmpty(a) && a == b)
                errors.Add(new DataValidationError(SchemaTableNames.FusionRecipeDef, id, "materialBId", SchemaErrorKind.RuleInvariantViolation, b,
                    "융합 재료 A와 B는 서로 달라야 합니다 (RD-18 §16.2)."));
            foreach (var (field, material) in new[] { ("materialAId", a), ("materialBId", b) })
                if (!string.IsNullOrEmpty(material) && monsterKind(material) == "Fusion")
                    errors.Add(new DataValidationError(SchemaTableNames.FusionRecipeDef, id, field, SchemaErrorKind.RuleInvariantViolation, material,
                        "융합 결과 몬스터는 융합 재료가 될 수 없습니다 (RD-18 §16.2)."));
        }

        /// <summary>
        /// 선택 희생 범위, 몬스터 도메인 효과의 참조 위치·권한·단일 참조, 비례 피해·전투 상한의 위치 (RD-18 §6.3).
        /// <paramref name="requireUse"/>는 몬스터 도메인 이름을 받아 미참조 효과를 오류로 볼지 정한다.
        /// </summary>
        internal static void Validate(
            IReadOnlyDictionary<string, DataRow> cards,
            IReadOnlyDictionary<string, DataRow> monsters,
            IReadOnlyDictionary<string, DataRow> effects,
            Func<string, bool> requireUse,
            List<DataValidationError> errors,
            IReadOnlyDictionary<string, DataRow> relics = null,
            IReadOnlyDictionary<string, DataRow> nodeBuffs = null,
            IReadOnlyDictionary<string, DataRow> floorEffects = null,
            IReadOnlyDictionary<string, DataRow> enemies = null,
            IReadOnlyDictionary<string, DataRow> bossPatterns = null)
        {
            var refs = new Dictionary<string, List<(string table, string sourceId, string field, string position)>>(StringComparer.Ordinal);
            void AddRef(string effectId, (string, string, string, string) where)
            {
                if (!refs.TryGetValue(effectId, out var list)) refs[effectId] = list = new List<(string, string, string, string)>();
                list.Add(where);
            }
            foreach (var kv in monsters)
                foreach (var (field, effectId) in MonsterEffectFields(kv.Value))
                    if (!DataSchemaValidator.IsApprovedHandlerId(effectId)) AddRef(effectId, (SchemaTableNames.AllyMonsterDef, kv.Key, field, "monster"));
            foreach (var kv in cards)
            {
                var fields = CardEffectFields(kv.Value);
                bool leads = fields.Count > 0 && fields[0].id == Sacrifice;
                for (int i = 0; i < fields.Count; i++)
                    if (!DataSchemaValidator.IsApprovedHandlerId(fields[i].id))
                        AddRef(fields[i].id, (SchemaTableNames.CardDef, kv.Key, fields[i].field, leads && i > 0 ? "follow" : "card"));
            }
            var sacrificeOnly = new HashSet<string>(refs.Where(kv => kv.Value.Any(r => r.position == "follow")).Select(kv => kv.Key), StringComparer.Ordinal);
            foreach (var kv in effects)
                if (CompositeEffectSchema.UsesSacrificeReservedSlot(kv.Value)) sacrificeOnly.Add(kv.Key);

            void Error(string table, string id, string field, SchemaErrorKind kind, string actual, string reason) =>
                errors.Add(new DataValidationError(table, id, field, kind, actual ?? "", reason));

            // 선택 희생 범위 (SCHEMA-02, RD08-S09)
            foreach (var kv in cards)
            {
                string id = kv.Key;
                var row = kv.Value;
                bool leads = LeadsWithSacrificeArray(row);
                bool hasMin = row.ContainsColumn("sacrificeMin"), hasMax = row.ContainsColumn("sacrificeMax");
                bool monsterCard = row.Str("kind") == "Monster";
                if (monsterCard && leads && !(hasMin && hasMax))
                    Error(SchemaTableNames.CardDef, id, "sacrificeMin", SchemaErrorKind.MissingRequiredField, "",
                        "Sacrifice로 시작하는 몬스터 카드는 sacrificeMin·sacrificeMax가 필수입니다 (RD08-S09).");
                if (!hasMin && !hasMax) continue;
                foreach (var (field, present) in new[] { ("sacrificeMin", hasMin), ("sacrificeMax", hasMax) })
                {
                    if (!present)
                        Error(SchemaTableNames.CardDef, id, field, SchemaErrorKind.MissingRequiredField, "", "sacrificeMin과 sacrificeMax는 함께 지정해야 합니다.");
                    else if (!TryIntField(row, field, out int v) || v < 0)
                    {
                        row.TryGetRaw(field, out object raw);
                        Error(SchemaTableNames.CardDef, id, field, SchemaErrorKind.InvalidType, raw?.ToString() ?? "null", "0 이상 정수여야 합니다.");
                    }
                }
                if (!leads)
                    Error(SchemaTableNames.CardDef, id, "sacrificeMin", SchemaErrorKind.ForbiddenField, "",
                        "희생 범위는 effectIds[0]이 Sacrifice인 카드만 가질 수 있습니다 (RD-18 §6.3).");
                if (TryIntField(row, "sacrificeMin", out int lo) && TryIntField(row, "sacrificeMax", out int hi) && lo >= 0)
                {
                    if (lo > hi) Error(SchemaTableNames.CardDef, id, "sacrificeMin", SchemaErrorKind.OutOfRange, lo.ToString(), "sacrificeMin은 sacrificeMax 이하여야 합니다.");
                    if (hi < 1) Error(SchemaTableNames.CardDef, id, "sacrificeMax", SchemaErrorKind.OutOfRange, hi.ToString(), "1 이상이어야 합니다.");
                    if (lo == 0 && !monsterCard) Error(SchemaTableNames.CardDef, id, "sacrificeMin", SchemaErrorKind.RuleInvariantViolation, "0", "최소 희생 0은 몬스터 카드만 허용됩니다.");
                }
            }

            // 몬스터 카드의 희생 후속 효과는 그 몬스터 도메인 소유여야 한다 (P-3 연결)
            foreach (var kv in cards)
            {
                var fields = CardEffectFields(kv.Value);
                if (kv.Value.Str("kind") != "Monster" || fields.Count == 0 || fields[0].id != Sacrifice) continue;
                string owner = MonsterOwner(kv.Value.TryGetRaw("monsterId", out object raw) ? raw as string : null);
                foreach (var (field, effectId) in fields.Skip(1))
                    if (!DataSchemaValidator.IsApprovedHandlerId(effectId) && (owner == null || EffectOwner(effectId) != owner))
                        Error(SchemaTableNames.CardDef, kv.Key, field, SchemaErrorKind.RuleInvariantViolation, effectId,
                            $"몬스터 카드의 희생 후속 효과 '{effectId}'는 그 몬스터 도메인({owner ?? "없음"}) 소유여야 합니다 (RD-18 §6.3).");
            }

            foreach (var kv in refs)
            {
                string effectId = kv.Key;
                string owner = EffectOwner(effectId);
                foreach (var (table, sourceId, field, position) in kv.Value)
                {
                    var row = table == SchemaTableNames.AllyMonsterDef ? monsters[sourceId] : cards[sourceId];
                    string classId = row.TryGetRaw("classId", out object rawClass) ? rawClass as string : null;
                    if (table == SchemaTableNames.AllyMonsterDef)
                    {
                        if (owner != null && ClassCardDomains.Contains(owner))
                            Error(table, sourceId, field, SchemaErrorKind.RuleInvariantViolation, effectId, $"클래스 카드 도메인 효과 '{effectId}'는 카드만 참조할 수 있습니다 (RD-18 §6.2·§6.3).");
                        if (owner != null && MonsterDomainClasses.TryGetValue(owner, out string requiredClass) && classId != requiredClass)
                            Error(table, sourceId, field, SchemaErrorKind.RuleInvariantViolation, effectId, $"'{effectId}'는 {requiredClass} 아군 몬스터만 사용할 수 있습니다 (RD-18 §6.3).");
                        if (sacrificeOnly.Contains(effectId))
                            Error(table, sourceId, field, SchemaErrorKind.RuleInvariantViolation, effectId, $"희생 전용 효과 '{effectId}'는 아군 몬스터가 참조할 수 없습니다 (RD-18 §6.3).");
                        if (effects.TryGetValue(effectId, out DataRow effect))
                        {
                            string classCode = DataSchemaContentRules.ClassCode(classId ?? "");
                            var abilities = CompositeEffectSchema.StepAbilities(effect).ToList();
                            if (effect.Str("kind") == "Heal") abilities.Add(ClassAbility.CombatHeal);
                            foreach (ClassAbility ability in abilities.Distinct())
                                if (!ClassAbilityRules.Allows(classCode, ability))
                                    Error(table, sourceId, field, SchemaErrorKind.RuleInvariantViolation, effectId,
                                        ability == ClassAbility.CombatHeal
                                            ? $"클래스 '{classCode}' 아군은 효과 '{effectId}'의 전투 중 전용 회복을 가질 수 없습니다 (RD-08 H02 / T8-24)."
                                            : $"클래스 '{classCode}' 아군은 효과 '{effectId}'의 전용 능력 '{ability}'를 가질 수 없습니다 (RD-08 §4.1).");
                            if (IsReviveTriggerEffect(effect) && classId != "CLASS.HOL")
                                Error(table, sourceId, field, SchemaErrorKind.RuleInvariantViolation, effectId,
                                    $"부활 이벤트 수신 트리거 효과 '{effectId}'는 CLASS.HOL 아군 몬스터만 참조할 수 있습니다 (RD08-R06, RD-08 §4.3 G2).");
                            if (effectId == ValkyrieBundleEffectId && sourceId != ValkyrieMonsterId)
                                Error(table, sourceId, field, SchemaErrorKind.RuleInvariantViolation, effectId,
                                    $"F21 효과 '{ValkyrieBundleEffectId}'는 공식 발키리({ValkyrieMonsterId})만 참조할 수 있습니다 (RD-18 §6.9 FIX-02).");
                        }
                    }
                    else
                    {
                        if (IsMonsterDomain(owner))
                        {
                            string monsterId = row.TryGetRaw("monsterId", out object rawMonster) ? rawMonster as string : null;
                            bool linked = position == "follow" && row.Str("kind") == "Monster" && MonsterOwner(monsterId) == owner;
                            if (!linked)
                                Error(table, sourceId, field, SchemaErrorKind.RuleInvariantViolation, effectId,
                                    $"몬스터 도메인 효과 '{effectId}'는 그 도메인 몬스터 소환 카드의 Sacrifice 뒤에서만 참조할 수 있습니다 (RD-18 §6.3).");
                        }
                        if (effects.TryGetValue(effectId, out DataRow cardEffect) && IsReviveTriggerEffect(cardEffect))
                            Error(table, sourceId, field, SchemaErrorKind.RuleInvariantViolation, effectId,
                                $"부활 이벤트 수신 트리거 효과 '{effectId}'는 CLASS.HOL 아군 몬스터만 참조할 수 있습니다 (RD08-R06, RD-08 §4.3 G2).");
                    }
                }
                if (effects.TryGetValue(effectId, out DataRow monsterOnly) && IsMonsterOnlyEffect(monsterOnly))
                    foreach (var (table, sourceId, field, position) in kv.Value)
                    {
                        if (position != "monster")
                            Error(table, sourceId, field, SchemaErrorKind.RuleInvariantViolation, effectId,
                                $"몬스터 특성 전용 효과 '{effectId}'는 같은 클래스 몬스터 도메인의 아군 몬스터만 참조할 수 있습니다 (RD-18 §6.3·§6.5 FIX-05).");
                        else if (monsterOnly.ContainsColumn("originalCardCombatLimit") && monsters[sourceId].Str("kind") != "Normal")
                            Error(table, sourceId, field, SchemaErrorKind.RuleInvariantViolation, effectId,
                                $"원본 카드 전투 한도 효과 '{effectId}'는 일반(Normal) 몬스터 특성만 될 수 있습니다 (RD-18 §6.3).");
                    }
                if (IsMonsterDomain(owner) && kv.Value.Count > 1)
                    Error(SchemaTableNames.EffectDef, effectId, "references", SchemaErrorKind.RuleInvariantViolation,
                        string.Join(", ", kv.Value.Select(r => $"{r.table}/{r.sourceId}.{r.field}")), "몬스터 특성 효과는 한 곳에서만 참조합니다 (RD-18 §6.3).");
            }

            foreach (var kv in effects)
            {
                string effectId = kv.Key;
                var row = kv.Value;
                string owner = EffectOwner(effectId);
                refs.TryGetValue(effectId, out var found);
                found = found ?? new List<(string, string, string, string)>();
                if (IsMonsterDomain(owner) && found.Count == 0 && requireUse(owner))
                    Error(SchemaTableNames.EffectDef, effectId, "references", SchemaErrorKind.RuleInvariantViolation, "", "어디에서도 참조되지 않는 몬스터 특성 효과입니다 (RD-18 §6.3).");
                if (row.ContainsColumn("amountPerSacrifice") && found.Any(r => r.position != "follow"))
                    Error(SchemaTableNames.EffectDef, effectId, "amountPerSacrifice", SchemaErrorKind.RuleInvariantViolation, "", "카드의 Sacrifice 뒤 효과만 가질 수 있습니다 (RD-18 §6.3).");
                if (IsMonsterOnlyEffect(row) && !IsMonsterDomain(owner))
                    Error(SchemaTableNames.EffectDef, effectId, row.ContainsColumn("originalCardCombatLimit") ? "originalCardCombatLimit" : "kind",
                        SchemaErrorKind.RuleInvariantViolation, owner ?? "", "몬스터 특성 전용 효과는 몬스터 도메인이 소유해야 합니다 (RD-18 §6.5 FIX-05).");
                if (row.ContainsColumn("entityCombatLimit") && (!IsMonsterDomain(owner) || found.Any(r => r.position != "monster")))
                    Error(SchemaTableNames.EffectDef, effectId, "entityCombatLimit", SchemaErrorKind.RuleInvariantViolation, "", "아군 몬스터가 참조하는 특성 효과만 가질 수 있습니다 (RD-18 §6.3).");
            }

            // FIX-05 (IMP-040B PM-FIX-01 · IMP-040D D-3): 7개 공식 효과 참조 테이블 중 비몬스터·비카드 5개 테이블에서
            // 몬스터 전용 효과(entityCombatLimit 포함)·몬스터 도메인(EFF.MON.*)·부활 이벤트 수신 트리거 참조를 전면 거부한다.
            foreach (var (table, sourceRows) in new[]
                     {
                         (SchemaTableNames.RelicDef, relics),
                         (SchemaTableNames.NodeBuffDef, nodeBuffs),
                         (SchemaTableNames.FloorEffectDef, floorEffects),
                         (SchemaTableNames.EnemyDef, enemies),
                         (SchemaTableNames.BossPatternDef, bossPatterns),
                     })
            {
                if (sourceRows == null) continue;
                foreach (var kv in sourceRows)
                {
                    if (!kv.Value.TryGetRaw("effectId", out object raw) || !(raw is string effectId) || string.IsNullOrWhiteSpace(effectId))
                        continue;
                    bool hasEffect = effects.TryGetValue(effectId, out DataRow effect);
                    string owner = EffectOwner(effectId);
                    if (hasEffect && (IsMonsterOnlyEffect(effect) || effect.ContainsColumn("entityCombatLimit")))
                        Error(table, kv.Key, "effectId", SchemaErrorKind.RuleInvariantViolation, effectId,
                            $"몬스터 특성 전용 효과 '{effectId}'는 같은 클래스 몬스터 도메인의 아군 몬스터만 참조할 수 있습니다 (RD-18 §6.3·§6.5·§6.9 FIX-05).");
                    else if (IsMonsterDomain(owner))
                        Error(table, kv.Key, "effectId", SchemaErrorKind.RuleInvariantViolation, effectId,
                            $"몬스터 도메인 효과 '{effectId}'는 아군 몬스터(또는 소환 카드의 Sacrifice 뒤)만 참조할 수 있습니다 (RD-18 §6.3·§6.9 FIX-05).");
                    if (hasEffect && IsReviveTriggerEffect(effect))
                        Error(table, kv.Key, "effectId", SchemaErrorKind.RuleInvariantViolation, effectId,
                            $"부활 이벤트 수신 트리거 효과 '{effectId}'는 CLASS.HOL 아군 몬스터만 참조할 수 있습니다 (RD08-R06, RD-08 §4.3 G2).");
                }
            }
        }
    }
}
