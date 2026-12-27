using System;
using System.Linq;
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
    /// 18노드 맵과 전투 결과 화면 (`37` §1·§2). 규칙은 <see cref="RunMapSession"/>만 부르고,
    /// 전투는 <see cref="BattleScreenView"/>가 같은 런 상태로 진행한다. 이벤트·휴식은 기존 화면을 같은 런 세션에 연결한다.
    /// </summary>
    public sealed class RunMapView : MonoBehaviour
    {
        const float NodeWidth = 190f;
        const float NodeSpacing = 200f;

        RunMapSession _map;
        GameData _data;
        Sprite _white;
        GameObject _canvasGo;
        GameObject _eventsGo;
        GameObject _battleGo;
        GameObject _nodeGo;
        RectTransform _mapRoot;
        RectTransform _nodesRoot;
        RectTransform _resultRoot;
        TMP_Text _top;
        TMP_Text _hint;
        TMP_Text _resultText;
        Button _confirm;
        TMP_Text _confirmLabel;
        Button _restart;
        RectTransform _choicesRoot;
        BattleResultView _result;
        int? _pickCard;
        int? _pickRelic;
        UiDisplayText _display;

        GameDataLoadResult _loaded;
        OfficialProductCatalog _official;
        /// <summary>테스트가 공식 카탈로그 경로를 지정할 때 Start 전에 넣는다. null이면 기본 OfficialCatalog.</summary>
        public string OfficialCatalogDirectory;
        public OfficialProductCatalog OfficialCatalog => _official;
        public RunMapSession ActiveMapSession => _map;
        public bool HasInitializationError => _errorRoot != null && _errorRoot.gameObject.activeSelf;
        public string InitializationErrorText => _errorText != null ? _errorText.text : null;

        /// <summary>실제 제품 초기화 경로(Start)와 동일한 부트스트랩을 EditMode 통합 테스트가 호출할 수 있는 내부 진입점.</summary>
        public void InitializeForProduct() => Start();

        /// <summary>실제 제품 신규 런 시작 경계(BeginNewRun)를 EditMode 통합 테스트가 동일하게 호출할 수 있는 내부 진입점.</summary>
        public void StartOfficialRunForProduct(string classId = "NEC", SaveData expected = null) =>
            BeginNewRun(expected, classId ?? "NEC");

        /// <summary>실제 제품 저장 재개 경계(Resume)를 EditMode 통합 테스트가 동일하게 호출할 수 있는 내부 진입점.</summary>
        public void ResumeForProduct(SaveData save) => Attempt(() => Resume(save));
        RectTransform _title;
        TMP_Text _status;
        Button _continue;
        RectTransform _replaceDialog;
        RectTransform _classRoot;
        RectTransform _classButtons;
        TMP_Text _classInfo;
        bool _newFive;
        Button _replaceConfirm;
        bool _startingNew;
        Action _retry;
        public string SaveDirectory { get; set; }

        RectTransform _pauseRoot;
        RectTransform _settingsRoot;
        RectTransform _creditsRoot;
        TMP_Text _displayOptions;
        Button _pauseButton;
        int _pauseFrame;
        BattleScreenView _battleView;
        RectTransform _pauseShield;
        bool _settingsFromPause;
        int _resolutionIndex = 1;
        int _modeIndex;
        // D-59: 640x360 canvas를 2, 3, 4, 6배로 표시한다.
        static readonly int[] ResolutionWidths = { 1280, 1920, 2560, 3840 };
        static readonly string[] DisplayModes = { "전체 화면", "창", "테두리 없는 창" };

        // 모든 화면이 함께 쓰는 입력 게이트 (IMP-050B, RC-UI03~05). 화면이 바뀔 때마다 소유권을 새로 받는다.
        readonly UiInputGate _gate = new UiInputGate(() => Time.frameCount);
        bool _pauseDeferred;

        bool InputBlocked() => _pauseRoot.gameObject.activeSelf || _settingsRoot.gameObject.activeSelf ||
            _errorRoot.gameObject.activeSelf || _pauseFrame == Time.frameCount;

        UiInputOwner TakeScreen(string screen, UiInputState resting = UiInputState.Ready) =>
            _gate.Take(screen, () => _errorRoot.gameObject.activeSelf ? UiInputState.SaveFailed : resting);

        /// <summary>
        /// 맵·방·보상·타이틀의 진행 명령이 지나는 유일한 길. 프레임당 1건, 처리 중 1건만 받고 이전 화면의 요청은 버린다.
        /// 저장 실패는 <see cref="Attempt"/>가 오류 창으로 알린다. 그 밖의 예외는 마지막 저장으로 되돌아가는 재시도만 남긴다.
        /// </summary>
        void Command(UiInputOwner owner, UiInputState work, Action action,
            UiInputRequest request = UiInputRequest.Progress, bool conditionMet = false)
        {
            try
            {
                _gate.Submit(owner, request, work, () => { action(); return true; }, conditionMet);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex, this);
                ShowError(ReloadScreen, ex);
            }
        }

        /// <summary>명령을 다시 실행하지 않고 마지막 저장에서 화면을 다시 연다 (RD-02 §7).</summary>
        void ReloadScreen()
        {
            _pauseRoot.gameObject.SetActive(false);
            CloseBattle();
            CloseNodeScreen();
            _startingNew = false;
            _replaceDialog.gameObject.SetActive(false);
            ShowTitle();
        }

        void Update()
        {
            if (_pauseDeferred) OpenPause();
            if (Keyboard.current?.escapeKey.wasPressedThisFrame != true || _pauseFrame == Time.frameCount ||
                _errorRoot == null || _errorRoot.gameObject.activeSelf) return;
            if (_settingsRoot.gameObject.activeSelf) CloseSettings();
            else if (_creditsRoot.gameObject.activeSelf) CloseCredits();
            else if (_classRoot.gameObject.activeSelf) CloseClassSelect();
            else if (_pauseRoot.gameObject.activeSelf)
            {
                // 일시정지 중 연 조회 창이 있으면 그것만 닫고 일시정지는 유지한다.
                if (_battleView == null || !_battleView.CloseInspect()) ResumePlay();
            }
            else if (_battleGo == null && _mapRoot.gameObject.activeSelf) OpenPause();
        }

        void OpenPause()
        {
            _pauseDeferred = false;
            if (_map == null || _map.Run.Outcome != RunOutcome.InProgress || InputBlocked()) return;
            if (_battleGo == null && !_mapRoot.gameObject.activeSelf) return;
            var result = _gate.Check(_gate.Owner, UiInputRequest.Pause);
            // 판정 중의 일시정지는 버리지 않고 정착 경계에서 연다 (RD-20 §12.1 상태 6).
            _pauseDeferred = result == UiInputResult.Deferred;
            if (result != UiInputResult.Accepted) return;
            _gate.Paused = true;
            _pauseFrame = Time.frameCount;
            _pauseRoot.gameObject.SetActive(true);
            SetBattlePaused(true);
        }

        void ResumePlay()
        {
            _pauseFrame = Time.frameCount;
            _pauseRoot.gameObject.SetActive(false);
            _gate.Paused = false;
            SetBattlePaused(false);
        }

        /// <summary>
        /// 전투 중 일시정지: 세션에 차단 사유를 걸고, 메뉴 밖 화면 전체를 투명 차단 영역으로 덮는다 (RD-02 §5·§7, FIX-QA-01).
        /// 설정·런 포기 창으로 넘어가도 일시정지는 유지되고, 계속·타이틀로·런 포기 확정·전투 닫기에서만 풀린다.
        /// </summary>
        void SetBattlePaused(bool paused)
        {
            _pauseShield.gameObject.SetActive(paused && _battleView != null);
            if (_battleView != null) _battleView.SetPaused(paused);
        }

        void OpenSettings(bool fromPause)
        {
            _settingsFromPause = fromPause;
            _pauseRoot.gameObject.SetActive(false);
            _title.gameObject.SetActive(false);
            _settingsRoot.gameObject.SetActive(true);
            UpdateDisplayOptions();
        }

        void CloseSettings()
        {
            _pauseFrame = Time.frameCount;
            _settingsRoot.gameObject.SetActive(false);
            (_settingsFromPause ? _pauseRoot : _title).gameObject.SetActive(true);
        }

        void UpdateDisplayOptions()
        {
            int width = ResolutionWidths[_resolutionIndex];
            _displayOptions.text = DisplayModes[_modeIndex] + " / " + width + "×" + (width * 9 / 16) +
                " / 수직 동기화 " + (QualitySettings.vSyncCount > 0 ? "켜짐" : "꺼짐");
        }

        void ApplyDisplayOptions()
        {
            var mode = _modeIndex == 0 ? FullScreenMode.ExclusiveFullScreen :
                _modeIndex == 1 ? FullScreenMode.Windowed : FullScreenMode.FullScreenWindow;
            int width = ResolutionWidths[_resolutionIndex];
            var resolution = SelectSupportedResolution(width, Screen.currentResolution.width, Screen.currentResolution.height);
            _resolutionIndex = Array.IndexOf(ResolutionWidths, resolution.x);
            Screen.SetResolution(resolution.x, resolution.y, mode);
            UpdateDisplayOptions();
        }

        internal static Vector2Int SelectSupportedResolution(int requestedWidth, int monitorWidth, int monitorHeight)
        {
            int requestedIndex = Array.IndexOf(ResolutionWidths, requestedWidth);
            if (requestedIndex < 0) requestedIndex = 1;
            for (int i = requestedIndex; i >= 0; i--)
            {
                int width = ResolutionWidths[i];
                int height = width * 9 / 16;
                if (width <= monitorWidth && height <= monitorHeight) return new Vector2Int(width, height);
            }
            return new Vector2Int(ResolutionWidths[0], ResolutionWidths[0] * 9 / 16);
        }

        void CloseCredits()
        {
            _creditsRoot.gameObject.SetActive(false);
            _title.gameObject.SetActive(true);
        }

        void ReturnToTitle()
        {
            if (!_pauseRoot.gameObject.activeSelf || _errorRoot.gameObject.activeSelf) return;
            Command(_gate.Owner, UiInputState.Saving, () => Attempt(() =>
            {
                ResumePlay();
                CloseBattle();
                ShowTitle();
            }), UiInputRequest.PauseMenu);
        }

        void CloseBattle()
        {
            if (_battleGo == null) return;
            _pauseShield.gameObject.SetActive(false);
            _battleView.CloseSession();
            _battleView = null;
            _battleGo.SetActive(false);
            Destroy(_battleGo);
            _battleGo = null;
        }

        void ShowTitle()
        {
            TakeScreen("Title");
            _title.gameObject.SetActive(true);
            _classRoot.gameObject.SetActive(false);
            _pauseButton.gameObject.SetActive(false);
            _resultRoot.gameObject.SetActive(false);
            _mapRoot.gameObject.SetActive(false);
            _status.text = "";
            _continue.interactable = false;
        }

        void StartNew(bool fiveFloors)
        {
            if (!_title.gameObject.activeSelf || _startingNew) return;
            Command(_gate.Owner, UiInputState.Transitioning, () => ChooseNew(fiveFloors));
        }

        void ContinueRun()
        {
            if (!_title.gameObject.activeSelf) return;
            _status.text = "레거시 이어하기는 LG-05에서 제거되었습니다.";
        }

        void ChooseNew(bool fiveFloors)
        {
            _newFive = fiveFloors;
            BeginNew(null);
        }

        void CancelReplacement()
        {
            if (_startingNew || !_replaceDialog.gameObject.activeSelf) return;
            _replaceDialog.gameObject.SetActive(false);
            _title.gameObject.SetActive(true);
        }

        void ConfirmReplacement()
        {
            if (_startingNew || !_replaceDialog.gameObject.activeSelf) return;
            Command(_gate.Owner, UiInputState.Transitioning, () =>
            {
                _replaceConfirm.interactable = false;
                BeginNew(null);
            });
        }

        /// <summary>2층 모드는 바로 시작하고, 5층 모드는 클래스 선택 화면을 거친다.</summary>
        void BeginNew(SaveData expected)
        {
            if (!_newFive)
            {
                BeginNewRun(expected, null);
                return;
            }
            Attempt(() => OpenClassSelect(expected));
        }

        void OpenClassSelect(SaveData expected)
        {
            _replaceDialog.gameObject.SetActive(false);
            _title.gameObject.SetActive(false);
            for (int i = _classButtons.childCount - 1; i >= 0; i--) Destroy(_classButtons.GetChild(i).gameObject);
            string[] classes = { "NEC", "ELE", "BEA", "HOL" };
            for (int i = 0; i < classes.Length; i++)
            {
                string classId = classes[i];
                bool selectable = classId == "NEC";
                string body = _display.ClassName(classId, classId) + "\n" + (selectable
                    ? "HP " + ClassSelectionFlow.StartHp(classId) + "  골드 " + ClassSelectionFlow.StartGold(classId) + "\n유물 " + NameOf(ClassSelectionFlow.StartRelic(classId)) + "\n시작 덱 " + ClassSelectionFlow.StartDeck(classId).Count + "장"
                    : "잠김");
                var box = Box(_classButtons, selectable ? new Color(0.22f, 0.24f, 0.3f, 1f) : new Color(0.12f, 0.12f, 0.15f, 1f), 340f, 330f);
                Place(box, -540f + i * 360f, 40f);
                box.name = "Class_" + classId;
                Label(box, body, 21);
                var button = box.gameObject.AddComponent<Button>();
                button.targetGraphic = box.GetComponent<Image>();
                button.interactable = selectable;
                button.onClick.AddListener(() => PickClass(classId));
            }
            _classInfo.text = "";
            _classRoot.gameObject.SetActive(true);
        }

        void PickClass(string classId)
        {
            if (!_classRoot.gameObject.activeSelf || _startingNew || _errorRoot.gameObject.activeSelf) return;
            Command(_gate.Owner, UiInputState.Transitioning, () => BeginNewRun(null, classId));
        }

        void CloseClassSelect()
        {
            if (_startingNew) return;
            _classRoot.gameObject.SetActive(false);
            _title.gameObject.SetActive(true);
        }

        void BeginNewRun(SaveData expected, string classId)
        {
            _startingNew = true;
            Attempt(() =>
            {
                if (_official == null)
                    throw new InvalidOperationException("공식 카탈로그가 로드되지 않아 새 런을 시작할 수 없습니다.");
                string resolvedClass = string.IsNullOrWhiteSpace(classId) ? "NEC" : classId;
                var appSettings = new AppSettingsStore(string.IsNullOrWhiteSpace(SaveDirectory)
                    ? Application.persistentDataPath : SaveDirectory).Current;
                bool tutorialEnabled = appSettings.TutorialEnabled && string.Equals(resolvedClass, "NEC", StringComparison.Ordinal);
                var started = _official.TryStartOfficialRun(
                    Guid.NewGuid().ToString("N"),
                    DateTime.UtcNow.Ticks,
                    resolvedClass,
                    RunStartProfile.FromOfficialState(PlayerProfile.New().State),
                    tutorialEnabled: tutorialEnabled);
                if (!started.Started || started.Run == null)
                    throw new InvalidOperationException($"공식 런을 시작할 수 없습니다: {started.Status}");

                _map = new RunMapSession(started.Run, _loaded);
                _title.gameObject.SetActive(false);
                _classRoot.gameObject.SetActive(false);
                _replaceDialog.gameObject.SetActive(false);
                _resultRoot.gameObject.SetActive(false);
                _startingNew = false;
                RefreshMap();
            });
        }

        void Resume(SaveData save)
        {
            throw new InvalidOperationException("레거시 저장은 LG-05에서 제거되어 공식 런으로 승격·재개할 수 없습니다.");
        }

        void Attempt(Action action)
        {
            try { action(); }
            catch (Exception ex) { ShowError(action, ex); }
        }

        void ShowError(Action retry, Exception ex)
        {
            _retry = retry;
            _errorText.text = "진행 상태를 저장하거나 불러올 수 없습니다.\n" + ex.Message;
            _errorRoot.gameObject.SetActive(true);
        }

        RectTransform _errorRoot;
        TMP_Text _errorText;

        /// <summary>기존 호출자용. 실제 규칙은 <see cref="QaSaveDirectory"/>에 있다.</summary>
        public static string EditorQaSaveDirectory(string[] args) => QaSaveDirectory.Resolve(args);

        void Start()
        {
            _white = BattleScreenView.White();
            if (_canvasGo == null) Build();
            TakeScreen("Title");
            try
            {
                // IMP-044 FIX-01: 실제 Unity 제품 시작 시 OfficialRequired로 공식 카탈로그를 먼저 로드한다 (누락·오류 시 레거시 대체 금지).
                _official = OfficialCatalogRuntimeLoader.LoadRequired(OfficialCatalogDirectory);
                _data = BattleScreenView.LoadData();
                _display = UiProductText.Load(_data, _official);
                _loaded = GameDataLoader.Load(_data);
                ShowTitle();
            }
            catch (Exception ex)
            {
                _official = null;
                _retry = Start;
                _errorText.text = "초기화할 수 없습니다. " + ex.Message;
                _errorRoot.gameObject.SetActive(true);
            }
        }

        void OnDestroy()
        {
            if (_battleView != null) _battleView.CloseSession();
            if (_battleGo != null) Destroy(_battleGo);
            if (_nodeGo != null) Destroy(_nodeGo);
            if (_canvasGo != null) Destroy(_canvasGo);
            if (_eventsGo != null) Destroy(_eventsGo);
        }

        void RefreshMap()
        {
            var owner = TakeScreen("Map");
            _pauseButton.gameObject.SetActive(true);
            _resultRoot.gameObject.SetActive(false);
            _mapRoot.gameObject.SetActive(true);
            var snap = _map.Capture();
            _top.text = "층 " + snap.Floor + " · 노드 " + snap.Node + "    HP " + snap.Hp + "/" + snap.MaxHp
                + "    골드 " + snap.Gold + "    융합 충전 " + snap.FusionCharge + "/3" + (snap.FreeFusionPending ? " (+무료 융합 1회)" : "") + "    덱 " + snap.DeckCount + "장"
                + "\n유물 " + (snap.Relics.Length == 0 ? "없음" : string.Join(", ", snap.Relics.Select(NameOf)));

            for (int i = _nodesRoot.childCount - 1; i >= 0; i--) Destroy(_nodesRoot.GetChild(i).gameObject);
            foreach (var node in snap.Nodes)
            {
                float x = (node.Node - 5) * NodeSpacing;
                // 2층 모드는 기존 배치, 5층 모드는 5줄로 줄인 배치 (45노드).
                bool five = snap.Floors > 2;
                float y = five ? 330f - (node.Floor - 1) * 150f : node.Floor == 1 ? 170f : -90f;
                var box = Box(_nodesRoot, NodeColor(node), NodeWidth, five ? 120f : 130f);
                Place(box, x, y);
                string state = node.State == MapNodeState.Visited ? "완료" : node.State == MapNodeState.Current ? "현재" : "";
                Label(box, node.Id + "\n" + node.KindLabel + "\n" + state, 22);
                var button = box.gameObject.AddComponent<Button>();
                button.targetGraphic = box.GetComponent<Image>();
                var captured = node;
                button.onClick.AddListener(() => ClickNode(owner, captured));
            }

            if (snap.Outcome == RunOutcome.Victory) _hint.text = "런 승리";
            else if (snap.Outcome == RunOutcome.Defeat) _hint.text = "런 패배";
            else
            {
                var current = snap.Nodes.First(n => n.State == MapNodeState.Current);
                _hint.text = current.Enterable
                    ? current.Id + " " + current.KindLabel + ": 노드를 눌러 " + current.KindLabel + "에 들어갑니다."
                    : current.Id + " " + current.KindLabel + ": 이 노드의 화면은 아직 없습니다.";
            }
        }

        void ClickNode(UiInputOwner owner, MapNodeView node)
        {
            if (!_mapRoot.gameObject.activeInHierarchy || InputBlocked() || !node.Enterable || !_map.CanEnter(node.Floor, node.Node)) return;
            Command(owner, UiInputState.Transitioning, () => Attempt(() =>
            {
                ShowBattle(_map.EnterBattle());
            }));
        }

        void ShowBattle(BattleScreenSession session)
        {
            _pauseButton.gameObject.SetActive(true);
            _mapRoot.gameObject.SetActive(false);
            _battleGo = new GameObject("BattleScreen");
            var view = _battleGo.AddComponent<BattleScreenView>();
            view.Display = _display;
            view.Attach(session, _data, OnBattleDone);
            view.OnBattleFinished = () => Attempt(SaveBattleOutcome);
            view.OpenPause = OpenPause;
            view.InputBlocked = InputBlocked;
            view.OverlayState = () => _errorRoot.gameObject.activeSelf ? UiInputState.SaveFailed : (UiInputState?)null;
            view.PauseInspect = () => _pauseRoot.gameObject.activeSelf && !_errorRoot.gameObject.activeSelf;
            view.TakeInput(_gate);
            _battleView = view;
        }

        void CloseNodeScreen()
        {
            if (_nodeGo != null) _nodeGo.SetActive(false);
            Destroy(_nodeGo);
            _nodeGo = null;
        }

        void SaveBattleOutcome()
        {
            var result = _map.Result();
            _pauseButton.gameObject.SetActive(false);
        }

        void OnBattleDone()
        {
            if (_battleGo == null) return;
            Attempt(() =>
            {
                var result = _map.Result();
                if (result.Battle == BattleOutcome.EmergencyStopped)
                {
                    SaveBattleOutcome();
                    return;
                }

                SaveBattleOutcome();
                CloseBattle();
                if (result.Battle == BattleOutcome.Victory) ShowResult(result);
                else ShowRunEnd();
            });
        }

        void ShowResult(BattleResultView result)
        {
            TakeScreen("Result", result.CanConfirm ? UiInputState.Ready : UiInputState.Settled);
            _pauseButton.gameObject.SetActive(false);
            _mapRoot.gameObject.SetActive(false);
            _resultRoot.gameObject.SetActive(true);
            _result = result;
            _pickCard = null;
            _pickRelic = null;
            string kind = RunMapSession.KindLabel(result.Kind);
            string head = result.NodeId + " " + kind + "\nHP " + result.HpBefore + " → " + result.HpAfter + " / " + result.MaxHp;
            if (result.Battle == BattleOutcome.Victory)
            {
                bool newBossRelic = !string.IsNullOrEmpty(result.AutoRelic) && _map != null && !_map.Run.Relics.Contains(result.AutoRelic);
                _resultText.text = "승리\n" + head + "\n보상 골드 +" + result.RewardGold
                    + (newBossRelic ? "\n보스 유물 " + NameOf(result.AutoRelic) + " 획득" : "")
                    + (result.NeedsRelicChoice ? "\n유물 1개를 고르세요. 카드는 고르거나 건너뛸 수 있습니다." : "\n카드 1장을 고르거나 건너뛰세요.");
            }
            else
            {
                _resultText.text = "패배 — 런 종료\n" + head;
            }
            RenderChoices();
            // 다시 시작은 정상 패배 때만. 비상 중단은 패배 결과 화면으로 오지 않는다 (IMP-006).
            _restart.gameObject.SetActive(result.Battle == BattleOutcome.Defeat);
        }

        /// <summary>카드·유물 후보 버튼과 확정 버튼을 현재 선택에 맞게 다시 그린다.</summary>
        void RenderChoices()
        {
            for (int i = _choicesRoot.childCount - 1; i >= 0; i--) Destroy(_choicesRoot.GetChild(i).gameObject);
            bool confirmable = _result != null && _result.CanConfirm;
            _confirm.gameObject.SetActive(confirmable);
            if (!confirmable) return;
            var owner = _gate.Owner;

            for (int i = 0; i < _result.CardChoices.Length; i++)
            {
                int index = i;
                bool picked = _pickCard == i;
                var b = ChoiceButton(NameOf(_result.CardChoices[i]), new Vector2(-340f + i * 340f, -20f), picked);
                b.onClick.AddListener(() => { SaveChoice(owner, _pickCard == index ? (int?)null : index, _pickRelic); });
            }
            for (int i = 0; i < _result.RelicChoices.Length; i++)
            {
                int index = i;
                bool picked = _pickRelic == i;
                var b = ChoiceButton("유물 " + NameOf(_result.RelicChoices[i]), new Vector2(-340f + i * 340f, -140f), picked);
                b.onClick.AddListener(() => { SaveChoice(owner, _pickCard, index); });
            }

            bool needRelic = _result.NeedsRelicChoice && _pickRelic == null;
            _confirm.interactable = !needRelic;
            _confirmLabel.text = needRelic ? "유물을 고르세요"
                : _pickCard == null ? "카드 건너뛰고 확정" : "확정: " + NameOf(_result.CardChoices[_pickCard.Value]);
        }

        Button ChoiceButton(string text, Vector2 pos, bool picked)
        {
            var box = Box(_choicesRoot, picked ? new Color(0.6f, 0.45f, 0.12f, 1f) : new Color(0.22f, 0.24f, 0.3f, 1f), 320f, 100f);
            Place(box, pos.x, pos.y);
            Label(box, text, 22);
            var button = box.gameObject.AddComponent<Button>();
            button.targetGraphic = box.GetComponent<Image>();
            return button;
        }

        void SaveChoice(UiInputOwner owner, int? card, int? relic)
        {
            Command(owner, UiInputState.RewardProcessing, () => Attempt(() =>
            {
                _pickCard = card;
                _pickRelic = relic;
                RenderChoices();
            }));
        }

        void OnConfirm()
        {
            if (!_resultRoot.gameObject.activeSelf || _result == null || !_result.CanConfirm || !_confirm.interactable) return;
            Command(_gate.Owner, UiInputState.RewardProcessing, () => Attempt(() =>
            {
                if (!_map.ConfirmReward(_pickCard, _pickRelic))
                    throw new InvalidOperationException("보상 확정을 처리하지 못했습니다.");
                _resultRoot.gameObject.SetActive(false);
                if (_map.Run.Outcome == RunOutcome.InProgress) RefreshMap();
                else ShowRunEnd();
            }));
        }

        void ShowRunEnd()
        {
            TakeScreen("RunEnd", UiInputState.Settled);
            _pauseButton.gameObject.SetActive(false);
            _resultRoot.gameObject.SetActive(true);
            _mapRoot.gameObject.SetActive(false);
            var snap = _map.Capture();
            _resultText.text = (snap.Outcome == RunOutcome.Forfeit ? "런 포기" : snap.Outcome == RunOutcome.Victory ? "런 승리\n" + snap.Floors + "층 보스를 처치했습니다." : "패배 — 런 종료")
                + "\nHP " + snap.Hp + "/" + snap.MaxHp + "  골드 " + snap.Gold;
            _result = null;
            RenderChoices();
            _restart.gameObject.SetActive(true);
        }

        string NameOf(string id) => _display.NameOf(id);

        void OnRestart()
        {
            if (!_resultRoot.gameObject.activeSelf) return;
            Command(_gate.Owner, UiInputState.Transitioning, () => Attempt(ShowTitle), UiInputRequest.LeaveScreen, conditionMet: true);
        }

        static Color NodeColor(MapNodeView node)
        {
            if (node.State == MapNodeState.Visited) return new Color(0.2f, 0.28f, 0.22f, 1f);
            if (node.State == MapNodeState.Current) return node.Enterable ? new Color(0.6f, 0.45f, 0.12f, 1f) : new Color(0.45f, 0.2f, 0.2f, 1f);
            return new Color(0.16f, 0.17f, 0.22f, 1f);
        }

        void Build()
        {
            // 오버레이 Canvas 뒤의 화면을 매 프레임 초기화할 카메라가 필요하다.
            if (!Camera.allCameras.Any(camera => camera.targetDisplay == 0 && camera.targetTexture == null))
            {
                var background = new GameObject("RunBackgroundCamera");
                background.transform.SetParent(transform, false);
                var camera = background.AddComponent<Camera>();
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0.06f, 0.06f, 0.08f, 1f);
                camera.cullingMask = 0;
            }

            _canvasGo = new GameObject("MapCanvas");
            var canvas = _canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = _canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            _canvasGo.AddComponent<GraphicRaycaster>();
            if (FindFirstObjectByType<EventSystem>() == null)
            {
                _eventsGo = new GameObject("EventSystem");
                _eventsGo.AddComponent<EventSystem>();
                _eventsGo.AddComponent<InputSystemUIInputModule>();
            }

            _mapRoot = Stretch(_canvasGo.transform, "MapRoot");
            var topBar = Box(_mapRoot, new Color(0.08f, 0.08f, 0.1f, 1f), 1900f, 72f);
            Place(topBar, 0f, 490f);
            _top = Label(topBar, "", 22);
            _nodesRoot = Stretch(_mapRoot, "Nodes");
            var hintBar = Box(_mapRoot, new Color(0.1f, 0.1f, 0.12f, 1f), 1900f, 56f);
            Place(hintBar, 0f, -400f);
            _hint = Label(hintBar, "", 24);

            _resultRoot = Stretch(_canvasGo.transform, "ResultRoot");
            var panel = Box(_resultRoot, new Color(0f, 0f, 0f, 0.9f), 1100f, 720f);
            Place(panel, 0f, 0f);
            _resultText = Label(panel, "", 30);
            _resultText.rectTransform.offsetMin = new Vector2(20f, 380f);
            _choicesRoot = Stretch(panel, "Choices");
            _confirm = ActionButton(panel, "확정", new Vector2(0f, -290f), OnConfirm);
            _confirm.GetComponent<RectTransform>().sizeDelta = new Vector2(420f, 64f);
            _confirmLabel = _confirm.GetComponentInChildren<TMP_Text>();
            _restart = ActionButton(panel, "타이틀로", new Vector2(0f, -290f), OnRestart);
            _resultRoot.gameObject.SetActive(false);

            var pauseControl = Stretch(_canvasGo.transform, "PauseControl");
            var pauseCanvas = pauseControl.gameObject.AddComponent<Canvas>();
            pauseCanvas.overrideSorting = true;
            pauseCanvas.sortingOrder = 60;
            pauseControl.gameObject.AddComponent<GraphicRaycaster>();
            _pauseButton = ActionButton(pauseControl, "일시정지", new Vector2(820f, 415f), OpenPause);
            _pauseButton.name = "PauseGame";
            // 전투 일시정지 전용 투명 차단 영역 (FIX-QA-01). 메뉴(70 이상) 아래, 전투 화면과 일시정지 버튼(60) 위. 보이지 않는다.
            _pauseShield = Stretch(_canvasGo.transform, "PauseShield");
            var shieldCanvas = _pauseShield.gameObject.AddComponent<Canvas>();
            shieldCanvas.overrideSorting = true;
            shieldCanvas.sortingOrder = 69;
            _pauseShield.gameObject.AddComponent<GraphicRaycaster>();
            _pauseShield.gameObject.AddComponent<Image>().color = Color.clear;
            _pauseShield.gameObject.AddComponent<PauseShield>().Clicked = eventData =>
            {
                if (_battleView != null) _battleView.InspectUnder(eventData, _pauseShield);
            };
            _pauseShield.gameObject.SetActive(false);
            _title = Stretch(_canvasGo.transform, "Title");
            Label(_title, "다크 레기온", 44).rectTransform.anchoredPosition = new Vector2(0f, 400f);
            var newFive = ActionButton(_title, "5층 모드 새 게임", new Vector2(0f, 300f), () => StartNew(true));
            newFive.name = "NewGameFive";
            newFive.GetComponent<RectTransform>().sizeDelta = new Vector2(320f, 56f);
            var newTwo = ActionButton(_title, "2층 모드 새 게임", new Vector2(0f, 210f), () => StartNew(false));
            newTwo.name = "NewGame";
            newTwo.GetComponent<RectTransform>().sizeDelta = new Vector2(320f, 56f);
            _continue = ActionButton(_title, "이어하기", new Vector2(0f, 120f), ContinueRun);
            _continue.name = "ContinueGame";
            ActionButton(_title, "설정", new Vector2(0f, -60f), () => OpenSettings(false));
            ActionButton(_title, "크레딧", new Vector2(0f, -150f), () =>
            {
                _title.gameObject.SetActive(false);
                _creditsRoot.gameObject.SetActive(true);
            });
            ActionButton(_title, "종료", new Vector2(0f, -240f), () => Application.Quit());
            _status = Label(_title, "", 24);
            _status.rectTransform.anchoredPosition = new Vector2(0f, -330f);
            _status.raycastTarget = false;

            _classRoot = Stretch(_canvasGo.transform, "ClassSelect");
            var classBack = Box(_classRoot, new Color(0.06f, 0.06f, 0.08f, 1f), 1920f, 1080f);
            Place(classBack, 0f, 0f);
            Label(_classRoot, "클래스 선택 (5층 모드)", 40).rectTransform.anchoredPosition = new Vector2(0f, 400f);
            _classButtons = Stretch(_classRoot, "ClassButtons");
            _classInfo = Label(_classRoot, "", 24);
            _classInfo.rectTransform.anchoredPosition = new Vector2(0f, -250f);
            ActionButton(_classRoot, "뒤로", new Vector2(0f, -360f), CloseClassSelect).name = "ClassBack";
            _classRoot.gameObject.SetActive(false);

            _replaceDialog = Stretch(_canvasGo.transform, "ReplaceRunDialog");
            var replacePanel = Box(_replaceDialog, new Color(0.08f, 0.08f, 0.1f, 1f), 1000f, 420f);
            Place(replacePanel, 0f, 0f);
            var question = Label(replacePanel, "기존 런 포기\n기존 진행을 포기하고 새 게임을 시작할까요?\n포기한 런의 정산 보상은 지급되지 않습니다.", 30);
            question.rectTransform.anchoredPosition = new Vector2(0f, 75f);
            question.raycastTarget = false;
            _replaceConfirm = ActionButton(replacePanel, "포기하고 시작", new Vector2(-170f, -100f), ConfirmReplacement);
            _replaceConfirm.name = "ConfirmReplaceRun";
            ActionButton(replacePanel, "취소", new Vector2(170f, -100f), CancelReplacement).name = "CancelReplaceRun";
            _replaceDialog.gameObject.SetActive(false);

            BuildPauseMenus();

            var overlay = new GameObject("SaveErrorCanvas", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
            overlay.transform.SetParent(_canvasGo.transform, false);
            var errorCanvas = overlay.GetComponent<Canvas>();
            errorCanvas.overrideSorting = true;
            errorCanvas.sortingOrder = 100;
            _errorRoot = Stretch(overlay.transform, "SaveError");
            var backdrop = Box(_errorRoot, new Color(0f, 0f, 0f, 0.95f), 1920f, 1080f);
            _errorText = Label(backdrop, "", 30);
            _errorText.raycastTarget = false;
            ActionButton(backdrop, "다시 시도", new Vector2(0f, -180f), () => Command(_gate.Owner, UiInputState.Saving, () =>
            {
                _errorRoot.gameObject.SetActive(false);
                if (_retry != null) Attempt(_retry);
            }, UiInputRequest.Retry));
            _errorRoot.gameObject.SetActive(false);
        }

        void BuildPauseMenus()
        {
            var pause = BuildMenu("Pause", 70, "일시정지", out _pauseRoot);
            ActionButton(pause, "계속", new Vector2(0f, 90f), ResumePlay).name = "ResumeGame";
            ActionButton(pause, "설정", new Vector2(0f, 0f), () => OpenSettings(true));
            ActionButton(pause, "타이틀로", new Vector2(0f, -180f), ReturnToTitle).name = "PauseToTitle";

            var settings = BuildMenu("Settings", 71, "화면 설정", out _settingsRoot);
            _displayOptions = Label(settings, "", 24);
            _displayOptions.rectTransform.anchoredPosition = new Vector2(0f, 125f);
            ActionButton(settings, "화면 모드", new Vector2(-215f, 0f), () =>
            {
                _modeIndex = (_modeIndex + 1) % DisplayModes.Length;
                ApplyDisplayOptions();
            });
            ActionButton(settings, "해상도", new Vector2(0f, 0f), () =>
            {
                _resolutionIndex = (_resolutionIndex + 1) % ResolutionWidths.Length;
                ApplyDisplayOptions();
            });
            ActionButton(settings, "수직 동기화", new Vector2(215f, 0f), () =>
            {
                QualitySettings.vSyncCount = QualitySettings.vSyncCount == 0 ? 1 : 0;
                UpdateDisplayOptions();
            });
            ActionButton(settings, "뒤로", new Vector2(0f, -180f), CloseSettings);

            var credits = BuildMenu("Credits", 71, "크레딧", out _creditsRoot);
            Label(credits, "다크 레기온 개발팀\n게임 엔진: Unity\nUI 글꼴: Noto Sans KR 2.004 (SIL Open Font License 1.1)\n© 2014-2021 Adobe (http://www.adobe.com/).", 26);
            ActionButton(credits, "뒤로", new Vector2(0f, -180f), CloseCredits);
        }

        RectTransform BuildMenu(string name, int order, string heading, out RectTransform root)
        {
            var layer = new GameObject(name, typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
            layer.transform.SetParent(_canvasGo.transform, false);
            var canvas = layer.GetComponent<Canvas>();
            canvas.overrideSorting = true;
            canvas.sortingOrder = order;
            root = Stretch(layer.transform, name + "Root");
            var backdrop = root.gameObject.AddComponent<Image>();
            backdrop.color = new Color(0f, 0f, 0f, 0.8f);
            var panel = Box(root, new Color(0.10f, 0.11f, 0.15f), 760f, 540f);
            Place(panel, 0f, 0f);
            Label(panel, heading, 36).rectTransform.anchoredPosition = new Vector2(0f, 210f);
            root.gameObject.SetActive(false);
            return panel;
        }

        RectTransform Box(Transform parent, Color color, float width, float height)
        {
            var go = new GameObject("Box", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(width, height);
            var image = go.AddComponent<Image>();
            image.sprite = _white;
            image.color = color;
            return rt;
        }

        static TMP_Text Label(RectTransform parent, string text, int size) => UiProductText.Label(parent, text, size, 6f, 6f);

        Button ActionButton(RectTransform parent, string text, Vector2 pos, Action action)
        {
            var box = Box(parent, new Color(0.22f, 0.24f, 0.3f, 1f), 180f, 56f);
            Place(box, pos.x, pos.y);
            Label(box, text, 24);
            var button = box.gameObject.AddComponent<Button>();
            button.targetGraphic = box.GetComponent<Image>();
            button.onClick.AddListener(() => action());
            return button;
        }

        static void Place(RectTransform rt, float x, float y)
        {
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = new Vector2(x, y);
        }

        static RectTransform Stretch(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            return rt;
        }
    }
}
