using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>전투 하나의 공식 유물 발동 한도. 새 전투는 새 상태를 쓴다.</summary>
    internal sealed class OfficialRelicState
    {
        public bool Attached;
        public bool DeckBound;
        public bool N01Used;
        public bool N02Used;
        public bool N03Used;
        public bool N04Used;
        public bool N05Used;
        public bool N06Used;
        public bool N07Used;
        public bool B01Used;
        public bool B02Used;
        public bool B03Used;
        public bool B04Used;
        public bool PendingN04;
        public bool PendingB01;
        public bool ApplyingBonus;
        /// <summary>쓴 카드의 고유 효과가 끝나면 할 낡은 지도 드로우 (D-108). 없으면 null.</summary>
        public System.Action PendingN03;
        public readonly List<RuntimeUnit> PendingShieldTargets = new List<RuntimeUnit>();

        /// <summary>이 유물의 한도를 이미 썼는지 (화면 표시용). 상점 인장은 전투 한도가 없다.</summary>
        internal bool IsUsed(string relicId)
        {
            switch (relicId)
            {
                case RelicIds.NormalBoneCharm: return N01Used;
                case RelicIds.NormalDrySpring: return N02Used;
                case RelicIds.NormalOldMap: return N03Used;
                case RelicIds.NormalThornRing: return N04Used;
                case RelicIds.NormalIronShard: return N05Used;
                case RelicIds.NormalPoisonVial: return N06Used;
                case RelicIds.NormalAshPouch: return N07Used;
                case RelicIds.BossGraveKey: return B01Used;
                case RelicIds.BossAntidoteMoss: return B02Used;
                case RelicIds.BossSealPouch: return B03Used;
                case RelicIds.BossCrownShard: return B04Used;
                default: return false;
            }
        }
    }

    /// <summary>
    /// 공식 유물 12종의 효과 실행과 발동 한도 (`RD-17` §3~§5, `RD-18` 부록 §5, `RD-21` PACKAGE-01·PACKAGE-04).
    /// 레거시 유물 동작은 <see cref="RelicEffects"/>가 유지한다.
    /// </summary>
    public static class OfficialRelicEffects
    {
        public static readonly IReadOnlyList<string> OfficialIds = new[]
        {
            RelicIds.NormalBoneCharm, RelicIds.NormalDrySpring, RelicIds.NormalOldMap, RelicIds.NormalThornRing,
            RelicIds.NormalIronShard, RelicIds.NormalPoisonVial, RelicIds.NormalAshPouch, RelicIds.NormalShopSeal,
            RelicIds.BossGraveKey, RelicIds.BossAntidoteMoss, RelicIds.BossSealPouch, RelicIds.BossCrownShard
        };

        /// <summary>공식 유물은 희생·융합·진화·전투 회복·부활을 직접 실행하지 않는다 (`RD-17` §7).</summary>
        public static bool OfficialRelicExecutesClassAbility(string relicId, string ownerClass, ClassAbility ability)
        {
            return false;
        }

        public static bool IsOfficial(string relicId) => relicId != null && OfficialIds.Contains(relicId);

        internal static void Attach(BattleContext ctx)
        {
            if (ctx == null) return;
            var state = State(ctx);
            if (state.Attached) return;
            state.Attached = true;
            BindDeck(ctx, state);
            if (ctx.Player != null && BattleStartAlreadyApplied(ctx))
                ApplyBattleStart(ctx);
        }

        internal static void ApplyBattleStart(BattleContext ctx)
        {
            var state = Active(ctx);
            if (state == null || !Owns(ctx, RelicIds.NormalBoneCharm) || state.N01Used || ctx.Player == null || ctx.Player.IsDead)
                return;
            int before = ctx.Player.Shield;
            ctx.RunWithOrigin(new StatusOrigin { Source = BattleEventSource.System },
                () => ctx.Player.Statuses.Apply(StatusType.Shield, 4, ctx));
            if (ctx.Player.Shield - before >= 1) state.N01Used = true;
        }

        internal static void OnRoundStart(BattleContext ctx)
        {
            var state = ctx?.OfficialRelics;
            if (state == null) return;
            state.N04Used = false;
            state.N05Used = false;
            state.PendingN04 = false;
            state.PendingShieldTargets.Clear();
        }

        internal static void OnCardPlayed(BattleContext ctx, int cost)
        {
            var state = Active(ctx);
            if (state == null || ctx.Player == null) return;
            var seen = new HashSet<string>();
            foreach (var id in ctx.Relics)
            {
                if (!seen.Add(id)) continue;
                if (id == RelicIds.NormalDrySpring) TryDrySpring(ctx, state, cost);
                else if (id == RelicIds.NormalOldMap && !state.N03Used) ReserveOldMap(ctx, state);
            }
        }

        /// <summary>
        /// 카드 고유 효과의 큐가 모두 비었을 때 부른다 (D-108). 카드가 선택을 기다리면 그 선택까지 끝난 뒤로 미룬다.
        /// 드로우가 새 효과를 큐에 넣을 수 있다.
        /// </summary>
        internal static void OnCardEffectsResolved(BattleContext ctx)
        {
            var draw = ctx.OfficialRelics?.PendingN03;
            if (draw == null || ctx.IsAwaitingChoice) return;
            ctx.OfficialRelics.PendingN03 = null;
            if (!ctx.Player.IsDead) draw();
        }

        internal static void NoteShieldGrant(BattleContext ctx, RuntimeUnit target)
        {
            var state = Active(ctx);
            if (state == null || state.ApplyingBonus || state.N05Used || !Owns(ctx, RelicIds.NormalIronShard)) return;
            if (target == null || target.IsDead || !IsCardShieldSource(ctx) || !IsPlayerSide(ctx, target)) return;
            if (!state.PendingShieldTargets.Contains(target)) state.PendingShieldTargets.Add(target);
        }

        internal static void FlushShieldGrants(BattleContext ctx)
        {
            var state = Active(ctx);
            if (state == null || state.ApplyingBonus || state.PendingShieldTargets.Count == 0) return;
            var pending = state.PendingShieldTargets.ToArray();
            state.PendingShieldTargets.Clear();
            if (state.N05Used || !Owns(ctx, RelicIds.NormalIronShard)) return;

            RuntimeUnit chosen = null;
            int best = int.MaxValue;
            foreach (var target in pending)
            {
                if (target == null || target.IsDead || !IsPlayerSide(ctx, target) || target.Shield >= StatusContainer.MaxShield)
                    continue;
                int order = target.EntityId.HasValue ? target.EntityId.Value.Sequence : int.MaxValue;
                if (chosen == null || order < best)
                {
                    chosen = target;
                    best = order;
                }
            }
            if (chosen == null) return;

            int before = chosen.Shield;
            state.ApplyingBonus = true;
            try
            {
                ctx.RunWithOrigin(new StatusOrigin { Source = BattleEventSource.System },
                    () => chosen.Statuses.Apply(StatusType.Shield, 1, ctx));
            }
            finally
            {
                state.ApplyingBonus = false;
            }
            if (chosen.Shield - before >= 1) state.N05Used = true;
        }

        internal static int AdjustPoisonGrant(BattleContext ctx, RuntimeUnit target, int amount)
        {
            var state = Active(ctx);
            if (state == null || state.ApplyingBonus || state.N06Used || !Owns(ctx, RelicIds.NormalPoisonVial)) return amount;
            if (target == null || target.IsDead || !IsAllyPoisonGrant(ctx)) return amount;
            int oldStacks = target.Statuses.Stacks(StatusType.Poison);
            int withoutBonus = System.Math.Min(StatusContainer.MaxDotStacks, oldStacks + amount);
            int withBonus = System.Math.Min(StatusContainer.MaxDotStacks, oldStacks + amount + 1);
            if (withBonus <= withoutBonus) return amount;
            state.N06Used = true;
            return amount + 1;
        }

        internal static int AdjustOutgoingBaseDamage(BattleContext ctx, DamageAction action, int baseDamage, bool applying)
        {
            var state = Active(ctx);
            if (state == null || action == null || state.N04Used || !Owns(ctx, RelicIds.NormalThornRing)) return baseDamage;
            if (!IsAllyDirectAttack(action)) return baseDamage;
            if (applying) state.PendingN04 = true;
            return baseDamage + 1;
        }

        internal static int AdjustOutgoingBaseDamage(BattleContext ctx, DamageGroupHit hit, int baseDamage)
        {
            var state = Active(ctx);
            if (state == null || hit == null || state.N04Used || !Owns(ctx, RelicIds.NormalThornRing)) return baseDamage;
            // 묶음 피해는 IsAttack만으로 직접 공격을 구분하지 않는다 (`RD-17` N04). 직접 공격 출처만 본다.
            if (hit.EventSource != BattleEventSource.DirectAttack || hit.IsReflect || hit.IsArea || hit.IsStatusTick || hit.IsExecute)
                return baseDamage;
            if (!(hit.Source is RuntimeMonster ally) || ally.Team != TeamType.Player) return baseDamage;
            if (hit.Target == null || hit.Target.IsDead) return baseDamage;
            state.PendingN04 = true;
            return baseDamage + 1;
        }

        internal static int AdjustIncomingFlatReduction(BattleContext ctx, DamageAction action, int reduction, bool applying)
        {
            var state = Active(ctx);
            if (state == null || action == null || state.B01Used || !Owns(ctx, RelicIds.BossGraveKey)) return reduction;
            if (!IsIncomingFormulaHit(ctx, action)) return reduction;
            if (applying) state.PendingB01 = true;
            return reduction + 1;
        }

        /// <summary>이 피해가 들어가면 전투당 1회 감소(B01)를 쓰는지. 조회 전용이다.</summary>
        internal static bool SpendsLimitedReduction(BattleContext ctx, DamageAction action) =>
            AdjustIncomingFlatReduction(ctx, action, 0, applying: false) > 0;

        internal static int AdjustIncomingFlatReduction(BattleContext ctx, DamageGroupHit hit, int reduction)
        {
            var state = Active(ctx);
            if (state == null || hit == null || state.B01Used || !Owns(ctx, RelicIds.BossGraveKey)) return reduction;
            if (!IsIncomingGroupHit(ctx, hit)) return reduction;
            state.PendingB01 = true;
            return reduction + 1;
        }

        internal static void ConsumeAppliedDamageLimits(BattleContext ctx)
        {
            var state = ctx?.OfficialRelics;
            if (state == null) return;
            if (state.PendingN04)
            {
                state.N04Used = true;
                state.PendingN04 = false;
            }
            if (state.PendingB01)
            {
                state.B01Used = true;
                state.PendingB01 = false;
            }
        }

        internal static void BeforeAreaDamage(BattleContext ctx)
        {
            var state = Active(ctx);
            if (state == null || state.B04Used || !Owns(ctx, RelicIds.BossCrownShard)) return;
            var player = ctx.Player;
            if (player == null || player.IsDead || player.CurrentHP <= 0) return;
            int before = player.Shield;
            state.ApplyingBonus = true;
            try
            {
                ctx.RunWithOrigin(new StatusOrigin { Source = BattleEventSource.System },
                    () => player.Statuses.Apply(StatusType.Shield, 4, ctx));
            }
            finally
            {
                state.ApplyingBonus = false;
            }
            if (player.Shield - before >= 1) state.B04Used = true;
        }

        internal static void BeforePoisonTicks(BattleContext ctx)
        {
            var state = Active(ctx);
            if (state == null || state.B02Used || !Owns(ctx, RelicIds.BossAntidoteMoss)) return;
            RuntimeMonster chosen = null;
            int bestStacks = 0;
            int bestOrder = int.MaxValue;
            foreach (var ally in ctx.Allies)
            {
                if (ally == null || ally.IsDead) continue;
                int stacks = ally.Statuses.Stacks(StatusType.Poison);
                if (stacks <= 0) continue;
                int order = ally.EntityId.HasValue ? ally.EntityId.Value.Sequence : int.MaxValue;
                if (chosen == null || stacks > bestStacks || (stacks == bestStacks && order < bestOrder))
                {
                    chosen = ally;
                    bestStacks = stacks;
                    bestOrder = order;
                }
            }
            if (chosen == null) return;
            int before = chosen.Statuses.Stacks(StatusType.Poison);
            if (before <= 1) chosen.Statuses.Remove(StatusType.Poison);
            else
            {
                chosen.Statuses.Remove(StatusType.Poison);
                chosen.Statuses.Apply(StatusType.Poison, before - 1, ctx);
            }
            if (chosen.Statuses.Stacks(StatusType.Poison) == before - 1) state.B02Used = true;
        }

        internal static void OnDamageDeath(BattleContext ctx, RuntimeUnit unit, DeathKind kind)
        {
            var state = Active(ctx);
            if (state == null || state.N07Used || !Owns(ctx, RelicIds.NormalAshPouch)) return;
            if (kind != DeathKind.Damage || !(unit is RuntimeMonster) || unit.Team != TeamType.Player) return;
            if (ctx.Player?.Deck == null) return;
            if (ctx.Player.Deck.Hand.Count >= RuntimeDeck.HandLimit) return;
            int before = ctx.Player.Deck.Hand.Count;
            var drawn = ctx.Player.Deck.Draw(1);
            if (drawn.Count > 0 && ctx.Player.Deck.Hand.Count > before) state.N07Used = true;
        }

        internal static void OnCardEnteredDiscard(BattleContext ctx, RuntimeCard card)
        {
            var state = Active(ctx);
            if (state == null || state.B03Used || !Owns(ctx, RelicIds.BossSealPouch)) return;
            if (card == null || card.CardId != "CUR_001" || !card.BattleCardId.HasValue || card.IsFromRunDeck) return;
            if (ctx.Player?.Deck == null || card.Zone != CardZone.DiscardPile) return;
            ctx.Player.Deck.ExhaustFromDiscard(card);
            if (card.Zone == CardZone.ExhaustPile) state.B03Used = true;
        }

        internal static bool ShopSealMakesRefreshFree(RunState run)
        {
            return run != null && run.Relics.Contains(RelicIds.NormalShopSeal)
                && run.ShopSealUsedNodeId != run.CurrentNodeId;
        }

        internal static void ConsumeShopSeal(RunState run)
        {
            if (run != null) run.ShopSealUsedNodeId = run.CurrentNodeId;
        }

        internal static void Clear(BattleContext ctx)
        {
            if (ctx == null) return;
            if (ctx.Player?.Deck != null && ctx.OfficialRelics != null && ctx.OfficialRelics.DeckBound)
                ctx.Player.Deck.EnteredDiscard = null;
            ctx.OfficialRelics = null;
        }

        private static void TryDrySpring(BattleContext ctx, OfficialRelicState state, int cost)
        {
            if (state.N02Used || cost <= 0) return;
            ctx.Player.CurrentCrystal += 1;
            state.N02Used = true;
        }

        /// <summary>드로우 기록이 지금 쓰는 카드를 출처·원인으로 남기도록 함께 담아 둔다.</summary>
        private static void ReserveOldMap(BattleContext ctx, OfficialRelicState state)
        {
            var origin = ctx.CurrentOrigin;
            int? cause = ctx.Events.CurrentCauseSequence;
            state.PendingN03 = () =>
            {
                // 카드가 중간에 선택을 받으면 판정이 나뉜다. 앞 판정의 사건은 원인으로 잇지 않는다.
                bool linked = cause.HasValue && ctx.Events.ContainsEventInActiveJu(cause.Value);
                if (linked) ctx.Events.PushCause(cause.Value);
                try { ctx.RunWithOrigin(origin, () => TryOldMap(ctx, state)); }
                finally { if (linked) ctx.Events.PopCause(cause.Value); }
            };
        }

        private static void TryOldMap(BattleContext ctx, OfficialRelicState state)
        {
            if (state.N03Used || ctx.Player.Deck == null) return;
            if (ctx.Player.Deck.Hand.Count >= RuntimeDeck.HandLimit) return;
            int before = ctx.Player.Deck.Hand.Count;
            var drawn = ctx.Player.Deck.Draw(1);
            if (drawn.Count > 0 && ctx.Player.Deck.Hand.Count > before) state.N03Used = true;
        }

        private static bool IsCardShieldSource(BattleContext ctx)
        {
            var origin = ctx.CurrentOrigin;
            return origin != null && origin.CardInstanceId.HasValue
                && (origin.Source == BattleEventSource.Skill || origin.Source == BattleEventSource.Trap || origin.Source == BattleEventSource.Summon);
        }

        private static bool IsAllyPoisonGrant(BattleContext ctx)
        {
            var origin = ctx.CurrentOrigin;
            if (origin == null) return false;
            if (origin.Source == BattleEventSource.Skill || origin.Source == BattleEventSource.Trap || origin.Source == BattleEventSource.Summon) return true;
            if (origin.Actor == null || origin.Actor.Team != TeamType.Player) return false;
            return origin.Source == BattleEventSource.Trigger || origin.Source == BattleEventSource.DirectAttack;
        }

        private static bool IsPlayerSide(BattleContext ctx, RuntimeUnit target)
        {
            if (target == ctx.Player) return true;
            return target is RuntimeMonster ally && ally.Team == TeamType.Player;
        }

        private static bool IsAllyDirectAttack(DamageAction action)
        {
            if (!action.IsDirectAttack || action.IsCounter || action.IsReflect || action.IsArea || action.IsStatusTick || action.IsExecute)
                return false;
            if (!(action.Source is RuntimeMonster ally) || ally.Team != TeamType.Player) return false;
            return action.Target != null && !action.Target.IsDead;
        }

        private static bool IsIncomingFormulaHit(BattleContext ctx, DamageAction action)
        {
            if (action.IsStatusTick || action.IsReflect || action.IsCounter || action.IsExecute || action.SetHpToZero) return false;
            if (action.Target == null || action.Target.IsDead || !IsPlayerSide(ctx, action.Target)) return false;
            if (action.Source != null && action.Source.Team == TeamType.Player) return false;
            return true;
        }

        private static bool IsIncomingGroupHit(BattleContext ctx, DamageGroupHit hit)
        {
            if (hit.IsStatusTick || hit.IsReflect || hit.IsExecute) return false;
            if (hit.Target == null || hit.Target.IsDead || !IsPlayerSide(ctx, hit.Target)) return false;
            if (hit.Source != null && hit.Source.Team == TeamType.Player) return false;
            return true;
        }

        private static bool Owns(BattleContext ctx, string relicId) => ctx.Relics.Contains(relicId);

        private static OfficialRelicState State(BattleContext ctx)
        {
            if (ctx.OfficialRelics == null) ctx.OfficialRelics = new OfficialRelicState();
            return ctx.OfficialRelics;
        }

        private static OfficialRelicState Active(BattleContext ctx)
        {
            var state = ctx?.OfficialRelics;
            return state != null && state.Attached ? state : null;
        }

        private static bool BattleStartAlreadyApplied(BattleContext ctx) => ctx.Turn > 0;

        private static void BindDeck(BattleContext ctx, OfficialRelicState state)
        {
            if (state.DeckBound || ctx.Player?.Deck == null) return;
            var deck = ctx.Player.Deck;
            deck.EnteredDiscard = card => OnCardEnteredDiscard(ctx, card);
            state.DeckBound = true;
        }
    }
}
