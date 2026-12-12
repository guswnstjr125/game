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
        public bool HasUnlockRecord { get; internal set; }
        public int SigilCost { get; internal set; }
        public string Condition { get; internal set; }
    }

    /// <summary>정본 `18` 시작 덱·`04` Player_Stats·`41` 클래스 게이트의 Core 경계. 화면은 별도 계층이다.</summary>
    public static class ClassSelectionFlow
    {
        public const int MvpStartHp = 80;

        public static bool IsMvpPlayable(string classId) =>
            classId == "NEC" || classId == "ELE" || classId == "BEA" || classId == "HOL";

        internal static void RequireMvpClass(string classId, string parameter)
        {
            if (classId == "NEU")
                throw new InvalidOperationException("NEU is not playable in MVP");
            if (!IsMvpPlayable(classId))
                throw new ArgumentException("unknown class " + classId, parameter);
        }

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
            new StartDefinition { Id = "NEC", Hp = MvpStartHp, Gold = 0, Relic = "REL_BLOOD_CHALICE", Deck = new[] { "NEC_MON_001", "NEC_MON_002", "NEC_MON_003", "NEC_MON_004", "NEC_SKL_001", "NEC_SKL_003", "NEC_ACT_001", "NEU_MON_001", "NEU_MON_003", "NEU_ACT_001" } },
            new StartDefinition { Id = "ELE", Hp = MvpStartHp, Gold = 0, Relic = "REL_CORRUPT_CHALICE", Deck = new[] { "ELE_MON_001", "ELE_MON_002", "ELE_MON_003", "ELE_MON_004", "ELE_SKL_001", "ELE_SKL_002", "ELE_ACT_001", "NEU_MON_003", "NEU_MON_006", "NEU_ACT_001" } },
            new StartDefinition { Id = "BEA", Hp = MvpStartHp, Gold = 0, Relic = "REL_ABYSS_HEART", Deck = new[] { "BEA_MON_001", "BEA_MON_002", "BEA_MON_003", "BEA_MON_004", "BEA_SKL_001", "BEA_SKL_003", "BEA_ACT_001", "NEU_MON_003", "NEU_MON_005", "NEU_ACT_001" } },
            new StartDefinition { Id = "HOL", Hp = MvpStartHp, Gold = 0, Relic = "REL_FORBIDDEN_CANDLE", Deck = new[] { "HOL_MON_001", "HOL_MON_002", "HOL_MON_003", "HOL_MON_004", "HOL_SKL_001", "HOL_SKL_002", "HOL_ACT_001", "NEU_MON_003", "NEU_MON_004", "NEU_ACT_001" } },
            new StartDefinition { Id = "NEU", Hp = 80, Gold = 40, Relic = "REL_CURSED_SKULL", Deck = new[] { "NEU_MON_001", "NEU_MON_002", "NEU_MON_003", "NEU_MON_004", "NEU_MON_005", "NEU_MON_006", "NEU_SKL_001", "NEU_SKL_002", "NEU_ACT_001", "NEU_ACT_002" } }
        };

        public static IReadOnlyList<ClassSelectionOption> List(MetaSaveDTO meta)
        {
            meta = meta ?? MetaSaveDTO.New();
            return Classes.Select(definition =>
            {
                if (definition.Id == "NEU")
                {
                    var wins = meta.Stats?.ClassWins;
                    int progressCount = Classes.Count(c => IsMvpPlayable(c.Id)
                        && wins != null && wins.TryGetValue(c.Id, out int count) && count > 0);
                    return new ClassSelectionOption
                    {
                        ClassId = definition.Id,
                        Availability = ClassAvailability.Locked,
                        HasUnlockRecord = MetaProgression.IsClassUnlocked(meta, definition.Id),
                        Progress = progressCount,
                        Target = 4,
                        ConditionMet = progressCount == 4,
                        Condition = "기본 4클래스 정상 클리어"
                    };
                }
                if (MetaProgression.IsClassUnlocked(meta, definition.Id))
                    return new ClassSelectionOption { ClassId = definition.Id, Availability = ClassAvailability.Unlocked, HasUnlockRecord = true };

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
            return IsMvpPlayable(last) && MetaProgression.IsClassUnlocked(meta, last) ? last : "NEC";
        }

        /// <summary>
        /// 5층 런만 고른 클래스로 시작한다. 1단계 런의 기존 NEC 진입점은 바꾸지 않는다.
        /// 성공하면 마지막 선택 클래스를 프로필 사본에 남기는 기존 동작을 유지하고, 거부(예외)면 프로필을 바꾸지 않는다.
        /// 정산 대기 차단은 런 슬롯을 함께 보는 <see cref="TryStartNewRun"/>이 맡는다 (IMP-028).
        /// </summary>
        public static RunState StartNewRun(string runId, long seed, string classId, MetaSaveDTO meta, bool tutorialEnabled = false)
        {
            if (meta == null) meta = MetaSaveDTO.New();
            if (string.IsNullOrWhiteSpace(runId)) throw new ArgumentException("run id is required", nameof(runId));
            RequireMvpClass(classId, nameof(classId));
            var definition = Find(classId);
            if (!MetaProgression.IsClassUnlocked(meta, definition.Id))
                throw new InvalidOperationException("class is locked: " + classId);
            if (string.Equals(runId, meta.LastSettledRunId, StringComparison.Ordinal))
                throw new InvalidOperationException("run id already settled: " + runId);

            var run = BuildRun(runId, seed, definition, meta, tutorialEnabled);
            (meta.Stats ?? (meta.Stats = new MetaStatsDTO())).LastClass = definition.Id;
            return run;
        }

        /// <summary>
        /// 새 런 시작 요청을 판정한다. 아무 상태도 바꾸지 않는다 (`RD-13` C01·C03·S02).
        /// 순서: 프로필 조회 가능 → 정산 대기 없음 → 런 ID 유효·미사용 → 클래스 정의 → MVP 플레이 지원 → 프로필 개방.
        /// </summary>
        public static RunStartStatus CheckStart(string runId, string classId, RunStartProfile profile)
        {
            if (profile == null || !profile.IsAvailable) return RunStartStatus.ProfileUnavailable;
            if (profile.HasPendingSettlement) return RunStartStatus.PendingSettlement;
            if (string.IsNullOrWhiteSpace(runId)) return RunStartStatus.InvalidRunId;
            if (string.Equals(runId, profile.ActiveRunId, StringComparison.Ordinal)
                || string.Equals(runId, profile.LastSettledRunId, StringComparison.Ordinal))
                return RunStartStatus.RunIdInUse;
            if (classId == null || !Classes.Any(c => c.Id == classId)) return RunStartStatus.UnknownClass;
            if (!IsMvpPlayable(classId)) return RunStartStatus.ClassNotPlayable;
            if (!profile.IsClassUnlocked(classId)) return RunStartStatus.ClassLocked;
            return RunStartStatus.Started;
        }

        /// <summary>
        /// 프로필 조회 스냅샷으로 새 런을 시작한다. 거부는 예외 대신 이유 키로 돌려주며, 런·프로필·저장·난수를 바꾸지 않는다.
        /// 성공해도 프로필을 바꾸지 않는다 (조회와 변경 분리). 런 ID는 호출자가 발급한다.
        /// </summary>
        public static RunStartResult TryStartNewRun(string runId, long seed, string classId, RunStartProfile profile, bool tutorialEnabled = false)
        {
            var status = CheckStart(runId, classId, profile);
            if (status != RunStartStatus.Started) return new RunStartResult(status, null);
            return new RunStartResult(status, BuildRun(runId, seed, Find(classId), profile.DetachedUnlocks(), tutorialEnabled));
        }

        private static RunState BuildRun(string runId, long seed, StartDefinition definition, MetaSaveDTO unlocks, bool tutorialEnabled)
        {
            var run = RunFlow.NewRun(runId, seed, definition.Id, definition.Hp, definition.Deck,
                new[] { definition.Relic }, tutorialEnabled, RunMode.FiveFloors, unlocks);
            run.Gold = definition.Gold;
            run.InitializeMap();
            run.StartCrystal = RuntimePlayer.DefaultMaxCrystal;
            run.UnlockedRelicsAtStart = unlocks.UnlockedRelics == null ? new List<string>() : unlocks.UnlockedRelics.Distinct().OrderBy(id => id, StringComparer.Ordinal).ToList();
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
