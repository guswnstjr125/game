using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using DarkLegion.Core;
using NUnit.Framework;
using Runs = DarkLegion.Tests.EditMode.Imp057bRunScreenSessionTests;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>IMP-055 (#242): 맵 화면이 쓰는 45노드 단일 경로, 노드 ID, 층 이동 표시 값 (RC-UI21).</summary>
    [Category("IMP_055")]
    public sealed class Imp055MapScreenTests
    {
        string _dir;

        [SetUp]
        public void SetUp()
        {
            Runs.EnsureCatalog();
            _dir = Path.Combine(Path.GetTempPath(), "dl-imp055-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_dir, true);

        sealed class StoppedClock : IRunPlayClock
        {
            public long MonotonicMilliseconds => 0;
        }

        RunScreenSession Open() => new RunScreenSession(_dir, Runs._official, null, null, new StoppedClock(), () => "RUN-055", () => 47001L);

        [Test]
        public void WholeRun_VisitsTheFortyFiveNodesInOrder_AndReportsEachFloorMove()
        {
            var s = Open();
            Assert.IsTrue(s.StartNew("NEC"));
            var visited = new List<string>();
            var chain = new StringBuilder();
            var moves = new List<int>();
            while (s.Screen == RunScreen.Map)
            {
                var run = Runs.View(s).Run;
                visited.Add(run.NodeId);
                Assert.AreEqual(visited.Count - 1, run.CompletedNodes);
                Assert.AreEqual(1, run.FloorNodes.Count(n => n.Current));
                Assert.IsTrue(run.FloorNodes.All(n => n.Completed == (n.Node < run.Node)));
                chain.Append(File.ReadAllText(Path.Combine(_dir, OfficialRunCheckpointStore.FileName)));
                Runs.PlayNode(s);
                var view = Runs.View(s);
                if (view.Completion != null && view.Completion.FloorTransitioned)
                {
                    moves.Add(view.Completion.NextFloor);
                    Assert.AreEqual(view.Run.MaxHp, view.Run.Hp);
                }
            }
            CollectionAssert.AreEqual(Enumerable.Range(1, 5).SelectMany(f => Enumerable.Range(1, 9).Select(n => "F" + f + "-N" + n)), visited);
            CollectionAssert.AreEqual(new[] { 2, 3, 4, 5 }, moves);
            Assert.AreEqual((RunScreen.Result, RunOutcome.Victory), (s.Screen, Runs.View(s).Receipt.Snapshot.Outcome));
            using (var sha = SHA256.Create())
                TestContext.WriteLine("SAVE-CHAIN " + BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(chain.ToString()))).Replace("-", ""));
        }
    }
}
