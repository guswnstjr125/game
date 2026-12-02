using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace DarkLegion.Sim
{
    public sealed class BattleRecord
    {
        public int Floor;
        public int Node;
        public string Kind;
        public string Outcome;
        public int Turns;
        public int HpStart;
        public int HpEnd;
        public int NetHp;
        public string CombatOutcome;
        public int ActualHpDamage;
        public int ActualHpHeal;
        public int HpCost;
        public int MaxHpChange;
        public bool HpLossEligible => CombatOutcome == "Victory" || CombatOutcome == "Defeat";
        public int NetHpLoss => Math.Max(0, HpStart - HpEnd);
        public int CardsPlayed;
        public int? SummonCount;
        public int SacrificeCount;
        public int FusionCount;
        public string StopReason;
        public string RewardCard;
        public string RewardRelic;
    }

    public sealed class RunRecord
    {
        public int FloorReached;
        public int NodesCompleted;
        public string NextNode;
        public int Hp;
        public int Gold;
        public int DeckSize;
        public int RelicCount;
        public List<string> GainedCards = new List<string>();
        public List<string> GainedRelics = new List<string>();
    }

    public sealed class TraceEntry
    {
        public string Kind;
        public int Floor;
        public int Node;
        public string NodeId;
        public int? Turn;
        public string Action;
        public string CardId;
        public int? InstanceId;
        public int? SecondInstanceId;
        public string RecipeId;
        public string ResultId;
        public string Target;
        public int? Option;
        public string Outcome;
        public string Reason;
    }

    /// <summary>실행 시각·소요 시간 등 비결정적 메타데이터. 재현용 JSON 비교 본문과 분리한다.</summary>
    public sealed class RunRuntimeMetadata
    {
        public string StartedAtUtc;
        public long DurationMs;
    }

    public sealed class SimReport
    {
        // MVID identifies the compiled simulator and its linked game core.
        internal static readonly string ImplementationId = typeof(RunSimulator).Module.ModuleVersionId.ToString("D");
        public string ClassId;
        public long Seed;
        public long BaseSeed;
        public string Snapshot;
        public string ContentHash;
        public string MetaHash;
        public int RunIndex;
        public string Policy;
        public string Scope;
        public int MaxFloor;
        public int MaxTurns;
        public int MaxActions;
        public bool MetricsEnabled;
        public string Status;
        public string Reason;
        public List<BattleRecord> Battles = new List<BattleRecord>();
        public List<TraceEntry> ChoiceTrace = new List<TraceEntry>();
        public RunRecord Run = new RunRecord();
        public SimMetrics Metrics;
        public RunRuntimeMetadata RuntimeMetadata;

        public string ErrorCategory
        {
            get
            {
                if (Status == "RunVictory" || Status == "Defeat" || Status == "ScopeCompleted") return null;
                if (Reason != null && Reason.StartsWith("invalid_scenario", StringComparison.Ordinal)) return "invalid_scenario";
                if (Reason == "simulation_error" || Reason == "QueueEmergency") return "simulation_error";
                if (Reason == "SaveFailed" || Reason == "TempPathRejected") return "save_error";
                if (Status == "Stopped") return "policy_stop";
                return "runtime_error";
            }
        }

        public int ExitCode
        {
            get
            {
                if (Status == "ScopeCompleted" || Status == "RunVictory") return 0;
                if (Status == "Defeat") return 1;
                if (Status == "Stopped") return 2;
                return 3;
            }
        }

        public string Summary()
        {
            BattleRecord last = Battles.Count == 0 ? null : Battles[Battles.Count - 1];
            string line = ClassId + " seed=" + Seed.ToString(CultureInfo.InvariantCulture)
                + " status=" + Status
                + (Reason == null ? "" : " reason=" + Reason)
                + " next=" + Run.NextNode
                + " hp=" + Run.Hp.ToString(CultureInfo.InvariantCulture)
                + " nodes=" + Run.NodesCompleted.ToString(CultureInfo.InvariantCulture);
            if (last != null)
            {
                line += " node=F" + last.Floor.ToString(CultureInfo.InvariantCulture)
                    + "-N" + last.Node.ToString(CultureInfo.InvariantCulture)
                    + " turn=" + last.Turns.ToString(CultureInfo.InvariantCulture)
                    + " battleHp=" + last.HpEnd.ToString(CultureInfo.InvariantCulture);
                if (last.RewardCard != null) line += " reward=" + last.RewardCard;
            }
            return line;
        }

        public void Write(string path)
        {
            File.WriteAllText(path, ToJson(), new UTF8Encoding(false));
        }

        public string ToJson()
        {
            long baseSeed = BaseSeed != 0 || Seed == 0 ? BaseSeed : Seed - RunIndex;
            var b = new StringBuilder();
            b.Append("{\n");
            Field(b, 1, "classId", Q(ClassId), true);
            Field(b, 1, "seed", Seed.ToString(CultureInfo.InvariantCulture), true);
            Field(b, 1, "run_seed", Q(Seed.ToString(CultureInfo.InvariantCulture)), true);
            Field(b, 1, "run_index", RunIndex.ToString(CultureInfo.InvariantCulture), true);
            Field(b, 1, "base_seed", Q(baseSeed.ToString(CultureInfo.InvariantCulture)), true);
            Field(b, 1, "meta_snapshot", Q(Snapshot), true);
            Field(b, 1, "implementation_id", Q(ImplementationId), true);
            Field(b, 1, "meta_snapshot_hash", Q(MetaHash), true);
            Field(b, 1, "data_snapshot_hash", Q(ContentHash), true);
            Field(b, 1, "run_seed_version", Q("RUNSEED-ADD-INDEX-v1"), true);
            Field(b, 1, "game_rng_stream", Q("CORE_GAME-v1"), true);
            Field(b, 1, "policy_rng_stream", Q("BOT_POLICY-v1"), true);
            Field(b, 1, "policy_id", Q(Policy), true);
            Field(b, 1, "policy_role", Q(PolicyFactory.RoleOf(Policy)), true);
            Field(b, 1, "policy_version", Q(PolicyFactory.VersionOf(Policy)), true);
            Field(b, 1, "policy", Q(Policy), true);
            Field(b, 1, "scope", Q(Scope), true);
            Field(b, 1, "maxFloor", MaxFloor.ToString(CultureInfo.InvariantCulture), true);
            b.Append("  \"settings\": {\n");
            Field(b, 2, "scope", Q(Scope), true);
            Field(b, 2, "maxFloor", MaxFloor.ToString(CultureInfo.InvariantCulture), true);
            Field(b, 2, "maxTurns", MaxTurns.ToString(CultureInfo.InvariantCulture), true);
            Field(b, 2, "maxActions", MaxActions.ToString(CultureInfo.InvariantCulture), false);
            b.Append("  },\n");
            Field(b, 1, "status", Q(Status), true);
            Field(b, 1, "reason", Q(Reason), true);
            Field(b, 1, "error_category", Q(ErrorCategory), true);
            b.Append("  \"battles\": [\n");
            for (int i = 0; i < Battles.Count; i++)
            {
                BattleRecord battle = Battles[i];
                b.Append("    {\n");
                Field(b, 3, "floor", battle.Floor.ToString(CultureInfo.InvariantCulture), true);
                Field(b, 3, "node", battle.Node.ToString(CultureInfo.InvariantCulture), true);
                Field(b, 3, "kind", Q(battle.Kind), true);
                Field(b, 3, "outcome", Q(battle.Outcome), true);
                Field(b, 3, "turns", battle.Turns.ToString(CultureInfo.InvariantCulture), true);
                Field(b, 3, "hpStart", battle.HpStart.ToString(CultureInfo.InvariantCulture), true);
                Field(b, 3, "hpEnd", battle.HpEnd.ToString(CultureInfo.InvariantCulture), true);
                Field(b, 3, "combatOutcome", Q(battle.CombatOutcome), true);
                Field(b, 3, "netHpLoss", battle.HpLossEligible ? battle.NetHpLoss.ToString(CultureInfo.InvariantCulture) : "null", true);
                Field(b, 3, "actualHpDamage", battle.ActualHpDamage.ToString(CultureInfo.InvariantCulture), true);
                Field(b, 3, "actualHpHeal", battle.ActualHpHeal.ToString(CultureInfo.InvariantCulture), true);
                Field(b, 3, "hpCost", battle.HpCost.ToString(CultureInfo.InvariantCulture), true);
                Field(b, 3, "maxHpChange", battle.MaxHpChange.ToString(CultureInfo.InvariantCulture), true);
                Field(b, 3, "netHp", battle.NetHp.ToString(CultureInfo.InvariantCulture), true);
                Field(b, 3, "cardsPlayed", battle.CardsPlayed.ToString(CultureInfo.InvariantCulture), true);
                Field(b, 3, "summonCount", battle.SummonCount.HasValue ? battle.SummonCount.Value.ToString(CultureInfo.InvariantCulture) : "null", true);
                Field(b, 3, "sacrificeCount", battle.SacrificeCount.ToString(CultureInfo.InvariantCulture), true);
                Field(b, 3, "fusionCount", battle.FusionCount.ToString(CultureInfo.InvariantCulture), true);
                Field(b, 3, "stopReason", Q(battle.StopReason), true);
                Field(b, 3, "rewardCard", Q(battle.RewardCard), true);
                Field(b, 3, "rewardRelic", Q(battle.RewardRelic), false);
                b.Append("    }");
                if (i + 1 < Battles.Count) b.Append(',');
                b.Append('\n');
            }
            b.Append("  ],\n");
            b.Append("  \"run\": {\n");
            Field(b, 2, "floorReached", Run.FloorReached.ToString(CultureInfo.InvariantCulture), true);
            Field(b, 2, "nodesCompleted", Run.NodesCompleted.ToString(CultureInfo.InvariantCulture), true);
            Field(b, 2, "nextNode", Q(Run.NextNode), true);
            Field(b, 2, "hp", Run.Hp.ToString(CultureInfo.InvariantCulture), true);
            Field(b, 2, "gold", Run.Gold.ToString(CultureInfo.InvariantCulture), true);
            Field(b, 2, "deckSize", Run.DeckSize.ToString(CultureInfo.InvariantCulture), true);
            Field(b, 2, "relicCount", Run.RelicCount.ToString(CultureInfo.InvariantCulture), true);
            b.Append("    \"gainedCards\": ");
            Strings(b, Run.GainedCards);
            b.Append(",\n    \"gainedRelics\": ");
            Strings(b, Run.GainedRelics);
            b.Append("\n  },\n  \"choice_trace\": [\n");
            for (int i = 0; i < ChoiceTrace.Count; i++)
            {
                AppendTraceEntry(b, ChoiceTrace[i]);
                if (i + 1 < ChoiceTrace.Count) b.Append(',');
                b.Append('\n');
            }
            b.Append("  ]");
            if (Metrics != null)
            {
                b.Append(",\n");
                Metrics.AppendJson(b);
                b.Append('\n');
            }
            else b.Append('\n');
            b.Append("}\n");
            return b.ToString();
        }

        static void AppendTraceEntry(StringBuilder b, TraceEntry entry)
        {
            b.Append("    { ");
            bool first = true;
            void Add(string name, string json)
            {
                if (!first) b.Append(", ");
                first = false;
                b.Append('"').Append(name).Append("\": ").Append(json);
            }
            Add("kind", Q(entry.Kind));
            if (entry.Floor > 0) Add("floor", entry.Floor.ToString(CultureInfo.InvariantCulture));
            if (entry.Node > 0) Add("node", entry.Node.ToString(CultureInfo.InvariantCulture));
            if (entry.NodeId != null) Add("nodeId", Q(entry.NodeId));
            if (entry.Turn.HasValue) Add("turn", entry.Turn.Value.ToString(CultureInfo.InvariantCulture));
            if (entry.Action != null) Add("action", Q(entry.Action));
            if (entry.CardId != null) Add("cardId", Q(entry.CardId));
            if (entry.InstanceId.HasValue) Add("instanceId", entry.InstanceId.Value.ToString(CultureInfo.InvariantCulture));
            if (entry.SecondInstanceId.HasValue) Add("secondInstanceId", entry.SecondInstanceId.Value.ToString(CultureInfo.InvariantCulture));
            if (entry.RecipeId != null) Add("recipeId", Q(entry.RecipeId));
            if (entry.ResultId != null) Add("resultId", Q(entry.ResultId));
            if (entry.Target != null) Add("target", Q(entry.Target));
            if (entry.Option.HasValue) Add("option", entry.Option.Value.ToString(CultureInfo.InvariantCulture));
            if (entry.Outcome != null) Add("outcome", Q(entry.Outcome));
            if (entry.Reason != null) Add("reason", Q(entry.Reason));
            b.Append(" }");
        }

        static void Field(StringBuilder b, int indent, string name, string jsonValue, bool comma)
        {
            b.Append(' ', indent * 2);
            b.Append('"').Append(name).Append("\": ").Append(jsonValue);
            if (comma) b.Append(',');
            b.Append('\n');
        }

        static void Strings(StringBuilder b, List<string> values)
        {
            b.Append('[');
            for (int i = 0; i < values.Count; i++)
            {
                if (i > 0) b.Append(", ");
                b.Append(Q(values[i]));
            }
            b.Append(']');
        }

        static string Q(string value)
        {
            if (value == null) return "null";
            var b = new StringBuilder(value.Length + 2);
            b.Append('"');
            foreach (char c in value)
            {
                if (c == '\\' || c == '"') b.Append('\\').Append(c);
                else if (c == '\n') b.Append("\\n");
                else if (c == '\r') b.Append("\\r");
                else if (c == '\t') b.Append("\\t");
                else b.Append(c);
            }
            b.Append('"');
            return b.ToString();
        }
    }
}
