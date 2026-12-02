using System.IO;
using System.Linq;
using DarkLegion.Core;
using DarkLegion.Tests.EditMode;
using NUnit.Framework;

namespace DarkLegion.Sim.Tests
{
    /// <summary>
    /// 공식 기준 정책 RULE-GREEDY-v2 (D-96). v2는 v1에 희생 허용 조건과 보상 중복·고비용 조건만 더한다.
    /// 같은 장면을 v1로도 돌려 v1 동작이 그대로인지 함께 본다. 기대값은 `45` §4 v2 차이 표에서 손으로 정했다.
    /// </summary>
    public class OfficialPolicyV2Tests
    {
        const string V1 = PolicyFactory.OfficialPolicyV1;
        const string V2 = PolicyFactory.OfficialPolicyV2;

        /// <summary>손패(최대 5장)와 필드 아군 1명. 아군은 실제 카드로 소환하거나 토큰이다.</summary>
        static BattleContext Scene(string[] hand, string allyCard, int crystal, bool token = false)
        {
            var loaded = StageOneBattleSim.Loaded();
            var ctx = new BattleContext(7) { Cards = loaded.Cards, Fusion = loaded.Fusion, EnemyKits = loaded.EnemyKits };
            int id = 0;
            var deck = hand.Concat(allyCard == null ? new string[0] : new[] { allyCard }).Select(c => ctx.Cards.Get(c).CreateCard(++id, false)).ToList();
            ctx.Player = new RuntimePlayer("P", 80, new RuntimeDeck(deck, ctx.Random, shuffle: false));
            Assert.IsTrue(ctx.Field.PlaceEnemy(new RuntimeEnemy("E1", "ENE_TEST", 40, 1, 0, false), SlotPosition.Front, ctx));
            if (token)
            {
                Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(MonsterFactory.Token(4, 1, 0), SlotPosition.Front, ctx));
                ctx.Queue.Process();
            }
            ctx.StartPlayerTurn();
            if (allyCard != null)
            {
                ctx.Player.CurrentCrystal = 10;
                var card = ctx.Player.Deck.Hand.Single(c => c.CardId == allyCard);
                Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(card, null, SlotPosition.Front));
                ctx.Queue.Process();
            }
            ctx.Player.CurrentCrystal = crystal;
            return ctx;
        }

        static HeuristicPolicy PlayOne(BattleContext ctx, string policyName, int actions = 1)
        {
            var policy = (HeuristicPolicy)PolicyFactory.Create(policyName, "NEC", 2026);
            policy.BeginBattle();
            policy.PlayMainPhase(ctx, actions);
            Assert.AreEqual(0, policy.RejectedPlays, policy.BlockReason);
            return policy;
        }

        [Test]
        public void Registry_V4IsDefaultAndExplicitlySelectable()
        {
            const string v4 = "RULE-GREEDY-v4";
            string path = Path.Combine(Path.GetTempPath(), "dl-v4-" + System.Guid.NewGuid().ToString("N") + ".json");
            var args = new[] { "--class", "NEC", "--scope", "battle", "--output", path };
            Assert.AreEqual(v4, SimOptions.Parse(args, out _).Policy);
            Assert.AreEqual(v4, PolicyFactory.Create(null, "NEC", 1).Name);
            Assert.AreEqual(v4, SimOptions.Parse(args.Concat(new[] { "--policy", v4 }).ToArray(), out _).Policy);
            Assert.AreEqual("v4", PolicyFactory.VersionOf(v4));
            Assert.AreEqual("official", PolicyFactory.RoleOf(v4));
        }

        [TestCase("RULE-GREEDY-v3", false, false, false, false)]
        [TestCase("RULE-GREEDY-v4", false, false, false, true)]
        [TestCase("RULE-GREEDY-v4", true, false, false, false)]
        [TestCase("RULE-GREEDY-v4", false, true, false, false)]
        [TestCase("RULE-GREEDY-v4", false, false, true, false)]
        public void SummonerPriority_UsesOnlyTargetableSummonerAndChild(
            string policy, bool childUnavailable, bool sourceUnavailable, bool noRelation, bool sourceFirst)
        {
            var ctx = Scene(System.Array.Empty<string>(), null, 0, token: true);
            var source = ctx.Enemies.Single();
            var child = new RuntimeEnemy("E2", "ENE_CHILD", 8, 1, 0, false)
                { SummonedBy = noRelation ? null : source };
            Assert.IsTrue(ctx.Field.PlaceEnemy(child, SlotPosition.Middle, ctx));
            var other = new RuntimeEnemy("E3", "ENE_OTHER", 10, 1, 0, false);
            Assert.IsTrue(ctx.Field.PlaceEnemy(other, SlotPosition.Back, ctx));
            child.Flags.Untargetable = childUnavailable;
            source.Flags.Untargetable = sourceUnavailable;
            PlayOne(ctx, policy);
            Assert.AreSame(sourceFirst ? source : childUnavailable ? other : child, ctx.Allies.Single().AttackTarget);
        }

        [Test]
        public void SummonerPriority_DropsDeadChildAndSortsMultipleParentsByHpAndOrdinalId()
        {
            var ctx = Scene(System.Array.Empty<string>(), null, 0, token: true);
            var a = ctx.Enemies.Single();
            var b = new RuntimeEnemy("E2", "ENE_MIDDLE", 40, 1, 0, false) { SummonedBy = a };
            var c = new RuntimeEnemy("E3", "ENE_CHILD", 5, 1, 0, false) { SummonedBy = b };
            Assert.IsTrue(ctx.Field.PlaceEnemy(b, SlotPosition.Middle, ctx));
            Assert.IsTrue(ctx.Field.PlaceEnemy(c, SlotPosition.Back, ctx));
            PlayOne(ctx, "RULE-GREEDY-v4");
            Assert.AreSame(a, ctx.Allies.Single().AttackTarget);
            b.CurrentHP = 30;
            PlayOne(ctx, "RULE-GREEDY-v4");
            Assert.AreSame(b, ctx.Allies.Single().AttackTarget);
            b.SummonedBy = null;
            b.CurrentHP = 41;
            c.CurrentHP = 0;
            Assert.IsTrue(c.MarkDead());
            PlayOne(ctx, "RULE-GREEDY-v4");
            Assert.AreSame(a, ctx.Allies.Single().AttackTarget);
        }

        [TestCase("RULE-GREEDY-v3", UnitCommand.Defend)]
        [TestCase("RULE-GREEDY-v4", UnitCommand.Attack)]
        public void LowHpCommand_UsesPriorMainEntryAndResetsBetweenBattles(string policyName, UnitCommand expected)
        {
            var policy = PolicyFactory.Create(policyName, "NEC", 1);
            var ctx = Scene(System.Array.Empty<string>(), null, 0, token: true);
            policy.BeginBattle();
            void Choose(int hp, UnitCommand expectedCommand)
            {
                ctx.Player.CurrentHP = hp;
                policy.PlayMainPhase(ctx, 4);
                Assert.AreEqual(expectedCommand, ctx.Allies.Single().Command);
            }
            void Next() { ctx.EndPlayerTurn(); ctx.StartPlayerTurn(); }

            Choose(20, UnitCommand.Defend);
            Next();
            Choose(20, expected);
            Next();
            Choose(21, expected);
            Next();
            Choose(19, UnitCommand.Defend);
            Next();
            Choose(24, UnitCommand.Attack);
            policy.BeginBattle();
            ctx = Scene(System.Array.Empty<string>(), null, 0, token: true);
            Choose(23, UnitCommand.Defend);
        }

        [Test]
        public void SummonerPriority_PreservesCoreTauntFallbackAndCommandLegality()
        {
            var ctx = Scene(System.Array.Empty<string>(), null, 0, token: true);
            var parent = ctx.Enemies.Single();
            var child = new RuntimeEnemy("E2", "ENE_CHILD", 8, 1, 0, false) { SummonedBy = parent };
            Assert.IsTrue(ctx.Field.PlaceEnemy(child, SlotPosition.Middle, ctx));
            Assert.IsTrue(child.Statuses.Apply(StatusType.Taunt, 1, ctx));
            Assert.AreSame(child, TurnFlow.DefaultAllyTarget(ctx));
            var ally = ctx.Allies.Single();
            Assert.IsTrue(ally.Statuses.Apply(StatusType.Stun, 1, ctx));
            PlayOne(ctx, "RULE-GREEDY-v4");
            Assert.IsNull(ally.AttackTarget);
        }

        [Test]
        public void LowHpCommand_BurnBetweenMainEntriesKeepsDefense()
        {
            var ctx = Scene(System.Array.Empty<string>(), null, 0, token: true);
            var policy = PolicyFactory.Create("RULE-GREEDY-v4", "NEC", 1);
            policy.BeginBattle();
            ctx.Player.CurrentHP = 20;
            policy.PlayMainPhase(ctx, 4);
            Assert.AreEqual(UnitCommand.Defend, ctx.Allies.Single().Command);
            Assert.IsTrue(ctx.Player.Statuses.Apply(StatusType.Burn, 2, ctx));
            ctx.EndPlayerTurn();
            ctx.StartPlayerTurn();
            Assert.Less(ctx.Player.CurrentHP, 20);
            policy.PlayMainPhase(ctx, 4);
            Assert.AreEqual(UnitCommand.Defend, ctx.Allies.Single().Command);
        }

        // ---------- 희생 허용 조건 ----------

        [Test]
        public void V2_SacrificesWhenGainMakesUnaffordableCardPlayable()
        {
            // 토큰 Lv1 희생 +1 → Crystal 3 → 리치(Lv3, 비용 3)를 낼 수 있다
            foreach (var name in new[] { V1, V2 })
            {
                var ctx = Scene(new[] { "NEC_MON_011" }, null, 2, token: true);
                var p = PlayOne(ctx, name);
                Assert.AreEqual(1, p.Tally.Sacrifices, name);
            }
        }

        [Test]
        public void V2_DoesNotSacrificeWhenGainIsNotEnough()
        {
            // 토큰 희생 +1 → Crystal 2 < 리치 비용 3. v1은 바치고 v2는 남긴다
            var v1 = Scene(new[] { "NEC_MON_011" }, null, 1, token: true);
            Assert.AreEqual(1, PlayOne(v1, V1).Tally.Sacrifices, "v1 동작 유지");
            var v2 = Scene(new[] { "NEC_MON_011" }, null, 1, token: true);
            Assert.AreEqual(0, PlayOne(v2, V2).Tally.Sacrifices);
            Assert.AreEqual(1, v2.Allies.Count(a => !a.IsDead));
        }

        [Test]
        public void V2_KeepsAttackerForSpell_ButSacrificesZeroAtkForSpell()
        {
            // 죽음의 소용돌이(비용 2), Crystal 1. 뼈 병사(Lv1, ATK 3, HP 10)는 소모용이 아니다
            var v1 = Scene(new[] { "NEC_ACT_003" }, "NEC_MON_001", 1);
            Assert.AreEqual(1, PlayOne(v1, V1).Tally.Sacrifices, "v1은 공격 가능한 아군도 바친다");
            var v2 = Scene(new[] { "NEC_ACT_003" }, "NEC_MON_001", 1);
            Assert.AreEqual(0, PlayOne(v2, V2).Tally.Sacrifices, "v2는 공격 가능한 아군을 스킬·액션에 쓰지 않는다");
            // 수정 골렘 파편(ATK 0, 소모용)은 스킬·액션을 위해 바칠 수 있다 (보급 마차는 Soulbound라 희생 불가)
            var zeroAtk = Scene(new[] { "NEC_ACT_003" }, "NEU_MON_001", 1);
            Assert.AreEqual(1, PlayOne(zeroAtk, V2).Tally.Sacrifices);
        }

        [Test]
        public void V2_AllowsHigherLevelReplacement_BlocksSameLevelSwap()
        {
            // 뼈 병사 Lv1 희생 +1 → Crystal 2 → 뼈 골렘 Lv2 소환 가능: 상위 교체는 허용
            var up = Scene(new[] { "NEC_MON_008" }, "NEC_MON_001", 1);
            Assert.AreEqual(1, PlayOne(up, V2).Tally.Sacrifices);
            // 같은 Lv1(저주받은 해골)로 바꾸는 희생은 막는다. v1은 바친다
            var sameV1 = Scene(new[] { "NEC_MON_003" }, "NEC_MON_001", 0);
            Assert.AreEqual(1, PlayOne(sameV1, V1).Tally.Sacrifices);
            var sameV2 = Scene(new[] { "NEC_MON_003" }, "NEC_MON_001", 0);
            Assert.AreEqual(0, PlayOne(sameV2, V2).Tally.Sacrifices);
            // ATK 0 대상(수정 골렘 파편)을 ATK 있는 같은 레벨 몬스터로 바꾸는 것은 허용
            var zero = Scene(new[] { "NEC_MON_003" }, "NEU_MON_001", 0);
            Assert.AreEqual(1, PlayOne(zero, V2).Tally.Sacrifices);
        }

        [Test]
        public void V2_DoesNotLoopSummonSacrifice()
        {
            // 만석이 아닌 칸에서 같은 Lv1 두 장: v1은 행동 8회 동안 소환·희생을 되풀이하고 v2는 희생하지 않는다
            var v1 = Scene(new[] { "NEC_MON_003", "NEC_MON_004", "NEC_MON_006" }, "NEC_MON_001", 0);
            var p1 = PlayOne(v1, V1, actions: 8);
            var v2 = Scene(new[] { "NEC_MON_003", "NEC_MON_004", "NEC_MON_006" }, "NEC_MON_001", 0);
            var p2 = PlayOne(v2, V2, actions: 8);
            Assert.Greater(p1.Tally.Sacrifices, 0);
            Assert.AreEqual(0, p2.Tally.Sacrifices);
        }

        [Test]
        public void V2_KeepsCardBasedSacrificeAndPriorityOrder()
        {
            // NEC 시너지: 피의 의식(카드로 하는 희생)은 v1과 같이 공격보다 먼저 (첫 희생 보너스 1)
            foreach (var name in new[] { V1, V2 })
            {
                var ctx = Scene(new[] { "NEC_ACT_001", "HOL_SKL_003" }, null, 3, token: true);
                ctx.Relics.Add("REL_BLOOD_CHALICE");
                ctx.FirstSacrificeBonus = 1;
                PlayOne(ctx, name);
                Assert.IsFalse(ctx.Player.Deck.Hand.Any(c => c.CardId == "NEC_ACT_001"), name);
                Assert.IsTrue(ctx.Player.Deck.Hand.Any(c => c.CardId == "HOL_SKL_003"), name);
            }
            // 처치가 Lv3 소환보다 먼저 (v1과 같은 순서)
            var kill = Scene(new[] { "HOL_SKL_003", "NEC_MON_011" }, null, 3);
            kill.Enemies[0].CurrentHP = 2;
            PlayOne(kill, V2);
            Assert.IsFalse(kill.Player.Deck.Hand.Any(c => c.CardId == "HOL_SKL_003"));
        }

        // ---------- 보상 조건 ----------

        static int Pick(string policy, string[] deck, params string[] choices) =>
            PolicyFactory.Create(policy, "NEC", 1).ChooseRewardCard(StageOneBattleSim.Loaded().Cards, "NEC", deck, choices);

        [Test]
        public void V2_Reward_CopyCapAndSkip()
        {
            string[] none = { "NEC_MON_001" };
            // 둘 다 0장이면 v1과 같이 희귀도 우선
            Assert.AreEqual(1, Pick(V2, none, "NEC_MON_003", "NEC_ACT_004"));
            // 1장이면 아직 고를 수 있지만 보유 수가 적은 후보가 먼저다 (보유 수 → 희귀도 순서)
            Assert.AreEqual(0, Pick(V2, new[] { "NEC_ACT_004" }, "NEC_MON_003", "NEC_ACT_004"));
            Assert.AreEqual(0, Pick(V2, new[] { "NEC_ACT_004" }, "NEC_ACT_004"), "1장이면 유일 후보로 선택 가능");
            // 2장이면 제외. v1은 계속 고른다
            string[] two = { "NEC_ACT_004", "NEC_ACT_004" };
            Assert.AreEqual(1, Pick(V1, two, "NEC_MON_003", "NEC_ACT_004"));
            Assert.AreEqual(0, Pick(V2, two, "NEC_MON_003", "NEC_ACT_004"));
            // 강화 여부와 무관하게 카드 ID로 센다 (덱은 ID 목록으로 들어온다)
            // 모든 후보가 2장이면 건너뛰기
            Assert.AreEqual(-1, Pick(V2, new[] { "NEC_MON_003", "NEC_MON_003", "NEC_ACT_004", "NEC_ACT_004" }, "NEC_MON_003", "NEC_ACT_004"));
        }

        [Test]
        public void V2_Reward_HighCostDeprioritizedOnlyWhenDeckHasTwo()
        {
            // 덱에 비용 3 이상 2장(리치·뼈의 군주) → 비용 3 생명력 흡수(R)보다 비용 2 망자의 군대(U)
            string[] heavy = { "NEC_MON_011", "NEC_MON_012" };
            Assert.AreEqual(1, Pick(V1, heavy, "NEC_ACT_002", "NEC_ACT_004"), "v1은 희귀도");
            Assert.AreEqual(0, Pick(V2, heavy, "NEC_ACT_002", "NEC_ACT_004"));
            // 1장뿐이면 v1과 같이 희귀도
            Assert.AreEqual(1, Pick(V2, new[] { "NEC_MON_011" }, "NEC_ACT_002", "NEC_ACT_004"));
            // 고비용만 남으면 그 카드를 고른다
            Assert.AreEqual(1, Pick(V2, new[] { "NEC_MON_011", "NEC_MON_012", "NEC_ACT_002", "NEC_ACT_002" }, "NEC_ACT_002", "NEC_ACT_004"));
        }

        [Test]
        public void V2_Reward_ClassFirstThenCopiesThenRarityThenId()
        {
            // 클래스 카드가 다른 클래스 R보다 먼저
            Assert.AreEqual(0, Pick(V2, new string[0], "NEC_MON_003", "HOL_MON_011"));
            // 같은 희귀도·클래스: 보유 수 적은 쪽, 같으면 ID ordinal
            Assert.AreEqual(1, Pick(V2, new[] { "NEC_MON_003" }, "NEC_MON_003", "NEC_MON_004"));
            Assert.AreEqual(0, Pick(V2, new string[0], "NEC_MON_003", "NEC_MON_004"));
            Assert.AreEqual(Pick(V2, new string[0], "NEC_MON_004", "NEC_MON_003"), 1, "순서와 무관하게 같은 카드");
        }

        [Test]
        public void Registry_V3RemainsExplicitlySelectable()
        {
            const string policyName = "RULE-GREEDY-v3";
            string path = Path.Combine(Path.GetTempPath(), "dl-v3-registry-" + System.Guid.NewGuid().ToString("N") + ".json");
            var args = new[] { "--class", "NEC", "--scope", "battle", "--output", path };
            Assert.AreEqual(policyName, PolicyFactory.Create(policyName, "NEC", 1).Name);
            Assert.AreEqual(policyName, SimOptions.Parse(args.Concat(new[] { "--policy", policyName }).ToArray(), out _).Policy);
            Assert.AreEqual("v3", PolicyFactory.VersionOf(policyName));
            Assert.AreEqual("official", PolicyFactory.RoleOf(policyName));
        }

        [TestCase(V2, 100, 69, true, "upgrade", 69)]
        [TestCase(V2, 100, 70, true, "upgrade", 70)]
        [TestCase(V2, 100, 71, true, "upgrade", 71)]
        [TestCase(V2, 80, 55, true, "upgrade", 55)]
        [TestCase(V2, 80, 56, true, "upgrade", 56)]
        [TestCase(V2, 80, 57, true, "upgrade", 57)]
        [TestCase(V2, 85, 59, true, "upgrade", 59)]
        [TestCase(V2, 85, 60, true, "upgrade", 60)]
        [TestCase(V2, 75, 53, true, "upgrade", 53)]
        [TestCase(V2, 75, 52, true, "upgrade", 52)]
        [TestCase(V2, 80, 76, false, "heal", 80)]
        [TestCase(V2, 80, 80, true, "upgrade", 80)]
        [TestCase(V2, 80, 80, false, "continue", 80)]
        [TestCase(V2, 80, 23, true, "heal", 47)]
        [TestCase(V2, 80, 24, true, "upgrade", 24)]
        [TestCase(PolicyFactory.OfficialPolicyV3, 100, 69, true, "heal", 99)]
        [TestCase(PolicyFactory.OfficialPolicyV3, 100, 70, true, "upgrade", 70)]
        [TestCase(PolicyFactory.OfficialPolicyV3, 100, 71, true, "upgrade", 71)]
        [TestCase(PolicyFactory.OfficialPolicyV3, 80, 55, true, "heal", 79)]
        [TestCase(PolicyFactory.OfficialPolicyV3, 80, 56, true, "upgrade", 56)]
        [TestCase(PolicyFactory.OfficialPolicyV4, 80, 55, true, "heal", 79)]
        [TestCase(PolicyFactory.OfficialPolicyV4, 80, 56, true, "upgrade", 56)]
        [TestCase(PolicyFactory.OfficialPolicyV3, 80, 57, true, "upgrade", 57)]
        [TestCase(PolicyFactory.OfficialPolicyV3, 85, 59, true, "heal", 84)]
        [TestCase(PolicyFactory.OfficialPolicyV3, 85, 60, true, "upgrade", 60)]
        [TestCase(PolicyFactory.OfficialPolicyV3, 75, 53, true, "upgrade", 53)]
        [TestCase(PolicyFactory.OfficialPolicyV3, 75, 52, true, "heal", 74)]
        [TestCase(PolicyFactory.OfficialPolicyV3, 80, 76, false, "heal", 80)]
        [TestCase(PolicyFactory.OfficialPolicyV3, 80, 80, true, "upgrade", 80)]
        [TestCase(PolicyFactory.OfficialPolicyV3, 80, 80, false, "continue", 80)]
        [TestCase(PolicyFactory.OfficialPolicyV3, 80, 23, true, "heal", 47)]
        [TestCase(PolicyFactory.OfficialPolicyV3, 80, 24, true, "heal", 48)]
        [TestCase(V1, 80, 23, true, "heal", 47)]
        [TestCase(V1, 80, 24, true, "upgrade", 24)]
        [TestCase(V1, 80, 25, true, "upgrade", 25)]
        public void Rest_UsesVersionedThresholdAndPersistsChosenResult(
            string policy, int maxHp, int hp, bool canUpgrade, string action, int hpAfter)
        {
            var data = DesignDataFiles.Load();
            var run = RunFlow.NewRun("REST-VERSION", 500000, "NEC", maxHp,
                ClassSelectionFlow.StartDeck("NEC"), System.Array.Empty<string>(), mode: RunMode.FiveFloors);
            run.StageIndex = 7;
            run.CurrentHp = hp;
            if (!canUpgrade)
                foreach (var card in run.Deck) card.Upgraded = true;

            string directory = Path.Combine(Path.GetTempPath(), "dl-rest-v3-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var store = new SaveFileStore(directory, data);
                Assert.IsTrue(store.SaveRun(RunSave.Capture(run, RunSavePhase.Map)));
                var trace = new System.Collections.Generic.List<TraceEntry>();
                var restored = MapActions.PlayRest(store, data, PolicyFactory.Create(policy, "NEC", 1),
                    run, new RunMapSession(run, data), out string status, out string reason, trace);
                Assert.IsNull(status, reason);
                Assert.AreEqual(action, trace.Single(e => e.Kind == "rest").Action);
                Assert.AreEqual(hpAfter, restored.CurrentHp);
                Assert.AreEqual(9, restored.Node);
                Assert.AreEqual(canUpgrade ? (action == "upgrade" ? 1 : 0) : run.Deck.Count,
                    restored.Deck.Count(card => card.Upgraded));
                var reread = store.RestoreRun(store.LoadRun());
                Assert.AreEqual(9, reread.Node);
                Assert.AreEqual(hpAfter, reread.CurrentHp);
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        // ---------- 등록·기록·재현 ----------

        [Test]
        public void Registry_ExplicitV1AndV2PreserveTheirIdentity()
        {
            Assert.AreEqual("RULE-GREEDY-v2", PolicyFactory.OfficialPolicyV2);
            Assert.AreEqual("RULE-GREEDY-v1", PolicyFactory.OfficialPolicyV1);
            Assert.IsTrue(PolicyFactory.Known(V1));
            Assert.IsTrue(PolicyFactory.Known(V2));
            Assert.IsTrue(PolicyFactory.IsOfficial(V1));
            Assert.IsTrue(PolicyFactory.IsOfficial(V2));
            Assert.AreEqual("v1", PolicyFactory.VersionOf(V1));
            Assert.AreEqual("v2", PolicyFactory.VersionOf(V2));
            Assert.AreEqual("official", PolicyFactory.RoleOf(V2));
            Assert.AreEqual("comparison", PolicyFactory.RoleOf("class-v1"));
            Assert.AreEqual(V1, PolicyFactory.Create(V1, "NEC", 1).Name);
            Assert.AreEqual(V2, PolicyFactory.Create(V2, "NEC", 1).Name);
        }

        static SimReport FullRun(string policy, long seed)
        {
            string output = Path.Combine(Path.GetTempPath(), "dl-v2-" + System.Guid.NewGuid().ToString("N") + ".json");
            return new RunSimulator().Run(new SimOptions
            {
                ClassId = "NEC", Seed = seed, Snapshot = "M2", Scope = "floor", MaxFloor = 5, MaxTurns = 30,
                MaxActions = SimBot.DefaultActionCap, Policy = policy, OutputPath = output
            });
        }

        [Test]
        public void FullRun_V1BaselineAndV2_MatchRecordedOutcomes_AndRepeat()
        {
            // QA-BALANCE-01 v1 공식 시드 100000(NEC, M2): 40노드 패배. DESIGN-19A 후보 C 같은 시드: 45노드 승리
            var v1 = FullRun(V1, 100000);
            Assert.AreEqual(("Defeat", 40), (v1.Status, v1.Run.NodesCompleted));
            Assert.AreEqual(V1, v1.Policy);
            var v2 = FullRun(V2, 100000);
            Assert.AreEqual(("RunVictory", 45), (v2.Status, v2.Run.NodesCompleted));
            Assert.AreEqual(V2, v2.Policy);
            var again = FullRun(V2, 100000);
            Assert.AreEqual(v2.Battles.Count, again.Battles.Count);
            Assert.AreEqual(v2.Run.GainedCards, again.Run.GainedCards);
            Assert.AreEqual(v2.ChoiceTrace.Count, again.ChoiceTrace.Count);
        }
    }
}
