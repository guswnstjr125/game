using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-099 EXEC-03 E-01·B-01. 공식 카탈로그의 카드·몬스터를 실제 카드 사용·직접 공격으로 움직인다.
    /// 기대값은 `RD-15` 원소 부여·몬스터 표, `RD-17` §4 N06의 숫자를 손으로 적은 것이다.
    /// </summary>
    [Category("IMP_099")]
    public sealed class Imp099Exec03CoreTests
    {
        private const string Seedling = "RD15_C_ELE_SM01", Imbue = "RD15_C_ELE_SS01", BloodMark = "RD15_C_NEC_SS01";
        private const string Fire = "RD15_C_ELE_NM05", Water = "RD15_C_ELE_NM06", Wind = "RD15_C_ELE_NM07", Earth = "RD15_C_ELE_NM04";
        private const string PlagueRat = "RD15_C_NEC_NM06", RottenKnight = "RD15_C_NEC_NM07", Viper = "RD15_C_BEA_NM05", VenomSpider = "RD15_M_BEA_EV03", PlagueSkeleton = "RD15_M_NEC_TK03";

        private static OfficialProductCatalog Catalog => OfficialBattleFixture.Catalog;

        private BattleContext _ctx;
        private RecordingSink _sink;
        private readonly List<string> _dirs = new List<string>();

        [SetUp]
        public void SetUp() => NewBattle();

        [TearDown]
        public void CleanDirectories()
        {
            foreach (var d in _dirs) if (Directory.Exists(d)) Directory.Delete(d, true);
            _dirs.Clear();
        }

        // ---------- 도우미 ----------

        private void NewBattle(params string[] relics)
        {
            _ctx = new BattleContext(9903) { Cards = Catalog.Cards, Fusion = Catalog.Fusion, Evolution = Catalog.Evolutions, EnemyKits = new EnemyKitCatalog() };
            _ctx.Player = new RuntimePlayer("P", 80, new RuntimeDeck(new RuntimeCard[0], _ctx.Random));
            foreach (var id in relics) _ctx.Relics.Add(id);
            OfficialRelicEffects.Attach(_ctx);
            _ctx.BeginTurn();
            _ctx.Player.ResetCrystalForTurn();
            _sink = new RecordingSink();
            _ctx.Events.Sink = _sink;
        }

        private sealed class RecordingSink : IBattleEventSink
        {
            public readonly List<JudgmentEventBatch> Batches = new List<JudgmentEventBatch>();
            public void OnJudgmentSettled(JudgmentEventBatch batch) => Batches.Add(batch);
        }

        private RuntimeEnemy Enemy(string name = "E1", SlotPosition pos = SlotPosition.Front, int hp = 500, int atk = 0, string kit = "ENE_TEST")
        {
            var enemy = new RuntimeEnemy(name, kit, hp, atk, 0, false);
            Assert.IsTrue(_ctx.Field.PlaceEnemy(enemy, pos, _ctx));
            return enemy;
        }

        private RuntimeCard InHand(string cardId)
        {
            var card = _ctx.Cards.Get(cardId).CreateCard(_ctx.Player.Deck.NextInstanceId());
            card.IsFromRunDeck = true;
            Assert.IsTrue(_ctx.Player.Deck.AddToHand(card), cardId);
            return card;
        }

        private PlayResult Play(CardPlay play)
        {
            _ctx.Player.CurrentCrystal = play.Card.Cost;
            return _ctx.PlayCard(play);
        }

        private RuntimeMonster Summon(string cardId, RuntimeUnit target = null) => SummonCard(InHand(cardId), target);

        private RuntimeMonster SummonCard(RuntimeCard card, RuntimeUnit target = null)
        {
            var play = new CardPlay { Card = card, Target = target };
            Assert.AreEqual(PlayResult.Ok, Play(play), card.CardId);
            return _ctx.Allies.Single(a => ReferenceEquals(a.SourceCard, card));
        }

        /// <summary>진화형·토큰처럼 카드로 직접 낼 수 없는 개체를 공식 정의로 배치한다.</summary>
        private RuntimeMonster Place(string monsterId)
        {
            RuntimeMonster m;
            if (monsterId == PlagueSkeleton)
                m = OfficialTokenDefinition.FromRow(Imp088OfficialData.Row(SchemaTableNames.AllyMonsterDef, monsterId), Imp088OfficialData.Row).Create(_ctx);
            else
                m = MonsterFactory.FromCard(_ctx, _ctx.Cards.Get(Catalog.MonsterIdToRuntimeCardId[monsterId]), null);
            var free = new[] { SlotPosition.Front, SlotPosition.Middle, SlotPosition.Back, SlotPosition.Extra1 }.First(p => _ctx.Field.At(TeamType.Player, p) == null);
            Assert.AreEqual(SummonResult.Placed, _ctx.Field.TrySummonAlly(m, free, _ctx));
            _ctx.Queue.Process();
            return m;
        }

        private RuntimeMonster Attacker(string id) => id.StartsWith("RD15_M_", StringComparison.Ordinal) ? Place(id) : Summon(id);

        private PlayResult ImbueOn(RuntimeMonster target, ElementKind element) => Play(new CardPlay { Card = InHand(Imbue), Target = target, Element = element });

        private RuntimeMonster Transformed(ElementKind element)
        {
            var m = Summon(Seedling);
            Assert.AreEqual(PlayResult.Ok, ImbueOn(m, element));
            return m;
        }

        private void NextRound()
        {
            _ctx.EndTurn();
            _ctx.BeginTurn();
            _ctx.Player.ResetCrystalForTurn();
        }

        private void Attack(RuntimeMonster ally, RuntimeEnemy enemy)
        {
            if (ally.RemainingAttacks < 1) ally.BonusAttacksThisTurn++;
            Assert.IsTrue(_ctx.TryAttack(ally, enemy).Accepted, ally.DataId + " 공격");
        }

        private void Judge(Action<BattleContext> body) => _ctx.ExecuteJudgment(new JudgmentInputRecord("Test"), body, JudgmentInputKind.System);

        private void Kill(RuntimeUnit unit) =>
            Judge(c => c.Queue.EnqueueMain(new DamageAction { Source = c.Player, Target = unit, BaseDamage = 9999, IgnoreDefense = true, IgnoreShield = true }));

        private static int Burn(RuntimeUnit u) => u.Statuses.Stacks(StatusType.Burn);
        private static int Poison(RuntimeUnit u) => u.Statuses.Stacks(StatusType.Poison);
        private static int Weak(RuntimeUnit u) => u.Statuses.Stacks(StatusType.Weak);

        private bool VialUsed => _ctx.OfficialRelics.N06Used;

        // ================= E-01 원소 변환 뒤 특성 =================

        [TestCase(false)]
        [TestCase(true)]
        public void E01_FireSpirit_BurnsOnEveryDirectAttack_SummonedOrTransformed(bool transformed)
        {
            var enemy = Enemy();
            var fire = transformed ? Transformed(ElementKind.Fire) : Summon(Fire);
            Assert.AreEqual(Fire, fire.DataId);
            Assert.AreEqual(0, Burn(enemy), "소환·변환 순간에는 없다");
            NextRound();
            Attack(fire, enemy);
            Assert.AreEqual(1, Burn(enemy), "적격 직접 공격 → Burn 1");
            Attack(fire, enemy);
            Assert.AreEqual(2, Burn(enemy), "한도 없음, 공격마다 정확히 1");
        }

        [Test]
        public void E01_WaterAndWind_DoNotFireTheirSummonTraitAtTransform_NorOnAnyLaterSummon()
        {
            var enemy = Enemy();
            int subscriptions = _ctx.Triggers.ActiveSubscriptionCount;
            var water = Transformed(ElementKind.Water);
            var wind = Transformed(ElementKind.Wind);
            Assert.AreEqual((Water, Wind), (water.DataId, wind.DataId));
            Assert.AreEqual((0, 0), (water.Shield, Weak(enemy)), "변환 순간 소환 특성 0회");
            Assert.AreEqual(subscriptions, _ctx.Triggers.ActiveSubscriptionCount, "휴면 AllySummoned 구독 0");
            Summon("RD15_C_ELE_NM01");
            Judge(c => { c.Triggers.RaiseAllySummoned(c, water); c.Triggers.RaiseAllySummoned(c, wind); });
            Assert.AreEqual((0, 0), (water.Shield, Weak(enemy)), "이후 소환 사건에도 발동하지 않는다");
        }

        [TestCase(ElementKind.Fire, Fire, "EFF.MON.ELE.NM05")]
        [TestCase(ElementKind.Water, Water, "EFF.MON.ELE.NM06")]
        [TestCase(ElementKind.Wind, Wind, "EFF.MON.ELE.NM07")]
        [TestCase(ElementKind.Earth, Earth, null)]
        public void E01_TransformedForm_DeclaresExactlyTheTraitsOfItsNewDefinition(ElementKind element, string form, string trait)
        {
            var m = Transformed(element);
            Assert.AreEqual(form, m.DataId);
            CollectionAssert.AreEqual(trait == null ? new string[0] : new[] { trait }, m.OfficialDeclaredTraits.ToArray());
            Assert.AreSame(_ctx.Cards.Get(form).OfficialMonsterTraits, m.OfficialTraitState?.Bundle);
            Assert.IsNull(m.OfficialAttackTrait, "네 형태에는 AfterDirectAttack 특성이 없다");
            // 피의 낙인은 무특성 아군만 고를 수 있다.
            Assert.AreEqual(trait == null ? PlayResult.Ok : PlayResult.InvalidTarget, Play(new CardPlay { Card = InHand(BloodMark), Target = m }), form);
        }

        [Test]
        public void E01_TransformedFire_DoesNotBurnOnCounterOrAgainstADyingTarget()
        {
            var enemy = Enemy(atk: 1);
            var fire = Transformed(ElementKind.Fire);
            Judge(c => c.Queue.EnqueueMain(new DamageAction
            {
                Source = enemy, Target = fire, BaseDamage = 1, IsAttack = true, IsDirectAttack = true, IsEnemyAttack = true, EventSource = BattleEventSource.DirectAttack
            }));
            Assert.Less(enemy.CurrentHP, 500, "전제: 반격 피해가 실제로 들어갔다");
            Assert.AreEqual(0, Burn(enemy), "반격은 공격 시가 아니다");
            var dying = Enemy("E2", SlotPosition.Middle, hp: 1);
            NextRound();
            Attack(fire, dying);
            Assert.IsTrue(dying.IsDead);
            Assert.AreEqual((0, 0), (Burn(dying), Burn(enemy)), "사망 대상 제외, 다른 적으로 옮기지 않는다");
        }

        /// <summary>공식 최하급 정령은 무특성이라, 특성이 있는 원본에서 바뀌는 경우는 시험용 정의로 본다.</summary>
        [Test]
        public void E01_TraitsOfTheOldDefinition_AreGone_AndNothingIsRegisteredTwice()
        {
            var lich = _ctx.Cards.Get("RD15_C_NEC_TP01");
            var cards = new CardCatalog();
            foreach (var id in Catalog.OfficialCardIds) cards.Add(Catalog.Cards.Get(id));
            var source = new CardDefinition { Id = "T99_LICH_SEED", Class = "ELE", Type = CardType.Monster, Cost = 1, Hp = 6, Atk = 2,
                ElementForms = new Dictionary<ElementKind, string> { [ElementKind.Fire] = Fire } };
            OfficialMonsterTraits.AttachTo(source, lich.OfficialMonsterTraits);
            cards.Add(source);
            _ctx.Cards = cards;
            var enemy = Enemy();
            int before = _ctx.Triggers.ActiveSubscriptionCount;
            var m = Summon("T99_LICH_SEED");
            Assert.AreEqual(before + 2, _ctx.Triggers.ActiveSubscriptionCount, "전제: 리치 특성 구독 2개");
            Assert.AreEqual(1, Poison(enemy), "전제: 리치 소환 특성");
            Assert.AreEqual(PlayResult.Ok, ImbueOn(m, ElementKind.Fire));
            Assert.AreEqual(before, _ctx.Triggers.ActiveSubscriptionCount, "이전 정의의 구독 0, 새 구독 0");
            SacrificeTestSupport.SacrificeByEffect(_ctx, Summon("RD15_C_NEC_SM01"));
            Assert.AreEqual(1, Poison(enemy), "이전 정의의 희생 반응이 남지 않는다");
            OfficialMonsterTraitRuntime.OnPlaced(_ctx, m);
            Assert.AreEqual(before, _ctx.Triggers.ActiveSubscriptionCount, "다시 배치 처리해도 소환 특성을 등록하지 않는다");
            NextRound();
            Attack(m, enemy);
            Assert.AreEqual(1, Burn(enemy), "한 번의 공격에 한 번만");
        }

        [Test]
        public void E01_TransformedFire_IsAValidFusionMaterial()
        {
            var enemy = Enemy();
            var fire = Transformed(ElementKind.Fire);
            var earth = Transformed(ElementKind.Earth);
            NextRound();
            var fuse = Catalog.Cards.Get(Catalog.SkillCardIds.First(id => Catalog.Cards.Get(id).FusionRecipeIds?.Contains("FUS.ELE.02") == true
                && Catalog.Cards.Get(id).Cost == 1));
            Assert.AreEqual(PlayResult.Ok, Play(new CardPlay
            {
                Card = InHand(fuse.Id), Fusion = new FusionRequest { Mode = FusionMode.Field, RecipeId = "FUS.ELE.02", FieldMaterials = new[] { fire, earth } }
            }), fuse.Id);
            var result = _ctx.Allies.Single();
            Assert.AreEqual(Catalog.MonsterIdToRuntimeCardId["RD15_M_ELE_FS02"], result.DataId);
            Assert.IsTrue(result.IsFusionResult);
            Assert.AreSame(_ctx.Cards.Get(result.DataId).OfficialMonsterTraits, result.OfficialTraitState?.Bundle, "융합 결과는 자기 특성을 가진다");
            Assert.AreEqual(0, Burn(enemy), "재료의 특성이 융합으로 발동하지 않는다");
        }

        [TestCase(ElementKind.Fire, Fire)]
        [TestCase(ElementKind.Water, Water)]
        [TestCase(ElementKind.Wind, Wind)]
        [TestCase(ElementKind.Earth, Earth)]
        public void E01_AfterDeath_TheCardKeepsItsFormAndCostTwo_AndResummonFiresItsSummonTrait(ElementKind element, string form)
        {
            var enemy = Enemy();
            var m = Transformed(element);
            var card = m.SourceCard;
            Kill(m);
            Assert.AreEqual(CardZone.DiscardPile, card.Zone);
            for (int i = 0; i < 10 && card.Zone != CardZone.Hand; i++) _ctx.Player.Deck.Draw(1);
            Assert.AreEqual((CardZone.Hand, form, 2), (card.Zone, card.CardId, card.Cost), "형태·비용 2 유지");
            var again = SummonCard(card, element == ElementKind.Wind ? enemy : null);
            Assert.AreEqual(form, again.DataId);
            Assert.AreEqual(element == ElementKind.Water ? 2 : 0, again.Shield, "물: 재소환 Shield 2");
            Assert.AreEqual(element == ElementKind.Wind ? 1 : 0, Weak(enemy), "바람: 재소환 Weak 1");
            NextRound();
            Attack(again, enemy);
            Assert.AreEqual(element == ElementKind.Fire ? 1 : 0, Burn(enemy), "불: 재소환 뒤에도 공격마다 1");
        }

        [Test]
        public void E01_ElementCoreRelic_StillGivesOneCrystalForTheFirstTransformOnly()
        {
            NewBattle(RelicIds.StarterCore);
            Enemy();
            Transformed(ElementKind.Fire);
            Assert.AreEqual(1, _ctx.Player.NextTurnCrystal);
            Transformed(ElementKind.Water);
            Assert.AreEqual(1, _ctx.Player.NextTurnCrystal, "전투당 1회");
        }

        [Test]
        public void E01_BattleEntryCheckpoint_ReplaysTheSameTransformAndAttack()
        {
            var profile = MetaSaveDTO.New();
            foreach (var id in new[] { "NEC", "ELE", "BEA", "HOL" }) if (!profile.UnlockedClasses.Contains(id)) profile.UnlockedClasses.Add(id);
            string dir = NewDir();
            Assert.AreEqual(OfficialCheckpointStatus.Ok, OfficialRunCheckpointSession.TryStartNew(new OfficialRunCheckpointStore(dir), Catalog, "RUN-099-E01", 99,
                "ELE", RunStartProfile.FromMeta(profile), out var session));
            Assert.AreEqual(OfficialCheckpointStatus.Ok, session.TryEnterBattle(out var original));
            string entry = File.ReadAllText(Path.Combine(dir, OfficialRunCheckpointStore.FileName));
            string first = ReplayTransformScript(original);

            string copy = NewDir();
            Directory.CreateDirectory(copy);
            File.WriteAllText(Path.Combine(copy, OfficialRunCheckpointStore.FileName), entry);
            Assert.AreEqual(OfficialCheckpointStatus.Ok,
                OfficialRunCheckpointSession.TryResume(new OfficialRunCheckpointStore(copy), Catalog, out var resumed, out _, out string error), error);
            Assert.AreEqual(OfficialCheckpointStatus.Ok, resumed.TryEnterBattle(out var restored));
            Assert.AreNotSame(original, restored);
            Assert.AreEqual(first, ReplayTransformScript(restored));
        }

        private string NewDir()
        {
            string d = Path.Combine(Path.GetTempPath(), "dl-imp099-x3-" + Guid.NewGuid().ToString("N"));
            _dirs.Add(d);
            return d;
        }

        /// <summary>시작 덱의 최하급 정령을 내고 불로 바꾼 뒤, 살아 있는 동안 턴마다 첫 적을 공격한다. 모든 상태를 글로 남긴다.</summary>
        private static string ReplayTransformScript(BattleContext ctx)
        {
            var log = new List<string>();
            int burned = 0;
            RuntimeMonster spirit = null;
            for (int turn = 0; turn < 8 && ctx.Outcome == BattleOutcome.None && burned == 0; turn++)
            {
                ctx.StartPlayerTurn();
                if (spirit == null || spirit.IsDead)
                {
                    var card = ctx.Player.Deck.Hand.FirstOrDefault(c => c.CardId == Seedling);
                    var imbue = ctx.Player.Deck.Hand.FirstOrDefault(c => c.CardId == Imbue);
                    if (card != null && imbue != null && ctx.PlayCard(card, null, SlotPosition.Back) == PlayResult.Ok)
                    {
                        spirit = ctx.Allies.Single(a => ReferenceEquals(a.SourceCard, card));
                        log.Add("imbue:" + ctx.PlayCard(new CardPlay { Card = imbue, Target = spirit, Element = ElementKind.Fire }));
                    }
                }
                else
                {
                    var target = ctx.Enemies.FirstOrDefault(e => !e.IsDead && e.CurrentHP > 6 && ctx.TryAttack(spirit, e).Accepted);
                    if (target != null) burned += Burn(target);
                }
                log.Add($"t{ctx.Turn}:hp={ctx.Player.CurrentHP}:rng={ctx.Random.ConsumedCount}:"
                    + string.Join(",", ctx.Allies.Select(a => $"{a.DataId}/{a.CurrentHP}/{a.Shield}")) + ":"
                    + string.Join(",", ctx.Enemies.Select(e => $"{e.DataId}/{e.CurrentHP}/{Burn(e)}/{Weak(e)}")));
                ctx.EndPlayerTurn();
            }
            Assert.AreEqual(1, burned, "전제: 변환한 불 정령이 실제로 Burn 1을 줬다\n" + string.Join("\n", log));
            return string.Join("\n", log);
        }

        // ================= B-01 독안개 병 =================

        [TestCase(PlagueRat, 1)]
        [TestCase(RottenKnight, 1)]
        [TestCase(PlagueSkeleton, 1)]
        [TestCase(Viper, 1)]
        [TestCase(VenomSpider, 2)]
        public void B01_DirectAttackPoison_GetsPlusOne_OncePerCombat(string attacker, int basePoison)
        {
            NewBattle(RelicIds.NormalPoisonVial);
            var enemy = Enemy();
            var ally = Attacker(attacker);
            NextRound();
            Assert.AreEqual((0, false), (Poison(enemy), VialUsed));
            Attack(ally, enemy);
            Assert.AreEqual((basePoison + 1, true), (Poison(enemy), VialUsed), "첫 부여 +1");
            NextRound(); // 특성은 라운드당 한도가 있다
            int before = Poison(enemy);
            Attack(ally, enemy);
            Assert.AreEqual(before + basePoison, Poison(enemy), "두 번째부터 보정 없음");

            NewBattle();
            var plain = Enemy();
            var same = Attacker(attacker);
            NextRound();
            Attack(same, plain);
            Assert.AreEqual(basePoison, Poison(plain), "유물이 없으면 기본값");
        }

        [TestCase(18, PlagueRat, 20, true)]
        [TestCase(18, VenomSpider, 20, false)]
        [TestCase(19, PlagueRat, 20, false)]
        [TestCase(20, PlagueRat, 20, false)]
        public void B01_AtTheCap_TheLimitIsSpentOnlyWhenTheBonusReallyAdds(int existing, string attacker, int expected, bool spent)
        {
            NewBattle(RelicIds.NormalPoisonVial);
            var enemy = Enemy();
            var ally = Attacker(attacker);
            NextRound();
            enemy.Statuses.Apply(StatusType.Poison, existing, _ctx);
            Assert.AreEqual((existing, false), (Poison(enemy), VialUsed), "전제: 출처 없는 준비 부여는 보정 대상이 아니다");
            Attack(ally, enemy);
            Assert.AreEqual((expected, spent), (Poison(enemy), VialUsed));
        }

        [Test]
        public void B01_AreaPoison_AddsToOneTargetOnly()
        {
            NewBattle(RelicIds.NormalPoisonVial);
            var enemies = new[] { Enemy("E1"), Enemy("E2", SlotPosition.Middle), Enemy("E3", SlotPosition.Back) };
            Summon("RD15_C_NEC_TP01"); // 리치: 소환 시 적 몬스터 전체 Poison 1
            Assert.AreEqual(4, enemies.Sum(Poison), "3기 × 1 + 1");
            Assert.AreEqual(1, enemies.Count(e => Poison(e) == 2));
            SacrificeTestSupport.SacrificeByEffect(_ctx, Summon("RD15_C_NEC_SM01"));
            Assert.AreEqual(7, enemies.Sum(Poison), "희생 반응 3기 × 1, 한도는 이미 썼다");
        }

        [Test]
        public void B01_SummonSacrificeSkillAndTrapPoison_StillGetTheBonus()
        {
            void Case(string what, int basePoison, Action<RuntimeEnemy> act)
            {
                NewBattle(RelicIds.NormalPoisonVial);
                _ctx.EnemyKits.Add("HITTER", new EnemyActionDef { ActionId = "HIT", ActionType = "Attack", Value = 1 });
                var enemy = Enemy(atk: 1, kit: "HITTER");
                act(enemy);
                Assert.AreEqual((basePoison + 1, true), (Poison(enemy), VialUsed), what);
            }
            Case("저주받은 해골 소환", 1, e => Summon("RD15_C_NEC_NM05", e));
            Case("리치 소환", 1, e => Summon("RD15_C_NEC_TP01"));
            Case("리치 아군 희생 반응", 1, e =>
            {
                e.Statuses.Apply(StatusType.Poison, 20, _ctx); // 상한에서 소환하면 한도를 쓰지 않는다
                Summon("RD15_C_NEC_TP01");
                e.Statuses.Remove(StatusType.Poison);
                Assert.IsFalse(VialUsed, "전제");
                var bones = Summon("RD15_C_NEC_SM01");
                Assert.AreEqual(PlayResult.Ok, Play(new CardPlay { Card = InHand("RD15_C_NEC_GK04"), Target = bones }), "묘비 계약으로 희생");
            });
            Case("독골 제물", 3, e =>
            {
                var bones = Summon("RD15_C_NEC_SM01");
                Assert.AreEqual(PlayResult.Ok, Play(new CardPlay { Card = InHand("RD15_C_NEC_GK05"), Target = e, Sacrifices = new[] { bones } }));
            });
            Case("부패의 손길", 2, e => Assert.AreEqual(PlayResult.Ok, Play(new CardPlay { Card = InHand("RD15_C_NEC_SK02"), Target = e })));
            Case("독분 뿌리기", 1, e => Assert.AreEqual(PlayResult.Ok, Play(new CardPlay { Card = InHand("RD15_C_NEC_SK03") })));
            Case("독니 공격", 2, e => Assert.AreEqual(PlayResult.Ok, Play(new CardPlay { Card = InHand("RD15_C_BEA_SK06"), Target = e })));
            Case("독침 함정", 3, e =>
            {
                Summon("RD15_C_NEC_SM01");
                _ctx.EndTurn();
                _ctx.StartPlayerTurn(); // 적이 행동을 예고하는 실제 턴
                Assert.AreEqual(PlayResult.Ok, Play(new CardPlay { Card = InHand("RD15_C_BEA_TR02") }));
                Assert.AreEqual((0, 1), (Poison(e), _ctx.Traps.Installed.Count), "설치만으로는 발동하지 않는다");
                _ctx.EndPlayerTurn(); // 적의 실제 공격이 함정을 밟는다
                Assert.AreEqual(0, _ctx.Traps.Installed.Count);
            });
        }

        [Test]
        public void B01_CounterReflectAndEnemyPoison_AreNotEligible()
        {
            NewBattle(RelicIds.NormalPoisonVial);
            var enemy = Enemy(atk: 1);
            var rat = Summon(PlagueRat);
            Judge(c => c.Queue.EnqueueMain(new DamageAction
            {
                Source = enemy, Target = rat, BaseDamage = 1, IsAttack = true, IsDirectAttack = true, IsEnemyAttack = true, EventSource = BattleEventSource.DirectAttack
            }));
            Assert.Less(enemy.CurrentHP, 500, "전제: 반격했다");
            Assert.AreEqual((0, false), (Poison(enemy), VialUsed), "반격");
            Judge(c => c.Queue.EnqueueMain(new DamageAction { Source = rat, Target = enemy, BaseDamage = 1, IsReflect = true, EventSource = BattleEventSource.Reflect }));
            Assert.AreEqual((0, false), (Poison(enemy), VialUsed), "반사");
            Judge(c => c.RunWithOrigin(new StatusOrigin { Source = BattleEventSource.EnemyAction, Actor = enemy }, () => rat.Statuses.Apply(StatusType.Poison, 2, c)));
            Assert.AreEqual((2, false), (Poison(rat), VialUsed), "적이 준 중독");
        }

        [Test]
        public void B01_DeadTargetOrDeadAttacker_GivesNoPoisonAndSpendsNothing()
        {
            NewBattle(RelicIds.NormalPoisonVial);
            var dying = Enemy(hp: 1);
            var rat = Summon(PlagueRat);
            NextRound();
            Attack(rat, dying);
            Assert.IsTrue(dying.IsDead);
            Assert.AreEqual((0, false), (Poison(dying), VialUsed), "사망한 대상");

            NewBattle(RelicIds.NormalPoisonVial);
            var killer = Enemy(atk: 50);
            var doomed = Summon(PlagueRat);
            NextRound();
            Attack(doomed, killer);
            Assert.IsTrue(doomed.IsDead, "전제: 반격에 죽었다");
            Assert.AreEqual((0, false), (Poison(killer), VialUsed), "같은 묶음에서 죽은 공격자");
        }

        [Test]
        public void B01_TheLimitResetsInTheNextCombat()
        {
            for (int combat = 0; combat < 2; combat++)
            {
                NewBattle(RelicIds.NormalPoisonVial);
                var enemy = Enemy();
                var rat = Summon(PlagueRat);
                NextRound();
                Assert.IsFalse(VialUsed);
                Attack(rat, enemy);
                Assert.AreEqual(2, Poison(enemy), "전투 " + (combat + 1));
            }
        }

        /// <summary>특성 출처를 넓게 바꾸면 소환 카드 번호를 잃어 RD17-N05가 깨진다. 소환 시 Shield를 주는 공식 몬스터를 모두 낸다.</summary>
        [Test]
        public void B01_IronShard_StillAddsToSummonShields_OfEveryOfficialSummonShieldMonster()
        {
            var cards = Catalog.MonsterCardIds.Where(id =>
            {
                var traits = Catalog.Cards.Get(id).OfficialMonsterTraits?.Traits;
                return traits != null && traits.Any(t => t.Kind == OfficialTraitKind.Shield
                    && (t.Trigger == OfficialTraitTrigger.OnSummon || t.Trigger == OfficialTraitTrigger.OnSummonOrSelfRevived));
            }).Append("RD15_C_NEC_NM13").ToList(); // 시체 포식자는 희생 소환 뒤 자기 Shield 4
            Assert.AreEqual(10, cards.Count, string.Join(",", cards));
            var failed = new List<string>();
            foreach (var id in cards)
            {
                int Total(params string[] relics)
                {
                    NewBattle(relics);
                    var enemy = Enemy();
                    enemy.Statuses.Apply(StatusType.Burn, 1, _ctx);
                    var other = Summon("RD15_C_NEC_SM01");
                    if (id == "RD15_C_NEC_NM13")
                        Assert.AreEqual(PlayResult.Ok, Play(new CardPlay { Card = InHand(id), Sacrifices = new[] { other } }), id);
                    else Summon(id, id == "RD15_C_ELE_NM12" ? other : null);
                    return _ctx.Allies.Sum(a => a.Shield);
                }
                int plain = Total(), withRelic = Total(RelicIds.NormalIronShard);
                if (plain < 1 || withRelic != plain + 1) failed.Add($"{id}: {plain} → {withRelic}");
            }
            CollectionAssert.IsEmpty(failed);
        }

        [Test]
        public void B01_BurnTraitsOnTheSamePath_AreUnchanged()
        {
            NewBattle(RelicIds.NormalPoisonVial);
            var enemy = Enemy();
            var bat = Summon("RD15_C_ELE_NM08");
            var magma = Place("RD15_M_ELE_FS01");
            NextRound();
            enemy.Statuses.Remove(StatusType.Burn);
            Attack(bat, enemy);
            Assert.AreEqual(2, Burn(enemy), "불꽃 박쥐 Burn 2");
            Attack(magma, enemy);
            Assert.AreEqual((3, false), (Burn(enemy), VialUsed), "마그마 정령 Burn 1, 독안개 병과 무관");
        }

        [Test]
        public void B01_TheAppliedPoison_NamesTheMonsterAsItsActor()
        {
            var enemy = Enemy();
            var rat = Summon(PlagueRat);
            NextRound();
            Attack(rat, enemy);
            var applied = _sink.Batches.SelectMany(b => b.Events).Single(e => e.Kind == BattleEventKind.StatusChanged && (e.DetailCode ?? "").StartsWith("Poison"));
            Assert.AreEqual(BattleEventSource.Trigger, applied.Source);
            Assert.AreEqual(rat.EntityId, applied.ActorEntityId);
            Assert.AreEqual(1, applied.DeltaValue);
        }

        // ================= B-02 능력치 내역 · U-05 특성 한도 (화면이 읽는 값) =================

        private static string Parts(IEnumerable<StatPartView> parts) => string.Join(" ", parts.Select(p => p.Kind + ":" + p.Amount + (p.Rounds.HasValue ? "/" + p.Rounds : "")));

        [Test]
        public void B02_AttackAndDefenseParts_AddUpToTheValueTheCoreUses()
        {
            var rat = Summon("RD15_C_NEC_NM01");
            int atk = Catalog.Cards.Get("RD15_C_NEC_NM01").Atk, def = Catalog.Cards.Get("RD15_C_NEC_NM01").Def;
            void Is(string attack, string defense)
            {
                Assert.AreEqual((attack, defense), (Parts(_ctx.AttackParts(rat)), Parts(BattleContext.DefenseParts(rat))));
                Assert.AreEqual((_ctx.EffectiveAttack(rat), rat.EffectiveDefense), (_ctx.AttackParts(rat).Sum(p => p.Amount), BattleContext.DefenseParts(rat).Sum(p => p.Amount)));
            }
            Is("Base:" + atk, "Base:" + def);
            Judge(c => c.TryModifyAttack(rat, 2));
            Assert.IsTrue(_ctx.TryApplyTimedAttackBuff(rat, "EFF.A", 3, 1));
            Assert.IsTrue(_ctx.TryApplyTimedDefenseBuff(rat, "EFF.B", 1, 1));
            Is("Base:" + atk + " Combat:2 Timed:3/1", "Base:" + def + " Timed:1/1");
            NextRound();
            Is("Base:" + atk + " Combat:2", "Base:" + def);
            Judge(c => c.TryModifyAttack(rat, -3));
            Is("Base:" + atk + " Combat:-1", "Base:" + def);
            var enemy = Enemy(atk: 5);
            enemy.Fortify(2, 1);
            enemy.Attack.AdditiveModifier += 1;
            Assert.AreEqual(("Base:5 Combat:1", "Base:0 Combat:2"), (Parts(_ctx.AttackParts(enemy)), Parts(BattleContext.DefenseParts(enemy))));
        }

        [Test]
        public void B02_NodeBuffIsItsOwnPart_AndTheScreenGetsTheSameValues()
        {
            var start = Catalog.TryStartOfficialRun("EXEC03", 4401, "NEC", RunStartProfile.FromMeta(MetaSaveDTO.New()));
            Assert.IsTrue(start.Started);
            Assert.IsTrue(RunPersistentEffects.TryAcquireNodeBuff(start.Run, "NB.ALLY_ATK", new BattleRandom(1), out var buff, out _));
            // 얻은 노드에서는 아직 꺼져 있다 (RD-10 B02). 다음 노드로 옮겨 켠다.
            start.Run.StageIndex++;
            var session = BattleScreenSession.Open(start.Run, RunBattle.StartOfficial(start.Run, Catalog, "ENC.F1.N3", 100));
            _ctx = session.Context;
            var ally = Summon("RD15_C_NEC_NM01");
            var slot = session.Capture().Allies.Single(a => a.Occupied);
            int atk = Catalog.Cards.Get("RD15_C_NEC_NM01").Atk;
            Assert.AreEqual(("Base:" + atk + " NodeBuff:" + buff.Value, "NB.ALLY_ATK", atk + buff.Value), (Parts(slot.AtkParts), slot.AtkParts[1].DefinitionId, slot.Atk));
            Assert.AreEqual(slot.Atk, _ctx.EffectiveAttack(ally));
        }

        /// <summary>공식 EffectDef에서 한도가 있는 몬스터 특성 전부: 라운드, 개체 전투, 원본 카드 전투.</summary>
        private static readonly (string id, int round, int entity, int card)[] OfficialLimits =
        {
            ("EFF.MON.BEA.EV02", 0, 2, 0),
            ("EFF.MON.BEA.EV03", 1, 0, 0),
            ("EFF.MON.BEA.EV04", 1, 0, 0),
            ("EFF.MON.BEA.EV05", 0, 3, 0),
            ("EFF.MON.BEA.EV06", 0, 3, 0),
            ("EFF.MON.BEA.EV07.A", 0, 2, 0),
            ("EFF.MON.BEA.EV07.B", 1, 0, 0),
            ("EFF.MON.BEA.NM05", 1, 0, 0),
            ("EFF.MON.BEA.NM07", 1, 0, 0),
            ("EFF.MON.BEA.NM09", 0, 2, 0),
            ("EFF.MON.BEA.NM14", 1, 0, 0),
            ("EFF.MON.BEA.TP01", 0, 3, 0),
            ("EFF.MON.BEA.TP02", 0, 2, 0),
            ("EFF.MON.BEA.TP03.A", 0, 2, 0),
            ("EFF.MON.BEA.TP03.B", 1, 0, 0),
            ("EFF.MON.COM.G26", 0, 0, 2),
            ("EFF.MON.ELE.FS01.B", 1, 0, 0),
            ("EFF.MON.ELE.FS03", 1, 0, 0),
            ("EFF.MON.ELE.FS04", 2, 0, 0),
            ("EFF.MON.ELE.FS05", 0, 3, 0),
            ("EFF.MON.ELE.NM08", 1, 0, 0),
            ("EFF.MON.ELE.NM15", 1, 0, 0),
            ("EFF.MON.ELE.TP01.B", 1, 0, 0),
            ("EFF.MON.ELE.TP02.A", 2, 0, 3),
            ("EFF.MON.ELE.TP02.B", 0, 0, 3),
            ("EFF.MON.ELE.TP03.B", 0, 2, 0),
            ("EFF.MON.HOL.NM07", 0, 2, 0),
            ("EFF.MON.HOL.NM12", 1, 0, 0),
            ("EFF.MON.HOL.NM13", 1, 0, 0),
            ("EFF.MON.HOL.TP01.A", 0, 0, 1),
            ("EFF.MON.HOL.TP01.B", 0, 0, 3),
            ("EFF.MON.HOL.TP02.A", 0, 0, 1),
            ("EFF.MON.HOL.TP02.B", 0, 0, 3),
            ("EFF.MON.HOL.TP03.A", 0, 0, 2),
            ("EFF.MON.HOL.TP03.B", 1, 0, 3),
            ("EFF.MON.NEC.NM06", 1, 0, 0),
            ("EFF.MON.NEC.NM07", 1, 0, 0),
            ("EFF.MON.NEC.NM09", 1, 0, 0),
            ("EFF.MON.NEC.NM11", 1, 3, 0),
            ("EFF.MON.NEC.NM15", 1, 3, 0),
            ("EFF.MON.NEC.TK03", 1, 0, 0),
            ("EFF.MON.NEC.TP01.B", 1, 0, 0),
            ("EFF.MON.NEC.TP02.B", 0, 2, 0),
            ("EFF.MON.NEC.TP03.B", 0, 2, 0),
        };

        [Test]
        public void U05_EveryOfficialLimitedTrait_ShowsItsFullLimit_AndNoOtherTraitDoes()
        {
            var seen = new SortedDictionary<string, (int round, int entity, int card)>(StringComparer.Ordinal);
            foreach (string monster in Catalog.MonsterIdToRuntimeCardId.Keys.Append(PlagueSkeleton))
            {
                NewBattle();
                Enemy();
                var m = monster == PlagueSkeleton ? Place(monster) : MonsterFactory.FromCard(_ctx, _ctx.Cards.Get(Catalog.MonsterIdToRuntimeCardId[monster]), null);
                foreach (var effect in OfficialMonsterTraitRuntime.LimitsOf(_ctx, m).GroupBy(l => l.EffectId))
                {
                    int Of(TraitLimitScope scope) => effect.Where(l => l.Scope == scope).Select(l => { Assert.AreEqual(l.Max, l.Remaining, l.EffectId); return l.Max; }).SingleOrDefault();
                    seen[effect.Key] = (Of(TraitLimitScope.Round), Of(TraitLimitScope.Entity), Of(TraitLimitScope.OriginalCard));
                }
            }
            CollectionAssert.AreEqual(OfficialLimits.OrderBy(l => l.id, StringComparer.Ordinal).Select(l => l.id + " " + l.round + " " + l.entity + " " + l.card),
                seen.Select(l => l.Key + " " + l.Value.round + " " + l.Value.entity + " " + l.Value.card));
        }

        /// <summary>턴 시작 특성까지 도는 진짜 턴 넘김.</summary>
        private void NextTurn() { _ctx.EndTurn(); _ctx.StartPlayerTurn(); }

        private string Limits(RuntimeMonster m) => string.Join(" ", OfficialMonsterTraitRuntime.LimitsOf(_ctx, m).Select(l => l.Scope + ":" + l.Remaining + "/" + l.Max));

        [TestCase(Viper)]
        [TestCase(PlagueSkeleton)]
        public void U05_RoundLimit_IsSpentByTheTrigger_AndRefillsNextRound(string id)
        {
            var enemy = Enemy();
            var m = Attacker(id);
            NextRound();
            Assert.AreEqual("Round:1/1", Limits(m));
            Attack(m, enemy);
            Assert.AreEqual("Round:0/1", Limits(m));
            NextRound();
            Assert.AreEqual("Round:1/1", Limits(m));
        }

        /// <summary>원본 카드 한도는 같은 카드의 새 개체가 이어받고, 개체 한도는 새 개체에서 다시 찬다. 다른 카드와 섞이지 않는다.</summary>
        [TestCase("RD15_C_G26", "OriginalCard", 2, "OriginalCard:1/2")]
        [TestCase("RD15_C_ELE_FS05", "Entity", 3, "Entity:3/3")]
        public void U05_OriginalCardLimit_FollowsTheCard_EntityLimitDoesNot(string id, string scope, int max, string again)
        {
            var def = _ctx.Cards.Get(id);
            var card = def.CreateCard(_ctx.Player.Deck.NextInstanceId());
            RuntimeMonster Put(RuntimeCard from, SlotPosition at)
            {
                var m = MonsterFactory.FromCard(_ctx, def, from);
                Assert.AreEqual(SummonResult.Placed, _ctx.Field.TrySummonAlly(m, at, _ctx));
                _ctx.Queue.Process();
                return m;
            }
            Enemy();
            var first = Put(card, SlotPosition.Front);
            Summon("RD15_C_NEC_NM01"); // G26은 다른 아군이 있어야 발동한다.
            Assert.AreEqual(scope + ":" + max + "/" + max, Limits(first));
            NextTurn();
            Assert.AreEqual(scope + ":" + (max - 1) + "/" + max, Limits(first), "턴 시작에 한 번 발동");
            Assert.AreEqual(scope + ":" + max + "/" + max, Limits(Put(def.CreateCard(_ctx.Player.Deck.NextInstanceId()), SlotPosition.Back)), "다른 카드");
            Kill(first);
            Assert.AreEqual(again, Limits(Put(card, SlotPosition.Front)), "같은 카드의 새 개체");
        }

        /// <summary>진화 전후가 함께 세는 한도 (RD-15 BEA TP02: 진화 전 2회, 합쳐 3회).</summary>
        [Test]
        public void U05_SharedEvolutionLimit_KeepsTheCountThroughEvolution()
        {
            Enemy();
            var m = Summon("RD15_C_BEA_TP02");
            string before = m.DataId;
            var shown = new List<string> { Limits(m) };
            for (int round = 0; round < 6; round++) { NextTurn(); shown.Add((m.DataId == before ? "" : "진화 ") + Limits(m)); }
            Assert.AreEqual("Entity:2/2", shown[0]);
            Assert.AreEqual("Entity:1/2", shown[1]);
            Assert.AreEqual("진화 Entity:0/3", shown[6]);
            int evolved = shown.FindIndex(t => t.StartsWith("진화", StringComparison.Ordinal));
            Assert.AreEqual("진화 Entity:" + (3 - Math.Min(evolved, 3)) + "/3", shown[evolved], string.Join(", ", shown));
        }

        [Test]
        public void U05_ElementTransform_ShowsTheNewFormsLimit()
        {
            var m = Summon(Seedling);
            Assert.AreEqual("", Limits(m));
            Assert.AreEqual(PlayResult.Ok, ImbueOn(m, ElementKind.Earth));
            CollectionAssert.AreEqual(OfficialMonsterTraitRuntime.LimitsOf(_ctx, Summon(Earth)).Select(l => l.EffectId + l.Max), OfficialMonsterTraitRuntime.LimitsOf(_ctx, m).Select(l => l.EffectId + l.Max));
        }

        [Test]
        public void U01_StatusAmounts_SayWhetherTheyAreRoundsOrStacks()
        {
            var session = OfficialBattleFixture.Open("ENC.F1.N3", "NEC");
            foreach (StatusType type in new[] { StatusType.Burn, StatusType.Poison, StatusType.Weak, StatusType.Vulnerable, StatusType.Bind, StatusType.Stun })
                session.Context.Player.Statuses.Apply(type, 2, session.Context);
            Assert.AreEqual("STATUS_BURN STATUS_POISON STATUS_WEAK라운드 STATUS_VULNERABLE라운드 STATUS_BIND라운드 STATUS_STUN라운드",
                string.Join(" ", session.Capture().PlayerStatuses.Select(s => s.OfficialId + (s.InRounds ? "라운드" : ""))));
        }

        [Test]
        public void B02_KeyNumbers_StayLargeNextToTheArrow()
        {
            StringAssert.Contains("ATK </noparse><size=28>12</size>", UiKeyNumbers.Mark("ATK 12↑ DEF 5↓"));
            StringAssert.Contains("ATK </noparse><size=28>6</size>", UiKeyNumbers.Mark("ATK 6↑ (기본 4, 이번 전투 +2)"));
        }
    }
}
