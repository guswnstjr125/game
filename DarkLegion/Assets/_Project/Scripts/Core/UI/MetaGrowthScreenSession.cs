using System;
using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    public sealed class MetaUnlockView
    {
        public string UnlockId;
        public string Name;
        public string Effect;
        public string ConditionText;
        public int SoulCost;
        public int SigilCost;
        public bool Unlocked;
        public bool PurchaseAvailable;
    }

    public sealed class MetaAchievementView
    {
        public string AchievementId;
        public string Name;
        public string ConditionText;
        public int SoulReward;
        public int SigilReward;
        public bool Achieved;
        public int Progress;
        public int Target;
    }

    /// <summary>메타 화면에 필요한 표시 데이터와 구매 명령. 판정·영속화는 Core API에 위임한다 (`41`).</summary>
    public sealed class MetaGrowthScreenSession
    {
        sealed class UnlockText
        {
            public string Id;
            public string Name;
            public string Effect;
        }

        static readonly UnlockText[] UnlockDefinitions =
        {
            new UnlockText { Id = "NEC", Name = "네크로맨서", Effect = "기본 클래스 · 처음부터 언락" },
            new UnlockText { Id = "UNL_CLASS_ELE", Name = "정령 클래스", Effect = "정령 클래스로 5층 런을 시작할 수 있다." },
            new UnlockText { Id = "UNL_CLASS_BEA", Name = "야수 클래스", Effect = "야수 클래스로 5층 런을 시작할 수 있다." },
            new UnlockText { Id = "UNL_CLASS_HOL", Name = "신성 클래스", Effect = "신성 클래스로 5층 런을 시작할 수 있다." },
            new UnlockText { Id = "UNL_CLASS_NEU", Name = "무속성 클래스", Effect = "무속성 클래스로 5층 런을 시작할 수 있다." },
            new UnlockText { Id = "UNL_CARD_RARE_T1", Name = "Rare 카드 풀", Effect = "카드 보상에 Rare 카드가 포함된다." },
            new UnlockText { Id = "UNL_CARD_LEG", Name = "Legendary 카드 풀", Effect = "카드 보상에 Legendary 카드가 포함된다." }
        };

        static readonly Dictionary<string, string> ConditionLabels = new Dictionary<string, string>
        {
            ["None"] = "조건 없음",
            ["ClearFloor1_x3"] = "1층 클리어 3회",
            ["ClearFloor2Once"] = "2층 클리어 1회",
            ["ClearFloor3Once"] = "3층 클리어 1회",
            ["ClearFloor4Once"] = "4층 클리어 1회",
            ["ClearFloor4"] = "4층 클리어 1회"
        };

        readonly SaveFileStore _store;
        readonly MetaSaveDTO _memoryMeta;

        public MetaGrowthScreenSession(SaveFileStore store) => _store = store ?? throw new ArgumentNullException(nameof(store));
        public MetaGrowthScreenSession(MetaSaveDTO meta) => _memoryMeta = meta ?? MetaSaveDTO.New();

        MetaSaveDTO Meta => _store != null ? _store.LoadMeta() : _memoryMeta;
        public int MetaSoul => Meta.MetaSoul;
        public int MetaSigil => Meta.MetaSigil;

        public IReadOnlyList<MetaUnlockView> Unlocks()
        {
            var meta = Meta;
            return UnlockDefinitions.Select(text =>
            {
                if (text.Id == "NEC")
                    return new MetaUnlockView
                    {
                        UnlockId = text.Id,
                        Name = text.Name,
                        Effect = text.Effect,
                        ConditionText = "조건 없음",
                        Unlocked = true,
                        PurchaseAvailable = false
                    };
                var progress = MetaProgression.GetUnlockProgress(meta, text.Id);
                return new MetaUnlockView
                {
                    UnlockId = text.Id,
                    Name = text.Name,
                    Effect = text.Effect,
                    ConditionText = ConditionLabels.TryGetValue(progress.Condition ?? "", out string label)
                        ? label + (progress.TargetProgress > 0 ? " " + progress.Progress + "/" + progress.TargetProgress : "")
                        : progress.Condition,
                    SoulCost = progress.SoulCost,
                    SigilCost = progress.SigilCost,
                    Unlocked = progress.Unlocked,
                    PurchaseAvailable = !progress.Unlocked && progress.ConditionMet && progress.HasCurrency
                };
            }).ToArray();
        }

        public IReadOnlyList<MetaAchievementView> Achievements() => MetaProgression.ListAchievementProgress(Meta);

        public MetaUnlockResult Purchase(string unlockId)
        {
            if (_store != null) return _store.PurchaseUnlockAndPersist(unlockId);
            return MetaProgression.PurchaseUnlock(_memoryMeta, unlockId);
        }
    }
}
