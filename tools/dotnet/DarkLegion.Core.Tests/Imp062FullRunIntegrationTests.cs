using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using DarkLegion.Sim;
using NUnit.Framework;

namespace DarkLegion.Core.Tests
{
    /// <summary>
    /// IMP-062: 공식 4클래스 × 3정책 전체 런, 45칸 완주, 종료 분류, 저장·복원·정산, 재현성, 통계 연결.
    /// "실행 자격"(끝까지 오류 없이 돌고 표본으로 받아들여짐)과 "자연 완주"(45칸 공식 승리)를 다른 시험으로 나눈다.
    /// </summary>
    [TestFixture]
    public sealed class Imp062FullRunIntegrationTests
    {
        private static readonly OfficialProductCatalog Catalog = DesignDataFiles.LoadOfficial();
        private static int Workers => Math.Max(1, Math.Min(4, Environment.ProcessorCount));

        private const long CombosSeed = 7L;
        private static readonly Lazy<OfficialFullRunReport> Combos = new Lazy<OfficialFullRunReport>(() =>
            OfficialFullRunSuite.Execute(CombosSeed, 1, Workers, verifyResume: true, catalog: Catalog, keepInputs: true));

        /// <summary>체력·승패를 건드리지 않고 공식 정책이 스스로 45칸을 마친 시드. 클래스마다 하나다. EXEC-04(BAL-04·05·4층 HP) 뒤 ELE 191·HOL 285는 44칸 종료라 완주 시드 ELE 4·HOL 67로 바꿨다.</summary>
        private static readonly (string ClassId, string PolicyId, long Seed)[] CompletionSeeds =
        {
            ("NEC", OfficialStrategyPolicyIds.Tempo, 4L),
            ("ELE", OfficialStrategyPolicyIds.Tempo, 4L), ("BEA", OfficialStrategyPolicyIds.Survive, 20L), ("HOL", OfficialStrategyPolicyIds.Survive, 67L)
        };

        private static readonly Lazy<OfficialFullRunReport> Completions = new Lazy<OfficialFullRunReport>(() =>
        {
            var runs = CompletionSeeds.AsParallel().AsOrdered().WithDegreeOfParallelism(Workers)
                .Select(c => OfficialFullRunSuite.RunOne(new OfficialCoreSimulator(Catalog), c.ClassId, c.PolicyId, c.Seed, true, out _)).ToArray();
            return new OfficialFullRunReport { ContentFingerprint = Catalog.ContentFingerprint, Runs = runs };
        });

        // ---------- V01 실행 자격 ----------

        [Test]
        public void TwelveCombos_RunToAnOfficialEnd_AndAreAcceptedAsSamples()
        {
            var report = Combos.Value;
            Assert.That(report.Runs.Select(r => r.ClassId + "/" + r.PolicyId).Distinct().Count(), Is.EqualTo(12));
            Assert.That(report.Failures, Is.Empty);
            Assert.That(report.Runs.All(r => r.IsNormalEnd && r.IsAcceptedFullRun && r.IsTcr1Valid), Is.True);
            Assert.That(report.Runs.Count(r => r.IsNaturalCompletion), Is.Zero, "이 시드의 런은 일찍 끝났다. 자격은 있어도 완주로 세면 안 된다");
            Assert.That((report.ErrorCount, report.UnfinishedCount, report.UnobservedBattleCount), Is.EqualTo((0, 0, 0)));
        }

        // ---------- V02 45칸 ----------

        [Test]
        public void EveryClass_CompletesAll45NodesNaturally()
        {
            var report = Completions.Value;
            Assert.That(report.Failures, Is.Empty);
            foreach (var r in report.Runs)
            {
                string id = r.RunId + "/" + r.PolicyId;
                Assert.That((r.Outcome, r.NodesCompleted, r.IsNaturalCompletion), Is.EqualTo((OfficialSimOutcome.Victory, 45, true)), id);
                Assert.That(r.ClearedFloors, Is.EqualTo(new[] { 1, 2, 3, 4, 5 }), id);
                Assert.That(r.Nodes.Count(n => n.Kind == NodeKind.Boss && n.Completed), Is.EqualTo(5), id + ": 층마다 보스");
            }
            Assert.That(report.Runs.Select(r => r.ClassId).Distinct(), Is.EquivalentTo(OfficialFullRunSuite.ClassIds));
        }

        [Test]
        public void EveryFloorAndNodeKindOnTheMap_IsCompleted_AndEveryRunCommandIsUsed()
        {
            var report = Completions.Value;
            Assert.That(OfficialRunSlotContract.CheckTemplate(Catalog.MapSlots), Is.Empty);
            foreach (var r in Combos.Value.Runs.Concat(report.Runs)) Assert.That(r.SlotIssues, Is.Empty, r.RunId + "/" + r.PolicyId);
            foreach (var r in report.Runs)
            {
                Assert.That(r.VisitedNodeIds, Is.EqualTo(Enumerable.Range(1, 5).SelectMany(f => Enumerable.Range(1, 9).Select(p => "F" + f + "-N" + p))), r.RunId);
                Assert.That(r.Nodes.Where(n => n.Kind == NodeKind.Shop).Select(n => (n.Floor, n.Position)), Is.EqualTo(new[] { (2, 6), (3, 6), (4, 6), (5, 6) }), r.RunId + ": 상점은 2~5층 6번에만 있다");
                Assert.That(r.Battles.Where(b => b.NodeId.EndsWith("-N9", StringComparison.Ordinal)).Select(b => b.EncounterId), Is.EqualTo(Enumerable.Range(1, 5).Select(f => "ENC.F" + f + ".B1")), r.RunId + ": 층마다 공식 보스");
            }
            var official = Combos.Value.Runs.Concat(report.Runs).ToArray();
            TestContext.WriteLine("공식 정책 런 명령: " + Text(official));
            Assert.That(MissingCommands(OfficialRunCommands, official), Is.Empty);
            foreach (var r in official) Assert.That(r.PolicyId, Does.StartWith("BOT-"), "시험용 정책의 표본을 섞지 않는다");
        }

