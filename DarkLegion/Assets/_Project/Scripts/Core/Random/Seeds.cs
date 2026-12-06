using System;

namespace DarkLegion.Core
{
    /// <summary>런 시드에서 노드·용도별 스트림 시드를 결정적으로 파생한다 (`14` §3, `01` D-37·D-75, `RD-01` §7.2, `RD-19` §6).</summary>
    public static class Seeds
    {
        /// <summary>
        /// NodeSeed = unchecked((int)(RngSeed*31 + Floor)*31 + StageIndex).
        /// 저장하지 않고 매번 계산한다. 같은 노드를 다시 시작하면 같은 전투가 된다.
        /// </summary>
        public static int NodeSeed(long rngSeed, int floor, int stageIndex)
        {
            return unchecked((int)(rngSeed * 31 + floor) * 31 + stageIndex);
        }

        /// <summary>전투 보상 난수 시드 = NodeSeed × 31 + 17 (`01` D-75, `RD-01` `RD01-D04`). NodeSeed + 1은 다음 노드 시드라 쓰지 않는다.</summary>
        public static int RewardSeed(int nodeSeed)
        {
            return unchecked(nodeSeed * 31 + 17);
        }

        /// <summary>
        /// 용도별 난수 스트림 시드를 결정적으로 파생한다.
        /// 전투(<see cref="RngStreamKind.Battle"/>)와 보상(<see cref="RngStreamKind.Reward"/>)의 기본(salt=0) 시드는
        /// 기존 <see cref="NodeSeed"/>와 <see cref="RewardSeed"/> 공식을 그대로 유지한다.
        /// </summary>
        public static int StreamSeed(long runSeed, RngStreamKind kind, int floor = 0, int stageIndex = 0, int salt = 0)
        {
            if (!Enum.IsDefined(typeof(RngStreamKind), kind))
            {
                throw new ArgumentOutOfRangeException(nameof(kind), kind, "unknown RNG stream kind");
            }
            if (floor < 0) throw new ArgumentOutOfRangeException(nameof(floor), "floor must be non-negative");
            if (stageIndex < 0) throw new ArgumentOutOfRangeException(nameof(stageIndex), "stageIndex must be non-negative");
            if (salt < 0) throw new ArgumentOutOfRangeException(nameof(salt), "salt must be non-negative");

            if (salt == 0)
            {
                if (kind == RngStreamKind.Battle) return NodeSeed(runSeed, floor, stageIndex);
                if (kind == RngStreamKind.Reward) return RewardSeed(NodeSeed(runSeed, floor, stageIndex));
            }

            unchecked
            {
                ulong state = (ulong)runSeed;
                ulong mixed = BattleRandom.SplitMix64(ref state);
                state = mixed ^ (((ulong)(uint)kind + 1UL) * 0xD6E8FEB86659FD93UL);
                mixed = BattleRandom.SplitMix64(ref state);
                state = mixed ^ (((ulong)(uint)floor << 32) | (uint)stageIndex);
                mixed = BattleRandom.SplitMix64(ref state);
                state = mixed ^ (((ulong)(uint)salt + 0x9E3779B9UL) * 0xA0761D6478BD642FUL);
                mixed = BattleRandom.SplitMix64(ref state);
                return (int)(mixed ^ (mixed >> 32));
            }
        }

        /// <summary>스트림 키에서 결정적 시드를 계산한다.</summary>
        public static int StreamSeed(long runSeed, RngStreamKey key)
        {
            return StreamSeed(runSeed, key.Kind, key.Floor, key.StageIndex, key.Salt);
        }
    }
}
