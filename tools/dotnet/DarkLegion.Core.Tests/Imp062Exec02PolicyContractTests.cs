using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using DarkLegion.Sim;
using NUnit.Framework;

namespace DarkLegion.Core.Tests
{
    /// <summary>
    /// IMP-062 EXEC-02 FIX-01·02: 공식 정책의 보호 조건(RD-21 §20.2)은 공격을 내리는 방법이 바뀌어도 같아야 하고,
    /// NEC 연계는 잃지 않아도 되는 공격을 버리지 않아야 한다.
    /// </summary>
    [TestFixture]
    public sealed class Imp062Exec02PolicyContractTests
    {
        private static readonly OfficialProductCatalog Catalog = DesignDataFiles.LoadOfficial();
        private const OfficialSimCommandKind Step = OfficialSimCommandKind.AutoAttackStep;
        private const OfficialSimCommandKind All = OfficialSimCommandKind.AutoAttackAll;
        private const OfficialSimCommandKind Attack = OfficialSimCommandKind.Attack;
        private const OfficialSimCommandKind EndTurn = OfficialSimCommandKind.EndTurn;

        /// <summary>정책마다 반격 사망에서 지켜야 하는 아군: 융합 재료, 진화할 어린 늑대, 생존 정책의 모든 아군.</summary>
        private static readonly object[] Protected =
        {
            new object[] { "ELE", OfficialStrategyPolicyIds.Synergy, "RD15_C_ELE_NM10" },
            new object[] { "BEA", OfficialStrategyPolicyIds.Synergy, "RD15_C_BEA_SM01" },
            new object[] { "HOL", OfficialStrategyPolicyIds.Survive, "RD15_C_HOL_NM01" },
            new object[] { "NEC", OfficialStrategyPolicyIds.Survive, "RD15_C_NEC_NM01" }
        };

        // ---------- FIX-01 자동 공격 ----------

        [TestCaseSource(nameof(Protected))]
        public void DoomedAlly_IsNotSentByAnyKindOfAttack(string classId, string policyId, string cardId)
        {
            var t = new Table(classId, policyId);
            var ally = t.Ally(cardId, hp: 1);
            t.Enemy(hp: 40, atk: 9);
            Assert.That(t.Legal().Select(c => c.Kind), Is.SupersetOf(new[] { Attack, Step, All, EndTurn }), "세 가지 공격이 모두 합법이어야 시험이 성립한다");
            Assert.That(t.Choose().Kind, Is.EqualTo(EndTurn));
            Assert.That(t.Choose(Step, EndTurn).Kind, Is.EqualTo(EndTurn), "한 단계 자동 공격");
            Assert.That(t.Choose(All, EndTurn).Kind, Is.EqualTo(EndTurn), "전체 자동 공격");
            t.PlayTurn();
            Assert.That((ally.IsDead, ally.RemainingAttacks), Is.EqualTo((false, 1)));
        }

        [TestCaseSource(nameof(Protected))]
        public void MixedBoard_SafeAllyStillAttacks_AndDoomedAllyStaysHome(string classId, string policyId, string cardId)
        {
            foreach (bool doomedFirst in new[] { true, false })
            {
                var t = new Table(classId, policyId);
                var doomed = doomedFirst ? t.Ally(cardId, hp: 1) : null;
                var safe = t.Ally("RD15_C_G01", hp: 30);
                doomed ??= t.Ally(cardId, hp: 1);
                t.Enemy(hp: 60, atk: 9);
                // 자동 공격은 먼저 나온 아군부터 보낸다 (RD05-R14).
                Assert.That(t.Choose(Step, EndTurn).Kind, Is.EqualTo(doomedFirst ? EndTurn : Step), "먼저 나갈 아군이 안전할 때만 한 단계 자동 공격을 쓴다");
                Assert.That(t.Choose(All, EndTurn).Kind, Is.EqualTo(EndTurn), "전체 자동 공격은 죽을 아군까지 보낸다");
                var first = t.Choose();
                Assert.That((first.Kind, first.AttackerUnitId), Is.EqualTo((Attack, safe.UnitId)));
                t.PlayTurn();
                Assert.That((safe.RemainingAttacks, doomed.RemainingAttacks, doomed.IsDead), Is.EqualTo((0, 1, false)));
            }
        }

