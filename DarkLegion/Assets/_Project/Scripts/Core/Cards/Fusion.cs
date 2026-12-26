using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>
    /// 융합 카탈로그 (`RD-09` §3 F01, 공식 전투 융합 <see cref="FusionRules"/>·<see cref="OfficialProductCatalog"/>·<see cref="GameDataLoader"/> 사용).
    /// 레거시 영구 융합(<c>FusionSystem</c>)은 LG-04에서 제거되었다.
    /// </summary>
    public sealed class FusionCatalog
    {
        private readonly Dictionary<(string, string), (string recipe, string result)> _fixed = new Dictionary<(string, string), (string, string)>();
        private readonly Dictionary<(string, int), List<(string card, int weight)>> _pools = new Dictionary<(string, int), List<(string, int)>>();
        private readonly Dictionary<(string, int), List<string>> _commons = new Dictionary<(string, int), List<string>>();
        private readonly HashSet<string> _classMimics = new HashSet<string>();

        /// <summary>융합 때 상대 재료의 클래스로 취급하는 카드 (`09` Monster_Effects FusionAsClass, 모방 슬라임, D-70).</summary>
        public void AddClassMimic(string cardId) => _classMimics.Add(cardId);

        public bool IsClassMimic(string cardId) => cardId != null && _classMimics.Contains(cardId);

        public void AddFixed(string recipeId, string cardA, string cardB, string resultCard)
        {
            _fixed[Key(cardA, cardB)] = (recipeId, resultCard);
            if (recipeId != null) _recipes[recipeId] = (cardA, cardB, resultCard);
        }

        private readonly Dictionary<string, (string a, string b, string result)> _recipes =
            new Dictionary<string, (string, string, string)>();

        /// <summary>
        /// 레시피 ID로 재료 정의 2개와 결과 정의를 찾는다 (`RD-09` §3 F01, IMP-025A). 고정 레시피 등록(<see cref="AddFixed"/>)을 그대로 쓴다.
        /// 재료는 정의 ID이며 순서는 의미가 없다 (선택 순서와 무관한 다중 집합 비교).
        /// </summary>
        public bool TryGetRecipe(string recipeId, out string cardA, out string cardB, out string result)
        {
            if (recipeId != null && _recipes.TryGetValue(recipeId, out var r))
            {
                cardA = r.a;
                cardB = r.b;
                result = r.result;
                return true;
            }
            cardA = cardB = result = null;
            return false;
        }

        public void AddPool(string poolKey, int inputLevel, string resultCard, int weight)
        {
            if (weight <= 0) return;
            if (!_pools.TryGetValue((poolKey, inputLevel), out var list)) _pools[(poolKey, inputLevel)] = list = new List<(string, int)>();
            list.Add((resultCard, weight));
        }

        /// <summary>풀이 비었을 때 대체 결과: 재료 A 클래스 Lv+1 Common 카드 (`13` §3.4).</summary>
        public void SetCommonFallback(string cardClass, int resultLevel, params string[] cards) => _commons[(cardClass, resultLevel)] = cards.ToList();

        /// <summary>등록된 고정 레시피 (검사·대조용).</summary>
        public IEnumerable<(string recipe, string a, string b, string result)> FixedRecipes =>
            _fixed.Select(kv => (kv.Value.recipe, kv.Key.Item1, kv.Key.Item2, kv.Value.result));

        public bool TryGetFixed(string cardA, string cardB, out string recipeId, out string result)
        {
            if (_fixed.TryGetValue(Key(cardA, cardB), out var r))
            {
                recipeId = r.recipe;
                result = r.result;
                return true;
            }
            recipeId = result = null;
            return false;
        }

        public IReadOnlyList<(string card, int weight)> Pool(string poolKey, int inputLevel) =>
            _pools.TryGetValue((poolKey, inputLevel), out var l) ? l : (IReadOnlyList<(string, int)>)new List<(string, int)>();

        public IReadOnlyList<string> Commons(string cardClass, int resultLevel) =>
            _commons.TryGetValue((cardClass, resultLevel), out var l) ? l : (IReadOnlyList<string>)new List<string>();

        private static (string, string) Key(string a, string b) => string.CompareOrdinal(a, b) <= 0 ? (a, b) : (b, a);
    }
}
