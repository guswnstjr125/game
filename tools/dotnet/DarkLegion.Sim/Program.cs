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
            string error;
            SimOptions options = SimOptions.Parse(args, out error);
            if (options == null)
            {
                Console.Error.WriteLine(error);
                return 3;
            }
            SimReport report = new RunSimulator().Run(options);
            try
            {
                report.Write(options.OutputPath);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("출력을 쓰지 못했습니다: " + ex.Message);
                return 3;
            }
            Console.WriteLine(report.Summary());
            return report.ExitCode;
        }

        static string Help()
        {
            return "DarkLegion.Sim — 헤드리스 1층 시뮬레이터 (정책 nec-bot)\n"
                + "dotnet run --project tools/dotnet/DarkLegion.Sim -- --class NEC --seed 2026 --scope battle --output <파일>\n"
                + "dotnet run --project tools/dotnet/DarkLegion.Sim -- --class NEC --seed 2026 --scope floor --max-floor 1 --output <파일>\n"
                + "--class NEC|ELE|BEA|HOL   필수\n"
                + "--scope battle|floor      필수. battle은 첫 전투와 보상, floor는 1층 전체\n"
                + "--seed <정수>             기본 2026\n"
                + "--max-floor 1             기본 1. 다른 값은 오류\n"
                + "--max-turns 1~30          기본 30. 30 미만이면 그 턴 뒤 TurnBudget으로 중단\n"
                + "--max-actions 1~40        기본 40. 40 미만으로 턴이 막히면 ActionBudget으로 중단\n"
                + "--output <파일>           필수. QA 저장과 사용자 저장은 거부\n"
                + "--verbose                 노드 로그\n"
                + "종료 코드: 0 완료·런 승리, 1 규칙상 패배, 2 중단, 3 입력·데이터·예외\n"
                + "소환 횟수는 코어에 없어 JSON에 null이다. 순 HP는 종료 HP에서 시작 HP를 뺀 값이다.";
        }
    }
}
