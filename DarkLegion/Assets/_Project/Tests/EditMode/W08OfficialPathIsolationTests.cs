using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// NEW-W08-01 (#390) 공식 화면 소스가 레거시 화면·세션을 이름으로 부르지 않는다. 실행 중 호출 0건은 스모크가 따로 본다.
    /// 레거시는 레거시끼리만 부르므로, 이 시험이 통과하면 제거(#391) 뒤에도 공식 화면은 컴파일된다.
    /// </summary>
    [Category("W08")]
    public sealed class W08OfficialPathIsolationTests
    {
        static readonly string[] LegacyTypes = { "RunMapView", "RunMapSession", "ShopScreenView", "EventScreenView", "RestScreenView", "CardPickView",
            "ShopScreenSession", "EventScreenSession", "RestScreenSession", "ClassSelectScreenSession", "MetaGrowthScreenSession", "NodeQaDriver" };
        static readonly string[] LegacyViews = { "RunMapView.cs", "ShopScreenView.cs", "EventScreenView.cs", "RestScreenView.cs", "CardPickView.cs" };

        static string Scripts()
        {
            string dir = TestContext.CurrentContext.TestDirectory;
            while (!Directory.Exists(Path.Combine(dir, "DarkLegion", "OfficialCatalog"))) dir = Directory.GetParent(dir).FullName;
            return Path.Combine(dir, "DarkLegion", "Assets", "_Project", "Scripts");
        }

        /// <summary>주석은 빼고 본다.</summary>
        static string Code(string path) => Regex.Replace(File.ReadAllText(path), @"//[^\n]*|/\*.*?\*/", "", RegexOptions.Singleline);

        static string[] OfficialFiles() => Directory.GetFiles(Path.Combine(Scripts(), "UI"), "*.cs").Where(f => !LegacyViews.Contains(Path.GetFileName(f)))
            .Concat(new[] { "RunScreenSession.cs", "RunViewModel.cs", "RunNodeView.cs", "RunShopView.cs", "RunErrorPolicy.cs", "BattleScreenSession.cs", "CardInputFlow.cs", "GuideFlow.cs", "BattleLog.cs" }
                .Select(f => Path.Combine(Scripts(), "Core", "UI", f))).ToArray();

        [Test]
        public void OfficialScreens_NeverNameLegacyScreensOrSessions()
        {
            var files = OfficialFiles();
            CollectionAssert.Contains(files.Select(Path.GetFileName), "RunScreenController.cs");
            Assert.Greater(files.Length, 15);
            var found = files.SelectMany(f => LegacyTypes.Where(t => Regex.IsMatch(Code(f), @"\b" + t + @"\b")).Select(t => Path.GetFileName(f) + " → " + t)).ToArray();
            Assert.IsEmpty(found);
        }
    }
}
