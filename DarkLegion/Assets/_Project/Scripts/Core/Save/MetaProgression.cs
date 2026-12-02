using System;
using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    public enum MetaUnlockResult
    {
        Purchased,
        AlreadyUnlocked,
        ConditionNotMet,
        InsufficientCurrency,
        UnknownUnlock,
        PostMvp,
        SaveFailed
    }

    public sealed class MetaUnlockProgress
    {
        public string UnlockId { get; internal set; }
        public string Target { get; internal set; }
        public bool Unlocked { get; internal set; }
        public bool ConditionMet { get; internal set; }
        public bool HasCurrency { get; internal set; }
        public int Progress { get; internal set; }
        public int TargetProgress { get; internal set; }
        public int SoulCost { get; internal set; }
        public int SigilCost { get; internal set; }
        /// <summary>정본 해금 조건 코드 (`06` Meta_Unlocks Condition). 화면 문구용 읽기 전용 값.</summary>
        public string Condition { get; internal set; }
    }

    /// <summary>런 중 메타 목표 판정에 필요한 누계. 런 저장의 버전 2에 선택적으로 왕복한다 (`41` §4.1).</summary>
    public sealed class RunMetaProgressDTO
    {
        public List<int> ClearedFloors = new List<int>();
        public int TotalSacrifice;
        public int TotalFusion;
        public int TotalExecuteKill;
        public int TotalBurnDamage;
        public int TotalPoisonDamage;
        public bool NoAllyDeathThroughFloor2 = true;
        public bool BossKilledOnFirstTurn;
        public int CardsPlayed;
        public int ZeroCostCardsPlayed;

        public RunMetaProgressDTO Copy() => new RunMetaProgressDTO
        {
            ClearedFloors = (ClearedFloors ?? new List<int>()).ToList(),
            TotalSacrifice = TotalSacrifice,
            TotalFusion = TotalFusion,
            TotalExecuteKill = TotalExecuteKill,
            TotalBurnDamage = TotalBurnDamage,
            TotalPoisonDamage = TotalPoisonDamage,
            NoAllyDeathThroughFloor2 = NoAllyDeathThroughFloor2,
            BossKilledOnFirstTurn = BossKilledOnFirstTurn,
            CardsPlayed = CardsPlayed,
            ZeroCostCardsPlayed = ZeroCostCardsPlayed
        };
    }

    /// <summary>2단계 클래스 언락, 영구 재화, 업적, 결과 정산. 수치는 `06` Meta_*와 `26`·`41`, D-53 정본.</summary>
    public static class MetaProgression
    {
        private sealed class UnlockDefinition
        {
            public string Id;
            public string Category;
            public string Target;
            public int Soul;
            public int Sigil;
            public string Condition;
        }

        private sealed class FloorReward
        {
            public int Soul;
            public int Sigil;
        }

        private sealed class AchievementDefinition
        {
            public string Id;
            public string Name;
            public string Condition;
            public int Soul;
            public int Sigil;
        }

        // UNL_RELIC_BOSS is deliberately omitted: D-53 marks it Post-MVP.
        private static readonly UnlockDefinition[] Unlocks =
        {
            new UnlockDefinition { Id = "UNL_CLASS_ELE", Category = "Class", Target = "ELE", Soul = 80, Condition = "None" },
            new UnlockDefinition { Id = "UNL_CLASS_BEA", Category = "Class", Target = "BEA", Soul = 120, Condition = "ClearFloor2Once" },
            new UnlockDefinition { Id = "UNL_CLASS_HOL", Category = "Class", Target = "HOL", Soul = 150, Condition = "ClearFloor3Once" },
            new UnlockDefinition { Id = "UNL_CLASS_NEU", Category = "Class", Target = "NEU", Soul = 150, Condition = "ClearFloor4Once" },
            new UnlockDefinition { Id = "UNL_CARD_RARE_T1", Category = "CardPool", Target = "Rare_Tier1", Soul = 100, Condition = "ClearFloor1_x3" },
            new UnlockDefinition { Id = "UNL_CARD_LEG", Category = "CardPool", Target = "Legendary", Soul = 220, Sigil = 2, Condition = "ClearFloor4" }
        };

        private static readonly Dictionary<int, FloorReward> FloorRewards = new Dictionary<int, FloorReward>
        {
            [1] = new FloorReward { Soul = 40 },
            [2] = new FloorReward { Soul = 55 },
            [3] = new FloorReward { Soul = 70, Sigil = 1 },
            [4] = new FloorReward { Soul = 90, Sigil = 1 },
            [5] = new FloorReward { Soul = 120, Sigil = 2 }
        };

        private static readonly AchievementDefinition[] Achievements =
        {
            new AchievementDefinition { Id = "ACH_CLEAR_F1", Name = "1층 클리어", Condition = "1층 보스 처치", Soul = 30 },
            new AchievementDefinition { Id = "ACH_CLEAR_F5", Name = "5층 클리어", Condition = "5층 보스 처치로 런 승리", Soul = 120, Sigil = 1 },
            new AchievementDefinition { Id = "ACH_NO_DEATH_F2", Name = "2층까지 아군 무사망", Condition = "한 런에서 2층 보스를 처치할 때까지 희생 외 아군 사망 0", Soul = 40 },
            new AchievementDefinition { Id = "ACH_SACRIFICE_50", Name = "누적 희생 50회", Condition = "희생 누적 50회", Soul = 30 },
            new AchievementDefinition { Id = "ACH_FUSION_30", Name = "누적 융합 30회", Condition = "융합 누적 30회", Soul = 30 },
            new AchievementDefinition { Id = "ACH_EXECUTE_100", Name = "누적 처형 100회", Condition = "처형 누적 100회", Soul = 40 },
            new AchievementDefinition { Id = "ACH_BURN_999", Name = "누적 Burn 피해 999", Condition = "Burn 틱 피해 누적 999", Soul = 40 },
            new AchievementDefinition { Id = "ACH_POISON_999", Name = "누적 Poison 피해 999", Condition = "Poison 틱 피해 누적 999", Soul = 40 },
            new AchievementDefinition { Id = "ACH_BOSS_1TURN", Name = "보스를 첫 턴에 처치", Condition = "첫 플레이어 턴 종료 전 보스 처치", Sigil = 1 },
            new AchievementDefinition { Id = "ACH_ZERO_COST_WIN", Name = "0 Crystal 카드로 승리", Condition = "런 승리 + 사용 카드의 60% 이상이 0 Crystal", Soul = 60 },
            new AchievementDefinition { Id = "ACH_NO_RELIC_WIN", Name = "유물 없이 승리", Condition = "시작·보스 유물 외 유물 없이 런 승리", Sigil = 1 },
            new AchievementDefinition { Id = "ACH_ALL_CLASS_WIN", Name = "다섯 클래스로 승리", Condition = "다섯 클래스 모두 1회 이상 승리", Soul = 120 }
        };

        private static readonly string[] Classes = { "NEC", "ELE", "BEA", "HOL", "NEU" };

        public static IReadOnlyList<string> AvailableUnlockIds => Unlocks.Select(u => u.Id).ToArray();

        public static bool IsClassUnlocked(MetaSaveDTO meta, string classId) =>
            classId == "NEC" || (meta?.UnlockedClasses?.Contains(classId) ?? false);

        public static MetaUnlockProgress GetUnlockProgress(MetaSaveDTO meta, string unlockId)
        {
            var definition = Unlocks.FirstOrDefault(u => u.Id == unlockId);
            if (definition == null)
                return new MetaUnlockProgress { UnlockId = unlockId, Target = unlockId };

            meta = meta ?? MetaSaveDTO.New();
            int progress, target;
            bool conditionMet = ConditionProgress(meta, definition.Condition, out progress, out target);
            bool unlocked = definition.Category == "Class"
                ? IsClassUnlocked(meta, definition.Target)
                : meta.UnlockedCards?.Contains(definition.Id) == true;
            return new MetaUnlockProgress
            {
                UnlockId = definition.Id,
                Target = definition.Target,
                Unlocked = unlocked,
                ConditionMet = conditionMet,
                HasCurrency = meta.MetaSoul >= definition.Soul && meta.MetaSigil >= definition.Sigil,
                Progress = progress,
                TargetProgress = target,
                SoulCost = definition.Soul,
                SigilCost = definition.Sigil,
                Condition = definition.Condition
            };
        }

        /// <summary>메타 화면용 업적 현황. 보상·달성 판정은 기존 정산 로직과 동일한 저장값을 읽는다.</summary>
        public static IReadOnlyList<MetaAchievementView> ListAchievementProgress(MetaSaveDTO meta)
        {
            meta = meta ?? MetaSaveDTO.New();
            var stats = meta.Stats ?? new MetaStatsDTO();
            return Achievements.Select(definition =>
            {
                bool achieved = meta.AchievementFlags?.TryGetValue(definition.Id, out bool flag) == true && flag;
                int progress;
                int target;
                switch (definition.Id)
                {
                    case "ACH_CLEAR_F1": progress = FloorCount(stats, 0) > 0 ? 1 : 0; target = 1; break;
                    case "ACH_CLEAR_F5": progress = FloorCount(stats, 4) > 0 ? 1 : 0; target = 1; break;
                    case "ACH_SACRIFICE_50": progress = stats.TotalSacrifice; target = 50; break;
                    case "ACH_FUSION_30": progress = stats.TotalFusion; target = 30; break;
                    case "ACH_EXECUTE_100": progress = stats.TotalExecuteKill; target = 100; break;
                    case "ACH_BURN_999": progress = stats.TotalBurnDamage; target = 999; break;
                    case "ACH_POISON_999": progress = stats.TotalPoisonDamage; target = 999; break;
                    case "ACH_ALL_CLASS_WIN": progress = Classes.Count(id => stats.ClassWins != null && stats.ClassWins.TryGetValue(id, out int wins) && wins > 0); target = Classes.Length; break;
                    default: progress = achieved ? 1 : 0; target = 1; break;
                }
                return new MetaAchievementView
                {
                    AchievementId = definition.Id,
                    Name = definition.Name,
                    ConditionText = definition.Condition,
                    SoulReward = definition.Soul,
                    SigilReward = definition.Sigil,
                    Achieved = achieved,
                    Progress = Math.Min(progress, target),
                    Target = target
                };
            }).ToArray();
        }

        private static int FloorCount(MetaStatsDTO stats, int index) =>
            stats.FloorClearCount != null && stats.FloorClearCount.Length > index ? stats.FloorClearCount[index] : 0;

        public static MetaUnlockResult PurchaseUnlock(MetaSaveDTO meta, string unlockId)
        {
            if (meta == null) throw new ArgumentNullException(nameof(meta));
            var definition = Unlocks.FirstOrDefault(u => u.Id == unlockId);
            if (definition == null) return unlockId == "UNL_RELIC_BOSS" ? MetaUnlockResult.PostMvp : MetaUnlockResult.UnknownUnlock;
            var progress = GetUnlockProgress(meta, unlockId);
            if (progress.Unlocked) return MetaUnlockResult.AlreadyUnlocked;
            if (!progress.ConditionMet) return MetaUnlockResult.ConditionNotMet;
            if (!progress.HasCurrency) return MetaUnlockResult.InsufficientCurrency;

            meta.MetaSoul -= definition.Soul;
            meta.MetaSigil -= definition.Sigil;
            if (definition.Category == "Class")
            {
                if (meta.UnlockedClasses == null) meta.UnlockedClasses = new List<string>();
                meta.UnlockedClasses.Add(definition.Target);
            }
            else
            {
                if (meta.UnlockedCards == null) meta.UnlockedCards = new List<string>();
                meta.UnlockedCards.Add(definition.Id);
            }
            return MetaUnlockResult.Purchased;
        }

        public static SettlementPendingDTO CreateSettlement(RunState run, MetaSaveDTO meta)
        {
            if (run == null) throw new ArgumentNullException(nameof(run));
            if (run.Outcome == RunOutcome.InProgress) throw new InvalidOperationException("an active run cannot be settled");
            meta = meta ?? MetaSaveDTO.New();
            var progress = run.MetaProgress ?? new RunMetaProgressDTO();
            var cleared = (progress.ClearedFloors ?? new List<int>()).Where(f => f >= 1 && f <= run.LastFloor).Distinct().OrderBy(f => f).ToList();
            var settlement = new SettlementPendingDTO
            {
                RunId = run.RunId,
                Outcome = run.Outcome,
                ReachedFloor = run.Floor,
                ReachedStageIndex = run.StageIndex,
                ClearedFloors = cleared,
                Stats = new MetaStatsDTO()
            };

            // The original 1-stage build has no meta progression (`41` §5, D-53).
            if (run.Stage1Build) return settlement;

            var delta = settlement.Stats;
            foreach (int floor in cleared)
            {
                delta.FloorClearCount[floor - 1] = 1;
                var reward = FloorRewards[floor];
                settlement.MetaSoul = checked(settlement.MetaSoul + reward.Soul);
                settlement.MetaSigil = checked(settlement.MetaSigil + reward.Sigil);
            }
            delta.TotalSacrifice = progress.TotalSacrifice;
            delta.TotalFusion = progress.TotalFusion;
            delta.TotalExecuteKill = progress.TotalExecuteKill;
            delta.TotalBurnDamage = progress.TotalBurnDamage;
            delta.TotalPoisonDamage = progress.TotalPoisonDamage;
            delta.LastClass = run.StartClass;
            if (run.Outcome == RunOutcome.Victory && Classes.Contains(run.StartClass)) delta.ClassWins[run.StartClass] = 1;

            var combinedFloors = new int[5];
            var existing = meta.Stats?.FloorClearCount ?? new int[5];
            for (int i = 0; i < 5; i++) combinedFloors[i] = checked(existing[i] + delta.FloorClearCount[i]);
            int totalSacrifice = checked((meta.Stats?.TotalSacrifice ?? 0) + delta.TotalSacrifice);
            int totalFusion = checked((meta.Stats?.TotalFusion ?? 0) + delta.TotalFusion);
            int totalExecute = checked((meta.Stats?.TotalExecuteKill ?? 0) + delta.TotalExecuteKill);
            int totalBurn = checked((meta.Stats?.TotalBurnDamage ?? 0) + delta.TotalBurnDamage);
            int totalPoison = checked((meta.Stats?.TotalPoisonDamage ?? 0) + delta.TotalPoisonDamage);

            foreach (var achievement in Achievements)
            {
                if (meta.AchievementFlags?.TryGetValue(achievement.Id, out bool earned) == true && earned) continue;
                if (!IsAchieved(achievement.Id, run, progress, meta, combinedFloors, totalSacrifice, totalFusion, totalExecute, totalBurn, totalPoison, delta.ClassWins)) continue;
                settlement.NewAchievements.Add(achievement.Id);
                settlement.MetaSoul = checked(settlement.MetaSoul + achievement.Soul);
                settlement.MetaSigil = checked(settlement.MetaSigil + achievement.Sigil);
            }
            return settlement;
        }

        private static bool IsAchieved(string id, RunState run, RunMetaProgressDTO progress, MetaSaveDTO meta,
            int[] floors, int sacrifices, int fusions, int executes, int burn, int poison, Dictionary<string, int> runWins)
        {
            switch (id)
            {
                case "ACH_CLEAR_F1": return floors[0] > 0;
                case "ACH_CLEAR_F5": return run.Outcome == RunOutcome.Victory && floors[4] > 0;
                case "ACH_NO_DEATH_F2": return progress.NoAllyDeathThroughFloor2 && ClearedThisRun(run, progress, 2);
                case "ACH_SACRIFICE_50": return sacrifices >= 50;
                case "ACH_FUSION_30": return fusions >= 30;
                case "ACH_EXECUTE_100": return executes >= 100;
                case "ACH_BURN_999": return burn >= 999;
                case "ACH_POISON_999": return poison >= 999;
                case "ACH_BOSS_1TURN": return progress.BossKilledOnFirstTurn;
                case "ACH_ZERO_COST_WIN": return run.Outcome == RunOutcome.Victory && progress.CardsPlayed > 0
                    && (long)progress.ZeroCostCardsPlayed * 5 >= (long)progress.CardsPlayed * 3;
                case "ACH_NO_RELIC_WIN": return run.Outcome == RunOutcome.Victory && HasNoNonStartRelics(run);
                case "ACH_ALL_CLASS_WIN":
                    if (run.Outcome != RunOutcome.Victory) return false;
                    foreach (string classId in Classes)
                    {
                        int existing = meta.Stats?.ClassWins != null && meta.Stats.ClassWins.TryGetValue(classId, out int count) ? count : 0;
                        int gained = runWins.TryGetValue(classId, out int increment) ? increment : 0;
                        if (existing + gained < 1) return false;
                    }
                    return true;
                default: return false;
            }
        }

        private static bool ClearedThisRun(RunState run, RunMetaProgressDTO progress, int floor)
        {
            var cleared = progress.ClearedFloors;
            return cleared != null && floor >= 1 && floor <= run.LastFloor && cleared.Contains(floor);
        }

        private static bool HasNoNonStartRelics(RunState run)
        {
            string start = ClassSelectionFlow.StartRelic(run.StartClass);
            return run.Relics.All(relic => relic == start || ClassSelectionFlow.IsBossRelic(relic));
        }

        private static bool ConditionProgress(MetaSaveDTO meta, string condition, out int progress, out int target)
        {
            progress = 0;
            target = 0;
            if (condition == "None") return true;
            int floor;
            switch (condition)
            {
                case "ClearFloor1_x3": floor = 1; target = 3; break;
                case "ClearFloor2Once": floor = 2; target = 1; break;
                case "ClearFloor3Once": floor = 3; target = 1; break;
                case "ClearFloor4Once":
                case "ClearFloor4": floor = 4; target = 1; break;
                default: return false;
            }
            var counts = meta.Stats?.FloorClearCount;
            progress = counts != null && counts.Length == 5 ? counts[floor - 1] : 0;
            return progress >= target;
        }
    }
}
