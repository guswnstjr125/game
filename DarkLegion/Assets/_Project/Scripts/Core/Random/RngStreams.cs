using System;
using System.Collections.Generic;

namespace DarkLegion.Core
{
    /// <summary>
    /// 공식 설계 기준의 용도별 난수 스트림 구분 (`RD-01` §7.2, `RD-18` §7~8, `RD-19` §4·§6).
    /// 서로 다른 용도의 난수 소비가 다른 용도의 결과에 영향을 주지 않도록 스트림을 분리한다.
    /// </summary>
    public enum RngStreamKind
    {
        /// <summary>전투 판정 난수 (`RD-01` `RD01-D01`, 전투당 1개).</summary>
        Battle = 0,
        /// <summary>전투 보상 난수 (`RD-01` `RD01-D04`, 전투 난수와 분리).</summary>
        Reward = 1,
        /// <summary>런 맵 및 노드 구성 난수 (`RD-11`, `RD-19` §5).</summary>
        Map = 2,
        /// <summary>이벤트 추첨 및 선택 결과 난수 (`RD-12`, `RD-18` §8, `RD-19` §6).</summary>
        Event = 3,
        /// <summary>상점 후보 및 갱신 난수 (`RD-12`, `RD-19` §6).</summary>
        Shop = 4,
        /// <summary>노드 버프 후보 및 기간(70/25/5) 추첨 난수 (`RD-18` §7~8, `RD-19` §8).</summary>
        NodeBuff = 5
    }

