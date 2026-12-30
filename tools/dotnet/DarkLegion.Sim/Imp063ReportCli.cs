using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace DarkLegion.Sim
{
    /// <summary>
    /// `--imp063-report` 명령 (PM-F09). 진입점에서 떼어 두어, 보고서가 내놓은 재현 명령을 시험이 그대로 다시 넣어 볼 수 있게 한다.
    /// 종료 코드: 0 정상, 2 측정 무효, 3 옵션 오류.
    /// </summary>
    public static class Imp063ReportCli
    {
        public const string CommandPrefix = "dotnet run --project tools/dotnet/DarkLegion.Sim -- ";

        /// <summary>CLI가 받는 범위 이름. enum 이름을 그대로 찍으면 다시 넣을 수 없는 명령이 된다.</summary>
        public static string ScopeArgument(OfficialSimScope scope)
        {
            switch (scope)
            {
                case OfficialSimScope.SingleBattle: return "battle";
                case OfficialSimScope.UpToFloor: return "floor";
                case OfficialSimScope.FullRun: return "full";
                default: throw new ArgumentOutOfRangeException(nameof(scope));
            }
        }

        public static string BuildStatsCommand(long seedStart, int seedCount, OfficialSimScope scope, int maxFloor) =>
            CommandPrefix + string.Format(CultureInfo.InvariantCulture,
                "--imp063-report --mode stats --seed {0} --count {1} --scope {2} --max-floor {3}", seedStart, seedCount, ScopeArgument(scope), maxFloor);

        public static int Run(string[] args, TextWriter output, TextWriter error)
        {
            string mode = "dlhbe";
            string outputPath = null;
            long seedStart = 2026L;
            int seedCount = 1;
            int maxFloor = 1;
            var scope = OfficialSimScope.UpToFloor;
            var inv = CultureInfo.InvariantCulture;

            for (int i = 1; i < args.Length; i++)
            {
                if (args[i] == "--mode" && i + 1 < args.Length) mode = args[++i];
                else if (args[i] == "--output" && i + 1 < args.Length) outputPath = args[++i];
                else if (args[i] == "--seed" && i + 1 < args.Length && long.TryParse(args[++i], NumberStyles.AllowLeadingSign, inv, out long s)) seedStart = s;
                else if (args[i] == "--count" && i + 1 < args.Length && int.TryParse(args[++i], NumberStyles.None, inv, out int c) && c >= 1) seedCount = c;
                else if (args[i] == "--max-floor" && i + 1 < args.Length && int.TryParse(args[++i], NumberStyles.None, inv, out int mf) && mf >= 1 && mf <= 5) maxFloor = mf;
                else if (args[i] == "--scope" && i + 1 < args.Length)
                {
                    string sc = args[++i];
                    if (sc == "battle") scope = OfficialSimScope.SingleBattle;
                    else if (sc == "floor") scope = OfficialSimScope.UpToFloor;
                    else if (sc == "full") scope = OfficialSimScope.FullRun;
                    else { error.WriteLine("imp063-report scope는 battle|floor|full 중 하나여야 합니다."); return 3; }
                }
                else { error.WriteLine("알 수 없거나 값이 누락된 imp063-report 옵션: " + args[i]); return 3; }
            }

            string json;
            int exitCode = 0;
            if (mode == "dlhbe")
            {
                var sim = new OfficialCoreSimulator();
                json = DlHbeEvaluator.ToCanonicalJson(DlHbeEvaluator.EvaluateAllStaticGates(sim.Catalog, sim));
            }
            else if (mode == "stats")
            {
                var sim = new OfficialCoreSimulator();
                var seeds = new long[seedCount];
                for (int i = 0; i < seedCount; i++) seeds[i] = seedStart + i;
                var plan = OfficialSeedPlan.CreateGrid(
                    "cli-imp063-stats",
                    new[] { "NEC", "ELE", "BEA", "HOL" },
                    new[] { OfficialStrategyPolicyIds.Tempo, OfficialStrategyPolicyIds.Survive, OfficialStrategyPolicyIds.Synergy },
                    seeds,
                    scope,
                    maxFloor,
                    OfficialSeedSetKind.TestOnly,
                    isOfficialSeedSet: false,
                    note: "CLI test seed execution (not official 60,000-run balance measurement)");
                var report = OfficialStatisticsEngine.Evaluate(new OfficialStatisticsEvaluationRequest
                {
                    RequestId = "cli-imp063-stats",
                    Catalog = sim.Catalog,
                    SeedPlan = plan,
                    Inputs = OfficialStatisticsRunner.ExecuteSeedPlan(plan, sim),
                    ReproductionRecipe = BuildStatsCommand(seedStart, seedCount, scope, maxFloor)
                });
                json = OfficialStatisticsEngine.ToCanonicalJson(report, includeNonDeterministicMetadata: false);
                if (!report.Population.IsMeasurementValid) exitCode = 2;
            }
            else
            {
                error.WriteLine("imp063-report --mode 는 dlhbe|stats 중 하나여야 합니다.");
                return 3;
            }

            if (!string.IsNullOrWhiteSpace(outputPath))
            {
                File.WriteAllText(outputPath, json, new UTF8Encoding(false));
                output.WriteLine($"imp063-report mode={mode} valid={(exitCode == 0)} written={outputPath} bytes={Encoding.UTF8.GetByteCount(json).ToString(inv)}");
            }
            else
            {
                output.WriteLine(json);
            }
            return exitCode;
        }
    }
}
