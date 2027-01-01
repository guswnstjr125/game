using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DarkLegion.Core;
using DarkLegion.Sim;
using NUnit.Framework;

namespace DarkLegion.Core.Tests
{
    /// <summary>
    /// IMP-062 W16·FV-05: 장기 전투(라운드 20 이상)와 상태 반복을 따로 감지하고, 어느 쪽도 승패를 바꾸지 않는지 확인한다.
    /// 반복 전투는 실제 Core 엔진을 돌리되 체력과 덱만 고정해 만든다. 이 전투는 감지 시험용이며 완주나 통계 근거가 아니다.
    /// </summary>
    [TestFixture]
    public sealed class Imp062BattleProgressTests
    {
        private static readonly OfficialProductCatalog Catalog = DesignDataFiles.LoadOfficial();

        // ---------- 실제 엔진에서의 반복 ----------

        [Test]
        public void StalledBattle_RepeatsAreDetected_WhileRoundAndEventNumbersKeepRising()
        {
            var resultHashes = new List<string>();
            var boards = new List<string>();
            var stalled = RunStalled(turnCap: 36, onObserve: (ctx, value) =>
            {
                resultHashes.Add(OfficialStateComparer.CaptureBattle(ctx).SummaryHash);
                boards.Add(value.BoardHash);
            });

            Assert.That(stalled.Progress.ExactRepeatCount + stalled.Progress.BoardOnlyRepeatCount, Is.GreaterThan(20), Text(stalled.Progress));
            Assert.That(stalled.Progress.ExactRepeatCount, Is.GreaterThan(0), "난수를 쓰지 않는 정체는 확정 반복이어야 한다: " + Text(stalled.Progress));
            var first = stalled.Progress.Repeats.First(r => r.Kind == OfficialStateRepeatKind.ExactState);
            Assert.That(first.Again.Round, Is.GreaterThan(first.First.Round), "반복 위치는 더 늦은 라운드다");
            Assert.That(boards.Distinct().Count(), Is.LessThan(boards.Count));
            Assert.That(resultHashes, Is.Unique, "결과 해시는 반복에서도 늘 달라 감지에 쓸 수 없다");
        }

        [Test]
        public void StalledBattle_Past30Rounds_IsUnfinishedByCap_NeverDefeatOrForfeit()
        {
            var stalled = RunStalled(turnCap: 36);
            Assert.Multiple(() =>
            {
                Assert.That(stalled.Result.Outcome, Is.EqualTo(OfficialSimOutcome.Unfinished));
                Assert.That(stalled.Result.Termination.CapKind, Is.EqualTo(OfficialSafetyCapKind.BattleTurn));
                Assert.That(stalled.Progress.Rounds, Is.EqualTo(37), "30라운드를 지나도 게임이 끝내지 않는다");
                Assert.That(stalled.Policy.DecisionsWithoutForfeit, Is.Zero, "모든 선택 시점에서 포기할 수 있어야 한다");
                Assert.That(stalled.Policy.Decisions, Is.GreaterThanOrEqualTo(36));
            });
        }

        [Test]
        public void NormalBattle_WithTheSamePolicy_HasNoRepeat_AndEndsInARuleDefeat()
        {
            var monitor = new OfficialBattleProgressMonitor();
            var result = new OfficialCoreSimulator(Catalog).RunBattleWithProgress(Request(200), new EndTurnPolicy(), monitor);
            var progress = monitor.Battles.Single();
            Assert.Multiple(() =>
            {
                Assert.That(result.Outcome, Is.EqualTo(OfficialSimOutcome.Defeat), result.EndReason);
                Assert.That(result.EndReason, Is.EqualTo("HPDepleted"));
                Assert.That(progress.IsFullyObserved, Is.True, progress.ObservationFailure);
                Assert.That(progress.ObservationCount, Is.GreaterThan(3));
                Assert.That(progress.ExactRepeatCount, Is.Zero, Text(progress));
                Assert.That(progress.BoardOnlyRepeatCount, Is.Zero, Text(progress));
            });
        }

