using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// FV-01 (#239): 전체 자동 공격이 고른 (공격자, 대상) 목록을 같은 시드의 새 전투에 개별 공격으로 넣으면 사건과 최종 상태가 같다.
    /// 200시드 × 4클래스 × 일반·정예·보스. 시드마다 층·아군 조합·상태·유물을 바꾸고, 두 라운드 동안 적 행동까지 이어서 본다.
    /// </summary>
    [Category("IMP_053")]
    public sealed class Imp053AutoAttackEquivalenceTests
    {
        const int Seeds = 200;

        /// <summary>경계 조건이 실제로 나왔는지 센다. 0이면 표본이 그 조건을 못 본 것이다.</summary>
        sealed class Seen
        {
            internal int Attacks, AttackerDied, TargetDied, Taunt, Reinforced, ExtraAttack, BlockedAlly, SummonRoundAlly, ShieldedTarget, BossBody, BattleEnded, OnceRelic, SecondRound, TrapFired;
        }

        static string[] EncountersOf(OfficialEncounterKind kind) => Enumerable.Range(1, 5).SelectMany(f => Enumerable.Range(1, 9))
            .Select((n, i) => OfficialBattleFixture.Catalog.SlotAt(i / 9 + 1, n).EncounterId).Where(id => !string.IsNullOrEmpty(id)).Distinct()
            .Where(id => OfficialBattleFixture.Catalog.Combat.Encounter(id).Kind == kind).ToArray();

        static BattleScreenSession Prepare(string encounter, string cls, int seed)
        {
            var s = OfficialBattleFixture.Open(encounter, cls, seed);
            var pick = new Random(seed);
            var c = s.Context;
            var cards = OfficialBattleFixture.Catalog.Cards;
            var pool = cards.Ids.Where(id => id.StartsWith("RD15_C_" + cls + "_NM") || id.StartsWith("RD15_C_G")).Where(id => cards.Get(id).Type == CardType.Monster)
                .OrderBy(id => id, StringComparer.Ordinal).ToArray();
            if (pick.Next(2) == 0) c.Relics.Add(RelicIds.NormalThornRing);
            if (pick.Next(3) == 0) c.Relics.Add(RelicIds.BossGraveKey);
            if (pick.Next(3) == 0) c.Relics.Add(RelicIds.NormalAshPouch);
            int allies = 1 + pick.Next(4);
            for (int i = 0; i < allies; i++) Summon(s, pool[pick.Next(pool.Length)]);
            // 자동 공격 중에 발동하는 함정: 아군 사망·적 등장·적 상태 부여 (#389).
            foreach (var trap in new[] { "RD15_C_BEA_TR04", "RD15_C_COM_TR03", "RD15_C_BEA_TR06" })
                if (pick.Next(2) == 0) Summon(s, trap);
            c.Player.Statuses.Apply(StatusType.Shield, 99, c);
            Assert.IsTrue(s.TryEndTurn());
            foreach (var ally in c.Allies.Where(a => !a.IsDead).ToArray())
            {
                if (pick.Next(4) == 0) ally.CurrentHP = 1;
                if (pick.Next(5) == 0) ally.Statuses.Apply(StatusType.Weak, 1, c);
                if (pick.Next(6) == 0) ally.Statuses.Apply(StatusType.Bind, 1, c);
                if (pick.Next(6) == 0) ally.Statuses.Apply(StatusType.Shield, 3, c);
                if (pick.Next(6) == 0) ally.BonusAttacksThisTurn += 1;
            }
            foreach (var enemy in c.Enemies.Where(e => !e.IsDead).ToArray())
            {
                if (pick.Next(3) == 0) enemy.CurrentHP = Math.Min(enemy.CurrentHP, 1 + pick.Next(5));
                if (pick.Next(5) == 0) enemy.Statuses.Apply(StatusType.Shield, 2, c);
                if (pick.Next(6) == 0) enemy.Statuses.Apply(StatusType.Taunt, 1, c);
                if (pick.Next(5) == 0) enemy.Statuses.Apply(StatusType.Vulnerable, 1, c);
            }
            if (pick.Next(3) == 0) Summon(s, pool[pick.Next(pool.Length)]);
            return s;
        }

        static void Summon(BattleScreenSession s, string id)
        {
            if (!s.Context.Player.Deck.AddToHand(s.Context.Cards.Get(id).CreateCard(s.Context.Player.Deck.NextInstanceId(), false))) return;
            s.Context.Player.CurrentCrystal = 9;
            var flow = s.BeginCard(s.Context.Player.Deck.Hand.Last().InstanceId);
            if (flow == null) return;
            if (flow.Step == CardInputStep.Enemy) flow.Pick(s.Context.Enemies.First(e => !e.IsDead).UnitId);
            if (flow.Step == CardInputStep.Confirm) s.TryPlay(flow);
        }

        static string State(BattleScreenSession s)
        {
            var c = s.Context;
            string Units(IEnumerable<RuntimeUnit> units) => string.Join(",", units.Select(u => string.Join(":", u.UnitId, u.CurrentHP, u.IsDead, (u as RuntimeMonster)?.RemainingAttacks ?? 0,
                string.Join("/", Enum.GetValues(typeof(StatusType)).Cast<StatusType>().Select(t => u.Statuses.Stacks(t))))));
            string Cards(IEnumerable<RuntimeCard> cards) => string.Join(",", cards.Select(x => x.InstanceId));
            var deck = c.Player.Deck;
            return string.Join("|", c.Turn, c.State, c.Outcome, c.Random.ConsumedCount, c.Player.CurrentCrystal, Units(new RuntimeUnit[] { c.Player }), Units(c.Allies), Units(c.Enemies),
                c.EnemyReserveQueueCount, Cards(deck.Hand), Cards(deck.DrawPile), Cards(deck.DiscardPile), Cards(deck.ExhaustPile), string.Join(",", c.Traps.Installed.Select(t => t.Card.InstanceId)), string.Join(",", c.Relics.Select(r => r + c.OfficialRelics.IsUsed(r))));
        }

        // 전투 ID는 전투마다 새로 만들므로 비교에서 뺀다.
        static string[] Events(RecordingBattleEventSink sink) => sink.SnapshotBatches().SelectMany(b => b.Events)
            .Select(e => Regex.Replace(string.Join(" ", e.Sequence, e.CauseSequence, e.Kind, e.Source, e.ActorEntityId, e.TargetEntityId, e.DeltaValue, e.AfterValue, e.DetailCode, e.ResolutionReason),
                "BATTLE-[0-9a-f]{32}", "BATTLE")).ToArray();

        [Test]
        public void FV01_AutoAttack_EqualsTheSameManualAttacks(
            [Values("NEC", "ELE", "BEA", "HOL")] string cls, [Values] OfficialEncounterKind kind)
        {
            var encounters = EncountersOf(kind);
            var seen = new Seen();
            for (int seed = 1; seed <= Seeds; seed++)
            {
                string encounter = encounters[seed % encounters.Length], at = cls + " " + encounter + " seed " + seed;
                BattleScreenSession auto = Prepare(encounter, cls, seed), manual = Prepare(encounter, cls, seed);
                Assert.AreEqual(State(auto), State(manual), at);
                RecordingBattleEventSink a = new RecordingBattleEventSink(), m = new RecordingBattleEventSink();
                auto.Context.EventSink = a;
                manual.Context.EventSink = m;
                for (int round = 0; round < 2 && auto.Context.Outcome == BattleOutcome.None; round++)
                {
                    if (round == 1) seen.SecondRound++;
                    int turn = auto.Context.Turn;
                    var plan = RunAuto(auto, seen, out var stop);
                    foreach (var (ally, enemy) in plan) Assert.IsTrue(manual.TryAttack(ally, enemy), at + " " + ally + ">" + enemy);
                    Assert.AreEqual(State(auto), State(manual), at);
                    CollectionAssert.AreEqual(Events(a), Events(m), at);
                    Assert.AreEqual(stop, manual.NextAutoAttack(null).Stop, at + " 멈춘 뒤 남은 공격이 없다");
                    if (auto.Context.Outcome != BattleOutcome.None) { seen.BattleEnded++; break; }
                    Assert.AreEqual((turn, BattleState.PlayerPhase), (auto.Context.Turn, auto.Context.State), at + " 자동 공격은 턴을 끝내지 않는다");
                    Assert.AreEqual(auto.TryEndTurn(), manual.TryEndTurn(), at);
                    Assert.AreEqual(State(auto), State(manual), at + " 적 행동 뒤");
                    CollectionAssert.AreEqual(Events(a), Events(m), at + " 적 행동 뒤");
                }
            }
            TestContext.WriteLine(cls + " " + kind + ": " + string.Join(", ", typeof(Seen).GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Select(f => f.Name + "=" + f.GetValue(seen))));
            var always = new[] { seen.Attacks, seen.AttackerDied, seen.TargetDied, seen.Taunt, seen.ExtraAttack, seen.BlockedAlly, seen.SummonRoundAlly, seen.ShieldedTarget, seen.OnceRelic, seen.SecondRound, seen.TrapFired };
            Assert.IsTrue(always.All(n => n > 0), "경계 조건이 표본에 모두 있어야 한다");
            Assert.Greater(kind == OfficialEncounterKind.Boss ? seen.BossBody : seen.Reinforced, 0);
        }

        static List<(string, string)> RunAuto(BattleScreenSession s, Seen seen, out AutoAttackStop stop)
        {
            var c = s.Context;
            var plan = new List<(string, string)>();
            if (c.Allies.Any(x => !x.IsDead && x.Statuses.Has(StatusType.Bind))) seen.BlockedAlly++;
            if (c.Allies.Any(x => !x.IsDead && x.SpawnRound == c.Turn)) seen.SummonRoundAlly++;
            string previous = null;
            for (int guard = 0; ; guard++)
            {
                Assert.Less(guard, 200);
                var next = s.NextAutoAttack(previous);
                int reserve = c.EnemyReserveQueueCount, traps = c.Traps.Installed.Count;
                bool ring = c.OfficialRelics.IsUsed(RelicIds.NormalThornRing);
                if (next.Stop == AutoAttackStop.None)
                {
                    if (next.Target.Statuses.Has(StatusType.Taunt)) seen.Taunt++;
                    if (next.Target.Shield > 0) seen.ShieldedTarget++;
                    if (next.Target.IsBoss) seen.BossBody++;
                }
                var step = s.StepAutoAttack(previous);
                stop = step.Stop;
                if (stop != AutoAttackStop.None) return plan;
                seen.Attacks++;
                if (step.Attacker.UnitId == previous) seen.ExtraAttack++;
                if (step.Attacker.IsDead) seen.AttackerDied++;
                if (step.Target.IsDead) seen.TargetDied++;
                if (c.EnemyReserveQueueCount < reserve) seen.Reinforced++;
                if (c.Traps.Installed.Count < traps) seen.TrapFired++;
                if (!ring && c.OfficialRelics.IsUsed(RelicIds.NormalThornRing)) seen.OnceRelic++;
                previous = step.Attacker.UnitId;
                plan.Add((step.Attacker.UnitId, step.Target.UnitId));
            }
        }
    }
}
