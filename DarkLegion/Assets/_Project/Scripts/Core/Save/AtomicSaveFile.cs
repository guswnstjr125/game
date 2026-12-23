using System;
using System.IO;

namespace DarkLegion.Core
{
    /// <summary>저장 실패를 사용자 데이터 없이 분류한 값.</summary>
    public sealed class CheckpointDiagnostic
    {
        public string Code { get; internal set; }
        public string Stage { get; internal set; }
        public string ExceptionType { get; internal set; }
    }

    /// <summary>
    /// 저장 파일 하나를 안전하게 바꾸는 공용 절차. 공식 런·프로필·설정 저장과 레거시 <see cref="SaveFileStore"/>가 함께 쓴다.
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
