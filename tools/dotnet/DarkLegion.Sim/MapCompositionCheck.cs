using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace DarkLegion.Sim
{
    /// <summary>층별 구성표의 칸 하나. Kind는 공식 MapSlotTemplate.kind와 같은 문자열이다.</summary>
    public sealed class MapCompositionSlot
    {
        public int Floor { get; }
        public int Position { get; }
        public string Kind { get; }
        public string EncounterId { get; }

        public MapCompositionSlot(int floor, int position, string kind, string encounterId = null)
        {
            Floor = floor;
            Position = position;
            Kind = kind;
            EncounterId = encounterId;
        }
    }

    /// <summary>공식 인카운터의 층과 그 인카운터를 놓을 수 있는 칸 종류(Battle·Elite·Boss).</summary>
    public sealed class MapEncounterInfo
    {
        public int Floor { get; }
        public string SlotKind { get; }

        public MapEncounterInfo(int floor, string slotKind)
        {
            Floor = floor;
            SlotKind = slotKind;
        }
    }

    /// <summary>판정 하나. Code는 MAP-E01~E06 또는 MAP-W01이다.</summary>
    public sealed class MapCompositionFinding
    {
        public string Code { get; }
        public int Floor { get; }
        /// <summary>걸린 위치. 층 전체의 문제면 비어 있다.</summary>
        public IReadOnlyList<int> Positions { get; }
        /// <summary>MAP-E04에서만 "A" 또는 "B".</summary>
        public string Bundle { get; }
        /// <summary>MAP-E04에서만. 조합을 막는 규칙. 항목 하나하나가 그것만 없어도 조합이 생기는 규칙이며, "MR-1+MR-3"은 둘이 함께 막는다는 뜻이다.</summary>
        public IReadOnlyList<string> Rules { get; }
        public string Reason { get; }
        public bool IsError => Code != MapCompositionCheck.W01;

        internal MapCompositionFinding(string code, int floor, string reason, IReadOnlyList<int> positions = null, string bundle = null, IReadOnlyList<string> rules = null)
        {
            Code = code;
            Floor = floor;
            Reason = reason;
            Positions = positions ?? Array.Empty<int>();
            Bundle = bundle;
            Rules = rules ?? Array.Empty<string>();
        }

        public override string ToString() => Code + " " + Floor + "층: " + Reason;
    }

    /// <summary>중간 휴식 위치가 정해진 한 경우의 묶음과 조합 수.</summary>
    public sealed class MapCompositionLayout
    {
        /// <summary>휴식/이벤트 후보 가운데 휴식이 된 위치. 후보 칸이 없으면 0.</summary>
        public int RestPosition { get; internal set; }
        public IReadOnlyList<string> BundleA { get; internal set; }
        public IReadOnlyList<string> BundleB { get; internal set; }
        public BigInteger CombinationsA { get; internal set; }
        public BigInteger CombinationsB { get; internal set; }
        public BigInteger Count => CombinationsA * CombinationsB;
    }

    public sealed class MapCompositionFloor
    {
        public int Floor { get; internal set; }
        /// <summary>L. 층별 방문 노드 수.</summary>
        public int Length { get; internal set; }
        /// <summary>위치 1부터 L까지의 칸 종류.</summary>
        public IReadOnlyList<string> Kinds { get; internal set; }
        public IReadOnlyList<string> BattlePool { get; internal set; }
        public IReadOnlyList<string> ElitePool { get; internal set; }
        public IReadOnlyList<string> BossPool { get; internal set; }
        public IReadOnlyList<MapCompositionLayout> Layouts { get; internal set; }
        public IReadOnlyList<MapCompositionFinding> Findings { get; internal set; }
        /// <summary>N. 층 배치 수.</summary>
        public BigInteger LayoutCount => Layouts.Aggregate(BigInteger.Zero, (sum, l) => sum + l.Count);
        public bool IsViable => !Findings.Any(f => f.IsError);

        /// <summary>한 경로가 만나는 그 종류의 수. 휴식/이벤트 후보는 하나가 휴식, 나머지가 이벤트다.</summary>
        public int CountOf(string kind)
        {
            int open = Kinds.Count(k => k == MapCompositionCheck.RestOrEvent), rests = Math.Min(open, 1);
            int extra = kind == MapCompositionCheck.Rest ? rests : kind == MapCompositionCheck.Event ? open - rests : 0;
            return Kinds.Count(k => k == kind) + extra;
        }
    }

    public sealed class MapCompositionResult
    {
        /// <summary>구성표로 읽을 수 없는 입력. 하나라도 있으면 층을 판정하지 않고 성립으로 보지 않는다.</summary>
        public IReadOnlyList<string> InputIssues { get; internal set; } = Array.Empty<string>();
        public IReadOnlyList<MapCompositionFloor> Floors { get; internal set; } = Array.Empty<MapCompositionFloor>();
        public IEnumerable<MapCompositionFinding> Findings => Floors.SelectMany(f => f.Findings);
        public int ErrorCount => Findings.Count(f => f.IsError);
        public int WarningCount => Findings.Count(f => !f.IsError);
        public bool IsViable => InputIssues.Count == 0 && Floors.Count == MapCompositionCheck.FloorCount && Floors.All(f => f.IsViable);
    }

    /// <summary>
    /// 맵 구성 성립 검사 (IMP-096). 근거는 승인 상세 설계(f68bd396) §6.7.1~§6.7.4이며, 층별 구성표가 분기 맵으로 만들어질 수 있는지만 판정한다.
    /// 맵을 만들거나 규칙을 풀어 통과시키지 않는다. MS-09 생성기가 그대로 쓸 수 있도록 이 파일은 표준 라이브러리만 쓴다.
    /// </summary>
    public static class MapCompositionCheck
    {
        public const string E01 = "MAP-E01", E02 = "MAP-E02", E03 = "MAP-E03", E04 = "MAP-E04", E05 = "MAP-E05", E06 = "MAP-E06", W01 = "MAP-W01";
        public const string Battle = "Battle", Elite = "Elite", Shop = "Shop", Rest = "Rest", Event = "Event", Boss = "Boss", RestOrEvent = "RestOrEvent";
        public const int FloorCount = 5;
        private const int MinimumLength = 7, MinimumVariety = 10;
        private const string Mr1 = "MR-1", Mr2 = "MR-2", Mr3 = "MR-3", Mr4 = "MR-4";

        private static readonly string[] Kinds = { Battle, Elite, Shop, Rest, Event, Boss, RestOrEvent };

        private static bool IsCombat(string kind) => kind == Battle || kind == Elite || kind == Boss;

        /// <summary>MAP-W01의 경계. 성립한 층의 배치 수 N이 10보다 작으면 다양성이 부족하다.</summary>
        public static bool LacksVariety(BigInteger layoutCount) => layoutCount < MinimumVariety;

        /// <param name="slots">다섯 층의 구성표. 순서는 상관없다.</param>
        /// <param name="encounters">공식 인카운터. 칸의 encounterId를 여기서 찾는다.</param>
        /// <param name="approvedShops">승인 구성의 층별 상점 수 (MAP-E03). 1층은 이 값과 무관하게 0이어야 한다.</param>
        public static MapCompositionResult Check(IEnumerable<MapCompositionSlot> slots, IReadOnlyDictionary<string, MapEncounterInfo> encounters, IReadOnlyDictionary<int, int> approvedShops)
        {
            if (encounters == null) throw new ArgumentNullException(nameof(encounters));
            if (approvedShops == null) throw new ArgumentNullException(nameof(approvedShops));
            var table = (slots ?? Enumerable.Empty<MapCompositionSlot>()).ToArray();
            var issues = InputIssuesOf(table, approvedShops);
            if (issues.Count > 0) return new MapCompositionResult { InputIssues = issues };
            return new MapCompositionResult
            {
                Floors = table.GroupBy(s => s.Floor).OrderBy(g => g.Key)
                    .Select(g => CheckFloor(g.Key, g.OrderBy(s => s.Position).ToArray(), encounters, approvedShops[g.Key])).ToArray()
            };
        }

        private static List<string> InputIssuesOf(MapCompositionSlot[] table, IReadOnlyDictionary<int, int> approvedShops)
        {
            var issues = new List<string>();
            if (table.Any(s => s == null)) issues.Add("빈 칸 정의가 있습니다.");
            var known = table.Where(s => s != null).ToArray();
            foreach (var s in known)
            {
                string at = "F" + s.Floor + "-P" + s.Position;
                if (s.Floor < 1 || s.Floor > FloorCount) issues.Add(at + ": 층은 1~" + FloorCount + "이어야 합니다.");
                if (!Kinds.Contains(s.Kind)) issues.Add(at + ": 알 수 없는 칸 종류 '" + s.Kind + "'입니다.");
                else if (!IsCombat(s.Kind) && s.EncounterId != null) issues.Add(at + ": 전투가 아닌 칸에는 encounterId를 둘 수 없습니다 (RD-18 §9).");
            }
            for (int floor = 1; floor <= FloorCount; floor++)
            {
                var positions = known.Where(s => s.Floor == floor).Select(s => s.Position).OrderBy(p => p).ToArray();
                if (positions.Length == 0) issues.Add(floor + "층: 칸이 없습니다.");
                else if (!positions.SequenceEqual(Enumerable.Range(1, positions.Length))) issues.Add(floor + "층: 위치가 1부터 빠짐·중복 없이 이어져야 합니다 (" + string.Join(",", positions) + ").");
                if (!approvedShops.ContainsKey(floor)) issues.Add(floor + "층: 승인 구성의 상점 수가 없습니다.");
            }
            return issues;
        }

        private static MapCompositionFloor CheckFloor(int floor, MapCompositionSlot[] slots, IReadOnlyDictionary<string, MapEncounterInfo> encounters, int approvedShops)
        {
            var kinds = slots.Select(s => s.Kind).ToArray();
            int length = kinds.Length;
            var findings = new List<MapCompositionFinding>();
            void Add(string code, string reason, params int[] positions) => findings.Add(new MapCompositionFinding(code, floor, reason, positions));
            string KindAt(int position) => position >= 1 ? kinds[position - 1] : "없음";

            // MAP-E01: 고정 깊이 1·L−1·L과 보스 수
            if (KindAt(1) != Battle) Add(E01, "깊이 1이 일반 전투가 아닙니다 (" + KindAt(1) + ").", 1);
            if (KindAt(length - 1) != Rest) Add(E01, "보스 직전 깊이(L-1 = " + (length - 1) + ")가 휴식으로 정해져 있지 않습니다 (" + KindAt(length - 1) + ").", Math.Max(1, length - 1));
            if (KindAt(length) != Boss) Add(E01, "마지막 깊이 " + length + "가 보스가 아닙니다 (" + KindAt(length) + ").", length);
            var bosses = PositionsOf(slots, Boss);
            if (bosses.Length != 1) Add(E01, "보스가 " + bosses.Length + "개입니다 (1개여야 함).", bosses);

            // MAP-E02: 방문 수
            if (length < MinimumLength) Add(E02, "방문 수가 " + length + "입니다 (" + MinimumLength + " 이상이어야 함).");

            // MAP-E03: 상점 수
            var shops = PositionsOf(slots, Shop);
            int allowedShops = floor == 1 ? 0 : approvedShops;
            if (shops.Length != allowedShops) Add(E03, "상점이 " + shops.Length + "개입니다 (" + (floor == 1 ? "1층은 0개" : "승인 구성은 " + allowedShops + "개") + ").", shops);

            // MAP-E04: 묶음별 갈래 조합
            int a = Math.Max(0, (length - 2) / 2), b = Math.Max(0, length - 3 - a); // a = ⌈(L−3)/2⌉
            var layouts = LayoutsOf(kinds, a, b);
            foreach (var layout in layouts)
            {
                string when = layout.RestPosition == 0 ? "" : " (위치 " + layout.RestPosition + "가 휴식일 때)";
                if (layout.CombinationsA.IsZero) AddBundle("A", layout.BundleA, 2, false, layout.BundleB.Contains(Rest), when);
                if (layout.CombinationsB.IsZero) AddBundle("B", layout.BundleB, 2 + a, true, layout.BundleA.Contains(Rest), when);
            }
            void AddBundle(string name, IReadOnlyList<string> bundle, int start, bool isLast, bool otherHasRest, string when)
            {
                var rules = BlockingRules(bundle, isLast, otherHasRest);
                findings.Add(new MapCompositionFinding(E04, floor, "묶음 " + name + "{" + string.Join(",", bundle) + "}의 허용 갈래 조합이 0입니다" + when + ". 막는 규칙: " + string.Join(", ", rules) + ".",
                    Enumerable.Range(start, bundle.Count).ToArray(), name, rules));
            }

            // MAP-E06: 전투 칸의 인카운터. MAP-E05의 풀에는 쓸 수 있는 인카운터만 넣는다.
            string[] Pool(string kind) => slots.Where(s => s.Kind == kind && EncounterProblem(s, encounters) == null).Select(s => s.EncounterId).Distinct(StringComparer.Ordinal).ToArray();
            var battlePool = Pool(Battle);
            var battles = PositionsOf(slots, Battle);
            if (battlePool.Length == 1 && battles.Length >= 2)
                Add(E05, "일반 전투가 " + battles.Length + "개인데 인카운터가 " + battlePool[0] + " 하나뿐이라 연속 반복을 피할 수 없습니다.", battles);
            foreach (var s in slots.Where(s => IsCombat(s.Kind)))
            {
                string problem = EncounterProblem(s, encounters);
                if (problem != null) Add(E06, "위치 " + s.Position + "(" + s.Kind + "): " + problem, s.Position);
            }

            var result = new MapCompositionFloor
            {
                Floor = floor, Length = length, Kinds = kinds, BattlePool = battlePool, ElitePool = Pool(Elite), BossPool = Pool(Boss), Layouts = layouts, Findings = findings
            };
            // MAP-W01: 성립한 층에서만 본다
            if (findings.Count == 0 && LacksVariety(result.LayoutCount)) Add(W01, "다양성 부족: 배치 수 N = " + result.LayoutCount + " (" + MinimumVariety + " 미만). 사용자 수용 기록이 필요합니다.");
            return result;
        }

        private static int[] PositionsOf(MapCompositionSlot[] slots, string kind) => slots.Where(s => s.Kind == kind).Select(s => s.Position).ToArray();

        private static string EncounterProblem(MapCompositionSlot slot, IReadOnlyDictionary<string, MapEncounterInfo> encounters)
        {
            if (string.IsNullOrEmpty(slot.EncounterId)) return "인카운터 ID가 없습니다.";
            if (!encounters.TryGetValue(slot.EncounterId, out var info)) return "등록되지 않은 인카운터 " + slot.EncounterId + "입니다.";
            if (info.Floor != slot.Floor) return slot.EncounterId + "는 " + info.Floor + "층 전투입니다.";
            if (info.SlotKind != slot.Kind) return slot.EncounterId + "는 " + info.SlotKind + " 전투입니다.";
            return null;
        }

        /// <summary>
        /// 중간 휴식이 놓일 수 있는 경우를 모두 편다 (§6.7.2의 1·2). 두 묶음의 구성이 같아지는 위치는 첫 후보 하나로 센다.
        /// </summary>
        private static IReadOnlyList<MapCompositionLayout> LayoutsOf(string[] kinds, int a, int b)
        {
            var candidates = Enumerable.Range(1, kinds.Length).Where(p => kinds[p - 1] == RestOrEvent).DefaultIfEmpty(0);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var layouts = new List<MapCompositionLayout>();
            foreach (int rest in candidates)
            {
                var drawn = kinds.Select((k, i) => k != RestOrEvent ? k : i + 1 == rest ? Rest : Event).ToArray();
                var bundleA = drawn.Skip(1).Take(a).ToArray();
                var bundleB = drawn.Skip(1 + a).Take(b).ToArray();
                string key = string.Join(",", bundleA.OrderBy(k => k, StringComparer.Ordinal)) + "|" + string.Join(",", bundleB.OrderBy(k => k, StringComparer.Ordinal));
                if (!seen.Add(key)) continue;
                layouts.Add(new MapCompositionLayout
                {
                    RestPosition = rest,
                    BundleA = bundleA,
                    BundleB = bundleB,
                    CombinationsA = Combinations(bundleA, false, bundleB.Contains(Rest), None),
                    CombinationsB = Combinations(bundleB, true, bundleA.Contains(Rest), None)
                });
            }
            return layouts;
        }

        private static readonly string[] None = Array.Empty<string>();

        /// <summary>조합이 0인 까닭. 가장 적은 규칙을 뺐을 때 조합이 생기는 경우를 모두 적는다. 다 빼도 0이면 배열이 하나뿐인 것이다(MR-4).</summary>
        private static IReadOnlyList<string> BlockingRules(IReadOnlyList<string> bundle, bool isLast, bool otherHasRest)
        {
            var bySize = new[]
            {
                new[] { new[] { Mr1 }, new[] { Mr2 }, new[] { Mr3 } },
                new[] { new[] { Mr1, Mr2 }, new[] { Mr1, Mr3 }, new[] { Mr2, Mr3 } },
                new[] { new[] { Mr1, Mr2, Mr3 } }
            };
            foreach (var sets in bySize)
            {
                var blocking = sets.Where(waived => !Combinations(bundle, isLast, otherHasRest, waived).IsZero).Select(waived => string.Join("+", waived)).ToArray();
                if (blocking.Length > 0) return blocking;
            }
            return new[] { Mr4 };
        }

        /// <summary>
        /// 묶음의 허용 갈래 조합 수 (§6.7.2). 허용 순열을 첫 유형별로 세어 2갈래 Σnᵢnⱼ와 3갈래 Σnᵢnⱼn_k를 더한다.
        /// waived는 거부 까닭을 찾을 때만 쓴다. 판정에는 늘 모든 규칙을 적용한다.
        /// </summary>
        private static BigInteger Combinations(IReadOnlyList<string> bundle, bool isLast, bool otherHasRest, string[] waived)
        {
            var types = bundle.Distinct().ToArray();
            var left = types.Select(t => bundle.Count(k => k == t)).ToArray();
            var total = (int[])left.Clone();
            int elite = Array.IndexOf(types, Elite), battle = Array.IndexOf(types, Battle), shop = Array.IndexOf(types, Shop), rest = Array.IndexOf(types, Rest);
            bool keepShopOrder = !waived.Contains(Mr2), keepRestRule = !waived.Contains(Mr3), restMayEnd = !isLast && !otherHasRest;
            // k번째 상점보다 앞에 있어야 하는 정예·일반 수
            var before = bundle.Select((k, i) => (k, i)).Where(x => x.k == Shop).Select(x => (Elites: bundle.Take(x.i).Count(k => k == Elite), Battles: bundle.Take(x.i).Count(k => k == Battle))).ToArray();
            int Used(int type) => type < 0 ? 0 : total[type] - left[type];

            var memo = new Dictionary<string, BigInteger>(StringComparer.Ordinal);
            BigInteger Arrangements(bool afterRest)
            {
                if (left.All(n => n == 0)) return afterRest && keepRestRule && !restMayEnd ? 0 : 1;
                string key = string.Join(",", left) + (afterRest ? "r" : "");
                if (memo.TryGetValue(key, out var known)) return known;
                BigInteger sum = 0;
                for (int t = 0; t < types.Length; t++) sum += StartingWith(t, afterRest);
                return memo[key] = sum;
            }
            BigInteger StartingWith(int t, bool afterRest)
            {
                if (left[t] == 0) return 0;
                if (t == rest && afterRest && keepRestRule) return 0;
                if (t == shop && keepShopOrder && (Used(elite) < before[Used(shop)].Elites || Used(battle) < before[Used(shop)].Battles)) return 0;
                left[t]--;
                var count = Arrangements(t == rest);
                left[t]++;
                return count;
            }

            var first = types.Select((_, t) => StartingWith(t, false)).ToArray();
            if (waived.Contains(Mr1))
            {
                var n = first.Aggregate(BigInteger.Zero, (x, y) => x + y);
                return n * (n - 1) / 2 + n * (n - 1) * (n - 2) / 6;
            }
            BigInteger ones = 0, pairs = 0, triples = 0;
            foreach (var n in first)
            {
                triples += pairs * n;
                pairs += ones * n;
                ones += n;
            }
            return pairs + triples;
        }
    }
}
