using System;
using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>확정 맵의 한 칸. 층 표시 번호와 층 안 순번(1~9), 확정 유형만 가진다.</summary>
    public sealed class RunMapNode
    {
        /// <summary>노드 ID. 화면과 진행 코드는 문자열을 만들지 않고 이 값을 쓴다 (DC-RUN-07).</summary>
        public string Id { get; }
        /// <summary>다음 노드 ID. 단일 경로에서는 하나이고 마지막 노드는 비어 있다.</summary>
        public IReadOnlyList<string> NextIds { get; }
        public int Floor { get; }
        public int Position { get; }
        public NodeKind Kind { get; }

        internal RunMapNode(int floor, int position, NodeKind kind)
        {
            Id = RunState.NodeId(floor, position);
            NextIds = position < RunMap.NodesPerFloor ? Array.AsReadOnly(new[] { RunState.NodeId(floor, position + 1) })
                : floor < RunMapLayout.FloorCount ? Array.AsReadOnly(new[] { RunState.NodeId(floor + 1, 1) })
                : Array.AsReadOnly(Array.Empty<string>());
            Floor = floor;
            Position = position;
            Kind = kind;
        }
    }

    /// <summary>
    /// 초기 개발·기본 밸런스 검증용 5층 45노드 단일 경로 맵 (`RD-11` §2·§3, RP-06 F114, U11-1~4 A).
    /// 층마다 1·2·7 일반, 5 정예, 8 보스 직전 휴식, 9 보스를 고정하고, 2~5층은 6 상점(D-34)을 휴식 추첨 전에 예약한다.
    /// 중간 휴식은 1층 3·4·6, 2~5층 3·4 중 한 칸이며 나머지 후보 칸은 이벤트다. 전체 허용 배치는 3×2⁴=48개다.
    /// 생성된 맵은 변경할 수 없고, 조회는 난수를 소비하지 않는다.
    /// 노드 실행·완료·층 이동 연결은 IMP-029B, 노드 콘텐츠는 각 후속 작업 책임이다.
    /// </summary>
    public sealed class RunMapLayout
    {
        public const int FloorCount = 5;
        /// <summary>맵 생성 규칙 버전. 같은 RunSeed와 이 버전이면 같은 배치를 재현한다 (M02).</summary>
        public const int RuleVersion = 1;

        private static readonly int[] FirstFloorMidRestCandidates = { 3, 4, 6 };
        private static readonly int[] OtherFloorMidRestCandidates = { 3, 4 };

        private readonly int[] _midRests;

        public IReadOnlyList<RunMapNode> Nodes { get; }

        private RunMapLayout(int[] midRests)
        {
            _midRests = midRests;
            var nodes = new List<RunMapNode>(FloorCount * RunMap.NodesPerFloor);
            for (int floor = 1; floor <= FloorCount; floor++)
                for (int position = 1; position <= RunMap.NodesPerFloor; position++)
                    nodes.Add(new RunMapNode(floor, position, KindFor(floor, position, midRests[floor - 1])));
            Nodes = nodes.AsReadOnly();
        }

        /// <summary>층별 중간 휴식 후보 위치 (순번 오름차순).</summary>
        public static IReadOnlyList<int> MidRestCandidates(int floor)
        {
            RequireFloor(floor);
            return Array.AsReadOnly(floor == 1 ? FirstFloorMidRestCandidates : OtherFloorMidRestCandidates);
        }

        /// <summary>층별 맵 용도 난수 키: Map 용도·층 생성 키·맵 규칙 버전 (M02). 노드 전투·보상 스트림과 공유하지 않는다.</summary>
        public static RngStreamKey StreamKey(int floor)
        {
            RequireFloor(floor);
            return new RngStreamKey(RngStreamKind.Map, floor, 0, RuleVersion);
        }

        public NodeKind KindAt(int floor, int position) => NodeAt(floor, position).Kind;

        public RunMapNode NodeAt(int floor, int position)
        {
            RequireFloor(floor);
            if (position < 1 || position > RunMap.NodesPerFloor)
                throw new ArgumentOutOfRangeException(nameof(position), position, "position is 1~9");
            return Nodes[(floor - 1) * RunMap.NodesPerFloor + position - 1];
        }

        public int MidRestPosition(int floor)
        {
            RequireFloor(floor);
            return _midRests[floor - 1];
        }

        /// <summary>층별 중간 휴식 위치로 맵을 만든다. 허용 배치가 아니면 거부한다.</summary>
        public static RunMapLayout FromMidRestPositions(IReadOnlyList<int> midRests)
        {
            if (midRests == null || midRests.Count != FloorCount)
                throw new ArgumentException("mid rest positions must cover floors 1~5", nameof(midRests));
            for (int floor = 1; floor <= FloorCount; floor++)
                if (!MidRestCandidates(floor).Contains(midRests[floor - 1]))
                    throw new ArgumentException($"floor {floor} mid rest {midRests[floor - 1]} is not allowed", nameof(midRests));
            return new RunMapLayout(midRests.ToArray());
        }

        /// <summary>허용 배치 48종을 안정된 순서(1층부터 휴식 위치 오름차순)로 열거한다.</summary>
        public static IReadOnlyList<RunMapLayout> EnumerateAllowed()
        {
            IEnumerable<int[]> combos = new[] { new int[0] };
            for (int floor = 1; floor <= FloorCount; floor++)
            {
                var candidates = MidRestCandidates(floor);
                combos = combos.SelectMany(prefix => candidates.Select(c => prefix.Concat(new[] { c }).ToArray())).ToArray();
            }
            return combos.Select(FromMidRestPositions).ToList().AsReadOnly();
        }

        /// <summary>
        /// 런의 맵 용도 스트림으로 맵을 만든다. 층 1→5 순서로, 층마다 휴식 후보 목록에서 균등 범위 추첨을 한 번 한다 (`RD-11` §2.2).
        /// </summary>
        internal static RunMapLayout Generate(RngStreams streams)
        {
            if (streams == null) throw new ArgumentNullException(nameof(streams));
            var midRests = new int[FloorCount];
            for (int floor = 1; floor <= FloorCount; floor++)
            {
                var candidates = MidRestCandidates(floor);
                midRests[floor - 1] = candidates[streams.Get(StreamKey(floor)).Next(0, candidates.Count)];
            }
            return FromMidRestPositions(midRests);
        }

        private static NodeKind KindFor(int floor, int position, int midRest)
        {
            switch (position)
            {
                case 1:
                case 2:
                case 7: return NodeKind.Battle;
                case 5: return NodeKind.Elite;
                case 8: return NodeKind.Rest;
                case 9: return NodeKind.Boss;
                case 6 when floor >= 2: return NodeKind.Shop;
                default: return position == midRest ? NodeKind.Rest : NodeKind.Event;
            }
        }

        private static void RequireFloor(int floor)
        {
            if (floor < 1 || floor > FloorCount) throw new ArgumentOutOfRangeException(nameof(floor), floor, "floor is 1~5");
        }
    }
}
