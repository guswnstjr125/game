using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>IMP-037C OfficialCatalogGate / 빌드 모드 계약.</summary>
    [Category("Stage1")]
    public class OfficialCatalogGateTests
    {
        private string _dir;

        [SetUp]
        public void SetUp()
        {
            _dir = Path.Combine(Path.GetTempPath(), "dl-gate-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }

        private void WriteValidCatalog()
        {
            OfficialCatalogLoaderTests.WriteOfficialCatalogFixture(_dir, DataSchemaValidationTests.BuildValidFullCatalogRows());
        }

        [Test]
        public void Development_MissingDirectory_IsAbsentSuccess()
        {
            var result = OfficialCatalogGate.Validate(Path.Combine(_dir, "missing"), OfficialCatalogGateMode.Development);
            Assert.IsTrue(result.IsSuccess);
            Assert.IsTrue(result.OfficialCatalogAbsent);
            Assert.IsNull(result.Catalog);
        }

        [Test]
        public void OfficialRequired_MissingDirectory_Fails()
        {
            var result = OfficialCatalogGate.Validate(Path.Combine(_dir, "missing"), OfficialCatalogGateMode.OfficialRequired);
            Assert.IsFalse(result.IsSuccess);
            Assert.IsFalse(result.OfficialCatalogAbsent);
        }

        [Test]
        public void EmptyDirectory_FailsInBothModes()
        {
            var empty = Path.Combine(_dir, "empty");
            Directory.CreateDirectory(empty);
            Assert.IsFalse(OfficialCatalogGate.Validate(empty, OfficialCatalogGateMode.Development).IsSuccess);
            Assert.IsFalse(OfficialCatalogGate.Validate(empty, OfficialCatalogGateMode.OfficialRequired).IsSuccess);
        }

        [Test]
        public void PartialCatalog_FailsInBothModes()
        {
            File.WriteAllText(Path.Combine(_dir, "ClassDef.json"), "{\"source\":\"t\",\"rows\":[]}\n");
            Assert.IsFalse(OfficialCatalogGate.Validate(_dir, OfficialCatalogGateMode.Development).IsSuccess);
            Assert.IsFalse(OfficialCatalogGate.Validate(_dir, OfficialCatalogGateMode.OfficialRequired).IsSuccess);
        }

        [Test]
        public void ValidSixteen_PassesBothModes()
        {
            WriteValidCatalog();
            var dev = OfficialCatalogGate.Validate(_dir, OfficialCatalogGateMode.Development);
            var req = OfficialCatalogGate.Validate(_dir, OfficialCatalogGateMode.OfficialRequired);
            Assert.IsTrue(dev.IsSuccess, string.Join(";", dev.Errors.Select(e => e.Reason)));
            Assert.IsTrue(req.IsSuccess, string.Join(";", req.Errors.Select(e => e.Reason)));
            Assert.IsNotNull(dev.Catalog);
            Assert.IsFalse(dev.OfficialCatalogAbsent);
        }

        [Test]
        public void InvalidJson_FailsClosed()
        {
            WriteValidCatalog();
            File.WriteAllText(Path.Combine(_dir, "CardDef.json"), "{not-json");
            var result = OfficialCatalogGate.Validate(_dir, OfficialCatalogGateMode.OfficialRequired);
            Assert.IsFalse(result.IsSuccess);
            Assert.IsNull(result.Catalog);
        }

        [Test]
        public void LegacyMix_FailsAsUnsupported()
        {
            WriteValidCatalog();
            File.WriteAllText(Path.Combine(_dir, "Cards_Master.json"), "{\"source\":\"legacy\",\"rows\":[]}\n");
            var result = OfficialCatalogGate.Validate(_dir, OfficialCatalogGateMode.Development);
            Assert.IsFalse(result.IsSuccess);
            Assert.IsTrue(result.Errors.Any(e => e.ErrorKind == SchemaErrorKind.UnsupportedContent));
        }

        [Test]
        public void ModeFromEnvironment_ReadsRequireFlag()
        {
            string prev = Environment.GetEnvironmentVariable(OfficialCatalogGate.RequireOfficialEnvVar);
            try
            {
                Environment.SetEnvironmentVariable(OfficialCatalogGate.RequireOfficialEnvVar, "1");
                Assert.AreEqual(OfficialCatalogGateMode.OfficialRequired, OfficialCatalogGate.ModeFromEnvironment());
                Environment.SetEnvironmentVariable(OfficialCatalogGate.RequireOfficialEnvVar, null);
                Assert.AreEqual(OfficialCatalogGateMode.Development, OfficialCatalogGate.ModeFromEnvironment());
            }
            finally
            {
                Environment.SetEnvironmentVariable(OfficialCatalogGate.RequireOfficialEnvVar, prev);
            }
        }
    }
}
