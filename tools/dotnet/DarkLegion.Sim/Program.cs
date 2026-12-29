using System;

namespace DarkLegion.Sim
{
    public static class Program
    {
        public static int Main(string[] args)
        {
            if (args.Length == 1 && (args[0] == "--help" || args[0] == "-h"))
            {
                Console.WriteLine(Help());
                return 0;
            }
            if (args.Length > 0 && args[0] == "--official")
            {
                return RunOfficialCli(args);
            }
            if (args.Length > 0 && args[0] == "--imp063-report")
            {
                return RunImp063ReportCli(args);
            }
            string error;
            SimOptions options = SimOptions.Parse(args, out error);
            if (options == null)
            {
                Console.Error.WriteLine(error);
                return 3;
            }
            try
            {
                if (!options.IsBatch)
                {
                    SimReport report = new RunSimulator().Run(options);
                    report.Write(options.OutputPath);
                    if (options.CsvPath != null)
                    {
                        var one = new SimBatch { Scope = options.Scope, MaxFloor = options.MaxFloor, SeedStart = options.Seed, Count = 1 };
                        one.Runs.Add(report);
                        one.WriteCsv(options.CsvPath);
                    }
                    Console.WriteLine(report.Summary());
                    return report.ExitCode;
                }
                SimBatch batch = SimBatch.Execute(options);
                batch.Write(options.OutputPath);
                if (options.CsvPath != null) batch.WriteCsv(options.CsvPath);
                Console.WriteLine(batch.Totals());
                return batch.ExitCode;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("출력을 쓰지 못했습니다: " + ex.Message);
                return 3;
            }
        }

        private static int RunOfficialCli(string[] args)
        {
            string classId = "NEC";
            long seed = 2026L;
            var scope = OfficialSimScope.SingleBattle;
            int maxFloor = 1;
            string policyId = "test-minimal-deterministic";
            for (int i = 1; i < args.Length; i++)
            {
                if (args[i] == "--class" && i + 1 < args.Length) classId = args[++i];
                else if (args[i] == "--seed" && i + 1 < args.Length && long.TryParse(args[++i], out long parsedSeed)) seed = parsedSeed;
                else if (args[i] == "--scope" && i + 1 < args.Length)
                {
                    string s = args[++i];
                    if (s == "battle") scope = OfficialSimScope.SingleBattle;
                    else if (s == "floor") scope = OfficialSimScope.UpToFloor;
                    else if (s == "full") scope = OfficialSimScope.FullRun;
                    else { Console.Error.WriteLine("official scope는 battle|floor|full 중 하나여야 합니다."); return 3; }
                }
                else if (args[i] == "--max-floor" && i + 1 < args.Length && int.TryParse(args[++i], out int parsedFloor)) maxFloor = parsedFloor;
                else if (args[i] == "--policy" && i + 1 < args.Length) policyId = args[++i];
                else { Console.Error.WriteLine("알 수 없거나 값이 누락된 official 옵션: " + args[i]); return 3; }
            }
            var sim = new OfficialCoreSimulator();
            IOfficialSimulationPolicy policy;
            try
            {
                policy = OfficialStrategyPolicies.Create(policyId, sim.Catalog);
            }
            catch (ArgumentException ex)
            {
                Console.Error.WriteLine(ex.Message);
                return 3;
            }
            var res = sim.Run(new OfficialSimRequest
            {
                ClassId = classId,
                Seed = seed,
                Scope = scope,
                MaxFloor = maxFloor
            }, policy);
            Console.WriteLine(
                $"official class={res.ClassId} seed={res.Seed} policy={res.PolicyId} policy_ver={res.PolicyVersion} outcome={res.Outcome} "
                + $"classification={res.Classification} reason={res.EndReason} floor={res.FloorReached} "
                + $"nodes={res.NodesCompleted} next={res.FinalNodeId} hp={res.FinalHp}/{res.FinalMaxHp} "
                + $"gold={res.FinalGold} battles={res.Battles.Count} illegal={res.IllegalCommandAttempts} hash={res.FinalStateHash} fp={res.ContentFingerprint}");
            if (res.Outcome == OfficialSimOutcome.Victory || res.Outcome == OfficialSimOutcome.ScopeCompleted) return 0;
            if (res.Outcome == OfficialSimOutcome.Defeat || res.Outcome == OfficialSimOutcome.Forfeited) return 1;
            if (res.Outcome == OfficialSimOutcome.Unfinished) return 2;
            return 3;
        }

