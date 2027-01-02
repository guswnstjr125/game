using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using DarkLegion.Core;
using DarkLegion.Sim;
using NUnit.Framework;

namespace DarkLegion.Core.Tests
{
    /// <summary>
    /// IMP-096 맵 구성 성립 검사. 기대값은 승인 상세 설계(f68bd396) §6.7.1~§6.7.4와 FV-24의 문장·공표 수치에서 옮겼다.
    /// 구성은 한 글자씩 적는다: B 일반, E 정예, S 상점, R 휴식, V 이벤트, O 휴식/이벤트 후보, X 보스.
    /// </summary>
    public sealed class Imp096MapCompositionTests
    {
        private static readonly OfficialProductCatalog Catalog = DesignDataFiles.LoadOfficial();
        private static readonly IReadOnlyDictionary<string, MapEncounterInfo> Encounters = MapCompositionInput.EncountersOf(Catalog);
        private static readonly Dictionary<int, int> Approved = new Dictionary<int, int> { [1] = 0, [2] = 1, [3] = 1, [4] = 1, [5] = 1 }; // DH-29 표
        private const string Floor1 = "BBOOEOBRX", Others = "BBOOESBRX";

        private static string Kind(char c) => c switch
        {
            'B' => "Battle", 'E' => "Elite", 'S' => "Shop", 'R' => "Rest", 'V' => "Event", 'O' => "RestOrEvent", 'X' => "Boss",
            _ => throw new ArgumentException(c.ToString())
        };

        /// <summary>전투 칸에는 그 층의 공식 전투를 N1·N2·N3·N1… 순으로 넣는다.</summary>
        private static List<MapCompositionSlot> Floor(int floor, string kinds)
        {
            int battles = 0;
            return kinds.Select((c, i) => new MapCompositionSlot(floor, i + 1, Kind(c),
                c == 'B' ? "ENC.F" + floor + ".N" + (battles++ % 3 + 1) : c == 'E' ? "ENC.F" + floor + ".E1" : c == 'X' ? "ENC.F" + floor + ".B1" : null)).ToList();
        }

        private static List<MapCompositionSlot> Run(string first = Floor1, string second = Others, string third = Others, string fourth = Others, string fifth = Others) =>
            new[] { first, second, third, fourth, fifth }.SelectMany((k, i) => Floor(i + 1, k)).ToList();

        private static MapCompositionResult Check(IEnumerable<MapCompositionSlot> slots) => MapCompositionCheck.Check(slots, Encounters, Approved);

        private static string[] Codes(MapCompositionResult r)
        {
            Assert.That(r.InputIssues, Is.Empty);
            Assert.That(r.Floors.Select(f => f.Floor), Is.EqualTo(new[] { 1, 2, 3, 4, 5 }), "다섯 층을 모두 판정했다");
            return r.Findings.Select(f => f.Floor + " " + f.Code).Distinct().ToArray();
        }

        private static List<MapCompositionSlot> Replace(List<MapCompositionSlot> slots, int floor, int position, string kind, string encounter)
        {
            int at = slots.FindIndex(s => s.Floor == floor && s.Position == position);
            slots[at] = new MapCompositionSlot(floor, position, kind, encounter);
            return slots;
        }

        // ---------- V02 현행 공식 구성 ----------

        [Test]
        public void OfficialComposition_IsViable_WithThePublishedLayoutCounts()
        {
            var r = MapCompositionCheck.Check(MapCompositionInput.SlotsOf(Catalog), Encounters, MapCompositionInput.ApprovedShopsOf(Catalog));
            Assert.That(Codes(r), Is.Empty);
            Assert.That(r.IsViable, Is.True);
            Assert.That((r.ErrorCount, r.WarningCount), Is.EqualTo((0, 0)));
            Assert.That(r.Floors.Select(f => (int)f.LayoutCount), Is.EqualTo(new[] { 414, 40, 40, 40, 40 }), "DH-29 성립 검사 행");
            Assert.That(r.Floors[0].Layouts.Select(l => ((int)l.CombinationsA, (int)l.CombinationsB)), Is.EqualTo(new[] { (20, 20), (2, 7) }), "1층 A형·B형");
            Assert.That(r.Floors[1].Layouts.Select(l => ((int)l.CombinationsA, (int)l.CombinationsB)), Is.EqualTo(new[] { (20, 2) }));
        }

