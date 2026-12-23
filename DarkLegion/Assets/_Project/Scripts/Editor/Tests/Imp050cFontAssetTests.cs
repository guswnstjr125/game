#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEngine;

namespace DarkLegion.Editor.Tests
{
    /// <summary>IMP-050C (#235) 2-A: 승인 폰트로 만든 TMP Font Asset의 참조와 실제 글리프 표시. 제품 화면은 쓰지 않는다.</summary>
    [Category("IMP_050C")]
    public sealed class Imp050cFontAssetTests
    {
        const string Folder = "Assets/_Project/Fonts/NotoSansKR/";
        const string Sample = "뼈 병사 0123456789 ABC xyz +−×%/()[]{}·…↑↓ [MISSING:ui.test.unknown]";

        string _temp;
        TMP_FontAsset _regular;
        TMP_FontAsset _bold;
        GameObject _go;

        static TMP_FontAsset Load(string folder, string style) =>
            AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(folder + "NotoSansKR-" + style + " SDF.asset");

        // Dynamic 폰트는 에디터에서 쓰면 글리프가 에셋에 저장된다. 저장소 에셋 대신 복사본으로 그린다.
        TMP_FontAsset Copy(string style)
        {
            string name = "NotoSansKR-" + style + " SDF.asset";
            Assert.IsTrue(AssetDatabase.CopyAsset(Folder + name, _temp + name));
            return Load(_temp, style);
        }

        [SetUp]
        public void SetUp()
        {
            _temp = "Assets/Imp050cFontTest_" + System.Guid.NewGuid().ToString("N") + "/";
            AssetDatabase.CreateFolder("Assets", _temp.Substring("Assets/".Length).TrimEnd('/'));
            _regular = Copy("Regular");
            _bold = Copy("Bold");
            _go = new GameObject("Imp050cFont", typeof(RectTransform), typeof(Canvas));
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_go);
            AssetDatabase.DeleteAsset(_temp.TrimEnd('/'));
        }

        [TestCase("Regular")]
        [TestCase("Bold")]
        public void FontAsset_UsesApprovedSource_AndDynamicMultiAtlas(string style)
        {
            var font = Load(Folder, style);
            string path = AssetDatabase.GetAssetPath(font);
            Assert.AreEqual(Folder + "NotoSansKR-" + style + ".otf", AssetDatabase.GetAssetPath(font.sourceFontFile));
            Assert.AreEqual(AtlasPopulationMode.Dynamic, font.atlasPopulationMode);
            Assert.IsTrue(font.isMultiAtlasTexturesEnabled);
            Assert.AreEqual(path, AssetDatabase.GetAssetPath(font.material));
            Assert.AreEqual(path, AssetDatabase.GetAssetPath(font.atlasTexture));
            Assert.IsNotNull(font.material.shader);
        }

        [TestCase("Regular")]
        [TestCase("Bold")]
        public void OfficialNamesAndSymbols_AreDrawnByThatFont_WithoutMissingGlyph(string style)
        {
            var font = style == "Bold" ? _bold : _regular;
            AssertDrawnBy(font, "<noparse>" + ProductCharacters() + "</noparse>", font);
        }

        [TestCase("Regular")]
        [TestCase("Bold")]
        public void CharactersBeyondOneAtlas_GoToNextPage_AndAreDrawn(string style)
        {
            var font = style == "Bold" ? _bold : _regular;
            AssertDrawnBy(font, new string(Enumerable.Range(0xAC00, 1500).Select(c => (char)c).ToArray()), font);
            // TMP는 페이지 배열을 두 배씩 늘려 뒤쪽 칸이 빌 수 있다. 글리프가 실제로 쓰는 페이지만 본다.
            var pages = font.characterTable.Select(c => c.glyph.atlasIndex).Distinct().ToArray();
            Assert.Greater(pages.Length, 1);
            foreach (int page in pages)
            {
                Assert.IsNotNull(font.atlasTextures[page]);
                Assert.AreEqual(AssetDatabase.GetAssetPath(font), AssetDatabase.GetAssetPath(font.atlasTextures[page]));
            }
        }

        [Test]
        public void BoldTag_OnRegular_UsesBoldFontAsset()
        {
            Assert.AreSame(Load(Folder, "Bold"), Load(Folder, "Regular").fontWeightTable[7].regularTypeface);
            _regular.fontWeightTable[7].regularTypeface = _bold;
            AssertDrawnBy(_regular, "<b>뼈 병사</b>", _bold);
        }

        [Test]
        public void HangulMissingInPrimaryFont_FallsBackToNoto()
        {
            const string source = "Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset";
            Assert.IsTrue(AssetDatabase.CopyAsset(source, _temp + "Primary.asset"));
            var primary = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(_temp + "Primary.asset");
            primary.fallbackFontAssetTable = new List<TMP_FontAsset> { _regular };
            AssertDrawnBy(primary, "뼈병사", _regular);
        }