        private static int RunImp063ReportCli(string[] args)
        {
            string mode = "dlhbe";
            string outputPath = null;
            long seedStart = 2026L;
            int seedCount = 1;
            int maxFloor = 1;
            var scope = OfficialSimScope.UpToFloor;

            for (int i = 1; i < args.Length; i++)
            {
                if (args[i] == "--mode" && i + 1 < args.Length) mode = args[++i];
                else if (args[i] == "--output" && i + 1 < args.Length) outputPath = args[++i];
                else if (args[i] == "--seed" && i + 1 < args.Length && long.TryParse(args[++i], out long s)) seedStart = s;
                else if (args[i] == "--count" && i + 1 < args.Length && int.TryParse(args[++i], out int c) && c >= 1) seedCount = c;
                else if (args[i] == "--max-floor" && i + 1 < args.Length && int.TryParse(args[++i], out int mf) && mf >= 1 && mf <= 5) maxFloor = mf;
                else if (args[i] == "--scope" && i + 1 < args.Length)
                {
                    string sc = args[++i];
                    if (sc == "battle") scope = OfficialSimScope.SingleBattle;
                    else if (sc == "floor") scope = OfficialSimScope.UpToFloor;
                    else if (sc == "full") scope = OfficialSimScope.FullRun;
                    else { Console.Error.WriteLine("imp063-report scope는 battle|floor|full 중 하나여야 합니다."); return 3; }
                }
                else { Console.Error.WriteLine("알 수 없거나 값이 누락된 imp063-report 옵션: " + args[i]); return 3; }
            }

            var sim = new OfficialCoreSimulator();
            string json;
            int exitCode = 0;
            if (mode == "dlhbe")
            {
                var dlReport = DlHbeEvaluator.EvaluateAllStaticGates(sim.Catalog, sim);
                json = DlHbeEvaluator.ToCanonicalJson(dlReport);
            }
            else if (mode == "stats")
            {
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
                var runs = OfficialStatisticsRunner.ExecuteSeedPlan(plan, sim);
                var report = OfficialStatisticsEngine.Evaluate(new OfficialStatisticsEvaluationRequest
                {
                    RequestId = "cli-imp063-stats",
                    Catalog = sim.Catalog,
                    SeedPlan = plan,
                    Inputs = runs,
                    ReproductionRecipe = $"dotnet run --project tools/dotnet/DarkLegion.Sim -- --imp063-report --mode stats --seed {seedStart} --count {seedCount} --scope {scope} --max-floor {maxFloor}"
                });
                json = OfficialStatisticsEngine.ToCanonicalJson(report, includeNonDeterministicMetadata: false);
                if (!report.Population.IsMeasurementValid) exitCode = 2;
            }
            else
            {
                Console.Error.WriteLine("imp063-report --mode 는 dlhbe|stats 중 하나여야 합니다.");
                return 3;
            }

            if (!string.IsNullOrWhiteSpace(outputPath))
            {
                System.IO.File.WriteAllText(outputPath, json, new System.Text.UTF8Encoding(false));
                Console.WriteLine($"imp063-report mode={mode} valid={(exitCode == 0)} written={outputPath} bytes={json.Length}");
            }
            else
            {
                Console.WriteLine(json);
            }
            return exitCode;
        }

        static string Help()
        {
            return "DarkLegion.Sim — 헤드리스 시뮬레이터\n"
                + "dotnet run --project tools/dotnet/DarkLegion.Sim -- --class NEC --seed 2026 --scope battle --output <파일>\n"
                + "dotnet run --project tools/dotnet/DarkLegion.Sim -- --class ALL --seed 2026 --count 10 --scope floor --max-floor 1 --output <파일> --csv <파일>\n"
                + "--class NEC|ELE|BEA|HOL|ALL   필수. ALL은 네 클래스가 같은 시드 목록을 순서대로 돈다\n"
                + "--scope battle|floor          필수. battle은 첫 전투와 보상, floor는 요청 층까지\n"
                + "--seed <정수>                 시작 시드. 기본 2026. count만큼 연속 정수\n"
                + "--count 1~1000                클래스별 반복. 기본 1\n"
                + "--max-floor 1~5               기본 1\n"
                + "--max-turns 1~30              기본 30. 30 미만이면 TurnBudget\n"
                + "--max-actions 1~40            기본 40. 40 미만으로 턴이 막히면 ActionBudget\n"
                + "--output <파일>               필수. 있으면 덮어쓴다. QA·사용자 저장은 거부\n"
                + "--csv <파일>                  클래스별 집계. 없으면 만들지 않는다\n"
                + "--policy <이름>               기본 nec-bot. common-v1, class-v1, nec-v1, ele-v1, bea-v1, hol-v1, greedy, random, ele-guard-v1\n"
                + "                              ele-guard-v1은 정령사 비교용이다. 공격 예고가 있으면 방어·화염 장벽을 먼저 고른다\n"
                + "                              class-v1은 클래스별 전략으로 바뀐다. 정책 난수는 전투 난수와 분리된다\n"
                + "--verbose                     노드 로그\n"
                + "--metrics                    카드 사용, 사망, 화상·독 피해, 큐 한도를 JSON과 CSV에 넣는다\n"
                + "                              없으면 출력 형식은 이전과 같다. nec-bot의 카드별 횟수는 미수집\n"
                + "단일 실행 JSON은 --metrics가 없으면 이전과 같다. count>1 또는 ALL은 실행 목록과 집계 JSON이다.\n"
                + "종료 코드: 0 전부 완료·런 승리, 1 규칙상 패배가 있음, 2 패배 없이 중단, 3 입력·오류\n"
                + "5층 클리어율은 max-floor 5인 floor 실행에서만 계산한다. 순 HP는 피해 총량이 아니다.\n"
                + "--metrics의 directDamage는 플레이어가 실제로 잃은 HP, heal은 적용된 회복, overheal은 상한으로 잘린 회복이다.\n"
                + "cardDamage는 카드가 직접 넣은 피해만 담는다. 지속 피해·연쇄·소환수 공격은 카드에 넣지 않는다.\n"
                + "tokenSummons는 놓인 토큰 수, revives는 부활 성공 수다. 층·노드 합계는 metrics.floors와 metrics.nodes에 있다.";
        }
    }
}
