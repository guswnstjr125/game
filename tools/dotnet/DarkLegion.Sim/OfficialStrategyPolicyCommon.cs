using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    /// <summary>IMP-061A 공식 독립 전략 봇 정책 식별자.</summary>
    public static class OfficialStrategyPolicyIds
    {
        public const string Tempo = "BOT-TEMPO";
        public const string Survive = "BOT-SURVIVE";
        public const string Synergy = "BOT-SYNERGY";

        public static readonly IReadOnlyList<string> All = Array.AsReadOnly(new[]
        {
            Tempo,
            Survive,
            Synergy
        });
    }

    /// <summary>
    /// 공식 전략 봇 3종 및 시험 정책 생성·식별 레지스트리 (IMP-061A).
    /// 호출할 때마다 상태를 공유하지 않는 독립 인스턴스를 생성한다.
    /// </summary>
    public static class OfficialStrategyPolicies
    {
        public static bool IsOfficialStrategyPolicyId(string policyId) =>
            string.Equals(policyId, OfficialStrategyPolicyIds.Tempo, StringComparison.Ordinal)
            || string.Equals(policyId, OfficialStrategyPolicyIds.Survive, StringComparison.Ordinal)
            || string.Equals(policyId, OfficialStrategyPolicyIds.Synergy, StringComparison.Ordinal);

        public static BotTempoPolicy CreateTempo(OfficialProductCatalog catalog = null) =>
            new BotTempoPolicy(catalog);

        public static BotSurvivePolicy CreateSurvive(OfficialProductCatalog catalog = null) =>
            new BotSurvivePolicy(catalog);

        public static BotSynergyPolicy CreateSynergy(OfficialProductCatalog catalog = null) =>
            new BotSynergyPolicy(catalog);

        public static IOfficialSimulationPolicy Create(string policyId, OfficialProductCatalog catalog = null)
        {
            if (string.Equals(policyId, OfficialStrategyPolicyIds.Tempo, StringComparison.Ordinal))
                return CreateTempo(catalog);
            if (string.Equals(policyId, OfficialStrategyPolicyIds.Survive, StringComparison.Ordinal))
                return CreateSurvive(catalog);
            if (string.Equals(policyId, OfficialStrategyPolicyIds.Synergy, StringComparison.Ordinal))
                return CreateSynergy(catalog);
            if (string.Equals(policyId, "test-minimal-deterministic", StringComparison.Ordinal))
                return new MinimalOfficialTestPolicy();

            throw new ArgumentException("지원하지 않는 공식 시뮬레이터 정책 ID입니다: " + (policyId ?? "<null>"), nameof(policyId));
        }
    }

    /// <summary>
    /// 플레이어에게 공개된 정적 공식 카탈로그 메타데이터(<see cref="OfficialProductCatalog"/>)만으로
    /// 카드·몬스터·레시피·진화 경로를 읽기 전용으로 해석한다.
    /// 런타임 비공개 상태, 미래 드로우 순서, 숨겨진 적 행동, Core RNG에는 일절 접근하지 않는다.
    /// </summary>
    public sealed class OfficialPublicCatalogKnowledge
    {
        private static readonly Lazy<OfficialPublicCatalogKnowledge> DefaultInstance =
            new Lazy<OfficialPublicCatalogKnowledge>(() => new OfficialPublicCatalogKnowledge(DesignDataFiles.LoadOfficial()));

        private readonly Dictionary<string, OfficialPublicCardInfo> _cards;
        private readonly Dictionary<string, OfficialPublicMonsterInfo> _monsters;
        private readonly Dictionary<string, OfficialPublicRecipeInfo> _recipes;
        private readonly HashSet<string> _fusionMaterialMonsterIds;
        private readonly HashSet<string> _evolvableMonsterIds;
        private readonly HashSet<string> _seedRequiredMonsterIds;
        private readonly HashSet<string> _topCardIds;

        public string ContentFingerprint { get; }

        public static OfficialPublicCatalogKnowledge Default => DefaultInstance.Value;

        public static OfficialPublicCatalogKnowledge For(OfficialProductCatalog catalog) =>
            catalog == null ? Default : new OfficialPublicCatalogKnowledge(catalog);

        private OfficialPublicCatalogKnowledge(OfficialProductCatalog catalog)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            ContentFingerprint = catalog.ContentFingerprint ?? string.Empty;
            _topCardIds = new HashSet<string>(catalog.TopCardIds ?? Array.Empty<string>(), StringComparer.Ordinal);
            _fusionMaterialMonsterIds = new HashSet<string>(StringComparer.Ordinal);
            _evolvableMonsterIds = new HashSet<string>(StringComparer.Ordinal);
            _seedRequiredMonsterIds = new HashSet<string>(StringComparer.Ordinal);
            _recipes = new Dictionary<string, OfficialPublicRecipeInfo>(StringComparer.Ordinal);
            _monsters = new Dictionary<string, OfficialPublicMonsterInfo>(StringComparer.Ordinal);
            _cards = new Dictionary<string, OfficialPublicCardInfo>(StringComparer.Ordinal);

            var schema = catalog.Raw.Schema;
            var effectsById = new Dictionary<string, DataRow>(StringComparer.Ordinal);
            foreach (var row in schema.RowsOf(SchemaTableNames.EffectDef))
                effectsById[row.Str("id")] = row;

            foreach (var row in schema.RowsOf(SchemaTableNames.EvolutionPathDef))
            {
                string fromId = row.Str("fromMonsterId");
                if (!string.IsNullOrEmpty(fromId))
                {
                    _evolvableMonsterIds.Add(fromId);
                    if (row.TryGetRaw("requiresActivation", out object reqObj) && reqObj is bool req && req)
                        _seedRequiredMonsterIds.Add(fromId);
                }
            }

            foreach (var row in schema.RowsOf(SchemaTableNames.AllyMonsterDef))
            {
                string id = row.Str("id");
                int hp = row.Int("hp");
                int atk = row.Int("atk");
                int def = row.Int("def");
                string kind = row.Str("kind");
                string taunt = row.ContainsColumn("taunt") ? row.Str("taunt") : string.Empty;
                var effectIds = ExtractStringList(row, "effectId", "effectIds");
                var traits = ClassifyEffects(effectIds, effectsById);
                var info = new OfficialPublicMonsterInfo(
                    id,
                    hp,
                    atk,
                    def,
                    string.Equals(kind, "Token", StringComparison.Ordinal),
                    string.Equals(taunt, "Defensive", StringComparison.Ordinal),
                    _evolvableMonsterIds.Contains(id),
                    _seedRequiredMonsterIds.Contains(id),
                    traits);
                _monsters[id] = info;
                if (catalog.MonsterIdToRuntimeCardId != null
                    && catalog.MonsterIdToRuntimeCardId.TryGetValue(id, out string runtimeId)
                    && !string.IsNullOrEmpty(runtimeId))
                {
                    _monsters[runtimeId] = info;
                    if (_evolvableMonsterIds.Contains(id)) _evolvableMonsterIds.Add(runtimeId);
                    if (_seedRequiredMonsterIds.Contains(id)) _seedRequiredMonsterIds.Add(runtimeId);
                }
            }

            foreach (var row in schema.RowsOf(SchemaTableNames.FusionRecipeDef))
            {
                string id = row.Str("id");
                string matA = row.Str("materialAId");
                string matB = row.Str("materialBId");
                string resultId = row.Str("resultMonsterId");
                if (!string.IsNullOrEmpty(matA))
                {
                    _fusionMaterialMonsterIds.Add(matA);
                    if (catalog.MonsterIdToRuntimeCardId != null && catalog.MonsterIdToRuntimeCardId.TryGetValue(matA, out string rA))
                        _fusionMaterialMonsterIds.Add(rA);
                }
                if (!string.IsNullOrEmpty(matB))
                {
                    _fusionMaterialMonsterIds.Add(matB);
                    if (catalog.MonsterIdToRuntimeCardId != null && catalog.MonsterIdToRuntimeCardId.TryGetValue(matB, out string rB))
                        _fusionMaterialMonsterIds.Add(rB);
                }
                _monsters.TryGetValue(resultId, out var resMonster);
                _recipes[id] = new OfficialPublicRecipeInfo(id, matA, matB, resultId, resMonster);
            }

            var cardRowsById = new Dictionary<string, DataRow>(StringComparer.Ordinal);
            foreach (var row in schema.RowsOf(SchemaTableNames.CardDef))
                cardRowsById[row.Str("id")] = row;

            foreach (string cardId in catalog.Cards.Ids)
            {
                var def = catalog.Cards.Get(cardId);
                if (def == null) continue;
                cardRowsById.TryGetValue(cardId, out var cardRow);
                string monsterId = cardRow != null && cardRow.ContainsColumn("allyMonsterId") ? cardRow.Str("allyMonsterId") : null;
                if (string.IsNullOrEmpty(monsterId) && def.Type == CardType.Monster)
                    monsterId = cardId.Replace("_C_", "_M_");

                OfficialPublicMonsterInfo monsterInfo = null;
                if (!string.IsNullOrEmpty(monsterId))
                    _monsters.TryGetValue(monsterId, out monsterInfo);

                var effectIds = cardRow != null ? ExtractStringList(cardRow, "effectId", "effectIds") : Array.Empty<string>();
                var effectFlags = ClassifyEffects(effectIds, effectsById);
                if (def.Trap != null && !string.IsNullOrEmpty(def.Trap.EffectId) && !effectIds.Contains(def.Trap.EffectId, StringComparer.Ordinal))
                {
                    var expanded = effectIds.Concat(new[] { def.Trap.EffectId }).ToArray();
                    effectFlags = ClassifyEffects(expanded, effectsById);
                }

                var inputType = CardInputFlow.TypeOf(def);
                bool isSacrifice = inputType == CardInputType.Sacrifice
                    || inputType == CardInputType.SacrificeEnemy
                    || inputType == CardInputType.SacrificeReserve
                    || inputType == CardInputType.OptionalSacrifice
                    || (def.SacrificeMax ?? 0) > 0;
                bool isRevive = inputType == CardInputType.Revive;
                bool isToken = inputType == CardInputType.Token || effectFlags.CreatesToken;
                bool isFusion = def.IsFusionCard || inputType == CardInputType.Fusion;
                bool isElementImbue = def.ImbuesElement || inputType == CardInputType.AllyElement;
                bool isFusionMaterial = !string.IsNullOrEmpty(monsterId) && _fusionMaterialMonsterIds.Contains(monsterId);
                bool isEvolvable = (!string.IsNullOrEmpty(monsterId) && _evolvableMonsterIds.Contains(monsterId))
                    || (monsterInfo != null && monsterInfo.IsEvolvable);
                bool needsSeed = !string.IsNullOrEmpty(monsterId) && _seedRequiredMonsterIds.Contains(monsterId);

                _cards[cardId] = new OfficialPublicCardInfo(
                    cardId: cardId,
                    monsterId: monsterId,
                    classId: NormalizeClassCode(def.Class, cardId),
                    type: def.Type,
                    inputType: inputType,
                    cost: def.Cost,
                    isTopCard: _topCardIds.Contains(cardId),
                    isCurse: def.Type == CardType.Curse,
                    isTrap: def.Trap != null,
                    exhaust: def.Exhaust,
                    hp: monsterInfo != null ? monsterInfo.Hp : def.Hp,
                    atk: monsterInfo != null ? monsterInfo.Atk : def.Atk,
                    def: monsterInfo != null ? monsterInfo.Def : def.Def,
                    defensiveTaunt: def.DefensiveTaunt || (monsterInfo != null && monsterInfo.DefensiveTaunt),
                    transformsByElement: def.TransformsByElement,
                    nativeElement: def.NativeElement,
                    isSacrifice: isSacrifice,
                    createsToken: isToken,
                    isFusion: isFusion,
                    isElementImbue: isElementImbue,
                    isFusionMaterial: isFusionMaterial,
                    activatesEvolution: def.ActivatesEvolution,
                    isEvolvable: isEvolvable,
                    needsEvolutionSeed: needsSeed,
                    isRevive: isRevive,
                    effects: effectFlags,
                    monsterTraits: monsterInfo?.Traits ?? OfficialPublicEffectFlags.Empty);
            }
        }

        public OfficialPublicCardInfo GetCard(string cardId) =>
            cardId != null && _cards.TryGetValue(cardId, out var info) ? info : null;

        public OfficialPublicMonsterInfo GetMonster(string monsterId) =>
            monsterId != null && _monsters.TryGetValue(monsterId, out var info) ? info : null;

        public OfficialPublicRecipeInfo GetRecipe(string recipeId) =>
            recipeId != null && _recipes.TryGetValue(recipeId, out var info) ? info : null;

        public bool IsFusionMaterial(string monsterOrCardId)
        {
            if (string.IsNullOrEmpty(monsterOrCardId)) return false;
            if (_fusionMaterialMonsterIds.Contains(monsterOrCardId)) return true;
            var card = GetCard(monsterOrCardId);
            return card != null && card.IsFusionMaterial;
        }

        public bool IsEvolvableMonster(string monsterOrCardId)
        {
            if (string.IsNullOrEmpty(monsterOrCardId)) return false;
            if (_evolvableMonsterIds.Contains(monsterOrCardId)) return true;
            var card = GetCard(monsterOrCardId);
            return card != null && card.IsEvolvable;
        }

        public IReadOnlyList<OfficialPublicRecipeInfo> FindRecipesUsing(string monsterId)
        {
            if (string.IsNullOrEmpty(monsterId)) return Array.Empty<OfficialPublicRecipeInfo>();
            return _recipes.Values
                .Where(r => string.Equals(r.MaterialAId, monsterId, StringComparison.Ordinal)
                         || string.Equals(r.MaterialBId, monsterId, StringComparison.Ordinal))
                .OrderBy(r => r.RecipeId, StringComparer.Ordinal)
                .ToArray();
        }

        private static string NormalizeClassCode(string rawClass, string cardId)
        {
            if (!string.IsNullOrWhiteSpace(rawClass))
            {
                string trimmed = rawClass.StartsWith("CLASS.", StringComparison.Ordinal)
                    ? rawClass.Substring("CLASS.".Length)
                    : rawClass;
                return trimmed;
            }
            if (cardId != null)
            {
                if (cardId.Contains("_NEC_")) return "NEC";
                if (cardId.Contains("_ELE_")) return "ELE";
                if (cardId.Contains("_BEA_")) return "BEA";
                if (cardId.Contains("_HOL_")) return "HOL";
            }
            return "COM";
        }

        private static IReadOnlyList<string> ExtractStringList(DataRow row, string singleKey, string listKey)
        {
            var list = new List<string>();
            if (row.ContainsColumn(singleKey))
            {
                string single = row.Str(singleKey);
                if (!string.IsNullOrWhiteSpace(single)) list.Add(single);
            }
            if (row.ContainsColumn(listKey) && row.TryGetRaw(listKey, out object raw) && raw is IEnumerable<object> seq)
            {
                foreach (var item in seq)
                {
                    if (item is string s && !string.IsNullOrWhiteSpace(s))
                        list.Add(s);
                }
            }
            return list;
        }

        private static OfficialPublicEffectFlags ClassifyEffects(
            IReadOnlyList<string> effectIds,
            Dictionary<string, DataRow> effectsById)
        {
            if (effectIds == null || effectIds.Count == 0) return OfficialPublicEffectFlags.Empty;
            int dmg = 0;
            bool area = false;
            int shield = 0;
            bool allShield = false;
            int heal = 0;
            bool burn = false, poison = false, weak = false, bind = false, stun = false, vuln = false;
            bool atkBuff = false, defBuff = false, extraAtk = false, draw = false, crystal = false, removeStatus = false;
            bool token = false, evoBoost = false, deathSac = false, burnSyn = false, healRevSyn = false;

            foreach (string eid in effectIds)
            {
                if (!effectsById.TryGetValue(eid, out var row)) continue;
                string kind = row.Str("kind");
                string scope = row.ContainsColumn("targetScope") ? row.Str("targetScope") : string.Empty;
                string trigger = row.ContainsColumn("triggerEvent") ? row.Str("triggerEvent") : string.Empty;
                string statusId = row.ContainsColumn("statusId") ? row.Str("statusId") : string.Empty;
                int amount = row.ContainsColumn("amount") ? row.Int("amount") : 0;

                if (scope.Contains("AllEnemy")) area = true;
                if (scope.Contains("AllLivingAlly") || scope.Contains("AllOtherAlly")) allShield = allShield || kind == "Shield";
                if (scope.Contains("Evolvable") || trigger.Contains("Evolved")) evoBoost = true;
                if (trigger.Contains("Sacrifice") || trigger.Contains("Death") || trigger.Contains("Died")) deathSac = true;
                if (trigger.Contains("Heal") || trigger.Contains("Revive")) healRevSyn = true;

                switch (kind)
                {
                    case "Damage":
                        dmg = Math.Max(dmg, amount > 0 ? amount : 3);
                        break;
                    case "Shield":
                        shield = Math.Max(shield, amount > 0 ? amount : 3);
                        break;
                    case "Heal":
                        heal = Math.Max(heal, amount > 0 ? amount : 4);
                        healRevSyn = true;
                        break;
                    case "ApplyStatus":
                        MarkStatus(statusId, ref burn, ref poison, ref weak, ref bind, ref stun, ref vuln);
                        break;
                    case "AllyAtkAdd":
                        atkBuff = true;
                        break;
                    case "ExtraAttack":
                        extraAtk = true;
                        break;
                    case "Draw":
                        draw = true;
                        break;
                    case "CrystalGain":
                    case "CrystalRefund":
                        crystal = true;
                        break;
                    case "RemoveStatus":
                        removeStatus = true;
                        break;
                    case "CreateToken":
                        token = true;
                        break;
                    case "Composite":
                        InspectCompositeBranches(
                            row,
                            ref dmg, ref area, ref shield, ref allShield, ref heal,
                            ref burn, ref poison, ref weak, ref bind, ref stun, ref vuln,
                            ref atkBuff, ref defBuff, ref extraAtk, ref draw, ref crystal,
                            ref removeStatus, ref token, ref evoBoost, ref deathSac, ref burnSyn, ref healRevSyn);
                        break;
                }
            }

            return new OfficialPublicEffectFlags(
                damageAmount: dmg,
                isAreaDamage: area,
                shieldAmount: shield,
                isAllAllyShield: allShield,
                healAmount: heal,
                appliesBurn: burn,
                appliesPoison: poison,
                appliesWeak: weak,
                appliesBind: bind,
                appliesStun: stun,
                appliesVulnerable: vuln,
                grantsAtkBuff: atkBuff,
                grantsDefBuff: defBuff,
                grantsExtraAttack: extraAtk,
                drawsCards: draw,
                gainsCrystal: crystal,
                removesStatus: removeStatus,
                createsToken: token,
                boostsEvolution: evoBoost,
                hasDeathOrSacrificeSynergy: deathSac,
                hasBurnSynergy: burnSyn || burn,
                hasHealOrReviveSynergy: healRevSyn || heal > 0);
        }

        private static void MarkStatus(string statusId, ref bool burn, ref bool poison, ref bool weak, ref bool bind, ref bool stun, ref bool vuln)
        {
            if (string.IsNullOrEmpty(statusId)) return;
            if (statusId.IndexOf("BURN", StringComparison.OrdinalIgnoreCase) >= 0) burn = true;
            if (statusId.IndexOf("POISON", StringComparison.OrdinalIgnoreCase) >= 0) poison = true;
            if (statusId.IndexOf("WEAK", StringComparison.OrdinalIgnoreCase) >= 0) weak = true;
            if (statusId.IndexOf("BIND", StringComparison.OrdinalIgnoreCase) >= 0) bind = true;
            if (statusId.IndexOf("STUN", StringComparison.OrdinalIgnoreCase) >= 0) stun = true;
            if (statusId.IndexOf("VULN", StringComparison.OrdinalIgnoreCase) >= 0) vuln = true;
        }

        private static void InspectCompositeBranches(
            DataRow row,
            ref int dmg, ref bool area, ref int shield, ref bool allShield, ref int heal,
            ref bool burn, ref bool poison, ref bool weak, ref bool bind, ref bool stun, ref bool vuln,
            ref bool atkBuff, ref bool defBuff, ref bool extraAtk, ref bool draw, ref bool crystal,
            ref bool removeStatus, ref bool token, ref bool evoBoost, ref bool deathSac, ref bool burnSyn, ref bool healRevSyn)
        {
            if (!row.TryGetRaw("branches", out object rawBranches) || !(rawBranches is IEnumerable<object> branches))
                return;

            foreach (var bObj in branches)
            {
                if (!(bObj is IReadOnlyDictionary<string, object> branch)) continue;
                string target = branch.TryGetValue("target", out var tObj) && tObj is string ts ? ts : string.Empty;
                string when = branch.TryGetValue("when", out var wObj) && wObj is string ws ? ws : string.Empty;
                if (target.Contains("AllEnemy") || target.Contains("LockedEnemy")) area = true;
                if (target.Contains("Evolvable")) evoBoost = true;
                if (when.Contains("Burn")) burnSyn = true;
                if (when.Contains("Wolf") || when.Contains("Evolv")) evoBoost = true;

                if (!branch.TryGetValue("steps", out var stepsObj) || !(stepsObj is IEnumerable<object> steps)) continue;
                foreach (var sObj in steps)
                {
                    if (!(sObj is IReadOnlyDictionary<string, object> step)) continue;
                    string op = step.TryGetValue("op", out var opObj) && opObj is string os ? os : string.Empty;
                    int amt = step.TryGetValue("amount", out var aObj) ? TryToInt(aObj) : 0;
                    string sid = step.TryGetValue("statusId", out var sIdObj) && sIdObj is string ss ? ss : string.Empty;
                    if (op.IndexOf("Damage", StringComparison.OrdinalIgnoreCase) >= 0)
                        dmg = Math.Max(dmg, amt > 0 ? amt : 3);
                    if (op.IndexOf("Shield", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        shield = Math.Max(shield, amt > 0 ? amt : 3);
                        if (target.Contains("All") || target.Contains("OtherLiving")) allShield = true;
                    }
                    if (op.IndexOf("Heal", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        heal = Math.Max(heal, amt > 0 ? amt : 4);
                        healRevSyn = true;
                    }
                    if (op.IndexOf("Revive", StringComparison.OrdinalIgnoreCase) >= 0) healRevSyn = true;
                    if (op.IndexOf("Status", StringComparison.OrdinalIgnoreCase) >= 0 || !string.IsNullOrEmpty(sid))
                        MarkStatus(sid, ref burn, ref poison, ref weak, ref bind, ref stun, ref vuln);
                    if (op.IndexOf("Atk", StringComparison.OrdinalIgnoreCase) >= 0) atkBuff = true;
                    if (op.IndexOf("Def", StringComparison.OrdinalIgnoreCase) >= 0) defBuff = true;
                    if (op.IndexOf("ExtraAttack", StringComparison.OrdinalIgnoreCase) >= 0) extraAtk = true;
                    if (op.IndexOf("Draw", StringComparison.OrdinalIgnoreCase) >= 0) draw = true;
                    if (op.IndexOf("Crystal", StringComparison.OrdinalIgnoreCase) >= 0) crystal = true;
                    if (op.IndexOf("RemoveStatus", StringComparison.OrdinalIgnoreCase) >= 0) removeStatus = true;
                    if (op.IndexOf("Token", StringComparison.OrdinalIgnoreCase) >= 0) token = true;
                    if (op.IndexOf("Evolv", StringComparison.OrdinalIgnoreCase) >= 0) evoBoost = true;
                    if (op.IndexOf("DeathTrait", StringComparison.OrdinalIgnoreCase) >= 0) deathSac = true;
                    if (op.IndexOf("Burn", StringComparison.OrdinalIgnoreCase) >= 0) burnSyn = true;
                }
            }
        }

        private static int TryToInt(object obj)
        {
            if (obj is int i) return i;
            if (obj is long l) return (int)l;
            if (obj is double d) return (int)d;
            if (obj is string s && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)) return parsed;
            return 0;
        }
    }

    public sealed class OfficialPublicEffectFlags
    {
        public static readonly OfficialPublicEffectFlags Empty = new OfficialPublicEffectFlags();

        public int DamageAmount { get; }
        public bool DealsDamage => DamageAmount > 0;
        public bool IsAreaDamage { get; }
        public int ShieldAmount { get; }
        public bool GrantsShield => ShieldAmount > 0;
        public bool IsAllAllyShield { get; }
        public int HealAmount { get; }
        public bool GrantsHeal => HealAmount > 0;
        public bool AppliesBurn { get; }
        public bool AppliesPoison { get; }
        public bool AppliesWeak { get; }
        public bool AppliesBind { get; }
        public bool AppliesStun { get; }
        public bool AppliesVulnerable { get; }
        public bool GrantsAtkBuff { get; }
        public bool GrantsDefBuff { get; }
        public bool GrantsExtraAttack { get; }
        public bool DrawsCards { get; }
        public bool GainsCrystal { get; }
        public bool RemovesStatus { get; }
        public bool CreatesToken { get; }
        public bool BoostsEvolution { get; }
        public bool HasDeathOrSacrificeSynergy { get; }
        public bool HasBurnSynergy { get; }
        public bool HasHealOrReviveSynergy { get; }

        public OfficialPublicEffectFlags(
            int damageAmount = 0,
            bool isAreaDamage = false,
            int shieldAmount = 0,
            bool isAllAllyShield = false,
            int healAmount = 0,
            bool appliesBurn = false,
            bool appliesPoison = false,
            bool appliesWeak = false,
            bool appliesBind = false,
            bool appliesStun = false,
            bool appliesVulnerable = false,
            bool grantsAtkBuff = false,
            bool grantsDefBuff = false,
            bool grantsExtraAttack = false,
            bool drawsCards = false,
            bool gainsCrystal = false,
            bool removesStatus = false,
            bool createsToken = false,
            bool boostsEvolution = false,
            bool hasDeathOrSacrificeSynergy = false,
            bool hasBurnSynergy = false,
            bool hasHealOrReviveSynergy = false)
        {
            DamageAmount = damageAmount;
            IsAreaDamage = isAreaDamage;
            ShieldAmount = shieldAmount;
            IsAllAllyShield = isAllAllyShield;
            HealAmount = healAmount;
            AppliesBurn = appliesBurn;
            AppliesPoison = appliesPoison;
            AppliesWeak = appliesWeak;
            AppliesBind = appliesBind;
            AppliesStun = appliesStun;
            AppliesVulnerable = appliesVulnerable;
            GrantsAtkBuff = grantsAtkBuff;
            GrantsDefBuff = grantsDefBuff;
            GrantsExtraAttack = grantsExtraAttack;
            DrawsCards = drawsCards;
            GainsCrystal = gainsCrystal;
            RemovesStatus = removesStatus;
            CreatesToken = createsToken;
            BoostsEvolution = boostsEvolution;
            HasDeathOrSacrificeSynergy = hasDeathOrSacrificeSynergy;
            HasBurnSynergy = hasBurnSynergy;
            HasHealOrReviveSynergy = hasHealOrReviveSynergy;
        }
    }

    public sealed class OfficialPublicMonsterInfo
    {
        public string MonsterId { get; }
        public int Hp { get; }
        public int Atk { get; }
        public int Def { get; }
        public bool IsToken { get; }
        public bool DefensiveTaunt { get; }
        public bool IsEvolvable { get; }
        public bool NeedsEvolutionSeed { get; }
        public OfficialPublicEffectFlags Traits { get; }

        public OfficialPublicMonsterInfo(
            string monsterId, int hp, int atk, int def, bool isToken, bool defensiveTaunt,
            bool isEvolvable, bool needsEvolutionSeed, OfficialPublicEffectFlags traits)
        {
            MonsterId = monsterId;
            Hp = hp;
            Atk = atk;
            Def = def;
            IsToken = isToken;
            DefensiveTaunt = defensiveTaunt;
            IsEvolvable = isEvolvable;
            NeedsEvolutionSeed = needsEvolutionSeed;
            Traits = traits ?? OfficialPublicEffectFlags.Empty;
        }
    }

    public sealed class OfficialPublicRecipeInfo
    {
        public string RecipeId { get; }
        public string MaterialAId { get; }
        public string MaterialBId { get; }
        public string ResultMonsterId { get; }
        public OfficialPublicMonsterInfo ResultMonster { get; }

        public OfficialPublicRecipeInfo(string recipeId, string matA, string matB, string resultId, OfficialPublicMonsterInfo resultMonster)
        {
            RecipeId = recipeId;
            MaterialAId = matA;
            MaterialBId = matB;
            ResultMonsterId = resultId;
            ResultMonster = resultMonster;
        }
    }

    public sealed class OfficialPublicCardInfo
    {
        public string CardId { get; }
        public string MonsterId { get; }
        public string ClassId { get; }
        public CardType Type { get; }
        public CardInputType InputType { get; }
        public int Cost { get; }
        public bool IsTopCard { get; }
        public bool IsCurse { get; }
        public bool IsTrap { get; }
        public bool Exhaust { get; }
        public int Hp { get; }
        public int Atk { get; }
        public int Def { get; }
        public bool DefensiveTaunt { get; }
        public bool TransformsByElement { get; }
        public ElementKind? NativeElement { get; }
        public bool IsSacrifice { get; }
        public bool CreatesToken { get; }
        public bool IsFusion { get; }
        public bool IsElementImbue { get; }
        public bool IsFusionMaterial { get; }
        public bool ActivatesEvolution { get; }
        public bool IsEvolvable { get; }
        public bool NeedsEvolutionSeed { get; }
        public bool IsRevive { get; }
        public OfficialPublicEffectFlags Effects { get; }
        public OfficialPublicEffectFlags MonsterTraits { get; }

        public OfficialPublicCardInfo(
            string cardId, string monsterId, string classId, CardType type, CardInputType inputType,
            int cost, bool isTopCard, bool isCurse, bool isTrap, bool exhaust,
            int hp, int atk, int def, bool defensiveTaunt, bool transformsByElement, ElementKind? nativeElement,
            bool isSacrifice, bool createsToken, bool isFusion, bool isElementImbue, bool isFusionMaterial,
            bool activatesEvolution, bool isEvolvable, bool needsEvolutionSeed, bool isRevive,
            OfficialPublicEffectFlags effects, OfficialPublicEffectFlags monsterTraits)
        {
            CardId = cardId;
            MonsterId = monsterId;
            ClassId = classId;
            Type = type;
            InputType = inputType;
            Cost = cost;
            IsTopCard = isTopCard;
            IsCurse = isCurse;
            IsTrap = isTrap;
            Exhaust = exhaust;
            Hp = hp;
            Atk = atk;
            Def = def;
            DefensiveTaunt = defensiveTaunt;
            TransformsByElement = transformsByElement;
            NativeElement = nativeElement;
            IsSacrifice = isSacrifice;
            CreatesToken = createsToken;
            IsFusion = isFusion;
            IsElementImbue = isElementImbue;
            IsFusionMaterial = isFusionMaterial;
            ActivatesEvolution = activatesEvolution;
            IsEvolvable = isEvolvable;
            NeedsEvolutionSeed = needsEvolutionSeed;
            IsRevive = isRevive;
            Effects = effects ?? OfficialPublicEffectFlags.Empty;
            MonsterTraits = monsterTraits ?? OfficialPublicEffectFlags.Empty;
        }
    }

    /// <summary>공개된 <see cref="OfficialSimBattleState"/>만으로 계산하는 읽기 전용 전투 관측 요약.</summary>
    public sealed class OfficialBattleObservation
    {
        public OfficialSimBattleState Battle { get; }
        public IReadOnlyList<OfficialSimSlotView> LivingAllies { get; }
        public IReadOnlyList<OfficialSimSlotView> VisibleEnemies { get; }
        public Dictionary<string, OfficialSimSlotView> AlliesById { get; }
        public Dictionary<string, OfficialSimSlotView> EnemiesById { get; }
        public Dictionary<int, OfficialSimHandCardView> HandByInstanceId { get; }
        public int EmptyAllySlots { get; }
        public int TotalVisibleEnemyThreat { get; }
        public int DirectPlayerThreat { get; }
        public bool AnyExecuteRisk { get; }
        public bool PlayerInLethalDanger { get; }
        public int TotalAllyHpDeficit { get; }

        private OfficialBattleObservation(
            OfficialSimBattleState battle,
            IReadOnlyList<OfficialSimSlotView> allies,
            IReadOnlyList<OfficialSimSlotView> enemies,
            Dictionary<string, OfficialSimSlotView> alliesById,
            Dictionary<string, OfficialSimSlotView> enemiesById,
            Dictionary<int, OfficialSimHandCardView> handByInstanceId,
            int emptySlots,
            int totalThreat,
            int directPlayerThreat,
            bool anyExecuteRisk,
            bool lethalDanger,
            int totalAllyDeficit)
        {
            Battle = battle;
            LivingAllies = allies;
            VisibleEnemies = enemies;
            AlliesById = alliesById;
            EnemiesById = enemiesById;
            HandByInstanceId = handByInstanceId;
            EmptyAllySlots = emptySlots;
            TotalVisibleEnemyThreat = totalThreat;
            DirectPlayerThreat = directPlayerThreat;
            AnyExecuteRisk = anyExecuteRisk;
            PlayerInLethalDanger = lethalDanger;
            TotalAllyHpDeficit = totalAllyDeficit;
        }

        public static OfficialBattleObservation Analyze(OfficialSimBattleState battle)
        {
            if (battle == null) return null;
            var allies = new List<OfficialSimSlotView>();
            var alliesById = new Dictionary<string, OfficialSimSlotView>(StringComparer.Ordinal);
            int occupiedAllies = 0;
            int allyDeficit = 0;

            foreach (var slot in battle.Allies ?? Array.Empty<OfficialSimSlotView>())
            {
                if (slot != null && slot.Occupied && !slot.Hidden && slot.Hp > 0 && !string.IsNullOrEmpty(slot.UnitId))
                {
                    occupiedAllies++;
                    allies.Add(slot);
                    alliesById[slot.UnitId] = slot;
                    allyDeficit += Math.Max(0, slot.MaxHp - slot.Hp);
                }
            }

            var enemies = new List<OfficialSimSlotView>();
            var enemiesById = new Dictionary<string, OfficialSimSlotView>(StringComparer.Ordinal);
            void AddEnemy(OfficialSimSlotView slot)
            {
                if (slot != null && slot.Occupied && !slot.Hidden && slot.Hp > 0 && !string.IsNullOrEmpty(slot.UnitId)
                    && !enemiesById.ContainsKey(slot.UnitId))
                {
                    enemies.Add(slot);
                    enemiesById[slot.UnitId] = slot;
                }
            }

            foreach (var slot in battle.Enemies ?? Array.Empty<OfficialSimSlotView>())
                AddEnemy(slot);
            if (battle.Boss != null)
                AddEnemy(battle.Boss);

            int totalThreat = 0;
            int directPlayerThreat = battle.IncomingDamage;
            bool executeRisk = false;
            foreach (var enemy in enemies)
            {
                int est = EstimateEnemyVisibleThreat(enemy);
                totalThreat += est;
                if (enemy.IntentInfo != null)
                {
                    if (enemy.IntentInfo.ExecuteRisk) executeRisk = true;
                    if (enemy.IntentInfo.TargetsPlayer && enemy.IntentInfo.PlayerDamage > 0)
                        directPlayerThreat = Math.Max(directPlayerThreat, enemy.IntentInfo.PlayerDamage);
                }
            }

            var handMap = new Dictionary<int, OfficialSimHandCardView>();
            foreach (var hc in battle.Hand ?? Array.Empty<OfficialSimHandCardView>())
            {
                if (hc != null) handMap[hc.InstanceId] = hc;
            }

            bool lethalDanger = directPlayerThreat >= battle.PlayerHp + battle.PlayerShield
                || (battle.PlayerHp <= Math.Max(14, battle.PlayerMaxHp / 4) && directPlayerThreat > 0);

            return new OfficialBattleObservation(
                battle,
                allies,
                enemies,
                alliesById,
                enemiesById,
                handMap,
                Math.Max(0, 4 - occupiedAllies),
                totalThreat,
                directPlayerThreat,
                executeRisk,
                lethalDanger,
                allyDeficit);
        }

        public static int EstimateEnemyVisibleThreat(OfficialSimSlotView enemy)
        {
            if (enemy == null || enemy.Hidden) return 0;
            var info = enemy.IntentInfo;
            if (info == null) return Math.Max(1, enemy.Atk);
            if (info.Blocked) return 0;
            int repeat = Math.Max(1, info.Repeat);
            int dmg = info.DamageKnown ? Math.Max(0, info.Damage) * repeat : Math.Max(1, enemy.Atk) * repeat;
            if (info.Action == IntentAction.Area)
                dmg = Math.Max(dmg, (info.DamageKnown ? info.Damage : enemy.Atk) * 2);
            if (info.Action == IntentAction.Execution || info.ExecuteRisk) dmg += 20;
            if (info.TargetsPlayer) dmg += Math.Max(0, info.PlayerDamage);
            if (!string.IsNullOrEmpty(info.StatusId)) dmg += Math.Max(2, info.StatusAmount * 2);
            if (info.SummonRequest > 0) dmg += info.SummonRequest * 4;
            return dmg;
        }

        public static int EstimateAttackDamage(OfficialSimSlotView attacker, OfficialSimSlotView target)
        {
            if (attacker == null || target == null) return 0;
            double atk = attacker.Atk;
            if (HasStatus(attacker, "WEAK")) atk *= 0.75;
            double raw = atk - target.Def;
            if (HasStatus(target, "VULN")) raw *= 1.5;
            return Math.Max(1, (int)Math.Floor(raw));
        }

        public static int EstimateCounterDamage(OfficialSimSlotView defender, OfficialSimSlotView attacker)
        {
            if (defender == null || attacker == null || defender.Atk <= 0) return 0;
            double atk = defender.Atk;
            if (HasStatus(defender, "WEAK")) atk *= 0.75;
            if (atk <= 0) return 0;
            double raw = atk - attacker.Def;
            if (HasStatus(attacker, "VULN")) raw *= 1.5;
            return Math.Max(1, (int)Math.Floor(raw));
        }

        public static int EffectiveHp(OfficialSimSlotView unit) =>
            unit == null ? 0 : Math.Max(0, unit.Hp) + Math.Max(0, unit.Shield);

        public static bool HasStatus(OfficialSimSlotView unit, string keyword)
        {
            if (unit?.Statuses == null) return false;
            foreach (var st in unit.Statuses)
            {
                if (st != null && st.Amount > 0
                    && ((st.OfficialId != null && st.OfficialId.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0)
                        || (st.Name != null && st.Name.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0)))
                {
                    return true;
                }
            }
            return false;
        }

        public static int StatusAmount(OfficialSimSlotView unit, string keyword)
        {
            if (unit?.Statuses == null) return 0;
            int total = 0;
            foreach (var st in unit.Statuses)
            {
                if (st != null && st.Amount > 0
                    && ((st.OfficialId != null && st.OfficialId.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0)
                        || (st.Name != null && st.Name.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0)))
                {
                    total += st.Amount;
                }
            }
            return total;
        }

        public bool IsAllyTargetedByEnemy(string allyUnitId)
        {
            if (string.IsNullOrEmpty(allyUnitId)) return false;
            foreach (var e in VisibleEnemies)
            {
                if (e.IntentInfo == null || e.IntentInfo.Blocked) continue;
                if (string.Equals(e.IntentInfo.TargetUnitId, allyUnitId, StringComparison.Ordinal)) return true;
                if (e.IntentInfo.AreaUnitIds != null && e.IntentInfo.AreaUnitIds.Contains(allyUnitId, StringComparer.Ordinal)) return true;
            }
            return false;
        }

        public int IncomingThreatToAlly(string allyUnitId)
        {
            if (string.IsNullOrEmpty(allyUnitId)) return 0;
            int sum = 0;
            foreach (var e in VisibleEnemies)
            {
                if (e.IntentInfo == null || e.IntentInfo.Blocked) continue;
                bool hits = string.Equals(e.IntentInfo.TargetUnitId, allyUnitId, StringComparison.Ordinal)
                    || (e.IntentInfo.AreaUnitIds != null && e.IntentInfo.AreaUnitIds.Contains(allyUnitId, StringComparer.Ordinal));
                if (!hits) continue;
                int repeat = Math.Max(1, e.IntentInfo.Repeat);
                int dmg = e.IntentInfo.DamageKnown ? e.IntentInfo.Damage * repeat : Math.Max(1, e.Atk) * repeat;
                sum += dmg;
                if (e.IntentInfo.ExecuteRisk) sum += 15;
            }
            return sum;
        }
    }

    /// <summary>
    /// 3종 공식 독립 전략 봇 정책의 공통 추상 기반.
    /// - 공유 가변 상태 0: 모든 결정은 입력 <see cref="OfficialSimState"/> + <paramref name="legalCommands"/> + 읽기 전용 공개 카탈로그만으로 계산한다.
    /// - 결정적 동점 처리 계약: 후보 입력 순서가 섞여도 동일한 최선 합법 명령을 선택한다 (V10).
    /// - 합법 명령 외 생성 0: 항상 <paramref name="legalCommands"/> 원소 중 하나만 반환한다.
    /// </summary>
    public abstract class OfficialStrategyPolicyBase : IOfficialSimulationPolicy
    {
        protected readonly OfficialPublicCatalogKnowledge Knowledge;

        public abstract string PolicyId { get; }
        public virtual string PolicyVersion => "1.0";

        protected OfficialStrategyPolicyBase(OfficialProductCatalog catalog = null)
        {
            Knowledge = OfficialPublicCatalogKnowledge.For(catalog);
        }

        public virtual void BeginRun(OfficialSimRunContext context) { }
        public virtual void BeginBattle(OfficialSimBattleContext context) { }

        public OfficialSimCommand SelectCommand(OfficialSimState state, IReadOnlyList<OfficialSimCommand> legalCommands)
        {
            if (legalCommands == null || legalCommands.Count == 0) return null;
            if (state == null) return PickDeterministically(legalCommands, _ => (0L, 0));

            var battleObs = state.Battle != null ? OfficialBattleObservation.Analyze(state.Battle) : null;
            return PickDeterministically(legalCommands, cmd => EvaluateCommand(state, battleObs, legalCommands, cmd));
        }

        /// <summary>각 독립 정책이 (주요 점수, 정책 내 우선순위 티어)를 반환한다. 높은 값이 우선한다.</summary>
        protected abstract (long Score, int Tier) EvaluateCommand(
            OfficialSimState state,
            OfficialBattleObservation battleObs,
            IReadOnlyList<OfficialSimCommand> legalCommands,
            OfficialSimCommand command);

        /// <summary>
        /// 입력 목록 순서와 무관한 완전 결정적 동점 처리기 (V10).
        /// 1) Score 내림차순 → 2) Tier 내림차순 → 3) Kind 오름차순 → 4) Key Ordinal 오름차순 →
        /// 5) CardInstanceId → 6) ChoiceIndex → 7) RemoveCardInstanceId → 8) Generation 오름차순.
        /// </summary>
        internal static OfficialSimCommand PickDeterministically(
            IReadOnlyList<OfficialSimCommand> legalCommands,
            Func<OfficialSimCommand, (long Score, int Tier)> scorer)
        {
            OfficialSimCommand best = null;
            long bestScore = long.MinValue;
            int bestTier = int.MinValue;

            for (int i = 0; i < legalCommands.Count; i++)
            {
                var cmd = legalCommands[i];
                if (cmd == null) continue;
                var (score, tier) = scorer(cmd);
                if (best == null || IsBetter(score, tier, cmd, bestScore, bestTier, best))
                {
                    best = cmd;
                    bestScore = score;
                    bestTier = tier;
                }
            }
            return best;
        }

        private static bool IsBetter(
            long score, int tier, OfficialSimCommand cmd,
            long bestScore, int bestTier, OfficialSimCommand best)
        {
            if (score != bestScore) return score > bestScore;
            if (tier != bestTier) return tier > bestTier;
            if (cmd.Kind != best.Kind) return (int)cmd.Kind < (int)best.Kind;
            int keyCmp = string.CompareOrdinal(cmd.Key, best.Key);
            if (keyCmp != 0) return keyCmp < 0;
            if (cmd.CardInstanceId != best.CardInstanceId) return cmd.CardInstanceId < best.CardInstanceId;
            int choiceA = cmd.ChoiceIndex ?? int.MinValue;
            int choiceB = best.ChoiceIndex ?? int.MinValue;
            if (choiceA != choiceB) return choiceA < choiceB;
            int remA = cmd.RemoveCardInstanceId ?? int.MinValue;
            int remB = best.RemoveCardInstanceId ?? int.MinValue;
            if (remA != remB) return remA < remB;
            return cmd.Generation < best.Generation;
        }

        /// <summary>
        /// 자동 공격은 개별 공격을 대신 내려 줄 뿐이므로(RD05-R13~R17), 그 안에서 실제로 나갈 공격보다 높게 평가하지 않는다 (IMP-062 FIX-01).
        /// 한 단계 자동 공격은 명령에 적힌 공격자와 대상 그대로 본다. 전체 자동 공격은 중간에 다시 고를 수 없으므로
        /// 공격할 수 있는 모든 아군이 모든 적에게 남은 횟수만큼 이어 공격하고 반격을 맞는 경우 가운데 가장 낮은 값을 쓴다.
        /// </summary>
        /// <param name="attack">그 정책 자신의 개별 공격 평가. 셋째 인자는 반격을 맞기 직전의 공격자 유효 체력이다.</param>
        protected static long CapByOwnAttacks(OfficialBattleObservation obs, OfficialSimCommand cmd, long cap,
            Func<OfficialSimSlotView, OfficialSimSlotView, int, long> attack)
        {
            if (cmd.Kind == OfficialSimCommandKind.AutoAttackStep
                && obs.AlliesById.TryGetValue(cmd.AttackerUnitId ?? string.Empty, out var attacker)
                && obs.EnemiesById.TryGetValue(cmd.TargetUnitId ?? string.Empty, out var target))
            {
                return Math.Min(cap, attack(attacker, target, OfficialBattleObservation.EffectiveHp(attacker)));
            }

            long worst = cap;
            foreach (var ally in obs.LivingAllies)
            {
                if (ally.Readiness != AttackReadiness.Ready) continue;
                foreach (var enemy in obs.VisibleEnemies)
                {
                    int earlierCounters = Math.Max(0, ally.AttacksLeft - 1) * OfficialBattleObservation.EstimateCounterDamage(enemy, ally);
                    worst = Math.Min(worst, attack(ally, enemy, OfficialBattleObservation.EffectiveHp(ally) - earlierCounters));
                }
            }
            return worst;
        }

        protected static string LookupCardIdByInstance(OfficialSimState state, int instanceId)
        {
            if (state?.Deck != null)
            {
                for (int i = 0; i < state.Deck.Count; i++)
                {
                    if (state.Deck[i].InstanceId == instanceId)
                        return state.Deck[i].CardId;
                }
            }
            if (state?.Battle?.Hand != null)
            {
                for (int i = 0; i < state.Battle.Hand.Count; i++)
                {
                    if (state.Battle.Hand[i].InstanceId == instanceId)
                        return state.Battle.Hand[i].CardId;
                }
            }
            return null;
        }

        protected static int ParseInstanceId(string key) =>
            int.TryParse(key, NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) ? id : -1;

        protected static int CountCardInDeck(OfficialSimState state, string cardId)
        {
            if (state?.Deck == null || string.IsNullOrEmpty(cardId)) return 0;
            int count = 0;
            for (int i = 0; i < state.Deck.Count; i++)
            {
                if (string.Equals(state.Deck[i].CardId, cardId, StringComparison.Ordinal))
                    count++;
            }
            return count;
        }

        protected static int CountCursesInDeck(OfficialSimState state, OfficialPublicCatalogKnowledge knowledge)
        {
            if (state?.Deck == null) return 0;
            int count = 0;
            for (int i = 0; i < state.Deck.Count; i++)
            {
                var info = knowledge.GetCard(state.Deck[i].CardId);
                if (info != null && info.IsCurse) count++;
            }
            return count;
        }

        protected static int ResolveHandCost(OfficialBattleObservation obs, OfficialSimCommand cmd, OfficialPublicCardInfo info)
        {
            if (obs != null && obs.HandByInstanceId.TryGetValue(cmd.CardInstanceId, out var hc))
                return Math.Max(0, hc.Cost);
            return info != null ? Math.Max(0, info.Cost) : 1;
        }

        /// <summary>
        /// 공통 상점 비저주 카드 제거 합리성 평가 (IMP-064 BAL-05).
        /// 덱 크기·최소 몬스터 보호·TOP 보호·기회비용(유물·핵심 버프·우수 카드 &gt; 비저주 제거 &gt; 상점 이탈)을 유지하며
        /// 각 정책 자신의 카드 평가 함수로 현재 덱 평균보다 뚜렷하게 약한 비저주 카드를 압축 대상으로 선택한다.
        /// </summary>
        protected (long Score, int Tier) EvaluateNonCurseShopRemoval(
            OfficialSimState state,
            OfficialSimCommand cmd,
            Func<OfficialSimState, string, long> deckCardScorer,
            int minDeckSize = 13,
            int minMonsters = 5)
        {
            if (state?.Deck == null || state.Deck.Count < minDeckSize || cmd == null || string.IsNullOrEmpty(cmd.CardId))
                return (190L, 2);

            var info = Knowledge.GetCard(cmd.CardId);
            if (info == null || info.IsCurse || info.IsTopCard)
                return (190L, 2);

            long Intrinsic(string cid) => deckCardScorer(state, cid) + CountCardInDeck(state, cid) * 55L;

            int monsterCount = 0;
            long sumKeep = 0;
            int nonCurseCount = 0;
            for (int i = 0; i < state.Deck.Count; i++)
            {
                var di = Knowledge.GetCard(state.Deck[i].CardId);
                if (di == null || di.IsCurse) continue;
                if (di.Type == CardType.Monster) monsterCount++;
                sumKeep += Intrinsic(state.Deck[i].CardId);
                nonCurseCount++;
            }

            if (info.Type == CardType.Monster && monsterCount <= minMonsters)
                return (190L, 2);
            if (nonCurseCount < minDeckSize)
                return (190L, 2);

            long keepValue = Intrinsic(cmd.CardId);
            long avgKeep = sumKeep / nonCurseCount;
            long deficit = avgKeep - keepValue;
            bool isBasicCommonSkill = string.Equals(cmd.CardId, "RD15_C_COM_SS01", StringComparison.Ordinal)
                || string.Equals(cmd.CardId, "RD15_C_COM_SS02", StringComparison.Ordinal)
                || string.Equals(cmd.CardId, "RD15_C_COM_SS03", StringComparison.Ordinal);

            if (deficit < 120L && keepValue > 420L && !(isBasicCommonSkill && deficit >= 60L))
                return (190L, 2);

            long bonus = (isBasicCommonSkill ? 120L : 0L) + Math.Max(0L, state.Deck.Count - minDeckSize) * 12L;
            long score = 430L + Math.Max(0L, deficit) / 3L + bonus;
            if (score > 650L) score = 650L;
            return (score, 6);
        }
    }
}
