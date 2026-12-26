using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>IMP-052B (#238) 전투 정보·예고·대기 적 수가 Core 조회와 같다 (RC-UI12·RC-UI13).</summary>
    [Category("IMP_052B")]
    public sealed class Imp052bBattleInfoTests
    {
        static BattleScreenSession Open(string id, string classId = "NEC") => OfficialBattleFixture.Open(id, classId);

        static void Kill(BattleScreenSession s, params RuntimeEnemy[] enemies)
        {
            void Hit() => s.Context.Queue.EnqueueMain(new DamageGroupAction(enemies.Select(e => new DamageGroupHit
                { Source = s.Context.Player, Target = e, BaseDamage = 999, Multiplier = 1, IgnoreDefense = true, IgnoreShield = true, EventSource = BattleEventSource.Skill })));
            if (s.Context.Events.HasActiveJu) Hit();
            else s.Context.ExecuteJudgment(new JudgmentInputRecord("Kill"), _ => Hit());
        }

        [Test]
        public void Intent_MatchesTheCorePreview_AndUsesNoRandom()
        {
            var s = Open("ENC.F1.N1");
            var enemy = s.Context.Enemies[0];
            var core = s.Context.IntentList.Single(i => i.ActorId.Equals(enemy.EntityId));
            var hit = s.Context.PreviewIntent(core.IntentId).ExpectedHits.Single();
            var rng = s.Context.Random.ConsumedCount;
            var snap = s.Capture();
            var view = snap.Enemies[0].IntentInfo;
            Assert.AreEqual(IntentAction.Attack, view.Action);
            Assert.AreEqual((hit.Damage, core.RepeatCount), (view.Damage, view.Repeat));
            Assert.IsTrue(view.TargetsPlayer, "아군이 없으면 플레이어");
            Assert.AreEqual(hit.Damage * core.RepeatCount, snap.IncomingDamage);
            Assert.IsTrue(view.CanChange);
            Assert.IsFalse(view.Blocked);
            Assert.AreEqual(rng, s.Context.Random.ConsumedCount);
        }

        [Test]
        public void Intent_IsRecalculated_WhenStatusesChange()
        {
            var s = Open("ENC.F1.N1");
            var enemy = s.Context.Enemies[0];
            int before = s.Capture().Enemies[0].IntentInfo.Damage;
            enemy.Statuses.Apply(StatusType.Weak, 1, s.Context);
            Assert.Less(s.Capture().Enemies[0].IntentInfo.Damage, before);
            enemy.Statuses.Apply(StatusType.Bind, 1, s.Context);
            var snap = s.Capture();
            Assert.IsTrue(snap.Enemies[0].IntentInfo.Blocked);
            Assert.AreEqual(0, snap.IncomingDamage, "막힐 행동은 받을 피해에 넣지 않는다");
        }

        /// <summary>예고한 대상이 무효가 되면 새 대상은 실행 직전에 정해진다. 그때까지 피해는 0이 아니라 알 수 없음이다 (RD-20 §9.1 P2-5).</summary>
        [Test]
        public void Intent_DamageIsUnknown_NotZero_WhenTheTargetWillChange([Values(true, false)] bool byTaunt)
        {
            var s = Open("ENC.F1.N1");
            Survive(s);
            Assert.IsTrue(s.TrySummon(OfficialBattleFixture.Give(s, "RD15_C_NEC_NM01").InstanceId, SlotPosition.Front));
            EndTurn(s);
            var before = s.Capture().Enemies[0].IntentInfo;
            Assert.AreEqual((true, false, s.Context.Allies[0].UnitId), (before.DamageKnown, before.WillRetarget, before.TargetUnitId));
            if (byTaunt) Assert.IsTrue(s.TrySummon(OfficialBattleFixture.Give(s, "RD15_C_G09").InstanceId, SlotPosition.Middle));
            else s.Context.ExecuteJudgment(new JudgmentInputRecord("Kill"), c => c.Queue.EnqueueMain(new DamageGroupAction(new[] { new DamageGroupHit
                { Source = c.Player, Target = c.Allies[0], BaseDamage = 999, Multiplier = 1, IgnoreDefense = true, IgnoreShield = true, EventSource = BattleEventSource.Skill } })));
            var after = s.Capture().Enemies[0].IntentInfo;
            Assert.AreEqual((IntentAction.Attack, true, false), (after.Action, after.WillRetarget, after.DamageKnown));
        }

        // ===== 받을 피해 합계와 전투당 1회 피해 감소 (묘지 열쇠 RD17-B01, FIX-01 D05) =====

        static IEnumerable<string> Encounters() => Enumerable.Range(1, 5).SelectMany(f => Enumerable.Range(1, 9).Select(n => OfficialBattleFixture.Catalog.SlotAt(f, n).EncounterId))
            .Where(id => !string.IsNullOrEmpty(id)).Distinct();

        static BattleScreenSession OpenWithKey(string encounter)
        {
            var s = Open(encounter);
            s.Context.Relics.Add(RelicIds.BossGraveKey);
            return s;
        }

        /// <summary>적 턴을 실제로 돌려 플레이어에게 들어간 공식 피해의 합.</summary>
        static int ActualIncoming(BattleScreenSession s)
        {
            int total = 0;
            var player = s.Context.Player;
            var sink = new RecordingBattleEventSink();
            s.Context.EventSink = sink;
            Assert.IsTrue(s.TryEndTurn());
            foreach (var e in sink.SnapshotBatches().SelectMany(b => b.Events))
                if (e.Kind == BattleEventKind.DamageApplied && e.Source != BattleEventSource.StatusTick && player.EntityId.Equals(e.TargetEntityId)) total -= e.DeltaValue ?? 0;
            return total;
        }

        [TestCase("ENC.F1.N1", 1)]
        [TestCase("ENC.F1.N3", 2)]
        [TestCase("ENC.F2.N3", 2)]
        public void Incoming_SubtractsTheOncePerBattleReductionOnce_AndEqualsTheRealDamage(string encounter, int atLeast)
        {
            var s = OpenWithKey(encounter);
            var snap = s.Capture();
            var attackers = snap.Enemies.Where(e => e.IntentInfo?.PlayerDamage > 0).ToArray();
            Assert.GreaterOrEqual(attackers.Length, atLeast);
            Assert.AreEqual(snap.IncomingDamage, ActualIncoming(s));
        }

        /// <summary>공식 인카운터 전부를 실제로 돌려 합계와 비교한다. 먼저 맞은 공격이 상태를 바꾸는 라운드는 현재 상태 기준 예고라 다를 수 있어 뺀다.</summary>
        [Test]
        public void Incoming_EqualsTheRealDamage_InEveryOfficialEncounter()
        {
            int compared = 0, reduced = 0;
            foreach (var id in Encounters())
                for (int round = 0; round < 3; round++)
                {
                    var s = OpenWithKey(id);
                    for (int i = 0; i < round; i++) EndTurn(s);
                    if (round > 0) s.Context.OfficialRelics.B01Used = false;
                    string before = string.Join(",", Enum.GetValues(typeof(StatusType)).Cast<StatusType>().Where(t => t != StatusType.Shield).Select(t => s.Context.Player.Statuses.Stacks(t)));
                    var snap = s.Capture();
                    int each = snap.Enemies.Append(snap.Boss).Sum(e => e?.IntentInfo?.PlayerDamage ?? 0);
                    var hits = ActualIncoming(s);
                    string after = string.Join(",", Enum.GetValues(typeof(StatusType)).Cast<StatusType>().Where(t => t != StatusType.Shield).Select(t => s.Context.Player.Statuses.Stacks(t)));
                    if (before != after) continue;
                    compared++;
                    if (each != snap.IncomingDamage) reduced++;
                    Assert.AreEqual(hits, snap.IncomingDamage, id + " 라운드 " + (round + 1));
                }
            TestContext.WriteLine("compared " + compared + " reduced " + reduced);
            Assert.Greater(compared, 40);
            Assert.Greater(reduced, 15);
        }

        /// <summary>QA에서 본 사례: 화면은 3을 알렸는데 실제로 4가 들어왔다 (적마다 1씩 두 번 뺐다).</summary>
        [Test]
        public void Incoming_ReproducesTheQaCase_ThreeShownFourTaken()
        {
            var s = OpenWithKey("ENC.F1.N3");
            s.Context.Enemies[1].Attack.BaseValue += 1;
            var snap = s.Capture();
            Assert.AreEqual(3, snap.Enemies.Sum(e => e?.IntentInfo?.PlayerDamage ?? 0), "적마다 따로 본 예고는 그대로다");
            Assert.AreEqual(4, snap.IncomingDamage);
            Assert.AreEqual(4, ActualIncoming(s));
        }

        [Test]
        public void Incoming_WithoutTheReduction_IsThePlainSum([Values(false, true)] bool alreadyUsed)
        {
            var s = alreadyUsed ? OpenWithKey("ENC.F1.N3") : Open("ENC.F1.N3");
            if (alreadyUsed) s.Context.OfficialRelics.B01Used = true;
            var snap = s.Capture();
            Assert.AreEqual(snap.Enemies.Sum(e => e?.IntentInfo?.PlayerDamage ?? 0), snap.IncomingDamage);
            Assert.AreEqual(snap.IncomingDamage, ActualIncoming(s));
        }

        /// <summary>먼저 행동할 적이 막히면 감소는 다음 적의 공격에 들어간다. 보호막은 감소 뒤에 막으므로 합계를 바꾸지 않는다.</summary>
        [Test]
        public void Incoming_GivesTheReductionToTheFirstHitThatLands([Values(0, 1)] int blocked, [Values(0, 50)] int shield)
        {
            var s = OpenWithKey("ENC.F1.N3");
            var order = s.Context.Enemies.OrderBy(e => e.EntityId.Value.Sequence).ToArray();
            order[0].Attack.BaseValue = 5;
            order[1].Attack.BaseValue = 9;
            if (shield > 0) s.Context.Player.Statuses.Apply(StatusType.Shield, shield, s.Context);
            order[blocked].Statuses.Apply(StatusType.Stun, 1, s.Context);
            Assert.AreEqual(blocked == 0 ? 8 : 4, s.Capture().IncomingDamage);
            int hp = s.Context.Player.CurrentHP;
            Assert.IsTrue(s.TryEndTurn());
            Assert.AreEqual(shield > 0 ? 0 : blocked == 0 ? 8 : 4, hp - s.Context.Player.CurrentHP);
        }

        /// <summary>아군이 먼저 맞으면 그 피해가 1회를 쓴다. 대상이 바뀔 예고도 누군가를 때리므로 마찬가지다.</summary>
        [Test]
        public void Incoming_CountsTheReductionAsSpent_WhenAnAllyIsHitFirst([Values(false, true)] bool retarget)
        {
            var s = OpenWithKey("ENC.F1.N3");
            Survive(s);
            foreach (var slot in new[] { SlotPosition.Front, SlotPosition.Middle })
                Assert.IsTrue(s.TrySummon(OfficialBattleFixture.Give(s, "RD15_C_NEC_NM01").InstanceId, slot));
            var ally = s.Context.Allies[0];
            foreach (var enemy in s.Context.Enemies) enemy.Statuses.Apply(StatusType.Stun, 1, s.Context);
            EndTurn(s);
            s.Context.OfficialRelics.B01Used = false;
            var entries = s.Context.IntentEntries.ToArray();
            Assert.AreEqual(2, entries.Length);
            Assert.IsTrue(entries.All(e => ally.EntityId.Equals(e.Intent.TargetId)), "먼저 나온 아군을 노린다");
            Aim(entries[1], s.Context.Player);
            entries[1].Enemy.Attack.BaseValue = 7;
            if (retarget) s.Context.ExecuteJudgment(new JudgmentInputRecord("Kill"), c => c.Queue.EnqueueMain(new DamageGroupAction(new[] { new DamageGroupHit
                { Source = c.Player, Target = ally, BaseDamage = 999, Multiplier = 1, IgnoreDefense = true, IgnoreShield = true, EventSource = BattleEventSource.Skill } })));
            var infos = s.Capture();
            Assert.AreEqual(retarget, infos.Enemies.First(e => e?.UnitId == entries[0].Enemy.UnitId).IntentInfo.WillRetarget);
            Assert.AreEqual(7, infos.IncomingDamage);
            Assert.AreEqual(7, ActualIncoming(s));
        }

        /// <summary>예고 대상을 정하는 규칙은 여기서 시험하지 않으므로 확정된 예고의 대상만 바꾼다.</summary>
        static void Aim(BattleContext.IntentEntry entry, RuntimeUnit target)
        {
            var i = entry.Intent;
            entry.Intent = new EnemyIntent(i.IntentId, i.Round, i.Order, i.ActorId, i.ActionId, i.Category, i.State, target.EntityId, i.Value, i.PenetrationRate, i.Scope,
                i.StatusKind, i.StatusStacks, i.SecondaryStatusKind, i.SecondaryStatusStacks, i.SummonCount, i.RepeatCount, i.RepeatIndex);
        }

        [Test]
        public void Incoming_Query_ChangesNothing()
        {
            var s = OpenWithKey("ENC.F2.N3");
            var sink = new RecordingBattleEventSink();
            s.Context.EventSink = sink;
            string State() => string.Join("|", s.Context.Random.ConsumedCount, s.Context.Player.CurrentHP, s.Context.Player.Shield, s.Context.OfficialRelics.B01Used, s.Context.OfficialRelics.PendingB01,
                s.Context.Events.NextEventSequence, s.Context.Queue.TotalEnqueued, string.Join(",", s.Context.Enemies.Select(e => e.CurrentHP)), string.Join(",", s.Context.Player.Deck.Hand.Select(c => c.InstanceId)));
            string before = State();
            int first = s.Context.PreviewIncomingDamage();
            for (int i = 0; i < 20; i++) Assert.AreEqual(first, s.Capture().IncomingDamage);
            Assert.AreEqual(before, State());
            Assert.IsEmpty(sink.SnapshotBatches());
        }

        [Test]
        public void Boss_ShowsStepPhaseAndLimits()
        {
            foreach (var (id, summons, areas, phases) in new[] { ("ENC.F1.B1", 1, 0, 1), ("ENC.F2.B1", 1, 0, 1), ("ENC.F3.B1", 1, 0, 1), ("ENC.F4.B1", 1, 0, 1), ("ENC.F5.B1", 1, 1, 2) })
            {
                var boss = Open(id).Capture().Boss.BossInfo;
                Assert.AreEqual((1, 1, phases), (boss.Step, boss.Phase, boss.PhaseCount), id);
                Assert.AreEqual((summons, summons), (boss.SummonsLeft, boss.SummonLimit), id);
                Assert.AreEqual((areas, areas), (boss.AreasLeft, boss.AreaLimit), id);
                Assert.AreEqual(phases == 2 ? 25 : 0, boss.PhaseHp, id);
            }
        }

        /// <summary>4층 보스 3단계의 처형 예고: 현재 HP × 2 ≤ 최대 HP일 때만 위험하고, 벗어나면 일반 공격 예상으로 돌아온다 (RD-20 §9.2).</summary>
        [Test]
        public void FourthBoss_ExecutionRisk_FollowsTheTargetsHp()
        {
            var s = Open("ENC.F4.B1");
            Survive(s);
            Assert.IsTrue(s.TrySummon(OfficialBattleFixture.Give(s, "RD15_C_NEC_NM01").InstanceId, SlotPosition.Front));
            for (int guard = 0; s.Capture().Boss.IntentInfo.Action != IntentAction.Execution; guard++)
            {
                Assert.Less(guard, 3, "3단계에 처형 예고가 나온다");
                foreach (var ally in s.Context.Allies.Where(a => a != null && !a.IsDead)) ally.Statuses.Apply(StatusType.Shield, 99, s.Context);
                EndTurn(s);
            }
            Assert.AreEqual(3, s.Capture().Boss.BossInfo.Step);
            var target = s.Context.Allies.Single(a => a.UnitId == s.Capture().Boss.IntentInfo.TargetUnitId);
            int half = (int)target.MaxHP.FinalValue / 2;
            target.Statuses.Apply(StatusType.Shield, 5, s.Context);
            target.CurrentHP = half + 1;
            var safe = s.Capture().Boss.IntentInfo;
            target.CurrentHP = half;
            var risk = s.Capture().Boss.IntentInfo;
            Assert.AreEqual((false, true), (safe.ExecuteRisk, risk.ExecuteRisk));
            Assert.AreEqual(half, risk.Damage, "보호막과 방어를 무시하고 남은 HP만큼");
            Assert.AreNotEqual(half + 1, safe.Damage, "조건을 벗어나면 일반 공격 예상");
            target.CurrentHP = half + 1;
            Assert.IsFalse(s.Capture().Boss.IntentInfo.ExecuteRisk, "위험 표시는 처형을 예약하지 않는다");
        }

        [Test]
        public void FifthBoss_AreaLimitRenews_WhenThePhaseChanges()
        {
            var s = Open("ENC.F5.B1");
            Survive(s);
            while (s.Capture().Boss.BossInfo.Step < 4) EndTurn(s);
            var snap = s.Capture();
            Assert.AreEqual(IntentAction.Area, snap.Boss.IntentInfo.Action);
            Assert.AreEqual((1, 1), (snap.Boss.BossInfo.AreasLeft, snap.Boss.BossInfo.AreaLimit), "예고만으로는 쓰지 않는다");
            EndTurn(s);
            Assert.AreEqual(0, s.Capture().Boss.BossInfo.AreasLeft);
        }

        [Test]
        public void DefensiveMinion_BlocksDirectAttacksOnTheBoss()
        {
            var s = Open("ENC.F1.B1");
            Assert.AreEqual(s.Context.Enemies.Any(e => !e.IsBoss && e.Statuses.Has(StatusType.Taunt)), s.Capture().Boss.BossInfo.DirectAttackBlocked);
            Assert.IsTrue(s.Capture().Boss.BossInfo.DirectAttackBlocked);
        }

        [Test]
        public void QueueCount_FollowsTheCoreQueue_AndEachReinforcementCarriesTheRemainder()
        {
            var s = Open("ENC.F2.N3");
            Assert.AreEqual(2, s.Capture().QueuedEnemyCount);
            var recorded = Watch(s, () => Kill(s, s.Context.Enemies.ToArray()));
            CollectionAssert.AreEqual(new int?[] { 1, 0 }, recorded.Where(e => e.DetailCode.StartsWith("Reinforce:")).Select(e => e.RemainingReserve));
            Assert.AreEqual(0, s.Capture().QueuedEnemyCount);
        }

        [Test]
        public void QueueCount_IsOneForElites_ZeroWhenEmpty_AndAbsentForBosses()
        {
            Assert.AreEqual(Open("ENC.F1.E1").Context.EnemyReserveQueueCount, Open("ENC.F1.E1").Capture().QueuedEnemyCount);
            Assert.AreEqual(0, Open("ENC.F1.N2").Capture().QueuedEnemyCount);
            foreach (int f in new[] { 1, 2, 3, 4, 5 }) Assert.IsNull(Open("ENC.F" + f + ".B1").Capture().QueuedEnemyCount);
        }

        [Test]
        public void NewlyArrivedEnemy_WaitsForTheNextRound()
        {
            var s = Open("ENC.F2.N3");
            Kill(s, s.Context.Enemies[0]);
            var arrived = s.Capture().Enemies.First(e => e.Occupied && e.IntentInfo.Action == IntentAction.Waiting);
            Assert.AreEqual(0, arrived.IntentInfo.Damage);
        }

        [Test]
        public void MinionSummon_RecordsRequestedActualAndReason()
        {
            foreach (var (free, requested, actual) in new[] { (3, 1, 1), (0, 1, 0), (2, 3, 2) })
            {
                var s = Open("ENC.F3.B1");
                var runtime = s.Context.OfficialCombat;
                while (s.Context.Field.FreeUnreservedEnemySlotCount > free)
                    Assert.IsTrue(s.Context.TrySummonEnemy(null, runtime.CreateEnemy("RD16-N31")));
                var result = Watch(s, () => runtime.SummonMinions(s.Context, s.Context.Field.Boss, "RD16-N31", requested, 1))
                    .Single(e => e.Kind == BattleEventKind.EnemySummonResolved);
                Assert.AreEqual(((int?)requested, (int?)actual), (result.DeltaValue, result.AfterValue));
                Assert.AreEqual(actual < requested ? "NoEmptySlot" : null, result.ResolutionReason);
                Assert.AreEqual(0, s.Context.EnemyReserveQueueCount, "버린 소환은 대기열로 가지 않는다");
                Assert.AreEqual(1, runtime.SummonAttemptsOf(s.Context.Field.Boss), "한 마리도 못 나와도 횟수를 쓴다");
            }
        }

        [Test]
        public void Allies_ShowWhetherTheyCanAttack()
        {
            var s = Open("ENC.F1.N1");
            var card = OfficialBattleFixture.Give(s, "RD15_C_NEC_NM01");
            Assert.IsTrue(s.TrySummon(card.InstanceId, SlotPosition.Front));
            Assert.AreEqual(AttackReadiness.Waiting, s.Capture().Allies[0].Readiness);
            EndTurn(s);
            Assert.IsTrue(s.Capture().Allies[0].Occupied, "아군이 살아 있어야 다음 라운드의 공격 가능 표시를 볼 수 있다");
            Assert.AreEqual((AttackReadiness.Ready, 1), (s.Capture().Allies[0].Readiness, s.Capture().Allies[0].AttacksLeft));
            s.Context.Allies[0].Statuses.Apply(StatusType.Stun, 1, s.Context);
            Assert.AreEqual(AttackReadiness.Blocked, s.Capture().Allies[0].Readiness);
        }

        /// <summary>도발은 적이든 아군이든 공식 문구로 보이고, 있고 없음뿐이라 수치가 없다 (RD-20 §6.2).</summary>
        [Test]
        public void Taunt_IsShownByTheOfficialKeyword_ForEnemiesAndAllies()
        {
            var s = Open("ENC.F1.B1");
            var shield = s.Context.Enemies.Single(e => e.Statuses.Has(StatusType.Taunt));
            var card = OfficialBattleFixture.Give(s, "RD15_C_G09");
            Assert.IsTrue(s.Context.Cards.Get(card.CardId).DefensiveTaunt);
            Assert.IsTrue(s.TrySummon(card.InstanceId, SlotPosition.Front));
            var snap = s.Capture();
            foreach (var slot in new[] { snap.Enemies.Single(e => e.UnitId == shield.UnitId), snap.Allies[0] })
            {
                var taunt = slot.Statuses.Single();
                Assert.AreEqual((StatusView.TauntTextKey, (string)null, 0), (taunt.TextKey, taunt.OfficialId, taunt.Amount));
            }
            Assert.IsEmpty(snap.Boss.Statuses);
        }

        [Test]
        public void RelicsAndBuffs_AreInTheSnapshot()
        {
            var s = Open("ENC.F1.N1");
            var snap = s.Capture();
            Assert.IsNotEmpty(snap.Relics, "시작 유물");
            Assert.IsTrue(snap.Relics.All(r => !string.IsNullOrEmpty(r.RelicId)));
            Assert.NotNull(snap.NodeBuffs);
            Assert.NotNull(snap.FloorDebuffs);
        }

        static void Survive(BattleScreenSession s) => s.Context.Player.Statuses.Apply(StatusType.Shield, 99, s.Context);

        static void EndTurn(BattleScreenSession s)
        {
            Survive(s);
            Assert.IsTrue(s.TryEndTurn());
        }

        /// <summary>한 판정 안에서 실행하고 그 판정의 사건을 돌려준다.</summary>
        static List<BattleEventRecord> Watch(BattleScreenSession s, Action action) => s.Context.ExecuteJudgment(new JudgmentInputRecord("Test"), _ => action()).Events.ToList();
    }
}
