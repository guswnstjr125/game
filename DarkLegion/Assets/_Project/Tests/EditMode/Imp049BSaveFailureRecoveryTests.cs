using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-049B (#213) 저장 실패·원본 보호·정산 검증. 공식 런 v4·프로필 v3 실제 파일 경로에 단계별 실패를 주입하고,
    /// 새 Store로 파일에서 다시 열어 정상본 보존·진행 잠금·같은 확정 상태 재시도·비용/보상/난수/완료 키 재실행 0·정산 1회를 확인한다
    /// (`RD-19` §3·§5·§7·§8·§9, H03, 049B-ALT-01~03). 기존 IMP-046~049A 테스트로 이미 입증된 경계는 다시 만들지 않는다.
    /// </summary>
    [Category("IMP_049B")]
    public sealed class Imp049BSaveFailureRecoveryTests
    {
        private static OfficialProductCatalog _official;
        private readonly List<string> _dirs = new List<string>();

        /// <summary>
        /// 실제 디스크 위의 단계별 실패 주입 래퍼. <see cref="Fail"/>로 연산·횟수·경로를 정한다.
        /// 부분 쓰기는 임시 파일에 절반만 쓰고 실패한다. <see cref="AfterRead"/>는 읽기 직후 외부 변경을 흉내 낸다.
        /// </summary>
        private sealed class FaultFs : ISaveFileSystem
        {
            private readonly PhysicalSaveFileSystem _p = new PhysicalSaveFileSystem();
            private string _op;
            private int _remaining;
            private Func<string, bool> _where = _ => true;
            public bool FailTempCleanup;
            public Action<string> AfterRead;
            public int Injected;

            public void Fail(string op, int times = 1, Func<string, bool> where = null)
            {
                _op = op;
                _remaining = times;
                _where = where ?? (_ => true);
            }

            public void Clear()
            {
                _op = null;
                _remaining = 0;
                FailTempCleanup = false;
            }

            private bool Hit(string op, string path)
            {
                if (_op != op || _remaining <= 0 || !_where(path)) return false;
                _remaining--;
                Injected++;
                return true;
            }

            public void CreateDirectory(string path)
            {
                if (Hit("CreateDirectory", path)) throw new IOException("injected directory failure");
                _p.CreateDirectory(path);
            }

            public bool Exists(string path) => _p.Exists(path);

            public string ReadAllText(string path)
            {
                if (Hit("Read", path)) throw new IOException("injected read failure");
                string text = _p.ReadAllText(path);
                AfterRead?.Invoke(path);
                return text;
            }

            public void WriteAllText(string path, string contents)
            {
                if (Hit("Write", path)) throw new IOException("injected temporary write failure");
                if (Hit("PartialWrite", path))
                {
                    _p.WriteAllText(path, contents.Substring(0, contents.Length / 2));
                    throw new IOException("injected partial write");
                }
                _p.WriteAllText(path, contents);
            }

            public void Move(string source, string destination)
            {
                if (Hit("Move", destination)) throw new IOException("injected move failure");
                _p.Move(source, destination);
            }

            public void Replace(string source, string destination)
            {
                if (Hit("Replace", destination)) throw new IOException("injected replace failure");
                _p.Replace(source, destination);
            }

            public void Delete(string path)
            {
                if (FailTempCleanup && path.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) throw new UnauthorizedAccessException("injected cleanup failure");
                if (Hit("Delete", path)) throw new IOException("injected delete failure");
                _p.Delete(path);
            }

            public string[] GetFiles(string path, string pattern) => _p.GetFiles(path, pattern);
        }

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
            string d = Path.Combine(Path.GetTempPath(), "dl-imp049b-" + Guid.NewGuid().ToString("N"));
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

        /// <summary>새 Store(물리 파일 시스템)로 파일에서 다시 연다: 프로세스 재시작과 같은 경계.</summary>
        private static OfficialRunCheckpointSession Reopen(string dir)
        {
            var store = new OfficialRunCheckpointStore(dir);
            store.CleanupTemporaryFiles();
            var status = OfficialRunCheckpointSession.TryResume(store, _official, out var s, out _, out string error);
            Assert.AreEqual(OfficialCheckpointStatus.Ok, status, error);
            return s;
        }

        private string CopyOf(string json)
        {
            string dir = NewDir();
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, OfficialRunCheckpointStore.FileName), json);
            return dir;
        }

        private static string RunPath(string dir) => Path.Combine(dir, OfficialRunCheckpointStore.FileName);

        private static string FileOf(string dir) => File.ReadAllText(RunPath(dir));

        private static string Rng(RunState run) => run.CaptureRngState().ToJson();

        private static string Captured(OfficialRunCheckpointSession s) => CapturedAs(s, s.Phase);

        private static string CapturedAs(OfficialRunCheckpointSession s, OfficialRunSavePhase phase)
        {
            var dto = OfficialRunSave.Capture(s.Run);
            dto.Phase = phase;
            return OfficialRunSave.ToJson(dto);
        }

        private static NodeKind KindOf(OfficialRunCheckpointSession s) => s.Run.Map.KindAt(s.Run.Floor, s.Run.Node);

        private static void Ok(OfficialCheckpointStatus status, OfficialRunCheckpointSession s, string what) =>
            Assert.AreEqual(OfficialCheckpointStatus.Ok, status, what + " " + s.LastActionStatus + " " + s.LastSaveFailure?.Code + "@" + s.LastSaveFailure?.Stage);

        /// <summary>저장 실패 직후 공통 단언: 실패 코드·단계, 정상본 원문(바이트) 보존, 임시 파일 없음, 잠금.</summary>
        private static void AssertFailedAndProtected(OfficialCheckpointStatus status, OfficialRunCheckpointSession s, string dir, byte[] original, string code, string stage)
        {
            Assert.AreEqual(OfficialCheckpointStatus.SaveFailed, status, "저장 실패를 성공으로 보고하지 않는다");
            Assert.IsTrue(s.IsSaveBlocked, "저장 실패 중 진행 잠금");
            Assert.IsFalse(s.IsPlayable);
            Assert.AreEqual((code, stage), (s.LastSaveFailure.Code, s.LastSaveFailure.Stage));
            CollectionAssert.AreEqual(original, File.ReadAllBytes(RunPath(dir)), "직전 정상본 바이트 보존");
            Assert.IsEmpty(Directory.GetFiles(dir, "*.tmp"), "실패한 임시 파일 정리");
        }

        private static void AssertRecaptureEqualsFile(string dir)
        {
            var r = Reopen(dir);
            Assert.AreEqual(FileOf(dir), Captured(r), "복원 → 재캡처 = 파일 (ID·키·RNG 재발급 없음)");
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
            Judge(ctx, "Imp049BHit", c => c.Queue.EnqueueMain(new DamageAction { Source = c.Enemies.First(e => !e.IsDead), Target = c.Player, BaseDamage = damage, IgnoreShield = true, IgnoreDefense = true }));

        private static void Lethal(BattleContext ctx) => HitPlayer(ctx, 9999);

        /// <summary>현재 칸을 공식 흐름으로 처리(①)하고 완료(②)한다. 전투에서 <paramref name="hit"/>만큼 실제 피해를 받는다.</summary>
        private static void PlayNode(OfficialRunCheckpointSession s, int hit = 0, bool restBuffFirst = false)
        {
            string node = s.Run.CurrentNodeId;
            switch (KindOf(s))
            {
                case NodeKind.Battle:
                case NodeKind.Elite:
                case NodeKind.Boss:
                {
                    Ok(s.TryEnterBattle(out var battle), s, node + " battle");
                    if (hit > 0) HitPlayer(battle, hit);
                    KillAll(battle, "Imp049B:" + node);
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

        private static void PlayUntil(OfficialRunCheckpointSession s, Func<OfficialRunCheckpointSession, bool> stop, int hit = 0, bool restBuffFirst = false)
        {
            for (int guard = 0; guard < 60 && !stop(s); guard++) PlayNode(s, hit, restBuffFirst);
            Assert.IsTrue(stop(s), "목표 칸에 도달하지 못함: " + s.Run.CurrentNodeId);
        }

        private (OfficialRunCheckpointSession s, FaultFs fs, string dir) Faulty(long seed, string runId)
        {
            string dir = NewDir();
            var fs = new FaultFs();
            return (Start(new OfficialRunCheckpointStore(dir, fs), seed, runId), fs, dir);
        }

        private static string Profile(string dir) => File.ReadAllText(new OfficialProfileFileStore(dir).FilePath);

        private static void CreateProfile(string dir) =>
            Assert.AreEqual(OfficialProfileStoreStatus.Ok, new OfficialProfileFileStore(dir).TryCreateNew(out _, out _, out _));

        // ===== TEST-02 임시 파일 쓰기 실패 (049B-ALT-01) =====

        [TestCase("Write", "WriteTemporary")]
        [TestCase("PartialWrite", "WriteTemporary")]
        [TestCase("CreateDirectory", "CreateDirectory")]
        public void TEST02_OfficialRunTemporaryWriteStageFailure_KeepsTheOriginal_AndRetryWritesTheSameConfirmedState(string op, string stage)
        {
            var (s, fs, dir) = Faulty(47001L, "RUN-049B-T02");
            byte[] map = File.ReadAllBytes(RunPath(dir));
            fs.Fail(op);
            fs.FailTempCleanup = op == "PartialWrite";
            var status = s.TryEnterBattle(out var hidden);
            Assert.IsNull(hidden, "진입 체크포인트 저장 전에는 전투를 공개하지 않는다");
            Assert.AreEqual(OfficialCheckpointStatus.SaveFailed, status);
            Assert.AreEqual(("SAVE_WRITE_FAILED", stage), (s.LastSaveFailure.Code, s.LastSaveFailure.Stage));
            CollectionAssert.AreEqual(map, File.ReadAllBytes(RunPath(dir)), "정상본 바이트 보존");
            if (op == "PartialWrite")
            {
                // 정리까지 실패하면 미확정 임시 파일이 남지만 확정 파일은 그대로다. 다음 시작의 정리가 이 경로 것만 지운다.
                Assert.AreEqual(1, Directory.GetFiles(dir, "*.tmp").Length);
                var reopened = Reopen(dir);
                Assert.IsEmpty(Directory.GetFiles(dir, "*.tmp"));
                Assert.AreEqual(OfficialRunSavePhase.Map, reopened.Phase, "부분 쓰기 내용은 읽히지 않는다");
            }
            else Assert.IsEmpty(Directory.GetFiles(dir, "*.tmp"));
            Assert.AreEqual(OfficialCheckpointStatus.SaveBlocked, s.TryEnterBattle(out _), "잠금");

            string rng = Rng(s.Run);
            fs.Clear();
            Ok(s.RetrySave(), s, "retry");
            Assert.AreEqual(OfficialRunSavePhase.BattleEntry, s.Phase);
            Assert.AreEqual(rng, Rng(s.Run), "재시도는 난수를 소비하지 않는다");
            Assert.AreEqual(s.SavedJson, FileOf(dir));
            AssertRecaptureEqualsFile(dir);
        }

        [Test]
        public void TEST02_OfficialProfileTemporaryWriteFailure_CreatesNothingOrKeepsTheOriginal_AndSettlesOnceAfterRetry()
        {
            string dir = NewDir();
            var fs = new FaultFs();
            var profiles = new OfficialProfileFileStore(dir, fs);

            // 최초 생성 실패: 프로필을 공개하지 않는다
            fs.Fail("Write", where: p => p.Contains(OfficialProfileFileStore.FileName));
            Assert.AreEqual(OfficialProfileStoreStatus.SaveFailed, profiles.TryCreateNew(out var none, out _, out var createFail));
            Assert.IsNull(none);
            Assert.AreEqual(("SAVE_WRITE_FAILED", "WriteTemporary"), (createFail.Code, createFail.Stage));
            Assert.IsFalse(profiles.HasProfile);
            fs.Clear();
            Assert.AreEqual(OfficialProfileStoreStatus.Ok, profiles.TryCreateNew(out _, out _, out _));
            byte[] fresh = File.ReadAllBytes(profiles.FilePath);

            // 정산 반영 저장의 임시 파일 쓰기 실패: 프로필·런 파일 보존, 같은 대상으로 1회 정산
            var runs = new OfficialRunCheckpointStore(dir, fs);
            var s = Start(runs, 47001L, "RUN-049B-T02P");
            Ok(s.TryForfeit(), s, "forfeit");
            byte[] pending = File.ReadAllBytes(RunPath(dir));
            fs.Fail("PartialWrite", where: p => p.Contains(OfficialProfileFileStore.FileName));
            Assert.AreEqual(OfficialSettlementRecoveryStatus.ProfileSaveFailed,
                OfficialSettlementRecovery.TrySettlePendingFromFiles(runs, profiles, _official, out var failed));
            Assert.AreEqual(("SAVE_WRITE_FAILED", "WriteTemporary"), (failed.Failure.Code, failed.Failure.Stage));
            CollectionAssert.AreEqual(fresh, File.ReadAllBytes(profiles.FilePath), "프로필 정상본 보존");
            CollectionAssert.AreEqual(pending, File.ReadAllBytes(RunPath(dir)), "정산 대상 보존");
            Assert.IsEmpty(Directory.GetFiles(dir, "*.tmp"));
            Assert.AreEqual(OfficialCheckpointStatus.SettlementPending,
                OfficialRunCheckpointSession.TryStartNew(runs, _official, "RUN-049B-NEW", 1L, "NEC", Profile(), out _), "정산 대기 중 새 런 없음");

            fs.Clear();
            Assert.AreEqual(OfficialSettlementRecoveryStatus.Settled,
                OfficialSettlementRecovery.TrySettlePendingFromFiles(new OfficialRunCheckpointStore(dir), new OfficialProfileFileStore(dir), _official, out var settled));
            Assert.AreEqual(1, settled.ProfileState.ForfeitCount, "1회 반영");
            Assert.AreEqual(OfficialSettlementRecoveryStatus.NoPendingSettlement,
                OfficialSettlementRecovery.TrySettlePendingFromFiles(new OfficialRunCheckpointStore(dir), new OfficialProfileFileStore(dir), _official, out _), "재정산 없음");
        }

        // ===== TEST-04 읽기 오류·손상 (049B-ALT-01) =====

        [Test]
        public void TEST04_ReadErrors_AreNotTreatedAsMissingFiles_AndNothingIsOverwrittenOrCreated()
        {
            string dir = NewDir();
            CreateProfile(dir);
            var good = Start(new OfficialRunCheckpointStore(dir), 47001L, "RUN-049B-T04");
            Ok(good.TryForfeit(), good, "pending target");
            byte[] run = File.ReadAllBytes(RunPath(dir));
            byte[] profile = File.ReadAllBytes(new OfficialProfileFileStore(dir).FilePath);

            var fs = new FaultFs();
            var runs = new OfficialRunCheckpointStore(dir, fs);
            var profiles = new OfficialProfileFileStore(dir, fs);

            // 런 파일 읽기 오류: 파일 없음이 아니다
            fs.Fail("Read", int.MaxValue, p => p.EndsWith(OfficialRunCheckpointStore.FileName));
            Assert.AreEqual(OfficialCheckpointStatus.CheckpointUnreadable, OfficialRunCheckpointSession.TryResume(runs, _official, out var none, out var pendingDto, out _));
            Assert.IsNull(none);
            Assert.IsNull(pendingDto);
            Assert.AreEqual(OfficialCheckpointStatus.CheckpointUnreadable,
                OfficialRunCheckpointSession.TryStartNew(runs, _official, "RUN-049B-T04N", 2L, "NEC", Profile(), out var started), "새 런으로 대체하지 않는다");
            Assert.IsNull(started);
            Assert.AreEqual(OfficialSettlementRecoveryStatus.RunCheckpointInvalid, OfficialSettlementRecovery.TrySettlePendingFromFiles(runs, profiles, _official, out _));

            // 프로필 파일 읽기 오류: 새 프로필로 만들지 않고 정산하지 않는다
            fs.Fail("Read", int.MaxValue, p => p.EndsWith(OfficialProfileFileStore.FileName));
            Assert.AreEqual(OfficialProfileStoreStatus.Unreadable, profiles.TryLoad(out _, out _, out _));
            Assert.AreEqual(OfficialProfileStoreStatus.AlreadyExists, profiles.TryCreateNew(out _, out _, out _), "읽기 오류 프로필을 덮지 않는다");
            Assert.AreEqual(OfficialSettlementRecoveryStatus.ProfileUnavailable, OfficialSettlementRecovery.TrySettlePendingFromFiles(runs, profiles, _official, out _));

            CollectionAssert.AreEqual(run, File.ReadAllBytes(RunPath(dir)), "런 파일 원문 보존");
            CollectionAssert.AreEqual(profile, File.ReadAllBytes(profiles.FilePath), "프로필 원문 보존");
            fs.Clear();
            Assert.AreEqual(OfficialSettlementRecoveryStatus.Settled, OfficialSettlementRecovery.TrySettlePendingFromFiles(runs, profiles, _official, out _), "오류가 풀리면 같은 대상으로 정산");
        }

        [Test]
        public void TEST04_CheckpointReadFailureDuringReplace_BlocksWithoutWriting_AndMissingRequiredFieldIsRejectedWithoutRepair()
        {
            var (s, fs, dir) = Faulty(47001L, "RUN-049B-T04R");
            byte[] map = File.ReadAllBytes(RunPath(dir));
            fs.Fail("Read", 1, p => p.EndsWith(OfficialRunCheckpointStore.FileName));
            AssertFailedAndProtected(s.TryEnterBattle(out _), s, dir, map, "SAVE_READ_FAILED", "CompareCheckpoint");
            fs.Clear();
            Ok(s.RetrySave(), s, "retry after read error");
            Assert.AreEqual(OfficialRunSavePhase.BattleEntry, s.Phase);

            // 필수 필드 누락: 값을 채우거나 파일을 지우지 않는다
            string valid = FileOf(dir);
            int at = valid.IndexOf("\"CurrentHp\":", StringComparison.Ordinal);
            Assert.Greater(at, 0);
            string broken = valid.Substring(0, at) + "\"CurrentHpMissing\":" + valid.Substring(at + "\"CurrentHp\":".Length);
            File.WriteAllText(RunPath(dir), broken);
            var status = OfficialRunCheckpointSession.TryResume(new OfficialRunCheckpointStore(dir), _official, out var none, out _, out _);
            Assert.AreNotEqual(OfficialCheckpointStatus.Ok, status);
            Assert.AreNotEqual(OfficialCheckpointStatus.NoCheckpoint, status);
            Assert.IsNull(none);
            // 손상 파일 위에 이전 세션이 새 체크포인트를 덮어 '복구'하지 않는다
            Ok(s.TryReturnToCheckpoint(), s, "session-local checkpoint");
            Assert.AreEqual(OfficialCheckpointStatus.SaveFailed, s.TryEnterBattle(out var overwrite));
            Assert.IsNull(overwrite);
            Assert.AreEqual("CHECKPOINT_MISMATCH", s.LastSaveFailure.Code);
            Assert.AreEqual(broken, FileOf(dir), "손상 파일 원문 보존");
        }

        // ===== TEST-06 보상 확정 저장 실패 =====

        [Test]
        public void TEST06_NormalRewardConfirmSaveFailure_KeepsRewardPending_AndRetryAppliesGoldAndCardOnce()
        {
            var (s, fs, dir) = Faulty(47001L, "RUN-049B-T06");
            Ok(s.TryEnterBattle(out var battle), s, "enter");
            KillAll(battle, "T06");
            Ok(s.TryFinishBattle(battle, out var offer), s, "finish");
            byte[] pending = File.ReadAllBytes(RunPath(dir));
            (int gold, int deck) before = (s.Run.Gold, s.Run.Deck.Count);
            string rng = Rng(s.Run);

            fs.Fail("Replace");
            AssertFailedAndProtected(s.TryConfirmReward(0), s, dir, pending, "SAVE_WRITE_FAILED", "ReplaceFile");
            Assert.AreEqual((before.gold + offer.Gold, before.deck + 1), (s.Run.Gold, s.Run.Deck.Count), "확정 상태는 메모리에 한 번");
            Assert.AreEqual(OfficialCheckpointStatus.SaveBlocked, s.TryConfirmReward(0));
            Assert.AreEqual(OfficialCheckpointStatus.SaveBlocked, s.TryCompleteNode(out _));

            // 재시도 전 종료: 파일은 보상 대기, 같은 후보
            var crashed = Reopen(CopyOf(FileOf(dir)));
            Assert.AreEqual(OfficialRunSavePhase.RewardPending, crashed.Phase);
            Assert.AreEqual(before, (crashed.Run.Gold, crashed.Run.Deck.Count), "미저장 보상은 지급되지 않았다");
            Assert.IsTrue(crashed.TryGetRevealedReward(out var same));
            CollectionAssert.AreEqual(offer.CardChoices.ToArray(), same.CardChoices.ToArray());

            fs.Clear();
            Ok(s.RetrySave(), s, "retry");
            Assert.AreEqual(rng, Rng(s.Run));
            var r = Reopen(dir);
            Assert.AreEqual((before.gold + offer.Gold, before.deck + 1), (r.Run.Gold, r.Run.Deck.Count), "골드·카드 1회");
            Assert.AreEqual(offer.CardChoices[0], r.Run.Deck.Last().CardId);
            Assert.AreEqual(OfficialCheckpointStatus.ActionRejected, r.TryConfirmReward(0), "같은 보상 재확정 없음");
            AssertRecaptureEqualsFile(dir);
        }

        [Test]
        public void TEST06_EliteRelicRewardConfirmSaveFailure_GrantsTheRelicOnceAfterRetry()
        {
            var (s, fs, dir) = Faulty(47002L, "RUN-049B-T06E");
            PlayUntil(s, x => KindOf(x) == NodeKind.Elite);
            Ok(s.TryEnterBattle(out var battle), s, "elite");
            KillAll(battle, "T06E");
            Ok(s.TryFinishBattle(battle, out var offer), s, "finish elite");
            Assert.IsFalse(string.IsNullOrEmpty(offer.RelicOfferId), "정예 보상 유물 후보");
            byte[] pending = File.ReadAllBytes(RunPath(dir));
            int relics = s.Run.OwnedRelicRecords.Count;

            fs.Fail("Replace");
            AssertFailedAndProtected(s.TryConfirmReward(offer.CanSkipCard ? (int?)null : 0), s, dir, pending, "SAVE_WRITE_FAILED", "ReplaceFile");
            Assert.AreEqual(relics + 1, s.Run.OwnedRelicRecords.Count);
            fs.Clear();
            Ok(s.RetrySave(), s, "retry");
            var r = Reopen(dir);
            Assert.AreEqual(relics + 1, r.Run.OwnedRelicRecords.Count, "유물 1회");
            Assert.AreEqual(offer.RelicOfferId, r.Run.OwnedRelicRecords.Last().RelicId);
            AssertRecaptureEqualsFile(dir);
        }

        /// <summary>F1-N3 휴식 → F1-N4 영혼 감옥 선택 1(특수 전투) 대기 체크포인트 (IMP-049A H02와 같은 시드·자연 추첨).</summary>
        private string SoulPrisonPending()
        {
            string dir = NewDir();
            var s = Start(new OfficialRunCheckpointStore(dir), 49079L, "RUN-049B-SP");
            PlayUntil(s, x => KindOf(x) == NodeKind.Event, restBuffFirst: true);
            Ok(s.TryEnterEvent(out var ev), s, "enter event");
            Assert.AreEqual(SpecialEventBattle.SoulPrisonEventId, ev.EventId);
            Ok(s.TrySelectEvent(new OfficialEventRequest { RunId = s.Run.RunId, NodeId = s.Run.CurrentNodeId, Option = 1 }, out var chosen), s, "option 1");
            Assert.IsTrue(chosen.NeedsSpecialBattle);
            return dir;
        }

        [Test]
        public void TEST06_SpecialEventBattleRewardSaveFailure_UsesTheEventPathOnly_AndPaysOnceAfterRetry()
        {
            string src = SoulPrisonPending();
            string dir = CopyOf(FileOf(src));
            var fs = new FaultFs();
            Assert.AreEqual(OfficialCheckpointStatus.Ok, OfficialRunCheckpointSession.TryResume(new OfficialRunCheckpointStore(dir, fs), _official, out var s, out _, out _));
            Ok(s.TryEnterSpecialEventBattle(out var start), s, "enter special");
            KillAll(start.Battle, "T06S");
            byte[] entry = File.ReadAllBytes(RunPath(dir));
            (int gold, int deck, int relics) before = (s.Run.Gold, s.Run.Deck.Count, s.Run.OwnedRelicRecords.Count);
            string node = s.Run.CurrentNodeId;

            fs.Fail("Replace");
            AssertFailedAndProtected(s.TryFinishSpecialEventBattle(start.Battle, 0, false, out var hidden), s, dir, entry, "SAVE_WRITE_FAILED", "ReplaceFile");
            Assert.IsNull(hidden, "저장 전 결과 비공개");
            int gold = BattleRewardEconomy.GoldFor(BattleRewardKind.SpecialEventBattle, 1);
            Assert.AreEqual((before.gold + gold, before.deck + 1, before.relics), (s.Run.Gold, s.Run.Deck.Count, s.Run.OwnedRelicRecords.Count));
            Assert.IsNull(s.ActiveBattle);

            fs.Clear();
            Ok(s.RetrySave(), s, "retry");
            var r = Reopen(dir);
            Assert.AreEqual((before.gold + gold, before.deck + 1, before.relics), (r.Run.Gold, r.Run.Deck.Count, r.Run.OwnedRelicRecords.Count), "이벤트 골드·카드 1회, 일반 보상·유물 없음");
            Assert.AreEqual(start.Checkpoint.VictoryCards[0], r.Run.Deck.Last().CardId);
            Assert.IsTrue(r.Run.TryGetFixedBattleReward(node, out var reward) && reward.IsSpecialEventReward && reward.Confirmed);
            Assert.AreEqual(OfficialCheckpointStatus.ActionRejected, r.TryEnterSpecialEventBattle(out _), "재진입 없음");
            AssertRecaptureEqualsFile(dir);
        }

        // ===== TEST-07 상점 새로고침·제거 저장 실패 (구매는 IMP-047 D02) =====

        [Test]
        public void TEST07_ShopRefreshAndRemovalSaveFailures_DoNotRepeatTheTransaction()
        {
            var (s, fs, dir) = Faulty(47002L, "RUN-049B-T07");
            PlayUntil(s, x => KindOf(x) == NodeKind.Shop);
            string node = s.Run.CurrentNodeId;
            // 상점 인장(무료 새로고침) 보유 상태 준비: IMP-047 D01과 같은 공식 유물 획득 경로
            Assert.IsTrue(s.Run.TryAcquireRelic(RelicIds.NormalShopSeal, RelicAcquireChannel.EliteReward, out _, out _, grantKey: s.Run.RunId + ":TEST:SEAL", catalog: _official.Relics));
            Ok(s.TryEnterShop(out var visit), s, "enter shop");
            int generation = visit.Generation;

            // 새로고침 저장 실패
            byte[] open = File.ReadAllBytes(RunPath(dir));
            string rngBefore = Rng(s.Run);
            fs.Fail("Replace");
            AssertFailedAndProtected(s.TryRefreshShop(out var hiddenRefresh), s, dir, open, "SAVE_WRITE_FAILED", "ReplaceFile");
            Assert.IsNull(hiddenRefresh);
            Assert.IsTrue(s.Run.TryGetOfficialShopVisit(node, out var live));
            string[] refreshed = live.Offers.Select(o => o.OfferId + ":" + o.DefinitionId).ToArray();
            string rngAfter = Rng(s.Run);
            Assert.AreNotEqual(rngBefore, rngAfter, "새로고침은 확정 때 한 번 난수를 쓴다");
            fs.Clear();
            Ok(s.RetrySave(), s, "retry refresh");
            Assert.AreEqual(rngAfter, Rng(s.Run), "재시도는 다시 뽑지 않는다");
            var r1 = Reopen(dir);
            Assert.IsTrue(r1.Run.TryGetOfficialShopVisit(node, out var v1));
            Assert.AreEqual((generation + 1, 1, node), (v1.Generation, v1.RefreshCount, r1.Run.ShopSealUsedNodeId), "새로고침 1회·무료 사용 표식");
            CollectionAssert.AreEqual(refreshed, v1.Offers.Select(o => o.OfferId + ":" + o.DefinitionId).ToArray(), "같은 새 후보");

            // 카드 제거 저장 실패
            int target = s.Run.Deck.Last().InstanceId;
            (int gold, int deck) before = (s.Run.Gold, s.Run.Deck.Count);
            Assert.GreaterOrEqual(before.gold, OfficialShopPrices.CardRemoval);
            byte[] afterRefresh = File.ReadAllBytes(RunPath(dir));
            fs.Fail("Replace");
            AssertFailedAndProtected(s.TryRemoveShopCard(target, out _), s, dir, afterRefresh, "SAVE_WRITE_FAILED", "ReplaceFile");
            Assert.AreEqual((before.gold - OfficialShopPrices.CardRemoval, before.deck - 1), (s.Run.Gold, s.Run.Deck.Count));
            Assert.AreEqual(OfficialCheckpointStatus.SaveBlocked, s.TryRemoveShopCard(s.Run.Deck.First().InstanceId, out _));
            fs.Clear();
            Ok(s.RetrySave(), s, "retry removal");
            var r2 = Reopen(dir);
            Assert.AreEqual((before.gold - OfficialShopPrices.CardRemoval, before.deck - 1), (r2.Run.Gold, r2.Run.Deck.Count), "제거·비용 1회");
            Assert.IsFalse(r2.Run.Deck.Any(c => c.InstanceId == target));
            Assert.IsTrue(r2.Run.TryGetOfficialShopVisit(node, out var v2));
            Assert.AreEqual(1, v2.RemovalCount, "재시도 후 제거 횟수 1/2 보존");
            if (r2.Run.Gold < OfficialShopPrices.CardRemoval) r2.Run.Gold = OfficialShopPrices.CardRemoval;
            Ok(r2.TryRemoveShopCard(r2.Run.Deck.First().InstanceId, out _), r2, "remove 2nd");
            if (r2.Run.Gold < OfficialShopPrices.CardRemoval) r2.Run.Gold = OfficialShopPrices.CardRemoval;
            Assert.AreEqual(OfficialCheckpointStatus.ActionRejected, r2.TryRemoveShopCard(r2.Run.Deck.First().InstanceId, out _), "방문당 제거 2회 한도 초과 거부");
            AssertRecaptureEqualsFile(dir);
        }

        // ===== TEST-08 휴식 효과 저장 실패 =====

        [Test]
        public void TEST08_RestHealBuffAndPurifySaveFailures_ApplyEachEffectOnceAfterRetry()
        {
            string src = NewDir();
            var s0 = Start(new OfficialRunCheckpointStore(src), 47004L, "RUN-049B-T08");
            PlayUntil(s0, x => KindOf(x) == NodeKind.Rest, hit: 9);
            Assert.Less(s0.Run.CurrentHp, s0.Run.MaxHp, "실제 전투 피해로 회복 가능 상태");
            // 정화 대상: 이 층의 성전 압박 (IMP-047 G02와 같은 원인 ID·표식 준비)
            var run0 = s0.Run;
            run0.FloorDebuffs.Add(new RunFloorDebuff(run0.NextFloorDebuffSequence++, run0.RunId, "FD.CRUSADE_PRESSURE", run0.Floor,
                FloorDebuffSourceKind.EliteBattle, run0.RunId + ":T08:ELITE:CRUSADE", true, FloorDebuffEffectKind.BattleStartPlayerVulnerable, 1));
            Ok(s0.TryEnterRest(out var rest0), s0, "enter rest");
            string restOpen = FileOf(src);
            string node = s0.Run.CurrentNodeId;

            // 회복
            {
                string dir = CopyOf(restOpen);
                var fs = new FaultFs();
                Assert.AreEqual(OfficialCheckpointStatus.Ok, OfficialRunCheckpointSession.TryResume(new OfficialRunCheckpointStore(dir, fs), _official, out var s, out _, out _));
                int hp = s.Run.CurrentHp;
                byte[] open = File.ReadAllBytes(RunPath(dir));
                fs.Fail("Replace");
                AssertFailedAndProtected(s.TryRestHeal(out var hidden), s, dir, open, "SAVE_WRITE_FAILED", "ReplaceFile");
                Assert.IsNull(hidden);
                int healed = s.Run.CurrentHp;
                Assert.Greater(healed, hp);
                Assert.AreEqual(OfficialCheckpointStatus.SaveBlocked, s.TryRestHeal(out _));
                fs.Clear();
                Ok(s.RetrySave(), s, "retry heal");
                var r = Reopen(dir);
                Assert.AreEqual(healed, r.Run.CurrentHp, "회복 1회");
                Assert.AreNotEqual(OfficialCheckpointStatus.Ok, r.TryRestHeal(out _), "휴식 재사용 없음");
                Assert.AreEqual(healed, r.Run.CurrentHp);
            }
            // 버프 획득
            {
                string dir = CopyOf(restOpen);
                var fs = new FaultFs();
                Assert.AreEqual(OfficialCheckpointStatus.Ok, OfficialRunCheckpointSession.TryResume(new OfficialRunCheckpointStore(dir, fs), _official, out var s, out _, out _));
                byte[] open = File.ReadAllBytes(RunPath(dir));
                string rng = Rng(s.Run);
                fs.Fail("Replace");
                AssertFailedAndProtected(s.TryRestAcquireBuff(rest0.BuffCandidates[0].Id, out _), s, dir, open, "SAVE_WRITE_FAILED", "ReplaceFile");
                var buff = s.Run.NodeBuffs.Single(b => b.AcquiredNodeId == node);
                string rngAfter = Rng(s.Run);
                fs.Clear();
                Ok(s.RetrySave(), s, "retry buff");
                Assert.AreEqual(rngAfter, Rng(s.Run), "기간 재추첨 없음");
                var r = Reopen(dir);
                var restored = r.Run.NodeBuffs.Single(b => b.AcquiredNodeId == node);
                Assert.AreEqual((buff.InstanceId.ToString(), buff.DefinitionId, buff.RemainingNodes), (restored.InstanceId.ToString(), restored.DefinitionId, restored.RemainingNodes), "인스턴스·확정 기간 1회");
                Assert.AreNotEqual(OfficialCheckpointStatus.Ok, r.TryRestAcquireBuff(rest0.BuffCandidates[0].Id, out _), "버프 재지급 없음");
                Assert.AreEqual(1, r.Run.NodeBuffs.Count(b => b.AcquiredNodeId == node));
                Assert.AreNotEqual(rng, rngAfter, "확정 시 한 번 소비했다");
            }
            // 층 디버프 정화
            {
                string dir = CopyOf(restOpen);
                var fs = new FaultFs();
                Assert.AreEqual(OfficialCheckpointStatus.Ok, OfficialRunCheckpointSession.TryResume(new OfficialRunCheckpointStore(dir, fs), _official, out var s, out _, out _));
                int seq = s.Run.FloorDebuffs.Single().InstanceSequence;
                byte[] open = File.ReadAllBytes(RunPath(dir));
                fs.Fail("Replace");
                AssertFailedAndProtected(s.TryRestPurifyFloorDebuff(seq, out _), s, dir, open, "SAVE_WRITE_FAILED", "ReplaceFile");
                Assert.IsEmpty(s.Run.FloorDebuffs);
                fs.Clear();
                Ok(s.RetrySave(), s, "retry purify");
                var r = Reopen(dir);
                Assert.IsEmpty(r.Run.FloorDebuffs, "정화 1회");
                Assert.AreNotEqual(OfficialCheckpointStatus.Ok, r.TryRestPurifyFloorDebuff(seq, out _));
                AssertRecaptureEqualsFile(dir);
            }
        }

        // ===== TEST-09 피의 제단 저장 실패 (`RD-19` §8) =====

        private (OfficialRunCheckpointSession s, FaultFs fs, string dir, string node) BloodAltarOpen(int? hp = null)
        {
            var (s, fs, dir) = Faulty(47003L, "RUN-049B-T09");
            PlayUntil(s, x => KindOf(x) == NodeKind.Event);
            string node = s.Run.CurrentNodeId;
            // 이 칸의 이벤트 추첨 결과를 피의 제단으로 고정 (IMP-047 E01과 같은 공개 전 준비)
            s.Run.NodeEventIds[node] = "EVT_BLOOD_ALTAR";
            if (hp.HasValue) s.Run.CurrentHp = hp.Value;
            Ok(s.TryEnterEvent(out var entered), s, "enter altar");
            Assert.AreEqual("EVT_BLOOD_ALTAR", entered.EventId);
            return (s, fs, dir, node);
        }

        [Test]
        public void TEST09_BloodAltarCostSaveFailure_DoesNotChargeTwiceOrRedrawTheDuration()
        {
            var (s, fs, dir, node) = BloodAltarOpen();
            int hp = s.Run.CurrentHp;
            Assert.GreaterOrEqual(hp, 9, "생존 비용 조건");
            byte[] open = File.ReadAllBytes(RunPath(dir));
            var request = new OfficialEventRequest { RunId = s.Run.RunId, NodeId = node, Option = 1 };

            fs.Fail("Replace");
            AssertFailedAndProtected(s.TrySelectEvent(request, out var hidden), s, dir, open, "SAVE_WRITE_FAILED", "ReplaceFile");
            Assert.IsNull(hidden);
            Assert.AreEqual(hp - 8, s.Run.CurrentHp, "HP 8 직접 차감 1회 (메모리 확정)");
            var buff = s.Run.NodeBuffs.Single(b => b.AcquiredNodeId == node);
            string rng = Rng(s.Run);
            Assert.AreEqual(OfficialCheckpointStatus.SaveBlocked, s.TrySelectEvent(request, out _));

            // 재시도 전 종료: 공개 후 비용 확정 전 → 같은 후보, HP 그대로. 같은 선택은 같은 버프·같은 기간
            var crashed = Reopen(CopyOf(FileOf(dir)));
            Assert.AreEqual(hp, crashed.Run.CurrentHp);
            Assert.IsFalse(crashed.Run.NodeBuffs.Any(b => b.AcquiredNodeId == node));
            Ok(crashed.TrySelectEvent(new OfficialEventRequest { RunId = crashed.Run.RunId, NodeId = node, Option = 1 }, out _), crashed, "same choice after crash");
            var replay = crashed.Run.NodeBuffs.Single(b => b.AcquiredNodeId == node);
            Assert.AreEqual((buff.DefinitionId, buff.RemainingNodes, buff.InstanceId.ToString()), (replay.DefinitionId, replay.RemainingNodes, replay.InstanceId.ToString()), "같은 체크포인트·같은 입력 = 같은 결과");

            fs.Clear();
            Ok(s.RetrySave(), s, "retry");
            Assert.AreEqual(rng, Rng(s.Run), "기간 재추첨 없음");
            var r = Reopen(dir);
            Assert.AreEqual(hp - 8, r.Run.CurrentHp, "HP 재차감 없음");
            var restored = r.Run.NodeBuffs.Single(b => b.AcquiredNodeId == node);
            Assert.AreEqual((buff.InstanceId.ToString(), buff.RemainingNodes), (restored.InstanceId.ToString(), restored.RemainingNodes), "버프 인스턴스·확정 기간 보존");
            Assert.IsTrue(r.Run.HasConfirmedNodeEffect(node), "완료 키(효과 ①)");
            Assert.AreEqual(OfficialCheckpointStatus.ActionRejected, r.TrySelectEvent(new OfficialEventRequest { RunId = r.Run.RunId, NodeId = node, Option = 1 }, out _));
            Assert.AreEqual(hp - 8, r.Run.CurrentHp);
            AssertRecaptureEqualsFile(dir);
        }

        [Test]
        public void TEST09_BloodAltarLethalCostAtHp8_SaveFailure_ThenRetrySavesOnlyTheDefeatTarget()
        {
            var (s, fs, dir, node) = BloodAltarOpen(hp: 8);
            Ok(s.TrySelectEvent(new OfficialEventRequest { RunId = s.Run.RunId, NodeId = node, Option = 1 }, out var ask), s, "altar option 1 at HP 8");
            Assert.IsTrue(ask.NeedsLethalConfirm, "HP 8은 치명 확인");
            // 확인 대기는 비용 확정 전 정착 상태로 저장된다: HP·버프 그대로
            Assert.AreEqual((8, RunOutcome.InProgress), (s.Run.CurrentHp, s.Run.Outcome));
            Assert.IsFalse(s.Run.NodeBuffs.Any(b => b.AcquiredNodeId == node));
            byte[] open = File.ReadAllBytes(RunPath(dir));

            fs.Fail("Replace");
            AssertFailedAndProtected(s.TryConfirmEventLethal(ask.Generation, out _), s, dir, open, "SAVE_WRITE_FAILED", "ReplaceFile");
            Assert.AreEqual((RunOutcome.Defeat, 0), (s.Run.Outcome, s.Run.CurrentHp));
            Assert.IsFalse(s.Run.NodeBuffs.Any(b => b.AcquiredNodeId == node), "치명 비용 뒤 버프·기간 추첨 없음");

            fs.Clear();
            Ok(s.RetrySave(), s, "retry");
            Assert.AreEqual(OfficialRunSavePhase.SettlementPending, s.Phase);
            Assert.AreEqual(OfficialCheckpointStatus.SettlementPending, OfficialRunCheckpointSession.TryResume(new OfficialRunCheckpointStore(dir), _official, out var none, out var pending, out _));
            Assert.IsNull(none, "정산 대기 런은 플레이 불가");
            Assert.AreEqual((RunOutcome.Defeat, node), (pending.Settlement.Outcome, pending.Settlement.EndNodeId));
            Assert.IsEmpty(pending.NodeBuffs.Where(b => b.AcquiredNodeId == node));
        }

        // ===== TEST-10 이벤트 중간 선택 저장 실패 (EVT_DARK_WAGER) =====

        /// <summary>
        /// 어둠의 내기(2·3·5층 이벤트) 선택 1이 성공 분기(중간 선택 대기)가 되는 공식 시드를 찾는다. 분기는 런 이벤트 난수가 정하므로 시드를 순서대로 결정적으로 시도한다.
        /// </summary>
        private (string dir, string node) DarkWagerOpen()
        {
            for (long seed = 47003L; seed < 47033L; seed++)
            {
                string dir = NewDir();
                var s = Start(new OfficialRunCheckpointStore(dir), seed, "RUN-049B-T10");
                PlayUntil(s, x => x.Run.Floor == 2 && KindOf(x) == NodeKind.Event);
                string node = s.Run.CurrentNodeId;
                s.Run.NodeEventIds[node] = "EVT_DARK_WAGER";
                Ok(s.TryEnterEvent(out _), s, "enter wager");
                string open = FileOf(dir);
                var probe = Reopen(CopyOf(open));
                if (probe.TrySelectEvent(new OfficialEventRequest { RunId = probe.Run.RunId, NodeId = node, Option = 1 }, out var r) == OfficialCheckpointStatus.Ok
                    && r.NeedsIntermediateChoice)
                    return (CopyOf(open), node);
            }
            Assert.Fail("성공 분기 시드 없음");
            return (null, null);
        }

        [Test]
        public void TEST10_DarkWagerIntermediateChoice_SaveFailures_KeepTheRolledBranch_AndApplyTheFinalChoiceOnce()
        {
            var (dir, node) = DarkWagerOpen();
            var fs = new FaultFs();
            Assert.AreEqual(OfficialCheckpointStatus.Ok, OfficialRunCheckpointSession.TryResume(new OfficialRunCheckpointStore(dir, fs), _official, out var s, out _, out _));
            byte[] open = File.ReadAllBytes(RunPath(dir));
            (int hp, int gold) before = (s.Run.CurrentHp, s.Run.Gold);

            // ① 분기 굴림 저장 실패: 굴린 결과는 메모리에만, 파일은 공개 상태
            fs.Fail("Replace");
            AssertFailedAndProtected(s.TrySelectEvent(new OfficialEventRequest { RunId = s.Run.RunId, NodeId = node, Option = 1 }, out _), s, dir, open, "SAVE_WRITE_FAILED", "ReplaceFile");
            var live = OfficialEventFlow.FindSession(s.Run, node);
            Assert.IsTrue(live.BranchRolled && live.BranchSuccess && live.AwaitingIntermediate);
            string rng = Rng(s.Run);
            fs.Clear();
            Ok(s.RetrySave(), s, "retry branch");
            Assert.AreEqual(rng, Rng(s.Run), "분기 재굴림 없음");
            var r1 = Reopen(dir);
            var restored = OfficialEventFlow.FindSession(r1.Run, node);
            Assert.IsTrue(restored.BranchRolled && restored.BranchSuccess && restored.AwaitingIntermediate, "중간 선택 단계 보존");
            Assert.AreEqual(rng, Rng(r1.Run));
            Assert.AreEqual(before, (r1.Run.CurrentHp, r1.Run.Gold), "중간 단계에는 비용·보상 없음");

            // ② 중간 선택(골드 20) 저장 실패
            byte[] waiting = File.ReadAllBytes(RunPath(dir));
            var pick = new OfficialEventRequest { RunId = s.Run.RunId, NodeId = node, Option = 1, IntermediateChoice = 1 };
            fs.Fail("Replace");
            AssertFailedAndProtected(s.TrySelectEvent(pick, out _), s, dir, waiting, "SAVE_WRITE_FAILED", "ReplaceFile");
            Assert.AreEqual(before.gold + 20, s.Run.Gold);
            Assert.AreEqual(OfficialCheckpointStatus.SaveBlocked, s.TrySelectEvent(pick, out _));
            fs.Clear();
            Ok(s.RetrySave(), s, "retry pick");
            var r2 = Reopen(dir);
            Assert.AreEqual((before.hp, before.gold + 20), (r2.Run.CurrentHp, r2.Run.Gold), "선택 보상 1회");
            Assert.IsTrue(r2.Run.HasConfirmedNodeEffect(node));
            Assert.AreEqual(OfficialCheckpointStatus.ActionRejected, r2.TrySelectEvent(new OfficialEventRequest { RunId = r2.Run.RunId, NodeId = node, Option = 1, IntermediateChoice = 1 }, out _));
            Assert.AreEqual(before.gold + 20, r2.Run.Gold);
            AssertRecaptureEqualsFile(dir);
        }

        // ===== TEST-11 효과 ① 이후 노드 완료 ② 저장 실패 =====

        [Test]
        public void TEST11_NodeCompletionSaveFailure_AfterConfirmedEffect_DecrementsTheBuffOnce_AndNeverRepeatsEffectOne()
        {
            var (s, fs, dir) = Faulty(47002L, "RUN-049B-T11");
            PlayUntil(s, x => KindOf(x) == NodeKind.Elite, restBuffFirst: true);
            var buff = s.Run.NodeBuffs.Single();
            int remaining = buff.RemainingNodes;
            string node = s.Run.CurrentNodeId;
            Ok(s.TryEnterBattle(out var battle), s, "elite");
            KillAll(battle, "T11");
            Ok(s.TryFinishBattle(battle, out var offer), s, "finish");
            Ok(s.TryConfirmReward(offer.CanSkipCard ? (int?)null : 0), s, "①");
            byte[] afterOne = File.ReadAllBytes(RunPath(dir));
            (int gold, int deck, int relics) one = (s.Run.Gold, s.Run.Deck.Count, s.Run.OwnedRelicRecords.Count);

            fs.Fail("Replace");
            AssertFailedAndProtected(s.TryCompleteNode(out var hidden), s, dir, afterOne, "SAVE_WRITE_FAILED", "ReplaceFile");
            Assert.IsNull(hidden);
            Assert.AreEqual(remaining - 1, s.Run.NodeBuffs.Sum(b => b.RemainingNodes), "메모리 확정 ② 1회");
            Assert.AreEqual(OfficialCheckpointStatus.SaveBlocked, s.TryCompleteNode(out _));

            // 재시도 전 종료: ① 이후 → ②만 재개
            var crashed = Reopen(CopyOf(FileOf(dir)));
            Assert.AreEqual(node, crashed.Run.CurrentNodeId);
            Assert.AreEqual(one, (crashed.Run.Gold, crashed.Run.Deck.Count, crashed.Run.OwnedRelicRecords.Count), "① 재실행 없음");
            Assert.AreEqual(OfficialCheckpointStatus.ActionRejected, crashed.TryConfirmReward(null));
            Ok(crashed.TryCompleteNode(out _), crashed, "② only");
            Assert.AreEqual(remaining - 1, crashed.Run.NodeBuffs.Sum(b => b.RemainingNodes));

            fs.Clear();
            Ok(s.RetrySave(), s, "retry ②");
            var r = Reopen(dir);
            Assert.IsTrue(r.Run.IsNodeCompleted(node));
            Assert.AreEqual(remaining - 1, r.Run.NodeBuffs.Sum(b => b.RemainingNodes), "차감 1회");
            Assert.AreEqual(one, (r.Run.Gold, r.Run.Deck.Count, r.Run.OwnedRelicRecords.Count));
            Assert.AreEqual(OfficialCheckpointStatus.ActionRejected, r.TryCompleteNode(out _), "중복 완료 없음");
            Assert.AreEqual(remaining - 1, r.Run.NodeBuffs.Sum(b => b.RemainingNodes));
            AssertRecaptureEqualsFile(dir);
        }

        // ===== TEST-12 층 이동 저장 실패 =====

        [Test]
        public void TEST12_FloorTransitionSaveFailure_HealsAndCleansOnce_AndKeepsOneTransitionKey()
        {
            var (s, fs, dir) = Faulty(47005L, "RUN-049B-T12");
            PlayUntil(s, x => x.Run.Floor == 1 && KindOf(x) == NodeKind.Boss, hit: 6, restBuffFirst: true);
            Ok(s.TryEnterBattle(out var boss), s, "boss");
            HitPlayer(boss, 6);
            KillAll(boss, "T12");
            Ok(s.TryFinishBattle(boss, out var offer), s, "finish boss");
            Ok(s.TryConfirmReward(offer.CanSkipCard ? (int?)null : 0), s, "boss reward");
            Assert.Less(s.Run.CurrentHp, s.Run.MaxHp, "층 회복이 관찰 가능한 상태");
            byte[] before = File.ReadAllBytes(RunPath(dir));
            string key = s.Run.RunId + ":FloorTransition:1->2";

            fs.Fail("Replace");
            AssertFailedAndProtected(s.TryCompleteNode(out _), s, dir, before, "SAVE_WRITE_FAILED", "ReplaceFile");
            Assert.AreEqual((2, s.Run.MaxHp), (s.Run.Floor, s.Run.CurrentHp), "메모리 확정: 층 이동·회복");
            Assert.IsFalse(s.Run.NodeBuffs.Any(b => b.AcquiredFloor == 1), "1층 버프 제거");
            fs.Clear();
            Ok(s.RetrySave(), s, "retry transition");

            var r = Reopen(dir);
            Assert.AreEqual(("F2-N1", r.Run.MaxHp), (r.Run.CurrentNodeId, r.Run.CurrentHp));
            Assert.AreEqual(1, r.Run.CompletedFloorTransitionKeys.Count(k => k == key), "전이 키 1개");
            Assert.IsFalse(r.Run.NodeBuffs.Any(b => b.AcquiredFloor == 1));
            Assert.IsEmpty(r.Run.FloorDebuffs.Where(d => d.Floor == 1));
            Assert.AreEqual(OfficialCheckpointStatus.ActionRejected, r.TryCompleteNode(out _), "층 이동 재실행 없음");
            AssertRecaptureEqualsFile(dir);
        }

        // ===== TEST-13 진행 입력 잠금 =====

        [Test]
        public void TEST13_EveryProgressInputIsRejectedWhileSaveIsBlocked_AndChangesNeitherStateNorFile()
        {
            var (s, fs, dir) = Faulty(47002L, "RUN-049B-T13");
            PlayUntil(s, x => KindOf(x) == NodeKind.Shop);
            Ok(s.TryEnterShop(out var visit), s, "enter shop");
            var buy = visit.Offers.Where(o => !o.Sold && o.Price <= s.Run.Gold).OrderBy(o => o.Price).First();
            byte[] open = File.ReadAllBytes(RunPath(dir));
            fs.Fail("Replace");
            AssertFailedAndProtected(s.TryBuyShopOffer(buy.OfferId, out _), s, dir, open, "SAVE_WRITE_FAILED", "ReplaceFile");
            string confirmed = Captured(s);
            string node = s.Run.CurrentNodeId;
            int deck = s.Run.Deck.First().InstanceId;

            var inputs = new (string name, Func<OfficialCheckpointStatus> call)[]
            {
                ("TryEnterBattle", () => s.TryEnterBattle(out _)),
                ("TryFinishBattle", () => s.TryFinishBattle(null, out _)),
                ("TryEnterSpecialEventBattle", () => s.TryEnterSpecialEventBattle(out _)),
                ("TryEnterSpecialEventBattle(request)", () => s.TryEnterSpecialEventBattle(new SpecialEventBattleRequest { RunId = s.Run.RunId, NodeId = node }, out _)),
                ("TryFinishSpecialEventBattle", () => s.TryFinishSpecialEventBattle(null, 0, false, out _)),
                ("TryConfirmReward", () => s.TryConfirmReward(0)),
                ("TryCompleteNode", () => s.TryCompleteNode(out _)),
                ("TryEnterShop", () => s.TryEnterShop(out _)),
                ("TryBuyShopOffer", () => s.TryBuyShopOffer(buy.OfferId, out _)),
                ("TryRefreshShop", () => s.TryRefreshShop(out _)),
                ("TryRemoveShopCard", () => s.TryRemoveShopCard(deck, out _)),
                ("TryLeaveShop", () => s.TryLeaveShop()),
                ("TryEnterRest", () => s.TryEnterRest(out _)),
                ("TryRestHeal", () => s.TryRestHeal(out _)),
                ("TryRestAcquireBuff", () => s.TryRestAcquireBuff("NB.ALLY_ATK", out _)),
                ("TryRestPurifyFloorDebuff", () => s.TryRestPurifyFloorDebuff(1, out _)),
                ("TryEnterEvent", () => s.TryEnterEvent(out _)),
                ("TrySelectEvent", () => s.TrySelectEvent(new OfficialEventRequest { RunId = s.Run.RunId, NodeId = node, Option = 1 }, out _)),
                ("TryConfirmEventLethal", () => s.TryConfirmEventLethal(1, out _)),
                ("TryCancelEvent", () => s.TryCancelEvent(out _)),
                ("TryForfeit", () => s.TryForfeit()),
                ("TryReturnToCheckpoint", () => s.TryReturnToCheckpoint())
            };
            foreach (var (name, call) in inputs)
            {
                Assert.AreEqual(OfficialCheckpointStatus.SaveBlocked, call(), name + " 잠금");
                Assert.AreEqual(confirmed, Captured(s), name + " 상태 불변");
                CollectionAssert.AreEqual(open, File.ReadAllBytes(RunPath(dir)), name + " 파일 불변");
            }
            Assert.AreEqual(OfficialSettlementRecoveryStatus.RunCheckpointInvalid,
                OfficialSettlementRecovery.TrySettleSession(s, new OfficialRunCheckpointStore(dir), new OfficialProfileFileStore(dir), _official, out _), "저장 실패 중 정산 없음");
            Assert.AreEqual(OfficialCheckpointStatus.ActiveRunExists,
                OfficialRunCheckpointSession.TryStartNew(new OfficialRunCheckpointStore(dir), _official, "RUN-049B-T13N", 3L, "NEC", Profile(), out _), "새 런으로 우회하지 않는다");
            Assert.AreEqual(1, fs.Injected, "주입 실패는 처음 구매 1회뿐이다: 이후 쓰기가 있었다면 위 파일 불변 단언이 깨진다");

            fs.Clear();
            Ok(s.RetrySave(), s, "retry");
            Assert.AreEqual(confirmed, FileOf(dir), "재시도는 같은 확정 상태를 쓴다");
            Assert.AreEqual(OfficialCheckpointStatus.NothingToRetry, s.RetrySave());
        }

        // ===== TEST-14 반복 실패 후 재시도 =====

        [Test]
        public void TEST14_RepeatedFailuresAtDifferentStages_KeepTheSameConfirmedStateAndLock_UntilOneRetrySucceeds()
        {
            var (s, fs, dir) = Faulty(47001L, "RUN-049B-T14");
            Ok(s.TryEnterBattle(out var battle), s, "enter");
            KillAll(battle, "T14");
            byte[] entry = File.ReadAllBytes(RunPath(dir));
            fs.Fail("Replace");
            AssertFailedAndProtected(s.TryFinishBattle(battle, out _), s, dir, entry, "SAVE_WRITE_FAILED", "ReplaceFile");
            Assert.AreEqual(OfficialRunSavePhase.BattleEntry, s.Phase, "마지막 저장 성공 단계는 그대로");
            string confirmed = CapturedAs(s, OfficialRunSavePhase.RewardPending);
            string rng = Rng(s.Run);

            var stages = new[]
            {
                ("Write", "SAVE_WRITE_FAILED", "WriteTemporary"),
                ("PartialWrite", "SAVE_WRITE_FAILED", "WriteTemporary"),
                ("Read", "SAVE_READ_FAILED", "CompareCheckpoint"),
                ("CreateDirectory", "SAVE_WRITE_FAILED", "CreateDirectory"),
                ("Replace", "SAVE_WRITE_FAILED", "ReplaceFile")
            };
            foreach (var (op, code, stage) in stages)
            {
                fs.Fail(op, 1, p => op != "Read" || p.EndsWith(OfficialRunCheckpointStore.FileName));
                AssertFailedAndProtected(s.RetrySave(), s, dir, entry, code, stage);
                Assert.AreEqual(confirmed, CapturedAs(s, OfficialRunSavePhase.RewardPending), op + " 뒤 같은 확정 상태 (후보·비용 재생성 없음)");
                Assert.AreEqual(rng, Rng(s.Run), op + " 뒤 난수 불변");
                Assert.IsFalse(s.TryGetRevealedReward(out _), "성공 전 후보 비공개");
                Assert.AreEqual(OfficialCheckpointStatus.SaveBlocked, s.TryConfirmReward(null));
            }
            fs.Clear();
            Ok(s.RetrySave(), s, "final retry");
            Assert.AreEqual(confirmed, FileOf(dir));
            Assert.IsTrue(s.TryGetRevealedReward(out _));
            AssertRecaptureEqualsFile(dir);
        }

        // ===== TEST-15 허용된 종료·복귀 경계 =====

        [Test]
        public void TEST15_ProcessExitWhileBlocked_RestoresTheLastGoodCheckpoint_IsNotADefeat_AndTheSameInputGivesTheSameResult()
        {
            var (s, fs, dir) = Faulty(47002L, "RUN-049B-T15");
            CreateProfile(dir);
            string profile = Profile(dir);
            PlayUntil(s, x => KindOf(x) == NodeKind.Shop);
            Ok(s.TryEnterShop(out var visit), s, "enter shop");
            var buy = visit.Offers.Where(o => !o.Sold && o.Price <= s.Run.Gold).OrderBy(o => o.Price).First();
            int gold = s.Run.Gold;
            byte[] open = File.ReadAllBytes(RunPath(dir));
            fs.Fail("Replace", int.MaxValue);
            AssertFailedAndProtected(s.TryBuyShopOffer(buy.OfferId, out _), s, dir, open, "SAVE_WRITE_FAILED", "ReplaceFile");
            Assert.AreEqual(OfficialCheckpointStatus.SaveBlocked, s.TryReturnToCheckpoint(), "실패 중 체크포인트 복귀는 같은 상태 재시도만");
            Assert.AreEqual(OfficialCheckpointStatus.SaveFailed, s.RetrySave(), "계속 실패");
            string pendingState = Captured(s);

            // 프로세스 종료 → 새 Store: 마지막 정상본에서 플레이 가능, 패배·정산 아님, 프로필 불변
            var r = Reopen(dir);
            Assert.IsTrue(r.IsPlayable);
            Assert.AreEqual((OfficialRunSavePhase.ShopOpen, RunOutcome.InProgress, gold), (r.Phase, r.Run.Outcome, r.Run.Gold), "미확정 구매는 지급·차감되지 않았다");
            Assert.AreEqual(profile, Profile(dir), "저장 실패는 패배가 아니다");
            Assert.AreEqual(OfficialSettlementRecoveryStatus.RunNotEnded,
                OfficialSettlementRecovery.TrySettlePendingFromFiles(new OfficialRunCheckpointStore(dir), new OfficialProfileFileStore(dir), _official, out _));
            Ok(r.TryBuyShopOffer(buy.OfferId, out _), r, "same purchase");
            Assert.AreEqual(pendingState, Captured(r), "같은 체크포인트·같은 입력 = 같은 확정 상태");

            // 이전 프로세스 세션은 이제 오래된 체크포인트라 덮지 못한다
            fs.Clear();
            Assert.AreEqual(OfficialCheckpointStatus.SaveFailed, s.RetrySave());
            Assert.AreEqual("CHECKPOINT_MISMATCH", s.LastSaveFailure.Code);
            Assert.AreEqual(pendingState, FileOf(dir));
        }

        // ===== TEST-16 정산 대상 저장 실패 (049B-ALT-03) =====

        [Test]
        public void TEST16_SettlementTargetSaveFailure_GrantsNothing_AndRetrySavesTheSameTargetBeforeOneSettlement()
        {
            var (s, fs, dir) = Faulty(47001L, "RUN-049B-T16");
            CreateProfile(dir);
            string profile = Profile(dir);
            Ok(s.TryEnterBattle(out var battle), s, "enter");
            Lethal(battle);
            byte[] entry = File.ReadAllBytes(RunPath(dir));

            fs.Fail("Replace");
            AssertFailedAndProtected(s.TryFinishBattle(battle, out _), s, dir, entry, "SAVE_WRITE_FAILED", "ReplaceFile");
            var end = s.Run.EndConfirmation;
            Assert.IsNotNull(end, "종료 결과는 메모리에서 확정");
            Assert.AreEqual(RunOutcome.Defeat, end.SettlementKey.Outcome);

            var runs = new OfficialRunCheckpointStore(dir);
            var profiles = new OfficialProfileFileStore(dir);
            Assert.AreEqual(OfficialSettlementRecoveryStatus.RunCheckpointInvalid, OfficialSettlementRecovery.TrySettleSession(s, runs, profiles, _official, out _), "대상 저장 전 지급 없음");
            Assert.AreEqual(OfficialSettlementRecoveryStatus.RunNotEnded, OfficialSettlementRecovery.TrySettlePendingFromFiles(runs, profiles, _official, out _));
            Assert.AreEqual(profile, Profile(dir), "프로필 먼저 지급하지 않음");

            fs.Clear();
            Ok(s.RetrySave(), s, "retry target");
            Assert.AreEqual(OfficialRunSavePhase.SettlementPending, s.Phase);
            Assert.AreEqual(OfficialCheckpointStatus.SettlementPending, OfficialRunCheckpointSession.TryResume(runs, _official, out _, out var pending, out _));
            Assert.AreEqual((end.SettlementKey.RunId, end.SettlementKey.Outcome, end.SettlementKey.EndNodeId),
                (pending.Settlement.RunId, pending.Settlement.Outcome, pending.Settlement.EndNodeId), "같은 종료 결과·정산 키");
            Assert.AreEqual(RunSettlementPerformance.FromSnapshot(end.Snapshot),
                new RunSettlementPerformance(pending.Settlement.CompletedNodeIds.Count, pending.Settlement.ActivePlayMilliseconds, pending.Settlement.EnemyKillCount, pending.Settlement.BossKills.Count), "같은 성과");

            Assert.AreEqual(OfficialSettlementRecoveryStatus.Settled, OfficialSettlementRecovery.TrySettleSession(s, runs, profiles, _official, out var settled));
            Assert.AreEqual(1, settled.ProfileState.DefeatCount, "정산 1회");
            Assert.IsFalse(runs.HasCheckpoint, "런 종료 확정");
            Assert.AreEqual(OfficialSettlementRecoveryStatus.NoPendingSettlement, OfficialSettlementRecovery.TrySettlePendingFromFiles(runs, profiles, _official, out _));
        }

        // ===== TEST-19 정산 불일치·외부 변경 혼입 (H03, 049B-ALT-03) =====

        private string PendingJsonOf(string runId, long seed)
        {
            string other = NewDir();
            var b = Start(new OfficialRunCheckpointStore(other), seed, runId);
            Ok(b.TryForfeit(), b, "other forfeit");
            return FileOf(other);
        }

        [Test]
        public void TEST19_SessionSettlement_RejectsATargetThatChangedOnDiskAfterTheSessionCheck_WithoutGranting()
        {
            string dir = NewDir();
            CreateProfile(dir);
            var a = Start(new OfficialRunCheckpointStore(dir), 47001L, "RUN-049B-T19A");
            Ok(a.TryForfeit(), a, "A forfeit");
            string other = PendingJsonOf("RUN-049B-T19B", 47011L);
            string profile = Profile(dir);

            // 세션 검증(디스크 1회차 읽기) 직후 외부에서 다른 런의 정산 대상으로 파일이 바뀐다
            var fs = new FaultFs();
            bool swapped = false;
            fs.AfterRead = p =>
            {
                if (swapped || !p.EndsWith(OfficialRunCheckpointStore.FileName)) return;
                swapped = true;
                File.WriteAllText(p, other);
            };
            var status = OfficialSettlementRecovery.TrySettleSession(a, new OfficialRunCheckpointStore(dir, fs), new OfficialProfileFileStore(dir), _official, out var result);
            Assert.IsTrue(swapped, "외부 변경 주입");
            Assert.AreEqual(OfficialSettlementRecoveryStatus.SettlementConflict, status, "세션이 검증하지 않은 대상을 처리하지 않는다: " + result.Receipt?.Key.RunId);
            Assert.AreEqual(profile, Profile(dir), "임의 지급 없음");
            Assert.AreEqual(other, FileOf(dir), "바뀐 파일도 지우거나 고치지 않는다");
            Assert.AreEqual(OfficialCheckpointStatus.NothingToRetry, a.RetrySave(), "세션을 정산 완료로 표시하지 않는다");
        }

        [Test]
        public void TEST19_SameKeyAndPerformanceWithInconsistentPersistedTotals_IsAnErrorWithoutGrantOrRunFinalize()
        {
            string dir = NewDir();
            CreateProfile(dir);
            var a = Start(new OfficialRunCheckpointStore(dir), 47001L, "RUN-049B-T19C");
            Ok(a.TryForfeit(), a, "forfeit");
            string pending = FileOf(dir);

            // 프로필 반영 뒤 런 종료(삭제) 실패: 영수증은 있고 정산 대상 파일이 남는다 (IMP-048 TEST-12와 같은 경계)
            var fs = new FaultFs();
            fs.Fail("Delete", 1, p => p.EndsWith(OfficialRunCheckpointStore.FileName));
            Assert.AreEqual(OfficialSettlementRecoveryStatus.RunFinalizeFailed,
                OfficialSettlementRecovery.TrySettlePendingFromFiles(new OfficialRunCheckpointStore(dir, fs), new OfficialProfileFileStore(dir), _official, out _));
            Assert.AreEqual(pending, FileOf(dir));

            // 같은 키·같은 성과의 영수증이지만 저장된 지급 누계가 영수증과 맞지 않는다
            string applied = Profile(dir);
            StringAssert.Contains("\"ForfeitCount\":1", applied);
            string tampered = applied.Replace("\"ForfeitCount\":1", "\"ForfeitCount\":2");
            File.WriteAllText(new OfficialProfileFileStore(dir).FilePath, tampered);

            Assert.AreEqual(OfficialSettlementRecoveryStatus.ProfileUnavailable,
                OfficialSettlementRecovery.TrySettlePendingFromFiles(new OfficialRunCheckpointStore(dir), new OfficialProfileFileStore(dir), _official, out _), "보정·재지급 없이 오류");
            Assert.AreEqual(tampered, Profile(dir), "프로필 원문 보존");
            Assert.AreEqual(pending, FileOf(dir), "런 종료 확정 없음");
            Assert.AreEqual(OfficialCheckpointStatus.SettlementPending,
                OfficialRunCheckpointSession.TryStartNew(new OfficialRunCheckpointStore(dir), _official, "RUN-049B-T19N", 4L, "NEC", Profile(), out _), "새 런 없음");
        }
    }
}
