using System;
using System.Collections.Generic;
using System.IO;

namespace DarkLegion.Sim
{
    public sealed class SimOptions
    {
        public string ClassId;
        public long Seed;
        public long? BaseSeed;
        public string Snapshot;
        public int RunIndex;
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
            string snapshot = null;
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
                    || key == "--policy" || key == "--snapshot")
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
                    else if (key == "--snapshot") snapshot = value;
                    else if (key == "--policy") policy = value;
                    continue;
                }
                error = "알 수 없는 옵션입니다: " + key;
                return null;
            }

            if (string.IsNullOrEmpty(policy)) policy = PolicyFactory.OfficialPolicy;
            if (!PolicyFactory.Known(policy))
            {
                error = "정책은 RULE-GREEDY-v1, RULE-GREEDY-v2, RULE-GREEDY-v3, RULE-GREEDY-v4, nec-bot, common-v1, class-v1, nec-v1, ele-v1, bea-v1, hol-v1, greedy, random, ele-guard-v1 중 하나여야 합니다.";
                return null;
            }
            if (!string.IsNullOrEmpty(snapshot) && !RunSimulator.IsValidSnapshot(snapshot))
            {
                error = "스냅샷은 M0, M1-ELE, M1-RARE, M1-BEA, M1-HOL, M2 중 하나여야 합니다.";
                return null;
            }
            if (classId != "NEC" && classId != "ELE" && classId != "BEA" && classId != "HOL" && classId != "NEU" && classId != "ALL")
            {
                error = "클래스는 NEC, ELE, BEA, HOL, NEU, ALL 중 하나여야 합니다.";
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
                Snapshot = snapshot,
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

        public SimOptions ForRun(string classId, long seed, int index = 0)
        {
            return new SimOptions
            {
                ClassId = classId,
                Seed = seed,
                BaseSeed = BaseSeed ?? Seed,
                RunIndex = index,
                Snapshot = Snapshot,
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

        public static bool IsProtected(string fullPath)
        {
            string full = Path.GetFullPath(fullPath);
            string qa = Path.GetFullPath(@"C:\DarkLegion-QA");
            string localLow = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "AppData", "LocalLow", "DefaultCompany", "DarkLegion");
            return Under(full, qa) || Under(full, localLow);
        }

        static bool Under(string full, string root)
        {
            try { root = Path.GetFullPath(root); }
            catch (Exception) { return false; }
            if (full.Equals(root, StringComparison.OrdinalIgnoreCase)) return true;
            string prefix = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            return full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }
    }
}
