using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-016A 적 AI 행동 예고 (`RD-06` §6~§9·§11·§13, `RD-05` R09·R11).
    /// 예고 생성·조회만 검증한다. 실행 직전 재검증·대상 변경 사건·예고 대상 사용은 IMP-016B.
    /// </summary>
    [Category("Stage1")]
    public class Imp016AEnemyIntentContractTests
    {
        private BattleContext _ctx;
        private EnemyKitCatalog _kits;
        private int _id;

        private static EnemyActionDef Atk(string id = "HIT", string target = null, int repeat = 1) =>
            new EnemyActionDef { ActionId = id, ActionType = "Attack", Value = 4, Target = target, RepeatCount = repeat };

        private static EnemyActionDef Special(string id = "POI") =>
            new EnemyActionDef { ActionId = id, ActionType = "Attack+Status", Value = 2, Status = "Poison", Duration = 2 };

        [SetUp]
        public void SetUp() => _ctx = NewContext(2616);

        private BattleContext NewContext(int seed)
        {
            var ctx = new BattleContext(seed) { DataVersion = "RD18-V1.0", Cards = StageOneCards.Create() };
            ctx.Player = new RuntimePlayer("P", 80, new RuntimeDeck(new RuntimeCard[0], ctx.Random));
            _kits = new EnemyKitCatalog();
            ctx.EnemyKits = _kits;
            return ctx;
        }

        private RuntimeMonster Ally(BattleContext ctx, SlotPosition pos, string dataId = "NEC_MON_001")
        {
            var m = new RuntimeMonster("A" + (++_id), dataId, 40, 3, 0, null, false);
            Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(m, pos, ctx));
            ctx.Queue.Process();
            return m;
        }

        private RuntimeEnemy Enemy(BattleContext ctx, string kitId, SlotPosition pos, params EnemyActionDef[] actions)
        {
            if (_kits.Get(kitId) == null) _kits.Add(kitId, actions);
            var e = new RuntimeEnemy("E" + (++_id), kitId, 60, 4, 0, false);
            Assert.IsTrue(ctx.Field.PlaceEnemy(e, pos, ctx));
            return e;
        }

        private static string Project(IEnumerable<EnemyIntent> list) =>
            string.Join("|", list.Select(i => $"{i.IntentId}:{i.Round}:{i.Order}:{i.ActorId.Sequence}:{i.ActionId}:{i.Category}:{i.State}:{i.TargetId?.Sequence}"));

        // ---------- T5-34·T6-13 / T5-35·T6-14 행동 자격 ----------

        [Test]
        public void T6_13_InitialEnemyHasRoundOneIntent_LaterEnemyFirstIntentIsNextRound()
        {
            var first = Enemy(_ctx, "K1", SlotPosition.Front, Atk());
            _ctx.StartPlayerTurn();
            var late = Enemy(_ctx, "K2", SlotPosition.Middle, Atk("LATE"));

            Assert.AreEqual(1, _ctx.Turn);
            Assert.AreEqual(1, _ctx.IntentList.Count);
            Assert.AreEqual(first.EntityId, _ctx.IntentList[0].ActorId);
            _ctx.EndPlayerTurn();

            _ctx.StartPlayerTurn(); // r+1
            Assert.AreEqual(2, _ctx.Turn);
            CollectionAssert.AreEqual(new[] { first.EntityId.Value, late.EntityId.Value }, _ctx.IntentList.Select(i => i.ActorId).ToArray());
            Assert.IsTrue(_ctx.IntentList.All(i => i.Round == 2));
        }

        [Test]
        public void T6_14_EnemyAppearingDuringPlayerTurnStartProcessing_HasNoIntentThisRound()
        {
            var a = Enemy(_ctx, "K1", SlotPosition.Front, Atk());
            var b = Enemy(_ctx, "K2", SlotPosition.Middle, Atk("B"));
            b.SpawnRound = 1; // 라운드 1 시작 처리 안에서 등장한 것과 같다 (등장 라운드 = r)
            _ctx.StartPlayerTurn();

            Assert.AreEqual(1, _ctx.Turn);
            CollectionAssert.AreEqual(new[] { a.EntityId.Value }, _ctx.IntentList.Select(i => i.ActorId).ToArray());
            Assert.IsFalse(_ctx.Intents.ContainsKey(b));
        }

        // ---------- T6-05~07 대상 선정 ----------

        [Test]
        public void T6_05_MonsterFirst_ChoosesEarliestAppearanceNotSlot()
        {
            var first = Ally(_ctx, SlotPosition.Back);   // 먼저 등장, 뒷칸
            var second = Ally(_ctx, SlotPosition.Front); // 나중 등장, 앞칸
            Enemy(_ctx, "K1", SlotPosition.Front, Atk());

            _ctx.StartPlayerTurn();

            Assert.AreEqual(first.EntityId, _ctx.IntentList.Single().TargetId);
            Assert.AreNotEqual(second.EntityId, _ctx.IntentList.Single().TargetId);
        }

        [Test]
        public void T6_05_LowestHpTieBreaksByAppearance_AndNoAllyFallsBackToPlayer()
        {
            var a = Ally(_ctx, SlotPosition.Back);
            var b = Ally(_ctx, SlotPosition.Front);
            a.CurrentHP = 10; b.CurrentHP = 10;
            Enemy(_ctx, "K1", SlotPosition.Front, Atk("LOW", "LowestHp"));
            _ctx.StartPlayerTurn();
            Assert.AreEqual(a.EntityId, _ctx.IntentList.Single().TargetId);

            var empty = NewContext(2617);
            Enemy(empty, "K1", SlotPosition.Front, Atk());
            empty.StartPlayerTurn();
            Assert.AreEqual(empty.Player.EntityId, empty.IntentList.Single().TargetId, "몬스터 후보가 없으면 플레이어");
        }

        [Test]
        public void T6_06_PlayerDirectRule_TargetsPlayerWhenNoTaunt()
        {
            Ally(_ctx, SlotPosition.Front);
            Enemy(_ctx, "K1", SlotPosition.Front, Atk("PD", "PlayerDirect"));

            _ctx.StartPlayerTurn();

            Assert.AreEqual(_ctx.Player.EntityId, _ctx.IntentList.Single().TargetId);
        }

        [TestCase("Status")]
        [TestCase("AttackType")]
        public void T6_07_TauntAlly_PullsDirectAttack_ForDefaultAndPlayerDirectRules(string kind)
        {
            var plain = Ally(_ctx, SlotPosition.Front);
            RuntimeMonster taunt;
            if (kind == "Status")
            {
                taunt = Ally(_ctx, SlotPosition.Back);
                taunt.Statuses.Apply(StatusType.Taunt, 1, _ctx);
            }
            else taunt = Ally(_ctx, SlotPosition.Back, "BEA_MON_012");
            Enemy(_ctx, "K1", SlotPosition.Front, Atk("D"));
            Enemy(_ctx, "K2", SlotPosition.Middle, Atk("PD", "PlayerDirect"));

            _ctx.StartPlayerTurn();

            Assert.IsTrue(_ctx.IntentList.All(i => i.TargetId.Equals(taunt.EntityId)));
            Assert.AreNotEqual(plain.EntityId, _ctx.IntentList[0].TargetId);
        }

        [Test]
        public void SpecialAction_IgnoresTaunt_DirectAttackDoesNot()
        {
            var first = Ally(_ctx, SlotPosition.Front);
            var taunt = Ally(_ctx, SlotPosition.Back);
            taunt.Statuses.Apply(StatusType.Taunt, 1, _ctx);
            Enemy(_ctx, "K1", SlotPosition.Front, Atk());
            Enemy(_ctx, "K2", SlotPosition.Middle, Special());

            _ctx.StartPlayerTurn();

            Assert.AreEqual(taunt.EntityId, _ctx.IntentList[0].TargetId);
            Assert.AreEqual(first.EntityId, _ctx.IntentList[1].TargetId, "RD06-F02: 특수 행동은 도발을 적용하지 않는다");
            Assert.AreEqual(IntentCategory.SingleSpecial, _ctx.IntentList[1].Category);
        }

        [Test]
        public void BossBasicAttack_NeverIncludesPlayerWhileLivingAllyExists_NoTargetWhenNoneValid()
        {
            var ally = Ally(_ctx, SlotPosition.Front);
            ally.Flags.Untargetable = true;
            var boss = new RuntimeEnemy("B", "KB", 80, 8, 0, true);
            _kits.Add("KB", Atk("BOSS", "PlayerDirect"));
            Assert.IsTrue(_ctx.Field.PlaceBoss(boss, _ctx));

            _ctx.StartPlayerTurn();

            var intent = _ctx.IntentList.Single();
            Assert.IsNull(intent.TargetId, "RD04-T03·RD06-F05: 살아 있는 아군이 있으면 플레이어로 바꾸지 않는다 (대상 없음)");
            Assert.AreEqual(IntentCategory.DirectAttack, intent.Category);
        }

        // ---------- T6-16 순서·ID ----------

        [Test]
        public void T6_16_IntentOrderFollowsAppearanceBossFirst_ActionsOfOneEnemyStayTogether()
        {
            var boss = new RuntimeEnemy("B", "KB", 80, 8, 0, true);
            _kits.Add("KB", Atk("BOSS"));
            Assert.IsTrue(_ctx.Field.PlaceBoss(boss, _ctx));
            var m1 = Enemy(_ctx, "K1", SlotPosition.Back, Atk("M1", repeat: 2)); // 먼저 등장, 뒷칸
            var m2 = Enemy(_ctx, "K2", SlotPosition.Front, Atk("M2"));            // 나중 등장, 앞칸

            _ctx.StartPlayerTurn();

            CollectionAssert.AreEqual(
                new[] { boss.EntityId.Value, m1.EntityId.Value, m1.EntityId.Value, m2.EntityId.Value },
                _ctx.IntentList.Select(i => i.ActorId).ToArray());
            CollectionAssert.AreEqual(new[] { 1, 2, 3, 4 }, _ctx.IntentList.Select(i => i.Order).ToArray());
            CollectionAssert.AreEqual(new[] { 1, 2, 3, 4 }, _ctx.IntentList.Select(i => i.IntentId).ToArray(), "행동마다 예고 1건, 발급 순 고유 ID");
        }

        [Test]
        public void IntentIds_NeverReused_ActorIdsBelongToSession_NewBattleIsolated()
        {
            var e = Enemy(_ctx, "K1", SlotPosition.Front, Atk());
            _ctx.StartPlayerTurn();
            int firstId = _ctx.IntentList.Single().IntentId;
            _ctx.EndPlayerTurn();
            _ctx.StartPlayerTurn();

            Assert.Greater(_ctx.IntentList.Single().IntentId, firstId);
            Assert.AreEqual(_ctx.SessionId, _ctx.IntentList.Single().ActorId.SessionId);
            Assert.AreEqual(e.EntityId, _ctx.IntentList.Single().ActorId);

            _ctx.CloseSession();
            Assert.AreEqual(0, _ctx.IntentList.Count, "전투 종료 뒤 이전 예고가 남지 않는다");
            Assert.AreEqual(0, _ctx.Intents.Count);

            var other = NewContext(2616);
            Enemy(other, "K1", SlotPosition.Front, Atk());
            other.StartPlayerTurn();
            Assert.AreEqual(1, other.IntentList.Single().IntentId);
        }

        // ---------- T6-18·T6-32 / 행동 불가 ----------

        [Test]
        public void T6_18_StunAtCreation_DisabledIntent_NoRngNoPatternAdvance_BindKeepsDirectAttackForecast()
        {
            var stunned = Enemy(_ctx, "KS", SlotPosition.Front, Atk("S1"), Atk("S2"));
            var bound = Enemy(_ctx, "KB2", SlotPosition.Middle, Atk("B1"));
            stunned.Statuses.Apply(StatusType.Stun, 1, _ctx);
            bound.Statuses.Apply(StatusType.Bind, 1, _ctx);
            long rngBefore = _ctx.Random.ConsumedCount;

            _ctx.StartPlayerTurn();

            var disabled = _ctx.IntentList.Single(i => i.ActorId.Equals(stunned.EntityId));
            Assert.AreEqual(IntentState.Disabled, disabled.State);
            Assert.AreEqual(IntentCategory.Disabled, disabled.Category);
            Assert.IsNull(disabled.TargetId);
            var bind = _ctx.IntentList.Single(i => i.ActorId.Equals(bound.EntityId));
            Assert.AreEqual(IntentState.Pending, bind.State, "Bind는 직접 공격 예고를 유지한다 (실행 직전 차단)");
            Assert.AreEqual(IntentCategory.DirectAttack, bind.Category);
            Assert.IsFalse(_ctx.Intents.ContainsKey(stunned), "행동 불가 예고는 실행 대기 행동이 아니다");
            Assert.AreEqual(rngBefore, _ctx.Random.ConsumedCount, "차단은 난수를 쓰지 않는다 (RD06 §13.1)");
        }

        [Test]
        public void T6_32_StunClearedDuringPlayerTurn_NoRegenerationNoActionNoPatternRestore()
        {
            var control = NewContext(2618);
            Enemy(control, "KC", SlotPosition.Front, Atk("C1"), Atk("C2"));
            control.StartPlayerTurn();
            string firstOfCycle = control.IntentList.Single().ActionId;

            var e = Enemy(_ctx = NewContext(2618), "KC", SlotPosition.Front, Atk("C1"), Atk("C2"));
            e.Statuses.Apply(StatusType.Stun, 1, _ctx);
            _ctx.StartPlayerTurn();
            var disabled = _ctx.IntentList.Single();
            Assert.AreEqual(IntentState.Disabled, disabled.State);

            e.Statuses.Remove(StatusType.Stun); // 플레이어 턴 중 Stun 해제
            Assert.AreEqual(disabled.IntentId, _ctx.IntentList.Single().IntentId, "예고를 다시 만들지 않는다");
            Assert.AreEqual(IntentState.Disabled, _ctx.IntentList.Single().State);
            int hp = _ctx.Player.CurrentHP;
            _ctx.EndPlayerTurn();
            Assert.AreEqual(hp, _ctx.Player.CurrentHP, "이번 라운드 행동 없음");

            _ctx.StartPlayerTurn();
            Assert.AreEqual(firstOfCycle, _ctx.IntentList.Single().ActionId, "패턴을 진행하지 않았으므로 다음 예고가 사이클의 첫 행동 (복구도 진행도 없음)");
        }

        // ---------- T6-26 결정성 / 읽기 전용 ----------

        [Test]
        public void T6_26_SameSeedSameInput_SameIntentsAndRngConsumption()
        {
            string Run(int seed, out long consumed)
            {
                var ctx = NewContext(seed);
                Ally(ctx, SlotPosition.Front); Ally(ctx, SlotPosition.Middle);
                var chancy = new[]
                {
                    new EnemyActionDef { ActionId = "X", ActionType = "Attack", Value = 3, Chance = 0.5, Target = "LowestHp" },
                    new EnemyActionDef { ActionId = "Y", ActionType = "Attack", Value = 5, Chance = 0.5 }
                };
                Enemy(ctx, "KR", SlotPosition.Front, chancy);
                Enemy(ctx, "KR2", SlotPosition.Middle, Special());
                var projection = new List<string>();
                for (int r = 0; r < 3; r++)
                {
                    ctx.StartPlayerTurn();
                    projection.Add(Project(ctx.IntentList));
                    ctx.EndPlayerTurn();
                }
                consumed = ctx.Random.ConsumedCount;
                return string.Join("/", projection);
            }

            string a = Run(77, out long ca);
            string b = Run(77, out long cb);
            Assert.AreEqual(a, b);
            Assert.AreEqual(ca, cb);
        }

        [Test]
        public void RepeatedQueries_DoNotConsumeRngOrChangeIntentsOrState_AndCannotBeModified()
        {
            Ally(_ctx, SlotPosition.Front);
            var e = Enemy(_ctx, "K1", SlotPosition.Front, Atk("X"), Atk("Y"));
            _ctx.StartPlayerTurn();
            long rng = _ctx.Random.ConsumedCount;
            string snapshot = Project(_ctx.IntentList);
            var state = _ctx.State;
            int turn = _ctx.Turn;

            for (int i = 0; i < 5; i++)
            {
                _ = _ctx.IntentList; _ = _ctx.Intents; _ = _ctx.IntentOf(e);
                _ = _ctx.IntentList.Count;
            }

            Assert.AreEqual(rng, _ctx.Random.ConsumedCount);
            Assert.AreEqual(snapshot, Project(_ctx.IntentList));
            Assert.AreEqual(state, _ctx.State);
            Assert.AreEqual(turn, _ctx.Turn);

            var list = (IList<EnemyIntent>)_ctx.IntentList;
            Assert.Throws<System.NotSupportedException>(() => list.Clear());
            Assert.Throws<System.NotSupportedException>(() => list.Add(null));
            var map = (IDictionary<RuntimeEnemy, IReadOnlyList<EnemyActionDef>>)_ctx.Intents;
            Assert.Throws<System.NotSupportedException>(() => map.Clear());
            Assert.Throws<System.NotSupportedException>(() => map.Remove(e));
            var actions = (IList<EnemyActionDef>)_ctx.Intents[e];
            Assert.Throws<System.NotSupportedException>(() => actions.Clear());
            Assert.AreEqual(snapshot, Project(_ctx.IntentList), "수정 시도 뒤에도 예고 불변");
            Assert.IsNotNull(_ctx.Intents[e]);
        }

        // ---------- 사건 (IMP-071 JU 연결) ----------

        [Test]
        public void IntentFixed_IsRecordedOncePerIntentInPlayerTurnStartJu_WithActorTargetAndId()
        {
            var sink = new RecordingBattleEventSink();
            _ctx.EventSink = sink;
            var ally = Ally(_ctx, SlotPosition.Front);
            var e = Enemy(_ctx, "K1", SlotPosition.Front, Atk("X", repeat: 2));
            var stunned = Enemy(_ctx, "KS", SlotPosition.Middle, Atk("S"));
            stunned.Statuses.Apply(StatusType.Stun, 1, _ctx);

            _ctx.StartPlayerTurn();

            var events = sink.SnapshotBatches().SelectMany(b => b.Events).Where(x => x.Kind == BattleEventKind.IntentFixed).ToList();
            Assert.AreEqual(_ctx.IntentList.Count, events.Count);
            Assert.AreEqual(3, events.Count);
            var first = events[0];
            Assert.AreEqual(e.EntityId, first.ActorEntityId);
            Assert.AreEqual(ally.EntityId, first.TargetEntityId);
            Assert.AreEqual($"{_ctx.IntentList[0].IntentId}:X:DirectAttack", first.DetailCode);
            StringAssert.EndsWith(":Disabled", events[2].DetailCode);
        }

        // ---------- 분류 ----------

        [Test]
        public void Categories_FollowRd06Section12_DirectAttackIsOnlyAttack()
        {
            Assert.AreEqual(IntentCategory.DirectAttack, EnemyAi.CategoryOf(new EnemyActionDef { ActionType = "Attack" }));
            Assert.AreEqual(IntentCategory.SingleSpecial, EnemyAi.CategoryOf(new EnemyActionDef { ActionType = "Attack+Status" }));
            Assert.AreEqual(IntentCategory.FullArea, EnemyAi.CategoryOf(new EnemyActionDef { ActionType = "AoE" }));
            Assert.AreEqual(IntentCategory.Buff, EnemyAi.CategoryOf(new EnemyActionDef { ActionType = "ApplyStatus", Target = "Self" }));
            Assert.AreEqual(IntentCategory.StatusApply, EnemyAi.CategoryOf(new EnemyActionDef { ActionType = "ApplyStatus", Target = "LowestHp" }));
            Assert.AreEqual(IntentCategory.PlayerOnly, EnemyAi.CategoryOf(new EnemyActionDef { ActionType = "CrystalDrain" }));
            Assert.AreEqual(IntentCategory.Summon, EnemyAi.CategoryOf(new EnemyActionDef { ActionType = "Summon" }));
        }
    }
}
