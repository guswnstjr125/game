using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    public static class DesignDataFiles
    {
        public static GameDataLoadResult Load() => Load(out _);

        public static GameDataLoadResult Load(out string snapshotHash)
        {
            string dir = Find();
            if (dir == null) throw new FileNotFoundException("DarkLegion/DesignData/*.json 없음 — python tools/export_game_data.py");
            var texts = new Dictionary<string, string>();
            foreach (string file in Directory.GetFiles(dir, "*.json"))
                texts[Path.GetFileNameWithoutExtension(file)] = File.ReadAllText(file);
            var canonical = new StringBuilder();
            foreach (var sheet in texts.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                canonical.Append(sheet.Key).Append(':').Append(Hash(sheet.Value)).Append('\n');
            snapshotHash = Hash(canonical.ToString());
            return GameDataLoader.Load(GameData.FromJson(texts));
        }

        internal static string Hash(string value) =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

        public static string Find()
        {
            foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
            {
                for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
                {
                    foreach (string candidate in new[]
                    {
                        Path.Combine(dir.FullName, "DesignData"),
                        Path.Combine(dir.FullName, "DarkLegion", "DesignData")
                    })
                    {
                        if (File.Exists(Path.Combine(candidate, "Cards_Master.json"))) return candidate;
                    }
                }
            }
            return null;
        }
    }
}
