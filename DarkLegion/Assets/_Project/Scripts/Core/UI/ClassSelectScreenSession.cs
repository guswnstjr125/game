using System;
using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    public sealed class ClassSelectRow
    {
        public string ClassId;
        public string Name;
        public ClassAvailability Availability;
        /// <summary>선택해 5층 런을 시작할 수 있다.</summary>
        public bool Selectable;
        public int Hp;
        public int Gold;
        public string RelicId;
        public int DeckCount;
        /// <summary>해금 조건·재화 안내. 이미 해금이면 빈 문자열.</summary>
        public string UnlockText = "";
    }

    /// <summary>
    /// 5층 모드 클래스 선택 화면의 규칙 경계 (`41`). 표시 정보는 <see cref="ClassSelectionFlow"/>의 값만 쓰고,
    /// 시작은 <see cref="ClassSelectionFlow.StartNewRun"/>을 그대로 부른다. 해금 구매 UI는 다음 단계다.
    /// </summary>
    public sealed class ClassSelectScreenSession
    {
        // 공식 ClassDef의 displayName과 같은 이름. 제품 화면은 UiDisplayText로 공식 이름을 먼저 읽는다. NEU는 공식 행이 없다.
        static readonly Dictionary<string, string> Names = new Dictionary<string, string>
        {
            ["NEC"] = "사령술사",
            ["ELE"] = "원소술사",
            ["BEA"] = "야수",
            ["HOL"] = "성자",
            ["NEU"] = "무속성"
        };

        readonly MetaSaveDTO _meta;

        public ClassSelectScreenSession(MetaSaveDTO meta)
        {
            _meta = meta ?? MetaSaveDTO.New();
        }

        public int MetaSoul => _meta.MetaSoul;
        public int MetaSigil => _meta.MetaSigil;
        public string DefaultClassId => ClassSelectionFlow.LastSelectedClass(_meta);

        public static string NameOf(string classId) => Names.TryGetValue(classId, out string name) ? name : classId;

        public IReadOnlyList<ClassSelectRow> Rows() => ClassSelectionFlow.List(_meta).Select(option =>
        {
            var row = new ClassSelectRow
            {
                ClassId = option.ClassId,
                Name = NameOf(option.ClassId),
                Availability = option.Availability,
                Selectable = option.Availability == ClassAvailability.Unlocked,
                Hp = ClassSelectionFlow.StartHp(option.ClassId),
                Gold = ClassSelectionFlow.StartGold(option.ClassId),
                RelicId = ClassSelectionFlow.StartRelic(option.ClassId),
                DeckCount = ClassSelectionFlow.StartDeck(option.ClassId).Count
            };
            if (option.Availability != ClassAvailability.Unlocked) row.UnlockText = UnlockText(option);
            return row;
        }).ToArray();

        static string UnlockText(ClassSelectionOption option)
        {
            string condition = ConditionLabel(option.Condition, option.Progress, option.Target);
            string cost = "영혼 " + option.SoulCost + (option.SigilCost > 0 ? " 인장 " + option.SigilCost : "");
            string state = option.ConditionMet ? "조건 충족" : "조건 미충족";
            string currency = option.HasCurrency ? "재화 충분" : "재화 부족";
            return "잠김\n" + condition + "\n해금 비용 " + cost + "\n" + state + " · " + currency;
        }

        static string ConditionLabel(string condition, int progress, int target)
        {
            switch (condition)
            {
                case "None": return "해금 조건: 없음";
                case "ClearFloor2Once": return "해금 조건: 2층 클리어 " + progress + "/" + target;
                case "ClearFloor3Once": return "해금 조건: 3층 클리어 " + progress + "/" + target;
                case "ClearFloor4Once": return "해금 조건: 4층 클리어 " + progress + "/" + target;
                default: return "해금 조건: " + condition;
            }
        }

        /// <summary>고른 클래스로 5층 런을 만든다. 잠긴 클래스면 Core가 예외를 던진다.</summary>
        public RunState Start(string runId, long seed, string classId, bool tutorialEnabled) =>
            ClassSelectionFlow.StartNewRun(runId, seed, classId, _meta, tutorialEnabled);
    }
}