        [TestCaseSource(nameof(Protected))]
        public void SafeBoard_KeepsEveryAttack_AndAutoAttackStaysUsable(string classId, string policyId, string cardId)
        {
            var t = new Table(classId, policyId);
            var a = t.Ally(cardId, hp: 30);
            var b = t.Ally("RD15_C_G01", hp: 30);
            t.Enemy(hp: 90, atk: 3);
            Assert.That(t.Choose(Step, EndTurn).Kind, Is.EqualTo(Step));
            Assert.That(t.Choose(All, EndTurn).Kind, Is.EqualTo(All));
            Assert.That(t.Choose().Kind, Is.EqualTo(Attack));
            t.PlayTurn();
            Assert.That((a.RemainingAttacks, b.RemainingAttacks), Is.EqualTo((0, 0)));
        }

        [TestCaseSource(nameof(Protected))]
        public void KillingBlow_TakesNoCounter_SoItIsAllowed(string classId, string policyId, string cardId)
        {
            var t = new Table(classId, policyId);
            t.Ally(cardId, hp: 1);
            t.Enemy(hp: 1, atk: 9);
            Assert.That(t.Choose().Kind, Is.EqualTo(Attack));
            Assert.That(t.Choose(Step, EndTurn).Kind, Is.EqualTo(Step));
            Assert.That(t.Choose(All, EndTurn).Kind, Is.EqualTo(All));
        }

        [Test]
        public void AutoAttackAll_CountsCountersThatAddUp()
        {
            var t = new Table("HOL", OfficialStrategyPolicyIds.Survive);
            var ally = t.Ally("RD15_C_HOL_NM01", hp: 5);
            ally.BonusAttacksThisTurn = 1;
            t.Enemy(hp: 90, atk: 3 + ally.EffectiveDefense);
            Assert.That(t.State().Battle.Allies.First(a => a.UnitId == ally.UnitId).AttacksLeft, Is.EqualTo(2));
            Assert.That(t.Choose(Step, EndTurn).Kind, Is.EqualTo(Step), "한 번은 버틴다");
            Assert.That(t.Choose(All, EndTurn).Kind, Is.EqualTo(EndTurn), "두 번 이어 맞으면 죽는다");
        }

        [Test]
        public void UnprotectedAllies_KeepTheirFormerChoices()
        {
            // 보호 대상이 아닌 아군(ELE 비재료, HOL 시너지)은 교환 공격을 그대로 한다. 모든 정책을 같은 전략으로 만들지 않는다.
            foreach (var (classId, policyId, cardId) in new[]
            {
                ("ELE", OfficialStrategyPolicyIds.Synergy, "RD15_C_G01"), ("HOL", OfficialStrategyPolicyIds.Synergy, "RD15_C_HOL_NM01"), ("ELE", OfficialStrategyPolicyIds.Tempo, "RD15_C_ELE_NM10")
            })
            {
                var t = new Table(classId, policyId);
                t.Ally(cardId, hp: 1);
                t.Enemy(hp: 40, atk: 9);
                Assert.That(t.Choose().Kind, Is.EqualTo(Attack), classId + policyId);
                Assert.That(t.Choose(Step, EndTurn).Kind, Is.EqualTo(Step), classId + policyId);
                Assert.That(t.Choose(All, EndTurn).Kind, Is.EqualTo(All), classId + policyId);
            }
        }

        // ---------- FIX-02 희생과 공격 순서 ----------

        private const string Extraction = "RD15_C_NEC_GK01"; // 영혼 추출: 아군 하나를 희생하고 드로우

        [Test]
        public void Sacrifice_OfAReadyAlly_ComesAfterItsSafeAttack()
        {
            var t = Nec(out var ally, out _, allyHp: 10);
            t.Hand(Extraction);
            var first = t.Choose();
            Assert.That((first.Kind, first.AttackerUnitId), Is.EqualTo((Attack, ally.UnitId)), "공격해도 잃는 연계가 없다");
            t.Do(first);
            var second = t.Choose();
            Assert.That((second.Kind, second.CardId), Is.EqualTo((OfficialSimCommandKind.PlayCard, Extraction)), "공격을 마친 뒤에는 원래대로 희생한다");
            Assert.That(second.PickKeys, Does.Contain(ally.UnitId));
        }

