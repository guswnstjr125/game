using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using DarkLegion.Sim;
using NUnit.Framework;

namespace DarkLegion.Core.Tests
{
    /// <summary>
    /// IMP-064 EXEC-04 STEP 01 (BAL-05): 공식 봇 판단 합리성 계약 시험.
    /// 실제 공식 전투 어댑터와 상점 상태 경계에서 검증한다.
    /// </summary>
    [Category("IMP_064")]
    public sealed class Imp064Exec04BalancePolicyTests
    {
        private OfficialProductCatalog _catalog;

        [OneTimeSetUp]
        public void Init()
        {
            _catalog = DesignDataFiles.LoadOfficial();
        }

        private OfficialSimState ShopState(string classId, int floor, int gold, IReadOnlyList<OfficialSimCardView> deck, IReadOnlyList<OfficialSimShopOfferView> offers)
        {
            var shop = new OfficialSimShopState(
                $"F{floor}-N6", generation: 0, removalUsed: false,
                hasPendingLethalRemoval: false, pendingRemovalGeneration: 0, pendingRemovalCardInstanceId: null,
                offers: offers);
            return new OfficialSimState(
                OfficialSimPhase.Shop, classId, seed: 1L, contentFingerprint: _catalog.ContentFingerprint,
                floor: floor, node: 6, currentNodeId: $"F{floor}-N6", currentNodeKind: NodeKind.Shop,
                hp: 70, maxHp: 80, gold: gold, runOutcome: RunOutcome.InProgress,
                deck: deck, relics: new[] { "RD17-S01" },
                visitedNodeIds: Array.Empty<string>(), clearedFloors: Array.Empty<int>(),
                shop: shop);
        }

        private OfficialBattleSessionAdapter OpenNecTable(int playerHp, int enemyHp, int enemyAtk, int crystal, params (string CardId, int Hp, bool Exhausted)[] allies)
        {
            var adapter = new OfficialCoreSimulator(_catalog).OpenBattle(new OfficialBattleSimRequest
            {
                ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 4001L, BattleSeed = 4001
            });
            var ctx = adapter.Context;
            ctx.Player.Deck.DiscardHand();
            ctx.Player.CurrentHP = playerHp;
            ctx.Player.CurrentCrystal = crystal;
            var enemy = ctx.Enemies.Single();
            enemy.MaxHP.BaseValue = Math.Max(enemyHp, enemy.MaxHP.BaseValue);
            enemy.CurrentHP = enemyHp;
            enemy.Attack.BaseValue = enemyAtk;
            int nextId = 9500;
            foreach (var (cardId, hp, exhausted) in allies)
            {
                var card = _catalog.Cards.Get(cardId);
                var slot = Enum.GetValues(typeof(SlotPosition)).Cast<SlotPosition>().First(p => ctx.Field.At(TeamType.Player, p) == null);
                var ally = MonsterFactory.FromCard(ctx, card, card.CreateCard(++nextId));
                Assert.That(ctx.Field.TrySummonAlly(ally, slot, ctx), Is.EqualTo(SummonResult.Placed));
                ctx.Queue.Process();
                typeof(RuntimeMonster).GetProperty(nameof(RuntimeMonster.SpawnRound)).SetValue(ally, exhausted ? ctx.Turn : 0);
                if (hp > ally.MaxHP.FinalValue) ally.MaxHP.BaseValue += hp - ally.MaxHP.FinalValue;
                ally.CurrentHP = hp;
            }
            return adapter;
        }

