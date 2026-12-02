using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// FIX-16·17. 업적 경계는 이번 런의 2층 완료와 해골 토큰 ID, 첫 플레이어 턴의 행동·Resolve다 (`41` §4.3, `06` §13.1).
    /// 기대값은 손으로 계산한다 (`32` §11.2).
    /// </summary>
    [Category("Stage2")]
    public sealed class MetaAchievementBoundaryTests
    {
        [Test]
        public void FIX16_PastFloor2Clear_CurrentRunForfeitOnFloor1_DoesNotUnlockNoDeath()
        {
            var meta = MetaSaveDTO.New();
            meta.Stats.FloorClearCount[1] = 1;
            var run = RunFlow.NewRun("PAST-F2", 11, "NEC", 80, new[] { "NEC_MON_001" }, new[] { "REL_BLOOD_CHALICE" }, mode: RunMode.FiveFloors);
            RunFlow.Forfeit(run);

            var settlement = MetaProgression.CreateSettlement(run, meta);

            Assert.AreEqual(0, settlement.MetaSoul);
            Assert.AreEqual(0, settlement.MetaSigil);
            Assert.That(settlement.NewAchievements, Does.Not.Contain("ACH_NO_DEATH_F2"));
            Assert.IsTrue(run.MetaProgress.NoAllyDeathThroughFloor2);
        }

        [Test]
        public void FIX16_CurrentFloor2Clear_WithNoCountedDeath_UnlocksNoDeathOnce()
        {
            var meta = MetaSaveDTO.New();
            var run = ClearedThroughFloor2("NOW-F2");
            var settlement = MetaProgression.CreateSettlement(run, meta);

            // 1층 40 + 2층 55 + ACH_CLEAR_F1 30 + ACH_NO_DEATH_F2 40 = 165. 인장 보상 없음.
            Assert.AreEqual(165, settlement.MetaSoul);
            Assert.AreEqual(0, settlement.MetaSigil);
            CollectionAssert.AreEquivalent(new[] { "ACH_CLEAR_F1", "ACH_NO_DEATH_F2" }, settlement.NewAchievements);
        }

        [Test]
        public void FIX16_SkeletonTokenDeath_IsExcluded_AndNormalSummonDeathIsCounted()
        {
            var excluded = BattleOnFloor2();
            new DeathAction { Unit = new RuntimeMonster("S", "TOKEN_SKELETON", 4, 2, 0, null, isToken: true) }.Execute(excluded);
            new DeathAction { Unit = new RuntimeMonster("N", "NEC_MON_001", 10, 3, 1, null), IsSacrifice = true }.Execute(excluded);
            Assert.AreEqual(0, excluded.MetaNonSacrificeAllyDeaths, "해골 토큰과 희생은 무사망 계수 밖");
            FinishVictory(excluded);
            var clean = RunFlow.NewRun("SKEL", 5, "NEC", 80, new[] { "NEC_MON_001" }, new[] { "REL_BLOOD_CHALICE" }, mode: RunMode.FiveFloors);
            clean.Floor = 2;
            RunBattle.Finish(clean, excluded);
            Assert.IsTrue(clean.MetaProgress.NoAllyDeathThroughFloor2);
            clean.MetaProgress.ClearedFloors.Add(2);
            clean.Outcome = RunOutcome.Defeat;
            Assert.That(MetaProgression.CreateSettlement(clean, MetaSaveDTO.New()).NewAchievements, Does.Contain("ACH_NO_DEATH_F2"));

            var counted = BattleOnFloor2();
            new DeathAction { Unit = new RuntimeMonster("A", "NEC_MON_001", 10, 3, 1, null) }.Execute(counted);
            new DeathAction { Unit = new RuntimeMonster("C", "NEC_ACT_002", 4, 2, 0, null) }.Execute(counted);
            new DeathAction { Unit = new RuntimeMonster("T", "TOKEN_OTHER", 4, 1, 0, null, isToken: true) }.Execute(counted);
            Assert.AreEqual(3, counted.MetaNonSacrificeAllyDeaths);
            FinishVictory(counted);
            var lost = RunFlow.NewRun("DIED", 5, "NEC", 80, new[] { "NEC_MON_001" }, new[] { "REL_BLOOD_CHALICE" }, mode: RunMode.FiveFloors);
            lost.Floor = 2;
            RunBattle.Finish(lost, counted);
            Assert.IsFalse(lost.MetaProgress.NoAllyDeathThroughFloor2);
            lost.MetaProgress.ClearedFloors.Add(2);
            lost.Outcome = RunOutcome.Defeat;
            var blocked = MetaProgression.CreateSettlement(lost, MetaSaveDTO.New());
            Assert.AreEqual(55, blocked.MetaSoul, "2층 보상만. 무사망 40은 없다");
            Assert.That(blocked.NewAchievements, Does.Not.Contain("ACH_NO_DEATH_F2"));
        }

        [Test]
        public void FIX16_AlreadyUnlockedNoDeath_StaysUnlockedWithoutAnotherReward()
        {
            var files = new MemoryFiles();
            var store = new SaveFileStore("fix16-keep", files, StageOneBattleSim.Loaded());
            var meta = MetaSaveDTO.New();
            meta.AchievementFlags["ACH_NO_DEATH_F2"] = true;
            meta.AchievementFlags["ACH_CLEAR_F1"] = true;
            meta.MetaSoul = 70;
            Assert.IsTrue(store.SaveMeta(meta));

            var run = ClearedThroughFloor2("KEEP-F2");
            var settlement = MetaProgression.CreateSettlement(run, store.LoadMeta());
            Assert.AreEqual(95, settlement.MetaSoul, "1층 40 + 2층 55. 이미 연 업적 30·40은 다시 주지 않는다");
            Assert.That(settlement.NewAchievements, Is.Empty);
            Assert.IsTrue(store.ApplySettlement(settlement));

            var saved = store.LoadMeta();
            Assert.AreEqual(165, saved.MetaSoul);
            Assert.IsTrue(saved.AchievementFlags["ACH_NO_DEATH_F2"]);
            Assert.IsTrue(saved.AchievementFlags["ACH_CLEAR_F1"]);
        }

        [Test]
        public void FIX17_FirstPlayerTurnAllyAttack_UnlocksBossKillAchievement()
        {
            var run = RunFlow.NewRun("ALLY-T1", 7, "NEC", 80, new[] { "NEC_MON_001" }, new[] { "REL_BLOOD_CHALICE" }, mode: RunMode.FiveFloors);
            var ctx = Battle();
            Ally(ctx, 6);
            var boss = Boss(ctx, 5);
            ctx.StartPlayerTurn();
            Assert.AreEqual(BattleOutcome.Victory, ctx.EndPlayerTurn());
            // ATK 6 − Front DEF 1 = 5. HP 5 → 0.
            Assert.AreEqual(0, boss.CurrentHP);
            Assert.IsTrue(boss.IsDead);
            Assert.IsTrue(ctx.MetaBossKilledOnFirstTurn);
            Assert.AreEqual(0, ctx.MetaExecuteKills);

            RunBattle.Finish(run, ctx);
            RunFlow.Forfeit(run);
            var settlement = MetaProgression.CreateSettlement(run, MetaSaveDTO.New());
            Assert.AreEqual(0, settlement.MetaSoul);
            Assert.AreEqual(1, settlement.MetaSigil);
            CollectionAssert.AreEqual(new[] { "ACH_BOSS_1TURN" }, settlement.NewAchievements);
        }

        [Test]
        public void FIX17_FirstPlayerPhaseDamage_Counts_LaterTurnAndEnemyPhaseDoNot()
        {
            var first = Battle();
            var boss = Boss(first, 7);
            first.StartPlayerTurn();
            new DamageAction { Source = first.Player, Target = boss, BaseDamage = 8 }.Execute(first);
            // 8 − Front DEF 1 = 7. HP 7 → 0. 플레이어 행동 구간에 기록한다.
            Assert.AreEqual(0, boss.CurrentHP);
            Assert.IsTrue(first.MetaBossKilledOnFirstTurn);
            Assert.AreEqual(BattleOutcome.Victory, first.EvaluateOutcome());

            var later = Battle();
            var laterBoss = Boss(later, 30);
            later.StartPlayerTurn();
            Assert.AreEqual(BattleOutcome.None, later.EndPlayerTurn());
            later.StartPlayerTurn();
            Ally(later, 31);
            Assert.AreEqual(BattleOutcome.Victory, later.EndPlayerTurn());
            // 2턴 ATK 31 − Front DEF 1 = 30. HP 30 → 0이어도 첫 턴 처치가 아니다.
            Assert.AreEqual(0, laterBoss.CurrentHP);
            Assert.IsFalse(later.MetaBossKilledOnFirstTurn);

            var enemyPhase = Battle();
            var enemyBoss = Boss(enemyPhase, 4);
            enemyPhase.StartPlayerTurn();
            enemyPhase.State = BattleState.EnemyPhase;
            new DamageAction { Source = enemyPhase.Player, Target = enemyBoss, BaseDamage = 5 }.Execute(enemyPhase);
            Assert.AreEqual(0, enemyBoss.CurrentHP);
            Assert.IsFalse(enemyPhase.MetaBossKilledOnFirstTurn);
        }

        [Test]
        public void FIX17_TurnEndBurnAfterEnemyAction_DoesNotCount_ButBattleStillEnds()
        {
            var ctx = Battle();
            var boss = Boss(ctx, 4);
            ctx.StartPlayerTurn();
            Assert.IsTrue(boss.Statuses.Apply(StatusType.Burn, 4, ctx));
            Assert.AreEqual(BattleOutcome.Victory, ctx.EndPlayerTurn());
            // Burn 4틱 = 4. DEF·보호막 없음. HP 4 → 0. 적 행동 뒤 TurnEnd라 첫 턴 처치가 아니다.
            Assert.AreEqual(0, boss.CurrentHP);
            Assert.IsTrue(boss.IsDead);
            Assert.AreEqual(4, ctx.MetaBurnDamage);
            Assert.IsFalse(ctx.MetaBossKilledOnFirstTurn);

            var run = RunFlow.NewRun("BURN-END", 7, "NEC", 80, new[] { "NEC_MON_001" }, new[] { "REL_BLOOD_CHALICE" }, mode: RunMode.FiveFloors);
            RunBattle.Finish(run, ctx);
            Assert.IsFalse(run.MetaProgress.BossKilledOnFirstTurn);
            RunFlow.Forfeit(run);
            Assert.That(MetaProgression.CreateSettlement(run, MetaSaveDTO.New()).NewAchievements, Does.Not.Contain("ACH_BOSS_1TURN"));
        }

        [Test]
        public void FIX17_TurnEndPoisonAfterEnemyAction_DoesNotCount()
        {
            var ctx = Battle();
            var boss = Boss(ctx, 3);
            ctx.StartPlayerTurn();
            Assert.IsTrue(boss.Statuses.Apply(StatusType.Poison, 3, ctx));
            Assert.AreEqual(BattleOutcome.Victory, ctx.EndPlayerTurn());
            // Poison 3틱 = 3. HP 3 → 0.
            Assert.AreEqual(0, boss.CurrentHP);
            Assert.AreEqual(3, ctx.MetaPoisonDamage);
            Assert.IsFalse(ctx.MetaBossKilledOnFirstTurn);
        }

        [Test]
        public void FIX17_ExistingBossAchievement_StaysWhenLaterBattleMissesTheWindow()
        {
            var files = new MemoryFiles();
            var store = new SaveFileStore("fix17-keep", files, StageOneBattleSim.Loaded());
            var meta = MetaSaveDTO.New();
            meta.AchievementFlags["ACH_BOSS_1TURN"] = true;
            meta.MetaSigil = 1;
            Assert.IsTrue(store.SaveMeta(meta));

            var run = RunFlow.NewRun("KEEP-BOSS", 7, "NEC", 80, new[] { "NEC_MON_001" }, new[] { "REL_BLOOD_CHALICE" }, mode: RunMode.FiveFloors);
            run.MetaProgress.BossKilledOnFirstTurn = true;
            var ctx = Battle();
            Boss(ctx, 20);
            ctx.StartPlayerTurn();
            Assert.AreEqual(BattleOutcome.None, ctx.EndPlayerTurn());
            FinishVictory(ctx);
            RunBattle.Finish(run, ctx);
            Assert.IsTrue(run.MetaProgress.BossKilledOnFirstTurn);
            RunFlow.Forfeit(run);

            var settlement = MetaProgression.CreateSettlement(run, store.LoadMeta());
            Assert.AreEqual(0, settlement.MetaSigil);
            Assert.That(settlement.NewAchievements, Does.Not.Contain("ACH_BOSS_1TURN"));
            Assert.IsTrue(store.ApplySettlement(settlement));
            Assert.AreEqual(1, store.LoadMeta().MetaSigil);
            Assert.IsTrue(store.LoadMeta().AchievementFlags["ACH_BOSS_1TURN"]);
        }

        private static RunState ClearedThroughFloor2(string id)
        {
            var run = RunFlow.NewRun(id, 11, "NEC", 80, new[] { "NEC_MON_001" }, new[] { "REL_BLOOD_CHALICE" }, mode: RunMode.FiveFloors);
            run.MetaProgress.ClearedFloors.Add(1);
            run.MetaProgress.ClearedFloors.Add(2);
            run.Outcome = RunOutcome.Defeat;
            return run;
        }

        private static BattleContext BattleOnFloor2()
        {
            var ctx = Battle();
            return ctx;
        }

        private static void FinishVictory(BattleContext ctx)
        {
            Assert.AreEqual(BattleOutcome.Victory, ctx.EvaluateOutcome(80, 0));
        }

        private static BattleContext Battle()
        {
            var ctx = new BattleContext(21);
            ctx.Cards = StageOneCards.Create();
            ctx.EnemyKits = StageOneEnemies.Create();
            ctx.Player = new RuntimePlayer("P", 80, new RuntimeDeck(new RuntimeCard[0], ctx.Random));
            return ctx;
        }

        private static RuntimeMonster Ally(BattleContext ctx, int attack)
        {
            var ally = new RuntimeMonster("A" + attack, "NEC_MON_001", 10, attack, 0, null);
            ctx.State = BattleState.PlayerPhase;
            Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(ally, SlotPosition.Front, ctx));
            ctx.Queue.Process();
            return ally;
        }

        private static RuntimeEnemy Boss(BattleContext ctx, int hp)
        {
            var boss = new RuntimeEnemy("B" + hp, "ENE_TEST_IDLE", hp, 0, 0, true);
            Assert.IsTrue(ctx.Field.PlaceEnemy(boss, SlotPosition.Front, ctx));
            return boss;
        }

        private sealed class MemoryFiles : ISaveFileSystem
        {
            private readonly Dictionary<string, string> _files = new Dictionary<string, string>();
            public void CreateDirectory(string path) { }
            public bool Exists(string path) => _files.ContainsKey(path);
            public string ReadAllText(string path) => _files[path];
            public void WriteAllText(string path, string contents) => _files[path] = contents;
            public void Move(string source, string destination) { _files[destination] = _files[source]; _files.Remove(source); }
            public void Replace(string source, string destination) { _files[destination] = _files[source]; _files.Remove(source); }
            public void Delete(string path) => _files.Remove(path);
            public string[] GetFiles(string path, string pattern) => _files.Keys.Where(key => key.EndsWith(".tmp")).ToArray();
        }
    }
}