        [Test]
        public void Sacrifice_IsImmediate_WhenThereIsNoSafeAttackToLose()
        {
            var cases = new (string Name, int Hp, Action<Table, RuntimeMonster> Setup)[]
            {
                ("공격을 마친 아군", 10, (t, a) => a.AttacksConsumedThisTurn = a.RemainingAttacks),
                ("이번 라운드에 나온 아군", 10, (t, a) => Table.SetSpawnRound(a, t.Ctx.Turn)),
                ("반격으로 죽을 아군", 1, (t, a) => { })
            };
            foreach (var c in cases)
            {
                var t = Nec(out var ally, out _, c.Hp);
                c.Setup(t, ally);
                t.Hand(Extraction);
                var chosen = t.Choose();
                Assert.That((chosen.Kind, chosen.CardId), Is.EqualTo((OfficialSimCommandKind.PlayCard, Extraction)), c.Name);
                Assert.That(chosen.PickKeys, Does.Contain(ally.UnitId), c.Name);
            }
        }

        [Test]
        public void Sacrifice_OfAToken_StaysImmediate()
        {
            var t = Nec(out _, out var enemy, allyHp: 10);
            var token = t.Token("RD15_M_NEC_TK01");
            enemy.Attack.BaseValue = 1; // 토큰도 안전하게 공격할 수 있는 상황이어야 한다
            t.Hand(Extraction);
            var chosen = t.Choose();
            Assert.That((chosen.Kind, chosen.CardId), Is.EqualTo((OfficialSimCommandKind.PlayCard, Extraction)));
            Assert.That(chosen.PickKeys, Does.Contain(token.UnitId));
        }

        [Test]
        public void Sacrifice_OfAnAllyThatCanKill_LetsItKillFirst()
        {
            var t = Nec(out var ally, out var enemy, allyHp: 1);
            enemy.CurrentHP = 1;
            t.Hand(Extraction);
            var chosen = t.Choose();
            Assert.That((chosen.Kind, chosen.AttackerUnitId), Is.EqualTo((Attack, ally.UnitId)), "처치하면 반격을 받지 않는다");
        }

        [Test]
        public void SacrificeOrder_DoesNotDependOnCommandOrder()
        {
            var t = Nec(out _, out _, allyHp: 10);
            t.Hand(Extraction, "RD15_C_COM_SS01");
            var state = t.State();
            var legal = t.Legal();
            Assert.That(t.Policy.SelectCommand(state, legal.Reverse().ToArray()).Key, Is.EqualTo(t.Policy.SelectCommand(state, legal).Key));
        }

        /// <summary>약한 비토큰 아군 하나(희생 후보)와 아직 공격할 수 없는 핵심 아군 하나.</summary>
        private static Table Nec(out RuntimeMonster ally, out RuntimeEnemy enemy, int allyHp)
        {
            var t = new Table("NEC", OfficialStrategyPolicyIds.Synergy);
            ally = t.Ally("RD15_C_NEC_NM01", allyHp);
            Table.SetSpawnRound(t.Ally("RD15_C_NEC_NM04", hp: 15), t.Ctx.Turn);
            enemy = t.Enemy(hp: 40, atk: 4);
            return t;
        }

        // ---------- 대표 시드 ----------

        /// <summary>독립 검수가 재현한 시드. 승패가 아니라 보호 조건만 확인한다.</summary>
        [TestCase("ELE", OfficialStrategyPolicyIds.Synergy, 1L)]
        [TestCase("BEA", OfficialStrategyPolicyIds.Synergy, 10L)]
        [TestCase("HOL", OfficialStrategyPolicyIds.Survive, 4L)]
        [TestCase("NEC", OfficialStrategyPolicyIds.Synergy, 15L)]
        [TestCase("NEC", OfficialStrategyPolicyIds.Synergy, 2026L)]
        [TestCase("HOL", OfficialStrategyPolicyIds.Synergy, 4L)]
        public void RepresentativeSeed_BreaksNoProtectionRule(string classId, string policyId, long seed)
        {
            var run = OfficialFullRunSuite.RunOne(new OfficialCoreSimulator(Catalog), classId, policyId, seed, false, out _);
            TestContext.WriteLine($"{run.RunId}/{policyId} {run.Outcome} {run.NodesCompleted} {System.Text.Json.JsonSerializer.Serialize(run.Conduct)}");
            Assert.That(run.IsNormalEnd, Is.True, run.EndReason);
            Assert.That(run.Conduct.Attacks + run.Conduct.AutoAttacks, Is.GreaterThan(0));
            Assert.That((run.Conduct.AutoAttackBypasses, run.Conduct.SacrificesBeforeSafeAttack), Is.EqualTo((0, 0)));
        }

        // ---------- 도구 ----------

