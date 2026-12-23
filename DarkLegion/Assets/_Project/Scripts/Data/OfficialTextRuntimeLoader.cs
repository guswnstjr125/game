using System;
using System.IO;
using DarkLegion.Core;
using UnityEngine;

namespace DarkLegion.Data
{
    /// <summary>
    /// 공식 문구 표를 제품 실행마다 한 번만 읽는다 (IMP-092, RD-18 §17). 화면은 파일을 다시 읽지 않는다.
    /// 표가 없거나 틀리면 오류를 한 번 남기고, 화면은 <c>[MISSING:키]</c>를 보이며 계속 진행한다.
    /// </summary>
    public static class OfficialTextRuntimeLoader
    {
        static OfficialTextCatalog _loaded;

        public static OfficialTextCatalog Shared
        {
            get
            {
                if (_loaded != null) return _loaded;
                _loaded = Read(Path.GetFullPath(Path.Combine(Application.dataPath, "..", OfficialTextCatalog.RelativePath)));
                if (_loaded.Errors.Count > 0) Debug.LogError("공식 문구 표 오류 " + _loaded.Errors.Count + "건: " + string.Join(" | ", _loaded.Errors));
                return _loaded;
            }
        }

        public static OfficialTextCatalog Read(string path)
        {
            try
            {
                return OfficialTextCatalog.Parse(File.ReadAllText(path));
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                return OfficialTextCatalog.Unavailable("공식 문구 표를 읽지 못했습니다: " + path + ". " + error.Message);
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Reset() => _loaded = null;
    }
}
