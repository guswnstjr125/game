using System;
using System.Collections.Generic;
using System.IO;

namespace DarkLegion.Sim
{
    public sealed class SimOptions
    {
        public string ClassId;
        public long Seed;
        public string Scope;
        public int MaxFloor;
        public int MaxTurns;
        public int MaxActions;
        public string OutputPath;
        public bool Verbose;
        public bool Metrics;
        public string Policy;

        public static SimOptions Parse(string[] args, out string error)
        {
            error = null;
            string classId = null;
            long? seed = null;
            string scope = null;
            int? maxFloor = null;
            int? maxTurns = null;
            int? maxActions = null;
            string output = null;
            string csv = null;
            int? count = null;
            string policy = null;
            bool verbose = false;
            bool metrics = false;
            var seen = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < args.Length; i++)
            {
                string key = args[i];
                if (key == "--verbose" || key == "--metrics")
                {
                    if (!seen.Add(key)) { error = "같은 옵션이 두 번입니다: " + key; return null; }
                    if (key == "--verbose") verbose = true;
                    else metrics = true;
                    continue;
                }
                if (key == "--class" || key == "--seed" || key == "--scope" || key == "--max-floor"
                    || key == "--max-turns" || key == "--max-actions" || key == "--output" || key == "--count" || key == "--csv"
                    || key == "--policy")
                {
                    if (!seen.Add(key)) { error = "같은 옵션이 두 번입니다: " + key; return null; }
                    if (i + 1 >= args.Length || args[i + 1].StartsWith("--")) { error = "값이 없습니다: " + key; return null; }
                    string value = args[++i];
                    if (key == "--class") classId = value;
                    else if (key == "--seed")
                    {
                        long parsed;
                        if (!long.TryParse(value, out parsed)) { error = "시드는 정수여야 합니다."; return null; }
                        seed = parsed;
                    }
                    else if (key == "--scope") scope = value;
                    else if (key == "--max-floor")
                    {
                        int parsed;
                        if (!int.TryParse(value, out parsed)) { error = "max-floor는 정수여야 합니다."; return null; }
                        maxFloor = parsed;
                    }
                    else if (key == "--max-turns")
                    {
                        int parsed;
                        if (!int.TryParse(value, out parsed)) { error = "max-turns는 정수여야 합니다."; return null; }
                        maxTurns = parsed;
                    }
                    else if (key == "--max-actions")
                    {
                        int parsed;
                        if (!int.TryParse(value, out parsed)) { error = "max-actions는 정수여야 합니다."; return null; }
                        maxActions = parsed;
                    }
                    else if (key == "--output") output = value;
                    else if (key == "--csv") csv = value;
                    else if (key == "--count")
                    {
                        int parsed;
                        if (!int.TryParse(value, out parsed)) { error = "count는 정수여야 합니다."; return null; }
                        count = parsed;
                    }
                    else if (key == "--policy") policy = value;
                    continue;
                }
                error = "알 수 없는 옵션입니다: " + key;
                return null;
            }

            if (string.IsNullOrEmpty(policy)) policy = "nec-bot";
            if (!PolicyFactory.Known(policy))
            {
                error = "정책은 nec-bot, common-v1, class-v1, nec-v1, ele-v1, bea-v1, hol-v1, greedy, random 중 하나여야 합니다.";
                return null;
            }
            if (classId != "NEC" && classId != "ELE" && classId != "BEA" && classId != "HOL" && classId != "ALL")
            {
                error = "클래스는 NEC, ELE, BEA, HOL, ALL 중 하나여야 합니다.";
                return null;
            }
            if (scope != "battle" && scope != "floor")
            {
                error = "scope는 battle 또는 floor여야 합니다.";
                return null;
            }
            int floor = maxFloor ?? 1;
            if (floor < 1 || floor > 5)
            {
                error = "max-floor는 1~5입니다.";
                return null;
            }
            int runs = count ?? 1;
            if (runs < 1 || runs > 1000)
            {
                error = "count는 1~1000입니다.";
                return null;
            }
            long startSeed = seed ?? 2026L;
            if (runs > 1 && startSeed > long.MaxValue - (runs - 1))
            {
                error = "시드 범위가 정수 한계를 넘습니다.";
                return null;
            }
            int turns = maxTurns ?? 30;
            if (turns < 1 || turns > 30)
            {
                error = "max-turns는 1~30입니다. 30은 코어의 노드당 제한과 같습니다.";
                return null;
            }
            int actions = maxActions ?? SimBot.DefaultActionCap;
            if (actions < 1 || actions > SimBot.DefaultActionCap)
            {
                error = "max-actions는 1~40입니다. 40은 기존 SimBot의 턴당 제한입니다.";
                return null;
            }
            if (string.IsNullOrWhiteSpace(output))
            {
                error = "출력 경로가 필요합니다. --output <파일>";
                return null;
            }
            string full = CheckOutput(output, out error);
            if (full == null) return null;
            string csvFull = null;
            if (!string.IsNullOrWhiteSpace(csv))
            {
                csvFull = CheckOutput(csv, out error);
                if (csvFull == null) return null;
                if (csvFull.Equals(full, StringComparison.OrdinalIgnoreCase))
                {
                    error = "CSV 경로는 JSON 출력과 달라야 합니다.";
                    return null;
                }
            }

