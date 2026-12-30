using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using DarkLegion.Core;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;

namespace DarkLegion.Tests.PlayMode
{
    /// <summary>
    /// IMP-099 (#395): 공식 기능 화면 21종을 1280×720·1920×1080·3840×2160에서 연다 (RC-UI30·31, FV-13).
    /// 시험 이름 앞의 부호가 상세 설계 §7.3의 화면 ID다. 실제 Player 창 확인은 따로 한다.
    /// </summary>
    [Category("IMP_099")]
    public sealed class Imp099ScreenMatrixPlayModeTests : RunScreenPlayModeBase
    {
        readonly List<string> _problems = new List<string>();

        void Audit(string screen) => _problems.AddRange(Imp099ScreenAudit.Run(screen));
        void Report() => Assert.IsTrue(_problems.Count == 0, _problems.Count + "건\n" + string.Join("\n", _problems));

        [SetUp]
        public void Forget() => _problems.Clear();

        static void Enter(GameObject target) => ExecuteEvents.Execute(target, new PointerEventData(EventSystem.current), ExecuteEvents.pointerEnterHandler);
        static void Exit(GameObject target) => ExecuteEvents.Execute(target, new PointerEventData(EventSystem.current), ExecuteEvents.pointerExitHandler);

        /// <summary>이름이 가장 긴 공식 카드로 덱을 채운다.</summary>
        void LongDeck()
        {
            const BindingFlags any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            var display = (UiDisplayText)ControllerType.GetProperty("Display", any).GetValue(_controller);
            var official = (OfficialProductCatalog)ControllerType.GetProperty("Official", any).GetValue(_controller);
            foreach (var card in official.RewardCards.All.OrderByDescending(c => display.NameOf(c.Id).Length).ThenBy(c => c.Id).Take(15)) Run.AddCard(card.Id);
        }

        [UnityTest]
        public IEnumerator Scr01_Scr02_Pnl01()
        {
            Audit("SCR-01 타이틀");
            yield return Press("OpenProfile");
            for (int tab = 0; tab < 4; tab++)
            {
                Audit("PNL-01 프로필 탭 " + tab);
                yield return Tap(Key.Tab);
            }
            yield return Press("ProfileClose");
            yield return Press("NewRun");
            foreach (string id in new[] { "NEC", "ELE", "BEA", "HOL", "NEU" })
            {
                yield return Press("Class_" + id);
                Audit("SCR-02 클래스 " + id);
            }
            yield return Press("Class_NEC");
            yield return Press("StartRun");
            yield return Tap(Key.Escape);
            yield return Press("PauseToTitle");
            yield return Press("ConfirmAccept");
            Assert.AreEqual(RunScreen.Title, View.Screen);
            Audit("SCR-01 타이틀 (이어하기 있음)");
            Report();
        }

        [UnityTest]
        public IEnumerator Scr03_Ovl01_Tip01()
        {
            yield return StartRun();
            Run.Relics.AddRange(Imp109BattleDisplayPlayModeTests.NormalAndBoss);
            Assert.IsTrue(RunPersistentEffects.TryAcquireFloorDebuffFromEvent(Run, SchemaInvariants.CrusadePressureId, "QA", out _, out _));
            Redraw();
            yield return null;
            Audit("SCR-03 맵 (유물 13)");
            foreach (var chip in Buttons("Relic_").Concat(Buttons("Debuff_")))
            {
                Enter(chip.gameObject);
                Audit("TIP-01 " + chip.name);
                Exit(chip.gameObject);
            }
            Run.Relics.RemoveAll(Imp109BattleDisplayPlayModeTests.NormalAndBoss.Contains);
            for (int guard = 0; guard < 40 && !(View.Run.Node == 9 && View.Screen == RunScreen.Reward); guard++) Advance();
            yield return null; // 앞의 긴 프레임이 층 이동 표시 시간에 들어가지 않게 한다
            Assert.IsTrue(Session.ConfirmReward(null));
            Redraw();
            yield return null;
            Assert.NotNull(GameObject.Find("FloorMove"));
            Audit("OVL-01 층 이동");
            Report();
        }

