using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace DarkLegion.Sim
{
    public sealed class SimBatch
    {
        public static readonly string[] AllClasses = { "NEC", "ELE", "BEA", "HOL" };
        public readonly List<SimReport> Runs = new List<SimReport>();
        public string Scope;
        public int MaxFloor;
        public long SeedStart;
        public int Count;
        public string Policy;
        public string Snapshot;
        public string[] EligibleClasses = Array.Empty<string>();
        public string[] IneligibleClasses = Array.Empty<string>();

        public static SimBatch Execute(SimOptions options)
        {
            var batch = new SimBatch
            {
                Scope = options.Scope,
                MaxFloor = options.MaxFloor,
                SeedStart = options.Seed,
                Count = options.Count,
                Policy = options.Policy,
                Snapshot = options.Snapshot
            };
            string[] classes = options.ClassId == "ALL" ? AllClasses : new[] { options.ClassId };
            if (options.Snapshot != null)
            {
                var eligibleAll = RunSimulator.EligibleClassesFor(options.Snapshot);
                batch.EligibleClasses = eligibleAll;
                batch.IneligibleClasses = RunSimulator.AllFiveClasses.Where(id => !eligibleAll.Contains(id)).ToArray();
                classes = options.ClassId == "ALL"
                    ? eligibleAll
                    : classes.Where(id => eligibleAll.Contains(id)).ToArray();
            }
            else
            {
                batch.EligibleClasses = classes;
            }
            var sim = new RunSimulator();
            foreach (string classId in classes)
            {
                for (int i = 0; i < options.Count; i++)
                {
                    long seed = checked(options.Seed + i);
                    SimReport report;
                    try
                    {
                        report = sim.Run(options.ForRun(classId, seed, i));
                    }
                    catch (Exception ex)
                    {
                        report = new SimReport
                        {
                            ClassId = classId,
                            Seed = seed,
                            BaseSeed = options.Seed,
                            RunIndex = i,
                            Snapshot = options.Snapshot,
                            Policy = PolicyFactory.Resolve(options.Policy, classId),
                            Scope = options.Scope,
                            MaxFloor = options.MaxFloor,
                            MaxTurns = options.MaxTurns,
                            MaxActions = options.MaxActions,
                            Status = "Error",
                            Reason = ex.GetType().Name + ": " + ex.Message
                        };
                    }
                    batch.Runs.Add(report);
                    Console.WriteLine(report.Summary());
                }
            }
            return batch;
        }

        public int ExitCode
        {
            get
            {
                if (Runs.Any(r => r.Status != "ScopeCompleted" && r.Status != "RunVictory" && r.Status != "Defeat" && r.Status != "Stopped")) return 3;
                if (Runs.Any(r => r.Status == "Defeat")) return 1;
                if (Runs.Any(r => r.Status == "Stopped")) return 2;
                return 0;
            }
        }

        public string Totals()
        {
            int done = Runs.Count(r => r.Status == "ScopeCompleted" || r.Status == "RunVictory");
            int defeat = Runs.Count(r => r.Status == "Defeat");
            int stopped = Runs.Count(r => r.Status == "Stopped");
            int errors = Runs.Count - done - defeat - stopped;
            return "runs=" + Runs.Count + " completedOrVictory=" + done + " defeat=" + defeat + " stopped=" + stopped + " error=" + errors + " exit=" + ExitCode;
        }

        public void Write(string path)
        {
            var b = new StringBuilder();
            string effectivePolicy = string.IsNullOrEmpty(Policy) ? PolicyFactory.OfficialPolicy : Policy;
            string contentHash = Runs.Select(r => r.ContentHash).FirstOrDefault(h => !string.IsNullOrEmpty(h));
            string metaHash = Runs.Select(r => r.MetaHash).FirstOrDefault(h => !string.IsNullOrEmpty(h));
            b.Append("{\n");
            b.Append("  \"policy\": ").Append(Quote(effectivePolicy)).Append(",\n");
            b.Append("  \"policy_id\": ").Append(Quote(effectivePolicy)).Append(",\n");
            b.Append("  \"policy_role\": ").Append(Quote(PolicyFactory.RoleOf(effectivePolicy))).Append(",\n");
            b.Append("  \"policy_version\": ").Append(Quote(PolicyFactory.VersionOf(effectivePolicy))).Append(",\n");
            b.Append("  \"meta_snapshot\": ").Append(Quote(Snapshot)).Append(",\n");
            b.Append("  \"meta_snapshot_hash\": ").Append(Quote(metaHash)).Append(",\n");
            b.Append("  \"data_snapshot_hash\": ").Append(Quote(contentHash)).Append(",\n");
            b.Append("  \"implementation_id\": ").Append(Quote(SimReport.ImplementationId)).Append(",\n");
            b.Append("  \"run_seed_version\": ").Append(Quote("RUNSEED-ADD-INDEX-v1")).Append(",\n");
            b.Append("  \"game_rng_stream\": ").Append(Quote("CORE_GAME-v1")).Append(",\n");
            b.Append("  \"policy_rng_stream\": ").Append(Quote("BOT_POLICY-v1")).Append(",\n");
            b.Append("  \"base_seed\": ").Append(Quote(SeedStart.ToString(CultureInfo.InvariantCulture))).Append(",\n");
            b.Append("  \"paired\": false,\n");
            b.Append("  \"eligible_classes\": ");
            WriteStrings(b, EligibleClasses);
            b.Append(",\n  \"ineligible_classes\": ");
            WriteStrings(b, IneligibleClasses);
            b.Append(",\n  \"scope\": ").Append(Quote(Scope)).Append(",\n");
            b.Append("  \"maxFloor\": ").Append(MaxFloor.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            b.Append("  \"seedStart\": ").Append(SeedStart.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            b.Append("  \"count\": ").Append(Count.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            b.Append("  \"overwrite\": true,\n");
            b.Append("  \"runs\": [\n");
            for (int i = 0; i < Runs.Count; i++)
            {
                b.Append(Runs[i].ToJson().TrimEnd());
                if (i + 1 < Runs.Count) b.Append(',');
                b.Append('\n');
            }
            b.Append("  ],\n  \"classes\": [\n");
            var classes = Runs.Select(r => r.ClassId).Distinct().ToList();
            for (int i = 0; i < classes.Count; i++)
            {
                WriteClass(b, classes[i]);
                if (i + 1 < classes.Count) b.Append(',');
                b.Append('\n');
            }
            b.Append("  ],\n  \"profileTotal\": ");
            WriteProfileTotal(b);
            b.Append("\n}\n");
            File.WriteAllText(path, b.ToString(), new UTF8Encoding(false));
        }

        static void WriteStrings(StringBuilder b, string[] values)
        {
            b.Append('[');
            if (values != null)
            {
                for (int i = 0; i < values.Length; i++)
                {
                    if (i > 0) b.Append(", ");
                    b.Append(Quote(values[i]));
                }
            }
            b.Append(']');
        }

        void WriteProfileTotal(StringBuilder b)
        {
            int attempts = Runs.Count;
            int victories = Runs.Count(r => r.Status == "RunVictory");
            int defeats = Runs.Count(r => r.Status == "Defeat");
            int stopped = Runs.Count(r => r.Status == "Stopped");
            int completed = Runs.Count(r => r.Status == "ScopeCompleted");
            int errors = attempts - completed - victories - defeats - stopped;
            int valid = victories + defeats;
            int nonValidErrors = errors + stopped;
            bool clearApplicable = Scope == "floor" && MaxFloor == 5;
            double? clearRate = clearApplicable && valid > 0 ? (double)victories / valid : (double?)null;
            double? errorRate = attempts > 0 ? (double)nonValidErrors / attempts : (double?)null;
            b.Append("{\n");
            Field(b, "snapshot", Quote(Snapshot), true, 2);
            Field(b, "attempted", attempts.ToString(CultureInfo.InvariantCulture), true, 2);
            Field(b, "validResults", valid.ToString(CultureInfo.InvariantCulture), true, 2);
            Field(b, "victories", victories.ToString(CultureInfo.InvariantCulture), true, 2);
            Field(b, "defeats", defeats.ToString(CultureInfo.InvariantCulture), true, 2);
            Field(b, "stopped", stopped.ToString(CultureInfo.InvariantCulture), true, 2);
            Field(b, "errors", errors.ToString(CultureInfo.InvariantCulture), true, 2);
            Field(b, "errorRate", Num(errorRate), true, 2);
            Field(b, "runClearRate", Num(clearRate), false, 2);
            b.Append("  }");
        }

        public void WriteCsv(string path)
        {
            var b = new StringBuilder();
            bool metrics = Runs.Any(r => r.Metrics != null);
            b.Append("classId,runs,completed,completedRate,victories,runClearRate,defeats,stopped,errors,denominator,avgNodes,avgFloor,avgTurns,avgNetHp,avgEndHp,avgCardsPlayed,avgSacrifices,avgFusions,concentratedNode,reasons");
            if (metrics) b.Append(",sumSacrifices,sumFusions,sumAllyDeaths,sumAllySacrificeDeaths,sumEnemyDeaths,sumBurnDamage,sumPoisonDamage,sumExecuteKills,queueEmergencies,triggerDrops,actionLimits,cardPlays,sumDirectDamage,sumHeal,sumOverheal,sumTokenSummons,sumRevives,sumUnattributedDamage,cardDamage,sumChaliceTickDamage");
            b.Append('\n');
            foreach (string classId in Runs.Select(r => r.ClassId).Distinct())
            {
                var row = Aggregate(classId);
                b.Append(string.Join(",",
                    row.ClassId,
                    row.Runs.ToString(CultureInfo.InvariantCulture),
                    row.Completed.ToString(CultureInfo.InvariantCulture),
                    CsvNum(row.CompletedRate),
                    row.Victories.ToString(CultureInfo.InvariantCulture),
                    CsvNum(row.RunClearRate),
                    row.Defeats.ToString(CultureInfo.InvariantCulture),
                    row.Stopped.ToString(CultureInfo.InvariantCulture),
                    row.Errors.ToString(CultureInfo.InvariantCulture),
                    row.Runs.ToString(CultureInfo.InvariantCulture),
                    CsvNum(row.AvgNodes),
                    CsvNum(row.AvgFloor),
                    CsvNum(row.AvgTurns),
                    CsvNum(row.AvgNetHp),
                    CsvNum(row.AvgEndHp),
                    CsvNum(row.AvgCards),
                    CsvNum(row.AvgSacrifices),
                    CsvNum(row.AvgFusions),
                    CsvText(row.ConcentratedNode),
                    CsvText(row.ReasonText)));
                if (metrics) b.Append(',').Append(MetricsCsv(classId));
                b.Append('\n');
            }
            File.WriteAllText(path, b.ToString(), new UTF8Encoding(false));
        }

        string MetricsCsv(string classId)
        {
            var rows = Runs.Where(r => r.ClassId == classId && r.Metrics != null).SelectMany(r => r.Metrics.Battles).ToList();
            var cards = new SortedDictionary<string, int>(StringComparer.Ordinal);
            foreach (var row in rows)
            {
                if (!row.CardPlaysKnown) continue;
                foreach (var pair in row.Played)
                {
                    int n;
                    cards.TryGetValue(pair.Key, out n);
                    cards[pair.Key] = n + pair.Value;
                }
            }
            string cardText = string.Join(";", cards.Select(p => p.Key + ":" + p.Value.ToString(CultureInfo.InvariantCulture)));
            var dealt = new SortedDictionary<string, int>(StringComparer.Ordinal);
            foreach (var row in rows)
            {
                foreach (var pair in row.CardDamage)
                {
                    int n;
                    dealt.TryGetValue(pair.Key, out n);
                    dealt[pair.Key] = n + pair.Value;
                }
            }
            string dealtText = string.Join(";", dealt.Select(p => p.Key + ":" + p.Value.ToString(CultureInfo.InvariantCulture)));
            return string.Join(",",
                rows.Sum(r => r.Sacrifices).ToString(CultureInfo.InvariantCulture),
                rows.Sum(r => r.Fusions).ToString(CultureInfo.InvariantCulture),
                rows.Sum(r => r.AllyDeaths).ToString(CultureInfo.InvariantCulture),
                rows.Sum(r => r.AllySacrificeDeaths).ToString(CultureInfo.InvariantCulture),
                rows.Sum(r => r.EnemyDeaths).ToString(CultureInfo.InvariantCulture),
                rows.Sum(r => r.BurnDamage).ToString(CultureInfo.InvariantCulture),
                rows.Sum(r => r.PoisonDamage).ToString(CultureInfo.InvariantCulture),
                rows.Sum(r => r.ExecuteKills).ToString(CultureInfo.InvariantCulture),
                rows.Count(r => r.QueueEmergency).ToString(CultureInfo.InvariantCulture),
                rows.Count(r => r.TriggerDropped).ToString(CultureInfo.InvariantCulture),
                rows.Count(r => r.ActionLimit).ToString(CultureInfo.InvariantCulture),
                CsvText(cardText),
                rows.Sum(r => r.PlayerDirectDamage).ToString(CultureInfo.InvariantCulture),
                rows.Sum(r => r.PlayerHeal).ToString(CultureInfo.InvariantCulture),
                rows.Sum(r => r.PlayerOverheal).ToString(CultureInfo.InvariantCulture),
                rows.Sum(r => r.TokenSummons).ToString(CultureInfo.InvariantCulture),
                rows.Sum(r => r.Revives).ToString(CultureInfo.InvariantCulture),
                rows.Sum(r => r.UnattributedDamage).ToString(CultureInfo.InvariantCulture),
                CsvText(dealtText),
                rows.Sum(r => r.ChaliceTickDamage).ToString(CultureInfo.InvariantCulture));
        }

        void WriteClass(StringBuilder b, string classId)
        {
            var row = Aggregate(classId);
            b.Append("    {\n");
            Field(b, "classId", Quote(row.ClassId), true);
            Field(b, "runs", row.Runs.ToString(CultureInfo.InvariantCulture), true);
            Field(b, "completed", row.Completed.ToString(CultureInfo.InvariantCulture), true);
            Field(b, "completedRate", Num(row.CompletedRate), true);
            Field(b, "victories", row.Victories.ToString(CultureInfo.InvariantCulture), true);
            Field(b, "validResults", (row.Victories + row.Defeats).ToString(CultureInfo.InvariantCulture), true);
            Field(b, "errorRate", Num(row.Runs == 0 ? (double?)null : (double)(row.Errors + row.Stopped) / row.Runs), true);
            Field(b, "runClearRate", Num(row.RunClearRate), true);
            Field(b, "defeats", row.Defeats.ToString(CultureInfo.InvariantCulture), true);
            Field(b, "stopped", row.Stopped.ToString(CultureInfo.InvariantCulture), true);
            Field(b, "errors", row.Errors.ToString(CultureInfo.InvariantCulture), true);
            Field(b, "denominator", row.Runs.ToString(CultureInfo.InvariantCulture), true);
            b.Append("      \"assessment\": {\n");
            WriteAssessment(b, row);
            b.Append("      },\n");
            Field(b, "avgNodes", Num(row.AvgNodes), true);
            Field(b, "avgFloor", Num(row.AvgFloor), true);
            Field(b, "avgTurns", Num(row.AvgTurns), true);
            Field(b, "battleCount", row.BattleCount.ToString(CultureInfo.InvariantCulture), true);
            Field(b, "avgNetHp", Num(row.AvgNetHp), true);
            Field(b, "avgEndHp", Num(row.AvgEndHp), true);
            Field(b, "avgCardsPlayed", Num(row.AvgCards), true);
            Field(b, "avgSacrifices", Num(row.AvgSacrifices), true);
            Field(b, "avgFusions", Num(row.AvgFusions), true);
            b.Append("      \"hpLossByKind\": {\n");
            var kinds = new[] { ("Battle", 2, 4), ("Elite", 6, 10), ("Boss", 10, 15), ("Forced", 2, 4) };
            for (int i = 0; i < kinds.Length; i++)
            {
                var (name, min, max) = kinds[i];
                var matchingRuns = Runs.Where(r => r.ClassId == classId).ToArray();
                var samples = matchingRuns.SelectMany(r => r.Battles)
                    .Where(battle => battle.Kind == name && battle.HpLossEligible).ToArray();
                int fromErrorRuns = matchingRuns.Where(r => r.ExitCode == 3)
                    .SelectMany(r => r.Battles).Count(battle => battle.Kind == name && battle.HpLossEligible);
                int fromValidRuns = matchingRuns.Where(r => r.Status == "RunVictory" || r.Status == "Defeat")
                    .SelectMany(r => r.Battles).Count(battle => battle.Kind == name && battle.HpLossEligible);
                var wins = samples.Where(battle => battle.CombatOutcome == "Victory").ToArray();
                var losses = samples.Where(battle => battle.CombatOutcome == "Defeat").ToArray();
                string Average(BattleRecord[] records, Func<BattleRecord, int> value) =>
                    Num(records.Length == 0 ? (double?)null : records.Average(value));
                b.Append("        ").Append(Quote(name)).Append(": {\n");
                Field(b, "samples", samples.Length.ToString(CultureInfo.InvariantCulture), true, 5);
                Field(b, "samplesFromValidRuns", fromValidRuns.ToString(CultureInfo.InvariantCulture), true, 5);
                Field(b, "samplesFromErrorRuns", fromErrorRuns.ToString(CultureInfo.InvariantCulture), true, 5);
                Field(b, "wins", wins.Length.ToString(CultureInfo.InvariantCulture), true, 5);
                Field(b, "losses", losses.Length.ToString(CultureInfo.InvariantCulture), true, 5);
                Field(b, "netHpLossTotal", samples.Sum(x => x.NetHpLoss).ToString(CultureInfo.InvariantCulture), true, 5);
                Field(b, "netHpLossMean", Average(samples, x => x.NetHpLoss), true, 5);
                Field(b, "winMean", Average(wins, x => x.NetHpLoss), true, 5);
                Field(b, "lossMean", Average(losses, x => x.NetHpLoss), true, 5);
                Field(b, "damageTotal", samples.Sum(x => x.ActualHpDamage).ToString(CultureInfo.InvariantCulture), true, 5);
                Field(b, "damageMean", Average(samples, x => x.ActualHpDamage), true, 5);
                Field(b, "healTotal", samples.Sum(x => x.ActualHpHeal).ToString(CultureInfo.InvariantCulture), true, 5);
                Field(b, "healMean", Average(samples, x => x.ActualHpHeal), true, 5);
                Field(b, "hpCostTotal", samples.Sum(x => x.HpCost).ToString(CultureInfo.InvariantCulture), true, 5);
                Field(b, "maxHpChangeTotal", samples.Sum(x => x.MaxHpChange).ToString(CultureInfo.InvariantCulture), true, 5);
                Field(b, "targetMin", min.ToString(CultureInfo.InvariantCulture), true, 5);
                Field(b, "targetMax", max.ToString(CultureInfo.InvariantCulture), false, 5);
                b.Append(i + 1 == kinds.Length ? "        }\n" : "        },\n");
            }
            b.Append("      },\n");
            b.Append("      \"defeatNodes\": {");
            WriteMap(b, row.DefeatNodes);
            b.Append("},\n      \"reasons\": {");
            WriteMap(b, row.Reasons);
            b.Append("},\n      \"flags\": {\n");
            Field(b, "policy", Quote(string.IsNullOrEmpty(Policy) ? PolicyFactory.OfficialPolicy : Policy), true, 4);
            Field(b, "longBattles", row.LongBattles.ToString(CultureInfo.InvariantCulture), true, 4);
            Field(b, "coreTurnLimitDefeats", row.CoreTurnLimits.ToString(CultureInfo.InvariantCulture), true, 4);
            Field(b, "actionBudgetStops", row.ActionBudgets.ToString(CultureInfo.InvariantCulture), true, 4);
            Field(b, "concentratedNode", Quote(row.ConcentratedNode), true, 4);
            Field(b, "otkBattles", row.OtkBattles.ToString(CultureInfo.InvariantCulture), true, 4);
            Field(b, "netHpIsNotDamage", "true", true, 4);
            Field(b, "hpLossFlag", "null", true, 4);
            Field(b, "cardContribution", "null", true, 4);
            Field(b, "statusDamage", "null", true, 4);
            Field(b, "infiniteLoop", "null", true, 4);
            var measuredRuns = Runs.Where(r => r.ClassId == classId && r.Metrics != null).ToList();
            bool measured = measuredRuns.Count > 0;
            Field(b, "runClear", Quote(row.RunClearBand), false, 4);
            b.Append("      }");
            if (measured)
            {
                b.Append(",\n      \"measured\": ");
                AppendMeasured(b, measuredRuns);
            }
            b.Append("\n    }");
        }

        void WriteAssessment(StringBuilder b, ClassRow row)
        {
            string effectivePolicy = string.IsNullOrEmpty(Policy) ? PolicyFactory.OfficialPolicy : Policy;
            bool applicable = Scope == "floor" && MaxFloor == 5;
            int nonValid = row.Errors + row.Stopped;
            int valid = row.Victories + row.Defeats;
            var assessment = Assess(row.Runs, row.Victories, row.Defeats, nonValid);
            bool isOfficialMeasurement = applicable && PolicyFactory.IsOfficial(effectivePolicy) && Snapshot == "M2" && row.Runs >= 1000;
            bool isSmokeOnly = row.Runs < 1000;
            string decision = applicable ? assessment.Decision : "NotApplicable";
            string officialVerdict = isOfficialMeasurement ? assessment.Decision : "NotOfficialSample";
            int additional = !applicable ? 0 : (row.Runs < 1000 ? 1000 - row.Runs : assessment.Additional);
            bool needsMore = applicable && additional > 0;
            Field(b, "applicable", applicable ? "true" : "false", true, 4);
            Field(b, "isOfficialMeasurement", isOfficialMeasurement ? "true" : "false", true, 4);
            Field(b, "isSmokeOnly", isSmokeOnly ? "true" : "false", true, 4);
            Field(b, "initialSampleTarget", "1000", true, 4);
            Field(b, "maxSampleTarget", "4000", true, 4);
            Field(b, "targetMin", "0.3", true, 4);
            Field(b, "targetMax", "0.45", true, 4);
            Field(b, "attempts", row.Runs.ToString(CultureInfo.InvariantCulture), true, 4);
            Field(b, "validRuns", valid.ToString(CultureInfo.InvariantCulture), true, 4);
            Field(b, "victories", row.Victories.ToString(CultureInfo.InvariantCulture), true, 4);
            Field(b, "defeats", row.Defeats.ToString(CultureInfo.InvariantCulture), true, 4);
            Field(b, "errors", nonValid.ToString(CultureInfo.InvariantCulture), true, 4);
            Field(b, "errorRate", Num(row.Runs == 0 ? (double?)null : (double)nonValid / row.Runs), true, 4);
            Field(b, "clearRate", Num(applicable ? assessment.Rate : (double?)null), true, 4);
            Field(b, "wilsonLower", Num(applicable ? assessment.Lower : (double?)null), true, 4);
            Field(b, "wilsonUpper", Num(applicable ? assessment.Upper : (double?)null), true, 4);
            Field(b, "decision", Quote(decision), true, 4);
            Field(b, "officialVerdict", Quote(officialVerdict), true, 4);
            Field(b, "needsMoreSamples", needsMore ? "true" : "false", true, 4);
            Field(b, "additionalSamples", additional.ToString(CultureInfo.InvariantCulture), false, 4);
        }

        static void AppendMeasured(StringBuilder b, List<SimReport> runs)
        {
            var battles = runs.SelectMany(r => r.Metrics.Battles).ToList();
            var cards = new SortedDictionary<string, int>(StringComparer.Ordinal);
            var floors = new List<string>();
            var floorDirect = new Dictionary<string, int>();
            var floorHeal = new Dictionary<string, int>();
            var floorOver = new Dictionary<string, int>();
            var nodes = new List<string>();
            var nodeDirect = new Dictionary<string, int>();
            var nodeHeal = new Dictionary<string, int>();
            var nodeOver = new Dictionary<string, int>();
            foreach (var battle in battles)
            {
                foreach (var pair in battle.CardDamage)
                {
                    int n;
                    cards.TryGetValue(pair.Key, out n);
                    cards[pair.Key] = n + pair.Value;
                }
                string floor = battle.Floor.ToString(CultureInfo.InvariantCulture);
                AddGroup(floors, floorDirect, floorHeal, floorOver, floor, battle);
                string node = "F" + floor + "-N" + battle.Node.ToString(CultureInfo.InvariantCulture);
                AddGroup(nodes, nodeDirect, nodeHeal, nodeOver, node, battle);
            }
            b.Append("{\n");
            Field(b, "directDamage", battles.Sum(x => x.PlayerDirectDamage).ToString(CultureInfo.InvariantCulture), true, 4);
            Field(b, "chaliceTickDamage", battles.Sum(x => x.ChaliceTickDamage).ToString(CultureInfo.InvariantCulture), true, 4);
            Field(b, "heal", battles.Sum(x => x.PlayerHeal).ToString(CultureInfo.InvariantCulture), true, 4);
            Field(b, "overheal", battles.Sum(x => x.PlayerOverheal).ToString(CultureInfo.InvariantCulture), true, 4);
            Field(b, "tokenSummons", battles.Sum(x => x.TokenSummons).ToString(CultureInfo.InvariantCulture), true, 4);
            Field(b, "revives", battles.Sum(x => x.Revives).ToString(CultureInfo.InvariantCulture), true, 4);
            Field(b, "unattributedDamage", battles.Sum(x => x.UnattributedDamage).ToString(CultureInfo.InvariantCulture), true, 4);
            b.Append("        \"cardDamage\": {");
            WriteMap(b, cards);
            b.Append("},\n        \"floors\": {");
            WriteGroup(b, floors, floorDirect, floorHeal, floorOver);
            b.Append("},\n        \"nodes\": {");
            WriteGroup(b, nodes, nodeDirect, nodeHeal, nodeOver);
            b.Append("}\n      }");
        }

        static void AddGroup(List<string> order, Dictionary<string, int> direct, Dictionary<string, int> heal, Dictionary<string, int> over, string key, BattleMetrics battle)
        {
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

        static void WriteGroup(StringBuilder b, List<string> order, Dictionary<string, int> direct, Dictionary<string, int> heal, Dictionary<string, int> over)
        {
            bool first = true;
            foreach (string key in order)
            {
                if (!first) b.Append(", ");
                first = false;
                b.Append(Quote(key)).Append(": {\"directDamage\": ")
                    .Append(direct[key].ToString(CultureInfo.InvariantCulture))
                    .Append(", \"heal\": ").Append(heal[key].ToString(CultureInfo.InvariantCulture))
                    .Append(", \"overheal\": ").Append(over[key].ToString(CultureInfo.InvariantCulture))
                    .Append('}');
            }
        }

        internal static (double? Rate, double? Lower, double? Upper, string Decision, int Additional) Assess(
            int attempts, int victories, int defeats, int errors)
        {
            int valid = victories + defeats;
            if (valid == 0) return (null, null, null, "Invalid", 0);
            double rate = (double)victories / valid;
            const double z = 1.959963984540054;
            double adjustment = z * z / valid;
            double center = (rate + adjustment / 2) / (1 + adjustment);
            double radius = z * Math.Sqrt((rate * (1 - rate) + adjustment / 4) / valid) / (1 + adjustment);
            double lower = Math.Max(0, center - radius);
            double upper = Math.Min(1, center + radius);
            string decision = 100L * errors > attempts ? "Invalid"
                : upper < .30 ? "NoGo Low"
                : lower > .45 ? "NoGo High"
                : lower >= .30 && upper <= .45 ? "Go"
                : "Inconclusive";
            int additional = decision == "Inconclusive" ? Math.Max(0, Math.Min(1000, 4000 - attempts)) : 0;
            return (rate, lower, upper, decision, additional);
        }

        ClassRow Aggregate(string classId)
        {
            var runs = Runs.Where(r => r.ClassId == classId).ToList();
            var battles = runs.SelectMany(r => r.Battles).ToList();
            var defeats = battles.Where(b => b.Outcome == "Defeat").ToList();
            var nodes = new SortedDictionary<string, int>(StringComparer.Ordinal);
            foreach (var battle in defeats)
            {
                string key = "F" + battle.Floor.ToString(CultureInfo.InvariantCulture) + "-N" + battle.Node.ToString(CultureInfo.InvariantCulture);
                int n;
                nodes.TryGetValue(key, out n);
                nodes[key] = n + 1;
            }
            string concentrated = null;
            if (defeats.Count >= 2)
            {
                var top = nodes.OrderByDescending(p => p.Value).ThenBy(p => p.Key, StringComparer.Ordinal).First();
                if (top.Value * 2 >= defeats.Count) concentrated = top.Key;
            }
            var reasons = new SortedDictionary<string, int>(StringComparer.Ordinal);
            foreach (var run in runs)
            {
                if (run.Status != "Defeat" && run.Status != "Stopped" && run.Status != "Error") continue;
                string key = run.Reason ?? run.Status;
                int n;
                reasons.TryGetValue(key, out n);
                reasons[key] = n + 1;
            }
            bool clearApplicable = Scope == "floor" && MaxFloor == 5;
            int victories = runs.Count(r => r.Status == "RunVictory");
            int valid = victories + runs.Count(r => r.Status == "Defeat");
            double? clearRate = clearApplicable && valid > 0 ? (double)victories / valid : (double?)null;
            string band = null;
            if (clearRate.HasValue)
            {
                if (clearRate.Value < 0.30) band = "low";
                else if (clearRate.Value > 0.45) band = "high";
                else band = "inside";
            }
            return new ClassRow
            {
                ClassId = classId,
                Runs = runs.Count,
                Completed = runs.Count(r => r.Status == "ScopeCompleted"),
                Victories = victories,
                Defeats = runs.Count(r => r.Status == "Defeat"),
                Stopped = runs.Count(r => r.Status == "Stopped"),
                Errors = runs.Count(r => r.Status != "ScopeCompleted" && r.Status != "RunVictory" && r.Status != "Defeat" && r.Status != "Stopped"),
                CompletedRate = runs.Count == 0 ? 0 : (double)runs.Count(r => r.Status == "ScopeCompleted") / runs.Count,
                RunClearRate = clearRate,
                RunClearBand = band,
                AvgNodes = runs.Count == 0 ? 0 : runs.Average(r => (double)r.Run.NodesCompleted),
                AvgFloor = runs.Count == 0 ? 0 : runs.Average(r => (double)r.Run.FloorReached),
                AvgTurns = battles.Count == 0 ? (double?)null : battles.Average(b => (double)b.Turns),
                AvgNetHp = battles.Count == 0 ? (double?)null : battles.Average(b => (double)b.NetHp),
                AvgEndHp = runs.Count == 0 ? 0 : runs.Average(r => (double)r.Run.Hp),
                AvgCards = runs.Count == 0 ? 0 : runs.Average(r => (double)r.Battles.Sum(b => b.CardsPlayed)),
                AvgSacrifices = runs.Count == 0 ? 0 : runs.Average(r => (double)r.Battles.Sum(b => b.SacrificeCount)),
                AvgFusions = runs.Count == 0 ? 0 : runs.Average(r => (double)r.Battles.Sum(b => b.FusionCount)),
                BattleCount = battles.Count,
                LongBattles = battles.Count(b => b.Turns > 10),
                CoreTurnLimits = runs.Count(r => r.Reason == "CoreTurnLimit"),
                ActionBudgets = runs.Count(r => r.Reason == "ActionBudget"),
                OtkBattles = battles.Count(b => b.Outcome == "Victory" && b.Turns <= 1),
                ConcentratedNode = concentrated,
                DefeatNodes = nodes,
                Reasons = reasons,
                ReasonText = string.Join(";", reasons.Select(p => p.Key + "=" + p.Value.ToString(CultureInfo.InvariantCulture)))
            };
        }

        static void WriteMap(StringBuilder b, IDictionary<string, int> map)
        {
            bool first = true;
            foreach (var pair in map)
            {
                if (!first) b.Append(", ");
                first = false;
                b.Append(Quote(pair.Key)).Append(": ").Append(pair.Value.ToString(CultureInfo.InvariantCulture));
            }
        }

        static void Field(StringBuilder b, string name, string json, bool comma, int indent = 3)
        {
            b.Append(' ', indent * 2);
            b.Append('"').Append(name).Append("\": ").Append(json);
            if (comma) b.Append(',');
            b.Append('\n');
        }

        static string Num(double? value)
        {
            if (!value.HasValue) return "null";
            return value.Value.ToString("0.####", CultureInfo.InvariantCulture);
        }

        static string CsvNum(double? value)
        {
            return value.HasValue ? value.Value.ToString("0.####", CultureInfo.InvariantCulture) : "";
        }

        static string CsvText(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            if (value.IndexOfAny(new[] { ',', '"', '\n', '\r' }) < 0) return value;
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }

        static string Quote(string value)
        {
            if (value == null) return "null";
            return "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        }

        sealed class ClassRow
        {
            public string ClassId;
            public int Runs;
            public int Completed;
            public int Victories;
            public int Defeats;
            public int Stopped;
            public int Errors;
            public double CompletedRate;
            public double? RunClearRate;
            public string RunClearBand;
            public double AvgNodes;
            public double AvgFloor;
            public double? AvgTurns;
            public double? AvgNetHp;
            public double AvgEndHp;
            public double AvgCards;
            public double AvgSacrifices;
            public double AvgFusions;
            public int BattleCount;
            public int LongBattles;
            public int CoreTurnLimits;
            public int ActionBudgets;
            public int OtkBattles;
            public string ConcentratedNode;
            public SortedDictionary<string, int> DefeatNodes;
            public SortedDictionary<string, int> Reasons;
            public string ReasonText;
        }
    }
}
