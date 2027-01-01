using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    /// <summary>
    /// 맵 구성 성립 검사의 입력. 공식 값은 검증을 마친 공식 카탈로그에서만 읽고 따로 적어 두지 않는다.
    /// 후보는 공식 MapSlotTemplate.json과 같은 형식이다. 공식 검증기는 45칸 정확값만 받으므로 후보는 여기서 형식을 확인한다.
    /// </summary>
    public static class MapCompositionInput
    {
        private static readonly string[] Fields = { "id", "displayName", "kind", "floor", "position", "encounterId" };

        public static IReadOnlyList<MapCompositionSlot> SlotsOf(OfficialProductCatalog catalog) =>
            catalog.MapSlots.Select(s => new MapCompositionSlot(s.Floor, s.Position, s.Kind, s.EncounterId)).ToArray();

        public static IReadOnlyDictionary<string, MapEncounterInfo> EncountersOf(OfficialProductCatalog catalog) =>
            catalog.Combat.Encounters.ToDictionary(e => e.Id, e => new MapEncounterInfo(e.Floor, SlotKindOf(e.Kind)), StringComparer.Ordinal);

        /// <summary>현행 승인 구성은 공식 카탈로그다. FV-24가 구성을 바꿔 승인하면 카탈로그와 함께 바뀐다.</summary>
        public static IReadOnlyDictionary<int, int> ApprovedShopsOf(OfficialProductCatalog catalog) =>
            catalog.MapSlots.GroupBy(s => s.Floor).ToDictionary(g => g.Key, g => g.Count(s => s.Kind == MapCompositionCheck.Shop));

        private static string SlotKindOf(OfficialEncounterKind kind) => kind switch
        {
            OfficialEncounterKind.Normal => MapCompositionCheck.Battle,
            OfficialEncounterKind.Elite => MapCompositionCheck.Elite,
            OfficialEncounterKind.Boss => MapCompositionCheck.Boss,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "알 수 없는 인카운터 종류입니다.")
        };

        /// <summary>후보 JSON을 읽는다. 문제는 모두 issues에 적는다. issues가 비어 있지 않으면 결과를 판정에 쓰지 않는다.</summary>
        public static IReadOnlyList<MapCompositionSlot> Parse(string json, List<string> issues)
        {
            DataSheet sheet;
            try { sheet = DataSheet.FromJson(SchemaTableNames.MapSlotTemplate, json); }
            catch (FormatException ex)
            {
                issues.Add(ex.Message);
                return Array.Empty<MapCompositionSlot>();
            }
            var slots = new List<MapCompositionSlot>();
            for (int i = 0; i < sheet.Rows.Count; i++)
            {
                var row = sheet.Rows[i];
                int known = issues.Count;
                string id = Text(row, "id"), where = (i + 1) + "번째 행(" + (id ?? "F" + Shown(row, "floor") + "-P" + Shown(row, "position")) + ")";
                int floor = Integer(row, "floor", where, issues), position = Integer(row, "position", where, issues);
                if (Text(row, "kind") == null) issues.Add(where + ": kind는 문자열이어야 합니다.");
                if (row.ContainsColumn("encounterId") && Text(row, "encounterId") == null) issues.Add(where + ": encounterId는 문자열이어야 합니다.");
                foreach (string column in row.Columns.Where(c => !Fields.Contains(c))) issues.Add(where + ": 승인 열 밖 필드 '" + column + "'입니다 (RD-18 §6.16).");
                if (issues.Count == known && id != "NODE.F" + floor + ".P" + position) issues.Add(where + ": id는 NODE.F" + floor + ".P" + position + "여야 합니다 (RD-18 §9).");
                if (issues.Count == known) slots.Add(new MapCompositionSlot(floor, position, Text(row, "kind"), Text(row, "encounterId")));
            }
            return slots;
        }

        private static string Text(DataRow row, string column) => row.TryGetRaw(column, out object value) ? value as string : null;

        private static string Shown(DataRow row, string column) => row.TryGetRaw(column, out object value) ? value?.ToString() : "?";

        private static int Integer(DataRow row, string column, string where, List<string> issues)
        {
            if (row.TryGetRaw(column, out object value) && value is double d && d == Math.Floor(d) && Math.Abs(d) <= int.MaxValue) return (int)d;
            issues.Add(where + ": " + column + "은 정수여야 합니다.");
            return 0;
        }
    }
}
