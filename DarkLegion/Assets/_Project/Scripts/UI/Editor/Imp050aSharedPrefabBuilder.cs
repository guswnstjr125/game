using System.IO;
using DarkLegion.UI;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace DarkLegion.Editor
{
    /// <summary>
    /// IMP-050A 공통 uGUI 프리팹(SharedScreenRoot.prefab, SharedActionButton.prefab) 생성기.
    /// 기존 uGUI 구조(CanvasScaler 1920x1080)를 유지하며 미승인 UI-REV01~12 디자인을 적용하지 않는다.
    /// </summary>
    public static class Imp050aSharedPrefabBuilder
    {
        public const string PrefabDirectory = "Assets/_Project/Prefabs/UI";
        public const string SharedScreenRootPath = PrefabDirectory + "/SharedScreenRoot.prefab";
        public const string SharedActionButtonPath = PrefabDirectory + "/SharedActionButton.prefab";

        [MenuItem("DarkLegion/UI/Build IMP-050A Shared Prefabs")]
        public static void BuildSharedPrefabs()
        {
            EnsureFolder("Assets/_Project", "Prefabs");
            EnsureFolder("Assets/_Project/Prefabs", "UI");

            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            BuildActionButtonPrefab(font);
            BuildScreenRootPrefab(font);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[IMP-050A] Shared UI prefabs built successfully.");
        }

        static void BuildActionButtonPrefab(Font font)
        {
            var root = new GameObject("SharedActionButton", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
            try
            {
                var rt = root.GetComponent<RectTransform>();
                rt.sizeDelta = new Vector2(240f, 64f);
                var img = root.GetComponent<Image>();
                img.color = new Color(0.22f, 0.24f, 0.30f, 1f);
                var btn = root.GetComponent<Button>();
                btn.targetGraphic = img;

                CreateLabel(root.transform, "Label", font, 22, TextAnchor.MiddleCenter);
                PrefabUtility.SaveAsPrefabAsset(root, SharedActionButtonPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        static void BuildScreenRootPrefab(Font font)
        {
            var root = new GameObject("SharedScreenRoot", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster), typeof(UiSharedScreenChrome));
            try
            {
                var canvas = root.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                var scaler = root.GetComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920f, 1080f);
                scaler.matchWidthOrHeight = 0.5f;

                var headerBar = CreateBox(root.transform, "Header", new Color(0.08f, 0.08f, 0.10f, 1f), 1900f, 56f, 0f, 500f);
                var headerLabel = CreateLabel(headerBar, "HeaderLabel", font, 24, TextAnchor.MiddleCenter);

                var bodyBox = CreateBox(root.transform, "Body", new Color(0.10f, 0.11f, 0.14f, 0.92f), 1600f, 680f, 0f, 40f);
                var bodyLabel = CreateLabel(bodyBox, "BodyLabel", font, 24, TextAnchor.MiddleCenter);

                var noticeBox = CreateBox(root.transform, "Notice", new Color(0f, 0f, 0f, 0f), 1600f, 60f, 0f, -340f);
                noticeBox.GetComponent<Image>().raycastTarget = false;
                var noticeLabel = CreateLabel(noticeBox, "NoticeLabel", font, 20, TextAnchor.MiddleCenter);

                var primaryGo = CreateButton(root.transform, "PrimaryButton", font, -160f, -430f, 260f, 64f, out var primaryLabel);
                var secondaryGo = CreateButton(root.transform, "SecondaryButton", font, 160f, -430f, 260f, 64f, out var secondaryLabel);

                var chrome = root.GetComponent<UiSharedScreenChrome>();
                chrome.ConfigureReferences(
                    headerLabel,
                    bodyLabel,
                    noticeLabel,
                    primaryGo.GetComponent<Button>(),
                    primaryLabel,
                    secondaryGo.GetComponent<Button>(),
                    secondaryLabel);

                PrefabUtility.SaveAsPrefabAsset(root, SharedScreenRootPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        static void EnsureFolder(string parent, string name)
        {
            string full = parent + "/" + name;
            if (!AssetDatabase.IsValidFolder(full))
                AssetDatabase.CreateFolder(parent, name);
        }

        static RectTransform CreateBox(Transform parent, string name, Color color, float w, float h, float x, float y)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(w, h);
            rt.anchoredPosition = new Vector2(x, y);
            go.GetComponent<Image>().color = color;
            return rt;
        }

        static GameObject CreateButton(Transform parent, string name, Font font, float x, float y, float w, float h, out Text label)
        {
            var rt = CreateBox(parent, name, new Color(0.22f, 0.24f, 0.30f, 1f), w, h, x, y);
            var btn = rt.gameObject.AddComponent<Button>();
            btn.targetGraphic = rt.GetComponent<Image>();
            label = CreateLabel(rt, "Label", font, 22, TextAnchor.MiddleCenter);
            return rt.gameObject;
        }

        static Text CreateLabel(Transform parent, string name, Font font, int size, TextAnchor align)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(8f, 6f);
            rt.offsetMax = new Vector2(-8f, -6f);
            var text = go.GetComponent<Text>();
            text.font = font;
            text.fontSize = size;
            text.color = Color.white;
            text.alignment = align;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.raycastTarget = false;
            return text;
        }
    }
}
