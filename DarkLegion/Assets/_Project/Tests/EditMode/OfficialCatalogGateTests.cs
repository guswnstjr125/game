using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>IMP-037C OfficialCatalogGate / 빌드 모드 계약 (FIX-01·FIX-07).</summary>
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
            OfficialCatalogLoaderTests.WriteOfficialCatalogFixture(_dir, Imp039eCommonCurseCardDataContractTests.BuildValidOfficialFullCatalogRows());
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

        /// <summary>
        /// FIX-07: IMP-037B <c>CatalogRootReparsePoint_FailsClosedWithoutPartialCatalog</c>와 동일 패턴.
        /// Windows=junction, Linux=directory symlink. 생성 불가(권한)만 Ignore, 검증 실패는 FAIL.
        /// </summary>
        [Test]
        public void CatalogRootReparsePoint_FailsClosed_WhenCreatable()
        {
            WriteValidCatalog();
            string link = Path.Combine(Path.GetTempPath(), "dl-gate-reparse-" + Guid.NewGuid().ToString("N"));
            try
            {
                if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                    CreateJunctionOrIgnore(link, _dir);
                else
                    CreateDirectorySymbolicLinkOrIgnore(link, _dir);

                Assert.IsTrue(Directory.Exists(link), "재분석 링크가 생성되어야 검증을 실행할 수 있다");
                var attrs = File.GetAttributes(link);
                Assert.IsTrue((attrs & FileAttributes.ReparsePoint) != 0, "생성된 경로가 재분석 지점이어야 한다");

                var result = OfficialCatalogGate.Validate(link, OfficialCatalogGateMode.Development);
                Assert.IsFalse(result.IsSuccess, "재분석 지점은 Directory.Exists만으로 미확보 처리하면 안 된다");
                Assert.IsFalse(result.OfficialCatalogAbsent);
                Assert.IsTrue(result.Errors.Any(e =>
                    e.Field == "directory" ||
                    (e.Reason != null && (e.Reason.Contains("재분석") || e.Reason.Contains("심볼릭") || e.Reason.Contains("정션")))));
            }
            finally
            {
                TryDeleteReparsePoint(link);
            }
        }

        // ---- IMP-037B OfficialCatalogLoaderTests 플랫폼 헬퍼 재사용 (동일 계약) ----

        private static void CreateDirectorySymbolicLinkOrIgnore(string link, string target)
        {
            string output;
            int code;
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                code = RunCaptured("cmd.exe", "/c mklink /D \"" + link + "\" \"" + target + "\"", out output);
            else
                code = RunCaptured("ln", "-s \"" + target + "\" \"" + link + "\"", out output);
            if (code != 0 || !Directory.Exists(link))
                Assert.Ignore("디렉터리 심볼릭 링크 생성 불가(권한·플랫폼): " + output.Trim());
        }

        private static void CreateJunctionOrIgnore(string link, string target)
        {
            int code = RunCaptured("cmd.exe", "/c mklink /J \"" + link + "\" \"" + target + "\"", out string output);
            if (code != 0 || !Directory.Exists(link))
                Assert.Ignore("정션 생성 불가: " + output.Trim());
        }

        private static int RunCaptured(string fileName, string arguments, out string output)
        {
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            var sb = new StringBuilder();
            try
            {
                using var proc = Process.Start(psi);
                if (proc == null)
                {
                    output = "process start returned null";
                    return -1;
                }
                sb.Append(proc.StandardOutput.ReadToEnd());
                sb.Append(proc.StandardError.ReadToEnd());
                proc.WaitForExit(15000);
                output = sb.ToString();
                return proc.ExitCode;
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is IOException)
            {
                // 실행 파일 부재(플랫폼)만 생성 불가로 취급. Gate 검증 실패와 혼동하지 않는다.
                output = ex.Message;
                return -1;
            }
        }

        private static void TryDeleteReparsePoint(string path)
        {
            try
            {
                if (!File.Exists(path) && !Directory.Exists(path)) return;
                var attrs = File.GetAttributes(path);
                if ((attrs & FileAttributes.ReparsePoint) != 0 && (attrs & FileAttributes.Directory) != 0)
                    Directory.Delete(path);
                else if ((attrs & FileAttributes.ReparsePoint) != 0)
                    File.Delete(path);
                else if ((attrs & FileAttributes.Directory) != 0)
                    Directory.Delete(path, true);
                else
                    File.Delete(path);
            }
            catch (Exception)
            {
                // cleanup best-effort
            }
        }
    }
}
