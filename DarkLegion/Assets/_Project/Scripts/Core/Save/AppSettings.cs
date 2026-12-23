using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace DarkLegion.Core
{
    public enum AppScreenMode { Borderless, FullScreen, Window }

    public enum AppColorMode { Off, RedGreen, BlueYellow }

    /// <summary>
    /// 앱 설정 값 (DC-DAT-05, §7.7). 게임 결과에 영향이 없고 런·프로필 저장과 별개다.
    /// 해상도가 0이면 아직 고르지 않은 상태이며 화면이 모니터에 맞는 기본값을 쓴다.
    /// </summary>
    public sealed class AppSettings
    {
        public const int CurrentVersion = 1;

        public static readonly IReadOnlyList<(int width, int height)> Resolutions = Array.AsReadOnly(new[]
        {
            (1280, 720), (1920, 1080), (2560, 1440), (3840, 2160)
        });

        public int Width;
        public int Height;
        public AppScreenMode Mode = AppScreenMode.Borderless;
        public bool VSync = true;
        public AppColorMode ColorMode = AppColorMode.Off;
        public bool TutorialOffered;
        public bool TutorialEnabled = true;
        public readonly SortedSet<string> TutorialSeen = new SortedSet<string>(StringComparer.Ordinal);

        public AppSettings Copy()
        {
            var copy = (AppSettings)MemberwiseClone();
            return new AppSettings(copy, TutorialSeen);
        }

        public AppSettings() { }

        AppSettings(AppSettings from, IEnumerable<string> seen)
        {
            Width = from.Width;
            Height = from.Height;
            Mode = from.Mode;
            VSync = from.VSync;
            ColorMode = from.ColorMode;
            TutorialOffered = from.TutorialOffered;
            TutorialEnabled = from.TutorialEnabled;
            foreach (string id in seen) TutorialSeen.Add(id);
        }

        public string ToJson()
        {
            var sb = new StringBuilder();
            sb.Append("{\"version\":").Append(CurrentVersion);
            sb.Append(",\"display\":{\"width\":").Append(Width.ToString(CultureInfo.InvariantCulture))
                .Append(",\"height\":").Append(Height.ToString(CultureInfo.InvariantCulture))
                .Append(",\"mode\":\"").Append(Mode).Append("\",\"vsync\":").Append(Bool(VSync)).Append('}');
            sb.Append(",\"accessibility\":{\"colorMode\":\"").Append(ColorMode).Append("\"}");
            sb.Append(",\"tutorial\":{\"offered\":").Append(Bool(TutorialOffered))
                .Append(",\"enabled\":").Append(Bool(TutorialEnabled))
                .Append(",\"seen\":[").Append(string.Join(",", TutorialSeen.Select(id => "\"" + id + "\""))).Append("]}}");
            return sb.ToString();
        }

        static string Bool(bool value) => value ? "true" : "false";

        /// <summary>모르는 필드는 무시하고, 없거나 범위를 벗어난 값은 그 항목만 기본값으로 둔다. JSON이 아니면 예외다.</summary>
        public static AppSettings FromJson(string json)
        {
            if (!(Json.Parse(json) is Dictionary<string, object> root)) throw new FormatException("settings root must be an object");
            var settings = new AppSettings();
            var display = Section(root, "display");
            int width = Int(display, "width"), height = Int(display, "height");
            if (Resolutions.Contains((width, height))) { settings.Width = width; settings.Height = height; }
            settings.Mode = Choice(display, "mode", settings.Mode);
            settings.VSync = Flag(display, "vsync", settings.VSync);
            settings.ColorMode = Choice(Section(root, "accessibility"), "colorMode", settings.ColorMode);
            var tutorial = Section(root, "tutorial");
            settings.TutorialOffered = Flag(tutorial, "offered", settings.TutorialOffered);
            settings.TutorialEnabled = Flag(tutorial, "enabled", settings.TutorialEnabled);
            if (tutorial.TryGetValue("seen", out object seen) && seen is List<object> ids)
                foreach (string id in ids.OfType<string>().Where(IsPlainId)) settings.TutorialSeen.Add(id);
            return settings;
        }

        /// <summary>안내 ID는 영문·숫자·<c>-_</c>만 쓴다. 저장 문자열에 이스케이프가 필요 없다.</summary>
        public static bool IsPlainId(string id) =>
            !string.IsNullOrEmpty(id) && id.All(c => c < 128 && (char.IsLetterOrDigit(c) || c == '-' || c == '_'));

        static Dictionary<string, object> Section(Dictionary<string, object> root, string name) =>
            root.TryGetValue(name, out object value) && value is Dictionary<string, object> section ? section : new Dictionary<string, object>();

        static bool Flag(Dictionary<string, object> section, string name, bool fallback) =>
            section.TryGetValue(name, out object value) && value is bool flag ? flag : fallback;

        static int Int(Dictionary<string, object> section, string name)
        {
            if (!section.TryGetValue(name, out object value)) return 0;
            switch (value)
            {
                case int i: return i;
                case long l when l >= 0 && l <= int.MaxValue: return (int)l;
                case double d when d >= 0 && d <= int.MaxValue && Math.Floor(d) == d: return (int)d;
                default: return 0;
            }
        }

        static T Choice<T>(Dictionary<string, object> section, string name, T fallback) where T : struct, Enum =>
            section.TryGetValue(name, out object value) && value is string text
            && Enum.GetNames(typeof(T)).Contains(text) && Enum.TryParse(text, out T parsed) ? parsed : fallback;
    }

    /// <summary>
    /// 앱 설정 파일 <c>settings.json</c> (DC-DAT-05). 런·프로필과 같은 폴더에 두지만 서로 읽지 않는다.
    /// 쓰지 못해도 게임을 막지 않고, 이번 실행 동안 <see cref="Current"/>에만 남는다.
    /// </summary>
    public sealed class AppSettingsStore
    {
        public const string FileName = "settings.json";

        readonly string _directory;
        readonly ISaveFileSystem _files;

        public AppSettingsStore(string directory, ISaveFileSystem files = null)
        {
            if (string.IsNullOrWhiteSpace(directory)) throw new ArgumentException("directory is required", nameof(directory));
            _directory = directory;
            _files = files ?? new PhysicalSaveFileSystem();
            Current = Load();
        }

        public AppSettings Current { get; private set; }

        /// <summary>마지막 저장이 실패했다. 화면이 알림을 한 번 띄운다.</summary>
        public bool LastSaveFailed { get; private set; }

        public string FilePath => Path.Combine(_directory, FileName);

        /// <summary>값을 바꾸고 저장한다. 저장에 실패해도 바꾼 값은 이번 실행 동안 유지된다.</summary>
        public bool Update(Action<AppSettings> change)
        {
            var next = Current.Copy();
            change(next);
            Current = next;
            lock (SaveFileStore.SaveWriteLock)
                LastSaveFailed = !SaveFileStore.AtomicWrite(_files, _directory, FilePath, next.ToJson, text => AppSettings.FromJson(text), out _);
            return !LastSaveFailed;
        }

        AppSettings Load()
        {
            lock (SaveFileStore.SaveWriteLock)
            {
                try
                {
                    return _files.Exists(FilePath) ? AppSettings.FromJson(_files.ReadAllText(FilePath)) : new AppSettings();
                }
                catch (Exception ex) when (ex is FormatException || ex is ArgumentException)
                {
                    KeepDamagedFile();
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException) { }
                return new AppSettings();
            }
        }

        /// <summary>읽을 수 없는 원본을 <c>.bad</c>로 남긴다. 이전에 남긴 파일은 덮지 않는다.</summary>
        void KeepDamagedFile()
        {
            try
            {
                string bad = FilePath + ".bad";
                for (int i = 1; _files.Exists(bad); i++) bad = FilePath + ".bad" + i.ToString(CultureInfo.InvariantCulture);
                _files.Move(FilePath, bad);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException) { }
        }
    }
}
