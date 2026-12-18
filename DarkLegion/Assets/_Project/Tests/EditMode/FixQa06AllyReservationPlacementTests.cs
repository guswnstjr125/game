using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// FIX-QA-06 (#381) 테스트 전용 강제 상태 주입. 제품 어셈블리에 우회 API를 두지 않고 Reflection으로만 만든다 (`PM-R06`).
    /// </summary>
    internal static class FixQa06Force
    {
        private static readonly FieldInfo AlliesField =
            typeof(BattleField).GetField("_allies", BindingFlags.NonPublic | BindingFlags.Instance);

        private static RuntimeUnit[] Slots(BattleContext ctx) => (RuntimeUnit[])AlliesField.GetValue(ctx.Field);

        /// <summary>
        /// 정합 강제 점유: 유효 EntityId·Allies 등록·생존 개체를 다른 칸에서 대상 칸으로 옮기고 ID 레지스트리 슬롯도 맞춘다.
        /// 남는 불일치는 대상 칸의 예약 충돌 하나뿐이다.
        /// </summary>
        internal static void MoveIntoSlot(BattleContext ctx, RuntimeMonster unit, SlotPosition to)
        {
            var slots = Slots(ctx);
            var from = ctx.Field.PositionOf(unit);
            Assert.IsTrue(from.HasValue, "강제 점유 개체는 전장에 있어야 한다");
            Assert.IsNull(slots[(int)to], "강제 점유 대상 칸은 비어 있어야 한다");
            slots[(int)from.Value] = null;
            slots[(int)to] = unit;
            Assert.IsTrue(ctx.Ids.RecordMove(unit.EntityId.Value, to).IsValid);
        }

        /// <summary>유령 아군 주입: 활성 등록·Allies 등록을 둔 채 전장 칸에서만 뺀다.</summary>
        internal static void DropFromField(BattleContext ctx, RuntimeMonster unit)
        {
            var slots = Slots(ctx);
            slots[(int)ctx.Field.PositionOf(unit).Value] = null;
        }

        /// <summary>배치 확정 중 내부 예외 주입: 특성 구독(<c>OfficialMonsterTraitRuntime.OnPlaced</c>)에서 던지는 테스트 전용 확장.</summary>
        private sealed class ThrowingTrait : IOfficialMonsterTraitExtension
        {
            public string EffectId => "FIXQA06_THROW";
            public void Attach(BattleContext ctx, RuntimeMonster owner) => throw new InvalidOperationException("injected trait attach failure");
        }

        internal static OfficialMonsterTraitBundle ThrowingTraitBundle() =>
            new OfficialMonsterTraitBundle("FIXQA06_THROW_MON", new[] { OfficialMonsterTrait.FromExtension(new ThrowingTrait(), "FIXQA06") },
                Array.Empty<OfficialMonsterTrait>());

        /// <summary>복수 슬롯 주입: 같은 개체를 빈 칸에 하나 더 둔다.</summary>
        internal static void Duplicate(BattleContext ctx, RuntimeMonster unit, SlotPosition extra)
        {
            var slots = Slots(ctx);
            Assert.IsNull(slots[(int)extra]);
            slots[(int)extra] = unit;
        }
    }

    /// <summary>
    /// FIX-QA-06 (#381) 아군 소환 예약 소유권·공통 배치 관문·전장 무결성 (`PM-A7-F01`~`F06`, `PM-F01`~`F08`, `PM-R01`~`R06`, `REG-F01`·`F02`).
    /// 필수 희생 조건은 공식 데이터를 바꾸지 않고 계약 검증용 fixture로 확인한다 (공식 카드에 최소 희생 ≥ 1 몬스터 없음).
    /// 각 테스트 이름 앞의 T/EX 번호가 Issue #381 §8 검증 조건이다.
    /// </summary>
    [Category("FIX_QA_06")]
    public class FixQa06AllyReservationPlacementTests
    {
        private const string SacMon = "NEC_TEST_SAC_MON";      // 필수 희생 1~2
        private const string Sac2Mon = "NEC_TEST_SAC2_MON";    // 필수 희생 2
        private const string OptMon = "NEC_TEST_OPT_MON";      // 선택 희생 0~2
        private const string Plain = "NEC_MON_001";

        private BattleContext _ctx;
        private RecordingSink _sink;
        private int _nextId;

        [SetUp]
        public void SetUp()
        {
            _ctx = NewContext(31);
            _sink = new RecordingSink();
            _ctx.Events.Sink = _sink;
        }

        private const string TraitMon = "FIXQA06_TRAIT_MON"; // 내부 예외 주입 전용 (공식 데이터 아님)

        private BattleContext NewContext(int seed, BattleIdRegistry ids = null)
        {
            var ctx = new BattleContext(seed);
            if (ids != null) ctx.AttachIdRegistry(ids);
            ctx.Cards = StageOneCards.Create();
            var full = StageOneBattleSim.Loaded().Cards;
            ctx.Cards.Add(full.Get("HOL_SKL_004"));
            ctx.Cards.Add(new CardDefinition { Id = SacMon, Class = "NEC", Type = CardType.Monster, Cost = 1, Hp = 7, Atk = 2, SacrificeMin = 1, SacrificeMax = 2 });
            ctx.Cards.Add(new CardDefinition { Id = Sac2Mon, Class = "NEC", Type = CardType.Monster, Cost = 1, Hp = 7, Atk = 2, SacrificeMin = 2, SacrificeMax = 2 });
            ctx.Cards.Add(new CardDefinition { Id = TraitMon, Class = "NEC", Type = CardType.Monster, Cost = 1, Hp = 5, Atk = 1 });
            ctx.Cards.Add(new CardDefinition { Id = OptMon, Class = "NEC", Type = CardType.Monster, Cost = 1, Hp = 6, Atk = 2, SacrificeMin = 0, SacrificeMax = 2 });
            ctx.Player = new RuntimePlayer("P", 80, new RuntimeDeck(new RuntimeCard[0], ctx.Random));
            ctx.BeginTurn();
            ctx.Player.ResetCrystalForTurn();
            return ctx;
        }

        // ---------- 도우미 ----------

        private RuntimeCard InHand(string cardId)
        {
            var card = _ctx.Cards.Get(cardId).CreateCard(++_nextId, false);
            Assert.IsTrue(_ctx.Player.Deck.AddToHand(card));
            return card;
        }

        private RuntimeMonster Ally(SlotPosition pos, string cardId = Plain)
        {
            var card = InHand(cardId);
            _ctx.Player.CurrentCrystal += card.Cost;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(card, null, pos), cardId);
            return (RuntimeMonster)_ctx.Field.At(TeamType.Player, pos);
        }

        private RuntimeMonster[] FillField() => new[] { Ally(SlotPosition.Front), Ally(SlotPosition.Middle), Ally(SlotPosition.Back), Ally(SlotPosition.Extra1) };

        private JudgmentEventBatch Last => _sink.Batches[_sink.Batches.Count - 1];

        private static int Count(JudgmentEventBatch b, BattleEventKind kind, Func<BattleEventRecord, bool> where = null) =>
            b.Events.Count(e => e.Kind == kind && (where == null || where(e)));

        private static string[] Details(JudgmentEventBatch b, BattleEventKind kind) =>
            b.Events.Where(e => e.Kind == kind).Select(e => e.DetailCode).ToArray();

        private static RuntimeMonster Token() => MonsterFactory.Token(4, 2, 0);

        private void Judge(string name, Action<BattleContext> execute) =>
            _ctx.ExecuteJudgment(new JudgmentInputRecord(name), execute, JudgmentInputKind.System);

        private int GhostAllies(BattleContext ctx) =>
            ctx.Allies.Count(a => !a.IsDead && a.EntityId.HasValue && !ctx.Field.PositionOf(a).HasValue);

        private void AssertSettledClean(string because)
        {
            Assert.AreEqual(0, _ctx.Field.ReservedAllySlotCount, because + ": 잔존 예약 0 (INV-06)");
            Assert.AreEqual(0, _ctx.Field.QueuedAllySummonCount, because + ": 대기 개체 0 (INV-07)");
            Assert.IsNull(_ctx.ActiveSacrificeSession, because + ": 고아 희생 세션 0 (INV-EX-02)");
            Assert.AreEqual(0, GhostAllies(_ctx), because + ": 유령 아군 0 (INV-01)");
            Assert.IsTrue(_ctx.Field.VerifyAllyFieldInvariants(_ctx, settled: true, out string failure), because + ": " + failure);
        }

        private void AssertNormalJu(string because)
        {
            Assert.IsFalse(_ctx.Queue.EmergencyStopped, because + ": 비상 중단 오탐 0");
            Assert.AreNotEqual(JudgmentResultCode.EmergencyStopped, Last.ResultCode, because);
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(Last).IsValid, because + ": 사건 무결성 (T38)");
        }

        /// <summary>0-delta 비교용 상태 사본 (INV-EX-04).</summary>
        private sealed class Snap
        {
            public string Field;
            public int Allies, Reserved, Queued, Crystal, Hand, NextEntity;
            public long Rng;
        }

        private Snap Take(BattleContext ctx = null)
        {
            ctx = ctx ?? _ctx;
            var slots = Enumerable.Range(0, BattleField.AllySlotCount).Select(i =>
            {
                var u = ctx.Field.At(TeamType.Player, (SlotPosition)i);
                return (u == null ? "-" : u.UnitId + ":" + u.EntityId) + (ctx.Field.IsAllySlotReserved((SlotPosition)i) ? "*" : "");
            });
            return new Snap
            {
                Field = string.Join("|", slots), Allies = ctx.Allies.Count, Reserved = ctx.Field.ReservedAllySlotCount,
                Queued = ctx.Field.QueuedAllySummonCount, Crystal = ctx.Player.CurrentCrystal, Hand = ctx.Player.Deck.Hand.Count,
                NextEntity = ctx.Ids.NextEntitySequence, Rng = ctx.Random.ConsumedCount
            };
        }

        private static void AssertSame(Snap a, Snap b, string because)
        {
            Assert.AreEqual(a.Field, b.Field, because + ": 슬롯·예약");
            Assert.AreEqual((a.Allies, a.Reserved, a.Queued, a.Crystal, a.Hand, a.NextEntity, a.Rng),
                (b.Allies, b.Reserved, b.Queued, b.Crystal, b.Hand, b.NextEntity, b.Rng), because + ": Allies·예약·대기·비용·손패·EntityId·RNG");
        }

        private sealed class Owner { }

        private static OfficialMonsterTraitBundle ThrowingBundle() => FixQa06Force.ThrowingTraitBundle();

        // ---------- T01·T02: 기존 T8_04 재사용 (Imp024aSacrificeContractTests). 소비 사건 1회만 추가 확인 ----------

        [TestCase(false)]
        [TestCase(true)]
        public void T01_T02_T13_RequiredSacrifice_ReservationConsumedOnce_SummonSucceeds(bool fullField)
        {
            RuntimeMonster victim = fullField ? FillField()[1] : Ally(SlotPosition.Front);
            var card = InHand(SacMon);
            _ctx.Player.CurrentCrystal = 1;

            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay { Card = card, Sacrifices = new[] { victim } }));

            var slot = fullField ? SlotPosition.Middle : SlotPosition.Middle;
            Assert.AreEqual(SacMon, _ctx.Field.At(TeamType.Player, slot).DataId);
            Assert.AreEqual(1, Count(Last, BattleEventKind.AllySummonSlotReserved));
            Assert.AreEqual(1, Count(Last, BattleEventKind.AllySummonSlotConsumed), "소비 사건 정확히 1회 (T13)");
            Assert.AreEqual(0, Count(Last, BattleEventKind.AllySummonFailed));
            Assert.AreEqual(CardZone.OnField, card.Zone);
            AssertNormalJu("정상 소환");
            AssertSettledClean("정상 정착 (T24)");
        }

        // ---------- T04·T05·T09·T58: 예약 칸 진입 경로 ----------

        [Test]
        public void T04_T05_T09_T58_OtherPlacementPaths_CannotEnterSacrificeReservedSlot()
        {
            var victim = Ally(SlotPosition.Front);
            var neighbor = Ally(SlotPosition.Back);
            var probes = new Dictionary<string, object>();
            RuntimeMonster direct = null;
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, victim, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "Probe", x =>
                {
                    probes["reservedDuring"] = x.Field.IsAllySlotReserved(SlotPosition.Middle);
                    var before = Take(x);
                    probes["specified"] = x.Field.TrySummonAlly(Token(), SlotPosition.Middle, x);
                    probes["afterSpecified"] = Take(x);
                    probes["before"] = before;
                    probes["auto"] = x.Field.AutoAllySlot();
                    probes["move"] = x.Field.CanMoveAlly(neighbor, SlotPosition.Middle);
                    probes["moveFree"] = x.Field.CanMoveAlly(neighbor, SlotPosition.Extra1);
                    x.Field.MoveAlly(neighbor, SlotPosition.Middle, x);
                    probes["neighborAfterMove"] = x.Field.PositionOf(neighbor);
                    direct = Token();
                    new SummonAction { Unit = direct, Position = SlotPosition.Middle }.Execute(x);
                    probes["reservedAfterDirect"] = x.Field.IsAllySlotReserved(SlotPosition.Middle);
                }));
            var card = InHand(SacMon);
            _ctx.Player.CurrentCrystal = 1;

            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay { Card = card, Sacrifices = new[] { victim } }));

            Assert.AreEqual(true, probes["reservedDuring"], "빈 칸 경로: ②에서 Middle 예약");
            Assert.AreEqual(SummonResult.RejectedOccupied, probes["specified"], "T04 지정 칸 소환 거부");
            AssertSame((Snap)probes["before"], (Snap)probes["afterSpecified"], "T04 거부 0-delta");
            Assert.AreEqual(SlotPosition.Front, probes["auto"], "T05 자동 배치는 예약 칸을 건너뛴 첫 비예약 빈 칸");
            Assert.AreEqual(false, probes["move"], "T58 예약 칸으로 이동 차단");
            Assert.AreEqual(true, probes["moveFree"], "T58 비예약 빈 칸 이동은 정상");
            Assert.AreEqual(SlotPosition.Back, probes["neighborAfterMove"], "T58 이동 무변화");
            Assert.AreEqual(true, probes["reservedAfterDirect"], "T09 직접 SummonAction 뒤에도 원래 예약 유지");
            Assert.IsNull(direct.EntityId, "T09 실패 개체 EntityId 발급 0");
            Assert.IsFalse(_ctx.Allies.Contains(direct));
            CollectionAssert.AreEqual(new[] { "SlotReserved" }, Details(Last, BattleEventKind.AllySummonFailed), "T09 실패 사건 1회");
            Assert.AreEqual(SacMon, _ctx.Field.At(TeamType.Player, SlotPosition.Middle).DataId, "카드 몬스터는 자기 예약 칸에");
            Assert.AreEqual(1, Count(Last, BattleEventKind.UnitSummoned), "실패 개체 UnitSummoned 0 (T25)");
            AssertNormalJu("예약 칸 보호");
            AssertSettledClean("정상 정착");
        }

        [Test]
        public void T06_T53_EX04_ConsecutiveAutoSummons_SeparateSlots_SameSpecifiedSlotConflictRejected()
        {
            var a = Token();
            var b = Token();
            var c2 = Token();
            var results = new List<SummonResult>();
            int placedA = 0;
            Judge("Auto", c =>
            {
                results.Add(c.Field.TrySummonAlly(a, null, c, _ => placedA++));
                results.Add(c.Field.TrySummonAlly(b, null, c, null));
                results.Add(c.Field.TrySummonAlly(c2, SlotPosition.Middle, c, null));
                Assert.AreEqual(2, c.Field.ReservedAllySlotCount, "대기 중 두 예약");
                Assert.AreEqual(2, c.Field.QueuedAllySummonCount);
            });

            CollectionAssert.AreEqual(new[] { SummonResult.Placed, SummonResult.Placed, SummonResult.RejectedOccupied }, results);
            Assert.AreEqual(SlotPosition.Front, _ctx.Field.PositionOf(a), "T53 자동 슬롯 순서");
            Assert.AreEqual(SlotPosition.Middle, _ctx.Field.PositionOf(b), "연속 자동 배치 분리");
            Assert.IsNull(c2.EntityId, "같은 지정 칸 충돌 거부");
            Assert.AreEqual(1, placedA, "EX-04 자기 예약 ID로 대기 개체 실행 → 정상 배치");
            AssertNormalJu("연속 자동 배치");
            AssertSettledClean("정상 정착");
        }

        [Test]
        public void T07_T30_T31_DuplicateRequests_PlacedOrQueuedUnit_RejectedAndExistingStatePreserved()
        {
            var placed = Ally(SlotPosition.Front);
            var placedId = placed.EntityId;
            var queued = Token();
            var results = new List<SummonResult>();
            int placedCallbacks = 0;
            int summonedEvents = 0;
            _ctx.Triggers.AllySummoned += (c, m) => { if (ReferenceEquals(m, queued)) summonedEvents++; };
            Judge("Duplicate", c =>
            {
                results.Add(c.Field.TrySummonAlly(placed, SlotPosition.Back, c));
                results.Add(c.Field.TrySummonAlly(queued, null, c, _ => placedCallbacks++));
                results.Add(c.Field.TrySummonAlly(queued, SlotPosition.Back, c, _ => placedCallbacks++));
                // 대기 개체를 토큰 없이 직접 실행하는 타 요청도 거부한다 (PM-F02).
                new SummonAction { Unit = queued, Position = SlotPosition.Back }.Execute(c);
                Assert.IsNull(queued.EntityId, "타 요청 실행 거부: 신규 등록 0");
            });

            CollectionAssert.AreEqual(new[] { SummonResult.RejectedOccupied, SummonResult.Placed, SummonResult.RejectedOccupied }, results);
            Assert.AreEqual(placedId, placed.EntityId, "기존 배치 개체 ID 보존");
            Assert.AreEqual(SlotPosition.Front, _ctx.Field.PositionOf(placed), "기존 배치 개체 슬롯 보존");
            Assert.AreEqual(1, _ctx.Allies.Count(x => ReferenceEquals(x, placed)), "T30 기존 Allies 등록 보존");
            Assert.AreEqual(SlotPosition.Middle, _ctx.Field.PositionOf(queued), "대기 요청은 자기 예약으로 한 번만 배치");
            Assert.AreEqual(1, placedCallbacks, "T31 OnPlaced 정확히 1회");
            Assert.AreEqual(1, summonedEvents, "T31 소환 트리거 1회");
            CollectionAssert.AreEqual(new[] { "QueuedElsewhere" }, Details(Last, BattleEventKind.AllySummonFailed));
            AssertNormalJu("중복 요청");
            AssertSettledClean("정상 정착");
        }

        [Test]
        public void T08_T12_T25_T26_T28_DirectSummonIntoOccupiedSlot_FailsWithoutOverwrite()
        {
            var occupant = Ally(SlotPosition.Front);
            occupant.Statuses.Apply(StatusType.Burn, 1, _ctx);
            var before = (occupant.EntityId, occupant.CurrentHP, occupant.Statuses.Stacks(StatusType.Burn));
            var intruder = Token();
            bool onPlaced = false;
            Judge("Occupied", c => new SummonAction { Unit = intruder, Position = SlotPosition.Front, OnPlaced = _ => onPlaced = true }.Execute(c));

            Assert.AreSame(occupant, _ctx.Field.At(TeamType.Player, SlotPosition.Front), "덮어쓰기 0");
            Assert.AreEqual(before, (occupant.EntityId, occupant.CurrentHP, occupant.Statuses.Stacks(StatusType.Burn)), "T12 참조·ID·HP·상태 보존");
            Assert.IsNull(intruder.EntityId, "T29 신규 미등록 개체 EntityId null 유지");
            Assert.IsFalse(_ctx.Allies.Contains(intruder), "T30");
            Assert.IsFalse(onPlaced, "T31");
            CollectionAssert.AreEqual(new[] { "SlotOccupied" }, Details(Last, BattleEventKind.AllySummonFailed), "T26 실패 사건 1회");
            Assert.AreEqual(0, Count(Last, BattleEventKind.UnitSummoned), "T25");
            Assert.AreEqual(0, Count(Last, BattleEventKind.AllySummonSlotConsumed), "T28");
            AssertNormalJu("점유 칸 직접 소환");
            AssertSettledClean("정상 정착");
        }

        // ---------- T10·T11·T12·T35·T36·T49: 정합 강제 점유 (2차 방어) ----------

        [TestCase(false)]
        [TestCase(true)]
        public void T10_T11_T12_T35_T36_ForcedConsistentOccupancy_NoOverwrite_ReservedSlotOccupied_OwnReservationReleased(bool fullField)
        {
            RuntimeMonster victim, intruder;
            SlotPosition reserved;
            if (fullField)
            {
                var allies = FillField();
                victim = allies[0];
                intruder = allies[3];
                reserved = SlotPosition.Front;
            }
            else
            {
                victim = Ally(SlotPosition.Front);
                intruder = Ally(SlotPosition.Back);
                reserved = SlotPosition.Middle;
            }
            intruder.Statuses.Apply(StatusType.Burn, 2, _ctx);
            var card = InHand(SacMon);
            _ctx.Player.CurrentCrystal = 1;
            (BattleEntityId?, int, int) before = default;
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, victim, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "ForceOccupy", x =>
                {
                    Assert.IsTrue(x.Field.IsAllySlotReserved(reserved));
                    FixQa06Force.MoveIntoSlot(x, intruder, reserved);
                    before = (intruder.EntityId, intruder.CurrentHP, intruder.Statuses.Stacks(StatusType.Burn));
                }));

            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay { Card = card, Sacrifices = new[] { victim } }));

            Assert.IsTrue(victim.IsDead, "기존 희생 유지");
            Assert.AreSame(intruder, _ctx.Field.At(TeamType.Player, reserved), "덮어쓰기 0");
            Assert.AreEqual(before, (intruder.EntityId, intruder.CurrentHP, intruder.Statuses.Stacks(StatusType.Burn)), "T12 점유 개체 보존");
            Assert.IsTrue(_ctx.Ids.ValidateUnitReference(intruder).IsValid);
            CollectionAssert.AreEqual(new[] { "ReservedSlotOccupied" }, Details(Last, BattleEventKind.AllySummonFailed));
            Assert.AreEqual(1, Count(Last, BattleEventKind.AllySummonSlotReleased), "소유 예약 해제 사건 = 실제 해제");
            Assert.AreEqual(0, Count(Last, BattleEventKind.AllySummonSlotConsumed), "T28");
            Assert.AreEqual(0, Count(Last, BattleEventKind.UnitSummoned), "T25·T49 소환 성공 전제 효과 0");
            Assert.IsFalse(_ctx.Allies.Any(a => a.DataId == SacMon), "카드 몬스터 미배치");
            Assert.AreEqual(0, _ctx.Player.CurrentCrystal, "T35 환불 0");
            Assert.AreEqual(CardZone.DiscardPile, card.Zone, "T36 사용 후 이동");
            Assert.AreEqual(1, Count(Last, BattleEventKind.CardMoved, e => e.CardInstanceId == card.InstanceId && e.DetailCode != null && e.DetailCode.EndsWith(">DiscardPile")),
                "T36 카드 이동 정확히 1회");
            AssertNormalJu("2차 방어");
            AssertSettledClean("정상 정착");
        }

        // ---------- T13~T19·EX-01·EX-02: 예약 토큰 소유권 (PM-R01) ----------

        [Test]
        public void T13_T14_T15_T16_ReservationConsumeAndRelease_RequireOwnership()
        {
            var owner = new Owner();
            var other = new Owner();
            Assert.IsTrue(_ctx.Field.TryReserveAllySlot(_ctx, SlotPosition.Back, AllyReservationKind.NormalSummon, owner, out var token));
            var before = Take();

            Assert.AreEqual(AllyPlacementFailure.ReservationInvalid, _ctx.Field.CheckAllyPlacement(_ctx, Token(), SlotPosition.Back, token, other), "T14 타 요청 소비 거부");
            Assert.IsFalse(_ctx.Field.TryReleaseAllyReservation(_ctx, token, AllyReservationKind.NormalSummon, other), "T15 타 요청 해제 거부");
            Assert.IsFalse(_ctx.Field.TryReleaseAllyReservation(_ctx, token, AllyReservationKind.Revive, owner), "종류 불일치 거부");
            var wrongSlot = new AllyReservationToken(token.SessionId, token.Id, SlotPosition.Front, token.Kind);
            Assert.AreEqual(AllyPlacementFailure.ReservationInvalid, _ctx.Field.CheckAllyPlacement(_ctx, Token(), SlotPosition.Front, wrongSlot, owner), "칸 불일치 거부");
            Assert.AreEqual(AllyPlacementFailure.SlotReserved, _ctx.Field.CheckAllyPlacement(_ctx, Token(), SlotPosition.Back, null, null), "토큰 없는 요청 거부");
            AssertSame(before, Take(), "거부 0-delta, 원래 예약 유지");

            var unit = Token();
            Assert.AreEqual(AllyPlacementFailure.None, _ctx.Field.TryPlaceAlly(_ctx, unit, SlotPosition.Back, token, owner), "T13 정상 소유자 소비");
            Assert.AreEqual(SlotPosition.Back, _ctx.Field.PositionOf(unit));
            Assert.IsFalse(_ctx.Field.IsAllySlotReserved(SlotPosition.Back));

            var afterConsume = Take();
            Assert.AreEqual(AllyPlacementFailure.ReservationInvalid, _ctx.Field.TryPlaceAlly(_ctx, Token(), SlotPosition.Extra1,
                new AllyReservationToken(token.SessionId, token.Id, SlotPosition.Extra1, token.Kind), owner), "T16 같은 예약 중복 소비 거부");
            Assert.IsFalse(_ctx.Field.TryReleaseAllyReservation(_ctx, token, AllyReservationKind.NormalSummon, owner), "소비된 토큰 해제 거부");
            AssertSame(afterConsume, Take(), "T16 0-delta");
        }

        [Test]
        public void T17_T18_ReleasedTokenReuse_Rejected_NewReservationKept()
        {
            var owner = new Owner();
            Assert.IsTrue(_ctx.Field.TryReserveAllySlot(_ctx, SlotPosition.Middle, AllyReservationKind.NormalSummon, owner, out var oldToken));
            Assert.IsTrue(_ctx.Field.TryReleaseAllyReservation(_ctx, oldToken, AllyReservationKind.NormalSummon, owner));
            var released = Take();
            Assert.IsFalse(_ctx.Field.TryReleaseAllyReservation(_ctx, oldToken, AllyReservationKind.NormalSummon, owner), "T17 해제 토큰 재해제 거부");
            Assert.AreEqual(AllyPlacementFailure.ReservationInvalid, _ctx.Field.TryPlaceAlly(_ctx, Token(), SlotPosition.Middle, oldToken, owner), "T17 해제 토큰 소비 거부");
            AssertSame(released, Take(), "T17 0-delta");

            Assert.IsTrue(_ctx.Field.TryReserveAllySlot(_ctx, SlotPosition.Middle, AllyReservationKind.NormalSummon, owner, out var newToken));
            Assert.Greater(newToken.Id, oldToken.Id, "예약 ID 재사용 없음");
            Assert.AreEqual(AllyPlacementFailure.ReservationInvalid, _ctx.Field.TryPlaceAlly(_ctx, Token(), SlotPosition.Middle, oldToken, owner), "T18 이전 토큰 소비 거부");
            Assert.IsFalse(_ctx.Field.TryReleaseAllyReservation(_ctx, oldToken, AllyReservationKind.NormalSummon, owner), "T18 이전 토큰 해제 거부");
            Assert.IsTrue(_ctx.Field.IsAllySlotReserved(SlotPosition.Middle), "T18 신규 예약 유지");
            Assert.IsTrue(_ctx.Field.TryReleaseAllyReservation(_ctx, newToken, AllyReservationKind.NormalSummon, owner));
        }

        [Test]
        public void T19_PreviousBattleSessionToken_Rejected()
        {
            var owner = new Owner();
            Assert.IsTrue(_ctx.Field.TryReserveAllySlot(_ctx, SlotPosition.Front, AllyReservationKind.NormalSummon, owner, out var stale));
            var next = NewContext(31, BattleIdRegistry.CreateStandalone("STANDALONE", 2));
            Assert.IsTrue(next.Field.TryReserveAllySlot(next, SlotPosition.Front, AllyReservationKind.NormalSummon, owner, out var current));
            Assert.AreEqual((stale.Id, stale.Slot, stale.Kind), (current.Id, current.Slot, current.Kind), "같은 ID·슬롯·종류, 세션만 다름");
            Assert.AreNotEqual(stale.SessionId, current.SessionId);
            var before = Take(next);
            Assert.AreEqual(AllyPlacementFailure.ReservationInvalid, next.Field.TryPlaceAlly(next, Token(), SlotPosition.Front, stale, owner), "이전 세션 토큰 소비 거부");
            Assert.IsFalse(next.Field.TryReleaseAllyReservation(next, stale, AllyReservationKind.NormalSummon, owner), "이전 세션 토큰 해제 거부");
            AssertSame(before, Take(next), "0-delta, 현재 예약 유지");
            Assert.IsTrue(next.Field.TryReleaseAllyReservation(next, current, AllyReservationKind.NormalSummon, owner));
        }

        [Test]
        public void EX01_SameIdSlotKindTokenFromOtherBattle_RejectedBySession()
        {
            var a = _ctx;
            var b = NewContext(31, BattleIdRegistry.CreateStandalone("OTHER-RUN", 1));
            var owner = new Owner();
            Assert.IsTrue(a.Field.TryReserveAllySlot(a, SlotPosition.Front, AllyReservationKind.NormalSummon, owner, out var tokenA));
            Assert.IsTrue(b.Field.TryReserveAllySlot(b, SlotPosition.Front, AllyReservationKind.NormalSummon, owner, out var tokenB));
            Assert.AreEqual((tokenA.Id, tokenA.Slot, tokenA.Kind), (tokenB.Id, tokenB.Slot, tokenB.Kind), "같은 ID·슬롯·종류");
            var before = Take(b);
            Assert.AreEqual(AllyPlacementFailure.ReservationInvalid, b.Field.TryPlaceAlly(b, Token(), SlotPosition.Front, tokenA, owner));
            Assert.IsFalse(b.Field.TryReleaseAllyReservation(b, tokenA, AllyReservationKind.NormalSummon, owner));
            AssertSame(before, Take(b), "교차 사용 0-delta");
            Assert.IsTrue(b.Field.TryReleaseAllyReservation(b, tokenB, AllyReservationKind.NormalSummon, owner), "자기 세션 토큰은 유효");
        }

        [Test]
        public void EX02_DefaultToken_Rejected_ZeroDelta()
        {
            var owner = new Owner();
            var before = Take();
            Assert.IsFalse(default(AllyReservationToken).IsValid);
            Assert.AreEqual(AllyPlacementFailure.ReservationInvalid, _ctx.Field.CheckAllyPlacement(_ctx, Token(), SlotPosition.Front, default(AllyReservationToken), owner));
            Assert.IsFalse(_ctx.Field.TryReleaseAllyReservation(_ctx, default, AllyReservationKind.NormalSummon, owner));
            Assert.IsFalse(_ctx.Field.TryReserveAllySlot(_ctx, null, AllyReservationKind.None, owner, out _), "종류 없는 예약 거부");
            Assert.IsFalse(_ctx.Field.TryReserveAllySlot(_ctx, null, AllyReservationKind.NormalSummon, null, out _), "소유자 없는 예약 거부");
            AssertSame(before, Take(), "0-delta");
        }

        [Test]
        public void T20_QueueRegistrationFailure_ReleasesOwnReservationImmediately()
        {
            SummonResult result = SummonResult.Placed;
            int reservedAfter = -1, queuedAfter = -1;
            Judge("QueueFull", c =>
            {
                for (int i = 0; i < BattleLimits.MaxQueueCount; i++)
                    if (!c.Queue.TryEnqueueMain(new EffectAction(BattleActionType.Trigger, "Fill", _ => { }))) break;
                result = c.Field.TrySummonAlly(Token(), null, c, null);
                reservedAfter = c.Field.ReservedAllySlotCount;
                queuedAfter = c.Field.QueuedAllySummonCount;
            });
            Assert.AreEqual(SummonResult.RejectedFullField, result);
            Assert.AreEqual(0, reservedAfter, "소유 예약 즉시 해제");
            Assert.AreEqual(0, queuedAfter, "대기 상태 정리");
            Assert.AreEqual(0, _ctx.Allies.Count(a => a.IsToken));
        }

        // ---------- T21·T22: 선택 대기·재개 ----------

        [Test]
        public void T21_T22_AwaitChoiceKeepsReservationAndSession_SubmitConsumesOnceAndSettlesClean()
        {
            var victim = Ally(SlotPosition.Front);
            var spare = InHand(Plain);
            var holder = new Owner();
            RuntimeMonster pending = Token();
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, victim, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "AskThenSummon", x =>
                {
                    var summon = new SummonAction { Unit = pending, Position = SlotPosition.Back };
                    Assert.IsTrue(x.Field.TryReserveAllySlot(x, SlotPosition.Back, AllyReservationKind.NormalSummon, summon, out var token));
                    summon.Reservation = token;
                    Assert.IsTrue(x.RequestChoice<RuntimeCard>(card => card != null && card.Zone == CardZone.Hand,
                        (ctx, card) => ctx.Queue.EnqueueMain(summon)));
                }));
            var rite = InHand("NEC_ACT_001");
            _ctx.Player.CurrentCrystal = 3;

            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(rite, victim));

            Assert.AreEqual(JudgmentResultCode.AwaitChoice, Last.ResultCode);
            Assert.IsFalse(_ctx.Queue.EmergencyStopped, "T21 선택 대기 오탐 0");
            Assert.AreEqual(1, _ctx.Field.ReservedAllySlotCount, "T21 예약 유지");
            Assert.IsNotNull(_ctx.ActiveSacrificeSession, "T21 희생 세션 유지");
            Assert.IsTrue(_ctx.Field.IsAllySlotReserved(SlotPosition.Back));

            var choice = (BattleChoiceRequest<RuntimeCard>)_ctx.ActiveChoice;
            Assert.AreEqual(ChoiceSubmissionStatus.Accepted, _ctx.SubmitChoice(choice.Id, spare).Status);

            Assert.AreEqual(SlotPosition.Back, _ctx.Field.PositionOf(pending), "T22 예약 1회 소비");
            Assert.AreEqual(1, Count(Last, BattleEventKind.UnitSummoned));
            AssertNormalJu("T22 재개");
            AssertSettledClean("T22 재개 정착");
        }

        // ---------- T23·T60: 비상 중단 ----------

        [Test]
        public void T23_T60_EmergencyStopWithQueuedSummons_DiscardsReservationsAndPending_NoForcedSummon()
        {
            var unit = Token();
            Judge("EmergencyAfterReserve", c =>
            {
                Assert.AreEqual(SummonResult.Placed, c.Field.TrySummonAlly(unit, null, c));
                c.Queue.EmergencyCleanup("test emergency");
            });
            Assert.AreEqual(JudgmentResultCode.EmergencyStopped, Last.ResultCode);
            Assert.AreEqual(BattleOutcome.EmergencyStopped, _ctx.Outcome, "기존 EmergencyStopped 결과 확정 유지 (PM-R04)");
            Assert.IsNull(unit.EntityId, "강제 소환 0");
            Assert.AreEqual(0, _ctx.Field.ReservedAllySlotCount);
            Assert.AreEqual(0, _ctx.Field.QueuedAllySummonCount);
            Assert.IsFalse(BattleOutcomePersistence.ShouldOverwriteBattleEntryCheckpoint(_ctx.Outcome), "정상 저장 차단");
            Assert.IsFalse(_ctx.RunSettlementApplied, "정상 정산 차단");
        }

        // ---------- T29·EX-03: EntityId 보존 (REG-F02) ----------

        [Test]
        public void T29_EX03_NewUnitRejected_IdNull_ExistingIdUnitsKeepIdAndRegistration()
        {
            var placed = Ally(SlotPosition.Front);
            var token = Ally(SlotPosition.Middle);
            var oldSession = NewContext(7);
            var foreign = MonsterFactory.Token(4, 2, 0);
            Assert.AreEqual(SummonResult.Placed, oldSession.Field.TrySummonAlly(foreign, null, oldSession));
            oldSession.Queue.Process();
            Assert.IsTrue(foreign.EntityId.HasValue, "다른 전투에서 ID를 받은 개체");
            var foreignId = foreign.EntityId;

            // 폐기 ID: 전장에서 제거·폐기된 생존 개체
            var retiredUnit = Ally(SlotPosition.Back);
            var retiredId = retiredUnit.EntityId;
            Judge("Retire", c => new RemoveTokenAction { Token = retiredUnit }.Execute(c));
            Assert.IsFalse(_ctx.Ids.ValidateUnitReference(retiredUnit).IsValid, "폐기된 ID");

            var placedId = placed.EntityId;
            int next = _ctx.Ids.NextEntitySequence;
            var fresh = Token();
            Judge("Reject", c =>
            {
                new SummonAction { Unit = placed, Position = SlotPosition.Extra1 }.Execute(c);
                new SummonAction { Unit = foreign, Position = SlotPosition.Extra1 }.Execute(c);
                new SummonAction { Unit = retiredUnit, Position = SlotPosition.Extra1 }.Execute(c);
                new SummonAction { Unit = fresh, Position = SlotPosition.Front }.Execute(c);
            });

            Assert.AreEqual(placedId, placed.EntityId, "현재 ID 보존");
            Assert.AreEqual(SlotPosition.Front, _ctx.Field.PositionOf(placed));
            Assert.IsTrue(_ctx.Ids.ValidateUnitReference(placed).IsValid, "기존 등록 상태 보존");
            Assert.AreEqual(foreignId, foreign.EntityId, "이전 전투 ID 보존");
            Assert.AreEqual(retiredId, retiredUnit.EntityId, "폐기 ID 보존 (null로 초기화하지 않음)");
            Assert.IsNull(fresh.EntityId, "신규 미등록 개체 null 유지");
            Assert.AreEqual(next, _ctx.Ids.NextEntitySequence, "신규 등록 0");
            Assert.IsNull(_ctx.Field.At(TeamType.Player, SlotPosition.Extra1));
            CollectionAssert.AreEqual(new[] { "AlreadyRegistered", "AlreadyRegistered", "AlreadyRegistered", "SlotOccupied" },
                Details(Last, BattleEventKind.AllySummonFailed));
            Assert.AreSame(token, _ctx.Field.At(TeamType.Player, SlotPosition.Middle));
            AssertNormalJu("ID 보유 개체 거부");
        }

        // ---------- T32·T33·T34: 전장 무결성 검사 ----------

        [Test]
        public void T32_GhostAllyInjection_DetectedAtSettlement_EmergencyCleanup()
        {
            var ghost = Ally(SlotPosition.Front);
            Judge("Ghost", c => FixQa06Force.DropFromField(c, ghost));
            Assert.AreEqual(JudgmentResultCode.EmergencyStopped, Last.ResultCode);
            StringAssert.Contains("not on the field", Details(Last, BattleEventKind.EmergencyStopped).Single());
            Assert.AreEqual(BattleOutcome.EmergencyStopped, _ctx.Outcome);
        }

        [Test]
        public void T33_SameUnitInTwoSlots_DetectedAtSettlement_EmergencyCleanup()
        {
            var unit = Ally(SlotPosition.Front);
            Judge("Duplicate", c => FixQa06Force.Duplicate(c, unit, SlotPosition.Back));
            Assert.AreEqual(JudgmentResultCode.EmergencyStopped, Last.ResultCode);
            StringAssert.Contains("multiple slots", Details(Last, BattleEventKind.EmergencyStopped).Single());
        }

        [Test]
        public void T34_NormalSettlement_FieldAlliesAndActiveIdsConsistent()
        {
            FillField();
            var victim = _ctx.Allies[1];
            var card = InHand(SacMon);
            _ctx.Player.CurrentCrystal = 1;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay { Card = card, Sacrifices = new[] { victim } }));
            var onField = Enumerable.Range(0, 4).Select(i => _ctx.Field.At(TeamType.Player, (SlotPosition)i)).Where(u => u != null).ToList();
            CollectionAssert.AreEquivalent(_ctx.Allies.Where(a => !a.IsDead), onField, "Field = 생존 Allies");
            Assert.AreEqual(onField.Count, onField.Select(u => u.EntityId).Distinct().Count(), "활성 ID 중복 0");
            Assert.IsTrue(onField.All(u => _ctx.Ids.ValidateUnitReference(u).IsValid));
            AssertSettledClean("정상 정착");
        }

        // ---------- T37: 정상 경로 결정성 (승인 기준선 비교) ----------

        /// <summary>
        /// 같은 시드·입력의 정상 경로 서명: 사건 종류·대상 ID·상세, 공식 EntityId 발급 순번, 전투 RNG 소비 수.
        /// 기대 해시는 승인 기준선 develop bd67d01a에서 같은 시나리오로 측정한 값이다 (예약 ID 도입 전후 동일성).
        /// </summary>
        internal static string NormalPathSignature(int seed)
        {
            var t = new FixQa06AllyReservationPlacementTests();
            t._ctx = t.NewContext(seed);
            t._sink = new RecordingSink();
            t._ctx.Events.Sink = t._sink;
            var ctx = t._ctx;
            var a = t.Ally(SlotPosition.Front);
            t.Ally(SlotPosition.Middle);
            var free = t.InHand(SacMon);
            ctx.Player.CurrentCrystal = 1;
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(new CardPlay { Card = free, Sacrifices = new[] { a } }));
            t.Ally(SlotPosition.Front);
            t.Ally(SlotPosition.Extra1);
            var all = Enumerable.Range(0, 4).Select(i => (RuntimeMonster)ctx.Field.At(TeamType.Player, (SlotPosition)i)).ToArray();
            var full = t.InHand(SacMon);
            ctx.Player.CurrentCrystal = 1;
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(new CardPlay { Card = full, Sacrifices = new[] { all[2], all[3] } }));
            ctx.ExecuteJudgment(new JudgmentInputRecord("Tokens"), c => MonsterFactory.QueueSkeletons(c, 3, 4, 2), JudgmentInputKind.System);
            var dead = all[0];
            ctx.ExecuteJudgment(new JudgmentInputRecord("Kill"), c => c.Queue.EnqueueMain(new DamageAction
                { Source = c.Player, Target = dead, BaseDamage = 999, IgnoreDefense = true, IgnoreShield = true }), JudgmentInputKind.System);
            ctx.Player.CurrentCrystal = 5;
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(new CardPlay { Card = t.InHand("HOL_SKL_004"), ReviveTargets = new[] { dead.SourceCard } }));
            var sb = new System.Text.StringBuilder();
            foreach (var batch in t._sink.Batches)
            {
                sb.Append(batch.ResultCode).Append('#');
                foreach (var e in batch.Events)
                    sb.Append(e.Kind).Append(':').Append(e.TargetEntityId).Append(':').Append(e.DetailCode).Append(';');
                sb.Append('\n');
            }
            sb.Append("rng=").Append(ctx.Random.ConsumedCount).Append(" next=").Append(ctx.Ids.NextEntitySequence);
            return sb.ToString();
        }

        internal static string Sha256(string text)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(text))).Replace("-", "").ToLowerInvariant();
        }

        /// <summary>승인 기준선 bd67d01a에서 <see cref="NormalPathSignature"/>(31)로 측정한 SHA-256.</summary>
        private const string BaselineSignatureSha256 = "3656919e3971c7e4d32f8bec9628acd31932fc9207f2265002954eb584dc67eb";

        [Test]
        public void T37_NormalPath_SameSeedSameInput_RngAndEntityIdOrderMatchApprovedBaseline()
        {
            string first = NormalPathSignature(31);
            Assert.AreEqual(first, NormalPathSignature(31), "같은 시드·입력 반복 동일");
            TestContext.WriteLine(first);
            Assert.AreEqual(BaselineSignatureSha256, Sha256(first), "승인 기준선과 정상 경로 동일 (RNG·EntityId·사건)");
        }

        // ---------- T39~T45·EX-14: 선택·필수 희생 (AMB-01) ----------

        [Test]
        public void T39_OptionalSacrifice_ZeroSelected_SummonsNormally_NoSacrifice()
        {
            Ally(SlotPosition.Front);
            var card = InHand(OptMon);
            _ctx.Player.CurrentCrystal = 1;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay { Card = card, Sacrifices = new RuntimeMonster[0] }));
            Assert.AreEqual(OptMon, _ctx.Field.At(TeamType.Player, SlotPosition.Middle).DataId);
            Assert.AreEqual(0, _ctx.MetaSacrifices, "희생 보상 기준 0");
            Assert.AreEqual(0, Count(Last, BattleEventKind.AllySummonFailed));
            AssertNormalJu("선택 희생 0");
            AssertSettledClean("정상 정착");
        }

        [Test]
        public void T40_OptionalSacrifice_AllTargetsLostBeforeMain_StillSummons()
        {
            var victim = Ally(SlotPosition.Front);
            _ctx.Player.CrystalSpent += (b, a) =>
                _ctx.Queue.EnqueueMain(new DamageAction { Target = victim, BaseDamage = 999, IgnoreDefense = true, IgnoreShield = true });
            var card = InHand(OptMon);
            _ctx.Player.CurrentCrystal = 1;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay { Card = card, Sacrifices = new[] { victim } }));
            Assert.IsTrue(victim.IsDead);
            Assert.AreEqual(0, Count(Last, BattleEventKind.Sacrificed));
            Assert.AreEqual(OptMon, _ctx.Field.At(TeamType.Player, SlotPosition.Middle).DataId, "최소 0: 유효 예약으로 정상 소환");
            Assert.AreEqual(0, _ctx.MetaSacrifices);
            AssertNormalJu("선택 희생 대상 소실");
            AssertSettledClean("정상 정착");
        }

        [Test]
        public void T43_RequiredSacrifice_PreselectionBelowMinimum_RejectedZeroDelta()
        {
            var a = Ally(SlotPosition.Front);
            var before = Take();
            Assert.AreEqual(PlayResult.InvalidTarget, _ctx.PlayCard(new CardPlay { Card = InHand(SacMon), Sacrifices = new RuntimeMonster[0] }));
            Assert.AreEqual(PlayResult.InvalidTarget, _ctx.PlayCard(new CardPlay { Card = InHand(Sac2Mon), Sacrifices = new[] { a } }));
            var after = Take();
            Assert.AreEqual((before.Field, before.Reserved, before.NextEntity, before.Rng), (after.Field, after.Reserved, after.NextEntity, after.Rng), "사용 전 거부 0-delta");
            Assert.IsFalse(a.IsDead);
        }

        [Test]
        public void T44_T35_T36_EX14_RequiredSacrifice_FreeSlotReserved_ActualZero_FailsInsufficient_ReleasesNoRefundMovesOnce()
        {
            var victim = Ally(SlotPosition.Front);
            _ctx.Player.CrystalSpent += (b, a) =>
                _ctx.Queue.EnqueueMain(new DamageAction { Target = victim, BaseDamage = 999, IgnoreDefense = true, IgnoreShield = true });
            var card = InHand(SacMon);
            _ctx.Player.CurrentCrystal = 1;

            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay { Card = card, Sacrifices = new[] { victim } }));

            var batch = Last;
            Assert.AreEqual(1, Count(batch, BattleEventKind.AllySummonSlotReserved), "빈 칸 선예약");
            Assert.AreEqual(0, Count(batch, BattleEventKind.Sacrificed), "실제 희생 0");
            CollectionAssert.AreEqual(new[] { "InsufficientActualSacrifice" }, Details(batch, BattleEventKind.AllySummonFailed));
            CollectionAssert.AreEqual(new[] { "Middle" }, Details(batch, BattleEventKind.AllySummonSlotReleased), "소유 예약 해제");
            Assert.AreEqual(0, Count(batch, BattleEventKind.AllySummonSlotConsumed));
            Assert.IsFalse(_ctx.Allies.Any(a => a.DataId == SacMon), "소환 실패");
            Assert.AreEqual(0, _ctx.Player.CurrentCrystal, "T35 환불 0");
            Assert.AreEqual(CardZone.DiscardPile, card.Zone, "T36 사용 후 이동");
            Assert.AreEqual(1, Count(batch, BattleEventKind.CardMoved, e => e.CardInstanceId == card.InstanceId && e.DetailCode != null && e.DetailCode.EndsWith(">DiscardPile")), "정확히 1회");
            AssertNormalJu("빈 칸 선예약 희생 0");
            AssertSettledClean("정상 정착");
        }

        [Test]
        public void EX14_FullFieldActualZero_NoReservedSlot_VersusFreeSlotActualZero_Insufficient()
        {
            var allies = FillField();
            var victim = allies[2];
            _ctx.Player.CrystalSpent += (b, a) =>
                _ctx.Queue.EnqueueMain(new DamageAction { Target = victim, BaseDamage = 999, IgnoreDefense = true, IgnoreShield = true });
            _ctx.Player.CurrentCrystal = 1;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay { Card = InHand(SacMon), Sacrifices = new[] { victim } }));
            CollectionAssert.AreEqual(new[] { "NoReservedSlot" }, Details(Last, BattleEventKind.AllySummonFailed), "만석 실제 희생 0 → 예약 없음");
            Assert.AreEqual(0, Count(Last, BattleEventKind.AllySummonSlotReleased), "해제할 예약 없음");
            AssertSettledClean("만석 실패 정착");
            // 빈 칸 선예약 경로는 T44: InsufficientActualSacrifice + 해제
        }

        [Test]
        public void T45_RequiredTwo_PartialActualOne_FailsInsufficient_KeepsExistingSacrifice()
        {
            var first = Ally(SlotPosition.Front);
            var second = Ally(SlotPosition.Back);
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, first, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "KillSecond", x =>
                    x.Queue.EnqueueTrigger(new DamageAction { Target = second, BaseDamage = 999, IgnoreDefense = true, IgnoreShield = true })));
            var card = InHand(Sac2Mon);
            _ctx.Player.CurrentCrystal = 1;

            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay { Card = card, Sacrifices = new[] { first, second } }));

            Assert.AreEqual(1, Count(Last, BattleEventKind.Sacrificed), "실제 희생 1 (기존 희생 유지)");
            Assert.AreEqual(1, _ctx.MetaSacrifices);
            CollectionAssert.AreEqual(new[] { "InsufficientActualSacrifice" }, Details(Last, BattleEventKind.AllySummonFailed));
            Assert.AreEqual(1, Count(Last, BattleEventKind.AllySummonSlotReleased));
            Assert.IsFalse(_ctx.Allies.Any(a => a.DataId == Sac2Mon));
            Assert.AreEqual(0, _ctx.Player.CurrentCrystal, "환불 0");
            Assert.AreEqual(CardZone.DiscardPile, card.Zone);
            AssertNormalJu("최소 2 미달");
            AssertSettledClean("정상 정착");
        }

        // ---------- T41: 선택 희생 일부 성공 (필수 희생 fixture와 별도) ----------

        [Test]
        public void T41_OptionalSacrifice_PartialActualOne_SummonsNormally_RewardFromActualCount()
        {
            var first = Ally(SlotPosition.Front);
            var second = Ally(SlotPosition.Back);
            _ctx.Player.CrystalSpent += (b, a) =>
                _ctx.Queue.EnqueueMain(new DamageAction { Target = second, BaseDamage = 999, IgnoreDefense = true, IgnoreShield = true });
            var card = InHand(OptMon);
            _ctx.Player.CurrentCrystal = 1;

            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay { Card = card, Sacrifices = new[] { first, second } }));

            Assert.AreEqual(1, Count(Last, BattleEventKind.Sacrificed), "실제 희생 1");
            Assert.AreEqual(1, _ctx.MetaSacrifices, "보상 기준은 실제 희생 수");
            Assert.AreEqual(OptMon, _ctx.Field.At(TeamType.Player, SlotPosition.Middle).DataId, "최소 0: 정상 소환");
            Assert.AreEqual(0, Count(Last, BattleEventKind.AllySummonFailed));
            Assert.AreEqual(CardZone.OnField, card.Zone);
            AssertNormalJu("선택 희생 일부 성공");
            AssertSettledClean("정상 정착");
        }

        // ---------- T54: 토큰 다중 생성 중 일부 배치 실패 → 결과 사건 1회 ----------

        [Test]
        public void T54_MultiTokenCreation_OnePlacementFails_ResultRecordedOnce_RequestedVsActual()
        {
            var ally = Ally(SlotPosition.Front);
            Judge("Tokens", c =>
            {
                MonsterFactory.QueueSkeletons(c, 3, 4, 2);
                Assert.AreEqual(3, c.Field.ReservedAllySlotCount);
                FixQa06Force.MoveIntoSlot(c, ally, SlotPosition.Middle); // 정합 강제 점유: 첫 예약 칸 충돌
            });

            var created = Last.Events.Single(e => e.Kind == BattleEventKind.TokensCreated);
            Assert.AreEqual(((int?)3, (int?)2), (created.DeltaValue, created.AfterValue), "요청 3·실제 2");
            var placed = _ctx.Allies.Where(a => a.IsToken).ToList();
            Assert.AreEqual(2, placed.Count);
            Assert.AreEqual("TOKEN_SKELETON:" + string.Join(",", placed.Select(t => t.EntityId)), created.DetailCode, "ID 목록 = 실제 배치");
            Assert.AreSame(ally, _ctx.Field.At(TeamType.Player, SlotPosition.Middle), "덮어쓰기 0");
            CollectionAssert.AreEqual(new[] { "SlotOccupied" }, Details(Last, BattleEventKind.AllySummonFailed));
            AssertNormalJu("부분 성공");
            AssertSettledClean("정상 정착");
        }

        // ---------- T60: 비상 중단 뒤 새 전투 세션 누수 0 ----------

        [Test]
        public void T60_EmergencyStoppedBattle_NextSessionStartsClean_NoReservationLeak()
        {
            var owner = new Owner();
            Judge("Emergency", c =>
            {
                Assert.AreEqual(SummonResult.Placed, c.Field.TrySummonAlly(Token(), null, c));
                Assert.IsTrue(c.Field.TryReserveAllySlot(c, null, AllyReservationKind.FieldFusion, owner, out _));
                c.Queue.EmergencyCleanup("test emergency");
            });
            Assert.AreEqual(BattleOutcome.EmergencyStopped, _ctx.Outcome);
            Assert.AreEqual(0, _ctx.Field.ReservedAllySlotCount);
            Assert.AreEqual(0, _ctx.Field.QueuedAllySummonCount);

            var next = NewContext(31, BattleIdRegistry.CreateStandalone("STANDALONE", 2));
            Assert.AreEqual(0, next.Field.ReservedAllySlotCount, "새 세션 예약 0");
            var unit = Token();
            Assert.AreEqual(SummonResult.Placed, next.Field.TrySummonAlly(unit, null, next));
            next.Queue.Process();
            Assert.AreEqual(SlotPosition.Front, next.Field.PositionOf(unit), "새 세션 정상 배치");
            Assert.IsTrue(next.Field.VerifyAllyFieldInvariants(next, settled: true, out string failure), failure);
        }

        // ---------- T55·EX-05·EX-06·EX-13: 부활 ----------

        [Test]
        public void EX05_T55_EX13_AllEmptySlotsReserved_ReviveNoSlot_CardMarkGraveyardUnchanged()
        {
            var a = Ally(SlotPosition.Front);
            Judge("Kill", c => c.Queue.EnqueueMain(new DamageAction { Source = c.Player, Target = a, BaseDamage = 999, IgnoreDefense = true, IgnoreShield = true }));
            var card = a.SourceCard;
            var mark = card.DeathMark;
            int graveyard = _ctx.Graveyard.Count;
            var holder = new Owner();
            var tokens = new List<AllyReservationToken>();
            Judge("ReviveIntoReserved", c =>
            {
                while (c.Field.TryReserveAllySlot(c, null, AllyReservationKind.NormalSummon, holder, out var t)) tokens.Add(t);
                c.Queue.EnqueueMain(new ReviveAction { Card = card, ExpectedMark = mark });
                c.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "ReleaseHolder", x =>
                {
                    foreach (var t in tokens) Assert.IsTrue(x.Field.TryReleaseAllyReservation(x, t, AllyReservationKind.NormalSummon, holder));
                }));
            });

            Assert.AreEqual(4, tokens.Count, "빈 칸 전부 예약");
            CollectionAssert.AreEqual(new[] { "NoSlot" }, Details(Last, BattleEventKind.ReviveFailed), "기존 NoSlot (PM-R03)");
            Assert.AreEqual(0, Count(Last, BattleEventKind.AllySummonFailed), "EX-13 부활 실패를 AllySummonFailed로 바꾸지 않음");
            Assert.AreEqual(CardZone.DiscardPile, card.Zone, "카드 무변경");
            Assert.AreSame(mark, card.DeathMark, "사망 표식 무변경");
            Assert.AreEqual(graveyard, _ctx.Graveyard.Count, "Graveyard 무변경");
            AssertNormalJu("부활 칸 없음");
            AssertSettledClean("정상 정착");
        }

        [Test]
        public void EX06_ReviveCommitInternalFailure_EmergencyStop_ReservationCleared_NoNormalSettlement()
        {
            var a = Ally(SlotPosition.Front, TraitMon);
            Judge("Kill", c => c.Queue.EnqueueMain(new DamageAction { Source = c.Player, Target = a, BaseDamage = 999, IgnoreDefense = true, IgnoreShield = true }));
            var card = a.SourceCard;
            // 배치 확정 단계의 내부 예외 주입: 부활 개체의 특성 구독(OnPlaced)이 던지게 한다. 제품 코드 우회 API 없음.
            _ctx.Cards.Get(TraitMon).OfficialMonsterTraits = ThrowingBundle();
            _ctx.Player.CurrentCrystal = 5;
            int revivedEvents = 0;
            _ctx.Triggers.AllySummoned += (c, m) => revivedEvents++;

            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay { Card = InHand("HOL_SKL_004"), ReviveTargets = new[] { card } }));

            Assert.AreEqual(JudgmentResultCode.EmergencyStopped, Last.ResultCode, "비상 중단");
            StringAssert.Contains("ally placement commit failed", Details(Last, BattleEventKind.EmergencyStopped).Single());
            Assert.AreEqual(0, Count(Last, BattleEventKind.Revived), "부활 성공 사건 0");
            Assert.AreEqual(0, _ctx.Field.ReservedAllySlotCount, "소유 예약 정리");
            Assert.AreEqual(BattleOutcome.EmergencyStopped, _ctx.Outcome);
            Assert.IsFalse(BattleOutcomePersistence.ShouldOverwriteBattleEntryCheckpoint(_ctx.Outcome), "정상 저장 차단");
        }

        // ---------- EX-09·EX-10: 배치 확정 내부 예외 ----------

        [Test]
        public void EX09_RegisterUnitInternalFailure_NoSuccessEventTraitsOrCallbacks_EmergencyStop()
        {
            var broken = new RuntimeMonster("BROKEN", "BROKEN", 5, 1, 0, null);
            // RegisterUnit 내부 예외 주입: 생성 뒤 정의 ID를 공백으로 바꿔 StaticContentId 생성이 실패하게 한다 (Reflection, 테스트 전용).
            typeof(RuntimeUnit).GetProperty(nameof(RuntimeUnit.DataId)).SetValue(broken, " ");
            bool onPlaced = false;
            int summonedTriggers = 0;
            _ctx.Triggers.AllySummoned += (c, m) => summonedTriggers++;
            Judge("BrokenCommit", c => new SummonAction { Unit = broken, Position = SlotPosition.Front, OnPlaced = _ => onPlaced = true }.Execute(c));

            Assert.AreEqual(JudgmentResultCode.EmergencyStopped, Last.ResultCode);
            Assert.AreEqual(0, Count(Last, BattleEventKind.UnitSummoned), "성공 사건 0");
            Assert.AreEqual(0, Count(Last, BattleEventKind.AllySummonFailed), "정상 0-delta 거부로 위장하지 않음");
            Assert.IsFalse(onPlaced, "성공 콜백 0");
            Assert.AreEqual(0, summonedTriggers, "후속 특성·트리거 0");
            Assert.AreEqual(BattleOutcome.EmergencyStopped, _ctx.Outcome, "정상 정착 차단");
        }

        [Test]
        public void EX10_TraitOnPlacedInternalFailure_EmergencyStop_NoNormalSettlement()
        {
            var unit = Token();
            unit.OfficialTraitState = new OfficialMonsterTraitState(ThrowingBundle());
            int summonedTriggers = 0;
            _ctx.Triggers.AllySummoned += (c, m) => summonedTriggers++;
            Judge("TraitThrows", c => c.Field.TrySummonAlly(unit, null, c));
            Assert.AreEqual(JudgmentResultCode.EmergencyStopped, Last.ResultCode);
            StringAssert.Contains("ally placement commit failed", Details(Last, BattleEventKind.EmergencyStopped).Single());
            Assert.AreEqual(0, Count(Last, BattleEventKind.UnitSummoned), "성공 사건 0");
            Assert.AreEqual(0, summonedTriggers);
            Assert.AreEqual(0, _ctx.Field.ReservedAllySlotCount, "비상 폐기");
            Assert.AreEqual(BattleOutcome.EmergencyStopped, _ctx.Outcome);
            Assert.IsFalse(BattleOutcomePersistence.ShouldOverwriteBattleEntryCheckpoint(_ctx.Outcome));
        }

        [Test]
        public void EX10b_OnPlacedCallbackFailure_EmergencyStop_NoNormalSettlement()
        {
            Judge("OnPlacedThrows", c => c.Field.TrySummonAlly(Token(), null, c, _ => throw new InvalidOperationException("injected")));
            Assert.AreEqual(JudgmentResultCode.EmergencyStopped, Last.ResultCode);
            StringAssert.Contains("summon placement callback failed", Details(Last, BattleEventKind.EmergencyStopped).Single());
            Assert.AreEqual(BattleOutcome.EmergencyStopped, _ctx.Outcome);
            Assert.IsFalse(BattleOutcomePersistence.ShouldOverwriteBattleEntryCheckpoint(_ctx.Outcome));
        }

        // ---------- EXEC-02 PM-FIX-01: 희생 예약 소환 확정 단계별 내부 예외 — 소비 사건 = 실제 소비 ----------

        /// <summary>희생 몬스터 카드를 쓰고, 희생 사망 트리거(소환 Main 앞)에서 소환 개체·카드에 내부 예외를 주입한다.</summary>
        private (RuntimeCard card, RuntimeMonster summon) PlaySacrificeWithInjection(Action<RuntimeMonster, RuntimeCard> inject)
        {
            var victim = Ally(SlotPosition.Front);
            var card = InHand(SacMon);
            RuntimeMonster summon = null;
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, victim, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "Inject", x =>
                {
                    summon = x.ActiveSacrificeSession.Summon;
                    inject(summon, card);
                }));
            _ctx.Player.CurrentCrystal = 1;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay { Card = card, Sacrifices = new[] { victim } }));
            Assert.IsTrue(victim.IsDead, "희생은 이미 일어났다 (롤백 없음)");
            return (card, summon);
        }

        [Test]
        public void E02_SacrificeSummon_RegisterUnitFailsBeforeConsumption_NoConsumedEvent_EmergencyStop()
        {
            var (_, summon) = PlaySacrificeWithInjection((m, c) =>
                typeof(RuntimeUnit).GetProperty(nameof(RuntimeUnit.DataId)).SetValue(m, " "));

            var batch = Last;
            Assert.AreEqual(JudgmentResultCode.EmergencyStopped, batch.ResultCode);
            StringAssert.Contains("ally placement commit failed", Details(batch, BattleEventKind.EmergencyStopped).Single());
            Assert.AreEqual(0, Count(batch, BattleEventKind.AllySummonSlotConsumed), "실제 소비 전 실패: 허위 소비 사건 0");
            Assert.AreEqual(0, Count(batch, BattleEventKind.UnitSummoned));
            Assert.AreEqual(0, Count(batch, BattleEventKind.AllySummonFailed), "내부 예외를 정상 실패로 위장하지 않음");
            Assert.IsNull(summon.EntityId, "ID 발급 0");
            Assert.IsFalse(_ctx.Allies.Contains(summon));
            Assert.AreEqual(0, _ctx.Field.ReservedAllySlotCount, "비상 폐기");
            Assert.AreEqual(BattleOutcome.EmergencyStopped, _ctx.Outcome, "정상 정착·정산 차단");
            Assert.IsFalse(BattleOutcomePersistence.ShouldOverwriteBattleEntryCheckpoint(_ctx.Outcome), "정상 저장 차단");
        }

        [Test]
        public void E02_SacrificeSummon_TraitAttachFailsAfterConsumption_ConsumedOnceMatchesState_EmergencyStop()
        {
            var (_, summon) = PlaySacrificeWithInjection((m, c) => m.OfficialTraitState = new OfficialMonsterTraitState(ThrowingBundle()));

            var batch = Last;
            Assert.AreEqual(JudgmentResultCode.EmergencyStopped, batch.ResultCode);
            StringAssert.Contains("ally placement commit failed", Details(batch, BattleEventKind.EmergencyStopped).Single());
            Assert.IsTrue(summon.EntityId.HasValue, "예약 소비·ID 발급은 실제로 일어났다");
            CollectionAssert.AreEqual(new[] { "Middle" }, Details(batch, BattleEventKind.AllySummonSlotConsumed), "실제 소비와 소비 사건 1회 일치");
            Assert.AreEqual(0, Count(batch, BattleEventKind.UnitSummoned), "성공 사건·트리거 0");
            Assert.AreEqual(0, Count(batch, BattleEventKind.AllySummonFailed));
            Assert.AreEqual(BattleOutcome.EmergencyStopped, _ctx.Outcome);
            Assert.IsFalse(BattleOutcomePersistence.ShouldOverwriteBattleEntryCheckpoint(_ctx.Outcome));
        }

        [Test]
        public void E02_SacrificeSummon_OnPlacedCallbackFails_PlacedAndConsumedOnce_EmergencyStop()
        {
            // 카드 연결 콜백(PlaceUsedMonster) 내부 예외: 사용 중 카드가 InUse가 아니게 만든다 (internal setter, 테스트 전용).
            var (card, summon) = PlaySacrificeWithInjection((m, c) => c.Zone = CardZone.Hand);

            var batch = Last;
            Assert.AreEqual(JudgmentResultCode.EmergencyStopped, batch.ResultCode);
            StringAssert.Contains("summon placement callback failed", Details(batch, BattleEventKind.EmergencyStopped).Single());
            Assert.AreEqual(SlotPosition.Middle, _ctx.Field.PositionOf(summon), "배치는 이미 확정됐다");
            CollectionAssert.AreEqual(new[] { "Middle" }, Details(batch, BattleEventKind.AllySummonSlotConsumed), "소비 사건 1회");
            Assert.AreEqual(1, Count(batch, BattleEventKind.UnitSummoned), "UnitSummoned은 콜백 앞에 이미 기록됐다 (삭제·위장 없음)");
            Assert.AreEqual(0, Count(batch, BattleEventKind.AllySummonFailed), "내부 예외를 정상 실패로 위장하지 않음 (EXEC-03 `PM-CHECK-03`)");
            int consumed = batch.Events.First(e => e.Kind == BattleEventKind.AllySummonSlotConsumed).Sequence;
            int summoned = batch.Events.First(e => e.Kind == BattleEventKind.UnitSummoned).Sequence;
            Assert.Less(consumed, summoned, "소비 → 배치 사건 순서");
            Assert.AreEqual(BattleOutcome.EmergencyStopped, _ctx.Outcome);
            Assert.IsFalse(BattleOutcomePersistence.ShouldOverwriteBattleEntryCheckpoint(_ctx.Outcome));
        }

        // ---------- EX-11·EX-12: 정착 전후 검사 ----------

        [Test]
        public void EX11_LegitimateSacrificeSessionReservationAtQueueDrain_NoFalsePositive_SettledToZero()
        {
            // 희생 세션이 소유 예약을 가진 채 큐가 비는 상태 (세션 소비 Main 없음). 예약 사건을 원인으로 둔다 (기존 희생 예약 기록과 같은 형식).
            CardSacrificeSession session = null;
            Judge("OpenSession", c =>
            {
                session = new CardSacrificeSession { ReservationKind = AllyReservationKind.SacrificeMonster, SacrificeMin = 1 };
                c.BeginSacrificeSession(session);
                Assert.IsTrue(c.Field.TryReserveAllySlot(c, SlotPosition.Back, session.ReservationKind, session, out var token));
                session.Reservation = token;
                var reserved = c.Events.RecordEvent(BattleEventStage.Primary, BattleEventKind.AllySummonSlotReserved, BattleEventSource.Sacrifice,
                    detailCode: token.Slot.ToString());
                c.Events.PushCause(reserved.Sequence);
            });

            AssertNormalJu("합법 희생 세션: 정착 전 오탐 0");
            CollectionAssert.AreEqual(new[] { "Back" }, Details(Last, BattleEventKind.AllySummonSlotReleased), "기존 정착 해제");
            AssertSettledClean("정착 후 잔존 예약 0");
        }

        /// <summary>
        /// EXEC-02 `PM-CHECK-02`: EX-11과 같은 합법 희생 세션 예약이지만 정착 시점에 원인 사건이 없는 상태.
        /// 실제 카드 JU도 카드 사용 원인(`PushCause`)을 큐 처리 전에 닫으므로, 이런 상태가 생기면 정착 시점의 원인 스택은 비어 있다.
        /// 해제 사건은 다른 예약 해제 경로와 같은 규칙(원인 있으면 Derived, 없으면 Primary)으로 남고 JU 무결성을 지킨다.
        /// </summary>
        [Test]
        public void EX11_NoCauseAtSettlement_ReleasedAsPrimary_BatchIntegrityKept_SettledToZero()
        {
            Judge("OpenSessionNoCause", c =>
            {
                var session = new CardSacrificeSession { ReservationKind = AllyReservationKind.SacrificeMonster, SacrificeMin = 1 };
                c.BeginSacrificeSession(session);
                Assert.IsTrue(c.Field.TryReserveAllySlot(c, SlotPosition.Back, session.ReservationKind, session, out var token));
                session.Reservation = token;
                Assert.IsNull(c.Events.CurrentCauseSequence, "원인 사건 없음");
            });

            AssertNormalJu("원인 없는 정착: 예외·비상 중단 0");
            var released = Last.Events.Single(e => e.Kind == BattleEventKind.AllySummonSlotReleased);
            Assert.AreEqual(("Back", BattleEventStage.Primary, (int?)null), (released.DetailCode, released.Stage, released.CauseSequence));
            AssertSettledClean("정착 후 잔존 예약 0");
        }

        [Test]
        public void EX12_NonSacrificeReservationLeak_AtNormalSettlement_EmergencyCleanup()
        {
            Judge("Leak", c => Assert.IsTrue(c.Field.TryReserveAllySlot(c, null, AllyReservationKind.FieldFusion, new Owner(), out _)));
            Assert.AreEqual(JudgmentResultCode.EmergencyStopped, Last.ResultCode);
            StringAssert.Contains("reservation leak", Details(Last, BattleEventKind.EmergencyStopped).Single());
            Assert.AreEqual(0, _ctx.Field.ReservedAllySlotCount, "비상 중단 예약 폐기");
            Assert.AreEqual(BattleOutcome.EmergencyStopped, _ctx.Outcome);
        }

        // ---------- T59: 적 충원 예약 독립 (INV-EX-03) ----------

        [Test]
        public void T59_INVEX03_EnemyReinforcementReservation_IndependentFromAllyChecks()
        {
            Assert.IsTrue(_ctx.Field.TryReserveEnemySlot(SlotPosition.Front));
            Assert.IsTrue(_ctx.Field.VerifyAllyFieldInvariants(_ctx, settled: true, out string failure), failure);
            Assert.AreEqual(0, _ctx.Field.ReservedAllySlotCount, "적 충원 예약은 아군 예약 수에 포함되지 않음");
            Assert.AreEqual(1, _ctx.Field.ReservedEnemySlotCount);
            Assert.IsTrue(_ctx.Field.ReleaseEnemySlotReservation(SlotPosition.Front));
        }

        private sealed class RecordingSink : IBattleEventSink
        {
            public readonly List<JudgmentEventBatch> Batches = new List<JudgmentEventBatch>();
            public void OnJudgmentSettled(JudgmentEventBatch batch) => Batches.Add(batch);
        }
    }
}
