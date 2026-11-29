using System;
using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    public enum ClassAvailability
    {
        Unlocked,
        Purchasable,
        Locked
    }

    public sealed class ClassSelectionOption
    {
        public string ClassId { get; internal set; }
        public ClassAvailability Availability { get; internal set; }
        public string UnlockId { get; internal set; }
        public int SoulCost { get; internal set; }
        public int Progress { get; internal set; }
        public int Target { get; internal set; }
        public bool ConditionMet { get; internal set; }
        public bool HasCurrency { get; internal set; }
        public int SigilCost { get; internal set; }
        public string Condition { get; internal set; }
    }

    /// <summary>정본 `18` 시작 덱·`04` Player_Stats·`41` 클래스 게이트의 Core 경계. 화면은 별도 계층이다.</summary>
    public static class ClassSelectionFlow
    {
        private sealed class StartDefinition
        {
            public string Id;
            public int Hp;
            public int Gold;
            public string Relic;
            public string[] Deck;
        }

        private static readonly StartDefinition[] Classes =
        {
            new StartDefinition { Id = "NEC", Hp = 80, Gold = 0, Relic = "REL_BLOOD_CHALICE", Deck = new[] { "NEC_MON_001", "NEC_MON_002", "NEC_MON_003", "NEC_MON_004", "NEC_SKL_001", "NEC_SKL_003", "NEC_ACT_001", "NEU_MON_001", "NEU_MON_003", "NEU_ACT_001" } },
            new StartDefinition { Id = "ELE", Hp = 80, Gold = 0, Relic = "REL_CORRUPT_CHALICE", Deck = new[] { "ELE_MON_001", "ELE_MON_002", "ELE_MON_003", "ELE_MON_004", "ELE_SKL_001", "ELE_SKL_002", "ELE_ACT_001", "NEU_MON_003", "NEU_MON_006", "NEU_ACT_001" } },
            new StartDefinition { Id = "BEA", Hp = 80, Gold = 0, Relic = "REL_ABYSS_HEART", Deck = new[] { "BEA_MON_001", "BEA_MON_002", "BEA_MON_003", "BEA_MON_004", "BEA_SKL_001", "BEA_SKL_003", "BEA_ACT_001", "NEU_MON_003", "NEU_MON_005", "NEU_ACT_001" } },
            new StartDefinition { Id = "HOL", Hp = 85, Gold = 0, Relic = "REL_FORBIDDEN_CANDLE", Deck = new[] { "HOL_MON_001", "HOL_MON_002", "HOL_MON_003", "HOL_MON_004", "HOL_SKL_001", "HOL_SKL_002", "HOL_ACT_001", "NEU_MON_003", "NEU_MON_004", "NEU_ACT_001" } },
            new StartDefinition { Id = "NEU", Hp = 80, Gold = 40, Relic = "REL_CURSED_SKULL", Deck = new[] { "NEU_MON_001", "NEU_MON_002", "NEU_MON_003", "NEU_MON_004", "NEU_MON_005", "NEU_MON_006", "NEU_SKL_001", "NEU_SKL_002", "NEU_ACT_001", "NEU_ACT_002" } }
        };

        public static IReadOnlyList<ClassSelectionOption> List(MetaSaveDTO meta)
        {
            meta = meta ?? MetaSaveDTO.New();
            return Classes.Select(definition =>
            {
                if (MetaProgression.IsClassUnlocked(meta, definition.Id))
                    return new ClassSelectionOption { ClassId = definition.Id, Availability = ClassAvailability.Unlocked };

                string unlockId = "UNL_CLASS_" + definition.Id;
                var progress = MetaProgression.GetUnlockProgress(meta, unlockId);
                return new ClassSelectionOption
                {
                    ClassId = definition.Id,
                    Availability = progress.ConditionMet && progress.HasCurrency ? ClassAvailability.Purchasable : ClassAvailability.Locked,
                    UnlockId = unlockId,
                    SoulCost = progress.SoulCost,
                    SigilCost = progress.SigilCost,
                    Condition = progress.Condition,
                    Progress = progress.Progress,
                    Target = progress.TargetProgress,
                    ConditionMet = progress.ConditionMet,
                    HasCurrency = progress.HasCurrency
                };
            }).ToArray();
        }

        public static string LastSelectedClass(MetaSaveDTO meta)
        {
            string last = meta?.Stats?.LastClass;
            return Classes.Any(c => c.Id == last && MetaProgression.IsClassUnlocked(meta, last)) ? last : "NEC";
        }

        /// <summary>5층 런만 고른 클래스로 시작한다. 1단계 런의 기존 NEC 진입점은 바꾸지 않는다.</summary>
        public static RunState StartNewRun(string runId, long seed, string classId, MetaSaveDTO meta, bool tutorialEnabled = false)
        {
            if (meta == null) meta = MetaSaveDTO.New();
            var definition = Classes.FirstOrDefault(c => c.Id == classId)
                ?? throw new ArgumentException("unknown class " + classId, nameof(classId));
            if (!MetaProgression.IsClassUnlocked(meta, definition.Id))
                throw new InvalidOperationException("class is locked: " + classId);

            var run = RunFlow.NewRun(runId, seed, definition.Id, definition.Hp, definition.Deck,
                new[] { definition.Relic }, tutorialEnabled, RunMode.FiveFloors, meta);
            run.Gold = definition.Gold;
            run.StartCrystal = RuntimePlayer.DefaultMaxCrystal;
            run.UnlockedRelicsAtStart = meta.UnlockedRelics == null ? new List<string>() : meta.UnlockedRelics.Distinct().OrderBy(id => id, StringComparer.Ordinal).ToList();
            (meta.Stats ?? (meta.Stats = new MetaStatsDTO())).LastClass = definition.Id;
            return run;
        }

        public static IReadOnlyList<string> StartDeck(string classId)
        {
            var definition = Classes.FirstOrDefault(c => c.Id == classId)
                ?? throw new ArgumentException("unknown class " + classId, nameof(classId));
            return definition.Deck.ToArray();
        }

        public static int StartHp(string classId) => Find(classId).Hp;

        public static int StartGold(string classId) => Find(classId).Gold;

        private static StartDefinition Find(string classId) => Classes.FirstOrDefault(c => c.Id == classId)
            ?? throw new ArgumentException("unknown class " + classId, nameof(classId));

        public static string StartRelic(string classId)
        {
            var definition = Classes.FirstOrDefault(c => c.Id == classId)
                ?? throw new ArgumentException("unknown class " + classId, nameof(classId));
            return definition.Relic;
        }

        public static bool IsBossRelic(string relicId) => relicId != null && relicId.StartsWith("REL_BOSS_", StringComparison.Ordinal);
    }
}
