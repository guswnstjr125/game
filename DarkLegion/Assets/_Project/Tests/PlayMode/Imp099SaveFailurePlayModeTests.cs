using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using DarkLegion.Core;
using NUnit.Framework;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;

namespace DarkLegion.Tests.PlayMode
{
    /// <summary>
    /// IMP-099 (#395): 저장 실패 7시점을 모두 화면 입력으로 겪는다 (RD-20 §11.2). 시점마다 같은 시드로 세 번 한다:
    /// 실패 없음(대조) / 실패 → 재시도 실패 → 재시도 성공 / 실패 → 타이틀 → 이어하기. 끝 상태가 대조와 같으면 중복이나 손실이 없다.
    /// </summary>
    [Category("IMP_099")]
    public sealed class Imp099SaveFailurePlayModeTests : RunScreenPlayModeBase
    {
        string RunFile => Path.Combine(_dir, OfficialRunCheckpointStore.FileName);
        string ProfileFile => Path.Combine(_dir, OfficialProfileFileStore.FileName);

        void Fix()
        {
            typeof(RunScreenSession).GetField("_newSeed", Hidden).SetValue(Session, (Func<long>)(() => 4401));
            typeof(RunScreenSession).GetField("_newRunId", Hidden).SetValue(Session, (Func<string>)(() => "RUN-IMP099"));
        }

        IEnumerator Fresh()
        {
            Close();
            foreach (string file in Directory.GetFiles(_dir)) if (Path.GetFileName(file) != AppSettingsStore.FileName) File.Delete(file);
            _files.Fail = _files.FailProfile = false;
            yield return Launch();
            Fix();
        }

        /// <summary>실패를 낼 저장 바로 앞까지 간다.</summary>
        IEnumerator Reach(RunSavePoint point)
        {
            if (point == RunSavePoint.StartRun)
            {
                yield return Press("NewRun");
                yield return Press("Class_NEC");
                yield break;
            }
            yield return StartRun();
            if (point == RunSavePoint.EnterNode) yield break;
            if (point == RunSavePoint.CompleteNode)
            {
                yield return AdvanceTo(v => v.Screen == RunScreen.Map && v.Run.NodeKind == NodeKind.Rest);
                yield return Press("Node_" + View.Run.Node);
                yield return Tap(Key.Digit2);
                yield return Tap(Key.Enter);
                yield return Tap(Key.Digit1);
                yield return Tap(Key.Enter);
                Assert.IsTrue(View.NodeEffectConfirmed);
                yield break;
            }
            yield return Press("Node_1");
            if (point == RunSavePoint.VictoryReward) yield break;
            if (point == RunSavePoint.ConfirmEffect)
            {
                KillEnemies();
                yield return Settle();
                Assert.AreEqual(RunScreen.Reward, View.Screen);
                yield return Tap(Key.Digit1);
                yield break;
            }
            yield return Tap(Key.Escape);
            yield return Press("OpenForfeit");
        }

        /// <summary>저장을 일으키는 화면 입력 한 번.</summary>
        IEnumerator Act(RunSavePoint point)
        {
            switch (point)
            {
                case RunSavePoint.StartRun: yield return Press("StartRun"); break;
                case RunSavePoint.EnterNode: yield return Press("Node_1"); break;
                case RunSavePoint.VictoryReward: KillEnemies(); yield return Settle(); break;
                case RunSavePoint.ConfirmEffect: yield return Press("RewardConfirm"); break;
                case RunSavePoint.CompleteNode: yield return Press("NodeContinue"); break;
                default: yield return Press("ConfirmAccept"); break;
            }
        }

        static RunScreen After(RunSavePoint point) => point == RunSavePoint.EnterNode ? RunScreen.Battle : point == RunSavePoint.VictoryReward ? RunScreen.Reward
            : point == RunSavePoint.EndRun || point == RunSavePoint.Settlement ? RunScreen.Result : RunScreen.Map;

        // 흐른 시간과 다음 전투 세션 번호만 뺀다. 실패한 전투의 번호는 다시 쓰지 않는 것이 규칙이다 (Imp044 Test06).
        static string Read(string path) => File.Exists(path) ? Regex.Replace(File.ReadAllText(path), @"((?:Milliseconds|NextBattleSessionSequence)""\s*:\s*)\d+", "${1}0") : "(없음)";

