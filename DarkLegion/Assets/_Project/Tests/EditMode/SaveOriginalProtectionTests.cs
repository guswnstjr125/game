using System;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-046 안전 교체 기반 (<see cref="AtomicSaveFile"/> / <see cref="OfficialRunCheckpointStore"/> / <see cref="OfficialProfileFileStore"/>) 검증.
    /// LG-05에서 레거시 SaveFileStore 제거 후 공식 런 v4·프로필 v3 저장소로 동일한 SAVE_046_01~10 계약을 검증한다.
    /// </summary>
    [Category("Stage1")]
    public sealed class SaveOriginalProtectionTests
    {
        public enum Fault { None, Write, PartialWrite, Move, Replace }

        private sealed class FaultingFiles : ISaveFileSystem
        {
            private readonly PhysicalSaveFileSystem _physical = new PhysicalSaveFileSystem();
            public Fault Failure;
            public bool FailCleanup;
            public string LastTemporaryContents;

            public void CreateDirectory(string path) => _physical.CreateDirectory(path);
            public bool Exists(string path) => _physical.Exists(path);
            public string ReadAllText(string path) => _physical.ReadAllText(path);
            public string[] GetFiles(string path, string pattern) => _physical.GetFiles(path, pattern);

            public void WriteAllText(string path, string contents)
            {
                LastTemporaryContents = contents;
                if (Failure == Fault.Write) throw new IOException("temporary write");
                if (Failure == Fault.PartialWrite)
                {
                    _physical.WriteAllText(path, contents.Substring(0, contents.Length / 2));
                    throw new IOException("interrupted temporary write");
                }
                _physical.WriteAllText(path, contents);
            }

            public void Move(string source, string destination)
            {
                if (Failure == Fault.Move) throw new IOException("move");
                _physical.Move(source, destination);
            }

            public void Replace(string source, string destination)
            {
                if (Failure == Fault.Replace) throw new IOException("replace");
                _physical.Replace(source, destination);
            }

            public void Delete(string path)
            {
                if (FailCleanup) throw new UnauthorizedAccessException("temporary cleanup");
                _physical.Delete(path);
            }
        }

        private string _directory;
        private FaultingFiles _files;
        private OfficialProductCatalog _official;
        private OfficialRunCheckpointStore _runStore;
        private OfficialProfileFileStore _profileStore;

        [SetUp]
        public void SetUp()
        {
            _directory = Path.Combine(Path.GetTempPath(), "IMP046-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
            _files = new FaultingFiles();
            _official = OfficialBattleFixture.Catalog;
            _runStore = new OfficialRunCheckpointStore(_directory, _files);
            _profileStore = new OfficialProfileFileStore(_directory, _files);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_directory))
            {
                foreach (string file in Directory.GetFiles(_directory)) File.Delete(file);
                Directory.Delete(_directory);
            }
        }

        private string PathFor(bool profile) => profile ? _profileStore.FilePath : _runStore.FilePath;

        private string RunJson(int gold)
        {
            var run = _official.TryStartOfficialRun("IMP046", 46, "NEC", RunStartProfile.FromOfficialState(PlayerProfileState.New())).Run;
            run.Gold = gold;
            return OfficialRunSave.ToJson(OfficialRunSave.Capture(run, OfficialRunSavePhase.Map));
        }

        private sealed class FakeClock : IRunPlayClock { public long MonotonicMilliseconds { get; set; } }

        private string ProfileJson(int activeMs)
        {
            var p = PlayerProfile.New();
            if (activeMs > 0)
            {
                var run = _official.TryStartOfficialRun("IMP046-R" + activeMs, 46 + activeMs, "NEC", RunStartProfile.FromOfficialState(PlayerProfileState.New())).Run;
                var clock = new FakeClock { MonotonicMilliseconds = 100 };
                Assert.AreEqual(RunPlayTimeStatus.Ok, RunStatisticsFlow.BeginActivePlay(run, run.RunId, clock));
                clock.MonotonicMilliseconds = 100 + activeMs;
                Assert.AreEqual(RunPlayTimeStatus.Ok, RunStatisticsFlow.EndActivePlay(run, run.RunId, clock));
                RunLifecycle.Forfeit(run);
                Assert.AreEqual(RunEndStatus.Confirmed, RunEndFlow.TryConfirmEnd(run, run.RunId, out _));
                Assert.AreEqual(RunSettlementStatus.Pending,
                    RunSettlementFlow.TryBegin(new RunSettlementLedger(), run, run.RunId, out var target));
                Assert.IsTrue(p.TryApply(target, out _));
            }
            return OfficialProfileSave.ToJson(OfficialProfileSave.Capture(p.State));
        }

        private bool WriteAtomic(bool profile, int value, out CheckpointDiagnostic failure)
        {
            string path = PathFor(profile);
            Func<string> serialize = () => profile ? ProfileJson(value) : RunJson(value);
            Action<string> validate = contents =>
            {
                if (profile)
                {
                    if (OfficialProfileFileStore.ClassifyAndRestore(contents, out _, out string err) != OfficialProfileStoreStatus.Ok)
                        throw new InvalidOperationException(err ?? "invalid profile");
                }
                else
                {
                    if (OfficialRunCheckpointStore.Classify(contents, _official, out _, out string err) != OfficialCheckpointStatus.Ok)
                        throw new InvalidOperationException(err ?? "invalid run");
                }
            };
            lock (AtomicSaveFile.WriteLock)
                return AtomicSaveFile.TryWrite(_files, _directory, path, serialize, validate, out failure);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SAVE_046_01_02_PhysicalNewAndReplacement(bool profile)
        {
            string path = PathFor(profile);
            Assert.IsFalse(File.Exists(path));
            Assert.IsTrue(WriteAtomic(profile, 1, out _));
            byte[] first = File.ReadAllBytes(path);
            Assert.IsTrue(WriteAtomic(profile, 2, out _));
            if (profile)
            {
                Assert.AreEqual(OfficialProfileStoreStatus.Ok, _profileStore.TryLoad(out var state, out _, out _));
                Assert.AreEqual(2, state.TotalPerformance.ActivePlayMilliseconds);
            }
            else
            {
                Assert.AreEqual(OfficialCheckpointStatus.Ok, _runStore.TryLoad(_official, out var dto, out _, out _));
                Assert.AreEqual(2, dto.Gold);
            }
            CollectionAssert.AreNotEqual(first, File.ReadAllBytes(path));
            CollectionAssert.IsEmpty(Directory.GetFiles(_directory, "*.tmp"));
        }

        [TestCase(false, Fault.Write, "WriteTemporary")]
        [TestCase(true, Fault.Write, "WriteTemporary")]
        [TestCase(false, Fault.PartialWrite, "WriteTemporary")]
        [TestCase(true, Fault.PartialWrite, "WriteTemporary")]
        [TestCase(false, Fault.Replace, "ReplaceFile")]
        [TestCase(true, Fault.Replace, "ReplaceFile")]
        public void SAVE_046_03_04_05_08_09_RepeatedFailureKeepsOriginal(bool profile, Fault fault, string stage)
        {
            Assert.IsTrue(WriteAtomic(profile, 1, out _));
            string path = PathFor(profile);
            byte[] original = File.ReadAllBytes(path);
            _files.Failure = fault;
            _files.FailCleanup = fault == Fault.PartialWrite;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                Assert.IsFalse(WriteAtomic(profile, 2, out var failure));
                Assert.AreEqual("SAVE_WRITE_FAILED", failure.Code);
                Assert.AreEqual(stage, failure.Stage);
                Assert.AreEqual(nameof(IOException), failure.ExceptionType);
                CollectionAssert.AreEqual(original, File.ReadAllBytes(path));
            }
            if (fault == Fault.PartialWrite)
            {
                var temps = Directory.GetFiles(_directory, "*.tmp");
                Assert.AreEqual(2, temps.Length, "정리 실패한 임시 파일이 다음 시도와 충돌하지 않는다");
                Assert.IsTrue(temps.All(p => File.ReadAllText(p).Length < _files.LastTemporaryContents.Length));
                string unrelated = Path.Combine(_directory, "unrelated.tmp");
                File.WriteAllText(unrelated, "outside-save");
                _files.FailCleanup = false;
                if (profile) _profileStore.CleanupTemporaryFiles();
                else _runStore.CleanupTemporaryFiles();
                Assert.AreEqual("outside-save", File.ReadAllText(unrelated));
                Assert.IsTrue(temps.All(p => !File.Exists(p)));
                CollectionAssert.AreEqual(original, File.ReadAllBytes(path));
            }
        }

        [TestCase(false, Fault.Write, "WriteTemporary")]
        [TestCase(true, Fault.Write, "WriteTemporary")]
        [TestCase(false, Fault.PartialWrite, "WriteTemporary")]
        [TestCase(true, Fault.PartialWrite, "WriteTemporary")]
        [TestCase(false, Fault.Move, "MoveFile")]
        [TestCase(true, Fault.Move, "MoveFile")]
        public void SAVE_046_03_04_05_FirstFailureDoesNotExposeSlot(bool profile, Fault fault, string stage)
        {
            _files.Failure = fault;
            Assert.IsFalse(WriteAtomic(profile, 1, out var failure));
            Assert.AreEqual(stage, failure.Stage);
            Assert.IsFalse(File.Exists(PathFor(profile)));
            CollectionAssert.IsEmpty(Directory.GetFiles(_directory, "*.tmp"));
        }

        [TestCase(false, "{broken")]
        [TestCase(true, "{broken")]
        [TestCase(false, "{\"SaveVersion\":99}")]
        [TestCase(true, "{\"SaveVersion\":99}")]
        [TestCase(false, "{\"SaveVersion\":1}")]
        [TestCase(true, "{\"SaveVersion\":1}")]
        [TestCase(true, "{\"SaveVersion\":0,\"MetaSoul\":17}")]
        public void SAVE_046_06_InvalidOrLegacyDestinationIsPreserved(bool profile, string contents)
        {
            string path = PathFor(profile);
            File.WriteAllText(path, contents + "\r\n");
            byte[] original = File.ReadAllBytes(path);
            Assert.IsFalse(WriteAtomic(profile, 2, out var failure));
            Assert.AreEqual("SAVE_READ_FAILED", failure.Code);
            Assert.AreEqual("CheckDestination", failure.Stage);
            Assert.IsNull(_files.LastTemporaryContents);
            CollectionAssert.AreEqual(original, File.ReadAllBytes(path));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SAVE_046_07_09_RetrySamePayloadAndClearFailure(bool profile)
        {
            Assert.IsTrue(WriteAtomic(profile, 1, out _));
            _files.Failure = Fault.Replace;
            Assert.IsFalse(WriteAtomic(profile, 27, out var firstFailure));
            string attempted = _files.LastTemporaryContents;
            Assert.NotNull(firstFailure);
            _files.Failure = Fault.None;

            Assert.IsTrue(WriteAtomic(profile, 27, out var cleared));
            Assert.IsNull(cleared);
            Assert.AreEqual(attempted, File.ReadAllText(PathFor(profile)));
            if (profile)
            {
                Assert.AreEqual(OfficialProfileStoreStatus.Ok, _profileStore.TryLoad(out var state, out _, out _));
                Assert.AreEqual(27, state.TotalPerformance.ActivePlayMilliseconds);
            }
            else
            {
                Assert.AreEqual(OfficialCheckpointStatus.Ok, _runStore.TryLoad(_official, out var dto, out _, out _));
                Assert.AreEqual(27, dto.Gold);
            }
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public void SAVE_046_06_EncodedCorruptionIsNotOverwritten(bool profile, bool invalidUtf8)
        {
            Assert.IsTrue(WriteAtomic(profile, 1, out _));
            string path = PathFor(profile);
            string text = File.ReadAllText(path);
            const string marker = "IMP046";
            int index = text.IndexOf(marker, StringComparison.Ordinal);
            Assert.GreaterOrEqual(index, 0);
            byte[] corrupted = System.Text.Encoding.UTF8.GetBytes(text);
            corrupted[index] = invalidUtf8 ? (byte)0xFF : (byte)0;
            File.WriteAllBytes(path, corrupted);

            Assert.IsFalse(WriteAtomic(profile, 2, out var failure));
            Assert.AreEqual("CheckDestination", failure.Stage);
            CollectionAssert.AreEqual(corrupted, File.ReadAllBytes(path));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SAVE_046_09_SerializationFailureIsReportedWithoutTouchingOriginal(bool profile)
        {
            Assert.IsTrue(WriteAtomic(profile, 1, out _));
            byte[] original = File.ReadAllBytes(PathFor(profile));
            CheckpointDiagnostic failure;
            lock (AtomicSaveFile.WriteLock)
            {
                Assert.IsFalse(AtomicSaveFile.TryWrite(_files, _directory, PathFor(profile),
                    () => throw new ArgumentNullException("dto"), _ => { }, out failure));
            }
            Assert.AreEqual("SAVE_SERIALIZE_FAILED", failure.Code);
            Assert.AreEqual("Serialize", failure.Stage);
            CollectionAssert.AreEqual(original, File.ReadAllBytes(PathFor(profile)));
        }

        [Test]
        public void SAVE_046_10_MalformedNumberIsRejectedAndOriginalIsPreserved(
            [Values(false, true)] bool profile,
            [Values("+1", "+01", "+1.5", "01", "-01", "01.5", "-01.5", "00.1", "01e2", "1.", "-1.", ".5", "-.5",
                "1.e2", "1e", "1e+", "1E-", "1ee2", "1e2.5", "1e+-2", "1.2.3", "--1", "-")] string token)
        {
            string path = PathFor(profile);
            Assert.IsTrue(WriteAtomic(profile, 1, out _));
            string valid = File.ReadAllText(path);
            string field = profile ? "\"ActivePlayMilliseconds\":" : "\"Gold\":";
            StringAssert.Contains(field + "1,", valid);

            foreach (string damaged in new[]
            {
                valid.Replace(field + "1,", field + token + ","),
                valid.Substring(0, valid.Length - 1) + ",\"Extra\":" + token + "}"
            })
            {
                File.WriteAllText(path, damaged);
                byte[] original = File.ReadAllBytes(path);
                _files.LastTemporaryContents = null;

                if (profile) Assert.AreNotEqual(OfficialProfileStoreStatus.Ok, _profileStore.TryLoad(out _, out _, out _), damaged);
                else Assert.AreNotEqual(OfficialCheckpointStatus.Ok, _runStore.TryLoad(_official, out _, out _, out _), damaged);
                Assert.IsFalse(WriteAtomic(profile, 2, out var failure), damaged);
                Assert.AreEqual("SAVE_READ_FAILED", failure.Code);
                Assert.AreEqual("CheckDestination", failure.Stage);
                Assert.IsNull(_files.LastTemporaryContents);
                CollectionAssert.AreEqual(original, File.ReadAllBytes(path));
                CollectionAssert.IsEmpty(Directory.GetFiles(_directory, "*.tmp"));
            }
        }

        [Test]
        public void SAVE_046_10_ValidJsonNumberStaysCompatible(
            [Values("0", "-0", "7", "-12", "1.5", "-0.5", "10.01", "0e0", "1e2", "1E+2", "1e-02", "-1.5E+10")] string token)
        {
            Assert.DoesNotThrow(() => Json.ParseExactIntegers("{\"v\": " + token + " }"), token);
        }

        [TestCase("+1", 1d)]
        [TestCase("01.5", 1.5d)]
        [TestCase(".5", 0.5d)]
        [TestCase("1.", 1d)]
        public void SAVE_046_10_GeneralDataParserBehaviorIsUnchanged(string token, double expected) =>
            Assert.AreEqual(expected, Json.Parse(token));
    }
}