        // ---------- FIX-03 슬롯 반례 ----------

        public enum SlotDamage { NoShopsOnFloors3To5, NoShopOnFloor4, ShopMovedToSlot4, NodeMissing, NodeDuplicated, BossMissing, KindsSwappedKeeping45, ShopOnFloor1, TwoMidRests, TemplateAndMapBothLoseAShop }

        [Test]
        public void SlotContract_RejectsEveryDamagedMap([Values] SlotDamage damage)
        {
            var map = Completions.Value.Runs[0].Nodes.Select(n => new OfficialRunSlot(n.Floor, n.Position, n.Kind)).ToList();
            var template = Catalog.MapSlots.ToList();
            Assert.That(OfficialRunSlotContract.CheckMap(template, map), Is.Empty, "대조군");
            int At(int f, int p) => map.FindIndex(n => n.Floor == f && n.Position == p);
            void Set(int f, int p, NodeKind kind) => map[At(f, p)] = new OfficialRunSlot(f, p, kind);
            int count = 45;
            switch (damage)
            {
                case SlotDamage.NoShopsOnFloors3To5: foreach (int f in new[] { 3, 4, 5 }) Set(f, 6, NodeKind.Event); break;
                case SlotDamage.NoShopOnFloor4: Set(4, 6, NodeKind.Event); break;
                case SlotDamage.ShopMovedToSlot4: { var old = map[At(3, 4)].Kind; Set(3, 4, NodeKind.Shop); Set(3, 6, old); break; }
                case SlotDamage.NodeMissing: map.RemoveAt(At(2, 7)); count = 44; break;
                case SlotDamage.NodeDuplicated: map.Add(map[At(2, 7)]); count = 46; break;
                case SlotDamage.BossMissing: Set(5, 9, NodeKind.Battle); break;
                case SlotDamage.KindsSwappedKeeping45: Set(1, 1, NodeKind.Elite); Set(1, 5, NodeKind.Battle); break;
                case SlotDamage.ShopOnFloor1: Set(1, 6, NodeKind.Shop); break;
                case SlotDamage.TwoMidRests: Set(2, 3, NodeKind.Rest); Set(2, 4, NodeKind.Rest); break;
                case SlotDamage.TemplateAndMapBothLoseAShop:
                    Set(4, 6, NodeKind.Event);
                    template[template.FindIndex(s => s.Floor == 4 && s.Position == 6)] = new OfficialMapSlotDef("NODE.F4.P6", 4, 6, "Event", null);
                    break;
            }
            Assert.That(map.Count, Is.EqualTo(count));
            var issues = OfficialRunSlotContract.CheckMap(template, map);
            TestContext.WriteLine(string.Join("\n", issues));
            Assert.That(issues, Is.Not.Empty);
        }

        [Test]
        public void SlotContract_RejectsWrongVisitsAndBattles()
        {
            var run = Completions.Value.Runs[0];
            var visits = run.VisitedNodeIds.ToList();
            var fights = run.Battles.Select(b => (b.NodeId, b.EncounterId)).ToList();
            Assert.That(OfficialRunSlotContract.CheckVisits(visits, true).Concat(OfficialRunSlotContract.CheckBattles(visits, fights)), Is.Empty, "대조군");
            List<string> Visits(Action<List<string>> damage) { var copy = visits.ToList(); damage(copy); return copy; }
            Assert.Multiple(() =>
            {
                Assert.That(OfficialRunSlotContract.CheckVisits(Visits(v => v.RemoveAt(15)), true), Is.Not.Empty, "한 칸 빠짐");
                Assert.That(OfficialRunSlotContract.CheckVisits(Visits(v => v[15] = v[14]), true), Is.Not.Empty, "한 칸 중복, 합계 45");
                Assert.That(OfficialRunSlotContract.CheckVisits(Visits(v => (v[3], v[4]) = (v[4], v[3])), true), Is.Not.Empty, "순서 바뀜");
                Assert.That(OfficialRunSlotContract.CheckVisits(Visits(v => v.RemoveAt(44)), true), Is.Not.Empty, "마지막 보스 없이 완주");
                Assert.That(OfficialRunSlotContract.CheckVisits(visits.Take(20).ToArray(), false), Is.Empty, "도중에 끝난 런은 앞부분만 있으면 된다");
                Assert.That(OfficialRunSlotContract.CheckBattles(visits, fights.Where(b => b.EncounterId != "ENC.F3.B1")), Is.Not.Empty, "3층 보스를 치르지 않음");
                Assert.That(OfficialRunSlotContract.CheckBattles(visits, fights.Select(b => b.EncounterId == "ENC.F2.B1" ? (b.NodeId, "ENC.F1.B1") : b)), Is.Not.Empty, "다른 층의 보스");
            });
        }