        /// <summary>화면이 보이는 런과 두 저장 파일.</summary>
        string Print()
        {
            var run = View.Run;
            var receipt = View.Receipt?.Snapshot;
            return View.Screen
                + (run == null ? "" : " " + run.NodeId + " HP " + run.Hp + "/" + run.MaxHp + " 골드 " + run.Gold + " 덱 " + string.Join(",", run.Deck.Select(c => c.InstanceId + ":" + c.CardId))
                    + " 유물 " + string.Join(",", run.Relics) + " 버프 " + string.Join(",", run.NodeBuffs.Select(b => b.DefinitionId + "=" + b.Value + "/" + b.RemainingNodes)))
                + (View.Reward == null ? "" : " 보상 " + View.Reward.Gold + " " + string.Join(",", View.Reward.CardChoices))
                + (Session.Battle == null ? "" : " 손패 " + string.Join(",", Session.Battle.Capture().Hand.Select(c => c.InstanceId)) + " 적 " + string.Join(",", Session.Battle.Capture().Enemies.Select(e => e.DataId + e.Hp)))
                + (receipt == null ? "" : " 결과 " + receipt.Outcome + " " + receipt.CompletedNodeCount + " " + string.Join(",", receipt.FinalDeck))
                + "\n런 파일 " + Read(RunFile) + "\n프로필 " + Read(ProfileFile);
        }

        static readonly string[] CanLeave = { "RetrySave", "ErrorToTitle", "ErrorQuit" };
        static readonly string[] MustRetry = { "RetrySave" };

        [UnityTest]
        public IEnumerator EachPoint_ShowsTheAllowedButtons_BlocksTheRest_AndEndsLikeTheControl([Values(RunSavePoint.StartRun, RunSavePoint.EnterNode, RunSavePoint.VictoryReward,
            RunSavePoint.ConfirmEffect, RunSavePoint.CompleteNode, RunSavePoint.EndRun, RunSavePoint.Settlement)] RunSavePoint point)
        {
            // RD-20 §11.2 표: ①②⑤⑦은 나갈 수 있고 ③④⑥은 저장이 끝날 때까지 재시도만 받는다.
            bool leave = point == RunSavePoint.StartRun || point == RunSavePoint.EnterNode || point == RunSavePoint.CompleteNode || point == RunSavePoint.Settlement;
            var problems = new List<string>();

            yield return Fresh();
            yield return Reach(point);
            yield return Act(point);
            Assert.AreEqual(After(point), View.Screen, "대조");
            Assert.IsNull(View.Error);
            string control = Print();

            foreach (bool leaving in leave ? new[] { false, true } : new[] { false })
            {
                yield return Fresh();
                yield return Reach(point);
                string before = File.Exists(RunFile) ? File.ReadAllText(RunFile) : null;
                if (point == RunSavePoint.Settlement) _files.FailProfile = true; else _files.Fail = true;
                yield return Act(point);
                Assert.NotNull(View.Error, "오류 창");
                Assert.AreEqual((point, 0), (View.Error.Point.Value, View.Error.FailedRetries));
                problems.AddRange(Imp099ScreenAudit.Run("POP-01 " + point, Imp099ScreenContract.Error(View.Error, leave ? CanLeave : MustRetry)));
                if (point != RunSavePoint.Settlement) Assert.AreEqual(before, File.Exists(RunFile) ? File.ReadAllText(RunFile) : null, "직전 정상본은 그대로다");

                // 창 밖의 입력은 받지 않는다. Enter는 초점이 놓인 재시도이므로 따로 센다.
                int writes = _files.RunWrites;
                foreach (var key in new[] { Key.Escape, Key.Space, Key.D, Key.S, Key.Digit1, Key.X, Key.A }) yield return Tap(key);
                Assert.AreEqual((0, writes), (View.Error.FailedRetries, _files.RunWrites), "막힌 입력이 저장을 부르지 않는다");
                Assert.IsNull(Named("ResumeGame"));

                yield return Press("RetrySave");
                Assert.AreEqual((point, 1), (View.Error.Point.Value, View.Error.FailedRetries));
                problems.AddRange(Imp099ScreenAudit.Run("POP-01 " + point + " 재시도 실패", Imp099ScreenContract.Error(View.Error, leave ? CanLeave : MustRetry)));

                _files.Fail = _files.FailProfile = false;
                if (!leaving) yield return Press("RetrySave");
                else
                {
                    yield return Press("ErrorToTitle");
                    if (Named("ConfirmAccept") != null) yield return Press("ConfirmAccept");
                    Assert.AreEqual(RunScreen.Title, View.Screen);
                    if (point != RunSavePoint.Settlement) Assert.AreEqual(before, File.Exists(RunFile) ? File.ReadAllText(RunFile) : null, "나가도 정상본은 그대로다");
                    Assert.AreEqual(0, View.Title.Profile.ForfeitCount, "나간 것은 포기가 아니다");
                    // 게임을 껐다 켠 뒤 이어 한다.
                    Close();
                    yield return Launch();
                    Fix();
                    if (point == RunSavePoint.StartRun)
                    {
                        Assert.IsFalse(View.Title.CanContinue);
                        yield return Reach(point);
                        yield return Act(point);
                    }
                    else
                    {
                        yield return Press("ContinueRun");
                        if (point != RunSavePoint.Settlement) yield return Act(point);
                    }
                }
                Assert.IsNull(View.Error, View.Error?.Code);
                Assert.AreEqual(control, Print(), point + (leaving ? " 나갔다가 이어 함" : " 재시도") + ": 대조와 같은 끝 상태");
            }

            // 확정한 결과는 다시 켜도 한 번만 있다.
            string saved = Print();
            if (After(point) == RunScreen.Result)
            {
                yield return Press("ResultToTitle");
                Close();
                yield return Launch();
                Assert.AreEqual((1, false, true), (View.Title.Profile.ForfeitCount, View.Title.CanContinue, View.Title.CanStartNew), "정산 1회");
            }
            else
            {
                Close();
                yield return Launch();
                yield return Press("ContinueRun");
                Assert.AreEqual(saved, Print(), "이어하기 복원");
            }
            Assert.IsTrue(problems.Count == 0, string.Join("\n", problems));
        }

