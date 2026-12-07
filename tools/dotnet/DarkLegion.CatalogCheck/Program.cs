using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using DarkLegion.Core;

namespace DarkLegion.CatalogCheck
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            if (args.Length >= 1 && args[0] == "--gate")
                return RunGateArgs(args);
            if (args.Length == 2 && args[0] == "--dir") return LoadDirectory(args[1]);
            if (args.Length != 0)
            {
                Console.Error.WriteLine("usage: CatalogCheck                 (stdin: {table: json} 검증, IMP-036)");
                Console.Error.WriteLine("       CatalogCheck --dir DIR       (IMP-037A 출력 디렉터리 Core 로딩, IMP-037B)");
                Console.Error.WriteLine("       CatalogCheck --gate DIR [development|required] [--workbook XLSX]");
                return 2;
            }

            var documents = JsonSerializer.Deserialize<Dictionary<string, string>>(Console.In.ReadToEnd());
            var result = GameDataLoader.LoadValidatedSchema(documents);
            if (result.Warnings != null && result.Warnings.Count > 0)
                Console.Error.WriteLine($"schema warnings: {result.Warnings.Count}");
            Console.WriteLine(JsonSerializer.Serialize(Describe(result.Errors)));
            return result.IsValid ? 0 : 1;
        }

        private static int RunGateArgs(string[] args)
        {
            if (args.Length < 2)
            {
                Console.Error.WriteLine("CatalogCheck --gate DIR [development|required] [--workbook XLSX]");
                return 2;
            }

            string dir = args[1];
            string modeRaw = "development";
            string workbook = Environment.GetEnvironmentVariable(OfficialCatalogGate.OfficialCatalogWorkbookEnvVar);
            for (int i = 2; i < args.Length; i++)
            {
                if (args[i] == "--workbook")
                {
                    if (i + 1 >= args.Length)
                    {
                        Console.Error.WriteLine("--workbook 경로가 필요합니다.");
                        return 2;
                    }
                    workbook = args[++i];
                    continue;
                }
                if (i == 2 && !args[i].StartsWith("--", StringComparison.Ordinal))
                {
                    modeRaw = args[i];
                    continue;
                }
                Console.Error.WriteLine($"알 수 없는 인수: {args[i]}");
                return 2;
            }

            if (!OfficialCatalogGate.TryParseMode(modeRaw, out var mode, out string modeError))
            {
                Console.Error.WriteLine(modeError);
                Console.WriteLine(JsonSerializer.Serialize(new
                {
                    success = false,
                    absent = false,
                    mode = modeRaw,
                    message = modeError,
                    errors = new[]
                    {
                        new
                        {
                            Table = "",
                            RecordId = "",
                            Field = "mode",
                            Kind = SchemaErrorKind.InvalidEnum.ToString(),
                            ActualOrTargetValue = modeRaw,
                            Reason = modeError
                        }
                    },
                    warnings = Array.Empty<object>()
                }));
                return 1;
            }

            return RunGate(dir, mode, workbook);
        }

        private static int LoadDirectory(string directory)
        {
            var result = OfficialCatalogLoader.LoadDirectory(directory);
            var catalog = result.Catalog;
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                errors = Describe(result.Errors),
                warnings = Describe(result.Warnings),
                tables = catalog?.Schema.TableCounts.OrderBy(kv => kv.Key, StringComparer.Ordinal).ToDictionary(kv => kv.Key, kv => kv.Value),
                effectLinks = catalog?.EffectLinks.Count,
                handlerIds = catalog?.HandlerIds
            }));
            return result.IsValid ? 0 : 1;
        }

        private static int RunGate(string directory, OfficialCatalogGateMode mode, string workbook)
        {
            var result = OfficialCatalogGate.Validate(directory, mode);
            string excelMessage = null;
            bool excelOk = true;
            if (result.IsSuccess && !result.OfficialCatalogAbsent)
            {
                excelOk = VerifyExcelMatch(directory, workbook, out excelMessage);
                if (!excelOk)
                {
                    result = OfficialCatalogGateResult.Failed(
                        excelMessage ?? "공식 Excel/JSON 일치 검증 실패",
                        new[]
                        {
                            new DataValidationError("", "", "workbook", SchemaErrorKind.RuleInvariantViolation,
                                workbook ?? "<missing>", excelMessage ?? "Excel/JSON mismatch")
                        },
                        result.Warnings);
                }
            }
            else if (result.IsSuccess && result.OfficialCatalogAbsent && mode == OfficialCatalogGateMode.OfficialRequired)
            {
                // Validate already fails for required+absent; keep message.
            }

            Console.WriteLine(JsonSerializer.Serialize(new
            {
                success = result.IsSuccess,
                absent = result.OfficialCatalogAbsent,
                mode = mode.ToString(),
                message = result.Message,
                excel = excelMessage,
                errors = Describe(result.Errors),
                warnings = Describe(result.Warnings),
                tables = result.Catalog?.Schema.TableCounts.OrderBy(kv => kv.Key, StringComparer.Ordinal).ToDictionary(kv => kv.Key, kv => kv.Value)
            }));
            return result.IsSuccess ? 0 : 1;
        }

        private static bool VerifyExcelMatch(string catalogDirectory, string workbook, out string message)
        {
            message = null;
            if (string.IsNullOrWhiteSpace(workbook))
            {
                message = "공식 Excel 경로가 없습니다 (DARKLEGION_OFFICIAL_CATALOG_XLSX 또는 --workbook). 일치 검증을 생략하지 않습니다.";
                return false;
            }
            if (!File.Exists(workbook))
            {
                message = $"공식 Excel 원본이 없습니다: {workbook}";
                return false;
            }

            string repoRoot = FindRepoRoot();
            string checker = Path.Combine(repoRoot, "tools", "official_catalog_excel_check.py");
            if (!File.Exists(checker))
            {
                message = $"공식 Excel 검증 도구가 없습니다: {checker}";
                return false;
            }

            string python = FindPython();
            var psi = new ProcessStartInfo
            {
                FileName = python,
                ArgumentList = { checker, "--input", workbook, "--out", catalogDirectory },
                WorkingDirectory = repoRoot,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            };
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
                    try { proc.Kill(entireProcessTree: true); } catch { /* ignore */ }
                    message = "공식 Excel/JSON 일치 검증 타임아웃";
                    return false;
                }
                if (proc.ExitCode != 0)
                {
                    message = (stderr + "\n" + stdout).Trim();
                    if (string.IsNullOrEmpty(message)) message = $"공식 Excel/JSON 일치 검증 실패 (exit={proc.ExitCode})";
                    return false;
                }
                message = "official Excel/JSON match OK";
                return true;
            }
            catch (Exception ex)
            {
                message = $"공식 Excel 검증 도구 실행 실패: {ex.Message}";
                return false;
            }
        }

        private static string FindRepoRoot()
        {
            string env = Environment.GetEnvironmentVariable("DARKLEGION_REPO_ROOT");
            if (!string.IsNullOrWhiteSpace(env) && Directory.Exists(env)) return Path.GetFullPath(env);
            // tools/dotnet/DarkLegion.CatalogCheck -> repo root
            string baseDir = AppContext.BaseDirectory;
            var dir = new DirectoryInfo(baseDir);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "tools", "export_game_data.py")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            return Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", ".."));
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

        private static IEnumerable<object> Describe(IEnumerable<DataValidationError> errors) =>
            (errors ?? Array.Empty<DataValidationError>()).Select(error => new
            {
                error.Table,
                error.RecordId,
                error.Field,
                Kind = error.ErrorKind.ToString(),
                error.ActualOrTargetValue,
                error.Reason
            }).ToList();
    }
}
