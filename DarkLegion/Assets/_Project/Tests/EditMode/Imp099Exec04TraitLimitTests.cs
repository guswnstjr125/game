using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;
using K = DarkLegion.Core.OfficialTraitKind;
using S = DarkLegion.Core.OfficialTraitScope;
using T = DarkLegion.Core.OfficialTraitTrigger;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-099 EXEC-04 F06. 한도가 있는 공식 몬스터 특성 44종을 하나씩 실제로 발동시켜 본다.
    /// 라운드 한도 24종, 원본 카드 한도 9종(2종은 라운드 한도와 겹쳐 합집합 31종), 개체 전투 한도 15종(2종은 라운드 한도와 겹친다).
    /// 표의 조건·대상·효과·한도는 `RD-15`에서 손으로 옮겼고, 남은 횟수는 이 시험이 따로 센다.
    /// </summary>
    [Category("IMP_099")]
    public sealed class Imp099Exec04TraitLimitTests : Imp099CoreBattle
    {
        private sealed class Trait
        {
            public string Id, Official;
            public T When; public S Who; public K What;
            public StatusType? Status;
            public int Round, Entity, Card;
            public bool TokenOnly;
            public string Monster => "RD15_M_" + Id.Substring(0, 3) + "_" + Id.Substring(4).Split('.')[0];
            public override string ToString() => Id;
        }

        private static Trait R(string id, string official, T when, S who, K what, int round = 0, int entity = 0, int card = 0, StatusType? status = null, bool token = false) =>
            new Trait { Id = id, Official = official, When = when, Who = who, What = what, Round = round, Entity = entity, Card = card, Status = status, TokenOnly = token };

        private static readonly Trait[] Table =
        {
            R("BEA.EV02", "OnKill", T.OnKill, S.Self, K.AllyAtkAdd, entity: 2),
            R("BEA.EV03", "AfterDirectAttack", T.AfterDirectAttack, S.DirectAttackTarget, K.ApplyStatus, round: 1, status: StatusType.Poison),
            R("BEA.EV04", "OnKill", T.OnKill, S.Self, K.ExtraAttack, round: 1),
            R("BEA.EV05", "OtherAllyEvolved", T.OtherAllyEvolved, S.EvolvedAlly, K.EvolutionOrRevivalBundle, entity: 3),
            R("BEA.EV06", "PlayerTurnStart", T.PlayerTurnStart, S.Self, K.Shield, entity: 3),
            R("BEA.EV07.A", "OnKill", T.OnKill, S.Self, K.AllyAtkAdd, entity: 2),
            R("BEA.EV07.B", "OnKill", T.OnKill, S.Self, K.ExtraAttack, round: 1),
            R("BEA.NM05", "AfterDirectAttack", T.AfterDirectAttack, S.DirectAttackTarget, K.ApplyStatus, round: 1, status: StatusType.Poison),
            R("BEA.NM07", "OnKill", T.OnKill, S.Self, K.Shield, round: 1),
            R("BEA.NM09", "OnKill", T.OnKill, S.Self, K.AllyAtkAdd, entity: 2),
            R("BEA.NM14", "OtherAllyEvolved", T.OtherAllyEvolved, S.EvolvedAlly, K.Shield, round: 1),
            R("BEA.TP01", "OtherAllyEvolved", T.OtherAllyEvolved, S.EvolvedAlly, K.EvolutionOrRevivalBundle, entity: 3),
            R("BEA.TP02", "PlayerTurnStart", T.PlayerTurnStart, S.Self, K.Shield, entity: 2),
            R("BEA.TP03.A", "OnKill", T.OnKill, S.Self, K.AllyAtkAdd, entity: 2),
            R("BEA.TP03.B", "OnKill", T.OnKill, S.Self, K.ExtraAttack, round: 1),
            R("COM.G26", "PlayerTurnStart", T.PlayerTurnStart, S.EarliestOtherLivingAlly, K.Shield, card: 2),
            R("ELE.FS01.B", "AfterDirectAttack", T.AfterDirectAttack, S.DirectAttackTarget, K.ApplyStatus, round: 1, status: StatusType.Burn),
            R("ELE.FS03", "OnKill", T.OnKill, S.Self, K.ExtraAttack, round: 1),
            R("ELE.FS04", "AfterDirectAttackReceived", T.AfterDirectAttackReceived, S.DirectAttacker, K.ApplyStatus, round: 2, status: StatusType.Burn),
            R("ELE.FS05", "PlayerTurnStart", T.PlayerTurnStart, S.Self, K.Shield, entity: 3),
            R("ELE.NM08", "AfterDirectAttack", T.AfterDirectAttack, S.DirectAttackTarget, K.ApplyStatus, round: 1, status: StatusType.Burn),
            R("ELE.NM15", "FusionResultPlaced", T.FusionResultPlaced, S.PlacedFusionResult, K.Shield, round: 1),
            R("ELE.TP01.B", "FusionResultPlaced", T.FusionResultPlaced, S.AllEnemyMonsters, K.ApplyStatus, round: 1, status: StatusType.Burn),
            R("ELE.TP02.A", "AfterDirectAttackReceived", T.AfterDirectAttackReceived, S.DirectAttacker, K.ApplyStatus, round: 2, card: 3, status: StatusType.Burn),
            R("ELE.TP02.B", "PlayerTurnStart", T.PlayerTurnStart, S.Self, K.Shield, card: 3),
            R("ELE.TP03.B", "FusionResultPlaced", T.FusionResultPlaced, S.PlacedFusionResult, K.FusionResultBundle, entity: 2),
            R("HOL.NM07", "PlayerTurnStart", T.PlayerTurnStart, S.MostDamagedOtherHealableAllyTieByOrder, K.Heal, entity: 2),
            R("HOL.NM12", "OtherAllyRevived", T.OtherAllyRevived, S.RevivedAlly, K.Shield, round: 1),
            R("HOL.NM13", "OtherAllyRevived", T.OtherAllyRevived, S.EarliestLivingEnemy, K.Damage, round: 1),
            R("HOL.TP01.A", "OnSelfRevived", T.OnSelfRevived, S.OtherLivingAllyMonsters, K.Heal, card: 1),
            R("HOL.TP01.B", "OtherAllyRevived", T.OtherAllyRevived, S.RevivedAlly, K.EvolutionOrRevivalBundle, card: 3),
            R("HOL.TP02.A", "OnSummon", T.OnSummon, S.OtherLivingAllyMonsters, K.Heal, card: 1),
            R("HOL.TP02.B", "PlayerTurnStart", T.PlayerTurnStart, S.MostDamagedOtherHealableAllyTieByOrder, K.Heal, card: 3),
            R("HOL.TP03.A", "OnSummonOrSelfRevived", T.OnSummonOrSelfRevived, S.Self, K.Shield, card: 2),
            R("HOL.TP03.B", "OtherAllyActualHealed", T.OtherAllyActualHealed, S.Self, K.Shield, round: 1, card: 3),
            R("NEC.NM06", "AfterDirectAttack", T.AfterDirectAttack, S.DirectAttackTarget, K.ApplyStatus, round: 1, status: StatusType.Poison),
            R("NEC.NM07", "AfterDirectAttack", T.AfterDirectAttack, S.DirectAttackTarget, K.ApplyStatus, round: 1, status: StatusType.Poison),
            R("NEC.NM09", "AfterOtherAllyDied", T.OtherAllyDied, S.Self, K.Shield, round: 1),
            R("NEC.NM11", "OtherAllyDied", T.OtherAllyDied, S.Self, K.AllyAtkAdd, round: 1, entity: 3),
            R("NEC.NM15", "OtherAllyDied", T.OtherAllyDied, S.Self, K.AllyAtkAdd, round: 1, entity: 3, token: true),
            R("NEC.TK03", "AfterDirectAttack", T.AfterDirectAttack, S.DirectAttackTarget, K.ApplyStatus, round: 1, status: StatusType.Poison),
            R("NEC.TP01.B", "OtherAllySacrificed", T.OtherAllySacrificed, S.AllEnemyMonsters, K.ApplyStatus, round: 1, status: StatusType.Poison),
            R("NEC.TP02.B", "PlayerTurnStart", T.PlayerTurnStart, S.FirstEmptyAllySlot, K.CreateToken, entity: 2),
            R("NEC.TP03.B", "OtherAllySacrificed", T.OtherAllySacrificed, S.Self, K.AllyAtkAdd, entity: 2),
        };

        private static string Effect(Trait t) => "EFF.MON." + t.Id;

        [Test]
        public void TheTwoSetsOverlapInExactlyTwoTraits()
        {
            Assert.AreEqual(44, Table.Length);
            Assert.AreEqual(24, Table.Count(t => t.Round > 0), "라운드 한도");
            Assert.AreEqual(9, Table.Count(t => t.Card > 0), "원본 카드 한도");
            CollectionAssert.AreEqual(new[] { "ELE.TP02.A", "HOL.TP03.B" }, Table.Where(t => t.Round > 0 && t.Card > 0).Select(t => t.Id));
            Assert.AreEqual(31, Table.Count(t => t.Round > 0 || t.Card > 0), "단순 합 33이 아니다");
            var official = Catalog.Raw.Schema.RowsOf(SchemaTableNames.EffectDef).Where(r => r.Str("id").StartsWith("EFF.MON.", StringComparison.Ordinal)
                && (r.Has("limitCount") || r.Has("entityCombatLimit") || r.Has("originalCardCombatLimit"))).Select(r => r.Str("id"));
            CollectionAssert.AreEquivalent(official, Table.Select(Effect));
        }

        /// <summary>표 ↔ 공식 정의 ↔ 화면이 받는 값.</summary>
        [TestCaseSource(nameof(Table))]
        public void Definition_View_AndTable_Agree(object item)
        {
            var t = (Trait)item;
            var row = Catalog.Raw.Schema.RowsOf(SchemaTableNames.EffectDef).Single(r => r.Str("id") == Effect(t));
            Assert.AreEqual(t.Official, row.Str("triggerEvent"));
            Assert.AreEqual(t.Who.ToString(), row.Str("targetScope"));
            Assert.AreEqual(t.What == K.EvolutionOrRevivalBundle || t.What == K.FusionResultBundle ? "Composite" : t.What.ToString(), row.Str("kind"));
            Assert.AreEqual(t.Status.HasValue ? "STATUS_" + t.Status.Value.ToString().ToUpperInvariant() : null, row.Has("statusId") ? row.Str("statusId") : null);
            Assert.AreEqual(t.TokenOnly, row.Has("sourceFilter") && row.Str("sourceFilter") == "TokenOnly");
            int Number(string column) => row.Has(column) ? row.Int(column) : 0;
            Assert.AreEqual((t.Round, t.Entity, t.Card), (Number("limitCount"), Number("entityCombatLimit"), Number("originalCardCombatLimit")));
            if (t.Round > 0) Assert.AreEqual("Round", row.Str("limitScope"));

            _card = null;
            Enemy();
            var views = Views(Put(t), t);
            Assert.AreEqual((t.Round > 0 ? 1 : 0) + (t.Entity > 0 ? 1 : 0) + (t.Card > 0 ? 1 : 0), views.Length);
            foreach (var v in views)
            {
                Assert.AreEqual(t.When, v.Trigger);
                Assert.AreEqual(t.Who, v.Target);
                Assert.AreEqual(t.What, v.Kind);
                Assert.AreEqual(t.Status, v.Status);
                Assert.AreEqual(t.TokenOnly, v.TokenOnly);
            }
        }

        // ---------- 발동 ----------

        private RuntimeCard _card;
        private RuntimeMonster _owner;

        private TraitLimitView[] Views(RuntimeMonster m, Trait t) => OfficialMonsterTraitRuntime.LimitsOf(_ctx, m).Where(l => l.EffectId == Effect(t)).ToArray();

        private RuntimeMonster Put(Trait t)
        {
            // 늘 살아 있는 적 하나. 적이 모두 죽으면 전투가 끝나 버린다.
            if (!_ctx.Enemies.Any(e => e.DataId == "ENE_KEEPER")) Enemy("KEEPER", SlotPosition.Extra1, hp: 90000, kit: "ENE_KEEPER");
            _ctx.Evolution = new EvolutionCatalog(); // 여러 라운드를 지나도 저절로 진화하지 않게 한다
            if (t.Id == "NEC.TK03") return _owner = Place(PlagueSkeleton);
            string id = Catalog.MonsterIdToRuntimeCardId[t.Id == "COM.G26" ? "RD15_M_G26" : t.Monster];
            _card = _card ?? _ctx.Cards.Get(id).CreateCard(_ctx.Player.Deck.NextInstanceId());
            _card.IsFromRunDeck = true;
            if (t.When == T.OnSelfRevived && _card.Zone != CardZone.DiscardPile)
            {
                Assert.IsTrue(_ctx.Player.Deck.AddToHand(_card)); // 부활하려면 진짜로 낸 카드여야 한다
                return _owner = SummonCard(_card);
            }
            return _owner = PutCard(_ctx.Cards.Get(id), _card);
        }

        private RuntimeMonster PutCard(CardDefinition def, RuntimeCard card)
        {
            var m = MonsterFactory.FromCard(_ctx, def, card);
            Assert.AreEqual(SummonResult.Placed, _ctx.Field.TrySummonAlly(m, _ctx.Field.AutoAllySlot().Value, _ctx));
            _ctx.Queue.Process();
            return m;
        }

        private RuntimeMonster Other(string card = "RD15_C_NEC_NM01")
        {
            var c = _ctx.Cards.Get(card).CreateCard(_ctx.Player.Deck.NextInstanceId());
            c.IsFromRunDeck = true;
            return PutCard(_ctx.Cards.Get(card), c);
        }

        /// <summary>융합 재료는 소환한 라운드를 넘겨야 한다.</summary>
        private static RuntimeMonster Settled(RuntimeMonster m) { m.SpawnRound = 0; return m; }

        private RuntimeMonster Revive(RuntimeMonster unit)
        {
            var card = unit.SourceCard;
            Kill(unit);
            Judge(c => c.Queue.EnqueueMain(new ReviveAction { Card = card, ExpectedMark = card.DeathMark }));
            return _ctx.Allies.Single(a => ReferenceEquals(a.SourceCard, card));
        }

        private void Clear(params RuntimeUnit[] units) { foreach (var u in units) if (!u.IsDead) Kill(u); }

        /// <summary>조건을 진짜 행동으로 한 번 만든다. 특성이 성공할 수 있는 상황을 매번 새로 준비한다.</summary>
        private void Trigger(Trait t)
        {
            foreach (var e in _ctx.Enemies.Where(e => e.DataId != "ENE_KEEPER").ToArray()) Clear(e);
            foreach (var a in _ctx.Allies.Where(a => !ReferenceEquals(a, _owner)).ToArray()) Clear(a);
            _owner.CurrentHP = _owner.MaxHP.FinalValue;
            _owner.SpawnRound = 0;
            switch (t.When)
            {
                case T.OnKill: Attack(_owner, Enemy(hp: 1)); break;
                case T.AfterDirectAttack: Attack(_owner, Enemy()); break;
                case T.AfterDirectAttackReceived:
                    var attacker = Enemy(atk: 1);
                    Judge(c => c.Queue.EnqueueMain(new DamageAction { Source = attacker, Target = _owner, BaseDamage = 1, IsDirectAttack = true }));
                    break;
                case T.PlayerTurnStart:
                    Enemy();
                    Other().CurrentHP = 1;
                    NextTurn();
                    break;
                case T.OtherAllyDied:
                    Kill(t.TokenOnly ? Place(PlagueSkeleton) : Other());
                    break;
                case T.OtherAllySacrificed:
                    Enemy();
                    var victim = Other();
                    Assert.AreEqual(PlayResult.Ok, Play(new CardPlay { Card = InHand("RD15_C_NEC_NM13"), Sacrifices = new[] { victim } }));
                    break;
                case T.OtherAllyEvolved:
                    var subject = Other("RD15_C_BEA_NM01");
                    _ctx.Evolution = new EvolutionCatalog();
                    _ctx.Evolution.AddStage(subject.DataId, 1);
                    _ctx.Evolution.AddPath(subject.DataId, "RD15_C_BEA_NM07", 1);
                    subject.SpawnRound = 0;
                    Judge(c => c.Queue.EnqueueMain(new EvolutionAction { Unit = subject, ExpectedEntityId = subject.EntityId.Value, ExpectedStage = subject.EvolutionStage }));
                    Assert.AreEqual("RD15_C_BEA_NM07", subject.DataId, "전제: 진화했다");
                    break;
                case T.OtherAllyRevived: Enemy(); Revive(Summon("RD15_C_NEC_NM01")); break;
                case T.OnSelfRevived: Other().CurrentHP = 1; _owner = Revive(_owner); break;
                case T.OnSummon:
                case T.OnSummonOrSelfRevived: // 같은 카드를 다시 낸다
                    Kill(_owner);
                    Other().CurrentHP = 1;
                    Put(t);
                    break;
                case T.OtherAllyActualHealed:
                    var hurt = Other();
                    hurt.CurrentHP = 1;
                    Judge(c => c.Heal(hurt, 1));
                    break;
                case T.FusionResultPlaced:
                    Enemy();
                    Assert.AreEqual(PlayResult.Ok, Play(new CardPlay
                    {
                        Card = InHand(Catalog.SkillCardIds.First(id => Catalog.Cards.Get(id).FusionRecipeIds?.Contains("FUS.ELE.02") == true && Catalog.Cards.Get(id).Cost == 1)),
                        Fusion = new FusionRequest { Mode = FusionMode.Field, RecipeId = "FUS.ELE.02", FieldMaterials = new[] { Settled(Summon(Fire)), Settled(Summon(Earth)) } }
                    }));
                    break;
                default: Assert.Fail("발동 방법 없음: " + t.When); break;
            }
        }


        /// <summary>이 시험이 따로 세는 횟수.</summary>
        private sealed class Count
        {
            private readonly Trait _t;
            private int _round, _entity, _card;
            public Count(Trait t) => _t = t;
            public bool Spend()
            {
                if (_t.Round > 0 && _round >= _t.Round || _t.Entity > 0 && _entity >= _t.Entity || _t.Card > 0 && _card >= _t.Card) return false;
                _round++; _entity++; _card++;
                return true;
            }
            public void NextRound() => _round = 0;
            public void NewEntity() { _round = 0; _entity = 0; }
            public override string ToString() => string.Join(" ", new[] { ("Round", _t.Round, _round), ("Entity", _t.Entity, _entity), ("OriginalCard", _t.Card, _card) }
                .Where(x => x.Item2 > 0).Select(x => x.Item1 + ":" + (x.Item2 - x.Item3) + "/" + x.Item2));
        }

        private static string Text(TraitLimitView[] views) => string.Join(" ", views.Select(v => v.Scope + ":" + v.Remaining + "/" + v.Max));

        [TestCaseSource(nameof(Table))]
        public void Remaining_FollowsFire_Exhaust_Round_Resummon_AndNewBattle(object item)
        {
            var t = (Trait)item;
            _card = null;
            bool onPlace = t.When == T.OnSummon || t.When == T.OnSummonOrSelfRevived, turnStart = t.When == T.PlayerTurnStart;
            var count = new Count(t);
            if (onPlace) Other().CurrentHP = 1;
            Put(t);
            if (onPlace) count.Spend();
            Assert.AreEqual(count.ToString(), Text(Views(_owner, t)), "놓은 직후");

            void Same(string when) => Assert.AreEqual(count.ToString(), Text(Views(_owner, t)), when);
            int fired = 0;
            void Once(string when)
            {
                var before = _owner;
                if (turnStart) count.NextRound(); // 턴 시작에 발동하므로 발동 자체가 라운드를 넘긴다
                Trigger(t);
                if (!ReferenceEquals(before, _owner)) count.NewEntity();
                if (count.Spend()) fired++;
                Same(when);
            }

            // 라운드 한도를 넘겨 본다. 전투 한도만 있으면 그 한도를 넘겨 본다.
            int first = (t.Round > 0 ? t.Round : Math.Max(t.Entity, t.Card)) + 1;
            for (int i = 1; i <= first; i++) Once("첫 라운드 " + i + "번째");
            Assert.Greater(fired, onPlace && t.Card == 1 ? -1 : 0, "한 번도 발동하지 않으면 시험이 아니다");

            // 다음 라운드: 라운드 한도만 다시 찬다.
            if (!turnStart) { NextRound(); count.NextRound(); Same("다음 라운드"); }
            for (int round = 0; round < 3; round++)
            {
                Once("이어진 라운드 " + round);
                if (!turnStart) { NextRound(); count.NextRound(); Same("라운드 전환 " + round); }
            }

            // 같은 카드의 새 개체: 개체 한도는 다시 차고 원본 카드 한도는 이어진다.
            if (t.Id != "NEC.TK03" && !onPlace)
            {
                Clear(_owner);
                Put(t);
                count.NewEntity();
                Same("재소환");
            }

            // 새 전투
            NewBattle();
            _card = null;
            if (onPlace) Other().CurrentHP = 1;
            Put(t);
            count = new Count(t);
            if (onPlace) count.Spend();
            Assert.AreEqual(count.ToString(), Text(Views(_owner, t)), "새 전투");
        }

        /// <summary>진화 전후가 함께 세는 네 묶음. 진화 전에 쓴 만큼 진화 뒤 한도에서 빠진다.</summary>
        [TestCase("BEA.TP01", "BEA.EV05")]
        [TestCase("BEA.TP02", "BEA.EV06")]
        [TestCase("BEA.TP03.A", "BEA.EV07.A")]
        [TestCase("BEA.TP03.B", "BEA.EV07.B")]
        public void SharedEvolutionLimits_CarryTheSpentCount(string from, string to)
        {
            var a = Table.Single(t => t.Id == from);
            var b = Table.Single(t => t.Id == to);
            _card = null;
            Put(a);
            Trigger(a);
            Assert.AreEqual(Math.Max(a.Round, a.Entity) - 1, Views(_owner, a).Single().Remaining, "전제: 한 번 썼다");
            string next = Catalog.MonsterIdToRuntimeCardId[b.Monster];
            _ctx.Evolution = new EvolutionCatalog();
            _ctx.Evolution.AddStage(_owner.DataId, 1);
            _ctx.Evolution.AddPath(_owner.DataId, next, 1);
            _owner.SpawnRound = 0;
            Judge(c => c.Queue.EnqueueMain(new EvolutionAction { Unit = _owner, ExpectedEntityId = _owner.EntityId.Value, ExpectedStage = _owner.EvolutionStage }));
            Assert.AreEqual(next, _owner.DataId, "전제: 진화했다");
            Assert.AreEqual(Math.Max(b.Round, b.Entity) - 1, Views(_owner, b).Single().Remaining);
            Assert.IsEmpty(Views(_owner, a), "진화 전 특성은 남지 않는다");
        }

        [Test]
        public void TokenOnlyTrait_IgnoresANonTokenDeath()
        {
            var t = Table.Single(x => x.TokenOnly);
            _card = null;
            Put(t);
            Kill(Other());
            Assert.AreEqual("Round:1/1 Entity:3/3", Text(Views(_owner, t)));
        }
    }
}