        /// <summary>상점에서 산 뒤 일시정지 → 타이틀 → 게임 재시작 → 이어하기. 진열·판매·골드가 그대로고 다시 사지 못한다 (#383 G03·G04).</summary>
        [UnityTest]
        public IEnumerator Shop_PauseTitleRestart_KeepsShelvesAndPurchases()
        {
            yield return StartRun();
            yield return AdvanceTo(v => v.Screen == RunScreen.Map && v.Run.NodeKind == NodeKind.Shop);
            yield return Press("Node_" + View.Run.Node);
            Assert.AreEqual(RunScreen.Shop, View.Screen);
            var bought = View.ShopSlots.Slots.First(s => s.CanBuy);
            int gold = View.Run.Gold;
            yield return Press("ShopSlot_" + (bought.Slot + 1));
            yield return Press("ShopBuy");
            Assert.AreEqual(gold - bought.Price, View.Run.Gold);
            string Shelves() => View.Run.Gold + " " + string.Join(" / ", View.ShopSlots.Slots.Select(s => s.OfferId + " " + s.DefinitionId + " " + s.Price + " " + s.State)) + " " + Print();
            string before = Shelves();

            yield return Tap(Key.Escape);
            Assert.NotNull(Named("ResumeGame"));
            foreach (var key in new[] { Key.Digit1, Key.Digit2, Key.X, Key.R, Key.Space }) yield return Tap(key);
            Assert.AreEqual(before, Shelves(), "일시정지 중에는 거래하지 않는다");
            yield return Press("PauseToTitle");
            yield return Press("ConfirmAccept");
            Assert.AreEqual(RunScreen.Title, View.Screen);
            Close();
            yield return Launch();
            yield return Press("ContinueRun");
            Assert.AreEqual(before, Shelves());
            Assert.IsFalse(Named("ShopSlot_" + (bought.Slot + 1)).interactable, "산 상품은 다시 살 수 없다");
            int node = View.Run.Node;
            yield return Press("ShopLeave");
            if (Named("ConfirmAccept") != null) yield return Press("ConfirmAccept");
            Assert.AreEqual((RunScreen.Map, node + 1), (View.Screen, View.Run.Node));
        }

        /// <summary>손상된 저장은 읽기·확인·타이틀 복귀를 거쳐도 한 바이트도 바뀌지 않고, 새 런도 덮어쓰지 못한다.</summary>
        [UnityTest]
        public IEnumerator DamagedSave_IsNeverOverwritten()
        {
            yield return StartRun();
            Close();
            byte[] broken = File.ReadAllBytes(RunFile).Take(200).ToArray();
            File.WriteAllBytes(RunFile, broken);
            yield return Launch();
            Assert.AreEqual((RunSlotState.Blocked, false, false), (View.Title.Slot, View.Title.CanStartNew, View.Title.CanContinue));
            yield return Press("SaveProblem");
            yield return Press("ErrorToTitle");
            Assert.IsFalse(Named("NewRun").interactable);
            yield return Tap(Key.Enter);
            Assert.AreEqual(RunScreen.Title, View.Screen);
            CollectionAssert.AreEqual(broken, File.ReadAllBytes(RunFile));
        }
    }
}