        // ---------- FIX-04 필수 명령 ----------

        /// <summary>전체 런을 공식 정책으로 진행하면 반드시 나와야 하는 런 명령. 종류 수가 아니라 이름으로 확인한다.</summary>
        private static readonly OfficialSimCommandKind[] OfficialRunCommands =
        {
            OfficialSimCommandKind.EnterNode, OfficialSimCommandKind.CompleteNode, OfficialSimCommandKind.ConfirmRewardCard, OfficialSimCommandKind.SkipRewardCard,
            OfficialSimCommandKind.ShopBuyOffer, OfficialSimCommandKind.ShopRefresh, OfficialSimCommandKind.ShopLeave,
            OfficialSimCommandKind.RestHeal, OfficialSimCommandKind.RestAcquireBuff,
            OfficialSimCommandKind.EventSelectOption, OfficialSimCommandKind.EventChooseCard, OfficialSimCommandKind.ConfirmSpecialRewardCard
        };

        /// <summary>공식 정책이 잘 고르지 않거나 조건이 맞아야 나오는 명령. 시험용 정책의 별도 표본으로만 확인한다.</summary>
        private static readonly OfficialSimCommandKind[] ConditionalRunCommands =
        {
            OfficialSimCommandKind.ShopRemoveCard, OfficialSimCommandKind.RestPurifyDebuff, OfficialSimCommandKind.EventSkipCard,
            OfficialSimCommandKind.EventIntermediateChoice, OfficialSimCommandKind.SkipSpecialRewardCard
        };

        private static IReadOnlyList<OfficialSimCommandKind> MissingCommands(IEnumerable<OfficialSimCommandKind> required, IEnumerable<OfficialFullRunRecord> runs)
        {
            var used = new HashSet<OfficialSimCommandKind>(runs.SelectMany(r => r.RunCommands).Where(p => p.Value > 0).Select(p => p.Key));
            return required.Where(k => !used.Contains(k)).ToArray();
        }

        private static string Text(IEnumerable<OfficialFullRunRecord> runs) =>
            string.Join(", ", runs.SelectMany(r => r.RunCommands).GroupBy(p => p.Key).OrderBy(g => g.Key).Select(g => g.Key + "=" + g.Sum(p => p.Value)));

        private static OfficialFullRunRecord[] Without(IEnumerable<OfficialFullRunRecord> runs, params OfficialSimCommandKind[] removed) =>
            runs.Select(r => new OfficialFullRunRecord { RunCommands = r.RunCommands.Where(p => !removed.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value) }).ToArray();

        [Test]
        public void RequiredCommands_AreCheckedByName_NotByCount()
        {
            var official = Combos.Value.Runs.Concat(Completions.Value.Runs).ToArray();
            foreach (var kind in OfficialRunCommands)
                Assert.That(MissingCommands(OfficialRunCommands, Without(official, kind)), Is.EqualTo(new[] { kind }));
            // 이전 검사는 종류가 여덟 개 이상이기만 하면 통과했다. 구매와 휴식 회복이 모두 사라져도 드러나지 않았다.
            var damaged = Without(official, OfficialSimCommandKind.ShopBuyOffer, OfficialSimCommandKind.RestHeal);
            Assert.That(damaged.SelectMany(r => r.RunCommands.Keys).Distinct().Count(), Is.GreaterThanOrEqualTo(8), "이전 기준은 통과한다");
            Assert.That(MissingCommands(OfficialRunCommands, damaged), Is.EquivalentTo(new[] { OfficialSimCommandKind.ShopBuyOffer, OfficialSimCommandKind.RestHeal }));
        }

        // ---------- V03·V09 종료 분류 ----------

        [TestCase(OfficialSafetyCapKind.BattleTurn)]
        [TestCase(OfficialSafetyCapKind.RunCommands)]
        public void DiagnosticCap_IsUnfinished_NotDefeat_AndIsNeverSettled(OfficialSafetyCapKind cap)
        {
            var run = One("NEC", OfficialStrategyPolicyIds.Tempo, 4L, out var input, r =>
            {
                if (cap == OfficialSafetyCapKind.BattleTurn) r.MaxBattleTurnsSafetyLimit = 2;
                else r.MaxRunCommandsSafetyLimit = 40;
            });
            Assert.Multiple(() =>
            {
                Assert.That((run.Outcome, run.CapKind), Is.EqualTo((OfficialSimOutcome.Unfinished, cap)));
                Assert.That((run.IsNormalEnd, run.IsAcceptedFullRun, run.Settlement.IsApplicable, run.Settlement.Settled), Is.EqualTo((false, false, false, false)));
                Assert.That(run.Settlement.Issues, Is.Empty);
                var stats = Evaluate(input).Population;
                Assert.That((stats.Defeats, stats.Forfeits, stats.EligibleFullRuns, stats.TechnicalIncompletions), Is.EqualTo((0, 0, 0, 1)), "미완료는 승률 분모에 들어가지 않는다");
            });
        }

