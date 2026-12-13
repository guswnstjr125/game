using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-027 (#172) 플레이어 시스템 통합 검증 (`RD-03` §4, `RD-05` JU, `RD-07` 카드 영역·Echo, `RD-08` 희생·회복·부활,
    /// `RD-09` 융합·진화, `RD-15` 원소 부여, `RD-10` §6·§7 D02~D04·CID1).
    /// 네 클래스의 실제 처리 경로(CardPlay·BattleContext·ActionQueue·TriggerBus·RunBattle)를 한 전투·한 런 흐름에서 함께 실행하고,
    /// 카드 영역·ID 불변식, 효과 출처 독립성, 결정성, 비상 중단·포기·정상 정산을 확인한다.
    /// 역사 테스트 연결: T7-36·T7-39·T8-40·T9-18·T9-19·T10-25·T10-26 (CANDIDATE 분류 유지).
    /// 공식 ELE 정령·원소 부여·BEA 진화 정의는 아직 Core 카탈로그에 없으므로 테스트 전용 정의를 쓴다 (연결은 IMP-040B·IMP-042).
    /// 플레이어 클래스와 다른 클래스 카드를 손에 넣는 것은 테스트 전용 주입이다. 클래스별 획득 풀 격리는 RD-12 후속 책임이다.
    /// </summary>
    [Category("IMP_027")]
    public class Imp027PlayerSystemIntegrationTests
    {
        private const string Plain = "NEC_MON_001";
        private const string Golem = "NEU_MON_007";      // Front 피해 감소 오라
        private const string HolHeal = "HOL_SKL_001";    // 신성한 빛 회복 5
        private const string HolPrayer = "HOL_SKL_004";  // 부활
        private const string EchoSkill = "NEC_SKL_002";  // 이 테스트의 카탈로그 사본에서만 Echo
        private const string SacMon = "NEC_T27_SAC";
        private const string Seed = "ELE_T27_SEED";
        private const string Fire = "ELE_T27_FIRE";
        private const string Earth = "ELE_T27_EARTH";
        private const string Imbue = "ELE_T27_IMBUE";
        private const string MatA = "ELE_T27_MAT_A";
        private const string MatB = "ELE_T27_MAT_B";
        private const string Result = "ELE_T27_RESULT";
        private const string FuseCard = "ELE_T27_FUSE";
        private const string Recipe = "FUS_T27";
        private const string Quick = "BEA_T27_QUICK";    // 1라운드 → BeastA / BeastB (가중치 1:1, Core 난수)
        private const string BeastA = "BEA_T27_BEAST_A";
        private const string BeastB = "BEA_T27_BEAST_B";
        private const string ForeignSac = "ELE_T27_SAC";
        private const string ForeignFuse = "NEC_T27_FUSE";
        private const string ForeignImbue = "NEU_T27_IMBUE";

        private static readonly SlotPosition[] Slots = { SlotPosition.Front, SlotPosition.Middle, SlotPosition.Back, SlotPosition.Extra1 };

        // ======================================================================
        // 테스트 전용 정의와 전투·런 구성
        // ======================================================================

        private static void AddTestDefinitions(CardCatalog cards)
        {
            cards.Add(new CardDefinition { Id = SacMon, Class = "NEC", Type = CardType.Monster, Cost = 1, Hp = 7, Atk = 2, SacrificeMin = 1, SacrificeMax = 1 });
            cards.Add(new CardDefinition
            {
                Id = Seed, Class = "ELE", Type = CardType.Monster, Cost = 1, Hp = 6, Atk = 2,
                ElementForms = new Dictionary<ElementKind, string> { [ElementKind.Fire] = Fire, [ElementKind.Earth] = Earth }
            });
            cards.Add(new CardDefinition { Id = Fire, Class = "ELE", Type = CardType.Monster, Cost = 2, Hp = 9, Atk = 3, NativeElement = ElementKind.Fire });
            cards.Add(new CardDefinition { Id = Earth, Class = "ELE", Type = CardType.Monster, Cost = 2, Hp = 11, Atk = 2, Def = 1, NativeElement = ElementKind.Earth });
            cards.Add(new CardDefinition { Id = Imbue, Class = "ELE", Type = CardType.Skill, Cost = 1, ImbuesElement = true });
            cards.Add(new CardDefinition { Id = MatA, Class = "ELE", Type = CardType.Monster, Cost = 1, Hp = 6, Atk = 2 });
            cards.Add(new CardDefinition { Id = MatB, Class = "ELE", Type = CardType.Monster, Cost = 1, Hp = 7, Atk = 3 });
            cards.Add(new CardDefinition { Id = Result, Class = "ELE", Type = CardType.Monster, Cost = 2, Hp = 14, Atk = 5 });
            cards.Add(new CardDefinition { Id = FuseCard, Class = "ELE", Type = CardType.Skill, Cost = 1, FusionRecipeIds = new List<string> { Recipe } });
            cards.Add(new CardDefinition { Id = Quick, Class = "BEA", Type = CardType.Monster, Cost = 1, Hp = 10, Atk = 2 });
            cards.Add(new CardDefinition { Id = BeastA, Class = "BEA", Type = CardType.Monster, Cost = 1, Hp = 20, Atk = 5, Def = 1 });
            cards.Add(new CardDefinition { Id = BeastB, Class = "BEA", Type = CardType.Monster, Cost = 1, Hp = 18, Atk = 6 });
            // 효과 소유 클래스가 맞지 않는 정의 (권한 경계 확인용)
            cards.Add(new CardDefinition { Id = ForeignSac, Class = "ELE", Type = CardType.Monster, Cost = 1, Hp = 5, Atk = 1, SacrificeMin = 1, SacrificeMax = 1 });
            cards.Add(new CardDefinition { Id = ForeignFuse, Class = "NEC", Type = CardType.Skill, Cost = 1, FusionRecipeIds = new List<string> { Recipe } });
            cards.Add(new CardDefinition { Id = ForeignImbue, Class = "NEU", Type = CardType.Skill, Cost = 1, ImbuesElement = true });
        }

        private static EvolutionCatalog TestEvolution()
        {
            var c = new EvolutionCatalog();
            c.AddStage(Quick, 1);
            c.AddPath(Quick, BeastA, 1);
            c.AddPath(Quick, BeastB, 1);
            return c;
        }

        private sealed class World
        {
            public BattleContext Ctx;
            public RecordingSink Sink;
            public RuntimeEnemy Enemy;
            /// <summary>이 전투에서 만든 모든 카드 인스턴스 (Echo 사본 포함).</summary>
            public readonly List<RuntimeCard> Cards = new List<RuntimeCard>();
            /// <summary>발급된 전장 개체 ID → 그 ID를 받은 개체. 같은 ID가 다른 개체에 재사용되면 안 된다.</summary>
            public readonly Dictionary<BattleEntityId, RuntimeUnit> EntityOwners = new Dictionary<BattleEntityId, RuntimeUnit>();

            public RuntimeDeck Deck => Ctx.Player.Deck;

            public RuntimeCard InHand(string cardId)
            {
                var card = Ctx.Cards.Get(cardId).CreateCard(Deck.NextInstanceId(), false);
                Assert.IsTrue(Deck.AddToHand(card), cardId);
                Cards.Add(card);
                return card;
            }

            public RuntimeMonster Ally(string cardId, SlotPosition pos)
            {
                var card = InHand(cardId);
                Ctx.Player.CurrentCrystal += card.Cost;
                Assert.AreEqual(PlayResult.Ok, Ctx.PlayCard(card, null, pos), cardId);
                return (RuntimeMonster)Ctx.Field.At(TeamType.Player, pos);
            }

            public PlayResult Play(CardPlay play)
            {
                Ctx.Player.CurrentCrystal += play.Card.Cost;
                return Ctx.PlayCard(play);
            }

            public void Kill(RuntimeUnit unit) =>
                Ctx.ExecuteJudgment(new JudgmentInputRecord("Kill", unit.EntityId),
                    c => c.Queue.EnqueueMain(new DamageAction { Source = Ctx.Player, Target = unit, BaseDamage = 999, IgnoreDefense = true, IgnoreShield = true }),
                    JudgmentInputKind.System);

            public void NextRound()
            {
                Ctx.ExecuteJudgment(new JudgmentInputRecord("RoundEnd"), c => c.EndRound(), JudgmentInputKind.System);
                Ctx.BeginTurn();
                Ctx.Player.ResetCrystalForTurn();
            }

            public RuntimeMonster AllyFrom(RuntimeCard card) =>
                Ctx.Allies.SingleOrDefault(a => !a.IsDead && ReferenceEquals(a.SourceCard, card));

            public IEnumerable<BattleEventRecord> AllEvents => Sink.Batches.SelectMany(b => b.Events);
        }

        private static World NewWorld(int seed, string playerClass)
        {
            var w = new World { Ctx = new BattleContext(seed) };
            w.Ctx.Cards = StageOneCards.Create();
            var full = StageOneBattleSim.Loaded().Cards;
            w.Ctx.Cards.Add(full.Get(HolHeal));
            w.Ctx.Cards.Add(full.Get(HolPrayer));
            w.Ctx.Cards.Get(EchoSkill).Echo = true; // StageOneCards.Create()는 호출마다 새 카탈로그다
            AddTestDefinitions(w.Ctx.Cards);
            var fusion = new FusionCatalog();
            fusion.AddFixed(Recipe, MatA, MatB, Result);
            w.Ctx.Fusion = fusion;
            w.Ctx.Evolution = TestEvolution();
            w.Ctx.Player = new RuntimePlayer("P", 80, new RuntimeDeck(new RuntimeCard[0], w.Ctx.Random), playerClass);
            w.Enemy = new RuntimeEnemy("E1", "ENE_TEST", 999, 0, 0, false);
            w.Ctx.Field.PlaceEnemy(w.Enemy, SlotPosition.Front, w.Ctx);
            w.Ctx.BeginTurn();
            w.Ctx.Player.ResetCrystalForTurn();
            w.Sink = new RecordingSink();
            w.Ctx.Events.Sink = w.Sink;
            return w;
        }

        private static GameDataLoadResult NewRunData()
        {
            var data = GameDataLoader.Load(StageOneBattleSim.Data());
            AddTestDefinitions(data.Cards);
            data.Fusion.AddFixed(Recipe, MatA, MatB, Result);
            return data;
        }

        private static RunState NewRun(string id, long seed, params string[] extraCards)
        {
            var deck = new List<string> { Plain, Plain, HolHeal };
            deck.AddRange(extraCards);
            return RunFlow.NewRun(id, seed, "ELE", 80, deck.ToArray(), new string[0], tutorialEnabled: false, mode: RunMode.FiveFloors);
        }

        private static (int, string, bool)[] RunDeck(RunState run) =>
            run.Deck.OrderBy(c => c.InstanceId).Select(c => (c.InstanceId, c.CardId, c.FromFusion)).ToArray();

        private static void DrawAll(BattleContext ctx)
        {
            while (ctx.Player.Deck.DrawPile.Count > 0 && ctx.Player.Deck.Hand.Count < RuntimeDeck.HandLimit) ctx.Player.Deck.Draw(1);
        }

        private static RuntimeCard HandCard(BattleContext ctx, string cardId) => ctx.Player.Deck.Hand.First(c => c.CardId == cardId);

        private static RuntimeCard NewBattleCard(BattleContext ctx, string cardId)
        {
            var card = ctx.Cards.Get(cardId).CreateCard(ctx.Player.Deck.NextInstanceId(), false);
            Assert.IsTrue(ctx.Player.Deck.AddToHand(card), cardId);
            return card;
        }

        /// <summary>재료 두 장을 소환한 뒤 필드 융합 (RD-09 F05). 재료 카드는 ExhaustPile.</summary>
        private static void FieldFusion(BattleContext ctx)
        {
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(HandCard(ctx, MatA), null, SlotPosition.Front));
            var a = (RuntimeMonster)ctx.Field.At(TeamType.Player, SlotPosition.Front);
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(HandCard(ctx, MatB), null, SlotPosition.Middle));
            var b = (RuntimeMonster)ctx.Field.At(TeamType.Player, SlotPosition.Middle);
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(new CardPlay
            {
                Card = HandCard(ctx, FuseCard),
                Fusion = new FusionRequest { Mode = FusionMode.Field, RecipeId = Recipe, FieldMaterials = new[] { a, b } }
            }));
            Assert.AreEqual((CardZone.ExhaustPile, CardZone.ExhaustPile), (a.SourceCard.Zone, b.SourceCard.Zone), "융합 재료는 전투에서 소멸 (IMP-025A 계약)");
        }

        private static void WinBattle(BattleContext ctx)
        {
            ctx.ExecuteJudgment(new JudgmentInputRecord("KillAllEnemies", ctx.Player.EntityId), c =>
            {
                foreach (var e in c.Enemies.Where(x => !x.IsDead).ToArray())
                    c.Queue.EnqueueMain(new DamageAction { Source = c.Player, Target = e, BaseDamage = 999, IgnoreDefense = true, IgnoreShield = true });
            }, JudgmentInputKind.System);
            Assert.AreEqual(BattleOutcome.Victory, ctx.Outcome);
        }

        private static void EmergencyStop(BattleContext ctx)
        {
            ctx.ExecuteJudgment(new JudgmentInputRecord("Overflow", ctx.Player.EntityId),
                c => c.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "overflow", null) { TriggerDepth = BattleLimits.MaxTriggerDepth + 1 }),
                JudgmentInputKind.System);
            Assert.IsTrue(ctx.Queue.EmergencyStopped || ctx.Outcome == BattleOutcome.EmergencyStopped, "공개 경로 비상 중단 (Trigger 깊이 초과)");
        }

        // ======================================================================
        // 카드 영역·ID·JU 정착 불변식 (RD-03 §4, RD-07 영역, RD-05 정착)
        // ======================================================================

        private static void AssertSettledInvariants(World w, string step)
        {
            var deck = w.Deck;
            var lists = new (CardZone zone, IReadOnlyList<RuntimeCard> cards)[]
            {
                (CardZone.DrawPile, deck.DrawPile), (CardZone.Hand, deck.Hand), (CardZone.DiscardPile, deck.DiscardPile),
                (CardZone.ExhaustPile, deck.ExhaustPile), (CardZone.OnField, deck.OnField), (CardZone.Destroyed, deck.Destroyed),
                (CardZone.InUse, deck.InUse)
            };
            foreach (var card in deck.Hand.Concat(deck.DrawPile).Concat(deck.DiscardPile).Concat(deck.ExhaustPile))
                if (!w.Cards.Contains(card)) w.Cards.Add(card); // Echo 사본 등 전투 생성 카드도 추적

            foreach (var card in w.Cards)
            {
                var holders = lists.Where(l => l.cards.Contains(card)).Select(l => l.zone).ToArray();
                Assert.LessOrEqual(holders.Length, 1, $"{step}: {card} 가 두 영역 이상에 있다 ({string.Join(",", holders)})");
                if (holders.Length == 1) Assert.AreEqual(holders[0], card.Zone, $"{step}: {card} 영역 표시 불일치");
                else Assert.That(card.Zone, Is.EqualTo(CardZone.Removed).Or.EqualTo(CardZone.PlayedThisTurn), $"{step}: {card} 는 영역 목록에 없으면 수명 종료여야 한다");
            }
            var listed = lists.SelectMany(l => l.cards).ToArray();
            Assert.AreEqual(listed.Length, listed.Select(c => c.InstanceId).Distinct().Count(), $"{step}: 카드 InstanceId 중복");
            Assert.AreEqual(0, deck.InUse.Count, $"{step}: 정착 뒤 사용 중 카드가 남지 않는다");
            Assert.AreEqual(0, w.Ctx.Queue.PendingCount, $"{step}: 정착 뒤 대기 액션 없음");

            var living = w.Ctx.Allies.Where(a => !a.IsDead).ToArray();
            Assert.AreEqual(living.Length, living.Select(a => a.EntityId).Distinct().Count(), $"{step}: 살아 있는 아군 개체 ID 중복");
            foreach (var ally in living)
            {
                Assert.IsTrue(ally.EntityId.HasValue, $"{step}: 전장 개체는 ID가 있다");
                if (w.EntityOwners.TryGetValue(ally.EntityId.Value, out var owner))
                    Assert.AreSame(owner, ally, $"{step}: 개체 ID {ally.EntityId} 가 다른 개체에 재사용됐다");
                else w.EntityOwners[ally.EntityId.Value] = ally;
                if (ally.SourceCard != null && !ally.IsToken)
                {
                    Assert.AreEqual(CardZone.OnField, ally.SourceCard.Zone, $"{step}: 전장 개체의 카드는 OnField");
                    Assert.AreEqual(1, living.Count(o => ReferenceEquals(o.SourceCard, ally.SourceCard)), $"{step}: 카드 하나에 살아 있는 개체 둘");
                }
            }
            Assert.AreEqual(deck.OnField.Count, living.Count(a => a.SourceCard != null && !a.IsToken), $"{step}: OnField 카드 수 = 전장 개체 수");
        }

        // ======================================================================
        // 공통 시나리오: 한 전투에서 NEC 희생 → ELE 원소 변환 → Echo → 라운드(BEA 진화) → 죽음 → HOL 부활·회복 → ELE 융합
        // ======================================================================

        private sealed class ScenarioTrace
        {
            public string Evolved;
            public BattleEntityId? SpiritBefore, SpiritRevived, QuickBefore, QuickAfter;
            public int SpiritCardInstance;
        }

        private static ScenarioTrace RunFourClassScenario(World w)
        {
            var t = new ScenarioTrace();
            var ctx = w.Ctx;
            AssertSettledInvariants(w, "start");

            // 소환 3기
            var fodder = w.Ally(Plain, SlotPosition.Front);
            var spirit = w.Ally(Seed, SlotPosition.Middle);
            var quick = w.Ally(Quick, SlotPosition.Back);
            t.SpiritBefore = spirit.EntityId;
            t.QuickBefore = quick.EntityId;
            t.SpiritCardInstance = spirit.SourceCard.InstanceId;
            AssertSettledInvariants(w, "summon");

            // NEC: 희생 1 + 소환 (RD-08 S08)
            var sacCard = w.InHand(SacMon);
            Assert.AreEqual(PlayResult.Ok, w.Play(new CardPlay { Card = sacCard, Sacrifices = new[] { fodder } })); // 필수 희생은 칸 지정 없음 (RD08-S14)
            Assert.IsTrue(fodder.IsDead, "희생 대상 제거");
            Assert.AreEqual(CardZone.DiscardPile, fodder.SourceCard.Zone, "희생된 카드는 버린 더미");
            Assert.AreEqual(1, w.AllEvents.Count(e => e.Kind == BattleEventKind.Sacrificed));
            Assert.IsNotNull(w.AllyFrom(sacCard), "희생 몬스터 소환");
            AssertSettledInvariants(w, "NEC sacrifice");

            // ELE: 최하급 정령 → 불 (같은 개체·같은 카드 인스턴스, 카드 형태 유지)
            Assert.AreEqual(PlayResult.Ok, w.Play(new CardPlay { Card = w.InHand(Imbue), Target = spirit, Element = ElementKind.Fire }));
            Assert.AreEqual(Fire, spirit.DataId);
            Assert.AreEqual(t.SpiritBefore, spirit.EntityId, "원소 변환은 같은 개체");
            Assert.AreEqual((Fire, Seed, true), (spirit.SourceCard.CardId, spirit.SourceCard.OriginalCardId, spirit.SourceCard.HasBattleForm));
            AssertSettledInvariants(w, "ELE transform");

            // Echo 스킬 사용 → 예약 (RD-07 Echo)
            var echo = w.InHand(EchoSkill);
            Assert.AreEqual(PlayResult.Ok, w.Play(new CardPlay { Card = echo }));
            Assert.AreEqual(1, w.AllEvents.Count(e => e.Kind == BattleEventKind.EchoReserved));
            AssertSettledInvariants(w, "Echo reserve");

            // 턴 종료 → 다음 플레이어 턴: Echo 사본 생성 (소환 라운드는 진화 계수하지 않는다, RD-09)
            Assert.AreEqual(BattleOutcome.None, ctx.EndPlayerTurn());
            ctx.StartPlayerTurn();
            Assert.IsFalse(quick.IsDead);
            Assert.AreEqual(Quick, quick.DataId, "소환 라운드 종료는 계수 0");
            var echoCopy = w.Deck.Hand.SingleOrDefault(c => c.EchoOriginalInstanceId == echo.InstanceId);
            Assert.IsNotNull(echoCopy, "Echo 사본이 다음 턴 손패에");
            AssertSettledInvariants(w, "turn 2");

            // Echo 사본 사용 → 수명 종료
            Assert.AreEqual(PlayResult.Ok, w.Play(new CardPlay { Card = echoCopy }));
            ctx.Queue.Process();
            Assert.AreEqual(CardZone.Removed, echoCopy.Zone, "Echo 사본은 사용 뒤 어느 영역에도 남지 않는다");
            AssertSettledInvariants(w, "Echo copy used");

            // 다음 라운드: BEA 진화 (1라운드 생존, 분기 가중치 1:1 → Core 난수)
            Assert.AreEqual(BattleOutcome.None, ctx.EndPlayerTurn());
            ctx.StartPlayerTurn();
            Assert.That(quick.DataId, Is.EqualTo(BeastA).Or.EqualTo(BeastB), "1라운드 생존 뒤 진화");
            t.Evolved = quick.DataId;
            t.QuickAfter = quick.EntityId;
            Assert.AreEqual(t.QuickBefore, t.QuickAfter, "진화는 같은 개체 ID");
            Assert.AreEqual(Quick, quick.SourceCard.CardId, "진화는 카드 형태를 바꾸지 않는다");
            AssertSettledInvariants(w, "BEA evolved");

            // 원소 변환된 개체 사망 → 카드는 현재 형태로 버린 더미
            var spiritCard = spirit.SourceCard;
            w.Kill(spirit);
            Assert.IsTrue(spirit.IsDead);
            Assert.AreEqual((CardZone.DiscardPile, Fire), (spiritCard.Zone, spiritCard.CardId));
            AssertSettledInvariants(w, "spirit death");

            // HOL: 부활 → 새 개체 ID, 같은 카드 인스턴스, 현재 형태, OnSummon 미발동, 효과 초기화
            int summoned = 0;
            Action<BattleContext, RuntimeMonster> onSummon = (_, __) => summoned++;
            ctx.Triggers.AllySummoned += onSummon;
            int revivedEvents = w.AllEvents.Count(e => e.Kind == BattleEventKind.Revived);
            Assert.AreEqual(PlayResult.Ok, w.Play(new CardPlay { Card = w.InHand(HolPrayer), ReviveTargets = new[] { spiritCard } }));
            var revived = w.AllyFrom(spiritCard);
            Assert.IsNotNull(revived, "부활");
            Assert.AreNotEqual(t.SpiritBefore, revived.EntityId, "부활은 새 개체 ID");
            Assert.AreEqual(t.SpiritCardInstance, revived.SourceCard.InstanceId, "같은 카드 인스턴스");
            Assert.AreEqual(Fire, revived.DataId, "부활은 카드의 현재 형태 (RD08-Z04)");
            Assert.IsNull(revived.ElementTransformedRound, "부활 개체는 원소 기록 없음");
            ctx.Triggers.AllySummoned -= onSummon;
            Assert.AreEqual(0, summoned, "부활은 OnSummon 미발동 (R06)");
            Assert.AreEqual(revivedEvents + 1, w.AllEvents.Count(e => e.Kind == BattleEventKind.Revived));
            t.SpiritRevived = revived.EntityId;
            AssertSettledInvariants(w, "HOL revive");

            // HOL: 회복
            quick.CurrentHP = quick.MaxHP.FinalValue - 7;
            int before = quick.CurrentHP;
            Assert.AreEqual(PlayResult.Ok, w.Play(new CardPlay { Card = w.InHand(HolHeal), Target = quick }));
            Assert.AreEqual(before + 5, quick.CurrentHP, "신성한 빛 회복 5");
            AssertSettledInvariants(w, "HOL heal");

            // ELE: 손패 융합 (전장 만석일 때만, RD-09 F06) → 재료 소멸, 결과 소환
            while (ctx.Field.AutoAllySlot() is SlotPosition free) w.Ally(Plain, free);
            var a = w.InHand(MatA);
            var b = w.InHand(MatB);
            Assert.AreEqual(PlayResult.Ok, w.Play(new CardPlay
            {
                Card = w.InHand(FuseCard),
                Fusion = new FusionRequest { Mode = FusionMode.Hand, RecipeId = Recipe, HandMaterials = new[] { a, b } }
            }));
            Assert.AreEqual((CardZone.ExhaustPile, CardZone.ExhaustPile), (a.Zone, b.Zone), "융합 재료는 전투에서 소멸 (IMP-025A 계약)");
            var result = w.Deck.Hand.Single(c => c.IsBattleFusionResult);
            Assert.AreEqual(Result, result.CardId, "손패 융합 결과는 전투 생성 카드로 손패에 (IMP-025A)");
            Assert.IsTrue(result.BattleCardId.HasValue);
            w.Cards.Add(result);
            AssertSettledInvariants(w, "ELE hand fusion");

            Assert.AreEqual(BattleOutcome.None, ctx.Outcome);
            return t;
        }

        // ======================================================================
        // GROUP-01·02·03: 네 클래스 실제 처리 경로 + 카드·개체 수명주기 + JU 정착
        // ======================================================================

        [Test]
        public void G01_G02_FourClassHandlers_OneBattle_ZoneAndIdInvariantsHoldAfterEveryJudgment()
        {
            var w = NewWorld(2701, "NEC");
            var t = RunFourClassScenario(w);
            Assert.AreEqual(t.QuickBefore, t.QuickAfter);
            Assert.AreNotEqual(t.SpiritBefore, t.SpiritRevived);
            Assert.IsFalse(w.EntityOwners.ContainsKey(default(BattleEntityId)));
            // 버려진 사망 개체의 ID가 다른 개체에 재사용되지 않았다 (불변식에서 매 정착마다 확인)
            Assert.GreaterOrEqual(w.EntityOwners.Count, 6, "소환 3 + 희생 소환 + 부활 + 융합 결과");
        }

        [Test]
        public void G01_CrossClassAuthority_EffectOwnershipByDefinition_NoPlayerClassGate_RejectsLeaveNoTrace()
        {
            // 플레이어 클래스 BEA. 효과 권한은 카드 정의의 소유 클래스로 판정하고, 플레이어 클래스 런타임 게이트는 없다 (IMP-075 정책 유지).
            var w = NewWorld(2702, "BEA");
            var fodder = w.Ally(Plain, SlotPosition.Front);
            var spirit = w.Ally(Seed, SlotPosition.Middle);
            var mat = w.Ally(MatA, SlotPosition.Back);
            AssertSettledInvariants(w, "setup");

            (int crystal, int batches, long rng, int hand, int allies, int discard) Snap() =>
                (w.Ctx.Player.CurrentCrystal, w.Sink.Batches.Count, w.Ctx.Random.ConsumedCount, w.Deck.Hand.Count, w.Ctx.Allies.Count(x => !x.IsDead), w.Deck.DiscardPile.Count);

            void Reject(string because, Func<PlayResult> attempt)
            {
                var s = Snap();
                var r = attempt();
                Assert.AreNotEqual(PlayResult.Ok, r, because);
                Assert.AreEqual(s, Snap(), because + ": 거부된 입력은 비용·사건·난수·영역 변화 0 (T8-40)");
            }

            var foreignSac = w.InHand(ForeignSac);
            var foreignFuse = w.InHand(ForeignFuse);
            var foreignImbue = w.InHand(ForeignImbue);
            var heal = w.InHand(HolHeal);
            var imbue = w.InHand(Imbue);
            w.Ctx.Player.CurrentCrystal = 10;

            Reject("희생 권한 없는 ELE 정의", () => w.Ctx.PlayCard(new CardPlay { Card = foreignSac, Sacrifices = new[] { fodder }, Position = SlotPosition.Extra1 }));
            Reject("융합 권한 없는 NEC 정의", () => w.Ctx.PlayCard(new CardPlay
            {
                Card = foreignFuse, Fusion = new FusionRequest { Mode = FusionMode.Field, RecipeId = Recipe, FieldMaterials = new[] { mat, fodder } }
            }));
            Assert.AreEqual(PlayResult.InvalidDefinition, w.Ctx.PlayCard(new CardPlay { Card = foreignImbue, Target = spirit, Element = ElementKind.Fire }), "ELE 외 원소 부여 정의");
            Reject("부활 대상을 받지 않는 카드", () => w.Ctx.PlayCard(new CardPlay { Card = heal, Target = fodder, ReviveTargets = new[] { fodder.SourceCard } }));
            Reject("원소 선택 없는 원소 부여", () => w.Ctx.PlayCard(new CardPlay { Card = imbue, Target = spirit }));

            // 정의 소유 클래스가 맞는 카드는 플레이어 클래스(BEA)와 무관하게 실제 처리 경로로 동작한다
            fodder.CurrentHP = 2;
            Assert.AreEqual(PlayResult.Ok, w.Ctx.PlayCard(new CardPlay { Card = heal, Target = fodder }), "HOL 회복");
            Assert.AreEqual(7, fodder.CurrentHP);
            Assert.AreEqual(PlayResult.Ok, w.Ctx.PlayCard(new CardPlay { Card = imbue, Target = spirit, Element = ElementKind.Earth }), "ELE 원소 변환");
            Assert.AreEqual(Earth, spirit.DataId);
            var sac = w.InHand(SacMon);
            Assert.AreEqual(PlayResult.Ok, w.Play(new CardPlay { Card = sac, Sacrifices = new[] { fodder } }), "NEC 희생");
            AssertSettledInvariants(w, "authority");
        }

        // ======================================================================
        // GROUP-04: 효과 출처·수명 독립성
        // ======================================================================

        [Test]
        public void G04_EffectSources_AuraStatusShieldEnhancementIndependent_EvolutionKeeps_ReviveResets()
        {
            var w = NewWorld(2704, "BEA");
            var golem = w.Ally(Golem, SlotPosition.Front);
            var quick = w.Ally(Quick, SlotPosition.Middle);
            var control = w.Ally(Plain, SlotPosition.Back); // 진화하지 않는 대조 개체
            foreach (var u in new RuntimeMonster[] { quick, control })
            {
                u.Statuses.Apply(StatusType.Weak, 2, w.Ctx);
                u.Shield = 3;
            }
            Assert.AreEqual(PlayResult.Ok, w.Play(new CardPlay { Card = w.InHand(Imbue), Target = quick, Element = ElementKind.Earth }), "비정령 원소 강화");
            int defBonus = quick.Defense.AdditiveModifier;
            Assert.AreEqual(ElementKind.Earth, quick.ElementEnhancement);
            int aura = MonsterEffects.DamageReductionFor(w.Ctx, quick);
            Assert.Greater(aura, 0, "Front 오라 적용");

            // 진화: 같은 개체, 상태·Shield·원소 강화 유지 (대조 개체와 같은 라운드 경계 처리를 받는다)
            var id = quick.EntityId;
            w.NextRound(); // 소환 라운드: 계수 0
            Assert.AreEqual(Quick, quick.DataId);
            w.NextRound();
            Assert.That(quick.DataId, Is.EqualTo(BeastA).Or.EqualTo(BeastB));
            Assert.AreEqual(id, quick.EntityId);
            Assert.AreEqual(control.Statuses.Stacks(StatusType.Weak), quick.Statuses.Stacks(StatusType.Weak), "진화는 상태를 지우거나 다시 적용하지 않는다");
            Assert.AreEqual(control.Shield, quick.Shield, "진화는 Shield를 바꾸지 않는다");
            Assert.AreEqual(ElementKind.Earth, quick.ElementEnhancement, "원소 강화 유지");
            Assert.AreEqual(defBonus, quick.Defense.AdditiveModifier, "강화 수정치 유지");
            Assert.AreEqual(aura, MonsterEffects.DamageReductionFor(w.Ctx, quick), "오라 몫 중복 없음");
            AssertSettledInvariants(w, "evolved");

            // 오라 원천 제거: 오라 몫만 해제, 다른 출처 유지
            w.Kill(golem);
            Assert.AreEqual(0, MonsterEffects.DamageReductionFor(w.Ctx, quick), "원천 제거 → 오라만 해제");
            Assert.AreEqual(ElementKind.Earth, quick.ElementEnhancement);
            Assert.AreEqual(defBonus, quick.Defense.AdditiveModifier);
            Assert.AreEqual(control.Statuses.Stacks(StatusType.Weak), quick.Statuses.Stacks(StatusType.Weak));

            // 사망 → HOL 부활: 새 개체, 진화·강화·상태·Shield 초기화, 카드의 원래 형태
            var card = quick.SourceCard;
            w.Kill(quick);
            Assert.AreEqual(PlayResult.Ok, w.Play(new CardPlay { Card = w.InHand(HolPrayer), ReviveTargets = new[] { card } }));
            var revived = w.AllyFrom(card);
            Assert.IsNotNull(revived);
            Assert.AreNotEqual(id, revived.EntityId);
            Assert.AreEqual(Quick, revived.DataId, "진화는 개체 단위. 부활은 카드 형태(원본)로");
            Assert.IsNull(revived.ElementEnhancement);
            Assert.AreEqual(0, revived.Defense.AdditiveModifier);
            Assert.AreEqual(0, revived.Statuses.Stacks(StatusType.Weak));
            Assert.AreEqual(0, revived.Shield);
            Assert.AreEqual(PlayResult.Ok, w.Play(new CardPlay { Card = w.InHand(Imbue), Target = revived, Element = ElementKind.Fire }), "새 개체는 다시 1회 강화");
            AssertSettledInvariants(w, "revived");
        }

        // ======================================================================
        // GROUP-05: 런 흐름 — 노드 버프·층 디버프·CID1 + 클래스 효과 + 정상 정산 1회 + 런 덱 원본
        // ======================================================================

        private static BattleRandom FindRngForDuration(int desired)
        {
            for (int seed = 1; seed < 10000; seed++)
            {
                var probe = new BattleRandom(seed);
                int roll = probe.Next(0, NodeBuffDurationTable.TotalWeight);
                int duration = roll < NodeBuffDurationTable.Weight1Node ? 1
                    : roll < NodeBuffDurationTable.Weight1Node + NodeBuffDurationTable.Weight2Nodes ? 2 : 3;
                if (duration == desired) return new BattleRandom(seed);
            }
            throw new InvalidOperationException("no seed for duration " + desired);
        }

        /// <summary>CID1 개념 구조의 테스트용 전투 원인 ID (제품 발급기는 IMP-041A 책임).</summary>
        private static string BattleCause(BattleContext ctx, int execution) => $"Battle:{ctx.Ids.SessionId}:{execution}";

        [Test]
        public void G05_RunFlow_NodeBuffFloorDebuffCid1_ClassEffects_SettleOnce_RunDeckOriginalPreserved()
        {
            var data = NewRunData();
            var run = NewRun("IMP027-G05", 27050L, Seed, Imbue, MatA, MatB, FuseCard);
            Assert.IsTrue(RunPersistentEffects.TryAcquireNodeBuff(run, NodeBuffIds.AllyAtk, FindRngForDuration(3), out var buff, out _));
            RunFlow.CompleteNode(run); // 획득 노드 완료: 차감 없음
            Assert.AreEqual(3, buff.RemainingNodes);
            run.StageIndex = 4; // F1-N5 정예
            Assert.AreEqual(NodeKind.Elite, RunMap.KindOf(run));
            var before = RunDeck(run);

            var battle = RunBattle.Start(run, data);
            battle.StartPlayerTurn();
            DrawAll(battle);
            battle.Player.CurrentCrystal = 20;
            var seedCard = HandCard(battle, Seed);
            Assert.AreEqual(PlayResult.Ok, battle.PlayCard(seedCard, null, SlotPosition.Back));
            var spirit = (RuntimeMonster)battle.Field.At(TeamType.Player, SlotPosition.Back);
            Assert.AreEqual(PlayResult.Ok, battle.PlayCard(new CardPlay { Card = HandCard(battle, Imbue), Target = spirit, Element = ElementKind.Fire }));
            Assert.AreEqual(Fire, seedCard.CardId);
            FieldFusion(battle);
            Assert.AreEqual(0, battle.FusionHistory.Count, "ELE 융합은 레거시 런 FusionHistory를 쓰지 않는다 (IMP-025A, IP-01 §65)");

            // 정예 층 디버프: CID1 전투 원인 (출처·세션·실행 구분). 같은 실행 재처리는 같은 ID → 무시
            string cause = BattleCause(battle, 1);
            Assert.AreEqual(FloorDebuffAcquireResult.Ok, battle.TryInflictFloorDebuff(SchemaInvariants.CrusadePressureId, cause));
            Assert.AreEqual(FloorDebuffAcquireResult.AlreadyPresent, battle.TryInflictFloorDebuff(SchemaInvariants.CrusadePressureId, cause));
            Assert.AreEqual(0, run.FloorDebuffs.Count, "정산 전 런 미반영");
            CollectionAssert.AreEqual(before, RunDeck(run), "전투 중 런 원본 불변");
            Assert.AreEqual(3, buff.RemainingNodes, "전투 진행은 노드 버프를 차감하지 않는다");

            WinBattle(battle);
            RunBattle.Finish(run, battle);
            RunBattle.Finish(run, battle); // 정산 재호출은 무시
            Assert.AreEqual(1, run.FloorDebuffs.Count, "정상 정산 1회 반영");
            Assert.AreEqual(0, RunPersistentEffects.SettleBattleFloorDebuffs(run, battle), "같은 세션 재정산 0");
            CollectionAssert.AreEqual(before, RunDeck(run), "승리 정산 뒤에도 원소 변환 형태·전투 융합 결과·재료 소멸은 런 덱에 반영되지 않는다");
            Assert.AreEqual(0, run.MetaProgress.TotalFusion, "전투 한정 융합은 메타 융합 누적 없음");
            Assert.AreEqual(3, buff.RemainingNodes, "전투 정산은 노드 버프를 차감하지 않는다");

            RunFlow.CompleteNode(run);
            Assert.AreEqual(2, buff.RemainingNodes, "노드 완료 시 기존 버프만 1 차감");

            // 다음 전투: 런 카드의 새 전투 사본, 원래 형태·비용 (테스트 전용 노드 위치 지정: 전투 노드)
            run.StageIndex = 4;
            var next = RunBattle.Start(run, data);
            var copy = next.Player.Deck.DrawPile.Concat(next.Player.Deck.Hand).Single(c => c.InstanceId == seedCard.InstanceId);
            Assert.AreNotSame(seedCard, copy);
            Assert.AreEqual((Seed, 1, false), (copy.CardId, copy.Cost, copy.HasBattleForm));
            Assert.AreNotEqual(battle.Ids.SessionId, next.Ids.SessionId, "새 전투 세션 → 다른 CID1 전투 원인 공간");
            next.EndBattleCleanup();
        }

        // ======================================================================
        // GROUP-06: 결정성 (T7-36·T8-40·T9-18·T10-25)
        // ======================================================================

        private sealed class Fingerprint
        {
            public BattleEventRecord[] Events;
            public string[] Zones;
            public string[] Allies;
            public long Rng;
            public string Evolved;
        }

        private static Fingerprint Capture(World w, ScenarioTrace t) => new Fingerprint
        {
            Events = w.AllEvents.ToArray(),
            Zones = w.Cards.Select(c => $"{c.InstanceId}:{c.CardId}:{c.Zone}:{c.BattleCardId}").ToArray(),
            Allies = w.Ctx.Allies.Select(a => $"{a.EntityId}:{a.DataId}:{a.IsDead}:{a.CurrentHP}:{a.SourceCard?.InstanceId}").ToArray(),
            Rng = w.Ctx.Random.ConsumedCount,
            Evolved = t.Evolved
        };

        [Test]
        public void G06_SameSeedSameInputs_FourClassScenario_EventsIdsZonesRngAndEvolutionBranchIdentical()
        {
            var w1 = NewWorld(2706, "ELE");
            var f1 = Capture(w1, RunFourClassScenario(w1));
            var w2 = NewWorld(2706, "ELE");
            var f2 = Capture(w2, RunFourClassScenario(w2));

            Assert.Greater(f1.Rng, 0, "진화 분기·재순환이 실제 Core 난수를 쓴다 (고정 반환으로 대체하지 않음)");
            CollectionAssert.AreEqual(f1.Events, f2.Events, "사건·순번·원인·근원·개체 ID·카드 ID 동일 (T9-18·T8-40)");
            CollectionAssert.AreEqual(f1.Zones, f2.Zones, "카드 영역·ID 동일 (T7-36)");
            CollectionAssert.AreEqual(f1.Allies, f2.Allies, "전장 개체 ID·형태 동일");
            Assert.AreEqual(f1.Rng, f2.Rng, "난수 소비 동일");
            Assert.AreEqual(f1.Evolved, f2.Evolved, "진화 분기 동일");
        }

        /// <summary>
        /// IMP-027 결함 회귀: 실행 사건(ActionExecuted)의 DetailCode가 프로세스 전역 개체 이름 순번을 담아,
        /// 같은 프로세스에서 같은 시드·입력의 두 번째 전투(재시도·다음 전투)가 다른 사건을 기록했다 (RD-03 §4 결정성).
        /// 개체 이름 순번은 전투 세션 안에서만 증가해야 한다.
        /// </summary>
        [Test]
        public void G06_SecondBattleInSameProcess_SameSeedSameInputs_ActionDetailCodesIdentical()
        {
            string[] Details()
            {
                var w = NewWorld(2707, "NEC");
                var fodder = w.Ally(Plain, SlotPosition.Front);
                var spirit = w.Ally(Seed, SlotPosition.Middle);
                Assert.AreEqual(PlayResult.Ok, w.Play(new CardPlay { Card = w.InHand(SacMon), Sacrifices = new[] { fodder } }));
                Assert.AreEqual(PlayResult.Ok, w.Play(new CardPlay { Card = w.InHand(Imbue), Target = spirit, Element = ElementKind.Fire }));
                return w.AllEvents.Where(e => e.Kind == BattleEventKind.ActionExecuted).Select(e => e.DetailCode).ToArray();
            }

            var first = Details();
            var second = Details();
            Assert.IsTrue(first.Any(d => d.StartsWith("Sacrifice ")) && first.Any(d => d.StartsWith("ImbueElement ")));
            CollectionAssert.AreEqual(first, second, "같은 시드·입력이면 같은 프로세스의 두 번째 전투도 같은 사건");
        }

        [Test]
        public void G06_T10_25_SameRunSeedAndInputs_NodeBuffAndFloorDebuffInstanceIdsAndEventOrderIdentical()
        {
            string[] Play(out string[] deck)
            {
                var data = NewRunData();
                var run = NewRun("IMP027-T1025", 27060L, Seed, Imbue);
                Assert.IsTrue(RunPersistentEffects.TryAcquireNodeBuff(run, NodeBuffIds.PlayerShield, new BattleRandom(271), out _, out _));
                RunFlow.CompleteNode(run);
                Assert.IsTrue(RunPersistentEffects.TryAcquireFloorDebuffFromEvent(run, SchemaInvariants.CrusadePressureId, "Event:" + run.CurrentNodeId + ":1", out _, out _));
                run.StageIndex = 4;
                var battle = RunBattle.Start(run, data);
                battle.StartPlayerTurn();
                WinBattle(battle);
                RunBattle.Finish(run, battle);
                RunFlow.CompleteNode(run);
                run.StageIndex = 7; // F1-N8 휴식
                var target = RunPersistentEffects.PurifiableFloorDebuffs(run).Single();
                Assert.IsTrue(RunPersistentEffects.TryPurifyFloorDebuff(run, target.InstanceSequence, out _));
                RunFlow.CompleteNode(run);
                deck = RunDeck(run).Select(c => c.ToString()).ToArray();
                return run.EffectEvents.Select(e => $"{e.Sequence}:{e.Kind}:{e.DefinitionId}:{e.InstanceKey}:{e.Floor}:{e.NodeId}:{e.CauseId}:{e.BeforeValue}>{e.AfterValue}").Concat(run.NodeBuffs.Select(b => $"{b.InstanceId}:{b.RemainingNodes}")).ToArray();
            }

            var first = Play(out var deck1);
            var second = Play(out var deck2);
            Assert.IsNotEmpty(first);
            CollectionAssert.AreEqual(first, second, "인스턴스 ID·정화·노드 차감 사건 순서 동일 (T10-25)");
            CollectionAssert.AreEqual(deck1, deck2);
        }

        // ======================================================================
        // GROUP-07: 비상 중단·포기·종료 (T7-39·T9-19·T10-26)
        // ======================================================================

        [Test]
        public void G07_T9_19_T10_26_T7_39a_EmergencyAfterFusionMaterialRemovalWithEchoReserved_NoSettlement_CheckpointPreserved_RetrySameOrder()
        {
            var data = NewRunData();
            data.Cards.Get(EchoSkill).Echo = true; // 이 테스트의 데이터 사본에서만
            var run = NewRun("IMP027-G07", 27070L, MatA, MatB, FuseCard, EchoSkill, Seed, Imbue);
            Assert.IsTrue(RunPersistentEffects.TryAcquireFloorDebuffFromEvent(run, SchemaInvariants.CrusadePressureId, "Event:" + run.CurrentNodeId + ":1", out var existing, out _));
            run.StageIndex = 4; // F1-N5 정예
            var deckBefore = RunDeck(run);
            var hpBefore = run.CurrentHp;
            var metaBefore = (run.MetaProgress.TotalFusion, run.MetaProgress.CardsPlayed, run.MetaProgress.TotalSacrifice);
            int effectEventsBefore = run.EffectEvents.Count;

            var battle = RunBattle.Start(run, data);
            var sink = new RecordingSink();
            battle.Events.Sink = sink;
            battle.StartPlayerTurn();
            var firstHand = battle.Player.Deck.Hand.Select(c => c.InstanceId).ToArray();
            DrawAll(battle);
            battle.Player.CurrentCrystal = 20;

            // 신규 층 디버프 후보 (다른 정의) + Echo 예약 + 원소 변환 + 융합 재료 제거
            Assert.AreEqual(FloorDebuffAcquireResult.Ok, battle.TryInflictFloorDebuff("FD.T27_SESSION", BattleCause(battle, 1), FloorDebuffEffectKind.Custom, 1));
            Assert.AreEqual(PlayResult.Ok, battle.PlayCard(new CardPlay { Card = HandCard(battle, EchoSkill) }));
            var seedCard = HandCard(battle, Seed);
            Assert.AreEqual(PlayResult.Ok, battle.PlayCard(seedCard, null, SlotPosition.Back));
            Assert.AreEqual(PlayResult.Ok, battle.PlayCard(new CardPlay
            {
                Card = HandCard(battle, Imbue), Target = battle.Field.At(TeamType.Player, SlotPosition.Back), Element = ElementKind.Earth
            }));
            var matA = HandCard(battle, MatA);
            FieldFusion(battle);
            Assert.AreEqual(CardZone.ExhaustPile, matA.Zone);
            int echoExecutedBefore = sink.Batches.SelectMany(x => x.Events).Count(e => e.Kind == BattleEventKind.EchoExecuted);

            EmergencyStop(battle);
            Assert.IsTrue(battle.IsBattleEnded);
            RunBattle.Finish(run, battle);

            Assert.AreEqual(echoExecutedBefore, sink.Batches.SelectMany(x => x.Events).Count(e => e.Kind == BattleEventKind.EchoExecuted), "Echo 강제 실행 없음");
            CollectionAssert.AreEqual(deckBefore, RunDeck(run), "융합 결과·원소 형태 미반영, 재료 유지 (T9-19)");
            Assert.AreEqual(hpBefore, run.CurrentHp, "정산 없음");
            Assert.AreEqual(metaBefore, (run.MetaProgress.TotalFusion, run.MetaProgress.CardsPlayed, run.MetaProgress.TotalSacrifice), "메타 누적 없음");
            Assert.AreEqual(RunOutcome.InProgress, run.Outcome, "비상 중단은 패배가 아니다");
            Assert.AreEqual(1, run.FloorDebuffs.Count, "이번 후보 폐기 (T10-26)");
            Assert.AreSame(existing, run.FloorDebuffs[0], "진입 체크포인트의 기존 디버프 보존");
            Assert.AreEqual(effectEventsBefore, run.EffectEvents.Count, "런 사건 변화 0");
            Assert.AreEqual(0, battle.PendingFloorDebuffCandidates.Count);

            // 재시도: 같은 노드에서 새 세션, 같은 시드면 같은 첫 손패 순서
            var retry = RunBattle.Start(run, data);
            retry.StartPlayerTurn();
            Assert.AreNotEqual(battle.Ids.SessionId, retry.Ids.SessionId, "새 세션");
            CollectionAssert.AreEqual(firstHand, retry.Player.Deck.Hand.Select(c => c.InstanceId).ToArray(), "같은 체크포인트·시드 → 같은 드로우 순서");
            Assert.IsTrue(retry.Player.Deck.Hand.Concat(retry.Player.Deck.DrawPile).All(c => !c.HasBattleForm), "이전 세션 형태 없음");
            Assert.AreEqual(FloorDebuffAcquireResult.Ok, retry.TryInflictFloorDebuff("FD.T27_SESSION", BattleCause(retry, 1), FloorDebuffEffectKind.Custom, 1),
                "정상 정산되지 않은 원인은 처리 완료가 아니다 — 재시도 정상 획득 (CID1)");
            retry.EndBattleCleanup();
        }

        [Test]
        public void G07_T7_39b_ForfeitDuringAwaitChoice_AfterClassEffects_RunDeckUnchanged_BattleCleaned()
        {
            var data = NewRunData();
            var run = NewRun("IMP027-G07B", 27071L, Seed, Imbue);
            var deckBefore = RunDeck(run);
            var battle = RunBattle.Start(run, data);
            battle.StartPlayerTurn();
            DrawAll(battle);
            battle.Player.CurrentCrystal = 20;
            var seedCard = HandCard(battle, Seed);
            Assert.AreEqual(PlayResult.Ok, battle.PlayCard(seedCard, null, SlotPosition.Front));
            Assert.AreEqual(PlayResult.Ok, battle.PlayCard(new CardPlay
            {
                Card = HandCard(battle, Imbue), Target = battle.Field.At(TeamType.Player, SlotPosition.Front), Element = ElementKind.Fire
            }));
            Assert.AreEqual(Fire, seedCard.CardId);

            var choice = battle.ExecuteJudgment(new JudgmentInputRecord("OpenChoice"), c =>
                Assert.IsTrue(c.RequestChoice<int>(v => v == 1, (next, v) => { })), JudgmentInputKind.Player);
            Assert.AreEqual(JudgmentResultCode.AwaitChoice, choice.ResultCode);

            Assert.AreEqual(BattleAbandonStatus.Accepted, RunBattle.Forfeit(run, battle));
            RunBattle.Finish(run, battle);
            Assert.AreEqual(RunOutcome.Forfeit, run.Outcome);
            CollectionAssert.AreEqual(deckBefore, RunDeck(run), "포기 뒤 런 덱 불변");
            Assert.AreEqual(0, battle.Queue.PendingCount, "대기 액션 정리");
            Assert.AreEqual(0, battle.Triggers.ActiveSubscriptionCount, "구독 정리");
            Assert.AreEqual(0, run.FloorDebuffs.Count);
        }

        private sealed class RecordingSink : IBattleEventSink
        {
            public readonly List<JudgmentEventBatch> Batches = new List<JudgmentEventBatch>();
            public void OnJudgmentSettled(JudgmentEventBatch batch) => Batches.Add(batch);
        }
    }
}
