using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>
    /// RD-18 §6.16 공식 이벤트 EventDef 8종·칸 템플릿 MapSlotTemplate 45칸 정적 데이터 계약 (IMP-043B, 사용자 승인 D-01~05·FIX-01~07).
    /// 전체 카탈로그 검증(<see cref="DataSchemaValidator"/>)과 staging 검증(<see cref="CatalogStagingValidator"/>)이 함께 쓴다.
    /// Python tools/check_catalog_staging.py의 event_row_errors·map_slot_row_errors와 같은 판정이다.
    /// <list type="bullet">
    /// <item>EventDef.choices는 선택지 3개의 선언 구조다. 조건 → 비용 → 효과 순서이며 실행은 기존 OfficialEventFlow가 한다 (D-02).</item>
    /// <item>MapSlotTemplate.kind의 RestOrEvent는 1층 P3·P4·P6, 2~5층 P3·P4의 랜덤 칸 11개에만 쓴다 (D-01).</item>
    /// <item>신규 EffectDef·PoolDef 행은 없다 (D-05). 제품 실행 경로 연결은 IMP-044다 (D-04).</item>
    /// </list>
    /// </summary>
    public static class RunEventDataSchema
    {
        internal const string RunEventDomain = "run-events.xlsx";
        /// <summary>공식 행 정확값·등록·존재 오류 사유의 공통 표식. 구조 오류(<see cref="StructTag"/>)와 구분한다.</summary>
        internal const string ExactTag = "공식 이벤트·칸";
        internal const string StructTag = "RD-18 §6.16";
        internal const string RestOrEventKind = "RestOrEvent";
        internal const string FloorToken = "{floor}";

        private static readonly string[] EventFields = { "id", "displayName", "kind", "eligibleFloors", "weight", "choices" };
        private static readonly string[] BloodAltarExtraFields = { "nodeBuffPoolId", "option1HpCost" };
        private static readonly string[] SlotFields = { "id", "displayName", "kind", "floor", "position", "encounterId" };

        // ---------- 선언 구조 어휘 ----------

        private enum P { PosInt, NegInt, Bool, Pool, Card, Encounter, Effects, Outcomes, Options, FloorValues }

        private sealed class OpSpec
        {
            public bool Condition, Cost, Effect;
            public Dictionary<string, P> Keys;
        }

        private static OpSpec Op(string where, params (string key, P type)[] keys) => new OpSpec
        {
            Condition = where.Contains("C"), Cost = where.Contains("K"), Effect = where.Contains("E"),
            Keys = keys.ToDictionary(k => k.key, k => k.type, StringComparer.Ordinal),
        };

        private static readonly Dictionary<string, OpSpec> Ops = new Dictionary<string, OpSpec>(StringComparer.Ordinal)
        {
            ["MaxHpAtLeast"] = Op("C", ("value", P.PosInt)),
            ["CurrentHpAtLeast"] = Op("C", ("value", P.PosInt)),
            ["GoldAtLeast"] = Op("C", ("value", P.PosInt)),
            ["RunDeckAtLeast"] = Op("C", ("value", P.PosInt)),
            ["ClassCardCandidates"] = Op("C", ("count", P.PosInt)),
            ["RelicCandidate"] = Op("C", ("poolId", P.Pool)),
            ["NodeBuffCandidate"] = Op("C", ("poolId", P.Pool)),
            ["EncounterAvailable"] = Op("C", ("encounterId", P.Encounter)),
            ["MaxHpDelta"] = Op("K", ("value", P.NegInt)),
            ["CurrentHpLoss"] = Op("KE", ("value", P.PosInt)),
            ["GoldPay"] = Op("K", ("value", P.PosInt)),
            ["RemoveRunCard"] = Op("K", ("count", P.PosInt)),
            ["ClassCardChoice"] = Op("E", ("count", P.PosInt), ("skippable", P.Bool)),
            ["RandomClassCard"] = Op("E", ("count", P.PosInt)),
            ["AddCurse"] = Op("E", ("cardId", P.Card)),
            ["GainRelic"] = Op("E", ("poolId", P.Pool)),
            ["GainNodeBuff"] = Op("E", ("poolId", P.Pool)),
            ["GainGold"] = Op("E", ("value", P.PosInt), ("valueByFloor", P.FloorValues)),
            ["HealRequest"] = Op("E", ("value", P.PosInt)),
            ["Branch"] = Op("E", ("outcomes", P.Outcomes)),
            ["ChooseOne"] = Op("E", ("options", P.Options)),
            ["SpecialBattle"] = Op("E", ("encounterId", P.Encounter), ("victoryEffects", P.Effects)),
        };

        // ---------- 공식 정본 (RD-12 §7.2 · RD-21 §18) ----------

        private sealed class EventSpec
        {
            public string DisplayName;
            public string Kind;
            public int[] Floors;
            public int Weight;
            public string ChoicesJson;
        }

        private static string J(string singleQuoted) => singleQuoted.Replace('\'', '"');

        private const string Leave = "{'option':3,'conditions':[],'costs':[],'effects':[]}";
        private const string ClassChoice3 = "{'op':'ClassCardChoice','count':3,'skippable':true}";

        /// <summary>공식 이벤트 8종. Python OFFICIAL_EVENTS와 같은 JSON 정본이다 (FIX-05).</summary>
        private static readonly Dictionary<string, EventSpec> OfficialEvents = new Dictionary<string, EventSpec>(StringComparer.Ordinal)
        {
            ["EVT_DEVIL_PACT"] = new EventSpec
            {
                DisplayName = "악마 계약", Kind = "Standard", Floors = new[] { 1, 2, 3, 4, 5 }, Weight = 14,
                ChoicesJson = J("[{'option':1,'conditions':[{'op':'MaxHpAtLeast','value':30},{'op':'ClassCardCandidates','count':3}],"
                    + "'costs':[{'op':'MaxHpDelta','value':-8}],'effects':[" + ClassChoice3 + "]},"
                    + "{'option':2,'conditions':[{'op':'RelicCandidate','poolId':'POOL.RELIC.NORMAL'}],'costs':[],'effects':["
                    + "{'op':'Branch','outcomes':[{'weight':50,'effects':[{'op':'AddCurse','cardId':'CUR_002'}]},{'weight':50,'effects':[{'op':'AddCurse','cardId':'CUR_004'}]}]},"
                    + "{'op':'GainRelic','poolId':'POOL.RELIC.NORMAL'}]}," + Leave + "]"),
            },
            ["EVT_BLOOD_ALTAR"] = new EventSpec
            {
                DisplayName = "피의 제단", Kind = "BloodAltar", Floors = new[] { 1, 2, 3, 4, 5 }, Weight = 14,
                ChoicesJson = J("[{'option':1,'conditions':[{'op':'NodeBuffCandidate','poolId':'POOL.NODE_BUFF'},{'op':'CurrentHpAtLeast','value':8}],"
                    + "'costs':[{'op':'CurrentHpLoss','value':8}],'effects':[{'op':'GainNodeBuff','poolId':'POOL.NODE_BUFF'}]},"
                    + "{'option':2,'conditions':[{'op':'NodeBuffCandidate','poolId':'POOL.NODE_BUFF'},{'op':'RunDeckAtLeast','value':1}],"
                    + "'costs':[{'op':'RemoveRunCard','count':1}],'effects':[{'op':'GainNodeBuff','poolId':'POOL.NODE_BUFF'}]}," + Leave + "]"),
            },
            ["EVT_CURSED_CHEST"] = new EventSpec
            {
                DisplayName = "저주 상자", Kind = "Standard", Floors = new[] { 1, 2, 3, 4, 5 }, Weight = 14,
                ChoicesJson = J("[{'option':1,'conditions':[{'op':'RelicCandidate','poolId':'POOL.RELIC.NORMAL'}],'costs':[],'effects':["
                    + "{'op':'GainRelic','poolId':'POOL.RELIC.NORMAL'},"
                    + "{'op':'Branch','outcomes':[{'weight':40,'effects':[{'op':'AddCurse','cardId':'CUR_003'}]},{'weight':60,'effects':[]}]}]},"
                    + "{'option':2,'conditions':[],'costs':[],'effects':[{'op':'GainGold','value':20}]}," + Leave + "]"),
            },
            ["EVT_SOUL_PRISON"] = new EventSpec
            {
                DisplayName = "영혼 감옥", Kind = "SpecialCombat", Floors = new[] { 1, 2, 3, 4, 5 }, Weight = 14,
                ChoicesJson = J("[{'option':1,'conditions':[{'op':'ClassCardCandidates','count':3},{'op':'EncounterAvailable','encounterId':'ENC.F{floor}.N3'}],"
                    + "'costs':[],'effects':[{'op':'Branch','outcomes':[{'weight':50,'effects':[" + ClassChoice3 + "]},"
                    + "{'weight':50,'effects':[{'op':'SpecialBattle','encounterId':'ENC.F{floor}.N3','victoryEffects':["
                    + ClassChoice3 + ",{'op':'GainGold','valueByFloor':[8,12,16,20,24]},{'op':'HealRequest','value':3}]}]}]}]},"
                    + "{'option':2,'conditions':[],'costs':[],'effects':[{'op':'HealRequest','value':12}]}," + Leave + "]"),
            },
            ["EVT_WANDER_MERCHANT"] = new EventSpec
            {
                DisplayName = "방랑 상인", Kind = "Standard", Floors = new[] { 1, 4, 5 }, Weight = 22,
                ChoicesJson = J("[{'option':1,'conditions':[{'op':'GoldAtLeast','value':20},{'op':'ClassCardCandidates','count':3}],"
                    + "'costs':[{'op':'GoldPay','value':20}],'effects':[" + ClassChoice3 + "]},"
                    + "{'option':2,'conditions':[{'op':'CurrentHpAtLeast','value':4},{'op':'ClassCardCandidates','count':1}],"
                    + "'costs':[{'op':'CurrentHpLoss','value':4}],'effects':[{'op':'RandomClassCard','count':1}]}," + Leave + "]"),
            },
            ["EVT_FORGOTTEN_SHRINE"] = new EventSpec
            {
                DisplayName = "잊힌 제단", Kind = "Standard", Floors = new[] { 1, 2 }, Weight = 22,
                ChoicesJson = J("[{'option':1,'conditions':[],'costs':[],'effects':[{'op':'HealRequest','value':12}]},"
                    + "{'option':2,'conditions':[{'op':'RunDeckAtLeast','value':1}],'costs':[{'op':'RemoveRunCard','count':1}],"
                    + "'effects':[{'op':'GainGold','value':15}]}," + Leave + "]"),
            },
            ["EVT_DARK_WAGER"] = new EventSpec
            {
                DisplayName = "어둠의 내기", Kind = "Standard", Floors = new[] { 2, 3, 5 }, Weight = 22,
                ChoicesJson = J("[{'option':1,'conditions':[],'costs':[],'effects':[{'op':'Branch','outcomes':["
                    + "{'weight':50,'effects':[{'op':'ChooseOne','options':[[{'op':'HealRequest','value':16}],[{'op':'GainGold','value':20}]]}]},"
                    + "{'weight':50,'effects':[{'op':'CurrentHpLoss','value':10}]}]}]},"
                    + "{'option':2,'conditions':[{'op':'ClassCardCandidates','count':1}],'costs':[],'effects':[{'op':'Branch','outcomes':["
                    + "{'weight':50,'effects':[{'op':'RandomClassCard','count':1}]},{'weight':50,'effects':[{'op':'AddCurse','cardId':'CUR_002'}]}]}]},"
                    + Leave + "]"),
            },
            ["EVT_GRAVE_WHISPER"] = new EventSpec
            {
                DisplayName = "묘지의 속삭임", Kind = "Standard", Floors = new[] { 3, 4 }, Weight = 22,
                ChoicesJson = J("[{'option':1,'conditions':[{'op':'ClassCardCandidates','count':3}],'costs':[],"
                    + "'effects':[{'op':'AddCurse','cardId':'CUR_005'}," + ClassChoice3 + "]},"
                    + "{'option':2,'conditions':[],'costs':[],'effects':[{'op':'HealRequest','value':10}]}," + Leave + "]"),
            },
        };

        public static IReadOnlyCollection<string> OfficialEventIds => OfficialEvents.Keys;

        /// <summary>공식 이벤트 정본 choices JSON (테스트·IMP-044 인계 대조용).</summary>
        public static string OfficialChoicesJson(string eventId) =>
            OfficialEvents.TryGetValue(eventId, out var spec) ? spec.ChoicesJson : null;

        public static IReadOnlyList<int> OfficialEligibleFloors(string eventId) =>
            OfficialEvents.TryGetValue(eventId, out var spec) ? spec.Floors : null;

        public static int OfficialWeight(string eventId) =>
            OfficialEvents.TryGetValue(eventId, out var spec) ? spec.Weight : 0;

        // ---------- 공식 칸 템플릿 ----------

        /// <summary>층·위치별 공식 칸 유형 (D-01). 1층 P6은 RestOrEvent, 2~5층 P6은 Shop이다.</summary>
        public static string OfficialSlotKind(int floor, int position)
        {
            switch (position)
            {
                case 1: case 2: case 7: return "Battle";
                case 5: return "Elite";
                case 8: return "Rest";
                case 9: return "Boss";
                case 3: case 4: return RestOrEventKind;
                case 6: return floor == 1 ? RestOrEventKind : "Shop";
                default: return null;
            }
        }

        /// <summary>층·위치별 공식 encounterId. 비전투 칸은 null.</summary>
        public static string OfficialSlotEncounter(int floor, int position)
        {
            switch (position)
            {
                case 1: return $"ENC.F{floor}.N1";
                case 2: return $"ENC.F{floor}.N2";
                case 7: return $"ENC.F{floor}.N3";
                case 5: return $"ENC.F{floor}.E1";
                case 9: return $"ENC.F{floor}.B1";
                default: return null;
            }
        }

        public static string OfficialSlotId(int floor, int position) => $"NODE.F{floor}.P{position}";

        public static string OfficialSlotDisplayName(int floor, int position) => $"{floor}층 {position}번 칸 템플릿";

        public static bool IsRestOrEventPosition(int floor, int position) => OfficialSlotKind(floor, position) == RestOrEventKind;

        public static IEnumerable<string> OfficialSlotIds()
        {
            for (int f = 1; f <= SchemaInvariants.FloorCount; f++)
                for (int p = 1; p <= SchemaInvariants.NodesPerFloor; p++)
                    yield return OfficialSlotId(f, p);
        }

        // ---------- 공통 도우미 ----------

        private static void Add(List<DataValidationError> errors, string table, string id, string field, SchemaErrorKind kind, string actual, string reason) =>
            errors.Add(new DataValidationError(table, id, field, kind, actual, reason));

        private static string Describe(object raw)
        {
            if (raw == null) return "null";
            if (raw is bool b) return b ? "true" : "false";
            if (raw is double d) return d.ToString(CultureInfo.InvariantCulture);
            if (raw is long l) return l.ToString(CultureInfo.InvariantCulture);
            if (raw is IReadOnlyList<object> list) return "[" + string.Join(", ", list.Select(Describe)) + "]";
            if (raw is IReadOnlyDictionary<string, object> map) return "{" + string.Join(", ", map.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + ":" + Describe(kv.Value))) + "}";
            return raw.ToString();
        }

        internal static bool TryInt(object raw, out long value)
        {
            value = 0;
            if (raw is long l) { value = l; return true; }
            if (raw is int i) { value = i; return true; }
            if (raw is double d && !double.IsNaN(d) && !double.IsInfinity(d) && Math.Floor(d) == d && d >= int.MinValue && d <= int.MaxValue)
            {
                value = (long)d;
                return true;
            }
            return false;
        }

        /// <summary>JSON 값 비교. 객체 키 순서는 무시하고 배열 순서와 자료형(불리언≠수)을 구분한다.</summary>
        internal static bool JsonEquals(object a, object b)
        {
            if (a == null || b == null) return a == null && b == null;
            if (a is bool ab) return b is bool bb && ab == bb;
            if (b is bool) return false;
            if (TryInt(a, out long ai) && TryInt(b, out long bi)) return ai == bi;
            if (a is string sa) return b is string sb && string.Equals(sa, sb, StringComparison.Ordinal);
            if (a is IReadOnlyList<object> la)
            {
                if (!(b is IReadOnlyList<object> lb) || la.Count != lb.Count) return false;
                for (int k = 0; k < la.Count; k++)
                    if (!JsonEquals(la[k], lb[k])) return false;
                return true;
            }
            if (a is IReadOnlyDictionary<string, object> da)
            {
                if (!(b is IReadOnlyDictionary<string, object> db) || da.Count != db.Count) return false;
                foreach (var kv in da)
                    if (!db.TryGetValue(kv.Key, out object v) || !JsonEquals(kv.Value, v)) return false;
                return true;
            }
            return false;
        }

        // ---------- EventDef ----------

        /// <summary>
        /// EventDef 행 하나를 검증한다. 필드가 있으면 자료형·선언 구조를 모든 문맥에서 보고, checkOfficial이면 필수·정확값·승인 열·미등록 ID를 강제한다.
        /// refs에는 정적 참조(필드 경로, 대상 ID, 종류)를 발생 횟수 단위로 담는다. ENC.F{floor}.N3는 적격 층으로 펼친다.
        /// </summary>
        public static void ValidateEventRow(string id, DataRow row, bool checkOfficial, List<DataValidationError> errors,
            List<(string field, string targetId, StaticContentKind kind)> refs)
        {
            const string T = SchemaTableNames.EventDef;
            OfficialEvents.TryGetValue(id, out var spec);
            if (checkOfficial && spec == null) // 접두어와 무관하게 공식 8종 밖 ID는 모두 거부한다 (EventDef 전체 수량 불변량이 따로 없다)
                Add(errors, T, id, "id", SchemaErrorKind.UnsupportedContent, id, $"{ExactTag} 8종에 등록되지 않은 EventDef ID입니다 (융합 성소 등 MVP 제외, RD-18 §6.16).");

            List<int> floors = null;
            if (row.ContainsColumn("eligibleFloors"))
                DataSchemaValidator.TryReadDistinctIntArray(T, id, row, "eligibleFloors", 1, SchemaInvariants.FloorCount, errors, out floors);
            else if (checkOfficial)
                Add(errors, T, id, "eligibleFloors", SchemaErrorKind.MissingRequiredField, "null", "공식 EventDef는 eligibleFloors가 필수입니다 (RD-18 §6.16).");

            if (row.TryGetRaw("weight", out object rawWeight))
            {
                if (!TryInt(rawWeight, out long w))
                    Add(errors, T, id, "weight", SchemaErrorKind.InvalidType, Describe(rawWeight), "필드 'weight'는 정수여야 합니다.");
                else if (w < 1)
                    Add(errors, T, id, "weight", SchemaErrorKind.OutOfRange, w.ToString(CultureInfo.InvariantCulture), "필드 'weight'는 양의 정수여야 합니다 (RD-12 E01).");
            }
            else if (checkOfficial)
                Add(errors, T, id, "weight", SchemaErrorKind.MissingRequiredField, "null", "공식 EventDef는 weight가 필수입니다 (RD-18 §6.16).");

            if (row.TryGetRaw("choices", out object rawChoices))
                ValidateChoices(id, rawChoices, floors, errors, refs);
            else if (checkOfficial)
                Add(errors, T, id, "choices", SchemaErrorKind.MissingRequiredField, "null", "공식 EventDef는 choices가 필수입니다 (RD-18 §6.16).");

            if (row.Str("kind") == "BloodAltar" || id == "EVT_BLOOD_ALTAR")
                ValidateAltarCostConsistency(id, row, errors);

            if (!checkOfficial || spec == null) return;

            var allowed = new HashSet<string>(EventFields, StringComparer.Ordinal);
            if (spec.Kind == "BloodAltar")
                foreach (string f in BloodAltarExtraFields) allowed.Add(f);
            foreach (string col in row.Columns)
                if (!allowed.Contains(col))
                    Add(errors, T, id, col, SchemaErrorKind.UnsupportedContent, col, $"{ExactTag} EventDef 승인 열 밖 필드입니다 (RD-18 §6.16).");
            if (spec.Kind == "BloodAltar")
            {
                foreach (string f in BloodAltarExtraFields)
                    if (!row.ContainsColumn(f))
                        Add(errors, T, id, f, SchemaErrorKind.MissingRequiredField, "null", $"{ExactTag} 피의 제단은 '{f}'가 필수입니다 (RD-18 §8·§6.16).");
                if (row.TryGetRaw("nodeBuffPoolId", out object nb) && !(nb is string nbs && nbs == SchemaInvariants.NodeBuffPoolId))
                    Add(errors, T, id, "nodeBuffPoolId", SchemaErrorKind.RuleInvariantViolation, Describe(nb), $"{ExactTag} 피의 제단 nodeBuffPoolId는 {SchemaInvariants.NodeBuffPoolId}여야 합니다.");
            }

            if (row.Str("displayName") != spec.DisplayName)
                Add(errors, T, id, "displayName", SchemaErrorKind.RuleInvariantViolation, row.Str("displayName"), $"{ExactTag} 표시명은 '{spec.DisplayName}'여야 합니다.");
            if (row.Str("kind") != spec.Kind)
                Add(errors, T, id, "kind", SchemaErrorKind.RuleInvariantViolation, row.Str("kind"), $"{ExactTag} 종류는 '{spec.Kind}'여야 합니다.");
            if (floors != null && !floors.SequenceEqual(spec.Floors))
                Add(errors, T, id, "eligibleFloors", SchemaErrorKind.RuleInvariantViolation, "[" + string.Join(",", floors) + "]",
                    $"{ExactTag} 적격 층은 [{string.Join(",", spec.Floors)}]이어야 합니다 (RD-12 §7.2).");
            if (row.TryGetRaw("weight", out object wRaw) && TryInt(wRaw, out long wv) && wv != spec.Weight)
                Add(errors, T, id, "weight", SchemaErrorKind.RuleInvariantViolation, wv.ToString(CultureInfo.InvariantCulture),
                    $"{ExactTag} 원시 가중치는 {spec.Weight}여야 합니다 (RD-18 §6.16 D-03).");
            if (rawChoices != null && !JsonEquals(rawChoices, Json.Parse(spec.ChoicesJson)))
                Add(errors, T, id, "choices", SchemaErrorKind.RuleInvariantViolation, "choices",
                    $"{ExactTag} 선택지 조건·비용·효과·순서·확률·참조가 RD-12 §7.2·RD-21 §18 정본과 다릅니다 (RD-18 §6.16 FIX-05).");
        }

        /// <summary>피의 제단 option1HpCost는 ① CurrentHpLoss 비용과 같아야 한다 (모든 문맥, 값 8 자체는 기존 DataSchemaValidator 규칙과 공식 choices 정확값이 강제).</summary>
        private static void ValidateAltarCostConsistency(string id, DataRow row, List<DataValidationError> errors)
        {
            if (!row.TryGetRaw("option1HpCost", out object oc) || !TryInt(oc, out long ocv)) return;
            if (!row.TryGetRaw("choices", out object raw) || !(raw is IReadOnlyList<object> list) || list.Count == 0) return;
            if (!(list[0] is IReadOnlyDictionary<string, object> c1) || !c1.TryGetValue("costs", out object costs) || !(costs is IReadOnlyList<object> cl)) return;
            long? loss = null;
            foreach (object s in cl)
                if (s is IReadOnlyDictionary<string, object> step && step.TryGetValue("op", out object op) && op as string == "CurrentHpLoss"
                    && step.TryGetValue("value", out object v) && TryInt(v, out long lv))
                    loss = lv;
            if (loss != ocv)
                Add(errors, SchemaTableNames.EventDef, id, "option1HpCost", SchemaErrorKind.RuleInvariantViolation, ocv.ToString(CultureInfo.InvariantCulture),
                    $"{StructTag}: 피의 제단 option1HpCost는 ① CurrentHpLoss 비용({(loss.HasValue ? loss.Value.ToString(CultureInfo.InvariantCulture) : "없음")})과 같아야 합니다.");
        }

        private static void ValidateChoices(string id, object raw, List<int> floors, List<DataValidationError> errors,
            List<(string field, string targetId, StaticContentKind kind)> refs)
        {
            const string T = SchemaTableNames.EventDef;
            if (!(raw is IReadOnlyList<object> list))
            {
                Add(errors, T, id, "choices", SchemaErrorKind.InvalidType, Describe(raw), "필드 'choices'는 선택지 객체 배열이어야 합니다 (RD-18 §6.16).");
                return;
            }
            if (list.Count != 3)
                Add(errors, T, id, "choices", SchemaErrorKind.OutOfRange, list.Count.ToString(CultureInfo.InvariantCulture), $"{StructTag}: 선택지는 정확히 3개(①·②·③ 떠나기)여야 합니다.");
            for (int i = 0; i < list.Count; i++)
            {
                string path = $"choices[{i}]";
                if (!(list[i] is IReadOnlyDictionary<string, object> choice))
                {
                    Add(errors, T, id, path, SchemaErrorKind.InvalidType, Describe(list[i]), "선택지는 객체여야 합니다.");
                    continue;
                }
                foreach (string key in choice.Keys)
                    if (key != "option" && key != "conditions" && key != "costs" && key != "effects")
                        Add(errors, T, id, $"{path}.{key}", SchemaErrorKind.UnsupportedContent, key, $"{StructTag}: 선택지 허용 키는 option·conditions·costs·effects입니다.");
                if (!choice.TryGetValue("option", out object opt) || !TryInt(opt, out long optNo) || optNo != i + 1)
                    Add(errors, T, id, $"{path}.option", SchemaErrorKind.RuleInvariantViolation, Describe(opt), $"{StructTag}: option은 순서대로 {i + 1}이어야 합니다.");
                int stepCount = 0;
                foreach (var (part, cond, cost, eff) in new[] { ("conditions", true, false, false), ("costs", false, true, false), ("effects", false, false, true) })
                {
                    if (!choice.TryGetValue(part, out object steps))
                    {
                        Add(errors, T, id, $"{path}.{part}", SchemaErrorKind.MissingRequiredField, "null", $"{StructTag}: 선택지에는 '{part}' 배열이 필요합니다 (빈 배열 허용).");
                        continue;
                    }
                    stepCount += ValidateSteps(id, $"{path}.{part}", steps, cond, cost, eff, floors, errors, refs, allowEmpty: true);
                }
                if (i == 2 && stepCount != 0)
                    Add(errors, T, id, path, SchemaErrorKind.RuleInvariantViolation, "③", $"{StructTag}: ③은 비용·효과 없는 실제 떠나기여야 합니다 (RD-12 §7.2 공통).");
                if (i < 2 && choice.TryGetValue("costs", out object cs) && choice.TryGetValue("effects", out object es)
                    && cs is IReadOnlyList<object> cl && es is IReadOnlyList<object> el && cl.Count + el.Count == 0)
                    Add(errors, T, id, path, SchemaErrorKind.RuleInvariantViolation, "empty", $"{StructTag}: ①·②는 비용 또는 효과가 있어야 합니다.");
            }
        }

        private static int ValidateSteps(string id, string path, object raw, bool condition, bool cost, bool effect, List<int> floors,
            List<DataValidationError> errors, List<(string field, string targetId, StaticContentKind kind)> refs, bool allowEmpty)
        {
            const string T = SchemaTableNames.EventDef;
            if (!(raw is IReadOnlyList<object> steps))
            {
                Add(errors, T, id, path, SchemaErrorKind.InvalidType, Describe(raw), "단계 목록은 배열이어야 합니다.");
                return 0;
            }
            if (!allowEmpty && steps.Count == 0)
                Add(errors, T, id, path, SchemaErrorKind.OutOfRange, "[]", $"{StructTag}: 단계 목록은 비어 있을 수 없습니다.");
            for (int k = 0; k < steps.Count; k++)
            {
                string sp = $"{path}[{k}]";
                if (!(steps[k] is IReadOnlyDictionary<string, object> step))
                {
                    Add(errors, T, id, sp, SchemaErrorKind.InvalidType, Describe(steps[k]), "단계는 객체여야 합니다.");
                    continue;
                }
                if (!step.TryGetValue("op", out object opRaw) || !(opRaw is string op) || !Ops.TryGetValue(op, out var spec))
                {
                    Add(errors, T, id, $"{sp}.op", SchemaErrorKind.InvalidEnum, Describe(opRaw), $"{StructTag}: 승인되지 않은 op입니다.");
                    continue;
                }
                if ((condition && !spec.Condition) || (cost && !spec.Cost) || (effect && !spec.Effect))
                {
                    Add(errors, T, id, $"{sp}.op", SchemaErrorKind.RuleInvariantViolation, op, $"{StructTag}: op '{op}'는 이 위치({path.Substring(path.LastIndexOf('.') + 1)})에 둘 수 없습니다.");
                    continue;
                }
                foreach (string key in step.Keys)
                    if (key != "op" && !spec.Keys.ContainsKey(key))
                        Add(errors, T, id, $"{sp}.{key}", SchemaErrorKind.UnsupportedContent, key, $"{StructTag}: op '{op}'의 허용 키가 아닙니다.");
                foreach (var kv in spec.Keys)
                {
                    bool optionalGold = op == "GainGold";
                    if (!step.TryGetValue(kv.Key, out object v))
                    {
                        if (!optionalGold)
                            Add(errors, T, id, $"{sp}.{kv.Key}", SchemaErrorKind.MissingRequiredField, "null", $"{StructTag}: op '{op}'에는 '{kv.Key}'가 필요합니다.");
                        continue;
                    }
                    ValidateParam(id, $"{sp}.{kv.Key}", kv.Value, v, floors, errors, refs);
                }
                if (op == "GainGold" && step.ContainsKey("value") == step.ContainsKey("valueByFloor"))
                    Add(errors, T, id, sp, SchemaErrorKind.RuleInvariantViolation, "GainGold", $"{StructTag}: GainGold는 value 또는 valueByFloor 중 하나만 가집니다.");
            }
            return steps.Count;
        }

        private static void ValidateParam(string id, string path, P type, object v, List<int> floors, List<DataValidationError> errors,
            List<(string field, string targetId, StaticContentKind kind)> refs)
        {
            const string T = SchemaTableNames.EventDef;
            switch (type)
            {
                case P.PosInt:
                case P.NegInt:
                    if (!TryInt(v, out long n))
                        Add(errors, T, id, path, SchemaErrorKind.InvalidType, Describe(v), "정수여야 합니다 (문자열·소수·불리언 금지).");
                    else if (type == P.PosInt ? n < 1 : n > -1)
                        Add(errors, T, id, path, SchemaErrorKind.OutOfRange, n.ToString(CultureInfo.InvariantCulture), type == P.PosInt ? "양의 정수여야 합니다." : "음의 정수여야 합니다.");
                    break;
                case P.Bool:
                    if (!(v is bool))
                        Add(errors, T, id, path, SchemaErrorKind.InvalidType, Describe(v), "JSON boolean이어야 합니다.");
                    break;
                case P.Pool:
                case P.Card:
                case P.Encounter:
                    if (!(v is string s) || string.IsNullOrWhiteSpace(s))
                    {
                        Add(errors, T, id, path, SchemaErrorKind.EmptyId, Describe(v), "참조 ID는 비어 있지 않은 문자열이어야 합니다.");
                        break;
                    }
                    if (type == P.Encounter && s.Contains(FloorToken))
                    {
                        if (s != "ENC.F" + FloorToken + ".N3")
                        {
                            Add(errors, T, id, path, SchemaErrorKind.RuleInvariantViolation, s, $"{StructTag}: 층 치환 참조는 ENC.F{{floor}}.N3만 허용합니다.");
                            break;
                        }
                        if (floors != null)
                            foreach (int f in floors)
                                refs?.Add(($"{path}[F{f}]", s.Replace(FloorToken, f.ToString(CultureInfo.InvariantCulture)), StaticContentKind.Encounter));
                        break;
                    }
                    if (s.Contains("{"))
                    {
                        Add(errors, T, id, path, SchemaErrorKind.RuleInvariantViolation, s, $"{StructTag}: 이 참조에는 치환 표기를 쓸 수 없습니다.");
                        break;
                    }
                    refs?.Add((path, s, type == P.Pool ? StaticContentKind.Pool : type == P.Card ? StaticContentKind.Card : StaticContentKind.Encounter));
                    break;
                case P.FloorValues:
                    if (!(v is IReadOnlyList<object> fv) || fv.Count != SchemaInvariants.FloorCount)
                    {
                        Add(errors, T, id, path, SchemaErrorKind.InvalidType, Describe(v), $"1~{SchemaInvariants.FloorCount}층 값 {SchemaInvariants.FloorCount}개의 정수 배열이어야 합니다.");
                        break;
                    }
                    for (int k = 0; k < fv.Count; k++)
                        ValidateParam(id, $"{path}[{k}]", P.PosInt, fv[k], floors, errors, refs);
                    break;
                case P.Effects:
                    ValidateSteps(id, path, v, false, false, true, floors, errors, refs, allowEmpty: false);
                    break;
                case P.Outcomes:
                    if (!(v is IReadOnlyList<object> outs) || outs.Count < 2)
                    {
                        Add(errors, T, id, path, SchemaErrorKind.InvalidType, Describe(v), $"{StructTag}: Branch outcomes는 2개 이상의 객체 배열이어야 합니다.");
                        break;
                    }
                    long sum = 0;
                    bool weightsOk = true;
                    for (int k = 0; k < outs.Count; k++)
                    {
                        string op = $"{path}[{k}]";
                        if (!(outs[k] is IReadOnlyDictionary<string, object> o))
                        {
                            Add(errors, T, id, op, SchemaErrorKind.InvalidType, Describe(outs[k]), "분기는 객체여야 합니다.");
                            weightsOk = false;
                            continue;
                        }
                        foreach (string key in o.Keys)
                            if (key != "weight" && key != "effects")
                                Add(errors, T, id, $"{op}.{key}", SchemaErrorKind.UnsupportedContent, key, $"{StructTag}: 분기 허용 키는 weight·effects입니다.");
                        if (!o.TryGetValue("weight", out object wr) || !TryInt(wr, out long w) || w < 1)
                        {
                            Add(errors, T, id, $"{op}.weight", SchemaErrorKind.OutOfRange, Describe(wr), "분기 weight는 양의 정수여야 합니다.");
                            weightsOk = false;
                        }
                        else sum += w;
                        if (!o.TryGetValue("effects", out object er))
                            Add(errors, T, id, $"{op}.effects", SchemaErrorKind.MissingRequiredField, "null", $"{StructTag}: 분기에는 effects 배열이 필요합니다 (빈 배열 허용).");
                        else
                            ValidateSteps(id, $"{op}.effects", er, false, false, true, floors, errors, refs, allowEmpty: true);
                    }
                    if (weightsOk && sum != 100)
                        Add(errors, T, id, path, SchemaErrorKind.RuleInvariantViolation, sum.ToString(CultureInfo.InvariantCulture), $"{StructTag}: Branch 가중치 합은 100이어야 합니다.");
                    break;
                case P.Options:
                    if (!(v is IReadOnlyList<object> opts) || opts.Count < 2)
                    {
                        Add(errors, T, id, path, SchemaErrorKind.InvalidType, Describe(v), $"{StructTag}: ChooseOne options는 2개 이상의 효과 배열이어야 합니다.");
                        break;
                    }
                    for (int k = 0; k < opts.Count; k++)
                        ValidateSteps(id, $"{path}[{k}]", opts[k], false, false, true, floors, errors, refs, allowEmpty: false);
                    break;
            }
        }

        /// <summary>
        /// 공식 이벤트 8종 존재와 층별 후보 6종·원시 가중치 합 100을 강제한다 (전체 카탈로그 Official+수량 강제, staging은 run-events.xlsx 적재 시).
        /// </summary>
        public static void ValidateOfficialEventPresence(IReadOnlyDictionary<string, DataRow> events, List<DataValidationError> errors)
        {
            foreach (string eid in OfficialEvents.Keys)
                if (!events.ContainsKey(eid))
                    Add(errors, SchemaTableNames.EventDef, eid, "id", SchemaErrorKind.CountInvariantViolation, eid, $"{ExactTag} 이벤트 '{eid}'가 없습니다 (EventDef 8종, RD-18 §6.16).");
            if (OfficialEvents.Keys.Any(k => !events.ContainsKey(k))) return;
            for (int f = 1; f <= SchemaInvariants.FloorCount; f++)
            {
                int count = 0;
                long sum = 0;
                foreach (var kv in events)
                {
                    if (!kv.Value.TryGetRaw("eligibleFloors", out object raw) || !(raw is IReadOnlyList<object> list)) continue;
                    if (!list.Any(x => TryInt(x, out long xf) && xf == f)) continue;
                    count++;
                    if (kv.Value.TryGetRaw("weight", out object w) && TryInt(w, out long wv)) sum += wv;
                }
                if (count != 6 || sum != 100)
                    Add(errors, SchemaTableNames.EventDef, $"F{f}", "weight", SchemaErrorKind.RuleInvariantViolation, $"{count}종/{sum}",
                        $"{ExactTag} {f}층 이벤트 후보는 6종, 원시 가중치 합 100이어야 합니다 (RD-12 §7.2, D-03).");
            }
        }

        // ---------- MapSlotTemplate ----------

        /// <summary>
        /// MapSlotTemplate 행 하나를 검증한다. RestOrEvent 위치 제한은 모든 문맥, 공식 45칸 정확값·승인 열·미등록 ID는 checkOfficial일 때다.
        /// 기존 고정 칸·encounterId 필수/금지 규칙은 DataSchemaValidator.ValidateMapSlotTemplates가 계속 맡는다.
        /// </summary>
        public static void ValidateMapSlotRow(string id, DataRow row, bool checkOfficial, List<DataValidationError> errors)
        {
            const string T = SchemaTableNames.MapSlotTemplate;
            string kind = row.Str("kind");
            bool floorOk = row.TryGetRaw("floor", out object fr) && TryInt(fr, out long floor) && floor >= 1 && floor <= SchemaInvariants.FloorCount;
            bool posOk = row.TryGetRaw("position", out object pr) && TryInt(pr, out long pos) && pos >= 1 && pos <= SchemaInvariants.NodesPerFloor;
            TryInt(fr, out long fl);
            TryInt(pr, out long ps);
            if (kind == RestOrEventKind && floorOk && posOk && !IsRestOrEventPosition((int)fl, (int)ps))
                Add(errors, T, id, "kind", SchemaErrorKind.RuleInvariantViolation, kind,
                    $"{StructTag}: RestOrEvent는 1층 P3·P4·P6, 2~5층 P3·P4에만 둘 수 있습니다 (위치 F{fl}.P{ps}, D-01).");
            if (!checkOfficial) return;

            int officialFloor = 0, officialPos = 0;
            bool registered = false;
            for (int f = 1; f <= SchemaInvariants.FloorCount && !registered; f++)
                for (int p = 1; p <= SchemaInvariants.NodesPerFloor; p++)
                    if (OfficialSlotId(f, p) == id) { officialFloor = f; officialPos = p; registered = true; break; }
            if (!registered)
            {
                Add(errors, T, id, "id", SchemaErrorKind.UnsupportedContent, id, $"{ExactTag} 칸 템플릿 45칸(NODE.F1.P1~NODE.F5.P9)에 등록되지 않은 ID입니다.");
                return;
            }
            foreach (string col in row.Columns)
                if (Array.IndexOf(SlotFields, col) < 0)
                    Add(errors, T, id, col, SchemaErrorKind.UnsupportedContent, col, $"{ExactTag} MapSlotTemplate 승인 열 밖 필드입니다 (RD-18 §6.16).");
            if (row.Str("displayName") != OfficialSlotDisplayName(officialFloor, officialPos))
                Add(errors, T, id, "displayName", SchemaErrorKind.RuleInvariantViolation, row.Str("displayName"),
                    $"{ExactTag} 표시명은 '{OfficialSlotDisplayName(officialFloor, officialPos)}'여야 합니다.");
            if (!floorOk || fl != officialFloor)
                Add(errors, T, id, "floor", SchemaErrorKind.RuleInvariantViolation, Describe(fr), $"{ExactTag} floor는 {officialFloor}이어야 합니다.");
            if (!posOk || ps != officialPos)
                Add(errors, T, id, "position", SchemaErrorKind.RuleInvariantViolation, Describe(pr), $"{ExactTag} position은 {officialPos}이어야 합니다.");
            string expectedKind = OfficialSlotKind(officialFloor, officialPos);
            if (kind != expectedKind)
                Add(errors, T, id, "kind", SchemaErrorKind.RuleInvariantViolation, kind, $"{ExactTag} 칸 유형은 '{expectedKind}'여야 합니다 (RD-11 §2.1, D-01).");
            string expectedEnc = OfficialSlotEncounter(officialFloor, officialPos);
            row.TryGetRaw("encounterId", out object enc);
            if (expectedEnc != null ? !(enc is string es && es == expectedEnc) : row.ContainsColumn("encounterId"))
                Add(errors, T, id, "encounterId", SchemaErrorKind.RuleInvariantViolation, Describe(enc),
                    expectedEnc != null ? $"{ExactTag} encounterId는 '{expectedEnc}'여야 합니다 (RD-18 §9)." : $"{ExactTag} 비전투 칸에는 encounterId를 둘 수 없습니다.");
        }

        /// <summary>공식 칸 템플릿 45칸 존재를 강제한다.</summary>
        public static void ValidateOfficialSlotPresence(ICollection<string> slotIds, List<DataValidationError> errors)
        {
            foreach (string sid in OfficialSlotIds())
                if (!slotIds.Contains(sid))
                    Add(errors, SchemaTableNames.MapSlotTemplate, sid, "id", SchemaErrorKind.CountInvariantViolation, sid, $"{ExactTag} 칸 템플릿 '{sid}'가 없습니다 (45칸, RD-18 §6.16).");
        }
    }
}
