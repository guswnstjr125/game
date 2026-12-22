using System;
using System.Linq;
using DarkLegion.Core;
using DarkLegion.Data;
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
        Font _font;
        Sprite _white;
        GameObject _canvasGo;
        GameObject _eventsGo;
        GameObject _battleGo;
        GameObject _nodeGo;
        RectTransform _mapRoot;
        RectTransform _nodesRoot;
        RectTransform _resultRoot;
        Text _top;
        Text _hint;
        Text _resultText;
        Button _confirm;
        Text _confirmLabel;
        Button _restart;
        RectTransform _choicesRoot;
        BattleResultView _result;
        int? _pickCard;
        int? _pickRelic;
        readonly System.Collections.Generic.Dictionary<string, string> _names = new System.Collections.Generic.Dictionary<string, string>();

        GameDataLoadResult _loaded;
        SaveFileStore _store;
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
        SaveData _checkpoint;
        RectTransform _title;
        Text _status;
        Button _continue;
        RectTransform _replaceDialog;
        RectTransform _classRoot;
        RectTransform _classButtons;
        Text _classInfo;
        ClassSelectScreenSession _classSession;
        SaveData _classExpected;
        bool _newFive;
        Button _replaceConfirm;
        SaveData _replaceExpected;
        bool _startingNew;
        Action _retry;
        public string SaveDirectory { get; set; }

        RectTransform _metaRoot;
        RectTransform _metaContent;
        RectTransform _metaConfirmRoot;
        Text _metaBalance;
        Text _metaNotice;
        Text _metaConfirmText;
        string _metaConfirmUnlockId;
        bool _showMetaAchievements;

        RectTransform _pauseRoot;
        RectTransform _settingsRoot;
        RectTransform _creditsRoot;
        RectTransform _forfeitRoot;
        Text _displayOptions;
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

        // 상점·성소·소모품 연결 (2차 MVP, `37` §2.8·§2.10·§2.11)
        RectTransform _shrineRoot;
        Text _shrineText;
        RectTransform _conRoot;
        int _conSelected = -1;
        CardPickView _mapPick;

        // 모든 화면이 함께 쓰는 입력 게이트 (IMP-050B, RC-UI03~05). 화면이 바뀔 때마다 소유권을 새로 받는다.
        readonly UiInputGate _gate = new UiInputGate(() => Time.frameCount);
        bool _pauseDeferred;
        readonly System.Collections.Generic.Dictionary<string, string> _texts = new System.Collections.Generic.Dictionary<string, string>();

        bool InputBlocked() => _pauseRoot.gameObject.activeSelf || _settingsRoot.gameObject.activeSelf ||
            _forfeitRoot.gameObject.activeSelf || _errorRoot.gameObject.activeSelf || _pauseFrame == Time.frameCount ||
            _shrineRoot.gameObject.activeSelf || _mapPick != null;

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
            CloseMapPick();
            _shrineRoot.gameObject.SetActive(false);
            _pauseRoot.gameObject.SetActive(false);
            _forfeitRoot.gameObject.SetActive(false);
            CloseBattle();
            CloseNodeScreen();
            if (_gate.Owner.Screen != "Title")
            {
                Resume(_checkpoint = _store.LoadRun());
                return;
            }
            _startingNew = false;
            _replaceDialog.gameObject.SetActive(false);
            CloseMetaGrowth();
            ShowTitle();
        }

        void Update()
        {
            if (_pauseDeferred) OpenPause();
            if (Keyboard.current?.escapeKey.wasPressedThisFrame != true || _pauseFrame == Time.frameCount ||
                _errorRoot == null || _errorRoot.gameObject.activeSelf) return;
            if (_mapPick != null) CloseMapPick();
            else if (_shrineRoot.gameObject.activeSelf) CloseShrine();
            else if (_metaConfirmRoot.gameObject.activeSelf) _metaConfirmRoot.gameObject.SetActive(false);
            else if (_metaRoot.gameObject.activeSelf) CloseMetaGrowth();
            else if (_settingsRoot.gameObject.activeSelf) CloseSettings();
            else if (_creditsRoot.gameObject.activeSelf) CloseCredits();
            else if (_classRoot.gameObject.activeSelf) CloseClassSelect();
            else if (_forfeitRoot.gameObject.activeSelf) CancelForfeit();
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
            if (_battleGo != null && _checkpoint.Phase != RunSavePhase.BattleEntry) return;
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

        void OpenMetaGrowth()
        {
            _title.gameObject.SetActive(false);
            _metaRoot.gameObject.SetActive(true);
            _showMetaAchievements = false;
            _metaNotice.text = "";
            RefreshMetaGrowth();
        }

        void CloseMetaGrowth()
        {
            _metaConfirmUnlockId = null;
            _metaConfirmRoot.gameObject.SetActive(false);
            _metaRoot.gameObject.SetActive(false);
            _title.gameObject.SetActive(true);
        }

        void RefreshMetaGrowth()
        {
            var session = new MetaGrowthScreenSession(_store);
            _metaBalance.text = "타락의 영혼  " + session.MetaSoul + "      심연 인장  " + session.MetaSigil;
            for (int i = _metaContent.childCount - 1; i >= 0; i--) Destroy(_metaContent.GetChild(i).gameObject);
            if (!_showMetaAchievements)
            {
                var rows = session.Unlocks();
                for (int i = 0; i < rows.Count; i++)
                {
                    var row = rows[i];
                    int column = i % 2;
                    int line = i / 2;
                    var box = Box(_metaContent, row.Unlocked ? new Color(0.14f, 0.28f, 0.22f, 1f) : new Color(0.15f, 0.17f, 0.22f, 1f), 850f, 158f);
                    Place(box, column == 0 ? -445f : 445f, 180f - line * 172f);
                    box.name = "MetaUnlock_" + row.UnlockId;
                    string cost = row.SigilCost > 0 ? "영혼 " + row.SoulCost + " · 인장 " + row.SigilCost : "영혼 " + row.SoulCost;
                    string state = row.Unlocked ? "언락됨" : row.PurchaseAvailable ? "구매 가능" : row.ConditionText + " · " + (row.SoulCost > session.MetaSoul || row.SigilCost > session.MetaSigil ? "화폐 부족" : "조건 미충족");
                    var body = Label(box, row.Name + "\n" + row.Effect + "\n" + cost + "\n" + state, 21);
                    body.rectTransform.offsetMin = new Vector2(12f, 8f);
                    body.rectTransform.offsetMax = new Vector2(-195f, -8f);
                    body.alignment = TextAnchor.MiddleLeft;
                    if (!row.Unlocked)
                    {
                        string unlockId = row.UnlockId;
                        string unlockName = row.Name;
                        var buy = ActionButton(box, row.PurchaseAvailable ? "언락" : "잠김", new Vector2(315f, -45f), () => OpenMetaConfirmation(unlockId, unlockName, row.SoulCost, row.SigilCost));
                        buy.name = "MetaBuy_" + unlockId;
                        buy.interactable = row.PurchaseAvailable;
                    }
                }
            }
            else
            {
                var rows = session.Achievements();
                for (int i = 0; i < rows.Count; i++)
                {
                    var row = rows[i];
                    int column = i / 6;
                    int line = i % 6;
                    var box = Box(_metaContent, row.Achieved ? new Color(0.14f, 0.28f, 0.22f, 1f) : new Color(0.15f, 0.17f, 0.22f, 1f), 850f, 108f);
                    Place(box, column == 0 ? -445f : 445f, 205f - line * 114f);
                    box.name = "MetaAchievement_" + row.AchievementId;
                    string progress = row.Achieved ? "달성" : row.Progress + "/" + row.Target;
                    string reward = row.SoulReward > 0 ? "영혼 " + row.SoulReward : "";
                    if (row.SigilReward > 0) reward += (reward.Length > 0 ? " · " : "") + "인장 " + row.SigilReward;
                    Label(box, row.Name + "  " + progress + "\n" + row.ConditionText + "\n보상: " + reward, 20);
                }
            }
        }

        void SelectMetaTab(bool achievements)
        {
            _showMetaAchievements = achievements;
            _metaNotice.text = "";
            RefreshMetaGrowth();
        }

        void OpenMetaConfirmation(string unlockId, string name, int soul, int sigil)
        {
            _metaConfirmUnlockId = unlockId;
            string cost = sigil > 0 ? "영혼 " + soul + "과 인장 " + sigil : "영혼 " + soul;
            _metaConfirmText.text = cost + "을 사용해 " + name + "을(를) 언락할까요?";
            _metaConfirmRoot.gameObject.SetActive(true);
        }

        void ConfirmMetaPurchase()
        {
            if (string.IsNullOrEmpty(_metaConfirmUnlockId)) return;
            Command(_gate.Owner, UiInputState.Saving, () =>
            {
                var result = new MetaGrowthScreenSession(_store).Purchase(_metaConfirmUnlockId);
                _metaConfirmUnlockId = null;
                _metaConfirmRoot.gameObject.SetActive(false);
                _metaNotice.text = result == MetaUnlockResult.Purchased ? "언락을 저장했습니다. 다음 런부터 적용됩니다." : "언락하지 못했습니다: " + result;
                RefreshMetaGrowth();
            });
        }

        void OpenForfeit()
        {
            _pauseRoot.gameObject.SetActive(false);
            _forfeitRoot.gameObject.SetActive(true);
        }

        void CancelForfeit()
        {
            _forfeitRoot.gameObject.SetActive(false);
            _pauseRoot.gameObject.SetActive(true);
        }

        void ConfirmForfeit()
        {
            if (!_forfeitRoot.gameObject.activeSelf || _errorRoot.gameObject.activeSelf) return;
            Command(_gate.Owner, UiInputState.Saving, () => Attempt(() =>
            {
                var run = RunSave.Restore(_checkpoint);
                RunFlow.Forfeit(run);
                WriteCheckpoint(RunSave.CaptureSettlement(run, Settlement(run)));
                _forfeitRoot.gameObject.SetActive(false);
                CloseBattle();
                Attempt(() => Resume(_checkpoint));
            }), UiInputRequest.PauseMenu);
        }

        void ReturnToTitle()
        {
            if (!_pauseRoot.gameObject.activeSelf || _errorRoot.gameObject.activeSelf) return;
            Command(_gate.Owner, UiInputState.Saving, () => Attempt(() =>
            {
                // 전투 도중에는 이미 확정된 진입 저장을 그대로 사용한다 (D-37).
                if (_battleGo == null) WriteCheckpoint(RunSave.Capture(_map.Run, RunSavePhase.Map));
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
            _checkpoint = null;
            try
            {
                _checkpoint = _store.LoadRun();
                if (_checkpoint != null) RunSave.Restore(_checkpoint);
                _continue.interactable = _checkpoint != null;
            }
            catch (Exception ex) { _status.text = "저장을 읽을 수 없습니다. " + ex.Message; }
        }

        void StartNew(bool fiveFloors)
        {
            if (!_title.gameObject.activeSelf || _startingNew) return;
            Command(_gate.Owner, UiInputState.Transitioning, () => ChooseNew(fiveFloors));
        }

        void ContinueRun()
        {
            if (!_title.gameObject.activeSelf) return;
            Command(_gate.Owner, UiInputState.Transitioning, () => Attempt(() => Resume(_checkpoint = _store.LoadRun())));
        }

        void ChooseNew(bool fiveFloors)
        {
            _newFive = fiveFloors;
            if (!_store.HasRunSlot)
            {
                BeginNew(null);
                return;
            }

            if (!_continue.interactable || _checkpoint.Phase == RunSavePhase.SettlementPending)
            {
                _status.text = "기존 저장을 확인해 주세요. 정산 대기 중이면 이어하기로 결과를 마쳐 주세요.";
                return;
            }

            _replaceExpected = _checkpoint;
            _replaceConfirm.interactable = true;
            _title.gameObject.SetActive(false);
            _replaceDialog.gameObject.SetActive(true);
        }

        void CancelReplacement()
        {
            if (_startingNew || !_replaceDialog.gameObject.activeSelf) return;
            _replaceExpected = null;
            _replaceDialog.gameObject.SetActive(false);
            _title.gameObject.SetActive(true);
        }

        void ConfirmReplacement()
        {
            if (_startingNew || !_replaceDialog.gameObject.activeSelf || _replaceExpected == null) return;
            Command(_gate.Owner, UiInputState.Transitioning, () =>
            {
                _replaceConfirm.interactable = false;
                BeginNew(_replaceExpected);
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
            _classExpected = expected;
            _replaceDialog.gameObject.SetActive(false);
            _title.gameObject.SetActive(false);
            _classSession = new ClassSelectScreenSession(_store.LoadMeta());
            for (int i = _classButtons.childCount - 1; i >= 0; i--) Destroy(_classButtons.GetChild(i).gameObject);
            var rows = _classSession.Rows();
            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                string body = row.Name + "\n" + row.ClassId + "\n" + (row.Selectable
                    ? "HP " + row.Hp + "  골드 " + row.Gold + "\n유물 " + NameOf(row.RelicId) + "\n시작 덱 " + row.DeckCount + "장"
                    : row.UnlockText);
                var box = Box(_classButtons, row.Selectable ? new Color(0.22f, 0.24f, 0.3f, 1f) : new Color(0.12f, 0.12f, 0.15f, 1f), 340f, 330f);
                Place(box, -720f + i * 360f, 40f);
                box.name = "Class_" + row.ClassId;
                Label(box, body, 21);
                var button = box.gameObject.AddComponent<Button>();
                button.targetGraphic = box.GetComponent<Image>();
                button.interactable = row.Selectable;
                string classId = row.ClassId;
                button.onClick.AddListener(() => PickClass(classId));
            }
            _classInfo.text = "보유 영혼 " + _classSession.MetaSoul + "  인장 " + _classSession.MetaSigil + "  ·  잠긴 클래스의 해금 구매는 다음 단계에서 열립니다.";
            _classRoot.gameObject.SetActive(true);
        }

        void PickClass(string classId)
        {
            if (!_classRoot.gameObject.activeSelf || _startingNew || _errorRoot.gameObject.activeSelf) return;
            Command(_gate.Owner, UiInputState.Transitioning, () => BeginNewRun(_classExpected, classId));
        }

        void CloseClassSelect()
        {
            if (_startingNew) return;
            _classExpected = null;
            _classRoot.gameObject.SetActive(false);
            _title.gameObject.SetActive(true);
        }

        void BeginNewRun(SaveData expected, string classId)
        {
            _startingNew = true;
            SaveData next = null;
            Attempt(() =>
            {
                if (next == null)
                {
                    if (_official == null)
                        throw new InvalidOperationException("공식 카탈로그가 로드되지 않아 새 런을 시작할 수 없습니다.");
                    var meta = _store.LoadMeta();
                    string resolvedClass = string.IsNullOrWhiteSpace(classId) ? "NEC" : classId;
                    // FIX-05: 기존 develop의 튜토리얼 활성화 조건(!meta.TutorialDone && NEC)을 보존한다.
                    bool tutorialEnabled = !meta.TutorialDone && string.Equals(resolvedClass, "NEC", StringComparison.Ordinal);
                    var started = _official.TryStartOfficialRun(
                        Guid.NewGuid().ToString("N"),
                        DateTime.UtcNow.Ticks,
                        resolvedClass,
                        RunStartProfile.FromMeta(meta),
                        tutorialEnabled: tutorialEnabled);
                    if (!started.Started || started.Run == null)
                        throw new InvalidOperationException($"공식 런을 시작할 수 없습니다: {started.Status}");
                    next = RunSave.Capture(started.Run, RunSavePhase.Map);
                }

                bool saved = expected == null
                    ? !_store.HasRunSlot && _store.SaveRun(next)
                    : _store.ReplaceActiveRun(expected, next);
                if (!saved)
                    throw new InvalidOperationException("새 게임을 저장하지 못했습니다. 기존 저장을 유지했습니다.");

                _checkpoint = next;
                _replaceExpected = null;
                _classExpected = null;
                _classRoot.gameObject.SetActive(false);
                _replaceDialog.gameObject.SetActive(false);
                _startingNew = false;
                Attempt(() => Resume(next));
            });
        }

        void Resume(SaveData save)
        {
            if (save == null) throw new InvalidOperationException("이어할 저장이 없습니다.");
            if (_official == null) throw new InvalidOperationException("공식 카탈로그가 로드되지 않아 런을 재개할 수 없습니다.");
            var restored = RunSave.Restore(save);
            restored.AttachOfficialCatalog(_official);
            _map = new RunMapSession(restored, _loaded);
            _title.gameObject.SetActive(false);
            _classRoot.gameObject.SetActive(false);
            _resultRoot.gameObject.SetActive(false);
            switch (save.Phase)
            {
                case RunSavePhase.Map:
                    // 상점에 들어간 채 저장했으면 같은 진열(구매 상태 포함)로 상점을 다시 연다.
                    if (_map.Run.Shop != null && ShopScreenSession.IsOpen(_map.Run, _loaded)) OpenShop();
                    else RefreshMap();
                    break;
                case RunSavePhase.BattleEntry:
                    ShowBattle(save.BattleEntryEvent == null ? _map.EnterBattle() : _map.ResumeForcedBattle());
                    break;
                case RunSavePhase.RewardPending:
                    if (save.Reward.Event != null) OpenEvent(save.Reward.Event);
                    else
                    {
                        var r = save.Reward;
                        ShowResult(new BattleResultView
                        {
                            Battle = BattleOutcome.Victory, Run = _map.Run.Outcome,
                            NodeId = r.NodeId, Kind = r.Source == RewardSource.Boss ? NodeKind.Boss : r.Source == RewardSource.Elite ? NodeKind.Elite : NodeKind.Battle,
                            HpBefore = _map.Run.CurrentHp, HpAfter = _map.Run.CurrentHp, MaxHp = _map.Run.MaxHp,
                            RewardGold = r.Gold, CardChoices = r.CardChoices.ToArray(), RelicChoices = r.RelicChoices.ToArray(),
                            AutoRelic = r.AutoRelic, CanConfirm = true
                        });
                        _pickCard = r.SelectedCard < 0 ? (int?)null : r.SelectedCard;
                        _pickRelic = r.SelectedRelic < 0 ? (int?)null : r.SelectedRelic;
                        RenderChoices();
                    }
                    break;
                case RunSavePhase.RestPending: OpenRest(save.Rest); break;
                case RunSavePhase.SettlementPending:
                    if (!_store.ApplySettlement(save.Settlement)) throw new InvalidOperationException("정산을 저장할 수 없습니다.");
                    ShowRunEnd();
                    break;
            }
        }

        void WriteCheckpoint(SaveData save)
        {
            if (!_store.SaveRun(save)) throw new InvalidOperationException("기존 저장을 유지했습니다.");
            _checkpoint = save;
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
        Text _errorText;

        // QA uses distinct editor and player directories before any save store operation.
        public static string EditorQaSaveDirectory(string[] args)
        {
            if (Array.IndexOf(args, "-darkLegionQa") >= 0)
            {
#if UNITY_EDITOR
                const string qaFolder = "DarkLegion-QA-45";
#else
                const string qaFolder = "DarkLegion-Player-QA";
#endif
                string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), qaFolder, "6cb99920");
                var directory = new System.IO.DirectoryInfo(path);
                for (var parent = directory; parent != null; parent = parent.Parent)
                    if (parent.Exists && (parent.Attributes & System.IO.FileAttributes.ReparsePoint) != 0)
                        throw new System.IO.IOException("QA 저장 경로에 연결 경로가 있습니다.");
                directory.Create();
                return directory.FullName;
            }
            return null;
        }

        void Start()
        {
            _font = BattleScreenView.LoadFont();
            _white = BattleScreenView.White();
            if (_canvasGo == null) Build();
            TakeScreen("Title");
            try
            {
                // IMP-044 FIX-01: 실제 Unity 제품 시작 시 OfficialRequired로 공식 카탈로그를 먼저 로드한다 (누락·오류 시 레거시 대체 금지).
                _official = OfficialCatalogRuntimeLoader.LoadRequired(OfficialCatalogDirectory);
                foreach (string tbl in new[] { SchemaTableNames.CardDef, SchemaTableNames.AllyMonsterDef, SchemaTableNames.EnemyDef, SchemaTableNames.RelicDef, SchemaTableNames.EventDef, SchemaTableNames.NodeBuffDef })
                {
                    foreach (var row in _official.Raw.Schema.RowsOf(tbl))
                    {
                        string display = row.Str("displayName");
                        if (!string.IsNullOrEmpty(display))
                            _names[row.Str("id")] = display;
                    }
                }
                _data = BattleScreenView.LoadData();
                foreach (var row in _data.Rows("Cards_Master")) if (!_names.ContainsKey(row.Str("ID"))) _names[row.Str("ID")] = row.Str("카드명");
                foreach (var row in _data.Rows("Cards_Text")) if (!_names.ContainsKey(row.Str("Card_ID"))) _names[row.Str("Card_ID")] = row.Str("Name_KO");
                foreach (var row in _data.Rows("Curse_Cards")) if (!_names.ContainsKey(row.Str("Curse_ID"))) _names[row.Str("Curse_ID")] = row.Str("Name_KO");
                foreach (var row in _data.Rows("Relics_MVP")) if (!_names.ContainsKey(row.Str("Relic_ID"))) _names[row.Str("Relic_ID")] = row.Str("Name_KO");
                foreach (var row in _data.Rows("Consumables")) if (!_names.ContainsKey(row.Str("CON_ID"))) _names[row.Str("CON_ID")] = row.Str("Name_KO");
                foreach (var row in _data.Rows("Cards_Text")) _texts[row.Str("Card_ID")] = row.Str("Text_KO");
                foreach (var row in _data.Rows("Relics_MVP")) _texts[row.Str("Relic_ID")] = row.Str("Text_KO");
                foreach (var row in _data.Rows("Consumables")) _texts[row.Str("CON_ID")] = row.Str("Text_KO");
                _loaded = GameDataLoader.Load(_data);
                string directory = SaveDirectory ?? EditorQaSaveDirectory(Environment.GetCommandLineArgs())
                    ?? System.IO.Path.Combine(Application.persistentDataPath, "SaveData");
                _store = new SaveFileStore(directory);
                _store.CleanupTemporaryFiles();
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
                    ? current.Id + " " + current.KindLabel + ": 노드를 눌러 " + current.KindLabel + (current.Kind == NodeKind.Event || current.Kind == NodeKind.Rest
                        || current.Kind == NodeKind.Shop || current.Kind == NodeKind.Sanctuary ? " 화면을 엽니다." : "에 들어갑니다.")
                    : current.Id + " " + current.KindLabel + ": 이 노드의 화면은 아직 없습니다.";
            }
            RenderConsumables();
        }

        // ---- 소모품 칸 (`37` §2.10, D-62): 맵에서만 쓰고 최대 3칸 ----

        void RenderConsumables()
        {
            for (int i = _conRoot.childCount - 1; i >= 0; i--)
            {
                var previousBar = _conRoot.GetChild(i).gameObject;
                previousBar.SetActive(false);
                Destroy(previousBar);
            }
            var con = ConsumableScreen.Capture(_map.Run, _loaded);
            if (_conSelected >= con.Slots.Length) _conSelected = -1;
            var bar = Box(_conRoot, new Color(0.08f, 0.08f, 0.1f, 1f), 1900f, 92f);
            Place(bar, 0f, -482f);
            bar.GetComponent<Image>().raycastTarget = false;
            var head = Label(bar, "소모품 " + con.Count + "/" + ConsumableSnapshot.Limit, 22);
            head.rectTransform.anchorMin = head.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            head.rectTransform.sizeDelta = new Vector2(200f, 60f);
            head.rectTransform.anchoredPosition = new Vector2(-800f, 0f);
            for (int i = 0; i < ConsumableSnapshot.Limit; i++)
            {
                bool filled = i < con.Slots.Length;
                var slotBox = Box(bar, !filled ? new Color(0.12f, 0.12f, 0.15f, 1f)
                    : i == _conSelected ? new Color(0.6f, 0.45f, 0.12f, 1f) : new Color(0.22f, 0.24f, 0.3f, 1f), 219f, 64f);
                Place(slotBox, -593f + i * 235f, 0f);
                slotBox.name = "ConsumableSlot" + i;
                Label(slotBox, filled ? NameOf(con.Slots[i].Id) : "빈 칸", 22);
                var button = slotBox.gameObject.AddComponent<Button>();
                button.targetGraphic = slotBox.GetComponent<Image>();
                button.interactable = filled;
                int index = i;
                button.onClick.AddListener(() => { if (!InputBlocked()) { _conSelected = index; RenderConsumables(); } });
            }
            var selected = _conSelected >= 0 ? con.Slots[_conSelected] : null;
            var use = Box(bar, selected != null && selected.Usable ? new Color(0.22f, 0.4f, 0.28f, 1f) : new Color(0.12f, 0.12f, 0.15f, 1f), 150f, 64f);
            Place(use, 78f, 0f);
            use.name = "UseConsumable";
            Label(use, "사용", 24);
            var useButton = use.gameObject.AddComponent<Button>();
            useButton.targetGraphic = use.GetComponent<Image>();
            useButton.interactable = selected != null && selected.Usable;
            useButton.onClick.AddListener(UseSelectedConsumable);
            string info = "전투 중에는 쓸 수 없고 맵에서만 씁니다. 최대 " + ConsumableSnapshot.Limit + "칸.";
            if (selected != null)
            {
                _texts.TryGetValue(selected.Id, out var text);
                info = NameOf(selected.Id) + ": " + text + "\n"
                    + (selected.Usable ? "사용 가능 (맵)" : "사용 불가") + (selected.Note.Length > 0 ? " — " + selected.Note : "");
            }
            var infoBox = Box(bar, new Color(0f, 0f, 0f, 0f), 760f, 80f);
            Place(infoBox, 552f, 0f);
            infoBox.name = "ConsumableInfo";
            infoBox.GetComponent<Image>().raycastTarget = false;
            var infoLabel = Label(infoBox, info, 19);
            infoLabel.resizeTextForBestFit = true;
            infoLabel.resizeTextMinSize = 16;
            infoLabel.resizeTextMaxSize = 19;
        }

        void UseSelectedConsumable()
        {
            if (InputBlocked() || _conSelected < 0) return;
            var con = ConsumableScreen.Capture(_map.Run, _loaded);
            if (_conSelected >= con.Slots.Length || !con.Slots[_conSelected].Usable) return;
            var slot = con.Slots[_conSelected];
            var owner = _gate.Owner;
            if (!slot.NeedsTarget)
            {
                CommitConsumable(owner, slot.Slot, null);
                return;
            }
            var rows = _map.Run.Deck.Select(c => new CardPickRow
            {
                InstanceId = c.InstanceId,
                Label = NameOf(c.CardId),
                Enabled = slot.TargetInstanceIds.Contains(c.InstanceId),
                Note = slot.TargetInstanceIds.Contains(c.InstanceId) ? "" : "저주만 고를 수 있습니다."
            }).OrderBy(r => r.Enabled ? 0 : 1);
            _mapPick = CardPickView.Open("제거할 저주 카드를 고르세요.", "제거", rows,
                id => { var card = _map.Run.Deck.FirstOrDefault(c => c.InstanceId == id); return card == null ? "" : CardLine(card.CardId); },
                id =>
                {
                    if (_mapPick == null) return;
                    CloseMapPick();
                    CommitConsumable(owner, slot.Slot, id);
                },
                CloseMapPick);
        }

        void CloseMapPick()
        {
            if (_mapPick != null) _mapPick.Close();
            _mapPick = null;
        }

        void CommitConsumable(UiInputOwner owner, int slot, int? target)
        {
            Command(owner, UiInputState.Saving, () => Attempt(() =>
            {
                _checkpoint = _store.LoadRun();
                bool ok = _store.UseConsumableAndPersist(_checkpoint, _loaded, slot, target);
                _conSelected = -1;
                if (!ok)
                {
                    RenderConsumables();
                    _hint.text = "소모품을 사용하지 못했습니다. 사용 조건을 확인해 주세요.";
                    return;
                }
                Resume(_checkpoint = _store.LoadRun());
            }));
        }

        string CardLine(string id)
        {
            var def = _loaded.Cards.Get(id);
            _texts.TryGetValue(id, out var text);
            if (def == null) return NameOf(id);
            string type = def.Type == CardType.Monster ? "몬스터" : def.Type == CardType.Skill ? "스킬" : def.Type == CardType.Action ? "행동" : "저주";
            string stats = def.Type == CardType.Monster ? " · Lv" + def.Level + " HP " + def.Hp + " ATK " + def.Atk + " DEF " + def.Def : "";
            return NameOf(id) + "  [" + type + " · 비용 " + def.Cost + stats + "]" + (string.IsNullOrEmpty(text) ? "" : "\n" + text);
        }

        // ---- 상점 (`37` §2.8, D-62) ----

        void OpenShop()
        {
            _pauseButton.gameObject.SetActive(false);
            _mapRoot.gameObject.SetActive(false);
            _resultRoot.gameObject.SetActive(false);
            var owner = TakeScreen("Shop");
            _nodeGo = new GameObject("ShopScreen");
            var view = _nodeGo.AddComponent<ShopScreenView>();
            view.NodeId = _map.Run.CurrentNodeId;
            view.NameOf = NameOf;
            view.Capture = () => ShopScreenSession.Capture(_map.Run, _loaded);
            view.Describe = offer => offer.Kind == ShopItemKind.Card ? CardLine(offer.Id).Substring(NameOf(offer.Id).Length).Trim()
                : _texts.TryGetValue(offer.Id, out var text) ? text : "";
            view.CardLine = CardLine;
            view.OnBuy = slot => ShopCommit(owner, view, () => _store.BuyShopItemAndPersist(_checkpoint, _loaded, slot), "구매할 수 없습니다.");
            view.OnRefresh = () => ShopCommit(owner, view, () => _store.RefreshShopAndPersist(_checkpoint, _loaded), "새로고침할 수 없습니다.");
            view.OnRemove = id => ShopCommit(owner, view, () =>
            {
                bool ok = _store.RemoveShopCardAndPersist(_checkpoint, _loaded, id);
                view.ClosePick();
                return ok;
            }, "카드를 제거할 수 없습니다.");
            view.OnLeave = () =>
            {
                if (_nodeGo != view.gameObject || InputBlocked()) return;
                Command(owner, UiInputState.RoomProcessing, () => Attempt(() =>
                {
                    _checkpoint = _store.LoadRun();
                    if (!_store.LeaveShopAndPersist(_checkpoint)) throw new InvalidOperationException("상점 노드 완료를 저장하지 못했습니다.");
                    Attempt(LoadAfterNode);
                }));
            };
        }

        /// <summary>상점의 변경 하나를 Core 규칙과 원자 저장으로 확정하고 화면을 다시 그린다. 규칙상 안 되면 저장하지 않고 이유만 보인다.</summary>
        void ShopCommit(UiInputOwner owner, ShopScreenView view, Func<bool> commit, string failure)
        {
            if (_nodeGo != view.gameObject || InputBlocked()) return;
            Command(owner, UiInputState.RoomProcessing, () => Attempt(() =>
            {
                _checkpoint = _store.LoadRun();
                bool ok = commit();
                if (ok)
                {
                    _checkpoint = _store.LoadRun();
                    var restored = RunSave.Restore(_checkpoint);
                    if (_official != null) restored.AttachOfficialCatalog(_official);
                    _map = new RunMapSession(restored, _loaded);
                }
                view.Notice = ok ? "" : failure;
                view.Refresh();
            }));
        }

        // ---- 융합 성소 (`37` §2.11, D-62) ----

        void OpenShrine()
        {
            var run = _map.Run;
            _shrineText.text = "두 영혼을 하나로 묶는 제단이다. 축복을 받으면 다음 전투에서 한 번, 충전 없이 융합할 수 있다.\n\n"
                + "[축복을 받는다]를 선택해야 무료 융합 1회를 저장하고 이 노드를 완료한다. [나중에]는 화면만 닫으며, 노드는 미완료라 다시 방문할 수 있다.\n"
                + "효과: 무료 융합 1회 (융합 충전은 쓰지 않고, Crystal 비용은 그대로)\n"
                + "현재 융합 충전 " + run.FusionCharge + "/" + FusionSystem.MaxCharge + "\n\n"
                + "전투 중 손패의 같은 레벨 몬스터 카드 2장을 골라 [융합]을 누르면 더 강한 몬스터 카드 1장이 됩니다.";
            _shrineRoot.gameObject.SetActive(true);
        }

        void CloseShrine()
        {
            _pauseFrame = Time.frameCount;
            _shrineRoot.gameObject.SetActive(false);
        }

        void AcceptShrine()
        {
            if (!_shrineRoot.gameObject.activeSelf || _errorRoot.gameObject.activeSelf) return;
            Command(_gate.Owner, UiInputState.RoomProcessing, () => Attempt(() =>
            {
                _checkpoint = _store.LoadRun();
                if (!_store.VisitFusionSanctuaryAndPersist(_checkpoint))
                    throw new InvalidOperationException("융합 성소 방문을 저장하지 못했습니다.");
                _shrineRoot.gameObject.SetActive(false);
                Attempt(LoadAfterNode);
            }));
        }

        void ClickNode(UiInputOwner owner, MapNodeView node)
        {
            if (!_mapRoot.gameObject.activeInHierarchy || InputBlocked() || !node.Enterable || !_map.CanEnter(node.Floor, node.Node)) return;
            Command(owner, UiInputState.Transitioning, () => Attempt(() =>
            {
                switch (node.Kind)
                {
                    case NodeKind.Event:
                        string id = EventFlow.Enter(_map.Run, _loaded);
                        WriteCheckpoint(RunSave.CaptureEventPending(_map.Run, new EventPendingDTO
                        {
                            NodeId = node.Id, EventId = id, Phase = EventScreenPhase.Choosing
                        }));
                        OpenEvent(_checkpoint.Reward.Event);
                        break;
                    case NodeKind.Rest:
                        OpenRest(null);
                        break;
                    case NodeKind.Shop:
                        // 입장을 원자 저장한 뒤 진열을 보인다. 이미 입장했으면 저장된 같은 진열을 다시 연다.
                        _checkpoint = _store.LoadRun();
                        if (RunSave.Restore(_checkpoint).Shop == null)
                        {
                            if (!_store.EnterShopAndPersist(_checkpoint, _loaded))
                                throw new InvalidOperationException("상점 노드 진입을 저장하지 못했습니다.");
                            _checkpoint = _store.LoadRun();
                        }
                        var shopRestored = RunSave.Restore(_checkpoint);
                        if (_official != null) shopRestored.AttachOfficialCatalog(_official);
                        _map = new RunMapSession(shopRestored, _loaded);
                        OpenShop();
                        break;
                    case NodeKind.Sanctuary:
                        OpenShrine();
                        break;
                    default:
                        WriteCheckpoint(RunSave.Capture(_map.Run, RunSavePhase.BattleEntry));
                        ShowBattle(_map.EnterBattle());
                        break;
                }
            }));
        }

        void OpenEvent(EventPendingDTO pending)
        {
            _pauseButton.gameObject.SetActive(false);
            _mapRoot.gameObject.SetActive(false);
            var session = EventScreenSession.RestorePending(_map.Run, _loaded, pending, nameOf: NameOf);
            var owner = TakeScreen("Event");
            _nodeGo = new GameObject("EventScreen");
            var view = _nodeGo.AddComponent<EventScreenView>();
            view.Attach(session, NameOf);
            view.HandleInput = (name, action) => Command(owner, UiInputState.RoomProcessing, () =>
            {
                if (_nodeGo != view.gameObject || _errorRoot.gameObject.activeSelf) return;
                if (name == "Continue")
                {
                    Attempt(() =>
                    {
                        if (!_store.ContinueEventAndPersist(_checkpoint))
                            throw new InvalidOperationException("이벤트 노드 완료를 저장하지 못했습니다.");
                        Attempt(LoadAfterNode);
                    });
                    return;
                }

                action();
                Attempt(() =>
                {
                    var run = _map.Run;
                    if (run.Outcome == RunOutcome.InProgress)
                        WriteCheckpoint(RunSave.CaptureEventPending(run, session.CapturePending()));
                    else
                    {
                        WriteCheckpoint(RunSave.CaptureSettlement(run, Settlement(run)));
                        CloseNodeScreen();
                        Attempt(() => Resume(_checkpoint));
                    }
                });
            });
        }

        void OpenRest(RestPendingDTO pending)
        {
            _pauseButton.gameObject.SetActive(false);
            _mapRoot.gameObject.SetActive(false);
            var session = pending == null ? new RestScreenSession(_map.Run, _loaded, nameOf: NameOf)
                : RestScreenSession.RestorePending(_map.Run, _loaded, pending, nameOf: NameOf);
            var owner = TakeScreen("Rest");
            _nodeGo = new GameObject("RestScreen");
            var view = _nodeGo.AddComponent<RestScreenView>();
            view.Attach(session, NameOf);
            view.HandleInput = (name, action) => Command(owner, UiInputState.RoomProcessing, () =>
            {
                if (_nodeGo != view.gameObject || _errorRoot.gameObject.activeSelf) return;
                if (name == "Continue")
                {
                    if (session.Result == null) action();
                    if (session.Result == null) return;
                    Attempt(() =>
                    {
                        if (_checkpoint.Phase != RunSavePhase.RestPending)
                            WriteCheckpoint(RunSave.CaptureRest(_map.Run, session.Result));
                        if (!_store.ContinueRestAndPersist(_checkpoint))
                            throw new InvalidOperationException("휴식 노드 완료를 저장하지 못했습니다.");
                        Attempt(LoadAfterNode);
                    });
                    return;
                }

                action();
                if (session.Result != null)
                    Attempt(() => WriteCheckpoint(RunSave.CaptureRest(_map.Run, session.Result)));
            });
        }

        void LoadAfterNode()
        {
            _checkpoint = _store.LoadRun();
            CloseNodeScreen();
            Resume(_checkpoint);
        }

        void ShowBattle(BattleScreenSession session)
        {
            _pauseButton.gameObject.SetActive(true);
            _mapRoot.gameObject.SetActive(false);
            _battleGo = new GameObject("BattleScreen");
            var view = _battleGo.AddComponent<BattleScreenView>();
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
            // IMP-006 FIX-006-01/02: 비상 중단은 저장 덮어쓰기·튜토리얼 메타 정합·자동 복구를 하지 않는다.
            if (!BattleOutcomePersistence.ShouldOverwriteBattleEntryCheckpoint(result.Battle))
            {
                _pauseButton.gameObject.SetActive(false);
                return;
            }

            if (_checkpoint.Phase == RunSavePhase.BattleEntry)
            {
                var save = result.Battle == BattleOutcome.Victory
                    ? _map.CaptureBattleReward()
                    : RunSave.CaptureSettlement(_map.Run, Settlement(_map.Run));
                WriteCheckpoint(save);
                _pauseButton.gameObject.SetActive(false);
            }

            if (BattleOutcomePersistence.ShouldReconcileTutorialAfterBattle(result.Battle)
                && !_store.ReconcileTutorialCompletion(_checkpoint))
                throw new InvalidOperationException("안내 전투 완료를 저장하지 못했습니다.");
        }

        void OnBattleDone()
        {
            if (_battleGo == null) return;
            Attempt(() =>
            {
                var result = _map.Result();
                // FIX-006-01: EmergencyStopped에서 Resume(BattleEntry)→EnterBattle 자동 복귀를 제거한다.
                // 전투 화면의 "비상 중단" 표시와 입력 차단을 유지한다 (신규 복구 UX 없음).
                if (result.Battle == BattleOutcome.EmergencyStopped)
                {
                    SaveBattleOutcome();
                    return;
                }

                SaveBattleOutcome();
                CloseBattle();
                if (result.Battle == BattleOutcome.Victory) ShowResult(result);
                else if (BattleOutcomePersistence.ShouldAutoResumeAfterBattle(result.Battle))
                    Attempt(() => Resume(_checkpoint));
            });
        }

        SettlementPendingDTO Settlement(RunState run)
        {
            // 5층 런의 정산은 Core 고정 정산을 그대로 쓴다. 2층 런은 기존 Meta_Currency 방식을 유지한다.
            if (!run.Stage1Build) return _store.CreateSettlement(run);
            var settlement = new SettlementPendingDTO
            {
                RunId = run.RunId, Outcome = run.Outcome,
                ReachedFloor = run.Floor, ReachedStageIndex = run.StageIndex
            };
            for (int floor = 1; floor <= run.Floor; floor++)
            {
                if (!run.VisitedNodeIds.Contains(RunState.NodeId(floor, 9))) continue;
                var row = _data.Rows("Meta_Currency").Single(r => r.Str("Condition") == "ClearFloor" + floor);
                settlement.ClearedFloors.Add(floor);
                settlement.MetaSoul += row.Int("META_SOUL");
                settlement.MetaSigil += row.Int("META_SIGIL");
            }
            return settlement;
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
                var b = ChoiceButton(NameOf(_result.CardChoices[i]) + "\n" + _result.CardChoices[i], new Vector2(-340f + i * 340f, -20f), picked);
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
                var run = RunSave.Restore(_checkpoint);
                var reward = RunSave.RestoreReward(_checkpoint.Reward);
                WriteCheckpoint(RunSave.CaptureRewardPending(run, reward, card ?? -1, relic ?? -1));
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
                var run = RunSave.Restore(_checkpoint);
                RunFlow.CompleteNode(run);
                var settlement = run.Outcome == RunOutcome.Victory ? Settlement(run) : null;
                if (!_store.ConfirmRewardAndPersist(_checkpoint, _pickCard, _pickRelic, settlement))
                    throw new InvalidOperationException("보상 확정을 저장하지 못했습니다.");
                Attempt(() => Resume(_checkpoint = _store.LoadRun()));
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
            var meta = _store.LoadMeta();
            var receipt = meta.LastSettlement;
            if (receipt != null && _map != null && receipt.RunId == _map.Run.RunId)
            {
                _resultText.text += "\n획득 메타 재화: 영혼 +" + receipt.MetaSoul + " · 인장 +" + receipt.MetaSigil;
                if (receipt.NewAchievements.Count > 0)
                {
                    var names = new MetaGrowthScreenSession(_store).Achievements()
                        .Where(row => receipt.NewAchievements.Contains(row.AchievementId)).Select(row => row.Name);
                    _resultText.text += "\n새 업적: " + string.Join(", ", names);
                }
                _resultText.text += "\n현재 보유: 영혼 " + meta.MetaSoul + " · 인장 " + meta.MetaSigil;
                _resultText.text += "\n누적 희생 " + meta.Stats.TotalSacrifice + "/50 · 융합 " + meta.Stats.TotalFusion + "/30 · 처형 " + meta.Stats.TotalExecuteKill + "/100";
                var achievementRows = new MetaGrowthScreenSession(_store).Achievements();
                _resultText.text += "\n업적 달성 " + achievementRows.Count(row => row.Achieved) + "/" + achievementRows.Count;
                _resultText.text += " · 층 클리어 " + string.Join(" ", meta.Stats.FloorClearCount.Select((count, index) => "F" + (index + 1) + " " + (count > 0 ? 1 : 0) + "/1"));
            }
            _result = null;
            RenderChoices();
            _restart.gameObject.SetActive(true);
        }

        string NameOf(string id)
        {
            string name;
            return _names.TryGetValue(id, out name) && name.Length > 0 ? name : id;
        }

        void OnRestart()
        {
            if (!_resultRoot.gameObject.activeSelf) return;
            // 정산 저장이 끝난 뒤에만 이 화면이 열리므로 [타이틀로] 조건을 만족한다 (RD-20 §12.1 상태 14).
            Command(_gate.Owner, UiInputState.Transitioning, () => Attempt(() =>
            {
                _store.DeleteSettledRun();
                ShowTitle();
            }), UiInputRequest.LeaveScreen, conditionMet: true);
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
            _conRoot = Stretch(_mapRoot, "Consumables");

            _resultRoot = Stretch(_canvasGo.transform, "ResultRoot");
            var panel = Box(_resultRoot, new Color(0f, 0f, 0f, 0.9f), 1100f, 720f);
            Place(panel, 0f, 0f);
            _resultText = Label(panel, "", 30);
            _resultText.rectTransform.offsetMin = new Vector2(20f, 380f);
            _choicesRoot = Stretch(panel, "Choices");
            _confirm = ActionButton(panel, "확정", new Vector2(0f, -290f), OnConfirm);
            _confirm.GetComponent<RectTransform>().sizeDelta = new Vector2(420f, 64f);
            _confirmLabel = _confirm.GetComponentInChildren<Text>();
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
            ActionButton(_title, "메타 성장", new Vector2(0f, 30f), OpenMetaGrowth).name = "OpenMetaGrowth";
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

            _metaRoot = Stretch(_canvasGo.transform, "MetaGrowthRoot");
            var metaBackdrop = _metaRoot.gameObject.AddComponent<Image>();
            metaBackdrop.color = new Color(0.035f, 0.04f, 0.055f, 0.98f);
            var metaPanel = Box(_metaRoot, new Color(0.08f, 0.09f, 0.12f, 1f), 1840f, 980f);
            Place(metaPanel, 0f, 0f);
            Label(metaPanel, "메타 성장", 38).rectTransform.anchoredPosition = new Vector2(0f, 438f);
            _metaBalance = Label(metaPanel, "", 25);
            _metaBalance.rectTransform.anchoredPosition = new Vector2(0f, 385f);
            ActionButton(metaPanel, "언락", new Vector2(-100f, 330f), () => SelectMetaTab(false)).name = "MetaUnlockTab";
            ActionButton(metaPanel, "업적", new Vector2(100f, 330f), () => SelectMetaTab(true)).name = "MetaAchievementTab";
            _metaContent = Stretch(metaPanel, "MetaContent");
            _metaNotice = Label(metaPanel, "", 20);
            _metaNotice.rectTransform.anchoredPosition = new Vector2(0f, 285f);
            ActionButton(metaPanel, "뒤로", new Vector2(760f, -455f), CloseMetaGrowth).name = "MetaBack";
            _metaRoot.gameObject.SetActive(false);

            _metaConfirmRoot = Stretch(_canvasGo.transform, "MetaConfirmRoot");
            var metaConfirmPanel = Box(_metaConfirmRoot, new Color(0.08f, 0.09f, 0.12f, 1f), 800f, 360f);
            Place(metaConfirmPanel, 0f, 0f);
            _metaConfirmText = Label(metaConfirmPanel, "", 28);
            _metaConfirmText.rectTransform.anchoredPosition = new Vector2(0f, 55f);
            ActionButton(metaConfirmPanel, "언락 확인", new Vector2(-170f, -100f), ConfirmMetaPurchase).name = "ConfirmMetaPurchase";
            ActionButton(metaConfirmPanel, "취소", new Vector2(170f, -100f), () => _metaConfirmRoot.gameObject.SetActive(false)).name = "CancelMetaPurchase";
            _metaConfirmRoot.gameObject.SetActive(false);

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
            ActionButton(pause, "런 포기", new Vector2(0f, -90f), OpenForfeit).name = "OpenForfeit";
            ActionButton(pause, "타이틀로", new Vector2(0f, -180f), ReturnToTitle).name = "PauseToTitle";

            var shrine = BuildMenu("Shrine", 72, "융합 성소", out _shrineRoot);
            _shrineText = Label(shrine, "", 24);
            _shrineText.rectTransform.anchoredPosition = new Vector2(0f, 10f);
            ActionButton(shrine, "축복을 받는다", new Vector2(-170f, -210f), AcceptShrine).name = "AcceptShrine";
            ActionButton(shrine, "나중에", new Vector2(170f, -210f), CloseShrine).name = "CloseShrine";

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
            Label(credits, "다크 레기온 개발팀\n게임 엔진: Unity\n현재 UI 글꼴: 시스템 글꼴", 26);
            ActionButton(credits, "뒤로", new Vector2(0f, -180f), CloseCredits);

            var forfeit = BuildMenu("Forfeit", 71, "런을 포기할까요?", out _forfeitRoot);
            Label(forfeit, "현재 런은 패배로 정산됩니다.", 25);
            ActionButton(forfeit, "런 포기", new Vector2(-120f, -150f), ConfirmForfeit).name = "ConfirmForfeit";
            ActionButton(forfeit, "취소", new Vector2(120f, -150f), CancelForfeit).name = "CancelForfeit";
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

        Text Label(RectTransform parent, string text, int size)
        {
            var go = new GameObject("Label", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(6f, 6f);
            rt.offsetMax = new Vector2(-6f, -6f);
            var label = go.AddComponent<Text>();
            label.font = _font;
            label.fontSize = size;
            label.color = Color.white;
            label.alignment = TextAnchor.MiddleCenter;
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            label.raycastTarget = false;
            label.text = text;
            return label;
        }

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
