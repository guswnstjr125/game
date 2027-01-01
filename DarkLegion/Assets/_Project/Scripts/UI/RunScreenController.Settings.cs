using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace DarkLegion.UI
{
    /// <summary>설정(POP-03-S), 게임 안내(OVL-04), 짧은 상세의 겹침 창 (IMP-051). 런 명령을 만들지 않는다.</summary>
    public sealed partial class RunScreenController
    {
        /// <summary>실제 화면. 시험은 Start 전에 바꾼다.</summary>
        public IAppDisplay AppDisplay { get; set; }

        AppSettingsStore _settings;
        SettingsEditor _editor;
        RectTransform _settingsRoot;
        RectTransform _guideListRoot;
        RectTransform _guideRoot;
        RectTransform _offerRoot;
        RectTransform _tipRoot;
        HoverTip _tipOwner;
        bool _settingsFailureShown;
        bool _offerGuide;
        string _guideId;
        string _quietKey;
        string _readingGuide;

        public string ShownGuide => Shown(_guideRoot) ? _guideId : null;
        /// <summary>안내가 떠 있으면 아래 화면은 조회만 받는다. 고르기와 확인 창도 열지 않는다 (DC-CLS-06 입력).</summary>
        internal bool GuideOpen => Shown(_guideRoot);

        void OpenSettingsFile(string directory)
        {
            _settings = new AppSettingsStore(directory, Files);
            _editor = new SettingsEditor(_settings, AppDisplay ?? new UnityAppDisplay());
            // 창 크기를 실행 인자로 정했으면 저장된 화면 값으로 덮지 않는다.
            _editor.ApplySaved(!Environment.GetCommandLineArgs().Contains("-screen-width"));
            UiPalette.Mode = _settings.Current.ColorMode;
        }

        void ReportSettingsFailure()
        {
            if (!_settings.LastSaveFailed || _settingsFailureShown) return;
            _settingsFailureShown = true;
            ShowBanner("설정을 저장하지 못했습니다. 이번 실행 동안만 유지됩니다.");
        }

        // ===== 설정 =====

        internal void OpenSettings()
        {
            if (_settings == null || Busy || Error != null || Shown(_settingsRoot)) return;
            _editor.Discard();
            _settingsRoot.gameObject.SetActive(true);
            DrawSettings("Setting_Resolution");
        }

        void DrawSettings(string focus)
        {
            UiKit.Clear(_settingsRoot);
            var panel = Dialog(_settingsRoot, 1100f, 820f, "설정");
            var saved = _settings.Current;
            float y = 270f;
            void Row(string name, string label, string value, Action<int> step)
            {
                UiKit.Text(panel, name + "Label", label, 28, -330f, y, 340f, 60f, TextAlignmentOptions.MidlineLeft);
                if (step == null)
                {
                    UiKit.Text(panel, name, value, 28, 170f, y, 600f, 60f);
                    y -= 84f;
                    return;
                }
                void Change(int by) { step(by); ReportSettingsFailure(); DrawSettings(name); }
                UiKit.Button(panel, name + "Prev", "<", -110f, y, 64f, 60f, () => Change(-1), 30);
                // 값 위의 Enter는 적용, 클릭은 다음 값이다 (POP-03-S 키보드 표).
                UiKit.Button(panel, name, value, 170f, y, 460f, 60f, () => Change(1), 28, ApplySettings);
                UiKit.Button(panel, name + "Next", ">", 450f, y, 64f, 60f, () => Change(1), 30);
                y -= 84f;
            }
            Row("Setting_Resolution", "해상도", _editor.Width + " × " + _editor.Height, _editor.StepResolution);
            Row("Setting_Mode", "화면 모드", ModeText(_editor.Mode), _editor.StepMode);
            Row("Setting_Ratio", "화면 비율", "16:9 고정", null);
            Row("Setting_VSync", "수직 동기화", saved.VSync ? "켬" : "끔", _ => _editor.SetVSync(!saved.VSync));
            Row("Setting_Color", "색약 모드", ColorText(saved.ColorMode), step => { _editor.StepColorMode(step); Recolor(); });
            Row("Setting_Guide", "게임 안내", saved.TutorialEnabled ? "켬" : "끔", _ => _editor.SetGuide(!saved.TutorialEnabled));
            UiKit.Button(panel, "SettingsGuides", "안내 다시 보기", 170f, y + 6f, 460f, 56f, OpenGuideList, 26);
            UiKit.Button(panel, "SettingsDefaults", "기본값", -330f, -345f, 300f, 64f, () => { _editor.ResetToDefaults(); Recolor(); ReportSettingsFailure(); DrawSettings("SettingsDefaults"); });
            UiKit.Button(panel, "SettingsClose", "닫기", 0f, -345f, 300f, 64f, CloseSettings);
            var apply = UiKit.Button(panel, "SettingsApply", "적용", 330f, -345f, 300f, 64f, ApplySettings);
            apply.interactable = _editor.ScreenChanged;
            UiKit.Contain(_settingsRoot);
            foreach (var row in Rows())
            {
                var navigation = row.navigation;
                navigation.selectOnLeft = navigation.selectOnRight = null;
                row.navigation = navigation;
            }
            UiKit.Focus(_settingsRoot.GetComponentsInChildren<Button>().FirstOrDefault(b => b.name == focus && b.IsInteractable())
                ?? _settingsRoot.GetComponentsInChildren<Button>().First(b => b.name == "SettingsClose"));
        }

        IEnumerable<Button> Rows() => _settingsRoot.GetComponentsInChildren<Button>()
            .Where(b => b.name.StartsWith("Setting_", StringComparison.Ordinal) && !b.name.EndsWith("Prev", StringComparison.Ordinal) && !b.name.EndsWith("Next", StringComparison.Ordinal));

        static string ModeText(AppScreenMode mode) =>
            mode == AppScreenMode.FullScreen ? "전체 화면" : mode == AppScreenMode.Window ? "창" : "테두리 없는 전체 화면";

        static string ColorText(AppColorMode mode) =>
            mode == AppColorMode.RedGreen ? "적록 보정" : mode == AppColorMode.BlueYellow ? "청황 보정" : "끔";

        /// <summary>색이 바뀌면 뒤의 화면도 새 색으로 다시 그린다.</summary>
        void Recolor()
        {
            UiPalette.Mode = _settings.Current.ColorMode;
            Redraw();
            if (Shown(_pauseRoot)) BuildPause();
        }

        void ApplySettings()
        {
            if (!_editor.ApplyScreen(Time.unscaledTimeAsDouble)) return;
            Confirm("이 화면을 유지할까요?", KeepText(), "유지", () => { _editor.Keep(); ReportSettingsFailure(); DrawSettings("Setting_Resolution"); },
                () => { _editor.Revert(); DrawSettings("Setting_Resolution"); }, "되돌리기");
        }

        string KeepText() => _editor.SecondsLeft(Time.unscaledTimeAsDouble) + "초 안에 고르지 않으면 이전 화면으로 되돌립니다.";

        /// <summary>화면 변경 확인의 남은 시간. 지나면 이전 값으로 되돌린다.</summary>
        void TickSettings()
        {
            if (_editor == null || !_editor.WaitingConfirmation) return;
            if (_editor.SecondsLeft(Time.unscaledTimeAsDouble) > 0 && Shown(_confirmRoot))
            {
                var label = _confirmRoot.GetComponentsInChildren<TMP_Text>().FirstOrDefault(t => t.name == "ConfirmText");
                if (label != null) label.text = KeepText();
                return;
            }
            CloseConfirm();
        }

        void CloseSettings()
        {
            if (!Shown(_settingsRoot)) return;
            _editor.Discard();
            _settingsRoot.gameObject.SetActive(false);
            FocusTopLayer();
        }

        void ReadSettingsKeys(Keyboard keys)
        {
            int step = (keys.rightArrowKey.wasPressedThisFrame ? 1 : 0) - (keys.leftArrowKey.wasPressedThisFrame ? 1 : 0);
            var current = EventSystem.current == null ? null : EventSystem.current.currentSelectedGameObject;
            if (step != 0 && current != null && Rows().Any(r => r.gameObject == current))
            {
                string name = current.name + (step > 0 ? "Next" : "Prev");
                _settingsRoot.GetComponentsInChildren<Button>().First(b => b.name == name).onClick.Invoke();
                return;
            }
            ReadModalKeys(_settingsRoot);
        }

        // ===== 안내 목록 =====

        internal void OpenGuideList()
        {
            if (_settings == null || Busy || Error != null) return;
            _readingGuide = GuideFlow.Ids[0];
            _guideListRoot.gameObject.SetActive(true);
            DrawGuideList("Guide_" + _readingGuide);
        }

        void DrawGuideList(string focus)
        {
            UiKit.Clear(_guideListRoot);
            var panel = Dialog(_guideListRoot, 1700f, 960f, "게임 안내");
            for (int i = 0; i < GuideFlow.Ids.Count; i++)
            {
                string id = GuideFlow.Ids[i];
                UiKit.Button(panel, "Guide_" + id, (_settings.Current.TutorialSeen.Contains(id) ? "✓ " : "") + _display.OfficialText(GuideFlow.TitleKey(id)),
                    -650f + i / 10 * 330f, 345f - i % 10 * 70f, 316f, 60f, () => { _readingGuide = id; DrawGuideList("Guide_" + id); }, 24);
            }
            UiKit.Text(panel, "GuideReadTitle", _display.OfficialText(GuideFlow.TitleKey(_readingGuide)), 34, 420f, 300f, 760f, 60f);
            UiKit.Text(panel, "GuideReadBody", _display.OfficialText(GuideFlow.BodyKey(_readingGuide)), 28, 420f, 60f, 740f, 380f, TextAlignmentOptions.Top);
            UiKit.Button(panel, "GuideRestart", "처음부터 다시", -200f, -420f, 340f, 64f, () =>
            {
                _settings.Update(s => { s.TutorialSeen.Clear(); s.TutorialEnabled = true; });
                ReportSettingsFailure();
                DrawGuideList("GuideRestart");
            });
            UiKit.Button(panel, "GuideListClose", "닫기", 200f, -420f, 340f, 64f, CloseGuideList);
            UiKit.Contain(_guideListRoot);
            UiKit.Focus(_guideListRoot.GetComponentsInChildren<Button>().First(b => b.name == focus));
        }

        void CloseGuideList()
        {
            if (!Shown(_guideListRoot)) return;
            _guideListRoot.gameObject.SetActive(false);
            if (Shown(_settingsRoot)) DrawSettings("SettingsGuides");
            else FocusTopLayer();
        }

        // ===== 안내 여부 질문 =====

        internal void StartRun(string classId) => Submit(UiInputRequest.Progress, s =>
        {
            bool started = s.StartNew(classId);
            if (started) _offerGuide = true;
            return started;
        });

        void ShowOffer()
        {
            UiKit.Clear(_offerRoot);
            var panel = Dialog(_offerRoot, 800f, 340f, _display.OfficialText("ui.guide.ask"));
            var show = UiKit.Button(panel, "GuideShow", _display.OfficialText("ui.guide.show"), -180f, -80f, 320f, 68f, () => AnswerOffer(true));
            UiKit.Button(panel, "GuideSkip", _display.OfficialText("ui.guide.skip"), 180f, -80f, 320f, 68f, () => AnswerOffer(false));
            _offerRoot.gameObject.SetActive(true);
            UiKit.Contain(_offerRoot);
            UiKit.Focus(show);
        }

        void AnswerOffer(bool show)
        {
            _settings.Update(s => { s.TutorialOffered = true; s.TutorialEnabled = show; });
            _offerRoot.gameObject.SetActive(false);
            ReportSettingsFailure();
            FocusTopLayer();
        }

        // ===== 안내 말풍선 (OVL-04) =====

        /// <summary>입력을 받을 수 있는 상태일 때만 띄운다. 판정·재생 중이면 다음 프레임에 다시 본다.</summary>
        void UpdateGuide()
        {
            if (_settings == null || ModalOpen || Shown(_guideRoot) || View?.Run == null) return;
            if (_gate.Check(_gate.Owner, UiInputRequest.Progress) != UiInputResult.Accepted) return;
            if (_offerGuide)
            {
                _offerGuide = false;
                if (_settings.Current.TutorialEnabled && !_settings.Current.TutorialOffered) { ShowOffer(); return; }
            }
            if (!_settings.Current.TutorialEnabled || QuietKey() == _quietKey) return;
            string id = GuideFlow.Next(_settings.Current, View, Session.Battle);
            if (id != null) ShowGuide(id);
        }

        string QuietKey() => _shownKey + "|" + Session.Battle?.Context.Turn;

        void ShowGuide(string id)
        {
            _guideId = id;
            UiKit.Clear(_guideRoot);
            var target = _panel?.GuideTarget(id) ?? _battleView?.GuideTarget(id);
            float bubbleY = -330f;
            if (target != null)
            {
                var corners = new Vector3[4];
                target.GetWorldCorners(corners);
                Vector2 low = _guideRoot.InverseTransformPoint(corners[0]), high = _guideRoot.InverseTransformPoint(corners[2]);
                // 가리키는 대상을 말풍선이 덮지 않게 반대쪽에 둔다.
                if ((low.y + high.y) / 2f < -100f) bubbleY = 120f;
                var frame = UiKit.Box(_guideRoot, "GuideTarget", Color.clear, (low.x + high.x) / 2f, (low.y + high.y) / 2f, high.x - low.x + 16f, high.y - low.y + 16f);
                frame.GetComponent<Image>().raycastTarget = false;
                UiKit.Frame(frame, high.x - low.x + 16f, high.y - low.y + 16f, 6f, UiKit.Focused);
            }
            var panel = UiKit.Box(_guideRoot, "GuideBubble", UiKit.Card, 0f, bubbleY, 1240f, 330f);
            var group = GuideFlow.Ids.Where(i => i[0] == id[0]).ToList();
            UiKit.Text(panel, "GuideTitle", _display.OfficialText(GuideFlow.TitleKey(id)), 32, -120f, 125f, 940f, 50f, TextAlignmentOptions.MidlineLeft);
            UiKit.Text(panel, "GuideProgress", (id[0] == 'T' ? "" : "클래스 ") + (group.IndexOf(id) + 1) + "/" + group.Count, 24, 510f, 125f, 180f, 50f);
            UiKit.Text(panel, "GuideBody", _display.OfficialText(GuideFlow.BodyKey(id)), 26, 0f, 25f, 1180f, 140f, TextAlignmentOptions.TopLeft);
            UiKit.Button(panel, "GuideDisable", _display.OfficialText("ui.guide.disable_all"), -400f, -115f, 340f, 60f, () =>
            {
                _settings.Update(s => { s.TutorialSeen.Add(id); s.TutorialEnabled = false; });
                CloseGuide();
            });
            UiKit.Button(panel, "GuideClose", _display.OfficialText("ui.guide.close"), 0f, -115f, 340f, 60f, () => DismissGuide(false));
            var next = UiKit.Button(panel, "GuideNext", _display.OfficialText("ui.guide.next"), 400f, -115f, 340f, 60f, () => DismissGuide(true));
            _guideRoot.gameObject.SetActive(true);
            // 전투의 진행 입력은 막고 조회 클릭만 넘긴다.
            _shield.gameObject.SetActive(_battleView != null);
            UiKit.Contain(_guideRoot);
            UiKit.Focus(next);
        }

        /// <summary>본 것으로 기록한다. [다음]은 이어서 유효한 안내를 보이고, [닫기]는 화면이나 라운드가 바뀔 때까지 쉰다.</summary>
        void DismissGuide(bool next)
        {
            _settings.Update(s => s.TutorialSeen.Add(_guideId));
            CloseGuide();
            if (next) UpdateGuide();
            else _quietKey = QuietKey();
        }

        void CloseGuide()
        {
            if (!Shown(_guideRoot)) return;
            _guideRoot.gameObject.SetActive(false);
            if (!Shown(_pauseRoot)) _shield.gameObject.SetActive(false);
            if (_settings.LastSaveFailed) ReportSettingsFailure();
            FocusTopLayer();
        }

        // ===== 짧은 상세 =====

        internal void Tip(GameObject target, string title, string body)
        {
            if (string.IsNullOrEmpty(title) && string.IsNullOrEmpty(body)) return;
            var tip = target.AddComponent<HoverTip>();
            tip.Show = owner =>
            {
                UiKit.Clear(_tipRoot);
                _tipOwner = owner;
                // 꺼진 글자는 높이를 잴 수 없다.
                _tipRoot.gameObject.SetActive(true);
                Vector2 at = _tipRoot.InverseTransformPoint(owner.transform.position);
                float half = ((RectTransform)owner.transform).rect.height / 2f;
                const float width = 620f;
                bool named = !string.IsNullOrEmpty(title);
                var text = UiKit.Text(_tipRoot, "TipBody", body, 24, 0f, 0f, width - 40f, 170f);
                float bodyHeight = Mathf.Max(named ? 110f : 160f, text.preferredHeight + 6f);
                float height = bodyHeight + (named ? 80f : 30f);
                float y = at.y + half + height / 2f + 10f;
                if (owner.Below || y + height / 2f > 535f) y = Mathf.Max(at.y - half - height / 2f - 10f, -535f + height / 2f);
                var box = UiKit.Box(_tipRoot, "Tip", UiKit.Card, Mathf.Clamp(at.x, -955f + width / 2f, 955f - width / 2f), y, width, height);
                box.GetComponent<Image>().raycastTarget = false;
                UiKit.Frame(box, width, height, 2f, UiKit.Accent);
                if (named) UiKit.Text(box, "TipTitle", title, 28, 0f, height / 2f - 34f, width - 40f, 44f);
                text.rectTransform.SetParent(box, false);
                text.rectTransform.sizeDelta = new Vector2(width - 40f, bodyHeight);
                text.rectTransform.anchoredPosition = new Vector2(0f, named ? -25f : 0f);
            };
            tip.Hide = owner =>
            {
                if (_tipOwner != owner) return;
                _tipOwner = null;
                if (_tipRoot != null) _tipRoot.gameObject.SetActive(false);
            };
        }

        // ===== 공통 =====

        /// <summary>창이 닫히면 남은 맨 위 창이나 화면으로 초점을 돌린다.</summary>
        void FocusTopLayer()
        {
            foreach (var root in new[] { _errorRoot, _confirmRoot, _guideListRoot, _settingsRoot, _cardsRoot, _offerRoot, _guideRoot, _pauseRoot })
                if (Shown(root)) { UiKit.Focus(root.GetComponentInChildren<Button>()); return; }
            UiKit.Focus(_battleView == null ? _panel?.First : null);
        }

        void BuildSettingsLayers()
        {
            BuildCardLayers();
            _guideRoot = Layer("GuideBubbleLayer", 72, Color.clear);
            _guideRoot.GetComponent<Image>().raycastTarget = false;
            _offerRoot = Layer("GuideOffer", 73, new Color(0f, 0f, 0f, 0.6f));
            _settingsRoot = Layer("Settings", 76, new Color(0f, 0f, 0f, 0.6f));
            _guideListRoot = Layer("GuideList", 77, new Color(0f, 0f, 0f, 0.7f));
            _tipRoot = Layer("TipLayer", 80, Color.clear);
            _tipRoot.GetComponent<Image>().raycastTarget = false;
        }
    }
}