        [Test]
        public void Forfeit_AndIllegalCommand_AreDifferentEnds()
        {
            var forfeit = One("NEC", "test", 2026L, out _, policy: new ScriptedEndPolicy(legal => legal.FirstOrDefault(c => c.Kind == OfficialSimCommandKind.Forfeit)));
            var illegal = One("NEC", "test", 2026L, out var illegalInput, policy: new ScriptedEndPolicy(_ => null));
            Assert.Multiple(() =>
            {
                Assert.That(forfeit.Outcome, Is.EqualTo(OfficialSimOutcome.Forfeited), forfeit.EndReason);
                Assert.That(forfeit.Settlement.Issues, Is.Empty);
                Assert.That((forfeit.Settlement.Settled, forfeit.Settlement.RecordedRuns), Is.EqualTo((true, 1)), "포기는 한 번만 기록된다");
                Assert.That(illegal.Outcome, Is.EqualTo(OfficialSimOutcome.IllegalCommand), illegal.EndReason);
                Assert.That((illegal.IsNormalEnd, illegal.Settlement.IsApplicable), Is.EqualTo((false, false)));
                Assert.That(illegal.Settlement.Issues, Is.Empty, "불법 명령으로 멈춘 런은 정산되지 않는다");
                Assert.That(new OfficialFullRunReport { Runs = new[] { illegal } }.Failures, Has.Count.EqualTo(1), "도구 실패로 드러나야 한다");
                Assert.That(Evaluate(illegalInput).Population.Defeats, Is.Zero);
            });
        }

        // ---------- V04 저장·복원·정산 ----------

        [Test]
        public void SaveQuitResume_AtEveryBoundary_GivesTheSameRun_ForEveryClass()
        {
            var runs = Combos.Value.Runs.Concat(Completions.Value.Runs).ToArray();
            Assert.That(runs.SelectMany(r => r.Resume.Differences), Is.Empty);
            var playable = new[]
            {
                OfficialRunSavePhase.Map, OfficialRunSavePhase.BattleEntry, OfficialRunSavePhase.RewardPending, OfficialRunSavePhase.ShopOpen, OfficialRunSavePhase.EventPending, OfficialRunSavePhase.RestPending
            };
            foreach (string classId in OfficialFullRunSuite.ClassIds)
            {
                var mine = runs.Where(r => r.ClassId == classId).ToArray();
                foreach (var phase in playable)
                    Assert.That(mine.Sum(r => r.Resume.ResumesByPhase.TryGetValue(phase, out int n) ? n : 0), Is.GreaterThan(0), classId + " " + phase);
                // 일곱 번째 단계: 정산 대기에서 껐다 켜면 정산으로만 이어진다.
                Assert.That(mine.All(r => r.Settlement.Settled && r.Settlement.NotResumableAsPlayable), Is.True, classId + " SettlementPending");
                Assert.That(mine.Sum(r => r.Resume.InterruptedBattles), Is.GreaterThan(0), classId);
            }
            Assert.That(runs.Sum(r => r.Resume.InterruptedSpecialBattles), Is.GreaterThan(0), "특수 이벤트 전투도 끄고 이어 본다");
        }

        [Test]
        public void Settlement_IsRecordedOnce_BlocksNewRunWhilePending_AndReplayChangesNothing()
        {
            foreach (var r in Combos.Value.Runs.Concat(Completions.Value.Runs))
            {
                var s = r.Settlement;
                Assert.That(s.Issues, Is.Empty, r.RunId);
                Assert.That((s.NewRunBlockedWhilePending, s.Settled, s.RecordedRuns, s.ReplayReusedReceipt, s.ProfileUnchangedByReplay), Is.EqualTo((true, true, 1, true, true)), r.RunId + "/" + r.PolicyId);
            }
        }

        /// <summary>
        /// 공식 정책이 고르지 않는 상점 카드 제거·보상 건너뛰기·이벤트 거절 같은 합법 선택도 끄고 이어서 같은지 본다.
        /// 시험용 선택이라 완주나 통계 근거로 쓰지 않는다.
        /// </summary>
        [Test]
        public void RarelyChosenLegalRunCommands_AlsoResumeIdentically()
        {
            var runs = Enumerable.Range(1, 12).AsParallel().AsOrdered().WithDegreeOfParallelism(Workers)
                .Select(i => OfficialFullRunSuite.RunOne(new OfficialCoreSimulator(Catalog), OfficialFullRunSuite.ClassIds[i % 4], "test", i, true, out _, policy: new VariedRunChoicePolicy())).ToArray();
            runs = runs.Concat(Enumerable.Range(1, 4).AsParallel().AsOrdered().WithDegreeOfParallelism(Workers)
                .Select(i => OfficialFullRunSuite.RunOne(new OfficialCoreSimulator(Catalog), OfficialFullRunSuite.ClassIds[i % 4], "test", i, true, out _, policy: new FirstEventOptionPolicy()))).ToArray();
            TestContext.WriteLine("시험용 정책 런 명령: " + Text(runs));
            foreach (var r in runs)
            {
                Assert.That(r.IsNormalEnd, Is.True, r.RunId + " " + r.Outcome + " " + r.ErrorCode + " " + r.EndReason);
                Assert.That(r.Resume.Differences, Is.Empty, r.RunId);
                Assert.That(r.Settlement.Issues, Is.Empty, r.RunId);
            }
            Assert.That(MissingCommands(ConditionalRunCommands, runs), Is.Empty);
            foreach (var kind in ConditionalRunCommands)
                Assert.That(MissingCommands(ConditionalRunCommands, Without(runs, kind)), Is.EqualTo(new[] { kind }));
        }

