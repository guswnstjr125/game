using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-013 피해·방어·반격·반사 계약 검증
    /// (`RP-06` F18~20·F101, `RD-05` §§6~7·9.4·10.4, `RD-06` P02~06·B04, `RD-14` 피해 기준).
    /// 역사 테스트 16건(T5-11·12·13·14·15·16·17·19·20·22·23·52·53, T6-21, T14-09, T21-11) 및 필수 회귀 포함.
    /// 기대값은 손으로 계산한다 (`32` §11.2).
    /// </summary>
    [Category("Stage1")]
    public class Imp013DamageCounterContractTests
    {
        private BattleContext _ctx;
        private int _nextId;

        [SetUp]
        public void SetUp()
        {
            _ctx = new BattleContext(1301) { DataVersion = "RD18-V1.0", Cards = StageOneCards.Create() };
            _ctx.Player = new RuntimePlayer("P", 80, new RuntimeDeck(new RuntimeCard[0], _ctx.Random));
            _ctx.EnemyKits = StageOneEnemies.Create();
        }

        private RuntimeMonster Ally(SlotPosition pos, int hp = 20, int atk = 4, int def = 0, string dataId = "NEC_MON_001")
        {
            var m = new RuntimeMonster("A" + (++_nextId), dataId, hp, atk, def, null, false);
            Assert.AreEqual(SummonResult.Placed, _ctx.Field.TrySummonAlly(m, pos, _ctx));
            _ctx.Queue.Process();
            return m;
        }

        private RuntimeEnemy Enemy(SlotPosition pos, int hp = 50, int atk = 3, int def = 0, string kitId = "ENE_TEST_IDLE")
        {
            var e = new RuntimeEnemy("E" + (++_nextId), kitId, hp, atk, def, false);
            Assert.IsTrue(_ctx.Field.PlaceEnemy(e, pos, _ctx));
            return e;
        }

        private RuntimeEnemy Boss(int hp = 60, int atk = 6, int def = 1, string kitId = "ENE_TEST_IDLE")
        {
            var b = new RuntimeEnemy("B" + (++_nextId), kitId, hp, atk, def, true);
            Assert.IsTrue(_ctx.Field.PlaceBoss(b, _ctx));
            return b;
        }

        // =====================================================================
        // 역사 테스트 16건 (승인 인수 범위)
        // =====================================================================

        [Test]
        public void T5_11_MutualLethalDamage_BothAppliedBeforeDeaths_TargetThenAttackerOrder()
        {
            // 아군(HP 4, ATK 5) → 적(HP 5, ATK 4): d1=5, d2=4 → 양쪽 HP 0 동시 치명.
            // B1(DirectAttack) → B2(Counter)가 사망(C1 대상 → C2 공격자)보다 앞서고, 둘 다 A를 원인·근원으로 연결.
            var ally = Ally(SlotPosition.Front, hp: 4, atk: 5, def: 0);
            var enemy = Enemy(SlotPosition.Front, hp: 5, atk: 4, def: 0);
            _ctx.StartPlayerTurn();

            var result = _ctx.TryAttack(ally, enemy);
            Assert.IsTrue(result.Accepted);
            Assert.AreEqual(0, enemy.CurrentHP);
            Assert.AreEqual(0, ally.CurrentHP);
            Assert.IsTrue(enemy.IsDead);
            Assert.IsTrue(ally.IsDead);

            var evs = result.Events.Events;
            var attackA = evs.Single(x => x.Kind == BattleEventKind.ActionExecuted && x.Source == BattleEventSource.DirectAttack);
            var b1 = evs.Single(x => x.Kind == BattleEventKind.DamageApplied && x.Source == BattleEventSource.DirectAttack);
            var b2 = evs.Single(x => x.Kind == BattleEventKind.DamageApplied && x.Source == BattleEventSource.Counter);
            var deaths = evs.Where(x => x.Kind == BattleEventKind.UnitDied).ToList();

            Assert.AreEqual(attackA.Sequence, b1.CauseSequence);
            Assert.AreEqual(attackA.Sequence, b1.RootSequence);
            Assert.AreEqual(attackA.Sequence, b2.CauseSequence);
            Assert.AreEqual(attackA.Sequence, b2.RootSequence);
            Assert.Less(b1.Sequence, b2.Sequence, "B1 먼저, B2 나중");

            Assert.AreEqual(2, deaths.Count);
            Assert.AreEqual(enemy.EntityId, deaths[0].TargetEntityId, "C1 대상 사망 먼저");
            Assert.AreEqual(ally.EntityId, deaths[1].TargetEntityId, "C2 공격자 사망 나중");
            Assert.Less(b2.Sequence, deaths[0].Sequence, "B1·B2 모두 사망보다 앞선다");
            Assert.AreEqual(b1.Sequence, deaths[0].CauseSequence);
            Assert.AreEqual(b2.Sequence, deaths[1].CauseSequence);
        }

        [Test]
        public void T5_12_LethalB1_StillAppliesPreCalculatedCounterB2()
        {
            // 적 HP 3, ATK 6. 아군 HP 20, ATK 10, DEF 1 → d1=10(치명), d2=6-1=5 사전 확정.
            // B1로 적이 HP -7 사망해도 이미 확정된 B2=5가 아군에게 그대로 적용된다.
            var ally = Ally(SlotPosition.Front, hp: 20, atk: 10, def: 1);
            var enemy = Enemy(SlotPosition.Front, hp: 3, atk: 6, def: 0);
            _ctx.StartPlayerTurn();

            var result = _ctx.TryAttack(ally, enemy);
            Assert.IsTrue(result.Accepted);
            Assert.IsTrue(enemy.IsDead);
            Assert.AreEqual(-7, enemy.CurrentHP);
            Assert.AreEqual(15, ally.CurrentHP, "치명 B1 뒤에도 사전 계산된 B2(5) 적용");
            Assert.IsFalse(ally.IsDead);
            Assert.AreEqual(1, result.Events.Events.Count(x => x.Kind == BattleEventKind.DamageApplied && x.Source == BattleEventSource.Counter));
        }

        [Test]
        public void T5_13_CounterDamage_DoesNotTriggerCounterRecursion()
        {
            var ally = Ally(SlotPosition.Front, hp: 20, atk: 4, def: 0);
            var enemy = Enemy(SlotPosition.Front, hp: 20, atk: 3, def: 0);
            _ctx.StartPlayerTurn();

            var result = _ctx.TryAttack(ally, enemy);
            Assert.IsTrue(result.Accepted);
            Assert.AreEqual(16, enemy.CurrentHP, "직접 피해 4 1회만");
            Assert.AreEqual(17, ally.CurrentHP, "반격 피해 3 1회만");
            Assert.AreEqual(1, result.Events.Events.Count(x => x.Kind == BattleEventKind.DamageApplied && x.Source == BattleEventSource.DirectAttack));
            Assert.AreEqual(1, result.Events.Events.Count(x => x.Kind == BattleEventKind.DamageApplied && x.Source == BattleEventSource.Counter));
        }

        [Test]
        public void T5_14_Skill_AoE_StatusTick_DeathEffect_Reflect_CauseZeroCounter()
        {
            var ally = Ally(SlotPosition.Front, hp: 30, atk: 5, def: 0);
            var enemy = Enemy(SlotPosition.Front, hp: 30, atk: 6, def: 0, kitId: "ENE_TEST_AOE4");
            _ctx.StartPlayerTurn();

            // 1) 스킬(카드 피해): 반격 0
            var skillBatch = _ctx.ExecuteJudgment(new JudgmentInputRecord("SkillDamage"), c =>
            {
                c.Queue.EnqueueMain(new DamageAction
                {
                    Source = c.Player, Target = enemy, BaseDamage = 4, EventSource = BattleEventSource.Skill
                });
            }, JudgmentInputKind.Player);
            Assert.AreEqual(26, enemy.CurrentHP);
            Assert.AreEqual(80, _ctx.Player.CurrentHP);
            Assert.AreEqual(0, skillBatch.Events.Count(x => x.Source == BattleEventSource.Counter));

            // 2) 광역(AoE): 반격 0
            var aoeBatch = _ctx.ExecuteJudgment(new JudgmentInputRecord("EnemyAoE"), c =>
            {
                EnemyAi.Execute(c, enemy, new EnemyActionDef { ActionType = "AoE", Value = 4 });
            });
            Assert.AreEqual(26, ally.CurrentHP, "광역 4 피해");
            Assert.AreEqual(26, enemy.CurrentHP, "광역에 아군 반격 없음");
            Assert.AreEqual(0, aoeBatch.Events.Count(x => x.Source == BattleEventSource.Counter));
            Assert.IsTrue(aoeBatch.Events.Any(x => x.Kind == BattleEventKind.DamageApplied && x.Source == BattleEventSource.Area));

            // 3) 지속 피해 틱: 반격 0
            var tickBatch = _ctx.ExecuteJudgment(new JudgmentInputRecord("DotTick"), c =>
            {
                c.Queue.EnqueueMain(new DamageAction
                {
                    Source = ally, Target = enemy, BaseDamage = 2, IsStatusTick = true, DotType = StatusType.Burn
                });
            });
            Assert.AreEqual(24, enemy.CurrentHP);
            Assert.AreEqual(26, ally.CurrentHP);
            Assert.AreEqual(0, tickBatch.Events.Count(x => x.Source == BattleEventSource.Counter));
            Assert.IsTrue(tickBatch.Events.Any(x => x.Kind == BattleEventKind.DamageApplied && x.Source == BattleEventSource.StatusTick));

            // 4) 반사 피해: 반격 0
            var reflectBatch = _ctx.ExecuteJudgment(new JudgmentInputRecord("Reflect"), c =>
            {
                c.Queue.EnqueueMain(new DamageAction
                {
                    Source = enemy, Target = ally, BaseDamage = 3, IsReflect = true, EventSource = BattleEventSource.Reflect
                });
            });
            Assert.AreEqual(23, ally.CurrentHP);
            Assert.AreEqual(24, enemy.CurrentHP, "반사 피해에 반격 없음");
            Assert.AreEqual(0, reflectBatch.Events.Count(x => x.Source == BattleEventSource.Counter));
            Assert.IsTrue(reflectBatch.Events.Any(x => x.Kind == BattleEventKind.DamageApplied && x.Source == BattleEventSource.Reflect));

            // 5) 사망 효과 파생 피해: 반격 0
            var deathBatch = _ctx.ExecuteJudgment(new JudgmentInputRecord("DeathEffect"), c =>
            {
                c.Queue.EnqueueTrigger(new DamageAction
                {
                    Source = ally, Target = enemy, BaseDamage = 2, EventSource = BattleEventSource.Trigger
                });
            });
            Assert.AreEqual(22, enemy.CurrentHP);
            Assert.AreEqual(23, ally.CurrentHP, "사망/트리거 효과 피해에 반격 없음");
            Assert.AreEqual(0, deathBatch.Events.Count(x => x.Source == BattleEventSource.Counter));
        }

        [Test]
        public void T5_15_EnemyDirectAttackOnPlayerBody_NoCounterEvent()
        {
            var enemy = Enemy(SlotPosition.Front, hp: 30, atk: 8, def: 0, kitId: "ENE_TEST_HIT8");
            var sink = new RecordingBattleEventSink();
            _ctx.EventSink = sink;
            _ctx.StartPlayerTurn();

            Assert.AreEqual(BattleOutcome.None, _ctx.EndPlayerTurn());
            Assert.AreEqual(72, _ctx.Player.CurrentHP, "플레이어 DEF 0 → 80-8=72");
            Assert.AreEqual(30, enemy.CurrentHP, "플레이어 본체는 반격하지 않는다");
            var enemyAction = sink.SnapshotBatches().Single(b => b.Input.ActionKind == "EnemyAction");
            Assert.AreEqual(0, enemyAction.Events.Count(x => x.Source == BattleEventSource.Counter));
            Assert.AreEqual(1, enemyAction.Events.Count(x => x.Kind == BattleEventKind.DamageApplied && x.Source == BattleEventSource.DirectAttack));
        }

        [Test]
        public void T5_16_AllyDirectAttackOnIndependentBossBody_BossCountersWithOfficialAtk()
        {
            var ally = Ally(SlotPosition.Front, hp: 30, atk: 5, def: 2);
            var boss = Boss(hp: 60, atk: 9, def: 1);
            _ctx.StartPlayerTurn();

            var result = _ctx.TryAttack(ally, boss);
            Assert.IsTrue(result.Accepted);
            // d1 = 5 - 1 = 4 → boss 60->56; d2 = 9 - 2 = 7 → ally 30->23
            Assert.AreEqual(56, boss.CurrentHP);
            Assert.AreEqual(23, ally.CurrentHP, "보스 본체 공식 ATK 9 − DEF 2 = 7 반격");
            var b2 = result.Events.Events.Single(x => x.Kind == BattleEventKind.DamageApplied && x.Source == BattleEventSource.Counter);
            Assert.AreEqual(boss.EntityId, b2.ActorEntityId);
            Assert.AreEqual(ally.EntityId, b2.TargetEntityId);
            Assert.AreEqual(-7, b2.DeltaValue);
        }

        [Test]
        public void T5_17_CounterFormula_AppliesDefShieldWeakVulnerable_AndZeroWhenAtkZero()
        {
            // 적 ATK 5 + Weak(×0.75=3.75) − 아군 DEF 2 = 1.75 × Vulnerable(1.25) = 2.1875 → floor = 2.
            // 아군 Shield 1 흡수 → HP 손실 1.
            var ally = Ally(SlotPosition.Front, hp: 20, atk: 4, def: 2);
            var enemy = Enemy(SlotPosition.Front, hp: 30, atk: 5, def: 0);
            _ctx.StartPlayerTurn();
            enemy.Statuses.Apply(StatusType.Weak, 1, _ctx);
            ally.Statuses.Apply(StatusType.Vulnerable, 1, _ctx);
            ally.Statuses.Apply(StatusType.Shield, 1, _ctx);

            var result = _ctx.TryAttack(ally, enemy);
            Assert.IsTrue(result.Accepted);
            Assert.AreEqual(0, ally.Shield, "Shield 1 흡수");
            Assert.AreEqual(19, ally.CurrentHP, "반격 2 − Shield 1 = HP 1 감소");

            // 반격자 ATK 0이면 0 (최소 1 미적용)
            Assert.AreEqual(0, DamageCalculator.CounterDamage(new DamageRequest
            {
                BaseDamage = 0, TargetDef = 0, TargetVulnerable = true
            }));
        }

        [Test]
        public void T5_19_SummonTurnAndActionBlockedAlly_StillCounters_WithoutConsumingAttackCount()
        {
            var enemy = Enemy(SlotPosition.Front, hp: 30, atk: 8, def: 1, kitId: "ENE_TEST_HIT8");
            _ctx.StartPlayerTurn(); // r=1
            // 소환 턴(SpawnRound == 1) + Stun 행동 차단 아군(ATK 6)
            var ally = Ally(SlotPosition.Front, hp: 20, atk: 6, def: 0);
            Assert.AreEqual(1, ally.SpawnRound);
            Assert.IsFalse(ally.CanBasicAttack(_ctx.Turn));
            ally.Statuses.Apply(StatusType.Stun, 1, _ctx);
            Assert.IsFalse(ally.Statuses.CanDirectAttack);
            // IMP-016B / RD06-M01·M02: 예고 뒤 소환한 아군은 도발일 때만 예고 대상을 바꾼다 (이전에는 매번 앞줄 아군을 쳤다).
            ally.Statuses.Apply(StatusType.Taunt, 1, _ctx);

            Assert.AreEqual(BattleOutcome.None, _ctx.EndPlayerTurn());
            // 적 공격 8 → 아군 HP 12; 아군 반격 6 − DEF 1 = 5 → 적 HP 25. 공격 횟수 소비 0.
            Assert.AreEqual(12, ally.CurrentHP);
            Assert.AreEqual(25, enemy.CurrentHP, "소환 턴·Stun 아군도 직접 공격에 반격");
            Assert.AreEqual(0, ally.AttacksConsumedThisTurn, "반격은 공격 횟수를 소비하지 않는다");
            Assert.AreEqual(1, ally.RemainingAttacks);
        }

        [Test]
        public void T5_20_DamageDefVulnerableFloorAndMinimum1_NoPositionDefBonus()
        {
            // 피해 = DEF → 최소 1; DEF+1 → 1; Weak+Vulnerable 내림 floor((5×0.75−2)×1.25)=2
            Assert.AreEqual(1, DamageCalculator.AttackDamage(new DamageRequest { BaseDamage = 4, TargetDef = 4 }));
            Assert.AreEqual(1, DamageCalculator.AttackDamage(new DamageRequest { BaseDamage = 5, TargetDef = 4 }));
            Assert.AreEqual(1, DamageCalculator.AttackDamage(new DamageRequest { BaseDamage = 2, TargetDef = 10 }));
            Assert.AreEqual(2, DamageCalculator.AttackDamage(new DamageRequest { BaseDamage = 5, TargetDef = 2, AttackerWeak = true, TargetVulnerable = true }));
            Assert.AreEqual(0, DamageCalculator.FrontDefBonus);
            Assert.AreEqual(0, BattleField.FrontDefBonus);

            // 전장 Front·Middle·Back 배치 시 위치 DEF 보너스 0
            var front = Ally(SlotPosition.Front, hp: 20, atk: 4, def: 2);
            var back = Ally(SlotPosition.Back, hp: 20, atk: 4, def: 2);
            Assert.AreEqual(2, front.EffectiveDefense);
            Assert.AreEqual(2, back.EffectiveDefense);
            Assert.AreEqual(0, front.PositionDefBonus);
        }

        [Test]
        public void T5_22_ShieldAbsorbBoundaries_AndCap99()
        {
            var ally = Ally(SlotPosition.Front, hp: 20, atk: 1, def: 0);
            _ctx.StartPlayerTurn();

            // 상한 99 검증
            ally.Statuses.Apply(StatusType.Shield, 60, _ctx);
            ally.Statuses.Apply(StatusType.Shield, 60, _ctx);
            Assert.AreEqual(99, ally.Shield, "Shield 합계 상한 99");
            ally.Statuses.Remove(StatusType.Shield);

            // 피해 < Shield (3 < 5 → Shield 2, HP 20)
            ally.Statuses.Apply(StatusType.Shield, 5, _ctx);
            _ctx.Queue.EnqueueMain(new DamageAction { Target = ally, BaseDamage = 3 });
            _ctx.Queue.Process();
            Assert.AreEqual(2, ally.Shield);
            Assert.AreEqual(20, ally.CurrentHP);

            // 피해 == Shield (2 == 2 → Shield 0, HP 20)
            _ctx.Queue.EnqueueMain(new DamageAction { Target = ally, BaseDamage = 2 });
            _ctx.Queue.Process();
            Assert.AreEqual(0, ally.Shield);
            Assert.AreEqual(20, ally.CurrentHP);

            // 피해 > Shield (7 > 3 → Shield 0, HP 16)
            ally.Statuses.Apply(StatusType.Shield, 3, _ctx);
            _ctx.Queue.EnqueueMain(new DamageAction { Target = ally, BaseDamage = 7 });
            _ctx.Queue.Process();
            Assert.AreEqual(0, ally.Shield);
            Assert.AreEqual(16, ally.CurrentHP);
        }

        [Test]
        public void T5_23_PlayerBody_Def0_ShieldAbsorbs_StatusTickIgnoresDefWeakVulnerable()
        {
            Assert.AreEqual(0, _ctx.Player.EffectiveDefense);
            _ctx.StartPlayerTurn();
            _ctx.Player.Statuses.Apply(StatusType.Shield, 4, _ctx);
            _ctx.Player.Statuses.Apply(StatusType.Vulnerable, 1, _ctx);

            // 일반 피해 6 × Vulnerable(1.25) = floor(7.5) = 7 → Shield 4 흡수 → HP 80-3=77
            _ctx.Queue.EnqueueMain(new DamageAction { Target = _ctx.Player, BaseDamage = 6 });
            _ctx.Queue.Process();
            Assert.AreEqual(0, _ctx.Player.Shield);
            Assert.AreEqual(77, _ctx.Player.CurrentHP);

            // 상태이상 틱: DEF·Weak·Vulnerable 무시, Shield는 흡수 (Burn 5, Shield 2 → HP 77-3=74)
            _ctx.Player.Statuses.Apply(StatusType.Shield, 2, _ctx);
            var weakSource = Enemy(SlotPosition.Front, hp: 20, atk: 3, def: 5);
            weakSource.Statuses.Apply(StatusType.Weak, 1, _ctx);
            _ctx.Queue.EnqueueMain(new DamageAction
            {
                Source = weakSource, Target = _ctx.Player, BaseDamage = 5, IsStatusTick = true, DotType = StatusType.Burn
            });
            _ctx.Queue.Process();
            Assert.AreEqual(0, _ctx.Player.Shield);
            Assert.AreEqual(74, _ctx.Player.CurrentHP, "틱은 Weak/Vulnerable 무시하고 5 그대로, Shield 2 흡수 후 3 감소");
        }

        [Test]
        public void T5_52_CounterDamageB2_TriggersZeroOnAttackAndZeroOnDamagedByAttack()
        {
            var ally = Ally(SlotPosition.Front, hp: 30, atk: 5, def: 0);
            var enemy = Enemy(SlotPosition.Front, hp: 30, atk: 4, def: 0, kitId: "ENE_TEST_HIT8");
            _ctx.StartPlayerTurn();

            int legacyAllyAttacked = 0, busAllyAttacked = 0;
            int legacyEnemyHit = 0, busEnemyHit = 0;
            _ctx.Triggers.AllyAttacked += (c, a, t, k) => legacyAllyAttacked++;
            _ctx.Triggers.Register(TriggerEventKind.AllyAttacked, TriggerEffectClass.Other, ally, (c, i) =>
                new EffectAction(BattleActionType.Trigger, "OnAtk", _ => busAllyAttacked++));
            _ctx.Triggers.EnemyAttackHit += (c, e, t) => legacyEnemyHit++;
            _ctx.Triggers.Register(TriggerEventKind.EnemyAttackHit, TriggerEffectClass.Other, ally, (c, i) =>
                new EffectAction(BattleActionType.Trigger, "OnHit", _ => busEnemyHit++));

            // 1) 아군 직접 공격(B1) + 적 반격(B2): AllyAttacked만 1회, EnemyAttackHit는 0회!
            var result = _ctx.TryAttack(ally, enemy);
            Assert.IsTrue(result.Accepted);
            Assert.AreEqual(26, ally.CurrentHP, "적 반격 4 실제 적용");
            Assert.AreEqual(1, legacyAllyAttacked);
            Assert.AreEqual(1, busAllyAttacked);
            Assert.AreEqual(0, legacyEnemyHit, "적 반격(B2)은 공격자의 피격 시 효과를 일으키지 않는다");
            Assert.AreEqual(0, busEnemyHit);

            // 2) 적 직접 공격(B1) + 아군 반격(B2): EnemyAttackHit만 1회, AllyAttacked는 추가 0회!
            Assert.AreEqual(BattleOutcome.None, _ctx.EndPlayerTurn());
            Assert.AreEqual(20, enemy.CurrentHP, "25 − 아군 반격 5 = 20");
            Assert.AreEqual(1, legacyAllyAttacked, "아군 반격(B2)은 반격자의 공격 시 효과를 일으키지 않는다");
            Assert.AreEqual(1, busAllyAttacked);
            Assert.AreEqual(1, legacyEnemyHit);
            Assert.AreEqual(1, busEnemyHit);
        }

        [Test]
        public void T5_53_NonPlayerCounterWithZeroAtk_DealsZeroAndEmitsNoCounterEvent()
        {
            var ally = Ally(SlotPosition.Front, hp: 20, atk: 5, def: 0);
            var zeroAtkEnemy = Enemy(SlotPosition.Front, hp: 30, atk: 0, def: 0);
            _ctx.StartPlayerTurn();

            var result = _ctx.TryAttack(ally, zeroAtkEnemy);
            Assert.IsTrue(result.Accepted);
            Assert.AreEqual(25, zeroAtkEnemy.CurrentHP);
            Assert.AreEqual(20, ally.CurrentHP, "반격자 ATK 0이면 피해 0 (최소 1 미적용)");
            Assert.AreEqual(0, result.Events.Events.Count(x => x.Source == BattleEventSource.Counter));
        }

        [Test]
        public void T6_21_ActionBlockedEnemyAndAlly_BothCounter_AndNonDirectSourcesSuppressDirectHitTriggers()
        {
            var ally = Ally(SlotPosition.Front, hp: 30, atk: 5, def: 0);
            var enemy = Enemy(SlotPosition.Front, hp: 30, atk: 4, def: 0, kitId: "ENE_TEST_HIT8");
            _ctx.StartPlayerTurn();

            // 1) Stun된 적도 아군 직접 공격에 반격
            enemy.Statuses.Apply(StatusType.Stun, 1, _ctx);
            Assert.IsFalse(enemy.Statuses.CanDirectAttack);
            var r1 = _ctx.TryAttack(ally, enemy);
            Assert.IsTrue(r1.Accepted);
            Assert.AreEqual(26, ally.CurrentHP, "Stun 적도 직접 공격에 반격 4");

            // 2) Bind된 아군도 적 직접 공격에 반격
            enemy.Statuses.Remove(StatusType.Stun);
            ally.Statuses.Apply(StatusType.Bind, 1, _ctx);
            Assert.IsFalse(ally.Statuses.CanDirectAttack);
            int enemyHitCount = 0;
            _ctx.Triggers.Register(TriggerEventKind.EnemyAttackHit, TriggerEffectClass.Other, ally, (c, i) =>
                new EffectAction(BattleActionType.Trigger, "HitProbe", _ => enemyHitCount++));

            // 비직접(광역·반사·특수) 원천은 직접 피격 트리거 억제
            _ctx.ExecuteJudgment(new JudgmentInputRecord("NonDirectSources"), c =>
            {
                EnemyAi.Execute(c, enemy, new EnemyActionDef { ActionType = "AoE", Value = 2 });
                EnemyAi.Execute(c, enemy, new EnemyActionDef { ActionType = "LifeSteal", Value = 1 });
                c.Queue.EnqueueMain(new DamageAction
                {
                    Source = enemy, Target = ally, BaseDamage = 2, IsReflect = true, EventSource = BattleEventSource.Reflect
                });
            });
            Assert.AreEqual(0, enemyHitCount, "광역·특수·반사 원천은 직접 피격 트리거 억제");

            // 적 직접 공격: LifeSteal 회복 2로 25→27 후, Bind 아군 반격 5 적용 → 27−5=22 + 직접 피격 트리거 1회
            Assert.AreEqual(BattleOutcome.None, _ctx.EndPlayerTurn());
            Assert.AreEqual(22, enemy.CurrentHP, "25 + LifeSteal 회복 2 − Bind 아군 반격 5 = 22");
            Assert.AreEqual(1, enemyHitCount, "적 직접 공격 1건만 직접 피격 트리거 발동");
        }

        [Test]
        public void T14_09_DamageDefShieldSurvivalKillCount_AndCounterExceptionsMatchFormula()
        {
            // 아군 ATK 6, DEF 2, HP 15 vs 적 ATK 5, DEF 1, HP 15 →
            // 1타: d1 = 6-1 = 5 (적 10), d2 = 5-2 = 3 (아군 12)
            // 2타: 적 5, 아군 9; 3타: 적 0(처치, TTK=3), 아군 6(생존)
            var ally = Ally(SlotPosition.Front, hp: 15, atk: 6, def: 2);
            var enemy = Enemy(SlotPosition.Front, hp: 15, atk: 5, def: 1);
            _ctx.StartPlayerTurn();
            ally.BonusAttacksThisTurn = 2;

            for (int hit = 1; hit <= 3; hit++)
            {
                var r = _ctx.TryAttack(ally, enemy);
                Assert.IsTrue(r.Accepted, $"hit {hit}");
            }
            Assert.IsTrue(enemy.IsDead);
            Assert.AreEqual(0, enemy.CurrentHP);
            Assert.IsFalse(ally.IsDead);
            Assert.AreEqual(6, ally.CurrentHP, "3회 상호 피해: 15 - 3×3 = 6 생존");
        }

        [Test]
        public void T21_11_ImmediateDamageFormula_AndPostDamageTargetValidity()
        {
            // (a) HP 5 DEF 1 적에 즉시 피해 2 → max(1, 2-1)=1 → HP 4 생존 → 후속 대상 유효
            var survivor = Enemy(SlotPosition.Front, hp: 5, atk: 0, def: 1);
            // (b) HP 1 DEF 0 적에 즉시 피해 2 → 2 → HP -1 사망 확정 → 후속 대상 무효
            var doomed = Enemy(SlotPosition.Middle, hp: 1, atk: 0, def: 0);
            _ctx.StartPlayerTurn();

            var batchA = _ctx.ExecuteJudgment(new JudgmentInputRecord("T21_11_A"), c =>
            {
                c.Queue.EnqueueMain(new DamageAction
                {
                    Source = c.Player, Target = survivor, BaseDamage = 2, EventSource = BattleEventSource.Skill
                });
            }, JudgmentInputKind.Player);
            Assert.AreEqual(4, survivor.CurrentHP);
            Assert.IsFalse(survivor.IsDead);
            Assert.IsTrue(_ctx.Ids.ValidateUnitReference(survivor, requireTargetable: true).IsValid);
            Assert.AreEqual(0, batchA.Events.Count(x => x.Source == BattleEventSource.Counter));

            var batchB = _ctx.ExecuteJudgment(new JudgmentInputRecord("T21_11_B"), c =>
            {
                c.Queue.EnqueueMain(new DamageAction
                {
                    Source = c.Player, Target = doomed, BaseDamage = 2, EventSource = BattleEventSource.Skill
                });
                c.Queue.EnqueueMain(new DamageAction
                {
                    Source = c.Player, Target = doomed, BaseDamage = 1, EventSource = BattleEventSource.Skill
                });
            }, JudgmentInputKind.Player);
            Assert.IsTrue(doomed.IsDead);
            Assert.AreEqual(-1, doomed.CurrentHP);
            Assert.IsFalse(_ctx.Ids.ValidateUnitReference(doomed, requireTargetable: true).IsValid);
            Assert.IsTrue(batchB.Events.Any(x => x.Kind == BattleEventKind.Diagnostic && x.DetailCode == "InvalidTarget:Damage"),
                "사망 후 후속 피해는 대상 무효 진단으로 차단");
        }

        // =====================================================================
        // 추가 필수 회귀 (IMP-013 §5·§6·§7)
        // =====================================================================

        [Test]
        public void REG_CalculateVsApplySeparation_PureCalculationDoesNotMutateState()
        {
            var ally = Ally(SlotPosition.Front, hp: 20, atk: 7, def: 1);
            var enemy = Enemy(SlotPosition.Front, hp: 30, atk: 5, def: 2);
            _ctx.StartPlayerTurn();
            ally.Statuses.Apply(StatusType.Shield, 2, _ctx);

            long rngBefore = _ctx.Random.ConsumedCount;
            int juBefore = _ctx.Events.NextJuSequence;
            var action = new DamageAction
            {
                Source = ally, Target = enemy, BaseDamage = _ctx.EffectiveAttack(ally),
                IsAttack = true, IsDirectAttack = true, EventSource = BattleEventSource.DirectAttack
            };

            int d1 = action.CalculateDamage(_ctx);
            int d2 = action.CalculateCounterDamage(_ctx);

            Assert.AreEqual(5, d1, "7 − 2 = 5");
            Assert.AreEqual(4, d2, "5 − 1 = 4");
            Assert.AreEqual(30, enemy.CurrentHP, "사전 계산은 HP 불변");
            Assert.AreEqual(20, ally.CurrentHP);
            Assert.AreEqual(2, ally.Shield, "사전 계산은 Shield 불변");
            Assert.AreEqual(rngBefore, _ctx.Random.ConsumedCount);
            Assert.AreEqual(juBefore, _ctx.Events.NextJuSequence);

            var result = _ctx.TryAttack(ally, enemy);
            Assert.IsTrue(result.Accepted);
            Assert.AreEqual(30 - d1, enemy.CurrentHP);
            Assert.AreEqual(20 - (d2 - 2), ally.CurrentHP);
            Assert.AreEqual(0, ally.Shield);
        }

        [Test]
        public void REG_SourceDeath_CancelsQueuedOnAttackAndReflectTriggers_WithDiagnostic()
        {
            // 1) 반격으로 공격자가 사망 → 공격자의 OnAttack 트리거(TriggerBus + 레거시 NEC_MON_004) 취소 + 진단, B1·B2 유지
            var fragile = Ally(SlotPosition.Front, hp: 3, atk: 4, def: 0, dataId: "NEC_MON_004");
            var enemy = Enemy(SlotPosition.Front, hp: 20, atk: 5, def: 0);
            var strong = Ally(SlotPosition.Middle, hp: 20, atk: 10, def: 0);
            var counterEnemy = Enemy(SlotPosition.Middle, hp: 4, atk: 3, def: 0);
            EnemyAi.Execute(_ctx, counterEnemy, new EnemyActionDef { ActionType = "GainCounter", Value = 7 });
            _ctx.Queue.Process();
            _ctx.StartPlayerTurn();
            int busOnAttackRan = 0;
            _ctx.Triggers.Register(TriggerEventKind.AllyAttacked, TriggerEffectClass.Other, fragile, (c, i) =>
                new EffectAction(BattleActionType.Trigger, "ProbeOnAttack", _ => busOnAttackRan++));

            var r1 = _ctx.TryAttack(fragile, enemy);
            Assert.IsTrue(r1.Accepted);
            Assert.AreEqual(16, enemy.CurrentHP, "B1 유지");
            Assert.IsTrue(fragile.IsDead, "B2로 공격자 사망");
            Assert.AreEqual(0, busOnAttackRan, "반격 사망 공격자의 TriggerBus 공격 시 효과 취소");
            Assert.AreEqual(0, enemy.Statuses.Stacks(StatusType.Poison), "반격 사망 NEC_MON_004 AttackPoison 취소");
            Assert.IsTrue(r1.Events.Events.Any(x => x.Kind == BattleEventKind.Diagnostic && x.DetailCode.StartsWith("Cancelled:")),
                "취소된 행동 진단 사건 기록");

            // 2) 직접 공격으로 반사 보유 적이 사망 → 적 CounterDamage 반사 취소 + 진단, B1·B2 유지
            var r2 = _ctx.TryAttack(strong, counterEnemy);
            Assert.IsTrue(r2.Accepted);
            Assert.IsTrue(counterEnemy.IsDead);
            Assert.AreEqual(17, strong.CurrentHP, "사전 확정 B2(3)만 적용, 사망 적의 반사(7)는 취소");
            Assert.AreEqual(0, r2.Events.Events.Count(x => x.Source == BattleEventSource.Reflect));
            Assert.IsTrue(r2.Events.Events.Any(x => x.Kind == BattleEventKind.Diagnostic && x.DetailCode.StartsWith("Cancelled:")));
        }

        [Test]
        public void REG_EnemyDirectAttackKillsAlly_CancelsAllyReflectAndOnHitTriggers()
        {
            var fullCards = StageOneBattleSim.Loaded().Cards;
            _ctx.Cards = fullCards;
            var beast = Ally(SlotPosition.Front, hp: 3, atk: 2, def: 0, dataId: "BEA_MON_005");
            var enemy = Enemy(SlotPosition.Front, hp: 30, atk: 8, def: 0, kitId: "ENE_TEST_HIT8");
            var sink = new RecordingBattleEventSink();
            _ctx.EventSink = sink;
            _ctx.StartPlayerTurn();
            _ctx.SetCommand(beast, UnitCommand.Defend); // 방어 보호막 3 → 8-3=5 → HP -2 사망

            Assert.AreEqual(BattleOutcome.None, _ctx.EndPlayerTurn());
            Assert.IsTrue(beast.IsDead);
            // B2 반격(2)은 적용되어 enemy 30→28, 그러나 사망한 beast의 반사(Reflect)는 취소
            Assert.AreEqual(28, enemy.CurrentHP, "사전 계산 B2(2)만 적용, 사망 대상의 Reflect 취소");
            var enemyAction = sink.SnapshotBatches().Single(b => b.Input.ActionKind == "EnemyAction");
            Assert.AreEqual(0, enemyAction.Events.Count(x => x.Source == BattleEventSource.Reflect));
            Assert.IsTrue(enemyAction.Events.Any(x => x.Kind == BattleEventKind.Diagnostic && x.DetailCode.StartsWith("Cancelled:")));
        }

        [Test]
        public void REG_LegacyHooks_BurnAttacker_OnEnemyAttackHit_RelCom002_SurviveAndDeadTargetContract()
        {
            var fullCards = StageOneBattleSim.Loaded().Cards;
            _ctx.Cards = fullCards;
            _ctx.Relics.Add("REL_COM_002");
            RelicEffects.Attach(_ctx);

            // 1) 반격 생존 케이스: 적(HP 30, ATK 8) → 아군 BEA_MON_005(HP 30, ATK 3) 직접 공격
            //    ELE_SKL_002 BurnAttacker + BEA_MON_005 Reflect + REL_COM_002 PoisonThorn 각 1회, 재귀 0
            var ally = Ally(SlotPosition.Front, hp: 30, atk: 3, def: 0, dataId: "BEA_MON_005");
            var enemy = Enemy(SlotPosition.Front, hp: 30, atk: 8, def: 0, kitId: "ENE_TEST_HIT8");
            var sink = new RecordingBattleEventSink();
            _ctx.EventSink = sink;
            _ctx.StartPlayerTurn();

            var flameShield = _ctx.Cards.Get("ELE_SKL_002").CreateCard(901, false);
            _ctx.Player.Deck.AddToHand(flameShield);
            _ctx.Player.CurrentCrystal = 10;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(flameShield, null));
            _ctx.Queue.Process();
            _ctx.SetCommand(ally, UnitCommand.Defend);

            int hitCount = 0;
            _ctx.Triggers.EnemyAttackHit += (c, e, t) => hitCount++;

            Assert.AreEqual(BattleOutcome.None, _ctx.EndPlayerTurn());
            Assert.AreEqual(1, hitCount, "반사 피해가 EnemyAttackHit를 재귀 발동하지 않는다");
            Assert.Greater(_ctx.MetaBurnDamage, 0, "#2 BurnAttacker 부여 후 라운드 종료 Burn 틱 피해 발생");
            Assert.AreEqual(1, enemy.Statuses.Stacks(StatusType.Poison), "#12 REL_COM_002 Poison 1 발동");
            var enemyBatch = sink.SnapshotBatches().Single(b => b.Input.ActionKind == "EnemyAction");
            Assert.AreEqual(1, enemyBatch.Events.Count(x => x.Kind == BattleEventKind.DamageApplied && x.Source == BattleEventSource.Reflect),
                "#7 BEA_MON_005 반사 1회 (Reflect 원천, 재귀 0)");
            Assert.AreEqual(1, enemyBatch.Events.Count(x => x.Kind == BattleEventKind.DamageApplied && x.Source == BattleEventSource.Counter));

            // 2) 적 공격자가 아군 반격(B2)으로 사망: #2/#12 실행 시 죽은 적에 상태 미부여 + InvalidTarget 진단
            var ctx2 = new BattleContext(1302) { DataVersion = "RD18-V1.0", Cards = fullCards };
            ctx2.Player = new RuntimePlayer("P", 80, new RuntimeDeck(new RuntimeCard[0], ctx2.Random));
            ctx2.EnemyKits = StageOneEnemies.Create();
            ctx2.Relics.Add("REL_COM_002");
            RelicEffects.Attach(ctx2);
            var strongAlly = new RuntimeMonster("SA", "NEC_MON_001", 30, 10, 0, null, false);
            Assert.AreEqual(SummonResult.Placed, ctx2.Field.TrySummonAlly(strongAlly, SlotPosition.Front, ctx2));
            ctx2.Queue.Process();
            var dyingEnemy = new RuntimeEnemy("DE", "ENE_TEST_HIT8", 5, 8, 0, false);
            Assert.IsTrue(ctx2.Field.PlaceEnemy(dyingEnemy, SlotPosition.Front, ctx2));
            var sink2 = new RecordingBattleEventSink();
            ctx2.EventSink = sink2;
            ctx2.StartPlayerTurn();
            ctx2.SetCommand(strongAlly, UnitCommand.Defend);

            Assert.AreEqual(BattleOutcome.Victory, ctx2.EndPlayerTurn());
            Assert.IsTrue(dyingEnemy.IsDead);
            Assert.AreEqual(0, dyingEnemy.Statuses.Stacks(StatusType.Poison), "반격으로 사망한 적에게 Poison 미부여");
            var enemyBatch2 = sink2.SnapshotBatches().Single(b => b.Input.ActionKind == "EnemyAction");
            Assert.IsTrue(enemyBatch2.Events.Any(x => x.Kind == BattleEventKind.Diagnostic && x.DetailCode == "InvalidTarget:PoisonThorn"));
        }

        [Test]
        public void REG_EnemyReflect_UsesReflectSource_AndNeverTriggersRecursionOrEnemyHit()
        {
            var ally = Ally(SlotPosition.Front, hp: 30, atk: 4, def: 1);
            var enemy = Enemy(SlotPosition.Front, hp: 30, atk: 3, def: 0);
            EnemyAi.Execute(_ctx, enemy, new EnemyActionDef { ActionType = "GainCounter", Value = 5 });
            _ctx.Queue.Process();
            _ctx.StartPlayerTurn();

            int allyAttacked = 0, enemyHit = 0;
            _ctx.Triggers.AllyAttacked += (c, a, t, k) => allyAttacked++;
            _ctx.Triggers.EnemyAttackHit += (c, e, t) => enemyHit++;

            var result = _ctx.TryAttack(ally, enemy);
            Assert.IsTrue(result.Accepted);
            // B1: 4 → enemy 26; B2 counter: 3-1=2 → ally 28; Reflect: 5 고정 → ally 23
            Assert.AreEqual(26, enemy.CurrentHP);
            Assert.AreEqual(23, ally.CurrentHP, "B2 반격 2 + 반사 5 = 7 감소");
            Assert.AreEqual(1, allyAttacked, "B1에서만 1회");
            Assert.AreEqual(0, enemyHit, "B2 반격과 반사 모두 EnemyAttackHit 미발동");
            Assert.AreEqual(1, result.Events.Events.Count(x => x.Source == BattleEventSource.DirectAttack && x.Kind == BattleEventKind.DamageApplied));
            Assert.AreEqual(1, result.Events.Events.Count(x => x.Source == BattleEventSource.Counter && x.Kind == BattleEventKind.DamageApplied));
            Assert.AreEqual(1, result.Events.Events.Count(x => x.Source == BattleEventSource.Reflect && x.Kind == BattleEventKind.DamageApplied));
        }

        [Test]
        public void REG_IndividualAndBatchAttack_ShareAttackCount_AndApplySameCounterContract()
        {
            var ally = Ally(SlotPosition.Front, hp: 30, atk: 4, def: 0);
            var enemy = Enemy(SlotPosition.Front, hp: 30, atk: 3, def: 0);
            _ctx.StartPlayerTurn();
            ally.BonusAttacksThisTurn = 1; // 총 2회

            // 1회차 개별 공격 JU: enemy 30→26, ally 30→27, U=1
            var r1 = _ctx.TryAttack(ally, enemy);
            Assert.IsTrue(r1.Accepted);
            Assert.AreEqual(26, enemy.CurrentHP);
            Assert.AreEqual(27, ally.CurrentHP);
            Assert.AreEqual(1, ally.AttacksConsumedThisTurn);

            // 2회차 임시 일괄 공격: 남은 1회만 실행 → enemy 26→22, ally 27→24, U=2
            Assert.AreEqual(BattleOutcome.None, _ctx.EndPlayerTurn());
            Assert.AreEqual(22, enemy.CurrentHP);
            Assert.AreEqual(24, ally.CurrentHP);
            Assert.AreEqual(2, ally.AttacksConsumedThisTurn);
        }

        [Test]
        public void REG_DamageAttribution_AndKillNotification_PreservedWithCounter()
        {
            var knight = Ally(SlotPosition.Front, hp: 20, atk: 5, def: 0, dataId: "NEC_MON_010");
            var enemy = Enemy(SlotPosition.Front, hp: 4, atk: 3, def: 0);
            var enemy2 = Enemy(SlotPosition.Middle, hp: 10, atk: 0, def: 0);
            _ctx.StartPlayerTurn();

            bool killNotified = false;
            _ctx.Triggers.AllyAttacked += (c, a, t, killed) => { if (killed) killNotified = true; };

            var result = _ctx.TryAttack(knight, enemy);
            Assert.IsTrue(result.Accepted);
            Assert.IsTrue(enemy.IsDead);
            Assert.IsTrue(killNotified, "처치 알림 유지");
            Assert.AreEqual(1, _ctx.Player.NextTurnCrystal, "NEC_MON_010 처치 효과 유지");
            Assert.AreEqual(4, _ctx.MetaUnattributedDamage, "아군 직접 공격 피해 귀속 유지");
            Assert.AreEqual(0, _ctx.MetaCardDamage.Count, "몬스터 공격은 카드 피해 귀속에 넣지 않는다");
            Assert.AreEqual(17, knight.CurrentHP, "처치와 무관하게 사전 확정 B2 반격(3) 적용");

            // 카드 직접 피해 귀속 유지 확인
            _ctx.Queue.EnqueueMain(new DamageAction
            {
                Source = _ctx.Player, Target = enemy2, BaseDamage = 3, AttributionCardId = "NEC_ACT_003"
            });
            _ctx.Queue.Process();
            Assert.AreEqual(3, _ctx.MetaCardDamage["NEC_ACT_003"]);
        }

        // =====================================================================
        // PM 집중 검수 결함 재현 및 회귀 (FIX-013-01 ~ FIX-013-03)
        // =====================================================================

        [Test]
        public void FIX013_01_NonDirectEnemyDamage_WithNullOrNonDirectEventSource_DoesNotRaiseEnemyAttackHit()
        {
            _ctx.Relics.Add("REL_COM_002");
            RelicEffects.Attach(_ctx);
            var ally = Ally(SlotPosition.Front, hp: 30, atk: 3, def: 0);
            var enemy = Enemy(SlotPosition.Front, hp: 30, atk: 4, def: 0, kitId: "ENE_TEST_HIT8");
            _ctx.StartPlayerTurn();

            int legacyHits = 0, busHits = 0;
            _ctx.Triggers.EnemyAttackHit += (c, e, t) => legacyHits++;
            _ctx.Triggers.Register(TriggerEventKind.EnemyAttackHit, TriggerEffectClass.Other, ally, (c, i) =>
                new EffectAction(BattleActionType.Trigger, "ProbeHit", _ => busHits++));

            // EventSource 미지정(null)·System·Summon·Sacrifice·Area·EnemyAction·Reflect·StatusTick 모두 IsDirectAttack=false → 미발행
            _ctx.ExecuteJudgment(new JudgmentInputRecord("NonDirectEnemyDamages"), c =>
            {
                c.Queue.EnqueueMain(new DamageAction { Source = enemy, Target = ally, BaseDamage = 1 }); // EventSource == null
                c.Queue.EnqueueMain(new DamageAction { Source = enemy, Target = ally, BaseDamage = 1, EventSource = BattleEventSource.System });
                c.Queue.EnqueueMain(new DamageAction { Source = enemy, Target = ally, BaseDamage = 1, EventSource = BattleEventSource.Summon });
                c.Queue.EnqueueMain(new DamageAction { Source = enemy, Target = ally, BaseDamage = 1, EventSource = BattleEventSource.Sacrifice });
                c.Queue.EnqueueMain(new DamageAction { Source = enemy, Target = ally, BaseDamage = 1, IsArea = true });
                c.Queue.EnqueueMain(new DamageAction { Source = enemy, Target = ally, BaseDamage = 1, IsReflect = true });
                c.Queue.EnqueueMain(new DamageAction { Source = enemy, Target = ally, BaseDamage = 1, IsStatusTick = true });
            });

            Assert.AreEqual(0, legacyHits, "비직접 적 피해는 C# EnemyAttackHit를 발행하지 않는다");
            Assert.AreEqual(0, busHits, "비직접 적 피해는 TriggerBus EnemyAttackHit를 발행하지 않는다");
            Assert.AreEqual(0, enemy.Statuses.Stacks(StatusType.Poison), "비직접 적 피해는 REL_COM_002를 발동하지 않는다");

            // 실제 제품 적 직접 공격 경로(EnemyAi.Execute Attack)에서는 정확히 1회 발행
            _ctx.SetCommand(ally, UnitCommand.Defend);
            Assert.AreEqual(BattleOutcome.None, _ctx.EndPlayerTurn());
            Assert.AreEqual(1, legacyHits, "실제 적 직접 공격 1회만 발행");
            Assert.AreEqual(1, busHits);
            Assert.AreEqual(1, enemy.Statuses.Stacks(StatusType.Poison));
        }

        [Test]
        public void FIX013_02_IsAttackWithoutIsDirectAttack_DoesNotTriggerReflectOrDirectAttackSource()
        {
            var fullCards = StageOneBattleSim.Loaded().Cards;
            _ctx.Cards = fullCards;
            var beast = Ally(SlotPosition.Front, hp: 30, atk: 4, def: 0, dataId: "BEA_MON_001");
            var enemy = Enemy(SlotPosition.Front, hp: 50, atk: 3, def: 0);
            EnemyAi.Execute(_ctx, enemy, new EnemyActionDef { ActionType = "GainCounter", Value = 5 });
            _ctx.Queue.Process();
            _ctx.StartPlayerTurn();
            _ctx.Player.CurrentCrystal = 10;

            // 1) BEA_ACT_002 (IsAttack=true, IsDirectAttack=false 카드 효과): 반사 미등록 + DirectAttack 원천 미추론
            var charge = fullCards.Get("BEA_ACT_002").CreateCard(951, false);
            _ctx.Player.Deck.AddToHand(charge);
            var chargeBatch = _ctx.ExecuteJudgment(new JudgmentInputRecord("PlayCharge", cardInstanceId: charge.InstanceId),
                c => Assert.AreEqual(PlayResult.Ok, c.PlayCard(charge, null)), JudgmentInputKind.Player);
            Assert.AreEqual(30, beast.CurrentHP, "BEA_ACT_002 카드 효과는 적 반사(CounterDamage)를 발동하지 않는다");
            Assert.AreEqual(0, chargeBatch.Events.Count(x => x.Source == BattleEventSource.Reflect));
            Assert.AreEqual(0, chargeBatch.Events.Count(x => x.Kind == BattleEventKind.DamageApplied && x.Source == BattleEventSource.DirectAttack),
                "IsDirectAttack 없는 IsAttack은 DirectAttack 원천으로 추론하지 않는다");

            // 2) BEA_ACT_004 (IsAttack=true, IsDirectAttack=false 카드 효과): 반사 미등록 + DirectAttack 원천 미추론
            var predation = fullCards.Get("BEA_ACT_004").CreateCard(952, false);
            _ctx.Player.Deck.AddToHand(predation);
            var predBatch = _ctx.ExecuteJudgment(new JudgmentInputRecord("PlayPredation", cardInstanceId: predation.InstanceId),
                c => Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(c, new CardPlay
                {
                    Card = predation, Target = enemy, SelectedAttackerOrAlly = beast
                })), JudgmentInputKind.Player);
            Assert.AreEqual(30, beast.CurrentHP, "BEA_ACT_004 카드 효과는 적 반사(CounterDamage)를 발동하지 않는다");
            Assert.AreEqual(0, predBatch.Events.Count(x => x.Source == BattleEventSource.Reflect));
            Assert.AreEqual(0, predBatch.Events.Count(x => x.Kind == BattleEventKind.DamageApplied && x.Source == BattleEventSource.DirectAttack));

            // 3) 처형(IsAttack=true, IsExecute=true, IsDirectAttack=false): 반사 미등록 + DirectAttack/StatusTick 원천 아님
            var execTarget = Enemy(SlotPosition.Middle, hp: 10, atk: 3, def: 0);
            EnemyAi.Execute(_ctx, execTarget, new EnemyActionDef { ActionType = "GainCounter", Value = 5 });
            _ctx.Queue.Process();
            var execBatch = _ctx.ExecuteJudgment(new JudgmentInputRecord("ExecAction"), c =>
            {
                c.Queue.EnqueueMain(new DamageAction
                {
                    Source = beast, Target = execTarget, BaseDamage = 10,
                    IsAttack = true, IsExecute = true, IgnoreShield = true
                });
            }, JudgmentInputKind.Player);
            Assert.AreEqual(30, beast.CurrentHP, "처형은 반사를 발동하지 않는다");
            Assert.AreEqual(0, execBatch.Events.Count(x => x.Source == BattleEventSource.Reflect));
            Assert.AreEqual(0, execBatch.Events.Count(x => x.Kind == BattleEventKind.DamageApplied
                && (x.Source == BattleEventSource.DirectAttack || x.Source == BattleEventSource.StatusTick)));
        }

        [Test]
        public void FIX013_03_CancelledDiagnosticCause_PointsToSourceDeathEvent_OnBothSidesAndMutualDeath()
        {
            // 1) 동시 사망 묶음: 공격자(NEC_MON_004, HP 3, ATK 10) vs 반사 적(HP 4, ATK 5, CounterDamage 7)
            var ally = Ally(SlotPosition.Front, hp: 3, atk: 10, def: 0, dataId: "NEC_MON_004");
            var enemy = Enemy(SlotPosition.Front, hp: 4, atk: 5, def: 0);
            EnemyAi.Execute(_ctx, enemy, new EnemyActionDef { ActionType = "GainCounter", Value = 7 });
            _ctx.Queue.Process();
            _ctx.StartPlayerTurn();

            int busOnAttackRan = 0;
            _ctx.Triggers.Register(TriggerEventKind.AllyAttacked, TriggerEffectClass.Other, ally, (c, i) =>
                new EffectAction(BattleActionType.Trigger, "ProbeAllyOnAttack", _ => busOnAttackRan++));

            var result = _ctx.TryAttack(ally, enemy);
            Assert.IsTrue(result.Accepted);
            Assert.IsTrue(enemy.IsDead);
            Assert.IsTrue(ally.IsDead);
            Assert.AreEqual(0, busOnAttackRan);

            var evs = result.Events.Events;
            var enemyDeath = evs.Single(x => x.Kind == BattleEventKind.UnitDied && x.TargetEntityId == enemy.EntityId);
            var allyDeath = evs.Single(x => x.Kind == BattleEventKind.UnitDied && x.TargetEntityId == ally.EntityId);
            var cancelled = evs.Where(x => x.Kind == BattleEventKind.Diagnostic && x.DetailCode.StartsWith("Cancelled:")).ToList();

            var reflectCancel = cancelled.Single(x => x.DetailCode.Contains("Damage"));
            var poisonCancel = cancelled.Single(x => x.DetailCode.Contains("AttackPoison"));
            var probeCancel = cancelled.Single(x => x.DetailCode.Contains("ProbeAllyOnAttack"));

            Assert.AreEqual(enemyDeath.Sequence, reflectCancel.CauseSequence, "RD05-X11: 사망 적의 반사 취소 원인 = 적 사망 확정");
            Assert.AreEqual(allyDeath.Sequence, poisonCancel.CauseSequence, "RD05-X11: 반격 사망 공격자의 AttackPoison 취소 원인 = 공격자 사망 확정");
            Assert.AreEqual(allyDeath.Sequence, probeCancel.CauseSequence, "RD05-X11: 반격 사망 공격자의 TriggerBus 효과 취소 원인 = 공격자 사망 확정");

            // 2) 적 직접 공격으로 아군 BEA_MON_005 사망 → 아군 반사 취소 원인 = 아군 사망 확정
            var fullCards = StageOneBattleSim.Loaded().Cards;
            var ctx2 = new BattleContext(1309) { DataVersion = "RD18-V1.0", Cards = fullCards };
            ctx2.Player = new RuntimePlayer("P", 80, new RuntimeDeck(new RuntimeCard[0], ctx2.Random));
            ctx2.EnemyKits = StageOneEnemies.Create();
            var beast = new RuntimeMonster("B5", "BEA_MON_005", 3, 2, 0, null, false);
            Assert.AreEqual(SummonResult.Placed, ctx2.Field.TrySummonAlly(beast, SlotPosition.Front, ctx2));
            ctx2.Queue.Process();
            var hitter = new RuntimeEnemy("H8", "ENE_TEST_HIT8", 30, 8, 0, false);
            Assert.IsTrue(ctx2.Field.PlaceEnemy(hitter, SlotPosition.Front, ctx2));
            var sink2 = new RecordingBattleEventSink();
            ctx2.EventSink = sink2;
            ctx2.StartPlayerTurn();
            ctx2.SetCommand(beast, UnitCommand.Defend);
            Assert.AreEqual(BattleOutcome.None, ctx2.EndPlayerTurn());

            var enemyBatch = sink2.SnapshotBatches().Single(b => b.Input.ActionKind == "EnemyAction");
            var beastDeath = enemyBatch.Events.Single(x => x.Kind == BattleEventKind.UnitDied && x.TargetEntityId == beast.EntityId);
            var beastReflectCancel = enemyBatch.Events.Single(x => x.Kind == BattleEventKind.Diagnostic && x.DetailCode.StartsWith("Cancelled:"));
            Assert.AreEqual(beastDeath.Sequence, beastReflectCancel.CauseSequence, "RD05-X11: 아군 반사 취소 원인 = 아군 사망 확정");
        }

        [Test]
        public void FIX013_03_BeaSkl004OnKill_RunsInTriggerQueueAfterDeath_NeverTargetsJustKilledEnemy()
        {
            var fullCards = StageOneBattleSim.Loaded().Cards;
            _ctx.Cards = fullCards;
            var beast = Ally(SlotPosition.Front, hp: 20, atk: 5, def: 0, dataId: "BEA_MON_001");
            var doomed = Enemy(SlotPosition.Front, hp: 3, atk: 0, def: 0);
            _ctx.StartPlayerTurn();
            _ctx.Player.CurrentCrystal = 10;

            var card = fullCards.Get("BEA_SKL_004").CreateCard(961, false);
            _ctx.Player.Deck.AddToHand(card);
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(card, null));
            _ctx.Queue.Process();

            long rngBefore = _ctx.Random.ConsumedCount;
            var result = _ctx.TryAttack(beast, doomed);
            Assert.IsTrue(result.Accepted);
            Assert.IsTrue(doomed.IsDead);
            Assert.AreEqual(rngBefore, _ctx.Random.ConsumedCount, "유일한 적이 사망하면 BEA_SKL_004가 사망 적을 뽑아 RNG를 소비하지 않는다");
            Assert.IsFalse(result.Events.Events.Any(x => x.Kind == BattleEventKind.Diagnostic && x.DetailCode == "InvalidTarget:Damage"),
                "방금 사망한 적을 오선택해 InvalidTarget 진단을 만들지 않는다");
        }
    }
}
