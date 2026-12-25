using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-109 (BALANCE-IMPLEMENTATION-01): TOP-C2-Impl-1 전투당 1회 직접 사용 제한 및 UI·문구·전투 로그 계약 테스트.
    /// 커버리지: TP-08~13, TP-16, TP-20(희생 실패 분리), TP-26.
    /// </summary>
    [Category("IMP_109")]
    public sealed class Imp109TopDirectUseAndUiContractTests
    {
        private static OfficialProductCatalog _catalog;
        private static string _repoRoot;

        [OneTimeSetUp]
        public void Init()
        {
            if (_catalog != null) return;
            var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "DarkLegion", "OfficialCatalog")))
                dir = dir.Parent;
            Assert.IsNotNull(dir, "저장소 루트를 찾을 수 없습니다.");
            _repoRoot = dir.FullName;
            _catalog = OfficialProductCatalog.LoadRequired(Path.Combine(_repoRoot, "DarkLegion", "OfficialCatalog"));
        }

        private static RunStartProfile AllUnlockedProfile()
        {
            var meta = MetaSaveDTO.New();
            foreach (var c in new[] { "NEC", "ELE", "BEA", "HOL" })
                if (!meta.UnlockedClasses.Contains(c)) meta.UnlockedClasses.Add(c);
            return RunStartProfile.FromMeta(meta);
        }

        private static BattleScreenSession OpenSession(string cls, string enc = "ENC.F1.N3", int seed = 300)
        {
            var start = _catalog.TryStartOfficialRun("TOP-" + Guid.NewGuid().ToString("N"), 6000 + seed, cls, AllUnlockedProfile());
            Assert.IsTrue(start.Started);
            var ctx = RunBattle.StartOfficial(start.Run, _catalog, enc, seed);
            var s = BattleScreenSession.Open(start.Run, ctx);
            s.Context.Player.CurrentCrystal = 9;
            return s;
        }

        private static RuntimeCard GiveHand(BattleContext ctx, string cardId)
        {
            var c = ctx.Cards.Get(cardId).CreateCard(ctx.Player.Deck.NextInstanceId(), false);
            Assert.IsTrue(ctx.Player.Deck.AddToHand(c), cardId);
            return c;
        }

        private static void KillUnit(BattleContext ctx, RuntimeUnit unit)
        {
            ctx.ExecuteJudgment(new JudgmentInputRecord("Kill", ctx.Player.EntityId, unit.EntityId, null), b =>
            {
                b.Queue.EnqueueMain(new DamageAction
                {
                    Source = b.Enemies[0],
                    Target = unit,
                    BaseDamage = 999,
                    IsDirectAttack = true,
                    IgnoreDefense = true,
                    IgnoreShield = true
                });
            }, JudgmentInputKind.System);
        }

        // =====================================================================
        // TP-08 & TP-26: POOL.TOP.* 판정 전용 (_TP 문자열 판정 금지)
        // =====================================================================

        [Test]
        public void TP08_TP26_TopDetectionUsesPoolTopOnly_NotUnderscoreTpString()
        {
            var topIds = new[]
            {
                "RD15_C_NEC_TP01", "RD15_C_NEC_TP02", "RD15_C_NEC_TP03",
                "RD15_C_ELE_TP01", "RD15_C_ELE_TP02", "RD15_C_ELE_TP03",
                "RD15_C_BEA_TP01", "RD15_C_BEA_TP02", "RD15_C_BEA_TP03",
                "RD15_C_HOL_TP01", "RD15_C_HOL_TP02", "RD15_C_HOL_TP03",
            };
            Assert.AreEqual(12, _catalog.TopCardIds.Count);
            CollectionAssert.AreEquivalent(topIds, _catalog.TopCardIds);

            var s = OpenSession("NEC", seed: 301);
            var ctx = s.Context;
            foreach (var row in _catalog.Raw.Schema.RowsOf(SchemaTableNames.CardDef))
            {
                string id = row.Str("id");
                bool expectTop = topIds.Contains(id);
                Assert.AreEqual(expectTop, ctx.IsTopCard(id), id);
            }

            // POOL.TOP.*에 없지만 ID에 "_TP"가 들어간 시험용 카드는 TOP 제한을 받지 않는다
            const string fakeTp = "SYN_FAKE_TP99";
            ctx.Cards.Add(new CardDefinition { Id = fakeTp, Class = "NEC", Type = CardType.Monster, Cost = 1, Hp = 5, Atk = 2 });
            var c = ctx.Cards.Get(fakeTp).CreateCard(ctx.Player.Deck.NextInstanceId(), false);
            Assert.IsFalse(ctx.IsTopCard(c), "ID 문자열 _TP로 TOP 판정 금지");
            Assert.IsTrue(ctx.Player.Deck.AddToHand(c));
            Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(ctx, new CardPlay { Card = c, Position = SlotPosition.Front }));
            Assert.IsFalse(c.TopDirectUsedInBattle, "비TOP _TP 카드는 사용 완료 플래그 미설정");
        }

        // =====================================================================
        // TP-08: 최초 1회 성공, 실패·취소 미소비, 동일 개체 재사용 차단, 2장 독립
        // =====================================================================

        [Test]
        public void TP08_SingleDirectUsePerInstance_FailurePreserves_TwoInstancesIndependent()
        {
            var s = OpenSession("HOL", seed: 302);
            var ctx = s.Context;
            var top1 = GiveHand(ctx, "RD15_C_HOL_TP03");
            var top2 = GiveHand(ctx, "RD15_C_HOL_TP03");

            // 크리스탈 부족 실패 -> 미소비
            ctx.Player.CurrentCrystal = 1;
            Assert.AreEqual(PlayResult.NotEnoughCrystal, CardPlayer.Play(ctx, new CardPlay { Card = top1, Position = SlotPosition.Front }));
            Assert.IsFalse(top1.TopDirectUsedInBattle);

            // 최초 직접 사용 성공 -> top1만 사용 완료
            ctx.Player.CurrentCrystal = 9;
            Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(ctx, new CardPlay { Card = top1, Position = SlotPosition.Front }));
            Assert.IsTrue(top1.TopDirectUsedInBattle);
            Assert.IsFalse(top2.TopDirectUsedInBattle);

            // 다른 개체(top2)는 독립적으로 1회 사용 가능
            Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(ctx, new CardPlay { Card = top2, Position = SlotPosition.Middle }));
            Assert.IsTrue(top2.TopDirectUsedInBattle);

            // top1 사망 후 강제로 손패에 되돌려도 재사용 차단 (TopAlreadyUsed, 비용 미소모)
            var m1 = ctx.Allies.Single(a => a.SourceCard == top1);
            KillUnit(ctx, m1);
            Assert.AreEqual(CardZone.DiscardPile, top1.Zone);
            Assert.IsTrue(ctx.Player.Deck.AddToHand(top1));
            int beforeCrystal = ctx.Player.CurrentCrystal;
            Assert.AreEqual(PlayResult.TopAlreadyUsed, CardPlayer.Play(ctx, new CardPlay { Card = top1, Position = SlotPosition.Front }));
            Assert.AreEqual(beforeCrystal, ctx.Player.CurrentCrystal, "차단 시 비용 미소모");
        }

        // =====================================================================
        // TP-08 & TP-20 (D-117): 비용 지불 후 희생 부족 소환 실패 -> TOP 사용 완료 / 왕관 미소비
        // =====================================================================

        [Test]
        public void TP08_TP20_PaidSacrificeFailure_MarksTopUsed_AndPreservesCrownDiscount()
        {
            var s = OpenSession("NEC", seed: 303);
            var ctx = s.Context;

            // 1) 먼저 아군 사망으로 망자의 왕관 할인 예약 활성화
            var victim = ctx.Cards.Get("RD15_C_NEC_SM01").CreateCard(ctx.Player.Deck.NextInstanceId(), false);
            var vMon = MonsterFactory.FromCard(ctx, ctx.Cards.Get("RD15_C_NEC_SM01"), victim);
            Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(vMon, SlotPosition.Front, ctx));
            ctx.Queue.Process();
            KillUnit(ctx, vMon);
            Assert.IsTrue(ctx.OfficialRelics.S01DiscountReserved);

            // 2) 필수 희생 2 유료 TOP 몬스터 fixture: 아군 1기만 살아 있어 희생 부족으로 소환 실패 유도
            //    실행 시점에 희생 대상이 중간에 죽는 상황을 만들기 위해, 아군 2기 중 1기를 사전 선택 후
            //    PlayResult.Ok(비용 지불 확정)가 되는 필수 희생 1 몬스터의 소환 실패 경로를 검증한다.
            const string topSacId = "RD15_C_NEC_TP01"; // 실제 POOL.TOP.NEC 소속 TOP 카드
            // 아군 1기 배치 후 필수 희생 1의 테스트용 TOP 카드로 등록
            var a1 = MonsterFactory.FromCard(ctx, ctx.Cards.Get("RD15_C_NEC_SM01"),
                ctx.Cards.Get("RD15_C_NEC_SM01").CreateCard(ctx.Player.Deck.NextInstanceId(), false));
            Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(a1, SlotPosition.Front, ctx));
            ctx.Queue.Process();
            // TOP 카드 정의를 필수 희생 1로 임시 교체 (비용 3 -> 왕관 할인 2 지불, 희생 대상이 CannotBeSacrificed라 희생 실패 -> 소환 실패)
            var origDef = ctx.Cards.Get(topSacId);
            ctx.Cards.Add(new CardDefinition
            {
                Id = topSacId,
                Class = "NEC",
                Type = CardType.Monster,
                Cost = 3,
                Hp = origDef.Hp,
                Atk = origDef.Atk,
                Def = origDef.Def,
                SacrificeMin = 1,
                SacrificeMax = 1
            });
            var topCard = GiveHand(ctx, topSacId);
            Assert.AreEqual(2, CardPlayer.ResolveCost(ctx, topCard), "왕관 할인 적용 비용 2");
            // Validate는 통과하지만 희생 실행 시 실패하도록 대상 플래그를 실행 직전(BeforeSacrifice)에 막는 대신,
            // 사전 선택한 대상이 이미 사망하여 희생 실패하도록 두 번 지정? 아니, CardPlay.Validate가 생존 확인하므로
            // 첫 번째 희생 시 두 번째 희생 대상이 연쇄 사망(또는 CannotBeSacrificed)하는 Trigger를 붙인다!
            var a2 = MonsterFactory.FromCard(ctx, ctx.Cards.Get("RD15_C_NEC_SM01"),
                ctx.Cards.Get("RD15_C_NEC_SM01").CreateCard(ctx.Player.Deck.NextInstanceId(), false));
            Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(a2, SlotPosition.Middle, ctx));
            ctx.Queue.Process();
            // 필수 희생 2 카드: a1이 희생되면 a2도 즉시 죽어 실제 희생 1 < 최소 2 -> 소환 실패!
            try
            {
                ctx.Cards.Add(new CardDefinition
                {
                    Id = topSacId,
                    Class = "NEC",
                    Type = CardType.Monster,
                    Cost = 3,
                    Hp = origDef.Hp,
                    Atk = origDef.Atk,
                    Def = origDef.Def,
                    SacrificeMin = 2,
                    SacrificeMax = 2
                });
                ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Other, a2, (b, info) =>
                    info.Subject == a1 && !a2.IsDead
                        ? new DamageAction { Target = a2, BaseDamage = 999, IgnoreDefense = true, IgnoreShield = true }
                        : null);

                ctx.Player.CurrentCrystal = 5;
                var res = CardPlayer.Play(ctx, new CardPlay
                {
                    Card = topCard,
                    Position = SlotPosition.Back,
                    Sacrifices = new[] { a1, a2 }
                });
                Assert.AreEqual(PlayResult.Ok, res, "비용 지불 및 PlayResult.Ok 확정");
                Assert.AreEqual(3, ctx.Player.CurrentCrystal, "할인 비용 2 지불 완료(미환불)");
                Assert.IsFalse(ctx.Allies.Any(a => a.SourceCard == topCard), "희생 부족으로 소환 배치 실패");
                Assert.IsTrue(topCard.TopDirectUsedInBattle, "D-117: PlayResult.Ok 시점에 TOP 사용 기록 확정");
                Assert.IsTrue(ctx.OfficialRelics.S01DiscountReserved && !ctx.OfficialRelics.S01Used,
                    "D-117: 소환 배치 실패 시 왕관 할인 미소비 보존");
            }
            finally
            {
                ctx.Cards.Add(origDef);
            }
        }

        // =====================================================================
        // TP-09 & TP-10: 재드로우 제외 + RNG 동일성 + MoveToHand 회수 제외
        // =====================================================================

        [Test]
        public void TP09_TP10_RecycleExcludesUsedTop_RngPreservedWithoutUsedTop_RecallExcludesUsedTop()
        {
            // 1) 사용 완료 TOP이 없는 경우 셔플 순서·RNG 소비가 기존과 완전히 동일
            var rngA = new BattleRandom(9001);
            var rngB = new BattleRandom(9001);
            var deckA = new RuntimeDeck(Array.Empty<RuntimeCard>(), rngA, shuffle: false);
            var deckB = new RuntimeDeck(Array.Empty<RuntimeCard>(), rngB, shuffle: false);
            for (int i = 1; i <= 5; i++)
            {
                var ca = new RuntimeCard(i, "RD15_C_COM_SS01", 1);
                var cb = new RuntimeCard(i, "RD15_C_COM_SS01", 1);
                deckA.PlaceOnTop(new[] { ca }); deckA.AddToHand(ca); deckA.DiscardFromHand(ca);
                deckB.PlaceOnTop(new[] { cb }); deckB.AddToHand(cb); deckB.DiscardFromHand(cb);
            }
            var drawnA = deckA.Draw(5);
            var drawnB = deckB.Draw(5);
            CollectionAssert.AreEqual(drawnA.Select(c => c.InstanceId).ToArray(), drawnB.Select(c => c.InstanceId).ToArray());
            Assert.AreEqual(rngA.ConsumedCount, rngB.ConsumedCount);

            // 2) 사용 완료 TOP은 버린 더미에 남고 재드로우에서 제외
            var s = OpenSession("NEC", seed: 309);
            var ctx = s.Context;
            var top = GiveHand(ctx, "RD15_C_NEC_TP01");
            Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(ctx, new CardPlay { Card = top, Position = SlotPosition.Front }));
            KillUnit(ctx, ctx.Allies.Single(a => a.SourceCard == top));
            Assert.AreEqual(CardZone.DiscardPile, top.Zone);
            // 드로우 더미 비우고 일반 카드 1장만 버림 더미에 둠
            while (ctx.Player.Deck.DrawPile.Count > 0)
            {
                var d = ctx.Player.Deck.DrawPile[0];
                ctx.Player.Deck.AddToHand(d);
                if (d.Zone == CardZone.Hand) ctx.Player.Deck.DiscardFromHand(d);
            }
            var normal = ctx.Player.Deck.DiscardPile.First(c => !c.TopDirectUsedInBattle);
            // 모든 비TOP 카드가 뽑히고 사용 완료 TOP만 버린 더미에 남아야 함
            int nonTopInDiscard = ctx.Player.Deck.DiscardPile.Count(c => !c.TopDirectUsedInBattle);
            while (ctx.Player.Deck.Hand.Count > 0) ctx.Player.Deck.ExhaustFromHand(ctx.Player.Deck.Hand[0]);
            ctx.Player.Deck.Draw(nonTopInDiscard + 5);
            Assert.AreEqual(CardZone.DiscardPile, top.Zone, "사용 완료 TOP은 버린 더미에 남고 재드로우 제외");
            Assert.IsFalse(ctx.Player.Deck.Hand.Contains(top));
            Assert.IsNotNull(normal);

            // 3) TP-10: 새벽의 이장(NEC_SK07) 및 야생의 집결(BEA_GK08) 회수 후보에서 사용 완료 TOP 제외
            var sk07 = GiveHand(ctx, "RD15_C_NEC_SK07");
            var candidatesNec = ctx.Player.Deck.DiscardPile.Where(c => CardPlayer.Check(ctx, new CardPlay { Card = sk07, ChosenCard = c }) == PlayResult.Ok).ToArray();
            Assert.IsFalse(candidatesNec.Contains(top), "새벽의 이장 후보에서 사용 완료 TOP 제외");

            var sBea = OpenSession("BEA", seed: 310);
            var topBea = GiveHand(sBea.Context, "RD15_C_BEA_TP03");
            Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(sBea.Context, new CardPlay { Card = topBea, Position = SlotPosition.Front }));
            KillUnit(sBea.Context, sBea.Context.Allies.Single(a => a.SourceCard == topBea));
            var gk08 = GiveHand(sBea.Context, "RD15_C_BEA_GK08");
            Assert.AreEqual(PlayResult.InvalidTarget, CardPlayer.Check(sBea.Context, new CardPlay { Card = gk08, ChosenCard = topBea }),
                "야생의 집결 후보에서 사용 완료 TOP 제외");
        }

        // =====================================================================
        // TP-11, TP-12, TP-13: 정상 부활(다회 포함), 희생·진화 정합, 전투 종료/재시작 초기화
        // =====================================================================

        [Test]
        public void TP11_TP12_TP13_RevivePreserved_SacrificePreserved_BattleResetClearsAll()
        {
            // TP-11: 사용 완료 TOP 정상 DeathMark 및 2회 연속 부활 허용
            var s = OpenSession("HOL", seed: 311);
            var ctx = s.Context;
            var top = GiveHand(ctx, "RD15_C_HOL_TP03");
            Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(ctx, new CardPlay { Card = top, Position = SlotPosition.Front }));
            Assert.IsTrue(top.TopDirectUsedInBattle);
            KillUnit(ctx, ctx.Allies.Single(a => a.SourceCard == top));
            Assert.IsNotNull(top.DeathMark, "정상 DeathMark 부여");
            Assert.AreEqual(CardZone.DiscardPile, top.Zone);

            // 1차 부활 성공
            var rk01 = GiveHand(ctx, "RD15_C_HOL_RK01");
            Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(ctx, new CardPlay { Card = rk01, ReviveTargets = new[] { top } }));
            var revived1 = ctx.Allies.Single(a => a.SourceCard == top);
            Assert.IsTrue(top.TopDirectUsedInBattle, "부활 후에도 직접 사용 기록 유지");

            // 다시 사망 후 2차 부활 성공
            KillUnit(ctx, revived1);
            var rk03 = GiveHand(ctx, "RD15_C_HOL_RK03");
            Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(ctx, new CardPlay { Card = rk03, ReviveTargets = new[] { top } }));
            Assert.IsTrue(ctx.Allies.Any(a => a.SourceCard == top), "2차 부활 정상 허용");

            // TP-12: NEC 사용 완료 TOP 희생 정상 동작
            var sNec = OpenSession("NEC", seed: 312);
            var topNec = GiveHand(sNec.Context, "RD15_C_NEC_TP01");
            Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(sNec.Context, new CardPlay { Card = topNec, Position = SlotPosition.Front }));
            var necMon = sNec.Context.Allies.Single(a => a.SourceCard == topNec);
            var sacSkill = GiveHand(sNec.Context, "RD15_C_NEC_GK01");
            Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(sNec.Context, new CardPlay { Card = sacSkill, Target = necMon, Sacrifices = new[] { necMon } }));
            Assert.IsTrue(necMon.IsDead);
            Assert.IsNotNull(topNec.DeathMark);
            Assert.IsTrue(topNec.TopDirectUsedInBattle);

            // TP-13: 다음 전투 시작 시 TOP 기록·유물 한도·예약 전부 0으로 초기화
            var start = _catalog.TryStartOfficialRun("RUN-TP13", 3130L, "ELE", AllUnlockedProfile());
            start.Run.Deck.Add(new RunCard { InstanceId = 999, CardId = "RD15_C_ELE_TP03", Upgraded = false });
            var b1 = RunBattle.StartOfficial(start.Run, _catalog, "ENC.F1.N1", 3131);
            b1.StartPlayerTurn();
            b1.Player.CurrentCrystal = 9;
            var b1Top = b1.Player.Deck.DrawPile.Concat(b1.Player.Deck.Hand).First(c => c.CardId == "RD15_C_ELE_TP03");
            if (b1Top.Zone != CardZone.Hand) b1.Player.Deck.AddToHand(b1Top);
            Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(b1, new CardPlay { Card = b1Top, Position = SlotPosition.Front }));
            b1.Player.NextTurnCrystal = 1;
            Assert.IsTrue(b1Top.TopDirectUsedInBattle);

            // 2번째 전투
            var b2 = RunBattle.StartOfficial(start.Run, _catalog, "ENC.F1.N2", 3132);
            b2.StartPlayerTurn();
            Assert.AreEqual(3, b2.Player.CurrentCrystal, "다음 전투 첫 턴 크리스탈 3");
            Assert.AreEqual(0, b2.Player.NextTurnCrystal);
            var b2Top = b2.Player.Deck.DrawPile.Concat(b2.Player.Deck.Hand).First(c => c.CardId == "RD15_C_ELE_TP03");
            Assert.IsFalse(b2Top.TopDirectUsedInBattle, "다음 전투에서 TOP 사용 기록 초기화");
            Assert.IsFalse(b2.OfficialRelics.IsUsed(RelicIds.StarterCore), "다음 전투에서 시작 유물 한도 초기화");
        }

        // =====================================================================
        // TP-16 & TP-26: 화면 스냅샷·TOP 문구 3종·OfficialText 679키·[MISSING] 0건
        // =====================================================================

        [Test]
        public void TP16_TP26_UiSnapshotTopKeys_RelicHud_OfficialText679_NoMissing()
        {
            // 1) OfficialText 679키(기존 668 + D-120의 화면 문구 11) 및 TOP 카드 설명 12개에 "(부활 가능)" 미포함 확인
            string textPath = Path.Combine(_repoRoot, "DarkLegion", "OfficialText", "official_text_ko.json");
            var texts = OfficialTextCatalog.Parse(File.ReadAllText(textPath));
            Assert.AreEqual(679, texts.Keys.Count, "OfficialText 679키");
            Assert.IsEmpty(texts.Errors);
            foreach (var key in new[] { "ui.card.top_used_revivable", "ui.card.top_used_non_revivable", "ui.card.top_already_used",
                "relic.RD17-S01.desc", "relic.RD17-S02.desc", "relic.RD17-S03.desc", "relic.RD17-S04.desc" })
            {
                Assert.IsTrue(texts.TryGetTemplate(key, out string val), key);
                Assert.IsFalse(val.Contains("[MISSING]"), key);
            }
            foreach (var (key, ko) in new[]
            {
                ("ui.battle.crystal_reserved", "(+예약{amount})"), ("ui.card.discount", "(할인 -{amount})"),
                ("ui.relic.starter", "시작 유물"), ("ui.relic.normal", "일반 유물"), ("ui.relic.boss", "보스 유물"),
                ("ui.relic.starter_tag", "[시작]"), ("ui.relic.starter_locked", "판매·제거 불가"),
                ("log.relic.RD17-S01", "{relic} 사용 · 소환 비용 {amount}"), ("log.relic.RD17-S02", "{relic} 사용 · 다음 턴 크리스탈 {amount}"),
                ("log.relic.RD17-S03", "{relic} 사용 · 뽑은 카드 비용 {amount}"), ("log.relic.RD17-S04", "{relic} 사용 · 회복과 보호막 합계 {amount}"),
            })
            {
                Assert.IsTrue(texts.TryGetTemplate(key, out string val), key);
                Assert.AreEqual(ko, val, key);
            }
            foreach (var tid in _catalog.TopCardIds)
            {
                Assert.IsTrue(texts.TryGetTemplate($"card.{tid}.desc", out string desc), tid);
                Assert.IsFalse(desc.Contains("(부활 가능)"), tid + " 정적 설명에 (부활 가능) 금지");
                Assert.IsTrue(desc.Contains("전투당 손패에서 1회 직접 사용"), tid);
            }

            // 2) HOL(부활 가능) vs NEC(부활 불가) 버린 더미 TOP 표시 키 구분 + 손패 차단 사유 키
            var sHol = OpenSession("HOL", seed: 316);
            var topHol = GiveHand(sHol.Context, "RD15_C_HOL_TP03");
            Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(sHol.Context, new CardPlay { Card = topHol, Position = SlotPosition.Front }));
            KillUnit(sHol.Context, sHol.Context.Allies.Single(a => a.SourceCard == topHol));
            var snapHol = sHol.Capture();
            var discardHol = snapHol.DiscardPileEntries.Single(c => c.InstanceId == topHol.InstanceId);
            Assert.IsTrue(discardHol.TopDirectUsed && discardHol.Revivable);
            Assert.AreEqual("ui.card.top_used_revivable", discardHol.TopStatusTextKey);

            // 손패에 있을 때 차단 사유 키는 ui.card.top_already_used (표시 키와 분리)
            Assert.IsTrue(sHol.Context.Player.Deck.AddToHand(topHol));
            var snapBlocked = sHol.Capture();
            var handHol = snapBlocked.Hand.Single(c => c.InstanceId == topHol.InstanceId);
            Assert.IsFalse(handHol.Playable);
            Assert.AreEqual("ui.card.top_already_used", handHol.BlockedReasonKey);
            Assert.AreEqual(handHol.BlockedReasonKey, handHol.BlockedReason, "사유 문장은 코드에 두지 않는다");

            // NEC(부활 불가 클래스): ui.card.top_used_non_revivable
            var sNec = OpenSession("NEC", seed: 317);
            var topNec = GiveHand(sNec.Context, "RD15_C_NEC_TP01");
            Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(sNec.Context, new CardPlay { Card = topNec, Position = SlotPosition.Front }));
            KillUnit(sNec.Context, sNec.Context.Allies.Single(a => a.SourceCard == topNec));
            var snapNec = sNec.Capture();
            var discardNec = snapNec.DiscardPileEntries.Single(c => c.InstanceId == topNec.InstanceId);
            Assert.IsTrue(discardNec.TopDirectUsed && !discardNec.Revivable);
            Assert.AreEqual("ui.card.top_used_non_revivable", discardNec.TopStatusTextKey);

            // 3) ELE NextTurnCrystal 및 유물 HUD 표시 확인
            var sEle = OpenSession("ELE", seed: 318);
            var elem = GiveHand(sEle.Context, "RD15_C_ELE_SM01");
            Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(sEle.Context, new CardPlay { Card = elem, Position = SlotPosition.Front }));
            var imbue = GiveHand(sEle.Context, "RD15_C_ELE_SS01");
            Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(sEle.Context, new CardPlay { Card = imbue, Target = sEle.Context.Allies[0], Element = ElementKind.Fire }));
            var snapEle = sEle.Capture();
            Assert.AreEqual(1, snapEle.NextTurnCrystal);
            Assert.IsTrue(snapEle.Relics.Any(r => r.RelicId == RelicIds.StarterCore && r.Used));

            // 4) NEC 망자의 왕관 할인 비용 표시 (Cost < BaseCost)
            var snapNecDisc = sNec.Capture();
            Assert.IsTrue(snapNecDisc.Relics.Any(r => r.RelicId == RelicIds.StarterCrown));
            var cheap = GiveHand(sNec.Context, "RD15_C_NEC_NM03");
            var handCheap = sNec.Capture().Hand.Single(c => c.InstanceId == cheap.InstanceId);
            Assert.AreEqual(2, handCheap.BaseCost);
            Assert.AreEqual(1, handCheap.Cost);
            Assert.IsTrue(handCheap.IsDiscounted);
        }

        private static UiDisplayText LogDisplay()
        {
            var existing = GameData.FromJson(Directory.GetFiles(Path.Combine(_repoRoot, "DarkLegion", "DesignData"), "*.json")
                .ToDictionary(Path.GetFileNameWithoutExtension, File.ReadAllText));
            var texts = OfficialTextCatalog.Parse(File.ReadAllText(Path.Combine(_repoRoot, "DarkLegion", OfficialTextCatalog.RelativePath)));
            return new UiDisplayText(_catalog.Raw.Schema, existing, message => Assert.Fail(message), texts);
        }

        [Test]
        public void TP16_StarterEffectAppearsOnceInBattleLog()
        {
            var s = OpenSession("ELE", seed: 318);
            var ctx = s.Context;
            var display = LogDisplay();
            for (int i = 0; i < 2; i++)
            {
                var elem = GiveHand(ctx, "RD15_C_ELE_SM01");
                Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(ctx, new CardPlay { Card = elem, Position = i == 0 ? SlotPosition.Front : SlotPosition.Middle }));
                var imbue = GiveHand(ctx, "RD15_C_ELE_SS01");
                Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(ctx, new CardPlay { Card = imbue, Target = ctx.Allies[i], Element = ElementKind.Fire }));
            }
            Assert.AreEqual(1, s.Capture().NextTurnCrystal);
            var core = s.Log.Lines.Where(line => display.LogText(line).Contains("원소의 핵")).ToArray();
            Assert.AreEqual(1, core.Length, string.Join("\n", s.Log.Lines.Select(display.LogText)));
            Assert.AreEqual(("log.relic.RD17-S02", "원소의 핵 사용 · 다음 턴 크리스탈 +1"), (core[0].Key, display.LogText(core[0])));
        }

        [TestCase("NEC", "망자의 왕관", "망자의 왕관 사용 · 소환 비용 -1")]
        [TestCase("HOL", "구원의 성서", "구원의 성서 사용 · 회복과 보호막 합계 +4")]
        [TestCase("BEA", "사냥꾼의 증표", "사냥꾼의 증표 사용 · 뽑은 카드 비용 ")]
        public void TP16_StarterLogRequiresSuccessfulEffect(string cls, string name, string effect)
        {
            var s = OpenSession(cls);
            var ctx = s.Context;
            var card = GiveHand(ctx, "RD15_C_" + cls + "_SM01");
            Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(ctx, new CardPlay { Card = card, Position = SlotPosition.Front }));
            var ally = ctx.Allies[0];
            var display = LogDisplay();
            bool HasName(BattleLogLine line) => display.LogText(line).Contains(name);
            if (cls == "NEC")
            {
                KillUnit(ctx, ally);
                Assert.IsFalse(s.Log.Lines.Any(HasName), "할인 예약만으로 한도를 쓰지 않는다");
                var next = GiveHand(ctx, "RD15_C_NEC_NM03");
                Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(ctx, new CardPlay { Card = next, Position = SlotPosition.Front }));
            }
            else if (cls == "HOL")
            {
                ally.CurrentHP--;
                var heal = GiveHand(ctx, "RD15_C_HOL_SS01");
                Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(ctx, new CardPlay { Card = heal, Target = ally }));
            }
            else
            {
                var enemy = ctx.Enemies[0];
                enemy.CurrentHP = 2;
                ctx.ExecuteJudgment(new JudgmentInputRecord("Attack", ally.EntityId, enemy.EntityId, null), b =>
                    b.Queue.EnqueueMain(new DamageAction { Source = ally, Target = enemy, BaseDamage = 1,
                        IsDirectAttack = true, IsAttack = true, IgnoreDefense = true }), JudgmentInputKind.System);
            }
            var starter = s.Capture().Relics.Single(r => r.IsStarter);
            Assert.IsTrue(starter.Used);
            var used = s.Log.Lines.Single(HasName);
            Assert.AreEqual("log.relic." + starter.RelicId, used.Key);
            StringAssert.StartsWith(effect, display.LogText(used));
        }

    }
}
