using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-010 전장 4×4·위치 DEF 제거·독립 보스 (`RD-04` RD04-S01~S09·RD04-T03, T5-21, SAFE-010).
    /// </summary>
    [Category("Stage1")]
    public class BattlefieldBossContractTests
    {
        private static BattleContext NewBattle(int seed = 21)
        {
            var ctx = new BattleContext(seed) { DataVersion = "RD18-V1.0" };
            ctx.Player = new RuntimePlayer("P", 80, new RuntimeDeck(new RuntimeCard[0], ctx.Random));
            ctx.BeginTurn();
            ctx.Player.ResetCrystalForTurn();
            return ctx;
        }

        private static RuntimeMonster Ally(string id, int def = 1) =>
            new RuntimeMonster(id, "NEC_MON_001", 10, 3, def, null, false);

        private static RuntimeEnemy Minion(string id, int hp = 10) =>
            new RuntimeEnemy(id, "ENE_1F_GHO_001", hp, 5, 1, false);

        private static RuntimeEnemy BossBody(string id, int hp = 40) =>
            new RuntimeEnemy(id, "BOSS_TEST", hp, 8, 2, true);

        private static void Summon(BattleContext ctx, RuntimeMonster m, SlotPosition? pos = null)
        {
            Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(m, pos, ctx));
            ctx.Queue.Process();
        }

        [Test]
        public void SlotCapacity_Ally4_Enemy4_RejectsFifth_AndExtra2()
        {
            Assert.AreEqual(4, BattleField.AllySlotCount);
            Assert.AreEqual(4, BattleField.EnemySlotCount);
            var ctx = NewBattle();
            for (int i = 0; i < 4; i++) Summon(ctx, Ally("A" + i));
            Assert.AreEqual(SummonResult.RejectedFullField, ctx.Field.TrySummonAlly(Ally("A4"), null, ctx));
            Assert.AreEqual(SummonResult.InvalidPosition, ctx.Field.TrySummonAlly(Ally("AX"), SlotPosition.Extra2, ctx));

            for (int i = 0; i < 4; i++)
                Assert.IsTrue(ctx.Field.PlaceEnemy(Minion("E" + i), null, ctx));
            Assert.IsFalse(ctx.Field.PlaceEnemy(Minion("E4"), null, ctx));
            Assert.IsFalse(ctx.Field.PlaceEnemy(Minion("EX"), SlotPosition.Extra2, ctx), "Extra2는 용량 밖");
            Assert.AreEqual(4, ctx.OccupiedEnemySlotCount);
        }

        [Test]
        public void AutoPlace_UsesSmallestEmptyIndex_NoAutoPull_NewEntityIdOnReuse()
        {
            var ctx = NewBattle();
            Summon(ctx, Ally("A0"));
            Assert.AreEqual(SlotPosition.Front, ctx.Field.PositionOf(ctx.Allies[0]));
            Summon(ctx, Ally("A1"));
            Assert.AreEqual(SlotPosition.Middle, ctx.Field.PositionOf(ctx.Allies[1]));

            var front = ctx.Allies[0];
            var mid = ctx.Allies[1];
            var frontId = front.EntityId;
            ctx.Queue.EnqueueMain(new DamageAction { Target = front, BaseDamage = 99 });
            ctx.Queue.Process();
            Assert.IsNull(ctx.Field.At(TeamType.Player, SlotPosition.Front));
            Assert.AreEqual(SlotPosition.Middle, ctx.Field.PositionOf(mid), "자동 당김 없음");

            Summon(ctx, Ally("A2"));
            var placed = ctx.Allies.Single(a => a.UnitId == "A2");
            Assert.AreEqual(SlotPosition.Front, ctx.Field.PositionOf(placed), "재점유는 최소 빈 칸");
            Assert.AreNotEqual(frontId, placed.EntityId, "슬롯 재사용 ≠ EntityId 재사용");
        }

        [Test]
        public void FullField_TokenDoesNotEnterWaitingReplace()
        {
            var ctx = NewBattle();
            for (int i = 0; i < 4; i++) Summon(ctx, Ally("A" + i));
            var token = new RuntimeMonster("T", "TOK", 5, 1, 0, null, true);
            Assert.AreEqual(SummonResult.RejectedFullField, ctx.Field.TrySummonAlly(token, null, ctx));
            Assert.AreNotEqual(BattleState.WaitingReplace, ctx.State);
            Assert.AreEqual(4, ctx.Allies.Count);
            Assert.IsFalse(token.EntityId.HasValue, "실패 시 EntityId 미발급");
        }

        [Test]
        public void PartialPlaceEnemies_ReturnsSuccessCount_WithoutIdOnFailure()
        {
            var ctx = NewBattle();
            for (int i = 0; i < 3; i++)
                Assert.IsTrue(ctx.Field.PlaceEnemy(Minion("E" + i), null, ctx));
            int nextBefore = ctx.Ids.NextEntitySequence;
            var failCandidate = Minion("E5");
            int placed = ctx.Field.PlaceEnemies(new[] { Minion("E3"), failCandidate, Minion("E6") }, ctx);
            Assert.AreEqual(1, placed);
            Assert.AreEqual(4, ctx.OccupiedEnemySlotCount);
            Assert.AreEqual(nextBefore + 1, ctx.Ids.NextEntitySequence, "실패분은 ID를 발급하지 않는다");
            Assert.IsFalse(failCandidate.EntityId.HasValue);
        }

        [Test]
        public void T5_21_AllSlots_PositionDefBonusZero_AfterPlaceAndMove()
        {
            var ctx = NewBattle();
            var a = Ally("F", def: 3);
            var b = Ally("M", def: 3);
            Summon(ctx, a, SlotPosition.Front);
            Summon(ctx, b, SlotPosition.Middle);
            Assert.AreEqual(0, a.PositionDefBonus);
            Assert.AreEqual(0, b.PositionDefBonus);
            Assert.AreEqual(3, a.EffectiveDefense);
            Assert.AreEqual(3, b.EffectiveDefense);
            Assert.AreEqual(0, BattleField.FrontDefBonus);
            Assert.AreEqual(0, DamageCalculator.FrontDefBonus);

            ctx.Queue.EnqueueMain(new DamageAction { Target = a, BaseDamage = 99 });
            ctx.Queue.Process();
            Assert.IsTrue(ctx.TryMoveAlly(b, SlotPosition.Front));
            ctx.Queue.Process();
            Assert.AreEqual(SlotPosition.Front, ctx.Field.PositionOf(b));
            Assert.AreEqual(0, b.PositionDefBonus);
            Assert.AreEqual(3, b.EffectiveDefense);
        }

        [Test]
        public void IndependentBoss_SlotNull_WithFourMinions_RejectsDuplicate()
        {
            var ctx = NewBattle();
            var boss = BossBody("B1");
            Assert.IsTrue(ctx.Field.PlaceBoss(boss, ctx));
            Assert.IsNull(ctx.Field.PositionOf(boss));
            Assert.AreSame(boss, ctx.Field.Boss);
            Assert.AreEqual(0, ctx.OccupiedEnemySlotCount);
            Assert.IsTrue(ctx.Enemies.Contains(boss));

            for (int i = 0; i < 4; i++)
                Assert.IsTrue(ctx.Field.PlaceEnemy(Minion("M" + i), null, ctx));
            Assert.AreEqual(4, ctx.OccupiedEnemySlotCount);
            Assert.AreEqual(5, ctx.LivingEnemyCount);

            Assert.IsFalse(ctx.Field.PlaceBoss(BossBody("B2"), ctx), "중복 보스 거부");
            Assert.IsFalse(ctx.Field.PlaceEnemy(BossBody("B3"), null, ctx), "보스는 일반 슬롯 배치 거부");
            Assert.AreSame(boss, ctx.Field.Boss);
        }

        [Test]
        public void BossOutcome_AliveNotVictory_DeadVictory_SimultaneousDefeat_EmergencyFirst()
        {
            var ctx = NewBattle();
            Assert.IsTrue(ctx.Field.PlaceBoss(BossBody("B1", hp: 5), ctx));
            Assert.AreEqual(1, ctx.LivingEnemyCount);
            Assert.AreEqual(BattleOutcome.None, ctx.EvaluateOutcome(), "보스 생존·하수인 0 → 승리 아님");

            var ctx2 = NewBattle(22);
            var boss2 = BossBody("B2", hp: 5);
            Assert.IsTrue(ctx2.Field.PlaceBoss(boss2, ctx2));
            Assert.IsTrue(ctx2.Field.PlaceEnemy(Minion("M", hp: 50), null, ctx2));
            ctx2.Queue.EnqueueMain(new DamageAction { Target = boss2, BaseDamage = 99 });
            ctx2.Queue.Process();
            Assert.IsTrue(boss2.IsDead);
            Assert.AreEqual(BattleOutcome.Victory, ctx2.EvaluateOutcome(), "보스 사망·하수인 생존 → 승리");

            var ctx3 = NewBattle(23);
            var boss3 = BossBody("B3", hp: 5);
            Assert.IsTrue(ctx3.Field.PlaceBoss(boss3, ctx3));
            ctx3.Queue.EnqueueMain(new DamageAction { Target = boss3, BaseDamage = 99, IgnoreDefense = true });
            ctx3.Queue.EnqueueMain(new DamageAction { Target = ctx3.Player, BaseDamage = 99, IgnoreDefense = true });
            ctx3.Queue.Process();
            Assert.IsTrue(ctx3.Player.IsDead);
            Assert.IsTrue(boss3.IsDead);
            Assert.AreEqual(BattleOutcome.Defeat, ctx3.EvaluateOutcome(), "동시 사망 → 패배 우선");

            var ctx4 = NewBattle(24);
            Assert.IsTrue(ctx4.Field.PlaceBoss(BossBody("B4"), ctx4));
            ctx4.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "d33", null) { TriggerDepth = 33 });
            Assert.IsTrue(ctx4.Queue.EmergencyStopped);
            Assert.AreEqual(BattleOutcome.EmergencyStopped, ctx4.EvaluateOutcome());
        }

        [Test]
        public void EncounterFactory_BossFight_PlacesIndependentBoss()
        {
            var data = StageOneBattleSim.Loaded();
            var enc = StageOneBattleSim.Encounters(1).Single(e => e.Node == 9);
            var ctx = new BattleContext(9)
            {
                DataVersion = "RD18-V1.0",
                Cards = data.Cards,
                EnemyKits = data.EnemyKits,
                BossPatterns = data.BossPatterns,
                Fusion = data.Fusion
            };
            ctx.Player = new RuntimePlayer("P", 80, new RuntimeDeck(new RuntimeCard[0], ctx.Random));
            EncounterFactory.Spawn(ctx, enc, includeWave2: false, stageIndex: enc.Node - 1);
            Assert.IsNotNull(ctx.Field.Boss, "실제 보스 전투 진입 경로에 독립 보스 연결");
            Assert.IsNull(ctx.Field.PositionOf(ctx.Field.Boss));
            Assert.IsTrue(ctx.Field.Boss.IsBoss);
            Assert.LessOrEqual(ctx.OccupiedEnemySlotCount, 4);
            Assert.AreEqual(1, ctx.Enemies.Count(e => e.IsBoss), "보스 본체는 하나");
        }

        [Test]
        public void BossNotDoubleCounted_InLivingUnitsAndTargets()
        {
            var ctx = NewBattle();
            var boss = BossBody("B");
            Assert.IsTrue(ctx.Field.PlaceBoss(boss, ctx));
            Assert.IsTrue(ctx.Field.PlaceEnemy(Minion("M"), null, ctx));
            var targets = ctx.Targetable(TeamType.Enemy);
            Assert.AreEqual(1, targets.Count(u => ReferenceEquals(u, boss)), "보스 대상 조회 1회");
            Assert.AreEqual(2, ctx.LivingEnemyCount);

            boss.Flags.Untargetable = true;
            Assert.IsFalse(ctx.Targetable(TeamType.Enemy).Any(u => ReferenceEquals(u, boss)), "Untargetable 보스 제외");
        }

        [Test]
        public void CloseSession_ClearsBossAndRejectsPriorSessionRefs()
        {
            var ctx = NewBattle();
            var boss = BossBody("B");
            Assert.IsTrue(ctx.Field.PlaceBoss(boss, ctx));
            var id = boss.EntityId.Value;
            Assert.AreEqual(BattleOutcome.Defeat, ctx.EvaluateOutcome(0, 1));
            ctx.CloseSession();
            Assert.IsFalse(ctx.Ids.IsActive);
            Assert.IsFalse(ctx.Ids.ValidateEntityReference(id).IsValid);
            Assert.IsNull(ctx.Field.Boss, "FIX-010-01: 세션 종료 후 독립 보스 참조 정리");
        }
    }
}
