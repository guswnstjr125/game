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
    /// <summary>카드 목록 창의 한 장. 고를 수 없으면 <see cref="Blocked"/>에 이유가 있다.</summary>
    sealed class CardListItem
    {
        internal int Key;
        internal string CardId;
        internal string Note;
        internal string Blocked;
    }

    /// <summary>카드 고르기 조건과 결과. 후보와 적격은 부르는 쪽이 Core 조회 결과로 채운다.</summary>
    sealed class CardListPick
    {
        internal int Min = 1;
        internal int Max = 1;
        internal string Accept = "확정";
        internal Action<IReadOnlyList<int>> Done;
        /// <summary>false면 닫기 버튼과 <c>Esc</c>가 없다.</summary>
        internal bool CanCancel = true;
        internal Action Cancelled;
    }

    /// <summary>카드 조회·선택(POP-02)과 층 이동(OVL-01) 창 (IMP-055). 런 상태를 바꾸지 않는다.</summary>
    public sealed partial class RunScreenController
    {
        const int CardColumns = 5;
        const float FloorMoveSeconds = 2.5f;

        RectTransform _cardsRoot;
        RectTransform _floorRoot;
        ScrollRect _cardsScroll;
        readonly List<int> _picked = new List<int>();
        CardListPick _pick;
        IReadOnlyList<CardListItem> _cards;
        string _cardsTitle;
        Selectable _beforeCards;
        float _floorUntil;

        /// <summary>영구 런 덱을 얻은 순서로 보인다. 조회만 한다.</summary>
        internal void OpenDeck()
        {
            var run = View?.Run;
            if (run != null) OpenCards("런 덱 " + run.Deck.Count + "장", run.Deck.Select(c => new CardListItem { Key = c.InstanceId, CardId = c.CardId }).ToList());
        }

        internal void OpenCards(string title, IReadOnlyList<CardListItem> cards, CardListPick pick = null)
        {
            if (Busy || Error != null || Shown(_cardsRoot)) return;
            var selected = EventSystem.current == null ? null : EventSystem.current.currentSelectedGameObject;
            _beforeCards = selected == null ? null : selected.GetComponent<Selectable>();
            _cardsTitle = title;
            _cards = cards;
            _pick = pick;
            _picked.Clear();
            _cardsRoot.gameObject.SetActive(true);
            DrawCards(null, 1f);
        }

        void DrawCards(string focus, float scroll)
        {
            UiKit.Clear(_cardsRoot);
            var panel = Dialog(_cardsRoot, 1760f, 980f, _cardsTitle + (_pick == null ? "" : "    " + _picked.Count + "/" + _pick.Max));
            var content = UiKit.Scroll(panel, "CardScroll", 0f, 15f, 1700f, 740f, Mathf.Max(740f, Mathf.Ceil(_cards.Count / (float)CardColumns) * 190f), out _cardsScroll);
            if (_cards.Count == 0) UiKit.Text(panel, "NoCards", "카드가 없습니다", 30, 0f, 20f, 900f, 60f);
            float top = content.rect.height / 2f - 95f;
            for (int i = 0; i < _cards.Count; i++)
            {
                var item = _cards[i];
                bool picked = _picked.Contains(item.Key);
                string text = _display.NameOf(item.CardId) + "\n" + RunLabels.Card(Official.Cards.Get(item.CardId))
                    + (item.Blocked != null ? "\n" + item.Blocked : item.Note != null ? "\n" + item.Note : "");
                var card = UiKit.Button(content, "Card_" + item.Key, text, (i % CardColumns - (CardColumns - 1) / 2f) * 334f, top - i / CardColumns * 190f, 320f, 172f,
                    () => ToggleCard(item), 24, _pick == null ? (Action)null : ConfirmCards);
                if (picked) UiKit.Frame(card.transform, 320f, 172f, 6f, UiKit.Focused);
                if (item.Blocked != null) card.GetComponent<Image>().color = new Color(0.6f, 0.6f, 0.6f, 1f);
                Tip(card.gameObject, _display.NameOf(item.CardId), _display.CardDescription(item.CardId));
            }
            Button first = null;
            if (_pick == null || _pick.CanCancel) first = UiKit.Button(panel, "CardsClose", _pick == null ? "닫기" : "취소", _pick == null ? 0f : -200f, -430f, 340f, 64f, CloseCards);
            if (_pick != null)
            {
                var accept = UiKit.Button(panel, "CardsAccept", _pick.Accept, _pick.CanCancel ? 200f : 0f, -430f, 340f, 64f, ConfirmCards);
                accept.interactable = _picked.Count >= _pick.Min && _picked.Count <= _pick.Max;
            }
            UiKit.Contain(_cardsRoot);
            _cardsScroll.verticalNormalizedPosition = scroll;
            var buttons = _cardsRoot.GetComponentsInChildren<Button>();
            UiKit.Focus(buttons.FirstOrDefault(b => b.name == focus) ?? (_cards.Count > 0 ? buttons.First(b => b.name.StartsWith("Card_", StringComparison.Ordinal)) : first));
        }

        void ToggleCard(CardListItem item)
        {
            if (_pick == null || item.Blocked != null) return;
            if (!_picked.Remove(item.Key))
            {
                // 1장만 고르는 창에서는 다른 카드를 누르면 바로 바뀐다.
                if (_pick.Max == 1) _picked.Clear();
                if (_picked.Count >= _pick.Max) return;
                _picked.Add(item.Key);
            }
            DrawCards("Card_" + item.Key, _cardsScroll.verticalNormalizedPosition);
        }

        void ConfirmCards()
        {
            if (_pick == null || _picked.Count < _pick.Min || _picked.Count > _pick.Max) return;
            var done = _pick.Done;
            var keys = _picked.ToList();
            HideCards();
            done(keys);
        }

        internal void CloseCards()
        {
            if (!Shown(_cardsRoot) || (_pick != null && !_pick.CanCancel)) return;
            var cancelled = _pick?.Cancelled;
            HideCards();
            cancelled?.Invoke();
        }

        void HideCards()
        {
            if (!Shown(_cardsRoot)) return;
            _pick = null;
            _cardsRoot.gameObject.SetActive(false);
            if (_beforeCards != null && _beforeCards.isActiveAndEnabled) UiKit.Focus(_beforeCards);
            else FocusTopLayer();
        }

        void ReadCardKeys(Keyboard keys)
        {
            var now = EventSystem.current == null ? null : EventSystem.current.currentSelectedGameObject;
            if (now != null && now.transform.IsChildOf(_cardsScroll.content))
            {
                if (keys.spaceKey.wasPressedThisFrame) { now.GetComponent<Button>().onClick.Invoke(); return; }
                Reveal((RectTransform)now.transform);
            }
            ReadModalKeys(_cardsRoot);
        }

        /// <summary>초점이 간 카드가 창 밖에 있으면 보이게 옮긴다.</summary>
        void Reveal(RectTransform card)
        {
            var view = _cardsScroll.viewport;
            float room = _cardsScroll.content.rect.height - view.rect.height;
            if (room <= 0f || _cardsScroll.velocity.sqrMagnitude > 1f) return;
            float y = view.InverseTransformPoint(card.position).y, limit = view.rect.height / 2f - card.rect.height / 2f - 4f;
            float over = y > limit ? y - limit : y < -limit ? y + limit : 0f;
            if (over != 0f && _revealed != card) _cardsScroll.verticalNormalizedPosition = Mathf.Clamp01(_cardsScroll.verticalNormalizedPosition + over / room);
            _revealed = card;
        }

        RectTransform _revealed;

        // ===== 층 이동 (OVL-01) =====

        void ShowFloorMove()
        {
            var move = View?.Completion;
            if (move == null || !move.FloorTransitioned || View.LeftFloor == null || View.Screen != RunScreen.Map) return;
            var left = View.LeftFloor;
            UiKit.Clear(_floorRoot);
            UiKit.Text(_floorRoot, "FloorMoveTitle", _display.OfficialText("ui.floor.moved", ("completed", move.CompletedFloor), ("next", move.NextFloor), ("name", FloorName(move.NextFloor))), 54, 0f, 130f, 1500f, 90f);
            UiKit.Text(_floorRoot, "FloorMoveIntro", _display.OfficialText("floor." + move.NextFloor + ".intro"), 28, 0f, 40f, 1500f, 60f);
            UiKit.Text(_floorRoot, "FloorMoveHp", _display.OfficialText("ui.floor.hp", ("hp", move.CurrentHpBefore), ("max", move.MaxHpBefore), ("hp_after", move.CurrentHpAfter), ("max_after", move.MaxHpAfter)), 34, 0f, -50f, 1500f, 60f);
            int buffs = left.NodeBuffs.Count, debuffs = left.FloorDebuffs.Count;
            UiKit.Text(_floorRoot, "FloorMoveEffects", buffs + debuffs == 0 ? "사라진 버프와 디버프가 없습니다" : "노드 버프 " + buffs + "개, 층 디버프 " + debuffs + "개가 사라졌습니다",
                28, 0f, -115f, 1500f, 50f);
            _floorRoot.gameObject.SetActive(true);
            _floorUntil = Time.unscaledTime + FloorMoveSeconds;
        }

        void TickFloorMove()
        {
            if (!Shown(_floorRoot) || Time.unscaledTime < _floorUntil) return;
            _floorRoot.gameObject.SetActive(false);
            FocusTopLayer();
        }

        internal string FloorName(int floor) => _display.OfficialText("floor." + floor + ".name");

        void BuildCardLayers()
        {
            _cardsRoot = Layer("CardList", 74, new Color(0f, 0f, 0f, 0.7f));
            _floorRoot = Layer("FloorMove", 85, UiKit.Back);
        }
    }
}
