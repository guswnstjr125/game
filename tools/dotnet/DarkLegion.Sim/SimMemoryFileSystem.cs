using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    /// <summary>
    /// 공식 시뮬레이터 전용 인메모리 <see cref="ISaveFileSystem"/> 구현 (IMP-060).
    /// 실제 디스크 및 사용자 저장 경로에 일절 접근하지 않으면서 <see cref="OfficialRunCheckpointSession"/>의
    /// 공식 Run v4 체크포인트 직렬화·검증 계약을 그대로 실행한다.
    /// </summary>
    public sealed class SimMemoryFileSystem : ISaveFileSystem
    {
        private readonly Dictionary<string, string> _files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>쓰기 연산 누적 수 (거부된 명령의 저장 무변경 검증용).</summary>
        public int WriteOperationCount { get; private set; }

        /// <summary>
        /// 시험 전용 쓰기 오류 주입 훅. null이 아니고 true를 반환하면 <see cref="IOException"/>을 발생시켜
        /// 공식 체크포인트 저장 실패(<c>SaveBlocked</c> → <c>simulation_error</c>) 경로를 검증한다.
        /// </summary>
        public Func<string, int, bool> ShouldFailWrite { get; set; }

        public void CreateDirectory(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("path is required", nameof(path));
        }

        public bool Exists(string path) => !string.IsNullOrWhiteSpace(path) && _files.ContainsKey(Normalize(path));

        public string ReadAllText(string path)
        {
            string key = Normalize(path);
            if (!_files.TryGetValue(key, out string text))
                throw new FileNotFoundException("in-memory save file not found", path);
            return text;
        }

        public void WriteAllText(string path, string contents)
        {
            string key = Normalize(path);
            if (ShouldFailWrite != null && ShouldFailWrite(key, WriteOperationCount))
                throw new IOException("simulated in-memory write failure: " + path);
            _files[key] = contents ?? string.Empty;
            WriteOperationCount++;
        }

        public void Move(string source, string destination)
        {
            string src = Normalize(source);
            string dst = Normalize(destination);
            if (ShouldFailWrite != null && ShouldFailWrite(dst, WriteOperationCount))
                throw new IOException("simulated in-memory move failure: " + destination);
            if (!_files.TryGetValue(src, out string text))
                throw new FileNotFoundException("in-memory source not found", source);
            if (_files.ContainsKey(dst))
                throw new IOException("in-memory destination already exists: " + destination);
            _files[dst] = text;
            _files.Remove(src);
            WriteOperationCount++;
        }

        public void Replace(string source, string destination)
        {
            string src = Normalize(source);
            string dst = Normalize(destination);
            if (ShouldFailWrite != null && ShouldFailWrite(dst, WriteOperationCount))
                throw new IOException("simulated in-memory replace failure: " + destination);
            if (!_files.TryGetValue(src, out string text))
                throw new FileNotFoundException("in-memory source not found", source);
            _files[dst] = text;
            _files.Remove(src);
            WriteOperationCount++;
        }

        public void Delete(string path)
        {
            if (!string.IsNullOrWhiteSpace(path)) _files.Remove(Normalize(path));
        }

        public string[] GetFiles(string path, string pattern)
        {
            string prefix = Normalize(path).TrimEnd('/') + "/";
            string suffix = pattern != null && pattern.StartsWith("*", StringComparison.Ordinal) ? pattern.Substring(1) : null;
            return _files.Keys
                .Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                    && (suffix == null || k.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)))
                .OrderBy(k => k, StringComparer.Ordinal)
                .ToArray();
        }

        /// <summary>현재 인메모리 저장 파일 전체의 결정적 스냅샷을 반환한다.</summary>
        public IReadOnlyDictionary<string, string> SnapshotFiles()
        {
            var copy = new SortedDictionary<string, string>(_files, StringComparer.OrdinalIgnoreCase);
            return new System.Collections.ObjectModel.ReadOnlyDictionary<string, string>(copy);
        }

        private static string Normalize(string path) =>
            (path ?? string.Empty).Replace('\\', '/').Trim();
    }
}