        [Test]
        public void ResumeProbe_ReportsATamperedSave()
        {
            var probe = new OfficialRunResumeProbe();
            var files = new SimMemoryFileSystem();
            var store = new OfficialRunCheckpointStore(OfficialCoreSimulator.VirtualSaveDir, files);
            Assert.That(OfficialRunCheckpointSession.TryStartNew(store, Catalog, "SIM-RUN-NEC-1", 1L, "NEC", RunStartProfile.FromMeta(MetaSaveDTO.New()), out var session), Is.EqualTo(OfficialCheckpointStatus.Ok));
            probe.Attach(files, Catalog, null);
            Assert.That(probe.TryResumeAtBoundary(session, out _), Is.True);
            Assert.That(probe.Mismatches, Is.Empty, "대조군");
            string json = files.ReadAllText(store.FilePath);
            files.WriteAllText(store.FilePath, json.Replace("\"Gold\":" + session.Run.Gold, "\"Gold\":" + (session.Run.Gold + 1)));
            probe.TryResumeAtBoundary(session, out _);
            Assert.That(probe.Mismatches, Is.Not.Empty);
        }

        // ---------- FIX-06 복원 비교와 복원 실패 ----------

        public enum BattleDamage { None, PlayerShield, PlayerCrystal, EnemyStatus, EnemyShield, PlayerStatus, DrawOrder, CardInstance }

        /// <summary>다시 연 전투의 값 하나만 바꿔도 그 이름으로 드러나야 한다. 이전 비교는 보호막·크리스탈·적 상태를 보지 않았다.</summary>
        [Test]
        public void ReopenedBattle_IsComparedValueByValue([Values] BattleDamage damage)
        {
            int opened = 0;
            void Damage(BattleContext battle)
            {
                if (++opened != 2) return;
                switch (damage)
                {
                    case BattleDamage.PlayerShield: battle.Player.Shield += 1; break;
                    case BattleDamage.PlayerCrystal: battle.Player.CurrentCrystal += 1; break;
                    case BattleDamage.EnemyStatus: battle.Enemies[0].Statuses.Apply(StatusType.Poison, 1, battle); break;
                    case BattleDamage.EnemyShield: battle.Enemies[0].Shield += 1; break;
                    case BattleDamage.PlayerStatus: battle.Player.Statuses.Apply(StatusType.Weak, 1, battle); break;
                    case BattleDamage.DrawOrder: { var draw = DrawPile(battle); (draw[0], draw[^1]) = (draw[^1], draw[0]); break; }
                    case BattleDamage.CardInstance: { var draw = DrawPile(battle); draw[0] = Catalog.Cards.Get(draw[0].CardId).CreateCard(987654); break; }
                }
            }
            string expected = damage switch
            {
                BattleDamage.PlayerShield => "player.shield ", BattleDamage.PlayerCrystal => "player.crystal ", BattleDamage.EnemyStatus => "enemies.statuses ", BattleDamage.EnemyShield => "enemies ",
                BattleDamage.PlayerStatus => "player.statuses ", _ => "draw "
            };
            var run = Damaged(p => p.AfterReentry = Damage);
            if (damage == BattleDamage.None) { Assert.That(run.Resume.IsIdentical, Is.True, string.Join("\n", run.Resume.Differences)); return; }
            TestContext.WriteLine(run.Resume.Differences[0]);
            Assert.That(run.Resume.Differences.Any(d => d.Contains("battle start differs: " + expected)), Is.True, string.Join("\n", run.Resume.Differences));
            Assert.That(run.Resume.StoppedAt, Is.Null, "복원은 됐으므로 중단이 아니라 불일치다");
            Assert.That(new OfficialFullRunReport { Runs = new[] { run } }.Failures, Is.Not.Empty);
        }

        /// <summary>맵 경계와 전투 도중 각각에서 저장을 읽을 수 없게 하면, 메모리에 남은 세션으로 이어 가지 않고 그 런의 검증만 멈춘다.</summary>
        [TestCase(OfficialRunSavePhase.Map)]
        [TestCase(OfficialRunSavePhase.BattleEntry)]
        [TestCase(OfficialRunSavePhase.RewardPending)]
        public void FailedResume_StopsOnlyThatRunsVerification(OfficialRunSavePhase phase)
        {
            int hits = 0, afterFailure = 0;
            bool failed = false;
            var run = Damaged(p => p.BeforeResume = (files, path, at) =>
            {
                if (failed) afterFailure++;
                if (at != phase || ++hits != 2) return;
                failed = true;
                files.WriteAllText(path, files.ReadAllText(path).Substring(1));
            });
            TestContext.WriteLine(run.Resume.StoppedAt);
            Assert.That(failed, Is.True, "전제");
            Assert.That(afterFailure, Is.Zero, "실패한 뒤에는 한 번도 더 이어 가지 않는다");
            Assert.That(run.Resume.StoppedAt, Does.Contain("/" + phase + ": ").And.Contain("resume "), "경계와 원인");
            Assert.That(run.Resume.IsIdentical, Is.False);
            Assert.That(run.IsNormalEnd, Is.True, "끄지 않은 원본 런의 결과는 그대로다");

            var other = One("NEC", OfficialStrategyPolicyIds.Synergy, 2026L, out _);
            var report = new OfficialFullRunReport { Runs = new[] { run, other } };
            Assert.That((report.ResumeStoppedCount, report.ResumeMismatchCount, report.ResumeCheckedCount, report.ErrorCount), Is.EqualTo((1, 0, 1, 0)));
            Assert.That(report.Failures.Single(), Does.Contain("복원 검증 중단"));
        }

