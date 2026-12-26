using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    public sealed class Imp091MonsterTraitTests
    {
        private const string Plain = "IMP091_PLAIN";
        private BattleContext _ctx;

        [SetUp]
        public void SetUp()
        {
            _ctx = new BattleContext(91) { Cards = StageOneCards.Create(), Evolution = new EvolutionCatalog() };
            _ctx.Cards.Add(new CardDefinition { Id = Plain, Class = "HOL", Type = CardType.Monster, Hp = 12, Atk = 1, Def = 0 });
            _ctx.Player = new RuntimePlayer("P", 80, new RuntimeDeck(Array.Empty<RuntimeCard>(), _ctx.Random));
            _ctx.BeginTurn();
        }

        [Test]
        public void OfficialBindMatchesAllStagingIdsAndKeepsArrayOrder()
        {
            var bound = new List<string>();
            foreach (var row in Imp088OfficialData.Rows(SchemaTableNames.AllyMonsterDef)
                .Where(r => r.Str("id").StartsWith("RD15_M_BEA_", StringComparison.Ordinal)
                    || r.Str("id").StartsWith("RD15_M_HOL_", StringComparison.Ordinal)))
            {
                var ids = OfficialRows.List(row, "effectIds")?.Select(x => (string)x).ToArray()
                    ?? (row.ContainsColumn("effectId") ? new[] { row.Str("effectId") } : Array.Empty<string>());
                var bundle = Bind(row);
                CollectionAssert.AreEqual(ids, bundle.Traits.Select(x => x.EffectId), row.Str("id"));
                bound.AddRange(ids);
            }
            Assert.AreEqual(34, bound.Count);
            CollectionAssert.AreEquivalent(OfficialBeaHolMonsterTraitFamily.AssignedEffectIds, bound);
        }

        [Test]
        public void MissingTamperedOrWrongOwnerEffectFailsClosed()
        {
            var owner = Imp088OfficialData.Row(SchemaTableNames.AllyMonsterDef, "RD15_M_BEA_NM06");
            var families = new[] { new OfficialBeaHolMonsterTraitFamily() };
            Assert.Throws<OfficialCombatDataException>(() => OfficialMonsterTraits.Bind(owner, Imp088OfficialData.Row));
            Assert.Throws<OfficialCombatDataException>(() => OfficialMonsterTraits.Bind(owner, (_, __) => null, families));
            var effect = Imp088OfficialData.Row(SchemaTableNames.EffectDef, "EFF.MON.BEA.NM06");
            var raw = effect.Columns.ToDictionary(k => k, k => { effect.TryGetRaw(k, out var value); return value; });
            raw["amount"] = 99;
            Assert.Throws<OfficialCombatDataException>(() => OfficialMonsterTraits.Bind(owner, (_, __) => new DataRow(raw), families));
            Assert.Throws<OfficialCombatDataException>(() => OfficialMonsterTraits.Bind(new DataRow(new Dictionary<string, object>
            {
                ["id"] = "RD15_M_BEA_NM01", ["kind"] = "Normal", ["classId"] = "CLASS.BEA", ["effectId"] = "EFF.MON.BEA.NM06"
            }), Imp088OfficialData.Row, families));
        }

        [TestCase("BEA_NM06", 2)]
        [TestCase("HOL_TP03", 3)]
        public void SummonShield(string code, int expected)
        {
            var owner = Summon(code);
            Assert.AreEqual(expected, Shield(owner));
        }

        [TestCase("HOL_NM06", 2)]
        [TestCase("HOL_NM09", 4)]
        [TestCase("HOL_TP02", 3)]
        public void SummonHealing(string code, int expected)
        {
            var ally = SummonPlain();
            ally.CurrentHP = 5;
            Summon(code, code == "HOL_TP02" ? null : ally);
            Assert.AreEqual(5 + expected, ally.CurrentHP);
        }

        [Test]
        public void SummonPurifiesAllPoisonAndRequiresAnEligibleSelectionWhenThereIsOne()
        {
            var ally = SummonPlain();
            ally.Statuses.Apply(StatusType.Poison, 9, _ctx);
            var card = InHand(Definition("HOL_NM08"));
            Assert.AreEqual(PlayResult.InvalidTarget, Play(card));
            Assert.AreEqual(9, ally.Statuses.Stacks(StatusType.Poison));
            Assert.AreEqual(PlayResult.Ok, Play(card, ally));
            Assert.AreEqual(0, ally.Statuses.Stacks(StatusType.Poison));
        }

        [Test]
        public void OptionalSummonHealingRejectsHealthySelectionButCanSummonWithoutCandidate()
        {
            var ally = SummonPlain();
            var card = InHand(Definition("HOL_NM06"));
            Assert.AreEqual(PlayResult.InvalidTarget, Play(card, ally));
            Assert.AreEqual(PlayResult.Ok, Play(card));
            Assert.AreEqual(12, ally.CurrentHP);
        }

        [TestCase("BEA_NM05", 1)]
        [TestCase("BEA_EV03", 2)]
        public void SurvivingDirectAttackAddsPoison(string code, int expected)
        {
            var owner = PlaceForm(code);
            var target = Enemy(SlotPosition.Front, 30);
            Round();
            Assert.IsTrue(_ctx.TryAttack(owner, target).Accepted);
            Assert.AreEqual(expected, target.Statuses.Stacks(StatusType.Poison));
        }

        [TestCase("BEA_NM07", 3, 0, 0)]
        [TestCase("BEA_NM09", 0, 1, 0)]
        [TestCase("BEA_EV02", 0, 1, 0)]
        [TestCase("BEA_EV04", 0, 0, 1)]
        [TestCase("BEA_TP03", 0, 2, 1)]
        [TestCase("BEA_EV07", 0, 2, 1)]
        public void DirectKillResolvesOfficialTrait(string code, int shield, int attack, int extra)
        {
            var owner = PlaceForm(code);
            var target = Enemy(SlotPosition.Front, 1);
            Enemy(SlotPosition.Middle, 100);
            Round();
            int before = owner.Attack.FinalValue;
            Assert.IsTrue(_ctx.TryAttack(owner, target).Accepted);
            Assert.IsTrue(target.DeathConfirmed);
            Assert.AreEqual(shield, Shield(owner));
            Assert.AreEqual(before + attack, owner.Attack.FinalValue);
            Assert.AreEqual(extra, owner.BonusAttacksThisTurn);
        }

        [TestCase("BEA_EV01", 2)]
        [TestCase("BEA_TP02", 4)]
        [TestCase("BEA_EV06", 6)]
        public void PlayerTurnStartShield(string code, int expected)
        {
            var owner = PlaceForm(code);
            Round();
            Assert.AreEqual(expected, Shield(owner));
        }

        [Test]
        public void WildGuardianSelectsEarliestActiveIncompleteAlly()
        {
            var inactive = Summon("BEA_NM01");
            _ctx.Evolution.AddStage(inactive.DataId, 2, requiresActivation: true);
            _ctx.Evolution.AddPath(inactive.DataId, "result-a", 1);
            var active = Summon("BEA_NM02");
            _ctx.Evolution.AddStage(active.DataId, 2);
            _ctx.Evolution.AddPath(active.DataId, "result-b", 1);
            var guardian = Summon("BEA_NM15");
            Round();
            Assert.AreEqual(0, Shield(inactive));
            Assert.AreEqual(2, Shield(active));
            Assert.AreEqual(0, Shield(guardian));
        }

        [TestCase("HOL_NM07", 2)]
        [TestCase("HOL_TP02", 4)]
        public void AutoHealChoosesGreatestMissingHpWithAppearanceTie(string code, int expected)
        {
            var first = SummonPlain();
            var second = SummonPlain();
            Summon(code);
            first.CurrentHP = second.CurrentHP = 5;
            Round();
            Assert.AreEqual(5 + expected, first.CurrentHP);
            Assert.AreEqual(5, second.CurrentHP);
        }

        [TestCase("BEA_NM14", 3, 0)]
        [TestCase("BEA_TP01", 3, 2)]
        [TestCase("BEA_EV05", 5, 2)]
        public void EvolvedAllyConsumesOneOrderedBundle(string code, int expectedShield, int expectedAttack)
        {
            PlaceForm(code);
            var subject = Summon("BEA_NM01");
            var next = Definition("BEA_EV01");
            Stage(subject, next, 2);
            _ctx.BeginTurn();
            Evolve(subject);
            Assert.AreEqual(0, Shield(subject), "진행도 증가에는 특성 없음");
            _ctx.BeginTurn();
            Evolve(subject);
            Assert.AreEqual(next.Id, subject.DataId);
            Assert.AreEqual(next.Atk + expectedAttack, subject.Attack.FinalValue);
            Assert.AreEqual(expectedShield, Shield(subject));
        }

        [TestCase("HOL_NM10", 5)]
        [TestCase("HOL_NM14", 4)]
        [TestCase("HOL_TP03", 3)]
        [TestCase("HOL_NM06", 0)]
        public void ReviveIsNewEntityButKeepsOriginalCard(string code, int expectedShield)
        {
            var original = Summon(code);
            var entity = original.EntityId;
            var card = original.SourceCard;
            var revived = ReviveAfterDeath(original);
            Assert.AreNotEqual(entity, revived.EntityId);
            Assert.AreSame(card, revived.SourceCard);
            Assert.AreEqual(expectedShield, Shield(revived));
            if (code == "HOL_TP03")
                Assert.AreEqual(0, Shield(ReviveAfterDeath(revived)), "소환과 첫 부활이 원본 한도 2회를 모두 사용");
        }

        [Test]
        public void RevivedJudgeWeakensEnemyMonstersButNotBoss()
        {
            var judge = Summon("HOL_NM11");
            var enemy = Enemy(SlotPosition.Front, 20);
            var boss = new RuntimeEnemy("B", "B", 30, 0, 0, true);
            Assert.IsTrue(_ctx.Field.PlaceBoss(boss, _ctx));
            Assert.AreEqual(0, enemy.Statuses.Stacks(StatusType.Weak));
            ReviveAfterDeath(judge);
            Assert.AreEqual(1, enemy.Statuses.Stacks(StatusType.Weak));
            Assert.AreEqual(0, boss.Statuses.Stacks(StatusType.Weak));
        }

        [Test]
        public void OtherRevivalShieldsResultAndDamagesEarliestEnemy()
        {
            Summon("HOL_NM12");
            Summon("HOL_NM13");
            var ally = SummonPlain();
            var enemy = Enemy(SlotPosition.Front, 20);
            var revived = ReviveAfterDeath(ally);
            Assert.AreEqual(3, Shield(revived));
            Assert.AreEqual(17, enemy.CurrentHP);
        }

        [Test]
        public void ChaplainSkipsUntargetableEnemyAndDoesNotSpendOnNegatedDamage()
        {
            Summon("HOL_NM13");
            var ally = SummonPlain();
            var hidden = Enemy(SlotPosition.Front, 20);
            var eligible = Enemy(SlotPosition.Middle, 20);
            hidden.Flags.Untargetable = true;
            eligible.Flags.Invincible = true;

            ally = ReviveAfterDeath(ally);
            Assert.AreEqual(20, eligible.CurrentHP);
            eligible.Flags.Invincible = false;
            ReviveAfterDeath(ally);
            Assert.AreEqual(20, hidden.CurrentHP);
            Assert.AreEqual(17, eligible.CurrentHP);
        }

        [TestCase("HOL_NM15", 4)]
        [TestCase("HOL_TP01", 3)]
        public void SelfRevivalHealsOtherAllies(string code, int expected)
        {
            var owner = Summon(code);
            var ally = SummonPlain();
            ally.CurrentHP = 4;
            var revived = ReviveAfterDeath(owner);
            Assert.AreEqual(4 + expected, ally.CurrentHP);
            Assert.AreEqual(0, Shield(revived), "발키리는 자기 부활에 지원 묶음을 쓰지 않는다");
        }

        [Test]
        public void FirstEligibleValkyrieBuffsExactlyOnceAndNextValkyrieTakesOver()
        {
            Summon("HOL_TP01");
            var ally = SummonPlain();
            for (int i = 0; i < 3; ++i) ally = ReviveAfterDeath(ally);
            var second = Summon("HOL_TP01");
            for (int i = 0; i < 3; ++i)
            {
                ally = ReviveAfterDeath(ally);
                Assert.AreEqual(3, Shield(ally));
                Assert.AreEqual(3, ally.Attack.FinalValue);
                Assert.AreEqual(0, Shield(second));
            }
            ally = ReviveAfterDeath(ally);
            Assert.AreEqual(0, Shield(ally));
            Assert.AreEqual(1, ally.Attack.FinalValue);
        }

        [Test]
        public void SanctuaryKnightOnlyReactsToPositiveOtherHeal()
        {
            var knight = Summon("HOL_TP03");
            var ally = SummonPlain();
            Run(c => c.Heal(ally, 4));
            Assert.AreEqual(3, Shield(knight));
            ally = ReviveAfterDeath(ally);
            Assert.AreEqual(3, Shield(knight), "부활은 회복이 아니다");
            knight.CurrentHP--;
            Run(c => c.Heal(knight, 4));
            Assert.AreEqual(3, Shield(knight), "자기 회복 제외");
            ally.CurrentHP -= 4;
            Run(c => c.Heal(ally, 2));
            Run(c => c.Heal(ally, 2));
            Assert.AreEqual(6, Shield(knight), "같은 라운드에 1회 소비");
        }

        [Test]
        public void DirectCoreHealUsesTheSameReactionQueue()
        {
            var knight = Summon("HOL_TP03");
            var ally = SummonPlain();
            ally.CurrentHP -= 3;
            _ctx.Heal(ally, 1);
            _ctx.Queue.Process();
            Assert.AreEqual(6, Shield(knight));
        }

        [Test]
        public void EvolvedGuardianPreservesSharedTwoOfThreeUsesAndCardIdentity()
        {
            var owner = Summon("BEA_TP02");
            var originalCard = owner.SourceCard;
            var entity = owner.EntityId;
            Stage(owner, Definition("BEA_EV06"), 1);
            Round();
            Round();
            Assert.AreEqual(8, Shield(owner));
            Evolve(owner);
            Assert.AreSame(originalCard, owner.SourceCard);
            Assert.AreEqual(entity, owner.EntityId);
            Round();
            Assert.AreEqual(14, Shield(owner));
            Round();
            Assert.AreEqual(14, Shield(owner));
        }

        [Test]
        public void GroupOneCountsF18OncePerBundleAndSurvivesEvolution()
        {
            var owner = Summon("BEA_TP01");
            Stage(owner, Definition("BEA_EV05"), 1);
            var subject = Summon("BEA_NM01");
            var forms = new[] { Definition("BEA_NM02"), Definition("BEA_NM03"), Definition("BEA_NM04"), Definition("BEA_NM05") };
            int[] shields = { 3, 8, 13, 13 };
            int[] attackBonuses = { 2, 4, 6, 6 };
            for (int i = 0; i < forms.Length; i++)
            {
                Stage(subject, forms[i], 1);
                _ctx.BeginTurn();
                Evolve(subject);
                if (i == 0) Evolve(owner);
                Assert.AreEqual(shields[i], Shield(subject));
                Assert.AreEqual(forms[i].Atk + attackBonuses[i], subject.Attack.FinalValue);
            }
        }

        [Test]
        public void GroupsThreeAndFourShareIndependentCombatAndRoundCounts()
        {
            var owner = Summon("BEA_TP03");
            var final = Definition("BEA_EV07");
            Stage(owner, final, 1);
            var first = Enemy(SlotPosition.Front, 1);
            var second = Enemy(SlotPosition.Middle, 1);
            var third = Enemy(SlotPosition.Back, 1);
            Enemy(SlotPosition.Extra1, 100);
            _ctx.BeginTurn();
            Assert.IsTrue(_ctx.TryAttack(owner, first).Accepted);
            Assert.AreEqual(1, owner.BonusAttacksThisTurn);

            Evolve(owner);
            Assert.IsTrue(_ctx.TryAttack(owner, second).Accepted);
            Assert.AreEqual(1, owner.BonusAttacksThisTurn, "GROUP-04 shares the same round before and after evolution");
            Assert.AreEqual(final.Atk + 4, owner.Attack.FinalValue, "GROUP-03 still has one combat use");
            _ctx.BeginTurn();
            Assert.IsTrue(_ctx.TryAttack(owner, third).Accepted);
            Assert.AreEqual(1, owner.BonusAttacksThisTurn, "GROUP-04 resets on the next round");
            Assert.AreEqual(final.Atk + 4, owner.Attack.FinalValue, "GROUP-03 remains exhausted");
        }

        [Test]
        public void FailedShieldGrantDoesNotConsumeAndTwoCopiesKeepTheirOwnGroupCounts()
        {
            var first = Summon("BEA_TP02");
            var second = Summon("BEA_TP02");
            first.Statuses.Apply(StatusType.Shield, 99, _ctx);
            Round();
            Round();
            Assert.AreEqual(99, Shield(first));
            Assert.AreEqual(8, Shield(second));
            first.Statuses.Remove(StatusType.Shield);
            Round();
            Round();
            Round();
            Assert.AreEqual(8, Shield(first));
            Assert.AreEqual(8, Shield(second));
            Assert.AreNotEqual(first.SourceCard.InstanceId, second.SourceCard.InstanceId);
        }

        [Test]
        public void EmptyOrBlockedAutoHealDoesNotUseAnEntityLimit()
        {
            var owner = Summon("HOL_NM07");
            var ally = SummonPlain();
            Round(); // full HP
            ally.CurrentHP = 3;
            ally.Flags.CannotHeal = true;
            Round();
            Assert.AreEqual(3, ally.CurrentHP);
            ally.Flags.CannotHeal = false;
            Round();
            Round();
            Round();
            Assert.AreEqual(7, ally.CurrentHP);
            Assert.AreEqual(Shield(owner), 0);
        }

        [Test]
        public void FailedRevivalDoesNotProduceSupportAndRk04HasExactlySixOfficialOwners()
        {
            Summon("HOL_TP01");
            var ally = SummonPlain();
            var rejected = new ReviveAction { Card = ally.SourceCard };
            Run(rejected.Execute);
            Assert.IsNull(rejected.Revived);
            Assert.AreEqual(0, Shield(ally));
            var owners = Imp088OfficialData.Rows(SchemaTableNames.AllyMonsterDef)
                .Where(row => row.Str("id").StartsWith("RD15_M_HOL_", StringComparison.Ordinal) && Bind(row).HasOwnOnReviveTrait)
                .Select(row => row.Str("id").Substring("RD15_M_HOL_".Length));
            CollectionAssert.AreEquivalent(new[] { "NM10", "NM11", "NM14", "NM15", "TP01", "TP03" }, owners);
        }

        private static OfficialMonsterTraitBundle Bind(DataRow row) => OfficialMonsterTraits.Bind(row,
            Imp088OfficialData.Row, new[] { new OfficialBeaHolMonsterTraitFamily() });

        private CardDefinition Definition(string code)
        {
            string id = "RD15_M_" + code;
            var existing = _ctx.Cards.Get(id);
            if (existing != null) return existing;
            var row = Imp088OfficialData.Row(SchemaTableNames.AllyMonsterDef, id);
            var def = new CardDefinition { Id = id, Class = row.Str("classId").Substring(6), Type = CardType.Monster,
                Hp = row.Int("hp"), Atk = row.Int("atk"), Def = row.Int("def"), Cost = 1 };
            OfficialMonsterTraits.AttachTo(def, Bind(row));
            _ctx.Cards.Add(def);
            return def;
        }

        private RuntimeCard NewCard(CardDefinition def)
        {
            var card = def.CreateCard(_ctx.Player.Deck.NextInstanceId(), false);
            card.IsFromRunDeck = true;
            return card;
        }

        private RuntimeCard InHand(CardDefinition def)
        {
            var card = NewCard(def);
            Assert.IsTrue(_ctx.Player.Deck.AddToHand(card));
            return card;
        }

        private PlayResult Play(RuntimeCard card, RuntimeMonster target = null)
        {
            _ctx.Player.CurrentCrystal = 10;
            return _ctx.PlayCard(new CardPlay { Card = card, Target = target });
        }

        private RuntimeMonster Summon(string code, RuntimeMonster target = null) => Summon(Definition(code), target);
        private RuntimeMonster SummonPlain() => Summon(_ctx.Cards.Get(Plain));

        private RuntimeMonster Summon(CardDefinition def, RuntimeMonster target = null)
        {
            var card = InHand(def);
            Assert.AreEqual(PlayResult.Ok, Play(card, target), def.Id);
            return _ctx.Allies.Single(a => ReferenceEquals(a.SourceCard, card));
        }

        private RuntimeMonster PlaceForm(string code)
        {
            if (!code.StartsWith("BEA_EV", StringComparison.Ordinal)) return Summon(code);
            var def = Definition(code);
            var unit = MonsterFactory.FromCard(_ctx, def, NewCard(def));
            Assert.IsTrue(_ctx.Field.AutoAllySlot().HasValue);
            _ctx.Field.Put((int)_ctx.Field.AutoAllySlot().Value, unit, _ctx);
            return unit;
        }

        private RuntimeEnemy Enemy(SlotPosition slot, int hp)
        {
            var enemy = new RuntimeEnemy("E" + slot, "TEST_E", hp, 0, 0, false);
            Assert.IsTrue(_ctx.Field.PlaceEnemy(enemy, slot, _ctx));
            return enemy;
        }

        private static int Shield(RuntimeMonster unit) => unit.Statuses.Stacks(StatusType.Shield);
        private void Round()
        {
            _ctx.RunSystemPhase("PlayerTurnStart", TurnFlow.ApplyPlayerTurnStart);
        }

        private void Run(Action<BattleContext> body) =>
            _ctx.ExecuteJudgment(new JudgmentInputRecord("IMP091"), c => c.Queue.EnqueueMain(
                new EffectAction(BattleActionType.Trigger, "IMP091Fixture", body)), JudgmentInputKind.System);

        private RuntimeMonster ReviveAfterDeath(RuntimeMonster unit)
        {
            var card = unit.SourceCard;
            Run(c => new DamageAction { Source = c.Player, Target = unit, BaseDamage = 999, IgnoreShield = true, IgnoreDefense = true }.Execute(c));
            Assert.AreEqual(CardZone.DiscardPile, card.Zone);
            Run(c => new ReviveAction { Card = card, ExpectedMark = card.DeathMark }.Execute(c));
            return _ctx.Allies.Single(a => ReferenceEquals(a.SourceCard, card));
        }

        private void Stage(RuntimeMonster owner, CardDefinition next, int rounds)
        {
            _ctx.Evolution.AddStage(owner.DataId, rounds);
            _ctx.Evolution.AddPath(owner.DataId, next.Id, 1);
        }

        private void Evolve(RuntimeMonster owner) => Run(c => new EvolutionAction
        {
            Unit = owner, ExpectedEntityId = owner.EntityId.Value, ExpectedStage = owner.EvolutionStage
        }.Execute(c));
    }
}
