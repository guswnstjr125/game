using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace DarkLegion.UI
{
    public sealed class CardPickRow
    {
        public int InstanceId;
        public string Label = "";
        public bool Enabled = true;
        /// <summary>고를 수 없는 이유 또는 가격 같은 보조 문구.</summary>
        public string Note = "";
    }

    /// <summary>
    /// 공용 카드 선택 창 (`37` §2.9). 상점 카드 제거와 정화의 물이 같이 쓴다. 고를 수 없는 카드는 어둡게 두고 이유를 적는다.
    /// 규칙은 모르고, 확인하면 고른 개체 ID만 콜백으로 넘긴다.
    /// </summary>
    public sealed class CardPickView : MonoBehaviour
    {
        const int Columns = 7;

        string _title = "";
        string _confirmText = "확인";
        List<CardPickRow> _rows = new List<CardPickRow>();
        Func<int, string> _preview;
        Action<int> _onConfirm;
        Action _onCancel;
        int _selected = -1;
        Font _font;
        Sprite _white;
        GameObject _canvasGo;
        GameObject _eventsGo;
        RectTransform _content;
        Text _previewText;
        Button _confirm;

        public static CardPickView Open(string title, string confirmText, IEnumerable<CardPickRow> rows, Func<int, string> preview,
            Action<int> onConfirm, Action onCancel)
        {
            var go = new GameObject("CardPick");
            var view = go.AddComponent<CardPickView>();
            view._title = title;
            view._confirmText = confirmText;
            view._rows = new List<CardPickRow>(rows);
            view._preview = preview;
            view._onConfirm = onConfirm;
            view._onCancel = onCancel;
            return view;
        }

        void Start()
        {
            _font = BattleScreenView.LoadFont();
            _white = BattleScreenView.White();
            Build();
            Render();
        }

        void OnDestroy()
        {
            if (_canvasGo != null) Destroy(_canvasGo);
            if (_eventsGo != null) Destroy(_eventsGo);
        }

        public void Close()
        {
            if (_canvasGo != null) _canvasGo.SetActive(false);
            Destroy(gameObject);
        }

        void Build()
        {
            _canvasGo = new GameObject("CardPickCanvas");
            var canvas = _canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.overrideSorting = true;
            canvas.sortingOrder = 90;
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
            Box(root, new Color(0.04f, 0.04f, 0.06f, 0.97f), 1920f, 1080f, 0f, 0f, "Backdrop");
            Label(Box(root, new Color(0f, 0f, 0f, 0f), 1800f, 60f, 0f, 480f, "Title"), _title, 32);
            _content = NewRect("Content", root);
            Stretch(_content);
            _previewText = Label(Box(root, new Color(0.1f, 0.1f, 0.12f, 1f), 1500f, 70f, 0f, -380f, "Preview"), "", 24);
            _confirm = AddButton(root, _confirmText, -170f, -470f, 300f, 64f, "PickConfirm", () =>
            {
                if (_selected >= 0) _onConfirm?.Invoke(_selected);
            });
            AddButton(root, "취소", 170f, -470f, 300f, 64f, "PickCancel", () => _onCancel?.Invoke());
        }

        void Render()
        {
            for (int i = _content.childCount - 1; i >= 0; i--) Destroy(_content.GetChild(i).gameObject);
            for (int i = 0; i < _rows.Count; i++)
            {
                var row = _rows[i];
                int col = i % Columns, line = i / Columns;
                bool picked = row.InstanceId == _selected;
                var color = picked ? new Color(0.6f, 0.45f, 0.12f, 1f)
                    : row.Enabled ? new Color(0.22f, 0.24f, 0.3f, 1f) : new Color(0.1f, 0.1f, 0.12f, 1f);
                var box = Box(_content, color, 250f, 76f, -750f + col * 250f, 400f - line * 84f, "Card" + row.InstanceId);
                var label = Label(box, row.Label + (row.Note.Length > 0 ? "\n" + row.Note : ""), 19);
                if (!row.Enabled) label.color = new Color(0.55f, 0.55f, 0.6f, 1f);
                var button = box.gameObject.AddComponent<Button>();
                button.targetGraphic = box.GetComponent<Image>();
                button.interactable = row.Enabled;
                int id = row.InstanceId;
                button.onClick.AddListener(() => { _selected = id; Render(); });
            }
            _confirm.interactable = _selected >= 0;
            _previewText.text = _selected >= 0 && _preview != null ? _preview(_selected) : "카드를 하나 고르세요.";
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
            rt.offsetMin = new Vector2(6f, 4f);
            rt.offsetMax = new Vector2(-6f, -4f);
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

        Button AddButton(RectTransform parent, string text, float x, float y, float w, float h, string name, Action action)
        {
            var box = Box(parent, new Color(0.22f, 0.24f, 0.3f, 1f), w, h, x, y, name);
            Label(box, text, 24);
            var button = box.gameObject.AddComponent<Button>();
            button.targetGraphic = box.GetComponent<Image>();
            button.onClick.AddListener(() => action());
            return button;
        }
    }
}