    /// <summary>용도별 난수 스트림을 식별하는 결정적 키.</summary>
    public readonly struct RngStreamKey : IEquatable<RngStreamKey>, IComparable<RngStreamKey>
    {
        public RngStreamKind Kind { get; }
        public int Floor { get; }
        public int StageIndex { get; }
        public int Salt { get; }

        public RngStreamKey(RngStreamKind kind, int floor = 0, int stageIndex = 0, int salt = 0)
        {
            if (!Enum.IsDefined(typeof(RngStreamKind), kind))
            {
                throw new ArgumentOutOfRangeException(nameof(kind), kind, "unknown RNG stream kind");
            }
            if (floor < 0) throw new ArgumentOutOfRangeException(nameof(floor), "floor must be non-negative");
            if (stageIndex < 0) throw new ArgumentOutOfRangeException(nameof(stageIndex), "stageIndex must be non-negative");
            if (salt < 0) throw new ArgumentOutOfRangeException(nameof(salt), "salt must be non-negative");

            Kind = kind;
            Floor = floor;
            StageIndex = stageIndex;
            Salt = salt;
        }

        public static RngStreamKey ForBattle(int floor, int stageIndex) => new RngStreamKey(RngStreamKind.Battle, floor, stageIndex);
        public static RngStreamKey ForReward(int floor, int stageIndex) => new RngStreamKey(RngStreamKind.Reward, floor, stageIndex);
        public static RngStreamKey ForMap(int floor = 0) => new RngStreamKey(RngStreamKind.Map, floor, 0);
        public static RngStreamKey ForEvent(int floor, int stageIndex, int salt = 0) => new RngStreamKey(RngStreamKind.Event, floor, stageIndex, salt);
        public static RngStreamKey ForShop(int floor, int stageIndex, int refreshCount = 0) => new RngStreamKey(RngStreamKind.Shop, floor, stageIndex, refreshCount);
        public static RngStreamKey ForNodeBuff(int floor, int stageIndex, int salt = 0) => new RngStreamKey(RngStreamKind.NodeBuff, floor, stageIndex, salt);

        public bool Equals(RngStreamKey other)
        {
            return Kind == other.Kind
                && Floor == other.Floor
                && StageIndex == other.StageIndex
                && Salt == other.Salt;
        }

        public override bool Equals(object obj) => obj is RngStreamKey other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = (int)Kind;
                hash = (hash * 397) ^ Floor;
                hash = (hash * 397) ^ StageIndex;
                hash = (hash * 397) ^ Salt;
                return hash;
            }
        }

        public int CompareTo(RngStreamKey other)
        {
            int c = Kind.CompareTo(other.Kind);
            if (c != 0) return c;
            c = Floor.CompareTo(other.Floor);
            if (c != 0) return c;
            c = StageIndex.CompareTo(other.StageIndex);
            if (c != 0) return c;
            return Salt.CompareTo(other.Salt);
        }

        public static bool operator ==(RngStreamKey left, RngStreamKey right) => left.Equals(right);
        public static bool operator !=(RngStreamKey left, RngStreamKey right) => !left.Equals(right);

        public override string ToString() => $"{Kind}(F{Floor}:S{StageIndex}:#{Salt})";
    }

    /// <summary>
    /// 런 시드 기준으로 용도별 결정적 난수 스트림을 분리 관리한다 (`RD-01` §7, `RD-19` §6 `SAVE-P1`).
    /// 조회 메서드(<see cref="SeedFor"/>, <see cref="HasStream"/>, <see cref="ConsumedCountOf"/>,
    /// <see cref="TotalConsumedCount"/>, <see cref="TryCaptureState"/>, <see cref="CaptureActiveStates"/>)는
    /// 난수를 소비하지 않으며 미사용 스트림을 생성하지 않는다.
    /// </summary>
    public sealed class RngStreams
    {
        private readonly Dictionary<RngStreamKey, BattleRandom> _streams = new Dictionary<RngStreamKey, BattleRandom>();

        public long RunSeed { get; }

        public RngStreams(long runSeed)
        {
            RunSeed = runSeed;
        }

        /// <summary>스트림 키의 파생 시드를 조회한다. 상태를 변경하거나 난수를 소비하지 않는다.</summary>
        public int SeedFor(RngStreamKey key) => Seeds.StreamSeed(RunSeed, key);

        /// <summary>용도별 스트림을 반환한다. 처음 접근할 때만 결정적 시드로 생성하며 다른 스트림에 영향을 주지 않는다.</summary>
        public BattleRandom Get(RngStreamKey key)
        {
            if (!_streams.TryGetValue(key, out var random))
            {
                random = new BattleRandom(SeedFor(key));
                _streams[key] = random;
            }
            return random;
        }

        /// <summary>용도·위치 기준으로 스트림을 반환한다.</summary>
        public BattleRandom Get(RngStreamKind kind, int floor = 0, int stageIndex = 0, int salt = 0)
        {
            return Get(new RngStreamKey(kind, floor, stageIndex, salt));
        }

        /// <summary>관리 목록을 변경하지 않고 해당 키의 새 독립 난수 인스턴스를 생성한다.</summary>
        public BattleRandom CreateDetached(RngStreamKey key) => new BattleRandom(SeedFor(key));

        /// <summary>해당 스트림이 이미 생성되었는지 난수 소비 없이 확인한다.</summary>
        public bool HasStream(RngStreamKey key) => _streams.ContainsKey(key);

        /// <summary>해당 스트림의 난수 소비 횟수를 조회한다. 미생성 스트림은 0이며 생성·소비를 일으키지 않는다.</summary>
        public long ConsumedCountOf(RngStreamKey key)
        {
            return _streams.TryGetValue(key, out var random) ? random.ConsumedCount : 0L;
        }

        /// <summary>활성 스트림 전체의 난수 소비 합계를 조회한다. 난수를 소비하지 않는다.</summary>
        public long TotalConsumedCount
        {
            get
            {
                long total = 0;
                foreach (var random in _streams.Values)
                {
                    total += random.ConsumedCount;
                }
                return total;
            }
        }

        /// <summary>활성 스트림 상태를 난수 소비 없이 읽는다.</summary>
        public bool TryCaptureState(RngStreamKey key, out RngStreamState state)
        {
            if (_streams.TryGetValue(key, out var random))
            {
                state = random.CaptureState();
                return true;
            }
            state = default;
            return false;
        }

        /// <summary>
        /// 활성 스트림 상태를 결정적 키 정렬 순서(`RD01-D05`)로 스냅숏한다.
        /// 조회 자체는 난수를 소비하지 않는다.
        /// </summary>
        public IReadOnlyList<KeyValuePair<RngStreamKey, RngStreamState>> CaptureActiveStates()
        {
            var keys = new List<RngStreamKey>(_streams.Keys);
            keys.Sort();
            var result = new List<KeyValuePair<RngStreamKey, RngStreamState>>(keys.Count);
            foreach (var key in keys)
            {
                result.Add(new KeyValuePair<RngStreamKey, RngStreamState>(key, _streams[key].CaptureState()));
            }
            return result;
        }

        /// <summary>
        /// 저장·복원 계약(`RD-19` `SAVE-P1`)과 호환되도록 검증된 스트림 상태를 주입한다.
        /// 복원 시 난수를 소비하지 않으며, 시드 불일치나 손상된 상태는 거부한다.
        /// </summary>
        public void RestoreStream(RngStreamKey key, RngStreamState state)
        {
            if (!state.IsValid)
            {
                throw new ArgumentException("invalid RNG stream state", nameof(state));
            }
            int expectedSeed = SeedFor(key);
            if (state.Seed != expectedSeed)
            {
                throw new ArgumentException(
                    $"RNG stream seed mismatch for {key}: expected {expectedSeed}, got {state.Seed}",
                    nameof(state));
            }
            _streams[key] = BattleRandom.FromState(state);
        }

        /// <summary>지정 스트림을 초기화해 다음 요청 시 초기 파생 시드부터 다시 시작하게 한다.</summary>
        public bool ResetStream(RngStreamKey key) => _streams.Remove(key);

        /// <summary>
        /// 생성된 스트림 전체를 RunSeed와 함께 결정적 키 순서로 스냅숏한다 (IMP-078, `RD-19` SAVE-P1).
        /// 난수를 소비하지 않고 미사용 스트림을 만들지 않는다.
        /// </summary>
        public RngStateSnapshot CaptureSnapshot()
        {
            if (!RngStateSnapshot.TryCreate(RunSeed, CaptureActiveStates(), out var snapshot, out string error))
            {
                // 관리 중인 스트림은 모두 파생 시드·유효 상태로만 들어오므로 여기 오면 내부 불변식 위반이다.
                throw new InvalidOperationException("RNG streams hold an invalid state: " + error);
            }
            return snapshot;
        }

        /// <summary>검증된 스냅숏으로 새 스트림 묶음을 만든다. 난수를 소비하지 않는다 (복원 뒤 소비 위치 그대로).</summary>
        public static RngStreams FromSnapshot(RngStateSnapshot snapshot)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            var streams = new RngStreams(snapshot.RunSeed);
            foreach (var s in snapshot.Streams)
            {
                streams._streams[s.Key] = BattleRandom.FromState(s.State);
            }
            return streams;
        }

        /// <summary>
        /// 같은 RunSeed의 스냅숏으로 전체 스트림을 한 번에 교체한다 (`RD-19` §6·§9).
        /// 스냅숏에 없는 스트림은 제거되어 다음 접근 때 원래 파생 시드로 시작한다.
        /// RunSeed가 다르거나 스냅숏이 없으면 아무것도 바꾸지 않고 false다 (부분 복원 없음). 난수를 소비하지 않는다.
        /// </summary>
        public bool TryRestoreSnapshot(RngStateSnapshot snapshot, out string error)
        {
            if (snapshot == null)
            {
                error = "snapshot is null";
                return false;
            }
            if (snapshot.RunSeed != RunSeed)
            {
                error = $"RunSeed mismatch: expected {RunSeed}, got {snapshot.RunSeed}";
                return false;
            }
            var replacement = new Dictionary<RngStreamKey, BattleRandom>(snapshot.Streams.Count);
            foreach (var s in snapshot.Streams)
            {
                replacement[s.Key] = BattleRandom.FromState(s.State);
            }
            _streams.Clear();
            foreach (var pair in replacement) _streams[pair.Key] = pair.Value;
            error = null;
            return true;
        }
    }
}