        [TestCase(18, 19, false)]
        [TestCase(19, 20, true)]
        [TestCase(20, 21, true)]
        public void LongBattle_StartsAtRound20(int cap, int rounds, bool isLong)
        {
            var progress = RunStalled(cap).Progress;
            Assert.That((progress.Rounds, progress.IsLongBattle), Is.EqualTo((rounds, isLong)));
        }

        [Test]
        public void LongBattle_AndRepeat_AreIndependentFacts()
        {
            var shortStall = RunStalled(12).Progress;
            Assert.That((shortStall.IsLongBattle, shortStall.ExactRepeatCount > 0), Is.EqualTo((false, true)), "짧아도 반복은 반복이다: " + Text(shortStall));
            // 같은 길이라도 상태가 계속 바뀌면 장기 전투일 뿐 반복이 아니다.
            int n = 0;
            var monitor = Frozen(ctx => new OfficialBattleSignatureValue("board" + n++, "rng"));
            Run(monitor, 24);
            var changing = monitor.Battles.Single();
            Assert.That((changing.IsLongBattle, changing.ExactRepeatCount, changing.BoardOnlyRepeatCount), Is.EqualTo((true, 0, 0)));
        }

        /// <summary>
        /// 아군·특성·함정·보스 단계가 있는 전투에서도 숨은 증가 값이 반복을 가리지 않는지 본다.
        /// 처음에는 손패로 판을 만들고, 그 뒤에는 턴만 넘기며 체력과 덱을 되돌린다.
        /// </summary>
        [Test]
        public void EveryOfficialEncounter_WithAllies_StalledBattleIsSeenAsRepeat([Values("NEC", "ELE", "BEA", "HOL")] string classId)
        {
            var missed = new List<string>();
            int withAllies = 0;
            foreach (string encounterId in Catalog.Combat.Encounters.Select(e => e.Id))
            {
                string lastBoard = null, previousBoard = null;
                int allies = 0;
                var monitor = new OfficialBattleProgressMonitor(ctx =>
                {
                    ctx.Player.CurrentHP = ctx.Player.MaxHP.FinalValue;
                    foreach (var u in ctx.Allies.Cast<RuntimeUnit>().Concat(ctx.Enemies)) u.CurrentHP = u.MaxHP.FinalValue;
                    if (ctx.Turn > 3) Freeze(ctx);
                    allies = Math.Max(allies, ctx.Allies.Count);
                    var value = OfficialBattleStateSignature.Capture(ctx);
                    (previousBoard, lastBoard) = (lastBoard, value.BoardText);
                    return value;
                });
                var result = new OfficialCoreSimulator(Catalog).RunBattleWithProgress(
                    new OfficialBattleSimRequest { ClassId = classId, EncounterId = encounterId, MaxBattleTurnsSafetyLimit = 40 }, new OpenThenEndTurnPolicy(classId), monitor);
                var p = monitor.Battles.Single();
                if (allies > 0) withAllies++;
                if (p.IsFullyObserved && p.ExactRepeatCount + p.BoardOnlyRepeatCount > 0) continue;
                missed.Add(encounterId + " " + result.Outcome + " " + Text(p) + "\n" + FirstDifference(previousBoard, lastBoard));
            }
            Assert.That(missed, Is.Empty, string.Join("\n", missed));
            Assert.That(withAllies, Is.EqualTo(Catalog.Combat.Encounters.Count), "모든 조우에서 아군이 나온 상태로 정체시켜야 시험이 성립한다");
        }

        // ---------- 서명: 무시해도 되는 차이와 무시하면 안 되는 차이 ----------

        [Test]
        public void Signature_IgnoresOnlyEverIncreasingNumbers()
        {
            Inspect(ctx =>
            {
                string before = OfficialBattleStateSignature.Capture(ctx).ExactHash;
                foreach (string name in new[] { "_choiceSequence", "_nextUnitNameSequence", "_nextDamageGroupId" }) Bump(ctx, name);
                Bump(ctx, "<MetaCardsPlayed>k__BackingField");
                Assert.That(OfficialBattleStateSignature.Capture(ctx).ExactHash, Is.EqualTo(before), "발급 번호와 통계만 커진 상태는 같은 상태다");
            });
        }

