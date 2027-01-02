using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-109 시작 유물 4종·TOP 1회 제한의 경계 (시험 계획 §3, `RD-17` §3.5, `RD-07` §11.3). 실제 카드 사용과 전투 진행으로만 확인한다.
    /// 기대값은 공식 수치에서 손으로 계산했다. "이전과 같다"는 값은 기준 커밋 bdd9c084의 코드를 같은 시드로 돌려 얻었다.
    /// </summary>
    [Category("IMP_109")]
    public sealed class Imp109ContractBoundaryTests
    {
        const string C = "RD15_C_";

        readonly List<string> _dirs = new List<string>();

        [TearDown]
        public void CleanDirectories()
        {
            foreach (var dir in _dirs) if (Directory.Exists(dir)) Directory.Delete(dir, true);
            _dirs.Clear();
        }

        // ---------- 도우미 ----------

        static OfficialProductCatalog Catalog => OfficialBattleFixture.Catalog;

        static RunStartProfile Profile()
        {
            var meta = MetaSaveDTO.New();
            foreach (var id in new[] { "NEC", "ELE", "BEA", "HOL" }) if (!meta.UnlockedClasses.Contains(id)) meta.UnlockedClasses.Add(id);
            return RunStartProfile.FromMeta(meta);
        }

        static BattleScreenSession Open(string cls, string encounter = "ENC.F1.N3") => OfficialBattleFixture.Open(encounter, cls);

        static RuntimeCard Give(BattleScreenSession s, string id) => OfficialBattleFixture.Give(s, C + id);

        static PlayResult Play(BattleScreenSession s, RuntimeCard card, RuntimeUnit target = null, SlotPosition? slot = null, RuntimeMonster second = null, RuntimeCard revive = null) =>
            CardPlayer.Play(s.Context, new CardPlay { Card = card, Target = target, Position = slot, SelectedAttackerOrAlly = second, ReviveTargets = revive == null ? null : new[] { revive } });

        /// <summary>몬스터 카드를 정한 칸에 소환한다. 등장 효과가 적을 고르는 카드는 첫 적을 고른다.</summary>
        static RuntimeMonster Ally(BattleScreenSession s, string id, SlotPosition slot)
        {
            var card = Give(s, id);
            bool picksEnemy = OfficialMonsterTraitRuntime.PreselectionOf(s.Context.Cards.Get(card.CardId)) == OfficialTraitPreselection.Enemy;
            Assert.AreEqual(PlayResult.Ok, Play(s, card, picksEnemy ? s.Context.Enemies[0] : null, slot), id);
            return s.Context.Allies.Single(a => a.SourceCard == card);
        }

        static void Judge(BattleContext ctx, Action<BattleContext> body) => ctx.ExecuteJudgment(new JudgmentInputRecord("Test"), c =>
        {
            body(c);
            c.Queue.Process();
        }, JudgmentInputKind.System);

        static void Hit(BattleContext ctx, RuntimeUnit source, RuntimeUnit target, int damage) => Judge(ctx, c => c.Queue.EnqueueMain(
            new DamageAction { Source = source, Target = target, BaseDamage = damage, IsDirectAttack = true, IsAttack = source is RuntimeMonster, IgnoreDefense = true }));

        static void Kill(BattleContext ctx, RuntimeUnit unit) => Hit(ctx, ctx.Enemies.First(e => !e.IsDead), unit, 999);

        static void Win(BattleScreenSession s)
        {
            foreach (var enemy in s.Context.Enemies.ToArray()) if (!enemy.IsDead) Hit(s.Context, s.Context.Player, enemy, 999);
            Assert.AreEqual(BattleOutcome.Victory, s.Context.Outcome);
        }

        /// <summary>융합 카드 하나를 화면 입력과 같은 순서로 쓴다: 레시피 → 재료 → 등장 효과의 적.</summary>
        static RuntimeCard Fuse(BattleScreenSession s, string cardId, string recipe, params string[] materials)
        {
            var card = Give(s, cardId);
            var flow = s.BeginCard(card.InstanceId);
            Assert.NotNull(flow, cardId);
            Assert.IsTrue(flow.Pick(recipe), recipe);
            foreach (var key in materials) Assert.IsTrue(flow.Pick(key), key);
            if (flow.Step == CardInputStep.Enemy) Assert.IsTrue(flow.Pick(s.Context.Enemies[0].UnitId));
            Assert.IsTrue(s.TryPlay(flow), recipe);
            return card;
        }

        static void SummonResult(BattleScreenSession s, RuntimeCard card)
        {
            var flow = s.BeginCard(card.InstanceId);
            Assert.NotNull(flow);
            while (!flow.Ready) Assert.IsTrue(flow.Pick(flow.Options().First(o => o.Valid).Key));
            Assert.IsTrue(s.TryPlay(flow));
        }

        static void EmptyPiles(RuntimeDeck deck)
        {
            foreach (var pile in new[] { deck.DrawPile, deck.DiscardPile })
                foreach (var card in pile.ToArray())
                {
                    Assert.IsTrue(deck.AddToHand(card));
                    deck.ExhaustFromHand(card);
                }
            Assert.AreEqual((0, 0), (deck.DrawPile.Count, deck.DiscardPile.Count));
        }

        static int Discounts(RuntimeDeck deck) => deck.Hand.Concat(deck.DrawPile).Concat(deck.DiscardPile).Concat(deck.ExhaustPile).Sum(c => c.CombatCostDiscount);

        /// <summary>BEA 전투 하나와 최대 HP 22인 적. 1/3은 7이다.</summary>
        static (BattleScreenSession Session, RuntimeEnemy Enemy, RuntimeMonster Ally) Hunt(int hp)
        {
            var s = Open("BEA", "ENC.F3.E1");
            var ally = Ally(s, "BEA_SM01", SlotPosition.Front);
            ally.MaxHP.BaseValue = 100;
            ally.CurrentHP = 100;
            var enemy = s.Context.Enemies.Single(e => e.DataId == "RD16-L3");
            Assert.AreEqual(22, enemy.MaxHP.FinalValue);
            enemy.CurrentHP = hp;
            return (s, enemy, ally);
        }

        // ---------- 지급 (TP-03·TP-04) ----------

        [Test]
        public void TP03_FixedStarter_LeavesTheRunRandomAsBefore([Values("NEC", "ELE", "BEA", "HOL")] string cls)
        {
            var streams = Catalog.TryStartOfficialRun("RNG", 390, cls, Profile()).Run.EnsureRngStreams();
            var states = streams.CaptureActiveStates();
            CollectionAssert.AreEqual(new[] { "Map(F1:S0:#1)", "Map(F2:S0:#1)", "Map(F3:S0:#1)", "Map(F4:S0:#1)", "Map(F5:S0:#1)" }, states.Select(p => p.Key.ToString()).ToArray());
            Assert.AreEqual(5, streams.TotalConsumedCount);
            Assert.AreEqual((4202906389u, 1925511925u, 3506332778u, 1355271143u), (states[0].Value.S0, states[0].Value.S1, states[0].Value.S2, states[0].Value.S3));
            Assert.AreEqual((538281274u, 2386141660u, 3235688565u, 334459469u), (states[4].Value.S0, states[4].Value.S1, states[4].Value.S2, states[4].Value.S3));
        }

        [Test]
        public void TP04_NoEventChoice_TakesARelic()
        {
            var events = Catalog.Raw.Schema.RowsOf(SchemaTableNames.EventDef).ToArray();
            Assert.AreEqual(8, events.Length);
            var costs = new HashSet<string>();
            foreach (var row in events)
            {
                Assert.IsTrue(row.TryGetRaw("choices", out var choices));
                foreach (IReadOnlyDictionary<string, object> choice in (IReadOnlyList<object>)choices)
                    if (choice.TryGetValue("costs", out var list) && list != null)
                        foreach (IReadOnlyDictionary<string, object> cost in (IReadOnlyList<object>)list) costs.Add((string)cost["op"]);
            }
            CollectionAssert.AreEquivalent(new[] { "CurrentHpLoss", "GoldPay", "MaxHpDelta", "RemoveRunCard" }, costs);
        }

        [Test]
        public void TP04_TP13_BattleEntryRestart_KeepsOneStarter_AndResetsTheBattleLimits()
        {
            string dir = Path.Combine(Path.GetTempPath(), "dl-imp109-" + Guid.NewGuid().ToString("N"));
            _dirs.Add(dir);
            var store = new OfficialRunCheckpointStore(dir);
            Assert.AreEqual(OfficialCheckpointStatus.Ok, OfficialRunCheckpointSession.TryStartNew(store, Catalog, "RUN-109-RESTART", 47001L, "HOL", Profile(), out var run));
            run.Run.AddCard(C + "HOL_TP03");

            for (int entry = 0; entry < 3; entry++)
            {
                Assert.AreEqual(OfficialCheckpointStatus.Ok, run.TryEnterBattle(out var battle), "입장 " + entry);
                var record = run.Run.OwnedRelicRecords.Single();
                Assert.AreEqual((RelicIds.StarterScripture, RelicAcquireChannel.RunStart), (record.RelicId, record.Source));
                CollectionAssert.AreEqual(new[] { RelicIds.StarterScripture }, run.Run.Relics);

                battle.StartPlayerTurn();
                battle.Player.CurrentCrystal = 9;
                var deck = battle.Player.Deck;
                var top = deck.DrawPile.Concat(deck.Hand).Single(c => c.CardId == C + "HOL_TP03");
                Assert.AreEqual((false, false), (top.TopDirectUsedInBattle, battle.OfficialRelics.IsUsed(RelicIds.StarterScripture)), "입장 " + entry);
                if (top.Zone != CardZone.Hand) Assert.IsTrue(deck.AddToHand(top));
                Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(battle, new CardPlay { Card = top, Position = SlotPosition.Front }));
                var knight = battle.Allies.Single();
                knight.CurrentHP = 10;
                var light = battle.Cards.Get(C + "HOL_SS01").CreateCard(deck.NextInstanceId());
                Assert.IsTrue(deck.AddToHand(light));
                Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(battle, new CardPlay { Card = light, Target = knight }));
                Assert.AreEqual((true, true), (top.TopDirectUsedInBattle, battle.OfficialRelics.IsUsed(RelicIds.StarterScripture)));

                if (entry == 0) Assert.AreEqual(OfficialCheckpointStatus.Ok, run.TryReturnToCheckpoint());
                else Assert.AreEqual(OfficialCheckpointStatus.Ok, OfficialRunCheckpointSession.TryResume(new OfficialRunCheckpointStore(dir), Catalog, out run, out _, out _), "저장에서 이어하기");
            }
        }

        // ---------- 망자의 왕관 (TP-20) ----------

        [Test]
        public void TP20_FusionMaterials_DoNotReserveTheCrown()
        {
            var s = Open("ELE");
            s.Context.Relics.Add(RelicIds.StarterCrown);
            var a = Ally(s, "ELE_NM10", SlotPosition.Front);
            var b = Ally(s, "ELE_NM09", SlotPosition.Middle);
            Fuse(s, "ELE_GK01", "FUS.ELE.01", a.UnitId, b.UnitId);
            var result = s.Context.Allies.Single();
            Assert.AreEqual(C + "ELE_FS01", result.DataId);
            foreach (var card in new[] { a.SourceCard, b.SourceCard })
                Assert.AreEqual((CardZone.ExhaustPile, true), (card.Zone, card.DeathMark == null), "재료 카드는 소멸하고 부활 표식이 없다");
            var next = Give(s, "ELE_NM05");
            Assert.AreEqual(2, CardPlayer.ResolveCost(s.Context, next), "재료 소멸은 사망도 희생도 아니다");
            Kill(s.Context, result);
            Assert.AreEqual(1, CardPlayer.ResolveCost(s.Context, next), "같은 전투의 피해 사망은 예약한다");
        }

        [Test]
        public void TP20_TwoAlliesDyingTogether_DiscountOneSummon()
        {
            var s = Open("NEC");
            var a = Ally(s, "NEC_SM01", SlotPosition.Front);
            var b = Ally(s, "NEC_SM01", SlotPosition.Middle);
            Judge(s.Context, c => c.Queue.EnqueueMain(DamageGroupAction.CreateArea(c.Enemies[0], TeamType.Player, 99, isEnemyAttack: true)));
            Assert.AreEqual((true, true), (a.IsDead, b.IsDead));
            var first = Give(s, "NEC_NM03");
            var second = Give(s, "NEC_NM03");
            Assert.AreEqual(PlayResult.Ok, Play(s, first, slot: SlotPosition.Front));
            Assert.AreEqual(8, s.Context.Player.CurrentCrystal, "비용 2를 1에 소환");
            Assert.AreEqual(PlayResult.Ok, Play(s, second, slot: SlotPosition.Middle));
            Assert.AreEqual(6, s.Context.Player.CurrentCrystal, "둘째는 원래 비용 2");
        }

        [Test]
        public void TP20_FullField_FreeMonster_AndCancelledChoice_KeepTheReservation()
        {
            var s = Open("NEC");
            var ctx = s.Context;
            foreach (var slot in new[] { SlotPosition.Front, SlotPosition.Middle, SlotPosition.Back }) Ally(s, "NEC_SM01", slot);
            var victim = Ally(s, "NEC_SM01", SlotPosition.Extra1);
            var golem = Give(s, "NEC_NM03");
            Kill(ctx, victim);
            Assert.AreEqual(1, CardPlayer.ResolveCost(ctx, golem));

            // 비용 0 몬스터는 할인을 쓰지 않는다. 공식 카드에는 없어 시험용으로 만든다.
            ctx.Cards.Add(new CardDefinition { Id = "SYN_FREE", Class = "NEC", Type = CardType.Monster, Cost = 0, Hp = 3, Atk = 1 });
            var free = ctx.Cards.Get("SYN_FREE").CreateCard(ctx.Player.Deck.NextInstanceId());
            Assert.IsTrue(ctx.Player.Deck.AddToHand(free));
            Assert.AreEqual(PlayResult.Ok, Play(s, free, slot: SlotPosition.Extra1));
            Assert.AreEqual((9, 1), (ctx.Player.CurrentCrystal, CardPlayer.ResolveCost(ctx, golem)), "비용 0 소환 뒤에도 예약이 남는다");

            Assert.AreNotEqual(PlayResult.Ok, Play(s, golem, slot: SlotPosition.Extra1));
            Assert.AreEqual((9, 1), (ctx.Player.CurrentCrystal, CardPlayer.ResolveCost(ctx, golem)), "칸이 가득 차 거부되면 예약이 남는다");

            Kill(ctx, ctx.Allies.Single(a => a.SourceCard == free));
            var priest = Give(s, "NEC_NM12");
            var flow = s.BeginCard(priest.InstanceId);
            Assert.NotNull(flow);
            Assert.IsTrue(flow.Pick(flow.Options().First(o => o.Valid).Key), "희생할 아군을 고른다");
            while (flow.Undo()) { }
            Assert.AreEqual((9, 1), (ctx.Player.CurrentCrystal, CardPlayer.ResolveCost(ctx, golem)), "선택을 취소해도 예약이 남는다");
            Assert.AreEqual(PlayResult.Ok, Play(s, golem, slot: SlotPosition.Extra1));
            Assert.AreEqual((8, 2), (ctx.Player.CurrentCrystal, CardPlayer.ResolveCost(ctx, priest)), "성공한 소환 하나만 할인한다");
        }

        // ---------- 원소의 핵 (TP-21) ----------

        [Test]
        public void TP21_FieldFusion_ReservesOneCrystalForTheNextTurn()
        {
            var s = Open("ELE");
            var a = Ally(s, "ELE_NM10", SlotPosition.Front);
            var b = Ally(s, "ELE_NM09", SlotPosition.Middle);
            Fuse(s, "ELE_GK01", "FUS.ELE.01", a.UnitId, b.UnitId);
            Assert.AreEqual((8, 1), (s.Context.Player.CurrentCrystal, s.Context.Player.NextTurnCrystal), "융합 카드 비용 1만 낸다");
        }

        [Test]
        public void TP21_HandFusion_ReservesOne_AndSummoningTheResultLaterDoesNot()
        {
            var s = Open("ELE");
            var ctx = s.Context;
            foreach (var slot in new[] { SlotPosition.Front, SlotPosition.Middle, SlotPosition.Back, SlotPosition.Extra1 }) Ally(s, "ELE_SM01", slot);
            var a = Give(s, "ELE_NM10");
            var b = Give(s, "ELE_NM09");
            Fuse(s, "ELE_GK01", "FUS.ELE.01", a.InstanceId.ToString(), b.InstanceId.ToString());
            Assert.AreEqual((1, true), (ctx.Player.NextTurnCrystal, ctx.OfficialRelics.IsUsed(RelicIds.StarterCore)));

            // 한도가 남아 있었더라도 결과 카드의 소환은 융합이 아니다.
            ctx.Player.NextTurnCrystal = 0;
            ctx.OfficialRelics.S02Used = false;
            Kill(ctx, ctx.Allies.Last());
            SummonResult(s, ctx.Player.Deck.Hand.Single(c => c.CardId == C + "ELE_FS01"));
            Assert.IsTrue(ctx.Allies.Any(x => x.DataId == C + "ELE_FS01"));
            Assert.AreEqual((0, false), (ctx.Player.NextTurnCrystal, ctx.OfficialRelics.IsUsed(RelicIds.StarterCore)));
        }

        [Test]
        public void TP21_TransformThenFusion_ReservesOnlyOne()
        {
            var s = Open("ELE");
            var ctx = s.Context;
            var spirit = Ally(s, "ELE_SM01", SlotPosition.Front);
            var partner = Ally(s, "ELE_NM04", SlotPosition.Middle);
            Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(ctx, new CardPlay { Card = Give(s, "ELE_SS01"), Target = spirit, Element = ElementKind.Fire }));
            Assert.AreEqual((C + "ELE_NM05", 1), (spirit.DataId, ctx.Player.NextTurnCrystal));
            Fuse(s, "ELE_GK04", "FUS.ELE.02", spirit.UnitId, partner.UnitId);
            Assert.AreEqual(C + "ELE_FS02", ctx.Allies.Single().DataId);
            Assert.AreEqual(1, ctx.Player.NextTurnCrystal);
        }

        [Test]
        public void TP21_CancelledOrFailedFusion_KeepsTheLimit()
        {
            var s = Open("ELE");
            var ctx = s.Context;
            var a = Ally(s, "ELE_NM10", SlotPosition.Front);
            var b = Ally(s, "ELE_NM09", SlotPosition.Middle);
            var flow = s.BeginCard(Give(s, "ELE_GK01").InstanceId);
            Assert.IsTrue(flow.Pick("FUS.ELE.01") && flow.Pick(a.UnitId));
            while (flow.Undo()) { }
            Assert.AreEqual((0, false), (ctx.Player.NextTurnCrystal, ctx.OfficialRelics.IsUsed(RelicIds.StarterCore)), "선택 취소");

            // 사용은 통과했지만 실행 직전에 재료 하나가 이미 죽었다.
            var sink = new RecordingBattleEventSink();
            ctx.EventSink = sink;
            var card = Give(s, "ELE_GK01");
            var played = PlayResult.InvalidPhase;
            ctx.ExecuteJudgment(new JudgmentInputRecord("KillThenFuse", b.EntityId), c =>
            {
                c.Queue.EnqueueMain(new DamageAction { Source = c.Enemies[0], Target = b, BaseDamage = 999, IgnoreDefense = true, IgnoreShield = true });
                played = CardPlayer.Play(c, new CardPlay
                {
                    Card = card, Target = c.Enemies[0],
                    Fusion = new FusionRequest { Mode = FusionMode.Field, RecipeId = "FUS.ELE.01", FieldMaterials = new[] { a, b } }
                });
            }, JudgmentInputKind.Player);
            Assert.AreEqual(PlayResult.Ok, played);
            Assert.AreEqual(1, sink.SnapshotBatches().SelectMany(x => x.Events).Count(e => e.Kind == BattleEventKind.FusionSkipped));
            Assert.AreEqual((0, false), (ctx.Player.NextTurnCrystal, ctx.OfficialRelics.IsUsed(RelicIds.StarterCore)), "실행 실패");

            var spirit = Ally(s, "ELE_SM01", SlotPosition.Back);
            Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(ctx, new CardPlay { Card = Give(s, "ELE_SS01"), Target = spirit, Element = ElementKind.Water }));
            Assert.AreEqual(1, ctx.Player.NextTurnCrystal, "남은 한도로 다음 변환이 발동한다");
        }

        // ---------- 사냥꾼의 증표 (TP-22). 함정 여섯 종은 Imp093TrapRuntimeTests가 실제로 발동시킨다. ----------

        [Test]
        public void TP22_PoisonBurnAndSkillCard_DoNotTrigger_ThenADirectHitDoes()
        {
            var (s, enemy, ally) = Hunt(8);
            var ctx = s.Context;
            Judge(ctx, c =>
            {
                enemy.Statuses.Apply(StatusType.Poison, 1, c);
                enemy.Statuses.Apply(StatusType.Burn, 1, c);
            });
            ally.AttacksConsumedThisTurn += ally.RemainingAttacks;
            ctx.EndPlayerTurn();
            Assert.LessOrEqual(enemy.CurrentHP, 7, "지속 피해로 1/3 이하가 됐다");
            Assert.Greater(enemy.CurrentHP, 0);
            Assert.AreEqual((false, 0), (ctx.OfficialRelics.IsUsed(RelicIds.StarterToken), Discounts(ctx.Player.Deck)), "독과 화상");

            ctx.StartPlayerTurn();
            enemy.Statuses.Remove(StatusType.Poison);
            enemy.Statuses.Remove(StatusType.Burn);
            enemy.CurrentHP = 8;
            Assert.AreEqual(PlayResult.Ok, Play(s, Give(s, "BEA_SK01"), enemy));
            Assert.Less(enemy.CurrentHP, 8);
            Assert.AreEqual((false, 0), (ctx.OfficialRelics.IsUsed(RelicIds.StarterToken), Discounts(ctx.Player.Deck)), "스킬 카드 피해");

            Hit(ctx, ally, enemy, 1);
            Assert.AreEqual((true, 1), (ctx.OfficialRelics.IsUsed(RelicIds.StarterToken), Discounts(ctx.Player.Deck)), "직접 공격");
        }

        [Test]
        public void TP22_EnemyAlreadyBelowOneThird_TriggersOnOneDamage()
        {
            var (s, enemy, ally) = Hunt(5);
            int hand = s.Context.Player.Deck.Hand.Count;
            Hit(s.Context, ally, enemy, 1);
            Assert.AreEqual((4, hand + 1, 1), (enemy.CurrentHP, s.Context.Player.Deck.Hand.Count, Discounts(s.Context.Player.Deck)));
        }

        [Test]
        public void TP22_NoCardToDraw_KeepsTheLimit()
        {
            var (s, enemy, ally) = Hunt(5);
            var ctx = s.Context;
            EmptyPiles(ctx.Player.Deck);
            Hit(ctx, ally, enemy, 1);
            Assert.IsFalse(ctx.OfficialRelics.IsUsed(RelicIds.StarterToken));
            var card = ctx.Cards.Get(C + "COM_SS01").CreateCard(ctx.Player.Deck.NextInstanceId());
            ctx.Player.Deck.PlaceOnTop(new[] { card });
            Hit(ctx, ally, enemy, 1);
            Assert.AreEqual((true, CardZone.Hand, 1), (ctx.OfficialRelics.IsUsed(RelicIds.StarterToken), card.Zone, card.CombatCostDiscount));
        }

        [TestCase("CUR_002")]
        [TestCase("CUR_004")]
        public void TP22_DrawingAFreeCard_SpendsTheLimit_AndTheCostStaysZero(string id)
        {
            var (s, enemy, ally) = Hunt(5);
            var ctx = s.Context;
            var curse = ctx.Cards.Get(id).CreateCard(ctx.Player.Deck.NextInstanceId());
            ctx.Player.Deck.PlaceOnTop(new[] { curse });
            Hit(ctx, ally, enemy, 1);
            Assert.AreEqual((true, CardZone.Hand, 0), (ctx.OfficialRelics.IsUsed(RelicIds.StarterToken), curse.Zone, CardPlayer.ResolveCost(ctx, curse)));
            int hand = ctx.Player.Deck.Hand.Count;
            Hit(ctx, ally, enemy, 1);
            Assert.AreEqual(hand, ctx.Player.Deck.Hand.Count, "전투당 1회");
        }

        [Test]
        public void TP22_UsingTheDiscountedCard_ClearsIt_AndTheEchoCopyHasNone()
        {
            var (s, enemy, ally) = Hunt(5);
            var ctx = s.Context;
            var deck = ctx.Player.Deck;
            var jab = ctx.Cards.Get(C + "COM_SS01");
            jab.Echo = true;
            try
            {
                var card = jab.CreateCard(deck.NextInstanceId());
                deck.PlaceOnTop(new[] { card });
                Hit(ctx, ally, enemy, 1);
                Assert.AreEqual((CardZone.Hand, 0), (card.Zone, CardPlayer.ResolveCost(ctx, card)), "비용 1이 0이 된다");
                var other = ctx.Enemies.Single(e => e.DataId == "RD16-N32");
                ctx.Player.CurrentCrystal = 9;
                Assert.AreEqual(PlayResult.Ok, Play(s, card, other));
                Assert.AreEqual((9, 0, 1), (ctx.Player.CurrentCrystal, card.CombatCostDiscount, CardPlayer.ResolveCost(ctx, card)), "쓰면 할인이 사라진다");

                ally.AttacksConsumedThisTurn += ally.RemainingAttacks;
                ctx.EndPlayerTurn();
                ctx.StartPlayerTurn();
                var copy = deck.Hand.Single(c => c.EchoOriginalInstanceId == card.InstanceId);
                Assert.AreEqual((0, 1), (copy.CombatCostDiscount, CardPlayer.ResolveCost(ctx, copy)));
            }
            finally
            {
                jab.Echo = false;
            }
        }

        // ---------- 구원의 성서 (TP-23) ----------

        [Test]
        public void TP23_BothHealedAlliesFull_FirstAppearedGetsTheShield()
        {
            var s = Open("HOL");
            var first = Ally(s, "HOL_NM01", SlotPosition.Back);
            var second = Ally(s, "HOL_NM02", SlotPosition.Front);
            first.CurrentHP = 5;
            second.CurrentHP = 6;
            Assert.AreEqual(PlayResult.Ok, Play(s, Give(s, "HOL_HK03"), second, second: first));
            Assert.AreEqual((6, 4), (first.CurrentHP, first.Shield), "나중에 고르고 뒤 칸에 있어도 먼저 등장했다");
            Assert.AreEqual((7, 0), (second.CurrentHP, second.Shield));
        }

        [Test]
        public void TP23_OverflowShield_IsNotRaisedByIronShard()
        {
            var s = Open("HOL");
            s.Context.Relics.Add(RelicIds.NormalIronShard);
            var ally = Ally(s, "HOL_NM01", SlotPosition.Front);
            var other = Ally(s, "HOL_NM02", SlotPosition.Middle);
            ally.CurrentHP = 5;
            other.CurrentHP = 3;
            Assert.AreEqual(PlayResult.Ok, Play(s, Give(s, "HOL_SS01"), other));
            Assert.AreEqual(7, other.CurrentHP);
            Assert.AreEqual((6, 3, false), (ally.CurrentHP, ally.Shield, s.Context.OfficialRelics.IsUsed(RelicIds.NormalIronShard)), "결손 1: HP 1과 보호막 3");
        }

        [Test]
        public void TP23_SecondHealInTheBattle_OnlyHealsItsOwnAmount()
        {
            var s = Open("HOL");
            var ally = Ally(s, "HOL_NM04", SlotPosition.Front);
            ally.CurrentHP = 1;
            Assert.AreEqual(PlayResult.Ok, Play(s, Give(s, "HOL_SS01"), ally));
            Assert.AreEqual((9, 0), (ally.CurrentHP, ally.Shield), "1 + 4 + 성서 4");
            ally.CurrentHP = 1;
            Assert.AreEqual(PlayResult.Ok, Play(s, Give(s, "HOL_SS01"), ally));
            Assert.AreEqual((5, 0), (ally.CurrentHP, ally.Shield), "1 + 4");
        }

        [Test]
        public void TP23_PlayerHeal_FullAlly_AndFailedRevive_KeepTheLimit_ThenAReviveTriggers()
        {
            var s = Open("HOL");
            var ctx = s.Context;
            bool Used() => ctx.OfficialRelics.IsUsed(RelicIds.StarterScripture);

            var hurt = Ally(s, "HOL_NM04", SlotPosition.Front);
            hurt.CurrentHP = 3;
            ctx.Player.CurrentHP = 50;
            Judge(ctx, c => c.Queue.EnqueueMain(new EffectAction(BattleActionType.Heal, "PlayerHeal", x => x.Heal(x.Player, 5, "Test"))));
            Assert.AreEqual((55, 3, false), (ctx.Player.CurrentHP, hurt.CurrentHP, Used()), "플레이어만 회복");

            var full = Ally(s, "HOL_NM01", SlotPosition.Middle);
            Assert.AreEqual(PlayResult.Ok, Play(s, Give(s, "HOL_SS01"), full));
            Assert.AreEqual((3, 3, false), (full.Shield, hurt.CurrentHP, Used()), "만피 아군에게 쓰면 회복이 아니라 보호막 3이다");

            Kill(ctx, full);
            var card = full.SourceCard;
            var holder = new object();
            var held = new List<AllyReservationToken>();
            Judge(ctx, c =>
            {
                while (c.Field.TryReserveAllySlot(c, null, AllyReservationKind.NormalSummon, holder, out var token)) held.Add(token);
                c.Queue.EnqueueMain(new ReviveAction { Card = card, ExpectedMark = card.DeathMark });
                c.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "Release", x =>
                {
                    foreach (var token in held) Assert.IsTrue(x.Field.TryReleaseAllyReservation(x, token, AllyReservationKind.NormalSummon, holder));
                }));
            });
            Assert.AreEqual((CardZone.DiscardPile, 3, false), (card.Zone, hurt.CurrentHP, Used()), "빈 칸이 없어 부활에 실패");

            Assert.AreEqual(PlayResult.Ok, Play(s, Give(s, "HOL_RK01"), revive: card));
            Assert.IsTrue(ctx.Allies.Any(a => a.SourceCard == card));
            Assert.AreEqual((7, true), (hurt.CurrentHP, Used()), "부활에 성공하면 결손이 가장 큰 아군이 4를 회복한다");
        }

        // ---------- 전투가 끝나면 모두 처음으로 (TP-13) ----------

        [Test]
        public void TP13_NextBattle_StartsWithoutReservationsDiscountsOrUsedLimits([Values("NEC", "ELE", "BEA", "HOL")] string cls)
        {
            var run = Catalog.TryStartOfficialRun("NEXT-" + cls, 3131L, cls, Profile()).Run;
            var starter = run.Relics.Single();
            BattleScreenSession Battle(string encounter, int seed) => BattleScreenSession.Open(run, RunBattle.StartOfficial(run, Catalog, encounter, seed));

            var s = Battle("ENC.F1.N3", 1);
            Assert.AreEqual(3, s.Context.Player.CurrentCrystal);
            int discounted = Trigger(s, cls);
            Win(s);

            s = Battle("ENC.F1.N3", 2);
            var ctx = s.Context;
            Assert.AreEqual((3, 0, false), (ctx.Player.CurrentCrystal, ctx.Player.NextTurnCrystal, ctx.OfficialRelics.IsUsed(starter)));
            Assert.AreEqual(0, Discounts(ctx.Player.Deck));
            if (cls == "NEC") Assert.AreEqual(2, CardPlayer.ResolveCost(ctx, Give(s, "NEC_NM03")), "남은 할인 예약도 사라진다");
            if (cls == "BEA")
            {
                var card = ctx.Player.Deck.DrawPile.Concat(ctx.Player.Deck.Hand).Single(c => c.InstanceId == discounted);
                Assert.AreEqual(ctx.Cards.Get(card.CardId).Cost, CardPlayer.ResolveCost(ctx, card), "할인된 카드도 원래 비용");
            }
            Trigger(s, cls);
        }

        /// <summary>그 클래스의 시작 유물을 실제로 발동시킨다. BEA면 할인된 카드의 번호를 돌려준다.</summary>
        static int Trigger(BattleScreenSession s, string cls)
        {
            var ctx = s.Context;
            var ally = Ally(s, cls + "_SM01", SlotPosition.Front);
            switch (cls)
            {
                case "NEC":
                    Kill(ctx, ally);
                    Assert.AreEqual(1, CardPlayer.ResolveCost(ctx, Give(s, "NEC_NM03")));
                    return 0;
                case "ELE":
                    Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(ctx, new CardPlay { Card = Give(s, "ELE_SS01"), Target = ally, Element = ElementKind.Fire }));
                    Assert.AreEqual(1, ctx.Player.NextTurnCrystal);
                    return 0;
                case "BEA":
                    ally.MaxHP.BaseValue = ally.CurrentHP = 100;
                    Hit(ctx, ally, ctx.Enemies[0], 7);
                    return ctx.Player.Deck.Hand.Single(c => c.CombatCostDiscount == 1).InstanceId;
                default:
                    ally.CurrentHP = 1;
                    Assert.AreEqual(PlayResult.Ok, Play(s, Give(s, "HOL_SS01"), ally));
                    Assert.AreEqual((6, 3), (ally.CurrentHP, ally.Shield), "1 + 4 뒤 성서가 1을 회복하고 3이 넘친다");
                    return 0;
            }
        }

        // ---------- TOP 직접 사용 (TP-08~12) ----------

        [Test]
        public void TP08_FullField_OccupiedSlot_AndCancelledChoice_DoNotCount()
        {
            var s = Open("NEC");
            var ctx = s.Context;
            var lord = Give(s, "NEC_TP03"); // 희생 0~2를 고르는 TOP
            Ally(s, "NEC_SM01", SlotPosition.Front);
            ctx.Player.CurrentCrystal = 9;
            Assert.AreNotEqual(PlayResult.Ok, Play(s, lord, slot: SlotPosition.Front));
            Assert.AreEqual((9, false), (ctx.Player.CurrentCrystal, lord.TopDirectUsedInBattle), "이미 찬 칸");

            var flow = s.BeginCard(lord.InstanceId);
            Assert.IsTrue(flow.Pick(flow.Options().First(o => o.Valid).Key));
            while (flow.Undo()) { }
            Assert.AreEqual((9, false, CardZone.Hand), (ctx.Player.CurrentCrystal, lord.TopDirectUsedInBattle, lord.Zone), "선택 취소");

            var lich = Give(s, "NEC_TP01");
            foreach (var slot in new[] { SlotPosition.Middle, SlotPosition.Back, SlotPosition.Extra1 }) Ally(s, "NEC_SM01", slot);
            ctx.Player.CurrentCrystal = 9;
            foreach (var slot in new[] { SlotPosition.Front, SlotPosition.Extra1 }) Assert.AreNotEqual(PlayResult.Ok, Play(s, lich, slot: slot));
            Assert.AreEqual((9, false), (ctx.Player.CurrentCrystal, lich.TopDirectUsedInBattle), "칸이 가득 참");

            Kill(ctx, ctx.Allies.Last());
            Assert.AreEqual(PlayResult.Ok, Play(s, lich, slot: SlotPosition.Extra1), "거부된 뒤에도 한 번 쓸 수 있다");
            Assert.IsTrue(lich.TopDirectUsedInBattle);
        }

        [Test]
        public void TP09_ShuffleWithoutAUsedTop_KeepsTheOldOrder()
        {
            var random = new BattleRandom(9001);
            var deck = new RuntimeDeck(new RuntimeCard[0], random, shuffle: false);
            for (int id = 1; id <= 9; id++)
            {
                var card = new RuntimeCard(id, C + "COM_SS01", 1);
                deck.PlaceOnTop(new[] { card });
                Assert.IsTrue(deck.AddToHand(card));
                deck.DiscardFromHand(card);
            }
            CollectionAssert.AreEqual(new[] { 1, 5, 3, 6, 9, 4, 7, 2, 8 }, deck.Draw(9).Select(c => c.InstanceId).ToArray());
            Assert.AreEqual(8, random.ConsumedCount);
        }

        [TestCase("NEC", "NEC_SK07", "NEC_NM03", "NEC_TP01")]
        [TestCase("BEA", "BEA_GK08", "BEA_NM10", "BEA_TP02")]
        public void TP10_RecallCards_StillTakeUnusedMonsters(string cls, string recall, string normal, string top)
        {
            var s = Open(cls);
            var ctx = s.Context;
            // 회수는 런 덱에서 온 원본 몬스터 카드만 받는다. 시험 카드도 그렇게 표시해야 TOP 제한만 따로 볼 수 있다.
            RuntimeCard Original(string id)
            {
                var card = Give(s, id);
                card.IsFromRunDeck = true;
                return card;
            }
            RuntimeCard Discarded(string id)
            {
                var card = Original(id);
                ctx.Player.Deck.DiscardFromHand(card);
                return card;
            }
            var used = Original(top);
            Assert.AreEqual(PlayResult.Ok, Play(s, used, slot: SlotPosition.Front));
            Kill(ctx, ctx.Allies.Single());
            var plain = Discarded(normal);
            var unused = Discarded(top);
            var card = Give(s, recall);
            PlayResult Check(RuntimeCard chosen) => CardPlayer.Check(ctx, new CardPlay { Card = card, ChosenCard = chosen });
            Assert.AreEqual((PlayResult.Ok, PlayResult.Ok, PlayResult.InvalidTarget), (Check(plain), Check(unused), Check(used)));
            Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(ctx, new CardPlay { Card = card, ChosenCard = unused }));
            Assert.AreEqual(CardZone.Hand, unused.Zone);
            Assert.AreEqual(PlayResult.Ok, Play(s, unused, slot: SlotPosition.Front), "아직 쓰지 않은 TOP은 회수해서 쓸 수 있다");
        }

        [Test]
        public void TP12_EvolvedTop_IsStillTheUsedCard()
        {
            var s = Open("BEA");
            var ctx = s.Context;
            foreach (var enemy in ctx.Enemies) enemy.MaxHP.BaseValue = enemy.CurrentHP = 500;
            var card = Give(s, "BEA_TP01");
            Assert.AreEqual(PlayResult.Ok, Play(s, card, slot: SlotPosition.Front));
            var lord = ctx.Allies.Single();
            lord.MaxHP.BaseValue = lord.CurrentHP = 500;
            for (int turn = 0; turn < 3; turn++)
            {
                Assert.AreEqual(C + "BEA_TP01", lord.DataId, "진화는 등장한 다음 두 라운드 뒤다");
                ctx.EndPlayerTurn();
                ctx.StartPlayerTurn();
            }
            Assert.AreEqual("RD15_M_BEA_EV05", lord.DataId);
            Assert.AreSame(card, lord.SourceCard);
            Assert.IsTrue(card.TopDirectUsedInBattle);
            Kill(ctx, lord);
            Assert.AreEqual(CardZone.DiscardPile, card.Zone);
            Assert.IsTrue(ctx.Player.Deck.AddToHand(card));
            ctx.Player.CurrentCrystal = 9;
            Assert.AreEqual(PlayResult.TopAlreadyUsed, Play(s, card, slot: SlotPosition.Front));
            Assert.AreEqual(9, ctx.Player.CurrentCrystal);
        }

        /// <summary>사망 표식은 카드가 버린 더미를 떠나면 사라진다. 표식이 없으면 HOL이어도 부활할 수 있다고 말하지 않는다.</summary>
        [Test]
        public void TP11_UsedTopWithoutADeathMark_IsNotRevivable()
        {
            var s = Open("HOL");
            var ctx = s.Context;
            var top = Give(s, "HOL_TP03");
            Assert.AreEqual(PlayResult.Ok, Play(s, top, slot: SlotPosition.Front));
            Kill(ctx, ctx.Allies.Single());
            PileCardView Entry() => s.Capture().DiscardPileEntries.Single(c => c.InstanceId == top.InstanceId);
            Assert.AreEqual((true, true, "ui.card.top_used_revivable"), (Entry().TopDirectUsed, Entry().Revivable, Entry().TopStatusTextKey));

            Assert.IsTrue(ctx.Player.Deck.AddToHand(top));
            ctx.Player.Deck.DiscardFromHand(top);
            Assert.IsNull(top.DeathMark);
            Assert.AreEqual((true, false, "ui.card.top_used_non_revivable"), (Entry().TopDirectUsed, Entry().Revivable, Entry().TopStatusTextKey));
            Assert.AreEqual(PlayResult.InvalidTarget, Play(s, Give(s, "HOL_RK01"), revive: top));
        }

        // ---------- 피의 의식 (TP-14) ----------

        static (BattleScreenSession Session, RuntimeEnemy Enemy, RuntimeMonster Ally) Marked()
        {
            var s = Open("NEC", "ENC.F2.N1");
            var ctx = s.Context;
            var enemy = ctx.Enemies.Single();
            var ally = Ally(s, "NEC_SM01", SlotPosition.Front);
            ctx.EndPlayerTurn(); // 소환한 라운드에는 공격하지 못한다
            ctx.StartPlayerTurn();
            Assert.AreEqual(14, enemy.MaxHP.FinalValue);
            enemy.CurrentHP = 14;
            Assert.AreEqual(PlayResult.Ok, Play(s, Give(s, "NEC_SS01"), ally));
            return (s, enemy, ally);
        }

        [Test]
        public void TP14_CounterattackDeath_HitsTheDefenderForTwo()
        {
            var (s, enemy, ally) = Marked();
            ally.CurrentHP = 1;
            Assert.IsTrue(s.TryAttack(ally.UnitId, enemy.UnitId));
            Assert.IsTrue(ally.IsDead, "반격 4에 죽는다");
            Assert.AreEqual(14 - 2 - 2, enemy.CurrentHP, "공격 2, 피의 의식 2");
        }

        [Test]
        public void TP14_AreaAndPoisonDeaths_DoNotTrigger()
        {
            var (s, enemy, ally) = Marked();
            Judge(s.Context, c => c.Queue.EnqueueMain(DamageGroupAction.CreateArea(enemy, TeamType.Player, 99, isEnemyAttack: true)));
            Assert.AreEqual((true, 14), (ally.IsDead, enemy.CurrentHP), "광역");
            (s, enemy, ally) = Marked();
            Judge(s.Context, c => c.Queue.EnqueueMain(new DamageAction { Source = enemy, Target = ally, BaseDamage = 99, IsStatusTick = true, DotType = StatusType.Poison }));
            Assert.AreEqual((true, 14), (ally.IsDead, enemy.CurrentHP), "독");
        }

        // ---------- 공식 시작 유물 매핑 및 공식 정산 업적 계약 확인 (TP-17, RD-13 §7 U13-6·T13-30, PM-H03 HOLD) ----------

        [TestCase("NEC", "RD17-S01", "RD17-S02")]
        [TestCase("ELE", "RD17-S02", "RD17-S03")]
        [TestCase("BEA", "RD17-S03", "RD17-S04")]
        [TestCase("HOL", "RD17-S04", "RD17-S01")]
        public void TP17_OfficialStarterRelicMapping_MatchesEachClass(string cls, string starter, string otherStarter)
        {
            Assert.AreEqual(starter, RelicIds.StarterForClass(cls), "공식 시작 유물 매핑");
            Assert.AreNotEqual(otherStarter, RelicIds.StarterForClass(cls), "타 클래스 시작 유물 구분");
            var allStarters = new[] { "NEC", "ELE", "BEA", "HOL" }.Select(RelicIds.StarterForClass).ToArray();
            CollectionAssert.Contains(allStarters, starter);
            foreach (var other in new[] { "REL_UNC_001", "RD17-N01", "RD17-B01", "RD17-B02", "RD17-B03", "RD17-B04" })
                CollectionAssert.DoesNotContain(allStarters, other, other);
        }

        static RunSettlementReceipt SettleOfficialVictory(PlayerProfile profile, string cls, string runId, params string[] extraRelics)
        {
            var start = Catalog.TryStartOfficialRun(runId, 1701L, cls, RunStartProfile.FromProfile(profile));
            Assert.IsTrue(start.Started, cls + ": " + start.Status);
            var run = start.Run;
            CollectionAssert.AreEqual(new[] { RelicIds.StarterForClass(cls) }, run.Relics.ToArray(), "공식 시작 유물 단일 보유");
            foreach (var relic in extraRelics) run.Relics.Add(relic);
            int guard = 0;
            while (run.Outcome == RunOutcome.InProgress && guard++ < 60)
            {
                string nodeId = run.CurrentNodeId;
                Assert.IsTrue(RunProgression.TryConfirmNodeEffect(run, run.RunId, nodeId, "TP17:" + nodeId, out _, out var st, "TP17"), st.ToString());
                Assert.IsTrue(RunProgression.TryCompleteNode(run, run.RunId, nodeId, out _));
            }
            Assert.AreEqual(RunOutcome.Victory, run.Outcome);
            Assert.AreEqual(RunEndStatus.Confirmed, RunEndFlow.TryConfirmEnd(run, run.RunId, out var end));
            var ledger = new RunSettlementLedger();
            Assert.AreEqual(RunSettlementStatus.Pending, RunSettlementFlow.TryBegin(ledger, run, run.RunId, out _));
            Assert.AreEqual(RunSettlementStatus.Settled, RunSettlementFlow.TryComplete(ledger, profile, end.SettlementKey, out var receipt));
            return receipt;
        }

        static PlayerProfile ProfileUnlockedUpTo(string targetClass)
        {
            var profile = PlayerProfile.New();
            string[] order = { "NEC", "ELE", "BEA", "HOL" };
            int idx = Array.IndexOf(order, targetClass);
            for (int i = 0; i < idx; i++)
                SettleOfficialVictory(profile, order[i], "TP17-PRE-" + order[i]);
            return profile;
        }

        /// <summary>
        /// 현행 공식 업적 계약(`RD-13` §7 U13-6·T13-30, `PlayerProfileState.SupportedAchievementIds`)을
        /// 공식 시작 유물 4종 및 추가·보스 유물 보유 승리 정산 경로에서 직접 검증한다.
        /// 공식 지원 업적(`ACH_CLEAR_F1`, `ACH_CLEAR_F5`)만 정상 지급되며, `ACH_NO_RELIC_WIN`은 보류 10종(신규 지급 0)으로 유지되고
        /// `PM-H03` 공식 보스 유물 제외 정책은 미승인 HOLD 상태를 유지한다.
        /// </summary>
        [TestCase("NEC", "RD17-S01", "RD17-S02")]
        [TestCase("ELE", "RD17-S02", "RD17-S03")]
        [TestCase("BEA", "RD17-S03", "RD17-S04")]
        [TestCase("HOL", "RD17-S04", "RD17-S01")]
        public void TP17_OfficialVictorySettlement_PreservesOfficialStarterAndKeepsHeldNoRelicWinUngranted(
            string cls, string starter, string otherStarter)
        {
            // 1) 공식 시작 유물만 보유한 정상 승리 정산
            var profile = ProfileUnlockedUpTo(cls);
            var starterOnlyReceipt = SettleOfficialVictory(profile, cls, "TP17-STARTER-" + cls);
            Assert.AreEqual(starter, RelicIds.StarterForClass(cls));
            Assert.IsTrue(profile.HasAchievement("ACH_CLEAR_F1"));
            Assert.IsTrue(profile.HasAchievement("ACH_CLEAR_F5"));
            CollectionAssert.AreEqual(new[] { "ACH_CLEAR_F1", "ACH_CLEAR_F5" }, profile.AchievementIds.ToArray());
            Assert.IsFalse(profile.HasAchievement("ACH_NO_RELIC_WIN"), "RD-13 §7 U13-6 보류 업적 신규 지급 0");
            CollectionAssert.DoesNotContain(starterOnlyReceipt.NewAchievementIds, "ACH_NO_RELIC_WIN");

            // 2) 타 클래스 시작 유물·일반 유물·공식 보스 유물(PM-H03 HOLD) 추가 보유 승리 정산에서도 동일하게 미지급
            int seq = 0;
            foreach (var extra in new[] { otherStarter, "REL_UNC_001", "RD17-N01", "RD17-B01", "RD17-B02", "RD17-B03", "RD17-B04" })
            {
                var receipt = SettleOfficialVictory(profile, cls, $"TP17-EXTRA-{cls}-{++seq}", extra);
                Assert.IsFalse(profile.HasAchievement("ACH_NO_RELIC_WIN"), extra);
                CollectionAssert.DoesNotContain(receipt.NewAchievementIds, "ACH_NO_RELIC_WIN", extra);
            }

            // 3) 공식 프로필 v3 직렬화·복원 왕복 후에도 지원 업적 2종만 유지
            var restored = OfficialProfileSave.Restore(OfficialProfileSave.FromJson(
                OfficialProfileSave.ToJson(OfficialProfileSave.Capture(profile.State))));
            CollectionAssert.AreEqual(new[] { "ACH_CLEAR_F1", "ACH_CLEAR_F5" }, restored.AchievementIds.ToArray());
            Assert.IsFalse(restored.HasAchievement("ACH_NO_RELIC_WIN"));
        }
    }
}