        /// <summary>실제 공식 전투의 3라운드 판 위에 필요한 아군과 적만 둔다.</summary>
        private sealed class Table
        {
            private readonly OfficialBattleSessionAdapter _adapter;
            private int _next = 9500;
            public IOfficialSimulationPolicy Policy { get; }
            public BattleContext Ctx => _adapter.Context;

            public Table(string classId, string policyId)
            {
                Policy = OfficialStrategyPolicies.Create(policyId, Catalog);
                _adapter = new OfficialCoreSimulator(Catalog).OpenBattle(new OfficialBattleSimRequest { ClassId = classId, EncounterId = "ENC.F1.N1", RunSeed = 2026L, BattleSeed = 2026 });
                Ctx.Player.Deck.DiscardHand();
                Ctx.Player.CurrentCrystal = 3;
            }

            public RuntimeMonster Ally(string cardId, int hp)
            {
                var card = Catalog.Cards.Get(cardId);
                var slot = Enum.GetValues(typeof(SlotPosition)).Cast<SlotPosition>().First(p => Ctx.Field.At(TeamType.Player, p) == null);
                var ally = MonsterFactory.FromCard(Ctx, card, card.CreateCard(++_next));
                Assert.That(Ctx.Field.TrySummonAlly(ally, slot, Ctx), Is.EqualTo(SummonResult.Placed));
                Ctx.Queue.Process();
                return Ready(ally, hp);
            }

            public RuntimeMonster Token(string monsterId)
            {
                var row = Catalog.Raw.Schema.RowsOf(SchemaTableNames.AllyMonsterDef).First(r => r.Str("id") == monsterId);
                var slot = Enum.GetValues(typeof(SlotPosition)).Cast<SlotPosition>().First(p => Ctx.Field.At(TeamType.Player, p) == null);
                var token = new RuntimeMonster("T-" + slot, monsterId, row.Int("hp"), row.Int("atk"), row.Int("def"), null, isToken: true);
                Assert.That(Ctx.Field.TrySummonAlly(token, slot, Ctx), Is.EqualTo(SummonResult.Placed));
                Ctx.Queue.Process();
                return Ready(token, row.Int("hp"));
            }

            private static RuntimeMonster Ready(RuntimeMonster ally, int hp)
            {
                SetSpawnRound(ally, 0);
                ally.Shield = 0;
                if (hp > ally.MaxHP.FinalValue) ally.MaxHP.BaseValue += hp - ally.MaxHP.FinalValue;
                ally.CurrentHP = hp;
                return ally;
            }

            public RuntimeEnemy Enemy(int hp, int atk)
            {
                var enemy = Ctx.Enemies.Single();
                enemy.MaxHP.BaseValue = Math.Max(hp, enemy.MaxHP.BaseValue);
                enemy.CurrentHP = hp;
                enemy.Attack.BaseValue = atk;
                return enemy;
            }

            public void Hand(params string[] cardIds)
            {
                foreach (string id in cardIds) Assert.That(Ctx.Player.Deck.AddToHand(Catalog.Cards.Get(id).CreateCard(++_next)), Is.True);
            }

            public OfficialSimState State() => _adapter.CaptureState();
            public IReadOnlyList<OfficialSimCommand> Legal(params OfficialSimCommandKind[] only) =>
                _adapter.GetLegalCommands().Where(c => only.Length == 0 || only.Contains(c.Kind)).ToArray();

            /// <summary><paramref name="only"/>를 주면 그 종류의 합법 명령만 보여 주고 고르게 한다.</summary>
            public OfficialSimCommand Choose(params OfficialSimCommandKind[] only) => Policy.SelectCommand(State(), Legal(only));

            public void Do(OfficialSimCommand command)
            {
                var outcome = _adapter.TryExecute(command, _adapter.GetLegalCommands(), out string detail);
                Assert.That(outcome, Is.Not.EqualTo(OfficialSimOutcome.IllegalCommand).And.Not.EqualTo(OfficialSimOutcome.SimulationError), detail);
            }

            /// <summary>턴을 끝내기 직전까지 정책이 고르는 대로 둔다.</summary>
            public void PlayTurn()
            {
                for (int i = 0; i < 20; i++)
                {
                    var c = Choose();
                    if (c.Kind == EndTurn) return;
                    Do(c);
                }
                Assert.Fail("턴이 끝나지 않는다");
            }

            public static void SetSpawnRound(RuntimeMonster ally, int round) => typeof(RuntimeMonster).GetProperty(nameof(RuntimeMonster.SpawnRound)).SetValue(ally, round);
        }
    }
}
