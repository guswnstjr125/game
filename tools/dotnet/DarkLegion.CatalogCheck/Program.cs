using System;
using System.Collections.Generic;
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
            {
                string dir = args.Length >= 2 ? args[1] : ".";
                string modeRaw = args.Length >= 3 ? args[2] : "development";
                var mode = modeRaw.Equals("required", StringComparison.OrdinalIgnoreCase)
                    || modeRaw.Equals("official", StringComparison.OrdinalIgnoreCase)
                    || modeRaw == "1"
                    ? OfficialCatalogGateMode.OfficialRequired
                    : OfficialCatalogGateMode.Development;
                return RunGate(dir, mode);
            }
            if (args.Length == 2 && args[0] == "--dir") return LoadDirectory(args[1]);
            if (args.Length != 0)
            {
                Console.Error.WriteLine("usage: CatalogCheck                 (stdin: {table: json} 검증, IMP-036)");
                Console.Error.WriteLine("       CatalogCheck --dir DIR       (IMP-037A 출력 디렉터리 Core 로딩, IMP-037B)");
                Console.Error.WriteLine("       CatalogCheck --gate DIR [development|required]  (IMP-037C 빌드 게이트)");
                return 2;
            }

            var documents = JsonSerializer.Deserialize<Dictionary<string, string>>(Console.In.ReadToEnd());
            var result = GameDataLoader.LoadValidatedSchema(documents);
            // IMP-036 exporter 계약: stdout은 오류 배열. 경고는 stderr에 요약만 남긴다.
            if (result.Warnings != null && result.Warnings.Count > 0)
            {
                Console.Error.WriteLine($"schema warnings: {result.Warnings.Count}");
            }
            Console.WriteLine(JsonSerializer.Serialize(Describe(result.Errors)));
            return result.IsValid ? 0 : 1;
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

        private static int RunGate(string directory, OfficialCatalogGateMode mode)
        {
            var result = OfficialCatalogGate.Validate(directory, mode);
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                success = result.IsSuccess,
                absent = result.OfficialCatalogAbsent,
                mode = mode.ToString(),
                message = result.Message,
                errors = Describe(result.Errors),
                warnings = Describe(result.Warnings),
                tables = result.Catalog?.Schema.TableCounts.OrderBy(kv => kv.Key, StringComparer.Ordinal).ToDictionary(kv => kv.Key, kv => kv.Value)
            }));
            return result.IsSuccess ? 0 : 1;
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