        [UnityTest]
        public IEnumerator Scr05_Pop02()
        {
            yield return StartRun();
            foreach (var (name, stop) in new (string, Func<RunViewModel, bool>)[]
            {
                ("일반", v => v.Screen == RunScreen.Reward && v.Run.NodeKind == NodeKind.Battle),
                ("정예", v => v.Screen == RunScreen.Reward && v.Run.NodeKind == NodeKind.Elite),
                ("보스", v => v.Screen == RunScreen.Reward && v.Run.NodeKind == NodeKind.Boss)
            })
            {
                yield return AdvanceTo(stop);
                Audit("SCR-05 보상 " + name);
                yield return Tap(Key.Digit2);
                Audit("SCR-05 보상 " + name + " 선택");
            }
            LongDeck();
            Redraw();
            yield return Tap(Key.D);
            Assert.NotNull(Named("CardsClose"));
            Audit("POP-02 런 덱");
            foreach (var card in Buttons("Card_").Take(5))
            {
                Enter(card.gameObject);
                Audit("TIP-01 " + card.name);
                Exit(card.gameObject);
            }
            Report();
        }

        [UnityTest]
        public IEnumerator Scr06([Values(
            "EVT_DEVIL_PACT", "EVT_BLOOD_ALTAR", "EVT_CURSED_CHEST", "EVT_SOUL_PRISON",
            "EVT_WANDER_MERCHANT", "EVT_FORGOTTEN_SHRINE", "EVT_DARK_WAGER", "EVT_GRAVE_WHISPER")] string id)
        {
            int floor = id == "EVT_DARK_WAGER" ? 2 : id == "EVT_GRAVE_WHISPER" ? 3 : 1;
            yield return StartRun();
            yield return AdvanceTo(v => v.Screen == RunScreen.Map && v.Run.Floor == floor && v.Run.NodeKind == NodeKind.Event);
            Run.NodeEventIds[Run.CurrentNodeId] = id;
            Run.Gold = 50;
            Run.CurrentHp = 40;
            Redraw();
            yield return Press("Node_" + View.Run.Node);
            Audit("SCR-06 " + id);
            yield return Tap(Key.Digit1);
            Audit("SCR-06 " + id + " 선택");
            yield return Tap(Key.Enter);
            Audit("SCR-06 " + id + " 다음 단계");
            for (int guard = 0; guard < 6 && !View.NodeEffectConfirmed; guard++)
            {
                if (View.Screen == RunScreen.Battle) { KillEnemies(); yield return Settle(); Audit("SCR-06 " + id + " 특수 전투 승리"); }
                yield return Tap(Key.Digit1);
                yield return Tap(Key.Enter);
            }
            Audit("SCR-06 " + id + " 결과");
            Report();
        }

        [UnityTest]
        public IEnumerator Scr07_Pop02_Pop03C()
        {
            yield return StartRun();
            yield return AdvanceTo(v => v.Screen == RunScreen.Shop);
            LongDeck();
            Run.Gold = 999;
            Redraw();
            yield return null;
            Audit("SCR-07 상점");
            for (int i = 1; i <= 5; i++)
            {
                yield return Tap(Key.Digit1 + (i - 1));
                Audit("SCR-07 상점 상품 " + i);
            }
            yield return Tap(Key.X);
            Assert.AreEqual((true, "취소", "제거"), (Named("CardsClose").interactable, Label("CardsClose"), Label("CardsAccept")));
            Audit("POP-02 카드 제거");
            // 설명은 카드 칸이 아니라 짧은 상세에 있다. 넘겨야 보이는 줄까지 확인한다.
            var cards = Buttons("Card_");
            foreach (var card in cards)
            {
                Enter(card.gameObject);
                Assert.IsFalse(string.IsNullOrWhiteSpace(Text("TipBody")), card.name + " 설명 없음");
                Exit(card.gameObject);
            }
            cards[0].onClick.Invoke();
            Audit("POP-02 카드 제거 고름");
            Enter(Named(cards[0].name).gameObject);
            Audit("TIP-01 제거 카드");
            yield return Press("CardsClose");
            yield return Press("ShopLeave");
            Assert.NotNull(Named("ConfirmCancel"), "살 수 있는 상품이 남으면 묻는다");
            Audit("POP-03-C 나가기 확인");
            Report();
        }

