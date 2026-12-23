#if UNITY_EDITOR
using System.IO;
using System.Linq;
using DarkLegion.Core;
using DarkLegion.Data;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

namespace DarkLegion.Editor.Tests
{
    /// <summary>IMP-092 (#388): 공식 문구 표의 배포와 폰트 글자 포함.</summary>
    [Category("IMP_092")]
    public sealed class Imp092OfficialTextAssetTests
    {
        static string ProjectRoot => Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        string _output;

        [SetUp]
        public void SetUp() => _output = Path.Combine(Path.GetTempPath(), "dl-official-text-" + System.Guid.NewGuid().ToString("N"));

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_output)) Directory.Delete(_output, true);
        }

        [Test]
        public void PlayerOutput_ContainsOnlyTheTextFile_Unchanged_OutsideTheCatalog()
        {
            DesignDataBuildProcessor.DeployOfficialText(ProjectRoot, _output);
            string deployed = Path.Combine(_output, OfficialTextCatalog.RelativePath);
            CollectionAssert.AreEqual(new[] { Path.GetFullPath(deployed) }, Directory.GetFiles(_output, "*", SearchOption.AllDirectories).Select(Path.GetFullPath));
            CollectionAssert.AreEqual(File.ReadAllBytes(Path.Combine(ProjectRoot, OfficialTextCatalog.RelativePath)), File.ReadAllBytes(deployed));
        }

        [Test]
        public void MissingOrDuplicatedText_StopsBuild_ButRuntimeLoaderDoesNotThrow()
        {
            string file = Path.Combine(_output, OfficialTextCatalog.RelativePath);
            Assert.Throws<BuildFailedException>(() => DesignDataBuildProcessor.ValidateOfficialText(_output));
            Assert.IsNotEmpty(OfficialTextRuntimeLoader.Read(file).Errors);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file, "{\"rows\":[{\"key\":\"a.b\",\"ko\":\"하나\"},{\"key\":\"a.b\",\"ko\":\"둘\"}]}");
            Assert.Throws<BuildFailedException>(() => DesignDataBuildProcessor.ValidateOfficialText(_output));
        }

        [TestCase("Regular")]
        [TestCase("Bold")]
        public void EveryCharacterOfTheTable_IsInTheProductFont(string style)
        {
            var font = AssetDatabase.LoadAssetAtPath<Font>("Assets/_Project/Fonts/NotoSansKR/NotoSansKR-" + style + ".otf");
            Assert.NotNull(font);
            // 임시 아틀라스로 확인해 저장된 폰트 자산을 바꾸지 않는다.
            var probe = TMP_FontAsset.CreateFontAsset(font);
            try
            {
                var texts = OfficialTextRuntimeLoader.Read(Path.Combine(ProjectRoot, OfficialTextCatalog.RelativePath));
                string characters = new string(texts.Keys.SelectMany(key => { texts.TryGetTemplate(key, out string text); return text; })
                    .Where(c => c > ' ').Distinct().ToArray());
                probe.TryAddCharacters(characters, out string missing);
                Assert.IsTrue(string.IsNullOrEmpty(missing), "빠진 글자: " + missing);
            }
            finally
            {
                Object.DestroyImmediate(probe);
            }
        }
    }
}
#endif
