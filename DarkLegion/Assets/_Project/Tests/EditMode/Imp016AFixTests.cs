using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-016A PM 결함 수정 (FIX-016A-01~03). 무작위 대상 규칙(RD06-A02·§13.1), 예고 읽기 전용(RD06-I01·I02),
    /// 예고 값(RD06-§9.1~9.2). 실행·재선택·예고 실행 상태 갱신은 IMP-016B.
    /// </summary>
    [Category("Stage1")]
    public class Imp016AFixTests
    {
        private BattleContext _ctx;
        private EnemyKitCatalog _kits;
        private int _id;

        private static EnemyActionDef Atk(string id = "HIT", string target = null, int repeat = 1, float pen = 0f) =>
            new EnemyActionDef { ActionId = id, ActionType = "Attack", Value = 4, Target = target, RepeatCount = repeat, PenetrationRate = pen };

        [SetUp]
        public void SetUp() => _ctx = NewContext(3016);

        private BattleContext NewContext(int seed)
        {
            var ctx = new BattleContext(seed) { DataVersion = "RD18-V1.0", Cards = StageOneCards.Create() };
            ctx.Player = new RuntimePlayer("P", 80, new RuntimeDeck(new RuntimeCard[0], ctx.Random));
            _kits = new EnemyKitCatalog();
            ctx.EnemyKits = _kits;
            return ctx;
        }

        private RuntimeMonster Ally(BattleContext ctx, SlotPosition pos, int hp = 40, int maxHp = 0)
        {
            var m = new RuntimeMonster("A" + (++_id), "NEC_MON_001", maxHp > 0 ? maxHp : hp, 3, 0, null, false);
            Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(m, pos, ctx));
            ctx.Queue.Process();
            if (maxHp > 0) m.CurrentHP = hp;
            return m;
        }

        private RuntimeEnemy Enemy(BattleContext ctx, string kitId, SlotPosition pos, params EnemyActionDef[] actions)
        {
            var kits = (EnemyKitCatalog)ctx.EnemyKits;
            if (kits.Get(kitId) == null) kits.Add(kitId, actions);
            var e = new RuntimeEnemy("E" + (++_id), kitId, 60, 4, 0, false);
            Assert.IsTrue(ctx.Field.PlaceEnemy(e, pos, ctx));
            return e;
        }

        private static long Fix(BattleContext ctx)
        {
            long before = ctx.Random.ConsumedCount;
            ctx.StartPlayerTurn();
            return ctx.Random.ConsumedCount - before;
        }

        // ---------- FIX-016A-01 무작위 대상 규칙 ----------

        [Test]
        public void FIX01_Random_UsesExactlyOneCoreDrawAtFixation_ChoosesAmongAllFilteredCandidates_QueriesDoNotDraw()
        {
            long baseline;
            {
                var control = NewContext(3016);
                Ally(control, SlotPosition.Front); Ally(control, SlotPosition.Middle);
                Enemy(control, "K1", SlotPosition.Front, Atk());
                baseline = Fix(control);
            }
            Ally(_ctx, SlotPosition.Front); Ally(_ctx, SlotPosition.Middle);
            Enemy(_ctx, "K1", SlotPosition.Front, Atk("R", "Random"));

            long used = Fix(_ctx);

            Assert.AreEqual(baseline + 1, used, "무작위 규칙은 Core 난수를 정확히 1회 쓴다");
            var candidates = new[] { _ctx.Allies[0].EntityId, _ctx.Allies[1].EntityId, _ctx.Player.EntityId };
            CollectionAssert.Contains(candidates, _ctx.IntentList.Single().TargetId);
            long after = _ctx.Random.ConsumedCount;
            for (int i = 0; i < 4; i++) { _ = _ctx.IntentList; _ = _ctx.Intents; _ = _ctx.PreviewIntent(1); }
            Assert.AreEqual(after, _ctx.Random.ConsumedCount, "확정 뒤 조회는 난수를 쓰지 않는다");
        }

        [Test]
        public void FIX01_Random_CoversAllCandidatesAcrossSeeds_AndNeverLeavesCandidateSet()
        {
            var seen = new HashSet<int>();
            for (int seed = 1; seed <= 60; seed++)
            {
                var ctx = NewContext(seed);
                var a = Ally(ctx, SlotPosition.Front); var b = Ally(ctx, SlotPosition.Middle);
                Enemy(ctx, "K1", SlotPosition.Front, Atk("R", "Random"));
                ctx.StartPlayerTurn();
                var t = ctx.IntentList.Single().TargetId.Value;
                Assert.IsTrue(t.Equals(a.EntityId.Value) || t.Equals(b.EntityId.Value) || t.Equals(ctx.Player.EntityId.Value));
                seen.Add(t.Sequence);
            }
            Assert.AreEqual(3, seen.Count, "아군 둘과 플레이어가 모두 후보");
        }

        [Test]
        public void FIX01_Random_RespectsTauntAndBossBodyRestriction()
        {
            var plain = Ally(_ctx, SlotPosition.Front);
            var taunt = Ally(_ctx, SlotPosition.Back);
            taunt.Statuses.Apply(StatusType.Taunt, 1, _ctx);
            Enemy(_ctx, "K1", SlotPosition.Front, Atk("R", "Random"));
            _ctx.StartPlayerTurn();
            Assert.AreEqual(taunt.EntityId, _ctx.IntentList.Single().TargetId, "도발이 있으면 도발 후보 전체에서만");
            Assert.AreNotEqual(plain.EntityId, _ctx.IntentList.Single().TargetId);

            for (int seed = 1; seed <= 40; seed++)
            {
                var ctx = NewContext(seed);
                var ally = Ally(ctx, SlotPosition.Front);
                var boss = new RuntimeEnemy("B", "KB", 80, 8, 0, true);
                _kits.Add("KB", Atk("BR", "Random"));
                Assert.IsTrue(ctx.Field.PlaceBoss(boss, ctx));
                ctx.StartPlayerTurn();
                Assert.AreEqual(ally.EntityId, ctx.IntentList.Single().TargetId, "보스 본체 기본 공격은 살아 있는 아군이 있으면 플레이어 제외");
            }
        }

        [Test]
        public void FIX01_Random_NoCandidate_IsNoTarget_WithoutDraw()
        {
            long Run(string rule)
            {
                var ctx = NewContext(3016);
                var ally = Ally(ctx, SlotPosition.Front);
                ally.Flags.Untargetable = true;
                var boss = new RuntimeEnemy("B", "KB", 80, 8, 0, true);
                _kits.Add("KB", Atk("BR", rule));
                Assert.IsTrue(ctx.Field.PlaceBoss(boss, ctx));
                long used = Fix(ctx);
                Assert.IsNull(ctx.IntentList.Single().TargetId);
                return used;
            }
            Assert.AreEqual(Run(null), Run("Random"), "후보가 없으면 난수를 쓰지 않는다");
        }

        [Test]
        public void FIX01_T6_26_SameSeedSameInput_SameIntentsEventsAndRngWithRandomRule()
        {
            string Run(int seed, out long consumed)
            {
                var ctx = NewContext(seed);
                var sink = new RecordingBattleEventSink();
                ctx.EventSink = sink;
                Ally(ctx, SlotPosition.Front); Ally(ctx, SlotPosition.Middle);
                Enemy(ctx, "KR", SlotPosition.Front, Atk("R", "Random"));
                Enemy(ctx, "KL", SlotPosition.Middle, Atk("L", "LowestHp"));
                var parts = new List<string>();
                for (int r = 0; r < 3; r++)
                {
                    ctx.StartPlayerTurn();
                    parts.Add(string.Join("|", ctx.IntentList.Select(i => $"{i.IntentId}:{i.Order}:{i.ActionId}:{i.TargetId?.Sequence}")));
                    ctx.EndPlayerTurn();
                }
                consumed = ctx.Random.ConsumedCount;
                var events = sink.SnapshotBatches().SelectMany(b => b.Events)
                    .Select(e => $"{e.Kind}:{e.ActorEntityId?.Sequence}:{e.TargetEntityId?.Sequence}:{e.DetailCode}");
                return string.Join("/", parts) + "##" + string.Join(";", events);
            }

            string a = Run(91, out long ca);
            string b = Run(91, out long cb);
            Assert.AreEqual(a, b, "예고·목록·사건 동일");
            Assert.AreEqual(ca, cb, "RNG 소비 동일");
        }

        // ---------- FIX-016A-02 읽기 전용 ----------

        [Test]
        public void FIX02_MutatingReturnedActionDefinition_DoesNotChangeIntentOriginalOrActualPlan()
        {
            (int hp, string snapshot) Play(bool tamper)
            {
                var ctx = NewContext(3017);
                var def = Atk("SAFE", "PlayerDirect");
                var e = Enemy(ctx, "K1", SlotPosition.Front, def);
                ctx.StartPlayerTurn();
                string before = string.Join("|", ctx.IntentList.Select(i => $"{i.ActionId}:{i.Value}:{i.Category}"));
                if (tamper)
                {
                    var returned = ctx.Intents[e].Single();
                    returned.Value = 999; returned.ActionId = "HACKED"; returned.ActionType = "AoE"; returned.Target = "Random";
                    Assert.AreEqual(4, def.Value, "원본 정의 불변");
                    Assert.AreEqual("SAFE", def.ActionId);
                    Assert.AreEqual(4, ctx.Intents[e].Single().Value, "다시 조회해도 확정 값");
                    Assert.AreEqual("SAFE", ctx.Intents[e].Single().ActionId);
                    Assert.AreNotSame(ctx.Intents[e].Single(), ctx.Intents[e].Single(), "조회마다 사본");
                    Assert.AreEqual(before, string.Join("|", ctx.IntentList.Select(i => $"{i.ActionId}:{i.Value}:{i.Category}")));
                }
                ctx.EndPlayerTurn();
                return (ctx.Player.CurrentHP, before);
            }
            var clean = Play(false);
            var tampered = Play(true);
            Assert.AreEqual(clean.hp, tampered.hp, "실제 행동 계획(피해)이 변하지 않는다");
            Assert.Less(clean.hp, 80);
        }

        [Test]
        public void FIX02_CatalogDefinitionEditedAfterFixation_DoesNotChangeConfirmedIntentOrPlan()
        {
            int Play(bool edit)
            {
                var ctx = NewContext(3020);
                var def = Atk("SAFE", "PlayerDirect");
                var e = Enemy(ctx, "K1", SlotPosition.Front, def);
                ctx.StartPlayerTurn();
                if (edit)
                {
                    def.Value = 500; // 원본(카탈로그) 정의를 확정 뒤에 수정
                    Assert.AreEqual(4, ctx.IntentList.Single().Value);
                    Assert.AreEqual(4, ctx.Intents[e].Single().Value);
                }
                ctx.EndPlayerTurn();
                return ctx.Player.CurrentHP;
            }
            int clean = Play(false);
            Assert.Less(clean, 80);
            Assert.AreEqual(clean, Play(true), "확정된 값으로 실행");
        }

        [Test]
        public void FIX02_CollectionsAndIntentObjectsCannotBeModified_AndNoPublicTestMutationHooks()
        {
            var e = Enemy(_ctx, "K1", SlotPosition.Front, Atk());
            _ctx.StartPlayerTurn();
            var actions = (IList<EnemyActionDef>)_ctx.Intents[e];
            Assert.Throws<System.NotSupportedException>(() => actions[0] = null);
            Assert.Throws<System.NotSupportedException>(() => actions.Clear());
            var list = (IList<EnemyIntent>)_ctx.IntentList;
            Assert.Throws<System.NotSupportedException>(() => list[0] = null);

            foreach (var p in typeof(EnemyIntent).GetProperties())
                Assert.IsTrue(p.SetMethod == null || !p.SetMethod.IsPublic, $"EnemyIntent.{p.Name}은 외부에서 설정할 수 없다");
            Assert.IsEmpty(typeof(EnemyIntent).GetFields(BindingFlags.Public | BindingFlags.Instance));
            var publicHooks = typeof(BattleContext).GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .Where(m => m.Name.Contains("Intent") && (m.Name.Contains("Test") || m.Name.Contains("Inject") || m.Name.Contains("Clear") || m.Name.Contains("Set")));
            Assert.IsEmpty(publicHooks, "예고를 바꾸는 공개 메서드가 없다");
        }

        // ---------- FIX-016A-03 예고 정보·대상 규칙 ----------

        [Test]
        public void FIX03_IntentCarriesOfficialValues_StatusSummonRepeatScopePenetration()
        {
            Ally(_ctx, SlotPosition.Front);
            Enemy(_ctx, "K1", SlotPosition.Front,
                new EnemyActionDef { ActionId = "PS", ActionType = "Attack+Status", Value = 2, Status = "Poison", Duration = 3 },
                new EnemyActionDef { ActionId = "RP", ActionType = "Attack", Value = 6, RepeatCount = 2, PenetrationRate = 0.5f });
            Enemy(_ctx, "K2", SlotPosition.Middle,
                new EnemyActionDef { ActionId = "ST", ActionType = "ApplyStatus", Status = "Weak", Duration = 2, SecondaryStatus = "Vulnerable", SecondaryDuration = 1, Target = "All" });
            Enemy(_ctx, "K3", SlotPosition.Back, new EnemyActionDef { ActionId = "SM", ActionType = "Summon", SpawnId = "X", Value = 0 });
            _ctx.StartPlayerTurn();
            var byAction = _ctx.IntentList.ToDictionary(i => i.ActionId + i.RepeatIndex);

            var ps = _ctx.IntentList.FirstOrDefault(i => i.ActionId == "PS");
            if (ps != null)
            {
                Assert.AreEqual(StatusType.Poison, ps.StatusKind);
                Assert.AreEqual(3, ps.StatusStacks);
                Assert.AreEqual(IntentScope.SingleTarget, ps.Scope);
                Assert.IsNotNull(ps.TargetId);
            }
            var all = _ctx.IntentList.Single(i => i.ActionId == "ST");
            Assert.AreEqual(IntentScope.FullArea, all.Scope);
            Assert.AreEqual(StatusType.Weak, all.StatusKind); Assert.AreEqual(2, all.StatusStacks);
            Assert.AreEqual(StatusType.Vulnerable, all.SecondaryStatusKind); Assert.AreEqual(1, all.SecondaryStatusStacks);
            Assert.IsNull(all.TargetId, "광역은 개체 ID가 아니라 범위 유형");
            var sm = _ctx.IntentList.Single(i => i.ActionId == "SM");
            Assert.AreEqual(1, sm.SummonCount); Assert.AreEqual(IntentScope.Self, sm.Scope);
            var other = NewContext(3019);
            Enemy(other, "K4", SlotPosition.Front, new EnemyActionDef { ActionId = "CD", ActionType = "CrystalDrain", Value = 1 });
            other.StartPlayerTurn();
            var cd = other.IntentList.Single();
            Assert.AreEqual(IntentScope.PlayerOnly, cd.Scope); Assert.AreEqual(IntentCategory.PlayerOnly, cd.Category);
            Assert.IsTrue(byAction.Count > 0);
        }

        [Test]
        public void FIX03_RepeatedAction_CarriesRepeatCountAndIndexPerIntent()
        {
            Ally(_ctx, SlotPosition.Front);
            Enemy(_ctx, "K1", SlotPosition.Front, Atk("RP", repeat: 2, pen: 0.5f));
            _ctx.StartPlayerTurn();
            var list = _ctx.IntentList;
            Assert.AreEqual(2, list.Count);
            CollectionAssert.AreEqual(new[] { 1, 2 }, list.Select(i => i.RepeatIndex).ToArray());
            Assert.IsTrue(list.All(i => i.RepeatCount == 2 && i.Value == 4 && i.PenetrationRate == 0.5f));
        }

        [Test]
        public void FIX03_Preview_ReportsTargetValidityAndBlockingWithoutSideEffects()
        {
            var ally = Ally(_ctx, SlotPosition.Front);
            var direct = Enemy(_ctx, "K1", SlotPosition.Front, Atk("D"));
            var special = Enemy(_ctx, "K2", SlotPosition.Middle, new EnemyActionDef { ActionId = "S", ActionType = "Attack+Status", Value = 1, Status = "Poison", Duration = 1 });
            _ctx.StartPlayerTurn();
            int dId = _ctx.IntentList.Single(i => i.ActionId == "D").IntentId;
            int sId = _ctx.IntentList.Single(i => i.ActionId == "S").IntentId;
            long rng = _ctx.Random.ConsumedCount;
            string snapshot = string.Join("|", _ctx.IntentList.Select(i => i.IntentId + ":" + i.TargetId?.Sequence));

            Assert.IsTrue(_ctx.PreviewIntent(dId).TargetStillValid);
            Assert.IsFalse(_ctx.PreviewIntent(dId).WillBeBlocked);

            direct.Statuses.Apply(StatusType.Bind, 2, _ctx);
            special.Statuses.Apply(StatusType.Bind, 2, _ctx);
            Assert.IsTrue(_ctx.PreviewIntent(dId).WillBeBlocked, "Bind는 직접 공격 예고를 막는다");
            Assert.IsFalse(_ctx.PreviewIntent(sId).WillBeBlocked, "Bind는 특수 행동을 막지 않는다");
            direct.Statuses.Apply(StatusType.Stun, 1, _ctx);
            special.Statuses.Apply(StatusType.Stun, 1, _ctx);
            Assert.IsTrue(_ctx.PreviewIntent(sId).WillBeBlocked, "Stun은 전체 행동");

            ally.Flags.Untargetable = true;
            Assert.IsFalse(_ctx.PreviewIntent(dId).TargetStillValid, "예고 대상이 대상 지정 불가가 되면 조회에 반영(예고는 불변)");
            Assert.AreEqual(snapshot, string.Join("|", _ctx.IntentList.Select(i => i.IntentId + ":" + i.TargetId?.Sequence)));
            Assert.AreEqual(rng, _ctx.Random.ConsumedCount);
            Assert.IsFalse(_ctx.PreviewIntent(9999).TargetStillValid);
        }

        [Test]
        public void FIX03_NoHiddenStatusPreference_ForecastFollowsOfficialRuleOnly()
        {
            var first = Ally(_ctx, SlotPosition.Front);
            var second = Ally(_ctx, SlotPosition.Middle);
            first.Statuses.Apply(StatusType.Poison, 2, _ctx); // 레거시는 "상태 미보유"인 second를 먼저 골랐다
            Enemy(_ctx, "K1", SlotPosition.Front,
                new EnemyActionDef { ActionId = "PS", ActionType = "Attack+Status", Value = 1, Status = "Poison", Duration = 1 });

            _ctx.StartPlayerTurn();

            Assert.AreEqual(first.EntityId, _ctx.IntentList.Single().TargetId, "몬스터 우선·등장 순서만 적용, 숨은 상태 선호 없음");
            Assert.AreNotEqual(second.EntityId, _ctx.IntentList.Single().TargetId);
        }

        [Test]
        public void FIX03_HighestAtkUsesEffectiveAttack_LowestHpPctIsExactWithAppearanceTieBreak()
        {
            var low = Ally(_ctx, SlotPosition.Front);
            var buffed = Ally(_ctx, SlotPosition.Middle);
            Assert.IsTrue(_ctx.TryApplyTimedAttackBuff(buffed, "RD15_C_G05", 2, 2));
            Enemy(_ctx, "K1", SlotPosition.Front, Atk("HA", "HighestAtk"));
            _ctx.StartPlayerTurn();
            Assert.AreEqual(buffed.EntityId, _ctx.IntentList.Single().TargetId, "유효 ATK(기간형 버프 포함) 기준");

            var ctx = NewContext(3018);
            var a = Ally(ctx, SlotPosition.Back, hp: 1, maxHp: 3);   // 1/3, 먼저 등장
            var b = Ally(ctx, SlotPosition.Front, hp: 2, maxHp: 6);  // 2/6 = 정확히 같은 비율
            var c = Ally(ctx, SlotPosition.Middle, hp: 400, maxHp: 1000);
            Enemy(ctx, "K1", SlotPosition.Front, Atk("LP", "LowestHpPct"));
            ctx.StartPlayerTurn();
            Assert.AreEqual(a.EntityId, ctx.IntentList.Single().TargetId, "동률은 등장 순서");
            Assert.AreNotEqual(b.EntityId, ctx.IntentList.Single().TargetId);
            Assert.AreNotEqual(c.EntityId, ctx.IntentList.Single().TargetId);
        }
    }
}
