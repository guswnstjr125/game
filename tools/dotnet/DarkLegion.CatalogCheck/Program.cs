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
            if (args.Length == 2 && args[0] == "--dir") return LoadDirectory(args[1]);
            if (args.Length != 0)
            {
                Console.Error.WriteLine("usage: CatalogCheck            (stdin: {table: json} 검증, IMP-036)");
                Console.Error.WriteLine("       CatalogCheck --dir DIR  (IMP-037A 출력 디렉터리 Core 로딩, IMP-037B)");
                return 2;
            }

            var documents = JsonSerializer.Deserialize<Dictionary<string, string>>(Console.In.ReadToEnd());
            var result = GameDataLoader.LoadValidatedSchema(documents);
            Console.WriteLine(JsonSerializer.Serialize(Describe(result.Errors)));
            return result.IsValid ? 0 : 1;
        }

        /// <summary>OfficialCatalogLoader로 디렉터리를 읽고 오류·테이블 수·효과 연결 요약을 JSON으로 쓴다.</summary>
        private static int LoadDirectory(string directory)
        {
            var result = OfficialCatalogLoader.LoadDirectory(directory);
            var catalog = result.Catalog;
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                errors = Describe(result.Errors),
                tables = catalog?.Schema.TableCounts.OrderBy(kv => kv.Key, StringComparer.Ordinal).ToDictionary(kv => kv.Key, kv => kv.Value),
                effectLinks = catalog?.EffectLinks.Count,
                handlerIds = catalog?.HandlerIds
            }));
            return result.IsValid ? 0 : 1;
        }

        private static IEnumerable<object> Describe(IEnumerable<DataValidationError> errors) => errors.Select(error => new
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
