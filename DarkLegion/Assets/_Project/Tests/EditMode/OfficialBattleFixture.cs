using System;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>공식 인카운터 하나를 제품과 같은 경로(공식 런 → 공식 전투 → 전투 화면 세션)로 여는 시험 준비.</summary>
    static class OfficialBattleFixture
    {
        internal static OfficialProductCatalog Catalog
        {
            get
            {
                Imp057bRunScreenSessionTests.EnsureCatalog();
                return Imp057bRunScreenSessionTests._official;
            }
        }

        internal static BattleScreenSession Open(string encounterId, string classId = "NEC", int seed = 100)
        {
            var meta = MetaSaveDTO.New();
            foreach (var id in new[] { "NEC", "ELE", "BEA", "HOL" }) if (!meta.UnlockedClasses.Contains(id)) meta.UnlockedClasses.Add(id);
            var start = Catalog.TryStartOfficialRun("BATTLE-" + Guid.NewGuid().ToString("N"), 4401, classId, RunStartProfile.FromMeta(meta));
            Assert.IsTrue(start.Started, classId);
            return BattleScreenSession.Open(start.Run, RunBattle.StartOfficial(start.Run, Catalog, encounterId, seed));
        }

        /// <summary>카드 한 장을 손패에 더하고 비용을 넉넉히 둔다.</summary>
        internal static RuntimeCard Give(BattleScreenSession session, string cardId, int crystal = 9)
        {
            var player = session.Context.Player;
            player.CurrentCrystal = crystal;
            var card = session.Context.Cards.Get(cardId).CreateCard(player.Deck.NextInstanceId(), false);
            Assert.IsTrue(player.Deck.AddToHand(card), cardId);
            return card;
        }
    }
}
