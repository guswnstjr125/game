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
            List<DataValidationError> errors)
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
                        }
                    }
                    else if (IsMonsterDomain(owner))
                    {
                        string monsterId = row.TryGetRaw("monsterId", out object rawMonster) ? rawMonster as string : null;
                        bool linked = position == "follow" && row.Str("kind") == "Monster" && MonsterOwner(monsterId) == owner;
                        if (!linked)
                            Error(table, sourceId, field, SchemaErrorKind.RuleInvariantViolation, effectId,
                                $"몬스터 도메인 효과 '{effectId}'는 그 도메인 몬스터 소환 카드의 Sacrifice 뒤에서만 참조할 수 있습니다 (RD-18 §6.3).");
                    }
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
                if (row.ContainsColumn("entityCombatLimit") && (!IsMonsterDomain(owner) || found.Any(r => r.position != "monster")))
                    Error(SchemaTableNames.EffectDef, effectId, "entityCombatLimit", SchemaErrorKind.RuleInvariantViolation, "", "아군 몬스터가 참조하는 특성 효과만 가질 수 있습니다 (RD-18 §6.3).");
            }
        }
    }
}
