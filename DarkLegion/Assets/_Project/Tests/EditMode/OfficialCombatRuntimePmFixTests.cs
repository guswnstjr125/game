using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-087 PM-FIX-01 (#347, PR #349). 공식 전투 런타임의 능력치·카운터 5종·처형·저주·Vulnerable 성공·초기화 실패·방어형 도발 검증.
    /// 기대값은 런타임 변환 결과가 아니라 RD-16 공식 수치표와 RD-04 §6.6 카운터 표에서 독립적으로 적는다.
    /// 공식 데이터로 도달할 수 없는 경계(정의별 한도로 막히는 소환, 저주 안전 상한)만 테스트 안 합성 픽스처를 쓴다.
    /// </summary>
    public sealed class OfficialCombatRuntimePmFixTests
    {
        private static OfficialCatalog _catalog;
        private static OfficialCombatCatalog _combat;

        private static OfficialCatalog Catalog => _catalog ?? (_catalog = OfficialCombatRuntimeTests.LoadCatalog());
        private static OfficialCombatCatalog Combat => _combat ?? (_combat = OfficialCombatCatalog.Create(Catalog));

        // RD-16 공식 수치표 (PM-FIX-01 FIX-01 기대값). 런타임 변환 결과에서 만들지 않는다.
        private static readonly (string Id, OfficialEnemyKind Kind, int Hp, int Atk, int Def)[] OfficialStats =
        {
            ("RD16-N11", OfficialEnemyKind.Normal, 8, 2, 0), ("RD16-N12", OfficialEnemyKind.Normal, 10, 3, 0),
            ("RD16-N13", OfficialEnemyKind.Normal, 8, 2, 1), ("RD16-N21", OfficialEnemyKind.Normal, 14, 4, 0),
            ("RD16-N22", OfficialEnemyKind.Normal, 16, 7, 1), ("RD16-N23", OfficialEnemyKind.Normal, 19, 8, 0),
            ("RD16-N31", OfficialEnemyKind.Normal, 17, 4, 0), ("RD16-N32", OfficialEnemyKind.Normal, 19, 7, 1),
            ("RD16-N33", OfficialEnemyKind.Normal, 14, 8, 0), ("RD16-N41", OfficialEnemyKind.Normal, 20, 8, 1),
            ("RD16-N42", OfficialEnemyKind.Normal, 18, 4, 0), ("RD16-N43", OfficialEnemyKind.Normal, 23, 10, 0),
            ("RD16-N51", OfficialEnemyKind.Normal, 23, 7, 1), ("RD16-N52", OfficialEnemyKind.Normal, 20, 8, 0),
            ("RD16-N53", OfficialEnemyKind.Normal, 27, 4, 1),
            ("RD16-L1", OfficialEnemyKind.Elite, 16, 3, 1), ("RD16-L2", OfficialEnemyKind.Elite, 27, 4, 0),
            ("RD16-L3", OfficialEnemyKind.Elite, 24, 7, 1), ("RD16-L4", OfficialEnemyKind.Elite, 30, 9, 1),
            ("RD16-L5", OfficialEnemyKind.Elite, 32, 4, 1),
            ("RD16-B1", OfficialEnemyKind.Boss, 28, 3, 1), ("RD16-B2", OfficialEnemyKind.Boss, 35, 8, 1),
            ("RD16-B3", OfficialEnemyKind.Boss, 40, 9, 1), ("RD16-B4", OfficialEnemyKind.Boss, 46, 10, 1),
            ("RD16-B5", OfficialEnemyKind.Boss, 55, 10, 1),
        };

        // ---------- 픽스처 ----------

        private static BattleContext Session(OfficialCombatCatalog combat, OfficialEncounterDef encounter, int playerHp = 1000,
            IEnumerable<RuntimeCard> cards = null, BattleIdRegistry ids = null)
        {
            var battle = OfficialCombatSession.Create(combat, encounter, 123, ids);
            battle.Player = new RuntimePlayer("player", playerHp,
                new RuntimeDeck(cards ?? Array.Empty<RuntimeCard>(), battle.Random));
            return battle;
        }

        private static BattleContext Session(string encounterId, int playerHp = 1000) =>
            Session(Combat, Combat.Encounter(encounterId), playerHp);

        private static OfficialEncounterDef Synthetic(OfficialEncounterKind kind, int floor, string[] active, params string[] queue) =>
            new OfficialEncounterDef("SYN.PMFIX01", kind, floor, active, queue);

        private static OfficialEnemyDef Copy(OfficialEnemyDef d, string summonId = null, OfficialCurseSpec curse = null) =>
            new OfficialEnemyDef(d.Id, d.Kind, d.Floor, d.Hp, d.Atk, d.Def, d.AttackCount, d.DefensiveTaunt, d.AttackEffect,
                d.CombatSpawnLimit, d.FieldConcurrentLimit, summonId ?? d.SummonEnemyId, d.SummonCount, d.SummonCombatLimit,
                curse ?? d.Curse, d.CurseActionStep);

        /// <summary>공식 변환 결과에서 지정 적 정의만 바꾼 테스트 전용 카탈로그. 제품 데이터·스키마는 바꾸지 않는다.</summary>
        private static OfficialCombatCatalog WithEnemies(params OfficialEnemyDef[] replaced)
        {
            var enemies = Combat.Enemies.Select(e => replaced.FirstOrDefault(r => r.Id == e.Id) ?? e).ToList();
            var ctor = typeof(OfficialCombatCatalog).GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance, null,
                new[] { typeof(List<OfficialEnemyDef>), typeof(List<OfficialEncounterDef>), typeof(List<OfficialBossPattern>) }, null);
            Assert.That(ctor, Is.Not.Null);
            return (OfficialCombatCatalog)ctor.Invoke(new object[] { enemies, Combat.Encounters.ToList(), Combat.BossPatterns.ToList() });
        }

        private static void Round(BattleContext battle)
        {
            battle.StartPlayerTurn();
            EndTurn(battle);
        }

        /// <summary>아군 몬스터는 방어 명령으로 둔다. 일괄 공격의 반격 피해가 검증 대상 HP를 바꾸지 않게 한다.</summary>
        private static void EndTurn(BattleContext battle)
        {
            foreach (var ally in battle.Allies.Where(a => !a.IsDead)) ally.Command = UnitCommand.Defend;
            battle.EndPlayerTurn();
            Assert.That(battle.Queue.EmergencyStopped, Is.False);
        }

        private static void Kill(BattleContext battle, RuntimeUnit unit)
        {
            battle.Queue.EnqueueMain(new DamageAction { Target = unit, BaseDamage = 999, IgnoreDefense = true, IgnoreShield = true });
            battle.Queue.Process();
            Assert.That(unit.IsDead, Is.True);
        }

        private static RuntimeMonster Ally(BattleContext battle, string id, SlotPosition slot, int hp = 100, int def = 0)
        {
            var monster = new RuntimeMonster(id, "NEC_MON_001", hp, 1, def, null);
            Assert.That(battle.Field.TrySummonAlly(monster, slot, battle), Is.EqualTo(SummonResult.Placed));
            battle.Queue.Process();
            return monster;
        }

        private static EnemyIntent IntentOf(BattleContext battle, RuntimeEnemy enemy) =>
            battle.IntentList.Single(i => i.ActorId.Equals(enemy.EntityId.Value));

        private static IEnumerable<RuntimeCard> AllCards(RuntimeDeck deck) =>
            deck.DrawPile.Concat(deck.Hand).Concat(deck.DiscardPile).Concat(deck.ExhaustPile).Concat(deck.OnField)
                .Concat(deck.Destroyed).Concat(deck.InUse);

        private static void AssertOfficialStats(RuntimeEnemy enemy, string path)
        {
            var x = OfficialStats.Single(s => s.Id == enemy.DataId);
            string label = $"{enemy.DataId} ({path})";
            Assert.That(enemy.MaxHP.FinalValue, Is.EqualTo(x.Hp), label);
            Assert.That(enemy.CurrentHP, Is.EqualTo(x.Hp), label);
            Assert.That(enemy.Attack.FinalValue, Is.EqualTo(x.Atk), label);
            Assert.That(enemy.Defense.FinalValue, Is.EqualTo(x.Def), label);
            Assert.That(enemy.IsBoss, Is.EqualTo(x.Kind == OfficialEnemyKind.Boss), label);
        }

        // ---------- FIX-01 공식 능력치 ----------

        [Test]
        public void Fix01_AllOfficialEnemiesKeepUnscaledStatsWhenActiveRefilledOrSummoned()
        {
            Assert.That(Combat.Enemies.Select(e => e.Id), Is.EquivalentTo(OfficialStats.Select(s => s.Id)));
            Assert.That(OfficialStats.Count(s => s.Kind == OfficialEnemyKind.Normal), Is.EqualTo(15));
            Assert.That(OfficialStats.Count(s => s.Kind == OfficialEnemyKind.Elite), Is.EqualTo(5));
            Assert.That(OfficialStats.Count(s => s.Kind == OfficialEnemyKind.Boss), Is.EqualTo(5));
            foreach (var x in OfficialStats)
            {
                var def = Combat.Enemy(x.Id);
                Assert.That((def.Kind, def.Hp, def.Atk, def.Def), Is.EqualTo((x.Kind, x.Hp, x.Atk, x.Def)), x.Id);
            }

            var initial = new HashSet<string>();
            var refilled = new HashSet<string>();
            var summoned = new HashSet<string>();
            foreach (var encounter in Combat.Encounters)
            {
                var battle = Session(Combat, encounter);
                Assert.That(battle.EnemyKits, Is.Null, encounter.Id);
                battle.StartPlayerTurn();
                foreach (var enemy in battle.Enemies)
                {
                    AssertOfficialStats(enemy, encounter.Id + " initial");
                    initial.Add(enemy.DataId);
                }
                while (battle.EnemyReserveQueueCount > 0)
                {
                    var before = battle.Enemies.ToList();
                    Kill(battle, battle.Enemies.First(e => !e.IsDead && Combat.Enemy(e.DataId).Kind == OfficialEnemyKind.Normal));
                    foreach (var enemy in battle.Enemies.Except(before))
                    {
                        AssertOfficialStats(enemy, encounter.Id + " refill");
                        refilled.Add(enemy.DataId);
                    }
                }
                EndTurn(battle);
                if (encounter.Kind == OfficialEncounterKind.Normal) continue;

                for (int round = 2; round <= 6 && !battle.Enemies.Any(e => e.SummonedBy != null); round++) Round(battle);
                var minion = battle.Enemies.Single(e => e.SummonedBy != null);
                AssertOfficialStats(minion, encounter.Id + " summon");
                summoned.Add(minion.DataId);
            }
            Assert.That(initial.Union(refilled), Is.EquivalentTo(OfficialStats.Select(s => s.Id)));
            Assert.That(refilled, Is.Not.Empty);
            Assert.That(summoned, Is.SupersetOf(new[] { "RD16-N11", "RD16-N21", "RD16-N33", "RD16-N42", "RD16-N51", "RD16-N13" }));
        }

        // ---------- FIX-02 카운터 5종 ----------

        [Test]
        public void Fix02_CumulativeBudgetAndPerDefinitionReservationSurviveRefillAndDeath()
        {
            var battle = Session("ENC.F2.N3");
            var runtime = battle.OfficialCombat;
            Assert.That((battle.TotalSpawnedNonBossEnemies, battle.EnemyReserveQueueCount), Is.EqualTo((2, 2)));
            Assert.That(new[] { "RD16-N23", "RD16-N22", "RD16-N21" }.Select(runtime.AllocatedOf), Is.EqualTo(new[] { 1, 1, 2 }));
            battle.StartPlayerTurn();

            var front = battle.Field.At(TeamType.Enemy, SlotPosition.Front);
            Kill(battle, front);
            var refill = battle.Field.At(TeamType.Enemy, SlotPosition.Front);
            Assert.That(refill.DataId, Is.EqualTo("RD16-N21"));
            Assert.That((battle.TotalSpawnedNonBossEnemies, battle.EnemyReserveQueueCount), Is.EqualTo((3, 1)));
            Assert.That(runtime.AllocatedOf("RD16-N21"), Is.EqualTo(2), "충원은 이미 예약된 수");
            Assert.That(runtime.AllocatedOf("RD16-N23"), Is.EqualTo(1), "사망으로 줄지 않음");

            Kill(battle, refill);
            Assert.That((battle.TotalSpawnedNonBossEnemies, battle.EnemyReserveQueueCount), Is.EqualTo((4, 0)));
            Assert.That(battle.Enemies.Count(e => !e.IsDead), Is.EqualTo(2), "A는 누적이며 생존 수가 아니다");
            Assert.That(runtime.AllocatedOf("RD16-N21"), Is.EqualTo(2));
            Assert.That(battle.OccupiedEnemySlotCount, Is.EqualTo(2), "처음 빈 칸은 자동으로 채우지 않는다");
        }

        [Test]
        public void Fix02_RefillUsesOnlyTheReleasedSlotInQueueOrder()
        {
            var battle = Session(Combat, Synthetic(OfficialEncounterKind.Normal, 1,
                new[] { "RD16-N11", "RD16-N12" }, "RD16-N13", "RD16-N21", "RD16-N22"));
            battle.StartPlayerTurn();
            var second = battle.Field.At(TeamType.Enemy, SlotPosition.Middle);
            Assert.That(second.DataId, Is.EqualTo("RD16-N12"));
            Kill(battle, second);
            Assert.That(battle.Field.At(TeamType.Enemy, SlotPosition.Middle).DataId, Is.EqualTo("RD16-N13"));
            Kill(battle, battle.Field.At(TeamType.Enemy, SlotPosition.Front));
            Assert.That(battle.Field.At(TeamType.Enemy, SlotPosition.Front).DataId, Is.EqualTo("RD16-N21"));
            Assert.That(battle.EnemyReserveQueueCount, Is.EqualTo(1));
            Assert.That(battle.OccupiedEnemySlotCount, Is.EqualTo(2));
            Assert.That(battle.Field.At(TeamType.Enemy, SlotPosition.Back), Is.Null);
            Assert.That(battle.Field.At(TeamType.Enemy, SlotPosition.Extra1), Is.Null);
        }

        [Test]
        public void Fix02_InitialBudgetAllowsTenAndRejectsElevenWithoutReturningASession()
        {
            var four = Enumerable.Repeat("RD16-N11", 4).ToArray();
            var ten = Session(Combat, Synthetic(OfficialEncounterKind.Normal, 1, four, Enumerable.Repeat("RD16-N11", 6).ToArray()));
            Assert.That(ten.TotalSpawnedNonBossEnemies + ten.EnemyReserveQueueCount, Is.EqualTo(10));
            Assert.Throws<InvalidOperationException>(() => OfficialCombatSession.Create(Combat,
                Synthetic(OfficialEncounterKind.Normal, 1, four, Enumerable.Repeat("RD16-N11", 7).ToArray()), 123));
        }

        [Test]
        public void Fix02_SummonBlockedByBudgetConsumesAttemptAndStepWithoutAttacking()
        {
            var battle = Session(Combat, Synthetic(OfficialEncounterKind.Elite, 1, new[] { "RD16-L1" },
                Enumerable.Repeat("RD16-N11", 9).ToArray()));
            var elite = battle.Enemies.Single();
            Assert.That(battle.TotalSpawnedNonBossEnemies + battle.EnemyReserveQueueCount, Is.EqualTo(10));
            battle.StartPlayerTurn();
            Assert.That(battle.Intents[elite].Single().ActionType, Is.EqualTo("Summon"));
            EndTurn(battle);
            Assert.That(battle.Player.CurrentHP, Is.EqualTo(1000), "실패한 소환을 공격으로 대체하지 않는다");
            Assert.That((battle.OfficialCombat.SummonAttemptsOf(elite), battle.OfficialCombat.SummonSuccessesOf(elite)), Is.EqualTo((1, 0)));
            Assert.That(battle.Enemies.Count, Is.EqualTo(1));
            battle.StartPlayerTurn();
            Assert.That(battle.Intents[elite].Single().ActionType, Is.EqualTo("Attack"), "실행했으면 단계 소비");
        }

        [Test]
        public void Fix02_StunnedSummonConsumesNeitherAttemptNorStep()
        {
            var battle = Session(Combat, Synthetic(OfficialEncounterKind.Elite, 1, new[] { "RD16-L1" }));
            var elite = battle.Enemies.Single();
            elite.Statuses.Apply(StatusType.Stun, 1, battle);
            Round(battle);
            Assert.That((battle.OfficialCombat.SummonAttemptsOf(elite), battle.OfficialCombat.SummonSuccessesOf(elite)), Is.EqualTo((0, 0)));
            battle.StartPlayerTurn();
            Assert.That(battle.Intents[elite].Single().ActionType, Is.EqualTo("Summon"));
            EndTurn(battle);
            Assert.That((battle.OfficialCombat.SummonAttemptsOf(elite), battle.OfficialCombat.SummonSuccessesOf(elite)), Is.EqualTo((1, 1)));
        }

        [TestCase("RD16-N12", false)]
        [TestCase("RD16-N12", true)]
        [TestCase("RD16-N23", false)]
        [TestCase("RD16-N23", true)]
        [TestCase("RD16-N43", false)]
        [TestCase("RD16-N43", true)]
        [TestCase("RD16-N52", false)]
        [TestCase("RD16-N52", true)]
        public void Fix02_CombatSpawnLimitCountsReservationsAndIgnoresDeath(string limitedId, bool killReservedFirst)
        {
            var limited = Combat.Enemy(limitedId);
            Assert.That((limited.CombatSpawnLimit, limited.FieldConcurrentLimit), Is.EqualTo(((int?)1, (int?)null)));
            var combat = WithEnemies(Copy(Combat.Enemy("RD16-L1"), summonId: limitedId));

            var free = Session(combat, Synthetic(OfficialEncounterKind.Elite, limited.Floor, new[] { "RD16-L1" }));
            Round(free);
            Assert.That(free.OfficialCombat.AllocatedOf(limitedId), Is.EqualTo(1));
            Assert.That(free.OfficialCombat.SummonSuccessesOf(free.Enemies[0]), Is.EqualTo(1));

            var battle = Session(combat, Synthetic(OfficialEncounterKind.Elite, limited.Floor, new[] { "RD16-L1", limitedId }));
            var elite = battle.Enemies[0];
            battle.StartPlayerTurn();
            if (killReservedFirst) Kill(battle, battle.Enemies[1]);
            EndTurn(battle);
            Assert.That((battle.OfficialCombat.SummonAttemptsOf(elite), battle.OfficialCombat.SummonSuccessesOf(elite)), Is.EqualTo((1, 0)));
            Assert.That(battle.OfficialCombat.AllocatedOf(limitedId), Is.EqualTo(1));
            Assert.That(battle.Enemies.Count(e => e.SummonedBy != null), Is.EqualTo(0));
            Assert.That(battle.Player.CurrentHP, Is.EqualTo(1000 - (killReservedFirst ? 0 : limited.Atk)), "소환 실패를 공격으로 대체하지 않는다");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Fix02_FieldConcurrentLimitUsesLivingEnemies(bool killExistingFirst)
        {
            Assert.That(Combat.Enemy("RD16-N33").FieldConcurrentLimit, Is.EqualTo(1));
            Assert.That(Combat.Enemy("RD16-L3").SummonEnemyId, Is.EqualTo("RD16-N33"));
            var battle = Session(Combat, Synthetic(OfficialEncounterKind.Elite, 3, new[] { "RD16-L3", "RD16-N33" }));
            var elite = battle.Enemies[0];
            battle.StartPlayerTurn();
            if (killExistingFirst) Kill(battle, battle.Enemies[1]);
            EndTurn(battle);
            int success = killExistingFirst ? 1 : 0;
            Assert.That((battle.OfficialCombat.SummonAttemptsOf(elite), battle.OfficialCombat.SummonSuccessesOf(elite)), Is.EqualTo((1, success)));
            Assert.That(battle.OfficialCombat.AllocatedOf("RD16-N33"), Is.EqualTo(1 + success));
            Assert.That(battle.Enemies.Count(e => !e.IsDead && e.DataId == "RD16-N33"), Is.EqualTo(1));
        }

        [Test]
        public void Fix02_OfficialQueueHeadCanNeverBeBlockedByFieldConcurrentLimit()
        {
            var concurrent = Combat.Enemies.Where(e => e.FieldConcurrentLimit.HasValue).Select(e => e.Id).ToArray();
            Assert.That(concurrent, Is.EqualTo(new[] { "RD16-N33" }));
            var queued = Combat.Encounters.Where(e => e.QueueEnemyIds.Contains("RD16-N33")).ToArray();
            Assert.That(queued.Select(e => e.Id), Is.EqualTo(new[] { "ENC.F3.N2" }));
            foreach (var encounter in queued)
            {
                Assert.That(encounter.QueueEnemyIds.Count(id => id == "RD16-N33"), Is.EqualTo(1));
                Assert.That(encounter.EnemyIds, Does.Not.Contain("RD16-N33"));
                foreach (string id in encounter.EnemyIds.Concat(encounter.QueueEnemyIds))
                {
                    var def = Combat.Enemy(id);
                    Assert.That(def.SummonEnemyId, Is.Not.EqualTo("RD16-N33"), id);
                    if (def.Kind == OfficialEnemyKind.Boss)
                        Assert.That(Combat.BossPatternOf(id).Steps.Select(s => s.SpawnEnemyId), Does.Not.Contain("RD16-N33"));
                }
            }

            var battle = Session("ENC.F3.N2");
            battle.StartPlayerTurn();
            Kill(battle, battle.Field.At(TeamType.Enemy, SlotPosition.Front));
            Assert.That(battle.Field.At(TeamType.Enemy, SlotPosition.Front).DataId, Is.EqualTo("RD16-N33"));
            Assert.That(battle.Queue.EmergencyStopped, Is.False);
        }

        [Test]
        public void Fix02_SummonedEnemyDoesNotActInItsSpawnRound()
        {
            var battle = Session("ENC.F1.E1");
            var elite = battle.Enemies[0];
            Assert.That((battle.TotalSpawnedNonBossEnemies, battle.OfficialCombat.AllocatedOf("RD16-N11")), Is.EqualTo((2, 1)));
            Round(battle);
            var minion = battle.Enemies.Single(e => e.SummonedBy == elite);
            Assert.That(battle.IntentList.Any(i => i.ActorId.Equals(minion.EntityId.Value)), Is.False);
            Assert.That((battle.TotalSpawnedNonBossEnemies, battle.OfficialCombat.AllocatedOf("RD16-N11")), Is.EqualTo((3, 2)));
            battle.StartPlayerTurn();
            Assert.That(battle.Intents.ContainsKey(minion), Is.True);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Fix02_BossHasIndependentSlotAndIsExemptFromTheTenBudget(bool fillSlots)
        {
            var battle = Session("ENC.F1.B1");
            var boss = battle.Field.Boss;
            Assert.That(boss.DataId, Is.EqualTo("RD16-B1"));
            Assert.That(battle.Field.PositionOf(boss).HasValue, Is.False);
            Assert.That(battle.OccupiedEnemySlotCount, Is.EqualTo(1));
            if (fillSlots)
                for (int i = 0; i < 3; i++)
                    Assert.That(battle.Field.PlaceEnemy(battle.OfficialCombat.CreateEnemy("RD16-N11"), null, battle), Is.True);
            for (int round = 1; round <= 5; round++) Round(battle);
            int success = fillSlots ? 0 : 1;
            Assert.That((battle.OfficialCombat.SummonAttemptsOf(boss), battle.OfficialCombat.SummonSuccessesOf(boss)), Is.EqualTo((1, success)));
            Assert.That(battle.OccupiedEnemySlotCount, Is.EqualTo(fillSlots ? 4 : 2));
            Assert.That(battle.TotalSpawnedNonBossEnemies, Is.EqualTo(0), "보스전은 A + Q 카운터를 쓰지 않는다");
            battle.StartPlayerTurn();
            Assert.That(battle.Intents[boss].Single().ActionType, Is.EqualTo("Attack"));
        }

        // ---------- FIX-03 B4 처형 ----------

        private static (BattleContext battle, RuntimeEnemy boss) B4AtExecutionStep(params Func<BattleContext, RuntimeMonster>[] allies)
        {
            var battle = Session("ENC.F4.B1");
            var boss = battle.Field.Boss;
            battle.StartPlayerTurn();
            // IMP-109 (UD-01 A, D-112): ENC.F4.B1 시작 하수인이 2기(N42, N43)이므로 비보스 적 전원을 제거한다.
            var minions = battle.Enemies.Where(e => !e.IsBoss).ToArray();
            Assert.That(minions.Select(e => e.DataId), Is.EqualTo(new[] { "RD16-N42", "RD16-N43" }));
            foreach (var minion in minions) Kill(battle, minion);
            foreach (var ally in allies) ally(battle);
            EndTurn(battle);
            Round(battle);
            battle.StartPlayerTurn();
            Assert.That(battle.Intents[boss].Single().ActionType, Is.EqualTo("Execution"));
            return (battle, boss);
        }

        [TestCase(10)]
        [TestCase(9)]
        [TestCase(1)]
        public void Fix03_B4ExecutesAllyMonsterAtOrBelowHalfIgnoringDefenseAndShield(int hp)
        {
            RuntimeMonster ally = null;
            var (battle, boss) = B4AtExecutionStep(b => ally = Ally(b, "ally", SlotPosition.Front, hp: 20, def: 3));
            var intent = IntentOf(battle, boss);
            Assert.That(intent.TargetId, Is.EqualTo(ally.EntityId));
            ((RuntimeUnit)ally).CurrentHP = hp;
            ally.Statuses.Apply(StatusType.Shield, 50, battle);
            EndTurn(battle);
            Assert.That((ally.IsDead, ally.CurrentHP), Is.EqualTo((true, 0)));
            Assert.That(battle.IntentStatusOf(intent.IntentId), Is.EqualTo(IntentExecutionStatus.Executed));
        }

        [Test]
        public void Fix03_B4UsesANormalDirectAttackAboveHalf()
        {
            RuntimeMonster ally = null;
            var (battle, boss) = B4AtExecutionStep(b => ally = Ally(b, "ally", SlotPosition.Front, hp: 20));
            var intent = IntentOf(battle, boss);
            ((RuntimeUnit)ally).CurrentHP = 11;
            EndTurn(battle);
            Assert.That(battle.IntentStatusOf(intent.IntentId), Is.EqualTo(IntentExecutionStatus.Executed));
            Assert.That(ally.IsDead, Is.False, "HP 11/20은 처형 대상이 아니다");
            Assert.That(ally.CurrentHP, Is.InRange(1, 10), "같은 단계의 일반 직접 공격");
        }

        [Test]
        public void Fix03_B4AttacksThePlayerNormallyEvenAtLowHp()
        {
            var (battle, boss) = B4AtExecutionStep();
            Assert.That(IntentOf(battle, boss).TargetId, Is.EqualTo(battle.Player.EntityId));
            ((RuntimeUnit)battle.Player).CurrentHP = 10;
            EndTurn(battle);
            Assert.That(battle.Player.CurrentHP, Is.EqualTo(10 - boss.Attack.FinalValue));
        }

        [TestCase(10, true)]
        [TestCase(11, false)]
        public void Fix03_B4JudgesTheRetargetedMonsterAtExecutionTime(int otherHp, bool executes)
        {
            var (battle, boss) = B4AtExecutionStep(
                b => Ally(b, "a", SlotPosition.Front, hp: 20),
                b => Ally(b, "b", SlotPosition.Middle, hp: 20));
            var intent = IntentOf(battle, boss);
            var planned = battle.Allies.Single(a => a.EntityId.Equals(intent.TargetId));
            var other = battle.Allies.Single(a => a != planned);
            ((RuntimeUnit)planned).CurrentHP = 5;
            ((RuntimeUnit)other).CurrentHP = otherHp;
            Kill(battle, planned);
            EndTurn(battle);
            Assert.That(battle.IntentStatusOf(intent.IntentId), Is.EqualTo(IntentExecutionStatus.ExecutedAfterRetarget));
            Assert.That(other.IsDead, Is.EqualTo(executes));
            if (executes) Assert.That(other.CurrentHP, Is.EqualTo(0));
            else Assert.That(other.CurrentHP, Is.InRange(1, otherHp - 1));
        }

        // ---------- FIX-04 L3·B3 저주 ----------

        private static RuntimeCard[] CurseCards(BattleContext battle) =>
            AllCards(battle.Player.Deck).Where(c => c.CardId == "CUR_001").ToArray();

        [Test]
        public void Fix04_L3CursesOnItsSecondActualActionIntoDiscardWithIdentity()
        {
            var battle = Session("ENC.F3.E1");
            var elite = battle.Enemies[0];
            var spec = Combat.Enemy("RD16-L3").Curse;
            Assert.That((spec.CardId, spec.CreateCount, spec.Destination, spec.BattleSafetyCap), Is.EqualTo(("CUR_001", 1, CardZone.DiscardPile, 3)));
            var sink = new RecordingBattleEventSink();
            battle.EventSink = sink;
            Round(battle);
            elite.Statuses.Apply(StatusType.Stun, 1, battle);
            int blockedRounds = 0;
            for (int round = 0; round < 4; round++)
            {
                battle.StartPlayerTurn();
                bool blocked = !battle.Intents.ContainsKey(elite);
                if (!blocked) Assert.That(battle.Intents[elite].Single().ActionType, Is.EqualTo("AddCurseCard"), "두 번째 실제 행동");
                EndTurn(battle);
                if (!blocked) break;
                blockedRounds++;
                Assert.That(CurseCards(battle), Is.Empty, "Stun은 행동 단계를 소비하지 않는다");
            }
            Assert.That(blockedRounds, Is.GreaterThan(0));
            var curse = CurseCards(battle).Single();
            Assert.That(curse.Zone, Is.EqualTo(CardZone.DiscardPile));
            Assert.That(battle.Player.Deck.DrawPile, Has.No.Member(curse));
            Assert.That(curse.BattleCardId.HasValue, Is.True);
            Assert.That(curse.CreationEffectId, Is.EqualTo(spec.HandlerId));
            Assert.That(sink.SnapshotAllEvents().Count(e => e.Kind == BattleEventKind.CardCreated
                && e.CardInstanceId == curse.InstanceId && e.DetailCode == "BattleGenerated:CUR_001>DiscardPile"
                && e.ResolutionReason == spec.HandlerId), Is.EqualTo(1));
            Round(battle);
            Assert.That(CurseCards(battle).Length, Is.EqualTo(1));
        }

        [Test]
        public void Fix04_B3CursesOnStepsTwoAndFour()
        {
            var battle = Session("ENC.F3.B1");
            var counts = new List<int>();
            for (int round = 1; round <= 6; round++)
            {
                Round(battle);
                counts.Add(CurseCards(battle).Count(c => c.Zone == CardZone.DiscardPile));
            }
            Assert.That(counts, Is.EqualTo(new[] { 0, 1, 1, 2, 2, 2 }));
        }

        [Test]
        public void Fix04_BattleCurseSafetyCapStopsAtThree()
        {
            var l3 = Combat.Enemy("RD16-L3");
            var spec = l3.Curse;
            var combat = WithEnemies(Copy(l3, curse: new OfficialCurseSpec(spec.HandlerId, spec.CardId, 5, spec.Destination, spec.BattleSafetyCap, spec.Card)));
            var battle = Session(combat, Combat.Encounter("ENC.F3.E1"));
            Round(battle);
            Round(battle);
            Assert.That(CurseCards(battle).Length, Is.EqualTo(3));
            Assert.That(battle.OfficialCombat.BattleCurseCount, Is.EqualTo(3));
        }

        [Test]
        public void Fix04_NoCurseIsCreatedAfterThePlayerDies()
        {
            var battle = Session(Combat, Synthetic(OfficialEncounterKind.Elite, 3, new[] { "RD16-N33", "RD16-L3" }), playerHp: 100);
            Round(battle);
            battle.StartPlayerTurn();
            ((RuntimeUnit)battle.Player).CurrentHP = 1;
            EndTurn(battle);
            Assert.That(battle.Player.IsDead, Is.True);
            Assert.That(CurseCards(battle), Is.Empty);
            Assert.That(battle.OfficialCombat == null || battle.OfficialCombat.BattleCurseCount == 0, Is.True);
        }

        [Test]
        public void Fix04_BattleEndRemovesGeneratedCursesAndKeepsThePermanentDeck()
        {
            var card = Combat.Enemy("RD16-L3").Curse.Card.CreateCard(900, upgraded: false);
            card.IsFromRunDeck = true;
            var battle = Session(Combat, Combat.Encounter("ENC.F3.E1"), cards: new[] { card });
            Round(battle);
            Round(battle);
            Assert.That(CurseCards(battle).Length, Is.EqualTo(2));
            battle.CloseSession();
            Assert.That(CurseCards(battle), Is.EqualTo(new[] { card }));
            Assert.That(card.BattleCardId.HasValue, Is.False);
        }

        // ---------- FIX-05 L4 Vulnerable·성전 압박 ----------

        private static PendingFloorDebuffCandidate[] Pressure(BattleContext battle) =>
            battle.PendingFloorDebuffCandidates.Where(c => c.DefinitionId == "FD.CRUSADE_PRESSURE").ToArray();

        [Test]
        public void Fix05_MonsterTargetSucceedsOncePerBattleWithoutPlayerVulnerableThisBattle()
        {
            var ids = BattleIdRegistry.CreateStandalone("pmfix01-run", 3);
            var battle = Session(Combat, Combat.Encounter("ENC.F4.E1"), ids: ids);
            RuntimeMonster ally = null;
            battle.StartPlayerTurn();
            ally = Ally(battle, "ally", SlotPosition.Front);
            EndTurn(battle);
            Assert.That(Pressure(battle), Is.Empty, "소환 단계에서는 발동하지 않는다");

            Round(battle);
            var candidate = Pressure(battle).Single();
            Assert.That(ally.Statuses.Stacks(StatusType.Vulnerable), Is.GreaterThan(0));
            Assert.That(battle.Player.Statuses.Has(StatusType.Vulnerable), Is.False, "층 디버프는 다음 전투부터");
            Assert.That((candidate.EffectKind, candidate.Value, candidate.SourceKind, candidate.Floor),
                Is.EqualTo((FloorDebuffEffectKind.BattleStartPlayerVulnerable, 1, FloorDebuffSourceKind.EliteBattle, 4)));
            Assert.That(candidate.CauseId, Does.StartWith($"Battle:{battle.SessionId}:"));
            Assert.That(battle.OfficialCombat.EffectSuccessesOf("EFF.ENE.L4"), Is.EqualTo(1));

            ally.Statuses.Remove(StatusType.Vulnerable);
            Round(battle);
            Assert.That(Pressure(battle).Length, Is.EqualTo(1));
            Assert.That(battle.OfficialCombat.EffectSuccessesOf("EFF.ENE.L4"), Is.EqualTo(1), "전투당 1회");
        }

        [Test]
        public void Fix05_DeadTargetAndStunDoNotConsumeTheSuccess()
        {
            var battle = Session("ENC.F4.E1");
            var elite = battle.Enemies[0];
            RuntimeMonster ally = null;
            battle.StartPlayerTurn();
            ally = Ally(battle, "ally", SlotPosition.Front);
            EndTurn(battle);

            battle.StartPlayerTurn();
            var attack = IntentOf(battle, elite);
            Assert.That(attack.TargetId, Is.EqualTo(ally.EntityId));
            ((RuntimeUnit)ally).CurrentHP = 1;
            EndTurn(battle);
            Assert.That(battle.IntentStatusOf(attack.IntentId), Is.EqualTo(IntentExecutionStatus.Executed));
            Assert.That(ally.IsDead, Is.True);
            Assert.That(Pressure(battle), Is.Empty, "사망한 대상은 성공이 아니다");

            elite.Statuses.Apply(StatusType.Stun, 1, battle);
            int blockedRounds = 0;
            for (int round = 0; round < 4; round++)
            {
                battle.StartPlayerTurn();
                bool blocked = !battle.Intents.ContainsKey(elite);
                battle.Player.Statuses.Remove(StatusType.Vulnerable);
                EndTurn(battle);
                if (!blocked) break;
                blockedRounds++;
                Assert.That(Pressure(battle), Is.Empty);
                Assert.That(battle.OfficialCombat.EffectSuccessesOf("EFF.ENE.L4"), Is.EqualTo(0));
            }
            Assert.That(blockedRounds, Is.GreaterThan(0));
            Assert.That(Pressure(battle).Length, Is.EqualTo(1));
        }

        [Test]
        public void Fix05_ZeroDamageStillSucceedsAndExistingPressureIsNotDuplicated()
        {
            var battle = Session("ENC.F4.E1");
            Assert.That(battle.TryInflictFloorDebuff("FD.CRUSADE_PRESSURE", "pre-existing"), Is.EqualTo(FloorDebuffAcquireResult.Ok));
            Round(battle);
            battle.StartPlayerTurn();
            battle.Player.Statuses.Remove(StatusType.Vulnerable);
            battle.Player.Statuses.Apply(StatusType.Shield, 100, battle);
            int hp = battle.Player.CurrentHP;
            EndTurn(battle);
            Assert.That(battle.Player.CurrentHP, Is.EqualTo(hp), "피해 0");
            Assert.That(battle.OfficialCombat.EffectSuccessesOf("EFF.ENE.L4"), Is.EqualTo(1));
            Assert.That(Pressure(battle).Select(c => c.CauseId), Is.EqualTo(new[] { "pre-existing" }));
        }

        // ---------- FIX-06 A 초기화 실패 ----------

        [Test]
        public void Fix06A_BossFormationThatCannotBePlacedFailsInsteadOfDroppingMinions()
        {
            var encounter = Synthetic(OfficialEncounterKind.Boss, 1, new[] { "RD16-B1" }.Concat(Enumerable.Repeat("RD16-N11", 5)).ToArray());
            Assert.Throws<InvalidOperationException>(() => OfficialCombatSession.Create(Combat, encounter, 123));
        }

        [Test]
        public void Fix06A_ActiveFormationOverflowIsNotSilentlyQueued()
        {
            var encounter = Synthetic(OfficialEncounterKind.Normal, 1, Enumerable.Repeat("RD16-N11", 5).ToArray());
            Assert.Throws<InvalidOperationException>(() => OfficialCombatSession.Create(Combat, encounter, 123));
        }

        [Test]
        public void Fix06A_UnknownEnemyAndEncounterFailWithoutLegacyFallback()
        {
            Assert.Throws<OfficialCombatDataException>(() => OfficialCombatSession.Create(Combat,
                Synthetic(OfficialEncounterKind.Normal, 1, new[] { "RD16-N11" }, "NEC_MON_001"), 123));
            Assert.Throws<OfficialCombatDataException>(() => OfficialCombatSession.Create(Catalog, "ENC.F9.N9", 123));
            Assert.Throws<ArgumentNullException>(() => OfficialCombatSession.Create((OfficialCatalog)null, "ENC.F1.N1", 123));
        }

        // ---------- FIX-06 B 방어형 도발 ----------

        [Test]
        public void Fix06B_DefensiveTauntAppliesToInitialRefilledAndSummonedAndPersists()
        {
            Assert.That(Combat.Enemies.Where(e => e.DefensiveTaunt).Select(e => e.Id), Is.EquivalentTo(new[] { "RD16-N13", "RD16-L1" }));

            var elite = Session("ENC.F1.E1");
            var l1 = elite.Enemies[0];
            var n13 = elite.Enemies[1];
            Assert.That(new[] { l1, n13 }.All(e => e.Statuses.Has(StatusType.Taunt)), Is.True);
            for (int round = 1; round <= 6; round++) Round(elite);
            Assert.That(new[] { l1, n13 }.All(e => e.Statuses.Has(StatusType.Taunt)), Is.True, "라운드가 지나도 유지");
            var summonedN11 = elite.Enemies.Single(e => e.SummonedBy == l1);
            Assert.That(summonedN11.Statuses.Has(StatusType.Taunt), Is.False);
            elite.StartPlayerTurn();
            Assert.That(TurnFlow.DefaultAllyTarget(elite), Is.SameAs(l1));
            Kill(elite, l1);
            Assert.That(TurnFlow.DefaultAllyTarget(elite), Is.SameAs(n13));
            Kill(elite, n13);
            var refilled = elite.Enemies.Single(e => e.DataId == "RD16-N11" && e.SummonedBy == null);
            Assert.That(refilled.Statuses.Has(StatusType.Taunt), Is.False);
            Assert.That(TurnFlow.DefaultAllyTarget(elite).Statuses.Has(StatusType.Taunt), Is.False, "사망한 도발 적은 대상 규칙에서 빠진다");

            var refill = Session(Combat, Synthetic(OfficialEncounterKind.Normal, 1, new[] { "RD16-N11" }, "RD16-N13"));
            refill.StartPlayerTurn();
            Kill(refill, refill.Enemies[0]);
            Assert.That(refill.Enemies.Single(e => !e.IsDead).Statuses.Has(StatusType.Taunt), Is.True);

            var boss = Session("ENC.F1.B1");
            for (int round = 1; round <= 5; round++) Round(boss);
            Assert.That(boss.Enemies.Single(e => e.SummonedBy == boss.Field.Boss).Statuses.Has(StatusType.Taunt), Is.True);
            Assert.That(boss.Field.Boss.Statuses.Has(StatusType.Taunt), Is.False);
        }
    }
}
