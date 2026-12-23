using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using DarkLegion.Core;
using NUnit.Framework;
using NUnit.Framework.Interfaces;
using UnityEngine;
using UnityEngine.TestTools;

namespace DarkLegion.Tests.PlayMode
{
    /// <summary>
    /// 금지 서비스의 메서드가 실제로 몇 번 실행됐는지 센다 (#246 완료 조건). 제품 코드에는 아무것도 넣지 않는다.
    /// Editor의 <see cref="Coverage"/>가 메서드마다 남기는 실행 횟수를 읽으므로 비공개 메서드와 생성자까지 빠짐없이 센다.
    /// Editor를 <c>-enableCodeCoverage -debugCodeOptimization</c>으로 띄워야 켜진다. 꺼져 있으면 세지 않았다고 기록하고, 0회라고 말하지 않는다.
    /// </summary>
    internal static class LegacyCallCounter
    {
        const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        public static readonly Type[] Services = { typeof(RunFlow), typeof(SaveFileStore), typeof(EventFlow), typeof(ShopFlow), typeof(RestFlow), typeof(MetaProgression) };
        static readonly Dictionary<Type, MethodBase[]> Methods = Services.ToDictionary(t => t, MethodsOf);

        public static bool On => Coverage.enabled && _ready;
        static bool _ready;

        /// <summary>
        /// Coverage는 메인 스레드에서 컴파일된 메서드만 센다. 공식 세션은 런 생성과 저장을 다른 스레드에서 하므로,
        /// 제품 코드가 돌기 전에 대상 메서드를 여기서 모두 컴파일해 둔다. 그 뒤에는 어느 스레드에서 실행돼도 센다.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Prepare()
        {
            if (!Coverage.enabled) return;
            foreach (var method in Methods.Values.SelectMany(m => m))
            {
                Assert.IsFalse(method.ContainsGenericParameters, "셀 수 없는 제네릭 메서드: " + method);
                method.MethodHandle.GetFunctionPointer();
            }
            _ready = true;
        }

        public static int MethodCount => Methods.Values.Sum(m => m.Length);

        static MethodBase[] MethodsOf(Type type) => type.GetMethods(All).Cast<MethodBase>().Concat(type.GetConstructors(All)).Where(m => m.GetMethodBody() != null)
            .Concat(type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic).SelectMany(MethodsOf)).ToArray();

        public static void Reset()
        {
            foreach (var method in Methods.Values.SelectMany(m => m)) Coverage.ResetFor(method);
        }

        /// <summary>이 서비스의 메서드가 불린 횟수 (메서드마다 첫 줄이 실행된 횟수의 합).</summary>
        public static int Calls(Type service) => Methods[service].Sum(CallsOf);

        static int CallsOf(MethodBase method) => (int?)Coverage.GetSequencePointsFor(method)?.FirstOrDefault().hitCount ?? 0;

        /// <summary>한 줄이라도 실행됐는가.</summary>
        static bool Ran(MethodBase method) => Coverage.GetSequencePointsFor(method)?.Any(p => p.hitCount > 0) == true;

        public static string Report() => "[금지 서비스 호출] " + (On ? "계측 켜짐, 메서드 " + MethodCount + "개: " + string.Join(", ", Services.Select(s => s.Name + " " + Calls(s))) : "계측 꺼짐, 세지 않음");

        public static void AssertNone()
        {
            TestContext.Out.WriteLine(Report());
            if (!On) return;
            var called = Methods.SelectMany(p => p.Value).Where(Ran).Select(m => m.DeclaringType.Name + "." + m.Name + " " + CallsOf(m) + "회").ToArray();
            Assert.IsEmpty(called, "공식 경로가 금지 서비스를 불렀다");
        }
    }

    /// <summary>붙은 시험마다 처음부터 끝까지 금지 서비스 호출이 0회인지 본다. 공식 화면 시험에만 붙인다.</summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = true)]
    internal sealed class NoLegacyCallsAttribute : NUnitAttribute, ITestAction
    {
        public ActionTargets Targets => ActionTargets.Test;
        public void BeforeTest(ITest test) => LegacyCallCounter.Reset();
        public void AfterTest(ITest test) => LegacyCallCounter.AssertNone();
    }

    /// <summary>계측이 실제로 호출을 잡는지 레거시 호출로 확인한다 (양성 대조).</summary>
    public sealed class LegacyCallCounterTests
    {
        [Test]
        public void Counter_SeesEachForbiddenService([ValueSource(typeof(LegacyCallCounter), nameof(LegacyCallCounter.Services))] Type service)
        {
            if (!LegacyCallCounter.On) Assert.Ignore("계측이 꺼져 있다. Editor를 -enableCodeCoverage -debugCodeOptimization으로 띄운다");
            foreach (var other in LegacyCallCounter.Services) RuntimeHelpers.RunClassConstructor(other.TypeHandle); // 처음 한 번만 도는 정적 초기화는 미리 끝낸다
            LegacyCallCounter.Reset();
            foreach (var other in LegacyCallCounter.Services) Assert.AreEqual(0, LegacyCallCounter.Calls(other), other.Name);

            Call(service);
            Task.Run(() => Call(service)).Wait(); // 공식 세션처럼 다른 스레드에서도

            Assert.AreEqual(2, LegacyCallCounter.Calls(service));
        }

        /// <summary>서비스마다 공개 메서드 하나를 한 번 부른다. 그 메서드는 같은 서비스의 다른 메서드를 부르지 않는다.</summary>
        static void Call(Type service)
        {
            if (service == typeof(RunFlow)) RunFlow.Forfeit(new DarkLegion.Core.RunState(RunMode.FiveFloors));
            else if (service == typeof(SaveFileStore)) new SaveFileStore("unused");
            else if (service == typeof(EventFlow)) EventFlow.IsEnabled(null, null, "EVT_SOUL_PRISON", 3);
            else if (service == typeof(ShopFlow)) typeof(ShopFlow).GetMethod("IsShopNode", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { null });
            else if (service == typeof(RestFlow)) typeof(RestFlow).GetMethod("CanUseRestAction", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { null });
            else if (service == typeof(MetaProgression)) MetaProgression.IsClassUnlocked(null, "ELE");
        }
    }
}
