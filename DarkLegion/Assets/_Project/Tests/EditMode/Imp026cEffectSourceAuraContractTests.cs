using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-026C 고유 능력·오라·효과 출처 (`RD-10` §2 "고유 지속 능력·오라", §3 S01·S03, §13 PM-02·U10-3,
    /// `RD-09` r2 §7·R3-D·E04, `RD-05` RD05-X07·X11; 역사 테스트 T10-08·09·10·28).
    /// 지속 효과는 원천 개체 ID와 능력/단계 키(원천 정의)로 식별한다. 오라는 조회 시점에 살아 있는 원천의 현재 정의로 계산하고,
    /// 구독은 원천 제거·진화 전이 때 그 원천·단계 몫만 해제한다. 재평가는 일회성 발동을 다시 실행하지 않는다.
    /// 구독 기반 공식 콘텐츠가 아직 없으므로 공개 <see cref="TriggerBus.Register"/>로 테스트 전용 구독을 쓴다.
    /// </summary>
    [Category("IMP-026C")]
    public class Imp026cEffectSourceAuraContractTests
    {
        private const string Plain = "NEC_MON_001";     // 고유 능력 없음 (최대 HP 10)
        private const string Golem = "NEU_MON_007";     // Front에서 아군 피해 감소 오라
        private const string Quick = "BEA_T26_QUICK";   // 1라운드 → Beast (테스트 전용)
        private const string Beast = "BEA_T26_BEAST";
        private const string MatA = "ELE_T26_MAT_A";
        private const string MatB = "ELE_T26_MAT_B";
        private const string Result = "ELE_T26_RESULT";
        private const string FuseCard = "ELE_T26_FUSE";

        private BattleContext _ctx;
        private RecordingSink _sink;
        private RuntimeEnemy _enemy;

        [SetUp]
        public void SetUp()
        {
            _ctx = new BattleContext(61);
            _ctx.Cards = StageOneCards.Create();
            _ctx.Cards.Add(StageOneBattleSim.Loaded().Cards.Get("HOL_SKL_004"));
            _ctx.Cards.Add(new CardDefinition { Id = Quick, Class = "BEA", Type = CardType.Monster, Cost = 1, Hp = 10, Atk = 2 });
            _ctx.Cards.Add(new CardDefinition { Id = Beast, Class = "BEA", Type = CardType.Monster, Cost = 1, Hp = 20, Atk = 5, Def = 1 });
            _ctx.Cards.Add(new CardDefinition { Id = MatA, Class = "ELE", Type = CardType.Monster, Cost = 1, Hp = 6, Atk = 2 });
            _ctx.Cards.Add(new CardDefinition { Id = MatB, Class = "ELE", Type = CardType.Monster, Cost = 1, Hp = 7, Atk = 3 });
            _ctx.Cards.Add(new CardDefinition { Id = Result, Class = "ELE", Type = CardType.Monster, Cost = 2, Hp = 14, Atk = 5 });
            _ctx.Cards.Add(new CardDefinition { Id = FuseCard, Class = "ELE", Type = CardType.Skill, Cost = 1, FusionRecipeIds = new List<string> { "FUS_T26" } });
            var fusion = new FusionCatalog();
            fusion.AddFixed("FUS_T26", MatA, MatB, Result);
            _ctx.Fusion = fusion;
            var evolution = new EvolutionCatalog();
            evolution.AddStage(Quick, 1);
            evolution.AddPath(Quick, Beast, 1);
            _ctx.Evolution = evolution;
            _ctx.Player = new RuntimePlayer("P", 80, new RuntimeDeck(new RuntimeCard[0], _ctx.Random));
            _enemy = new RuntimeEnemy("E1", "ENE_TEST", 999, 0, 0, false);
            _ctx.Field.PlaceEnemy(_enemy, SlotPosition.Front, _ctx);
            _ctx.BeginTurn();
            _ctx.Player.ResetCrystalForTurn();
            _sink = new RecordingSink();
            _ctx.Events.Sink = _sink;
        }

        // ---------- 도우미 ----------

        private RuntimeCard InHand(string cardId)
        {
            var card = _ctx.Cards.Get(cardId).CreateCard(_ctx.Player.Deck.NextInstanceId(), false);
            Assert.IsTrue(_ctx.Player.Deck.AddToHand(card), cardId);
            return card;
        }

        private RuntimeMonster Ally(string cardId, SlotPosition pos)
        {
            var card = InHand(cardId);
            _ctx.Player.CurrentCrystal += card.Cost;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(card, null, pos), cardId);
            return (RuntimeMonster)_ctx.Field.At(TeamType.Player, pos);
        }

        private void Kill(RuntimeUnit unit) =>
            _ctx.ExecuteJudgment(new JudgmentInputRecord("Kill", unit.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction { Source = _ctx.Player, Target = unit, BaseDamage = 999, IgnoreDefense = true, IgnoreShield = true }),
                JudgmentInputKind.System);

        private void NextRound()
        {
            _ctx.ExecuteJudgment(new JudgmentInputRecord("RoundEnd"), c => c.EndRound(), JudgmentInputKind.System);
            _ctx.BeginTurn();
            _ctx.Player.ResetCrystalForTurn();
        }

        /// <summary>원천의 살아 있는 지속 구독: 아군 소환마다 원천 이름을 기록하는 효과를 Trigger 큐에 넣는다.</summary>
        private TriggerSubscription OnSummonWatch(RuntimeMonster source, List<string> log, string tag) =>
            _ctx.Triggers.Register(TriggerEventKind.AllySummoned, TriggerEffectClass.Other, source,
                (c, info) => new EffectAction(BattleActionType.Trigger, tag, x => log.Add(tag)));

        private TriggerSubscription OnOwnDeath(RuntimeMonster source, List<string> log, string tag) =>
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, source,
                (c, info) => new EffectAction(BattleActionType.Trigger, tag, x => log.Add(tag)));

        private JudgmentEventBatch Last => _sink.Batches[_sink.Batches.Count - 1];

        // ---------- T10-08 원천 제거와 독립 부여 상태 ----------

        [Test]
        public void T10_08_SameDefinitionTwoSources_RemovingOneReleasesOnlyItsShare_IndependentStateKept()
        {
            var a = Ally(Plain, SlotPosition.Front);
            var b = Ally(Plain, SlotPosition.Middle); // 같은 정의의 다른 원천 개체
            var target = Ally(Plain, SlotPosition.Back);
            var log = new List<string>();
            var subA = OnSummonWatch(a, log, "A");
            var subB = OnSummonWatch(b, log, "B");
            int before = _ctx.Triggers.ActiveSubscriptionCount;
            target.Statuses.Apply(StatusType.Weak, 2, _ctx); // 원천과 무관한 독립 부여 상태
            target.Shield = 4;
            target.Attack.AdditiveModifier += 2;
            int buffedAtk = target.Attack.FinalValue;

            Ally(Plain, SlotPosition.Extra1);
            CollectionAssert.AreEqual(new[] { "A", "B" }, log, "원천별로 1회씩, 등장 순서");

            Kill(a);
            Assert.IsFalse(subA.IsActive, "죽은 원천의 살아 있는 지속 구독은 해제한다 (S03)");
            Assert.IsTrue(subB.IsActive, "다른 원천 몫은 유지");
            Assert.AreEqual(before - 1, _ctx.Triggers.ActiveSubscriptionCount, "해당 원천 몫만 제거");
            Assert.AreEqual(2, target.Statuses.Stacks(StatusType.Weak));
            Assert.AreEqual(4, target.Shield);
            Assert.AreEqual(buffedAtk, target.Attack.FinalValue, "독립 강화 유지");

            log.Clear();
            Ally(Plain, SlotPosition.Front);
            CollectionAssert.AreEqual(new[] { "B" }, log, "제거된 원천은 더 발동하지 않는다");
        }

        [Test]
        public void T10_08_AuraFromSource_RemovedWithSource_TargetIndependentStateKept_QueriesUseNoRng()
        {
            var golem = Ally(Golem, SlotPosition.Front);
            var target = Ally(Plain, SlotPosition.Middle);
            target.Statuses.Apply(StatusType.Poison, 3, _ctx);
            target.Shield = 5;
            long rng = _ctx.Random.ConsumedCount;
            int reduction = MonsterEffects.DamageReductionFor(_ctx, target);
            Assert.Greater(reduction, 0, "Front 원천 오라 적용");
            Assert.AreEqual(reduction, MonsterEffects.DamageReductionFor(_ctx, target), "반복 조회 중복 없음");

            Kill(golem);
            Assert.AreEqual(0, MonsterEffects.DamageReductionFor(_ctx, target), "원천 사망 → 오라 몫 해제");
            Assert.AreEqual(3, target.Statuses.Stacks(StatusType.Poison), "원천과 무관한 독립 상태 유지");
            Assert.AreEqual(5, target.Shield);
            Assert.AreEqual(rng, _ctx.Random.ConsumedCount, "조회·재평가는 난수를 쓰지 않는다");
        }

        // ---------- T10-09 진화 시 기존 상태·Shield와 오라·구독 ----------

        [Test]
        public void T10_09_Evolution_OldStageSubscriptionsReleased_NewStageOnce_StatesKept()
        {
            var quick = Ally(Quick, SlotPosition.Front);
            var id = quick.EntityId;
            var log = new List<string>();
            var oldLiving = OnSummonWatch(quick, log, "old");
            var oldDeath = OnOwnDeath(quick, log, "oldDeath");
            var control = Ally(Plain, SlotPosition.Back); // 진화하지 않는 대조 개체
            CollectionAssert.AreEqual(new[] { "old" }, log, "진화 전에는 이전 단계 구독이 정상 발동");
            log.Clear();
            NextRound();
            foreach (var u in new RuntimeUnit[] { quick, control })
            {
                u.Statuses.Apply(StatusType.Weak, 3, _ctx);
                u.Shield = 6;
            }
            NextRound(); // 라운드 2 종료: 진화

            Assert.AreEqual(Beast, quick.DataId);
            Assert.AreEqual(id, quick.EntityId, "같은 개체");
            Assert.IsFalse(oldLiving.IsActive, "이전 단계의 살아 있는 구독 해제");
            Assert.IsFalse(oldDeath.IsActive, "이전 단계의 사망 구독도 해제");
            Assert.AreEqual(control.Statuses.Stacks(StatusType.Weak), quick.Statuses.Stacks(StatusType.Weak), "부여 상태·기간 유지");
            Assert.AreEqual(control.Shield, quick.Shield, "Shield 유지");

            var newLiving = OnSummonWatch(quick, log, "new"); // 새 단계 능력 등록
            Ally(Plain, SlotPosition.Middle);
            CollectionAssert.AreEqual(new[] { "new" }, log, "새 단계 1회, 이전 단계 0회");
            Assert.IsTrue(newLiving.IsActive);

            log.Clear();
            Kill(quick);
            CollectionAssert.DoesNotContain(log, "oldDeath", "진화로 제거된 이전 단계 사망 능력은 발동하지 않는다");
        }

        [Test]
        public void T10_09_SubscriptionKeyedToStage_StaleOldStageSubscriptionNeverFiresAfterTransition()
        {
            var quick = Ally(Quick, SlotPosition.Front);
            var log = new List<string>();
            var old = OnSummonWatch(quick, log, "old");
            NextRound();
            NextRound();
            Assert.AreEqual(Beast, quick.DataId);
            Assert.IsTrue(_ctx.Ids.TryGetEntity(quick.EntityId.Value, out var rec));
            Assert.AreEqual(new StaticContentId(StaticContentKind.AllyMonster, Beast), rec.DefinitionId);
            Assert.AreEqual(Quick, old.SourceDefinitionId, "구독은 등록 시점의 원천 정의(능력/단계 키)를 가진다");
            Ally(Plain, SlotPosition.Middle);
            Assert.IsEmpty(log);
        }

        // ---------- T10-10 사망·희생·융합 그리고 부활 ----------

        [Test]
        public void T10_10_DeathAndSacrifice_DeathAbilityFiresOnce_LivingShareReleased()
        {
            var dying = Ally(Plain, SlotPosition.Front);
            var victim = Ally(Plain, SlotPosition.Middle);
            var log = new List<string>();
            var living = OnSummonWatch(dying, log, "living");
            OnOwnDeath(dying, log, "death");
            var victimLiving = OnSummonWatch(victim, log, "victimLiving");
            OnOwnDeath(victim, log, "victimDeath");

            Kill(dying);
            CollectionAssert.AreEqual(new[] { "death" }, log, "정상 사망 효과는 차단하지 않는다");
            Assert.IsFalse(living.IsActive);

            log.Clear();
            var rite = InHand("NEC_ACT_001");
            _ctx.Player.CurrentCrystal = 5;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(rite, victim));
            Assert.AreEqual(1, Last.Events.Count(e => e.Kind == BattleEventKind.Sacrificed));
            CollectionAssert.AreEqual(new[] { "victimDeath" }, log, "희생은 사망 경로: 사망 효과 1회");
            Assert.IsFalse(victimLiving.IsActive, "희생된 원천의 지속 몫 해제");
        }

        [Test]
        public void T10_10_FusionMaterialsRemovedWithoutDeath_SharesReleased_ResultIsNewSourceWithoutInheritance()
        {
            var a = Ally(MatA, SlotPosition.Front);
            var b = Ally(MatB, SlotPosition.Middle);
            var log = new List<string>();
            var subA = OnSummonWatch(a, log, "matA");
            OnOwnDeath(a, log, "matADeath");
            a.Statuses.Apply(StatusType.Weak, 2, _ctx);
            a.Shield = 7;
            a.Attack.AdditiveModifier += 3;
            int before = _ctx.Triggers.ActiveSubscriptionCount;

            _ctx.Player.CurrentCrystal = 5;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay
            {
                Card = InHand(FuseCard),
                Fusion = new FusionRequest { Mode = FusionMode.Field, RecipeId = "FUS_T26", FieldMaterials = new[] { a, b } }
            }));

            var result = _ctx.Allies.Single(m => !m.IsDead && m.IsFusionResult);
            Assert.IsFalse(subA.IsActive, "비사망 제거된 재료의 지속 구독 해제");
            Assert.AreEqual(before - 2, _ctx.Triggers.ActiveSubscriptionCount, "비사망 제거된 원천의 구독은 사망 구독까지 모두 해제");
            CollectionAssert.DoesNotContain(log, "matADeath", "융합 재료 제거는 사망이 아니다");
            CollectionAssert.DoesNotContain(log, "matA", "퇴역 원천은 결과 등장에 반응하지 않는다 (IMP-025A)");
            Assert.AreNotEqual(a.EntityId, result.EntityId);
            Assert.AreEqual((0, 0, 5), (result.Statuses.Stacks(StatusType.Weak), result.Shield, result.Attack.FinalValue), "재료 상태·Shield·강화 미상속");
        }

        [Test]
        public void T10_10_Revive_NewEntityGetsCurrentAuraOnly_OldSubscriptionsNotReused_NoOnSummon()
        {
            var golem = Ally(Golem, SlotPosition.Front);
            var ally = Ally(Plain, SlotPosition.Middle);
            var log = new List<string>();
            var oldSub = OnSummonWatch(ally, log, "oldLife");
            ally.Statuses.Apply(StatusType.Poison, 4, _ctx);
            var card = ally.SourceCard;
            var oldId = ally.EntityId;
            Kill(ally);
            Assert.IsFalse(oldSub.IsActive);

            int summoned = 0;
            _ctx.Triggers.AllySummoned += (c, m) => summoned++;
            _ctx.Player.CurrentCrystal = 10;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay { Card = InHand("HOL_SKL_004"), ReviveTargets = new[] { card } }));
            var revived = _ctx.Allies.Single(m => !m.IsDead && ReferenceEquals(m.SourceCard, card));

            Assert.AreNotEqual(oldId, revived.EntityId, "부활은 새 개체");
            Assert.AreEqual(0, revived.Statuses.Stacks(StatusType.Poison), "옛 상태 0");
            Assert.AreEqual(MonsterEffects.DamageReductionFor(_ctx, golem), MonsterEffects.DamageReductionFor(_ctx, revived),
                "현재 합법 오라만 재평가해 적용");
            Assert.Greater(MonsterEffects.DamageReductionFor(_ctx, revived), 0);
            Assert.AreEqual(0, summoned, "부활은 소환 사건(OnSummon)을 내지 않는다");
            Assert.IsEmpty(log, "옛 생애의 구독은 새 개체에 재사용되지 않는다");
        }

        // ---------- T10-28 조건 충족→상실→재충족, 재평가와 일회성 ----------

        [Test]
        public void T10_28_ConditionMetLostMet_AuraReappliesPerSource_NoDuplicates_OneShotNotRerun()
        {
            var target = Ally(Plain, SlotPosition.Middle);
            int summons = 0;
            _ctx.Triggers.AllySummoned += (c, m) => summons++;
            Assert.AreEqual(0, MonsterEffects.DamageReductionFor(_ctx, target), "원천 없음");

            var first = Ally(Golem, SlotPosition.Front); // 충족
            int one = MonsterEffects.DamageReductionFor(_ctx, target);
            Assert.Greater(one, 0);
            Kill(first);                                  // 상실
            Assert.AreEqual(0, MonsterEffects.DamageReductionFor(_ctx, target));
            var second = Ally(Golem, SlotPosition.Front); // 다른 원천으로 재충족
            Assert.AreEqual(one, MonsterEffects.DamageReductionFor(_ctx, target), "원천·대상·효과별 중복 0");
            for (int i = 0; i < 3; i++) MonsterEffects.DamageReductionFor(_ctx, target);
            Assert.AreEqual(2, summons, "재평가는 일회성 소환 효과를 재실행하지 않는다; 실제 소환 2회만");

            var log = new List<string>();
            OnSummonWatch(second, log, "second");
            int batches = _sink.Batches.Count;
            for (int i = 0; i < 3; i++) MonsterEffects.DamageReductionFor(_ctx, target);
            Assert.AreEqual(batches, _sink.Batches.Count, "조회는 사건을 만들지 않는다");
            Assert.IsEmpty(log);
        }

        // ---------- 전투 종료·비상 정리, 결정성 ----------

        [Test]
        public void BattleEndAndEmergencyCleanup_NoResidualSubscriptions()
        {
            var a = Ally(Plain, SlotPosition.Front);
            OnSummonWatch(a, new List<string>(), "a");
            OnOwnDeath(a, new List<string>(), "d");
            Assert.Greater(_ctx.Triggers.ActiveSubscriptionCount, 0);
            // 공개 경로로 비상 중단을 일으킨다 (Trigger 깊이 한도 초과, EmergencyErrorContractTests와 같은 방식)
            _ctx.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "overflow", null) { TriggerDepth = BattleLimits.MaxTriggerDepth + 1 });
            Assert.IsTrue(_ctx.IsBattleEnded);
            _ctx.EndBattleCleanup();
            Assert.AreEqual(0, _ctx.Triggers.ActiveSubscriptionCount);
        }

        [Test]
        public void SameSeedSameInputs_SameEffectOrderAndEvents()
        {
            string Run()
            {
                SetUp();
                var a = Ally(Plain, SlotPosition.Front);
                var b = Ally(Quick, SlotPosition.Middle);
                var log = new List<string>();
                OnSummonWatch(b, log, "b");
                OnSummonWatch(a, log, "a");
                Ally(Plain, SlotPosition.Extra1);
                NextRound();
                NextRound();
                Kill(a);
                Ally(Plain, SlotPosition.Back);
                return string.Join(",", log) + "|" + _ctx.Random.ConsumedCount + "|" +
                       string.Join(",", _sink.Batches.SelectMany(x => x.Events).Select(e => e.Kind + ":" + e.Sequence));
            }
            var first = Run();
            Assert.AreEqual(first, Run());
            StringAssert.StartsWith("a,b|", first, "구독 발동 순서는 원천 등장 순서 (RD05-X07)");
        }

        private sealed class RecordingSink : IBattleEventSink
        {
            public readonly List<JudgmentEventBatch> Batches = new List<JudgmentEventBatch>();
            public void OnJudgmentSettled(JudgmentEventBatch batch) => Batches.Add(batch);
        }
    }
}
