using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace DarkLegion.Editor
{
    public sealed class DesignDataBuildProcessor : IPreprocessBuildWithReport, IPostprocessBuildWithReport
    {
        private const string DirectoryName = "DesignData";

        // 배포 계약은 tools/export_game_data.py의 SHEETS 목록과 동일하다.
        private static readonly string[] RequiredTables =
        {
            "Boss_List", "Boss_Phase", "Boss_TurnCycle", "Cards_Effect",
            "Cards_FloorUnlock", "Cards_Master", "Cards_Text", "Cards_Upgrade",
            "Consumables", "Curse_Cards", "Encounters", "Enemies_Master",
            "Enemy_Actions", "Event_FloorPool", "Events_MVP", "Floor_Scale",
            "Fusion_RandomPool", "Fusion_Recipes", "Keywords", "Meta_Achievement",
            "Meta_Currency", "Meta_Unlock", "Monster_Effects", "Monsters_Master",
            "Player_Stats", "Position_Bonus", "Relics_MVP", "RestNode_Rules",
            "Reward_BattleTable", "Reward_EliteRelic", "Shop_Prices", "Status_Master",
        };

        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            if (IsWindows(report.summary.platform))
                ValidateSource(SourceDirectory());
        }

        public void OnPostprocessBuild(BuildReport report)
        {
            if (!IsWindows(report.summary.platform)) return;

            string outputDirectory = Path.GetDirectoryName(Path.GetFullPath(report.summary.outputPath));
            string source = SourceDirectory();
            string destination = Path.Combine(outputDirectory, DirectoryName);
            if (string.Equals(source, destination, StringComparison.OrdinalIgnoreCase))
                throw new BuildFailedException("Windows 빌드 출력은 Unity 프로젝트 외부의 별도 폴더를 사용하세요.");

            ValidateSource(source);
            try
            {
                Directory.CreateDirectory(destination);
                foreach (string table in RequiredTables)
                {
                    string name = table + ".json";
                    File.Copy(Path.Combine(source, name), Path.Combine(destination, name), overwrite: true);
                }
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                throw new BuildFailedException($"DesignData를 '{destination}'에 배포하지 못했습니다. {error.Message}");
            }
        }

        private static bool IsWindows(BuildTarget target) =>
            target == BuildTarget.StandaloneWindows || target == BuildTarget.StandaloneWindows64;

        private static string SourceDirectory() =>
            Path.GetFullPath(Path.Combine(Application.dataPath, "..", DirectoryName));

        private static void ValidateSource(string source)
        {
            var missing = RequiredTables.Select(table => table + ".json")
                .Where(name => !File.Exists(Path.Combine(source, name)))
                .ToArray();
            if (missing.Length > 0)
                throw new BuildFailedException(
                    $"필수 DesignData가 '{source}'에 없습니다. 누락: {string.Join(", ", missing)}. " +
                    "저장소 루트에서 python tools/export_game_data.py를 실행하세요.");
        }
    }
}
