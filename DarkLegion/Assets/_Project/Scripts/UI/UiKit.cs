using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace DarkLegion.UI
{
    /// <summary>새 런 화면들이 함께 쓰는 uGUI 조립 도우미. 기준 해상도 1920×1080, 글자 21 이상, 누를 수 있는 크기 48 이상 (§7.7).</summary>
    static class UiKit
    {
        internal static readonly Color Back = new Color(0.06f, 0.06f, 0.08f, 1f);
        internal static readonly Color Panel = new Color(0.10f, 0.11f, 0.15f, 1f);
        internal static readonly Color Card = new Color(0.16f, 0.18f, 0.24f, 1f);
        internal static readonly Color Control = new Color(0.22f, 0.26f, 0.36f, 1f);
        internal static readonly Color Hover = new Color(0.27f, 0.32f, 0.44f, 1f);
        internal static readonly Color Focused = new Color(1f, 0.80f, 0.30f, 1f);
        internal static readonly Color Accent = new Color(0.30f, 0.44f, 0.62f, 1f);

        internal static RectTransform Canvas(Transform parent, string name, int order)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            go.transform.SetParent(parent, false);
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = order;
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            return go.GetComponent<RectTransform>();
        }

        internal static RectTransform Stretch(Transform parent, string name)
        {
            var rt = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            return rt;
        }

        /// <summary>가운데가 원점인 상자.</summary>
        internal static RectTransform Box(Transform parent, string name, Color color, float x, float y, float width, float height)
        {
            var rt = new GameObject(name, typeof(RectTransform), typeof(Image)).GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.sizeDelta = new Vector2(width, height);
            rt.anchoredPosition = new Vector2(x, y);
            rt.GetComponent<Image>().color = UiPalette.Map(color);
            return rt;
        }

        /// <summary>안쪽 테두리 네 변. 색만으로 선택을 알리지 않는다 (§7.7).</summary>
        internal static void Frame(Transform parent, float width, float height, float thickness, Color color)
        {
            void Side(float x, float y, float w, float h)
            {
                var side = Box(parent, "Frame", color, x, y, w, h);
                side.GetComponent<Image>().raycastTarget = false;
            }
            Side(0f, height / 2f - thickness / 2f, width, thickness);
            Side(0f, -height / 2f + thickness / 2f, width, thickness);
            Side(-width / 2f + thickness / 2f, 0f, thickness, height);
            Side(width / 2f - thickness / 2f, 0f, thickness, height);
        }

        /// <summary>세로로 넘기는 목록. 돌려주는 칸에 가운데 원점으로 내용을 놓는다.</summary>
        internal static RectTransform Scroll(Transform parent, string name, float x, float y, float width, float height, float contentHeight, out ScrollRect scroll)
        {
            var view = Box(parent, name, Panel, x, y, width, height);
            view.gameObject.AddComponent<RectMask2D>();
            var content = new GameObject("Content", typeof(RectTransform)).GetComponent<RectTransform>();
            content.SetParent(view, false);
            content.anchorMin = content.anchorMax = content.pivot = new Vector2(0.5f, 0.5f);
            content.sizeDelta = new Vector2(width, contentHeight);
            scroll = view.gameObject.AddComponent<ScrollRect>();
            scroll.content = content;
            scroll.viewport = view;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 60f;
            return content;
        }

        /// <summary>
        /// 가로로 넘기는 한 줄 (RD-20 §13 유물 바). 내용이 창보다 넓을 때만 넘긴다: 휠(아래로 굴리면 다음), 끌기, 초점 이동.
        /// 남은 것이 있는 쪽 끝에 화살표를 보인다.
        /// </summary>
        internal static ChipRow ScrollRow(Transform parent, string name, float x, float y, float width, float height, float contentWidth, float at = 0f)
        {
            bool over = contentWidth > width + 0.5f;
            float window = over ? width - 2f * ChipRow.Edge : width;
            var view = Box(parent, name, Color.clear, x, y, window, height);
            view.GetComponent<Image>().raycastTarget = over;
            view.gameObject.AddComponent<RectMask2D>();
            var content = new GameObject("Content", typeof(RectTransform)).GetComponent<RectTransform>();
            content.SetParent(view, false);
            content.anchorMin = content.anchorMax = content.pivot = new Vector2(0f, 0.5f);
            content.sizeDelta = new Vector2(Mathf.Max(window, contentWidth), height);
            var scroll = view.gameObject.AddComponent<ScrollRect>();
            scroll.content = content;
            scroll.viewport = view;
            scroll.vertical = false;
            scroll.horizontal = over;
            scroll.inertia = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = -60f;
            content.anchoredPosition = new Vector2(Mathf.Clamp(at, window - content.sizeDelta.x, 0f), 0f);
            var row = view.gameObject.AddComponent<ChipRow>();
            row.Scroll = scroll;
            if (!over) return row;
            row.Before = Text(parent, name + "Before", "◀", 21, x - width / 2f + ChipRow.Edge / 2f, y, ChipRow.Edge, 34f).gameObject;
            row.After = Text(parent, name + "After", "▶", 21, x + width / 2f - ChipRow.Edge / 2f, y, ChipRow.Edge, 34f).gameObject;
            return row;
        }

        internal static TMP_Text Text(Transform parent, string name, string text, int size, float x, float y, float width, float height,
            TextAlignmentOptions alignment = TextAlignmentOptions.Center)
        {
            var label = UiProductText.Label(parent, text, size, 0f, 0f);
            label.name = name;
            label.alignment = alignment;
            var rt = label.rectTransform;
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(width, height);
            rt.anchoredPosition = new Vector2(x, y);
            return label;
        }

        /// <summary>긴 문구는 넘칠 때만 21까지 줄인다 (§7.7).</summary>
        internal static TMP_Text Shrink(TMP_Text label)
        {
            label.fontSizeMax = label.fontSize;
            label.fontSizeMin = 21f;
            label.enableAutoSizing = true;
            return label;
        }

        internal static Button Button(Transform parent, string name, string text, float x, float y, float width, float height, Action onClick, int size = 26, Action onSubmit = null)
        {
            var box = Box(parent, name, Color.white, x, y, width, height);
            UiProductText.Label(box, text, size, 8f, 4f);
            var button = box.gameObject.AddComponent<SubmitButton>();
            button.Submitted = onSubmit;
            button.targetGraphic = box.GetComponent<Image>();
            var colors = button.colors;
            colors.normalColor = UiPalette.Map(Control);
            // 올린 버튼과 키보드 초점이 같은 색이면 어느 쪽이 Enter를 받는지 알 수 없다.
            colors.highlightedColor = UiPalette.Map(Hover);
            colors.selectedColor = UiPalette.Map(Accent);
            colors.pressedColor = UiPalette.Map(Back);
            colors.disabledColor = new Color(0.13f, 0.14f, 0.17f, 1f);
            colors.fadeDuration = 0f;
            button.colors = colors;
            // 화면에서 내린 버튼의 늦은 콜백은 다음 화면에 닿지 않는다 (RD-02 §8, RD-11 P02).
            button.onClick.AddListener(() => { if (button != null && button.isActiveAndEnabled) onClick(); });
            return button;
        }

        internal static void Clear(Transform parent)
        {
            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                var child = parent.GetChild(i).gameObject;
                child.SetActive(false);
                child.transform.SetParent(null, false);
                UnityEngine.Object.Destroy(child);
            }
        }

        /// <summary>uGUI 기본 이동에는 WASD도 들어 있다. A(자동 공격)와 D(덱)가 초점까지 옮기지 않게 화살표만 남긴다 (§7.4).</summary>
        internal static void MoveWithArrowsOnly(InputSystemUIInputModule module)
        {
            var move = module == null || module.move == null ? null : module.move.action;
            if (move == null) return;
            for (int i = 0; i < move.bindings.Count; i++)
                if (Array.IndexOf(new[] { "<Keyboard>/w", "<Keyboard>/a", "<Keyboard>/s", "<Keyboard>/d" }, move.bindings[i].path) >= 0)
                    move.ApplyBindingOverride(i, "");
        }

        internal static void Focus(Selectable target)
        {
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(target == null ? null : target.gameObject);
        }

        /// <summary>
        /// 방향키 이동을 <paramref name="scope"/> 안으로 묶는다. uGUI 자동 이동은 뒤에 가려진 화면의 버튼까지 고르므로 쓰지 않는다.
        /// 그 방향에 버튼이 없으면 초점이 그대로 남는다.
        /// </summary>
        internal static void Contain(Transform scope, bool horizontal = true)
        {
            var all = Array.FindAll(scope.GetComponentsInChildren<Selectable>(), s => s.IsInteractable());
            foreach (var from in all)
            {
                Selectable Toward(Vector2 direction)
                {
                    Selectable best = null;
                    float bestScore = float.MaxValue;
                    foreach (var to in all)
                    {
                        Vector2 delta = scope.InverseTransformPoint(to.transform.position) - scope.InverseTransformPoint(from.transform.position);
                        float along = Vector2.Dot(delta, direction);
                        if (along < 1f) continue;
                        float score = along + 2f * (delta - along * direction).magnitude;
                        if (score >= bestScore) continue;
                        bestScore = score;
                        best = to;
                    }
                    return best;
                }
                from.navigation = new Navigation
                {
                    mode = Navigation.Mode.Explicit,
                    selectOnUp = Toward(Vector2.up),
                    selectOnDown = Toward(Vector2.down),
                    selectOnLeft = horizontal ? Toward(Vector2.left) : null,
                    selectOnRight = horizontal ? Toward(Vector2.right) : null
                };
            }
        }

        /// <summary><c>Tab</c>·<c>Shift+Tab</c>으로 같은 창의 다음 버튼에 초점을 옮긴다.</summary>
        internal static void FocusNext(Transform scope, bool backwards)
        {
            var all = Array.FindAll(scope.GetComponentsInChildren<Selectable>(), s => s.IsInteractable());
            if (all.Length == 0) return;
            var now = EventSystem.current == null ? null : EventSystem.current.currentSelectedGameObject;
            int at = Array.FindIndex(all, s => s.gameObject == now);
            Focus(all[at < 0 ? 0 : (at + (backwards ? all.Length - 1 : 1)) % all.Length]);
        }
    }

    /// <summary><see cref="UiKit.ScrollRow"/>가 만든 한 줄. 왼쪽부터 순서대로 놓는다.</summary>
    sealed class ChipRow : MonoBehaviour
    {
        internal const float Edge = 26f;
        const float Gap = 6f;
        internal ScrollRect Scroll;
        internal GameObject Before, After;
        float _used;

        internal RectTransform Add(string name, Color color, float width, float height) => UiKit.Box(Scroll.content, name, color, Next(width), 0f, width - Gap, height);

        internal Button AddButton(string name, string text, float width, float height, int size)
        {
            var button = UiKit.Button(Scroll.content, name, text, Next(width), 0f, width - Gap, height, () => { }, size);
            button.gameObject.AddComponent<RevealOnSelect>().Row = this;
            return button;
        }

        float Next(float width)
        {
            float x = _used + width / 2f - Scroll.content.sizeDelta.x / 2f;
            _used += width;
            return x;
        }

        /// <summary>다 놓은 뒤에 부른다. 넘길 때마다 자리를 알려 준다.</summary>
        internal void Done(Action<float> moved = null)
        {
            Scroll.onValueChanged.AddListener(_ =>
            {
                ShowEdges();
                moved?.Invoke(Scroll.content.anchoredPosition.x);
            });
            ShowEdges();
        }

        void ShowEdges()
        {
            float at = Scroll.content.anchoredPosition.x;
            if (Before != null) Before.SetActive(at < -1f);
            if (After != null) After.SetActive(at + Scroll.content.sizeDelta.x > ((RectTransform)transform).sizeDelta.x + 1f);
        }

        /// <summary>칸이 창 안에 다 들어오게 넘긴다.</summary>
        internal void Reveal(RectTransform chip)
        {
            if (!Scroll.horizontal) return;
            float window = ((RectTransform)transform).sizeDelta.x, at = Scroll.content.anchoredPosition.x;
            float left = chip.anchoredPosition.x + Scroll.content.sizeDelta.x / 2f - chip.sizeDelta.x / 2f, right = left + chip.sizeDelta.x;
            if (left + at < 0f) at = -left;
            else if (right + at > window) at = window - right;
            Scroll.content.anchoredPosition = new Vector2(at, 0f);
            ShowEdges();
        }
    }

    /// <summary>키보드 초점이 온 칸을 창 안으로 들인다. 올려 보기만 한 칸은 움직이지 않는다.</summary>
    sealed class RevealOnSelect : MonoBehaviour, ISelectHandler
    {
        internal ChipRow Row;
        public void OnSelect(BaseEventData eventData)
        {
            if (!(eventData is PointerEventData)) Row.Reveal((RectTransform)transform);
        }
    }
}
