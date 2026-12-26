using DarkLegion.Core;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace DarkLegion.UI
{
    /// <summary>
    /// 런 화면 한 장. 읽기 모델을 그리고 명령은 <see cref="RunScreenController"/>로만 보낸다.
    /// 값이 바뀔 때마다 <see cref="Render"/>가 내용을 새로 그린다. 규칙·저장을 직접 부르지 않는다.
    /// </summary>
    abstract class RunScreenPanel
    {
        protected RunScreenController Host { get; private set; }
        protected RectTransform Root { get; private set; }
        /// <summary>그린 뒤 키보드 초점을 받을 버튼.</summary>
        internal Selectable First { get; set; }

        internal void Open(RunScreenController host, RectTransform root)
        {
            Host = host;
            Root = root;
        }

        internal abstract void Render(RunViewModel view);

        /// <summary>창이 없을 때의 키 입력.</summary>
        internal virtual void ReadKeys(Keyboard keys) { }

        /// <summary><c>Esc</c>를 화면이 처리했으면 true. false면 런 화면에서 일시정지를 연다.</summary>
        internal virtual bool Escape() => false;
    }

    /// <summary>아직 연결하지 않은 화면의 자리. 레거시 화면으로 돌리지 않는다 (§9 IMP-057B).</summary>
    sealed class PendingScreenPanel : RunScreenPanel
    {
        internal override void Render(RunViewModel view)
        {
            UiKit.Text(Root, "PendingScreen", "준비 중인 화면입니다.\n진행 상태는 저장돼 있습니다.", 32, 0f, 80f, 1200f, 140f);
            First = UiKit.Button(Root, "PendingToTitle", "타이틀로", 0f, -80f, 280f, 64f,
                () => Host.Submit(UiInputRequest.Progress, s => s.ReturnToTitle()));
        }
    }

    /// <summary>SCR-01 타이틀.</summary>
    sealed class RunTitlePanel : RunScreenPanel
    {
        internal override void Render(RunViewModel view)
        {
            var title = view.Title;
            UiKit.Text(Root, "ProductName", "다크 레기온", 64, 0f, 330f, 1400f, 100f);
            float y = 120f;
            if (title.Profile != null)
                foreach (string classId in title.Profile.UnlockedClassIds)
                {
                    string id = classId;
                    var start = UiKit.Button(Root, "NewRun_" + id, "새 런: " + Host.NameOf(id), 0f, y, 420f, 64f,
                        () => Host.Submit(UiInputRequest.Progress, s => s.StartNew(id)));
                    start.interactable = title.CanStartNew;
                    if (First == null && title.CanStartNew) First = start;
                    y -= 80f;
                }
            var resume = UiKit.Button(Root, "ContinueRun", title.CanResumeSettlement ? "정산 이어하기" : "이어하기", 0f, y, 420f, 64f,
                () => Host.Submit(UiInputRequest.Progress, s => s.Resume()));
            resume.interactable = title.Slot != RunSlotState.Empty;
            if (First == null) First = resume;
            UiKit.Button(Root, "QuitGame", "게임 종료", 0f, y - 80f, 420f, 64f, Host.AskQuit);
        }
    }

    /// <summary>SCR-03 맵. 현재 칸으로만 들어갈 수 있다.</summary>
    sealed class RunMapPanel : RunScreenPanel
    {
        internal override void Render(RunViewModel view)
        {
            var run = view.Run;
            UiKit.Text(Root, "RunSummary", run.Floor + "층 " + run.Node + "번   HP " + run.Hp + "/" + run.MaxHp + "   골드 " + run.Gold, 28, 0f, 460f, 1700f, 56f);
            float x = -200f * (run.FloorNodes.Count - 1) / 2f;
            foreach (var node in run.FloorNodes)
            {
                var button = UiKit.Button(Root, "Node_" + node.Node, node.Node + "\n" + RunLabels.Node(node.Kind) + (node.Completed ? "\n완료" : node.Current ? "\n현재" : ""),
                    x, 0f, 180f, 150f, () => Host.Submit(UiInputRequest.Progress, s => s.EnterNode()), 24);
                button.interactable = node.Current;
                if (node.Current) First = button;
                x += 200f;
            }
        }
    }

    static class RunLabels
    {
        internal static string Node(NodeKind kind)
        {
            switch (kind)
            {
                case NodeKind.Battle: return "전투";
                case NodeKind.Elite: return "정예";
                case NodeKind.Boss: return "보스";
                case NodeKind.Event: return "이벤트";
                case NodeKind.Shop: return "상점";
                case NodeKind.Rest: return "휴식";
                default: return kind.ToString();
            }
        }
    }
}
