using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DarkLegion.Core;
using DarkLegion.Sim;
using static DarkLegion.Core.Tests.Imp061aRecordForge;

namespace DarkLegion.Core.Tests
{
    /// <summary>
    /// 공개 기록 필드를 하나씩 실제로 바꿔 단독 검증과 비교 검증의 반응을 재는 도구 (IMP-061A EXEC-06 PM-F05-03).
    /// 필드 계약표가 주장하는 진단 코드는 이 도구의 실행 결과로만 확인한다.
    /// </summary>
    internal static class Imp061aFieldSweep
    {
        /// <summary>결과 안에서 해당 타입의 기록 하나를 꺼내고, 바꾼 기록으로 되돌려 놓는 방법.</summary>
        public sealed class Slot
        {
            public Type Type;
            public Func<OfficialSimResult, IEnumerable<int>> Indices;
            public Func<OfficialSimResult, int, object> Get;
            public Action<OfficialSimResult, int, object> Put;
        }

        private static Slot Of<T>(Func<OfficialSimResult, IEnumerable<int>> indices, Func<OfficialSimResult, int, object> get, Action<OfficialSimResult, int, object> put) =>
            new Slot { Type = typeof(T), Indices = indices, Get = get, Put = put };

        private static readonly Func<OfficialSimResult, IEnumerable<int>> One = _ => new[] { 0 };

        private static void EditLog(OfficialSimResult r, Func<OfficialBattleEventLog, OfficialBattleEventLog> edit) => r.Battles[0].EventLog = edit(r.Battles[0].EventLog);

        private static IReadOnlyList<T> Swap<T>(IReadOnlyList<T> list, int i, object value)
        {
            var copy = list.ToList();
            copy[i] = (T)value;
            return copy.AsReadOnly();
        }

        public static readonly Slot[] Slots =
        {
            Of<OfficialSimResult>(One, (r, _) => r, null),
            Of<OfficialSimBattleRecord>(r => r.Battles.Count > 0 ? new[] { 0 } : new int[0], (r, i) => r.Battles[i], (r, i, v) => r.Battles[i] = (OfficialSimBattleRecord)v),
            Of<OfficialAppliedExecutionSettings>(One, (r, _) => r.AppliedSettings, (r, _, v) => r.AppliedSettings = (OfficialAppliedExecutionSettings)v),
            Of<OfficialTerminationEvidence>(One, (r, _) => r.Termination, (r, _, v) => r.Termination = (OfficialTerminationEvidence)v),
            Of<OfficialCommandExecutionRecord>(r => Pick(r.CommandExecutions.Count), (r, i) => r.CommandExecutions[i], (r, i, v) => r.CommandExecutions[i] = (OfficialCommandExecutionRecord)v),
            Of<OfficialAutoAttackInvocationRecord>(r => r.Battles.Count > 0 ? Enumerable.Range(0, r.Battles[0].AutoAttackTrace.Count) : new int[0], (r, i) => r.Battles[0].AutoAttackTrace[i], (r, i, v) => r.Battles[0].AutoAttackTrace[i] = (OfficialAutoAttackInvocationRecord)v),
            Of<OfficialBoundaryStateRecord>(r => Pick(r.BoundaryStates.Count), (r, i) => r.BoundaryStates[i], (r, i, v) => r.BoundaryStates[i] = (OfficialBoundaryStateRecord)v),
            Of<OfficialSimCommand>(r => Pick(r.ExecutedCommands.Count), (r, i) => r.ExecutedCommands[i], (r, i, v) => r.ExecutedCommands[i] = (OfficialSimCommand)v),
            Of<OfficialBattleEventLog>(r => r.Battles.Count > 0 ? new[] { 0 } : new int[0], (r, _) => r.Battles[0].EventLog, (r, _, v) => r.Battles[0].EventLog = (OfficialBattleEventLog)v),
            Of<OfficialBattleEventBatchRecord>(r => r.Battles.Count > 0 ? Pick(r.Battles[0].EventLog.Batches.Count) : new int[0], (r, i) => r.Battles[0].EventLog.Batches[i], (r, i, v) => EditLog(r, l => With(l, ("Batches", Swap(l.Batches, i, v))))),
            Of<OfficialBattleEventEntry>(r => r.Battles.Count > 0 ? Pick(r.Battles[0].EventLog.Events.Count) : new int[0], (r, i) => r.Battles[0].EventLog.Events[i], (r, i, v) => EditLog(r, l => With(l, ("Events", Swap(l.Events, i, v))))),
            Of<OfficialRunStateSnapshot>(One, (r, _) => r.FinalRunSnapshot, (r, _, v) => r.FinalRunSnapshot = (OfficialRunStateSnapshot)v),
            Of<OfficialBattleStateSnapshot>(r => r.Battles.Count > 0 ? new[] { 0 } : new int[0], (r, _) => r.Battles[0].FinalBattleSnapshot, (r, _, v) => r.Battles[0].FinalBattleSnapshot = (OfficialBattleStateSnapshot)v),
        };

