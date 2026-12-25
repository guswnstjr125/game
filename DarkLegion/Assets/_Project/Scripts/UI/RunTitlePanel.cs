using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace DarkLegion.UI
{
    /// <summary>SCR-01 타이틀, SCR-02 클래스 선택, 크레딧 (IMP-051). 저장 상태는 읽기 모델만 보고 파일을 보지 않는다.</summary>
    sealed class RunTitlePanel : RunScreenPanel
    {
        enum Page { Main, Classes, Profile, Credits }

        static readonly string[] ClassOrder = { "NEC", "ELE", "BEA", "HOL", "NEU" };

        Page _page;
        int _selected;
        int _tab;

        internal override bool OwnsHorizontalKeys => _page == Page.Classes;

        internal override void Render(RunViewModel view)
        {
            if (_page == Page.Classes && !view.Title.CanStartNew) _page = Page.Main;
            switch (_page)
            {
                case Page.Classes: RenderClasses(view.Title.Profile); break;
                case Page.Profile: First = RunProfilePage.Draw(Host, Root, view.Title, _tab, SelectTab, () => Open(Page.Main)); break;
                case Page.Credits: RenderCredits(); break;
                default: RenderMain(view.Title); break;
            }
        }

        // ===== SCR-01 =====

        void RenderMain(RunTitleView title)
        {
            UiKit.Text(Root, "ProductName", "다크 레기온", 72, 0f, 390f, 1400f, 110f);
            UiKit.Text(Root, "TitleStatus", Status(title), 26, 0f, 280f, 1500f, 90f);
            float y = 180f;
            Button Add(string name, string text, System.Action action, bool enabled = true)
            {
                var button = UiKit.Button(Root, name, text, 0f, y, 420f, 60f, action);
                button.interactable = enabled;
                if (enabled && First == null) First = button;
                y -= 74f;
                return button;
            }
            var fresh = Add("NewRun", "새 런", () => Open(Page.Classes), title.CanStartNew);
            if (title.CanResumeSettlement) Add("ContinueRun", "정산 이어하기", Resume);
            else
            {
                var resume = Add("ContinueRun", "이어하기", Resume, title.CanContinue);
                if (title.CanContinue) First = resume;
            }
            if (title.Slot == RunSlotState.Blocked) Add("SaveProblem", "저장 상태 보기", Resume);
            Add("OpenProfile", "프로필·해금·도전과제", OpenProfile);
            Add("OpenGuides", "안내 다시 보기", Host.OpenGuideList);
            Add("OpenSettings", "설정", Host.OpenSettings);
            Add("OpenCredits", "크레딧", () => Open(Page.Credits));
            Add("QuitGame", "게임 종료", Host.AskQuit);
            if (title.HasLegacySave)
                UiKit.Text(Root, "LegacySave", Host.Display.OfficialText("ui.title.legacy_save"), 24, 0f, -480f, 1500f, 50f);
            Host.Tip(fresh.gameObject, null, title.CanStartNew ? null : Status(title));
        }

        /// <summary>프로필을 읽을 수 없으면 화면에 그 사실을 남기고 오류 창도 띄운다.</summary>
        void OpenProfile()
        {
            _tab = 0;
            Open(Page.Profile);
            if (Host.View.Title.ProfileProblem != null) Host.Submit(UiInputRequest.Progress, s => s.ReportProfileProblem());
        }

        void SelectTab(int tab)
        {
            _tab = tab;
            Host.Redraw();
        }

        void Resume() => Host.Submit(UiInputRequest.Progress, s => s.Resume());

        string Status(RunTitleView title)
        {
            switch (title.Slot)
            {
                case RunSlotState.InProgress:
                    return Host.ClassName(title.ClassId) + " · " + title.Floor + "층 " + title.Node + "번 · HP " + title.Hp + "/" + title.MaxHp
                        + "\n" + Host.Display.OfficialText("ui.title.run_in_progress");
                case RunSlotState.SettlementPending:
                    return Host.ClassName(title.ClassId) + " · 끝난 런의 정산이 남아 있습니다.\n정산을 마치면 새 런을 시작할 수 있습니다.";
                case RunSlotState.Blocked:
                    return RunErrorText.Title(title.Problem) + "\n저장 파일은 그대로 보관됩니다.";
                default:
                    return title.Problem != null ? RunErrorText.Title(title.Problem) + "\n" + RunErrorText.Body(title.Problem) : Host.Display.OfficialText("ui.title.no_run");
            }
        }

        // ===== SCR-02 =====

        void RenderClasses(PlayerProfileState profile)
        {
            UiKit.Text(Root, "ClassHeader", "클래스 선택", 44, 0f, 480f, 900f, 70f);
            for (int i = 0; i < ClassOrder.Length; i++) ClassCard(i, profile);

            string id = ClassOrder[_selected];
            bool playable = Playable(id, profile);
            var start = UiKit.Button(Root, "StartRun", "시작", 200f, -470f, 360f, 68f, () => Start(id), 30);
            start.interactable = playable;
            var back = UiKit.Button(Root, "ClassBack", "뒤로", -200f, -470f, 360f, 68f, () => Open(Page.Main));
            First = playable ? start : back;

            if (!Host.Official.Classes.TryGetValue(id, out var config))
            {
                UiKit.Text(Root, "ClassStart", Host.Display.OfficialText("class.CLASS.NEU.unavailable"), 28, 0f, -120f, 1500f, 60f);
                return;
            }
            string startRelicName = Host.NameOf(config.StartRelicId);
            string startRelicTitle = RunLabels.RelicKind(Host.Display, config.StartRelicId) + " · " + startRelicName;
            string startRelicDesc = Host.Display.RelicDescription(config.StartRelicId);
            UiKit.Text(Root, "ClassStart", "HP " + OfficialClassStartConfig.OfficialStartHp + " · 크리스탈 " + config.BaseCrystal + " · 골드 0 · 시작 유물 "
                + Host.Display.OfficialText("ui.class.start_relic", ("relic", startRelicName)) + " · 난이도 " + Host.Display.OfficialText("ui.class.difficulty_normal"),
                26, 0f, -85f, 1740f, 44f);
            var relicInfo = UiKit.Text(Root, "StartRelicDesc", startRelicTitle + " — " + startRelicDesc, 21, 0f, -158f, 1740f, 94f);
            Host.Tip(relicInfo.gameObject, startRelicTitle, startRelicDesc);
            UiKit.Text(Root, "DeckHeader", "시작 덱 " + config.StartDeckCardIds.Count + "장", 24, 0f, -230f, 900f, 36f);
            var groups = config.StartDeckCardIds.GroupBy(c => c).ToList();
            float x = -(groups.Count - 1) * 155f;
            foreach (var group in groups)
            {
                var card = UiKit.Button(Root, "Deck_" + group.Key, Host.NameOf(group.Key) + "\n×" + group.Count(), x, -307f, 290f, 88f, () => { }, 24);
                Host.Tip(card.gameObject, Host.NameOf(group.Key), Host.Display.CardDescription(group.Key));
                x += 310f;
            }
        }

        void ClassCard(int index, PlayerProfileState profile)
        {
            string id = ClassOrder[index];
            bool playable = Playable(id, profile);
            string key = "class.CLASS." + id + ".";
            var text = Host.Display;
            string body;
            if (id == "NEU")
                body = text.OfficialText(key + "unavailable") + "\n\n" + text.OfficialText(profile.IsNeuConditionAchieved ? key + "achieved" : key + "unlock");
            else
                body = text.OfficialText(key + "identity") + "\n\n· " + text.OfficialText(key + "strategy1") + "\n· " + text.OfficialText(key + "strategy2")
                    + (playable ? "" : "\n\n잠김: " + text.OfficialText(key + "unlock"));
            var card = UiKit.Button(Root, "Class_" + id, "", (index - 2) * 366f, 185f, 350f, 460f, () => { _selected = index; Host.Redraw(); });
            var parent = card.transform;
            UiKit.Text(parent, "ClassName", (index == _selected ? "▶ " : "") + Host.ClassName(id), 32, 0f, 190f, 330f, 50f);
            UiKit.Text(parent, "ClassBody", body, 24, 0f, -25f, 320f, 370f, TextAlignmentOptions.Top);
            if (index == _selected) UiKit.Frame(parent, 350f, 460f, 5f, UiKit.Focused);
            if (!playable) card.GetComponent<Image>().color = new Color(0.6f, 0.6f, 0.6f, 1f);
        }

        static bool Playable(string id, PlayerProfileState profile) => id != "NEU" && profile.IsClassUnlocked(id);

        void Start(string id) => Host.StartRun(id);

        // ===== 크레딧 =====

        void RenderCredits()
        {
            UiKit.Text(Root, "CreditsHeader", "크레딧", 44, 0f, 380f, 900f, 70f);
            UiKit.Text(Root, "CreditsBody", "다크 레기온\nDarkLegion\n\n글꼴\nNoto Sans KR — SIL Open Font License 1.1\nLiberation Sans — SIL Open Font License 1.1\n\n"
                + "글꼴 사용 허가 전문은 게임 폴더의 Licenses에 있습니다.\n\nUnity로 제작", 28, 0f, 20f, 1400f, 560f);
            First = UiKit.Button(Root, "CreditsBack", "뒤로", 0f, -400f, 360f, 64f, () => Open(Page.Main));
        }

        // ===== 입력 =====

        void Open(Page page)
        {
            _page = page;
            _selected = 0;
            Host.Redraw();
        }

        internal override void ReadKeys(Keyboard keys)
        {
            if (_page == Page.Profile && keys.tabKey.wasPressedThisFrame)
                SelectTab((_tab + (keys.shiftKey.isPressed ? RunProfilePage.Tabs - 1 : 1)) % RunProfilePage.Tabs);
            if (_page != Page.Classes) return;
            int step = (keys.rightArrowKey.wasPressedThisFrame ? 1 : 0) - (keys.leftArrowKey.wasPressedThisFrame ? 1 : 0);
            if (step == 0) return;
            _selected = (_selected + step + ClassOrder.Length) % ClassOrder.Length;
            Host.Redraw();
        }

        /// <summary>타이틀의 <c>Esc</c>는 아무 일도 하지 않는다 (종료 오작동 방지). 하위 화면에서는 뒤로 간다.</summary>
        internal override bool Escape()
        {
            if (_page != Page.Main) Open(Page.Main);
            return true;
        }
    }
}
