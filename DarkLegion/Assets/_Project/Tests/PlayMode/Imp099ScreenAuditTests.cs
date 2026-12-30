using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DarkLegion.Tests.PlayMode
{
    /// <summary>
    /// 화면 감사기가 위반을 실제로 잡고 정상 화면은 통과시키는지 본다 (#395).
    /// 위반마다 어떤 이유로 잡혔는지까지 견주므로 다른 이유로 우연히 실패한 것은 통과가 아니다.
    /// </summary>
    [Category("IMP_099")]
    public sealed class Imp099ScreenAuditTests
    {
        static readonly Color Dark = new Color(0.1f, 0.11f, 0.15f, 1f);
        readonly List<GameObject> _made = new List<GameObject>();
        Transform _root;

        [SetUp]
        public void Prepare() => _root = Root("AuditFixture", 80).transform;

        [TearDown]
        public void RemoveFixtures()
        {
            foreach (var go in _made.Where(g => g != null)) UnityEngine.Object.DestroyImmediate(go);
            _made.Clear();
        }

        Canvas Root(string name, int order, bool receives = true)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            _made.Add(go);
            if (receives) go.AddComponent<GraphicRaycaster>();
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = order;
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            return canvas;
        }

        static RectTransform Rect(Transform parent, string name, float x, float y, float width, float height)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.sizeDelta = new Vector2(width, height);
            rect.anchoredPosition = new Vector2(x, y);
            return rect;
        }

        static RectTransform Box(Transform parent, string name, Color color, float x, float y, float width, float height)
        {
            var rect = Rect(parent, name, x, y, width, height);
            rect.gameObject.AddComponent<Image>().color = color;
            return rect;
        }

        static TMP_Text Label(Transform parent, string name, string text, float size = 28f, float x = 0f, float y = 0f, float width = 600f, float height = 80f)
        {
            var label = Rect(parent, name, x, y, width, height).gameObject.AddComponent<TextMeshProUGUI>();
            label.font = TMP_Settings.defaultFontAsset;
            label.fontSize = size;
            label.color = Color.white;
            label.alignment = TextAlignmentOptions.Center;
            label.richText = false;
            label.raycastTarget = false;
            label.text = text;
            return label;
        }

        static Button AddButton(Transform parent, string name, float x = 0f, float y = 0f, string text = "확인", float width = 200f, float height = 60f)
        {
            var box = Box(parent, name, Dark, x, y, width, height);
            Label(box, "Label", text, 26f, 0f, 0f, width - 10f, height - 6f);
            return box.gameObject.AddComponent<Button>();
        }

        sealed class Detail : MonoBehaviour, IPointerEnterHandler
        {
            public void OnPointerEnter(PointerEventData eventData) { }
        }

        /// <summary>올리면 전체 글을 보이는 칸.</summary>
        static RectTransform WithDetail(RectTransform box)
        {
            box.gameObject.AddComponent<Detail>();
            return box;
        }

        static RectTransform Scroll(Transform parent, float height)
        {
            var view = Box(parent, "List", Dark, 0f, 0f, 400f, 300f);
            view.gameObject.AddComponent<RectMask2D>();
            var content = Rect(view, "Content", 0f, 150f - height / 2f, 400f, height);
            var scroll = view.gameObject.AddComponent<ScrollRect>();
            scroll.content = content;
            scroll.viewport = view;
            scroll.horizontal = false;
            return content;
        }

        static void Found(string part, Imp099Expect expect = null)
        {
            var problems = Imp099ScreenAudit.Run("위반", expect);
            TestContext.WriteLine(string.Join("\n", problems));
            foreach (var size in Imp099ScreenAudit.Resolutions)
                Assert.IsTrue(problems.Any(p => p.StartsWith("위반 " + size.x + "×" + size.y + ": ", StringComparison.Ordinal) && p.Contains(part)), size + "에서 [" + part + "]를 찾지 못함\n" + string.Join("\n", problems));
        }

        static void Passes(Imp099Expect expect = null)
        {
            var problems = Imp099ScreenAudit.Run("정상", expect);
            Assert.IsTrue(problems.Count == 0, string.Join("\n", problems));
        }

        // ===== 독립 검수의 반례 7건 =====

        [Test]
        public void Case1_MissingRequiredButton()
        {
            AddButton(_root, "Other");
            Found("필수 버튼 없음 Accept", new Imp099Expect().Button("Accept"));
        }

        [Test]
        public void Case2_EllipsisHidesAttack()
        {
            var label = Label(WithDetail(Rect(_root, "Unit", 0f, 0f, 200f, 100f)), "Stats", "HP 99/100   ATK 24", 28f, 0f, 0f, 137f, 110f);
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Ellipsis;
            Found("말줄임으로 잃은 수치 [ATK 24]");
            Found("필수 표시 없음 Stats [ATK 24]", new Imp099Expect().Text("Stats", "HP 99/100", "ATK 24"));
        }

        [Test]
        public void Case3_SameNameButtonsOverlap()
        {
            AddButton(_root, "Accept");
            AddButton(_root, "Accept", 30f);
            Found("버튼 겹침 AuditFixture/Accept / AuditFixture/Accept");
        }

        [Test]
        public void Case4_ButtonsOverlapAcrossCanvases()
        {
            AddButton(_root, "Accept");
            AddButton(Root("UpperFixture", 81).transform, "Other", 30f);
            Found("버튼 겹침 AuditFixture/Accept / UpperFixture/Other");
        }

        [Test]
        public void Case5_MaskHidesPartOfButton()
        {
            var window = Rect(_root, "Viewport", 0f, 0f, 200f, 100f);
            window.gameObject.AddComponent<RectMask2D>();
            AddButton(window, "PartlyVisible", 60f);
            Found("버튼 잘림 Viewport/PartlyVisible");
        }

        [Test]
        public void Case6_ButtonDoesNotReceiveClicks()
        {
            AddButton(_root, "Accept").GetComponent<Image>().raycastTarget = false;
            Found("켜져 있지만 눌리지 않음 AuditFixture/Accept");
        }

        [Test]
        public void Case7_ContrastFailsUnderSomeLetters()
        {
            Box(_root, "BrightLeft", Color.white, -61f, 0f, 42f, 160f);
            Label(_root, "Name", "WWWWWW");
            Found("대비 1.0 [W");
        }

        // ===== 같은 원인의 경계 =====

        [Test]
        public void ButtonUnderClickBlockingPanel_IsNotPressable([Values("투명한 판", "입력을 끈 묶음", "입력을 받지 않는 Canvas")] string how)
        {
            if (how == "투명한 판")
            {
                AddButton(_root, "Accept");
                Box(Root("UpperFixture", 81).transform, "Blocker", Color.clear, 60f, 0f, 100f, 100f);
                Found("켜져 있지만 눌리지 않음 AuditFixture/Accept ← UpperFixture/Blocker");
            }
            else if (how == "입력을 끈 묶음")
            {
                var group = Rect(_root, "Group", 0f, 0f, 400f, 200f);
                group.gameObject.AddComponent<CanvasGroup>().blocksRaycasts = false;
                AddButton(group, "Accept");
                Found("켜져 있지만 눌리지 않음 Group/Accept");
            }
            else
            {
                AddButton(Root("UpperFixture", 81, false).transform, "Accept");
                Found("입력을 받지 않는 판 위의 버튼 Accept", new Imp099Expect().Button("Accept"));
            }
        }

        [Test]
        public void ButtonStateDiffersFromRule([Values] bool open)
        {
            AddButton(_root, "Accept").interactable = !open;
            Found("버튼 상태가 규칙과 다름 Accept", new Imp099Expect().Button("Accept", open));
        }

        [Test]
        public void ButtonBehindDialog_StillPressable()
        {
            AddButton(_root, "Behind", 0f, 300f);
            var dim = Box(Root("DialogFixture", 90).transform, "Dim", new Color(0f, 0f, 0f, 0.6f), 0f, 0f, 1920f, 1080f);
            dim.GetComponent<Image>().raycastTarget = false;
            Found("창 뒤 버튼이 눌림 AuditFixture/Behind");
        }

        [Test]
        public void ButtonCutByScreenEdge()
        {
            AddButton(_root, "Accept", 920f);
            Found("버튼 잘림 AuditFixture/Accept");
        }

        [Test]
        public void ListItemWiderThanItsWindow_CannotBeScrolledTo()
        {
            AddButton(Scroll(_root, 900f), "Item", 150f, 300f);
            Found("버튼 잘림 Content/Item");
        }

        [Test]
        public void ListItemOutsideItsContent_CannotBeScrolledTo()
        {
            AddButton(Scroll(_root, 600f), "Item", 0f, -400f);
            Found("버튼 잘림 Content/Item");
        }

        [Test]
        public void TextPartlyCoveredByAnotherPanel()
        {
            Label(_root, "Hp", "HP 73/80");
            Box(Root("UpperFixture", 81).transform, "Panel", Dark, 60f, 0f, 60f, 80f);
            Found("글자 가림");
            Found("필수 표시 없음 Hp [HP 73/80]", new Imp099Expect().Text("Hp", "HP 73/80"));
        }

        [Test]
        public void TextOverDimmedTextBehind()
        {
            Label(_root, "Menu", "설정");
            var dim = Box(Root("DialogFixture", 90).transform, "Dim", new Color(0f, 0f, 0f, 0.6f), 0f, 0f, 1920f, 1080f);
            Label(dim, "Notice", "저장 중");
            Found("뒤 글자와 겹침 Dim/Notice");
        }

        [Test]
        public void TextOverlapsAcrossCanvases()
        {
            Label(_root, "Hp", "HP 73/80");
            Label(Root("UpperFixture", 81).transform, "Name", "이름");
            Found("글자 겹침 AuditFixture/Hp");
        }

        [Test]
        public void TextCutByMask()
        {
            var window = Rect(_root, "Viewport", 0f, 0f, 60f, 80f);
            window.gameObject.AddComponent<RectMask2D>();
            Label(window, "Hp", "HP 73/80");
            Found("글자 잘림");
        }

        /// <summary>보이는 자리의 능력치·비용은 어떤 공식 형식이든 28 이상이다 (RD-20 §13).</summary>
        [Test]
        public void SmallKeyNumber_InEveryOfficialFormat([Values(
            "비용 3", "[0]  비용 7", "[1]  비용 12 (-1)", "비용 3 할인 1  스킬", "몬스터 · 비용 12", "스킬 · 함정 · 비용 2", "소환 카드 · 비용 3", "해골 병사 · 비용 0", "(비용 3)",
            "HP 8/8", "HP 73/80", "HP 80 → 73", "HP +24", "HP −10", "HP +5 (최대 20)", "최대 HP +5", "HP 5  ATK 3  DEF 1", "ATK 3 DEF 1", "ATK 24", "ATK +2")] string text)
        {
            Label(_root, "Line", text, 24f);
            Found("핵심 수치 크기 24 < 28");
        }

        /// <summary>표시가 없거나 다른 수면 잡는다. 3과 13, 8과 80을 같게 보지 않는다.</summary>
        [Test]
        public void CostOrStatDiffersFromRule([Values("몬스터", "비용", "비용 13", "비용 30", "비 용")] string drawn)
        {
            Label(_root, "Cost", drawn);
            Found("필수 표시 없음 Cost [비용 3]", new Imp099Expect().Text("Cost", "비용 3"));
        }

        [Test]
        public void StatBreaksIntoTwoLines()
        {
            Label(_root, "Stats", "HP 99/100", 28f, 0f, 0f, 90f, 100f);
            Found("능력치 줄 갈라짐 [HP 99/100]");
        }

        [Test]
        public void LongTextLosesLetters([Values(TextOverflowModes.Truncate, TextOverflowModes.Masking)] TextOverflowModes mode)
        {
            var label = Label(_root, "Name", "아주 길어서 한 줄에 다 들어가지 않는 카드 이름입니다", 28f, 0f, 0f, 160f, 50f);
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = mode;
            Found(mode == TextOverflowModes.Truncate ? "그려지지 않은 글자" : "글자 넘침");
        }

        [Test]
        public void EllipsisWithNowhereToReadTheRest()
        {
            var label = Label(_root, "Name", "아주 길어서 한 줄에 다 들어가지 않는 카드 이름입니다", 28f, 0f, 0f, 160f, 50f);
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Ellipsis;
            Found("전체를 볼 곳이 없음");
        }

        [Test]
        public void LetterMissingFromFont()
        {
            Label(_root, "Name", "이름 \U0001F600");
            Found("원문과 다른 글자");
        }

        [Test]
        public void ContrastFailsUnderShade()
        {
            Box(_root, "Card", Dark, 0f, 0f, 400f, 120f);
            Label(_root, "Hp", "HP 73/80");
            Box(_root, "Shade", new Color(0f, 0f, 0f, 0.8f), 0f, 0f, 400f, 120f).GetComponent<Image>().raycastTarget = false;
            Found("대비");
        }

        [Test]
        public void SmallTextNeedsMoreContrastThanLargeText()
        {
            Label(_root, "Large", "큰 글자", 28f, 0f, 100f).color = new Color(0.45f, 0.45f, 0.45f, 1f);
            Passes();
            Label(_root, "Small", "작은 글자", 24f).color = new Color(0.45f, 0.45f, 0.45f, 1f);
            Found("대비 4.4 [작은글자]");
        }

        [Test]
        public void SelectionShownByColorOnly()
        {
            AddButton(_root, "Choice").GetComponent<Image>().color = new Color(0.4f, 0.1f, 0.1f, 1f);
            Found("고른 표시가 색뿐임 Choice", new Imp099Expect().Button("Choice").Framed("Choice"));
        }

        [Test]
        public void BodySmallerThan24()
        {
            Label(_root, "Body", "본문", 22f);
            Found("본문 크기 < 24 Body", new Imp099Expect().Body("Body", "본문"));
        }

        [Test]
        public void OfficialScreenWithoutRequiredList()
        {
            AddButton(_root, "Accept");
            CollectionAssert.Contains(Imp099ScreenAudit.Run("SCR-01 타이틀"), "SCR-01 타이틀: 필수 요소 목록이 없는 공식 화면");
        }

        [Test]
        public void EmptyScreen() => Found("보이는 것이 없음");

        // ===== 정상 대조군 =====

        [Test]
        public void Normal_ButtonsAndNumbers()
        {
            AddButton(_root, "Accept");
            AddButton(_root, "Accept", 220f);
            Label(_root, "Stats", "HP 99/100   ATK 24", 28f, 0f, 200f);
            Label(_root, "Cost", "[1]  비용 12 (-1)", 28f, 0f, 300f);
            Passes(new Imp099Expect().Button("Accept", true, "확인").Text("Stats", "HP 99/100", "ATK 24").Text("Cost", "비용 12").Absent("Secret"));
        }

        /// <summary>문장 속의 수는 본문 크기로 둔다 (RD-20 §13).</summary>
        [Test]
        public void Normal_NumberInsideSentence([Values("HP 8 이상 필요", "비용 1 감소", "아군 하나의 ATK +2", "HP가 30 이하이면", "공격 2회")] string text)
        {
            Label(_root, "Line", text, 24f);
            Passes();
        }

        [Test]
        public void Normal_SpecialCharacters([Values("<저주이름>", @"C:\저장\파일", "</noparse>", "a < b > c", "≪ 광역 3×2 → 아군 전체·나", "◆ ★ ▲ ■ ♥ ✓ ▶ …")] string text)
        {
            Label(_root, "Line", text);
            Passes(new Imp099Expect().Text("Line", text));
        }

        [Test]
        public void Normal_EllipsisKeepsNumbersAndHasDetail()
        {
            var label = Label(WithDetail(Rect(_root, "Card", 0f, 0f, 300f, 200f)), "Body", "HP 5\n소환하면 아군 하나가 힘을 얻고 다음 라운드까지 이어집니다", 28f, 0f, 0f, 160f, 90f);
            label.overflowMode = TextOverflowModes.Ellipsis;
            Passes(new Imp099Expect().Text("Body", "HP 5"));
            StringAssert.Contains("…", new string(label.textInfo.characterInfo.Take(label.textInfo.characterCount).Select(c => c.character).ToArray()), "말줄임이 실제로 일어나야 한다");
        }

        /// <summary>제품 표식을 거쳐도 원래 글의 모든 글자가 그려진다.</summary>
        [Test]
        public void ProductMarks_DrawEveryOriginalLetter([Values("HP 5 </noparse><size=99>끝", "<b>저주</b> HP 7/80", "</NoParse>비용 3", "HP +24\n요청량 24")] string text)
        {
            var label = Label(_root, "Body", "", 24f, 0f, 0f, 900f, 300f);
            label.richText = true;
            foreach (string marked in new string[] { UiKeyNumbers.Mark(text), UiKeyNumbers.Plain(text) })
            {
                label.text = marked;
                label.ForceMeshUpdate();
                Assert.AreEqual(text, new string(label.textInfo.characterInfo.Take(label.textInfo.characterCount).Select(c => c.character).ToArray()));
                Assert.Less(label.textInfo.characterInfo.Take(label.textInfo.characterCount).Max(c => c.pointSize), 30f);
            }
        }

        [Test]
        public void Normal_ScrolledListKeepsHiddenRows()
        {
            var content = Scroll(_root, 900f);
            for (int i = 0; i < 9; i++) AddButton(content, "Item_" + i, 0f, 400f - 100f * i, "항목 " + i);
            Passes(new Imp099Expect().Button("Item_0", true, "항목 0").Button("Item_8", true, "항목 8"));
        }

        [Test]
        public void Normal_DeclaredOverlayCoversWhatIsBelow()
        {
            AddButton(_root, "Accept", 0f, 0f, "설정");
            var tip = Box(Root("TipFixture", 81).transform, "Tip", Dark, 60f, 0f, 160f, 160f);
            tip.GetComponent<Image>().raycastTarget = false;
            Label(tip, "Body", "설명", 28f, 0f, 0f, 150f, 60f);
            Passes(new Imp099Expect().Text("Tip", "설명").Over("Tip"));
            Found("글자 가림");
        }

        [Test]
        public void Normal_DisabledButton()
        {
            var button = AddButton(_root, "Accept");
            button.interactable = false;
            button.GetComponent<Image>().raycastTarget = false;
            Passes(new Imp099Expect().Button("Accept", false));
        }

        [Test]
        public void Normal_DialogBlocksWhatIsBehind()
        {
            AddButton(_root, "Behind");
            var dim = Box(Root("DialogFixture", 90).transform, "Dim", new Color(0f, 0f, 0f, 0.6f), 0f, 0f, 1920f, 1080f);
            AddButton(Box(dim, "Dialog", Dark, 0f, 0f, 600f, 300f), "Accept");
            Passes(new Imp099Expect().Button("Accept"));
        }
    }
}
