using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>IMP-099 Core 시험의 공통 전투. 공식 카탈로그의 카드·몬스터를 실제 카드 사용·직접 공격으로 움직인다.</summary>
    public abstract class Imp099CoreBattle
    {
        protected const string Seedling = "RD15_C_ELE_SM01", Imbue = "RD15_C_ELE_SS01", BloodMark = "RD15_C_NEC_SS01";
        protected const string Fire = "RD15_C_ELE_NM05", Water = "RD15_C_ELE_NM06", Wind = "RD15_C_ELE_NM07", Earth = "RD15_C_ELE_NM04";
        protected const string PlagueRat = "RD15_C_NEC_NM06", RottenKnight = "RD15_C_NEC_NM07", Viper = "RD15_C_BEA_NM05", VenomSpider = "RD15_M_BEA_EV03", PlagueSkeleton = "RD15_M_NEC_TK03";

        protected static OfficialProductCatalog Catalog => OfficialBattleFixture.Catalog;

        protected BattleContext _ctx;
        protected RecordingSink _sink;
        protected readonly List<string> _dirs = new List<string>();

        [SetUp]
        public void SetUp() => NewBattle();

        [TearDown]
        public void CleanDirectories()
        {
            foreach (var d in _dirs) if (Directory.Exists(d)) Directory.Delete(d, true);
            _dirs.Clear();
        }

        // ---------- 도우미 ----------

        protected void NewBattle(params string[] relics)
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

        protected sealed class RecordingSink : IBattleEventSink
        {
            public readonly List<JudgmentEventBatch> Batches = new List<JudgmentEventBatch>();
            public void OnJudgmentSettled(JudgmentEventBatch batch) => Batches.Add(batch);
        }

        protected RuntimeEnemy Enemy(string name = "E1", SlotPosition pos = SlotPosition.Front, int hp = 500, int atk = 0, string kit = "ENE_TEST")
        {
            var enemy = new RuntimeEnemy(name, kit, hp, atk, 0, false);
            Assert.IsTrue(_ctx.Field.PlaceEnemy(enemy, pos, _ctx));
            return enemy;
        }

        protected RuntimeCard InHand(string cardId)
        {
            var card = _ctx.Cards.Get(cardId).CreateCard(_ctx.Player.Deck.NextInstanceId());
            card.IsFromRunDeck = true;
            Assert.IsTrue(_ctx.Player.Deck.AddToHand(card), cardId);
            return card;
        }

        protected PlayResult Play(CardPlay play)
        {
            _ctx.Player.CurrentCrystal = play.Card.Cost;
            return _ctx.PlayCard(play);
        }

        protected RuntimeMonster Summon(string cardId, RuntimeUnit target = null) => SummonCard(InHand(cardId), target);

        protected RuntimeMonster SummonCard(RuntimeCard card, RuntimeUnit target = null)
        {
            var play = new CardPlay { Card = card, Target = target };
            Assert.AreEqual(PlayResult.Ok, Play(play), card.CardId);
            return _ctx.Allies.Single(a => ReferenceEquals(a.SourceCard, card));
        }

        /// <summary>진화형·토큰처럼 카드로 직접 낼 수 없는 개체를 공식 정의로 배치한다.</summary>
        protected RuntimeMonster Place(string monsterId)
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

        protected RuntimeMonster Attacker(string id) => id.StartsWith("RD15_M_", StringComparison.Ordinal) ? Place(id) : Summon(id);

        protected PlayResult ImbueOn(RuntimeMonster target, ElementKind element) => Play(new CardPlay { Card = InHand(Imbue), Target = target, Element = element });

        protected RuntimeMonster Transformed(ElementKind element)
        {
            var m = Summon(Seedling);
            Assert.AreEqual(PlayResult.Ok, ImbueOn(m, element));
            return m;
        }

        protected void NextRound()
        {
            _ctx.EndTurn();
            _ctx.BeginTurn();
            _ctx.Player.ResetCrystalForTurn();
        }

        protected void Attack(RuntimeMonster ally, RuntimeEnemy enemy)
        {
            if (ally.RemainingAttacks < 1) ally.BonusAttacksThisTurn++;
            Assert.IsTrue(_ctx.TryAttack(ally, enemy).Accepted, ally.DataId + " 공격");
        }

        protected void Judge(Action<BattleContext> body) => _ctx.ExecuteJudgment(new JudgmentInputRecord("Test"), body, JudgmentInputKind.System);

        protected void Kill(RuntimeUnit unit) =>
            Judge(c => c.Queue.EnqueueMain(new DamageAction { Source = c.Player, Target = unit, BaseDamage = 9999, IgnoreDefense = true, IgnoreShield = true }));

        protected static int Burn(RuntimeUnit u) => u.Statuses.Stacks(StatusType.Burn);
        protected static int Poison(RuntimeUnit u) => u.Statuses.Stacks(StatusType.Poison);
        protected static int Weak(RuntimeUnit u) => u.Statuses.Stacks(StatusType.Weak);

        protected bool VialUsed => _ctx.OfficialRelics.N06Used;

        protected string NewDir()
        {
            string d = Path.Combine(Path.GetTempPath(), "dl-imp099-x3-" + Guid.NewGuid().ToString("N"));
            _dirs.Add(d);
            return d;
        }

        /// <summary>턴 시작 특성까지 도는 진짜 턴 넘김.</summary>
        protected void NextTurn() { _ctx.EndTurn(); _ctx.StartPlayerTurn(); }

        protected string Limits(RuntimeMonster m) => string.Join(" ", OfficialMonsterTraitRuntime.LimitsOf(_ctx, m).Select(l => l.Scope + ":" + l.Remaining + "/" + l.Max));
    }
}
