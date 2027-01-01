using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>IMP-082가 실행하는 공식 Composite 패밀리 (`RD-18` §6.2).</summary>
    public enum OfficialCompositeFamily
    {
        /// <summary>`LockedEnemyMonsters`: 고정 적 몬스터 집합 상태 부여 (독분 뿌리기).</summary>
        F6,
        /// <summary>`SelectedDiscardCard`: 버린 더미 원본 몬스터 카드 회수 (새벽의 이장).</summary>
        F7,
        /// <summary>`AllySlots`: 토큰 생성 + 생성 개체 Shield (후열 교대, 발굴 신호).</summary>
        F8,
        /// <summary>`OtherLivingAllies`: 다음 라운드 종료까지 ATK (뼈의 분배).</summary>
        F9
    }

    /// <summary>
    /// 공식 아군 몬스터 직접 공격 후 상태 특성 (`EFF.MON.NEC.TK03` 역병 해골, IMP-082 D-03 B).
    /// `AfterDirectAttack`·`DirectAttackTarget`·`SurvivingTargetOnly`·`limitScope Round`·`ActualPoisonGainAtLeastOne` 형태만 받는다.
    /// </summary>
    public sealed class OfficialAllyAttackTrait
    {
        public string EffectId { get; }
        public StatusType Status { get; }
        public int Amount { get; }
        /// <summary>개체별 라운드 성공 한도 (`limitCount`).</summary>
        public int RoundLimit { get; }

        internal OfficialAllyAttackTrait(string effectId, StatusType status, int amount, int roundLimit)
        {
            EffectId = effectId;
            Status = status;
            Amount = amount;
            RoundLimit = roundLimit;
        }
    }

    /// <summary>공식 토큰 `AllyMonsterDef` (`kind: Token`). 능력치와 특성은 공식 행에서만 읽는다.</summary>
    public sealed class OfficialTokenDefinition
    {
        public string Id { get; }
        public int Hp { get; }
        public int Atk { get; }
        public int Def { get; }
        /// <summary>직접 공격 후 특성. 특성이 없는 토큰은 null.</summary>
        public OfficialAllyAttackTrait AfterDirectAttackTrait { get; }

        private OfficialTokenDefinition(string id, int hp, int atk, int def, OfficialAllyAttackTrait trait)
        {
            Id = id;
            Hp = hp;
            Atk = atk;
            Def = def;
            AfterDirectAttackTrait = trait;
        }

        /// <summary>공식 토큰 행을 읽는다. 지원하지 않는 특성·형식이면 예외로 거부한다 (레거시 대체 없음).</summary>
        public static OfficialTokenDefinition FromRow(DataRow monster, Func<string, string, DataRow> lookup)
        {
            if (monster == null) throw Fail(SchemaTableNames.AllyMonsterDef, null, "id", "토큰 행이 없습니다");
            if (lookup == null) throw new ArgumentNullException(nameof(lookup));
            string id = monster.Str("id");
            if (monster.Str("kind") != "Token") throw Fail(SchemaTableNames.AllyMonsterDef, id, "kind", "토큰이 아닙니다");
            if (monster.ContainsColumn("effectIds") && monster.TryGetRaw("effectIds", out object many) && many != null)
                throw Fail(SchemaTableNames.AllyMonsterDef, id, "effectIds", "복수 특성 토큰은 IMP-082 범위가 아닙니다");
            OfficialAllyAttackTrait trait = null;
            string effectId = OfficialRows.OptionalString(monster, "effectId");
            if (effectId != null)
                trait = ReadTrait(effectId, lookup);
            return new OfficialTokenDefinition(id,
                OfficialRows.PositiveInt(monster, SchemaTableNames.AllyMonsterDef, "hp"),
                OfficialRows.NonNegativeInt(monster, SchemaTableNames.AllyMonsterDef, "atk"),
                OfficialRows.NonNegativeInt(monster, SchemaTableNames.AllyMonsterDef, "def"), trait);
        }

        private static OfficialAllyAttackTrait ReadTrait(string effectId, Func<string, string, DataRow> lookup)
        {
            const string t = SchemaTableNames.EffectDef;
            var row = lookup(t, effectId) ?? throw Fail(t, effectId, "id", "토큰 특성 EffectDef가 없습니다");
            if (row.Str("kind") != "ApplyStatus" || row.Str("triggerEvent") != "AfterDirectAttack"
                || row.Str("targetScope") != "DirectAttackTarget" || row.Str("sourceFilter") != "SurvivingTargetOnly"
                || row.Str("limitScope") != "Round" || row.Str("successRule") != "ActualPoisonGainAtLeastOne")
                throw Fail(t, effectId, "kind", "직접 공격 후 생존 상대 Poison 특성(TK03 형태)만 지원합니다");
            var status = OfficialRows.Status(lookup, OfficialRows.RequiredString(row, t, "statusId"));
            if (status != StatusType.Poison) throw Fail(t, effectId, "statusId", "ActualPoisonGainAtLeastOne은 Poison만 씁니다");
            return new OfficialAllyAttackTrait(effectId, status, OfficialRows.PositiveInt(row, t, "amount"), OfficialRows.PositiveInt(row, t, "limitCount"));
        }

        /// <summary>새 토큰 개체 (카드 연결 없음, `RD08-K02`). 개체 ID는 배치 때 발급된다.</summary>
        internal RuntimeMonster Create(BattleContext ctx) =>
            new RuntimeMonster($"T{ctx.NextUnitNameSequence()}", Id, Hp, Atk, Def, null, isToken: true)
            {
                Level = 1,
                OfficialAttackTrait = AfterDirectAttackTrait
            };

        private static OfficialCombatDataException Fail(string table, string id, string field, string reason) =>
            new OfficialCombatDataException(table, id ?? "", field, reason);
    }

    /// <summary>
    /// 공식 Composite EffectDef 1행의 실행 정의 (F6~F9). 수치·후보·한도는 공식 행 그대로이며 카드 ID별 하드코딩이 없다.
    /// 해당 패밀리가 쓰지 않는 값은 0·false·null이다.
    /// </summary>
    public sealed class OfficialCompositeEffect
    {
        public string EffectId { get; }
        public OfficialCompositeFamily Family { get; }
        // F6
        public StatusType Status { get; private set; }
        public int AmountOne { get; private set; }
        public int AmountTwoOrMore { get; private set; }
        // F7
        public int RoundLimit { get; private set; }
        // F8
        /// <summary>생성 후보 (공식 순서). `tokenId`면 1개, `tokenChoices`면 사전 선택 후보 전체.</summary>
        public IReadOnlyList<OfficialTokenDefinition> TokenCandidates { get; private set; }
        public bool ChoosesToken { get; private set; }
        public bool UsesSacrificeReservedSlot { get; private set; }
        public int TokenAmount { get; private set; }
        public int OnCreatedShield { get; private set; }
        // F9
        public int AttackAmount { get; private set; }

        private OfficialCompositeEffect(string effectId, OfficialCompositeFamily family)
        {
            EffectId = effectId;
            Family = family;
        }

        /// <summary>공식 Composite 행을 읽는다. F6~F9 계약과 다르면 예외로 거부한다 (실행 전 fail-closed).</summary>
        public static OfficialCompositeEffect FromRow(DataRow effect, Func<string, string, DataRow> lookup)
        {
            const string t = SchemaTableNames.EffectDef;
            if (effect == null) throw new OfficialCombatDataException(t, "", "id", "EffectDef 행이 없습니다");
            if (lookup == null) throw new ArgumentNullException(nameof(lookup));
            string id = effect.Str("id");
            if (effect.Str("kind") != "Composite") throw Fail(id, "kind", "Composite가 아닙니다");
            var branches = OfficialRows.List(effect, "branches")?.Select(OfficialRows.Map).ToList();
            if (branches == null || branches.Count == 0 || branches.Any(b => b == null)) throw Fail(id, "branches", "분기 배열이 아닙니다");
            string target = OfficialRows.Text(branches[0], "target");
            if (branches.Any(b => OfficialRows.Text(b, "target") != target)) throw Fail(id, "branches", "분기 대상이 섞였습니다");
            bool hasRootLimit = effect.ContainsColumn("limitScope") || effect.ContainsColumn("limitCount") || effect.ContainsColumn("successRule");
            switch (target)
            {
                case "LockedEnemyMonsters": return ReadF6(id, branches, hasRootLimit, lookup);
                case "SelectedDiscardCard": return ReadF7(id, effect, branches);
                case "AllySlots": return ReadF8(id, branches, hasRootLimit, lookup);
                case "OtherLivingAllies": return ReadF9(id, branches, hasRootLimit);
                default: throw Fail(id, "branches", $"IMP-082 실행 패밀리(F6~F9)가 아닙니다: {target}");
            }
        }

        private static OfficialCompositeEffect ReadF6(string id, List<IReadOnlyDictionary<string, object>> branches, bool rootLimit,
            Func<string, string, DataRow> lookup)
        {
            if (rootLimit || branches.Count != 2) throw Fail(id, "branches", "F6은 One·TwoOrMore 2분기, 루트 한도 없음");
            var effect = new OfficialCompositeEffect(id, OfficialCompositeFamily.F6);
            string statusId = null;
            foreach (var branch in branches)
            {
                var when = OfficialRows.Map(OfficialRows.Value(branch, "when"));
                var step = SingleStep(id, branch, "ApplyStatus", "op", "statusId", "amount");
                string sid = OfficialRows.Text(step, "statusId");
                if (statusId != null && sid != statusId) throw Fail(id, "branches", "F6 분기는 같은 statusId");
                statusId = sid;
                int amount = OfficialRows.PositiveInt(step, id, "amount");
                string count = when == null ? null : OfficialRows.Text(when, "lockedCount");
                if (when == null || when.Count != 1) throw Fail(id, "branches", "F6 when은 lockedCount 하나");
                if (count == "One" && effect.AmountOne == 0) effect.AmountOne = amount;
                else if (count == "TwoOrMore" && effect.AmountTwoOrMore == 0) effect.AmountTwoOrMore = amount;
                else throw Fail(id, "branches", "F6 lockedCount는 One·TwoOrMore 각 1개");
            }
            effect.Status = OfficialRows.Status(lookup, statusId);
            return effect;
        }

        private static OfficialCompositeEffect ReadF7(string id, DataRow row, List<IReadOnlyDictionary<string, object>> branches)
        {
            if (branches.Count != 1 || !EmptyWhen(branches[0]) || OfficialRows.Value(branches[0], "limit") != null)
                throw Fail(id, "branches", "F7은 무조건 1분기");
            var step = SingleStep(id, branches[0], "MoveToHand", "op", "cardFilter");
            if (OfficialRows.Text(step, "cardFilter") != "OriginalMonsterCard") throw Fail(id, "branches", "F7 cardFilter는 OriginalMonsterCard");
            const string t = SchemaTableNames.EffectDef;
            if (row.Str("limitScope") != "Round" || row.Str("successRule") != "CardMovedToHand")
                throw Fail(id, "limitScope", "F7 루트 한도는 Round·CardMovedToHand (IMP-082 범위)");
            return new OfficialCompositeEffect(id, OfficialCompositeFamily.F7) { RoundLimit = OfficialRows.PositiveInt(row, t, "limitCount") };
        }

        /// <summary>
        /// 루트 한도가 없는 F7 회수 (`RD-18` §6.6 C1, `EFF.BEA.GK08` 전용). IMP-089가 같은 회수 경로(<see cref="OfficialCompositeRuntime.ExecuteRecall"/>)를
        /// 쓰기 위한 정의다. 라운드 한도 0은 한도 없음이며, 기존 IMP-082 F7 카드의 한도는 바꾸지 않는다.
        /// </summary>
        internal static OfficialCompositeEffect RecallWithoutRootLimit(string effectId) =>
            new OfficialCompositeEffect(effectId, OfficialCompositeFamily.F7) { RoundLimit = 0 };

        private static OfficialCompositeEffect ReadF8(string id, List<IReadOnlyDictionary<string, object>> branches, bool rootLimit,
            Func<string, string, DataRow> lookup)
        {
            if (rootLimit || branches.Count != 1 || !EmptyWhen(branches[0]) || OfficialRows.Value(branches[0], "limit") != null)
                throw Fail(id, "branches", "F8은 무조건 1분기, 한도 없음");
            var step = OfficialRows.Map(SingleStepRaw(id, branches[0]));
            if (OfficialRows.Text(step, "op") != "CreateToken") throw Fail(id, "branches", "F8 단계는 CreateToken");
            bool single = step.ContainsKey("tokenId");
            bool choices = step.ContainsKey("tokenChoices");
            if (single == choices) throw Fail(id, "branches", "tokenId·tokenChoices 중 정확히 하나");
            foreach (string key in step.Keys)
                if (key != "op" && key != "amount" && key != "slot" && key != "onCreated" && key != (single ? "tokenId" : "tokenChoices"))
                    throw Fail(id, "branches", $"F8 미등록 필드 {key}");
            var ids = single
                ? new List<string> { OfficialRows.Text(step, "tokenId") }
                : (OfficialRows.Value(step, "tokenChoices") as IReadOnlyList<object>)?.Select(x => x as string).ToList();
            if (ids == null || ids.Count == 0 || ids.Any(string.IsNullOrEmpty) || ids.Distinct(StringComparer.Ordinal).Count() != ids.Count
                || (choices && ids.Count < 2))
                throw Fail(id, "branches", "토큰 후보가 올바르지 않습니다");
            string slot = OfficialRows.Text(step, "slot");
            if (slot != "FirstEmpty" && slot != "SacrificeReserved") throw Fail(id, "branches", "slot은 FirstEmpty·SacrificeReserved");
            int amount = OfficialRows.PositiveInt(step, id, "amount");
            if (slot == "SacrificeReserved" && (amount != 1 || choices)) throw Fail(id, "branches", "SacrificeReserved는 지정 토큰 1기");
            var onCreated = OfficialRows.Value(step, "onCreated") as IReadOnlyList<object>;
            var shield = onCreated != null && onCreated.Count == 1 ? OfficialRows.Map(onCreated[0]) : null;
            if (shield == null || shield.Count != 2 || OfficialRows.Text(shield, "op") != "Shield") throw Fail(id, "branches", "onCreated는 Shield 1개");
            var tokens = ids.Select(tid => OfficialTokenDefinition.FromRow(
                lookup(SchemaTableNames.AllyMonsterDef, tid) ?? throw Fail(id, "branches", $"토큰 정의가 없습니다: {tid}"), lookup)).ToArray();
            return new OfficialCompositeEffect(id, OfficialCompositeFamily.F8)
            {
                TokenCandidates = new ReadOnlyCollection<OfficialTokenDefinition>(tokens),
                ChoosesToken = choices,
                UsesSacrificeReservedSlot = slot == "SacrificeReserved",
                TokenAmount = amount,
                OnCreatedShield = OfficialRows.PositiveInt(shield, id, "amount")
            };
        }

        private static OfficialCompositeEffect ReadF9(string id, List<IReadOnlyDictionary<string, object>> branches, bool rootLimit)
        {
            if (rootLimit || branches.Count != 1 || !EmptyWhen(branches[0]) || OfficialRows.Text(branches[0], "limit") != "ActiveSameDefinition")
                throw Fail(id, "branches", "F9는 무조건 1분기, limit ActiveSameDefinition");
            var step = SingleStep(id, branches[0], "AllyAtkAdd", "op", "amount", "duration");
            if (OfficialRows.Text(step, "duration") != "NextRoundEnd") throw Fail(id, "branches", "F9 duration은 NextRoundEnd");
            return new OfficialCompositeEffect(id, OfficialCompositeFamily.F9) { AttackAmount = OfficialRows.PositiveInt(step, id, "amount") };
        }

        private static bool EmptyWhen(IReadOnlyDictionary<string, object> branch) =>
            OfficialRows.Map(OfficialRows.Value(branch, "when")) is IReadOnlyDictionary<string, object> when && when.Count == 0;

        private static object SingleStepRaw(string id, IReadOnlyDictionary<string, object> branch)
        {
            var steps = OfficialRows.Value(branch, "steps") as IReadOnlyList<object>;
            if (steps == null || steps.Count != 1) throw Fail(id, "branches", "단계는 정확히 1개");
            return steps[0];
        }

        private static IReadOnlyDictionary<string, object> SingleStep(string id, IReadOnlyDictionary<string, object> branch, string op, params string[] fields)
        {
            var step = OfficialRows.Map(SingleStepRaw(id, branch));
            if (step == null || OfficialRows.Text(step, "op") != op || step.Count != fields.Length || fields.Any(f => !step.ContainsKey(f)))
                throw Fail(id, "branches", $"단계는 {op}({string.Join(",", fields)})");
            return step;
        }

        private static OfficialCombatDataException Fail(string id, string field, string reason) =>
            new OfficialCombatDataException(SchemaTableNames.EffectDef, id ?? "", field, reason);
    }

    /// <summary>
    /// 공식 Composite 카드 (`CardDef.effectId`·`effectIds`의 전체 순서, FIX-08). `Sacrifice`는 맨 앞 1회만이고
    /// 뒤에 F6~F9 효과 정확히 1개가 온다. 카드 사용 흐름은 기존 <see cref="CardPlayer"/>가 처리한다.
    /// </summary>
    public sealed class OfficialCompositeCard
    {
        public IReadOnlyList<string> EffectIds { get; }
        public bool SacrificeFirst { get; }
        /// <summary>`Sacrifice`를 뺀 실행 효과, `effectIds` 순서.</summary>
        public IReadOnlyList<OfficialCompositeEffect> Effects { get; }
        public CardHandler Handler { get; }

        internal OfficialCompositeCard(IReadOnlyList<string> effectIds, bool sacrificeFirst, IReadOnlyList<OfficialCompositeEffect> effects, CardHandler handler)
        {
            EffectIds = effectIds;
            SacrificeFirst = sacrificeFirst;
            Effects = effects;
            Handler = handler;
        }
    }

    /// <summary>
    /// 공식 `CardDef` 행 → 실행 가능한 <see cref="CardDefinition"/> (IMP-082 실행 경계). IMP-044가 공식 카탈로그 행을 넘겨 쓴다.
    /// `lookup(table, id)`는 EffectDef·AllyMonsterDef·StatusDef 행을 돌려준다(없으면 null).
    /// 공식 `TryGetEffectLink`는 첫 연결만 주므로 이 경계는 카드 행의 `effectIds` 전체를 직접 읽는다.
    /// </summary>
    public static class OfficialCompositeCards
    {
        public const string SacrificeHandlerId = "Sacrifice";

        public static CardDefinition CreateCardDefinition(DataRow card, Func<string, string, DataRow> lookup)
        {
            const string t = SchemaTableNames.CardDef;
            if (card == null) throw new OfficialCombatDataException(t, "", "id", "CardDef 행이 없습니다");
            if (lookup == null) throw new ArgumentNullException(nameof(lookup));
            string id = card.Str("id");
            if (card.Str("kind") != "Skill") throw new OfficialCombatDataException(t, id, "kind", "IMP-082 Composite 카드는 Skill만 지원합니다");
            string classId = OfficialRows.RequiredString(card, t, "classId");
            var ids = ReadEffectIds(card);
            if (ids.Count == 0 || ids.Skip(1).Contains(SacrificeHandlerId))
                throw new OfficialCombatDataException(t, id, "effectIds", "Sacrifice는 맨 앞 1회만 허용합니다");
            bool sacrificeFirst = ids[0] == SacrificeHandlerId;
            var rest = ids.Skip(sacrificeFirst ? 1 : 0).ToList();
            if (rest.Count != 1) throw new OfficialCombatDataException(t, id, "effectIds", "Sacrifice 뒤 Composite 효과는 정확히 1개입니다");
            var effects = rest.Select(eid => OfficialCompositeEffect.FromRow(
                lookup(SchemaTableNames.EffectDef, eid) ?? throw new OfficialCombatDataException(t, id, "effectId", $"EffectDef가 없습니다: {eid}"), lookup)).ToArray();
            var effect = effects[0];
            // 후열 교대(SacrificeReserved)와 뼈의 분배(F9)는 실제 희생 뒤에만 해결된다. 다른 조합은 공식 카드에 없으므로 거부한다.
            bool needsSacrifice = effect.UsesSacrificeReservedSlot || effect.Family == OfficialCompositeFamily.F9;
            if (sacrificeFirst != needsSacrifice)
                throw new OfficialCombatDataException(t, id, "effectIds", "희생 전용 효과와 Sacrifice 위치가 맞지 않습니다");
            var handler = new CardHandler
            {
                Target = sacrificeFirst ? CardTarget.SelectedAlly : CardTarget.None,
                RequiredClassAbility = sacrificeFirst ? ClassAbility.Sacrifice : (ClassAbility?)null,
                SacrificeMin = sacrificeFirst ? 1 : 0,
                SacrificeMax = sacrificeFirst ? 1 : 0,
                Pick = effect.Family == OfficialCompositeFamily.F7 ? CardPick.DiscardOriginalMonster : CardPick.None,
                AcceptsTokenChoices = effect.ChoosesToken,
                TokenCandidates = effect.ChoosesToken ? effect.TokenCandidates.Select(token => token.Id).ToArray() : null,
                ReservesSacrificeSummonSlot = effect.UsesSacrificeReservedSlot,
                Validate = (c, p) => OfficialCompositeRuntime.Validate(c, p, effect),
                Enqueue = (c, p) => OfficialCompositeRuntime.Enqueue(c, p, effect)
            };
            var def = new CardDefinition
            {
                Id = id,
                Type = CardType.Skill,
                Cost = OfficialRows.NonNegativeInt(card, t, "cost"),
                Exhaust = card.TryGetRaw("exhaust", out object exhaust) && exhaust is bool b && b,
                Class = classId.StartsWith("CLASS.", StringComparison.Ordinal) ? classId.Substring("CLASS.".Length) : classId,
            };
            def.OfficialComposite = new OfficialCompositeCard(new ReadOnlyCollection<string>(ids), sacrificeFirst,
                new ReadOnlyCollection<OfficialCompositeEffect>(effects), handler);
            return def;
        }

        private static List<string> ReadEffectIds(DataRow card)
        {
            string single = OfficialRows.OptionalString(card, "effectId");
            var list = OfficialRows.List(card, "effectIds");
            if ((single == null) == (list == null))
                throw new OfficialCombatDataException(SchemaTableNames.CardDef, card.Str("id"), "effectIds", "effectId·effectIds 중 정확히 하나");
            var ids = single != null ? new List<string> { single } : list.Select(x => x as string).ToList();
            if (ids.Any(string.IsNullOrEmpty))
                throw new OfficialCombatDataException(SchemaTableNames.CardDef, card.Str("id"), "effectIds", "빈 효과 ID");
            return ids;
        }
    }

    /// <summary>공식 토큰 생성 결과 (`RD08-K02`): 정의 ID, 요청 수, 실제 생성 수, 생성 개체 ID (생성 순서).</summary>
    public sealed class OfficialTokenCreationResult
    {
        private readonly List<BattleEntityId> _created = new List<BattleEntityId>();
        public string EffectId { get; }
        public string DefinitionId { get; }
        public int Requested { get; }
        public int Created => _created.Count;
        public IReadOnlyList<BattleEntityId> CreatedEntityIds => _created.AsReadOnly();

        internal OfficialTokenCreationResult(string effectId, string definitionId, int requested)
        {
            EffectId = effectId;
            DefinitionId = definitionId;
            Requested = requested;
        }

        internal void Add(BattleEntityId id) => _created.Add(id);
    }

    /// <summary>F6~F9 사전 검증과 해결 (IMP-082 CORE-01~05). 모든 실행은 기존 큐·소환·상태·희생 경로를 쓴다.</summary>
    public static class OfficialCompositeRuntime
    {
        /// <summary>① 사전 검증. 거부는 상태·난수·사건 변화 0이다 (`RD-07`).</summary>
        internal static bool Validate(BattleContext ctx, CardPlay play, OfficialCompositeEffect effect)
        {
            switch (effect.Family)
            {
                case OfficialCompositeFamily.F7:
                    return !IsRoundLimitReached(ctx, effect) && IsRecallCandidate(ctx, play.ChosenCard);
                case OfficialCompositeFamily.F8:
                    if (!effect.ChoosesToken) return true;
                    var picked = play.TokenChoices;
                    return picked != null && picked.Count == 1 && picked[0] != null && effect.TokenCandidates.Any(t => t.Id == picked[0]);
                default:
                    return true;
            }
        }

        /// <summary>
        /// ② 효과 등록. 희생 카드는 희생 Main·Death·Trigger 뒤의 보상 Main 안에서 불리므로 바로 해결하고,
        /// 그 밖의 카드는 카드 사용 처리 뒤 Main 1개로 해결한다.
        /// </summary>
        internal static void Enqueue(BattleContext ctx, CardPlay play, OfficialCompositeEffect effect)
        {
            if (play.SacrificeSession != null)
            {
                Resolve(ctx, play, effect);
                return;
            }
            ctx.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, effect.EffectId, x => Resolve(x, play, effect)));
        }

        private static void Resolve(BattleContext ctx, CardPlay play, OfficialCompositeEffect effect)
        {
            switch (effect.Family)
            {
                case OfficialCompositeFamily.F6: ResolveLockedEnemyStatus(ctx, play, effect); break;
                case OfficialCompositeFamily.F7: ExecuteRecall(ctx, effect, play.ChosenCard, play.Card); break;
                case OfficialCompositeFamily.F8:
                    if (effect.UsesSacrificeReservedSlot) ResolveReservedToken(ctx, play, effect);
                    else CreateTokensFirstEmpty(ctx, effect, effect.ChoosesToken
                        ? effect.TokenCandidates.First(t => t.Id == play.TokenChoices[0]) : effect.TokenCandidates[0]);
                    break;
                case OfficialCompositeFamily.F9: ResolveNextRoundAttack(ctx, play, effect); break;
            }
        }

        // ---------- F6 (D-01) ----------

        /// <summary>
        /// 해결 시작 시점의 적격 적 몬스터(독립 보스 본체·대기열 제외, 보스 하수인 포함)를 등장 순서로 고정하고 수로 분기를 고른다.
        /// 0기는 효과 0, 고정 뒤 충원·대체 없음.
        /// </summary>
        private static void ResolveLockedEnemyStatus(BattleContext ctx, CardPlay play, OfficialCompositeEffect effect)
        {
            var locked = ctx.Enemies
                .Where(e => !e.IsBoss && ctx.IsValidLiveUnit(e, requireTargetable: true) && ctx.Field.PositionOf(e).HasValue)
                .OrderBy(e => e.EntityId.Value.Sequence)
                .ToList();
            if (locked.Count == 0) return;
            int amount = locked.Count == 1 ? effect.AmountOne : effect.AmountTwoOrMore;
            foreach (var enemy in locked)
            {
                if (!ctx.IsValidLiveUnit(enemy, requireTargetable: false))
                {
                    ctx.RecordInvalidTarget(effect.EffectId, enemy);
                    continue;
                }
                enemy.Statuses.Apply(effect.Status, amount, ctx, StatusSource.Of(ctx.Player, play.Def.Id));
            }
        }

        // ---------- F7 (CORE-01, FIX-03) ----------

        /// <summary>
        /// 적격 원본 몬스터 카드: 플레이어 덱의 버린 더미에 실제로 있는 런 덱 출신 카드이고, 현재 정의가 몬스터이며,
        /// 임시·전투 생성·융합 결과 카드가 아니다. 토큰은 카드가 없고 소멸·외부 덱은 영역·소유 검사로 빠진다.
        /// </summary>
        internal static bool IsRecallCandidate(BattleContext ctx, RuntimeCard card)
        {
            var deck = ctx.Player?.Deck;
            if (card == null || deck == null || card.OwnerDeck != deck || card.Zone != CardZone.DiscardPile || !deck.DiscardPile.Contains(card))
                return false;
            if (!card.IsFromRunDeck || card.IsTemporary || card.CreationEffectId != null || card.IsBattleFusionResult || card.FromFusion || card.TopDirectUsedInBattle)
                return false;
            if (card.BattleCardId.HasValue && !ctx.Ids.ValidateBattleCardReference(card.BattleCardId.Value).IsValid) return false;
            return ctx.Cards?.Get(card.CardId)?.Type == CardType.Monster;
        }

        /// <summary>
        /// 회수 해결. 실제 `CardMovedToHand`일 때만 동일 정의 라운드 한도를 쓴다. 실행 직전 대상 소실·손패 상한이면
        /// 이동·넘침·한도 소비 없이 false (비용과 사용 카드 이동은 카드 사용 계약대로 유지).
        /// </summary>
        internal static bool ExecuteRecall(BattleContext ctx, OfficialCompositeEffect effect, RuntimeCard chosen, RuntimeCard source)
        {
            if (effect == null || effect.Family != OfficialCompositeFamily.F7) throw new ArgumentException("F7 효과가 아닙니다", nameof(effect));
            if (IsRoundLimitReached(ctx, effect) || !IsRecallCandidate(ctx, chosen))
            {
                ctx.RecordCompositeSkip(effect.EffectId, source, "TargetInvalid");
                return false;
            }
            if (!ctx.Player.Deck.TryMoveDiscardToHand(chosen))
            {
                ctx.RecordCompositeSkip(effect.EffectId, source, "HandFull");
                return false;
            }
            ctx.RecordKeywordMove(chosen, CardZone.DiscardPile, "Composite:" + effect.EffectId);
            ctx.RecordCompositeRoundSuccess(effect.EffectId);
            return true;
        }

        /// <summary>동일 효과 정의의 이번 라운드 성공 수가 한도에 닿았는지 (복수 카드 인스턴스 합산, 라운드 종료에 초기화).</summary>
        internal static bool IsRoundLimitReached(BattleContext ctx, OfficialCompositeEffect effect) =>
            effect.RoundLimit > 0 && ctx.CompositeRoundSuccessCount(effect.EffectId) >= effect.RoundLimit;

        // ---------- F8 (CORE-03·04·05, FIX-05·06) ----------

        /// <summary>예약되지 않은 첫 빈 슬롯마다 1기씩 생성을 시도한다. 빈 슬롯 0은 생성 0 결과다.</summary>
        private static void CreateTokensFirstEmpty(BattleContext ctx, OfficialCompositeEffect effect, OfficialTokenDefinition token) =>
            CreateTokensFirstEmpty(ctx, effect.EffectId, token, effect.TokenAmount, effect.OnCreatedShield);

        /// <summary>F8 FirstEmpty 생성 경로 공용 (IMP-088 단일 `CreateToken`도 같은 경로를 쓴다, `onCreatedShield` 0이면 Shield 없음).</summary>
        internal static void CreateTokensFirstEmpty(BattleContext ctx, string effectId, OfficialTokenDefinition token, int amount, int onCreatedShield,
            Action<RuntimeMonster> onCreated = null)
        {
            var result = ctx.BeginOfficialTokenCreation(effectId, token.Id, amount);
            int? cause = ctx.Events.CurrentCauseSequence;
            int scheduled = 0;
            int resolved = 0;
            bool recorded = false;
            void Finish()
            {
                if (recorded) return;
                recorded = true;
                RecordTokensCreated(ctx, cause, result);
            }
            while (scheduled < amount && ctx.Field.AutoAllySlot().HasValue)
            {
                var unit = token.Create(ctx);
                if (ctx.Field.TrySummonAlly(unit, null, ctx, id =>
                {
                    result.Add(id);
                    if (++resolved == scheduled) Finish();
                    ApplyCreatedShield(ctx, unit, onCreatedShield);
                    onCreated?.Invoke(unit);
                }, _ =>
                {
                    // 예약한 생성이 배치되지 못해도 결과 사건은 요청·실제 수로 한 번 남긴다 (`RD08-K02`, T54).
                    if (++resolved == scheduled) Finish();
                }) != SummonResult.Placed)
                    break;
                scheduled++;
            }
            if (scheduled == 0) Finish();
        }

        /// <summary>
        /// 후열 교대: 실제 희생 수 ≥ 1이면 예약 슬롯에 토큰을 배치하고 그 개체에만 Shield. 실패면 토큰·Shield 없이 예약을 해제한다.
        /// 호출 시점은 희생 Main과 그 Death·Trigger 처리가 끝난 뒤다 (`RD-08` R3-C, `RD08-S12`·`S13`).
        /// </summary>
        private static void ResolveReservedToken(BattleContext ctx, CardPlay play, OfficialCompositeEffect effect)
        {
            var session = play.SacrificeSession;
            if (session == null || session.Closed) return;
            int? cause = ctx.Events.CurrentCauseSequence;
            int? cardId = session.Card?.InstanceId;
            if (session.ActualCount < 1)
            {
                ReleaseReservation(ctx, session, cause);
                return;
            }
            var token = effect.TokenCandidates[0];
            var result = ctx.BeginOfficialTokenCreation(effect.EffectId, token.Id, effect.TokenAmount);
            // 배치 실패 (FIX-04, FIX-QA-06 `FIX-09`): 예약 없음·전투 종료, 예약 칸 점유(2차 방어), 예약 소유권 불일치.
            // 덮어쓰지 않고 소유 예약 해제 → AllySummonFailed → TokensCreated(요청 1, 실제 0, 빈 ID 목록), Shield 없음 (`RD08-K02`·S13).
            var reservation = session.Reservation;
            string failure = !reservation.HasValue || ctx.IsBattleEnded || !ctx.Ids.IsActive ? "NoReservedSlot"
                : ctx.Field.At(TeamType.Player, reservation.Value.Slot) != null ? "ReservedSlotOccupied" : null;
            var unit = failure == null ? token.Create(ctx) : null;
            if (failure == null
                && ctx.Field.CheckAllyPlacement(ctx, unit, reservation.Value.Slot, reservation, session) != AllyPlacementFailure.None)
                failure = "ReservationInvalid";
            if (failure != null)
            {
                ReleaseReservation(ctx, session, cause);
                if (ctx.Events.HasActiveJu)
                    ctx.Events.RecordEvent(cause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary,
                        BattleEventKind.AllySummonFailed, BattleEventSource.Summon, cause, cardInstanceId: cardId, detailCode: failure);
                RecordTokensCreated(ctx, cause, result);
                return;
            }
            var slot = reservation.Value.Slot;
            session.Reservation = null;
            ctx.CloseSacrificeSession(session);
            // 소비 사건은 실제 예약 소비 시점에 기록한다 (EXEC-02 `PM-FIX-01`). 정상 경로 순서(소비 → 배치 → 결과 → Shield)는 같다.
            new SummonAction
            {
                Unit = unit, Position = slot, CauseEventSequence = cause, Reservation = reservation, ReservationOwner = session,
                OnReservationConsumed = consumed =>
                {
                    if (ctx.Events.HasActiveJu)
                        ctx.Events.RecordEvent(cause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary,
                            BattleEventKind.AllySummonSlotConsumed, BattleEventSource.Summon, cause, cardInstanceId: cardId,
                            detailCode: consumed.ToString());
                },
                OnPlaced = id =>
                {
                    result.Add(id);
                    RecordTokensCreated(ctx, cause, result);
                    ApplyCreatedShield(ctx, unit, effect.OnCreatedShield);
                }
            }.Execute(ctx);
        }

        private static void ReleaseReservation(BattleContext ctx, CardSacrificeSession session, int? cause)
        {
            // 소유 예약은 칸 점유와 무관하게 해제한다. 점유 개체·다른 요청의 예약은 보존한다 (FIX-QA-06 `PM-R01`).
            ctx.ReleaseSacrificeReservation(session, cause);
            ctx.CloseSacrificeSession(session);
        }

        /// <summary>onCreated Shield: 방금 실제로 배치된 그 개체에만, 개체당 1회 (상한 99는 상태 계약).</summary>
        private static void ApplyCreatedShield(BattleContext ctx, RuntimeMonster unit, int shield)
        {
            if (shield > 0 && ctx.IsValidLiveUnit(unit, requireTargetable: false))
                unit.Statuses.Apply(StatusType.Shield, shield, ctx);
        }

        private static void RecordTokensCreated(BattleContext ctx, int? cause, OfficialTokenCreationResult result)
        {
            if (!ctx.Events.HasActiveJu) return;
            ctx.Events.RecordEvent(cause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary,
                BattleEventKind.TokensCreated, BattleEventSource.Summon, cause, cardInstanceId: ctx.CurrentOrigin?.CardInstanceId,
                deltaValue: result.Requested, afterValue: result.Created,
                detailCode: $"{result.DefinitionId}:{string.Join(",", result.CreatedEntityIds)}");
        }

        // ---------- F9 (CORE-02, D-02, FIX-04) ----------

        /// <summary>
        /// 실제 희생 성공 뒤(희생 Death·Trigger 처리 완료 시점) 살아 있는 다른 아군을 등장 순서로 확정해 ATK를 준다.
        /// 같은 정의가 활성인 개체는 건너뛴다(중첩·갱신 없음). 기간은 부여 라운드 r의 다음 라운드 단계 9 종료까지다.
        /// </summary>
        private static void ResolveNextRoundAttack(BattleContext ctx, CardPlay play, OfficialCompositeEffect effect)
        {
            if (play.ActualSacrifices < 1) return;
            var sacrificed = play.Sacrifices ?? (IReadOnlyList<RuntimeMonster>)Array.Empty<RuntimeMonster>();
            var recipients = ctx.Allies
                .Where(a => !sacrificed.Contains(a) && ctx.IsValidLiveUnit(a, requireTargetable: false) && ctx.Field.PositionOf(a).HasValue)
                .OrderBy(a => a.EntityId.Value.Sequence)
                .ToList();
            foreach (var ally in recipients)
                ctx.TryApplyTimedAttackBuff(ally, effect.EffectId, effect.AttackAmount, NextRoundEndRounds);
        }

        /// <summary>플레이어 단계에 부여한 기간형 ATK가 다음 라운드 단계 9에서 끝나는 라운드 수 (`StatusContainer` 라운드 종료 감소).</summary>
        internal const int NextRoundEndRounds = 2;

        // ---------- TK03 (D-03 B) ----------

        /// <summary>
        /// 공식 직접 공격 후 특성 등록 (`DamageAction` 직접 공격 B1 뒤, 사망 확정 전). 반격·반사·광역·추가 공격은 호출하지 않는다.
        /// 출처가 같은 묶음에서 사망하면 실행 자격 검사로 취소된다 (`RD05-X11`). 대상이 사망·이탈하면 적용하지 않는다.
        /// </summary>
        internal static void EnqueueAfterDirectAttackTrait(BattleContext ctx, RuntimeMonster owner, RuntimeUnit target, int? cause)
        {
            var trait = owner.OfficialAttackTrait;
            if (trait == null || target == null) return;
            var ownerId = owner.EntityId;
            var targetId = target.EntityId;
            ctx.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, trait.EffectId, x =>
            {
                if (!Equals(targetId, target.EntityId) || !x.IsValidLiveUnit(target, requireTargetable: false))
                {
                    x.RecordInvalidTarget(trait.EffectId, target, expectedTargetId: targetId);
                    return;
                }
                if (owner.OfficialTraitRound == x.Turn && owner.OfficialTraitRoundSuccesses >= trait.RoundLimit) return;
                int before = target.Statuses.Stacks(trait.Status);
                target.Statuses.Apply(trait.Status, trait.Amount, x, StatusSource.Of(owner, trait.EffectId));
                if (target.Statuses.Stacks(trait.Status) <= before) return;
                if (owner.OfficialTraitRound != x.Turn)
                {
                    owner.OfficialTraitRound = x.Turn;
                    owner.OfficialTraitRoundSuccesses = 0;
                }
                owner.OfficialTraitRoundSuccesses++;
            })
            {
                CauseEventSequence = cause,
                // 이 몬스터가 거는 상태다. 출처가 없으면 아군 부여로 보지 않아 RD17-N06이 빠진다.
                Origin = new StatusOrigin { Source = BattleEventSource.Trigger, Actor = owner },
                MeasurementSource = BattleMeasurementSource.OfUnit(owner),
                QualificationSource = owner,
                ExecutionQualification = x => !owner.IsDead && Equals(ownerId, owner.EntityId)
            });
        }
    }

    /// <summary>공식 행 값 읽기 (staging Excel의 JSON 문자열과 export JSON의 배열·객체를 모두 받는다).</summary>
    internal static class OfficialRows
    {
        internal static object Value(IReadOnlyDictionary<string, object> map, string key) =>
            map != null && map.TryGetValue(key, out object v) ? v : null;

        internal static string Text(IReadOnlyDictionary<string, object> map, string key) => Value(map, key) as string;

        internal static IReadOnlyDictionary<string, object> Map(object value)
        {
            if (value is IReadOnlyDictionary<string, object> map) return map;
            if (value is IDictionary<string, object> dict) return new ReadOnlyDictionary<string, object>(dict);
            return null;
        }

        internal static IReadOnlyList<object> List(DataRow row, string field)
        {
            if (!row.ContainsColumn(field) || !row.TryGetRaw(field, out object raw) || raw == null) return null;
            if (raw is string text)
            {
                if (text.Trim().Length == 0) return null;
                raw = Json.Parse(text);
            }
            return raw as IReadOnlyList<object>
                ?? throw new OfficialCombatDataException("", row.Str("id"), field, "배열이 아닙니다");
        }

        internal static string OptionalString(DataRow row, string field) =>
            row.ContainsColumn(field) && row.TryGetRaw(field, out object raw) && raw is string s && s.Length > 0 ? s : null;

        internal static string RequiredString(DataRow row, string table, string field) =>
            OptionalString(row, field) ?? throw new OfficialCombatDataException(table, row.Str("id"), field, "값이 없습니다");

        internal static int PositiveInt(DataRow row, string table, string field)
        {
            int v = NonNegativeInt(row, table, field);
            return v > 0 ? v : throw new OfficialCombatDataException(table, row.Str("id"), field, "양의 정수가 아닙니다");
        }

        internal static int NonNegativeInt(DataRow row, string table, string field)
        {
            row.TryGetRaw(field, out object raw);
            return ToInt(raw) is int v && v >= 0 ? v : throw new OfficialCombatDataException(table, row.Str("id"), field, "정수가 아닙니다");
        }

        internal static int PositiveInt(IReadOnlyDictionary<string, object> map, string owner, string field) =>
            ToInt(Value(map, field)) is int v && v > 0 ? v : throw new OfficialCombatDataException(SchemaTableNames.EffectDef, owner, field, "양의 정수가 아닙니다");

        private static int? ToInt(object raw)
        {
            switch (raw)
            {
                case int i: return i;
                case long l when l >= int.MinValue && l <= int.MaxValue: return (int)l;
                case double d when d == Math.Floor(d) && d >= int.MinValue && d <= int.MaxValue: return (int)d;
                case string s when int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out int p): return p;
                default: return null;
            }
        }

        internal static StatusType Status(Func<string, string, DataRow> lookup, string statusId)
        {
            var row = statusId == null ? null : lookup(SchemaTableNames.StatusDef, statusId);
            if (row == null) throw new OfficialCombatDataException(SchemaTableNames.StatusDef, statusId ?? "", "id", "StatusDef가 없습니다");
            if (Enum.TryParse(row.Str("kind"), false, out StatusType type) && Enum.IsDefined(typeof(StatusType), type)) return type;
            throw new OfficialCombatDataException(SchemaTableNames.StatusDef, statusId, "kind", "Core 상태 종류가 아닙니다");
        }
    }
}