        [Test]
        public void NecSynergy_DoesNotOverSacrificeLastBlocker_WhenIncomingThreatExposesPlayerWithoutRefill()
        {
            var policy = OfficialStrategyPolicies.CreateSynergy(_catalog);
            // 유일한 전열 아군(해골 병사) 배치(공격 완료), 적 ATK 14 > 플레이어 HP 12, 손패에는 비리필 희생 카드 1장만 존재
            var adapter = OpenNecTable(playerHp: 12, enemyHp: 40, enemyAtk: 14, crystal: 1, ("RD15_C_NEC_SM01", 6, true));
            Assert.That(adapter.Context.Player.Deck.AddToHand(_catalog.Cards.Get("RD15_C_NEC_GK01").CreateCard(9901)), Is.True);

            var state = adapter.CaptureState();
            var legal = adapter.GetLegalCommands();
            Assert.That(legal.Any(c => c.Kind == OfficialSimCommandKind.PlayCard && c.CardId == "RD15_C_NEC_GK01"), Is.True, "전제: 희생 명령이 합법");

            var chosen = policy.SelectCommand(state, legal);
            Assert.That(chosen.Kind, Is.EqualTo(OfficialSimCommandKind.EndTurn),
                "마지막 전열 아군을 비리필 희생하면 적 예고 피해 14가 저체력 플레이어(HP 12)에 직격하므로 과희생을 억제해야 한다.");
        }

        [Test]
        public void NecSynergy_StillExecutesFavorableSacrifice_WhenBoardStaysProtected()
        {
            var policy = OfficialStrategyPolicies.CreateSynergy(_catalog);
            // 아군 2기(전열 보호 6HP + 저체력 희생 후보 2HP), 플레이어 HP 75, 적 ATK 4
            var adapter = OpenNecTable(playerHp: 75, enemyHp: 30, enemyAtk: 4, crystal: 2,
                ("RD15_C_NEC_SM01", 6, true), ("RD15_C_NEC_SM01", 2, true));
            Assert.That(adapter.Context.Player.Deck.AddToHand(_catalog.Cards.Get("RD15_C_NEC_GK01").CreateCard(9902)), Is.True);

            var state = adapter.CaptureState();
            var legal = adapter.GetLegalCommands();
            var chosen = policy.SelectCommand(state, legal);
            Assert.That(chosen.Kind, Is.EqualTo(OfficialSimCommandKind.PlayCard),
                "전열 보호 아군이 남는 유리한 희생 상황에서는 NEC 시너지 정체성을 유지해야 한다.");
            Assert.That(chosen.CardId, Is.EqualTo("RD15_C_NEC_GK01"));
        }

        [TestCase("BOT-TEMPO")]
        [TestCase("BOT-SURVIVE")]
        [TestCase("BOT-SYNERGY")]
        public void ShopRemoval_RemovesWeakNonCurseStarter_WhenDeckGrownAndNoBetterOffer(string policyId)
        {
            var policy = OfficialStrategyPolicies.Create(policyId, _catalog);
            var deck = new List<OfficialSimCardView>();
            int id = 1;
            for (int i = 0; i < 6; i++) deck.Add(new OfficialSimCardView(id++, "RD15_C_NEC_NM05"));
            for (int i = 0; i < 6; i++) deck.Add(new OfficialSimCardView(id++, "RD15_C_NEC_SK08"));
            int weak1 = id++; deck.Add(new OfficialSimCardView(weak1, "RD15_C_COM_SS01"));
            int weak2 = id++; deck.Add(new OfficialSimCardView(weak2, "RD15_C_COM_SS02"));
            int weak3 = id++; deck.Add(new OfficialSimCardView(weak3, "RD15_C_COM_SS03"));

            var state = ShopState("NEC", floor: 3, gold: 60, deck: deck, offers: Array.Empty<OfficialSimShopOfferView>());
            var cmds = new List<OfficialSimCommand> { new OfficialSimCommand(OfficialSimCommandKind.ShopLeave, "shop:leave") };
            foreach (var c in deck)
                cmds.Add(new OfficialSimCommand(OfficialSimCommandKind.ShopRemoveCard, "shop:remove:" + c.InstanceId, cardInstanceId: c.InstanceId, cardId: c.CardId, removeCardInstanceId: c.InstanceId));

            var chosen = policy.SelectCommand(state, cmds);
            Assert.That(chosen.Kind, Is.EqualTo(OfficialSimCommandKind.ShopRemoveCard),
                $"{policyId}는 성장 덱에서 약한 공용 시작 카드 제거를 상점 이탈보다 우선해야 한다.");
            Assert.That(new[] { weak1, weak2, weak3 }, Does.Contain(chosen.RemoveCardInstanceId.Value));
        }