        [Test]
        public void FailedResume_IsNeverAnOfficialEnd()
        {
            var probe = new OfficialRunResumeProbe { BeforeResume = (files, path, at) => { if (at == OfficialRunSavePhase.BattleEntry) files.Delete(path); } };
            var policy = OfficialStrategyPolicies.Create(OfficialStrategyPolicyIds.Synergy, Catalog);
            var result = new OfficialCoreSimulator(Catalog).RunWithProgress(new OfficialSimRequest { ClassId = "NEC", Seed = 2026L, MemoryFileSystem = new SimMemoryFileSystem() }, policy, out _, out var progress, probe);
            Assert.That((result.Outcome, result.ErrorCode), Is.EqualTo((OfficialSimOutcome.SimulationError, OfficialCoreSimulator.ResumeVerificationFailed)));
            Assert.That(result.ErrorDetail, Is.EqualTo(probe.Failure));
            Assert.That((result.Battles.Count, progress.Count), Is.EqualTo((0, 0)), "닫힌 전투를 이어서 싸우지 않는다");
        }

        private static OfficialFullRunRecord Damaged(Action<OfficialRunResumeProbe> probe) =>
            OfficialFullRunSuite.RunOne(new OfficialCoreSimulator(Catalog), "NEC", OfficialStrategyPolicyIds.Synergy, 2026L, true, out _, configureProbe: probe);

