using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>IMP-051 (#236): 설정 편집, 색약 보정, 게임 안내 조건 (RC-UI08·RC-UI09).</summary>
    [Category("IMP_051")]
    public sealed class Imp051TitleSettingsGuideTests
    {
        sealed class FakeDisplay : IAppDisplay
        {
            public int MonitorWidth { get; set; } = 2560;
            public int MonitorHeight { get; set; } = 1440;
            public readonly List<(int, int, AppScreenMode)> Screens = new List<(int, int, AppScreenMode)>();
            public bool? VSync;
            public void SetScreen(int width, int height, AppScreenMode mode) => Screens.Add((width, height, mode));
            public void SetVSync(bool on) => VSync = on;
        }

        string _dir;
        FakeDisplay _display;

        [SetUp]
        public void SetUp()
        {
            _dir = Path.Combine(Path.GetTempPath(), "dl-imp051-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            _display = new FakeDisplay();
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_dir, true);

        SettingsEditor Editor() => new SettingsEditor(new AppSettingsStore(_dir), _display);
        AppSettings Saved() => new AppSettingsStore(_dir).Current;

        // ===== 시작 유물 (RD-12 L01, RD-17 §2, RD-20 §4.2) =====

        static string CatalogDirectory()
        {
            var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "DarkLegion", "OfficialCatalog"))) dir = dir.Parent;
            Assert.NotNull(dir, "저장소 루트를 찾지 못했습니다");
            return Path.Combine(dir.FullName, "DarkLegion", "OfficialCatalog");
        }

        [TestCase("NEC")] [TestCase("ELE")] [TestCase("BEA")] [TestCase("HOL")]
        public void NewRun_StartsWithOneRandomNormalRelic(string classId)
        {
            // IMP-109 (UD-02 A, D-113·D-114): 무작위 일반 유물 시작 지급 폐지 → 클래스 전용 시작 유물 1종 고정 지급.
            var official = OfficialProductCatalog.LoadRequired(CatalogDirectory());
            string expectedStarter = official.ClassConfig(classId).StartRelicId;
            var meta = MetaSaveDTO.New();
            meta.UnlockedClasses.AddRange(new[] { "ELE", "BEA", "HOL" });
            var profile = RunStartProfile.FromMeta(meta);
            var seen = new HashSet<string>();
            for (long seed = 1; seed <= 60; seed++)
            {
                var run = official.TryStartOfficialRun("R" + seed, seed, classId, profile).Run;
                var record = run.OwnedRelicRecords.Single();
                Assert.AreEqual(RelicAcquireChannel.RunStart, record.Source);
                Assert.IsTrue(official.Relics.TryGet(record.RelicId, out var def));
                Assert.AreEqual(RelicCategory.Starter, def.Category);
                Assert.AreEqual(expectedStarter, record.RelicId);
                CollectionAssert.AreEqual(new[] { expectedStarter }, run.Relics);
                seen.Add(record.RelicId);
                var again = official.TryStartOfficialRun("R" + seed, seed, classId, profile).Run;
                Assert.AreEqual(record.RelicId, again.Relics.Single(), "같은 시드는 같은 유물");
            }
            Assert.AreEqual(1, seen.Count, "모든 시드에서 클래스 고정 시작 유물 1종");
        }

        // ===== 설정 =====

        [Test]
        public void Default_IsTheLargestResolutionTheMonitorSupports()
        {
            var e = Editor();
            CollectionAssert.AreEqual(new[] { (1280, 720), (1920, 1080), (2560, 1440) }, e.Supported);
            Assert.AreEqual((2560, 1440, AppScreenMode.Borderless), (e.Width, e.Height, e.Mode));
            _display.MonitorWidth = 1366; _display.MonitorHeight = 768;
            Assert.AreEqual((1280, 720), (Editor().Width, Editor().Height));
            _display.MonitorWidth = 1024; _display.MonitorHeight = 600;
            CollectionAssert.AreEqual(new[] { (1280, 720) }, Editor().Supported, "가장 작은 값은 항상 남는다");
        }

        [Test]
        public void SavedResolution_TheMonitorNoLongerSupports_FallsBack()
        {
            new AppSettingsStore(_dir).Update(s => { s.Width = 3840; s.Height = 2160; });
            var e = Editor();
            e.ApplySaved();
            Assert.AreEqual((2560, 1440, AppScreenMode.Borderless), _display.Screens.Single());
        }

        [Test]
        public void ScreenChange_IsSavedOnlyAfterConfirmation()
        {
            var e = Editor();
            e.StepResolution(-1);
            e.StepMode(1);
            Assert.IsTrue(e.ScreenChanged);
            Assert.IsEmpty(_display.Screens, "적용 전에는 화면을 바꾸지 않는다");
            e.ApplyScreen(100);
            Assert.IsTrue(e.WaitingConfirmation);
            Assert.AreEqual(0, Saved().Width);
            e.Keep();
            Assert.IsFalse(e.WaitingConfirmation);
            Assert.AreEqual((e.Width, e.Height, e.Mode), (Saved().Width, Saved().Height, Saved().Mode));
            Assert.AreEqual((1920, 1080), (Saved().Width, Saved().Height));
        }

        [Test]
        public void ScreenChange_RevertsAfterFifteenSeconds()
        {
            var e = Editor();
            e.StepResolution(-1);
            e.ApplyScreen(100);
            Assert.IsFalse(e.Tick(114.9));
            Assert.AreEqual(1, e.SecondsLeft(114.9));
            Assert.IsTrue(e.Tick(115));
            Assert.AreEqual((2560, 1440, AppScreenMode.Borderless), _display.Screens.Last());
            Assert.AreEqual((2560, 1440, false, 0), (e.Width, e.Height, e.WaitingConfirmation, Saved().Width));
        }

        [Test]
        public void ClosingWithoutApply_DropsTheDraft()
        {
            var e = Editor();
            e.StepResolution(-1);
            e.Discard();
            Assert.AreEqual((2560, 1440, false), (e.Width, e.Height, e.ScreenChanged));
            Assert.IsEmpty(_display.Screens);
        }

        [Test]
        public void ImmediateItems_ApplyAndPersistAtOnce_AndDefaultsRestoreThem()
        {
            var e = Editor();
            e.SetVSync(false);
            e.StepColorMode(1);
            e.SetGuide(false);
            Assert.AreEqual(false, _display.VSync);
            Assert.AreEqual((false, AppColorMode.RedGreen, false), (Saved().VSync, Saved().ColorMode, Saved().TutorialEnabled));
            e.StepResolution(-1);
            e.ApplyScreen(0);
            e.Keep();
            e.ResetToDefaults();
            Assert.AreEqual((true, AppColorMode.Off, true), (Saved().VSync, Saved().ColorMode, Saved().TutorialEnabled));
            Assert.IsTrue(e.ScreenChanged, "화면 기본값은 적용과 확인을 거친다");
            Assert.AreEqual((2560, 1440, AppScreenMode.Borderless), (e.Width, e.Height, e.Mode));
        }

        // ===== 색약 보정 =====

        [Test]
        public void ColorCorrection_KeepsGrays_AndOffChangesNothing()
        {
            Assert.AreEqual((0.8f, 0.2f, 0.1f), ColorVision.Correct(AppColorMode.Off, 0.8f, 0.2f, 0.1f));
            foreach (var mode in new[] { AppColorMode.RedGreen, AppColorMode.BlueYellow })
            {
                var g = ColorVision.Correct(mode, 0.4f, 0.4f, 0.4f);
                Assert.AreEqual(0.4f, g.r, 0.01f); Assert.AreEqual(0.4f, g.g, 0.01f); Assert.AreEqual(0.4f, g.b, 0.01f);
            }
        }

        [TestCase(AppColorMode.RedGreen, 0.75f, 0.35f, 0.2f, 0.45f, 0.55f, 0.2f)]
        [TestCase(AppColorMode.BlueYellow, 0.3f, 0.6f, 0.75f, 0.3f, 0.68f, 0.5f)]
        public void ColorCorrection_SeparatesConfusableColors(AppColorMode mode, float r1, float g1, float b1, float r2, float g2, float b2)
        {
            double Distance((float r, float g, float b) a, (float r, float g, float b) b) =>
                Math.Sqrt(Math.Pow(a.r - b.r, 2) + Math.Pow(a.g - b.g, 2) + Math.Pow(a.b - b.b, 2));
            double before = Distance(ColorVision.Simulate(mode, r1, g1, b1), ColorVision.Simulate(mode, r2, g2, b2));
            var c1 = ColorVision.Correct(mode, r1, g1, b1);
            var c2 = ColorVision.Correct(mode, r2, g2, b2);
            double after = Distance(ColorVision.Simulate(mode, c1.r, c1.g, c1.b), ColorVision.Simulate(mode, c2.r, c2.g, c2.b));
            Assert.Greater(after, before * 1.1);
        }

        // ===== 게임 안내 =====

        static OfficialProductCatalog _official;
        static OfficialProductCatalog LoadOfficial()
        {
            var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "DarkLegion", "OfficialCatalog"))) dir = dir.Parent;
            Assert.IsNotNull(dir, "DarkLegion/OfficialCatalog 필요");
            return OfficialProductCatalog.LoadRequired(Path.Combine(dir.FullName, "DarkLegion", "OfficialCatalog"));
        }
        static OfficialProductCatalog Official => _official ??= LoadOfficial();

        RunScreenSession Run(string classId = "NEC")
        {
            var s = new RunScreenSession(_dir, Official, newRunId: () => "RUN-051", newSeed: () => 51);
            Assert.IsTrue(s.StartNew(classId));
            return s;
        }

        static string Next(AppSettings settings, RunScreenSession s) => GuideFlow.Next(settings, s.ReadModel.CaptureSnapshot(), s.Battle);

        static List<string> ReadAll(AppSettings settings, RunScreenSession s)
        {
            var shown = new List<string>();
            for (string id = Next(settings, s); id != null; id = Next(settings, s)) { shown.Add(id); settings.TutorialSeen.Add(id); }
            return shown;
        }

        [Test]
        public void Guides_AreTheTwentyApprovedIds_WithText()
        {
            Assert.AreEqual((20, 14), (GuideFlow.Ids.Count, GuideFlow.Ids.Count(i => i[0] == 'T')));
            CollectionAssert.AllItemsAreUnique(GuideFlow.Ids);
            Assert.IsTrue(GuideFlow.Ids.All(AppSettings.IsPlainId));
        }

        [Test]
        public void MapGuide_ShowsOnce_AndNotOnTheTitleOrWhenDisabled()
        {
            var settings = new AppSettings();
            Assert.IsNull(GuideFlow.Next(settings, new RunScreenSession(_dir, Official).ReadModel.CaptureSnapshot(), null));
            var s = Run();
            settings.TutorialEnabled = false;
            Assert.IsNull(Next(settings, s));
            settings.TutorialEnabled = true;
            CollectionAssert.AreEqual(new[] { "T10" }, ReadAll(settings, s));
        }

        [Test]
        public void BattleGuides_FollowWhatThePlayerSees()
        {
            var settings = new AppSettings();
            var s = Run();
            Assert.IsTrue(s.EnterNode());
            CollectionAssert.AreEqual(new[] { "T01", "T04" }, ReadAll(settings, s), "첫 행동과 예고만 유효하다");
            var card = s.Battle.Capture().Hand.First(c => c.Type == CardType.Monster && c.Playable);
            Assert.IsTrue(s.Battle.TrySummon(card.InstanceId, SlotPosition.Front));
            CollectionAssert.AreEqual(new[] { "T02", "T03" }, ReadAll(settings, s).Take(2));
        }

        [Test]
        public void EndTurnGuide_WaitsUntilNothingIsLeftToDo()
        {
            var settings = new AppSettings();
            var s = Run();
            s.EnterNode();
            CollectionAssert.DoesNotContain(ReadAll(settings, s), "T07");
            for (int guard = 0; guard < 10; guard++)
            {
                var snap = s.Battle.Capture();
                var card = snap.Hand.FirstOrDefault(c => c.Type == CardType.Monster && c.Playable);
                int slot = Array.FindIndex(snap.Allies, a => !a.Occupied);
                if (card == null || slot < 0 || !s.Battle.TrySummon(card.InstanceId, (SlotPosition)slot)) break;
            }
            CollectionAssert.Contains(ReadAll(settings, s), "T07");
        }

        [Test]
        public void Guides_DoNotChangeTheRunOrTheBattle()
        {
            var s = Run();
            s.EnterNode();
            string file = Path.Combine(_dir, OfficialRunCheckpointStore.FileName);
            string before = File.ReadAllText(file) + s.Battle.Context.Turn + "|" + string.Join(",", s.Battle.Context.Player.Deck.Hand.Select(c => c.InstanceId));
            ReadAll(new AppSettings(), s);
            Assert.AreEqual(before, File.ReadAllText(file) + s.Battle.Context.Turn + "|" + string.Join(",", s.Battle.Context.Player.Deck.Hand.Select(c => c.InstanceId)));
        }

        [Test]
        public void EveryPlayableClass_StartsAtFloorOneNodeOne_OnTheFiveFloorMap()
        {
            // 해금 검사는 Core 세션이 맡는다. 여기서는 화면이 쓰는 시작 자료가 4클래스 모두 있는지 본다.
            foreach (string id in new[] { "NEC", "ELE", "BEA", "HOL" })
            {
                var c = Official.Classes[id];
                Assert.AreEqual((10, 3), (c.StartDeckCardIds.Count, c.BaseCrystal), id);
            }
            var run = Run().ReadModel.CaptureSnapshot().Run;
            Assert.AreEqual((1, 1, 45), (run.Floor, run.Node, run.TotalNodes));
        }

        [Test]
        public void LockedClassAndNeutral_CannotStart()
        {
            foreach (string id in new[] { "ELE", "BEA", "HOL", "NEU" })
            {
                var s = new RunScreenSession(_dir, Official);
                Assert.IsFalse(s.StartNew(id), id);
                Assert.AreEqual(RunScreen.Title, s.Screen);
                Assert.IsFalse(File.Exists(Path.Combine(_dir, OfficialRunCheckpointStore.FileName)), id);
            }
        }
    }
}
