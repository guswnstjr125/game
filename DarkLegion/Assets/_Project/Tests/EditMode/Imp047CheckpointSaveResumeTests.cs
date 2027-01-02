using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-047 (#210) 공식 체크포인트 저장·이어하기. 실제 공식 런 진행 경로(전투·보상·상점·이벤트·휴식·노드 완료·층 이동·종료)를
    /// <see cref="OfficialRunCheckpointSession"/>으로 실행하고, 파일에서 이어해 같은 상태·같은 후보·효과 재실행 없음을 확인한다
    /// (`RD-19` §3·§5·§7·§8·§9·§10·§11, `RD-11`, `RD-12`, `RD-13`, `RD-02`).
    /// </summary>
    [Category("IMP_047")]
    public sealed class Imp047CheckpointSaveResumeTests
    {
        private static OfficialProductCatalog _official;
        private readonly List<string> _dirs = new List<string>();

        private sealed class FaultFiles : ISaveFileSystem
        {
            private readonly PhysicalSaveFileSystem _physical = new PhysicalSaveFileSystem();
            public bool FailReplace, FailMove;
            public int Writes;

            public void CreateDirectory(string path) => _physical.CreateDirectory(path);
            public bool Exists(string path) => _physical.Exists(path);
            public string ReadAllText(string path) => _physical.ReadAllText(path);
            public string[] GetFiles(string path, string pattern) => _physical.GetFiles(path, pattern);
            public void Delete(string path) => _physical.Delete(path);

            public void WriteAllText(string path, string contents)
            {
                Writes++;
                _physical.WriteAllText(path, contents);
            }

            public void Move(string source, string destination)
            {
                if (FailMove) throw new IOException("injected move failure");
                _physical.Move(source, destination);
            }

            public int ReplaceCalls;
            public int FailReplaceAtCall = -1;

            public void Replace(string source, string destination)
            {
                ReplaceCalls++;
                if (FailReplace || ReplaceCalls == FailReplaceAtCall) throw new IOException("injected replace failure");
                _physical.Replace(source, destination);
            }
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
            string d = Path.Combine(Path.GetTempPath(), "dl-imp047-" + Guid.NewGuid().ToString("N"));
            _dirs.Add(d);
            return d;
        }

        private static RunStartProfile Profile()
        {
            var meta = new MetaSaveDTO();
            foreach (var cls in new[] { "NEC", "ELE", "BEA", "HOL" }) meta.UnlockedClasses.Add(cls);
            return RunStartProfile.FromMeta(meta);
        }

        private OfficialRunCheckpointSession Start(OfficialRunCheckpointStore store, string runId = "RUN-047-A", long seed = 47001L, string cls = "NEC")
        {
            Assert.AreEqual(OfficialCheckpointStatus.Ok, OfficialRunCheckpointSession.TryStartNew(store, _official, runId, seed, cls, Profile(), out var s));
            return s;
        }

        private static OfficialRunCheckpointSession Resume(OfficialRunCheckpointStore store)
        {
            var status = OfficialRunCheckpointSession.TryResume(store, _official, out var s, out _, out string error);
            Assert.AreEqual(OfficialCheckpointStatus.Ok, status, error);
            return s;
        }

        private static string FileText(OfficialRunCheckpointStore store) => File.ReadAllText(store.FilePath);

        /// <summary>파일에서 복원한 런을 다시 캡처하면 파일과 같다: ID·발급 카운터·은퇴 기록·CID1·통계·RNG가 그대로다 (FIX-09).</summary>
        private static void AssertResumeIdentity(OfficialRunCheckpointStore store)
        {
            string json = FileText(store);
            var resumed = Resume(store);
            Assert.AreEqual(json, OfficialRunSave.ToJson(Phased(OfficialRunSave.Capture(resumed.Run), resumed.Phase)), "복원 → 재캡처 = 파일");
        }

        private static OfficialRunSaveDTO Phased(OfficialRunSaveDTO dto, OfficialRunSavePhase phase)
        {
            dto.Phase = phase;
            return dto;
        }

        private static string RngJson(RunState run) => run.CaptureRngState().ToJson();

        private static NodeKind KindOf(OfficialRunCheckpointSession s) => s.Run.Map.KindAt(s.Run.Floor, s.Run.Node);

        private static bool IsCombat(NodeKind k) => k == NodeKind.Battle || k == NodeKind.Elite || k == NodeKind.Boss;

        private static void KillAll(BattleContext ctx, string tag)
        {
            for (int wave = 0; wave < 6 && ctx.Outcome == BattleOutcome.None; wave++)
            {
                ctx.ExecuteJudgment(new JudgmentInputRecord(tag + ":" + wave, ctx.Player.EntityId),
                    c => { foreach (var e in c.Enemies.Where(x => !x.IsDead).ToList()) c.Queue.EnqueueMain(new DamageAction { Source = c.Player, Target = e, BaseDamage = 9999, IgnoreShield = true, IgnoreDefense = true }); },
                    JudgmentInputKind.System);
                if (ctx.Outcome == BattleOutcome.None) { ctx.StartPlayerTurn(); ctx.EndPlayerTurn(); }
            }
            Assert.AreEqual(BattleOutcome.Victory, ctx.Outcome, tag);
        }

        private static void Lethal(BattleContext ctx) =>
            ctx.ExecuteJudgment(new JudgmentInputRecord("Imp047Lethal", ctx.Player.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction { Source = c.Enemies.First(), Target = c.Player, BaseDamage = 9999, IgnoreShield = true, IgnoreDefense = true }),
                JudgmentInputKind.System);

        private static void Ok(OfficialCheckpointStatus status, OfficialRunCheckpointSession s, string what) =>
            Assert.AreEqual(OfficialCheckpointStatus.Ok, status, what + " " + s.LastActionStatus + " " + s.LastSaveFailure?.Code);

        /// <summary>현재 칸을 그 종류의 공식 흐름으로 처리(①)하고 완료(②)한다. 단계마다 체크포인트를 저장한다.</summary>
        private static void PlayNode(OfficialRunCheckpointSession s)
        {
            string node = s.Run.CurrentNodeId;
            var kind = KindOf(s);
            switch (kind)
            {
                case NodeKind.Battle:
                case NodeKind.Elite:
                case NodeKind.Boss:
                {
                    Ok(s.TryEnterBattle(out var battle), s, node + " battle");
                    KillAll(battle, "Imp047:" + node);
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
                    if (s.TryRestHeal(out _) != OfficialCheckpointStatus.Ok)
                        Ok(s.TryRestAcquireBuff(rest.BuffCandidates[0].Id, out _), s, node + " buff");
                    break;
                }
                case NodeKind.Event:
                {
                    Ok(s.TryEnterEvent(out _), s, node + " event");
                    bool done = false;
                    foreach (int option in new[] { 3, 2, 1 })
                    {
                        if (s.TrySelectEvent(new OfficialEventRequest { RunId = s.Run.RunId, NodeId = node, Option = option }, out _) == OfficialCheckpointStatus.Ok && s.Run.HasConfirmedNodeEffect(node))
                        {
                            done = true;
                            break;
                        }
                    }
                    Assert.IsTrue(done, node + " event unresolved " + s.LastActionStatus);
                    break;
                }
                default:
                    Assert.Fail("unexpected node kind " + kind + " at " + node);
                    break;
            }
            if (s.Run.Outcome == RunOutcome.InProgress)
            {
                Ok(s.TryCompleteNode(out _), s, node + " complete");
                var expected = s.Run.Outcome == RunOutcome.InProgress ? OfficialRunSavePhase.Map : OfficialRunSavePhase.SettlementPending;
                Assert.AreEqual(expected, s.Phase, node + " 노드 완료 뒤: 다음 칸은 Map(전투 진입 전), 최종 승리는 SettlementPending");
            }
        }

        private static void PlayUntil(OfficialRunCheckpointSession s, Func<OfficialRunCheckpointSession, bool> stop)
        {
            for (int guard = 0; guard < 50 && !stop(s); guard++) PlayNode(s);
            Assert.IsTrue(stop(s), "목표 칸에 도달하지 못함: " + s.Run.CurrentNodeId);
        }

        // ===== A. 런 시작 · 노드 진입 (TEST-01·02·03) =====

        [Test]
        public void A01_RunStart_SavesStartCheckpoint_AndResumesSameRunMapAndIds()
        {
            var store = new OfficialRunCheckpointStore(NewDir());
            var s = Start(store);
            Assert.IsTrue(store.HasCheckpoint);
            Assert.AreEqual(OfficialRunSavePhase.Map, s.Phase);
            Assert.AreEqual(s.SavedJson, FileText(store));
            Assert.IsFalse(File.Exists(Path.Combine(Path.GetDirectoryName(store.FilePath), LegacySaveFiles.RunFileName)), "레거시 슬롯을 만들지 않는다 (D-01)");

            var resumed = Resume(store);
            Assert.AreEqual(("RUN-047-A", "NEC", RunDifficulty.NormalId, "F1-N1"), (resumed.Run.RunId, resumed.Run.StartClass, resumed.Run.DifficultyId, resumed.Run.CurrentNodeId));
            for (int f = 1; f <= 5; f++)
                for (int n = 1; n <= RunMap.NodesPerFloor; n++)
                    Assert.AreEqual(s.Run.Map.KindAt(f, n), resumed.Run.Map.KindAt(f, n), $"F{f}-N{n} 맵 재추첨 없음");
            CollectionAssert.AreEqual(s.Run.Deck.Select(c => c.InstanceId + ":" + c.CardId).ToArray(), resumed.Run.Deck.Select(c => c.InstanceId + ":" + c.CardId).ToArray(), "시작 덱 인스턴스 ID");
            Assert.AreEqual(RngJson(s.Run), RngJson(resumed.Run), "시작 RNG 상태");
            AssertResumeIdentity(store);

            // 진행 중 런 위에 새 런을 덮지 않는다 (`RD-19` §3)
            Assert.AreEqual(OfficialCheckpointStatus.ActiveRunExists,
                OfficialRunCheckpointSession.TryStartNew(store, _official, "RUN-047-B", 1L, "ELE", Profile(), out var blocked));
            Assert.IsNull(blocked);
            Assert.AreEqual(s.SavedJson, FileText(store));
        }

        [Test]
        public void A02_NodeEntry_ProgressCheckpointsResumeAtTheSameNode()
        {
            var store = new OfficialRunCheckpointStore(NewDir());
            var s = Start(store);
            PlayNode(s); // F1-N1 처리·완료
            PlayNode(s); // F1-N2
            Assert.AreEqual("F1-N3", s.Run.CurrentNodeId);

            var resumed = Resume(store);
            Assert.AreEqual("F1-N3", resumed.Run.CurrentNodeId);
            Assert.IsTrue(resumed.Run.IsNodeCompleted("F1-N1") && resumed.Run.IsNodeCompleted("F1-N2"), "완료 키 보존");
            Assert.IsFalse(resumed.Run.IsNodeCompleted("F1-N3"));
            AssertResumeIdentity(store);
        }

        // ===== B. 전투 진입 · 재시작 (TEST-12·13·14·20) =====

        [Test]
        public void B01_BattleEntry_ResumeOpensNewSession_WithSameEntryRngAndNoMidBattleState()
        {
            var store = new OfficialRunCheckpointStore(NewDir());
            var s = Start(store);
            Assert.IsTrue(IsCombat(KindOf(s)), "F1-N1은 전투 칸");
            string rngBefore = RngJson(s.Run);

            Ok(s.TryEnterBattle(out var first), s, "enter");
            Assert.AreEqual(OfficialRunSavePhase.BattleEntry, s.Phase);
            string entry = FileText(store);
            string firstSession = first.SessionId.ToString();
            string[] firstEnemies = first.Enemies.Select(e => e.DataId + ":" + e.CurrentHP).ToArray();
            StringAssert.DoesNotContain(firstSession, entry, "전투 세션 ID는 저장하지 않는다");

            // 전투 중간: 첫 적 처치 판정 뒤 비상 중단 → 진입 체크포인트로 돌아간다. 패배가 아니다
            first.ExecuteJudgment(new JudgmentInputRecord("Imp047Mid", first.Player.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction { Source = c.Player, Target = c.Enemies.First(), BaseDamage = 9999, IgnoreShield = true, IgnoreDefense = true }),
                JudgmentInputKind.System);
            Assert.AreEqual(entry, FileText(store), "전투 중간 상태는 저장하지 않는다");
            Ok(s.TryReturnToCheckpoint(), s, "emergency return");
            Assert.AreEqual(RunOutcome.InProgress, s.Run.Outcome, "비상 중단은 패배가 아니다");
            Assert.IsTrue(first.IsSessionClosed, "이전 세션은 닫힌다");

            // 파일에서 이어하기: 같은 진입 RNG, 새 세션 ID, 같은 편성
            var resumed = Resume(store);
            Assert.AreEqual(OfficialRunSavePhase.BattleEntry, resumed.Phase);
            Assert.AreEqual(rngBefore, RngJson(resumed.Run), "전투 진입 RNG 상태 보존 (전투 시드는 노드 시드)");
            Ok(resumed.TryEnterBattle(out var again), resumed, "re-enter");
            Assert.AreNotEqual(firstSession, again.SessionId.ToString(), "이어하기는 새 전투 세션 ID");
            Assert.Greater(again.SessionId.SessionSequence, first.SessionId.SessionSequence);
            Assert.AreEqual(first.SessionId.RunId, again.SessionId.RunId, "런 인스턴스 ID 유지");
            CollectionAssert.AreEqual(firstEnemies, again.Enemies.Select(e => e.DataId + ":" + e.CurrentHP).ToArray(), "같은 진입 → 같은 편성");
        }

        [Test]
        public void B02_SameCheckpointSameInput_ReproducesTheSameOutcome()
        {
            var store = new OfficialRunCheckpointStore(NewDir());
            var s = Start(store);
            Ok(s.TryEnterBattle(out _), s, "enter");
            string entry = FileText(store);

            string Play(out string sessionId)
            {
                var dir = NewDir();
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, OfficialRunCheckpointStore.FileName), entry);
                var copy = new OfficialRunCheckpointStore(dir);
                var r = Resume(copy);
                Ok(r.TryEnterBattle(out var battle), r, "enter copy");
                sessionId = battle.SessionId.ToString();
                KillAll(battle, "Imp047Same");
                Ok(r.TryFinishBattle(battle, out var offer), r, "finish copy");
                Assert.IsNotNull(offer);
                return FileText(copy);
            }

            string a = Play(out string sessionA);
            string b = Play(out string sessionB);
            Assert.AreEqual(a, b, "같은 체크포인트·같은 입력 → 같은 RewardPending 체크포인트 (보상 후보·HP·RNG·통계)");
            Assert.AreEqual(sessionA, sessionB, "같은 체크포인트에서 발급되는 세션 번호도 같다");
            Assert.AreNotEqual(s.ActiveBattle.SessionId.ToString(), sessionA, "중단된 시도의 세션 ID는 재사용하지 않는다");
        }

        // ===== C. 후보 공개 · 효과 ① · 노드 ② (TEST-04·05·09·10·16·17) =====

        [Test]
        public void C01_RewardCandidates_AreRevealedOnlyAfterTheSaveSucceeds_AndRetryDoesNotRegenerate()
        {
            var files = new FaultFiles();
            var store = new OfficialRunCheckpointStore(NewDir(), files);
            var s = Start(store);
            Ok(s.TryEnterBattle(out var battle), s, "enter");
            string entry = FileText(store);
            KillAll(battle, "Imp047Reward");

            files.FailReplace = true;
            Assert.AreEqual(OfficialCheckpointStatus.SaveFailed, s.TryFinishBattle(battle, out var hidden));
            Assert.IsNull(hidden, "저장 성공 전에는 후보를 돌려주지 않는다");
            Assert.IsFalse(s.TryGetRevealedReward(out _));
            Assert.IsTrue(s.IsSaveBlocked);
            Assert.AreEqual("SAVE_WRITE_FAILED", s.LastSaveFailure.Code);
            Assert.AreEqual(entry, FileText(store), "직전 정상본 유지");
            Assert.IsEmpty(Directory.GetFiles(Path.GetDirectoryName(store.FilePath), "*.tmp"), "임시 파일 정리");
            string rngAfterGeneration = RngJson(s.Run);
            // 저장 실패 중에는 다음 진행·다른 거래를 받지 않는다
            Assert.AreEqual(OfficialCheckpointStatus.SaveBlocked, s.TryConfirmReward(null));
            Assert.AreEqual(OfficialCheckpointStatus.SaveBlocked, s.TryCompleteNode(out _));
            Assert.AreEqual(OfficialCheckpointStatus.SaveBlocked, s.TryReturnToCheckpoint());

            files.FailReplace = false;
            Ok(s.RetrySave(), s, "retry");
            Assert.AreEqual(OfficialRunSavePhase.RewardPending, s.Phase);
            Assert.AreEqual(rngAfterGeneration, RngJson(s.Run), "재시도는 후보를 다시 만들지 않는다 (난수 추가 소비 없음)");
            Assert.IsTrue(s.TryGetRevealedReward(out var offer));

            // 공개된 후보 복원: 같은 후보, 추가 난수 소비 없음
            var resumed = Resume(store);
            Assert.IsTrue(resumed.TryGetRevealedReward(out var restored));
            CollectionAssert.AreEqual(offer.CardChoices.ToArray(), restored.CardChoices.ToArray());
            Assert.AreEqual((offer.Gold, offer.RelicOfferId, offer.BattleExecutionId), (restored.Gold, restored.RelicOfferId, restored.BattleExecutionId));
            Assert.AreEqual(rngAfterGeneration, RngJson(resumed.Run));
            Assert.AreEqual(OfficialCheckpointStatus.ActionRejected, resumed.TryEnterBattle(out _), "보상 대기 칸에서 전투 재진입 없음");
            AssertResumeIdentity(store);
        }

        [Test]
        public void C02_EffectOneAndNodeTwo_AreNotRepeatedAfterResume()
        {
            var store = new OfficialRunCheckpointStore(NewDir());
            var s = Start(store);
            Ok(s.TryEnterBattle(out var battle), s, "enter");
            KillAll(battle, "Imp047Confirm");
            Ok(s.TryFinishBattle(battle, out var offer), s, "finish");
            Ok(s.TryConfirmReward(null), s, "confirm ①");
            Assert.AreEqual(OfficialRunSavePhase.Map, s.Phase);
            (int gold, int deck, int hp) afterOne = (s.Run.Gold, s.Run.Deck.Count, s.Run.CurrentHp);

            // ① 뒤 중단: 보상은 다시 확정되지 않고 ②만 남는다
            var r1 = Resume(store);
            Assert.AreEqual(afterOne, (r1.Run.Gold, r1.Run.Deck.Count, r1.Run.CurrentHp));
            Assert.IsTrue(r1.Run.HasConfirmedNodeEffect("F1-N1"));
            Assert.AreEqual(OfficialCheckpointStatus.ActionRejected, r1.TryConfirmReward(null));
            Assert.AreEqual(OfficialCheckpointStatus.ActionRejected, r1.TryEnterBattle(out _));
            Assert.AreEqual(afterOne, (r1.Run.Gold, r1.Run.Deck.Count, r1.Run.CurrentHp), "비용·보상 재실행 없음");
            Ok(r1.TryCompleteNode(out var done), r1, "complete ②");
            Assert.AreEqual("F1-N2", r1.Run.CurrentNodeId);

            // ② 뒤 중단: 완료 칸을 다시 완료하지 않는다
            var r2 = Resume(store);
            Assert.AreEqual("F1-N2", r2.Run.CurrentNodeId);
            Assert.IsTrue(r2.Run.IsNodeCompleted("F1-N1"));
            Assert.AreEqual(OfficialCheckpointStatus.ActionRejected, r2.TryCompleteNode(out _), "F1-N2는 효과 ① 없이 완료되지 않는다");
            Assert.AreEqual(afterOne, (r2.Run.Gold, r2.Run.Deck.Count, r2.Run.CurrentHp));
            AssertResumeIdentity(store);
        }

        // ===== D. 상점 (TEST-06, FIX-06) =====

        [Test]
        public void D01_OfficialShop_CandidatesPurchaseRefreshRemoval_PersistWithoutDuplicates()
        {
            var store = new OfficialRunCheckpointStore(NewDir());
            var s = Start(store, seed: 47002L);
            PlayUntil(s, x => KindOf(x) == NodeKind.Shop);
            string node = s.Run.CurrentNodeId;
            // 상점 인장(RD17-N08)을 보유한 런: 무료 새로고침 사용 상태까지 저장되는지 본다
            Assert.IsTrue(s.Run.TryAcquireRelic(RelicIds.NormalShopSeal, RelicAcquireChannel.EliteReward, out _, out _, grantKey: s.Run.RunId + ":TEST:SEAL", catalog: _official.Relics));
            Ok(s.TryEnterShop(out var visit), s, "enter shop");
            Assert.AreEqual(OfficialRunSavePhase.ShopOpen, s.Phase);
            string[] offers = visit.Offers.Select(o => o.OfferId + ":" + o.DefinitionId + ":" + o.Price).ToArray();

            var r1 = Resume(store);
            Assert.IsTrue(r1.Run.TryGetOfficialShopVisit(node, out var v1));
            CollectionAssert.AreEqual(offers, v1.Offers.Select(o => o.OfferId + ":" + o.DefinitionId + ":" + o.Price).ToArray(), "상점 진입 후보 고정");
            Ok(r1.TryEnterShop(out var again), r1, "re-enter shop");
            Assert.AreEqual(v1.Generation, again.Generation, "재진입은 새 후보를 만들지 않는다");

            var buy = v1.Offers.Where(o => !o.Sold && o.Price <= r1.Run.Gold).OrderBy(o => o.Price).First();
            int goldBefore = r1.Run.Gold;
            Ok(r1.TryBuyShopOffer(buy.OfferId, out _), r1, "buy");
            int goldAfterBuy = r1.Run.Gold;
            Assert.AreEqual(goldBefore - buy.Price, goldAfterBuy);

            var r2 = Resume(store);
            Assert.AreEqual(goldAfterBuy, r2.Run.Gold, "골드 차감 1회");
            Assert.IsTrue(r2.Run.TryGetOfficialShopVisit(node, out var v2));
            Assert.IsTrue(v2.Offers.Single(o => o.OfferId == buy.OfferId).Sold, "판매 완료 슬롯 유지");
            Assert.AreEqual(OfficialCheckpointStatus.ActionRejected, r2.TryBuyShopOffer(buy.OfferId, out _), "같은 상품 재구매 없음");
            Assert.AreEqual(goldAfterBuy, r2.Run.Gold);

            // 새로고침(상점 인장 무료): Generation·후보·무료 사용 상태 보존
            int generation = v2.Generation;
            Ok(r2.TryRefreshShop(out _), r2, "refresh");
            Assert.IsTrue(r2.Run.TryGetOfficialShopVisit(node, out v2));
            Assert.Greater(v2.Generation, generation);
            Assert.AreEqual(node, r2.Run.ShopSealUsedNodeId, "무료 새로고침 사용 표식");
            {
                var r3 = Resume(store);
                Assert.IsTrue(r3.Run.TryGetOfficialShopVisit(node, out var v3));
                Assert.AreEqual((r2.Run.Gold, v2.Generation, v2.RefreshCount, node), (r3.Run.Gold, v3.Generation, v3.RefreshCount, r3.Run.ShopSealUsedNodeId));
                Assert.AreEqual(OfficialCheckpointStatus.ActionRejected, r3.TryRefreshShop(out _), "무료 새로고침 재사용 없음");
                CollectionAssert.AreEqual(v2.Offers.Select(o => o.OfferId + ":" + o.Sold).ToArray(), v3.Offers.Select(o => o.OfferId + ":" + o.Sold).ToArray());
                r2 = r3;
            }

            // 공식 카드 제거 거래: 1/2회 복원 시 잔여 1회 보존, 2/2회 후 3회차 거부(Run v4 DTO 무변경, BAL-04)
            Assert.GreaterOrEqual(r2.Run.Gold, OfficialShopPrices.CardRemoval, "제거 비용 보유");
            {
                int deck = r2.Run.Deck.Count;
                int gold = r2.Run.Gold;
                int target = r2.Run.Deck.Last().InstanceId;
                Ok(r2.TryRemoveShopCard(target, out _), r2, "remove1");
                var r4 = Resume(store);
                Assert.AreEqual((deck - 1, r2.Run.Gold), (r4.Run.Deck.Count, r4.Run.Gold));
                Assert.Less(r4.Run.Gold, gold);
                Assert.IsFalse(r4.Run.Deck.Any(c => c.InstanceId == target));
                Assert.IsTrue(r4.Run.TryGetOfficialShopVisit(node, out var v4));
                Assert.AreEqual((1, 1, false), (v4.RemovalCount, v4.RemovalsRemaining, v4.RemovalUsed), "1/2회 제거 복원 시 잔여 1회 보존");
                if (r4.Run.Gold < OfficialShopPrices.CardRemoval) r4.Run.Gold = OfficialShopPrices.CardRemoval;
                int target2 = r4.Run.Deck.First().InstanceId;
                Ok(r4.TryRemoveShopCard(target2, out _), r4, "remove2");
                var r5 = Resume(store);
                Assert.IsTrue(r5.Run.TryGetOfficialShopVisit(node, out var v5));
                Assert.AreEqual((2, 0, true), (v5.RemovalCount, v5.RemovalsRemaining, v5.RemovalUsed), "2/2회 제거 복원 시 한도 소진 보존");
                if (r5.Run.Gold < OfficialShopPrices.CardRemoval) r5.Run.Gold = OfficialShopPrices.CardRemoval;
                Assert.AreEqual(OfficialCheckpointStatus.ActionRejected, r5.TryRemoveShopCard(r5.Run.Deck.First().InstanceId, out _), "방문당 제거 2회 한도 초과 거부");
                r2 = r5;
            }

            Ok(r2.TryLeaveShop(), r2, "leave");
            Ok(r2.TryCompleteNode(out _), r2, "complete");
            Assert.AreEqual(OfficialRunSavePhase.Map, r2.Phase);
            AssertResumeIdentity(store);
        }

        [Test]
        public void D02_ShopPurchaseSaveFailure_KeepsOriginal_BlocksNextTrade_AndRetryDoesNotChargeTwice()
        {
            var files = new FaultFiles();
            var store = new OfficialRunCheckpointStore(NewDir(), files);
            var s = Start(store, seed: 47002L);
            PlayUntil(s, x => KindOf(x) == NodeKind.Shop);
            Ok(s.TryEnterShop(out var visit), s, "enter shop");
            string open = FileText(store);
            var buy = visit.Offers.Where(o => !o.Sold && o.Price <= s.Run.Gold).OrderBy(o => o.Price).First();
            int gold = s.Run.Gold;

            files.FailReplace = true;
            Assert.AreEqual(OfficialCheckpointStatus.SaveFailed, s.TryBuyShopOffer(buy.OfferId, out var hidden));
            Assert.IsNull(hidden);
            Assert.AreEqual(open, FileText(store), "정상본 유지");
            Assert.AreEqual(gold - buy.Price, s.Run.Gold, "확정된 구매는 메모리에 한 번 반영된 상태");
            var other = visit.Offers.FirstOrDefault(o => !o.Sold && o.OfferId != buy.OfferId);
            if (other != null) Assert.AreEqual(OfficialCheckpointStatus.SaveBlocked, s.TryBuyShopOffer(other.OfferId, out _), "다음 거래 차단");
            Assert.AreEqual(OfficialCheckpointStatus.SaveBlocked, s.TryLeaveShop(), "노드 진행 차단");
            Assert.AreEqual(OfficialCheckpointStatus.SaveBlocked, s.TryRefreshShop(out _));

            files.FailReplace = false;
            Ok(s.RetrySave(), s, "retry");
            Ok(s.RetrySave() == OfficialCheckpointStatus.NothingToRetry ? OfficialCheckpointStatus.Ok : OfficialCheckpointStatus.InvalidRequest, s, "nothing more");
            var resumed = Resume(store);
            Assert.AreEqual(gold - buy.Price, resumed.Run.Gold, "재시도는 골드를 다시 빼지 않는다");
            Assert.IsTrue(resumed.Run.TryGetOfficialShopVisit(resumed.Run.CurrentNodeId, out var v));
            Assert.AreEqual(1, v.Offers.Count(o => o.Sold), "상품 지급 1회");
        }

        // ===== E. 이벤트 · 피의 제단 (TEST-07, RD-19 §8) =====

        [Test]
        public void E01_EventCandidatesAndBloodAltarCost_AreKeptAcrossResume_WithoutRepeatingTheCost()
        {
            var store = new OfficialRunCheckpointStore(NewDir());
            var s = Start(store, seed: 47003L);
            PlayUntil(s, x => KindOf(x) == NodeKind.Event);
            string node = s.Run.CurrentNodeId;
            // 이 칸의 이벤트 추첨 결과를 피의 제단으로 고정한다 (추첨 결과 저장 칸 `NodeEventIds`, 공개 전 상태)
            s.Run.NodeEventIds[node] = "EVT_BLOOD_ALTAR";
            Ok(s.TryEnterEvent(out var entered), s, "enter event");
            Assert.AreEqual(OfficialRunSavePhase.EventPending, s.Phase);
            Assert.AreEqual("EVT_BLOOD_ALTAR", entered.EventId);

            // 공개 후 비용 확정 전 종료: 같은 후보, HP·덱 그대로
            var r1 = Resume(store);
            Ok(r1.TryEnterEvent(out var view), r1, "re-enter event");
            Assert.AreEqual((entered.EventId, entered.Generation), (view.EventId, view.Generation), "같은 이벤트 세션");
            int hp = r1.Run.CurrentHp;
            Assume.That(hp >= 9, "피의 제단 생존 비용 조건");
            int buffs = r1.Run.NodeBuffs.Count;
            Ok(r1.TrySelectEvent(new OfficialEventRequest { RunId = r1.Run.RunId, NodeId = node, Option = 1 }, out var paid), r1, "altar option 1");
            Assert.AreEqual(hp - 8, r1.Run.CurrentHp, "HP 8 직접 차감");
            Assert.AreEqual(buffs + 1, r1.Run.NodeBuffs.Count, "공개된 버프 지급");
            var altarBuff = r1.Run.NodeBuffs.Single(b => b.AcquiredNodeId == node);
            Assert.Greater(altarBuff.RemainingNodes, 0, "확정된 잔여 기간");

            // 완료 뒤 이어하기: HP를 다시 빼지 않고 기간을 다시 뽑지 않는다
            var r2 = Resume(store);
            Assert.AreEqual((hp - 8, buffs + 1), (r2.Run.CurrentHp, r2.Run.NodeBuffs.Count));
            var restoredAltarBuff = r2.Run.NodeBuffs.Single(b => b.AcquiredNodeId == node);
            Assert.AreEqual((altarBuff.InstanceId.ToString(), altarBuff.DefinitionId, altarBuff.RemainingNodes),
                (restoredAltarBuff.InstanceId.ToString(), restoredAltarBuff.DefinitionId, restoredAltarBuff.RemainingNodes),
                "피의 제단 버프 인스턴스 ID·정의·확정 잔여 기간 복원 (IMP-049A FIX-01 F07, TEST-07)");
            string rng = RngJson(r2.Run);
            Assert.AreEqual(OfficialCheckpointStatus.ActionRejected, r2.TrySelectEvent(new OfficialEventRequest { RunId = r2.Run.RunId, NodeId = node, Option = 1 }, out _));
            Assert.AreEqual((hp - 8, buffs + 1, rng), (r2.Run.CurrentHp, r2.Run.NodeBuffs.Count, RngJson(r2.Run)));
            Ok(r2.TryCompleteNode(out _), r2, "complete");
            AssertResumeIdentity(store);
        }

        // ===== F. 휴식 (TEST-08) =====

        [Test]
        public void F01_RestCandidatesAndConsumption_PersistAndAreNotConsumedTwice()
        {
            var store = new OfficialRunCheckpointStore(NewDir());
            var s = Start(store, seed: 47004L);
            PlayUntil(s, x => KindOf(x) == NodeKind.Rest);
            string node = s.Run.CurrentNodeId;
            Ok(s.TryEnterRest(out var rest), s, "enter rest");
            Assert.AreEqual(OfficialRunSavePhase.RestPending, s.Phase);
            string[] candidates = rest.BuffCandidates.Select(b => b.Id).ToArray();

            var r1 = Resume(store);
            Assert.IsTrue(r1.Run.TryGetOfficialRestSession(node, out var restored));
            CollectionAssert.AreEqual(candidates, restored.BuffCandidates.Select(b => b.Id).ToArray(), "휴식 후보 고정");
            Assert.AreEqual(rest.SessionId, restored.SessionId);
            Ok(r1.TryRestAcquireBuff(candidates[0], out _), r1, "buff");
            int buffs = r1.Run.NodeBuffs.Count;

            var r2 = Resume(store);
            Assert.IsTrue(r2.Run.TryGetOfficialRestSession(node, out var consumed) && consumed.Consumed, "소비 상태 보존");
            Assert.AreEqual(buffs, r2.Run.NodeBuffs.Count);
            Assert.AreEqual(OfficialCheckpointStatus.ActionRejected, r2.TryRestHeal(out _), "휴식 중복 선택 없음");
            Assert.AreEqual(OfficialCheckpointStatus.ActionRejected, r2.TryRestAcquireBuff(candidates[0], out _));
            Assert.AreEqual(buffs, r2.Run.NodeBuffs.Count);
            Ok(r2.TryCompleteNode(out _), r2, "complete");
        }

        // ===== G. 층 이동 · 성전 압박 (TEST-11·19) =====

        [Test]
        public void G01_FloorTransition_HealAndBuffCleanup_AreNotRepeatedAfterResume()
        {
            var store = new OfficialRunCheckpointStore(NewDir());
            var s = Start(store, seed: 47005L);
            PlayUntil(s, x => x.Run.Floor == 1 && x.Run.Node == RunMap.NodesPerFloor);
            Assert.AreEqual(NodeKind.Boss, KindOf(s));
            Ok(s.TryEnterBattle(out var boss), s, "boss");
            KillAll(boss, "Imp047Boss1");
            Ok(s.TryFinishBattle(boss, out var offer), s, "finish boss");
            Ok(s.TryConfirmReward(offer.CanSkipCard ? (int?)null : 0), s, "boss reward");

            // ① 뒤 중단 → 이어해 ②: 층 이동은 이 시점에 한 번만
            var r1 = Resume(store);
            Assert.AreEqual(1, r1.Run.Floor);
            Ok(r1.TryCompleteNode(out var done), r1, "complete boss");
            Assert.IsTrue(done.FloorTransitioned && done.FullHealApplied, "층 이동·층 회복");
            Assert.AreEqual(("F2-N1", r1.Run.MaxHp), (r1.Run.CurrentNodeId, r1.Run.CurrentHp));
            int buffs = r1.Run.NodeBuffs.Count;

            var r2 = Resume(store);
            Assert.AreEqual(("F2-N1", r2.Run.MaxHp, buffs), (r2.Run.CurrentNodeId, r2.Run.CurrentHp, r2.Run.NodeBuffs.Count));
            Assert.IsTrue(r2.Run.CompletedFloorTransitionKeys.Contains(r2.Run.RunId + ":FloorTransition:1->2"), "층 이동 키 보존");
            Assert.AreEqual(OfficialCheckpointStatus.ActionRejected, r2.TryCompleteNode(out _), "층 이동 재실행 없음");
            Assert.AreEqual(2, r2.Run.Floor);
            AssertResumeIdentity(store);
        }

        [Test]
        public void G02_CrusadePressureCauseAndProcessedMarker_ArePreservedAcrossCheckpoints()
        {
            var store = new OfficialRunCheckpointStore(NewDir());
            var s = Start(store, seed: 47002L);
            PlayUntil(s, x => KindOf(x) == NodeKind.Shop);
            // 정예 전투 정산이 남기는 성전 압박(원인 ID)과 CID1 처리 표식 (`RD-10`). 원인 발생 경로 자체는 전투 특성 계약(IMP-044/049A)이다.
            var run = s.Run;
            run.FloorDebuffs.Add(new RunFloorDebuff(run.NextFloorDebuffSequence++, run.RunId, "FD.CRUSADE_PRESSURE", run.Floor,
                FloorDebuffSourceKind.EliteBattle, run.RunId + ":F1-N5:ELITE:CRUSADE", true, FloorDebuffEffectKind.BattleStartPlayerVulnerable, 1));
            run.AppliedFloorDebuffSettlementKeys.Add(run.RunId + ":F1:FD.CRUSADE_PRESSURE:CID1-CLEANSED");
            Ok(s.TryEnterShop(out _), s, "commit with pressure");

            var resumed = Resume(store);
            var pressure = resumed.Run.FloorDebuffs.Single();
            Assert.AreEqual(("FD.CRUSADE_PRESSURE", run.RunId + ":F1-N5:ELITE:CRUSADE"), (pressure.DefinitionId, pressure.CauseId), "원인 ID 보존");
            CollectionAssert.AreEqual(run.AppliedFloorDebuffSettlementKeys.ToArray(), resumed.Run.AppliedFloorDebuffSettlementKeys.ToArray(), "처리 표식 보존");
            AssertResumeIdentity(store);
        }

        // ===== H. 종료 · 정산 대기 (TEST-15, FIX-08) =====

        [Test]
        public void H01_BattleDefeat_SavesSettlementPending_AndIsNotResumedAsPlayable()
        {
            var store = new OfficialRunCheckpointStore(NewDir());
            var s = Start(store);
            Ok(s.TryEnterBattle(out var battle), s, "enter");
            Lethal(battle);
            Assert.AreEqual(BattleOutcome.Defeat, battle.Outcome);
            Ok(s.TryFinishBattle(battle, out var offer), s, "finish defeat");
            Assert.IsNull(offer);
            Assert.AreEqual(OfficialRunSavePhase.SettlementPending, s.Phase);
            Assert.IsFalse(s.IsPlayable);
            Assert.AreEqual(OfficialCheckpointStatus.NotPlayable, s.TryEnterBattle(out _));

            Assert.AreEqual(OfficialCheckpointStatus.SettlementPending, OfficialRunCheckpointSession.TryResume(store, _official, out var none, out var pending, out _));
            Assert.IsNull(none, "정산 대기 런은 플레이 가능한 런으로 복원하지 않는다");
            Assert.AreEqual((RunOutcome.Defeat, RunDefeatCause.PlayerHpZero, "F1-N1"), (pending.Settlement.Outcome, pending.Settlement.DefeatCause, pending.Settlement.EndNodeId));
            Assert.AreEqual(OfficialCheckpointStatus.SettlementPending,
                OfficialRunCheckpointSession.TryStartNew(store, _official, "RUN-047-NEXT", 2L, "NEC", Profile(), out _), "정산 전 새 런 없음 (IMP-048)");
        }

        [Test]
        public void H02_Forfeit_IsSavedAsSettlementPendingTarget_NotAsSaveError()
        {
            var store = new OfficialRunCheckpointStore(NewDir());
            var s = Start(store);
            PlayNode(s);
            Ok(s.TryForfeit(), s, "forfeit");
            Assert.AreEqual(OfficialCheckpointStatus.SettlementPending, OfficialRunCheckpointSession.TryResume(store, _official, out _, out var pending, out _));
            Assert.AreEqual((RunOutcome.Forfeit, "F1-N2"), (pending.Settlement.Outcome, pending.Settlement.EndNodeId));
            CollectionAssert.AreEqual(new[] { "F1-N1" }, pending.Settlement.CompletedNodeIds.ToArray());
            Assert.IsNull(s.LastSaveFailure);
        }

        // ===== I. 거부 · 원본 보호 (TEST-18, FIX-01·07) =====

        [Test]
        public void I01_LegacyCorruptUnsupportedAndContradictoryFiles_AreRejectedAndLeftUntouched()
        {
            var store = new OfficialRunCheckpointStore(NewDir());
            var s = Start(store);
            string good = FileText(store);
            Directory.CreateDirectory(Path.GetDirectoryName(store.FilePath));

            void Expect(string contents, OfficialCheckpointStatus expected)
            {
                File.WriteAllText(store.FilePath, contents);
                Assert.AreEqual(expected, OfficialRunCheckpointSession.TryResume(store, _official, out var session, out _, out string error), error);
                Assert.IsNull(session);
                Assert.AreEqual(contents, File.ReadAllText(store.FilePath), "파일을 지우거나 고치지 않는다");
                Assert.AreNotEqual(OfficialCheckpointStatus.Ok,
                    OfficialRunCheckpointSession.TryStartNew(store, _official, "RUN-047-NEW", 3L, "NEC", Profile(), out _), "새 런으로 대체하지 않는다");
                Assert.AreEqual(contents, File.ReadAllText(store.FilePath));
            }

            var legacyRun = RunFlow.NewRun("RUN-LEGACY", 1, "NEC", 80, new[] { "NEC_MON_001" }, new string[0], false);
            Expect(SaveJson.Write(RunSave.Capture(legacyRun, RunSavePhase.Map)), OfficialCheckpointStatus.LegacyFormat);
            Expect(good.Substring(0, good.Length / 2), OfficialCheckpointStatus.CheckpointUnreadable);
            Expect(good.Replace("\"SaveVersion\":4", "\"SaveVersion\":5"), OfficialCheckpointStatus.UnsupportedVersion);
            var dto = OfficialRunSave.FromJson(good);
            dto.Deck[1].InstanceId = dto.Deck[0].InstanceId;
            Expect(UnvalidatedJson(dto), OfficialCheckpointStatus.RestoreRejected);

            // 정상본으로 되돌리면 그대로 이어한다. 레거시 슬롯은 공식 경로와 무관하다
            File.WriteAllText(store.FilePath, good);
            Assert.AreEqual(s.Run.RunId, Resume(store).Run.RunId);
            Assert.IsFalse(File.Exists(Path.Combine(Path.GetDirectoryName(store.FilePath), LegacySaveFiles.RunFileName)), "공식 저장은 레거시 슬롯 파일을 만들지 않는다");
        }

        private static string UnvalidatedJson(OfficialRunSaveDTO dto) => OfficialRunSave.ToJson(dto); // ToJson은 형식만 쓴다 (검증은 복원 단계)

        [Test]
        public void I02_StaleCheckpointSession_CannotOverwriteANewerCheckpoint()
        {
            var store = new OfficialRunCheckpointStore(NewDir());
            Start(store);
            var a = Resume(store);
            var b = Resume(store);
            PlayNode(a);
            string newer = FileText(store);
            Assert.AreEqual(OfficialCheckpointStatus.SaveFailed, b.TryEnterBattle(out var stale));
            Assert.IsNull(stale);
            Assert.AreEqual("CHECKPOINT_MISMATCH", b.LastSaveFailure.Code, "오래된 체크포인트의 재확정 차단");
            Assert.AreEqual(newer, FileText(store));
        }

        [Test]
        public void I03_TemporaryFileCleanup_TouchesOnlyThisPathsTemporaries()
        {
            string dir = NewDir();
            var store = new OfficialRunCheckpointStore(dir);
            Start(store);
            string mine = Path.Combine(dir, OfficialRunCheckpointStore.FileName + "." + Guid.NewGuid().ToString("N") + ".tmp");
            string legacy = Path.Combine(dir, LegacySaveFiles.RunFileName + "." + Guid.NewGuid().ToString("N") + ".tmp");
            File.WriteAllText(mine, "x");
            File.WriteAllText(legacy, "y");
            store.CleanupTemporaryFiles();
            Assert.IsFalse(File.Exists(mine));
            Assert.IsTrue(File.Exists(legacy), "레거시 임시 파일은 레거시 정리 책임");
            Assert.IsTrue(store.HasCheckpoint);
        }

        // ===== J. 추가 경계 =====

        [Test]
        public void J01_StartSaveFailure_DoesNotExposeAPlayableRun_AndRetryWritesTheSameStart()
        {
            var files = new FaultFiles { FailMove = true };
            var store = new OfficialRunCheckpointStore(NewDir(), files);
            Assert.AreEqual(OfficialCheckpointStatus.SaveFailed,
                OfficialRunCheckpointSession.TryStartNew(store, _official, "RUN-047-J1", 47010L, "NEC", Profile(), out var s));
            Assert.IsTrue(s.IsSaveBlocked);
            Assert.IsFalse(s.IsPlayable);
            Assert.IsFalse(store.HasCheckpoint, "저장 전 시작 체크포인트 없음");
            Assert.AreEqual(OfficialCheckpointStatus.SaveBlocked, s.TryEnterBattle(out _), "저장 완료 전 진행 차단");
            string rng = RngJson(s.Run);
            files.FailMove = false;
            Ok(s.RetrySave(), s, "retry start");
            Assert.AreEqual(rng, RngJson(s.Run), "재시도는 맵·후보를 다시 뽑지 않는다");
            Assert.AreEqual(s.SavedJson, FileText(store));
            AssertResumeIdentity(store);
        }

        [Test]
        public void J02_LastCardRemoval_ConfirmedDefeat_IsSavedAsSettlementPending()
        {
            var store = new OfficialRunCheckpointStore(NewDir());
            var s = Start(store, seed: 47002L);
            PlayUntil(s, x => KindOf(x) == NodeKind.Shop);
            // 런 덱을 1장만 남긴 상태 (`RD-12` 상점 제거 경계). 제거한 카드 인스턴스는 은퇴로 기록해 ID를 재사용하지 않는다.
            var run = s.Run;
            foreach (var card in run.Deck.Skip(1).ToList())
            {
                run.Deck.Remove(card);
                run.IdRegistry.Retire(new RunInstanceId(run.IdRegistry.RunId, RunInstanceKind.Card, card.InstanceId));
            }
            Ok(s.TryEnterShop(out _), s, "enter shop");
            int last = run.Deck.Single().InstanceId;
            string beforeAsk = FileText(store);

            Assert.AreEqual(OfficialCheckpointStatus.ActionRejected, s.TryRemoveShopCard(last, out var ask));
            Assert.IsTrue(ask.NeedsLethalConfirmation, s.LastActionStatus);
            Assert.AreEqual(beforeAsk, FileText(store), "확인 요청은 비용 확정 전이라 저장하지 않는다");
            Ok(s.TryRemoveShopCard(last, out var removed, confirmLethalRemoval: true, confirmationGeneration: ask.ConfirmationGeneration), s, "confirm lethal removal");
            Assert.IsTrue(removed.DefeatedByEmptyDeck);
            Assert.AreEqual(OfficialRunSavePhase.SettlementPending, s.Phase);

            Assert.AreEqual(OfficialCheckpointStatus.SettlementPending, OfficialRunCheckpointSession.TryResume(store, _official, out _, out var pending, out _));
            Assert.AreEqual((RunOutcome.Defeat, RunDefeatCause.RunDeckEmpty), (pending.Settlement.Outcome, pending.Settlement.DefeatCause));
            Assert.AreEqual(removed.TransactionKey, pending.Settlement.DefeatCauseKey, "제거 거래 키가 패배 원인");
            Assert.IsEmpty(pending.Deck);
        }

        [Test]
        public void J03_EventIntermediateCardChoice_IsKeptAcrossResume()
        {
            var store = new OfficialRunCheckpointStore(NewDir());
            var s = Start(store, seed: 47003L);
            PlayUntil(s, x => KindOf(x) == NodeKind.Event);
            string node = s.Run.CurrentNodeId;
            s.Run.NodeEventIds[node] = "EVT_DEVIL_PACT";
            Ok(s.TryEnterEvent(out _), s, "enter");
            Ok(s.TrySelectEvent(new OfficialEventRequest { RunId = s.Run.RunId, NodeId = node, Option = 1 }, out var waiting), s, "option 1");
            Assert.IsTrue(waiting.NeedsCardChoice);
            Assert.AreEqual(OfficialRunSavePhase.EventPending, s.Phase);
            string[] choices = waiting.CardChoices.ToArray();
            int deck = s.Run.Deck.Count;

            var resumed = Resume(store);
            Ok(resumed.TryEnterEvent(out var view), resumed, "re-enter");
            var restored = OfficialEventFlow.FindSession(resumed.Run, node);
            Assert.AreEqual((true, 1), (restored.AwaitingCard, restored.AwaitOption), "중간 선택(카드 선택 대기) 상태 보존");
            CollectionAssert.AreEqual(choices, view.CardChoices.ToArray(), "같은 카드 후보");
            Ok(resumed.TrySelectEvent(new OfficialEventRequest { RunId = resumed.Run.RunId, NodeId = node, Option = 1, CardIndex = 0 }, out _), resumed, "pick card");
            Assert.IsTrue(resumed.Run.HasConfirmedNodeEffect(node));
            Assert.AreEqual(deck + 1, resumed.Run.Deck.Count);
            var after = Resume(store);
            Assert.AreEqual(deck + 1, after.Run.Deck.Count, "카드 지급 1회");
            Assert.AreEqual(OfficialCheckpointStatus.ActionRejected,
                after.TrySelectEvent(new OfficialEventRequest { RunId = after.Run.RunId, NodeId = node, Option = 1, CardIndex = 0 }, out _));
            Ok(after.TryCompleteNode(out _), after, "complete");
        }

        [Test]
        public void J04_ForcedEventBattlePending_IsABattleEntryCheckpoint_AndKeepsTheConfirmedChoice()
        {
            var store = new OfficialRunCheckpointStore(NewDir());
            var s = SoulPrisonBattlePending(store, out string node, out var chosen);
            Assert.AreEqual(OfficialRunSavePhase.BattleEntry, s.Phase, "강제 이벤트 전투 대기는 전투 진입 체크포인트");

            var resumed = Resume(store);
            Assert.AreEqual(OfficialRunSavePhase.BattleEntry, resumed.Phase);
            Assert.IsTrue(resumed.Run.HasPendingForcedBattle(node), "강제 전투 대기 보존");
            var restored = OfficialEventFlow.FindSession(resumed.Run, node);
            Assert.AreEqual((chosen.EncounterId, chosen.BattleExecutionId), (restored.EncounterId, restored.BattleExecutionId));
            CollectionAssert.AreEqual(OfficialEventFlow.FindSession(s.Run, node).VictoryCards, restored.VictoryCards, "확정 승리 후보 보존");
            Assert.AreEqual(OfficialCheckpointStatus.ActionRejected,
                resumed.TrySelectEvent(new OfficialEventRequest { RunId = resumed.Run.RunId, NodeId = node, Option = 1 }, out _), "확정한 선택을 다시 적용하지 않는다");
            Assert.AreEqual(OfficialCheckpointStatus.ActionRejected, resumed.TryCompleteNode(out _), "전투 전 노드 완료 없음");
            Assert.AreEqual(OfficialCheckpointStatus.ActionRejected, resumed.TryEnterBattle(out _), "이벤트 칸은 일반 전투 진입이 아니다");
            AssertResumeIdentity(store);
        }

        /// <summary>공식 카탈로그만으로 영혼 감옥 선택 1을 확정해 특수 전투 대기(BattleEntry)에 둔다 (F01).</summary>
        private OfficialRunCheckpointSession SoulPrisonBattlePending(OfficialRunCheckpointStore store, out string node, out OfficialEventResult chosen)
        {
            var s = Start(store, seed: 47003L);
            PlayUntil(s, x => KindOf(x) == NodeKind.Event);
            node = s.Run.CurrentNodeId;
            s.Run.NodeEventIds[node] = SpecialEventBattle.SoulPrisonEventId; // 이 칸의 이벤트 추첨 결과 고정 (공개 전)
            Ok(s.TryEnterEvent(out _), s, "enter soul prison");
            Ok(s.TrySelectEvent(new OfficialEventRequest { RunId = s.Run.RunId, NodeId = node, Option = 1 }, out chosen), s, "soul prison option 1 (공식 카탈로그만)");
            Assert.IsTrue(chosen.NeedsSpecialBattle, "이 시드의 분기는 특수 전투");
            Assert.AreEqual(SpecialEventBattle.EncounterIdFor(s.Run.Floor), chosen.EncounterId, "공식 편성 ID");
            return s;
        }

        private string[] EnemySignature(BattleContext b) =>
            b.Enemies.Select(e => e.DataId + ":" + e.CurrentHP + ":" + e.MaxHP).ToArray();

        [Test]
        public void K01_OfficialSoulPrisonBattle_StartsFromFile_AndRestartsWithANewSessionOnly()
        {
            var store = new OfficialRunCheckpointStore(NewDir());
            SoulPrisonBattlePending(store, out string node, out var chosen);
            var s = Resume(store);
            string rngBefore = RngJson(s.Run);

            Assert.AreEqual(OfficialCheckpointStatus.Ok, s.TryEnterSpecialEventBattle(out var first), s.LastActionStatus + " " + s.LastSaveFailure?.Code);
            Assert.IsNotNull(first?.Battle, "실제 특수 전투 초기화");
            Assert.AreSame(first.Battle, s.ActiveBattle);
            Assert.AreEqual(OfficialRunSavePhase.BattleEntry, s.Phase);
            Assert.AreEqual(chosen.BattleExecutionId, first.BattleExecutionId);
            // 공식 편성·공식 카드
            var encounter = _official.Combat.Encounters.Single(e => e.Id == SpecialEventBattle.EncounterIdFor(s.Run.Floor));
            CollectionAssert.IsSubsetOf(first.Battle.Enemies.Select(e => e.DataId).Distinct().ToArray(), encounter.EnemyIds.Concat(encounter.QueueEnemyIds).ToArray(), "공식 편성의 적");
            Assert.IsTrue(s.Run.Deck.All(c => _official.Cards.Get(c.CardId) != null), "공식 카드 정의");
            Assert.AreEqual(rngBefore, RngJson(s.Run), "진입은 런 난수를 쓰지 않는다 (시드는 노드 시드)");
            string firstSession = first.AttemptSessionId.ToString();
            string[] enemies = EnemySignature(first.Battle);
            string entry = FileText(store);
            StringAssert.DoesNotContain(firstSession, entry, "세션 ID 미저장");

            // 비상 중단 → 체크포인트 → 재진입: 새 세션, 같은 실행 ID·편성·후보
            KillAll(first.Battle, "Imp047K01:first"); // 이전 세션이 승리로 끝났어도 결과로 인정하지 않는다 (F08)
            Ok(s.TryReturnToCheckpoint(), s, "emergency return");
            Assert.AreEqual(OfficialCheckpointStatus.InvalidRequest, s.TryFinishSpecialEventBattle(first.Battle, 0, false, out _), "중단된 이전 세션 결과 거부");
            Assert.AreEqual(OfficialCheckpointStatus.InvalidRequest, s.TryFinishBattle(first.Battle, out _));

            var again = Resume(store);
            Ok(again.TryEnterSpecialEventBattle(out var second), again, "restart from file");
            Assert.AreNotEqual(firstSession, second.AttemptSessionId.ToString(), "새 전투 세션 ID");
            Assert.Greater(second.AttemptSessionId.SessionSequence, first.AttemptSessionId.SessionSequence);
            Assert.AreEqual(first.BattleExecutionId, second.BattleExecutionId, "같은 특수 전투 실행 ID");
            Assert.AreEqual(first.Checkpoint.BattleSeed, second.Checkpoint.BattleSeed, "같은 시드");
            CollectionAssert.AreEqual(first.Checkpoint.VictoryCards.ToArray(), second.Checkpoint.VictoryCards.ToArray(), "같은 확정 후보");
            CollectionAssert.AreEqual(enemies, EnemySignature(second.Battle), "같은 편성");
            Assert.AreEqual(rngBefore, RngJson(again.Run), "후보 재추첨·추가 난수 없음");
        }

        [Test]
        public void K02_OfficialSoulPrisonVictory_ConfirmsTheEventRewardOnce_ThenCompletesTheNode()
        {
            var store = new OfficialRunCheckpointStore(NewDir());
            SoulPrisonBattlePending(store, out string node, out _);
            var s = Resume(store);
            Ok(s.TryEnterSpecialEventBattle(out var start), s, "enter");
            KillAll(start.Battle, "Imp047K02");
            string entry = FileText(store);
            (int gold, int deck) before = (s.Run.Gold, s.Run.Deck.Count);

            Assert.AreEqual(OfficialCheckpointStatus.ActionRejected, s.TryFinishBattle(start.Battle, out _), "특수 전투에 일반 전투 보상 경로 없음");
            Assert.AreEqual("SpecialEventBattle", s.LastActionStatus);
            Assert.AreEqual(OfficialCheckpointStatus.ActionRejected, s.TryFinishSpecialEventBattle(start.Battle, null, false, out var waiting));
            Assert.IsTrue(waiting.NeedsCardChoice);
            CollectionAssert.AreEqual(start.Checkpoint.VictoryCards.ToArray(), waiting.CardChoices.ToArray(), "체크포인트 고정 후보");
            Assert.AreEqual(entry, FileText(store), "카드 선택 대기는 저장하지 않는다");
            Assert.AreEqual(before, (s.Run.Gold, s.Run.Deck.Count));

            Ok(s.TryFinishSpecialEventBattle(start.Battle, 0, false, out var applied), s, "victory reward");
            Assert.IsTrue(applied.Ok);
            int gold = BattleRewardEconomy.GoldFor(BattleRewardKind.SpecialEventBattle, s.Run.Floor);
            Assert.AreEqual((before.gold + gold, before.deck + 1), (s.Run.Gold, s.Run.Deck.Count), "특수 전투 보상 1회 (전용 경제)");
            Assert.AreEqual(start.Checkpoint.VictoryCards[0], s.Run.Deck.Last().CardId);
            Assert.IsTrue(s.Run.HasConfirmedNodeEffect(node), "효과 ①");
            Assert.IsFalse(s.Run.IsNodeCompleted(node), "② 분리");
            Assert.IsTrue(s.Run.TryGetFixedBattleReward(node, out var reward) && reward.IsSpecialEventReward && reward.Confirmed, "이벤트 보상 한 경로");
            Assert.IsTrue(s.Run.HasConfirmedBattleExecution(start.AttemptSessionId.ToString()), "전투 실행 완료 키");

            // 보상 확정 후 복원: 재지급·재진입 없음, ②만 남는다
            var r = Resume(store);
            Assert.AreEqual((before.gold + gold, before.deck + 1, s.Run.CurrentHp), (r.Run.Gold, r.Run.Deck.Count, r.Run.CurrentHp));
            Assert.IsTrue(r.Run.HasConfirmedBattleExecution(start.AttemptSessionId.ToString()));
            Assert.IsFalse(r.Run.HasPendingForcedBattle(node));
            Assert.AreEqual(OfficialCheckpointStatus.ActionRejected, r.TryEnterSpecialEventBattle(out _), "확정 뒤 재진입 없음");
            Assert.AreEqual(OfficialCheckpointStatus.ActionRejected,
                r.TrySelectEvent(new OfficialEventRequest { RunId = r.Run.RunId, NodeId = node, Option = 1 }, out _));
            Assert.AreEqual((before.gold + gold, before.deck + 1), (r.Run.Gold, r.Run.Deck.Count));
            Ok(r.TryCompleteNode(out _), r, "complete ②");
            Assert.AreEqual(OfficialRunSavePhase.Map, r.Phase);
            Assert.AreEqual(node, RunState.NodeId(r.Run.Floor, r.Run.Node - 1));
            AssertResumeIdentity(store);
        }

        [Test]
        public void K03_SameSpecialCheckpointSameInput_ReproducesTheSameResult()
        {
            var store = new OfficialRunCheckpointStore(NewDir());
            SoulPrisonBattlePending(store, out _, out _);
            string pending = FileText(store);

            string Play()
            {
                var dir = NewDir();
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, OfficialRunCheckpointStore.FileName), pending);
                var copy = new OfficialRunCheckpointStore(dir);
                var r = Resume(copy);
                Ok(r.TryEnterSpecialEventBattle(out var start), r, "enter copy");
                KillAll(start.Battle, "Imp047K03");
                Ok(r.TryFinishSpecialEventBattle(start.Battle, 1, false, out _), r, "finish copy");
                return FileText(copy);
            }
            Assert.AreEqual(Play(), Play(), "같은 특수 전투 체크포인트·같은 입력 → 같은 결과");
        }

        [Test]
        public void K04_OfficialSoulPrisonDefeat_IsSettlementPending_AndEmergencyStopIsNotDefeat()
        {
            var store = new OfficialRunCheckpointStore(NewDir());
            SoulPrisonBattlePending(store, out string node, out _);
            var s = Resume(store);
            Ok(s.TryEnterSpecialEventBattle(out var start), s, "enter");
            Ok(s.TryReturnToCheckpoint(), s, "emergency");
            Assert.AreEqual(RunOutcome.InProgress, s.Run.Outcome, "비상 중단은 패배가 아니다");
            Ok(s.TryEnterSpecialEventBattle(out start), s, "re-enter");
            Lethal(start.Battle);
            Assert.AreEqual(BattleOutcome.Defeat, start.Battle.Outcome);
            Ok(s.TryFinishSpecialEventBattle(start.Battle, null, false, out _), s, "defeat");
            Assert.AreEqual(OfficialCheckpointStatus.SettlementPending, OfficialRunCheckpointSession.TryResume(store, _official, out _, out var settled, out _));
            Assert.AreEqual((RunOutcome.Defeat, RunDefeatCause.PlayerHpZero, node), (settled.Settlement.Outcome, settled.Settlement.DefeatCause, settled.Settlement.EndNodeId));
            Assert.IsFalse(settled.FixedBattleRewards.Any(r => r.NodeId == node), "패배에는 보상 없음");
        }

        [Test]
        public void K05_SpecialEntrySaveFailures_HideTheBattle_KeepTheOriginal_AndRetryWithoutRedrawing()
        {
            var files = new FaultFiles();
            var store = new OfficialRunCheckpointStore(NewDir(), files);
            SoulPrisonBattlePending(store, out string node, out _);
            var s = Resume(store);
            string pending = FileText(store);
            string rng = RngJson(s.Run);
            (int hp, int gold, int deck) cost = (s.Run.CurrentHp, s.Run.Gold, s.Run.Deck.Count);

            // ① 첫 진입 체크포인트 확보 실패: 전투를 만들지 않는다
            files.FailReplaceAtCall = files.ReplaceCalls + 1;
            Assert.AreEqual(OfficialCheckpointStatus.SaveFailed, s.TryEnterSpecialEventBattle(out var hidden));
            Assert.IsNull(hidden);
            Assert.IsNull(s.ActiveBattle);
            Assert.IsNull(OfficialEventFlow.FindSession(s.Run, node).ActiveSpecialBattle, "전투 미생성");
            Assert.AreEqual(pending, FileText(store), "정상본 유지");
            Assert.AreEqual(OfficialCheckpointStatus.SaveBlocked, s.TryEnterSpecialEventBattle(out _));
            Ok(s.RetrySave(), s, "retry 1");

            // ② 진입 뒤 저장 실패: 만든 세션을 닫고 공개하지 않는다. 재시도 뒤 재진입은 더 새 세션
            files.FailReplaceAtCall = files.ReplaceCalls + 2;
            Assert.AreEqual(OfficialCheckpointStatus.SaveFailed, s.TryEnterSpecialEventBattle(out hidden));
            Assert.IsNull(hidden);
            Assert.IsNull(s.ActiveBattle);
            var closed = OfficialEventFlow.FindSession(s.Run, node).ActiveSpecialBattle;
            Assert.IsNotNull(closed, "실패한 시도도 세션 번호를 썼다");
            Assert.IsTrue(closed.IsSessionClosed, "실패한 시도의 세션은 닫힌다");
            Ok(s.RetrySave(), s, "retry 2");
            Ok(s.TryEnterSpecialEventBattle(out var start), s, "enter after retry");
            Assert.Greater(start.AttemptSessionId.SessionSequence, closed.SessionId.SessionSequence, "닫힌 시도의 세션 ID를 재사용하지 않는다");

            Assert.AreEqual(rng, RngJson(s.Run), "재시도는 선택·후보·난수를 다시 쓰지 않는다");
            Assert.AreEqual(cost, (s.Run.CurrentHp, s.Run.Gold, s.Run.Deck.Count), "확정 비용 보존");
            var resumed = Resume(store);
            Assert.IsTrue(resumed.Run.HasPendingForcedBattle(node));
            Assert.AreEqual(cost, (resumed.Run.CurrentHp, resumed.Run.Gold, resumed.Run.Deck.Count));
        }

        [Test]
        public void K06_DirectRunMutationWhileSaveIsBlocked_IsDiscardedBeforeTheRetry()
        {
            var files = new FaultFiles();
            var store = new OfficialRunCheckpointStore(NewDir(), files);
            var s = Start(store, seed: 47002L);
            PlayUntil(s, x => KindOf(x) == NodeKind.Shop);
            Ok(s.TryEnterShop(out var visit), s, "enter shop");
            var buy = visit.Offers.Where(o => !o.Sold && o.Price <= s.Run.Gold).OrderBy(o => o.Price).First();
            files.FailReplace = true;
            Assert.AreEqual(OfficialCheckpointStatus.SaveFailed, s.TryBuyShopOffer(buy.OfferId, out _));
            int confirmedGold = s.Run.Gold;

            // 세션 밖에서 공식 흐름을 직접 호출해도 (저장 실패 중 진행) 그 변경은 확정되지 않는다
            Assert.IsTrue(s.Run.TryGetOfficialShopVisit(s.Run.CurrentNodeId, out var live));
            Assert.IsTrue(OfficialShopFlow.TryLeaveShop(s.Run, s.Run.RunId, s.Run.CurrentNodeId, live.VisitId, out _), "가변 RunState 직접 호출");
            s.Run.Gold += 999;
            Assert.AreEqual(OfficialCheckpointStatus.SaveBlocked, s.TryCompleteNode(out _), "세션 경로는 계속 차단");

            files.FailReplace = false;
            Ok(s.RetrySave(), s, "retry");
            Assert.AreEqual("ExternalMutationDiscarded", s.LastActionStatus);
            Assert.AreEqual(confirmedGold, s.Run.Gold, "확정 상태로 되돌림");
            Assert.IsTrue(s.Run.TryGetOfficialShopVisit(s.Run.CurrentNodeId, out var reopened) && !reopened.Closed, "직접 호출한 퇴장은 확정되지 않음");
            Ok(s.TryLeaveShop(), s, "leave via session");
            var resumed = Resume(store);
            Assert.AreEqual(confirmedGold, resumed.Run.Gold, "외부 변경은 파일에 섞이지 않는다");
        }

        [Test]
        public void J05_Full45NodeRun_ThroughCheckpoints_EndsAsVictorySettlementPendingOnF5N9()
        {
            var store = new OfficialRunCheckpointStore(NewDir());
            var s = Start(store, seed: 47006L);
            int floor = 1;
            for (int guard = 0; guard < 60 && s.Run.Outcome == RunOutcome.InProgress; guard++)
            {
                PlayNode(s);
                if (s.Run.Outcome == RunOutcome.InProgress && s.Run.Floor != floor)
                {
                    floor = s.Run.Floor;
                    AssertResumeIdentity(store);
                    s = Resume(store); // 층마다 파일에서 이어서 진행한다
                }
            }
            Assert.AreEqual(RunOutcome.Victory, s.Run.Outcome);
            Assert.AreEqual(OfficialRunSavePhase.SettlementPending, s.Phase);
            Assert.AreEqual(OfficialCheckpointStatus.SettlementPending, OfficialRunCheckpointSession.TryResume(store, _official, out _, out var pending, out _));
            Assert.AreEqual((RunOutcome.Victory, "F5-N9", 45), (pending.Settlement.Outcome, pending.Settlement.EndNodeId, pending.Settlement.CompletedNodeIds.Count));
            Assert.AreEqual(5, pending.Floor, "6층 없음");
        }
    }
}