        /// <summary>DH-29 승계 검증 기준표: 방문 수·일반·정예·상점·휴식(중간+보스 직전)·이벤트·보스.</summary>
        [Test]
        public void OfficialComposition_MatchesTheSuccessionTable()
        {
            var r = MapCompositionCheck.Check(MapCompositionInput.SlotsOf(Catalog), Encounters, Approved);
            var table = r.Floors.Select(f => string.Join(",", f.Length, f.CountOf("Battle"), f.CountOf("Elite"), f.CountOf("Shop"), f.CountOf("Rest"), f.CountOf("Event"), f.CountOf("Boss")));
            Assert.That(table, Is.EqualTo(new[] { "9,3,1,0,2,2,1", "9,3,1,1,2,1,1", "9,3,1,1,2,1,1", "9,3,1,1,2,1,1", "9,3,1,1,2,1,1" }));
            Assert.That(MapCompositionInput.ApprovedShopsOf(Catalog), Is.EquivalentTo(Approved));
            Assert.That(r.Floors[2].BattlePool, Is.EqualTo(new[] { "ENC.F3.N1", "ENC.F3.N2", "ENC.F3.N3" }));
            Assert.That(r.Floors[2].ElitePool.Concat(r.Floors[2].BossPool), Is.EqualTo(new[] { "ENC.F3.E1", "ENC.F3.B1" }));
        }

        // ---------- V03 불성립 표본: 의도한 조건만 걸린다 ----------

        [TestCase("VBOOESBRX", 1, TestName = "E01_FirstNodeIsNotBattle")]
        [TestCase("BBOOESBVX", 8, TestName = "E01_NodeBeforeBossIsNotRest")]
        [TestCase("BBOOESBOX", 8, TestName = "E01_NodeBeforeBossMayBecomeAnEvent")]
        [TestCase("BBOOESBRE", 9, TestName = "E01_LastNodeIsNotBoss")]
        [TestCase("BBOOXSBRX", 5, TestName = "E01_TwoBosses")]
        public void E01(string kinds, int position)
        {
            var r = Check(Run(second: kinds));
            Assert.That(Codes(r), Is.EqualTo(new[] { "2 MAP-E01" }));
            Assert.That(r.Findings.SelectMany(f => f.Positions), Does.Contain(position));
            Assert.That(r.IsViable, Is.False);
        }

        [Test]
        public void E01_ReportsEveryBrokenFixedDepthAndTheMissingBoss()
        {
            var r = Check(Run(second: "VBOOESBVV"));
            Assert.That(r.Findings.Select(f => f.Code), Is.EqualTo(Enumerable.Repeat("MAP-E01", 4)), "깊이 1, L−1, L, 보스 수");
        }

