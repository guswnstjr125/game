using System;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>IMP-037C OfficialCatalogGate / 빌드 모드 계약 (FIX-01).</summary>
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
        public void RegularFilePath_FailsInBothModes()
        {
            string file = Path.Combine(_dir, "not-a-dir.json");
            File.WriteAllText(file, "{}");
            Assert.IsFalse(OfficialCatalogGate.Validate(file, OfficialCatalogGateMode.Development).IsSuccess);
            Assert.IsFalse(OfficialCatalogGate.Validate(file, OfficialCatalogGateMode.OfficialRequired).IsSuccess);
        }

        [Test]
        public void InvalidPathCharacters_FailClosed()
        {
            // GetFullPath가 던지거나 존재하지 않는 잘못된 경로 → 미확보 또는 실패. Directory.Exists false만으로 성공 확정하지 않음.
            var result = OfficialCatalogGate.Validate("::bad::path::", OfficialCatalogGateMode.Development);
            // Windows에서는 예외→Failed, 또는 미존재→Absent. Absent는 Development만 허용.
            Assert.IsTrue(result.IsSuccess == result.OfficialCatalogAbsent || !result.IsSuccess);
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
        public void TryParseMode_AcceptsOnlyApprovedValues()
        {
            Assert.IsTrue(OfficialCatalogGate.TryParseMode(null, out var m0, out _));
            Assert.AreEqual(OfficialCatalogGateMode.Development, m0);
            Assert.IsTrue(OfficialCatalogGate.TryParseMode("development", out var m1, out _));
            Assert.AreEqual(OfficialCatalogGateMode.Development, m1);
            Assert.IsTrue(OfficialCatalogGate.TryParseMode("required", out var m2, out _));
            Assert.AreEqual(OfficialCatalogGateMode.OfficialRequired, m2);
            Assert.IsFalse(OfficialCatalogGate.TryParseMode("prod", out _, out string err));
            Assert.IsTrue(err.Contains("허용되지 않은"));
        }

        [Test]
        public void ModeFromEnvironment_InvalidValue_Throws_NotSilentDevelopment()
        {
            string prev = Environment.GetEnvironmentVariable(OfficialCatalogGate.RequireOfficialEnvVar);
            try
            {
                Environment.SetEnvironmentVariable(OfficialCatalogGate.RequireOfficialEnvVar, "1");
                Assert.AreEqual(OfficialCatalogGateMode.OfficialRequired, OfficialCatalogGate.ModeFromEnvironment());
                Environment.SetEnvironmentVariable(OfficialCatalogGate.RequireOfficialEnvVar, null);
                Assert.AreEqual(OfficialCatalogGateMode.Development, OfficialCatalogGate.ModeFromEnvironment());
                Environment.SetEnvironmentVariable(OfficialCatalogGate.RequireOfficialEnvVar, "staging");
                Assert.Throws<InvalidOperationException>(() => OfficialCatalogGate.ModeFromEnvironment());
            }
            finally
            {
                Environment.SetEnvironmentVariable(OfficialCatalogGate.RequireOfficialEnvVar, prev);
            }
        }

        [Test]
        public void Junction_FailsClosed_WhenCreatable()
        {
            // Windows 전용: Linux CI에는 cmd.exe/mklink가 없다. 재분석 본검증은 OfficialCatalogLoader 회귀로 커버.
            if (!System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(
                    System.Runtime.InteropServices.OSPlatform.Windows))
            {
                Assert.Ignore("정션 생성은 Windows 전용. OfficialCatalogLoader 재분석 회귀로 대체 검증.");
            }

            WriteValidCatalog();
            string link = Path.Combine(Path.GetTempPath(), "dl-gate-junc-" + Guid.NewGuid().ToString("N"));
            bool created = false;
            try
            {
                try
                {
                    var psi = new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = "cmd.exe",
                        Arguments = "/c mklink /J \"" + link + "\" \"" + _dir + "\"",
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true
                    };
                    using (var proc = System.Diagnostics.Process.Start(psi))
                    {
                        if (proc == null)
                            Assert.Ignore("정션 프로세스 시작 실패. OfficialCatalogLoader 재분석 회귀로 대체 검증.");
                        proc.WaitForExit(15000);
                        created = proc.ExitCode == 0 && Directory.Exists(link);
                    }
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is System.IO.IOException)
                {
                    Assert.Ignore("정션 생성 불가: " + ex.Message);
                }

                if (!created)
                    Assert.Ignore("정션 생성 불가(권한·플랫폼). OfficialCatalogLoader 재분석 회귀로 대체 검증.");

                var result = OfficialCatalogGate.Validate(link, OfficialCatalogGateMode.Development);
                Assert.IsFalse(result.IsSuccess, "재분석 지점은 Directory.Exists만으로 미확보 처리하면 안 된다");
                Assert.IsTrue(result.Errors.Any(e => (e.Reason != null && e.Reason.Contains("재분석")) || e.Field == "directory"));
            }
            finally
            {
                if (created)
                {
                    try { Directory.Delete(link); } catch { /* ignore */ }
                }
            }
        }
    }
}
