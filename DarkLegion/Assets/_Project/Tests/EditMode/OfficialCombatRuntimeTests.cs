using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    public sealed class OfficialCombatRuntimeTests
    {
        internal static OfficialCatalog LoadCatalog()
        {
            var tables = Imp039eCommonCurseCardDataContractTests.BuildValidOfficialFullCatalogRows();
            var floorEffects = tables[SchemaTableNames.FloorEffectDef];
            int pressure = floorEffects.FindIndex(row => row.Str("id") == "FD.CRUSADE_PRESSURE");
            var original = floorEffects[pressure];
            var fields = original.Columns.ToDictionary(field => field, field =>
            {
                original.TryGetRaw(field, out object value);
                return value;
            });
            fields["effectId"] = "CrusadePressure";
            floorEffects[pressure] = new DataRow(fields);
            var documents = OfficialCatalogLoaderTests.ExporterDocuments(tables);
            string exported = System.Environment.GetEnvironmentVariable("DL_IMP087_TEST_EXPORT");
            if (!string.IsNullOrEmpty(exported))
            {
                foreach (string file in System.IO.Directory.EnumerateFiles(exported, "*.json"))
                    documents[System.IO.Path.GetFileName(file)] = System.IO.File.ReadAllText(file);
            }
            var result = OfficialCatalogLoader.Load(documents);
            Assert.That(result.IsValid, Is.True, string.Join("\n", result.Errors));
            return result.Catalog;
        }

        [Test]
        public void AllOfficialEncountersRunDeterministicallyWithoutLegacyKits()
        {
            var catalog = LoadCatalog();
            var combat = OfficialCombatCatalog.Create(catalog);
            Assert.That(combat.Enemies.Count, Is.EqualTo(25));
            Assert.That(combat.Encounters.Count, Is.EqualTo(25));
            Assert.That(combat.BossPatterns.Count, Is.EqualTo(5));
            foreach (var encounter in combat.Encounters)
            {
                var first = OfficialCombatSession.Create(catalog, encounter.Id, 123);
                var second = OfficialCombatSession.Create(catalog, encounter.Id, 123);
                Assert.That(first.Enemies.Select(enemy => enemy.DataId), Is.EqualTo(encounter.EnemyIds), encounter.Id);
                Assert.That(first.EnemyReserveQueueCount, Is.EqualTo(encounter.QueueEnemyIds.Count), encounter.Id);
                foreach (var battle in new[] { first, second })
                {
                    battle.Player = new RuntimePlayer("player", 1000, new RuntimeDeck(System.Array.Empty<RuntimeCard>(), battle.Random));
                    for (int i = 0; i < 12; i++)
                    {
                        battle.StartPlayerTurn();
                        battle.EndPlayerTurn();
                        Assert.That(battle.Queue.EmergencyStopped, Is.False, encounter.Id);
                    }
                    Assert.That(battle.Turn, Is.EqualTo(12), encounter.Id);
                }
                Assert.That(first.Player.CurrentHP, Is.LessThan(1000), encounter.Id);
                Assert.That(first.Player.CurrentHP, Is.EqualTo(second.Player.CurrentHP), encounter.Id);
                Assert.That(first.Enemies.Select(enemy => (enemy.DataId, enemy.CurrentHP)),
                    Is.EqualTo(second.Enemies.Select(enemy => (enemy.DataId, enemy.CurrentHP))), encounter.Id);
            }
            Assert.Throws<OfficialCombatDataException>(() => OfficialCombatSession.Create(catalog, "legacy", 123));
        }

        [TestCase(1, "5:Summon")]
        [TestCase(2, "5:Summon")]
        [TestCase(3, "2:AddCurseCard,4:AddCurseCard,5:Summon")]
        [TestCase(4, "3:Execution,5:Summon,6:Execution,9:Execution")]
        [TestCase(5, "4:AoE,6:Summon")]
        public void BossUsesTenFixedStepsThenRepeatsBasicAttack(int floor, string specialSteps)
        {
            var battle = OfficialCombatSession.Create(LoadCatalog(), $"ENC.F{floor}.B1", 123);
            battle.Player = new RuntimePlayer("player", 1000, new RuntimeDeck(System.Array.Empty<RuntimeCard>(), battle.Random));
            var boss = battle.Field.Boss;
            var seen = new System.Collections.Generic.List<string>();
            for (int step = 1; step <= 12; step++)
            {
                battle.StartPlayerTurn();
                var intent = battle.Intents[boss].Single();
                if (intent.ActionType != "Attack") seen.Add($"{step}:{intent.ActionType}");
                battle.EndPlayerTurn();
            }
            Assert.That(seen, Is.EqualTo(specialSteps.Split(',')));
            Assert.That(battle.Enemies.Count(enemy => enemy.SummonedBy == boss), Is.EqualTo(1));
        }

        [Test]
        public void CrusadePressureUsesDistinctRunSessionsAndRequiresAnActualIncrease()
        {
            var catalog = LoadCatalog();
            string RunBattle(int sessionSequence)
            {
                var ids = BattleIdRegistry.CreateStandalone("imp087-run", sessionSequence);
                var battle = OfficialCombatSession.Create(catalog, "ENC.F4.E1", 123, ids);
                battle.Player = new RuntimePlayer("player", 100, new RuntimeDeck(System.Array.Empty<RuntimeCard>(), battle.Random));
                battle.StartPlayerTurn();
                battle.EndPlayerTurn();

                battle.StartPlayerTurn();
                battle.Player.Statuses.Apply(StatusType.Vulnerable, 1, battle);
                battle.EndPlayerTurn();
                Assert.That(battle.PendingFloorDebuffCandidates, Is.Empty);

                battle.StartPlayerTurn();
                battle.Player.Statuses.Remove(StatusType.Vulnerable);
                battle.EndPlayerTurn();
                var candidate = battle.PendingFloorDebuffCandidates.Single();
                Assert.That(candidate.DefinitionId, Is.EqualTo("FD.CRUSADE_PRESSURE"));
                Assert.That(battle.TryInflictFloorDebuff(candidate.DefinitionId, candidate.CauseId),
                    Is.EqualTo(FloorDebuffAcquireResult.AlreadyPresent));
                return candidate.CauseId;
            }
            Assert.That(RunBattle(1), Is.Not.EqualTo(RunBattle(2)));
        }

        [TestCase(3, 4, 5)]
        [TestCase(10, 11, 11)]
        public void B5ReplacesOnlyTheNextOriginalBasicStep(int transitionRound, int firstRound, int areaRound)
        {
            var battle = OfficialCombatSession.Create(LoadCatalog(), "ENC.F5.B1", 123);
            // IMP-109 (UD-01 A, D-112): E3 B5(ATK 10)+N51(ATK 7)+N52(ATK 8) = 라운드당 25 피해이므로 11라운드 검증용 더미 HP를 500으로 둔다.
            battle.Player = new RuntimePlayer("player", 500, new RuntimeDeck(System.Array.Empty<RuntimeCard>(), battle.Random));
            var boss = battle.Field.Boss;
            for (int round = 1; round <= areaRound + 1; round++)
            {
                battle.StartPlayerTurn();
                var action = battle.Intents[boss].Single();
                if (round == transitionRound)
                {
                    // IMP-109 (UD-01 A, D-112): B5 MaxHP 50 -> 55, 2페이즈 절대 HP 임계값 25 이하 유지.
                    battle.Queue.EnqueueMain(new DamageAction { Target = boss, BaseDamage = 55 - 26, IgnoreDefense = true });
                    battle.Queue.Process();
                    Assert.That(battle.BossPhaseOf(boss), Is.EqualTo(1));
                    battle.Queue.EnqueueMain(new DamageAction { Target = boss, BaseDamage = 1, IgnoreDefense = true });
                    battle.Queue.Process();
                    Assert.That(battle.BossPhaseOf(boss), Is.EqualTo(2));
                    Assert.That(battle.Intents[boss].Single().ActionType, Is.EqualTo(action.ActionType));
                }
                if (firstRound < areaRound && round == firstRound)
                    Assert.That(action.ActionType, Is.EqualTo("Attack"));
                if (round == areaRound)
                    Assert.That((action.ActionType, action.Value), Is.EqualTo(("AoE", 4d)));
                if (round == 6)
                    Assert.That(action.ActionType, Is.EqualTo("Summon"));
                if (round == 12)
                    Assert.That(action.ActionType, Is.EqualTo("Attack"));
                battle.EndPlayerTurn();
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SummonBlockedBySlotsConsumesTheStepButStunDoesNot(bool stun)
        {
            var battle = OfficialCombatSession.Create(LoadCatalog(), "ENC.F3.E1", 123);
            battle.Player = new RuntimePlayer("player", 150, new RuntimeDeck(System.Array.Empty<RuntimeCard>(), battle.Random));
            var elite = battle.Enemies[0];
            if (stun)
                elite.Statuses.Apply(StatusType.Stun, 1, battle);
            else
            {
                Assert.True(battle.Field.PlaceEnemy(battle.OfficialCombat.CreateEnemy("RD16-N31"), null, battle));
                Assert.True(battle.Field.PlaceEnemy(battle.OfficialCombat.CreateEnemy("RD16-N31"), null, battle));
            }

            battle.StartPlayerTurn();
            battle.EndPlayerTurn();
            Assert.That(battle.Enemies.Any(enemy => enemy.SummonedBy == elite), Is.False);
            battle.StartPlayerTurn();
            Assert.That(battle.Intents[elite].Single().ActionType, Is.EqualTo(stun ? "Summon" : "AddCurseCard"));
            battle.EndPlayerTurn();
            Assert.That(battle.Enemies.Any(enemy => enemy.SummonedBy == elite), Is.EqualTo(stun));
        }

        [Test]
        public void L2RiderIsFirstAttackOnlyAndDirectCounterCanCancelTheSecondAttack()
        {
            var battle = OfficialCombatSession.Create(LoadCatalog(), "ENC.F2.E1", 123);
            battle.Player = new RuntimePlayer("player", 100, new RuntimeDeck(System.Array.Empty<RuntimeCard>(), battle.Random));
            var defender = new RuntimeMonster("defender", "NEC_MON_001", 60, 5, 0, null);
            var elite = battle.Enemies[0];
            battle.StartPlayerTurn();
            Assert.That(battle.Field.TrySummonAlly(defender, SlotPosition.Front, battle), Is.EqualTo(SummonResult.Placed));
            battle.Queue.Process();
            defender.Command = UnitCommand.Defend;
            battle.EndPlayerTurn();

            battle.StartPlayerTurn();
            ((RuntimeUnit)elite).CurrentHP = 1;
            defender.Command = UnitCommand.Defend;
            var intents = battle.IntentList.Where(x => x.ActorId.Equals(elite.EntityId.Value)).ToArray();
            Assert.That(intents.Select(x => x.StatusKind), Is.EqualTo(new StatusType?[] { StatusType.Poison, null }));
            battle.EndPlayerTurn();
            Assert.That(elite.IsDead, Is.True);
            Assert.That(battle.IntentStatusOf(intents[1].IntentId), Is.EqualTo(IntentExecutionStatus.ActorDied));
        }

        [Test]
        public void EliteConsumesFirstSummonAndUsesSecondActionForCurse()
        {
            var battle = OfficialCombatSession.Create(LoadCatalog(), "ENC.F3.E1", 123);
            battle.Player = new RuntimePlayer("player", 80, new RuntimeDeck(System.Array.Empty<RuntimeCard>(), battle.Random));
            battle.StartPlayerTurn();
            battle.EndPlayerTurn();
            Assert.That(battle.Enemies.Count(enemy => enemy.SummonedBy != null), Is.EqualTo(1));
            battle.StartPlayerTurn();
            battle.EndPlayerTurn();
            Assert.That(battle.Player.Deck.DiscardPile.Count(card => card.CardId == "CUR_001"), Is.EqualTo(1));
        }

        [Test]
        public void OfficialEncounterKeepsInitialGapsAndDuplicateReserves()
        {
            var battle = OfficialCombatSession.Create(LoadCatalog(), "ENC.F2.N3", 123);
            Assert.That(battle.Enemies.Select(enemy => enemy.DataId),
                Is.EqualTo(new[] { "RD16-N23", "RD16-N22" }));
            Assert.That(battle.OccupiedEnemySlotCount, Is.EqualTo(2));
            Assert.That(battle.EnemyReserveQueueCount, Is.EqualTo(2));
            battle.Player = new RuntimePlayer("player", 80, new RuntimeDeck(System.Array.Empty<RuntimeCard>(), battle.Random));
            battle.StartPlayerTurn();
            Assert.That(battle.Queue.EmergencyStopped, Is.False);
            Assert.That(battle.OccupiedEnemySlotCount, Is.EqualTo(2));
            var killed = battle.Enemies[0];
            battle.Queue.EnqueueMain(new DamageAction { Target = killed, BaseDamage = 30 });
            battle.Queue.Process();
            Assert.That(battle.EnemyReserveQueueCount, Is.EqualTo(1));
            Assert.That(battle.Field.At(TeamType.Enemy, SlotPosition.Front).DataId, Is.EqualTo("RD16-N21"));
            Assert.That(battle.OccupiedEnemySlotCount, Is.EqualTo(2));
        }
    }
}