        private static readonly (string Name, Action<BattleContext> Change, bool BoardToo)[] RealChanges =
        {
            ("플레이어 체력", c => c.Player.CurrentHP--, true),
            ("적 체력", c => c.Enemies[0].CurrentHP--, true),
            ("방어막", c => c.Player.Shield++, true),
            ("적 상태이상", c => c.Enemies[0].Statuses.Apply(StatusType.Burn, 1, c), true),
            ("뽑을 덱 순서", c => Swap(Pile(c, "_draw")), true),
            ("손패 구성", c => Move(Pile(c, "_hand"), Pile(c, "_discard")), true),
            ("버린 덱과 뽑을 덱", c => Move(Pile(c, "_draw"), Pile(c, "_discard")), true),
            ("적 소환 시도 수", c => Actor(c).GetType().GetField("SummonAttempts").SetValue(Actor(c), 3), true),
            ("난수 상태", c => c.Random.Next(0, 2), false)
        };

        [Test]
        public void Signature_SeesEveryRealChange([Range(0, 8)] int index)
        {
            var (name, change, boardToo) = RealChanges[index];
            Inspect(ctx =>
            {
                var before = OfficialBattleStateSignature.Capture(ctx);
                Assert.That(OfficialBattleStateSignature.Capture(ctx).ExactHash, Is.EqualTo(before.ExactHash), "대조군: 바꾸지 않으면 같다");
                change(ctx);
                var after = OfficialBattleStateSignature.Capture(ctx);
                Assert.That(after.ExactHash, Is.Not.EqualTo(before.ExactHash), name);
                Assert.That(after.BoardHash != before.BoardHash, Is.EqualTo(boardToo), name + ": 판과 난수는 나눠 기록한다");
            });
        }

        [Test]
        public void Signature_SeesTheNextBossStep()
        {
            Inspect(ctx =>
            {
                string before = OfficialBattleStateSignature.Capture(ctx).BoardHash;
                var step = Actor(ctx).GetType().GetField("Step");
                step.SetValue(Actor(ctx), (int)step.GetValue(Actor(ctx)) + 1);
                Assert.That(OfficialBattleStateSignature.Capture(ctx).BoardHash, Is.Not.EqualTo(before), "판이 같아 보여도 보스의 다음 행동이 다르면 다른 상태다");
            }, "ENC.F5.B1", 2);
        }

        [Test]
        public void Signature_DoesNotChangeBattleOrRandom()
        {
            Inspect(ctx =>
            {
                string before = OfficialStateComparer.CaptureBattle(ctx).SummaryHash;
                OfficialBattleStateSignature.Capture(ctx);
                Assert.That(OfficialStateComparer.CaptureBattle(ctx).SummaryHash, Is.EqualTo(before));
            });
        }

        [Test]
        public void SignatureRules_AllPointAtRealFields_AndStateReasons()
        {
            var fields = new HashSet<string>(typeof(BattleContext).Assembly.GetTypes()
                .Where(t => t.Namespace == typeof(BattleContext).Namespace).SelectMany(t => OfficialBattleStateSignature.FieldsOf(t)).Select(f => f.DeclaringType + "." + f.Name), StringComparer.Ordinal);
            Assert.That(OfficialBattleStateSignature.Rules.Keys.Where(k => !fields.Contains(k)), Is.Empty, "이름이 바뀌거나 사라진 필드의 예외 규칙");
            Assert.That(OfficialBattleStateSignature.Rules.Where(p => string.IsNullOrWhiteSpace(p.Value.Reason)).Select(p => p.Key), Is.Empty);
        }

        // ---------- 관측기 ----------

        [Test]
        public void Monitor_SeparatesExactRepeatFromBoardOnly_AndReportsPositions()
        {
            int n = 0;
            var states = new[] { ("A", "1"), ("B", "2"), ("A", "3"), ("A", "1") };
            var monitor = Frozen(ctx => { var s = states[Math.Min(n++, 3)]; return new OfficialBattleSignatureValue(s.Item1, s.Item2); });
            Run(monitor, 4);
            var p = monitor.Battles.Single();
            Assert.That((p.ExactRepeatCount, p.BoardOnlyRepeatCount), Is.EqualTo((1, 1)), Text(p));
            Assert.That(p.Repeats.Select(r => r.Kind + ":" + r.First + ">" + r.Again), Is.EqualTo(new[] { "BoardOnly:R1A0>R3A0", "ExactState:R1A0>R4A0" }));
        }

