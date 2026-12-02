using System.Collections.Generic;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    /// <summary>한 전투에서 정책이 센 행동. 코어를 바꾸지 않는 관찰이다.</summary>
    public sealed class PolicyTally
    {
        public readonly Dictionary<string, int> Played = new Dictionary<string, int>();
        public readonly Dictionary<string, int> Failed = new Dictionary<string, int>();
        public int SummonCards;
        public int Sacrifices;
        public int Fusions;
        public int Moves;
        public int Commands;

        public void Clear()
        {
            Played.Clear();
            Failed.Clear();
            SummonCards = 0;
            Sacrifices = 0;
            Fusions = 0;
            Moves = 0;
            Commands = 0;
        }
    }

    /// <summary>
    /// 전투 중 합법 행동과 보상 인덱스. 상태를 직접 고치지 않고 코어 API만 호출한다.
    /// nec-bot은 <see cref="SimBot"/> 그대로다.
    /// </summary>
    public interface IBattlePolicy
    {
        string Name { get; }
        int RejectedPlays { get; }
        bool HitActionLimit { get; }
        string BlockReason { get; }
        IReadOnlyList<string> Notes { get; }
        PolicyTally Tally { get; }
        void BeginBattle();
        void PlayMainPhase(BattleContext ctx, int maxActions);
        int ChooseRewardCard(CardCatalog cards, string classId, IReadOnlyList<string> deck, string[] choices);
        int ChooseRewardRelic(string classId, IReadOnlyList<string> owned, string[] choices);
    }

    public static class PolicyFactory
    {
        /// <summary>현재 공식 기준 정책 (D-99·D-100). 새 공식 측정은 이 정책을 쓴다.</summary>
        public const string OfficialPolicy = OfficialPolicyV4;
        public const string OfficialPolicyV4 = "RULE-GREEDY-v4";
        public const string OfficialPolicyV3 = "RULE-GREEDY-v3";
        public const string OfficialPolicyV2 = "RULE-GREEDY-v2";
        /// <summary>첫 공식 측정(QA-BALANCE-01)의 기준 정책. 코드·명령·결과를 그대로 보존한다 (D-96).</summary>
        public const string OfficialPolicyV1 = "RULE-GREEDY-v1";

        /// <summary>공식 규칙 계열(v1·v2·v3·v4). 보고 역할과 공식 판정 표식은 공통이며 결과는 policy_version으로 구분한다.</summary>
        public static bool IsOfficial(string name) =>
            string.Equals(name, OfficialPolicyV4, System.StringComparison.Ordinal)
            || string.Equals(name, OfficialPolicyV3, System.StringComparison.Ordinal)
            || string.Equals(name, OfficialPolicyV2, System.StringComparison.Ordinal)
            || string.Equals(name, OfficialPolicyV1, System.StringComparison.Ordinal);

        public static string RoleOf(string name) => IsOfficial(name) ? "official" : "comparison";

        public static string VersionOf(string name)
        {
            if (string.IsNullOrEmpty(name)) return "legacy";
            if (string.Equals(name, OfficialPolicyV4, System.StringComparison.Ordinal)) return "v4";
            if (string.Equals(name, OfficialPolicyV3, System.StringComparison.Ordinal)) return "v3";
            if (string.Equals(name, OfficialPolicyV2, System.StringComparison.Ordinal)) return "v2";
            if (IsOfficial(name) || name.EndsWith("-v1", System.StringComparison.Ordinal)) return "v1";
            return "legacy";
        }

        public static bool Known(string name)
        {
            switch (name)
            {
                case OfficialPolicyV4:
                case OfficialPolicyV3:
                case OfficialPolicyV2:
                case OfficialPolicyV1:
                case "nec-bot":
                case "common-v1":
                case "class-v1":
                case "nec-v1":
                case "ele-v1":
                case "bea-v1":
                case "hol-v1":
                case "greedy":
                case "random":
                case "ele-guard-v1":
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>class-v1은 그 런의 클래스 전략 이름으로 바뀐다. 그 밖은 요청 이름 그대로다.</summary>
        public static string Resolve(string requested, string classId)
        {
            if (requested != "class-v1") return requested;
            if (classId == "ELE") return "ele-v1";
            if (classId == "BEA") return "bea-v1";
            if (classId == "HOL") return "hol-v1";
            return "nec-v1";
        }

        public static IBattlePolicy Create(string requested, string classId, long policySeed)
        {
            string name = Resolve(string.IsNullOrEmpty(requested) ? OfficialPolicy : requested, classId);
            switch (name)
            {
                case OfficialPolicyV4:
                case OfficialPolicyV3:
                case OfficialPolicyV2:
                    return new HeuristicPolicy(name, "official", PickKind.OfficialGreedy, policySeed) { OfficialV2 = true };
                case OfficialPolicyV1: return new HeuristicPolicy(OfficialPolicyV1, "official", PickKind.OfficialGreedy, policySeed);
                case "nec-bot": return new NecBotPolicy();
                case "common-v1": return new HeuristicPolicy("common-v1", "common", PickKind.Score, policySeed);
                case "nec-v1": return new HeuristicPolicy("nec-v1", "NEC", PickKind.Score, policySeed);
                case "ele-v1": return new HeuristicPolicy("ele-v1", "ELE", PickKind.Score, policySeed);
                case "bea-v1": return new HeuristicPolicy("bea-v1", "BEA", PickKind.Score, policySeed);
                case "hol-v1": return new HeuristicPolicy("hol-v1", "HOL", PickKind.Score, policySeed);
                case "greedy": return new HeuristicPolicy("greedy", string.IsNullOrEmpty(classId) ? "common" : classId, PickKind.Greedy, policySeed);
                case "random": return new HeuristicPolicy("random", string.IsNullOrEmpty(classId) ? "common" : classId, PickKind.Random, policySeed);
                case "ele-guard-v1": return new HeuristicPolicy("ele-guard-v1", "ELE", PickKind.Guard, policySeed);
                default: throw new System.InvalidOperationException("unknown policy " + requested);
            }
        }
    }

    /// <summary>기존 네크로맨서 봇. 선택과 보상 0번은 바꾸지 않는다.</summary>
    public sealed class NecBotPolicy : IBattlePolicy
    {
        private readonly SimBot _bot = new SimBot();

        public string Name => "nec-bot";
        public int RejectedPlays => 0;
        public bool HitActionLimit => _bot.HitActionLimit;
        public string BlockReason => null;
        public IReadOnlyList<string> Notes => System.Array.Empty<string>();
        public PolicyTally Tally { get; } = new PolicyTally();

        public void BeginBattle() { }

        public void PlayMainPhase(BattleContext ctx, int maxActions) => _bot.PlayMainPhase(ctx, maxActions);

        public int ChooseRewardCard(CardCatalog cards, string classId, IReadOnlyList<string> deck, string[] choices) =>
            choices == null || choices.Length == 0 ? -1 : 0;

        public int ChooseRewardRelic(string classId, IReadOnlyList<string> owned, string[] choices) =>
            choices == null || choices.Length == 0 ? -1 : 0;
    }
}