        static string Text(string name) => UnityEngine.Object.FindObjectsByType<TMP_Text>(FindObjectsSortMode.None).First(t => t.name == name).text;
        static string Label(string button) => Named(button).GetComponentInChildren<TMP_Text>().text;

        [UnityTest]
        public IEnumerator Scr08()
        {
            yield return StartRun();
            yield return AdvanceTo(v => v.Screen == RunScreen.Map && v.Run.NodeKind == NodeKind.Rest);
            Run.CurrentHp = 40;
            Assert.IsTrue(RunPersistentEffects.TryAcquireFloorDebuffFromEvent(Run, SchemaInvariants.CrusadePressureId, "QA", out _, out _));
            Redraw();
            yield return Press("Node_" + View.Run.Node);
            Audit("SCR-08 휴식");
            yield return Tap(Key.Digit2);
            yield return Tap(Key.Enter);
            Audit("SCR-08 휴식 버프");
            yield return Tap(Key.Digit1);
            yield return Tap(Key.Enter);
            Audit("SCR-08 휴식 결과");
            Report();
        }

        [UnityTest]
        public IEnumerator Scr09_Ovl02_Ovl03_Pop03()
        {
            yield return Press("NewRun");
            _files.DelayMilliseconds = 900;
            Named("StartRun").onClick.Invoke();
            yield return null;
            Assert.IsTrue(HasText("저장 중"));
            Audit("OVL-03 저장 중");
            _files.DelayMilliseconds = 0;
            yield return Settle();

            yield return Tap(Key.Escape);
            Audit("POP-03-P 일시정지");
            yield return Press("PauseSettings");
            Audit("POP-03-S 설정");
            yield return Press("SettingsClose");
            yield return Press("OpenForfeit");
            Audit("POP-03-C 포기 확인");
            _files.DelayMilliseconds = 700;
            Named("ConfirmAccept").onClick.Invoke();
            bool settling = false;
            while (Get<bool>("Busy"))
            {
                if (!settling && HasText("정산하는 중")) { settling = true; Audit("OVL-02 정산 중"); }
                yield return null;
            }
            _files.DelayMilliseconds = 0;
            yield return Settle();
            Assert.IsTrue(settling);
            Assert.AreEqual(RunScreen.Result, View.Screen);
            Audit("SCR-09 결과 포기");
            yield return Press("ResultToTitle");
            yield return StartRun();
            yield return AdvanceTo(v => v.Screen == RunScreen.Result);
            Audit("SCR-09 결과 승리");
            Report();
        }

        /// <summary>저장 실패 7지점의 버튼과 차단 사유 전부 (RD-20 §11.2).</summary>
        [UnityTest]
        public IEnumerator Pop01()
        {
            yield return StartRun();
            _files.Fail = true;
            yield return Press("Node_1");
            Audit("POP-01 진입 저장 실패");
            yield return Press("RetrySave");
            Audit("POP-01 재시도 실패");
            _files.Fail = false;
            yield return Press("RetrySave");
            _files.Fail = true;
            KillEnemies();
            yield return Settle();
            Assert.IsTrue(Named("RetrySave") != null && Named("ErrorQuit") == null);
            Audit("POP-01 보상 저장 실패");
            _files.Fail = false;
            yield return Press("RetrySave");
            Close();
            File.WriteAllText(Path.Combine(_dir, OfficialRunCheckpointStore.FileName), "{broken");
            yield return Launch();
            Audit("SCR-01 손상된 저장");
            yield return Press("SaveProblem");
            Audit("POP-01 손상된 저장");
            Report();
        }