        [Test]
        public void Monitor_ObservationFailure_IsReported_NotReadAsNoRepeat()
        {
            var monitor = new OfficialBattleProgressMonitor(ctx => throw new InvalidOperationException("boom"));
            var result = Run(monitor, 3);
            var p = monitor.Battles.Single();
            Assert.That(p.IsFullyObserved, Is.False);
            Assert.That(p.ObservationFailure, Does.Contain("boom"));
            Assert.That(result.Outcome, Is.EqualTo(OfficialSimOutcome.Unfinished), "관측 실패가 전투를 멈추거나 오류로 바꾸지 않는다");
        }

        // ---------- 도구 ----------

        private static string Text(OfficialBattleProgressRecord p) =>
            $"rounds={p.Rounds} obs={p.ObservationCount} exact={p.ExactRepeatCount} board={p.BoardOnlyRepeatCount} fail={p.ObservationFailure} [{string.Join(", ", p.Repeats.Select(r => r.Kind + " " + r.First + ">" + r.Again))}]";

        private static string FirstDifference(string a, string b)
        {
            if (a == null || b == null) return "-";
            int i = 0;
            while (i < a.Length && i < b.Length && a[i] == b[i]) i++;
            string Cut(string s) => s.Substring(Math.Max(0, i - 120), Math.Min(200, s.Length - Math.Max(0, i - 120)));
            return i == a.Length && i == b.Length ? "same" : "  A " + Cut(a) + "\n  B " + Cut(b);
        }

        private static OfficialBattleSimRequest Request(int turnCap) => new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", MaxBattleTurnsSafetyLimit = turnCap };

        private sealed class Stalled { public OfficialSimResult Result; public OfficialBattleProgressRecord Progress; public EndTurnPolicy Policy; }

        private static Stalled RunStalled(int turnCap, Action<BattleContext, OfficialBattleSignatureValue> onObserve = null)
        {
            var monitor = Frozen(ctx =>
            {
                var value = OfficialBattleStateSignature.Capture(ctx);
                onObserve?.Invoke(ctx, value);
                return value;
            });
            var policy = new EndTurnPolicy();
            var result = Run(monitor, turnCap, policy);
            var progress = monitor.Battles.Single();
            Assert.That(progress.IsFullyObserved, Is.True, progress.ObservationFailure);
            return new Stalled { Result = result, Progress = progress, Policy = policy };
        }

        /// <summary>관측할 때마다 체력과 덱을 되돌려 전투를 정체시키는 관측기.</summary>
        private static OfficialBattleProgressMonitor Frozen(Func<BattleContext, OfficialBattleSignatureValue> signature) =>
            new OfficialBattleProgressMonitor(ctx => { Freeze(ctx); return signature(ctx); });

        private static OfficialSimResult Run(OfficialBattleProgressMonitor monitor, int turnCap, IOfficialSimulationPolicy policy = null) =>
            new OfficialCoreSimulator(Catalog).RunBattleWithProgress(Request(turnCap), policy ?? new EndTurnPolicy(), monitor);

        private static void Freeze(BattleContext ctx)
        {
            ctx.Player.CurrentHP = ctx.Player.MaxHP.FinalValue;
            foreach (string pile in new[] { "_draw", "_discard" }) Pile(ctx, pile).Clear();
            var hand = Pile(ctx, "_hand");
            if (hand.Count > 1) hand.RemoveRange(1, hand.Count - 1);
        }

