using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>IMP-012 개별 공격·대상 선택·도발 (`RD-05` §4, `RD-06` §6, T5-01·02·06·10·54, T6-01·02·04).</summary>
    [Category("Stage1")]
    public class Imp012AttackContractTests
    {
        private BattleContext _ctx;
        private int _nextId;

        [SetUp]
        public void SetUp()
        {
            _ctx = new BattleContext(1201) { DataVersion = "RD18-V1.0", Cards = StageOneCards.Create() };
            _ctx.Player = new RuntimePlayer("P", 80, new RuntimeDeck(new RuntimeCard[0], _ctx.Random));
            _ctx.EnemyKits = StageOneEnemies.Create();
        }

        private RuntimeMonster Ally(SlotPosition pos, int atk = 3, string dataId = "NEC_MON_001")
        {
            var m = new RuntimeMonster("A" + (++_nextId), dataId, 20, atk, 0, null, false);
            Assert.AreEqual(SummonResult.Placed, _ctx.Field.TrySummonAlly(m, pos, _ctx));
            _ctx.Queue.Process();
            return m;
        }

        private RuntimeEnemy Enemy(SlotPosition pos, int hp = 50, bool taunt = false)
        {
            var e = new RuntimeEnemy("E" + (++_nextId), "ENE_TEST_IDLE", hp, 0, 0, false);
            Assert.IsTrue(_ctx.Field.PlaceEnemy(e, pos, _ctx));
            if (taunt) e.Statuses.Apply(StatusType.Taunt, 1, _ctx);
            return e;
        }

        private RuntimeCard InHand(string cardId)
        {
            var card = _ctx.Cards.Get(cardId).CreateCard(++_nextId, false);
            _ctx.Player.Deck.AddToHand(card);
            _ctx.Player.CurrentCrystal += card.Cost;
            return card;
        }

        /// <summary>거부된 입력은 JU·상태·난수·사건 순번·횟수를 바꾸지 않는다 (`RD05-K04`).</summary>
        private void AssertRejected(AttackRejection expected, RuntimeMonster attacker, RuntimeEnemy target)
        {
            int ju = _ctx.Events.NextJuSequence, ev = _ctx.Events.NextEventSequence;
            long rng = _ctx.Random.ConsumedCount;
            int used = attacker?.AttacksConsumedThisTurn ?? 0;
            int targetHp = target?.CurrentHP ?? 0;

            Assert.AreEqual(expected, _ctx.CheckAttack(attacker, target), "읽기 전용 검사");
            var result = _ctx.TryAttack(attacker, target);

            Assert.IsFalse(result.Accepted);
            Assert.AreEqual(expected, result.Rejection);
            Assert.IsNull(result.Events, "JU 미시작");
            Assert.AreEqual(ju, _ctx.Events.NextJuSequence);
            Assert.AreEqual(ev, _ctx.Events.NextEventSequence);
            Assert.AreEqual(rng, _ctx.Random.ConsumedCount);
            Assert.AreEqual(used, attacker?.AttacksConsumedThisTurn ?? 0);
            Assert.AreEqual(targetHp, target?.CurrentHP ?? 0);
        }

        private AttackResult AssertAccepted(RuntimeMonster attacker, RuntimeEnemy target)
        {
            var result = _ctx.TryAttack(attacker, target);
            Assert.AreEqual(AttackRejection.None, result.Rejection);
            Assert.IsTrue(result.Accepted);
            return result;
        }

        [Test]
        public void ATK_IndividualAttack_ResolvesImmediately_AndConsumesOneAttack()
        {
            var a = Ally(SlotPosition.Front, atk: 3);
            var e = Enemy(SlotPosition.Front);
            _ctx.StartPlayerTurn();

            var result = AssertAccepted(a, e);

            Assert.AreEqual(47, e.CurrentHP, "턴 종료를 기다리지 않고 즉시 적용");
            Assert.AreEqual(1, a.AttacksConsumedThisTurn);
            Assert.AreEqual(0, a.RemainingAttacks);
            Assert.AreEqual(BattleState.PlayerPhase, _ctx.State);
            Assert.AreEqual(JudgmentResultCode.Ok, result.Events.ResultCode);
            var declared = result.Events.Events.Single(x => x.Kind == BattleEventKind.ActionExecuted && x.Source == BattleEventSource.DirectAttack);
            Assert.AreEqual(a.EntityId, declared.ActorEntityId);
            Assert.AreEqual(e.EntityId, declared.TargetEntityId);
            var damage = result.Events.Events.Single(x => x.Kind == BattleEventKind.DamageApplied);
            Assert.Greater(damage.Sequence, declared.Sequence, "공격 사건 A 다음에 피해");
        }

        [Test]
        public void T5_01_AttackCardAttack_ThreeJudgments_EachSettled()
        {
            var a = Ally(SlotPosition.Front, atk: 3);
            var e = Enemy(SlotPosition.Front);
            _ctx.StartPlayerTurn();
            var card = InHand("NEU_SKL_001"); // 이동 + 추가 공격 1

            var first = AssertAccepted(a, e);
            Assert.AreEqual(47, e.CurrentHP);
            var second = _ctx.ExecuteJudgment(new JudgmentInputRecord("PlayCard", cardInstanceId: card.InstanceId),
                c => Assert.AreEqual(PlayResult.Ok, c.PlayCard(card, a, SlotPosition.Middle)), JudgmentInputKind.Player);
            Assert.AreEqual(1, a.RemainingAttacks);
            var third = AssertAccepted(a, e);

            Assert.AreEqual(44, e.CurrentHP);
            Assert.AreEqual(first.Events.JuId.Sequence + 1, second.JuId.Sequence);
            Assert.AreEqual(second.JuId.Sequence + 1, third.Events.JuId.Sequence);
        }

        [Test]
        public void T5_02_NormalMonsterSecondAttack_IsRejected()
        {
            var a = Ally(SlotPosition.Front);
            var e = Enemy(SlotPosition.Front);
            _ctx.StartPlayerTurn();
            AssertAccepted(a, e);

            AssertRejected(AttackRejection.NoAttacksRemaining, a, e);
        }

        [Test]
        public void T5_06_SummonTurn_Rejected_UnlessImmediateAttack()
        {
            var e = Enemy(SlotPosition.Front);
            _ctx.StartPlayerTurn();
            var normal = Ally(SlotPosition.Front, atk: 3);
            var rush = Ally(SlotPosition.Middle, atk: 4);
            rush.HasImmediateAttack = true;

            AssertRejected(AttackRejection.NotEligibleThisRound, normal, e);
            AssertAccepted(rush, e);
            Assert.AreEqual(46, e.CurrentHP);
        }

        [Test]
        public void T5_10_DeadTarget_ForeignUnit_ActionBlock_AreRejected()
        {
            var a = Ally(SlotPosition.Front, atk: 9);
            var b = Ally(SlotPosition.Middle);
            var dead = Enemy(SlotPosition.Front, hp: 3);
            var live = Enemy(SlotPosition.Middle);
            _ctx.StartPlayerTurn();
            AssertAccepted(a, dead);
            Assert.IsTrue(dead.IsDead);

            AssertRejected(AttackRejection.InvalidTarget, b, dead);
            var stale = new RuntimeEnemy("STALE", "ENE_TEST_IDLE", 10, 0, 0, false);
            AssertRejected(AttackRejection.InvalidTarget, b, stale);
            AssertRejected(AttackRejection.InvalidTarget, b, null);
            var staleAlly = new RuntimeMonster("STALE_A", "NEC_MON_001", 10, 1, 0, null, false);
            AssertRejected(AttackRejection.InvalidAttacker, staleAlly, live);
            AssertRejected(AttackRejection.InvalidAttacker, null, live);
            b.Statuses.Apply(StatusType.Stun, 1, _ctx);
            AssertRejected(AttackRejection.ActionBlocked, b, live);
        }

        [Test]
        public void T5_10_OutsidePlayerTurn_IsRejected()
        {
            var a = Ally(SlotPosition.Front);
            var e = Enemy(SlotPosition.Front);
            _ctx.StartPlayerTurn();
            _ctx.EndPlayerTurn();

            AssertRejected(AttackRejection.NotPlayerActionable, a, e);
        }

        [Test]
        public void ATK_AfterVictory_IsRejected()
        {
            var a = Ally(SlotPosition.Front, atk: 9);
            var e = Enemy(SlotPosition.Front, hp: 3);
            _ctx.StartPlayerTurn();
            a.BonusAttacksThisTurn = 1;
            var result = AssertAccepted(a, e);
            Assert.AreEqual(JudgmentResultCode.BattleEndedVictory, result.Events.ResultCode);

            AssertRejected(AttackRejection.NotPlayerActionable, a, e);
        }

        [Test]
        public void T5_54_SummonTurnBonusDoesNotAllowAttack_AndExpiresNextTurn()
        {
            var e = Enemy(SlotPosition.Front);
            _ctx.StartPlayerTurn();
            var a = Ally(SlotPosition.Front);
            a.BonusAttacksThisTurn = 2;

            AssertRejected(AttackRejection.NotEligibleThisRound, a, e);

            _ctx.EndPlayerTurn();
            _ctx.StartPlayerTurn();
            Assert.AreEqual(0, a.BonusAttacksThisTurn);
            AssertAccepted(a, e);
        }

        [Test]
        public void T6_01_Taunt_RestrictsToTauntUnits_PlayerChoosesAmongSeveral()
        {
            var a = Ally(SlotPosition.Front);
            var b = Ally(SlotPosition.Middle);
            var plain = Enemy(SlotPosition.Front);
            var taunt1 = Enemy(SlotPosition.Middle, taunt: true);
            _ctx.StartPlayerTurn();

            CollectionAssert.AreEqual(new[] { taunt1 }, _ctx.LegalAttackTargets(a));
            AssertRejected(AttackRejection.TauntRestricted, a, plain);

            var taunt2 = Enemy(SlotPosition.Back, taunt: true);
            CollectionAssert.AreEquivalent(new[] { taunt1, taunt2 }, _ctx.LegalAttackTargets(a));
            AssertRejected(AttackRejection.TauntRestricted, a, plain);
            AssertAccepted(a, taunt2);
            AssertAccepted(b, taunt1);
            Assert.AreEqual(50, plain.CurrentHP);
        }

        [Test]
        public void T6_02_UntargetableTaunt_GivesNoRestriction()
        {
            var a = Ally(SlotPosition.Front);
            var plain = Enemy(SlotPosition.Front);
            var hidden = Enemy(SlotPosition.Middle, taunt: true);
            hidden.Flags.Untargetable = true;
            _ctx.StartPlayerTurn();

            CollectionAssert.AreEqual(new[] { plain }, _ctx.LegalAttackTargets(a));
            AssertRejected(AttackRejection.InvalidTarget, a, hidden);
            AssertAccepted(a, plain);
        }

        [Test]
        public void T6_04_TauntMinion_BlocksDirectBossAttack_ButNotSkills()
        {
            var a = Ally(SlotPosition.Front);
            var boss = new RuntimeEnemy("BOSS", "ENE_TEST_IDLE", 100, 0, 0, true);
            Assert.IsTrue(_ctx.Field.PlaceBoss(boss, _ctx));
            var minion = Enemy(SlotPosition.Front, taunt: true);
            _ctx.StartPlayerTurn();

            AssertRejected(AttackRejection.TauntRestricted, a, boss);
            var skill = InHand("NEC_SKL_003");
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(skill, boss));
            // 카드 사용은 독립 JU로 ④ 정착까지 끝난다 (RD-07 §8.1, IMP-022).
            Assert.IsTrue(boss.Statuses.Has(StatusType.Poison), "스킬은 도발 제한 밖");
            _ctx.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "Pending", _ => { }));
            AssertRejected(AttackRejection.NotPlayerActionable, a, minion); // 큐 정착 전에는 다음 판정 단위를 시작하지 않는다
            _ctx.Queue.Process();
            AssertAccepted(a, minion);
        }

        [Test]
        public void ATK_BossBody_IsAttackable_WithoutTaunt()
        {
            var a = Ally(SlotPosition.Front, atk: 3);
            var boss = new RuntimeEnemy("BOSS", "ENE_TEST_IDLE", 100, 0, 0, true);
            Assert.IsTrue(_ctx.Field.PlaceBoss(boss, _ctx));
            _ctx.StartPlayerTurn();

            AssertAccepted(a, boss);
            Assert.AreEqual(97, boss.CurrentHP);
        }

        [Test]
        public void MIX_IndividualThenEndTurn_DoesNotRepeatConsumedAttack()
        {
            var a = Ally(SlotPosition.Front, atk: 3);
            var b = Ally(SlotPosition.Middle, atk: 5);
            var e = Enemy(SlotPosition.Front);
            _ctx.StartPlayerTurn();
            AssertAccepted(a, e);

            _ctx.EndPlayerTurn(); // 임시 호환 일괄 공격: b만 남은 횟수 1

            Assert.AreEqual(42, e.CurrentHP, "a 3 + b 5, a 재공격 없음");
            Assert.AreEqual(1, a.AttacksConsumedThisTurn);
            Assert.AreEqual(1, b.AttacksConsumedThisTurn);
        }

        [Test]
        public void MIX_BatchUsesOnlyRemainingAttacks()
        {
            var a = Ally(SlotPosition.Front, atk: 3);
            var e = Enemy(SlotPosition.Front);
            _ctx.StartPlayerTurn();
            a.BonusAttacksThisTurn = 2; // 총 3
            AssertAccepted(a, e);

            _ctx.EndPlayerTurn();

            Assert.AreEqual(41, e.CurrentHP);
            Assert.AreEqual(3, a.AttacksConsumedThisTurn);
        }

        [Test]
        public void EVT_AllyAttacked_IsRaisedOncePerAttack_OnBothPaths()
        {
            int legacy = 0, bus = 0;
            _ctx.Triggers.AllyAttacked += (c, ally, target, killed) => legacy++;
            _ctx.Triggers.Register(TriggerEventKind.AllyAttacked, TriggerEffectClass.Other, null, (c, info) => { bus++; return null; });
            var a = Ally(SlotPosition.Front);
            var e = Enemy(SlotPosition.Front);
            _ctx.StartPlayerTurn();
            a.BonusAttacksThisTurn = 1;

            AssertAccepted(a, e);
            Assert.AreEqual(1, legacy);
            Assert.AreEqual(1, bus);

            _ctx.EndPlayerTurn();
            Assert.AreEqual(2, legacy);
            Assert.AreEqual(2, bus);
        }

        // ---------- FIX-012-01: 임시 일괄 공격의 도발 제한 ----------

        [Test]
        public void FIX01_Batch_IgnoresNonTauntChoice_AndHitsTaunt()
        {
            var a = Ally(SlotPosition.Front);
            var plain = Enemy(SlotPosition.Front);
            var taunt = Enemy(SlotPosition.Back, taunt: true);
            _ctx.StartPlayerTurn();
            Assert.IsTrue(_ctx.SetAttackTarget(a, plain), "화면의 선택 입력은 그대로 받는다");

            _ctx.EndPlayerTurn();

            Assert.AreEqual(50, plain.CurrentHP);
            Assert.AreEqual(47, taunt.CurrentHP);
        }

        [Test]
        public void FIX01_Batch_KeepsChosenTauntAmongSeveral()
        {
            var a = Ally(SlotPosition.Front);
            var first = Enemy(SlotPosition.Front, taunt: true);
            var chosen = Enemy(SlotPosition.Back, taunt: true);
            _ctx.StartPlayerTurn();
            Assert.IsTrue(_ctx.SetAttackTarget(a, chosen));

            _ctx.EndPlayerTurn();

            Assert.AreEqual(50, first.CurrentHP);
            Assert.AreEqual(47, chosen.CurrentHP);
        }

        [Test]
        public void FIX01_Batch_AutoTaunt_UsesAppearanceOrder_NotSlotOrCollectionOrder()
        {
            Ally(SlotPosition.Front);
            var earliest = Enemy(SlotPosition.Back, taunt: true);
            var later = Enemy(SlotPosition.Front, taunt: true);
            _ctx.Enemies.Remove(later);
            _ctx.Enemies.Insert(0, later);
            _ctx.StartPlayerTurn();

            _ctx.EndPlayerTurn();

            Assert.AreEqual(47, earliest.CurrentHP);
            Assert.AreEqual(50, later.CurrentHP);
        }

        [Test]
        public void FIX01_Batch_DeadOrUntargetableTaunt_GivesNoRestriction()
        {
            var a = Ally(SlotPosition.Front);
            var plain = Enemy(SlotPosition.Front);
            var hidden = Enemy(SlotPosition.Middle, taunt: true);
            var dead = Enemy(SlotPosition.Back, hp: 3, taunt: true);
            var killer = Ally(SlotPosition.Middle);
            hidden.Flags.Untargetable = true;
            _ctx.StartPlayerTurn();
            AssertAccepted(killer, dead);
            Assert.IsTrue(dead.IsDead);
            Assert.IsTrue(_ctx.SetAttackTarget(a, plain));

            _ctx.EndPlayerTurn();

            Assert.AreEqual(47, plain.CurrentHP);
            Assert.AreEqual(50, hidden.CurrentHP);
        }

        [Test]
        public void FIX01_Batch_NoLegalTarget_ConsumesNoAttack()
        {
            var a = Ally(SlotPosition.Front);
            var hidden = Enemy(SlotPosition.Front);
            hidden.Flags.Untargetable = true;
            _ctx.StartPlayerTurn();

            _ctx.EndPlayerTurn();

            Assert.AreEqual(0, a.AttacksConsumedThisTurn);
            Assert.AreEqual(50, hidden.CurrentHP);
        }

        // ---------- FIX-012-02: 방어 명령 임시 호환 정책 ----------

        /// <summary>HIT8(공격 8)에게 DEF 1 아군이 맞는다. 방어 보호막(3+1)이 있으면 HP 3, 없으면 7 감소.</summary>
        private RuntimeMonster DefendingAlly(out RuntimeEnemy hitter)
        {
            var a = new RuntimeMonster("D" + (++_nextId), "NEC_MON_001", 20, 3, 1, null, false);
            Assert.AreEqual(SummonResult.Placed, _ctx.Field.TrySummonAlly(a, SlotPosition.Front, _ctx));
            _ctx.Queue.Process();
            hitter = new RuntimeEnemy("H" + (++_nextId), "ENE_TEST_HIT8", 50, 8, 0, false);
            Assert.IsTrue(_ctx.Field.PlaceEnemy(hitter, SlotPosition.Front, _ctx));
            _ctx.StartPlayerTurn();
            Assert.IsTrue(_ctx.SetCommand(a, UnitCommand.Defend));
            return a;
        }

        [Test]
        public void FIX02_DefendThenIndividualAttack_GetsNoDefendShield()
        {
            var a = DefendingAlly(out var hitter);
            AssertAccepted(a, hitter);

            _ctx.EndPlayerTurn();

            // IMP-013 / RD05-C02: 개별 공격 시 반격 7(8−1) + 적 턴 공격 7(방어 보호막 미지급) = 14 → 20−14=6
            Assert.AreEqual(6, a.CurrentHP);
            Assert.AreEqual(1, a.AttacksConsumedThisTurn);
        }

        [Test]
        public void FIX02_RejectedAttack_KeepsDefendShield()
        {
            var a = DefendingAlly(out _);
            AssertRejected(AttackRejection.InvalidTarget, a, null);

            _ctx.EndPlayerTurn();

            Assert.AreEqual(17, a.CurrentHP);
        }

        [Test]
        public void FIX02_DefendWithoutAttack_KeepsShield_AndShieldReturnsNextTurn()
        {
            var a = DefendingAlly(out var hitter);
            _ctx.EndPlayerTurn();
            Assert.AreEqual(17, a.CurrentHP);
            Assert.AreEqual(0, a.AttacksConsumedThisTurn);

            _ctx.StartPlayerTurn();
            AssertAccepted(a, hitter);
            _ctx.EndPlayerTurn();
            // IMP-013 / RD05-C02: 공격 턴 반격 7 + 적 턴 공격 7(보호막 미지급) → 17−14=3
            Assert.AreEqual(3, a.CurrentHP, "공격한 턴만 보호막 미지급");

            _ctx.StartPlayerTurn();
            Assert.IsTrue(_ctx.SetCommand(a, UnitCommand.Defend));
            _ctx.EndPlayerTurn();
            // 다음 턴 방어 보호막 4(3+1) 재지급 → 7−4=3 감소 → 3−3=0 (보호막 미지급 시 -4)
            Assert.AreEqual(0, a.CurrentHP, "다음 턴에는 다시 지급");
        }
    }
}
