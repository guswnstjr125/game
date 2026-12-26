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
            UiKit.Clear(_aimRow);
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
                    case CardInputStep.Token: return name + "소환할 몬스터를 고르세요.";
                }
                if (_flow.Type != CardInputType.Summon) return name + "확정하면 사용합니다.";
                return name + "확정하면 " + (Array.FindIndex(snap.Allies, a => !a.Occupied) + 1) + "번 칸에 소환합니다.";
            }
            if (_selectedAlly == null) return null;
            var ally = snap.Allies.FirstOrDefault(a => a.UnitId == _selectedAlly);
            if (ally == null) return null;
            return NameOf(ally.DataId) + ": " + (ally.Readiness == AttackReadiness.Ready ? "공격할 적을 고르세요." : ally.Readiness == AttackReadiness.Waiting
                ? "다음 라운드부터 공격합니다." : ally.Readiness == AttackReadiness.Blocked ? "상태 때문에 공격할 수 없습니다." : "이번 라운드 공격을 다 썼습니다.");
        }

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
                    if (picked.box != null) Mark(picked.box, "Picked", "선택 " + (i + 1), UiKit.Focused);
                }
            if (_aim == null) return;
            var aimed = Units(snap).FirstOrDefault(u => u.slot.UnitId == _aim);
            var box = aimed.box != null ? aimed.box : HandBox(snap, _aim);
            if (box == null) return;
            UiKit.Frame(Over(box, "Aim", Color.clear), box.rect.width + 12f, box.rect.height + 12f, 4f, Color.white);
            if (_selectedAlly != null && aimed.box != null) ShowPreview(aimed.slot, aimed.box);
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
                    var shade = Over(box, "NoTarget", new Color(0f, 0f, 0f, 0.72f));
                    UiKit.Text(shade, "Reason", "고를 수 없음\n" + pair.Value, 21, 0f, 0f, box.rect.width - 12f, 160f);
                }
            }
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
            var mark = UiKit.Box(_aimRow, name, UiKit.Back, at.x, at.y + (box.rect.height / 2f + 19f) * (above ? 1f : -1f), 96f, 34f);
            mark.GetComponent<Image>().raycastTarget = false;
            UiKit.Text(mark, "Text", text, 21, 0f, 0f, 92f, 34f).color = color;
        }

        /// <summary>공격할 아군을 고른 동안 적에 올리면 예상 결과를 보인다 (DC-UI-BTL-12).</summary>
        void ShowPreview(SlotView enemy, RectTransform box, string ally = null)
        {
            UiKit.Clear(_previewRow);
            var preview = _session.PreviewAttack(ally ?? _selectedAlly, enemy.UnitId);
            if (preview == null || preview.Rejection != AttackRejection.None) return;
            Vector2 at = _previewRow.InverseTransformPoint(box.position);
            var bubble = UiKit.Box(_previewRow, "AttackPreview", UiKit.Card, at.x, at.y - box.rect.height / 2f - 40f, 196f, 76f);
            bubble.GetComponent<Image>().raycastTarget = false;
            UiKit.Frame(bubble, 196f, 76f, 3f, preview.AttackerDies ? Warn : UiKit.Focused);
            UiKit.Text(bubble, "Text", PreviewText(preview), 24, 0f, 0f, 188f, 72f);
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
            };
            hover.Hide = _ => Leave(detail, ally ? null : _previewRow);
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
            bool candidate = _flow != null && _flow.Step == CardInputStep.HandCard;
            Line(box, "Cost", "[" + (index < 9 ? index + 1 : 0) + "]  비용 " + card.Cost, 24, 102f, 36f);
            Line(box, "Name", NameOf(card.CardId) + (card.Upgraded ? " 강화" : ""), 24, 54f, 66f, 21);
            Line(box, "Kind", RunLabels.CardKind(card.Type), 21, 6f, 32f).color = Quiet;
            Cut(UiKit.Text(box, "Effect", CardBrief(card), 21, 0f, -42f, 164f, 66f));
            string state = card.Selectable ? "버리기 선택" : card.Playable ? InputHint(card.Input) : card.BlockedReason ?? "사용 불가";
            Line(box, "State", state, 21, -101f, 34f, 21).color = card.Playable || card.Selectable ? Usable : Warn;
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

        /// <summary>카드 표면의 효과. 몬스터는 능력치가 먼저다. 다 들어가지 않으면 확대와 상세에서 읽는다.</summary>
        string CardBrief(HandCardView card)
        {
            string text = Display.CardDescription(card.CardId);
            if (card.Type != CardType.Monster) return text;
            var def = _session.Context.Cards.Get(card.CardId);
            return "HP " + (card.Upgraded ? def.UpHp ?? def.Hp : def.Hp) + "  ATK " + (card.Upgraded ? def.UpAtk ?? def.Atk : def.Atk)
                + (def.Def > 0 || def.UpDef > 0 ? "  DEF " + (card.Upgraded ? def.UpDef ?? def.Def : def.Def) : "") + "\n" + text;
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
                case CardInputType.Summon: return "소환";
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
            Line(box, "Cost", "비용 " + card.Cost + "  " + RunLabels.CardKind(card.Type), 24, 145f, 36f, 21);
            Line(box, "Name", NameOf(card.CardId) + (card.Upgraded ? " 강화" : ""), 26, 104f, 44f, 21);
            Cut(UiKit.Text(box, "Effect", CardBrief(card), 21, 0f, -16f, 222f, 192f));
            Line(box, "State", card.BlockedReason ?? "오른쪽 클릭: 상세", 21, -140f, 34f, 21).color = card.BlockedReason == null ? Quiet : Warn;
        }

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
            if (_flow != null && _flow.Step == CardInputStep.HandCard)
            {
                PickTarget(card.InstanceId.ToString());
                return;
            }
            if (!card.Playable)
            {
                ShowDetail(CardDetail(card) + (card.BlockedReason == null ? "" : "\n\n사용할 수 없습니다: " + card.BlockedReason));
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
            if (flow.Step == CardInputStep.DiscardCard || flow.Step == CardInputStep.Token) OpenFlowPicker();
            return true;
        }

        /// <summary>버린 더미와 토큰은 화면에 놓여 있지 않으므로 목록에서 고른다.</summary>
        void OpenFlowPicker()
        {
            var flow = _flow;
            string heading = NameOf(flow.Card.CardId) + (flow.Step == CardInputStep.Token ? ": 소환할 몬스터를 고르세요." : ": 버린 더미에서 가져올 카드를 고르세요.");
            ShowPicker(heading, "CardChoices", flow.Options().Where(o => o.Valid).Select(o => new PickerItem("CardChoice_" + o.Key, NameOf(o.DataId),
                () => flow.Pick(o.Key) && _session.TryPlay(flow))).ToArray());
            var first = _reviveScroll.GetComponentInChildren<Button>();
            if (first != null) UiKit.Focus(first);
        }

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
            if (_flow.Step == CardInputStep.Confirm) ConfirmCard();
            else Refresh();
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
                if (_flow.Type == CardInputType.Summon && _flow.Step == CardInputStep.Confirm && !slot.Occupied) ConfirmCard();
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
            UiKit.Clear(_aimRow);
            var snap = _session.Capture();
            if (cardInstance < 0)
            {
                if (!string.IsNullOrEmpty(unitId)) DrawTargets(snap, null, unitId);
                return;
            }
            var flow = _session.BeginCard(cardInstance);
            if (flow == null) return;
            int free = Array.FindIndex(snap.Allies, a => !a.Occupied);
            if (flow.Type != CardInputType.Summon) DrawTargets(snap, flow, null);
            else if (free >= 0)
            {
                var slot = (RectTransform)_allyRow.Find("Ally_" + (free + 1));
                UiKit.Frame(Over(slot, "SummonSlot", Color.clear), slot.rect.width, slot.rect.height, 7f, UiKit.Focused);
                Mark(slot, "Arrow", "▲", UiKit.Focused);
            }
        }

        internal void DragEnded()
        {
            if (!Official) return;
            UiKit.Clear(_aimRow);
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
            if (_flow.StepCount == 0) ConfirmCard();
            else if (targetUnit != null && _flow.Options().Any(o => o.Key == targetUnit && o.Valid)) PickTarget(targetUnit);
            else if (_flow.Type == CardInputType.Summon && allySlot || _flow.Step == CardInputStep.HandCard) Refresh();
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
