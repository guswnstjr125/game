using System.Collections;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace DarkLegion.Tests.PlayMode
{
    /// <summary>IMP-051 (#236): 타이틀 상태표, 클래스 선택, 설정, 게임 안내 화면 (RC-UI08·RC-UI09).</summary>
    [Category("IMP_051")]
    public sealed class Imp051TitleClassSettingsPlayModeTests : RunScreenPlayModeBase
    {
        protected override bool SkipGuides => false;

        AppSettings Saved => new AppSettingsStore(_dir).Current;
        static string Label(string name) => Named(name).GetComponentInChildren<TMP_Text>().text;
        static string Selected => EventSystem.current.currentSelectedGameObject == null ? null : EventSystem.current.currentSelectedGameObject.name;

        void SkipAllGuides()
        {
            Close();
            new AppSettingsStore(_dir).Update(s => { s.TutorialOffered = true; s.TutorialEnabled = false; });
        }

        static void AssertNoMissingText()
        {
            foreach (var text in Object.FindObjectsByType<TMP_Text>(FindObjectsSortMode.None))
            {
                StringAssert.DoesNotContain("[MISSING", text.text, text.name);
                text.ForceMeshUpdate();
                Assert.IsFalse(text.isTextOverflowing, text.name + " 넘침: " + text.text);
            }
        }

        [UnityTest]
        public IEnumerator Title_WithoutASave_OffersNewRunOnly_AndNoTwoFloorButton()
        {
            Assert.IsTrue(Named("NewRun").interactable);
            Assert.IsFalse(Named("ContinueRun").interactable);
            Assert.IsTrue(HasText("다크 레기온"));
            Assert.IsFalse(Object.FindObjectsByType<TMP_Text>(FindObjectsSortMode.None).Any(t => t.text.Contains("2층")));
            Assert.AreEqual("NewRun", Selected);
            AssertNoMissingText();
            yield return Tap(Key.Escape);
            Assert.AreEqual(RunScreen.Title, View.Screen);
            Assert.IsNull(Named("ConfirmCancel"), "타이틀의 Esc는 아무 일도 하지 않는다");
        }

        [UnityTest]
        public IEnumerator Title_WithARunInProgress_BlocksNewRun_AndShowsTheSummaryByName()
        {
            SkipAllGuides();
            yield return Launch();
            yield return StartRun();
            Close();
            yield return Launch();
            Assert.IsFalse(Named("NewRun").interactable);
            Assert.AreEqual("ContinueRun", Selected);
            Assert.IsTrue(HasText("사령술사") && HasText("1층 1번") && HasText("HP 80/80"));
            AssertNoMissingText();
        }

        [UnityTest]
        public IEnumerator Title_WithOnlyALegacySave_KeepsIt_AndAllowsANewRun()
        {
            Close();
            // 레거시 화면이 실제로 쓰는 두 파일이다. 다른 이름을 쓰면 이 시험은 아무것도 보지 못한다.
            string run = Path.Combine(_dir, LegacySaveFiles.RunFileName), meta = Path.Combine(_dir, LegacySaveFiles.MetaFileName);
            File.WriteAllText(run, "legacy-run");
            File.WriteAllText(meta, "legacy-meta");
            yield return Launch();
            Assert.IsTrue(HasText("이전 버전 저장은 그대로 보관"), "레거시 저장이 있음을 알린다");
            yield return StartRun();
            Assert.IsTrue(File.Exists(Path.Combine(_dir, OfficialRunCheckpointStore.FileName)));
            Assert.AreEqual(("legacy-run", "legacy-meta"), (File.ReadAllText(run), File.ReadAllText(meta)));
        }

        [UnityTest]
        public IEnumerator ClassSelect_ShowsFiveClasses_AndLocksTheUnavailable()
        {
            yield return Press("NewRun");
            AssertNoMissingText();
            foreach (string id in new[] { "NEC", "ELE", "BEA", "HOL", "NEU" }) Assert.NotNull(Named("Class_" + id), id);
            Assert.IsTrue(Named("StartRun").interactable);
            Assert.IsTrue(HasText("HP 80") && HasText("크리스탈 3") && HasText("시작 덱 10장") && HasText("기본"));
            foreach (string id in new[] { "ELE", "BEA", "HOL", "NEU" })
            {
                yield return Tap(Key.RightArrow);
                Assert.IsFalse(Named("StartRun").interactable, id);
                AssertNoMissingText();
            }
            yield return Tap(Key.RightArrow);
            Assert.IsTrue(Named("StartRun").interactable, "끝에서 처음으로 돈다");
            Assert.IsFalse(File.Exists(Path.Combine(_dir, OfficialRunCheckpointStore.FileName)));
            yield return Tap(Key.Escape);
            Assert.NotNull(Named("QuitGame"));
        }

        [UnityTest]
        public IEnumerator EnterStartsTheRun_AndTheGuideQuestionComesOnce()
        {
            yield return Press("NewRun");
            yield return Tap(Key.Enter);
            Assert.AreEqual((RunScreen.Map, 1), (View.Screen, _files.RunWrites));
            Assert.AreEqual("GuideShow", Selected, "기본은 안내 보기");
            Named("Node_1").onClick.Invoke();
            yield return Settle();
            Assert.AreEqual(RunScreen.Map, View.Screen, "질문이 열린 동안 진행하지 않는다");
            yield return Press("GuideShow");
            Assert.AreEqual((true, true), (Saved.TutorialOffered, Saved.TutorialEnabled));
            Assert.AreEqual("T10", Get<string>("ShownGuide"));
            AssertNoMissingText();
            Named("Node_1").onClick.Invoke();
            yield return Settle();
            Assert.AreEqual(RunScreen.Map, View.Screen, "안내 중에는 진행 입력을 막는다");
            yield return Tap(Key.Enter);
            Assert.IsNull(Get<string>("ShownGuide"));
            Assert.IsTrue(Saved.TutorialSeen.Contains("T10"));
            yield return Tap(Key.Enter);
            Assert.AreEqual(RunScreen.Battle, View.Screen);
            Assert.AreEqual("T01", Get<string>("ShownGuide"));
        }

        [UnityTest]
        public IEnumerator FirstMap_WithGuidesDisabled_DoesNotOfferOrConsumeGuides()
        {
            Close();
            new AppSettingsStore(_dir).Update(s => s.TutorialEnabled = false);
            yield return Launch();
            Assert.AreEqual((false, false, 0), (Saved.TutorialEnabled, Saved.TutorialOffered, Saved.TutorialSeen.Count));

            yield return StartRun();
            Assert.AreEqual(RunScreen.Map, View.Screen);
            Assert.IsNull(Named("GuideShow"), "OFF 상태에서는 최초 자동 제안을 표시하지 않는다");
            Assert.IsNull(Get<string>("ShownGuide"));
            yield return Press("Node_1");
            Assert.AreEqual(RunScreen.Battle, View.Screen);
            Assert.IsNull(Get<string>("ShownGuide"));
            Assert.AreEqual((false, false, 0), (Saved.TutorialEnabled, Saved.TutorialOffered, Saved.TutorialSeen.Count));
        }

        [UnityTest]
        public IEnumerator SkippingTheGuide_ShowsNothing()
        {
            yield return StartRun();
            yield return Press("GuideSkip");
            Assert.AreEqual((true, false), (Saved.TutorialOffered, Saved.TutorialEnabled));
            yield return Press("Node_1");
            yield return null;
            Assert.IsNull(Get<string>("ShownGuide"));
        }

        [UnityTest]
        public IEnumerator BattleGuide_BlocksTheTurn_AndEscapeClosesOnlyTheGuide()
        {
            yield return StartRun();
            yield return Press("GuideShow");
            yield return Tap(Key.Escape);
            yield return Press("Node_1");
            Assert.AreEqual("T01", Get<string>("ShownGuide"));
            int turn = Session.Battle.Capture().Turn;
            yield return Tap(Key.Space);
            Assert.AreEqual(turn, Session.Battle.Capture().Turn);
            yield return Tap(Key.Escape);
            Assert.IsNull(Get<string>("ShownGuide"));
            Assert.IsNull(Named("ResumeGame"), "일시정지가 같이 열리지 않는다");
            yield return Tap(Key.Space);
            Assert.AreEqual(turn + 1, Session.Battle.Capture().Turn);
        }

        [UnityTest]
        public IEnumerator DisableAll_StopsEveryGuide_AndRestartBringsThemBack()
        {
            yield return StartRun();
            yield return Press("GuideShow");
            yield return Press("GuideDisable");
            Assert.IsFalse(Saved.TutorialEnabled);
            yield return Tap(Key.Escape);
            yield return Press("PauseSettings");
            yield return Press("SettingsGuides");
            AssertNoMissingText();
            foreach (string id in GuideFlow.Ids) Assert.NotNull(Named("Guide_" + id), id);
            yield return Press("Guide_C-HOL-2");
            AssertNoMissingText();
            yield return Press("GuideRestart");
            Assert.AreEqual((true, 0), (Saved.TutorialEnabled, Saved.TutorialSeen.Count));
            yield return Tap(Key.Escape);
            Assert.NotNull(Named("SettingsClose"), "목록만 닫힌다");
            yield return Tap(Key.Escape);
            Assert.NotNull(Named("ResumeGame"));
            yield return Tap(Key.Escape);
            Assert.AreEqual("T10", Get<string>("ShownGuide"));
        }

        [UnityTest]
        public IEnumerator EveryGuideText_FitsItsPanel()
        {
            yield return Press("OpenGuides");
            foreach (string id in GuideFlow.Ids)
            {
                yield return Press("Guide_" + id);
                AssertNoMissingText();
            }
        }

        [UnityTest]
        public IEnumerator Settings_ScreenChange_NeedsConfirmation()
        {
            yield return Press("OpenSettings");
            AssertNoMissingText();
            Assert.IsFalse(Named("SettingsApply").interactable);
            yield return Tap(Key.LeftArrow);
            StringAssert.Contains("1920", Label("Setting_Resolution"));
            Assert.AreEqual((2560, 1440, AppScreenMode.Borderless), _display.Screen, "적용 전에는 그대로다");
            yield return Tap(Key.Enter);
            Assert.AreEqual((1920, 1080, AppScreenMode.Borderless), _display.Screen);
            Assert.AreEqual("ConfirmCancel", Selected);
            yield return Press("ConfirmCancel");
            Assert.AreEqual((2560, 1440, AppScreenMode.Borderless), _display.Screen);
            Assert.AreEqual(0, Saved.Width);
            yield return Press("Setting_ResolutionPrev");
            yield return Press("SettingsApply");
            yield return Press("ConfirmAccept");
            Assert.AreEqual((1920, 1080), (Saved.Width, Saved.Height));
            Close();
            yield return Launch();
            Assert.AreEqual((1920, 1080, AppScreenMode.Borderless), _display.Screen, "다시 켜도 유지된다");
        }

        [UnityTest]
        public IEnumerator Settings_AQuickEnterTap_AppliesInsteadOfSteppingTheValue()
        {
            yield return Press("OpenSettings");
            yield return Tap(Key.LeftArrow);
            // 눌렀다 떼는 입력이 한 프레임에 함께 들어온다.
            InputSystem.QueueStateEvent(_keyboard, new UnityEngine.InputSystem.LowLevel.KeyboardState(Key.Enter));
            InputSystem.QueueStateEvent(_keyboard, new UnityEngine.InputSystem.LowLevel.KeyboardState());
            yield return null;
            yield return Settle();
            Assert.AreEqual((1920, 1080, AppScreenMode.Borderless), _display.Screen);
            Assert.NotNull(Named("ConfirmAccept"));
        }

        [UnityTest]
        public IEnumerator Settings_ImmediateItems_AreSaved_AndColorsChangeAtOnce()
        {
            yield return Press("OpenSettings");
            var before = Named("NewRun").colors.selectedColor;
            yield return Press("Setting_ColorNext");
            Assert.AreEqual(AppColorMode.RedGreen, Saved.ColorMode);
            Assert.AreNotEqual(before, Named("NewRun").colors.selectedColor, "뒤 화면도 새 색이다");
            yield return Press("Setting_VSyncNext");
            Assert.AreEqual((false, false), (Saved.VSync, _display.VSync));
            yield return Press("Setting_GuideNext");
            Assert.IsFalse(Saved.TutorialEnabled);
            yield return Press("SettingsDefaults");
            Assert.AreEqual((AppColorMode.Off, true, true), (Saved.ColorMode, Saved.VSync, Saved.TutorialEnabled));
            Assert.AreEqual(before, Named("NewRun").colors.selectedColor);
        }

        [UnityTest]
        public IEnumerator Credits_OpenAndClose()
        {
            yield return Press("OpenCredits");
            Assert.IsTrue(HasText("Noto Sans KR"));
            AssertNoMissingText();
            yield return Tap(Key.Escape);
            Assert.NotNull(Named("NewRun"));
        }
    }
}
