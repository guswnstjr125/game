using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    public enum PlayResult
    {
        Ok,
        InvalidPhase,
        NotInHand,
        UnknownCard,
        NotEnoughCrystal,
        InvalidTarget,
        FieldFull,
        NotImplemented,
        /// <summary>사용 효과가 없는 카드 (드로우 시 저주, D-75).</summary>
        Unplayable,
        InvalidDefinition,
        /// <summary>함정 설치 한도에 닿았다 (`RD07-Y09`). 문구는 `ui.card.trap_full`이다.</summary>
        TrapZoneFull,
        /// <summary>이번 전투에서 이미 손패 직접 사용을 완료한 TOP 카드다 (`RD07-TP01`, `01` D-116). 문구는 `ui.card.top_already_used`다.</summary>
        TopAlreadyUsed
    }

    /// <summary>카드가 고르는 대상의 종류 (`10` §1 TargetRule).</summary>
    public enum CardTarget
    {
        None,
        SelectedEnemy,
        SelectedAlly,
        /// <summary>몬스터 카드: 아군 1마리를 고를 수도 있다(피의 사제). 안 고르면 null.</summary>
        OptionalAlly,
        /// <summary>몬스터 카드: 소환 칸 옆의 아군 1마리 (모방 슬라임, D-70). 둘일 때만 반드시 고른다. 검사는 카드의 Validate.</summary>
        AdjacentAlly,
        SelectedFriendly,
        /// <summary>이번 전투 묘지의 부활 가능한 아군 (D-87).</summary>
        GraveyardAlly
    }

    /// <summary>사용 전에 카드 1장을 골라야 하는 카드의 후보 위치 (<see cref="CardPlay.ChosenCard"/>).</summary>
    public enum CardPick
    {
        None,
        /// <summary>버린 더미의 Monster 카드 (묘지 도굴 `NEC_SKL_004`).</summary>
        DiscardMonster,
        /// <summary>손패의 다른 Monster 카드 (연금술 `NEU_ACT_002`).</summary>
        HandMonster,
        /// <summary>버린 더미의 적격 원본 몬스터 카드 (새벽의 이장 F7, IMP-082). 토큰·소멸·임시·전투 생성·융합 결과 제외.</summary>
        DiscardOriginalMonster,
        /// <summary>손패의 공통 스킬 1장 (공식 카드의 버리기 단계).</summary>
        HandCommonSkill,
        /// <summary>버린 더미의 공통 스킬 1장.</summary>
        DiscardCommonSkill,
        /// <summary>버린 더미의 융합 재료 몬스터 카드 1장.</summary>
        DiscardFusionMaterial
    }

    /// <summary>융합 영역 (`RD-09` §3): 전장 2기 또는 만석일 때 손패 2장. 혼합은 없다.</summary>
    public enum FusionMode
    {
        Field,
        Hand
    }

    /// <summary>
    /// 융합 카드 사용 시의 사전 선택 (`RD-09` F01·F03): 레시피 1개와 재료 정확히 2개(각 1기 또는 각 1장).
    /// 재료는 인스턴스로 고르고 레시피는 정의 ID로 대조한다. 선택 순서는 의미가 없다.
    /// </summary>
    public sealed class FusionRequest
    {
        public FusionMode Mode;
        public string RecipeId;
        public IReadOnlyList<RuntimeMonster> FieldMaterials;
        public IReadOnlyList<RuntimeCard> HandMaterials;
    }

    /// <summary>카드 사용 요청 하나 (누가·무엇을·어디에).</summary>
    public sealed class CardPlay
    {
        public RuntimeCard Card;
        public CardDefinition Def;
        public RuntimeUnit Target;
        public RuntimeMonster SelectedAttackerOrAlly;
        public SlotPosition? Position;
        /// <summary>카드를 고르는 효과(묘지 도굴, 기회 포착, 연금술)가 고른 카드.</summary>
        public RuntimeCard ChosenCard;
        /// <summary>몬스터 카드로 소환한 유닛 (소환 요청 뒤 채운다).</summary>
        public RuntimeMonster Summoned;
        /// <summary>
        /// 사전 선택한 희생 대상, 선택 순서 (`RD08-S08`·`S12`). null이면 희생 수 [최소, 최대]가 있는 카드는
        /// 대상 규칙이 아군인 <see cref="Target"/> 하나를 희생 대상으로 쓴다.
        /// </summary>
        public System.Collections.Generic.IReadOnlyList<RuntimeMonster> Sacrifices;
        internal CardSacrificeSession SacrificeSession;
        /// <summary>이 카드가 이번 JU에 실제로 희생시킨 수. 카드별 보상은 이 값으로 계산한다 (`RD-08` §5.4 ③-d).</summary>
        public int ActualSacrifices => SacrificeSession?.ActualCount ?? 0;
        /// <summary>
        /// 사전 선택한 부활 대상 카드 인스턴스, 선택 순서 (`RD08-R03`·`R04`). 사망 개체가 아니라 카드로 고른다 (`RD08-V02`).
        /// </summary>
        public System.Collections.Generic.IReadOnlyList<RuntimeCard> ReviveTargets;
        /// <summary>융합 카드의 사전 선택 (`RD-09` F01). 융합 카드가 아니면 null이어야 한다.</summary>
        public FusionRequest Fusion;
        /// <summary>원소 부여 카드의 원소 선택 (`RD-15` 원소 부여). 원소 부여 카드가 아니면 null이어야 한다.</summary>
        public ElementKind? Element;
        /// <summary>
        /// 토큰 후보 사전 선택 (`RD-18` §6.2 F8 `tokenChoices`, IMP-082 CORE-03): 정확히 1개의 토큰 정의 ID.
        /// 받지 않는 카드는 비어 있어야 한다. 사용 요청 시점에 복사하며 이후 원본 변경은 영향이 없다.
        /// </summary>
        public IReadOnlyList<string> TokenChoices;
        /// <summary>① 검증을 통과한 융합 선택의 사본. 실행 Main은 이 사본만 재검증한다.</summary>
        internal FusionSelection FusionSelection;
        /// <summary>이 카드 사용 검증 시 NEC 망자의 왕관(RD17-S01) 할인 예약이 적용되었는지. 실제 소환 성공 시에만 소비한다 (D-117).</summary>
        internal bool UsesStarterCrownDiscount;
        public bool Upgraded => Card.Upgraded;
        public double P(string key, double fallback = 0) => Def.Param(key, Card.Upgraded, fallback);
    }

    /// <summary>카드 하나의 동작: 대상 검사와, 큐에 넣을 효과.</summary>
    public sealed class CardHandler
    {
        public CardTarget Target = CardTarget.None;
        /// <summary>사용 전에 고를 카드의 위치. None이면 고르지 않는다. 고른 카드의 검사는 Validate가 한다.</summary>
        public CardPick Pick = CardPick.None;
        /// <summary>대상 외의 추가 검사 (고른 카드, 칸 등). null이면 통과.</summary>
        public System.Func<BattleContext, CardPlay, bool> Validate;
        internal bool OpensLegacyChoice;
        /// <summary>적과 함께 아군 1마리도 고르는 카드 (<see cref="CardPlay.SelectedAttackerOrAlly"/>).</summary>
        internal bool TakesSecondAlly;
        /// <summary>아군을 1~2마리 고르는 카드. 둘째는 고르지 않아도 된다.</summary>
        internal bool SecondAllyOptional;
        /// <summary>고른 아군 하나에게 요청하는 회복량. 0이면 고른 아군을 회복하는 카드가 아니다.</summary>
        internal int HealAmount;
        /// <summary>뽑을 더미를 살펴 고르는 카드.</summary>
        internal bool SearchesDrawPile;
        /// <summary>고를 수 있는 토큰 정의 ID.</summary>
        internal IReadOnlyList<string> TokenCandidates;
        internal ClassAbility? RequiredClassAbility;
        /// <summary>희생 수 [최소, 최대] (`RD08-S09`). 최대 0이면 희생 카드가 아니다. 최소 ≥ 1이면 희생 조건(필수)이다.</summary>
        public int SacrificeMin;
        public int SacrificeMax;
        /// <summary>부활 대상 수 상한 (`RD08-R04`, 카드별). 0이면 부활 카드가 아니다. 1 이상이면 사전 선택 1~상한 장.</summary>
        public int ReviveMax;
        /// <summary>토큰 후보 사전 선택(<see cref="CardPlay.TokenChoices"/>)을 받는 카드 (F8 `tokenChoices`). 검사는 Validate.</summary>
        internal bool AcceptsTokenChoices;
        /// <summary>
        /// 희생 스킬이 예약 슬롯에 생성물을 배치한다 (F8 `SacrificeReserved`, `RD-08` R3-C 후열 교대 예외).
        /// 몬스터 희생 카드와 같은 예약 경로를 쓰며 다른 희생 스킬에는 적용하지 않는다.
        /// </summary>
        internal bool ReservesSacrificeSummonSlot;
        public System.Action<BattleContext, CardPlay> Enqueue;
    }

    /// <summary>
    /// 카드 사용 흐름 (`04` §4 카드 실행 흐름, `10`): Phase·손패·비용·대상을 검사하고, 통과하면 비용을 내고 카드를 옮긴 뒤 효과를 큐에 넣는다.
    /// 검사에서 거부되면 아무것도 바뀌지 않는다 (몬스터 칸 부족도 비용 미소모, `09` §3).
    /// </summary>
    public static class CardPlayer
    {
        internal static int ResolveCost(RuntimeCard card) => System.Math.Max(0, card.Cost - card.CombatCostDiscount);

        internal static int ResolveCost(BattleContext ctx, RuntimeCard card)
        {
            if (card == null) return 0;
            int cost = ResolveCost(card);
            if (ctx != null && OfficialRelicEffects.AppliesCrownDiscount(ctx, card))
                cost = System.Math.Max(0, cost - 1);
            return cost;
        }

        /// <summary>지금 이 선택으로 쓸 수 있는지 <see cref="Play"/>와 같은 검사로 본다. 비용·상태·난수·사건을 바꾸지 않는다.</summary>
        internal static PlayResult Check(BattleContext ctx, CardPlay request) => Validate(ctx, request, out _, out _, out _);

        public static PlayResult Play(BattleContext ctx, CardPlay request)
        {
            var result = Validate(ctx, request, out var play, out var handler, out int cost);
            if (result != PlayResult.Ok) return result;
            if (ctx.Events.HasActiveJu)
                Apply(ctx, play, handler, cost);
            else
            {
                var input = new JudgmentInputRecord("PlayCard", ctx.Player.EntityId, play.Target?.EntityId, play.Card.InstanceId);
                ctx.ExecuteJudgment(input, battle => Apply(battle, play, handler, cost), JudgmentInputKind.Player);
            }
            return PlayResult.Ok;
        }

        private static PlayResult Validate(BattleContext ctx, CardPlay request, out CardPlay play, out CardHandler handler, out int cost)
        {
            play = null;
            handler = null;
            cost = 0;
            if (ctx.IsReadOnlyCallback || ctx.BlocksNormalInput || ctx.IsApplyingCardUse || ctx.Queue.IsProcessing
                || ctx.IsResumingChoice || ctx.HasCardUseInActiveJudgment || ctx.Queue.PendingCount >= BattleLimits.MaxQueueCount
                || ctx.State != BattleState.PlayerPhase || (!ctx.Events.HasActiveJu && ctx.Queue.HasPendingActions))
                return PlayResult.InvalidPhase;
            if (request == null) return PlayResult.NotInHand;
            play = new CardPlay
            {
                Card = request.Card, Target = request.Target, Position = request.Position,
                ChosenCard = request.ChosenCard, SelectedAttackerOrAlly = request.SelectedAttackerOrAlly,
                ReviveTargets = request.ReviveTargets, Fusion = request.Fusion, Element = request.Element,
                TokenChoices = request.TokenChoices == null ? null
                    : new System.Collections.ObjectModel.ReadOnlyCollection<string>(request.TokenChoices.ToArray())
            };
            if (ctx.Player?.Deck?.ContainsInHand(play.Card) != true) return PlayResult.NotInHand;
            if (play.Card.BattleCardId.HasValue && !ctx.Ids.ValidateBattleCardReference(play.Card.BattleCardId.Value).IsValid)
                return PlayResult.NotInHand;
            play.Def = ctx.Cards?.Get(play.Card.CardId);
            if (play.Def == null) return PlayResult.UnknownCard;
            if (ctx.IsTopCard(play.Card) && play.Card.TopDirectUsedInBattle) return PlayResult.TopAlreadyUsed;
            play.UsesStarterCrownDiscount = OfficialRelicEffects.AppliesCrownDiscount(ctx, play.Card);
            cost = ResolveCost(ctx, play.Card);
            if (play.Def.CostFor(play.Card.Upgraded) < 0 || !ctx.Player.CanPayCrystal(cost)) return PlayResult.NotEnoughCrystal;

            handler = CardEffects.For(play.Def);
            if (handler?.RequiredClassAbility is ClassAbility ability && !ClassAbilityRules.Allows(play.Def.Class, ability))
                return PlayResult.InvalidDefinition;
            if (play.TokenChoices != null && play.TokenChoices.Count > 0 && handler?.AcceptsTokenChoices != true)
                return PlayResult.InvalidTarget;
            if (play.ChosenCard != null && play.ChosenCard.OwnerDeck != ctx.Player.Deck)
                return PlayResult.InvalidTarget;
            if (play.SelectedAttackerOrAlly != null && !TargetOk(ctx, CardTarget.SelectedAlly, play.SelectedAttackerOrAlly))
                return PlayResult.InvalidTarget;
            var sacrificeResult = ValidateSacrifices(ctx, play, request, handler);
            if (sacrificeResult != PlayResult.Ok) return sacrificeResult;
            var reviveResult = ValidateRevives(ctx, play, handler);
            if (reviveResult != PlayResult.Ok) return reviveResult;
            var fusionResult = FusionRules.Validate(ctx, play);
            if (fusionResult != PlayResult.Ok) return fusionResult;
            var elementResult = ElementRules.Validate(ctx, play);
            if (elementResult != PlayResult.Ok) return elementResult;
            if (play.Def.Type == CardType.Monster)
            {
                if (play.Def.RequiresMonsterEffectHandler && handler == null && !MonsterEffects.Handles(play.Def.Id))
                    return PlayResult.NotImplemented;
                var validation = ValidateMonster(ctx, play, handler);
                if (validation != PlayResult.Ok) return validation;
            }
            else
            {
                if (play.Def.Type != CardType.Skill && play.Def.Type != CardType.Action && play.Def.Type != CardType.Curse)
                    return PlayResult.Unplayable;
                if (handler == null && !play.Def.IsFusionCard && !play.Def.ActivatesEvolution && !play.Def.ImbuesElement)
                    return play.Def.Type == CardType.Curse ? PlayResult.Unplayable : PlayResult.NotImplemented;
                // RD-09 A-08: 동작이 없는 활성화 카드는 활성화 가능한 대상에만 쓸 수 있다 (중복 활성화 거부, 무변화).
                if (handler == null && play.Def.ActivatesEvolution
                    && !(play.Target is RuntimeMonster activationTarget && EvolutionRules.CanActivate(ctx, activationTarget)))
                    return PlayResult.InvalidTarget;
                // 동작이 없는 융합 카드의 효과는 공통 융합 Main뿐이다 (RD-09 F05·F06). 대상 검사는 FusionRules가 끝냈다.
                if (handler != null)
                {
                    if (handler.OpensLegacyChoice && ctx.Events.HasActiveJu && !ctx.AllowsChoiceInActiveJudgment)
                        return PlayResult.InvalidPhase;
                    if (!TargetOk(ctx, handler.Target, play.Target) || (handler.Validate != null && !handler.Validate(ctx, play)))
                        return PlayResult.InvalidTarget;
                }
                if (play.Def.Trap != null && ctx.Traps.IsFull) return PlayResult.TrapZoneFull;
            }
            return PlayResult.Ok;
        }

        private static void Apply(BattleContext ctx, CardPlay play, CardHandler handler, int cost)
        {
            bool isMonster = play.Def.Type == CardType.Monster;
            var source = isMonster ? BattleEventSource.Summon : BattleEventSource.Skill;
            var card = play.Card;
            ctx.IsApplyingCardUse = true;
            ctx.RecordCardUse(card, cost, play.Target, play.Position, source);
            int sequence = card.KeywordUseSequence.Value;
            ctx.Events.PushCause(sequence);
            try
            {
                ctx.RunWithOrigin(new StatusOrigin { Source = source, CardInstanceId = card.InstanceId }, () =>
                {
                    if (!ctx.Player.TrySpendCrystal(cost, (before, after) => ctx.RecordCardCost(card, before, after)))
                        throw new System.InvalidOperationException("validated card cost could not be paid");
                    card.CombatCostDiscount = 0;
                    if (ctx.IsTopCard(card)) card.TopDirectUsedInBattle = true;
                    var deck = ctx.Player.Deck;
                    card.ExhaustOnUse = play.Def.Exhaust;
                    deck.BeginUse(card);
                    if (play.Sacrifices != null)
                    {
                        ApplySacrificeCard(ctx, play, handler, isMonster);
                    }
                    else if (isMonster)
                    {
                        var monster = MonsterFactory.FromCard(ctx, play.Def, card);
                        OfficialMonsterTraitRuntime.Preselect(monster, play.Target);
                        play.Summoned = monster;
                        ctx.Field.TrySummonAlly(monster, play.Position, ctx, _ =>
                        {
                            if (play.UsesStarterCrownDiscount) OfficialRelicEffects.ConsumeStarterCrownDiscount(ctx);
                            deck.PlaceUsedMonster(card);
                            ctx.RecordKeywordMove(card, CardZone.Hand, "Use");
                            card.KeywordUseSequence = null;
                            handler?.Enqueue?.Invoke(ctx, play);
                        });
                    }
                    else if (play.Def.Trap != null)
                    {
                        ctx.Traps.Install(card, play.Def.Trap);
                        card.KeywordUseSequence = null;
                    }
                    else
                    {
                        // 기존 기회 포착의 같은 턴 재순환 금지는 콘텐츠 교체 전까지 유지한다.
                        card.DeferDiscardAfterUse = play.Def.Id == "NEU_ACT_001" && !card.HasEcho && !card.IsTemporary;
                        ctx.RecordKeywordMove(card, CardZone.Hand, "Use");
                        // RD08-R04: 선택 순서대로 대상마다 부활 Main. 대상 비용은 더하지 않는다 (U08-2·R05).
                        if (play.ReviveTargets != null)
                            foreach (var target in play.ReviveTargets)
                                ctx.Queue.EnqueueMain(new ReviveAction { Card = target, ExpectedMark = target.DeathMark, Reviver = card });
                        // RD-09 F06: 융합 Main 1개. 재료는 ① 시점 사본으로 실행 직전에 다시 검증한다.
                        if (play.FusionSelection != null)
                            ctx.Queue.EnqueueMain(new FusionAction { Selection = play.FusionSelection, FusionCard = card });
                        // RD-09 A-08: 성장 특성 활성화 Main (활성화가 필요한 미활성 대상에만).
                        if (play.Def.ActivatesEvolution && play.Target is RuntimeMonster grow && EvolutionRules.CanActivate(ctx, grow))
                            ctx.Queue.EnqueueMain(new EvolutionActivationAction { Target = grow, ExpectedEntityId = grow.EntityId, SourceCard = card });
                        // RD-15 원소 부여: 원소 변환 또는 원소 강화 Main 1개. 실행 직전 다시 검증한다.
                        if (play.Def.ImbuesElement && play.Target is RuntimeMonster imbued && play.Element.HasValue)
                            ctx.Queue.EnqueueMain(new ElementImbueAction { Target = imbued, ExpectedEntityId = imbued.EntityId, Element = play.Element.Value, SourceCard = card });
                        handler?.Enqueue?.Invoke(ctx, play);
                    }
                    ctx.RecordCardPlayed(cost);
                });
            }
            finally
            {
                OfficialRelicEffects.FlushShieldGrants(ctx);
                OfficialRelicEffects.FlushAllyHeals(ctx);
                ctx.Events.PopCause(sequence);
                ctx.IsApplyingCardUse = false;
            }
        }

        /// <summary>
        /// ① 부활 검증 (`RD08-R02`·`V01`): HOL 권한, 사전 선택 1~상한, 중복 없음, 모든 대상이 §10.2 조건, 빈 칸 ≥ 1.
        /// 부활 카드가 아니면 부활 대상을 받지 않는다. 거부는 상태·난수·사건 변화 0이다 (`RD08-J02`).
        /// </summary>
        private static PlayResult ValidateRevives(BattleContext ctx, CardPlay play, CardHandler handler)
        {
            int max = handler?.ReviveMax ?? 0;
            var picked = play.ReviveTargets;
            if (max <= 0) return picked != null && picked.Count > 0 ? PlayResult.InvalidTarget : PlayResult.Ok;
            if (!ClassAbilityRules.Allows(play.Def.Class, ClassAbility.Revive)) return PlayResult.InvalidDefinition;
            if (play.Def.Type == CardType.Monster) return PlayResult.NotImplemented;
            if (picked == null || picked.Count < 1 || picked.Count > max) return PlayResult.InvalidTarget;
            var seen = new System.Collections.Generic.HashSet<RuntimeCard>();
            foreach (var card in picked)
                if (card == null || !seen.Add(card) || !ctx.CanReviveCard(card)) return PlayResult.InvalidTarget;
            if (!ctx.Field.AutoAllySlot().HasValue) return PlayResult.InvalidTarget;
            return PlayResult.Ok;
        }

        /// <summary>희생 수 [최소, 최대]: 정의 값이 있으면 정의, 없으면 카드 동작 (`RD08-S03`·`S09`).</summary>
        internal static (int min, int max) SacrificeSpec(CardDefinition def, CardHandler handler) =>
            (def.SacrificeMin ?? handler?.SacrificeMin ?? 0, def.SacrificeMax ?? handler?.SacrificeMax ?? 0);

        /// <summary>
        /// ① 희생 검증 (`RD08-S05`~`S10`, `RD08-P02`): 클래스 권한, 선택 수 [최소, 최대], 중복 없음, 대상 유효성.
        /// 거부는 상태·난수·사건 변화 0이다.
        /// </summary>
        private static PlayResult ValidateSacrifices(BattleContext ctx, CardPlay play, CardPlay request, CardHandler handler)
        {
            var (min, max) = SacrificeSpec(play.Def, handler);
            if (max <= 0)
                return request.Sacrifices != null && request.Sacrifices.Count > 0 ? PlayResult.InvalidTarget : PlayResult.Ok;
            if (!ClassAbilityRules.Allows(play.Def.Class, ClassAbility.Sacrifice)) return PlayResult.InvalidDefinition;
            var picked = new System.Collections.Generic.List<RuntimeMonster>();
            if (request.Sacrifices != null)
            {
                foreach (var m in request.Sacrifices) picked.Add(m);
            }
            else if (play.Target is RuntimeMonster selected && handler != null
                && (handler.Target == CardTarget.SelectedAlly || handler.Target == CardTarget.OptionalAlly))
            {
                picked.Add(selected);
            }
            // 대상 규칙이 아군인 카드는 고른 대상과 희생 대상이 같아야 한다 (검사·기록 대상과 실제 희생 대상 일치)
            if (request.Sacrifices != null && play.Target != null && handler != null
                && (handler.Target == CardTarget.SelectedAlly || handler.Target == CardTarget.OptionalAlly)
                && !(picked.Count == 1 && ReferenceEquals(picked[0], play.Target)))
                return PlayResult.InvalidTarget;
            if (picked.Count < min || picked.Count > max) return PlayResult.InvalidTarget;
            var seen = new System.Collections.Generic.HashSet<RuntimeMonster>();
            foreach (var m in picked)
            {
                if (m == null || !seen.Add(m) || ctx.ValidateSacrificeTarget(m) != SacrificeResult.Ok) return PlayResult.InvalidTarget;
            }
            play.Sacrifices = picked;
            return PlayResult.Ok;
        }

        /// <summary>
        /// 희생 카드 ② (`RD-08` §5.4): 소환 칸 예약 → 희생 Main(선택 순서) → 소환 Main → 카드별 보상 Main.
        /// 비용·사용 중 이동은 호출 전에 끝났다. 환불·롤백은 없다 (`RD08-J02`).
        /// </summary>
        private static void ApplySacrificeCard(BattleContext ctx, CardPlay play, CardHandler handler, bool isMonster)
        {
            var card = play.Card;
            var deck = ctx.Player.Deck;
            var session = new CardSacrificeSession
            {
                Card = card,
                // AMB-01: 필수 희생(최소 ≥ 1) 판정은 기존 공식 해석 경로의 최소 희생 수를 쓴다. 선택 희생(최소 0)은 미달 판정이 없다.
                SacrificeMin = SacrificeSpec(play.Def, handler).min,
                ReservationKind = isMonster ? AllyReservationKind.SacrificeMonster : AllyReservationKind.SacrificeSkillToken
            };
            session.Targets.AddRange(play.Sacrifices);
            play.SacrificeSession = session;
            ctx.BeginSacrificeSession(session);
            if (!isMonster)
                ctx.RecordKeywordMove(card, CardZone.Hand, "Use");
            if (isMonster || handler?.ReservesSacrificeSummonSlot == true)
            {
                if (isMonster)
                {
                    session.Summon = MonsterFactory.FromCard(ctx, play.Def, card);
                    OfficialMonsterTraitRuntime.Preselect(session.Summon, play.Target);
                    play.Summoned = session.Summon;
                }
                // 스킬 예약(F8 SacrificeReserved)은 지정 칸 없이 예약되지 않은 첫 빈 슬롯이다.
                if (ctx.Field.TryReserveAllySlot(ctx, isMonster ? play.Position : null, session.ReservationKind, session, out var reservation))
                {
                    session.Reservation = reservation;
                    var slot = reservation.Slot;
                    int? cause = ctx.Events.CurrentCauseSequence;
                    ctx.Events.RecordEvent(cause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary,
                        BattleEventKind.AllySummonSlotReserved, BattleEventSource.Summon, cause,
                        cardInstanceId: card.InstanceId, detailCode: slot.ToString());
                }
                else
                {
                    session.AwaitingReleasedSlot = true;
                }
            }
            foreach (var target in session.Targets)
                ctx.Queue.EnqueueMain(new SacrificeAction { Target = target, ExpectedEntityId = target.EntityId, Session = session });
            if (isMonster)
            {
                ctx.Queue.EnqueueMain(new SacrificeSummonAction
                {
                    Session = session,
                    OnPlaced = _ =>
                    {
                        if (play.UsesStarterCrownDiscount) OfficialRelicEffects.ConsumeStarterCrownDiscount(ctx);
                        deck.PlaceUsedMonster(card);
                        ctx.RecordKeywordMove(card, CardZone.Hand, "Use");
                        card.KeywordUseSequence = null;
                    }
                });
            }
            if (handler?.Enqueue != null)
                ctx.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "SacrificeReward", x => handler.Enqueue(x, play)));
            // IMP-090: 공식 몬스터 카드의 희생 후속 (실제 희생·실제 소환 뒤, NEC.NM12·NM13·TP03.A).
            if (isMonster && OfficialMonsterTraitRuntime.HasSacrificeFollowUps(play.Def))
                ctx.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "OfficialSacrificeFollowUp", x => OfficialMonsterTraitRuntime.OnSacrificeSucceeded(x, play)));
        }

        private static PlayResult ValidateMonster(BattleContext ctx, CardPlay play, CardHandler handler)
        {
            var targetRule = handler?.Target ?? CardTarget.None;
            bool takesAlly = targetRule == CardTarget.OptionalAlly || targetRule == CardTarget.AdjacentAlly || targetRule == CardTarget.SelectedFriendly;
            if (targetRule == CardTarget.SelectedFriendly && !TargetOk(ctx, targetRule, play.Target)) return PlayResult.InvalidTarget;
            // IMP-090: 공식 특성의 소환 시 사전 선택 (`RD-15` R3-B "소환 시 대상은 사전 입력으로 검증"). 적은 필수, 다른 아군은 선택.
            var preselection = OfficialMonsterTraitRuntime.PreselectionOf(play.Def);
            if (preselection == OfficialTraitPreselection.Enemy)
            {
                if (!TargetOk(ctx, CardTarget.SelectedEnemy, play.Target)) return PlayResult.InvalidTarget;
            }
            else if (preselection == OfficialTraitPreselection.HealableAlly || preselection == OfficialTraitPreselection.PoisonedAlly)
            {
                if (play.Target == null)
                {
                    if (ctx.Allies.Any(ally => OfficialMonsterTraitRuntime.IsSelectableAlly(ctx, ally, preselection)))
                        return PlayResult.InvalidTarget;
                }
                else if (!OfficialMonsterTraitRuntime.IsSelectableAlly(ctx, play.Target as RuntimeMonster, preselection))
                    return PlayResult.InvalidTarget;
            }
            else if (preselection == OfficialTraitPreselection.OtherAlly)
            {
                if (play.Target != null && !TargetOk(ctx, CardTarget.SelectedAlly, play.Target)) return PlayResult.InvalidTarget;
            }
            else
            {
                if (play.Target != null && !takesAlly) return PlayResult.InvalidTarget;
                if (play.Target != null && targetRule != CardTarget.SelectedFriendly && !TargetOk(ctx, CardTarget.SelectedAlly, play.Target)) return PlayResult.InvalidTarget;
            }
            // RD08-S14: 만석에서도 필수 희생 조건(최소 ≥ 1) 몬스터 카드는 유효하게 고른 희생 대상의 칸으로 배치 가능하다.
            // 칸은 첫 실제 희생 때 정하므로 지정 칸과, 칸을 알아야 하는 카드 검사(AdjacentAlly)는 받지 않는다.
            if (play.Sacrifices != null && play.Sacrifices.Count > 0 && SacrificeSpec(play.Def, handler).min >= 1
                && !ctx.Field.AutoAllySlot().HasValue)
            {
                if (play.Position.HasValue || targetRule == CardTarget.AdjacentAlly) return PlayResult.InvalidTarget;
                if (handler?.Validate != null && !handler.Validate(ctx, play)) return PlayResult.InvalidTarget;
                return PlayResult.Ok;
            }
            // 효과가 소환 칸을 알아야 하므로(모방 슬라임) 자동 배치 칸을 먼저 정한다. 같은 칸을 지정한 것과 같다
            var slotResult = ctx.Field.CheckAllySummonSlot(play.Position, out var slot);
            if (slotResult == SummonResult.RejectedFullField) return PlayResult.FieldFull;
            if (slotResult != SummonResult.Placed) return PlayResult.InvalidTarget;
            play.Position = slot;
            if (handler?.Validate != null && !handler.Validate(ctx, play)) return PlayResult.InvalidTarget;

            return PlayResult.Ok;
        }

        private static bool TargetOk(BattleContext ctx, CardTarget rule, RuntimeUnit target)
        {
            switch (rule)
            {
                case CardTarget.None: return target == null;
                case CardTarget.SelectedEnemy: return target is RuntimeEnemy e && ctx.Enemies.Contains(e) && ctx.IsValidLiveUnit(e, true);
                case CardTarget.SelectedAlly: return target is RuntimeMonster m && ctx.Allies.Contains(m) && ctx.IsValidLiveUnit(m, true);
                case CardTarget.SelectedFriendly:
                    return (target != null && target == ctx.Player && !target.IsDead) || TargetOk(ctx, CardTarget.SelectedAlly, target);
                case CardTarget.OptionalAlly: return target == null || TargetOk(ctx, CardTarget.SelectedAlly, target);
                // RD08-V02: 부활 대상은 카드 인스턴스로 사전 선택한다(CardPlay.ReviveTargets). 사망 개체를 대상으로 받지 않는다.
                case CardTarget.GraveyardAlly: return target == null;
                default: return false;
            }
        }
    }

    /// <summary>몬스터 카드 → 런타임 몬스터 (`08` 스탯, `09` Monster_Effects는 MonsterEffects가 구독).</summary>
    public static class MonsterFactory
    {
        private const string SkeletonTokenId = "TOKEN_SKELETON";
        /// <summary>전투 컨텍스트 없이 만든 토큰(테스트 직접 생성)용 순번. 전투 경로는 세션 순번을 쓴다 (IMP-027).</summary>
        private static int _seq;

        /// <summary>이 카드로 새로 나오는 개체의 처음 능력치.</summary>
        public static (int hp, int attack, int defense) StatsOf(CardDefinition def, bool upgraded) => upgraded
            ? (def.UpHp ?? def.Hp, def.UpAtk ?? def.Atk, def.UpDef ?? def.Def)
            : (def.Hp, def.Atk, def.Def);

        public static RuntimeMonster FromCard(BattleContext ctx, CardDefinition def, RuntimeCard card)
        {
            var (hp, atk, dfn) = StatsOf(def, card != null && card.Upgraded);
            // 개체 이름은 사건 DetailCode에 실리므로 세션 안에서만 증가한다: 같은 시드·입력 → 같은 사건 (RD-03 §4, IMP-027).
            var m = new RuntimeMonster($"M{(ctx != null ? ctx.NextUnitNameSequence() : ++_seq)}", def.Id, hp, atk, dfn, card)
            {
                Level = def.Level
            };
            if (def.Soulbound) m.Tags.Add("Soulbound");
            if (card != null && card.IsBattleFusionResult) m.IsFusionResult = true;
            OfficialMonsterTraitRuntime.Prepare(m, def);
            return m;
        }

        public static RuntimeMonster Token(int hp, int atk, int def) => Token(++_seq, hp, atk, def);

        private static RuntimeMonster Token(int sequence, int hp, int atk, int def) =>
            new RuntimeMonster($"T{sequence}", SkeletonTokenId, hp, atk, def, null, isToken: true) { Level = 1 };

        internal static void QueueSkeletons(BattleContext context, int requested, int hp, int atk)
        {
            int scheduled = 0;
            var events = context.Events;
            int? cause = events.CurrentCauseSequence;
            int? sourceCard = context.CurrentOrigin?.CardInstanceId;
            var placed = events.HasActiveJu ? new System.Collections.Generic.List<BattleEntityId>() : null;

            void RecordResult()
            {
                events.RecordEvent(cause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary,
                    BattleEventKind.TokensCreated, BattleEventSource.Summon, cause, cardInstanceId: sourceCard,
                    deltaValue: requested, afterValue: placed.Count,
                    detailCode: $"{SkeletonTokenId}:{string.Join(",", placed)}");
            }

            System.Action<BattleEntityId> onPlaced = null;
            System.Action<AllyPlacementFailure> onFailed = null;
            int resolved = 0;
            if (placed != null)
            {
                // 예약한 소환이 모두 확정(배치 또는 실패)되면 결과 사건 1회: 요청·실제·ID 목록 (FIX-QA-06 T54).
                onPlaced = id =>
                {
                    placed.Add(id);
                    if (++resolved == scheduled) RecordResult();
                };
                onFailed = _ =>
                {
                    if (++resolved == scheduled) RecordResult();
                };
            }

            while (scheduled < requested && context.Field.AutoAllySlot().HasValue)
            {
                if (context.Field.TrySummonAlly(Token(context.NextUnitNameSequence(), hp, atk, 0), null, context, onPlaced, onFailed) != SummonResult.Placed)
                    break;
                scheduled++;
            }
            if (scheduled == 0 && placed != null && !context.Queue.EmergencyStopped) RecordResult();
        }
    }
}
