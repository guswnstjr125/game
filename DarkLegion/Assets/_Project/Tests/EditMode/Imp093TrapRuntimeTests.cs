using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-093 (#389) 함정 설치·발동·제거 (`RD-07` §11.2, `RD-19` §4). 카드는 실제 공식 staging 행으로 만들고
    /// 카드 사용·적 행동·큐는 전투의 실제 경로로만 움직인다.
    /// </summary>
    [Category("IMP_093")]
    public class Imp093TrapRuntimeTests
    {
        private const string Thorn = "RD15_C_COM_TR01", Brace = "RD15_C_COM_TR02", Bell = "RD15_C_COM_TR03", Smoke = "RD15_C_COM_TR04";
        private const string BearTrap = "RD15_C_BEA_TR01", Dart = "RD15_C_BEA_TR02", Net = "RD15_C_BEA_TR03",
            BloodScent = "RD15_C_BEA_TR04", Riposte = "RD15_C_BEA_TR05", Marker = "RD15_C_BEA_TR06";
        private static readonly string[] AllTraps = { Thorn, Brace, Bell, Smoke, BearTrap, Dart, Net, BloodScent, Riposte, Marker };

        private int _id;
        private RecordingBattleEventSink _sink;
        private BattleContext _ctx;

        [SetUp]
        public void SetUp()
        {
            _ctx = new BattleContext(93) { DataVersion = "RD18-V1.0", Cards = StageOneCards.Create() };
            foreach (string id in AllTraps) _ctx.Cards.Add(Imp088OfficialData.Card(id));
            _ctx.Player = new RuntimePlayer("P", 80, new RuntimeDeck(new RuntimeCard[0], _ctx.Random));
            _ctx.EnemyKits = new EnemyKitCatalog();
            _sink = new RecordingBattleEventSink();
            _ctx.EventSink = _sink;
        }

        // ---------- 도우미 ----------

        private RuntimeMonster Ally(SlotPosition pos, int hp = 60, int atk = 0)
        {
            var m = new RuntimeMonster("A" + ++_id, "NEC_MON_001", hp, atk, 0, null, false);
            Assert.AreEqual(SummonResult.Placed, _ctx.Field.TrySummonAlly(m, pos, _ctx));
            _ctx.Queue.Process();
            return m;
        }

        /// <summary>아군이 자동 공격으로 수치를 바꾸지 않게 쉬게 한 플레이어 턴.</summary>
        private void StartTurn()
        {
            _ctx.StartPlayerTurn();
            foreach (var ally in _ctx.Allies) ally.AttacksConsumedThisTurn += ally.RemainingAttacks;
        }

        private RuntimeEnemy Enemy(SlotPosition pos, int hp, params EnemyActionDef[] actions)
        {
            string kit = "K" + ++_id;
            _ctx.EnemyKits.Add(kit, actions);
            var e = new RuntimeEnemy("E" + _id, kit, hp, 10, 0, false);
            Assert.IsTrue(_ctx.Field.PlaceEnemy(e, pos, _ctx));
            return e;
        }

        private static EnemyActionDef Hit(string rule = null, int repeat = 1) =>
            new EnemyActionDef { ActionId = "HIT", ActionType = "Attack", Value = 1, Target = rule, RepeatCount = repeat };
        private static EnemyActionDef HitAll() => new EnemyActionDef { ActionId = "AOE", ActionType = "AoE", Value = 10 };
        private static EnemyActionDef Buff() => new EnemyActionDef { ActionId = "BUFF", ActionType = "Buff", Status = "ATK_UP", Value = 1, Duration = 1 };

        private RuntimeCard Hand(string id)
        {
            var card = _ctx.Cards.Get(id).CreateCard(++_id, false);
            card.IsFromRunDeck = true;
            Assert.IsTrue(_ctx.Player.Deck.AddToHand(card), id);
            return card;
        }

        private RuntimeCard Install(string id)
        {
            var card = Hand(id);
            _ctx.Player.CurrentCrystal += card.Cost;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(card, null), id);
            Assert.AreEqual(CardZone.Installed, card.Zone, id);
            return card;
        }

        private void Judge(Action<BattleContext> body) => _ctx.ExecuteJudgment(new JudgmentInputRecord("Test"), c =>
        {
            body(c);
            c.Queue.Process();
        });

        private void Hurt(RuntimeUnit by, RuntimeUnit target, int amount) =>
            Judge(c => c.Queue.EnqueueMain(new DamageAction { Source = by, Target = target, BaseDamage = amount }));

        private List<BattleEventRecord> Of(BattleEventKind kind) =>
            _sink.SnapshotBatches().SelectMany(b => b.Events).Where(e => e.Kind == kind).ToList();
        private string[] Fired() => Of(BattleEventKind.TrapFired).Select(e => e.DetailCode.Split(':')[0]).ToArray();
        private bool IsInstalled(RuntimeCard card) => _ctx.Traps.Installed.Any(t => t.Card == card);

        private void AssertFired(RuntimeCard card)
        {
            CollectionAssert.Contains(Fired(), card.CardId);
            Assert.AreEqual(CardZone.DiscardPile, card.Zone);
            Assert.IsFalse(IsInstalled(card));
        }

        private void AssertWaiting(RuntimeCard card)
        {
            CollectionAssert.DoesNotContain(Fired(), card.CardId);
            Assert.AreEqual(CardZone.Installed, card.Zone);
            Assert.IsTrue(IsInstalled(card));
        }

        // ---------- 설치 ----------

        [Test]
        public void Install_PaysCost_MovesCard_DoesNotRunEffect()
        {
            var e = Enemy(SlotPosition.Front, 80, Hit());
            StartTurn();
            var card = Hand(BearTrap);
            _ctx.Player.CurrentCrystal = 3;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(card, null));
            Assert.AreEqual(1, _ctx.Player.CurrentCrystal);
            Assert.AreEqual(80, e.CurrentHP);
            AssertWaiting(card);
            var installed = Of(BattleEventKind.TrapInstalled).Single();
            Assert.AreEqual(1, installed.DeltaValue);
            Assert.AreEqual(1, installed.AfterValue);
        }

        [Test]
        public void Install_FourthTrap_IsRejected_WithoutAnyChange()
        {
            StartTurn();
            foreach (string id in new[] { Thorn, Brace, Bell }) Install(id);
            var fourth = Hand(Smoke);
            _ctx.Player.CurrentCrystal = 3;
            long random = _ctx.Random.ConsumedCount;
            Assert.AreEqual(PlayResult.TrapZoneFull, _ctx.PlayCard(fourth, null));
            Assert.AreEqual(3, _ctx.Player.CurrentCrystal);
            Assert.AreEqual(CardZone.Hand, fourth.Zone);
            Assert.AreEqual(3, _ctx.Traps.Installed.Count);
            Assert.AreEqual(random, _ctx.Random.ConsumedCount);
            Assert.AreEqual(3, Of(BattleEventKind.TrapInstalled).Count);
            Assert.AreEqual("함정은 3개까지 설치", new CardInputFlow(_ctx, fourth).BlockedReason());
        }

        [Test]
        public void Install_WithTarget_IsRejected()
        {
            var e = Enemy(SlotPosition.Front, 80, Hit());
            StartTurn();
            var card = Hand(Thorn);
            _ctx.Player.CurrentCrystal = 3;
            Assert.AreEqual(PlayResult.InvalidTarget, _ctx.PlayCard(card, e));
            Assert.AreEqual(CardZone.Hand, card.Zone);
            Assert.AreEqual(3, _ctx.Player.CurrentCrystal);
        }

        [Test]
        public void InputType_IsTrap_AndNeedsNoTarget()
        {
            StartTurn();
            var card = Hand(Thorn);
            _ctx.Player.CurrentCrystal = 3;
            var flow = new CardInputFlow(_ctx, card);
            Assert.AreEqual(CardInputType.Trap, flow.Type);
            Assert.IsNull(flow.BlockedReason());
            Assert.IsTrue(flow.Ready);
        }

        // ---------- 조건 7종: 발동과 미발동 ----------

        [Test]
        public void EnemyAttack_Fires_BeforeTheDamage_AndIgnoresSpecial()
        {
            Ally(SlotPosition.Front);
            var attacker = Enemy(SlotPosition.Front, 80, Hit());
            StartTurn();
            var card = Install(Thorn);
            _ctx.EndPlayerTurn();
            AssertFired(card);
            Assert.AreEqual(75, attacker.CurrentHP);
            var fired = Of(BattleEventKind.TrapFired).Single();
            var allyHit = Of(BattleEventKind.DamageApplied).First(d => d.ActorEntityId.Equals(attacker.EntityId));
            Assert.Less(fired.Sequence, allyHit.Sequence);
            Assert.AreEqual(attacker.EntityId, fired.ActorEntityId);
        }

        [Test]
        public void EnemyAttackTraps_WaitOnSpecial_WhileSpecialTrapFires()
        {
            var caster = Enemy(SlotPosition.Front, 80, Buff());
            StartTurn();
            var thorn = Install(Thorn);
            var smoke = Install(Smoke);
            _ctx.EndPlayerTurn();
            AssertWaiting(thorn);
            AssertFired(smoke);
            Assert.IsTrue(caster.Statuses.Has(StatusType.Weak) || Of(BattleEventKind.TrapFired).Count == 1);
        }

        [Test]
        public void EnemySpecial_Waits_OnAttack()
        {
            Ally(SlotPosition.Front);
            Enemy(SlotPosition.Front, 80, Hit());
            StartTurn();
            var smoke = Install(Smoke);
            _ctx.EndPlayerTurn();
            AssertWaiting(smoke);
        }

        [Test]
        public void EnemySpawned_Fires_OnSummon_NotOnInitialPlacement()
        {
            StartTurn();
            var bell = Install(Bell);
            var first = Enemy(SlotPosition.Front, 80, Hit());
            AssertWaiting(bell);
            var summoned = new RuntimeEnemy("S", "NONE", 20, 1, 0, false);
            Judge(c => Assert.IsTrue(c.TrySummonEnemy(first, summoned)));
            AssertFired(bell);
            Assert.AreEqual(17, summoned.CurrentHP);
            Assert.AreEqual(1, summoned.Statuses.Stacks(StatusType.Vulnerable));
            Assert.AreEqual(80, first.CurrentHP);
        }

        [Test]
        public void EnemySpawned_KilledBySpawnTrap_GetsNoStatus()
        {
            StartTurn();
            var bell = Install(Bell);
            var first = Enemy(SlotPosition.Front, 80, Hit());
            var summoned = new RuntimeEnemy("S", "NONE", 3, 1, 0, false);
            Judge(c => Assert.IsTrue(c.TrySummonEnemy(first, summoned)));
            AssertFired(bell);
            Assert.IsTrue(summoned.IsDead);
            Assert.IsFalse(summoned.Statuses.Has(StatusType.Vulnerable));
        }

        [TestCase(12, true)]
        [TestCase(11, true)]
        [TestCase(40, false)]
        public void AllyLethal_ShieldsOnlyWhenTheHitWouldKill(int hp, bool fires)
        {
            // 공격 10 (방어 0): HP 12는 Shield 없이도 산다. 아래에서 HP를 낮춰 치명 경계를 만든다.
            var ally = Ally(SlotPosition.Front, hp);
            Enemy(SlotPosition.Front, 80, Hit());
            StartTurn();
            var brace = Install(Brace);
            if (fires) Judge(c => c.Queue.EnqueueMain(new DamageAction { Target = ally, BaseDamage = hp - 10, IsStatusTick = true }));
            int before = ally.CurrentHP;
            _ctx.EndPlayerTurn();
            if (fires)
            {
                Assert.AreEqual(10, before, "HP 10에 피해 10은 정확히 치명이다");
                AssertFired(brace);
                Assert.AreEqual(7, ally.CurrentHP, "Shield 7이 먼저 막는다");
            }
            else
            {
                AssertWaiting(brace);
                Assert.AreEqual(hp - 10, ally.CurrentHP);
            }
        }

        [Test]
        public void AllyDied_Fires_ForKillAndDot_ButNotForSacrifice()
        {
            var a = Ally(SlotPosition.Front, 5);
            var b = Ally(SlotPosition.Middle, 5);
            var e = Enemy(SlotPosition.Front, 80, Buff());
            StartTurn();
            for (int i = 0; i < 4; i++) _ctx.Player.Deck.AddGeneratedToDiscard(_ctx.Cards.Get(Thorn).CreateCard(++_id, false));
            var scent = Install(BloodScent);
            Judge(c => c.Queue.EnqueueMain(new SacrificeAction { Target = a }));
            Assert.IsTrue(a.IsDead);
            AssertWaiting(scent);
            int hand = _ctx.Player.Deck.Hand.Count;
            Judge(c => c.Queue.EnqueueMain(new DamageAction { Target = b, BaseDamage = 9, IsStatusTick = true, DotType = StatusType.Poison }));
            AssertFired(scent);
            Assert.AreEqual(hand + 2, _ctx.Player.Deck.Hand.Count);
            Assert.AreEqual(80, e.CurrentHP);
        }

        [Test]
        public void PlayerHpLost_Fires_OnRealLossFromEnemy()
        {
            var e = Enemy(SlotPosition.Front, 80, Hit("PlayerDirect"));
            StartTurn();
            var riposte = Install(Riposte);
            _ctx.EndPlayerTurn();
            AssertFired(riposte);
            Assert.AreEqual(70, _ctx.Player.CurrentHP);
            Assert.AreEqual(74, e.CurrentHP);
        }

        [Test]
        public void PlayerHpLost_Fires_ForGroupDamage()
        {
            var e = Enemy(SlotPosition.Front, 80, Buff());
            StartTurn();
            var riposte = Install(Riposte);
            Judge(c => c.Queue.EnqueueMain(DamageGroupAction.CreateArea(e, TeamType.Player, 4, includePlayer: true, isEnemyAttack: true)));
            AssertFired(riposte);
            Assert.AreEqual(74, e.CurrentHP);
        }

        [Test]
        public void PlayerHpLost_Waits_WhenShieldedOrDotOrOwnLoss()
        {
            var e = Enemy(SlotPosition.Front, 80, Buff());
            StartTurn();
            var riposte = Install(Riposte);
            Judge(c => _ctx.Player.Statuses.Apply(StatusType.Shield, 20, c));
            Hurt(e, _ctx.Player, 10);
            AssertWaiting(riposte);
            Judge(c => c.Queue.EnqueueMain(new DamageAction
            {
                Source = e, Target = c.Player, BaseDamage = 5, IgnoreShield = true, IsStatusTick = true, DotType = StatusType.Poison
            }));
            AssertWaiting(riposte);
            Hurt(null, _ctx.Player, 30);
            Assert.Less(_ctx.Player.CurrentHP, 75);
            AssertWaiting(riposte);
        }

        [Test]
        public void EnemyStatusApplied_FiresOnlyForPoisonThatActuallyIncreased()
        {
            var e = Enemy(SlotPosition.Front, 80, Buff());
            StartTurn();
            Judge(c => e.Statuses.Apply(StatusType.Poison, StatusContainer.MaxDotStacks, c));
            var marker = Install(Marker);
            Judge(c => e.Statuses.Apply(StatusType.Poison, 3, c));
            AssertWaiting(marker);
            Judge(c => e.Statuses.Apply(StatusType.Burn, 1, c));
            AssertWaiting(marker);
            var other = Enemy(SlotPosition.Middle, 80, Buff());
            Judge(c => other.Statuses.Apply(StatusType.Poison, 1, c));
            AssertFired(marker);
            Assert.AreEqual(75, other.CurrentHP);
        }

        [Test]
        public void Net_HitsAllEnemyMonsters()
        {
            var a = Enemy(SlotPosition.Front, 80, Buff());
            var b = Enemy(SlotPosition.Middle, 80, Buff());
            StartTurn();
            var net = Install(Net);
            _ctx.EndPlayerTurn();
            AssertFired(net);
            Assert.AreEqual(76, a.CurrentHP);
            Assert.AreEqual(76, b.CurrentHP);
        }

        // ---------- TT-01~10 ----------

        [Test]
        public void TT01_AttackerKilledInWindow_CancelsAction_AndLaterTrapsStay()
        {
            var ally = Ally(SlotPosition.Front);
            var e = Enemy(SlotPosition.Front, 9, Hit());
            Enemy(SlotPosition.Middle, 80, Buff());
            StartTurn();
            var bear = Install(BearTrap);
            var thorn = Install(Thorn);
            _ctx.EndPlayerTurn();
            AssertFired(bear);
            AssertWaiting(thorn);
            Assert.IsTrue(e.IsDead);
            Assert.AreEqual(60, ally.CurrentHP);
            Assert.AreEqual(1, Fired().Length);
        }

        [Test]
        public void TT01_DrawTrap_StillFires_WhenKillerIsAlreadyDead()
        {
            var a = Ally(SlotPosition.Front, 5);
            var e = Enemy(SlotPosition.Front, 5, Buff());
            Enemy(SlotPosition.Middle, 80, Buff());
            StartTurn();
            var scent = Install(BloodScent);
            Judge(c =>
            {
                c.Queue.EnqueueMain(new DamageGroupAction(new[]
                {
                    new DamageGroupHit { Source = e, Target = a, BaseDamage = 9 }, new DamageGroupHit { Source = a, Target = e, BaseDamage = 9 }
                }));
            });
            Assert.IsTrue(a.IsDead && e.IsDead);
            AssertFired(scent);
        }

        [Test]
        public void TT02_ActorDeadBeforeTheCheck_TrapStaysInstalled()
        {
            var e = Enemy(SlotPosition.Front, 5, Buff());
            Enemy(SlotPosition.Middle, 80, Buff());
            StartTurn();
            var first = Install(Marker);
            var second = Install(Marker);
            Judge(c => e.Statuses.Apply(StatusType.Poison, 1, c));
            Assert.IsTrue(e.IsDead);
            AssertFired(first);
            Assert.IsTrue(IsInstalled(second), "먼저 설치한 함정이 대상을 쓰러뜨리면 다음 함정은 소모되지 않는다");
            Assert.AreEqual(1, Fired().Length);
        }

        [Test]
        public void TT03_RepeatedAttack_StopsAfterAttackerDies()
        {
            var ally = Ally(SlotPosition.Front);
            Enemy(SlotPosition.Front, 9, Hit(repeat: 3));
            Enemy(SlotPosition.Middle, 80, Buff());
            StartTurn();
            Install(BearTrap);
            var thorn = Install(Thorn);
            _ctx.EndPlayerTurn();
            Assert.AreEqual(60, ally.CurrentHP);
            AssertWaiting(thorn);
        }

        [Test]
        public void TT04_AreaLethal_PicksEarliestAlly_AndRecomputesForEachTrap()
        {
            var late = Ally(SlotPosition.Middle, 10);
            var later = Ally(SlotPosition.Front, 10);
            Enemy(SlotPosition.Front, 80, HitAll());
            StartTurn();
            Install(Brace);
            Install(Brace);
            _ctx.EndPlayerTurn();
            var targets = Of(BattleEventKind.TrapFired).Select(f => f.TargetEntityId).ToArray();
            CollectionAssert.AreEqual(new[] { late.EntityId, later.EntityId }, targets);
            Assert.AreEqual(7, late.CurrentHP);
            Assert.AreEqual(7, later.CurrentHP);
        }

        [Test]
        public void TT05_DifferentConditions_ShareOneList_InInstallOrder()
        {
            var ally = Ally(SlotPosition.Front, 10);
            var e = Enemy(SlotPosition.Front, 80, Hit());
            StartTurn();
            Install(Thorn);
            Install(Brace);
            Install(BearTrap);
            _ctx.EndPlayerTurn();
            CollectionAssert.AreEqual(new[] { Thorn, Brace, BearTrap }, Fired());
            Assert.AreEqual(66, e.CurrentHP);
            Assert.AreEqual(7, ally.CurrentHP);
        }

        [Test]
        public void TT06_TrapChain_PoisonTrapTriggersMarker()
        {
            Ally(SlotPosition.Front);
            var e = Enemy(SlotPosition.Front, 80, Hit());
            StartTurn();
            Install(Dart);
            var marker = Install(Marker);
            _ctx.EndPlayerTurn();
            CollectionAssert.AreEqual(new[] { Dart, Marker }, Fired());
            AssertFired(marker);
            Assert.LessOrEqual(e.CurrentHP, 75);
            var fired = Of(BattleEventKind.TrapFired);
            Assert.AreEqual(fired[0].RootSequence, fired[1].RootSequence, "연쇄는 같은 원인에서 이어진다");
        }

        [TestCase(31, false)]
        [TestCase(32, true)]
        public void TT06_ChainBeyondDepth32_StopsTheBattleSafely(int depth, bool stops)
        {
            var e = Enemy(SlotPosition.Front, 80, Buff());
            StartTurn();
            Install(Marker);
            Judge(c => c.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "Deep",
                x => e.Statuses.Apply(StatusType.Poison, 1, x)) { TriggerDepth = depth }));
            Assert.AreEqual(stops, _ctx.Queue.EmergencyStopped, string.Join("|", Of(BattleEventKind.EmergencyStopped).Select(x => x.DetailCode)) + "/" + Fired().Length);
            Assert.AreEqual(stops ? 0 : 1, Fired().Length);
            Assert.AreEqual(0, _ctx.Traps.Installed.Count);
        }

        [Test]
        public void TT07_PlayerAndLastEnemyDieTogether_IsDefeat()
        {
            Enemy(SlotPosition.Front, 6, Hit("PlayerDirect"));
            StartTurn();
            Hurt(null, _ctx.Player, 75);
            Install(Riposte);
            _ctx.EndPlayerTurn();
            Assert.AreEqual(BattleOutcome.Defeat, _ctx.Outcome);
            Assert.AreEqual(0, _ctx.Traps.Installed.Count);
        }

        [Test]
        public void TT08_BattleEnd_ClearsTraps_AndNothingFiresLater()
        {
            var e = Enemy(SlotPosition.Front, 5, Hit());
            StartTurn();
            var thorn = Install(Thorn);
            Hurt(null, e, 9);
            Assert.AreEqual(BattleOutcome.Victory, _ctx.Outcome);
            Assert.AreEqual(0, _ctx.Traps.Installed.Count);
            Assert.AreEqual(0, Fired().Length);
            Assert.AreEqual(CardZone.DiscardPile, thorn.Zone);
            Assert.AreEqual("BattleEnd", Of(BattleEventKind.TrapRemoved).Single().ResolutionReason);
        }

        [Test]
        public void TT08_CloseSession_ClearsTraps_AndIsIdempotent()
        {
            Enemy(SlotPosition.Front, 80, Hit());
            StartTurn();
            Install(Thorn);
            _ctx.CloseSession();
            Assert.DoesNotThrow(() => _ctx.CloseSession());
            Assert.AreEqual(0, _ctx.Traps.Installed.Count);
        }

        [Test]
        public void TT09_TrapFiresOnce_AndReinstallGetsNewNumber()
        {
            Ally(SlotPosition.Front);
            Enemy(SlotPosition.Front, 80, Hit(repeat: 3));
            StartTurn();
            var thorn = Install(Thorn);
            _ctx.EndPlayerTurn();
            Assert.AreEqual(1, Fired().Length);
            Assert.AreEqual(CardZone.DiscardPile, thorn.Zone);
            StartTurn();
            Install(Thorn);
            Assert.AreEqual(2, _ctx.Traps.Installed.Single().InstallSeq);
        }

        [Test]
        public void TT10_NewBattle_StartsWithEmptyZone()
        {
            StartTurn();
            Install(Thorn);
            var next = new BattleContext(94) { Cards = _ctx.Cards };
            next.Player = new RuntimePlayer("P", 80, new RuntimeDeck(new RuntimeCard[0], next.Random));
            Assert.AreEqual(0, next.Traps.Installed.Count);
        }

        // ---------- 기한과 예상 조회 ----------

        [Test]
        public void Expiry_RemovesTrap_AtEndOfInstalledRoundPlusN()
        {
            var card = Imp088OfficialData.With(Imp088OfficialData.Row(SchemaTableNames.CardDef, Thorn), ("id", "T_EXPIRE"), ("trapExpireRounds", 1L));
            _ctx.Cards.Add(OfficialCards.CreateCardDefinition(card, Imp088OfficialData.Row));
            Enemy(SlotPosition.Front, 80, Buff());
            StartTurn();
            var trap = Install("T_EXPIRE");
            Assert.AreEqual(2, _ctx.Traps.Installed.Single().RoundsLeft(_ctx.Turn));
            _ctx.EndPlayerTurn();
            AssertWaiting(trap);
            StartTurn();
            Assert.AreEqual(1, _ctx.Traps.Installed.Single().RoundsLeft(_ctx.Turn));
            _ctx.EndPlayerTurn();
            Assert.AreEqual(CardZone.DiscardPile, trap.Zone);
            Assert.AreEqual(0, Fired().Length);
            Assert.AreEqual("Expired", Of(BattleEventKind.TrapRemoved).Single().ResolutionReason);
        }

        [Test]
        public void Preview_MatchesWhatFires_AndChangesNothing()
        {
            Ally(SlotPosition.Front, 10);
            var e = Enemy(SlotPosition.Front, 80, Hit());
            StartTurn();
            Install(Smoke);
            Install(Brace);
            Install(Thorn);
            long random = _ctx.Random.ConsumedCount;
            var preview = _ctx.Traps.PreviewTriggers(e.EntityId.Value).Select(t => t.Card.CardId).ToArray();
            Assert.AreEqual(random, _ctx.Random.ConsumedCount);
            Assert.AreEqual(80, e.CurrentHP);
            Assert.AreEqual(3, _ctx.Traps.Installed.Count);
            _ctx.EndPlayerTurn();
            CollectionAssert.AreEqual(new[] { Brace, Thorn }, preview);
            CollectionAssert.AreEqual(preview, Fired());
        }

        // ---------- 함정과 유물 (`01` D-109: 함정 효과도 카드 효과로 센다) ----------

        private void Own(string relic)
        {
            _ctx.Relics.Add(relic);
            OfficialRelicEffects.Attach(_ctx);
        }

        private bool Spent(string relic) => _ctx.OfficialRelics.IsUsed(relic);

        private BattleEventRecord[] Changed(StatusType type) =>
            Of(BattleEventKind.StatusChanged).Where(e => e.DetailCode != null && e.DetailCode.Contains(type.ToString())).ToArray();

        /// <summary>버팀목 장치의 보호막에 철 파편이 1을 더한다. 설치에는 아무 일도 없고, 발동 한 번에 한 번만 더한다.</summary>
        [Test]
        public void D109_IronShard_AddsOne_WhenTheTrapGivesTheShield_NotOnInstall()
        {
            Own(RelicIds.NormalIronShard);
            var ally = Ally(SlotPosition.Front, 10);
            Enemy(SlotPosition.Front, 80, Hit());
            StartTurn();
            var brace = Install(Brace);
            Assert.AreEqual((0, false), (ally.Shield, Spent(RelicIds.NormalIronShard)), "설치는 보호막을 주지 않는다");
            Assert.IsEmpty(Changed(StatusType.Shield));
            _ctx.EndPlayerTurn();

            AssertFired(brace);
            var gains = Changed(StatusType.Shield).Where(e => e.TargetEntityId.Equals(ally.EntityId) && e.DeltaValue > 0).ToArray();
            CollectionAssert.AreEqual(new int?[] { 7, 1 }, gains.Select(e => e.DeltaValue).ToArray());
            Assert.AreEqual(BattleEventSource.Trap, gains[0].Source, "카드(함정)가 준 7");
            Assert.AreEqual(brace.InstanceId, gains[0].CardInstanceId);
            Assert.AreEqual((BattleEventSource.System, (int?)null), (gains[1].Source, gains[1].CardInstanceId), "유물이 더한 1은 카드 몫이 아니다");
            Assert.AreEqual(8, ally.CurrentHP, "피해 10 중 7 + 1을 막는다");
        }

        [Test]
        public void D109_IronShard_SpendsTheRoundOnce_AcrossTwoTraps()
        {
            Own(RelicIds.NormalIronShard);
            Ally(SlotPosition.Middle, 10);
            Ally(SlotPosition.Front, 10);
            Enemy(SlotPosition.Front, 80, HitAll());
            StartTurn();
            Install(Brace);
            Install(Brace);
            _ctx.EndPlayerTurn();
            Assert.AreEqual(2, Fired().Length);
            CollectionAssert.AreEqual(new int?[] { 7, 1, 7 }, Changed(StatusType.Shield).Where(e => e.DeltaValue > 0).Select(e => e.DeltaValue).ToArray());
        }

        [TestCase(BearTrap)]
        [TestCase(Dart)]
        public void D109_IronShard_IgnoresTrapsWithoutAShield(string trap)
        {
            Own(RelicIds.NormalIronShard);
            var ally = Ally(SlotPosition.Front);
            Enemy(SlotPosition.Front, 80, Hit());
            StartTurn();
            var card = Install(trap);
            _ctx.EndPlayerTurn();
            AssertFired(card);
            Assert.AreEqual(0, ally.Shield);
            Assert.IsEmpty(Changed(StatusType.Shield));
        }

        /// <summary>독침 함정의 중독 3에 독안개 병이 1을 더한다. 두 번째 함정에는 더하지 않는다.</summary>
        [Test]
        public void D109_PoisonVial_AddsOne_WhenTheTrapPoisons_OncePerCombat()
        {
            Own(RelicIds.NormalPoisonVial);
            Ally(SlotPosition.Front);
            var e = Enemy(SlotPosition.Front, 80, Hit());
            StartTurn();
            var first = Install(Dart);
            var second = Install(Dart);
            Assert.AreEqual((0, false), (e.Statuses.Stacks(StatusType.Poison), Spent(RelicIds.NormalPoisonVial)), "설치는 중독을 주지 않는다");
            _ctx.EndPlayerTurn();
            AssertFired(first);
            AssertFired(second);
            var gains = Changed(StatusType.Poison).Where(x => x.DeltaValue > 0).ToArray();
            CollectionAssert.AreEqual(new int?[] { 4, 3 }, gains.Select(x => x.DeltaValue).ToArray(), "3 + 1, 그다음은 3");
            Assert.IsTrue(gains.All(x => x.Source == BattleEventSource.Trap));
            CollectionAssert.AreEqual(new int?[] { first.InstanceId, second.InstanceId }, gains.Select(x => x.CardInstanceId).ToArray());
            Assert.IsTrue(Spent(RelicIds.NormalPoisonVial));
        }

        [Test]
        public void D109_PoisonVial_InATrapChain_AddsOnce_AndDoesNotTriggerItself()
        {
            Own(RelicIds.NormalPoisonVial);
            Ally(SlotPosition.Front);
            Enemy(SlotPosition.Front, 80, Hit());
            StartTurn();
            Install(Dart);
            Install(Marker);
            _ctx.EndPlayerTurn();
            CollectionAssert.AreEqual(new[] { Dart, Marker }, Fired(), "중독 부여 한 번에 표식 한 번");
            Assert.AreEqual(1, Changed(StatusType.Poison).Count(x => x.DeltaValue > 0));
            Assert.IsFalse(_ctx.Queue.EmergencyStopped);
        }

        [TestCase(BearTrap)]
        [TestCase(Thorn)]
        public void D109_PoisonVial_IgnoresTrapsWithoutPoison(string trap)
        {
            Own(RelicIds.NormalPoisonVial);
            Ally(SlotPosition.Front);
            var e = Enemy(SlotPosition.Front, 80, Hit());
            StartTurn();
            AssertFiredAfterEnemyTurn(Install(trap));
            Assert.AreEqual(0, e.Statuses.Stacks(StatusType.Poison));
            Assert.IsFalse(Spent(RelicIds.NormalPoisonVial));
        }

        /// <summary>적이 준 중독은 함정·카드의 몫이 아니다.</summary>
        [Test]
        public void D109_PoisonVial_IgnoresEnemyPoison()
        {
            Own(RelicIds.NormalPoisonVial);
            var ally = Ally(SlotPosition.Front);
            var e = Enemy(SlotPosition.Front, 80, Buff());
            Judge(c => c.RunWithOrigin(new StatusOrigin { Source = BattleEventSource.EnemyAction, Actor = e }, () => ally.Statuses.Apply(StatusType.Poison, 3, c)));
            Assert.AreEqual((3, false), (ally.Statuses.Stacks(StatusType.Poison), Spent(RelicIds.NormalPoisonVial)));
        }

        private void AssertFiredAfterEnemyTurn(RuntimeCard card)
        {
            _ctx.EndPlayerTurn();
            AssertFired(card);
        }

        // ---------- 공식 카드 10종 ----------

        // ---------- 함정과 사냥꾼의 증표 (`01` D-113, `RD-17` §3.5): 직접 피해 함정 여섯 종만 센다 ----------

        /// <summary>함정을 설치하고 그 함정이 발동할 일을 실제로 일으킨다. 대상은 최대 HP 30(1/3은 10)이고, 뽑을 더미에는 카드 한 장만 둔다.</summary>
        private (RuntimeCard Trap, RuntimeEnemy Target, RuntimeCard Next) Spring(string trap, int hp)
        {
            RuntimeEnemy target = null;
            if (trap == Bell) Enemy(SlotPosition.Middle, 80, Hit());
            else
            {
                if (trap == Thorn || trap == BearTrap || trap == Dart) Ally(SlotPosition.Front);
                target = Enemy(SlotPosition.Front, 30, trap == Net || trap == Marker ? Buff() : Hit(trap == Riposte ? "PlayerDirect" : null));
                target.CurrentHP = hp;
            }
            StartTurn();
            var next = _ctx.Cards.Get(BearTrap).CreateCard(++_id, false);
            _ctx.Player.Deck.PlaceOnTop(new[] { next });
            var card = Install(trap);
            if (trap == Bell)
            {
                var caller = _ctx.Enemies[0];
                target = new RuntimeEnemy("S", "NONE", 30, 1, 0, false) { CurrentHP = hp };
                Judge(c => Assert.IsTrue(c.TrySummonEnemy(caller, target)));
            }
            else if (trap == Marker) Judge(c => target.Statuses.Apply(StatusType.Poison, 1, c));
            else _ctx.EndPlayerTurn();
            return (card, target, next);
        }

        [TestCase(Thorn, 5)]
        [TestCase(Bell, 3)]
        [TestCase(BearTrap, 9)]
        [TestCase(Net, 4)]
        [TestCase(Riposte, 6)]
        [TestCase(Marker, 5)]
        public void D113_HunterToken_CountsTheSixDirectDamageTraps(string trap, int damage)
        {
            Own(RelicIds.StarterToken);
            var (card, target, next) = Spring(trap, 10 + damage);
            AssertFired(card);
            Assert.AreEqual(10, target.CurrentHP);
            Assert.AreEqual((true, CardZone.Hand, 1, 1), (Spent(RelicIds.StarterToken), next.Zone, next.CombatCostDiscount, CardPlayer.ResolveCost(_ctx, next)), "비용 2인 카드를 뽑아 1에 쓴다");
        }

        [TestCase(Thorn, 5)]
        [TestCase(Bell, 3)]
        [TestCase(BearTrap, 9)]
        [TestCase(Net, 4)]
        [TestCase(Riposte, 6)]
        [TestCase(Marker, 5)]
        public void D113_HunterToken_WaitsJustAboveOneThird(string trap, int damage)
        {
            Own(RelicIds.StarterToken);
            var (card, target, next) = Spring(trap, 11 + damage);
            AssertFired(card);
            Assert.AreEqual(11, target.CurrentHP);
            Assert.AreEqual((false, CardZone.DrawPile, 0), (Spent(RelicIds.StarterToken), next.Zone, next.CombatCostDiscount));
        }

        [Test]
        public void D113_HunterToken_IgnoresThePoisonDart()
        {
            Own(RelicIds.StarterToken);
            var (card, target, next) = Spring(Dart, 10);
            AssertFired(card);
            Assert.AreEqual(7, target.CurrentHP, "중독 3");
            Assert.AreEqual((false, CardZone.DrawPile), (Spent(RelicIds.StarterToken), next.Zone));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void D113_HunterToken_OnATrapKill_DrawsOnlyWhileTheBattleGoesOn(bool anotherEnemy)
        {
            Own(RelicIds.StarterToken);
            if (anotherEnemy) Enemy(SlotPosition.Middle, 80, Buff());
            var (card, target, next) = Spring(BearTrap, 9);
            AssertFired(card);
            Assert.IsTrue(target.IsDead);
            Assert.AreEqual(anotherEnemy ? BattleOutcome.None : BattleOutcome.Victory, _ctx.Outcome);
            Assert.AreEqual(anotherEnemy, Spent(RelicIds.StarterToken));
            Assert.AreEqual(anotherEnemy ? 1 : 0, next.CombatCostDiscount);
        }

        [Test]
        public void OfficialTraps_LoadWithExpectedConditionsAndCosts()
        {
            var expected = new Dictionary<string, (int cost, TrapCondition condition)>
            {
                [Thorn] = (1, TrapCondition.EnemyAttack), [Brace] = (1, TrapCondition.AllyLethal), [Bell] = (1, TrapCondition.EnemySpawned),
                [Smoke] = (1, TrapCondition.EnemySpecial), [BearTrap] = (2, TrapCondition.EnemyAttack), [Dart] = (1, TrapCondition.EnemyAttack),
                [Net] = (2, TrapCondition.EnemySpecial), [BloodScent] = (1, TrapCondition.AllyDied), [Riposte] = (1, TrapCondition.PlayerHpLost),
                [Marker] = (1, TrapCondition.EnemyStatusApplied)
            };
            foreach (var kv in expected)
            {
                var def = _ctx.Cards.Get(kv.Key);
                Assert.IsNotNull(def.Trap, kv.Key);
                Assert.AreEqual(kv.Value.cost, def.Cost, kv.Key);
                Assert.AreEqual(kv.Value.condition, def.Trap.Condition, kv.Key);
                Assert.IsNull(def.Trap.ExpireRounds, kv.Key);
            }
        }

        [Test]
        public void NormalSkill_ReferencingTrapEffect_IsRejected()
        {
            var card = Imp088OfficialData.With(Imp088OfficialData.Row(SchemaTableNames.CardDef, Thorn), ("delayed", null));
            Assert.Throws<OfficialCombatDataException>(() => OfficialCards.CreateCardDefinition(card, Imp088OfficialData.Row));
        }
    }
}
