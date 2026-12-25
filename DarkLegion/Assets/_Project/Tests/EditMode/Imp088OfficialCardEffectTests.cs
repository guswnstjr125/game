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
    /// IMP-088 공식 staging 데이터 (`DarkLegion/CatalogStaging/*.xlsx` 전체). 전체 카탈로그 조립 없이 행 조회기로 카드 정의를 만든다.
    /// </summary>
    internal static class Imp088OfficialData
    {
        /// <summary>`RD-18` §6.17 IMP-088 배정 47종 (분류 D35 + C12).</summary>
        internal static readonly string[] AssignedEffectIds =
        {
            "EFF.NEC.SK01", "EFF.NEC.SK02", "EFF.NEC.SK04", "EFF.NEC.SK05", "EFF.NEC.SK06", "EFF.NEC.SK08",
            "EFF.NEC.GK01", "EFF.NEC.GK02", "EFF.NEC.GK03", "EFF.NEC.GK04", "EFF.NEC.GK05", "EFF.NEC.BLOOD_MARK",
            "EFF.ELE.SK01", "EFF.ELE.SK02", "EFF.ELE.SK06", "EFF.ELE.GK07",
            "EFF.BEA.SK01", "EFF.BEA.SK03", "EFF.BEA.SK04", "EFF.BEA.SK05", "EFF.BEA.SK06", "EFF.BEA.SK07", "EFF.BEA.GK02", "EFF.BEA.GK05",
            "EFF.HOL.SK01", "EFF.HOL.SK03", "EFF.HOL.SK04", "EFF.HOL.SK05", "EFF.HOL.SK08", "EFF.HOL.HK02",
            "EFF.COM.G02", "EFF.COM.G03", "EFF.COM.G04", "EFF.COM.G05", "EFF.COM.G06", "EFF.COM.G07", "EFF.COM.G08",
            "EFF.COM.G14", "EFF.COM.G16", "EFF.COM.G17", "EFF.COM.G18", "EFF.COM.G19",
            "EFF.CUR_001", "EFF.CUR_002", "EFF.CUR_003", "EFF.CUR_004", "EFF.CUR_005",
        };

        /// <summary>시작 스킬 6종: IMP-088은 F1·단일 해석기만 제공한다 (제품 시작 덱 연결은 IMP-044, 47종에 미포함).</summary>
        internal static readonly string[] StartSkillEffectIds =
            { "EFF.DAMAGE.BASE3", "EFF.SHIELD.ALLY4", "EFF.ATK.ROUND1", "EFF.ELE.IMBUE", "EFF.BEA.SEED", "EFF.HOL.LIGHT" };

        private static Dictionary<(string table, string id), DataRow> _rows;
        private static Dictionary<string, string> _cardByEffect;

        private static void Load()
        {
            if (_rows != null) return;
            var rows = new Dictionary<(string, string), DataRow>();
            var cardByEffect = new Dictionary<string, string>(StringComparer.Ordinal);
            string root = Path.Combine(Imp082OfficialData.RepoRoot(), "DarkLegion", "CatalogStaging");
            foreach (string path in Directory.GetFiles(root, "*.xlsx").OrderBy(p => p, StringComparer.Ordinal))
                foreach (var sheet in Imp038ClassStartDeckDataContractTests.ReadWorkbook(path))
                    foreach (var raw in sheet.Value)
                    {
                        if (!(raw.TryGetValue("id", out object rid) && rid is string sid)) continue;
                        var fields = raw.Where(kv => kv.Value != null).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
                        var row = new DataRow(fields);
                        rows[(sheet.Key, sid)] = row;
                        if (sheet.Key != SchemaTableNames.CardDef) continue;
                        if (row.TryGetRaw("effectId", out object e) && e is string single) cardByEffect[single] = sid;
                        if (row.Has("effectIds"))
                            foreach (var item in OfficialRows.List(row, "effectIds"))
                                if (item is string s && s != "Sacrifice") cardByEffect[s] = sid;
                    }
            _rows = rows;
            _cardByEffect = cardByEffect;
        }

        internal static DataRow Row(string table, string id)
        {
            Load();
            return _rows.TryGetValue((table, id), out var row) ? row : null;
        }

        internal static IEnumerable<DataRow> Rows(string table)
        {
            Load();
            return _rows.Where(kv => kv.Key.table == table).OrderBy(kv => kv.Key.id, StringComparer.Ordinal).Select(kv => kv.Value);
        }

        internal static string CardFor(string effectId)
        {
            Load();
            return _cardByEffect.TryGetValue(effectId, out string id) ? id : null;
        }

        internal static CardDefinition Card(string cardId) => OfficialCards.CreateCardDefinition(Row(SchemaTableNames.CardDef, cardId), Row);

        /// <summary>행을 바꾼 사본 (fail-closed 검사용). null 값은 필드 제거.</summary>
        internal static DataRow With(DataRow row, params (string field, object value)[] changes)
        {
            var map = row.Columns.ToDictionary(c => c, c => { row.TryGetRaw(c, out object v); return v; }, StringComparer.Ordinal);
            foreach (var (field, value) in changes)
            {
                if (value == null) map.Remove(field);
                else map[field] = value;
            }
            return new DataRow(map);
        }
    }

    /// <summary>
    /// IMP-088 (#354) 공식 카드 효과 실행 기반 및 단일·기본 복합 효과 (`RD-18` §6.1·§6.2·§6.4·§6.6·§6.8·§6.10·§6.17, `RD-15`).
    /// 카드 정의는 실제 공식 staging 행으로 만들고, 실행은 기존 CardPlay·BattleContext 경로로만 한다. 결과는 실제 적용량으로 검증한다.
    /// </summary>
    [Category("IMP_088")]
    public class Imp088OfficialCardEffectTests
    {
        private const string WolfId = "BEA_TEST_WOLF";
        private const string YoungWolfId = "BEA_TEST_YOUNG_WOLF";
        private const string FinalWolfId = "BEA_TEST_FINAL";
        private const string SpiritId = "ELE_TEST_SPIRIT";

        private BattleContext _ctx;
        private RecordingSink _sink;
        private int _nextId;

        [SetUp]
        public void SetUp() => _ctx = NewBattle(88, out _sink);

        private BattleContext NewBattle(int seed, out RecordingSink sink)
        {
            var ctx = new BattleContext(seed) { Cards = StageOneCards.Create() };
            foreach (string effectId in Imp088OfficialData.AssignedEffectIds.Concat(Imp088OfficialData.StartSkillEffectIds))
                ctx.Cards.Add(Imp088OfficialData.Card(Imp088OfficialData.CardFor(effectId)));
            ctx.Cards.Add(new CardDefinition { Id = WolfId, Class = "BEA", Type = CardType.Monster, Cost = 1, Hp = 10, Atk = 2, Def = 0 });
            ctx.Cards.Add(new CardDefinition { Id = YoungWolfId, Class = "BEA", Type = CardType.Monster, Cost = 1, Hp = 8, Atk = 1, Def = 0 });
            ctx.Cards.Add(new CardDefinition { Id = FinalWolfId, Class = "BEA", Type = CardType.Monster, Cost = 1, Hp = 20, Atk = 4, Def = 1 });
            ctx.Cards.Add(new CardDefinition
            {
                Id = SpiritId, Class = "ELE", Type = CardType.Monster, Cost = 1, Hp = 6, Atk = 1, Def = 0,
                ElementForms = new Dictionary<ElementKind, string>
                {
                    [ElementKind.Fire] = "RD15_C_ELE_NM05", [ElementKind.Water] = "RD15_C_ELE_NM06",
                    [ElementKind.Wind] = "RD15_C_ELE_NM07", [ElementKind.Earth] = "RD15_C_ELE_NM04"
                }
            });
            foreach (string form in new[] { "RD15_C_ELE_NM04", "RD15_C_ELE_NM05", "RD15_C_ELE_NM06", "RD15_C_ELE_NM07" })
                ctx.Cards.Add(new CardDefinition { Id = form, Class = "ELE", Type = CardType.Monster, Cost = 2, Hp = 9, Atk = 3, Def = 0 });
            var evolution = new EvolutionCatalog();
            evolution.AddStage(WolfId, 2);
            evolution.AddPath(WolfId, FinalWolfId, 100);
            evolution.AddStage(YoungWolfId, 2, requiresActivation: true);
            evolution.AddPath(YoungWolfId, WolfId, 100);
            ctx.Evolution = evolution;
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

        private static int Amount(string effectId) => Convert.ToInt32(((dynamic)GetRaw(Effect(effectId), "amount")));

        private static string ToJson(object value)
        {
            switch (value)
            {
                case null: return "null";
                case string s: return "\"" + s + "\"";
                case bool b: return b ? "true" : "false";
                case IReadOnlyDictionary<string, object> map:
                    return "{" + string.Join(",", map.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => "\"" + k.Key + "\":" + ToJson(k.Value))) + "}";
                case IReadOnlyList<object> list: return "[" + string.Join(",", list.Select(ToJson)) + "]";
                default: return Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        private static object GetRaw(DataRow row, string field)
        {
            row.TryGetRaw(field, out object v);
            return v;
        }

        private RuntimeCard InHand(string cardId, BattleContext ctx = null)
        {
            ctx = ctx ?? _ctx;
            var card = ctx.Cards.Get(cardId).CreateCard(++_nextId, false);
            card.IsFromRunDeck = true;
            Assert.IsTrue(ctx.Player.Deck.AddToHand(card), cardId);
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

        private RuntimeEnemy Enemy(string name, SlotPosition pos, int hp = 30, int atk = 1, int def = 0, bool boss = false, BattleContext ctx = null)
        {
            ctx = ctx ?? _ctx;
            var enemy = new RuntimeEnemy(name, "ENE_TEST", hp, atk, def, boss);
            Assert.IsTrue(boss ? ctx.Field.PlaceBoss(enemy, ctx) : ctx.Field.PlaceEnemy(enemy, pos, ctx));
            return enemy;
        }

        private PlayResult Play(string effectId, RuntimeUnit target = null, IReadOnlyList<RuntimeMonster> sacrifices = null, ElementKind? element = null,
            BattleContext ctx = null)
        {
            ctx = ctx ?? _ctx;
            var card = InHand(CardOf(effectId), ctx);
            ctx.Player.CurrentCrystal += card.Cost;
            return ctx.PlayCard(new CardPlay { Card = card, Target = target, Sacrifices = sacrifices, Element = element });
        }

        private void NextRound(BattleContext ctx = null)
        {
            ctx = ctx ?? _ctx;
            ctx.EndTurn();
            ctx.BeginTurn();
            ctx.Player.ResetCrystalForTurn();
        }

        private JudgmentEventBatch Last => _sink.Batches[_sink.Batches.Count - 1];

        private static int IndexOf(JudgmentEventBatch batch, Func<BattleEventRecord, bool> where)
        {
            for (int i = 0; i < batch.Events.Count; i++)
                if (where(batch.Events[i])) return i;
            return -1;
        }

        private sealed class Snapshot
        {
            public int Crystal, NextEvent, NextJu, Batches, Hand, Discard, Exhaust, Allies, PlayerHp, PlayerShield;
            public long Rng;
            public string Units;
        }

        private Snapshot Take() => new Snapshot
        {
            Crystal = _ctx.Player.CurrentCrystal, NextEvent = _ctx.Events.NextEventSequence, NextJu = _ctx.Events.NextJuSequence,
            Batches = _sink.Batches.Count, Hand = _ctx.Player.Deck.Hand.Count, Discard = _ctx.Player.Deck.DiscardPile.Count,
            Exhaust = _ctx.Player.Deck.ExhaustPile.Count, Allies = _ctx.Allies.Count, PlayerHp = _ctx.Player.CurrentHP,
            PlayerShield = _ctx.Player.Shield, Rng = _ctx.Random.ConsumedCount,
            Units = string.Join(";", _ctx.Allies.Cast<RuntimeUnit>().Concat(_ctx.Enemies).Select(u =>
                $"{u.UnitId}:{u.CurrentHP}/{u.MaxHP.FinalValue}/{u.Attack.FinalValue}/{u.EffectiveDefense}/{u.Shield}/"
                + string.Join(",", u.Statuses.Snapshot().OrderBy(kv => kv.Key).Select(kv => kv.Key + "=" + kv.Value))))
        };

        private void AssertUnchanged(Snapshot before, string because)
        {
            var after = Take();
            foreach (var f in typeof(Snapshot).GetFields())
                Assert.AreEqual(f.GetValue(before), f.GetValue(after), because + ": " + f.Name);
        }

        // ================= TEST-01 47종 추적 (RT88-AC-01~08 공통) =================

        [Test]
        public void Test01_Trace_47AssignedEffects_MatchRd18OwnerAndBuildFromOfficialRows()
        {
            Assert.AreEqual(47, Imp088OfficialData.AssignedEffectIds.Distinct().Count());
            // RD-18 §6.17 추적표: 주 구현 IMP-088 = 정확히 47종, 시작 스킬 6종은 "기존 실행기 (IMP-088 F1 해석기 제공)".
            string doc = File.ReadAllText(Path.Combine(Imp082OfficialData.RepoRoot(), "docs", "redesign", "RD-18_데이터_구조_및_검증_설계.md"));
            var owners = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (Match m in Regex.Matches(doc, @"^\| `(EFF\.[^`]+)` \| ([A-D]) \| [^|]+\| [^|]+\| [^|]+\| ([^|]+) \|", RegexOptions.Multiline))
                owners[m.Groups[1].Value] = m.Groups[3].Value.Trim();
            CollectionAssert.AreEquivalent(Imp088OfficialData.AssignedEffectIds, owners.Where(kv => kv.Value == "IMP-088").Select(kv => kv.Key));
            foreach (string id in Imp088OfficialData.StartSkillEffectIds)
                Assert.AreEqual("기존 실행기 (IMP-088 F1 해석기 제공)", owners[id], id);
            // 각 효과: 실행 담당 IMP-088, 공식 카드 행으로 실행 정의가 만들어지고 효과 ID·카드 순서가 보존된다.
            foreach (string id in Imp088OfficialData.AssignedEffectIds.Concat(Imp088OfficialData.StartSkillEffectIds))
            {
                Assert.AreEqual(OfficialEffectRuntimeOwner.Imp088, OfficialCardEffect.Classify(Effect(id)), id);
                var def = _ctx.Cards.Get(CardOf(id));
                Assert.IsNotNull(def.Official, id);
                Assert.AreEqual(id, def.Official.Effect.EffectId, id);
                Assert.AreEqual(id, def.Official.EffectIds.Last(), id);
                Assert.IsNull(def.OfficialComposite, id + ": IMP-082 경계가 아니다");
            }
        }

        [Test]
        public void Test01_Trace_ClassifyAll195_OnlyImp088And082ShapesAccepted()
        {
            var all = Imp088OfficialData.Rows(SchemaTableNames.EffectDef).ToList();
            Assert.AreEqual(209, all.Count, "staging EffectDef 209행 (시작 유물 4 포함)");
            var imp088 = all.Where(r => OfficialCardEffect.Classify(r) == OfficialEffectRuntimeOwner.Imp088).Select(r => r.Str("id")).ToList();
            var expectedIds = Imp088OfficialData.AssignedEffectIds.Concat(Imp088OfficialData.StartSkillEffectIds).ToList();
            CollectionAssert.AreEquivalent(expectedIds, imp088,
                "IMP-088이 받는 형태는 배정 47종 + 시작 스킬 6종뿐 (다른 작업의 효과는 fail-closed). 추가: "
                + string.Join(",", imp088.Except(expectedIds)) + " 누락: " + string.Join(",", expectedIds.Except(imp088)));
            var imp082 = all.Where(r => OfficialCardEffect.Classify(r) == OfficialEffectRuntimeOwner.Imp082Composite).Select(r => r.Str("id")).ToList();
            CollectionAssert.IsSubsetOf(new[] { "EFF.NEC.SK03", "EFF.NEC.SK07", "EFF.NEC.GK06", "EFF.NEC.GK07", "EFF.NEC.GK08" }, imp082);
        }

        [Test]
        public void Test01_Trace_OfficialValuesMatchRd15Table()
        {
            // 공식 수치·대상 (RD-15·RD-18 표). 데이터가 바뀌면 실패한다 (수치 발명·변경 없음).
            var expected = new (string id, OfficialEffectKind kind, OfficialTargetScope scope, int amount, OfficialEffectTrigger trigger)[]
            {
                ("EFF.NEC.SK01", OfficialEffectKind.Shield, OfficialTargetScope.AllyOne, 5, OfficialEffectTrigger.CardPlayConfirmed),
                ("EFF.NEC.SK02", OfficialEffectKind.ApplyStatus, OfficialTargetScope.EnemyOne, 2, OfficialEffectTrigger.CardPlayConfirmed),
                ("EFF.NEC.SK04", OfficialEffectKind.ApplyStatus, OfficialTargetScope.EnemyOne, 1, OfficialEffectTrigger.CardPlayConfirmed),
                ("EFF.NEC.SK05", OfficialEffectKind.Draw, OfficialTargetScope.PlayerHand, 2, OfficialEffectTrigger.CardPlayConfirmed),
                ("EFF.NEC.SK06", OfficialEffectKind.Shield, OfficialTargetScope.AllLivingAllyMonsters, 3, OfficialEffectTrigger.CardPlayConfirmed),
                ("EFF.NEC.SK08", OfficialEffectKind.Damage, OfficialTargetScope.EnemyOne, 6, OfficialEffectTrigger.CardPlayConfirmed),
                ("EFF.NEC.GK01", OfficialEffectKind.Draw, OfficialTargetScope.PlayerHand, 2, OfficialEffectTrigger.SacrificeSucceeded),
                ("EFF.NEC.GK02", OfficialEffectKind.CreateToken, OfficialTargetScope.EmptyAllySlots, 2, OfficialEffectTrigger.CardPlayConfirmed),
                ("EFF.NEC.GK03", OfficialEffectKind.Damage, OfficialTargetScope.AllEnemyMonsters, 4, OfficialEffectTrigger.SacrificeSucceeded),
                ("EFF.NEC.GK04", OfficialEffectKind.CrystalGain, OfficialTargetScope.NextPlayerTurnCrystal, 2, OfficialEffectTrigger.SacrificeSucceeded),
                ("EFF.NEC.GK05", OfficialEffectKind.ApplyStatus, OfficialTargetScope.EnemyOne, 3, OfficialEffectTrigger.SacrificeSucceeded),
                ("EFF.ELE.SK01", OfficialEffectKind.ApplyStatus, OfficialTargetScope.EnemyOne, 3, OfficialEffectTrigger.CardPlayConfirmed),
                ("EFF.ELE.SK02", OfficialEffectKind.Shield, OfficialTargetScope.AllyOne, 5, OfficialEffectTrigger.CardPlayConfirmed),
                ("EFF.ELE.SK06", OfficialEffectKind.ApplyStatus, OfficialTargetScope.AllEnemyMonsters, 2, OfficialEffectTrigger.CardPlayConfirmed),
                ("EFF.ELE.GK07", OfficialEffectKind.Shield, OfficialTargetScope.SelectedLivingAllyFusionResult, 7, OfficialEffectTrigger.CardPlayConfirmed),
                ("EFF.BEA.SK01", OfficialEffectKind.Damage, OfficialTargetScope.EnemyOne, 4, OfficialEffectTrigger.CardPlayConfirmed),
                ("EFF.BEA.SK03", OfficialEffectKind.ApplyStatus, OfficialTargetScope.AllEnemyMonsters, 1, OfficialEffectTrigger.CardPlayConfirmed),
                ("EFF.BEA.SK05", OfficialEffectKind.Shield, OfficialTargetScope.AllyOne, 5, OfficialEffectTrigger.CardPlayConfirmed),
                ("EFF.BEA.SK06", OfficialEffectKind.ApplyStatus, OfficialTargetScope.EnemyOne, 2, OfficialEffectTrigger.CardPlayConfirmed),
                ("EFF.BEA.SK07", OfficialEffectKind.Damage, OfficialTargetScope.AllEnemyMonsters, 3, OfficialEffectTrigger.CardPlayConfirmed),
                ("EFF.BEA.GK02", OfficialEffectKind.Shield, OfficialTargetScope.SelectedEvolvableAlly, 7, OfficialEffectTrigger.CardPlayConfirmed),
                ("EFF.BEA.GK05", OfficialEffectKind.Shield, OfficialTargetScope.AllEvolvableAllies, 4, OfficialEffectTrigger.CardPlayConfirmed),
                ("EFF.HOL.SK01", OfficialEffectKind.Shield, OfficialTargetScope.AllLivingAllyMonsters, 2, OfficialEffectTrigger.CardPlayConfirmed),
                ("EFF.HOL.SK03", OfficialEffectKind.Damage, OfficialTargetScope.EnemyOne, 7, OfficialEffectTrigger.CardPlayConfirmed),
                ("EFF.HOL.SK04", OfficialEffectKind.Damage, OfficialTargetScope.AllEnemyMonsters, 5, OfficialEffectTrigger.CardPlayConfirmed),
                ("EFF.HOL.SK05", OfficialEffectKind.Shield, OfficialTargetScope.AllLivingAllyMonsters, 5, OfficialEffectTrigger.CardPlayConfirmed),
                ("EFF.HOL.SK08", OfficialEffectKind.Shield, OfficialTargetScope.AllyOne, 7, OfficialEffectTrigger.CardPlayConfirmed),
                ("EFF.HOL.HK02", OfficialEffectKind.Heal, OfficialTargetScope.SelectedHealableAlly, 8, OfficialEffectTrigger.CardPlayConfirmed),
                ("EFF.COM.G02", OfficialEffectKind.Damage, OfficialTargetScope.EnemyOne, 5, OfficialEffectTrigger.CardPlayConfirmed),
                ("EFF.COM.G03", OfficialEffectKind.Damage, OfficialTargetScope.AllEnemyMonsters, 2, OfficialEffectTrigger.CardPlayConfirmed),
                ("EFF.COM.G04", OfficialEffectKind.Shield, OfficialTargetScope.AllyOne, 6, OfficialEffectTrigger.CardPlayConfirmed),
                ("EFF.COM.G06", OfficialEffectKind.RemoveStatus, OfficialTargetScope.SelectedAllyWithStatus, 0, OfficialEffectTrigger.CardPlayConfirmed),
                ("EFF.COM.G07", OfficialEffectKind.Draw, OfficialTargetScope.PlayerHand, 2, OfficialEffectTrigger.CardPlayConfirmed),
                ("EFF.COM.G08", OfficialEffectKind.CrystalGain, OfficialTargetScope.NextPlayerTurnCrystal, 1, OfficialEffectTrigger.CardPlayConfirmed),
                ("EFF.COM.G14", OfficialEffectKind.RemoveStatus, OfficialTargetScope.SelectedAllyWithStatus, 0, OfficialEffectTrigger.CardPlayConfirmed),
                ("EFF.COM.G16", OfficialEffectKind.ApplyStatus, OfficialTargetScope.EnemyOne, 2, OfficialEffectTrigger.CardPlayConfirmed),
                ("EFF.COM.G17", OfficialEffectKind.ApplyStatus, OfficialTargetScope.EnemyOne, 1, OfficialEffectTrigger.CardPlayConfirmed),
                ("EFF.COM.G18", OfficialEffectKind.Shield, OfficialTargetScope.AllLivingAllyMonsters, 3, OfficialEffectTrigger.CardPlayConfirmed),
                ("EFF.CUR_001", OfficialEffectKind.Damage, OfficialTargetScope.Player, 1, OfficialEffectTrigger.CardPlayConfirmed),
                ("EFF.CUR_002", OfficialEffectKind.ApplyStatus, OfficialTargetScope.Player, 2, OfficialEffectTrigger.OnDraw),
                ("EFF.CUR_003", OfficialEffectKind.ApplyStatus, OfficialTargetScope.AllyOne, 2, OfficialEffectTrigger.CardPlayConfirmed),
                ("EFF.CUR_004", OfficialEffectKind.Damage, OfficialTargetScope.Player, 3, OfficialEffectTrigger.OnDraw),
                ("EFF.CUR_005", OfficialEffectKind.Exhaust, OfficialTargetScope.RandomOtherEligibleHandCardByIdAsc, 1, OfficialEffectTrigger.CardPlayConfirmed),
                ("EFF.DAMAGE.BASE3", OfficialEffectKind.Damage, OfficialTargetScope.EnemyOne, 3, OfficialEffectTrigger.CardPlayConfirmed),
                ("EFF.SHIELD.ALLY4", OfficialEffectKind.Shield, OfficialTargetScope.AllyOne, 4, OfficialEffectTrigger.CardPlayConfirmed),
            };
            foreach (var (id, kind, scope, amount, trigger) in expected)
            {
                var e = _ctx.Cards.Get(CardOf(id)).Official.Effect;
                Assert.AreEqual(kind, e.Kind, id);
                Assert.AreEqual(scope, e.Scope, id);
                Assert.AreEqual(amount, e.Amount, id);
                Assert.AreEqual(trigger, e.Trigger, id);
            }
            // 43 단일 + 4 Composite (F1 무조건 3 + 무특성 1) = 47
            var kinds = Imp088OfficialData.AssignedEffectIds.Select(id => _ctx.Cards.Get(CardOf(id)).Official.Effect.Kind).ToList();
            Assert.AreEqual(43, kinds.Count(k => k != OfficialEffectKind.Composite));
            Assert.AreEqual(4, kinds.Count(k => k == OfficialEffectKind.Composite));
            Assert.AreEqual(StatusType.Bind, _ctx.Cards.Get(CardOf("EFF.NEC.SK04")).Official.Effect.Status);
            Assert.AreEqual(1, _ctx.Cards.Get(CardOf("EFF.NEC.SK05")).Official.Effect.RoundLimit);
            Assert.AreEqual(1, _ctx.Cards.Get(CardOf("EFF.NEC.GK01")).Official.Effect.RoundLimit);
            Assert.AreEqual("RD15_M_NEC_TK01", _ctx.Cards.Get(CardOf("EFF.NEC.GK02")).Official.Effect.Token.Id);
            CollectionAssert.AreEqual(new[] { "Sacrifice", "EFF.NEC.GK05" }, _ctx.Cards.Get(CardOf("EFF.NEC.GK05")).Official.EffectIds);
            Assert.IsTrue(_ctx.Cards.Get(CardOf("EFF.NEC.GK05")).Official.SacrificeFirst);
        }

        // ================= TEST-02 공통 해석기 (RT88-01) =================

        [Test]
        public void Test02_Interpreter_FailClosed_OnUnsupportedOrBrokenRows()
        {
            var g02 = Effect("EFF.COM.G02");
            DataRow Lookup(string t, string id) => Imp088OfficialData.Row(t, id);
            void Rejects(DataRow row, string because) =>
                Assert.Throws<OfficialCombatDataException>(() => OfficialCardEffect.FromRow(row, Lookup), because);
            Rejects(Imp088OfficialData.With(g02, ("kind", "Teleport")), "미등록 kind");
            Rejects(Imp088OfficialData.With(g02, ("targetScope", "AllEnemies")), "미등록 대상");
            Rejects(Imp088OfficialData.With(g02, ("applicationMode", "ModifyDelta")), "ModifyDelta");
            Rejects(Imp088OfficialData.With(g02, ("sourceFilter", "CurseDamageShieldable")), "필터 조합");
            Rejects(Imp088OfficialData.With(g02, ("triggerEvent", "OnDraw")), "비저주 OnDraw");
            Rejects(Imp088OfficialData.With(g02, ("entityCombatLimit", 1)), "미등록 루트 필드");
            Rejects(Imp088OfficialData.With(g02, ("amount", 0)), "양의 정수");
            Rejects(Imp088OfficialData.With(g02, ("amount", null)), "amount 누락");
            Rejects(Imp088OfficialData.With(Effect("EFF.NEC.SK02"), ("statusId", "STATUS_TAUNT")), "StatusDef 참조 없음");
            Rejects(Imp088OfficialData.With(Effect("EFF.NEC.GK02"), ("tokenId", "RD15_M_NEC_TK99")), "토큰 참조 없음");
            Rejects(Imp088OfficialData.With(Effect("EFF.NEC.SK05"), ("successRule", "CardMovedToHand")), "한도 규칙");
            Rejects(Imp088OfficialData.With(Effect("EFF.COM.G06"), ("amount", 2)), "RemoveAllStacks는 amount 없음");
            Rejects(Imp088OfficialData.With(Effect("EFF.CUR_005"), ("amount", 2)), "망각 1장");
            // F1 누수 차단 (FIX-08): NextRoundEnd·DefAdd는 G05·G19 전용
            Rejects(Imp088OfficialData.With(Effect("EFF.ATK.ROUND1"), ("branches",
                "[{\"target\":\"SelectedLivingAlly\",\"when\":{},\"steps\":[{\"op\":\"AllyAtkAdd\",\"amount\":1,\"duration\":\"NextRoundEnd\"}],\"limit\":\"ActiveSameDefinition\"}]")), "ROUND1 NextRoundEnd");
            Rejects(Imp088OfficialData.With(Effect("EFF.BEA.SK04"), ("branches",
                "[{\"target\":\"SelectedLivingAlly\",\"when\":{},\"steps\":[{\"op\":\"DefAdd\",\"amount\":2,\"duration\":\"RoundEnd\"}],\"limit\":\"ActiveSameDefinition\"}]")), "SK04 DefAdd");
            Rejects(Imp088OfficialData.With(Effect("EFF.COM.G19"), ("branches",
                "[{\"target\":\"SelectedLivingAlly\",\"when\":{},\"steps\":[{\"op\":\"DefAdd\",\"amount\":2,\"duration\":\"RoundEnd\"}]}]")), "한도 누락");
            Rejects(Imp088OfficialData.With(Effect("EFF.COM.G19"), ("displayName", "x"), ("limitScope", "Round")), "F1 루트 한도 금지");
            Rejects(Imp088OfficialData.With(Effect("EFF.ELE.IMBUE"), ("branches",
                ToJson(GetRaw(Effect("EFF.ELE.IMBUE"), "branches")).Replace("\"amount\":4,\"op\":\"Shield\"", "\"amount\":5,\"op\":\"Shield\""))), "강화표 불일치");
            Rejects(Imp088OfficialData.With(Effect("EFF.NEC.BLOOD_MARK"), ("branches",
                ToJson(GetRaw(Effect("EFF.NEC.BLOOD_MARK"), "branches")).Replace("FixedShieldable", "SkillDamageFormula"))), "followUp mode");

            // 카드 경계: Sacrifice 위치·OnDraw 카드 종류·EffectDef 누락
            var gk01Card = Imp088OfficialData.Row(SchemaTableNames.CardDef, CardOf("EFF.NEC.GK01"));
            Assert.Throws<OfficialCombatDataException>(() => OfficialCards.CreateCardDefinition(
                Imp088OfficialData.With(gk01Card, ("effectIds", null), ("effectId", "EFF.NEC.GK01")), Lookup), "SacrificeSucceeded는 Sacrifice 필요");
            Assert.Throws<OfficialCombatDataException>(() => OfficialCards.CreateCardDefinition(
                Imp088OfficialData.With(gk01Card, ("effectIds", "[\"Sacrifice\",\"EFF.COM.G07\"]")), Lookup), "희생 없는 효과에 Sacrifice");
            Assert.Throws<OfficialCombatDataException>(() => OfficialCards.CreateCardDefinition(
                Imp088OfficialData.With(Imp088OfficialData.Row(SchemaTableNames.CardDef, "CUR_002"), ("kind", "Skill")), Lookup), "OnDraw는 저주만");
            Assert.Throws<OfficialCombatDataException>(() => OfficialCards.CreateCardDefinition(
                Imp088OfficialData.With(Imp088OfficialData.Row(SchemaTableNames.CardDef, "RD15_C_G02"), ("effectId", "EFF.COM.G99")), Lookup), "EffectDef 없음");
            Assert.Throws<OfficialCombatDataException>(() => OfficialCards.CreateCardDefinition(
                Imp088OfficialData.Row(SchemaTableNames.CardDef, CardOf("EFF.ELE.SK03")), Lookup), "IMP-089 효과는 확장 없이 거부");
        }

        [Test]
        public void Test02_Interpreter_Imp082CompositePathKept()
        {
            var def = OfficialCards.CreateCardDefinition(Imp088OfficialData.Row(SchemaTableNames.CardDef, "RD15_C_NEC_SK03"), Imp088OfficialData.Row);
            Assert.IsNull(def.Official, "F6~F9는 IMP-082 경계");
            Assert.IsNotNull(def.OfficialComposite);
            Assert.AreEqual(OfficialCompositeFamily.F6, def.OfficialComposite.Effects.Single().Family);
            Assert.AreSame(def.OfficialComposite.Handler, CardEffects.For(def));
        }

        [Test]
        public void Test02_Interpreter_NoLegacyFallback_ForOfficialIdsSharingLegacyIds()
        {
            // CUR_001·CUR_003는 레거시 처리기가 있다. 공식 정의는 레거시 처리기로 대체하지 않는다.
            var cur001 = _ctx.Cards.Get("CUR_001");
            Assert.AreSame(cur001.Official.Handler, CardEffects.For(cur001));
            Assert.AreNotSame(CardEffects.For("CUR_001"), CardEffects.For(cur001));
            Assert.IsNull(CardEffects.For(_ctx.Cards.Get("CUR_002")), "사용 불가 저주는 동작 없음 (레거시 대체 없음)");
        }

        [Test]
        public void Test02_Interpreter_Deterministic_SameSeedSameEvents()
        {
            string Run()
            {
                var ctx = NewBattle(4242, out var sink);
                _nextId = 0;
                var ally = Ally(SlotPosition.Front, ctx: ctx);
                var enemy = Enemy("E1", SlotPosition.Middle, ctx: ctx);
                Enemy("E2", SlotPosition.Back, ctx: ctx);
                foreach (string id in new[] { "EFF.COM.G02", "EFF.BEA.SK07", "EFF.NEC.SK06", "EFF.ELE.SK06" })
                    Assert.AreEqual(PlayResult.Ok, Play(id, id == "EFF.COM.G02" ? enemy : null, ctx: ctx));
                Assert.AreEqual(PlayResult.Ok, Play("EFF.COM.G19", ally, ctx: ctx));
                InHand("NEC_MON_001", ctx);
                InHand("NEC_MON_002", ctx);
                InHand("RD15_C_G02", ctx);
                Assert.AreEqual(PlayResult.Ok, Play("EFF.CUR_005", ctx: ctx));
                return string.Join("|", sink.Batches.SelectMany(b => b.Events).Select(e => $"{e.Kind}:{e.Source}:{e.TargetEntityId}:{e.DeltaValue}:{e.AfterValue}:{e.DetailCode}"))
                    + "#" + string.Join(",", ctx.Player.Deck.ExhaustPile.Select(c => c.CardId));
            }
            Assert.AreEqual(Run(), Run());
        }

        // ================= TEST-03 단일 kind 실제 적용량 (RT88-02) =================

        private static readonly string[] SingleEnemyDamage = { "EFF.NEC.SK08", "EFF.BEA.SK01", "EFF.HOL.SK03", "EFF.COM.G02", "EFF.DAMAGE.BASE3" };
        private static readonly string[] AreaDamage = { "EFF.BEA.SK07", "EFF.HOL.SK04", "EFF.COM.G03" };
        private static readonly string[] SingleShield = { "EFF.NEC.SK01", "EFF.ELE.SK02", "EFF.BEA.SK05", "EFF.HOL.SK08", "EFF.COM.G04", "EFF.SHIELD.ALLY4" };
        private static readonly string[] AllShield = { "EFF.NEC.SK06", "EFF.HOL.SK01", "EFF.HOL.SK05", "EFF.COM.G18" };
        private static readonly string[] EnemyStatus = { "EFF.NEC.SK02", "EFF.NEC.SK04", "EFF.ELE.SK01", "EFF.BEA.SK06", "EFF.COM.G16", "EFF.COM.G17" };
        private static readonly string[] AreaStatus = { "EFF.ELE.SK06", "EFF.BEA.SK03" };

        [TestCaseSource(nameof(SingleEnemyDamage))]
        public void Test03_Damage_EnemyOne_AppliesOfficialAmount_NoCounter(string id)
        {
            var ally = Ally(SlotPosition.Front);
            var enemy = Enemy("E1", SlotPosition.Middle, hp: 30, atk: 5);
            var other = Enemy("E2", SlotPosition.Back, hp: 30);
            int playerHp = _ctx.Player.CurrentHP;
            Assert.AreEqual(PlayResult.Ok, Play(id, enemy));
            Assert.AreEqual(30 - Amount(id), enemy.CurrentHP, "실제 피해 = 공식 amount (DEF 0)");
            Assert.AreEqual(30, other.CurrentHP, "다른 적 무영향");
            Assert.AreEqual(playerHp, _ctx.Player.CurrentHP, "반격 없음");
            Assert.AreEqual(ally.MaxHP.FinalValue, ally.CurrentHP);
            Assert.IsTrue(Last.Events.Any(e => e.Kind == BattleEventKind.DamageApplied && e.Source == BattleEventSource.Skill && e.DetailCode == CardOf(id)));
        }

        [Test]
        public void Test03_Damage_EnemyOne_UsesSkillFormula_WithDefense()
        {
            var enemy = Enemy("E1", SlotPosition.Middle, hp: 30, def: 2);
            Assert.AreEqual(PlayResult.Ok, Play("EFF.HOL.SK03", enemy));
            Assert.AreEqual(30 - (7 - 2), enemy.CurrentHP, "기존 피해 공식 재사용: 7 − DEF 2");
        }

        [TestCaseSource(nameof(AreaDamage))]
        public void Test03_Damage_AllEnemyMonsters_LockedSet_BossBodyExcluded(string id)
        {
            var boss = Enemy("B", SlotPosition.Front, hp: 50, boss: true);
            var a = Enemy("E1", SlotPosition.Middle);
            var b = Enemy("E2", SlotPosition.Back);
            Assert.AreEqual(PlayResult.Ok, Play(id));
            int n = Amount(id);
            Assert.AreEqual(30 - n, a.CurrentHP);
            Assert.AreEqual(30 - n, b.CurrentHP);
            Assert.AreEqual(50, boss.CurrentHP, "독립 보스 본체 제외 (적 몬스터 집합)");
            Assert.IsTrue(Last.Events.Where(e => e.Kind == BattleEventKind.DamageApplied).All(e => e.Source == BattleEventSource.Area));
        }

        [Test]
        public void Test03_Damage_AllEnemyMonsters_SimultaneousDeathConfirmation()
        {
            var a = Enemy("E1", SlotPosition.Middle, hp: 2);
            var b = Enemy("E2", SlotPosition.Back, hp: 2);
            Assert.AreEqual(PlayResult.Ok, Play("EFF.COM.G03"));
            Assert.IsTrue(a.IsDead && b.IsDead);
            int lastDamage = Last.Events.ToList().FindLastIndex(e => e.Kind == BattleEventKind.DamageApplied);
            int firstDeath = IndexOf(Last, e => e.Kind == BattleEventKind.UnitDied);
            Assert.Less(lastDamage, firstDeath, "묶음 피해 적용 뒤 사망 확정 (RD05-W04)");
        }

        [TestCaseSource(nameof(SingleShield))]
        public void Test03_Shield_AllyOne_AppliesOfficialAmount(string id)
        {
            var a = Ally(SlotPosition.Front);
            var b = Ally(SlotPosition.Middle);
            Assert.AreEqual(PlayResult.Ok, Play(id, b));
            Assert.AreEqual(Amount(id), b.Shield);
            Assert.AreEqual(0, a.Shield);
        }

        [TestCaseSource(nameof(AllShield))]
        public void Test03_Shield_AllLivingAllies_AppliesToEach(string id)
        {
            var a = Ally(SlotPosition.Front);
            var b = Ally(SlotPosition.Back);
            Assert.AreEqual(PlayResult.Ok, Play(id));
            Assert.AreEqual(Amount(id), a.Shield);
            Assert.AreEqual(Amount(id), b.Shield);
            Assert.AreEqual(0, _ctx.Player.Shield, "플레이어 제외");
        }

        [TestCaseSource(nameof(EnemyStatus))]
        public void Test03_ApplyStatus_EnemyOne_AppliesOfficialStatusAndAmount(string id)
        {
            var enemy = Enemy("E1", SlotPosition.Middle);
            var other = Enemy("E2", SlotPosition.Back);
            var status = _ctx.Cards.Get(CardOf(id)).Official.Effect.Status.Value;
            Assert.AreEqual(PlayResult.Ok, Play(id, enemy));
            Assert.AreEqual(Amount(id), enemy.Statuses.Stacks(status), id + " " + status);
            Assert.AreEqual(0, other.Statuses.Stacks(status));
        }

        [TestCaseSource(nameof(AreaStatus))]
        public void Test03_ApplyStatus_AllEnemyMonsters_AppliesToEach(string id)
        {
            var a = Enemy("E1", SlotPosition.Middle);
            var b = Enemy("E2", SlotPosition.Back);
            var status = _ctx.Cards.Get(CardOf(id)).Official.Effect.Status.Value;
            Assert.AreEqual(PlayResult.Ok, Play(id));
            Assert.AreEqual(Amount(id), a.Statuses.Stacks(status));
            Assert.AreEqual(Amount(id), b.Statuses.Stacks(status));
        }

        [Test]
        public void Test03_Draw_G07_DrawsTwo_AndNec05RoundLimit()
        {
            foreach (int i in Enumerable.Range(0, 6)) _ctx.Player.Deck.PlaceOnTop(new[] { _ctx.Cards.Get("NEC_MON_001").CreateCard(1000 + i, false) });
            int hand = _ctx.Player.Deck.Hand.Count;
            Assert.AreEqual(PlayResult.Ok, Play("EFF.COM.G07"));
            Assert.AreEqual(hand + 2, _ctx.Player.Deck.Hand.Count, "G07 실제 손패 +2");
            hand = _ctx.Player.Deck.Hand.Count;
            Assert.AreEqual(PlayResult.Ok, Play("EFF.NEC.SK05"));
            Assert.AreEqual(hand + 2, _ctx.Player.Deck.Hand.Count, "SK05 실제 손패 +2");
            var second = InHand(CardOf("EFF.NEC.SK05"));
            _ctx.Player.CurrentCrystal += second.Cost;
            var before = Take();
            Assert.AreEqual(PlayResult.InvalidTarget, _ctx.PlayCard(new CardPlay { Card = second }), "동일 정의 라운드 1회");
            AssertUnchanged(before, "한도 거부");
            NextRound();
            Assert.AreEqual(PlayResult.Ok, Play("EFF.NEC.SK05"), "다음 라운드 재사용");
        }

        [Test]
        public void Test03_CrystalGain_G08_NextPlayerTurnOnly()
        {
            int now = _ctx.Player.CurrentCrystal;
            var card = InHand(CardOf("EFF.COM.G08"));
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay { Card = card }));
            Assert.AreEqual(now - card.Cost, _ctx.Player.CurrentCrystal, "이번 턴 Crystal 증가 없음");
            Assert.AreEqual(1, _ctx.Player.NextTurnCrystal);
            Assert.AreEqual(CardZone.ExhaustPile, card.Zone, "공식 exhaust");
            NextRound();
            Assert.AreEqual(RuntimePlayer.DefaultMaxCrystal + 1, _ctx.Player.CurrentCrystal, "다음 플레이어 턴 +1");
        }

        [Test]
        public void Test03_CreateToken_Gk02_CreatesUpToEmptySlots()
        {
            Ally(SlotPosition.Front);
            Ally(SlotPosition.Middle);
            Ally(SlotPosition.Back); // 아군 칸 4개 중 빈 칸 1
            Assert.AreEqual(PlayResult.Ok, Play("EFF.NEC.GK02"));
            var tokens = _ctx.Allies.Where(a => a.IsToken).ToList();
            Assert.AreEqual(1, tokens.Count, "실제 빈 슬롯 수 제한 (요청 2, 빈 슬롯 1)");
            Assert.AreEqual("RD15_M_NEC_TK01", tokens[0].DataId);
            var result = _ctx.OfficialTokenCreations.Single();
            Assert.AreEqual(2, result.Requested);
            Assert.AreEqual(1, result.Created);
            Assert.AreEqual(0, tokens[0].Shield, "onCreated 없음");
        }

        [Test]
        public void Test03_CreateToken_Gk02_TwoEmptySlots_CreatesTwo()
        {
            Ally(SlotPosition.Front);
            Ally(SlotPosition.Middle);
            Assert.AreEqual(PlayResult.Ok, Play("EFF.NEC.GK02"));
            Assert.AreEqual(2, _ctx.Allies.Count(a => a.IsToken));
        }

        [Test]
        public void Test03_Heal_Hk02_HealsOfficialAmountCapped()
        {
            var ally = Ally(SlotPosition.Front, "NEU_MON_007"); // HP 25
            ally.CurrentHP = 10;
            Assert.AreEqual(PlayResult.Ok, Play("EFF.HOL.HK02", ally));
            Assert.AreEqual(18, ally.CurrentHP, "Heal 8");
            ally.CurrentHP = 22;
            Assert.AreEqual(PlayResult.Ok, Play("EFF.HOL.HK02", ally));
            Assert.AreEqual(25, ally.CurrentHP, "최대 HP 상한");
        }

        [TestCase("EFF.COM.G06", StatusType.Poison, StatusType.Burn)]
        [TestCase("EFF.COM.G14", StatusType.Burn, StatusType.Poison)]
        public void Test03_RemoveStatus_RemovesAllStacksOfOfficialStatusOnly(string id, StatusType removed, StatusType kept)
        {
            var ally = Ally(SlotPosition.Front);
            ally.Statuses.Apply(removed, 5, _ctx);
            ally.Statuses.Apply(kept, 3, _ctx);
            Assert.AreEqual(PlayResult.Ok, Play(id, ally));
            Assert.AreEqual(0, ally.Statuses.Stacks(removed));
            Assert.AreEqual(3, ally.Statuses.Stacks(kept));
        }

        // ================= TEST-04 희생 + 단일 kind (RT88-02 원자성) =================

        [Test]
        public void Test04_Sacrifice_Gk01_DrawAfterActualSacrifice()
        {
            foreach (int i in Enumerable.Range(0, 4)) _ctx.Player.Deck.PlaceOnTop(new[] { _ctx.Cards.Get("NEC_MON_001").CreateCard(1000 + i, false) });
            var victim = Ally(SlotPosition.Front);
            int hand = _ctx.Player.Deck.Hand.Count;
            Assert.AreEqual(PlayResult.Ok, Play("EFF.NEC.GK01", victim));
            Assert.IsTrue(victim.IsDead);
            Assert.AreEqual(hand + 2, _ctx.Player.Deck.Hand.Count);
            int sacrifice = IndexOf(Last, e => e.Kind == BattleEventKind.UnitDied && e.Source == BattleEventSource.Sacrifice);
            int draw = IndexOf(Last, e => e.Kind == BattleEventKind.CardsDrawn);
            Assert.Less(sacrifice, draw, "희생 확정 뒤 드로우");
        }

        [Test]
        public void Test04_Sacrifice_Gk03_DamageAllEnemyMonsters()
        {
            var victim = Ally(SlotPosition.Front);
            var a = Enemy("E1", SlotPosition.Middle);
            var b = Enemy("E2", SlotPosition.Back);
            Assert.AreEqual(PlayResult.Ok, Play("EFF.NEC.GK03", victim));
            Assert.AreEqual(26, a.CurrentHP);
            Assert.AreEqual(26, b.CurrentHP);
        }

        [Test]
        public void Test04_Sacrifice_Gk04_NextTurnCrystal()
        {
            var victim = Ally(SlotPosition.Front);
            Assert.AreEqual(PlayResult.Ok, Play("EFF.NEC.GK04", victim));
            Assert.AreEqual(2, _ctx.Player.NextTurnCrystal);
        }

        [Test]
        public void Test04_Sacrifice_Gk05_SelectedEnemyPoison_ExplicitSacrifice()
        {
            var victim = Ally(SlotPosition.Front);
            var enemy = Enemy("E1", SlotPosition.Middle);
            Assert.AreEqual(PlayResult.Ok, Play("EFF.NEC.GK05", enemy, new[] { victim }));
            Assert.IsTrue(victim.IsDead);
            Assert.AreEqual(3, enemy.Statuses.Stacks(StatusType.Poison));
        }

        [Test]
        public void Test04_Sacrifice_InvalidSelection_RejectedWithZeroChange()
        {
            var victim = Ally(SlotPosition.Front);
            var enemy = Enemy("E1", SlotPosition.Middle);
            foreach (var (id, target, sacrifices, label) in new (string, RuntimeUnit, RuntimeMonster[], string)[]
            {
                ("EFF.NEC.GK05", enemy, null, "희생 대상 누락"),
                ("EFF.NEC.GK05", enemy, new RuntimeMonster[0], "희생 0"),
                ("EFF.NEC.GK05", victim, new[] { victim }, "적 대상 자리에 아군"),
                ("EFF.NEC.GK01", null, null, "희생 대상 없음"),
                ("EFF.NEC.GK04", enemy, null, "적을 희생 대상으로"),
            })
            {
                var card = InHand(CardOf(id));
                _ctx.Player.CurrentCrystal += card.Cost;
                var before = Take();
                Assert.AreNotEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay { Card = card, Target = target, Sacrifices = sacrifices }), label);
                AssertUnchanged(before, label);
                Assert.AreEqual(CardZone.Hand, card.Zone, label);
            }
        }

        [Test]
        public void Test04_Sacrifice_FailsAtExecution_NoEffect()
        {
            foreach (string id in new[] { "EFF.NEC.GK01", "EFF.NEC.GK03", "EFF.NEC.GK04", "EFF.NEC.GK05" })
            {
                var ctx = NewBattle(7, out var sink);
                foreach (int i in Enumerable.Range(0, 4)) ctx.Player.Deck.PlaceOnTop(new[] { ctx.Cards.Get("NEC_MON_001").CreateCard(2000 + i, false) });
                var victim = Ally(SlotPosition.Front, ctx: ctx);
                var enemy = Enemy("E1", SlotPosition.Middle, ctx: ctx);
                var card = InHand(CardOf(id), ctx);
                ctx.Player.CurrentCrystal += card.Cost;
                int hand = ctx.Player.Deck.Hand.Count;
                PlayResult result = PlayResult.InvalidPhase;
                ctx.ExecuteJudgment(new JudgmentInputRecord("Race"), c =>
                {
                    // 희생 Main보다 먼저 대상이 사망 → 실제 희생 0
                    c.Queue.EnqueueMain(new DamageAction { Target = victim, BaseDamage = 999, IgnoreDefense = true, IgnoreShield = true });
                    result = CardPlayer.Play(c, new CardPlay { Card = card, Target = id == "EFF.NEC.GK05" ? (RuntimeUnit)enemy : victim,
                        Sacrifices = id == "EFF.NEC.GK05" ? new[] { victim } : null });
                }, JudgmentInputKind.System);
                Assert.AreEqual(PlayResult.Ok, result, id);
                Assert.AreEqual(30, enemy.CurrentHP, id + ": 피해 0");
                Assert.AreEqual(0, enemy.Statuses.Stacks(StatusType.Poison), id + ": 상태 0");
                Assert.AreEqual(0, ctx.Player.NextTurnCrystal, id + ": Crystal 0");
                Assert.AreEqual(hand - 1, ctx.Player.Deck.Hand.Count, id + ": 드로우 0 (사용 카드만 이동)");
                Assert.IsTrue(sink.Batches.Last().Events.Any(e => e.DetailCode == $"CompositeSkipped:{id}:SacrificeFailed"), id);
            }
        }

        // ================= TEST-05 F1·DefAdd·시작 스킬 (RT88-03) =================

        [Test]
        public void Test05_G19_DefAdd_RoundEnd_NoStacking_ReapplyNextRound()
        {
            var ally = Ally(SlotPosition.Middle);
            int def = ally.EffectiveDefense;
            Assert.AreEqual(PlayResult.Ok, Play("EFF.COM.G19", ally));
            Assert.AreEqual(def + 2, ally.EffectiveDefense, "DEF +2");
            var again = InHand(CardOf("EFF.COM.G19"));
            _ctx.Player.CurrentCrystal += again.Cost;
            var before = Take();
            Assert.AreEqual(PlayResult.InvalidTarget, _ctx.PlayCard(new CardPlay { Card = again, Target = ally }), "ActiveSameDefinition 중첩 금지");
            AssertUnchanged(before, "재사용 거부");
            var enemy = Enemy("E1", SlotPosition.Middle, hp: 30, atk: 6);
            var hpBefore = ally.CurrentHP;
            _ctx.ExecuteJudgment(new JudgmentInputRecord("Hit"), c => c.Queue.EnqueueMain(new DamageAction
                { Source = enemy, Target = ally, BaseDamage = 6, IsEnemyAttack = true, IsDirectAttack = true }), JudgmentInputKind.System);
            Assert.AreEqual(hpBefore - (6 - (def + 2)), ally.CurrentHP, "피해 계산에 DEF +2 반영");
            NextRound();
            Assert.AreEqual(def, ally.EffectiveDefense, "부여 라운드 단계 9 만료");
            Assert.AreEqual(PlayResult.Ok, Play("EFF.COM.G19", ally), "만료 뒤 재적용");
            Assert.AreEqual(def + 2, ally.EffectiveDefense);
        }

        [Test]
        public void Test05_G05_AtkAdd_NextRoundEnd()
        {
            var ally = Ally(SlotPosition.Front);
            int atk = _ctx.EffectiveAttack(ally);
            Assert.AreEqual(PlayResult.Ok, Play("EFF.COM.G05", ally));
            Assert.AreEqual(atk + 2, _ctx.EffectiveAttack(ally));
            NextRound();
            Assert.AreEqual(atk + 2, _ctx.EffectiveAttack(ally), "R1 종료 유지");
            Assert.AreEqual(PlayResult.InvalidTarget, Play("EFF.COM.G05", ally), "활성 중 중첩·연장 없음");
            NextRound();
            Assert.AreEqual(atk, _ctx.EffectiveAttack(ally), "다음 라운드 단계 9 만료");
        }

        [TestCase("EFF.BEA.SK04", 2)]
        [TestCase("EFF.ATK.ROUND1", 1)]
        public void Test05_AtkAdd_RoundEnd(string id, int amount)
        {
            var ally = Ally(SlotPosition.Front);
            int atk = _ctx.EffectiveAttack(ally);
            Assert.AreEqual(PlayResult.Ok, Play(id, ally));
            Assert.AreEqual(atk + amount, _ctx.EffectiveAttack(ally));
            Assert.AreEqual(PlayResult.InvalidTarget, Play(id, ally), "ActiveSameDefinition");
            NextRound();
            Assert.AreEqual(atk, _ctx.EffectiveAttack(ally), "부여 라운드 종료 만료");
        }

        [Test]
        public void Test05_F1_DifferentDefinitionsCoexist()
        {
            var ally = Ally(SlotPosition.Front);
            int atk = _ctx.EffectiveAttack(ally);
            Assert.AreEqual(PlayResult.Ok, Play("EFF.ATK.ROUND1", ally));
            Assert.AreEqual(PlayResult.Ok, Play("EFF.BEA.SK04", ally));
            Assert.AreEqual(PlayResult.Ok, Play("EFF.COM.G05", ally));
            Assert.AreEqual(atk + 1 + 2 + 2, _ctx.EffectiveAttack(ally), "정의가 다르면 각각 적용");
        }

        [Test]
        public void Test05_HolLight_FullShield_BelowMaxHeal_Repeatable()
        {
            var ally = Ally(SlotPosition.Front, "NEU_MON_007"); // HP 25
            Assert.AreEqual(PlayResult.Ok, Play("EFF.HOL.LIGHT", ally));
            Assert.AreEqual(3, ally.Shield, "만피 → Shield 3");
            Assert.AreEqual(25, ally.CurrentHP);
            ally.CurrentHP = 20;
            Assert.AreEqual(PlayResult.Ok, Play("EFF.HOL.LIGHT", ally));
            Assert.AreEqual(24, ally.CurrentHP, "결손 → Heal 4");
            Assert.AreEqual(3, ally.Shield, "Shield 추가 없음");
            Assert.AreEqual(PlayResult.Ok, Play("EFF.HOL.LIGHT", ally), "HP 분기 반복 사용");
            Assert.AreEqual(25, ally.CurrentHP, "상한");
        }

        [Test]
        public void Test05_BeaSeed_Other_MaxHpAtkShield_OncePerEntity()
        {
            var ally = Ally(SlotPosition.Front);
            ally.CurrentHP = 7;
            int maxHp = ally.MaxHP.FinalValue, atk = ally.Attack.FinalValue;
            Assert.AreEqual(PlayResult.Ok, Play("EFF.BEA.SEED", ally));
            Assert.AreEqual(maxHp + 2, ally.MaxHP.FinalValue, "최대 HP +2");
            Assert.AreEqual(7, ally.CurrentHP, "현재 HP 보존");
            Assert.AreEqual(atk + 1, ally.Attack.FinalValue, "ATK +1");
            Assert.AreEqual(2, ally.Shield);
            var again = InHand(CardOf("EFF.BEA.SEED"));
            _ctx.Player.CurrentCrystal += again.Cost;
            var before = Take();
            Assert.AreEqual(PlayResult.InvalidTarget, _ctx.PlayCard(new CardPlay { Card = again, Target = ally }), "OncePerEntity");
            AssertUnchanged(before, "중복 거부");
            NextRound();
            Assert.AreEqual(atk + 1, ally.Attack.FinalValue, "EntityOrBattleEnd 유지");
            Assert.AreEqual(maxHp + 2, ally.MaxHP.FinalValue);
        }

        [Test]
        public void Test05_BeaSeed_UnseededYoungWolf_ActivatesEvolution_ThenRejected()
        {
            var wolf = Ally(SlotPosition.Front, YoungWolfId);
            int maxHp = wolf.MaxHP.FinalValue;
            Assert.IsFalse(wolf.EvolutionActivated);
            Assert.AreEqual(PlayResult.Ok, Play("EFF.BEA.SEED", wolf));
            Assert.IsTrue(wolf.EvolutionActivated, "어린 늑대 활성화 (기존 활성화 Main)");
            Assert.AreEqual(maxHp, wolf.MaxHP.FinalValue, "기타 분기 미적용");
            Assert.AreEqual(0, wolf.Shield);
            Assert.AreEqual(PlayResult.InvalidTarget, Play("EFF.BEA.SEED", wolf), "같은 개체 중복 거부");
        }

        [Test]
        public void Test05_EleImbue_Enhancement_And_Transform_ViaExistingImbue()
        {
            var ally = Ally(SlotPosition.Front);
            int atk = ally.Attack.FinalValue;
            Assert.AreEqual(PlayResult.Ok, Play("EFF.ELE.IMBUE", ally, element: ElementKind.Fire));
            Assert.AreEqual(atk + 1, ally.Attack.FinalValue, "불 강화 ATK +1");
            Assert.AreEqual(ElementKind.Fire, ally.ElementEnhancement);
            Assert.AreEqual(PlayResult.InvalidTarget, Play("EFF.ELE.IMBUE", ally, element: ElementKind.Water), "개체당 1회");
            var spirit = Ally(SlotPosition.Middle, SpiritId);
            Assert.AreEqual(PlayResult.Ok, Play("EFF.ELE.IMBUE", spirit, element: ElementKind.Water));
            Assert.AreEqual("RD15_C_ELE_NM06", spirit.DataId, "공식 행 formCardId로 변환");
            Assert.AreEqual(PlayResult.InvalidTarget, Play("EFF.ELE.IMBUE", Ally(SlotPosition.Back), element: null), "원소 선택 필수");
        }

        [Test]
        public void Test05_EleImbue_FormMismatch_Rejected()
        {
            _ctx.Cards.Get(SpiritId).ElementForms[ElementKind.Fire] = "RD15_C_ELE_NM04";
            var spirit = Ally(SlotPosition.Front, SpiritId);
            var card = InHand(CardOf("EFF.ELE.IMBUE"));
            _ctx.Player.CurrentCrystal += card.Cost;
            var before = Take();
            Assert.AreEqual(PlayResult.InvalidTarget, _ctx.PlayCard(new CardPlay { Card = card, Target = spirit, Element = ElementKind.Fire }),
                "공식 행 형태와 정의 형태가 다르면 fail-closed");
            AssertUnchanged(before, "형태 불일치 거부");
        }

        [Test]
        public void Test05_StartSkills_SingleKinds_Execute()
        {
            var ally = Ally(SlotPosition.Front);
            var enemy = Enemy("E1", SlotPosition.Middle);
            Assert.AreEqual(PlayResult.Ok, Play("EFF.DAMAGE.BASE3", enemy));
            Assert.AreEqual(27, enemy.CurrentHP);
            Assert.AreEqual(PlayResult.Ok, Play("EFF.SHIELD.ALLY4", ally));
            Assert.AreEqual(4, ally.Shield);
        }

        // ================= TEST-06 새 대상 범위 5종 (RT88-04) =================

        [Test]
        public void Test06_SelectedEvolvableAlly_ValidInvalid()
        {
            var wolf = Ally(SlotPosition.Front, WolfId);
            var final = Ally(SlotPosition.Middle, FinalWolfId);
            var nec = Ally(SlotPosition.Back);
            var young = wolf; // 경로 있음
            foreach (var (target, label) in new[] { (final, "최종형"), (nec, "진화 권한·경로 없음") })
            {
                var card = InHand(CardOf("EFF.BEA.GK02"));
                _ctx.Player.CurrentCrystal += card.Cost;
                var before = Take();
                Assert.AreEqual(PlayResult.InvalidTarget, _ctx.PlayCard(new CardPlay { Card = card, Target = target }), label);
                AssertUnchanged(before, label);
            }
            Assert.AreEqual(PlayResult.Ok, Play("EFF.BEA.GK02", young));
            Assert.AreEqual(7, young.Shield);
        }

        [Test]
        public void Test06_AllEvolvableAllies_LockedSetOnlyEvolvable()
        {
            var wolf = Ally(SlotPosition.Front, WolfId);
            var young = Ally(SlotPosition.Middle, YoungWolfId);
            var final = Ally(SlotPosition.Back, FinalWolfId);
            Assert.AreEqual(PlayResult.Ok, Play("EFF.BEA.GK05"));
            Assert.AreEqual(4, wolf.Shield);
            Assert.AreEqual(4, young.Shield, "활성화 대기 어린 늑대도 진화 가능");
            Assert.AreEqual(0, final.Shield, "최종형 제외");
        }

        [Test]
        public void Test06_SelectedLivingAllyFusionResult_ValidInvalid()
        {
            var normal = Ally(SlotPosition.Front);
            var fused = Ally(SlotPosition.Middle);
            fused.IsFusionResult = true;
            Assert.AreEqual(PlayResult.InvalidTarget, Play("EFF.ELE.GK07", normal), "융합 결과 아님");
            Assert.AreEqual(PlayResult.Ok, Play("EFF.ELE.GK07", fused));
            Assert.AreEqual(7, fused.Shield);
            Assert.AreEqual(0, normal.Shield);
        }

        [Test]
        public void Test06_SelectedHealableAlly_ValidInvalid()
        {
            var full = Ally(SlotPosition.Front);
            var hurt = Ally(SlotPosition.Middle);
            hurt.CurrentHP = 3;
            var blocked = Ally(SlotPosition.Back);
            blocked.CurrentHP = 3;
            blocked.Flags.CannotHeal = true;
            Assert.AreEqual(PlayResult.InvalidTarget, Play("EFF.HOL.HK02", full), "HP 결손 없음");
            Assert.AreEqual(PlayResult.InvalidTarget, Play("EFF.HOL.HK02", blocked), "회복 불가");
            Assert.AreEqual(PlayResult.Ok, Play("EFF.HOL.HK02", hurt));
            Assert.AreEqual(10, hurt.CurrentHP);
        }

        [Test]
        public void Test06_SelectedHealableAlly_RequiresCombatHealClass()
        {
            var row = Imp088OfficialData.With(Imp088OfficialData.Row(SchemaTableNames.CardDef, CardOf("EFF.HOL.HK02")), ("id", "X_NEC_HEAL"), ("classId", "CLASS.NEC"));
            var def = OfficialCards.CreateCardDefinition(row, Imp088OfficialData.Row);
            _ctx.Cards.Add(def);
            var hurt = Ally(SlotPosition.Front);
            hurt.CurrentHP = 3;
            var card = InHand("X_NEC_HEAL");
            _ctx.Player.CurrentCrystal += card.Cost;
            Assert.AreEqual(PlayResult.InvalidDefinition, _ctx.PlayCard(new CardPlay { Card = card, Target = hurt }), "회복 권한 HOL·NEU");
        }

        [Test]
        public void Test06_SelectedAllyWithStatus_ValidInvalid()
        {
            var clean = Ally(SlotPosition.Front);
            var burned = Ally(SlotPosition.Middle);
            burned.Statuses.Apply(StatusType.Burn, 2, _ctx);
            Assert.AreEqual(PlayResult.InvalidTarget, Play("EFF.COM.G06", burned), "Poison 없음");
            Assert.AreEqual(PlayResult.InvalidTarget, Play("EFF.COM.G14", clean), "Burn 없음");
            Assert.AreEqual(PlayResult.Ok, Play("EFF.COM.G14", burned));
            Assert.AreEqual(0, burned.Statuses.Stacks(StatusType.Burn));
        }

        [Test]
        public void Test06_Targets_AbsentDeadOrEnemy_Rejected_NoMutationOnQuery()
        {
            var ally = Ally(SlotPosition.Front);
            ally.IsFusionResult = true;
            ally.CurrentHP = 2;
            var enemy = Enemy("E1", SlotPosition.Middle);
            foreach (string id in new[] { "EFF.BEA.GK02", "EFF.ELE.GK07", "EFF.HOL.HK02", "EFF.COM.G06" })
            {
                foreach (var target in new RuntimeUnit[] { null, enemy, _ctx.Player })
                {
                    var card = InHand(CardOf(id));
                    _ctx.Player.CurrentCrystal += card.Cost;
                    var before = Take();
                    Assert.AreNotEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay { Card = card, Target = target }), id + " " + (target?.UnitId ?? "null"));
                    AssertUnchanged(before, id);
                    _ctx.Player.Deck.DiscardFromHand(card);
                }
            }
            // 조회 함수는 상태·난수·사건을 바꾸지 않는다.
            var snap = Take();
            foreach (string id in new[] { "EFF.BEA.GK02", "EFF.ELE.GK07", "EFF.HOL.HK02", "EFF.COM.G06", "EFF.BEA.GK05" })
                OfficialCardRuntime.IsSelectedAllyEligible(_ctx, ally, _ctx.Cards.Get(CardOf(id)).Official.Effect);
            OfficialCardRuntime.ExhaustCandidates(_ctx, null);
            AssertUnchanged(snap, "조회 무변화");
        }

        [Test]
        public void Test06_Targets_LeaveBeforeExecution_SkippedWithoutReplacement()
        {
            foreach (string id in new[] { "EFF.BEA.GK02", "EFF.ELE.GK07", "EFF.HOL.HK02", "EFF.COM.G06", "EFF.NEC.SK01", "EFF.COM.G19" })
            {
                var ctx = NewBattle(9, out var sink);
                var target = Ally(SlotPosition.Front, id == "EFF.BEA.GK02" ? WolfId : "NEC_MON_001", ctx);
                var other = Ally(SlotPosition.Middle, id == "EFF.BEA.GK02" ? WolfId : "NEC_MON_001", ctx);
                target.IsFusionResult = other.IsFusionResult = true;
                target.CurrentHP = 5;
                other.CurrentHP = 5;
                target.Statuses.Apply(StatusType.Poison, 2, ctx);
                other.Statuses.Apply(StatusType.Poison, 2, ctx);
                var card = InHand(CardOf(id), ctx);
                ctx.Player.CurrentCrystal += card.Cost;
                PlayResult result = PlayResult.InvalidPhase;
                ctx.ExecuteJudgment(new JudgmentInputRecord("Leave"), c =>
                {
                    result = CardPlayer.Play(c, new CardPlay { Card = card, Target = target });
                    // 효과 Main보다 먼저 사망 확정 (같은 Main 큐, 등록 순서상 뒤지만 즉시 실행)
                    new DamageAction { Target = target, BaseDamage = 999, IgnoreDefense = true, IgnoreShield = true }.Execute(c);
                }, JudgmentInputKind.System);
                Assert.AreEqual(PlayResult.Ok, result, id);
                Assert.IsTrue(target.IsDead, id);
                Assert.AreEqual(0, other.Shield, id + ": 다른 대상으로 교체 없음");
                Assert.AreEqual(5, other.CurrentHP, id);
                Assert.AreEqual(2, other.Statuses.Stacks(StatusType.Poison), id);
                Assert.AreEqual(other.Defense.FinalValue, other.EffectiveDefense - other.PositionDefBonus, id);
                Assert.IsTrue(sink.Batches.Last().Events.Any(e => e.DetailCode == $"InvalidTarget:{id}"), id + ": 대상 무효 진단");
            }
        }

        // ================= TEST-07 피의 낙인 (RT88-05) =================

        private RuntimeMonster Marked(out RuntimeEnemy enemy, int enemyHp = 30, int enemyAtk = 20, int enemyDef = 3)
        {
            var ally = Ally(SlotPosition.Middle);
            enemy = Enemy("E1", SlotPosition.Middle, hp: enemyHp, atk: enemyAtk, def: enemyDef);
            Assert.AreEqual(PlayResult.Ok, Play("EFF.NEC.BLOOD_MARK", ally));
            return ally;
        }

        private void EnemyDirectAttack(RuntimeEnemy enemy, RuntimeUnit target, int damage) =>
            _ctx.ExecuteJudgment(new JudgmentInputRecord("EnemyAttack"), c => c.Queue.EnqueueMain(new DamageAction
                { Source = enemy, Target = target, BaseDamage = damage, IsEnemyAttack = true, IsDirectAttack = true }), JudgmentInputKind.System);

        [Test]
        public void Test07_BloodMark_EnemyDirectAttackDeath_FixedDamageToRecordedAttacker_AfterSlotRelease()
        {
            var ally = Marked(out var enemy);
            var other = Enemy("E2", SlotPosition.Back, hp: 30);
            enemy.Statuses.Apply(StatusType.Vulnerable, 2, _ctx);
            EnemyDirectAttack(enemy, ally, 50);
            Assert.IsTrue(ally.IsDead);
            // 아군 반격 1 (ATK 3 − DEF 3 → 최소 1, Vulnerable 2배 → 2) 뒤 낙인 고정 2 (DEF·Vulnerable 무시, IMP-109 UD-01 A)
            var markHit = Last.Events.Single(e => e.Kind == BattleEventKind.DamageApplied && e.TargetEntityId.Equals(enemy.EntityId) && e.Source == BattleEventSource.Trigger);
            Assert.AreEqual(2, -markHit.DeltaValue, "고정 2: DEF 3·Vulnerable 무시");
            Assert.AreEqual(30, other.CurrentHP, "다른 적 무영향");
            var batch = Last;
            int died = IndexOf(batch, e => e.Kind == BattleEventKind.UnitDied && e.TargetEntityId.Equals(ally.EntityId));
            int released = IndexOf(batch, e => e.Kind == BattleEventKind.SlotReleased && e.TargetEntityId.Equals(ally.EntityId));
            int mark = IndexOf(batch, e => e.Kind == BattleEventKind.DamageApplied && e.TargetEntityId.Equals(enemy.EntityId) && e.Source == BattleEventSource.Trigger);
            Assert.That(died >= 0 && released > died && mark > released, "사망 확정 → 칸 해제 → 낙인 피해");
        }

        [Test]
        public void Test07_BloodMark_ShieldAbsorbsFirst()
        {
            var ally = Marked(out var enemy);
            enemy.Statuses.Apply(StatusType.Shield, 2, _ctx);
            EnemyDirectAttack(enemy, ally, 50);
            // 반격 1이 Shield 1을 먼저 쓰고, 낙인 2 중 남은 Shield 1을 흡수한 뒤 HP 1 감소 (IMP-109 UD-01 A)
            Assert.AreEqual(30 - 1, enemy.CurrentHP, "Shield 먼저 흡수");
            Assert.AreEqual(0, enemy.Shield);
        }

        [Test]
        public void Test07_BloodMark_CounterDeath_DamagesRecordedDefender()
        {
            var ally = Marked(out var enemy, enemyAtk: 3, enemyDef: 0);
            ally.CurrentHP = 1;
            NextRound();
            var result = _ctx.TryAttack(ally, enemy);
            Assert.IsTrue(result.Accepted, result.Rejection.ToString());
            Assert.IsTrue(ally.IsDead, "반격 사망");
            int atk = 3; // NEC_MON_001 ATK
            Assert.AreEqual(30 - atk - 2, enemy.CurrentHP, "직접 공격 피해 + 낙인 2 (IMP-109 UD-01 A)");
        }

        [Test]
        public void Test07_BloodMark_NonDirectDeaths_DoNotTrigger()
        {
            // 광역(적 AoE), 스킬, 지속 피해, 희생
            var ally = Marked(out var enemy);
            _ctx.ExecuteJudgment(new JudgmentInputRecord("AoE"), c => EnemyAi.Execute(c, enemy, new EnemyActionDef { ActionType = "AoE", Value = 99 }));
            Assert.IsTrue(ally.IsDead);
            Assert.AreEqual(30, enemy.CurrentHP, "광역 사망 미발동");

            SetUp();
            ally = Marked(out enemy);
            _ctx.ExecuteJudgment(new JudgmentInputRecord("Skill"), c => c.Queue.EnqueueMain(new DamageAction
                { Source = enemy, Target = ally, BaseDamage = 99, EventSource = BattleEventSource.Skill }), JudgmentInputKind.System);
            Assert.IsTrue(ally.IsDead);
            Assert.AreEqual(30, enemy.CurrentHP, "스킬 사망 미발동");

            SetUp();
            ally = Marked(out enemy);
            ally.CurrentHP = 1;
            ally.Statuses.Apply(StatusType.Poison, 5, _ctx, StatusSource.Of(enemy, "X"));
            NextRound();
            Assert.IsTrue(ally.IsDead, "Poison 사망");
            Assert.AreEqual(30, enemy.CurrentHP, "지속 피해 사망 미발동");

            SetUp();
            ally = Marked(out enemy);
            Assert.AreEqual(PlayResult.Ok, Play("EFF.NEC.GK04", ally));
            Assert.IsTrue(ally.IsDead);
            Assert.AreEqual(30, enemy.CurrentHP, "희생 사망 미발동");
        }

        [Test]
        public void Test07_BloodMark_OpponentDiedInSameBundle_NoRetarget()
        {
            var ally = Marked(out var enemy, enemyHp: 1, enemyDef: 0);
            var other = Enemy("E2", SlotPosition.Back, hp: 30);
            EnemyDirectAttack(enemy, ally, 50); // 아군 반격으로 공격자도 사망
            Assert.IsTrue(ally.IsDead);
            Assert.IsTrue(enemy.IsDead);
            Assert.AreEqual(30, other.CurrentHP, "다른 적으로 교체 없음");
            Assert.IsTrue(Last.Events.Any(e => e.DetailCode == "InvalidTarget:EFF.NEC.BLOOD_MARK"), "미발동 진단");
        }

        [Test]
        public void Test07_BloodMark_TraitlessOnly_DuplicateRejected()
        {
            var ally = Ally(SlotPosition.Front);
            Assert.AreEqual(PlayResult.Ok, Play("EFF.NEC.BLOOD_MARK", ally));
            var card = InHand(CardOf("EFF.NEC.BLOOD_MARK"));
            _ctx.Player.CurrentCrystal += card.Cost;
            var before = Take();
            Assert.AreEqual(PlayResult.InvalidTarget, _ctx.PlayCard(new CardPlay { Card = card, Target = ally }), "중복 부여 거부");
            AssertUnchanged(before, "중복");
            var trait = Ally(SlotPosition.Middle, "NEC_MON_002"); // 기존 몬스터 효과 보유
            Assert.AreEqual(PlayResult.InvalidTarget, _ctx.PlayCard(new CardPlay { Card = card, Target = trait }), "특성 보유 거부");
            var wolf = Ally(SlotPosition.Back, WolfId);
            Assert.AreEqual(PlayResult.InvalidTarget, _ctx.PlayCard(new CardPlay { Card = card, Target = wolf }), "성장 특성 보유 거부");
        }

        [Test]
        public void Test07_BloodMark_EntityLifetime_OtherEntitiesUnmarked_SecondDeathNoRepeat()
        {
            var ally = Marked(out var enemy);
            Assert.IsFalse(OfficialCardRuntime.IsTraitless(_ctx, ally), "부여 개체는 무특성 아님");
            var fresh = Ally(SlotPosition.Front);
            Assert.IsTrue(OfficialCardRuntime.IsTraitless(_ctx, fresh), "다른 개체는 부여 없음");
            EnemyDirectAttack(enemy, fresh, 50);
            Assert.IsTrue(fresh.IsDead);
            Assert.IsFalse(Last.Events.Any(e => e.Source == BattleEventSource.Trigger && e.Kind == BattleEventKind.DamageApplied), "비부여 개체 사망 미발동");
            NextRound();
            EnemyDirectAttack(enemy, ally, 50);
            Assert.IsTrue(ally.IsDead);
            Assert.AreEqual(1, Last.Events.Count(e => e.Source == BattleEventSource.Trigger && e.Kind == BattleEventKind.DamageApplied
                && e.TargetEntityId.Equals(enemy.EntityId)), "부여 개체 사망 1회");
        }

        // ================= TEST-08 공식 저주 (RT88-06) =================

        private RuntimeCard OnTopOfDraw(string cardId)
        {
            var card = _ctx.Cards.Get(cardId).CreateCard(++_nextId, false);
            card.IsFromRunDeck = true;
            _ctx.Player.Deck.PlaceOnTop(new[] { card });
            return card;
        }

        private void DrawInJudgment(int n) =>
            _ctx.ExecuteJudgment(new JudgmentInputRecord("Draw"), c => c.Player.Deck.Draw(n), JudgmentInputKind.System);

        [Test]
        public void Test08_Cur002_ActualDraw_PlayerBurn2()
        {
            OnTopOfDraw("CUR_002");
            DrawInJudgment(1);
            Assert.AreEqual(2, _ctx.Player.Statuses.Stacks(StatusType.Burn));
            int move = IndexOf(Last, e => e.Kind == BattleEventKind.CardMoved && e.ResolutionReason == "Draw");
            int burn = IndexOf(Last, e => e.Kind == BattleEventKind.StatusChanged && e.TargetEntityId.Equals(_ctx.Player.EntityId));
            Assert.That(move >= 0 && burn > move, "드로우 기록 뒤 Trigger");
        }

        [Test]
        public void Test08_Cur004_ActualDraw_CurseDamage3_ShieldFirst()
        {
            OnTopOfDraw("CUR_004");
            _ctx.Player.Statuses.Apply(StatusType.Shield, 2, _ctx);
            _ctx.Player.Statuses.Apply(StatusType.Vulnerable, 2, _ctx);
            int hp = _ctx.Player.CurrentHP;
            DrawInJudgment(1);
            Assert.AreEqual(0, _ctx.Player.Shield, "Shield 먼저 흡수");
            Assert.AreEqual(hp - 1, _ctx.Player.CurrentHP, "3 − Shield 2 = 1, Vulnerable 무시");
        }

        [Test]
        public void Test08_OnDrawCurses_EachInstance_AndOutsideJudgment()
        {
            OnTopOfDraw("CUR_002");
            OnTopOfDraw("CUR_002");
            _ctx.Player.Deck.Draw(2); // JU 밖 드로우 경로
            _ctx.Queue.Process();
            Assert.AreEqual(4, _ctx.Player.Statuses.Stacks(StatusType.Burn), "인스턴스마다");
        }

        [Test]
        public void Test08_NonDrawHandPlacement_DoesNotTrigger()
        {
            int hp = _ctx.Player.CurrentHP;
            // 비드로우 손패 배치 (저장 복원과 같은 손패 직접 배치 경로): OnDraw 없음
            InHand("CUR_002");
            InHand("CUR_004");
            var discard = _ctx.Cards.Get("CUR_004").CreateCard(++_nextId, false);
            _ctx.Player.Deck.AddGeneratedToDiscard(discard);
            _ctx.Player.Deck.TryMoveDiscardToHand(discard);
            _ctx.Queue.Process();
            Assert.AreEqual(0, _ctx.Player.Statuses.Stacks(StatusType.Burn));
            Assert.AreEqual(hp, _ctx.Player.CurrentHP);
        }

        [Test]
        public void Test08_HandOverflowDraw_DoesNotTrigger()
        {
            while (_ctx.Player.Deck.Hand.Count < RuntimeDeck.HandLimit) InHand("NEC_MON_001");
            OnTopOfDraw("CUR_004");
            int hp = _ctx.Player.CurrentHP;
            DrawInJudgment(1);
            Assert.AreEqual(hp, _ctx.Player.CurrentHP, "손패 초과는 OnDraw 없음");
            Assert.IsTrue(Last.Events.Any(e => e.Kind == BattleEventKind.HandOverflow));
        }

        [TestCase("CUR_002")]
        [TestCase("CUR_004")]
        public void Test08_OnDrawCurses_Unplayable_NoEffect(string id)
        {
            var card = InHand(id);
            var before = Take();
            Assert.AreEqual(PlayResult.Unplayable, _ctx.PlayCard(new CardPlay { Card = card }));
            AssertUnchanged(before, "사용 거절");
            Assert.IsTrue(_ctx.Cards.Get(id).Ethereal, "공식 ethereal");
        }

        [Test]
        public void Test08_Cur001_PlayerCurseDamage1_ShieldFirst_Exhaust()
        {
            var card = InHand("CUR_001");
            _ctx.Player.Statuses.Apply(StatusType.Shield, 1, _ctx);
            int hp = _ctx.Player.CurrentHP;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay { Card = card }));
            Assert.AreEqual(hp, _ctx.Player.CurrentHP, "Shield 1 흡수");
            Assert.AreEqual(0, _ctx.Player.Shield);
            Assert.AreEqual(CardZone.ExhaustPile, card.Zone);
            var second = InHand("CUR_001");
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay { Card = second }));
            Assert.AreEqual(hp - 1, _ctx.Player.CurrentHP, "저주 피해 1");
        }

        [Test]
        public void Test08_Cur003_SelectedAllyWeak2_RequiresAlly()
        {
            var card = InHand("CUR_003");
            var before = Take();
            Assert.AreEqual(PlayResult.InvalidTarget, _ctx.PlayCard(new CardPlay { Card = card }), "대상 없음 거절");
            AssertUnchanged(before, "거절");
            var ally = Ally(SlotPosition.Front);
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay { Card = card, Target = ally }));
            Assert.AreEqual(2, ally.Statuses.Stacks(StatusType.Weak));
            Assert.AreEqual(CardZone.ExhaustPile, card.Zone);
        }

        [Test]
        public void Test08_Cur005_NoCandidate_RejectedBeforeCost()
        {
            var card = InHand("CUR_005");
            var before = Take();
            Assert.AreEqual(PlayResult.InvalidTarget, _ctx.PlayCard(new CardPlay { Card = card }), "후보 0 사용 전 거절");
            AssertUnchanged(before, "망각 거절: Crystal·Exhaust 없음");
            Assert.AreEqual(CardZone.Hand, card.Zone);
        }

        [Test]
        public void Test08_Cur005_ExhaustsOneOtherCard_SortedByIdThenRng_SelfExhaust_FusionResultExcluded()
        {
            var fusion = InHand("NEC_MON_001");
            fusion.IsBattleFusionResult = true;
            var runFusion = InHand("NEU_MON_001");
            runFusion.FromFusion = true;
            var a = InHand("RD15_C_G02");
            var b = InHand("NEC_MON_002");
            var c = InHand("CUR_002");
            var self = InHand("CUR_005");
            var sorted = OfficialCardRuntime.ExhaustCandidates(_ctx, self);
            CollectionAssert.AreEqual(new[] { c, b, a }, sorted, "카드 ID 오름차순, 자기·융합 결과 제외");
            long rng = _ctx.Random.ConsumedCount;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay { Card = self }));
            Assert.AreEqual(rng + 1, _ctx.Random.ConsumedCount, "기존 RNG 1회");
            Assert.AreEqual(1, new[] { a, b, c }.Count(x => x.Zone == CardZone.ExhaustPile), "다른 카드 1장 소멸");
            Assert.AreEqual(CardZone.Hand, fusion.Zone);
            Assert.AreEqual(CardZone.Hand, runFusion.Zone, "런 융합 결과 카드 제외");
            Assert.AreEqual(CardZone.ExhaustPile, self.Zone, "자신 Exhaust");
            Assert.AreEqual(0, _ctx.Player.Statuses.Stacks(StatusType.Burn), "고른 저주의 효과 미발동");
        }

        [Test]
        public void Test08_LegacyCurseEffects_Kept()
        {
            var ctx = new BattleContext(5) { Cards = StageOneCards.Create() };
            ctx.Cards.Add(new CardDefinition { Id = "CUR_002", Class = "CUR", Type = CardType.Curse, Params = new Dictionary<string, double> { ["Value1"] = 1 } });
            ctx.Player = new RuntimePlayer("P", 80, new RuntimeDeck(new RuntimeCard[0], ctx.Random));
            ctx.BeginTurn();
            ctx.Player.Deck.PlaceOnTop(new[] { ctx.Cards.Get("CUR_002").CreateCard(1, false) });
            ctx.Player.Deck.Draw(1);
            ctx.Queue.Process();
            Assert.AreEqual(1, ctx.Player.Statuses.Stacks(StatusType.Burn), "레거시 Value1 경로 유지");
            CollectionAssert.AreEqual(new[] { "CUR_002", "CUR_003", "CUR_004" }, CurseEffects.Implemented);
        }

        // ================= TEST-09 인수 인터페이스 (RT88-AC-08) =================

        private sealed class FakeImp089 : IOfficialCardEffectFamily
        {
            public string WorkId => "IMP-089";
            public bool Accepts(DataRow effect) => effect.Str("id") == "EFF.ELE.SK03";
            public CardHandler CreateHandler(DataRow card, IReadOnlyList<string> effectIds, Func<string, string, DataRow> lookup) =>
                new CardHandler { Enqueue = (c, p) => { } };
        }

        [Test]
        public void Test09_Handoff_ClassifyAndExtensionAndTraitDeclaration()
        {
            Assert.AreEqual(OfficialEffectRuntimeOwner.Imp082Composite, OfficialCardEffect.Classify(Effect("EFF.NEC.SK03")));
            Assert.AreEqual(OfficialEffectRuntimeOwner.OtherWork, OfficialCardEffect.Classify(Effect("EFF.ELE.SK03")), "F11 → IMP-089");
            Assert.AreEqual(OfficialEffectRuntimeOwner.OtherWork, OfficialCardEffect.Classify(Effect("EFF.MON.NEC.TK03")), "몬스터 특성 → IMP-090");
            Assert.AreEqual(OfficialEffectRuntimeOwner.OtherWork, OfficialCardEffect.Classify(Effect("EFF.MON.HOL.TP03.A")), "단일 kind라도 몬스터 트리거 → IMP-090");

            var cardRow = Imp088OfficialData.Row(SchemaTableNames.CardDef, CardOf("EFF.ELE.SK03"));
            var def = OfficialCards.CreateCardDefinition(cardRow, Imp088OfficialData.Row, new IOfficialCardEffectFamily[] { new FakeImp089() });
            Assert.AreEqual("IMP-089", def.Official.ExtensionWorkId);
            Assert.IsNull(def.Official.Effect);
            Assert.IsNotNull(CardEffects.For(def));

            var ally = Ally(SlotPosition.Front);
            Assert.IsTrue(OfficialCardRuntime.IsTraitless(_ctx, ally));
            OfficialCardRuntime.DeclareMonsterTraits(ally, new[] { "EFF.MON.NEC.NM01" });
            Assert.IsFalse(OfficialCardRuntime.IsTraitless(_ctx, ally), "IMP-090 특성 선언 → 무특성 아님");
            Assert.AreEqual(PlayResult.InvalidTarget, Play("EFF.NEC.BLOOD_MARK", ally));
        }

        [Test]
        public void Test09_CoreIndependence_NoUnityReferenceInNewCore()
        {
            string path = Path.Combine(Imp082OfficialData.RepoRoot(), "DarkLegion", "Assets", "_Project", "Scripts", "Core", "Cards", "OfficialCardEffects.cs");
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
