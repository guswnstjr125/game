using System;
using System.IO;

namespace DarkLegion.UI
{
    /// <summary>
    /// QA 실행 옵션(<c>-darkLegionQa</c>)의 격리 저장 위치. 공식 화면과 레거시 화면이 함께 쓴다.
    /// 에디터와 플레이어는 서로 다른 폴더를 쓰고, 저장소를 열기 전에 정한다.
    /// </summary>
    public static class QaSaveDirectory
    {
        /// <summary>QA 옵션이 있으면 격리 폴더를 만들어 돌려주고, 없으면 null이다.</summary>
        public static string Resolve(string[] args)
        {
            if (Array.IndexOf(args, "-darkLegionQa") < 0) return null;
#if UNITY_EDITOR
            const string qaFolder = "DarkLegion-QA-45";
#else
            const string qaFolder = "DarkLegion-Player-QA";
#endif
            string path = Path.Combine(Path.GetTempPath(), qaFolder, "6cb99920");
            var directory = new DirectoryInfo(path);
            for (var parent = directory; parent != null; parent = parent.Parent)
                if (parent.Exists && (parent.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("QA 저장 경로에 연결 경로가 있습니다.");
            directory.Create();
            return directory.FullName;
        }
    }
}