        /// <summary>긴 목록은 앞·뒤와 고르게 뽑은 중간 원소를 쓴다.</summary>
        private static IEnumerable<int> Pick(int count)
        {
            const int max = 24;
            if (count <= max) return Enumerable.Range(0, count);
            return Enumerable.Range(0, max).Select(i => (int)((long)i * (count - 1) / (max - 1))).Distinct();
        }

        /// <summary>참조 기록을 통째로 지우는 변조.</summary>
        public static readonly object Removed = new object();

        /// <summary>같은 자료형의 다른 값. 참조 기록이면 <see cref="Removed"/>, 원래 비어 있어 바꿀 수 없으면 null을 돌려준다.</summary>
        public static object Other(Type type, object value)
        {
            var core = Nullable.GetUnderlyingType(type) ?? type;
            if (core == typeof(int)) return value == null ? 1 : (int)value + 1;
            if (core == typeof(long)) return value == null ? 1L : (long)value + 1;
            if (core == typeof(bool)) return !(bool)value;
            if (core == typeof(string)) return value == null ? "FORGED" : (string)value + "_FORGED";
            if (core.IsEnum)
            {
                var values = Enum.GetValues(core).Cast<object>().ToList();
                return value == null ? values[0] : values[(values.IndexOf(value) + 1) % values.Count];
            }
            if (value is List<string> strings) return strings.Append("FORGED").ToList();
            if (value is List<int> ints) return ints.Append(5).ToList();
            if (value is IReadOnlyList<string> frozen) return frozen.Append("FORGED").ToList().AsReadOnly();
            if (value is IReadOnlyList<KeyValuePair<string, string>> sections) return sections.Skip(1).ToList().AsReadOnly();
            if (value is System.Collections.IList list && list.Count > 0)
            {
                // 기록 목록은 마지막 원소를 뺀다.
                var copy = (System.Collections.IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(ElementType(type)), value);
                copy.RemoveAt(copy.Count - 1);
                return type.GetGenericTypeDefinition() == typeof(List<>) ? copy : copy.GetType().GetMethod("AsReadOnly").Invoke(copy, null);
            }
            return value == null || value is System.Collections.IList ? null : Removed;
        }

        private static Type ElementType(Type list) => list.GetGenericArguments()[0];

        public static bool IsStored(PropertyInfo p) =>
            p.DeclaringType.GetField("<" + p.Name + ">k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic) != null;

        public sealed class Reaction
        {
            public string Where;
            public List<string> Codes = new List<string>();
            public bool SingleRejected, OneSideRejected, BothSidesRejected;
        }

        /// <summary>한 필드를 한 위치에서 바꾸고 세 검증의 반응을 잰다.</summary>
        public static Reaction Measure(OfficialSimResult good, string label, Slot slot, int index, PropertyInfo p, object forged, bool boundaries)
        {
            if (forged == Removed) forged = null;
            OfficialSimResult Forge()
            {
                var copy = Clone(good);
                if (slot.Put == null) Set(copy, p.Name, forged);
                else slot.Put(copy, index, With(slot.Get(copy, index), (p.Name, forged)));
                return copy;
            }
            var bad = Forge();
            var v = OfficialStateComparer.ValidateSimResult(bad, boundaries, true);
            var one = OfficialStateComparer.CompareSimResultsForDiagnostics(good, bad, boundaries);
            var both = OfficialStateComparer.CompareSimResultsForDiagnostics(bad, Forge(), boundaries);
            return new Reaction
            {
                Where = label + "#" + index,
                Codes = v.Issues.ToList(),
                SingleRejected = !v.IsStructurallyValid,
                OneSideRejected = !one.IsDiagnosticEquivalent,
                BothSidesRejected = !both.IsDiagnosticEquivalent
            };
        }
    }
}
