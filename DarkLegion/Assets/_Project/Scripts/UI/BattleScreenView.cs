using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace DarkLegion.UI
{
    /// <summary>
    /// 1층 노드 1 전투 화면 (`37` §2.1·§3). 규칙은 <see cref="BattleScreenSession"/>만 부른다.
    /// 글자는 uGUI Text다. 한글 폰트가 OS에 있으면 그걸 쓰고, 없으면 카드 ID가 남는다.
    ///</summary>
    public sealed class BattleScreenView : MonoBehaviour
    {
        BattleScreenSession _session;
        GameData _data;
        readonly Dictionary<string, string> _names = new Dictionary<string, string>();
        readonly Dictionary<string, string> _cardText = new Dictionary<string, string>();
        Font _font;
        Sprite _white;
        int _selectedCard = -1;
        string _selectedAlly;
        int _fuseA = -1;
        int _fuseB = -1;
        int _shownTip = -1;
        bool _modal;
        RectTransform _allyRow;
        RectTransform _enemyRow;
        RectTransform _handRow;
        Text _top;
        Text _resources;
        Text _tutorial;
        Text _outcome;
        Button _endTurn;
        Button _sacrifice;
        Button _fusion;
        RectTransform _modalRoot;
        RectTransform _modalBackdrop;
        Button _modalConfirm;
        Text _modalText;
        RectTransform _reviveScroll;
        Button _resultButton;
        GameObject _canvasGo;
        GameObject _eventsGo;
        BattleScreenSession _attached;
        GameData _attachedData;
        Action _onResult;
        internal Action OnBattleFinished;
        internal Action OpenPause;
        internal Func<bool> InputBlocked;

        /// <summary>전투 화면 입력을 받지 않는 상태: 세션 없음 또는 맵 화면의 차단(일시정지·설정·오류 등). 클릭·버튼·키·드래그가 같은 판정을 쓴다 (FIX-QA-01).</summary>
        bool Blocked() => _session == null || InputBlocked?.Invoke() == true;

        Action Guarded(Action action) => () => { if (!Blocked()) action(); };

        /// <summary>
        /// 일시정지 차단 사유를 세션에 걸거나 푼다 (RD-02 §3·§7, FIX-QA-01). 소유자는 맵 화면의 일시정지 메뉴다.
        /// 일시정지 전의 선택은 지우지 않는다. 재개하면 최신 스냅숏으로 다시 그려 후보를 재검증한다 (RD-02 §6.1).
        /// </summary>
        internal void SetPaused(bool paused)
        {
            if (_session == null) return;
            if (paused)
            {
                _session.Pause();
                return;
            }
            _session.Resume();
            Refresh();
        }

        /// <summary>
        /// 맵 화면이 만든 전투를 이어받는다 (Start 전에 호출). 전투가 끝나면 "결과 보기" 버튼이 나오고 누르면 onResult를 부른다.
        /// 호출하지 않으면 기존대로 1층 노드 1 전투를 스스로 만든다.
        /// </summary>
        internal void Attach(BattleScreenSession session, GameData data, Action onResult)
        {
            _attached = session;
            _attachedData = data;
            _onResult = onResult;
        }

        void OnEnable()
        {
            if (_canvasGo != null) _canvasGo.SetActive(true);
        }

        void OnDisable()
        {
            if (_canvasGo != null) _canvasGo.SetActive(false);
        }

        void OnDestroy()
        {
            if (_canvasGo != null) Destroy(_canvasGo);
            if (_eventsGo != null) Destroy(_eventsGo);
        }

        void Start()
        {
            _font = LoadFont();
            _white = White();
            BuildChrome();
            if (_attached != null)
            {
                _data = _attachedData;
                RememberNames(_data);
                _session = _attached;
                Refresh();
                return;
            }
            try
            {
                _data = LoadData();
                RememberNames(_data);
                var loaded = GameDataLoader.Load(_data);
                _session = BattleScreenSession.StartFirstNecBattle(loaded, DateTime.UtcNow.Ticks, tutorialEnabled: true);
                Refresh();
            }
            catch (Exception ex)
            {
                _top.text = "전투 데이터를 읽지 못했습니다. " + ex.Message;
            }
        }

        void Update()
        {
            if (Blocked()) return;
            var before = _session.TutorialStep;
            if (before == 4 || before == 5) _session.AdvanceTipClock(Time.unscaledDeltaTime);
            var keys = Keyboard.current;
            if (keys != null) ReadKeys(keys);
            if (_session.TutorialStep != _shownTip) Refresh();
        }

        void LateUpdate()
        {
            DragSource.SkipClick = false;
        }

        void ReadKeys(Keyboard keys)
        {
            if (keys.escapeKey.wasPressedThisFrame)
            {
                if (_modal) CloseModal();
                else if (_selectedCard >= 0 || _selectedAlly != null) ClearSelection();
                else if (_session.Context.Outcome == BattleOutcome.None)
                {
                    OpenPause?.Invoke();
                    return;
                }
                Refresh();
                return;
            }
            if (_modal || _session.Context.Outcome != BattleOutcome.None) return;
            if (keys.spaceKey.wasPressedThisFrame && _session.Allows(BattleScreenInput.EndTurn))
            {
                _session.TryEndTurn();
                Refresh();
                return;
            }
            if (keys.sKey.wasPressedThisFrame) OpenSacrifice();
            if (keys.fKey.wasPressedThisFrame) OpenFusion();
            if (keys.dKey.wasPressedThisFrame) ShowPile("덱", _session.Capture().DrawPile);
            var digits = new[]
            {
                Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4, Key.Digit5,
                Key.Digit6, Key.Digit7, Key.Digit8, Key.Digit9, Key.Digit0
            };
            var snapshot = _session.Capture();
            var hand = snapshot.Hand;
            for (int i = 0; i < digits.Length && i < hand.Length; i++)
            {
                if (keys[digits[i]].wasPressedThisFrame) ClickCard(hand[i], snapshot.ChoiceRequestId);
            }
        }

        public void DropOn(SlotPosition position, bool allySlot, int cardInstance, string unitId)
        {
            if (Blocked() || _modal || _session.Context.Outcome != BattleOutcome.None) return;
            if (cardInstance >= 0 && allySlot)
            {
                var card = _session.Capture().Hand.FirstOrDefault(c => c.InstanceId == cardInstance);
                if (card != null && card.Type == CardType.Monster) _session.TrySummon(cardInstance, position);
            }
            else if (!string.IsNullOrEmpty(unitId) && allySlot)
            {
                _session.TryMove(unitId, position);
            }
            ClearSelection();
            Refresh();
        }

        void ClickCard(HandCardView card, BattleChoiceId? requestId)
        {
            var snap = _session.Capture();
            if (requestId.HasValue)
            {
                if (snap.Choice == BattleChoiceMode.Discard && Nullable.Equals(requestId, snap.ChoiceRequestId) && card.Selectable)
                    _session.TryDiscard(card.InstanceId, requestId);
                Refresh();
                return;
            }
            if (snap.Choice == BattleChoiceMode.Discard)
            {
                if (card.Selectable) _session.TryDiscard(card.InstanceId, requestId);
                Refresh();
                return;
            }
            if (snap.Choice != BattleChoiceMode.None) return;
            if (!card.Playable)
            {
                ShowDetail(CardDetail(card));
                return;
            }
            if (card.CardId == "HOL_SKL_004")
            {
                OpenRevivePicker(card.InstanceId);
                return;
            }
            if (card.Pick != CardPick.None)
            {
                OpenCardPicker(card);
                return;
            }
            if (card.Type == CardType.Monster || card.NeedsTarget)
            {
                _selectedCard = card.InstanceId;
                _selectedAlly = null;
                Refresh();
                return;
            }
            _session.TryPlay(card.InstanceId, null);
            ClearSelection();
            Refresh();
        }

        void OpenRevivePicker(int cardInstance)
        {
            var corpses = _session.Context.Graveyard.OfType<RuntimeMonster>()
                .Where(m => _session.Context.CanReviveAlly(m)).ToArray();
            if (corpses.Length == 0) return;
            ShowPicker("부활할 아군을 선택하세요.", "ReviveTargets", corpses.Select(corpse =>
            {
                // 부활 시 최대 HP의 임시 보정은 초기화된다.
                int maxHp = corpse.MaxHP.BaseValue;
                int reviveHp = Math.Max(1, (int)Math.Ceiling(maxHp * 0.5));
                return new PickerItem(
                    "ReviveTarget_" + corpse.SourceCard.InstanceId,
                    NameOf(corpse.DataId) + $" · 최대 HP {maxHp} · 부활 HP {reviveHp}",
                    () => _session.TryPlay(cardInstance, corpse.UnitId));
            }).ToArray());
        }

        /// <summary>묘지 도굴·연금술: 고를 카드 목록에서 1장을 고르면 그 카드와 함께 쓴다 (GUI-09). 고르기 전 취소는 비용이 없다.</summary>
        void OpenCardPicker(HandCardView card)
        {
            var choices = _session.CardChoices(card.InstanceId);
            if (choices.Length == 0)
            {
                ShowDetail(CardDetail(card) + "\n고를 수 있는 카드가 없습니다.");
                return;
            }
            string heading = card.Pick == CardPick.DiscardMonster
                ? NameOf(card.CardId) + ": 버린 더미에서 손패로 가져올 몬스터를 고르세요."
                : NameOf(card.CardId) + ": 손패에서 소멸시킬 몬스터를 고르세요.";
            ShowPicker(heading, "CardChoices", choices.Select(choice => new PickerItem(
                "CardChoice_" + choice.InstanceId,
                NameOf(choice.CardId) + " (" + choice.CardId + ")" + (choice.Upgraded ? " 강화" : "") + " · 비용 " + choice.Cost,
                () => _session.TryPlayWithCard(card.InstanceId, choice.InstanceId))).ToArray());
        }

        sealed class PickerItem
        {
            public readonly string Name;
            public readonly string Label;
            public readonly Action Pick;

            public PickerItem(string name, string label, Action pick)
            {
                Name = name;
                Label = label;
                Pick = pick;
            }
        }

        /// <summary>
        /// 스크롤 목록 선택 창 (부활 대상·카드 선택 공용). 항목을 누르면 한 번만 실행하고 닫는다.
        /// 확인 버튼은 숨기고 아래 [취소]만 둔다.
        /// </summary>
        void ShowPicker(string headingText, string name, PickerItem[] items)
        {
            ClearReviveTargets();
            ShowModal("", CloseModal, "취소");
            _modalRoot.Find("Confirm").gameObject.SetActive(false);
            var heading = Box(_modalRoot, Color.clear, 620, 40);
            heading.GetComponent<Image>().raycastTarget = false;
            Place(heading, 0f, 232f);
            Label(heading, headingText, 22);

            _reviveScroll = Box(_modalRoot, new Color(0f, 0f, 0f, 0.25f), 620, 360);
            heading.SetParent(_reviveScroll, true);
            _reviveScroll.name = name;
            var viewport = Stretch(_reviveScroll);
            viewport.gameObject.AddComponent<RectMask2D>();
            var content = Stretch(viewport);
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = Vector2.one;
            content.pivot = new Vector2(0.5f, 1f);
            content.sizeDelta = new Vector2(0f, items.Length * 56f + 8f);
            content.anchoredPosition = Vector2.zero;
            var scroll = _reviveScroll.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 40f;

            var owner = _reviveScroll;
            for (int i = 0; i < items.Length; i++)
            {
                var item = items[i];
                var button = ActionButton(content, item.Label, new Vector2(0f, -32f - i * 56f), () =>
                {
                    // 같은 창에서 두 번 누르거나 닫힌 뒤 늦게 도착한 클릭은 무시한다
                    if (!_modal || _reviveScroll != owner) return;
                    item.Pick();
                    CloseModal();
                    ClearSelection();
                    Refresh();
                });
                button.name = item.Name;
                var rect = (RectTransform)button.transform;
                rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 1f);
                rect.sizeDelta = new Vector2(580f, 48f);
            }
        }

        void ClearReviveTargets()
        {
            if (_reviveScroll == null) return;
            _reviveScroll.gameObject.SetActive(false);
            Destroy(_reviveScroll.gameObject);
            _reviveScroll = null;
        }

        void ClickAlly(SlotView slot, BattleChoiceId? requestId)
        {
            var snap = _session.Capture();
            if (requestId.HasValue)
            {
                if (snap.Choice == BattleChoiceMode.Replace && Nullable.Equals(requestId, snap.ChoiceRequestId) && slot.Selectable)
                    _session.TryReplace(slot.UnitId, requestId);
                Refresh();
                return;
            }
            if (snap.Choice == BattleChoiceMode.Replace)
            {
                // 교체 대기에서는 고를 수 있는 Front 아군만 받는다 (`09` §3)
                if (slot.Selectable) _session.TryReplace(slot.UnitId, requestId);
                Refresh();
                return;
            }
            if (snap.Choice != BattleChoiceMode.None) return;
            if (_selectedCard >= 0)
            {
                var card = snap.Hand.FirstOrDefault(c => c.InstanceId == _selectedCard);
                if (card != null && card.Type == CardType.Monster && !slot.Occupied)
                    _session.TrySummon(_selectedCard, slot.Position);
                else if (card != null && card.NeedsTarget && slot.Occupied)
                    _session.TryPlay(_selectedCard, slot.UnitId);
                ClearSelection();
                Refresh();
                return;
            }
            if (_selectedAlly != null && !slot.Occupied)
            {
                _session.TryMove(_selectedAlly, slot.Position);
                ClearSelection();
                Refresh();
                return;
            }
            _selectedAlly = slot.Occupied ? slot.UnitId : null;
            Refresh();
        }

        void ClickEnemy(SlotView slot)
        {
            if (!slot.Occupied) return;
            var snap = _session.Capture();
            if (snap.Choice != BattleChoiceMode.None) return;
            if (_selectedCard >= 0)
            {
                var card = snap.Hand.FirstOrDefault(c => c.InstanceId == _selectedCard);
                if (card != null && card.NeedsTarget) _session.TryPlay(_selectedCard, slot.UnitId);
                ClearSelection();
                Refresh();
                return;
            }
            if (_selectedAlly != null) _session.TrySetAttackTarget(_selectedAlly, slot.UnitId);
            Refresh();
        }

        void OpenSacrifice()
        {
            if (_modal || string.IsNullOrEmpty(_selectedAlly)) return;
            if (!_session.Allows(BattleScreenInput.Sacrifice)) return;
            int gain = _session.SacrificeGain(_selectedAlly);
            if (gain <= 0) return;
            ShowModal("희생\nCrystal +" + gain + "\n확인하면 그 아군을 희생한다.", ConfirmSacrifice, "확인");
        }

        void ConfirmSacrifice()
        {
            _session.TrySacrifice(_selectedAlly);
            CloseModal();
            ClearSelection();
            Refresh();
        }

        void OpenFusion()
        {
            if (_modal || !_session.Capture().FusionEnabled) return;
            _fuseA = -1;
            _fuseB = -1;
            ShowModal("", ConfirmFusion, "융합 확정");
            var text = _modalText.rectTransform;
            text.anchorMin = new Vector2(0f, 0.5f);
            text.anchorMax = Vector2.one;
            text.offsetMin = new Vector2(24f, 30f);
            text.offsetMax = new Vector2(-24f, -24f);
            var monsters = _session.Capture().Hand.Where(c => c.Type == CardType.Monster).ToArray();
            for (int i = 0; i < monsters.Length; i++)
            {
                var card = monsters[i];
                var button = ActionButton(_modalRoot, "", new Vector2(-315f + (i % 4) * 210f, -22f - (i / 4) * 59f), () => PickFusion(card.InstanceId));
                button.name = "Pick";
                button.GetComponent<RectTransform>().sizeDelta = new Vector2(198f, 50f);
            }
            RefreshFusion();
        }

        void ClearPicks()
        {
            for (int i = _modalRoot.childCount - 1; i >= 0; i--)
            {
                var child = _modalRoot.GetChild(i);
                if (child.name != "Pick") continue;
                child.gameObject.SetActive(false);
                Destroy(child.gameObject);
            }
        }

        void RefreshFusion()
        {
            var snap = _session.Capture();
            var preview = _session.PreviewFusion(_fuseA, _fuseB);
            _modalConfirm.interactable = preview.CanConfirm;
            string selection = _fuseA < 0 || _fuseB < 0
                ? "같은 레벨의 몬스터 카드 2장을 선택하세요."
                : preview.CanConfirm ? "융합할 수 있습니다." : "융합 불가 · " + FusionErrorText(preview.Error);
            string result = preview.Random ? "무작위" : NameOf(preview.ResultCardId);
            string availableCharge = snap.FreeFusion ? "무료 융합 가능" : "융합 충전 " + snap.FusionCharge + "/3";
            _modalText.text = "카드 융합\n크리스탈 " + snap.Crystal + " · " + availableCharge + "\n" + selection;
            if (preview.Cost > 0)
                _modalText.text += "\n비용 " + preview.Cost + " 크리스탈 · " + (snap.FreeFusion ? "충전 소모 없음" : "충전 1 소모")
                    + (string.IsNullOrEmpty(result) ? "" : "\n예상 결과 " + result);

            var cards = snap.Hand.Where(c => c.Type == CardType.Monster).ToArray();
            var buttons = _modalRoot.GetComponentsInChildren<Button>().Where(b => b.name == "Pick").ToArray();
            for (int i = 0; i < buttons.Length; i++)
            {
                var card = cards[i];
                bool selected = card.InstanceId == _fuseA || card.InstanceId == _fuseB;
                int level = _session.Context.Cards.Get(card.CardId).Level;
                buttons[i].GetComponentInChildren<Text>().text = (selected ? "[선택] " : "") + NameOf(card.CardId) + " · Lv" + level;
                Tint(buttons[i], selected);
            }
        }

        static string FusionErrorText(FusionError error)
        {
            switch (error)
            {
                case FusionError.LevelMismatch: return "재료의 레벨이 다릅니다.";
                case FusionError.LevelCap: return "Lv3 카드는 융합할 수 없습니다.";
                case FusionError.NotEnoughCrystal: return "크리스탈이 부족합니다.";
                case FusionError.NoCharge: return "융합 충전이 부족합니다.";
                case FusionError.Soulbound: return "영혼 귀속 카드는 재료로 쓸 수 없습니다.";
                case FusionError.NoResult: return "융합 결과 카드가 없습니다.";
                case FusionError.InvalidPhase: return "지금은 융합할 수 없습니다.";
                case FusionError.SameCard: return "서로 다른 카드 개체를 고르세요.";
                default: return "선택한 카드를 재료로 쓸 수 없습니다.";
            }
        }

        void ConfirmFusion()
        {
            if (!_modal || !_modalConfirm.interactable) return;
            if (!_session.TryFuse(_fuseA, _fuseB))
            {
                RefreshFusion();
                return;
            }
            CloseModal();
            ClearSelection();
            Refresh();
        }

        void PickFusion(int instanceId)
        {
            if (_fuseA == instanceId)
            {
                _fuseA = _fuseB;
                _fuseB = -1;
            }
            else if (_fuseB == instanceId) _fuseB = -1;
            else if (_fuseA < 0) _fuseA = instanceId;
            else _fuseB = instanceId;
            RefreshFusion();
        }
        void ShowPile(string title, string[] ids)
        {
            string body = ids.Length == 0 ? "(없음)" : string.Join("\n", ids.Select(NameOf).ToArray());
            ShowModal(title + "\n" + body, CloseModal, "닫기");
        }

        void ShowDetail(string body) => ShowModal(body, CloseModal, "닫기");

        string CardDetail(HandCardView card)
        {
            string text;
            _cardText.TryGetValue(card.CardId, out text);

            string up = card.Upgraded ? " 강화" : "";
            return DisplayCard(card.CardId) + up + "\n비용 " + card.Cost + (string.IsNullOrEmpty(text) ? "" : "\n" + text);
        }

        void Refresh()
        {
            if (_session == null) return;
            var snap = _session.Capture();
            _shownTip = snap.TutorialStep;
            _top.text = "층 " + snap.Floor + " · 노드 " + snap.Node
                + "    턴 " + snap.Turn
                + "    덱 " + snap.DrawCount + "  버림 " + snap.DiscardCount + "  소멸 " + snap.ExhaustCount;
            string shield = snap.PlayerShield > 0 ? "  Shield " + snap.PlayerShield : "";
            string statuses = snap.PlayerStatuses.Length == 0
                ? ""
                : "  " + string.Join(" ", snap.PlayerStatuses.Select(s => s.Name + s.Amount).ToArray());
            _resources.text = "HP " + snap.Hp + "/" + snap.MaxHp + shield + statuses
                + "    Crystal " + snap.Crystal
                + "    융합 충전 " + Pips(snap.FusionCharge)
                + (snap.FreeFusion ? "    무료 융합 (충전을 쓰지 않음)" : "");
            // 선택 대기 안내가 안내 전투 문구보다 먼저다 (GUI-08). 턴 종료가 막힌 이유도 같이 보인다.
            _tutorial.text = snap.Choice != BattleChoiceMode.None
                ? snap.ChoicePrompt + "\n턴 종료 불가: " + snap.EndTurnBlockedReason
                : snap.TutorialMessage ?? "";
            _tutorial.color = snap.Choice != BattleChoiceMode.None ? new Color(1f, 0.85f, 0.35f, 1f) : Color.white;
            _endTurn.interactable = snap.EndTurnEnabled;
            _sacrifice.interactable = snap.SacrificeEnabled && !string.IsNullOrEmpty(_selectedAlly);
            _fusion.interactable = snap.FusionEnabled;
            Tint(_sacrifice, snap.HighlightSacrifice);
            Rebuild(_allyRow, snap.Allies, true, snap);
            Rebuild(_enemyRow, snap.Enemies, false, snap);
            RebuildHand(snap);
            _outcome.rectTransform.parent.parent.gameObject.SetActive(snap.Outcome != BattleOutcome.None);
            // FIX-006-01: 비상 중단은 결과 버튼으로 보상/패배/Resume 흐름에 들어가지 않는다.
            _resultButton.gameObject.SetActive(_onResult != null
                && BattleOutcomePersistence.ShouldOfferBattleResultNavigation(snap.Outcome));
            if (snap.Outcome == BattleOutcome.None)
            {
                _outcome.text = "";
            }
            else
            {
                _outcome.text = snap.Outcome == BattleOutcome.Victory ? "승리"
                    : snap.Outcome == BattleOutcome.EmergencyStopped ? "비상 중단"
                    : "패배";
                // 비상 중단은 체크포인트 보호용 OnBattleFinished(Save)만 1회 호출하고 자동 복귀하지 않는다.
                var finished = OnBattleFinished;
                OnBattleFinished = null;
                finished?.Invoke();
            }
        }

        static string Pips(int charge)
        {
            var chars = new char[3];
            for (int i = 0; i < 3; i++) chars[i] = i < charge ? '●' : '○';
            return new string(chars);
        }

        static void Tint(Button button, bool on)
        {
            var colors = button.colors;
            colors.normalColor = on ? new Color(0.95f, 0.75f, 0.25f, 1f) : Color.white;
            button.colors = colors;
        }

        void Rebuild(RectTransform row, SlotView[] slots, bool allies, BattleScreenSnapshot snap)
        {
            for (int i = row.childCount - 1; i >= 0; i--) Destroy(row.GetChild(i).gameObject);
            foreach (var slot in slots)
            {
                if (slot.Hidden) continue;
                bool highlight = allies && snap.HighlightAllySlot == slot.Position;
                var box = Box(row, highlight ? new Color(0.55f, 0.42f, 0.12f, 1f) : allies ? AllyColor(slot) : EnemyColor(slot), allies ? 270 : 200, 250);
                string title = allies ? slot.Position + (slot.Selectable ? "  [교체 대상]" : "") : slot.Position + (string.IsNullOrEmpty(slot.IntentLabel) ? "" : "\n" + slot.IntentLabel + " (" + slot.Intent + ")");
                if (slot.ExecuteAuraTurns > 0) title += "\n처형 오라 " + slot.ExecuteAuraTurns + "턴";
                if (!slot.Occupied)
                {
                    Label(box, title + "\n(빈 칸)", 18);
                }
                else
                {
                    string command = allies ? "\n" + slot.CommandLabel + " (" + slot.Command + ")" : "";
                    Label(box, title + "\n" + DisplayCard(slot.DataId)
                        + "\nHP " + slot.Hp + "/" + slot.MaxHp
                        + "  ATK " + slot.Atk + "  DEF " + slot.Def
                        + "  Shield " + slot.Shield
                        + command
                        + "\n" + string.Join(" ", slot.Statuses.Select(s => s.Name + s.Amount).ToArray()), 16);
                }
                var click = box.gameObject.AddComponent<Clicker>();
                var captured = slot;
                click.Left = Guarded(() => { if (allies) ClickAlly(captured, snap.ChoiceRequestId); else ClickEnemy(captured); });
                click.Right = Guarded(() => { if (captured.Occupied) ShowDetail(UnitDetail(captured)); });
                var drag = box.gameObject.AddComponent<DragSource>();
                drag.Owner = this;
                drag.UnitId = slot.Occupied && allies ? slot.UnitId : null;
                var drop = box.gameObject.AddComponent<SlotDrop>();
                drop.Owner = this;
                drop.Position = slot.Position;
                drop.AllySlot = allies;
                if (allies && slot.Occupied)
                {
                    var cmd = Box(box, new Color(0.25f, 0.25f, 0.3f, 1f), 120, 36);
                    cmd.anchorMin = new Vector2(0.5f, 0f);
                    cmd.anchorMax = new Vector2(0.5f, 0f);
                    cmd.anchoredPosition = new Vector2(0f, 24f);
                    Label(cmd, slot.CommandLabel + " (" + slot.Command + ")", 16);
                    var cmdClick = cmd.gameObject.AddComponent<Clicker>();
                    string unitId = slot.UnitId;
                    cmdClick.Left = Guarded(() =>
                    {
                        _session.ToggleCommand(unitId);
                        Refresh();
                    });
                }
            }
        }

        void RebuildHand(BattleScreenSnapshot snap)
        {
            for (int i = _handRow.childCount - 1; i >= 0; i--) Destroy(_handRow.GetChild(i).gameObject);
            for (int i = 0; i < snap.Hand.Length; i++)
            {
                var card = snap.Hand[i];
                bool selected = card.InstanceId == _selectedCard;
                var box = Box(_handRow, CardColor(card, selected, snap), 170, 140);
                string key = i < 9 ? (i + 1).ToString() : "0";
                Label(box, key + "  " + DisplayCard(card.CardId)
                    + (card.Upgraded ? " 강화" : "")
                    + "\n비용 " + card.Cost
                    + (card.Selectable ? "\n[버리기 선택]" : card.Playable ? "" : "\n사용 불가"), 16);
                var click = box.gameObject.AddComponent<Clicker>();
                var captured = card;
                click.Left = Guarded(() => ClickCard(captured, snap.ChoiceRequestId));
                click.Right = Guarded(() => ShowDetail(CardDetail(captured)));
                var drag = box.gameObject.AddComponent<DragSource>();
                drag.Owner = this;
                drag.CardInstance = card.InstanceId;
            }
        }

        static Color CardColor(HandCardView card, bool selected, BattleScreenSnapshot snap)
        {
            bool highlight = card.CardId == snap.HighlightCardId || card.CardId == snap.HighlightCardId2;
            if (selected) return new Color(0.75f, 0.6f, 0.2f, 1f);
            if (card.Selectable) return SelectableColor;
            if (!card.Playable) return new Color(0.2f, 0.2f, 0.22f, 1f);
            if (highlight) return new Color(0.45f, 0.4f, 0.15f, 1f);
            return new Color(0.18f, 0.22f, 0.28f, 1f);
        }

        /// <summary>선택 대기에서 고를 수 있는 카드·아군 (GUI-08).</summary>
        static readonly Color SelectableColor = new Color(0.5f, 0.28f, 0.08f, 1f);

        static Color AllyColor(SlotView slot)
        {
            if (slot.Selectable) return SelectableColor;
            if (slot.Occupied && slot.Command == UnitCommand.Defend) return new Color(0.15f, 0.25f, 0.35f, 1f);
            return new Color(0.12f, 0.16f, 0.22f, 1f);
        }

        static Color EnemyColor(SlotView slot)
        {
            if (!string.IsNullOrEmpty(slot.IntentLabel)) return new Color(0.28f, 0.14f, 0.14f, 1f);
            return new Color(0.16f, 0.12f, 0.12f, 1f);
        }

        string UnitDetail(SlotView slot)
        {
            return DisplayCard(slot.DataId) + "\nHP " + slot.Hp + "/" + slot.MaxHp
                + " ATK " + slot.Atk + " DEF " + slot.Def + " Shield " + slot.Shield
                + "\n" + string.Join(" ", slot.Statuses.Select(s => s.Name + " " + s.Amount).ToArray());
        }

        void ClearSelection()
        {
            _selectedCard = -1;
            _selectedAlly = null;
        }

        void ShowModal(string body, Action confirm, string confirmLabel)
        {
            _modal = true;
            ClearPicks();
            _modalBackdrop.gameObject.SetActive(true);
            _modalText.rectTransform.anchorMin = Vector2.zero;
            _modalText.rectTransform.offsetMin = new Vector2(6f, 6f);
            _modalText.rectTransform.offsetMax = new Vector2(-6f, -6f);
            _modalText.text = body;
            var confirmButton = _modalRoot.Find("Confirm").GetComponent<Button>();
            confirmButton.onClick.RemoveAllListeners();
            confirmButton.onClick.AddListener(() => confirm());
            confirmButton.GetComponentInChildren<Text>().text = confirmLabel;
            confirmButton.gameObject.SetActive(true);
            confirmButton.interactable = true;
        }

        void CloseModal()
        {
            ClearReviveTargets();
            _modal = false;
            if (_modalBackdrop != null) _modalBackdrop.gameObject.SetActive(false);
        }

        void BuildChrome()
        {
            var canvasGo = new GameObject("BattleCanvas");
            _canvasGo = canvasGo;
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            canvasGo.AddComponent<GraphicRaycaster>();
            if (FindFirstObjectByType<EventSystem>() == null)
            {
                var events = new GameObject("EventSystem");
                events.AddComponent<EventSystem>();
                events.AddComponent<InputSystemUIInputModule>();
                _eventsGo = events;
            }

            var root = Stretch(canvasGo.transform);
            _top = Label(Box(root, new Color(0.08f, 0.08f, 0.1f, 1f), 1900, 48), "", 22);
            Place(_top.rectTransform.parent as RectTransform, 0f, 500f);
            _allyRow = Row(root, -40f);
            _enemyRow = Row(root, -40f);
            var rows = Box(root, new Color(0f, 0f, 0f, 0f), 1900, 280);
            Place(rows, 0f, 220f);
            _allyRow.SetParent(rows, false);
            _enemyRow.SetParent(rows, false);
            _allyRow.sizeDelta = new Vector2(860f, 260f);
            _enemyRow.sizeDelta = new Vector2(1040f, 260f);
            _allyRow.anchoredPosition = new Vector2(-470f, 0f);
            _enemyRow.anchoredPosition = new Vector2(470f, 0f);
            _allyRow.GetComponent<Image>().raycastTarget = false;
            _enemyRow.GetComponent<Image>().raycastTarget = false;
            rows.GetComponent<Image>().raycastTarget = false;

            var bar = Box(root, new Color(0.1f, 0.1f, 0.12f, 1f), 1900, 56);
            Place(bar, 0f, -20f);
            _resources = Label(bar, "", 22);
            _endTurn = ActionButton(bar, "턴 종료", new Vector2(760f, 0f), () => { _session.TryEndTurn(); Refresh(); });
            _sacrifice = ActionButton(bar, "희생", new Vector2(560f, 0f), OpenSacrifice);
            _fusion = ActionButton(bar, "융합", new Vector2(640f, 0f), OpenFusion);
            Tiny(bar, "덱", new Vector2(-760f, 0f), () => ShowPile("덱", _session.Capture().DrawPile));
            Tiny(bar, "버림", new Vector2(-680f, 0f), () => ShowPile("버린 더미", _session.Capture().DiscardPile));
            Tiny(bar, "소멸", new Vector2(-600f, 0f), () => ShowPile("소멸 더미", _session.Capture().ExhaustPile));

            _handRow = Row(root, -340f);
            _handRow.GetComponent<Image>().raycastTarget = false;
            var tutorialBar = Box(root, new Color(0.12f, 0.1f, 0.05f, 1f), 1900, 72);
            Place(tutorialBar, 0f, -500f);
            _tutorial = Label(tutorialBar, "", 20);
            var outcomeBackdrop = Box(root, new Color(0f, 0f, 0f, 0.35f), 1900, 1080);
            Place(outcomeBackdrop, 0f, 0f);
            var outcomePanel = Box(outcomeBackdrop, new Color(0.1f, 0.1f, 0.13f, 1f), 560, 208);
            Place(outcomePanel, 0f, 100f);
            _outcome = Label(outcomePanel, "", 42);
            _outcome.rectTransform.offsetMin = new Vector2(6f, 80f);
            _resultButton = ActionButton(outcomePanel, "결과 보기", new Vector2(0f, -52f), () => { if (_onResult != null) _onResult(); });
            outcomeBackdrop.gameObject.SetActive(false);

            _modalBackdrop = Box(root, new Color(0f, 0f, 0f, 0.35f), 1900, 1080);
            Place(_modalBackdrop, 0f, 0f);
            _modalRoot = Box(_modalBackdrop, new Color(0.1f, 0.1f, 0.13f, 1f), 900, 640);
            Place(_modalRoot, 0f, 0f);
            _modalText = Label(_modalRoot, "", 22);
            var confirm = ActionButton(_modalRoot, "확인", new Vector2(-120f, -260f), () => { });
            confirm.name = "Confirm";
            _modalConfirm = confirm;
            ActionButton(_modalRoot, "취소", new Vector2(120f, -260f), () => { CloseModal(); Refresh(); }).name = "Cancel";
            _modalBackdrop.gameObject.SetActive(false);
        }

        Button Tiny(RectTransform parent, string text, Vector2 pos, Action action)
        {
            var button = ActionButton(parent, text, pos, action);
            button.GetComponent<RectTransform>().sizeDelta = new Vector2(70f, 32f);
            return button;
        }

        Button ActionButton(RectTransform parent, string text, Vector2 pos, Action action)
        {
            var box = Box(parent, new Color(0.22f, 0.24f, 0.3f, 1f), 110, 40);
            box.anchoredPosition = pos;
            Label(box, text, 18);
            var button = box.gameObject.AddComponent<Button>();
            button.targetGraphic = box.GetComponent<Image>();
            button.onClick.AddListener(() => Guarded(action)());
            return button;
        }

        RectTransform Row(Transform parent, float y)
        {
            var row = Box(parent, new Color(0f, 0f, 0f, 0f), 1800, 160);
            Place(row, 0f, y);
            var layout = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = 8f;
            layout.childAlignment = TextAnchor.MiddleCenter;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = false;
            return row;
        }

        RectTransform Box(Transform parent, Color color, float width, float height)
        {
            var go = new GameObject("Box", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(width, height);
            var image = go.AddComponent<Image>();
            image.sprite = _white;
            image.color = color;
            var layout = go.AddComponent<LayoutElement>();
            layout.preferredWidth = width;
            layout.preferredHeight = height;
            return rt;
        }

        Text Label(RectTransform parent, string text, int size)
        {
            var go = new GameObject("Label", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(6f, 6f);
            rt.offsetMax = new Vector2(-6f, -6f);
            var label = go.AddComponent<Text>();
            label.font = _font;
            label.fontSize = size;
            label.color = Color.white;
            label.alignment = TextAnchor.MiddleCenter;
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            label.raycastTarget = false;
            label.text = text;
            return label;
        }

        static void Place(RectTransform rt, float x, float y)
        {
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = new Vector2(x, y);
        }

        static RectTransform Stretch(Transform parent)
        {
            var go = new GameObject("Root", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            return rt;
        }

        string DisplayCard(string id)
        {
            string name = NameOf(id);
            return id == "TOKEN_SKELETON" || _session.Context.Cards.Get(id)?.Type == CardType.Curse
                ? name : name + " (" + id + ")";
        }

        string NameOf(string id)
        {
            if (string.IsNullOrEmpty(id)) return "";
            string name;
            return _names.TryGetValue(id, out name) && name.Length > 0 ? name : id;
        }

        internal static Font LoadFont()
        {
            try
            {
                var os = Font.CreateDynamicFontFromOSFont(
                    new[] { "Malgun Gothic", "Noto Sans CJK KR", "Noto Sans KR", "NanumGothic" }, 20);
                if (os != null) return os;
            }
            catch (Exception)
            {
                // OS 폰트가 없으면 기본 폰트. 카드 ID는 그대로 읽힌다.
            }
            return Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }

        internal static Sprite White()
        {
            var tex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            tex.SetPixel(0, 0, Color.white);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0f, 0f, 1f, 1f), new Vector2(0.5f, 0.5f), 1f);
        }

        internal static GameData LoadData()
        {
            string dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "DesignData"));
            var texts = Directory.GetFiles(dir, "*.json").ToDictionary(
                f => Path.GetFileNameWithoutExtension(f),
                f => File.ReadAllText(f));
            return GameData.FromJson(texts);
        }

        void RememberNames(GameData data)
        {
            foreach (var row in data.Rows("Cards_Master")) _names[row.Str("ID")] = row.Str("카드명");
            foreach (var row in data.Rows("Cards_Text"))
            {
                _names[row.Str("Card_ID")] = row.Str("Name_KO");
                _cardText[row.Str("Card_ID")] = row.Str("Text_KO");
            }
            foreach (var row in data.Rows("Curse_Cards"))
            {
                string id = row.Str("Curse_ID");
                _names[id] = row.Str("Name_KO");
                _cardText[id] = row.Str("Effect").Replace("Exhaust.", "사용 후 소멸합니다.");
            }
            foreach (var row in data.Rows("Monsters_Master").Where(row => row.Str("MON_ID") == "MON_NEC_L1_007"))
                _names["TOKEN_SKELETON"] = row.Str("Name_KO");
            foreach (var row in data.Rows("Enemies_Master")) _names[row.Str("ENE_ID")] = row.Str("Name_KO");
        }
    }

    sealed class Clicker : MonoBehaviour, IPointerClickHandler
    {
        public Action Left;
        public Action Right;

        public void OnPointerClick(PointerEventData eventData)
        {
            // 드래그를 놓은 곳이 누른 대상과 같으면 입력 모듈이 클릭도 보낸다. 이 클릭은 버린다 (FIX-QA-04 #375).
            // SkipClick은 프레임마다 풀리므로 놓기 전에 멈춘 드래그는 eventData.dragging으로 판정한다.
            if (DragSource.SkipClick || eventData.dragging)
            {
                DragSource.SkipClick = false;
                return;
            }
            if (eventData.button == PointerEventData.InputButton.Right) { if (Right != null) Right(); }
            else if (Left != null) Left();
        }
    }

    sealed class SlotDrop : MonoBehaviour
    {
        public BattleScreenView Owner;
        public SlotPosition Position;
        public bool AllySlot;
    }

    sealed class DragSource : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        public static bool SkipClick;
        public BattleScreenView Owner;
        public int CardInstance = -1;
        public string UnitId;
        RectTransform _ghost;
        // 이번 드래그가 8px 넘게 움직였는지. 프레임마다 풀리는 SkipClick과 달리 드래그가 끝날 때까지 유지한다 (FIX-QA-04 #375).
        bool _moved;

        public void OnBeginDrag(PointerEventData eventData)
        {
            _moved = false;
            _ghost = new GameObject("Drag", typeof(RectTransform)).GetComponent<RectTransform>();
            _ghost.SetParent(transform.root, false);
            _ghost.sizeDelta = new Vector2(80f, 40f);
            var image = _ghost.gameObject.AddComponent<Image>();
            image.color = new Color(1f, 1f, 1f, 0.35f);
            image.raycastTarget = false;
            _ghost.position = eventData.position;
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (Vector2.Distance(eventData.pressPosition, eventData.position) > 8f)
            {
                SkipClick = true;
                _moved = true;
            }
            if (_ghost != null) _ghost.position = eventData.position;
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            if (_ghost != null)
            {
                _ghost.gameObject.SetActive(false);
                Destroy(_ghost.gameObject);
            }
            bool moved = _moved;
            _moved = false;
            if (!moved) return;
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(eventData, hits);
            foreach (var hit in hits)
            {
                var slot = hit.gameObject.GetComponentInParent<SlotDrop>();
                if (slot == null || slot.Owner == null) continue;
                slot.Owner.DropOn(slot.Position, slot.AllySlot, CardInstance, UnitId);
                break;
            }
        }
    }
}
