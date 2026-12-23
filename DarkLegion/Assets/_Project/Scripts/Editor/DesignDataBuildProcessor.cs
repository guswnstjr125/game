using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using DarkLegion.Core;
using DarkLegion.Data;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace DarkLegion.Editor
{
    /// <summary>
    /// Windows 빌드 전처리: 레거시 DesignData 32종 검사·복사(기존) + 공식 카탈로그 게이트(IMP-037C).
    /// 모드: DARKLEGION_REQUIRE_OFFICIAL_CATALOG (미설정=Development, 잘못된 값=빌드 실패).
    /// 공식 JSON: DARKLEGION_OFFICIAL_CATALOG 또는 &lt;Unity프로젝트&gt;/OfficialCatalog.
    /// 공식 Excel: DARKLEGION_OFFICIAL_CATALOG_XLSX 또는 &lt;Unity프로젝트&gt;/OfficialCatalog.xlsx
    /// 공식 JSON이 존재하거나 OfficialRequired이면 Excel 일치 검증을 생략하지 않는다.
    /// </summary>
    public sealed class DesignDataBuildProcessor : IPreprocessBuildWithReport, IPostprocessBuildWithReport
    {
        private const string DirectoryName = "DesignData";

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

        /// <summary>Player에 들어가는 폰트의 라이선스 원문 (Assets 기준 경로 → 빌드 출력 기준 경로, IMP-050C). 원문을 그대로 복사한다.</summary>
        public static readonly (string Source, string Destination)[] FontLicenses =
        {
            ("_Project/Fonts/NotoSansKR/LICENSE.txt", "Licenses/NotoSansKR/LICENSE.txt"),
            ("_Project/Fonts/NotoSansKR/COPYRIGHT.txt", "Licenses/NotoSansKR/COPYRIGHT.txt"),
            ("TextMesh Pro/Fonts/LiberationSans - OFL.txt", "Licenses/LiberationSans/LiberationSans - OFL.txt"),
        };

        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            if (!IsWindows(report.summary.platform)) return;
            ValidateSource(SourceDirectory());
            ValidateFontLicenses(Application.dataPath);
            ValidateOfficialText(UnityProjectRoot());
            ValidateOfficialCatalogOrThrow(UnityProjectRoot(), ResolveModeOrThrow());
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
            var officialResult = ValidateOfficialCatalogOrThrow(UnityProjectRoot(), ResolveModeOrThrow());
            try
            {
                Directory.CreateDirectory(destination);
                foreach (string table in RequiredTables)
                {
                    string name = table + ".json";
                    File.Copy(Path.Combine(source, name), Path.Combine(destination, name), overwrite: true);
                }

                DeployFontLicenses(Application.dataPath, outputDirectory);
                DeployOfficialText(UnityProjectRoot(), outputDirectory);

                // IMP-044: 검증된 공식 JSON 16종을 빌드 출력의 OfficialCatalog 폴더에도 함께 배포한다.
                if (!officialResult.OfficialCatalogAbsent)
                {
                    string officialSource = ResolveOfficialCatalogDirectory(UnityProjectRoot());
                    string officialDestination = Path.Combine(outputDirectory, OfficialCatalogGate.DefaultRelativeDirectoryName);
                    Directory.CreateDirectory(officialDestination);
                    foreach (string fileName in OfficialCatalogLoader.FileNames)
                    {
                        File.Copy(Path.Combine(officialSource, fileName), Path.Combine(officialDestination, fileName), overwrite: true);
                    }
                }
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                throw new BuildFailedException($"DesignData/OfficialCatalog/OfficialText/Licenses를 '{outputDirectory}'에 배포하지 못했습니다. {error.Message}");
            }
        }

        public static void ValidateFontLicenses(string assetsDirectory)
        {
            var missing = FontLicenses.Select(file => file.Source)
                .Where(name => !File.Exists(Path.Combine(assetsDirectory, name))).ToArray();
            if (missing.Length > 0)
                throw new BuildFailedException("배포할 폰트 라이선스 원문이 없습니다. 누락: " + string.Join(", ", missing));
        }

        public static void DeployFontLicenses(string assetsDirectory, string outputDirectory)
        {
            ValidateFontLicenses(assetsDirectory);
            foreach (var (source, destination) in FontLicenses)
            {
                string target = Path.Combine(outputDirectory, destination);
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.Copy(Path.Combine(assetsDirectory, source), target, overwrite: true);
            }
        }

        /// <summary>공식 문구 표는 카탈로그와 따로 검사하고 배포한다 (IMP-092). 내용 검사는 tools/check_design.py의 O3가 맡는다.</summary>
        public static void ValidateOfficialText(string unityProjectRoot)
        {
            var errors = OfficialTextRuntimeLoader.Read(Path.Combine(unityProjectRoot, OfficialTextCatalog.RelativePath)).Errors;
            if (errors.Count > 0) throw new BuildFailedException("공식 문구 표를 배포할 수 없습니다. " + string.Join(" | ", errors.Take(20)));
        }

        public static void DeployOfficialText(string unityProjectRoot, string outputDirectory)
        {
            ValidateOfficialText(unityProjectRoot);
            string target = Path.Combine(outputDirectory, OfficialTextCatalog.RelativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            File.Copy(Path.Combine(unityProjectRoot, OfficialTextCatalog.RelativePath), target, overwrite: true);
        }

        public static OfficialCatalogGateMode ResolveModeOrThrow()
        {
            try
            {
                return OfficialCatalogGate.ModeFromEnvironment();
            }
            catch (InvalidOperationException ex)
            {
                throw new BuildFailedException(ex.Message);
            }
        }

        public static OfficialCatalogGateResult ValidateOfficialCatalogOrThrow(string unityProjectRoot, OfficialCatalogGateMode mode)
        {
            string catalogDirectory = ResolveOfficialCatalogDirectory(unityProjectRoot);
            var result = OfficialCatalogGate.Validate(catalogDirectory, mode);
            LogGateResult(result, mode, catalogDirectory);
            if (!result.IsSuccess)
                throw new BuildFailedException(FormatFailure(result, mode, catalogDirectory));

            if (!result.OfficialCatalogAbsent)
            {
                string workbook = OfficialCatalogGate.ResolveCatalogWorkbook(unityProjectRoot);
                if (!VerifyExcelMatch(catalogDirectory, workbook, out string excelMessage))
                    throw new BuildFailedException(
                        $"공식 Excel/JSON 일치 검증 실패 (dir={catalogDirectory}, xlsx={workbook ?? "<missing>"}). {excelMessage}");
                UnityEngine.Debug.Log($"[IMP-037C] {excelMessage}");
            }

            return result;
        }

        public static OfficialCatalogGateResult EvaluateOfficialCatalog(string unityProjectRoot, OfficialCatalogGateMode mode)
        {
            string catalogDirectory = ResolveOfficialCatalogDirectory(unityProjectRoot);
            var result = OfficialCatalogGate.Validate(catalogDirectory, mode);
            if (!result.IsSuccess || result.OfficialCatalogAbsent) return result;
            string workbook = OfficialCatalogGate.ResolveCatalogWorkbook(unityProjectRoot);
            if (!VerifyExcelMatch(catalogDirectory, workbook, out string excelMessage))
            {
                return OfficialCatalogGateResult.Failed(
                    excelMessage,
                    new[]
                    {
                        new DataValidationError("", "", "workbook", SchemaErrorKind.RuleInvariantViolation,
                            workbook ?? "<missing>", excelMessage)
                    },
                    result.Warnings);
            }
            return result;
        }

        public static string ResolveOfficialCatalogDirectory(string unityProjectRoot) =>
            OfficialCatalogGate.ResolveCatalogDirectory(unityProjectRoot);

        public static bool VerifyExcelMatch(string catalogDirectory, string workbook, out string message)
        {
            message = null;
            if (string.IsNullOrWhiteSpace(workbook))
            {
                message = "공식 Excel 경로가 없습니다. DARKLEGION_OFFICIAL_CATALOG_XLSX 또는 <UnityProject>/OfficialCatalog.xlsx";
                return false;
            }
            if (!File.Exists(workbook))
            {
                message = "공식 Excel 원본이 없습니다: " + workbook;
                return false;
            }

            string repoRoot = FindRepoRoot(unityProjectRootHint: null);
            string checker = Path.Combine(repoRoot, "tools", "official_catalog_excel_check.py");
            if (!File.Exists(checker))
            {
                message = "공식 Excel 검증 도구가 없습니다: " + checker;
                return false;
            }

            var psi = new ProcessStartInfo
            {
                FileName = FindPython(),
                WorkingDirectory = repoRoot,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add(checker);
            psi.ArgumentList.Add("--input");
            psi.ArgumentList.Add(workbook);
            psi.ArgumentList.Add("--out");
            psi.ArgumentList.Add(catalogDirectory);

            try
            {
                using var proc = Process.Start(psi);
                if (proc == null)
                {
                    message = "공식 Excel 검증 프로세스를 시작하지 못했습니다.";
                    return false;
                }
                string stdout = proc.StandardOutput.ReadToEnd();
                string stderr = proc.StandardError.ReadToEnd();
                if (!proc.WaitForExit(180000))
                {
                    try { proc.Kill(); } catch { /* ignore */ }
                    message = "공식 Excel/JSON 일치 검증 타임아웃";
                    return false;
                }
                if (proc.ExitCode != 0)
                {
                    message = (stderr + "\n" + stdout).Trim();
                    if (string.IsNullOrEmpty(message))
                        message = "공식 Excel/JSON 일치 검증 실패 exit=" + proc.ExitCode;
                    return false;
                }
                message = "official Excel/JSON match OK";
                return true;
            }
            catch (Exception ex)
            {
                message = "공식 Excel 검증 도구 실행 실패: " + ex.Message;
                return false;
            }
        }

        private static string FindRepoRoot(string unityProjectRootHint)
        {
            string env = Environment.GetEnvironmentVariable("DARKLEGION_REPO_ROOT");
            if (!string.IsNullOrWhiteSpace(env) && Directory.Exists(env)) return Path.GetFullPath(env);

            string start = unityProjectRootHint;
            if (string.IsNullOrWhiteSpace(start))
                start = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            var dir = new DirectoryInfo(start);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "tools", "export_game_data.py")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            return Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
        }

        private static string FindPython()
        {
            string env = Environment.GetEnvironmentVariable("DARKLEGION_PYTHON");
            if (!string.IsNullOrWhiteSpace(env)) return env;
            string local = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Programs", "Python", "Python312", "python.exe");
            if (File.Exists(local)) return local;
            return "python";
        }

        private static void LogGateResult(OfficialCatalogGateResult result, OfficialCatalogGateMode mode, string directory)
        {
            string prefix = $"[IMP-037C OfficialCatalogGate mode={mode} dir={directory}] ";
            if (result.OfficialCatalogAbsent)
            {
                UnityEngine.Debug.LogWarning(prefix + result.Message + " 공식 데이터 검증을 PASS로 기록하지 않습니다.");
                return;
            }
            if (!result.IsSuccess)
            {
                UnityEngine.Debug.LogError(prefix + result.Message + "\n" + FormatErrors(result));
                return;
            }
            if (result.Warnings != null && result.Warnings.Count > 0)
                UnityEngine.Debug.LogWarning(prefix + result.Message + $" 경고 {result.Warnings.Count}건.\n" + FormatWarnings(result));
            else
                UnityEngine.Debug.Log(prefix + result.Message);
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
