using System;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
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
        private SaveFileStore _store;

        [SetUp]
        public void SetUp()
        {
            _directory = Path.Combine(Path.GetTempPath(), "IMP046-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
            _files = new FaultingFiles();
            _store = new SaveFileStore(_directory, _files);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (string file in Directory.GetFiles(_directory)) File.Delete(file);
            Directory.Delete(_directory);
        }

        private string PathFor(bool meta) => Path.Combine(_directory,
            meta ? SaveFileStore.MetaFileName : SaveFileStore.RunFileName);

        private static SaveData RunData(int gold)
        {
            var run = RunFlow.NewRun("IMP046", 46, "NEC", 80, StageOneBattleSim.NecStartDeck, Array.Empty<string>());
            var save = RunSave.Capture(run, RunSavePhase.Map);
            save.Gold = gold;
            return save;
        }

        private bool Save(bool meta, int value, out SaveFileStore.CheckpointDiagnostic failure) =>
            meta ? _store.SaveMeta(new MetaSaveDTO { MetaSoul = value }, out failure)
                 : _store.SaveRun(RunData(value), out failure);

        [TestCase(false)]
        [TestCase(true)]
        public void SAVE_046_01_02_PhysicalNewAndReplacement(bool meta)
        {
            var physical = new SaveFileStore(_directory);
            string path = PathFor(meta);
            Assert.IsFalse(File.Exists(path));
            Assert.IsTrue(meta ? physical.SaveMeta(new MetaSaveDTO { MetaSoul = 1 }) : physical.SaveRun(RunData(1)));
            byte[] first = File.ReadAllBytes(path);
            Assert.IsTrue(meta ? physical.SaveMeta(new MetaSaveDTO { MetaSoul = 2 }) : physical.SaveRun(RunData(2)));
            Assert.AreEqual(2, meta ? physical.LoadMeta().MetaSoul : physical.LoadRun().Gold);
            CollectionAssert.AreNotEqual(first, File.ReadAllBytes(path));
            CollectionAssert.IsEmpty(Directory.GetFiles(_directory, "*.tmp"));
        }

        [TestCase(false, Fault.Write, "WriteTemporary")]
        [TestCase(true, Fault.Write, "WriteTemporary")]
        [TestCase(false, Fault.PartialWrite, "WriteTemporary")]
        [TestCase(true, Fault.PartialWrite, "WriteTemporary")]
        [TestCase(false, Fault.Replace, "ReplaceFile")]
        [TestCase(true, Fault.Replace, "ReplaceFile")]
        public void SAVE_046_03_04_05_08_09_RepeatedFailureKeepsOriginal(bool meta, Fault fault, string stage)
        {
            Assert.IsTrue(Save(meta, 1, out _));
            string path = PathFor(meta);
            byte[] original = File.ReadAllBytes(path);
            _files.Failure = fault;
            _files.FailCleanup = fault == Fault.PartialWrite;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                Assert.IsFalse(Save(meta, 2, out var failure));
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
                _store.CleanupTemporaryFiles();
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
        public void SAVE_046_03_04_05_FirstFailureDoesNotExposeSlot(bool meta, Fault fault, string stage)
        {
            _files.Failure = fault;
            Assert.IsFalse(Save(meta, 1, out var failure));
            Assert.AreEqual(stage, failure.Stage);
            Assert.IsFalse(File.Exists(PathFor(meta)));
            CollectionAssert.IsEmpty(Directory.GetFiles(_directory, "*.tmp"));
        }

        [TestCase(false, "{broken")]
        [TestCase(true, "{broken")]
        [TestCase(false, "{\"SaveVersion\":99}")]
        [TestCase(true, "{\"SaveVersion\":99}")]
        [TestCase(false, "{\"SaveVersion\":1}")]
        [TestCase(true, "{\"SaveVersion\":1}")]
        [TestCase(true, "{\"SaveVersion\":0,\"MetaSoul\":17}")]
        public void SAVE_046_06_InvalidOrLegacyDestinationIsPreserved(bool meta, string contents)
        {
            string path = PathFor(meta);
            File.WriteAllText(path, contents + "\r\n");
            byte[] original = File.ReadAllBytes(path);
            Assert.IsFalse(Save(meta, 2, out var failure));
            Assert.AreEqual("SAVE_READ_FAILED", failure.Code);
            Assert.AreEqual("CheckDestination", failure.Stage);
            Assert.IsNull(_files.LastTemporaryContents);
            CollectionAssert.AreEqual(original, File.ReadAllBytes(path));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SAVE_046_07_09_RetrySamePayloadAndClearFailure(bool meta)
        {
            Assert.IsTrue(Save(meta, 1, out _));
            var run = RunData(27);
            var profile = new MetaSaveDTO { MetaSoul = 27 };
            _files.Failure = Fault.Replace;
            Assert.IsFalse(meta ? _store.SaveMeta(profile) : _store.SaveRun(run));
            string attempted = _files.LastTemporaryContents;
            Assert.NotNull(_store.LastCheckpointDiagnostic);
            _files.Failure = Fault.None;

            var otherStore = new SaveFileStore(_directory, _files);
            Assert.IsTrue(meta ? otherStore.SaveMeta(profile) : otherStore.SaveRun(run));
            Assert.AreEqual(attempted, File.ReadAllText(PathFor(meta)));
            Assert.IsTrue(meta ? _store.SaveMeta(profile) : _store.SaveRun(run));
            Assert.IsNull(_store.LastCheckpointDiagnostic);
            Assert.AreEqual(27, meta ? _store.LoadMeta().MetaSoul : _store.LoadRun().Gold);
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public void SAVE_046_06_EncodedCorruptionIsNotOverwritten(bool meta, bool invalidUtf8)
        {
            Assert.IsTrue(meta ? _store.SaveMeta(new MetaSaveDTO { LastSettledRunId = "IMP046" }) : _store.SaveRun(RunData(1)));
            string path = PathFor(meta);
            string text = File.ReadAllText(path);
            const string marker = "IMP046";
            int index = text.IndexOf(marker, StringComparison.Ordinal);
            Assert.GreaterOrEqual(index, 0);
            byte[] corrupted = System.Text.Encoding.UTF8.GetBytes(text);
            corrupted[index] = invalidUtf8 ? (byte)0xFF : (byte)0;
            File.WriteAllBytes(path, corrupted);

            Assert.IsFalse(Save(meta, 2, out var failure));
            Assert.AreEqual("CheckDestination", failure.Stage);
            CollectionAssert.AreEqual(corrupted, File.ReadAllBytes(path));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SAVE_046_09_SerializationFailureIsReportedWithoutTouchingOriginal(bool meta)
        {
            Assert.IsTrue(Save(meta, 1, out _));
            byte[] original = File.ReadAllBytes(PathFor(meta));
            SaveFileStore.CheckpointDiagnostic failure;
            Assert.IsFalse(meta ? _store.SaveMeta(null, out failure) : _store.SaveRun(null, out failure));
            Assert.AreEqual("SAVE_SERIALIZE_FAILED", failure.Code);
            Assert.AreEqual("Serialize", failure.Stage);
            CollectionAssert.AreEqual(original, File.ReadAllBytes(PathFor(meta)));
        }

        [Test]
        public void SAVE_046_10_MalformedNumberIsRejectedAndOriginalIsPreserved(
            [Values(false, true)] bool meta,
            [Values("+1", "+01", "+1.5", "01", "-01", "01.5", "-01.5", "00.1", "01e2", "1.", "-1.", ".5", "-.5",
                "1.e2", "1e", "1e+", "1E-", "1ee2", "1e2.5", "1e+-2", "1.2.3", "--1", "-")] string token)
        {
            string path = PathFor(meta);
            Assert.IsTrue(Save(meta, 1, out _));
            string valid = File.ReadAllText(path);
            string field = meta ? "\"MetaSoul\":" : "\"Gold\":";
            StringAssert.Contains(field + "1,", valid);

            // 알려진 정수 필드와, 필드 검사가 닿지 않는 알 수 없는 키 두 위치를 모두 본다.
            foreach (string damaged in new[]
            {
                valid.Replace(field + "1,", field + token + ","),
                valid.Substring(0, valid.Length - 1) + ",\"Extra\":" + token + "}"
            })
            {
                File.WriteAllText(path, damaged);
                byte[] original = File.ReadAllBytes(path);
                _files.LastTemporaryContents = null;

                Assert.Throws<FormatException>(() => { if (meta) _store.LoadMeta(); else _store.LoadRun(); }, damaged);
                Assert.IsFalse(Save(meta, 2, out var failure), damaged);
                Assert.AreEqual("SAVE_READ_FAILED", failure.Code);
                Assert.AreEqual("CheckDestination", failure.Stage);
                Assert.IsNull(_files.LastTemporaryContents);
                CollectionAssert.AreEqual(original, File.ReadAllBytes(path));
                CollectionAssert.IsEmpty(Directory.GetFiles(_directory, "*.tmp"));
            }
        }

        [Test]
        public void SAVE_046_10_ValidJsonNumberStaysCompatible(
            [Values(false, true)] bool meta,
            [Values("0", "-0", "7", "-12", "1.5", "-0.5", "10.01", "0e0", "1e2", "1E+2", "1e-02", "-1.5E+10")] string token)
        {
            string path = PathFor(meta);
            Assert.IsTrue(Save(meta, 1, out _));
            string valid = File.ReadAllText(path);
            File.WriteAllText(path, valid.Substring(0, valid.Length - 1) + ",\"Extra\": " + token + " }");

            Assert.AreEqual(1, meta ? _store.LoadMeta().MetaSoul : _store.LoadRun().Gold);
            Assert.IsTrue(Save(meta, 2, out _));
            Assert.AreEqual(2, meta ? _store.LoadMeta().MetaSoul : _store.LoadRun().Gold);
        }

        [TestCase("+1", 1d)]
        [TestCase("01.5", 1.5d)]
        [TestCase(".5", 0.5d)]
        [TestCase("1.", 1d)]
        public void SAVE_046_10_GeneralDataParserBehaviorIsUnchanged(string token, double expected) =>
            Assert.AreEqual(expected, Json.Parse(token));
    }
}
