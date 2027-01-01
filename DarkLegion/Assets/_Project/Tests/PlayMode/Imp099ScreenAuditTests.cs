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

        // ===== EXEC-03: 보정·대상·상태 +N·줄·한도·층 이동 =====

        /// <summary>수치와 기호에 색을 준 능력치 줄. 색이 null이면 강조하지 않는다.</summary>
        TMP_Text Stats(string text, string mark = null)
        {
            var label = Label(Rect(_root, "Ally_1", 0f, 0f, 300f, 100f), "Stats", text, 28f, 0f, 0f, 296f);
            if (mark == null) return label;
            label.richText = true;
            label.text = text.Replace(mark, "<color=#99F2A6>" + mark + "</color>");
            return label;
        }

        [Test]
        public void Stat_WithoutItsArrow_IsFound_EvenWhenColoured()
        {
            Stats("ATK 5 DEF 2", "5");
            Found("필수 표시 없음 Ally_1/Stats [ATK 5↑]", new Imp099Expect().Text("Ally_1/Stats", "ATK 5↑"));
        }

        [Test]
        public void Stat_WithTheWrongArrow_OrOneAtTheBaseValue_IsFound()
        {
            Stats("ATK 5↑ DEF 2", "5↑");
            Found("없어야 하는 표시 Ally_1/Stats [ATK 5↑]", new Imp099Expect().Never("Ally_1/Stats", "ATK 5↑"));
        }

        [Test]
        public void Stat_ArrowWithoutColour_IsFound()
        {
            Stats("ATK 5↑ DEF 2");
            Found("보정 강조 없음", new Imp099Expect().Emphasis("Ally_1/Stats"));
        }

        [Test]
        public void Stat_SmallNumberNextToTheArrow_IsFound()
        {
            Label(_root, "Stats", "ATK 5↓ DEF 2", 22f);
            Found("핵심 수치 크기 22 < 28 [ATK 5]");
        }

        [Test]
        public void Stat_ArrowLostToTheEllipsis_IsFound()
        {
            var label = Label(WithDetail(Rect(_root, "Unit", 0f, 0f, 200f, 100f)), "Stats", "DEF 24↑ 보호막 많음", 28f, 0f, 0f, 118f);
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Ellipsis;
            Found("말줄임으로 잃은 수치 [DEF 24↑]");
        }

        [Test]
        public void Stat_ColouredArrow_Passes()
        {
            Stats("ATK 5↑ DEF 2", "5↑");
            Passes(new Imp099Expect().Text("Ally_1/Stats", "ATK 5↑", "DEF 2").Never("Ally_1/Stats", "ATK 5↓", "DEF 2↑", "DEF 2↓").Emphasis("Ally_1/Stats"));
        }

        static readonly string[] Six = { "화상1", "중독2", "약화3", "취약4", "속박5", "기절6" };
        Imp099Expect SixStatuses => new Imp099Expect().Rest("Statuses", Six, 4);

        [TestCase("화상1 중독2 약화3 취약4", "+N이 실제와 다름 Statuses 나머지 2")]
        [TestCase("화상1 중독2 약화3 취약4 +1", "+N이 실제와 다름 Statuses 나머지 2")]
        [TestCase("화상1 중독2 약화3 취약4 +20", "+N이 실제와 다름 Statuses 나머지 2")]
        [TestCase("화상1 +5", "보이는 상태 1/6 Statuses")]
        [TestCase("화상1 중독2 약화3 취약4 속박5 기절6 +1", "+N이 실제와 다름 Statuses 나머지 0")]
        public void Statuses_WrongRest_IsFound(string text, string problem)
        {
            Label(_root, "Statuses", text);
            Found(problem, SixStatuses);
        }

        [Test]
        public void Statuses_LostToTheEllipsis_AreFound()
        {
            var label = Label(WithDetail(Rect(_root, "Unit", 0f, 0f, 300f, 100f)), "Statuses", string.Join(" ", Six), 28f, 0f, 0f, 300f);
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Ellipsis;
            Found("상태 말줄임 Statuses", SixStatuses);
        }

        [Test]
        public void Statuses_ExactRest_Passes()
        {
            Label(_root, "Statuses", "화상1 중독2 약화3 취약4 +2");
            Passes(SixStatuses);
        }

        static Imp099Expect Statuses(int count) => new Imp099Expect().Rest("Statuses", Six.Take(count).ToArray(), 4);

        [TestCase(1, "화상1")]
        [TestCase(4, "화상1 중독2 약화3 취약4")]
        [TestCase(5, "화상1 중독2 약화3 취약4 +1")]
        public void Statuses_Boundary_Passes(int count, string text)
        {
            Label(_root, "Statuses", text);
            Passes(Statuses(count));
        }

        [TestCase(6, "화상1 중독2 약화3 취약4 속박5 기절6", "보이는 상태 6/6 Statuses")]
        [TestCase(6, "화상1 중독2 약화3 취약4 속박5 +1", "보이는 상태 5/6 Statuses")]
        [TestCase(5, "화상1 중독2 약화3 취약4 속박5", "보이는 상태 5/5 Statuses")]
        [TestCase(4, "화상1 중독2 약화3 +1", "보이는 상태 3/4 Statuses")]
        [TestCase(4, "화상1 중독2 약화3 취약4 +1", "+N이 실제와 다름 Statuses 나머지 0")]
        [TestCase(6, "화상1 중독2 약화3 취약4 취약4 +2", "겹쳐 보이는 상태 Statuses")]
        [TestCase(6, "화상1 중독2 약화3 취약4 +1 +1", "보이는 횟수")]
        public void Statuses_OutsideThePolicy_AreFound(int count, string text, string problem)
        {
            Label(_root, "Statuses", text);
            Found(problem, Statuses(count).Times(new[] { "Statuses" }, @"\+\d+", Mathf.Min(1, Mathf.Max(0, count - 4))));
        }

        /// <summary>예고한 적 오른쪽, 플레이어와 아군 왼쪽. 선은 제품처럼 적의 왼쪽 끝에서 대상의 오른쪽 끝까지 긋는다.</summary>
        void Slots(string[] lined, string[] framed)
        {
            Box(_root, "Player", Dark, -400f, 0f, 200f, 200f);
            Box(_root, "Ally_1", Dark, 0f, 0f, 200f, 200f);
            Box(_root, "Enemy_1", Dark, 400f, 0f, 200f, 200f);
            foreach (string name in lined)
            {
                float right = name == "Player" ? -300f : 100f;
                Box(_root, "Link", Color.white, (300f + right) / 2f, 0f, 300f - right, 6f);
            }
            foreach (string name in framed) Box(_root, "LinkTarget", Color.white, name == "Player" ? -400f : 0f, 0f, 20f, 20f);
        }

        void Slots(params string[] linked) => Slots(linked, linked);
        static Imp099Expect LinksTo(params string[] targets) => new Imp099Expect().Links("Enemy_1", targets);

        [Test]
        public void Link_FrameWithoutTheLine_IsFound()
        {
            Slots(new string[0], new[] { "Ally_1" });
            Found("연결선 없음 Enemy_1 → Ally_1", LinksTo("Ally_1"));
        }

        [Test]
        public void Link_LineWithoutTheFrame_IsFound()
        {
            Slots(new[] { "Ally_1" }, new string[0]);
            Found("대상 테두리 없음 Ally_1", LinksTo("Ally_1"));
        }

        [Test]
        public void Link_LineToAnotherSlot_IsFound()
        {
            Slots(new[] { "Player" }, new[] { "Ally_1" });
            Found("연결선 없음 Enemy_1 → Ally_1", LinksTo("Ally_1"));
            Found("대상이 아닌 곳을 잇는 연결선", LinksTo("Ally_1"));
        }

        [Test]
        public void Link_FromAnotherSlot_IsFound()
        {
            Slots(new string[0], new[] { "Player" });
            Box(_root, "Link", Color.white, -200f, 0f, 200f, 6f);
            Found("연결선 없음 Enemy_1 → Player", LinksTo("Player"));
        }

        [Test]
        public void Link_StaleLineOrFrame_IsFoundSeparately()
        {
            Slots(new[] { "Ally_1" }, new string[0]);
            Found("대상이 아닌 곳을 잇는 연결선", LinksTo());
            Box(_root, "LinkTarget", Color.white, -400f, 0f, 20f, 20f);
            Found("대상이 아닌 곳의 테두리", LinksTo());
        }

        [Test]
        public void TrapMark_MissingOrExtra_IsFound()
        {
            Box(_root, "Trap_1", Dark, -200f, 0f, 200f, 200f);
            Box(_root, "Trap_2", Dark, 200f, 0f, 200f, 200f);
            Found("함정 표시 없음 Trap_1", new Imp099Expect().Traps("Trap_1"));
            Box(_root, "TrapTarget", Color.white, 200f, 0f, 20f, 20f);
            Found("발동하지 않는 함정의 표시", new Imp099Expect().Traps());
            Passes(new Imp099Expect().Traps("Trap_2"));
        }

        [Test]
        public void Link_ToAnInvalidTarget_IsFound()
        {
            Slots("Ally_1");
            Found("대상이 아닌 곳을 잇는 연결선", LinksTo());
        }

        [Test]
        public void Link_ToTheWrongTarget_IsFoundBothWays()
        {
            Slots("Player");
            Found("연결선 없음 Enemy_1 → Ally_1", LinksTo("Ally_1"));
            Found("대상이 아닌 곳을 잇는 연결선", LinksTo("Ally_1"));
        }

        [Test]
        public void Link_Missing_IsFound()
        {
            Slots();
            Found("연결선 없음 Enemy_1 → Player", LinksTo("Player"));
        }

        [Test]
        public void Intent_NamingAnInvalidTarget_IsFound()
        {
            Label(_root, "Intent_1", "공격\n→ 해골 병사");
            Found("없어야 하는 표시 Intent_1 [→]", new Imp099Expect().Never("Intent_1", "→"));
        }

        [Test]
        public void Links_ToExactlyTheTargets_Pass()
        {
            Slots("Player", "Ally_1");
            Passes(LinksTo("Player", "Ally_1"));
        }

        [Test]
        public void Links_None_Passes()
        {
            Slots();
            Passes(LinksTo());
        }

        /// <summary>넓이 400의 줄에 160짜리 칸 넷.</summary>
        ScrollRect Row(bool scrolls = true, bool receives = true, string last = "넷 1/1", float lastWidth = 150f)
        {
            var view = Box(_root, "RelicZone", receives ? Dark : Color.clear, 0f, 0f, 400f, 60f);
            view.GetComponent<Image>().raycastTarget = receives;
            view.gameObject.AddComponent<RectMask2D>();
            var content = Rect(view, "Content", 120f, 0f, 640f, 60f);
            string[] texts = { "하나", "둘", "셋", last };
            for (int i = 0; i < 4; i++)
            {
                var chip = Box(content, "Relic_" + (i + 1), new Color(0.2f, 0.2f, 0.3f, 1f), -240f + 160f * i, 0f, 150f, 50f);
                chip.GetComponent<Image>().raycastTarget = receives;
                var text = Label(chip, "Text", texts[i], 24f, 0f, 0f, i == 3 ? lastWidth : 150f, 46f);
                text.textWrappingMode = TextWrappingModes.NoWrap;
                text.overflowMode = TextOverflowModes.Ellipsis;
                WithDetail(chip);
            }
            var scroll = view.gameObject.AddComponent<ScrollRect>();
            scroll.content = content;
            scroll.viewport = view;
            scroll.vertical = false;
            scroll.horizontal = scrolls;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = -60f;
            return scroll;
        }

        static readonly string[] Four = { "Relic_1", "Relic_2", "Relic_3", "Relic_4" };

        [Test]
        public void Row_WhoseScrollRectDoesNotScroll_IsFound()
        {
            Row(scrolls: false);
            Found("넘겨도 닿지 않는 칸 RelicZone/Relic_4", new Imp099Expect().Row("RelicZone", Four));
        }

        [Test]
        public void Row_ThatNeverReceivesTheWheel_IsFound()
        {
            Row(receives: false);
            Found("넘겨도 닿지 않는 칸 RelicZone/Relic_4", new Imp099Expect().Row("RelicZone", Four));
        }

        [Test]
        public void Row_CoveredByAnotherPanel_IsFound()
        {
            Row();
            Box(_root, "Cover", Color.clear, 0f, 0f, 400f, 60f);
            Found("넘겨도 닿지 않는 칸 RelicZone/Relic_4", new Imp099Expect().Row("RelicZone", Four));
        }

        [Test]
        public void Row_ChipUnderAPanel_IsFound()
        {
            Row();
            Box(_root, "Cover", Color.clear, 180f, 0f, 60f, 60f);
            Box(_root, "Cover2", Color.clear, -120f, 0f, 60f, 60f);
            Found("마우스가 닿지 않는 칸 RelicZone/", new Imp099Expect().Row("RelicZone", Four));
        }

        [Test]
        public void Row_WrongOrder_MissingChip_OrAnotherZonesChip_IsFound()
        {
            Row();
            foreach (var chips in new[] { new[] { "Relic_2", "Relic_1", "Relic_3", "Relic_4" }, Four.Append("Relic_5").ToArray(), Four.Take(3).ToArray() })
                Found("줄의 칸이나 순서가 다름 RelicZone", new Imp099Expect().Row("RelicZone", chips));
            Found("줄 없음 BuffZone", new Imp099Expect().Row("BuffZone", "Buff_1"));
        }

        [Test]
        public void Row_LosingItsCountToTheEllipsis_IsFound()
        {
            Row(last: "이름이 아주 긴 유물 0/1");
            Found("줄의 글 말줄임", new Imp099Expect().Row("RelicZone", Four));
        }

        [Test]
        public void Row_ReachedByTheWheel_Passes_AndGoesBack()
        {
            var scroll = Row();
            float at = scroll.content.anchoredPosition.x;
            Passes(new Imp099Expect().Row("RelicZone", Four).Text("Relic_4", "1/1"));
            Assert.AreEqual(at, scroll.content.anchoredPosition.x, 0.01f);
        }

        [TestCase("턴 시작 시 보호막", "이 카드, 전투당 1/2")]
        [TestCase("턴 시작 시 보호막: 이 개체, 전투당 1/2", "이 카드, 전투당 1/2")]
        [TestCase("턴 시작 시 보호막: 이 카드, 전투당 2/2", "이 카드, 전투당 1/2")]
        public void TraitLimit_Missing_Confused_OrStale_IsFound(string text, string wanted)
        {
            Label(_root, "TipBody", text, 28f, 0f, 0f, 900f);
            Found("필수 표시 없음 TipBody [" + wanted + "]", new Imp099Expect().Text("TipBody", wanted));
        }

        [TestCase("FloorMoveTitle", "2층 · 타락한 숲", "1층 완료 → 2층")]
        [TestCase("FloorMoveHp", "HP 23 → 47", "HP 23/80 → 47/80")]
        [TestCase("FloorMoveHp", "HP 23/80 → 47/88", "HP 23/80 → 47/80")]
        public void FloorMove_WithoutTheLeftFloor_OrTheMaximum_IsFound(string name, string text, string wanted)
        {
            Label(_root, name, text, 28f, 0f, 0f, 900f);
            Found("필수 표시 없음 " + name + " [" + wanted + "]", new Imp099Expect().Text(name, wanted));
        }

        [Test]
        public void TraitLimitAndFloorMove_Complete_Pass()
        {
            Label(_root, "TipBody", "턴 시작 시 보호막: 이 카드, 전투당 1/2", 28f, 0f, 200f, 900f);
            Label(_root, "FloorMoveTitle", "1층 완료 → 2층 · 타락한 숲", 28f, 0f, 0f, 900f);
            Label(_root, "FloorMoveHp", "HP 23/80 → 47/80", 28f, 0f, -200f, 900f);
            Passes(new Imp099Expect().Text("TipBody", "이 카드, 전투당 1/2").Text("FloorMoveTitle", "1층 완료 → 2층", "타락한 숲").Text("FloorMoveHp", "HP 23/80 → 47/80"));
        }

        // ===== EXEC-04: 상세 글의 출처·수치·항목 수 =====

        void Tip(string text) => Label(_root, "TipBody", text, 28f, 0f, 0f, 1500f, 400f);

        static StatPartView Part(StatPartKind kind, int amount, int? rounds = null) => new StatPartView { Kind = kind, Amount = amount, Rounds = rounds };

        static Imp099Expect Stats(int atk, params StatPartView[] parts) =>
            new Imp099ScreenContract(null, null).Facts(new Imp099Expect(), "TipBody", new SlotView { Atk = atk, AtkParts = parts, DefParts = new[] { Part(StatPartKind.Base, 2) }, Def = 2 });

        /// <summary>기본 4, 서로 다른 출처의 +1 둘, 2라운드 −2.</summary>
        static Imp099Expect MixedStat => Stats(4, Part(StatPartKind.Base, 4), Part(StatPartKind.Combat, 1), Part(StatPartKind.Relic, 1), Part(StatPartKind.Timed, -2, 2));

        [Test]
        public void StatSources_Exact_Pass()
        {
            Tip("ATK 4 (기본 4, 이번 전투 +1, 유물 +1, 2라운드 효과 −2)");
            Passes(MixedStat);
        }

        [TestCase("ATK 4", TestName = "내역 전체가 없음")]
        [TestCase("ATK 4 (기본 4, +1, 유물 +1, 2라운드 효과 −2)", TestName = "출처가 없음")]
        [TestCase("ATK 4 (기본 4, 앞자리 +1, 유물 +1, 2라운드 효과 −2)", TestName = "출처만 틀림")]
        [TestCase("ATK 4 (기본 4, 이번 전투 +1, 2라운드 효과 −2)", TestName = "같은 +1 둘 중 하나가 없음")]
        [TestCase("ATK 4 (기본 4, 이번 전투 +1, 이번 전투 +1, 유물 +1, 2라운드 효과 −2)", TestName = "같은 항목이 겹침")]
        [TestCase("ATK 4 (기본 4, 이번 전투 +2, 유물 +1, 2라운드 효과 −2)", TestName = "수치가 틀림")]
        [TestCase("ATK 4 (기본 4, 이번 전투 +1, 유물 +1, 3라운드 효과 −2)", TestName = "기간이 틀림")]
        [TestCase("ATK 5 (기본 4, 이번 전투 +1, 유물 +1, 2라운드 효과 −2)", TestName = "합계가 틀림")]
        [TestCase("ATK 4↑ (기본 4, 이번 전투 +1, 유물 +1, 2라운드 효과 −2)", TestName = "화살표가 틀림")]
        [TestCase("ATK 4 (기본 4, 이번 전투 +1, 유물 +1, 2라운드 효과 −2)\nATK 4 (기본 4, 이번 전투 +1, 유물 +1, 2라운드 효과 −2)", TestName = "내역이 두 번")]
        public void StatSources_Wrong_AreFound(string text)
        {
            Tip(text);
            Found("보이는 횟수", MixedStat);
        }

        [Test]
        public void StatSources_ShownWithoutAnyChange_AreFound()
        {
            Tip("ATK 4 (기본 4)");
            Found("보이는 횟수 1/0", Stats(4, Part(StatPartKind.Base, 4)));
        }

        /// <summary>기대값을 주지 않은 화면에서도 내역의 합과 방향은 늘 본다.</summary>
        [TestCase("ATK 9↑ (기본 4, 이번 전투 +1, 유물 +1)", "보정의 합이 값과 다름")]
        [TestCase("DEF 3↑ (기본 4, 이번 전투 −1)", "보정 방향이 값과 다름")]
        [TestCase("ATK 4↓ (기본 4, 이번 전투 −1, 유물 +1)", "보정 방향이 값과 다름")]
        public void StatSum_ThatDoesNotAddUp_IsFoundAnywhere(string text, string problem)
        {
            Tip(text);
            Found(problem);
        }

        // ===== EXEC-04: 특성 한도의 조건·대상·효과·단위 =====

        static TraitLimitView Limit(string id, TraitLimitScope scope, int remaining, int max) => new TraitLimitView { EffectId = "EFF.MON." + id, Scope = scope, Remaining = remaining, Max = max };
        static Imp099Expect Limits(params TraitLimitView[] limits) => Imp099ScreenContract.LimitFacts(new Imp099Expect(), "TipBody", limits);
        static Imp099Expect BurnBack => Limits(Limit("ELE.TP02.A", TraitLimitScope.Round, 1, 2), Limit("ELE.TP02.A", TraitLimitScope.OriginalCard, 2, 3));
        const string BurnBackText = "직접 공격을 받은 뒤 공격한 적에게 화상: 이번 라운드 1/2\n직접 공격을 받은 뒤 공격한 적에게 화상: 이 카드, 전투당 2/3";

        [Test]
        public void TraitLine_BothUnits_Pass()
        {
            Tip(BurnBackText);
            Passes(BurnBack);
        }

        [TestCase("직접 공격을 받은 뒤", "직접 공격 후", TestName = "한도: 조건이 틀림")]
        [TestCase("화상", "중독", TestName = "한도: 효과가 틀림")]
        [TestCase("공격한 적에게", "모든 적 몬스터에게", TestName = "한도: 대상이 틀림")]
        [TestCase("공격한 적에게 ", "", TestName = "한도: 대상이 없음")]
        [TestCase("이 카드, 전투당", "이 개체, 전투당", TestName = "한도: 개체와 원본 카드를 뒤바꿈")]
        [TestCase("1/2", "0/2", TestName = "한도: 남은 횟수가 틀림")]
        [TestCase("2/3", "2/2", TestName = "한도: 최대 횟수가 틀림")]
        [TestCase("직접 공격을 받은 뒤 공격한 적에게 화상: 이 카드", "[MISSING:ui.limit.line_to]: 이 카드", TestName = "한도: 문구 키가 틀림")]
        [TestCase("\n직접 공격을 받은 뒤 공격한 적에게 화상: 이 카드, 전투당 2/3", "", TestName = "한도: 한 줄이 없음")]
        [TestCase("전투당 2/3", "전투당 2/3\n처치 시 보호막: 이번 라운드 1/1", TestName = "한도: 없는 특성이 더 보임")]
        public void TraitLine_Wrong_IsFound(string right, string wrong)
        {
            StringAssert.Contains(right, BurnBackText);
            Tip(BurnBackText.Replace(right, wrong));
            Found("보이는 횟수", BurnBack);
        }

        // ===== EXEC-04: 상태 상세와 겹친 예고 =====

        static Imp099Expect StatusDetail => new Imp099ScreenContract(null, null).StatusFacts(new Imp099Expect(), "TipBody", new StatusView[0])
            .Once(new[] { "TipBody" }, "속박 2라운드", "중독 3 (줄지 않음)");

        [TestCase("속박 2라운드", TestName = "상태 상세: 하나가 없음")]
        [TestCase("속박 2라운드, 중독 3 (줄지 않음), 중독 3 (줄지 않음)", TestName = "상태 상세: 겹침")]
        [TestCase("속박 2라운드, 중독 4 (줄지 않음)", TestName = "상태 상세: 수치가 틀림")]
        [TestCase("속박 1라운드, 중독 3 (줄지 않음)", TestName = "상태 상세: 기간이 틀림")]
        public void StatusDetail_Wrong_IsFound(string text)
        {
            Tip(text);
            Found("보이는 횟수", StatusDetail);
        }

        [Test]
        public void StatusDetail_ThatShouldNotBeThere_IsFound()
        {
            Tip("화상 2 (라운드마다 1 감소), 도발 (전장에 있는 동안)");
            Found("보이는 횟수 2/0", new Imp099ScreenContract(null, null).StatusFacts(new Imp099Expect(), "TipBody", new StatusView[0]));
        }

        static Imp099Expect BothNotices => Imp099ScreenContract.Notices(new Imp099Expect(), "Enemy_1", "Intent_1", new IntentView { Blocked = true, WillRetarget = true, CanChange = true, Traps = new[] { 1, 3 } });

        [Test]
        public void Notices_BothAndTheTrap_Pass()
        {
            Label(_root, "Enemy_1", "대상 변경 예정", 28f, 0f, 200f);
            Label(_root, "Intent_1", "공격 5\n차단 예정\n발동 함정 1·3", 28f, 0f, 0f, 600f, 200f);
            Passes(BothNotices);
        }

        [TestCase("차단 예정\n발동 함정 1·3", "보이는 횟수 0/1 Enemy_1+Intent_1 [대상변경예정]")]
        [TestCase("대상 변경 예정\n발동 함정 1·3", "보이는 횟수 0/1 Enemy_1+Intent_1 [차단예정]")]
        [TestCase("대상 변경 예정\n차단 예정", "보이는 횟수 0/1 Enemy_1+Intent_1 [발동함정]")]
        [TestCase("대상 변경 예정\n차단 예정\n발동 함정 1", "보이는 횟수 0/1 Enemy_1+Intent_1 [발동함정1·3(?!")]
        [TestCase("대상 변경 예정\n차단 예정\n발동 함정 1·3\n변경 가능", "보이는 횟수 1/0 Enemy_1+Intent_1 [변경가능]")]
        public void Notices_OneMissing_IsFound(string text, string problem)
        {
            Label(_root, "Intent_1", text, 28f, 0f, 0f, 600f, 300f);
            Found(problem, BothNotices);
        }
    }
}
