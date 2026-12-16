using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-049A (#212) 공식 저장·복원과 기존 Core 통합 검증. 공식 카탈로그로 실제 런을 진행하고, 체크포인트 파일을 새 Store로 읽어
    /// 이어하며 같은 결과·중복 0을 확인한다.
    /// H02: 자연 추첨된 영혼 감옥(EVT_SOUL_PRISON) 특수 전투 (`RD-12` §7~§9, `RD-19` §8).
    /// H04: 공식 4층 정예 RD16-L4의 실제 공격으로 생긴 CID1(성전 압박) (`RD-10` D01~D04·CID1, `RD-16` §4 L4).
    /// T10-24: 체크포인트 경계의 노드 버프 수명·지속 적용·일회성 발동·완료 차감 (`RD-10` S03·B02·B04).
    /// </summary>
    [Category("IMP_049A")]
    public sealed class Imp049ASaveRestoreIntegrationTests
    {
        private const string Crusade = "FD.CRUSADE_PRESSURE";
        /// <summary>F1-N3 휴식(버프 획득) → F1-N4 영혼 감옥 이벤트가 자연 추첨되고 선택 1이 특수 전투로 분기하는 시드.</summary>
        private const long SoulPrisonSeed = 49079L;
        /// <summary>4층 노드 5 정예(ENC.F4.E1: RD16-L4 + RD16-N41)에 도달하는 시드.</summary>
        private const long EliteSeed = 47002L;

        private static OfficialProductCatalog _official;
        private readonly List<string> _dirs = new List<string>();

        [OneTimeSetUp]
        public void LoadCatalog()
        {
            if (_official != null) return;
            var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "DarkLegion", "OfficialCatalog"))) dir = dir.Parent;
            Assert.IsNotNull(dir, "DarkLegion/OfficialCatalog 필요");
            _official = OfficialProductCatalog.LoadRequired(Path.Combine(dir.FullName, "DarkLegion", "OfficialCatalog"));
        }

        [TearDown]
        public void CleanDirectories()
        {
            foreach (var d in _dirs)
                if (Directory.Exists(d)) Directory.Delete(d, true);
            _dirs.Clear();
        }

        // ===== 헬퍼 =====

        private string NewDir()
        {
            string d = Path.Combine(Path.GetTempPath(), "dl-imp049a-int-" + Guid.NewGuid().ToString("N"));
            _dirs.Add(d);
            return d;
        }

        private static RunStartProfile Profile()
        {
            var meta = new MetaSaveDTO();
            foreach (var cls in new[] { "NEC", "ELE", "BEA", "HOL" }) meta.UnlockedClasses.Add(cls);
            return RunStartProfile.FromMeta(meta);
        }

        private static OfficialRunCheckpointSession Start(OfficialRunCheckpointStore store, long seed, string runId)
        {
            Assert.AreEqual(OfficialCheckpointStatus.Ok, OfficialRunCheckpointSession.TryStartNew(store, _official, runId, seed, "NEC", Profile(), out var s));
            return s;
        }

        /// <summary>새 Store와 새로 읽은 공식 카탈로그로 파일에서 이어한다 (프로세스 재시작과 같은 경계).</summary>
        private static OfficialRunCheckpointSession Reopen(string dir)
        {
            var status = OfficialRunCheckpointSession.TryResume(new OfficialRunCheckpointStore(dir), _official, out var s, out _, out string error);
            Assert.AreEqual(OfficialCheckpointStatus.Ok, status, error);
            return s;
        }

        /// <summary>파일 원문을 새 폴더에 복사한다 (같은 체크포인트에서 갈라지는 두 진행).</summary>
        private string CopyOf(string json)
        {
            string dir = NewDir();
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, OfficialRunCheckpointStore.FileName), json);
            return dir;
        }

        private static string FileOf(string dir) => File.ReadAllText(Path.Combine(dir, OfficialRunCheckpointStore.FileName));

        private static string Rng(RunState run) => run.CaptureRngState().ToJson();

        private static NodeKind KindOf(OfficialRunCheckpointSession s) => s.Run.Map.KindAt(s.Run.Floor, s.Run.Node);

        private static void Ok(OfficialCheckpointStatus status, OfficialRunCheckpointSession s, string what) =>
            Assert.AreEqual(OfficialCheckpointStatus.Ok, status, what + " " + s.LastActionStatus + " " + s.LastSaveFailure?.Code);

        private static void AssertRecaptureEqualsFile(string dir)
        {
            var r = Reopen(dir);
            var dto = OfficialRunSave.Capture(r.Run);
            dto.Phase = r.Phase;
            Assert.AreEqual(FileOf(dir), OfficialRunSave.ToJson(dto), "복원 → 재캡처 = 파일 (ID·표식·RNG 재발급 없음)");
        }

        private static void Judge(BattleContext ctx, string tag, Action<BattleContext> act) =>
            ctx.ExecuteJudgment(new JudgmentInputRecord(tag, ctx.Player.EntityId), act, JudgmentInputKind.System);

        private static void KillAll(BattleContext ctx, string tag)
        {
            for (int wave = 0; wave < 6 && ctx.Outcome == BattleOutcome.None; wave++)
            {
                Judge(ctx, tag + ":" + wave, c =>
                {
                    foreach (var e in c.Enemies.Where(x => !x.IsDead).ToList())
                        c.Queue.EnqueueMain(new DamageAction { Source = c.Player, Target = e, BaseDamage = 9999, IgnoreShield = true, IgnoreDefense = true });
                });
                if (ctx.Outcome == BattleOutcome.None) { ctx.StartPlayerTurn(); ctx.EndPlayerTurn(); }
            }
            Assert.AreEqual(BattleOutcome.Victory, ctx.Outcome, tag);
        }

        private static void HitPlayer(BattleContext ctx, int damage) =>
            Judge(ctx, "Imp049AHit", c => c.Queue.EnqueueMain(new DamageAction { Source = c.Enemies.First(e => !e.IsDead), Target = c.Player, BaseDamage = damage, IgnoreShield = true, IgnoreDefense = true }));

        /// <summary>현재 칸을 공식 흐름으로 처리(①)하고 완료(②)한다. 휴식은 회복, 회복이 막히면 첫 버프 후보.</summary>
        private static void PlayNode(OfficialRunCheckpointSession s, bool restBuffFirst = false)
        {
            string node = s.Run.CurrentNodeId;
            switch (KindOf(s))
            {
                case NodeKind.Battle:
                case NodeKind.Elite:
                case NodeKind.Boss:
                {
                    Ok(s.TryEnterBattle(out var battle), s, node + " battle");
                    KillAll(battle, "Imp049A:" + node);
                    Ok(s.TryFinishBattle(battle, out var offer), s, node + " finish");
                    if (offer != null) Ok(s.TryConfirmReward(offer.CanSkipCard ? (int?)null : 0), s, node + " reward");
                    break;
                }
                case NodeKind.Shop:
                    Ok(s.TryEnterShop(out _), s, node + " shop");
                    Ok(s.TryLeaveShop(), s, node + " leave");
                    break;
                case NodeKind.Rest:
                {
                    Ok(s.TryEnterRest(out var rest), s, node + " rest");
                    if (restBuffFirst || s.TryRestHeal(out _) != OfficialCheckpointStatus.Ok)
                        Ok(s.TryRestAcquireBuff(rest.BuffCandidates[0].Id, out _), s, node + " buff");
                    break;
                }
                case NodeKind.Event:
                {
                    Ok(s.TryEnterEvent(out _), s, node + " event");
                    bool done = false;
                    foreach (int option in new[] { 3, 2, 1 })
                        if (s.TrySelectEvent(new OfficialEventRequest { RunId = s.Run.RunId, NodeId = node, Option = option }, out _) == OfficialCheckpointStatus.Ok
                            && s.Run.HasConfirmedNodeEffect(node)) { done = true; break; }
                    Assert.IsTrue(done, node + " event unresolved");
                    break;
                }
                default:
                    Assert.Fail("unexpected node kind at " + node);
                    break;
            }
            if (s.Run.Outcome == RunOutcome.InProgress) Ok(s.TryCompleteNode(out _), s, node + " complete");
        }

        private static void PlayUntil(OfficialRunCheckpointSession s, Func<OfficialRunCheckpointSession, bool> stop, bool restBuffFirst = false)
        {
            for (int guard = 0; guard < 60 && !stop(s); guard++) PlayNode(s, restBuffFirst);
            Assert.IsTrue(stop(s), "목표 칸에 도달하지 못함: " + s.Run.CurrentNodeId);
        }

        // ===== H02 영혼 감옥 특수 전투 (TEST-08~12) =====

        /// <summary>자연 추첨된 영혼 감옥에서 선택 1을 확정해 특수 전투 대기 체크포인트를 만든다. 이벤트 ID를 고정하지 않는다.</summary>
        private string SoulPrisonPending(out string node, out OfficialEventResult chosen)
        {
            string dir = NewDir();
            var s = Start(new OfficialRunCheckpointStore(dir), SoulPrisonSeed, "RUN-049A-H02");
            PlayUntil(s, x => KindOf(x) == NodeKind.Event, restBuffFirst: true);
            node = s.Run.CurrentNodeId;
            Assert.AreEqual("F1-N4", node);
            Ok(s.TryEnterEvent(out var ev), s, "enter event");
            Assert.AreEqual(SpecialEventBattle.SoulPrisonEventId, ev.EventId, "이 시드의 공식 이벤트 추첨 결과");
            Assert.AreEqual(1, s.Run.NodeBuffs.Count, "F1-N3 휴식에서 얻은 노드 버프");
            Ok(s.TrySelectEvent(new OfficialEventRequest { RunId = s.Run.RunId, NodeId = node, Option = 1 }, out chosen), s, "soul prison option 1");
            Assert.IsTrue(chosen.NeedsSpecialBattle, "선택 1의 분기가 특수 전투");
            Assert.AreEqual(SpecialEventBattle.EncounterIdFor(1), chosen.EncounterId);
            return dir;
        }

        private sealed class SpecialSnapshot
        {
            public int Gold, Hp, Deck, Relics, BuffRemaining;
        }

        private static SpecialSnapshot Snap(RunState run) => new SpecialSnapshot
        {
            Gold = run.Gold, Hp = run.CurrentHp, Deck = run.Deck.Count, Relics = run.OwnedRelicRecords.Count,
            BuffRemaining = run.NodeBuffs.Single().RemainingNodes
        };

        [Test]
        public void TEST08_H02_SpecialBattleCompositionSeedExecutionIdAndCandidates_RestoreFromFile()
        {
            string dir = SoulPrisonPending(out string node, out var chosen);
            string pending = FileOf(dir);
            StringAssert.Contains(SpecialEventBattle.SoulPrisonEventId, pending);

            var a = Reopen(CopyOf(pending));
            var b = Reopen(CopyOf(pending));
            string rng = Rng(a.Run);
            Ok(a.TryEnterSpecialEventBattle(out var sa), a, "enter a");
            Ok(b.TryEnterSpecialEventBattle(out var sb), b, "enter b");
            Assert.AreEqual(chosen.BattleExecutionId, sa.BattleExecutionId, "선택 때 확정한 실행 ID");
            Assert.AreEqual((sa.BattleExecutionId, sa.Checkpoint.BattleSeed), (sb.BattleExecutionId, sb.Checkpoint.BattleSeed), "실행 ID·시드");
            CollectionAssert.AreEqual(sa.Checkpoint.VictoryCards.ToArray(), sb.Checkpoint.VictoryCards.ToArray(), "승리 후보");
            Assert.AreEqual(3, sa.Checkpoint.VictoryCards.Count);
            var encounter = _official.Combat.Encounters.Single(e => e.Id == SpecialEventBattle.EncounterIdFor(1));
            CollectionAssert.AreEqual(encounter.EnemyIds.ToArray(), sa.Battle.Enemies.Take(encounter.EnemyIds.Count).Select(e => e.DataId).ToArray(), "공식 편성");
            CollectionAssert.AreEqual(sa.Battle.Enemies.Select(e => e.DataId + ":" + e.CurrentHP).ToArray(), sb.Battle.Enemies.Select(e => e.DataId + ":" + e.CurrentHP).ToArray());
            Assert.AreEqual(rng, Rng(a.Run), "진입은 런 난수를 쓰지 않는다");
            Assert.AreEqual(node, a.Run.CurrentNodeId);
        }

        private OfficialRunCheckpointSession WinSpecial(string dir, int damageTaken, out SpecialEventBattleStart start)
        {
            var s = Reopen(dir);
            Ok(s.TryEnterSpecialEventBattle(out start), s, "enter special");
            if (damageTaken > 0) HitPlayer(start.Battle, damageTaken);
            KillAll(start.Battle, "Imp049AH02");
            return s;
        }

        [Test]
        public void TEST09_H02_VictoryWithCardChoice_PaysEventGoldAndHealOnce_NoNormalRewardOrRelic_ThenCompletesOnlyAtStep2()
        {
            string dir = SoulPrisonPending(out string node, out _);
            var s = WinSpecial(dir, 12, out var start);
            var before = Snap(s.Run);
            int hpAfterBattle = start.Battle.Player.CurrentHP;
            Assert.AreEqual(OfficialCheckpointStatus.ActionRejected, s.TryFinishBattle(start.Battle, out _), "일반 전투 보상 경로 없음");

            Ok(s.TryFinishSpecialEventBattle(start.Battle, 1, false, out var applied), s, "victory + card 1");
            Assert.IsTrue(applied.Ok);
            int gold = BattleRewardEconomy.GoldFor(BattleRewardKind.SpecialEventBattle, 1);
            Assert.AreEqual(8, gold, "1층 특수 전투 골드");
            Assert.IsTrue(s.Run.TryGetFixedBattleReward(node, out var reward));
            Assert.IsTrue(reward.IsSpecialEventReward && reward.Confirmed && reward.EventId == SpecialEventBattle.SoulPrisonEventId);
            Assert.AreEqual(3, reward.VictoryHealApplied.Requested, "승리 회복 3");
            int healed = reward.VictoryHealApplied.Actual;
            Assert.AreEqual(Math.Min(3, s.Run.MaxHp - hpAfterBattle), healed);
            Assert.AreEqual((before.Gold + gold, hpAfterBattle + healed, before.Deck + 1, before.Relics),
                (s.Run.Gold, s.Run.CurrentHp, s.Run.Deck.Count, s.Run.OwnedRelicRecords.Count), "골드·회복 1회, 카드 1장, 유물 없음");
            Assert.AreEqual(start.Checkpoint.VictoryCards[1], s.Run.Deck.Last().CardId);
            Assert.IsTrue(string.IsNullOrEmpty(reward.RelicOfferId), "특수 전투에 유물 보상 없음");
            Assert.IsTrue(s.Run.HasConfirmedNodeEffect(node), "효과 ①");
            Assert.IsFalse(s.Run.IsNodeCompleted(node), "②는 아직");
            Assert.AreEqual(before.BuffRemaining, s.Run.NodeBuffs.Single().RemainingNodes, "① 단계에서는 버프 차감 없음");

            // 새 Store 복원: 재지급·재회복·재진입 없음
            var r = Reopen(dir);
            Assert.AreEqual((s.Run.Gold, s.Run.CurrentHp, s.Run.Deck.Count), (r.Run.Gold, r.Run.CurrentHp, r.Run.Deck.Count));
            Assert.AreEqual(OfficialCheckpointStatus.ActionRejected, r.TryEnterSpecialEventBattle(out _));
            Assert.AreNotEqual(OfficialCheckpointStatus.Ok, r.TryFinishSpecialEventBattle(start.Battle, 0, false, out _), "이전 프로세스의 전투 결과 재적용 없음");
            Assert.AreEqual((s.Run.Gold, s.Run.CurrentHp, s.Run.Deck.Count), (r.Run.Gold, r.Run.CurrentHp, r.Run.Deck.Count));
            Ok(r.TryCompleteNode(out _), r, "②");
            Assert.IsTrue(r.Run.IsNodeCompleted(node));
            Assert.AreEqual(before.BuffRemaining - 1, r.Run.NodeBuffs.Sum(b => b.RemainingNodes), "② 완료에서만 1 차감");
            Assert.AreEqual(OfficialCheckpointStatus.ActionRejected, r.TryCompleteNode(out _), "완료 중복 없음");
            AssertRecaptureEqualsFile(dir);
        }

        [Test]
        public void TEST10_H02_VictoryWithExplicitCardSkip_PaysGoldAndHealOnce_AndAddsNoCard()
        {
            string dir = SoulPrisonPending(out string node, out _);
            var s = WinSpecial(dir, 12, out var start);
            var before = Snap(s.Run);
            int hpAfterBattle = start.Battle.Player.CurrentHP;
            Assert.AreEqual(OfficialCheckpointStatus.ActionRejected, s.TryFinishSpecialEventBattle(start.Battle, null, false, out var waiting), "선택도 건너뛰기도 없으면 대기");
            Assert.IsTrue(waiting.NeedsCardChoice);

            Ok(s.TryFinishSpecialEventBattle(start.Battle, null, true, out var applied), s, "victory + skip");
            Assert.IsTrue(applied.Ok);
            Assert.IsTrue(s.Run.TryGetFixedBattleReward(node, out var reward) && reward.Confirmed && reward.IsSpecialEventReward);
            Assert.IsNull(reward.ClaimedCardId, "건너뛰기: 카드 없음");
            int healed = reward.VictoryHealApplied.Actual;
            Assert.AreEqual(3, reward.VictoryHealApplied.Requested);
            Assert.AreEqual((before.Gold + 8, hpAfterBattle + healed, before.Deck, before.Relics),
                (s.Run.Gold, s.Run.CurrentHp, s.Run.Deck.Count, s.Run.OwnedRelicRecords.Count));
            Assert.AreEqual(before.BuffRemaining, s.Run.NodeBuffs.Single().RemainingNodes);

            var r = Reopen(dir);
            Assert.AreEqual((s.Run.Gold, s.Run.CurrentHp, s.Run.Deck.Count), (r.Run.Gold, r.Run.CurrentHp, r.Run.Deck.Count), "복원 후 같은 결과");
            Assert.IsTrue(r.Run.TryGetFixedBattleReward(node, out var restored) && restored.Confirmed && restored.ClaimedCardId == null);
            Ok(r.TryCompleteNode(out _), r, "②");
            AssertRecaptureEqualsFile(dir);
        }

        [Test]
        public void TEST11_H02_EmergencyStopDefeatAndOldSession_GiveNoRewardNoCompletionNoBuffDecrement()
        {
            string dir = SoulPrisonPending(out string node, out _);
            string pending = FileOf(dir);
            var s = Reopen(dir);
            var before = Snap(s.Run);
            Ok(s.TryEnterSpecialEventBattle(out var first), s, "enter 1");
            string entry = FileOf(dir);
            KillAll(first.Battle, "Imp049AH02:first");
            Ok(s.TryReturnToCheckpoint(), s, "emergency stop");
            Assert.AreEqual(RunOutcome.InProgress, s.Run.Outcome, "비상 중단은 패배가 아니다");
            Assert.AreEqual(entry, FileOf(dir), "체크포인트로 복귀: 파일 그대로");
            Assert.AreEqual(OfficialCheckpointStatus.InvalidRequest, s.TryFinishSpecialEventBattle(first.Battle, 0, false, out _), "이전 세션 승리 결과 거부");
            Assert.AreEqual((before.Gold, before.Hp, before.Deck, before.BuffRemaining),
                (s.Run.Gold, s.Run.CurrentHp, s.Run.Deck.Count, s.Run.NodeBuffs.Single().RemainingNodes), "보상·버프 차감 없음");
            Assert.IsFalse(s.Run.IsNodeCompleted(node));
            Assert.IsFalse(s.Run.TryGetFixedBattleReward(node, out _), "보상 기록 없음");

            // 새 Store에서 재진입 → 패배 → 정산 대기
            var r = Reopen(dir);
            Ok(r.TryEnterSpecialEventBattle(out var second), r, "enter 2");
            Assert.AreNotEqual(first.AttemptSessionId.ToString(), second.AttemptSessionId.ToString(), "새 세션");
            Assert.AreEqual(OfficialCheckpointStatus.InvalidRequest, r.TryFinishSpecialEventBattle(first.Battle, 0, false, out _), "다른 세션 결과 거부");
            Judge(second.Battle, "Imp049ALethal", c => c.Queue.EnqueueMain(new DamageAction { Source = c.Enemies.First(), Target = c.Player, BaseDamage = 9999, IgnoreShield = true, IgnoreDefense = true }));
            Assert.AreEqual(BattleOutcome.Defeat, second.Battle.Outcome);
            Ok(r.TryFinishSpecialEventBattle(second.Battle, null, false, out _), r, "defeat");
            Assert.AreEqual(OfficialCheckpointStatus.SettlementPending, OfficialRunCheckpointSession.TryResume(new OfficialRunCheckpointStore(dir), _official, out var none, out var settled, out _));
            Assert.IsNull(none);
            Assert.AreEqual((RunOutcome.Defeat, node), (settled.Settlement.Outcome, settled.Settlement.EndNodeId));
            Assert.IsFalse(settled.FixedBattleRewards.Any(x => x.NodeId == node), "패배 보상 없음");
            Assert.IsFalse(settled.Settlement.CompletedNodeIds.Contains(node), "노드 완료 없음");
            Assert.AreEqual(before.Gold, settled.Gold);
            Assert.AreEqual(OfficialCheckpointStatus.SettlementPending,
                OfficialRunCheckpointSession.TryStartNew(new OfficialRunCheckpointStore(dir), _official, "RUN-049A-NEXT", 1L, "NEC", Profile(), out _), "정산 전 새 런 없음");
            Assert.AreNotEqual(pending, FileOf(dir));
        }

        // ===== H04 CID1: 공식 L4 실제 공격 (TEST-14~16) =====

        /// <summary>정예 전투 세션을 라운드 단위로 진행해 L4 공격이 CID1 후보를 남길 때까지 돌린다. 적 처치·피해 주입 없음.</summary>
        private static PendingFloorDebuffCandidate DriveUntilCrusadeCandidate(BattleContext battle)
        {
            for (int round = 1; round <= 8 && battle.PendingFloorDebuffCandidates.Count == 0; round++)
            {
                Assert.AreEqual(BattleOutcome.None, battle.Outcome, "L4 공격 전 전투 종료");
                battle.StartPlayerTurn();
                battle.EndPlayerTurn();
            }
            return battle.PendingFloorDebuffCandidates.Single();
        }

        /// <summary>4층 정예 진입 직전(F4-N5, Map) 체크포인트.</summary>
        private string EliteCheckpoint()
        {
            string dir = NewDir();
            var s = Start(new OfficialRunCheckpointStore(dir), EliteSeed, "RUN-049A-H04");
            PlayUntil(s, x => x.Run.Floor == 4 && x.Run.Node == 5);
            Assert.AreEqual(NodeKind.Elite, KindOf(s));
            Assert.IsEmpty(s.Run.FloorDebuffs);
            return dir;
        }

        [Test]
        public void TEST14_H04_RealL4Attack_CreatesCid1Candidate_EmergencyStopDiscardsIt_VictorySettlesOnce_AndFileRestores()
        {
            string dir = EliteCheckpoint();
            var s = Reopen(dir);
            Ok(s.TryEnterBattle(out var first), s, "enter elite 1");
            string entry = FileOf(dir);
            CollectionAssert.AreEqual(new[] { "RD16-L4", "RD16-N41" }, first.Enemies.Select(e => e.DataId).ToArray(), "공식 ENC.F4.E1");
            Assert.AreEqual(0, first.Player.Statuses.Stacks(StatusType.Vulnerable));

            var c1 = DriveUntilCrusadeCandidate(first);
            Assert.AreEqual((Crusade, 4, FloorDebuffSourceKind.EliteBattle), (c1.DefinitionId, c1.Floor, c1.SourceKind));
            StringAssert.StartsWith("Battle:" + first.SessionId + ":", c1.CauseId, "원인 ID = 전투 세션·판정 단위·사건");
            Assert.AreEqual(1, first.Player.Statuses.Stacks(StatusType.Vulnerable), "L4 공격의 Vulnerable 1만 (압박은 다음 전투부터)");
            Assert.IsEmpty(s.Run.FloorDebuffs, "후보는 승리 정산 전 런에 반영되지 않는다");
            Assert.AreEqual(entry, FileOf(dir), "전투 중 저장 없음");

            // 비상 중단: 후보 폐기, 처리 표식 없음
            Ok(s.TryReturnToCheckpoint(), s, "emergency stop");
            Assert.IsEmpty(s.Run.FloorDebuffs);
            Assert.IsFalse(s.Run.AppliedFloorDebuffSettlementKeys.Any(k => k.Contains(c1.CauseId)), "중단 세션 원인은 처리되지 않음");
            Assert.AreEqual(entry, FileOf(dir));

            // 새 Store에서 재진입: 새 세션의 실제 공격이 새 원인을 만든다
            var r = Reopen(dir);
            Ok(r.TryEnterBattle(out var second), r, "enter elite 2");
            Assert.AreNotEqual(first.SessionId, second.SessionId);
            var c2 = DriveUntilCrusadeCandidate(second);
            Assert.AreNotEqual(c1.CauseId, c2.CauseId);
            StringAssert.StartsWith("Battle:" + second.SessionId + ":", c2.CauseId);
            KillAll(second, "Imp049AH04");
            Ok(r.TryFinishBattle(second, out var offer), r, "elite victory");
            var pressure = r.Run.FloorDebuffs.Single();
            Assert.AreEqual((Crusade, c2.CauseId, 4, FloorDebuffSourceKind.EliteBattle), (pressure.DefinitionId, pressure.CauseId, pressure.Floor, pressure.SourceKind), "승리 정산 1회 반영");
            CollectionAssert.IsSubsetOf(new[] { "Cause:" + c2.CauseId, "BattleSettlement:" + second.SessionId }, r.Run.AppliedFloorDebuffSettlementKeys.ToArray());
            Assert.AreNotEqual(OfficialCheckpointStatus.Ok, r.TryFinishBattle(second, out _), "같은 전투 재정산 요청 거부");
            Assert.AreEqual(1, r.Run.FloorDebuffs.Count, "같은 전투 재정산 없음");
            if (offer != null) Ok(r.TryConfirmReward(offer.CanSkipCard ? (int?)null : 0), r, "reward");
            Ok(r.TryCompleteNode(out _), r, "complete elite");

            // 파일 복원: 원인 ID·처리 표식·인스턴스 그대로
            var restored = Reopen(dir);
            var kept = restored.Run.FloorDebuffs.Single();
            Assert.AreEqual((pressure.InstanceKey, pressure.CauseId, pressure.InstanceSequence), (kept.InstanceKey, kept.CauseId, kept.InstanceSequence));
            CollectionAssert.AreEqual(r.Run.AppliedFloorDebuffSettlementKeys.OrderBy(k => k, StringComparer.Ordinal).ToArray(),
                restored.Run.AppliedFloorDebuffSettlementKeys.OrderBy(k => k, StringComparer.Ordinal).ToArray());
            AssertRecaptureEqualsFile(dir);
        }

        /// <summary>L4 실제 공격 → 승리 정산 → 노드 완료까지 마친 체크포인트(F4-N6 Map)와 그 원인 ID.</summary>
        private string SettledCrusade(out string causeId)
        {
            string dir = EliteCheckpoint();
            var s = Reopen(dir);
            Ok(s.TryEnterBattle(out var battle), s, "enter elite");
            causeId = DriveUntilCrusadeCandidate(battle).CauseId;
            KillAll(battle, "Imp049AH04");
            Ok(s.TryFinishBattle(battle, out var offer), s, "victory");
            if (offer != null) Ok(s.TryConfirmReward(offer.CanSkipCard ? (int?)null : 0), s, "reward");
            Ok(s.TryCompleteNode(out _), s, "complete");
            Assert.AreEqual("F4-N6", s.Run.CurrentNodeId);
            return dir;
        }

        [Test]
        public void TEST15_H04_RestoredPressure_AppliesOnceAtNextBattle_AndTheSameCauseIsNeverReprocessed()
        {
            string dir = SettledCrusade(out string cause);
            var s = Reopen(dir);
            Assert.AreEqual(FloorDebuffAcquireResult.AlreadyPresent, Reacquire(s.Run, cause), "복원 뒤 같은 원인 재처리 차단");
            Assert.AreEqual(1, s.Run.FloorDebuffs.Count);
            PlayNode(s); // F4-N6 상점
            Assert.AreEqual(NodeKind.Battle, KindOf(s));

            Ok(s.TryEnterBattle(out var next), s, "next battle");
            Assert.AreEqual(0, next.Player.Statuses.Stacks(StatusType.Vulnerable), "진입만으로는 적용 전");
            next.StartPlayerTurn(); // 첫 턴 시작 = 전투 시작 지속 효과 적용 시점 (`RD-10` S03)
            Assert.AreEqual(1, next.Player.Statuses.Stacks(StatusType.Vulnerable), "다음 전투 시작 Vulnerable 1");
            Ok(s.TryReturnToCheckpoint(), s, "emergency stop");
            var again = Reopen(dir);
            Ok(again.TryEnterBattle(out var retry), again, "re-enter");
            retry.StartPlayerTurn();
            Assert.AreEqual(1, retry.Player.Statuses.Stacks(StatusType.Vulnerable), "새 세션에도 한 번만 (누적 없음)");
            KillAll(retry, "Imp049AH04:next");
            Ok(again.TryFinishBattle(retry, out var offer), again, "victory");
            Assert.AreEqual(cause, again.Run.FloorDebuffs.Single().CauseId, "일반 전투는 새 압박을 만들지 않고 기존 1개 유지");
            if (offer != null) Ok(again.TryConfirmReward(offer.CanSkipCard ? (int?)null : 0), again, "reward");
            Ok(again.TryCompleteNode(out _), again, "complete");
            Assert.AreEqual(FloorDebuffAcquireResult.AlreadyPresent, Reacquire(Reopen(dir).Run, cause));
        }

        private static FloorDebuffAcquireResult Reacquire(RunState run, string cause)
        {
            RunPersistentEffects.TryAcquireFloorDebuffFromEvent(run, Crusade, cause, out _, out var result);
            return result;
        }

        [Test]
        public void TEST16_H04_FloorChangeRemovesPressure_ButKeepsTheProcessedMarker_AndTheSameCauseStaysBlocked()
        {
            string dir = SettledCrusade(out string cause);
            var s = Reopen(dir);
            PlayUntil(s, x => x.Run.Floor == 5);
            Assert.IsEmpty(s.Run.FloorDebuffs, "층 이동으로 4층 압박 제거");
            var r = Reopen(dir);
            Assert.IsEmpty(r.Run.FloorDebuffs);
            Assert.IsTrue(r.Run.AppliedFloorDebuffSettlementKeys.Contains("Cause:" + cause), "층 이동 뒤에도 처리 표식 유지 (복원)");
            Assert.AreEqual(FloorDebuffAcquireResult.AlreadyPresent, Reacquire(r.Run, cause), "같은 원인 재처리 없음");
            Assert.IsEmpty(r.Run.FloorDebuffs);
            Ok(r.TryEnterBattle(out var f5), r, "F5 battle");
            f5.StartPlayerTurn();
            Assert.AreEqual(0, f5.Player.Statuses.Stacks(StatusType.Vulnerable), "5층 전투에 4층 압박 없음");
        }

        [Test]
        public void TEST16_H04_PurifyKeepsTheMarker_AndControlledCoreReacquisitionNeedsANewCause()
        {
            string dir = SettledCrusade(out string cause);
            var s = Reopen(dir);
            PlayNode(s); // F4-N6 상점
            PlayNode(s); // F4-N7 전투
            Assert.AreEqual(NodeKind.Rest, KindOf(s));
            Ok(s.TryEnterRest(out _), s, "rest");
            var target = s.Run.FloorDebuffs.Single();
            Ok(s.TryRestPurifyFloorDebuff(target.InstanceSequence, out _), s, "purify");
            Assert.IsEmpty(s.Run.FloorDebuffs);

            var r = Reopen(dir);
            Assert.IsEmpty(r.Run.FloorDebuffs, "정화 복원");
            Assert.IsTrue(r.Run.AppliedFloorDebuffSettlementKeys.Contains("Cause:" + cause), "정화 뒤에도 처리 표식 유지");
            Assert.AreEqual(FloorDebuffAcquireResult.AlreadyPresent, Reacquire(r.Run, cause), "정화 후 같은 원인으로 되살리지 않음");
            Assert.IsEmpty(r.Run.FloorDebuffs);

            // 통제된 Core 재획득: 새 원인 ID면 정상 획득 1회, 그 원인도 다시는 처리되지 않는다 (`RD-10` CID1 후속, IMP-049A 범위)
            string fresh = "Imp049A:Controlled:NewCause";
            Assert.IsTrue(RunPersistentEffects.TryAcquireFloorDebuffFromEvent(r.Run, Crusade, fresh, out var again, out var result));
            Assert.AreEqual(FloorDebuffAcquireResult.Ok, result);
            Assert.AreEqual((fresh, 4), (again.CauseId, again.Floor));
            Assert.AreNotEqual(target.InstanceSequence, again.InstanceSequence, "새 인스턴스");
            Assert.AreEqual(FloorDebuffAcquireResult.AlreadyPresent, Reacquire(r.Run, fresh));
            Assert.AreEqual(FloorDebuffAcquireResult.AlreadyPresent, Reacquire(r.Run, cause));
            Assert.AreEqual(1, r.Run.FloorDebuffs.Count);
        }

        [Test]
        public void TEST17_H04_SameEliteCheckpointAndSameInputs_GiveTheSameFile_AndRestoreConsumesNoRng()
        {
            string elite = FileOf(EliteCheckpoint());
            string Play()
            {
                string dir = CopyOf(elite);
                var s = Reopen(dir);
                string rng = Rng(s.Run);
                Assert.AreEqual(rng, Rng(Reopen(dir).Run), "복원 난수 소비 0");
                Ok(s.TryEnterBattle(out var battle), s, "enter");
                DriveUntilCrusadeCandidate(battle);
                KillAll(battle, "Imp049AH04:det");
                Ok(s.TryFinishBattle(battle, out var offer), s, "victory");
                if (offer != null) Ok(s.TryConfirmReward(offer.CanSkipCard ? (int?)null : 0), s, "reward");
                Ok(s.TryCompleteNode(out _), s, "complete");
                return FileOf(dir);
            }
            Assert.AreEqual(Play(), Play());
        }

        // ===== T10-24 노드 버프 수명 (TEST-12·13) =====

        [Test]
        public void TEST12_TEST13_NodeBuffLifetime_PersistsAcrossCheckpoints_AppliesOncePerSession_AndDecrementsOnlyOnCompletion()
        {
            string dir = NewDir();
            var s = Start(new OfficialRunCheckpointStore(dir), SoulPrisonSeed, "RUN-049A-T1024");
            PlayUntil(s, x => KindOf(x) == NodeKind.Rest, restBuffFirst: true);
            string restNode = s.Run.CurrentNodeId;
            Ok(s.TryEnterRest(out var rest), s, "rest");
            var shieldBuff = rest.BuffCandidates.FirstOrDefault(b => b.EffectKind == NodeBuffEffectKind.BattleStartPlayerShield)
                ?? rest.BuffCandidates[0];
            Ok(s.TryRestAcquireBuff(shieldBuff.Id, out _), s, "acquire buff");
            var buff = s.Run.NodeBuffs.Single();
            int remaining = buff.RemainingNodes;
            Assert.AreEqual(restNode, buff.AcquiredNodeId);

            // 획득 노드 완료는 차감하지 않는다; 복원 후 재완료로 두 번 차감하지 않는다
            var beforeComplete = Reopen(dir);
            Assert.AreEqual(remaining, beforeComplete.Run.NodeBuffs.Single().RemainingNodes);
            Ok(beforeComplete.TryCompleteNode(out _), beforeComplete, "complete acquisition node");
            Assert.AreEqual(remaining, beforeComplete.Run.NodeBuffs.Single().RemainingNodes, "획득 노드 차감 제외");
            var r = Reopen(dir);
            Assert.AreEqual(OfficialCheckpointStatus.ActionRejected, r.TryCompleteNode(out _), "완료 중복 없음");
            Assert.AreEqual((buff.InstanceId.ToString(), remaining), (r.Run.NodeBuffs.Single().InstanceId.ToString(), r.Run.NodeBuffs.Single().RemainingNodes), "인스턴스 ID 재발급 없음");

            // 다음 노드들: 전투 시작 적용은 세션마다 1회, 차감은 노드 완료 ②에서 1회
            int guard = 0;
            while (r.Run.NodeBuffs.Count > 0 && guard++ < 12)
            {
                string node = r.Run.CurrentNodeId;
                int left = r.Run.NodeBuffs.Single().RemainingNodes;
                var kind = KindOf(r);
                if (kind == NodeKind.Battle || kind == NodeKind.Elite || kind == NodeKind.Boss)
                {
                    Ok(r.TryEnterBattle(out var b1), r, node + " enter");
                    b1.StartPlayerTurn();
                    string start1 = b1.Player.Shield + ":" + b1.Player.Statuses.Stacks(StatusType.Vulnerable);
                    Ok(r.TryReturnToCheckpoint(), r, node + " stop");
                    var again = Reopen(dir);
                    Ok(again.TryEnterBattle(out var b2), again, node + " re-enter");
                    b2.StartPlayerTurn();
                    Assert.AreEqual(start1, b2.Player.Shield + ":" + b2.Player.Statuses.Stacks(StatusType.Vulnerable), node + " 새 세션 시작 상태 동일 (누적 0)");
                    if (buff.EffectKind == NodeBuffEffectKind.BattleStartPlayerShield)
                        Assert.AreEqual(buff.Value, b2.Player.Shield, node + " 전투 시작 Shield 1회");
                    KillAll(b2, "Imp049AT1024:" + node);
                    Ok(again.TryFinishBattle(b2, out var offer), again, node + " finish");
                    Assert.AreEqual(left, again.Run.NodeBuffs.Single().RemainingNodes, node + " ① 단계 차감 없음");
                    if (offer != null) Ok(again.TryConfirmReward(offer.CanSkipCard ? (int?)null : 0), again, node + " reward");
                    r = Reopen(dir);
                    Assert.AreEqual(left, r.Run.NodeBuffs.Single().RemainingNodes, node + " 복원 후에도 ① 단계 차감 없음");
                    Ok(r.TryCompleteNode(out _), r, node + " complete");
                }
                else
                {
                    PlayNode(r);
                }
                r = Reopen(dir);
                Assert.AreEqual(left - 1, r.Run.NodeBuffs.Sum(b => b.RemainingNodes), node + " 완료 ②에서 정확히 1 차감 (0이면 만료 제거)");
                Assert.AreEqual(OfficialCheckpointStatus.ActionRejected, r.TryCompleteNode(out _), node + " 복원 뒤 재완료 차감 없음");
            }
            Assert.IsEmpty(r.Run.NodeBuffs, "만료");
            AssertRecaptureEqualsFile(dir);
        }
    }
}
