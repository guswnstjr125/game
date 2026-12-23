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
            /// <summary>있으면 Name·Effect의 {0}에 클래스 이름을 넣는다.</summary>
            public string ClassId;
        }

        static readonly UnlockText[] UnlockDefinitions =
        {
            new UnlockText { Id = "NEC", ClassId = "NEC", Name = "{0}", Effect = "기본 클래스 · 처음부터 언락" },
            new UnlockText { Id = "UNL_CLASS_ELE", ClassId = "ELE", Name = "{0} 클래스", Effect = "{0} 클래스로 5층 런을 시작할 수 있다." },
            new UnlockText { Id = "UNL_CLASS_BEA", ClassId = "BEA", Name = "{0} 클래스", Effect = "{0} 클래스로 5층 런을 시작할 수 있다." },
            new UnlockText { Id = "UNL_CLASS_HOL", ClassId = "HOL", Name = "{0} 클래스", Effect = "{0} 클래스로 5층 런을 시작할 수 있다." },
            new UnlockText { Id = "UNL_CLASS_NEU", ClassId = "NEU", Name = "{0} 클래스", Effect = "{0} 클래스로 5층 런을 시작할 수 있다." },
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
        readonly UiDisplayText _display;

        /// <param name="display">제품 화면의 이름 조회. 있으면 클래스를 공식 이름으로 보인다.</param>
        public MetaGrowthScreenSession(SaveFileStore store, UiDisplayText display = null)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _display = display;
        }

        public MetaGrowthScreenSession(MetaSaveDTO meta, UiDisplayText display = null)
        {
            _memoryMeta = meta ?? MetaSaveDTO.New();
            _display = display;
        }

        MetaSaveDTO Meta => _store != null ? _store.LoadMeta() : _memoryMeta;
        public int MetaSoul => Meta.MetaSoul;
        public int MetaSigil => Meta.MetaSigil;

        string Fill(string text, string classId)
        {
            if (classId == null) return text;
            string name = ClassSelectScreenSession.NameOf(classId);
            return string.Format(text, _display == null ? name : _display.ClassName(classId, name));
        }

        public IReadOnlyList<MetaUnlockView> Unlocks()
        {
            var meta = Meta;
            return UnlockDefinitions.Select(text =>
            {
                if (text.Id == "NEC")
                    return new MetaUnlockView
                    {
                        UnlockId = text.Id,
                        Name = Fill(text.Name, text.ClassId),
                        Effect = Fill(text.Effect, text.ClassId),
                        ConditionText = "조건 없음",
                        Unlocked = true,
                        PurchaseAvailable = false
                    };
                var progress = MetaProgression.GetUnlockProgress(meta, text.Id);
                return new MetaUnlockView
                {
                    UnlockId = text.Id,
                    Name = Fill(text.Name, text.ClassId),
                    Effect = Fill(text.Effect, text.ClassId),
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
