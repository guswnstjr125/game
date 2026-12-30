using System;
using System.Linq;
using System.Threading.Tasks;
using DarkLegion.Core;
using DarkLegion.Data;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace DarkLegion.UI
{
    /// <summary>
    /// 제품 화면 전환 (IMP-057B, DC-ARC-02). 화면 한 장과 저장·오류·일시정지·확인 창의 겹침, 입력 직렬화만 맡는다.
    /// 규칙과 파일은 모르며 <see cref="RunScreenSession"/>의 명령과 읽기 모델만 쓴다.
    /// </summary>
    public sealed partial class RunScreenController : MonoBehaviour
    {
        /// <summary>"저장 중" 표시까지 기다리는 시간 (OVL-03). 더 빨리 끝나면 같은 프레임에 화면을 바꾼다.</summary>
        const int SavingNoticeMilliseconds = 300;

        /// <summary>Start 전에 정한다. null이면 제품 저장 폴더다.</summary>
        public string SaveDirectory { get; set; }
        /// <summary>null이면 기본 OfficialCatalog.</summary>
        public string OfficialCatalogDirectory { get; set; }
        /// <summary>저장 파일 접근. null이면 실제 디스크다.</summary>
        public ISaveFileSystem Files { get; set; }
        /// <summary>실제 종료 호출. null이면 Application.Quit을 쓴다. 시험은 Start 전에 바꾼다.</summary>
        public Action QuitApplication { get; set; }

        public RunViewModel View { get; private set; }
        public RunScreenSession Session { get; private set; }
        /// <summary>명령이나 저장이 끝나지 않았다.</summary>
        public bool Busy => _work != null;

        readonly UiInputGate _gate = new UiInputGate(() => Time.frameCount);
        readonly UiBindingScope<RunViewModel> _binding = new UiBindingScope<RunViewModel>();

        GameData _data;
        UiDisplayText _display;
        RunError _startError;
        Task<bool> _work;
        RectTransform _root;
        RectTransform _screenRoot;
        RectTransform _shield;
        RectTransform _pauseRoot;
        RectTransform _confirmRoot;
        RectTransform _savingRoot;
        TMP_Text _savingText;
        RectTransform _errorRoot;
        TMP_Text _banner;
        float _bannerUntil;
        GameObject _eventsGo;
        RunScreenPanel _panel;
        BattleScreenView _battleView;
        BattleScreenSession _shownBattle;
        string _shownKey;
        bool _battleFinished;
        bool _pauseDeferred;
        bool _quitting;
        bool _allowNativeQuit;
        bool _inactive;
        bool _focused = true;
        int _escapeFrame = -1;
        Selectable _beforeConfirm;
        Action _onCancel;

        internal string NameOf(string id) => _display.NameOf(id);
        internal UiDisplayText Display => _display;
        internal OfficialProductCatalog Official { get; private set; }
        internal string ClassName(string classId) => classId == "NEU" ? _display.OfficialText("class.CLASS.NEU.name") : _display.ClassName(classId, classId);

        RunError Error => _startError ?? View?.Error;

        static bool Shown(RectTransform root) => root != null && root.gameObject.activeSelf;

        void Start()
        {
            Application.wantsToQuit += OnWantsToQuit;
            Application.quitting += OnApplicationQuitting;
            Build();
            _gate.Take("Start", RestingState);
            try
            {
                var official = OfficialCatalogRuntimeLoader.LoadRequired(OfficialCatalogDirectory);
                Official = official;
                _data = BattleScreenView.LoadData();
                _display = UiProductText.Load(_data, official);
                string directory = SaveDirectory ?? QaSaveDirectory.Resolve(Environment.GetCommandLineArgs())
                    ?? System.IO.Path.Combine(Application.persistentDataPath, "SaveData");
                OpenSettingsFile(directory);
                Session = new RunScreenSession(directory, official, null, Files);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex, this);
                _startError = new RunError(RunErrorKind.CatalogUnreadable, null, ex.GetType().Name);
                ShowError();
                return;
            }
            _binding.Bind(Session.ReadModel, view => View = view);
            Render();
        }

        void OnDestroy()
        {
            Application.wantsToQuit -= OnWantsToQuit;
            Application.quitting -= OnApplicationQuitting;
            _quitting = true;
            _binding.Unbind();
            CloseBattle();
            if (_root != null) Destroy(_root.gameObject);
            if (_eventsGo != null) Destroy(_eventsGo);
        }

        void OnApplicationFocus(bool focused) => _focused = focused;

        // ===== 명령 =====

        /// <summary>
        /// 화면의 진행 명령이 지나는 유일한 길. 프레임당 1건, 처리 중 1건만 받는다.
        /// 저장은 다른 스레드에서 하고, 끝날 때까지 새 결과를 그리지 않는다.
        /// </summary>
        internal bool Submit(UiInputRequest request, Func<RunScreenSession, bool> command, bool conditionMet = false)
        {
            if (_quitting || Session == null || Busy || Shown(_guideRoot) || Shown(_offerRoot) || Shown(_cardsRoot) || Shown(_floorRoot)) return false;
            return _gate.Submit(_gate.Owner, request, UiInputState.Saving, () => Execute(command), conditionMet) == UiInputResult.Accepted;
        }

        bool Execute(Func<RunScreenSession, bool> command)
        {
            var session = Session;
            _work = Task.Run(() => command(session));
            if (Task.WaitAny(new Task[] { _work }, SavingNoticeMilliseconds) >= 0) return CompleteWork();
            ShowSaving();
            return true;
        }

        /// <summary>오래 걸리는 저장(OVL-03)이나 정산(OVL-02)을 알린다. 진행 입력은 이미 막혀 있다.</summary>
        void ShowSaving()
        {
            _savingText.text = Session.IsSettling ? _display.OfficialText("ui.save.settling") : "저장 중";
            _savingRoot.gameObject.SetActive(true);
        }

        bool CompleteWork()
        {
            var work = _work;
            _work = null;
            _savingRoot.gameObject.SetActive(false);
            if (work.IsFaulted)
            {
                Debug.LogException(work.Exception.GetBaseException(), this);
                if (!_quitting) Session.EmergencyStop("RUN_SCREEN_FAULT");
            }
            else if (Session.LastException != null && Session.Error?.Kind == RunErrorKind.EmergencyStopped)
            {
                Debug.LogException(Session.LastException, this);
            }
            if (_quitting)
            {
                CompleteDeferredQuit();
                return !work.IsFaulted && work.Result;
            }
            Render();
            return !work.IsFaulted && work.Result;
        }

        /// <summary>표시 계층의 입력 상태. 전투 화면은 자기 상태 위에 이 값을 덧씌운다.</summary>
        UiInputState RestingState() => OverlayState() ?? (View == null ? UiInputState.Transitioning
            : View.Screen == RunScreen.Settlement ? UiInputState.Settled : UiInputState.Ready);

        UiInputState? OverlayState()
        {
            if (Busy) return UiInputState.Saving;
            return Error != null ? UiInputState.SaveFailed : (UiInputState?)null;
        }

        bool ModalOpen => Shown(_pauseRoot) || Shown(_confirmRoot) || Shown(_settingsRoot) || Shown(_guideListRoot) || Shown(_offerRoot) || Shown(_cardsRoot) || Shown(_floorRoot) || Error != null || Busy;

        // ===== 그리기 =====

        void Render()
        {
            if (_quitting) return;
            if (Error != null)
            {
                CloseLayers();
                ShowError();
                return;
            }
            _errorRoot.gameObject.SetActive(false);
            string key = View.Screen + "|" + View.Run?.RunId + "|" + View.Run?.NodeId;
            bool changed = key != _shownKey || !ReferenceEquals(_shownBattle, Session.Battle);
            if (changed)
            {
                _shownKey = key;
                CloseLayers();
                CloseBattle();
            }
            if (Session.Battle != null && View.Screen == RunScreen.Battle)
            {
                if (changed) OpenBattle(Session.Battle);
                return;
            }
            if (changed)
            {
                _gate.Take(View.Screen.ToString(), RestingState);
                _panel = PanelFor(View.Screen);
                _panel.Open(this, _screenRoot);
                ShowFloorMove();
            }
            Redraw();
        }

        /// <summary>같은 화면을 지금 값으로 다시 그린다. 화면이 자기 표시 상태(고른 카드 등)를 바꿨을 때도 쓴다.</summary>
        internal void Redraw()
        {
            if (_panel == null || View == null || Error != null) return;
            UiKit.Clear(_screenRoot);
            _screenRoot.gameObject.SetActive(true);
            _panel.First = null;
            _panel.Render(View);
            UiKit.Contain(_screenRoot, !_panel.OwnsHorizontalKeys);
            if (!ModalOpen && !Shown(_guideRoot)) UiKit.Focus(_panel.First);
        }

        void CloseLayers()
        {
            CloseGuide();
            HideCards();
            _floorRoot.gameObject.SetActive(false);
            CloseGuideList();
            CloseSettings();
            ClosePause();
            CloseConfirm();
        }

        static RunScreenPanel PanelFor(RunScreen screen)
        {
            switch (screen)
            {
                case RunScreen.Title: return new RunTitlePanel();
                case RunScreen.Map: return new RunMapPanel();
                case RunScreen.Reward: return new RunRewardPanel();
                case RunScreen.Shop: return new RunShopPanel();
                case RunScreen.Event: return new RunEventPanel();
                case RunScreen.Rest: return new RunRestPanel();
                case RunScreen.Result: return new RunResultPanel();
                // 전투는 전투 화면이, 정산은 진행 표시나 오류 창이 맡는다.
                default: throw new InvalidOperationException("화면이 없는 런 단계: " + screen);
            }
        }

        void OpenBattle(BattleScreenSession battle)
        {
            if (_quitting) return;
            _shownBattle = battle;
            _battleFinished = false;
            _panel = null;
            _screenRoot.gameObject.SetActive(false);
            UiKit.Focus(null);
            var view = new GameObject("BattleScreen").AddComponent<BattleScreenView>();
            view.Display = _display;
            view.Tip = Tip;
            view.Attach(battle, _data, null);
            // 닫힌 전투의 늦은 완료 통지는 새 전투를 정산하지 않는다 (RD-02 §8).
            view.OnBattleFinished = () => { if (ReferenceEquals(_battleView, view)) _battleFinished = true; };
            view.OpenPause = OpenPause;
            view.InputBlocked = () => ModalOpen || Shown(_guideRoot) || _escapeFrame == Time.frameCount;
            view.OverlayState = OverlayState;
            view.PauseInspect = () => (Shown(_pauseRoot) || Shown(_guideRoot)) && !Shown(_confirmRoot) && !Shown(_settingsRoot) && !Shown(_guideListRoot) && !Shown(_cardsRoot) && Error == null;
            view.TakeInput(_gate);
            _battleView = view;
            if (View.BattleResumed) ShowBanner("전투 시작 지점에서 재개합니다");
        }

        void CloseBattle()
        {
            _shownBattle = null;
            _battleFinished = false;
            if (_battleView == null) return;
            _battleView.CloseSession();
            _battleView.gameObject.SetActive(false);
            Destroy(_battleView.gameObject);
            _battleView = null;
        }

        internal void ShowBanner(string text)
        {
            _banner.text = text;
            _banner.transform.parent.gameObject.SetActive(true);
            _bannerUntil = Time.unscaledTime + 3f;
        }

        // ===== 매 프레임 =====

        void Update()
        {
            if (_quitting)
            {
                if (Busy)
                {
                    if (_work.IsCompleted) CompleteWork();
                    else ShowSaving();
                    return;
                }
                CompleteDeferredQuit();
                return;
            }
            if (Shown((RectTransform)_banner.transform.parent) && Time.unscaledTime >= _bannerUntil) _banner.transform.parent.gameObject.SetActive(false);
            if (Busy)
            {
                if (_work.IsCompleted) CompleteWork();
                else ShowSaving();
                return;
            }
            if (Session == null)
            {
                ReadModalKeys(_errorRoot);
                return;
            }
            // 전투 화면이 결과를 그린 다음 프레임에 정산한다. 사용자 입력이 아니므로 게이트를 쓰지 않는다.
            if (_battleFinished && Error == null)
            {
                _battleFinished = false;
                Execute(FinishBattle);
                return;
            }
            bool inactive = !_focused || Shown(_pauseRoot) || Shown(_confirmRoot);
            if (inactive != _inactive) Session.SetInactive(_inactive = inactive);
            if (_pauseDeferred) OpenPause();
            TickSettings();
            TickFloorMove();
            ReadKeys();
            UpdateGuide();
        }

        static bool FinishBattle(RunScreenSession session)
        {
            if (session.FinishBattle()) return true;
            // 규칙이 거부한 종료는 화면이 멈춘 채 남지 않게 비상 중단으로 알린다.
            if (session.Error == null) session.EmergencyStop("BATTLE_FINISH:" + session.ReadModel.CaptureSnapshot().RejectedReason);
            return false;
        }

        void ReadKeys()
        {
            var keys = Keyboard.current;
            if (keys == null) return;
            if (Error != null) { ReadModalKeys(_errorRoot); return; }
            bool escape = keys.escapeKey.wasPressedThisFrame && _escapeFrame != Time.frameCount;
            if (Shown(_confirmRoot))
            {
                if (escape) { _escapeFrame = Time.frameCount; CloseConfirm(); }
                else ReadModalKeys(_confirmRoot);
                return;
            }
            if (Shown(_guideListRoot))
            {
                if (escape) { _escapeFrame = Time.frameCount; CloseGuideList(); }
                else ReadModalKeys(_guideListRoot);
                return;
            }
            if (Shown(_floorRoot)) return;
            if (Shown(_cardsRoot))
            {
                if (escape) { _escapeFrame = Time.frameCount; CloseCards(); }
                else ReadCardKeys(keys);
                return;
            }
            if (Shown(_settingsRoot))
            {
                if (escape) { _escapeFrame = Time.frameCount; CloseSettings(); }
                else ReadSettingsKeys(keys);
                return;
            }
            if (Shown(_offerRoot))
            {
                ReadModalKeys(_offerRoot);
                return;
            }
            if (Shown(_guideRoot))
            {
                if (escape) { _escapeFrame = Time.frameCount; DismissGuide(false); }
                else ReadModalKeys(_guideRoot);
                return;
            }
            if (Shown(_pauseRoot))
            {
                if (escape)
                {
                    _escapeFrame = Time.frameCount;
                    if (_battleView == null || !_battleView.CloseInspect()) Resume();
                }
                else ReadModalKeys(_pauseRoot);
                return;
            }
            if (_panel == null) return;
            if (escape)
            {
                if (!_panel.Escape()) OpenPause();
                return;
            }
            _panel.ReadKeys(keys);
        }

        static void ReadModalKeys(RectTransform root)
        {
            var keys = Keyboard.current;
            if (keys != null && keys.tabKey.wasPressedThisFrame) UiKit.FocusNext(root, keys.shiftKey.isPressed);
        }

        // ===== 일시정지 (POP-03-P) =====

        internal void OpenPause()
        {
            _pauseDeferred = false;
            if (View?.Run == null || ModalOpen || Shown(_guideRoot) || _escapeFrame == Time.frameCount) return;
            if (View.Screen == RunScreen.Title || View.Screen == RunScreen.Settlement || View.Screen == RunScreen.Result) return;
            var result = _gate.Check(_gate.Owner, UiInputRequest.Pause);
            _pauseDeferred = result == UiInputResult.Deferred;
            if (result != UiInputResult.Accepted) return;
            _escapeFrame = Time.frameCount;
            _gate.Paused = true;
            BuildPause();
            _shield.gameObject.SetActive(_battleView != null);
            _pauseRoot.gameObject.SetActive(true);
            if (_battleView != null) _battleView.SetPaused(true);
            UiKit.Contain(_pauseRoot);
            UiKit.Focus(_pauseRoot.GetComponentInChildren<Button>());
        }

        void BuildPause()
        {
            UiKit.Clear(_pauseRoot);
            var run = View.Run;
            // 전투 중에는 전투 HP를 보인다. 런 HP는 전투가 끝나야 바뀐다 (FIX-02).
            var fighter = _shownBattle?.Context.Player;
            int hp = fighter?.CurrentHP ?? run.Hp, maxHp = fighter?.MaxHP.FinalValue ?? run.MaxHp;
            var panel = Dialog(_pauseRoot, 640f, 700f, "일시정지");
            UiKit.Text(panel, "PauseSummary", ClassName(run.ClassId) + " · " + run.Floor + "층 " + run.Node + "번\nHP " + hp + "/" + maxHp + " · 골드 " + run.Gold,
                24, 0f, 200f, 580f, 80f);
            UiKit.Button(panel, "ResumeGame", "계속", 0f, 110f, 360f, 64f, Resume);
            UiKit.Button(panel, "PauseDeck", "런 덱", 0f, 34f, 360f, 64f, OpenDeck);
            UiKit.Button(panel, "PauseSettings", "설정", 0f, -42f, 360f, 64f, OpenSettings);
            UiKit.Button(panel, "OpenForfeit", "런 포기", 0f, -118f, 360f, 64f, () => Confirm(
                "런을 포기할까요?", "지금까지의 진행이 끝나고 포기로 기록됩니다. 되돌릴 수 없습니다.", "런 포기",
                () => Submit(UiInputRequest.PauseMenu, s => s.Forfeit())));
            UiKit.Button(panel, "PauseToTitle", "타이틀로", 0f, -194f, 360f, 64f, () => Confirm(
                "타이틀로 갈까요?", _battleView != null ? "이 전투는 처음부터 다시 시작됩니다." : "마지막 저장 지점에서 이어 할 수 있습니다.", "타이틀로",
                () => Submit(UiInputRequest.PauseMenu, s => s.ReturnToTitle())));
        }

        void Resume()
        {
            _escapeFrame = Time.frameCount;
            ClosePause();
            if (_battleView == null && _panel != null) UiKit.Focus(_panel.First);
        }

        void ClosePause()
        {
            _pauseDeferred = false;
            if (!Shown(_pauseRoot)) return;
            _pauseRoot.gameObject.SetActive(false);
            _shield.gameObject.SetActive(false);
            _gate.Paused = false;
            UiKit.Focus(null);
            if (_battleView != null && !_shownBattle.IsClosed) _battleView.SetPaused(false);
        }

        // ===== 확인 (POP-03-C) =====

        /// <summary>되돌릴 수 없는 행동의 확인 창. 기본 초점은 취소이고 확인은 한 번만 실행한다.</summary>
        internal void Confirm(string title, string body, string accept, Action onAccept, Action onCancel = null, string cancelText = "취소")
        {
            if (Busy || Shown(_confirmRoot)) return;
            _onCancel = onCancel;
            var selected = EventSystem.current == null ? null : EventSystem.current.currentSelectedGameObject;
            _beforeConfirm = selected == null ? null : selected.GetComponent<Selectable>();
            UiKit.Clear(_confirmRoot);
            var panel = Dialog(_confirmRoot, 900f, 380f, title);
            UiKit.Text(panel, "ConfirmText", body, 26, 0f, 25f, 820f, 130f);
            UiKit.Button(panel, "ConfirmAccept", accept, -170f, -125f, 300f, 64f, () =>
            {
                if (!Shown(_confirmRoot)) return;
                _onCancel = null;
                _confirmRoot.gameObject.SetActive(false);
                onAccept();
            });
            var cancel = UiKit.Button(panel, "ConfirmCancel", cancelText, 170f, -125f, 300f, 64f, CloseConfirm);
            _confirmRoot.gameObject.SetActive(true);
            UiKit.Contain(_confirmRoot);
            UiKit.Focus(cancel);
        }

        void CloseConfirm()
        {
            if (!Shown(_confirmRoot)) return;
            _confirmRoot.gameObject.SetActive(false);
            UiKit.Focus(_beforeConfirm);
            var cancelled = _onCancel;
            _onCancel = null;
            cancelled?.Invoke();
        }

        internal void AskQuit() => Confirm("게임을 끝낼까요?", "마지막으로 저장한 지점부터 이어 할 수 있습니다.", "게임 종료", RequestQuit);

        /// <summary>공식 메뉴 종료. 진행 중인 저장이 있으면 끝난 뒤 종료하고 중복 요청은 한 번만 처리한다.</summary>
        void RequestQuit()
        {
            BeginShutdown();
            if (!Busy) CompleteDeferredQuit();
        }

        /// <summary>
        /// OS 창 닫기(WM_CLOSE)를 메인 루프의 정상 Application.Quit 경로로 넘긴다.
        /// Windows 창 모드+UIA에서 WndProc 내부 동기 PlayerCleanup의 NotifyUIADestroy 재진입(Unity 6000.3.29f1)을 피하고
        /// 활성 전투 세션과 진행 중인 저장을 안전하게 정리한다.
        /// wantsToQuit가 false를 반환하면 Unity가 같은 호출 안의 Application.Quit 요청을 취소하므로,
        /// 다음 Update 프레임에서 Application.Quit을 호출해 메인 루프 종료로 이어간다.
        /// </summary>
        bool OnWantsToQuit()
        {
            if (_allowNativeQuit)
            {
                BeginShutdown();
                return true;
            }
            BeginShutdown();
            // 비활성 창에 전달된 WM_CLOSE(작업 표시줄 닫기 등)도 다음 Update에서 즉시 종료되도록 보장한다.
            if (!Application.isEditor) Application.runInBackground = true;
            return false;
        }

        void OnApplicationQuitting() => BeginShutdown();

        void BeginShutdown()
        {
            if (_quitting) return;
            _quitting = true;
            _battleFinished = false;
            _pauseDeferred = false;
            _binding.Unbind();
            CloseBattle();
        }

        void CompleteDeferredQuit()
        {
            if (_allowNativeQuit) return;
            _allowNativeQuit = true;
            (QuitApplication ?? Application.Quit)();
        }

        // ===== 오류 (POP-01) =====

        void ShowError()
        {
            var error = Error;
            UiKit.Clear(_errorRoot);
            var panel = Dialog(_errorRoot, 1100f, 520f, RunErrorText.Title(error));
            UiKit.Text(panel, "ErrorText", RunErrorText.Body(error), 26, 0f, 40f, 1000f, 240f);
            int count = (error.CanRetrySave || error.CanRetryBattle ? 1 : 0) + (error.CanReturnToTitle ? 1 : 0) + (error.CanQuit ? 1 : 0);
            float x = -160f * (count - 1);
            Selectable first = null;
            void Add(string name, string text, Action action)
            {
                var button = UiKit.Button(panel, name, text, x, -190f, 300f, 64f, action);
                if (first == null) first = button;
                x += 320f;
            }
            if (error.CanRetryBattle) Add("RetryBattle", "전투 재시도", () => Submit(UiInputRequest.Retry, s => s.RetryBattle()));
            if (error.CanRetrySave) Add("RetrySave", "다시 시도", () => Submit(UiInputRequest.Retry, s => s.Retry()));
            if (error.CanReturnToTitle) Add("ErrorToTitle", "타이틀로", () =>
            {
                // 이미 타이틀이면 잃을 진행이 없어 바로 닫는다.
                if (View.Screen == RunScreen.Title && !error.Point.HasValue) LeaveError();
                else Confirm("타이틀로 갈까요?", "마지막으로 저장한 지점부터 이어 할 수 있습니다.", "타이틀로", LeaveError);
            });
            if (error.CanQuit) Add("ErrorQuit", "게임 종료", AskQuit);
            _errorRoot.gameObject.SetActive(true);
            UiKit.Contain(_errorRoot);
            UiKit.Focus(first);
        }

        void LeaveError() => Submit(UiInputRequest.LeaveScreen, s => s.ReturnToTitle(), conditionMet: true);

        // ===== 조립 =====

        static RectTransform Dialog(RectTransform root, float width, float height, string title)
        {
            var panel = UiKit.Box(root, "Dialog", UiKit.Panel, 0f, 0f, width, height);
            UiKit.Text(panel, "DialogTitle", title, 36, 0f, height / 2f - 55f, width - 60f, 60f);
            return panel;
        }

        RectTransform Layer(string name, int order, Color back)
        {
            var root = UiKit.Stretch(UiKit.Canvas(_root, name + "Canvas", order), name);
            var shade = root.gameObject.AddComponent<Image>();
            shade.color = back;
            root.gameObject.SetActive(false);
            return root;
        }

        void Build()
        {
            _root = new GameObject("RunScreens", typeof(RectTransform)).GetComponent<RectTransform>();
            // 오버레이 Canvas 뒤의 화면을 매 프레임 초기화할 카메라가 필요하다.
            if (!Camera.allCameras.Any(c => c.targetDisplay == 0 && c.targetTexture == null))
            {
                var camera = new GameObject("RunBackgroundCamera").AddComponent<Camera>();
                camera.transform.SetParent(_root, false);
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = UiKit.Back;
                camera.cullingMask = 0;
            }
            if (FindFirstObjectByType<EventSystem>() == null)
                _eventsGo = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
            UiKit.MoveWithArrowsOnly(EventSystem.current == null ? _eventsGo?.GetComponent<InputSystemUIInputModule>() : EventSystem.current.GetComponent<InputSystemUIInputModule>());
            var back = UiKit.Stretch(UiKit.Canvas(_root, "ScreenCanvas", 0), "Back");
            back.gameObject.AddComponent<Image>().color = UiKit.Back;
            _screenRoot = UiKit.Stretch(back, "Screen");
            var banner = UiKit.Box(UiKit.Canvas(_root, "BannerCanvas", 65), "Banner", UiKit.Accent, 0f, 430f, 900f, 64f);
            _banner = UiProductText.Label(banner, "", 26, 8f, 4f);
            banner.gameObject.SetActive(false);
            // 일시정지 중 전투 화면을 덮고 조회 클릭만 넘긴다 (FIX-QA-01).
            _shield = Layer("PauseShield", 69, Color.clear);
            _shield.gameObject.AddComponent<PauseShield>().Clicked = data =>
            {
                if (_battleView != null) _battleView.InspectUnder(data, _shield);
            };
            _pauseRoot = Layer("Pause", 70, new Color(0f, 0f, 0f, 0.6f));
            BuildSettingsLayers();
            _savingRoot = Layer("Saving", 90, new Color(0f, 0f, 0f, 0.6f));
            // 뒤 화면의 글자가 비쳐 겹치지 않게 판 위에 쓴다.
            _savingText = UiKit.Text(UiKit.Box(_savingRoot, "SavingPanel", UiKit.Panel, 0f, 0f, 1000f, 140f), "SavingText", "", 40, 0f, 0f, 960f, 80f);
            _errorRoot = Layer("Error", 100, new Color(0f, 0f, 0f, 0.9f));
            _confirmRoot = Layer("Confirm", 110, new Color(0f, 0f, 0f, 0.6f));
        }
    }
}
