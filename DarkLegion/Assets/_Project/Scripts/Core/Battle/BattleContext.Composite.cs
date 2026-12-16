using System.Collections.Generic;

namespace DarkLegion.Core
{
    /// <summary>IMP-082 공식 Composite 실행 상태 (전투 단위). 동일 정의 라운드 한도와 토큰 생성 결과.</summary>
    public sealed partial class BattleContext
    {
        private readonly Dictionary<string, (int round, int count)> _compositeRoundSuccess = new Dictionary<string, (int, int)>();
        private readonly List<OfficialTokenCreationResult> _officialTokenCreations = new List<OfficialTokenCreationResult>();

        /// <summary>이번 전투의 공식 토큰 생성 결과, 시도 순서 (`RD08-K02`).</summary>
        public IReadOnlyList<OfficialTokenCreationResult> OfficialTokenCreations => _officialTokenCreations.AsReadOnly();

        /// <summary>효과 정의의 이번 라운드 성공 수. 라운드가 바뀌면 0이다 (라운드 종료 초기화).</summary>
        internal int CompositeRoundSuccessCount(string effectId) =>
            _compositeRoundSuccess.TryGetValue(effectId, out var entry) && entry.round == Turn ? entry.count : 0;

        internal void RecordCompositeRoundSuccess(string effectId) =>
            _compositeRoundSuccess[effectId] = (Turn, CompositeRoundSuccessCount(effectId) + 1);

        internal OfficialTokenCreationResult BeginOfficialTokenCreation(string effectId, string definitionId, int requested)
        {
            var result = new OfficialTokenCreationResult(effectId, definitionId, requested);
            _officialTokenCreations.Add(result);
            return result;
        }

        /// <summary>비용 확정 뒤 효과가 실행되지 않은 사유 (사건 진단, 상태 변화 없음).</summary>
        internal void RecordCompositeSkip(string effectId, RuntimeCard source, string reason) =>
            RecordDiagnostic($"CompositeSkipped:{effectId}:{reason}");

        /// <summary>기간형 DEF 버프 (IMP-088 `DefAdd`). 살아 있는 아군에게 같은 정의는 하나만 걸린다 (중첩·갱신 없음).</summary>
        internal bool TryApplyTimedDefenseBuff(RuntimeMonster target, string definitionId, int amount, int rounds)
        {
            if (amount <= 0 || rounds <= 0 || string.IsNullOrEmpty(definitionId) || IsBattleEnded
                || !IsValidLiveUnit(target, requireTargetable: false) || !Allies.Contains(target)) return false;
            return target.Statuses.AddTimedDefenseBuff(definitionId, amount, rounds, this);
        }
    }
}
