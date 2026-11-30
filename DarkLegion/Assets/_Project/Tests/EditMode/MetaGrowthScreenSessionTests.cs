using System.Collections.Generic;
using DarkLegion.Core;
using DarkLegion.Tests.EditMode;
using NUnit.Framework;

namespace DarkLegion.Tests
{
    public sealed class MetaGrowthScreenSessionTests
    {
        [Test]
        public void MetaScreen_ListsCanonicalUnlocksAndShowsConditionAndCurrency()
        {
            var meta = MetaSaveDTO.New();
            meta.MetaSoul = 80;
            var session = new MetaGrowthScreenSession(meta);

            var rows = session.Unlocks();
            Assert.AreEqual(7, rows.Count);
            Assert.AreEqual("NEC", rows[0].UnlockId);
            Assert.IsTrue(rows[0].Unlocked);
            Assert.AreEqual("UNL_CLASS_ELE", rows[1].UnlockId);
            Assert.IsTrue(rows[1].PurchaseAvailable);
            Assert.AreEqual("UNL_CLASS_BEA", rows[2].UnlockId);
            Assert.IsFalse(rows[2].PurchaseAvailable);
            StringAssert.Contains("2층 클리어 1회 0/1", rows[2].ConditionText);
            Assert.AreEqual(80, session.MetaSoul);
            Assert.AreEqual(0, session.MetaSigil);
        }

        [Test]
        public void MetaScreen_ListsTwelveAchievementsWithCumulativeProgressAndFlags()
        {
            var meta = MetaSaveDTO.New();
            meta.Stats.TotalSacrifice = 32;
            meta.Stats.TotalFusion = 12;
            meta.AchievementFlags["ACH_CLEAR_F1"] = true;
            var rows = new MetaGrowthScreenSession(meta).Achievements();

            Assert.AreEqual(12, rows.Count);
            Assert.AreEqual("ACH_CLEAR_F1", rows[0].AchievementId);
            Assert.IsTrue(rows[0].Achieved);
            Assert.AreEqual((32, 50), (rows[3].Progress, rows[3].Target));
            Assert.AreEqual((12, 30), (rows[4].Progress, rows[4].Target));
            Assert.AreEqual((0, 5), (rows[11].Progress, rows[11].Target));
        }

        [Test]
        public void MetaScreen_PurchaseUsesCoreRulesAndPersistsWithoutDuplicateCharge()
        {
            var files = new MemoryFiles();
            var store = new SaveFileStore("meta-ui", files, StageOneBattleSim.Loaded());
            var meta = MetaSaveDTO.New();
            meta.MetaSoul = 80;
            Assert.IsTrue(store.SaveMeta(meta));
            var session = new MetaGrowthScreenSession(store);

            Assert.AreEqual(MetaUnlockResult.Purchased, session.Purchase("UNL_CLASS_ELE"));
            Assert.AreEqual(MetaUnlockResult.AlreadyUnlocked, session.Purchase("UNL_CLASS_ELE"));
            Assert.AreEqual(0, session.MetaSoul);
            Assert.IsTrue(MetaProgression.IsClassUnlocked(store.LoadMeta(), "ELE"));
        }

        private sealed class MemoryFiles : ISaveFileSystem
        {
            private readonly Dictionary<string, string> _files = new Dictionary<string, string>();
            public void CreateDirectory(string path) { }
            public bool Exists(string path) => _files.ContainsKey(path);
            public string ReadAllText(string path) => _files[path];
            public void WriteAllText(string path, string contents) => _files[path] = contents;
            public void Move(string source, string destination) { _files[destination] = _files[source]; _files.Remove(source); }
            public void Replace(string source, string destination) { _files[destination] = _files[source]; _files.Remove(source); }
            public void Delete(string path) => _files.Remove(path);
            public string[] GetFiles(string path, string pattern) => new string[0];
        }
    }
}
