using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-025A ELE 융합 계약 (`RD-09` §3 F01~F05, §4 F06~F10·R3-C, §5 L01~L05, §8, §10 T9-01~11·20~22·24, T7-31, T8-11, T21-02).
    /// 융합은 ELE 소유 스킬 카드 사용 JU의 융합 Main이다. 전장 융합은 재료 칸 중 첫 칸에 카드 없는 새 결과 개체를 놓고,
    /// 만석 손패 융합은 전투 생성 결과 카드를 손패에 넣는다. 재료 이탈은 사망·희생이 아니다 (F08).
    /// 공식 레시피·융합 카드(RD-15)는 아직 제품 데이터가 아니므로 테스트 전용 정의와 레시피를 쓴다.
    /// </summary>
    [Category("IMP_025A")]
    public class Imp025aEleFusionContractTests
    {
        private const string FuseCard = "ELE_TEST_FUSE";
        private const string NecFuseCard = "NEC_TEST_FUSE";
        private const string MatA = "ELE_TEST_MAT_A";
        private const string MatB = "ELE_TEST_MAT_B";
        private const string MatEx = "ELE_TEST_MAT_EX";
        private const string Result = "ELE_TEST_RESULT";
        private const string Token = "TOKEN_SKELETON";

        private BattleContext _ctx;
        private RecordingSink _sink;
        private RuntimeEnemy _enemy;

        [SetUp]
        public void SetUp()
        {
            _ctx = new BattleContext(41);
            _ctx.Cards = StageOneCards.Create();
            AddTestContent(_ctx.Cards);
            _ctx.Fusion = TestRecipes();
            _ctx.Player = new RuntimePlayer("P", 80, new RuntimeDeck(new RuntimeCard[0], _ctx.Random));
            _enemy = new RuntimeEnemy("E1", "ENE_TEST", 999, 0, 0, false);
            _ctx.Field.PlaceEnemy(_enemy, SlotPosition.Front, _ctx);
            _ctx.BeginTurn();
            _ctx.Player.ResetCrystalForTurn();
            _sink = new RecordingSink();
            _ctx.Events.Sink = _sink;
        }

        private static readonly string[] Recipes = { "FUS_T_AB", "FUS_T_TOKEN", "FUS_T_AA", "FUS_T_EXB" };

        private static void AddTestContent(CardCatalog cards)
        {
            cards.Add(new CardDefinition { Id = FuseCard, Class = "ELE", Type = CardType.Skill, Cost = 1, FusionRecipeIds = Recipes.ToList() });
            cards.Add(new CardDefinition { Id = NecFuseCard, Class = "NEC", Type = CardType.Skill, Cost = 1, FusionRecipeIds = Recipes.ToList() });
            cards.Add(new CardDefinition { Id = MatA, Class = "ELE", Type = CardType.Monster, Cost = 1, Hp = 6, Atk = 2 });
            cards.Add(new CardDefinition { Id = MatB, Class = "ELE", Type = CardType.Monster, Cost = 1, Hp = 7, Atk = 3 });
            cards.Add(new CardDefinition { Id = MatEx, Class = "ELE", Type = CardType.Monster, Cost = 1, Hp = 5, Atk = 1, Exhaust = true });
            // 결과 정의에 Ethereal을 둬서 L04(턴 종료 유지가 Ethereal보다 우선)를 함께 확인한다.
            cards.Add(new CardDefinition { Id = Result, Class = "ELE", Type = CardType.Monster, Cost = 2, Hp = 14, Atk = 5, Def = 1, Ethereal = true });
        }

        private static FusionCatalog TestRecipes()
        {
            var catalog = new FusionCatalog();
            catalog.AddFixed("FUS_T_AB", MatA, MatB, Result);
            catalog.AddFixed("FUS_T_TOKEN", Token, MatA, Result);
            catalog.AddFixed("FUS_T_AA", MatA, MatA, Result);
            catalog.AddFixed("FUS_T_EXB", MatEx, MatB, Result);
            return catalog;
        }

        // ---------- 도우미 ----------

        private RuntimeCard InHand(string cardId)
        {
            var card = _ctx.Cards.Get(cardId).CreateCard(_ctx.Player.Deck.NextInstanceId(), false);
            Assert.IsTrue(_ctx.Player.Deck.AddToHand(card), cardId);
            return card;
        }

        private RuntimeMonster Ally(string cardId, SlotPosition pos)
        {
            var card = InHand(cardId);
            _ctx.Player.CurrentCrystal += card.Cost;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(card, null, pos), cardId);
            return (RuntimeMonster)_ctx.Field.At(TeamType.Player, pos);
        }

        private void FillField()
        {
            foreach (var pos in new[] { SlotPosition.Front, SlotPosition.Middle, SlotPosition.Back, SlotPosition.Extra1 })
                if (_ctx.Field.At(TeamType.Player, pos) == null) Ally("NEC_MON_001", pos);
        }

        private PlayResult FieldFuse(string recipe, params RuntimeMonster[] materials) =>
            FieldFuseWith(InHand(FuseCard), recipe, materials);

        private PlayResult FieldFuseWith(RuntimeCard card, string recipe, params RuntimeMonster[] materials) =>
            _ctx.PlayCard(new CardPlay
            {
                Card = card,
                Fusion = new FusionRequest { Mode = FusionMode.Field, RecipeId = recipe, FieldMaterials = materials }
            });

        private PlayResult HandFuseWith(RuntimeCard card, string recipe, params RuntimeCard[] materials) =>
            _ctx.PlayCard(new CardPlay
            {
                Card = card,
                Fusion = new FusionRequest { Mode = FusionMode.Hand, RecipeId = recipe, HandMaterials = materials }
            });

        private RuntimeMonster FusionResultOnField() => _ctx.Allies.SingleOrDefault(a => !a.IsDead && a.IsFusionResult);

        private JudgmentEventBatch Last => _sink.Batches[_sink.Batches.Count - 1];

        private static IEnumerable<BattleEventRecord> Of(JudgmentEventBatch batch, BattleEventKind kind) =>
            batch.Events.Where(e => e.Kind == kind);

        /// <summary>① 거부의 무변화 스냅숏: Crystal·손패·영역·아군·난수·사건 묶음 수 (RD-09 F04, RD01-J08).</summary>
        private sealed class Snapshot
        {
            public int Crystal, Batches, Allies, Reserved;
            public long Rng;
            public RuntimeCard[] Hand, Discard, Exhaust;
        }

        private Snapshot Take() => new Snapshot
        {
            Crystal = _ctx.Player.CurrentCrystal, Batches = _sink.Batches.Count, Allies = _ctx.Allies.Count,
            Reserved = _ctx.Field.ReservedAllySlotCount, Rng = _ctx.Random.ConsumedCount,
            Hand = _ctx.Player.Deck.Hand.ToArray(), Discard = _ctx.Player.Deck.DiscardPile.ToArray(),
            Exhaust = _ctx.Player.Deck.ExhaustPile.ToArray()
        };

        private void AssertUnchanged(Snapshot s, string because)
        {
            Assert.AreEqual(s.Crystal, _ctx.Player.CurrentCrystal, because + ": Crystal");
            Assert.AreEqual(s.Batches, _sink.Batches.Count, because + ": 사건");
            Assert.AreEqual(s.Allies, _ctx.Allies.Count, because + ": 아군");
            Assert.AreEqual(s.Reserved, _ctx.Field.ReservedAllySlotCount, because + ": 예약");
            Assert.AreEqual(s.Rng, _ctx.Random.ConsumedCount, because + ": 난수");
            CollectionAssert.AreEqual(s.Hand, _ctx.Player.Deck.Hand, because + ": 손패");
            CollectionAssert.AreEqual(s.Discard, _ctx.Player.Deck.DiscardPile, because + ": 버린 더미");
            CollectionAssert.AreEqual(s.Exhaust, _ctx.Player.Deck.ExhaustPile, because + ": 소멸");
        }

        // ---------- 전장 융합 (F02·F06·F07·F08·F10, T9-01·T9-24) ----------

        [Test]
        public void T9_01_T9_24_FieldFusion_FirstMaterialSlot_MaterialsExhaustedOnce_ResultPlacedOnce_ReservationZero()
        {
            var a = Ally(MatA, SlotPosition.Middle);
            var b = Ally(MatB, SlotPosition.Back);
            int summoned = 0, fused = 0;
            _ctx.Triggers.AllySummoned += (c, m) => summoned++;
            _ctx.Triggers.Register(TriggerEventKind.AllyFused, TriggerEffectClass.Other, null, (c, info) => { fused++; return null; });
            _ctx.Player.CurrentCrystal = 3;
            long rng = _ctx.Random.ConsumedCount;
            var aId = a.EntityId; var bId = b.EntityId;

            Assert.AreEqual(PlayResult.Ok, FieldFuse("FUS_T_AB", b, a));

            var result = FusionResultOnField();
            Assert.IsNotNull(result);
            Assert.AreEqual(Result, result.DataId);
            Assert.AreEqual(SlotPosition.Middle, _ctx.Field.PositionOf(result), "재료 칸 중 슬롯 순서상 첫 칸 (F02·F07)");
            Assert.IsNull(_ctx.Field.At(TeamType.Player, SlotPosition.Front), "확보 칸 밖의 빈 칸은 쓰지 않는다 (T9-24)");
            Assert.IsNull(result.SourceCard, "전장 융합 결과는 연결 카드가 없다 (L01)");
            Assert.AreEqual((14, 14), (result.CurrentHP, result.MaxHP.FinalValue));
            Assert.AreNotEqual(aId, result.EntityId);
            Assert.AreNotEqual(bId, result.EntityId);
            Assert.AreEqual(2, _ctx.Player.CurrentCrystal, "융합 카드 자신의 비용 1만 한 번 (F05)");
            Assert.AreEqual(CardZone.ExhaustPile, a.SourceCard.Zone);
            Assert.AreEqual(CardZone.ExhaustPile, b.SourceCard.Zone);
            Assert.IsFalse(_ctx.Allies.Contains(a) || _ctx.Allies.Contains(b));
            Assert.IsFalse(a.IsDead || b.IsDead, "재료 이탈은 사망이 아니다 (F08)");
            Assert.IsFalse(_ctx.Graveyard.Contains(a) || _ctx.Graveyard.Contains(b));
            Assert.AreEqual(0, _ctx.Field.ReservedAllySlotCount, "정상 정착 잔존 확보 0 (F07)");
            Assert.AreEqual(1, summoned, "결과 배치 OnSummon 1회 (F10)");
            Assert.AreEqual(1, fused, "융합 전용 사건 1회");
            Assert.AreEqual(rng, _ctx.Random.ConsumedCount, "고정 레시피는 난수를 쓰지 않는다 (F04)");

            var batch = Last;
            var used = Of(batch, BattleEventKind.CardUsed).Single();
            var executed = Of(batch, BattleEventKind.FusionExecuted).Single();
            var removed = Of(batch, BattleEventKind.FusionMaterialRemoved).ToList();
            var summon = Of(batch, BattleEventKind.UnitSummoned).Single();
            var created = Of(batch, BattleEventKind.FusionResultCreated).Single();
            Assert.AreEqual(2, removed.Count);
            Assert.AreEqual(aId, removed[0].TargetEntityId, "재료는 슬롯 순서대로 제거한다 (§4)");
            Assert.AreEqual(bId, removed[1].TargetEntityId);
            Assert.That(used.Sequence < executed.Sequence && executed.Sequence < removed[0].Sequence
                && removed[1].Sequence < summon.Sequence && summon.Sequence < created.Sequence);
            Assert.AreEqual(2, batch.Events.Count(e => e.Kind == BattleEventKind.CardMoved && e.DetailCode == "OnField>ExhaustPile"
                && e.ResolutionReason == "FusionMaterial"));
            Assert.AreEqual(1, Of(batch, BattleEventKind.AllySummonSlotReserved).Count());
            Assert.AreEqual(1, Of(batch, BattleEventKind.AllySummonSlotConsumed).Count());
            // FIX-QA-06 EXEC-03 `PM-FIX-02`: 소비 사건 기록 시점을 옮긴 뒤에도 정상 순서 재료 제거 → 예약 → 소비 → 배치 → 결과 생성은 같다.
            var reservedEv = Of(batch, BattleEventKind.AllySummonSlotReserved).Single();
            var consumedEv = Of(batch, BattleEventKind.AllySummonSlotConsumed).Single();
            Assert.That(removed[0].Sequence < reservedEv.Sequence && reservedEv.Sequence < consumedEv.Sequence
                && consumedEv.Sequence < summon.Sequence && summon.Sequence < created.Sequence);
            Assert.AreEqual((consumedEv.DetailCode, consumedEv.TargetEntityId), (summon.DetailCode, summon.TargetEntityId), "같은 칸·같은 결과 개체");
            Assert.AreEqual(0, Of(batch, BattleEventKind.UnitDied).Count() + Of(batch, BattleEventKind.Sacrificed).Count()
                + Of(batch, BattleEventKind.DeathMarkAdded).Count());

            // 이후 일반 소환은 융합 전용 사건을 만들지 않는다 (F10)
            Ally("NEC_MON_001", SlotPosition.Front);
            Assert.AreEqual(1, fused);
            Assert.AreEqual(2, summoned);
        }

        // ---------- 만석 손패 융합 (F03·F09·L04, T9-02·T9-03) ----------

        [Test]
        public void T9_02_HandFusion_FullField_ResultRetainedAcrossTurns_CountsTowardHandLimit()
        {
            FillField();
            var card = InHand(FuseCard);
            var a = InHand(MatA);
            var b = InHand(MatB);
            for (int i = 0; i < 7; i++) InHand("NEU_MON_002");
            Assert.AreEqual(10, _ctx.Player.Deck.Hand.Count);
            int summoned = 0, fused = 0;
            _ctx.Triggers.AllySummoned += (c, m) => summoned++;
            _ctx.Triggers.Register(TriggerEventKind.AllyFused, TriggerEffectClass.Other, null, (c, info) => { fused++; return null; });
            var field = Enumerable.Range(0, 4).Select(i => _ctx.Field.At(TeamType.Player, (SlotPosition)i)).ToArray();
            _ctx.Player.CurrentCrystal = 3;

            Assert.AreEqual(PlayResult.Ok, HandFuseWith(card, "FUS_T_AB", a, b));

            var result = _ctx.Player.Deck.Hand.Single(c => c.IsBattleFusionResult);
            Assert.AreEqual(Result, result.CardId);
            Assert.IsTrue(result.BattleCardId.HasValue, "전투 생성 카드 ID만 발급 (L01)");
            Assert.IsFalse(result.IsFromRunDeck);
            Assert.AreEqual(8, _ctx.Player.Deck.Hand.Count, "재료를 먼저 옮겨 상한 안에 결과를 둔다 (F09)");
            Assert.AreEqual((CardZone.ExhaustPile, CardZone.ExhaustPile), (a.Zone, b.Zone));
            Assert.AreEqual(0, summoned, "손패 생성에는 등장 효과가 없다 (F10)");
            Assert.AreEqual(1, fused);
            CollectionAssert.AreEqual(field, Enumerable.Range(0, 4).Select(i => _ctx.Field.At(TeamType.Player, (SlotPosition)i)).ToArray(),
                "손패 융합은 슬롯에 접근하지 않는다");
            Assert.AreEqual(0, _ctx.Field.ReservedAllySlotCount);
            Assert.AreEqual(0, Of(Last, BattleEventKind.UnitSummoned).Count());
            Assert.AreEqual(2, Last.Events.Count(e => e.Kind == BattleEventKind.CardMoved && e.DetailCode == "Hand>ExhaustPile"
                && e.ResolutionReason == "FusionMaterial"));

            for (int turn = 0; turn < 2; turn++)
            {
                Assert.AreEqual(BattleOutcome.None, _ctx.EndPlayerTurn());
                _ctx.StartPlayerTurn();
                Assert.AreEqual(CardZone.Hand, result.Zone, "턴 종료에 유지, Ethereal 이동 없음 (L04)");
            }
            while (_ctx.Player.Deck.Hand.Count < RuntimeDeck.HandLimit) InHand("NEU_MON_002");
            var extra = _ctx.Cards.Get("NEU_MON_002").CreateCard(_ctx.Player.Deck.NextInstanceId(), false);
            Assert.IsFalse(_ctx.Player.Deck.AddToHand(extra), "결과 카드도 손패 상한 10에 포함된다");
            Assert.AreEqual(CardZone.Hand, result.Zone);
        }

        [Test]
        public void T9_03_HandFusion_WithEmptySlot_RejectedWithoutChange()
        {
            Ally("NEC_MON_001", SlotPosition.Front);
            var card = InHand(FuseCard);
            var a = InHand(MatA);
            var b = InHand(MatB);
            _ctx.Player.CurrentCrystal = 3;
            var s = Take();
            Assert.AreEqual(PlayResult.InvalidTarget, HandFuseWith(card, "FUS_T_AB", a, b));
            AssertUnchanged(s, "빈 칸이 있으면 손패 융합 불가 (F03)");
        }

        // ---------- ① 거부 (F01·F04·F05, T9-04·T9-05·T9-21) ----------

        [Test]
        public void T9_04_InvalidSelections_AreRejectedWithoutChange_SameDefinitionDifferentInstancesAllowed()
        {
            var a = Ally(MatA, SlotPosition.Front);
            var b = Ally(MatB, SlotPosition.Middle);
            var a2 = Ally(MatA, SlotPosition.Back);
            var other = Ally("NEC_MON_001", SlotPosition.Extra1);
            var card = InHand(FuseCard);
            var handA = InHand(MatA);
            var dead = a2;
            _ctx.Player.CurrentCrystal = 3;
            var s = Take();

            Assert.AreEqual(PlayResult.InvalidTarget, FieldFuseWith(card, "FUS_T_AB", a), "재료 부족");
            Assert.AreEqual(PlayResult.InvalidTarget, FieldFuseWith(card, "FUS_T_AB", a, b, a2), "재료 초과");
            Assert.AreEqual(PlayResult.InvalidTarget, FieldFuseWith(card, "FUS_T_AA", a, a), "같은 ID 중복");
            Assert.AreEqual(PlayResult.InvalidTarget, FieldFuseWith(card, "FUS_T_AB", a, other), "조합 불일치");
            Assert.AreEqual(PlayResult.InvalidTarget, FieldFuseWith(card, "FUS_UNKNOWN", a, b), "없는 레시피");
            Assert.AreEqual(PlayResult.InvalidTarget, FieldFuseWith(card, null, a, b), "레시피 미선택");
            Assert.AreEqual(PlayResult.InvalidTarget, _ctx.PlayCard(new CardPlay { Card = card }), "재료 선택 없음");
            Assert.AreEqual(PlayResult.InvalidTarget, _ctx.PlayCard(new CardPlay
            {
                Card = card,
                Fusion = new FusionRequest { Mode = FusionMode.Field, RecipeId = "FUS_T_AB", FieldMaterials = new[] { a }, HandMaterials = new[] { handA } }
            }), "혼합 영역");
            Assert.AreEqual(PlayResult.InvalidTarget, _ctx.PlayCard(new CardPlay
            {
                Card = InHand("NEC_SKL_002"),
                Fusion = new FusionRequest { Mode = FusionMode.Field, RecipeId = "FUS_T_AB", FieldMaterials = new[] { a, b } }
            }), "융합 카드가 아니면 융합 요청을 받지 않는다");
            s.Hand = _ctx.Player.Deck.Hand.ToArray();
            AssertUnchanged(s, "① 거부");

            _ctx.ExecuteJudgment(new JudgmentInputRecord("Kill", dead.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction { Source = _ctx.Player, Target = dead, BaseDamage = 999, IgnoreDefense = true, IgnoreShield = true }),
                JudgmentInputKind.System);
            s = Take();
            Assert.AreEqual(PlayResult.InvalidTarget, FieldFuseWith(card, "FUS_T_AA", a, dead), "사망 재료");
            Assert.AreEqual(PlayResult.InvalidTarget, FieldFuseWith(card, "FUS_T_AB", null, b), "null 재료");
            AssertUnchanged(s, "사망 재료 거부");

            Assert.AreEqual(PlayResult.Ok, FieldFuseWith(card, "FUS_T_AB", b, a), "선택 순서와 무관한 레시피 검사");
        }

        [Test]
        public void T9_04_SameDefinitionDifferentInstances_AreValidMaterials()
        {
            var a1 = Ally(MatA, SlotPosition.Front);
            var a2 = Ally(MatA, SlotPosition.Middle);
            _ctx.Player.CurrentCrystal = 3;
            Assert.AreEqual(PlayResult.Ok, FieldFuse("FUS_T_AA", a1, a2));
            Assert.AreEqual(SlotPosition.Front, _ctx.Field.PositionOf(FusionResultOnField()));
        }

        [Test]
        public void T9_05_CostAndAuthority_NotEnoughCrystalAndNonEleCard_RejectedWithoutChange()
        {
            var a = Ally(MatA, SlotPosition.Front);
            var b = Ally(MatB, SlotPosition.Middle);
            var card = InHand(FuseCard);
            var nec = InHand(NecFuseCard);
            _ctx.Player.CurrentCrystal = 0;
            var s = Take();
            Assert.AreEqual(PlayResult.NotEnoughCrystal, FieldFuseWith(card, "FUS_T_AB", a, b));
            _ctx.Player.CurrentCrystal = 3;
            s = Take();
            Assert.AreEqual(PlayResult.InvalidDefinition, FieldFuseWith(nec, "FUS_T_AB", a, b), "융합 권한은 효과 소유 클래스 ELE (§2)");
            AssertUnchanged(s, "권한 없음");

            Assert.AreEqual(PlayResult.Ok, FieldFuseWith(card, "FUS_T_AB", a, b));
            Assert.AreEqual(2, _ctx.Player.CurrentCrystal, "재료 원래 비용·공통 추가 비용 없음 (F05)");
            Assert.AreEqual(CardZone.DiscardPile, card.Zone, "사용 후 이동 (RD-07)");
        }

        [Test]
        public void T9_21_FusionResultCardOrEntity_AsMaterial_RejectedWithoutChange()
        {
            var a = Ally(MatA, SlotPosition.Front);
            var b = Ally(MatB, SlotPosition.Middle);
            _ctx.Player.CurrentCrystal = 6;
            Assert.AreEqual(PlayResult.Ok, FieldFuse("FUS_T_AB", a, b));
            var fieldResult = FusionResultOnField();
            var other = Ally(MatA, SlotPosition.Middle);
            var catalog = TestRecipes();
            catalog.AddFixed("FUS_T_RA", Result, MatA, Result);
            _ctx.Fusion = catalog;
            _ctx.Cards.Get(FuseCard).FusionRecipeIds.Add("FUS_T_RA");
            var card = InHand(FuseCard);
            _ctx.Player.CurrentCrystal = 3;
            var s = Take();
            Assert.AreEqual(PlayResult.InvalidTarget, FieldFuseWith(card, "FUS_T_RA", fieldResult, other), "결과 개체 재융합 금지 (U09-2)");
            AssertUnchanged(s, "결과 개체 재료");

            FillField();
            var handA = InHand(MatA);
            var handB = InHand(MatB);
            Assert.AreEqual(PlayResult.Ok, HandFuseWith(InHand(FuseCard), "FUS_T_AB", handA, handB));
            var resultCard = _ctx.Player.Deck.Hand.Single(c => c.IsBattleFusionResult);
            var handA2 = InHand(MatA);
            _ctx.Player.CurrentCrystal = 3;
            card = InHand(FuseCard);
            s = Take();
            Assert.AreEqual(PlayResult.InvalidTarget, HandFuseWith(card, "FUS_T_RA", resultCard, handA2), "결과 카드 재융합 금지 (U09-2)");
            AssertUnchanged(s, "결과 카드 재료");
        }

        // ---------- 재료 제거 ≠ 사망·희생 (F08, T8-11·T9-06·T9-07) ----------

        [Test]
        public void T8_11_T9_06_TauntMaterialWithDeathEffect_NoDeathKillSacrificeOrMark()
        {
            var a = Ally(MatA, SlotPosition.Front);
            var b = Ally(MatB, SlotPosition.Middle);
            a.Statuses.Apply(StatusType.Taunt, 2, _ctx);
            int deathEffects = 0, anyDeath = 0;
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, a, (c, info) => { deathEffects++; return null; });
            _ctx.Triggers.UnitDied += (c, u, sac) => anyDeath++;
            int livingSourceEffects = 0;
            _ctx.Triggers.Register(TriggerEventKind.AllySummoned, TriggerEffectClass.Other, a, (c, info) => { livingSourceEffects++; return null; });
            int sacrificesBefore = _ctx.MetaSacrifices;
            _ctx.Player.CurrentCrystal = 3;

            Assert.AreEqual(PlayResult.Ok, FieldFuse("FUS_T_AB", a, b));

            Assert.AreEqual(0, deathEffects, "사망 효과 미발동 (T8-11, RD08-D03)");
            Assert.AreEqual(0, anyDeath);
            Assert.AreEqual(0, livingSourceEffects, "떠난 재료는 살아 있는 출처 효과를 더 내지 않는다 (결과 배치 소환에 반응 없음)");
            Assert.AreEqual(sacrificesBefore, _ctx.MetaSacrifices);
            Assert.IsNull(a.SourceCard.DeathMark);
            Assert.IsNull(b.SourceCard.DeathMark);
            Assert.AreEqual(0, Of(Last, BattleEventKind.UnitDied).Count() + Of(Last, BattleEventKind.Sacrificed).Count()
                + Of(Last, BattleEventKind.DeathMarkAdded).Count());
            Assert.IsTrue(Of(Last, BattleEventKind.FusionMaterialRemoved).All(e => e.ResolutionReason == "FusionMaterial"),
                "제거 사유만 기록한다");
        }

        [Test]
        public void T9_07_TokenAndExhaustMaterials_TokenRemovedWithoutCard_ExhaustCardMovedOnce()
        {
            var token = MonsterFactory.Token(4, 2, 0);
            Assert.AreEqual(SummonResult.Placed, _ctx.Field.TrySummonAlly(token, SlotPosition.Front, _ctx));
            _ctx.Queue.Process();
            var a = Ally(MatA, SlotPosition.Middle);
            var ex = Ally(MatEx, SlotPosition.Back);
            var b = Ally(MatB, SlotPosition.Extra1);
            _ctx.Player.CurrentCrystal = 6;

            Assert.AreEqual(PlayResult.Ok, FieldFuse("FUS_T_TOKEN", a, token));
            Assert.IsFalse(_ctx.Allies.Contains(token));
            Assert.IsFalse(token.IsDead);
            Assert.AreEqual(SlotPosition.Front, _ctx.Field.PositionOf(FusionResultOnField()), "토큰 칸이 첫 재료 칸");
            var tokenRemoval = Of(Last, BattleEventKind.FusionMaterialRemoved).First();
            Assert.AreEqual(token.EntityId, tokenRemoval.TargetEntityId);
            Assert.IsNull(tokenRemoval.CardInstanceId, "토큰은 카드·복원 항목이 없다");
            Assert.AreEqual(1, Last.Events.Count(e => e.Kind == BattleEventKind.CardMoved && e.ResolutionReason == "FusionMaterial"));

            Assert.AreEqual(PlayResult.Ok, FieldFuse("FUS_T_EXB", ex, b));
            Assert.AreEqual(CardZone.ExhaustPile, ex.SourceCard.Zone);
            Assert.AreEqual(1, Last.Events.Count(e => e.Kind == BattleEventKind.CardMoved && e.CardInstanceId == ex.SourceCard.InstanceId),
                "Exhaust 재료 카드도 소멸 영역으로 한 번만");
            Assert.AreEqual(1, _ctx.Player.Deck.ExhaustPile.Count(c => c == ex.SourceCard));
        }

        // ---------- FIX-QA-06 (#381 EX-08): 재료 제거 뒤 결과 배치 확정 내부 예외 ----------

        [Test]
        public void FixQa06_EX08_FieldFusion_ResultCommitFailsAfterMaterialRemoval_NoResultCreated_EmergencyStop()
        {
            var a = Ally(MatA, SlotPosition.Middle);
            var b = Ally(MatB, SlotPosition.Back);
            // 결과 개체의 특성 구독이 던지게 해 배치 확정 단계의 내부 예외를 만든다 (테스트 전용 주입, 제품 우회 API 없음).
            _ctx.Cards.Get(Result).OfficialMonsterTraits = FixQa06Force.ThrowingTraitBundle();
            int summoned = 0;
            _ctx.Triggers.AllySummoned += (c, m) => summoned++;
            _ctx.Player.CurrentCrystal = 3;

            Assert.AreEqual(PlayResult.Ok, FieldFuse("FUS_T_AB", b, a));

            var batch = Last;
            Assert.AreEqual(JudgmentResultCode.EmergencyStopped, batch.ResultCode);
            StringAssert.Contains("ally placement commit failed", Of(batch, BattleEventKind.EmergencyStopped).Single().DetailCode);
            Assert.AreEqual(2, Of(batch, BattleEventKind.FusionMaterialRemoved).Count(), "재료 제거는 이미 일어났다 (임의 롤백 없음)");
            Assert.AreEqual(0, Of(batch, BattleEventKind.FusionResultCreated).Count(), "결과 생성 사건 0");
            Assert.AreEqual(0, Of(batch, BattleEventKind.UnitSummoned).Count());
            Assert.AreEqual(0, summoned, "성공 트리거 0");
            Assert.AreEqual(0, _ctx.Field.ReservedAllySlotCount, "비상 폐기");
            Assert.AreEqual(BattleOutcome.EmergencyStopped, _ctx.Outcome, "정상 정착 차단");
            Assert.IsFalse(BattleOutcomePersistence.ShouldOverwriteBattleEntryCheckpoint(_ctx.Outcome), "정상 저장 차단");
        }

        /// <summary>
        /// FIX-QA-06 EXEC-03 `PM-FIX-02`: 결과 개체가 슬롯에 등록되고 예약 기록이 실제로 지워진 뒤 특성 구독이 던지는 경우.
        /// 실제 예약 소비 1회와 소비 사건 1회가 일치해야 하고, 아직 일어나지 않은 성공 사건(배치·결과 생성)은 없다.
        /// </summary>
        [Test]
        public void FixQa06_E03_FieldFusion_TraitAttachFailsAfterConsumption_ConsumedEventMatchesActualConsumption_EmergencyStop()
        {
            var a = Ally(MatA, SlotPosition.Middle);
            var b = Ally(MatB, SlotPosition.Back);
            _ctx.Cards.Get(Result).OfficialMonsterTraits = FixQa06Force.ThrowingTraitBundle();
            int summoned = 0, fused = 0;
            _ctx.Triggers.AllySummoned += (c, m) => summoned++;
            _ctx.Triggers.Register(TriggerEventKind.AllyFused, TriggerEffectClass.Other, null, (c, info) => { fused++; return null; });
            _ctx.Player.CurrentCrystal = 3;

            Assert.AreEqual(PlayResult.Ok, FieldFuse("FUS_T_AB", b, a));

            var batch = Last;
            Assert.AreEqual(JudgmentResultCode.EmergencyStopped, batch.ResultCode);
            StringAssert.Contains("ally placement commit failed", Of(batch, BattleEventKind.EmergencyStopped).Single().DetailCode);
            var result = _ctx.Allies.SingleOrDefault(x => x.IsFusionResult);
            Assert.IsNotNull(result, "결과 개체는 아군 목록에 이미 등록됐다 (임의 롤백 없음)");
            Assert.IsTrue(result.EntityId.HasValue, "ID 발급은 실제로 일어났다");
            Assert.AreEqual(SlotPosition.Middle, _ctx.Field.PositionOf(result), "예약 칸에 실제 배치(예약 소비)됐다");
            var consumed = Of(batch, BattleEventKind.AllySummonSlotConsumed).ToList();
            Assert.AreEqual(1, consumed.Count, "실제 예약 소비 1회 = 소비 사건 1회");
            Assert.AreEqual(("Middle", result.EntityId), (consumed[0].DetailCode, consumed[0].TargetEntityId));
            Assert.Less(Of(batch, BattleEventKind.AllySummonSlotReserved).Single().Sequence, consumed[0].Sequence, "예약 → 소비");
            Assert.AreEqual(0, Of(batch, BattleEventKind.UnitSummoned).Count(), "미발생 성공 사건 0");
            Assert.AreEqual(0, Of(batch, BattleEventKind.FusionResultCreated).Count(), "미발생 결과 생성 사건 0");
            Assert.AreEqual(0, Of(batch, BattleEventKind.AllySummonFailed).Count() + Of(batch, BattleEventKind.FusionSkipped).Count(),
                "내부 예외를 정상 실패로 위장하지 않음");
            Assert.AreEqual((0, 0), (summoned, fused), "성공 트리거 0");
            Assert.AreEqual(0, _ctx.Field.ReservedAllySlotCount, "비상 폐기");
            Assert.AreEqual(BattleOutcome.EmergencyStopped, _ctx.Outcome, "정상 정착 차단");
            Assert.IsFalse(BattleOutcomePersistence.ShouldOverwriteBattleEntryCheckpoint(_ctx.Outcome), "정상 저장 차단");
        }

        // ---------- 반복·실행 시점 소실 (F06, T9-08) ----------

        [Test]
        public void T9_08_MaterialLostBeforeMain_WholeEffectSkipped_NoPartialConsumption_NoRefund()
        {
            var a = Ally(MatA, SlotPosition.Front);
            var b = Ally(MatB, SlotPosition.Middle);
            var card = InHand(FuseCard);
            _ctx.Player.CurrentCrystal = 3;
            long rng = _ctx.Random.ConsumedCount;
            PlayResult played = PlayResult.InvalidPhase;

            _ctx.ExecuteJudgment(new JudgmentInputRecord("KillThenFuse", b.EntityId), c =>
            {
                c.Queue.EnqueueMain(new DamageAction { Source = _ctx.Player, Target = b, BaseDamage = 999, IgnoreDefense = true, IgnoreShield = true });
                played = FieldFuseWith(card, "FUS_T_AB", a, b);
            }, JudgmentInputKind.Player);

            Assert.AreEqual(PlayResult.Ok, played, "① 시점에는 유효했다");
            Assert.AreEqual(1, Of(Last, BattleEventKind.FusionSkipped).Count(), "실행 직전 재검증 실패 → 효과 전체 건너뜀");
            Assert.AreEqual(0, Of(Last, BattleEventKind.FusionMaterialRemoved).Count(), "부분 소비 없음");
            Assert.IsNull(FusionResultOnField(), "강제 결과 생성 없음");
            Assert.IsTrue(_ctx.Allies.Contains(a));
            Assert.AreEqual(CardZone.OnField, a.SourceCard.Zone);
            Assert.AreEqual(2, _ctx.Player.CurrentCrystal, "환불 없음");
            Assert.AreEqual(CardZone.DiscardPile, card.Zone, "효과 실패에도 사용 후 이동");
            Assert.AreEqual(rng, _ctx.Random.ConsumedCount, "대체 대상 선택·난수 없음");
            Assert.AreEqual(0, _ctx.Field.ReservedAllySlotCount);

            var s = Take();
            Assert.AreEqual(PlayResult.InvalidTarget, FieldFuse("FUS_T_AB", a, b), "같은 선택 반복 거부");
            s.Hand = _ctx.Player.Deck.Hand.ToArray();
            AssertUnchanged(s, "반복 선택");
        }

        // ---------- 공격 자격 (L02, T9-09) ----------

        [Test]
        public void T9_09_ResultCannotAttackInPlacementRound_EvenWithImmediateAndExtraAttacks()
        {
            var a = Ally(MatA, SlotPosition.Front);
            var b = Ally(MatB, SlotPosition.Middle);
            _ctx.Player.CurrentCrystal = 3;
            Assert.AreEqual(PlayResult.Ok, FieldFuse("FUS_T_AB", a, b));
            var result = FusionResultOnField();
            result.HasImmediateAttack = true;
            result.BonusAttacksThisTurn = 2;
            Assert.IsFalse(result.CanBasicAttack(_ctx.Turn), "즉시 공격·추가 횟수가 있어도 배치 라운드 공격 불가 (L02)");
            Assert.IsTrue(result.CanBasicAttack(_ctx.Turn + 1));

            // 손패 결과: 생성 라운드와 배치 라운드는 별개다
            FillField();
            Assert.AreEqual(PlayResult.Ok, HandFuseWith(InHand(FuseCard), "FUS_T_AB", InHand(MatA), InHand(MatB)));
            var resultCard = _ctx.Player.Deck.Hand.Single(c => c.IsBattleFusionResult);
            Assert.AreEqual(BattleOutcome.None, _ctx.EndPlayerTurn());
            _ctx.StartPlayerTurn();
            _ctx.ExecuteJudgment(new JudgmentInputRecord("Kill", result.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction { Source = _ctx.Player, Target = result, BaseDamage = 999, IgnoreDefense = true, IgnoreShield = true }),
                JudgmentInputKind.System);
            _ctx.Player.CurrentCrystal = resultCard.Cost;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(resultCard, null));
            var summoned = _ctx.Allies.Single(m => !m.IsDead && ReferenceEquals(m.SourceCard, resultCard));
            summoned.HasImmediateAttack = true;
            Assert.IsFalse(summoned.CanBasicAttack(_ctx.Turn), "손패 결과도 실제 배치 라운드에는 공격 불가");
            Assert.IsTrue(summoned.CanBasicAttack(_ctx.Turn + 1));
        }

        // ---------- 결과 사망·부활 제외 (L03, T9-10) ----------

        [Test]
        public void T9_10_FusionResultDeath_NoCardReturn_NoMark_NotRevivable()
        {
            var a = Ally(MatA, SlotPosition.Front);
            var b = Ally(MatB, SlotPosition.Middle);
            _ctx.Player.CurrentCrystal = 3;
            Assert.AreEqual(PlayResult.Ok, FieldFuse("FUS_T_AB", a, b));
            var fieldResult = FusionResultOnField();
            _ctx.ExecuteJudgment(new JudgmentInputRecord("Kill", fieldResult.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction { Source = _ctx.Player, Target = fieldResult, BaseDamage = 999, IgnoreDefense = true, IgnoreShield = true }),
                JudgmentInputKind.System);
            Assert.IsTrue(fieldResult.IsDead);
            Assert.IsFalse(_ctx.CanReviveAlly(fieldResult));
            Assert.AreEqual(0, Of(Last, BattleEventKind.DeathMarkAdded).Count());

            FillField();
            Assert.AreEqual(PlayResult.Ok, HandFuseWith(InHand(FuseCard), "FUS_T_AB", InHand(MatA), InHand(MatB)));
            var resultCard = _ctx.Player.Deck.Hand.Single(c => c.IsBattleFusionResult);
            var victim = (RuntimeMonster)_ctx.Field.At(TeamType.Player, SlotPosition.Back);
            _ctx.ExecuteJudgment(new JudgmentInputRecord("Kill", victim.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction { Source = _ctx.Player, Target = victim, BaseDamage = 999, IgnoreDefense = true, IgnoreShield = true }),
                JudgmentInputKind.System);
            _ctx.Player.CurrentCrystal = resultCard.Cost;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(resultCard, null));
            var summoned = _ctx.Allies.Single(m => !m.IsDead && ReferenceEquals(m.SourceCard, resultCard));
            Assert.AreEqual(CardZone.OnField, resultCard.Zone, "실제 소환 시 결과 카드가 개체에 연결된다 (L01)");
            _ctx.ExecuteJudgment(new JudgmentInputRecord("Kill", summoned.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction { Source = _ctx.Player, Target = summoned, BaseDamage = 999, IgnoreDefense = true, IgnoreShield = true }),
                JudgmentInputKind.System);

            Assert.AreEqual(CardZone.Removed, resultCard.Zone, "연결 결과 카드는 함께 제거, 카드 반환 없음 (L03)");
            Assert.IsNull(resultCard.DeathMark);
            Assert.IsFalse(_ctx.Player.Deck.DiscardPile.Contains(resultCard));
            Assert.IsFalse(_ctx.CanReviveCard(resultCard));
            Assert.IsFalse(_ctx.CanReviveAlly(summoned));
            Assert.IsFalse(_ctx.ReviveCandidates().Contains(resultCard));
            Assert.AreEqual(0, Of(Last, BattleEventKind.DeathMarkAdded).Count(e => e.CardInstanceId == resultCard.InstanceId));
            Assert.AreEqual(1, Of(Last, BattleEventKind.CardRemoved).Count(e => e.CardInstanceId == resultCard.InstanceId));
            // 일반 카드의 사망 표식은 그대로 (IMP-024B 회귀)
            Assert.IsNotNull(victim.SourceCard.DeathMark);
            Assert.IsTrue(_ctx.ReviveCandidates().Contains(victim.SourceCard));
        }

        // ---------- 유지된 손패 결과의 실제 소환 (F10·L01, T9-20) ----------

        [Test]
        public void T9_20_RetainedResult_FullFieldRejected_ThenSummonedOnce_OnSummonOnce_NoFusionEventReissued()
        {
            FillField();
            Assert.AreEqual(PlayResult.Ok, HandFuseWith(InHand(FuseCard), "FUS_T_AB", InHand(MatA), InHand(MatB)));
            var resultCard = _ctx.Player.Deck.Hand.Single(c => c.IsBattleFusionResult);
            int summoned = 0, fused = 0;
            _ctx.Triggers.AllySummoned += (c, m) => summoned++;
            _ctx.Triggers.Register(TriggerEventKind.AllyFused, TriggerEffectClass.Other, null, (c, info) => { fused++; return null; });
            _ctx.Player.CurrentCrystal = 3;
            var s = Take();
            Assert.AreEqual(PlayResult.FieldFull, _ctx.PlayCard(resultCard, null), "만석 검증 실패");
            AssertUnchanged(s, "만석 결과 사용");

            var victim = (RuntimeMonster)_ctx.Field.At(TeamType.Player, SlotPosition.Middle);
            _ctx.ExecuteJudgment(new JudgmentInputRecord("Kill", victim.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction { Source = _ctx.Player, Target = victim, BaseDamage = 999, IgnoreDefense = true, IgnoreShield = true }),
                JudgmentInputKind.System);
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(resultCard, null));

            var monster = _ctx.Allies.Single(m => !m.IsDead && ReferenceEquals(m.SourceCard, resultCard));
            Assert.AreEqual(SlotPosition.Middle, _ctx.Field.PositionOf(monster));
            Assert.IsTrue(monster.IsFusionResult);
            Assert.AreEqual(1, summoned, "실제 소환의 등장 효과 1회");
            Assert.AreEqual(0, fused, "후속 소환은 융합 사건을 다시 만들지 않는다");
            Assert.AreEqual(0, Of(Last, BattleEventKind.FusionExecuted).Count() + Of(Last, BattleEventKind.FusionResultCreated).Count());
            Assert.AreEqual(1, Last.Events.Count(e => e.Kind == BattleEventKind.CardMoved && e.CardInstanceId == resultCard.InstanceId),
                "카드 연결 1회");
            Assert.AreEqual(CardZone.OnField, resultCard.Zone);
            Assert.AreEqual(2, resultCard.Cost);
            Assert.AreEqual(3 - 2, _ctx.Player.CurrentCrystal, "결과 카드 자신의 비용(결과 정의 2)으로 일반 소환");
        }

        // ---------- 미사용 결과의 순환 금지 (L04, T9-22) ----------

        [Test]
        public void T9_22_ResultCard_DiscardOrExhaustRequests_RemovedOnce_NoDiscardPile_DuplicateMoveIgnored()
        {
            FillField();
            Assert.AreEqual(PlayResult.Ok, HandFuseWith(InHand(FuseCard), "FUS_T_AB", InHand(MatA), InHand(MatB)));
            var first = _ctx.Player.Deck.Hand.Single(c => c.IsBattleFusionResult);
            var plain = InHand("NEU_MON_002");

            _ctx.ExecuteJudgment(new JudgmentInputRecord("DiscardEffect"), c =>
            {
                c.Player.Deck.DiscardFromHand(first);
                c.Player.Deck.DiscardFromHand(plain);
            }, JudgmentInputKind.System);

            Assert.AreEqual(CardZone.Removed, first.Zone, "효과 버리기 요청은 제거 (L04)");
            Assert.AreEqual(CardZone.DiscardPile, plain.Zone, "일반 카드 경로는 그대로 (A-08)");
            Assert.IsFalse(_ctx.Player.Deck.DiscardPile.Contains(first));
            Assert.AreEqual(1, Of(Last, BattleEventKind.CardRemoved).Count(e => e.CardInstanceId == first.InstanceId));
            _ctx.ExecuteJudgment(new JudgmentInputRecord("DiscardAgain"), c => c.Player.Deck.DiscardFromHand(first), JudgmentInputKind.System);
            Assert.AreEqual(0, Of(Last, BattleEventKind.CardRemoved).Count(), "종료된 인스턴스의 중복 이동 무효");
            Assert.IsFalse(_ctx.Player.Deck.AddToHand(first), "종료 ID 재사용 없음");

            _ctx.Player.CurrentCrystal = 3;
            Assert.AreEqual(PlayResult.Ok, HandFuseWith(InHand(FuseCard), "FUS_T_AB", InHand(MatA), InHand(MatB)));
            var second = _ctx.Player.Deck.Hand.Single(c => c.IsBattleFusionResult);
            _ctx.ExecuteJudgment(new JudgmentInputRecord("ExhaustEffect"), c => c.Player.Deck.ExhaustFromHand(second), JudgmentInputKind.System);
            Assert.AreEqual(CardZone.Removed, second.Zone, "소멸 요청도 영역 진입 없이 제거");
            Assert.IsFalse(_ctx.Player.Deck.ExhaustPile.Contains(second));
        }

        // ---------- 재료 강화 미승계 (R3-C, T21-02) ----------

        [Test]
        public void T21_02_MaterialEnhancementsAndStatesAreNotInherited()
        {
            var full = StageOneBattleSim.Loaded().Cards;
            _ctx.Cards.Add(full.Get("ELE_SKL_004"));
            var a = Ally(MatA, SlotPosition.Front);
            var b = Ally(MatB, SlotPosition.Middle);
            var buff = InHand("ELE_SKL_004");
            _ctx.Player.CurrentCrystal = buff.Cost;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(buff, a));
            Assert.Greater(a.Attack.FinalValue, 2, "재료 강화 적용됨");
            b.Shield = 3;
            b.Statuses.Apply(StatusType.Poison, 2, _ctx);
            b.CurrentHP = 2;
            b.AttacksConsumedThisTurn = 1;
            _ctx.Player.CurrentCrystal = 3;

            Assert.AreEqual(PlayResult.Ok, FieldFuse("FUS_T_AB", a, b));

            var result = FusionResultOnField();
            Assert.AreEqual(5, result.Attack.FinalValue, "결과 정의 ATK 그대로, 재료 강화 미승계");
            Assert.AreEqual(14, result.CurrentHP, "새 정의 최대 HP");
            Assert.AreEqual(0, result.Shield);
            Assert.AreEqual(0, result.Statuses.Stacks(StatusType.Poison));
            Assert.AreEqual(0, result.AttacksConsumedThisTurn);
            Assert.AreEqual(0, Of(Last, BattleEventKind.Healed).Count(), "새 개체 생성은 회복 사건이 아니다");
        }

        // ---------- 전투 종료·런 덱 (L04·L05, T7-31·T9-11) ----------

        [Test]
        public void T7_31_T9_11_RunDeckUnchangedAfterFusionBattle_NoFusionHistory()
        {
            var loaded = StageOneBattleSim.Loaded();
            var run = RunFlow.NewRun("RUN-FUS", 7, "NEC", 80,
                new[] { "NEC_MON_001", "NEC_MON_002", "NEC_MON_006", "NEC_SKL_003" }, new string[0]);
            var before = run.Deck.Select(c => (c.InstanceId, c.CardId, c.FromFusion)).OrderBy(x => x.InstanceId).ToArray();
            int nextBefore = run.NextCardInstanceId;
            var ctx = RunBattle.Start(run, loaded);
            var cards = new CardCatalog();
            foreach (var id in loaded.Cards.Ids) cards.Add(loaded.Cards.Get(id));
            AddTestContent(cards);
            ctx.Cards = cards;
            var catalog = new FusionCatalog();
            catalog.AddFixed("FUS_T_AB", "NEC_MON_001", "NEC_MON_002", Result);
            ctx.Fusion = catalog;
            cards.Get(FuseCard).FusionRecipeIds = new List<string> { "FUS_T_AB" };
            ctx.StartPlayerTurn();
            var deck = ctx.Player.Deck;
            ctx.Player.CurrentCrystal = 20;

            // 전장 융합: 런 덱 카드 2장(덱 4장 = 시작 손패 전부)을 소환해 재료로
            var f1 = deck.Hand.Single(c => c.CardId == "NEC_MON_001");
            var f2 = deck.Hand.Single(c => c.CardId == "NEC_MON_002");
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(f1, null, SlotPosition.Front));
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(f2, null, SlotPosition.Middle));
            var fuse = cards.Get(FuseCard).CreateCard(deck.NextInstanceId(), false);
            Assert.IsTrue(deck.AddToHand(fuse));
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(new CardPlay
            {
                Card = fuse,
                Fusion = new FusionRequest
                {
                    Mode = FusionMode.Field, RecipeId = "FUS_T_AB",
                    FieldMaterials = new[] { (RuntimeMonster)ctx.Field.At(TeamType.Player, SlotPosition.Front), (RuntimeMonster)ctx.Field.At(TeamType.Player, SlotPosition.Middle) }
                }
            }));
            Assert.AreEqual(CardZone.ExhaustPile, f1.Zone);
            Assert.IsEmpty(ctx.FusionHistory, "신규 융합은 런 덱 편입 기록(D-73)을 만들지 않는다 (L05·X30)");

            foreach (var e in ctx.Enemies.ToList()) ctx.Queue.EnqueueMain(new DamageAction { Target = e, BaseDamage = 999, IsStatusTick = true });
            ctx.Queue.Process();
            Assert.AreEqual(BattleOutcome.Victory, ctx.EvaluateOutcome());
            RunBattle.Finish(run, ctx);

            CollectionAssert.AreEqual(before, run.Deck.Select(c => (c.InstanceId, c.CardId, c.FromFusion)).OrderBy(x => x.InstanceId).ToArray(),
                "런 덱 ID·수량 = 전투 시작 (재료 복원·결과 편입 없음)");
            Assert.IsFalse(run.Deck.Any(c => c.CardId == Result));
            Assert.GreaterOrEqual(run.NextCardInstanceId, nextBefore);
        }

        [Test]
        public void L04_SessionClose_RemovesRetainedResultCard()
        {
            FillField();
            Assert.AreEqual(PlayResult.Ok, HandFuseWith(InHand(FuseCard), "FUS_T_AB", InHand(MatA), InHand(MatB)));
            var resultCard = _ctx.Player.Deck.Hand.Single(c => c.IsBattleFusionResult);
            _ctx.CloseSession();
            Assert.AreEqual(CardZone.Removed, resultCard.Zone, "남은 결과 카드는 전투 상태와 함께 폐기");
            Assert.AreEqual(0, _ctx.Field.ReservedAllySlotCount);
        }

        private sealed class RecordingSink : IBattleEventSink
        {
            public readonly List<JudgmentEventBatch> Batches = new List<JudgmentEventBatch>();
            public void OnJudgmentSettled(JudgmentEventBatch batch) => Batches.Add(batch);
        }
    }
}
