using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-099 EXEC-04 F11. 몬스터 특성이 건 상태의 사건에는 그 몬스터가 원천으로 남는다 (`RD-10` §10: 상태 사건은 원천 키를 기록한다).
    /// 소환 시 특성은 그 카드의 출처(`RD-17` N05 대상)를 그대로 쓴다. 전장 반응의 원천은 `Imp099Exec05TraitOriginTests`가 본다.
    /// </summary>
    [Category("IMP_099")]
    public sealed class Imp099Exec04CoreTests : Imp099CoreBattle
    {
        private BattleEventRecord[] Changes(string status, RuntimeUnit target) => _sink.Batches.SelectMany(b => b.Events)
            .Where(e => e.Kind == BattleEventKind.StatusChanged && e.DetailCode.StartsWith(status + "#", StringComparison.Ordinal)
                && Equals(e.TargetEntityId, target.EntityId) && (e.DeltaValue ?? 0) > 0).ToArray();

        private static void From(RuntimeUnit owner, int amount, BattleEventRecord[] events, string what)
        {
            Assert.AreEqual(1, events.Length, what + ": 상태 사건은 한 번");
            Assert.AreEqual(amount, events[0].DeltaValue, what);
            Assert.AreEqual(BattleEventSource.Trigger, events[0].Source, what + ": 원천");
            Assert.AreEqual(owner.EntityId, events[0].ActorEntityId, what + ": 행위자");
            Assert.IsNull(events[0].CardInstanceId, what + ": 카드가 지금 일으킨 효과가 아니다");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void F11_FireSpiritBurn_NamesTheSpirit_SummonedOrTransformed(bool transformed)
        {
            NewBattle(RelicIds.NormalPoisonVial, RelicIds.NormalIronShard);
            var enemy = Enemy();
            var fire = transformed ? Transformed(ElementKind.Fire) : Summon(Fire);
            NextRound();
            _sink.Batches.Clear();
            Attack(fire, enemy);
            From(fire, 1, Changes("Burn", enemy), "불 정령");
            Assert.IsFalse(VialUsed, "화상은 독안개 병을 쓰지 않는다");
            Assert.IsFalse(_ctx.OfficialRelics.N05Used, "화상은 보호막 유물을 쓰지 않는다");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void F11_BurnKill_BelongsToTheSpirit(bool transformed)
        {
            var fire = transformed ? Transformed(ElementKind.Fire) : Summon(Fire);
            NextRound();
            var enemy = Enemy(hp: _ctx.EffectiveAttack(fire) + 1);
            Attack(fire, enemy);
            Assert.AreEqual(1, enemy.CurrentHP, "전제: 공격 뒤 1 남는다");
            Assert.AreEqual(1, Burn(enemy));
            _ctx.EndTurn();
            Assert.IsTrue(enemy.IsDead, "화상 틱으로 죽는다");
            Assert.AreEqual(1, _ctx.PendingRunKills.Count, "플레이어 쪽 처치 한 번");
        }

        /// <summary>공격받은 뒤 반응하는 화상: 때린 적이 아니라 맞은 몬스터가 원천이다.</summary>
        [TestCase("RD15_C_ELE_FS04", 2)]
        [TestCase("RD15_C_ELE_TP02", 3)]
        public void F11_BurnOnBeingHit_NamesTheVictim_NotTheAttacker(string card, int burn)
        {
            var victim = MonsterFactory.FromCard(_ctx, _ctx.Cards.Get(card), null);
            Assert.AreEqual(SummonResult.Placed, _ctx.Field.TrySummonAlly(victim, SlotPosition.Front, _ctx));
            _ctx.Queue.Process();
            var enemy = Enemy(atk: 1);
            _sink.Batches.Clear();
            Judge(c => c.RunWithOrigin(new StatusOrigin { Source = BattleEventSource.EnemyAction, Actor = enemy },
                () => c.Queue.EnqueueMain(new DamageAction { Source = enemy, Target = victim, BaseDamage = 1, IsDirectAttack = true })));
            From(victim, burn, Changes("Burn", enemy), card);
        }

        [Test]
        public void F11_TurnStartShield_NamesItsOwner_AndDoesNotUseIronShard()
        {
            NewBattle(RelicIds.NormalIronShard);
            Enemy();
            var golem = Place("RD15_M_ELE_FS05");
            _sink.Batches.Clear();
            int before = golem.Shield;
            NextTurn();
            From(golem, golem.Shield - before, Changes("Shield", golem), "턴 시작 보호막");
            Assert.IsFalse(_ctx.OfficialRelics.N05Used, "카드가 준 보호막이 아니다");
        }

        [Test]
        public void F11_KillShield_NamesItsOwner()
        {
            var bear = Summon("RD15_C_BEA_NM07");
            NextRound();
            var enemy = Enemy(hp: 1);
            _sink.Batches.Clear();
            Attack(bear, enemy);
            From(bear, 3, Changes("Shield", bear), "처치 보호막");
        }

        /// <summary>출처를 이미 아는 경로는 그대로다: 소환 보호막은 그 카드가 원천이라 철 조각을 받는다.</summary>
        [Test]
        public void F11_SummonShield_KeepsTheCardAsItsSource()
        {
            NewBattle(RelicIds.NormalIronShard);
            Enemy();
            const string id = "RD15_C_HOL_TP03"; // 소환하면 자기 Shield
            var m = Summon(id);
            var shield = Changes("Shield", m);
            Assert.AreEqual("3 1", string.Join(" ", shield.Select(e => e.DeltaValue)), "특성 3, 철 조각 1");
            Assert.AreEqual(BattleEventSource.Summon, shield[0].Source);
            Assert.AreEqual(m.SourceCard.InstanceId, shield[0].CardInstanceId);
            Assert.AreEqual(BattleEventSource.System, shield[1].Source, "유물이 더한 1은 몬스터 몫이 아니다");
            Assert.IsNull(shield[1].ActorEntityId);
            Assert.IsTrue(_ctx.OfficialRelics.N05Used);
        }
    }
}
