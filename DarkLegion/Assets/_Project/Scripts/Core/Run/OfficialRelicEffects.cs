using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>전투 하나의 공식 유물 발동 한도. 새 전투는 새 상태를 쓴다.</summary>
    internal sealed class OfficialRelicState
    {
        public bool Attached;
        public bool DeckBound;
        public bool S01Used;
        public bool S02Used;
        public bool S03Used;
        public bool S04Used;
        public bool S01DiscountReserved;
        public bool ApplyingS04;
        public readonly List<RuntimeMonster> PendingS04Originals = new List<RuntimeMonster>();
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
                case RelicIds.StarterCrown: return S01Used;
                case RelicIds.StarterCore: return S02Used;
                case RelicIds.StarterToken: return S03Used;
                case RelicIds.StarterScripture: return S04Used;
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
    /// 공식 유물 16종(시작 4 + 일반 8 + 보스 4)의 효과 실행과 발동 한도 (`RD-17` §3~§5, `RD-18` 부록 §5, `01` D-113~D-117).
    /// 레거시 유물 동작은 <see cref="RelicEffects"/>가 유지한다.
    /// </summary>
    public static class OfficialRelicEffects
    {
        public static readonly IReadOnlyList<string> OfficialIds = new[]
        {
            RelicIds.StarterCrown, RelicIds.StarterCore, RelicIds.StarterToken, RelicIds.StarterScripture,
            RelicIds.NormalBoneCharm, RelicIds.NormalDrySpring, RelicIds.NormalOldMap, RelicIds.NormalThornRing,
            RelicIds.NormalIronShard, RelicIds.NormalPoisonVial, RelicIds.NormalAshPouch, RelicIds.NormalShopSeal,
            RelicIds.BossGraveKey, RelicIds.BossAntidoteMoss, RelicIds.BossSealPouch, RelicIds.BossCrownShard
        };

        /// <summary>BEA 시작 유물(RD17-S03) 사냥꾼의 증표에 적격인 직접 피해 함정 6종 (`RD-17` §3.5, `01` D-113).</summary>
        private static readonly HashSet<string> ApprovedDirectDamageTrapIds = new HashSet<string>(System.StringComparer.Ordinal)
        {
            "RD15_C_BEA_TR01", "RD15_C_BEA_TR03", "RD15_C_BEA_TR05", "RD15_C_BEA_TR06",
            "RD15_C_COM_TR01", "RD15_C_COM_TR03"
        };

        /// <summary>
        /// 공식 유물 중 클래스 전용 능력을 직접 실행하는 유일한 예외는 HOL 시작 유물 구원의 성서(RD17-S04)의 CombatHeal뿐이다 (`RD-17` §1·§7).
        /// 공용 12종과 나머지 모든 조합은 false다.
        /// </summary>
        public static bool OfficialRelicExecutesClassAbility(string relicId, string ownerClass, ClassAbility ability)
        {
            return relicId == RelicIds.StarterScripture
                && (ownerClass == "HOL" || ownerClass == "CLASS.HOL")
                && ability == ClassAbility.CombatHeal;
        }

        public static bool IsApprovedDirectDamageTrap(string cardId) =>
            !string.IsNullOrEmpty(cardId) && ApprovedDirectDamageTrapIds.Contains(cardId);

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

        /// <summary>관측자 전달용 유물 이름표 (IMP-063 EXEC-03 PM-F01).</summary>
        private static BattleMeasurementSource Measured(string relicId) =>
            new BattleMeasurementSource(BattleMeasurementSourceKind.Relic, relicId);

        /// <summary>효과를 넣기 직전에 관측자에게만 알린다. 판정·대상·난수·상태에는 쓰지 않는다 (IMP-063 EXEC-06 PM-R02).</summary>
        private static void NoteOpportunity(BattleContext ctx, string relicId) =>
            ctx.MeasurementObserver?.OnRelicOpportunity(relicId, ctx.Turn);

        internal static void ApplyBattleStart(BattleContext ctx)
        {
            var state = Active(ctx);
            if (state == null || !Owns(ctx, RelicIds.NormalBoneCharm) || state.N01Used || ctx.Player == null || ctx.Player.IsDead)
                return;
            int before = ctx.Player.Shield;
            if (before < StatusContainer.MaxShield) NoteOpportunity(ctx, RelicIds.NormalBoneCharm);
            ctx.RunWithOrigin(new StatusOrigin { Source = BattleEventSource.System }, Measured(RelicIds.NormalBoneCharm),
                () => ctx.Player.Statuses.Apply(StatusType.Shield, 4, ctx));
            if (ctx.Player.Shield - before >= 1) { state.N01Used = true; ctx.MeasurementObserver?.OnRelicTriggered(RelicIds.NormalBoneCharm, ctx.Turn); }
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

            NoteOpportunity(ctx, RelicIds.NormalIronShard); // 고른 대상은 상한 미만이다
            int before = chosen.Shield;
            state.ApplyingBonus = true;
            try
            {
                ctx.RunWithOrigin(new StatusOrigin { Source = BattleEventSource.System }, Measured(RelicIds.NormalIronShard),
                    () => chosen.Statuses.Apply(StatusType.Shield, 1, ctx));
            }
            finally
            {
                state.ApplyingBonus = false;
            }
            if (chosen.Shield - before >= 1) { state.N05Used = true; ctx.MeasurementObserver?.OnRelicTriggered(RelicIds.NormalIronShard, ctx.Turn); }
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
            NoteOpportunity(ctx, RelicIds.NormalPoisonVial);
            state.N06Used = true;
            ctx.MeasurementObserver?.OnRelicTriggered(RelicIds.NormalPoisonVial, ctx.Turn);
            return amount + 1;
        }

        internal static int AdjustOutgoingBaseDamage(BattleContext ctx, DamageAction action, int baseDamage, bool applying)
        {
            var state = Active(ctx);
            if (state == null || action == null || state.N04Used || !Owns(ctx, RelicIds.NormalThornRing)) return baseDamage;
            if (!IsAllyDirectAttack(action)) return baseDamage;
            if (applying) ArmThornRing(ctx, state);
            return baseDamage + 1;
        }

        internal static int AdjustOutgoingBaseDamage(BattleContext ctx, DamageGroupHit hit, int baseDamage, bool applying = true)
        {
            var state = Active(ctx);
            if (state == null || hit == null || state.N04Used || !Owns(ctx, RelicIds.NormalThornRing)) return baseDamage;
            // 묶음 피해는 IsAttack만으로 직접 공격을 구분하지 않는다 (`RD-17` N04). 직접 공격 출처만 본다.
            if (hit.EventSource != BattleEventSource.DirectAttack || hit.IsReflect || hit.IsArea || hit.IsStatusTick || hit.IsExecute)
                return baseDamage;
            if (!(hit.Source is RuntimeMonster ally) || ally.Team != TeamType.Player) return baseDamage;
            if (hit.Target == null || hit.Target.IsDead) return baseDamage;
            if (applying) ArmThornRing(ctx, state);
            return baseDamage + 1;
        }

        internal static int AdjustIncomingFlatReduction(BattleContext ctx, DamageAction action, int reduction, bool applying)
        {
            var state = Active(ctx);
            if (state == null || action == null || state.B01Used || !Owns(ctx, RelicIds.BossGraveKey)) return reduction;
            if (!IsIncomingFormulaHit(ctx, action)) return reduction;
            if (applying) ArmGraveKey(ctx, state);
            return reduction + 1;
        }

        /// <summary>이 피해가 들어가면 전투당 1회 감소(B01)를 쓰는지. 조회 전용이다.</summary>
        internal static bool SpendsLimitedReduction(BattleContext ctx, DamageAction action) =>
            AdjustIncomingFlatReduction(ctx, action, 0, applying: false) > 0;

        internal static int AdjustIncomingFlatReduction(BattleContext ctx, DamageGroupHit hit, int reduction, bool applying = true)
        {
            var state = Active(ctx);
            if (state == null || hit == null || state.B01Used || !Owns(ctx, RelicIds.BossGraveKey)) return reduction;
            if (!IsIncomingGroupHit(ctx, hit)) return reduction;
            if (applying) ArmGraveKey(ctx, state);
            return reduction + 1;
        }

        private static void ArmThornRing(BattleContext ctx, OfficialRelicState state)
        {
            state.PendingN04 = true;
            NoteOpportunity(ctx, RelicIds.NormalThornRing);
        }

        private static void ArmGraveKey(BattleContext ctx, OfficialRelicState state)
        {
            state.PendingB01 = true;
            NoteOpportunity(ctx, RelicIds.BossGraveKey);
        }

        internal static void ConsumeAppliedDamageLimits(BattleContext ctx)
        {
            var state = ctx?.OfficialRelics;
            if (state == null) return;
            if (state.PendingN04)
            {
                state.N04Used = true;
                state.PendingN04 = false;
                ctx.MeasurementObserver?.OnRelicTriggered(RelicIds.NormalThornRing, ctx.Turn);
            }
            if (state.PendingB01)
            {
                state.B01Used = true;
                state.PendingB01 = false;
                ctx.MeasurementObserver?.OnRelicTriggered(RelicIds.BossGraveKey, ctx.Turn);
            }
        }

        /// <summary>
        /// 왕관 파편 B04 (`RD-17` §5·§8 `BeforeEnemyAreaDamage`·`EnemyAreaDamageAlivePlayer`): 적의 광역 피해가 살아 있는 플레이어에게 실제로 들어가기 직전에만 판정한다.
        /// 아군의 광역(스킬·함정·몬스터 능력), 플레이어가 대상이 아니거나 무적·대상 지정 불가라 피해가 무효인 광역은 기회도 발동도 아니다.
        /// </summary>
        internal static void BeforeEnemyAreaDamage(BattleContext ctx, RuntimeUnit source, RuntimeUnit target)
        {
            if (source == null || source.Team != TeamType.Enemy || !(target is RuntimePlayer player) || player != ctx?.Player) return;
            var state = Active(ctx);
            if (state == null || state.B04Used || !Owns(ctx, RelicIds.BossCrownShard)) return;
            if (player.CurrentHP <= 0 || player.DeathConfirmed || !player.IsTargetable || player.Flags.Invincible) return;
            int before = player.Shield;
            if (before < StatusContainer.MaxShield) NoteOpportunity(ctx, RelicIds.BossCrownShard);
            state.ApplyingBonus = true;
            try
            {
                ctx.RunWithOrigin(new StatusOrigin { Source = BattleEventSource.System }, Measured(RelicIds.BossCrownShard),
                    () => player.Statuses.Apply(StatusType.Shield, 4, ctx));
            }
            finally
            {
                state.ApplyingBonus = false;
            }
            if (player.Shield - before >= 1) { state.B04Used = true; ctx.MeasurementObserver?.OnRelicTriggered(RelicIds.BossCrownShard, ctx.Turn); }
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
            NoteOpportunity(ctx, RelicIds.BossAntidoteMoss);
            int before = chosen.Statuses.Stacks(StatusType.Poison);
            if (before <= 1) chosen.Statuses.Remove(StatusType.Poison);
            else
            {
                chosen.Statuses.Remove(StatusType.Poison);
                chosen.Statuses.Apply(StatusType.Poison, before - 1, ctx);
            }
            if (chosen.Statuses.Stacks(StatusType.Poison) == before - 1) { state.B02Used = true; ctx.MeasurementObserver?.OnRelicTriggered(RelicIds.BossAntidoteMoss, ctx.Turn); }
        }

        internal static void OnDamageDeath(BattleContext ctx, RuntimeUnit unit, DeathKind kind)
        {
            OnAllyDeathOrSacrifice(ctx, unit, kind);
            var state = Active(ctx);
            if (state == null || state.N07Used || !Owns(ctx, RelicIds.NormalAshPouch)) return;
            if (kind != DeathKind.Damage || !(unit is RuntimeMonster) || unit.Team != TeamType.Player) return;
            if (ctx.Player?.Deck == null) return;
            if (ctx.Player.Deck.Hand.Count >= RuntimeDeck.HandLimit) return;
            if (ctx.Player.Deck.CanDrawToHand) NoteOpportunity(ctx, RelicIds.NormalAshPouch);
            int before = ctx.Player.Deck.Hand.Count;
            var drawn = ctx.Player.Deck.Draw(1);
            if (drawn.Count > 0 && ctx.Player.Deck.Hand.Count > before) { state.N07Used = true; ctx.MeasurementObserver?.OnRelicTriggered(RelicIds.NormalAshPouch, ctx.Turn); }
        }

        // ---------- 시작 유물 4종 (RD17-S01~S04, D-113~D-117) ----------

        // 실제 효과가 확정됐을 때만 발동을 기록한다. 회복·방어막·드로우 자체는 기존 사건이 기록한다.
        private static void RecordStarter(BattleContext ctx, string id, int amount)
        {
            if (!ctx.Events.HasActiveJu) return;
            var cause = ctx.Events.CurrentCauseSequence;
            ctx.Events.RecordEvent(cause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary,
                BattleEventKind.ActionExecuted, BattleEventSource.Trigger, cause, deltaValue: amount, detailCode: id);
        }

        /// <summary>NEC 망자의 왕관(RD17-S01): 아군 몬스터(토큰 포함) 피해 사망 또는 희생 시 다음 유료 몬스터 소환 비용 -1 예약 (전투당 1회).</summary>
        internal static void OnAllyDeathOrSacrifice(BattleContext ctx, RuntimeUnit unit, DeathKind kind)
        {
            var state = Active(ctx);
            if (state == null || state.S01Used || state.S01DiscountReserved || !Owns(ctx, RelicIds.StarterCrown)) return;
            if (kind != DeathKind.Damage && kind != DeathKind.Sacrifice) return;
            if (!(unit is RuntimeMonster) || unit.Team != TeamType.Player) return;
            state.S01DiscountReserved = true;
            NoteOpportunity(ctx, RelicIds.StarterCrown); // 예약이 기회다. 발동은 유료 소환이 성공할 때다.
        }

        /// <summary>NEC 망자의 왕관 할인 예약이 지금 이 카드에 적용되는지 (조회 전용, 비용 1 이상 몬스터 카드).</summary>
        internal static bool AppliesCrownDiscount(BattleContext ctx, RuntimeCard card)
        {
            var state = Active(ctx);
            if (state == null || !state.S01DiscountReserved || state.S01Used || !Owns(ctx, RelicIds.StarterCrown) || card == null)
                return false;
            var def = ctx.Cards?.Get(card.CardId);
            if (def == null || def.Type != CardType.Monster) return false;
            int baseCost = System.Math.Max(0, card.Cost - card.CombatCostDiscount);
            return baseCost >= 1;
        }

        /// <summary>NEC 망자의 왕관 할인 소비: 공식 설계 우선(D-117) — 소환 배치 성공 시에만 소비한다.</summary>
        internal static void ConsumeStarterCrownDiscount(BattleContext ctx)
        {
            var state = Active(ctx);
            if (state == null || !state.S01DiscountReserved || state.S01Used) return;
            state.S01DiscountReserved = false;
            state.S01Used = true;
            ctx.MeasurementObserver?.OnRelicTriggered(RelicIds.StarterCrown, ctx.Turn);
            RecordStarter(ctx, RelicIds.StarterCrown, -1);
        }

        /// <summary>ELE 원소의 핵(RD17-S02): 원소 변환 성공 시 다음 플레이어 턴 Crystal +1 예약 (전투당 1회).</summary>
        internal static void OnElementTransformed(BattleContext ctx) => TryTriggerStarterCore(ctx);

        /// <summary>ELE 원소의 핵(RD17-S02): 전장·손패 융합 성공 시 다음 플레이어 턴 Crystal +1 예약 (전투당 1회).</summary>
        internal static void OnAllyFused(BattleContext ctx) => TryTriggerStarterCore(ctx);

        private static void TryTriggerStarterCore(BattleContext ctx)
        {
            var state = Active(ctx);
            if (state == null || state.S02Used || !Owns(ctx, RelicIds.StarterCore) || ctx.Player == null || ctx.Player.IsDead)
                return;
            NoteOpportunity(ctx, RelicIds.StarterCore);
            ctx.Player.NextTurnCrystal += 1;
            state.S02Used = true;
            ctx.MeasurementObserver?.OnRelicTriggered(RelicIds.StarterCore, ctx.Turn);
            RecordStarter(ctx, RelicIds.StarterCore, 1);
        }

        /// <summary>
        /// BEA 사냥꾼의 증표(RD17-S03): 적격 직접 공격 또는 승인 직접 피해 함정 6종의 실제 HP 피해 후
        /// 정수 조건(3 * postHP &lt;= maxHP) 또는 처치 시 카드 1장 드로우 + 뽑힌 개체 비용 -1 (전투당 1회).
        /// 마지막 적 처치로 승리가 확정되면 드로우하지 않으며, 드로우 실패 시 발동 한도를 보존한다.
        /// </summary>
        internal static void OnEnemyActualHpDamage(BattleContext ctx, RuntimeEnemy enemy, int actualHpLoss, int postHp, int maxHp, bool killed)
        {
            var state = Active(ctx);
            if (state == null || state.S03Used || !Owns(ctx, RelicIds.StarterToken)) return;
            if (enemy == null || actualHpLoss <= 0 || maxHp <= 0) return;
            if (!killed && (long)postHp * 3L > (long)maxHp) return;
            if (ctx.IsBattleEnded || ctx.Player == null || ctx.Player.IsDead || ctx.Player.Deck == null) return;
            if (IsVictoryAlreadyConfirmed(ctx)) return;
            if (ctx.Player.Deck.Hand.Count >= RuntimeDeck.HandLimit) return;

            if (ctx.Player.Deck.CanDrawToHand) NoteOpportunity(ctx, RelicIds.StarterToken);
            int before = ctx.Player.Deck.Hand.Count;
            var drawn = ctx.Player.Deck.Draw(1);
            if (drawn.Count > 0 && ctx.Player.Deck.Hand.Count > before)
            {
                drawn[0].CombatCostDiscount += 1;
                state.S03Used = true;
                ctx.MeasurementObserver?.OnRelicTriggered(RelicIds.StarterToken, ctx.Turn);
                RecordStarter(ctx, RelicIds.StarterToken, drawn[0].Cost > 0 ? -1 : 0);
            }
        }

        private static bool IsVictoryAlreadyConfirmed(BattleContext ctx)
        {
            bool bossDead = ctx.Enemies.Any(e => e != null && e.IsBoss && (e.IsDead || e.DeathConfirmed))
                || ctx.Graveyard.Any(u => u is RuntimeEnemy ge && ge.IsBoss);
            if (bossDead) return true;
            bool anyLivingEnemy = ctx.Enemies.Any(e => e != null && !e.IsDead && !e.DeathConfirmed);
            return !anyLivingEnemy && !ctx.HasPendingEnemies && ctx.Field.ReservedEnemySlotCount == 0;
        }

        /// <summary>HOL 구원의 성서(RD17-S04): 원래 아군 회복 성공 대상을 기록한다. 실제 처리는 전체 회복·부활 완료 후 <see cref="FlushAllyHeals"/>가 수행한다 (D-117).</summary>
        internal static void NoteAllyHeal(BattleContext ctx, RuntimeMonster ally)
        {
            var state = Active(ctx);
            if (state == null || state.S04Used || state.ApplyingS04 || !Owns(ctx, RelicIds.StarterScripture)) return;
            if (ally == null || ally.Team != TeamType.Player || ally.IsDead || ally.DeathConfirmed) return;
            if (!state.PendingS04Originals.Contains(ally)) state.PendingS04Originals.Add(ally);
        }

        /// <summary>HOL 구원의 성서(RD17-S04): 원래 아군 부활 성공 대상을 기록한다.</summary>
        internal static void NoteAllyRevive(BattleContext ctx, RuntimeMonster ally)
        {
            var state = Active(ctx);
            if (state == null || state.S04Used || state.ApplyingS04 || !Owns(ctx, RelicIds.StarterScripture)) return;
            if (ally == null || ally.Team != TeamType.Player || ally.IsDead || ally.DeathConfirmed) return;
            if (!state.PendingS04Originals.Contains(ally)) state.PendingS04Originals.Add(ally);
        }

        /// <summary>
        /// HOL 구원의 성서(RD17-S04) 일괄 처리 (PD-REV-02 가 A·나 B, D-115·D-117):
        /// 원래 회복·부활 전체 완료 후 결손 최대 적격 아군(동률은 전장 개체 ID 발급 순)에게 추가 회복 4 + 초과분 Shield(상한 99).
        /// 적격 생존 아군이 모두 만피이면 원래 회복·부활 대상 중 먼저 등장한 적격 아군에게 Shield 4.
        /// 회복 불가(CannotHeal) 아군은 회복·Shield 대상에서 제외하며, 적격 대상이 없으면 미발동·한도 보존.
        /// </summary>
        internal static void FlushAllyHeals(BattleContext ctx)
        {
            var state = Active(ctx);
            if (state == null || state.ApplyingS04 || state.PendingS04Originals.Count == 0) return;
            var originals = state.PendingS04Originals.ToArray();
            state.PendingS04Originals.Clear();
            if (state.S04Used || !Owns(ctx, RelicIds.StarterScripture) || ctx.IsBattleEnded) return;

            RuntimeMonster chosen = null;
            int bestDeficit = 0;
            int bestOrder = int.MaxValue;
            foreach (var ally in ctx.Allies)
            {
                if (!IsEligibleS04Target(ctx, ally)) continue;
                int deficit = System.Math.Max(0, ally.MaxHP.FinalValue - ally.CurrentHP);
                if (deficit <= 0) continue;
                int order = ally.EntityId.HasValue ? ally.EntityId.Value.Sequence : int.MaxValue;
                if (chosen == null || deficit > bestDeficit || (deficit == bestDeficit && order < bestOrder))
                {
                    chosen = ally;
                    bestDeficit = deficit;
                    bestOrder = order;
                }
            }

            if (chosen == null)
            {
                // 적격 생존 아군이 모두 만피인 경우: 원래 회복·부활 대상 중 먼저 등장한 적격 아군에게 Shield 4
                foreach (var orig in originals)
                {
                    if (!IsEligibleS04Target(ctx, orig)) continue;
                    int order = orig.EntityId.HasValue ? orig.EntityId.Value.Sequence : int.MaxValue;
                    if (chosen == null || order < bestOrder)
                    {
                        chosen = orig;
                        bestOrder = order;
                    }
                }
            }

            if (chosen == null) return;

            const int scriptureAmount = 4;
            int actualHealed = 0;
            int shieldGained = 0;
            // 고른 대상에게 실제로 들어갈 자리가 있을 때만 기회다. 고르지 않은 아군의 여유는 보지 않는다.
            if (chosen.CurrentHP < chosen.MaxHP.FinalValue || chosen.Shield < StatusContainer.MaxShield)
                NoteOpportunity(ctx, RelicIds.StarterScripture);
            state.ApplyingS04 = true;
            try
            {
                int healNeed = System.Math.Max(0, chosen.MaxHP.FinalValue - chosen.CurrentHP);
                int healRequest = System.Math.Min(scriptureAmount, healNeed);
                if (healRequest > 0)
                {
                    var previousMeasured = ctx.CurrentMeasurementSource;
                    ctx.CurrentMeasurementSource = Measured(RelicIds.StarterScripture);
                    try { actualHealed = ctx.Heal(chosen, healRequest, "Relic:" + RelicIds.StarterScripture); }
                    finally { ctx.CurrentMeasurementSource = previousMeasured; }
                }
                int overflow = scriptureAmount - actualHealed;
                if (overflow > 0 && !chosen.IsDead && !chosen.DeathConfirmed && !chosen.Flags.CannotHeal)
                {
                    int shieldBefore = chosen.Shield;
                    bool prevBonus = state.ApplyingBonus;
                    state.ApplyingBonus = true;
                    try
                    {
                        ctx.RunWithOrigin(new StatusOrigin { Source = BattleEventSource.System }, Measured(RelicIds.StarterScripture),
                            () => chosen.Statuses.Apply(StatusType.Shield, overflow, ctx));
                    }
                    finally
                    {
                        state.ApplyingBonus = prevBonus;
                    }
                    shieldGained = chosen.Shield - shieldBefore;
                }
            }
            finally
            {
                state.ApplyingS04 = false;
            }
            if (actualHealed + shieldGained >= 1)
            {
                state.S04Used = true;
                ctx.MeasurementObserver?.OnRelicTriggered(RelicIds.StarterScripture, ctx.Turn);
                RecordStarter(ctx, RelicIds.StarterScripture, actualHealed + shieldGained);
            }
        }

        private static bool IsEligibleS04Target(BattleContext ctx, RuntimeMonster ally) =>
            ally != null && ally.Team == TeamType.Player && !ally.IsDead && !ally.DeathConfirmed
            && !ally.Flags.CannotHeal && ctx.Field.PositionOf(ally).HasValue;

        internal static void ClearBattleReservations(BattleContext ctx)
        {
            var state = ctx?.OfficialRelics;
            if (state == null) return;
            state.S01DiscountReserved = false;
            state.PendingS04Originals.Clear();
        }

        internal static void OnCardEnteredDiscard(BattleContext ctx, RuntimeCard card)
        {
            var state = Active(ctx);
            if (state == null || state.B03Used || !Owns(ctx, RelicIds.BossSealPouch)) return;
            if (card == null || card.CardId != "CUR_001" || !card.BattleCardId.HasValue || card.IsFromRunDeck) return;
            if (ctx.Player?.Deck == null || card.Zone != CardZone.DiscardPile) return;
            NoteOpportunity(ctx, RelicIds.BossSealPouch);
            ctx.Player.Deck.ExhaustFromDiscard(card);
            if (card.Zone == CardZone.ExhaustPile) { state.B03Used = true; ctx.MeasurementObserver?.OnRelicTriggered(RelicIds.BossSealPouch, ctx.Turn); }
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
            NoteOpportunity(ctx, RelicIds.NormalDrySpring);
            ctx.Player.CurrentCrystal += 1;
            state.N02Used = true;
            ctx.MeasurementObserver?.OnRelicTriggered(RelicIds.NormalDrySpring, ctx.Turn);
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
            if (ctx.Player.Deck.CanDrawToHand) NoteOpportunity(ctx, RelicIds.NormalOldMap);
            int before = ctx.Player.Deck.Hand.Count;
            var drawn = ctx.Player.Deck.Draw(1);
            if (drawn.Count > 0 && ctx.Player.Deck.Hand.Count > before) { state.N03Used = true; ctx.MeasurementObserver?.OnRelicTriggered(RelicIds.NormalOldMap, ctx.Turn); }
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
