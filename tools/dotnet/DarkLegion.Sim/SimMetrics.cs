using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    /// <summary>
    /// 전투 관찰. 코어 규칙과 난수 순서는 바꾸지 않고 합계만 읽는다.
    /// directDamage는 플레이어 HP가 실제로 줄어든 양이고 netHp와 다르다.
    /// heal은 적용된 회복, overheal은 최대 HP 때문에 잘린 양이다.
    /// cardDamage는 카드가 직접 넣은 적 HP 피해만 담는다.
    /// 지속 피해, 처형 후속, 연쇄 피해, 소환수 공격은 unattributedDamage 또는 상태 피해 합계에만 둔다.
    /// tokenSummons는 놓인 토큰 수이고, 소환 카드를 낸 횟수가 아니다.
    /// </summary>
    public sealed class SimMetrics
    {
        public readonly List<BattleMetrics> Battles = new List<BattleMetrics>();
        public List<string> OwnedRelics = new List<string>();

        public int DirectDamage => Battles.Sum(b => b.PlayerDirectDamage);
        public int Heal => Battles.Sum(b => b.PlayerHeal);
        public int Overheal => Battles.Sum(b => b.PlayerOverheal);
        public int TokenSummons => Battles.Sum(b => b.TokenSummons);
        public int Revives => Battles.Sum(b => b.Revives);
        public int UnattributedDamage => Battles.Sum(b => b.UnattributedDamage);

        public void AppendJson(StringBuilder b)
        {
            b.Append("  \"metrics\": {\n");
            b.Append("    \"directDamage\": ").Append(DirectDamage.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            b.Append("    \"heal\": ").Append(Heal.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            b.Append("    \"overheal\": ").Append(Overheal.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            b.Append("    \"cardDamage\": ");
            Map(b, CardDamage());
            b.Append(",\n");
            b.Append("    \"unattributedDamage\": ").Append(UnattributedDamage.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            b.Append("    \"tokenSummons\": ").Append(TokenSummons.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            b.Append("    \"revives\": ").Append(Revives.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            b.Append("    \"netHpIsNotDamage\": true,\n");
            AppendGroups(b, false);
            AppendGroups(b, true);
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

        public Dictionary<string, int> CardDamage()
        {
            var cards = new Dictionary<string, int>();
            foreach (var battle in Battles)
            {
                foreach (var pair in battle.CardDamage)
                {
                    cards.TryGetValue(pair.Key, out int n);
                    cards[pair.Key] = n + pair.Value;
                }
            }
            return cards;
        }

        void AppendGroups(StringBuilder b, bool byNode)
        {
            var order = new List<string>();
            var direct = new Dictionary<string, int>();
            var heal = new Dictionary<string, int>();
            var over = new Dictionary<string, int>();
            foreach (var battle in Battles)
            {
                string key = byNode
                    ? battle.Floor.ToString(CultureInfo.InvariantCulture) + ":" + battle.Node.ToString(CultureInfo.InvariantCulture)
                    : battle.Floor.ToString(CultureInfo.InvariantCulture);
                if (!direct.ContainsKey(key))
                {
                    order.Add(key);
                    direct[key] = 0;
                    heal[key] = 0;
                    over[key] = 0;
                }
                direct[key] += battle.PlayerDirectDamage;
                heal[key] += battle.PlayerHeal;
                over[key] += battle.PlayerOverheal;
            }
            b.Append("    \"").Append(byNode ? "nodes" : "floors").Append("\": [\n");
            for (int i = 0; i < order.Count; i++)
            {
                string key = order[i];
                b.Append("      { ");
                if (byNode)
                {
                    string[] parts = key.Split(':');
                    b.Append("\"floor\": ").Append(parts[0]).Append(", \"node\": ").Append(parts[1]);
                }
                else b.Append("\"floor\": ").Append(key);
                b.Append(", \"directDamage\": ").Append(direct[key].ToString(CultureInfo.InvariantCulture));
                b.Append(", \"heal\": ").Append(heal[key].ToString(CultureInfo.InvariantCulture));
                b.Append(", \"overheal\": ").Append(over[key].ToString(CultureInfo.InvariantCulture));
                b.Append(" }");
                if (i + 1 < order.Count) b.Append(',');
                b.Append('\n');
            }
            b.Append("    ],\n");
        }

        static void Map(StringBuilder b, Dictionary<string, int> map)
        {
            b.Append('{');
            bool first = true;
            foreach (string key in map.Keys.OrderBy(k => k, StringComparer.Ordinal))
            {
                if (!first) b.Append(", ");
                first = false;
                b.Append(Quote(key)).Append(": ").Append(map[key].ToString(CultureInfo.InvariantCulture));
            }
            b.Append('}');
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
        public int PlayerDirectDamage;
        public int ChaliceTickDamage;
        public int PlayerHeal;
        public int PlayerOverheal;
        public int TokenSummons;
        public int Revives;
        public int UnattributedDamage;
        public Dictionary<string, int> CardDamage = new Dictionary<string, int>();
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
            Line(b, "playerDirectDamage", PlayerDirectDamage.ToString(CultureInfo.InvariantCulture), true);
            Line(b, "chaliceTickDamage", ChaliceTickDamage.ToString(CultureInfo.InvariantCulture), true);
            Line(b, "playerHeal", PlayerHeal.ToString(CultureInfo.InvariantCulture), true);
            Line(b, "playerOverheal", PlayerOverheal.ToString(CultureInfo.InvariantCulture), true);
            Line(b, "tokenSummons", TokenSummons.ToString(CultureInfo.InvariantCulture), true);
            Line(b, "revives", Revives.ToString(CultureInfo.InvariantCulture), true);
            Line(b, "unattributedDamage", UnattributedDamage.ToString(CultureInfo.InvariantCulture), true);
            b.Append("        \"cardDamage\": ");
            Map(b, CardDamage);
            b.Append(",\n");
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
                PlayerDirectDamage = battle.MetaPlayerDirectDamage,
                ChaliceTickDamage = battle.MetaChaliceTickDamage,
                PlayerHeal = battle.MetaPlayerHeal,
                PlayerOverheal = battle.MetaPlayerOverheal,
                TokenSummons = battle.MetaTokenSummons,
                Revives = battle.MetaRevives,
                UnattributedDamage = battle.MetaUnattributedDamage,
                CardDamage = new Dictionary<string, int>(battle.MetaCardDamage),
                QueueEmergency = QueueEmergency || battle.Queue.EmergencyStopped,
                TriggerDropped = TriggerDropped,
                ActionLimit = ActionLimit
            };
        }
    }
}
