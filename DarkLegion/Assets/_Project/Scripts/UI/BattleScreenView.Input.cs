using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace DarkLegion.UI
{
    /// <summary>
    /// 공식 전투의 입력 (IMP-053, SCR-04 §7.4~7.6): 개별·자동 공격, 카드 입력 단계, 대상 표시, 예상 피해, 손패 확대.
    /// 규칙 판정은 모두 <see cref="BattleScreenSession"/>과 <see cref="CardInputFlow"/>가 한다. 레거시 전투는 이 파일을 쓰지 않는다.
    /// </summary>
    public sealed partial class BattleScreenView
    {
        /// <summary>자동 공격 사이의 간격(초). 한 번씩 눈으로 따라가고 중간에 멈출 수 있게 한다.</summary>
        const float AutoAttackGap = 0.25f;
        static readonly Color Usable = new Color(0.45f, 0.75f, 0.5f, 1f);

        CardInputFlow _flow;
        /// <summary>키보드로 가리킨 후보 (<see cref="CardInputOption.Key"/> 또는 개체 ID).</summary>
        string _aim;
        /// <summary>다음에 그릴 때 한 번만 보이는 안내 문장.</summary>
        string _notice;
        RectTransform _aimRow;
        readonly List<GameObject> _shades = new List<GameObject>();
        RectTransform _previewRow;
        RectTransform _zoomRow;
        Button _autoAttack;
        TMP_Text _autoNote;
        TMP_Text _turnNote;
        Button _confirmPick;
        Button _cancelPick;
        /// <summary>포인터가 올라간 카드나 유닛의 상세 (Alt).</summary>
        Action _hovered;
        bool _autoActive;
        string _autoPrevious;
        float _autoNext;
        int _autoCount;

        bool Official => _session != null && _session.Context.UsesOfficialCombat;

        void BuildInput()
        {
            _autoAttack = Control((RectTransform)_stopAutoAttack.transform.parent, "AutoAttack", "", 0f, 216f, StartAutoAttack);
            UiKit.Text(_autoAttack.transform, "Title", "전체 자동 공격 (A)", 22, 0f, 15f, 208f, 34f);
            _autoNote = UiKit.Text(_autoAttack.transform, "Note", "", 21, 0f, -15f, 208f, 32f);
            _turnNote = UiKit.Text(_endTurn.transform, "Note", "", 21, 0f, -16f, 208f, 32f);
            var guide = (RectTransform)_tutorial.transform.parent;
            _confirmPick = Control(guide, "ConfirmPick", "확정 (Enter)", 206f, 170f, ConfirmCard);
            _cancelPick = Control(guide, "CancelPick", "취소 (Esc)", 368f, 146f, CancelSelection);
            _aimRow = UiKit.Stretch(_board, "Aims");
            _previewRow = UiKit.Stretch(_board, "Preview");
            _zoomRow = UiKit.Stretch(_board, "Zoom");
        }

        // ===== 그리기 =====

        void DrawInput(BattleScreenSnapshot snap, bool open)
        {
            ClearAims();
            UiKit.Clear(_previewRow);
            UiKit.Clear(_zoomRow);
            _hovered = null;
            _autoAttack.gameObject.SetActive(Official && !_gate.AutoAttackRunning);
            bool picking = Official && HasSelection && snap.Choice == BattleChoiceMode.None;
            _confirmPick.gameObject.SetActive(picking && _flow != null);
            _cancelPick.gameObject.SetActive(picking);
            _tutorial.rectTransform.offsetMax = new Vector2(picking ? -340f : -12f, -4f);
            if (!Official) return;

            _confirmPick.interactable = _flow != null && _flow.Ready;
            _autoAttack.interactable = open && snap.AutoAttackBlock == AutoAttackStop.None;
            _autoNote.text = snap.AttacksLeft > 0 ? "남은 공격 " + snap.AttacksLeft : AutoShort(snap.AutoAttackBlock);
            DescribeAutoAttack(snap);
            _turnNote.text = string.Join(" · ", new[] { snap.AttacksLeft > 0 ? "공격 " + snap.AttacksLeft : null, snap.PlayableCards > 0 ? "카드 " + snap.PlayableCards : null }.Where(t => t != null));
            // 보조 줄이 있으면 버튼 이름을 위로 올린다.
            foreach (var label in _endTurn.GetComponentsInChildren<TMP_Text>(true))
            {
                if (label == _turnNote) continue;
                var at = label.rectTransform.anchoredPosition;
                at.y = _turnNote.text == "" ? 0f : 13f;
                label.rectTransform.anchoredPosition = at;
            }
            if (snap.Choice == BattleChoiceMode.None)
            {
                string line = _notice ?? SelectionText(snap);
                if (line != null) _tutorial.text = line;
                DrawAims(snap);
            }
            _notice = null;
        }

        string SelectionText(BattleScreenSnapshot snap)
        {
            if (_flow != null)
            {
                string name = NameOf(_flow.Card.CardId) + ": ";
                string more = _flow.Ready ? " 확정해도 됩니다." : "";
                switch (_flow.Step)
                {
                    case CardInputStep.Enemy: return name + "적을 고르세요." + more;
                    case CardInputStep.Ally: return name + "아군을 고르세요." + more;
                    case CardInputStep.HandCard: return name + "손패에서 버릴 공통 스킬을 고르세요.";
                    case CardInputStep.DiscardCard: return name + "버린 더미에서 가져올 카드를 고르세요.";
                    case CardInputStep.Revive: return name + "부활할 몬스터를 고르세요.";
                    case CardInputStep.Sacrifice:
                        int chosen = _flow.FreedSlots.Count;
                        return name + "희생할 아군을 고르세요 (" + chosen + "/" + (_flow.SacrificeMin == _flow.SacrificeMax ? "" : "최대 ") + _flow.SacrificeMax + ")."
                            + (_flow.Ready ? (chosen == 0 ? " 희생 없이" : FreedText() + " 이대로") + " 확정해도 됩니다." : "");
                    case CardInputStep.Recipe: return name + "레시피를 고르세요.";
                    case CardInputStep.Element: return name + "원소를 고르세요.";
                    case CardInputStep.Material:
                        return name + "재료를 고르세요 (" + (_flow.Picks.Count - 1) + "/2). " + string.Join(" + ", _flow.Recipe.Materials.Select(NameOf));
                    case CardInputStep.Token: return name + "소환할 몬스터를 고르세요.";
                }
                if (!Summons(_flow)) return name + "확정하면 사용합니다.";
                return name + FreedText() + " 확정하면 " + ((int)_flow.LandingSlot + 1) + "번 칸에 소환합니다.";
            }
            if (_selectedAlly == null) return null;
            var ally = snap.Allies.FirstOrDefault(a => a.UnitId == _selectedAlly);
            if (ally == null) return null;
            return NameOf(ally.DataId) + ": " + (ally.Readiness == AttackReadiness.Ready ? "공격할 적을 고르세요." : ally.Readiness == AttackReadiness.Waiting
                ? "다음 라운드부터 공격합니다." : ally.Readiness == AttackReadiness.Blocked ? "상태 때문에 공격할 수 없습니다." : "이번 라운드 공격을 다 썼습니다.");
        }

        static bool Summons(CardInputFlow flow) => flow.Type == CardInputType.Summon || flow.Type == CardInputType.OptionalSacrifice;

        /// <summary>고른 희생으로 비워질 칸 번호. 희생이 없으면 빈 문장이다.</summary>
        string FreedText() => _flow.FreedSlots.Count == 0 ? "" : " 비워질 칸 " + string.Join("·", _flow.FreedSlots.Select(s => (int)s + 1)) + ".";

        static string AutoShort(AutoAttackStop stop)
        {
            switch (stop)
            {
                case AutoAttackStop.None: return "";
                case AutoAttackStop.NoAttacker: return "공격할 아군 없음";
                case AutoAttackStop.NoTarget: return "공격할 대상 없음";
                case AutoAttackStop.AwaitChoice: return "선택 필요";
                default: return "지금은 불가";
            }
        }

        string AutoReason(AutoAttackStop stop)
        {
            switch (stop)
            {
                case AutoAttackStop.NoAttacker: return Display.OfficialText("ui.auto.no_attacker");
                case AutoAttackStop.NoTarget: return Display.OfficialText("ui.auto.no_target");
                case AutoAttackStop.AwaitChoice: return Display.OfficialText("ui.auto.await_choice");
                default: return Display.OfficialText("ui.auto.busy");
            }
        }

        /// <summary>버튼에 올리면 첫 공격의 예상이나 쓸 수 없는 까닭을 보인다.</summary>
        void DescribeAutoAttack(BattleScreenSnapshot snap)
        {
            foreach (var old in _autoAttack.GetComponents<HoverTip>()) Destroy(old);
            string text;
            if (snap.AutoAttackBlock != AutoAttackStop.None) text = AutoReason(snap.AutoAttackBlock);
            else
            {
                var step = _session.NextAutoAttack(null);
                if (step.Stop != AutoAttackStop.None) return;
                var preview = _session.PreviewAttack(step.Attacker.UnitId, step.Target.UnitId);
                text = "첫 공격: " + NameOf(step.Attacker.DataId) + " → " + NameOf(step.Target.DataId) + ". " + PreviewText(preview).Replace("\n", ", ")
                    + (preview.AttackerDies ? "\n반격으로 사망 가능" : "") + "\n끝나도 턴은 끝나지 않습니다.";
            }
            Tip?.Invoke(_autoAttack.gameObject, "전체 자동 공격", text);
        }

        static string PreviewText(AttackPreview preview) =>
            (preview.Damage > 0 ? "피해 -" + preview.Damage : "피해 없음") + (preview.TargetDies ? " 처치" : "")
            + (preview.CounterDamage > 0 ? "\n반격 -" + preview.CounterDamage + (preview.AttackerDies ? " 사망" : "") : "");

        static string RejectionText(AttackRejection rejection)
        {
            switch (rejection)
            {
                case AttackRejection.None: return null;
                case AttackRejection.TauntRestricted: return "도발하는 적이 먼저입니다";
                case AttackRejection.NotEligibleThisRound: return "다음 라운드부터 공격합니다";
                case AttackRejection.NoAttacksRemaining: return "남은 공격이 없습니다";
                case AttackRejection.ActionBlocked: return "상태 때문에 공격할 수 없습니다";
                case AttackRejection.InvalidTarget: return "공격할 수 없는 대상입니다";
                default: return "지금은 공격할 수 없습니다";
            }
        }

        /// <summary>화면에 있는 유닛의 칸. 보스 본체도 든다.</summary>
        IEnumerable<(SlotView slot, RectTransform box, bool ally)> Units(BattleScreenSnapshot snap)
        {
            for (int i = 0; i < snap.Allies.Length; i++)
                if (snap.Allies[i].Occupied) yield return (snap.Allies[i], (RectTransform)_allyRow.Find("Ally_" + (i + 1)), true);
            for (int i = 0; i < snap.Enemies.Length; i++)
                if (snap.Enemies[i].Occupied) yield return (snap.Enemies[i], (RectTransform)_enemyRow.Find("Enemy_" + (i + 1)), false);
            if (snap.Boss != null) yield return (snap.Boss, (RectTransform)_bossRow.Find("Boss"), false);
        }

        /// <summary>
        /// 지금 고를 수 있는 것과 없는 것. 값은 고를 수 없는 까닭이고 null이면 고를 수 있다.
        /// 아무것도 고르지 않았으면 공격할 수 있는 아군만 든다 (키보드로 옮겨 갈 곳).
        /// </summary>
        Dictionary<string, string> Candidates(BattleScreenSnapshot snap, CardInputFlow flow, string ally)
        {
            if (flow != null) return flow.Options().ToDictionary(o => o.Key, o => o.Valid ? null : o.Reason);
            if (ally == null) return snap.Allies.Where(a => a.Occupied && a.Readiness == AttackReadiness.Ready).ToDictionary(a => a.UnitId, a => (string)null);
            return Units(snap).Where(u => !u.ally).ToDictionary(u => u.slot.UnitId, u => RejectionText(_session.PreviewAttack(ally, u.slot.UnitId).Rejection));
        }

        void DrawAims(BattleScreenSnapshot snap)
        {
            if (HasSelection) DrawTargets(snap, _flow, _selectedAlly);
            if (_flow != null)
                for (int i = 0; i < _flow.Picks.Count; i++)
                {
                    var picked = Units(snap).FirstOrDefault(u => u.slot.UnitId == _flow.Picks[i].Key);
                    if (picked.box == null)
                    {
                        var card = HandBox(snap, _flow.Picks[i].Key);
                        if (card != null) Mark(card, "Picked", "재료", UiKit.Focused, true);
                        continue;
                    }
                    // 만석에서 희생한 칸이나 앞쪽 재료 칸에 새 아군이 나오면 그 칸이 예약 칸이다 (RD08-S13, RD-09 F07).
                    bool freed = picked.ally && _flow.FreedSlots.Contains(picked.slot.Position);
                    string label = freed ? "희생" : _flow.Picks[i].Step == CardInputStep.Material ? "재료" : null;
                    bool lands = label != null && picked.ally && _flow.LandingSlot == picked.slot.Position;
                    Mark(picked.box, "Picked", label == null ? "선택 " + (i + 1) : label + (lands ? " · 예약" : ""), UiKit.Focused);
                }
            DrawLanding(snap, _flow);
            if (_aim == null) return;
            var aimed = Units(snap).FirstOrDefault(u => u.slot.UnitId == _aim);
            var box = aimed.box != null ? aimed.box : HandBox(snap, _aim);
            if (box == null) return;
            UiKit.Frame(Over(box, "Aim", Color.clear), box.rect.width + 12f, box.rect.height + 12f, 4f, Color.white);
            if (_selectedAlly != null && aimed.box != null) ShowPreview(aimed.slot, aimed.box);
            if (_flow != null && aimed.box != null) ShowHeal(aimed.slot, aimed.box);
        }

        /// <summary>새 아군이 나올 빈 칸 (예약 칸).</summary>
        void DrawLanding(BattleScreenSnapshot snap, CardInputFlow flow)
        {
            if (flow?.LandingSlot == null) return;
            int index = Array.FindIndex(snap.Allies, a => a.Position == flow.LandingSlot.Value && !a.Occupied);
            if (index < 0) return;
            var slot = (RectTransform)_allyRow.Find("Ally_" + (index + 1));
            UiKit.Frame(Over(slot, "SummonSlot", Color.clear), slot.rect.width, slot.rect.height, 7f, Usable);
            Mark(slot, "Reserved", "예약", Usable);
        }

        /// <summary>회복 카드로 고를 아군의 실제 회복량과 넘치는 양 (RV-20-08).</summary>
        void ShowHeal(SlotView ally, RectTransform box)
        {
            var heal = _flow.HealOf(ally.UnitId);
            if (heal == null || !_flow.Options().Any(o => o.Key == ally.UnitId && o.Valid)) return;
            Bubble(box, "HealPreview", "회복 +" + heal.Value.actual + (heal.Value.overflow > 0 ? "\n초과 " + heal.Value.overflow : ""), Usable);
        }

        RectTransform HandBox(BattleScreenSnapshot snap, string key)
        {
            int index = Array.FindIndex(snap.Hand, c => c.InstanceId.ToString() == key);
            return index < 0 ? null : (RectTransform)_handRow.Find("Card_" + (index + 1));
        }

        /// <summary>고를 수 있는 대상은 굵은 테두리와 화살표, 나머지는 어둡게 하고 까닭을 적는다 (DC-UI-BTL-11).</summary>
        void DrawTargets(BattleScreenSnapshot snap, CardInputFlow flow, string ally)
        {
            foreach (var pair in Candidates(snap, flow, ally))
            {
                var unit = Units(snap).FirstOrDefault(u => u.slot.UnitId == pair.Key);
                var box = unit.box != null ? unit.box : HandBox(snap, pair.Key);
                if (box == null) continue;
                if (pair.Value == null)
                {
                    UiKit.Frame(Over(box, "Target", Color.clear), box.rect.width, box.rect.height, 7f, UiKit.Focused);
                    Mark(box, "Arrow", unit.box != null ? "▲" : "▼", UiKit.Focused, unit.box == null);
                }
                else if (flow == null || flow.Picks.All(p => p.Key != pair.Key))
                {
                    // 글자 뒤의 바탕만 어둡게 한다. 글자까지 덮으면 이름·HP·ATK의 대비가 2:1로 떨어진다 (RD-20 §13).
                    var dark = UiKit.Box(box, "Shade", new Color(0f, 0f, 0f, 0.72f), 0f, 0f, box.rect.width, box.rect.height);
                    dark.GetComponent<Image>().raycastTarget = false;
                    dark.SetAsFirstSibling();
                    _shades.Add(dark.gameObject);
                    var shade = Over(box, "NoTarget", Color.clear);
                    var reason = UiKit.Text(shade, "Reason", (unit.box != null ? "고를 수 없음\n" : "") + pair.Value, 21, 0f, 0f, box.rect.width - 12f, 160f);
                    reason.lineSpacing = -30f;
                    // 칸과 손패의 HP·ATK 줄 아래에만 불투명한 띠를 놓는다. 까닭이 길어도 그 줄을 넘지 않는다 (RD-20 §13). 자리가 좁은 손패는 까닭만 적는다.
                    float room = box.rect.height / 2f - (unit.box != null ? 32f : 48f);
                    float high = Mathf.Min(reason.GetPreferredValues(reason.text, box.rect.width - 12f, 0f).y + 8f, room);
                    var strip = UiKit.Box(shade, "ReasonStrip", UiKit.Back, 0f, (high - box.rect.height) / 2f, box.rect.width, high);
                    strip.GetComponent<Image>().raycastTarget = false;
                    reason.rectTransform.SetParent(strip, false);
                    reason.rectTransform.sizeDelta = new Vector2(box.rect.width - 12f, high);
                }
            }
        }

        void ClearAims()
        {
            UiKit.Clear(_aimRow);
            foreach (var shade in _shades)
            {
                if (shade == null) continue;
                shade.SetActive(false);
                Destroy(shade);
            }
            _shades.Clear();
        }

        /// <summary>칸 위에 겹치는 표시. 클릭은 아래 칸이 받는다.</summary>
        RectTransform Over(RectTransform box, string name, Color color)
        {
            Vector2 at = _aimRow.InverseTransformPoint(box.position);
            var over = UiKit.Box(_aimRow, name, color, at.x, at.y, box.rect.width, box.rect.height);
            over.GetComponent<Image>().raycastTarget = false;
            return over;
        }

        /// <summary>칸 바깥에 붙는 짧은 표시. 적 칸 위에는 예고가 있으므로 칸은 아래, 손패는 위에 붙인다.</summary>
        void Mark(RectTransform box, string name, string text, Color color, bool above = false)
        {
            Vector2 at = _aimRow.InverseTransformPoint(box.position);
            float width = Mathf.Max(96f, text.Length * 21f + 12f);
            var mark = UiKit.Box(_aimRow, name, UiKit.Back, at.x, at.y + (box.rect.height / 2f + 19f) * (above ? 1f : -1f), width, 34f);
            mark.GetComponent<Image>().raycastTarget = false;
            UiKit.Text(mark, "Text", text, 21, 0f, 0f, width - 4f, 34f).color = color;
        }

        /// <summary>공격할 아군을 고른 동안 적에 올리면 예상 결과를 보인다 (DC-UI-BTL-12).</summary>
        void ShowPreview(SlotView enemy, RectTransform box, string ally = null)
        {
            UiKit.Clear(_previewRow);
            var preview = _session.PreviewAttack(ally ?? _selectedAlly, enemy.UnitId);
            if (preview == null || preview.Rejection != AttackRejection.None) return;
            Bubble(box, "AttackPreview", PreviewText(preview), preview.AttackerDies ? Warn : UiKit.Focused);
        }

        void Bubble(RectTransform box, string name, string text, Color color)
        {
            UiKit.Clear(_previewRow);
            Vector2 at = _previewRow.InverseTransformPoint(box.position);
            var bubble = UiKit.Box(_previewRow, name, UiKit.Card, at.x, at.y - box.rect.height / 2f - 40f, 196f, 76f);
            bubble.GetComponent<Image>().raycastTarget = false;
            UiKit.Frame(bubble, 196f, 76f, 3f, color);
            UiKit.Text(bubble, "Text", text, 24, 0f, 0f, 188f, 72f);
        }

        /// <summary>칸에 포인터가 드나들 때의 표시와 Alt 상세.</summary>
        void ConnectHover(RectTransform box, SlotView slot, bool ally)
        {
            if (!Official || !slot.Occupied) return;
            var hover = box.gameObject.AddComponent<HoverTip>();
            Action detail = () => ShowDetail(UnitDetail(slot));
            hover.Show = _ =>
            {
                _hovered = detail;
                if (!ally && _selectedAlly != null) ShowPreview(slot, box);
                if (ally && _flow != null) ShowHeal(slot, box);
            };
            hover.Hide = _ => Leave(detail, _previewRow);
            // 카드나 아군을 고른 동안에는 예상 결과가 같은 자리에 뜬다.
            string body = HasSelection ? "" : UnitTip(slot);
            if (body == "" || Tip == null) return;
            Tip(box.gameObject, NameOf(slot.DataId), body);
            foreach (var tip in box.GetComponents<HoverTip>()) tip.Below = true;
        }

        void Leave(Action detail, RectTransform row)
        {
            if (_hovered != detail) return;
            _hovered = null;
            if (row != null) UiKit.Clear(row);
        }

        // ===== 손패 =====

        void DrawOfficialCard(RectTransform box, HandCardView card, int index, int count, bool open)
        {
            bool candidate = PicksHand;
            Line(box, "Cost", "[" + (index < 9 ? index + 1 : 0) + "]  비용 " + card.Cost + (card.IsDiscounted ? " (-" + (card.BaseCost - card.Cost) + ")" : ""), 24, 102f, 42f);
            Line(box, "Name", NameOf(card.CardId), 24, 54f, 66f, 21);
            int defense = card.Type == CardType.Monster ? MonsterFactory.StatsOf(_session.Context.Cards.Get(card.CardId)).defense : 0;
            Line(box, "Kind", RunLabels.CardKind(card.Type, card.Input == CardInputType.Trap) + (defense > 0 ? " · DEF " + defense : ""), 21, 6f, 32f).color = On(box, card.Input == CardInputType.Trap ? Warn : Quiet);
            Cut(UiKit.Text(box, "Effect", CardBrief(card, false), 21, 0f, -46f, 164f, 74f));
            string state = card.Selectable ? "버리기 선택" : card.Playable ? InputHint(card.Input) : BlockedText(card) ?? "사용 불가";
            Line(box, "State", state, 21, -101f, 34f, 21).color = On(box, card.Playable || card.Selectable ? Usable : Warn);
            if (card.Playable && open && !candidate && card.InstanceId != _selectedCard) UiKit.Frame(box, 176f, 248f, 3f, Usable);

            var hover = box.gameObject.AddComponent<HoverTip>();
            Action detail = () => ShowDetail(CardDetail(card));
            hover.Show = _ =>
            {
                _hovered = detail;
                DrawZoom(card, index, count);
            };
            hover.Hide = _ => Leave(detail, _zoomRow);
        }

        /// <summary>지금 손패의 카드도 고를 수 있는 단계인지.</summary>
        bool PicksHand => _flow != null && (_flow.Step == CardInputStep.HandCard || _flow.Step == CardInputStep.Material);

        /// <summary>
        /// 카드 표면의 효과. 몬스터는 능력치가 먼저다. 다 들어가지 않으면 확대와 상세에서 읽는다.
        /// 폭이 좁은 손패 칸은 DEF를 종류 줄에 보인다. 숫자 28인 HP·ATK와 한 줄에 두면 줄이 갈라진다.
        /// </summary>
        string CardBrief(HandCardView card, bool withDefense = true)
        {
            string text = Display.CardDescription(card.CardId);
            if (card.Type != CardType.Monster) return text;
            var (hp, attack, defense) = MonsterFactory.StatsOf(_session.Context.Cards.Get(card.CardId));
            return "HP " + hp + "  ATK " + attack + (withDefense && defense > 0 ? "  DEF " + defense : "") + "\n" + text;
        }

        static string InputHint(CardInputType type)
        {
            switch (type)
            {
                case CardInputType.Enemy: return "적 하나";
                case CardInputType.Ally: return "아군 하나";
                case CardInputType.EnemyAlly: return "적과 아군";
                case CardInputType.OneOrTwoAllies: return "아군 1~2";
                case CardInputType.HandCard: return "손패에서 선택";
                case CardInputType.DiscardCard: return "버린 더미";
                case CardInputType.Token: return "몬스터 선택";
                case CardInputType.AllyElement: return "아군, 원소";
                case CardInputType.Fusion: return "융합 재료";
                case CardInputType.Revive: return "부활 대상";
                case CardInputType.Sacrifice:
                case CardInputType.SacrificeReserve: return "아군 희생";
                case CardInputType.SacrificeEnemy: return "아군 희생, 적";
                case CardInputType.OptionalSacrifice: return "소환 · 희생 가능";
                case CardInputType.Summon: return "소환";
                case CardInputType.Trap: return "바로 설치";
                default: return "바로 사용";
            }
        }

        void DrawZoom(HandCardView card, int index, int count)
        {
            UiKit.Clear(_zoomRow);
            var area = BattleLayout.HandZoom(index, count);
            var box = UiKit.Box(_zoomRow, "HandZoom", UiKit.Card, area.CenterX, area.CenterY, area.Width, area.Height);
            box.GetComponent<Image>().raycastTarget = false;
            UiKit.Frame(box, area.Width, area.Height, 4f, card.Playable ? Usable : Quiet);
            string discount = card.IsDiscounted ? " " + Display.OfficialText("ui.card.discount", ("amount", card.BaseCost - card.Cost)) : "";
            Line(box, "Cost", "비용 " + card.Cost + discount + "  " + RunLabels.CardKind(card.Type, card.Input == CardInputType.Trap), 24, 145f, 42f, 21);
            Line(box, "Name", NameOf(card.CardId), 26, 104f, 44f, 21);
            Cut(UiKit.Text(box, "Effect", CardBrief(card), 21, 0f, -20f, 222f, 202f));
            string blocked = BlockedText(card);
            Line(box, "State", blocked ?? "오른쪽 클릭: 상세", 21, -140f, 34f, 21).color = blocked == null ? Quiet : Warn;
        }

        /// <summary>쓸 수 없는 까닭. 공식 문구 키가 있으면 문구 표에서 읽는다 (RD-20 §6.1). 쓸 수 있으면 null.</summary>
        string BlockedText(HandCardView card) => string.IsNullOrEmpty(card.BlockedReasonKey) ? card.BlockedReason : Display.OfficialText(card.BlockedReasonKey);

        /// <summary>자리를 넘는 뒷부분을 잘라 …로 끝낸다. 전체는 확대나 상세에서 보인다 (§7.7).</summary>
        static void Cut(TMP_Text label)
        {
            label.ForceMeshUpdate();
            if (!label.isTextOverflowing) return;
            string text = label.text;
            int length = label.firstOverflowCharacterIndex > 0 ? Mathf.Min(text.Length, label.firstOverflowCharacterIndex + 1) : text.Length;
            do
            {
                length--;
                label.text = text.Substring(0, length).TrimEnd() + "…";
                label.ForceMeshUpdate();
            } while (length > 1 && label.isTextOverflowing);
        }

        // ===== 고르기 =====

        void Notice(string text)
        {
            _notice = text;
            Refresh();
        }

        void ClickOfficialCard(HandCardView card)
        {
            if (_flow != null && card.InstanceId == _selectedCard)
            {
                ConfirmCard();
                return;
            }
            if (PicksHand)
            {
                PickTarget(card.InstanceId.ToString());
                return;
            }
            if (!card.Playable)
            {
                string blocked = BlockedText(card);
                ShowDetail(CardDetail(card) + (blocked == null ? "" : "\n\n사용할 수 없습니다: " + blocked));
                return;
            }
            if (Can(UiInputRequest.Select) && BeginCard(card.InstanceId)) Refresh();
        }

        bool BeginCard(int instanceId)
        {
            var flow = _session.BeginCard(instanceId);
            if (flow == null) return false;
            ClearSelection();
            _flow = flow;
            _selectedCard = instanceId;
            _selectionState = flow.StepCount == 0 ? UiInputState.CardSelected : UiInputState.TargetSelecting;
            if (OnList(flow.Step)) OpenFlowPicker();
            return true;
        }

        static bool OnList(CardInputStep step) => step == CardInputStep.DiscardCard || step == CardInputStep.Token || step == CardInputStep.Revive
            || step == CardInputStep.Element || step == CardInputStep.Recipe;

        /// <summary>버린 더미, 토큰, 원소, 레시피는 화면에 놓여 있지 않으므로 목록에서 고른다.</summary>
        void OpenFlowPicker()
        {
            var flow = _flow;
            string heading = NameOf(flow.Card.CardId) + (flow.Step == CardInputStep.Token ? ": 소환할 몬스터를 고르세요."
                : flow.Step == CardInputStep.Element ? ": " + NameOf(flow.Picks[0].DataId) + "에게 줄 원소를 고르세요."
                : flow.Step == CardInputStep.Recipe ? ": 레시피를 고르세요. (비용 " + flow.Card.Cost + ")\n결과 몬스터는 재료의 강화와 상태를 이어받지 않습니다."
                : flow.Step == CardInputStep.Revive ? ": 부활할 몬스터를 고르세요. (빈 칸 " + _session.Capture().Allies.Count(a => !a.Occupied) + ")\n"
                    + ((int)flow.LandingSlot + 1) + "번 칸에 최대 HP로 새로 나옵니다. 이전 강화와 상태는 없습니다."
                : ": 버린 더미에서 가져올 카드를 고르세요.");
            // 원소와 레시피는 고를 수 없는 것도 까닭과 함께 보인다.
            bool all = flow.Step == CardInputStep.Element || flow.Step == CardInputStep.Recipe;
            bool more = flow.Step == CardInputStep.Recipe;
            ShowPicker(heading, "CardChoices", flow.Options().Where(o => all || o.Valid).Select(o => new PickerItem("CardChoice_" + o.Key, ChoiceText(o),
                () => flow.Pick(o.Key) && (more || _session.TryPlay(flow)), o.Valid, more)).ToArray(), more ? 94f : 64f);
            var first = _reviveScroll.GetComponentsInChildren<Button>().FirstOrDefault(b => b.interactable);
            if (first != null) UiKit.Focus(first);
        }

        string ChoiceText(CardInputOption option)
        {
            string form = option.DataId == null ? "" : NameOf(option.DataId);
            if (option.Form != null) form += " · HP " + option.Form.Hp + " · ATK " + option.Form.Attack + " · DEF " + option.Form.Defense;
            if (option.Element.HasValue)
                return ElementName(option.Element.Value) + ": " + (!option.Valid ? option.Reason : option.Form != null ? form : GainText(option.Gain.Value));
            if (option.Materials == null) return form;
            return form + "\n" + (option.Valid ? "재료: " + string.Join(" + ", option.Materials.Select(NameOf))
                : option.Missing.Count > 0 ? "재료 없음: " + string.Join(", ", option.Missing.Select(NameOf)) : option.Reason);
        }

        static string ElementName(ElementKind element) =>
            element == ElementKind.Fire ? "불" : element == ElementKind.Water ? "물" : element == ElementKind.Wind ? "바람" : "땅";

        static string GainText((int attack, int defense, int shield) gain) => string.Join(" · ", new[]
            { gain.attack > 0 ? "ATK +" + gain.attack : null, gain.defense > 0 ? "DEF +" + gain.defense : null, gain.shield > 0 ? "보호막 " + gain.shield : null }.Where(t => t != null));

        void PickTarget(string key)
        {
            if (_flow.Picks.Count > 0 && _flow.Picks[_flow.Picks.Count - 1].Key == key)
            {
                if (!Can(UiInputRequest.CancelSelection)) return;
                _flow.Undo();
                Refresh();
                return;
            }
            var option = _flow.Options().FirstOrDefault(o => o.Key == key);
            if (option == null || !option.Valid)
            {
                Notice(option == null ? SelectionText(_session.Capture()) : option.Reason + ".");
                return;
            }
            if (!Can(UiInputRequest.ConfirmSelection) || !_flow.Pick(key)) return;
            _aim = null;
            // 선택 희생은 몇 마리를 골랐든 확정을 따로 받는다 (유형 15).
            if (_flow.Step == CardInputStep.Confirm && _flow.Type != CardInputType.OptionalSacrifice)
            {
                ConfirmCard();
                return;
            }
            Refresh();
            if (OnList(_flow.Step)) OpenFlowPicker();
        }

        /// <summary>모은 선택으로 카드를 한 번 쓴다. 아직 고를 것이 남았으면 아무 일도 없다.</summary>
        void ConfirmCard()
        {
            var flow = _flow;
            if (flow == null || !flow.Ready || Dropped(Submit(UiInputRequest.ConfirmSelection, () => _session.TryPlay(flow)))) return;
            ClearSelection();
            Refresh();
        }

        void ClickOfficialAlly(SlotView slot)
        {
            if (_flow != null)
            {
                if (Summons(_flow) && _flow.Ready && !slot.Occupied) ConfirmCard();
                else if (slot.Occupied && _flow.StepCount > 0) PickTarget(slot.UnitId);
                return;
            }
            if (!slot.Occupied) return;
            if (_selectedAlly == slot.UnitId)
            {
                CancelSelection();
                return;
            }
            if (_selectedAlly != null)
            {
                Notice("적을 고르거나 취소하세요.");
                return;
            }
            if (!Can(UiInputRequest.Select)) return;
            SelectAlly(slot.UnitId);
            Refresh();
        }

        void SelectAlly(string unitId)
        {
            ClearSelection();
            _selectedAlly = unitId;
            _selectionState = UiInputState.TargetSelecting;
        }

        void ClickOfficialEnemy(SlotView slot)
        {
            if (_flow != null)
            {
                if (_flow.StepCount > 0) PickTarget(slot.UnitId);
                return;
            }
            if (_selectedAlly != null) AttackWith(slot.UnitId);
        }

        /// <summary>고른 아군으로 직접 공격한다. 공격할 수 없으면 까닭을 알리고 선택은 그대로 둔다.</summary>
        void AttackWith(string enemyId)
        {
            string ally = _selectedAlly;
            var preview = _session.PreviewAttack(ally, enemyId);
            if (preview == null) return;
            if (preview.Rejection != AttackRejection.None)
            {
                Notice(RejectionText(preview.Rejection) + ".");
                return;
            }
            if (Dropped(Submit(UiInputRequest.ConfirmSelection, () => _session.TryAttack(ally, enemyId)))) return;
            ClearSelection();
            Refresh();
        }

        // ===== 드래그 =====

        /// <summary>끄는 동안 놓을 수 있는 곳을 보인다. 다시 그리면 끌던 것이 사라지므로 겹치는 표시만 쓴다.</summary>
        internal void DragStarted(int cardInstance, string unitId)
        {
            if (!Official || Blocked() || _modal) return;
            UiKit.Clear(_zoomRow);
            ClearAims();
            var snap = _session.Capture();
            if (cardInstance < 0)
            {
                if (!string.IsNullOrEmpty(unitId)) DrawTargets(snap, null, unitId);
                return;
            }
            var flow = _session.BeginCard(cardInstance);
            if (flow == null) return;
            if (flow.Type != CardInputType.Summon) DrawTargets(snap, flow, null);
            DrawLanding(snap, flow);
        }

        internal void DragEnded()
        {
            if (!Official) return;
            ClearAims();
            if (_session.Capture().Choice == BattleChoiceMode.None) DrawAims(_session.Capture());
        }

        /// <summary>끌어다 놓기는 고르고 확정하는 것과 같은 명령이다 (DC-UI-BTL-13). 다른 것을 고르는 중이면 받지 않는다.</summary>
        internal void DropOfficial(string targetUnit, bool allySlot, int cardInstance, string unitId)
        {
            if (Blocked() || _modal || _session.Context.Outcome != BattleOutcome.None) return;
            bool picked = cardInstance >= 0 ? cardInstance == _selectedCard : unitId != null && unitId == _selectedAlly;
            if (!picked && (HasSelection || !Can(UiInputRequest.Progress))) return;
            if (cardInstance < 0)
            {
                if (string.IsNullOrEmpty(unitId) || allySlot || targetUnit == null) return;
                if (!picked) SelectAlly(unitId);
                AttackWith(targetUnit);
                if (!picked && _selectedAlly != null) DropSelection();
                return;
            }
            if (!picked && !BeginCard(cardInstance)) return;
            if (_modal) return;
            if (_flow.Type == CardInputType.Summon && (!allySlot || targetUnit != null) && _flow.Step == CardInputStep.Confirm)
            {
                if (!picked) DropSelection();
                return;
            }
            if (_flow.StepCount == 0 || Summons(_flow) && allySlot && targetUnit == null && _flow.Ready) ConfirmCard();
            else if (targetUnit != null && _flow.Options().Any(o => o.Key == targetUnit && o.Valid)) PickTarget(targetUnit);
            else if (Summons(_flow) && allySlot || PicksHand) Refresh();
            else if (!picked) DropSelection();
        }

        void DropSelection()
        {
            string notice = _notice;
            ClearSelection();
            _notice = notice;
            Refresh();
        }

        // ===== 키보드 =====

        /// <summary>대상 이동·확정·자동 공격·상세 키. 처리했으면 true.</summary>
        bool ReadOfficialKeys(Keyboard keys)
        {
            if (!Official) return false;
            if ((keys.leftAltKey.wasPressedThisFrame || keys.rightAltKey.wasPressedThisFrame) && _hovered != null && Can(UiInputRequest.Inspect))
            {
                _hovered();
                return true;
            }
            if (keys.aKey.wasPressedThisFrame && Can(UiInputRequest.Progress))
            {
                StartAutoAttack();
                return true;
            }
            int move = keys.rightArrowKey.wasPressedThisFrame || keys.downArrowKey.wasPressedThisFrame
                || keys.tabKey.wasPressedThisFrame && !keys.shiftKey.isPressed ? 1
                : keys.leftArrowKey.wasPressedThisFrame || keys.upArrowKey.wasPressedThisFrame || keys.tabKey.wasPressedThisFrame ? -1 : 0;
            if (move != 0 && Can(HasSelection ? UiInputRequest.ConfirmSelection : UiInputRequest.Select))
            {
                var keysOf = Candidates(_session.Capture(), _flow, _selectedAlly).Where(c => c.Value == null).Select(c => c.Key).ToList();
                if (keysOf.Count == 0) return true;
                int at = keysOf.IndexOf(_aim);
                _aim = keysOf[at < 0 ? move > 0 ? 0 : keysOf.Count - 1 : (at + move + keysOf.Count) % keysOf.Count];
                Refresh();
                return true;
            }
            if (!keys.enterKey.wasPressedThisFrame && !keys.numpadEnterKey.wasPressedThisFrame) return false;
            if (_aim == null) ConfirmCard();
            else if (_flow != null) PickTarget(_aim);
            else if (_selectedAlly != null) AttackWith(_aim);
            else if (Can(UiInputRequest.Select))
            {
                SelectAlly(_aim);
                Refresh();
            }
            return true;
        }

        // ===== 전체 자동 공격 (DC-BTL-02) =====

        void StartAutoAttack()
        {
            if (!Official || _modal) return;
            var stop = _session.NextAutoAttack(null).Stop;
            if (stop != AutoAttackStop.None)
            {
                Notice(AutoReason(stop));
                return;
            }
            if (!_gate.BeginAutoAttack(_owner)) return;
            _autoActive = true;
            _autoPrevious = null;
            _autoNext = 0f;
            _autoCount = 0;
            _aim = null;
            Refresh();
        }

        /// <summary>한 번에 공격 하나. 공격이 정착하고 화면을 맞춘 뒤에만 중지 요청과 다음 공격을 본다.</summary>
        void RunAutoAttack()
        {
            if (!_autoActive) return;
            if (!_gate.AutoAttackRunning)
            {
                _autoActive = false;
                return;
            }
            if (_gate.AutoAttackStopRequested)
            {
                StopAutoAttack("자동 공격을 멈췄습니다.");
                return;
            }
            if (Time.unscaledTime < _autoNext) return;
            if (_autoCount++ >= BattleLimits.MaxExecutePerProcess)
            {
                Debug.LogError("자동 공격이 " + BattleLimits.MaxExecutePerProcess + "회를 넘어 멈췄습니다.", this);
                StopAutoAttack("자동 공격을 멈췄습니다.");
                return;
            }
            var step = new AutoAttackStep();
            bool ran = false;
            try
            {
                ran = _gate.RunAutoAttackStep(_owner, () =>
                {
                    step = _session.StepAutoAttack(_autoPrevious);
                    return step.Stop == AutoAttackStop.None;
                });
            }
            catch (Exception ex)
            {
                Debug.LogException(ex, this);
            }
            if (ran)
            {
                _autoPrevious = step.Attacker.UnitId;
                _autoNext = Time.unscaledTime + AutoAttackGap;
                Refresh();
                // 마지막 공격이었으면 기다리지 않고 바로 끝낸다.
                step = _session.NextAutoAttack(_autoPrevious);
                if (step.Stop == AutoAttackStop.None) return;
            }
            StopAutoAttack(step.Stop == AutoAttackStop.NoTarget ? AutoReason(step.Stop) : null);
        }

        void StopAutoAttack(string notice)
        {
            _autoActive = false;
            _gate.EndAutoAttack(_owner);
            Notice(notice);
        }
    }
}
