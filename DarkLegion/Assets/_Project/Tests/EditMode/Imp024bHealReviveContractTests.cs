using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-024B HOL 회복 및 부활 계약 (`RD-08` §8·§9·§10·§11·§13, T7-32·T8-22·27~29·31~38·42).
    /// 회복은 최대 HP 상한과 요청·실제·초과량을 남기고(RD08-H05), 사망 확정 대상은 되살리지 않는다(H06·H07).
    /// 부활은 버린 더미의 사망 표식 카드를 골라(V02·V03) 같은 카드의 새 개체를 최대 HP로 놓는다(Z01·Z03·Z04).
    /// </summary>
    [Category("IMP-024B")]
    public class Imp024bHealReviveContractTests
    {
        private const string ExhaustMonster = "NEC_TEST_EXHAUST_MON";

        private BattleContext _ctx;
        private RecordingSink _sink;

        [SetUp]
        public void SetUp()
        {
            _ctx = new BattleContext(31);
            _ctx.Cards = StageOneCards.Create();
            var full = StageOneBattleSim.Loaded().Cards;
            _ctx.Cards.Add(full.Get("HOL_SKL_001"));
            _ctx.Cards.Add(full.Get("HOL_SKL_004"));
            _ctx.Cards.Add(new CardDefinition { Id = ExhaustMonster, Class = "NEC", Type = CardType.Monster, Cost = 1, Hp = 5, Atk = 1, Exhaust = true });
            _ctx.Player = new RuntimePlayer("P", 80, new RuntimeDeck(new RuntimeCard[0], _ctx.Random));
            _ctx.BeginTurn();
            _ctx.Player.ResetCrystalForTurn();
            _sink = new RecordingSink();
            _ctx.Events.Sink = _sink;
        }

        // ---------- 도우미 ----------

        private RuntimeCard InHand(string cardId)
        {
            var card = _ctx.Cards.Get(cardId).CreateCard(_ctx.Player.Deck.NextInstanceId(), false);
            Assert.IsTrue(_ctx.Player.Deck.AddToHand(card));
            return card;
        }

        private RuntimeMonster Ally(string cardId, SlotPosition pos)
        {
            var card = InHand(cardId);
            _ctx.Player.CurrentCrystal += card.Cost;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(card, null, pos), cardId);
            return (RuntimeMonster)_ctx.Field.At(TeamType.Player, pos);
        }

        private void Kill(RuntimeUnit unit) =>
            _ctx.ExecuteJudgment(new JudgmentInputRecord("Kill", unit.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction { Source = _ctx.Player, Target = unit, BaseDamage = 999, IgnoreDefense = true, IgnoreShield = true }),
                JudgmentInputKind.System);

        private RuntimeMonster RevivedFrom(RuntimeCard card) =>
            _ctx.Allies.SingleOrDefault(a => !a.IsDead && ReferenceEquals(a.SourceCard, card));

        private PlayResult PlayPrayer(params RuntimeCard[] targets)
        {
            var prayer = InHand("HOL_SKL_004");
            return _ctx.PlayCard(new CardPlay { Card = prayer, ReviveTargets = targets });
        }

        private JudgmentEventBatch Last => _sink.Batches[_sink.Batches.Count - 1];

        private static IEnumerable<BattleEventRecord> Of(JudgmentEventBatch batch, BattleEventKind kind) =>
            batch.Events.Where(e => e.Kind == kind);

        // ---------- 회복 (RD08-H05~H09) ----------

        [Test]
        public void T8_22_HolHeal_RecordsRequestedActualAndOverflow_CappedAtMaxHp()
        {
            var ally = Ally("NEC_MON_001", SlotPosition.Front); // 최대 HP 10
            ally.CurrentHP = 3;
            _ctx.Player.CurrentCrystal = 3;

            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(InHand("HOL_SKL_001"), ally)); // 신성한 빛 회복 5
            Assert.AreEqual(8, ally.CurrentHP);
            var healCard = _ctx.Player.Deck.DiscardPile.Last(c => c.CardId == "HOL_SKL_001");
            var first = Of(Last, BattleEventKind.Healed).Single();
            Assert.AreEqual("Requested=5;Actual=5;Overflow=0;Source=Card:HOL_SKL_001#" + healCard.InstanceId, first.DetailCode, "원천 = 효과 소유 카드 (§13.2)");
            Assert.AreEqual(5, first.DeltaValue);
            Assert.AreEqual(8, first.AfterValue);
            Assert.AreEqual(ally.EntityId, first.TargetEntityId);

            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(InHand("HOL_SKL_001"), ally));
            Assert.AreEqual(10, ally.CurrentHP, "최대 HP 상한 (H05)");
            var second = Of(Last, BattleEventKind.Healed).Single();
            StringAssert.StartsWith("Requested=5;Actual=2;Overflow=3;Source=Card:HOL_SKL_001#", second.DetailCode, "넘친 양은 사라지고 기록만 남는다");
            Assert.AreEqual(1, _ctx.Player.CurrentCrystal);
        }

        [Test]
        public void T8_27_CannotHeal_ActualZeroButHealEventRecorded()
        {
            var ally = Ally("NEC_MON_001", SlotPosition.Front);
            ally.CurrentHP = 4;
            ally.Flags.CannotHeal = true;

            _ctx.ExecuteJudgment(new JudgmentInputRecord("HealBlocked", ally.EntityId), c => c.Heal(ally, 4), JudgmentInputKind.System);

            Assert.AreEqual(4, ally.CurrentHP);
            Assert.AreEqual("Requested=4;Actual=0;Overflow=0;CannotHeal", Of(Last, BattleEventKind.Healed).Single().DetailCode, "H08");
        }

        [Test]
        public void T8_28_DeadOrUnplacedTarget_NoHealAndNoHealEvent()
        {
            var ally = Ally("NEC_MON_001", SlotPosition.Front);
            Kill(ally);
            Assert.IsTrue(ally.IsDead);
            int hp = ally.CurrentHP;

            _ctx.ExecuteJudgment(new JudgmentInputRecord("HealDead", ally.EntityId), c => c.Heal(ally, 5), JudgmentInputKind.System);

            Assert.IsTrue(ally.IsDead, "사망 확정 개체를 회복으로 되살리지 않는다 (H06)");
            Assert.AreEqual(hp, ally.CurrentHP);
            Assert.IsEmpty(Of(Last, BattleEventKind.Healed), "대상 무효면 회복 사건이 없다 (H09)");
            Assert.IsTrue(Last.Events.Any(e => e.Kind == BattleEventKind.Diagnostic && e.DetailCode == "InvalidTarget:Heal"));
            Assert.IsNull(RevivedFrom(ally.SourceCard), "회복은 부활이 아니다 (H10)");
        }

        [Test]
        public void T8_29_PlayerHpZeroInSameJu_HealDoesNotCancelDefeat()
        {
            var player = _ctx.Player;
            _ctx.ExecuteJudgment(new JudgmentInputRecord("LethalThenHeal", player.EntityId), c =>
            {
                c.Queue.EnqueueMain(new DamageAction { Target = player, BaseDamage = 999, IgnoreShield = true });
                c.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "HealAfterLethal", x => x.Heal(player, 30)));
            }, JudgmentInputKind.System);

            Assert.LessOrEqual(player.CurrentHP, 0, "HP 0 확정 뒤 회복 없음 (H07)");
            Assert.IsTrue(player.IsDead);
            Assert.IsEmpty(Of(Last, BattleEventKind.Healed));
            Assert.AreEqual(0, _ctx.MetaPlayerHeal);
        }

        [Test]
        public void Heal_MonsterAndEnemyEffects_RecordOwnerAsSource()
        {
            // 몬스터 효과: NEC_MON_002가 죽을 때 다른 아군 1명 HP 3 회복 → 원천 = 그 몬스터 개체
            var healer = Ally("NEC_MON_002", SlotPosition.Front);
            var hurt = Ally("NEC_MON_001", SlotPosition.Middle);
            hurt.CurrentHP = 2;
            var healerSeq = healer.EntityId.Value.Sequence;
            Kill(healer);
            Assert.AreEqual(5, hurt.CurrentHP);
            StringAssert.EndsWith(";Source=Monster:NEC_MON_002@" + healerSeq, Of(Last, BattleEventKind.Healed).Single().DetailCode);

            // 적 행동: 자기 회복 → 원천 = 그 적 개체
            var enemy = new RuntimeEnemy("E1", "ENE_TEST", 30, 5, 0, false);
            _ctx.Field.PlaceEnemy(enemy, SlotPosition.Front, _ctx);
            enemy.CurrentHP = 10;
            _ctx.ExecuteJudgment(new JudgmentInputRecord("EnemySelfHeal", enemy.EntityId),
                c => EnemyAi.Execute(c, enemy, new EnemyActionDef { ActionType = "SelfHeal", Value = 3 }), JudgmentInputKind.System);
            Assert.AreEqual(13, enemy.CurrentHP);
            Assert.AreEqual("Requested=3;Actual=3;Overflow=0;Source=Enemy:ENE_TEST@" + enemy.EntityId.Value.Sequence,
                Of(Last, BattleEventKind.Healed).Single().DetailCode);
        }

        [Test]
        public void Heal_NonPositiveAmount_IsNoOpWithoutEvent()
        {
            var ally = Ally("NEC_MON_001", SlotPosition.Front);
            ally.CurrentHP = 4;
            _ctx.ExecuteJudgment(new JudgmentInputRecord("HealZero", ally.EntityId), c => c.Heal(ally, 0), JudgmentInputKind.System);
            Assert.AreEqual(4, ally.CurrentHP);
            Assert.IsEmpty(Of(Last, BattleEventKind.Healed));
        }

        // ---------- 사망 표식 (RD08-V02~V04, J07) ----------

        [Test]
        public void DeathMark_AddedOnDeathDeparture_RecordsKindLastEntityAndEvent()
        {
            var ally = Ally("NEC_MON_001", SlotPosition.Front);
            var card = ally.SourceCard;
            var entity = ally.EntityId;
            Kill(ally);

            Assert.AreEqual(CardZone.DiscardPile, card.Zone);
            Assert.IsNotNull(card.DeathMark);
            Assert.AreEqual(DeathKind.Damage, card.DeathMark.Kind);
            Assert.AreEqual(entity, card.DeathMark.LastEntityId);
            var added = Of(Last, BattleEventKind.DeathMarkAdded).Single();
            Assert.AreEqual(card.InstanceId, added.CardInstanceId);
            CollectionAssert.AreEqual(new[] { card }, _ctx.ReviveCandidates());
        }

        [Test]
        public void T8_32_NonCandidates_HandDiscardRecycledExhaustTokenFusionAreExcluded()
        {
            // 손패에서 버린 카드: 사망 이탈이 아니므로 표식 없음 (V03)
            var discarded = InHand("NEC_MON_001");
            _ctx.Player.Deck.DiscardFromHand(discarded);
            Assert.AreEqual(CardZone.DiscardPile, discarded.Zone);
            Assert.IsNull(discarded.DeathMark);
            Assert.IsFalse(_ctx.CanReviveCard(discarded));

            // 소멸 카드: 버린 더미에 가지 않는다 (V06)
            var exhaust = Ally(ExhaustMonster, SlotPosition.Front);
            Kill(exhaust);
            Assert.AreEqual(CardZone.ExhaustPile, exhaust.SourceCard.Zone);
            Assert.IsFalse(_ctx.CanReviveCard(exhaust.SourceCard));

            // 토큰: 카드가 없다 (V07)
            var token = MonsterFactory.Token(4, 2, 0);
            Assert.AreEqual(SummonResult.Placed, _ctx.Field.TrySummonAlly(token, SlotPosition.Middle, _ctx));
            _ctx.Queue.Process();
            Kill(token);
            Assert.IsTrue(token.IsDead);
            Assert.IsFalse(_ctx.CanReviveAlly(token));

            // 융합 결과 (V08, §10.2 #3)
            var fusedCard = InHand("NEC_MON_001");
            fusedCard.FromFusion = true;
            _ctx.Player.CurrentCrystal += fusedCard.Cost;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(fusedCard, null, SlotPosition.Back));
            var fused = (RuntimeMonster)_ctx.Field.At(TeamType.Player, SlotPosition.Back);
            Kill(fused);
            Assert.AreEqual(CardZone.DiscardPile, fusedCard.Zone);
            Assert.IsNull(fusedCard.DeathMark);
            Assert.IsFalse(_ctx.CanReviveCard(fusedCard));

            CollectionAssert.IsEmpty(_ctx.ReviveCandidates());
            Assert.AreEqual(PlayResult.InvalidTarget, PlayPrayer(discarded));
        }

        [Test]
        public void T8_32_RecycledDeathCard_LosesMarkWithRemovedEvent()
        {
            var ally = Ally("NEC_MON_001", SlotPosition.Front);
            var card = ally.SourceCard;
            Kill(ally);
            Assert.IsNotNull(card.DeathMark);
            Assert.IsEmpty(_ctx.Player.Deck.DrawPile);

            _ctx.ExecuteJudgment(new JudgmentInputRecord("Recycle"), c => c.Player.Deck.Draw(1), JudgmentInputKind.System);

            Assert.AreEqual(CardZone.Hand, card.Zone);
            Assert.IsNull(card.DeathMark, "버린 더미를 떠나면 표식이 사라진다 (V04)");
            Assert.AreEqual("DiscardPile>DrawPile", Of(Last, BattleEventKind.DeathMarkRemoved).Single().DetailCode);
            _ctx.Player.Deck.DiscardFromHand(card);
            Assert.IsFalse(_ctx.CanReviveCard(card), "다시 버린 더미로 와도 사망 이탈이 아니면 대상이 아니다");
        }

        [Test]
        public void J07_SessionClose_DiscardsDeathMarks()
        {
            var ally = Ally("NEC_MON_001", SlotPosition.Front);
            var card = ally.SourceCard;
            Kill(ally);
            Assert.IsNotNull(card.DeathMark);

            _ctx.CloseSession();

            Assert.IsNull(card.DeathMark);
            Assert.IsFalse(_ctx.CanReviveCard(card));
        }

        [Test]
        public void ReviveQueries_ConsumeNoRandomAndRecordNoEvents()
        {
            var ally = Ally("NEC_MON_001", SlotPosition.Front);
            Kill(ally);
            long rng = _ctx.Random.ConsumedCount;
            int batches = _sink.Batches.Count;

            Assert.AreEqual(1, _ctx.ReviveCandidates().Count);
            Assert.IsTrue(_ctx.CanReviveCard(ally.SourceCard));
            Assert.IsTrue(_ctx.CanReviveAlly(ally));

            Assert.AreEqual(rng, _ctx.Random.ConsumedCount);
            Assert.AreEqual(batches, _sink.Batches.Count);
            Assert.AreEqual(CardZone.DiscardPile, ally.SourceCard.Zone);
        }

        // ---------- 부활 실행 (RD08-Z01~Z07) ----------

        [Test]
        public void T7_32_T8_31_Revive_NewEntitySameCardMaxHpNoBuffs_CardMovedOnce()
        {
            var ally = Ally("NEC_MON_001", SlotPosition.Front);
            var card = ally.SourceCard;
            var oldId = ally.EntityId;
            ally.Attack.AdditiveModifier += 3;
            ally.Statuses.Apply(StatusType.Shield, 4, _ctx);
            Kill(ally);
            _ctx.Player.CurrentCrystal = 3;

            Assert.AreEqual(PlayResult.Ok, PlayPrayer(card));

            var revived = RevivedFrom(card);
            Assert.IsNotNull(revived);
            Assert.AreNotSame(ally, revived);
            Assert.IsTrue(ally.IsDead, "이전 사망 개체는 그대로 사망 상태 (Z03)");
            Assert.AreNotEqual(oldId, revived.EntityId, "새 전장 개체 ID");
            Assert.AreEqual(10, revived.CurrentHP, "최대 HP (Z04)");
            Assert.AreEqual(0, revived.Attack.AdditiveModifier);
            Assert.AreEqual(0, revived.Shield);
            Assert.AreEqual(SlotPosition.Front, _ctx.Field.PositionOf(revived), "배치 순서의 첫 빈 칸");
            Assert.AreEqual(CardZone.OnField, card.Zone);
            Assert.IsNull(card.DeathMark);
            Assert.AreEqual(1, _ctx.Player.Deck.OnField.Count(c => ReferenceEquals(c, card)));

            var moves = Of(Last, BattleEventKind.CardMoved).Where(e => e.Source == BattleEventSource.Revive).ToList();
            Assert.AreEqual(1, moves.Count, "카드 이동 정확히 1회 (Z06)");
            Assert.AreEqual("DiscardPile>OnField", moves[0].DetailCode);
            var removed = Of(Last, BattleEventKind.DeathMarkRemoved).Single();
            Assert.AreEqual(moves[0].Sequence, removed.CauseSequence, "표식 제거는 카드 이동이 원인");
            Assert.Greater(removed.Sequence, moves[0].Sequence);
            Assert.AreEqual("DiscardPile>OnField", removed.DetailCode);
            var rev = Of(Last, BattleEventKind.Revived).Single();
            Assert.Greater(rev.Sequence, removed.Sequence, "카드 이동 → 표식 제거 → 부활 (Z01)");
            CollectionAssert.DoesNotContain(_ctx.Graveyard, ally, "부활한 카드의 직전 사망 개체는 Graveyard에서 빠진다");
            Assert.AreEqual(oldId, rev.ActorEntityId);
            Assert.AreEqual(revived.EntityId, rev.TargetEntityId);
            Assert.AreEqual(10, rev.AfterValue);
            Assert.AreEqual(moves[0].Sequence, rev.CauseSequence);
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(Last).IsValid);
        }

        [Test]
        public void T8_42_OnlyReviveCardCostIsPaid_TargetCostNotCharged()
        {
            var ally = Ally("NEC_MON_001", SlotPosition.Front);
            Kill(ally);
            _ctx.Player.CurrentCrystal = 3;
            Assert.AreEqual(PlayResult.Ok, PlayPrayer(ally.SourceCard));
            Assert.AreEqual(2, _ctx.Player.CurrentCrystal, "부활의 기도 1만 (R05)");
            Assert.AreEqual(CardZone.ExhaustPile, _ctx.Player.Deck.ExhaustPile.Single(c => c.CardId == "HOL_SKL_004").Zone);
        }

        [Test]
        public void T8_38_Revive_IsNotSummon_NoOnSummonButAllyRevivedFires()
        {
            var watcher = Ally("NEC_MON_001", SlotPosition.Middle);
            var ally = Ally("NEC_MON_001", SlotPosition.Front);
            Kill(ally);
            int summoned = 0, revivedTriggers = 0;
            _ctx.Triggers.AllySummoned += (_, __) => summoned++;
            _ctx.Triggers.Register(TriggerEventKind.AllyRevived, TriggerEffectClass.Other, watcher, (c, info) =>
                new EffectAction(BattleActionType.Trigger, "WatchRevive", _ => revivedTriggers++));
            _ctx.Player.CurrentCrystal = 3;

            Assert.AreEqual(PlayResult.Ok, PlayPrayer(ally.SourceCard));

            Assert.AreEqual(0, summoned, "OnSummon 미발동 (R06)");
            Assert.AreEqual(1, revivedTriggers);
            Assert.AreEqual(1, Of(Last, BattleEventKind.Revived).Count());
            Assert.AreEqual(1, _ctx.MetaRevives);
        }

        [Test]
        public void T8_36_RevivedUnitCannotAttackInReviveRound_EvenWithImmediateAttack()
        {
            var ally = Ally("NEC_MON_001", SlotPosition.Front);
            Kill(ally);
            _ctx.Player.CurrentCrystal = 3;
            Assert.AreEqual(PlayResult.Ok, PlayPrayer(ally.SourceCard));
            var revived = RevivedFrom(ally.SourceCard);

            Assert.AreEqual(_ctx.Turn, revived.RevivedRound);
            Assert.IsFalse(revived.CanBasicAttack(_ctx.Turn));
            revived.HasImmediateAttack = true;
            Assert.IsFalse(revived.CanBasicAttack(_ctx.Turn), "즉시 공격이 있어도 부활 라운드에는 공격 불가 (Z05)");
            Assert.IsTrue(revived.CanBasicAttack(_ctx.Turn + 1));
        }

        [Test]
        public void T8_37_ReDeath_ReMarksCard_AndCanBeRevivedAgainAsThirdEntity()
        {
            var ally = Ally("NEC_MON_001", SlotPosition.Front);
            var card = ally.SourceCard;
            Kill(ally);
            _ctx.Player.CurrentCrystal = 3;
            Assert.AreEqual(PlayResult.Ok, PlayPrayer(card));
            var second = RevivedFrom(card);
            Kill(second);

            Assert.AreEqual(CardZone.DiscardPile, card.Zone);
            Assert.AreEqual(second.EntityId, card.DeathMark.LastEntityId, "재사망은 새 표식 (Z07)");
            Assert.IsFalse(_ctx.CanReviveAlly(ally), "이전 생애의 사망 개체로는 부활 대상이 되지 않는다 (V05)");
            Assert.IsTrue(_ctx.CanReviveAlly(second));

            Assert.AreEqual(PlayResult.Ok, PlayPrayer(card));
            var third = RevivedFrom(card);
            Assert.AreNotEqual(ally.EntityId, third.EntityId);
            Assert.AreNotEqual(second.EntityId, third.EntityId);
        }

        // ---------- ① 거부·실패 경계 (RD08-R02·R04·R07, J02·J08) ----------

        [Test]
        public void OldCorpseEntityInput_IsRejectedWithoutChange()
        {
            var ally = Ally("NEC_MON_001", SlotPosition.Front);
            Kill(ally);
            var prayer = InHand("HOL_SKL_004");
            _ctx.Player.CurrentCrystal = 3;

            Assert.AreEqual(PlayResult.InvalidTarget, _ctx.PlayCard(prayer, ally), "사망 개체 ID는 부활 입력이 아니다 (V02)");
            Assert.AreEqual(3, _ctx.Player.CurrentCrystal);
            Assert.AreEqual(CardZone.Hand, prayer.Zone);
            Assert.AreEqual(CardZone.DiscardPile, ally.SourceCard.Zone);
        }

        [Test]
        public void NonReviveCard_WithReviveTargets_IsRejected()
        {
            var ally = Ally("NEC_MON_001", SlotPosition.Front);
            Kill(ally);
            var heal = InHand("HOL_SKL_001");
            _ctx.Player.CurrentCrystal = 3;
            Assert.AreNotEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay { Card = heal, ReviveTargets = new[] { ally.SourceCard } }));
            Assert.AreEqual(3, _ctx.Player.CurrentCrystal);
            Assert.AreEqual(CardZone.DiscardPile, ally.SourceCard.Zone);
        }

        [Test]
        public void T8_33_NoEmptySlot_FirstStageRejection_ZeroChange()
        {
            var dead = Ally("NEC_MON_001", SlotPosition.Front);
            Kill(dead);
            Ally("NEC_MON_001", SlotPosition.Front); Ally("NEC_MON_001", SlotPosition.Middle);
            Ally("NEC_MON_001", SlotPosition.Back); Ally("NEC_MON_001", SlotPosition.Extra1);
            var prayer = InHand("HOL_SKL_004");
            _ctx.Player.CurrentCrystal = 3;
            int batches = _sink.Batches.Count;

            Assert.AreEqual(PlayResult.InvalidTarget, _ctx.PlayCard(new CardPlay { Card = prayer, ReviveTargets = new[] { dead.SourceCard } }));

            Assert.AreEqual(3, _ctx.Player.CurrentCrystal, "① 거부는 비용·카드 변화 없음 (J02)");
            Assert.AreEqual(CardZone.Hand, prayer.Zone);
            Assert.IsNotNull(dead.SourceCard.DeathMark);
            Assert.AreEqual(batches, _sink.Batches.Count, "JU가 열리지 않는다");
        }

        [Test]
        public void T8_35_DuplicateOrEmptyTargets_AreRejected()
        {
            var ally = Ally("NEC_MON_001", SlotPosition.Front);
            Kill(ally);
            _ctx.Player.CurrentCrystal = 3;
            Assert.AreEqual(PlayResult.InvalidTarget, PlayPrayer(ally.SourceCard, ally.SourceCard));
            Assert.AreEqual(PlayResult.InvalidTarget, PlayPrayer());
            Assert.AreEqual(PlayResult.InvalidTarget, PlayPrayer(new RuntimeCard[] { null }));
            Assert.AreEqual(3, _ctx.Player.CurrentCrystal);
            Assert.IsNotNull(ally.SourceCard.DeathMark);
        }

        [Test]
        public void T8_35_Z06_TargetAlreadyMovedBeforeMain_ReviveFails_NoDoubleMove()
        {
            var ally = Ally("NEC_MON_001", SlotPosition.Front);
            var card = ally.SourceCard;
            Kill(ally);

            _ctx.ExecuteJudgment(new JudgmentInputRecord("DoubleRevive"), c =>
            {
                c.Queue.EnqueueMain(new ReviveAction { Card = card });
                c.Queue.EnqueueMain(new ReviveAction { Card = card });
            }, JudgmentInputKind.System);

            Assert.AreEqual(1, _ctx.Allies.Count(a => !a.IsDead && ReferenceEquals(a.SourceCard, card)));
            Assert.AreEqual(1, Of(Last, BattleEventKind.Revived).Count());
            var failed = Of(Last, BattleEventKind.ReviveFailed).Single();
            Assert.AreEqual("TargetInvalid", failed.DetailCode, "재검증 실패 (Z01)");
            Assert.AreEqual(1, Of(Last, BattleEventKind.CardMoved).Count(e => e.Source == BattleEventSource.Revive));
        }

        [Test]
        public void T8_34_TwoTargetsOneSlot_FirstRevivedSecondFails_MarkKept_NoRollback()
        {
            // 부활 Main은 선택 순서대로 하나씩 실행되고 일부 성공을 허용한다 (R04). 현재 콘텐츠에는 2장 부활 카드가 없어
            // 공통 부활 Main을 같은 JU에 두 번 넣어 확인한다.
            var a = Ally("NEC_MON_001", SlotPosition.Front);
            var b = Ally("NEC_MON_001", SlotPosition.Middle);
            Ally("NEC_MON_001", SlotPosition.Back);
            Ally("NEC_MON_001", SlotPosition.Extra1);
            Kill(a);
            Kill(b);
            Ally("NEC_MON_001", SlotPosition.Front); // 빈 칸은 Middle 하나

            _ctx.ExecuteJudgment(new JudgmentInputRecord("TwoTargetsOneSlot"), c =>
            {
                c.Queue.EnqueueMain(new ReviveAction { Card = a.SourceCard });
                c.Queue.EnqueueMain(new ReviveAction { Card = b.SourceCard });
            }, JudgmentInputKind.System);

            Assert.IsNotNull(RevivedFrom(a.SourceCard));
            Assert.AreEqual(SlotPosition.Middle, _ctx.Field.PositionOf(RevivedFrom(a.SourceCard)));
            Assert.IsNull(RevivedFrom(b.SourceCard));
            Assert.AreEqual("NoSlot", Of(Last, BattleEventKind.ReviveFailed).Single().DetailCode);
            Assert.AreEqual(CardZone.DiscardPile, b.SourceCard.Zone, "실패한 부활은 카드를 옮기지 않는다 (R07)");
            Assert.IsNotNull(b.SourceCard.DeathMark);
            Assert.AreEqual(CardZone.OnField, a.SourceCard.Zone, "앞선 성공은 되돌리지 않는다 (J02)");
        }

        [Test]
        public void J08_ClosedSession_ReviveNotApplied()
        {
            var ally = Ally("NEC_MON_001", SlotPosition.Front);
            var card = ally.SourceCard;
            Kill(ally);
            var prayer = InHand("HOL_SKL_004");
            _ctx.Player.CurrentCrystal = 3;
            _ctx.CloseSession();

            Assert.AreNotEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay { Card = prayer, ReviveTargets = new[] { card } }));
            Assert.IsNull(RevivedFrom(card));
            Assert.AreEqual(CardZone.DiscardPile, card.Zone);
            Assert.AreEqual(3, _ctx.Player.CurrentCrystal);
        }

        // ---------- PM 추가 검증 (FIX-01·FIX-02) ----------

        /// <summary>
        /// FIX-01: 야수 돌진(BEA_ACT_002)의 공격은 카드 효과에 의한 추가 공격이다 (RP-06 F22·F100, RD-15 ExtraAttackAll, RD-05 §5.1 X).
        /// 부활 라운드에는 추가 공격도 할 수 없다 (RD08-Z05, RD05-N01, RD-15 T15-16). 다음 라운드부터 일반 규칙.
        /// </summary>
        [Test]
        public void FIX01_T8_36_BeastCharge_RevivedBeaSkipsReviveRound_OtherBeaAttacks_RevivedAttacksNextRound()
        {
            var full = StageOneBattleSim.Loaded().Cards;
            _ctx.Cards.Add(full.Get("BEA_ACT_002"));
            _ctx.Cards.Add(full.Get("BEA_MON_001"));
            var enemy = new RuntimeEnemy("E1", "ENE_TEST", 999, 0, 0, false);
            _ctx.Field.PlaceEnemy(enemy, SlotPosition.Front, _ctx);
            var veteran = Ally("BEA_MON_001", SlotPosition.Front);
            var fallen = Ally("BEA_MON_001", SlotPosition.Middle);
            Assert.AreEqual(BattleOutcome.None, _ctx.EndPlayerTurn());
            _ctx.StartPlayerTurn();

            Kill(fallen);
            _ctx.Player.CurrentCrystal = 3;
            Assert.AreEqual(PlayResult.Ok, PlayPrayer(fallen.SourceCard));
            var revived = RevivedFrom(fallen.SourceCard);
            Assert.AreEqual(_ctx.Turn, revived.RevivedRound);

            int before = enemy.CurrentHP;
            var charge = InHand("BEA_ACT_002");
            _ctx.Player.CurrentCrystal = charge.Cost;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(charge, null));
            int oneHit = before - enemy.CurrentHP;
            Assert.Greater(oneHit, 0, "부활 라운드가 아닌 BEA는 돌진 공격을 그대로 한다");
            Assert.IsFalse(Last.Events.Any(e => e.Kind == BattleEventKind.DamageApplied && Equals(e.ActorEntityId, revived.EntityId)),
                "부활 라운드의 개체는 돌진 추가 공격을 하지 않는다 (RD08-Z05)");

            Assert.AreEqual(BattleOutcome.None, _ctx.EndPlayerTurn());
            _ctx.StartPlayerTurn();
            before = enemy.CurrentHP;
            var nextCharge = InHand("BEA_ACT_002");
            _ctx.Player.CurrentCrystal = nextCharge.Cost;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(nextCharge, null));
            Assert.AreEqual(2 * oneHit, before - enemy.CurrentHP, "다음 라운드부터 부활 개체도 일반 규칙으로 돌진 공격한다");
        }

        /// <summary>
        /// FIX-02: 임시 카드(Echo 복제)는 부활 대상이 아니다 (RD-08 §10.2 #4). Echo는 스킬만 가지므로(RD07-Y02) 임시 몬스터 카드는 생기지 않고,
        /// 임시 카드는 손패·사용 중을 떠나면 버린 더미가 아니라 제거된다(IMP-074). 정상 경로의 복제를 써서 제거·후보 제외·무효 요청 무변화를 확인한다.
        /// </summary>
        [Test]
        public void FIX02_T8_32_EchoTemporaryCopy_RemovedNotDiscarded_NotCandidate_ReviveRequestRejectedWithoutChange()
        {
            _ctx.Field.PlaceEnemy(new RuntimeEnemy("E1", "ENE_TEST", 999, 0, 0, false), SlotPosition.Front, _ctx);
            var echoSkill = _ctx.Cards.Get("NEC_SKL_002");
            echoSkill.Echo = true;
            var original = InHand(echoSkill.Id);
            _ctx.Player.CurrentCrystal += original.Cost;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(original, null));
            Assert.AreEqual(BattleOutcome.None, _ctx.EndPlayerTurn());
            _ctx.StartPlayerTurn();
            var copy = _ctx.Player.Deck.Hand.Single(c => c.IsTemporary);

            var ally = Ally("NEC_MON_001", SlotPosition.Front);
            var marked = ally.SourceCard;
            Kill(ally);
            Assert.IsNotNull(marked.DeathMark);

            _ctx.Player.CurrentCrystal += copy.Cost;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(copy, null));
            Assert.AreEqual(CardZone.Removed, copy.Zone, "임시 카드는 사용 후 버린 더미가 아니라 제거된다");
            Assert.IsTrue(Last.Events.Any(e => e.Kind == BattleEventKind.CardRemoved && e.CardInstanceId == copy.InstanceId));
            Assert.IsFalse(_ctx.Player.Deck.DiscardPile.Any(c => c.IsTemporary));
            Assert.IsNull(copy.DeathMark);
            Assert.IsFalse(_ctx.CanReviveCard(copy));
            CollectionAssert.AreEqual(new[] { marked }, _ctx.ReviveCandidates(), "후보는 사망 표식이 있는 일반 몬스터 카드뿐이다");

            var prayer = InHand("HOL_SKL_004");
            _ctx.Player.CurrentCrystal = 3;
            long rng = _ctx.Random.ConsumedCount;
            int batches = _sink.Batches.Count;
            var hand = _ctx.Player.Deck.Hand.ToArray();
            var discard = _ctx.Player.Deck.DiscardPile.ToArray();
            int allies = _ctx.Allies.Count;

            Assert.AreEqual(PlayResult.InvalidTarget, _ctx.PlayCard(new CardPlay { Card = prayer, ReviveTargets = new[] { copy } }));

            Assert.AreEqual(3, _ctx.Player.CurrentCrystal, "거부는 비용을 쓰지 않는다 (J08)");
            Assert.AreEqual(CardZone.Hand, prayer.Zone);
            Assert.AreEqual(CardZone.Removed, copy.Zone);
            CollectionAssert.AreEqual(hand, _ctx.Player.Deck.Hand);
            CollectionAssert.AreEqual(discard, _ctx.Player.Deck.DiscardPile);
            Assert.IsNotNull(marked.DeathMark);
            Assert.AreEqual(allies, _ctx.Allies.Count);
            Assert.AreEqual(rng, _ctx.Random.ConsumedCount, "난수 변화 없음");
            Assert.AreEqual(batches, _sink.Batches.Count, "JU가 열리지 않아 사건이 없다");
        }

        private sealed class RecordingSink : IBattleEventSink
        {
            public readonly List<JudgmentEventBatch> Batches = new List<JudgmentEventBatch>();
            public void OnJudgmentSettled(JudgmentEventBatch batch) => Batches.Add(batch);
        }
    }
}
