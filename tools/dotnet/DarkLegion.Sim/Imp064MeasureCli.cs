using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace DarkLegion.Sim
{
    /// <summary>
    /// `--imp064-measure run|synthetic|check` 명령. run은 묶음을 재어 파일로 남기고 이미 끝난 묶음은 건너뛴다. check는 남긴 기록 전체로 공식 표본 자격을 판정한다. 기준이 다른 묶음·합성 전투와 손상된 기록은 종료 코드 2로 거부한다.
    /// 여러 프로세스로 나눌 때는 모두 같은 옵션에 --worker 번호만 다르게 준다.
    /// 종료 코드: 0 정상, 2 표본 자격 미충족 또는 기준이 다른 묶음, 3 옵션 오류.
    /// </summary>
    public static class Imp064MeasureCli
    {
        public static int Run(string[] args, TextWriter output, TextWriter error)
        {
            var inv = CultureInfo.InvariantCulture;
            string mode = args.Length > 1 ? args[1] : null, directory = null, commit = null, path = null;
            int worker = 0, workers = 1, seedsPerShard = 5, maxShards = int.MaxValue, seeds = 1000;
            var arms = new[] { BalanceArms.Official };
            for (int i = 2; i < args.Length; i += 2)
            {
                string value = i + 1 < args.Length ? args[i + 1] : null;
                bool number = int.TryParse(value, NumberStyles.None, inv, out int n);
                if (args[i] == "--dir" && value != null) directory = value;
                else if (args[i] == "--commit" && value != null) commit = value;
                else if (args[i] == "--output" && value != null) path = value;
                else if (args[i] == "--arm" && value != null && value.Split(',').All(a => BalanceArms.Find(a) != null)) arms = value.Split(',').Select(BalanceArms.Find).ToArray();
                else if (args[i] == "--seeds" && number && n >= 1) seeds = n;
                else if (args[i] == "--worker" && number) worker = n;
                else if (args[i] == "--workers" && number && n >= 1) workers = n;
                else if (args[i] == "--seeds-per-shard" && number && n >= 1) seedsPerShard = n;
                else if (args[i] == "--max-shards" && number) maxShards = n;
                else { error.WriteLine("알 수 없거나 값이 잘못된 imp064-measure 옵션: " + args[i]); return 3; }
            }
            if ((mode != "run" && mode != "check" && mode != "synthetic") || directory == null || (mode != "check" && commit == null) || worker >= workers)
            {
                error.WriteLine("사용: --imp064-measure run|synthetic --dir <폴더> --commit <기준 커밋> [--arm <측정군,...> --seeds n] [--worker i --workers n] [--seeds-per-shard n] [--max-shards n] | check --dir <폴더> [--arm <측정군>] [--output <파일>]");
                return 3;
            }

            if (mode == "run")
            {
                Directory.CreateDirectory(directory);
                int measured = 0;
                try
                {
                    foreach (var shard in arms.SelectMany(a => BalanceMeasurement.PlanArm(a, seeds, seedsPerShard)).Where((s, i) => i % workers == worker))
                    {
                        if (measured >= maxShards) break;
                        if (BalanceMeasurement.RunShard(shard, directory, commit) == BalanceShardStatus.AlreadyComplete) continue;
                        measured++;
                        output.WriteLine(DateTime.Now.ToString("HH:mm:ss", inv) + " " + shard.Key);
                    }
                }
                catch (InvalidDataException ex) { error.WriteLine(ex.Message); return 2; }
                output.WriteLine("worker " + worker.ToString(inv) + " done measured=" + measured.ToString(inv));
                return 0;
            }

            if (mode == "synthetic")
            {
                Directory.CreateDirectory(directory);
                var simulator = new OfficialCoreSimulator();
                try
                {
                    foreach (var cell in BalanceSyntheticBattles.Plan().Where((c, i) => i % workers == worker)) BalanceSyntheticBattles.RunAndStore(simulator, cell, seeds, directory, commit);
                }
                catch (InvalidDataException ex) { error.WriteLine(ex.Message); return 2; }
                output.WriteLine("worker " + worker.ToString(inv) + " done");
                return 0;
            }

            BalanceCheck check;
            try { check = BalanceMeasurement.Check(directory, arms[0]); }
            catch (InvalidDataException ex) { error.WriteLine(ex.Message); return 2; }
            string json = JsonSerializer.Serialize(new
            {
                shards = check.Shards, rows = check.Rows, commits = check.Commits, assemblies = check.Assemblies, duplicateRunKeys = check.DuplicateRunKeys,
                isSatisfied = check.Sample.IsSatisfied, requiredSeedsPerCell = OfficialSampleReport.RequiredSeedsPerCell, blockingReasons = check.Sample.BlockingReasons, cells = check.Sample.Cells, wilson95 = check.WinRates
            }, new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }).Replace("\r\n", "\n");
            if (path == null) output.WriteLine(json);
            else File.WriteAllText(path, json, new UTF8Encoding(false));
            error.WriteLine($"imp064-measure rows={check.Rows} eligible={check.Sample.TotalEligibleRuns} satisfied={check.Sample.IsSatisfied} blocking={check.Sample.BlockingReasons.Count}");
            return check.Sample.IsSatisfied && check.DuplicateRunKeys.Count == 0 && check.Commits.Count == 1 && check.Assemblies.Count == 1 ? 0 : 2;
        }
    }
}
