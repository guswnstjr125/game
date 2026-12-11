using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>슬롯·소환·희생 (`09`, `13` §2, `01` D-02·D-04·D-15). 기대값은 문서에서 손으로 옮긴다.</summary>
    [Category("Stage1")]
    public class BattleFieldTests
    {
        private static BattleContext NewBattle()
        {
            var ctx = new BattleContext(7);
            ctx.Player = new RuntimePlayer("P", 80, new RuntimeDeck(new RuntimeCard[0], ctx.Random));
            ctx.BeginTurn();
            ctx.Player.ResetCrystalForTurn();
            return ctx;
        }

        /// <summary>소환 요청 후 큐를 처리해 칸에 놓는다.</summary>
        private static void Summon(BattleContext ctx, RuntimeMonster m, SlotPosition? pos)
        {
            ctx.Field.TrySummonAlly(m, pos, ctx);
            ctx.Queue.Process();
        }

        private static RuntimeMonster Mon(string id, int level = 1, bool token = false, bool soulbound = false)
        {
            var m = new RuntimeMonster(id, "NEC_MON_001", 10, 3, 1, null, token) { Level = level };
            if (soulbound) m.Tags.Add("Soulbound");
            return m;
        }

        [Test]
        public void FIELD_AutoPlacement_AllySmallestIndexFirst_EnemyFrontFirst()
        {
            // SAFE-010-08: 기존 Back-first → 최소 번호 빈 칸(Front-first). 근거 RD04-S08 / IMP-010 A안.
            var ctx = NewBattle();
            Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(Mon("A1"), null, ctx));
            ctx.Queue.Process();
            Assert.AreEqual(SlotPosition.Front, ctx.Field.PositionOf(ctx.Allies[0]));
            Summon(ctx, Mon("A2"), null);
            ctx.Queue.Process();
            Assert.AreEqual(SlotPosition.Middle, ctx.Field.PositionOf(ctx.Allies[1]));

            var e = new RuntimeEnemy("E1", "X", 10, 5, 1, false);
            ctx.Field.PlaceEnemy(e, null, ctx);
            Assert.AreEqual(SlotPosition.Front, ctx.Field.PositionOf(e));
        }

        [Test]
        public void DMG_01_NoPositionDefBonus_OnAnySlot()
        {
            // SAFE-010-08: Front DEF+1 → 0. 근거 RD04-S07 / T5-21 / IMP-010 B안.
            var ctx = NewBattle();
            var front = Mon("A1");
            var back = Mon("A2");
            Summon(ctx, front, SlotPosition.Front);
            Summon(ctx, back, SlotPosition.Back);
            Assert.AreEqual(1, front.EffectiveDefense, "DEF 1 + Front 0");
            Assert.AreEqual(1, back.EffectiveDefense);
            Assert.AreEqual(0, front.PositionDefBonus);
            Assert.AreEqual(0, back.PositionDefBonus);
        }

        [Test]
        public void SUM_FullField_MonsterCardRejected()
        {
            // SAFE-010-08: 용량 3→4. 근거 RD04-S01 / IMP-010 A안.
            var ctx = NewBattle();
            for (int i = 0; i < 4; i++) Summon(ctx, Mon("A" + i), null);
            Assert.AreEqual(SummonResult.RejectedFullField, ctx.Field.TrySummonAlly(Mon("A4"), null, ctx));
            Assert.AreEqual(4, ctx.Allies.Count);
        }

        [Test]
        public void SUM_FullField_TokenRejected_NoWaitingReplace()
        {
            // SAFE-010-08: WaitingReplace 기대 → RejectedFullField. 근거 IMP-010 A안(만석 자동 교체 금지).
            // 공통 선택 계약(요청 ID·JU 연속성)은 BattleChoiceTests Discard 경로로 유지.
            var ctx = NewBattle();
            for (int i = 0; i < 4; i++) Summon(ctx, Mon("A" + i), null);
            var token = Mon("T1", token: true);
            Assert.AreEqual(SummonResult.RejectedFullField, ctx.Field.TrySummonAlly(token, null, ctx));
            Assert.AreNotEqual(BattleState.WaitingReplace, ctx.State);
            Assert.AreEqual(4, ctx.Allies.Count);
            Assert.AreEqual(3, ctx.Player.CurrentCrystal, "실패 시 Crystal 미소비");
            Assert.IsFalse(token.EntityId.HasValue);
        }

        [Test]
        public void CORE_02_DeathFreesSlot_NoAutoPull()
        {
            var ctx = NewBattle();
            var front = Mon("A1");
            var middle = Mon("A2");
            Summon(ctx, front, SlotPosition.Front);
            Summon(ctx, middle, SlotPosition.Middle);
            ctx.Queue.EnqueueMain(new DamageAction { Target = front, BaseDamage = 99 });
            ctx.Queue.Process();
            Assert.IsNull(ctx.Field.At(TeamType.Player, SlotPosition.Front));
            Assert.AreEqual(SlotPosition.Middle, ctx.Field.PositionOf(middle), "자동 당김 없음");
            Assert.AreSame(middle, ctx.Field.FrontLine(TeamType.Player), "빈 Front면 Middle이 앞줄");
        }

        // IMP-024A: 레벨 기반 희생 Crystal은 RD08-D06으로 제거되었다. 같은 레벨 케이스로 "공통 Crystal 0"을 확인한다 (T8-14).
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void ECO_01_SacrificeGivesNoCommonCrystal_AnyLevel(int level)
        {
            var ctx = NewBattle();
            var m = Mon("A1", level);
            Summon(ctx, m, null);
            SacrificeTestSupport.SacrificeByEffect(ctx, m);
            Assert.AreEqual(3, ctx.Player.CurrentCrystal, "RD08-D06: 공통 희생 Crystal 없음");
            Assert.IsTrue(m.IsDead);
            Assert.IsNull(ctx.Field.PositionOf(m));
        }

        [Test]
        public void ECO_01_SacrificeCrystalData_GrantsNothing_ShardAndGolem()
        {
            // IMP-024A: 데이터의 SacrificeCrystal(파편 +1, 수정 골렘 +3)은 RD08-D06·§15 #7로 희생 보상이 아니다. 데이터 정리는 RD-18.
            var ctx = NewBattle();
            var shardDef = new CardDefinition { Id = "S1", Type = CardType.Monster, Hp = 5, Atk = 1, SacrificeCrystal = 1 };
            var golemDef = new CardDefinition { Id = "G1", Type = CardType.Monster, Hp = 5, Atk = 1, Level = 2, SacrificeCrystal = 3 };
            var shard = MonsterFactory.FromCard(ctx, shardDef, null);
            var golem = MonsterFactory.FromCard(ctx, golemDef, null);
            Summon(ctx, shard, null);
            Summon(ctx, golem, null);
            SacrificeTestSupport.SacrificeByEffect(ctx, shard);
            SacrificeTestSupport.SacrificeByEffect(ctx, golem);
            Assert.AreEqual(3, ctx.Player.CurrentCrystal);
            Assert.IsTrue(shard.IsDead && golem.IsDead);
        }

        [Test]
        public void ECO_SoulboundAndDuplicateCannotBeSacrificed()
        {
            // RD08-S06·S07: 희생 불가 개체와 한 카드 사용의 중복 선택은 ① 거부, 변화 0
            var ctx = NewBattle();
            var sb = Mon("A1", soulbound: true);
            Summon(ctx, sb, null);
            int crystal = ctx.Player.CurrentCrystal;
            Assert.AreEqual(PlayResult.InvalidTarget, SacrificeTestSupport.SacrificeByBloodRite(ctx, sb));
            Assert.IsFalse(sb.IsDead);

            var m = Mon("A2");
            Summon(ctx, m, null);
            var card = ctx.Player.Deck.Hand[0];
            Assert.AreEqual(PlayResult.InvalidTarget,
                ctx.PlayCard(new CardPlay { Card = card, Target = m, Sacrifices = new[] { m, m } }), "같은 유닛을 두 번 고를 수 없다");
            Assert.IsFalse(m.IsDead);
            Assert.AreSame(card, ctx.Player.Deck.Hand[0], "거부는 카드 이동 없음");
            Assert.AreEqual(crystal + card.Cost, ctx.Player.CurrentCrystal, "거부는 비용 소비 없음");
        }

        [Test]
        public void ECO_SacrificeOnlyInPlayerPhase_BindStillAllowed()
        {
            var ctx = NewBattle();
            var m = Mon("A1");
            Summon(ctx, m, null);
            m.Statuses.Apply(StatusType.Bind, 2, ctx);
            Assert.AreEqual(PlayResult.Ok, SacrificeTestSupport.SacrificeByBloodRite(ctx, m), "Bind여도 희생 가능 (`11` §2)");
            Assert.IsTrue(m.IsDead);

            var m2 = Mon("A2");
            Summon(ctx, m2, null);
            ctx.State = BattleState.EnemyPhase;
            Assert.AreEqual(PlayResult.InvalidPhase, SacrificeTestSupport.SacrificeByBloodRite(ctx, m2));
            Assert.IsFalse(m2.IsDead);
        }

        [Test]
        public void CORE_03_WaveStart_RemovesTokensOnly_KeepsMonsters_ClearsEnemies()
        {
            var ctx = NewBattle();
            var m = Mon("A1");
            var t = Mon("T1", token: true);
            Summon(ctx, m, null);
            Summon(ctx, t, null);
            ctx.Field.PlaceEnemy(new RuntimeEnemy("E1", "X", 10, 5, 1, false), null, ctx);
            m.Statuses.Apply(StatusType.Poison, 3, ctx);
            ctx.StartNextWave();
            CollectionAssert.AreEqual(new[] { m }, ctx.Allies);
            Assert.IsNull(ctx.Field.PositionOf(t));
            Assert.AreEqual(0, ctx.Enemies.Count);
            Assert.AreEqual(3, m.Statuses.Stacks(StatusType.Poison), "상태이상은 Wave 사이 유지 (D-08)");
            Assert.AreEqual(0, ctx.Graveyard.Count, "토큰 제거는 사망이 아니다 (트리거·보상 없음)");
        }

        [Test]
        public void ECO_01_NoFirstSacrificeBonus_AcrossTurns()
        {
            // IMP-024A: 턴 첫 희생 보너스(피의 잔·REL_BOSS_1F, D-04·D-15)와 턴당 희생 수는 RD08-D06·§15 #2로 제거되었다.
            // 기존 "턴마다 첫 희생만 보너스" 검사를 "어느 턴의 어느 희생도 공통 Crystal 없음"으로 바꾼다. 유물 재설계는 RD-17.
            var ctx = NewBattle();
            var ms = new[] { Mon("A1"), Mon("A2"), Mon("A3") };
            foreach (var m in ms) Summon(ctx, m, null);
            foreach (var m in ms) SacrificeTestSupport.SacrificeByEffect(ctx, m);
            Assert.AreEqual(3, ctx.Player.CurrentCrystal);

            ctx.EndTurn();
            ctx.BeginTurn();
            ctx.Player.ResetCrystalForTurn();
            var next = Mon("A4");
            Summon(ctx, next, null);
            SacrificeTestSupport.SacrificeByEffect(ctx, next);
            Assert.AreEqual(3, ctx.Player.CurrentCrystal, "다음 턴 첫 희생도 공통 Crystal 없음");
            Assert.AreEqual(4, ctx.MetaSacrifices);
        }

        [Test]
        public void ECO_SacrificeTargetStaysOnField_UntilSacrificeMainResolves()
        {
            // RD-08 §5.4 ③-a: 희생 Main이 처리될 때까지 대상은 칸에 남는다 (등록만으로 제거하지 않는다)
            var ctx = NewBattle();
            var m = Mon("A1");
            Summon(ctx, m, SlotPosition.Front);
            bool staysOnRegister = false;
            ctx.ExecuteJudgment(new JudgmentInputRecord("EffectSacrifice", m.EntityId), c =>
            {
                c.Queue.EnqueueMain(new SacrificeAction { Target = m });
                staysOnRegister = !m.IsDead && c.Field.PositionOf(m) == SlotPosition.Front;
            }, JudgmentInputKind.System);
            Assert.IsTrue(staysOnRegister);
            Assert.IsTrue(m.IsDead);
        }

        [Test]
        public void ECO_SacrificeTargetKilledFirst_SacrificeSkipped_NoCrystal()
        {
            // RD08-S12: 대상이 먼저 사망하면 희생 Main은 건너뜀 사건만 남긴다. 대체·환불 없음
            var ctx = NewBattle();
            var m = Mon("A1");
            Summon(ctx, m, null);
            var batch = ctx.ExecuteJudgment(new JudgmentInputRecord("EffectSacrifice", m.EntityId), c =>
            {
                c.Queue.EnqueueMain(new DamageAction { Target = m, BaseDamage = 99 });
                c.Queue.EnqueueMain(new SacrificeAction { Target = m });
            }, JudgmentInputKind.System);
            Assert.IsTrue(m.IsDead);
            Assert.AreEqual(3, ctx.Player.CurrentCrystal);
            Assert.AreEqual(0, ctx.MetaSacrifices);
            Assert.IsTrue(System.Linq.Enumerable.Any(batch.Events, e => e.Kind == BattleEventKind.SacrificeSkipped && e.DetailCode == "Dead"));
            Assert.IsFalse(System.Linq.Enumerable.Any(batch.Events, e => e.Kind == BattleEventKind.Sacrificed));
        }

        [Test]
        public void SUM_FullField_ResolveReplaceDoesNothing()
        {
            // SAFE-010-08: 만석 교체 UI 경로 제거. ResolveReplace는 pending이 없어 항상 false.
            var ctx = NewBattle();
            for (int i = 0; i < 4; i++) ctx.Field.TrySummonAlly(Mon("A" + i), null, ctx);
            ctx.Queue.Process();
            var front = ctx.Field.At(TeamType.Player, SlotPosition.Front);
            Assert.IsFalse(ctx.Field.ResolveReplace(front, ctx));
            Assert.IsFalse(front.IsDead);
            Assert.AreEqual(BattleState.PlayerPhase, ctx.State);
        }

        [Test]
        public void SUM_FullField_TokenRejected_EvenInEnemyPhase()
        {
            var ctx = NewBattle();
            for (int i = 0; i < 4; i++) ctx.Field.TrySummonAlly(Mon("A" + i), null, ctx);
            ctx.Queue.Process();
            ctx.State = BattleState.EnemyPhase;
            Assert.AreEqual(SummonResult.RejectedFullField, ctx.Field.TrySummonAlly(Mon("T1", token: true), null, ctx));
            Assert.AreEqual(BattleState.EnemyPhase, ctx.State);
        }

        [Test]
        public void SUM_TwoSummonsBeforeProcess_GetDifferentSlots()
        {
            // SAFE-010-08: Back/Middle → Front/Middle (최소 번호). 근거 RD04-S08.
            var ctx = NewBattle();
            var a = Mon("A1");
            var b = Mon("A2");
            ctx.Field.TrySummonAlly(a, null, ctx);
            ctx.Field.TrySummonAlly(b, null, ctx);
            ctx.Queue.Process();
            Assert.AreEqual(SlotPosition.Front, ctx.Field.PositionOf(a));
            Assert.AreEqual(SlotPosition.Middle, ctx.Field.PositionOf(b));
        }
    }
}