        /// <summary>실제 전투의 한 라운드(기본 3라운드째) 상태를 꺼내 검사한다.</summary>
        private static void Inspect(Action<BattleContext> check, string encounterId = "ENC.F1.N1", int round = 3)
        {
            bool done = false;
            Exception failure = null;
            var monitor = new OfficialBattleProgressMonitor(ctx =>
            {
                if (!done && ctx.Turn == round)
                {
                    done = true;
                    try { check(ctx); }
                    catch (Exception ex) { failure = ex; }
                }
                return new OfficialBattleSignatureValue(ctx.Turn.ToString(), "");
            });
            new OfficialCoreSimulator(Catalog).RunBattleWithProgress(new OfficialBattleSimRequest { EncounterId = encounterId, MaxBattleTurnsSafetyLimit = round }, new EndTurnPolicy(), monitor);
            Assert.That(done, Is.True, "그 라운드까지 가야 시험이 성립한다");
            if (failure != null) throw new AssertionException(failure.Message, failure);
        }

        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static void Bump(BattleContext ctx, string field)
        {
            var f = typeof(BattleContext).GetField(field, Any);
            Assert.That(f, Is.Not.Null, field);
            f.SetValue(ctx, Convert.ChangeType(Convert.ToInt64(f.GetValue(ctx)) + 7, f.FieldType));
        }

        private static List<RuntimeCard> Pile(BattleContext ctx, string name) => (List<RuntimeCard>)typeof(RuntimeDeck).GetField(name, Any).GetValue(ctx.Player.Deck);

        private static void Swap(List<RuntimeCard> pile)
        {
            int j = pile.FindIndex(c => c.CardId != pile[0].CardId);
            Assert.That(j, Is.GreaterThan(0), "서로 다른 카드 두 장이 있어야 한다");
            (pile[0], pile[j]) = (pile[j], pile[0]);
        }

        private static void Move(List<RuntimeCard> from, List<RuntimeCard> to)
        {
            Assert.That(from, Is.Not.Empty);
            to.Add(from[0]);
            from.RemoveAt(0);
        }

        private static object Actor(BattleContext ctx)
        {
            var actors = (System.Collections.IDictionary)typeof(OfficialEnemyRuntime).GetField("_actors", Any).GetValue(ctx.OfficialCombat);
            return actors[ctx.Enemies[0]];
        }

        /// <summary>처음 여덟 장까지만 카드를 내고 그 뒤에는 공격 없이 턴만 넘긴다.</summary>
        private sealed class OpenThenEndTurnPolicy : IOfficialSimulationPolicy
        {
            private int _played;
            public OpenThenEndTurnPolicy(string classId) => PolicyId = "test-open-" + classId;
            public string PolicyId { get; }
            public string PolicyVersion => "1.0";
            public void BeginRun(OfficialSimRunContext context) { }
            public void BeginBattle(OfficialSimBattleContext context) { }

            public OfficialSimCommand SelectCommand(OfficialSimState state, IReadOnlyList<OfficialSimCommand> legal)
            {
                var play = _played < 8 ? legal.FirstOrDefault(c => c.Kind == OfficialSimCommandKind.PlayCard) : null;
                if (play != null) { _played++; return play; }
                return legal.FirstOrDefault(c => c.Kind == OfficialSimCommandKind.EndTurn) ?? legal.First(c => c.Kind != OfficialSimCommandKind.Forfeit);
            }
        }

        /// <summary>싸우지 않고 턴만 넘기는 시험용 정책.</summary>
        private sealed class EndTurnPolicy : IOfficialSimulationPolicy
        {
            public int Decisions;
            public int DecisionsWithoutForfeit;
            public string PolicyId => "test-end-turn";
            public string PolicyVersion => "1.0";
            public void BeginRun(OfficialSimRunContext context) { }
            public void BeginBattle(OfficialSimBattleContext context) { }

            public OfficialSimCommand SelectCommand(OfficialSimState state, IReadOnlyList<OfficialSimCommand> legal)
            {
                Decisions++;
                if (legal.All(c => c.Kind != OfficialSimCommandKind.Forfeit)) DecisionsWithoutForfeit++;
                return legal.FirstOrDefault(c => c.Kind == OfficialSimCommandKind.EndTurn) ?? legal.First(c => c.Kind != OfficialSimCommandKind.Forfeit);
            }
        }
    }
}
