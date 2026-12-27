using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-057B (#246) 공식 런 화면 조정자: 저장 단계별 이어하기, 실패 시점별 허용 버튼, 정산 1회, 원본 보호 (RC-UI27·RC-UI28).
    /// Core 저장 규칙은 IMP-047~049B 시험이 맡고 여기서는 화면 단계와 연결만 본다.
    /// </summary>
    [Category("IMP_057B")]
    public sealed class Imp057bRunScreenSessionTests
    {
        internal static OfficialProductCatalog _official;
        readonly List<string> _dirs = new List<string>();

        /// <summary>실제 디스크 위에서 지정한 파일의 쓰기만 실패시킨다.</summary>
        sealed class FaultFs : ISaveFileSystem
        {
            readonly PhysicalSaveFileSystem _p = new PhysicalSaveFileSystem();
            public string FailWritesTo;
            public string FailDeletesOf;

            void Check(string path, string target)
            {
                if (target != null && Path.GetFileName(path).StartsWith(target, StringComparison.Ordinal)) throw new IOException("injected");
            }

            public void CreateDirectory(string path) => _p.CreateDirectory(path);
            public bool Exists(string path) => _p.Exists(path);
            public string ReadAllText(string path) => _p.ReadAllText(path);
            public void WriteAllText(string path, string contents) { Check(path, FailWritesTo); _p.WriteAllText(path, contents); }
            public void Move(string source, string destination) => _p.Move(source, destination);
            public void Replace(string source, string destination) => _p.Replace(source, destination);
            public void Delete(string path) { Check(path, FailDeletesOf); _p.Delete(path); }
            public string[] GetFiles(string path, string pattern) => _p.GetFiles(path, pattern);
        }

        sealed class ManualClock : IRunPlayClock
        {
            public long Now;
            public long MonotonicMilliseconds => Now;
        }

        [OneTimeSetUp]
        public void LoadCatalog() => EnsureCatalog();

        internal static void EnsureCatalog()
        {
            if (_official != null) return;
            var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "DarkLegion", "OfficialCatalog"))) dir = dir.Parent;
            Assert.IsNotNull(dir, "DarkLegion/OfficialCatalog 필요");
            _official = OfficialProductCatalog.LoadRequired(Path.Combine(dir.FullName, "DarkLegion", "OfficialCatalog"));
        }

        [TearDown]
        public void CleanDirectories()
        {
            foreach (string d in _dirs)
                if (Directory.Exists(d)) Directory.Delete(d, true);
            _dirs.Clear();
        }

        string NewDir()
        {
            string d = Path.Combine(Path.GetTempPath(), "dl-imp057b-" + Guid.NewGuid().ToString("N"));
            _dirs.Add(d);
            Directory.CreateDirectory(d);
            return d;
        }

        internal static RunScreenSession Open(string dir, ISaveFileSystem files = null, IRunPlayClock clock = null, long seed = 47001L)
        {
            int id = 0;
            return new RunScreenSession(dir, _official, null, files, clock, () => "RUN-057B-" + ++id + "-" + Guid.NewGuid().ToString("N"), () => seed);
        }

        internal static RunViewModel View(RunScreenSession s) => s.ReadModel.CaptureSnapshot();

        internal static string RunFile(string dir) => Path.Combine(dir, OfficialRunCheckpointStore.FileName);

        static OfficialRunSavePhase PhaseOnDisk(string dir)
        {
            Assert.AreEqual(OfficialCheckpointStatus.Ok, new OfficialRunCheckpointStore(dir).TryLoad(_official, out var dto, out _, out string error), error);
            return dto.Phase;
        }

        internal static void Judge(BattleContext ctx, Action<BattleContext> act) =>
            ctx.ExecuteJudgment(new JudgmentInputRecord("Imp057B", ctx.Player.EntityId), act, JudgmentInputKind.System);

        internal static void Win(BattleContext ctx)
        {
            for (int wave = 0; wave < 6 && ctx.Outcome == BattleOutcome.None; wave++)
            {
                Judge(ctx, c =>
                {
                    foreach (var e in c.Enemies.Where(x => !x.IsDead).ToList())
                        c.Queue.EnqueueMain(new DamageAction { Source = c.Player, Target = e, BaseDamage = 9999, IgnoreShield = true, IgnoreDefense = true });
                });
                if (ctx.Outcome == BattleOutcome.None) { ctx.StartPlayerTurn(); ctx.EndPlayerTurn(); }
            }
            Assert.AreEqual(BattleOutcome.Victory, ctx.Outcome);
        }

        internal static void Lose(BattleContext ctx)
        {
            Judge(ctx, c => c.Queue.EnqueueMain(new DamageAction
            {
                Source = c.Enemies.First(e => !e.IsDead), Target = c.Player, BaseDamage = 9999, IgnoreShield = true, IgnoreDefense = true
            }));
            Assert.AreEqual(BattleOutcome.Defeat, ctx.Outcome);
        }

        /// <summary>화면 명령만으로 현재 칸을 끝낸다.</summary>
        internal static void PlayNode(RunScreenSession s)
        {
            string at = View(s).Run.NodeId;
            if (s.Screen == RunScreen.Map) Assert.IsTrue(s.EnterNode(), at + " enter " + View(s).RejectedReason);
            for (int guard = 0; guard < 12 && s.Error == null && s.Screen != RunScreen.Map && s.Screen != RunScreen.Result; guard++) Step(s, at);
            Assert.IsNull(s.Error, at + " " + s.Error?.Code);
        }

        internal static void Step(RunScreenSession s, string at)
        {
            var view = View(s);
            switch (s.Screen)
            {
                case RunScreen.Battle:
                    Win(s.Battle.Context);
                    Assert.IsTrue(s.FinishBattle(), at + " finish " + View(s).RejectedReason);
                    break;
                case RunScreen.Reward:
                    Assert.IsTrue(s.ConfirmReward(view.Reward == null || view.Reward.CanSkipCard ? (int?)null : 0), at + " reward " + View(s).RejectedReason + " " + s.Error?.Kind + " " + s.Error?.Code);
                    break;
                case RunScreen.Shop:
                    Assert.IsTrue(s.LeaveShop(), at + " shop");
                    break;
                case RunScreen.Rest:
                    if (view.NodeEffectConfirmed) Assert.IsTrue(s.CompleteNode());
                    else if (!s.RestHeal()) Assert.IsTrue(s.RestAcquireBuff(view.Rest.BuffCandidates[0].Id), at + " rest");
                    break;
                case RunScreen.Event:
                    if (view.NodeEffectConfirmed) { Assert.IsTrue(s.CompleteNode()); break; }
                    foreach (int option in new[] { 3, 2, 1 })
                        if (s.SelectEvent(new OfficialEventRequest { Option = option, SkipCard = true }) && (View(s).NodeEffectConfirmed || s.Screen != RunScreen.Event)) return;
                    Assert.Fail(at + " event unresolved: " + View(s).RejectedReason);
                    break;
                default:
                    Assert.Fail(at + " unexpected screen " + s.Screen);
                    break;
            }
        }

        internal static void PlayTo(RunScreenSession s, Func<RunSummaryView, bool> stop)
        {
            for (int guard = 0; guard < 60; guard++)
            {
                if (stop(View(s).Run)) return;
                PlayNode(s);
            }
            Assert.Fail("목표 칸에 도달하지 못함");
        }

        // ===== 타이틀 상태표 (RD-20 §4.1) =====

        [Test]
        public void Title_WithNoSave_AllowsOnlyNewRun_AndWritesNothing()
        {
            string dir = NewDir();
            var title = View(Open(dir)).Title;
            Assert.AreEqual((RunSlotState.Empty, true, false, false), (title.Slot, title.CanStartNew, title.CanContinue, title.CanResumeSettlement));
            CollectionAssert.AreEqual(new[] { "NEC" }, title.Profile.UnlockedClassIds.ToArray());
            Assert.IsFalse(title.HasLegacySave);
            Assert.IsEmpty(Directory.GetFiles(dir), "타이틀은 파일을 만들지 않는다");
        }

        [Test]
        public void Title_WithActiveRun_AllowsOnlyContinue_AndRefusesNewRun()
        {
            string dir = NewDir();
            var s = Open(dir);
            Assert.IsTrue(s.StartNew("NEC"));
            Assert.IsTrue(s.ReturnToTitle());
            var title = View(s).Title;
            Assert.AreEqual((RunSlotState.InProgress, false, true, false), (title.Slot, title.CanStartNew, title.CanContinue, title.CanResumeSettlement));
            Assert.AreEqual(("NEC", 1, 1, 80, 80), (title.ClassId, title.Floor, title.Node, title.Hp, title.MaxHp));
            byte[] before = File.ReadAllBytes(RunFile(dir));
            Assert.IsFalse(s.StartNew("NEC"));
            CollectionAssert.AreEqual(before, File.ReadAllBytes(RunFile(dir)));
        }

        [TestCase("damaged", RunErrorKind.SaveDamaged)]
        [TestCase("fingerprint", RunErrorKind.ContentChanged)]
        [TestCase("definition", RunErrorKind.DefinitionMismatch)]
        [TestCase("future", RunErrorKind.UnsupportedVersion)]
        [TestCase("v3", RunErrorKind.PreviousVersion)]
        public void Title_WithUnusableOfficialSave_BlocksBothStarts_OffersOnlyLeave_AndKeepsTheFile(string kind, RunErrorKind expected)
        {
            string dir = NewDir();
            Assert.IsTrue(Open(dir).StartNew("NEC"));
            string path = RunFile(dir), json = File.ReadAllText(path);
            if (kind == "damaged") File.WriteAllText(path, json.Substring(0, json.Length / 2));
            if (kind == "fingerprint") File.WriteAllText(path, json.Replace(_official.ContentFingerprint, new string('a', 64)));
            if (kind == "definition") File.WriteAllText(path, ReplaceFirst(json, "\"CardId\":\"", "\"CardId\":\"NO_SUCH_"));
            if (kind == "future") File.WriteAllText(path, json.Replace("\"SaveVersion\":4", "\"SaveVersion\":5"));
            if (kind == "v3") { File.Delete(path); path = Path.Combine(dir, OfficialRunCheckpointStore.PreviousVersionFileName); File.WriteAllText(path, "{}"); }
            byte[] original = File.ReadAllBytes(path);

            var s = Open(dir);
            var title = View(s).Title;
            Assert.AreEqual((RunSlotState.Blocked, false, false), (title.Slot, title.CanStartNew, title.CanContinue));
            Assert.AreEqual(expected, title.Problem.Kind);
            Assert.IsFalse(s.StartNew("NEC"));
            Assert.IsFalse(s.Resume());
            Assert.AreEqual((expected, false, false, true, true),
                (s.Error.Kind, s.Error.CanRetrySave, s.Error.CanRetryBattle, s.Error.CanReturnToTitle, s.Error.CanQuit));
            Assert.IsTrue(s.ReturnToTitle());
            CollectionAssert.AreEqual(original, File.ReadAllBytes(path), "원본 보존");
        }

        static string ReplaceFirst(string text, string from, string to)
        {
            int at = text.IndexOf(from, StringComparison.Ordinal);
            Assert.GreaterOrEqual(at, 0, from);
            return text.Substring(0, at) + to + text.Substring(at + from.Length);
        }

        [Test]
        public void LegacySaves_AreReported_NeverReadAndNeverChanged_WhileOfficialRunIsPlayedToSettlement()
        {
            string dir = NewDir();
            string slot = Path.Combine(dir, LegacySaveFiles.RunFileName), meta = Path.Combine(dir, LegacySaveFiles.MetaFileName);
            File.WriteAllText(slot, "legacy-run");
            File.WriteAllText(meta, "legacy-meta");
            var stamp = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(slot, stamp);
            File.SetLastWriteTimeUtc(meta, stamp);
            var s = Open(dir);
            Assert.IsTrue(View(s).Title.HasLegacySave);
            Assert.IsTrue(View(s).Title.CanStartNew, "레거시만 있으면 새 런을 시작할 수 있다");
            Assert.IsTrue(s.StartNew("NEC"));
            PlayNode(s);
            Assert.IsTrue(s.Forfeit());
            Assert.AreEqual(RunScreen.Result, s.Screen);
            Assert.AreEqual(("legacy-run", "legacy-meta"), (File.ReadAllText(slot), File.ReadAllText(meta)));
            Assert.AreEqual((stamp, stamp), (File.GetLastWriteTimeUtc(slot), File.GetLastWriteTimeUtc(meta)));
        }

        [Test]
        public void UnreadableProfile_IsNotReplaced_AndBlocksNewRun()
        {
            string dir = NewDir(), path = Path.Combine(dir, OfficialProfileFileStore.FileName);
            File.WriteAllText(path, "broken");
            var s = Open(dir);
            Assert.AreEqual(RunErrorKind.ProfileUnreadable, View(s).Title.Problem.Kind);
            Assert.IsNull(View(s).Title.Profile);
            Assert.IsFalse(s.StartNew("NEC"));
            Assert.AreEqual("broken", File.ReadAllText(path));
            Assert.IsFalse(File.Exists(RunFile(dir)));
        }

        [TestCase("ELE")]
        [TestCase("NEU")]
        public void LockedClasses_CannotStart_AndNoRunIsWritten(string classId)
        {
            string dir = NewDir();
            var s = Open(dir);
            Assert.IsFalse(s.StartNew(classId));
            Assert.AreEqual(RunScreen.Title, s.Screen);
            Assert.IsFalse(File.Exists(RunFile(dir)));
        }

        // ===== 저장 단계 7종 이어하기 =====

        [TestCase(OfficialRunSavePhase.Map, RunScreen.Map)]
        [TestCase(OfficialRunSavePhase.BattleEntry, RunScreen.Battle)]
        [TestCase(OfficialRunSavePhase.RewardPending, RunScreen.Reward)]
        [TestCase(OfficialRunSavePhase.ShopOpen, RunScreen.Shop)]
        [TestCase(OfficialRunSavePhase.EventPending, RunScreen.Event)]
        [TestCase(OfficialRunSavePhase.RestPending, RunScreen.Rest)]
        [TestCase(OfficialRunSavePhase.SettlementPending, RunScreen.Result)]
        public void EverySavePhase_ResumesOnItsOwnScreen(OfficialRunSavePhase phase, RunScreen screen)
        {
            string dir = NewDir();
            var fs = new FaultFs();
            var s = Open(dir, fs);
            Assert.IsTrue(s.StartNew("NEC"));
            switch (phase)
            {
                case OfficialRunSavePhase.BattleEntry:
                    Assert.IsTrue(s.EnterNode());
                    break;
                case OfficialRunSavePhase.RewardPending:
                    Assert.IsTrue(s.EnterNode());
                    Win(s.Battle.Context);
                    Assert.IsTrue(s.FinishBattle());
                    break;
                case OfficialRunSavePhase.ShopOpen:
                    PlayTo(s, r => r.NodeKind == NodeKind.Shop);
                    Assert.IsTrue(s.EnterNode());
                    break;
                case OfficialRunSavePhase.EventPending:
                    PlayTo(s, r => r.NodeKind == NodeKind.Event);
                    Assert.IsTrue(s.EnterNode());
                    break;
                case OfficialRunSavePhase.RestPending:
                    PlayTo(s, r => r.NodeKind == NodeKind.Rest);
                    Assert.IsTrue(s.EnterNode());
                    break;
                case OfficialRunSavePhase.SettlementPending:
                    fs.FailWritesTo = OfficialProfileFileStore.FileName;
                    Assert.IsFalse(s.Forfeit());
                    break;
            }
            Assert.AreEqual(phase, PhaseOnDisk(dir));
            byte[] saved = File.ReadAllBytes(RunFile(dir));

            var again = Open(dir);
            Assert.AreEqual(phase == OfficialRunSavePhase.SettlementPending, View(again).Title.CanResumeSettlement);
            Assert.IsTrue(again.Resume(), again.Error?.Code);
            Assert.AreEqual(screen, again.Screen);
            if (phase == OfficialRunSavePhase.SettlementPending)
            {
                Assert.AreEqual(RunOutcome.Forfeit, View(again).Receipt.Snapshot.Outcome);
                Assert.IsFalse(File.Exists(RunFile(dir)));
                return;
            }
            Assert.AreEqual(phase == OfficialRunSavePhase.BattleEntry, View(again).BattleResumed);
            if (phase != OfficialRunSavePhase.BattleEntry) CollectionAssert.AreEqual(saved, File.ReadAllBytes(RunFile(dir)), "조회만으로 저장을 바꾸지 않는다");
            PlayNode(again);
        }

        [Test]
        public void FullRun_FromFirstNodeToFinalBoss_SettlesVictoryOnce()
        {
            string dir = NewDir();
            var s = Open(dir);
            Assert.IsTrue(s.StartNew("NEC"));
            var floors = new List<int>();
            for (int i = 0; i < 45; i++)
            {
                PlayNode(s);
                if (View(s).Completion?.FloorTransitioned == true) floors.Add(View(s).Completion.NextFloor);
            }
            Assert.AreEqual(RunScreen.Result, s.Screen);
            CollectionAssert.AreEqual(new[] { 2, 3, 4, 5 }, floors);
            var receipt = View(s).Receipt;
            Assert.AreEqual((RunOutcome.Victory, 45), (receipt.Snapshot.Outcome, receipt.Snapshot.CompletedNodeCount));
            Assert.IsTrue(s.ReturnToTitle());
            var title = View(s).Title;
            Assert.IsTrue(title.CanStartNew);
            Assert.AreEqual((1, 0, 0), (title.Profile.VictoryCount, title.Profile.DefeatCount, title.Profile.ForfeitCount));
            CollectionAssert.IsSubsetOf(receipt.NewUnlockIds.Where(id => id.Length == 3), title.Profile.UnlockedClassIds);
        }

        /// <summary>
        /// 공식 런은 폐기된 융합 충전과 레거시 메타 누계를 쌓지 않는다 (#246 "공식 경로의 레거시 호출 0", IP-07 §2 공통 #4).
        /// 전투는 희생·카드 사용·적 처치를 실제로 한 뒤 끝낸다. 레거시 런의 충전은 RunTests와 Imp029b가 그대로 확인한다.
        /// </summary>
        [Test]
        public void OfficialRun_NeverAdvancesRetiredRules()
        {
            var s = Open(NewDir());
            Assert.IsTrue(s.StartNew("NEC"));
            var untouched = MetaPrint(new RunMetaProgressDTO());
            int battles = 0;
            for (int i = 0; i < 45; i++)
            {
                if (s.Screen == RunScreen.Map) Assert.IsTrue(s.EnterNode());
                if (s.Screen == RunScreen.Battle)
                {
                    battles++;
                    var ctx = s.Battle.Context;
                    Assert.AreEqual((0, false), (ctx.Player.FusionCharge, ctx.Player.FreeFusionAvailable), View(s).Run.NodeId);
                    ctx.RecordCardPlayed(0);
                    ctx.MetaSacrifices++;
                    ctx.MetaExecuteKills++;
                    ctx.MetaBossKilledOnFirstTurn = true;
                    ctx.MetaNonSacrificeAllyDeaths++;
                }
                var run = RunOf(s);
                PlayNode(s);
                Assert.AreEqual((0, false, untouched), (run.FusionCharge, run.FreeFusionPending, MetaPrint(run.MetaProgress)), "칸 " + (i + 1));
            }
            Assert.AreEqual(RunScreen.Result, s.Screen);
            Assert.Greater(battles, 20);
        }

        static RunState RunOf(RunScreenSession s) => ((OfficialRunCheckpointSession)typeof(RunScreenSession)
            .GetField("_run", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(s)).Run;

        static string MetaPrint(RunMetaProgressDTO m) => string.Join("|", string.Join(",", m.ClearedFloors), m.TotalSacrifice, m.TotalFusion, m.TotalExecuteKill,
            m.TotalBurnDamage, m.TotalPoisonDamage, m.NoAllyDeathThroughFloor2, m.BossKilledOnFirstTurn, m.CardsPlayed, m.ZeroCostCardsPlayed);

        // ===== 저장 실패 7시점 (RD-20 §11.2) =====

        [Test]
        public void SaveFailureTable_MatchesTheOfficialButtons()
        {
            var leave = new[] { RunSavePoint.StartRun, RunSavePoint.EnterNode, RunSavePoint.CompleteNode, RunSavePoint.Settlement };
            foreach (RunSavePoint point in Enum.GetValues(typeof(RunSavePoint)))
            {
                var error = new RunError(RunErrorKind.SaveFailed, point, "X");
                Assert.AreEqual((true, leave.Contains(point), leave.Contains(point), false),
                    (error.CanRetrySave, error.CanReturnToTitle, error.CanQuit, error.CanRetryBattle), point.ToString());
            }
            var stopped = new RunError(RunErrorKind.EmergencyStopped, null, "X");
            Assert.AreEqual((false, true, false, true), (stopped.CanRetrySave, stopped.CanReturnToTitle, stopped.CanQuit, stopped.CanRetryBattle));
        }

        [TestCase(RunSavePoint.StartRun)]
        [TestCase(RunSavePoint.EnterNode)]
        [TestCase(RunSavePoint.VictoryReward)]
        [TestCase(RunSavePoint.ConfirmEffect)]
        [TestCase(RunSavePoint.CompleteNode)]
        [TestCase(RunSavePoint.EndRun)]
        [TestCase(RunSavePoint.Settlement)]
        public void SaveFailureAtEachPoint_HidesTheResult_LocksEveryCommand_AndRetryContinuesTheSameState(RunSavePoint point)
        {
            string dir = NewDir();
            var fs = new FaultFs();
            var s = Open(dir, fs);
            RunScreen expected;
            Func<bool> act;
            string target = OfficialRunCheckpointStore.FileName;
            if (point != RunSavePoint.StartRun) Assert.IsTrue(s.StartNew("NEC"));
            switch (point)
            {
                case RunSavePoint.StartRun:
                    act = () => s.StartNew("NEC");
                    expected = RunScreen.Map;
                    break;
                case RunSavePoint.EnterNode:
                    act = s.EnterNode;
                    expected = RunScreen.Battle;
                    break;
                case RunSavePoint.VictoryReward:
                    s.EnterNode();
                    Win(s.Battle.Context);
                    act = s.FinishBattle;
                    expected = RunScreen.Reward;
                    break;
                case RunSavePoint.ConfirmEffect:
                    s.EnterNode();
                    Win(s.Battle.Context);
                    s.FinishBattle();
                    act = () => s.ConfirmReward(0);
                    expected = RunScreen.Map;
                    break;
                case RunSavePoint.CompleteNode:
                    PlayTo(s, r => r.NodeKind == NodeKind.Rest);
                    s.EnterNode();
                    Step(s, "rest");
                    act = s.CompleteNode;
                    expected = RunScreen.Map;
                    break;
                case RunSavePoint.EndRun:
                    act = s.Forfeit;
                    expected = RunScreen.Result;
                    break;
                default:
                    act = s.Forfeit;
                    expected = RunScreen.Result;
                    target = OfficialProfileFileStore.FileName;
                    break;
            }
            string at = View(s).Run?.NodeId;
            byte[] before = File.Exists(RunFile(dir)) ? File.ReadAllBytes(RunFile(dir)) : null;
            fs.FailWritesTo = target;
            Assert.IsFalse(act());
            Assert.AreEqual((point, 0), (s.Error.Point.Value, s.Error.FailedRetries));
            Assert.AreEqual(RunErrorPolicy.KeepsConfirmedResultOnLeave(point), s.Error.CanReturnToTitle);
            var view = View(s);
            if (point != RunSavePoint.Settlement)
            {
                Assert.IsNull(view.Run, "저장 전 상태를 화면에 넘기지 않는다");
                Assert.IsTrue(view.Reward == null && view.Completion == null && view.Receipt == null);
                CollectionAssert.AreEqual(before, File.Exists(RunFile(dir)) ? File.ReadAllBytes(RunFile(dir)) : null, "직전 정상본 보존");
            }
            Assert.IsFalse(s.EnterNode() || s.FinishBattle() || s.ConfirmReward(null) || s.CompleteNode() || s.Forfeit() || s.StartNew("NEC") || s.Resume() || s.LeaveShop());
            if (!s.Error.CanReturnToTitle) Assert.IsFalse(s.ReturnToTitle(), "제한 시점");

            Assert.IsFalse(s.Retry());
            Assert.AreEqual((point, 1), (s.Error.Point.Value, s.Error.FailedRetries));
            fs.FailWritesTo = null;
            Assert.IsTrue(s.Retry(), s.Error?.Code);
            Assert.IsNull(s.Error);
            Assert.AreEqual(expected, s.Screen);
            if (point == RunSavePoint.ConfirmEffect || point == RunSavePoint.CompleteNode)
                Assert.AreNotEqual(at, View(s).Run.NodeId, "다음 칸으로 한 번 이동");
            if (point == RunSavePoint.ConfirmEffect) Assert.AreEqual(11, View(s).Run.Deck.Count, "카드 1장만 지급");
            if (expected == RunScreen.Result)
            {
                Assert.IsTrue(s.ReturnToTitle());
                Assert.AreEqual(1, View(s).Title.Profile.ForfeitCount, "정산 1회");
            }
        }

        [Test]
        public void LeavingDuringAnAllowedFailure_KeepsTheLastGoodCheckpoint_AndIsNotAForfeit()
        {
            string dir = NewDir();
            var fs = new FaultFs();
            var s = Open(dir, fs);
            s.StartNew("NEC");
            fs.FailWritesTo = OfficialRunCheckpointStore.FileName;
            Assert.IsFalse(s.EnterNode());
            Assert.IsTrue(s.ReturnToTitle());
            Assert.IsTrue(View(s).Title.CanContinue);
            Assert.AreEqual(0, View(s).Title.Profile.ForfeitCount);
            fs.FailWritesTo = null;
            Assert.IsTrue(s.Resume());
            Assert.AreEqual(RunScreen.Map, s.Screen);
        }

        [Test]
        public void FinalizeFailureAfterProfileCommit_ReusesTheReceipt_AndNeverPaysTwice()
        {
            string dir = NewDir();
            var fs = new FaultFs { FailDeletesOf = OfficialRunCheckpointStore.FileName };
            var s = Open(dir, fs);
            s.StartNew("NEC");
            Assert.IsFalse(s.Forfeit());
            Assert.AreEqual((RunErrorKind.SettlementFailed, RunSavePoint.Settlement), (s.Error.Kind, s.Error.Point.Value));
            Assert.IsTrue(s.ReturnToTitle());
            Assert.IsTrue(View(s).Title.CanResumeSettlement);
            Assert.IsFalse(s.StartNew("NEC"), "정산 대기 중 새 런 차단");
            fs.FailDeletesOf = null;
            Assert.IsTrue(s.Resume());
            Assert.AreEqual(RunScreen.Result, s.Screen);
            s.ReturnToTitle();
            Assert.AreEqual(1, View(s).Title.Profile.ForfeitCount);
        }

        // ===== 전투 종료·비상 중단 =====

        [Test]
        public void Defeat_IsSettledOnce_AndCannotBeResumed()
        {
            string dir = NewDir();
            var s = Open(dir);
            s.StartNew("NEC");
            s.EnterNode();
            Lose(s.Battle.Context);
            Assert.IsTrue(s.FinishBattle());
            Assert.AreEqual((RunScreen.Result, RunOutcome.Defeat), (s.Screen, View(s).Receipt.Snapshot.Outcome));
            Assert.AreEqual((1, 1), (View(s).Receipt.Snapshot.ReachedFloor, View(s).Receipt.Snapshot.ReachedNode), "진 전투 칸이 도달 칸으로 남는다");
            Assert.IsFalse(s.FinishBattle());
            s.ReturnToTitle();
            Assert.AreEqual((1, false), (View(s).Title.Profile.DefeatCount, View(s).Title.CanContinue));
        }

        [Test]
        public void ForfeitDuringABattle_RecordsTheEnteredNode()
        {
            string dir = NewDir();
            var s = Open(dir);
            s.StartNew("NEC");
            s.EnterNode();
            Assert.IsTrue(s.Forfeit());
            Assert.AreEqual((1, 1), (View(s).Receipt.Snapshot.ReachedFloor, View(s).Receipt.Snapshot.ReachedNode));
        }

        [Test]
        public void EmergencyStop_IsNotADefeat_AndRetryOpensANewBattleFromTheSameCheckpoint()
        {
            string dir = NewDir();
            var s = Open(dir);
            s.StartNew("NEC");
            s.EnterNode();
            var first = s.Battle;
            var enemies = first.Capture().Enemies.Select(e => e.DataId).ToArray();
            s.EmergencyStop("TEST");
            Assert.AreEqual((RunErrorKind.EmergencyStopped, true, false), (s.Error.Kind, s.Error.CanRetryBattle, s.Error.CanRetrySave));
            Assert.IsFalse(s.FinishBattle());
            Assert.IsFalse(s.Retry());
            Assert.IsTrue(s.RetryBattle());
            Assert.AreNotSame(first, s.Battle);
            Assert.IsTrue(first.IsClosed);
            Assert.IsTrue(View(s).BattleResumed);
            CollectionAssert.AreEqual(enemies, s.Battle.Capture().Enemies.Select(e => e.DataId).ToArray());
            Assert.AreEqual(OfficialRunSavePhase.BattleEntry, PhaseOnDisk(dir));
        }

        [Test]
        public void ReturnToTitleDuringBattle_ReopensTheBattleFromItsStart()
        {
            string dir = NewDir();
            var s = Open(dir);
            s.StartNew("NEC");
            s.EnterNode();
            Assert.IsTrue(s.Battle.TryEndTurn());
            Assert.IsTrue(s.ReturnToTitle());
            Assert.IsNull(s.Battle);
            Assert.IsTrue(s.Resume());
            Assert.AreEqual((RunScreen.Battle, 1), (s.Screen, s.Battle.Capture().Turn));
        }

        [Test]
        public void PlayTime_CountsOnlyActiveScreens()
        {
            string dir = NewDir();
            var clock = new ManualClock();
            var s = Open(dir, clock: clock);
            s.StartNew("NEC");
            clock.Now += 1000;
            s.SetInactive(true);
            clock.Now += 50000;
            s.SetInactive(false);
            clock.Now += 500;
            Assert.IsTrue(s.Forfeit());
            Assert.AreEqual(1500, View(s).Receipt.Snapshot.ActivePlayMilliseconds);
        }

        [Test]
        public void Commands_FromAnotherScreen_DoNothing()
        {
            string dir = NewDir();
            var s = Open(dir);
            Assert.IsFalse(s.EnterNode() || s.ConfirmReward(0) || s.LeaveShop() || s.RestHeal() || s.CompleteNode() || s.Forfeit() || s.Retry() || s.RetryBattle());
            s.StartNew("NEC");
            byte[] before = File.ReadAllBytes(RunFile(dir));
            Assert.IsFalse(s.ConfirmReward(0) || s.LeaveShop() || s.RestHeal() || s.CompleteNode() || s.FinishBattle() || s.Resume()
                || s.SelectEvent(new OfficialEventRequest { Option = 1 }));
            CollectionAssert.AreEqual(before, File.ReadAllBytes(RunFile(dir)));
        }
    }

    /// <summary>앱 설정 파일 (DC-DAT-05).</summary>
    [Category("IMP_057B")]
    public sealed class AppSettingsTests
    {
        string _dir;

        [SetUp]
        public void SetUp()
        {
            _dir = Path.Combine(Path.GetTempPath(), "dl-settings-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_dir, true);

        string Write(string json)
        {
            string path = Path.Combine(_dir, AppSettingsStore.FileName);
            File.WriteAllText(path, json);
            return path;
        }

        [Test]
        public void MissingFile_UsesDefaults_AndCreatesNothing()
        {
            var s = new AppSettingsStore(_dir).Current;
            Assert.AreEqual((0, 0, AppScreenMode.Borderless, true, AppColorMode.Off), (s.Width, s.Height, s.Mode, s.VSync, s.ColorMode));
            Assert.AreEqual((false, true, 0), (s.TutorialOffered, s.TutorialEnabled, s.TutorialSeen.Count));
            Assert.IsEmpty(Directory.GetFiles(_dir));
        }

        [Test]
        public void ChangedValues_SurviveReopen()
        {
            var store = new AppSettingsStore(_dir);
            Assert.IsTrue(store.Update(s =>
            {
                s.Width = 2560; s.Height = 1440; s.Mode = AppScreenMode.Window; s.VSync = false; s.ColorMode = AppColorMode.BlueYellow;
                s.TutorialOffered = true; s.TutorialEnabled = false; s.TutorialSeen.Add("T01"); s.TutorialSeen.Add("C-NEC-1");
            }));
            var r = new AppSettingsStore(_dir).Current;
            Assert.AreEqual((2560, 1440, AppScreenMode.Window, false, AppColorMode.BlueYellow), (r.Width, r.Height, r.Mode, r.VSync, r.ColorMode));
            Assert.AreEqual((true, false), (r.TutorialOffered, r.TutorialEnabled));
            CollectionAssert.AreEqual(new[] { "C-NEC-1", "T01" }, r.TutorialSeen);
        }

        [Test]
        public void OutOfRangeValues_FallBackOneByOne_AndUnknownFieldsAreIgnored()
        {
            Write("{\"version\":1,\"audio\":{\"bgm\":5},\"display\":{\"width\":1000,\"height\":1000,\"mode\":\"Sideways\",\"vsync\":false},"
                + "\"accessibility\":{\"colorMode\":\"RedGreen\"},\"tutorial\":{\"offered\":3,\"seen\":[\"T02\",7,\"a\\\"b\"]}}");
            var s = new AppSettingsStore(_dir).Current;
            Assert.AreEqual((0, 0, AppScreenMode.Borderless, false, AppColorMode.RedGreen), (s.Width, s.Height, s.Mode, s.VSync, s.ColorMode));
            Assert.IsFalse(s.TutorialOffered);
            CollectionAssert.AreEqual(new[] { "T02" }, s.TutorialSeen);
        }

        [Test]
        public void DamagedFile_IsKeptAsBad_WithoutOverwritingAnEarlierOne()
        {
            string path = Write("{oops");
            Assert.IsTrue(new AppSettingsStore(_dir).Current.VSync);
            Assert.AreEqual("{oops", File.ReadAllText(path + ".bad"));
            Assert.IsFalse(File.Exists(path));
            Write("[1]");
            Assert.IsTrue(new AppSettingsStore(_dir).Current.VSync);
            Assert.AreEqual(("{oops", "[1]"), (File.ReadAllText(path + ".bad"), File.ReadAllText(path + ".bad1")));
        }

        [Test]
        public void WriteFailure_KeepsTheValueForThisSessionOnly()
        {
            string path = Path.Combine(_dir, "file");
            File.WriteAllText(path, "");
            var store = new AppSettingsStore(path); // 폴더 자리에 파일이 있어 쓸 수 없다
            Assert.IsFalse(store.Update(s => s.TutorialEnabled = false));
            Assert.IsTrue(store.LastSaveFailed);
            Assert.IsFalse(store.Current.TutorialEnabled);
        }
    }
}
