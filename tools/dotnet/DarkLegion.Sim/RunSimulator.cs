using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    /// <summary>
    /// 5층 런의 1층까지를 코어 API로 진행한다. 정책은 nec-bot(기존 SimBot)이고, 보상은 0번, 이벤트는 3번이다.
    /// </summary>
    public sealed class RunSimulator
    {
        public const string PolicyName = "nec-bot";

        public SimReport Run(SimOptions options)
        {
            var report = new SimReport
            {
                ClassId = options.ClassId,
                Seed = options.Seed,
                Policy = PolicyName,
                Scope = options.Scope,
                MaxFloor = options.MaxFloor
            };
            string directory = null;
            try
            {
                directory = Path.Combine(Path.GetTempPath(), "dl-sim-" + Guid.NewGuid().ToString("N"));
                if (SimOptions.IsProtected(directory) || IsInside(options.OutputPath, directory))
                {
                    report.Status = "Error";
                    report.Reason = "TempPathRejected";
                    return report;
                }
                Directory.CreateDirectory(directory);
                var data = DesignDataFiles.Load();
                var store = new SaveFileStore(directory);
                var meta = MetaSaveDTO.New();
                if (options.ClassId != "NEC") meta.UnlockedClasses.Add(options.ClassId);
                RunState run = ClassSelectionFlow.StartNewRun("SIM-RUN", options.Seed, options.ClassId, meta);
                if (!store.SaveRun(RunSave.Capture(run, RunSavePhase.Map)))
                    return Fail(report, run, "Error", "SaveFailed");
                run = RunSave.Restore(store.LoadRun());
                var startCards = run.Deck.Select(c => c.CardId).ToList();
                var startRelics = run.Relics.ToList();
                var bot = new SimBot();
                int steps = 0;
                while (report.Status == null)
                {
                    if (++steps > 12) return Fail(report, run, "Error", "LoopGuard");
                    if (run.Outcome == RunOutcome.Victory) return Finish(report, run, startCards, startRelics, "RunVictory", null);
                    if (run.Outcome == RunOutcome.Defeat) return Finish(report, run, startCards, startRelics, "Defeat", "RulesDefeat");
                    if (run.Outcome != RunOutcome.InProgress) return Fail(report, run, "Error", run.Outcome.ToString());
                    if (run.Floor > options.MaxFloor || (options.Scope == "battle" && steps > 1))
                        return Finish(report, run, startCards, startRelics, "ScopeCompleted", null);

                    string stopStatus;
                    string stopReason;
                    run = Advance(options, data, store, bot, run, report, out stopStatus, out stopReason);
                    if (stopStatus != null) return Finish(report, run, startCards, startRelics, stopStatus, stopReason);
                }
            }
            catch (Exception ex)
            {
                if (report.Status == null)
                {
                    report.Status = "Error";
                    report.Reason = ex.GetType().Name + ": " + ex.Message;
                }
            }
            finally
            {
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
            }
            return report;
        }

        static RunState Advance(SimOptions options, GameDataLoadResult data, SaveFileStore store, SimBot bot, RunState run, SimReport report, out string status, out string reason)
        {
            status = null;
            reason = null;
            NodeKind kind = RunMap.KindOf(run);
            if (options.Verbose)
                Console.WriteLine(run.CurrentNodeId + " " + kind + " hp=" + run.CurrentHp + " gold=" + run.Gold);
            var map = new RunMapSession(run, data);
            if (!map.CanEnter(run.Floor, run.Node))
            {
                status = "Error";
                reason = "CannotEnter";
                return run;
            }
            if (RunMapSession.IsBattleKind(kind))
                return Battle(options, store, bot, run, map, kind, report, out status, out reason);
            if (kind == NodeKind.Event)
                return Event(options, store, run, map, out status, out reason);
            if (kind == NodeKind.Rest)
                return Rest(store, run, map, out status, out reason);
            status = "Stopped";
            reason = "UnsupportedNode:" + kind;
            return run;
        }

        static RunState Battle(SimOptions options, SaveFileStore store, SimBot bot, RunState run, RunMapSession map, NodeKind kind, SimReport report, out string status, out string reason)
        {
            status = null;
            reason = null;
            int floor = run.Floor;
            int node = run.Node;
            int hpStart = run.CurrentHp;
            if (!store.SaveRun(RunSave.Capture(run, RunSavePhase.BattleEntry)))
            {
                status = "Error";
                reason = "SaveFailed";
                return run;
            }
            var battle = map.EnterBattle().Context;
            int spins = 0;
            while (battle.Outcome == BattleOutcome.None)
            {
                if (++spins > BattleLimits.MaxTurnCount + 2)
                {
                    AddBattle(report, battle, kind, floor, node, hpStart, null, null, "LoopGuard");
                    status = "Error";
                    reason = "LoopGuard";
                    return run;
                }
                if (battle.Turn > options.MaxTurns)
                {
                    AddBattle(report, battle, kind, floor, node, hpStart, null, null, "TurnBudget");
                    status = "Stopped";
                    reason = "TurnBudget";
                    return run;
                }
                bot.PlayMainPhase(battle, options.MaxActions);
                if (battle.State == BattleState.WaitingReplace || battle.State == BattleState.WaitingDiscard)
                {
                    AddBattle(report, battle, kind, floor, node, hpStart, null, null, "UnsupportedAction");
                    status = "Stopped";
                    reason = "UnsupportedAction";
                    return run;
                }
                if (bot.HitActionLimit && options.MaxActions < SimBot.DefaultActionCap)
                {
                    AddBattle(report, battle, kind, floor, node, hpStart, null, null, "ActionBudget");
                    status = "Stopped";
                    reason = "ActionBudget";
                    return run;
                }
                battle.EndPlayerTurn();
                if (battle.Outcome != BattleOutcome.None) break;
                if (battle.Turn >= options.MaxTurns && options.MaxTurns < BattleLimits.MaxTurnCount)
                {
                    AddBattle(report, battle, kind, floor, node, hpStart, null, null, "TurnBudget");
                    status = "Stopped";
                    reason = "TurnBudget";
                    return run;
                }
                battle.StartPlayerTurn();
            }

            var view = map.Result();
            int settledHp = run.CurrentHp;
            if (battle.Outcome == BattleOutcome.Defeat)
            {
                AddBattle(report, battle, kind, floor, node, hpStart, null, null, null, settledHp);
                status = "Defeat";
                reason = "RulesDefeat";
                return run;
            }
            if (battle.Outcome != BattleOutcome.Victory || !view.CanConfirm || view.CardChoices == null || view.CardChoices.Length == 0)
            {
                AddBattle(report, battle, kind, floor, node, hpStart, null, null, "InvalidChoice", settledHp);
                status = "Stopped";
                reason = "InvalidChoice";
                return run;
            }
            int? relic = null;
            string relicId = null;
            if (view.NeedsRelicChoice)
            {
                if (view.RelicChoices == null || view.RelicChoices.Length == 0)
                {
                    AddBattle(report, battle, kind, floor, node, hpStart, null, null, "InvalidChoice", settledHp);
                    status = "Stopped";
                    reason = "InvalidChoice";
                    return run;
                }
                relic = 0;
                relicId = view.RelicChoices[0];
            }
            string cardId = view.CardChoices[0];
            if (!store.SaveRun(map.CaptureBattleReward()) || !store.ConfirmRewardAndPersist(store.LoadRun(), 0, relic))
            {
                AddBattle(report, battle, kind, floor, node, hpStart, null, null, "InvalidChoice", settledHp);
                status = "Stopped";
                reason = "InvalidChoice";
                return run;
            }
            AddBattle(report, battle, kind, floor, node, hpStart, cardId, relicId, null, settledHp);
            run = RunSave.Restore(store.LoadRun());
            if (options.Verbose)
                Console.WriteLine("  victory turns=" + battle.Turn + " hp=" + battle.Player.CurrentHP + " reward=" + cardId);
            return run;
        }

        static void AddBattle(SimReport report, BattleContext battle, NodeKind kind, int floor, int node, int hpStart, string rewardCard, string rewardRelic, string stopReason, int? settledHp = null)
        {
            int hpEnd = settledHp ?? battle.Player.CurrentHP;
            report.Battles.Add(new BattleRecord
            {
                Floor = floor,
                Node = node,
                Kind = kind.ToString(),
                Outcome = stopReason == null ? battle.Outcome.ToString() : "None",
                Turns = battle.Turn,
                HpStart = hpStart,
                HpEnd = hpEnd,
                NetHp = hpEnd - hpStart,
                CardsPlayed = battle.MetaCardsPlayed,
                SummonCount = null,
                SacrificeCount = battle.MetaSacrifices,
                FusionCount = battle.FusionHistory.Count,
                StopReason = stopReason,
                RewardCard = rewardCard,
                RewardRelic = rewardRelic
            });
        }

        static RunState Event(SimOptions options, SaveFileStore store, RunState run, RunMapSession map, out string status, out string reason)
        {
            status = null;
            reason = null;
            var screen = map.EnterEvent(_ => { });
            if (!store.SaveRun(RunSave.CaptureEventPending(run, screen.CapturePending())))
            {
                status = "Error";
                reason = "SaveFailed";
                return run;
            }
            if (!screen.IsEnabled(3) || !screen.Choose(3) || screen.Phase != EventScreenPhase.Result || screen.Result == null)
            {
                status = "Stopped";
                reason = "InvalidChoice";
                return RunSave.Restore(store.LoadRun());
            }
            if (screen.Result.ForcedBattle)
            {
                status = "Stopped";
                reason = "UnsupportedNode:ForcedBattle";
                return RunSave.Restore(store.LoadRun());
            }
            if (!store.SaveEventResult(run, screen.CapturePending()) || !store.ContinueEventAndPersist(store.LoadRun()))
            {
                status = "Error";
                reason = "SaveFailed";
                return run;
            }
            run = RunSave.Restore(store.LoadRun());
            if (options.Verbose) Console.WriteLine("  event option=3 next=" + run.CurrentNodeId);
            return run;
        }

        static RunState Rest(SaveFileStore store, RunState run, RunMapSession map, out string status, out string reason)
        {
            status = null;
            reason = null;
            var screen = map.EnterRest();
            var options = screen.Capture();
            bool ok;
            if (options.CanHeal) ok = screen.ChooseHeal() && screen.Confirm();
            else if (options.CanUpgrade)
            {
                ok = screen.ChooseUpgrade();
                var candidates = ok ? screen.Capture().UpgradeCandidates : null;
                ok = ok && candidates != null && candidates.Length > 0
                    && screen.SelectUpgrade(candidates[0].InstanceId) && screen.Confirm();
            }
            else ok = false;
            if (!ok)
            {
                status = "Stopped";
                reason = "InvalidChoice";
                return run;
            }
            if (!store.SaveRestResult(run, screen.Result) || !store.ContinueRestAndPersist(store.LoadRun()))
            {
                status = "Error";
                reason = "SaveFailed";
                return run;
            }
            return RunSave.Restore(store.LoadRun());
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
