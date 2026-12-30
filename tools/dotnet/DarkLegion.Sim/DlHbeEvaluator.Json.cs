using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.Json;

namespace DarkLegion.Sim
{
    /// <summary>산식 1개의 상태 (RD-21 §20). 계산이 끝났다는 것과 밸런스가 통과했다는 것은 다르다.</summary>
    public sealed class DlHbeFormulaStatus
    {
        public string FormulaId { get; }
        public DlHbeGateId Gate { get; }
        public bool Implemented => true;
        /// <summary>OfficialStaticData · RealCoreBattle · OfficialRunSample.</summary>
        public string MeasurementBasis { get; }
        /// <summary>이 보고서 안에서 그 근거를 실제로 읽거나 돌렸는가.</summary>
        public bool Measured { get; }
        /// <summary>계산 대상이 된 항목 수. 0이면 계산하지 않은 것이다.</summary>
        public int EligibleItemCount { get; }
        public bool Computed => Measured && EligibleItemCount > 0;
        /// <summary>공식 합격 판정을 내릴 수 있는가. 대규모 측정과 인간 플레이가 끝나야 한다.</summary>
        public bool Judgeable { get; }
        public string GateVerdict => "NOT_DECLARED";

        public DlHbeFormulaStatus(string formulaId, DlHbeGateId gate, string measurementBasis, bool measured, int eligibleItemCount, bool judgeable)
        {
            FormulaId = formulaId;
            Gate = gate;
            MeasurementBasis = measurementBasis;
            Measured = measured;
            EligibleItemCount = eligibleItemCount;
            Judgeable = judgeable;
        }
    }

    /// <summary>
    /// 결과 객체를 빠짐없이 결정적 JSON으로 쓴다: 속성은 서수 순서, 사전은 키 순서, 열거형은 이름, 없는 값은 null이다.
    /// 모르는 순환이나 NaN은 조용히 넘기지 않고 멈춘다.
    /// </summary>
    internal static class DlHbeCanonicalJson
    {
        private const int MaxDepth = 24;

        public static void Write(Utf8JsonWriter w, object value) => Write(w, value, 0);

        private static void Write(Utf8JsonWriter w, object value, int depth)
        {
            if (depth > MaxDepth) throw new InvalidOperationException("결과 객체가 너무 깊거나 순환합니다: " + value?.GetType());
            switch (value)
            {
                case null: w.WriteNullValue(); return;
                case string s: w.WriteStringValue(s); return;
                case bool b: w.WriteBooleanValue(b); return;
                case Enum e: w.WriteStringValue(e.ToString()); return;
                case int i: w.WriteNumberValue(i); return;
                case long l: w.WriteNumberValue(l); return;
                case double d:
                    if (double.IsNaN(d) || double.IsInfinity(d)) throw new InvalidOperationException("재지 못한 값은 NaN이 아니라 null이어야 합니다.");
                    w.WriteNumberValue(d);
                    return;
                case OfficialStatisticsReport stats:
                    using (var doc = JsonDocument.Parse(OfficialStatisticsEngine.ToCanonicalJson(stats, includeNonDeterministicMetadata: false))) doc.RootElement.WriteTo(w);
                    return;
                case IDictionary map: WriteEntries(w, map.Keys.Cast<object>().Select(k => (k, map[k])), depth); return;
            }
            var type = value.GetType();
            if (value is IEnumerable seq)
            {
                w.WriteStartArray();
                foreach (object item in seq) Write(w, item, depth + 1);
                w.WriteEndArray();
                return;
            }
            if (!type.IsClass || type.Namespace != typeof(DlHbeCanonicalJson).Namespace && type.Namespace != "DarkLegion.Core")
                throw new InvalidOperationException("쓰는 법을 정하지 않은 자료형입니다: " + type);
            w.WriteStartObject();
            foreach (var p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.GetIndexParameters().Length == 0).OrderBy(p => p.Name, StringComparer.Ordinal))
            {
                w.WritePropertyName(char.ToLowerInvariant(p.Name[0]) + p.Name.Substring(1));
                Write(w, p.GetValue(value), depth + 1);
            }
            w.WriteEndObject();
        }

