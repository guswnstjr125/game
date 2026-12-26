using System;
using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>
    /// 게임 안내의 조건 (DC-CLS-06, OVL-04). 화면에 이미 보이는 상태를 읽기만 하고 런·전투·난수를 바꾸지 않는다.
    /// </summary>
    public static class GuideFlow
    {
        public static readonly IReadOnlyList<string> Ids = Array.AsReadOnly(new[]
        {
            "T01", "T02", "T03", "T04", "T05", "T06", "T07", "T08", "T09", "T10", "T11", "T12", "T13", "T14",
            "C-NEC-1", "C-ELE-1", "C-ELE-2", "C-BEA-1", "C-HOL-1", "C-HOL-2"
        });

        public static string TitleKey(string id) => "guide." + id + ".title";
        public static string BodyKey(string id) => "guide." + id + ".body";

        /// <summary>지금 처음 유효해진 안내. 없으면 null. 입력을 받을 수 있는 상태인지는 화면이 먼저 확인한다.</summary>
        public static string Next(AppSettings settings, RunViewModel view, BattleScreenSession battle)
        {
            if (settings == null || !settings.TutorialEnabled || view == null || view.Error != null) return null;
            return Valid(view, battle).FirstOrDefault(id => !settings.TutorialSeen.Contains(id)
                && (id != "T06" || settings.TutorialSeen.Contains("T05")));
        }

        static IEnumerable<string> Valid(RunViewModel view, BattleScreenSession battle)
        {
            switch (view.Screen)
            {
                case RunScreen.Map: return new[] { "T10" };
                case RunScreen.Reward: return new[] { "T09" };
                case RunScreen.Rest: return new[] { "T11" };
                case RunScreen.Shop: return new[] { "T12" };
                case RunScreen.Battle: return battle == null || battle.IsClosed ? Enumerable.Empty<string>() : InBattle(battle);
                default: return Enumerable.Empty<string>();
            }
        }

        /// <summary>안내가 가리키는 손패. 손패 하나를 가리키는 안내가 아니면 null.</summary>
        public static HandCardView CardOf(string id, BattleScreenSnapshot snap)
        {
            switch (id)
            {
                case "T14": return snap.Hand.FirstOrDefault(c => c.Input == CardInputType.Trap);
                case "C-NEC-1": return snap.Hand.FirstOrDefault(IsSacrifice);
                case "C-ELE-1": return snap.Hand.FirstOrDefault(c => c.Input == CardInputType.AllyElement);
                case "C-ELE-2": return snap.Hand.FirstOrDefault(c => c.Input == CardInputType.Fusion);
                case "C-HOL-1": return snap.Hand.FirstOrDefault(IsRevive);
                case "C-HOL-2": return snap.Hand.FirstOrDefault(c => c.Heals);
                default: return null;
            }
        }

        static bool IsSacrifice(HandCardView card) => card.Input >= CardInputType.Sacrifice && card.Input <= CardInputType.OptionalSacrifice;

        // 되살릴 카드가 있을 때만 알린다.
        static bool IsRevive(HandCardView card) => card.Input == CardInputType.Revive && card.Playable;

        static IEnumerable<string> InBattle(BattleScreenSession session)
        {
            var battle = session.Context;
            if (battle.Outcome != BattleOutcome.None || session.InputState != UiInputState.Ready) yield break;
            var snap = session.Capture();
            bool playable = snap.Hand.Any(c => c.Playable);
            bool canAttack = battle.Allies.Any(a => !a.IsDead && battle.LegalAttackTargets(a).Count > 0);
            if (battle.Enemies.Any(e => e.IsBoss && !e.IsDead)) yield return "T13";
            if (playable) yield return "T01";
            if (battle.Enemies.Any(e => !e.IsDead)) yield return "T04";
            if (battle.Enemies.Any(e => !e.IsDead && e.Statuses.Has(StatusType.Taunt))) yield return "T08";
            if (battle.MetaCardsPlayed > 0) yield return "T02";
            if (battle.Allies.Any(a => !a.IsDead)) yield return "T03";
            if (canAttack) yield return "T05";
            if (canAttack && (battle.Turn >= 2 || battle.Allies.Count(battle.CanStillAttack) >= 2)) yield return "T06";
            if (!playable && !canAttack) yield return "T07";
            if (CardOf("T14", snap) != null) yield return "T14";
            if (snap.Hand.Any(IsSacrifice)) yield return "C-NEC-1";
            if (CardOf("C-ELE-1", snap) != null) yield return "C-ELE-1";
            if (CardOf("C-ELE-2", snap) != null) yield return "C-ELE-2";
            if (snap.Allies.Any(a => a.Evolution != null)) yield return "C-BEA-1";
            if (snap.Hand.Any(IsRevive)) yield return "C-HOL-1";
            if (snap.Hand.Any(c => c.Heals)) yield return "C-HOL-2";
        }
    }
}
