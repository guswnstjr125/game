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
            _files[Normalize(path)] = contents ?? string.Empty;
        }

        public void Move(string source, string destination)
        {
            string src = Normalize(source);
            string dst = Normalize(destination);
            if (!_files.TryGetValue(src, out string text))
                throw new FileNotFoundException("in-memory source not found", source);
            if (_files.ContainsKey(dst))
                throw new IOException("in-memory destination already exists: " + destination);
            _files[dst] = text;
            _files.Remove(src);
        }

        public void Replace(string source, string destination)
        {
            string src = Normalize(source);
            string dst = Normalize(destination);
            if (!_files.TryGetValue(src, out string text))
                throw new FileNotFoundException("in-memory source not found", source);
            _files[dst] = text;
            _files.Remove(src);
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

        private static string Normalize(string path) =>
            (path ?? string.Empty).Replace('\\', '/').Trim();
    }
}
