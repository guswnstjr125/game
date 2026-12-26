using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-025B BEA 진화 계약 (`RD-09` §6 E01~E03·A-08, §7 상태표·R3-D 사건, E04·E05, §8, §10 T9-12~17).
    /// 진화는 단계 9 라운드 종료 JU에서 지속 피해·만료와 파생 처리 뒤, 라운드 시작부터 전장을 지킨 살아 있는 후보를
    /// 등장 순서대로 개체별 Main으로 처리한다. 같은 개체·카드·슬롯을 유지한 채 정의만 바꾼다.
    /// 공식 진화 단계·경로(RD-15)는 아직 제품 데이터가 아니므로 테스트 전용 정의와 경로를 쓴다.
    /// </summary>
    [Category("IMP_025B")]
    public class Imp025bBeaEvolutionContractTests
    {
        private const string Cub = "BEA_T_CUB";       // 2라운드 → Beast
        private const string Quick = "BEA_T_QUICK";   // 1라운드 → Beast
        private const string Beast = "BEA_T_BEAST";   // 최종 단계
        private const string Shrink = "BEA_T_SHRINK"; // 1라운드 → Small (최대 HP 감소)
        private const string Small = "BEA_T_SMALL";
        private const string ExCub = "BEA_T_EXH";     // Exhaust 카드, 1라운드 → Beast
        private const string GuardPup = "BEA_T_GUARDPUP"; // 1라운드 → NEU_MON_007(전열 피해 감소 오라)
        private const string Golem = "NEU_MON_007";   // 1라운드 → Beast (오라 제거 확인)
        private const string Pup = "BEA_T_PUP";       // 활성화 필요, 2라운드 → Wolf 90 / Red 10
        private const string Wolf = "BEA_T_WOLF";     // 2라운드 → Alpha
        private const string Red = "BEA_T_RED";       // 2라운드 → RedAlpha
        private const string Alpha = "BEA_T_ALPHA";
        private const string RedAlpha = "BEA_T_REDALPHA";
        private const string Seed = "BEA_T_SEED";     // 활성화 스킬 (테스트 전용)

        private BattleContext _ctx;
        private RecordingSink _sink;
        private RuntimeEnemy _enemy;

        [SetUp]
        public void SetUp() => _ctx = NewBattle(41, out _sink, out _enemy);

        private static BattleContext NewBattle(int seed, out RecordingSink sink, out RuntimeEnemy enemy)
        {
            var ctx = new BattleContext(seed);
            ctx.Cards = StageOneCards.Create();
            var full = StageOneBattleSim.Loaded().Cards;
            ctx.Cards.Add(full.Get("HOL_SKL_004"));
            AddTestContent(ctx.Cards);
            ctx.Evolution = TestPaths();
            ctx.Player = new RuntimePlayer("P", 80, new RuntimeDeck(new RuntimeCard[0], ctx.Random));
            enemy = new RuntimeEnemy("E1", "ENE_TEST", 999, 0, 0, false);
            ctx.Field.PlaceEnemy(enemy, SlotPosition.Front, ctx);
            ctx.BeginTurn();
            ctx.Player.ResetCrystalForTurn();
            sink = new RecordingSink();
            ctx.Events.Sink = sink;
            return ctx;
        }

        private static void AddTestContent(CardCatalog cards)
        {
            void Mon(string id, int hp, int atk, int def, bool exhaust = false) =>
                cards.Add(new CardDefinition { Id = id, Class = "BEA", Type = CardType.Monster, Cost = 1, Hp = hp, Atk = atk, Def = def, Exhaust = exhaust });
            Mon(Cub, 10, 2, 0);
            Mon(Quick, 10, 2, 0);
            Mon(Beast, 20, 5, 1);
            Mon(Shrink, 20, 3, 0);
            Mon(Small, 8, 4, 0);
            Mon(ExCub, 10, 2, 0, exhaust: true);
            Mon(GuardPup, 10, 1, 0);
            Mon(Pup, 6, 2, 0);
            Mon(Wolf, 10, 3, 0);
            Mon(Red, 12, 4, 1);
            Mon(Alpha, 15, 5, 1);
            Mon(RedAlpha, 16, 6, 2);
            cards.Add(new CardDefinition { Id = Seed, Class = "BEA", Type = CardType.Skill, Cost = 1, ActivatesEvolution = true });
        }

        private static EvolutionCatalog TestPaths()
        {
            var c = new EvolutionCatalog();
            c.AddStage(Cub, 2); c.AddPath(Cub, Beast, 1);
            c.AddStage(Quick, 1); c.AddPath(Quick, Beast, 1);
            c.AddStage(Shrink, 1); c.AddPath(Shrink, Small, 1);
            c.AddStage(ExCub, 1); c.AddPath(ExCub, Beast, 1);
            c.AddStage(GuardPup, 1); c.AddPath(GuardPup, Golem, 1);
            c.AddStage(Golem, 1); c.AddPath(Golem, Beast, 1);
            c.AddStage(Pup, 2, requiresActivation: true); c.AddPath(Pup, Wolf, 90); c.AddPath(Pup, Red, 10);
            c.AddStage(Wolf, 2); c.AddPath(Wolf, Alpha, 1);
            c.AddStage(Red, 2); c.AddPath(Red, RedAlpha, 1);
            return c;
        }

        // ---------- 도우미 ----------

        private static RuntimeCard InHand(BattleContext ctx, string cardId)
        {
            var card = ctx.Cards.Get(cardId).CreateCard(ctx.Player.Deck.NextInstanceId(), false);
            Assert.IsTrue(ctx.Player.Deck.AddToHand(card), cardId);
            return card;
        }

        private RuntimeCard InHand(string cardId) => InHand(_ctx, cardId);

        private static RuntimeMonster Ally(BattleContext ctx, string cardId, SlotPosition pos)
        {
            var card = InHand(ctx, cardId);
            ctx.Player.CurrentCrystal += card.Cost;
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(card, null, pos), cardId);
            return (RuntimeMonster)ctx.Field.At(TeamType.Player, pos);
        }

        private RuntimeMonster Ally(string cardId, SlotPosition pos) => Ally(_ctx, cardId, pos);

        /// <summary>단계 9 라운드 종료 JU → 다음 플레이어 턴 시작 (라운드 +1).</summary>
        private static void NextRound(BattleContext ctx)
        {
            ctx.ExecuteJudgment(new JudgmentInputRecord("RoundEnd"), c => c.EndRound(), JudgmentInputKind.System);
            if (ctx.Outcome != BattleOutcome.None) return;
            ctx.BeginTurn();
            ctx.Player.ResetCrystalForTurn();
        }

        private void NextRound() => NextRound(_ctx);

        private JudgmentEventBatch Last => _sink.Batches[_sink.Batches.Count - 1];

        private static IEnumerable<BattleEventRecord> Of(JudgmentEventBatch batch, BattleEventKind kind) =>
            batch.Events.Where(e => e.Kind == kind);

        private void Kill(RuntimeUnit unit) =>
            _ctx.ExecuteJudgment(new JudgmentInputRecord("Kill", unit.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction { Source = _ctx.Player, Target = unit, BaseDamage = 999, IgnoreDefense = true, IgnoreShield = true }),
                JudgmentInputKind.System);

        // ---------- 생존 시계 (E02, T9-12) ----------

        [Test]
        public void T9_12_SummonRoundNotCounted_NextBoundaryPlusOne_RoundEndDotDeathExcluded()
        {
            var cub = Ally(Cub, SlotPosition.Front);
            var doomed = Ally(Quick, SlotPosition.Middle);

            NextRound(); // 라운드 1 종료: 둘 다 소환 라운드
            Assert.AreEqual((0, 0), (cub.EvolutionProgress, cub.EvolutionStage), "소환 라운드는 계수하지 않는다");
            Assert.AreEqual(0, Of(Last, BattleEventKind.EvolutionProgressed).Count());

            doomed.CurrentHP = 1;
            doomed.Statuses.Apply(StatusType.Poison, 3, _ctx);
            // 라운드 2 종료: 지속 피해로 doomed 사망 → 후보 제외
            _ctx.ExecuteJudgment(new JudgmentInputRecord("RoundEnd"), c => c.EndRound(), JudgmentInputKind.System);
            Assert.AreEqual(1, cub.EvolutionProgress, "다음 경계 생존 시 +1");
            Assert.AreEqual(Cub, cub.DataId, "임계 2 미도달");
            Assert.IsTrue(doomed.IsDead);
            Assert.AreEqual(Quick, doomed.DataId, "라운드 종료 피해로 사망한 후보는 진화하지 않는다");
            var progressed = Of(Last, BattleEventKind.EvolutionProgressed).ToList();
            Assert.AreEqual(1, progressed.Count);
            Assert.AreEqual(cub.EntityId, progressed[0].TargetEntityId);
            Assert.Less(Of(Last, BattleEventKind.UnitDied).Single().Sequence, progressed[0].Sequence,
                "지속 피해와 파생 사망 처리 뒤에 후보를 정한다");

            // 같은 라운드 종료를 다시 요청해도 중복 증가 없음
            int round = _ctx.Turn;
            _ctx.ExecuteJudgment(new JudgmentInputRecord("RoundEndAgain"), c => c.EndRound(), JudgmentInputKind.System);
            Assert.AreEqual(round, _ctx.Turn);
            Assert.AreEqual(1, cub.EvolutionProgress);
            Assert.AreEqual(0, Of(Last, BattleEventKind.EvolutionProgressed).Count(), "같은 경계 중복 증가 없음");
            _ctx.BeginTurn();
            _ctx.Player.ResetCrystalForTurn();

            NextRound(); // 라운드 3 종료: 임계 도달 → 한 단계 진화, 새 진행도 0
            Assert.AreEqual((Beast, 1, 0), (cub.DataId, cub.EvolutionStage, cub.EvolutionProgress));
        }

        // ---------- 다중 후보·연쇄·최종·종료 (E03, T9-13) ----------

        [Test]
        public void T9_13_SimultaneousThreshold_AppearanceOrder_FinalStageNoRepeat()
        {
            var first = Ally(Quick, SlotPosition.Back);   // 먼저 등장
            var second = Ally(Quick, SlotPosition.Front); // 슬롯은 앞이지만 나중 등장
            NextRound();
            NextRound();
            var evolved = Of(Last, BattleEventKind.Evolved).ToList();
            Assert.AreEqual(2, evolved.Count);
            Assert.AreEqual(first.EntityId, evolved[0].TargetEntityId, "RD-04 아군 등장 순서 (슬롯 번호 아님)");
            Assert.AreEqual(second.EntityId, evolved[1].TargetEntityId);

            NextRound();
            Assert.AreEqual(0, Of(Last, BattleEventKind.Evolved).Count() + Of(Last, BattleEventKind.EvolutionProgressed).Count(),
                "최종 단계는 추가 진행·반복 사건이 없다");
            Assert.AreEqual((1, 0), (first.EvolutionStage, first.EvolutionProgress));
        }

        [Test]
        public void T9_13_EarlierCandidateEffectKillsLaterCandidate_LaterSkipped_NoNewCandidates()
        {
            var first = Ally(Quick, SlotPosition.Front);
            var second = Ally(Quick, SlotPosition.Middle);
            NextRound();
            _ctx.Triggers.Register(TriggerEventKind.AllyEvolved, TriggerEffectClass.Other, null, (c, info) =>
                ReferenceEquals(info.Subject, first) && !second.IsDead
                    ? new DamageAction { Source = _ctx.Player, Target = second, BaseDamage = 999, IgnoreDefense = true, IgnoreShield = true }
                    : null);

            NextRound();

            Assert.AreEqual(Beast, first.DataId);
            Assert.IsTrue(second.IsDead);
            Assert.AreEqual(Quick, second.DataId, "앞선 효과로 사망한 후보는 건너뛴다");
            var batch = Last;
            Assert.AreEqual(1, Of(batch, BattleEventKind.Evolved).Count());
            Assert.Less(Of(batch, BattleEventKind.Evolved).Single().Sequence, Of(batch, BattleEventKind.UnitDied).Single().Sequence,
                "앞 후보의 Main과 파생 처리가 다음 후보 Main보다 먼저");
            Assert.AreEqual(0, Of(batch, BattleEventKind.EvolutionProgressed).Count(e => e.TargetEntityId.Equals(second.EntityId)),
                "사망 후보는 진행도도 더하지 않는다");
        }

        [Test]
        public void T9_13_EndConditionDuringPhase_StopsNewEvolutions_SettlesVictory()
        {
            _enemy.CurrentHP = 1;
            var first = Ally(Quick, SlotPosition.Front);
            var second = Ally(Quick, SlotPosition.Middle);
            NextRound();
            _ctx.Triggers.Register(TriggerEventKind.AllyEvolved, TriggerEffectClass.Other, null, (c, info) =>
                ReferenceEquals(info.Subject, first) && !_enemy.IsDead
                    ? new DamageAction { Source = first, Target = _enemy, BaseDamage = 999, IgnoreDefense = true, IgnoreShield = true }
                    : null);

            NextRound();

            Assert.AreEqual(Beast, first.DataId, "이미 등록된 진화와 파생 효과는 끝까지 처리");
            Assert.AreEqual(Quick, second.DataId, "종료 조건 충족 뒤 새 진화 등록 없음");
            Assert.AreEqual(0, second.EvolutionProgress);
            Assert.AreEqual(BattleOutcome.Victory, _ctx.Outcome, "결과는 JU ④에서 확정");
        }

        [Test]
        public void T9_13_BattleEndedBeforePhase9_NoEvolution_PlayerDeathNotReversed()
        {
            // 앞선 JU(개별 공격)에서 전투 종료 → 단계 9 미진입
            _enemy.CurrentHP = 1;
            var a = Ally(Quick, SlotPosition.Front);
            NextRound();
            Assert.IsTrue(_ctx.TryAttack(a, _enemy).Accepted);
            Assert.AreEqual(BattleOutcome.Victory, _ctx.Outcome);
            Assert.AreEqual((Quick, 0), (a.DataId, a.EvolutionProgress));

            // 같은 JU의 지속 피해로 플레이어 사망 → 새 진화 등록 없음, 패배 유지
            var ctx = NewBattle(43, out var sink, out _);
            var b = Ally(ctx, Quick, SlotPosition.Front);
            NextRound(ctx);
            ctx.Player.CurrentHP = 1;
            ctx.Player.Statuses.Apply(StatusType.Poison, 5, ctx);
            NextRound(ctx);
            Assert.AreEqual(BattleOutcome.Defeat, ctx.Outcome);
            Assert.AreEqual(Quick, b.DataId);
            Assert.AreEqual(0, sink.Batches.Last().Events.Count(e => e.Kind == BattleEventKind.Evolved));
        }

        // ---------- 상태 보존·오라 교체 (§7, U09-5·6, T9-14) ----------

        [Test]
        public void T9_14_InjuredEvolution_CurrentHpKept_NewMaxHp_NoHealEvent()
        {
            var a = Ally(Quick, SlotPosition.Front);
            a.CurrentHP = 4;
            a.MaxHP.AdditiveModifier += 3;
            a.Attack.AdditiveModifier += 2;
            NextRound();
            NextRound();
            Assert.AreEqual(Beast, a.DataId);
            Assert.AreEqual(4, a.CurrentHP, "전이 직전 현재 HP 유지 (회복 아님)");
            Assert.AreEqual(20 + 3, a.MaxHP.FinalValue, "새 정의 최대 HP + 적용 중 수정치");
            Assert.AreEqual(5 + 2, a.Attack.FinalValue, "새 정의 ATK + 적용 중 강화");
            Assert.AreEqual(1, a.Defense.FinalValue);
            Assert.AreEqual(0, Of(Last, BattleEventKind.Healed).Count());

            var s = Ally(Shrink, SlotPosition.Middle);
            NextRound();
            NextRound();
            Assert.AreEqual(Small, s.DataId);
            Assert.AreEqual(8, s.MaxHP.FinalValue);
            Assert.AreEqual(8, s.CurrentHP, "새 최대 HP보다 높은 부분만 상한");
        }

        [Test]
        public void T9_14_StatusesShieldDurationsAndAttackConsumption_Preserved()
        {
            var a = Ally(Quick, SlotPosition.Front);
            var control = Ally("NEC_MON_001", SlotPosition.Middle); // 진화하지 않는 대조 개체
            NextRound();
            foreach (var u in new RuntimeUnit[] { a, control })
            {
                u.Statuses.Apply(StatusType.Poison, 2, _ctx);
                u.Statuses.Apply(StatusType.Weak, 2, _ctx);
                u.Shield = 9;
            }
            a.AttacksConsumedThisTurn = 1;
            a.BonusAttacksThisTurn = 1;
            int spawn = a.SpawnRound;
            (int consumed, int bonus, int remaining)? atTransition = null;
            _ctx.Triggers.Register(TriggerEventKind.AllyEvolved, TriggerEffectClass.Other, null, (c, info) =>
            {
                var m = (RuntimeMonster)info.Subject;
                atTransition = (m.AttacksConsumedThisTurn, m.BonusAttacksThisTurn, m.RemainingAttacks);
                return null;
            });

            NextRound();

            Assert.AreEqual(Beast, a.DataId);
            Assert.AreEqual((1, 1, 1), atTransition, "사용한 공격·추가 공격을 보존, 공격 창을 새로 열지 않는다");
            Assert.AreEqual(control.Statuses.Stacks(StatusType.Poison), a.Statuses.Stacks(StatusType.Poison));
            Assert.AreEqual(control.Statuses.Stacks(StatusType.Weak), a.Statuses.Stacks(StatusType.Weak));
            Assert.AreEqual(control.Statuses.Has(StatusType.Weak), a.Statuses.Has(StatusType.Weak));
            Assert.AreEqual(control.Shield, a.Shield, "Shield는 RD-10 만료만 받는다");
            Assert.AreEqual(spawn, a.SpawnRound, "등장 라운드 유지 → 공격 자격 우회 없음");
            Assert.IsNull(a.RevivedRound);
        }

        [Test]
        public void T9_14_AuraReplaced_OldAbilityRemoved_NewAbilityActiveOnce()
        {
            var pup = Ally(GuardPup, SlotPosition.Front);
            var other = Ally("NEC_MON_001", SlotPosition.Middle);
            NextRound();
            Assert.AreEqual(0, MonsterEffects.DamageReductionFor(_ctx, other), "진화 전: 오라 없음");

            NextRound();
            Assert.AreEqual(Golem, pup.DataId);
            int reduction = MonsterEffects.DamageReductionFor(_ctx, other);
            Assert.Greater(reduction, 0, "새 단계 오라 적용");
            Assert.AreEqual(reduction, MonsterEffects.DamageReductionFor(_ctx, other), "중복 적용 없음");

            NextRound();
            Assert.AreEqual(Beast, pup.DataId);
            Assert.AreEqual(0, MonsterEffects.DamageReductionFor(_ctx, other), "이전 단계 오라 제거");
        }

        // ---------- 같은 개체·사건 (§7, R3-D, T9-15) ----------

        [Test]
        public void T9_15_SameEntitySlotCard_EvolutionEventOnce_NoSummonDeathKillSacrificeHealEvents()
        {
            var a = Ally(Quick, SlotPosition.Middle);
            var id = a.EntityId;
            var card = a.SourceCard;
            int summons = 0, deaths = 0, evolvedTriggers = 0;
            _ctx.Triggers.AllySummoned += (c, m) => summons++;
            _ctx.Triggers.UnitDied += (c, u, sac) => deaths++;
            _ctx.Triggers.Register(TriggerEventKind.AllyEvolved, TriggerEffectClass.Other, null, (c, info) => { evolvedTriggers++; return null; });
            NextRound();
            NextRound();

            Assert.AreEqual(Beast, a.DataId);
            Assert.AreEqual(id, a.EntityId, "새 개체를 발급하지 않는다");
            Assert.AreEqual(SlotPosition.Middle, _ctx.Field.PositionOf(a));
            Assert.AreSame(card, a.SourceCard);
            Assert.AreEqual(Quick, card.CardId, "원래 카드에 진화 단계를 적지 않는다 (E01)");
            Assert.AreEqual(CardZone.OnField, card.Zone);
            Assert.IsTrue(_ctx.Allies.Contains(a));
            Assert.AreEqual(new StaticContentId(StaticContentKind.AllyMonster, Beast), a.StaticDefinitionId);
            Assert.IsTrue(_ctx.Ids.TryGetEntity(id.Value, out var record));
            Assert.AreEqual(new StaticContentId(StaticContentKind.AllyMonster, Beast), record.DefinitionId);
            Assert.IsFalse(record.Retired, "진화 개체는 퇴역 개체가 아니다");
            Assert.AreEqual(BattleEntityOrigin.NormalSummon, record.Origin);

            var batch = Last;
            var progressed = Of(batch, BattleEventKind.EvolutionProgressed).Single();
            var evolved = Of(batch, BattleEventKind.Evolved).Single();
            Assert.AreEqual(id, evolved.TargetEntityId);
            Assert.AreEqual($"{Quick}>{Beast}", evolved.DetailCode);
            Assert.Less(progressed.Sequence, evolved.Sequence);
            Assert.AreEqual(1, evolvedTriggers, "전이 사건 1회");
            Assert.AreEqual(0, summons + deaths);
            foreach (var kind in new[] { BattleEventKind.UnitSummoned, BattleEventKind.UnitDied, BattleEventKind.Sacrificed,
                         BattleEventKind.Healed, BattleEventKind.Revived, BattleEventKind.CardMoved, BattleEventKind.DeathMarkAdded,
                         BattleEventKind.SlotReleased, BattleEventKind.AllySummonSlotReserved })
                Assert.AreEqual(0, Of(batch, kind).Count(), kind.ToString());
        }

        // ---------- 사망·재소환·부활 (E04, T9-16·T9-17) ----------

        [Test]
        public void T9_16_EvolvedDeath_CardDiscardedWithMark_ResummonAndReviveUseOriginalDefinition()
        {
            var a = Ally(Quick, SlotPosition.Front);
            var card = a.SourceCard;
            NextRound();
            NextRound();
            Assert.AreEqual(Beast, a.DataId);
            var evolvedId = a.EntityId;

            Kill(a);
            Assert.AreEqual(CardZone.DiscardPile, card.Zone, "원래 카드 버린 더미 1회");
            Assert.AreEqual(1, Last.Events.Count(e => e.Kind == BattleEventKind.CardMoved && e.CardInstanceId == card.InstanceId));
            Assert.IsNotNull(card.DeathMark);
            Assert.AreEqual(evolvedId, card.DeathMark.LastEntityId);
            Assert.IsTrue(_ctx.ReviveCandidates().Contains(card));

            // HOL 부활: 같은 원래 카드, 진화 전 정의·새 개체·최대 HP, 진행도 0, 부활 라운드 공격 불가
            _ctx.Player.CurrentCrystal = 10;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(new CardPlay { Card = InHand("HOL_SKL_004"), ReviveTargets = new[] { card } }));
            var revived = _ctx.Allies.Single(m => !m.IsDead && ReferenceEquals(m.SourceCard, card));
            Assert.AreEqual(Quick, revived.DataId);
            Assert.AreNotEqual(evolvedId, revived.EntityId);
            Assert.AreEqual((10, 10), (revived.CurrentHP, revived.MaxHP.FinalValue));
            Assert.AreEqual((0, 0, false), (revived.EvolutionStage, revived.EvolutionProgress, revived.HasEvolved));
            Assert.IsFalse(revived.CanBasicAttack(_ctx.Turn));
            NextRound();
            Assert.AreEqual(0, revived.EvolutionProgress, "부활 라운드는 생존 계수에서 제외");

            // 일반 재소환: 진화 전 정의의 새 개체
            Kill(revived);
            _ctx.Player.Deck.ReturnToHand(card);
            _ctx.Player.CurrentCrystal = 10;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(card, null, SlotPosition.Back));
            var resummoned = (RuntimeMonster)_ctx.Field.At(TeamType.Player, SlotPosition.Back);
            Assert.AreEqual(Quick, resummoned.DataId);
            Assert.AreNotEqual(revived.EntityId, resummoned.EntityId);
            Assert.AreEqual((0, 0, false), (resummoned.EvolutionStage, resummoned.EvolutionProgress, resummoned.HasEvolved));
            Assert.AreEqual(Quick, card.CardId);
        }

        [Test]
        public void T9_17_ExhaustEvolvedDeath_ExhaustedOnce_NoMark_NotRevivable()
        {
            var a = Ally(ExCub, SlotPosition.Front);
            var card = a.SourceCard;
            NextRound();
            NextRound();
            Assert.AreEqual(Beast, a.DataId);
            Kill(a);
            Assert.AreEqual(CardZone.ExhaustPile, card.Zone);
            Assert.AreEqual(1, _ctx.Player.Deck.ExhaustPile.Count(c => c == card));
            Assert.IsNull(card.DeathMark);
            Assert.AreEqual(0, Of(Last, BattleEventKind.DeathMarkAdded).Count());
            Assert.IsFalse(_ctx.ReviveCandidates().Contains(card));
        }

        // ---------- 어린 늑대 활성화·90:10 (A-08) ----------

        [Test]
        public void A08_PupNeedsActivation_NoPreActivationAccrual_ActivationRoundNotCounted()
        {
            var pup = Ally(Pup, SlotPosition.Front);
            NextRound();
            NextRound();
            NextRound();
            Assert.AreEqual((Pup, 0, false), (pup.DataId, pup.EvolutionProgress, pup.EvolutionActivated), "활성화 전 생존분 미적립");

            var seed = InHand(Seed);
            _ctx.Player.CurrentCrystal = 3;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(seed, pup));
            Assert.IsTrue(pup.EvolutionActivated);
            Assert.AreEqual(1, Of(Last, BattleEventKind.EvolutionActivated).Count());

            long rng = _ctx.Random.ConsumedCount;
            int batches = _sink.Batches.Count;
            Assert.AreEqual(PlayResult.InvalidTarget, _ctx.PlayCard(InHand(Seed), pup), "같은 개체 중복 활성화 거부");
            Assert.AreEqual(batches, _sink.Batches.Count);
            Assert.AreEqual(rng, _ctx.Random.ConsumedCount);
            var plain = Ally(Quick, SlotPosition.Middle);
            Assert.AreEqual(PlayResult.InvalidTarget, _ctx.PlayCard(InHand(Seed), plain), "활성화가 필요 없는 대상에는 활성화 효과가 없다");

            NextRound(); // 활성화 라운드: 라운드 시작부터 활성 아님
            Assert.AreEqual(0, pup.EvolutionProgress);
            NextRound();
            Assert.AreEqual(1, pup.EvolutionProgress);
        }

        [Test]
        public void A08_FirstTransition_OneCoreRngDraw_BranchMatchesSelectPath_LaterStageNoRng()
        {
            var pup = ActivatedPup(_ctx);
            NextRound(); // 활성화 라운드
            NextRound(); // 진행 1
            Assert.AreEqual(1, pup.EvolutionProgress);

            var replica = BattleRandom.FromState(_ctx.Random.CaptureState());
            int expectedRoll = replica.Next(0, 100);
            long before = _ctx.Random.ConsumedCount;
            Assert.IsTrue(_ctx.Evolution.CanEvolve(Pup));
            Assert.AreEqual(before, _ctx.Random.ConsumedCount, "후보·경로 조회는 난수를 쓰지 않는다");
            NextRound();
            Assert.AreEqual(1, _ctx.Random.ConsumedCount - before, "첫 전이에서만 Core RNG 1회");
            Assert.AreEqual(_ctx.Evolution.SelectPath(Pup, expectedRoll), pup.DataId);
            var evolved = Of(Last, BattleEventKind.Evolved).Single();
            Assert.AreEqual(expectedRoll, evolved.AfterValue, "추첨 값 기록");

            string next = pup.DataId == Wolf ? Alpha : RedAlpha;
            before = _ctx.Random.ConsumedCount;
            NextRound();
            NextRound();
            Assert.AreEqual(next, pup.DataId, "추가 2라운드 뒤 우두머리");
            Assert.AreEqual(before, _ctx.Random.ConsumedCount, "단일 경로 전이는 난수를 쓰지 않는다");
            Assert.AreEqual(2, pup.EvolutionStage);
            Assert.IsTrue(pup.HasEvolved);
        }

        [Test]
        public void A08_SelectPath_90_10_Boundaries()
        {
            var c = _ctx.Evolution;
            Assert.AreEqual(100, c.TotalWeight(Pup));
            Assert.AreEqual(Wolf, c.SelectPath(Pup, 0));
            Assert.AreEqual(Wolf, c.SelectPath(Pup, 89));
            Assert.AreEqual(Red, c.SelectPath(Pup, 90));
            Assert.AreEqual(Red, c.SelectPath(Pup, 99));
            Assert.Throws<System.ArgumentOutOfRangeException>(() => c.SelectPath(Pup, 100));
            Assert.Throws<System.ArgumentOutOfRangeException>(() => c.SelectPath(Pup, -1));
            Assert.AreEqual(90, Enumerable.Range(0, 100).Count(r => c.SelectPath(Pup, r) == Wolf), "정확히 90:10");
            Assert.IsFalse(c.CanEvolve(Beast), "최종 단계");
        }

        [Test]
        public void A08_BothBranchesReachable_SameSeedReproducible()
        {
            var seen = new HashSet<string>();
            for (int seed = 1; seed <= 300 && seen.Count < 2; seed++)
            {
                string first = RunPupToFirstTransition(seed, out int roll);
                Assert.AreEqual(first, RunPupToFirstTransition(seed, out int roll2), "같은 시드 재현");
                Assert.AreEqual(roll, roll2);
                Assert.AreEqual(roll < 90 ? Wolf : Red, first);
                seen.Add(first);
            }
            CollectionAssert.AreEquivalent(new[] { Wolf, Red }, seen);
        }

        private static RuntimeMonster ActivatedPup(BattleContext ctx)
        {
            var pup = Ally(ctx, Pup, SlotPosition.Front);
            ctx.Player.CurrentCrystal = 3;
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(InHand(ctx, Seed), pup));
            return pup;
        }

        private static string RunPupToFirstTransition(int seed, out int roll)
        {
            var ctx = NewBattle(seed, out var sink, out _);
            var pup = ActivatedPup(ctx);
            NextRound(ctx);
            NextRound(ctx);
            NextRound(ctx);
            var evolved = sink.Batches.Last().Events.Single(e => e.Kind == BattleEventKind.Evolved);
            roll = evolved.AfterValue.Value;
            return pup.DataId;
        }

        private sealed class RecordingSink : IBattleEventSink
        {
            public readonly List<JudgmentEventBatch> Batches = new List<JudgmentEventBatch>();
            public void OnJudgmentSettled(JudgmentEventBatch batch) => Batches.Add(batch);
        }
    }
}
