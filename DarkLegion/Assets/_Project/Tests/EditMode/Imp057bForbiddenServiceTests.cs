using System;
using System.Linq;
using NUnit.Framework;
using DarkLegion.Core;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>#246 완료 조건: 공식 경로에서 RunFlow 호출 0 (LG-04: EventFlow~FusionSystem 제거, LG-05: SaveFileStore·MetaProgression·MetaGrowthScreenSession·ClassSelectScreenSession·MetaSaveJson·TutorialDone 제거 확인).</summary>
    public sealed class Imp057bForbiddenServiceTests
    {
        static readonly Type[] Forbidden = { typeof(RunFlow) };

        [Test]
        public void OfficialPath_HasNoCallIntoAnyForbiddenService([ValueSource(nameof(Forbidden))] Type service)
        {
            var entries = Official().EntriesInto(service);
            Assert.IsEmpty(entries, string.Join("\n", entries));
        }

        [Test]
        public void Lg04RemovedLegacyServices_AreAbsentFromCoreAssembly()
        {
            var core = typeof(RunFlow).Assembly;
            foreach (string name in new[] { "EventFlow", "ShopFlow", "RestFlow", "SanctuaryFlow", "ConsumableFlow", "FusionSystem", "EventScreenSession", "RestScreenSession", "ShopScreenSession" })
                Assert.IsNull(core.GetType("DarkLegion.Core." + name), name + " must be removed in LG-04");
        }

        [Test]
        public void Lg05RemovedLegacySaveAndMetaServices_AreAbsentFromCoreAssembly()
        {
            var core = typeof(RunFlow).Assembly;
            foreach (string name in new[] { "SaveFileStore", "MetaProgression", "MetaGrowthScreenSession", "ClassSelectScreenSession", "MetaSaveJson", "SettlementReceiptDTO", "UnsupportedRunSaveVersionException", "MetaUnlockResult", "MetaUnlockProgress", "ClassAvailability", "ClassSelectionOption" })
                Assert.IsNull(core.GetType("DarkLegion.Core." + name), name + " must be removed in LG-05");
            Assert.IsNull(typeof(MetaSaveDTO).GetField("TutorialDone"), "MetaSaveDTO.TutorialDone must be removed in LG-05");
            Assert.IsNull(typeof(MetaSaveDTO).GetField("LastSettlement"), "MetaSaveDTO.LastSettlement must be removed in LG-05");
        }

        [Test]
        public void TheSameWalk_FindsTheLegacyCalls([ValueSource(nameof(Forbidden))] Type service)
        {
            var legacy = new OfficialCallGraph(typeof(RunFlow).Assembly)
                .Walk(typeof(RunMapSession), typeof(ClassSelectionFlow));
            Assert.IsNotEmpty(legacy.EntriesInto(service));
        }

        /// <summary>
        /// Unity에서는 제품 장면이 띄우는 RunScreenController의 모든 메서드에서 출발한다. Unity 없이 돌 때는 그 화면이 부르는 Core 세션에서 출발한다.
        /// </summary>
        static OfficialCallGraph Official()
        {
            var core = typeof(RunFlow).Assembly;
            var sessions = new[] { typeof(RunScreenSession), typeof(OfficialRunCheckpointSession), typeof(OfficialRunCheckpointStore) };
            var screen = Type.GetType("DarkLegion.UI.RunScreenController, Assembly-CSharp");
#if UNITY_EDITOR
            Assert.NotNull(screen);
#endif
            var graph = screen == null ? new OfficialCallGraph(core).Walk(sessions) : new OfficialCallGraph(core, screen.Assembly).Walk(sessions.Append(screen).ToArray());
            Assert.Greater(graph.MethodCount, 1000, "공식 경로를 제대로 따라가지 못했다");
            return graph;
        }
    }
}
