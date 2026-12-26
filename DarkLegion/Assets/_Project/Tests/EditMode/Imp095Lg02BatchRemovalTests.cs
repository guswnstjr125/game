using System;
using System.Linq;
using System.Reflection;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-095 LG-02 (레거시 일괄 공격·방어, 희생·융합 버튼, 만석 교체 대기 제거) 집중 검증.
    /// 공식 대체 경로(개별 공격, 전체 자동 공격, 턴 종료 분리, Extra1 4번째 아군 슬롯, DefaultAllyTarget)의 보존을 확인한다.
    /// </summary>
    public sealed class Imp095Lg02BatchRemovalTests
    {
        const BindingFlags AnyMember = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

        [Test]
        public void Lg02_RemovedCoreAndSessionSymbols_HaveZeroExecutableDefinitions()
        {
            // TurnFlow: ResolveLegacyBatch, DefendShieldBase, legacyBatch 오버로드 제거
            Assert.IsNull(typeof(TurnFlow).GetMethod("ResolveLegacyBatch", AnyMember));
            Assert.IsNull(typeof(TurnFlow).GetField("DefendShieldBase", AnyMember));
            var endTurnMethods = typeof(TurnFlow).GetMethods(AnyMember).Where(m => m.Name == "EndPlayerTurn").ToArray();
            Assert.AreEqual(1, endTurnMethods.Length);
            Assert.AreEqual(1, endTurnMethods[0].GetParameters().Length);
            Assert.AreEqual(typeof(BattleContext), endTurnMethods[0].GetParameters()[0].ParameterType);

            // BattleContext / RuntimeMonster: 일괄 공격·방어 명령 제거
            Assert.IsNull(typeof(BattleContext).GetMethod("BatchAttackTarget", AnyMember));
            Assert.IsNull(typeof(BattleContext).GetMethod("SetCommand", AnyMember));
            Assert.IsNull(typeof(BattleContext).GetMethod("SetAttackTarget", AnyMember));
            Assert.IsNull(typeof(BattleContext).GetMethod("EndPlayerTurnOnly", AnyMember));
            Assert.IsNull(typeof(RuntimeMonster).GetProperty("Command", AnyMember));
            Assert.IsNull(typeof(RuntimeMonster).GetProperty("AttackTarget", AnyMember));
            Assert.IsNull(typeof(BattleContext).Assembly.GetType("DarkLegion.Core.UnitCommand"));

            // BattleField / BattleState / SummonResult: 만석 교체 대기 제거
            Assert.IsNull(typeof(BattleField).GetMethod("ResolveReplace", AnyMember));
            Assert.IsNull(typeof(BattleField).GetField("_pendingToken", AnyMember));
            Assert.IsFalse(Enum.IsDefined(typeof(BattleState), "WaitingReplace"));
            Assert.IsFalse(Enum.IsDefined(typeof(SummonResult), "WaitingReplace"));

            // BattleScreenSession / BattleScreenInput / BattleChoiceMode / SlotView / Snapshot: 레거시 명령·희생·융합·교체 제거
            Assert.IsNull(typeof(BattleScreenSession).GetMethod("ToggleCommand", AnyMember));
            Assert.IsNull(typeof(BattleScreenSession).GetMethod("TrySetAttackTarget", AnyMember));
            Assert.IsNull(typeof(BattleScreenSession).GetMethod("TrySacrifice", AnyMember));
            Assert.IsNull(typeof(BattleScreenSession).GetMethod("SacrificeGain", AnyMember));
            Assert.IsNull(typeof(BattleScreenSession).GetMethod("PreviewFusion", AnyMember));
            Assert.IsNull(typeof(BattleScreenSession).GetMethod("TryFuse", AnyMember));
            Assert.IsNull(typeof(BattleScreenSession).GetMethod("TryReplace", AnyMember));
            Assert.IsNull(typeof(BattleScreenRules).GetMethod("CommandLabel", AnyMember));
            Assert.IsNull(typeof(BattleContext).Assembly.GetType("DarkLegion.Core.FusionPreview"));
            foreach (var removed in new[] { "Sacrifice", "Fusion", "ToggleCommand", "SetAttackTarget", "ChooseReplace" })
                Assert.IsFalse(Enum.IsDefined(typeof(BattleScreenInput), removed), removed);
            Assert.IsFalse(Enum.IsDefined(typeof(BattleChoiceMode), "Replace"));
            Assert.IsNull(typeof(SlotView).GetField("Command", AnyMember));
            Assert.IsNull(typeof(SlotView).GetField("CommandLabel", AnyMember));
            Assert.IsNull(typeof(SlotView).GetField("AttackTargetId", AnyMember));
            Assert.IsNull(typeof(SlotView).GetField("Selectable", AnyMember));
            Assert.IsNull(typeof(BattleScreenSnapshot).GetField("FusionEnabled", AnyMember));
            Assert.IsNull(typeof(BattleScreenSnapshot).GetField("SacrificeEnabled", AnyMember));
            Assert.IsNull(typeof(BattleScreenSnapshot).GetField("WaitingReplace", AnyMember));
        }

        [TestCase("NEC", "RD15_C_NEC_SM01")]
        [TestCase("ELE", "RD15_C_ELE_SM01")]
        [TestCase("BEA", "RD15_C_BEA_SM01")]
        [TestCase("HOL", "RD15_C_HOL_SM01")]
        public void Lg02_OfficialBattle_EndTurnGeneratesZeroAllyAttacksAndZeroDefendShield_AllFourClasses(string classId, string monsterId)
        {
            var session = OfficialBattleFixture.Open("ENC.F1.N3", classId, 41);
            var ctx = session.Context;
            // D13: Extra1 포함 4개 아군 슬롯 모두 소환 가능 확인
            for (int i = 0; i < BattleField.AllySlotCount; i++)
            {
                var card = OfficialBattleFixture.Give(session, monsterId);
                ctx.Player.CurrentCrystal = 10;
                var flow = session.BeginCard(card.InstanceId);
                Assert.IsNotNull(flow);
                Assert.IsTrue(session.TryPlay(flow));
            }
            Assert.AreEqual(4, ctx.Allies.Count(a => !a.IsDead));
            Assert.IsNotNull(ctx.Field.At(TeamType.Player, SlotPosition.Extra1), "D13: 4번째 아군 슬롯(Extra1) 보존");

            // 1라운드 종료 후 2라운드에서 모든 아군이 공격 가능 상태가 됨
            Assert.IsTrue(session.TryEndTurn());
            Assert.Greater(session.Capture().AttacksLeft, 0);

            var sink = new RecordingBattleEventSink();
            ctx.EventSink = sink;
            var enemyHpBefore = ctx.Enemies.Where(e => !e.IsDead).ToDictionary(e => e.UnitId, e => e.CurrentHP);

            Assert.IsTrue(session.TryEndTurn());

            var events = sink.SnapshotAllEvents();
            var allyIds = ctx.Allies.Select(a => a.EntityId).ToHashSet();
            Assert.IsEmpty(events.Where(e => e.Kind == BattleEventKind.ActionExecuted && e.Source == BattleEventSource.DirectAttack && allyIds.Contains(e.ActorEntityId)),
                "턴 종료에서 아군 직접 공격이 생성되면 안 된다 (DC-BTL-03)");
            Assert.IsEmpty(events.Where(e => e.Kind == BattleEventKind.StatusChanged && e.DetailCode == "Shield" && e.Source == BattleEventSource.System && allyIds.Contains(e.TargetEntityId)),
                "턴 종료에서 레거시 방어 보호막이 생성되면 안 된다 (LG-02)");
            foreach (var ally in ctx.Allies.Where(a => !a.IsDead))
                Assert.AreEqual(0, ally.AttacksConsumedThisTurn);
            foreach (var enemy in ctx.Enemies.Where(e => !e.IsDead))
                Assert.LessOrEqual(enemy.CurrentHP, enemyHpBefore[enemy.UnitId]);
        }

        [Test]
        public void Lg02_Extra1FourthSlot_CanIndividualAttackAndAutoAttack_AndDefaultAllyTargetPreserved()
        {
            var session = OfficialBattleFixture.Open("ENC.F1.N3", "NEC", 77);
            var ctx = session.Context;
            for (int i = 0; i < BattleField.AllySlotCount; i++)
            {
                var card = OfficialBattleFixture.Give(session, "RD15_C_NEC_SM01");
                ctx.Player.CurrentCrystal = 10;
                Assert.IsTrue(session.TryPlay(session.BeginCard(card.InstanceId)));
            }
            var extra1Ally = ctx.Field.At(TeamType.Player, SlotPosition.Extra1) as RuntimeMonster;
            Assert.IsNotNull(extra1Ally, "D13: Extra1 슬롯 배치");

            // 2라운드: Extra1 아군 개별 공격 가능 + DefaultAllyTarget 보존 확인
            Assert.IsTrue(session.TryEndTurn());
            var defaultTarget = TurnFlow.DefaultAllyTarget(ctx);
            Assert.IsNotNull(defaultTarget);
            int hpBefore = defaultTarget.CurrentHP;
            Assert.IsTrue(session.TryAttack(extra1Ally.UnitId, defaultTarget.UnitId));
            Assert.Less(defaultTarget.CurrentHP, hpBefore);
            Assert.AreEqual(1, extra1Ally.AttacksConsumedThisTurn);

            // 3라운드: 전체 자동 공격도 Extra1 아군을 포함해 실행한다
            Assert.IsTrue(session.TryEndTurn());
            bool extra1Attacked = false;
            string prev = null;
            for (int guard = 0; guard < 10; guard++)
            {
                var step = session.StepAutoAttack(prev);
                if (step.Stop != AutoAttackStop.None) break;
                if (ReferenceEquals(step.Attacker, extra1Ally)) extra1Attacked = true;
                prev = step.Attacker.UnitId;
            }
            Assert.IsTrue(extra1Attacked, "D13: 전체 자동 공격이 Extra1 4번째 아군 슬롯을 포함해 실행");
        }
    }
}
