using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DarkLegion.Sim;
using NUnit.Framework;

namespace DarkLegion.Core.Tests
{
    /// <summary>
    /// 기록 변조 시험 도구 (IMP-061A EXEC-06). 원본을 건드리지 않고 사본의 필드 하나만 바꾼다.
    /// 불변 기록도 사본의 저장 필드를 바꿔, 직렬화·외부 손상처럼 생성자를 거치지 않은 값까지 시험한다.
    /// </summary>
    internal static class Imp061aRecordForge
    {
        private static readonly MethodInfo ShallowClone = typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic);

        public static T With<T>(T source, params (string Field, object Value)[] edits) where T : class
        {
            var copy = (T)ShallowClone.Invoke(source, null);
            foreach (var (field, value) in edits) Set(copy, field, value);
            return copy;
        }

        public static void Set(object target, string property, object value)
        {
            var backing = target.GetType().GetField("<" + property + ">k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(backing, Is.Not.Null, $"{target.GetType().Name}.{property}는 저장 필드가 없는 계산 프로퍼티다");
            backing.SetValue(target, value);
        }

        /// <summary>결과·전투 기록의 목록까지 새로 만든 사본. 불변 원소는 공유한다.</summary>
        public static OfficialSimResult Clone(OfficialSimResult source)
        {
            var copy = CopyWithLists(source);
            for (int i = 0; i < copy.Battles.Count; i++)
                if (copy.Battles[i] != null) copy.Battles[i] = CopyWithLists(copy.Battles[i]);
            return copy;
        }

        private static T CopyWithLists<T>(T source) where T : class
        {
            var copy = With(source);
            foreach (var p in typeof(T).GetProperties())
            {
                if (p.CanWrite || !p.PropertyType.IsGenericType || p.PropertyType.GetGenericTypeDefinition() != typeof(List<>)) continue;
                Set(copy, p.Name, Activator.CreateInstance(p.PropertyType, (IEnumerable)p.GetValue(source)));
            }
            return copy;
        }

        public static void EditCommand(OfficialSimResult r, int commandIndex, params (string, object)[] edits) =>
            r.CommandExecutions[commandIndex - 1] = With(r.CommandExecutions[commandIndex - 1], edits);

        public static void EditInvocation(OfficialSimResult r, int battle, int index, params (string, object)[] edits) =>
            r.Battles[battle].AutoAttackTrace[index] = With(r.Battles[battle].AutoAttackTrace[index], edits);

        /// <summary>
        /// 정상 원본이 유효함을 먼저 확인한 뒤, 단독 검증·한쪽만 변조·양쪽 동일 변조가 모두 지정한 진단으로 거부되는지 확인한다.
        /// </summary>
        public static void AssertRejected(OfficialSimResult good, Action<OfficialSimResult> tamper, string code, string label, bool requireBoundaries = false)
        {
            var baseline = OfficialStateComparer.ValidateSimResult(good, requireBoundaries, allowErrorOrIllegalTermination: true);
            Assert.That(baseline.IsStructurallyValid, Is.True, $"{label}: 정상 원본이 유효해야 한다 [{string.Join("; ", baseline.Issues)}]");

            var a = Clone(good);
            var b = Clone(good);
            tamper(a);
            tamper(b);
            var v = OfficialStateComparer.ValidateSimResult(a, requireBoundaries, allowErrorOrIllegalTermination: true);
            Assert.That(v.Issues.Any(x => x.Contains(code)), Is.True, $"{label}: 진단 '{code}' 없음 [{string.Join("; ", v.Issues)}]");
            Assert.That(v.IsValid || v.IsStructurallyValid || v.IsNormalStatsEligible || v.IsFullRunVictory || v.IsStandaloneBattleVictory, Is.False, label);
            Assert.That(v.UsageKind, Is.EqualTo(OfficialSimUsageKind.Rejected), label);

            foreach (var (left, right, side) in new[] { (good, b, "단측"), (a, b, "양측") })
            {
                var normal = OfficialStateComparer.CompareSimResults(left, right, requireBoundaries);
                var diagnostic = OfficialStateComparer.CompareSimResultsForDiagnostics(left, right, requireBoundaries);
                Assert.That(normal.IsNormalReproducibilityPass || normal.IsEquivalent || diagnostic.IsDiagnosticEquivalent, Is.False, $"{label}/{side}");
                Assert.That(diagnostic.Differences.Any(x => x.Contains(code)), Is.True, $"{label}/{side}: 진단 '{code}' 없음");
            }
            Assert.That(OfficialStateComparer.ValidateSimResult(good, requireBoundaries, true).IsStructurallyValid, Is.True, $"{label}: 원본이 바뀌었다");
        }
    }
}
