using System;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-050A (#233) RC-UI01(Core 읽기 모델 단방향 바인딩·스냅숏 권위) 및
    /// RC-UI02(화면 생명주기 구독 해제·새 세션 초기화) 공식 계약 집중 검증 테스트.
    /// </summary>
    [Category("IMP_050A")]
    public class Imp050aUiBindingContractTests
    {
        private static string RepoRoot()
        {
            string dir = TestContext.CurrentContext.TestDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (Directory.Exists(Path.Combine(dir, "DarkLegion", "OfficialCatalog"))) return dir;
                dir = Directory.GetParent(dir)?.FullName;
            }
            throw new DirectoryNotFoundException("Repository root containing DarkLegion/OfficialCatalog not found.");
        }

        private static OfficialProductCatalog LoadOfficial() =>
            OfficialProductCatalog.LoadRequired(Path.Combine(RepoRoot(), "DarkLegion", "OfficialCatalog"));

        private static GameDataLoadResult LoadDesignData() => StageOneBattleSim.Loaded();
        private static RunStartProfile DefaultProfile() => RunStartProfile.FromMeta(new MetaSaveDTO());

        // ---- RC-UI01: Core 읽기 모델 단방향 바인딩 및 스냅숏 권위 ----

        [Test]
        public void RC_UI01_T01_InitialBind_AppliesAuthoritativeCoreSnapshot_WithoutMutatingCoreState()
        {
            var official = LoadOfficial();
            var run = official.TryStartOfficialRun("IMP050A-UI01-T01", 4401, "NEC", DefaultProfile()).Run;
            run.Floor = 1;
            run.StageIndex = 7; // F1-N8 Rest
            run.CurrentHp = 50;
            int goldBefore = run.Gold;
            int deckBefore = run.Deck.Count;
            Assert.IsTrue(OfficialRestFlow.TryEnterOrGetSession(run, run.RunId, "F1-N8", out var restSession, out _));

            var channel = new UiReadModelChannel<OfficialRestHealPreview>(
                restSession.SessionId,
                () => OfficialRestFlow.PreviewHeal(run));
            var scope = new UiBindingScope<OfficialRestHealPreview>();
            int applyCount = 0;
            OfficialRestHealPreview applied = null;

            scope.Bind(channel, snap => { applyCount++; applied = snap; });

            Assert.IsTrue(scope.IsBound);
            Assert.AreEqual(restSession.SessionId, scope.BoundSessionId);
            Assert.AreEqual(1, applyCount, "최초 바인딩 시 정착 스냅숏 1회 즉시 적용");
            Assert.IsNotNull(applied);
            Assert.AreEqual("F1-N8", run.CurrentNodeId);
            Assert.AreEqual(50, run.CurrentHp);
            Assert.AreEqual(80, run.MaxHp);
            Assert.IsTrue(applied.CanHeal);
            Assert.AreEqual(24, applied.Requested);
            Assert.AreEqual(74, run.CurrentHp + applied.Actual);
            // 바인딩만으로 Core 상태 무변경
            Assert.AreEqual(50, run.CurrentHp);
            Assert.AreEqual(goldBefore, run.Gold);
            Assert.AreEqual(deckBefore, run.Deck.Count);
        }

        [Test]
        public void RC_UI01_T02_ApprovedCommandUpdatesCore_ThenPublishSettledSynchronizesUi()
        {
            var official = LoadOfficial();
            var run = official.TryStartOfficialRun("IMP050A-UI01-T02", 4401, "NEC", DefaultProfile()).Run;
            run.Floor = 1;
            run.StageIndex = 7;
            run.CurrentHp = 50;
            Assert.IsTrue(OfficialRestFlow.TryEnterOrGetSession(run, run.RunId, "F1-N8", out var restSession, out _));
            var channel = new UiReadModelChannel<(int Hp, bool Consumed, bool Completed)>(
                restSession.SessionId,
                () => (run.CurrentHp, restSession.Consumed, run.IsNodeCompleted("F1-N8")));
            var scope = new UiBindingScope<(int Hp, bool Consumed, bool Completed)>();

            int displayedHp = -1;
            bool displayedConsumed = false;
            bool displayedCompleted = false;
            scope.Bind(channel, snap => { displayedHp = snap.Hp; displayedConsumed = snap.Consumed; displayedCompleted = snap.Completed; });

            Assert.AreEqual(50, displayedHp);
            Assert.IsFalse(displayedConsumed);
            Assert.IsFalse(displayedCompleted);

            // 승인된 명령 경계: OfficialRestFlow.TryHeal -> PublishSettled (HP 50 -> 74, Consumed true)
            Assert.IsTrue(OfficialRestFlow.TryHeal(run, run.RunId, "F1-N8", restSession.SessionId, out _, out _));
            channel.PublishSettled();
            Assert.AreEqual(74, run.CurrentHp);
            Assert.AreEqual(74, displayedHp);
            Assert.IsTrue(displayedConsumed);
            Assert.IsFalse(displayedCompleted);
            Assert.AreEqual(1L, scope.LastAppliedRevision);

            // 승인된 명령 경계: RunProgression.TryCompleteNode -> PublishSettled (Completed true)
            Assert.IsTrue(RunProgression.TryCompleteNode(run, run.RunId, "F1-N8", out _));
            channel.PublishSettled();
            Assert.AreEqual(74, displayedHp);
            Assert.IsTrue(displayedCompleted);
            Assert.AreEqual(2L, scope.LastAppliedRevision);
            Assert.AreEqual(2, scope.ReceivedNotificationCount);
        }

        [Test]
        public void RC_UI01_T03_DriftedUiDisplay_IsOverriddenByCoreAuthorityOnReconcile()
        {
            var official = LoadOfficial();
            var data = LoadDesignData();
            var run = official.TryStartOfficialRun("IMP050A-UI01-T03", 4401, "NEC", DefaultProfile()).Run;
            var mapSession = new RunMapSession(run, data);
            var channel = new UiReadModelChannel<RunMapSnapshot>("MAP-SES-1", mapSession.Capture);
            var scope = new UiBindingScope<RunMapSnapshot>();

            string displayedNode = null;
            int displayedHp = -1;
            scope.Bind(channel, snap => { displayedNode = $"F{snap.Floor}-N{snap.Node}"; displayedHp = snap.Hp; });
            Assert.AreEqual("F1-N1", displayedNode);
            Assert.AreEqual(run.CurrentHp, displayedHp);

            // UI 표시 상태가 임의로 어긋나더라도(드리프트) Core 상태는 변하지 않으며 ReconcileWithCore 시 Core 스냅숏이 권위
            displayedNode = "STALE-NODE";
            displayedHp = 9999;
            Assert.AreEqual("F1-N1", run.CurrentNodeId);
            Assert.AreNotEqual(9999, run.CurrentHp);

            Assert.IsTrue(scope.ReconcileWithCore());
            Assert.AreEqual("F1-N1", displayedNode, "불일치 시 Core 정착 스냅숏이 UI 표시를 덮어쓴다 (RD-20 §14 P-01)");
            Assert.AreEqual(run.CurrentHp, displayedHp);
        }

        // ---- RC-UI02: 화면 생명주기 구독 해제 및 새 세션 초기화 ----

        [Test]
        public void RC_UI02_T04_UnbindOnScreenTransition_LeavesZeroSubscribersAndBlocksCallbacks()
        {
            int coreValue = 10;
            var channel = new UiReadModelChannel<int>("SES-TRANSITION", () => coreValue);
            var scope = new UiBindingScope<int>();
            int callbacks = 0;
            int displayed = -1;

            scope.Bind(channel, v => { callbacks++; displayed = v; });
            Assert.AreEqual(1, channel.ActiveSubscriberCount);
            Assert.AreEqual(1, callbacks);
            Assert.AreEqual(10, displayed);

            // 화면 전환/파괴 시 Unbind -> 구독자 0, 상태 초기화
            scope.Unbind();
            Assert.IsFalse(scope.IsBound);
            Assert.IsNull(scope.BoundSessionId);
            Assert.AreEqual(0L, scope.LastAppliedRevision);
            Assert.AreEqual(0, channel.ActiveSubscriberCount, "화면 전환 후 이전 구독 잔존 0건");

            // 이후 Core 발행이 발생해도 이전 화면에 콜백 전달 0건
            coreValue = 99;
            channel.PublishSettled();
            Assert.AreEqual(1, callbacks, "Unbind 이후 추가 콜백 0건");
            Assert.AreEqual(10, displayed);
        }

        [Test]
        public void RC_UI02_T05_RebindToNewSession_UnsubscribesOldSessionAndClearsStaleState()
        {
            string valA = "OLD-SESSION-DATA";
            string valB = "NEW-SESSION-DATA";
            var channelA = new UiReadModelChannel<string>("SES-A", () => valA);
            var channelB = new UiReadModelChannel<string>("SES-B", () => valB);
            var scope = new UiBindingScope<string>();

            string displayed = null;
            int totalApplies = 0;

            scope.Bind(channelA, v => { totalApplies++; displayed = v; });
            valA = "OLD-UPDATED";
            channelA.PublishSettled();
            Assert.AreEqual("OLD-UPDATED", displayed);
            Assert.AreEqual(1, channelA.ActiveSubscriberCount);
            Assert.AreEqual(1L, scope.LastAppliedRevision);

            // 새 세션 B로 재바인딩 -> A 구독 0건, B 구독 1건, 이전 상태 잔존 0건
            scope.Bind(channelB, v => { totalApplies++; displayed = v; });
            Assert.AreEqual(0, channelA.ActiveSubscriberCount, "재바인딩 시 이전 세션 구독 잔존 0건");
            Assert.AreEqual(1, channelB.ActiveSubscriberCount, "새 세션 구독 1건");
            Assert.AreEqual("SES-B", scope.BoundSessionId);
            Assert.AreEqual(0L, scope.LastAppliedRevision, "새 세션 초기 리비전으로 초기화");
            Assert.AreEqual("NEW-SESSION-DATA", displayed, "이전 세션 상태 잔존 0건");

            int appliesAfterBindB = totalApplies;
            // 이전 세션 A가 발행해도 새 세션 B 화면에 전혀 영향 없음
            valA = "OLD-STALE-PUSH";
            channelA.PublishSettled();
            Assert.AreEqual(appliesAfterBindB, totalApplies, "이전 세션 이벤트 전달 차단");
            Assert.AreEqual("NEW-SESSION-DATA", displayed);

            // 새 세션 B 발행은 정확히 1회만 수신(중복 콜백 0건)
            valB = "NEW-SETTLED";
            channelB.PublishSettled();
            Assert.AreEqual(appliesAfterBindB + 1, totalApplies, "중복 콜백 0건");
            Assert.AreEqual("NEW-SETTLED", displayed);
        }

        [Test]
        public void RC_UI02_T06_RepeatedBindUnbindCycles_ZeroLeakAndZeroDuplicateCallbacks()
        {
            int coreTick = 0;
            var channel = new UiReadModelChannel<int>("SES-REPEAT", () => coreTick);
            var scope = new UiBindingScope<int>();
            int notified = 0;

            for (int i = 1; i <= 20; i++)
            {
                scope.Bind(channel, _ => notified++);
                Assert.AreEqual(1, channel.ActiveSubscriberCount, $"cycle {i}: active subscriber must be 1");
                scope.Unbind();
                Assert.AreEqual(0, channel.ActiveSubscriberCount, $"cycle {i}: unbound subscriber must be 0");
            }

            notified = 0;
            scope.Bind(channel, _ => notified++);
            Assert.AreEqual(1, notified, "최초 적용 1회");
            coreTick = 42;
            channel.PublishSettled();
            Assert.AreEqual(2, notified, "20회 반복 후에도 발행당 정확히 1회(중복 콜백 0건)");
            Assert.AreEqual(1, channel.ActiveSubscriberCount);

            scope.Dispose();
            Assert.AreEqual(0, channel.ActiveSubscriberCount);
        }

        [Test]
        public void RC_UI02_T07_ClosedSession_RejectsNewBindAndClearsSubscribers()
        {
            var channel = new UiReadModelChannel<int>("SES-CLOSE", () => 7);
            var scope = new UiBindingScope<int>();
            scope.Bind(channel, _ => { });
            Assert.AreEqual(1, channel.ActiveSubscriberCount);

            channel.CloseSession();
            Assert.IsTrue(channel.IsClosed);
            Assert.IsFalse(scope.IsBoundToOpenSession, "닫힌 세션은 활성 오픈 세션 바인딩이 아니다");
            Assert.AreEqual(0, channel.ActiveSubscriberCount);
            Assert.Throws<InvalidOperationException>(() => channel.PublishSettled());
            Assert.Throws<InvalidOperationException>(() => scope.Bind(channel, _ => { }));
            Assert.IsFalse(scope.ReconcileWithCore());
        }

        [Test]
        public void RC_UI02_T08_InvalidRebind_PreservesExistingOpenSessionBinding()
        {
            var active = new UiReadModelChannel<int>("SES-ACTIVE", () => 11);
            var closed = new UiReadModelChannel<int>("SES-CLOSED-TARGET", () => 22);
            closed.CloseSession();

            var scope = new UiBindingScope<int>();
            int applied = -1;
            scope.Bind(active, v => applied = v);
            Assert.IsTrue(scope.IsBoundToOpenSession);
            Assert.AreEqual(11, applied);

            Assert.Throws<ArgumentNullException>(() => scope.Bind(null, v => applied = v));
            Assert.Throws<InvalidOperationException>(() => scope.Bind(closed, v => applied = v));

            Assert.IsTrue(scope.IsBoundToOpenSession);
            Assert.AreEqual("SES-ACTIVE", scope.BoundSessionId);
            Assert.AreEqual(1, active.ActiveSubscriberCount);
            Assert.AreEqual(11, applied);
        }
    }
}
