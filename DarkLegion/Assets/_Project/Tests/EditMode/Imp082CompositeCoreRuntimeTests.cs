using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-082 공식 Composite 카드 데이터 읽기 (#323). 실제 공식 staging Excel(`cards-nec`·`monsters-nec`·`statuses-buffs`)을 읽는다.
    /// `DL_IMP082_TEST_EXPORT`가 있으면 그 폴더의 공식 export JSON(`&lt;Table&gt;.json`)도 읽어 같은 정의를 만드는지 대조한다.
    /// </summary>
    internal static class Imp082OfficialData
    {
        internal static readonly string[] CardIds = { "RD15_C_NEC_SK03", "RD15_C_NEC_SK07", "RD15_C_NEC_GK06", "RD15_C_NEC_GK07", "RD15_C_NEC_GK08" };
        private static readonly string[] Files = { "cards-nec.xlsx", "monsters-nec.xlsx", "statuses-buffs.xlsx" };
        private static Dictionary<(string table, string id), DataRow> _excel;

        internal static string RepoRoot()
        {
            foreach (string start in new[] { TestContext.CurrentContext.TestDirectory, Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
            {
                var dir = new DirectoryInfo(start);
                while (dir != null)
                {
                    if (File.Exists(Path.Combine(dir.FullName, "DarkLegion", "CatalogStaging", "cards-nec.xlsx"))) return dir.FullName;
                    dir = dir.Parent;
                }
            }
            Assert.Fail("저장소 루트를 찾을 수 없습니다.");
            return null;
        }

        internal static DataRow Row(string table, string id)
        {
            if (_excel == null)
            {
                var rows = new Dictionary<(string, string), DataRow>();
                foreach (string file in Files)
                {
                    var sheets = Imp038ClassStartDeckDataContractTests.ReadWorkbook(Path.Combine(RepoRoot(), "DarkLegion", "CatalogStaging", file));
                    foreach (var sheet in sheets)
                        foreach (var raw in sheet.Value)
                            if (raw.TryGetValue("id", out object rid) && rid is string sid)
                                rows[(sheet.Key, sid)] = new DataRow(new Dictionary<string, object>(raw, StringComparer.Ordinal));
                }
                _excel = rows;
            }
            return _excel.TryGetValue((table, id), out var row) ? row : null;
        }

        internal static CardDefinition Card(string id) => OfficialCompositeCards.CreateCardDefinition(Row(SchemaTableNames.CardDef, id), Row);

        internal static readonly string[] LinkedTables = { SchemaTableNames.CardDef, SchemaTableNames.EffectDef, SchemaTableNames.AllyMonsterDef, SchemaTableNames.StatusDef };

        /// <summary>
        /// 실제 공식 staging Excel 전체(`CatalogStaging/*.xlsx`)를 테이블별로 합쳐 exporter 출력 형식(`&lt;Table&gt;.json`, `{"rows": [...]}`)의
        /// JSON 문서로 쓴다. 기존 카탈로그 로더 테스트의 문서 작성기(<see cref="OfficialCatalogLoaderTests.ExporterDocuments"/>)를 재사용한다.
        /// 공식 Python exporter 출력은 `tools/test_export_game_data.py`가 같은 테스트에 `DL_IMP082_TEST_EXPORT`로 넘긴다.
        /// </summary>
        internal static Dictionary<string, string> StagingExportDocuments(out int files)
        {
            var tables = new Dictionary<string, List<DataRow>>(StringComparer.Ordinal);
            var paths = Directory.GetFiles(Path.Combine(RepoRoot(), "DarkLegion", "CatalogStaging"), "*.xlsx").OrderBy(p => p, StringComparer.Ordinal).ToArray();
            files = paths.Length;
            foreach (string path in paths)
                foreach (var sheet in Imp038ClassStartDeckDataContractTests.ReadWorkbook(path))
                {
                    if (!tables.TryGetValue(sheet.Key, out var list)) tables[sheet.Key] = list = new List<DataRow>();
                    foreach (var raw in sheet.Value)
                    {
                        var fields = raw.Where(kv => kv.Value != null).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
                        if (fields.Count > 0) list.Add(new DataRow(fields));
                    }
                }
            return OfficialCatalogLoaderTests.ExporterDocuments(tables);
        }

        /// <summary>공식 export JSON 폴더의 문서 (`&lt;Table&gt;.json`).</summary>
        internal static Dictionary<string, string> FolderDocuments(string folder) =>
            Directory.GetFiles(folder, "*.json").ToDictionary(Path.GetFileName, File.ReadAllText, StringComparer.Ordinal);

        /// <summary>export JSON 문서에서 같은 행 조회기를 만든다 (Excel→JSON→Core 왕복). JSON 텍스트를 Core `Json.Parse`로 다시 읽는다.</summary>
        internal static Func<string, string, DataRow> ExportLookup(IReadOnlyDictionary<string, string> documents)
        {
            var rows = new Dictionary<(string, string), DataRow>();
            foreach (string table in LinkedTables)
            {
                Assert.IsTrue(documents.TryGetValue(table + ".json", out string text), table + ".json 없음");
                var doc = (Dictionary<string, object>)Json.Parse(text);
                foreach (var item in (List<object>)doc["rows"])
                {
                    var raw = (Dictionary<string, object>)item;
                    rows[(table, (string)raw["id"])] = new DataRow(new Dictionary<string, object>(raw, StringComparer.Ordinal));
                }
            }
            return (table, id) => rows.TryGetValue((table, id), out var row) ? row : null;
        }
    }

    /// <summary>
    /// IMP-082 (#323) Composite F6~F9 Core 실행과 TK03 특성 (`RD-18` §6.2, `RD-15` R3-B·R3-C, 사용자 승인 D-01~03·FIX-01~09).
    /// 카드 정의는 실제 공식 Excel 행으로 만들고, 실행은 기존 CardPlay·BattleContext 경로로만 한다.
    /// </summary>
    [Category("IMP_082")]
    public class Imp082CompositeCoreRuntimeTests
    {
        private const string SK03 = "RD15_C_NEC_SK03";
        private const string SK07 = "RD15_C_NEC_SK07";
        private const string GK06 = "RD15_C_NEC_GK06";
        private const string GK07 = "RD15_C_NEC_GK07";
        private const string GK08 = "RD15_C_NEC_GK08";
        private const string TK01 = "RD15_M_NEC_TK01";
        private const string TK02 = "RD15_M_NEC_TK02";
        private const string TK03 = "RD15_M_NEC_TK03";

        private BattleContext _ctx;
        private RecordingSink _sink;
        private int _nextId;

        [SetUp]
        public void SetUp() => _ctx = NewBattle(82, out _sink);

        private BattleContext NewBattle(int seed, out RecordingSink sink, Func<string, CardDefinition> cards = null)
        {
            var ctx = new BattleContext(seed) { Cards = StageOneCards.Create() };
            foreach (string id in Imp082OfficialData.CardIds) ctx.Cards.Add((cards ?? Imp082OfficialData.Card)(id));
            ctx.Player = new RuntimePlayer("P", 80, new RuntimeDeck(new RuntimeCard[0], ctx.Random));
            ctx.BeginTurn();
            ctx.Player.ResetCrystalForTurn();
            sink = new RecordingSink();
            ctx.Events.Sink = sink;
            return ctx;
        }

        // ---------- 도우미 ----------

        private RuntimeCard InHand(string cardId, BattleContext ctx = null)
        {
            ctx = ctx ?? _ctx;
            var card = ctx.Cards.Get(cardId).CreateCard(++_nextId, false);
            card.IsFromRunDeck = true;
            Assert.IsTrue(ctx.Player.Deck.AddToHand(card), cardId);
            return card;
        }

        private RuntimeMonster Ally(SlotPosition pos, BattleContext ctx = null)
        {
            ctx = ctx ?? _ctx;
            var card = InHand("NEC_MON_001", ctx);
            ctx.Player.CurrentCrystal += card.Cost;
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(card, null, pos));
            return (RuntimeMonster)ctx.Field.At(TeamType.Player, pos);
        }

        private RuntimeEnemy Enemy(string name, SlotPosition pos, int hp = 30, BattleContext ctx = null, int atk = 1)
        {
            ctx = ctx ?? _ctx;
            var enemy = new RuntimeEnemy(name, "ENE_TEST", hp, atk, 0, false);
            Assert.IsTrue(ctx.Field.PlaceEnemy(enemy, pos, ctx));
            return enemy;
        }

        private RuntimeCard InDiscard(string cardId)
        {
            var card = InHand(cardId);
            _ctx.Player.Deck.DiscardFromHand(card);
            Assert.AreEqual(CardZone.DiscardPile, card.Zone);
            return card;
        }

        private void NextRound(BattleContext ctx = null)
        {
            ctx = ctx ?? _ctx;
            ctx.EndTurn();
            ctx.BeginTurn();
            ctx.Player.ResetCrystalForTurn();
        }

        private JudgmentEventBatch Last => _sink.Batches[_sink.Batches.Count - 1];

        private static int IndexOf(JudgmentEventBatch batch, BattleEventKind kind, Func<BattleEventRecord, bool> where = null)
        {
            for (int i = 0; i < batch.Events.Count; i++)
                if (batch.Events[i].Kind == kind && (where == null || where(batch.Events[i]))) return i;
            return -1;
        }

        private static bool IsStatus(BattleEventRecord e, string type) => e.Kind == BattleEventKind.StatusChanged && e.DetailCode != null && e.DetailCode.StartsWith(type, StringComparison.Ordinal);

        private sealed class Snapshot
        {
            public int Crystal, NextEvent, NextJu, Batches, Reserved;
            public long Rng;
            public CardZone Zone;
            public int Hand, Discard, Allies;
        }

        private Snapshot Take(RuntimeCard card) => new Snapshot
        {
            Crystal = _ctx.Player.CurrentCrystal, NextEvent = _ctx.Events.NextEventSequence, NextJu = _ctx.Events.NextJuSequence,
            Batches = _sink.Batches.Count, Reserved = _ctx.Field.ReservedAllySlotCount, Rng = _ctx.Random.ConsumedCount, Zone = card.Zone,
            Hand = _ctx.Player.Deck.Hand.Count, Discard = _ctx.Player.Deck.DiscardPile.Count, Allies = _ctx.Allies.Count,
        };

        private void AssertUnchanged(Snapshot before, RuntimeCard card, string because)
        {
            var after = Take(card);
            Assert.AreEqual(before.Crystal, after.Crystal, because + ": Crystal");
            Assert.AreEqual(before.Zone, after.Zone, because + ": 카드 영역");
            Assert.AreEqual(before.Hand, after.Hand, because + ": 손패");
            Assert.AreEqual(before.Discard, after.Discard, because + ": 버린 더미");
            Assert.AreEqual(before.Allies, after.Allies, because + ": 아군");
            Assert.AreEqual(before.Rng, after.Rng, because + ": 난수");
            Assert.AreEqual(before.NextEvent, after.NextEvent, because + ": 사건 순번");
            Assert.AreEqual(before.NextJu, after.NextJu, because + ": JU");
            Assert.AreEqual(before.Batches, after.Batches, because + ": 사건 묶음");
            Assert.AreEqual(before.Reserved, after.Reserved, because + ": 예약");
        }

        // ---------- 공식 데이터 연결 (FIX-08, Excel 정본) ----------

        [Test]
        public void OfficialRows_BindFullEffectIdsOrderAndOfficialValues()
        {
            var gk06 = _ctx.Cards.Get(GK06);
            CollectionAssert.AreEqual(new[] { "Sacrifice", "EFF.NEC.GK06" }, gk06.OfficialComposite.EffectIds, "희생 → 효과 순서 보존");
            Assert.IsTrue(gk06.OfficialComposite.SacrificeFirst);
            CollectionAssert.AreEqual(new[] { "Sacrifice", "EFF.NEC.GK07" }, _ctx.Cards.Get(GK07).OfficialComposite.EffectIds);
            CollectionAssert.AreEqual(new[] { "EFF.NEC.SK03" }, _ctx.Cards.Get(SK03).OfficialComposite.EffectIds);
            foreach (var (id, cost) in new[] { (SK03, 2), (SK07, 1), (GK06, 1), (GK07, 1), (GK08, 1) })
            {
                var def = _ctx.Cards.Get(id);
                Assert.AreEqual(cost, def.Cost, id);
                Assert.AreEqual(CardType.Skill, def.Type, id);
                Assert.AreEqual("NEC", def.Class, id);
            }
            var sk03 = _ctx.Cards.Get(SK03).OfficialComposite.Effects.Single();
            Assert.AreEqual(OfficialCompositeFamily.F6, sk03.Family);
            Assert.AreEqual(StatusType.Poison, sk03.Status);
            Assert.AreEqual(1, sk03.AmountOne);
            Assert.AreEqual(2, sk03.AmountTwoOrMore);
            var sk07 = _ctx.Cards.Get(SK07).OfficialComposite.Effects.Single();
            Assert.AreEqual(OfficialCompositeFamily.F7, sk07.Family);
            Assert.AreEqual(1, sk07.RoundLimit);
            var gk08 = _ctx.Cards.Get(GK08).OfficialComposite.Effects.Single();
            Assert.AreEqual(OfficialCompositeFamily.F8, gk08.Family);
            CollectionAssert.AreEqual(new[] { TK01, TK02, TK03 }, gk08.TokenCandidates.Select(t => t.Id), "공식 후보 순서");
            Assert.IsTrue(gk08.ChoosesToken);
            Assert.IsFalse(gk08.UsesSacrificeReservedSlot);
            Assert.AreEqual(1, gk08.OnCreatedShield);
            var gk06Effect = gk06.OfficialComposite.Effects.Single();
            Assert.IsTrue(gk06Effect.UsesSacrificeReservedSlot);
            Assert.AreEqual(TK02, gk06Effect.TokenCandidates.Single().Id);
            Assert.AreEqual(2, gk06Effect.OnCreatedShield);
            var gk07 = _ctx.Cards.Get(GK07).OfficialComposite.Effects.Single();
            Assert.AreEqual(OfficialCompositeFamily.F9, gk07.Family);
            Assert.AreEqual(1, gk07.AttackAmount);

            var tokens = gk08.TokenCandidates.ToDictionary(t => t.Id);
            Assert.AreEqual((4, 2, 0), (tokens[TK01].Hp, tokens[TK01].Atk, tokens[TK01].Def));
            Assert.AreEqual((5, 1, 1), (tokens[TK02].Hp, tokens[TK02].Atk, tokens[TK02].Def));
            Assert.AreEqual((3, 1, 0), (tokens[TK03].Hp, tokens[TK03].Atk, tokens[TK03].Def));
            Assert.IsNull(tokens[TK01].AfterDirectAttackTrait);
            Assert.IsNull(tokens[TK02].AfterDirectAttackTrait);
            var trait = tokens[TK03].AfterDirectAttackTrait;
            Assert.AreEqual("EFF.MON.NEC.TK03", trait.EffectId);
            Assert.AreEqual(StatusType.Poison, trait.Status);
            Assert.AreEqual(1, trait.Amount);
            Assert.AreEqual(1, trait.RoundLimit);
        }

        [Test]
        public void OfficialRows_UnsupportedOrBrokenDefinitions_FailClosed()
        {
            Func<string, string, DataRow> lookup = Imp082OfficialData.Row;
            // 단일 kind 효과(망자의 군대)·몬스터 카드는 IMP-082 실행 대상이 아니다
            Assert.Throws<OfficialCombatDataException>(() => OfficialCompositeCards.CreateCardDefinition(lookup(SchemaTableNames.CardDef, "RD15_C_NEC_GK02"), lookup));
            var sk03 = lookup(SchemaTableNames.CardDef, SK03);
            var missingEffect = new DataRow(new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["id"] = SK03, ["displayName"] = "x", ["kind"] = "Skill", ["classId"] = "CLASS.NEC", ["cost"] = 2.0, ["effectId"] = "EFF.NEC.MISSING"
            });
            Assert.Throws<OfficialCombatDataException>(() => OfficialCompositeCards.CreateCardDefinition(missingEffect, lookup));
            var sacrificeLater = new DataRow(new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["id"] = GK07, ["displayName"] = "x", ["kind"] = "Skill", ["classId"] = "CLASS.NEC", ["cost"] = 1.0, ["effectIds"] = "[\"EFF.NEC.GK07\",\"Sacrifice\"]"
            });
            Assert.Throws<OfficialCombatDataException>(() => OfficialCompositeCards.CreateCardDefinition(sacrificeLater, lookup), "Sacrifice는 맨 앞만");
            Assert.IsNotNull(sk03);
        }

        /// <summary>
        /// Excel→JSON→Core 왕복 (PM-FIX-01 FIX-02). 기본은 실제 staging Excel 17개 전체를 exporter 형식 JSON으로 써서 다시 읽고,
        /// `DL_IMP082_TEST_EXPORT`가 있으면 공식 Python exporter가 만든 폴더를 읽는다 (`tools/test_export_game_data.py`가 설정).
        /// 어느 쪽이든 건너뛰지 않으며 JSON 정의로 같은 Core 실행 사건열을 만들어야 한다.
        /// </summary>
        [Test]
        public void ExcelToJsonToCore_RoundTrip_SameDefinitions()
        {
            string folder = Environment.GetEnvironmentVariable("DL_IMP082_TEST_EXPORT");
            Dictionary<string, string> documents;
            if (string.IsNullOrEmpty(folder))
            {
                documents = Imp082OfficialData.StagingExportDocuments(out int files);
                Assert.AreEqual(17, files, "공식 staging Excel 파일 수");
            }
            else
                documents = Imp082OfficialData.FolderDocuments(folder);
            Assert.AreEqual(16, documents.Count, "공식 카탈로그 16 테이블");
            var json = Imp082OfficialData.ExportLookup(documents);
            foreach (string id in Imp082OfficialData.CardIds)
            {
                var fromExcel = Imp082OfficialData.Card(id);
                var fromJson = OfficialCompositeCards.CreateCardDefinition(json(SchemaTableNames.CardDef, id), json);
                Assert.AreEqual(fromExcel.Cost, fromJson.Cost, id);
                CollectionAssert.AreEqual(fromExcel.OfficialComposite.EffectIds, fromJson.OfficialComposite.EffectIds, id);
                Assert.AreEqual(Describe(fromExcel), Describe(fromJson), id);
            }

            _nextId = 0;
            string excelRun = RunScenario(500, Imp082OfficialData.Card);
            _nextId = 0;
            string jsonRun = RunScenario(500, id => OfficialCompositeCards.CreateCardDefinition(json(SchemaTableNames.CardDef, id), json));
            Assert.AreEqual(excelRun, jsonRun, "JSON 정의로 같은 Core 실행 사건열");
        }

        private static string Describe(CardDefinition def) => string.Join(";", def.OfficialComposite.Effects.Select(e =>
            $"{e.EffectId}:{e.Family}:{e.Status}:{e.AmountOne}:{e.AmountTwoOrMore}:{e.RoundLimit}:{e.AttackAmount}:{e.OnCreatedShield}:{e.UsesSacrificeReservedSlot}:{e.ChoosesToken}:"
            + string.Join(",", (e.TokenCandidates ?? new OfficialTokenDefinition[0]).Select(t => $"{t.Id}/{t.Hp}/{t.Atk}/{t.Def}/{t.AfterDirectAttackTrait?.EffectId}"))));

        // ---------- F6 독분 뿌리기 (D-01) ----------

        [Test]
        public void F6_ZeroEligibleEnemies_NormalUse_NoEffect()
        {
            var card = InHand(SK03);
            int crystal = _ctx.Player.CurrentCrystal;

            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(card, null));

            Assert.AreEqual(crystal - 2, _ctx.Player.CurrentCrystal, "정상 비용");
            Assert.AreEqual(CardZone.DiscardPile, card.Zone, "정상 카드 이동");
            Assert.AreEqual(0, Last.Events.Count(e => IsStatus(e, "Poison")), "효과 0");
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(Last).IsValid);
        }

        [Test]
        public void F6_OneEligibleEnemy_Poison1()
        {
            var enemy = Enemy("E1", SlotPosition.Front);
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(InHand(SK03), null));
            Assert.AreEqual(1, enemy.Statuses.Stacks(StatusType.Poison));
        }

        [Test]
        public void F6_TwoOrMore_EachPoison2_InAppearanceOrder()
        {
            var first = Enemy("E1", SlotPosition.Back);
            var second = Enemy("E2", SlotPosition.Front);
            var third = Enemy("E3", SlotPosition.Middle);

            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(InHand(SK03), null));

            foreach (var e in new[] { first, second, third }) Assert.AreEqual(2, e.Statuses.Stacks(StatusType.Poison), e.UnitId);
            var order = Last.Events.Where(e => IsStatus(e, "Poison")).Select(e => e.TargetEntityId).ToList();
            CollectionAssert.AreEqual(new[] { first.EntityId, second.EntityId, third.EntityId }, order, "등장 순서 고정");
        }

        [Test]
        public void F6_ExcludesIndependentBossAndQueue_IncludesBossMinion()
        {
            var boss = new RuntimeEnemy("B", "ENE_TEST_BOSS", 50, 3, 0, isBoss: true);
            Assert.IsTrue(_ctx.Field.PlaceBoss(boss, _ctx));
            var minion = new RuntimeEnemy("M", "ENE_TEST_MINION", 20, 2, 0, isBoss: false) { SummonedBy = boss };
            Assert.IsTrue(_ctx.Field.PlaceEnemy(minion, SlotPosition.Front, _ctx));

            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(InHand(SK03), null));

            Assert.AreEqual(0, boss.Statuses.Stacks(StatusType.Poison), "독립 보스 본체 제외");
            Assert.AreEqual(1, minion.Statuses.Stacks(StatusType.Poison), "보스 하수인 포함, 적격 1기 → Poison 1");
        }

        [Test]
        public void F6_ReserveQueueAndLaterReinforcement_NotIncluded()
        {
            var front = Enemy("E1", SlotPosition.Front, hp: 3);
            var back = Enemy("E2", SlotPosition.Back);
            var queued = new RuntimeEnemy("Q1", "ENE_TEST", 30, 1, 0, false);
            Assert.IsTrue(_ctx.TryEnqueueReserveEnemy(queued));

            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(InHand(SK03), null));
            Assert.AreEqual(0, queued.Statuses.Stacks(StatusType.Poison), "대기열 제외");

            _ctx.ExecuteJudgment(new JudgmentInputRecord("Kill"), c =>
                c.Queue.EnqueueMain(new DamageAction { Target = front, BaseDamage = 999, IgnoreDefense = true, IgnoreShield = true }), JudgmentInputKind.System);
            Assert.IsTrue(_ctx.Enemies.Contains(queued), "충원됨");
            Assert.AreEqual(0, queued.Statuses.Stacks(StatusType.Poison), "후속 충원 대상 없음");
            Assert.AreEqual(2, back.Statuses.Stacks(StatusType.Poison));
        }

        [Test]
        public void F6_PoisonCap_19To20()
        {
            var a = Enemy("E1", SlotPosition.Front);
            var b = Enemy("E2", SlotPosition.Middle);
            a.Statuses.Apply(StatusType.Poison, 19, _ctx);
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(InHand(SK03), null));
            Assert.AreEqual(20, a.Statuses.Stacks(StatusType.Poison), "상한 20");
            Assert.AreEqual(2, b.Statuses.Stacks(StatusType.Poison));
        }

        // ---------- F7 새벽의 이장 (CORE-01, FIX-03) ----------

        [Test]
        public void F7_RecallsChosenOriginalMonsterInstance_EventAndCost()
        {
            var keep = InDiscard("NEC_MON_001");
            var chosen = InDiscard("NEC_MON_001");
            var card = InHand(SK07);
            int crystal = _ctx.Player.CurrentCrystal;

            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay { Card = card, ChosenCard = chosen }));

            Assert.AreEqual(CardZone.Hand, chosen.Zone, "고른 인스턴스만 이동");
            Assert.AreEqual(CardZone.DiscardPile, keep.Zone, "같은 정의의 다른 인스턴스는 그대로");
            Assert.AreEqual(crystal - 1, _ctx.Player.CurrentCrystal);
            Assert.AreEqual(CardZone.DiscardPile, card.Zone);
            var moved = Last.Events.Single(e => e.Kind == BattleEventKind.CardMoved && e.CardInstanceId == chosen.InstanceId);
            Assert.AreEqual("DiscardPile>Hand", moved.DetailCode);
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(Last).IsValid);
            Assert.AreEqual(CardPick.DiscardOriginalMonster, _ctx.Cards.Get(SK07).OfficialComposite.Handler.Pick);
        }

        [Test]
        public void F7_SecondUseSameRound_Rejected_NextRoundAllowed()
        {
            var target1 = InDiscard("NEC_MON_001");
            var target2 = InDiscard("NEC_MON_001");
            var first = InHand(SK07);
            var second = InHand(SK07);
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay { Card = first, ChosenCard = target1 }));

            var before = Take(second);
            Assert.AreEqual(PlayResult.InvalidTarget, _ctx.PlayCard(new CardPlay { Card = second, ChosenCard = target2 }), "동일 정의 라운드 1회 (복수 인스턴스 합산)");
            AssertUnchanged(before, second, "한도 사전 거부");
            Assert.AreEqual(CardZone.DiscardPile, target2.Zone);

            NextRound();
            Assert.AreEqual(CardZone.DiscardPile, target2.Zone);
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay { Card = InHand(SK07), ChosenCard = target2 }), "다음 라운드 재사용");
            Assert.AreEqual(CardZone.Hand, target2.Zone);
        }

        [Test]
        public void F7_IneligibleOrMissingChoice_RejectedWithZeroChange()
        {
            var card = InHand(SK07);
            var skill = InDiscard("NEC_SKL_002");
            var inHand = InHand("NEC_MON_001");
            var exhausted = InHand("NEC_MON_001");
            _ctx.Player.Deck.ExhaustFromHand(exhausted);
            var temporary = InDiscard("NEC_MON_001");
            temporary.EchoOriginalInstanceId = 1;
            var generated = InDiscard("NEC_MON_001");
            generated.CreationEffectId = "TEST_GENERATED";
            var fusion = InDiscard("NEC_MON_001");
            fusion.IsBattleFusionResult = true;
            var outsideRun = InDiscard("NEC_MON_001");
            outsideRun.IsFromRunDeck = false;
            var otherDeck = new RuntimeDeck(new[] { new RuntimeCard(++_nextId, "NEC_MON_001", 1) }, _ctx.Random, shuffle: false);
            var foreign = otherDeck.DrawPile[0];

            foreach (var (choice, label) in new (RuntimeCard, string)[]
            {
                (null, "미선택"), (skill, "몬스터 아님"), (inHand, "버린 더미 아님"), (exhausted, "소멸 영역"), (temporary, "임시 카드"),
                (generated, "전투 생성 카드"), (fusion, "융합 결과"), (outsideRun, "런 덱 출신 아님"), (foreign, "외부 덱"),
            })
            {
                var before = Take(card);
                Assert.AreNotEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay { Card = card, ChosenCard = choice }), label);
                AssertUnchanged(before, card, label);
            }
        }

        [Test]
        public void F7_NoCandidate_Rejected()
        {
            var card = InHand(SK07);
            var before = Take(card);
            Assert.AreEqual(PlayResult.InvalidTarget, _ctx.PlayCard(card, null), "후보 없음");
            AssertUnchanged(before, card, "후보 없음");
        }

        [Test]
        public void F7_HandFullIncludingUsedCard_RecallSucceeds()
        {
            var chosen = InDiscard("NEC_MON_001");
            var card = InHand(SK07);
            while (_ctx.Player.Deck.Hand.Count < RuntimeDeck.HandLimit) InHand("NEC_SKL_002");

            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay { Card = card, ChosenCard = chosen }));

            Assert.AreEqual(CardZone.Hand, chosen.Zone, "사용 카드가 빠진 공간으로 회수");
            Assert.AreEqual(RuntimeDeck.HandLimit, _ctx.Player.Deck.Hand.Count);
        }

        [Test]
        public void F7_ActualMoveFailure_DoesNotConsumeRoundLimit()
        {
            var effect = _ctx.Cards.Get(SK07).OfficialComposite.Effects.Single();
            var chosen = InDiscard("NEC_MON_001");
            while (_ctx.Player.Deck.Hand.Count < RuntimeDeck.HandLimit) InHand("NEC_SKL_002");
            bool moved = true;

            _ctx.ExecuteJudgment(new JudgmentInputRecord("RecallAtFullHand"), c => moved = OfficialCompositeRuntime.ExecuteRecall(c, effect, chosen, null), JudgmentInputKind.System);

            Assert.IsFalse(moved, "실제 회수 시점 손패 초과");
            Assert.AreEqual(CardZone.DiscardPile, chosen.Zone, "카드는 버린 더미 그대로");
            Assert.AreEqual(0, Last.Events.Count(e => e.Kind == BattleEventKind.HandOverflow || e.Kind == BattleEventKind.CardMoved));
            Assert.IsFalse(OfficialCompositeRuntime.IsRoundLimitReached(_ctx, effect), "실패는 한도 미소비");

            _ctx.Player.Deck.DiscardFromHand(_ctx.Player.Deck.Hand[0]);
            var card = InHand(SK07);
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay { Card = card, ChosenCard = chosen }), "같은 라운드 정상 사용 가능");
            Assert.AreEqual(CardZone.Hand, chosen.Zone);
            Assert.IsTrue(OfficialCompositeRuntime.IsRoundLimitReached(_ctx, effect));
        }

        // ---------- F9 뼈의 분배 (CORE-02, D-02, FIX-04) ----------

        [Test]
        public void F9_AfterActualSacrifice_OtherAlliesAtkPlusOne_UntilNextRoundStep9()
        {
            var victim = Ally(SlotPosition.Front);
            var b = Ally(SlotPosition.Middle);
            var c = Ally(SlotPosition.Back);
            int baseAtk = _ctx.EffectiveAttack(b);
            var card = InHand(GK07);
            int crystal = _ctx.Player.CurrentCrystal;

            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(card, victim));

            var batch = Last;
            int sacrificed = IndexOf(batch, BattleEventKind.Sacrificed);
            int died = IndexOf(batch, BattleEventKind.UnitDied);
            int buff = IndexOf(batch, BattleEventKind.StatusChanged, e => e.DetailCode.StartsWith("AtkBuff:EFF.NEC.GK07", StringComparison.Ordinal));
            Assert.That(sacrificed, Is.GreaterThanOrEqualTo(0));
            Assert.That(buff, Is.GreaterThan(died), "희생·사망 처리 뒤 수혜자 확정");
            Assert.IsTrue(victim.IsDead);
            Assert.AreEqual(crystal - 1, _ctx.Player.CurrentCrystal);
            Assert.AreEqual(CardZone.DiscardPile, card.Zone);
            Assert.AreEqual(baseAtk + 1, _ctx.EffectiveAttack(b));
            Assert.AreEqual(baseAtk + 1, _ctx.EffectiveAttack(c));

            _ctx.EndTurn();
            Assert.AreEqual(baseAtk + 1, _ctx.EffectiveAttack(b), "R1 종료 유지");
            _ctx.BeginTurn();
            Assert.AreEqual(baseAtk + 1, _ctx.EffectiveAttack(b), "R2 전투 중 유지");
            _ctx.EndTurn();
            Assert.AreEqual(baseAtk, _ctx.EffectiveAttack(b), "R2 단계 9 종료 제거");
            Assert.AreEqual(baseAtk, _ctx.EffectiveAttack(c));
        }

        [Test]
        public void F9_PartialDuplicate_NoStackNoRefresh_NewAllyBenefits()
        {
            var victim1 = Ally(SlotPosition.Front);
            var victim2 = Ally(SlotPosition.Middle);
            var b = Ally(SlotPosition.Back);
            int baseAtk = _ctx.EffectiveAttack(b);
            _ctx.Player.CurrentCrystal = 10;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(InHand(GK07), victim1));
            Assert.AreEqual(baseAtk + 1, _ctx.EffectiveAttack(b));

            NextRound();
            _ctx.Player.CurrentCrystal = 10;
            var fresh = Ally(SlotPosition.Front);
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(InHand(GK07), victim2), "일부 중복이어도 사용");

            Assert.AreEqual(baseAtk + 1, _ctx.EffectiveAttack(b), "중첩 금지");
            Assert.AreEqual(baseAtk + 1, _ctx.EffectiveAttack(fresh), "새 적격 개체는 적용");
            Assert.AreEqual(0, Last.Events.Count(e => e.TargetEntityId == b.EntityId && e.DetailCode != null && e.DetailCode.StartsWith("AtkBuff", StringComparison.Ordinal)), "기존 버프 수치·기간 변경 없음");
            _ctx.EndTurn();
            Assert.AreEqual(baseAtk, _ctx.EffectiveAttack(b), "갱신 금지: R1 부여분은 R2 종료에 만료");
            Assert.AreEqual(baseAtk + 1, _ctx.EffectiveAttack(fresh), "R2 부여분은 R3 종료까지");
        }

        [Test]
        public void F9_AllDuplicateOrNoRecipient_CostAndSacrificeKept()
        {
            var victim1 = Ally(SlotPosition.Front);
            var victim2 = Ally(SlotPosition.Middle);
            var b = Ally(SlotPosition.Back);
            _ctx.Player.CurrentCrystal = 10;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(InHand(GK07), victim1));
            var second = InHand(GK07);
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(second, victim2), "희생 전 전원 중복이라도 사전 거부 없음");
            Assert.IsTrue(victim2.IsDead, "희생 유지");
            Assert.AreEqual(8, _ctx.Player.CurrentCrystal, "비용 유지");
            Assert.AreEqual(CardZone.DiscardPile, second.Zone);
            Assert.AreEqual(0, Last.Events.Count(e => e.DetailCode != null && e.DetailCode.StartsWith("AtkBuff", StringComparison.Ordinal)), "수혜자 0");

            var lone = NewBattle(83, out var sink);
            var only = Ally(SlotPosition.Front, lone);
            Assert.AreEqual(PlayResult.Ok, lone.PlayCard(InHand(GK07, lone), only), "수혜자 0기 정상 사용");
            Assert.IsTrue(only.IsDead);
            Assert.AreEqual(2, lone.Player.CurrentCrystal);
            Assert.AreEqual(0, sink.Batches.Last().Events.Count(e => e.DetailCode != null && e.DetailCode.StartsWith("AtkBuff", StringComparison.Ordinal)));
        }

        [Test]
        public void F9_SacrificeFails_NoBuff_CostKept()
        {
            var victim = Ally(SlotPosition.Front);
            var b = Ally(SlotPosition.Middle);
            int baseAtk = _ctx.EffectiveAttack(b);
            var card = InHand(GK07);
            PlayResult result = PlayResult.InvalidPhase;

            _ctx.ExecuteJudgment(new JudgmentInputRecord("Race"), c =>
            {
                c.Queue.EnqueueMain(new DamageAction { Target = victim, BaseDamage = 999, IgnoreDefense = true, IgnoreShield = true });
                result = CardPlayer.Play(c, new CardPlay { Card = card, Target = victim });
            }, JudgmentInputKind.System);

            Assert.AreEqual(PlayResult.Ok, result);
            Assert.AreEqual(1, Last.Events.Count(e => e.Kind == BattleEventKind.SacrificeSkipped));
            Assert.AreEqual(baseAtk, _ctx.EffectiveAttack(b), "실제 희생 0 → 강화 없음");
            Assert.AreEqual(2, _ctx.Player.CurrentCrystal, "환불 없음");
        }

        [Test]
        public void F9_UnitAppearingInDeathTriggerProcessing_BecomesRecipient()
        {
            var victim = Ally(SlotPosition.Front);
            var existing = Ally(SlotPosition.Middle);
            int existingBase = _ctx.EffectiveAttack(existing);
            // 희생 Death·Trigger 처리 안에서 배치를 마친 개체 (보상 Main 전에 등장)
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, victim, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "Token", x =>
                    new SummonAction { Unit = MonsterFactory.Token(4, 2, 0), Position = SlotPosition.Back }.Execute(x)));

            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(InHand(GK07), victim));

            var token = _ctx.Allies.Single(a => a.IsToken && !a.IsDead);
            Assert.AreEqual(2 + 1, _ctx.EffectiveAttack(token), "Death·Trigger 뒤 등장한 적격 개체 포함");
            Assert.AreEqual(existingBase + 1, _ctx.EffectiveAttack(existing), "기존 적격 아군과 신규 개체 혼합");
            var batch = Last;
            int summoned = IndexOf(batch, BattleEventKind.UnitSummoned, e => e.TargetEntityId == token.EntityId);
            int buffed = IndexOf(batch, BattleEventKind.StatusChanged, e => e.TargetEntityId == token.EntityId && e.DetailCode.StartsWith("AtkBuff", StringComparison.Ordinal));
            Assert.That(buffed, Is.GreaterThan(summoned), "Trigger 안 배치 → 보상 Main 강화");
        }

        /// <summary>
        /// FIX-01: 희생의 Death 트리거가 소환을 별도 Main으로 등록하면(`Field.TrySummonAlly`, 제품 경로) 그 Main은 카드 사용 ②에서 먼저
        /// 등록된 F9 보상 Main 뒤에 실행된다 (`RD05-F07`·`F10` Main FIFO, `RD-08` §5.4 ②). 그래서 수혜자가 아니다.
        /// </summary>
        [Test]
        public void F9_SummonQueuedAsSeparateMainByDeathTrigger_RunsAfterRewardMain_NotRecipient()
        {
            var victim = Ally(SlotPosition.Front);
            var existing = Ally(SlotPosition.Middle);
            int existingBase = _ctx.EffectiveAttack(existing);
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, victim, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "QueueToken", x =>
                    Assert.AreEqual(SummonResult.Placed, x.Field.TrySummonAlly(MonsterFactory.Token(4, 2, 0), null, x))));

            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(InHand(GK07), victim));

            var token = _ctx.Allies.Single(a => a.IsToken && !a.IsDead);
            Assert.AreEqual(2, _ctx.EffectiveAttack(token), "보상 Main 뒤 배치 → 수혜자 아님");
            Assert.AreEqual(existingBase + 1, _ctx.EffectiveAttack(existing));
            var batch = Last;
            int died = IndexOf(batch, BattleEventKind.UnitDied, e => e.TargetEntityId == victim.EntityId);
            int buff = IndexOf(batch, BattleEventKind.StatusChanged, e => e.TargetEntityId == existing.EntityId && e.DetailCode.StartsWith("AtkBuff:EFF.NEC.GK07", StringComparison.Ordinal));
            int summoned = IndexOf(batch, BattleEventKind.UnitSummoned, e => e.TargetEntityId == token.EntityId);
            Assert.That(new[] { died, buff, summoned }, Is.Ordered, "희생 사망 → F9 강화 → 별도 Main 소환");
            Assert.That(died, Is.GreaterThanOrEqualTo(0));
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(batch).IsValid, "원인 연결");
        }

        [Test]
        public void F9_AllyDyingDuringDeathTriggerProcessing_Excluded()
        {
            var victim = Ally(SlotPosition.Front);
            var b = Ally(SlotPosition.Middle);
            var c = Ally(SlotPosition.Back);
            int baseAtk = _ctx.EffectiveAttack(b);
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, victim, (ctx, info) =>
                new EffectAction(BattleActionType.Trigger, "Collapse", x =>
                    new DamageAction { Target = c, BaseDamage = 999, IgnoreDefense = true, IgnoreShield = true }.Execute(x)));

            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(InHand(GK07), victim));

            Assert.IsTrue(c.IsDead, "파생 처리 중 사망");
            Assert.AreEqual(baseAtk + 1, _ctx.EffectiveAttack(b));
            Assert.AreEqual(0, Last.Events.Count(e => e.TargetEntityId == c.EntityId && e.DetailCode != null && e.DetailCode.StartsWith("AtkBuff", StringComparison.Ordinal)), "사망 개체 제외");
        }

        [Test]
        public void F9_TargetLeavesAndNewEntity_DoesNotInherit()
        {
            var victim = Ally(SlotPosition.Front);
            var b = Ally(SlotPosition.Middle);
            int baseAtk = _ctx.EffectiveAttack(b);
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(InHand(GK07), victim));
            Assert.AreEqual(baseAtk + 1, _ctx.EffectiveAttack(b));

            SacrificeTestSupport.SacrificeByEffect(_ctx, b);
            Assert.IsTrue(b.IsDead, "대상 이탈");
            var bCard = b.SourceCard;
            Assert.AreEqual(CardZone.DiscardPile, bCard.Zone);
            _ctx.Player.Deck.ReturnToHand(bCard);
            _ctx.Player.CurrentCrystal += bCard.Cost;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(bCard, null, SlotPosition.Middle));
            var resummoned = (RuntimeMonster)_ctx.Field.At(TeamType.Player, SlotPosition.Middle);
            Assert.AreNotSame(b, resummoned);
            Assert.AreNotEqual(b.EntityId, resummoned.EntityId);
            Assert.AreEqual(baseAtk, _ctx.EffectiveAttack(resummoned), "새 개체 ID는 효과를 상속하지 않는다");
        }

        // ---------- F8 발굴 신호 (CORE-03·04, FIX-05) ----------

        [TestCase(TK01, 4, 2, 0)]
        [TestCase(TK02, 5, 1, 1)]
        [TestCase(TK03, 3, 1, 0)]
        public void F8_DigSignal_CreatesChosenToken_ShieldOnlyOnCreated(string tokenId, int hp, int atk, int def)
        {
            var existing = Ally(SlotPosition.Front);
            int existingShield = existing.Shield;
            var card = InHand(GK08);
            int crystal = _ctx.Player.CurrentCrystal;

            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay { Card = card, TokenChoices = new[] { tokenId } }));

            var token = _ctx.Allies.Single(a => a.IsToken);
            Assert.AreEqual(tokenId, token.DataId);
            Assert.AreEqual((hp, atk, def), (token.MaxHP.FinalValue, token.Attack.FinalValue, token.Defense.FinalValue));
            Assert.AreEqual(SlotPosition.Middle, _ctx.Field.PositionOf(token), "예약되지 않은 첫 빈 슬롯");
            Assert.IsNull(token.SourceCard, "스킬 카드를 SourceCard로 연결하지 않음");
            Assert.AreEqual(1, token.Shield, "실제 생성 개체 Shield 1");
            Assert.AreEqual(existingShield, existing.Shield, "기존 개체 오적용 없음");
            Assert.AreEqual(crystal - 1, _ctx.Player.CurrentCrystal);
            Assert.AreEqual(CardZone.DiscardPile, card.Zone);

            var batch = Last;
            int summoned = IndexOf(batch, BattleEventKind.UnitSummoned, e => e.TargetEntityId == token.EntityId);
            int created = IndexOf(batch, BattleEventKind.TokensCreated);
            int shield = IndexOf(batch, BattleEventKind.StatusChanged, e => e.TargetEntityId == token.EntityId && IsStatus(e, "Shield"));
            Assert.That(created, Is.GreaterThan(summoned));
            Assert.That(shield, Is.GreaterThan(summoned), "UnitSummoned 이후 Shield");
            Assert.AreEqual(1, batch.Events[created].DeltaValue, "요청 수");
            Assert.AreEqual(1, batch.Events[created].AfterValue, "실제 생성 수");
            Assert.AreEqual($"{tokenId}:{token.EntityId.Value}", batch.Events[created].DetailCode);
            var result = _ctx.OfficialTokenCreations.Single();
            Assert.AreEqual(tokenId, result.DefinitionId);
            Assert.AreEqual(1, result.Requested);
            Assert.AreEqual(1, result.Created);
            CollectionAssert.AreEqual(new[] { token.EntityId.Value }, result.CreatedEntityIds);
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(batch).IsValid);
        }

        [Test]
        public void F8_DigSignal_InvalidTokenChoices_RejectedWithZeroChange()
        {
            var card = InHand(GK08);
            foreach (var (choices, label) in new (string[], string)[]
            {
                (null, "미선택"), (new string[0], "빈 선택"), (new[] { TK01, TK02 }, "복수 선택"), (new[] { TK01, TK01 }, "중복 선택"),
                (new[] { "RD15_M_NEC_TK04" }, "후보 밖"), (new[] { "TOKEN_SKELETON" }, "후보 밖 레거시 토큰"), (new string[] { null }, "null 선택"),
            })
            {
                var before = Take(card);
                Assert.AreEqual(PlayResult.InvalidTarget, _ctx.PlayCard(new CardPlay { Card = card, TokenChoices = choices }), label);
                AssertUnchanged(before, card, label);
            }
        }

        [Test]
        public void TokenChoices_OnCardsThatDoNotTakeThem_Rejected()
        {
            Enemy("E1", SlotPosition.Front);
            foreach (string id in new[] { SK03, "NEC_SKL_002" })
            {
                var card = InHand(id);
                _ctx.Player.CurrentCrystal = 10;
                var before = Take(card);
                Assert.AreEqual(PlayResult.InvalidTarget, _ctx.PlayCard(new CardPlay { Card = card, TokenChoices = new[] { TK01 } }), id + " 과잉 입력");
                AssertUnchanged(before, card, id);
            }
        }

        [Test]
        public void F8_DigSignal_NoEmptySlot_CreatesZero_CostKept_NoShield()
        {
            var allies = new[] { Ally(SlotPosition.Front), Ally(SlotPosition.Middle), Ally(SlotPosition.Back), Ally(SlotPosition.Extra1) };
            var card = InHand(GK08);
            int crystal = _ctx.Player.CurrentCrystal;

            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay { Card = card, TokenChoices = new[] { TK02 } }));

            Assert.AreEqual(crystal - 1, _ctx.Player.CurrentCrystal);
            Assert.AreEqual(CardZone.DiscardPile, card.Zone);
            Assert.AreEqual(0, _ctx.Allies.Count(a => a.IsToken));
            Assert.IsTrue(allies.All(a => a.Shield == 0), "Shield 0");
            var created = Last.Events.Single(e => e.Kind == BattleEventKind.TokensCreated);
            Assert.AreEqual(1, created.DeltaValue);
            Assert.AreEqual(0, created.AfterValue, "생성 0");
            Assert.AreEqual(0, Last.Events.Count(e => IsStatus(e, "Shield") && e.DeltaValue > 0));
        }

        [Test]
        public void F8_TokenChoiceInput_IsCopied()
        {
            var card = InHand(GK08);
            var choices = new List<string> { TK03 };
            var request = new CardPlay { Card = card, TokenChoices = choices };
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(request));
            choices[0] = TK01;
            Assert.AreEqual(TK03, _ctx.Allies.Single(a => a.IsToken).DataId);
            Assert.AreEqual(TK03, _ctx.OfficialTokenCreations.Single().DefinitionId, "결과는 사용 시점 사본으로 확정");
        }

        // ---------- F8 후열 교대 (CORE-04·05, FIX-05·06) ----------

        [Test]
        public void F8_RearSwap_EmptySlotReserved_TK02Shield2_ReservationConsumed()
        {
            var victim = Ally(SlotPosition.Front);
            var other = Ally(SlotPosition.Middle);
            var card = InHand(GK06);
            int crystal = _ctx.Player.CurrentCrystal;

            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(card, victim));

            var token = _ctx.Allies.Single(a => a.IsToken);
            Assert.AreEqual(TK02, token.DataId);
            Assert.AreEqual(SlotPosition.Back, _ctx.Field.PositionOf(token), "기존 첫 빈 슬롯 예약");
            Assert.AreEqual(2, token.Shield);
            Assert.AreEqual(0, other.Shield);
            Assert.IsNull(token.SourceCard);
            Assert.AreEqual(0, _ctx.Field.ReservedAllySlotCount, "잔존 예약 0");
            Assert.AreEqual(crystal - 1, _ctx.Player.CurrentCrystal);
            Assert.AreEqual(CardZone.DiscardPile, card.Zone);
            var batch = Last;
            int reserved = IndexOf(batch, BattleEventKind.AllySummonSlotReserved);
            int sacrificed = IndexOf(batch, BattleEventKind.Sacrificed);
            int died = IndexOf(batch, BattleEventKind.UnitDied);
            int consumed = IndexOf(batch, BattleEventKind.AllySummonSlotConsumed);
            int summoned = IndexOf(batch, BattleEventKind.UnitSummoned, e => e.TargetEntityId == token.EntityId);
            int created = IndexOf(batch, BattleEventKind.TokensCreated);
            int shield = IndexOf(batch, BattleEventKind.StatusChanged, e => e.TargetEntityId == token.EntityId && IsStatus(e, "Shield"));
            Assert.That(new[] { reserved, sacrificed, died, consumed, summoned, created, shield }, Is.Ordered, "예약 → 희생 → 사망 → 소비 → 배치 → 결과 → Shield");
            Assert.That(reserved, Is.GreaterThanOrEqualTo(0));
            Assert.AreEqual("Back", batch.Events[reserved].DetailCode);
            Assert.AreEqual(1, batch.Events.Count(e => e.Kind == BattleEventKind.TokensCreated), "결과 사건 중복 없음");
            Assert.AreEqual(0, batch.Events.Count(e => e.Kind == BattleEventKind.AllySummonFailed));
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(batch).IsValid);
        }

        [Test]
        public void F8_RearSwap_IgnoresPositionInput_ReservesFirstEmptySlot()
        {
            var victim = Ally(SlotPosition.Front);
            Ally(SlotPosition.Middle);
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay { Card = InHand(GK06), Target = victim, Position = SlotPosition.Extra1 }));
            var token = _ctx.Allies.Single(a => a.IsToken);
            Assert.AreEqual(SlotPosition.Back, _ctx.Field.PositionOf(token), "지정 칸이 아니라 예약되지 않은 첫 빈 슬롯");
            Assert.AreEqual(0, _ctx.Field.ReservedAllySlotCount);
        }

        [Test]
        public void F8_RearSwap_FullField_ReleasedSlotReserved_DerivedSummonCannotIntrude()
        {
            var allies = new[] { Ally(SlotPosition.Front), Ally(SlotPosition.Middle), Ally(SlotPosition.Back), Ally(SlotPosition.Extra1) };
            var victim = allies[1];
            int derived = 0;
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, victim, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "Ghoul", x =>
                {
                    if (x.Field.TrySummonAlly(MonsterFactory.Token(4, 2, 0), null, x) == SummonResult.Placed) derived++;
                }));

            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(InHand(GK06), victim));

            Assert.AreEqual(0, derived, "예약 슬롯 침범 없음");
            var token = _ctx.Allies.Single(a => a.IsToken && !a.IsDead);
            Assert.AreEqual(TK02, token.DataId);
            Assert.AreEqual(SlotPosition.Middle, _ctx.Field.PositionOf(token), "첫 실제 희생 해제 슬롯");
            Assert.AreEqual(2, token.Shield);
            Assert.AreEqual(0, _ctx.Field.ReservedAllySlotCount);
        }

        [Test]
        public void F8_RearSwap_SacrificeFails_NoToken_NoShield_ReservationReleased()
        {
            var victim = Ally(SlotPosition.Front);
            var card = InHand(GK06);
            PlayResult result = PlayResult.InvalidPhase;

            _ctx.ExecuteJudgment(new JudgmentInputRecord("Race"), c =>
            {
                c.Queue.EnqueueMain(new DamageAction { Target = victim, BaseDamage = 999, IgnoreDefense = true, IgnoreShield = true });
                result = CardPlayer.Play(c, new CardPlay { Card = card, Target = victim });
            }, JudgmentInputKind.System);

            Assert.AreEqual(PlayResult.Ok, result);
            Assert.AreEqual(0, _ctx.Allies.Count(a => a.IsToken), "토큰 없음");
            Assert.AreEqual(0, Last.Events.Count(e => IsStatus(e, "Shield") && e.DeltaValue > 0), "Shield 없음");
            Assert.AreEqual(0, _ctx.Field.ReservedAllySlotCount, "예약 해제");
            Assert.AreEqual(1, Last.Events.Count(e => e.Kind == BattleEventKind.AllySummonSlotReleased));
            Assert.AreEqual(0, Last.Events.Count(e => e.Kind == BattleEventKind.AllySummonSlotConsumed));
            Assert.AreEqual(2, _ctx.Player.CurrentCrystal, "비용 유지");
            Assert.AreEqual(CardZone.DiscardPile, card.Zone);
            Assert.AreEqual(0, _ctx.OfficialTokenCreations.Count, "생성 시도 없음");
        }

        /// <summary>
        /// FIX-04: 실제 희생 성공 뒤 예약 칸 배치 실패. 같은 JU의 Death 트리거가 공개 `SummonAction`(지정 칸)으로 예약을 무시하고
        /// 예약 칸을 점유하면 TK02는 덮어쓰지 않고 실패한다: 예약 해제, AllySummonFailed, TokensCreated 요청 1·실제 0·빈 ID, Shield 없음.
        /// </summary>
        [Test]
        public void F8_RearSwap_ReservedSlotOccupiedAfterSacrifice_PlacementFails_ZeroResult()
        {
            // FIX-QA-06 2차 방어 (`PM-R06`, #381 T51·EX-15): 직접 SummonAction은 1차 방어에서 막히므로, 테스트 전용 Reflection으로
            // 정합 강제 점유(유효 EntityId·Allies 등록·생존·슬롯 일치)를 만든다. 제품 어셈블리에 우회 API는 없다.
            var victim = Ally(SlotPosition.Front);
            var other = Ally(SlotPosition.Middle);
            RuntimeMonster intruder = other;
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, victim, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "Intrude", x =>
                {
                    Assert.IsTrue(x.Field.IsAllySlotReserved(SlotPosition.Back), "희생 전 Back 예약");
                    FixQa06Force.MoveIntoSlot(x, intruder, SlotPosition.Back);
                }));
            var card = InHand(GK06);
            var intruderId = intruder.EntityId;

            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(card, victim));

            Assert.IsTrue(victim.IsDead, "실제 희생 성공");
            Assert.AreSame(intruder, _ctx.Field.At(TeamType.Player, SlotPosition.Back), "점유 개체를 덮어쓰지 않음");
            Assert.AreEqual(intruderId, intruder.EntityId, "점유 개체 ID 보존");
            Assert.AreEqual(0, _ctx.Allies.Count(a => a.DataId == TK02), "TK02 생성 0");
            Assert.AreEqual(0, intruder.Shield, "Shield 미적용");
            Assert.AreEqual(1, Last.Events.Count(e => e.Kind == BattleEventKind.AllySummonSlotReleased), "소유 예약 정상 해제");
            Assert.AreEqual(0, _ctx.Field.ReservedAllySlotCount, "잔존 예약 0");
            Assert.AreEqual(2, _ctx.Player.CurrentCrystal, "비용 유지");
            Assert.AreEqual(CardZone.DiscardPile, card.Zone);
            var batch = Last;
            Assert.AreEqual("ReservedSlotOccupied", batch.Events.Single(e => e.Kind == BattleEventKind.AllySummonFailed).DetailCode);
            Assert.AreEqual(0, batch.Events.Count(e => e.Kind == BattleEventKind.AllySummonSlotConsumed));
            var created = batch.Events.Single(e => e.Kind == BattleEventKind.TokensCreated);
            Assert.AreEqual(((int?)1, (int?)0, TK02 + ":"), (created.DeltaValue, created.AfterValue, created.DetailCode), "요청 1·실제 0·빈 ID 목록");
            Assert.That(IndexOf(batch, BattleEventKind.TokensCreated), Is.GreaterThan(IndexOf(batch, BattleEventKind.AllySummonFailed)));
            var result = _ctx.OfficialTokenCreations.Single();
            Assert.AreEqual((TK02, 1, 0), (result.DefinitionId, result.Requested, result.Created));
            CollectionAssert.IsEmpty(result.CreatedEntityIds);
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(batch).IsValid);
        }

        /// <summary>
        /// FIX-QA-06 1차 방어 (#381 T09·EX-15): 희생 뒤 파생 효과의 직접 <see cref="SummonAction"/>은 GK06 예약 칸(Back)에 들어갈 수 없다.
        /// 침입 개체는 등록되지 않고, TK02는 자기 예약 칸에 정상 생성된다.
        /// </summary>
        [Test]
        public void F8_RearSwap_DirectSummonIntoReservedSlot_FirstDefenseBlocks_TK02Placed()
        {
            var victim = Ally(SlotPosition.Front);
            Ally(SlotPosition.Middle);
            RuntimeMonster intruder = null;
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, victim, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "Intrude", x =>
                {
                    intruder = MonsterFactory.Token(4, 2, 0);
                    new SummonAction { Unit = intruder, Position = SlotPosition.Back }.Execute(x);
                }));

            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(InHand(GK06), victim));

            Assert.IsNull(intruder.EntityId, "침입 개체 등록 0");
            Assert.IsFalse(_ctx.Allies.Contains(intruder));
            var token = _ctx.Allies.Single(a => a.DataId == TK02);
            Assert.AreEqual(SlotPosition.Back, _ctx.Field.PositionOf(token), "TK02는 자기 예약 칸");
            Assert.AreEqual(2, token.Shield);
            var batch = Last;
            Assert.AreEqual("SlotReserved", batch.Events.Single(e => e.Kind == BattleEventKind.AllySummonFailed).DetailCode);
            Assert.AreEqual(1, batch.Events.Count(e => e.Kind == BattleEventKind.AllySummonSlotConsumed));
            var created = batch.Events.Single(e => e.Kind == BattleEventKind.TokensCreated);
            Assert.AreEqual(((int?)1, (int?)1), (created.DeltaValue, created.AfterValue));
            Assert.AreEqual(0, _ctx.Field.ReservedAllySlotCount);
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(batch).IsValid);
        }

        [Test]
        public void F8_RearSwap_EmergencyStop_DiscardsReservation()
        {
            var allies = new[] { Ally(SlotPosition.Front), Ally(SlotPosition.Middle), Ally(SlotPosition.Back), Ally(SlotPosition.Extra1) };
            var victim = allies[0];
            void Endless(BattleContext c) => c.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "Loop", Endless));
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, victim, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "StartLoop", Endless));

            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(InHand(GK06), victim));

            Assert.AreEqual(JudgmentResultCode.EmergencyStopped, Last.ResultCode);
            Assert.AreEqual(0, _ctx.Allies.Count(a => a.IsToken), "강제 소환 없음");
            Assert.AreEqual(0, _ctx.Field.ReservedAllySlotCount, "비상 중단 예약 정리");
        }

        [Test]
        public void F8_RearSwap_NonReservingSacrificeSkill_UnchangedLegacyPath()
        {
            var victim = Ally(SlotPosition.Front);
            Assert.AreEqual(PlayResult.Ok, SacrificeTestSupport.SacrificeByBloodRite(_ctx, victim));
            Assert.AreEqual(0, Last.Events.Count(e => e.Kind == BattleEventKind.AllySummonSlotReserved), "일반 희생 스킬에는 예약 예외 없음");
        }

        // ---------- TK03 역병 해골 (D-03 B) ----------

        private RuntimeMonster CreateToken(string tokenId, BattleContext ctx = null)
        {
            ctx = ctx ?? _ctx;
            int before = ctx.Allies.Count;
            ctx.Player.CurrentCrystal += 1;
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(new CardPlay { Card = InHand(GK08, ctx), TokenChoices = new[] { tokenId } }));
            Assert.AreEqual(before + 1, ctx.Allies.Count);
            return ctx.Allies.Last();
        }

        [Test]
        public void TK03_DirectAttack_PoisonsSurvivingTarget_OncePerRoundPerEntity_ResetsNextRound()
        {
            var tkA = CreateToken(TK03);
            var tkB = CreateToken(TK03);
            var enemy = Enemy("E1", SlotPosition.Front, hp: 50, atk: 0);
            Assert.AreEqual(AttackRejection.NotEligibleThisRound, _ctx.CheckAttack(tkA, enemy), "생성 라운드 공격 금지");
            NextRound();

            Assert.IsTrue(_ctx.TryAttack(tkA, enemy).Accepted);
            Assert.AreEqual(1, enemy.Statuses.Stacks(StatusType.Poison), "생존 상대 Poison 1");
            tkA.BonusAttacksThisTurn = 1;
            Assert.IsTrue(_ctx.TryAttack(tkA, enemy).Accepted);
            Assert.AreEqual(1, enemy.Statuses.Stacks(StatusType.Poison), "개체별 라운드 1회");
            Assert.IsTrue(_ctx.TryAttack(tkB, enemy).Accepted);
            Assert.AreEqual(2, enemy.Statuses.Stacks(StatusType.Poison), "다른 TK03 개체는 독립 한도");

            NextRound();
            int afterTick = enemy.Statuses.Stacks(StatusType.Poison);
            Assert.IsFalse(tkA.IsDead);
            Assert.IsTrue(_ctx.TryAttack(tkA, enemy).Accepted);
            Assert.AreEqual(afterTick + 1, enemy.Statuses.Stacks(StatusType.Poison), "다음 라운드 재발동");
        }

        [Test]
        public void TK03_KilledTarget_NoPoison()
        {
            var tk = CreateToken(TK03);
            var enemy = Enemy("E1", SlotPosition.Front, hp: 1);
            NextRound();
            var result = _ctx.TryAttack(tk, enemy);
            Assert.IsTrue(result.Accepted);
            Assert.IsTrue(enemy.IsDead);
            Assert.AreEqual(0, result.Events.Events.Count(e => IsStatus(e, "Poison")), "사망 상대 미적용");
        }

        [Test]
        public void TK03_SourceDiesInSameBundle_TriggerCancelled()
        {
            var tk = CreateToken(TK03);
            var enemy = Enemy("E1", SlotPosition.Front, hp: 50);
            enemy.CounterDamage = 10;
            NextRound();
            var result = _ctx.TryAttack(tk, enemy);
            Assert.IsTrue(result.Accepted);
            Assert.IsTrue(tk.IsDead, "반사로 출처 사망");
            Assert.AreEqual(0, enemy.Statuses.Stacks(StatusType.Poison), "출처 생존 조건 (RD05-X11)");
        }

        [Test]
        public void TK03_CounterAndOtherTokens_DoNotTrigger()
        {
            var tk = CreateToken(TK03);
            var plain = CreateToken(TK01);
            var enemy = Enemy("E1", SlotPosition.Front, hp: 50);
            NextRound();
            _ctx.ExecuteJudgment(new JudgmentInputRecord("EnemyHit"), c => c.Queue.EnqueueMain(new DamageAction
            {
                Source = enemy, Target = tk, BaseDamage = 1, IsAttack = true, IsDirectAttack = true, EventSource = BattleEventSource.DirectAttack
            }), JudgmentInputKind.System);
            Assert.That(Last.Events.Count(e => e.Kind == BattleEventKind.DamageApplied && e.DetailCode == "Counter"), Is.GreaterThanOrEqualTo(1), "TK03 반격 발생");
            Assert.AreEqual(0, enemy.Statuses.Stacks(StatusType.Poison), "반격 미발동");

            Assert.IsTrue(_ctx.TryAttack(plain, enemy).Accepted);
            Assert.AreEqual(0, enemy.Statuses.Stacks(StatusType.Poison), "TK01은 특성 없음");
        }

        [Test]
        public void TK03_PoisonAtCap_NoGain_DoesNotConsumeLimit()
        {
            var tk = CreateToken(TK03);
            var capped = Enemy("E1", SlotPosition.Front, hp: 50);
            var fresh = Enemy("E2", SlotPosition.Middle, hp: 50);
            capped.Statuses.Apply(StatusType.Poison, 20, _ctx);
            NextRound();

            Assert.IsTrue(_ctx.TryAttack(tk, capped).Accepted);
            Assert.AreEqual(20, capped.Statuses.Stacks(StatusType.Poison), "상한 20 유지");
            tk.BonusAttacksThisTurn = 1;
            Assert.IsTrue(_ctx.TryAttack(tk, fresh).Accepted);
            Assert.AreEqual(1, fresh.Statuses.Stacks(StatusType.Poison), "실제 증가 0은 한도 미소비 (ActualPoisonGainAtLeastOne)");
        }

        [Test]
        public void TK02_FromRearSwap_HasNoAttackTrait()
        {
            var victim = Ally(SlotPosition.Front);
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(InHand(GK06), victim));
            var tk02 = _ctx.Allies.Single(a => a.IsToken);
            var enemy = Enemy("E1", SlotPosition.Front, hp: 50);
            NextRound();
            Assert.IsTrue(_ctx.TryAttack(tk02, enemy).Accepted);
            Assert.AreEqual(0, enemy.Statuses.Stacks(StatusType.Poison), "Shield 결합 토큰 TK02는 특성 없음");
        }

        // ---------- 공통 JU·결정론 (FIX-07) ----------

        [Test]
        public void DuplicateSubmit_SecondRejected_ZeroChange()
        {
            Enemy("E1", SlotPosition.Front);
            var card = InHand(SK03);
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(card, null));
            var before = Take(card);
            Assert.AreEqual(PlayResult.NotInHand, _ctx.PlayCard(card, null), "중복 제출");
            AssertUnchanged(before, card, "중복 제출");
        }

        [Test]
        public void PreSelectionOnly_NoIntermediateChoiceOpened()
        {
            var victim = Ally(SlotPosition.Front);
            Ally(SlotPosition.Middle);
            _ctx.Player.CurrentCrystal = 10;
            InDiscard("NEC_MON_001");
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay { Card = InHand(GK08), TokenChoices = new[] { TK01 } }));
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(InHand(GK07), victim));
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay { Card = InHand(SK07), ChosenCard = _ctx.Player.Deck.DiscardPile.First(c => c.CardId == "NEC_MON_001") }));
            Assert.IsNull(_ctx.ActiveChoice, "F6~F9는 사전 선택만 쓰고 중간 선택을 열지 않는다");
        }

        /// <summary>F6·F8(발굴·후열)·F9와 TK03 생성을 한 전투에서 실제 경로로 실행하고 사건열을 문자열로 돌려준다.</summary>
        private string RunScenario(int seed, Func<string, CardDefinition> cards)
        {
            var ctx = NewBattle(seed, out var sink, cards);
            var victim = Ally(SlotPosition.Front, ctx);
            Ally(SlotPosition.Middle, ctx);
            Enemy("E1", SlotPosition.Front, ctx: ctx);
            Enemy("E2", SlotPosition.Middle, ctx: ctx);
            var recalled = InHand("NEC_MON_001", ctx);
            ctx.Player.Deck.DiscardFromHand(recalled);
            ctx.Player.CurrentCrystal = 10;
            long rng = ctx.Random.ConsumedCount;
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(InHand(SK03, ctx), null));
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(new CardPlay { Card = InHand(SK07, ctx), ChosenCard = recalled }));
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(new CardPlay { Card = InHand(GK08, ctx), TokenChoices = new[] { TK03 } }));
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(InHand(GK06, ctx), victim));
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(InHand(GK07, ctx), ctx.Allies.First(a => !a.IsDead && !a.IsToken)));
            Assert.AreEqual(CardZone.Hand, recalled.Zone, "F7 회수");
            Assert.AreEqual(rng, ctx.Random.ConsumedCount, "추가 RNG 없음");
            return string.Join("\n", sink.Batches.SelectMany(b => b.Events).Select(e =>
                $"{e.Sequence}:{e.Kind}:{e.TargetEntityId}:{e.DeltaValue}:{e.AfterValue}:{e.DetailCode}"));
        }

        [Test]
        public void SameSeedSameInputs_SameEvents_NoRandomConsumed()
        {
            _nextId = 0;
            string first = RunScenario(500, null);
            _nextId = 0;
            Assert.AreEqual(first, RunScenario(500, null));
        }

        private sealed class RecordingSink : IBattleEventSink
        {
            public readonly List<JudgmentEventBatch> Batches = new List<JudgmentEventBatch>();
            public void OnJudgmentSettled(JudgmentEventBatch batch) => Batches.Add(batch);
        }
    }
}
