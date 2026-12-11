using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-075 원소 변환 및 카드 형태 유지 (`RD-15` ELE·원소 부여 R3-A·DEC-03, 변환·성장 공통 처리, A-08 표;
    /// `RD-07` RD07-C13·A-08 전투 중 형태 유지; `RD-09` R3-A 유지 확인·R3-C; `RD-21` §17.1 DEC-03, §21 T21-01·T21-02).
    /// 최하급 원소 정령은 선택한 하급 정령으로 1회 변환(같은 개체·같은 카드 인스턴스, 소환 특성 재발동 없음)하고,
    /// 그 밖의 아군은 개체당 1회 원소 강화(불 ATK+1 / 물 Shield+4 / 바람 ATK+1·Shield+2 / 땅 DEF+1)를 받는다.
    /// 고유 원소 정령은 그 원소로만 강화한다. 변환 형태는 같은 카드 인스턴스에 남아 그 전투 동안 순환하고, 런 원본은 바뀌지 않는다.
    /// 공식 콘텐츠 정의(RD15_C_ELE_SS01 등)가 아직 Core 카탈로그에 없으므로 테스트 전용 정의를 쓴다 (연결은 IMP-040B).
    /// </summary>
    [Category("IMP-075")]
    public class Imp075ElementTransformationContractTests
    {
        private const string Plain = "NEC_MON_001";   // 비정령(무속성)
        private const string Golem = "NEU_MON_007";   // Front 피해 감소 오라
        private const string Seed = "ELE_T75_SEED";   // 최하급 원소 정령 (테스트 전용)
        private const string Fire = "ELE_T75_FIRE";
        private const string Water = "ELE_T75_WATER";
        private const string Wind = "ELE_T75_WIND";
        private const string Earth = "ELE_T75_EARTH";
        private const string Imbue = "ELE_T75_IMBUE"; // 원소 부여 (테스트 전용)
        private const string ForeignImbue = "NEU_T75_IMBUE";
        private const string MatA = "ELE_T75_MAT_A";
        private const string MatB = "ELE_T75_MAT_B";
        private const string Result = "ELE_T75_RESULT";
        private const string FuseCard = "ELE_T75_FUSE";

        private BattleContext _ctx;
        private RecordingSink _sink;
        private RuntimeEnemy _enemy;

        private static void AddTestDefinitions(CardCatalog cards)
        {
            cards.Add(new CardDefinition
            {
                Id = Seed, Class = "ELE", Type = CardType.Monster, Cost = 1, Hp = 6, Atk = 2,
                ElementForms = new Dictionary<ElementKind, string>
                {
                    [ElementKind.Fire] = Fire, [ElementKind.Water] = Water, [ElementKind.Wind] = Wind, [ElementKind.Earth] = Earth
                }
            });
            cards.Add(new CardDefinition { Id = Fire, Class = "ELE", Type = CardType.Monster, Cost = 2, Hp = 9, Atk = 3, NativeElement = ElementKind.Fire });
            cards.Add(new CardDefinition { Id = Water, Class = "ELE", Type = CardType.Monster, Cost = 2, Hp = 10, Atk = 2, Def = 1, NativeElement = ElementKind.Water });
            cards.Add(new CardDefinition { Id = Wind, Class = "ELE", Type = CardType.Monster, Cost = 2, Hp = 8, Atk = 3, Def = 1, NativeElement = ElementKind.Wind });
            cards.Add(new CardDefinition { Id = Earth, Class = "ELE", Type = CardType.Monster, Cost = 2, Hp = 11, Atk = 2, Def = 1, NativeElement = ElementKind.Earth });
            cards.Add(new CardDefinition { Id = Imbue, Class = "ELE", Type = CardType.Skill, Cost = 1, ImbuesElement = true });
            cards.Add(new CardDefinition { Id = ForeignImbue, Class = "NEU", Type = CardType.Skill, Cost = 1, ImbuesElement = true });
            cards.Add(new CardDefinition { Id = MatA, Class = "ELE", Type = CardType.Monster, Cost = 1, Hp = 6, Atk = 2 });
            cards.Add(new CardDefinition { Id = MatB, Class = "ELE", Type = CardType.Monster, Cost = 1, Hp = 7, Atk = 3 });
            cards.Add(new CardDefinition { Id = Result, Class = "ELE", Type = CardType.Monster, Cost = 2, Hp = 14, Atk = 5 });
            cards.Add(new CardDefinition { Id = FuseCard, Class = "ELE", Type = CardType.Skill, Cost = 1, FusionRecipeIds = new List<string> { "FUS_T75", "FUS_T75_FIRE" } });
        }

        private static FusionCatalog TestFusion()
        {
            var fusion = new FusionCatalog();
            fusion.AddFixed("FUS_T75", MatA, MatB, Result);
            fusion.AddFixed("FUS_T75_FIRE", Fire, MatB, Result);
            return fusion;
        }

        [SetUp]
        public void SetUp()
        {
            _ctx = new BattleContext(75);
            _ctx.Cards = StageOneCards.Create();
            _ctx.Cards.Add(StageOneBattleSim.Loaded().Cards.Get("HOL_SKL_004"));
            AddTestDefinitions(_ctx.Cards);
            _ctx.Fusion = TestFusion();
            _ctx.Player = new RuntimePlayer("P", 80, new RuntimeDeck(new RuntimeCard[0], _ctx.Random));
            _enemy = new RuntimeEnemy("E1", "ENE_TEST", 999, 0, 0, false);
            _ctx.Field.PlaceEnemy(_enemy, SlotPosition.Front, _ctx);
            _ctx.BeginTurn();
            _ctx.Player.ResetCrystalForTurn();
            _sink = new RecordingSink();
            _ctx.Events.Sink = _sink;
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

        private PlayResult ImbueWith(string cardId, RuntimeUnit target, ElementKind? element)
        {
            var card = InHand(cardId);
            _ctx.Player.CurrentCrystal += card.Cost;
            return _ctx.PlayCard(new CardPlay { Card = card, Target = target, Element = element });
        }

        private PlayResult DoImbue(RuntimeUnit target, ElementKind element) => ImbueWith(Imbue, target, element);

        private void Kill(RuntimeUnit unit) =>
            _ctx.ExecuteJudgment(new JudgmentInputRecord("Kill", unit.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction { Source = _ctx.Player, Target = unit, BaseDamage = 999, IgnoreDefense = true, IgnoreShield = true }),
                JudgmentInputKind.System);

        private void NextRound()
        {
            _ctx.ExecuteJudgment(new JudgmentInputRecord("RoundEnd"), c => c.EndRound(), JudgmentInputKind.System);
            _ctx.BeginTurn();
            _ctx.Player.ResetCrystalForTurn();
        }

        private void FillField()
        {
            foreach (var pos in new[] { SlotPosition.Front, SlotPosition.Middle, SlotPosition.Back, SlotPosition.Extra1 })
                if (_ctx.Field.At(TeamType.Player, pos) == null) Ally(Plain, pos);
        }

        private RuntimeCard DrawBack(RuntimeCard card)
        {
            Assert.AreEqual(CardZone.DiscardPile, card.Zone);
            Assert.AreEqual(0, _ctx.Player.Deck.DrawPile.Count, "재순환 경로를 쓰려면 뽑을 더미가 비어 있어야 한다");
            // 버린 더미 전체가 재순환되므로 다른 카드가 먼저 뽑힐 수 있다. 같은 인스턴스가 손패에 올 때까지 뽑는다.
            for (int i = 0; i < 10 && card.Zone != CardZone.Hand; i++) _ctx.Player.Deck.Draw(1);
            Assert.AreEqual(CardZone.Hand, card.Zone, "버린 더미 재순환 뒤 손패로");
            return card;
        }

        private int CountEvents(BattleEventKind kind) => _sink.Batches.SelectMany(b => b.Events).Count(e => e.Kind == kind);

        private sealed class Snapshot
        {
            public int Crystal, Batches, Allies;
            public long Rng;
            public RuntimeCard[] Hand, Discard;
        }

        private Snapshot Take() => new Snapshot
        {
            Crystal = _ctx.Player.CurrentCrystal, Batches = _sink.Batches.Count, Allies = _ctx.Allies.Count,
            Rng = _ctx.Random.ConsumedCount, Hand = _ctx.Player.Deck.Hand.ToArray(), Discard = _ctx.Player.Deck.DiscardPile.ToArray()
        };

        private void AssertUnchanged(Snapshot s, string because)
        {
            Assert.AreEqual(s.Crystal, _ctx.Player.CurrentCrystal, because + ": Crystal");
            Assert.AreEqual(s.Batches, _sink.Batches.Count, because + ": 사건");
            Assert.AreEqual(s.Allies, _ctx.Allies.Count, because + ": 아군");
            Assert.AreEqual(s.Rng, _ctx.Random.ConsumedCount, because + ": 난수");
            CollectionAssert.AreEqual(s.Hand, _ctx.Player.Deck.Hand, because + ": 손패");
            CollectionAssert.AreEqual(s.Discard, _ctx.Player.Deck.DiscardPile, because + ": 버린 더미");
        }

        private PlayResult RejectUnchanged(System.Func<PlayResult> attempt, string because)
        {
            // 시도용 카드·Crystal을 먼저 준비해 둔 상태를 기준으로 무변화를 본다.
            var s = Take();
            var result = attempt();
            Assert.AreNotEqual(PlayResult.Ok, result, because);
            AssertUnchanged(s, because);
            return result;
        }

        private PlayResult TryImbue(RuntimeCard card, RuntimeUnit target, ElementKind? element) =>
            _ctx.PlayCard(new CardPlay { Card = card, Target = target, Element = element });

        // ---------- A. 원소 부여: 비정령 강화표와 개체당 1회 (DEC-03, T21-01) ----------

        [Test]
        public void T21_01_NonSpiritAllies_EnhancementTablePerElement_OncePerEntity_DefinitionUntouched()
        {
            var fire = Ally(Plain, SlotPosition.Front);
            var water = Ally(Plain, SlotPosition.Middle);
            var wind = Ally(Plain, SlotPosition.Back);
            var earth = Ally(Plain, SlotPosition.Extra1);
            var plainDef = _ctx.Cards.Get(Plain);
            var defBefore = (plainDef.Hp, plainDef.Atk, plainDef.Def);
            int baseAtk = fire.Attack.FinalValue, baseDef = fire.Defense.FinalValue;
            long rng = _ctx.Random.ConsumedCount;

            Assert.AreEqual(PlayResult.Ok, DoImbue(fire, ElementKind.Fire));
            Assert.AreEqual(PlayResult.Ok, DoImbue(water, ElementKind.Water));
            Assert.AreEqual(PlayResult.Ok, DoImbue(wind, ElementKind.Wind));
            Assert.AreEqual(PlayResult.Ok, DoImbue(earth, ElementKind.Earth));

            Assert.AreEqual((baseAtk + 1, 0, baseDef), (fire.Attack.FinalValue, fire.Shield, fire.Defense.FinalValue), "불 ATK +1");
            Assert.AreEqual((baseAtk, 4, baseDef), (water.Attack.FinalValue, water.Shield, water.Defense.FinalValue), "물 Shield +4");
            Assert.AreEqual((baseAtk + 1, 2, baseDef), (wind.Attack.FinalValue, wind.Shield, wind.Defense.FinalValue), "바람 ATK +1·Shield +2");
            Assert.AreEqual((baseAtk, 0, baseDef + 1), (earth.Attack.FinalValue, earth.Shield, earth.Defense.FinalValue), "땅 DEF +1");
            Assert.AreEqual(ElementKind.Water, water.ElementEnhancement);
            foreach (var m in new[] { fire, water, wind, earth })
                Assert.AreEqual(Plain, m.DataId, "신규 원소 속성·정의 변경 없음");
            Assert.AreEqual(defBefore, (plainDef.Hp, plainDef.Atk, plainDef.Def), "공유 정의 불변");
            Assert.AreEqual(4, CountEvents(BattleEventKind.ElementEnhanced));
            Assert.AreEqual(rng, _ctx.Random.ConsumedCount, "원소 부여는 난수를 쓰지 않는다");

            // T21-01: 동일 개체 2회차는 비용 전 거절 (같은 원소·다른 원소 모두)
            foreach (var element in new[] { ElementKind.Water, ElementKind.Fire })
            {
                var card = InHand(Imbue);
                _ctx.Player.CurrentCrystal += 1;
                Assert.AreEqual(PlayResult.InvalidTarget, RejectUnchanged(() => TryImbue(card, water, element), "재부여 거절"));
            }
            Assert.AreEqual(4, water.Shield);
        }

        [Test]
        public void InvalidInputs_AreRejectedBeforeCost_WithoutStateRngOrEventChange()
        {
            var ally = Ally(Plain, SlotPosition.Front);
            var card = InHand(Imbue);
            _ctx.Player.CurrentCrystal += 1;

            Assert.AreEqual(PlayResult.InvalidTarget, RejectUnchanged(() => TryImbue(card, ally, null), "원소 미선택"));
            Assert.AreEqual(PlayResult.InvalidTarget, RejectUnchanged(() => TryImbue(card, ally, (ElementKind)99), "정의되지 않은 원소"));
            Assert.AreEqual(PlayResult.InvalidTarget, RejectUnchanged(() => TryImbue(card, _enemy, ElementKind.Fire), "적 대상"));
            Assert.AreEqual(PlayResult.InvalidTarget, RejectUnchanged(() => TryImbue(card, null, ElementKind.Fire), "대상 없음"));
            Assert.AreEqual(PlayResult.InvalidTarget, RejectUnchanged(() => TryImbue(card, _ctx.Player, ElementKind.Fire), "플레이어 대상"));

            var foreign = InHand(ForeignImbue);
            _ctx.Player.CurrentCrystal += 1;
            Assert.AreEqual(PlayResult.InvalidDefinition, RejectUnchanged(() => TryImbue(foreign, ally, ElementKind.Fire), "ELE 외 정의"));

            var monster = InHand(Plain);
            _ctx.Player.CurrentCrystal += 1;
            Assert.AreEqual(PlayResult.InvalidTarget,
                RejectUnchanged(() => _ctx.PlayCard(new CardPlay { Card = monster, Element = ElementKind.Fire, Position = SlotPosition.Back }), "원소 부여 카드가 아닌데 원소 선택"));

            _ctx.Player.CurrentCrystal = 0;
            Assert.AreEqual(PlayResult.NotEnoughCrystal, RejectUnchanged(() => TryImbue(card, ally, ElementKind.Fire), "Crystal 부족"));

            Assert.IsNull(ally.ElementEnhancement);
            Assert.AreEqual(CardZone.Hand, card.Zone);
        }

        [Test]
        public void NativeSpirit_OnlyOwnElement_Once()
        {
            var fire = Ally(Fire, SlotPosition.Front);
            int atk = fire.Attack.FinalValue;
            var card = InHand(Imbue);
            _ctx.Player.CurrentCrystal += 1;
            Assert.AreEqual(PlayResult.InvalidTarget, RejectUnchanged(() => TryImbue(card, fire, ElementKind.Water), "고유 원소 외 거절"));
            Assert.AreEqual(PlayResult.Ok, TryImbue(card, fire, ElementKind.Fire));
            Assert.AreEqual(atk + 1, fire.Attack.FinalValue);
            var again = InHand(Imbue);
            _ctx.Player.CurrentCrystal += 1;
            Assert.AreEqual(PlayResult.InvalidTarget, RejectUnchanged(() => TryImbue(again, fire, ElementKind.Fire), "1회 제한"));
        }

        [Test]
        public void OtherInstances_AreIsolated_SameDefinitionDifferentEntityStillLegal()
        {
            var a = Ally(Plain, SlotPosition.Front);
            var b = Ally(Plain, SlotPosition.Middle);
            Assert.AreEqual(PlayResult.Ok, DoImbue(a, ElementKind.Fire));
            Assert.IsNull(b.ElementEnhancement, "같은 정의의 다른 개체에 전파되지 않는다");
            Assert.AreEqual(PlayResult.Ok, DoImbue(b, ElementKind.Earth), "다른 합법 대상은 별도 1회");
            Assert.AreEqual((ElementKind?)ElementKind.Fire, a.ElementEnhancement);
            Assert.AreEqual((ElementKind?)ElementKind.Earth, b.ElementEnhancement);
        }

        [Test]
        public void ExecutionTime_TargetLost_NoEffect_CostAndCardMoveStand()
        {
            var ally = Ally(Plain, SlotPosition.Front);
            var card = InHand(Imbue);
            _ctx.Player.CurrentCrystal = 1;
            PlayResult result = PlayResult.Unplayable;
            _ctx.ExecuteJudgment(new JudgmentInputRecord("KillThenImbue", ally.EntityId), c =>
            {
                c.Queue.EnqueueMain(new DamageAction { Source = _ctx.Player, Target = ally, BaseDamage = 999, IgnoreDefense = true, IgnoreShield = true });
                result = c.PlayCard(new CardPlay { Card = card, Target = ally, Element = ElementKind.Fire });
            }, JudgmentInputKind.Player);
            Assert.AreEqual(PlayResult.Ok, result, "① 시점에는 합법");
            Assert.IsTrue(ally.IsDead);
            Assert.IsNull(ally.ElementEnhancement, "실행 시점 대상 무효: 효과 없음");
            Assert.AreEqual(0, CountEvents(BattleEventKind.ElementEnhanced));
            Assert.AreEqual(0, _ctx.Player.CurrentCrystal, "환불 없음 (RD08-J02와 같은 JU 계약)");
            Assert.AreEqual(CardZone.DiscardPile, card.Zone);
        }

        // ---------- A·B. 최하급 원소 정령의 단일 변환 ----------

        [Test]
        public void LowestSpirit_TransformsOnce_SameEntityAndCard_StatesKept_NoSummonEffect_EnhanceLaterSameElementOnly()
        {
            var seed = Ally(Seed, SlotPosition.Front);
            var card = seed.SourceCard;
            var entity = seed.EntityId;
            seed.Attack.AdditiveModifier += 2;
            seed.Statuses.Apply(StatusType.Weak, 1, _ctx);
            seed.Statuses.Apply(StatusType.Shield, 3, _ctx);
            int summoned = 0;
            _ctx.Triggers.AllySummoned += (c, m) => summoned++;
            long rng = _ctx.Random.ConsumedCount;

            Assert.AreEqual(PlayResult.Ok, DoImbue(seed, ElementKind.Wind));

            Assert.AreEqual(Wind, seed.DataId);
            Assert.AreEqual(entity, seed.EntityId, "같은 전장 개체 ID");
            Assert.AreSame(card, seed.SourceCard, "같은 카드 인스턴스");
            Assert.AreEqual(Wind, card.CardId, "카드 인스턴스에 현재 하급 형태 보존");
            Assert.AreEqual(Seed, card.OriginalCardId);
            Assert.IsTrue(card.HasBattleForm);
            Assert.AreEqual(2, card.Cost, "재소환 비용 2");
            Assert.AreEqual((8, 3 + 2, 1), (seed.MaxHP.FinalValue, seed.Attack.FinalValue, seed.Defense.FinalValue), "새 정의 기본값 + 기존 강화");
            Assert.AreEqual(6, seed.CurrentHP, "현재 HP = min(기존, 새 최대)");
            Assert.AreEqual(1, seed.Statuses.Stacks(StatusType.Weak), "상태 유지");
            Assert.AreEqual(3, seed.Shield, "Shield 유지 (변환은 강화가 아니다)");
            Assert.IsNull(seed.ElementEnhancement);
            Assert.AreEqual(0, summoned, "소환 특성 재발동 없음");
            Assert.AreEqual(1, CountEvents(BattleEventKind.ElementTransformed));
            Assert.AreEqual(rng, _ctx.Random.ConsumedCount);
            Assert.AreEqual((6, 2), (_ctx.Cards.Get(Seed).Hp, _ctx.Cards.Get(Seed).Atk), "원본 정의 불변");

            var sameRound = InHand(Imbue);
            _ctx.Player.CurrentCrystal += 1;
            Assert.AreEqual(PlayResult.InvalidTarget, RejectUnchanged(() => TryImbue(sameRound, seed, ElementKind.Wind), "변환 라운드 후속 강화 불가"));

            NextRound();
            var other = InHand(Imbue);
            _ctx.Player.CurrentCrystal += 1;
            Assert.AreEqual(PlayResult.InvalidTarget, RejectUnchanged(() => TryImbue(other, seed, ElementKind.Fire), "선택한 원소 변경 불가"));
            int shield = seed.Shield, atk = seed.Attack.FinalValue;
            Assert.AreEqual(PlayResult.Ok, TryImbue(other, seed, ElementKind.Wind), "이후 동일 원소 강화 1회");
            Assert.AreEqual((atk + 1, shield + 2), (seed.Attack.FinalValue, seed.Shield));
            var third = InHand(Imbue);
            _ctx.Player.CurrentCrystal += 1;
            Assert.AreEqual(PlayResult.InvalidTarget, RejectUnchanged(() => TryImbue(third, seed, ElementKind.Wind), "강화 1회"));
        }

        [Test]
        public void TransformedCard_CyclesInForm_ResummonCostsTwo_NewEntity_RecordsReset_OtherInstanceUntouched()
        {
            var seed = Ally(Seed, SlotPosition.Front);
            var card = seed.SourceCard;
            var otherSeed = InHand(Seed);
            Assert.AreEqual(PlayResult.Ok, DoImbue(seed, ElementKind.Fire));
            seed.Attack.AdditiveModifier += 4;
            var oldEntity = seed.EntityId;
            Kill(seed);

            Assert.AreEqual(CardZone.DiscardPile, card.Zone);
            Assert.AreEqual(Fire, card.CardId, "사망 시 변환 형태로 버린 더미");
            DrawBack(card);
            Assert.AreEqual((Fire, 2), (card.CardId, card.Cost), "재순환·재드로우 뒤에도 형태 유지");
            Assert.AreEqual((Seed, 1), (otherSeed.CardId, otherSeed.Cost), "같은 정의의 다른 카드 인스턴스는 원래 형태");

            int summoned = 0;
            _ctx.Triggers.AllySummoned += (c, m) => summoned++;
            _ctx.Player.CurrentCrystal = 2;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(card, null, SlotPosition.Front));
            Assert.AreEqual(0, _ctx.Player.CurrentCrystal, "재소환 비용 2");
            var again = (RuntimeMonster)_ctx.Field.At(TeamType.Player, SlotPosition.Front);
            Assert.AreNotEqual(oldEntity, again.EntityId, "새 전장 개체");
            Assert.AreEqual(Fire, again.DataId);
            Assert.AreEqual((9, 3), (again.MaxHP.FinalValue, again.Attack.FinalValue), "이전 개체 강화 초기화");
            Assert.IsNull(again.ElementEnhancement);
            Assert.AreEqual(1, summoned, "실제 재소환은 소환 특성을 정상 발동");
            Assert.AreEqual(PlayResult.Ok, DoImbue(again, ElementKind.Fire), "새 개체는 고유 원소 강화 1회 가능");
        }

        [Test]
        public void TransformedCard_SacrificeAndRevive_KeepCardForm_RevivedIsNewEntityWithoutOnSummon()
        {
            var seed = Ally(Seed, SlotPosition.Front);
            var card = seed.SourceCard;
            Assert.AreEqual(PlayResult.Ok, DoImbue(seed, ElementKind.Earth));
            var oldEntity = seed.EntityId;

            _ctx.Player.CurrentCrystal = 5;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(InHand("NEC_ACT_001"), seed));
            Assert.IsTrue(seed.IsDead, "희생은 사망 경로");
            Assert.AreEqual((CardZone.DiscardPile, Earth), (card.Zone, card.CardId));

            int summoned = 0;
            _ctx.Triggers.AllySummoned += (c, m) => summoned++;
            _ctx.Player.CurrentCrystal = 10;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay { Card = InHand("HOL_SKL_004"), ReviveTargets = new[] { card } }));
            var revived = _ctx.Allies.Single(m => !m.IsDead && ReferenceEquals(m.SourceCard, card));
            Assert.AreNotEqual(oldEntity, revived.EntityId);
            Assert.AreEqual(Earth, revived.DataId, "카드 인스턴스에 남은 전투 중 변경(형태)으로 부활 (RD08-Z04, RD07 A-08)");
            Assert.IsNull(revived.ElementEnhancement);
            Assert.AreEqual(0, summoned, "부활은 OnSummon 없음");
        }

        // ---------- C. 융합 미승계 (T21-02) ----------

        [Test]
        public void T21_02_FieldFusion_ImbuedMaterials_NotInherited_ResultMayBeImbuedOnce()
        {
            var a = Ally(MatA, SlotPosition.Front);
            var b = Ally(MatB, SlotPosition.Middle);
            Assert.AreEqual(PlayResult.Ok, DoImbue(a, ElementKind.Fire));
            Assert.AreEqual(PlayResult.Ok, DoImbue(b, ElementKind.Fire));
            var cardA = a.SourceCard;

            _ctx.Player.CurrentCrystal += 1;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay
            {
                Card = InHand(FuseCard),
                Fusion = new FusionRequest { Mode = FusionMode.Field, RecipeId = "FUS_T75", FieldMaterials = new[] { a, b } }
            }));
            var result = _ctx.Allies.Single(m => !m.IsDead && m.IsFusionResult);
            Assert.AreEqual((14, 5, 0), (result.MaxHP.FinalValue, result.Attack.FinalValue, result.Shield), "재료 원소 강화 미승계");
            Assert.IsNull(result.ElementEnhancement);
            Assert.AreEqual(MatA, cardA.CardId, "비정령 강화는 카드 형태를 바꾸지 않는다");

            Assert.AreEqual(PlayResult.Ok, DoImbue(result, ElementKind.Fire), "결과 개체 자체 1회 부여 합법");
            Assert.AreEqual(6, result.Attack.FinalValue);
            var again = InHand(Imbue);
            _ctx.Player.CurrentCrystal += 1;
            Assert.AreEqual(PlayResult.InvalidTarget, RejectUnchanged(() => TryImbue(again, result, ElementKind.Water), "결과 개체도 1회"));
        }

        [Test]
        public void FieldFusion_TransformedMaterialUsesCurrentForm_ResultHasOwnDefinition()
        {
            var seed = Ally(Seed, SlotPosition.Front);
            var seedCard = seed.SourceCard;
            Assert.AreEqual(PlayResult.Ok, DoImbue(seed, ElementKind.Fire));
            var b = Ally(MatB, SlotPosition.Middle);
            _ctx.Player.CurrentCrystal += 1;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay
            {
                Card = InHand(FuseCard),
                Fusion = new FusionRequest { Mode = FusionMode.Field, RecipeId = "FUS_T75_FIRE", FieldMaterials = new[] { seed, b } }
            }), "전장 재료는 현재 정의(변환된 하급 형태)로 레시피를 판정");
            var result = _ctx.Allies.Single(m => !m.IsDead && m.IsFusionResult);
            Assert.AreEqual(Result, result.DataId);
            Assert.IsNull(result.ElementEnhancement);
            Assert.IsFalse(result.SourceCard?.HasBattleForm ?? false, "결과는 독립 형태");
            Assert.AreEqual(Fire, seedCard.CardId, "재료 카드는 변환 형태를 유지한 채 기존 재료 이동");
        }

        [Test]
        public void HandFusion_TransformedCardInHand_IsMaterialByCurrentForm_ResultIndependent()
        {
            var seed = Ally(Seed, SlotPosition.Front);
            var seedCard = seed.SourceCard;
            Assert.AreEqual(PlayResult.Ok, DoImbue(seed, ElementKind.Fire));
            Kill(seed);
            DrawBack(seedCard);
            FillField();
            var b = InHand(MatB);
            _ctx.Player.CurrentCrystal = 1;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay
            {
                Card = InHand(FuseCard),
                Fusion = new FusionRequest { Mode = FusionMode.Hand, RecipeId = "FUS_T75_FIRE", HandMaterials = new[] { seedCard, b } }
            }));
            var resultCard = _ctx.Player.Deck.Hand.Single(c => c.IsBattleFusionResult);
            Assert.AreEqual(Result, resultCard.CardId);
            Assert.IsFalse(resultCard.HasBattleForm, "재료의 변환 형태 미승계");
            Assert.AreEqual(Fire, seedCard.CardId);
            Assert.AreNotEqual(CardZone.Hand, seedCard.Zone, "재료 카드 제거 계약 유지");
        }

        [Test]
        public void RejectedFusion_KeepsMaterialImbueState()
        {
            var a = Ally(MatA, SlotPosition.Front);
            var b = Ally(MatB, SlotPosition.Middle);
            Assert.AreEqual(PlayResult.Ok, DoImbue(a, ElementKind.Fire));
            int atk = a.Attack.FinalValue;
            var fuse = InHand(FuseCard);
            _ctx.Player.CurrentCrystal += 1;
            RejectUnchanged(() => _ctx.PlayCard(new CardPlay
            {
                Card = fuse,
                Fusion = new FusionRequest { Mode = FusionMode.Field, RecipeId = "FUS_T75_FIRE", FieldMaterials = new[] { a, b } }
            }), "레시피 불일치");
            RejectUnchanged(() => _ctx.PlayCard(new CardPlay
            {
                Card = fuse,
                Fusion = new FusionRequest { Mode = FusionMode.Field, RecipeId = "FUS_T75", FieldMaterials = new[] { a, a } }
            }), "중복 재료");
            Assert.AreEqual((ElementKind?)ElementKind.Fire, a.ElementEnhancement);
            Assert.AreEqual(atk, a.Attack.FinalValue);
            Assert.IsFalse(a.IsDead);
        }

        // ---------- IMP-026C 교차: 변환은 구독 교체, 강화는 능력·오라 유지 ----------

        [Test]
        public void Transformation_ReleasesOldDefinitionSubscriptions_EnhancementKeepsAbilitiesAndAura()
        {
            var golem = Ally(Golem, SlotPosition.Front);
            var seed = Ally(Seed, SlotPosition.Middle);
            var log = new List<string>();
            var golemSub = _ctx.Triggers.Register(TriggerEventKind.AllySummoned, TriggerEffectClass.Other, golem,
                (c, info) => new EffectAction(BattleActionType.Trigger, "golem", x => log.Add("golem")));
            var seedSub = _ctx.Triggers.Register(TriggerEventKind.AllySummoned, TriggerEffectClass.Other, seed,
                (c, info) => new EffectAction(BattleActionType.Trigger, "seed", x => log.Add("seed")));
            int reduction = MonsterEffects.DamageReductionFor(_ctx, seed);
            Assert.Greater(reduction, 0);

            Assert.AreEqual(PlayResult.Ok, DoImbue(golem, ElementKind.Earth));
            Assert.IsTrue(golemSub.IsActive, "강화는 정의를 바꾸지 않아 구독 유지");
            Assert.AreEqual(reduction, MonsterEffects.DamageReductionFor(_ctx, seed), "강화 원천의 오라 유지");

            Assert.AreEqual(PlayResult.Ok, DoImbue(seed, ElementKind.Water));
            Assert.IsFalse(seedSub.IsActive, "변환은 이전 정의의 구독을 남기지 않는다 (RD-15 공통 처리, RD-10 S03)");

            Ally(Plain, SlotPosition.Back);
            CollectionAssert.AreEqual(new[] { "golem" }, log);
        }

        // ---------- D. 전투 종료·런 원본 ----------

        [Test]
        public void RunDeck_IsUnchanged_NextBattleStartsFromOriginalForm_ForfeitLeaksNothing()
        {
            var data = GameDataLoader.Load(StageOneBattleSim.Data());
            AddTestDefinitions(data.Cards);
            var run = RunFlow.NewRun("IMP075-RUN", 7501L, "ELE", 80, new[] { Seed, Imbue, Seed }, new string[0],
                tutorialEnabled: false, mode: RunMode.TwoFloors);
            var before = run.Deck.Select(c => (c.InstanceId, c.CardId)).ToArray();

            var first = RunBattle.Start(run, data);
            first.StartPlayerTurn();
            var hand = first.Player.Deck.Hand;
            var seedCard = hand.First(c => c.CardId == Seed);
            first.Player.CurrentCrystal = 5;
            Assert.AreEqual(PlayResult.Ok, first.PlayCard(seedCard, null, SlotPosition.Front));
            var seed = (RuntimeMonster)first.Field.At(TeamType.Player, SlotPosition.Front);
            Assert.AreEqual(PlayResult.Ok, first.PlayCard(new CardPlay { Card = hand.First(c => c.CardId == Imbue), Target = seed, Element = ElementKind.Water }));
            Assert.AreEqual(Water, seedCard.CardId);

            CollectionAssert.AreEqual(before, run.Deck.Select(c => (c.InstanceId, c.CardId)).ToArray(), "전투 중에도 런 원본 불변");
            RunBattle.Forfeit(run, first);
            CollectionAssert.AreEqual(before, run.Deck.Select(c => (c.InstanceId, c.CardId)).ToArray(), "포기 뒤 런 원본 불변");

            var run2 = RunFlow.NewRun("IMP075-RUN2", 7502L, "ELE", 80, new[] { Seed, Imbue, Seed }, new string[0],
                tutorialEnabled: false, mode: RunMode.TwoFloors);
            var second = RunBattle.Start(run2, data);
            Assert.IsTrue(second.Player.Deck.DrawPile.Concat(second.Player.Deck.Hand).Where(c => c.OriginalCardId == Seed)
                .All(c => c.CardId == Seed && !c.HasBattleForm && c.Cost == 1), "새 전투는 원본 형태에서 시작");
        }

        [Test]
        public void BattleCardsAreBattleCopies_SameRunDeckNextBattle_OriginalFormAndCost()
        {
            var data = GameDataLoader.Load(StageOneBattleSim.Data());
            AddTestDefinitions(data.Cards);
            var run = RunFlow.NewRun("IMP075-NEXT", 7503L, "ELE", 80, new[] { Seed, Imbue }, new string[0],
                tutorialEnabled: false, mode: RunMode.TwoFloors);
            var first = RunBattle.Start(run, data);
            first.StartPlayerTurn();
            var seedCard = first.Player.Deck.Hand.First(c => c.CardId == Seed);
            first.Player.CurrentCrystal = 5;
            Assert.AreEqual(PlayResult.Ok, first.PlayCard(seedCard, null, SlotPosition.Front));
            var seed = (RuntimeMonster)first.Field.At(TeamType.Player, SlotPosition.Front);
            Assert.AreEqual(PlayResult.Ok, first.PlayCard(new CardPlay { Card = first.Player.Deck.Hand.First(c => c.CardId == Imbue), Target = seed, Element = ElementKind.Fire }));
            // 비상 중단 정리 경로 (공개 경로: Trigger 깊이 한도 초과)
            first.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "overflow", null) { TriggerDepth = BattleLimits.MaxTriggerDepth + 1 });
            Assert.IsTrue(first.IsBattleEnded);
            first.EndBattleCleanup();

            var next = RunBattle.Start(run, data);
            var again = next.Player.Deck.DrawPile.Concat(next.Player.Deck.Hand).Single(c => c.InstanceId == seedCard.InstanceId);
            Assert.AreNotSame(seedCard, again, "전투 카드는 전투마다 새 사본");
            Assert.AreEqual((Seed, 1, false), (again.CardId, again.Cost, again.HasBattleForm), "다음 전투는 원본 형태·비용");
        }

        // ---------- 결정성 ----------

        [Test]
        public void SameSeedSameInputs_SameEventsAndRng()
        {
            string Run()
            {
                SetUp();
                var seed = Ally(Seed, SlotPosition.Front);
                var plain = Ally(Plain, SlotPosition.Middle);
                DoImbue(seed, ElementKind.Wind);
                DoImbue(plain, ElementKind.Water);
                NextRound();
                DoImbue(seed, ElementKind.Wind);
                Kill(seed);
                var kinds = string.Join(",", _sink.Batches.SelectMany(b => b.Events).Select(e => $"{e.Sequence}:{e.Kind}"));
                return $"{_ctx.Random.ConsumedCount}|{seed.SourceCard.CardId}|{kinds}";
            }
            var first = Run();
            Assert.AreEqual(first, Run());
            StringAssert.Contains(nameof(BattleEventKind.ElementTransformed), first);
        }

        private sealed class RecordingSink : IBattleEventSink
        {
            public readonly List<JudgmentEventBatch> Batches = new List<JudgmentEventBatch>();
            public void OnJudgmentSettled(JudgmentEventBatch batch) => Batches.Add(batch);
        }
    }
}
