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
        InvalidDefinition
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
        HandMonster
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
        internal ClassAbility? RequiredClassAbility;
        public System.Action<BattleContext, CardPlay> Enqueue;
    }

    /// <summary>
    /// 카드 사용 흐름 (`04` §4 카드 실행 흐름, `10`): Phase·손패·비용·대상을 검사하고, 통과하면 비용을 내고 카드를 옮긴 뒤 효과를 큐에 넣는다.
    /// 검사에서 거부되면 아무것도 바뀌지 않는다 (몬스터 칸 부족도 비용 미소모, `09` §3).
    /// </summary>
    public static class CardPlayer
    {
        internal static int ResolveCost(RuntimeCard card) => System.Math.Max(0, card.Cost);

        public static PlayResult Play(BattleContext ctx, CardPlay request)
        {
            if (ctx.IsReadOnlyCallback || ctx.BlocksNormalInput || ctx.IsApplyingCardUse || ctx.Queue.IsProcessing
                || ctx.IsResumingChoice || ctx.HasCardUseInActiveJudgment || ctx.Queue.PendingCount >= BattleLimits.MaxQueueCount
                || ctx.State != BattleState.PlayerPhase || (!ctx.Events.HasActiveJu && ctx.Queue.HasPendingActions))
                return PlayResult.InvalidPhase;
            if (request == null) return PlayResult.NotInHand;
            var play = new CardPlay
            {
                Card = request.Card, Target = request.Target, Position = request.Position,
                ChosenCard = request.ChosenCard, SelectedAttackerOrAlly = request.SelectedAttackerOrAlly
            };
            if (ctx.Player?.Deck?.ContainsInHand(play.Card) != true) return PlayResult.NotInHand;
            if (play.Card.BattleCardId.HasValue && !ctx.Ids.ValidateBattleCardReference(play.Card.BattleCardId.Value).IsValid)
                return PlayResult.NotInHand;
            play.Def = ctx.Cards?.Get(play.Card.CardId);
            if (play.Def == null) return PlayResult.UnknownCard;
            int cost = ResolveCost(play.Card);
            if (play.Def.CostFor(play.Card.Upgraded) < 0 || !ctx.Player.CanPayCrystal(cost)) return PlayResult.NotEnoughCrystal;

            var handler = CardEffects.For(play.Def.Id);
            if (handler?.RequiredClassAbility is ClassAbility ability && !ClassAbilityRules.Allows(play.Def.Class, ability))
                return PlayResult.InvalidDefinition;
            if (play.ChosenCard != null && play.ChosenCard.OwnerDeck != ctx.Player.Deck)
                return PlayResult.InvalidTarget;
            if (play.SelectedAttackerOrAlly != null && !TargetOk(ctx, CardTarget.SelectedAlly, play.SelectedAttackerOrAlly))
                return PlayResult.InvalidTarget;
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
                if (handler == null) return play.Def.Type == CardType.Curse ? PlayResult.Unplayable : PlayResult.NotImplemented;
                if (handler.OpensLegacyChoice && ctx.Events.HasActiveJu && !ctx.AllowsChoiceInActiveJudgment)
                    return PlayResult.InvalidPhase;
                if (!TargetOk(ctx, handler.Target, play.Target) || (handler.Validate != null && !handler.Validate(ctx, play)))
                    return PlayResult.InvalidTarget;
            }
            if (ctx.Events.HasActiveJu)
                Apply(ctx, play, handler, cost);
            else
            {
                var input = new JudgmentInputRecord("PlayCard", ctx.Player.EntityId, play.Target?.EntityId, play.Card.InstanceId);
                ctx.ExecuteJudgment(input, battle => Apply(battle, play, handler, cost), JudgmentInputKind.Player);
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
                    var deck = ctx.Player.Deck;
                    card.ExhaustOnUse = play.Def.Exhaust;
                    deck.BeginUse(card);
                    if (isMonster)
                    {
                        var monster = MonsterFactory.FromCard(ctx, play.Def, card);
                        play.Summoned = monster;
                        ctx.Field.TrySummonAlly(monster, play.Position, ctx, _ =>
                        {
                            deck.PlaceUsedMonster(card);
                            ctx.RecordKeywordMove(card, CardZone.Hand, "Use");
                            card.KeywordUseSequence = null;
                            handler?.Enqueue?.Invoke(ctx, play);
                        });
                    }
                    else
                    {
                        // 기존 기회 포착의 같은 턴 재순환 금지는 콘텐츠 교체 전까지 유지한다.
                        card.DeferDiscardAfterUse = play.Def.Id == "NEU_ACT_001" && !card.HasEcho && !card.IsTemporary;
                        ctx.RecordKeywordMove(card, CardZone.Hand, "Use");
                        handler.Enqueue(ctx, play);
                    }
                    ctx.RecordCardPlayed(cost);
                });
            }
            finally
            {
                ctx.Events.PopCause(sequence);
                ctx.IsApplyingCardUse = false;
            }
        }

        private static PlayResult ValidateMonster(BattleContext ctx, CardPlay play, CardHandler handler)
        {
            var targetRule = handler?.Target ?? CardTarget.None;
            bool takesAlly = targetRule == CardTarget.OptionalAlly || targetRule == CardTarget.AdjacentAlly || targetRule == CardTarget.SelectedFriendly;
            if (targetRule == CardTarget.SelectedFriendly && !TargetOk(ctx, targetRule, play.Target)) return PlayResult.InvalidTarget;
            if (play.Target != null && !takesAlly) return PlayResult.InvalidTarget;
            if (play.Target != null && targetRule != CardTarget.SelectedFriendly && !TargetOk(ctx, CardTarget.SelectedAlly, play.Target)) return PlayResult.InvalidTarget;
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
                case CardTarget.SelectedAlly: return target is RuntimeMonster m && ctx.Allies.Contains(m) && !m.SacrificeReserved && ctx.IsValidLiveUnit(m, true);
                case CardTarget.SelectedFriendly:
                    return (target != null && target == ctx.Player && !target.IsDead) || TargetOk(ctx, CardTarget.SelectedAlly, target);
                case CardTarget.OptionalAlly: return target == null || TargetOk(ctx, CardTarget.SelectedAlly, target);
                case CardTarget.GraveyardAlly: return target is RuntimeMonster dead && ctx.CanReviveAlly(dead)
                    && dead.EntityId.HasValue && dead.EntityId.Value.SessionId.Equals(ctx.SessionId)
                    && dead.SourceCard.OwnerDeck == ctx.Player.Deck;
                default: return false;
            }
        }
    }

    /// <summary>몬스터 카드 → 런타임 몬스터 (`08` 스탯, `09` Monster_Effects는 MonsterEffects가 구독).</summary>
    public static class MonsterFactory
    {
        private const string SkeletonTokenId = "TOKEN_SKELETON";
        private static int _seq;

        public static RuntimeMonster FromCard(BattleContext ctx, CardDefinition def, RuntimeCard card)
        {
            bool up = card != null && card.Upgraded;
            int hp = up && def.UpHp.HasValue ? def.UpHp.Value : def.Hp;
            int atk = up && def.UpAtk.HasValue ? def.UpAtk.Value : def.Atk;
            int dfn = up && def.UpDef.HasValue ? def.UpDef.Value : def.Def;
            var m = new RuntimeMonster($"M{++_seq}", def.Id, hp, atk, dfn, card)
            {
                Level = def.Level,
                SacrificeCrystalOverride = def.SacrificeCrystal
            };
            if (def.Soulbound) m.Tags.Add("Soulbound");
            return m;
        }

        public static RuntimeMonster Token(int hp, int atk, int def)
        {
            return new RuntimeMonster($"T{++_seq}", SkeletonTokenId, hp, atk, def, null, isToken: true) { Level = 1 };
        }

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
            if (placed != null)
            {
                onPlaced = id =>
                {
                    placed.Add(id);
                    if (placed.Count == scheduled) RecordResult();
                };
            }

            while (scheduled < requested && context.Field.AutoAllySlot().HasValue)
            {
                if (context.Field.TrySummonAlly(Token(hp, atk, 0), null, context, onPlaced) != SummonResult.Placed)
                    break;
                scheduled++;
            }
            if (scheduled == 0 && placed != null && !context.Queue.EmergencyStopped) RecordResult();
        }
    }
}