        /// <summary>L이 6 이하면 묶음 B는 1칸 이하라 갈래를 나눌 수 없다(§6.7.1). 그래서 MAP-E02에는 MAP-E04가 늘 따라온다.</summary>
        [TestCase("BBESRX", true)]   // L = 6
        [TestCase("BBVSVRX", false)] // L = 7
        [TestCase("BBVSVERX", false)] // L = 8
        public void E02_RejectsFewerThanSevenNodes(string kinds, bool rejected)
        {
            var r = Check(Run(second: kinds));
            Assert.That(r.Findings.Any(f => f.Code == "MAP-E02"), Is.EqualTo(rejected));
            Assert.That(r.Findings.Any(f => f.Code == "MAP-E04"), Is.EqualTo(rejected));
            Assert.That(r.IsViable, Is.EqualTo(!rejected));
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        [TestCase(5)]
        public void E02_HandlesVeryShortFloorsWithoutCrashing(int length)
        {
            var r = Check(Run(second: "BBVRX".Substring(5 - length)));
            Assert.That(r.Findings.Select(f => f.Code), Does.Contain("MAP-E02"));
            Assert.That(r.IsViable, Is.False);
        }

        [TestCase(1, "BBOOESBRX", TestName = "E03_ShopOnTheFirstFloor")]
        [TestCase(2, "BBOOEVBRX", TestName = "E03_OneShopTooFew")]
        [TestCase(5, "BBSOESBRX", TestName = "E03_OneShopTooMany")]
        public void E03(int floor, string kinds)
        {
            var layout = new[] { Floor1, Others, Others, Others, Others };
            layout[floor - 1] = kinds;
            Assert.That(Codes(Check(layout.SelectMany((k, i) => Floor(i + 1, k)))), Is.EqualTo(new[] { floor + " MAP-E03" }));
        }

        [Test]
        public void E03_ComparesWithTheApprovedCountOfEachFloor_ButNeverAllowsAFirstFloorShop()
        {
            var two = new Dictionary<int, int> { [1] = 1, [2] = 2, [3] = 1, [4] = 1, [5] = 1 };
            var r = MapCompositionCheck.Check(Run(first: "BBOOESBRX", second: "BBSOESBRX"), Encounters, two);
            Assert.That(Codes(r), Is.EqualTo(new[] { "1 MAP-E03", "2 MAP-W01" }), "승인 수가 2면 2층 상점 2칸은 맞고(N = 4라 경고만), 1층은 승인 수와 무관하게 0이다");
        }

        /// <summary>FV-24가 든 불성립 표본: 묶음 B가 {휴식, 상점}인 L = 8.</summary>
        [Test]
        public void E04_RestAndShopBundle_IsRejectedByTheRestRule()
        {
            var r = Check(Run(second: "BBEVRSRX"));
            Assert.That(Codes(r), Is.EqualTo(new[] { "2 MAP-E04" }));
            var f = r.Findings.Single();
            Assert.That((f.Bundle, string.Join(",", f.Rules)), Is.EqualTo(("B", "MR-3")));
            Assert.That(f.Positions, Is.EqualTo(new[] { 5, 6 }));
        }

        [TestCase("BBVRESRX", "B", "MR-2", TestName = "E04_EliteMustComeBeforeTheShop")]
        [TestCase("BBSEVRVRX", "", "", TestName = "E04_NotRaisedWhenTheShopCanStillMove")]
        [TestCase("BBBSEVRX", "A", "MR-2", TestName = "E04_BattlesMustComeBeforeTheShop")]
        [TestCase("BBBBESVRX", "A", "MR-4", TestName = "E04_OneKindCannotSplit")]
        [TestCase("BSEVRRRX", "B", "MR-4", TestName = "E04_OnlyRests")]
        [TestCase("BBVSVBERRRX", "B", "MR-1,MR-3", TestName = "E04_TwoRestsInTheLastBundle")] // 휴식-일반-휴식-정예, 휴식-정예-휴식-일반뿐
        [TestCase("BBSBEVRX", "A", "MR-1,MR-2", TestName = "E04_ListsEveryRuleThatAloneWouldUnblock")] // 일반-상점-일반, 일반-일반-상점 모두 일반으로 시작
        public void E04_NamesTheBundleAndTheRule(string kinds, string bundle, string rules)
        {
            var r = Check(Run(second: kinds));
            Assert.That(r.Floors, Has.Count.EqualTo(5), "전제: 다섯 층을 판정했다");
            Assert.That(r.Findings.Where(f => f.Code == "MAP-E04").Select(f => f.Bundle + ":" + string.Join(",", f.Rules)),
                Is.EqualTo(bundle.Length == 0 ? Array.Empty<string>() : new[] { bundle + ":" + rules }));
        }

        /// <summary>
        /// 두 묶음에 모두 휴식이 있으면 A의 끝에도 휴식을 두지 않는다(MR-3). A = {일반, 휴식, 이벤트}의 허용 순열은
        /// 일반-휴식-이벤트, 휴식-일반-이벤트, 휴식-이벤트-일반, 이벤트-휴식-일반이라 2갈래 1·2+1·1+2·1 = 5, 3갈래 1·2·1 = 2, 합 7이다. B = {정예, 휴식, 일반}은 공표값 7이다.
        /// </summary>
        [Test]
        public void RestInBothBundles_KeepsRestAwayFromTheEndOfBundleA()
        {
            var r = Check(Run(first: "BBRVERBRX"));
            Assert.That(r.Floors[0].Layouts.Select(l => ((int)l.CombinationsA, (int)l.CombinationsB)), Is.EqualTo(new[] { (7, 7) }));
            Assert.That(Codes(r), Is.Empty);
        }

        /// <summary>한 갈래 안에서 휴식이 이어지지 않는다(MR-3): {휴식, 이벤트, 휴식}은 휴식-이벤트-휴식 하나뿐이다.</summary>
        [Test]
        public void E04_ConsecutiveRestsAreNotAllowed()
        {
            var f = Check(Run(first: "BRVREVRX")).Findings.Single();
            Assert.That((f.Code, f.Floor, f.Bundle, string.Join(",", f.Rules)), Is.EqualTo(("MAP-E04", 1, "A", "MR-3")));
        }

        /// <summary>상점이 둘이면 두 번째 상점 앞의 일반 수도 승인 표보다 적을 수 없다(MR-2): 상점-상점-일반은 안 된다.</summary>
        [Test]
        public void E04_EveryShopKeepsItsPrecedingBattles()
        {
            var approved = new Dictionary<int, int>(Approved) { [2] = 2 };
            var r = MapCompositionCheck.Check(Run(second: "BSBSEVRX"), Encounters, approved);
            Assert.That((int)r.Floors[1].LayoutCount, Is.EqualTo(1));
        }

        /// <summary>휴식/이벤트 후보가 두 묶음에 걸치면 어느 쪽이 휴식이 되어도 성립해야 한다.</summary>
        [Test]
        public void E04_IsRaisedWhenOnlyOneOfTheRestDrawsFails()
        {
            // 위치 5가 휴식이면 B = {휴식, 상점}이라 막히고, 위치 3이 휴식이면 B = {이벤트, 상점}이라 된다.
            var r = Check(Run(second: "BBOEOSRX"));
            Assert.That(Codes(r), Is.EqualTo(new[] { "2 MAP-E04" }));
            Assert.That(r.Floors[1].Layouts.Select(l => (l.RestPosition, l.Count.IsZero)), Is.EqualTo(new[] { (3, false), (5, true) }));
            Assert.That(r.Findings.Single().Reason, Does.Contain("위치 5"));
        }

        [TestCase(1, 1, false)]
        [TestCase(1, 2, true)]
        [TestCase(1, 3, true)]
        [TestCase(2, 2, false)]
        [TestCase(2, 3, false)]
        [TestCase(3, 3, false)]
        public void E05_OneEncounterCannotServeTwoBattles(int pool, int battles, bool rejected)
        {
            string kinds = battles == 1 ? "BEOOVSVRX" : battles == 2 ? "BBOOESVRX" : Others;
            int seen = 0;
            var slots = Run(second: kinds).Select(s => s.Floor == 2 && s.Kind == "Battle" ? new MapCompositionSlot(2, s.Position, s.Kind, "ENC.F2.N" + (seen++ % pool + 1)) : s).ToList();
            Assert.That(seen, Is.EqualTo(battles));
            Assert.That(Codes(Check(slots)), Is.EqualTo(rejected ? new[] { "2 MAP-E05" } : Array.Empty<string>()));
        }

        [TestCase(2, "Battle", null, TestName = "E06_MissingEncounter")]
        [TestCase(2, "Battle", "", TestName = "E06_EmptyEncounter")]
        [TestCase(2, "Battle", "ENC.F2.N9", TestName = "E06_UnknownEncounter")]
        [TestCase(2, "Battle", "ENC.F3.N2", TestName = "E06_BattleFromAnotherFloor")]
        [TestCase(2, "Battle", "ENC.F2.E1", TestName = "E06_EliteInABattleSlot")]
        [TestCase(5, "Elite", "ENC.F2.N1", TestName = "E06_BattleInAnEliteSlot")]
        [TestCase(5, "Elite", "ENC.F1.E1", TestName = "E06_EliteFromAnotherFloor")]
        [TestCase(9, "Boss", "ENC.F2.E1", TestName = "E06_EliteInABossSlot")]
        [TestCase(9, "Boss", "ENC.F3.B1", TestName = "E06_BossFromAnotherFloor")]
        public void E06(int position, string kind, string encounter)
        {
            var r = Check(Replace(Run(), 2, position, kind, encounter));
            Assert.That(Codes(r), Is.EqualTo(new[] { "2 MAP-E06" }));
            Assert.That(r.Findings.Single().Positions, Is.EqualTo(new[] { position }));
        }

        // ---------- V04·V05 경고와 경계값 ----------

        [TestCase(0, true)]
        [TestCase(1, true)]
        [TestCase(9, true)]
        [TestCase(10, false)]
        [TestCase(11, false)]
        public void W01_ThresholdIsBelowTen(int layouts, bool warns) => Assert.That(MapCompositionCheck.LacksVariety(layouts), Is.EqualTo(warns));

        /// <summary>실제 구성으로 만들 수 있는 N은 9 다음이 12다(독립 계산으로 확인).</summary>
        [TestCase("BBRSEVRX", 2, true)]
        [TestCase("BVVBBRESRX", 9, true)]
        [TestCase("BBSBEVRVRX", 12, false)]
        [TestCase("BBSBEVVRRX", 12, false)]
        public void W01_IsReportedButDoesNotReject(string kinds, int layouts, bool warns)
        {
            var r = Check(Run(second: kinds));
            Assert.That((int)r.Floors[1].LayoutCount, Is.EqualTo(layouts));
            Assert.That(Codes(r), Is.EqualTo(warns ? new[] { "2 MAP-W01" } : Array.Empty<string>()));
            Assert.That(r.IsViable, Is.True, "경고는 거부가 아니다");
            Assert.That((r.ErrorCount, r.WarningCount), Is.EqualTo((0, warns ? 1 : 0)));
        }

        [Test]
        public void W01_IsNotReportedForAFloorThatDoesNotStand()
        {
            var r = Check(Run(second: "VBRSEVRX")); // N = 2지만 깊이 1이 일반이 아니다
            Assert.That((int)r.Floors[1].LayoutCount, Is.EqualTo(2));
            Assert.That(Codes(r), Is.EqualTo(new[] { "2 MAP-E01" }));
        }

        [Test]
        public void ErrorsAndWarningsOnDifferentFloorsAreBothReported()
        {
            var r = Check(Run(second: "BBRSEVRX", fourth: "BBOOEVBRX"));
            Assert.That(Codes(r), Is.EqualTo(new[] { "2 MAP-W01", "4 MAP-E03" }));
            Assert.That((r.IsViable, r.ErrorCount, r.WarningCount), Is.EqualTo((false, 1, 1)));
        }

        // ---------- V06 복합 결함 ----------

        [Test]
        public void EveryDefectOfOneFloorIsReportedTogether()
        {
            // 깊이 1 이벤트, L = 6, 상점 0, 묶음 B 1칸, 일반 2칸에 전투 1종, 정예에 다른 층 전투
            var slots = Run().Where(s => s.Floor != 2).Concat(new[]
            {
                new MapCompositionSlot(2, 1, "Event"), new MapCompositionSlot(2, 2, "Battle", "ENC.F2.N1"), new MapCompositionSlot(2, 3, "Battle", "ENC.F2.N1"),
                new MapCompositionSlot(2, 4, "Elite", "ENC.F3.E1"), new MapCompositionSlot(2, 5, "Rest"), new MapCompositionSlot(2, 6, "Boss", "ENC.F2.B1")
            });
            Assert.That(Codes(Check(slots)), Is.EqualTo(new[] { "2 MAP-E01", "2 MAP-E02", "2 MAP-E03", "2 MAP-E04", "2 MAP-E05", "2 MAP-E06" }));
        }

        [Test]
        public void DefectsOnEveryFloorAreReported()
        {
            var slots = Replace(Run(first: "BBOOESBRX", second: "BBEVRSRX", third: "BBOOESBVX", fourth: "BBESRX"), 5, 5, "Elite", "ENC.F5.B1");
            Assert.That(Codes(Check(slots)), Is.EqualTo(new[] { "1 MAP-E03", "2 MAP-E04", "3 MAP-E01", "4 MAP-E02", "4 MAP-E04", "5 MAP-E06" }));
        }

        [Test]
        public void AnInvalidEncounterDoesNotHideAPoolOfOne()
        {
            var slots = Replace(Replace(Run(), 2, 2, "Battle", "ENC.F2.N1"), 2, 7, "Battle", "ENC.F2.N9");
            Assert.That(Codes(Check(slots)), Is.EqualTo(new[] { "2 MAP-E05", "2 MAP-E06" }), "없는 전투는 풀에 넣지 않는다");
        }

        // ---------- V08 독립 반례: 공표 수치와 직접 늘어놓은 계산 ----------

        /// <summary>§6.7.2 "방문 수가 달라질 때의 성립 여부" 표 10행: 검사한 배열, 성립, N 최소·최대, N이 10보다 작은 배열.</summary>
        [TestCase(0, 7, 36, 16, 1, 1, 16)]
        [TestCase(0, 8, 140, 66, 2, 20, 18)]
        [TestCase(0, 9, 450, 414, 2, 400, 54)]
        [TestCase(0, 10, 1302, 1200, 3, 2160, 72)]
        [TestCase(0, 11, 3528, 3360, 6, 9801, 96)]
        [TestCase(1, 7, 24, 8, 1, 1, 8)]
        [TestCase(1, 8, 180, 81, 2, 20, 21)]
        [TestCase(1, 9, 840, 780, 1, 400, 150)]
        [TestCase(1, 10, 3150, 2940, 2, 21600, 194)]
        [TestCase(1, 11, 10416, 9984, 4, 106920, 128)]
        public void EveryArrangement_AgreesWithTheApprovedTableAndWithPlainEnumeration(int shops, int length, int arrangements, int viable, int min, int max, int few)
        {
            var middles = Middles(shops, length - 3);
            Assert.That(middles.Count, Is.EqualTo(arrangements));
            int floor = shops == 0 ? 1 : 2;
            var counts = new List<BigInteger>();
            int warned = 0;
            foreach (string middle in middles)
            {
                var f = Check(floor == 1 ? Run(first: "B" + middle + "RX") : Run(second: "B" + middle + "RX")).Floors[floor - 1];
                int a = (length - 2) / 2; // ⌈(L−3)/2⌉
                string bundleA = middle.Substring(0, a), bundleB = middle.Substring(a);
                long expected = Enumerate(bundleA, bundleB.Contains('R')) * Enumerate(bundleB, true);
                Assert.That(f.LayoutCount, Is.EqualTo(new BigInteger(expected)), middle);
                Assert.That(f.Findings.Select(x => x.Code).Distinct(), Is.EqualTo(expected == 0 ? new[] { "MAP-E04" } : expected < 10 ? new[] { "MAP-W01" } : Array.Empty<string>()), middle);
                if (f.IsViable) counts.Add(f.LayoutCount);
                warned += f.Findings.Count(x => x.Code == "MAP-W01");
            }
            Assert.That((counts.Count, (int)counts.Min(), (int)counts.Max(), warned), Is.EqualTo((viable, min, max, few)));
        }

        /// <summary>정예 1, 중간 휴식 1, 일반 1 이상, 상점 0 또는 1, 나머지 이벤트인 모든 배열.</summary>
        private static List<string> Middles(int shops, int size)
        {
            var found = new List<string>();
            void Fill(string s)
            {
                if (s.Length == size)
                {
                    if (s.Count(c => c == 'E') == 1 && s.Count(c => c == 'R') == 1 && s.Count(c => c == 'S') == shops && s.Contains('B')) found.Add(s);
                    return;
                }
                foreach (char c in "BESRV") Fill(s + c);
            }
            Fill("");
            return found;
        }

        private static readonly Dictionary<(string, bool), long> Enumerated = new Dictionary<(string, bool), long>();

        /// <summary>규칙 MR-1~4를 문장 그대로 적용해 순열과 2·3갈래 조합을 하나씩 늘어놓는다. 제품 검사의 계산식을 쓰지 않는다.</summary>
        private static long Enumerate(string table, bool noRestAtEnd)
        {
            if (Enumerated.TryGetValue((table, noRestAtEnd), out long known)) return known;
            var all = new HashSet<string>();
            void Permute(string done, string left)
            {
                if (left.Length == 0) all.Add(done);
                for (int i = 0; i < left.Length; i++) Permute(done + left[i], left.Remove(i, 1));
            }
            Permute("", table);
            bool Ok(string p)
            {
                if (p.Contains("RR") || noRestAtEnd && p.EndsWith("R")) return false;
                if (!p.Contains('S')) return true;
                string before = p.Substring(0, p.IndexOf('S')), reference = table.Substring(0, table.IndexOf('S'));
                return before.Count(c => c == 'E') >= reference.Count(c => c == 'E') && before.Count(c => c == 'B') >= reference.Count(c => c == 'B');
            }
            var ok = all.Where(Ok).ToArray();
            long sum = 0;
            for (int i = 0; i < ok.Length; i++)
                for (int j = i + 1; j < ok.Length; j++)
                {
                    if (ok[i][0] == ok[j][0]) continue;
                    sum++;
                    for (int k = j + 1; k < ok.Length; k++) if (ok[k][0] != ok[i][0] && ok[k][0] != ok[j][0]) sum++;
                }
            return Enumerated[(table, noRestAtEnd)] = sum;
        }

        [Test]
        public void LongFloors_AreCountedWithoutEnumeration()
        {
            var r = Check(Run(second: "B" + string.Concat(Enumerable.Repeat("BEVB", 15)) + "SRX"));
            Assert.That(Codes(r), Is.Empty);
            Assert.That(r.Floors[1].LayoutCount, Is.GreaterThan(new BigInteger(long.MaxValue)));
        }

        // ---------- V07 입력 ----------

        private static MapCompositionResult Broken(IEnumerable<MapCompositionSlot> slots)
        {
            var r = Check(slots);
            Assert.That(r.InputIssues, Is.Not.Empty);
            Assert.That((r.IsViable, r.Floors.Count), Is.EqualTo((false, 0)));
            return r;
        }

        [Test]
        public void UnreadableTables_AreNeverViable()
        {
            Broken(null);
            Broken(Array.Empty<MapCompositionSlot>());
            Broken(Run().Where(s => s.Floor != 3));
            Broken(Run().Where(s => s.Floor != 3 || s.Position != 4));
            Broken(Run().Concat(new[] { new MapCompositionSlot(3, 4, "Event") }));
            Broken(Run().Concat(new[] { new MapCompositionSlot(6, 1, "Battle", "ENC.F5.N1") }));
            Broken(Run().Concat(new[] { new MapCompositionSlot(0, 1, "Battle", "ENC.F5.N1") }));
            Broken(Run().Concat(new[] { new MapCompositionSlot(3, 0, "Event") }));
            Broken(Run().Concat(new MapCompositionSlot[] { null }));
            Broken(Replace(Run(), 3, 4, "battle", null));
            Broken(Replace(Run(), 3, 4, null, null));
            Broken(Replace(Run(), 3, 4, "Event", "ENC.F3.N1"));
        }

        [Test]
        public void EveryInputProblemIsListed()
        {
            var r = Broken(Replace(Replace(Run().Where(s => s.Floor != 5).ToList(), 2, 3, "Camp", null), 3, 6, "Shop", "ENC.F3.N1"));
            Assert.That(r.InputIssues.Count, Is.EqualTo(3), string.Join("\n", r.InputIssues));
        }

        [Test]
        public void MissingApprovedShopCount_IsAnInputProblem()
        {
            var r = MapCompositionCheck.Check(Run(), Encounters, new Dictionary<int, int> { [1] = 0, [2] = 1, [3] = 1, [4] = 1 });
            Assert.That(r.InputIssues, Has.Count.EqualTo(1));
            Assert.That(r.IsViable, Is.False);
        }

        private static string Row(int floor, int position, string kind, string encounter) =>
            "{\"id\":\"NODE.F" + floor + ".P" + position + "\",\"displayName\":\"칸\",\"floor\":" + floor + ",\"position\":" + position + ",\"kind\":\"" + kind + "\""
            + (encounter == null ? "" : ",\"encounterId\":\"" + encounter + "\"") + "}";

        private static string JsonOf(IEnumerable<MapCompositionSlot> slots) => "{\"source\":\"후보\",\"rows\":[" + string.Join(",", slots.Select(s => Row(s.Floor, s.Position, s.Kind, s.EncounterId))) + "]}";

        [Test]
        public void CandidateJson_UsesTheOfficialTableFormat()
        {
            var issues = new List<string>();
            string official = File.ReadAllText(Path.Combine(DesignDataFiles.FindOfficial(), "MapSlotTemplate.json"));
            var slots = MapCompositionInput.Parse(official, issues);
            Assert.That(issues, Is.Empty);
            string Text(IEnumerable<MapCompositionSlot> all) => string.Join("\n", all.OrderBy(s => s.Floor).ThenBy(s => s.Position).Select(s => s.Floor + "|" + s.Position + "|" + s.Kind + "|" + s.EncounterId));
            Assert.That(Text(slots), Is.EqualTo(Text(MapCompositionInput.SlotsOf(Catalog))));
            Assert.That(slots, Has.Count.EqualTo(45));
        }

        [TestCase("\"floor\":2,\"position\":3", "\"floor\":2.5,\"position\":3")]
        [TestCase("\"floor\":2,\"position\":3", "\"floor\":\"2\",\"position\":3")]
        [TestCase("\"floor\":2,\"position\":3", "\"position\":3")]
        [TestCase("\"floor\":2,\"position\":3", "\"floor\":2,\"position\":null")]
        [TestCase("\"floor\":2,\"position\":3", "\"floor\":2,\"position\":1e99")]
        [TestCase("\"floor\":2,\"position\":3,\"kind\":\"RestOrEvent\"", "\"floor\":2,\"position\":3")]
        [TestCase("\"floor\":2,\"position\":3,\"kind\":\"RestOrEvent\"", "\"floor\":2,\"position\":3,\"kind\":7")]
        [TestCase("\"encounterId\":\"ENC.F2.E1\"", "\"encounterId\":5")]
        [TestCase("\"id\":\"NODE.F2.P3\"", "\"id\":\"NODE.F2.P4\"")]
        [TestCase("\"id\":\"NODE.F2.P3\",", "")]
        [TestCase("\"id\":\"NODE.F2.P3\"", "\"id\":\"NODE.F2.P3\",\"weight\":1")]
        [TestCase("\"id\":\"NODE.F2.P3\"", "\"id\":\"NODE.F2.P3\",\"encounterId\":null")]
        public void CandidateJson_RejectsBadRows(string good, string bad)
        {
            string json = JsonOf(Run());
            Assert.That(json, Does.Contain(good));
            var issues = new List<string>();
            MapCompositionInput.Parse(json.Replace(good, bad), issues);
            Assert.That(issues, Is.Not.Empty);
            Assert.That(issues[0], Does.Contain("F2"), "어느 행인지 알 수 있다");
        }

        // ---------- V09 FV-24: 명령과 재현 가능한 출력 ----------

        private static (int Code, string Out, string Err) Cli(params string[] args)
        {
            var output = new StringWriter();
            var error = new StringWriter();
            int code = Imp096MapCheckCli.Run(new[] { "--imp096-mapcheck" }.Concat(args).ToArray(), output, error);
            return (code, output.ToString(), error.ToString());
        }

        private static (int Code, string Out, string Err) CliWith(string json)
        {
            string file = Path.GetTempFileName();
            try
            {
                File.WriteAllText(file, json);
                return Cli("--composition", file);
            }
            finally { File.Delete(file); }
        }

        [Test]
        public void Cli_OfficialComposition_PassesAndRecordsTheFv24Items()
        {
            var first = Cli();
            Assert.That(first.Code, Is.Zero, first.Err);
            Assert.That(Cli().Out, Is.EqualTo(first.Out), "같은 입력은 같은 출력이다");
            var root = JsonDocument.Parse(first.Out).RootElement;
            Assert.That(root.GetProperty("verdict").GetString(), Is.EqualTo("VIABLE"));
            Assert.That(root.GetProperty("mapErrorCount").GetInt32(), Is.Zero);
            Assert.That(root.GetProperty("mapWarningCount").GetInt32(), Is.Zero);
            Assert.That(root.GetProperty("contentFingerprint").GetString(), Is.EqualTo("9dfbde9774018daee13fb9d773f5867767b78cabb5d9079d86b2ec2d10d20b9b"));
            Assert.That(root.GetProperty("fv24Approval").GetString(), Is.EqualTo("NOT_DECIDED_HERE"));
            var floors = root.GetProperty("floors").EnumerateArray().ToArray();
            Assert.That(floors.Select(f => f.GetProperty("layoutCount").GetInt32()), Is.EqualTo(new[] { 414, 40, 40, 40, 40 }));
            var floor2 = floors[1];
            foreach (var (key, value) in new[] { ("visits", 9), ("battle", 3), ("elite", 1), ("shop", 1), ("rest", 2), ("event", 1), ("boss", 1) })
                Assert.That(floor2.GetProperty(key).GetInt32(), Is.EqualTo(value), key);
            Assert.That(floor2.GetProperty("slots").EnumerateArray().Select(s => s.GetString()), Is.EqualTo(Others.Select(Kind)));
            Assert.That(floor2.GetProperty("battlePool").GetArrayLength(), Is.EqualTo(3));
            Assert.That(floor2.GetProperty("saveImpactReviewRequired").GetBoolean(), Is.False);
        }

        [Test]
        public void Cli_IdentifiesTheCompositionByContentOnly()
        {
            string Hash((int Code, string Out, string Err) r) => JsonDocument.Parse(r.Out).RootElement.GetProperty("compositionSha256").GetString();
            string official = Hash(Cli());
            Assert.That(official, Does.Match("^[0-9a-f]{64}$"));
            Assert.That(Hash(CliWith(JsonOf(Run()))), Is.EqualTo(official));
            Assert.That(Hash(CliWith(JsonOf(Enumerable.Reverse(Run())))), Is.EqualTo(official), "행 순서는 구성이 아니다");
            Assert.That(Hash(CliWith(JsonOf(Run(second: "BBRSEVRX")))), Is.Not.EqualTo(official));
        }

        [Test]
        public void Cli_ExitCodesSeparateWarningsErrorsAndBadInput()
        {
            var warned = CliWith(JsonOf(Run(second: "BBRSEVRX")));
            Assert.That(warned.Code, Is.Zero);
            var root = JsonDocument.Parse(warned.Out).RootElement;
            Assert.That(root.GetProperty("verdict").GetString(), Is.EqualTo("VIABLE_WITH_WARNING"));
            Assert.That(root.GetProperty("floors")[1].GetProperty("saveImpactReviewRequired").GetBoolean(), Is.True, "L ≠ 9");
            Assert.That(warned.Err, Does.Contain("MAP-W01"));

            var rejected = CliWith(JsonOf(Run(second: "BBEVRSRX")));
            Assert.That(rejected.Code, Is.EqualTo(2));
            root = JsonDocument.Parse(rejected.Out).RootElement;
            Assert.That(root.GetProperty("verdict").GetString(), Is.EqualTo("NOT_VIABLE"));
            var finding = root.GetProperty("floors")[1].GetProperty("findings")[0];
            Assert.That((finding.GetProperty("code").GetString(), finding.GetProperty("bundle").GetString()), Is.EqualTo(("MAP-E04", "B")));
            Assert.That(rejected.Err, Does.Contain("MAP-E04"));

            foreach (string bad in new[] { "", "[]", "{\"rows\":{}}", "{\"rows\":[]}", "{\"rows\":[1]}", JsonOf(Run()) + "x", JsonOf(Run().Skip(1)) })
            {
                var r = CliWith(bad);
                Assert.That(r.Code, Is.EqualTo(3), bad.Length > 40 ? bad.Substring(0, 40) : bad);
                Assert.That(JsonDocument.Parse(r.Out).RootElement.GetProperty("verdict").GetString(), Is.EqualTo("INVALID_INPUT"));
                Assert.That(r.Err, Is.Not.Empty);
            }
        }

        [Test]
        public void Cli_BadOptionsAndWrittenFile()
        {
            foreach (var bad in new[] { new[] { "--composition" }, new[] { "--unknown" }, new[] { "--composition", Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")) } })
                Assert.That(Cli(bad).Code, Is.EqualTo(3), string.Join(" ", bad));
            string file = Path.GetTempFileName();
            try
            {
                var r = Cli("--output", file);
                Assert.That(r.Code, Is.Zero);
                Assert.That(File.ReadAllText(file) + Environment.NewLine, Is.EqualTo(Cli().Out));
                Assert.That(r.Out, Does.Contain("VIABLE"));
            }
            finally { File.Delete(file); }
        }
    }
}
