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
        private static int Main()
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            var documents = JsonSerializer.Deserialize<Dictionary<string, string>>(Console.In.ReadToEnd());
            var result = GameDataLoader.LoadValidatedSchema(documents);
            Console.WriteLine(JsonSerializer.Serialize(result.Errors.Select(error => new
            {
                error.Table,
                error.RecordId,
                error.Field,
                Kind = error.ErrorKind.ToString(),
                error.ActualOrTargetValue,
                error.Reason
            })));
            return result.IsValid ? 0 : 1;
        }
    }
}
