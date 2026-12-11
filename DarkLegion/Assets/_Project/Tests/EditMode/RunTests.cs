using System.Linq;
using DarkLegion.Core;
using DarkLegion.Sim;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// 런 골격 (#44, #76 2-1): 9노드 템플릿(`03` §2, D-11·D-34), 진행·충전(D-03), 전투 생성·결과 반영(`14` §2·§3, D-61·D-72·D-73),
    /// 1단계 승리(D-66)·패배·포기, Mimic 폴백(PROG-04), 1단계 완주(PROG-01). 기대값은 손으로 적는다.
    /// </summary>
    [Category("Stage1")]
    public class RunTests
    {
        private static GameDataLoadResult Loaded => StageOneBattleSim.Loaded();

        private static RunState NewNecRun(long seed = 1) =>
            RunFlow.NewRun("RUN-TEST", seed, "NEC", 80, StageOneBattleSim.NecStartDeck, new[] { "REL_BLOOD_CHALICE" });

        // ---------- 템플릿 ----------

        [TestCase(1, 1, NodeKind.Battle)]
        [TestCase(1, 2, NodeKind.Battle)]
        [TestCase(1, 3, NodeKind.Event)]
        [TestCase(1, 4, NodeKind.Battle)]
        [TestCase(1, 5, NodeKind.Elite)]
        [TestCase(1, 6, NodeKind.Event)]
        [TestCase(1, 7, NodeKind.Battle)]
        [TestCase(1, 8, NodeKind.Rest)]
        [TestCase(1, 9, NodeKind.Boss)]
        [TestCase(2, 6, NodeKind.Event)]
        public void Map_Stage1Template(int floor, int node, NodeKind kind)
        {
            Assert.AreEqual(kind, RunMap.KindOf(floor, node, stage1Build: true));
        }

        [Test]
        public void Map_Stage2_Floor2Node6IsShop_D34()
        {
            Assert.AreEqual(NodeKind.Shop, RunMap.KindOf(2, 6, stage1Build: false));
            Assert.AreEqual(NodeKind.Event, RunMap.KindOf(1, 6, stage1Build: false), "1층 노드 6은 항상 이벤트");
        }

        [Test]
        public void PROG_04_MimicInputFallsBackToTreasure_NoMimicGenerated()
        {
            Assert.AreEqual(NodeKind.Treasure, RunMap.Parse("Mimic"));
            Assert.AreEqual(NodeKind.Treasure, RunMap.Parse("Treasure"));
            Assert.AreEqual(NodeKind.Elite, RunMap.Parse("Elite"));
            for (int f = 1; f <= 5; f++)
                for (int n = 1; n <= 9; n++)
                    Assert.AreNotEqual(NodeKind.Treasure, RunMap.KindOf(f, n, stage1Build: false), "MVP 템플릿은 Treasure·Mimic을 만들지 않는다");
        }

        // ---------- 새 런·진행 ----------

        private static BattleContext LaterBattle(int floor, int node, long seed = 1)
        {
            var run = RunFlow.NewRun("RUN-LATE", seed, "NEC", 80, StageOneBattleSim.NecStartDeck,
                new[] { "REL_BLOOD_CHALICE" }, mode: RunMode.FiveFloors);
            run.Floor = floor;
            run.StageIndex = node - 1;
            return RunBattle.Start(run, Loaded);
        }

        [TestCase(3, "ENE_3F_FLS_002", "ENE_3F_FLS_003", "ENE_3F_FLS_001", "ENE_3F_ELT_001", "ENE_3F_ELT_002")]
        [TestCase(4, "ENE_4F_JUD_002", "ENE_4F_JUD_003", "ENE_4F_JUD_001", "ENE_4F_ELT_001", "ENE_4F_ELT_001")]
        [TestCase(5, "ENE_5F_ABY_003", "ENE_5F_ABY_002", "ENE_5F_ABY_001", "ENE_5F_ELT_001", "ENE_5F_ELT_002")]
        public void LaterEncounters_UseDesignWavesAndEliteVariants(int floor, string first, string second, string waveTwo,
            string eliteA, string eliteB)
        {
            var battle = Enumerable.Range(1, 40).Select(seed => LaterBattle(floor, 2, seed))
                .First(ctx => ctx.PendingWaveCount == 1);
            CollectionAssert.AreEqual(new[] { first, second }, battle.Enemies.Select(e => e.DataId));
            foreach (var enemy in battle.Enemies.ToArray())
                battle.Queue.EnqueueMain(new DamageAction { Source = battle.Player, Target = enemy, BaseDamage = enemy.CurrentHP, IsStatusTick = true });
            battle.Queue.Process();
            Assert.AreEqual(BattleOutcome.None, battle.EndTurn());
            Assert.AreEqual(0, battle.PendingWaveCount);
            Assert.AreEqual(waveTwo, battle.Enemies.Single().DataId);

            var elites = Enumerable.Range(1, 40).Select(seed => LaterBattle(floor, 5, seed).Enemies[0].DataId).Distinct();
            CollectionAssert.AreEquivalent(new[] { eliteA, eliteB }.Distinct(), elites);
        }

        [Test]
        public void FloorFiveRegularEnemy_WeakAndBurnUseSeparateAmounts()
        {
            var ctx = LaterBattle(5, 1);
            ctx.StartPlayerTurn();
            var caster = ctx.Enemies.Single(e => e.DataId == "ENE_5F_ABY_001");
            Assert.AreEqual(IntentKind.Debuff, ctx.IntentOf(caster));
            EnemyAi.Execute(ctx, caster, ctx.Intents[caster].Single());
            ctx.Queue.Process();
            Assert.AreEqual(1, ctx.Player.Statuses.Stacks(StatusType.Weak));
            Assert.AreEqual(1, ctx.Player.Statuses.Stacks(StatusType.Burn));
        }

        [Test]
        public void FloorFiveRegularEnemy_DoubleRetainsTwoOrderedHits()
        {
            var ctx = LaterBattle(5, 1);
            var attacker = ctx.Enemies.Single(e => e.DataId == "ENE_5F_ABY_002");
            attacker.CurrentHP = 1;
            ctx.StartPlayerTurn();
            var hits = ctx.Intents[attacker];
            CollectionAssert.AreEqual(new[] { "DOUBLE", "DOUBLE" }, hits.Select(h => h.ActionId));
        }

        [Test]
        public void FloorFiveRegularEnemy_DrainAppliesAtNextPlayerTurn()
        {
            var ctx = LaterBattle(5, 2);
            ctx.StartPlayerTurn();
            var caster = ctx.Enemies.Single(e => e.DataId == "ENE_5F_ABY_003");
            EnemyAi.Execute(ctx, caster, ctx.Intents[caster].Single());
            ctx.Queue.Process();
            // FIX-011-01: 중복 StartPlayerTurn 금지 → 공식 라운드 경계로 다음 턴 진입
            // 이미 수동 실행한 행동이 다시 실행되지 않게 행동자를 Stun으로 막는다 (예고는 외부에서 지울 수 없다).
            caster.Statuses.Apply(StatusType.Stun, 1, ctx);
            ctx.EndPlayerTurn();
            ctx.StartPlayerTurn();
            Assert.AreEqual(2, ctx.Player.CurrentCrystal);
            caster.Statuses.Apply(StatusType.Stun, 1, ctx);
            ctx.EndPlayerTurn();
            ctx.StartPlayerTurn();
            Assert.AreEqual(3, ctx.Player.CurrentCrystal);
        }

        [Test]
        public void FloorFourFortify_ExpiresAtSecondFollowingEnemyTurn()
        {
            var ctx = LaterBattle(4, 1);
            ctx.StartPlayerTurn();
            var enemy = ctx.Enemies[0];
            int baseDefense = enemy.EffectiveDefense;
            var action = Loaded.EnemyKits.Get(enemy.DataId).Single(d => d.ActionId == "FORTIFY");
            EnemyAi.Execute(ctx, enemy, action);
            ctx.Queue.Process();
            Assert.AreEqual(baseDefense + 1, enemy.EffectiveDefense);
            // 재강화 없이 BeginEnemyTurn만 두 번 지나게 행동자를 Stun으로 막는다.
            enemy.Statuses.Apply(StatusType.Stun, 1, ctx);
            ctx.EndPlayerTurn();
            Assert.AreEqual(baseDefense + 1, enemy.EffectiveDefense);
            ctx.StartPlayerTurn();
            enemy.Statuses.Apply(StatusType.Stun, 1, ctx);
            ctx.EndPlayerTurn();
            Assert.AreEqual(baseDefense, enemy.EffectiveDefense);
        }

        [Test]
        public void FloorThreeElite_FeastsOnlyOnItsOwnKill()
        {
            var ctx = Enumerable.Range(1, 40).Select(seed => LaterBattle(3, 5, seed))
                .First(c => c.Enemies[0].DataId == "ENE_3F_ELT_001");
            var elite = ctx.Enemies[0];
            elite.CurrentHP = 10;
            var victim = new RuntimeMonster("ALLY", "ALLY", 4, 1, 0, null);
            ctx.Field.TrySummonAlly(victim, SlotPosition.Front, ctx);
            ctx.Queue.EnqueueMain(new DamageAction { Source = elite, Target = victim, BaseDamage = 10 });
            ctx.Queue.Process();
            Assert.IsTrue(victim.IsDead);
            Assert.AreEqual(18, elite.CurrentHP);
        }

        [Test]
        public void FloorThreeElite_ReflectsFixedDamageUntilOwnTurn()
        {
            var ctx = Enumerable.Range(1, 40).Select(seed => LaterBattle(3, 5, seed))
                .First(c => c.Enemies[0].DataId == "ENE_3F_ELT_002");
            ctx.StartPlayerTurn();
            var elite = ctx.Enemies[0];
            var action = Loaded.EnemyKits.Get(elite.DataId).Single(d => d.ActionId == "COUNTER");
            var attacker = new RuntimeMonster("ALLY", "ALLY", 20, 1, 9, null);
            ctx.Field.TrySummonAlly(attacker, SlotPosition.Front, ctx);
            ctx.Queue.Process();
            attacker.SpawnRound = 0; // 반사 검증용 — 소환 턴 자격과 분리
            EnemyAi.Execute(ctx, elite, action);
            ctx.Queue.Process();
            // FIX-013-02: 적 CounterDamage 반사는 공식 직접 공격(IsDirectAttack=true)에서만 발동.
            // B2 반격 = max(1, elite.ATK - DEF 9) + 반사 3 고정.
            int expectedCounter = DamageCalculator.CounterDamage(new DamageRequest
            {
                BaseDamage = elite.Attack.FinalValue, TargetDef = attacker.EffectiveDefense
            });
            ctx.Queue.EnqueueMain(new DamageAction { Source = attacker, Target = elite, BaseDamage = 1, IsAttack = true, IsDirectAttack = true });
            ctx.Queue.Process();
            Assert.AreEqual(20 - expectedCounter - 3, attacker.CurrentHP, "B2 반격 + 반사 3 고정");
            attacker.Command = UnitCommand.Defend;
            ctx.EndPlayerTurn();
            int hpBeforeSecond = attacker.CurrentHP;
            ctx.Queue.EnqueueMain(new DamageAction { Source = attacker, Target = elite, BaseDamage = 1, IsAttack = true, IsDirectAttack = true });
            ctx.Queue.Process();
            Assert.AreEqual(hpBeforeSecond - expectedCounter, attacker.CurrentHP, "적 턴 시작에 반사 만료 → B2 반격만 적용");
        }

        [Test]
        public void FloorFiveBoss_SummonsUnscaledVoidDemonOnEachPhaseTwoT0()
        {
            var ctx = LaterBattle(5, 9);
            var boss = ctx.Enemies.Single();
            boss.CurrentHP = 50;
            ctx.StartPlayerTurn();
            Assert.AreEqual(IntentKind.Summon, ctx.IntentOf(boss));
            ctx.EndPlayerTurn();

            var summon = ctx.Enemies.Single(e => e.SummonedBy == boss);
            Assert.AreEqual(("ENE_5F_ABY_002", 26, 10, 1),
                (summon.DataId, summon.CurrentHP, summon.Attack.FinalValue, summon.Defense.FinalValue));
            for (int i = 0; i < 3; i++)
            {
                ctx.StartPlayerTurn();
                ctx.EndPlayerTurn();
            }
            Assert.AreEqual(2, ctx.Enemies.Count(e => e.SummonedBy == boss));
        }

        [Test]
        public void FloorFourBoss_RemovesAllShieldFromPlayerSide()
        {
            var ctx = LaterBattle(4, 9);
            var boss = ctx.Enemies.Single();
            var ally = new RuntimeMonster("ALLY", "ALLY", 20, 1, 0, null);
            ctx.Field.TrySummonAlly(ally, SlotPosition.Front, ctx);
            ctx.Player.Statuses.Apply(StatusType.Shield, 5, ctx);
            ally.Statuses.Apply(StatusType.Shield, 4, ctx);
            var action = Loaded.BossPatterns.Get(boss.DataId).Single(d => d.Action == "RemoveShield");
            EnemyAi.Execute(ctx, boss, action.ToActions(boss.DataId).Single());
            ctx.Queue.Process();
            Assert.AreEqual((0, 0), (ctx.Player.Shield, ally.Shield));
        }

        [TestCase(3, "ENE_3F_BOS_001", 73, 11)]
        [TestCase(4, "ENE_4F_BOS_001", 87, 14)]
        [TestCase(5, "ENE_5F_BOS_001", 101, 16)]
        public void LaterBoss_UsesUnscaledEncounterAndCanBeDefeated(int floor, string id, int hp, int atk)
        {
            var ctx = LaterBattle(floor, 9);
            var boss = ctx.Enemies.Single();
            Assert.AreEqual((id, hp, atk, true), (boss.DataId, boss.CurrentHP, boss.Attack.FinalValue, boss.IsBoss));
            ctx.StartPlayerTurn();
            Assert.IsNotEmpty(ctx.Intents[boss]);
            ctx.Queue.EnqueueMain(new DamageAction { Source = ctx.Player, Target = boss, BaseDamage = hp, IsStatusTick = true });
            ctx.Queue.Process();
            Assert.AreEqual(BattleOutcome.Victory, ctx.EvaluateOutcome());
        }

        [Test]
        public void FloorThreeBoss_FinalPhaseAttacksTwiceThenHealsSix()
        {
            var ctx = LaterBattle(3, 9);
            var boss = ctx.Enemies.Single();
            boss.CurrentHP = 10;
            ctx.StartPlayerTurn();

            Assert.AreEqual(BattleOutcome.None, ctx.EndPlayerTurn());
            Assert.AreEqual(58, ctx.Player.CurrentHP);
            Assert.AreEqual(16, boss.CurrentHP);
            Assert.AreEqual(3, ctx.BossPhaseOf(boss));
        }

        [TestCase(24, true)]
        [TestCase(25, false)]
        public void FloorFourBoss_ExecuteOnlyAtOrBelowThreshold(int hp, bool defeated)
        {
            var ctx = LaterBattle(4, 9);
            ctx.Relics.Add("REL_BOSS_4F");
            var boss = ctx.Enemies.Single();
            var execute = Loaded.BossPatterns.Get(boss.DataId).Single(step => step.Action == "Execute");
            ctx.Player.CurrentHP = hp;
            EnemyAi.Execute(ctx, boss, execute.ToActions(boss.DataId).Single());
            ctx.Queue.Process();
            Assert.AreEqual(defeated, ctx.Player.IsDead);
            Assert.AreEqual(defeated ? 0 : hp, ctx.Player.CurrentHP);
        }

        [Test]
        public void FiveFloorRun_ContinuesAfterFloorTwoAndWinsAfterFloorFive()
        {
            var run = RunFlow.NewRun("RUN-5", 1, "NEC", 80, StageOneBattleSim.NecStartDeck,
                new[] { "REL_BLOOD_CHALICE" }, mode: RunMode.FiveFloors);

            for (int i = 0; i < 18; i++) RunFlow.CompleteNode(run);
            Assert.AreEqual(("F3-N1", RunOutcome.InProgress), (run.CurrentNodeId, run.Outcome));

            for (int i = 0; i < 26; i++) RunFlow.CompleteNode(run);
            Assert.AreEqual(("F5-N9", RunOutcome.InProgress), (run.CurrentNodeId, run.Outcome));
            RunFlow.CompleteNode(run);
            Assert.AreEqual(("F5-N9", RunOutcome.Victory, 45), (run.CurrentNodeId, run.Outcome, run.VisitedNodeIds.Count));
        }

        [Test]
        public void NewRun_StartState()
        {
            var run = NewNecRun();
            Assert.AreEqual((1, 0, "F1-N1"), (run.Floor, run.StageIndex, run.CurrentNodeId));
            Assert.AreEqual((80, 80, 0, 0), (run.CurrentHp, run.MaxHp, run.Gold, run.FusionCharge));
            CollectionAssert.AreEqual(Enumerable.Range(1, 10).ToArray(), run.Deck.Select(c => c.InstanceId).ToArray(), "개체 ID 1~10");
            Assert.AreEqual(11, run.NextCardInstanceId);
            CollectionAssert.AreEqual(StageOneBattleSim.NecStartDeck, run.Deck.Select(c => c.CardId).ToArray());
            CollectionAssert.AreEqual(new[] { "REL_BLOOD_CHALICE" }, run.Relics);
            Assert.AreEqual(RunOutcome.InProgress, run.Outcome);
        }

        [Test]
        public void CompleteNode_Advances_ChargeOnNodes369_FloorTransition()
        {
            var run = NewNecRun();
            int[] chargeAfter = { 0, 0, 1, 1, 1, 2, 2, 2, 3 };
            for (int node = 1; node <= 9; node++)
            {
                Assert.AreEqual(RunState.NodeId(1, node), run.CurrentNodeId);
                RunFlow.CompleteNode(run);
                Assert.AreEqual(chargeAfter[node - 1], run.FusionCharge, $"F1-N{node} 완료 뒤 충전");
            }
            Assert.AreEqual((2, 0, "F2-N1"), (run.Floor, run.StageIndex, run.CurrentNodeId), "1층 보스 뒤 2층 노드 1");
            Assert.AreEqual(9, run.VisitedNodeIds.Count);
            Assert.AreEqual("F1-N9", run.VisitedNodeIds.Last());

            for (int node = 1; node <= 3; node++) RunFlow.CompleteNode(run);
            Assert.AreEqual(3, run.FusionCharge, "최대 3 (D-03)");
        }

        [Test]
        public void Stage1Victory_AfterFloor2Boss_D66()
        {
            var run = NewNecRun();
            for (int i = 0; i < 17; i++) RunFlow.CompleteNode(run);
            Assert.AreEqual("F2-N9", run.CurrentNodeId);
            Assert.AreEqual(RunOutcome.InProgress, run.Outcome);
            RunFlow.CompleteNode(run);
            Assert.AreEqual(RunOutcome.Victory, run.Outcome);
            Assert.AreEqual(18, run.VisitedNodeIds.Count);
            Assert.Throws<System.InvalidOperationException>(() => RunFlow.CompleteNode(run), "끝난 런은 진행하지 않는다");
        }

        [Test]
        public void Forfeit_EndsRun()
        {
            var run = NewNecRun();
            RunFlow.Forfeit(run);
            Assert.AreEqual(RunOutcome.Forfeit, run.Outcome);
        }

        // ---------- 전투 생성 (D-73) ----------

        [Test]
        public void Encounters_LoadedFromData()
        {
            var enc = Loaded.Encounters;
            CollectionAssert.AreEqual(new[] { "A", "B" }, enc.Variants(1, 5).Select(e => e.Variant).ToArray(), "1층 엘리트 A·B");
            var n7 = enc.Variants(1, 7).Single();
            Assert.AreEqual(2, n7.Waves.Count);
            Assert.AreEqual(("ENE_1F_GHO_001", 2), n7.Waves[2].Single());
            Assert.AreEqual(NodeKind.Boss, RunMap.Parse(enc.Variants(2, 9).Single().NodeType));
        }

        [Test]
        public void BattleNode_VariantThenWave2_FromNodeSeedStream_D73()
        {
            var run = NewNecRun(seed: 5);
            for (int i = 0; i < 4; i++) RunFlow.CompleteNode(run); // F1-N5 엘리트 (Wave 2 없음)
            int nodeSeed = Seeds.NodeSeed(5, 1, 4);
            bool expectB = new BattleRandom(nodeSeed).Chance(0.5); // 첫 값 = A/B

            var ctx = RunBattle.Start(run, Loaded);
            string expectedBoss = expectB ? "ENE_1F_ELT_002" : "ENE_1F_ELT_001";
            Assert.AreEqual(expectedBoss, ctx.Enemies[0].DataId);
            Assert.AreEqual(0, ctx.PendingWaveCount);

            for (int i = 0; i < 2; i++) RunFlow.CompleteNode(run); // F1-N7 일반 (Wave 2 있음, B 없음)
            nodeSeed = Seeds.NodeSeed(5, 1, 6);
            bool expectWave2 = new BattleRandom(nodeSeed).Chance(0.5); // A/B가 없으니 첫 값 = Wave 2
            ctx = RunBattle.Start(run, Loaded);
            Assert.AreEqual(expectWave2 ? 1 : 0, ctx.PendingWaveCount);
        }

        [Test]
        public void BattleStart_SameNodeSameBattle_AndRunStateCarriedIn()
        {
            var run = NewNecRun(seed: 9);
            run.CurrentHp = 50;
            run.FusionCharge = 2;
            var a = RunBattle.Start(run, Loaded);
            var b = RunBattle.Start(run, Loaded);
            a.StartPlayerTurn();
            b.StartPlayerTurn();
            CollectionAssert.AreEqual(a.Player.Deck.Hand.Select(c => c.InstanceId).ToArray(), b.Player.Deck.Hand.Select(c => c.InstanceId).ToArray(), "같은 노드 시드 → 같은 손패");
            Assert.AreEqual((50, 80), (a.Player.CurrentHP, a.Player.MaxHP.FinalValue));
            Assert.AreEqual(2, a.Player.FusionCharge);
            // IMP-024A: 피의 잔의 턴 첫 희생 Crystal(FirstSacrificeBonus)은 RD08-D06으로 제거. 유물이 전투에 실리는지만 본다 (RD-17).
            CollectionAssert.Contains(a.Relics, "REL_BLOOD_CHALICE");
            // F1-N1: 굶주린 구울 ×2, 스테이지 인덱스 0 → Enemies_Master 그대로 14/5/1
            Assert.AreEqual(2, a.Enemies.Count);
            Assert.AreEqual((14, 5, 1), (a.Enemies[0].MaxHP.FinalValue, a.Enemies[0].Attack.FinalValue, a.Enemies[0].Defense.FinalValue));
        }

        [Test]
        public void BattleStart_EnemiesScaledByStageIndex()
        {
            var run = NewNecRun();
            for (int i = 0; i < 6; i++) RunFlow.CompleteNode(run); // F1-N7, 스테이지 인덱스 6
            var ctx = RunBattle.Start(run, Loaded);
            // 구울 HP 12 × (1 + 0.023 × 6) = 13.656 → 14, ATK 6 × 1.168 = 7.008 → 7, DEF 0 (`16` §2, EnemyScaler)
            var ghoul = ctx.Enemies.First(e => e.DataId == "ENE_1F_GHO_002");
            Assert.AreEqual((14, 7, 0), (ghoul.MaxHP.FinalValue, ghoul.Attack.FinalValue, ghoul.Defense.FinalValue));
        }

        // ---------- 결과 반영 ----------

        [Test]
        public void Finish_Victory_HpCarried_FusionAppliedByInstanceId_NewIdNotReused()
        {
            var run = RunFlow.NewRun("RUN-F", 3, "NEC", 80, new[] { "NEC_MON_002", "NEC_MON_002", "NEC_MON_001", "NEC_MON_006", "NEC_SKL_003" }, new string[0]);
            run.Deck.RemoveAll(c => c.InstanceId == 5); // 개체 5를 런에서 뺐다 → 전투 덱 최댓값은 4지만 새 ID는 6이어야 한다
            run.FusionCharge = 1;
            var ctx = RunBattle.Start(run, Loaded);
            ctx.Fusion = StageOneFusion.Create();
            ctx.StartPlayerTurn();
            var ghouls = ctx.Player.Deck.Hand.Where(c => c.CardId == "NEC_MON_002").ToList();
            Assert.AreEqual(2, ghouls.Count);
            var fused = ctx.Fuse(ghouls[0], ghouls[1]);
            Assert.AreEqual("NEC_MON_013", fused.Result.CardId, "FUS_001");
            Assert.AreEqual(6, fused.Result.InstanceId, "런의 NextCardInstanceId부터 (D-73)");

            ctx.Player.CurrentHP = 61;
            foreach (var e in ctx.Enemies.ToList()) ctx.Queue.EnqueueMain(new DamageAction { Target = e, BaseDamage = 999, IsStatusTick = true });
            ctx.Queue.Process();
            Assert.AreEqual(BattleOutcome.Victory, ctx.EvaluateOutcome());
            RunBattle.Finish(run, ctx);

            Assert.AreEqual(61, run.CurrentHp);
            Assert.AreEqual(0, run.FusionCharge, "충전 소모가 남는다");
            CollectionAssert.AreEqual(new[] { 3, 4, 6 }, run.Deck.Select(c => c.InstanceId).OrderBy(x => x).ToArray(), "재료 1·2 제거, 결과 6 추가");
            var result = run.Deck.Single(c => c.InstanceId == 6);
            Assert.AreEqual(("NEC_MON_013", true), (result.CardId, result.FromFusion));
            Assert.AreEqual(7, run.NextCardInstanceId);
        }

        [Test]
        public void Finish_Defeat_EndsRun_DeckUnchanged()
        {
            var run = NewNecRun();
            var ctx = RunBattle.Start(run, Loaded);
            ctx.Player.CurrentHP = 0;
            Assert.AreEqual(BattleOutcome.Defeat, ctx.EvaluateOutcome());
            RunBattle.Finish(run, ctx);
            Assert.AreEqual(RunOutcome.Defeat, run.Outcome);
            Assert.AreEqual(0, run.CurrentHp);
            Assert.AreEqual(10, run.Deck.Count);
        }

        // 테스트 드라이버: 실제 맵·전투·보상·이벤트 API와 저장 경계를 거친다.
        [Test]
        public void T7_02_RunDeckOrderDoesNotAffectBattleShuffleOrInstances()
        {
            var data = StageOneBattleSim.Loaded();
            var run = RunFlow.NewRun("DRAW", 2026, "NEC", 80,
                Enumerable.Repeat("NEC_MON_001", 10), System.Array.Empty<string>());
            var first = RunBattle.Start(run, data);
            var firstOrder = first.Player.Deck.DrawPile.Select(card => card.InstanceId).ToArray();
            first.StartPlayerTurn();
            var firstHand = first.Player.Deck.Hand.Select(card => card.InstanceId).ToArray();
            var original = first.Player.Deck.Hand[0];
            original.Cost = 99;
            first.Player.Deck.DiscardFromHand(original);
            var curse = new EnemyActionDef { ActionId = "CURSE", ActionType = "AddCurseCard", CurseId = "CUR_001" };
            EnemyAi.Execute(first, first.Enemies[0], curse);
            first.Queue.Process();
            var firstCurse = first.Player.Deck.DrawPile.Single(c => c.CardId == "CUR_001");
            Assert.AreEqual(11, firstCurse.InstanceId);
            first.CloseSession();
            run.Deck.Reverse();

            var second = RunBattle.Start(run, data);
            Assert.IsEmpty(second.Player.Deck.Hand);
            CollectionAssert.AreEqual(firstOrder, second.Player.Deck.DrawPile.Select(card => card.InstanceId), "run seed 2026");
            second.StartPlayerTurn();
            CollectionAssert.AreEqual(firstHand, second.Player.Deck.Hand.Select(card => card.InstanceId), "run seed 2026");
            Assert.AreEqual(5, second.Player.Deck.Hand.Count);
            Assert.AreEqual(5, second.Player.Deck.DrawPile.Count);
            Assert.IsEmpty(second.Player.Deck.DiscardPile);
            Assert.AreNotSame(original, second.Player.Deck.Hand[0]);
            Assert.AreEqual(1, second.Player.Deck.Hand[0].Cost);
            Assert.AreEqual(10, run.Deck.Select(card => card.InstanceId).Distinct().Count());
            Assert.IsFalse(second.Ids.ValidateBattleCardReference(firstCurse.BattleCardId.Value).IsValid);
            EnemyAi.Execute(second, second.Enemies[0], curse);
            second.Queue.Process();
            Assert.AreEqual(12, second.Player.Deck.DrawPile.Single(c => c.CardId == "CUR_001").InstanceId);
            Assert.AreEqual(10, second.Player.Deck.Hand.Concat(second.Player.Deck.DrawPile).Count(c => c.IsFromRunDeck));
            Assert.IsFalse(run.Deck.Any(c => c.CardId == "CUR_001"));
        }

        private sealed class NodeQaDriver
        {
            private readonly SaveFileStore _store;
            private readonly GameDataLoadResult _data;
            private readonly SimBot _bot = new SimBot();
            private readonly long _seed;
            public RunState Run { get; private set; }
            public int LastBattleTurns { get; private set; }
            public int LastBattleHp { get; private set; }

            private readonly bool _scripted;

            public NodeQaDriver(string directory, GameDataLoadResult data, long seed, string classId = "NEC", MetaSaveDTO meta = null, bool scriptedVictory = false)
            {
                _scripted = scriptedVictory;
                _store = new SaveFileStore(directory);
                _data = data;
                _seed = seed;
                Run = ClassSelectionFlow.StartNewRun("QA-NODES", seed, classId, meta ?? MetaSaveDTO.New());
                Assert.IsTrue(_store.SaveRun(RunSave.Capture(Run, RunSavePhase.Map)), "F1-N1 Battle: initial save");
                Reload();
            }

            private void Reload() => Run = RunSave.Restore(_store.LoadRun());

            public void Advance(NodeKind expected, int floor, int node)
            {
                string stage = "map";
                string context = $"F{floor}-N{node} {expected}";
                try
                {
                    Assert.AreEqual((floor, node, expected), (Run.Floor, Run.Node, RunMap.KindOf(Run)), context + " map");
                    var map = new RunMapSession(Run, _data);
                    Assert.IsTrue(map.CanEnter(floor, node), context + " enterable");
                    if (RunMapSession.IsBattleKind(expected))
                    {
                        stage = "battle entry save";
                        Assert.IsTrue(_store.SaveRun(RunSave.Capture(Run, RunSavePhase.BattleEntry)), context + " " + stage);
                        stage = "battle";
                        var battle = map.EnterBattle().Context;
                        if (floor == 3 && node == 4)
                            Assert.IsTrue(battle.Player.FreeFusionAvailable, context + " sanctuary free fusion available");
                        int turns = 0;
                        bool freeFusionUsed = false;
                        while (battle.Outcome == BattleOutcome.None && turns++ < 50)
                        {
                            if (floor == 3 && node == 4 && battle.Player.FreeFusionAvailable)
                            {
                                var hand = battle.Player.Deck.Hand.ToArray();
                                for (int i = 0; i < hand.Length && !freeFusionUsed; i++)
                                    for (int j = i + 1; j < hand.Length && !freeFusionUsed; j++)
                                    {
                                        if (FusionSystem.Validate(battle, hand[i], hand[j]) != FusionError.None) continue;
                                        int charge = battle.Player.FusionCharge;
                                        int crystal = battle.Player.CurrentCrystal;
                                        int cost = FusionSystem.CostFor(battle.Cards.Get(hand[i].CardId).Level);
                                        Assert.AreEqual(FusionError.None, battle.Fuse(hand[i], hand[j]).Error, context + " free fusion");
                                        Assert.AreEqual(charge, battle.Player.FusionCharge, context + " free fusion charge");
                                        Assert.AreEqual(crystal - cost, battle.Player.CurrentCrystal, context + " free fusion crystal");
                                        Assert.IsFalse(battle.Player.FreeFusionAvailable, context + " free fusion consumed");
                                        freeFusionUsed = true;
                                    }
                            }
                            if (_scripted) ScriptedVictory(battle);
                            else
                            {
                            _bot.PlayMainPhase(battle);
                            battle.EndPlayerTurn();
                            }
                            if (battle.Outcome == BattleOutcome.None) battle.StartPlayerTurn();
                        }
                        LastBattleTurns = battle.Turn;
                        LastBattleHp = battle.Player.CurrentHP;
                        if (battle.Outcome != BattleOutcome.Victory)
                        {
                            string hand = string.Join(",", battle.Player.Deck.Hand.Select(c => c.CardId));
                            Assert.Fail(context + " " + stage
                                + " class=" + Run.StartClass + " seed=" + _seed
                                + " turn=" + battle.Turn + " hp=" + battle.Player.CurrentHP
                                + " crystal=" + battle.Player.CurrentCrystal + " hand=" + hand
                                + " outcome=" + battle.Outcome);
                        }
                        if (floor == 3 && node == 4)
                            Assert.IsTrue(freeFusionUsed, context + " no legal free fusion occurred");
                        stage = "reward pending save";
                        var result = map.Result();
                        Assert.IsTrue(result.CanConfirm, context + " " + stage);
                        int goldBeforeReward = Run.Gold;
                        int deckBeforeReward = Run.Deck.Count;
                        var pending = map.CaptureBattleReward();
                        Assert.IsTrue(_store.SaveRun(pending), context + " " + stage);
                        Assert.AreEqual(RunSavePhase.RewardPending, _store.LoadRun().Phase, context + " " + stage);
                        stage = "reward confirmation";
                        int? relic = result.NeedsRelicChoice ? 0 : (int?)null;
                        Assert.IsTrue(_store.ConfirmRewardAndPersist(_store.LoadRun(), 0, relic), context + " " + stage);
                        var rewarded = _store.LoadRun();
                        Assert.AreEqual(goldBeforeReward + result.RewardGold, rewarded.Gold, context + " reward gold");
                        Assert.AreEqual(deckBeforeReward + 1, rewarded.Deck.Count, context + " reward card");
                    }
                    else if (expected == NodeKind.Event)
                    {
                        stage = "event entry";
                        var screen = map.EnterEvent(_ => { });
                        Assert.IsTrue(_store.SaveRun(RunSave.CaptureEventPending(Run, screen.CapturePending())), context + " " + stage);
                        stage = "event choice";
                        Assert.IsTrue(screen.Choose(3), context + " " + stage);
                        Assert.AreEqual(EventScreenPhase.Result, screen.Phase, context + " " + stage);
                        Assert.IsFalse(screen.Result.ForcedBattle, context + " " + stage);
                        stage = "event result save";
                        Assert.IsTrue(_store.SaveEventResult(Run, screen.CapturePending()), context + " " + stage);
                        stage = "event continue";
                        Assert.IsTrue(_store.ContinueEventAndPersist(_store.LoadRun()), context + " " + stage);
                    }
                    else if (expected == NodeKind.Sanctuary)
                    {
                        stage = "sanctuary defer and reload";
                        var before = _store.LoadRun();
                        var deferred = RunSave.Restore(_store.LoadRun());
                        Assert.AreEqual(("F3-N3", false, false), (deferred.CurrentNodeId, deferred.FreeFusionUsed, deferred.FreeFusionPending), context + " deferred");
                        Assert.IsTrue(new RunMapSession(deferred, _data).CanEnter(floor, node), context + " reenter");
                        stage = "sanctuary accept";
                        Assert.IsTrue(_store.VisitFusionSanctuaryAndPersist(before), context + " " + stage);
                        Assert.IsFalse(_store.VisitFusionSanctuaryAndPersist(before), context + " duplicate");
                        var accepted = RunSave.Restore(_store.LoadRun());
                        Assert.AreEqual(("F3-N4", true, true), (accepted.CurrentNodeId, accepted.FreeFusionUsed, accepted.FreeFusionPending), context + " accepted reload");
                        Assert.IsFalse(SanctuaryFlow.Visit(accepted), context + " repeat");
                    }
                    else if (expected == NodeKind.Shop)
                    {
                        stage = "shop entry";
                        Assert.IsTrue(_store.EnterShopAndPersist(_store.LoadRun(), _data), context + " " + stage);
                        var shopSave = _store.LoadRun();
                        var shopRun = RunSave.Restore(shopSave);
                        Assert.IsNotEmpty(ShopFlow.Offers(shopRun, _data), context + " shop offers");
                        stage = "shop leave";
                        Assert.IsTrue(_store.LeaveShopAndPersist(shopSave), context + " " + stage);
                    }
                    else if (expected == NodeKind.Rest)
                    {
                        stage = "rest entry";
                        var screen = map.EnterRest();
                        var options = screen.Capture();
                        if (options.CanHeal)
                        {
                            stage = "rest choose heal";
                            Assert.IsTrue(screen.ChooseHeal(), context + " " + stage);
                            stage = "rest confirm";
                            Assert.IsTrue(screen.Confirm(), context + " " + stage);
                        }
                        else if (options.CanUpgrade)
                        {
                            stage = "rest choose upgrade";
                            Assert.IsTrue(screen.ChooseUpgrade(), context + " " + stage);
                            Assert.IsTrue(screen.SelectUpgrade(screen.Capture().UpgradeCandidates[0].InstanceId), context + " " + stage);
                            stage = "rest confirm";
                            Assert.IsTrue(screen.Confirm(), context + " " + stage);
                        }
                        else Assert.Fail(context + " rest has no heal or upgrade option");
                        stage = "rest result save";
                        Assert.IsTrue(_store.SaveRestResult(Run, screen.Result), context + " " + stage);
                        Assert.AreEqual(RunSavePhase.RestPending, _store.LoadRun().Phase, context + " " + stage);
                        stage = "rest continue";
                        Assert.IsTrue(_store.ContinueRestAndPersist(_store.LoadRun()), context + " " + stage);
                    }
                    else Assert.Fail(context + " unsupported node type");
                    stage = "reload";
                    Reload();
                    Assert.AreEqual(RunOutcome.InProgress, Run.Outcome, context + " " + stage);
                    Assert.Contains(RunState.NodeId(floor, node), Run.VisitedNodeIds, context + " " + stage);
                    if (floor == 3 && node == 4)
                        Assert.IsFalse(Run.FreeFusionPending, context + " free fusion expires after battle");
                }
                catch (System.Exception ex)
                {
#if CHECKPOINT_DIAGNOSTICS
                    var diagnostic = _store.LastCheckpointDiagnostic;
                    string detail = diagnostic == null ? "unavailable" : $"code={diagnostic.Code}, stage={diagnostic.Stage}, exception={diagnostic.ExceptionType ?? "none"}";
#else
                    const string detail = "unavailable";
#endif
                    Assert.Fail($"{context} stage={stage} diagnostic={detail}: {ex.GetType().Name}: {ex.Message}");
                }
            }
        }
        /// <summary>
        /// 4클래스 시작 덱으로 5층 런의 첫 전투를 실제 규칙으로 이기고, 보상 확정과 맵 복귀, 저장 복원까지 확인한다.
        /// 시드 2026. 자동 플레이는 기존 <see cref="SimBot"/>이며 최적 전략이 아니다. 마우스 QA를 대신하지 않는다.
        /// </summary>
        [TestCase("NEC", 80, "REL_BLOOD_CHALICE")]
        [TestCase("ELE", 80, "REL_CORRUPT_CHALICE")]
        [TestCase("BEA", 80, "REL_ABYSS_HEART")]
        [TestCase("HOL", 80, "REL_FORBIDDEN_CANDLE")]
        public void FourClassSmoke_FirstBattleRewardMapAndResume(string classId, int hp, string relic)
        {
            const long seed = 2026;
            string directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dl-class-smoke-" + System.Guid.NewGuid().ToString("N"));
            try
            {
                var meta = MetaSaveDTO.New();
                if (classId != "NEC") meta.UnlockedClasses.Add(classId);
                var qa = new NodeQaDriver(directory, Loaded, seed, classId, meta);
                CollectionAssert.AreEqual(ClassSelectionFlow.StartDeck(classId), qa.Run.Deck.Select(c => c.CardId).ToArray());
                Assert.AreEqual((RunMode.FiveFloors, classId, hp, 0, relic, "F1-N1"),
                    (qa.Run.Mode, qa.Run.StartClass, qa.Run.MaxHp, qa.Run.Gold, qa.Run.Relics.Single(), qa.Run.CurrentNodeId));
                var pool = CardPool.Candidates(Loaded.Cards, qa.Run, NodeKind.Battle).Select(c => c.Id).ToArray();
                Assert.IsNotEmpty(pool, classId + " reward pool");
                var before = qa.Run.Deck.Select(c => c.CardId).ToList();

                qa.Advance(NodeKind.Battle, 1, 1);

                Assert.AreEqual("F1-N2", qa.Run.CurrentNodeId);
                CollectionAssert.AreEqual(new[] { "F1-N1" }, qa.Run.VisitedNodeIds);
                Assert.IsTrue(new RunMapSession(qa.Run, Loaded).CanEnter(1, 2), classId + " next node");
                Assert.AreEqual(relic, qa.Run.Relics.Single());
                Assert.AreEqual(classId, qa.Run.StartClass);
                var added = qa.Run.Deck.Select(c => c.CardId).ToList();
                Assert.AreEqual(before.Count + 1, added.Count);
                string reward = added.First(id => before.Count(x => x == id) < added.Count(x => x == id));
                Assert.Contains(reward, pool);
                Assert.Greater(qa.LastBattleHp, 0, classId + " survived");
                TestContext.Progress.WriteLine(classId + " seed=" + seed + " turns=" + qa.LastBattleTurns + " hp=" + qa.LastBattleHp + " reward=" + reward);

                var saved = RunSave.Capture(qa.Run, RunSavePhase.Map);
                var restored = RunSave.Restore(saved);
                Assert.AreEqual((classId, relic, "F1-N2", added.Count),
                    (restored.StartClass, restored.Relics.Single(), restored.CurrentNodeId, restored.Deck.Count));
                Assert.IsTrue(new RunMapSession(restored, Loaded).CanEnter(1, 2), classId + " restored next node");
            }
            finally
            {
                if (System.IO.Directory.Exists(directory)) System.IO.Directory.Delete(directory, true);
            }
        }

        [Test]
        public void FiveFloorQa_AdvancesTwoBattlesAndEventWithSavedRewards()
        {
            string directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dl-node-qa-" + System.Guid.NewGuid().ToString("N"));
            try
            {
                var qa = new NodeQaDriver(directory, Loaded, 2026);
                qa.Advance(NodeKind.Battle, 1, 1);
                qa.Advance(NodeKind.Battle, 1, 2);
                qa.Advance(NodeKind.Event, 1, 3);
                Assert.AreEqual("F1-N4", qa.Run.CurrentNodeId);
                CollectionAssert.AreEqual(new[] { "F1-N1", "F1-N2", "F1-N3" }, qa.Run.VisitedNodeIds);
                Assert.AreEqual(1, qa.Run.FusionCharge);
            }
            finally
            {
                if (System.IO.Directory.Exists(directory)) System.IO.Directory.Delete(directory, true);
            }
        }
        [Test]
        [Category("LegacyBotRegression")] // IMP-016B 한시 분리: IMP-062(#254)·IMP-064(#256)에서 재검증. 필수 검증에서만 제외, 코드·검증 조건 보존.
        public void FiveFloorQa_CompletesFirstFloorAndEntersSecondFloor()
        {
            string directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dl-node-qa-" + System.Guid.NewGuid().ToString("N"));
            try
            {
                var qa = new NodeQaDriver(directory, Loaded, 2026);
                var nodes = new[] { NodeKind.Battle, NodeKind.Battle, NodeKind.Event, NodeKind.Battle,
                    NodeKind.Elite, NodeKind.Event, NodeKind.Battle, NodeKind.Rest, NodeKind.Boss };
                for (int i = 0; i < nodes.Length; i++)
                {
                    qa.Advance(nodes[i], 1, i + 1);
                    Assert.AreEqual((i == 8 ? 2 : 1, i == 8 ? 1 : i + 2, RunOutcome.InProgress),
                        (qa.Run.Floor, qa.Run.Node, qa.Run.Outcome), $"F1-N{i + 1} {nodes[i]} next node");
                    TestContext.Progress.WriteLine($"완료 F1-N{i + 1} {nodes[i]}");
                }
                CollectionAssert.AreEqual(Enumerable.Range(1, 9).Select(i => "F1-N" + i), qa.Run.VisitedNodeIds);
                CollectionAssert.Contains(qa.Run.MetaProgress.ClearedFloors, 1);
                Assert.AreEqual("F2-N1", qa.Run.CurrentNodeId);
            }
            finally
            {
                if (System.IO.Directory.Exists(directory)) System.IO.Directory.Delete(directory, true);
            }
        }
        [Test]
        [Category("LegacyBotRegression")] // IMP-016B 한시 분리: IMP-062(#254)·IMP-064(#256)에서 재검증. 필수 검증에서만 제외, 코드·검증 조건 보존.
        public void FiveFloorQa_CompletesSecondFloorAndEntersThirdFloor()
        {
            string directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dl-node-qa-" + System.Guid.NewGuid().ToString("N"));
            try
            {
                var qa = new NodeQaDriver(directory, Loaded, 2026);
                var first = new[] { NodeKind.Battle, NodeKind.Battle, NodeKind.Event, NodeKind.Battle,
                    NodeKind.Elite, NodeKind.Event, NodeKind.Battle, NodeKind.Rest, NodeKind.Boss };
                var second = new[] { NodeKind.Battle, NodeKind.Battle, NodeKind.Event, NodeKind.Battle,
                    NodeKind.Elite, NodeKind.Shop, NodeKind.Battle, NodeKind.Rest, NodeKind.Boss };
                for (int i = 0; i < first.Length; i++) qa.Advance(first[i], 1, i + 1);
                for (int i = 0; i < second.Length; i++)
                {
                    qa.Advance(second[i], 2, i + 1);
                    Assert.AreEqual((i == 8 ? 3 : 2, i == 8 ? 1 : i + 2, RunOutcome.InProgress),
                        (qa.Run.Floor, qa.Run.Node, qa.Run.Outcome), $"F2-N{i + 1} {second[i]} next node");
                    TestContext.Progress.WriteLine($"완료 F2-N{i + 1} {second[i]}");
                }
                CollectionAssert.AreEqual(Enumerable.Range(1, 9).Select(i => "F1-N" + i)
                    .Concat(Enumerable.Range(1, 9).Select(i => "F2-N" + i)), qa.Run.VisitedNodeIds);
                CollectionAssert.Contains(qa.Run.MetaProgress.ClearedFloors, 2);
                Assert.AreEqual("F3-N1", qa.Run.CurrentNodeId);
            }
            finally
            {
                if (System.IO.Directory.Exists(directory)) System.IO.Directory.Delete(directory, true);
            }
        }
        [Test]
        [Category("LegacyBotRegression")] // IMP-016B 한시 분리: IMP-062(#254)·IMP-064(#256)에서 재검증. 필수 검증에서만 제외, 코드·검증 조건 보존.
        public void FiveFloorQa_CompletesThirdFloorAndEntersFourthFloor()
        {
            string directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dl-node-qa-" + System.Guid.NewGuid().ToString("N"));
            try
            {
                var qa = new NodeQaDriver(directory, Loaded, 2);
                var first = new[] { NodeKind.Battle, NodeKind.Battle, NodeKind.Event, NodeKind.Battle, NodeKind.Elite, NodeKind.Event, NodeKind.Battle, NodeKind.Rest, NodeKind.Boss };
                var second = new[] { NodeKind.Battle, NodeKind.Battle, NodeKind.Event, NodeKind.Battle, NodeKind.Elite, NodeKind.Shop, NodeKind.Battle, NodeKind.Rest, NodeKind.Boss };
                var third = new[] { NodeKind.Battle, NodeKind.Battle, NodeKind.Sanctuary, NodeKind.Battle, NodeKind.Elite, NodeKind.Shop, NodeKind.Battle, NodeKind.Rest, NodeKind.Boss };
                for (int i = 0; i < 9; i++) qa.Advance(first[i], 1, i + 1);
                for (int i = 0; i < 9; i++) qa.Advance(second[i], 2, i + 1);
                for (int i = 0; i < 9; i++)
                {
                    qa.Advance(third[i], 3, i + 1);
                    Assert.AreEqual((i == 8 ? 4 : 3, i == 8 ? 1 : i + 2, RunOutcome.InProgress),
                        (qa.Run.Floor, qa.Run.Node, qa.Run.Outcome), $"F3-N{i + 1} {third[i]} next node");
                    TestContext.Progress.WriteLine($"완료 F3-N{i + 1} {third[i]}");
                }
                CollectionAssert.AreEqual(Enumerable.Range(1, 3).SelectMany(f => Enumerable.Range(1, 9).Select(n => $"F{f}-N{n}")), qa.Run.VisitedNodeIds);
                CollectionAssert.Contains(qa.Run.MetaProgress.ClearedFloors, 3);
                Assert.AreEqual("F4-N1", qa.Run.CurrentNodeId);
            }
            finally
            {
                if (System.IO.Directory.Exists(directory)) System.IO.Directory.Delete(directory, true);
            }
        }
        // ---------- PROG-01 ----------

        // IMP-016B 검증 목적 분리: 아래 *_ScriptedVictory 테스트는 봇의 전투 승패와 무관하게 런·노드·저장·보상 진행 계약만 검증한다.
        // 전투는 적 전원을 즉시 처치하는 결정적 시나리오로 끝낸다 (HP 회복·시드 변경 없음). 실제 봇 전투 검증(원본 테스트)은 그대로 보존한다.
        private static void ScriptedVictory(BattleContext battle)
        {
            battle.ExecuteJudgment(new JudgmentInputRecord("ScriptedVictory"), c =>
            {
                foreach (var e in c.Enemies.ToList())
                    c.Queue.EnqueueMain(new DamageAction { Source = e, Target = e, BaseDamage = 99999, IsStatusTick = true, IgnoreShield = true });
                c.Queue.Process();
            });
            battle.EvaluateOutcome();
            if (battle.Outcome == BattleOutcome.None) battle.EndPlayerTurn(); // 충원 대기열이 남은 경우 다음 라운드에서 다시 처치
        }

        [Test]
        public void FiveFloorQa_CompletesFirstFloorAndEntersSecondFloor_ScriptedVictory()
        {
            string directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dl-node-qa-" + System.Guid.NewGuid().ToString("N"));
            try
            {
                var qa = new NodeQaDriver(directory, Loaded, 2026, scriptedVictory: true);
                var nodes = new[] { NodeKind.Battle, NodeKind.Battle, NodeKind.Event, NodeKind.Battle,
                    NodeKind.Elite, NodeKind.Event, NodeKind.Battle, NodeKind.Rest, NodeKind.Boss };
                for (int i = 0; i < nodes.Length; i++)
                {
                    qa.Advance(nodes[i], 1, i + 1);
                    Assert.AreEqual((i == 8 ? 2 : 1, i == 8 ? 1 : i + 2, RunOutcome.InProgress),
                        (qa.Run.Floor, qa.Run.Node, qa.Run.Outcome), $"F1-N{i + 1} {nodes[i]} next node");
                    TestContext.Progress.WriteLine($"완료 F1-N{i + 1} {nodes[i]}");
                }
                CollectionAssert.AreEqual(Enumerable.Range(1, 9).Select(i => "F1-N" + i), qa.Run.VisitedNodeIds);
                CollectionAssert.Contains(qa.Run.MetaProgress.ClearedFloors, 1);
                Assert.AreEqual("F2-N1", qa.Run.CurrentNodeId);
            }
            finally
            {
                if (System.IO.Directory.Exists(directory)) System.IO.Directory.Delete(directory, true);
            }
        }

        [Test]
        public void FiveFloorQa_CompletesSecondFloorAndEntersThirdFloor_ScriptedVictory()
        {
            string directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dl-node-qa-" + System.Guid.NewGuid().ToString("N"));
            try
            {
                var qa = new NodeQaDriver(directory, Loaded, 2026, scriptedVictory: true);
                var first = new[] { NodeKind.Battle, NodeKind.Battle, NodeKind.Event, NodeKind.Battle,
                    NodeKind.Elite, NodeKind.Event, NodeKind.Battle, NodeKind.Rest, NodeKind.Boss };
                var second = new[] { NodeKind.Battle, NodeKind.Battle, NodeKind.Event, NodeKind.Battle,
                    NodeKind.Elite, NodeKind.Shop, NodeKind.Battle, NodeKind.Rest, NodeKind.Boss };
                for (int i = 0; i < first.Length; i++) qa.Advance(first[i], 1, i + 1);
                for (int i = 0; i < second.Length; i++)
                {
                    qa.Advance(second[i], 2, i + 1);
                    Assert.AreEqual((i == 8 ? 3 : 2, i == 8 ? 1 : i + 2, RunOutcome.InProgress),
                        (qa.Run.Floor, qa.Run.Node, qa.Run.Outcome), $"F2-N{i + 1} {second[i]} next node");
                    TestContext.Progress.WriteLine($"완료 F2-N{i + 1} {second[i]}");
                }
                CollectionAssert.AreEqual(Enumerable.Range(1, 9).Select(i => "F1-N" + i)
                    .Concat(Enumerable.Range(1, 9).Select(i => "F2-N" + i)), qa.Run.VisitedNodeIds);
                CollectionAssert.Contains(qa.Run.MetaProgress.ClearedFloors, 2);
                Assert.AreEqual("F3-N1", qa.Run.CurrentNodeId);
            }
            finally
            {
                if (System.IO.Directory.Exists(directory)) System.IO.Directory.Delete(directory, true);
            }
        }

        [Test]
        public void FiveFloorQa_CompletesThirdFloorAndEntersFourthFloor_ScriptedVictory()
        {
            string directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dl-node-qa-" + System.Guid.NewGuid().ToString("N"));
            try
            {
                var qa = new NodeQaDriver(directory, Loaded, 2, scriptedVictory: true);
                var first = new[] { NodeKind.Battle, NodeKind.Battle, NodeKind.Event, NodeKind.Battle, NodeKind.Elite, NodeKind.Event, NodeKind.Battle, NodeKind.Rest, NodeKind.Boss };
                var second = new[] { NodeKind.Battle, NodeKind.Battle, NodeKind.Event, NodeKind.Battle, NodeKind.Elite, NodeKind.Shop, NodeKind.Battle, NodeKind.Rest, NodeKind.Boss };
                var third = new[] { NodeKind.Battle, NodeKind.Battle, NodeKind.Sanctuary, NodeKind.Battle, NodeKind.Elite, NodeKind.Shop, NodeKind.Battle, NodeKind.Rest, NodeKind.Boss };
                for (int i = 0; i < 9; i++) qa.Advance(first[i], 1, i + 1);
                for (int i = 0; i < 9; i++) qa.Advance(second[i], 2, i + 1);
                for (int i = 0; i < 9; i++)
                {
                    qa.Advance(third[i], 3, i + 1);
                    Assert.AreEqual((i == 8 ? 4 : 3, i == 8 ? 1 : i + 2, RunOutcome.InProgress),
                        (qa.Run.Floor, qa.Run.Node, qa.Run.Outcome), $"F3-N{i + 1} {third[i]} next node");
                    TestContext.Progress.WriteLine($"완료 F3-N{i + 1} {third[i]}");
                }
                CollectionAssert.AreEqual(Enumerable.Range(1, 3).SelectMany(f => Enumerable.Range(1, 9).Select(n => $"F{f}-N{n}")), qa.Run.VisitedNodeIds);
                CollectionAssert.Contains(qa.Run.MetaProgress.ClearedFloors, 3);
                Assert.AreEqual("F4-N1", qa.Run.CurrentNodeId);
            }
            finally
            {
                if (System.IO.Directory.Exists(directory)) System.IO.Directory.Delete(directory, true);
            }
        }

        [Test]
        public void PROG_01_Stage1Run_18Nodes_Floor2BossVictory_ScriptedVictory()
        {
            var run = NewNecRun(seed: 2026);
            var bot = new SimBot();
            while (run.Outcome == RunOutcome.InProgress)
            {
                var kind = RunMap.KindOf(run.Floor, run.Node, stage1Build: true);
                if (kind == NodeKind.Battle || kind == NodeKind.Elite || kind == NodeKind.Boss)
                {
                    var ctx = RunBattle.Start(run, Loaded);
                    for (int guard = 0; ctx.Outcome == BattleOutcome.None && guard < 50; guard++)
                    {
                        ctx.StartPlayerTurn();
                        ScriptedVictory(ctx);
                    }
                    RunBattle.Finish(run, ctx);
                    if (run.Outcome != RunOutcome.InProgress) break;
                    // 보상 (2-2): 첫 카드, 유물 후보가 있으면 첫 유물
                    var reward = RewardFlow.ForBattle(run, kind, Loaded);
                    Assert.IsTrue(RewardFlow.Confirm(run, reward, 0, reward.RelicChoices.Count > 0 ? 0 : (int?)null));
                }
                else if (kind == NodeKind.Rest)
                {
                    // 휴식 (2-3): 회복할 수 있으면 회복, 아니면 첫 강화 가능 카드
                    if (!RestFlow.Heal(run, Loaded))
                    {
                        var up = run.Deck.FirstOrDefault(c => RunDeckRules.IsUpgradable(c, Loaded.Cards));
                        if (up != null) RestFlow.Upgrade(run, Loaded, up.InstanceId);
                    }
                }
                else if (kind == NodeKind.Event)
                {
                    // 이벤트 (2-3): 들어가서 떠난다 (옵션 3)
                    string ev = EventFlow.Enter(run, Loaded);
                    Assert.IsTrue(EventFlow.Confirm(run, Loaded, EventFlow.Choose(run, Loaded, ev, 3), new EventChoice()));
                }
                RunFlow.CompleteNode(run);
            }
            TestContext.Progress.WriteLine($"[PROG-01 scripted] seed 2026: {run.Outcome}, HP {run.CurrentHp}/{run.MaxHp}, nodes {run.VisitedNodeIds.Count}, charge {run.FusionCharge}, gold {run.Gold}, deck {run.Deck.Count}, relics {string.Join(",", run.Relics)}");
            Assert.AreEqual(RunOutcome.Victory, run.Outcome);
            Assert.AreEqual(18, run.VisitedNodeIds.Count);
            Assert.AreEqual("F2-N9", run.VisitedNodeIds.Last());
            Assert.AreEqual(10 + 12, run.Deck.Count, "전투 노드 12개(일반 8·엘리트 2·보스 2)마다 카드 1장");
            Assert.AreEqual(4, run.NodeEventIds.Count, "이벤트 노드 4개 (1·2층 노드 3·6)");
            Assert.AreEqual(4, run.NodeEventIds.Values.Distinct().Count(), "이번 런에서 겹치지 않는다 (D-69)");
            CollectionAssert.IsSubsetOf(new[] { "REL_BOSS_1F", "REL_BOSS_2F" }, run.Relics);
            Assert.That(run.Gold, Is.InRange(4 * 5 + 4 * 10 + 15 + 30 + 25 + 50, 4 * 10 + 4 * 20 + 25 + 50 + 40 + 80), "골드 합: 1층 일반 4×5~10, 2층 일반 4×10~20, 엘리트 15~25·30~50, 보스 25~40·50~80");
        }

        [Test]
        [Category("LegacyBotRegression")] // IMP-016B 한시 분리: IMP-062(#254)·IMP-064(#256)에서 재검증. 필수 검증에서만 제외, 코드·검증 조건 보존.
        public void PROG_01_Stage1Run_18Nodes_Floor2BossVictory()
        {
            var run = NewNecRun(seed: 2026);
            var bot = new SimBot();
            while (run.Outcome == RunOutcome.InProgress)
            {
                var kind = RunMap.KindOf(run.Floor, run.Node, stage1Build: true);
                if (kind == NodeKind.Battle || kind == NodeKind.Elite || kind == NodeKind.Boss)
                {
                    var ctx = RunBattle.Start(run, Loaded);
                    while (ctx.Outcome == BattleOutcome.None)
                    {
                        ctx.StartPlayerTurn();
                        bot.PlayMainPhase(ctx);
                        ctx.EndPlayerTurn();
                    }
                    RunBattle.Finish(run, ctx);
                    if (run.Outcome != RunOutcome.InProgress) break;
                    // 보상 (2-2): 첫 카드, 유물 후보가 있으면 첫 유물
                    var reward = RewardFlow.ForBattle(run, kind, Loaded);
                    Assert.IsTrue(RewardFlow.Confirm(run, reward, 0, reward.RelicChoices.Count > 0 ? 0 : (int?)null));
                }
                else if (kind == NodeKind.Rest)
                {
                    // 휴식 (2-3): 회복할 수 있으면 회복, 아니면 첫 강화 가능 카드
                    if (!RestFlow.Heal(run, Loaded))
                    {
                        var up = run.Deck.FirstOrDefault(c => RunDeckRules.IsUpgradable(c, Loaded.Cards));
                        if (up != null) RestFlow.Upgrade(run, Loaded, up.InstanceId);
                    }
                }
                else if (kind == NodeKind.Event)
                {
                    // 이벤트 (2-3): 들어가서 떠난다 (옵션 3)
                    string ev = EventFlow.Enter(run, Loaded);
                    Assert.IsTrue(EventFlow.Confirm(run, Loaded, EventFlow.Choose(run, Loaded, ev, 3), new EventChoice()));
                }
                RunFlow.CompleteNode(run);
            }
            TestContext.Progress.WriteLine($"[PROG-01] seed 2026: {run.Outcome}, HP {run.CurrentHp}/{run.MaxHp}, nodes {run.VisitedNodeIds.Count}, charge {run.FusionCharge}, gold {run.Gold}, deck {run.Deck.Count}, relics {string.Join(",", run.Relics)}");
            Assert.AreEqual(RunOutcome.Victory, run.Outcome);
            Assert.AreEqual(18, run.VisitedNodeIds.Count);
            Assert.AreEqual("F2-N9", run.VisitedNodeIds.Last());
            Assert.AreEqual(10 + 12, run.Deck.Count, "전투 노드 12개(일반 8·엘리트 2·보스 2)마다 카드 1장");
            Assert.AreEqual(4, run.NodeEventIds.Count, "이벤트 노드 4개 (1·2층 노드 3·6)");
            Assert.AreEqual(4, run.NodeEventIds.Values.Distinct().Count(), "이번 런에서 겹치지 않는다 (D-69)");
            CollectionAssert.IsSubsetOf(new[] { "REL_BOSS_1F", "REL_BOSS_2F" }, run.Relics);
            Assert.That(run.Gold, Is.InRange(4 * 5 + 4 * 10 + 15 + 30 + 25 + 50, 4 * 10 + 4 * 20 + 25 + 50 + 40 + 80), "골드 합: 1층 일반 4×5~10, 2층 일반 4×10~20, 엘리트 15~25·30~50, 보스 25~40·50~80");
        }
    }
}
