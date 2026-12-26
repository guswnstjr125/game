using System;
using System.Linq;
using DarkLegion.Core;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace DarkLegion.UI
{
    /// <summary>
    /// 전투 화면의 배치와 그리기 (SCR-04, W-06·W-07). 자리는 <see cref="BattleLayout"/>, 값은 <see cref="BattleScreenSnapshot"/>만 쓴다.
    /// </summary>
    public sealed partial class BattleScreenView
    {
        static readonly Color EmptyLine = new Color(0.45f, 0.48f, 0.56f, 1f);
        static readonly Color AllyBack = new Color(0.12f, 0.17f, 0.24f, 1f);
        static readonly Color EnemyBack = new Color(0.24f, 0.13f, 0.14f, 1f);
        static readonly Color SelectableColor = new Color(0.5f, 0.28f, 0.08f, 1f);
        static readonly Color Quiet = new Color(0.62f, 0.65f, 0.72f, 1f);

        RectTransform _board;
        RectTransform _playerRow;
        RectTransform _bossRow;
        RectTransform _intentRow;
        RectTransform _trapRow;

        void DrawBoard(BattleScreenSnapshot snap, bool open)
        {
            _topText = snap.Floor + "층 · 노드 " + snap.Node
                + "    턴 " + snap.Turn
                + "    덱 " + snap.DrawCount + "  버림 " + snap.DiscardCount + "  소멸 " + snap.ExhaustCount;
            _resources.text = "크리스탈 " + snap.Crystal
                + (snap.FusionCharge > 0 ? "   융합 충전 " + Pips(snap.FusionCharge) : "") + (snap.FreeFusion ? "   무료 융합" : "");
            // 선택 대기 안내가 안내 전투 문구보다 먼저다 (GUI-08). 턴 종료가 막힌 이유도 같이 보인다.
            _tutorial.text = snap.Choice != BattleChoiceMode.None
                ? snap.ChoicePrompt + "\n턴 종료 불가: " + snap.EndTurnBlockedReason
                : snap.TutorialMessage ?? "";
            _tutorial.color = snap.Choice != BattleChoiceMode.None ? new Color(1f, 0.85f, 0.35f, 1f) : Color.white;
            ShowLockState();
            _endTurn.interactable = snap.EndTurnEnabled && open;
            _sacrifice.interactable = snap.SacrificeEnabled && !string.IsNullOrEmpty(_selectedAlly);
            _fusion.interactable = snap.FusionEnabled && open;
            Tint(_sacrifice, snap.HighlightSacrifice);
            DrawPlayer(snap);
            DrawAllies(snap);
            DrawEnemies(snap);
            DrawRightEnd(snap);
            DrawHand(snap);
        }

        void DrawPlayer(BattleScreenSnapshot snap)
        {
            UiKit.Clear(_playerRow);
            var box = Spot(_playerRow, "Player", BattleLayout.Player, AllyBack);
            Line(box, "Name", "플레이어", 26, 165f, 40f);
            Line(box, "Hp", "HP " + snap.Hp + "/" + snap.MaxHp, 30, 110f, 46f);
            Bar(box, 176f, 78f, snap.Hp, snap.MaxHp);
            Line(box, "Shield", snap.PlayerShield > 0 ? "보호막 " + snap.PlayerShield : "", 24, 45f, 36f);
            Line(box, "Statuses", StatusText(snap.PlayerStatuses), 24, -60f, 150f, 21);
        }

        void DrawAllies(BattleScreenSnapshot snap)
        {
            UiKit.Clear(_allyRow);
            for (int i = 0; i < snap.Allies.Length; i++)
            {
                var slot = snap.Allies[i];
                var color = snap.HighlightAllySlot == slot.Position ? new Color(0.55f, 0.42f, 0.12f, 1f)
                    : slot.Selectable ? SelectableColor
                    : slot.Occupied && slot.Command == UnitCommand.Defend ? new Color(0.15f, 0.25f, 0.35f, 1f) : AllyBack;
                var box = SlotBox(_allyRow, "Ally_" + (i + 1), BattleLayout.Ally(i), slot, i, color);
                if (slot.Selectable) Line(box, "Pick", "교체 대상", 22, -80f, 34f);
                if (slot.Occupied && slot.UnitId == _selectedAlly) UiKit.Frame(box, 168f, 300f, 5f, UiKit.Focused);
                Connect(box, slot, true, () => ClickAlly(slot, snap.ChoiceRequestId));
                if (!slot.Occupied) continue;
                var command = UiKit.Box(box, "Command", UiKit.Control, 0f, -125f, 152f, 48f);
                UiProductText.Label(command, slot.CommandLabel, 24, 4f, 2f);
                string unitId = slot.UnitId;
                command.gameObject.AddComponent<Clicker>().Left = Guarded(() =>
                {
                    if (_modal || Dropped(Submit(UiInputRequest.Progress, () => _session.ToggleCommand(unitId)))) return;
                    Refresh();
                });
            }
        }

        void DrawEnemies(BattleScreenSnapshot snap)
        {
            UiKit.Clear(_enemyRow);
            UiKit.Clear(_intentRow);
            for (int i = 0; i < snap.Enemies.Length; i++)
            {
                var slot = snap.Enemies[i];
                var box = SlotBox(_enemyRow, "Enemy_" + (i + 1), BattleLayout.Enemy(i), slot, i, EnemyBack);
                Connect(box, slot, false, () => ClickEnemy(slot));
                if (!slot.Occupied) continue;
                if (snap.BossBattle) Line(box, "Minion", "하수인", 21, -130f, 32f).color = Quiet;
                DrawIntent(Spot(_intentRow, "Intent_" + (i + 1), BattleLayout.Intent(i), Color.clear), slot);
            }
        }

        /// <summary>오른쪽 끝: 보스전에는 본체, 일반·정예전에는 남은 대기 적 수의 자리. 같은 전투에 함께 나오지 않는다.</summary>
        void DrawRightEnd(BattleScreenSnapshot snap)
        {
            UiKit.Clear(_bossRow);
            if (!snap.BossBattle)
            {
                Dashed(Spot(_bossRow, "Reserve", BattleLayout.Reserve, Color.clear), 200f, 92f);
                return;
            }
            var boss = snap.Boss;
            var box = Spot(_bossRow, "Boss", BattleLayout.Boss, boss == null ? Color.clear : EnemyBack);
            if (boss == null)
            {
                Dashed(box, 200f, 400f);
                return;
            }
            UiKit.Frame(box, 200f, 400f, 3f, new Color(0.75f, 0.35f, 0.3f, 1f));
            DrawIntent(UiKit.Box(box, "BossIntent", Color.clear, 0f, 168f, 188f, 52f), boss);
            Line(box, "Name", NameOf(boss.DataId), 26, 103f, 78f, 21);
            Line(box, "Hp", "HP " + boss.Hp + "/" + boss.MaxHp, 30, 42f, 46f);
            Bar(box, 176f, 14f, boss.Hp, boss.MaxHp);
            Line(box, "Stats", "ATK " + boss.Atk + "  DEF " + boss.Def, 24, -12f, 38f);
            Line(box, "Shield", boss.Shield > 0 ? "보호막 " + boss.Shield : "", 24, -48f, 36f);
            Line(box, "Statuses", StatusText(boss.Statuses), 22, -115f, 96f, 21);
            Connect(box, boss, false, () => ClickEnemy(boss));
        }

        void DrawIntent(RectTransform box, SlotView slot)
        {
            box.GetComponent<Image>().raycastTarget = false;
            Line(box, "Text", slot.ExecuteAuraTurns > 0 ? "처형 오라 " + slot.ExecuteAuraTurns + "턴" : slot.IntentLabel, 22, 0f, 52f, 21);
        }

        /// <summary>칸 하나. 비어 있으면 점선과 번호만 보인다.</summary>
        RectTransform SlotBox(RectTransform row, string name, UiArea area, SlotView slot, int index, Color color)
        {
            var box = Spot(row, name, area, slot.Occupied || slot.Selectable || color != AllyBack && color != EnemyBack ? color : Color.clear);
            var number = UiKit.Text(box, "Number", (index + 1).ToString(), 21, -66f, 132f, 30f, 34f);
            number.color = Quiet;
            if (!slot.Occupied)
            {
                Dashed(box, area.Width, area.Height);
                Line(box, "Empty", "빈 칸", 24, 0f, 40f).color = Quiet;
                return box;
            }
            Line(box, "Name", NameOf(slot.DataId), 24, 84f, 72f, 21);
            Line(box, "Hp", "HP " + slot.Hp + "/" + slot.MaxHp, 26, 32f, 40f, 21);
            Bar(box, 148f, 9f, slot.Hp, slot.MaxHp);
            Line(box, "Stats", "ATK " + slot.Atk + " DEF " + slot.Def, 22, -13f, 34f, 21);
            Line(box, "Shield", slot.Shield > 0 ? "보호막 " + slot.Shield : "", 21, -44f, 32f);
            Line(box, "Statuses", StatusText(slot.Statuses), 21, -80f, 40f, 21);
            return box;
        }

        void Connect(RectTransform box, SlotView slot, bool allies, Action onClick)
        {
            var click = box.gameObject.AddComponent<Clicker>();
            click.Left = Guarded(onClick);
            click.Right = Inspecting(() => { if (slot.Occupied) ShowDetail(UnitDetail(slot)); });
            var drag = box.gameObject.AddComponent<DragSource>();
            drag.Owner = this;
            drag.UnitId = slot.Occupied && allies ? slot.UnitId : null;
            var drop = box.gameObject.AddComponent<SlotDrop>();
            drop.Owner = this;
            drop.Position = slot.Position;
            drop.AllySlot = allies;
        }

        void DrawHand(BattleScreenSnapshot snap)
        {
            UiKit.Clear(_handRow);
            for (int i = 0; i < snap.Hand.Length; i++)
            {
                var card = snap.Hand[i];
                bool selected = card.InstanceId == _selectedCard;
                var box = Spot(_handRow, "Card_" + (i + 1), BattleLayout.Hand(i, snap.Hand.Length), CardColor(card, selected, snap));
                Line(box, "Cost", "[" + (i < 9 ? i + 1 : 0) + "]  비용 " + card.Cost, 24, 98f, 36f);
                Line(box, "Name", NameOf(card.CardId) + (card.Upgraded ? " 강화" : ""), 26, 36f, 80f, 21);
                Line(box, "Kind", RunLabels.CardKind(card.Type), 22, -24f, 34f).color = Quiet;
                Line(box, "State", card.Selectable ? "버리기 선택" : card.Playable ? "" : "사용 불가", 22, -95f, 36f);
                if (selected) UiKit.Frame(box, 176f, 248f, 5f, UiKit.Focused);
                var click = box.gameObject.AddComponent<Clicker>();
                click.Left = Guarded(() => ClickCard(card, snap.ChoiceRequestId));
                click.Right = Inspecting(() => ShowDetail(CardDetail(card)));
                var drag = box.gameObject.AddComponent<DragSource>();
                drag.Owner = this;
                drag.CardInstance = card.InstanceId;
            }
        }

        static Color CardColor(HandCardView card, bool selected, BattleScreenSnapshot snap)
        {
            if (selected) return new Color(0.5f, 0.4f, 0.15f, 1f);
            if (card.Selectable) return SelectableColor;
            if (!card.Playable) return new Color(0.13f, 0.14f, 0.17f, 1f);
            if (card.CardId == snap.HighlightCardId || card.CardId == snap.HighlightCardId2) return new Color(0.45f, 0.4f, 0.15f, 1f);
            return UiKit.Card;
        }

        string StatusText(StatusView[] statuses) => string.Join("  ", statuses.Select(s => Display.StatusName(s) + s.Amount));

        string UnitDetail(SlotView slot) => NameOf(slot.DataId) + "\nHP " + slot.Hp + "/" + slot.MaxHp
            + "   ATK " + slot.Atk + "   DEF " + slot.Def + "   보호막 " + slot.Shield
            + (slot.Statuses.Length == 0 ? "" : "\n" + StatusText(slot.Statuses));

        // ===== 조립 =====

        /// <summary>칸 묶음의 자리. 자식은 <see cref="Spot"/>으로 기준 화면 좌표에 놓는다.</summary>
        static RectTransform Group(Transform parent, string name, UiArea first, UiArea last)
        {
            float x = Mathf.Min(first.X, last.X), y = Mathf.Min(first.Y, last.Y);
            var area = new UiArea(x, y, Mathf.Max(first.Right, last.Right) - x, Mathf.Max(first.Bottom, last.Bottom) - y);
            var rt = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.sizeDelta = new Vector2(area.Width, area.Height);
            rt.anchoredPosition = new Vector2(area.CenterX, area.CenterY);
            return rt;
        }

        static RectTransform Spot(RectTransform group, string name, UiArea area, Color color)
        {
            var origin = group.anchoredPosition;
            return UiKit.Box(group, name, color, area.CenterX - origin.x, area.CenterY - origin.y, area.Width, area.Height);
        }

        static TMP_Text Line(RectTransform box, string name, string text, int size, float y, float height, int shrink = 0)
        {
            var label = UiKit.Text(box, name, text, size, 0f, y, box.sizeDelta.x - 12f, height);
            if (shrink == 0) return label;
            UiKit.Shrink(label);
            // 21까지 줄여도 넘치면 말줄임으로 두고 전체는 상세에서 보인다 (§7.7).
            label.overflowMode = TextOverflowModes.Ellipsis;
            return label;
        }

        static void Bar(RectTransform box, float width, float y, int value, int max)
        {
            UiKit.Box(box, "BarBack", UiKit.Back, 0f, y, width, 10f).GetComponent<Image>().raycastTarget = false;
            float part = max <= 0 ? 0f : Mathf.Clamp01((float)value / max) * width;
            UiKit.Box(box, "Bar", new Color(0.75f, 0.3f, 0.3f, 1f), (part - width) / 2f, y, part, 10f).GetComponent<Image>().raycastTarget = false;
        }

        static Sprite _dash;

        /// <summary>빈 칸의 점선 테두리.</summary>
        static void Dashed(RectTransform box, float width, float height)
        {
            if (_dash == null)
            {
                var tex = new Texture2D(24, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Point };
                for (int i = 0; i < 24; i++) tex.SetPixel(i, 0, i < 14 ? Color.white : Color.clear);
                tex.Apply();
                _dash = Sprite.Create(tex, new Rect(0f, 0f, 24f, 1f), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
            }
            void Side(float x, float y, float length, bool vertical)
            {
                var side = UiKit.Box(box, "Dash", EmptyLine, x, y, length, 3f);
                var image = side.GetComponent<Image>();
                image.sprite = _dash;
                image.type = Image.Type.Tiled;
                image.raycastTarget = false;
                if (vertical) side.localRotation = Quaternion.Euler(0f, 0f, 90f);
            }
            Side(0f, height / 2f - 2f, width, false);
            Side(0f, -height / 2f + 2f, width, false);
            Side(-width / 2f + 2f, 0f, height, true);
            Side(width / 2f - 2f, 0f, height, true);
        }

        void BuildChrome()
        {
            // 런 화면의 불투명 배경(0)보다 앞이다. 순서가 같으면 전투가 가려질 수 있다.
            // 배율은 짧은 쪽에 맞춘다. 16:9가 아니어도 기준 화면 전체가 보이고 클릭 자리는 그림과 같다 (§7.4.1).
            _canvasGo = UiKit.Canvas(null, "BattleCanvas", 1).gameObject;
            if (FindFirstObjectByType<EventSystem>() == null)
            {
                _eventsGo = new GameObject("EventSystem");
                _eventsGo.AddComponent<EventSystem>();
                _eventsGo.AddComponent<InputSystemUIInputModule>();
            }

            // 맨 뒤의 바탕. 빈 곳의 우클릭 취소만 받는다.
            var ground = UiKit.Stretch(_canvasGo.transform, "CancelArea");
            ground.gameObject.AddComponent<Image>().color = UiPalette.Map(UiKit.Back);
            ground.gameObject.AddComponent<Clicker>().Right = Guarded(CancelSelection);
            _board = UiKit.Box(_canvasGo.transform, "Board", Color.clear, 0f, 0f, 1920f, 1080f);
            _board.GetComponent<Image>().raycastTarget = false;

            var top = Spot(_board, "TopBar", BattleLayout.TopBar, UiKit.Panel);
            _top = UiKit.Text(top, "Top", "", 26, -340f, 0f, 1200f, 48f, TextAlignmentOptions.MidlineLeft);
            Pile(top, "덱", 560f, () => ShowPile("덱", _session.Capture().DrawPile));
            Pile(top, "버림", 664f, () => ShowPile("버린 더미", _session.Capture().DiscardPile));
            Pile(top, "소멸", 768f, () => ShowPile("소멸 더미", _session.Capture().ExhaustPile));
            UiKit.Button(top, "BattlePause", "≡", 890f, 0f, 72f, 50f, () =>
            {
                if (!Blocked() && Can(UiInputRequest.Pause) && _session.Context.Outcome == BattleOutcome.None) OpenPause?.Invoke();
            }, 26);

            _playerRow = Group(_board, "PlayerArea", BattleLayout.Player, BattleLayout.Player);
            _allyRow = Group(_board, "Allies", BattleLayout.Ally(0), BattleLayout.Ally(BattleField.AllySlotCount - 1));
            _enemyRow = Group(_board, "Enemies", BattleLayout.Enemy(0), BattleLayout.Enemy(BattleField.EnemySlotCount - 1));
            _intentRow = Group(_board, "Intents", BattleLayout.Intent(0), BattleLayout.Intent(BattleField.EnemySlotCount - 1));
            _bossRow = Group(_board, "RightEnd", BattleLayout.Boss, BattleLayout.Boss);
            _trapRow = Group(_board, "Traps", BattleLayout.Trap(0), BattleLayout.Trap(BattleLayout.TrapSlots - 1));
            for (int i = 0; i < BattleLayout.TrapSlots; i++)
            {
                var trap = Spot(_trapRow, "Trap_" + (i + 1), BattleLayout.Trap(i), Color.clear);
                trap.GetComponent<Image>().raycastTarget = false;
                Dashed(trap, 224f, 88f);
                Line(trap, "Empty", "함정 " + (i + 1) + "\n빈 칸", 22, 0f, 76f).color = Quiet;
            }

            _tutorial = UiProductText.Label(Spot(_board, "GuideLine", BattleLayout.Guide, UiKit.Panel), "", 24, 12f, 4f);
            _resources = UiKit.Shrink(UiProductText.Label(Spot(_board, "Crystal", BattleLayout.Crystal, UiKit.Panel), "", 28, 8f, 4f));
            var tools = Spot(_board, "Tools", BattleLayout.Presentation, Color.clear);
            tools.GetComponent<Image>().raycastTarget = false;
            _sacrifice = Control(tools, "Sacrifice", "희생", -110f, 200f, OpenSacrifice);
            _fusion = Control(tools, "Fusion", "융합", 110f, 200f, OpenFusion);
            _stopAutoAttack = Control(Spot(_board, "AutoAttackArea", BattleLayout.AutoAttack, Color.clear), "StopAutoAttack", "자동 공격 중지", 0f, 216f, () => _gate.RequestAutoAttackStop(_owner));
            _stopAutoAttack.gameObject.SetActive(false);
            _endTurn = Control(Spot(_board, "EndTurnArea", BattleLayout.EndTurn, Color.clear), "EndTurn", "턴 종료", 0f, 216f, EndTurn);
            UiKit.Text(_endTurn.transform, "Key", "Space", 21, 72f, 0f, 68f, 32f).color = Quiet;

            _handRow = Group(_board, "Hand", BattleLayout.Hand(0, BattleLayout.HandLimit), BattleLayout.Hand(BattleLayout.HandLimit - 1, BattleLayout.HandLimit));

            var outcomeBackdrop = Backdrop("Outcome");
            var outcomePanel = Box(outcomeBackdrop, new Color(0.1f, 0.1f, 0.13f, 1f), 560, 208);
            Place(outcomePanel, 0f, 100f);
            _outcome = Label(outcomePanel, "", 42);
            _outcome.rectTransform.offsetMin = new Vector2(6f, 80f);
            _resultButton = ActionButton(outcomePanel, "결과 보기", new Vector2(0f, -52f), () =>
            {
                if (_onResult != null) Submit(UiInputRequest.LeaveScreen, () => { _onResult(); return true; }, conditionMet: true);
            });
            outcomeBackdrop.gameObject.SetActive(false);

            _modalBackdrop = Backdrop("Modal");
            _modalRoot = Box(_modalBackdrop, new Color(0.1f, 0.1f, 0.13f, 1f), 900, 640);
            Place(_modalRoot, 0f, 0f);
            _modalText = Label(_modalRoot, "", 24);
            _modalConfirm = ActionButton(_modalRoot, "확인", new Vector2(-120f, -260f), () => { });
            _modalConfirm.name = "Confirm";
            ActionButton(_modalRoot, "취소", new Vector2(120f, -260f), () => { CloseModal(); Refresh(); }).name = "Cancel";
            _modalBackdrop.gameObject.SetActive(false);
        }

        RectTransform Backdrop(string name)
        {
            var back = UiKit.Stretch(_canvasGo.transform, name);
            back.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.45f);
            return back;
        }

        Button Control(RectTransform parent, string name, string text, float x, float width, Action action) =>
            NoFocus(UiKit.Button(parent, name, text, x, 0f, width, 64f, Guarded(action), 24));

        /// <summary>더미 조회는 일시정지 중에도 열린다. 전투 버튼과 달리 조회 판정을 쓴다 (D-RDY-02).</summary>
        void Pile(RectTransform parent, string text, float x, Action action)
        {
            var open = Inspecting(action);
            var button = NoFocus(UiKit.Button(parent, "Pile_" + text, text, x, 0f, 96f, 48f, open, 24));
            button.gameObject.AddComponent<InspectButton>().Open = open;
        }

        /// <summary>전투에서 Space·Enter는 전투 키다. 누른 버튼에 초점이 남아 같은 키로 다시 눌리지 않게 한다.</summary>
        static Button NoFocus(Button button)
        {
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            button.onClick.AddListener(() => UiKit.Focus(null));
            return button;
        }
    }
}
