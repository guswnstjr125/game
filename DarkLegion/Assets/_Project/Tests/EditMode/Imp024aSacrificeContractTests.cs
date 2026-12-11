using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-024A NEC 희생 및 사망 효과 계약 (`RD-08` §5·§6·§13, T8-01·02·03·04·06·07·08·09·10·12·13·14·20·41).
    /// 희생은 카드 사용 JU 안의 희생 Main으로만 일어나며(RD08-S01), 공통 희생 Crystal은 없다(RD08-D06).
    /// </summary>
    [Category("IMP-024A")]
    public class Imp024aSacrificeContractTests
    {
        private const string RequiredSacrificeMonster = "NEC_TEST_SAC_MON";
        private const string RequiredTwoSacrificeMonster = "NEC_TEST_SAC2_MON";
        private const string ExhaustMonster = "NEC_TEST_EXHAUST_MON";
        private const string ForeignSacrificeMonster = "ELE_TEST_SAC_MON";

        private BattleContext _ctx;
        private RecordingSink _sink;
        private int _nextId;

        [SetUp]
        public void SetUp()
        {
            _ctx = new BattleContext(31);
            _ctx.Cards = StageOneCards.Create();
            // 필수 희생 조건 몬스터 카드 (U08-1). 현재 콘텐츠에 없으므로 계약 검증용 정의만 둔다 (콘텐츠는 RD-15·IMP-039).
            _ctx.Cards.Add(new CardDefinition { Id = RequiredSacrificeMonster, Class = "NEC", Type = CardType.Monster, Cost = 1, Hp = 7, Atk = 2, SacrificeMin = 1, SacrificeMax = 2 });
            _ctx.Cards.Add(new CardDefinition { Id = RequiredTwoSacrificeMonster, Class = "NEC", Type = CardType.Monster, Cost = 1, Hp = 7, Atk = 2, SacrificeMin = 2, SacrificeMax = 2 });
            _ctx.Cards.Add(new CardDefinition { Id = ExhaustMonster, Class = "NEC", Type = CardType.Monster, Cost = 1, Hp = 5, Atk = 1, Exhaust = true });
            _ctx.Cards.Add(new CardDefinition { Id = ForeignSacrificeMonster, Class = "ELE", Type = CardType.Monster, Cost = 1, Hp = 5, Atk = 1, SacrificeMin = 1, SacrificeMax = 1 });
            _ctx.Player = new RuntimePlayer("P", 80, new RuntimeDeck(new RuntimeCard[0], _ctx.Random));
            _ctx.BeginTurn();
            _ctx.Player.ResetCrystalForTurn();
            _sink = new RecordingSink();
            _ctx.Events.Sink = _sink;
        }

        private RuntimeCard InHand(string cardId)
        {
            var card = _ctx.Cards.Get(cardId).CreateCard(++_nextId, false);
            Assert.IsTrue(_ctx.Player.Deck.AddToHand(card));
            return card;
        }

        private RuntimeMonster Ally(string cardId, SlotPosition pos)
        {
            var card = InHand(cardId);
            _ctx.Player.CurrentCrystal += card.Cost;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(card, null, pos), cardId);
            return (RuntimeMonster)_ctx.Field.At(TeamType.Player, pos);
        }

        private RuntimeMonster[] FillField() => new[]
        {
            Ally("NEC_MON_001", SlotPosition.Front), Ally("NEC_MON_001", SlotPosition.Middle),
            Ally("NEC_MON_001", SlotPosition.Back), Ally("NEC_MON_001", SlotPosition.Extra1)
        };

        private JudgmentEventBatch Last => _sink.Batches[_sink.Batches.Count - 1];

        private static int IndexOf(JudgmentEventBatch batch, BattleEventKind kind, System.Func<BattleEventRecord, bool> where = null)
        {
            for (int i = 0; i < batch.Events.Count; i++)
                if (batch.Events[i].Kind == kind && (where == null || where(batch.Events[i]))) return i;
            return -1;
        }

        // ---------- T8-01: 비용 → 희생 → 보상 ----------

        [Test]
        public void T8_01_RequiredSacrificeSkill_CostThenSacrificeThenReward_OtherAllyUntouched()
        {
            var victim = Ally("NEC_MON_001", SlotPosition.Front);
            var other = Ally("NEC_MON_001", SlotPosition.Middle);
            var rite = InHand("NEC_ACT_001");
            Assert.AreEqual(3, _ctx.Player.CurrentCrystal);

            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(rite, victim));

            var batch = Last;
            int cost = IndexOf(batch, BattleEventKind.CrystalChanged);
            int sacrificed = IndexOf(batch, BattleEventKind.Sacrificed);
            int died = IndexOf(batch, BattleEventKind.UnitDied, e => e.TargetEntityId == batch.Events[sacrificed].TargetEntityId);
            Assert.That(cost, Is.GreaterThanOrEqualTo(0));
            Assert.That(sacrificed, Is.GreaterThan(cost), "비용 → 희생");
            Assert.That(died, Is.GreaterThan(sacrificed), "희생 사건이 사망 확정의 원인이다");
            Assert.AreEqual(batch.Events[sacrificed].Sequence, batch.Events[died].CauseSequence);
            Assert.AreEqual(rite.InstanceId, batch.Events[sacrificed].CardInstanceId, "희생시킨 카드");
            Assert.AreEqual(1, batch.Events.Count(e => e.Kind == BattleEventKind.Sacrificed));
            Assert.IsTrue(victim.IsDead);
            Assert.IsFalse(other.IsDead);
            Assert.AreEqual(3 - 1 + 1, _ctx.Player.CurrentCrystal, "비용 1, 카드 보상 +1, 공통 희생 Crystal 없음 (T8-14)");
            Assert.AreEqual(CardZone.ExhaustPile, rite.Zone);
            Assert.AreEqual(CardZone.DiscardPile, victim.SourceCard.Zone, "희생된 몬스터 카드 → 버린 더미 (RD08-D07)");
            Assert.AreEqual(1, _ctx.MetaSacrifices);
            Assert.AreEqual(0, _ctx.Field.ReservedAllySlotCount);
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(batch).IsValid);
        }

        // ---------- T8-02·T8-03: ① 거부·조회는 변화 0 ----------

        [Test]
        public void T8_02_T8_03_TooFewValidTargets_RejectedWithZeroChange()
        {
            var only = Ally("NEC_MON_001", SlotPosition.Front);
            var card = InHand(RequiredTwoSacrificeMonster);
            int crystal = _ctx.Player.CurrentCrystal;
            long rng = _ctx.Random.ConsumedCount;
            int nextEvent = _ctx.Events.NextEventSequence;
            int nextJu = _ctx.Events.NextJuSequence;
            int batches = _sink.Batches.Count;

            Assert.AreEqual(PlayResult.InvalidTarget,
                _ctx.PlayCard(new CardPlay { Card = card, Sacrifices = new[] { only } }), "최소 2, 유효 1 → ① 거부");
            Assert.AreEqual(PlayResult.InvalidTarget,
                _ctx.PlayCard(new CardPlay { Card = card, Sacrifices = new[] { only, only } }), "같은 개체 두 번 → ① 거부 (S07)");
            Assert.AreEqual(PlayResult.InvalidTarget,
                _ctx.PlayCard(new CardPlay { Card = card, Sacrifices = new RuntimeMonster[0] }), "희생 조건 미충족");

            Assert.AreEqual(crystal, _ctx.Player.CurrentCrystal, "비용 그대로");
            Assert.AreEqual(CardZone.Hand, card.Zone, "카드 그대로");
            Assert.IsFalse(only.IsDead);
            Assert.AreEqual(SlotPosition.Front, _ctx.Field.PositionOf(only));
            Assert.AreEqual(rng, _ctx.Random.ConsumedCount, "난수 소비 0 (J05)");
            Assert.AreEqual(nextEvent, _ctx.Events.NextEventSequence, "사건 0");
            Assert.AreEqual(nextJu, _ctx.Events.NextJuSequence, "JU 없음");
            Assert.AreEqual(batches, _sink.Batches.Count);
            Assert.AreEqual(0, _ctx.Field.ReservedAllySlotCount);
        }

        [Test]
        public void InvalidTargets_EnemyDeadOrNonSacrificeCard_Rejected()
        {
            var enemy = new RuntimeEnemy("E1", "ENE_TEST", 10, 1, 0, false);
            Assert.IsTrue(_ctx.Field.PlaceEnemy(enemy, SlotPosition.Front, _ctx));
            var ally = Ally("NEC_MON_001", SlotPosition.Front);
            var rite = InHand("NEC_ACT_001");
            Assert.AreEqual(PlayResult.InvalidTarget, _ctx.PlayCard(rite, enemy), "적은 희생 대상이 아니다 (S05)");

            var plain = InHand("NEC_MON_001");
            Assert.AreEqual(PlayResult.InvalidTarget,
                _ctx.PlayCard(new CardPlay { Card = plain, Position = SlotPosition.Middle, Sacrifices = new[] { ally } }), "희생 수가 없는 카드는 희생을 고를 수 없다");

            var foreign = InHand(ForeignSacrificeMonster);
            Assert.AreEqual(PlayResult.InvalidDefinition,
                _ctx.PlayCard(new CardPlay { Card = foreign, Position = SlotPosition.Middle, Sacrifices = new[] { ally } }), "NEC·NEU만 희생 권한 (RD08-P02·S04)");
            Assert.IsFalse(ally.IsDead);
            Assert.AreEqual(3, _ctx.Player.CurrentCrystal);
        }

        [Test]
        public void SelectedTargetMustMatchSacrifice_AndFullFieldRejectsStrayTargetOrPosition()
        {
            var allies = FillField();
            var rite = InHand("NEC_ACT_001");
            _ctx.Player.CurrentCrystal = 3;
            Assert.AreEqual(PlayResult.InvalidTarget,
                _ctx.PlayCard(new CardPlay { Card = rite, Target = allies[0], Sacrifices = new[] { allies[1] } }), "검사 대상과 희생 대상 불일치");

            var enemy = new RuntimeEnemy("E1", "ENE_TEST", 10, 1, 0, false);
            Assert.IsTrue(_ctx.Field.PlaceEnemy(enemy, SlotPosition.Front, _ctx));
            var card = InHand(RequiredSacrificeMonster);
            Assert.AreEqual(PlayResult.InvalidTarget,
                _ctx.PlayCard(new CardPlay { Card = card, Target = enemy, Sacrifices = new[] { allies[0] } }), "만석 경로도 대상 규칙 검사");
            Assert.AreEqual(PlayResult.InvalidTarget,
                _ctx.PlayCard(new CardPlay { Card = card, Position = SlotPosition.Front, Sacrifices = new[] { allies[0] } }), "만석 경로는 칸 지정 없음");
            Assert.IsTrue(allies.All(a => !a.IsDead));
            Assert.AreEqual(3, _ctx.Player.CurrentCrystal);
            Assert.AreEqual(0, _ctx.Field.ReservedAllySlotCount);
        }

        [Test]
        public void SacrificeMain_RevalidatesSoulbound_Skips()
        {
            var victim = Ally("NEC_MON_001", SlotPosition.Front);
            var batch = _ctx.ExecuteJudgment(new JudgmentInputRecord("SoulboundMidJu"), c =>
            {
                c.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "Bind", _ => victim.Tags.Add("Soulbound")));
                c.Queue.EnqueueMain(new SacrificeAction { Target = victim });
            }, JudgmentInputKind.System);
            Assert.IsFalse(victim.IsDead, "희생 불가가 된 대상은 희생 Main 재검증에서 건너뛴다 (③-a)");
            Assert.AreEqual("Soulbound", batch.Events.Single(e => e.Kind == BattleEventKind.SacrificeSkipped).DetailCode);
        }

        // ---------- T8-04: 만석 필수 희생 몬스터 카드 ----------

        [Test]
        public void T8_04_FullField_RequiredSacrificeMonster_ReservesSacrificedSlot_SummonsThere()
        {
            var allies = FillField();
            var victim = allies[1];
            var card = InHand(RequiredSacrificeMonster);
            _ctx.Player.CurrentCrystal = 1;

            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay { Card = card, Sacrifices = new[] { victim } }));

            var batch = Last;
            int sacrificed = IndexOf(batch, BattleEventKind.Sacrificed);
            int released = IndexOf(batch, BattleEventKind.SlotReleased);
            int reserved = IndexOf(batch, BattleEventKind.AllySummonSlotReserved);
            int moved = IndexOf(batch, BattleEventKind.CardMoved, e => e.CardInstanceId == victim.SourceCard.InstanceId);
            int consumed = IndexOf(batch, BattleEventKind.AllySummonSlotConsumed);
            int summoned = IndexOf(batch, BattleEventKind.UnitSummoned);
            Assert.That(new[] { sacrificed, released, reserved, moved, consumed, summoned }, Is.Ordered.And.All.GreaterThanOrEqualTo(0),
                "희생 → 칸 해제 → 첫 실제 희생 칸 예약 → 희생 카드 이동 → 예약 소비 → 소환");
            Assert.AreEqual("Middle", batch.Events[reserved].DetailCode);
            Assert.AreEqual(card.InstanceId, batch.Events[reserved].CardInstanceId);

            var summonedUnit = (RuntimeMonster)_ctx.Field.At(TeamType.Player, SlotPosition.Middle);
            Assert.AreEqual(RequiredSacrificeMonster, summonedUnit.DataId);
            Assert.AreSame(card, summonedUnit.SourceCard);
            Assert.AreEqual(CardZone.OnField, card.Zone, "사용 중 → 전장 연결 1회");
            Assert.AreEqual(0, _ctx.Player.CurrentCrystal);
            Assert.AreEqual(0, _ctx.Field.ReservedAllySlotCount, "정착 시 예약 0");
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(batch).IsValid);
        }

        [Test]
        public void T8_04_FreeSlot_RequiredSacrificeMonster_ReservesFirstFreeSlotAtUse()
        {
            var front = Ally("NEC_MON_001", SlotPosition.Front);
            var card = InHand(RequiredSacrificeMonster);
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay { Card = card, Sacrifices = new[] { front } }));

            var batch = Last;
            int reserved = IndexOf(batch, BattleEventKind.AllySummonSlotReserved);
            Assert.That(reserved, Is.LessThan(IndexOf(batch, BattleEventKind.Sacrificed)), "빈 칸이 있으면 ②에서 예약");
            Assert.AreEqual("Middle", batch.Events[reserved].DetailCode, "RD-04 순서의 첫 빈 칸");
            Assert.AreEqual(RequiredSacrificeMonster, _ctx.Field.At(TeamType.Player, SlotPosition.Middle).DataId);
            Assert.IsNull(_ctx.Field.At(TeamType.Player, SlotPosition.Front), "희생 칸은 예약하지 않는다 (카드 하나에 슬롯 하나)");
            Assert.AreEqual(0, _ctx.Field.ReservedAllySlotCount);
        }

        [Test]
        public void T8_05_Boundary_FullField_OptionalSacrificeMonster_Rejected()
        {
            var allies = FillField();
            var priest = InHand("NEC_MON_007");
            _ctx.Player.CurrentCrystal = 3;
            Assert.AreEqual(PlayResult.FieldFull, _ctx.PlayCard(priest, allies[0]), "최소 0 선택 희생 몬스터는 만석에서 ① 거부 (S14)");
            Assert.IsFalse(allies[0].IsDead);
            Assert.AreEqual(3, _ctx.Player.CurrentCrystal);
            Assert.AreEqual(CardZone.Hand, priest.Zone);
        }

        // ---------- T8-06: 뒤 대상 선사망 → 건너뜀, 실제 희생 수 1 ----------

        [Test]
        public void T8_06_FirstSacrificeDeathEffectKillsSecond_SecondSkipped_ActualCountOne()
        {
            var allies = FillField();
            var first = allies[0];
            var second = allies[2];
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, first, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "KillSecond", x =>
                    x.Queue.EnqueueTrigger(new DamageAction { Target = second, BaseDamage = 999, IgnoreDefense = true, IgnoreShield = true })));
            var card = InHand(RequiredSacrificeMonster);
            _ctx.Player.CurrentCrystal = 1;

            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay { Card = card, Sacrifices = new[] { first, second } }));

            var batch = Last;
            Assert.AreEqual(1, batch.Events.Count(e => e.Kind == BattleEventKind.Sacrificed), "실제 희생 수 1");
            var skip = batch.Events.Single(e => e.Kind == BattleEventKind.SacrificeSkipped);
            Assert.AreEqual("Dead", skip.DetailCode);
            Assert.AreEqual(1, batch.Events.Count(e => e.Kind == BattleEventKind.AllySummonSlotReserved));
            Assert.AreEqual("Front", batch.Events.Single(e => e.Kind == BattleEventKind.AllySummonSlotReserved).DetailCode, "첫 실제 희생 칸");
            Assert.AreEqual(RequiredSacrificeMonster, _ctx.Field.At(TeamType.Player, SlotPosition.Front).DataId);
            Assert.IsNull(_ctx.Field.At(TeamType.Player, SlotPosition.Back), "두 번째 칸은 예약하지 않는다");
            Assert.AreEqual(1, _ctx.MetaSacrifices);
            Assert.AreEqual(0, _ctx.Player.CurrentCrystal, "환불 없음");
            Assert.AreEqual(0, _ctx.Field.ReservedAllySlotCount);
        }

        // ---------- T8-07: 사망 효과의 토큰은 예약 칸을 쓰지 못한다 ----------

        [TestCase(true, 0)]
        [TestCase(false, 1)]
        public void T8_07_DeathEffectTokens_CannotUseReservedSlot(bool fullField, int expectedTokens)
        {
            RuntimeMonster victim;
            if (fullField) victim = FillField()[0];
            else
            {
                victim = Ally("NEC_MON_001", SlotPosition.Front);
                Ally("NEC_MON_001", SlotPosition.Middle);
                Ally("NEC_MON_001", SlotPosition.Back);
            }
            var tokens = new List<SummonResult>();
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, victim, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "TwoTokens", x =>
                {
                    for (int i = 0; i < 2; i++) tokens.Add(x.Field.TrySummonAlly(MonsterFactory.Token(4, 2, 0), null, x));
                }));
            var card = InHand(RequiredSacrificeMonster);
            _ctx.Player.CurrentCrystal = 1;

            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay { Card = card, Sacrifices = new[] { victim } }));

            Assert.AreEqual(expectedTokens, tokens.Count(r => r == SummonResult.Placed));
            Assert.AreEqual(expectedTokens, _ctx.Allies.Count(a => a.IsToken && !a.IsDead));
            var placed = _ctx.Allies.Single(a => a.DataId == RequiredSacrificeMonster);
            Assert.AreEqual(fullField ? SlotPosition.Front : SlotPosition.Extra1, _ctx.Field.PositionOf(placed), "카드 몬스터는 예약 칸에");
            if (!fullField) Assert.IsTrue(((RuntimeMonster)_ctx.Field.At(TeamType.Player, SlotPosition.Front)).IsToken, "빈 칸 1 경로: 희생 칸에 토큰 1");
            Assert.AreEqual(0, _ctx.Field.ReservedAllySlotCount);
        }

        // ---------- T8-08: 다중 희생 순서와 예약 소환 실패 ----------

        [Test]
        public void T8_08_MultipleSacrifices_EachDeathResolvesBeforeNextMain()
        {
            var allies = FillField();
            var order = new List<string>();
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, allies[0], (c, i) =>
                new EffectAction(BattleActionType.Trigger, "A", _ => order.Add("deathA")));
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, allies[3], (c, i) =>
                new EffectAction(BattleActionType.Trigger, "B", _ => order.Add("deathB")));
            var card = InHand(RequiredSacrificeMonster);
            _ctx.Player.CurrentCrystal = 1;

            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay { Card = card, Sacrifices = new[] { allies[3], allies[0] } }));

            var batch = Last;
            var sacrificedTargets = batch.Events.Where(e => e.Kind == BattleEventKind.Sacrificed).Select(e => e.TargetEntityId).ToArray();
            CollectionAssert.AreEqual(new[] { allies[3].EntityId, allies[0].EntityId }, sacrificedTargets, "사전 선택 순서");
            CollectionAssert.AreEqual(new[] { "deathB", "deathA" }, order, "각 희생 뒤 사망 효과를 끝내고 다음 Main");
            Assert.AreEqual("Extra1", batch.Events.Single(e => e.Kind == BattleEventKind.AllySummonSlotReserved).DetailCode);
            Assert.AreEqual(RequiredSacrificeMonster, _ctx.Field.At(TeamType.Player, SlotPosition.Extra1).DataId);
            Assert.IsNull(_ctx.Field.At(TeamType.Player, SlotPosition.Front), "추가 희생 칸으로 예약을 옮기거나 늘리지 않는다");
            Assert.AreEqual(2, _ctx.MetaSacrifices);
            Assert.AreEqual(0, _ctx.Field.ReservedAllySlotCount);
        }

        [Test]
        public void T8_08_FullField_NoActualSacrifice_SummonFails_CardMovesOnceAfterUse_NoRefund()
        {
            var allies = FillField();
            var victim = allies[2];
            // ② 비용 지불 순간에 대상을 먼저 죽이는 효과 (희생 Main보다 앞선 Main)
            _ctx.Player.CrystalSpent += (before, after) =>
                _ctx.Queue.EnqueueMain(new DamageAction { Target = victim, BaseDamage = 999, IgnoreDefense = true, IgnoreShield = true });
            var card = InHand(RequiredSacrificeMonster);
            _ctx.Player.CurrentCrystal = 1;

            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay { Card = card, Sacrifices = new[] { victim } }));

            var batch = Last;
            Assert.IsTrue(victim.IsDead);
            Assert.AreEqual(0, batch.Events.Count(e => e.Kind == BattleEventKind.Sacrificed));
            Assert.AreEqual(1, batch.Events.Count(e => e.Kind == BattleEventKind.SacrificeSkipped));
            Assert.AreEqual(0, batch.Events.Count(e => e.Kind == BattleEventKind.AllySummonSlotReserved), "실제 희생이 없으면 예약 없음");
            Assert.AreEqual(1, batch.Events.Count(e => e.Kind == BattleEventKind.AllySummonFailed));
            Assert.IsFalse(_ctx.Allies.Any(a => a.DataId == RequiredSacrificeMonster));
            Assert.AreEqual(CardZone.DiscardPile, card.Zone, "사용 후 이동 1회");
            Assert.AreEqual(0, _ctx.Player.CurrentCrystal, "환불 없음");
            Assert.AreEqual(0, _ctx.MetaSacrifices);
            Assert.AreEqual(0, _ctx.Field.ReservedAllySlotCount);
        }

        // ---------- T8-09·T8-10: 처치자 없음, 처치 효과 미발동, 사망 효과 발동 ----------

        [Test]
        public void T8_09_T8_10_Sacrifice_NoKiller_NoKillEffect_DeathEffectFires()
        {
            var taunter = Ally("NEC_MON_001", SlotPosition.Front);
            taunter.Statuses.Apply(StatusType.Taunt, 2, _ctx);
            var log = new List<string>();
            DeathRecord record = null;
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, taunter, (c, info) =>
            {
                record = info.DeathRecord;
                return new EffectAction(BattleActionType.Trigger, "TauntDeath", _ => log.Add("death"));
            });
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Kill, taunter, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "Kill", _ => log.Add("kill")));

            Assert.AreEqual(PlayResult.Ok, SacrificeTestSupport.SacrificeByBloodRite(_ctx, taunter));

            CollectionAssert.AreEqual(new[] { "death" }, log, "도발 개체의 사망 효과는 희생에서도 발동, 처치 효과는 없음 (F39·D01·D02)");
            Assert.AreEqual(DeathKind.Sacrifice, record.Kind);
            Assert.IsNull(record.KillerEntityId);
        }

        // ---------- T8-19 (Core 부분): 일반 아군 사망 트리거는 피해·희생 모두 발동 (RD08-P06) ----------
        // 공용 유물의 G2 위반 판정과 기존 충돌 유물 정리는 RD08-P07에 따라 RD-17 담당이다.

        [Test]
        public void T8_19_GeneralAllyDeathTrigger_FiresForDamageAndSacrifice()
        {
            var watcher = Ally("NEC_MON_001", SlotPosition.Back);
            var byDamage = Ally("NEC_MON_001", SlotPosition.Front);
            var bySacrifice = Ally("NEC_MON_001", SlotPosition.Middle);
            var kinds = new List<bool>();
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Other, watcher, (c, info) =>
                ReferenceEquals(info.Subject, watcher) ? null
                    : new EffectAction(BattleActionType.Trigger, "AllyDied", _ => kinds.Add(info.IsSacrifice)));

            _ctx.ExecuteJudgment(new JudgmentInputRecord("Hit"), c =>
                c.Queue.EnqueueMain(new DamageAction { Target = byDamage, BaseDamage = 999, IgnoreDefense = true, IgnoreShield = true }), JudgmentInputKind.System);
            Assert.AreEqual(PlayResult.Ok, SacrificeTestSupport.SacrificeByBloodRite(_ctx, bySacrifice));

            CollectionAssert.AreEqual(new[] { false, true }, kinds);
        }

        // ---------- T8-12·T8-13: 카드 영역과 토큰 ----------

        [Test]
        public void T8_12_ExhaustMonsterSacrificed_CardGoesToExhaustPile()
        {
            var m = Ally(ExhaustMonster, SlotPosition.Front);
            Assert.AreEqual(PlayResult.Ok, SacrificeTestSupport.SacrificeByBloodRite(_ctx, m));
            Assert.AreEqual(CardZone.ExhaustPile, m.SourceCard.Zone);
            Assert.IsFalse(_ctx.Player.Deck.DiscardPile.Contains(m.SourceCard));
        }

        [Test]
        public void T8_13_TokenSacrificed_DeathEffectFires_NoCardMove_Removed()
        {
            var token = MonsterFactory.Token(4, 2, 0);
            _ctx.ExecuteJudgment(new JudgmentInputRecord("Token"), c => c.Field.TrySummonAlly(token, SlotPosition.Front, c), JudgmentInputKind.System);
            bool deathEffect = false;
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, token, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "TokenDeath", _ => deathEffect = true));

            Assert.AreEqual(PlayResult.Ok, SacrificeTestSupport.SacrificeByBloodRite(_ctx, token));

            var batch = Last;
            Assert.IsTrue(deathEffect);
            Assert.IsTrue(token.IsDead);
            Assert.IsNull(_ctx.Field.PositionOf(token));
            Assert.IsFalse(_ctx.Allies.Contains(token));
            Assert.AreEqual("Token", batch.Events.Single(e => e.Kind == BattleEventKind.Sacrificed).DetailCode);
            Assert.AreEqual(0, batch.Events.Count(e => e.Kind == BattleEventKind.CardMoved && e.ResolutionReason == "Sacrifice"));
        }

        // ---------- T8-14: 공통 Crystal 없음, 카드 보상만 ----------

        [Test]
        public void T8_14_BloodPriest_OptionalSacrifice_RewardFromActualCount_NoCommonCrystal()
        {
            for (int i = 0; i < 3; i++) _ctx.Player.Deck.AddToHand(new RuntimeCard(700 + i, "FILLER", 0));
            _ctx.Player.Deck.EndTurn();
            var fodder = Ally("NEU_MON_001", SlotPosition.Front);
            var priest = InHand("NEC_MON_007");
            _ctx.Player.CurrentCrystal = 2;

            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(priest, fodder, SlotPosition.Back));

            Assert.IsTrue(fodder.IsDead);
            Assert.AreEqual(0, _ctx.Player.CurrentCrystal, "공통 희생 Crystal 0 (파편 +1 없음)");
            Assert.AreEqual(2, _ctx.Player.Deck.Hand.Count, "카드 보상 Draw 2");
            Assert.AreEqual(CardZone.OnField, priest.Zone);

            var second = InHand("NEC_MON_007");
            _ctx.Player.CurrentCrystal = 2;
            int hand = _ctx.Player.Deck.Hand.Count;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(second, null, SlotPosition.Front));
            Assert.AreEqual(hand - 1, _ctx.Player.Deck.Hand.Count, "희생 0이면 보상 없음 (실제 희생 수 기준)");
            Assert.AreEqual(0, _ctx.Field.ReservedAllySlotCount);
        }

        // ---------- T8-20: 직접 희생 입력 없음 ----------

        [Test]
        public void T8_20_DirectSacrificeInput_DoesNotExist()
        {
            var data = StageOneBattleSim.Loaded();
            var run = RunFlow.NewRun("SAC-DIRECT", 5, "NEC", 80, new[] { "NEU_MON_001", "NEC_MON_001", "NEC_MON_002", "NEC_SKL_001", "NEC_ACT_001" },
                new[] { "REL_BLOOD_CHALICE" });
            var session = BattleScreenSession.Start(run, data);
            var shardCard = session.Context.Player.Deck.Hand.FirstOrDefault(c => c.CardId == "NEU_MON_001");
            Assert.IsNotNull(shardCard);
            Assert.IsTrue(session.TrySummon(shardCard.InstanceId, SlotPosition.Front));
            var shard = session.Context.Allies.Single();
            int crystal = session.Context.Player.CurrentCrystal;
            long rng = session.Context.Random.ConsumedCount;
            int nextEvent = session.Context.Events.NextEventSequence;

            Assert.IsFalse(BattleScreenRules.PhaseAllows(BattleScreenInput.Sacrifice, BattleState.PlayerPhase));
            Assert.IsFalse(session.Allows(BattleScreenInput.Sacrifice));
            Assert.IsFalse(session.Capture().SacrificeEnabled);
            Assert.IsFalse(session.TrySacrifice(shard.UnitId));
            Assert.AreEqual(0, session.SacrificeGain(shard.UnitId));

            Assert.IsFalse(shard.IsDead);
            Assert.AreEqual(crystal, session.Context.Player.CurrentCrystal);
            Assert.AreEqual(rng, session.Context.Random.ConsumedCount);
            Assert.AreEqual(nextEvent, session.Context.Events.NextEventSequence);
        }

        // ---------- T8-41: 예약 뒤 비상 중단 ----------

        [Test]
        public void T8_41_EmergencyStopAfterReservation_DiscardsReservationWithoutForcedSummon()
        {
            var allies = FillField();
            var victim = allies[0];
            void Endless(BattleContext c) => c.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "Loop", Endless));
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, victim, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "StartLoop", Endless));
            var card = InHand(RequiredSacrificeMonster);
            _ctx.Player.CurrentCrystal = 1;

            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay { Card = card, Sacrifices = new[] { victim } }));

            var batch = Last;
            Assert.AreEqual(JudgmentResultCode.EmergencyStopped, batch.ResultCode);
            Assert.AreEqual(1, batch.Events.Count(e => e.Kind == BattleEventKind.AllySummonSlotReserved), "예약은 생겼다");
            Assert.AreEqual(0, batch.Events.Count(e => e.Kind == BattleEventKind.AllySummonSlotConsumed));
            Assert.AreEqual(0, batch.Events.Count(e => e.Kind == BattleEventKind.UnitSummoned), "강제 소환 없음");
            Assert.AreEqual(0, _ctx.Field.ReservedAllySlotCount, "실패 세션의 예약은 남지 않는다");
            Assert.IsNull(_ctx.Field.At(TeamType.Player, SlotPosition.Front));
            Assert.AreNotEqual(CardZone.OnField, card.Zone, "강제 카드 이동 없음");
            Assert.AreEqual(BattleOutcome.EmergencyStopped, _ctx.Outcome);
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(batch).IsValid);
        }

        private sealed class RecordingSink : IBattleEventSink
        {
            public readonly List<JudgmentEventBatch> Batches = new List<JudgmentEventBatch>();
            public void OnJudgmentSettled(JudgmentEventBatch batch) => Batches.Add(batch);
        }
    }
}
