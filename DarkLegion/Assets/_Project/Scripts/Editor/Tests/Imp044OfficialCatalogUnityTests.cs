using System;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using DarkLegion.Data;
using NUnit.Framework;
using UnityEngine;

namespace DarkLegion.Editor.Tests
{
    /// <summary>
    /// IMP-044 Unity EditMode 공식 데이터 로드 및 빌드 전 검증 테스트 (TEST-07).
    /// 실제 DarkLegion/OfficialCatalog(JSON 16종)과 OfficialCatalog.xlsx를 OfficialRequired로 검증한다.
    /// </summary>
    public sealed class Imp044OfficialCatalogUnityTests
    {
        private static string UnityProjectRoot() => Path.GetFullPath(Path.Combine(Application.dataPath, ".."));

        [Test]
        public void Test07_UnityRuntimeLoader_LoadsOfficialCatalog16_644Rows_195Effects()
        {
            var product = OfficialCatalogRuntimeLoader.LoadRequired();
            Assert.IsNotNull(product);
            Assert.AreEqual(16, product.Raw.Schema.TableCounts.Count);
            Assert.AreEqual(644, product.Raw.Schema.TableCounts.Values.Sum());
            Assert.AreEqual(182, product.OfficialCardIds.Count);
            Assert.AreEqual(100, product.AllyMonsterIds.Count);
            Assert.AreEqual(195, product.EffectBindings.Count);
            Assert.AreEqual(25, product.Combat.Enemies.Count);
            Assert.AreEqual(25, product.Combat.Encounters.Count);
            Assert.AreEqual(5, product.Combat.BossPatterns.Count);
            Assert.AreEqual(12, product.Relics.All.Count);
            Assert.AreEqual(8, product.Events.Count);
            Assert.AreEqual(45, product.MapSlots.Count);
        }

        [Test]
        public void Test07_BuildPrecheck_OfficialRequired_MatchesExcelAndJson16()
        {
            var result = DesignDataBuildProcessor.EvaluateOfficialCatalog(UnityProjectRoot(), OfficialCatalogGateMode.OfficialRequired);
            Assert.IsTrue(result.IsSuccess, result.Message);
            Assert.IsFalse(result.OfficialCatalogAbsent);
            Assert.AreEqual(0, result.Errors.Count);
            Assert.AreEqual(0, result.Warnings.Count);
            Assert.AreEqual(644, result.Catalog.Schema.TableCounts.Values.Sum());
        }

        [Test]
        public void Test07_UnityRuntimeLoader_FailClosed_OnMissingDirectory()
        {
            string missing = Path.Combine(Path.GetTempPath(), "dl-unity-missing-" + Guid.NewGuid().ToString("N"));
            Assert.Throws<InvalidOperationException>(() => OfficialCatalogRuntimeLoader.LoadRequired(missing));
        }
    }
}
