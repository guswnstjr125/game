using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-099 EXEC-05 FIX-01. 공식 몬스터 특성 80종을 하나씩 실제로 발동시켜 사건 원천을 확인한다.
    /// 소환 시 특성과 카드의 희생 후속은 그 카드가 원천이다 (`RD-17` N05 "소환 시").
    /// 전장 반응·턴 시작·공격·피격·처치는 그 몬스터가 원천이다: Trigger · 그 몬스터 · 카드 없음 (`RD-10` §10, `RD-21` §17.2).
    /// </summary>
    [Category("IMP_099")]
    public sealed class Imp099Exec05TraitOriginTests : Imp099CoreBattle
    {
        public enum Path { Summon, FollowUp, DirectAttack, Hit, Kill, TurnStart, Death, OtherDied, Sacrificed, Evolved, Fused, SelfRevived, OtherRevived, Healed }

        /// <summary>손으로 옮긴 분류. 공식 `triggerEvent`와 맞는지는 따로 확인한다.</summary>
        private static readonly Dictionary<Path, string> Table = new Dictionary<Path, string>
        {
            [Path.Summon] = "BEA.NM06 COM.G10 COM.G11 COM.G12 ELE.FS01.A ELE.FS02 ELE.FS06 ELE.FS07 ELE.NM06 ELE.NM07 ELE.NM10 ELE.NM11 ELE.NM12 ELE.NM13 ELE.TP01.A ELE.TP03.A "
                + "HOL.NM06 HOL.NM08 HOL.NM09 HOL.TP02.A HOL.TP03.A NEC.NM05 NEC.NM14 NEC.TP01.A NEC.TP02.A",
            [Path.FollowUp] = "NEC.NM12 NEC.NM13 NEC.TP03.A",
            [Path.DirectAttack] = "BEA.EV03 BEA.NM05 ELE.FS01.B ELE.NM05 ELE.NM08 NEC.NM06 NEC.NM07 NEC.TK03",
            [Path.Hit] = "ELE.FS04 ELE.TP02.A",
            [Path.Kill] = "BEA.EV02 BEA.EV04 BEA.EV07.A BEA.EV07.B BEA.NM07 BEA.NM09 BEA.TP03.A BEA.TP03.B ELE.FS03",
            [Path.TurnStart] = "BEA.EV01 BEA.EV06 BEA.NM15 BEA.TP02 COM.G26 ELE.FS05 ELE.TP02.B HOL.NM07 HOL.TP02.B NEC.TP02.B",
            [Path.Death] = "ELE.NM09 NEC.NM08 NEC.NM10",
            [Path.OtherDied] = "NEC.NM09 NEC.NM11 NEC.NM15",
            [Path.Sacrificed] = "NEC.TP01.B NEC.TP03.B",
            [Path.Evolved] = "BEA.EV05 BEA.NM14 BEA.TP01",
            [Path.Fused] = "ELE.NM15 ELE.TP01.B ELE.TP03.B",
            [Path.SelfRevived] = "HOL.NM10 HOL.NM11 HOL.NM14 HOL.NM15 HOL.TP01.A",
            [Path.OtherRevived] = "HOL.NM12 HOL.NM13 HOL.TP01.B",
            [Path.Healed] = "HOL.TP03.B",
        };

        private static readonly Dictionary<Path, string[]> OfficialTriggers = new Dictionary<Path, string[]>
        {
            [Path.Summon] = new[] { "OnSummon", "OnSummonOrSelfRevived" }, [Path.FollowUp] = new[] { "SacrificeSucceeded" },
            [Path.DirectAttack] = new[] { "AfterDirectAttack", "OnAttack" }, [Path.Hit] = new[] { "AfterDirectAttackReceived" },
            [Path.Kill] = new[] { "OnKill" }, [Path.TurnStart] = new[] { "PlayerTurnStart" }, [Path.Death] = new[] { "OnDeath" },
            [Path.OtherDied] = new[] { "OtherAllyDied", "AfterOtherAllyDied" }, [Path.Sacrificed] = new[] { "OtherAllySacrificed" },
            [Path.Evolved] = new[] { "OtherAllyEvolved" }, [Path.Fused] = new[] { "FusionResultPlaced" },
            [Path.SelfRevived] = new[] { "OnSelfRevived" }, [Path.OtherRevived] = new[] { "OtherAllyRevived" }, [Path.Healed] = new[] { "OtherAllyActualHealed" },
        };

        private static DataRow Official(string id) => Catalog.Raw.Schema.RowsOf(SchemaTableNames.EffectDef).Single(r => r.Str("id") == "EFF.MON." + id);

        [Test]
        public void TheTable_CoversAll80OfficialTraits_WithTheirTriggers()
        {
            var ids = Table.Values.SelectMany(v => v.Split(' ')).ToArray();
            Assert.AreEqual(80, ids.Length);
            CollectionAssert.AreEquivalent(Catalog.Raw.Schema.RowsOf(SchemaTableNames.EffectDef).Select(r => r.Str("id"))
                .Where(i => i.StartsWith("EFF.MON.", StringComparison.Ordinal)).Select(i => i.Substring(8)), ids);
            foreach (var p in Table)
                foreach (var id in p.Value.Split(' '))
                    CollectionAssert.Contains(OfficialTriggers[p.Key], Official(id).Str("triggerEvent"), id);
        }

        // ---------- 관측 ----------

        private struct Seen
        {
            public string What, CardId;
            public BattleEventSource? Source;
            public string Actor;
            public override string ToString() => What + " ← " + (Source?.ToString() ?? "없음") + "/" + Actor + "/카드 " + CardId;
        }

        /// <summary>효과가 일어나는 순간의 원천을 읽는다. 관측 이름표가 이 특성의 소유자인 것만 모은다.</summary>
        private sealed class Probe : IBattleMeasurementObserver
        {
            public BattleContext Ctx;
            public string Owner, Effect;
            public Action<BattleStateChange> OnState;
            public readonly List<Seen> All = new List<Seen>();
            private bool Mine => Ctx.CurrentMeasurementSource.Kind == BattleMeasurementSourceKind.AllyMonster && Ctx.CurrentMeasurementSource.SourceId == Owner;
            private string Name(BattleEntityId? id) => id.HasValue ? "개체 " + id.Value.Sequence : "없음";
            private void Now(string what) => All.Add(new Seen { What = what, Source = Ctx.CurrentOrigin?.Source, Actor = Name(Ctx.CurrentOrigin?.Actor?.EntityId), CardId = Ctx.CurrentOrigin?.CardInstanceId?.ToString() ?? "없음" });
            public void OnDamageApplied(in BattleDamageMeasurement m) { if (m.AttributionCardId == Effect) Now("피해"); }
            public void OnHealApplied(in BattleHealMeasurement m) { if (Mine) Now("회복"); }
            public void OnRelicTriggered(string relicId, int turn) { }
            public void OnRelicOpportunity(string relicId, int turn) { }
            public void OnStateChanged(in BattleStateChange change) => OnState?.Invoke(change);
            public void OnEnemyActionCancelled(string enemyId, int expectedDamage, string reason, int turn) { }
            public void OnEventRecorded(BattleEventRecord e, int turn)
            {
                if (!Mine) return;
                if (e.Kind == BattleEventKind.StatusChanged || e.Kind == BattleEventKind.CardsDrawn)
                    All.Add(new Seen { What = e.Kind == BattleEventKind.CardsDrawn ? "드로우" : e.DetailCode, Source = e.Source, Actor = e.Kind == BattleEventKind.CardsDrawn ? "없음" : Name(e.ActorEntityId), CardId = e.CardInstanceId?.ToString() ?? "없음" });
                else if (e.Kind == BattleEventKind.TokensCreated) Now("토큰(사건의 카드 " + (e.CardInstanceId?.ToString() ?? "없음") + ")");
            }
        }

        private Probe _probe;

        private void Watch(RuntimeMonster owner, string id)
        {
            _probe = new Probe { Ctx = _ctx, Owner = owner.DataId, Effect = "EFF.MON." + id };
            _ctx.MeasurementObserver = _probe;
        }

        // ---------- 상위 사건 ----------

        private const int SomeCard = 9001;

        private StatusOrigin Parent(string name)
        {
            switch (name)
            {
                case "적 행동": return new StatusOrigin { Source = BattleEventSource.EnemyAction, Actor = _ctx.Enemies.First() };
                case "스킬 카드": return new StatusOrigin { Source = BattleEventSource.Skill, CardInstanceId = SomeCard };
                case "함정 카드": return new StatusOrigin { Source = BattleEventSource.Trap, CardInstanceId = SomeCard };
                case "소환 카드": return new StatusOrigin { Source = BattleEventSource.Summon, CardInstanceId = SomeCard };
                case "유물": return new StatusOrigin { Source = BattleEventSource.System };
                case "다른 몬스터": return new StatusOrigin { Source = BattleEventSource.Trigger, Actor = _bystander };
                default: return null;
            }
        }

        private static readonly string[] Parents = { "없음", "적 행동", "스킬 카드", "함정 카드", "소환 카드", "유물", "다른 몬스터" };
        private RuntimeMonster _bystander;

        private void Under(string parent, Action<BattleContext> body) => Judge(c => c.RunWithOrigin(Parent(parent), () => body(c)));

        // ---------- 배치 ----------

        private static string MonsterCard(string id)
        {
            var p = id.Split('.');
            return Catalog.MonsterIdToRuntimeCardId[p[0] == "COM" ? "RD15_M_" + p[1] : "RD15_M_" + p[0] + "_" + p[1]];
        }

        private RuntimeMonster Put(string cardId)
        {
            var card = _ctx.Cards.Get(cardId).CreateCard(_ctx.Player.Deck.NextInstanceId());
            card.IsFromRunDeck = true;
            var m = MonsterFactory.FromCard(_ctx, _ctx.Cards.Get(cardId), card);
            Assert.AreEqual(SummonResult.Placed, _ctx.Field.TrySummonAlly(m, _ctx.Field.AutoAllySlot().Value, _ctx));
            _ctx.Queue.Process();
            m.SpawnRound = 0;
            return m;
        }

        private RuntimeMonster Owner(string id) => id == "NEC.TK03" ? Settled(Place(PlagueSkeleton)) : Put(MonsterCard(id));

        private static RuntimeMonster Settled(RuntimeMonster m) { m.SpawnRound = 0; return m; }

        private RuntimeCard Fallen(string cardId)
        {
            var m = Summon(cardId);
            Kill(m);
            Assert.AreEqual(CardZone.DiscardPile, m.SourceCard.Zone);
            return m.SourceCard;
        }

        private PlayResult Fuse(string recipe, string a, string b)
        {
            var first = Summon(a); // 진짜로 낸 카드여야 재료가 된다
            var second = Summon(b);
            first.SpawnRound = second.SpawnRound = 0;
            return Play(new CardPlay
            {
                Card = InHand(Catalog.SkillCardIds.First(i => Catalog.Cards.Get(i).FusionRecipeIds?.Contains(recipe) == true)),
                Fusion = new FusionRequest { Mode = FusionMode.Field, RecipeId = recipe, FieldMaterials = new[] { first, second } }
            });
        }

        // ---------- 80종 ----------

        private static IEnumerable<object[]> All() =>
            Table.SelectMany(p => p.Value.Split(' ').Select(id => new object[] { p.Key, id }))
                .Append(new object[] { Path.SelfRevived, "HOL.TP03.A" });

        [TestCaseSource(nameof(All))]
        public void EveryTrait_RecordsTheOriginItsContractAsksFor(Path path, string id)
        {
            var bad = new List<string>();
            foreach (string parent in Cases(path))
            {
                NewBattle();
                Enemy("KEEPER", SlotPosition.Extra1, hp: 90000);
                _bystander = Put("RD15_C_NEC_NM01");
                var owner = Launch(path, id, parent, out var expected);
                string kind = Official(id).Str("kind");
                var seen = _probe.All;
                if (kind == "AllyAtkAdd" || kind == "ExtraAttack")
                {
                    // 공격력·추가 공격은 원천을 기록하거나 읽는 곳이 없다. 발동했는지만 확인한다.
                    if (owner.Attack.AdditiveModifier + owner.BonusAttacksThisTurn < 1) bad.Add(parent + ": 발동하지 않았다");
                    if (seen.Count > 0) bad.Add(parent + ": 뜻밖의 사건 " + seen[0]);
                    continue;
                }
                if (seen.Count == 0) { bad.Add(parent + ": 발동하지 않았다"); continue; }
                string want = (expected?.Source.ToString() ?? "없음") + "/" + (expected?.Actor?.EntityId is BattleEntityId a ? "개체 " + a.Sequence : "없음") + "/카드 " + (expected?.CardInstanceId?.ToString() ?? "없음");
                foreach (var s in seen)
                {
                    string got = (s.Source?.ToString() ?? "없음") + "/" + s.Actor + "/카드 " + s.CardId;
                    if (got != want) bad.Add($"{parent}: {s.What} 기대 {want}, 실제 {got}");
                    if (s.What.StartsWith("토큰", StringComparison.Ordinal) && !s.What.Contains("카드 " + (expected.CardInstanceId?.ToString() ?? "없음"))) bad.Add(parent + ": " + s.What);
                }
                if (_ctx.CurrentOrigin != null || _ctx.CurrentMeasurementSource.IsKnown) bad.Add(parent + ": 끝난 뒤에도 원천이 남았다");
            }
            Assert.IsEmpty(bad, string.Join("\n", bad));
        }

        /// <summary>그 발동 시점에 실제로 있을 수 있는 상위 사건.</summary>
        private static IEnumerable<string> Cases(Path path)
        {
            switch (path)
            {
                case Path.Summon: return new[] { "소환 카드", "스킬 카드" }; // 스킬 카드: 융합으로 나온 결과
                case Path.Hit: return new[] { "적 행동" };
                case Path.FollowUp: return new[] { "자기 카드" };
                case Path.DirectAttack: case Path.Kill: case Path.TurnStart: return new[] { "없음" }; // 플레이어 입력·턴 시작에서만 시작한다
                case Path.Sacrificed: return new[] { "희생 스킬", "희생 소환" };
                case Path.Death: case Path.OtherDied: return Parents.Concat(new[] { "희생 스킬", "희생 소환" });
                case Path.Fused: return new[] { "융합 카드" };
                default: return Parents;
            }
        }

        private void Lose(RuntimeMonster victim, string how)
        {
            if (how == "희생 스킬") Assert.AreEqual(PlayResult.Ok, Play(new CardPlay { Card = InHand("RD15_C_NEC_GK01"), Target = victim, Sacrifices = new[] { victim } }));
            else if (how == "희생 소환") Assert.AreEqual(PlayResult.Ok, Play(new CardPlay { Card = InHand("RD15_C_NEC_NM13"), Sacrifices = new[] { victim } }));
            else Under(how, c => c.Queue.EnqueueMain(new DamageAction { Target = victim, BaseDamage = 9999, IgnoreDefense = true, IgnoreShield = true }));
            Assert.IsTrue(victim.IsDead, how);
        }

        private RuntimeMonster Launch(Path path, string id, string parent, out StatusOrigin expected)
        {
            RuntimeMonster owner;
            StatusOrigin Own(RuntimeMonster m) => new StatusOrigin { Source = BattleEventSource.Trigger, Actor = m };
            switch (path)
            {
                case Path.Summon:
                {
                    var enemy = Enemy(hp: 500);
                    enemy.Statuses.Apply(StatusType.Burn, 1, _ctx);
                    _bystander.CurrentHP = 1;
                    _bystander.Statuses.Apply(StatusType.Poison, 2, _ctx);
                    var def = _ctx.Cards.Get(MonsterCard(id));
                    var want = OfficialMonsterTraitRuntime.PreselectionOf(def);
                    var m = MonsterFactory.FromCard(_ctx, def, null);
                    OfficialMonsterTraitRuntime.Preselect(m, want == OfficialTraitPreselection.None ? null : want == OfficialTraitPreselection.Enemy ? enemy : (RuntimeUnit)_bystander);
                    Watch(m, id);
                    Under(parent, c => c.Field.TrySummonAlly(m, c.Field.AutoAllySlot().Value, c));
                    expected = Parent(parent);
                    return m;
                }
                case Path.FollowUp:
                {
                    var enemy = Enemy();
                    for (int i = 0; i < 3; i++) { var filler = InHand("RD15_C_NEC_GK01"); _ctx.Player.Deck.DiscardFromHand(filler); }
                    var card = InHand(MonsterCard(id));
                    _probe = new Probe { Ctx = _ctx, Owner = card.CardId, Effect = "EFF.MON." + id };
                    _ctx.MeasurementObserver = _probe;
                    var play = new CardPlay { Card = card, Sacrifices = new[] { _bystander }, Target = id == "NEC.TP03.A" ? enemy : null };
                    Assert.AreEqual(PlayResult.Ok, Play(play));
                    expected = new StatusOrigin { Source = BattleEventSource.Summon, CardInstanceId = card.InstanceId };
                    return play.Summoned;
                }
                case Path.DirectAttack:
                case Path.Kill:
                    owner = Owner(id);
                    Watch(owner, id);
                    Attack(owner, Enemy(hp: path == Path.Kill ? 1 : 500));
                    break;
                case Path.Hit:
                {
                    owner = Owner(id);
                    var enemy = Enemy(atk: 1);
                    Watch(owner, id);
                    Judge(c => c.RunWithOrigin(new StatusOrigin { Source = BattleEventSource.EnemyAction, Actor = enemy },
                        () => c.Queue.EnqueueMain(new DamageAction { Source = enemy, Target = owner, BaseDamage = 1, IsDirectAttack = true })));
                    break;
                }
                case Path.TurnStart:
                    if (id == "BEA.NM15") // 보호할 대상: 진화가 진행 중인 늑대
                    {
                        _ctx.Evolution = new EvolutionCatalog();
                        var wolf = Put("RD15_C_BEA_NM01");
                        _ctx.Evolution.AddStage(wolf.DataId, 9);
                        _ctx.Evolution.AddPath(wolf.DataId, "RD15_C_BEA_NM07", 1);
                    }
                    owner = Owner(id);
                    foreach (var token in _ctx.Allies.Where(a => a.IsToken && a != owner).ToArray()) Kill(token); // 만들 자리를 비운다
                    _bystander.CurrentHP = 1;
                    Watch(owner, id);
                    NextTurn();
                    break;
                case Path.Death:
                    owner = Owner(id);
                    Watch(owner, id);
                    var ownerId = owner.EntityId;
                    Lose(owner, parent);
                    Assert.AreEqual(ownerId, owner.EntityId, "전제: 죽은 뒤에도 그 개체로 알아본다");
                    break;
                case Path.OtherDied:
                    owner = Owner(id);
                    var victim = id == "NEC.NM15" ? Place(PlagueSkeleton) : Put("RD15_C_NEC_NM01");
                    Watch(owner, id);
                    Lose(victim, parent);
                    break;
                case Path.Sacrificed:
                    owner = Owner(id);
                    Enemy();
                    Watch(owner, id);
                    Lose(_bystander, parent);
                    break;
                case Path.Evolved:
                {
                    owner = Owner(id);
                    var subject = Put("RD15_C_BEA_NM01");
                    _ctx.Evolution = new EvolutionCatalog();
                    _ctx.Evolution.AddStage(subject.DataId, 1);
                    _ctx.Evolution.AddPath(subject.DataId, "RD15_C_BEA_NM07", 1);
                    Watch(owner, id);
                    Under(parent, c => c.Queue.EnqueueMain(new EvolutionAction { Unit = subject, ExpectedEntityId = subject.EntityId.Value, ExpectedStage = subject.EvolutionStage }));
                    break;
                }
                case Path.Fused:
                    owner = Owner(id);
                    Enemy();
                    Watch(owner, id);
                    Assert.AreEqual(PlayResult.Ok, Fuse("FUS.ELE.03", "RD15_C_ELE_NM01", "RD15_C_ELE_NM08"));
                    break;
                case Path.SelfRevived:
                {
                    var card = Fallen(MonsterCard(id));
                    Enemy();
                    _bystander.CurrentHP = 1;
                    _probe = new Probe { Ctx = _ctx, Owner = card.CardId, Effect = "EFF.MON." + id };
                    _ctx.MeasurementObserver = _probe;
                    Under(parent, c => c.Queue.EnqueueMain(new ReviveAction { Card = card, ExpectedMark = card.DeathMark }));
                    owner = _ctx.Allies.Single(a => ReferenceEquals(a.SourceCard, card));
                    break;
                }
                case Path.OtherRevived:
                {
                    owner = Owner(id);
                    var card = Fallen("RD15_C_NEC_NM01");
                    Enemy();
                    Watch(owner, id);
                    Under(parent, c => c.Queue.EnqueueMain(new ReviveAction { Card = card, ExpectedMark = card.DeathMark }));
                    break;
                }
                case Path.Healed:
                    owner = Owner(id);
                    _bystander.CurrentHP = 1;
                    Watch(owner, id);
                    Under(parent, c => c.Heal(_bystander, 1));
                    break;
                default: throw new InvalidOperationException(path.ToString());
            }
            expected = Own(owner);
            return owner;
        }

        // ---------- 실제 카드: 철 파편·독안개 병 ----------

        private const string Cover = "RD15_C_COM_SS02"; // 엄폐: 아군 1기 보호막

        private bool ShardUsed => _ctx.OfficialRelics.N05Used;

        private void Reaction(string name, out RuntimeMonster shielded, out int amount)
        {
            RuntimeMonster Plain() => Put("RD15_C_NEC_NM01");
            switch (name)
            {
                case "희생 → 장례 운반자":
                    shielded = Put("RD15_C_NEC_NM09"); amount = 2;
                    Lose(Plain(), "희생 스킬");
                    break;
                case "부활의 기도 → 성소 수호자":
                case "부활의 기도 → 순례의 수문장":
                case "부활의 기도 → 대천사":
                    string id = name.EndsWith("수호자") ? "RD15_C_HOL_NM10" : name.EndsWith("수문장") ? "RD15_C_HOL_NM14" : "RD15_C_HOL_TP03";
                    amount = name.EndsWith("수호자") ? 5 : name.EndsWith("수문장") ? 4 : 3;
                    var self = Fallen(id);
                    NextRound(); // 소환 때 쓴 한도를 비운다
                    Assert.AreEqual(PlayResult.Ok, Play(new CardPlay { Card = InHand("RD15_C_HOL_RK01"), ReviveTargets = new[] { self } }));
                    shielded = _ctx.Allies.Single(a => ReferenceEquals(a.SourceCard, self));
                    break;
                case "부활의 기도 → 성소 종지기":
                case "부활의 기도 → 발키리":
                    Put(name.EndsWith("종지기") ? "RD15_C_HOL_NM12" : "RD15_C_HOL_TP01");
                    amount = name.EndsWith("종지기") ? 3 : Bundle("HOL.TP01.B");
                    var other = Fallen("RD15_C_NEC_NM01");
                    Assert.AreEqual(PlayResult.Ok, Play(new CardPlay { Card = InHand("RD15_C_HOL_RK01"), ReviveTargets = new[] { other } }));
                    shielded = _ctx.Allies.Single(a => ReferenceEquals(a.SourceCard, other));
                    break;
                case "봉합의 성언 → 대천사":
                    shielded = Put("RD15_C_HOL_TP03");
                    shielded.Statuses.Remove(StatusType.Shield);
                    amount = 3;
                    var hurt = Plain();
                    hurt.CurrentHP = 1;
                    Assert.AreEqual(PlayResult.Ok, Play(new CardPlay { Card = InHand("RD15_C_HOL_HK02"), Target = hurt }));
                    break;
                case "융합 → 열류 조율자":
                case "융합 → ELE.TP03":
                    Put(name.EndsWith("조율자") ? "RD15_C_ELE_NM15" : "RD15_C_ELE_TP03");
                    amount = name.EndsWith("조율자") ? 3 : Bundle("ELE.TP03.B");
                    Assert.AreEqual(PlayResult.Ok, Fuse("FUS.ELE.03", "RD15_C_ELE_NM01", "RD15_C_ELE_NM08"));
                    shielded = _ctx.Allies.Single(a => a.IsFusionResult);
                    break;
                default: throw new InvalidOperationException(name);
            }
        }

        private static int Bundle(string id)
        {
            var branch = (IReadOnlyDictionary<string, object>)OfficialRows.List(Official(id), "branches")[0];
            return ((IReadOnlyList<object>)branch["steps"]).Select(s => (IReadOnlyDictionary<string, object>)s)
                .Where(s => (string)s["op"] == "Shield").Select(s => Convert.ToInt32(s["amount"])).Single();
        }

        /// <summary>`RD-17` N05·`RD-21` §17.2: 사망·융합 배치·부활·회복 반응 보호막에는 더하지 않고 한도도 쓰지 않는다.</summary>
        [TestCase("희생 → 장례 운반자")]
        [TestCase("부활의 기도 → 성소 수호자")]
        [TestCase("부활의 기도 → 순례의 수문장")]
        [TestCase("부활의 기도 → 대천사")]
        [TestCase("부활의 기도 → 성소 종지기")]
        [TestCase("부활의 기도 → 발키리")]
        [TestCase("봉합의 성언 → 대천사")]
        [TestCase("융합 → 열류 조율자")]
        [TestCase("융합 → ELE.TP03")]
        public void N05_IgnoresAReactionShield_ThenStillServesARealCard(string name)
        {
            NewBattle(RelicIds.NormalIronShard);
            Enemy("KEEPER", SlotPosition.Extra1, hp: 90000);
            Reaction(name, out var ally, out int amount);
            Assert.AreEqual((amount, false), (ally.Shield, ShardUsed), "반응 보호막 그대로, 한도 미소비");
            int cover = Catalog.Cards.Get(Cover).Official == null ? 0 : Official2(Cover);
            Assert.AreEqual(PlayResult.Ok, Play(new CardPlay { Card = InHand(Cover), Target = ally }));
            Assert.AreEqual((amount + cover + 1, true), (ally.Shield, ShardUsed), "같은 라운드의 카드 보호막에는 +1");
        }

        private static int Official2(string card)
        {
            string effect = Catalog.Raw.Schema.RowsOf(SchemaTableNames.CardDef).Single(r => r.Str("id") == card).Str("effectId");
            return Catalog.Raw.Schema.RowsOf(SchemaTableNames.EffectDef).Single(r => r.Str("id") == effect).Int("amount");
        }

        /// <summary>다른 아군 희생에 반응한 중독은 아군의 부여다: 독안개 병이 한 번 더하고 상한에서는 쓰지 않는다.</summary>
        [TestCase("희생 스킬", 0, 2, true)]
        [TestCase("희생 소환", 0, 2, true)]
        [TestCase("희생 스킬", 18, 20, true)]
        [TestCase("희생 스킬", 19, 20, false)]
        public void N06_StillAddsToTheSacrificeReactionPoison(string how, int before, int after, bool used)
        {
            NewBattle(RelicIds.NormalPoisonVial);
            var lord = Put("RD15_C_NEC_TP01");
            var victim = Put("RD15_C_NEC_NM01");
            var enemy = Enemy();
            if (before > 0) enemy.Statuses.Apply(StatusType.Poison, before, _ctx);
            Lose(victim, how);
            Assert.AreEqual((after, used), (Poison(enemy), VialUsed));
            Assert.IsFalse(lord.IsDead);
        }

        // ---------- 연쇄와 복원 ----------

        private BattleEventRecord[] Events(BattleEventKind kind) => _sink.Batches.SelectMany(b => b.Events).Where(e => e.Kind == kind).ToArray();

        /// <summary>카드 → 부활 → 부활 반응 → 카드의 나머지 효과. 반응이 끝나면 카드 원천으로 돌아온다.</summary>
        [Test]
        public void AfterAReaction_TheCardGetsItsOriginBack()
        {
            NewBattle(RelicIds.NormalIronShard);
            Enemy();
            var fallen = Fallen("RD15_C_HOL_NM10");
            _sink.Batches.Clear();
            var bell = InHand("RD15_C_HOL_RK03"); // 부활 + 그 결과에 보호막 6
            Assert.AreEqual(PlayResult.Ok, Play(new CardPlay { Card = bell, ReviveTargets = new[] { fallen } }));
            var guard = _ctx.Allies.Single(a => ReferenceEquals(a.SourceCard, fallen));
            var shields = Events(BattleEventKind.StatusChanged).Where(e => Equals(e.TargetEntityId, guard.EntityId)).ToArray();
            CollectionAssert.AreEqual(new[] { (5, BattleEventSource.Trigger, (int?)null), (6, BattleEventSource.Skill, bell.InstanceId), (1, BattleEventSource.System, null) },
                shields.Select(e => (e.DeltaValue.Value, e.Source, e.CardInstanceId)).ToArray());
            Assert.AreEqual((12, true), (guard.Shield, ShardUsed), "철 파편은 카드가 준 6에만 더한다");
        }

        /// <summary>한도를 다 쓴 반응 뒤에도 카드의 드로우는 카드 원천이다.</summary>
        [Test]
        public void ASpentReaction_DoesNotLeakItsOrigin()
        {
            Enemy();
            Put("RD15_C_HOL_TP03");
            var hurt = Put("RD15_C_NEC_NM01");
            for (int i = 0; i < 2; i++)
            {
                hurt.CurrentHP = 1;
                _ctx.Player.Deck.DiscardFromHand(InHand("RD15_C_NEC_GK01"));
                _sink.Batches.Clear();
                var card = InHand("RD15_C_HOL_HK04"); // 회복 5 뒤 드로우 1
                Assert.AreEqual(PlayResult.Ok, Play(new CardPlay { Card = card, Target = hurt }));
                Assert.AreEqual(i == 0 ? 1 : 0, Events(BattleEventKind.StatusChanged).Length, "반응은 라운드 1회");
                var drawn = Events(BattleEventKind.CardsDrawn).Single();
                Assert.AreEqual((BattleEventSource.Skill, (int?)card.InstanceId), (drawn.Source, drawn.CardInstanceId));
                Assert.IsNull(_ctx.CurrentOrigin);
            }
        }

        /// <summary>특성이 도는 도중 예외가 나도 원천과 관측 이름표가 남지 않는다.</summary>
        [Test]
        public void AnExceptionInsideAReaction_RestoresTheOrigin()
        {
            Enemy();
            var bearer = Put("RD15_C_NEC_NM09");
            var victim = Put("RD15_C_NEC_NM01");
            Watch(bearer, "NEC.NM09");
            bool thrown = false;
            _probe.OnState = c =>
            {
                if (thrown || c.Status != StatusType.Shield) return;
                thrown = true;
                throw new InvalidOperationException("시험");
            };
            try { Lose(victim, "적 행동"); } catch (InvalidOperationException e) when (e.Message == "시험") { }
            Assert.IsTrue(thrown, "전제: 반응 도중이었다");
            Assert.IsNull(_ctx.CurrentOrigin);
            Assert.IsFalse(_ctx.CurrentMeasurementSource.IsKnown);
        }
    }
}
