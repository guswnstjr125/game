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

        public SimReport Run(SimOptions options)
        {
            var report = new SimReport
            {
                ClassId = options.ClassId,
                Seed = options.Seed,
                Policy = PolicyName,
                Scope = options.Scope,
                MaxFloor = options.MaxFloor,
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
                    return report;
                }
                Directory.CreateDirectory(directory);
                var data = DesignDataFiles.Load();
                var store = new SimCheckpointStore(directory);
                var meta = MetaSaveDTO.New();
                if (options.ClassId != "NEC") meta.UnlockedClasses.Add(options.ClassId);
                var official = DesignDataFiles.LoadOfficial();
                var started = official.TryStartOfficialRun("SIM-RUN", options.Seed, options.ClassId, RunStartProfile.FromMeta(meta));
                if (!started.Started || started.Run == null)
                    return Fail(report, null, "Error", "OfficialStartFailed");
                RunState run = started.Run;
                if (!store.SaveRun(RunSave.Capture(run, RunSavePhase.Map)))
                    return Fail(report, run, "Error", "SaveFailed");
                run = RestoreRun(store.LoadRun());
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

        static RunState RestoreRun(SaveData save)
        {
            var r = RunSave.Restore(save);
            if (r.Mode == RunMode.FiveFloors && r.Map == null) r.InitializeMap();
            if (r.OfficialCatalog == null) r.AttachOfficialCatalog(DesignDataFiles.LoadOfficial());
            return r;
        }

        static RunState Advance(SimOptions options, GameDataLoadResult data, SimCheckpointStore store, IBattlePolicy policy, RunState run, SimReport report, out string status, out string reason)
        {
            status = null;
            reason = null;
            if (run.Mode == RunMode.FiveFloors && run.Map == null) run.InitializeMap();
            NodeKind kind = run.Map != null ? run.Map.KindAt(run.Floor, run.Node) : RunMap.KindOf(run);
            if (options.Verbose)
                Console.WriteLine(run.CurrentNodeId + " " + kind + " hp=" + run.CurrentHp + " gold=" + run.Gold);
            if (RunMapSession.IsBattleKind(kind))
            {
                var map = new RunMapSession(run, data);
                if (!map.CanEnter(run.Floor, run.Node))
                {
                    status = "Error";
                    reason = "CannotEnter";
                    return run;
                }
                return Battle(options, data, store, policy, run, map, kind, report, out status, out reason);
            }
            if (kind == NodeKind.Event)
                return Event(options, data, store, policy, run, report, out status, out reason);
            if (kind == NodeKind.Rest)
                return Rest(data, store, policy, run, out status, out reason);
            if (kind == NodeKind.Shop)
                return Shop(options, data, store, policy, run, out status, out reason);
            status = "Stopped";
            reason = "UnsupportedNode:" + kind;
            return run;
        }

        static RunState Battle(SimOptions options, GameDataLoadResult data, SimCheckpointStore store, IBattlePolicy policy, RunState run, RunMapSession map, NodeKind kind, SimReport report, out string status, out string reason)
        {
            status = null;
            reason = null;
            if (!store.SaveRun(RunSave.Capture(run, RunSavePhase.BattleEntry)))
            {
                status = "Error";
                reason = "SaveFailed";
                return run;
            }
            return Play(options, data, store, policy, run, map, map.EnterBattle(), kind, report, out status, out reason);
        }

        static RunState Play(SimOptions options, GameDataLoadResult data, SimCheckpointStore store, IBattlePolicy policy, RunState run, RunMapSession map, BattleScreenSession session, NodeKind kind, SimReport report, out string status, out string reason)
        {
            status = null;
            reason = null;
            policy.BeginBattle();
            int floor = run.Floor;
            int node = run.Node;
            int hpStart = run.CurrentHp;
            var battle = session.Context;
            BattleWatch watch = options.Metrics ? BattleWatch.Attach(battle) : null;
            void Record(string rewardCard, string rewardRelic, string stopReason, int? settledHp = null)
            {
                AddBattle(report, battle, kind, floor, node, hpStart, rewardCard, rewardRelic, stopReason, settledHp);
                if (report.Metrics == null) return;
                var source = watch ?? new BattleWatch();
                report.Metrics.Battles.Add(source.Capture(battle, policy, floor, node, hpStart, settledHp));
            }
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
                policy.PlayMainPhase(battle, options.MaxActions);
                if (watch != null && policy.HitActionLimit) watch.ActionLimit = true;
                if (battle.State == BattleState.WaitingDiscard)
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

            var view = map.Result();
            int settledHp = run.CurrentHp;
            if (battle.Outcome == BattleOutcome.Defeat)
            {
                Record(null, null, null, settledHp);
                status = "Defeat";
                reason = DefeatReason(battle, settledHp);
                return run;
            }
            if (battle.Outcome != BattleOutcome.Victory || !view.CanConfirm || view.CardChoices == null || view.CardChoices.Length == 0)
            {
                Record(null, null, "InvalidChoice", settledHp);
                status = "Stopped";
                reason = "InvalidChoice";
                return run;
            }
            int cardIndex = policy.ChooseRewardCard(data.Cards, run.StartClass, run.Deck.Select(c => c.CardId).ToList(), view.CardChoices);
            if (cardIndex < 0 || cardIndex >= view.CardChoices.Length)
            {
                Record(null, null, "InvalidChoice", settledHp);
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
                    Record(null, null, "InvalidChoice", settledHp);
                    status = "Stopped";
                    reason = "InvalidChoice";
                    return run;
                }
                int relicIndex = policy.ChooseRewardRelic(run.StartClass, run.Relics, view.RelicChoices);
                if (relicIndex < 0 || relicIndex >= view.RelicChoices.Length)
                {
                    Record(null, null, "InvalidChoice", settledHp);
                    status = "Stopped";
                    reason = "InvalidChoice";
                    return run;
                }
                relic = relicIndex;
                relicId = view.RelicChoices[relicIndex];
            }
            string cardId = view.CardChoices[cardIndex];
            RunState rewarded;
            if (!store.SaveRun(map.CaptureBattleReward()) || !ConfirmReward(store, floor, node, cardIndex, relic, out rewarded))
            {
                Record(null, null, "InvalidChoice", settledHp);
                status = "Stopped";
                reason = "InvalidChoice";
                return run;
            }
            Record(cardId, relicId, null, settledHp);
            run = rewarded;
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
                FusionCount = 0,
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

        static bool ConfirmReward(SimCheckpointStore store, int floor, int node, int card, int? relic, out RunState run)
        {
            run = null;
            var pending = store.LoadRun();
            if (store.ConfirmRewardAndPersist(pending, card, relic))
            {
                run = RestoreRun(store.LoadRun());
                return true;
            }
            if (floor != 5 || node != RunMap.NodesPerFloor) return false;
            var copy = RestoreRun(pending);
            var reward = RunSave.RestoreReward(pending.Reward);
            if (!RewardFlow.Confirm(copy, reward, card, relic)) return false;
            RunFlow.CompleteNode(copy);
            if (copy.Outcome == RunOutcome.InProgress) return false;
            var settlement = SimCheckpointStore.CreateTerminalSettlement(copy);
            if (!store.SaveRun(RunSave.CaptureSettlement(copy, settlement))) return false;
            run = copy;
            return true;
        }

        static RunState Event(SimOptions options, GameDataLoadResult data, SimCheckpointStore store, IBattlePolicy policy, RunState run, SimReport report, out string status, out string reason)
        {
            bool forced;
            run = MapActions.PlayEvent(options, data, store, policy, run, out forced, out status, out reason);
            if (status != null || !forced) return run;
            string nodeId = run.CurrentNodeId;
            var evSession = OfficialEventFlow.FindSession(run, nodeId);
            if (evSession == null)
            {
                status = "Error";
                reason = "CannotEnter";
                return run;
            }
            var startStatus = SpecialEventBattle.TryStart(run, data, new SpecialEventBattleRequest
            {
                RunId = run.RunId,
                NodeId = nodeId,
                Floor = run.Floor,
                EventId = evSession.EventId,
                EncounterId = evSession.EncounterId,
                BattleExecutionId = evSession.BattleExecutionId
            }, _ => true, out var started);
            if (startStatus != SpecialEventBattleStatus.Started || started == null || started.Battle == null)
            {
                status = "Error";
                reason = "CannotEnter";
                return run;
            }
            return PlaySpecialEventBattle(options, data, store, policy, run, evSession, started.Battle, report, out status, out reason);
        }

        static RunState PlaySpecialEventBattle(SimOptions options, GameDataLoadResult data, SimCheckpointStore store, IBattlePolicy policy, RunState run, OfficialEventSession evSession, BattleContext battle, SimReport report, out string status, out string reason)
        {
            status = null;
            reason = null;
            policy.BeginBattle();
            int floor = run.Floor;
            int node = run.Node;
            int hpStart = run.CurrentHp;
            string nodeId = run.CurrentNodeId;
            int spins = 0;
            while (battle.Outcome == BattleOutcome.None)
            {
                if (++spins > options.MaxTurns)
                {
                    AddBattle(report, battle, NodeKind.Battle, floor, node, hpStart, null, null, "TurnLimit");
                    status = "Stopped";
                    reason = "TurnLimit";
                    return run;
                }
                battle.StartPlayerTurn();
                if (battle.Outcome != BattleOutcome.None) break;
                policy.PlayMainPhase(battle, options.MaxActions);
                if (policy.BlockReason != null)
                {
                    AddBattle(report, battle, NodeKind.Battle, floor, node, hpStart, null, null, policy.BlockReason);
                    status = "Stopped";
                    reason = policy.BlockReason;
                    return run;
                }
                if (battle.Outcome != BattleOutcome.None) break;
                battle.EndPlayerTurn();
            }
            RunBattle.Finish(run, battle);
            if (battle.Outcome == BattleOutcome.Defeat)
            {
                AddBattle(report, battle, NodeKind.Battle, floor, node, hpStart, null, null, null, run.CurrentHp);
                status = "Defeat";
                reason = DefeatReason(battle, run.CurrentHp);
                return run;
            }
            if (battle.Outcome != BattleOutcome.Victory)
            {
                AddBattle(report, battle, NodeKind.Battle, floor, node, hpStart, null, null, "UnexpectedOutcome");
                status = "Stopped";
                reason = "UnexpectedOutcome";
                return run;
            }
            var applied = OfficialEventFlow.ApplySpecialBattleVictory(
                run, data, run.RunId, nodeId, cardIndex: null, skipCard: true,
                new OfficialSpecialBattleResult
                {
                    RunId = run.RunId,
                    NodeId = nodeId,
                    EncounterId = evSession.EncounterId,
                    ExecutionId = evSession.BattleExecutionId,
                    Outcome = OfficialSpecialBattleOutcome.Victory
                }, battle);
            if (applied == null || !applied.Ok
                || !RunProgression.TryCompleteNode(run, run.RunId, nodeId, out _)
                || !store.SaveRun(RunSave.Capture(run, RunSavePhase.Map)))
            {
                AddBattle(report, battle, NodeKind.Battle, floor, node, hpStart, null, null, "SaveFailed", run.CurrentHp);
                status = "Error";
                reason = "SaveFailed";
                return run;
            }
            AddBattle(report, battle, NodeKind.Battle, floor, node, hpStart, null, null, null, run.CurrentHp);
            return run;
        }

        static RunState Rest(GameDataLoadResult data, SimCheckpointStore store, IBattlePolicy policy, RunState run, out string status, out string reason)
        {
            return MapActions.PlayRest(store, data, policy, run, out status, out reason);
        }

        static RunState Shop(SimOptions options, GameDataLoadResult data, SimCheckpointStore store, IBattlePolicy policy, RunState run, out string status, out string reason)
        {
            return MapActions.PlayShop(options, data, store, policy, run, out status, out reason);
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
