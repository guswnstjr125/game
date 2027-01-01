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
    /// <summary>
    /// SCR-09 런 결과 (IMP-057A). 고정된 정산 영수증만 읽는다. 현재 프로필과 비교해 다시 계산하지 않는다.
    /// </summary>
    sealed class RunResultPanel : RunScreenPanel
    {
        internal override void Render(RunViewModel view)
        {
            var receipt = view.Receipt;
            var run = receipt.Snapshot;
            var text = Host.Display;
            UiKit.Text(Root, "ResultTitle", text.OfficialText(OutcomeKey(run)), 60, 0f, 440f, 1500f, 90f);
            UiKit.Text(Root, "ResultRun", Host.ClassName(run.ClassId) + " · 난이도 " + text.OfficialText("ui.class.difficulty_normal") + " · "
                + (run.ReachedFloor == 0 ? "들어간 칸 없음" : run.ReachedFloor + "층 " + run.ReachedNode + "번까지 도달"), 32, 0f, 365f, 1700f, 50f);
            UiKit.Text(Root, "ResultStats", "완료 노드 " + run.CompletedNodeCount + "    플레이 시간 " + RunLabels.Time(run.ActivePlayMilliseconds)
                + "    처치 " + run.EnemyKillCount, 28, 0f, 310f, 1700f, 46f);
            UiKit.Shrink(UiKit.Text(Root, "ResultBosses", "쓰러뜨린 보스: " + (run.BossKills.Count == 0 ? "없음"
                : string.Join(", ", run.BossKills.Select(b => b.Floor + "층 " + Host.NameOf(b.BossDefinitionId)))), 26, 0f, 245f, 1760f, 76f));

            RunHud.Row(Host, Root, "유물", run.FinalRelicIds.Select(id => (HudChip)
                ("Relic_" + id, Host.NameOf(id), RunLabels.RelicKind(text, id) + " · " + Host.NameOf(id), text.RelicDescription(id))).ToList(), 160f);

            // 유물 칸은 설명만 띄운다. 초점이 그리로 가도 Enter는 화면에 적힌 대로 타이틀이다 (SCR-09).
            foreach (var relic in Root.GetComponentsInChildren<SubmitButton>()) relic.Submitted = ToTitle;

            UiKit.Box(Root, "ResultNewsBack", UiKit.Panel, 0f, -90f, 1500f, 340f);
            var news = receipt.NewUnlockIds.Select(id => id == "NEU" ? Host.ClassName(id) + " " + text.OfficialText("class.CLASS.NEU.achieved") + " — " + text.OfficialText("class.CLASS.NEU.unavailable")
                    : "새 클래스: " + Host.ClassName(id))
                .Concat(receipt.NewAchievementIds.Select(id => "도전과제: " + text.OfficialText("ach." + id + ".name") + " — " + text.OfficialText("ach." + id + ".cond"))).ToList();
            UiKit.Text(Root, "ResultNewsTitle", "이번 런으로 새로 열린 것", 30, 0f, 45f, 1400f, 50f);
            UiKit.Shrink(UiKit.Text(Root, "ResultNews", news.Count == 0 ? "없음" : string.Join("\n", news), 28, 0f, -120f, 1400f, 260f));

            UiKit.Button(Root, "ResultDeck", "최종 덱 " + run.FinalDeck.Count + " (D)", -200f, -350f, 360f, 68f, OpenDeck, 28);
            First = UiKit.Button(Root, "ResultToTitle", "타이틀로", 200f, -350f, 360f, 68f, ToTitle, 30);
            UiKit.Text(Root, "KeyHint", "Enter 타이틀로 · D 최종 덱", 24, 0f, -470f, 1200f, 40f);
        }

        static string OutcomeKey(RunResultSnapshot run)
        {
            switch (run.Outcome)
            {
                case RunOutcome.Victory: return "ui.result.victory";
                case RunOutcome.Forfeit: return "ui.result.abandoned";
                default: return run.DefeatCause == RunDefeatCause.RunDeckEmpty ? "ui.result.defeat_deck" : "ui.result.defeat_hp";
            }
        }

        void ToTitle() => Host.Submit(UiInputRequest.Progress, s => s.ReturnToTitle());

        void OpenDeck()
        {
            var deck = Host.View.Receipt.Snapshot.FinalDeck;
            Host.OpenCards("최종 덱 " + deck.Count + "장", deck.Select(c => new CardListItem { Key = c.InstanceId, CardId = c.CardId }).ToList());
        }

        internal override void ReadKeys(Keyboard keys)
        {
            // 빈 곳을 누르면 EventSystem이 초점을 푼다. 되돌려 두어야 Enter가 타이틀로 보낸다 (SCR-09).
            if (EventSystem.current != null && EventSystem.current.currentSelectedGameObject == null) UiKit.Focus(First);
            if (keys.dKey.wasPressedThisFrame) OpenDeck();
        }

        /// <summary>결과에는 일시정지가 없다.</summary>
        internal override bool Escape() => true;
    }

    /// <summary>PNL-01 프로필·기록·도전과제 (IMP-057A). 읽기만 한다. 재화·구매·도감은 없다.</summary>
    static class RunProfilePage
    {
        internal const int Tabs = 3;
        static readonly string[] TabNames = { "클래스", "기록", "도전과제" };
        static readonly string[] Classes = { "NEC", "ELE", "BEA", "HOL", "NEU" };
        static readonly string[] Achievements = { "ACH_CLEAR_F1", "ACH_CLEAR_F5" };

        internal static Selectable Draw(RunScreenController host, RectTransform root, RunTitleView title, int tab, Action<int> select, Action close)
        {
            UiKit.Text(root, "ProfileHeader", "프로필", 44, 0f, 480f, 900f, 70f);
            Selectable first = null;
            for (int i = 0; i < Tabs; i++)
            {
                int index = i;
                var button = UiKit.Button(root, "ProfileTab_" + i, TabNames[i], (i - 1) * 320f, 395f, 300f, 64f, () => select(index), 28);
                if (i != tab) continue;
                UiKit.Frame(button.transform, 300f, 64f, 5f, UiKit.Focused);
                first = button;
            }
            if (title.Profile == null)
                UiKit.Text(root, "ProfileUnreadable", RunErrorText.Title(title.ProfileProblem) + "\n" + RunErrorText.Body(title.ProfileProblem), 28, 0f, 60f, 1500f, 240f);
            else if (tab == 0) DrawClasses(host, root, title.Profile);
            else if (tab == 1) DrawRecords(root, title);
            else DrawAchievements(host, root, title.Profile);
            UiKit.Button(root, "ProfileClose", "닫기", 0f, -400f, 360f, 64f, close);
            UiKit.Text(root, "KeyHint", "Tab 탭 전환 · Esc 닫기", 24, 0f, -475f, 1200f, 40f);
            return first;
        }

        static void DrawClasses(RunScreenController host, RectTransform root, PlayerProfileState profile)
        {
            for (int i = 0; i < Classes.Length; i++)
            {
                string id = Classes[i], key = "class.CLASS." + id + ".";
                bool unlocked = profile.IsClassUnlocked(id);
                string state;
                if (id == "NEU")
                    state = (unlocked ? "✓ " + host.Display.OfficialText(key + "achieved") : host.Display.OfficialText(key + "unlock")) + "\n" + host.Display.OfficialText(key + "unavailable");
                else
                    state = unlocked ? "클리어 " + profile.ClassClears.Where(c => c.ClassId == id).Sum(c => c.VictoryCount) + "회" : "잠김: " + host.Display.OfficialText(key + "unlock");
                Row(root, "ProfileClass_" + id, host.ClassName(id), state, 270f - i * 118f);
            }
        }

        static void DrawAchievements(RunScreenController host, RectTransform root, PlayerProfileState profile)
        {
            for (int i = 0; i < Achievements.Length; i++)
            {
                string key = "ach." + Achievements[i] + ".";
                Row(root, "Achievement_" + Achievements[i], (profile.HasAchievement(Achievements[i]) ? "✓ 달성 · " : "미달성 · ") + host.Display.OfficialText(key + "name"),
                    host.Display.OfficialText(key + "cond"), 270f - i * 118f);
            }
            UiKit.Text(root, "AchievementsPending", "다른 도전과제 10종은 준비 중입니다. 지금은 기록되지 않습니다.", 26, 0f, 0f, 1500f, 50f);
        }

        static void Row(RectTransform root, string name, string label, string body, float y)
        {
            var box = UiKit.Box(root, name, UiKit.Panel, 0f, y, 1600f, 106f);
            UiKit.Shrink(UiKit.Text(box, "Label", label, 30, -530f, 0f, 480f, 90f, TextAlignmentOptions.MidlineLeft));
            UiKit.Shrink(UiKit.Text(box, "Body", body, 26, 250f, 0f, 1040f, 96f, TextAlignmentOptions.MidlineLeft));
        }

        static void DrawRecords(RectTransform root, RunTitleView title)
        {
            var profile = title.Profile;
            Line(root, "RecordHead", 290f, "", "횟수", "완료 노드", "플레이 시간", "처치", "보스 처치");
            Performance(root, "RecordVictory", 210f, "승리", profile.VictoryCount, profile.VictoryPerformance);
            Performance(root, "RecordDefeat", 130f, "패배", profile.DefeatCount, profile.DefeatPerformance);
            Performance(root, "RecordForfeit", 50f, "포기", profile.ForfeitCount, profile.ForfeitPerformance);
            Performance(root, "RecordTotal", -30f, "합계", (long)profile.VictoryCount + profile.DefeatCount + profile.ForfeitCount, profile.TotalPerformance);
            var last = title.LastRunPerformance;
            UiKit.Text(root, "RecordLast", last == null ? "마지막 런: 아직 끝낸 런이 없습니다."
                : "마지막 런: " + (title.LastRunOutcome == RunOutcome.Victory ? "승리" : title.LastRunOutcome == RunOutcome.Forfeit ? "포기" : "패배")
                    + " · 완료 노드 " + last.CompletedNodeCount + " · 플레이 시간 " + RunLabels.Time(last.ActivePlayMilliseconds)
                    + " · 처치 " + last.EnemyKillCount + " · 보스 처치 " + last.BossKillCount, 28, 0f, -150f, 1700f, 50f);
        }

        static void Performance(RectTransform root, string name, float y, string label, long runs, RunSettlementPerformance p) =>
            Line(root, name, y, label, runs.ToString(), p.CompletedNodeCount.ToString(), RunLabels.Time(p.ActivePlayMilliseconds), p.EnemyKillCount.ToString(), p.BossKillCount.ToString());

        static void Line(RectTransform root, string name, float y, params string[] cells)
        {
            var box = UiKit.Box(root, name, UiKit.Panel, 0f, y, 1600f, 70f);
            for (int i = 0; i < cells.Length; i++)
                UiKit.Shrink(UiKit.Text(box, "Cell_" + i, cells[i], 28, -665f + i * 266f, 0f, 256f, 56f));
        }
    }
}
