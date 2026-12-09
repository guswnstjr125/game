using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-016A 최종 계약 보완: 예상 피해·광역 예상 대상(RD06-§9.2·I03), 소환 요청 수 N(RD04-M01·Q12), 반복 조회 불변(T6-25).
    /// 실제 실행·재선택은 IMP-016B.
    /// </summary>
    [Category("Stage1")]
    public class Imp016APreviewTests
    {
        private int _id;

        private BattleContext NewContext(int seed)
        {
            var ctx = new BattleContext(seed) { DataVersion = "RD18-V1.0", Cards = StageOneCards.Create() };
            ctx.Player = new RuntimePlayer("P", 80, new RuntimeDeck(new RuntimeCard[0], ctx.Random));
            ctx.EnemyKits = new EnemyKitCatalog();
            return ctx;
        }

        private RuntimeMonster Ally(BattleContext ctx, SlotPosition pos, int def = 0)
        {
            var m = new RuntimeMonster("A" + (++_id), "NEC_MON_001", 60, 3, def, null, false);
            Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(m, pos, ctx));
            ctx.Queue.Process();
            return m;
        }

        private RuntimeEnemy Enemy(BattleContext ctx, string kitId, SlotPosition pos, params EnemyActionDef[] actions)
        {
            var kits = (EnemyKitCatalog)ctx.EnemyKits;
            if (actions.Length > 0 && kits.Get(kitId) == null) kits.Add(kitId, actions);
            var e = new RuntimeEnemy("E" + (++_id), kitId, 80, 4, 0, false);
            Assert.IsTrue(ctx.Field.PlaceEnemy(e, pos, ctx));
            return e;
        }

        private static string Snapshot(BattleContext ctx, RecordingBattleEventSink sink)
        {
            var units = ctx.Allies.Cast<RuntimeUnit>().Concat(ctx.Enemies).Concat(new RuntimeUnit[] { ctx.Player });
            string u = string.Join(";", units.Select(x => $"{x.UnitId}:{x.CurrentHP}:{x.Shield}:" + string.Join(",",
                new[] { StatusType.Burn, StatusType.Poison, StatusType.Weak, StatusType.Vulnerable, StatusType.Bind, StatusType.Stun }.Select(t => x.Statuses.Stacks(t)))));
            string intents = string.Join("|", ctx.IntentList.Select(i => $"{i.IntentId}:{i.Order}:{i.ActionId}:{i.Category}:{i.State}:{i.TargetId?.Sequence}:{i.Value}"));
            string actions = string.Join("|", ctx.Intents.Select(kv => kv.Key.UnitId + "=" + string.Join(",", kv.Value.Select(a => a.ActionId + a.Value))));
            string kinds = string.Join(",", ctx.Enemies.Select(e => ctx.IntentOf(e).ToString()));
            return $"{ctx.State}/{ctx.Turn}/rng{ctx.Random.ConsumedCount}/seq{ctx.Events.NextEventSequence}/ev{sink.SnapshotBatches().Sum(b => b.Events.Count)}/cr{ctx.Player.CurrentCrystal}/{u}/{intents}/{actions}/{kinds}";
        }

        [Test]
        public void Preview_ExpectedDirectDamage_MatchesExecutedDamage_WithVulnerableAndShieldExcluded()
        {
            var ctx = NewContext(4001);
            Enemy(ctx, "K1", SlotPosition.Front, new EnemyActionDef { ActionId = "HIT", ActionType = "Attack", Value = 4, PenetrationRate = 0.25f });
            ctx.StartPlayerTurn();
            ctx.Player.Statuses.Apply(StatusType.Vulnerable, 2, ctx);
            var intent = ctx.IntentList.Single();
            var hit = ctx.PreviewIntent(intent.IntentId).ExpectedHits.Single();
            Assert.AreEqual(ctx.Player.EntityId, hit.TargetId);
            Assert.Greater(hit.Damage, 0);
            int hp = ctx.Player.CurrentHP;

            ctx.EndPlayerTurn();

            Assert.AreEqual(hit.Damage, hp - ctx.Player.CurrentHP, "예상 피해 = 실제 피해 (기존 피해 계산 재사용)");
        }

        [Test]
        public void Preview_Area_FullAreaIncludesPlayer_ExpectedDamagesMatchExecuted_MonsterAreaExcludesPlayer()
        {
            var ctx = NewContext(4002);
            var a = Ally(ctx, SlotPosition.Front, def: 0);
            var b = Ally(ctx, SlotPosition.Middle, def: 2);
            Enemy(ctx, "K1", SlotPosition.Front, new EnemyActionDef { ActionId = "BOOM", ActionType = "AoE", Value = 6 });
            ctx.StartPlayerTurn();
            a.AttacksConsumedThisTurn = 1; b.AttacksConsumedThisTurn = 1; // 아군 공격·반격이 섞이지 않게
            var intent = ctx.IntentList.Single();
            Assert.AreEqual(IntentScope.FullArea, intent.Scope);
            Assert.IsNull(intent.TargetId);
            var preview = ctx.PreviewIntent(intent.IntentId);
            CollectionAssert.AreEqual(new[] { a.EntityId.Value, b.EntityId.Value, ctx.Player.EntityId.Value }, preview.AreaTargets.ToArray());
            var before = new Dictionary<BattleEntityId, int> { [a.EntityId.Value] = a.CurrentHP, [b.EntityId.Value] = b.CurrentHP, [ctx.Player.EntityId.Value] = ctx.Player.CurrentHP };

            ctx.EndPlayerTurn();

            var after = new Dictionary<BattleEntityId, int> { [a.EntityId.Value] = a.CurrentHP, [b.EntityId.Value] = b.CurrentHP, [ctx.Player.EntityId.Value] = ctx.Player.CurrentHP };
            foreach (var h in preview.ExpectedHits) Assert.AreEqual(h.Damage, before[h.TargetId] - after[h.TargetId]);
            Assert.AreNotEqual(preview.ExpectedHits[0].Damage, preview.ExpectedHits[1].Damage, "DEF 차이가 반영된다");

            var scopeCtx = NewContext(4003);
            var m = Ally(scopeCtx, SlotPosition.Front);
            var hidden = Ally(scopeCtx, SlotPosition.Middle);
            hidden.Flags.Untargetable = true;
            CollectionAssert.AreEqual(new[] { m }, EnemyAi.AreaTargetsOf(scopeCtx, IntentScope.MonsterArea).ToArray());
            CollectionAssert.AreEqual(new RuntimeUnit[] { m, scopeCtx.Player }, EnemyAi.AreaTargetsOf(scopeCtx, IntentScope.FullArea).ToArray());
        }

        [Test]
        public void Summon_RequestIsOnePerAction_MatchesExecution_AndExpectedSummonsFollowCurrentSlots()
        {
            int Run(bool crowded, out EnemyIntent intent, out int expected)
            {
                var ctx = NewContext(4004);
                ((EnemyKitCatalog)ctx.EnemyKits).SetSpawnStats("MINI", 5, 1, 0);
                Enemy(ctx, "KS", SlotPosition.Front, new EnemyActionDef { ActionId = "SM", ActionType = "Summon", SpawnId = "MINI", Value = 0 });
                ctx.StartPlayerTurn();
                intent = ctx.IntentList.Single();
                if (crowded) // 예고 뒤 빈 칸이 사라진 현재 상태 (실행 시점 K, RD04-M01)
                {
                    Enemy(ctx, "F1", SlotPosition.Middle); Enemy(ctx, "F2", SlotPosition.Back);
                    Assert.IsTrue(ctx.Field.PlaceEnemy(new RuntimeEnemy("F3", "F3", 80, 4, 0, false), null, ctx));
                }
                expected = ctx.PreviewIntent(intent.IntentId).ExpectedSummons;
                int count = ctx.Enemies.Count;
                ctx.EndPlayerTurn();
                return ctx.Enemies.Count - count;
            }

            int summoned = Run(false, out var open, out int expectedOpen);
            Assert.AreEqual(EnemyAi.SummonRequestPerAction, open.SummonCount);
            Assert.AreEqual(1, open.SummonCount);
            Assert.AreEqual(expectedOpen, summoned, "예상 성공 수 = 실제 소환 수");
            Assert.AreEqual(1, summoned);

            int none = Run(true, out _, out int expectedFull);
            Assert.AreEqual(0, expectedFull, "빈 칸이 없으면 예상 0 (RD04-Q12, 이월 없음)");
            Assert.AreEqual(0, none);
        }

        [Test]
        public void T6_25_HundredQueries_DoNotChangeRngEventsStateOrIntents_NorLaterRounds()
        {
            string Run(bool query)
            {
                _id = 0;
                var ctx = NewContext(4005);
                var sink = new RecordingBattleEventSink();
                ctx.EventSink = sink;
                Ally(ctx, SlotPosition.Front);
                Ally(ctx, SlotPosition.Middle, def: 1);
                Enemy(ctx, "KA", SlotPosition.Front,
                    new EnemyActionDef { ActionId = "R", ActionType = "Attack", Value = 3, Target = "Random" },
                    new EnemyActionDef { ActionId = "L", ActionType = "Attack", Value = 2, Target = "LowestHp", Chance = 0.5 });
                Enemy(ctx, "KB", SlotPosition.Middle, new EnemyActionDef { ActionId = "BOOM", ActionType = "AoE", Value = 2 });
                Enemy(ctx, "KC", SlotPosition.Back, new EnemyActionDef { ActionId = "PS", ActionType = "Attack+Status", Value = 1, Status = "Poison", Duration = 2 });
                var log = new List<string>();
                for (int r = 0; r < 3; r++)
                {
                    ctx.StartPlayerTurn();
                    string before = Snapshot(ctx, sink);
                    if (query)
                    {
                        for (int i = 0; i < 100; i++)
                        {
                            foreach (var intent in ctx.IntentList) { _ = ctx.PreviewIntent(intent.IntentId); }
                            _ = ctx.Intents; _ = ctx.IntentList;
                            foreach (var e in ctx.Enemies) _ = ctx.IntentOf(e);
                        }
                        Assert.AreEqual(before, Snapshot(ctx, sink), $"라운드 {r + 1}: 100회 조회 뒤 불변");
                    }
                    log.Add(before);
                    ctx.EndPlayerTurn();
                }
                log.Add(Snapshot(ctx, sink));
                return string.Join("##", log);
            }

            Assert.AreEqual(Run(false), Run(true), "조회 여부와 무관하게 이후 라운드(난수·패턴·사건)가 동일");
        }
    }
}