        [TestCase("BOT-TEMPO")]
        [TestCase("BOT-SURVIVE")]
        [TestCase("BOT-SYNERGY")]
        public void ShopRemoval_SkipsNonCurseRemoval_WhenDeckIsSmall(string policyId)
        {
            var policy = OfficialStrategyPolicies.Create(policyId, _catalog);
            var deck = new List<OfficialSimCardView>();
            int id = 1;
            for (int i = 0; i < 5; i++) deck.Add(new OfficialSimCardView(id++, "RD15_C_NEC_SM01"));
            for (int i = 0; i < 4; i++) deck.Add(new OfficialSimCardView(id++, "RD15_C_NEC_SK08"));

            var state = ShopState("NEC", floor: 2, gold: 40, deck: deck, offers: Array.Empty<OfficialSimShopOfferView>());
            var cmds = new List<OfficialSimCommand> { new OfficialSimCommand(OfficialSimCommandKind.ShopLeave, "shop:leave") };
            foreach (var c in deck)
                cmds.Add(new OfficialSimCommand(OfficialSimCommandKind.ShopRemoveCard, "shop:remove:" + c.InstanceId, cardInstanceId: c.InstanceId, cardId: c.CardId, removeCardInstanceId: c.InstanceId));

            var chosen = policy.SelectCommand(state, cmds);
            Assert.That(chosen.Kind, Is.EqualTo(OfficialSimCommandKind.ShopLeave),
                $"{policyId}는 소형 덱에서 불필요한 비저주 카드 제거를 수행하지 않아야 한다.");
        }

        [TestCase("BOT-TEMPO")]
        [TestCase("BOT-SURVIVE")]
        [TestCase("BOT-SYNERGY")]
        public void ShopRemoval_RespectsOpportunityCost_BuysRelicBeforeNonCurseRemoval(string policyId)
        {
            var policy = OfficialStrategyPolicies.Create(policyId, _catalog);
            var deck = new List<OfficialSimCardView>();
            int id = 1;
            for (int i = 0; i < 6; i++) deck.Add(new OfficialSimCardView(id++, "RD15_C_NEC_NM05"));
            for (int i = 0; i < 6; i++) deck.Add(new OfficialSimCardView(id++, "RD15_C_NEC_SK08"));
            int weak1 = id++; deck.Add(new OfficialSimCardView(weak1, "RD15_C_COM_SS01"));
            deck.Add(new OfficialSimCardView(id++, "RD15_C_COM_SS02"));
            deck.Add(new OfficialSimCardView(id++, "RD15_C_COM_SS03"));

            var relicOffer = new OfficialSimShopOfferView("OFF-R1", 3, OfficialShopItemKind.Relic, "RD17-N01", 60, sold: false);
            var state = ShopState("NEC", floor: 3, gold: 65, deck: deck, offers: new[] { relicOffer });
            var cmds = new List<OfficialSimCommand>
            {
                new OfficialSimCommand(OfficialSimCommandKind.ShopLeave, "shop:leave"),
                new OfficialSimCommand(OfficialSimCommandKind.ShopBuyOffer, "shop:buy:3:OFF-R1", targetId: "OFF-R1", cardId: "RD17-N01"),
                new OfficialSimCommand(OfficialSimCommandKind.ShopRemoveCard, "shop:remove:" + weak1, cardInstanceId: weak1, cardId: "RD15_C_COM_SS01", removeCardInstanceId: weak1)
            };

            var chosen = policy.SelectCommand(state, cmds);
            Assert.That(chosen.Kind, Is.EqualTo(OfficialSimCommandKind.ShopBuyOffer),
                $"{policyId}는 구매 가능한 유물 기회가 있을 때 비저주 제거보다 유물 구매를 우선해야 한다.");
        }
    }
}