            return new SimOptions
            {
                ClassId = classId,
                Seed = startSeed,
                Scope = scope,
                MaxFloor = floor,
                MaxTurns = turns,
                MaxActions = actions,
                OutputPath = full,
                CsvPath = csvFull,
                Count = runs,
                Verbose = verbose,
                Metrics = metrics,
                Policy = policy
            };
        }

        public int Count;
        public string CsvPath;
        public bool IsBatch => Count > 1 || ClassId == "ALL";

        public SimOptions ForRun(string classId, long seed)
        {
            return new SimOptions
            {
                ClassId = classId,
                Seed = seed,
                Scope = Scope,
                MaxFloor = MaxFloor,
                MaxTurns = MaxTurns,
                MaxActions = MaxActions,
                OutputPath = OutputPath,
                Verbose = Verbose,
                Metrics = Metrics,
                Count = 1,
                Policy = Policy
            };
        }

        public static string CheckOutput(string output, out string error)
        {
            error = null;
            string full;
            try { full = Path.GetFullPath(output); }
            catch (Exception ex) { error = "출력 경로가 잘못되었습니다: " + ex.Message; return null; }
            if (Directory.Exists(full)) { error = "출력 경로는 파일이어야 합니다."; return null; }
            string name = Path.GetFileName(full);
            if (name.Equals("save_slot_0.json", StringComparison.OrdinalIgnoreCase)
                || name.Equals("meta.json", StringComparison.OrdinalIgnoreCase))
            {
                error = "저장 슬롯 파일은 출력 경로로 쓸 수 없습니다.";
                return null;
            }
            string parent = Path.GetDirectoryName(full);
            if (string.IsNullOrEmpty(parent) || !Directory.Exists(parent))
            {
                error = "출력 폴더가 없습니다: " + parent;
                return null;
            }
            if (IsProtected(full))
            {
                error = "QA 저장과 사용자 저장에는 쓸 수 없습니다.";
                return null;
            }
            return full;
        }

        /// <summary>QA 저장과 사용자 저장 안인가. 적힌 경로와, 연결 폴더를 모두 푼 실제 위치를 둘 다 본다.</summary>
        public static bool IsProtected(string fullPath)
        {
            string full = Path.GetFullPath(fullPath);
            string real = RealPath(full);
            return real == null || InSaveFolders(full) || InSaveFolders(real);
        }

        static bool InSaveFolders(string full)
        {
            string qa = Path.GetFullPath(@"C:\DarkLegion-QA");
            string localLow = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow");
            // 회사명 변경(G-1) 전 폴더에도 사용자 저장이 남아 있을 수 있어 둘 다 지킨다.
            return Under(full, qa)
                || Under(full, Path.Combine(localLow, "DefaultCompany", "DarkLegion"))
                || Under(full, Path.Combine(localLow, "DarkLegion", "DarkLegion"));
        }

        /// <summary>경로 중간의 심볼릭 링크와 junction을 푼 위치. 풀 수 없으면(순환, 접근 거부) null이다.</summary>
        static string RealPath(string full)
        {
            try
            {
                for (int links = 0; links < 32; links++)
                {
                    string next = FollowFirstLink(full);
                    if (next == null) return full;
                    full = next;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return null;
        }

        static string FollowFirstLink(string full)
        {
            string at = Path.GetPathRoot(full);
            foreach (string part in full.Substring(at.Length).Split(new[] { Path.DirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries))
            {
                at = Path.Combine(at, part);
                string target = new FileInfo(at).LinkTarget;
                if (target == null) continue;
                return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(at), target, Path.GetRelativePath(at, full)));
            }
            return null;
        }

        static bool Under(string full, string root)
        {
            try { root = Path.GetFullPath(root); }
            catch (Exception) { return false; }
            string real = RealPath(root);
            return Within(full, root) || real != null && Within(full, real);
        }

        static bool Within(string full, string root)
        {
            if (full.Equals(root, StringComparison.OrdinalIgnoreCase)) return true;
            string prefix = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            return full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }
    }
}
