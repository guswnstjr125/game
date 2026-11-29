using System;
using System.Linq;
using DarkLegion.Core;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace DarkLegion.UI
{
    /// <summary>
    /// 상점 화면 (`37` §2.8, D-62). 카드 5장·유물 1개·소모품 1개의 가격·구매 상태, 골드, 새로고침·카드 제거·떠나기.
    /// 규칙과 저장은 모른다. 맵이 <see cref="Capture"/>로 스냅샷을 넘기고 각 버튼은 맵의 콜백이 Core 규칙과 저장으로 처리한다.
    /// </summary>
    public sealed class ShopScreenView : MonoBehaviour
    {
        internal Func<ShopSnapshot> Capture;
        internal Func<string, string> NameOf = id => id;
        internal Func<ShopOfferView, string> Describe = offer => "";
        internal Func<string, string> CardLine = id => id;
        internal string NodeId = "";
        /// <summary>규칙상 할 수 없어 저장하지 않은 마지막 요청의 안내.</summary>
        internal string Notice = "";
        internal Action<int> OnBuy;
        internal Action OnRefresh;
        internal Action<int> OnRemove;
        internal Action OnLeave;

        Font _font;
        Sprite _white;
        GameObject _canvasGo;
        GameObject _eventsGo;
        RectTransform _content;
        Text _header;
        CardPickView _pick;

        void Start()
        {
            _font = BattleScreenView.LoadFont();
            _white = BattleScreenView.White();
            BuildChrome();
            Refresh();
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
            ClosePick();
            if (_canvasGo != null) Destroy(_canvasGo);
            if (_eventsGo != null) Destroy(_eventsGo);
        }

        public void ClosePick()
        {
            if (_pick != null) _pick.Close();
            _pick = null;
        }

        public void Refresh()
        {
            if (_content == null || Capture == null) return;
            var snap = Capture();
            _header.text = "상점 · " + NodeId + "    골드 " + snap.Gold + "    이번 런 남은 제거: " + snap.RemovalsLeft + "회    소모품 "
                + snap.ConsumableCount + "/" + snap.ConsumableLimit;
            for (int i = _content.childCount - 1; i >= 0; i--) Destroy(_content.GetChild(i).gameObject);

            foreach (var offer in snap.Offers)
            {
                float x, y;
                float w = 340f;
                if (offer.Kind == ShopItemKind.Card) { x = -720f + offer.Slot * 360f; y = 285f; }
                else if (offer.Kind == ShopItemKind.Relic) { x = -360f; y = -35f; w = 500f; }
                else { x = 360f; y = -35f; w = 500f; }
                string kind = offer.Kind == ShopItemKind.Card ? "카드" : offer.Kind == ShopItemKind.Relic ? "유물" : "소모품";
                float h = offer.Kind == ShopItemKind.Card ? 210f : 184f;
                var info = Box(_content, offer.Sold ? new Color(0.1f, 0.1f, 0.12f, 1f) : new Color(0.16f, 0.17f, 0.22f, 1f),
                    w, h, x, y, "Offer" + offer.Slot);
                var color = offer.Sold ? new Color(0.55f, 0.55f, 0.6f, 1f) : Color.white;
                var title = Label(info, kind + " · " + NameOf(offer.Id), 21);
                title.rectTransform.anchorMin = new Vector2(0f, 1f);
                title.rectTransform.offsetMin = new Vector2(8f, -48f);
                title.color = color;
                AddOfferDescription(info, Describe(offer), color, w);
                string label = offer.Sold ? "판매 완료" : "구매 (" + offer.Price + " 골드)";
                int slot = offer.Slot;
                var buy = AddButton(label, x, y - h / 2f - 38f, w, 56f, "Buy" + offer.Slot, () => OnBuy(slot));
                buy.interactable = offer.CanBuy;
                if (!offer.Sold && offer.Reason.Length > 0)
                    AddText(offer.Reason, 18, x, y - h / 2f - 92f, w, 36f, "Reason" + offer.Slot, new Color(1f, 0.55f, 0.5f, 1f));
            }

            var refresh = AddButton(snap.RefreshFree ? "새로고침 (무료)" : "새로고침 (" + snap.RefreshPrice + " 골드)", -440f, -400f, 340f, 64f, "Refresh", () => OnRefresh());
            refresh.interactable = snap.CanRefresh;
            var remove = AddButton("카드 제거", 0f, -400f, 340f, 64f, "RemoveCard", OpenRemove);
            remove.interactable = snap.RemovalsLeft > 0 && snap.Deck.Any(c => c.CanRemove);
            AddButton("떠나기", 440f, -400f, 340f, 64f, "LeaveShop", () => OnLeave());
            string note = snap.CanRefresh ? "" : snap.RefreshReason.Length > 0 ? "새로고침: " + snap.RefreshReason : "";
            if (snap.RemovalsLeft == 0) note += (note.Length > 0 ? "    " : "") + "카드 제거: 이번 런의 제거 횟수를 모두 썼습니다.";
            else if (!remove.interactable) note += (note.Length > 0 ? "    " : "") + "카드 제거: " + NotEnoughGoldOrNone(snap);
            if (Notice.Length > 0) note = Notice + (note.Length > 0 ? "    " : "") + note;
            AddText(note, 20, 0f, -460f, 1700f, 36f, "ShopNote", new Color(1f, 0.55f, 0.5f, 1f));
        }

        static string NotEnoughGoldOrNone(ShopSnapshot snap) =>
            snap.Deck.Any(c => c.Reason == ShopScreenSession.NotEnoughGold) ? ShopScreenSession.NotEnoughGold : "제거할 수 있는 카드가 없습니다.";

        void OpenRemove()
        {
            if (_pick != null || Capture == null) return;
            var snap = Capture();
            var rows = snap.Deck.Select(c => new CardPickRow
            {
                InstanceId = c.InstanceId,
                Label = (c.IsCurse ? "[저주] " : "") + NameOf(c.CardId),
                Enabled = c.CanRemove,
                Note = c.Reason.Length > 0 ? c.Reason : c.Price + " 골드"
            });
            _pick = CardPickView.Open("제거할 카드를 고르세요.", "제거", rows,
                id =>
                {
                    var card = Capture().Deck.FirstOrDefault(c => c.InstanceId == id);
                    return card == null ? "" : CardLine(card.CardId) + "\n제거 가격 " + card.Price + " 골드";
                },
                id => OnRemove(id),
                ClosePick);
        }

        void BuildChrome()
        {
            _canvasGo = new GameObject("ShopCanvas");
            var canvas = _canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = _canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            _canvasGo.AddComponent<GraphicRaycaster>();
            if (FindFirstObjectByType<EventSystem>() == null)
            {
                _eventsGo = new GameObject("EventSystem");
                _eventsGo.AddComponent<EventSystem>();
                _eventsGo.AddComponent<InputSystemUIInputModule>();
            }
            var root = NewRect("Root", _canvasGo.transform);
            Stretch(root);
            Box(root, new Color(0.05f, 0.05f, 0.07f, 1f), 1920f, 1080f, 0f, 0f, "Backdrop");
            var bar = Box(root, new Color(0.08f, 0.08f, 0.1f, 1f), 1900f, 56f, 0f, 490f, "Header");
            _header = Label(bar, "", 24);
            _content = NewRect("Content", root);
            Stretch(_content);
        }

        static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        static RectTransform NewRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return go.GetComponent<RectTransform>();
        }

        RectTransform Box(Transform parent, Color color, float w, float h, float x, float y, string name)
        {
            var rt = NewRect(name, parent);
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(w, h);
            rt.anchoredPosition = new Vector2(x, y);
            var image = rt.gameObject.AddComponent<Image>();
            image.sprite = _white;
            image.color = color;
            return rt;
        }

        Text Label(RectTransform parent, string text, int size)
        {
            var rt = NewRect("Label", parent);
            Stretch(rt);
            rt.offsetMin = new Vector2(8f, 6f);
            rt.offsetMax = new Vector2(-8f, -6f);
            var label = rt.gameObject.AddComponent<Text>();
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

        void AddOfferDescription(RectTransform offer, string description, Color color, float width)
        {
            var viewport = NewRect("Description", offer);
            Stretch(viewport);
            viewport.offsetMin = new Vector2(0f, 8f);
            viewport.offsetMax = new Vector2(0f, -48f);
            viewport.gameObject.AddComponent<RectMask2D>();

            var label = Label(viewport, description, 20);
            label.alignment = TextAnchor.UpperCenter;
            label.color = color;
            float space = offer.sizeDelta.y - 56f;
            var settings = label.GetGenerationSettings(new Vector2(width - 16f, 0f));
            float requiredHeight = label.cachedTextGeneratorForLayout.GetPreferredHeight(description, settings) / label.pixelsPerUnit + 12f;
            if (requiredHeight <= space) return;

            viewport.offsetMin = new Vector2(0f, 32f);
            var hint = Label(offer, "설명 스크롤", 16);
            hint.rectTransform.anchorMax = new Vector2(1f, 0f);
            hint.rectTransform.offsetMax = new Vector2(-8f, 28f);
            hint.color = color;

            var content = label.rectTransform;
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.sizeDelta = new Vector2(-16f, requiredHeight);
            content.anchoredPosition = new Vector2(0f, -6f);
            var scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 36f;
            label.raycastTarget = true;
        }

        void AddText(string text, int size, float x, float y, float w, float h, string name, Color color)
        {
            var box = Box(_content, new Color(0f, 0f, 0f, 0f), w, h, x, y, name);
            box.GetComponent<Image>().raycastTarget = false;
            Label(box, text, size).color = color;
        }

        Button AddButton(string text, float x, float y, float w, float h, string name, Action action)
        {
            var box = Box(_content, new Color(0.22f, 0.24f, 0.3f, 1f), w, h, x, y, name);
            Label(box, text, 22);
            var button = box.gameObject.AddComponent<Button>();
            button.targetGraphic = box.GetComponent<Image>();
            button.onClick.AddListener(() => action());
            return button;
        }
    }
}