        private static List<RuntimeCard> DrawPile(BattleContext battle) =>
            (List<RuntimeCard>)typeof(RuntimeDeck).GetField("_draw", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(battle.Player.Deck);

        // ---------- FIX-06 요약 ----------

        [Test]
        public void Summary_SeparatesUnfinishedObservationVerificationAndErrors()
        {
            var ok = One("NEC", OfficialStrategyPolicyIds.Synergy, 2026L, out _);
            var capped = One("NEC", OfficialStrategyPolicyIds.Tempo, 4L, out _, r => r.MaxBattleTurnsSafetyLimit = 2);
            var illegal = One("NEC", "test", 2026L, out _, policy: new ScriptedEndPolicy(_ => null));
            var stopped = Damaged(p => p.BeforeResume = (files, path, at) => { if (at == OfficialRunSavePhase.BattleEntry) files.Delete(path); });
            var blind = One("NEC", OfficialStrategyPolicyIds.Synergy, 2026L, out _);
            blind.Battles = new[] { new OfficialBattleProgressRecord(0, "F1-N1", "ENC.F1.N1", 1, OfficialSimOutcome.Defeat, 0, 0, 0, null, "boom") };
            string text = new OfficialFullRunReport { Runs = new[] { ok, capped, illegal, stopped, blind } }.ToSummary();
            TestContext.WriteLine(text);
            foreach (string part in new[] { "runs=5 ", "defeat=3 ", "errors=0 illegal=1 ", "unfinished=1 unfinishedRatio=20.00", "observationFailures=1 unobservedBattles=1 ", "resumeChecked=1 resumeMismatches=0 resumeStopped=1 settlementMismatches=0 ", "officialSample=no(TestOnly) failures=3" })
                Assert.That(text, Does.Contain(part));
            Assert.That(new OfficialFullRunReport { Runs = new[] { capped } }.Failures, Is.Empty, "미완료만으로는 도구 실패가 아니다. 요약에 따로 적는다");
        }

        // ---------- V05 재현성 ----------

        [Test]
        public void SameSeedAndPolicy_ReproduceEveryHash_RegardlessOfParallelism()
        {
            var again = OfficialFullRunSuite.Execute(CombosSeed, 1, parallelism: Math.Max(1, Workers - 1), catalog: Catalog, keepInputs: false);
            Assert.That(again.Runs.Select(r => r.ReproductionKey), Is.EqualTo(Combos.Value.Runs.Select(r => r.ReproductionKey)));
            Assert.That(again.Runs.Select(r => r.ReproductionKey), Is.Unique);
            Assert.That(again.Runs.All(r => r.RunId == "SIM-RUN-" + r.ClassId + "-" + CombosSeed && r.PolicyVersion.Length > 0), Is.True);
        }

        [Test]
        public void Observation_DoesNotChangeTheRun()
        {
            var policy = OfficialStrategyPolicies.Create(OfficialStrategyPolicyIds.Survive, Catalog);
            var request = new OfficialSimRequest { ClassId = "HOL", Seed = 2026L };
            var plain = new OfficialCoreSimulator(Catalog).Run(request, policy);
            var watched = new OfficialCoreSimulator(Catalog).RunWithProgress(request, policy, out _, out var progress);
            Assert.That(watched.FinalStateHash, Is.EqualTo(plain.FinalStateHash));
            Assert.That(watched.CommandTrace, Is.EqualTo(plain.CommandTrace));
            Assert.That(watched.Battles.Select(b => b.EventLog.SourceContentHash), Is.EqualTo(plain.Battles.Select(b => b.EventLog.SourceContentHash)));
            Assert.That(progress.Select(p => (p.EncounterId, p.Rounds)), Is.EqualTo(plain.Battles.Select(b => (b.EncounterId, b.Turns))));
        }

        // ---------- V07 통계 연결 ----------

        [Test]
        public void TwelveCombos_EnterTheOfficialStatistics_WithoutUsageLimitOrTcr1Violations()
        {
            var inputs = Combos.Value.Inputs;
            var report = OfficialStatisticsEngine.Evaluate(new OfficialStatisticsEvaluationRequest { RequestId = "imp062", Catalog = Catalog, Inputs = inputs });
            var p = report.Population;
            Assert.Multiple(() =>
            {
                Assert.That((p.ExecutedRuns, p.EligibleFullRuns, p.Errors, p.IllegalCommands, p.Rejected, p.Tcr1InvalidatedRuns, p.TechnicalIncompletions), Is.EqualTo((12, 12, 0, 0, 0, 0, 0)));
                Assert.That(p.Wins + p.Defeats + p.Forfeits, Is.EqualTo(12));
                Assert.That(report.Tcr1Summary.ValidRuns, Is.EqualTo(12));
                Assert.That(report.LongBattlesR20PlusCount, Is.EqualTo(Combos.Value.LongBattleCount), "장기 전투 수는 통계 엔진과 같은 기준이다");
                Assert.That(report.SampleEligibility.IsSatisfied, Is.False, "통합 검증 시드는 공식 60,000런 표본이 아니다");
                Assert.That(report.SampleEligibility.BlockingReasons.Where(r => !r.StartsWith("CELL_SHORT:", StringComparison.Ordinal)), Is.Empty, "표본 수 말고는 막는 이유가 없어야 한다");
                Assert.That(DlHbeEvaluator.EvaluateHRun01(report), Is.Not.Null);
            });
        }

        [Test]
        public void Report_StatesSelectionTotalsAndVerdictScope()
        {
            string json = Combos.Value.ToJson();
            Assert.That(json, Does.Contain("\"runs\": 12").And.Contain("\"unfinishedRatio\": 0").And.Contain("IMP-064"));
            Assert.That(json, Does.Not.Contain("PASS"));
        }

        [Test]
        public void Cli_ReturnsZeroForNormalDefeat_AndRejectsUnknownOptions()
        {
            var output = new StringWriter();
            Assert.That(Imp062FullRunCli.Run(new[] { "--imp062-fullrun", "--seed", "2026", "--class", "NEC", "--policy", "BOT-SYNERGY" }, output, TextWriter.Null), Is.Zero);
            Assert.That(output.ToString(), Does.Contain("SIM-RUN-NEC-2026"));
            string file = Path.Combine(TestContext.CurrentContext.WorkDirectory, "imp062-cli-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                var summary = new StringWriter();
                Assert.That(Imp062FullRunCli.Run(new[] { "--imp062-fullrun", "--seed", "2026", "--class", "NEC", "--policy", "BOT-SYNERGY", "--output", file }, summary, TextWriter.Null), Is.Zero);
                Assert.That(summary.ToString(), Does.Contain("unfinished=0 unfinishedRatio=0.00").And.Contain("resumeChecked=0 ").And.Contain("eligibleRuns=1 "));
            }
            finally { File.Delete(file); }
            foreach (var bad in new[] { new[] { "--count", "0" }, new[] { "--class", "NEU" }, new[] { "--policy", "random" }, new[] { "--hp", "999" } })
                Assert.That(Imp062FullRunCli.Run(new[] { "--imp062-fullrun" }.Concat(bad).ToArray(), TextWriter.Null, TextWriter.Null), Is.EqualTo(3), string.Join(" ", bad));
        }

        // ---------- V08 T09 공식 대체 ----------

        /// <summary>
        /// T09 원시 실패 시험은 옛 봇이 1층에서 지거나 옛 경제의 골드를 기대해 실패한다. 그 시험은 그대로 두고,
        /// 원래 목적인 "층을 마치고 다음 층에 들어간다"를 같은 시드에서 공식 규칙·공식 정책으로 확인한다.
        /// </summary>
        [TestCase(2026L, 1)]
        [TestCase(2026L, 2)]
        [TestCase(2L, 3)]
        public void T09_OfficialReplacement_ClearsTheFloorAndEntersTheNext(long seed, int floor)
        {
            var request = new OfficialSimRequest { ClassId = "NEC", Seed = seed, Scope = OfficialSimScope.UpToFloor, MaxFloor = floor };
            var result = new OfficialCoreSimulator(Catalog).Run(request, OfficialStrategyPolicies.Create(OfficialStrategyPolicyIds.Survive, Catalog));
            Assert.That((result.Outcome, result.NodesCompleted, result.FinalNodeId), Is.EqualTo((OfficialSimOutcome.ScopeCompleted, 9 * floor, "F" + (floor + 1) + "-N1")), result.EndReason);
            Assert.That(result.Battles.All(b => b.CoreOutcome == BattleOutcome.Victory), Is.True);
            // 1층 공식 경제: 일반 8G 세 번 + 정예 16G = 40G (RD-12 §5). 1층에는 상점이 없다.
            if (floor == 1)
            {
                Assert.That(result.Battles.Select(b => b.EncounterId), Is.EqualTo(new[] { "ENC.F1.N1", "ENC.F1.N2", "ENC.F1.E1", "ENC.F1.N3", "ENC.F1.B1" }), "골드를 주는 전투가 정확히 네 번이고 보스까지 마쳤다");
                Assert.That(result.FinalGold, Is.EqualTo(40));
            }
        }

        [TestCase(OfficialStrategyPolicyIds.Tempo)]
        [TestCase(OfficialStrategyPolicyIds.Survive)]
        [TestCase(OfficialStrategyPolicyIds.Synergy)]
        public void T09_OfficialReplacement_HolSeed2389_EndsWithoutSaveError(string policyId)
        {
            var run = One("HOL", policyId, 2389L, out _);
            Assert.That(new OfficialFullRunReport { Runs = new[] { run } }.Failures, Is.Empty);
            Assert.That((run.IsNormalEnd, run.Settlement.Settled), Is.EqualTo((true, true)), run.ErrorCode);
        }

        // ---------- 도구 ----------

        private static OfficialFullRunRecord One(string classId, string policyId, long seed, out OfficialValidatedRunInput input, Action<OfficialSimRequest> configure = null, IOfficialSimulationPolicy policy = null) =>
            OfficialFullRunSuite.RunOne(new OfficialCoreSimulator(Catalog), classId, policyId, seed, false, out input, configure, policy);

        private static OfficialStatisticsReport Evaluate(OfficialValidatedRunInput input) =>
            OfficialStatisticsEngine.Evaluate(new OfficialStatisticsEvaluationRequest { RequestId = "imp062-one", Catalog = Catalog, Inputs = new[] { input } });

        /// <summary>전투는 공식 정책이 하고, 맵·보상·상점·이벤트·휴식에서는 합법 명령을 고정된 순서로 골고루 고른다.</summary>
        private sealed class VariedRunChoicePolicy : IOfficialSimulationPolicy
        {
            private readonly IOfficialSimulationPolicy _inner = OfficialStrategyPolicies.Create(OfficialStrategyPolicyIds.Tempo, Catalog);
            private int _step;
            public string PolicyId => "test-varied-run-choice";
            public string PolicyVersion => "1.0";
            public void BeginRun(OfficialSimRunContext context) { _step = 0; _inner.BeginRun(context); }
            public void BeginBattle(OfficialSimBattleContext context) => _inner.BeginBattle(context);

            public OfficialSimCommand SelectCommand(OfficialSimState state, IReadOnlyList<OfficialSimCommand> legal)
            {
                if (legal.Any(c => c.Kind == OfficialSimCommandKind.EndTurn || c.Kind == OfficialSimCommandKind.ResolveDiscard)) return _inner.SelectCommand(state, legal);
                // 종류를 먼저 고른 뒤 그 안에서 고른다. 제거 대상처럼 수가 많은 명령에 쏠리지 않게 한다.
                var kinds = legal.Where(c => c.Kind != OfficialSimCommandKind.Forfeit).GroupBy(c => c.Kind).OrderBy(g => g.Key).ToArray();
                if (kinds.Length == 0) return _inner.SelectCommand(state, legal);
                _step++;
                var group = kinds[_step * 7 / 3 % kinds.Length].ToArray();
                return group[_step * 5 % group.Length];
            }
        }

        /// <summary>이벤트마다 첫 선택지를 골라 내기·특수 전투까지 가고, 특수 전투 보상은 건너뛴다. 나머지는 공식 정책이 한다.</summary>
        private sealed class FirstEventOptionPolicy : IOfficialSimulationPolicy
        {
            private readonly IOfficialSimulationPolicy _inner = OfficialStrategyPolicies.Create(OfficialStrategyPolicyIds.Tempo, Catalog);
            private bool _cancelled;
            public string PolicyId => "test-first-event-option";
            public string PolicyVersion => "1.0";
            public void BeginRun(OfficialSimRunContext context) { _cancelled = false; _inner.BeginRun(context); }
            public void BeginBattle(OfficialSimBattleContext context) => _inner.BeginBattle(context);

            public OfficialSimCommand SelectCommand(OfficialSimState state, IReadOnlyList<OfficialSimCommand> legal)
            {
                OfficialSimCommand Of(OfficialSimCommandKind kind) => legal.FirstOrDefault(c => c.Kind == kind);
                if (Of(OfficialSimCommandKind.EventCancelLethal) is { } cancel) { _cancelled = true; return cancel; }
                if (_cancelled) { _cancelled = false; return _inner.SelectCommand(state, legal); }
                return Of(OfficialSimCommandKind.SkipSpecialRewardCard) ?? Of(OfficialSimCommandKind.EventSelectOption) ?? _inner.SelectCommand(state, legal);
            }
        }

        /// <summary>첫 전투까지는 공식 정책으로 가고, 전투 안에서 정해진 방식으로 끝내는 시험용 정책.</summary>
        private sealed class ScriptedEndPolicy : IOfficialSimulationPolicy
        {
            private readonly IOfficialSimulationPolicy _inner = OfficialStrategyPolicies.Create(OfficialStrategyPolicyIds.Tempo, Catalog);
            private readonly Func<IReadOnlyList<OfficialSimCommand>, OfficialSimCommand> _end;
            public ScriptedEndPolicy(Func<IReadOnlyList<OfficialSimCommand>, OfficialSimCommand> end) => _end = end;
            public string PolicyId => "test-scripted-end";
            public string PolicyVersion => "1.0";
            public void BeginRun(OfficialSimRunContext context) => _inner.BeginRun(context);
            public void BeginBattle(OfficialSimBattleContext context) => _inner.BeginBattle(context);
            public OfficialSimCommand SelectCommand(OfficialSimState state, IReadOnlyList<OfficialSimCommand> legal) =>
                legal.Any(c => c.Kind == OfficialSimCommandKind.EndTurn) ? _end(legal) : _inner.SelectCommand(state, legal);
        }
    }
}
