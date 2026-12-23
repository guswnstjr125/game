using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>IMP-080 (#249) 전투 기록 (PNL-02, RV-20-07, RC-UI32): 사건과 줄의 대응, 원인 깊이, 300줄 정리, Core 무영향, 비공개 정보.</summary>
    [Category("IMP_080")]
    public sealed class Imp080BattleLogTests
    {
        const string Thorn = "RD15_C_COM_TR01";
        readonly List<string> _missing = new List<string>();
        UiDisplayText _text;

        [OneTimeSetUp]
        public void LoadText()
        {
            string product = TestContext.CurrentContext.TestDirectory;
            while (!Directory.Exists(Path.Combine(product, "DarkLegion", "OfficialCatalog"))) product = Directory.GetParent(product).FullName;
            product = Path.Combine(product, "DarkLegion");
            var existing = GameData.FromJson(Directory.GetFiles(Path.Combine(product, "DesignData"), "*.json")
                .ToDictionary(Path.GetFileNameWithoutExtension, File.ReadAllText));
            var texts = OfficialTextCatalog.Parse(File.ReadAllText(Path.Combine(product, OfficialTextCatalog.RelativePath)));
            _text = new UiDisplayText(OfficialBattleFixture.Catalog.Raw.Schema, existing, _missing.Add, texts);
        }

        sealed class Groups : IBattleEventSink
        {
            internal readonly List<(JudgmentEventBatch Batch, BattleLogGroup Group)> All = new List<(JudgmentEventBatch, BattleLogGroup)>();
            internal BattleLog Log;
            public void OnJudgmentSettled(JudgmentEventBatch batch) => All.Add((batch, Log.Last));
        }

        /// <summary>기록이 줄을 만든 직후의 값을 판정 단위마다 모은다.</summary>
        static Groups Watch(BattleScreenSession s)
        {
            var groups = new Groups();
            groups.Log = new BattleLog(s.Context, groups);
            s.Context.EventSink = groups.Log;
            return groups;
        }

        /// <summary>쓸 수 있는 카드를 쓰고, 자동 공격을 하고, 턴을 끝낸다.</summary>
        static void PlayRounds(BattleScreenSession s, int rounds)
        {
            for (int i = 0; i < rounds && s.Context.Outcome == BattleOutcome.None; i++)
            {
                foreach (var card in s.Capture().Hand)
                {
                    var flow = s.BeginCard(card.InstanceId);
                    for (int step = 0; flow != null && step < 6 && !flow.Ready; step++)
                    {
                        var pick = flow.Options().FirstOrDefault(o => o.Valid);
                        if (pick == null || !flow.Pick(pick.Key)) break;
                    }
                    if (flow != null && flow.Ready) s.TryPlay(flow);
                }
                string previous = null;
                for (int n = 0; n < 40; n++)
                {
                    var step = s.StepAutoAttack(previous);
                    if (step.Stop != AutoAttackStop.None) break;
                    previous = step.Attacker.UnitId;
                }
                if (!s.TryEndTurn()) break;
            }
        }

        [TestCase("ENC.F1.E1", "NEC")]
        [TestCase("ENC.F1.B1", "HOL")]
        [TestCase("ENC.F2.N2", "ELE")]
        [TestCase("ENC.F3.N3", "BEA")]
        [TestCase("ENC.F4.E1", "HOL")]
        [TestCase("ENC.F5.B1", "NEC")]
        public void EveryJudgmentUnit_HasOneLineOrOneHiddenEntryPerEvent_InEventOrder(string encounter, string classId)
        {
            var s = OfficialBattleFixture.Open(encounter, classId, 100);
            var groups = Watch(s);
            foreach (var trap in new[] { Thorn, "RD15_C_COM_TR03" }) s.TryPlay(s.BeginCard(OfficialBattleFixture.Give(s, trap).InstanceId));
            PlayRounds(s, 4);
            Assert.Greater(groups.All.Count, 10, s.Context.Outcome + " " + s.Context.Turn);
            foreach (var (batch, group) in groups.All)
            {
                Assert.AreEqual(batch.Events.Count, group.EventCount);
                CollectionAssert.AreEqual(batch.Events.Select(e => e.Sequence), group.Lines.Select(l => l.EventSequence.Value).Concat(group.Hidden).OrderBy(n => n));
                CollectionAssert.IsOrdered(group.Lines.Select(l => l.EventSequence.Value).ToArray());
                foreach (var line in group.Lines)
                {
                    string text = _text.LogText(line);
                    StringAssert.DoesNotContain("[MISSING", text, line.Key);
                    StringAssert.DoesNotContain("{", text, line.Key);
                    Assert.IsFalse(text.Contains("RD15") || text.Contains("RD16") || text.Contains("STATUS_") || text.StartsWith(":") || text.EndsWith(": "), text);
                }
            }
        }

        [Test]
        public void EveryEventKind_HasASentence_OrIsBookkeeping()
        {
            var s = OfficialBattleFixture.Open("ENC.F1.N1", "NEC", 100);
            foreach (BattleEventKind kind in Enum.GetValues(typeof(BattleEventKind)))
            {
                var log = new BattleLog(s.Context);
                log.OnJudgmentSettled(Batch(s, 1, Event(s, 1, kind, BattleEventSource.DirectAttack, detail: "Poison#1:New", delta: 1, after: 1)));
                if (BattleLog.IsBookkeeping(kind))
                {
                    Assert.IsEmpty(log.Last.Lines, kind.ToString());
                    continue;
                }
                Assert.AreEqual(1, log.Last.Lines.Count, kind.ToString());
                StringAssert.DoesNotContain("[MISSING", _text.LogText(log.Last.Lines[0]), kind.ToString());
            }
        }

        [Test]
        public void UnknownKind_ShowsMissing_InsteadOfDisappearing()
        {
            var s = OfficialBattleFixture.Open("ENC.F1.N1", "NEC", 100);
            var log = new BattleLog(s.Context);
            log.OnJudgmentSettled(Batch(s, 1, Event(s, 1, (BattleEventKind)999, BattleEventSource.System)));
            Assert.AreEqual("[MISSING:log.event.999]", _text.LogText(log.Last.Lines.Single()));
        }

        [Test]
        public void TrapChain_IsIndentedUnderTheEnemyAttack()
        {
            var s = OfficialBattleFixture.Open("ENC.F1.N1", "BEA", 100);
            s.TryPlay(s.BeginCard(OfficialBattleFixture.Give(s, Thorn).InstanceId));
            Assert.AreEqual("함정 설치: 가시 덫", s.Log.Lines.Where(l => l.Kind == BattleEventKind.TrapInstalled).Select(_text.LogText).Single());
            Assert.IsTrue(s.TryEndTurn());
            var lines = s.Log.Lines.ToList();
            int trap = lines.FindIndex(l => l.Kind == BattleEventKind.TrapFired);
            Assert.AreEqual("함정 발동: 가시 덫", _text.LogText(lines[trap]));
            var attack = lines.Take(trap).Last(l => l.Kind == BattleEventKind.EnemyActionResolved);
            StringAssert.EndsWith(": 직접 공격", _text.LogText(attack));
            Assert.AreEqual((0, 1, 2), (attack.Depth, lines[trap].Depth, lines[trap + 1].Depth));
            StringAssert.Contains(": 피해 5, 흡수 ", _text.LogText(lines[trap + 1]));
            Assert.AreEqual(attack.ActorUnitId, lines[trap + 1].TargetUnitId, "함정은 공격한 적을 맞힌다");
        }

        [Test]
        public void AutoAttack_IsMarked_AndASingleAttackIsNot()
        {
            var s = OfficialBattleFixture.Open("ENC.F1.N1", "NEC", 100);
            var ally = OfficialBattleFixture.Give(s, "RD15_C_NEC_SM01");
            var flow = s.BeginCard(ally.InstanceId);
            Assert.IsTrue(flow.Ready && s.TryPlay(flow));
            s.TryEndTurn();
            var step = s.StepAutoAttack(null);
            Assert.AreEqual(AutoAttackStop.None, step.Stop);
            var line = s.Log.Lines.Last(l => l.Kind == BattleEventKind.ActionExecuted);
            StringAssert.StartsWith("전체 자동 공격 · ", _text.LogText(line));
            Assert.AreEqual((step.Attacker.UnitId, step.Target.UnitId), (line.ActorUnitId, line.TargetUnitId));

            s.TryEndTurn();
            var next = s.NextAutoAttack(null);
            Assert.AreEqual(AutoAttackStop.None, next.Stop);
            Assert.IsTrue(s.TryAttack(next.Attacker.UnitId, next.Target.UnitId));
            StringAssert.DoesNotContain("자동", _text.LogText(s.Log.Lines.Last(l => l.Kind == BattleEventKind.ActionExecuted)));
        }

        [Test]
        public void Rounds_AreSeparated_AndOnlyTheLast300LinesStay()
        {
            var s = OfficialBattleFixture.Open("ENC.F1.N1", "NEC", 100);
            Assert.AreEqual("라운드 1", _text.LogText(s.Log.Lines[0]));
            Assert.IsTrue(s.Log.Lines[0].IsRound);
            s.TryEndTurn();
            CollectionAssert.AreEqual(new[] { 1, 2 }, s.Log.Lines.Where(l => l.IsRound).Select(l => l.Round));

            var log = new BattleLog(s.Context);
            for (int i = 1; i <= 350; i++) log.OnJudgmentSettled(Batch(s, i, Event(s, i, BattleEventKind.EmergencyStopped, BattleEventSource.System)));
            Assert.AreEqual((BattleLog.Limit, 351), (log.Lines.Count, log.Total));
            Assert.AreEqual((51, 350), (log.Lines[0].EventSequence.Value, log.Lines[299].EventSequence.Value));
        }

        [Test]
        public void Absorbed_IsWrittenOnTheDamageLine()
        {
            var s = OfficialBattleFixture.Open("ENC.F1.N1", "NEC", 100);
            var player = s.Context.Player.EntityId;
            var log = new BattleLog(s.Context);
            log.OnJudgmentSettled(Batch(s, 1,
                Event(s, 1, BattleEventKind.StatusChanged, BattleEventSource.System, player, "Shield#1:Absorb:N0/E0", -4, 0),
                Event(s, 2, BattleEventKind.DamageApplied, BattleEventSource.EnemyAction, player, "Damage", -3, 50),
                Event(s, 3, BattleEventKind.DamageApplied, BattleEventSource.EnemyAction, player, "Damage", -2, 48),
                Event(s, 4, BattleEventKind.StatusChanged, BattleEventSource.System, player, "Shield#2:New:N5/E0", 5, 5)));
            CollectionAssert.AreEqual(new[] { "플레이어: 피해 3, 흡수 4", "플레이어: 피해 2, 흡수 0", "플레이어: 보호막 +5" }, log.Last.Lines.Select(_text.LogText));
            CollectionAssert.AreEqual(new[] { 1 }, log.Last.Hidden);
        }

        [Test]
        public void Reinforcement_ShowsTheArrivalAndTheCount_NotWhoIsWaiting()
        {
            var seen = 0;
            foreach (string encounter in new[] { "ENC.F1.N2", "ENC.F1.N3", "ENC.F2.N1", "ENC.F2.N2", "ENC.F2.N3", "ENC.F3.N1" })
            {
                var s = OfficialBattleFixture.Open(encounter, "NEC", 100);
                if (s.Context.EnemyReserveQueueCount == 0) continue;
                var target = s.Context.Enemies.First(e => !e.IsDead);
                target.CurrentHP = 1;
                s.TryPlay(s.BeginCard(OfficialBattleFixture.Give(s, Thorn).InstanceId));
                s.TryEndTurn();
                foreach (var line in s.Log.Lines.Where(l => l.Key == "log.reinforce"))
                {
                    seen++;
                    CollectionAssert.AreEqual(new[] { "target", "count" }, line.Args.Select(a => a.Name));
                    StringAssert.IsMatch(@"^.+ 등장\. 대기 적 \d+$", _text.LogText(line));
                }
            }
            Assert.Greater(seen, 0);
        }

        [Test]
        public void Log_ChangesNeitherTheBattleNorItsRandomness()
        {
            string[] Run(bool withLog)
            {
                var s = OfficialBattleFixture.Open("ENC.F1.E1", "BEA", 77);
                var sink = new RecordingBattleEventSink();
                s.Context.EventSink = withLog ? (IBattleEventSink)new BattleLog(s.Context, sink) : sink;
                PlayRounds(s, 4);
                return sink.SnapshotBatches().Select(b => b.RngConsumedEnd + ":" + string.Join(",", b.Events.Select(e => e.Kind + "/" + e.DeltaValue + "/" + e.AfterValue + "/" + e.TargetEntityId?.Sequence))).ToArray();
            }
            var expected = Run(false);
            Assert.Greater(expected.Length, 10);
            CollectionAssert.AreEqual(expected, Run(true));
        }

        [Test]
        public void Paused_KeepsTheLogReadable()
        {
            var s = OfficialBattleFixture.Open("ENC.F1.N1", "NEC", 100);
            int before = s.Log.Total;
            s.Pause();
            Assert.IsFalse(s.TryEndTurn());
            Assert.AreEqual(before, s.Log.Total);
            Assert.IsNotEmpty(s.Log.Lines.Select(_text.LogText).ToArray());
        }

        static BattleEventRecord Event(BattleScreenSession s, int sequence, BattleEventKind kind, BattleEventSource source,
            BattleEntityId? target = null, string detail = "", int? delta = null, int? after = null) =>
            new BattleEventRecord(s.Context.SessionId, new JudgmentUnitId(s.Context.SessionId, 1), sequence, null, sequence, BattleEventStage.Primary, kind, source,
                null, target, null, delta, after, detail, null, null);

        static JudgmentEventBatch Batch(BattleScreenSession s, int judgment, params BattleEventRecord[] events) =>
            new JudgmentEventBatch(s.Context.SessionId, 1, new JudgmentUnitId(s.Context.SessionId, judgment), new JudgmentInputRecord("Test"), "TEST", 0, 0, default, events);
    }
}
