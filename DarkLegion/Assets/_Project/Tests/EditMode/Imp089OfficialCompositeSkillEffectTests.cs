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
    /// IMP-089 (#355) 공식 복합 카드 효과 런타임 (`RD-18` §6.2·6.4·6.6·6.8·6.10·6.17, `RD-09` R3-D, `RD-08` 부활, `RD-15`).
    /// 카드 정의는 실제 CatalogStaging 행과 IMP-089 확장으로 만들고, 실행은 기존 CardPlay·BattleContext 경로로만 한다.
    /// 공식 전체 카탈로그 없이 staging 행과 집중 fixture로 검증한다.
    /// </summary>
    [Category("IMP_089")]
    public class Imp089OfficialCompositeSkillEffectTests
    {
        /// <summary>`RD-18` §6.17 IMP-089 배정 30종.</summary>
        private static readonly string[] Assigned =
        {
            "EFF.BEA.SK02", "EFF.BEA.SK08", "EFF.BEA.GK01", "EFF.BEA.GK03", "EFF.BEA.GK04", "EFF.BEA.GK06", "EFF.BEA.GK07", "EFF.BEA.GK08",
            "EFF.COM.G13", "EFF.COM.G15", "EFF.COM.G22", "EFF.COM.G23",
            "EFF.ELE.SK03", "EFF.ELE.SK04", "EFF.ELE.SK05", "EFF.ELE.SK07", "EFF.ELE.SK08", "EFF.ELE.GK05", "EFF.ELE.GK06", "EFF.ELE.GK08",
            "EFF.HOL.SK02", "EFF.HOL.SK06", "EFF.HOL.SK07", "EFF.HOL.HK01", "EFF.HOL.HK03", "EFF.HOL.HK04",
            "EFF.HOL.RK01", "EFF.HOL.RK02", "EFF.HOL.RK03", "EFF.HOL.RK04",
        };

        private const string WolfId = "BEA_TEST_WOLF";
        private const string YoungWolfId = "BEA_TEST_YOUNG_WOLF";
        private const string FinalWolfId = "BEA_TEST_FINAL";
        private const string CubId = "BEA_TEST_CUB";
        private const string MatA = "ELE_TEST_MAT_A";
        private const string MatB = "ELE_TEST_MAT_B";
        private const string Fused = "ELE_TEST_FUSED";
        private const string Plain = "ELE_TEST_PLAIN";
        private const string Reviver = "HOL_TEST_REVIVER";
        private const string Supporter = "HOL_TEST_SUPPORTER";
        private const string Cheap = "HOL_TEST_CHEAP";
        private const string CommonSkill = "RD15_C_G02";
        private const string ClassSkill = "RD15_C_ELE_SK08";
        private const string Curse = "CUR_001";

        /// <summary>최소 훅 fixture (`EFF.HOL.RK04`): 몬스터 카드 정의 → 공식 특성 효과 ID (staging `monsters-hol.xlsx` 행).</summary>
        private static readonly Dictionary<string, IReadOnlyList<string>> Traits = new Dictionary<string, IReadOnlyList<string>>
        {
            [Reviver] = new[] { "EFF.MON.HOL.NM10" },     // OnSelfRevived Shield
            [Supporter] = new[] { "EFF.MON.HOL.NM12" },   // OtherAllyRevived (다른 아군 부활 지원만)
        };

        private BattleContext _ctx;
        private RecordingSink _sink;

        [SetUp]
        public void SetUp() => _ctx = NewBattle(89, out _sink);

        private static OfficialCompositeSkillFamily Family() => new OfficialCompositeSkillFamily(id => Traits.TryGetValue(id, out var t) ? t : null);

        private static CardDefinition Official(string effectId, IOfficialCardEffectFamily family = null) =>
            OfficialCards.CreateCardDefinition(Imp088OfficialData.Row(SchemaTableNames.CardDef, CardOf(effectId)), Imp088OfficialData.Row,
                new IOfficialCardEffectFamily[] { family ?? Family() });

        private BattleContext NewBattle(int seed, out RecordingSink sink)
        {
            var ctx = new BattleContext(seed) { Cards = StageOneCards.Create() };
            foreach (string id in Assigned) ctx.Cards.Add(Official(id));
            ctx.Cards.Add(Imp088OfficialData.Card(CommonSkill));
            ctx.Cards.Add(Imp088OfficialData.Card(Curse));
            void Monster(string id, string cls, int cost, int hp, int atk) =>
                ctx.Cards.Add(new CardDefinition { Id = id, Class = cls, Type = CardType.Monster, Cost = cost, Hp = hp, Atk = atk, Def = 0 });
            Monster(WolfId, "BEA", 1, 10, 2);
            Monster(YoungWolfId, "BEA", 1, 8, 1);
            Monster(FinalWolfId, "BEA", 1, 20, 4);
            Monster(CubId, "BEA", 1, 6, 1);
            Monster(MatA, "ELE", 1, 6, 1);
            Monster(MatB, "ELE", 1, 6, 1);
            Monster(Fused, "ELE", 2, 12, 3);
            Monster(Plain, "ELE", 1, 6, 1);
            Monster(Reviver, "HOL", 2, 7, 2);
            Monster(Supporter, "HOL", 1, 7, 2);
            Monster(Cheap, "HOL", 1, 7, 2);
            var evolution = new EvolutionCatalog();
            evolution.AddStage(WolfId, 2);
            evolution.AddPath(WolfId, FinalWolfId, 100);
            evolution.AddStage(YoungWolfId, 2, requiresActivation: true);
            evolution.AddPath(YoungWolfId, WolfId, 100);
            evolution.AddStage(CubId, 1);
            evolution.AddPath(CubId, WolfId, 100);
            ctx.Evolution = evolution;
            ctx.Fusion = new FusionCatalog();
            ctx.Fusion.AddFixed("R_TEST", MatA, MatB, Fused);
            ctx.Player = new RuntimePlayer("P", 80, new RuntimeDeck(new RuntimeCard[0], ctx.Random));
            ctx.BeginTurn();
            ctx.Player.ResetCrystalForTurn();
            sink = new RecordingSink();
            ctx.Events.Sink = sink;
            return ctx;
        }

        // ---------- 도우미 ----------

        private static string CardOf(string effectId) => Imp088OfficialData.CardFor(effectId);

        private static DataRow Effect(string effectId) => Imp088OfficialData.Row(SchemaTableNames.EffectDef, effectId);

        private RuntimeCard NewCard(string cardId, BattleContext ctx = null)
        {
            ctx = ctx ?? _ctx;
            var card = ctx.Cards.Get(cardId).CreateCard(ctx.Player.Deck.NextInstanceId());
            card.IsFromRunDeck = true;
            return card;
        }

        private RuntimeCard InHand(string cardId, BattleContext ctx = null)
        {
            ctx = ctx ?? _ctx;
            var card = NewCard(cardId, ctx);
            Assert.IsTrue(ctx.Player.Deck.AddToHand(card), cardId);
            return card;
        }

        private RuntimeCard InDiscard(string cardId)
        {
            var card = InHand(cardId);
            _ctx.Player.Deck.DiscardFromHand(card);
            Assert.AreEqual(CardZone.DiscardPile, card.Zone);
            return card;
        }

        private RuntimeMonster Ally(SlotPosition pos, string monsterId = "NEC_MON_001", BattleContext ctx = null)
        {
            ctx = ctx ?? _ctx;
            var card = InHand(monsterId, ctx);
            ctx.Player.CurrentCrystal += card.Cost;
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(card, null, pos));
            return (RuntimeMonster)ctx.Field.At(TeamType.Player, pos);
        }

        private RuntimeEnemy Enemy(string name, SlotPosition pos, int hp = 30, int def = 0, bool boss = false, BattleContext ctx = null)
        {
            ctx = ctx ?? _ctx;
            var enemy = new RuntimeEnemy(name, "ENE_TEST", hp, 1, def, boss);
            Assert.IsTrue(boss ? ctx.Field.PlaceBoss(enemy, ctx) : ctx.Field.PlaceEnemy(enemy, pos, ctx));
            return enemy;
        }

        private PlayResult Play(string effectId, RuntimeUnit target = null, RuntimeMonster second = null, RuntimeCard chosen = null,
            IReadOnlyList<RuntimeCard> revive = null, BattleContext ctx = null) =>
            PlayCard(InHand(CardOf(effectId), ctx ?? _ctx), target, second, chosen, revive, ctx);

        private PlayResult PlayCard(RuntimeCard card, RuntimeUnit target = null, RuntimeMonster second = null, RuntimeCard chosen = null,
            IReadOnlyList<RuntimeCard> revive = null, BattleContext ctx = null)
        {
            ctx = ctx ?? _ctx;
            ctx.Player.CurrentCrystal += card.Cost;
            return ctx.PlayCard(new CardPlay { Card = card, Target = target, SelectedAttackerOrAlly = second, ChosenCard = chosen, ReviveTargets = revive });
        }

        /// <summary>실행 직전 상태 변화를 주입한 뒤 효과 Main만 해결한다 (사전 검증을 통과한 사용의 재검증 경로).</summary>
        private void ResolveAfter(string effectId, CardPlay play, Action<BattleContext> before)
        {
            var def = _ctx.Cards.Get(CardOf(effectId));
            play.Def = def;
            play.Card = play.Card ?? NewCard(def.Id);
            var handler = CardEffects.For(def);
            _ctx.ExecuteJudgment(new JudgmentInputRecord("Imp089Inject"), c =>
            {
                before?.Invoke(c);
                handler.Enqueue(c, play);
            }, JudgmentInputKind.System);
        }

        /// <summary>같은 판정 단위 안에서 효과 Main보다 먼저 실행할 처치 Main.</summary>
        private void KillFirst(BattleContext c, RuntimeUnit unit) =>
            c.Queue.EnqueueMain(new DamageAction { Source = c.Player, Target = unit, BaseDamage = 999, IgnoreDefense = true, IgnoreShield = true });

        private static string TargetOf(DataRow effect)
        {
            if (effect.Str("kind") != "Composite") return null;
            var branches = OfficialRows.List(effect, "branches");
            return branches == null || branches.Count == 0 ? null : OfficialRows.Text(OfficialRows.Map(branches[0]), "target");
        }

        private void Kill(RuntimeUnit unit) =>
            _ctx.ExecuteJudgment(new JudgmentInputRecord("Kill", unit.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction { Source = _ctx.Player, Target = unit, BaseDamage = 999, IgnoreDefense = true, IgnoreShield = true }),
                JudgmentInputKind.System);

        private void NextRound(BattleContext ctx = null)
        {
            ctx = ctx ?? _ctx;
            ctx.EndTurn();
            ctx.BeginTurn();
            ctx.Player.ResetCrystalForTurn();
        }

        private JudgmentEventBatch Last => _sink.Batches[_sink.Batches.Count - 1];

        private static IEnumerable<BattleEventRecord> Of(JudgmentEventBatch batch, BattleEventKind kind) => batch.Events.Where(e => e.Kind == kind);

        private bool Diagnosed(string text) => _sink.Batches.SelectMany(b => b.Events).Any(e => (e.DetailCode ?? "").Contains(text));

        private sealed class Snapshot
        {
            public int Crystal, NextEvent, NextJu, Batches, Hand, Draw, Discard, Exhaust, Allies, PlayerHp, Subs;
            public long Rng;
            public string Units, Cards;
        }

        private Snapshot Take() => new Snapshot
        {
            Crystal = _ctx.Player.CurrentCrystal, NextEvent = _ctx.Events.NextEventSequence, NextJu = _ctx.Events.NextJuSequence,
            Batches = _sink.Batches.Count, Hand = _ctx.Player.Deck.Hand.Count, Draw = _ctx.Player.Deck.DrawPile.Count,
            Discard = _ctx.Player.Deck.DiscardPile.Count, Exhaust = _ctx.Player.Deck.ExhaustPile.Count, Allies = _ctx.Allies.Count,
            PlayerHp = _ctx.Player.CurrentHP, Subs = _ctx.Triggers.ActiveSubscriptionCount, Rng = _ctx.Random.ConsumedCount,
            Units = string.Join(";", _ctx.Allies.Cast<RuntimeUnit>().Concat(_ctx.Enemies).Select(u =>
                $"{u.UnitId}:{u.CurrentHP}/{u.MaxHP.FinalValue}/{u.Attack.FinalValue}/{u.EffectiveDefense}/{u.Shield}/"
                + string.Join(",", u.Statuses.Snapshot().OrderBy(kv => kv.Key).Select(kv => kv.Key + "=" + kv.Value))
                + (u is RuntimeMonster m ? $"/{m.EvolutionStage}:{m.EvolutionProgress}:{string.Join(",", m.OfficialOncePerEntity.OrderBy(k => k))}" : ""))),
            Cards = string.Join(";", _ctx.Player.Deck.Hand.Concat(_ctx.Player.Deck.DiscardPile).Concat(_ctx.Player.Deck.DrawPile).Select(c => c.InstanceId + ":" + c.Zone))
        };

        private void AssertRejected(PlayResult result, Snapshot before, string because)
        {
            Assert.AreNotEqual(PlayResult.Ok, result, because);
            var after = Take();
            foreach (var f in typeof(Snapshot).GetFields())
                if (f.Name != nameof(Snapshot.Hand) && f.Name != nameof(Snapshot.Cards))
                    Assert.AreEqual(f.GetValue(before), f.GetValue(after), because + ": " + f.Name);
        }

        /// <summary>사전 거부 검사: 카드를 먼저 손패에 넣고 스냅샷을 찍은 뒤 사용한다 (손패 추가 자체는 거부 판정과 무관).</summary>
        private void ExpectRejected(string effectId, string because, RuntimeUnit target = null, RuntimeMonster second = null, RuntimeCard chosen = null,
            IReadOnlyList<RuntimeCard> revive = null)
        {
            var card = InHand(CardOf(effectId));
            _ctx.Player.CurrentCrystal += card.Cost;
            var before = Take();
            var result = _ctx.PlayCard(new CardPlay { Card = card, Target = target, SelectedAttackerOrAlly = second, ChosenCard = chosen, ReviveTargets = revive });
            AssertRejected(result, before, because);
            Assert.AreEqual(CardZone.Hand, card.Zone, because + ": 카드 미이동");
            _ctx.Player.CurrentCrystal -= card.Cost;
            _ctx.Player.Deck.DiscardFromHand(card);
        }

        // ================= TEST-01 30종 추적 =================

        [Test]
        public void Test01_Trace_30AssignedEffects_MatchRd18OwnerAndFamily()
        {
            Assert.AreEqual(30, Assigned.Distinct().Count());
            CollectionAssert.AreEquivalent(Assigned, OfficialCompositeSkillFamily.AssignedEffectIds);
            string doc = File.ReadAllText(Path.Combine(Imp082OfficialData.RepoRoot(), "docs", "redesign", "RD-18_데이터_구조_및_검증_설계.md"));
            var owners = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (Match m in Regex.Matches(doc, @"^\| `(EFF\.[^`]+)` \| ([A-D]) \| [^|]+\| [^|]+\| [^|]+\| ([^|]+) \|", RegexOptions.Multiline))
                owners[m.Groups[1].Value] = m.Groups[3].Value.Trim();
            CollectionAssert.AreEquivalent(Assigned, owners.Where(kv => kv.Value == "IMP-089").Select(kv => kv.Key), "RD-18 §6.17 주 구현 IMP-089 = 정확히 30종");
            var family = Family();
            var expected = new Dictionary<string, OfficialSkillFamily>
            {
                ["EFF.BEA.GK01"] = OfficialSkillFamily.F16Progress, ["EFF.BEA.GK03"] = OfficialSkillFamily.F16Awaken,
                ["EFF.BEA.GK06"] = OfficialSkillFamily.F16Claw, ["EFF.BEA.GK04"] = OfficialSkillFamily.F17,
                ["EFF.BEA.GK08"] = OfficialSkillFamily.F7NoRootLimit, ["EFF.ELE.GK05"] = OfficialSkillFamily.F12,
                ["EFF.ELE.GK06"] = OfficialSkillFamily.F13, ["EFF.HOL.HK03"] = OfficialSkillFamily.F19, ["EFF.COM.G23"] = OfficialSkillFamily.F22,
                ["EFF.HOL.RK01"] = OfficialSkillFamily.F20, ["EFF.HOL.RK02"] = OfficialSkillFamily.F20,
                ["EFF.HOL.RK03"] = OfficialSkillFamily.F20, ["EFF.HOL.RK04"] = OfficialSkillFamily.F20,
            };
            foreach (string id in Assigned)
            {
                var row = Effect(id);
                Assert.IsNotNull(row, id);
                Assert.AreEqual(OfficialEffectRuntimeOwner.OtherWork, OfficialCardEffect.Classify(row), id + ": IMP-088·082 밖");
                Assert.IsTrue(family.Accepts(row), id);
                var parsed = OfficialSkillEffect.FromRow(row, Imp088OfficialData.Row);
                Assert.AreEqual(expected.TryGetValue(id, out var f) ? f : OfficialSkillFamily.F11, parsed.Family, id);
                var def = _ctx.Cards.Get(CardOf(id));
                Assert.AreEqual("IMP-089", def.Official.ExtensionWorkId, id);
                Assert.IsNull(def.Official.Effect, id);
                Assert.IsNotNull(CardEffects.For(def), id);
                Assert.Throws<OfficialCombatDataException>(() => OfficialCards.CreateCardDefinition(
                    Imp088OfficialData.Row(SchemaTableNames.CardDef, CardOf(id)), Imp088OfficialData.Row), id + ": 확장 없으면 거부");
            }
            Assert.AreEqual(17, Assigned.Count(id => !expected.ContainsKey(id)), "F11 17종 (RT89-02)");
        }

        [Test]
        public void Test01_Trace_FamilyAcceptsOnlyAssigned_AndImp082F7KeepsRootLimit()
        {
            var family = Family();
            var all = Imp088OfficialData.Rows(SchemaTableNames.EffectDef).ToList();
            CollectionAssert.AreEquivalent(Assigned, all.Where(family.Accepts).Select(r => r.Str("id")));
            var f7 = all.Where(r => TargetOf(r) == "SelectedDiscardCard" && r.Str("id") != "EFF.BEA.GK08").ToList();
            Assert.Greater(f7.Count, 0);
            foreach (var row in f7)
            {
                Assert.AreEqual(OfficialEffectRuntimeOwner.Imp082Composite, OfficialCardEffect.Classify(row), row.Str("id"));
                Assert.Greater(OfficialCompositeEffect.FromRow(row, Imp088OfficialData.Row).RoundLimit, 0, row.Str("id") + ": IMP-082 F7 한도 불변");
            }
        }

        [Test]
        public void Test01_Trace_OfficialValuesMatchStaging()
        {
            var parsed = Assigned.ToDictionary(id => id, id => OfficialSkillEffect.FromRow(Effect(id), Imp088OfficialData.Row));
            Assert.AreEqual(new[] { 6, 3 }, parsed["EFF.ELE.SK05"].Steps.Select(s => s.Amount).ToArray());
            Assert.AreEqual(3, parsed["EFF.ELE.SK03"].Steps[0].MaxAmount);
            Assert.AreEqual(2, parsed["EFF.ELE.SK03"].Steps[1].AmountPerRemoved);
            Assert.AreEqual(3, parsed["EFF.ELE.GK06"].Steps[0].Depth);
            Assert.AreEqual(1, parsed["EFF.HOL.RK02"].Steps[0].MaxCost);
            Assert.AreEqual(6, parsed["EFF.HOL.RK03"].Steps[0].OnRevivedShield);
            Assert.AreEqual(3, parsed["EFF.HOL.RK04"].Steps[0].OnRevivedShield);
            Assert.AreEqual(4, parsed["EFF.HOL.HK03"].Steps[0].Amount);
            Assert.AreEqual(8, parsed["EFF.BEA.GK06"].Steps[0].Amount);
            Assert.AreEqual(2, parsed["EFF.BEA.GK04"].Steps[0].Amount);
        }

        // ================= TEST-02 단계별 실행·재검증 (RT89-01) =================

        [Test]
        public void Test02_Parser_FailClosedOnUnapprovedShapes()
        {
            DataRow Mut(string id, params (string, object)[] changes) => Imp088OfficialData.With(Effect(id), changes);
            object Json(string text) => DarkLegion.Core.Json.Parse(text);
            var sk02Branch = OfficialRows.List(Effect("EFF.BEA.SK02"), "branches")[0];
            var bad = new Dictionary<string, DataRow>
            {
                ["루트 한도"] = Mut("EFF.ELE.SK03", ("limitScope", "Round")),
                ["루트 targetScope"] = Mut("EFF.COM.G13", ("targetScope", "EnemyOne")),
                ["분기 2개"] = Mut("EFF.BEA.SK02", ("branches", new List<object> { sk02Branch, sk02Branch })),
                ["미등록 분기 필드"] = Mut("EFF.BEA.SK02", ("branches", Json("[{\"target\":\"PreSelectedSequence\",\"when\":{},\"x\":1,\"steps\":[{\"op\":\"Shield\",\"to\":\"SelectedAlly\",\"amount\":2},{\"op\":\"Draw\",\"to\":\"Player\",\"amount\":1}]}]"))),
                ["1단계 after"] = Mut("EFF.BEA.SK02", ("branches", Json("[{\"target\":\"PreSelectedSequence\",\"when\":{},\"steps\":[{\"op\":\"Shield\",\"to\":\"SelectedAlly\",\"amount\":2,\"after\":\"Healed\"},{\"op\":\"Draw\",\"to\":\"Player\",\"amount\":1}]}]"))),
                ["Killed 형태 불일치"] = Mut("EFF.COM.G13", ("branches", Json("[{\"target\":\"PreSelectedSequence\",\"when\":{},\"steps\":[{\"op\":\"Damage\",\"to\":\"SelectedEnemy\",\"amount\":2,\"mode\":\"SkillDamageFormula\"},{\"op\":\"ApplyStatus\",\"to\":\"SelectedEnemy\",\"statusId\":\"STATUS_BURN\",\"amount\":1,\"after\":\"Killed\"}]}]"))),
                ["Healed 피해 선행"] = Mut("EFF.COM.G13", ("branches", Json("[{\"target\":\"PreSelectedSequence\",\"when\":{},\"steps\":[{\"op\":\"Damage\",\"to\":\"SelectedEnemy\",\"amount\":2,\"mode\":\"SkillDamageFormula\"},{\"op\":\"ApplyStatus\",\"to\":\"SelectedEnemy\",\"statusId\":\"STATUS_BURN\",\"amount\":1,\"after\":\"Healed\"}]}]"))),
                ["G22 형태 다른 ID"] = Mut("EFF.BEA.SK02", ("branches", Json("[{\"target\":\"PreSelectedSequence\",\"when\":{},\"steps\":[{\"op\":\"Discard\",\"to\":\"SelectedHandCard\",\"cardFilter\":\"CommonNonMonsterSkillCard\"},{\"op\":\"Draw\",\"to\":\"Player\",\"amount\":2}]}]"))),
                ["MaxHpAdd 한도 누락"] = Mut("EFF.BEA.SK08", ("branches", Json("[{\"target\":\"PreSelectedSequence\",\"when\":{},\"steps\":[{\"op\":\"MaxHpAdd\",\"to\":\"SelectedAlly\",\"amount\":2,\"duration\":\"EntityOrBattleEnd\"},{\"op\":\"Shield\",\"to\":\"SelectedAlly\",\"amount\":3}]}]"))),
                ["MaxHpAdd NextRoundEnd"] = Mut("EFF.BEA.SK08", ("branches", Json("[{\"target\":\"PreSelectedSequence\",\"when\":{},\"limit\":\"OncePerEntity\",\"steps\":[{\"op\":\"MaxHpAdd\",\"to\":\"SelectedAlly\",\"amount\":2,\"duration\":\"NextRoundEnd\"},{\"op\":\"Shield\",\"to\":\"SelectedAlly\",\"amount\":3}]}]"))),
                ["GK07 대상 혼합"] = Mut("EFF.BEA.GK07", ("branches", Json("[{\"target\":\"PreSelectedSequence\",\"when\":{},\"limit\":\"OncePerEntity\",\"steps\":[{\"op\":\"MaxHpAdd\",\"to\":\"SelectedEvolvableAlly\",\"amount\":3,\"duration\":\"EntityOrBattleEnd\"},{\"op\":\"Shield\",\"to\":\"SelectedAlly\",\"amount\":3}]}]"))),
                ["F16 pathId"] = Mut("EFF.BEA.GK01", ("branches", Json("[{\"target\":\"SelectedActiveIncompleteAlly\",\"when\":{},\"limit\":\"OncePerStage\",\"steps\":[{\"op\":\"AdvanceEvolutionProgress\",\"amount\":1,\"pathId\":\"X\"}]}]"))),
                ["F16 amount 2"] = Mut("EFF.BEA.GK01", ("branches", Json("[{\"target\":\"SelectedActiveIncompleteAlly\",\"when\":{},\"limit\":\"OncePerStage\",\"steps\":[{\"op\":\"AdvanceEvolutionProgress\",\"amount\":2}]}]"))),
                ["F17 만료 누락"] = Mut("EFF.BEA.GK04", ("branches", Json("[{\"target\":\"RoundAllyEvolution\",\"when\":{\"trigger\":\"FirstValidAllyEvolution\"},\"limit\":\"OncePerRoundRegistrationAndTrigger\",\"steps\":[{\"op\":\"Draw\",\"to\":\"Player\",\"amount\":2}]}]"))),
                ["F19 대상 3"] = Mut("EFF.HOL.HK03", ("branches", Json("[{\"target\":\"SelectedHealableAllies\",\"when\":{},\"minTargets\":1,\"maxTargets\":3,\"steps\":[{\"op\":\"Heal\",\"amount\":4}]}]"))),
                ["F20 maxCost 다른 필터"] = Mut("EFF.HOL.RK01", ("branches", Json("[{\"target\":\"SelectedReviveCandidate\",\"when\":{},\"steps\":[{\"op\":\"Revive\",\"candidateFilter\":\"EligibleOriginal\",\"maxCost\":1}]}]"))),
                ["F20 onRevived Heal"] = Mut("EFF.HOL.RK03", ("branches", Json("[{\"target\":\"SelectedReviveCandidate\",\"when\":{},\"steps\":[{\"op\":\"Revive\",\"candidateFilter\":\"EligibleOriginal\",\"onRevived\":[{\"op\":\"Heal\",\"amount\":6}]}]}]"))),
                ["F22 F7 필터"] = Mut("EFF.COM.G23", ("branches", Json("[{\"target\":\"SelectedDiscardCommonSkill\",\"when\":{},\"steps\":[{\"op\":\"MoveToHand\",\"cardFilter\":\"OriginalMonsterCard\"}]}]"))),
                ["GK08 패밀리 교체"] = Mut("EFF.BEA.GK08", ("branches", Json("[{\"target\":\"SelectedDiscardFusionMaterial\",\"when\":{},\"steps\":[{\"op\":\"MoveToHand\",\"cardFilter\":\"FusionMaterialMonsterCard\"}]}]"))),
                ["미배정 ID"] = Imp088OfficialData.With(Effect("EFF.ELE.SK03"), ("id", "EFF.ELE.SK99")),
            };
            foreach (var kv in bad)
                Assert.Throws<OfficialCombatDataException>(() => OfficialSkillEffect.FromRow(kv.Value, Imp088OfficialData.Row), kv.Key);

            var family = Family();
            var gk08Card = Imp088OfficialData.Row(SchemaTableNames.CardDef, CardOf("EFF.BEA.GK08"));
            Assert.Throws<OfficialCombatDataException>(() => family.CreateHandler(Imp088OfficialData.With(gk08Card, ("exhaust", null)),
                new[] { "EFF.BEA.GK08" }, Imp088OfficialData.Row), "GK08 exhaust 필수");
            var sk03Card = Imp088OfficialData.Row(SchemaTableNames.CardDef, CardOf("EFF.ELE.SK03"));
            Assert.Throws<OfficialCombatDataException>(() => family.CreateHandler(sk03Card, new[] { "Sacrifice", "EFF.ELE.SK03" }, Imp088OfficialData.Row));
            Assert.Throws<OfficialCombatDataException>(() => family.CreateHandler(Imp088OfficialData.With(sk03Card, ("kind", "Monster")),
                new[] { "EFF.ELE.SK03" }, Imp088OfficialData.Row));
            Assert.Throws<OfficialCombatDataException>(() => family.CreateHandler(sk03Card, new[] { "EFF.COM.G02" }, Imp088OfficialData.Row), "미배정 효과");
            Assert.IsFalse(family.Accepts(Effect("EFF.COM.G02")));
        }

        [Test]
        public void Test02_Stepwise_FirstTargetGone_SkipsOnlyThatStep_NoSubstitute()
        {
            var ally = Ally(SlotPosition.Front);
            var enemy = Enemy("E1", SlotPosition.Front);
            var other = Enemy("E2", SlotPosition.Middle);
            ResolveAfter("EFF.COM.G15", new CardPlay { Target = enemy, SelectedAttackerOrAlly = ally }, c => KillFirst(c, enemy));
            Assert.AreEqual(0, other.Statuses.Stacks(StatusType.Bind), "다른 적으로 바꾸지 않는다");
            Assert.AreEqual(2, ally.Shield, "2단계는 독립 실행");
            Assert.IsTrue(Of(Last, BattleEventKind.Diagnostic).Any(e => (e.DetailCode ?? "").StartsWith("InvalidTarget:")), "대상 무효 기록");
        }

        [Test]
        public void Test02_Stepwise_SecondTargetGone_FirstStepKept_NoRollback()
        {
            var ally = Ally(SlotPosition.Front);
            var enemy = Enemy("E1", SlotPosition.Front);
            ResolveAfter("EFF.HOL.SK07", new CardPlay { Target = enemy, SelectedAttackerOrAlly = ally }, c => KillFirst(c, ally));
            Assert.AreEqual(1, enemy.Statuses.Stacks(StatusType.Bind), "1단계 유지 (롤백 없음)");
            Assert.AreEqual(0, ally.Shield);
            Assert.IsTrue(Of(Last, BattleEventKind.Diagnostic).Any(e => (e.DetailCode ?? "").StartsWith("InvalidTarget:")));
        }

        [Test]
        public void Test02_Stepwise_StepOrderInOneMainAndCause()
        {
            var ally = Ally(SlotPosition.Front);
            ally.CurrentHP = 4;
            _ctx.Player.Deck.PlaceOnTop(new[] { NewCard(CommonSkill) });
            Assert.AreEqual(PlayResult.Ok, Play("EFF.HOL.HK04", ally));
            var batch = Last;
            int heal = batch.Events.ToList().FindIndex(e => e.Kind == BattleEventKind.Healed);
            int draw = batch.Events.ToList().FindIndex(e => e.Kind == BattleEventKind.CardMoved && (e.DetailCode ?? "").Contains("Hand"));
            Assert.GreaterOrEqual(heal, 0);
            Assert.AreEqual(9, ally.CurrentHP);
            Assert.AreEqual(1, Of(batch, BattleEventKind.Healed).Count(), "회복 단계 1회 (중복 실행 없음)");
            Assert.AreEqual(1, _ctx.Player.Deck.Hand.Count(c => c.CardId == CommonSkill), "드로우 1");
        }

        [Test]
        public void Test02_Determinism_SameSeedSameEvents()
        {
            string Run(int seed)
            {
                var ctx = NewBattle(seed, out var sink);
                var ally = Ally(SlotPosition.Front, ctx: ctx);
                var e1 = Enemy("E1", SlotPosition.Front, hp: 6, ctx: ctx);
                Enemy("E2", SlotPosition.Middle, ctx: ctx);
                ally.CurrentHP = 3;
                Assert.AreEqual(PlayResult.Ok, Play("EFF.ELE.SK05", e1, ctx: ctx));
                Assert.AreEqual(PlayResult.Ok, Play("EFF.HOL.HK01", ally, ctx: ctx));
                return string.Join("|", sink.Batches.SelectMany(b => b.Events).Select(e => $"{e.Sequence}:{e.Kind}:{e.Source}:{e.DeltaValue}:{e.DetailCode}"));
            }
            Assert.AreEqual(Run(7), Run(7));
        }

        // ================= TEST-03 F11 조건 분기 (RT89-02) =================

        [Test]
        public void Test03_ElementSk03_RemovesUpTo3Burn_ShieldPerActualRemoved()
        {
            var ally = Ally(SlotPosition.Front);
            var enemy = Enemy("E1", SlotPosition.Front);
            enemy.Statuses.Apply(StatusType.Burn, 5, _ctx);
            Assert.AreEqual(PlayResult.Ok, Play("EFF.ELE.SK03", enemy, ally));
            Assert.AreEqual(2, enemy.Statuses.Stacks(StatusType.Burn));
            Assert.AreEqual(6, ally.Shield, "제거 3 × 2");
            Assert.AreEqual(PlayResult.Ok, Play("EFF.ELE.SK03", enemy, ally));
            Assert.AreEqual(0, enemy.Statuses.Stacks(StatusType.Burn));
            Assert.AreEqual(10, ally.Shield, "제거 2 × 2");
            int crystal = _ctx.Player.CurrentCrystal;
            var card = InHand(CardOf("EFF.ELE.SK03"));
            Assert.AreEqual(PlayResult.Ok, PlayCard(card, enemy, ally), "Burn 0이어도 사용 가능");
            Assert.AreEqual(10, ally.Shield, "제거 0 → Shield 0");
            Assert.AreEqual(crystal, _ctx.Player.CurrentCrystal, "비용 지불(추가분과 상쇄)");
            Assert.AreEqual(CardZone.DiscardPile, card.Zone, "사용 처리");
            Assert.IsTrue(Diagnosed("CompositeSkipped:EFF.ELE.SK03:NothingRemoved"));
        }

        [Test]
        public void Test03_ElementSk03_ShieldCappedAt99()
        {
            var ally = Ally(SlotPosition.Front);
            var enemy = Enemy("E1", SlotPosition.Front);
            ally.Statuses.Apply(StatusType.Shield, 97, _ctx);
            enemy.Statuses.Apply(StatusType.Burn, 3, _ctx);
            Assert.AreEqual(PlayResult.Ok, Play("EFF.ELE.SK03", enemy, ally));
            Assert.AreEqual(StatusContainer.MaxShield, ally.Shield);
        }

        [Test]
        public void Test03_ElementSk04_ActiveSameDefinitionRejectsBeforeCost_UntilNextRoundEnd()
        {
            var ally = Ally(SlotPosition.Front);
            int atk = ally.Attack.FinalValue;
            Assert.AreEqual(PlayResult.Ok, Play("EFF.ELE.SK04", ally));
            Assert.AreEqual(atk + 3, _ctx.EffectiveAttack(ally));
            Assert.AreEqual(2, ally.Statuses.Stacks(StatusType.Burn));
            ExpectRejected("EFF.ELE.SK04", "같은 정의 ATK 버프 활성 중", ally);
            NextRound();
            Assert.AreEqual(atk + 3, _ctx.EffectiveAttack(ally), "다음 라운드 종료까지 유지");
            ExpectRejected("EFF.ELE.SK04", "아직 활성", ally);
            NextRound();
            Assert.AreEqual(atk, _ctx.EffectiveAttack(ally), "NextRoundEnd 만료");
            Assert.AreEqual(PlayResult.Ok, Play("EFF.ELE.SK04", ally), "만료 뒤 재사용");
        }

        [Test]
        public void Test03_ElementSk05_KilledFollowUpHitsLockedSurvivorsOnly()
        {
            var target = Enemy("T", SlotPosition.Front, hp: 6);
            var e2 = Enemy("E2", SlotPosition.Middle, hp: 20);
            var e3 = Enemy("E3", SlotPosition.Back, hp: 20);
            var boss = Enemy("B", SlotPosition.Front, hp: 50, boss: true);
            Assert.AreEqual(PlayResult.Ok, Play("EFF.ELE.SK05", target));
            Assert.IsTrue(target.IsDead);
            var damages = Of(Last, BattleEventKind.DamageApplied).ToList();
            Assert.AreEqual(target.EntityId, damages[0].TargetEntityId, "1단계 피해가 먼저");
            CollectionAssert.AreEquivalent(new[] { e2.EntityId, e3.EntityId }, damages.Skip(1).Select(d => d.TargetEntityId), "2단계는 잠근 생존자만 1회씩");
            Assert.AreEqual(17, e2.CurrentHP);
            Assert.AreEqual(17, e3.CurrentHP);
            Assert.AreEqual(50, boss.CurrentHP, "독립 보스 본체는 적 몬스터 집합 밖");
        }

        /// <summary>QA-03b (#258 → #395): 실제 공식 인카운터의 대기열 충원과 SK05 후속 광역의 결합. 1단계 뒤에 나온 적은 2단계 피해를 받지 않는다.</summary>
        [TestCase(false, 1)]
        [TestCase(true, 2)]
        public void Qa03b_ElementSk05_FollowUpSkipsEnemiesReinforcedFromTheQueue(bool followUpKillsToo, int reinforced)
        {
            var session = OfficialBattleFixture.Open("ENC.F2.N3", "ELE");
            var ctx = session.Context;
            var sink = new RecordingSink();
            ctx.Events.Sink = sink;
            Assert.AreEqual(2, ctx.EnemyReserveQueueCount, "전제: 대기 적 2");
            var before = ctx.Enemies.ToList();
            Assert.AreEqual(2, before.Count, "전제: 지정 대상 하나와 생존자 하나");
            var target = before[0];
            target.CurrentHP = 1;
            if (followUpKillsToo) before[1].CurrentHP = 1;
            var card = OfficialBattleFixture.Give(session, "RD15_C_ELE_SK05");

            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(card, target));

            var joined = ctx.Enemies.Except(before).ToList();
            Assert.AreEqual(reinforced, joined.Count, "비운 칸마다 하나씩 충원");
            Assert.AreEqual(2 - reinforced, ctx.EnemyReserveQueueCount);
            var events = sink.Batches.SelectMany(b => b.Events).ToList();
            var damaged = events.Where(e => e.Kind == BattleEventKind.DamageApplied).ToList();
            CollectionAssert.AreEquivalent(before.Select(e => e.EntityId), damaged.Select(d => d.TargetEntityId), "처음부터 있던 적만 한 번씩 맞는다");
            foreach (var enemy in joined) Assert.AreEqual(enemy.MaxHP.FinalValue, enemy.CurrentHP, "충원된 적은 피해가 없다");
            int firstJoin = events.FindIndex(e => (e.DetailCode ?? "").StartsWith("Reinforce:", StringComparison.Ordinal));
            Assert.Greater(firstJoin, events.IndexOf(damaged.Last()), "충원은 후속 광역까지 끝난 뒤");
        }

        [Test]
        public void Test03_ElementSk05_SurvivedNoFollowUp_ShieldAbsorbedCountsAsSurvived()
        {
            var target = Enemy("T", SlotPosition.Front, hp: 30);
            var e2 = Enemy("E2", SlotPosition.Middle, hp: 20);
            Assert.AreEqual(PlayResult.Ok, Play("EFF.ELE.SK05", target));
            Assert.AreEqual(24, target.CurrentHP);
            Assert.AreEqual(20, e2.CurrentHP, "처치 아님 → 후속 없음");
            Assert.IsTrue(Diagnosed("CompositeSkipped:EFF.ELE.SK05:AfterKilled"));

            var shielded = Enemy("S", SlotPosition.Back, hp: 10);
            shielded.Statuses.Apply(StatusType.Shield, 5, _ctx);
            Assert.AreEqual(PlayResult.Ok, Play("EFF.COM.G13", shielded));
            Assert.AreEqual(10, shielded.CurrentHP, "Shield 흡수");
            Assert.AreEqual(1, shielded.Statuses.Stacks(StatusType.Burn), "흡수돼도 생존 → Burn");
        }

        [Test]
        public void Test03_Survived_KillDeniesFollowUp_HolSk02AndCom13()
        {
            var weakTarget = Enemy("W", SlotPosition.Front, hp: 5);
            var tough = Enemy("T", SlotPosition.Middle, hp: 20);
            Assert.AreEqual(PlayResult.Ok, Play("EFF.HOL.SK02", weakTarget));
            Assert.IsTrue(weakTarget.IsDead);
            Assert.AreEqual(0, weakTarget.Statuses.Stacks(StatusType.Weak));
            Assert.AreEqual(PlayResult.Ok, Play("EFF.HOL.SK02", tough));
            Assert.AreEqual(15, tough.CurrentHP);
            Assert.AreEqual(1, tough.Statuses.Stacks(StatusType.Weak));
            var small = Enemy("S", SlotPosition.Back, hp: 2);
            Assert.AreEqual(PlayResult.Ok, Play("EFF.COM.G13", small));
            Assert.AreEqual(0, small.Statuses.Stacks(StatusType.Burn), "처치 → Burn 없음");
        }

        [Test]
        public void Test03_ElementGk08_RequiresLivingFusionResult_PreAndAtExecution()
        {
            var enemy = Enemy("E", SlotPosition.Front, hp: 30);
            var ally = Ally(SlotPosition.Front);
            ExpectRejected("EFF.ELE.GK08", "융합 결과 아군 없음", enemy);
            ally.IsFusionResult = true;
            Assert.AreEqual(PlayResult.Ok, Play("EFF.ELE.GK08", enemy));
            Assert.AreEqual(23, enemy.CurrentHP);
            Assert.AreEqual(2, enemy.Statuses.Stacks(StatusType.Burn));
            ResolveAfter("EFF.ELE.GK08", new CardPlay { Target = enemy }, c => KillFirst(c, ally));
            Assert.AreEqual(23, enemy.CurrentHP, "실행 시 전제 상실 → 효과 0");
            Assert.IsTrue(Diagnosed("CompositeSkipped:EFF.ELE.GK08:PreconditionLost"));
        }

        [Test]
        public void Test03_SelectedAllyHasStatus_RemoveAllThenShield_Sk07AndHolSk06()
        {
            var ally = Ally(SlotPosition.Front);
            ExpectRejected("EFF.ELE.SK07", "Burn 없음", ally);
            ExpectRejected("EFF.HOL.SK06", "Poison 없음", ally);
            ally.Statuses.Apply(StatusType.Burn, 4, _ctx);
            ally.Statuses.Apply(StatusType.Poison, 3, _ctx);
            Assert.AreEqual(PlayResult.Ok, Play("EFF.ELE.SK07", ally));
            Assert.AreEqual(0, ally.Statuses.Stacks(StatusType.Burn));
            Assert.AreEqual(3, ally.Shield);
            Assert.AreEqual(PlayResult.Ok, Play("EFF.HOL.SK06", ally));
            Assert.AreEqual(0, ally.Statuses.Stacks(StatusType.Poison));
            Assert.AreEqual(5, ally.Shield);
        }

        [Test]
        public void Test03_ElementSk08_DrawFailureStillShields_BeaSk02ShieldThenDraw()
        {
            var ally = Ally(SlotPosition.Front);
            Assert.AreEqual(0, _ctx.Player.Deck.DrawPile.Count + _ctx.Player.Deck.DiscardPile.Count);
            Assert.AreEqual(PlayResult.Ok, Play("EFF.ELE.SK08", ally));
            Assert.AreEqual(2, ally.Shield, "드로우 실패와 무관");
            _ctx.Player.Deck.PlaceOnTop(new[] { NewCard(CommonSkill) });
            Assert.AreEqual(PlayResult.Ok, Play("EFF.BEA.SK02", ally));
            Assert.AreEqual(4, ally.Shield);
            Assert.AreEqual(1, _ctx.Player.Deck.Hand.Count(c => c.CardId == CommonSkill));
        }

        [Test]
        public void Test03_BeaSk08_MaxHpKeepsCurrentHp_OncePerEntity()
        {
            var ally = Ally(SlotPosition.Front);
            ally.CurrentHP = 7;
            int max = ally.MaxHP.FinalValue;
            Assert.AreEqual(PlayResult.Ok, Play("EFF.BEA.SK08", ally));
            Assert.AreEqual(max + 2, ally.MaxHP.FinalValue);
            Assert.AreEqual(7, ally.CurrentHP, "현재 HP 보존");
            Assert.AreEqual(3, ally.Shield);
            ExpectRejected("EFF.BEA.SK08", "같은 개체 2회", ally);
            NextRound();
            ExpectRejected("EFF.BEA.SK08", "라운드가 지나도 개체당 1회", ally);
            var other = Ally(SlotPosition.Middle);
            Assert.AreEqual(PlayResult.Ok, Play("EFF.BEA.SK08", other), "다른 개체는 별도");
        }

        [Test]
        public void Test03_BeaGk07_EvolvableOnly_OncePerEntityEvenShieldOnly()
        {
            var final = Ally(SlotPosition.Front, FinalWolfId);
            ExpectRejected("EFF.BEA.GK07", "최종형은 진화 가능 아님", final);
            var wolf = Ally(SlotPosition.Middle, WolfId);
            Assert.AreEqual(PlayResult.Ok, Play("EFF.BEA.GK07", wolf));
            Assert.AreEqual(13, wolf.MaxHP.FinalValue);
            Assert.AreEqual(10, wolf.CurrentHP);
            Assert.AreEqual(3, wolf.Shield);
            ExpectRejected("EFF.BEA.GK07", "개체당 1회", wolf);
        }

        [Test]
        public void Test03_Healed_ActualHealGatesSecondStep_Hk01AndHk04()
        {
            var ally = Ally(SlotPosition.Front);
            ExpectRejected("EFF.HOL.HK01", "회복 가능 아님 (최대 HP)", ally);
            ally.CurrentHP = 5;
            Assert.AreEqual(PlayResult.Ok, Play("EFF.HOL.HK01", ally));
            Assert.AreEqual(8, ally.CurrentHP);
            Assert.AreEqual(2, ally.Shield);
            ResolveAfter("EFF.HOL.HK01", new CardPlay { Target = ally }, c => ally.CurrentHP = ally.MaxHP.FinalValue);
            Assert.AreEqual(2, ally.Shield, "실제 회복 0 → Shield 없음");
            Assert.IsTrue(Diagnosed("CompositeSkipped:EFF.HOL.HK01:AfterHealed"));
            ally.CurrentHP = 1;
            ally.Flags.CannotHeal = true;
            ExpectRejected("EFF.HOL.HK04", "회복 불가 상태", ally);
        }

        [Test]
        public void Test03_TwoTargetSequences_G15AndHolSk07_RequireBothSelections()
        {
            var ally = Ally(SlotPosition.Front);
            var enemy = Enemy("E", SlotPosition.Front);
            ExpectRejected("EFF.COM.G15", "아군 선택 누락", enemy);
            ExpectRejected("EFF.HOL.SK07", "적 선택 누락", ally);
            Assert.AreEqual(PlayResult.Ok, Play("EFF.COM.G15", enemy, ally));
            Assert.AreEqual(1, enemy.Statuses.Stacks(StatusType.Bind));
            Assert.AreEqual(2, ally.Shield);
            Assert.AreEqual(PlayResult.Ok, Play("EFF.HOL.SK07", enemy, ally));
            Assert.AreEqual(5, ally.Shield);
            ExpectRejected("EFF.ELE.SK04", "2대상 형태가 아니면 두 번째 선택 거부", ally, second: ally);
        }

        [Test]
        public void Test03_G22_DiscardsOtherCommonSkillThenDraws2()
        {
            var target = InHand(CommonSkill);
            _ctx.Player.Deck.PlaceOnTop(new[] { NewCard(Plain), NewCard(Plain) });
            Assert.AreEqual(PlayResult.Ok, Play("EFF.COM.G22", chosen: target));
            Assert.AreEqual(CardZone.DiscardPile, target.Zone);
            Assert.AreEqual(2, _ctx.Player.Deck.Hand.Count(c => c.CardId == Plain), "드로우 2 (1회)");
        }

        [Test]
        public void Test03_G22_RejectsClassSkillMonsterCurseSelfAndMissing()
        {
            ExpectRejected("EFF.COM.G22", "대상 없음");
            ExpectRejected("EFF.COM.G22", "클래스 스킬", chosen: InHand(ClassSkill));
            ExpectRejected("EFF.COM.G22", "몬스터 카드", chosen: InHand(Plain));
            ExpectRejected("EFF.COM.G22", "저주", chosen: InHand(Curse));
            ExpectRejected("EFF.COM.G22", "버린 더미 카드", chosen: InDiscard(CommonSkill));
            var self = InHand(CardOf("EFF.COM.G22"));
            _ctx.Player.CurrentCrystal += self.Cost;
            var before = Take();
            AssertRejected(_ctx.PlayCard(new CardPlay { Card = self, ChosenCard = self }), before, "자기 자신");
        }

        // ================= TEST-04 F12·F13·F16·F17 (RT89-03) =================

        [Test]
        public void Test04_Gk05_RecallsChosenOriginalMaterialInstance()
        {
            ExpectRejected("EFF.ELE.GK05", "선택 없음");
            ExpectRejected("EFF.ELE.GK05", "재료 아님", chosen: InDiscard(Plain));
            ExpectRejected("EFF.ELE.GK05", "손패의 재료", chosen: InHand(MatA));
            var fusedCard = InDiscard(MatB);
            fusedCard.FromFusion = true;
            ExpectRejected("EFF.ELE.GK05", "융합 결과 카드", chosen: fusedCard);
            var exhausted = InHand(MatA);
            _ctx.Player.Deck.ExhaustFromHand(exhausted);
            ExpectRejected("EFF.ELE.GK05", "소멸 영역", chosen: exhausted);
            var material = InDiscard(MatB);
            var card = InHand(CardOf("EFF.ELE.GK05"));
            Assert.AreEqual(PlayResult.Ok, PlayCard(card, chosen: material));
            Assert.AreEqual(CardZone.Hand, material.Zone, "원본 인스턴스 이동");
            Assert.AreEqual(CardZone.ExhaustPile, card.Zone);
        }

        [Test]
        public void Test04_Gk05AndG23_HandFullAtExecution_StaysInDiscard()
        {
            var material = InDiscard(MatA);
            ResolveAfter("EFF.ELE.GK05", new CardPlay { ChosenCard = material }, c =>
            {
                while (c.Player.Deck.Hand.Count < RuntimeDeck.HandLimit) InHand(Plain);
            });
            Assert.AreEqual(CardZone.DiscardPile, material.Zone);
            Assert.IsTrue(Diagnosed("CompositeSkipped:EFF.ELE.GK05:HandFull"));
        }

        [Test]
        public void Test04_Gk06_FirstMaterialInTop3_KeepsOrder_EmptyPileRejects()
        {
            ExpectRejected("EFF.ELE.GK06", "뽑을 더미 비어 있음");
            var bottom = NewCard(MatA);
            var third = NewCard(Plain);
            var second = NewCard(MatB);
            var top = NewCard(Plain);
            _ctx.Player.Deck.PlaceOnTop(new[] { bottom, third, second, top });
            Assert.AreSame(top, _ctx.Player.Deck.DrawPile[_ctx.Player.Deck.DrawPile.Count - 1]);
            long rng = _ctx.Random.ConsumedCount;
            var card = InHand(CardOf("EFF.ELE.GK06"));
            Assert.AreEqual(PlayResult.Ok, PlayCard(card));
            Assert.AreEqual(CardZone.Hand, second.Zone, "위에서 첫 적격 재료");
            CollectionAssert.AreEqual(new[] { bottom, third, top }, _ctx.Player.Deck.DrawPile.ToArray(), "나머지 순서 유지");
            Assert.AreEqual(rng, _ctx.Random.ConsumedCount, "셔플 없음");
            Assert.AreEqual(CardZone.ExhaustPile, card.Zone);
        }

        [Test]
        public void Test04_Gk06_NoMaterialInDepth_CostAndExhaustOnly()
        {
            var deep = NewCard(MatA);
            _ctx.Player.Deck.PlaceOnTop(new[] { deep, NewCard(Plain), NewCard(Plain), NewCard(Plain) });
            int crystalBefore = _ctx.Player.CurrentCrystal;
            var card = InHand(CardOf("EFF.ELE.GK06"));
            Assert.AreEqual(PlayResult.Ok, PlayCard(card));
            Assert.AreEqual(CardZone.DrawPile, deep.Zone, "깊이 3 밖");
            Assert.AreEqual(4, _ctx.Player.Deck.DrawPile.Count);
            Assert.AreEqual(CardZone.ExhaustPile, card.Zone, "비용 지불 뒤 효과 0");
            Assert.AreEqual(crystalBefore, _ctx.Player.CurrentCrystal);
            Assert.IsTrue(Diagnosed("CompositeSkipped:EFF.ELE.GK06:NoCandidate"));
        }

        [Test]
        public void Test04_Gk06_HandFullAtExecution_UsesRd07HandOverflow()
        {
            var material = NewCard(MatA);
            _ctx.Player.Deck.PlaceOnTop(new[] { material });
            ResolveAfter("EFF.ELE.GK06", new CardPlay(), c =>
            {
                while (c.Player.Deck.Hand.Count < RuntimeDeck.HandLimit) InHand(Plain);
            });
            Assert.AreEqual(CardZone.DiscardPile, material.Zone, "RD07-C10 초과 → 버린 더미 (드로우 아님)");
            Assert.AreEqual(RuntimeDeck.HandLimit, _ctx.Player.Deck.Hand.Count);
        }

        [Test]
        public void Test04_Gk01_ProgressPlusOne_NoImmediateEvolution_OncePerStage()
        {
            var wolf = Ally(SlotPosition.Front, WolfId);
            ExpectRejected("EFF.BEA.GK01", "소환 라운드", wolf);
            NextRound();
            Assert.AreEqual(0, wolf.EvolutionProgress);
            Assert.AreEqual(PlayResult.Ok, Play("EFF.BEA.GK01", wolf));
            Assert.AreEqual(1, wolf.EvolutionProgress);
            Assert.AreEqual(WolfId, wolf.DataId, "즉시 진화 없음");
            Assert.IsTrue(Of(Last, BattleEventKind.EvolutionProgressed).Any());
            ExpectRejected("EFF.BEA.GK01", "같은 단계 2회", wolf);
            var id = wolf.EntityId;
            NextRound();
            Assert.AreEqual(FinalWolfId, wolf.DataId, "단계 9 정상 판정으로 한 라운드 앞당겨 진화");
            Assert.AreEqual(id, wolf.EntityId, "같은 개체");
            Assert.AreEqual(0, wolf.EvolutionProgress);
            ExpectRejected("EFF.BEA.GK01", "최종형", wolf);
        }

        [Test]
        public void Test04_Gk01_ThresholdAndActivationAndOncePerStageResetsOnNextStage()
        {
            var cub = Ally(SlotPosition.Front, CubId);
            var young = Ally(SlotPosition.Middle, YoungWolfId);
            NextRound();
            ExpectRejected("EFF.BEA.GK01", "활성화 전 어린 늑대", young);
            Assert.AreEqual(PlayResult.Ok, Play("EFF.BEA.GK01", cub), "Cub 진행도 0 → 1 (임계 1)");
            Assert.AreEqual(1, cub.EvolutionProgress);
            NextRound();
            Assert.AreEqual(WolfId, cub.DataId, "임계 도달 → 단계 9 진화");
            Assert.AreEqual(1, cub.EvolutionStage);
            Assert.AreEqual(PlayResult.Ok, Play("EFF.BEA.GK01", cub), "다음 단계에서 다시 1회");
            ExpectRejected("EFF.BEA.GK01", "현재 단계 기사용", cub);
            var wolf = Ally(SlotPosition.Back, WolfId);
            NextRound();
            wolf.EvolutionProgress = 2;
            ExpectRejected("EFF.BEA.GK01", "임계 도달", wolf);
        }

        [Test]
        public void Test04_Gk03AndGk06_RequireActualEvolutionExperience()
        {
            var enemy = Enemy("E", SlotPosition.Front, hp: 30);
            var wolf = Ally(SlotPosition.Front, WolfId);
            var placedFinal = Ally(SlotPosition.Middle, FinalWolfId);
            ExpectRejected("EFF.BEA.GK03", "경험 없음", wolf);
            ExpectRejected("EFF.BEA.GK03", "최초 배치 최종형도 경험 없음", placedFinal);
            ExpectRejected("EFF.BEA.GK06", "살아 있는 진화 경험 아군 없음", enemy);
            NextRound();
            NextRound();
            NextRound();
            Assert.IsTrue(wolf.HasEvolved);
            int atk = wolf.Attack.FinalValue;
            Assert.AreEqual(PlayResult.Ok, Play("EFF.BEA.GK03", wolf));
            Assert.AreEqual(atk + 3, wolf.Attack.FinalValue);
            ExpectRejected("EFF.BEA.GK03", "개체당 1회", wolf);
            Assert.AreEqual(PlayResult.Ok, Play("EFF.BEA.GK06", enemy));
            Assert.AreEqual(22, enemy.CurrentHP);
        }

        [Test]
        public void Test04_Gk04_FirstValidEvolutionDraws2Once_RoundLimit_Expires()
        {
            var w1 = Ally(SlotPosition.Front, CubId);
            var w2 = Ally(SlotPosition.Middle, CubId);
            NextRound();
            int subs = _ctx.Triggers.ActiveSubscriptionCount;
            for (int i = 0; i < 6; i++) _ctx.Player.Deck.PlaceOnTop(new[] { NewCard(Plain) });
            Assert.AreEqual(PlayResult.Ok, Play("EFF.BEA.GK04"));
            ExpectRejected("EFF.BEA.GK04", "같은 라운드 등록 2회");
            int hand = _ctx.Player.Deck.Hand.Count;
            _ctx.EndTurn();
            Assert.AreEqual(WolfId, w1.DataId);
            Assert.AreEqual(WolfId, w2.DataId, "두 기 진화");
            Assert.AreEqual(subs, _ctx.Triggers.ActiveSubscriptionCount, "발동·만료 뒤 구독 해제");
            _ctx.BeginTurn();
            _ctx.Player.ResetCrystalForTurn();
            Assert.AreEqual(PlayResult.Ok, Play("EFF.BEA.GK04"), "다음 라운드 새 등록");
        }

        [Test]
        public void Test04_Gk04_DrawExactlyTwoOnFirstEvolution()
        {
            Ally(SlotPosition.Front, CubId);
            Ally(SlotPosition.Middle, CubId);
            NextRound();
            for (int i = 0; i < 6; i++) _ctx.Player.Deck.PlaceOnTop(new[] { NewCard(Plain) });
            Assert.AreEqual(PlayResult.Ok, Play("EFF.BEA.GK04"));
            _ctx.Player.Deck.DiscardHand();
            int drawBefore = _ctx.Player.Deck.DrawPile.Count;
            _ctx.EndRound();
            Assert.IsTrue(_ctx.Allies.All(a => a.DataId == WolfId), "두 기 진화: " + string.Join(",", _ctx.Allies.Select(a => a.DataId)));
            Assert.AreEqual(drawBefore - 2, _ctx.Player.Deck.DrawPile.Count, "첫 진화 1회만 드로우 2");
        }

        [Test]
        public void Test04_Gk04_NoEvolution_ExpiresWithoutDraw()
        {
            Ally(SlotPosition.Front, CubId);
            int subs = _ctx.Triggers.ActiveSubscriptionCount;
            for (int i = 0; i < 6; i++) _ctx.Player.Deck.PlaceOnTop(new[] { NewCard(Plain) });
            Assert.AreEqual(PlayResult.Ok, Play("EFF.BEA.GK04"), "소환 라운드: 이번 라운드 진화 없음");
            _ctx.Player.Deck.DiscardHand();
            int drawBefore = _ctx.Player.Deck.DrawPile.Count;
            _ctx.EndRound();
            Assert.AreEqual(drawBefore, _ctx.Player.Deck.DrawPile.Count);
            Assert.AreEqual(subs, _ctx.Triggers.ActiveSubscriptionCount, "미소비 등록 만료");
            _ctx.BeginTurn();
            _ctx.Player.Deck.DiscardHand();
            int next = _ctx.Player.Deck.DrawPile.Count;
            _ctx.EndRound();
            Assert.AreEqual(WolfId, _ctx.Allies[0].DataId, "다음 라운드 진화");
            Assert.AreEqual(next, _ctx.Player.Deck.DrawPile.Count, "만료된 등록은 발동하지 않음");
        }

        // ================= TEST-05 F7 예외·회수 (RT89-04) =================

        [Test]
        public void Test05_Gk08_RecallsOriginalMonster_NoRootLimit()
        {
            for (int i = 0; i < 4; i++)
            {
                var monster = InDiscard(WolfId);
                var card = InHand(CardOf("EFF.BEA.GK08"));
                Assert.AreEqual(PlayResult.Ok, PlayCard(card, chosen: monster), "루트 한도 없음: " + i);
                Assert.AreEqual(CardZone.Hand, monster.Zone);
                Assert.AreEqual(WolfId, monster.CardId, "원본 카드 정체성 유지");
                Assert.AreEqual(CardZone.ExhaustPile, card.Zone);
                _ctx.Player.Deck.DiscardFromHand(monster);
                _ctx.Player.Deck.DiscardFromHand(monster);
            }
        }

        [Test]
        public void Test05_Gk08_ExclusionsAndHandFull()
        {
            ExpectRejected("EFF.BEA.GK08", "선택 없음");
            ExpectRejected("EFF.BEA.GK08", "스킬 카드", chosen: InDiscard(CommonSkill));
            var generated = NewCard(WolfId);
            generated.IsFromRunDeck = false;
            _ctx.Player.Deck.AddGeneratedToDiscard(generated);
            ExpectRejected("EFF.BEA.GK08", "전투 생성 카드", chosen: generated);
            var fusion = InDiscard(WolfId);
            fusion.FromFusion = true;
            ExpectRejected("EFF.BEA.GK08", "융합 결과", chosen: fusion);
            var monster = InDiscard(WolfId);
            ResolveAfter("EFF.BEA.GK08", new CardPlay { ChosenCard = monster }, c =>
            {
                while (c.Player.Deck.Hand.Count < RuntimeDeck.HandLimit) InHand(Plain);
            });
            Assert.AreEqual(CardZone.DiscardPile, monster.Zone, "손패 상한 → 이동·넘침 없음");
            Assert.IsTrue(Diagnosed("CompositeSkipped:EFF.BEA.GK08:HandFull"));
        }

        // ================= TEST-06 진화·부활 (RT89-05) =================

        private RuntimeCard DeadAllyCard(string monsterId, SlotPosition pos)
        {
            var ally = Ally(pos, monsterId);
            var card = ally.SourceCard;
            Kill(ally);
            Assert.AreEqual(CardZone.DiscardPile, card.Zone);
            Assert.IsNotNull(card.DeathMark);
            return card;
        }

        [Test]
        public void Test06_Rk01_RevivesEligibleOriginal_NotAHealEvent()
        {
            var card = DeadAllyCard(Reviver, SlotPosition.Front);
            ExpectRejected("EFF.HOL.RK01", "대상 없음");
            ExpectRejected("EFF.HOL.RK01", "몬스터 카드 아님", revive: new[] { InDiscard(CommonSkill) });
            Assert.AreEqual(PlayResult.Ok, Play("EFF.HOL.RK01", revive: new[] { card }));
            var revived = _ctx.Allies.Single(a => !a.IsDead && ReferenceEquals(a.SourceCard, card));
            Assert.AreEqual(revived.MaxHP.FinalValue, revived.CurrentHP);
            Assert.AreEqual(0, revived.Shield, "RK01은 onRevived 없음");
            Assert.IsTrue(Of(Last, BattleEventKind.Revived).Any());
            Assert.IsFalse(Of(Last, BattleEventKind.Healed).Any(), "부활은 회복 사건 아님");
        }

        [Test]
        public void Test06_Rk02_OriginalDefinitionCostAtMost1()
        {
            var cheap = DeadAllyCard(Cheap, SlotPosition.Front);
            var pricey = DeadAllyCard(Reviver, SlotPosition.Middle);
            pricey.Cost = 0;
            ExpectRejected("EFF.HOL.RK02", "원본 정의 비용 2 (일시 비용 무시)", revive: new[] { pricey });
            Assert.AreEqual(PlayResult.Ok, Play("EFF.HOL.RK02", revive: new[] { cheap }));
        }

        [Test]
        public void Test06_Rk03_ShieldOnRevivedResult_OnlyOnActualSuccess()
        {
            var card = DeadAllyCard(Cheap, SlotPosition.Front);
            Assert.AreEqual(PlayResult.Ok, Play("EFF.HOL.RK03", revive: new[] { card }));
            var revived = _ctx.Allies.Single(a => !a.IsDead && ReferenceEquals(a.SourceCard, card));
            Assert.AreEqual(6, revived.Shield);

            var lost = DeadAllyCard(Cheap, SlotPosition.Middle);
            var mark = lost.DeathMark;
            var def = _ctx.Cards.Get(CardOf("EFF.HOL.RK03"));
            var play = new CardPlay { Def = def, Card = NewCard(def.Id), ReviveTargets = new[] { lost } };
            _ctx.ExecuteJudgment(new JudgmentInputRecord("Imp089Inject"), c =>
            {
                c.Player.Deck.ReturnToHand(lost);
                c.Queue.EnqueueMain(new ReviveAction { Card = lost, ExpectedMark = mark });
                CardEffects.For(def).Enqueue(c, play);
            }, JudgmentInputKind.System);
            Assert.IsFalse(_ctx.Allies.Any(a => !a.IsDead && ReferenceEquals(a.SourceCard, lost)), "부활 실패");
            Assert.IsTrue(Diagnosed("CompositeSkipped:EFF.HOL.RK03:NotRevived"), "부활 실패 → onRevived 없음");
        }

        [Test]
        public void Test06_Rk04_OwnOnReviveTraitOnly_HookFailClosed()
        {
            var own = DeadAllyCard(Reviver, SlotPosition.Front);
            var support = DeadAllyCard(Supporter, SlotPosition.Middle);
            var plain = DeadAllyCard(Cheap, SlotPosition.Back);
            ExpectRejected("EFF.HOL.RK04", "다른 아군 부활 지원 특성만", revive: new[] { support });
            ExpectRejected("EFF.HOL.RK04", "특성 없음", revive: new[] { plain });
            Assert.AreEqual(PlayResult.Ok, Play("EFF.HOL.RK04", revive: new[] { own }));
            var revived = _ctx.Allies.Single(a => !a.IsDead && ReferenceEquals(a.SourceCard, own));
            Assert.AreEqual(3, revived.Shield);

            var ctx = NewBattle(5, out _);
            ctx.Cards.Add(Official("EFF.HOL.RK04", new OfficialCompositeSkillFamily()));
            var ally = Ally(SlotPosition.Front, Reviver, ctx);
            var card = ally.SourceCard;
            ctx.ExecuteJudgment(new JudgmentInputRecord("Kill", ally.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction { Source = ctx.Player, Target = ally, BaseDamage = 999, IgnoreDefense = true, IgnoreShield = true }),
                JudgmentInputKind.System);
            Assert.AreNotEqual(PlayResult.Ok, Play("EFF.HOL.RK04", revive: new[] { card }, ctx: ctx), "특성 훅 없음 → fail-closed");
        }

        [Test]
        public void Test06_Revive_NoSlotOrNonHolRejected()
        {
            var card = DeadAllyCard(Cheap, SlotPosition.Front);
            foreach (var pos in new[] { SlotPosition.Front, SlotPosition.Middle, SlotPosition.Back, SlotPosition.Extra1 })
                if (_ctx.Field.At(TeamType.Player, pos) == null) Ally(pos);
            Assert.IsFalse(_ctx.Field.AutoAllySlot().HasValue);
            ExpectRejected("EFF.HOL.RK01", "빈 칸 없음", revive: new[] { card });
        }

        // ================= TEST-07 다중 회복·한도 (RT89-05·07) =================

        [Test]
        public void Test07_Hk03_HealsDistinctTargetsInOrder()
        {
            var a = Ally(SlotPosition.Front);
            var b = Ally(SlotPosition.Middle);
            a.CurrentHP = 2;
            b.CurrentHP = 9;
            ExpectRejected("EFF.HOL.HK03", "중복 대상", a, a);
            ExpectRejected("EFF.HOL.HK03", "회복 불가 대상 포함", a, Ally(SlotPosition.Back));
            Assert.AreEqual(PlayResult.Ok, Play("EFF.HOL.HK03", a, b));
            Assert.AreEqual(6, a.CurrentHP);
            Assert.AreEqual(10, b.CurrentHP, "최대 HP까지");
            var heals = Of(Last, BattleEventKind.Healed).ToList();
            Assert.AreEqual(2, heals.Count);
            Assert.AreEqual(a.EntityId, heals[0].TargetEntityId, "선택 순서");
            Assert.AreEqual(b.EntityId, heals[1].TargetEntityId);
            a.CurrentHP = 3;
            Assert.AreEqual(PlayResult.Ok, Play("EFF.HOL.HK03", a), "대상 1기");
            Assert.AreEqual(7, a.CurrentHP);
        }

        [Test]
        public void Test07_Hk03_SecondTargetGone_FirstStillHealed()
        {
            var a = Ally(SlotPosition.Front);
            var b = Ally(SlotPosition.Middle);
            a.CurrentHP = 2;
            b.CurrentHP = 2;
            ResolveAfter("EFF.HOL.HK03", new CardPlay { Target = a, SelectedAttackerOrAlly = b }, c => KillFirst(c, b));
            Assert.AreEqual(6, a.CurrentHP);
            Assert.AreEqual(1, Of(Last, BattleEventKind.Healed).Count());
            Assert.IsTrue(Of(Last, BattleEventKind.Diagnostic).Any(e => (e.DetailCode ?? "").StartsWith("InvalidTarget:")));
        }

        [Test]
        public void Test07_LimitsAreDistinct_EntityStageRound()
        {
            var cub = Ally(SlotPosition.Front, CubId);
            Assert.AreEqual(PlayResult.Ok, Play("EFF.BEA.SK08", cub));
            NextRound();
            Assert.AreEqual(PlayResult.Ok, Play("EFF.BEA.GK01", cub));
            Assert.AreEqual(PlayResult.Ok, Play("EFF.BEA.GK04"));
            NextRound();
            Assert.AreEqual(WolfId, cub.DataId);
            ExpectRejected("EFF.BEA.SK08", "OncePerEntity는 진화 뒤에도 유지", cub);
            Assert.AreEqual(PlayResult.Ok, Play("EFF.BEA.GK01", cub), "OncePerStage는 새 단계에서 다시");
            Assert.AreEqual(PlayResult.Ok, Play("EFF.BEA.GK04"), "Round는 다음 라운드에 다시");
            Kill(cub);
            var again = Ally(SlotPosition.Front, CubId);
            NextRound();
            Assert.AreEqual(PlayResult.Ok, Play("EFF.BEA.SK08", again), "재소환은 새 개체");
        }

        // ================= TEST-08 F22·공통 계약 (RT89-06·08) =================

        [Test]
        public void Test08_G23_RecallsCommonSkill_SelfExhausted()
        {
            ExpectRejected("EFF.COM.G23", "후보 없음");
            ExpectRejected("EFF.COM.G23", "클래스 스킬", chosen: InDiscard(ClassSkill));
            ExpectRejected("EFF.COM.G23", "몬스터", chosen: InDiscard(Plain));
            ExpectRejected("EFF.COM.G23", "저주", chosen: InDiscard(Curse));
            var common = InDiscard(CommonSkill);
            var g23 = InHand(CardOf("EFF.COM.G23"));
            Assert.AreEqual(PlayResult.Ok, PlayCard(g23, chosen: common));
            Assert.AreEqual(CardZone.Hand, common.Zone);
            Assert.AreEqual(CardZone.ExhaustPile, g23.Zone);
            ExpectRejected("EFF.COM.G23", "사용한(소멸) G23은 회수 불가", chosen: g23);
            var unused = InDiscard(CardOf("EFF.COM.G23"));
            Assert.AreEqual(PlayResult.Ok, Play("EFF.COM.G23", chosen: unused), "미사용 G23은 회수 가능");
            Assert.AreEqual(CardZone.Hand, unused.Zone);
        }

        [Test]
        public void Test08_G23_HandFullKeepsCostAndExhaust()
        {
            var common = InDiscard(CommonSkill);
            ResolveAfter("EFF.COM.G23", new CardPlay { ChosenCard = common }, c =>
            {
                while (c.Player.Deck.Hand.Count < RuntimeDeck.HandLimit) InHand(Plain);
            });
            Assert.AreEqual(CardZone.DiscardPile, common.Zone);
            Assert.IsTrue(Diagnosed("CompositeSkipped:EFF.COM.G23:HandFull"));
        }

        [Test]
        public void Test08_PreUseRejectionsChangeNothing()
        {
            var ally = Ally(SlotPosition.Front);
            var enemy = Enemy("E", SlotPosition.Front);
            ExpectRejected("EFF.ELE.SK03", "선택 카드 금지", enemy, ally, chosen: InHand(CommonSkill));
            ExpectRejected("EFF.ELE.SK03", "적 대신 아군", ally, ally);
            ExpectRejected("EFF.HOL.HK03", "대상 없음");
            ExpectRejected("EFF.BEA.GK06", "적 선택 누락");
            ExpectRejected("EFF.HOL.RK01", "부활 대상 2장 (상한 1)", revive: new[] { DeadAllyCard(Cheap, SlotPosition.Middle), DeadAllyCard(Cheap, SlotPosition.Back) });
        }

        [Test]
        public void Test08_ClassAbility_HealReviveEvolutionOwnersOnly()
        {
            foreach (var (id, ability) in new[] { ("EFF.HOL.HK01", ClassAbility.CombatHeal), ("EFF.HOL.HK03", ClassAbility.CombatHeal),
                         ("EFF.HOL.HK04", ClassAbility.CombatHeal), ("EFF.HOL.RK01", ClassAbility.Revive), ("EFF.BEA.GK01", ClassAbility.Evolution) })
            {
                var handler = CardEffects.For(_ctx.Cards.Get(CardOf(id)));
                Assert.AreEqual(ability, handler.RequiredClassAbility, id);
            }
            var foreign = Official("EFF.HOL.HK01");
            foreign.Class = "NEC";
            foreign.Id = "IMP089_FOREIGN_HEAL";
            _ctx.Cards.Add(foreign);
            var ally = Ally(SlotPosition.Front);
            ally.CurrentHP = 2;
            var card = InHand(foreign.Id);
            _ctx.Player.CurrentCrystal += card.Cost;
            var before = Take();
            AssertRejected(_ctx.PlayCard(new CardPlay { Card = card, Target = ally }), before, "회복 권한 없는 클래스");
        }

        // ================= TEST-09 기존 경로·인계 =================

        [Test]
        public void Test09_ExistingPaths_Imp088And082Kept()
        {
            var f1 = OfficialCards.CreateCardDefinition(Imp088OfficialData.Row(SchemaTableNames.CardDef, CardOf("EFF.COM.G05")), Imp088OfficialData.Row,
                new IOfficialCardEffectFamily[] { Family() });
            Assert.IsNull(f1.Official.ExtensionWorkId, "IMP-088 F1은 확장으로 가지 않는다");
            Assert.IsNotNull(f1.Official.Effect);
            var nec = Imp088OfficialData.Rows(SchemaTableNames.EffectDef).First(r => OfficialCardEffect.Classify(r) == OfficialEffectRuntimeOwner.Imp082Composite
                && TargetOf(r) == "SelectedDiscardCard");
            var necCard = OfficialCards.CreateCardDefinition(Imp088OfficialData.Row(SchemaTableNames.CardDef, CardOf(nec.Str("id"))), Imp088OfficialData.Row,
                new IOfficialCardEffectFamily[] { Family() });
            Assert.IsNotNull(necCard.OfficialComposite, "IMP-082 F7 카드 경계 유지");
            Assert.IsNull(necCard.Official);
        }

        [Test]
        public void Test09_CoreIndependence_NoUnityReferenceInNewCore()
        {
            string path = Path.Combine(Imp082OfficialData.RepoRoot(), "DarkLegion", "Assets", "_Project", "Scripts", "Core", "Cards", "OfficialCompositeSkillEffects.cs");
            string text = File.ReadAllText(path);
            StringAssert.DoesNotContain("UnityEngine", text);
            StringAssert.DoesNotContain("UnityEditor", text);
            StringAssert.DoesNotContain("Newtonsoft", text);
        }

        private sealed class RecordingSink : IBattleEventSink
        {
            public readonly List<JudgmentEventBatch> Batches = new List<JudgmentEventBatch>();
            public void OnJudgmentSettled(JudgmentEventBatch batch) => Batches.Add(batch);
        }
    }
}
