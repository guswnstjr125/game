using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    /// <summary>
    /// `--imp096-mapcheck` 명령. 현행 공식 구성 또는 후보 구성의 MAP-E01~E06·MAP-W01과 FV-24가 기록할 층별 항목을 낸다.
    /// 종료 코드: 0 성립(경고 포함), 2 불성립, 3 옵션·입력 오류. FV-24 승인은 여기서 정하지 않는다.
    /// </summary>
    public static class Imp096MapCheckCli
    {
        public static int Run(string[] args, TextWriter output, TextWriter error)
        {
            string composition = null, path = null;
            for (int i = 1; i < args.Length; i++)
            {
                bool hasValue = i + 1 < args.Length;
                if (args[i] == "--composition" && hasValue) composition = args[++i];
                else if (args[i] == "--output" && hasValue) path = args[++i];
                else { error.WriteLine("알 수 없거나 값이 없는 imp096-mapcheck 옵션: " + args[i]); return 3; }
            }

            string candidate = null;
            if (composition != null)
            {
                try { candidate = File.ReadAllText(composition); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
                {
                    error.WriteLine("구성표를 읽지 못했습니다: " + ex.Message);
                    return 3;
                }
            }

            var catalog = DesignDataFiles.LoadOfficial();
            var issues = new List<string>();
            var slots = candidate == null ? MapCompositionInput.SlotsOf(catalog) : MapCompositionInput.Parse(candidate, issues);
            var result = issues.Count > 0
                ? new MapCompositionResult { InputIssues = issues }
                : MapCompositionCheck.Check(slots, MapCompositionInput.EncountersOf(catalog), MapCompositionInput.ApprovedShopsOf(catalog));

            string verdict = result.InputIssues.Count > 0 ? "INVALID_INPUT" : !result.IsViable ? "NOT_VIABLE" : result.WarningCount > 0 ? "VIABLE_WITH_WARNING" : "VIABLE";
            string json = ToJson(result, verdict, candidate == null ? "OFFICIAL" : "CANDIDATE", slots, catalog.ContentFingerprint);
            string summary = "imp096-mapcheck verdict=" + verdict + " mapErrors=" + result.ErrorCount + " mapWarnings=" + result.WarningCount + " inputIssues=" + result.InputIssues.Count;
            if (string.IsNullOrWhiteSpace(path))
            {
                output.WriteLine(json);
                error.WriteLine(summary); // 표준 출력은 JSON 그대로 둔다.
            }
            else
            {
                File.WriteAllText(path, json, new UTF8Encoding(false));
                output.WriteLine(summary + " written=" + path);
            }
            foreach (string issue in result.InputIssues) error.WriteLine("입력 오류 " + issue);
            foreach (var finding in result.Findings) error.WriteLine(finding);
            return result.InputIssues.Count > 0 ? 3 : result.IsViable ? 0 : 2;
        }

        private static string ToJson(MapCompositionResult result, string verdict, string source, IEnumerable<MapCompositionSlot> slots, string fingerprint)
        {
            var body = new
            {
                item = "IMP-096",
                contract = "REVISION-DESIGN-01 EXEC-03 f68bd396 §6.7.1~§6.7.4",
                source,
                compositionSha256 = result.InputIssues.Count > 0 ? null : Sha256Of(slots),
                contentFingerprint = fingerprint,
                verdict,
                mapErrorCount = result.ErrorCount,
                mapWarningCount = result.WarningCount,
                fv24Approval = "NOT_DECIDED_HERE",
                inputIssues = result.InputIssues,
                floors = result.Floors.Select(f => new
                {
                    floor = f.Floor,
                    viable = f.IsViable,
                    visits = f.Length,
                    battle = f.CountOf(MapCompositionCheck.Battle),
                    elite = f.CountOf(MapCompositionCheck.Elite),
                    shop = f.CountOf(MapCompositionCheck.Shop),
                    rest = f.CountOf(MapCompositionCheck.Rest),
                    @event = f.CountOf(MapCompositionCheck.Event),
                    boss = f.CountOf(MapCompositionCheck.Boss),
                    saveImpactReviewRequired = f.Length != RunMap.NodesPerFloor, // §9.4: 현행 저장은 층당 9칸을 전제한다
                    slots = f.Kinds,
                    battlePool = f.BattlePool,
                    elitePool = f.ElitePool,
                    bossPool = f.BossPool,
                    layoutCount = Number(f.LayoutCount),
                    layouts = f.Layouts.Select(l => new
                    {
                        restPosition = l.RestPosition == 0 ? (int?)null : l.RestPosition,
                        bundleA = l.BundleA,
                        bundleB = l.BundleB,
                        combinationsA = Number(l.CombinationsA),
                        combinationsB = Number(l.CombinationsB),
                        count = Number(l.Count)
                    }),
                    findings = f.Findings.Select(x => new { code = x.Code, severity = x.IsError ? "ERROR" : "WARNING", positions = x.Positions, bundle = x.Bundle, rules = x.Rules, reason = x.Reason })
                })
            };
            return JsonSerializer.Serialize(body, new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }).Replace("\r\n", "\n");
        }

        private static JsonNode Number(BigInteger value) => JsonNode.Parse(value.ToString());

        /// <summary>층·위치·종류·전투만으로 만든 구성 식별값. 행 순서와 표시 이름은 넣지 않는다.</summary>
        private static string Sha256Of(IEnumerable<MapCompositionSlot> slots) =>
            OfficialStateComparer.ComputeSha256(string.Concat(slots.OrderBy(s => s.Floor).ThenBy(s => s.Position).Select(s => s.Floor + "|" + s.Position + "|" + s.Kind + "|" + s.EncounterId + "\n")));
    }
}
