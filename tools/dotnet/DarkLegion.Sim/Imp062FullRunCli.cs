using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace DarkLegion.Sim
{
    /// <summary>
    /// `--imp062-fullrun` 명령. 4클래스 × 3정책 45칸 전체 런을 실행해 커버리지·종료 분류·장기 전투·반복 상태·저장·정산을 한 보고서로 낸다.
    /// 종료 코드: 0 정상, 2 실행·검증 실패, 3 옵션 오류. 정상 패배와 장기 전투는 실패가 아니다.
    /// </summary>
    public static class Imp062FullRunCli
    {
        public static int Run(string[] args, TextWriter output, TextWriter error)
        {
            var inv = CultureInfo.InvariantCulture;
            long seed = 1L;
            int count = 1, parallel = 1;
            bool verifyResume = false;
            string path = null;
            string[] classes = null, policies = null;
            for (int i = 1; i < args.Length; i++)
            {
                bool hasValue = i + 1 < args.Length;
                if (args[i] == "--verify-resume") verifyResume = true;
                else if (args[i] == "--seed" && hasValue && long.TryParse(args[i + 1], NumberStyles.AllowLeadingSign, inv, out long s)) { seed = s; i++; }
                else if (args[i] == "--count" && hasValue && int.TryParse(args[i + 1], NumberStyles.None, inv, out int c) && c >= 1) { count = c; i++; }
                else if (args[i] == "--parallel" && hasValue && int.TryParse(args[i + 1], NumberStyles.None, inv, out int p) && p >= 1) { parallel = p; i++; }
                else if (args[i] == "--output" && hasValue) path = args[++i];
                else if (args[i] == "--class" && hasValue && args[i + 1].Split(',').All(OfficialFullRunSuite.ClassIds.Contains)) classes = args[++i].Split(',');
                else if (args[i] == "--policy" && hasValue && args[i + 1].Split(',').All(OfficialStrategyPolicies.IsOfficialStrategyPolicyId)) policies = args[++i].Split(',');
                else { error.WriteLine("알 수 없거나 값이 잘못된 imp062-fullrun 옵션: " + args[i]); return 3; }
            }

            var report = OfficialFullRunSuite.Execute(seed, count, parallel, verifyResume, classIds: classes, policyIds: policies);
            string json = report.ToJson();
            if (string.IsNullOrWhiteSpace(path)) output.WriteLine(json);
            else
            {
                File.WriteAllText(path, json, new UTF8Encoding(false));
                output.WriteLine(string.Format(inv, "imp062-fullrun runs={0} victory={1} defeat={2} forfeit={3} errors={4} unfinished={5} natural45={6} long={7} exactRepeat={8} failures={9} written={10}",
                    report.Runs.Count, report.Count(OfficialSimOutcome.Victory), report.Count(OfficialSimOutcome.Defeat), report.Count(OfficialSimOutcome.Forfeited), report.ErrorCount,
                    report.UnfinishedCount, report.Runs.Count(r => r.IsNaturalCompletion), report.LongBattleCount, report.ExactRepeatBattleCount, report.Failures.Count, path));
            }
            return report.Failures.Count == 0 ? 0 : 2;
        }
    }
}
