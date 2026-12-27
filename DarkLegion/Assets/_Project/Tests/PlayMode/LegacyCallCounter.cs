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

        public static readonly Type[] Services = { typeof(RunFlow) };
        static readonly Dictionary<Type, MethodBase[]> Methods = Services.ToDictionary(t => t, MethodsOf);

        /// <summary>공식 경로가 쓰지 않아야 하는 레거시 전용 화면·세션과 함수 (#390 "공식 경로의 레거시 호출 0"). 공용 클래스 안의 레거시 분기는 함수로 짚는다.</summary>
        static readonly MethodBase[] LegacyOnly = new[]
            {
                "DarkLegion.UI.RunMapView, Assembly-CSharp", "DarkLegion.UI.FirstNecBattleStarter, Assembly-CSharp",
                "DarkLegion.Core.RunMapSession, DarkLegion.Core"
            }.SelectMany(name => MethodsOf(Type.GetType(name, true)))
            .Concat(Named(typeof(RunProgression), "CompleteCurrentNodeLegacy"))
            .Concat(Named(typeof(RunBattle), "Start", "StartForced", "StartSpecialEvent", "AddLegacyProgress"))
            .Concat(Named(typeof(BattleScreenSession), "StartFirstNecBattle")).ToArray();

        static IEnumerable<MethodBase> Named(Type type, params string[] names) => names.SelectMany(name =>
        {
            var found = type.GetMethods(All).Where(m => m.Name == name).ToArray();
            Assert.IsNotEmpty(found, type.Name + "." + name);
            return found;
        });

        static IEnumerable<MethodBase> Every => Methods.Values.SelectMany(m => m).Concat(LegacyOnly);
        public static int LegacyOnlyCalls(string name) => LegacyOnly.Where(m => m.DeclaringType.Name + "." + m.Name == name).Sum(CallsOf);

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
            foreach (var method in Every)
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
            foreach (var method in Every) Coverage.ResetFor(method);
        }

        /// <summary>이 서비스의 메서드가 불린 횟수 (메서드마다 첫 줄이 실행된 횟수의 합).</summary>
        public static int Calls(Type service) => Methods[service].Sum(CallsOf);

        static int CallsOf(MethodBase method) => (int?)Coverage.GetSequencePointsFor(method)?.FirstOrDefault().hitCount ?? 0;

        /// <summary>한 줄이라도 실행됐는가.</summary>
        static bool Ran(MethodBase method) => Coverage.GetSequencePointsFor(method)?.Any(p => p.hitCount > 0) == true;

        public static string Report() => "[금지 서비스 호출] " + (On ? "계측 켜짐, 메서드 " + MethodCount + "개: " + string.Join(", ", Services.Select(s => s.Name + " " + Calls(s))) + " · 레거시 전용 " + LegacyOnly.Length + "개: " + LegacyOnly.Sum(CallsOf) : "계측 꺼짐, 세지 않음");

        public static void AssertNone()
        {
            TestContext.Out.WriteLine(Report());
            if (!On) return;
            var called = Every.Where(Ran).Select(m => m.DeclaringType.Name + "." + m.Name + " " + CallsOf(m) + "회").ToArray();
            Assert.IsEmpty(called, "공식 경로가 금지 서비스나 레거시 전용 함수를 불렀다");
        }
    }

    /// <summary>붙은 시험마다 처음부터 끝까지 금지 서비스 호출이 0회인지 본다. 공식 화면 시험의 공통 부모에 붙어 있다.</summary>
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

        /// <summary>레거시 전투 하나를 다른 스레드에서 실제로 돌리면, 공용 클래스 안의 레거시 전용 분기도 모두 잡힌다.</summary>
        [Test]
        public void Counter_SeesTheLegacyBranchesInsideSharedClasses()
        {
            if (!LegacyCallCounter.On) Assert.Ignore("계측이 꺼져 있다. Editor를 -enableCodeCoverage -debugCodeOptimization으로 띄운다");
            var data = GameDataLoader.Load((GameData)Type.GetType("DarkLegion.UI.BattleScreenView, Assembly-CSharp").GetMethod("LoadData", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, null));
            LegacyCallCounter.Reset();
            Task.Run(() =>
            {
                var battle = BattleScreenSession.StartFirstNecBattle(data, 7, tutorialEnabled: false).Context;
                var run = RunFlow.NewRun("L", 7, "NEC", 80, new[] { "NEC_MON_001" }, new string[0], mode: RunMode.FiveFloors);
                RunBattle.StartForced(run, data).CloseSession();
                for (int i = 0; i < 30 && battle.Outcome == BattleOutcome.None; i++)
                {
                    TurnFlow.EndPlayerTurn(battle);
                    if (battle.Outcome == BattleOutcome.None) TurnFlow.StartPlayerTurn(battle);
                }
                Assert.AreEqual(BattleOutcome.Defeat, battle.Outcome);
                RunBattle.Finish(run, battle);
                RunFlow.CompleteNode(RunFlow.NewRun("M", 7, "NEC", 80, new[] { "NEC_MON_001" }, new string[0]));
            }).GetAwaiter().GetResult();

            foreach (string name in new[] { "BattleScreenSession.StartFirstNecBattle", "RunBattle.Start", "RunBattle.StartForced", "RunBattle.AddLegacyProgress", "RunProgression.CompleteCurrentNodeLegacy" })
                Assert.Greater(LegacyCallCounter.LegacyOnlyCalls(name), 0, name);
            Assert.IsNull(typeof(TurnFlow).GetMethod("ResolveLegacyBatch", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static), "LG-02: ResolveLegacyBatch 제거 확인");
            foreach (string removed in new[]
            {
                "DarkLegion.Core.EventFlow, DarkLegion.Core", "DarkLegion.Core.ShopFlow, DarkLegion.Core",
                "DarkLegion.Core.RestFlow, DarkLegion.Core", "DarkLegion.Core.SanctuaryFlow, DarkLegion.Core",
                "DarkLegion.Core.ConsumableFlow, DarkLegion.Core", "DarkLegion.Core.FusionSystem, DarkLegion.Core",
                "DarkLegion.Core.EventScreenSession, DarkLegion.Core", "DarkLegion.Core.RestScreenSession, DarkLegion.Core",
                "DarkLegion.Core.ShopScreenSession, DarkLegion.Core", "DarkLegion.UI.EventScreenView, Assembly-CSharp",
                "DarkLegion.UI.RestScreenView, Assembly-CSharp", "DarkLegion.UI.ShopScreenView, Assembly-CSharp",
                "DarkLegion.UI.CardPickView, Assembly-CSharp"
            })
                Assert.IsNull(Type.GetType(removed), "LG-04 제거 확인: " + removed);
            foreach (string removed in new[]
            {
                "DarkLegion.Core.SaveFileStore, DarkLegion.Core", "DarkLegion.Core.MetaProgression, DarkLegion.Core",
                "DarkLegion.Core.MetaGrowthScreenSession, DarkLegion.Core", "DarkLegion.Core.ClassSelectScreenSession, DarkLegion.Core",
                "DarkLegion.Core.MetaSaveJson, DarkLegion.Core", "DarkLegion.Core.SettlementReceiptDTO, DarkLegion.Core",
                "DarkLegion.Core.UnsupportedRunSaveVersionException, DarkLegion.Core"
            })
                Assert.IsNull(Type.GetType(removed), "LG-05 제거 확인: " + removed);
        }

        /// <summary>서비스마다 공개 메서드 하나를 한 번 부른다. 그 메서드는 같은 서비스의 다른 메서드를 부르지 않는다.</summary>
        static void Call(Type service)
        {
            if (service == typeof(RunFlow)) RunFlow.NewRun("C", 1, "NEC", 80, new[] { "NEC_MON_001" }, new string[0]);
        }
    }
}
