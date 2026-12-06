using System;

namespace DarkLegion.Core
{
    /// <summary>
    /// 결정적 난수 스트림의 읽기 전용 상태 스냅숏 (`RD-01` §4.3·§7.2, `RD-19` §6 `SAVE-P1`).
    /// 조회만으로는 난수를 소비하지 않으며, 후속 직렬화 계층(`IMP-078`)과 호환되는 불변 값이다.
    /// </summary>
    public readonly struct RngStreamState : IEquatable<RngStreamState>
    {
        public int Seed { get; }
        public uint S0 { get; }
        public uint S1 { get; }
        public uint S2 { get; }
        public uint S3 { get; }
        public long ConsumedCount { get; }

        public bool IsValid => (S0 | S1 | S2 | S3) != 0 && ConsumedCount >= 0;

        public RngStreamState(int seed, uint s0, uint s1, uint s2, uint s3, long consumedCount)
        {
            Seed = seed;
            S0 = s0;
            S1 = s1;
            S2 = s2;
            S3 = s3;
            ConsumedCount = consumedCount;
        }

        public bool Equals(RngStreamState other)
        {
            return Seed == other.Seed
                && S0 == other.S0
                && S1 == other.S1
                && S2 == other.S2
                && S3 == other.S3
                && ConsumedCount == other.ConsumedCount;
        }

        public override bool Equals(object obj) => obj is RngStreamState other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = Seed;
                hash = (hash * 397) ^ (int)S0;
                hash = (hash * 397) ^ (int)S1;
                hash = (hash * 397) ^ (int)S2;
                hash = (hash * 397) ^ (int)S3;
                hash = (hash * 397) ^ ConsumedCount.GetHashCode();
                return hash;
            }
        }

        public static bool operator ==(RngStreamState left, RngStreamState right) => left.Equals(right);
        public static bool operator !=(RngStreamState left, RngStreamState right) => !left.Equals(right);
    }

    /// <summary>
    /// 재현 가능한 난수 (`06` §15, `RD-01` §7). 전투·보상의 모든 난수는 이것으로만 뽑는다.
    /// 알고리즘: SplitMix64로 시드를 펼친 xoshiro128**. System.Random·UnityEngine.Random은
    /// 런타임마다 구현이 다를 수 있어 쓰지 않는다 (같은 시드 = 어디서나 같은 수열).
    /// </summary>
    public sealed class BattleRandom
    {
        private uint _s0, _s1, _s2, _s3;

        public int Seed { get; }

        /// <summary>
        /// 소비한 32비트 난수 단계 수 (`RD-01` §4.3·§7.2 `RD01-D07`).
        /// <see cref="NextUInt"/>가 xoshiro128** 상태를 1회 전진할 때마다 정확히 1 증가한다.
        /// <see cref="Next"/>는 거부 표본 재시도 횟수만큼 증가하고, <see cref="NextFloat"/>는 1 증가한다.
        /// <see cref="Chance"/>는 <c>0 &lt; p &lt; 1</c>일 때만 1 증가하며 <c>p &lt;= 0</c> 또는 <c>p &gt;= 1</c>이면 증가하지 않는다.
        /// 예외 발생이나 <see cref="CaptureState"/> 조회에서는 증가하지 않는다.
        /// </summary>
        public long ConsumedCount { get; private set; }

        public BattleRandom(int seed)
        {
            Seed = seed;
            ulong x = unchecked((ulong)(long)seed);
            ulong a = SplitMix64(ref x);
            ulong b = SplitMix64(ref x);
            _s0 = (uint)a;
            _s1 = (uint)(a >> 32);
            _s2 = (uint)b;
            _s3 = (uint)(b >> 32);
            if ((_s0 | _s1 | _s2 | _s3) == 0)
            {
                _s0 = 1; // xoshiro 상태는 전부 0이면 안 된다
            }
        }

        private BattleRandom(RngStreamState state)
        {
            Seed = state.Seed;
            _s0 = state.S0;
            _s1 = state.S1;
            _s2 = state.S2;
            _s3 = state.S3;
            ConsumedCount = state.ConsumedCount;
        }

        /// <summary>현재 난수 상태를 난수 소비 없이 스냅숏으로 읽는다 (`RD-01` `RD01-D02`, `RD-19` `SAVE-P1`).</summary>
        public RngStreamState CaptureState() => new RngStreamState(Seed, _s0, _s1, _s2, _s3, ConsumedCount);

        /// <summary>저장·체크포인트 호환 상태에서 난수 생성기를 복원한다. 복원 자체는 난수를 소비하지 않는다.</summary>
        public static BattleRandom FromState(RngStreamState state)
        {
            if (!state.IsValid)
            {
                throw new ArgumentException("invalid RNG stream state (all-zero xoshiro state or negative consumed count)", nameof(state));
            }
            return new BattleRandom(state);
        }

        /// <summary>32비트 부호 없는 난수. xoshiro128** 상태를 1단계 전진하고 <see cref="ConsumedCount"/>를 1 늘린다.</summary>
        public uint NextUInt()
        {
            uint result = RotL(_s1 * 5, 7) * 9;
            uint t = _s1 << 9;
            _s2 ^= _s0;
            _s3 ^= _s1;
            _s1 ^= _s2;
            _s0 ^= _s3;
            _s2 ^= t;
            _s3 = RotL(_s3, 11);
            ConsumedCount++;
            return result;
        }

        /// <summary>[minInclusive, maxExclusive) 정수. 편향 없이 거부 표본으로 뽑는다.</summary>
        public int Next(int minInclusive, int maxExclusive)
        {
            if (maxExclusive <= minInclusive)
            {
                throw new ArgumentOutOfRangeException(nameof(maxExclusive), "max must be greater than min");
            }
            uint range = (uint)(maxExclusive - minInclusive);
            uint limit = uint.MaxValue - (uint.MaxValue % range);
            uint r;
            do
            {
                r = NextUInt();
            } while (r >= limit);
            return (int)(minInclusive + (r % range));
        }

        /// <summary>[0, 1) 실수 (24비트 정밀도).</summary>
        public float NextFloat()
        {
            return (NextUInt() >> 8) * (1.0f / 16777216f);
        }

        /// <summary>확률 p(0~1)로 true. 이벤트 Chance(50%) 같은 판정에 쓴다.</summary>
        public bool Chance(double p)
        {
            if (p <= 0) return false;
            if (p >= 1) return true;
            return (NextUInt() >> 8) < p * 16777216.0;
        }

        private static uint RotL(uint x, int k)
        {
            return (x << k) | (x >> (32 - k));
        }

        internal static ulong SplitMix64(ref ulong x)
        {
            unchecked
            {
                x += 0x9E3779B97F4A7C15UL;
                ulong z = x;
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                return z ^ (z >> 31);
            }
        }
    }
}
