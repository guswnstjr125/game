using System.Collections.Generic;

namespace DarkLegion.Core
{
    /// <summary>층별 이벤트 가중치 (`06` Event_FloorPool, 가중치 0은 없음). 공식 OfficialEventFlow·GameDataLoader가 사용한다.</summary>
    public sealed class EventPool
    {
        private readonly Dictionary<int, List<(string id, double weight)>> _floors = new Dictionary<int, List<(string, double)>>();

        public void Add(int floor, string eventId, double weight)
        {
            if (!_floors.TryGetValue(floor, out var l)) _floors[floor] = l = new List<(string, double)>();
            l.Add((eventId, weight));
        }

        public IReadOnlyList<(string id, double weight)> Floor(int floor) => _floors.TryGetValue(floor, out var l) ? l : (IReadOnlyList<(string, double)>)new List<(string, double)>();
    }
}
