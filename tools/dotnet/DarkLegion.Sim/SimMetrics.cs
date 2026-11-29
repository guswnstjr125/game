using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    /// <summary>
    /// 전투 관찰. 코어 규칙과 난수 순서는 바꾸지 않고 이벤트와 기존 합계만 읽는다.
    /// 카드별 피해, 직접 피해 누적, 회복 누적, 토큰 소환, 부활은 합계가 없어 미수집이다.
    /// </summary>
    public sealed class SimMetrics
    {
        public readonly List<BattleMetrics> Battles = new List<BattleMetrics>();
        public List<string> OwnedRelics = new List<string>();

        public void AppendJson(StringBuilder b)
        {
            b.Append("  \"metrics\": {\n");
            b.Append("    \"directDamage\": null,\n");
            b.Append("    \"heal\": null,\n");
            b.Append("    \"cardDamage\": null,\n");
            b.Append("    \"tokenSummons\": null,\n");
            b.Append("    \"revives\": null,\n");
            b.Append("    \"netHpIsNotDamage\": true,\n");
            b.Append("    \"battles\": [\n");
            for (int i = 0; i < Battles.Count; i++)
            {
                Battles[i].AppendJson(b);
                if (i + 1 < Battles.Count) b.Append(',');
                b.Append('\n');
            }
            b.Append("    ],\n    \"ownedRelics\": ");
            b.Append('[');
            for (int i = 0; i < OwnedRelics.Count; i++)
            {
                if (i > 0) b.Append(", ");
                b.Append(Quote(OwnedRelics[i]));
            }
            b.Append("]\n  }");
        }

        public static string Quote(string value)
        {
            if (value == null) return "null";
            return "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        }
    }

    public sealed class BattleMetrics
    {
        public int Floor;
        public int Node;
        public bool CardPlaysKnown;
        public Dictionary<string, int> Played = new Dictionary<string, int>();
        public Dictionary<string, int> Failed = new Dictionary<string, int>();
        public int? SummonCardPlays;
        public int Sacrifices;
        public int Fusions;
        public int AllyDeaths;
        public int AllySacrificeDeaths;
        public int EnemyDeaths;
        public int BurnDamage;
        public int PoisonDamage;
        public int ExecuteKills;
        public int NetHp;
        public bool QueueEmergency;
        public bool TriggerDropped;
        public bool ActionLimit;

        public void AppendJson(StringBuilder b)
        {
            b.Append("      {\n");
            Line(b, "floor", Floor.ToString(CultureInfo.InvariantCulture), true);
            Line(b, "node", Node.ToString(CultureInfo.InvariantCulture), true);
            Line(b, "cardPlaysKnown", CardPlaysKnown ? "true" : "false", true);
            b.Append("        \"played\": ");
            Map(b, Played);
            b.Append(",\n        \"failed\": ");
            Map(b, Failed);
            b.Append(",\n");
            Line(b, "summonCardPlays", SummonCardPlays.HasValue ? SummonCardPlays.Value.ToString(CultureInfo.InvariantCulture) : "null", true);
            Line(b, "sacrifices", Sacrifices.ToString(CultureInfo.InvariantCulture), true);
            Line(b, "fusions", Fusions.ToString(CultureInfo.InvariantCulture), true);
            Line(b, "allyDeaths", AllyDeaths.ToString(CultureInfo.InvariantCulture), true);
            Line(b, "allySacrificeDeaths", AllySacrificeDeaths.ToString(CultureInfo.InvariantCulture), true);
            Line(b, "enemyDeaths", EnemyDeaths.ToString(CultureInfo.InvariantCulture), true);
            Line(b, "burnDamage", BurnDamage.ToString(CultureInfo.InvariantCulture), true);
            Line(b, "poisonDamage", PoisonDamage.ToString(CultureInfo.InvariantCulture), true);
            Line(b, "executeKills", ExecuteKills.ToString(CultureInfo.InvariantCulture), true);
            Line(b, "netHp", NetHp.ToString(CultureInfo.InvariantCulture), true);
            Line(b, "queueEmergency", QueueEmergency ? "true" : "false", true);
            Line(b, "triggerDropped", TriggerDropped ? "true" : "false", true);
            Line(b, "actionLimit", ActionLimit ? "true" : "false", false);
            b.Append("      }");
        }

        static void Line(StringBuilder b, string name, string json, bool comma)
        {
            b.Append("        \"").Append(name).Append("\": ").Append(json);
            if (comma) b.Append(',');
            b.Append('\n');
        }

        static void Map(StringBuilder b, Dictionary<string, int> map)
        {
            b.Append('{');
            bool first = true;
            foreach (string key in map.Keys.OrderBy(k => k, StringComparer.Ordinal))
            {
                if (!first) b.Append(", ");
                first = false;
                b.Append(SimMetrics.Quote(key)).Append(": ").Append(map[key].ToString(CultureInfo.InvariantCulture));
            }
            b.Append('}');
        }
    }

    public sealed class BattleWatch
    {
        public int AllyDeaths;
        public int AllySacrificeDeaths;
        public int EnemyDeaths;
        public bool QueueEmergency;
        public bool TriggerDropped;
        public bool ActionLimit;

        public static BattleWatch Attach(BattleContext ctx)
        {
            var watch = new BattleWatch();
            ctx.Triggers.UnitDied += (c, unit, sacrifice) => watch.OnDied(unit, sacrifice);
            ctx.Queue.Log += watch.Note;
            return watch;
        }

        public void OnDied(RuntimeUnit unit, bool sacrifice)
        {
            if (unit is RuntimeEnemy) EnemyDeaths++;
            else if (unit is RuntimeMonster && unit.Team == TeamType.Player)
            {
                if (sacrifice) AllySacrificeDeaths++;
                else AllyDeaths++;
            }
        }

        public void Note(string message)
        {
            if (message == null) return;
            if (message.IndexOf("EMERGENCY", StringComparison.Ordinal) >= 0) QueueEmergency = true;
            if (message.IndexOf("dropped", StringComparison.Ordinal) >= 0) TriggerDropped = true;
        }

        public BattleMetrics Capture(BattleContext battle, IBattlePolicy policy, int floor, int node, int hpStart, int? settledHp)
        {
            bool known = policy != null && policy.Name != "nec-bot";
            int hpEnd = settledHp ?? battle.Player.CurrentHP;
            var played = new Dictionary<string, int>();
            var failed = new Dictionary<string, int>();
            int? summons = null;
            if (known)
            {
                foreach (var pair in policy.Tally.Played) played[pair.Key] = pair.Value;
                foreach (var pair in policy.Tally.Failed) failed[pair.Key] = pair.Value;
                summons = policy.Tally.SummonCards;
            }
            return new BattleMetrics
            {
                Floor = floor,
                Node = node,
                CardPlaysKnown = known,
                Played = played,
                Failed = failed,
                SummonCardPlays = summons,
                Sacrifices = battle.MetaSacrifices,
                Fusions = battle.FusionHistory.Count,
                AllyDeaths = AllyDeaths,
                AllySacrificeDeaths = AllySacrificeDeaths,
                EnemyDeaths = EnemyDeaths,
                BurnDamage = battle.MetaBurnDamage,
                PoisonDamage = battle.MetaPoisonDamage,
                ExecuteKills = battle.MetaExecuteKills,
                NetHp = hpEnd - hpStart,
                QueueEmergency = QueueEmergency || battle.Queue.EmergencyStopped,
                TriggerDropped = TriggerDropped,
                ActionLimit = ActionLimit
            };
        }
    }
}