        private static void WriteEntries(Utf8JsonWriter w, IEnumerable<(object Key, object Value)> entries, int depth)
        {
            w.WriteStartObject();
            foreach (var (key, value) in entries.OrderBy(e => e.Key as int? ?? 0).ThenBy(e => Convert.ToString(e.Key, CultureInfo.InvariantCulture), StringComparer.Ordinal))
            {
                w.WritePropertyName(Convert.ToString(key, CultureInfo.InvariantCulture));
                Write(w, value, depth + 1);
            }
            w.WriteEndObject();
        }
    }

    public static partial class DlHbeEvaluator
    {
        internal static IReadOnlyList<(string FormulaId, object Result)> FormulaResults(DlHbeFullEvaluationReport r) => new (string, object)[]
        {
            ("H-STAT-01", r.HStat01), ("H-STAT-02", r.HStat02),
            ("H-COMBAT-01", r.HCombat01), ("H-EFFECT-01", r.HEffect01), ("H-CLASS-01", r.HClass01), ("H-ENEMY-01", r.HEnemy01), ("H-BOSS-01", r.HBoss01), ("H-ENCOUNTER-01", r.HEncounter01),
            ("H-BUDGET-01", r.HBudget01), ("H-SYNERGY-01", r.HSynergy01), ("H-SYNERGY-02", r.HSynergy02),
            ("H-RELIC-01", r.HRelic01), ("H-BUFF-01", r.HBuff01), ("H-CURSE-01", r.HCurse01), ("H-FLOOR-01", r.HFloor01), ("H-ECON-01", r.HEcon01),
            ("H-RUN-01", r.HRun01)
        };

        /// <summary>17산식의 구현·측정·적격·계산·판정 가능 상태. Gate 합격은 여기서 선언하지 않는다.</summary>
        public static IReadOnlyList<DlHbeFormulaStatus> DescribeFormulaStatuses(DlHbeFullEvaluationReport r)
        {
            if (r == null) throw new ArgumentNullException(nameof(r));
            const string data = "OfficialStaticData", core = "RealCoreBattle", runs = "OfficialRunSample";
            var stats = r.HRun01.StatisticsReport;
            (string Basis, bool Measured, int Count) Describe(string id)
            {
                switch (id)
                {
                    case "H-STAT-01": return (data, true, r.HStat01.PairCount);
                    case "H-STAT-02": return (data, true, r.HStat02.EvaluatedRowCount);
                    case "H-COMBAT-01": return (core, r.HCombat01.AllHorizonsValid, r.HCombat01.Horizons.Count(h => h.IsValidEvaluation));
                    case "H-EFFECT-01": return (data, true, 9);
                    case "H-CLASS-01": return (core, r.HClass01.Classes.All(c => c.CoreLiveGimmickVerified), r.HClass01.Classes.Count);
                    case "H-ENEMY-01": return (data, true, r.HEnemy01.Enemies.Count);
                    case "H-BOSS-01": return (data, true, r.HBoss01.Bosses.Count);
                    case "H-ENCOUNTER-01": return (core, r.HEncounter01.LiveRuns.Count > 0 && r.HEncounter01.LiveRuns.All(e => e.RanWithoutError), r.HEncounter01.LiveRuns.Count);
                    case "H-BUDGET-01": return (core, r.HBudget01.EvaluatedViaRealCorePaths, r.HBudget01.AllowFrontiersByHorizon.Count);
                    case "H-SYNERGY-01": return (core, r.HSynergy01.EvaluatedViaRealCorePaths, r.HSynergy01.IsDefined ? 1 : 0);
                    case "H-SYNERGY-02": return (core, true, r.HSynergy02.CapObservations.Count);
                    case "H-RELIC-01": return (core, r.HRelic01.Nbp4ObservedOrder.Count > 0, r.HRelic01.RelicCount);
                    case "H-BUFF-01": return (data, true, r.HBuff01.NodeExposures.Count);
                    case "H-CURSE-01": return (data, true, r.HCurse01.Curses.Count);
                    case "H-FLOOR-01": return (data, true, r.HFloor01.Floors.Count);
                    case "H-ECON-01": return (data, true, r.HEcon01.EventOutcomes.Count);
                    case "H-RUN-01": return (runs, stats != null && stats.Population.IsMeasurementValid, stats == null ? 0 : stats.Population.EligibleFullRuns);
                    default: throw new InvalidOperationException("모르는 산식입니다: " + id);
                }
            }
            bool judgeable = r.HRun01.OfficialFullScaleMeasurementCompleted && r.HRun01.HumanPlaytestCompleted;
            return r.FormulaCatalog.Select(f =>
            {
                var (basis, measured, count) = Describe(f.FormulaId);
                return new DlHbeFormulaStatus(f.FormulaId, f.Gate, basis, measured, count, judgeable);
            }).ToArray();
        }
    }
}
