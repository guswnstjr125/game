using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-035 (#187) 런·프로필 통합 검증. 공식 Core 진입점(전투·보상·상점·휴식·이벤트·노드 완료·층 이동·종료·정산·프로필)을
    /// 노드 종류별로 실제 연결해 5층 45노드를 진행한다 (`RD-11` P01~P03·F01~F03, `RD-12`, `RD-13` §4·§5·§7, `RD-19` §7 SAVE-P2).
    /// 공통 플레이어 회복 H1~H4는 `RD-08` §9.1·T8-23. 데이터는 승인된 테스트 데이터(StageOneBattleSim)와 테스트 보상 카탈로그이며 공식 카탈로그가 아니다.
    /// </summary>
    [Category("IMP-035")]
    public class Imp035RunProfileIntegrationTests
    {
        private GameDataLoadResult _data;
        private RelicCatalog _relics;
        private RewardCardCatalog _cards;

        private static GameDataLoadResult _cachedData;

        /// <summary>
        /// 승인된 테스트 데이터(레거시 `DarkLegion/DesignData` export, StageOneBattleSim과 같은 원본)에
        /// 3층 TOP 필수 보상의 공식 카드 ID 12개를 <b>전투 적재용 테스트 대역</b>으로만 더한다.
        /// TOP 카드의 실제 정의는 IMP-039A~D와 관련 몬스터 데이터 작업, 전체 카탈로그 통합은 IMP-044 책임이다.
        /// 이 대역은 이 테스트의 메모리 안에만 있고 공식 콘텐츠·런타임 데이터로 등록하지 않는다.
        /// 대역이 없으면 TOP 카드를 받은 뒤 4·5층 전투가 카드 정의를 찾지 못한다.
        /// </summary>
        private static GameDataLoadResult DataWithTopStandIns()
        {
            if (_cachedData != null) return _cachedData;
            string dir = DesignDataParityTests.FindDesignData();
            Assert.IsNotNull(dir, "DarkLegion/DesignData 필요");
            var texts = Directory.GetFiles(dir, "*.json").ToDictionary(f => Path.GetFileNameWithoutExtension(f), f => File.ReadAllText(f));
            var classes = new[] { ("NEC", OfficialTopCardIds.Nec), ("ELE", OfficialTopCardIds.Ele), ("BEA", OfficialTopCardIds.Bea), ("HOL", OfficialTopCardIds.Hol) };
            var master = new List<string>();
            var effects = new List<string>();
            foreach (var (cls, ids) in classes)
                foreach (var id in ids)
                {
                    master.Add("{\"ID\": \"" + id + "\", \"카드명\": \"IMP-035 TOP 테스트 대역\", \"타입\": \"Skill\", \"클래스\": \"" + cls + "\", \"레벨\": null, \"희귀도\": \"C\", \"Crystal\": 1, \"HP\": null, \"ATK\": null, \"DEF\": null, \"PP\": null}");
                    effects.Add("{\"Card_ID\": \"" + id + "\", \"카드명\": \"IMP-035 TOP 테스트 대역\", \"Type\": \"Skill\", \"Class\": \"" + cls + "\", \"Crystal\": 1, \"EffectType\": \"ApplyStatus\", \"Target\": \"SelectedEnemy\", \"Value1\": 1, \"Value2\": 0, \"Value3\": 0, \"Duration\": 1, \"Condition\": \"None\", \"ConditionValue\": 0, \"Exhaust\": false, \"Notes\": \"IMP-035 test stand-in\"}");
                }
            texts["Cards_Master"] = InsertRows(texts["Cards_Master"], master);
            texts["Cards_Effect"] = InsertRows(texts["Cards_Effect"], effects);
            var loaded = GameDataLoader.Load(GameData.FromJson(texts));
            CollectionAssert.IsEmpty(loaded.Errors, "테스트 데이터 적재 오류");
            return _cachedData = loaded;
        }

        private static string InsertRows(string json, List<string> rows)
        {
            const string marker = "\"rows\": [";
            int at = json.IndexOf(marker, StringComparison.Ordinal);
            Assert.GreaterOrEqual(at, 0);
            return json.Insert(at + marker.Length, string.Join(",", rows) + ",");
        }

        [SetUp]
        public void SetUp()
        {
            _data = DataWithTopStandIns();
            _relics = RelicCatalog.CreateOfficial();
            _cards = new RewardCardCatalog();
            // 일반·정예 카드 후보: 테스트 데이터에 있는 기존 클래스 카드 ID (공식 카드 풀이 아님)
            foreach (var cls in new[] { "NEC", "ELE", "BEA", "HOL" })
                for (int i = 5; i <= 7; i++)
                    _cards.Add(new RewardCardDefinition(cls + "_MON_00" + i, cls, RewardCardScope.ClassObtainable));
            foreach (var id in new[] { "NEU_MON_002", "NEU_MON_004", "NEU_MON_005" })
                _cards.Add(new RewardCardDefinition(id, "COM", RewardCardScope.CommonObtainable));
            foreach (var id in OfficialTopCardIds.Nec) _cards.Add(new RewardCardDefinition(id, "NEC", RewardCardScope.TopMonster));
            foreach (var id in OfficialTopCardIds.Ele) _cards.Add(new RewardCardDefinition(id, "ELE", RewardCardScope.TopMonster));
            foreach (var id in OfficialTopCardIds.Bea) _cards.Add(new RewardCardDefinition(id, "BEA", RewardCardScope.TopMonster));
            foreach (var id in OfficialTopCardIds.Hol) _cards.Add(new RewardCardDefinition(id, "HOL", RewardCardScope.TopMonster));
        }

        /// <summary>노드 종류별 공식 처리 기록.</summary>
        private sealed class RunLog
        {
            public readonly List<string> Trace = new List<string>();
            public int RestHealActual, VictoryHealActual, FloorFullHeals, EventHealActual;
            public int Battles, Shops, Rests, Events, Sanctuaries, Completed;
        }

        private static BattleRewardKind RewardKindOf(NodeKind kind) =>
            kind == NodeKind.Elite ? BattleRewardKind.Elite : kind == NodeKind.Boss ? BattleRewardKind.Boss : BattleRewardKind.Normal;

        /// <summary>현재 노드를 해당 종류의 공식 흐름으로 처리(효과 ①)하고 노드를 완료(②)한다.</summary>
        private void PlayNode(RunState run, RunLog log, int enemyHit = 12, bool preferEventHeal = true)
        {
            string nodeId = run.CurrentNodeId;
            var kind = run.Map.KindAt(run.Floor, run.Node);
            log.Trace.Add(nodeId + ":" + kind);
            switch (kind)
            {
                case NodeKind.Battle:
                case NodeKind.Elite:
                case NodeKind.Boss:
                {
                    log.Battles++;
                    var ctx = RunBattle.Start(run, _data);
                    ctx.ExecuteJudgment(new JudgmentInputRecord("Imp035Hit:" + nodeId, ctx.Player.EntityId),
                        c => c.Queue.EnqueueMain(new DamageAction { Source = c.Enemies.First(), Target = c.Player, BaseDamage = enemyHit, IgnoreShield = true, IgnoreDefense = true }),
                        JudgmentInputKind.System);
                    for (int wave = 0; wave < 4 && ctx.Outcome == BattleOutcome.None; wave++)
                    {
                        if (ctx.Enemies.Any(e => !e.IsDead))
                            ctx.ExecuteJudgment(new JudgmentInputRecord("Imp035Kill:" + nodeId + ":" + wave, ctx.Player.EntityId),
                                c => { foreach (var e in c.Enemies.Where(x => !x.IsDead).ToList()) c.Queue.EnqueueMain(new DamageAction { Source = c.Player, Target = e, BaseDamage = 9999, IgnoreShield = true, IgnoreDefense = true }); },
                                JudgmentInputKind.System);
                        if (ctx.Outcome == BattleOutcome.None) { ctx.StartPlayerTurn(); ctx.EndPlayerTurn(); } // 턴 종료 뒤 다음 Wave 배치 (D-72)
                    }
                    Assert.AreEqual(BattleOutcome.Victory, ctx.Outcome, nodeId + " " + string.Join(",", ctx.Enemies.Select(e => e.EntityId + ":" + e.CurrentHP + (e.IsDead ? "d" : ""))) + " playerHp=" + ctx.Player.CurrentHP + " waves=" + ctx.PendingWaveCount + " reserve=" + ctx.PendingReserveEnemyCount + " variants=" + _data.Encounters.Variants(run.Floor, run.Node).Count + " kind=" + kind + " stage=" + run.StageIndex + " ended=" + ctx.IsBattleEnded + " estop=" + ctx.Queue.EmergencyStopped);
                    RunBattle.Finish(run, ctx);
                    if (kind == NodeKind.Boss && run.Floor == run.LastFloor)
                    {
                        // 5층 최종 보스: 보상 없음 (`RD-12` §2). 정상 승리 정산 자체가 노드 효과 ①이다 (`RD-11` P03 보스 행)
                        Assert.IsFalse(BattleRewards.TryGenerateOrGet(run, run.RunId, nodeId, BattleRewardKind.Boss, BattleOutcome.Victory, _cards, _relics, out _, out var fs));
                        Assert.AreEqual(BattleRewardStatus.NoRewardFinalBoss, fs);
                        break;
                    }
                    Assert.IsFalse(RunFlow.TryCompleteNode(run, run.RunId, nodeId, out var early), nodeId + " 보상 미확정 이동");
                    Assert.AreEqual(NodeCompleteStatus.EffectNotConfirmed, early.Status);
                    int hpBefore = run.CurrentHp;
                    Assert.IsTrue(BattleRewards.TryGenerateOrGet(run, run.RunId, nodeId, RewardKindOf(kind), BattleOutcome.Victory, _cards, _relics, out var offer, out var gs), nodeId + " reward " + gs);
                    Assert.IsTrue(BattleRewards.TryConfirm(run, run.RunId, offer, offer.CanSkipCard ? (int?)null : 0, _relics, out var cs), nodeId + " confirm " + cs);
                    if (offer.VictoryHealApplied != null) log.VictoryHealActual += offer.VictoryHealApplied.Actual;
                    log.Trace.Add("hp " + hpBefore + "->" + run.CurrentHp);
                    break;
                }
                case NodeKind.Rest:
                {
                    log.Rests++;
                    Assert.IsTrue(OfficialRestFlow.TryEnterOrGetSession(run, run.RunId, nodeId, out var ses, out var es), nodeId + " rest " + es);
                    if (OfficialRestFlow.TryHeal(run, run.RunId, nodeId, ses.SessionId, out var heal, out var hs))
                    {
                        log.RestHealActual += heal.Actual;
                        Assert.IsFalse(OfficialRestFlow.TryHeal(run, run.RunId, nodeId, ses.SessionId, out _, out _), nodeId + " 휴식 중복 선택");
                    }
                    else
                    {
                        Assert.AreEqual(OfficialRestStatus.HealDisabledAtFullHp, hs, nodeId);
                        Assert.IsTrue(OfficialRestFlow.TryAcquireBuff(run, run.RunId, nodeId, ses.SessionId, ses.BuffCandidates[0].Id, out _, out var bs), nodeId + " buff " + bs);
                    }
                    break;
                }
                case NodeKind.Shop:
                {
                    log.Shops++;
                    Assert.IsTrue(OfficialShopFlow.TryEnterOrGetVisit(run, run.RunId, nodeId, _cards, _relics, out var visit, out var ss), nodeId + " shop " + ss);
                    Assert.IsTrue(OfficialShopFlow.TryLeaveShop(run, run.RunId, nodeId, visit.VisitId, out var ls), nodeId + " leave " + ls);
                    break;
                }
                case NodeKind.Event:
                {
                    log.Events++;
                    var entered = OfficialEventFlow.Enter(run, _data, run.RunId, nodeId);
                    Assert.IsTrue(entered.Ok, nodeId + " event " + entered.Reason);
                    int option = 3;
                    if (preferEventHeal)
                    {
                        if (entered.EventId == "EVT_FORGOTTEN_SHRINE") option = 1;
                        else if (entered.EventId == "EVT_SOUL_PRISON" || entered.EventId == "EVT_GRAVE_WHISPER") option = 2;
                    }
                    int hpBefore = run.CurrentHp;
                    var r = OfficialEventFlow.Select(run, _data, new OfficialEventRequest { RunId = run.RunId, NodeId = nodeId, Option = option });
                    Assert.IsTrue(r.Ok, nodeId + " " + entered.EventId + " opt" + option + " " + r.Reason);
                    log.EventHealActual += Math.Max(0, run.CurrentHp - hpBefore);
                    log.Trace.Add(entered.EventId + " opt" + option);
                    break;
                }
                case NodeKind.Sanctuary:
                    log.Sanctuaries++;
                    Assert.IsTrue(SanctuaryFlow.Visit(run), nodeId + " sanctuary");
                    return; // Visit이 노드를 완료한다
                default:
                    Assert.Fail("unexpected node kind " + kind + " at " + nodeId);
                    break;
            }
            Assert.IsFalse(run.IsNodeCompleted(nodeId), nodeId + " 효과 ①만으로 노드 완료 ② 없음");
            Assert.AreEqual(nodeId, run.CurrentNodeId);
            Assert.IsTrue(RunFlow.TryCompleteNode(run, run.RunId, nodeId, out var done), nodeId + " complete " + done?.Status);
            log.Completed++;
            if (done.FloorTransitioned)
            {
                Assert.IsTrue(done.FullHealApplied, nodeId + " 층 이동 회복");
                Assert.AreEqual(run.MaxHp, run.CurrentHp, nodeId + " 층 이동 완전 회복 (H3)");
                if (done.CurrentHpBefore < done.CurrentHpAfter) log.FloorFullHeals++;
            }
        }

        private RunState StartFromProfile(PlayerProfile profile, string cls, string runId, long seed, RunSettlementLedger ledger = null)
        {
            var start = ClassSelectionFlow.TryStartNewRun(runId, seed, cls, RunStartProfile.FromProfile(profile, null, ledger));
            Assert.IsTrue(start.Started, cls + ": " + start.Status);
            start.Run.TutorialEnabled = false;
            return start.Run;
        }

        private RunLog PlayToEnd(RunState run)
        {
            var log = new RunLog();
            int guard = 0;
            while (run.Outcome == RunOutcome.InProgress && guard++ < 60) PlayNode(run, log);
            return log;
        }

        private RunSettlementReceipt Settle(PlayerProfile profile, RunState run, RunSettlementLedger ledger)
        {
            Assert.AreEqual(RunEndStatus.Confirmed, RunEndFlow.TryConfirmEnd(run, run.RunId, out var end));
            Assert.AreEqual(RunSettlementStatus.Pending, RunSettlementFlow.TryBegin(ledger, run, run.RunId, out _));
            Assert.AreEqual(RunSettlementStatus.Settled, RunSettlementFlow.TryComplete(ledger, profile, end.SettlementKey, out var receipt));
            return receipt;
        }

        private static readonly string[] Chain = { "NEC", "ELE", "BEA", "HOL" };

        // ========== A. 정상 45노드 런과 정산 (RD-11 P01~P03·F01~F03, RD-13 S01·S02) ==========

        [Test]
        public void A01_NecOfficialRun_Plays45NodesThroughEveryNodeFlow_AndSettlesOnce()
        {
            int commits = 0;
            var profile = PlayerProfile.New(candidate => ++commits > 1); // 첫 커밋 실패 (IMP-048 경계 대역)
            var ledger = new RunSettlementLedger();
            var run = StartFromProfile(profile, "NEC", "RUN-035-A1", 35001L, ledger);
            Assert.AreEqual((80, 80, 10, RunDifficulty.NormalId), (run.MaxHp, run.CurrentHp, run.Deck.Count, run.DifficultyId), "공식 시작 HP·덱·난이도");

            var log = PlayToEnd(run);
            Assert.AreEqual(RunOutcome.Victory, run.Outcome);
            Assert.AreEqual(45, log.Completed, "5층 45노드 모두 노드 완료 ②");
            Assert.AreEqual(5, run.Floor, "F6 진입 없음");
            Assert.AreEqual((25, 10, 4, 6), (log.Battles, log.Rests, log.Shops, log.Events), "노드 종류별 공식 흐름 처리");
            Assert.AreEqual(4, log.FloorFullHeals, "1~4층 보스 뒤 층 이동 회복 4회, 5층 뒤 없음");

            // 종료 후 추가 진행 차단
            Assert.IsFalse(RunFlow.TryCompleteNode(run, run.RunId, run.CurrentNodeId, out var after));
            Assert.AreEqual(NodeCompleteStatus.RunNotInProgress, after.Status);
            Assert.IsFalse(RunProgression.TryConfirmNodeEffect(run, run.RunId, run.CurrentNodeId, "Imp035:After", out _, out var afterEffect));
            Assert.AreEqual(NodeEffectConfirmStatus.RunNotInProgress, afterEffect);

            // 정산: 커밋 실패 → 무변경·새 런 차단 → 같은 키 재시도 1회 반영 → 재요청은 같은 영수증
            Assert.AreEqual(RunEndStatus.Confirmed, RunEndFlow.TryConfirmEnd(run, run.RunId, out var end));
            Assert.AreEqual(45, end.Snapshot.CompletedNodeIds.Count, "결과 스냅샷의 정상 완료 노드");
            Assert.AreEqual(RunSettlementStatus.Pending, RunSettlementFlow.TryBegin(ledger, run, run.RunId, out var target));
            CollectionAssert.AreEqual(new[] { 1, 2, 3, 4, 5 }, target.RecordDiff.NormallyCompletedFloors.ToArray());
            Assert.AreEqual(RunSettlementStatus.ProfileApplyFailed, RunSettlementFlow.TryComplete(ledger, profile, end.SettlementKey, out _));
            Assert.AreEqual(0, profile.SettledRunCount);
            Assert.AreEqual(RunStartStatus.PendingSettlement, ClassSelectionFlow.CheckStart("RUN-035-A1-NEXT", "NEC", RunStartProfile.FromProfile(profile, null, ledger)));
            Assert.AreEqual(RunSettlementStatus.Settled, RunSettlementFlow.TryComplete(ledger, profile, end.SettlementKey, out var receipt));
            CollectionAssert.AreEqual(new[] { "ELE" }, receipt.NewUnlockIds.ToArray());
            CollectionAssert.AreEqual(new[] { "ACH_CLEAR_F1", "ACH_CLEAR_F5" }, receipt.NewAchievementIds.ToArray());
            Assert.AreEqual(RunSettlementStatus.AlreadySettled, RunSettlementFlow.TryComplete(ledger, profile, end.SettlementKey, out var again));
            Assert.AreSame(receipt, again);
            Assert.AreEqual((1, 1, 0, 0), (profile.SettledRunCount, profile.VictoryCount, profile.DefeatCount, profile.ForfeitCount), "정상 정산 1회");

            // 정산 후 새 런: 이전 런 ID 재사용 차단, 새 런 ID로 개방된 ELE 시작 허용
            var next = RunStartProfile.FromProfile(profile, null, ledger);
            Assert.AreEqual(RunStartStatus.RunIdInUse, ClassSelectionFlow.CheckStart(run.RunId, "NEC", next));
            Assert.AreEqual(RunStartStatus.Started, ClassSelectionFlow.CheckStart("RUN-035-A1-NEXT", "ELE", next));
        }

        // ========== B. 공통 플레이어 회복 H1~H4, 4클래스 (RD-08 §9.1, T8-23) ==========

        [Test]
        public void B01_T8_23_EveryPlayableClass_GetsRestVictoryFloorAndEventRecovery()
        {
            var profile = PlayerProfile.New();
            var ledger = new RunSettlementLedger();
            var table = new List<string>();
            foreach (var cls in Chain)
            {
                var run = StartFromProfile(profile, cls, "RUN-035-B-" + cls, 35001L, ledger);
                var log = PlayToEnd(run);
                Assert.AreEqual(RunOutcome.Victory, run.Outcome, cls);
                Assert.Greater(log.RestHealActual, 0, cls + " H1 휴식 회복");
                Assert.Greater(log.VictoryHealActual, 0, cls + " H2 전투 승리 회복");
                Assert.AreEqual(4, log.FloorFullHeals, cls + " H3 층 이동 회복");
                Assert.Greater(log.EventHealActual, 0, cls + " H4 이벤트 회복");
                table.Add($"{cls}: H1={log.RestHealActual} H2={log.VictoryHealActual} H3={log.FloorFullHeals} H4={log.EventHealActual}");
                Settle(profile, run, ledger); // 다음 클래스 개방
            }
            TestContext.WriteLine(string.Join("\n", table));
        }

        // ========== C. 최종 보스 노드 경계 (RD-11 P03 보스 행·F03, RD-12 §2) ==========

        [Test]
        public void C01_FinalBossDefeat_ConfirmsNoNodeEffect_AndSettlesAsDefeatWithoutF5()
        {
            var profile = PlayerProfile.New();
            var ledger = new RunSettlementLedger();
            var run = StartFromProfile(profile, "NEC", "RUN-035-C1", 35001L, ledger);
            var log = new RunLog();
            while (!(run.Floor == run.LastFloor && run.Node == RunMap.NodesPerFloor)) PlayNode(run, log);
            Assert.AreEqual(44, log.Completed);

            var ctx = RunBattle.Start(run, _data);
            ctx.ExecuteJudgment(new JudgmentInputRecord("Imp035FinalLethal", ctx.Player.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction { Source = c.Enemies.First(), Target = c.Player, BaseDamage = 9999, IgnoreShield = true, IgnoreDefense = true }),
                JudgmentInputKind.System);
            RunBattle.Finish(run, ctx);
            Assert.AreEqual(RunOutcome.Defeat, run.Outcome);
            Assert.IsFalse(run.HasConfirmedNodeEffect("F5-N9"), "최종 보스 패배는 노드 효과 ①이 아니다");
            Assert.IsFalse(run.IsNodeCompleted("F5-N9"));

            var receipt = Settle(profile, run, ledger);
            CollectionAssert.AreEqual(new[] { 1, 2, 3, 4 }, receipt.RecordDiff.NormallyCompletedFloors.ToArray());
            CollectionAssert.AreEqual(new[] { "ACH_CLEAR_F1" }, receipt.NewAchievementIds.ToArray(), "F5는 정상 승리만");
            Assert.IsEmpty(receipt.NewUnlockIds);
        }

        private static void KillAll(BattleContext ctx, string tag)
        {
            for (int wave = 0; wave < 4 && ctx.Outcome == BattleOutcome.None; wave++)
            {
                ctx.ExecuteJudgment(new JudgmentInputRecord(tag + ":" + wave, ctx.Player.EntityId),
                    c => { foreach (var e in c.Enemies.Where(x => !x.IsDead).ToList()) c.Queue.EnqueueMain(new DamageAction { Source = c.Player, Target = e, BaseDamage = 9999, IgnoreShield = true, IgnoreDefense = true }); },
                    JudgmentInputKind.System);
                if (ctx.Outcome == BattleOutcome.None) { ctx.StartPlayerTurn(); ctx.EndPlayerTurn(); }
            }
            Assert.AreEqual(BattleOutcome.Victory, ctx.Outcome, tag);
        }

        private RunState RunAtFinalBoss(PlayerProfile profile, RunSettlementLedger ledger, string runId)
        {
            var run = StartFromProfile(profile, "NEC", runId, 35001L, ledger);
            var log = new RunLog();
            while (!(run.Floor == run.LastFloor && run.Node == RunMap.NodesPerFloor)) PlayNode(run, log);
            return run;
        }

        [Test]
        public void C02_FinalBossEffect_OnlyFromTheLatestSessionOfThisRunAndNode_AndOnce()
        {
            var ledger = new RunSettlementLedger();
            var run = RunAtFinalBoss(PlayerProfile.New(), ledger, "RUN-035-C2");
            var other = RunAtFinalBoss(PlayerProfile.New(), new RunSettlementLedger(), "RUN-035-C2-OTHER");

            // 다른 런의 최종 보스 세션: 이 런에 효과 ① 없음
            var foreign = RunBattle.Start(other, _data);
            KillAll(foreign, "Imp035Foreign");
            RunBattle.Finish(run, foreign);
            Assert.IsFalse(run.HasConfirmedNodeEffect("F5-N9"), "다른 런 세션");

            // 같은 노드의 이전 세션: 새 세션이 열린 뒤에는 효과 ① 없음
            var stale = RunBattle.Start(run, _data);
            var current = RunBattle.Start(run, _data);
            KillAll(stale, "Imp035Stale");
            RunBattle.Finish(run, stale);
            Assert.IsFalse(run.HasConfirmedNodeEffect("F5-N9"), "이전 전투 세션");

            // 현재 세션 정상 승리: 1회 기록, 중복 Finish는 무변경
            KillAll(current, "Imp035Current");
            RunBattle.Finish(run, current);
            Assert.IsTrue(run.TryGetConfirmedNodeEffect("F5-N9", out var conf));
            RunBattle.Finish(run, current);
            Assert.IsTrue(run.TryGetConfirmedNodeEffect("F5-N9", out var again));
            Assert.AreSame(conf, again, "중복 Finish");
            Assert.IsTrue(RunFlow.TryCompleteNode(run, run.RunId, "F5-N9", out _));
            Assert.AreEqual(RunOutcome.Victory, run.Outcome);
        }

        [Test]
        public void C03_NonFinalBossAndNonBossVictories_DoNotConfirmEffectFromSettlementAlone()
        {
            var run = StartFromProfile(PlayerProfile.New(), "NEC", "RUN-035-C3", 35001L, new RunSettlementLedger());
            var log = new RunLog();
            while (!(run.Floor == 1 && run.Node == RunMap.NodesPerFloor)) PlayNode(run, log);
            var boss1 = RunBattle.Start(run, _data);
            KillAll(boss1, "Imp035Boss1");
            RunBattle.Finish(run, boss1);
            Assert.IsFalse(run.HasConfirmedNodeEffect("F1-N9"), "1~4층 보스는 보상 확정이 효과 ①");
            Assert.IsFalse(RunFlow.TryCompleteNode(run, run.RunId, "F1-N9", out var st));
            Assert.AreEqual(NodeCompleteStatus.EffectNotConfirmed, st.Status);
        }

        // ========== D. 정상 패배·포기 (RD-13 §4, PM-05) ==========

        [Test]
        public void D01_HpZeroDefeatAfterFloorOne_AndEarlyForfeit_SettleAsNormalEnds_WithoutRecoveryOrUnlock()
        {
            var profile = PlayerProfile.New();
            var ledger = new RunSettlementLedger();
            var run = StartFromProfile(profile, "NEC", "RUN-035-D1", 35001L, ledger);
            var log = new RunLog();
            for (int i = 0; i < RunMap.NodesPerFloor; i++) PlayNode(run, log);
            Assert.AreEqual("F2-N1", run.CurrentNodeId);

            var ctx = RunBattle.Start(run, _data);
            ctx.ExecuteJudgment(new JudgmentInputRecord("Imp035Lethal", ctx.Player.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction { Source = c.Enemies.First(), Target = c.Player, BaseDamage = 9999, IgnoreShield = true, IgnoreDefense = true }),
                JudgmentInputKind.System);
            Assert.AreEqual(BattleOutcome.Defeat, ctx.Outcome);
            RunBattle.Finish(run, ctx);
            Assert.AreEqual((RunOutcome.Defeat, 0), (run.Outcome, run.CurrentHp));
            Assert.IsFalse(BattleRewards.TryGenerateOrGet(run, run.RunId, "F2-N1", BattleRewardKind.Normal, BattleOutcome.Victory, _cards, _relics, out _, out var rs), "패배 런의 승리 보상·회복 없음");
            Assert.AreEqual(BattleRewardStatus.RunNotInProgress, rs);
            Assert.IsFalse(OfficialRestFlow.TryEnterOrGetSession(run, run.RunId, "F2-N3", out _, out _), "HP 0 뒤 회복 경로 없음 (RD08-H07)");
            Assert.AreEqual(0, run.CurrentHp);

            var lost = Settle(profile, run, ledger);
            Assert.IsEmpty(lost.NewUnlockIds, "패배는 해금 없음");
            CollectionAssert.AreEqual(new[] { "ACH_CLEAR_F1" }, lost.NewAchievementIds.ToArray(), "1층 정상 완료 뒤 패배");

            var quit = StartFromProfile(profile, "NEC", "RUN-035-D1-QUIT", 35002L, ledger);
            var qlog = new RunLog();
            for (int i = 0; i < 3; i++) PlayNode(quit, qlog);
            RunFlow.Forfeit(quit);
            Assert.AreEqual(RunOutcome.Forfeit, quit.Outcome);
            var forfeited = Settle(profile, quit, ledger);
            Assert.IsEmpty(forfeited.NewUnlockIds);
            Assert.IsEmpty(forfeited.NewAchievementIds);
            Assert.AreEqual((0, 1, 1), (profile.VictoryCount, profile.DefeatCount, profile.ForfeitCount));
            CollectionAssert.AreEqual(new[] { "NEC" }, profile.UnlockedClassIds.ToArray());
        }

        // ========== E. 비상 중단과 정상 종료 분리 (RD-13 E03, RD-11 P03) ==========

        [Test]
        public void E01_EmergencyStopMidRun_GrantsNoRewardRecoveryOrCompletion_AndIsNotSettled()
        {
            var profile = PlayerProfile.New();
            var ledger = new RunSettlementLedger();
            var run = StartFromProfile(profile, "NEC", "RUN-035-E1", 35001L, ledger);
            var log = new RunLog();
            PlayNode(run, log);
            string nodeId = run.CurrentNodeId;
            int hp = run.CurrentHp;
            var ctx = RunBattle.Start(run, _data);
            ctx.ExecuteJudgment(new JudgmentInputRecord("Imp035Emergency", ctx.Player.EntityId),
                c => c.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "Imp035Depth", _ => { }) { TriggerDepth = BattleLimits.MaxTriggerDepth + 1 }),
                JudgmentInputKind.Player);
            Assert.AreEqual(BattleOutcome.EmergencyStopped, ctx.Outcome);
            RunBattle.Finish(run, ctx);

            Assert.AreEqual(RunOutcome.InProgress, run.Outcome, "비상 중단은 승리·패배·포기가 아니다");
            Assert.IsFalse(BattleRewards.TryGenerateOrGet(run, run.RunId, nodeId, BattleRewardKind.Normal, BattleOutcome.EmergencyStopped, _cards, _relics, out _, out _), "정상 보상·승리 회복 없음");
            Assert.AreEqual(hp, run.CurrentHp);
            Assert.IsFalse(RunFlow.TryCompleteNode(run, run.RunId, nodeId, out var st));
            Assert.AreEqual(NodeCompleteStatus.EffectNotConfirmed, st.Status, "노드 완료·층 이동 없음");
            Assert.AreNotEqual(RunEndStatus.Confirmed, RunEndFlow.TryConfirmEnd(run, run.RunId, out _));
            Assert.AreEqual(RunSettlementStatus.RunNotEnded, RunSettlementFlow.TryBegin(ledger, run, run.RunId, out _));
            Assert.AreEqual(0, profile.SettledRunCount);
            Assert.IsEmpty(profile.AchievementIds);
        }

        // ========== G. 클래스 해금·업적 연결 (RD-13 C01~C03·§7, U13-6) ==========

        [Test]
        public void G01_SequentialOfficialRuns_UnlockNecEleBeaHol_RecordNeu_AndGrantAchievementsOnce()
        {
            var profile = PlayerProfile.New();
            var ledger = new RunSettlementLedger();
            var unlocks = new List<string>();
            var achievements = new List<string>();
            foreach (var cls in Chain)
            {
                var start = RunStartProfile.FromProfile(profile, null, ledger);
                foreach (var locked in Chain.SkipWhile(c => c != cls).Skip(1))
                    Assert.AreEqual(RunStartStatus.ClassLocked, ClassSelectionFlow.CheckStart("R", locked, start), cls + " 시점 " + locked);
                var run = StartFromProfile(profile, cls, "RUN-035-G-" + cls, 35001L, ledger);
                PlayToEnd(run);
                var receipt = Settle(profile, run, ledger);
                unlocks.AddRange(receipt.NewUnlockIds);
                achievements.AddRange(receipt.NewAchievementIds);
            }
            CollectionAssert.AreEqual(new[] { "ELE", "BEA", "HOL", "NEU" }, unlocks.ToArray());
            CollectionAssert.AreEqual(new[] { "ACH_CLEAR_F1", "ACH_CLEAR_F5" }, achievements.ToArray(), "정의 ID당 최초 1회");
            Assert.IsTrue(profile.IsNeuConditionAchieved);
            Assert.AreEqual(RunStartStatus.ClassNotPlayable, ClassSelectionFlow.CheckStart("R", "NEU", RunStartProfile.FromProfile(profile, null, ledger)), "NEU 플레이 불가");
            Assert.AreEqual(4, profile.VictoryCount);

            // H. 제품 진입점(FromProfile)과 레거시 진입점(FromMeta)의 책임 경계: 레거시 메타 저장은 프로필 해금을 읽지 않는다
            Assert.AreEqual(RunStartStatus.ClassLocked, ClassSelectionFlow.CheckStart("R", "ELE", RunStartProfile.FromMeta(MetaSaveDTO.New())));
        }

        // ========== T05. 결정론 ==========

        [Test]
        public void T05_SameSeedAndClass_ProducesTheSameOfficialRun()
        {
            string Play(string runId)
            {
                var run = StartFromProfile(PlayerProfile.New(), "NEC", runId, 35003L);
                var log = PlayToEnd(run);
                return string.Join("|", log.Trace) + "#" + run.CurrentHp + "/" + run.MaxHp + "/" + run.Gold + "/"
                       + string.Join(",", run.Deck.Select(c => c.CardId)) + "/" + string.Join(",", run.Relics);
            }
            Assert.AreEqual(Play("RUN-035-T05"), Play("RUN-035-T05"));
        }
    }
}
