using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>IMP-010 PM 보완 FIX-010-01~03 (`RD-04` RD04-T01~T03, SAFE-010-04·06).</summary>
    [Category("Stage1")]
    public class Fix010ContractTests
    {
        private static BattleContext NewBattle(int seed = 101)
        {
            var ctx = new BattleContext(seed) { DataVersion = "RD18-V1.0" };
            ctx.Player = new RuntimePlayer("P", 80, new RuntimeDeck(new RuntimeCard[0], ctx.Random));
            ctx.EnemyKits = StageOneEnemies.Create();
            ctx.BeginTurn();
            ctx.Player.ResetCrystalForTurn();
            return ctx;
        }

        private static RuntimeEnemy Boss(string id = "B", int hp = 40) =>
            new RuntimeEnemy(id, "ENE_1F_BOS_001", hp, 8, 1, true);

        private static RuntimeEnemy Minion(string id, int hp = 20) =>
            new RuntimeEnemy(id, "ENE_TEST_IDLE", hp, 0, 0, false);

        private static RuntimeMonster Ally(string id, int hp = 20) =>
            new RuntimeMonster(id, "NEC_MON_001", hp, 0, 0, null, false);

        private static object[] FieldSnapshot(BattleContext ctx) => new object[]
        {
            ctx.Random.ConsumedCount,
            ctx.Ids.NextEntitySequence,
            ctx.Events.NextJuSequence,
            ctx.Events.NextEventSequence,
            ctx.Queue.PendingCount,
            ctx.OccupiedEnemySlotCount,
            ctx.Allies.Count,
            ctx.Enemies.Count,
            ctx.Field.Boss?.UnitId,
            Enumerable.Range(0, BattleField.AllySlotCount)
                .Select(i => ctx.Field.At(TeamType.Player, (SlotPosition)i)?.UnitId).ToArray(),
            Enumerable.Range(0, BattleField.EnemySlotCount)
                .Select(i => ctx.Field.At(TeamType.Enemy, (SlotPosition)i)?.UnitId).ToArray()
        };

        // ---------- FIX-010-01 ----------

        [Test]
        public void FIX010_01_NormalEnd_ClearsBossRefStatusesTriggers_BlocksReregister_PreservesEvents()
        {
            var ctx = NewBattle();
            var sink = new RecordingBattleEventSink();
            ctx.EventSink = sink;
            var boss = Boss("BN", hp: 5);
            Assert.IsTrue(ctx.Field.PlaceBoss(boss, ctx));
            boss.Statuses.Apply(StatusType.Poison, 2, ctx);
            var bossId = boss.EntityId.Value;
            int juBeforeClose;

            var batch = ctx.ExecuteJudgment(
                new JudgmentInputRecord("KillBoss", ctx.Player.EntityId, boss.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction
                {
                    Source = c.Player,
                    Target = boss,
                    BaseDamage = 99,
                    IgnoreDefense = true
                }),
                JudgmentInputKind.Player);
            Assert.AreEqual(BattleOutcome.Victory, ctx.Outcome);
            Assert.AreEqual(JudgmentResultCode.BattleEndedVictory, batch.ResultCode);
            juBeforeClose = ctx.Events.NextJuSequence;
            int evBeforeClose = ctx.Events.NextEventSequence;
            int batchesBefore = sink.BatchCount;

            ctx.EndBattleCleanup();
            Assert.IsTrue(ctx.IsSessionClosed);
            Assert.IsNull(ctx.Field.Boss, "세션 종료 후 독립 보스 필드 참조 정리");
            Assert.AreEqual(0, boss.Statuses.Stacks(StatusType.Poison), "상태이상 정리");
            Assert.IsFalse(ctx.Ids.IsActive);
            Assert.IsFalse(ctx.Ids.ValidateEntityReference(bossId).IsValid);
            Assert.IsFalse(ctx.Field.PlaceBoss(Boss("NEW"), ctx), "종료 후 재등록 차단");
            Assert.AreEqual(BattleOutcome.Victory, ctx.Outcome, "진단 Outcome 보존");
            Assert.AreEqual(juBeforeClose, ctx.Events.NextJuSequence, "최종 JU 순번 보존");
            Assert.AreEqual(evBeforeClose, ctx.Events.NextEventSequence);
            Assert.AreEqual(batchesBefore, sink.BatchCount, "최종 JU 배치 보존");
        }

        [Test]
        public void FIX010_01_EmergencyStop_ClearsBossRef_BlocksReregister_PreservesOutcome()
        {
            var ctx = NewBattle(102);
            var boss = Boss("BE");
            Assert.IsTrue(ctx.Field.PlaceBoss(boss, ctx));
            boss.Statuses.Apply(StatusType.Burn, 3, ctx);
            var id = boss.EntityId.Value;

            ctx.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "d33", null) { TriggerDepth = 33 });
            Assert.IsTrue(ctx.Queue.EmergencyStopped);
            Assert.AreEqual(BattleOutcome.EmergencyStopped, ctx.EvaluateOutcome());
            ctx.CloseSession();

            Assert.IsNull(ctx.Field.Boss);
            Assert.AreEqual(0, boss.Statuses.Stacks(StatusType.Burn));
            Assert.IsFalse(ctx.Ids.ValidateEntityReference(id).IsValid);
            Assert.IsFalse(ctx.Field.PlaceBoss(Boss("BE2"), ctx));
            Assert.AreEqual(BattleOutcome.EmergencyStopped, ctx.Outcome);
            Assert.IsTrue(ctx.Queue.EmergencyStopped);
        }

        // ---------- FIX-010-02 ----------

        [Test]
        public void FIX010_02_TurnFlow_BossActsOnce_StatusTickOnce()
        {
            var ctx = NewBattle(103);
            ctx.BossPatterns = StageOneBosses.Create();
            var ally = Ally("A");
            Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(ally, SlotPosition.Front, ctx));
            ctx.Queue.Process();
            var boss = Boss("BA", hp: 47);
            Assert.IsTrue(ctx.Field.PlaceBoss(boss, ctx));
            Assert.IsTrue(ctx.Field.PlaceEnemy(Minion("M", hp: 30), SlotPosition.Front, ctx));

            boss.Statuses.Apply(StatusType.Poison, 3, ctx);
            int allyHp = ally.CurrentHP;
            int bossHp = boss.CurrentHP;
            // NewBattle이 BeginTurn(PlayerPhase)까지 올린 뒤이므로 공식 라운드 경계로 시작 (FIX-011-01)
            ctx.State = BattleState.TurnEnd;
            ctx.StartPlayerTurn();
            Assert.IsTrue(ctx.Intents.ContainsKey(boss));
            // EnemyOrder에 보스가 한 번만 있는지
            var orderCount = typeof(TurnFlow)
                .GetMethod("EnemyOrder", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
                .Invoke(null, new object[] { ctx }) as System.Collections.IEnumerable;
            Assert.AreEqual(1, orderCount.Cast<RuntimeEnemy>().Count(e => ReferenceEquals(e, boss)));

            ctx.EndPlayerTurn();
            // 단일 공격 1회: ATK 8 − DEF 0 = 8 (아군 ATK 0)
            Assert.AreEqual(allyHp - 8, ally.CurrentHP, "보스 기본 공격 1회만");
            // Poison 스택은 유지(D-08). 틱 피해는 스택만큼 1회만 (이중 LivingUnits면 −6).
            Assert.AreEqual(3, boss.Statuses.Stacks(StatusType.Poison));
            Assert.AreEqual(bossHp - 3, boss.CurrentHP, "독 틱 피해 1회만 (SAFE-010-04)");
        }

        [Test]
        public void FINAL010_01_BossBasicAttack_PlayerOnly_WhenZeroLivingAllies()
        {
            // RD04-T03 / PM-02: 살아 있는 아군 0일 때만 플레이어. Untargetable 생존도 플레이어 불가.
            var ctx = NewBattle(104);
            Assert.IsTrue(ctx.Field.PlaceBoss(Boss("B0"), ctx));

            Assert.AreSame(ctx.Player, EnemyAi.BossBasicAttackTarget(ctx, "Front"), "아군 0 → 플레이어");
            // 일반 적 AI는 기존대로 아군 0 → 플레이어 (변경 없음)
            Assert.AreSame(ctx.Player, EnemyAi.SingleTarget(ctx, "Front"));

            var ghost = Ally("U");
            Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(ghost, SlotPosition.Front, ctx));
            ctx.Queue.Process();
            ghost.Flags.Untargetable = true;
            Assert.IsFalse(ghost.IsTargetable);
            Assert.IsNull(EnemyAi.BossBasicAttackTarget(ctx, "Front"),
                "RD04-T03: 살아 있는 Untargetable 아군 → 플레이어 전환 금지(대상 없음)");
            // 일반 적·하수인은 F30: 대상 가능 아군 없으면 플레이어 가능
            Assert.AreSame(ctx.Player, EnemyAi.SingleTarget(ctx, "Front"), "일반 적 AI 유지");

            ghost.Flags.Untargetable = false;
            Assert.AreSame(ghost, EnemyAi.BossBasicAttackTarget(ctx, "Front"), "대상 가능 아군 → 아군");
        }

        [Test]
        public void FINAL010_02_DuplicateAllySummon_NoSideEffects()
        {
            var ctx = NewBattle(108);
            var a = Ally("DUP");
            Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(a, SlotPosition.Front, ctx));
            // 큐 처리 전 동일 개체 재요청
            var beforePending = FieldSnapshot(ctx);
            Assert.AreEqual(SummonResult.RejectedOccupied,
                ctx.Field.TrySummonAlly(a, SlotPosition.Middle, ctx), "대기 중 동일 개체 재요청");
            CollectionAssert.AreEqual(beforePending, FieldSnapshot(ctx));
            Assert.AreEqual(1, ctx.Queue.PendingCount);

            ctx.Queue.Process();
            Assert.AreEqual(SlotPosition.Front, ctx.Field.PositionOf(a));
            var beforePlaced = FieldSnapshot(ctx);
            Assert.AreEqual(SummonResult.RejectedOccupied,
                ctx.Field.TrySummonAlly(a, SlotPosition.Middle, ctx), "배치된 개체 빈 칸 재배치");
            CollectionAssert.AreEqual(beforePlaced, FieldSnapshot(ctx));

            // 이전 세션 개체 재사용
            ctx.CloseSession();
            Assert.IsTrue(a.EntityId.HasValue, "종료 후에도 진단용 EntityId 보존");
            var ctx2 = NewBattle(109);
            var beforeStale = FieldSnapshot(ctx2);
            Assert.AreEqual(SummonResult.RejectedOccupied,
                ctx2.Field.TrySummonAlly(a, null, ctx2), "이전 세션 EntityId 재사용 거부");
            CollectionAssert.AreEqual(beforeStale, FieldSnapshot(ctx2));
            Assert.AreEqual(0, ctx2.Allies.Count);
            Assert.IsFalse(ctx2.Ids.ValidateEntityReference(a.EntityId.Value).IsValid);
        }

        // ---------- FIX-010-03 ----------

        [Test]
        public void FIX010_03_FailureBoundaries_DoNotConsumeRngIdEventsOrMutateField()
        {
            var ctx = NewBattle(105);
            for (int i = 0; i < 4; i++)
            {
                Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(Ally("A" + i), null, ctx));
                ctx.Queue.Process();
            }
            for (int i = 0; i < 4; i++)
                Assert.IsTrue(ctx.Field.PlaceEnemy(Minion("E" + i), null, ctx));

            var before = FieldSnapshot(ctx);
            var token = new RuntimeMonster("TOK", "TOK", 4, 1, 0, null, true);
            Assert.AreEqual(SummonResult.RejectedFullField, ctx.Field.TrySummonAlly(token, null, ctx));
            Assert.AreEqual(SummonResult.RejectedOccupied,
                ctx.Field.TrySummonAlly(Ally("DUP"), SlotPosition.Front, ctx));
            Assert.AreEqual(SummonResult.InvalidPosition,
                ctx.Field.TrySummonAlly(Ally("X"), SlotPosition.Extra2, ctx));
            Assert.IsFalse(ctx.Field.PlaceEnemy(Minion("E5"), null, ctx));
            Assert.IsFalse(ctx.Field.PlaceEnemy(Minion("EX"), SlotPosition.Extra2, ctx));
            var existing = ctx.Enemies[0];
            Assert.IsFalse(ctx.Field.PlaceEnemy(existing, null, ctx), "동일 개체 중복 배치 거부");

            CollectionAssert.AreEqual(before, FieldSnapshot(ctx), "실패 경계 무변경");
            Assert.IsFalse(token.EntityId.HasValue);
        }

        [Test]
        public void FIX010_03_ClosedSessionAndDuplicateBoss_NoSideEffects()
        {
            var ctx = NewBattle(106);
            var boss = Boss("B1");
            Assert.IsTrue(ctx.Field.PlaceBoss(boss, ctx));
            var beforeDup = FieldSnapshot(ctx);
            Assert.IsFalse(ctx.Field.PlaceBoss(Boss("B2"), ctx));
            Assert.IsFalse(ctx.Field.PlaceBoss(boss, ctx), "동일 보스 재등록 거부");
            CollectionAssert.AreEqual(beforeDup, FieldSnapshot(ctx));

            Assert.AreEqual(BattleOutcome.Defeat, ctx.EvaluateOutcome(0, 1));
            ctx.CloseSession();
            var afterClose = FieldSnapshot(ctx);
            Assert.IsFalse(ctx.Field.PlaceBoss(Boss("B3"), ctx));
            Assert.IsFalse(ctx.Field.PlaceEnemy(Minion("Z"), null, ctx));
            CollectionAssert.AreEqual(afterClose, FieldSnapshot(ctx));
        }

        [Test]
        public void FIX010_03_CommonChoiceContract_StillWorks_AfterFullFieldReject()
        {
            // IMP-072 공통 선택: 만석 교체 제거 후에도 RequestChoice/Stale 거부 유지
            var ctx = NewBattle(107);
            for (int i = 0; i < 4; i++)
            {
                Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(Ally("A" + i), null, ctx));
                ctx.Queue.Process();
            }
            Assert.AreEqual(SummonResult.RejectedFullField,
                ctx.Field.TrySummonAlly(new RuntimeMonster("T", "TOK", 4, 1, 0, null, true), null, ctx));
            Assert.IsNull(ctx.ActiveChoice);

            int applied = 0;
            var batch = ctx.ExecuteJudgment(
                new JudgmentInputRecord("ChoiceAfterFullReject"),
                c => Assert.IsTrue(c.RequestChoice<int>(n => n == 3, (_, n) => applied += n)),
                JudgmentInputKind.Player);
            Assert.AreEqual(JudgmentResultCode.AwaitChoice, batch.ResultCode);
            var req = ctx.ActiveChoice;
            Assert.NotNull(req);
            Assert.AreEqual(ChoiceSubmissionStatus.InvalidSelection, ctx.SubmitChoice(req.Id, 1).Status);
            Assert.AreEqual(ChoiceSubmissionStatus.Accepted, ctx.SubmitChoice(req.Id, 3).Status);
            Assert.AreEqual(3, applied);
            Assert.AreEqual(ChoiceSubmissionStatus.StaleRequest, ctx.SubmitChoice(req.Id, 3).Status);
        }
    }
}
