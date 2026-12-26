using System;
using System.Collections.Generic;
using System.IO;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    public static class DesignDataFiles
    {
        public static GameDataLoadResult Load()
        {
            string dir = Find();
            if (dir == null) throw new FileNotFoundException("DarkLegion/DesignData/*.json 없음 — python tools/export_game_data.py");
            var texts = new Dictionary<string, string>();
            foreach (string file in Directory.GetFiles(dir, "*.json"))
                texts[Path.GetFileNameWithoutExtension(file)] = File.ReadAllText(file);
            return GameDataLoader.Load(GameData.FromJson(texts));
        }

        private static OfficialProductCatalog _officialCache;

        public static OfficialProductCatalog LoadOfficial()
        {
            if (_officialCache != null) return _officialCache;
            string dir = FindOfficial();
            if (dir == null) throw new FileNotFoundException("DarkLegion/OfficialCatalog 없음");
            _officialCache = OfficialProductCatalog.LoadRequired(dir);
            return _officialCache;
        }

        public static string FindOfficial()
        {
            foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
            {
                for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
                {
                    foreach (string candidate in new[]
                    {
                        Path.Combine(dir.FullName, "OfficialCatalog"),
                        Path.Combine(dir.FullName, "DarkLegion", "OfficialCatalog")
                    })
                    {
                        if (Directory.Exists(candidate) && File.Exists(Path.Combine(candidate, "CardDef.json"))) return candidate;
                    }
                }
            }
            return null;
        }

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
