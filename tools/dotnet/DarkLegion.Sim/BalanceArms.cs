using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    public static class BalanceArms
    {
        /// <summary>공식 60,000런: 공식 데이터·공식 정책·확인용 시드 1,000,001~1,005,000 (RD-21 §20.2, 상세 설계 §6.4.4).</summary>
        public static readonly BalanceArm Official = new BalanceArm("official", OfficialSeedSetKind.Holdout, isOfficialSample: true);

        /// <summary>대표 전략 측정 덱 (상세 설계 §6.4.2). 카드 ID는 접두사 RD15_C_를 뺀 것이고 적힌 순서가 우선순위다.</summary>
        private static readonly (string Id, string Class, bool NoMonsters, bool NoAttackSkills, string Cards)[] Decks =
        {
            ("D-NEC-1", "NEC", false, false, "NEC_GK01*2 NEC_GK02 NEC_GK04 NEC_GK07 NEC_NM01*2 NEC_NM12 NEC_NM13 NEC_NM14 NEC_TP02"),
            ("D-NEC-2", "NEC", false, false, "NEC_SK02*2 NEC_SK03*2 NEC_GK05 NEC_SK08*2 NEC_NM05 NEC_NM06*2 NEC_TP01"),
            ("D-ELE-1", "ELE", false, false, "ELE_GK01 ELE_GK02 ELE_GK04 ELE_GK05 ELE_NM09 ELE_NM10*2 ELE_NM04 ELE_GK08 ELE_TP02"),
            ("D-ELE-2", "ELE", true, false, "ELE_SK01*2 ELE_SK05*3 ELE_SK06*2 G02*2 G17 G07"),
            ("D-BEA-1", "BEA", false, false, "BEA_SM01*2 BEA_SS01*2 BEA_GK01 BEA_GK02 BEA_GK03 BEA_GK05 BEA_NM10 BEA_NM11 BEA_TP02"),
            ("D-BEA-2", "BEA", true, false, "BEA_TR01*2 BEA_TR02*2 BEA_TR05*2 BEA_TR06 COM_TR01*2 BEA_SK06*2 BEA_SK01*2"),
            ("D-HOL-1", "HOL", false, false, "HOL_RK01 HOL_RK02 HOL_HK01*2 HOL_HK03 HOL_SK05 HOL_NM05 HOL_NM09 HOL_NM10 HOL_TP03"),
            ("D-HOL-2", "HOL", false, false, "HOL_SK02*2 HOL_SK03*3 HOL_NM03 HOL_NM04*2 HOL_NM11 HOL_TP01"),
            ("D-MAG-NEC", "NEC", true, false, "NEC_SK02*2 NEC_SK08*3 NEC_SK03 G02*2 G17"),
            ("D-MAG-BEA", "BEA", true, false, "BEA_SK01*3 BEA_SK06*2 BEA_SK07 G02*2 G17"),
            ("D-MAG-HOL", "HOL", true, false, "HOL_SK02*2 HOL_SK03*3 HOL_SK04 G02 G17"),
            ("D-TRP-NEC", "NEC", false, false, "NEC_SK02*2 NEC_SK03*2 NEC_GK05 NEC_SK08*2 NEC_NM05 NEC_NM06*2 NEC_TP01 COM_TR01*2 COM_TR02 COM_TR04"),
            ("D-TRP-ELE", "ELE", false, false, "ELE_SK01*2 ELE_SK05*3 ELE_SK06*2 G02*2 G17 G07 COM_TR01*2 COM_TR02 COM_TR04"),
            ("D-TRP-HOL", "HOL", false, false, "HOL_SK02*2 HOL_SK03*3 HOL_NM03 HOL_NM04*2 HOL_NM11 HOL_TP01 COM_TR01*2 COM_TR02 COM_TR04"),
            ("D-PTR-BEA", "BEA", true, true, "BEA_TR01*3 BEA_TR02*2 BEA_TR03 BEA_TR05*2 BEA_TR06*2 COM_TR01*2 G07 G08")
        };

        public static IReadOnlyList<string> DeckIds { get; } = Decks.Select(d => d.Id).ToArray();

        public static IReadOnlyList<string> DeckCards(string deckId) => Decks.Single(d => d.Id == deckId).Cards.Split(' ')
            .SelectMany(c => Enumerable.Repeat("RD15_C_" + c.Split('*')[0], c.Contains("*") ? int.Parse(c.Split('*')[1]) : 1)).ToArray();

        public static string DeckClass(string deckId) => Decks.Single(d => d.Id == deckId).Class;

        /// <summary>시작 유물 비교군. G0은 유물 없음, G1은 무작위 일반 유물 1개다. G2(클래스 시작 유물)는 공식 표본 그대로다 (RD-21 §20.2 4).</summary>
        public static IReadOnlyList<BalanceArm> All { get; } = new[] { Official }
            .Concat(new[] { new BalanceArm("G0", OfficialSeedSetKind.Holdout, false, runStart: (s, c, seed) => ReplaceStartingRelics(s.Run, null)),
                new BalanceArm("G1", OfficialSeedSetKind.Holdout, false, runStart: (s, c, seed) => ReplaceStartingRelics(s.Run, RandomNormalRelic(c, seed))) })
            .Concat(Decks.Select(d => new BalanceArm(d.Id, OfficialSeedSetKind.Explore, false, wrap: (policy, cls) => new DeckPriorityPolicy(policy, d.Id, d.NoMonsters, d.NoAttackSkills)))).ToArray();

        public static BalanceArm Find(string id) => All.FirstOrDefault(a => a.Id == id);

        private static string RandomNormalRelic(string classId, long seed)
        {
            var normal = RelicCatalog.CreateOfficial().All.Where(d => d.Category == RelicCategory.Normal).Select(d => d.Id).OrderBy(x => x, StringComparer.Ordinal).ToArray();
            string hash = OfficialStateComparer.ComputeSha256("IMP064-G1|" + classId + "|" + seed.ToString(System.Globalization.CultureInfo.InvariantCulture));
            return normal[(int)(Convert.ToUInt32(hash.Substring(0, 8), 16) % (uint)normal.Length)];
        }

        internal static void ReplaceStartingRelics(RunState run, string relicId)
        {
            foreach (var owned in run.OwnedRelicRecords) run.EnsureIdRegistry().Retire(owned.InstanceId);
            run.Relics.Clear();
            run.RestoreOwnedRelicState(null, null, 1);
            if (relicId == null) return;
            var instanceId = run.EnsureIdRegistry().IssueRelic(new StaticContentId(StaticContentKind.Relic, relicId));
            string grantKey = "RunStart:0:" + relicId;
            run.RecordAcquiredRelic(new RunRelicRecord(instanceId, relicId, RelicAcquireChannel.RunStart, grantKey, run.NextRelicAcquisitionOrder++, run.Floor, run.CurrentNodeId), grantKey);
        }

        /// <summary>
        /// 공식 정책의 카드 획득 선택만 목표 덱에 맞춘다. 전투·휴식·경로 판단은 공식 정책 그대로다.
        /// 목표에서 아직 모자란 카드가 나오면 목록 순서로 고르고, 없으면 공식 정책을 따른다.
        /// 몬스터를 늘리지 않는 덱은 공식 정책이 몬스터를 고를 때 건너뛰고, 상점에서는 구매보다 시작 덱의 몬스터 제거를 먼저 한다.
        /// </summary>
        private sealed class DeckPriorityPolicy : IOfficialSimulationPolicy
        {
            private readonly IOfficialSimulationPolicy _inner;
            private readonly string _deckId;
            private readonly string[] _order;
            private readonly Dictionary<string, int> _target;
            private readonly bool _noMonsters;
            private readonly bool _noAttackSkills;
            private readonly OfficialPublicCatalogKnowledge _knowledge = OfficialPublicCatalogKnowledge.Default;
            private Dictionary<string, int> _start;

            public DeckPriorityPolicy(IOfficialSimulationPolicy inner, string deckId, bool noMonsters, bool noAttackSkills)
            {
                _inner = inner;
                _deckId = deckId;
                var cards = DeckCards(deckId);
                _order = cards.Distinct().ToArray();
                _target = cards.GroupBy(c => c).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
                _noMonsters = noMonsters;
                _noAttackSkills = noAttackSkills;
            }

            public string PolicyId => _inner.PolicyId;
            public string PolicyVersion => _inner.PolicyVersion + "+" + _deckId + (_noMonsters ? ".r2" : string.Empty);
            public void BeginRun(OfficialSimRunContext context) { _start = null; _inner.BeginRun(context); }
            public void BeginBattle(OfficialSimBattleContext context) => _inner.BeginBattle(context);

            public OfficialSimCommand SelectCommand(OfficialSimState state, IReadOnlyList<OfficialSimCommand> legal)
            {
                if (state.Battle != null) return _inner.SelectCommand(state, legal);
                _start ??= Count(state.Deck.Select(c => c.CardId));
                var have = Count(state.Deck.Select(c => c.CardId));
                int Missing(string card) => _target.TryGetValue(card ?? string.Empty, out int want) ? want - (Of(have, card) - Of(_start, card)) : 0;

                // 상점에서 다른 것을 먼저 사면 제거할 골드가 남지 않는다. 몬스터를 줄여 가는 덱은 제거부터 한다.
                if (_noMonsters)
                {
                    var removal = legal.Where(c => c.Kind == OfficialSimCommandKind.ShopRemoveCard && Refused(c.CardId))
                        .OrderBy(c => _knowledge.GetCard(c.CardId).Type == CardType.Monster ? 0 : 1).FirstOrDefault();
                    if (removal != null) return removal;
                }

                var wanted = legal.Where(c => Adds(c.Kind) && Missing(c.CardId) > 0).OrderBy(c => Array.IndexOf(_order, c.CardId)).FirstOrDefault();
                if (wanted != null) return wanted;

                var chosen = _inner.SelectCommand(state, legal);
                if (chosen == null) return null;
                if (Adds(chosen.Kind) && Refused(chosen.CardId))
                    return legal.FirstOrDefault(c => c.Kind == OfficialSimCommandKind.SkipRewardCard || c.Kind == OfficialSimCommandKind.SkipSpecialRewardCard
                        || c.Kind == OfficialSimCommandKind.EventSkipCard || c.Kind == OfficialSimCommandKind.ShopLeave) ?? chosen;
                if (!_noMonsters) return chosen;
                if (chosen.RemoveCardInstanceId.HasValue && chosen.Kind == OfficialSimCommandKind.EventSelectOption)
                    return legal.FirstOrDefault(c => c.Kind == chosen.Kind && c.ChoiceIndex == chosen.ChoiceIndex && Refused(c.CardId)) ?? chosen;
                return chosen;
            }

            private bool Refused(string cardId)
            {
                var info = _knowledge.GetCard(cardId);
                if (info == null || _target.ContainsKey(cardId)) return false;
                return (_noMonsters && info.Type == CardType.Monster) || (_noAttackSkills && info.Type != CardType.Monster && !info.IsTrap && info.Effects.DealsDamage);
            }

            private static bool Adds(OfficialSimCommandKind kind) => kind == OfficialSimCommandKind.ConfirmRewardCard || kind == OfficialSimCommandKind.ConfirmSpecialRewardCard
                || kind == OfficialSimCommandKind.EventChooseCard || kind == OfficialSimCommandKind.ShopBuyOffer;
            private static Dictionary<string, int> Count(IEnumerable<string> cards) => cards.GroupBy(c => c, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
            private static int Of(Dictionary<string, int> counts, string card) => counts.TryGetValue(card, out int n) ? n : 0;
        }
    }
}
