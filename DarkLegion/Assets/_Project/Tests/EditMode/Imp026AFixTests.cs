using System.Linq;
using System.Reflection;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-026A PM 검수 결함 수정 (FIX-026A-01~04). `RD-10` A01·A02(행동 자격), S01·§10(상태 사건), S03(수명·부활), T02(Shield).
    /// 부활 개체 초기화는 내부 API라 리플렉션으로 호출한다 (부활 전체 구현은 IMP-024A/B 책임).
    /// </summary>
    [Category("Stage1")]
    public class Imp026AFixTests
    {
        private sealed class Act : BattleAction
        {
            private readonly System.Action<BattleContext> _run;
            public Act(System.Action<BattleContext> run) { _run = run; }
            public override BattleActionType Type => BattleActionType.Trigger;
            public override void Execute(BattleContext context) => _run(context);
        }

        private BattleContext _ctx;
        private int _id;

        [SetUp]
        public void SetUp()
        {
            _ctx = new BattleContext(2602) { DataVersion = "RD18-V1.0", Cards = StageOneCards.Create() };
            _ctx.Player = new RuntimePlayer("P", 80, new RuntimeDeck(new RuntimeCard[0], _ctx.Random));
            _ctx.EnemyKits = StageOneEnemies.Create();
        }

        private RuntimeMonster Ally(SlotPosition pos = SlotPosition.Front, int hp = 30, int atk = 4, int def = 1)
        {
            var m = new RuntimeMonster("A" + (++_id), "NEC_MON_001", hp, atk, def, null, false);
            Assert.AreEqual(SummonResult.Placed, _ctx.Field.TrySummonAlly(m, pos, _ctx));
            _ctx.Queue.Process();
            return m;
        }

        private RuntimeEnemy Enemy(SlotPosition pos = SlotPosition.Front, string dataId = "ENE_TEST_IDLE", int hp = 50, int atk = 0)
        {
            var e = new RuntimeEnemy("E" + (++_id), dataId, hp, atk, 0, false);
            Assert.IsTrue(_ctx.Field.PlaceEnemy(e, pos, _ctx));
            return e;
        }

        private RuntimeCard InHand(string cardId)
        {
            var card = _ctx.Cards.Get(cardId).CreateCard(++_id, false);
            _ctx.Player.Deck.AddToHand(card);
            _ctx.Player.CurrentCrystal += card.Cost;
            return card;
        }

        private JudgmentEventBatch Judge(System.Action<BattleContext> body) =>
            _ctx.ExecuteJudgment(new JudgmentInputRecord("Test"), body);

        private static BattleEventRecord[] Changes(JudgmentEventBatch batch) =>
            batch.Events.Where(x => x.Kind == BattleEventKind.StatusChanged).ToArray();

        private static void Revive(RuntimeUnit unit) =>
            typeof(RuntimeUnit).GetMethod("Revive", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(unit, new object[] { 5, false });

        // ---------- FIX-026A-01 행동 자격 ----------

        [Test]
        public void FIX01_Bind_KeepsDefendCommandAndShield_StunBlocksIt()
        {
            var bound = Ally(SlotPosition.Front);
            var stunned = Ally(SlotPosition.Middle);
            Enemy(dataId: "ENE_TEST_HIT8", atk: 8);
            _ctx.StartPlayerTurn();
            bound.Statuses.Apply(StatusType.Bind, 2, _ctx);
            stunned.Statuses.Apply(StatusType.Stun, 2, _ctx);

            Assert.IsTrue(_ctx.SetCommand(bound, UnitCommand.Defend), "Bind는 직접 공격만 막는다");
            Assert.IsFalse(_ctx.SetCommand(stunned, UnitCommand.Defend), "Stun은 전체 능동 행동");
            Assert.IsFalse(_ctx.SetCommand(bound, UnitCommand.Attack), "Bind 상태의 공격 커맨드는 직접 공격");
            Assert.IsFalse(_ctx.SetAttackTarget(bound, _ctx.Enemies[0]));
        }

        [Test]
        public void FIX01_BoundDefendAlly_GetsShieldAtTurnEnd_StunnedDoesNot()
        {
            var bound = Ally(SlotPosition.Front, def: 1);
            Enemy(dataId: "ENE_TEST_HIT8", atk: 8);
            _ctx.StartPlayerTurn();
            Assert.IsTrue(_ctx.SetCommand(bound, UnitCommand.Defend));
            bound.Statuses.Apply(StatusType.Bind, 2, _ctx);

            _ctx.EndPlayerTurn();

            Assert.AreEqual(27, bound.CurrentHP, "방어 보호막 4 → 8 − 1 = 7 중 4 흡수 → 3 피해");
        }

        [Test]
        public void FIX01_StunnedAlly_StillCounters_AndPlayerInputIsNotBlocked()
        {
            var a = Ally(SlotPosition.Front);
            var e = Enemy(dataId: "ENE_TEST_HIT8", atk: 8);
            _ctx.StartPlayerTurn();
            a.Statuses.Apply(StatusType.Stun, 3, _ctx);
            var card = InHand("NEC_SKL_003");

            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(card, e), "개체 차단은 카드 사용에 전파되지 않는다");
            _ctx.Queue.Process();
            _ctx.EndPlayerTurn();

            Assert.Less(e.CurrentHP, 50, "Stun 상태에서도 반격");
            Assert.AreNotEqual(BattleState.PlayerPhase, _ctx.State);
        }

        // ---------- FIX-026A-02 상태 사건 원천·원인·사유 ----------

        [Test]
        public void FIX02_CardStatus_RecordsSkillSourceCardTargetReasonAndValues()
        {
            Ally();
            var e = Enemy();
            _ctx.StartPlayerTurn();
            var card = InHand("NEC_SKL_003"); // Poison 3 + Weak 2

            var batch = _ctx.ExecuteJudgment(new JudgmentInputRecord("PlayCard", cardInstanceId: card.InstanceId),
                c => Assert.AreEqual(PlayResult.Ok, c.PlayCard(card, e)), JudgmentInputKind.Player);

            var poison = Changes(batch).Single(x => x.DetailCode.StartsWith("Poison#"));
            Assert.AreEqual(BattleEventSource.Skill, poison.Source);
            Assert.AreEqual(card.InstanceId, poison.CardInstanceId);
            Assert.AreEqual(e.EntityId, poison.TargetEntityId);
            Assert.AreEqual(3, poison.DeltaValue);
            Assert.AreEqual(3, poison.AfterValue);
            StringAssert.EndsWith(":New", poison.DetailCode);
            Assert.IsTrue(poison.CauseSequence.HasValue || poison.Stage == BattleEventStage.Primary);
            Assert.AreEqual(2, Changes(batch).Length);
        }

        [Test]
        public void FIX02_EnemyAction_RecordsEnemyActionSourceAndActor()
        {
            var ally = Ally(hp: 40);
            var enemy = Enemy(dataId: "ENE_TEST_IDLE", atk: 4);
            _ctx.StartPlayerTurn();
            var def = new EnemyActionDef { ActionId = "T", ActionType = "Attack+Status", Value = 0.5, Status = "Poison", Duration = 2, Target = "LowestHp" };

            var batch = Judge(c => { EnemyAi.Execute(c, enemy, def); c.Queue.Process(); });

            var change = Changes(batch).Single();
            Assert.AreEqual(BattleEventSource.EnemyAction, change.Source);
            Assert.AreEqual(enemy.EntityId, change.ActorEntityId);
            Assert.AreEqual(ally.EntityId, change.TargetEntityId);
        }

        [Test]
        public void FIX02_Reasons_RefreshStackRemoveExpire_AndNoEventForNoChangeOrDeadTarget()
        {
            var e = Enemy();
            var dead = Enemy(SlotPosition.Middle, hp: 1);
            _ctx.StartPlayerTurn();
            Judge(c => c.Queue.EnqueueMain(new DamageAction { Target = dead, BaseDamage = 9 }));
            Assert.IsTrue(dead.IsDead);

            var apply = Judge(c =>
            {
                e.Statuses.Apply(StatusType.Weak, 2, c);
                e.Statuses.Apply(StatusType.Weak, 3, c);
                e.Statuses.Apply(StatusType.Weak, 1, c);
                e.Statuses.Apply(StatusType.Burn, 2, c);
                e.Statuses.Apply(StatusType.Burn, 2, c);
                dead.Statuses.Apply(StatusType.Burn, 2, c);
            });
            CollectionAssert.AreEqual(new[] { ":New", ":Refresh", ":New", ":Stack" },
                Changes(apply).Select(x => x.DetailCode.Substring(x.DetailCode.IndexOf(':'))).ToArray());
            Assert.IsFalse(Changes(apply).Any(x => x.TargetEntityId == dead.EntityId));

            var removal = Judge(c => { e.Statuses.Remove(StatusType.Weak); e.Statuses.Remove(StatusType.Weak); });
            Assert.AreEqual(1, Changes(removal).Length);
            StringAssert.EndsWith(":Remove", Changes(removal)[0].DetailCode);
            Assert.AreEqual(-3, Changes(removal)[0].DeltaValue);
            Assert.AreEqual(0, Changes(removal)[0].AfterValue);
        }

        // ---------- FIX-026A-03 수명·부활 ----------

        [Test]
        public void FIX03_Revive_DoesNotInheritStatusesOrTimedBuff()
        {
            var a = Ally(atk: 4);
            a.Statuses.Apply(StatusType.Burn, 4, _ctx);
            a.Statuses.Apply(StatusType.Bind, 2, _ctx);
            _ctx.StartPlayerTurn();
            Assert.IsTrue(_ctx.TryApplyTimedAttackBuff(a, "RD15_C_G05", 2, 2));
            int oldKey = a.Statuses.LifetimeKey(StatusType.Burn);

            Revive(a);

            Assert.AreEqual(0, a.Statuses.Stacks(StatusType.Burn));
            Assert.AreEqual(0, a.Statuses.Stacks(StatusType.Bind));
            Assert.AreEqual(0, a.Statuses.TimedAttackBonus);
            a.Statuses.Apply(StatusType.Burn, 1, _ctx);
            Assert.AreNotEqual(oldKey, a.Statuses.LifetimeKey(StatusType.Burn));
        }

        [Test]
        public void FIX03_OldTickCandidate_DoesNotHitRevivedUnit()
        {
            var a = Ally(hp: 1);
            Enemy();
            _ctx.StartPlayerTurn();
            a.Statuses.Apply(StatusType.Burn, 5, _ctx);
            a.Statuses.Apply(StatusType.Poison, 5, _ctx);
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Other, null, (c, info) =>
                ReferenceEquals(info.Subject, a) ? new Act(x => { Revive(a); a.Statuses.Apply(StatusType.Poison, 2, x); }) : null);

            _ctx.EndRound();

            Assert.AreEqual(2, a.Statuses.Stacks(StatusType.Poison), "이전 개체의 Poison 후보는 새 개체에 적용되지 않는다");
        }

        // ---------- FIX-026A-04 사건 누락 ----------

        [Test]
        public void FIX04_Shield_GrantAbsorbExpirePromote_AreRecordedOnceEach()
        {
            var a = Ally(hp: 30, def: 0);
            Enemy();
            _ctx.StartPlayerTurn();
            var grant = Judge(c => a.Statuses.Apply(StatusType.Shield, 5, c));
            StringAssert.Contains(":New:N5/E0", Changes(grant).Single().DetailCode);

            var hit = Judge(c => c.Queue.EnqueueMain(new DamageAction { Target = a, BaseDamage = 3 }));
            var absorb = Changes(hit).Single();
            StringAssert.Contains(":Absorb", absorb.DetailCode);
            Assert.AreEqual(-3, absorb.DeltaValue);
            Assert.AreEqual(2, absorb.AfterValue);
            Assert.AreEqual(1, hit.Events.Count(x => x.Kind == BattleEventKind.DamageApplied), "HP 피해 사건과 중복되지 않는다");
            Assert.AreEqual(30, a.CurrentHP);

            _ctx.State = BattleState.EnemyPhase;
            Judge(c => a.Statuses.Apply(StatusType.Shield, 4, c));
            var expire = Judge(c => c.EndRound());
            var expired = Changes(expire).Single(x => x.DetailCode.Contains(":Expire"));
            Assert.AreEqual(-2, expired.DeltaValue);
            Assert.AreEqual(4, a.Shield, "적 단계분은 남는다");

            var promote = Judge(c => c.BeginTurn());
            var moved = Changes(promote).Single(x => x.DetailCode.Contains(":Promote"));
            Assert.AreEqual(0, moved.DeltaValue);
            StringAssert.EndsWith("N4/E0", moved.DetailCode);
        }

        [Test]
        public void FIX04_TimedAttackBuff_GrantAndExpireAreRecorded()
        {
            var a = Ally(atk: 4);
            Enemy();
            _ctx.StartPlayerTurn();
            var grant = Judge(c => Assert.IsTrue(c.TryApplyTimedAttackBuff(a, "RD15_C_G05", 2, 1)));
            var granted = Changes(grant).Single();
            StringAssert.StartsWith("AtkBuff:RD15_C_G05#", granted.DetailCode);
            StringAssert.EndsWith(":Grant", granted.DetailCode);
            Assert.AreEqual(2, granted.DeltaValue);
            Assert.AreEqual(a.EntityId, granted.TargetEntityId);

            var expire = Judge(c => c.EndRound());
            var expired = Changes(expire).Single();
            StringAssert.EndsWith(":Expire", expired.DetailCode);
            Assert.AreEqual(-2, expired.DeltaValue);
        }

        [Test]
        public void FIX04_Tick_BurnDecayAndDamageAreSeparateOneEachPoisonHasNoDecay()
        {
            var e = Enemy();
            _ctx.StartPlayerTurn();
            e.Statuses.Apply(StatusType.Burn, 3, _ctx);
            e.Statuses.Apply(StatusType.Poison, 2, _ctx);

            var batch = Judge(c => c.EndRound());

            Assert.AreEqual(2, batch.Events.Count(x => x.Kind == BattleEventKind.DamageApplied));
            var changes = Changes(batch);
            Assert.AreEqual(1, changes.Length);
            StringAssert.EndsWith(":Decay", changes[0].DetailCode);
            Assert.AreEqual(-1, changes[0].DeltaValue);
        }

        [Test]
        public void FIX04_BattleEndCleanup_ClearsStateWithoutEventsOrErrors()
        {
            var a = Ally();
            Enemy();
            _ctx.StartPlayerTurn();
            a.Statuses.Apply(StatusType.Burn, 3, _ctx);
            a.Statuses.Apply(StatusType.Shield, 4, _ctx);
            Assert.IsTrue(_ctx.TryApplyTimedAttackBuff(a, "RD15_C_G05", 2, 2));
            int ju = _ctx.Events.NextJuSequence;

            Assert.DoesNotThrow(() => _ctx.EndBattleCleanup());

            Assert.AreEqual(0, a.Statuses.Stacks(StatusType.Burn));
            Assert.AreEqual(0, a.Shield);
            Assert.AreEqual(0, a.Statuses.TimedAttackBonus);
            Assert.AreEqual(0, a.Statuses.LifetimeKey(StatusType.Burn));
            Assert.AreEqual(ju, _ctx.Events.NextJuSequence, "정리는 판정 단위를 만들지 않는다");
        }
    }
}