        /// <summary>제품 기본 폰트는 Noto Sans KR Regular, 다음은 TMP 기본 폰트다. 되돌아오는 폴백이 없다.</summary>
        [Test]
        public void TmpSettings_DefaultIsNotoRegular_FallbackHasNoCycle_AndHangulWrapsByWord()
        {
            var regular = Load(Folder, "Regular");
            Assert.AreSame(regular, TMP_Settings.defaultFontAsset);
            CollectionAssert.AreEqual(new[] { "LiberationSans SDF" }, TMP_Settings.fallbackFontAssets.Select(f => f.name).ToArray());
            var path = new Stack<TMP_FontAsset>();
            void Walk(TMP_FontAsset font)
            {
                Assert.IsNotNull(font, "깨진 폴백 참조");
                CollectionAssert.DoesNotContain(path, font, "순환 폴백");
                path.Push(font);
                foreach (var next in font.fallbackFontAssetTable ?? new List<TMP_FontAsset>()) Walk(next);
                path.Pop();
            }
            path.Push(regular);
            foreach (var next in TMP_Settings.fallbackFontAssets) Walk(next);
            Assert.IsNull(TMP_Settings.defaultSpriteAsset);
            Assert.IsTrue(TMP_Settings.useModernHangulLineBreakingRules);

            var label = _go.AddComponent<TextMeshProUGUI>();
            label.font = _regular;
            label.fontSize = 24;
            label.text = "적을 처치하면 버린 더미에서 가장 최근에 들어간 몬스터 카드를 손패로 되돌립니다.";
            label.rectTransform.sizeDelta = new Vector2(200f, 400f);
            label.ForceMeshUpdate(true, true);
            Assert.Greater(label.textInfo.lineCount, 2);
            for (int i = 0; i < label.textInfo.lineCount - 1; i++)
            {
                int last = label.textInfo.lineInfo[i].lastCharacterIndex;
                Assert.IsTrue(char.IsWhiteSpace(label.textInfo.characterInfo[last].character), "단어 가운데에서 줄이 바뀌었다: " + i);
            }
        }

        [TestCase("SharedScreenRoot", 5)]
        [TestCase("SharedActionButton", 1)]
        public void SharedPrefabs_UseTmpWithNoto_AndKeepReferences(string name, int labels)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/UI/" + name + ".prefab");
            Assert.IsEmpty(prefab.GetComponentsInChildren<UnityEngine.UI.Text>(true));
            foreach (var t in prefab.GetComponentsInChildren<Transform>(true))
                Assert.AreEqual(0, GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject), t.name);
            var texts = prefab.GetComponentsInChildren<TMP_Text>(true);
            Assert.AreEqual(labels, texts.Length);
            foreach (var text in texts)
            {
                Assert.AreSame(Load(Folder, "Regular"), text.font);
                Assert.IsNotNull(text.fontSharedMaterial);
                Assert.IsFalse(text.raycastTarget);
            }
        }

        void AssertDrawnBy(TMP_FontAsset font, string text, TMP_FontAsset expected)
        {
            var label = _go.AddComponent<TextMeshProUGUI>();
            label.font = font;
            label.text = text;
            label.ForceMeshUpdate(true, true);
            Assert.Greater(label.textInfo.characterCount, 0);
            var wrong = label.textInfo.characterInfo.Take(label.textInfo.characterCount)
                .Where(c => c.textElement == null || c.textElement.unicode != c.character || c.fontAsset != expected)
                .Select(c => c.character).ToArray();
            Assert.IsEmpty(wrong, new string(wrong));
        }

        /// <summary>Player 빌드 출력에 폰트 라이선스 원문이 바이트까지 그대로 들어간다 (EXEC-04 F03).</summary>
        [Test]
        public void PlayerOutput_ContainsFontLicenses_Unchanged_AndMissingSourceStopsBuild()
        {
            string output = Path.Combine(Path.GetTempPath(), "dl-font-license-" + System.Guid.NewGuid().ToString("N"));
            try
            {
                DesignDataBuildProcessor.DeployFontLicenses(Application.dataPath, output);
                Assert.AreEqual(3, Directory.GetFiles(output, "*", SearchOption.AllDirectories).Length);
                foreach (var (source, destination) in DesignDataBuildProcessor.FontLicenses)
                    CollectionAssert.AreEqual(File.ReadAllBytes(Path.Combine(Application.dataPath, source)), File.ReadAllBytes(Path.Combine(output, destination)), destination);
                StringAssert.Contains("SIL OPEN FONT LICENSE", File.ReadAllText(Path.Combine(output, "Licenses/NotoSansKR/LICENSE.txt")));
                StringAssert.Contains("Adobe", File.ReadAllText(Path.Combine(output, "Licenses/NotoSansKR/COPYRIGHT.txt")));
                Assert.Throws<UnityEditor.Build.BuildFailedException>(() => DesignDataBuildProcessor.ValidateFontLicenses(output));
            }
            finally
            {
                if (Directory.Exists(output)) Directory.Delete(output, true);
            }
        }

        static string ProductCharacters()
        {
            string catalog = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "OfficialCatalog"));
            var chars = new SortedSet<char>(Sample);
            foreach (string file in Directory.GetFiles(catalog, "*.json"))
                chars.UnionWith(File.ReadAllText(file).Where(c => c > ' '));
            return new string(chars.ToArray());
        }
    }
}
#endif
