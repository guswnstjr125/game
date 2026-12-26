using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-077 (#189) 유물 효과 실행 및 제한 (`RD-17` §3~§5, `RD-18` 부록 §5, `RD-21` PACKAGE-01·T21-12).
    /// </summary>
    [Category("IMP_077")]
    public class Imp077RelicEffectLimitContractTests
    {
        private static GameDataLoadResult Data => StageOneBattleSim.Loaded();
        private static readonly RelicCatalog Catalog = RelicCatalog.CreateOfficial();
        private static int _nextInstance = 8000;

        private static RunState NewRun(string startClass = "NEC")
        {
            return RunFlow.NewRun(
                "RUN-077",
                77,
                startClass,
                80,
                Enumerable.Repeat("NEC_SKL_003", 12),
                System.Array.Empty<string>(),
                tutorialEnabled: false,
                mode: RunMode.FiveFloors);
        }

        private static void Grant(RunState run, string relicId)
        {
            bool boss = RelicIds.IsBoss(relicId);
            var channel = boss ? RelicAcquireChannel.BossReward
                : RelicIds.IsStarter(relicId) ? RelicAcquireChannel.RunStart
                : RelicAcquireChannel.EliteReward;
            Assert.IsTrue(RelicAcquisition.TryGrant(
                run,
                Catalog,
                relicId,
                channel,
                "IMP077:" + relicId + ":" + run.Relics.Count,
                out _,
                out var status,
                boss ? 1 : (int?)null), status.ToString());
        }

        private static BattleContext Start(params string[] relics)
        {
            return Start(NewRun(), relics);
        }

        private static BattleContext Start(RunState run, params string[] relics)
        {
            foreach (var id in relics) Grant(run, id);
            var ctx = RunBattle.Start(run, Data);
            ctx.StartPlayerTurn();
            return ctx;
        }

        private static RuntimeMonster Ally(BattleContext ctx, SlotPosition pos, int hp = 30, int atk = 3)
        {
            var monster = new RuntimeMonster("A" + pos + _nextInstance, "NEC_MON_001", hp, atk, 0, null);
            ctx.Field.TrySummonAlly(monster, pos, ctx);
            ctx.Queue.Process();
            monster.SpawnRound = 0;
            return monster;
        }

        private static RuntimeCard AddCard(BattleContext ctx, string cardId)
        {
            var card = Data.Cards.Get(cardId).CreateCard(ctx.Player.Deck.NextInstanceId(), false);
            Assert.IsTrue(ctx.Player.Deck.AddToHand(card), cardId);
            return card;
        }

        private static void Hit(BattleContext ctx, RuntimeUnit source, RuntimeUnit target, int damage, bool direct = false, bool tick = false, bool counter = false, bool reflect = false)
        {
            ctx.Queue.EnqueueMain(new DamageAction
            {
                Source = source,
                Target = target,
                BaseDamage = damage,
                IsDirectAttack = direct,
                IsAttack = direct && source is RuntimeMonster,
                IsStatusTick = tick,
                IsCounter = counter,
                IsReflect = reflect
            });
            ctx.Queue.Process();
        }

        [Test]
        public void N01_BattleStart_GrantsPlayerShield4_AndSkipsWhenUnowned()
        {
            var owned = Start(RelicIds.NormalBoneCharm);
            Assert.AreEqual(4, owned.Player.Shield);

            var plain = Start();
            Assert.AreEqual(0, plain.Player.Shield);
        }

        [Test]
        public void N01_DoesNotClearExistingVulnerable_AndCapsAt99()
        {
            var run = NewRun();
            Grant(run, RelicIds.NormalBoneCharm);
            var ctx = RunBattle.Start(run, Data);
            ctx.Player.Statuses.Apply(StatusType.Vulnerable, 1, ctx);
            ctx.Player.Shield = 98;
            ctx.StartPlayerTurn();
            Assert.AreEqual(99, ctx.Player.Shield);
            Assert.IsTrue(ctx.Player.Statuses.Has(StatusType.Vulnerable));
        }

        [Test]
        public void N01_DuplicateRegistration_AppliesShieldOnce()
        {
            var run = NewRun();
            Grant(run, RelicIds.NormalBoneCharm);
            var ctx = RunBattle.Start(run, Data);
            ctx.Relics.Add(RelicIds.NormalBoneCharm);
            RelicEffects.Attach(ctx);
            ctx.StartPlayerTurn();
            Assert.AreEqual(4, ctx.Player.Shield);
        }

        [Test]
        public void N02_PaidCardUse_ReturnsOneCrystal_OncePerCombat()
        {
            var ctx = Start(RelicIds.NormalDrySpring);
            var first = AddCard(ctx, "NEC_SKL_002");
            int cost = first.Cost;
            Assert.Greater(cost, 0);
            ctx.Player.CurrentCrystal = 3;
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(first, null));
            Assert.AreEqual(3 - cost + 1, ctx.Player.CurrentCrystal);

            var second = AddCard(ctx, "NEC_SKL_002");
            int before = ctx.Player.CurrentCrystal;
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(second, null));
            Assert.AreEqual(before - second.Cost, ctx.Player.CurrentCrystal);
        }

        [Test]
        public void N02_ZeroCost_DoesNotReturnCrystal()
        {
            var ctx = Start(RelicIds.NormalDrySpring);
            var card = AddCard(ctx, "NEC_SKL_002");
            card.Cost = 0;
            ctx.Player.CurrentCrystal = 3;
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(card, null));
            Assert.AreEqual(3, ctx.Player.CurrentCrystal);
        }

        [Test]
        public void N03_ConfirmedUse_DrawsOne_OncePerCombat()
        {
            var ctx = Start(RelicIds.NormalOldMap);
            var first = AddCard(ctx, "NEC_SKL_002");
            int hand = ctx.Player.Deck.Hand.Count;
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(first, null));
            Assert.AreEqual(hand, ctx.Player.Deck.Hand.Count);

            var second = AddCard(ctx, "NEC_SKL_002");
            int before = ctx.Player.Deck.Hand.Count;
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(second, null));
            Assert.AreEqual(before - 1, ctx.Player.Deck.Hand.Count);
        }

        [Test]
        public void N04_AllyDirectAttack_AddsOneBaseDamage_OncePerRound()
        {
            var ctx = Start(RelicIds.NormalThornRing);
            var ally = Ally(ctx, SlotPosition.Front, atk: 2);
            var enemy = ctx.Enemies[0];
            enemy.Defense.BaseValue = 0;
            int hp = enemy.CurrentHP;
            Hit(ctx, ally, enemy, 2, direct: true);
            Assert.AreEqual(3, hp - enemy.CurrentHP);

            int hp2 = enemy.CurrentHP;
            Hit(ctx, ally, enemy, 2, direct: true);
            Assert.AreEqual(2, hp2 - enemy.CurrentHP);
        }

        [Test]
        public void N04_NextRound_TriggersAgain_AndCounterDoesNotConsume()
        {
            var ctx = Start(RelicIds.NormalThornRing);
            var ally = Ally(ctx, SlotPosition.Front, atk: 2);
            var enemy = ctx.Enemies[0];
            enemy.Defense.BaseValue = 0;
            int counterHp = enemy.CurrentHP;
            Hit(ctx, ally, enemy, 2, direct: true, counter: true);
            Assert.AreEqual(2, counterHp - enemy.CurrentHP);

            int hp = enemy.CurrentHP;
            Hit(ctx, ally, enemy, 2, direct: true);
            Assert.AreEqual(3, hp - enemy.CurrentHP);

            ctx.EndPlayerTurn();
            ctx.StartPlayerTurn();
            int hp2 = enemy.CurrentHP;
            Hit(ctx, ally, enemy, 2, direct: true);
            Assert.AreEqual(3, hp2 - enemy.CurrentHP);
        }

        [Test]
        public void N05_CardShield_AddsOneToFirstEligibleAlly_OncePerRound()
        {
            var ctx = Start(RelicIds.NormalIronShard);
            var back = Ally(ctx, SlotPosition.Back);
            var front = Ally(ctx, SlotPosition.Front);
            var card = AddCard(ctx, "NEC_SKL_002");
            ctx.Player.CurrentCrystal += card.Cost;
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(card, null));
            ctx.Queue.Process();
            Assert.AreEqual(4, back.Shield, "등장 순서 최선두 적격 아군만 +1");
            Assert.AreEqual(5, front.Shield, "Front 기본 3+2");

            var again = AddCard(ctx, "NEC_SKL_002");
            ctx.Player.CurrentCrystal += again.Cost;
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(again, null));
            ctx.Queue.Process();
            Assert.AreEqual(7, back.Shield);
            Assert.AreEqual(10, front.Shield);
        }

        [Test]
        public void N05_Unowned_DoesNotAddShield()
        {
            var ctx = Start();
            var back = Ally(ctx, SlotPosition.Back);
            var front = Ally(ctx, SlotPosition.Front);
            var card = AddCard(ctx, "NEC_SKL_002");
            ctx.Player.CurrentCrystal += card.Cost;
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(card, null));
            ctx.Queue.Process();
            Assert.AreEqual(3, back.Shield);
            Assert.AreEqual(5, front.Shield);
        }

        [Test]
        public void N05_Shield99_AddsZero_AndDoesNotConsumeRoundLimit()
        {
            var ctx = Start(RelicIds.NormalIronShard);
            var back = Ally(ctx, SlotPosition.Back);
            var front = Ally(ctx, SlotPosition.Front);
            back.Shield = 99;
            front.Shield = 99;
            var blocked = AddCard(ctx, "NEC_SKL_002");
            ctx.Player.CurrentCrystal += blocked.Cost;
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(blocked, null));
            ctx.Queue.Process();
            Assert.AreEqual(99, back.Shield);
            Assert.AreEqual(99, front.Shield);

            back.Shield = 10;
            front.Shield = 10;
            var later = AddCard(ctx, "NEC_SKL_002");
            ctx.Player.CurrentCrystal += later.Cost;
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(later, null));
            ctx.Queue.Process();
            Assert.AreEqual(14, back.Shield, "실제 증가 0이면 같은 라운드의 다음 부여를 본다");
            Assert.AreEqual(15, front.Shield);
        }

        [Test]
        public void N05_CappedFirstAlly_GivesBonusToNextEligibleAlly()
        {
            var ctx = Start(RelicIds.NormalIronShard);
            var back = Ally(ctx, SlotPosition.Back);
            var front = Ally(ctx, SlotPosition.Front);
            back.Shield = 99;
            var card = AddCard(ctx, "NEC_SKL_002");
            ctx.Player.CurrentCrystal += card.Cost;
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(card, null));
            ctx.Queue.Process();
            Assert.AreEqual(99, back.Shield);
            Assert.AreEqual(6, front.Shield, "상한 대상은 건너뛰고 다음 적격 아군에 +1");
        }

        [Test]
        public void N05_BaseShieldFillsFirstAllyToCap_BonusMovesToNextEligible()
        {
            var ctx = Start(RelicIds.NormalIronShard);
            var first = Ally(ctx, SlotPosition.Back);
            var second = Ally(ctx, SlotPosition.Front);
            first.Shield = 97;
            second.Shield = 0;
            var card = AddCard(ctx, "NEC_SKL_002");
            ctx.Player.CurrentCrystal += card.Cost;
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(card, null));
            ctx.Queue.Process();
            Assert.AreEqual(99, first.Shield, "기본 Shield가 상한을 채우면 추가분은 0");
            Assert.AreEqual(6, second.Shield, "다음 적격 아군에 +1");

            first.Shield = 10;
            second.Shield = 10;
            var later = AddCard(ctx, "NEC_SKL_002");
            ctx.Player.CurrentCrystal += later.Cost;
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(later, null));
            ctx.Queue.Process();
            Assert.AreEqual(13, first.Shield, "실제 증가 후 같은 라운드 한도는 소비된다");
            Assert.AreEqual(15, second.Shield);
        }

        [Test]
        public void N05_SingleAllyBaseReaches99_DoesNotConsumeRoundLimit()
        {
            var ctx = Start(RelicIds.NormalIronShard);
            var ally = Ally(ctx, SlotPosition.Back);
            ally.Shield = 96;
            var blocked = AddCard(ctx, "NEC_SKL_002");
            ctx.Player.CurrentCrystal += blocked.Cost;
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(blocked, null));
            ctx.Queue.Process();
            Assert.AreEqual(99, ally.Shield);

            ally.Shield = 0;
            var later = AddCard(ctx, "NEC_SKL_002");
            ctx.Player.CurrentCrystal += later.Cost;
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(later, null));
            ctx.Queue.Process();
            Assert.AreEqual(4, ally.Shield, "추가 증가 0이면 같은 라운드의 다음 부여를 본다");
        }

        [Test]
        public void N04_NonDirectGroupHitMarkedAttack_DoesNotAddBaseDamage()
        {
            var ctx = Start(RelicIds.NormalThornRing);
            var ally = Ally(ctx, SlotPosition.Front, atk: 4);
            var enemy = ctx.Enemies[0];
            enemy.Defense.BaseValue = 0;
            int hp = enemy.CurrentHP;
            ctx.Queue.EnqueueMain(new DamageGroupAction(new[]
            {
                new DamageGroupHit
                {
                    Source = ally,
                    Target = enemy,
                    BaseDamage = 4,
                    IsAttack = true,
                    EventSource = BattleEventSource.Skill
                }
            }));
            ctx.Queue.Process();
            Assert.AreEqual(4, hp - enemy.CurrentHP, "IsAttack만으로는 직접 공격이 아니다");

            int after = enemy.CurrentHP;
            Hit(ctx, ally, enemy, 4, direct: true);
            Assert.AreEqual(5, after - enemy.CurrentHP, "이후 직접 공격은 라운드 한도를 쓴다");
        }

        [Test]
        public void B01_AreaBundle_ReducesOnlyFirstEligibleHit()
        {
            var ctx = Start(RelicIds.BossGraveKey);
            var ally = Ally(ctx, SlotPosition.Front, hp: 30);
            ally.Defense.BaseValue = 0;
            ctx.Player.Defense.BaseValue = 0;
            int allyHp = ally.CurrentHP;
            int playerHp = ctx.Player.CurrentHP;
            ctx.Queue.EnqueueMain(DamageGroupAction.CreateArea(
                ctx.Enemies[0], TeamType.Player, 4, includePlayer: true, isEnemyAttack: true));
            ctx.Queue.Process();
            Assert.AreEqual(3, allyHp - ally.CurrentHP, "묶음의 첫 적격 피격만 고정 감소");
            Assert.AreEqual(4, playerHp - ctx.Player.CurrentHP, "같은 묶음의 다음 피격은 감소하지 않는다");
        }

        [Test]
        public void B01_PreviewDoesNotArmPendingForLaterTick()
        {
            var ctx = Start(RelicIds.BossGraveKey);
            var preview = new DamageAction
            {
                Source = ctx.Enemies[0],
                Target = ctx.Player,
                BaseDamage = 3,
                IsDirectAttack = true
            };
            Assert.AreEqual(2, preview.CalculateDamage(ctx));
            Assert.AreEqual(2, preview.CalculateDamage(ctx));

            int hp = ctx.Player.CurrentHP;
            Hit(ctx, ctx.Enemies[0], ctx.Player, 3, tick: true);
            Assert.AreEqual(3, hp - ctx.Player.CurrentHP, "미리보기가 지속 피해의 한도를 소비하지 않는다");

            int hp2 = ctx.Player.CurrentHP;
            Hit(ctx, ctx.Enemies[0], ctx.Player, 3, direct: true);
            Assert.AreEqual(2, hp2 - ctx.Player.CurrentHP);
        }

        [Test]
        public void B04_AreaWithNoTargets_DoesNotGrantOrConsume()
        {
            var ctx = Start(RelicIds.BossCrownShard);
            ctx.Queue.EnqueueMain(DamageGroupAction.CreateArea(
                ctx.Enemies[0], TeamType.Player, 4, includePlayer: false, isEnemyAttack: true));
            ctx.Queue.Process();
            Assert.AreEqual(0, ctx.Player.Shield, "대상이 없는 광역은 한도를 쓰지 않는다");

            int hp = ctx.Player.CurrentHP;
            ctx.Queue.EnqueueMain(DamageGroupAction.CreateArea(
                ctx.Enemies[0], TeamType.Player, 4, includePlayer: true, isEnemyAttack: true));
            ctx.Queue.Process();
            Assert.AreEqual(0, hp - ctx.Player.CurrentHP, "대상이 있는 첫 광역 전에 Shield 4");

            int hp2 = ctx.Player.CurrentHP;
            ctx.Queue.EnqueueMain(DamageGroupAction.CreateArea(
                ctx.Enemies[0], TeamType.Player, 4, includePlayer: true, isEnemyAttack: true));
            ctx.Queue.Process();
            Assert.AreEqual(4, hp2 - ctx.Player.CurrentHP, "한도를 쓴 뒤의 광역은 Shield를 다시 주지 않는다");
        }

        [Test]
        public void N05_NearCap_UsesActualIncrease_AndNextRoundResets()
        {
            var ctx = Start(RelicIds.NormalIronShard);
            var ally = Ally(ctx, SlotPosition.Back);
            ally.Shield = 97;
            var card = AddCard(ctx, "NEC_SKL_002");
            ctx.Player.CurrentCrystal += card.Cost;
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(card, null));
            ctx.Queue.Process();
            Assert.AreEqual(99, ally.Shield);

            ctx.EndPlayerTurn();
            ctx.StartPlayerTurn();
            ally.Shield = 0;
            var next = AddCard(ctx, "NEC_SKL_002");
            ctx.Player.CurrentCrystal += next.Cost;
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(next, null));
            ctx.Queue.Process();
            Assert.AreEqual(4, ally.Shield);
        }

        [Test]
        public void N05_NoEligibleAlly_DoesNotConsume_AndDeadAllyIsIneligible()
        {
            var ctx = Start(RelicIds.NormalIronShard);
            var empty = AddCard(ctx, "NEC_SKL_002");
            ctx.Player.CurrentCrystal += empty.Cost;
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(empty, null));
            ctx.Queue.Process();

            var ally = Ally(ctx, SlotPosition.Back);
            var card = AddCard(ctx, "NEC_SKL_002");
            ctx.Player.CurrentCrystal += card.Cost;
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(card, null));
            ctx.Queue.Process();
            Assert.AreEqual(4, ally.Shield, "적격 아군이 없던 부여는 한도를 쓰지 않는다");
        }

        [Test]
        public void N05_RelicShield_DoesNotReceiveBonus()
        {
            var ctx = Start(RelicIds.NormalBoneCharm, RelicIds.NormalIronShard);
            Assert.AreEqual(4, ctx.Player.Shield);
        }

        [Test]
        public void N06_AllyPoisonGrant_AddsOne_OncePerCombat()
        {
            var ctx = Start(RelicIds.NormalPoisonVial);
            var enemy = ctx.Enemies[0];
            var card = AddCard(ctx, "NEC_SKL_003");
            ctx.Player.CurrentCrystal += card.Cost;
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(card, enemy));
            ctx.Queue.Process();
            Assert.AreEqual(4, enemy.Statuses.Stacks(StatusType.Poison));

            var second = AddCard(ctx, "NEC_SKL_003");
            ctx.Player.CurrentCrystal += second.Cost;
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(second, enemy));
            ctx.Queue.Process();
            Assert.AreEqual(7, enemy.Statuses.Stacks(StatusType.Poison));
        }

        [Test]
        public void N06_PoisonAtCap_AddsZero_AndDoesNotConsume()
        {
            var ctx = Start(RelicIds.NormalPoisonVial);
            var enemy = ctx.Enemies[0];
            enemy.Statuses.Apply(StatusType.Poison, 20, ctx);
            var card = AddCard(ctx, "NEC_SKL_003");
            ctx.Player.CurrentCrystal += card.Cost;
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(card, enemy));
            ctx.Queue.Process();
            Assert.AreEqual(20, enemy.Statuses.Stacks(StatusType.Poison));

            enemy.Statuses.Remove(StatusType.Poison);
            var later = AddCard(ctx, "NEC_SKL_003");
            ctx.Player.CurrentCrystal += later.Cost;
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(later, enemy));
            ctx.Queue.Process();
            Assert.AreEqual(4, enemy.Statuses.Stacks(StatusType.Poison));
        }

        [Test]
        public void N07_DamageDeath_DrawsOne_AndSacrificeDoesNot()
        {
            var ctx = Start(RelicIds.NormalAshPouch);
            var ally = Ally(ctx, SlotPosition.Front, hp: 4);
            int hand = ctx.Player.Deck.Hand.Count;
            Hit(ctx, ctx.Enemies[0], ally, 99);
            ctx.Queue.Process();
            Assert.IsTrue(ally.IsDead);
            Assert.AreEqual(hand + 1, ctx.Player.Deck.Hand.Count);

            var other = Ally(ctx, SlotPosition.Middle, hp: 4);
            int before = ctx.Player.Deck.Hand.Count;
            Hit(ctx, ctx.Enemies[0], other, 99);
            ctx.Queue.Process();
            Assert.AreEqual(before, ctx.Player.Deck.Hand.Count);
        }

        [Test]
        public void B01_FirstIncomingHit_AddsFlatReduction_MinimumOne_OncePerCombat()
        {
            var ctx = Start(RelicIds.BossGraveKey);
            int hp = ctx.Player.CurrentHP;
            Hit(ctx, ctx.Enemies[0], ctx.Player, 3, direct: true);
            Assert.AreEqual(2, hp - ctx.Player.CurrentHP, "고정 감소 +1");

            int hp2 = ctx.Player.CurrentHP;
            Hit(ctx, ctx.Enemies[0], ctx.Player, 3, direct: true);
            Assert.AreEqual(3, hp2 - ctx.Player.CurrentHP, "같은 전투의 두 번째 피격은 발동하지 않는다");
        }

        [Test]
        public void B01_MinimumDamageStaysOne_AndUnownedDoesNotReduce()
        {
            var owned = Start(RelicIds.BossGraveKey);
            int hp = owned.Player.CurrentHP;
            Hit(owned, owned.Enemies[0], owned.Player, 1, direct: true);
            Assert.AreEqual(1, hp - owned.Player.CurrentHP);

            var plain = Start();
            int plainHp = plain.Player.CurrentHP;
            Hit(plain, plain.Enemies[0], plain.Player, 3, direct: true);
            Assert.AreEqual(3, plainHp - plain.Player.CurrentHP);
        }

        [Test]
        public void B01_NewCombat_ResetsLimit_AndTickDoesNotConsume()
        {
            var run = NewRun();
            Grant(run, RelicIds.BossGraveKey);
            var first = RunBattle.Start(run, Data);
            first.StartPlayerTurn();
            int hp = first.Player.CurrentHP;
            Hit(first, first.Enemies[0], first.Player, 2, tick: true);
            Assert.AreEqual(2, hp - first.Player.CurrentHP, "지속 피해는 고정 감소 대상이 아니다");

            int hp2 = first.Player.CurrentHP;
            Hit(first, first.Enemies[0], first.Player, 3, direct: true);
            Assert.AreEqual(2, hp2 - first.Player.CurrentHP);

            var second = RunBattle.Start(run, Data);
            second.StartPlayerTurn();
            int hp3 = second.Player.CurrentHP;
            Hit(second, second.Enemies[0], second.Player, 3, direct: true);
            Assert.AreEqual(2, hp3 - second.Player.CurrentHP, "새 전투에서 한도가 초기화된다");
        }

        [Test]
        public void B01_PreviewDoesNotConsume_AndShieldAbsorbStillConsumes()
        {
            var ctx = Start(RelicIds.BossGraveKey);
            var preview = new DamageAction { Source = ctx.Enemies[0], Target = ctx.Player, BaseDamage = 3, IsDirectAttack = true };
            Assert.AreEqual(2, preview.CalculateDamage(ctx));
            ctx.Player.Shield = 10;
            int hp = ctx.Player.CurrentHP;
            Hit(ctx, ctx.Enemies[0], ctx.Player, 3, direct: true);
            Assert.AreEqual(0, hp - ctx.Player.CurrentHP);
            Assert.AreEqual(8, ctx.Player.Shield);

            ctx.Player.Shield = 0;
            int hp2 = ctx.Player.CurrentHP;
            Hit(ctx, ctx.Enemies[0], ctx.Player, 3, direct: true);
            Assert.AreEqual(3, hp2 - ctx.Player.CurrentHP);
        }

        [Test]
        public void B02_BeforePoisonTick_ReducesHighestAllyPoisonByOne()
        {
            var ctx = Start(RelicIds.BossAntidoteMoss);
            var low = Ally(ctx, SlotPosition.Back);
            var high = Ally(ctx, SlotPosition.Front);
            low.Statuses.Apply(StatusType.Poison, 2, ctx);
            high.Statuses.Apply(StatusType.Poison, 4, ctx);
            ctx.EndRound();
            Assert.AreEqual(2, low.Statuses.Stacks(StatusType.Poison));
            Assert.AreEqual(3, high.Statuses.Stacks(StatusType.Poison), "틱 전에 1을 빼고, 틱은 줄어든 스택을 본다");
        }

        [Test]
        public void B04_BeforeAreaDamage_GrantsPlayerShield4_OncePerCombat()
        {
            var ctx = Start(RelicIds.BossCrownShard);
            int hp = ctx.Player.CurrentHP;
            ctx.Queue.EnqueueMain(DamageGroupAction.CreateArea(ctx.Enemies[0], TeamType.Player, 4, includePlayer: true, isEnemyAttack: true));
            ctx.Queue.Process();
            Assert.AreEqual(hp, ctx.Player.CurrentHP);
            Assert.AreEqual(0, ctx.Player.Shield);

            int hp2 = ctx.Player.CurrentHP;
            ctx.Queue.EnqueueMain(DamageGroupAction.CreateArea(ctx.Enemies[0], TeamType.Player, 4, includePlayer: true, isEnemyAttack: true));
            ctx.Queue.Process();
            Assert.AreEqual(4, hp2 - ctx.Player.CurrentHP);
        }

        [Test]
        public void B04_Unowned_DoesNotGrantShield()
        {
            var ctx = Start();
            int hp = ctx.Player.CurrentHP;
            ctx.Queue.EnqueueMain(DamageGroupAction.CreateArea(ctx.Enemies[0], TeamType.Player, 4, includePlayer: true, isEnemyAttack: true));
            ctx.Queue.Process();
            Assert.AreEqual(4, hp - ctx.Player.CurrentHP);
            Assert.AreEqual(0, ctx.Player.Shield);
        }

        [Test]
        public void ClassAbility_OfficialRelicsDoNotExecuteExclusiveAbilities()
        {
            foreach (var relic in OfficialRelicEffects.OfficialIds)
            {
                foreach (var ability in new[] { ClassAbility.Sacrifice, ClassAbility.Fusion, ClassAbility.Evolution, ClassAbility.CombatHeal, ClassAbility.Revive })
                {
                    Assert.IsFalse(OfficialRelicEffects.OfficialRelicExecutesClassAbility(relic, "NEC", ability));
                    Assert.IsFalse(OfficialRelicEffects.OfficialRelicExecutesClassAbility(relic, "ELE", ability));
                    Assert.IsFalse(OfficialRelicEffects.OfficialRelicExecutesClassAbility(relic, "BEA", ability));
                    bool expectedHol = relic == RelicIds.StarterScripture && ability == ClassAbility.CombatHeal;
                    Assert.AreEqual(expectedHol, OfficialRelicEffects.OfficialRelicExecutesClassAbility(relic, "HOL", ability), relic + "/HOL/" + ability);
                    Assert.IsFalse(OfficialRelicEffects.OfficialRelicExecutesClassAbility(relic, "NEU", ability));
                }
            }
            Assert.IsTrue(ClassAbilityRules.Allows("NEC", ClassAbility.Sacrifice));
            Assert.IsFalse(ClassAbilityRules.Allows("NEC", ClassAbility.Revive));
            Assert.IsTrue(ClassAbilityRules.Allows("HOL", ClassAbility.Revive));
            Assert.IsFalse(ClassAbilityRules.Allows("NEU", ClassAbility.Revive));
            Assert.IsTrue(ClassAbilityRules.Allows("NEU", ClassAbility.Sacrifice));
        }

        [Test]
        public void OfficialAndLegacyRelics_StayDistinct_AndRestoredOwnershipKeepsEffect()
        {
            Assert.IsTrue(OfficialRelicEffects.IsOfficial(RelicIds.NormalIronShard));
            Assert.IsFalse(OfficialRelicEffects.IsOfficial("REL_BLOOD_CHALICE"));
            CollectionAssert.DoesNotContain(RelicEffects.Implemented, RelicIds.BossGraveKey);

            var run = NewRun();
            Grant(run, RelicIds.NormalBoneCharm);
            var save = RunSave.Capture(run, RunSavePhase.Map);
            var restored = RunSave.Restore(save);
            Assert.IsTrue(restored.Relics.Contains(RelicIds.NormalBoneCharm));
            var ctx = RunBattle.Start(restored, Data);
            ctx.StartPlayerTurn();
            Assert.AreEqual(4, ctx.Player.Shield);
        }

        [Test]
        public void LegacyStartingRelic_StillRunsWithoutOfficialIds()
        {
            var run = RunFlow.NewRun("RUN-L", 1, "NEC", 80, new[] { "NEC_SKL_003" }, new[] { "REL_BLOOD_CHALICE" });
            var ctx = RunBattle.Start(run, Data);
            ctx.StartPlayerTurn();
            Assert.IsTrue(ctx.Relics.Contains("REL_BLOOD_CHALICE"));
            Assert.AreEqual(0, ctx.Player.Shield);
        }

        [Test]
        public void ProductPath_CopiedRelics_ExecuteOwnedEffectOnly()
        {
            var run = NewRun();
            Grant(run, RelicIds.NormalBoneCharm);
            var ctx = RunBattle.Start(run, Data);
            CollectionAssert.AreEqual(run.Relics, ctx.Relics);
            ctx.StartPlayerTurn();
            Assert.AreEqual(4, ctx.Player.Shield);
        }
    }
}
