using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace DarkLegion.UI
{
    /// <summary>
    /// 1층 노드 1 전투 화면 (`37` §2.1·§3). 규칙은 <see cref="BattleScreenSession"/>만 부른다.
    /// 이름과 문구는 <see cref="UiDisplayText"/>로 찾는다 (IMP-050C).
    ///</summary>
    public sealed partial class BattleScreenView : MonoBehaviour
    {
        BattleScreenSession _session;
        GameData _data;
        /// <summary>맵 화면이 Start 전에 넘긴다. 단독 실행이면 스스로 만든다.</summary>
        internal UiDisplayText Display;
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
        TMP_Text _top;
        TMP_Text _resources;
        TMP_Text _tutorial;
        TMP_Text _outcome;
        Button _endTurn;
        Button _sacrifice;
        Button _fusion;
        RectTransform _modalRoot;
        RectTransform _modalBackdrop;
        Button _modalConfirm;
        TMP_Text _modalText;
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
        /// <summary>맵 화면이 전투 위에 띄운 상태(오류 창 등). 없으면 null.</summary>
        internal Func<UiInputState?> OverlayState;
        /// <summary>일시정지 메뉴가 맨 앞에 있어 전투 조회를 받을 수 있는지 (RD-20 §2).</summary>
        internal Func<bool> PauseInspect;

        // 전투 세션과의 연결·해제는 IMP-050A 바인딩이 맡는다.
        readonly UiBindingScope<BattleScreenSnapshot> _binding = new UiBindingScope<BattleScreenSnapshot>();
        UiInputGate _gate;
        UiInputOwner _owner;
        UiInputState _selectionState;
        bool _picking;
        string _topText = "";
        Button _stopAutoAttack;
        GameObject _inspectGo;
        TMP_Text _inspectText;

        /// <summary>이 화면이 입력 소유권을 받는다. 맵 화면은 Start 전에 부르고, 단독 실행이면 스스로 만든다 (IMP-050B).</summary>
        internal void TakeInput(UiInputGate gate)
        {
            _gate = gate;
            _owner = gate.Take("BattleScreen", RestingState);
        }

        /// <summary>전투를 떠난다. 세션을 닫아 늦게 도착한 명령을 모두 거부한다 (RD-02 §8).</summary>
        internal void CloseSession() => (_session ?? _attached)?.Close();

        /// <summary>RD-20 §12.1의 상태. 전투 정착 상태 위에 이 화면의 카드·대상 선택만 덧씌운다.</summary>
        UiInputState RestingState()
        {
            var overlay = OverlayState?.Invoke();
            if (overlay.HasValue) return overlay.Value;
            if (_session == null) return UiInputState.Transitioning;
            var state = _session.InputState;
            if (state != UiInputState.Ready) return state;
            if (_picking) return UiInputState.TargetSelecting;
            // 안내 전투가 이동·공격을 막는 동안 아군 클릭은 대상을 고르는 행동 제안이 아니다.
            if (_selectedAlly != null && _session.TutorialBlocking) return UiInputState.Ready;
            return HasSelection ? _selectionState : UiInputState.Ready;
        }

        bool HasSelection => _selectedCard >= 0 || _selectedAlly != null;

        bool Can(UiInputRequest request) => _gate.Check(_owner, request) == UiInputResult.Accepted;

        /// <summary>전투 명령을 보내는 유일한 길. 예외는 기록하고 잠금을 유지한다. 복구는 다음 <see cref="Refresh"/>가 맡는다.</summary>
        UiInputResult Submit(UiInputRequest request, Func<bool> command, bool conditionMet = false)
        {
            if (!_binding.IsBoundToOpenSession) return UiInputResult.OwnershipExpired;
            try
            {
                return _gate.Submit(_owner, request, UiInputState.Resolving, command, conditionMet);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex, this);
                return UiInputResult.Invalid;
            }
        }

        /// <summary>규칙 판정까지 가지 못하고 버려진 입력. 화면의 선택도 그대로 둔다.</summary>
        static bool Dropped(UiInputResult result) => result != UiInputResult.Accepted && result != UiInputResult.Invalid;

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
            HideInspect();
            _session.Resume();
            Refresh();
        }

        /// <summary>전투를 만들지 못한 까닭.</summary>
        internal string OpenError;

        /// <summary>
        /// 맵 화면이 만든 전투를 이어받는다 (Start 전에 호출). 전투가 끝나면 "결과 보기" 버튼이 나오고 누르면 onResult를 부른다.
        /// 화면은 전투를 스스로 만들지 않는다 (#246). 이어받을 전투가 없으면 <see cref="OpenError"/>를 보인다.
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
            Refresh();
        }

        void OnDisable()
        {
            HideInspect();
            CloseLog();
            _binding.Unbind();
            if (_canvasGo != null) _canvasGo.SetActive(false);
        }

        void OnDestroy()
        {
            _binding.Unbind();
            if (_inspectGo != null) Destroy(_inspectGo);
            if (_canvasGo != null) Destroy(_canvasGo);
            if (_eventsGo != null) Destroy(_eventsGo);
        }

        void Start()
        {
            _white = White();
            if (_owner == null) TakeInput(new UiInputGate(() => Time.frameCount));
            BuildChrome();
            if (_attached == null)
            {
                _top.text = "전투 데이터를 읽지 못했습니다. " + OpenError;
                return;
            }
            _data = _attachedData;
            Display ??= UiProductText.Load(_data);
            _session = _attached;
            Refresh();
        }

        void Update()
        {
            ShowLockState();
            UpdateLog(Keyboard.current);
            if (_session != null && Blocked() && Keyboard.current?.dKey.wasPressedThisFrame == true
                && InspectOpen() && Can(UiInputRequest.KeyPiles)) ShowPile("덱", _session.Capture().DrawPile);
            if (Blocked()) return;
            var before = _session.TutorialStep;
            if (before == 4 || before == 5) _session.AdvanceTipClock(Time.unscaledDeltaTime);
            var keys = Keyboard.current;
            if (keys != null) ReadKeys(keys);
            RunAutoAttack();
            if (_session.TutorialStep != _shownTip) Refresh();
        }

        void LateUpdate()
        {
            DragSource.SkipClick = false;
        }

        void ReadKeys(Keyboard keys)
        {
            if (_gate.AutoAttackRunning && (keys.aKey.wasPressedThisFrame || keys.escapeKey.wasPressedThisFrame))
            {
                _gate.RequestAutoAttackStop(_owner);
                return;
            }
            if (keys.escapeKey.wasPressedThisFrame)
            {
                if (CloseInspect() || !Can(UiInputRequest.KeyEscape)) return;
                if (_modal) CloseModal();
                else if (HasSelection) ClearSelection();
                else if (CloseLog()) return;
                else if (_session.Context.Outcome == BattleOutcome.None)
                {
                    OpenPause?.Invoke();
                    return;
                }
                Refresh();
                return;
            }
            if (_session.Context.Outcome != BattleOutcome.None) return;
            // 구 S(희생)·F(융합) 단축키는 없다 (RD-20 §7.1). 조회는 선택 창이 떠 있어도 된다.
            if (keys.dKey.wasPressedThisFrame && Can(UiInputRequest.KeyPiles)) ShowPile("덱", _session.Capture().DrawPile);
            if (_modal) return;
            if (keys.spaceKey.wasPressedThisFrame && Can(UiInputRequest.KeyEndTurn) && _session.Allows(BattleScreenInput.EndTurn))
            {
                EndTurn();
                return;
            }
            if (ReadOfficialKeys(keys)) return;
            if (!Can(UiInputRequest.KeyDigit)) return;
            var digits = new[]
            {
                Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4, Key.Digit5,
                Key.Digit6, Key.Digit7, Key.Digit8, Key.Digit9, Key.Digit0
            };
            int pressed = Array.FindIndex(digits, d => keys[d].wasPressedThisFrame);
            if (pressed < 0) return;
            var snapshot = _session.Capture();
            if (pressed < snapshot.Hand.Length) ClickCard(snapshot.Hand[pressed], snapshot.ChoiceRequestId);
        }

        void EndTurn()
        {
            if (_modal || Dropped(Submit(UiInputRequest.Progress, () => _session.TryEndTurn()))) return;
            Refresh();
        }

        /// <summary>우클릭 취소. 빈 곳을 누르면 고른 카드·아군을 내려놓는다 (RD-20 §12.1).</summary>
        void CancelSelection()
        {
            if (!HasSelection || !Can(UiInputRequest.CancelSelection)) return;
            ClearSelection();
            Refresh();
        }

        public void DropOn(SlotPosition position, bool allySlot, int cardInstance, string unitId)
        {
            if (Blocked() || _modal || _session.Context.Outcome != BattleOutcome.None) return;
            if (Official)
            {
                var snap = _session.Capture();
                var at = (allySlot ? snap.Allies : snap.Enemies).FirstOrDefault(s => s.Position == position);
                DropOfficial(at != null && at.Occupied ? at.UnitId : null, allySlot, cardInstance, unitId);
                return;
            }
            // 드래그도 선택 → 확정과 같은 길이다 (RD-20 §7.1). 고른 것을 끌면 그 확정이고, 다른 것을 끌면 새 진행 입력이라 선택 중에는 막힌다.
            bool picked = cardInstance >= 0 ? cardInstance == _selectedCard : !string.IsNullOrEmpty(unitId) && unitId == _selectedAlly;
            var request = picked ? UiInputRequest.ConfirmSelection : UiInputRequest.Progress;
            if (cardInstance >= 0 && allySlot)
            {
                var card = _session.Capture().Hand.FirstOrDefault(c => c.InstanceId == cardInstance);
                if (card != null && card.Type == CardType.Monster
                    && Dropped(Submit(request, () => _session.TrySummon(cardInstance, position)))) return;
            }
            else if (!string.IsNullOrEmpty(unitId) && allySlot)
            {
                if (Dropped(Submit(request, () => _session.TryMove(unitId, position)))) return;
            }
            ClearSelection();
            Refresh();
        }

        internal void Drop(SlotDrop slot, int cardInstance, string unitId)
        {
            if (Official) DropOfficial(slot.UnitId, slot.AllySlot, cardInstance, unitId);
            else DropOn(slot.Position, slot.AllySlot, cardInstance, unitId);
        }

        void ClickCard(HandCardView card, BattleChoiceId? requestId)
        {
            var snap = _session.Capture();
            if (requestId.HasValue)
            {
                if (snap.Choice == BattleChoiceMode.Discard && Nullable.Equals(requestId, snap.ChoiceRequestId) && card.Selectable
                    && Dropped(Submit(UiInputRequest.SubmitChoice, () => _session.TryDiscard(card.InstanceId, requestId)))) return;
                Refresh();
                return;
            }
            if (snap.Choice == BattleChoiceMode.Discard)
            {
                if (card.Selectable && Dropped(Submit(UiInputRequest.SubmitChoice, () => _session.TryDiscard(card.InstanceId, requestId)))) return;
                Refresh();
                return;
            }
            if (snap.Choice != BattleChoiceMode.None) return;
            if (Official)
            {
                ClickOfficialCard(card);
                return;
            }
            if (!card.Playable)
            {
                ShowDetail(CardDetail(card));
                return;
            }
            // 바로 쓰는 카드는 진행 입력, 나머지는 고르기다.
            bool immediate = card.CardId != "HOL_SKL_004" && card.Pick == CardPick.None && card.Type != CardType.Monster && !card.NeedsTarget;
            if (!Can(immediate ? UiInputRequest.Progress : UiInputRequest.Select)) return;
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
                _selectionState = card.Type == CardType.Monster ? UiInputState.CardSelected : UiInputState.TargetSelecting;
                Refresh();
                return;
            }
            if (Dropped(Submit(UiInputRequest.Progress, () => _session.TryPlay(card.InstanceId, null)))) return;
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
                DisplayCard(choice.CardId) + (choice.Upgraded ? " 강화" : "") + " · 비용 " + choice.Cost,
                () => _session.TryPlayWithCard(card.InstanceId, choice.InstanceId))).ToArray());
        }

        sealed class PickerItem
        {
            public readonly string Name;
            public readonly string Label;
            public readonly Func<bool> Pick;
            public readonly bool Enabled;
            /// <summary>고른 뒤에도 다음 단계가 남는지. 아직 전투는 바뀌지 않는다.</summary>
            public readonly bool More;

            public PickerItem(string name, string label, Func<bool> pick, bool enabled = true, bool more = false)
            {
                Name = name;
                Label = label;
                Pick = pick;
                Enabled = enabled;
                More = more;
            }
        }

        /// <summary>
        /// 스크롤 목록 선택 창 (부활 대상·카드 선택 공용). 항목을 누르면 한 번만 실행하고 닫는다.
        /// 확인 버튼은 숨기고 아래 [취소]만 둔다.
        /// </summary>
        void ShowPicker(string headingText, string name, PickerItem[] items, float row = 56f)
        {
            ClearReviveTargets();
            ShowModal("", CloseModal, "취소");
            _picking = true;
            _modalRoot.Find("Confirm").gameObject.SetActive(false);
            var heading = Box(_modalRoot, Color.clear, 860, headingText.Contains("\n") ? 84 : 44);
            heading.GetComponent<Image>().raycastTarget = false;
            Place(heading, 0f, 232f);
            Label(heading, headingText, 22);

            _reviveScroll = Box(_modalRoot, new Color(0f, 0f, 0f, 0.25f), 780, 360);
            heading.SetParent(_reviveScroll, true);
            _reviveScroll.name = name;
            var viewport = Stretch(_reviveScroll);
            viewport.gameObject.AddComponent<RectMask2D>();
            var content = Stretch(viewport);
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = Vector2.one;
            content.pivot = new Vector2(0.5f, 1f);
            content.sizeDelta = new Vector2(0f, items.Length * row + 8f);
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
                var button = ActionButton(content, item.Label, new Vector2(0f, -4f - (i + 0.5f) * row), () =>
                {
                    // 같은 창에서 두 번 누르거나 닫힌 뒤 늦게 도착한 클릭은 무시한다
                    if (!_modal || _reviveScroll != owner) return;
                    if (item.More)
                    {
                        if (!Can(UiInputRequest.ConfirmSelection) || !item.Pick()) return;
                        CloseModal();
                        Refresh();
                        return;
                    }
                    if (Dropped(Submit(UiInputRequest.ConfirmSelection, item.Pick))) return;
                    CloseModal();
                    ClearSelection();
                    Refresh();
                });
                button.name = item.Name;
                button.GetComponentInChildren<TMP_Text>().fontSize = 22;
                var rect = (RectTransform)button.transform;
                rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 1f);
                rect.sizeDelta = new Vector2(740f, row - 8f);
                button.interactable = item.Enabled;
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
                if (snap.Choice == BattleChoiceMode.Replace && Nullable.Equals(requestId, snap.ChoiceRequestId) && slot.Selectable
                    && Dropped(Submit(UiInputRequest.SubmitChoice, () => _session.TryReplace(slot.UnitId, requestId)))) return;
                Refresh();
                return;
            }
            if (snap.Choice == BattleChoiceMode.Replace)
            {
                // 교체 대기에서는 고를 수 있는 Front 아군만 받는다 (`09` §3)
                if (slot.Selectable && Dropped(Submit(UiInputRequest.SubmitChoice, () => _session.TryReplace(slot.UnitId, requestId)))) return;
                Refresh();
                return;
            }
            if (snap.Choice != BattleChoiceMode.None) return;
            if (Official)
            {
                ClickOfficialAlly(slot);
                return;
            }
            if (_selectedCard >= 0)
            {
                var card = snap.Hand.FirstOrDefault(c => c.InstanceId == _selectedCard);
                Func<bool> command = null;
                if (card != null && card.Type == CardType.Monster && !slot.Occupied)
                    command = () => _session.TrySummon(_selectedCard, slot.Position);
                else if (card != null && card.NeedsTarget && slot.Occupied)
                    command = () => _session.TryPlay(_selectedCard, slot.UnitId);
                if (command != null && Dropped(Submit(UiInputRequest.ConfirmSelection, command))) return;
                ClearSelection();
                Refresh();
                return;
            }
            if (_selectedAlly != null && !slot.Occupied)
            {
                if (Dropped(Submit(UiInputRequest.ConfirmSelection, () => _session.TryMove(_selectedAlly, slot.Position)))) return;
                ClearSelection();
                Refresh();
                return;
            }
            if (!Can(UiInputRequest.Select)) return;
            _selectedAlly = slot.Occupied ? slot.UnitId : null;
            _selectionState = UiInputState.TargetSelecting;
            Refresh();
        }

        void ClickEnemy(SlotView slot)
        {
            if (!slot.Occupied) return;
            var snap = _session.Capture();
            if (snap.Choice != BattleChoiceMode.None) return;
            if (Official)
            {
                ClickOfficialEnemy(slot);
                return;
            }
            if (_selectedCard >= 0)
            {
                var card = snap.Hand.FirstOrDefault(c => c.InstanceId == _selectedCard);
                if (card != null && card.NeedsTarget
                    && Dropped(Submit(UiInputRequest.ConfirmSelection, () => _session.TryPlay(_selectedCard, slot.UnitId)))) return;
                ClearSelection();
                Refresh();
                return;
            }
            if (_selectedAlly != null)
            {
                var result = Submit(UiInputRequest.ConfirmSelection, () => _session.TrySetAttackTarget(_selectedAlly, slot.UnitId));
                if (Dropped(result)) return;
                // 확정하면 대상 선택이 끝난다. 남겨 두면 턴 종료가 계속 막힌다 (RD-20 §12.1 상태 3).
                if (result == UiInputResult.Accepted) ClearSelection();
            }
            Refresh();
        }

        void OpenSacrifice()
        {
            if (_modal || string.IsNullOrEmpty(_selectedAlly)) return;
            if (!_session.Allows(BattleScreenInput.Sacrifice)) return;
            int gain = _session.SacrificeGain(_selectedAlly);
            if (gain <= 0) return;
            ShowModal("희생\nCrystal +" + gain + "\n확인하면 그 아군을 희생한다.", ConfirmSacrifice, "확인");
            _picking = true;
        }

        void ConfirmSacrifice()
        {
            if (Dropped(Submit(UiInputRequest.ConfirmSelection, () => _session.TrySacrifice(_selectedAlly)))) return;
            CloseModal();
            ClearSelection();
            Refresh();
        }

        void OpenFusion()
        {
            if (_modal || !Can(UiInputRequest.Progress) || !_session.Capture().FusionEnabled) return;
            _fuseA = -1;
            _fuseB = -1;
            ShowModal("", ConfirmFusion, "융합 확정");
            _picking = true;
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
                buttons[i].GetComponentInChildren<TMP_Text>().text = (selected ? "[선택] " : "") + NameOf(card.CardId) + " · Lv" + level;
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
            var result = Submit(UiInputRequest.ConfirmSelection, () => _session.TryFuse(_fuseA, _fuseB));
            if (Dropped(result)) return;
            if (result == UiInputResult.Invalid)
            {
                if (_gate.Faulted) Refresh();
                RefreshFusion();
                return;
            }
            CloseModal();
            ClearSelection();
            Refresh();
        }

        void PickFusion(int instanceId)
        {
            // 재료 고르기는 새 선택이 아니라 이 창의 후보 선택이다 (RD-02 §5 사전 선택).
            if (!Can(UiInputRequest.ConfirmSelection)) return;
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
            ShowDetail(title + "\n" + body);
        }

        void ShowDiscardPile(string title, PileCardView[] entries)
        {
            if (entries == null || entries.Length == 0)
            {
                ShowDetail(title + "\n(없음)");
                return;
            }
            var lines = entries.Select(e =>
            {
                string name = NameOf(e.CardId);
                return string.IsNullOrEmpty(e.TopStatusTextKey)
                    ? name
                    : name + " — " + Display.OfficialText(e.TopStatusTextKey);
            }).ToArray();
            ShowDetail(title + "\n" + string.Join("\n", lines));
        }

        /// <summary>조회 창. 게임 상태도 선택도 바꾸지 않는다. 일시정지 메뉴나 선택 창이 떠 있으면 그 위의 별도 창을 써서 아래 창을 건드리지 않는다.</summary>
        void ShowDetail(string body)
        {
            if (_session.Paused || _picking) ShowInspect(body);
            else ShowModal(body, CloseModal, "닫기");
        }

        /// <summary>조회 입력을 받는지. 일시정지 중에는 메뉴가 맨 앞에 있을 때만 연다 (RD-20 §2, D-RDY-02).</summary>
        bool InspectOpen() => _session != null && Can(UiInputRequest.Inspect)
            && (!Blocked() || PauseInspect?.Invoke() == true);

        /// <summary>게임 안내가 가리킬 자리.</summary>
        internal RectTransform GuideTarget(string guideId)
        {
            var card = GuideFlow.CardOf(guideId, _session.Capture());
            if (guideId == "C-BEA-1")
            {
                int evolving = Array.FindIndex(_session.Capture().Allies, a => a.Evolution != null);
                return evolving < 0 ? _allyRow : (RectTransform)_allyRow.Find("Ally_" + (evolving + 1));
            }
            if (card != null) return HandBox(_session.Capture(), card.InstanceId.ToString());
            switch (guideId)
            {
                case "T01": return _handRow;
                case "T02": return (RectTransform)_resources.transform.parent;
                case "T03": return _allyRow;
                case "T04": return _intentRow;
                case "T05": return _allyRow;
                case "T06": return (RectTransform)_autoAttack.transform;
                case "T07": return (RectTransform)_endTurn.transform;
                case "T08": return _enemyRow;
                case "T13": return _bossRow;
                default: return null;
            }
        }

        Action Inspecting(Action action) => () => { if (InspectOpen()) action(); };

        /// <summary>
        /// 일시정지 차단막이 받은 클릭에서 조회만 골라 넘긴다: 더미 버튼(왼쪽)과 카드·유닛 상세(오른쪽).
        /// 나머지는 차단막이 그대로 삼키므로 상태를 바꾸는 입력은 닿지 않는다.
        /// </summary>
        internal void InspectUnder(PointerEventData eventData, Transform shield)
        {
            if (!InspectOpen()) return;
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(eventData, hits);
            foreach (var hit in hits)
            {
                var target = hit.gameObject.transform;
                if (target.IsChildOf(shield)) continue;
                if (!target.IsChildOf(_canvasGo.transform)) return;
                var pile = target.GetComponentInParent<InspectButton>();
                if (pile != null)
                {
                    if (eventData.button == PointerEventData.InputButton.Left) pile.Open?.Invoke();
                    return;
                }
                var clicker = target.GetComponentInParent<Clicker>();
                if (clicker != null && eventData.button == PointerEventData.InputButton.Right) clicker.Right?.Invoke();
                return;
            }
        }

        void ShowInspect(string body)
        {
            if (_inspectGo == null)
            {
                // 일시정지 메뉴(70)·설정(71) 위, 오류 창(100) 아래.
                _inspectGo = new GameObject("BattleInspectCanvas");
                var canvas = _inspectGo.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 75;
                var scaler = _inspectGo.AddComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920f, 1080f);
                _inspectGo.AddComponent<GraphicRaycaster>();
                var backdrop = Stretch(_inspectGo.transform);
                backdrop.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.5f);
                var panel = Box(backdrop, new Color(0.1f, 0.1f, 0.13f, 1f), 900, 640);
                Place(panel, 0f, 0f);
                _inspectText = Label(panel, "", 22);
                var close = ActionButton(panel, "닫기", new Vector2(0f, -260f), () => { });
                close.name = "CloseInspect";
                close.onClick.RemoveAllListeners();
                close.onClick.AddListener(() => CloseInspect());
            }
            _inspectText.text = body;
            _inspectGo.SetActive(true);
        }

        /// <summary>메뉴보다 앞에 뜬 조회 창이나 전투 기록을 닫았으면 true.</summary>
        internal bool CloseInspect() => HideInspect() || _session != null && _session.Paused && CloseLog();

        bool HideInspect()
        {
            if (_inspectGo == null || !_inspectGo.activeSelf) return false;
            _inspectGo.SetActive(false);
            return true;
        }

        /// <summary>잠긴 동안 상단 바에 잠금 상태를 글자로 보인다 (DC-UI-BTL-17).</summary>
        void ShowLockState()
        {
            if (_session == null) return;
            string label = UiInputMatrix.LockLabel(_gate.State);
            string text = label.Length == 0 ? _topText : _topText + "    [" + label + "]";
            if (_top.text != text) _top.text = text;
            if (_stopAutoAttack.gameObject.activeSelf != _gate.AutoAttackRunning)
                _stopAutoAttack.gameObject.SetActive(_gate.AutoAttackRunning);
        }

        string CardDetail(HandCardView card)
        {
            string text = Display.CardDescription(card.CardId);
            string up = card.Upgraded ? " 강화" : "";
            return DisplayCard(card.CardId) + up + "\n비용 " + card.Cost + (string.IsNullOrEmpty(text) ? "" : "\n" + text)
                + (card.Input == CardInputType.Trap ? "\n\n함정: " + Display.OfficialText("keyword.Trap.desc") : "");
        }

        /// <summary>
        /// 최신 정착 스냅숏으로 화면을 맞춘다. 그리다 실패하면 입력을 잠그고, 다시 맞추는 데 성공했을 때만 연다 (RD-02 §7).
        /// Core 판정은 다시 실행하지 않는다. 세션 자체가 정착을 확인하지 못했으면 잠금을 풀지 않는다.
        /// </summary>
        void Refresh()
        {
            if (_session == null || _session.IsClosed) return;
            try
            {
                Sync();
                if (!_gate.Faulted || _session.Faulted) return;
                _gate.Recover(_owner, null);
                Sync();
            }
            catch (Exception ex)
            {
                Debug.LogException(ex, this);
                _gate.Fault(_owner);
            }
        }

        /// <summary>세션이 바뀌었으면 이전 연결을 끊고 새로 잇는다. 같은 세션이면 정착 스냅숏으로 다시 맞춘다.</summary>
        void Sync()
        {
            if (_binding.BoundSessionId != _session.ReadModel.SessionId) _binding.Bind(_session.ReadModel, Render);
            else _binding.ReconcileWithCore();
        }

        void Render(BattleScreenSnapshot snap)
        {
            bool open = UiInputMatrix.Decide(_gate.State, UiInputRequest.Progress) == UiInputResult.Accepted;
            _shownTip = snap.TutorialStep;
            DrawBoard(snap, open);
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

        void ClearSelection()
        {
            _selectedCard = -1;
            _selectedAlly = null;
            _flow = null;
            _aim = null;
        }

        void ShowModal(string body, Action confirm, string confirmLabel)
        {
            _modal = true;
            _picking = false;
            ClearPicks();
            _modalBackdrop.gameObject.SetActive(true);
            _modalText.rectTransform.anchorMin = Vector2.zero;
            _modalText.rectTransform.offsetMin = new Vector2(6f, 6f);
            _modalText.rectTransform.offsetMax = new Vector2(-6f, -6f);
            _modalText.text = body;
            var confirmButton = _modalRoot.Find("Confirm").GetComponent<Button>();
            confirmButton.onClick.RemoveAllListeners();
            confirmButton.onClick.AddListener(() => confirm());
            confirmButton.GetComponentInChildren<TMP_Text>().text = confirmLabel;
            confirmButton.gameObject.SetActive(true);
            confirmButton.interactable = true;
        }

        void CloseModal()
        {
            ClearReviveTargets();
            _modal = false;
            _picking = false;
            // 목록에서 고르던 카드는 목록을 닫으면 취소다. 아직 아무것도 쓰지 않았다.
            if (_flow != null && OnList(_flow.Step)) ClearSelection();
            if (_modalBackdrop != null) _modalBackdrop.gameObject.SetActive(false);
        }

        Button Tiny(RectTransform parent, string text, Vector2 pos, Action action)
        {
            var button = ActionButton(parent, text, pos, action);
            button.GetComponent<RectTransform>().sizeDelta = new Vector2(70f, 32f);
            // 더미 조회는 일시정지 중에도 열린다. 전투 버튼과 달리 조회 판정을 쓴다.
            var open = Inspecting(action);
            button.onClick.RemoveAllListeners();
            button.onClick.AddListener(() => open());
            button.gameObject.AddComponent<InspectButton>().Open = open;
            return button;
        }

        Button ActionButton(RectTransform parent, string text, Vector2 pos, Action action)
        {
            var box = Box(parent, new Color(0.22f, 0.24f, 0.3f, 1f), 120, 48);
            box.anchoredPosition = pos;
            Label(box, text, 21);
            var button = box.gameObject.AddComponent<Button>();
            button.targetGraphic = box.GetComponent<Image>();
            button.onClick.AddListener(() => Guarded(action)());
            return button;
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

        static TMP_Text Label(RectTransform parent, string text, int size) => UiProductText.Label(parent, text, size, 6f, 6f);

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

        string DisplayCard(string id) => Display.NameWithLegacyId(id);

        string NameOf(string id) => Display.NameOf(id);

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

    /// <summary>일시정지 중에도 열리는 조회 버튼 표시 (D-RDY-02).</summary>
    sealed class InspectButton : MonoBehaviour
    {
        public Action Open;
    }

    /// <summary>전투 일시정지 차단막. 클릭을 모두 받아 삼키고 조회 후보만 전투 화면에 넘긴다.</summary>
    sealed class PauseShield : MonoBehaviour, IPointerClickHandler
    {
        public Action<PointerEventData> Clicked;

        public void OnPointerClick(PointerEventData eventData) => Clicked?.Invoke(eventData);
    }

    sealed class SlotDrop : MonoBehaviour
    {
        public BattleScreenView Owner;
        public SlotPosition Position;
        public bool AllySlot;
        /// <summary>칸에 있는 유닛. 비어 있으면 null. 보스 본체는 칸 번호가 없어 이 값으로만 가린다.</summary>
        public string UnitId;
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
            if (Owner != null) Owner.DragStarted(CardInstance, UnitId);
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
            if (Owner != null) Owner.DragEnded();
            bool moved = _moved;
            _moved = false;
            if (!moved) return;
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(eventData, hits);
            foreach (var hit in hits)
            {
                var slot = hit.gameObject.GetComponentInParent<SlotDrop>();
                if (slot == null || slot.Owner == null) continue;
                slot.Owner.Drop(slot, CardInstance, UnitId);
                break;
            }
        }
    }
}
