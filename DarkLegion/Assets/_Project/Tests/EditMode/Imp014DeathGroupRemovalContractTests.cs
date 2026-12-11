using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-014 (#153) 사망 그룹 및 제거 공식 계약 테스트 (`RD-05` §§8~10·§16, `RD-04` §6.6, `RD-08` §6·§10).
    /// 역사 테스트 후보 10건(T5-18·24·25·29·31·51·58·59·73·77) 및 IMP-013 연계·레거시 회귀 14건을 검증한다.
    /// </summary>
    public class Imp014DeathGroupRemovalContractTests
    {
        private BattleContext _ctx;

        [SetUp]
        public void SetUp()
        {
            _ctx = new BattleContext(2026014);
            _ctx.Cards = StageOneBattleSim.Loaded().Cards;
            _ctx.EnemyKits = StageOneBattleSim.Loaded().EnemyKits;
            var deck = new RuntimeDeck(new RuntimeCard[0], _ctx.Random, shuffle: false);
            _ctx.Player = new RuntimePlayer("P", 40, deck);
            _ctx.StartPlayerTurn();
        }

        private RuntimeMonster SummonAlly(
            SlotPosition slot,
            int hp = 10,
            int atk = 5,
            int def = 0,
            string id = "A1",
            string dataId = "NEC_MON_001",
            bool isToken = false)
        {
            RuntimeCard card = null;
            if (!isToken)
            {
                var defCard = _ctx.Cards.Get(dataId) ?? _ctx.Cards.Get("NEC_MON_001");
                card = defCard.CreateCard(_ctx.Player.Deck.NextInstanceId(), upgraded: false);
                _ctx.Player.Deck.PlaceOnTop(new[] { card });
                _ctx.Player.Deck.AddToHand(card);
                _ctx.Player.Deck.MoveAfterUse(card, isMonster: true);
            }
            var m = new RuntimeMonster(id, dataId, hp, atk, def, card, isToken) { SpawnRound = 0 };
            Assert.AreEqual(SummonResult.Placed, _ctx.Field.TrySummonAlly(m, slot, _ctx));
            _ctx.Queue.Process();
            m.SpawnRound = 0; // 기본 공격 자격 확보
            return m;
        }

        private RuntimeEnemy PlaceEnemy(
            SlotPosition slot,
            int hp = 10,
            int atk = 3,
            int def = 0,
            string id = "E1",
            string dataId = "ENE_1F_NRM_001",
            bool isBoss = false)
        {
            var e = new RuntimeEnemy(id, dataId, hp, atk, def, isBoss);
            if (isBoss)
            {
                Assert.IsTrue(_ctx.Field.PlaceBoss(e, _ctx));
            }
            else
            {
                Assert.IsTrue(_ctx.Field.PlaceEnemy(e, slot, _ctx));
            }
            e.SpawnRound = 0;
            return e;
        }

        // =========================================================================
        // 역사 테스트 10건 (T5-18, T5-24, T5-25, T5-29, T5-31, T5-51, T5-58, T5-59, T5-73, T5-77)
        // =========================================================================

        [Test]
        public void T5_18_CounterKill_FiresKillEffect_WithoutOnHitOrOnAttack()
        {
            // 적 E가 아군 A를 직접 공격 → B1(A 생존), B2(반격으로 E 사망).
            // 반격 처치자 A의 Kill 효과는 발동하되, 반격 B2 자체에 의한 공격 시·피격 시(반사) 효과는 발생하지 않는다.
            var ally = SummonAlly(SlotPosition.Front, hp: 20, atk: 6, def: 0, id: "A_CTR");
            var enemy = PlaceEnemy(SlotPosition.Front, hp: 5, atk: 3, def: 0, id: "E_ATK");
            var log = new List<string>();

            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Kill, ally, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "AllyCounterKillEffect", _ => log.Add("kill")));
            _ctx.Triggers.Register(TriggerEventKind.AllyAttacked, TriggerEffectClass.Other, ally, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "AllyOnAttackShouldNotFire", _ => log.Add("onAttack")));
            // 적 피격 시 반사 설정 — 반격 B2는 직접 공격이 아니므로 반사 등록 금지
            _ctx.Triggers.Register(TriggerEventKind.EnemyAttackHit, TriggerEffectClass.Other, ally, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "EnemyDirectHitOnB1Only", _ => log.Add("b1_hit")));

            var batch = _ctx.ExecuteJudgment(
                new JudgmentInputRecord("EnemyDirectAttackCounterKill", enemy.EntityId, ally.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction
                {
                    Source = enemy,
                    Target = ally,
                    BaseDamage = enemy.Attack.FinalValue,
                    IsDirectAttack = true,
                    EventSource = BattleEventSource.DirectAttack
                }));

            Assert.IsTrue(enemy.IsDead);
            Assert.IsFalse(ally.IsDead);
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(batch).IsValid);
            CollectionAssert.Contains(log, "kill", "반격으로 처치 시 처치 효과가 발동해야 한다");
            CollectionAssert.DoesNotContain(log, "onAttack", "반격(B2)은 공격 시 효과를 발생시키지 않는다");
            Assert.AreEqual(1, log.Count(x => x == "b1_hit"), "B1 직접 피격만 1회이며 B2 반격은 피격 시 효과를 추가하지 않는다");
            Assert.AreEqual(0, batch.Events.Count(e => e.Source == BattleEventSource.Reflect));
        }

        [Test]
        public void T5_24_SameUnitDropsBelowZeroTwiceInOneGroup_ConfirmsDeathOnceWithFirstLethalCause()
        {
            var ally = SummonAlly(SlotPosition.Front, hp: 20, atk: 5, def: 0, id: "A1");
            var enemy = PlaceEnemy(SlotPosition.Front, hp: 5, atk: 2, def: 0, id: "E_TWICE");
            int deathTriggerCount = 0;
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, enemy, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "EnemyDeathOnce", _ => deathTriggerCount++));

            var hits = new[]
            {
                new DamageGroupHit { Source = ally, Target = enemy, BaseDamage = 6, EventSource = BattleEventSource.Area, IsArea = true },
                new DamageGroupHit { Source = ally, Target = enemy, BaseDamage = 4, EventSource = BattleEventSource.Area, IsArea = true }
            };

            var batch = _ctx.ExecuteJudgment(
                new JudgmentInputRecord("DoubleLethalSameGroup", ally.EntityId, enemy.EntityId),
                c => c.Queue.EnqueueMain(new DamageGroupAction(hits)),
                JudgmentInputKind.Player);

            Assert.IsTrue(enemy.IsDead);
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(batch).IsValid);
            var dmgEvents = batch.Events.Where(e => e.Kind == BattleEventKind.DamageApplied && e.TargetEntityId == enemy.EntityId).ToList();
            var deathEvents = batch.Events.Where(e => e.Kind == BattleEventKind.UnitDied && e.TargetEntityId == enemy.EntityId).ToList();
            var slotEvents = batch.Events.Where(e => e.Kind == BattleEventKind.SlotReleased && e.TargetEntityId == enemy.EntityId).ToList();

            Assert.AreEqual(2, dmgEvents.Count, "같은 묶음 안의 2건 피해는 사망 확정 전에 모두 적용된다");
            Assert.AreEqual(1, deathEvents.Count, "한 묶음에서 두 번 HP ≤ 0이 되어도 사망 확정은 1건이다");
            Assert.AreEqual(1, slotEvents.Count, "칸 해제도 1건이다");
            Assert.AreEqual(dmgEvents[0].Sequence, deathEvents[0].CauseSequence, "사망 확정의 원인은 처음 HP ≤ 0으로 만든 첫 피해 사건이다");
            Assert.AreEqual(deathEvents[0].Sequence, slotEvents[0].CauseSequence);
            Assert.AreEqual(1, deathTriggerCount);
            Assert.AreEqual(1, _ctx.Graveyard.Count(u => ReferenceEquals(u, enemy)));
        }

        [Test]
        public void T5_25_AreaDamageKillsThreeEnemies_ConfirmsDeathsInSpawnOrderNotSlotOrder()
        {
            var ally = SummonAlly(SlotPosition.Front, hp: 20, atk: 5, def: 0, id: "A1");
            // 슬롯 순서(Front=0, Middle=1, Back=2)와 의도적으로 다르게 배치하여 등장 순서(EntityId.Sequence) 우선 검증
            var eFirst = PlaceEnemy(SlotPosition.Back, hp: 4, atk: 1, def: 0, id: "E_FIRST");
            var eSecond = PlaceEnemy(SlotPosition.Front, hp: 4, atk: 1, def: 0, id: "E_SECOND");
            var eThird = PlaceEnemy(SlotPosition.Middle, hp: 4, atk: 1, def: 0, id: "E_THIRD");

            Assert.Less(eFirst.EntityId.Value.Sequence, eSecond.EntityId.Value.Sequence);
            Assert.Less(eSecond.EntityId.Value.Sequence, eThird.EntityId.Value.Sequence);

            var batch = _ctx.ExecuteJudgment(
                new JudgmentInputRecord("AreaKillThree", ally.EntityId),
                c => c.Queue.EnqueueMain(DamageGroupAction.CreateArea(ally, TeamType.Enemy, baseDamage: 10)),
                JudgmentInputKind.Player);

            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(batch).IsValid);
            var expectedOrder = new[] { eFirst.EntityId, eSecond.EntityId, eThird.EntityId };

            var dmgOrder = batch.Events.Where(e => e.Kind == BattleEventKind.DamageApplied).Select(e => e.TargetEntityId).ToArray();
            var deathOrder = batch.Events.Where(e => e.Kind == BattleEventKind.UnitDied).Select(e => e.TargetEntityId).ToArray();
            var slotOrder = batch.Events.Where(e => e.Kind == BattleEventKind.SlotReleased).Select(e => e.TargetEntityId).ToArray();

            CollectionAssert.AreEqual(expectedOrder, dmgOrder, "광역 피해 적용 순서 = 등장 순서");
            CollectionAssert.AreEqual(expectedOrder, deathOrder, "동시 사망 확정 순서 = 등장 순서");
            CollectionAssert.AreEqual(expectedOrder, slotOrder, "칸 해제 순서 = 사망 확정 순서");

            // 모든 DamageApplied가 첫 UnitDied보다 앞서야 한다 (`RD05-W04`)
            int lastDmgSeq = batch.Events.Last(e => e.Kind == BattleEventKind.DamageApplied).Sequence;
            int firstDeathSeq = batch.Events.First(e => e.Kind == BattleEventKind.UnitDied).Sequence;
            Assert.Less(lastDmgSeq, firstDeathSeq);
        }

        [Test]
        public void T5_29_KillEffectRunsBeforeDeathEffect_AndOtherInSpawnOrder()
        {
            var allyEarly = SummonAlly(SlotPosition.Back, hp: 20, atk: 6, def: 0, id: "A_EARLY");
            var allyLate = SummonAlly(SlotPosition.Front, hp: 20, atk: 3, def: 0, id: "A_LATE");
            var enemy = PlaceEnemy(SlotPosition.Front, hp: 5, atk: 1, def: 0, id: "E_DEAD");
            var survivor = PlaceEnemy(SlotPosition.Middle, hp: 30, atk: 1, def: 0, id: "E_SURV");
            var log = new List<string>();

            // 의도적으로 역순 등록: Other(늦은) → Death → Other(빠른) → Kill
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Other, allyLate, (c, info) =>
                ReferenceEquals(info.Subject, enemy)
                    ? new EffectAction(BattleActionType.Trigger, "OtherLate", _ => log.Add("other_late")) : null);
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, enemy, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "DeathEffect", _ => log.Add("death")));
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Other, allyEarly, (c, info) =>
                ReferenceEquals(info.Subject, enemy)
                    ? new EffectAction(BattleActionType.Trigger, "OtherEarly", _ => log.Add("other_early")) : null);
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Kill, allyEarly, (c, info) =>
                ReferenceEquals(info.Subject, enemy)
                    ? new EffectAction(BattleActionType.Trigger, "KillEffect", _ => log.Add("kill")) : null);

            var result = _ctx.TryAttack(allyEarly, enemy);

            Assert.IsTrue(result.Accepted);
            Assert.IsFalse(survivor.IsDead);
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(result.Events).IsValid);
            CollectionAssert.AreEqual(
                new[] { "kill", "death", "other_early", "other_late" },
                log,
                "동일 사망에서 Kill → Death → Other(등장 순서)로 실행되어야 한다");
        }

        [Test]
        public void T5_31_DeathEffectReadsDeathRecordSnapshotAfterSlotRemoval()
        {
            var ally = SummonAlly(SlotPosition.Middle, hp: 4, atk: 5, def: 0, id: "A_SNAP");
            ally.Attack.AdditiveModifier += 3; // 사망 직전 유효 ATK = 8
            ally.Statuses.Apply(StatusType.Burn, 2, _ctx);
            ally.Statuses.Apply(StatusType.Weak, 1, _ctx);

            var enemy = PlaceEnemy(SlotPosition.Front, hp: 20, atk: 6, def: 0, id: "E_KILLER");
            DeathRecord observedRecord = null;
            SlotPosition? fieldPosDuringEffect = SlotPosition.Middle;
            bool inAlliesDuringEffect = true;

            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, ally, (c, info) =>
            {
                var rec = info.DeathRecord;
                return new EffectAction(BattleActionType.Trigger, "DeathSnapshotDamage", x =>
                {
                    observedRecord = rec;
                    fieldPosDuringEffect = x.Field.PositionOf(ally);
                    inAlliesDuringEffect = x.Allies.Contains(ally);
                    // 사망 기록의 사망 직전 ATK(8)를 사용해 적에게 고정 피해 적용
                    x.Queue.EnqueueMain(new DamageAction
                    {
                        Source = ally,
                        Target = enemy,
                        BaseDamage = rec.AttackAtDeath,
                        IsStatusTick = true,
                        EventSource = BattleEventSource.Trigger
                    });
                });
            });

            var batch = _ctx.ExecuteJudgment(
                new JudgmentInputRecord("EnemyKillsAllyWithDeathSnapshot", enemy.EntityId, ally.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction
                {
                    Source = enemy,
                    Target = ally,
                    BaseDamage = 10,
                    EventSource = BattleEventSource.EnemyAction
                }));

            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(batch).IsValid);
            Assert.IsNotNull(observedRecord);
            Assert.IsNull(fieldPosDuringEffect, "사망 효과 실행 시점에 개체는 이미 칸에서 빠져 있다");
            Assert.IsFalse(inAlliesDuringEffect, "사망 효과 실행 시점에 개체는 전장 목록에 없다");
            Assert.AreEqual(8, observedRecord.AttackAtDeath, "사망 직전 버프 포함 ATK 스냅샷");
            Assert.AreEqual(4, observedRecord.MaxHpAtDeath);
            Assert.AreEqual(2, observedRecord.StatusStacksAtDeath(StatusType.Burn));
            Assert.AreEqual(1, observedRecord.StatusStacksAtDeath(StatusType.Weak));
            Assert.AreEqual(SlotPosition.Middle, observedRecord.SlotAtDeath);
            Assert.AreEqual(enemy.EntityId, observedRecord.KillerEntityId);
            Assert.AreEqual(DeathKind.Damage, observedRecord.Kind);
            Assert.AreEqual(12, enemy.CurrentHP, "사망 기록 ATK 8이 적에게 정확히 적용되어야 한다");
        }

        [Test]
        public void T5_51_MutualLethalDamage_DeadKillerStillFiresKillEffectFromDeathRecord()
        {
            var attacker = SummonAlly(SlotPosition.Front, hp: 3, atk: 5, def: 0, id: "A_MUTUAL");
            var enemy = PlaceEnemy(SlotPosition.Front, hp: 5, atk: 4, def: 0, id: "E_MUTUAL");
            var survivor = PlaceEnemy(SlotPosition.Middle, hp: 30, atk: 1, def: 0, id: "E_KEEP");
            bool killEffectRan = false;
            bool onAttackRan = false;
            int? killerGroupId = null;
            int? victimGroupId = null;

            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Kill, attacker, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "MutualKillEffect", x =>
                {
                    killEffectRan = true;
                    victimGroupId = info.DeathRecord?.DamageGroupId;
                    if (attacker.EntityId.HasValue && x.TryGetActiveJuDeathRecord(attacker.EntityId.Value, out var kd))
                        killerGroupId = kd.DamageGroupId;
                    x.Player.CurrentCrystal += 1;
                }));
            _ctx.Triggers.Register(TriggerEventKind.AllyAttacked, TriggerEffectClass.Other, attacker, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "MutualOnAttack", _ => onAttackRan = true));

            int crystalBefore = _ctx.Player.CurrentCrystal;
            var result = _ctx.TryAttack(attacker, enemy);

            Assert.IsTrue(result.Accepted);
            Assert.IsTrue(enemy.IsDead);
            Assert.IsTrue(attacker.IsDead);
            Assert.IsFalse(survivor.IsDead);
            Assert.IsTrue(killEffectRan, "같은 피해 묶음에서 함께 사망한 처치자의 처치 효과는 발동해야 한다 (U05-14 A)");
            Assert.AreEqual(crystalBefore + 1, _ctx.Player.CurrentCrystal);
            Assert.IsNotNull(victimGroupId);
            Assert.AreEqual(victimGroupId, killerGroupId, "처치자와 대상이 동일 DamageGroupId를 공유해야 한다");
            Assert.IsFalse(onAttackRan, "반격으로 사망한 공격자의 공격 시 효과는 취소되어야 한다 (U05-15 A)");

            // 사망 확정 순서: C1(대상 E) → C2(공격자 A)
            var deaths = result.Events.Events.Where(e => e.Kind == BattleEventKind.UnitDied).ToList();
            Assert.AreEqual(2, deaths.Count);
            Assert.AreEqual(enemy.EntityId, deaths[0].TargetEntityId);
            Assert.AreEqual(attacker.EntityId, deaths[1].TargetEntityId);

            // 취소 진단의 원인은 공격자 사망 확정 사건(C2)
            var cancelled = result.Events.Events.Single(e => e.Kind == BattleEventKind.Diagnostic && e.DetailCode == "Cancelled:MutualOnAttack");
            Assert.AreEqual(deaths[1].Sequence, cancelled.CauseSequence);
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(result.Events).IsValid);
        }

        [Test]
        public void T5_58_SameGroupDeadKiller_HealPlayerApplies_SelfBuffEmitsInvalidTarget()
        {
            _ctx.Player.CurrentHP = 25;
            var attacker = SummonAlly(SlotPosition.Front, hp: 3, atk: 5, def: 0, id: "A_SELFBUFF");
            var enemy = PlaceEnemy(SlotPosition.Front, hp: 5, atk: 4, def: 0, id: "E_COUNTER");
            PlaceEnemy(SlotPosition.Middle, hp: 30, atk: 1, def: 0, id: "E_KEEP");

            bool selfAtkApplied = true;
            bool selfShieldApplied = true;

            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Kill, attacker, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "HealPlayerAndSelfBuff", x =>
                {
                    x.Heal(x.Player, 4);
                    selfAtkApplied = x.TryModifyAttack(attacker, 1);
                    selfShieldApplied = attacker.Statuses.Apply(StatusType.Shield, 3, x);
                }));

            var result = _ctx.TryAttack(attacker, enemy);

            Assert.IsTrue(result.Accepted);
            Assert.IsTrue(attacker.IsDead);
            Assert.IsTrue(enemy.IsDead);
            Assert.AreEqual(29, _ctx.Player.CurrentHP, "살아 있는 플레이어 회복은 정상 적용되어야 한다");
            Assert.IsFalse(selfAtkApplied, "사망한 처치자 자신의 ATK 버프는 대상 무효로 거부되어야 한다");
            Assert.IsFalse(selfShieldApplied, "사망한 처치자 자신의 Shield 버프는 대상 무효로 거부되어야 한다");
            Assert.AreEqual(5, attacker.Attack.FinalValue);
            Assert.AreEqual(0, attacker.Shield);

            var events = result.Events.Events;
            Assert.IsTrue(events.Any(e => e.Kind == BattleEventKind.Diagnostic && e.DetailCode == "InvalidTarget:ModifyAttack" && e.TargetEntityId == attacker.EntityId));
            Assert.IsTrue(events.Any(e => e.Kind == BattleEventKind.Diagnostic && e.DetailCode == "InvalidTarget:ApplyStatus:Shield" && e.TargetEntityId == attacker.EntityId));
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(result.Events).IsValid);
        }

        [Test]
        public void T5_59_DeathEffectKillsAnotherEnemy_PreviousGroupDeadKillerRegistersNoKillEffect()
        {
            var ally = SummonAlly(SlotPosition.Front, hp: 4, atk: 5, def: 0, id: "A_DEAD_FIRST");
            var killerEnemy = PlaceEnemy(SlotPosition.Front, hp: 20, atk: 6, def: 0, id: "E_ONE");
            var secondEnemy = PlaceEnemy(SlotPosition.Middle, hp: 3, atk: 1, def: 0, id: "E_TWO");
            int killHandlerCalls = 0;
            int? allyGroup = null;
            int? secondEnemyGroup = null;

            // ally의 사망 효과가 새 피해 묶음으로 secondEnemy를 처치
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, ally, (c, info) =>
            {
                allyGroup = info.DeathRecord?.DamageGroupId;
                return new EffectAction(BattleActionType.Trigger, "DeathExplosion", x =>
                {
                    x.Queue.EnqueueMain(new DamageAction
                    {
                        Source = ally,
                        Target = secondEnemy,
                        BaseDamage = 5,
                        IsStatusTick = true,
                        EventSource = BattleEventSource.Trigger
                    });
                });
            });

            // ally에게 처치 효과가 등록되어 있어도, 이전 묶음에서 이미 죽은 ally가 사망 효과로 처치한 secondEnemy에는 등록 자체를 하지 않는다
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Kill, ally, (c, info) =>
            {
                killHandlerCalls++;
                return new EffectAction(BattleActionType.Trigger, "ForbiddenKillFromPriorGroup", _ => { });
            });

            // secondEnemy 사망 기록의 그룹 ID 관측용 (Other)
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Other, killerEnemy, (c, info) =>
            {
                if (ReferenceEquals(info.Subject, secondEnemy)) secondEnemyGroup = info.DeathRecord?.DamageGroupId;
                return null;
            });

            var batch = _ctx.ExecuteJudgment(
                new JudgmentInputRecord("DeathEffectKillsSecondEnemy", killerEnemy.EntityId, ally.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction
                {
                    Source = killerEnemy,
                    Target = ally,
                    BaseDamage = 10,
                    EventSource = BattleEventSource.EnemyAction
                }));

            Assert.IsTrue(ally.IsDead);
            Assert.IsTrue(secondEnemy.IsDead);
            Assert.IsNotNull(allyGroup);
            Assert.IsNotNull(secondEnemyGroup);
            Assert.AreNotEqual(allyGroup, secondEnemyGroup, "사망 효과 피해는 새 피해 그룹이어야 한다");
            Assert.AreEqual(0, killHandlerCalls, "이전 묶음에서 이미 사망한 처치자의 처치 효과는 등록하지 않는다 (T5-59)");
            Assert.IsFalse(batch.Events.Any(e => e.DetailCode.Contains("ForbiddenKillFromPriorGroup")),
                "등록 자격이 없으므로 실행·취소 사건 모두 없어야 한다");
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(batch).IsValid);
        }

        [Test]
        public void T5_73_TargetingDeadUnitFromDeathRecord_EmitsInvalidTarget_AndDoesNotRevive()
        {
            var ally = SummonAlly(SlotPosition.Front, hp: 5, atk: 5, def: 0, id: "A_VICTIM");
            var enemy = PlaceEnemy(SlotPosition.Front, hp: 20, atk: 6, def: 0, id: "E_HIT");
            var enemy2 = PlaceEnemy(SlotPosition.Middle, hp: 20, atk: 2, def: 0, id: "E_OTHER");

            // ally 사망 후 다른 효과가 사망 기록의 개체(ally)를 대상으로 피해·회복·버프·상태이상을 모두 시도
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Other, enemy2, (c, info) =>
            {
                if (!ReferenceEquals(info.Subject, ally)) return null;
                return new EffectAction(BattleActionType.Trigger, "TargetDeadEntityAllOps", x =>
                {
                    x.Heal(ally, 10);
                    x.TryModifyAttack(ally, 3);
                    ally.Statuses.Apply(StatusType.Shield, 5, x);
                    x.Queue.EnqueueMain(new DamageAction
                    {
                        Source = enemy2,
                        Target = ally,
                        BaseDamage = 4,
                        EventSource = BattleEventSource.Trigger
                    });
                });
            });

            var batch = _ctx.ExecuteJudgment(
                new JudgmentInputRecord("TargetDeadFromDeathRecord", enemy.EntityId, ally.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction
                {
                    Source = enemy,
                    Target = ally,
                    BaseDamage = 10,
                    EventSource = BattleEventSource.EnemyAction
                }));

            Assert.IsTrue(ally.IsDead, "대상 지정으로 부활하지 않는다");
            Assert.IsNull(_ctx.Field.PositionOf(ally));
            Assert.IsFalse(_ctx.Allies.Contains(ally));
            Assert.AreEqual(-5, ally.CurrentHP);
            Assert.AreEqual(5, ally.Attack.FinalValue);
            Assert.AreEqual(0, ally.Shield);

            var diagnostics = batch.Events.Where(e => e.Kind == BattleEventKind.Diagnostic).Select(e => e.DetailCode).ToList();
            CollectionAssert.Contains(diagnostics, "InvalidTarget:Heal");
            CollectionAssert.Contains(diagnostics, "InvalidTarget:ModifyAttack");
            CollectionAssert.Contains(diagnostics, "InvalidTarget:ApplyStatus:Shield");
            CollectionAssert.Contains(diagnostics, "InvalidTarget:Damage");
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(batch).IsValid);
        }

        [Test]
        public void T5_77_NextJuCannotReferencePreviousJuDeathRecords()
        {
            var ally = SummonAlly(SlotPosition.Front, hp: 20, atk: 6, def: 0, id: "A_ALIVE");
            var enemy1 = PlaceEnemy(SlotPosition.Front, hp: 4, atk: 1, def: 0, id: "E_JU1");
            var enemy2 = PlaceEnemy(SlotPosition.Middle, hp: 20, atk: 1, def: 0, id: "E_JU2");
            var enemy1Id = enemy1.EntityId.Value;

            int activeRecordsInsideJu1 = 0;
            bool foundInsideJu1 = false;
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Other, ally, (c, info) =>
            {
                if (!ReferenceEquals(info.Subject, enemy1)) return null;
                return new EffectAction(BattleActionType.Trigger, "InspectJu1DeathRecords", x =>
                {
                    activeRecordsInsideJu1 = x.ActiveJuDeathRecords.Count;
                    foundInsideJu1 = x.TryGetActiveJuDeathRecord(enemy1Id, out _);
                });
            });

            // JU-1: enemy1 사망
            var ju1 = _ctx.TryAttack(ally, enemy1);
            Assert.IsTrue(ju1.Accepted);
            Assert.AreEqual(1, activeRecordsInsideJu1);
            Assert.IsTrue(foundInsideJu1);

            // JU-1 종료 직후: 사망 기록 0건
            Assert.AreEqual(0, _ctx.ActiveJuDeathRecords.Count, "JU 종료 뒤 사망 기록은 즉시 소멸해야 한다 (RD05-X13)");
            Assert.IsFalse(_ctx.TryGetActiveJuDeathRecord(enemy1Id, out _));
            Assert.IsNull(_ctx.FindActiveJuDeathRecord(enemy1Id));

            // JU-2: 이전 JU 사망 기록 참조 시도 → 없음, 이전 JU 사망 개체 출처 취소 시 예외 없이 현재 JU 원인 연결
            int activeRecordsInsideJu2 = -1;
            bool foundInsideJu2 = true;
            var ju2 = _ctx.ExecuteJudgment(
                new JudgmentInputRecord("InspectInNextJu", ally.EntityId, enemy2.EntityId),
                c =>
                {
                    activeRecordsInsideJu2 = c.ActiveJuDeathRecords.Count;
                    foundInsideJu2 = c.TryGetActiveJuDeathRecord(enemy1Id, out _);
                    // 이전 JU에서 사망한 개체를 출처로 갖는 실행 자격 실패 액션도 이전 JU 순번을 잘못 참조하지 않는다
                    c.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "StaleSourceAction", _ => { })
                    {
                        ExecutionQualification = _ => !enemy1.IsDead
                    });
                },
                JudgmentInputKind.Player);

            Assert.AreEqual(0, activeRecordsInsideJu2, "다음 JU에서는 이전 JU 사망 기록이 없어야 한다 (T5-77)");
            Assert.IsFalse(foundInsideJu2);
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(ju2).IsValid);
        }

        // =========================================================================
        // 추가 필수 회귀 14건 (§4.1~§4.4, §5, §6)
        // =========================================================================

        [Test]
        public void AfterKill_KillerDiesInSubsequentDamageGroupBeforeKillTriggerRuns_CancelledWithNewDeathCause()
        {
            // U05-16 A: 묶음 G1에서 ally가 enemy1 처치(ally 생존!) → Kill 트리거 등록.
            // Kill 실행 직전에 앞서 대기 중이던 트리거가 새 피해 묶음 G2로 ally를 사망시킴 → Kill 트리거 취소!
            var a = SummonAlly(SlotPosition.Front, hp: 5, atk: 6, def: 0, id: "A_LATE_DEATH");
            var e1 = PlaceEnemy(SlotPosition.Front, hp: 5, atk: 0, def: 0, id: "E_FIRST_DEAD");
            var e2 = PlaceEnemy(SlotPosition.Middle, hp: 20, atk: 1, def: 0, id: "E_SURV");
            bool killEffectExecuted = false;

            // B1 시점에 Trigger 큐 맨 앞에 들어가는 효과(e2가 a에게 치명 피해 G2) — e1의 DeathAction에서 등록되는 a의 Kill 효과보다 앞에 위치
            _ctx.Triggers.Register(TriggerEventKind.AllyAttacked, TriggerEffectClass.Other, e2, (c, info) =>
                new DamageAction
                {
                    Source = e2,
                    Target = a,
                    BaseDamage = 10,
                    IsStatusTick = true,
                    EventSource = BattleEventSource.Trigger
                });
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Kill, a, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "LateDeadKillerEffect", _ => killEffectExecuted = true));

            var res = _ctx.TryAttack(a, e1);

            Assert.IsTrue(res.Accepted);
            Assert.IsTrue(e1.IsDead);
            Assert.IsTrue(a.IsDead);
            Assert.IsFalse(killEffectExecuted, "처치 후 실행 전에 다른 피해 묶음(G2)에서 사망한 처치자의 처치 효과는 취소되어야 한다 (U05-16 A)");

            var allyDeathEv = res.Events.Events.Single(ev => ev.Kind == BattleEventKind.UnitDied && ev.TargetEntityId == a.EntityId);
            var cancelledEv = res.Events.Events.Single(ev => ev.Kind == BattleEventKind.Diagnostic && ev.DetailCode == "Cancelled:LateDeadKillerEffect");
            Assert.AreEqual(allyDeathEv.Sequence, cancelledEv.CauseSequence, "취소 진단의 원인은 처치자 사망 확정 사건(G2)이어야 한다");
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(res.Events).IsValid);
        }

        [Test]
        public void DeathEffectDamage_CreatesNewDamageGroup_WithIndependentDeathChain()
        {
            var ally = SummonAlly(SlotPosition.Front, hp: 20, atk: 5, def: 0, id: "A1");
            var e1 = PlaceEnemy(SlotPosition.Front, hp: 5, atk: 0, def: 0, id: "E1");
            var e2 = PlaceEnemy(SlotPosition.Middle, hp: 4, atk: 0, def: 0, id: "E2");
            var e3 = PlaceEnemy(SlotPosition.Back, hp: 20, atk: 0, def: 0, id: "E3");
            var groups = new List<(string unitId, int groupId)>();

            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, e1, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "E1DeathSplashesE2", x =>
                {
                    x.Queue.EnqueueMain(new DamageAction
                    {
                        Source = e1,
                        Target = e2,
                        BaseDamage = 5,
                        IsStatusTick = true,
                        EventSource = BattleEventSource.Trigger
                    });
                }));
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Other, ally, (c, info) =>
            {
                if (info.DeathRecord != null) groups.Add((info.Subject.UnitId, info.DeathRecord.DamageGroupId));
                return null;
            });

            var res = _ctx.TryAttack(ally, e1);

            Assert.IsTrue(res.Accepted);
            Assert.IsTrue(e1.IsDead);
            Assert.IsTrue(e2.IsDead);
            Assert.IsFalse(e3.IsDead);
            Assert.AreEqual(2, groups.Count);
            Assert.AreEqual("E1", groups[0].unitId);
            Assert.AreEqual("E2", groups[1].unitId);
            Assert.AreNotEqual(groups[0].groupId, groups[1].groupId);
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(res.Events).IsValid);
        }

        [Test]
        public void DuplicateDeathAction_ForSameUnit_DoesNotDuplicateEventsOrRemovalOrTriggers()
        {
            var ally = SummonAlly(SlotPosition.Front, hp: 20, atk: 5, def: 0, id: "A1");
            var enemy = PlaceEnemy(SlotPosition.Front, hp: 5, atk: 0, def: 0, id: "E_DUP");
            PlaceEnemy(SlotPosition.Middle, hp: 20, atk: 0, def: 0, id: "E_KEEP");
            int triggerRuns = 0;

            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, enemy, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "CountOnce", _ => triggerRuns++));

            var batch = _ctx.ExecuteJudgment(
                new JudgmentInputRecord("DuplicateDeathGuard", ally.EntityId, enemy.EntityId),
                c =>
                {
                    c.Queue.EnqueueMain(new DamageAction { Source = ally, Target = enemy, BaseDamage = 10, IgnoreDefense = true });
                    c.Queue.EnqueueDeath(new DeathAction { Unit = enemy, Killer = ally });
                });

            Assert.AreEqual(1, triggerRuns, "중복 DeathAction이 들어와도 사망 트리거는 1회만 실행된다");
            Assert.AreEqual(1, batch.Events.Count(e => e.Kind == BattleEventKind.UnitDied && e.TargetEntityId == enemy.EntityId));
            Assert.AreEqual(1, batch.Events.Count(e => e.Kind == BattleEventKind.SlotReleased && e.TargetEntityId == enemy.EntityId));
            Assert.AreEqual(1, _ctx.Graveyard.Count(u => ReferenceEquals(u, enemy)));
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(batch).IsValid);
        }

        [Test]
        public void SlotReservation_Q1_ThreeSimultaneousDeaths_ReservesFirstSlotAndProtectsDuringDeathEffects()
        {
            // RD-05 §10.5 PM-02: 일반 전투 Q = 1, 적 E1~E4 배치. 광역으로 E1·E2·E3 동시 사망.
            // E1 칸만 충원 예약(R = 1), E2·E3 칸은 일반 빈 칸(K = 2).
            // E1 사망 효과가 적 3마리 소환 시도 → E2·E3 2칸만 성공, 예약된 E1 칸은 보호되어 사용 불가!
            var ally = SummonAlly(SlotPosition.Front, hp: 20, atk: 5, def: 0, id: "A1");
            var e1 = PlaceEnemy(SlotPosition.Back, hp: 4, atk: 1, def: 0, id: "E1");   // 등장 1번 (Back)
            var e2 = PlaceEnemy(SlotPosition.Front, hp: 4, atk: 1, def: 0, id: "E2");  // 등장 2번 (Front)
            var e3 = PlaceEnemy(SlotPosition.Middle, hp: 4, atk: 1, def: 0, id: "E3"); // 등장 3번 (Middle)
            var e4 = PlaceEnemy(SlotPosition.Extra1, hp: 30, atk: 1, def: 0, id: "E4");
            _ctx.SetPendingEnemyQueueCount(1);

            int placedDuringDeath = 0;
            bool explicitPlaceInReservedSucceeded = true;

            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, e1, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "SummonThreeDuringDeath", x =>
                {
                    Assert.AreEqual(1, x.Field.ReservedEnemySlotCount, "Q=1이므로 첫 해제 칸 E1만 예약되어야 한다");
                    Assert.IsTrue(x.Field.IsEnemySlotReserved(SlotPosition.Back));
                    Assert.IsFalse(x.Field.IsEnemySlotReserved(SlotPosition.Front));
                    Assert.IsFalse(x.Field.IsEnemySlotReserved(SlotPosition.Middle));
                    Assert.AreEqual(2, x.Field.FreeUnreservedEnemySlotCount, "K = 빈 칸 3 - R 1 = 2");

                    // 예약된 E1 칸(Back)에 명시적 배치 시도 → 거부
                    var blocked = new RuntimeEnemy("S_BLOCKED", "ENE_1F_NRM_001", 5, 1, 0, false);
                    explicitPlaceInReservedSucceeded = x.Field.PlaceEnemy(blocked, SlotPosition.Back, x);

                    // 자동 배치로 3마리 소환 시도 → 비예약 2칸(Front, Middle)에만 2마리 성공, 3번째는 거부
                    for (int i = 0; i < 3; i++)
                    {
                        var summoned = new RuntimeEnemy($"S_{i}", "ENE_1F_NRM_001", 5, 1, 0, false);
                        if (x.Field.PlaceEnemy(summoned, null, x)) placedDuringDeath++;
                    }
                }));

            var batch = _ctx.ExecuteJudgment(
                new JudgmentInputRecord("Pm02SlotReservation", ally.EntityId),
                c => c.Queue.EnqueueMain(DamageGroupAction.CreateArea(ally, TeamType.Enemy, baseDamage: 10)),
                JudgmentInputKind.Player);

            Assert.IsFalse(explicitPlaceInReservedSucceeded, "예약된 슬롯에 대한 직접 배치 시도는 거부되어야 한다");
            Assert.AreEqual(2, placedDuringDeath, "비예약 빈 칸 K=2만큼만 소환되고 예약 칸은 침범하지 않는다");
            Assert.IsNull(_ctx.Field.At(TeamType.Enemy, SlotPosition.Back), "예약된 E1 칸은 비어 보호되어야 한다");
            Assert.IsTrue(_ctx.Field.IsEnemySlotReserved(SlotPosition.Back));
            Assert.IsFalse(_ctx.Field.HasFreeEnemySlot, "남은 빈 칸이 예약 칸뿐이면 HasFreeEnemySlot은 false여야 한다");
            Assert.IsFalse(e4.IsDead);

            var slotEvs = batch.Events.Where(e => e.Kind == BattleEventKind.SlotReleased).ToList();
            Assert.AreEqual(3, slotEvs.Count);
            Assert.AreEqual("Enemy:Back;Reserved=True", slotEvs[0].DetailCode);
            Assert.AreEqual("Enemy:Front;Reserved=False", slotEvs[1].DetailCode);
            Assert.AreEqual("Enemy:Middle;Reserved=False", slotEvs[2].DetailCode);
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(batch).IsValid);
        }

        [Test]
        public void SlotReservation_BossBattle_DoesNotReserveEnemySlots()
        {
            var ally = SummonAlly(SlotPosition.Front, hp: 20, atk: 10, def: 0, id: "A1");
            var boss = PlaceEnemy(SlotPosition.Front, hp: 100, atk: 3, def: 0, id: "BOSS", dataId: "ENE_1F_BOS_001", isBoss: true);
            var minion = PlaceEnemy(SlotPosition.Front, hp: 5, atk: 1, def: 0, id: "MINION");
            _ctx.SetPendingEnemyQueueCount(2); // 설령 대기 카운트가 있더라도 보스전은 충원 예약 없음 (`RD05-F06`)

            var res = _ctx.TryAttack(ally, minion);

            Assert.IsTrue(res.Accepted);
            Assert.IsTrue(minion.IsDead);
            Assert.IsFalse(boss.IsDead);
            Assert.AreEqual(0, _ctx.Field.ReservedEnemySlotCount, "보스전에서는 하수인 사망 시 충원 예약을 만들지 않는다");
            var slotEv = res.Events.Events.Single(e => e.Kind == BattleEventKind.SlotReleased && e.TargetEntityId == minion.EntityId);
            Assert.AreEqual("Enemy:Front;Reserved=False", slotEv.DetailCode);
        }

        [Test]
        public void SacrificeDeath_HasNoKiller_FiresDeathAndOther_BlocksKillEffect()
        {
            var victim = SummonAlly(SlotPosition.Front, hp: 10, atk: 4, def: 0, id: "A_SAC");
            var watcher = SummonAlly(SlotPosition.Middle, hp: 10, atk: 4, def: 0, id: "A_WATCH");
            PlaceEnemy(SlotPosition.Front, hp: 20, atk: 1, def: 0, id: "E1");
            var log = new List<string>();
            DeathRecord sacRecord = null;

            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Kill, watcher, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "SacKillForbidden", _ => log.Add("kill")));
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, victim, (c, info) =>
            {
                sacRecord = info.DeathRecord;
                return new EffectAction(BattleActionType.Trigger, "SacDeathEffect", _ => log.Add("death"));
            });
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Other, watcher, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "SacOtherEffect", _ => log.Add("other")));

            var batch = _ctx.ExecuteJudgment(
                new JudgmentInputRecord("SacrificeTest", victim.EntityId),
                c => c.Queue.EnqueueMain(new SacrificeAction { Target = victim }), // 효과 희생 Main (RD08-S01·S11)
                JudgmentInputKind.Player);

            Assert.IsTrue(victim.IsDead);
            Assert.IsNotNull(sacRecord);
            Assert.AreEqual(DeathKind.Sacrifice, sacRecord.Kind);
            Assert.IsNull(sacRecord.KillerEntityId, "희생 사망 기록의 처치자는 비어 있어야 한다 (RD08-D01)");
            CollectionAssert.AreEqual(new[] { "death", "other" }, log, "희생은 처치 효과 없이 사망·아군 사망 효과만 발동한다");
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(batch).IsValid);
        }

        [Test]
        public void ReviveAndReDeath_ResetsDeathState_IssuesNewEntityId_AndLinksNewDeathCause()
        {
            // 대천사(HOL_MON_012) 자가 부활 → 새 EntityId 발급 → 다음 JU에서 재사망 시 새 사망 기록 및 원인 연결
            var angel = SummonAlly(SlotPosition.Back, hp: 5, atk: 4, def: 0, id: "ANGEL", dataId: "HOL_MON_012");
            var enemy = PlaceEnemy(SlotPosition.Front, hp: 30, atk: 6, def: 0, id: "E_BIG");
            var firstId = angel.EntityId.Value;

            // JU-1: 첫 사망 + 대천사 자가 부활
            var ju1 = _ctx.ExecuteJudgment(
                new JudgmentInputRecord("KillAngelOnce", enemy.EntityId, angel.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction
                {
                    Source = enemy,
                    Target = angel,
                    BaseDamage = 10,
                    EventSource = BattleEventSource.EnemyAction
                }));

            // IMP-024B: 부활은 사망 개체를 되살리지 않고 같은 카드의 새 개체를 놓는다 (RD08-Z03). 기존 목적은 새 개체(revived)로 검증한다.
            Assert.IsTrue(angel.IsDead, "사망 개체는 되살리지 않는다 (RD08-Z03)");
            var revived = _ctx.Allies.Single(a => !a.IsDead && ReferenceEquals(a.SourceCard, angel.SourceCard));
            Assert.AreEqual(5, revived.CurrentHP);
            Assert.AreNotEqual(firstId, revived.EntityId.Value, "부활 개체는 새 BattleEntityId를 발급받아야 한다 (RD05-X14)");
            var secondId = revived.EntityId.Value;
            Assert.AreEqual(0, _ctx.ActiveJuDeathRecords.Count, "JU-1 종료 후 이전 사망 기록은 비워져야 한다");
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(ju1).IsValid);

            // JU-2: 재사망 + 출처 사망 취소 진단이 JU-2의 새 사망 확정 사건과 연결됨
            _ctx.Triggers.Register(TriggerEventKind.EnemyAttackHit, TriggerEffectClass.Other, revived, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "AngelOnHitAfterRevive", _ => { }));

            var ju2 = _ctx.ExecuteJudgment(
                new JudgmentInputRecord("KillAngelTwice", enemy.EntityId, revived.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction
                {
                    Source = enemy,
                    Target = revived,
                    BaseDamage = 10,
                    IsDirectAttack = true,
                    EventSource = BattleEventSource.DirectAttack
                }));

            Assert.IsTrue(revived.IsDead);
            var secondDeathEv = ju2.Events.Single(e => e.Kind == BattleEventKind.UnitDied && e.TargetEntityId == secondId);
            var cancelledEv = ju2.Events.Single(e => e.Kind == BattleEventKind.Diagnostic && e.DetailCode == "Cancelled:AngelOnHitAfterRevive");
            Assert.AreEqual(secondDeathEv.Sequence, cancelledEv.CauseSequence, "재사망 취소 진단은 JU-2의 새 사망 확정 사건과 연결되어야 한다");
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(ju2).IsValid);
        }

        [Test]
        public void SameJu_DeathReviveAndReDeath_TracksDistinctEntityDeathRecords()
        {
            var angel = SummonAlly(SlotPosition.Front, hp: 5, atk: 2, def: 0, id: "ANGEL_SAME_JU", dataId: "HOL_MON_012");
            var enemy = PlaceEnemy(SlotPosition.Front, hp: 30, atk: 6, def: 0, id: "E_DOUBLE");
            var firstId = angel.EntityId.Value;
            int recordedCountAtEndOfJu = 0;
            BattleEntityId? secondIdCaptured = null;

            var batch = _ctx.ExecuteJudgment(
                new JudgmentInputRecord("SameJuDoubleKillAngel", enemy.EntityId, angel.EntityId),
                c =>
                {
                    // Main 1: 첫 사망 → Death → 대천사 자가 부활 (Trigger)
                    c.Queue.EnqueueMain(new DamageAction
                    {
                        Source = enemy,
                        Target = angel,
                        BaseDamage = 10,
                        EventSource = BattleEventSource.EnemyAction
                    });
                    // Main 2: 부활한 대천사(같은 카드의 새 개체, IMP-024B RD08-Z03)를 같은 JU 안에서 다시 처치
                    c.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "KillRevivedAngel", x =>
                    {
                        var revivedNow = x.Allies.Single(a => !a.IsDead && ReferenceEquals(a.SourceCard, angel.SourceCard));
                        secondIdCaptured = revivedNow.EntityId;
                        x.Queue.EnqueueMain(new DamageAction
                        {
                            Source = enemy,
                            Target = revivedNow,
                            BaseDamage = 10,
                            EventSource = BattleEventSource.EnemyAction
                        });
                        // 재처치 Main 뒤에서 JU 끝 사망 기록을 본다
                        x.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "SnapshotDeathRecords", y =>
                        {
                            recordedCountAtEndOfJu = y.ActiveJuDeathRecords.Count;
                        }));
                    }));
                });

            Assert.IsTrue(angel.IsDead);
            Assert.IsFalse(_ctx.Allies.Any(a => !a.IsDead && ReferenceEquals(a.SourceCard, angel.SourceCard)), "부활 개체도 재사망");
            Assert.IsNotNull(secondIdCaptured);
            Assert.AreNotEqual(firstId, secondIdCaptured.Value);
            Assert.AreEqual(2, recordedCountAtEndOfJu, "같은 JU 안에서 부활 후 재사망하면 서로 다른 EntityId로 2건의 사망 기록이 남는다");
            Assert.AreEqual(0, _ctx.ActiveJuDeathRecords.Count, "JU 종료 후 모두 소멸한다");
            Assert.AreEqual(2, batch.Events.Count(e => e.Kind == BattleEventKind.UnitDied));
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(batch).IsValid);
        }

        [Test]
        public void Legacy_EnemyPassiveOnKill_RespectsKillOrder_AndInvalidTargetWhenDeadInSameGroup()
        {
            var kitId = "ENE_TEST_PASSIVE_KILL";
            _ctx.EnemyKits.Add(kitId, new EnemyActionDef
            {
                ActionId = "PASSIVE_HEAL",
                Condition = "Passive:OnKill",
                ActionType = "Heal",
                Value = 5
            });

            // 케이스 1: 생존 상태에서 처치 → Death 효과보다 먼저(Kill 단계) 회복 적용
            var ally1 = SummonAlly(SlotPosition.Front, hp: 4, atk: 2, def: 0, id: "A_V1");
            var enemy1 = PlaceEnemy(SlotPosition.Front, hp: 20, atk: 6, def: 0, id: "E_PASS1", dataId: kitId);
            enemy1.CurrentHP = 10;
            int enemyHpDuringAllyDeathEffect = 0;

            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, ally1, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "ObserveHpAtDeathEffect", _ => enemyHpDuringAllyDeathEffect = enemy1.CurrentHP));

            var batch1 = _ctx.ExecuteJudgment(
                new JudgmentInputRecord("EnemyPassiveOnKillAlive", enemy1.EntityId, ally1.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction
                {
                    Source = enemy1,
                    Target = ally1,
                    BaseDamage = 6,
                    EventSource = BattleEventSource.EnemyAction
                }));

            Assert.AreEqual(15, enemy1.CurrentHP, "생존 처치자는 Passive:OnKill 회복을 받아야 한다");
            Assert.AreEqual(15, enemyHpDuringAllyDeathEffect, "Passive:OnKill(Kill)이 Death 효과보다 먼저 실행되어야 한다");
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(batch1).IsValid);

            // 케이스 2: 상호 피해로 적 자신도 같은 묶음에서 사망 → Heal은 InvalidTarget:Heal로 무효화
            var ally2 = SummonAlly(SlotPosition.Middle, hp: 4, atk: 20, def: 0, id: "A_V2");
            var enemy2 = PlaceEnemy(SlotPosition.Middle, hp: 10, atk: 6, def: 0, id: "E_PASS2", dataId: kitId);
            PlaceEnemy(SlotPosition.Back, hp: 30, atk: 1, def: 0, id: "E_KEEP");

            var batch2 = _ctx.ExecuteJudgment(
                new JudgmentInputRecord("EnemyPassiveOnKillMutualDeath", enemy2.EntityId, ally2.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction
                {
                    Source = enemy2,
                    Target = ally2,
                    BaseDamage = 6,
                    IsDirectAttack = true,
                    EventSource = BattleEventSource.DirectAttack
                }));

            Assert.IsTrue(ally2.IsDead);
            Assert.IsTrue(enemy2.IsDead);
            Assert.LessOrEqual(enemy2.CurrentHP, 0, "같은 묶음에서 사망한 적에게 Passive:OnKill 회복이 적용되면 안 된다");
            Assert.IsTrue(batch2.Events.Any(e => e.Kind == BattleEventKind.Diagnostic && e.DetailCode == "InvalidTarget:Heal" && e.TargetEntityId == enemy2.EntityId));
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(batch2).IsValid);
        }

        [Test]
        public void Legacy_RottenKnight_NEC_MON_010_FiresOnMutualDeathAndCounterKill_CancelledOnLaterDeath()
        {
            // 1) 상호 치명 피해로 적과 함께 사망해도 처치 효과 발동 (`T5-51`)
            var knight1 = SummonAlly(SlotPosition.Front, hp: 3, atk: 7, def: 0, id: "KN1", dataId: "NEC_MON_010");
            var enemy1 = PlaceEnemy(SlotPosition.Front, hp: 7, atk: 4, def: 0, id: "E1");
            PlaceEnemy(SlotPosition.Middle, hp: 30, atk: 1, def: 0, id: "E_KEEP");

            var r1 = _ctx.TryAttack(knight1, enemy1);
            Assert.IsTrue(r1.Accepted);
            Assert.IsTrue(knight1.IsDead);
            Assert.IsTrue(enemy1.IsDead);
            Assert.AreEqual(1, _ctx.Player.NextTurnCrystal, "NEC_MON_010이 상호 피해로 함께 사망해도 처치 효과가 발동해야 한다");

            // 2) 반격으로 적 처치 시에도 처치 효과 발동 (`T5-18`)
            var knight2 = SummonAlly(SlotPosition.Middle, hp: 20, atk: 7, def: 0, id: "KN2", dataId: "NEC_MON_010");
            var enemy2 = PlaceEnemy(SlotPosition.Back, hp: 6, atk: 2, def: 0, id: "E2");
            var b2 = _ctx.ExecuteJudgment(
                new JudgmentInputRecord("RottenKnightCounterKill", enemy2.EntityId, knight2.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction
                {
                    Source = enemy2,
                    Target = knight2,
                    BaseDamage = 2,
                    IsDirectAttack = true,
                    EventSource = BattleEventSource.DirectAttack
                }));

            Assert.IsTrue(enemy2.IsDead);
            Assert.IsFalse(knight2.IsDead);
            Assert.AreEqual(2, _ctx.Player.NextTurnCrystal, "반격 처치에서도 NEC_MON_010 처치 효과가 발동해야 한다");
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(b2).IsValid);
        }

        [Test]
        public void Legacy_BEA_SKL_004_PredatorPack_Regression_KillsSecondEnemyInNewDamageGroup()
        {
            var wolf = SummonAlly(SlotPosition.Front, hp: 15, atk: 6, def: 0, id: "WOLF", dataId: "BEA_MON_001");
            var e1 = PlaceEnemy(SlotPosition.Front, hp: 5, atk: 0, def: 0, id: "E1");
            var e2 = PlaceEnemy(SlotPosition.Middle, hp: 3, atk: 0, def: 0, id: "E2");
            var e3 = PlaceEnemy(SlotPosition.Back, hp: 30, atk: 0, def: 0, id: "E3");

            // BEA_SKL_004 발동 (손패에 추가 후 사용)
            var card = _ctx.Cards.Get("BEA_SKL_004").CreateCard(_ctx.Player.Deck.NextInstanceId(), upgraded: false);
            _ctx.Player.Deck.AddToHand(card);
            _ctx.Player.CurrentCrystal = 10;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(card, null));
            _ctx.Queue.Process();

            var res = _ctx.TryAttack(wolf, e1);

            Assert.IsTrue(res.Accepted);
            Assert.IsTrue(e1.IsDead);
            Assert.IsTrue(e2.IsDead || e3.CurrentHP < 30, "BEA_SKL_004 처치 추가 피해가 살아 있는 적에게 적용되어야 한다");
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(res.Events).IsValid);
        }

        [Test]
        public void Legacy_ELE_MON_003_DeathBurn_UsesDeathRecordSlotAfterSlotRelease()
        {
            var ember = SummonAlly(SlotPosition.Middle, hp: 4, atk: 2, def: 0, id: "EMBER", dataId: "ELE_MON_003");
            var enemyAdj = PlaceEnemy(SlotPosition.Front, hp: 20, atk: 6, def: 0, id: "E_ADJ");
            var enemyFar = PlaceEnemy(SlotPosition.Extra1, hp: 20, atk: 1, def: 0, id: "E_FAR");

            var batch = _ctx.ExecuteJudgment(
                new JudgmentInputRecord("KillEmber", enemyAdj.EntityId, ember.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction
                {
                    Source = enemyAdj,
                    Target = ember,
                    BaseDamage = 10,
                    EventSource = BattleEventSource.EnemyAction
                }));

            Assert.IsTrue(ember.IsDead);
            Assert.IsNull(_ctx.Field.PositionOf(ember));
            Assert.Greater(enemyAdj.Statuses.Stacks(StatusType.Burn), 0, "칸에서 빠진 뒤에도 사망 직전 슬롯(Middle) 기준 인접 적(Front)에게 Burn이 적용되어야 한다");
            Assert.AreEqual(0, enemyFar.Statuses.Stacks(StatusType.Burn), "거리 2 이상인 Extra1 적에게는 적용되지 않는다");
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(batch).IsValid);
        }

        [Test]
        public void Legacy_NEC_MON_005_WraithRage_CancelledWhenWatcherDiesBeforeTriggerRuns()
        {
            var victim = SummonAlly(SlotPosition.Front, hp: 4, atk: 2, def: 0, id: "A_VIC");
            var wraith = SummonAlly(SlotPosition.Middle, hp: 4, atk: 3, def: 0, id: "WRAITH", dataId: "NEC_MON_005");
            var enemy = PlaceEnemy(SlotPosition.Front, hp: 20, atk: 6, def: 0, id: "E_HIT");

            // victim의 사망 효과(Death)가 wraith에게 치명 피해 → WraithRage(Other/UnitDied) 실행 전에 wraith가 사망
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, victim, (c, info) =>
                new DamageAction
                {
                    Source = enemy,
                    Target = wraith,
                    BaseDamage = 10,
                    IsStatusTick = true,
                    EventSource = BattleEventSource.Trigger
                });

            var batch = _ctx.ExecuteJudgment(
                new JudgmentInputRecord("WraithDiesBeforeRage", enemy.EntityId, victim.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction
                {
                    Source = enemy,
                    Target = victim,
                    BaseDamage = 10,
                    EventSource = BattleEventSource.EnemyAction
                }));

            Assert.IsTrue(victim.IsDead);
            Assert.IsTrue(wraith.IsDead);
            Assert.AreEqual(0, wraith.GrowthStacks, "실행 전에 사망한 NEC_MON_005의 WraithRage는 취소되어야 한다");
            Assert.AreEqual(3, wraith.Attack.FinalValue);
            var wraithDeathEv = batch.Events.Single(e => e.Kind == BattleEventKind.UnitDied && e.TargetEntityId == wraith.EntityId);
            var cancelled = batch.Events.Single(e => e.Kind == BattleEventKind.Diagnostic && e.DetailCode == "Cancelled:WraithRage");
            Assert.AreEqual(wraithDeathEv.Sequence, cancelled.CauseSequence);
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(batch).IsValid);
        }

        [Test]
        public void SessionClose_ClearsDeathRecordsAndSlotReservations_AndSafetyLimitsIntact()
        {
            // 1) 세션 종료 시 예약 슬롯 및 사망 기록 완전 정리
            var ally = SummonAlly(SlotPosition.Front, hp: 20, atk: 10, def: 0, id: "A1");
            var e1 = PlaceEnemy(SlotPosition.Front, hp: 4, atk: 0, def: 0, id: "E1");
            PlaceEnemy(SlotPosition.Middle, hp: 20, atk: 0, def: 0, id: "E2");
            _ctx.SetPendingEnemyQueueCount(2);

            _ctx.TryAttack(ally, e1);
            Assert.AreEqual(1, _ctx.Field.ReservedEnemySlotCount);
            Assert.AreEqual(0, _ctx.ActiveJuDeathRecords.Count);

            _ctx.CloseSession();
            Assert.AreEqual(0, _ctx.Field.ReservedEnemySlotCount, "세션 종료 시 적 슬롯 예약이 정리되어야 한다");
            Assert.AreEqual(0, _ctx.ActiveJuDeathRecords.Count);

            // 2) 무한 사망 연쇄 트리거 깊이 한도(MaxTriggerDepth=32) 비상 중단 계약 유지
            var ctxLoop = new BattleContext(2026016);
            ctxLoop.Cards = _ctx.Cards;
            ctxLoop.Player = new RuntimePlayer("PL", 40, new RuntimeDeck(new RuntimeCard[0], ctxLoop.Random, shuffle: false));
            ctxLoop.StartPlayerTurn();
            var loopAlly = new RuntimeMonster("AL", "NEC_MON_001", 20, 5, 0, null) { SpawnRound = 0 };
            ctxLoop.Field.TrySummonAlly(loopAlly, SlotPosition.Front, ctxLoop);
            ctxLoop.Queue.Process();
            var loopEnemy = new RuntimeEnemy("EL", "ENE_1F_NRM_001", 5, 0, 0, false) { SpawnRound = 0 };
            ctxLoop.Field.PlaceEnemy(loopEnemy, SlotPosition.Front, ctxLoop);

            void EnqueueSelfChaining(BattleContext c)
            {
                c.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "ChainStep", EnqueueSelfChaining));
            }
            ctxLoop.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, loopEnemy, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "StartChain", EnqueueSelfChaining));

            var emBatch = ctxLoop.ExecuteJudgment(
                new JudgmentInputRecord("DepthLimitFromDeath", loopAlly.EntityId, loopEnemy.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction
                {
                    Source = loopAlly,
                    Target = loopEnemy,
                    BaseDamage = 10,
                    EventSource = BattleEventSource.Skill
                }));

            Assert.IsTrue(ctxLoop.Queue.EmergencyStopped);
            Assert.AreEqual(JudgmentResultCode.EmergencyStopped, emBatch.ResultCode);
            Assert.AreEqual(BattleOutcome.EmergencyStopped, ctxLoop.Outcome);
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(emBatch).IsValid);
        }

        // =========================================================================
        // PM 집중 검수 보완 FIX-014-01 ~ FIX-014-04 검증 테스트 (9건)
        // =========================================================================

        [Test]
        public void Fix014_01_EnemyAndBossAoE_AppliesAllHitsBeforeAnyDeathConfirmationInSpawnOrder()
        {
            // 슬롯 순서(Front=0, Middle=1, Back=2)와 다르게 배치하여 등장 순서(EntityId.Sequence) + 플레이어 본체 마지막 검증
            var allyFirst = SummonAlly(SlotPosition.Back, hp: 3, atk: 2, def: 0, id: "A_FIRST");
            var allySecond = SummonAlly(SlotPosition.Front, hp: 3, atk: 2, def: 0, id: "A_SECOND");
            var boss = PlaceEnemy(SlotPosition.Front, hp: 80, atk: 5, def: 0, id: "BOSS_AOE", dataId: "ENE_1F_BOS_001", isBoss: true);
            _ctx.Player.CurrentHP = 3; // 아군 2명 + 플레이어 동시 치명 피해 (`RD05-W06`)

            var batch = _ctx.ExecuteJudgment(
                new JudgmentInputRecord("BossAoEDamageGroup", boss.EntityId),
                c => EnemyAi.Execute(c, boss, new EnemyActionDef { ActionType = "AoE", Value = 5, Target = "All" }));

            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(batch).IsValid);
            var dmgEvents = batch.Events.Where(e => e.Kind == BattleEventKind.DamageApplied).ToList();
            var deathEvents = batch.Events.Where(e => e.Kind == BattleEventKind.UnitDied).ToList();

            Assert.AreEqual(3, dmgEvents.Count);
            CollectionAssert.AreEqual(
                new[] { allyFirst.EntityId, allySecond.EntityId, _ctx.Player.EntityId },
                dmgEvents.Select(e => e.TargetEntityId).ToArray(),
                "적/보스 광역은 등장 순서대로 적용하고 플레이어 본체를 마지막에 둔다 (RD05-W03)");
            Assert.AreEqual(3, deathEvents.Count);
            CollectionAssert.AreEqual(
                new[] { allyFirst.EntityId, allySecond.EntityId, _ctx.Player.EntityId },
                deathEvents.Select(e => e.TargetEntityId).ToArray(),
                "광역 동시 사망 확정은 피해 적용 순서(= 등장 순서, 플레이어 마지막)와 일치해야 한다 (RD05-X05)");
            Assert.Less(
                dmgEvents.Last().Sequence,
                deathEvents.First().Sequence,
                "광역 대상 전원에게 피해를 모두 적용한 뒤 첫 사망 확정이 일어나야 한다 (RD05-W04)");
            Assert.AreEqual(JudgmentResultCode.BattleEndedDefeat, batch.ResultCode);
        }

        [Test]
        public void Fix014_01_CardAoE_ELE_ACT_002_AppliesAllHitsBeforeDeathsInSpawnOrder()
        {
            var eFirst = PlaceEnemy(SlotPosition.Back, hp: 4, atk: 1, def: 0, id: "E_C1");
            var eSecond = PlaceEnemy(SlotPosition.Front, hp: 4, atk: 1, def: 0, id: "E_C2");
            var eThird = PlaceEnemy(SlotPosition.Middle, hp: 4, atk: 1, def: 0, id: "E_C3");

            var card = _ctx.Cards.Get("ELE_ACT_002").CreateCard(_ctx.Player.Deck.NextInstanceId(), upgraded: false);
            _ctx.Player.Deck.PlaceOnTop(new[] { card });
            _ctx.Player.Deck.AddToHand(card);
            _ctx.Player.CurrentCrystal = 10;

            var batch = _ctx.ExecuteJudgment(
                new JudgmentInputRecord("PlayEleAct002", _ctx.Player.EntityId, cardInstanceId: card.InstanceId),
                c => Assert.AreEqual(PlayResult.Ok, c.PlayCard(card, null)),
                JudgmentInputKind.Player);

            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(batch).IsValid);
            var dmgEvents = batch.Events.Where(e => e.Kind == BattleEventKind.DamageApplied).ToList();
            var deathEvents = batch.Events.Where(e => e.Kind == BattleEventKind.UnitDied).ToList();

            var expected = new[] { eFirst.EntityId, eSecond.EntityId, eThird.EntityId };
            CollectionAssert.AreEqual(expected, dmgEvents.Select(e => e.TargetEntityId).ToArray());
            CollectionAssert.AreEqual(expected, deathEvents.Select(e => e.TargetEntityId).ToArray());
            Assert.Less(dmgEvents.Last().Sequence, deathEvents.First().Sequence,
                "ELE_ACT_002 광역은 모든 대상 피해 적용 후 사망 확정을 시작해야 한다");
        }

        [Test]
        public void Fix014_01_MonsterAoE_HOL_MON_011_AppliesAllHitsBeforeDeathsInSpawnOrder()
        {
            var paladin = SummonAlly(SlotPosition.Front, hp: 20, atk: 8, def: 0, id: "HOL11", dataId: "HOL_MON_011");
            var eFirst = PlaceEnemy(SlotPosition.Back, hp: 5, atk: 1, def: 0, id: "E_H1");
            var eSecond = PlaceEnemy(SlotPosition.Front, hp: 5, atk: 1, def: 0, id: "E_H2");
            var eThird = PlaceEnemy(SlotPosition.Middle, hp: 5, atk: 1, def: 0, id: "E_H3");

            var res = _ctx.TryAttack(paladin, eSecond);

            Assert.IsTrue(res.Accepted);
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(res.Events).IsValid);
            var dmgEvents = res.Events.Events.Where(e => e.Kind == BattleEventKind.DamageApplied).ToList();
            var deathEvents = res.Events.Events.Where(e => e.Kind == BattleEventKind.UnitDied).ToList();

            var expected = new[] { eFirst.EntityId, eSecond.EntityId, eThird.EntityId };
            CollectionAssert.AreEqual(expected, dmgEvents.Select(e => e.TargetEntityId).ToArray());
            CollectionAssert.AreEqual(expected, deathEvents.Select(e => e.TargetEntityId).ToArray());
            Assert.Less(dmgEvents.Last().Sequence, deathEvents.First().Sequence,
                "HOL_MON_011 광역 공격도 모든 대상 피해 적용 뒤 사망 확정을 수행해야 한다");
        }

        [Test]
        public void Fix014_01_SequentialMultiHit_BEA_SKL_002_RemainsSeparateDamageGroups()
        {
            SummonAlly(SlotPosition.Front, hp: 15, atk: 4, def: 0, id: "B1", dataId: "BEA_MON_001");
            SummonAlly(SlotPosition.Middle, hp: 15, atk: 4, def: 0, id: "B2", dataId: "BEA_MON_001");
            var target = PlaceEnemy(SlotPosition.Front, hp: 3, atk: 1, def: 0, id: "E_MULTI");
            PlaceEnemy(SlotPosition.Middle, hp: 30, atk: 1, def: 0, id: "E_KEEP");

            var card = _ctx.Cards.Get("BEA_SKL_002").CreateCard(_ctx.Player.Deck.NextInstanceId(), upgraded: false);
            _ctx.Player.Deck.PlaceOnTop(new[] { card });
            _ctx.Player.Deck.AddToHand(card);
            _ctx.Player.CurrentCrystal = 10;

            var batch = _ctx.ExecuteJudgment(
                new JudgmentInputRecord("PlayBeaSkl002", _ctx.Player.EntityId, target.EntityId, card.InstanceId),
                c => Assert.AreEqual(PlayResult.Ok, c.PlayCard(card, target)),
                JudgmentInputKind.Player);

            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(batch).IsValid);
            // 연속 다중 타격은 별도 Main 묶음: 1타로 사망 확정 후 2타는 대상 무효 진단 (`RD05-F13`)
            var dmgEvents = batch.Events.Where(e => e.Kind == BattleEventKind.DamageApplied).ToList();
            var deathEvents = batch.Events.Where(e => e.Kind == BattleEventKind.UnitDied).ToList();
            var invalidEvents = batch.Events.Where(e => e.Kind == BattleEventKind.Diagnostic && e.DetailCode == "InvalidTarget:Damage").ToList();
            Assert.AreEqual(1, dmgEvents.Count);
            Assert.AreEqual(1, deathEvents.Count);
            Assert.AreEqual(1, invalidEvents.Count);
            Assert.Less(deathEvents[0].Sequence, invalidEvents[0].Sequence);
        }

        [Test]
        public void Fix014_02_LegacyDeathEffectRunsBeforeNewOther_AndDeathCrownDoesNotMutateBeforeKillOrDeath()
        {
            // REL_LEG_001(죽음의 왕관) + ELE_MON_003(레거시 DeathBurn) + 신규 Kill + 신규 Other 혼합 검증
            _ctx.Relics.Add("REL_LEG_001");
            RelicEffects.Attach(_ctx);

            var ember = SummonAlly(SlotPosition.Middle, hp: 4, atk: 2, def: 0, id: "EMBER_ORD", dataId: "ELE_MON_003");
            var watcher = SummonAlly(SlotPosition.Front, hp: 20, atk: 3, def: 0, id: "A_WATCH");
            var enemy = PlaceEnemy(SlotPosition.Middle, hp: 20, atk: 6, def: 0, id: "E_KILLER");

            var execOrder = new List<string>();
            int enemyBurnWhenKillRan = -1;
            int enemyBurnWhenOtherRan = -1;
            int crownWhenKillRan = -1;
            int crownWhenNewDeathRan = -1;

            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Kill, enemy, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "NewKill", _ =>
                {
                    execOrder.Add("kill");
                    enemyBurnWhenKillRan = enemy.Statuses.Stacks(StatusType.Burn);
                    crownWhenKillRan = c.Relics.Contains("REL_LEG_001") ? c.Player.CurrentCrystal : -1;
                }));
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, ember, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "NewDeath", _ =>
                {
                    execOrder.Add("new_death");
                    // REL_LEG_001이 동기적으로 먼저 PendingDeathCrownDamage를 올리지 않아야 함을
                    // 이후 커맨드 공격 피해 또는 실행 사건 순서로 검증
                    crownWhenNewDeathRan = 0;
                }));
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Other, watcher, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "NewOther", _ =>
                {
                    execOrder.Add("new_other");
                    // 레거시 Death(ELE_MON_003 DeathBurn)가 신규 Other보다 먼저 실행되었다면 이미 enemy에 Burn > 0
                    enemyBurnWhenOtherRan = enemy.Statuses.Stacks(StatusType.Burn);
                }));

            var batch = _ctx.ExecuteJudgment(
                new JudgmentInputRecord("MixedLegacyAndNewOrder", enemy.EntityId, ember.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction
                {
                    Source = enemy,
                    Target = ember,
                    BaseDamage = 10,
                    EventSource = BattleEventSource.EnemyAction
                }));

            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(batch).IsValid);
            CollectionAssert.AreEqual(new[] { "kill", "new_death", "new_other" }, execOrder);
            Assert.AreEqual(0, enemyBurnWhenKillRan, "Kill 실행 시점에는 아직 DeathBurn이 실행되기 전이어야 한다");
            Assert.Greater(enemyBurnWhenOtherRan, 0, "레거시 사망 효과(DeathBurn)는 신규 Other 효과보다 먼저 실행되어야 한다");
            Assert.AreEqual(0, crownWhenNewDeathRan);

            // 실제 실행 사건 순서 검증: NewKill < NewDeath < DeathBurn < NewOther < DeathCrownCharge
            int seqKill = batch.Events.Single(e => e.Kind == BattleEventKind.ActionExecuted && e.DetailCode == "NewKill").Sequence;
            int seqNewDeath = batch.Events.Single(e => e.Kind == BattleEventKind.ActionExecuted && e.DetailCode == "NewDeath").Sequence;
            int seqDeathBurn = batch.Events.Single(e => e.Kind == BattleEventKind.ActionExecuted && e.DetailCode == "DeathBurn").Sequence;
            int seqNewOther = batch.Events.Single(e => e.Kind == BattleEventKind.ActionExecuted && e.DetailCode == "NewOther").Sequence;
            int seqDeathCrown = batch.Events.Single(e => e.Kind == BattleEventKind.ActionExecuted && e.DetailCode == "DeathCrownCharge").Sequence;

            Assert.Less(seqKill, seqNewDeath);
            Assert.Less(seqNewDeath, seqDeathBurn);
            Assert.Less(seqDeathBurn, seqNewOther);
            Assert.Less(seqNewOther, seqDeathCrown, "REL_LEG_001은 동기 상태 변경 없이 Trigger 큐(Other 뒤)에서 실행되어야 한다");
        }

        [Test]
        public void Fix014_02_ArchangelAndImmortalCandleAndWatchers_ExecuteInOrderAfterKillAndDeath()
        {
            _ctx.Relics.Add("REL_RARE_001");
            RelicEffects.Attach(_ctx);

            // 영혼 추출 드로우용 카드 3장 적재
            var def = _ctx.Cards.Get("NEC_MON_001");
            _ctx.Player.Deck.PlaceOnTop(new[]
            {
                def.CreateCard(_ctx.Player.Deck.NextInstanceId(), false),
                def.CreateCard(_ctx.Player.Deck.NextInstanceId(), false),
                def.CreateCard(_ctx.Player.Deck.NextInstanceId(), false)
            });

            var angel = SummonAlly(SlotPosition.Back, hp: 5, atk: 3, def: 0, id: "ANGEL_ORD", dataId: "HOL_MON_012");
            var enemy = PlaceEnemy(SlotPosition.Front, hp: 20, atk: 8, def: 0, id: "E_ORD");

            // 영혼 추출(NEC_SKL_001) 감시 등록
            var extractCard = _ctx.Cards.Get("NEC_SKL_001").CreateCard(_ctx.Player.Deck.NextInstanceId(), false);
            _ctx.Player.Deck.PlaceOnTop(new[] { extractCard });
            _ctx.Player.Deck.AddToHand(extractCard);
            _ctx.Player.CurrentCrystal = 10;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(extractCard, angel));
            _ctx.Queue.Process();

            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Kill, enemy, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "EnemyKillBeforeRevive", _ => { }));
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, angel, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "AngelDeathBeforeRevive", _ => { }));

            int handBefore = _ctx.Player.Deck.Hand.Count;
            var batch = _ctx.ExecuteJudgment(
                new JudgmentInputRecord("ArchangelOrderCheck", enemy.EntityId, angel.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction
                {
                    Source = enemy,
                    Target = angel,
                    BaseDamage = 10,
                    EventSource = BattleEventSource.EnemyAction
                }));

            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(batch).IsValid);
            // IMP-024B: 부활은 사망 개체를 되살리지 않고 같은 카드의 새 개체를 놓는다 (RD08-Z03). 기존 목적은 새 개체(revived)로 검증한다.
            Assert.IsTrue(angel.IsDead);
            var revived = _ctx.Allies.Single(a => !a.IsDead && ReferenceEquals(a.SourceCard, angel.SourceCard));
            Assert.AreEqual(5, revived.CurrentHP, "대천사가 자가 부활해야 한다");
            Assert.IsFalse(_ctx.RelicUsedThisRun.TryGetValue("REL_RARE_001", out bool used) && used,
                "대천사가 불멸의 양초보다 먼저 부활해 유물 소비를 아껴야 한다");
            Assert.AreEqual(handBefore + 2, _ctx.Player.Deck.Hand.Count, "영혼 추출 드로우 감시 정상 발동");

            int seqKill = batch.Events.Single(e => e.Kind == BattleEventKind.ActionExecuted && e.DetailCode == "EnemyKillBeforeRevive").Sequence;
            int seqDeath = batch.Events.Single(e => e.Kind == BattleEventKind.ActionExecuted && e.DetailCode == "AngelDeathBeforeRevive").Sequence;
            int seqArchangel = batch.Events.Single(e => e.Kind == BattleEventKind.ActionExecuted && e.DetailCode == "ArchangelRevive").Sequence;
            int seqSoulDraw = batch.Events.Single(e => e.Kind == BattleEventKind.ActionExecuted && e.DetailCode == "SoulExtractDraw").Sequence;
            int seqCandle = batch.Events.Single(e => e.Kind == BattleEventKind.ActionExecuted && e.DetailCode == "ImmortalCandleRevive").Sequence;

            Assert.Less(seqKill, seqDeath);
            Assert.Less(seqDeath, seqArchangel);
            Assert.Less(seqArchangel, seqSoulDraw);
            Assert.Less(seqSoulDraw, seqCandle);
        }

        [Test]
        public void Fix014_03_QualificationRejectsLivingOrMissingOrStaleOrCrossSessionDeathRecords()
        {
            var ally = SummonAlly(SlotPosition.Front, hp: 20, atk: 5, def: 0, id: "A_QUAL");
            var enemy1 = PlaceEnemy(SlotPosition.Front, hp: 4, atk: 1, def: 0, id: "E_Q1");
            var enemy2 = PlaceEnemy(SlotPosition.Middle, hp: 20, atk: 1, def: 0, id: "E_Q2");
            var executed = new List<string>();

            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, ally, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "LivingAllyDeathForbidden", _ => executed.Add("living_death")));
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, enemy1, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "Enemy1Death", _ => executed.Add("e1_death")));
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Kill, enemy1, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "ForgedSameBundleKill", _ => executed.Add("forged_kill")));

            // 1) 살아 있는 개체에 DeathRecord 없이 UnitDied Dispatch → 등록 금지!
            int r1 = _ctx.Triggers.Dispatch(_ctx, new TriggerEventInfo(TriggerEventKind.UnitDied, ally));
            Assert.AreEqual(0, r1, "사망하지 않고 사망 기록도 없는 개체의 사망 효과는 등록되어서는 안 된다");

            // 2) JU-1에서 enemy1 정상 사망 → 사망 기록 확보
            DeathRecord ju1Record = null;
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Other, ally, (c, info) =>
            {
                if (ReferenceEquals(info.Subject, enemy1)) ju1Record = info.DeathRecord;
                return null;
            });
            var ju1 = _ctx.TryAttack(ally, enemy1);
            Assert.IsTrue(ju1.Accepted);
            Assert.IsNotNull(ju1Record);
            CollectionAssert.AreEqual(new[] { "e1_death" }, executed);
            executed.Clear();

            // 3) 사망 기록 없이(DeathRecord == null) 사망 개체 Death 등록 시도 / 실제 기록 없이 KillerDiedInSameBundle=true 주장 → 모두 거부!
            int rNoRecDeath = _ctx.Triggers.Dispatch(_ctx, new TriggerEventInfo(TriggerEventKind.UnitDied, enemy1));
            int rForgedKill = _ctx.Triggers.Dispatch(_ctx, new TriggerEventInfo(TriggerEventKind.UnitDied, enemy2)
            {
                Killer = enemy1,
                KillerDiedInSameBundle = true
            });
            Assert.AreEqual(0, rNoRecDeath, "사망 기록 없는 Death 효과 등록은 차단되어야 한다");
            Assert.AreEqual(0, rForgedKill, "실제 사망 기록 없이 KillerDiedInSameBundle=true만으로 Kill 등록 우회는 차단되어야 한다");

            // 4) 다음 JU에서 이전 JU 사망 기록(ju1Record) 재사용 시도 → 거부!
            int rStaleJu = -1;
            var ju2 = _ctx.ExecuteJudgment(
                new JudgmentInputRecord("ReusePreviousJuRecord", ally.EntityId, enemy2.EntityId),
                c =>
                {
                    rStaleJu = c.Triggers.Dispatch(c, new TriggerEventInfo(TriggerEventKind.UnitDied, enemy1)
                    {
                        DeathRecord = ju1Record
                    });
                });
            Assert.AreEqual(0, rStaleJu, "이전 JU의 사망 기록을 다음 JU에서 재사용하면 거부되어야 한다");
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(ju2).IsValid);

            // 5) 다른 전투 세션의 사망 기록 참조 시도 → 거부!
            var otherCtx = new BattleContext(999014);
            otherCtx.Cards = _ctx.Cards;
            otherCtx.Player = new RuntimePlayer("P_OTHER", 40, new RuntimeDeck(new RuntimeCard[0], otherCtx.Random, shuffle: false));
            otherCtx.StartPlayerTurn();
            var otherEnemy = new RuntimeEnemy("E_OTHER_SESS", "ENE_1F_NRM_001", 10, 1, 0, false);
            otherCtx.Field.PlaceEnemy(otherEnemy, SlotPosition.Front, otherCtx);
            otherCtx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, otherEnemy, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "CrossSessionDeath", _ => executed.Add("cross_session")));
            int rCross = otherCtx.Triggers.Dispatch(otherCtx, new TriggerEventInfo(TriggerEventKind.UnitDied, otherEnemy)
            {
                DeathRecord = ju1Record
            });
            Assert.AreEqual(0, rCross, "다른 전투 세션의 사망 기록은 거부되어야 한다");

            // 6) 부활로 EntityId가 변경된 개체: 옛 EntityId 구독이 새 EntityId 사망에 혼동되지 않아야 한다
            var angel = SummonAlly(SlotPosition.Back, hp: 5, atk: 3, def: 0, id: "A_REV_SUB", dataId: "HOL_MON_012");
            int oldEntityDeathSubFires = 0;
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, angel, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "OldEntityDeathSub", _ => oldEntityDeathSubFires++));

            // 1차 사망 + 자가 부활 (EntityId 변경)
            _ctx.ExecuteJudgment(
                new JudgmentInputRecord("KillAngelFirstSub", enemy2.EntityId, angel.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction { Source = enemy2, Target = angel, BaseDamage = 10, EventSource = BattleEventSource.EnemyAction }));
            // IMP-024B: 부활은 사망 개체를 되살리지 않고 같은 카드의 새 개체를 놓는다 (RD08-Z03). 기존 목적은 새 개체(revived)로 검증한다.
            var revivedSub = _ctx.Allies.Single(a => !a.IsDead && ReferenceEquals(a.SourceCard, angel.SourceCard));
            Assert.AreEqual(1, oldEntityDeathSubFires, "1차 사망 시 해당 EntityId 구독은 1회 발동한다");

            // 2차 사망 (부활 후 새 EntityId): 옛 EntityId에 묶인 구독은 다시 발동하지 않아야 한다
            _ctx.ExecuteJudgment(
                new JudgmentInputRecord("KillAngelSecondSub", enemy2.EntityId, revivedSub.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction { Source = enemy2, Target = revivedSub, BaseDamage = 10, EventSource = BattleEventSource.EnemyAction }));
            Assert.IsTrue(revivedSub.IsDead);
            Assert.AreEqual(1, oldEntityDeathSubFires, "부활로 새 EntityId를 받은 개체의 재사망에 이전 EntityId의 사망 구독이 재발동해서는 안 된다");
        }

        [Test]
        public void Fix014_04_LivingUnitDeathActionRejected_AndStaleDeathActionAfterSameJuReviveIgnored()
        {
            // 1) 살아 있는 개체에 잘못 등록된 DeathAction → 개체를 죽이거나 제거하지 않고 InvalidTarget:Death 진단
            var living = SummonAlly(SlotPosition.Front, hp: 15, atk: 4, def: 0, id: "A_ALIVE_GUARD");
            var enemy = PlaceEnemy(SlotPosition.Front, hp: 30, atk: 5, def: 0, id: "E_GUARD");

            var b1 = _ctx.ExecuteJudgment(
                new JudgmentInputRecord("BogusDeathActionOnLiving", enemy.EntityId, living.EntityId),
                c => c.Queue.EnqueueDeath(new DeathAction { Unit = living }));

            Assert.IsFalse(living.IsDead, "살아 있는 개체에 잘못 등록된 DeathAction은 개체를 사망시켜서는 안 된다");
            Assert.AreEqual(SlotPosition.Front, _ctx.Field.PositionOf(living));
            Assert.IsTrue(_ctx.Allies.Contains(living));
            Assert.IsFalse(_ctx.Graveyard.Contains(living));
            Assert.AreEqual(0, b1.Events.Count(e => e.Kind == BattleEventKind.UnitDied));
            Assert.IsTrue(b1.Events.Any(e => e.Kind == BattleEventKind.Diagnostic && e.DetailCode == "InvalidTarget:Death"));
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(b1).IsValid);

            // 2) 같은 JU 안에서 사망 → 대천사 자가 부활(새 EntityId) → 이전 사망(첫 EntityId)의 지연 DeathAction 도착!
            //    부활한 개체는 살아 남아 전장·카드 영역을 유지하고, 슬롯 해제·사망 효과가 중복 실행되지 않아야 한다.
            var angel = SummonAlly(SlotPosition.Back, hp: 5, atk: 3, def: 0, id: "ANGEL_STALE", dataId: "HOL_MON_012");
            var angelCard = angel.SourceCard;
            var firstId = angel.EntityId.Value;
            int deathEffectCount = 0;

            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, angel, (c, info) =>
            {
                var firstRec = info.DeathRecord;
                return new EffectAction(BattleActionType.Trigger, "CountAndInjectStaleDeath", x =>
                {
                    deathEffectCount++;
                    // 부활 이후 실행될 지연 DeathAction(이전 사망 기록 & 이전 EntityId 대상)을 Main 큐에 넣음
                    x.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "EnqueueStaleDeathAfterRevive", y =>
                    {
                        y.Queue.EnqueueDeath(new DeathAction { Unit = angel, DeathRecord = firstRec });
                    }));
                });
            });

            var b2 = _ctx.ExecuteJudgment(
                new JudgmentInputRecord("ReviveThenStaleDeathAction", enemy.EntityId, angel.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction
                {
                    Source = enemy,
                    Target = angel,
                    BaseDamage = 10,
                    EventSource = BattleEventSource.EnemyAction
                }));

            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(b2).IsValid);
            // IMP-024B: 부활은 사망 개체를 되살리지 않고 같은 카드의 새 개체를 놓는다 (RD08-Z03). 기존 목적은 새 개체(revived)로 검증한다.
            var revived = _ctx.Allies.Single(a => !a.IsDead && ReferenceEquals(a.SourceCard, angelCard));
            Assert.IsFalse(revived.IsDead, "이전 사망의 지연 DeathAction이 방금 부활한 개체를 제거해서는 안 된다");
            Assert.AreNotEqual(firstId, revived.EntityId.Value);
            // IMP-024B: 부활 칸 = 배치 순서의 첫 빈 칸 (RD08-Z01). Front는 살아 있는 아군이므로 Middle.
            Assert.AreEqual(SlotPosition.Middle, _ctx.Field.PositionOf(revived));
            Assert.IsTrue(_ctx.Allies.Contains(revived));
            Assert.AreEqual(CardZone.OnField, angelCard.Zone, "부활한 개체의 카드가 지연 DeathAction으로 버린 더미에 중복 이동해서는 안 된다");
            Assert.AreEqual(1, deathEffectCount, "사망 효과가 중복 등록·실행되어서는 안 된다");
            Assert.AreEqual(1, b2.Events.Count(e => e.Kind == BattleEventKind.UnitDied));
            Assert.AreEqual(1, b2.Events.Count(e => e.Kind == BattleEventKind.SlotReleased));
        }

        [Test]
        public void Fix014_04_ReviveAndReDeath_NoDuplicateSlotReleaseReservationCardMoveOrDeathTrigger()
        {
            var angel = SummonAlly(SlotPosition.Back, hp: 5, atk: 3, def: 0, id: "ANGEL_LIFE", dataId: "HOL_MON_012");
            var angelCard = angel.SourceCard;
            var enemy = PlaceEnemy(SlotPosition.Front, hp: 30, atk: 5, def: 0, id: "E_LIFE");
            var firstId = angel.EntityId.Value;

            // JU-1: 첫 사망 + 부활
            var ju1 = _ctx.ExecuteJudgment(
                new JudgmentInputRecord("FirstDeathAndRevive", enemy.EntityId, angel.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction
                {
                    Source = enemy,
                    Target = angel,
                    BaseDamage = 10,
                    EventSource = BattleEventSource.EnemyAction
                }));

            // IMP-024B: 부활은 사망 개체를 되살리지 않고 같은 카드의 새 개체를 놓는다 (RD08-Z03). 기존 목적은 새 개체(revived)로 검증한다.
            var revived = _ctx.Allies.Single(a => !a.IsDead && ReferenceEquals(a.SourceCard, angelCard));
            Assert.AreEqual(CardZone.OnField, angelCard.Zone);
            var secondId = revived.EntityId.Value;
            Assert.AreNotEqual(firstId, secondId);
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(ju1).IsValid);

            // JU-2: 재사망 + 중복 DeathAction 추가 투입 → 재사망도 정확히 1회만 처리되고 이전 EntityId와 구분됨
            int secondDeathTrigger = 0;
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, revived, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "SecondLifeDeath", _ => secondDeathTrigger++));

            var ju2 = _ctx.ExecuteJudgment(
                new JudgmentInputRecord("SecondDeathWithDupGuard", enemy.EntityId, revived.EntityId),
                c =>
                {
                    c.Queue.EnqueueMain(new DamageAction
                    {
                        Source = enemy,
                        Target = revived,
                        BaseDamage = 10,
                        EventSource = BattleEventSource.EnemyAction
                    });
                    c.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "DuplicateSecondDeath", x =>
                    {
                        x.Queue.EnqueueDeath(new DeathAction { Unit = revived });
                    }));
                });

            Assert.IsTrue(revived.IsDead);
            Assert.AreEqual(CardZone.DiscardPile, angelCard.Zone);
            Assert.AreEqual(1, secondDeathTrigger);
            Assert.AreEqual(1, _ctx.Graveyard.Count(u => ReferenceEquals(u, revived)));
            Assert.AreEqual(1, ju2.Events.Count(e => e.Kind == BattleEventKind.UnitDied && e.TargetEntityId == secondId));
            Assert.AreEqual(0, ju2.Events.Count(e => e.Kind == BattleEventKind.UnitDied && e.TargetEntityId == firstId));
            Assert.AreEqual(1, ju2.Events.Count(e => e.Kind == BattleEventKind.SlotReleased && e.TargetEntityId == secondId));
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(ju2).IsValid);
        }
    }
}
