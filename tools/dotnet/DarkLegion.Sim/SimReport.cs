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

    public sealed class SimReport
    {
        // MVID identifies the compiled simulator and its linked game core.
        static readonly string ImplementationId = typeof(RunSimulator).Module.ModuleVersionId.ToString("D");
        public string ClassId;
        public long Seed;
        public string Snapshot;
        public string ContentHash;
        public string MetaHash;
        public int RunIndex;
        public string Policy;
        public string Scope;
        public int MaxFloor;
        public string Status;
        public string Reason;
        public List<BattleRecord> Battles = new List<BattleRecord>();
        public RunRecord Run = new RunRecord();
        public SimMetrics Metrics;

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
            var b = new StringBuilder();
            b.Append("{\n");
            Field(b, 1, "classId", Q(ClassId), true);
            Field(b, 1, "seed", Seed.ToString(CultureInfo.InvariantCulture), true);
            Field(b, 1, "run_index", RunIndex.ToString(CultureInfo.InvariantCulture), true);
            Field(b, 1, "base_seed", (Seed - RunIndex).ToString(CultureInfo.InvariantCulture), true);
            Field(b, 1, "meta_snapshot", Q(Snapshot), true);
            Field(b, 1, "implementation_id", Q(ImplementationId), true);
            Field(b, 1, "meta_snapshot_hash", Q(MetaHash), true);
            Field(b, 1, "data_snapshot_hash", Q(ContentHash), true);
            Field(b, 1, "run_seed_version", Q("RUNSEED-ADD-INDEX-v1"), true);
            Field(b, 1, "game_rng_stream", Q("CORE_GAME-v1"), true);
            Field(b, 1, "policy_rng_stream", Q("BOT_POLICY-v1"), true);
            Field(b, 1, "policy_role", Q(PolicyFactory.RoleOf(Policy)), true);
            Field(b, 1, "policy_version", Q(PolicyFactory.VersionOf(Policy)), true);
            Field(b, 1, "policy", Q(Policy), true);
            Field(b, 1, "scope", Q(Scope), true);
            Field(b, 1, "maxFloor", MaxFloor.ToString(CultureInfo.InvariantCulture), true);
            Field(b, 1, "status", Q(Status), true);
            Field(b, 1, "reason", Q(Reason), true);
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
            b.Append("\n  }");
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
