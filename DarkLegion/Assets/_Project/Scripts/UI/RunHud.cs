using System.Collections.Generic;
using System.Linq;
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

            var chips = new List<HudChip>();
            foreach (var use in run.RelicUses)
            {
                string name = host.NameOf(use.RelicId), limit = RunLabels.RelicLimit(use);
                string prefix = use.IsStarter ? host.Display.OfficialText("ui.relic.starter_tag") + " " : "";
                chips.Add(("Relic_" + use.RelicId, prefix + name + "\n" + limit, RunLabels.RelicKind(host.Display, use.RelicId) + " · " + name, RunLabels.RelicTip(host.Display, use)));
            }
            Row(host, root, "유물", chips, 425f);
            chips.Clear();
            foreach (var buff in run.NodeBuffs)
                chips.Add(("Buff_" + buff.DefinitionId, host.NameOf(buff.DefinitionId) + "\n남은 노드 " + buff.RemainingNodes, "노드 버프 · " + host.NameOf(buff.DefinitionId), RunLabels.NodeBuff(host, buff)));
            Row(host, root, "노드 버프", chips, 350f, -945f, 205f, "ui.zone.node_buffs");
            chips.Clear();
            foreach (var debuff in run.FloorDebuffs)
                chips.Add(("Debuff_" + debuff.InstanceSequence, host.NameOf(debuff.DefinitionId) + "\n" + debuff.Value, "층 디버프 · " + host.NameOf(debuff.DefinitionId),
                    "수치 " + debuff.Value + ". " + (debuff.Purifiable ? "휴식에서 정화할 수 있습니다." : "정화할 수 없습니다.") + " 다음 층으로 가면 사라집니다."));
            Row(host, root, "층 디버프", chips, 350f, 225f, 945f, "ui.zone.floor_debuffs");
        }

        /// <summary>한 구역: 이름표와 칩. 칩은 이름과 수치가 다 보이는 너비를 지키고, 넘치면 획득 순서 그대로 가로로 넘긴다 (RD-20 §10.1·§13).</summary>
        /// <param name="key">이름표의 공식 문구 키. 없으면 <paramref name="label"/>을 그대로 보인다.</param>
        internal static void Row(RunScreenController host, Transform root, string label, List<HudChip> chips, float y, float left = -945f, float right = 945f, string key = null)
        {
            const float labelWidth = 140f;
            string shown = key == null ? label : host.Display.OfficialText(key);
            if (chips.Count == 0) shown = host.Display.OfficialText("ui.zone.none", ("zone", shown));
            UiKit.Text(root, "Hud" + label, shown, 24, left + (chips.Count == 0 ? 100f : labelWidth / 2f), y, chips.Count == 0 ? 200f : labelWidth, 64f, TextAlignmentOptions.MidlineLeft);
            if (chips.Count == 0) return;
            float width = right - left - labelWidth, even = Mathf.Min(230f, width / chips.Count);
            var widths = chips.Select(c => Mathf.Max(ChipNeed(root, c.Text) + 8f, even)).ToArray();
            var row = UiKit.ScrollRow(root, "Row" + label, right - width / 2f, y, width, 72f, widths.Sum());
            for (int i = 0; i < chips.Count; i++) host.Tip(row.AddButton(chips[i].Name, chips[i].Text, widths[i], 72f, 21).gameObject, chips[i].Title, chips[i].Body);
            row.Done();
        }

        internal const float ZoneLabel = 100f;

        /// <summary>글이 줄바꿈 없이 다 보이는 칩 너비 (칩 사이 간격 포함).</summary>
        internal static float ChipNeed(Transform parent, string text)
        {
            var ruler = UiKit.Text(parent, "Ruler", "", 21, 0f, 0f, 1872f, 80f);
            float need = ruler.GetPreferredValues(text).x + 24f;
            Object.DestroyImmediate(ruler.gameObject);
            return need;
        }

        internal static float ZoneNeed(Transform parent, List<HudChip> chips) => chips.Count == 0 ? 0f : ZoneLabel + chips.Sum(c => ChipNeed(parent, c.Text)) + 1f;
    }

    /// <summary>유물·노드 버프·층 디버프 한 칸: 물건 이름, 칸의 글, 짧은 상세.</summary>
    readonly struct HudChip
    {
        internal readonly string Name, Text, Title, Body;
        HudChip(string name, string text, string title, string body) { Name = name; Text = text; Title = title; Body = body; }
        public static implicit operator HudChip((string name, string text, string title, string body) chip) => new HudChip(chip.name, chip.text, chip.title, chip.body);
    }
}
