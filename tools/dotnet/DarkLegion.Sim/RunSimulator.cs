using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    /// <summary>
    /// 5층 런을 코어 API로 진행한다. 정책은 nec-bot이고, 보상은 0번, 이벤트는 3번이다.
    /// 상점은 입장 뒤 구매 없이 나가고, 성소는 무료 융합권 수령이다.
    /// </summary>
    public sealed class RunSimulator
    {
        public const string PolicyName = "nec-bot";

        public static readonly string[] AllFiveClasses = { "NEC", "ELE", "BEA", "HOL", "NEU" };

        public static bool IsValidSnapshot(string snapshot)
        {
            switch (snapshot)
            {
                case "M0":
                case "M1-ELE":
                case "M1-RARE":
                case "M1-BEA":
                case "M1-HOL":
                case "M2":
                    return true;
                default:
                    return false;
            }
        }

        public static string[] EligibleClassesFor(string snapshot)
        {
            var meta = CreateSnapshot(snapshot);
            return AllFiveClasses.Where(id => id == "NEC" || meta.UnlockedClasses.Contains(id)).ToArray();
        }

        internal static MetaSaveDTO CreateSnapshot(string snapshot)
        {
            var meta = MetaSaveDTO.New();
            switch (snapshot)
            {
                case "M2":
                    meta.UnlockedClasses.Add("NEU");
                    meta.UnlockedCards.Add("UNL_CARD_LEG");
                    goto case "M1-HOL";
                case "M1-HOL":
                    meta.UnlockedClasses.Add("HOL");
                    goto case "M1-BEA";
                case "M1-BEA":
                    meta.UnlockedClasses.Add("BEA");
                    meta.UnlockedClasses.Add("ELE");
                    goto case "M1-RARE";
                case "M1-RARE":
                    meta.UnlockedCards.Add("UNL_CARD_RARE_T1");
                    break;
                case "M1-ELE":
                    meta.UnlockedClasses.Add("ELE");
                    break;
                case "M0":
                    break;
                default:
                    throw new ArgumentException("Unknown snapshot: " + snapshot, nameof(snapshot));
            }
            return meta;
        }

        public SimReport Run(SimOptions options)
        {
            var startedAt = DateTime.UtcNow;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var report = new SimReport
            {
                ClassId = options.ClassId,
                Snapshot = options.Snapshot,
                RunIndex = options.RunIndex,
                Seed = options.Seed,
                BaseSeed = options.BaseSeed ?? (options.Seed - options.RunIndex),
                Policy = PolicyFactory.Resolve(string.IsNullOrEmpty(options.Policy) ? PolicyName : options.Policy, options.ClassId),
                Scope = options.Scope,
                MaxFloor = options.MaxFloor,
                MaxTurns = options.MaxTurns,
                MaxActions = options.MaxActions,
                MetricsEnabled = options.Metrics,
                Metrics = options.Metrics ? new SimMetrics() : null
            };
            string directory = null;
            try
            {
                directory = Path.Combine(Path.GetTempPath(), "dl-sim-" + Guid.NewGuid().ToString("N"));
                if (SimOptions.IsProtected(directory) || IsInside(options.OutputPath, directory))
                {
                    report.Status = "Error";
                    report.Reason = "TempPathRejected";
                    report.ChoiceTrace.Add(new TraceEntry { Kind = "error", Action = "init", Outcome = report.Status, Reason = report.Reason });
                    return report;
                }
                Directory.CreateDirectory(directory);
                var data = DesignDataFiles.Load(out report.ContentHash);
                var store = new SaveFileStore(directory, data);
                var meta = options.Snapshot == null ? MetaSaveDTO.New() : CreateSnapshot(options.Snapshot);
                if (options.Snapshot != null && options.ClassId != "NEC" && !meta.UnlockedClasses.Contains(options.ClassId))
                {
                    report.MetaHash = DesignDataFiles.Hash(MetaSaveJson.Write(meta));
                    report.Status = "Error";
                    report.Reason = "invalid_scenario";
                    report.ChoiceTrace.Add(new TraceEntry { Kind = "error", Action = "eligibility", ResultId = options.ClassId, Outcome = report.Status, Reason = report.Reason });
                    return report;
                }
                if (options.Snapshot == null && options.ClassId != "NEC") meta.UnlockedClasses.Add(options.ClassId);
                report.MetaHash = DesignDataFiles.Hash(MetaSaveJson.Write(meta));
                RunState run = ClassSelectionFlow.StartNewRun("SIM-RUN", options.Seed, options.ClassId, meta);
                if (!store.SaveRun(RunSave.Capture(run, RunSavePhase.Map)))
                    return Fail(report, run, "Error", "SaveFailed");
                run = store.RestoreRun(store.LoadRun());
                var startCards = run.Deck.Select(c => c.CardId).ToList();
                var startRelics = run.Relics.ToList();
                var policy = PolicyFactory.Create(options.Policy, options.ClassId, options.Seed);
                report.Policy = policy.Name;
                int steps = 0;
                while (report.Status == null)
                {
                    if (++steps > 50) return Fail(report, run, "Error", "LoopGuard");
                    if (run.Outcome == RunOutcome.Victory) return Finish(report, run, startCards, startRelics, "RunVictory", null);
                    if (run.Outcome == RunOutcome.Defeat) return Finish(report, run, startCards, startRelics, "Defeat", "RulesDefeat");
                    if (run.Outcome != RunOutcome.InProgress) return Fail(report, run, "Error", run.Outcome.ToString());
                    if (run.Floor > options.MaxFloor || (options.Scope == "battle" && steps > 1))
                        return Finish(report, run, startCards, startRelics, "ScopeCompleted", null);

                    string stopStatus;
                    string stopReason;
                    run = Advance(options, data, store, policy, run, report, out stopStatus, out stopReason);
                    if (stopStatus != null) return Finish(report, run, startCards, startRelics, stopStatus, stopReason);
                }
            }
            catch (Exception ex)
            {
                if (report.Status == null)
                {
                    report.Status = "Error";
                    report.Reason = ex.GetType().Name + ": " + ex.Message;
                    report.ChoiceTrace.Add(new TraceEntry { Kind = "error", Action = "exception", Outcome = report.Status, Reason = report.Reason });
                }
            }
            finally
            {
                watch.Stop();
                report.RuntimeMetadata = new RunRuntimeMetadata
                {
                    StartedAtUtc = startedAt.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
                    DurationMs = watch.ElapsedMilliseconds
                };
                if (directory != null && Directory.Exists(directory))
                {
                    try { Directory.Delete(directory, true); }
                    catch (Exception) { }
                }
            }
            if (report.Status == null)
            {
                report.Status = "Error";
                report.Reason = "NoResult";
                report.ChoiceTrace.Add(new TraceEntry { Kind = "error", Action = "run_end", Outcome = report.Status, Reason = report.Reason });
            }
            return report;
        }

        static RunState Advance(SimOptions options, GameDataLoadResult data, SaveFileStore store, IBattlePolicy policy, RunState run, SimReport report, out string status, out string reason)
        {
            status = null;
            reason = null;
            NodeKind kind = RunMap.KindOf(run);
            report.ChoiceTrace.Add(new TraceEntry { Kind = "node_enter", Floor = run.Floor, Node = run.Node, NodeId = run.CurrentNodeId, Action = kind.ToString() });
            if (options.Verbose)
                Console.WriteLine(run.CurrentNodeId + " " + kind + " hp=" + run.CurrentHp + " gold=" + run.Gold);
            var map = new RunMapSession(run, data);
            if (!map.CanEnter(run.Floor, run.Node))
            {
                status = "Error";
                reason = "CannotEnter";
                report.ChoiceTrace.Add(new TraceEntry { Kind = "error", Floor = run.Floor, Node = run.Node, NodeId = run.CurrentNodeId, Action = "node_enter", Outcome = status, Reason = reason });
                return run;
            }
            if (RunMapSession.IsBattleKind(kind))
                return Battle(options, data, store, policy, run, map, kind, report, out status, out reason);
            if (kind == NodeKind.Event)
                return Event(options, data, store, policy, run, map, report, out status, out reason);
            if (kind == NodeKind.Rest)
                return Rest(data, store, policy, run, map, report, out status, out reason);
            if (kind == NodeKind.Shop)
                return Shop(options, data, store, policy, run, report, out status, out reason);
            if (kind == NodeKind.Sanctuary)
                return Sanctuary(options, store, run, report, out status, out reason);
            status = "Stopped";
            reason = "UnsupportedNode:" + kind;
            report.ChoiceTrace.Add(new TraceEntry { Kind = "error", Floor = run.Floor, Node = run.Node, NodeId = run.CurrentNodeId, Action = "node_enter", Outcome = status, Reason = reason });
            return run;
        }

        static RunState Battle(SimOptions options, GameDataLoadResult data, SaveFileStore store, IBattlePolicy policy, RunState run, RunMapSession map, NodeKind kind, SimReport report, out string status, out string reason)
        {
            status = null;
            reason = null;
            run = MapActions.UseMapConsumables(store, data, policy, run, report.ChoiceTrace);
            // 소모품은 저장을 복원해 새 RunState를 만든다. 맵이 옛 객체를 들고 있으면 전투는 그 객체에서 죽고, 기록은 회복된 객체의 HP를 읽어 RulesDefeat가 된다.
            if (!ReferenceEquals(run, map.Run))
            {
                map = new RunMapSession(run, data);
                if (!map.CanEnter(run.Floor, run.Node))
                {
                    status = "Error";
                    reason = "CannotEnter";
                    report.ChoiceTrace.Add(new TraceEntry { Kind = "error", Floor = run.Floor, Node = run.Node, NodeId = run.CurrentNodeId, Action = "battle_enter", Outcome = status, Reason = reason });
                    return run;
                }
            }
            if (!store.SaveRun(RunSave.Capture(run, RunSavePhase.BattleEntry)))
            {
                status = "Error";
                reason = "SaveFailed";
                report.ChoiceTrace.Add(new TraceEntry { Kind = "error", Floor = run.Floor, Node = run.Node, NodeId = run.CurrentNodeId, Action = "battle_save", Outcome = status, Reason = reason });
                return run;
            }
            return Play(options, data, store, policy, run, map, map.EnterBattle(), kind, report, out status, out reason);
        }

        static RunState Play(SimOptions options, GameDataLoadResult data, SaveFileStore store, IBattlePolicy policy, RunState run, RunMapSession map, BattleScreenSession session, NodeKind kind, SimReport report, out string status, out string reason)
        {
            status = null;
            reason = null;
            policy.BeginBattle();
            int floor = run.Floor;
            int node = run.Node;
            string nodeId = RunState.NodeId(floor, node);
            var battle = session.Context;
            int hpStart = battle.MetaEntryHp >= 0 ? battle.MetaEntryHp : run.CurrentHp;
            int maxHpStart = battle.MetaEntryMaxHp > 0 ? battle.MetaEntryMaxHp : run.MaxHp;
            bool forced = kind == NodeKind.Battle && RunMap.KindOf(run) == NodeKind.Event;
            report.ChoiceTrace.Add(new TraceEntry { Kind = "battle_start", Floor = floor, Node = node, NodeId = nodeId, Action = forced ? "Forced" : kind.ToString() });
            var heuristic = policy as HeuristicPolicy;
            if (heuristic != null)
            {
                heuristic.TraceSink = entry =>
                {
                    entry.Floor = floor;
                    entry.Node = node;
                    entry.NodeId = nodeId;
                    report.ChoiceTrace.Add(entry);
                };
            }
            BattleWatch watch = options.Metrics ? BattleWatch.Attach(battle) : null;
            void Record(string rewardCard, string rewardRelic, string stopReason, int? settledHp = null)
            {
                AddBattle(report, battle, kind, floor, node, hpStart, maxHpStart, rewardCard, rewardRelic, stopReason, settledHp, forced);
                report.ChoiceTrace.Add(new TraceEntry
                {
                    Kind = "battle_end",
                    Floor = floor,
                    Node = node,
                    NodeId = nodeId,
                    Turn = battle.Turn,
                    Action = forced ? "Forced" : kind.ToString(),
                    Outcome = stopReason == null ? battle.Outcome.ToString() : "None",
                    Reason = stopReason
                });
                if (report.Metrics == null) return;
                var source = watch ?? new BattleWatch();
                report.Metrics.Battles.Add(source.Capture(battle, policy, floor, node, hpStart, settledHp));
            }
            try
            {
            int spins = 0;
            while (battle.Outcome == BattleOutcome.None)
            {
                if (++spins > BattleLimits.MaxTurnCount + 2)
                {
                    Record(null, null, "LoopGuard");
                    status = "Error";
                    reason = "LoopGuard";
                    return run;
                }
                if (battle.Turn > options.MaxTurns)
                {
                    Record(null, null, "TurnBudget");
                    status = "Stopped";
                    reason = "TurnBudget";
                    return run;
                }
                report.ChoiceTrace.Add(new TraceEntry { Kind = "turn_start", Floor = floor, Node = node, NodeId = nodeId, Turn = battle.Turn });
                policy.PlayMainPhase(battle, options.MaxActions);
                if (battle.Queue.EmergencyStopped)
                {
                    battle.EvaluateOutcome();
                    Record(null, null, "QueueEmergency");
                    status = "Error";
                    reason = "simulation_error";
                    return run;
                }
                if (watch != null && policy.HitActionLimit) watch.ActionLimit = true;
                if (battle.State == BattleState.WaitingReplace || battle.State == BattleState.WaitingDiscard)
                {
                    string why = string.IsNullOrEmpty(policy.BlockReason) ? "UnsupportedAction" : policy.BlockReason;
                    Record(null, null, why);
                    status = "Stopped";
                    reason = policy.Name == "nec-bot" ? "UnsupportedAction" : why;
                    return run;
                }
                if (!string.IsNullOrEmpty(policy.BlockReason) && battle.Outcome == BattleOutcome.None)
                {
                    Record(null, null, policy.BlockReason);
                    status = "Stopped";
                    reason = policy.BlockReason;
                    return run;
                }
                if (policy.HitActionLimit && options.MaxActions < SimBot.DefaultActionCap)
                {
                    Record(null, null, "ActionBudget");
                    status = "Stopped";
                    reason = "ActionBudget";
                    return run;
                }
                battle.EndPlayerTurn();
                if (battle.Outcome != BattleOutcome.None) break;
                if (battle.Turn >= options.MaxTurns && options.MaxTurns < BattleLimits.MaxTurnCount)
                {
                    Record(null, null, "TurnBudget");
                    status = "Stopped";
                    reason = "TurnBudget";
                    return run;
                }
                battle.StartPlayerTurn();
            }

            if (battle.Queue.EmergencyStopped || battle.Outcome == BattleOutcome.EmergencyStopped)
            {
                Record(null, null, "QueueEmergency");
                status = "Error";
                reason = "simulation_error";
                return run;
            }
            var view = map.Result();
            int settledHp = run.CurrentHp;
            if (battle.Outcome == BattleOutcome.Defeat)
            {
                Record(null, null, null, settledHp);
                status = "Defeat";
                reason = DefeatReason(battle, settledHp);
                return run;
            }
            if (battle.Outcome != BattleOutcome.Victory || !view.CanConfirm)
            {
                Record(null, null, "InvalidChoice", settledHp);
                status = "Error";
                reason = "InvalidChoice";
                return run;
            }
            int choice = view.CardChoices.Length == 0 ? -1 : policy.ChooseRewardCard(data.Cards, run.StartClass, run.Deck.Select(c => c.CardId).ToList(), view.CardChoices);
            if (choice < -1 || choice >= view.CardChoices.Length)
            {
                Record(null, null, "InvalidChoice", settledHp);
                status = "Error";
                reason = "InvalidChoice";
                return run;
            }
            int? relic = null;
            string relicId = null;
            if (view.NeedsRelicChoice)
            {
                if (view.RelicChoices == null || view.RelicChoices.Length == 0)
                {
                    Record(null, null, "InvalidChoice", settledHp);
                    status = "Error";
                    reason = "InvalidChoice";
                    return run;
                }
                int relicIndex = policy.ChooseRewardRelic(run.StartClass, run.Relics, view.RelicChoices);
                if (relicIndex < 0 || relicIndex >= view.RelicChoices.Length)
                {
                    Record(null, null, "InvalidChoice", settledHp);
                    status = "Error";
                    reason = "InvalidChoice";
                    return run;
                }
                relic = relicIndex;
                relicId = view.RelicChoices[relicIndex];
            }
            int? cardIndex = choice < 0 ? (int?)null : choice;
            string cardId = cardIndex.HasValue ? view.CardChoices[cardIndex.Value] : null;
            RunState rewarded;
            if (!store.SaveRun(map.CaptureBattleReward()) || !ConfirmReward(store, floor, node, cardIndex, relic, out rewarded))
            {
                Record(null, null, "SaveFailed", settledHp);
                status = "Error";
                reason = "SaveFailed";
                return run;
            }
            report.ChoiceTrace.Add(new TraceEntry
            {
                Kind = "reward",
                Floor = floor,
                Node = node,
                NodeId = nodeId,
                Action = cardId == null ? "skip_card" : "pick_card",
                CardId = cardId,
                ResultId = relicId,
                Option = cardIndex
            });
            Record(cardId, relicId, null, settledHp);
            run = rewarded;
            if (options.Verbose)
                Console.WriteLine("  victory turns=" + battle.Turn + " hp=" + battle.Player.CurrentHP + " reward=" + cardId);
            return run;
            }
            finally
            {
                if (heuristic != null) heuristic.TraceSink = null;
            }
        }

        static void AddBattle(SimReport report, BattleContext battle, NodeKind kind, int floor, int node, int hpStart, int maxHpStart, string rewardCard, string rewardRelic, string stopReason, int? settledHp, bool forced)
        {
            int hpEnd = settledHp ?? battle.Player.CurrentHP;
            int maxHpEnd = battle.Player == null ? maxHpStart : battle.Player.MaxHP.FinalValue;
            report.Battles.Add(new BattleRecord
            {
                Floor = floor,
                Node = node,
                Kind = forced ? "Forced" : kind.ToString(),
                Outcome = stopReason == null ? battle.Outcome.ToString() : "None",
                Turns = battle.Turn,
                HpStart = hpStart,
                HpEnd = hpEnd,
                NetHp = hpEnd - hpStart,
                CombatOutcome = battle.Outcome.ToString(),
                ActualHpDamage = battle.MetaPlayerActualDamage,
                ActualHpHeal = battle.MetaPlayerHeal,
                HpCost = battle.MetaPlayerHpCost,
                MaxHpChange = maxHpEnd - maxHpStart,
                CardsPlayed = battle.MetaCardsPlayed,
                SummonCount = null,
                SacrificeCount = battle.MetaSacrifices,
                FusionCount = battle.FusionHistory.Count,
                StopReason = stopReason,
                RewardCard = rewardCard,
                RewardRelic = rewardRelic
            });
        }

        static string DefeatReason(BattleContext battle, int settledHp)
        {
            if (settledHp <= 0) return "HPDepleted";
            if (battle.Turn >= BattleLimits.MaxTurnCount) return "CoreTurnLimit";
            return "RulesDefeat";
        }

        internal static bool ConfirmReward(SaveFileStore store, int floor, int node, int? card, int? relic, out RunState run)
        {
            run = null;
            var pending = store.LoadRun();
            SettlementPendingDTO settlement = null;
            if (floor == 5 && node == RunMap.NodesPerFloor)
            {
                var preview = store.RestoreRun(pending);
                var reward = store.RestoreReward(pending, preview);
                if (!RewardFlow.Confirm(preview, reward, card, relic)) return false;
                RunFlow.CompleteNode(preview);
                settlement = store.CreateSettlement(preview);
            }
            if (!store.ConfirmRewardAndPersist(pending, card, relic, settlement)) return false;
            run = store.RestoreRun(store.LoadRun());
            return true;
        }

        static RunState Event(SimOptions options, GameDataLoadResult data, SaveFileStore store, IBattlePolicy policy, RunState run, RunMapSession map, SimReport report, out string status, out string reason)
        {
            bool forced;
            run = MapActions.PlayEvent(options, data, store, policy, run, map, out forced, out status, out reason, report.ChoiceTrace);
            if (status != null || !forced) return run;
            var forcedMap = new RunMapSession(run, data);
            if (!forcedMap.CanEnter(run.Floor, run.Node))
            {
                status = "Error";
                reason = "CannotEnter";
                report.ChoiceTrace.Add(new TraceEntry { Kind = "error", Floor = run.Floor, Node = run.Node, NodeId = run.CurrentNodeId, Action = "forced_battle_enter", Outcome = status, Reason = reason });
                return run;
            }
            return Play(options, data, store, policy, run, forcedMap, forcedMap.ResumeForcedBattle(), NodeKind.Battle, report, out status, out reason);
        }

        static RunState Rest(GameDataLoadResult data, SaveFileStore store, IBattlePolicy policy, RunState run, RunMapSession map, SimReport report, out string status, out string reason)
        {
            return MapActions.PlayRest(store, data, policy, run, map, out status, out reason, report.ChoiceTrace);
        }

        static RunState Shop(SimOptions options, GameDataLoadResult data, SaveFileStore store, IBattlePolicy policy, RunState run, SimReport report, out string status, out string reason)
        {
            return MapActions.PlayShop(options, data, store, policy, run, out status, out reason, report.ChoiceTrace);
        }

        static RunState Sanctuary(SimOptions options, SaveFileStore store, RunState run, SimReport report, out string status, out string reason)
        {
            status = null;
            reason = null;
            int floor = run.Floor;
            int node = run.Node;
            string nodeId = run.CurrentNodeId;
            if (!store.VisitFusionSanctuaryAndPersist(store.LoadRun()))
            {
                status = "Stopped";
                reason = "InvalidChoice";
                report.ChoiceTrace.Add(new TraceEntry { Kind = "error", Floor = floor, Node = node, NodeId = nodeId, Action = "sanctuary", Outcome = status, Reason = reason });
                return run;
            }
            report.ChoiceTrace.Add(new TraceEntry { Kind = "sanctuary", Floor = floor, Node = node, NodeId = nodeId, Action = "free_fusion" });
            run = store.RestoreRun(store.LoadRun());
            if (options.Verbose) Console.WriteLine("  sanctuary next=" + run.CurrentNodeId);
            return run;
        }

        static SimReport Finish(SimReport report, RunState run, List<string> startCards, List<string> startRelics, string status, string reason)
        {
            report.Status = status;
            report.Reason = reason;
            if (run == null) return report;
            report.Run.FloorReached = run.Floor;
            report.Run.NodesCompleted = run.VisitedNodeIds.Count;
            report.Run.NextNode = run.CurrentNodeId;
            report.Run.Hp = run.CurrentHp;
            report.Run.Gold = run.Gold;
            report.Run.DeckSize = run.Deck.Count;
            report.Run.RelicCount = run.Relics.Count;
            report.Run.GainedCards = Added(startCards, run.Deck.Select(c => c.CardId).ToList());
            report.Run.GainedRelics = Added(startRelics, run.Relics);
            report.ChoiceTrace.Add(new TraceEntry { Kind = "run_end", Floor = run.Floor, Node = run.Node, NodeId = run.CurrentNodeId, Outcome = status, Reason = reason });
            if (report.Metrics != null)
            {
                report.Metrics.OwnedRelics = run.Relics.OrderBy(id => id, StringComparer.Ordinal).ToList();
            }
            return report;
        }

        static SimReport Fail(SimReport report, RunState run, string status, string reason)
        {
            report.Status = status;
            report.Reason = reason;
            if (run != null)
            {
                report.Run.FloorReached = run.Floor;
                report.Run.NodesCompleted = run.VisitedNodeIds.Count;
                report.Run.NextNode = run.CurrentNodeId;
                report.Run.Hp = run.CurrentHp;
                report.Run.Gold = run.Gold;
                report.Run.DeckSize = run.Deck.Count;
                report.Run.RelicCount = run.Relics.Count;
                report.ChoiceTrace.Add(new TraceEntry { Kind = "error", Floor = run.Floor, Node = run.Node, NodeId = run.CurrentNodeId, Outcome = status, Reason = reason });
            }
            else
            {
                report.ChoiceTrace.Add(new TraceEntry { Kind = "error", Outcome = status, Reason = reason });
            }
            return report;
        }

        static List<string> Added(List<string> before, List<string> after)
        {
            var left = new List<string>(before);
            var added = new List<string>();
            foreach (string id in after)
            {
                int index = left.IndexOf(id);
                if (index >= 0) left.RemoveAt(index);
                else added.Add(id);
            }
            return added;
        }

        static bool IsInside(string fullPath, string directory)
        {
            string full = Path.GetFullPath(fullPath);
            string root = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return full.StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }
    }
}
