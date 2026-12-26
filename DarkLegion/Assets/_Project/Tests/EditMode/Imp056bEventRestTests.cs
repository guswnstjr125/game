using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using DarkLegion.Core;
using NUnit.Framework;
using Runs = DarkLegion.Tests.EditMode.Imp057bRunScreenSessionTests;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>IMP-056B (#244): 이벤트·휴식 화면 값과 명령 (RC-UI24·RC-UI25).</summary>
    [Category("IMP_056B")]
    public sealed class Imp056bEventRestTests
    {
        string _dir;

        [SetUp]
        public void SetUp()
        {
            Runs.EnsureCatalog();
            _dir = Path.Combine(Path.GetTempPath(), "dl-imp056b-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_dir, true);

        static readonly Dictionary<string, (string run, string profile)> Saves = new Dictionary<string, (string, string)>();

        static RunState RunOf(RunScreenSession s) =>
            ((OfficialRunCheckpointSession)typeof(RunScreenSession).GetField("_run", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(s)).Run;

        string ProfileFile => Path.Combine(_dir, "official_profile_v3.json");
        string FileText => File.ReadAllText(Runs.RunFile(_dir));
        static RunViewModel View(RunScreenSession s) => Runs.View(s);

        /// <summary>해당 층의 첫 이벤트·휴식 칸 앞 맵까지 진행한 저장에서 이어 한다. 진행은 한 번만 하고 나눠 쓴다.</summary>
        RunScreenSession At(int floor, NodeKind kind, int skip = 0)
        {
            string key = floor + "|" + kind + "|" + skip;
            if (!Saves.TryGetValue(key, out var save))
            {
                var s = Runs.Open(_dir);
                Assert.IsTrue(s.StartNew("NEC"));
                int seen = 0;
                string last = null;
                Runs.PlayTo(s, r =>
                {
                    if (r.Floor != floor || r.NodeKind != kind || r.NodeId == last) return false;
                    last = r.NodeId;
                    return seen++ == skip;
                });
                Saves[key] = save = (FileText, File.ReadAllText(ProfileFile));
            }
            File.WriteAllText(Runs.RunFile(_dir), save.run);
            File.WriteAllText(ProfileFile, save.profile);
            return Again();
        }

        RunScreenSession Again()
        {
            var s = Runs.Open(_dir);
            Assert.IsTrue(s.Resume(), s.Error?.Code);
            return s;
        }

        RunScreenSession Event(string id, Action<RunState> prepare = null)
        {
            int floor = Enumerable.Range(1, 5).First(Runs._official.Events[id].IsEligibleOnFloor);
            var s = At(floor, NodeKind.Event);
            var run = RunOf(s);
            run.NodeEventIds[run.CurrentNodeId] = id;
            prepare?.Invoke(run);
            Assert.IsTrue(s.EnterNode(), s.Error?.Code);
            Assert.AreEqual((RunScreen.Event, id), (s.Screen, View(s).EventScreen.EventId));
            return s;
        }

        static bool Select(RunScreenSession s, int option, int? card = null, bool skip = false, int? remove = null, int? prize = null) =>
            s.SelectEvent(new OfficialEventRequest { Option = option, CardIndex = card, SkipCard = skip, RemoveInstanceId = remove, IntermediateChoice = prize });

        // ===== 이벤트 =====

        static IEnumerable<TestCaseData> EveryOption() =>
            from id in OfficialEventFlow.OfficialIds from option in new[] { 1, 2, 3 } select new TestCaseData(id, option);

        [TestCaseSource(nameof(EveryOption))]
        public void EveryOption_ResolvesOnce_WithOfficialCardsOnly_AndShowsWhatChanged(string id, int option)
        {
            var s = Event(id, r => { r.Gold = 50; r.CurrentHp = 40; });
            var before = View(s).Run;
            var view = View(s).EventScreen;
            Assert.IsTrue(view.Options.All(o => o.Enabled && o.DisabledKey == null && !o.Lethal), "조건을 모두 채웠다: " + string.Join(",", view.Options.Select(o => o.Option + ":" + o.DisabledKey + ":" + o.Lethal)) + " HP " + before.Hp);
            Assert.IsTrue(Select(s, option, remove: view.Options[option - 1].NeedsRemoval ? before.Deck[0].InstanceId : (int?)null), View(s).RejectedReason);
            for (int guard = 0; guard < 5 && !View(s).NodeEffectConfirmed; guard++)
            {
                if (s.Screen == RunScreen.Battle)
                {
                    Runs.Win(s.Battle.Context);
                    Assert.IsTrue(s.FinishBattle());
                    Assert.IsTrue(s.ConfirmReward(0));
                    continue;
                }
                var step = View(s).EventScreen;
                Assert.AreNotEqual(RunEventStep.Options, step.Step);
                Assert.IsTrue(step.Step == RunEventStep.Cards ? Select(s, option, card: 1) : Select(s, option, prize: 1), View(s).RejectedReason);
            }
            Assert.IsTrue(View(s).NodeEffectConfirmed);
            var after = View(s);
            Assert.IsNull(after.EventScreen);
            Assert.IsTrue(after.Run.Deck.All(c => Runs._official.Cards.Get(c.CardId) != null), "공식 카드만 덱에 있다");
            var o2 = after.Outcome;
            Assert.AreEqual((after.Run.Gold - before.Gold, after.Run.MaxHp - before.MaxHp), (o2.GoldDelta, o2.MaxHpDelta));
            Assert.AreEqual(after.Run.Deck.Count - before.Deck.Count, o2.AddedCards.Count - o2.RemovedCards.Count);
            Assert.AreEqual(after.Run.NodeBuffs.Count - before.NodeBuffs.Count, o2.AddedBuffs.Count);
            if (option == 3) Assert.IsTrue(o2.HpDelta == 0 && o2.GoldDelta == 0 && o2.AddedCards.Count == 0 && o2.AddedRelics.Count == 0 && o2.AddedBuffs.Count == 0);

            string saved = FileText;
            Assert.IsFalse(Select(s, option), "선택은 노드당 한 번");
            Assert.AreEqual(saved, FileText);
            var again = Again();
            Assert.AreEqual((RunScreen.Event, true), (again.Screen, View(again).NodeEffectConfirmed));
            Assert.IsTrue(again.CompleteNode());
            Assert.AreEqual((RunScreen.Map, before.Node + 1), (again.Screen, View(again).Run.Node));
        }

        [TestCase("ELE")]
        [TestCase("BEA")]
        [TestCase("HOL")]
        public void CardChoices_AreTheRunClassOfficialCards(string classId)
        {
            var meta = MetaSaveDTO.New();
            meta.UnlockedClasses.Add(classId);
            foreach (string id in new[] { "EVT_DEVIL_PACT", "EVT_WANDER_MERCHANT", "EVT_GRAVE_WHISPER" })
            {
                var run = Runs._official.TryStartOfficialRun("R", 5, classId, RunStartProfile.FromMeta(meta)).Run;
                run.Floor = Enumerable.Range(1, 5).First(Runs._official.Events[id].IsEligibleOnFloor);
                run.StageIndex = run.Map.Nodes.First(n => n.Floor == run.Floor && n.Kind == NodeKind.Event).Position - 1;
                run.Gold = 50;
                run.NodeEventIds[run.CurrentNodeId] = id;
                var none = new GameDataLoadResult();
                Assert.IsTrue(OfficialEventFlow.Enter(run, none, "R", run.CurrentNodeId).Ok);
                Assert.IsTrue(OfficialEventFlow.Select(run, none, new OfficialEventRequest { RunId = "R", NodeId = run.CurrentNodeId, Option = 1 }).Ok);
                var cards = RunEventView.Of(run, none).Cards;
                Assert.AreEqual(3, cards.Distinct().Count());
                Assert.IsTrue(cards.All(c => Runs._official.Cards.Get(c).Class == classId), id);
            }
        }

        [Test]
        public void BloodAltar_Hp7Disabled_Hp8AsksOnce_Hp9Pays()
        {
            var s = Event("EVT_BLOOD_ALTAR", r => r.CurrentHp = 7);
            var option = View(s).EventScreen.Options[0];
            Assert.AreEqual((false, "event.EVT_BLOOD_ALTAR.disabled.CurrentHpAtLeast"), (option.Enabled, option.DisabledKey));
            Assert.NotNull(option.Buff, "버프 정의는 들어갈 때 공개한다");
            Assert.IsFalse(Select(s, 1));

            s = Event("EVT_BLOOD_ALTAR", r => r.CurrentHp = 8);
            Assert.IsTrue(View(s).EventScreen.Options[0].Enabled && View(s).EventScreen.Options[0].Lethal);
            Assert.IsTrue(Select(s, 1));
            var asking = View(s).EventScreen;
            Assert.AreEqual((true, 1, 8), (asking.LethalGeneration != 0, asking.LethalOption, View(s).Run.Hp));
            Assert.IsFalse(s.ConfirmEventLethal(asking.LethalGeneration + 1), "다른 세대로는 확정되지 않는다");
            Assert.IsTrue(s.CancelEvent());
            Assert.AreEqual((0, 8, 0), (View(s).EventScreen.LethalGeneration, View(s).Run.Hp, View(s).Run.NodeBuffs.Count));
            Assert.IsFalse(s.ConfirmEventLethal(asking.LethalGeneration), "취소한 확인은 되살아나지 않는다");
            Assert.IsTrue(Select(s, 1));
            Assert.IsTrue(s.ConfirmEventLethal(View(s).EventScreen.LethalGeneration));
            Assert.AreEqual((RunScreen.Result, RunOutcome.Defeat), (s.Screen, View(s).Receipt.Snapshot.Outcome));

            s = Event("EVT_BLOOD_ALTAR", r => r.CurrentHp = 9);
            string buff = View(s).EventScreen.Options[0].Buff.Id;
            Assert.IsTrue(Select(s, 1));
            var outcome = View(s).Outcome;
            Assert.AreEqual((-8, 1, buff), (outcome.HpDelta, View(s).Run.Hp, outcome.AddedBuffs.Single().DefinitionId));
            Assert.Greater(outcome.AddedBuffs[0].RemainingNodes, 0);
        }

        [Test]
        public void WanderMerchant_Hp3Disabled_Hp4Asks_Hp5Pays_AndGoldIsChecked()
        {
            var s = Event("EVT_WANDER_MERCHANT", r => { r.CurrentHp = 3; r.Gold = 19; });
            CollectionAssert.AreEqual(new[] { "event.EVT_WANDER_MERCHANT.disabled.GoldAtLeast", "event.EVT_WANDER_MERCHANT.disabled.CurrentHpAtLeast", null },
                View(s).EventScreen.Options.Select(o => o.DisabledKey));

            s = Event("EVT_WANDER_MERCHANT", r => r.CurrentHp = 4);
            Assert.IsTrue(Select(s, 2));
            Assert.IsTrue(s.ConfirmEventLethal(View(s).EventScreen.LethalGeneration));
            Assert.AreEqual(RunScreen.Result, s.Screen);

            s = Event("EVT_WANDER_MERCHANT", r => r.CurrentHp = 5);
            Assert.IsTrue(Select(s, 2));
            Assert.AreEqual((1, 1), (View(s).Run.Hp, View(s).Outcome.AddedCards.Count));
        }

        [Test]
        public void RemovingTheLastCard_AsksFirst_ThenEndsTheRun()
        {
            foreach (string id in new[] { "EVT_BLOOD_ALTAR", "EVT_FORGOTTEN_SHRINE" })
            {
                var s = Event(id, r => { foreach (var c in r.Deck.Skip(1).ToList()) r.RemoveCard(c); });
                int card = View(s).Run.Deck.Single().InstanceId;
                Assert.IsTrue(View(s).EventScreen.Options[1].Lethal);
                Assert.IsTrue(Select(s, 2, remove: card));
                Assert.AreEqual(2, View(s).EventScreen.LethalOption);
                Assert.AreEqual(1, View(s).Run.Deck.Count);
                Assert.IsTrue(s.ConfirmEventLethal(View(s).EventScreen.LethalGeneration));
                Assert.AreEqual(RunScreen.Result, s.Screen, id);
                var end = View(s).Receipt.Snapshot;
                Assert.AreEqual((RunOutcome.Defeat, RunDefeatCause.RunDeckEmpty, 0), (end.Outcome, end.DefeatCause, end.FinalDeck.Count), id + ": 원인은 HP가 아니라 덱이다 (RD-12 §6.4)");
                StringAssert.Contains(id, end.DefeatCauseKey);
            }
        }

        [Test]
        public void CardStep_CanBeCancelledBeforeTheCost_AndResumesTheSameCards()
        {
            var s = Event("EVT_WANDER_MERCHANT", r => r.Gold = 50);
            Assert.IsTrue(Select(s, 1));
            var step = View(s).EventScreen;
            Assert.AreEqual((RunEventStep.Cards, true, 1, 50), (step.Step, step.CanCancelCards, step.CardOption, View(s).Run.Gold));
            var again = Again();
            CollectionAssert.AreEqual(step.Cards, View(again).EventScreen.Cards);
            Assert.IsTrue(again.CancelEvent());
            Assert.AreEqual((RunEventStep.Options, 50), (View(again).EventScreen.Step, View(again).Run.Gold));
            Assert.IsTrue(Select(again, 1) && Select(again, 1, card: 2));
            Assert.AreEqual((30, step.Cards[2]), (View(again).Run.Gold, View(again).Outcome.AddedCards.Single()));
        }

        /// <summary>확률 분기는 확정할 때 한 번 정해지고 이어하기로 바뀌지 않는다. 시드마다 한 갈래라 두 갈래가 모두 나올 때까지 본다.</summary>
        [Test]
        public void ProbabilityBranches_AreFixedAcrossResume()
        {
            var wager = new HashSet<bool>();
            var prison = new HashSet<bool>();
            for (int salt = 1; salt < 40 && wager.Count + prison.Count < 4; salt++)
            {
                if (wager.Count < 2)
                {
                    var s = Event("EVT_DARK_WAGER", r => { r.CurrentHp = 40; Shift(r, salt); });
                    Assert.IsTrue(Select(s, 1));
                    bool won = !View(s).NodeEffectConfirmed;
                    wager.Add(won);
                    if (won)
                    {
                        var again = Again();
                        var step = View(again).EventScreen;
                        Assert.AreEqual((RunEventStep.WagerPrize, 16, 16, 20), (step.Step, step.PrizeHeal, step.PrizeHealActual, step.PrizeGold));
                        Assert.IsTrue(Select(again, 1, prize: 0));
                        Assert.AreEqual((16, "event.EVT_DARK_WAGER.opt1.result.branch1"), (View(again).Outcome.HpDelta, View(again).Outcome.TextKey));
                    }
                    else Assert.AreEqual((-10, "event.EVT_DARK_WAGER.opt1.result.branch2"), (View(s).Outcome.HpDelta, View(s).Outcome.TextKey));
                }
                if (prison.Count < 2)
                {
                    var s = Event("EVT_SOUL_PRISON", r => Shift(r, salt));
                    Assert.IsTrue(Select(s, 1));
                    bool fight = s.Screen == RunScreen.Battle;
                    prison.Add(fight);
                    var again = Again();
                    if (fight) Assert.AreEqual(RunScreen.Battle, again.Screen);
                    else
                    {
                        Assert.IsFalse(View(again).EventScreen.CanCancelCards, "이미 정해진 갈래는 되돌리지 못한다");
                        CollectionAssert.AreEqual(View(s).EventScreen.Cards, View(again).EventScreen.Cards);
                    }
                }
            }
            Assert.AreEqual((2, 2), (wager.Count, prison.Count));
        }

        /// <summary>다른 시드의 런처럼 이벤트 난수 위치를 옮긴다.</summary>
        static void Shift(RunState run, int salt)
        {
            var rng = run.EnsureRngStreams().Get(RngStreamKind.Event, run.Floor, run.StageIndex, 7);
            for (int i = 0; i < salt; i++) rng.NextFloat();
        }

        [Test]
        public void SpecialBattleReward_ShowsItsGoldAndHeal_WithTheBattleHp()
        {
            for (int salt = 0; salt < 20; salt++)
            {
                var s = Event("EVT_SOUL_PRISON", r => { r.CurrentHp = 40; Shift(r, salt); });
                Assert.IsTrue(Select(s, 1));
                if (s.Screen != RunScreen.Battle) continue;
                int gold = View(s).Run.Gold;
                Runs.Win(s.Battle.Context);
                s.Battle.Context.Player.CurrentHP = 30;
                Assert.IsTrue(s.FinishBattle());
                var view = View(s);
                Assert.AreEqual((RunScreen.Reward, 30, 8, 3, 3), (s.Screen, view.Run.Hp, view.SpecialGold, view.SpecialHeal, view.RewardHealActual));
                Assert.IsTrue(s.ConfirmReward(1), View(s).RejectedReason);
                view = View(s);
                Assert.AreEqual((RunScreen.Event, gold + 8, 33), (s.Screen, view.Run.Gold, view.Run.Hp));
                Assert.AreEqual((3, 8, 1), (view.Outcome.HpDelta, view.Outcome.GoldDelta, view.Outcome.AddedCards.Count));
                Assert.IsNull(view.Outcome.TextKey);
                return;
            }
            Assert.Fail("전투 갈래가 나오지 않음");
        }

        [Test]
        public void EffectSaveFailure_HidesTheResult_AndRetryPaysOnce()
        {
            var s = Event("EVT_CURSED_CHEST");
            int gold = View(s).Run.Gold;
            var files = new FlakyFs { Fail = true };
            s = new RunScreenSession(_dir, Runs._official, null, files, null, () => "R", () => 1L);
            Assert.IsTrue(s.Resume());
            Assert.IsFalse(Select(s, 2));
            Assert.AreEqual(RunSavePoint.ConfirmEffect, s.Error.Point);
            Assert.IsNull(View(s).Outcome);
            Assert.IsNull(View(s).Run);
            files.Fail = false;
            Assert.IsTrue(s.Retry());
            Assert.AreEqual((gold + 20, 20), (View(s).Run.Gold, View(s).Outcome.GoldDelta));
        }

        sealed class FlakyFs : ISaveFileSystem
        {
            readonly PhysicalSaveFileSystem _p = new PhysicalSaveFileSystem();
            public bool Fail;
            public void CreateDirectory(string path) => _p.CreateDirectory(path);
            public bool Exists(string path) => _p.Exists(path);
            public string ReadAllText(string path) => _p.ReadAllText(path);
            public void WriteAllText(string path, string contents)
            {
                if (Fail) throw new IOException("injected");
                _p.WriteAllText(path, contents);
            }
            public void Move(string source, string destination) => _p.Move(source, destination);
            public void Replace(string source, string destination) => _p.Replace(source, destination);
            public void Delete(string path) => _p.Delete(path);
            public string[] GetFiles(string path, string pattern) => _p.GetFiles(path, pattern);
        }

        [Test]
        public void EntryRejectedByData_IsAnError_NotAFreePass()
        {
            var s = At(1, NodeKind.Rest);
            RunOf(s).ConsumedRestNodeIds.Add(RunOf(s).CurrentNodeId);
            string saved = FileText;
            Assert.IsFalse(s.EnterNode());
            Assert.AreEqual((RunErrorKind.NodeUnavailable, RunScreen.Map), (s.Error.Kind, s.Screen));
            Assert.IsTrue(s.Error.CanReturnToTitle && !s.Error.CanRetrySave);
            Assert.AreEqual(saved, FileText);
        }

        // ===== 휴식 =====

        [Test]
        public void EveryOfficialRest_OffersThreeBuffs_AndEachFunctionFinishesTheNode([Values(1, 2, 3, 4, 5)] int floor, [Values(0, 1)] int nth)
        {
            for (int function = 1; function <= 3; function++)
            {
                var s = At(floor, NodeKind.Rest, skip: nth);
                var run = RunOf(s);
                run.CurrentHp = 10;
                Assert.IsTrue(RunPersistentEffects.TryAcquireFloorDebuffFromEvent(run, SchemaInvariants.CrusadePressureId, "QA", out var debuff, out _));
                Assert.IsTrue(s.EnterNode());
                var view = View(s);
                Assert.AreEqual(3, view.Rest.BuffCandidates.Select(b => b.Id).Distinct().Count());
                var buffs = view.Rest.BuffCandidates.Select(b => b.Id).ToArray();
                Assert.AreEqual((view.Run.MaxHp * 30 / 100, true), (view.RestHeal.Requested, view.RestHeal.CanHeal));
                int nodeBuffs = view.Run.NodeBuffs.Count;
                CollectionAssert.AreEqual(buffs, View(Again()).Rest.BuffCandidates.Select(b => b.Id), "이어하기 뒤 같은 후보");
                Assert.IsTrue(function == 1 ? s.RestHeal() : function == 2 ? s.RestAcquireBuff(buffs[2]) : s.RestPurify(debuff.InstanceSequence), View(s).RejectedReason);
                var done = View(s);
                Assert.AreEqual((function == 1 ? view.RestHeal.Actual : 0, function == 2 ? 1 : 0, function == 3 ? 1 : 0),
                    (done.Outcome.HpDelta, done.Outcome.AddedBuffs.Count, done.Outcome.PurifiedDebuffs.Count));
                Assert.AreEqual(nodeBuffs + (function == 2 ? 1 : 0), done.Run.NodeBuffs.Count);
                Assert.IsFalse(s.RestHeal() || s.RestAcquireBuff(buffs[0]), "확정 뒤 다른 기능은 잠긴다");
                Assert.NotNull(View(s).Outcome, "거부된 입력이 결과를 지우지 않는다");
                Assert.IsTrue(s.CompleteNode());
                Assert.AreNotEqual(RunScreen.Rest, s.Screen);
            }
        }

        /// <summary>버프는 전투가 아닌 칸을 끝내도 1 줄어든다. 표시가 실제 만료와 같아야 한다.</summary>
        [Test]
        public void NodeBuff_ShowsWhetherItReachesTheNextBattle([Values(1, 2, 3)] int length)
        {
            var s = At(1, NodeKind.Event);
            var run = RunOf(s);
            run.NodeBuffs.Clear();
            Assert.IsTrue(RunPersistentEffects.TryAcquireNodeBuff(run, NodeBuffIds.AllyAtk, new BattleRandom(1), out var buff, out _));
            buff.RemainingNodes = length;
            bool shown = View(Refresh(s)).Run.NodeBuffs.Single().AppliesNextBattle;
            for (int guard = 0; guard < 9 && !(s.Screen == RunScreen.Map && View(s).Run.NodeKind != NodeKind.Event && View(s).Run.NodeKind != NodeKind.Rest); guard++)
            {
                run.NodeEventIds[run.CurrentNodeId] = "EVT_CURSED_CHEST";
                Runs.PlayNode(s);
            }
            Assert.AreEqual(run.NodeBuffs.Contains(buff), shown);
        }

        static RunScreenSession Refresh(RunScreenSession s)
        {
            typeof(RunScreenSession).GetMethod("Publish", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(s, null);
            return s;
        }

        [Test]
        public void Rest_AtFullHpWithoutDebuff_StillFinishesThroughABuff()
        {
            var s = At(1, NodeKind.Rest);
            RunOf(s).CurrentHp = RunOf(s).MaxHp;
            Assert.IsTrue(s.EnterNode());
            Assert.AreEqual((false, 0, OfficialRestStatus.HealDisabledAtFullHp), (View(s).RestHeal.CanHeal, View(s).RestHeal.Actual, View(s).RestHeal.DisabledReason));
            Assert.IsFalse(s.RestHeal());
            Assert.IsFalse(s.CompleteNode(), "고르지 않고 넘어갈 수 없다");
            Assert.IsTrue(s.RestAcquireBuff(View(s).Rest.BuffCandidates[1].Id) && s.CompleteNode());
        }
    }
}