        /// <summary>공식 안내 20종을 실제 안내 창 크기로 연다.</summary>
        [UnityTest]
        public IEnumerator Ovl04()
        {
            Close();
            new AppSettingsStore(_dir).Update(s => { s.TutorialOffered = false; s.TutorialEnabled = true; });
            yield return Launch();
            yield return Press("OpenGuides");
            Assert.AreEqual(20, GuideFlow.Ids.Count);
            foreach (string id in GuideFlow.Ids)
            {
                yield return Press("Guide_" + id);
                Audit("OVL-04 다시 보기 " + id);
            }
            yield return Press("GuideListClose");
            yield return Press("NewRun");
            yield return Press("StartRun");
            Audit("OVL-04 최초 제안");
            yield return Press("GuideShow");
            var show = ControllerType.GetMethod("ShowGuide", Hidden);
            foreach (string id in GuideFlow.Ids)
            {
                show.Invoke(_controller, new object[] { id });
                yield return null;
                Audit("OVL-04 안내 " + id);
            }
            Report();
        }
    }

    /// <summary>IMP-099 전투 화면(SCR-04·PNL-02·POP-02)의 가장 붐비는 상태: 개체 10, 손패 10, 함정 3 (RC-UI30).</summary>
    [Category("IMP_099")]
    public sealed class Imp099BattleMatrixPlayModeTests : OfficialBattlePlayModeBase
    {
        readonly List<string> _problems = new List<string>();

        void Audit(string screen) => _problems.AddRange(Imp099ScreenAudit.Run(screen));
        void Report() => Assert.IsTrue(_problems.Count == 0, _problems.Count + "건\n" + string.Join("\n", _problems));

        [SetUp]
        public void Forget() => _problems.Clear();

        static readonly string[] LongHand =
        {
            "RD15_C_NEC_NM12", "RD15_C_NEC_TP03", "RD15_C_G22", "RD15_C_HOL_TP02", "RD15_C_NEC_SK08", "CUR_001", "RD15_C_ELE_SS01", "RD15_C_BEA_TP01", "RD15_C_ELE_SK05", "RD15_C_BEA_NM01"
        };

