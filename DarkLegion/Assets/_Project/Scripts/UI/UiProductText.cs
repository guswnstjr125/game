using DarkLegion.Core;
using DarkLegion.Data;
using TMPro;
using UnityEngine;

namespace DarkLegion.UI
{
    /// <summary>제품 화면이 함께 쓰는 글자 표시와 이름·문구 조회의 조립 지점 (IMP-050C). 폰트와 폴백은 TMP Settings가 정한다.</summary>
    static class UiProductText
    {
        /// <summary>공식 카탈로그 이름과 공식 문구 표를 쓰는 조회 묶음을 만든다. 맵이 이미 읽은 카탈로그가 있으면 넘긴다. 누락은 경고로 한 번 남긴다.</summary>
        internal static UiDisplayText Load(GameData data, OfficialProductCatalog official = null) => new UiDisplayText(
            (official ?? OfficialCatalogRuntimeLoader.LoadRequired(null)).Raw.Schema, data, Debug.LogWarning, OfficialTextRuntimeLoader.Shared);

        /// <summary>부모를 채우는 표시용 글자. 클릭은 아래 버튼·칸이 받는다. 저장 경로나 &lt;저주이름&gt; 같은 문구가 있어 글 속의 태그와 역슬래시를 해석하지 않는다. 핵심 수치는 28보다 작아지지 않는다 (RD-20 §13).</summary>
        internal static TMP_Text Label(Transform parent, string text, int size, float padX, float padY)
        {
            var go = new GameObject("Label", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var label = go.AddComponent<TextMeshProUGUI>();
            var rt = label.rectTransform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(padX, padY);
            rt.offsetMax = new Vector2(-padX, -padY);
            label.font = TMP_Settings.defaultFontAsset;
            label.fontSize = size;
            label.color = Color.white;
            label.alignment = TextAlignmentOptions.Center;
            label.textWrappingMode = TextWrappingModes.Normal;
            label.overflowMode = TextOverflowModes.Overflow;
            label.richText = true;
            label.textPreprocessor = new KeyNumbers(label);
            label.parseCtrlCharacters = false;
            label.raycastTarget = false;
            label.text = text;
            return label;
        }

        /// <summary>글자를 줄이는 칸에서도 핵심 수치는 28로 남긴다. <c>text</c>에는 원래 글이 그대로 있다.</summary>
        sealed class KeyNumbers : ITextPreprocessor
        {
            readonly TMP_Text _label;
            internal KeyNumbers(TMP_Text label) => _label = label;

            public string PreprocessText(string text) => !_label.enableAutoSizing && _label.fontSize >= UiKeyNumbers.MinimumSize
                ? text.IndexOf('<') < 0 ? text : "<noparse>" + text + "</noparse>"
                : UiKeyNumbers.Mark(text);
        }
    }
}
