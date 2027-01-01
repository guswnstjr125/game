using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    /// <summary>런 지도의 칸 하나.</summary>
    public readonly struct OfficialRunSlot
    {
        public int Floor { get; }
        public int Position { get; }
        public NodeKind Kind { get; }
        public string Id => OfficialRunSlotContract.IdOf(Floor, Position);

        public OfficialRunSlot(int floor, int position, NodeKind kind)
        {
            Floor = floor;
            Position = position;
            Kind = kind;
        }
    }

    /// <summary>
    /// 45칸 공식 슬롯 계약 (RD-18 §6.16 D-01, IMP-062 FIX-03). 칸 수가 아니라 층·위치·종류·순서·전투를 하나씩 대조한다.
    /// 공식 자료와 실제 지도가 함께 잘못돼도 드러나도록, 자료는 이 파일에 적은 층 구성과 먼저 대조한다.
    /// </summary>
    public static class OfficialRunSlotContract
    {
        public const string RestOrEvent = "RestOrEvent";
        private static readonly string[] FirstFloor = { "Battle", "Battle", RestOrEvent, RestOrEvent, "Elite", RestOrEvent, "Battle", "Rest", "Boss" };
        private static readonly string[] OtherFloors = { "Battle", "Battle", RestOrEvent, RestOrEvent, "Elite", "Shop", "Battle", "Rest", "Boss" };

        internal static string IdOf(int floor, int position) => "F" + floor + "-N" + position;

        private static string KindAt(int floor, int position) => (floor == 1 ? FirstFloor : OtherFloors)[position - 1];

        private static string EncounterAt(int floor, int position)
        {
            switch (position)
            {
                case 1: return "ENC.F" + floor + ".N1";
                case 2: return "ENC.F" + floor + ".N2";
                case 5: return "ENC.F" + floor + ".E1";
                case 7: return "ENC.F" + floor + ".N3";
                case 9: return "ENC.F" + floor + ".B1";
                default: return string.Empty;
            }
        }

        private static IEnumerable<(int Floor, int Position)> AllPositions() =>
            from f in Enumerable.Range(1, RunMapLayout.FloorCount) from p in Enumerable.Range(1, RunMap.NodesPerFloor) select (f, p);

        /// <summary>공식 자료의 45칸 정의가 계약과 같은지.</summary>
        public static IReadOnlyList<string> CheckTemplate(IEnumerable<OfficialMapSlotDef> slots)
        {
            var issues = new List<string>();
            var byPlace = Index(slots, s => (s.Floor, s.Position), "자료", issues);
            foreach (var at in AllPositions())
            {
                if (!byPlace.TryGetValue(at, out var s)) { issues.Add("자료 " + IdOf(at.Floor, at.Position) + ": 칸 없음"); continue; }
                string kind = KindAt(at.Floor, at.Position), encounter = EncounterAt(at.Floor, at.Position);
                if (!string.Equals(s.Kind, kind, StringComparison.Ordinal)) issues.Add("자료 " + IdOf(at.Floor, at.Position) + ": " + s.Kind + " (계약 " + kind + ")");
                if (!string.Equals(s.EncounterId ?? string.Empty, encounter, StringComparison.Ordinal)) issues.Add("자료 " + IdOf(at.Floor, at.Position) + ": 전투 " + s.EncounterId + " (계약 " + encounter + ")");
            }
            return issues;
        }

        /// <summary>실제로 만든 지도가 자료의 칸과 하나씩 맞는지. 휴식 또는 이벤트 칸은 층마다 정확히 하나가 휴식이고 나머지는 이벤트다.</summary>
        public static IReadOnlyList<string> CheckMap(IEnumerable<OfficialMapSlotDef> template, IEnumerable<OfficialRunSlot> map)
        {
            var issues = new List<string>(CheckTemplate(template));
            var nodes = Index(map, n => (n.Floor, n.Position), "지도", issues);
            foreach (var at in AllPositions())
            {
                if (!nodes.TryGetValue(at, out var n)) { issues.Add("지도 " + IdOf(at.Floor, at.Position) + ": 칸 없음"); continue; }
                string kind = KindAt(at.Floor, at.Position);
                bool ok = kind == RestOrEvent ? n.Kind == NodeKind.Rest || n.Kind == NodeKind.Event : string.Equals(n.Kind.ToString(), kind, StringComparison.Ordinal);
                if (!ok) issues.Add("지도 " + n.Id + ": " + n.Kind + " (계약 " + kind + ")");
            }
            for (int floor = 1; floor <= RunMapLayout.FloorCount; floor++)
            {
                int midRests = Enumerable.Range(1, RunMap.NodesPerFloor).Count(p => KindAt(floor, p) == RestOrEvent && nodes.TryGetValue((floor, p), out var n) && n.Kind == NodeKind.Rest);
                if (midRests != 1) issues.Add("지도 " + floor + "층: 중간 휴식 " + midRests + "칸 (계약 1칸)");
            }
            return issues;
        }

        /// <summary>실제로 마친 칸이 1층 1번부터 빠짐·중복 없이 순서대로인지. 완주한 런은 45칸 전부여야 한다.</summary>
        public static IReadOnlyList<string> CheckVisits(IReadOnlyList<string> visitedNodeIds, bool completedRun)
        {
            var issues = new List<string>();
            var order = AllPositions().Select(p => IdOf(p.Floor, p.Position)).ToArray();
            for (int i = 0; i < visitedNodeIds.Count; i++)
            {
                string expected = i < order.Length ? order[i] : "없음";
                if (!string.Equals(visitedNodeIds[i], expected, StringComparison.Ordinal)) { issues.Add("완료 순서 " + (i + 1) + "번째: " + visitedNodeIds[i] + " (계약 " + expected + ")"); break; }
            }
            if (completedRun && visitedNodeIds.Count != order.Length) issues.Add("완주한 런의 완료 칸 " + visitedNodeIds.Count + " (계약 " + order.Length + ")");
            return issues;
        }

        /// <summary>마친 전투 칸에서 자료가 정한 전투를 정확히 한 번 치렀는지. 이벤트 칸의 특수 전투는 대상이 아니다.</summary>
        public static IReadOnlyList<string> CheckBattles(IEnumerable<string> visitedNodeIds, IEnumerable<(string NodeId, string EncounterId)> battles)
        {
            var issues = new List<string>();
            var visited = new HashSet<string>(visitedNodeIds, StringComparer.Ordinal);
            var fought = battles.ToLookup(b => b.NodeId, b => b.EncounterId, StringComparer.Ordinal);
            foreach (var at in AllPositions())
            {
                string id = IdOf(at.Floor, at.Position), encounter = EncounterAt(at.Floor, at.Position);
                if (encounter.Length == 0 || !visited.Contains(id)) continue;
                if (!fought[id].SequenceEqual(new[] { encounter })) issues.Add(id + ": 전투 [" + string.Join(",", fought[id]) + "] (계약 " + encounter + ")");
            }
            return issues;
        }

        private static Dictionary<(int, int), T> Index<T>(IEnumerable<T> items, Func<T, (int, int)> key, string where, List<string> issues)
        {
            var map = new Dictionary<(int, int), T>();
            foreach (var item in items)
            {
                var k = key(item);
                if (k.Item1 < 1 || k.Item1 > RunMapLayout.FloorCount || k.Item2 < 1 || k.Item2 > RunMap.NodesPerFloor) issues.Add(where + " " + IdOf(k.Item1, k.Item2) + ": 계약에 없는 칸");
                else if (!map.TryAdd(k, item)) issues.Add(where + " " + IdOf(k.Item1, k.Item2) + ": 중복");
            }
            return map;
        }
    }
}
