using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// 1단계 유물 8종 (#44, #76 2-4): `24` §1, `06` Relics_MVP, D-04·D-15·D-69·D-76. 기대값은 손으로 적는다.
    /// </summary>
    [Category("Stage1")]
    public class RelicTests
    {
        private static GameDataLoadResult Data => StageOneBattleSim.Loaded();

        /// <summary>F1-N1 전투 (구울 ×2). 덱은 손패로 다 들어오도록 5장 이하.</summary>
        private static BattleContext Battle(string[] relics, params string[] deck)
        {
            var run = RunFlow.NewRun("RUN-L", 1, "NEC", 80, deck.Length > 0 ? deck : new[] { "NEC_SKL_003" }, relics);
            var ctx = RunBattle.Start(run, Data);
            ctx.StartPlayerTurn();
            return ctx;
        }

        private static RuntimeMonster Ally(BattleContext ctx, SlotPosition pos, int hp = 30, int atk = 3)
        {
            var m = new RuntimeMonster("A" + pos, "NEC_MON_001", hp, atk, 0, null);
            ctx.Field.TrySummonAlly(m, pos, ctx);
            ctx.Queue.Process();
            // 유물 검증용 픽스처: 전투 시작 배치(등장 라운드 0)로 취급해 기본 공격 자격을 준다 (RD05-R10).
            m.SpawnRound = 0;
            return m;
        }

        private static void Hit(BattleContext ctx, RuntimeUnit source, RuntimeUnit target, int dmg, bool tick = false, bool attack = false)
        {
            ctx.Queue.EnqueueMain(new DamageAction
            {
                Source = source, Target = target, BaseDamage = dmg,
                IsStatusTick = tick, IsAttack = attack,
                // FIX-013-01: EnemyAttackHit는 공식 직접 공격(IsDirectAttack)에서만 발행 (`RD05-C01`·`C09`).
                IsDirectAttack = !tick && source is RuntimeEnemy
            });
            ctx.Queue.Process();
        }

        // ---------- 피의 잔·굶주린 자의 뼈 (D-04·D-15) ----------

        [Test]
        public void Chalice_And_Boss1F_GiveNoSacrificeCrystal()
        {
            // IMP-024A: 레벨 희생 Crystal과 턴 첫 희생 보너스(D-04·D-15)는 RD08-D06·§15 #1·#2로 제거 (기존 3·4).
            // 피의 잔·굶주린 자의 뼈의 대체 효과는 RD-17 담당이다.
            var ctx = Battle(new[] { "REL_BLOOD_CHALICE", "REL_BOSS_1F" });
            var a = Ally(ctx, SlotPosition.Front);
            var b = Ally(ctx, SlotPosition.Middle);
            ctx.Player.CurrentCrystal = 0;
            SacrificeTestSupport.SacrificeByEffect(ctx, a);
            Assert.AreEqual(0, ctx.Player.CurrentCrystal);
            SacrificeTestSupport.SacrificeByEffect(ctx, b);
            Assert.AreEqual(0, ctx.Player.CurrentCrystal);
            Assert.IsTrue(a.IsDead && b.IsDead);
        }

        // ---------- REL_COM_001 낡은 뼈조각 (D-76) ----------

        [Test]
        public void Com001_SpendToZero_Plus1_OncePerTurn()
        {
            var ctx = Battle(new[] { "REL_COM_001" });
            Assert.AreEqual(3, ctx.Player.CurrentCrystal);
            ctx.Player.TrySpendCrystal(1);
            Assert.AreEqual(2, ctx.Player.CurrentCrystal);
            ctx.Player.TrySpendCrystal(2);
            Assert.AreEqual(1, ctx.Player.CurrentCrystal, "2 → 0이 된 순간 +1");
            ctx.Player.TrySpendCrystal(1);
            Assert.AreEqual(0, ctx.Player.CurrentCrystal, "턴당 1회");
            ctx.Player.TrySpendCrystal(0);
            Assert.AreEqual(0, ctx.Player.CurrentCrystal, "0 비용은 쓰는 것이 아니다");
            ctx.EndPlayerTurn();
            ctx.StartPlayerTurn();
            ctx.Player.TrySpendCrystal(3);
            Assert.AreEqual(1, ctx.Player.CurrentCrystal, "다음 턴 다시");
        }

        [Test]
        public void Com001_CardCostCounts()
        {
            var ctx = Battle(new[] { "REL_COM_001" }, "NEC_SKL_003", "NEC_SKL_003", "NEC_SKL_003");
            var e = ctx.Enemies[0];
            foreach (var card in ctx.Player.Deck.Hand.ToList())
            {
                Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(card, e));
                ctx.Queue.Process();
            }
            Assert.AreEqual(1, ctx.Player.CurrentCrystal, "부패의 손길 ×3 (비용 1): 3 → 0 → +1");
        }

        // ---------- REL_COM_002 독이 든 가시 (D-76) ----------

        [Test]
        public void Com002_EnemyAttackOnAllyOrPlayer_AttackerPoison1_EachHit()
        {
            var ctx = Battle(new[] { "REL_COM_002" });
            var ally = Ally(ctx, SlotPosition.Front);
            var enemy = ctx.Enemies[0];
            Hit(ctx, enemy, ally, 5);
            Assert.AreEqual(1, enemy.Statuses.Stacks(StatusType.Poison));
            Hit(ctx, enemy, ctx.Player, 5);
            Assert.AreEqual(2, enemy.Statuses.Stacks(StatusType.Poison), "플레이어 피격도");
            ally.Statuses.Apply(StatusType.Shield, 50, ctx);
            Hit(ctx, enemy, ally, 5);
            Assert.AreEqual(3, enemy.Statuses.Stacks(StatusType.Poison), "Shield가 다 막아도");
            Hit(ctx, enemy, ally, 5, tick: true);
            Assert.AreEqual(3, enemy.Statuses.Stacks(StatusType.Poison), "틱은 아니다");
        }

        [Test]
        public void Com002_AoeOnFour_Poison4_DeadAttackerNone()
        {
            var ctx = Battle(new[] { "REL_COM_002" });
            var allies = new[] { Ally(ctx, SlotPosition.Front), Ally(ctx, SlotPosition.Middle), Ally(ctx, SlotPosition.Back) };
            var enemy = ctx.Enemies[0];
            // FIX-013-01: 공식 직접 피격 계약상 EnemyAttackHit는 IsDirectAttack=true에서만 발행(REL_COM_002 광역 이관은 IMP-077).
            foreach (var t in allies.Cast<RuntimeUnit>().Concat(new[] { ctx.Player }))
                ctx.Queue.EnqueueMain(new DamageAction { Source = enemy, Target = t, BaseDamage = 4, IsDirectAttack = true });
            ctx.Queue.Process();
            Assert.AreEqual(4, enemy.Statuses.Stacks(StatusType.Poison), "직접 피격 4건 → 4");

            var other = ctx.Enemies[1];
            Hit(ctx, null, other, 999, tick: true); // 공격자가 먼저 죽었다
            Hit(ctx, other, allies[0], 3);
            Assert.AreEqual(0, other.Statuses.Stacks(StatusType.Poison));
        }

        // ---------- REL_COM_003 피 묻은 장갑 (D-76) ----------

        [Test]
        public void Com003_TenPercentVulnerablePerAllyAttack()
        {
            int vul = 0, n = 2000;
            for (int seed = 1; seed <= n; seed++)
            {
                var run = RunFlow.NewRun("RUN-G", seed, "NEC", 80, new[] { "NEC_SKL_003" }, new[] { "REL_COM_003" });
                var ctx = RunBattle.Start(run, Data);
                ctx.StartPlayerTurn();
                Ally(ctx, SlotPosition.Front, atk: 2);
                var target = ctx.Enemies[0];
                Hit(ctx, ctx.Allies[0], target, 2, attack: true);
                if (target.Statuses.Has(StatusType.Vulnerable)) vul++;
            }
            Assert.AreEqual(0.10, vul / (double)n, 0.02);
        }

        [Test]
        public void Com003_KilledTargetGetsNothing()
        {
            for (int seed = 1; seed <= 200; seed++)
            {
                var run = RunFlow.NewRun("RUN-G", seed, "NEC", 80, new[] { "NEC_SKL_003" }, new[] { "REL_COM_003" });
                var ctx = RunBattle.Start(run, Data);
                ctx.StartPlayerTurn();
                var a = Ally(ctx, SlotPosition.Front);
                var t = ctx.Enemies[0];
                Hit(ctx, a, t, 999, attack: true);
                Assert.IsFalse(t.Statuses.Has(StatusType.Vulnerable));
            }
        }

        // ---------- REL_UNC_001 부서진 크리스탈 (D-76) ----------

        [Test]
        public void Unc001_SacrificeDraw1_FirstTwoPerTurn()
        {
            var deck = Enumerable.Repeat("NEC_SKL_003", 12).ToArray();
            var ctx = Battle(new[] { "REL_UNC_001" }, deck);
            int hand = ctx.Player.Deck.Hand.Count;
            Assert.AreEqual(5, hand);
            for (int i = 0; i < 3; i++)
            {
                SacrificeTestSupport.SacrificeByEffect(ctx, Ally(ctx, SlotPosition.Back));
            }
            Assert.AreEqual(5 + 2, ctx.Player.Deck.Hand.Count, "희생 3번 → Draw 2 (턴당 2회)");
        }

        // ---------- REL_UNC_002 재앙의 인장 (D-76) ----------

        [Test]
        public void Unc002_AtkPlusBurningEnemies_Max3_ReadEachTime()
        {
            var ctx = Battle(new[] { "REL_UNC_002" });
            var a = Ally(ctx, SlotPosition.Front, atk: 3);
            Assert.AreEqual(3, ctx.EffectiveAttack(a));
            ctx.Enemies[0].Statuses.Apply(StatusType.Burn, 1, ctx);
            Assert.AreEqual(4, ctx.EffectiveAttack(a), "Burn 적 1");
            ctx.Enemies[1].Statuses.Apply(StatusType.Burn, 2, ctx);
            Assert.AreEqual(5, ctx.EffectiveAttack(a), "Burn 적 2");
            for (int i = 0; i < 3; i++)
            {
                var extra = new RuntimeEnemy("EX" + i, "ENE_1F_GHO_001", 10, 1, 0, false);
                ctx.Field.PlaceEnemy(extra, null, ctx);
                extra.Statuses.Apply(StatusType.Burn, 1, ctx);
            }
            Assert.AreEqual(6, ctx.EffectiveAttack(a), "5명이어도 최대 +3");

            var plain = Battle(new string[0]);
            var b = Ally(plain, SlotPosition.Front, atk: 3);
            plain.Enemies[0].Statuses.Apply(StatusType.Burn, 1, plain);
            Assert.AreEqual(3, plain.EffectiveAttack(b), "유물이 없으면 그대로");
        }

        [Test]
        public void Unc002_CommandAttackUsesEffectiveAttack()
        {
            var ctx = Battle(new[] { "REL_UNC_002" });
            var a = Ally(ctx, SlotPosition.Front, atk: 3);
            // IMP-016B / RD06-M01·M02: 예고 뒤 소환한 아군은 도발일 때만 예고 대상을 바꾼다 (이전에는 매번 앞줄 아군을 쳤다).
            a.Statuses.Apply(StatusType.Taunt, 1, ctx);
            var front = ctx.Enemies[0];
            front.Statuses.Apply(StatusType.Burn, 1, ctx);
            int hp = front.CurrentHP;
            Assert.IsTrue(ctx.TryAttack(a, front).Accepted);
            ctx.EndPlayerTurn();
            // IMP-013 / RD05-C02: 아군 공격(ATK 3+1 − DEF 1 = 3) + 적 공격 시 아군 반격(3) + 턴 종료 Burn 1 틱 → 7
            Assert.AreEqual(hp - 3 - 3 - 1, front.CurrentHP);
        }

        // ---------- REL_UNC_003 맹수의 발톱 (D-76) ----------

        [Test]
        public void Unc003_AttackKillAtkPlus1_Max5_CardKillNot()
        {
            var ctx = Battle(new[] { "REL_UNC_003" });
            var a = Ally(ctx, SlotPosition.Front, atk: 3);
            for (int i = 0; i < 7; i++)
            {
                var e = new RuntimeEnemy("K" + i, "ENE_1F_GHO_001", 1, 1, 0, false);
                Assert.IsTrue(ctx.Field.PlaceEnemy(e, SlotPosition.Front, ctx) || ctx.Field.PlaceEnemy(e, null, ctx));
                Hit(ctx, a, e, 5, attack: true);
                Assert.IsTrue(e.IsDead);
            }
            Assert.AreEqual(3 + 5, a.Attack.FinalValue, "처치 7번 → 최대 +5");

            var b = Ally(ctx, SlotPosition.Middle, atk: 3);
            var c = new RuntimeEnemy("C", "ENE_1F_GHO_001", 1, 1, 0, false);
            Assert.IsTrue(ctx.Field.PlaceEnemy(c, SlotPosition.Front, ctx) || ctx.Field.PlaceEnemy(c, null, ctx));
            Hit(ctx, ctx.Player, c, 5); // 카드 피해
            Assert.AreEqual(3, b.Attack.FinalValue, "카드 피해 처치는 아니다");
        }

        // ---------- RELIC-02 (32 1단계 Must Pass, D-76) ----------

        [Test]
        public void RELIC_02_BloodChalice_ThreeSacrifices_NoSacrificeCrystal()
        {
            var ctx = Battle(new[] { "REL_BLOOD_CHALICE" });
            ctx.Player.CurrentCrystal = 0;
            for (int i = 0; i < 3; i++)
            {
                SacrificeTestSupport.SacrificeByEffect(ctx, Ally(ctx, SlotPosition.Back));
            }
            // IMP-024A: 기존 "Lv1 1씩, 첫 희생만 잔 +1 (0 → 4)"는 RD08-D06으로 교체. 공통·유물 희생 Crystal 0 (RD-17).
            Assert.AreEqual(0, ctx.Player.CurrentCrystal);
        }

        [Test]
        public void RELIC_02_Com001_Spend3ToZero_Plus1_NoSecondTrigger()
        {
            var ctx = Battle(new[] { "REL_COM_001" });
            Assert.AreEqual(3, ctx.Player.CurrentCrystal);
            ctx.Player.TrySpendCrystal(3);
            Assert.AreEqual(1, ctx.Player.CurrentCrystal, "3을 써 0이 된 순간 +1");
            ctx.Player.CurrentCrystal = 3;
            ctx.Player.TrySpendCrystal(3);
            Assert.AreEqual(0, ctx.Player.CurrentCrystal, "같은 턴에 다시 0이 되어도 추가 없음");
        }

        [Test]
        public void RELIC_02_Com002_FourHits_Poison4()
        {
            var ctx = Battle(new[] { "REL_COM_002" });
            var allies = new[] { Ally(ctx, SlotPosition.Front), Ally(ctx, SlotPosition.Middle), Ally(ctx, SlotPosition.Back) };
            var enemy = ctx.Enemies[0];
            Hit(ctx, enemy, allies[0], 4);
            Assert.AreEqual(1, enemy.Statuses.Stacks(StatusType.Poison), "피해 1건마다 Poison 1");
            // FIX-013-01: 공식 직접 피격 계약상 EnemyAttackHit는 IsDirectAttack=true에서만 발행(REL_COM_002 광역 이관은 IMP-077).
            foreach (var t in allies.Skip(1).Cast<RuntimeUnit>().Concat(new[] { ctx.Player }))
                ctx.Queue.EnqueueMain(new DamageAction { Source = enemy, Target = t, BaseDamage = 4, IsDirectAttack = true });
            ctx.Queue.Process();
            Assert.AreEqual(4, enemy.Statuses.Stacks(StatusType.Poison), "직접 피격 4건 → 4");
        }

        [Test]
        public void RELIC_02_Com003_TenThousandAttacks_VulnerableWithin1_5Points()
        {
            int vul = 0;
            const int n = 10000;
            for (int seed = 1; seed <= n; seed++)
            {
                var run = RunFlow.NewRun("RUN-G", seed, "NEC", 80, new[] { "NEC_SKL_003" }, new[] { "REL_COM_003" });
                var ctx = RunBattle.Start(run, Data);
                ctx.StartPlayerTurn();
                Ally(ctx, SlotPosition.Front, atk: 2);
                var target = ctx.Enemies[0];
                Hit(ctx, ctx.Allies[0], target, 2, attack: true);
                if (target.Statuses.Has(StatusType.Vulnerable)) vul++;
            }
            // 10% ± 1.5%p → 850~1150
            Assert.AreEqual(0.10, vul / (double)n, 0.015);
        }

        [Test]
        public void RELIC_02_Com003_KilledTargetGetsNoVulnerable()
        {
            for (int seed = 1; seed <= 200; seed++)
            {
                var run = RunFlow.NewRun("RUN-G", seed, "NEC", 80, new[] { "NEC_SKL_003" }, new[] { "REL_COM_003" });
                var ctx = RunBattle.Start(run, Data);
                ctx.StartPlayerTurn();
                var a = Ally(ctx, SlotPosition.Front);
                var t = ctx.Enemies[0];
                Hit(ctx, a, t, 999, attack: true);
                Assert.IsFalse(t.Statuses.Has(StatusType.Vulnerable));
            }
        }

        [Test]
        public void RELIC_02_Unc001_ThreeSacrifices_Draw2()
        {
            var deck = Enumerable.Repeat("NEC_SKL_003", 12).ToArray();
            var ctx = Battle(new[] { "REL_UNC_001" }, deck);
            Assert.AreEqual(5, ctx.Player.Deck.Hand.Count);
            for (int i = 0; i < 3; i++)
            {
                SacrificeTestSupport.SacrificeByEffect(ctx, Ally(ctx, SlotPosition.Back));
            }
            Assert.AreEqual(7, ctx.Player.Deck.Hand.Count, "희생 3회 → 드로우 2");
        }

        [Test]
        public void RELIC_02_Unc002_BurnCount_Bonus0_2_Cap3()
        {
            var ctx = Battle(new[] { "REL_UNC_002" });
            var a = Ally(ctx, SlotPosition.Front, atk: 3);
            Assert.AreEqual(3, ctx.EffectiveAttack(a), "Burn 0 → 보너스 0");
            ctx.Enemies[0].Statuses.Apply(StatusType.Burn, 1, ctx);
            ctx.Enemies[1].Statuses.Apply(StatusType.Burn, 1, ctx);
            Assert.AreEqual(5, ctx.EffectiveAttack(a), "Burn 2 → +2");
            for (int i = 0; i < 2; i++)
            {
                var extra = new RuntimeEnemy("EX" + i, "ENE_1F_GHO_001", 10, 1, 0, false);
                ctx.Field.PlaceEnemy(extra, null, ctx);
                extra.Statuses.Apply(StatusType.Burn, 1, ctx);
            }
            Assert.AreEqual(6, ctx.EffectiveAttack(a), "Burn 4 → 상한 +3");
        }

        [Test]
        public void RELIC_02_Unc003_KillBonusStopsAt5()
        {
            var ctx = Battle(new[] { "REL_UNC_003" });
            var a = Ally(ctx, SlotPosition.Front, atk: 3);
            for (int i = 0; i < 6; i++)
            {
                var e = new RuntimeEnemy("K" + i, "ENE_1F_GHO_001", 1, 1, 0, false);
                Assert.IsTrue(ctx.Field.PlaceEnemy(e, SlotPosition.Front, ctx) || ctx.Field.PlaceEnemy(e, null, ctx));
                Hit(ctx, a, e, 5, attack: true);
            }
            Assert.AreEqual(8, a.Attack.FinalValue, "처치 6회여도 몬스터당 +5에서 멈춤");
        }

        [Test]
        public void RELIC_02_Boss1F_WithChalice_NoSacrificeCrystal()
        {
            var alone = Battle(new[] { "REL_BOSS_1F" });
            alone.Player.CurrentCrystal = 0;
            // IMP-024A: 기존 기대 2·3 / 3·4 (Lv1 + 첫 희생 보너스)는 RD08-D06으로 모두 0. 유물 재설계는 RD-17.
            SacrificeTestSupport.SacrificeByEffect(alone, Ally(alone, SlotPosition.Back));
            Assert.AreEqual(0, alone.Player.CurrentCrystal);
            SacrificeTestSupport.SacrificeByEffect(alone, Ally(alone, SlotPosition.Back));
            Assert.AreEqual(0, alone.Player.CurrentCrystal);

            var both = Battle(new[] { "REL_BLOOD_CHALICE", "REL_BOSS_1F" });
            both.Player.CurrentCrystal = 0;
            SacrificeTestSupport.SacrificeByEffect(both, Ally(both, SlotPosition.Front));
            Assert.AreEqual(0, both.Player.CurrentCrystal);
            SacrificeTestSupport.SacrificeByEffect(both, Ally(both, SlotPosition.Middle));
            Assert.AreEqual(0, both.Player.CurrentCrystal);
        }

        // ---------- 타락한 성배: 자기 화상은 매 턴 2, 다른 화상은 유지 ----------

        private static BattleContext CorruptChaliceFight(bool withRelic)
        {
            var ctx = new BattleContext(4)
            {
                Player = new RuntimePlayer("P", 80, new RuntimeDeck(new RuntimeCard[0], new BattleRandom(4)))
            };
            ctx.Player.CurrentHP = 80;
            if (withRelic) ctx.Relics.Add("REL_CORRUPT_CHALICE");
            RelicEffects.Attach(ctx);
            Assert.IsTrue(ctx.Field.PlaceEnemy(new RuntimeEnemy("E", "ENE_1F_GHO_001", 500, 0, 0, false), SlotPosition.Front, ctx));
            return ctx;
        }

        private static int CloseTurn(BattleContext ctx)
        {
            int before = ctx.Player.CurrentHP;
            ctx.EndPlayerTurn();
            return before - System.Math.Max(0, ctx.Player.CurrentHP);
        }

        [Test]
        public void CorruptChalice_Alone_Deals2PerTurn_AndFourTurnsTotal8()
        {
            var ctx = CorruptChaliceFight(true);
            ctx.StartPlayerTurn();
            int sum = 0;
            for (int turn = 1; turn <= 10; turn++)
            {
                Assert.AreEqual(2, ctx.Player.Statuses.Stacks(StatusType.Burn), "턴 " + turn + " 시작 스택");
                Assert.AreEqual(4, ctx.Player.CurrentCrystal, "턴 " + turn + " Crystal 3+1");
                int loss = CloseTurn(ctx);
                Assert.AreEqual(2, loss, "턴 " + turn + " 틱");
                Assert.AreEqual(1, ctx.Player.Statuses.Stacks(StatusType.Burn), "턴 " + turn + " 종료 후 -1");
                sum += loss;
                if (turn == 4) Assert.AreEqual(8, sum, "4턴 합은 8. 누적이면 2+3+4+5=14");
                if (turn < 10) ctx.StartPlayerTurn();
            }
            Assert.AreEqual(20, sum, "10턴 합 20");
            Assert.AreEqual(60, ctx.Player.CurrentHP);
            Assert.AreEqual(20, ctx.MetaChaliceTickDamage, "잃은 HP 20이 모두 성배 틱이다");
        }

        [Test]
        public void CorruptChalice_KeepsOtherBurn_WhileItsOwnStacksRefresh()
        {
            var ctx = CorruptChaliceFight(true);
            ctx.StartPlayerTurn();
            ctx.Player.Statuses.Apply(StatusType.Burn, 3, ctx);
            Assert.AreEqual(5, ctx.Player.Statuses.Stacks(StatusType.Burn));
            Assert.AreEqual(5, CloseTurn(ctx), "유물 2 + 다른 화상 3");
            Assert.AreEqual(4, ctx.Player.Statuses.Stacks(StatusType.Burn));

            ctx.StartPlayerTurn();
            Assert.AreEqual(4, ctx.Player.Statuses.Stacks(StatusType.Burn), "다른 화상 2 + 유물 2");
            Assert.AreEqual(4, CloseTurn(ctx));
            ctx.StartPlayerTurn();
            Assert.AreEqual(3, ctx.Player.Statuses.Stacks(StatusType.Burn), "다른 화상 1 + 유물 2");
            Assert.AreEqual(3, CloseTurn(ctx));
            ctx.StartPlayerTurn();
            Assert.AreEqual(2, ctx.Player.Statuses.Stacks(StatusType.Burn), "다른 화상은 사라지고 유물 2만");
            Assert.AreEqual(2, CloseTurn(ctx));
        }

        [Test]
        public void CorruptChalice_CurseBrandBurn_DecaysOnItsOwn()
        {
            var loaded = StageOneBattleSim.Loaded();
            var ctx = CorruptChaliceFight(true);
            ctx.Cards = loaded.Cards;
            ctx.StartPlayerTurn();
            var curse = loaded.Cards.Get("CUR_002").CreateCard(9);
            CurseEffects.OnDrawn(ctx, curse);
            ctx.Queue.Process();
            Assert.AreEqual(4, ctx.Player.Statuses.Stacks(StatusType.Burn), "유물 2 + 저주 2");
            Assert.AreEqual(4, CloseTurn(ctx));
            ctx.StartPlayerTurn();
            Assert.AreEqual(3, ctx.Player.Statuses.Stacks(StatusType.Burn), "저주 잔여 1 + 유물 2");
            Assert.AreEqual(3, CloseTurn(ctx));
        }

        [Test]
        public void CorruptChalice_RemoveClearsItsMark_SoLaterBurnIsNotStripped()
        {
            var ctx = CorruptChaliceFight(true);
            ctx.StartPlayerTurn();
            ctx.Player.Statuses.Remove(StatusType.Burn);
            Assert.AreEqual(0, CloseTurn(ctx));
            ctx.Player.Statuses.Apply(StatusType.Burn, 4, ctx);
            ctx.StartPlayerTurn();
            Assert.AreEqual(6, ctx.Player.Statuses.Stacks(StatusType.Burn), "남은 다른 화상 4 + 유물 2");
            Assert.AreEqual(6, CloseTurn(ctx));
        }

        [Test]
        public void CorruptChalice_DoesNotChangeEnemyBurnOrAPlayerWithoutTheRelic()
        {
            int EnemyAfter(bool relic)
            {
                var ctx = CorruptChaliceFight(relic);
                ctx.StartPlayerTurn();
                ctx.Enemies[0].Statuses.Apply(StatusType.Burn, 4, ctx);
                ctx.EndPlayerTurn();
                return ctx.Enemies[0].Statuses.Stacks(StatusType.Burn);
            }
            Assert.AreEqual(3, EnemyAfter(false), "적 화상 4는 턴 종료에 3");
            Assert.AreEqual(3, EnemyAfter(true));

            var plain = CorruptChaliceFight(false);
            plain.StartPlayerTurn();
            Assert.AreEqual(3, plain.Player.CurrentCrystal);
            plain.Player.Statuses.Apply(StatusType.Burn, 3, plain);
            Assert.AreEqual(3, CloseTurn(plain));
            Assert.AreEqual(2, plain.Player.Statuses.Stacks(StatusType.Burn));
            plain.StartPlayerTurn();
            Assert.AreEqual(2, CloseTurn(plain), "유물 없는 화상은 2, 1로 줄어든다");
            Assert.AreEqual(1, plain.Player.Statuses.Stacks(StatusType.Burn));
        }

        [Test]
        public void CorruptChalice_BattleEndClearsBurn_AndSaveOmitsTheBattleMark()
        {
            var ctx = CorruptChaliceFight(true);
            ctx.StartPlayerTurn();
            Assert.AreEqual(2, ctx.Player.Statuses.Stacks(StatusType.Burn));
            ctx.EndBattleCleanup();
            Assert.AreEqual(0, ctx.Player.Statuses.Stacks(StatusType.Burn));
            // 전투 정리 후에도 진행 중 단계면 StartPlayerTurn 거부 (FIX-011-01) → 경계 맞춘 뒤 재적용 확인
            ctx.State = BattleState.TurnEnd;
            ctx.StartPlayerTurn();
            Assert.AreEqual(2, CloseTurn(ctx));

            var meta = MetaSaveDTO.New();
            meta.UnlockedClasses.Add("ELE");
            var run = ClassSelectionFlow.TryStartNewRun("CHALICE-SAVE", 3, "ELE", RunStartProfile.FromMeta(meta)).Run;
            var save = RunSave.Capture(run, RunSavePhase.Map);
            string json = SaveJson.Write(save);
            Assert.That(json, Does.Not.Contain("CorruptChaliceBurn"));
            var restored = RunSave.Restore(SaveJson.Read(json));
            Assert.AreEqual("REL_CORRUPT_CHALICE", restored.Relics[0]);
            Assert.AreEqual(80, restored.CurrentHp);
        }

        // ---------- 등록 ----------

        [Test]
        public void Registry_AllStage1HandlersPresent()
        {
            var raw = StageOneBattleSim.Data();
            CollectionAssert.IsEmpty(HandlerRegistry.Missing(HandlerKind.Relic, Stage1Scope.Relics, raw));
            var check = HandlerRegistry.CheckStage1(raw);
            CollectionAssert.IsEmpty(check.MissingCards);
            CollectionAssert.IsEmpty(check.MissingPending, "1단계 필수 핸들러 전부 (`38` §5)");
        }
    }
}
