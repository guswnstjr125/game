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
    /// <summary>제품 화면 PlayMode 시험의 공통 준비: 임시 저장 폴더, 쓰기 고장, 가상 키보드.</summary>
    [NoLegacyCalls]
    public abstract class RunScreenPlayModeBase
    {
        protected const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
        protected static readonly Type ControllerType = Type.GetType("DarkLegion.UI.RunScreenController, Assembly-CSharp");

        protected sealed class ProbeFs : ISaveFileSystem
        {
            readonly PhysicalSaveFileSystem _p = new PhysicalSaveFileSystem();
            public volatile bool Fail;
            public volatile bool FailProfile;
            public volatile int DelayMilliseconds;
            public int RunWrites;

            public void CreateDirectory(string path) => _p.CreateDirectory(path);
            public bool Exists(string path) => _p.Exists(path);
            public string ReadAllText(string path) => _p.ReadAllText(path);
            public void WriteAllText(string path, string contents)
            {
                if (Path.GetFileName(path).StartsWith(OfficialRunCheckpointStore.FileName, StringComparison.Ordinal))
                {
                    RunWrites++;
                    if (DelayMilliseconds > 0) Thread.Sleep(DelayMilliseconds);
                    if (Fail) throw new IOException("injected");
                }
                if (FailProfile && Path.GetFileName(path).StartsWith(OfficialProfileFileStore.FileName, StringComparison.Ordinal)) throw new IOException("injected");
                _p.WriteAllText(path, contents);
            }
            public void Move(string source, string destination) => _p.Move(source, destination);
            public void Replace(string source, string destination) => _p.Replace(source, destination);
            public void Delete(string path) => _p.Delete(path);
            public string[] GetFiles(string path, string pattern) => _p.GetFiles(path, pattern);
        }

        /// <summary>편집기 창과 품질 설정을 바꾸지 않는다.</summary>
        protected sealed class FakeDisplay : IAppDisplay
        {
            public int MonitorWidth => 2560;
            public int MonitorHeight => 1440;
            public (int, int, AppScreenMode) Screen;
            public bool VSync;
            public void SetScreen(int width, int height, AppScreenMode mode) => Screen = (width, height, mode);
            public void SetVSync(bool on) => VSync = on;
        }

        /// <summary>게임 안내를 다루지 않는 시험은 안내를 끈 설정에서 시작한다.</summary>
        protected virtual bool SkipGuides => true;

        protected FakeDisplay _display;
        protected GameObject _go;
        protected Component _controller;
        protected string _dir;
        protected ProbeFs _files;
        protected Keyboard _keyboard;
        bool _addedKeyboard;
        protected InputSettings.EditorInputBehaviorInPlayMode _editorInput;
        protected InputSettings.BackgroundBehavior _background;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _editorInput = InputSystem.settings.editorInputBehaviorInPlayMode;
            _background = InputSystem.settings.backgroundBehavior;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            _addedKeyboard = Keyboard.current == null;
            _keyboard = Keyboard.current ?? InputSystem.AddDevice<Keyboard>();
            _dir = Path.Combine(Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            _files = new ProbeFs();
            _display = new FakeDisplay();
            Directory.CreateDirectory(_dir);
            if (SkipGuides) new AppSettingsStore(_dir).Update(s => { s.TutorialOffered = true; s.TutorialEnabled = false; });
            yield return Launch();
        }

        [TearDown]
        public void TearDown()
        {
            Close();
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
            if (_addedKeyboard) InputSystem.RemoveDevice(_keyboard);
            InputSystem.settings.editorInputBehaviorInPlayMode = _editorInput;
            InputSystem.settings.backgroundBehavior = _background;
        }

        protected IEnumerator Launch(string catalog = null)
        {
            Assert.NotNull(ControllerType);
            _go = new GameObject("RunMap");
            _controller = _go.AddComponent(ControllerType);
            Set("SaveDirectory", _dir);
            Set("Files", _files);
            Set("AppDisplay", _display);
            Set("OfficialCatalogDirectory", catalog);
            yield return null;
            yield return null;
        }

        protected void Close()
        {
            foreach (var name in new[] { "RunScreens", "BattleScreen", "BattleCanvas", "BattleInspectCanvas", "EventSystem" })
            {
                var go = GameObject.Find(name);
                if (go != null) UnityEngine.Object.DestroyImmediate(go);
            }
            if (_go != null) UnityEngine.Object.DestroyImmediate(_go);
        }

        protected void Set(string property, object value) => ControllerType.GetProperty(property).SetValue(_controller, value);
        protected T Get<T>(string property) => (T)ControllerType.GetProperty(property).GetValue(_controller);
        protected RunViewModel View => Get<RunViewModel>("View");
        protected RunScreenSession Session => Get<RunScreenSession>("Session");

        protected static Button Named(string name) => UnityEngine.Object.FindObjectsByType<Button>(FindObjectsSortMode.None).FirstOrDefault(b => b.name == name);
        protected static bool HasText(string part) => UnityEngine.Object.FindObjectsByType<TMP_Text>(FindObjectsSortMode.None).Any(t => t.text.Contains(part));

        protected IEnumerator Settle()
        {
            float until = Time.realtimeSinceStartup + 10f;
            while (Get<bool>("Busy") && Time.realtimeSinceStartup < until) yield return null;
            Assert.IsFalse(Get<bool>("Busy"));
            yield return null;
            yield return null;
        }

        protected IEnumerator Press(string name)
        {
            var button = Named(name);
            Assert.NotNull(button, name + " 버튼이 없습니다");
            Assert.IsTrue(button.interactable, name + " 비활성");
            button.onClick.Invoke();
            yield return Settle();
        }

        protected IEnumerator Tap(Key key)
        {
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(key));
            yield return null;
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState());
            yield return null;
            yield return Settle();
        }

        protected IEnumerator StartRun(string classId = "NEC")
        {
            yield return Press("NewRun");
            yield return Press("Class_" + classId);
            yield return Press("StartRun");
        }

        protected IEnumerator EnterBattle()
        {
            yield return StartRun();
            Assert.AreEqual(RunScreen.Map, View.Screen);
            yield return Press("Node_1");
            Assert.AreEqual(RunScreen.Battle, View.Screen);
            Assert.NotNull(GameObject.Find("BattleScreen"));
        }

        protected void KillEnemies()
        {
            Win(Session.Battle.Context);
            var view = GameObject.Find("BattleScreen").GetComponent("BattleScreenView");
            view.GetType().GetMethod("Refresh", Hidden).Invoke(view, null);
        }

        protected static void Win(BattleContext ctx)
        {
            for (int wave = 0; wave < 6 && ctx.Outcome == BattleOutcome.None; wave++)
            {
                ctx.ExecuteJudgment(new JudgmentInputRecord("Imp057B", ctx.Player.EntityId), c =>
                {
                    foreach (var e in c.Enemies.Where(x => !x.IsDead).ToList())
                        c.Queue.EnqueueMain(new DamageAction { Source = c.Player, Target = e, BaseDamage = 9999, IgnoreShield = true, IgnoreDefense = true });
                }, JudgmentInputKind.System);
                if (ctx.Outcome == BattleOutcome.None) { ctx.StartPlayerTurn(); ctx.EndPlayerTurn(); }
            }
            Assert.AreEqual(BattleOutcome.Victory, ctx.Outcome);
        }

        protected static Button[] Buttons(string prefix) =>
            UnityEngine.Object.FindObjectsByType<Button>(FindObjectsSortMode.None).Where(b => b.name.StartsWith(prefix, StringComparison.Ordinal)).ToArray();

        /// <summary>보이는 글자에 누락 표식과 넘침이 없다.</summary>
        protected static void AssertTextFits()
        {
            foreach (var text in UnityEngine.Object.FindObjectsByType<TMP_Text>(FindObjectsSortMode.None))
            {
                StringAssert.DoesNotContain("[MISSING", text.text, text.name);
                text.ForceMeshUpdate();
                Assert.IsFalse(text.isTextOverflowing, text.name + " 넘침: " + text.text);
            }
        }

        /// <summary>세션을 직접 바꾼 뒤 화면을 새 상태로 맞춘다.</summary>
        protected void Redraw()
        {
            typeof(RunScreenSession).GetMethod("Publish", Hidden).Invoke(Session, null);
            Draw();
        }

        void Draw() => ControllerType.GetMethod("Render", Hidden).Invoke(_controller, null);

        protected void OpenPick(int[] keys, int blocked, Action<int[]> done)
        {
            var assembly = ControllerType.Assembly;
            var itemType = assembly.GetType("DarkLegion.UI.CardListItem");
            var pickType = assembly.GetType("DarkLegion.UI.CardListPick");
            const BindingFlags any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            var items = Array.CreateInstance(itemType, keys.Length);
            for (int i = 0; i < keys.Length; i++)
            {
                var item = Activator.CreateInstance(itemType, true);
                itemType.GetField("Key", any).SetValue(item, keys[i]);
                itemType.GetField("CardId", any).SetValue(item, View.Run.Deck[i].CardId);
                if (keys[i] == blocked) itemType.GetField("Blocked", any).SetValue(item, "고를 수 없음");
                items.SetValue(item, i);
            }
            var pick = Activator.CreateInstance(pickType, true);
            Action<System.Collections.Generic.IReadOnlyList<int>> accept = list => done(list.ToArray());
            pickType.GetField("Done", any).SetValue(pick, accept);
            ControllerType.GetMethod("OpenCards", any).Invoke(_controller, new object[] { "시험", items, pick });
        }

        /// <summary>세션을 직접 진행해 조건에 맞는 화면에서 멈추고 다시 그린다.</summary>
        protected IEnumerator AdvanceTo(Func<RunViewModel, bool> stop)
        {
            for (int guard = 0; guard < 260 && !stop(View); guard++) Advance();
            Assert.IsTrue(stop(View), "목표 화면에 도달하지 못함: " + View.Screen);
            Redraw();
            yield return Settle();
        }

        protected RunState Run => ((OfficialRunCheckpointSession)typeof(RunScreenSession).GetField("_run", Hidden).GetValue(Session)).Run;

        /// <summary>화면을 거치지 않고 세션 명령으로 한 단계 진행한다.</summary>
        protected void Advance()
        {
            var s = Session;
            switch (s.Screen)
            {
                case RunScreen.Map: Assert.IsTrue(s.EnterNode(), s.Error?.Code ?? s.ReadModel.CaptureSnapshot().RejectedReason); break;
                case RunScreen.Battle: Win(s.Battle.Context); Assert.IsTrue(s.FinishBattle()); break;
                case RunScreen.Reward:
                    var reward = s.ReadModel.CaptureSnapshot().Reward;
                    Assert.IsTrue(s.ConfirmReward(reward == null || reward.CanSkipCard ? (int?)null : 0));
                    break;
                case RunScreen.Shop: Assert.IsTrue(s.LeaveShop()); break;
                case RunScreen.Rest:
                    var rest = s.ReadModel.CaptureSnapshot();
                    if (rest.NodeEffectConfirmed) Assert.IsTrue(s.CompleteNode());
                    else if (!s.RestHeal()) Assert.IsTrue(s.RestAcquireBuff(rest.Rest.BuffCandidates[0].Id));
                    break;
                case RunScreen.Event:
                    if (s.ReadModel.CaptureSnapshot().NodeEffectConfirmed) { Assert.IsTrue(s.CompleteNode()); break; }
                    Assert.IsTrue(new[] { 3, 2, 1 }.Any(o => s.SelectEvent(new OfficialEventRequest { Option = o, SkipCard = true })));
                    break;
                default: Assert.Fail("진행할 수 없는 화면 " + s.Screen); break;
            }
        }
    }
}
