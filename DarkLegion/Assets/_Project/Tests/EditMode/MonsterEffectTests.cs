using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// 1단계 몬스터 카드 (#39, D-44 32장 중 몬스터 20장). 효과는 `09` Monster_Effects (D-61), 해석은 D-70.
    /// 스탯은 `08` Cards_Master·Cards_Upgrade. 기대값은 손으로 계산한다 (`32` §11.2).
    /// </summary>
    [Category("Stage1")]
    public class MonsterEffectTests
    {
        private BattleContext _ctx;
        private int _id;

        [SetUp]
        public void SetUp()
        {
            _ctx = new BattleContext(31) { Cards = StageOneCards.Create(), Fusion = StageOneFusion.Create() };
            _ctx.Player = new RuntimePlayer("P", 80, new RuntimeDeck(new RuntimeCard[0], _ctx.Random));
            // 라운드 0(전투 시작 배치)에 소환·배치한 뒤 첫 StartPlayerTurn에서 r=1이 되게 한다 (RD05-R10).
            _ctx.State = BattleState.PlayerPhase;
            _ctx.Player.ResetCrystalForTurn();
        }

        /// <summary>배치(SpawnRound 0) 후 플레이어 턴 r=1을 연다.</summary>
        private void BeginRound()
        {
            if (_ctx.Turn == 0) _ctx.StartPlayerTurn();
        }

        /// <summary>라운드 0 배치 뒤 첫 턴을 열고 공식 개별 공격(TryAttack)으로 모든 공격 가능 아군이 공격한 뒤 턴을 종료한다 (LG-02).</summary>
        private BattleOutcome EndRoundNow()
        {
            BeginRound();
            var order = Enumerable.Range(0, BattleField.AllySlotCount)
                .Select(i => _ctx.Field.At(TeamType.Player, (SlotPosition)i) as RuntimeMonster)
                .Where(m => m != null && !m.IsDead).ToList();
            foreach (var ally in order)
            {
                while (_ctx.Outcome == BattleOutcome.None && ally.CanBasicAttack(_ctx.Turn) && ally.RemainingAttacks > 0 && !ally.IsDead && ally.Statuses.CanDirectAttack)
                {
                    var target = TurnFlow.DefaultAllyTarget(_ctx);
                    if (target == null || !_ctx.TryAttack(ally, target).Accepted) break;
                }
            }
            return _ctx.Outcome != BattleOutcome.None ? _ctx.Outcome : _ctx.EndPlayerTurn();
        }

        /// <summary>그 카드의 살아 있는 부활 개체 (부활은 같은 카드의 새 개체, RD08-Z03).</summary>
        private RuntimeMonster RevivedFrom(RuntimeCard card) => _ctx.Allies.SingleOrDefault(a => !a.IsDead && ReferenceEquals(a.SourceCard, card));

        /// <summary>부활 카드 사용: 사망 개체가 아니라 그 카드(사망 표식)를 사전 선택한다 (RD08-V02·R03).</summary>
        private PlayResult PlayRevive(RuntimeCard prayer, RuntimeMonster corpse) =>
            _ctx.PlayCard(new CardPlay { Card = prayer, ReviveTargets = new[] { corpse.SourceCard } });

        private RuntimeCard InHand(string cardId, bool upgraded = false)
        {
            var card = _ctx.Cards.Get(cardId).CreateCard(++_id, upgraded);
            _ctx.Player.Deck.AddToHand(card);
            return card;
        }

        /// <summary>카드를 내서 소환한다. 비용만큼 Crystal을 먼저 채워 Crystal 계산에 영향을 주지 않는다.</summary>
        private RuntimeMonster Summon(string cardId, SlotPosition pos, bool upgraded = false, RuntimeUnit target = null)
        {
            var card = InHand(cardId, upgraded);
            _ctx.Player.CurrentCrystal += card.Cost;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(card, target, pos), cardId);
            _ctx.Queue.Process();
            return (RuntimeMonster)_ctx.Field.At(TeamType.Player, pos);
        }

        /// <summary>행동표가 없는 적 (의도 없음 → 공격하지 않는다).</summary>
        private RuntimeEnemy Enemy(SlotPosition pos, int hp = 30, int def = 0)
        {
            var e = new RuntimeEnemy("E" + (++_id), "ENE_TEST", hp, 5, def, false);
            _ctx.Field.PlaceEnemy(e, pos, _ctx);
            return e;
        }

        // ---------- 1단계 32장 픽스처 (D-44) ----------

        // IMP-024B: 융합 결과는 부활 대상이 아니다 (RD-08 §10.2 #3, F43). 기존 "부활 시 MaxHP 재적용 없음" 대신
        // 두 부활 경로(부활의 기도·대천사) 모두 융합 결과를 되살리지 않음을 확인한다. MaxHP 1회 적용 검증은 그대로 둔다.
        [TestCase(false)]
        [TestCase(true)]
        public void BloodSeal_FusionResultIsNotRevivedByEitherPath(bool archangel)
        {
            UseFullCardCatalog();
            _ctx.Relics.Add("REL_BOSS_3F");
            RelicEffects.Attach(_ctx);

            var normal = Summon("NEC_MON_001", SlotPosition.Middle);
            Assert.AreEqual((10, 10), (normal.MaxHP.FinalValue, normal.CurrentHP));
            SacrificeTestSupport.SacrificeByEffect(_ctx, normal); // 효과 희생 (RD08-S01·S11)
            var token = MonsterFactory.Token(4, 2, 0);
            Assert.AreEqual(SummonResult.Placed, _ctx.Field.TrySummonAlly(token, SlotPosition.Middle, _ctx));
            _ctx.Queue.Process();
            Assert.AreEqual((4, 4), (token.MaxHP.FinalValue, token.CurrentHP));

            var card = InHand("NEC_MON_001");
            card.FromFusion = true;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(card, null, SlotPosition.Front));
            _ctx.Queue.Process();
            var fused = (RuntimeMonster)_ctx.Field.At(TeamType.Player, SlotPosition.Front);
            Assert.AreEqual((15, 15), (fused.MaxHP.FinalValue, fused.CurrentHP));

            new SummonAction { Unit = fused, Position = SlotPosition.Front }.Execute(_ctx);
            Assert.AreEqual((15, 15), (fused.MaxHP.FinalValue, fused.CurrentHP));
            if (archangel) Summon("HOL_MON_012", SlotPosition.Back);

            fused.Attack.AdditiveModifier += 2;
            fused.MaxHP.AdditiveModifier += 4;
            fused.Statuses.Apply(StatusType.Burn, 1, _ctx);
            KillAlly(fused);
            Assert.IsTrue(fused.IsDead);
            Assert.IsNull(card.DeathMark, "융합 결과에는 사망 표식이 없다");
            Assert.IsFalse(_ctx.CanReviveCard(card));
            Assert.IsFalse(_ctx.CanReviveAlly(fused));
            if (!archangel)
            {
                var prayer = InHand("HOL_SKL_004");
                _ctx.Player.CurrentCrystal = 3;
                Assert.AreEqual(PlayResult.InvalidTarget, PlayRevive(prayer, fused));
                Assert.AreEqual(3, _ctx.Player.CurrentCrystal);
                Assert.AreEqual(CardZone.Hand, prayer.Zone);
            }

            Assert.IsNull(RevivedFrom(card));
            Assert.AreEqual(CardZone.DiscardPile, card.Zone);
        }

        [TestCase("HOL_MON_011", true, false, 45, true)]
        [TestCase("HOL_MON_011", true, false, 46, false)]
        [TestCase("HOL_MON_011", false, false, 45, false)]
        [TestCase("HOL_MON_011", true, true, 45, true)]
        [TestCase("HOL_MON_011", true, true, 46, false)]
        [TestCase("HOL_MON_004", true, true, 5, false)]
        public void JudgmentSeal_MonsterExecuteRespectsExistingAbilityAndCap(
            string monsterId, bool relic, bool crusade, int hp, bool executed)
        {
            UseFullCardCatalog();
            if (relic) _ctx.Relics.Add("REL_BOSS_4F");
            Summon(monsterId, SlotPosition.Front);
            var target = Enemy(SlotPosition.Front, hp: 100);
            target.CurrentHP = hp;
            if (crusade)
            {
                Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(InHand("HOL_ACT_003"), null));
                _ctx.Queue.Process();
            }

            EndRoundNow();
            Assert.AreEqual(executed ? 1 : 0, _ctx.MetaExecuteKills);
        }

        [TestCase(true, 52, false, true)]
        [TestCase(true, 53, false, false)]
        [TestCase(false, 52, false, false)]
        [TestCase(true, 52, true, false)]
        public void JudgmentSeal_JudgmentStrikeChecksRemainingHpAndBossRestriction(
            bool relic, int hp, bool isBoss, bool executed)
        {
            UseFullCardCatalog();
            if (relic) _ctx.Relics.Add("REL_BOSS_4F");
            var target = new RuntimeEnemy("E", "ENE_TEST", 100, 0, 0, isBoss);
            if (isBoss) Assert.IsTrue(_ctx.Field.PlaceBoss(target, _ctx));
            else Assert.IsTrue(_ctx.Field.PlaceEnemy(target, SlotPosition.Middle, _ctx));
            target.CurrentHP = hp;

            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(InHand("HOL_ACT_001"), target));
            _ctx.Queue.Process();
            Assert.AreEqual(executed ? 0 : hp - 12, target.CurrentHP);
            Assert.AreEqual(executed ? 1 : 0, _ctx.MetaExecuteKills);
        }

        [Test]
        public void ImmortalCandle_RevivesOnceAndResetsTemporaryEffectsAndExtraActions()
        {
            UseFullCardCatalog();
            _ctx.Relics.Add("REL_RARE_001");
            RelicEffects.Attach(_ctx);
            var ally = Summon("NEC_MON_001", SlotPosition.Front);
            var card = ally.SourceCard;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(InHand("NEU_SKL_001"), ally, SlotPosition.Middle));
            _ctx.Queue.Process();
            Assert.AreEqual(1, ally.ExtraActionsThisTurn);
            ally.Statuses.Apply(StatusType.Burn, 1, _ctx);
            ally.Attack.AdditiveModifier += 2;

            KillAlly(ally);
            // IMP-024B: 부활은 사망 개체를 되살리지 않고 같은 카드의 새 개체를 배치 순서의 첫 빈 칸에 놓는다 (RD08-Z01·Z03).
            Assert.IsTrue(ally.IsDead);
            var revived = RevivedFrom(card);
            Assert.AreSame(revived, _ctx.Field.At(TeamType.Player, SlotPosition.Front));
            Assert.AreEqual(1, revived.CurrentHP);
            Assert.AreEqual(3, revived.Attack.FinalValue);
            Assert.AreEqual(0, revived.Statuses.Stacks(StatusType.Burn));
            Assert.AreEqual(0, revived.ExtraActionsThisTurn);
            Assert.AreEqual(CardZone.OnField, card.Zone);
            Assert.AreNotEqual(ally.EntityId, revived.EntityId);
            CollectionAssert.DoesNotContain(_ctx.Graveyard, ally);
            Assert.IsTrue(_ctx.RelicUsedThisRun["REL_RARE_001"]);

            KillAlly(revived);
            Assert.IsTrue(revived.IsDead);
            Assert.IsNull(RevivedFrom(card));
            Assert.AreEqual(CardZone.DiscardPile, card.Zone);
        }

        [Test]
        public void ImmortalCandle_AllowsArchangelToReviveItselfFirst()
        {
            UseFullCardCatalog();
            _ctx.Relics.Add("REL_RARE_001");
            RelicEffects.Attach(_ctx);
            var angel = Summon("HOL_MON_012", SlotPosition.Back);
            var card = angel.SourceCard;

            KillAlly(angel);
            // IMP-024B: 부활은 사망 개체를 되살리지 않고 같은 카드의 새 개체를 배치 순서의 첫 빈 칸에 놓는다 (RD08-Z01·Z03).
            var first = RevivedFrom(card);
            Assert.AreEqual(5, first.CurrentHP);
            Assert.IsFalse(_ctx.RelicUsedThisRun.TryGetValue("REL_RARE_001", out bool used) && used);
            KillAlly(first);
            var second = RevivedFrom(card);
            Assert.AreSame(second, _ctx.Field.At(TeamType.Player, SlotPosition.Front));
            Assert.AreEqual(1, second.CurrentHP, "대천사 부활 1회는 원본 카드 기준이라 두 번째는 촛불이 부활시킨다");
            Assert.IsTrue(_ctx.RelicUsedThisRun["REL_RARE_001"]);
            KillAlly(second);
            Assert.IsNull(RevivedFrom(card));
        }

        [Test]
        public void ImmortalCandle_SkipsSacrificeTokensMissingCardsAndBlockedSlots()
        {
            var blocked = Summon("NEC_MON_001", SlotPosition.Front);
            var later = Summon("NEC_MON_001", SlotPosition.Middle);
            var sacrificed = Summon("NEC_MON_001", SlotPosition.Back);
            _ctx.Triggers.UnitDied += (battle, dead, _) =>
            {
                if (!ReferenceEquals(dead, blocked)) return;
                battle.Queue.EnqueueTrigger(new SummonAction
                {
                    Unit = MonsterFactory.Token(4, 2, 0), Position = SlotPosition.Front
                });
            };
            _ctx.Relics.Add("REL_RARE_001");
            RelicEffects.Attach(_ctx);

            SacrificeTestSupport.SacrificeByEffect(_ctx, sacrificed); // 효과 희생 (RD08-S01·S11)
            Assert.IsTrue(sacrificed.IsDead);
            var token = MonsterFactory.Token(4, 2, 0);
            Assert.AreEqual(SummonResult.Placed, _ctx.Field.TrySummonAlly(token, SlotPosition.Back, _ctx));
            _ctx.Queue.Process();
            KillAlly(token);
            Assert.IsTrue(token.IsDead);
            var withoutCard = new RuntimeMonster("NO-CARD", "NEC_MON_001", 10, 3, 1, null);
            Assert.AreEqual(SummonResult.Placed, _ctx.Field.TrySummonAlly(withoutCard, SlotPosition.Back, _ctx));
            _ctx.Queue.Process();
            KillAlly(withoutCard);
            Assert.IsTrue(withoutCard.IsDead);

            Summon("NEC_MON_001", SlotPosition.Back);
            Summon("NEC_MON_001", SlotPosition.Extra1); // IMP-010: 4슬롯 만석이어야 부활 슬롯 없음
            KillAlly(blocked);
            Assert.IsTrue(blocked.IsDead);
            Assert.IsFalse(_ctx.CanReviveAlly(blocked));
            Assert.IsFalse(_ctx.RelicUsedThisRun.TryGetValue("REL_RARE_001", out bool used) && used);

            KillAlly(later);
            // IMP-024B: 부활은 사망 개체를 되살리지 않고 같은 카드의 새 개체를 배치 순서의 첫 빈 칸에 놓는다 (RD08-Z01·Z03).
            Assert.AreEqual(1, RevivedFrom(later.SourceCard).CurrentHP);
            Assert.IsTrue(_ctx.RelicUsedThisRun["REL_RARE_001"]);
        }

        [TestCase(1, true, 6)]
        [TestCase(2, true, 9)]
        [TestCase(3, true, 12)]
        [TestCase(4, true, 12)]
        [TestCase(4, false, 3)]
        public void DeathCrown_AccumulatesFromDeathsAndConsumesOnOneAttack(int deaths, bool owned, int expected)
        {
            if (owned) _ctx.Relics.Add("REL_LEG_001");
            RelicEffects.Attach(_ctx);
            var attacker = Summon("NEC_MON_001", SlotPosition.Front);
            for (int i = 0; i < deaths; i++)
                KillAlly(Summon("NEC_MON_001", SlotPosition.Middle), sacrifice: i % 2 == 0);
            var target = Enemy(SlotPosition.Middle, hp: 100);

            new DamageAction { Source = attacker, IsAttack = true, BaseDamage = 3 }.Execute(_ctx);
            new DamageAction { Source = _ctx.Player, Target = target, BaseDamage = 1 }.Execute(_ctx);
            new DamageAction { Source = attacker, Target = target, BaseDamage = 1, IsStatusTick = true }.Execute(_ctx);
            Assert.AreEqual(98, target.CurrentHP);

            EndRoundNow();
            Assert.AreEqual(98 - expected, target.CurrentHP);
            Assert.AreEqual(3, _ctx.EffectiveAttack(attacker));
            _ctx.StartPlayerTurn();
            EndRoundNow();
            Assert.AreEqual(95 - expected, target.CurrentHP);
        }

        [Test]
        public void DeathCrown_ShieldAbsorbsFirstHitAndSecondHitGetsNoBonus()
        {
            UseFullCardCatalog();
            _ctx.Relics.Add("REL_LEG_001");
            RelicEffects.Attach(_ctx);
            Summon("BEA_MON_007", SlotPosition.Front);
            KillAlly(Summon("NEC_MON_001", SlotPosition.Middle));
            var target = Enemy(SlotPosition.Middle, hp: 100);
            target.Statuses.Apply(StatusType.Shield, 8, _ctx);

            EndRoundNow();
            Assert.AreEqual(0, target.Shield);
            Assert.AreEqual(95, target.CurrentHP, "첫 타격 8은 Shield로 모두 흡수, 두 번째 타격은 5");
        }

        [TestCase(100, 89, 0)]
        [TestCase(45, 0, 1)]
        public void DeathCrown_AreaAttackConsumesOnlyOnFirstValidTarget(int hp, int remaining, int executions)
        {
            UseFullCardCatalog();
            _ctx.Relics.AddRange(new[] { "REL_LEG_001", "REL_BOSS_4F" });
            RelicEffects.Attach(_ctx);
            Summon("HOL_MON_011", SlotPosition.Front);
            KillAlly(Summon("NEC_MON_001", SlotPosition.Middle));
            var untouchable = Enemy(SlotPosition.Front, hp: 100);
            untouchable.Flags.Invincible = true;
            var first = Enemy(SlotPosition.Middle, hp: 100);
            first.CurrentHP = hp;
            var second = Enemy(SlotPosition.Back, hp: 100);

            EndRoundNow();
            Assert.AreEqual(100, untouchable.CurrentHP);
            Assert.AreEqual(remaining, first.CurrentHP);
            Assert.AreEqual(92, second.CurrentHP);
            Assert.AreEqual(executions, _ctx.MetaExecuteKills);
        }

        [Test]
        public void DeathCrown_BeastChargeConsumesBonusBeforeDefense()
        {
            UseFullCardCatalog();
            _ctx.Relics.Add("REL_LEG_001");
            RelicEffects.Attach(_ctx);
            Summon("BEA_MON_001", SlotPosition.Front);
            KillAlly(Summon("NEC_MON_001", SlotPosition.Middle));
            var target = Enemy(SlotPosition.Front, hp: 100, def: 2);
            var charge = InHand("BEA_ACT_002");
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(charge, null));
            _ctx.Queue.Process();

            Assert.AreEqual(97, target.CurrentHP, "기존 돌진 피해 2 + 왕관 3 - DEF 2 (T5-21)");
            EndRoundNow();
            Assert.AreEqual(96, target.CurrentHP);
        }

        [Test]
        public void Fixture_HasAllStageOne32Cards()
        {
            string[] ids =
            {
                "NEC_ACT_001", "NEC_ACT_002", "NEC_ACT_003", "NEC_ACT_004", "NEC_MON_001", "NEC_MON_002", "NEC_MON_003", "NEC_MON_004",
                "NEC_MON_005", "NEC_MON_006", "NEC_MON_007", "NEC_MON_008", "NEC_MON_009", "NEC_MON_010", "NEC_MON_013", "NEC_MON_014",
                "NEC_SKL_001", "NEC_SKL_002", "NEC_SKL_003", "NEC_SKL_004", "NEU_ACT_001", "NEU_ACT_002", "NEU_MON_001", "NEU_MON_002",
                "NEU_MON_003", "NEU_MON_004", "NEU_MON_005", "NEU_MON_006", "NEU_MON_007", "NEU_MON_008", "NEU_SKL_001", "NEU_SKL_002"
            };
            Assert.AreEqual(32, ids.Distinct().Count());
            foreach (var id in ids) Assert.IsNotNull(_ctx.Cards.Get(id), id);
            Assert.AreEqual(20, ids.Count(id => _ctx.Cards.Get(id).Type == CardType.Monster), "몬스터 20장");
        }

        // ---------- 효과 없는 기본 몬스터: 스탯만 (Cards_Master, Cards_Upgrade Up_Params) ----------

        [TestCase("NEC_MON_001", 1, 1, 10, 3, 1, 12, 3, 1)]
        [TestCase("NEC_MON_006", 1, 1, 5, 3, 3, 7, 3, 3)]
        [TestCase("NEC_MON_008", 2, 2, 20, 6, 2, 22, 6, 2)]
        [TestCase("NEU_MON_003", 1, 1, 11, 4, 1, 13, 4, 1)]
        [TestCase("NEU_MON_005", 1, 1, 1, 8, 0, 3, 8, 0)]
        [TestCase("NEU_MON_006", 1, 1, 9, 3, 2, 11, 3, 2)]
        public void BasicMonster_StatsOnly(string id, int cost, int level, int hp, int atk, int def, int upHp, int upAtk, int upDef)
        {
            var def0 = _ctx.Cards.Get(id);
            Assert.AreEqual(cost, def0.Cost);
            Assert.AreEqual(level, def0.Level);
            Assert.IsNull(CardEffects.For(id), "효과 없음");

            var m = Summon(id, SlotPosition.Back);
            Assert.AreEqual(hp, m.MaxHP.FinalValue);
            Assert.AreEqual(hp, m.CurrentHP);
            Assert.AreEqual(atk, m.Attack.FinalValue);
            Assert.AreEqual(def, m.Defense.FinalValue);
            Assert.AreEqual(level, m.Level, "레벨 (희생 Crystal은 RD08-D06으로 없음)");
            Assert.AreEqual(0, _ctx.Player.Deck.Hand.Count, "소환 효과 없음");

            var up = Summon(id, SlotPosition.Middle, upgraded: true);
            Assert.AreEqual(upHp, up.MaxHP.FinalValue);
            Assert.AreEqual(upAtk, up.Attack.FinalValue);
            Assert.AreEqual(upDef, up.Defense.FinalValue);
        }

        // ---------- OnAttack (D-70: 커맨드 공격 1회마다, 피해 뒤) ----------

        [Test]
        public void NEC_MON_004_PlagueRat_AttackAppliesPoison1()
        {
            Summon("NEC_MON_004", SlotPosition.Front);
            var e = Enemy(SlotPosition.Front, hp: 20);
            EndRoundNow();
            // ATK 2 − DEF 0 = 2 → 18, Poison 1 틱 → 17 (T5-21)
            Assert.AreEqual(17, e.CurrentHP);
            Assert.AreEqual(1, e.Statuses.Stacks(StatusType.Poison));
        }

        [Test]
        public void NEC_MON_004_PlagueRat_PoisonEvenIfShieldAbsorbsAll()
        {
            Summon("NEC_MON_004", SlotPosition.Front);
            var e = Enemy(SlotPosition.Front, hp: 20);
            e.Statuses.Apply(StatusType.Shield, 5, _ctx);
            EndRoundNow();
            // 피해 2 → Shield가 흡수, Poison 적용. HP 그대로 (T5-21)
            Assert.AreEqual(20, e.CurrentHP);
            Assert.AreEqual(1, e.Statuses.Stacks(StatusType.Poison));
        }

        [Test]
        public void NEC_MON_014_CursedKnight_AttackAppliesPoison1_Upgraded()
        {
            Summon("NEC_MON_014", SlotPosition.Front, upgraded: true);
            var e = Enemy(SlotPosition.Front, hp: 30);
            EndRoundNow();
            // 강화 ATK 7 − 0 = 7 → 23, Poison 1 틱 → 22 (T5-21)
            Assert.AreEqual(22, e.CurrentHP);
            Assert.AreEqual(1, e.Statuses.Stacks(StatusType.Poison));
        }

        [Test]
        public void OnAttack_TargetKilledByThatAttack_GetsNoPoison()
        {
            Summon("NEC_MON_014", SlotPosition.Front);
            var e = Enemy(SlotPosition.Front, hp: 5);
            Enemy(SlotPosition.Middle, hp: 30);
            EndRoundNow();
            // ATK 6 − 1 = 5 → 0
            Assert.IsTrue(e.IsDead);
            Assert.AreEqual(0, e.Statuses.Stacks(StatusType.Poison));
        }

        [Test]
        public void NEC_MON_013_CannibalGhoul_AttackHealsSelf2_CappedAtMax()
        {
            var g = Summon("NEC_MON_013", SlotPosition.Front);
            Enemy(SlotPosition.Front, hp: 50);
            g.CurrentHP = 10;
            EndRoundNow();
            // IMP-013 / RD05-C02: 적(ATK 5) 반격 4(5−DEF 1) → 10−4=6, 공격 시 회복 +2 → 8
            Assert.AreEqual(8, g.CurrentHP, "10 − 반격 4 + 회복 2");

            _ctx.StartPlayerTurn();
            g.CurrentHP = 17;
            g.Statuses.Apply(StatusType.Shield, 4, _ctx); // 반격 4를 보호막으로 흡수해 최대 HP 18 상한 검증
            EndRoundNow();
            Assert.AreEqual(18, g.CurrentHP, "최대 HP 18을 넘지 않는다");
        }

        [Test]
        public void OnAttack_ExtraActionIsAnotherAttack()
        {
            var g = Summon("NEC_MON_013", SlotPosition.Front);
            var e = Enemy(SlotPosition.Front, hp: 50);
            g.CurrentHP = 10;
            BeginRound(); // X는 턴 시작 초기화 이후에 부여한다
            g.ExtraActionsThisTurn = 1;
            EndRoundNow();
            // IMP-013 / RD05-C02: 공격 2회 × (반격 −4 + 회복 +2) → 10−4=6
            Assert.AreEqual(6, g.CurrentHP, "공격 2회 × (반격 −4 + 회복 2)");
            Assert.AreEqual(50 - 2 * 5, e.CurrentHP, "ATK 5 − DEF 0 = 5, 두 번 (T5-21)");
        }

        [Test]
        public void OnAttack_CardDamageIsNotAnAttack()
        {
            var g = Summon("NEC_MON_013", SlotPosition.Front);
            Enemy(SlotPosition.Front, hp: 50);
            g.CurrentHP = 10;
            _ctx.Player.CurrentCrystal = 2;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(InHand("NEC_ACT_003"), null)); // 죽음의 소용돌이: 카드 피해
            _ctx.Queue.Process();
            Assert.AreEqual(10, g.CurrentHP);
        }

        // ---------- 부패한 기사 (D-70: 처치 Crystal은 다음 턴 시작에) ----------

        [Test]
        public void NEC_MON_010_RottenKnight_KillGivesCrystalNextTurn()
        {
            Summon("NEC_MON_010", SlotPosition.Front);
            var front = Enemy(SlotPosition.Front, hp: 6);
            var middle = Enemy(SlotPosition.Middle, hp: 30);
            EndRoundNow();
            // ATK 7 − (0 + 1) = 6 → 처치
            Assert.IsTrue(front.IsDead);

            _ctx.StartPlayerTurn();
            Assert.AreEqual(3 + 1, _ctx.Player.CurrentCrystal, "MaxCrystal 3 리셋 뒤 +1");

            EndRoundNow();
            // Middle은 Front 보너스 없음: 7 → 23, 처치 아님
            Assert.AreEqual(23, middle.CurrentHP);
            _ctx.StartPlayerTurn();
            Assert.AreEqual(3, _ctx.Player.CurrentCrystal, "한 번만 받는다");
        }

        [Test]
        public void NEC_MON_010_RottenKnight_PoisonTickKillDoesNotCount()
        {
            Summon("NEC_MON_010", SlotPosition.Front);
            var front = Enemy(SlotPosition.Front, hp: 7);
            Enemy(SlotPosition.Middle, hp: 30);
            front.Statuses.Apply(StatusType.Poison, 1, _ctx);
            EndRoundNow();
            // T5-21: ATK가 Front DEF 0으로 HP 7을 공격 처치 → 다음 턴 Crystal +1
            Assert.IsTrue(front.IsDead);
            _ctx.StartPlayerTurn();
            Assert.AreEqual(4, _ctx.Player.CurrentCrystal);
        }

        [Test]
        public void NextTurnCrystal_ClearedAtBattleEnd()
        {
            _ctx.Player.NextTurnCrystal = 1;
            _ctx.EndBattleCleanup();
            Assert.AreEqual(0, _ctx.Player.NextTurnCrystal);
        }

        // ---------- 시체 포식자 (소멸 더미의 Monster 카드 1장 → 손패) ----------

        private RuntimeCard Exhausted(string cardId)
        {
            var card = InHand(cardId);
            _ctx.Player.Deck.ExhaustFromHand(card);
            return card;
        }

        [Test]
        public void NEC_MON_009_CorpseEater_CannotReturnMonsterFromExhaustPile()
        {
            var skill = Exhausted("NEC_SKL_003");
            var mon = Exhausted("NEC_MON_001");
            Summon("NEC_MON_009", SlotPosition.Back);
            Assert.AreEqual(CardZone.ExhaustPile, mon.Zone);
            Assert.AreEqual(CardZone.ExhaustPile, skill.Zone);
        }

        [Test]
        public void NEC_MON_009_CorpseEater_NoExhaustCandidateConsumesRng()
        {
            var a = Exhausted("NEC_MON_001");
            var b = Exhausted("NEC_MON_006");
            long rng = _ctx.Random.ConsumedCount;
            Summon("NEC_MON_009", SlotPosition.Back);
            CollectionAssert.AreEqual(new[] { a, b }, _ctx.Player.Deck.ExhaustPile);
            Assert.AreEqual(rng, _ctx.Random.ConsumedCount);
        }

        [Test]
        public void NEC_MON_009_CorpseEater_NoMonsterInExhaust_NoEffect()
        {
            Exhausted("NEC_SKL_003");
            Summon("NEC_MON_009", SlotPosition.Back);
            Assert.AreEqual(0, _ctx.Player.Deck.Hand.Count);
            Assert.AreEqual(1, _ctx.Player.Deck.ExhaustPile.Count);
        }

        [Test]
        public void NEC_MON_009_CorpseEater_FullHand_CardStaysExhausted()
        {
            var mon = Exhausted("NEC_MON_001");
            for (int i = 0; i < 10; i++) InHand("NEC_SKL_003");
            // 손패가 10장인 채로 소환 효과가 실행되게, 카드를 내지 않고 몬스터만 소환한다
            var m = MonsterFactory.FromCard(_ctx, _ctx.Cards.Get("NEC_MON_009"), null);
            Assert.AreEqual(SummonResult.Placed, _ctx.Field.TrySummonAlly(m, SlotPosition.Back, _ctx));
            _ctx.Queue.Process();
            Assert.AreEqual(CardZone.ExhaustPile, mon.Zone);
        }

        // ---------- 모방 슬라임 (D-70) ----------

        [Test]
        public void NEU_MON_002_Mimic_CopiesOnlyNeighbourBaseStats()
        {
            Summon("NEC_MON_008", SlotPosition.Front);
            var s = Summon("NEU_MON_002", SlotPosition.Middle);
            Assert.AreEqual(20, s.MaxHP.FinalValue);
            Assert.AreEqual(20, s.CurrentHP, "현재 HP = 새 최대 HP");
            Assert.AreEqual(6, s.Attack.FinalValue);
            Assert.AreEqual(2, s.Defense.FinalValue);
            Assert.AreEqual(1, s.Level, "레벨은 그대로 Lv1");
        }

        [Test]
        public void NEU_MON_002_Mimic_CopiesBaseNotModifiers_UpgradedNeighbour()
        {
            var n = Summon("NEC_MON_008", SlotPosition.Back, upgraded: true);
            n.Attack.AdditiveModifier += 5;
            var s = Summon("NEU_MON_002", SlotPosition.Middle);
            Assert.AreEqual(22, s.MaxHP.FinalValue, "강화 HP 22");
            Assert.AreEqual(6, s.Attack.FinalValue, "보정 +5는 복사하지 않는다");
        }

        [Test]
        public void NEU_MON_002_Mimic_TwoNeighbours_MustChoose()
        {
            Summon("NEC_MON_001", SlotPosition.Front);
            var back = Summon("NEC_MON_008", SlotPosition.Back);
            var card = InHand("NEU_MON_002");
            _ctx.Player.CurrentCrystal = 1;
            Assert.AreEqual(PlayResult.InvalidTarget, _ctx.PlayCard(card, null, SlotPosition.Middle));
            Assert.AreEqual(1, _ctx.Player.CurrentCrystal, "비용 미소모");
            Assert.AreEqual(CardZone.Hand, card.Zone);
            Assert.IsNull(_ctx.Field.At(TeamType.Player, SlotPosition.Middle));

            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(card, back, SlotPosition.Middle));
            _ctx.Queue.Process();
            var s = (RuntimeMonster)_ctx.Field.At(TeamType.Player, SlotPosition.Middle);
            Assert.AreEqual(20, s.MaxHP.FinalValue);
            Assert.AreEqual(6, s.Attack.FinalValue);
        }

        [Test]
        public void NEU_MON_002_Mimic_TargetNotAdjacent_Rejected()
        {
            var front = Summon("NEC_MON_008", SlotPosition.Front);
            Summon("NEC_MON_001", SlotPosition.Middle);
            var card = InHand("NEU_MON_002");
            _ctx.Player.CurrentCrystal = 1;
            Assert.AreEqual(PlayResult.InvalidTarget, _ctx.PlayCard(card, front, SlotPosition.Back), "Back의 옆 칸은 Middle뿐");
        }

        [Test]
        public void NEU_MON_002_Mimic_AutoSlotNeighbour()
        {
            // SAFE-010-08: 자동 칸 = 최소 번호 빈 칸(Front). Middle 점유 시 Front에 놓이고 옆은 Middle (RD04-S08).
            Summon("NEC_MON_008", SlotPosition.Middle);
            var card = InHand("NEU_MON_002");
            _ctx.Player.CurrentCrystal = 1;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(card, null));
            _ctx.Queue.Process();
            Assert.AreEqual(20, ((RuntimeMonster)_ctx.Field.At(TeamType.Player, SlotPosition.Front)).MaxHP.FinalValue);
        }

        [Test]
        public void NEU_MON_002_Mimic_NoNeighbour_KeepsOwnStats()
        {
            Summon("NEC_MON_008", SlotPosition.Back);
            var s = Summon("NEU_MON_002", SlotPosition.Front);
            Assert.AreEqual(10, s.MaxHP.FinalValue);
            Assert.AreEqual(2, s.Attack.FinalValue);
            Assert.AreEqual(1, s.Defense.FinalValue);
        }

        [Test]
        public void NEU_MON_002_Mimic_FusionUsesOtherMaterialClass()
        {
            // NEC 풀과 NEC+NEU 풀에 결과를 하나씩만 두면 어느 풀을 썼는지 바로 보인다
            var f = new FusionCatalog();
            f.AddPool("NEC", 1, "NEC_POOL_RESULT", 1);
            f.AddPool("NEC+NEU", 1, "MIXED_POOL_RESULT", 1);
            f.AddPool("NEU", 1, "NEU_POOL_RESULT", 1);
            f.AddClassMimic("NEU_MON_002");
            var r = new BattleRandom(1);
            Assert.AreEqual("NEC_POOL_RESULT", FusionSystem.Resolve(f, "NEU_MON_002", "NEC_MON_003", 1, r, out _), "슬라임 = NEC로 취급 → NEC + NEC");
            Assert.AreEqual("NEC_POOL_RESULT", FusionSystem.Resolve(f, "NEC_MON_003", "NEU_MON_002", 1, r, out _), "순서 무관");
            Assert.AreEqual("MIXED_POOL_RESULT", FusionSystem.Resolve(f, "NEU_MON_003", "NEC_MON_003", 1, r, out _), "다른 NEU 카드는 그대로");
            Assert.AreEqual("NEU_POOL_RESULT", FusionSystem.Resolve(f, "NEU_MON_002", "NEU_MON_002", 1, r, out _), "둘 다 슬라임이면 NEU");
            Assert.IsTrue(StageOneFusion.Create().IsClassMimic("NEU_MON_002"), "픽스처도 Monster_Effects FusionAsClass를 옮긴다");
        }

        // ---------- 수정 골렘 (Passive 피해 감소 1, OnSacrificed Crystal 3) ----------

        [Test]
        public void NEU_MON_007_CrystalGolem_SacrificeGivesNoCommonCrystal()
        {
            // IMP-024A: 기존 "Lv2 기본 +2 대신 +3"(SacrificeCrystal)은 RD08-D06·§15 #7로 교체. 데이터 정리는 RD-18.
            var g = Summon("NEU_MON_007", SlotPosition.Back);
            _ctx.Player.CurrentCrystal = 0;
            SacrificeTestSupport.SacrificeByEffect(_ctx, g);
            Assert.IsTrue(g.IsDead);
            Assert.AreEqual(0, _ctx.Player.CurrentCrystal);
        }

        private int Hit(RuntimeUnit target, int atk, bool tick = false)
        {
            int before = target.CurrentHP;
            var src = new RuntimeEnemy("EX" + (++_id), "ENE_TEST", 30, atk, 0, false);
            _ctx.Queue.EnqueueMain(new DamageAction { Source = src, Target = target, BaseDamage = atk, IsStatusTick = tick });
            _ctx.Queue.Process();
            return before - target.CurrentHP;
        }

        [Test]
        public void NEU_MON_007_CrystalGolem_FrontReducesAllyDamageBy1()
        {
            var g = Summon("NEU_MON_007", SlotPosition.Front);
            var s = Summon("NEC_MON_001", SlotPosition.Middle);
            // 뼈 병사 Middle DEF 1: 8 − 1 = 7, 감소 1 → 6 (D-70 예)
            Assert.AreEqual(6, Hit(s, 8));
            // 골렘 자신 Front DEF 4 + 0 = 4: 8 − 4 = 4, 감소 1 → 3 (T5-21)
            Assert.AreEqual(3, Hit(g, 8));
            // 최소 1은 감소 뒤에: 2 − 5 → 1
            Assert.AreEqual(1, Hit(g, 2));
            // Vulnerable: floor(7 × 1.25) = 8, 감소 1 → 7 (D-70 예)
            s.CurrentHP = 20;
            s.Statuses.Apply(StatusType.Vulnerable, 1, _ctx);
            Assert.AreEqual(7, Hit(s, 8));
        }

        [Test]
        public void NEU_MON_007_CrystalGolem_NotFront_NoReduction()
        {
            Summon("NEU_MON_007", SlotPosition.Middle);
            var s = Summon("NEC_MON_001", SlotPosition.Front);
            // 골렘이 Front가 아니면 감소 없음: 뼈 병사 Front DEF 1 + 0 = 1 → 8 − 1 = 7 (T5-21)
            Assert.AreEqual(7, Hit(s, 8));
        }

        [Test]
        public void NEU_MON_007_CrystalGolem_NoTick_NoPlayer()
        {
            Summon("NEU_MON_007", SlotPosition.Front);
            var s = Summon("NEC_MON_001", SlotPosition.Middle);
            Assert.AreEqual(3, Hit(s, 3, tick: true), "틱에는 적용하지 않는다");
            Assert.AreEqual(8, Hit(_ctx.Player, 8), "플레이어에는 적용하지 않는다 (DEF 0)");
        }

        [Test]
        public void DamageCalculator_FlatReductionAfterVulnerableBeforeMinimum()
        {
            Assert.AreEqual(7, DamageCalculator.AttackDamage(new DamageRequest { BaseDamage = 8, TargetDef = 1, TargetVulnerable = true, FlatReduction = 1 }));
            Assert.AreEqual(1, DamageCalculator.AttackDamage(new DamageRequest { BaseDamage = 2, TargetDef = 5, FlatReduction = 1 }));
            Assert.AreEqual(6, DamageCalculator.AttackDamage(new DamageRequest { BaseDamage = 8, TargetDef = 1, FlatReduction = 1 }));
        }

        private void UseFullCardCatalog() => _ctx.Cards = StageOneBattleSim.Loaded().Cards;
        private void KillAlly(RuntimeMonster ally, bool sacrifice = false)
        {
            if (sacrifice) { SacrificeTestSupport.SacrificeByEffect(_ctx, ally); return; }
            _ctx.Queue.EnqueueMain(new DamageAction { Source = _ctx.Player, Target = ally, BaseDamage = ally.CurrentHP + 100, IgnoreDefense = true, IgnoreShield = true });
            _ctx.Queue.Process();
        }
        // IMP-024B: 부활 HP = 최대 HP (RD08-Z04, RD-08 §15 #13 REPLACE: 기존 50%·올림 폐기). 같은 카드 인스턴스 1회 이동은 유지.
        [TestCase("NEC_MON_001", 10)] [TestCase("NEU_MON_003", 11)] [TestCase("NEU_MON_005", 1)]
        public void PrayerOfRebirth_RevivesNewEntityAtMaxHpAndPreservesSameRuntimeCard(string id, int maxHp)
        {
            UseFullCardCatalog(); var ally = Summon(id, SlotPosition.Front); var source = ally.SourceCard; KillAlly(ally);
            var prayer = InHand("HOL_SKL_004"); _ctx.Player.CurrentCrystal = 3;
            Assert.AreEqual(PlayResult.Ok, PlayRevive(prayer, ally)); _ctx.Queue.Process();
            var revived = RevivedFrom(source);
            Assert.AreEqual(maxHp, revived.CurrentHP, "최대 HP"); Assert.IsTrue(ally.IsDead);
            Assert.AreNotEqual(ally.EntityId, revived.EntityId, "새 전장 개체 ID");
            Assert.AreEqual(2, _ctx.Player.CurrentCrystal, "부활 성공은 Crystal 1을 소비한다");
            Assert.AreEqual(SlotPosition.Front, _ctx.Field.PositionOf(revived));
            Assert.AreSame(source, _ctx.Player.Deck.OnField.Single(c => c.InstanceId == source.InstanceId));
            Assert.IsFalse(_ctx.Graveyard.Contains(ally)); Assert.IsFalse(_ctx.Player.Deck.DiscardPile.Contains(source)); Assert.IsNull(source.DeathMark);
            Assert.AreEqual(CardZone.ExhaustPile, prayer.Zone);
        }
        [Test]
        public void PrayerOfRebirth_UsesFreeSlotAndClearsStatusesShieldAndStatBuffs()
        {
            UseFullCardCatalog(); var ally = Summon("NEU_MON_003", SlotPosition.Front);
            ally.Statuses.Apply(StatusType.Poison, 2, _ctx); ally.Statuses.Apply(StatusType.Weak, 2, _ctx);
            ally.Statuses.Apply(StatusType.Vulnerable, 2, _ctx); ally.Statuses.Apply(StatusType.Bind, 2, _ctx);
            ally.Statuses.Apply(StatusType.Stun, 2, _ctx); ally.Statuses.Apply(StatusType.Taunt, 1, _ctx);
            ally.Statuses.Apply(StatusType.Shield, 4, _ctx); ally.Attack.AdditiveModifier = 3;
            ally.MaxHP.AdditiveModifier = 2; ally.MaxHP.MultiplicativeModifier = 1.2f;
            KillAlly(ally); ally.Flags.Invincible = ally.Flags.Frozen = true;
            Summon("NEC_MON_001", SlotPosition.Front); var prayer = InHand("HOL_SKL_004"); _ctx.Player.CurrentCrystal = 3;
            Assert.AreEqual(PlayResult.Ok, PlayRevive(prayer, ally)); _ctx.Queue.Process();
            // IMP-024B: 부활은 사망 개체를 되살리지 않고 같은 카드의 새 개체를 배치 순서의 첫 빈 칸에 놓는다 (RD08-Z01·Z03). 부활 HP = 최대 HP (Z04).
            var revived = RevivedFrom(ally.SourceCard);
            // Front 점유 → 최소 빈 칸 Middle (RD04-S08 / IMP-010)
            Assert.AreEqual(SlotPosition.Middle, _ctx.Field.PositionOf(revived)); Assert.AreEqual(11, revived.CurrentHP, "최대 HP, 이전 임시 MaxHP 보정 없음");
            Assert.AreEqual(11, revived.MaxHP.FinalValue);
            Assert.AreEqual(0, revived.Shield); Assert.IsFalse(revived.Statuses.Has(StatusType.Poison));
            Assert.IsFalse(revived.Statuses.Has(StatusType.Weak)); Assert.IsFalse(revived.Statuses.Has(StatusType.Vulnerable));
            Assert.IsFalse(revived.Statuses.Has(StatusType.Bind)); Assert.IsFalse(revived.Statuses.Has(StatusType.Stun));
            Assert.IsFalse(revived.Statuses.Has(StatusType.Taunt)); Assert.IsFalse(revived.Flags.Invincible); Assert.IsFalse(revived.Flags.Frozen);
            Assert.AreEqual(0, revived.Attack.AdditiveModifier); Assert.IsTrue(ally.IsDead); Assert.IsFalse(_ctx.Graveyard.Contains(ally));
        }
        [Test]
        public void PrayerOfRebirth_TheSameMonsterCanDieAgainAndReturnWithAnotherCard()
        {
            UseFullCardCatalog(); var ally = Summon("NEU_MON_003", SlotPosition.Front); KillAlly(ally);
            var first = InHand("HOL_SKL_004"); var second = InHand("HOL_SKL_004"); _ctx.Player.CurrentCrystal = 3;
            Assert.AreEqual(PlayResult.Ok, PlayRevive(first, ally)); _ctx.Queue.Process();
            // IMP-024B: 부활은 사망 개체를 되살리지 않고 같은 카드의 새 개체를 배치 순서의 첫 빈 칸에 놓는다 (RD08-Z01·Z03). 재사망하면 표식이 새로 붙어 다시 부활 대상이 된다 (Z07).
            var firstLife = RevivedFrom(ally.SourceCard);
            KillAlly(firstLife);
            Assert.IsTrue(_ctx.Graveyard.Contains(firstLife));
            Assert.IsTrue(_ctx.Player.Deck.DiscardPile.Contains(ally.SourceCard));
            Assert.AreEqual(firstLife.EntityId, ally.SourceCard.DeathMark.LastEntityId);
            Assert.AreEqual(PlayResult.InvalidTarget, _ctx.PlayCard(second, ally), "사망 개체를 대상으로 받지 않는다");
            Assert.AreEqual(PlayResult.Ok, PlayRevive(second, firstLife)); _ctx.Queue.Process();
            var secondLife = RevivedFrom(ally.SourceCard);
            Assert.AreEqual(11, secondLife.CurrentHP);
            Assert.AreEqual(2, _ctx.Player.Deck.ExhaustPile.Count(c => c.CardId == "HOL_SKL_004"));
            Assert.AreEqual(1, _ctx.Player.Deck.OnField.Count(c => c.InstanceId == ally.SourceCard.InstanceId));
        }

        [Test]
        public void PrayerOfRebirth_WithFullFieldDoesNotSpendCrystalOrExhaust()
        {
            UseFullCardCatalog(); var ally = Summon("NEU_MON_003", SlotPosition.Front); KillAlly(ally);
            Summon("NEC_MON_001", SlotPosition.Front); Summon("NEC_MON_006", SlotPosition.Middle);
            Summon("NEC_MON_008", SlotPosition.Back); Summon("NEC_MON_001", SlotPosition.Extra1);
            var prayer = InHand("HOL_SKL_004"); _ctx.Player.CurrentCrystal = 3;
            Assert.AreEqual(PlayResult.InvalidTarget, PlayRevive(prayer, ally)); Assert.AreEqual(3, _ctx.Player.CurrentCrystal);
            Assert.AreEqual(CardZone.Hand, prayer.Zone); Assert.IsTrue(ally.IsDead); Assert.IsTrue(_ctx.Graveyard.Contains(ally));
        }
        // IMP-024A: 희생 Crystal +2가 RD08-D06으로 없어져 비부활 경로 기대 Crystal이 2씩 줄었다 (기존 4·5).
        // IMP-024B: 부활의 기도 경로 부활 HP = 최대 HP 18 (RD08-Z04, 기존 9 = 50%). 대천사(기존 충돌 콘텐츠)는 5 유지.
        [TestCase(false, false, 2, 18)]
        [TestCase(false, true, 3, 18)]
        [TestCase(true, false, 3, 5)]
        public void Revival_ClearsFrenzyButPreservesTwinSerpentAttacks(
            bool archangel, bool upgradedPrayer, int expectedCrystal, int expectedHp)
        {
            UseFullCardCatalog();
            var serpent = Summon("BEA_MON_007", SlotPosition.Front, upgraded: true);
            if (archangel) Summon("HOL_MON_012", SlotPosition.Back);
            Enemy(SlotPosition.Front, hp: 100);
            var frenzy = InHand("BEA_ACT_003");
            Assert.AreEqual(1, serpent.ExtraActionsThisTurn, "쌍두사의 기본 공격은 2회");
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(frenzy, serpent));
            _ctx.Queue.Process();
            Assert.AreEqual(2, serpent.ExtraActionsThisTurn, "광란을 쓰면 공격 3회");

            _ctx.Player.CurrentCrystal = 3;
            if (archangel)
            {
                KillAlly(serpent);
                Assert.IsEmpty(_ctx.Player.Deck.ExhaustPile);
            }
            else
            {
                SacrificeTestSupport.SacrificeByEffect(_ctx, serpent); // 효과 희생 (RD08-S01·S11)
                Assert.AreEqual(3, _ctx.Player.CurrentCrystal, "공통 희생 Crystal 없음 (RD08-D06)");
                var prayer = InHand("HOL_SKL_004", upgraded: upgradedPrayer);
                Assert.AreEqual(PlayResult.Ok, PlayRevive(prayer, serpent));
                _ctx.Queue.Process();
                CollectionAssert.AreEqual(new[] { prayer }, _ctx.Player.Deck.ExhaustPile);
            }

            // IMP-024B: 부활은 사망 개체를 되살리지 않고 같은 카드의 새 개체를 배치 순서의 첫 빈 칸에 놓는다 (RD08-Z01·Z03).
            var revived = RevivedFrom(serpent.SourceCard);
            Assert.AreEqual(expectedCrystal, _ctx.Player.CurrentCrystal);
            Assert.AreSame(revived, _ctx.Field.At(TeamType.Player, SlotPosition.Front));
            Assert.AreEqual(CardZone.OnField, serpent.SourceCard.Zone);
            Assert.IsTrue(serpent.SourceCard.Upgraded);
            Assert.AreEqual(18, revived.MaxHP.FinalValue);
            Assert.AreEqual(expectedHp, revived.CurrentHP);

            int attacks = 0;
            _ctx.Triggers.AllyAttacked += (_, attacker, target, killed) =>
            {
                if (attacker == revived) attacks++;
            };
            EndRoundNow();
            Assert.AreEqual(2, attacks, "부활한 턴에는 고유 공격 횟수만 유지");
        }

        [Test]
        public void Archangel_HealsCleansesAndRevivesOneAllyAtFiveHp()
        {
            UseFullCardCatalog(); var ally = Summon("NEU_MON_003", SlotPosition.Front); ally.CurrentHP = 4;
            ally.Statuses.Apply(StatusType.Burn, 2, _ctx); ally.Statuses.Apply(StatusType.Poison, 1, _ctx);
            ally.Statuses.Apply(StatusType.Weak, 2, _ctx); ally.Statuses.Apply(StatusType.Vulnerable, 2, _ctx);
            ally.Statuses.Apply(StatusType.Bind, 2, _ctx); ally.Statuses.Apply(StatusType.Stun, 2, _ctx);
            ally.Statuses.Apply(StatusType.Taunt, 1, _ctx); ally.Statuses.Apply(StatusType.Shield, 3, _ctx);
            Summon("HOL_MON_012", SlotPosition.Back); Assert.AreEqual(11, ally.CurrentHP, "HP 4 + 8 capped at max HP 11");
            Assert.IsFalse(ally.Statuses.Has(StatusType.Burn)); Assert.IsFalse(ally.Statuses.Has(StatusType.Poison));
            Assert.IsFalse(ally.Statuses.Has(StatusType.Weak)); Assert.IsFalse(ally.Statuses.Has(StatusType.Vulnerable));
            Assert.IsFalse(ally.Statuses.Has(StatusType.Bind)); Assert.IsFalse(ally.Statuses.Has(StatusType.Stun));
            Assert.IsTrue(ally.Statuses.Has(StatusType.Taunt)); Assert.AreEqual(3, ally.Shield);
            // IMP-024B: 부활은 사망 개체를 되살리지 않고 같은 카드의 새 개체를 배치 순서의 첫 빈 칸에 놓는다 (RD08-Z01·Z03).
            var source = ally.SourceCard; KillAlly(ally); Assert.IsTrue(ally.IsDead); var revived = RevivedFrom(source); Assert.AreEqual(5, revived.CurrentHP);
            Assert.AreEqual(SlotPosition.Front, _ctx.Field.PositionOf(revived)); Assert.AreSame(source, _ctx.Player.Deck.OnField.Single(c => c.InstanceId == source.InstanceId));
            Assert.IsFalse(_ctx.Graveyard.Contains(ally)); var second = Summon("NEC_MON_006", SlotPosition.Middle); KillAlly(second); Assert.IsTrue(second.IsDead);
        }
        [Test]
        public void Archangel_RevivesAnAllyExecutedByF4AuraOnlyOnce()
        {
            UseFullCardCatalog();
            var ally = Summon("NEU_MON_003", SlotPosition.Middle);
            Summon("HOL_MON_012", SlotPosition.Back);
            var boss = new RuntimeEnemy("F4", "ENE_4F_BOS_001", 87, 14, 0, true);
            Assert.IsTrue(_ctx.Field.PlaceBoss(boss, _ctx));
            var hit = new EnemyActionDef { ActionType = "AoE", Value = 3 };
            EnemyAi.Execute(_ctx, boss, new EnemyActionDef { ActionType = "ExecuteAura", Value = 25, Duration = 2 });
            var card = ally.SourceCard;
            ally.CurrentHP = 4;
            EnemyAi.Execute(_ctx, boss, hit);
            _ctx.Queue.Process();
            // IMP-024B: 부활은 사망 개체를 되살리지 않고 같은 카드의 새 개체를 배치 순서의 첫 빈 칸에 놓는다 (RD08-Z01·Z03). Front가 비어 있으므로 Front.
            Assert.IsTrue(ally.IsDead);
            var revived = RevivedFrom(card);
            Assert.AreEqual(5, revived.CurrentHP);
            Assert.AreEqual(SlotPosition.Front, _ctx.Field.PositionOf(revived));
            Assert.AreSame(card, _ctx.Player.Deck.OnField.Single(c => c.InstanceId == card.InstanceId));

            revived.CurrentHP = 2;
            EnemyAi.Execute(_ctx, boss, hit);
            _ctx.Queue.Process();
            Assert.IsTrue(revived.IsDead, "대천사의 다른 아군 부활은 1회");
            Assert.IsNull(RevivedFrom(card));
        }

        [Test]
        public void Archangel_RevivesItselfOnceWhenF4AuraExecutesIt()
        {
            // 대천사 최대 HP 30, 뒷열 DEF 5. 오라 25%는 HP*100 <= 750, 즉 7 이하.
            // 공격 6 - DEF 5 = 1. 8 → 7 이면 처형. 같은 사망은 1회이고 자신은 HP 5로 돌아온다 (D-87·D-88).
            UseFullCardCatalog();
            var angel = Summon("HOL_MON_012", SlotPosition.Back);
            var card = angel.SourceCard;
            var boss = new RuntimeEnemy("F4", "ENE_4F_BOS_001", 87, 14, 0, true);
            Assert.IsTrue(_ctx.Field.PlaceBoss(boss, _ctx));
            EnemyAi.Execute(_ctx, boss, new EnemyActionDef { ActionType = "ExecuteAura", Value = 25, Duration = 2 });
            var hit = new EnemyActionDef { ActionType = "AoE", Value = 6 };
            angel.CurrentHP = 8;
            EnemyAi.Execute(_ctx, boss, hit);
            _ctx.Queue.Process();
            // IMP-024B: 부활은 사망 개체를 되살리지 않고 같은 카드의 새 개체를 배치 순서의 첫 빈 칸에 놓는다 (RD08-Z01·Z03). 대천사 1회 한도는 원본 카드 기준 (RD-08 §12.2).
            Assert.IsTrue(angel.IsDead);
            var revived = RevivedFrom(card);
            Assert.AreEqual(5, revived.CurrentHP);
            Assert.IsTrue(angel.ArchangelRevivalUsed);
            Assert.AreEqual(SlotPosition.Front, _ctx.Field.PositionOf(revived));
            Assert.AreSame(card, _ctx.Player.Deck.OnField.Single(c => c.InstanceId == card.InstanceId));
            Assert.IsFalse(_ctx.Graveyard.Contains(angel));

            revived.CurrentHP = 2;
            EnemyAi.Execute(_ctx, boss, hit);
            _ctx.Queue.Process();
            Assert.IsTrue(revived.IsDead);
            Assert.IsNull(RevivedFrom(card), "같은 원본 카드의 대천사 자가 부활은 1회");
            Assert.AreEqual(1, _ctx.Graveyard.Count(m => ReferenceEquals(m, revived)));
        }

        [Test]
        public void Archangel_ExcludesSacrificeAndTokenButCanReviveItself()
        {
            UseFullCardCatalog(); var angel = Summon("HOL_MON_012", SlotPosition.Back); var sacrificed = Summon("NEC_MON_001", SlotPosition.Front);
            KillAlly(sacrificed, true); Assert.IsTrue(sacrificed.IsDead);
            var token = MonsterFactory.Token(4, 2, 0); Assert.AreEqual(SummonResult.Placed, _ctx.Field.TrySummonAlly(token, SlotPosition.Middle, _ctx));
            _ctx.Queue.Process(); KillAlly(token); Assert.IsTrue(token.IsDead);
            // IMP-024B: 부활은 사망 개체를 되살리지 않고 같은 카드의 새 개체를 배치 순서의 첫 빈 칸에 놓는다 (RD08-Z01·Z03).
            KillAlly(angel); var revived = RevivedFrom(angel.SourceCard); Assert.IsNotNull(revived, "D-61 has no owner-alive restriction"); Assert.AreEqual(5, revived.CurrentHP);
            Assert.AreEqual(SlotPosition.Front, _ctx.Field.PositionOf(revived));
        }
    }
}
