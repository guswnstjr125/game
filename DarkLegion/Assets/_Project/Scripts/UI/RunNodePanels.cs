using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace DarkLegion.UI
{
    /// <summary>이벤트·휴식의 확정된 결과와 [계속]. 값은 저장이 끝난 뒤의 차이만 보인다.</summary>
    static class NodeOutcomePage
    {
        internal static Button Draw(RunScreenController host, Transform root, string title, NodeOutcomeView outcome)
        {
            UiKit.Text(root, "OutcomeTitle", title, 40, 0f, 265f, 1500f, 60f);
            string text = outcome?.TextKey == null ? "" : host.Display.OfficialText(outcome.TextKey);
            UiKit.Shrink(UiKit.Text(root, "OutcomeText", text, 28, 0f, 175f, 1500f, 100f));
            var lines = outcome == null ? new List<string> { "선택한 결과가 저장돼 있습니다." } : Lines(host, outcome);
            UiKit.Shrink(UiKit.Text(root, "OutcomeGains", string.Join("\n", lines), 30, 0f, -50f, 1500f, 320f));
            UiKit.Text(root, "OutcomeHint", "Enter 계속 · D 런 덱 · Esc 일시정지", 24, 0f, -470f, 1500f, 44f);
            return UiKit.Button(root, "NodeContinue", "계속", 0f, -330f, 420f, 72f, () => host.Submit(UiInputRequest.Progress, s => s.CompleteNode()), 30);
        }

        static List<string> Lines(RunScreenController host, NodeOutcomeView o)
        {
            var lines = new List<string>();
            void Number(string label, int delta) { if (delta != 0) lines.Add(label + (delta > 0 ? " +" : " −") + Math.Abs(delta)); }
            Number("최대 HP", o.MaxHpDelta);
            Number("HP", o.HpDelta);
            Number("골드", o.GoldDelta);
            lines.AddRange(o.RemovedCards.Select(id => "제거한 카드: " + host.NameOf(id)));
            lines.AddRange(o.AddedCards.Select(id => (host.Official.Cards.Get(id)?.Type == CardType.Curse ? "덱에 들어온 저주: " : "얻은 카드: ") + host.NameOf(id)));
            lines.AddRange(o.AddedRelics.Select(id => "얻은 유물: " + host.NameOf(id) + " — " + host.Display.RelicDescription(id)));
            lines.AddRange(o.AddedBuffs.Select(b => "얻은 노드 버프: " + host.NameOf(b.DefinitionId) + " — " + RunLabels.BuffEffect(host, b.DefinitionId, b.Value) + " 남은 노드 " + b.RemainingNodes));
            lines.AddRange(o.PurifiedDebuffs.Select(id => "정화한 층 디버프: " + host.NameOf(id)));
            if (lines.Count == 0) lines.Add("바뀐 것이 없습니다.");
            return lines;
        }
    }

    /// <summary>SCR-06 이벤트. 선택지의 활성·사유·치명 여부는 세션 값만 읽고, 공식 이벤트 명령만 보낸다 (DC-EVT-03).</summary>
    sealed class RunEventPanel : RunScreenPanel
    {
        CardChoiceRow _cards;
        RunEventView _event;
        RunSummaryView _run;
        int _choice;

        internal override void Render(RunViewModel view)
        {
            _run = view.Run;
            _event = view.EventScreen;
            RunHud.Draw(Host, Root, _run);
            if (_event == null)
            {
                First = NodeOutcomePage.Draw(Host, Root, "이벤트 결과", view.Outcome);
                return;
            }
            UiKit.Text(Root, "EventTitle", Host.NameOf(_event.EventId), 40, 0f, 265f, 1500f, 60f);
            switch (_event.Step)
            {
                case RunEventStep.Cards: DrawCards(); break;
                case RunEventStep.WagerPrize: DrawPrize(); break;
                default: DrawOptions(view.RejectedReason); break;
            }
        }

        // ===== 선택지 =====

        void DrawOptions(string rejected)
        {
            _cards = null;
            UiKit.Shrink(UiKit.Text(Root, "EventBody", Text("body"), 26, 0f, 185f, 1640f, 88f));
            if (_choice > 0 && !_event.Options[_choice - 1].Enabled) _choice = 0;
            for (int i = 0; i < _event.Options.Count; i++)
            {
                var option = _event.Options[i];
                float y = 62f - i * 140f;
                bool selected = _choice == option.Option;
                var button = UiKit.Button(Root, "EventOption_" + option.Option, "", 0f, y, 1640f, 130f, () => Choose(option), 24, () => { if (selected) Confirm(); else Choose(option); });
                UiKit.Shrink(UiKit.Text(button.transform, "OptionText", (selected ? "✓ " : "") + option.Option + ". " + Label(option), 26, 0f, 0f, 1600f, 118f));
                button.interactable = option.Enabled;
                if (selected) UiKit.Frame(button.transform, 1640f, 130f, 6f, UiKit.Focused);
                if (selected || First == null && option.Enabled) First = button;
            }
            UiKit.Button(Root, "EventConfirm", "선택 확정", 0f, -345f, 420f, 72f, Confirm, 28).interactable = _choice > 0;
            if (rejected != null) UiKit.Text(Root, "EventReason", "지금은 할 수 없습니다. (" + rejected + ")", 26, 0f, -415f, 1500f, 44f);
            UiKit.Text(Root, "EventHint", "1~3 선택 · Enter 확정 · D 런 덱 · Esc 선택 해제/일시정지", 24, 0f, -470f, 1500f, 44f);
            AskLethal();
        }

        string Label(RunEventOptionView option)
        {
            string text = Text("opt" + option.Option + ".label");
            if (option.Buff != null) text += "\n공개된 버프: " + Host.NameOf(option.Buff.Id) + " — " + RunLabels.BuffEffect(Host, option.Buff.Id, option.Buff.Value) + " 기간은 얻은 뒤 공개";
            if (!option.Enabled) text += "\n고를 수 없음: " + Host.Display.OfficialText(option.DisabledKey);
            else if (option.Lethal) text += "\n! " + Warning(option);
            return text;
        }

        string Warning(RunEventOptionView option)
        {
            if (option.NeedsRemoval) return "마지막 카드입니다. 선택하면 런 덱이 0장이 되어 패배합니다.";
            if (_event.EventId == "EVT_BLOOD_ALTAR") return Host.Display.OfficialText("ui.event.hp_zero_warning");
            return _event.EventId == "EVT_DARK_WAGER" ? "지면 HP가 0이 되어 패배합니다." : "선택하면 HP가 0이 되어 패배합니다.";
        }

        void Choose(RunEventOptionView option)
        {
            if (!option.Enabled) return;
            _choice = option.Option;
            Host.Redraw();
        }

        void Confirm()
        {
            if (_choice == 0) return;
            int option = _choice;
            if (!_event.Options[option - 1].NeedsRemoval)
            {
                Send(new OfficialEventRequest { Option = option });
                return;
            }
            Host.OpenCards("바칠 카드 1장 고르기 · 영구 제거", _run.Deck.Select(c => new CardListItem { Key = c.InstanceId, CardId = c.CardId }).ToList(), new CardListPick
            {
                Accept = "제거",
                Done = keys => Send(new OfficialEventRequest { Option = option, RemoveInstanceId = keys[0] })
            });
        }

        void Send(OfficialEventRequest request) => Host.Submit(UiInputRequest.Progress, s => s.SelectEvent(request));

        /// <summary>즉시 패배할 수 있는 선택은 규칙이 확인 세대를 준다. 취소하면 아무것도 바뀌지 않는다 (UI5-1).</summary>
        void AskLethal()
        {
            int generation = _event.LethalGeneration;
            if (generation == 0) return;
            Host.Confirm("정말 선택할까요?", Warning(_event.Options[_event.LethalOption - 1]), "선택 확정",
                () => Host.Submit(UiInputRequest.Progress, s => s.ConfirmEventLethal(generation)), Cancel);
        }

        void Cancel() => Host.Submit(UiInputRequest.Progress, s => s.CancelEvent());

        // ===== 카드 3택 1 · 내기 상금 =====

        void DrawCards()
        {
            _cards ??= new CardChoiceRow(this, Host, Root, "Event", card => Send(new OfficialEventRequest { Option = _event.CardOption, CardIndex = card, SkipCard = !card.HasValue }));
            UiKit.Shrink(UiKit.Text(Root, "EventBody", _event.CanCancelCards ? Text("opt" + _event.CardOption + ".label") : Text("opt1.result.branch1"), 26, 0f, 195f, 1640f, 80f));
            _cards.Draw(_event.Cards, true);
            if (_event.CanCancelCards) UiKit.Button(Root, "EventBack", "선택지로", -700f, -340f, 300f, 72f, Cancel, 28);
            UiKit.Text(Root, "EventHint", "1~3 카드 선택 · S 건너뛰기 · Enter 확정 · D 런 덱 · Esc " + (_event.CanCancelCards ? "선택지로" : "일시정지"), 24, 0f, -470f, 1500f, 44f);
        }

        void DrawPrize()
        {
            UiKit.Shrink(UiKit.Text(Root, "EventBody", Text("opt1.result.branch1"), 26, 0f, 185f, 1640f, 88f));
            for (int i = 1; i <= 2; i++)
            {
                int prize = i;
                bool selected = _choice == prize;
                var tile = ChoiceTile.Draw(Root, "EventPrize_" + prize, prize == 1 ? "HP 회복" : "골드",
                    prize == 1 ? "HP +" + _event.PrizeHealActual + " (최대 " + _event.PrizeHeal + ")" : "골드 +" + _event.PrizeGold, selected ? "선택됨" : prize.ToString(),
                    prize == 1 ? -290f : 290f, -55f, 550f, 300f, selected, true, () => ChoosePrize(prize), () => { if (selected) TakePrize(); else ChoosePrize(prize); });
                if (selected || First == null) First = tile;
            }
            UiKit.Button(Root, "EventConfirm", "선택 확정", 0f, -340f, 420f, 72f, TakePrize, 28).interactable = _choice == 1 || _choice == 2;
            UiKit.Text(Root, "EventHint", "1~2 선택 · Enter 확정 · D 런 덱 · Esc 일시정지", 24, 0f, -470f, 1500f, 44f);
        }

        void ChoosePrize(int prize)
        {
            _choice = prize;
            Host.Redraw();
        }

        void TakePrize()
        {
            if (_choice == 1 || _choice == 2) Send(new OfficialEventRequest { Option = 1, IntermediateChoice = _choice - 1 });
        }

        // ===== 입력 =====

        string Text(string part) => Host.Display.OfficialText("event." + _event.EventId + "." + part);

        internal override void ReadKeys(Keyboard keys)
        {
            if (keys.dKey.wasPressedThisFrame) Host.OpenDeck();
            else if (_event == null) return;
            else if (_event.Step == RunEventStep.Cards) _cards.ReadKeys(keys);
            else
            {
                int number = NumberKey(keys, _event.Step == RunEventStep.WagerPrize ? 2 : _event.Options.Count);
                if (number == 0) return;
                if (_event.Step == RunEventStep.WagerPrize) ChoosePrize(number);
                else Choose(_event.Options[number - 1]);
            }
        }

        internal override bool Escape()
        {
            if (_event == null) return false;
            if (_event.Step == RunEventStep.Cards && _event.CanCancelCards) { Cancel(); return true; }
            if (_event.Step != RunEventStep.Options || _choice == 0) return false;
            _choice = 0;
            Host.Redraw();
            return true;
        }
    }

    /// <summary>SCR-08 휴식. 회복·노드 버프·정화 중 하나를 고른다. 버프 후보가 항상 있어 고를 것이 없는 휴식은 없다 (DC-EVT-05).</summary>
    sealed class RunRestPanel : RunScreenPanel
    {
        const int Heal = 1, Buff = 2, Purify = 3;
        /// <summary>0이면 기능 고르기, <see cref="Buff"/>·<see cref="Purify"/>면 그 안의 대상 고르기.</summary>
        int _page;
        int _choice;
        RunViewModel _view;
        IReadOnlyList<RunBuffView> _debuffs;

        internal override void Render(RunViewModel view)
        {
            _view = view;
            _debuffs = view.Run.FloorDebuffs.Where(d => d.Purifiable).ToList();
            RunHud.Draw(Host, Root, view.Run);
            if (view.NodeEffectConfirmed)
            {
                First = NodeOutcomePage.Draw(Host, Root, "휴식 결과", view.Outcome);
                return;
            }
            UiKit.Text(Root, "RestTitle", _page == Buff ? "휴식 · 노드 버프 하나 선택" : _page == Purify ? "휴식 · 정화할 디버프 선택" : "휴식 · 한 가지만 할 수 있습니다", 40, 0f, 265f, 1500f, 60f);
            UiKit.Text(Root, "RestHp", "HP " + view.Run.Hp + "/" + view.Run.MaxHp, 30, 0f, 195f, 760f, 56f);
            var tiles = Tiles();
            float width = Mathf.Min(550f, 1740f / tiles.Count - 30f), x = -(width + 30f) * (tiles.Count - 1) / 2f;
            for (int i = 0; i < tiles.Count; i++, x += width + 30f)
            {
                int number = i + 1;
                bool selected = _choice == number;
                var tile = ChoiceTile.Draw(Root, "Rest_" + number, number + ". " + tiles[i].title, tiles[i].body, selected ? "선택됨" : tiles[i].foot, x, -55f, width, 400f, selected, tiles[i].open,
                    () => Choose(number), () => { if (selected) Confirm(); else Choose(number); });
                tile.interactable = tiles[i].open;
                if (selected || First == null && tiles[i].open) First = tile;
            }
            UiKit.Button(Root, "RestConfirm", "선택 확정", _page == 0 ? 0f : 230f, -340f, 420f, 72f, Confirm, 28).interactable = _choice > 0;
            if (_page != 0) UiKit.Button(Root, "RestBack", "뒤로", -230f, -340f, 420f, 72f, Back, 28);
            if (view.RejectedReason != null) UiKit.Text(Root, "RestReason", "지금은 할 수 없습니다. (" + view.RejectedReason + ")", 26, 0f, -410f, 1500f, 44f);
            UiKit.Text(Root, "RestHint", "1~" + tiles.Count + " 선택 · Enter 확정 · D 런 덱 · Esc " + (_page != 0 ? "뒤로" : "선택 해제/일시정지"), 24, 0f, -470f, 1500f, 44f);
        }

        List<(string title, string body, string foot, bool open)> Tiles()
        {
            if (_page == Buff)
                return _view.Rest.BuffCandidates.Select(b => (Host.NameOf(b.Id), RunLabels.BuffEffect(Host, b.Id, b.Value) + "\n\n기간은 얻은 뒤 공개됩니다.", "", true)).ToList();
            if (_page == Purify)
                return _debuffs.Select(d => (Host.NameOf(d.DefinitionId), "수치 " + d.Value, "", true)).ToList();
            var heal = _view.RestHeal;
            return new List<(string, string, string, bool)>
            {
                ("회복", "HP +" + heal.Actual + "\n요청량 " + heal.Requested + " (최대 HP의 30%)", heal.CanHeal ? "" : "HP가 가득함", heal.CanHeal),
                ("노드 버프", "셋 중 하나를 얻습니다.\n\n" + string.Join("\n", _view.Rest.BuffCandidates.Select(b => Host.NameOf(b.Id) + ": " + RunLabels.BuffEffect(Host, b.Id, b.Value))), "", true),
                ("정화", _debuffs.Count == 0 ? "층 디버프를 하나 없앱니다." : "층 디버프를 하나 없앱니다.\n\n" + string.Join("\n", _debuffs.Select(d => Host.NameOf(d.DefinitionId) + " " + d.Value)),
                    _debuffs.Count == 0 ? "정화할 디버프 없음" : "", _debuffs.Count > 0)
            };
        }

        void Choose(int number)
        {
            if (Host.GuideOpen || !Tiles()[number - 1].open) return;
            _choice = number;
            Host.Redraw();
        }

        void Confirm()
        {
            int at = _choice - 1;
            if (at < 0) return;
            if (_page == Buff) Send(s => s.RestAcquireBuff(_view.Rest.BuffCandidates[at].Id));
            else if (_page == Purify) Send(s => s.RestPurify(_debuffs[at].InstanceSequence));
            else if (_choice == Heal) Send(s => s.RestHeal());
            else if (_choice == Purify && _debuffs.Count == 1) Send(s => s.RestPurify(_debuffs[0].InstanceSequence));
            else Open(_choice);
        }

        void Send(Func<RunScreenSession, bool> command) => Host.Submit(UiInputRequest.Progress, command);

        void Open(int page)
        {
            if (Host.GuideOpen) return;
            _page = page;
            _choice = 0;
            Host.Redraw();
        }

        void Back() => Open(0);

        internal override void ReadKeys(Keyboard keys)
        {
            if (keys.dKey.wasPressedThisFrame) { Host.OpenDeck(); return; }
            if (_view.NodeEffectConfirmed) return;
            int number = NumberKey(keys, Math.Min(9, Tiles().Count));
            if (number > 0) Choose(number);
        }

        internal override bool Escape()
        {
            if (_view.NodeEffectConfirmed || _page == 0 && _choice == 0) return false;
            Back();
            return true;
        }
    }
}
