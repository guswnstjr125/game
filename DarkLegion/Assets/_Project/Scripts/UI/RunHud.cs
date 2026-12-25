using System.Collections.Generic;
using DarkLegion.Core;
using TMPro;
using UnityEngine;

namespace DarkLegion.UI
{
    /// <summary>맵·보상·이벤트·상점·휴식이 함께 쓰는 위쪽 정보 줄: HP·골드·런 덱·유물·노드 버프·층 디버프 (W-04). 조회만 한다.</summary>
    static class RunHud
    {
        internal static void Draw(RunScreenController host, Transform root, RunSummaryView run)
        {
            UiKit.Box(root, "HudBar", UiKit.Panel, 0f, 500f, 1920f, 80f);
            UiKit.Text(root, "RunSummary", "HP " + run.Hp + "/" + run.MaxHp + "    골드 " + run.Gold + "    " + host.ClassName(run.ClassId) + "    "
                + run.Floor + "층 " + host.FloorName(run.Floor) + "    진행 " + run.CompletedNodes + "/" + run.TotalNodes, 28, -240f, 500f, 1380f, 60f, TextAlignmentOptions.MidlineLeft);
            UiKit.Button(root, "OpenDeck", "런 덱 " + run.Deck.Count + " (D)", 660f, 500f, 230f, 60f, host.OpenDeck);
            UiKit.Button(root, "OpenPause", "≡", 870f, 500f, 80f, 60f, host.OpenPause, 32);

            var chips = new List<(string name, string text, string title, string body)>();
            foreach (var use in run.RelicUses)
            {
                string name = host.NameOf(use.RelicId), limit = RunLabels.RelicLimit(use);
                string prefix = use.IsStarter ? "[시작] " : "";
                string kindTitle = use.IsStarter ? "시작 유물 · " : "유물 · ";
                chips.Add(("Relic_" + use.RelicId, prefix + name + "\n" + limit, kindTitle + name, host.Display.RelicDescription(use.RelicId) + (limit == "" ? "" : "\n" + limit)));
            }
            Row(host, root, "유물", chips, 425f, run.RelicUses.Count > 0 && run.RelicUses[0].IsStarter);
            chips.Clear();
            foreach (var buff in run.NodeBuffs)
                chips.Add(("Buff_" + buff.DefinitionId, host.NameOf(buff.DefinitionId) + "\n남은 노드 " + buff.RemainingNodes, "노드 버프 · " + host.NameOf(buff.DefinitionId), RunLabels.NodeBuff(host, buff)));
            foreach (var debuff in run.FloorDebuffs)
                chips.Add(("Debuff_" + debuff.InstanceSequence, host.NameOf(debuff.DefinitionId) + "\n" + debuff.Value, "층 디버프 · " + host.NameOf(debuff.DefinitionId),
                    "수치 " + debuff.Value + ". " + (debuff.Purifiable ? "휴식에서 정화할 수 있습니다." : "정화할 수 없습니다.") + " 다음 층으로 가면 사라집니다."));
            Row(host, root, "효과", chips, 350f);
        }

        internal static void Row(RunScreenController host, Transform root, string label, List<(string name, string text, string title, string body)> chips, float y, bool hasStarter = false)
        {
            UiKit.Text(root, "Hud" + label, label + (chips.Count == 0 ? " 없음" : ""), 24, -880f, y, 130f, 64f, TextAlignmentOptions.MidlineLeft);
            const float starterWidth = 254f;
            float regular = Mathf.Min(230f, (1740f - (hasStarter ? starterWidth : 0f)) / Mathf.Max(1, chips.Count - (hasStarter ? 1 : 0)));
            float left = -805f;
            for (int i = 0; i < chips.Count; i++)
            {
                var chip = chips[i];
                float width = hasStarter && i == 0 ? starterWidth : regular;
                float x = left + width / 2f;
                // 유물 13개까지 두 줄의 이름과 한도를 유지한다. 좁을 때는 글자 대신 여백을 줄인다.
                bool compact = hasStarter && width < 155f;
                var box = UiKit.Button(root, chip.name, chip.text, x, y, width - (compact ? 4f : 8f), 72f, () => { }, 21);
                if (compact)
                {
                    var rect = box.GetComponentInChildren<TMP_Text>().rectTransform;
                    rect.offsetMin = new Vector2(0f, 4f);
                    rect.offsetMax = new Vector2(0f, -4f);
                }
                host.Tip(box.gameObject, chip.title, chip.body);
                left += width;
            }
        }
    }
}
