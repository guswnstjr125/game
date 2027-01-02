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
    /// <summary>설명까지 보이는 큰 선택 칸. 보상·상점·이벤트·휴식이 함께 쓴다.</summary>
    static class ChoiceTile
    {
        /// <param name="onSubmit">초점이 있을 때의 <c>Enter</c>. 고른 칸이면 확정, 아니면 고르기로 쓴다.</param>
        internal static Button Draw(Transform root, string name, string title, string body, string foot, float x, float y, float width, float height,
            bool selected, bool open, Action onClick, Action onSubmit)
        {
            var tile = UiKit.Button(root, name, "", x, y, width, height, onClick, 24, onSubmit);
            float top = height / 2f;
            UiKit.Text(tile.transform, "TileTitle", title, 28, 0f, top - 34f, width - 24f, 48f);
            UiKit.Shrink(UiKit.Text(tile.transform, "TileBody", body, 24, 0f, 0f, width - 28f, height - 128f));
            UiKit.Text(tile.transform, "TileFoot", selected ? "✓ " + foot : foot, 28, 0f, -top + 36f, width - 24f, 48f);
            if (!open) tile.GetComponent<Image>().color = new Color(0.6f, 0.6f, 0.6f, 1f);
            if (selected) UiKit.Frame(tile.transform, width, height, 6f, UiKit.Focused);
            return tile;
        }

        /// <summary>21까지 줄여도 넘치는 카드 설명은 말줄임으로 두고 전체는 포인터나 초점으로 보인다 (RD-20 §7.7).</summary>
        internal static void FitCard(RunScreenController host, Button tile, string cardId)
        {
            var body = tile.GetComponentsInChildren<TMP_Text>().First(t => t.name == "TileBody");
            body.ForceMeshUpdate();
            if (!body.isTextOverflowing) return;
            body.overflowMode = TextOverflowModes.Ellipsis;
            host.Tip(tile.gameObject, host.NameOf(cardId), host.Display.CardDescription(cardId));
        }

        internal static string CardBody(RunScreenController host, string cardId) => RunLabels.Card(host.Official.Cards.Get(cardId)) + "\n\n" + host.Display.CardDescription(cardId);
    }

    /// <summary>카드 3택 1 줄. 보상과 이벤트가 함께 쓴다. 고른 뒤 확정하고, 확정 전에는 바꿀 수 있다.</summary>
    sealed class CardChoiceRow
    {
        const int Skip = -1;
        readonly RunScreenPanel _panel;
        readonly RunScreenController _host;
        readonly Transform _root;
        readonly string _name;
        readonly Action<int?> _confirm;
        int? _choice;
        IReadOnlyList<string> _cards;
        bool _canSkip;

        /// <param name="confirm">고른 카드 번호. null은 건너뛰기.</param>
        internal CardChoiceRow(RunScreenPanel panel, RunScreenController host, Transform root, string name, Action<int?> confirm)
        {
            _panel = panel;
            _host = host;
            _root = root;
            _name = name;
            _confirm = confirm;
        }

        internal void Draw(IReadOnlyList<string> cards, bool canSkip)
        {
            _cards = cards;
            _canSkip = canSkip;
            float x = -580f * (_cards.Count - 1) / 2f;
            for (int i = 0; i < _cards.Count; i++, x += 580f)
            {
                int at = i;
                var tile = ChoiceTile.Draw(_root, _name + "Card_" + (i + 1), _host.NameOf(_cards[i]), ChoiceTile.CardBody(_host, _cards[i]), _choice == i ? "선택됨" : (i + 1).ToString(),
                    x, -55f, 550f, 400f, _choice == i, true, () => Choose(at), () => { if (_choice == at) Confirm(); else Choose(at); });
                ChoiceTile.FitCard(_host, tile, _cards[i]);
                if (_choice == i || _panel.First == null) _panel.First = tile;
            }
            if (_canSkip)
            {
                var skip = UiKit.Button(_root, _name + "Skip", (_choice == Skip ? "✓ " : "") + "카드 건너뛰기 (S)", -230f, -340f, 420f, 72f, () => Choose(Skip), 28,
                    () => { if (_choice == Skip) Confirm(); else Choose(Skip); });
                if (_choice == Skip)
                {
                    UiKit.Frame(skip.transform, 420f, 72f, 5f, UiKit.Focused);
                    _panel.First = skip;
                }
            }
            UiKit.Button(_root, _name + "Confirm", "선택 확정", _canSkip ? 230f : 0f, -340f, 420f, 72f, Confirm, 28).interactable = _choice != null;
        }

        void Choose(int choice)
        {
            if (_host.GuideOpen) return;
            _choice = choice;
            _host.Redraw();
        }

        void Confirm()
        {
            if (_choice != null) _confirm(_choice == Skip ? null : _choice);
        }

        internal void ReadKeys(Keyboard keys)
        {
            int number = RunScreenPanel.NumberKey(keys, _cards.Count);
            if (number > 0) Choose(number - 1);
            else if (_canSkip && keys.sKey.wasPressedThisFrame) Choose(Skip);
        }
    }

    /// <summary>SCR-05 전투 보상. 후보는 저장이 끝난 세션 값만 읽는다.</summary>
    sealed class RunRewardPanel : RunScreenPanel
    {
        CardChoiceRow _cards;

        internal override void Render(RunViewModel view)
        {
            var run = view.Run;
            var reward = view.Reward;
            bool canSkip = reward == null || reward.CanSkipCard;
            _cards ??= new CardChoiceRow(this, Host, Root, "Reward", card => Host.Submit(UiInputRequest.Progress, s => s.ConfirmReward(card)));
            RunHud.Draw(Host, Root, run);
            UiKit.Text(Root, "RewardTitle", reward == null ? "특수 전투 승리" : reward.IsTopReward ? "승리 보상 · 반드시 1장 선택" : "승리 보상 · 카드 1장 선택", 40, 0f, 265f, 1500f, 60f);
            int gold = reward?.Gold ?? view.SpecialGold, heal = reward?.VictoryHealRequested ?? view.SpecialHeal;
            UiKit.Text(Root, "RewardGains", "골드 +" + gold + (heal > 0 ? "      회복 " + view.RewardHealActual + " (최대 " + heal + ")" : ""),
                30, reward?.RelicChannel == null ? 0f : -330f, 195f, 760f, 56f);
            if (reward != null)
            {
                if (reward.RelicOfferId != null)
                {
                    var relic = UiKit.Button(Root, "RewardRelic", "유물 +  " + Host.NameOf(reward.RelicOfferId), 330f, 195f, 520f, 60f, () => { }, 28);
                    Host.Tip(relic.gameObject, RunLabels.RelicKind(Host.Display, reward.RelicOfferId) + " · " + Host.NameOf(reward.RelicOfferId), Host.Display.RelicDescription(reward.RelicOfferId));
                }
                else if (reward.RelicChannel != null) UiKit.Text(Root, "RewardRelicNone", "남은 유물 없음", 28, 330f, 195f, 520f, 60f);
            }

            _cards.Draw(reward != null ? reward.CardChoices : view.SpecialCards, canSkip);
            UiKit.Text(Root, "RewardHint", "1~3 카드 선택" + (canSkip ? " · S 건너뛰기" : "") + " · Enter 확정 · D 런 덱 · Esc 일시정지", 24, 0f, -470f, 1500f, 44f);
        }

        internal override void ReadKeys(Keyboard keys)
        {
            if (keys.dKey.wasPressedThisFrame) Host.OpenDeck();
            else _cards.ReadKeys(keys);
        }
    }

    /// <summary>SCR-07 상점. 진열·판매·한도는 세션 값만 읽고, 거래는 공식 세션 명령으로만 한다.</summary>
    sealed class RunShopPanel : RunScreenPanel
    {
        string _offer;
        RunShopView _shop;
        RunSummaryView _run;

        internal override void Render(RunViewModel view)
        {
            _shop = view.ShopSlots;
            _run = view.Run;
            var selected = _shop.Slots.FirstOrDefault(s => s.OfferId == _offer && s.State == ShopSlotState.OnSale);
            if (selected == null) _offer = null;
            RunHud.Draw(Host, Root, _run);
            UiKit.Text(Root, "ShopTitle", "상점      골드 " + _run.Gold, 40, 0f, 270f, 1500f, 60f);
            for (int i = 0; i < _shop.Slots.Count; i++) DrawSlot(_shop.Slots[i], (i - 2) * 372f);

            var buy = UiKit.Button(Root, "ShopBuy", selected == null ? "상품을 고르세요" : "구매  " + selected.Price + " 골드", -660f, -300f, 400f, 72f, Buy, 28);
            buy.interactable = selected != null && selected.CanBuy;
            var remove = UiKit.Button(Root, "ShopRemove", "카드 제거 (X)  " + _shop.RemovalPrice + " 골드\n" + (_shop.RemovalUsed ? "이번 방문에서 사용함" : !_shop.CanAffordRemoval ? "골드 부족" : "남은 횟수 " + _shop.RemovalsRemaining + (_shop.RemovalLimit > 1 ? "/" + _shop.RemovalLimit : "")),
                -220f, -300f, 400f, 84f, OpenRemoval, 26);
            remove.interactable = _shop.CanRemove;
            if (_shop.HasSeal)
                UiKit.Button(Root, "ShopRefresh", "새로고침 (R)  무료\n" + (_shop.RefreshUsed ? "이번 방문에서 사용함" : _shop.CanRefresh ? "남은 횟수 1/1" : "바꿀 상품 없음"), 220f, -300f, 400f, 84f, Refresh, 26)
                    .interactable = _shop.CanRefresh;
            UiKit.Button(Root, "ShopLeave", "나가기", 660f, -300f, 400f, 72f, Leave, 28);
            string reason = Reason(view.RejectedReason);
            if (reason != null) UiKit.Text(Root, "ShopReason", reason, 28, 0f, -390f, 1500f, 50f);
            UiKit.Text(Root, "ShopHint", "1~5 상품 선택 · Enter 구매 · X 카드 제거" + (_shop.HasSeal ? " · R 새로고침" : "") + " · D 런 덱 · Esc 선택 해제/일시정지", 24, 0f, -470f, 1700f, 44f);
            if (First == null) First = Root.GetComponentsInChildren<Button>().First(b => b.name == "ShopLeave");

            // 마지막 카드 제거는 규칙이 확인을 요구한다. 확인 창은 언제나 취소가 기본이다 (UI5-1).
            if (view.Shop.HasPendingLethalRemoval)
            {
                int generation = view.Shop.PendingRemovalGeneration, card = view.Shop.PendingRemovalCardInstanceId.Value;
                Host.Confirm("마지막 카드 제거", "선택하면 런 덱이 0장이 되어 패배합니다.\n제거 비용 " + _shop.RemovalPrice + " 골드도 돌아오지 않습니다.", "제거하고 패배",
                    () => Host.Submit(UiInputRequest.Progress, s => s.RemoveShopCard(card, true, generation)),
                    () => Host.Submit(UiInputRequest.Progress, s => { s.CancelShopRemoval(); return true; }));
            }
        }

        void DrawSlot(ShopSlotView slot, float x)
        {
            string number = (slot.Slot + 1).ToString();
            if (slot.State == ShopSlotState.Empty)
            {
                UiKit.Box(Root, "ShopEmpty_" + number, UiKit.Panel, x, 10f, 356f, 440f);
                UiKit.Text(Root, "ShopEmptyText_" + number, KindName(slot.Kind) + "\n상품 없음", 28, x, 10f, 330f, 120f);
                return;
            }
            bool selected = slot.OfferId == _offer;
            string foot = slot.State == ShopSlotState.Sold ? "판매 완료" : slot.CanAfford ? slot.Price + " 골드" : slot.Price + " 골드 · 부족";
            var tile = ChoiceTile.Draw(Root, "ShopSlot_" + number, number + ". " + Host.NameOf(slot.DefinitionId), Body(slot), foot, x, 10f, 356f, 440f, selected, slot.CanBuy,
                () => Choose(slot), () => { if (selected) Buy(); else Choose(slot); });
            tile.interactable = slot.State == ShopSlotState.OnSale;
            if (selected || First == null && tile.interactable) First = tile;
        }

        string Body(ShopSlotView slot)
        {
            switch (slot.Kind)
            {
                case OfficialShopItemKind.Relic: return "일반 유물\n\n" + Host.Display.RelicDescription(slot.DefinitionId);
                case OfficialShopItemKind.NodeBuff:
                    return "노드 버프\n\n" + RunLabels.BuffEffect(Host, slot.DefinitionId, slot.BuffValue) + "\n\n지속 기간은 산 뒤에 정해집니다.";
                default: return ChoiceTile.CardBody(Host, slot.DefinitionId);
            }
        }

        static string KindName(OfficialShopItemKind kind) => kind == OfficialShopItemKind.Relic ? "유물" : kind == OfficialShopItemKind.NodeBuff ? "노드 버프" : "카드";

        void Choose(ShopSlotView slot)
        {
            if (Host.GuideOpen || slot.State != ShopSlotState.OnSale) return;
            _offer = slot.OfferId;
            Host.Redraw();
        }

        void Buy()
        {
            string offer = _offer;
            if (offer == null || !_shop.Slots.Any(s => s.OfferId == offer && s.CanBuy)) return;
            Host.Submit(UiInputRequest.Progress, s => s.BuyShopOffer(offer));
        }

        void Refresh()
        {
            if (_shop.CanRefresh) Host.Submit(UiInputRequest.Progress, s => s.RefreshShop());
        }

        /// <summary>런 덱의 모든 카드가 후보다 (RD-12 §6.2). 화면이 후보를 걸러 만들지 않는다.</summary>
        void OpenRemoval()
        {
            if (Host.GuideOpen || !_shop.CanRemove) return;
            Host.OpenCards("제거할 카드 1장 고르기 · " + _shop.RemovalPrice + " 골드", _run.Deck.Select(c => new CardListItem { Key = c.InstanceId, CardId = c.CardId }).ToList(), new CardListPick
            {
                Accept = "제거",
                Done = keys => Host.Submit(UiInputRequest.Progress, s => s.RemoveShopCard(keys[0]))
            });
        }

        void Leave()
        {
            if (Host.GuideOpen) return;
            if (!_shop.CanStillBuy) { Go(); return; }
            Host.Confirm("상점 나가기", "아직 살 수 있는 상품이 있습니다.\n나가면 이 상점으로 돌아올 수 없습니다.", "나가기", Go);
        }

        void Go() => Host.Submit(UiInputRequest.Progress, s => s.LeaveShop());

        internal override void ReadKeys(Keyboard keys)
        {
            int number = NumberKey(keys, _shop.Slots.Count);
            if (number > 0) Choose(_shop.Slots[number - 1]);
            else if (keys.rKey.wasPressedThisFrame) Refresh();
            else if (keys.xKey.wasPressedThisFrame) OpenRemoval();
            else if (keys.dKey.wasPressedThisFrame) Host.OpenDeck();
        }

        internal override bool Escape()
        {
            if (_offer == null) return false;
            _offer = null;
            Host.Redraw();
            return true;
        }

        static string Reason(string code)
        {
            switch (code)
            {
                case null:
                case "Cancelled":
                case "NeedsLethalConfirmation": return null;
                case "InsufficientGold": return "골드가 부족합니다.";
                case "OfferAlreadySold": return "이미 산 상품입니다.";
                case "RemovalLimitReached": return OfficialShopPrices.MaxRemovalsPerVisit <= 1 ? "카드 제거는 방문마다 한 번입니다." : "카드 제거는 방문마다 " + OfficialShopPrices.MaxRemovalsPerVisit + "회까지입니다.";
                case "RefreshLimitReached": return "새로고침은 방문마다 한 번입니다.";
                case "NoRefreshCandidates": return "새로 진열할 상품이 없습니다.";
                default: return "지금은 할 수 없습니다. (" + code + ")";
            }
        }
    }
}
