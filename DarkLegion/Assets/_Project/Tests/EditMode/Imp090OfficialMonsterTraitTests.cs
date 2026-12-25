using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-090 (#356) 공식 몬스터 특성 등록·실행 엔진과 NEC 17·ELE 24·COM 4 = 45종 (`RD-18` §6.3·6.5·6.11·6.17, `RD-15` R3-B·R3-C).
    /// 몬스터 카드 정의는 실제 CatalogStaging `AllyMonsterDef`·`CardDef` 행과 <see cref="OfficialMonsterTraits"/> 묶기 API로 만들고,
    /// 실행은 기존 CardPlay·공격·융합·희생·턴 시작 경로로만 한다. 공식 전체 카탈로그(IMP-044) 없이 staging 행과 집중 fixture로 검증한다.
    /// </summary>
    [Category("IMP_090")]
    public class Imp090OfficialMonsterTraitTests
    {
        private const string Plain = "IMP090_PLAIN";
        private const string MatA = "IMP090_MAT_A";
        private const string MatB = "IMP090_MAT_B";
        private const string FuseCard = "IMP090_FUSE";
        private const string NecSacNm12 = "RD15_C_NEC_NM12";
        private const string NecSacNm13 = "RD15_C_NEC_NM13";
        private const string NecSacTp03 = "RD15_C_NEC_TP03";

        private static readonly string[] FusionResults =
            { "RD15_M_ELE_FS01", "RD15_M_ELE_FS02", "RD15_M_ELE_FS03", "RD15_M_ELE_FS04", "RD15_M_ELE_FS05", "RD15_M_ELE_FS06", "RD15_M_ELE_FS07" };

        private BattleContext _ctx;
        private RecordingSink _sink;

        [SetUp]
        public void SetUp() => _ctx = NewBattle(90, out _sink);

        // ---------- fixture ----------

        private static DataRow Row(string table, string id) => Imp088OfficialData.Row(table, id);

        private static IEnumerable<DataRow> MonsterRows() => Imp088OfficialData.Rows(SchemaTableNames.AllyMonsterDef);

        private static IReadOnlyList<string> TraitIdsOf(DataRow monster)
        {
            string single = OfficialRows.OptionalString(monster, "effectId");
            if (single != null) return new[] { single };
            return (OfficialRows.List(monster, "effectIds") ?? Array.Empty<object>()).Select(x => (string)x).ToList();
        }

        /// <summary>IMP-090 배정 특성을 가진 staging 몬스터 행 (토큰 제외).</summary>
        private static List<DataRow> TraitMonsters() =>
            MonsterRows().Where(r => r.Str("kind") != "Token" && TraitIdsOf(r).Any(OfficialMonsterTraits.AssignedEffectIds.Contains)).ToList();

        private static string ClassOf(DataRow row)
        {
            string cls = row.Str("classId");
            return cls.StartsWith("CLASS.", StringComparison.Ordinal) ? cls.Substring(6) : cls;
        }

        private static CardDefinition MonsterCard(DataRow monster, string cardId = null, DataRow card = null)
        {
            var def = new CardDefinition
            {
                Id = cardId ?? monster.Str("id"), Class = ClassOf(monster), Type = CardType.Monster, Cost = 1,
                Hp = OfficialRows.PositiveInt(monster, SchemaTableNames.AllyMonsterDef, "hp"),
                Atk = OfficialRows.NonNegativeInt(monster, SchemaTableNames.AllyMonsterDef, "atk"),
                Def = OfficialRows.NonNegativeInt(monster, SchemaTableNames.AllyMonsterDef, "def")
            };
            var bundle = OfficialMonsterTraits.Bind(monster, Row);
            if (card != null)
            {
                bundle = bundle.WithCard(card, Row);
                def.SacrificeMin = OfficialRows.NonNegativeInt(card, SchemaTableNames.CardDef, "sacrificeMin");
                def.SacrificeMax = OfficialRows.NonNegativeInt(card, SchemaTableNames.CardDef, "sacrificeMax");
            }
            OfficialMonsterTraits.AttachTo(def, bundle);
            return def;
        }

        private BattleContext NewBattle(int seed, out RecordingSink sink)
        {
            var ctx = new BattleContext(seed) { Cards = StageOneCards.Create() };
            foreach (var m in TraitMonsters()) ctx.Cards.Add(MonsterCard(m));
            foreach (string cardId in new[] { NecSacNm12, NecSacNm13, NecSacTp03 })
            {
                var card = Row(SchemaTableNames.CardDef, cardId);
                ctx.Cards.Add(MonsterCard(Row(SchemaTableNames.AllyMonsterDef, card.Str("monsterId")), cardId, card));
            }
            ctx.Cards.Add(new CardDefinition { Id = Plain, Class = "NEC", Type = CardType.Monster, Cost = 1, Hp = 6, Atk = 1, Def = 0 });
            ctx.Cards.Add(new CardDefinition { Id = MatA, Class = "ELE", Type = CardType.Monster, Cost = 1, Hp = 6, Atk = 1, Def = 0 });
            ctx.Cards.Add(new CardDefinition { Id = MatB, Class = "ELE", Type = CardType.Monster, Cost = 1, Hp = 6, Atk = 1, Def = 0 });
            ctx.Fusion = new FusionCatalog();
            foreach (string result in FusionResults) ctx.Fusion.AddFixed("R_" + result, MatA, MatB, result);
            ctx.Fusion.AddFixed("R_NM09", MatA, "RD15_M_ELE_NM09", "RD15_M_ELE_FS02");
            ctx.Cards.Add(new CardDefinition { Id = FuseCard, Class = "ELE", Type = CardType.Skill, Cost = 1,
                FusionRecipeIds = FusionResults.Select(r => "R_" + r).Concat(new[] { "R_NM09" }).ToList() });
            ctx.Player = new RuntimePlayer("P", 80, new RuntimeDeck(new RuntimeCard[0], ctx.Random));
            ctx.BeginTurn();
            ctx.Player.ResetCrystalForTurn();
            sink = new RecordingSink();
            ctx.Events.Sink = sink;
            return ctx;
        }

        private RuntimeCard NewCard(string cardId)
        {
            var card = _ctx.Cards.Get(cardId).CreateCard(_ctx.Player.Deck.NextInstanceId(), false);
            card.IsFromRunDeck = true;
            return card;
        }

        private RuntimeCard InHand(string cardId)
        {
            var card = NewCard(cardId);
            Assert.IsTrue(_ctx.Player.Deck.AddToHand(card), cardId);
            return card;
        }

        private PlayResult PlayCard(RuntimeCard card, RuntimeUnit target = null, SlotPosition? pos = null, IReadOnlyList<RuntimeMonster> sacrifices = null)
        {
            _ctx.Player.CurrentCrystal += card.Cost;
            return _ctx.PlayCard(new CardPlay { Card = card, Target = target, Position = pos, Sacrifices = sacrifices });
        }

        private RuntimeMonster Summon(string cardId, RuntimeUnit target = null, SlotPosition? pos = null)
        {
            int before = _ctx.Allies.Count;
            Assert.AreEqual(PlayResult.Ok, PlayCard(InHand(cardId), target, pos), cardId);
            return _ctx.Allies.Where(a => a.DataId == cardId).OrderByDescending(a => a.EntityId.Value.Sequence).First();
        }

        private RuntimeEnemy Enemy(string name, SlotPosition pos, int hp = 30, int def = 0, bool boss = false, int atk = 1)
        {
            var enemy = new RuntimeEnemy(name, "ENE_TEST", hp, atk, def, boss);
            Assert.IsTrue(boss ? _ctx.Field.PlaceBoss(enemy, _ctx) : _ctx.Field.PlaceEnemy(enemy, pos, _ctx));
            return enemy;
        }

        private void NextRound()
        {
            _ctx.EndTurn();
            _ctx.BeginTurn();
            _ctx.Player.ResetCrystalForTurn();
        }

        /// <summary>플레이어 턴 시작 시스템 단계 (`TurnFlow.ApplyPlayerTurnStart`, 기존 몬스터 턴 시작 효과 뒤 특성).</summary>
        private void TurnStart()
        {
            _ctx.EndTurn();
            _ctx.RunSystemPhase("PlayerTurnStart", TurnFlow.ApplyPlayerTurnStart);
        }

        private void Kill(RuntimeUnit unit, RuntimeUnit source = null) =>
            _ctx.ExecuteJudgment(new JudgmentInputRecord("Kill", unit.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction { Source = source ?? _ctx.Player, Target = unit, BaseDamage = 999, IgnoreDefense = true, IgnoreShield = true }),
                JudgmentInputKind.System);

        private void EnemyHit(RuntimeEnemy enemy, RuntimeUnit ally, int damage = 1) =>
            _ctx.ExecuteJudgment(new JudgmentInputRecord("EnemyHit"), c => c.Queue.EnqueueMain(new DamageAction
            {
                Source = enemy, Target = ally, BaseDamage = damage, IsAttack = true, IsDirectAttack = true, EventSource = BattleEventSource.DirectAttack
            }), JudgmentInputKind.System);

        private void Attack(RuntimeMonster ally, RuntimeEnemy enemy) => Assert.IsTrue(_ctx.TryAttack(ally, enemy).Accepted, ally.DataId + " 공격");

        private void Sacrifice(RuntimeMonster m) => SacrificeTestSupport.SacrificeByEffect(_ctx, m);

        private PlayResult FieldFuse(string result, RuntimeEnemy target, params RuntimeMonster[] materials) =>
            _ctx.PlayCard(new CardPlay
            {
                Card = WithCrystal(InHand(FuseCard)), Target = target,
                Fusion = new FusionRequest { Mode = FusionMode.Field, RecipeId = "R_" + result, FieldMaterials = materials }
            });

        private RuntimeCard WithCrystal(RuntimeCard card)
        {
            _ctx.Player.CurrentCrystal += card.Cost;
            return card;
        }

        private RuntimeMonster FuseOnField(string result, RuntimeEnemy target = null)
        {
            var a = Summon(MatA);
            var b = Summon(MatB);
            Assert.AreEqual(PlayResult.Ok, FieldFuse(result, target, a, b), result);
            return _ctx.Allies.Single(x => x.IsFusionResult && x.DataId == result && !x.IsDead);
        }

        private static int Burn(RuntimeUnit u) => u.Statuses.Stacks(StatusType.Burn);
        private static int Poison(RuntimeUnit u) => u.Statuses.Stacks(StatusType.Poison);
        private static int Shield(RuntimeUnit u) => u.Statuses.Stacks(StatusType.Shield);

        private bool Diagnosed(string text) => _sink.Batches.SelectMany(b => b.Events).Any(e => (e.DetailCode ?? "").Contains(text));

        private int CardUses(RuntimeCard card, string effectId) =>
            _ctx.MonsterTraitLedger.OriginalCard.TryGetValue(("C" + card.InstanceId, effectId), out int n) ? n : 0;

        private int TokenCount(string tokenId) => _ctx.Allies.Count(a => a.IsToken && a.DataId == tokenId && !a.IsDead);

        // ================= TEST-01 추적·등록 =================

        [Test]
        public void Test01_Trace_45AssignedEffects_MatchRd18Owner()
        {
            Assert.AreEqual(45, OfficialMonsterTraits.AssignedEffectIds.Count);
            CollectionAssert.DoesNotContain(OfficialMonsterTraits.AssignedEffectIds, "EFF.MON.NEC.TK03", "TK03은 IMP-082");
            string doc = File.ReadAllText(Path.Combine(Imp082OfficialData.RepoRoot(), "docs", "redesign", "RD-18_데이터_구조_및_검증_설계.md"));
            var owners = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (Match m in Regex.Matches(doc, @"^\| `(EFF\.[^`]+)` \| ([A-D]) \| [^|]+\| [^|]+\| [^|]+\| ([^|]+) \|", RegexOptions.Multiline))
                owners[m.Groups[1].Value] = m.Groups[3].Value.Trim();
            CollectionAssert.AreEquivalent(OfficialMonsterTraits.AssignedEffectIds, owners.Where(kv => kv.Value == "IMP-090").Select(kv => kv.Key),
                "RD-18 §6.17 주 구현 IMP-090 = 정확히 45종");
            Assert.AreNotEqual("IMP-090", owners["EFF.MON.NEC.TK03"], "TK03은 기존 실행기(IMP-082) 소유");
        }

        [Test]
        public void Test01_Bind_AllStagingRows_ArrayOrder_CoverAll45()
        {
            var covered = new List<string>();
            foreach (var monster in TraitMonsters())
            {
                var bundle = OfficialMonsterTraits.Bind(monster, Row);
                CollectionAssert.AreEqual(TraitIdsOf(monster), bundle.Traits.Select(t => t.EffectId), monster.Str("id") + " 배열 순서");
                Assert.IsTrue(bundle.Traits.All(t => t.WorkId == "IMP-090" && t.Extension == null));
                covered.AddRange(bundle.Traits.Select(t => t.EffectId));
            }
            foreach (string cardId in new[] { NecSacNm12, NecSacNm13, NecSacTp03 })
            {
                var card = Row(SchemaTableNames.CardDef, cardId);
                var bundle = OfficialMonsterTraits.Bind(Row(SchemaTableNames.AllyMonsterDef, card.Str("monsterId")), Row).WithCard(card, Row);
                Assert.IsTrue(bundle.CardFollowUps.All(t => t.Trigger == OfficialTraitTrigger.SacrificeSucceeded), cardId);
                covered.AddRange(bundle.CardFollowUps.Select(t => t.EffectId));
            }
            CollectionAssert.AreEquivalent(OfficialMonsterTraits.AssignedEffectIds, covered, "staging 행으로 45종 모두 묶임, 중복 없음");

            // 트리거 11종이 모두 쓰인다 (NEC.NM09 `AfterOtherAllyDied`는 OtherAllyDied 시점).
            var traits = covered.Select(id => OfficialMonsterTrait.FromRow(Row(SchemaTableNames.EffectDef, id), Row)).ToList();
            CollectionAssert.AreEquivalent(new[]
            {
                OfficialTraitTrigger.OnSummon, OfficialTraitTrigger.AfterDirectAttack, OfficialTraitTrigger.OnAttack,
                OfficialTraitTrigger.AfterDirectAttackReceived, OfficialTraitTrigger.OnDeath, OfficialTraitTrigger.OtherAllyDied,
                OfficialTraitTrigger.OnKill, OfficialTraitTrigger.PlayerTurnStart, OfficialTraitTrigger.SacrificeSucceeded,
                OfficialTraitTrigger.OtherAllySacrificed, OfficialTraitTrigger.FusionResultPlaced
            }, traits.Select(t => t.Trigger).Distinct());
            var nm09 = traits.Single(t => t.EffectId == "EFF.MON.NEC.NM09");
            Assert.AreEqual(("AfterOtherAllyDied", OfficialTraitTrigger.OtherAllyDied), (nm09.RawTrigger, nm09.Trigger));
        }

        [Test]
        public void Test01_Bind_FailClosed_NoLegacyFallback()
        {
            void Rejects(Func<object> bind, string because) =>
                Assert.Throws<OfficialCombatDataException>(() => bind(), because);
            var tp01 = Row(SchemaTableNames.AllyMonsterDef, "RD15_M_ELE_TP01");
            var nm05 = Row(SchemaTableNames.EffectDef, "EFF.MON.NEC.NM05");
            Rejects(() => OfficialMonsterTraits.Bind(Row(SchemaTableNames.AllyMonsterDef, "RD15_M_NEC_TK03"), Row), "토큰은 IMP-082 정의");
            Rejects(() => OfficialMonsterTraits.Bind(Imp088OfficialData.With(tp01, ("effectIds", "[\"EFF.MON.ELE.TP01.A\",\"EFF.MON.ELE.TP01.A\"]")), Row), "중복 특성");
            Rejects(() => OfficialMonsterTraits.Bind(Imp088OfficialData.With(tp01, ("effectId", "EFF.MON.ELE.TP01.A")), Row), "effectId·effectIds 동시");
            Rejects(() => OfficialMonsterTraits.Bind(Imp088OfficialData.With(tp01, ("effectIds", "[\"EFF.MON.NEC.NM12\"]")), Row), "희생 후속은 카드 수준");
            Rejects(() => OfficialMonsterTraits.Bind(Imp088OfficialData.With(tp01, ("effectIds", "[\"EFF.MON.NEC.TK03\"]")), Row), "TK03 = IMP-090 배정 아님");
            var bea = MonsterRows().First(r => TraitIdsOf(r).Any(id => id.StartsWith("EFF.MON.BEA.", StringComparison.Ordinal)));
            Rejects(() => OfficialMonsterTraits.Bind(bea, Row), "IMP-091 특성은 확장이 없으면 거부");
            Rejects(() => OfficialMonsterTrait.FromRow(Imp088OfficialData.With(nm05, ("triggerEvent", "OnHeal")), Row), "미지원 트리거");
            Rejects(() => OfficialMonsterTrait.FromRow(Imp088OfficialData.With(nm05, ("targetScope", "AllAllies")), Row), "미지원 대상");
            Rejects(() => OfficialMonsterTrait.FromRow(Imp088OfficialData.With(nm05, ("kind", "Heal")), Row), "미지원 kind");
            Rejects(() => OfficialMonsterTrait.FromRow(Imp088OfficialData.With(nm05, ("limitScope", "Round"), ("limitCount", 1)), Row), "한도에는 성공 규칙 필요");
            Rejects(() => OfficialMonsterTrait.FromRow(Imp088OfficialData.With(Row(SchemaTableNames.EffectDef, "EFF.MON.ELE.NM08"), ("sourceFilter", null)), Row),
                "직접 공격 후는 TK03 형태만");
            var nm12 = Row(SchemaTableNames.CardDef, NecSacNm12);
            var nm12Monster = Row(SchemaTableNames.AllyMonsterDef, "RD15_M_NEC_NM12");
            Rejects(() => OfficialMonsterTraits.Bind(nm12Monster, Row).WithCard(Imp088OfficialData.With(nm12, ("effectIds", "[\"EFF.MON.NEC.NM12\"]")), Row), "Sacrifice 선행");
            Rejects(() => OfficialMonsterTraits.Bind(tp01, Row).WithCard(nm12, Row), "다른 몬스터의 카드");
            // 다른 공식 실행 정의를 가진 카드에는 붙일 수 없다 (IMP-088·089 카드와 이중 실행 없음).
            var skill = Imp088OfficialData.Card("RD15_C_G02");
            Rejects(() => { OfficialMonsterTraits.AttachTo(skill, OfficialMonsterTraits.Bind(tp01, Row)); return null; }, "스킬 카드");
        }

        [Test]
        public void Test01_Registration_OncePerEntity_DeclaresTraits_NoDuplicateSubscription()
        {
            int before = _ctx.Triggers.ActiveSubscriptionCount;
            var lich = Summon("RD15_M_NEC_TP01");
            Assert.AreEqual(before + 2, _ctx.Triggers.ActiveSubscriptionCount, "OnSummon·OtherAllySacrificed 구독 각 1");
            OfficialMonsterTraitRuntime.OnPlaced(_ctx, lich);
            Assert.AreEqual(before + 2, _ctx.Triggers.ActiveSubscriptionCount, "같은 개체 재등록 없음");
            CollectionAssert.AreEquivalent(new[] { "EFF.MON.NEC.TP01.A", "EFF.MON.NEC.TP01.B" }, lich.OfficialDeclaredTraits);
            Assert.IsFalse(OfficialCardRuntime.IsTraitless(_ctx, lich), "특성 개체는 무특성 아님 (BLOOD_MARK 판정 일치)");

            var priest = Summon(NecSacNm12);
            Assert.IsEmpty(priest.OfficialDeclaredTraits, "카드 수준 희생 후속은 몬스터 특성이 아니다 (IMP-088 카드/특성 분리)");
            Assert.IsTrue(OfficialCardRuntime.IsTraitless(_ctx, priest));
            Assert.IsNull(priest.OfficialAttackTrait);
        }

        // ================= TEST-02 트리거 시점·순서 =================

        [Test]
        public void Test02_OnSummon_EnemyOne_NecNm05_EleNm07_Nm10_Nm13_Fs01A()
        {
            var e1 = Enemy("E1", SlotPosition.Front);
            var e2 = Enemy("E2", SlotPosition.Middle);
            Summon("RD15_M_NEC_NM05", e2);
            Assert.AreEqual((0, 1), (Poison(e1), Poison(e2)), "NEC.NM05 지정 적 Poison 1");
            Summon("RD15_M_ELE_NM07", e1);
            Assert.AreEqual(1, e1.Statuses.Stacks(StatusType.Weak), "ELE.NM07 지정 적 Weak 1");
            Summon("RD15_M_ELE_NM10", e1);
            Assert.AreEqual(1, Burn(e1), "ELE.NM10 Burn 1");
            Summon("RD15_M_ELE_NM13", e2);
            Assert.AreEqual(2, Burn(e2), "ELE.NM13 Burn 2");
            Kill(_ctx.Allies.First(a => !a.IsDead));
            Summon("RD15_M_ELE_FS01", e2);
            Assert.AreEqual(5, Burn(e2), "ELE.FS01.A 손패 결과 카드 실제 소환 Burn 3");
        }

        [Test]
        public void Test02_OnSummon_EnemyOne_RequiresPreselectedEnemy_RejectedWithoutChange()
        {
            var e1 = Enemy("E1", SlotPosition.Front);
            var ally = Summon(Plain);
            int allies = _ctx.Allies.Count, crystal;
            var card = InHand("RD15_M_NEC_NM05");
            _ctx.Player.CurrentCrystal += card.Cost;
            crystal = _ctx.Player.CurrentCrystal;
            Assert.AreEqual(PlayResult.InvalidTarget, _ctx.PlayCard(new CardPlay { Card = card }), "적 미지정");
            Assert.AreEqual(PlayResult.InvalidTarget, _ctx.PlayCard(new CardPlay { Card = card, Target = ally }), "아군 지정");
            Assert.AreEqual((allies, crystal, CardZone.Hand, 0), (_ctx.Allies.Count, _ctx.Player.CurrentCrystal, card.Zone, Poison(e1)), "거부 무변화");
            Assert.AreEqual(PlayResult.InvalidTarget, PlayCard(InHand(Plain), e1), "특성 없는 몬스터는 적 대상 거부 유지");
        }

        [Test]
        public void Test02_OnSummon_SelfAndAllyShields_EleNm06_Nm12_Tp03A_Fs02_Fs06_Nm11()
        {
            var e1 = Enemy("E1", SlotPosition.Front);
            var nm06 = Summon("RD15_M_ELE_NM06");
            Assert.AreEqual(2, Shield(nm06), "ELE.NM06 자기 Shield 2");
            var nm12 = Summon("RD15_M_ELE_NM12", nm06);
            Assert.AreEqual((5, 0), (Shield(nm06), Shield(nm12)), "ELE.NM12 지정한 다른 아군 Shield 3");
            Assert.AreEqual(PlayResult.Ok, PlayCard(InHand("RD15_M_ELE_NM12")), "다른 아군 선택은 선택 사항");
            Kill(_ctx.Allies.Last());
            Kill(nm12);
            var nm11 = Summon("RD15_M_ELE_NM11");
            Assert.AreEqual(0, Shield(nm11), "ELE.NM11 Burn 적 없음 → 미발동");
            Assert.IsTrue(Diagnosed("TraitSkipped:EFF.MON.ELE.NM11:NoBurnedEnemy"));
            e1.Statuses.Apply(StatusType.Burn, 1, _ctx);
            Kill(nm11);
            Assert.AreEqual(3, Shield(Summon("RD15_M_ELE_NM11")), "ELE.NM11 Burn 적 존재 → Shield 3");
            Kill(nm06);
            Kill(_ctx.Allies.Single(a => a.DataId == "RD15_M_ELE_NM11" && !a.IsDead));
            var tp03 = Summon("RD15_M_ELE_TP03");
            Assert.AreEqual(5, Shield(tp03), "ELE.TP03.A 소환 시 Shield 5");
            var fs02 = Summon("RD15_M_ELE_FS02");
            Assert.AreEqual(5, Shield(fs02), "ELE.FS02 소환 시 Shield 5");
            var fs06 = Summon("RD15_M_ELE_FS06");
            Assert.AreEqual((8, 8, 0), (Shield(tp03), Shield(fs02), Shield(fs06)), "ELE.FS06 다른 아군 전체 Shield 3, 자기 제외");
        }

        [Test]
        public void Test02_OnSummon_AllEnemyMonsters_AndArrayOrder_EleTp01A_NecTp01A()
        {
            var boss = Enemy("BOSS", SlotPosition.Front, hp: 80, boss: true);
            var e1 = Enemy("E1", SlotPosition.Front);
            var e2 = Enemy("E2", SlotPosition.Middle);
            Summon("RD15_M_ELE_TP01");
            Assert.AreEqual((3, 3, 0), (Burn(e1), Burn(e2), Burn(boss)), "ELE.TP01.A 적 몬스터 전체 Burn 3, 보스 본체 제외");
            Summon("RD15_M_NEC_TP01");
            Assert.AreEqual((1, 1, 0), (Poison(e1), Poison(e2), Poison(boss)), "NEC.TP01.A 적 몬스터 전체 Poison 1 (IMP-109 UD-01 A)");
            var traits = _ctx.Cards.Get("RD15_M_ELE_TP01").OfficialMonsterTraits.Traits;
            CollectionAssert.AreEqual(new[] { "EFF.MON.ELE.TP01.A", "EFF.MON.ELE.TP01.B" }, traits.Select(t => t.EffectId), "같은 정의 배열 순서");
        }

        [Test]
        public void Test02_OnSummon_Tokens_NecNm14_Tp02A_SlotLimited()
        {
            Summon("RD15_M_NEC_NM14");
            Assert.AreEqual(1, TokenCount("RD15_M_NEC_TK01"), "NEC.NM14 해골 토큰 1기");
            Summon("RD15_M_NEC_TP02");
            Assert.AreEqual(2, TokenCount("RD15_M_NEC_TK01"), "NEC.TP02.A 최대 2기 → 빈 슬롯 1 → 1기");
            Assert.AreEqual(BattleField.AllySlotCount, _ctx.Allies.Count(a => !a.IsDead));
        }

        [Test]
        public void Test02_ReviveIsNotSummon_NewEntityRegistersFreshTraits()
        {
            var nm06 = Summon("RD15_M_ELE_NM06");
            var card = nm06.SourceCard;
            Kill(nm06);
            Assert.AreEqual(CardZone.DiscardPile, card.Zone);
            int subs = _ctx.Triggers.ActiveSubscriptionCount;
            _ctx.ExecuteJudgment(new JudgmentInputRecord("Revive"), c => c.Queue.EnqueueMain(new ReviveAction { Card = card, ExpectedMark = card.DeathMark }),
                JudgmentInputKind.System);
            var revived = _ctx.Allies.Single(a => a.DataId == "RD15_M_ELE_NM06" && !a.IsDead);
            Assert.AreNotSame(nm06, revived);
            Assert.AreEqual(0, Shield(revived), "부활은 소환이 아니다 → OnSummon 미발동");
            Assert.AreEqual(subs + 1, _ctx.Triggers.ActiveSubscriptionCount, "새 개체의 구독 1회 등록");
        }

        [Test]
        public void Test02_AfterDirectAttack_Tk03Form_NecNm06_Nm07_EleNm08_Fs01B()
        {
            var e1 = Enemy("E1", SlotPosition.Front, hp: 60);
            var rat = Summon("RD15_M_NEC_NM06");
            var knight = Summon("RD15_M_NEC_NM07");
            var bat = Summon("RD15_M_ELE_NM08");
            var magma = Summon("RD15_M_ELE_FS01", e1);
            foreach (var m in new[] { rat, knight, bat, magma })
                Assert.AreEqual(m.OfficialTraitState.Bundle.Traits.Single(t => t.Trigger == OfficialTraitTrigger.AfterDirectAttack).EffectId,
                    m.OfficialAttackTrait?.EffectId, m.DataId + " TK03 실행 형태 재사용");
            NextRound();
            int burn0 = Burn(e1);
            Attack(rat, e1);
            Attack(knight, e1);
            Assert.AreEqual(2, Poison(e1), "NEC.NM06·NM07 각 Poison 1");
            Attack(bat, e1);
            Assert.AreEqual(burn0 + 2, Burn(e1), "ELE.NM08 Burn 2");
            Attack(magma, e1);
            Assert.AreEqual(burn0 + 3, Burn(e1), "ELE.FS01.B Burn 1");
            bat.BonusAttacksThisTurn++;
            Attack(bat, e1);
            Assert.AreEqual(burn0 + 3, Burn(e1), "라운드당 1회");
            NextRound();
            var dying = Enemy("E2", SlotPosition.Middle, hp: 1);
            Attack(rat, dying);
            Assert.AreEqual(0, Poison(dying), "사망한 상대 제외");
        }

        [Test]
        public void Test02_OnAttack_EleNm05_DirectOnly()
        {
            var e1 = Enemy("E1", SlotPosition.Front, hp: 60);
            var spirit = Summon("RD15_M_ELE_NM05");
            NextRound();
            Attack(spirit, e1);
            Assert.AreEqual(1, Burn(e1), "ELE.NM05 공격 시 Burn 1");
            EnemyHit(e1, spirit);
            Assert.AreEqual(1, Burn(e1), "반격(B2)은 공격 시가 아니다");
            spirit.BonusAttacksThisTurn++;
            Attack(spirit, e1);
            Assert.AreEqual(2, Burn(e1), "한도 없음: 공격마다");
        }

        [Test]
        public void Test02_AfterDirectAttackReceived_EleFs04_Tp02A()
        {
            var e1 = Enemy("E1", SlotPosition.Front, hp: 60);
            var scale = Summon("RD15_M_ELE_FS04");
            var beast = Summon("RD15_M_ELE_TP02");
            EnemyHit(e1, scale);
            Assert.AreEqual(2, Burn(e1), "ELE.FS04 직접 피격 생존 → 공격자 Burn 2");
            EnemyHit(e1, beast);
            Assert.AreEqual(5, Burn(e1), "ELE.TP02.A Burn 3");
            EnemyHit(e1, scale);
            EnemyHit(e1, scale);
            Assert.AreEqual(7, Burn(e1), "FS04 라운드당 2회");
            _ctx.ExecuteJudgment(new JudgmentInputRecord("Area"), c => c.Queue.EnqueueMain(new DamageAction
                { Source = e1, Target = beast, BaseDamage = 1, IsAttack = true, IsArea = true }), JudgmentInputKind.System);
            Assert.AreEqual(7, Burn(e1), "광역은 직접 피격이 아니다");
            var killer = Enemy("E2", SlotPosition.Middle, hp: 60, atk: 99);
            EnemyHit(killer, beast, damage: 999);
            Assert.AreEqual(0, Burn(killer), "자기 사망 확정이면 미발동");
        }

        [Test]
        public void Test02_AfterDirectAttackReceived_AttackerDiesFromCounter_NoTrigger()
        {
            var weak = Enemy("E1", SlotPosition.Front, hp: 1);
            var scale = Summon("RD15_M_ELE_FS04");
            EnemyHit(weak, scale);
            Assert.IsTrue(weak.IsDead, "반격으로 공격자 사망");
            Assert.AreEqual(0, Burn(weak), "공격자 생존 조건 미충족");
            Assert.AreEqual(0, scale.OfficialTraitState.Count("EFF.MON.ELE.FS04").RoundCount, "한도 미소비");
        }

        [Test]
        public void Test02_OnDeath_EleNm09_EarliestAppearedEnemy_FusionRemovalDoesNotTrigger()
        {
            var boss = Enemy("BOSS", SlotPosition.Front, hp: 80, boss: true);
            var e1 = Enemy("E1", SlotPosition.Front);
            var slime = Summon("RD15_M_ELE_NM09");
            Kill(slime);
            Assert.AreEqual((2, 0), (Burn(boss), Burn(e1)), "ELE.NM09 사망 시 가장 먼저 등장한 유효 적 Burn 2 (보스 포함)");
            var a = Summon(MatA);
            var s2 = Summon("RD15_M_ELE_NM09");
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay
            {
                Card = WithCrystal(InHand(FuseCard)), Fusion = new FusionRequest { Mode = FusionMode.Field, RecipeId = "R_NM09", FieldMaterials = new[] { a, s2 } }
            }));
            Assert.AreEqual(2, Burn(boss), "융합 제거는 사망이 아니다 → 미발동");
        }

        [Test]
        public void Test02_OnDeath_Tokens_NecNm08_Nm10_UseReleasedSlot()
        {
            var keeper = Summon("RD15_M_NEC_NM08");
            Summon(Plain); Summon(Plain); Summon(Plain);
            Kill(keeper);
            Assert.AreEqual(1, TokenCount("RD15_M_NEC_TK02"), "NEC.NM08 만석에서도 사망으로 해제된 칸에 방어형 해골");
            var ghoul = _ctx.Allies.First(a => a.DataId == Plain && !a.IsDead);
            Kill(ghoul);
            var nm10 = Summon("RD15_M_NEC_NM10");
            Kill(nm10);
            Assert.AreEqual(1, TokenCount("RD15_M_NEC_TK01"), "NEC.NM10 해골 토큰");
            var tk = _ctx.Allies.Single(a => a.DataId == "RD15_M_NEC_TK01" && !a.IsDead);
            Assert.AreEqual(_ctx.Turn, tk.SpawnRound, "생성 라운드 기본 공격 금지 (일반 토큰 규칙)");
        }

        [Test]
        public void Test02_OtherAllyDied_NecNm09_Nm11_Nm15_TokenOnly()
        {
            var bearer = Summon("RD15_M_NEC_NM09");
            var wraith = Summon("RD15_M_NEC_NM11");
            var binder = Summon("RD15_M_NEC_NM15");
            int wraithAtk = wraith.Attack.FinalValue, binderAtk = binder.Attack.FinalValue;
            var p1 = Summon(Plain);
            Kill(p1);
            Assert.AreEqual(2, Shield(bearer), "NEC.NM09 다른 아군 사망 후 Shield 2");
            Assert.AreEqual(1, bearer.OfficialTraitState.Count("EFF.MON.NEC.NM09").CombatCount);
            Assert.AreEqual(wraithAtk + 1, wraith.Attack.FinalValue, "NEC.NM11 ATK +1");
            Assert.AreEqual(binderAtk, binder.Attack.FinalValue, "NEC.NM15 토큰 아님 → 미발동");
            var p2 = Summon(Plain);
            Kill(p2);
            Assert.AreEqual((2, wraithAtk + 1), (Shield(bearer), wraith.Attack.FinalValue), "라운드당 1회");
            NextRound();
            Kill(binder);
            Assert.AreEqual(wraithAtk + 2, wraith.Attack.FinalValue, "다음 라운드 다시 발동");
            Assert.AreEqual(2, bearer.OfficialTraitState.Count("EFF.MON.NEC.NM09").CombatCount, "NEC.NM09 다음 라운드 다시 발동");
        }

        [Test]
        public void Test02_OtherAllyDied_TokenOnly_NecNm15_AndEntityCombatLimit3()
        {
            var binder = Summon("RD15_M_NEC_NM15");
            int atk = binder.Attack.FinalValue;
            for (int round = 0; round < 4; round++)
            {
                var summoner = Summon("RD15_M_NEC_NM14");
                Kill(_ctx.Allies.First(a => a.IsToken && !a.IsDead));
                Kill(summoner);
                NextRound();
            }
            Assert.AreEqual(atk + 3, binder.Attack.FinalValue, "NEC.NM15 토큰 사망만, 개체당 전투 최대 3회");
            Assert.AreEqual(3, binder.OfficialTraitState.Count("EFF.MON.NEC.NM15").CombatCount);
        }

        [Test]
        public void Test02_OnKill_EleFs03_ExtraAttack_DirectOnly_NoChain()
        {
            var goblin = Summon("RD15_M_ELE_FS03");
            var e1 = Enemy("E1", SlotPosition.Front, hp: 1, atk: 0);
            var e2 = Enemy("E2", SlotPosition.Middle, hp: 1, atk: 0);
            var e3 = Enemy("E3", SlotPosition.Back, hp: 60, atk: 0);
            NextRound();
            Assert.AreEqual(1, goblin.RemainingAttacks);
            Attack(goblin, e1);
            Assert.AreEqual(1, goblin.RemainingAttacks, "ELE.FS03 직접 공격 처치 → 추가 공격 기회 1");
            Attack(goblin, e2);
            Assert.AreEqual(0, goblin.RemainingAttacks, "추가 공격의 처치는 연쇄하지 않음 (라운드 1회)");
            NextRound();
            Kill(e3, goblin);
            Assert.AreEqual(1, goblin.RemainingAttacks, "스킬·효과 피해 처치는 OwnDirectAttackDamage 아님");
        }

        [Test]
        public void Test02_PlayerTurnStart_ComG26_EleTp02B_Fs05_NecTp02B()
        {
            var guard = Summon("RD15_M_G26");
            var beast = Summon("RD15_M_ELE_TP02");
            var aurora = Summon("RD15_M_ELE_FS05");
            TurnStart();
            Assert.AreEqual(0, Shield(guard), "COM.G26 자기 제외");
            Assert.AreEqual(2 + 4, Shield(beast), "COM.G26 가장 이른 다른 생존 아군 Shield 2 + ELE.TP02.B 자기 Shield 4 (등장 순서)");
            Assert.AreEqual(3, Shield(aurora), "ELE.FS05 자기 Shield 3");
            Kill(aurora);
            Kill(guard);
            var lord = Summon("RD15_M_NEC_TP02");
            foreach (var t in _ctx.Allies.Where(a => a.IsToken && !a.IsDead).ToList()) Kill(t);
            TurnStart();
            Assert.AreEqual(1, TokenCount("RD15_M_NEC_TK01"), "NEC.TP02.B 턴 시작 빈 슬롯 해골 1");
            Assert.AreEqual(1, lord.OfficialTraitState.Count("EFF.MON.NEC.TP02.B").CombatCount, "TokenCreated 성공만 소비");
            Summon(Plain);
            Assert.AreEqual(BattleField.AllySlotCount, _ctx.Allies.Count(a => !a.IsDead), "만석");
            int before = lord.OfficialTraitState.Count("EFF.MON.NEC.TP02.B").CombatCount;
            TurnStart();
            Assert.AreEqual(before, lord.OfficialTraitState.Count("EFF.MON.NEC.TP02.B").CombatCount, "빈 슬롯 없음 → 소비 없음");
            Assert.IsTrue(Diagnosed("TraitSkipped:EFF.MON.NEC.TP02.B:NoEmptySlot"));
        }

        // ================= TEST-03 한도 =================

        [Test]
        public void Test03_EntityCombatLimit_EleFs05_3_NecTp02B_2()
        {
            var aurora = Summon("RD15_M_ELE_FS05");
            for (int i = 0; i < 5; i++)
            {
                aurora.Statuses.Remove(StatusType.Shield);
                TurnStart();
            }
            Assert.AreEqual(3, aurora.OfficialTraitState.Count("EFF.MON.ELE.FS05").CombatCount, "ELE.FS05 개체당 전투 3회");
            var lord = Summon("RD15_M_NEC_TP02");
            foreach (var t in _ctx.Allies.Where(a => a.IsToken).ToList()) Kill(t);
            for (int i = 0; i < 4; i++)
            {
                TurnStart();
                foreach (var t in _ctx.Allies.Where(a => a.IsToken && !a.IsDead).ToList()) Kill(t);
            }
            Assert.AreEqual(2, lord.OfficialTraitState.Count("EFF.MON.NEC.TP02.B").CombatCount, "NEC.TP02.B 개체당 전투 2회");
        }

        [Test]
        public void Test03_OriginalCardCombatLimit_EleTp02B_SurvivesDeathAndResummon_ComG26()
        {
            var card = InHand("RD15_M_ELE_TP02");
            Assert.AreEqual(PlayResult.Ok, PlayCard(card));
            var beast = _ctx.Allies.Single(a => a.DataId == "RD15_M_ELE_TP02");
            TurnStart();
            Assert.AreEqual(4, Shield(beast), "ELE.TP02.B 턴 시작 자기 Shield 4");
            TurnStart();
            Assert.AreEqual(2, CardUses(card, "EFF.MON.ELE.TP02.B"));
            Kill(beast);
            Assert.AreEqual(CardZone.DiscardPile, card.Zone);
            _ctx.ExecuteJudgment(new JudgmentInputRecord("Revive"), c => c.Queue.EnqueueMain(new ReviveAction { Card = card, ExpectedMark = card.DeathMark }),
                JudgmentInputKind.System);
            var again = _ctx.Allies.Single(a => a.DataId == "RD15_M_ELE_TP02" && !a.IsDead);
            Assert.AreNotSame(beast, again);
            TurnStart();
            TurnStart();
            Assert.AreEqual(3, CardUses(card, "EFF.MON.ELE.TP02.B"), "원본 카드 인스턴스당 전투 3회 (사망·부활 미초기화)");
            Assert.AreEqual(1, again.OfficialTraitState.Count("EFF.MON.ELE.TP02.B").CombatCount, "새 개체는 1회만");
            var other = Summon("RD15_M_ELE_TP02");
            TurnStart();
            Assert.AreEqual(1, CardUses(other.SourceCard, "EFF.MON.ELE.TP02.B"), "다른 카드 인스턴스는 별도 키");

            var guard = Summon("RD15_M_G26");
            Assert.AreEqual(0, guard.OfficialTraitState.Count("EFF.MON.COM.G26").CombatCount);
            var fresh = NewBattle(91, out _);
            Assert.AreNotSame(_ctx.MonsterTraitLedger, fresh.MonsterTraitLedger, "새 전투 세션은 새 원장 (저장·복원 없음)");
            Assert.AreEqual(0, fresh.MonsterTraitLedger.OriginalCard.Count);
        }

        [Test]
        public void Test03_ComG26_OriginalCardLimit2_ActualShieldGainOnly()
        {
            var guard = Summon("RD15_M_G26");
            TurnStart();
            Assert.IsTrue(Diagnosed("TraitSkipped:EFF.MON.COM.G26:NoCandidate"), "후보 없음 = 무동작");
            Assert.AreEqual(0, CardUses(guard.SourceCard, "EFF.MON.COM.G26"), "대상 없음 → 소비 없음");
            var ally = Summon(Plain);
            TurnStart();
            Assert.AreEqual(2, Shield(ally), "COM.G26 Shield 2");
            TurnStart();
            TurnStart();
            Assert.AreEqual(2, CardUses(guard.SourceCard, "EFF.MON.COM.G26"), "COM.G26 원본 카드 전투 2회");
            Assert.AreEqual(0, Shield(ally), "3회째 없음");
        }

        [Test]
        public void Test03_RoundLimit_ResetsNextRound_FailureDoesNotConsume_EleTp02A()
        {
            var e1 = Enemy("E1", SlotPosition.Front, hp: 80);
            var beast = Summon("RD15_M_ELE_TP02");
            for (int i = 0; i < 3; i++) EnemyHit(e1, beast);
            Assert.AreEqual(6, Burn(e1), "ELE.TP02.A 라운드 2회");
            NextRound();
            e1.Statuses.Apply(StatusType.Burn, 20, _ctx);
            int capped = Burn(e1);
            EnemyHit(e1, beast);
            Assert.AreEqual(capped, Burn(e1), "Burn 상한 → ΔBurn 0");
            Assert.AreEqual(2, beast.OfficialTraitState.Count("EFF.MON.ELE.TP02.A").CombatCount, "실패는 소비 없음");
            e1.Statuses.Remove(StatusType.Burn);
            EnemyHit(e1, beast);
            Assert.AreEqual(3, Burn(e1), "원본 카드 3회째");
            NextRound();
            int burn = Burn(e1);
            EnemyHit(e1, beast);
            Assert.AreEqual(burn, Burn(e1), "원본 카드 전투 3회 도달");
            Assert.AreEqual(3, CardUses(beast.SourceCard, "EFF.MON.ELE.TP02.A"));
        }

        // ================= TEST-04 ExtraAttack·F14·F15 =================

        [Test]
        public void Test04_F14_Fs07_FieldFusion_DamageThenBurn_TargetKept()
        {
            var e1 = Enemy("E1", SlotPosition.Front, hp: 30, def: 1);
            var e2 = Enemy("E2", SlotPosition.Middle, hp: 30);
            var a = Summon(MatA);
            var b = Summon(MatB);
            Assert.AreEqual(PlayResult.InvalidTarget, FieldFuse("RD15_M_ELE_FS07", null, a, b), "F14 결과는 사전 지정 적 필수");
            Assert.AreEqual(PlayResult.Ok, FieldFuse("RD15_M_ELE_FS07", e2, a, b));
            Assert.AreEqual((30, 24, 0, 3), (e1.CurrentHP, e2.CurrentHP, Burn(e1), Burn(e2)), "ELE.FS07 지정 적 피해 6 → 생존 시 Burn 3");
            var dying = Enemy("E3", SlotPosition.Back, hp: 6);
            Summon("RD15_M_ELE_FS07", dying);
            Assert.IsTrue(dying.IsDead);
            Assert.AreEqual(0, Burn(dying), "사망하면 Burn 없음");
            Assert.AreEqual(PlayResult.InvalidTarget, FieldFuse("RD15_M_ELE_FS02", e1, Summon(MatA), Summon(MatB)), "F14가 아닌 결과는 대상을 받지 않는다");
        }

        [Test]
        public void Test04_F14_DamageIgnoresOwnerWeak_SkillDamageFormula()
        {
            var e1 = Enemy("E1", SlotPosition.Front, hp: 30, def: 1);
            var owner = Summon(Plain);
            owner.Statuses.Apply(StatusType.Weak, 2, _ctx);
            _ctx.ExecuteJudgment(new JudgmentInputRecord("W"), c => c.Queue.EnqueueMain(new DamageAction
                { Source = owner, Target = e1, BaseDamage = 6, IgnoreAttackerWeak = true, EventSource = BattleEventSource.Trigger }), JudgmentInputKind.System);
            Assert.AreEqual(25, e1.CurrentHP, "6 − DEF 1, 출처 Weak 미적용");
            _ctx.ExecuteJudgment(new JudgmentInputRecord("W2"), c => c.Queue.EnqueueMain(new DamageAction
                { Source = owner, Target = e1, BaseDamage = 6, EventSource = BattleEventSource.Trigger }), JudgmentInputKind.System);
            Assert.Less(e1.CurrentHP, 25);
            Assert.Greater(e1.CurrentHP, 20, "기존 피해는 Weak 적용 (회귀 없음)");

            // 실제 특성 경로: 배치 직후(특성 실행 전) 소유자에게 Weak를 걸어도 COM.G11·ELE.FS07 피해는 Weak 미적용.
            foreach (var a in _ctx.Allies.Where(x => !x.IsDead).ToList()) Kill(a);
            var e2 = Enemy("E2", SlotPosition.Middle, hp: 30);
            int e1Hp = e1.CurrentHP;
            _ctx.Triggers.AllySummoned += (c, m) => m.Statuses.Apply(StatusType.Weak, 2, c);
            var g11 = Summon("RD15_M_G11");
            Assert.IsTrue(g11.Statuses.Has(StatusType.Weak));
            Assert.AreEqual(e1Hp - 1, e1.CurrentHP, "COM.G11 2 − DEF 1 (DEF 1에서는 Weak 차이가 드러나지 않으므로 아래 FS07로 확인)");
            Summon("RD15_M_ELE_FS07", e2);
            Assert.AreEqual(30 - 6, e2.CurrentHP, "ELE.FS07 기본 피해 6, 출처 Weak 미적용 (적용 시 4)");
        }

        [Test]
        public void Test04_F15_Tp03B_FusionResultBundle_NoDuplicateAcrossOwners_EntityLimit2()
        {
            var g1 = Summon("RD15_M_ELE_TP03");
            var g2 = Summon("RD15_M_ELE_TP03");
            var result = FuseOnField("RD15_M_ELE_FS03");
            Assert.AreEqual((12 + 3, 12, 6 + 2, 5), (result.MaxHP.FinalValue, result.CurrentHP, result.Attack.FinalValue, Shield(result)),
                "ELE.TP03.B 최대 HP +3(현재 HP 유지) → ATK +2 → Shield 5");
            Assert.AreEqual(1, g1.OfficialTraitState.Count("EFF.MON.ELE.TP03.B").CombatCount + g2.OfficialTraitState.Count("EFF.MON.ELE.TP03.B").CombatCount,
                "여러 흑요석 골렘이 같은 결과에 중복 적용하지 않음, 중복은 소비 없음");
            Assert.IsTrue(Diagnosed("TraitSkipped:EFF.MON.ELE.TP03.B:DuplicateResult"));
            Kill(g2);
            NextRound();
            Kill(result);
            var r2 = FuseOnField("RD15_M_ELE_FS03");
            NextRound();
            Kill(r2);
            var r3 = FuseOnField("RD15_M_ELE_FS03");
            Assert.AreEqual(2, g1.OfficialTraitState.Count("EFF.MON.ELE.TP03.B").CombatCount, "개체당 전투 최대 2회");
            Assert.AreEqual(0, Shield(r3));
        }

        [Test]
        public void Test04_FusionResultPlaced_EleNm15_Tp01B_HandFusionAndDeadOwnerExcluded()
        {
            var e1 = Enemy("E1", SlotPosition.Front);
            var tuner = Summon("RD15_M_ELE_NM15");
            var dragon = Summon("RD15_M_ELE_TP01", null);
            int burn = Burn(e1);
            var result = FuseOnField("RD15_M_ELE_FS03");
            Assert.AreEqual(3, Shield(result), "ELE.NM15 다른 융합 결과 실제 배치 시 그 결과 Shield 3");
            Assert.AreEqual(burn + 2, Burn(e1), "ELE.TP01.B 적 몬스터 전체 Burn 2");
            Kill(result);
            var r2 = FuseOnField("RD15_M_ELE_FS03");
            Assert.AreEqual((0, burn + 2), (Shield(r2), Burn(e1)), "라운드당 1회");
            Kill(r2);
            Kill(tuner);
            Kill(dragon);
            NextRound();
            int b = Burn(e1);
            var r3 = FuseOnField("RD15_M_ELE_FS03");
            Assert.AreEqual((0, b), (Shield(r3), Burn(e1)), "소유자 사망 → 미발동");
        }

        [Test]
        public void Test04_FusionResultPlaced_HandResultCreationDoesNotTrigger()
        {
            var e1 = Enemy("E1", SlotPosition.Front);
            Summon("RD15_M_ELE_TP01");
            int burn = Burn(e1);
            Summon(Plain); Summon(Plain); Summon(Plain);
            var m1 = InHand(MatA);
            var m2 = InHand(MatB);
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay
            {
                Card = WithCrystal(InHand(FuseCard)), Fusion = new FusionRequest { Mode = FusionMode.Hand, RecipeId = "R_RD15_M_ELE_FS02", HandMaterials = new[] { m1, m2 } }
            }));
            Assert.AreEqual(burn, Burn(e1), "손패 결과 생성은 배치가 아니다");
        }

        // ================= TEST-05 대상·개체 동일성 =================

        [Test]
        public void Test05_Earliest_ComG10_G11_G12_BossExcluded_NoCandidateNoOp()
        {
            var g10 = Summon("RD15_M_G10");
            Assert.AreEqual(0, Shield(g10), "COM.G10 후보 없음 → 무동작 (자기 제외)");
            Assert.IsTrue(Diagnosed("TraitSkipped:EFF.MON.COM.G10:NoCandidate"));
            Kill(g10);
            var first = Summon(Plain);
            var second = Summon(Plain);
            var g10b = Summon("RD15_M_G10");
            Assert.AreEqual((1, 0, 0), (Shield(first), Shield(second), Shield(g10b)), "COM.G10 등장 순서상 가장 이른 다른 생존 아군 Shield 1");
            foreach (var a in _ctx.Allies.Where(x => !x.IsDead).ToList()) Kill(a);

            var boss = Enemy("BOSS", SlotPosition.Front, hp: 80, boss: true);
            Summon("RD15_M_G11");
            Assert.IsTrue(Diagnosed("TraitSkipped:EFF.MON.COM.G11:NoCandidate"), "COM.G11 보스 본체만 → 후보 없음");
            Assert.AreEqual(80, boss.CurrentHP);
            var e1 = Enemy("E1", SlotPosition.Front, hp: 20);
            var e2 = Enemy("E2", SlotPosition.Middle, hp: 20, def: 1);
            Summon("RD15_M_G11");
            Assert.AreEqual((18, 20, 80), (e1.CurrentHP, e2.CurrentHP, boss.CurrentHP), "COM.G11 가장 이른 적 몬스터 피해 2");
            Summon("RD15_M_G12");
            Assert.AreEqual((16, 19, 80), (e1.CurrentHP, e2.CurrentHP, boss.CurrentHP), "COM.G12 적 몬스터 전체 피해 2 (DEF 적용), 보스 제외");
        }

        [Test]
        public void Test05_PreselectedEnemyLeft_NoRetarget()
        {
            var e1 = Enemy("E1", SlotPosition.Front);
            var e2 = Enemy("E2", SlotPosition.Middle);
            var card = InHand("RD15_M_NEC_NM05");
            _ctx.Player.CurrentCrystal += card.Cost;
            _ctx.ExecuteJudgment(new JudgmentInputRecord("Inject"), c =>
            {
                c.Queue.EnqueueMain(new DamageAction { Source = c.Player, Target = e1, BaseDamage = 999, IgnoreShield = true, IgnoreDefense = true });
                Assert.AreEqual(PlayResult.Ok, c.PlayCard(new CardPlay { Card = card, Target = e1 }));
            }, JudgmentInputKind.System);
            Assert.IsTrue(e1.IsDead);
            Assert.AreEqual(0, Poison(e2), "지정 적 이탈 → 재지정 없음");
            Assert.IsTrue(Diagnosed("InvalidTarget:EFF.MON.NEC.NM05"));
        }

        // ================= TEST-06 희생·사망·소환·융합 =================

        [Test]
        public void Test06_SacrificeFollowUp_NecNm12_Draw2_OnlyOnActualSacrifice()
        {
            for (int i = 0; i < 5; i++) _ctx.Player.Deck.InsertAtRandomInDrawPile(NewCard(Plain));
            int hand = _ctx.Player.Deck.Hand.Count;
            Assert.AreEqual(PlayResult.Ok, PlayCard(InHand(NecSacNm12)));
            Assert.AreEqual(hand, _ctx.Player.Deck.Hand.Count, "실제 희생 0 → 드로우 없음");
            var fodder = Summon(Plain);
            hand = _ctx.Player.Deck.Hand.Count;
            Assert.AreEqual(PlayResult.Ok, PlayCard(InHand(NecSacNm12), sacrifices: new[] { fodder }));
            Assert.IsTrue(fodder.IsDead);
            Assert.AreEqual(hand + 2, _ctx.Player.Deck.Hand.Count, "NEC.NM12 실제 희생 → 2장 드로우");
        }

        [Test]
        public void Test06_SacrificeFollowUp_NecNm13_ShieldSummoned()
        {
            var fodder = Summon(Plain);
            Assert.AreEqual(PlayResult.Ok, PlayCard(InHand(NecSacNm13), sacrifices: new[] { fodder }));
            var eater = _ctx.Allies.Single(a => a.DataId == NecSacNm13);
            Assert.AreEqual(4, Shield(eater), "NEC.NM13 실제 희생 → 소환된 개체 Shield 4");
            Assert.AreEqual(PlayResult.Ok, PlayCard(InHand(NecSacNm13)));
            Assert.AreEqual(0, Shield(_ctx.Allies.Last(a => a.DataId == NecSacNm13)), "희생 0 → 없음");
        }

        [Test]
        public void Test06_SacrificeFollowUp_NecTp03A_FixedDamagePerSacrifice_Tp03B_OwnSacrifices()
        {
            var e1 = Enemy("E1", SlotPosition.Front, hp: 40, def: 3);
            e1.Statuses.Apply(StatusType.Shield, 2, _ctx);
            var f1 = Summon(Plain);
            var f2 = Summon(Plain);
            Assert.AreEqual(PlayResult.InvalidTarget, PlayCard(InHand(NecSacTp03), sacrifices: new[] { f1, f2 }), "사전 지정 적 필수");
            Assert.AreEqual(PlayResult.Ok, PlayCard(InHand(NecSacTp03), e1, sacrifices: new[] { f1, f2 }));
            Assert.AreEqual((0, 40 - 6), (Shield(e1), e1.CurrentHP), "NEC.TP03.A 실제 2 × 4 = 8 고정 피해, DEF 무시, Shield 흡수");
            var lord = _ctx.Allies.Single(a => a.DataId == NecSacTp03);
            Assert.AreEqual(6 + 4, lord.Attack.FinalValue, "NEC.TP03.B 자기 효과의 다른 아군 희생 2 → ATK +2 × 2 (상한 10)");
            var f3 = Summon(Plain);
            Sacrifice(f3);
            Assert.AreEqual(10, lord.Attack.FinalValue, "개체당 전투 최대 2회");
        }

        /// <summary>
        /// FIX-QA-06 (#381 T48): NEC.TP03 선택 희생의 실제 희생 수별 효과 유지 — 0개(희생 없음), 선택 2·실행 전 1 소실(실제 1).
        /// 실제 희생 수만큼 고정 피해 4·ATK +2가 붙고, 0이면 둘 다 없다. 소환은 모두 정상이다 (최소 희생 0, `PM-R02`).
        /// </summary>
        [TestCase(0)]
        [TestCase(1)]
        public void Test06_FixQa06_NecTp03_ActualSacrificeCount_EffectsScale(int actual)
        {
            var e1 = Enemy("E1", SlotPosition.Front, hp: 40, def: 3);
            RuntimeMonster[] picks = new RuntimeMonster[0];
            if (actual == 1)
            {
                var f1 = Summon(Plain);
                var f2 = Summon(Plain);
                picks = new[] { f1, f2 };
                _ctx.Player.CrystalSpent += (b, a) =>
                    _ctx.Queue.EnqueueMain(new DamageAction { Target = f2, BaseDamage = 999, IgnoreDefense = true, IgnoreShield = true });
            }
            Assert.AreEqual(PlayResult.Ok, PlayCard(InHand(NecSacTp03), e1, sacrifices: picks));
            var lord = _ctx.Allies.Single(a => a.DataId == NecSacTp03);
            Assert.AreEqual(40 - 4 * actual, e1.CurrentHP, "실제 희생 수 × 4 고정 피해 (DEF 무시)");
            Assert.AreEqual(6 + 2 * actual, lord.Attack.FinalValue, "실제 희생 수 × ATK +2");
            Assert.AreEqual(0, _ctx.Field.ReservedAllySlotCount);
        }

        [Test]
        public void Test06_SacrificeFollowUp_NecTp03A_TargetGone_NoDamage_NoRetarget()
        {
            var e1 = Enemy("E1", SlotPosition.Front, hp: 40);
            var e2 = Enemy("E2", SlotPosition.Middle, hp: 40);
            var f1 = Summon(Plain);
            var card = InHand(NecSacTp03);
            _ctx.Player.CurrentCrystal += card.Cost;
            _ctx.ExecuteJudgment(new JudgmentInputRecord("Inject"), c =>
            {
                c.Queue.EnqueueMain(new DamageAction { Source = c.Player, Target = e1, BaseDamage = 999, IgnoreShield = true, IgnoreDefense = true });
                Assert.AreEqual(PlayResult.Ok, c.PlayCard(new CardPlay { Card = card, Target = e1, Sacrifices = new[] { f1 } }));
            }, JudgmentInputKind.System);
            Assert.IsTrue(e1.IsDead);
            Assert.IsTrue(f1.IsDead, "희생은 실제로 성공");
            Assert.AreEqual(40, e2.CurrentHP, "원래 적 이탈 → 미적용, 다른 적 재지정 없음");
            Assert.IsTrue(Diagnosed("InvalidTarget:EFF.MON.NEC.TP03.A"));
        }

        [Test]
        public void Test06_OtherAllySacrificed_NecTp01B_Tp03B_ExternalSacrifice()
        {
            var e1 = Enemy("E1", SlotPosition.Front);
            var lich = Summon("RD15_M_NEC_TP01");
            int poison = Poison(e1);
            var f1 = Summon(Plain);
            var f2 = Summon(Plain);
            Sacrifice(f1);
            Assert.AreEqual(poison + 1, Poison(e1), "NEC.TP01.B 다른 아군 실제 희생 → 적 전체 Poison 1");
            Sacrifice(f2);
            Assert.AreEqual(poison + 1, Poison(e1), "라운드당 1회");
            var f3 = Summon(Plain);
            Kill(f3);
            Assert.AreEqual(poison + 1, Poison(e1), "희생이 아닌 사망은 미발동");
            Kill(lich);
            var card = InHand(NecSacTp03);
            Assert.AreEqual(PlayResult.Ok, PlayCard(card, e1));
            var lord = _ctx.Allies.Single(a => a.DataId == NecSacTp03);
            Assert.AreEqual(6, lord.Attack.FinalValue, "희생 0 → TP03.B 없음");
            var f4 = Summon(Plain);
            Sacrifice(f4);
            Assert.AreEqual(8, lord.Attack.FinalValue, "NEC.TP03.B 다른 아군 실제 희생 → ATK +2");
        }

        [Test]
        public void Test06_SacrificeIsDeath_OtherAllyDiedAlsoReacts_NoDoubleCount()
        {
            var wraith = Summon("RD15_M_NEC_NM11");
            int atk = wraith.Attack.FinalValue;
            var f1 = Summon(Plain);
            Sacrifice(f1);
            Assert.AreEqual(atk + 1, wraith.Attack.FinalValue, "희생은 사망: 다른 아군 사망 1회");
        }

        // ================= TEST-07 회귀 =================

        [Test]
        public void Test07_Tk03Token_Unchanged_And_NecNm06Nm07_ReuseSameForm()
        {
            var tk03 = OfficialTokenDefinition.FromRow(Row(SchemaTableNames.AllyMonsterDef, "RD15_M_NEC_TK03"), Row);
            var nm06 = _ctx.Cards.Get("RD15_M_NEC_NM06").OfficialMonsterTraits;
            var nm07 = _ctx.Cards.Get("RD15_M_NEC_NM07").OfficialMonsterTraits;
            foreach (var bundle in new[] { nm06, nm07 })
            {
                var t = bundle.AttackTrait;
                Assert.AreEqual((tk03.AfterDirectAttackTrait.Status, tk03.AfterDirectAttackTrait.Amount, tk03.AfterDirectAttackTrait.RoundLimit),
                    (t.Status, t.Amount, t.RoundLimit), "TK03과 같은 실행 형태");
            }
            Assert.AreEqual("EFF.MON.NEC.TK03", tk03.AfterDirectAttackTrait.EffectId);
        }

        [Test]
        public void Test07_LegacyMonsterEffects_Unaffected_NoOfficialState()
        {
            string legacyId = _ctx.Cards.Ids.First(id => _ctx.Cards.Get(id).Type == CardType.Monster && MonsterEffects.Handles(id));
            var legacy = Summon(legacyId);
            Assert.IsNull(legacy.OfficialTraitState, "레거시 몬스터는 공식 특성 상태 없음");
            Assert.IsNull(_ctx.Cards.Get(legacyId).OfficialMonsterTraits);
            foreach (var def in TraitMonsters().Select(r => _ctx.Cards.Get(r.Str("id"))))
                Assert.IsFalse(MonsterEffects.Handles(def.Id), def.Id + " 레거시 처리기로 대체하지 않음");
        }

        [Test]
        public void Test07_BloodMark_TraitlessJudgment_ConsistentWithRegistration()
        {
            var traited = Summon("RD15_M_NEC_NM09");
            var traitless = Summon(NecSacNm12);
            var blood = Imp088OfficialData.Card(Imp088OfficialData.CardFor("EFF.NEC.BLOOD_MARK"));
            _ctx.Cards.Add(blood);
            Assert.AreEqual(PlayResult.InvalidTarget, PlayCard(InHand(blood.Id), traited), "특성 몬스터 → 피의 낙인 거부");
            Assert.AreEqual(PlayResult.Ok, PlayCard(InHand(blood.Id), traitless), "카드 수준 후속만 있는 몬스터 = 무특성");
        }

        // ================= TEST-08 인수 인터페이스 =================

        private sealed class FakeFamily : IOfficialMonsterTraitFamily
        {
            public readonly List<(BattleContext, RuntimeMonster)> Attached = new List<(BattleContext, RuntimeMonster)>();
            public string WorkId => "IMP-091";

            public IOfficialMonsterTraitExtension TryBind(DataRow effect, Func<string, string, DataRow> lookup) =>
                effect.Str("id").StartsWith("EFF.MON.BEA.", StringComparison.Ordinal) ? new Ext(effect.Str("id"), this) : null;

            private sealed class Ext : IOfficialMonsterTraitExtension
            {
                private readonly FakeFamily _owner;
                public Ext(string id, FakeFamily owner) { EffectId = id; _owner = owner; }
                public string EffectId { get; }
                public void Attach(BattleContext ctx, RuntimeMonster owner) => _owner.Attached.Add((ctx, owner));
            }
        }

        [Test]
        public void Test08_Imp091Extension_BindsInOrder_AttachedOncePerEntity()
        {
            var family = new FakeFamily();
            var bea = MonsterRows().First(r => r.Str("kind") == "Normal" && TraitIdsOf(r).Any(id => id.StartsWith("EFF.MON.BEA.", StringComparison.Ordinal)));
            var bundle = OfficialMonsterTraits.Bind(bea, Row, new IOfficialMonsterTraitFamily[] { family });
            CollectionAssert.AreEqual(TraitIdsOf(bea), bundle.Traits.Select(t => t.EffectId));
            Assert.IsTrue(bundle.Traits.All(t => t.WorkId == "IMP-091" && t.Extension != null));
            var def = new CardDefinition { Id = bea.Str("id"), Class = "BEA", Type = CardType.Monster, Cost = 1, Hp = 5, Atk = 1 };
            OfficialMonsterTraits.AttachTo(def, bundle);
            _ctx.Cards.Add(def);
            var m = Summon(def.Id);
            Assert.AreEqual(bundle.Traits.Count, family.Attached.Count(x => x.Item2 == m), "배치 1회 연결");
            OfficialMonsterTraitRuntime.OnPlaced(_ctx, m);
            Assert.AreEqual(bundle.Traits.Count, family.Attached.Count(x => x.Item2 == m), "재연결 없음");
            Assert.Throws<OfficialCombatDataException>(() => OfficialMonsterTraits.AttachTo(def, bundle), "중복 부착 거부");
        }

        [Test]
        public void Test08_Imp044_BindApi_PublicSurface()
        {
            var tp01 = Row(SchemaTableNames.AllyMonsterDef, "RD15_M_ELE_TP01");
            var bundle = OfficialMonsterTraits.Bind(tp01, Row);
            Assert.AreEqual("RD15_M_ELE_TP01", bundle.MonsterId);
            var def = new CardDefinition { Id = "IMP090_CONVERT", Class = "ELE", Type = CardType.Monster, Cost = 3, Hp = 14, Atk = 6, Def = 1 };
            OfficialMonsterTraits.AttachTo(def, bundle);
            Assert.AreSame(bundle, def.OfficialMonsterTraits);
            Assert.AreEqual(OfficialTraitPreselection.None, OfficialMonsterTraitRuntime.PreselectionOf(def));
            Assert.AreEqual(OfficialTraitPreselection.Enemy, OfficialMonsterTraitRuntime.PreselectionOf(_ctx.Cards.Get("RD15_M_ELE_FS07")));
            Assert.AreEqual(OfficialTraitPreselection.OtherAlly, OfficialMonsterTraitRuntime.PreselectionOf(_ctx.Cards.Get("RD15_M_ELE_NM12")));
            Assert.AreEqual(OfficialTraitPreselection.Enemy, OfficialMonsterTraitRuntime.PreselectionOf(_ctx.Cards.Get(NecSacTp03)));
        }

        private sealed class RecordingSink : IBattleEventSink
        {
            public readonly List<JudgmentEventBatch> Batches = new List<JudgmentEventBatch>();
            public void OnJudgmentSettled(JudgmentEventBatch batch) => Batches.Add(batch);
        }
    }
}
