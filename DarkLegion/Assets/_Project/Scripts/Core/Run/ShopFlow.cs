using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>레거시 상점 가격·소비·저주 제거 데이터 카탈로그 (`#403` 로더 보존, 실행 기능은 LG-04 제거).</summary>
    public sealed class ShopCatalog
    {
        internal readonly Dictionary<string, int> Prices = new Dictionary<string, int>();
        internal readonly Dictionary<string, (string effect, int value)> Consumables =
            new Dictionary<string, (string effect, int value)>();
        internal readonly Dictionary<string, int> CurseRemovalPrices = new Dictionary<string, int>();
        internal readonly HashSet<string> Relics = new HashSet<string>();

        internal void Load(GameData data, List<string> errors)
        {
            foreach (var row in data.Rows("Shop_Prices"))
            {
                string id = row.Str("Item_ID");
                int price = row.Int("Price", -1);
                if (id.Length == 0 || price < 0 || !Prices.TryAdd(id, price))
                    errors.Add($"Shop_Prices: invalid or duplicate price {id}");
            }
            foreach (var row in data.Rows("Consumables"))
            {
                string id = row.Str("CON_ID");
                string effect = row.Str("Effect");
                int value = row.Int("Value");
                if (id.Length == 0 || row.Str("UseTiming") != "Map"
                    || (effect != "HealPlayer" && effect != "RemoveCurseCard")
                    || (effect == "HealPlayer" ? value <= 0 : value != 1)
                    || !Prices.TryGetValue("SHOP_CONSUMABLE", out int price) || price != row.Int("Price", -1)
                    || !Consumables.TryAdd(id, (effect, value)))
                    errors.Add($"Consumables: invalid or duplicate item {id}");
            }
            foreach (var row in data.Rows("Curse_Cards").Where(r => r.Bool("Removable")))
            {
                string cost = row.Str("Remove_Cost");
                if (cost.EndsWith("G", StringComparison.Ordinal)) cost = cost.Substring(0, cost.Length - 1);
                string id = row.Str("Curse_ID");
                if (!int.TryParse(cost, NumberStyles.None, CultureInfo.InvariantCulture, out int price)
                    || !CurseRemovalPrices.TryAdd(id, price))
                    errors.Add($"Curse_Cards: invalid or duplicate removal price {id}");
            }
            foreach (var row in data.Rows("Relics_MVP")) Relics.Add(row.Str("Relic_ID"));
        }
    }
}
