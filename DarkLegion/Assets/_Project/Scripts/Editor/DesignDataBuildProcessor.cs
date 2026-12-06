using System;
using System.IO;
using System.Linq;
using System.Text;
using DarkLegion.Core;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace DarkLegion.Editor
{
    /// <summary>
    /// Windows 빌드 전처리: 레거시 DesignData 32종 검사·복사(기존) + 공식 카탈로그 게이트(IMP-037C).
    /// 모드: 환경변수 DARKLEGION_REQUIRE_OFFICIAL_CATALOG=1|true|yes|required → OfficialRequired, 그 외 Development.
    /// 공식 경로: DARKLEGION_OFFICIAL_CATALOG 또는 &lt;Unity프로젝트&gt;/OfficialCatalog.
    /// </summary>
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
            if (!IsWindows(report.summary.platform)) return;
            ValidateSource(SourceDirectory());
            ValidateOfficialCatalogOrThrow(UnityProjectRoot(), OfficialCatalogGate.ModeFromEnvironment());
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
            ValidateOfficialCatalogOrThrow(UnityProjectRoot(), OfficialCatalogGate.ModeFromEnvironment());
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

        /// <summary>EditMode·도구에서 빌드 게이트와 같은 경로를 검증한다. 실패 시 예외.</summary>
        public static OfficialCatalogGateResult ValidateOfficialCatalogOrThrow(string unityProjectRoot, OfficialCatalogGateMode mode)
        {
            string catalogDirectory = ResolveOfficialCatalogDirectory(unityProjectRoot);
            var result = OfficialCatalogGate.Validate(catalogDirectory, mode);
            LogGateResult(result, mode, catalogDirectory);
            if (!result.IsSuccess)
            {
                throw new BuildFailedException(FormatFailure(result, mode, catalogDirectory));
            }
            return result;
        }

        /// <summary>예외 없이 게이트만 실행 (테스트용).</summary>
        public static OfficialCatalogGateResult EvaluateOfficialCatalog(string unityProjectRoot, OfficialCatalogGateMode mode)
        {
            string catalogDirectory = ResolveOfficialCatalogDirectory(unityProjectRoot);
            return OfficialCatalogGate.Validate(catalogDirectory, mode);
        }

        public static string ResolveOfficialCatalogDirectory(string unityProjectRoot)
        {
            string env = Environment.GetEnvironmentVariable(OfficialCatalogGate.OfficialCatalogPathEnvVar);
            if (!string.IsNullOrWhiteSpace(env)) return Path.GetFullPath(env);
            if (string.IsNullOrWhiteSpace(unityProjectRoot))
                return Path.GetFullPath(OfficialCatalogGate.DefaultRelativeDirectoryName);
            return Path.GetFullPath(Path.Combine(unityProjectRoot, OfficialCatalogGate.DefaultRelativeDirectoryName));
        }

        private static void LogGateResult(OfficialCatalogGateResult result, OfficialCatalogGateMode mode, string directory)
        {
            string prefix = $"[IMP-037C OfficialCatalogGate mode={mode} dir={directory}] ";
            if (result.OfficialCatalogAbsent)
            {
                Debug.LogWarning(prefix + result.Message + " 공식 데이터 검증을 PASS로 기록하지 않습니다.");
                return;
            }
            if (!result.IsSuccess)
            {
                Debug.LogError(prefix + result.Message + "\n" + FormatErrors(result));
                return;
            }
            if (result.Warnings != null && result.Warnings.Count > 0)
            {
                Debug.LogWarning(prefix + result.Message + $" 경고 {result.Warnings.Count}건.\n" + FormatWarnings(result));
            }
            else
            {
                Debug.Log(prefix + result.Message);
            }
        }

        private static string FormatFailure(OfficialCatalogGateResult result, OfficialCatalogGateMode mode, string directory)
        {
            var sb = new StringBuilder();
            sb.Append("공식 카탈로그 빌드 검증 실패 (mode=").Append(mode).Append(", dir=").Append(directory).Append("). ");
            sb.Append(result.Message).Append(' ');
            sb.Append("레거시 DesignData로 대체하지 않습니다. ");
            sb.Append(FormatErrors(result));
            return sb.ToString();
        }

        private static string FormatErrors(OfficialCatalogGateResult result)
        {
            if (result.Errors == null || result.Errors.Count == 0) return "";
            return string.Join(" | ", result.Errors.Take(20).Select(e =>
                $"{e.Table}/{e.RecordId}.{e.Field}[{e.ErrorKind}] {e.Reason}"));
        }

        private static string FormatWarnings(OfficialCatalogGateResult result)
        {
            if (result.Warnings == null || result.Warnings.Count == 0) return "";
            return string.Join(" | ", result.Warnings.Take(20).Select(e =>
                $"{e.Table}/{e.RecordId}.{e.Field} {e.Reason}"));
        }

        private static bool IsWindows(BuildTarget target) =>
            target == BuildTarget.StandaloneWindows || target == BuildTarget.StandaloneWindows64;

        private static string UnityProjectRoot() =>
            Path.GetFullPath(Path.Combine(Application.dataPath, ".."));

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
