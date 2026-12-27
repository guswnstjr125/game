using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using DarkLegion.Core;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace DarkLegion.Tests.PlayMode
{
    /// <summary>
    /// IMP-057B (#246): 제품 장면이 공식 세션만으로 화면을 바꾸고, 저장 실패·일시정지·확인 창이 입력을 막는지 본다 (RC-UI27·RC-UI28).
    /// </summary>
    [Category("IMP_057B")]
    public sealed class Imp057bRunScreenPlayModeTests : RunScreenPlayModeBase
    {
        [Test]
        public void ProductScene_StartsTheOfficialController_AndNotTheLegacyMap()
        {
            string scene = File.ReadAllText(Path.Combine(Application.dataPath, "Scenes", "SampleScene.unity"));
            string Guid(string file) => File.ReadAllLines(Path.Combine(Application.dataPath, "_Project", "Scripts", "UI", file + ".cs.meta"))
                .First(l => l.StartsWith("guid: ", StringComparison.Ordinal)).Substring(6).Trim();
            StringAssert.Contains(Guid("RunScreenController"), scene);
            StringAssert.DoesNotContain(Guid("RunMapView"), scene);
        }

        [UnityTest]
        public IEnumerator NewRun_Battle_Victory_SavesTheReward_AndContinueReturnsThere()
        {
            Assert.AreEqual(RunScreen.Title, View.Screen);
            yield return EnterBattle();
            KillEnemies();
            yield return Settle();
            Assert.AreEqual(RunScreen.Reward, View.Screen);
            Assert.IsNull(GameObject.Find("BattleScreen"), "끝난 전투 화면은 닫힌다");
            Close();
            yield return Launch();
            Assert.IsTrue(View.Title.CanContinue);
            Assert.IsFalse(Named("NewRun").interactable);
            yield return Press("ContinueRun");
            Assert.AreEqual(RunScreen.Reward, View.Screen);
        }

        [UnityTest]
        public IEnumerator DoubleClick_StartsOneRun()
        {
            yield return Press("NewRun");
            var button = Named("StartRun");
            button.onClick.Invoke();
            button.onClick.Invoke();
            yield return Settle();
            Assert.AreEqual((RunScreen.Map, 1), (View.Screen, _files.RunWrites));
        }

        [UnityTest]
        public IEnumerator SlowSave_ShowsSaving_BlocksInput_AndHidesTheResultUntilDone()
        {
            yield return Press("NewRun");
            _files.DelayMilliseconds = 900;
            Named("StartRun").onClick.Invoke();
            Assert.IsTrue(Get<bool>("Busy"));
            yield return null;
            Assert.IsTrue(HasText("저장 중"));
            Assert.IsNull(Named("Node_1"), "저장 전 맵 노출 금지");
            Named("StartRun").onClick.Invoke();
            yield return Settle();
            Assert.IsFalse(HasText("저장 중"));
            Assert.AreEqual((RunScreen.Map, 1), (View.Screen, _files.RunWrites));
        }

        [UnityTest]
        public IEnumerator SaveFailure_OffersTheOfficialButtons_IgnoresEscape_AndRetryContinues()
        {
            yield return StartRun();
            _files.Fail = true;
            yield return Press("Node_1");
            Assert.IsNull(GameObject.Find("BattleScreen"));
            Assert.IsTrue(Named("RetrySave") != null && Named("ErrorToTitle") != null && Named("ErrorQuit") != null && Named("RetryBattle") == null);
            Assert.AreSame(Named("RetrySave").gameObject, EventSystem.current.currentSelectedGameObject, "기본 버튼은 재시도");
            yield return Tap(Key.Escape);
            Assert.NotNull(Named("RetrySave"), "Esc 무시");
            yield return Press("RetrySave");
            Assert.IsTrue(HasText("재시도 1회 실패"));
            _files.Fail = false;
            yield return Press("RetrySave");
            Assert.IsNull(Named("RetrySave"));
            Assert.NotNull(GameObject.Find("BattleScreen"));
        }

        [UnityTest]
        public IEnumerator RewardSaveFailure_OffersRetryOnly()
        {
            yield return EnterBattle();
            _files.Fail = true;
            KillEnemies();
            yield return Settle();
            Assert.IsTrue(Named("RetrySave") != null && Named("ErrorToTitle") == null && Named("ErrorQuit") == null);
            _files.Fail = false;
            yield return Press("RetrySave");
            Assert.AreEqual(RunScreen.Reward, View.Screen);
        }

        [UnityTest]
        public IEnumerator Pause_InBattle_BlocksProgress_AndCancelIsTheDefaultConfirmation()
        {
            yield return EnterBattle();
            yield return Tap(Key.Escape);
            Assert.NotNull(Named("ResumeGame"));
            int turn = Session.Battle.Capture().Turn;
            yield return Tap(Key.Space);
            Assert.AreEqual(turn, Session.Battle.Capture().Turn);
            yield return Press("OpenForfeit");
            Assert.AreSame(Named("ConfirmCancel").gameObject, EventSystem.current.currentSelectedGameObject);
            yield return Tap(Key.Escape);
            Assert.IsNull(Named("ConfirmCancel"));
            Assert.NotNull(Named("ResumeGame"), "확인 창만 닫힌다");
            yield return Tap(Key.Escape);
            Assert.IsNull(Named("ResumeGame"));
            yield return Tap(Key.Space);
            Assert.AreEqual(turn + 1, Session.Battle.Capture().Turn, "재개 뒤 입력이 돌아온다");
        }

        static string PauseText() => UnityEngine.Object.FindObjectsByType<TMP_Text>(FindObjectsSortMode.None).Single(t => t.name == "PauseSummary").text;

        /// <summary>일시정지를 열어 HP 줄을 확인하고 닫는다.</summary>
        IEnumerator SeePauseHp(int hp, int max, string when)
        {
            yield return Tap(Key.Escape);
            StringAssert.Contains("HP " + hp + "/" + max + " ·", PauseText(), when);
            yield return Tap(Key.Escape);
            Assert.IsNull(Named("ResumeGame"), when);
        }

        void ChangePlayer(Action<BattleContext> change) =>
            Session.Battle.Context.ExecuteJudgment(new JudgmentInputRecord("Imp057B", Session.Battle.Context.Player.EntityId), change, JudgmentInputKind.System);

        /// <summary>전투 중에는 전투 HP, 그 밖에는 런 HP를 보인다. 보기만 해서는 전투·런·저장이 바뀌지 않는다 (FIX-02).</summary>
        [UnityTest]
        public IEnumerator Pause_ShowsTheBattleHpInBattle_AndTheRunHpOutside_WithoutChangingAnything()
        {
            yield return StartRun();
            yield return SeePauseHp(80, 80, "맵");
            yield return Press("Node_1");
            yield return SeePauseHp(80, 80, "전투 진입 직후");

            var player = Session.Battle.Context.Player;
            ChangePlayer(c => c.Queue.EnqueueMain(new DamageAction { Source = c.Enemies.First(e => !e.IsDead), Target = player, BaseDamage = 5, IgnoreShield = true, IgnoreDefense = true }));
            Assert.AreEqual(75, player.CurrentHP);
            yield return SeePauseHp(75, 80, "피해 뒤");

            ChangePlayer(c => c.Heal(player, 2));
            player.Shield = 9;
            Assert.AreEqual(77, player.CurrentHP);
            int writes = _files.RunWrites, logged = Session.Battle.Context.Events.NextEventSequence;
            string saved = File.ReadAllText(Path.Combine(_dir, OfficialRunCheckpointStore.FileName));
            var before = Session.Battle.Capture();
            for (int i = 0; i < 3; i++) yield return SeePauseHp(77, 80, "회복과 보호막 뒤, 보호막은 더하지 않는다");
            var after = Session.Battle.Capture();
            Assert.AreEqual((before.Hp, before.PlayerShield, before.Turn, before.Crystal, before.DrawCount, before.DiscardCount, before.Hand.Length),
                (after.Hp, after.PlayerShield, after.Turn, after.Crystal, after.DrawCount, after.DiscardCount, after.Hand.Length));
            Assert.AreEqual((logged, writes, 80), (Session.Battle.Context.Events.NextEventSequence, _files.RunWrites, View.Run.Hp));
            Assert.AreEqual(saved, File.ReadAllText(Path.Combine(_dir, OfficialRunCheckpointStore.FileName)));

            KillEnemies();
            yield return Settle();
            Assert.AreEqual((RunScreen.Reward, 77), (View.Screen, View.Run.Hp));
            yield return SeePauseHp(77, 80, "전투가 끝난 보상 화면");
        }

        [UnityTest]
        public IEnumerator Dialogs_KeepArrowKeysInside_WhileTheBattleIsBehind()
        {
            yield return EnterBattle();
            yield return Tap(Key.Escape);
            var pause = Named("ResumeGame").transform.parent;
            foreach (var b in pause.GetComponentsInChildren<Button>())
                foreach (var next in new[] { b.FindSelectableOnUp(), b.FindSelectableOnDown(), b.FindSelectableOnLeft(), b.FindSelectableOnRight() })
                    Assert.IsTrue(next == null || next.transform.IsChildOf(pause), b.name + " → " + next);
            Assert.AreSame(Named("PauseDeck"), Named("ResumeGame").FindSelectableOnDown());
            yield return Press("PauseToTitle");
            var cancel = Named("ConfirmCancel");
            Assert.AreSame(Named("ConfirmAccept"), cancel.FindSelectableOnLeft());
            Assert.IsTrue(cancel.FindSelectableOnRight() == null && cancel.FindSelectableOnUp() == null && cancel.FindSelectableOnDown() == null);
            yield return Tap(Key.LeftArrow);
            Assert.AreSame(Named("ConfirmAccept").gameObject, EventSystem.current.currentSelectedGameObject);
        }

        [UnityTest]
        public IEnumerator PauseToTitle_ThenContinue_RestartsTheBattle_WithABanner()
        {
            yield return EnterBattle();
            yield return Tap(Key.Escape);
            yield return Press("PauseToTitle");
            Assert.IsTrue(HasText("이 전투는 처음부터 다시 시작됩니다"));
            yield return Press("ConfirmAccept");
            Assert.AreEqual(RunScreen.Title, View.Screen);
            yield return Press("ContinueRun");
            Assert.AreEqual(RunScreen.Battle, View.Screen);
            Assert.IsTrue(HasText("전투 시작 지점에서 재개합니다"));
        }

        /// <summary>일시정지 재개는 같은 전투를 유지하고, 타이틀 복귀 뒤 이어하기는 전투 진입 체크포인트에서 다시 시작한다.</summary>
        [UnityTest]
        public IEnumerator PauseFromBattle_ResumeKeepsTheSameBattle_AndTitleContinueRestartsFromEntrySave()
        {
            yield return EnterBattle();
            var battle = GameObject.Find("BattleScreen");
            var before = Session.Battle.Capture();
            string entrySave = File.ReadAllText(Path.Combine(_dir, OfficialRunCheckpointStore.FileName));
            yield return Tap(Key.Escape);
            yield return Press("ResumeGame");
            Assert.AreSame(battle, GameObject.Find("BattleScreen"));
            var resumed = Session.Battle.Capture();
            Assert.AreEqual((before.Turn, before.Hp, before.Hand.Length), (resumed.Turn, resumed.Hp, resumed.Hand.Length));

            yield return Tap(Key.Escape);
            yield return Press("PauseToTitle");
            yield return Press("ConfirmAccept");
            Assert.AreEqual(RunScreen.Title, View.Screen);
            Assert.IsNull(GameObject.Find("BattleScreen"));
            Assert.AreEqual(entrySave, File.ReadAllText(Path.Combine(_dir, OfficialRunCheckpointStore.FileName)));
            yield return Press("ContinueRun");
            Assert.AreEqual(RunScreen.Battle, View.Screen);
            Assert.NotNull(GameObject.Find("BattleScreen"));
            Assert.IsTrue(HasText("전투 시작 지점에서 재개합니다"));
            Assert.AreEqual(1, Session.Battle.Capture().Turn);
        }

        [UnityTest]
        public IEnumerator Forfeit_SettlesOnce_AndUnlocksTheNextRun()
        {
            yield return StartRun();
            yield return Tap(Key.Escape);
            yield return Press("OpenForfeit");
            yield return Press("ConfirmAccept");
            Assert.AreEqual((RunScreen.Result, RunOutcome.Forfeit), (View.Screen, View.Receipt.Snapshot.Outcome));
            Assert.IsFalse(File.Exists(Path.Combine(_dir, OfficialRunCheckpointStore.FileName)));
        }

        [UnityTest]
        public IEnumerator EmergencyStop_OffersBattleRetryAndTitleOnly()
        {
            yield return EnterBattle();
            Session.EmergencyStop("TEST");
            ControllerType.GetMethod("Render", Hidden).Invoke(_controller, null);
            yield return null;
            Assert.IsTrue(Named("RetryBattle") != null && Named("ErrorToTitle") != null && Named("RetrySave") == null && Named("ErrorQuit") == null);
            yield return Press("RetryBattle");
            Assert.AreEqual(RunScreen.Battle, View.Screen);
            Assert.IsNull(View.Error);
        }

        [UnityTest]
        public IEnumerator DamagedSave_IsReported_AndLeftUntouched()
        {
            yield return StartRun();
            Close();
            string path = Path.Combine(_dir, OfficialRunCheckpointStore.FileName);
            File.WriteAllText(path, "{broken");
            yield return Launch();
            Assert.IsFalse(Named("ContinueRun").interactable, "유효한 이어하기만 활성");
            yield return Press("SaveProblem");
            Assert.IsTrue(HasText("손상"));
            Assert.IsNull(Named("RetrySave"));
            yield return Press("ErrorToTitle");
            Assert.AreEqual(RunScreen.Title, View.Screen);
            Assert.AreEqual("{broken", File.ReadAllText(path));
        }

        [UnityTest]
        public IEnumerator MissingCatalog_StopsBeforeTheTitle_WithoutTouchingSaves()
        {
            Close();
            LogAssert.ignoreFailingMessages = true;
            yield return Launch(Path.Combine(_dir, "no-catalog"));
            LogAssert.ignoreFailingMessages = false;
            Assert.IsNull(Session);
            Assert.IsTrue(HasText("게임 데이터를 읽을 수 없습니다"));
            Assert.IsTrue(Named("ErrorQuit") != null && Named("ErrorToTitle") == null);
        }
    }
}
