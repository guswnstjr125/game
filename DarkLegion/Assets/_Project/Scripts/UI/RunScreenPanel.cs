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

        /// <summary>좌우 키를 화면이 직접 쓰면 초점 이동에서 뺀다.</summary>
        internal virtual bool OwnsHorizontalKeys => false;

        /// <summary>게임 안내가 테두리로 가리킬 자리. 없으면 null.</summary>
        internal virtual RectTransform GuideTarget(string guideId) => null;

        /// <summary><c>Esc</c>를 화면이 처리했으면 true. false면 런 화면에서 일시정지를 연다.</summary>
        internal virtual bool Escape() => false;

        /// <summary>이번 프레임에 누른 숫자 키(1~<paramref name="count"/>). 없으면 0.</summary>
        internal static int NumberKey(Keyboard keys, int count)
        {
            for (int i = 0; i < count; i++)
                if (keys[Key.Digit1 + i].wasPressedThisFrame || keys[Key.Numpad1 + i].wasPressedThisFrame) return i + 1;
            return 0;
        }
    }

    /// <summary>SCR-03 맵. 현재 칸으로만 들어갈 수 있다.</summary>
    sealed class RunMapPanel : RunScreenPanel
    {
        internal override RectTransform GuideTarget(string guideId) => First == null ? null : (RectTransform)First.transform;

        internal override void Render(RunViewModel view)
        {
            var run = view.Run;
            RunHud.Draw(Host, Root, run);
            UiKit.Text(Root, "FloorTitle", run.Floor + "층 · " + Host.FloorName(run.Floor), 40, 0f, 230f, 1500f, 64f);
            UiKit.Text(Root, "FloorIntro", Host.Display.OfficialText("floor." + run.Floor + ".intro"), 26, 0f, 170f, 1700f, 50f);
            UiKit.Box(Root, "Path", UiKit.Control, 0f, 0f, 200f * (run.FloorNodes.Count - 1), 8f);
            float x = -200f * (run.FloorNodes.Count - 1) / 2f;
            foreach (var node in run.FloorNodes)
            {
                var button = UiKit.Button(Root, "Node_" + node.Node, RunLabels.Icon(node.Kind) + "\n" + RunLabels.Node(node.Kind) + "\n"
                    + (node.Completed ? "✓ 완료" : node.Current ? "▶ 현재" : "잠김"), x, 0f, 172f, 170f, () => { if (node.Current) Enter(); }, 26);
                button.interactable = node.Current;
                if (node.Current)
                {
                    First = button;
                    UiKit.Frame(button.transform, 172f, 170f, 5f, UiKit.Focused);
                }
                UiKit.Text(Root, "NodeNumber_" + node.Node, node.Node.ToString(), 24, x, -110f, 120f, 40f);
                x += 200f;
            }
            UiKit.Text(Root, "MapHint", "Enter 들어가기 · D 런 덱 · Esc 일시정지", 24, 0f, -470f, 1500f, 44f);
        }

        /// <summary>유형별 진입 명령은 세션이 확정 맵으로 고른다. 화면은 칸 번호를 넘기지 않는다.</summary>
        void Enter() => Host.Submit(UiInputRequest.Progress, s => s.EnterNode());

        internal override void ReadKeys(Keyboard keys)
        {
            if (keys.dKey.wasPressedThisFrame) Host.OpenDeck();
        }
    }

    static class RunLabels
    {
        /// <summary>플레이 시간. 한 시간이 안 되면 분:초로 적는다.</summary>
        internal static string Time(long milliseconds)
        {
            long seconds = milliseconds / 1000;
            return (seconds < 3600 ? "" : seconds / 3600 + ":") + (seconds / 60 % 60).ToString("00") + ":" + (seconds % 60).ToString("00");
        }

        internal static string Icon(NodeKind kind)
        {
            switch (kind)
            {
                case NodeKind.Battle: return "▲";
                case NodeKind.Elite: return "◆";
                case NodeKind.Boss: return "★";
                case NodeKind.Event: return "?";
                case NodeKind.Shop: return "■";
                case NodeKind.Rest: return "♥";
                default: return "·";
            }
        }

        internal static string CardKind(CardType type) =>
            type == CardType.Monster ? "몬스터" : type == CardType.Curse ? "저주" : type == CardType.Skill ? "스킬" : "액션";

        /// <summary>함정은 종류가 스킬인 카드의 키워드다. 이름 옆에 함께 보인다 (DR-01).</summary>
        internal static string CardKind(CardType type, bool trap) => CardKind(type) + (trap ? " · 함정" : "");

        internal static string Card(CardDefinition card)
        {
            if (card == null) return "";
            switch (card.Type)
            {
                case CardType.Monster: return "몬스터 · 비용 " + card.Cost + "\nHP " + card.Hp + "  ATK " + card.Atk + "  DEF " + card.Def;
                case CardType.Curse: return "저주";
                default: return CardKind(card.Type, card.Trap != null) + " · 비용 " + card.Cost;
            }
        }

        /// <summary>유물 한도 (RD-20 §7): 범위와 남은 횟수. 효과가 없어 발동하지 않으면 1/1로 남는다.</summary>
        internal static string RelicLimit(RelicUseView use)
        {
            string left = use.Used ? " 0/1" : " 1/1";
            switch (use.Scope)
            {
                case RelicLimitScope.Round: return "라운드당" + left;
                case RelicLimitScope.Battle: return "전투당" + left;
                case RelicLimitScope.ShopVisit: return "상점당" + left;
                default: return "";
            }
        }

        /// <summary>유물 분류 이름 (RD-20 §10.5).</summary>
        internal static string RelicKind(UiDisplayText text, string id) =>
            text.OfficialText(RelicIds.IsStarter(id) ? "ui.relic.starter" : RelicIds.IsBoss(id) ? "ui.relic.boss" : "ui.relic.normal");

        /// <summary>보유 유물의 짧은 상세: 설명, 한도, 시작 유물의 잠금 (RD-20 §10.5).</summary>
        internal static string RelicTip(UiDisplayText text, RelicUseView use)
        {
            string limit = RelicLimit(use);
            return text.RelicDescription(use.RelicId) + (limit == "" ? "" : "\n" + limit) + (use.IsStarter ? "\n" + text.OfficialText("ui.relic.starter_locked") : "");
        }

        internal static string BuffEffect(RunScreenController host, string id, int value) => host.Display.OfficialText("nodebuff." + id + ".desc", ("value", value));

        internal static string NodeBuff(RunScreenController host, RunBuffView buff) => BuffEffect(host, buff.DefinitionId, buff.Value)
            + "\n남은 노드 " + buff.RemainingNodes + " (칸을 끝낼 때마다 1 감소). " + (buff.AppliesNextBattle ? "이 층의 다음 전투에 적용됩니다." : "이 층의 다음 전투 전에 끝납니다.");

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
