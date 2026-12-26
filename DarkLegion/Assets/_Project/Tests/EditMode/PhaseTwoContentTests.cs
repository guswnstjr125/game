using System.Collections.Generic;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    [Category("Stage2")]
    public sealed class PhaseTwoContentTests
    {
        [Test]
        public void F3N3_ResolvesEventOrSanctuaryDeterministicallyFromNodeSeed()
        {
            var sanctuary = RunAt(2, 3, 3);
            var eventRun = RunAt(1, 3, 3);
            // D-37 hand calculation: seed 2 -> NodeSeed 2017, first random 0.11905; seed 1 -> 1056, first random 0.99477.
            Assert.AreEqual(NodeKind.Sanctuary, RunMap.KindOf(sanctuary));
            Assert.AreEqual(NodeKind.Event, RunMap.KindOf(eventRun));
            Assert.AreEqual(NodeKind.Event, RunMap.KindOf(1, 3, stage1Build: false), "다른 층의 노드 3은 기존 이벤트 유지");
        }

        private static RunState RunAt(long seed, int floor, int node)
        {
            var run = RunFlow.NewRun("RUN-STAGE2-CONTENT", seed, "NEC", 80,
                StageOneBattleSim.NecStartDeck, new string[0], mode: RunMode.FiveFloors);
            run.Floor = floor;
            run.StageIndex = node - 1;
            return run;
        }
    }
}