        /// <summary>아군 4, 적 4, 함정 3, 손패 10을 채운다. 보스전이면 본체와 플레이어까지 개체 10이다.</summary>
        IEnumerator Fill(string encounter, string cls)
        {
            yield return Open(encounter, cls);
            foreach (var card in Ctx.Player.Deck.Hand.ToArray()) Ctx.Player.Deck.DiscardFromHand(card);
            for (int i = 0; i < 4; i++) Assert.IsTrue(Session.TryPlay(Session.BeginCard(Give("RD15_C_" + cls + "_NM01", 9100 + i).InstanceId)));
            foreach (string trap in new[] { "RD15_C_COM_TR01", "RD15_C_COM_TR02", "RD15_C_COM_TR04" })
                Assert.IsTrue(Session.TryPlay(Session.BeginCard(Give(trap, 9200 + trap[14]).InstanceId)), trap);
            var runtime = typeof(BattleContext).GetProperty("OfficialCombat", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public).GetValue(Ctx);
            var create = runtime.GetType().GetMethod("CreateEnemy", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            string minion = Ctx.Enemies.First(e => !e.IsBoss).DataId;
            for (int guard = 0; guard < 4 && Snap.Enemies.Count(e => e.Occupied) < 4; guard++)
                Assert.IsTrue(Ctx.TrySummonEnemy(Ctx.Enemies.First(), (RuntimeEnemy)create.Invoke(runtime, new object[] { minion })));
            for (int i = 0; i < LongHand.Length; i++) Give(LongHand[i], 9300 + i, i < 5 ? 9 : 1);
            Redraw();
            yield return null;
            Assert.AreEqual((4, 4, 3, 10), (Snap.Allies.Count(a => a.Occupied), Snap.Enemies.Count(e => e.Occupied), Ctx.Traps.Installed.Count, Snap.Hand.Length));
        }

        [UnityTest]
        public IEnumerator Scr04_FullBossBoard([Values("ENC.F1.B1", "ENC.F2.B1", "ENC.F3.B1", "ENC.F4.B1", "ENC.F5.B1")] string encounter)
        {
            yield return Fill(encounter, "BEA");
            Assert.IsTrue(Snap.BossBattle && !Exists("Reserve"));
            // 두 자리 능력치와 상태가 함께 있어도 칸 안에 있어야 한다.
            foreach (var unit in Ctx.Allies.Concat(Ctx.Enemies.Cast<RuntimeUnit>()).ToArray())
            {
                unit.Statuses.Apply(StatusType.Burn, 3, Ctx);
                unit.Statuses.Apply(StatusType.Shield, 12, Ctx);
            }
            Redraw();
            yield return null;
            Audit("SCR-04 " + encounter + " 최대 배치");
            Report();
        }

        [UnityTest]
        public IEnumerator Scr04_FullNormalBoard_Zoom_Detail_Log()
        {
            yield return Fill("ENC.F2.N3", "NEC");
            Assert.IsTrue(Exists("Reserve"));
            Audit("SCR-04 일반전 최대 배치");
            // 두 줄로 나뉜 능력치도 DEF 값까지 보인다. 나머지 설명만 말줄임이다.
            foreach (int i in new[] { 2, 4, 8 }) StringAssert.IsMatch(@"DEF \d", TextOf("Card_" + i), LongHand[i - 1]);
            for (int i = 1; i <= 10; i++)
            {
                var card = Rect("Card_" + i).gameObject;
                ExecuteEvents.ExecuteHierarchy(card, new PointerEventData(EventSystem.current), ExecuteEvents.pointerEnterHandler);
                Assert.IsTrue(Exists("HandZoom"));
                Audit("SCR-04 손패 확대 " + LongHand[i - 1]);
                ExecuteEvents.ExecuteHierarchy(card, new PointerEventData(EventSystem.current), ExecuteEvents.pointerExitHandler);
                yield return null;
            }
            foreach (string name in new[] { "Card_1", "Card_2", "Ally_1", "Enemy_1", "Trap_1" })
            {
                yield return Click(name, PointerEventData.InputButton.Right);
                Audit("TIP-01 전투 상세 " + name);
                yield return Tap(Key.Escape);
            }
            foreach (string pile in new[] { "Pile_덱", "Pile_버림", "Pile_소멸" })
            {
                yield return Click(pile);
                Audit("POP-02 " + pile);
                yield return Tap(Key.Escape);
            }
            yield return Tap(Key.L);
            Assert.IsTrue(Exists("BattleLog"));
            Audit("PNL-02 전투 기록");
            Report();
        }

        /// <summary>목록에서 고르는 카드와 전장에서 재료를 고르는 카드. 줄마다 능력치가 있다.</summary>
        [UnityTest]
        public IEnumerator Scr04_Pickers()
        {
            yield return OpenWith("ELE", "RD15_C_ELE_NM10", "RD15_C_ELE_NM09");
            yield return Pick("RD15_C_ELE_GK04");
            Assert.IsTrue(Exists("CardChoice_FUS.ELE.01"));
            Audit("SCR-04 융합 레시피");
            yield return Click("CardChoice_FUS.ELE.01");
            yield return Click("Ally_1");
            yield return Click("Ally_2");
            StringAssert.Contains("적을 고르세요", TextOf("GuideLine"));
            Audit("SCR-04 융합 대상");

            CloseBattle();
            yield return OpenWith("ELE", "RD15_C_ELE_SM01");
            yield return Pick("RD15_C_ELE_SS01");
            yield return Click("Ally_1");
            Assert.IsTrue(Exists("CardChoice_Water"));
            Audit("SCR-04 원소");

            CloseBattle();
            yield return OpenWith("HOL", "RD15_C_HOL_NM01", "RD15_C_HOL_NM01");
            var dead = Ctx.Allies[0];
            Ctx.ExecuteJudgment(new JudgmentInputRecord("Kill"), c => c.Queue.EnqueueMain(new DamageGroupAction(new[] { new DamageGroupHit
                { Source = c.Player, Target = dead, BaseDamage = 999, Multiplier = 1, IgnoreDefense = true, IgnoreShield = true, EventSource = BattleEventSource.Skill } })));
            Redraw();
            yield return null;
            yield return Pick("RD15_C_HOL_RK01");
            Assert.IsTrue(Exists("CardChoice_" + dead.SourceCard.InstanceId));
            Audit("SCR-04 부활");

            CloseBattle();
            yield return OpenWith("NEC", "RD15_C_NEC_NM01", "RD15_C_NEC_NM01");
            yield return Pick("RD15_C_NEC_GK01");
            StringAssert.Contains("희생할 아군", TextOf("GuideLine"));
            Audit("SCR-04 희생 대상");
            Report();
        }

        /// <summary>고른 카드·아군과 가리킨 칸. 바탕이 밝아져도, 색약 모드여도 글자가 읽힌다.</summary>
        [UnityTest]
        public IEnumerator Scr04_Highlights([Values] AppColorMode mode)
        {
            var palette = Type.GetType("DarkLegion.UI.UiPalette, Assembly-CSharp").GetProperty("Mode", BindingFlags.NonPublic | BindingFlags.Static);
            palette.SetValue(null, mode);
            try
            {
                yield return OpenWith("NEC", "RD15_C_NEC_NM01", "RD15_C_NEC_NM01");
                Give("RD15_C_G07", 9005);
                Give("RD15_C_NEC_SM01", 9006);
                Give("RD15_C_NEC_TP03", 9008); // HP 두 자리와 DEF
                Give("RD15_C_NEC_NM15", 9009); // HP 한 자리와 DEF
                yield return Pick("RD15_C_G22");
                Assert.AreEqual(CardInputStep.HandCard, Field<CardInputFlow>("_flow").Step);
                Audit("SCR-04 손패 고르기 " + mode);

                CloseBattle();
                yield return OpenWith("NEC", "RD15_C_NEC_NM01");
                yield return Pick("RD15_C_NEC_NM01");
                Assert.AreEqual(9001, Field<int>("_selectedCard"));
                Audit("SCR-04 소환 자리 " + mode);

                CloseBattle();
                yield return OpenWith("NEC", "RD15_C_NEC_NM01");
                Ctx.Allies[0].SpawnRound = 0;
                Redraw();
                yield return null;
                yield return Click("Ally_1");
                Assert.IsNotNull(Field<string>("_selectedAlly"));
                Audit("SCR-04 공격 대상 " + mode);

                // 가장 긴 까닭("이 카드의 조건에 맞지 않는 아군입니다")이 아군 칸에 뜬다.
                CloseBattle();
                yield return OpenWith("NEC", "RD15_C_NEC_SM01", "RD15_C_NEC_SM01");
                var mark = Session.BeginCard(Give("RD15_C_NEC_SS01", 9007).InstanceId);
                Assert.IsTrue(mark.Pick(mark.Options().First(o => o.Valid).Key));
                Assert.IsTrue(Session.TryPlay(mark));
                yield return Pick("RD15_C_NEC_SS01");
                Assert.AreEqual(1, Field<CardInputFlow>("_flow").Options().Count(o => !o.Valid));
                Audit("SCR-04 아군 대상 " + mode);
                Report();
            }
            finally { palette.SetValue(null, AppColorMode.Off); }
        }

        IEnumerator OpenWith(string cls, params string[] allies)
        {
            yield return Open("ENC.F1.N3", cls);
            for (int i = 0; i < allies.Length; i++)
            {
                var flow = Session.BeginCard(Give(allies[i], 9100 + i).InstanceId);
                while (!flow.Ready) Assert.IsTrue(flow.Pick(flow.Options().First(o => o.Valid).Key));
                Assert.IsTrue(Session.TryPlay(flow), allies[i]);
            }
            Redraw();
            yield return null;
        }

        IEnumerator Pick(string cardId, int id = 9001)
        {
            Give(cardId, id);
            yield return null;
            yield return Click("Card_" + (Array.FindIndex(Snap.Hand, c => c.InstanceId == id) + 1));
        }
    }
}
