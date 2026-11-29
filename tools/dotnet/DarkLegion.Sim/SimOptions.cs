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
            bool verbose = false;
            var seen = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < args.Length; i++)
            {
                string key = args[i];
                if (key == "--verbose")
                {
                    if (!seen.Add(key)) { error = "같은 옵션이 두 번입니다: --verbose"; return null; }
                    verbose = true;
                    continue;
                }
                if (key == "--class" || key == "--seed" || key == "--scope" || key == "--max-floor"
                    || key == "--max-turns" || key == "--max-actions" || key == "--output")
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
                    else output = value;
                    continue;
                }
                error = "알 수 없는 옵션입니다: " + key;
                return null;
            }

            if (classId != "NEC" && classId != "ELE" && classId != "BEA" && classId != "HOL")
            {
                error = "클래스는 NEC, ELE, BEA, HOL 중 하나여야 합니다.";
                return null;
            }
            if (scope != "battle" && scope != "floor")
            {
                error = "scope는 battle 또는 floor여야 합니다.";
                return null;
            }
            int floor = maxFloor ?? 1;
            if (floor != 1)
            {
                error = "이번 버전은 max-floor 1만 지원합니다.";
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

            return new SimOptions
            {
                ClassId = classId,
                Seed = seed ?? 2026L,
                Scope = scope,
                MaxFloor = floor,
                MaxTurns = turns,
                MaxActions = actions,
                OutputPath = full,
                Verbose = verbose
            };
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
