using System;
using System.IO;
using System.Text;

namespace DarkLegion.Core
{
    /// <summary>저장 동작을 테스트에서 교체할 수 있게 하는 파일 시스템 표면.</summary>
    public interface ISaveFileSystem
    {
        void CreateDirectory(string path);
        bool Exists(string path);
        string ReadAllText(string path);
        void WriteAllText(string path, string contents);
        void Move(string source, string destination);
        void Replace(string source, string destination);
        void Delete(string path);
        string[] GetFiles(string path, string pattern);
    }

    public sealed class PhysicalSaveFileSystem : ISaveFileSystem
    {
        public void CreateDirectory(string path) => Directory.CreateDirectory(path);
        public bool Exists(string path) => File.Exists(path);
        private static readonly UTF8Encoding SaveEncoding = new UTF8Encoding(false, true);

        public string ReadAllText(string path)
        {
            var bytes = File.ReadAllBytes(path);
            int start = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
            try { return SaveEncoding.GetString(bytes, start, bytes.Length - start); }
            catch (DecoderFallbackException ex) { throw new FormatException("invalid UTF-8 in save file", ex); }
        }
        public void WriteAllText(string path, string contents) => File.WriteAllText(path, contents, SaveEncoding);
        public void Move(string source, string destination) => File.Move(source, destination);
        public void Replace(string source, string destination) => File.Replace(source, destination, null);
        public void Delete(string path) => File.Delete(path);
        public string[] GetFiles(string path, string pattern) => Directory.Exists(path) ? Directory.GetFiles(path, pattern) : Array.Empty<string>();
    }

    /// <summary>
    /// 레거시 저장 파일 이름과 읽기 전용 존재 감지 (LG-05: 레거시 파일 쓰기·변환·삭제 금지, 존재 안내용 읽기만 유지).
    /// </summary>
    public static class LegacySaveFiles
    {
        public const string RunFileName = "save_slot_0.json";
        public const string MetaFileName = "meta.json";

        public static bool ExistsIn(ISaveFileSystem files, string directory)
        {
            if (files == null || string.IsNullOrWhiteSpace(directory)) return false;
            return files.Exists(Path.Combine(directory, RunFileName))
                || files.Exists(Path.Combine(directory, MetaFileName));
        }
    }

    /// <summary>저장 실패를 사용자 데이터 없이 분류한 값.</summary>
    public sealed class CheckpointDiagnostic
    {
        public string Code { get; internal set; }
        public string Stage { get; internal set; }
        public string ExceptionType { get; internal set; }
    }

    /// <summary>
    /// 저장 파일 하나를 안전하게 바꾸는 공용 절차. 공식 런·프로필·설정 저장이 함께 쓴다 (LG-05 보존 기반).
    /// 저장 형식과 파일 이름은 모르며, 레거시 서비스를 부르지 않는다 (#246 완료 조건).
    /// </summary>
    internal static class AtomicSaveFile
    {
        /// <summary>모든 저장 쓰기가 함께 쓰는 잠금. 하나만 있어야 한다.</summary>
        internal static readonly object WriteLock = new object();

        /// <summary>
        /// IMP-046 원자적 쓰기: 직렬화·검증 → 기존 대상 검증 → 임시 파일 → 교체. 실패하면 원본을 그대로 둔다.
        /// 호출자는 <see cref="WriteLock"/>을 잡는다.
        /// </summary>
        internal static bool TryWrite(ISaveFileSystem files, string directory, string path, Func<string> serialize, Action<string> validate, out CheckpointDiagnostic failure)
        {
            failure = null;
            string temp = null;
            string stage = "Serialize";
            string code = "SAVE_SERIALIZE_FAILED";
            try
            {
                string contents = serialize();
                validate(contents);

                stage = "CheckDestination";
                code = "SAVE_READ_FAILED";
                bool replace = files.Exists(path);
                if (replace) validate(files.ReadAllText(path));

                code = "SAVE_WRITE_FAILED";
                stage = "CreateDirectory";
                files.CreateDirectory(directory);
                stage = "WriteTemporary";
                temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                files.WriteAllText(temp, contents);
                if (replace) { stage = "ReplaceFile"; files.Replace(temp, path); }
                else { stage = "MoveFile"; files.Move(temp, path); }
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
                ex is NotSupportedException || ex is InvalidOperationException || ex is FormatException ||
                ex is ArgumentException || ex is OverflowException || (stage == "Serialize" && ex is NullReferenceException))
            {
                failure = new CheckpointDiagnostic { Code = code, Stage = stage, ExceptionType = ex.GetType().Name };
                if (temp != null) TryDelete(files, temp);
                return false;
            }
        }

        internal static void TryDelete(ISaveFileSystem files, string path)
        {
            try { if (files.Exists(path)) files.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (NotSupportedException) { }
        }

        internal static bool IsTemporaryFile(string name, string fileName)
        {
            if (name == fileName + ".tmp") return true;
            return name.Length == fileName.Length + 37 && name.StartsWith(fileName + ".", StringComparison.Ordinal)
                && name.EndsWith(".tmp", StringComparison.Ordinal)
                && Guid.TryParseExact(name.Substring(fileName.Length + 1, 32), "N", out _);
        }
    }
}
