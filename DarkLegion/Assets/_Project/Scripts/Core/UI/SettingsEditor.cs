using System;
using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>설정이 바꾸는 실제 화면. Unity 구현은 화면 계층에 있다.</summary>
    public interface IAppDisplay
    {
        int MonitorWidth { get; }
        int MonitorHeight { get; }
        void SetScreen(int width, int height, AppScreenMode mode);
        void SetVSync(bool on);
    }

    /// <summary>
    /// 설정 창의 편집 상태 (POP-03-S, §7.7). 해상도와 화면 모드는 적용 뒤 15초 안에 확인해야 저장하고,
    /// 나머지 항목은 바꾸는 즉시 적용·저장한다. 시각은 부르는 쪽이 초 단위로 넘긴다.
    /// </summary>
    public sealed class SettingsEditor
    {
        public const double ConfirmationSeconds = 15;

        readonly AppSettingsStore _store;
        readonly IAppDisplay _display;
        double _deadline;

        public SettingsEditor(AppSettingsStore store, IAppDisplay display)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _display = display ?? throw new ArgumentNullException(nameof(display));
            Supported = AppSettings.Resolutions
                .Where((r, i) => i == 0 || (r.width <= display.MonitorWidth && r.height <= display.MonitorHeight)).ToList().AsReadOnly();
            Discard();
        }

        public AppSettings Saved => _store.Current;
        /// <summary>모니터가 지원하는 16:9 해상도. 가장 작은 값은 항상 있다.</summary>
        public IReadOnlyList<(int width, int height)> Supported { get; }
        public int Width { get; private set; }
        public int Height { get; private set; }
        public AppScreenMode Mode { get; private set; }
        /// <summary>적용한 화면 변경의 확인을 기다린다.</summary>
        public bool WaitingConfirmation { get; private set; }
        public bool ScreenChanged => (Width, Height, Mode) != SavedScreen();

        (int, int, AppScreenMode) SavedScreen()
        {
            var size = Supported.Contains((Saved.Width, Saved.Height)) ? (Saved.Width, Saved.Height) : Supported[Supported.Count - 1];
            return (size.Item1, size.Item2, Saved.Mode);
        }

        /// <summary>앱을 시작할 때 저장된 값을 화면에 적용한다. 지원하지 않는 해상도는 기본값으로 연다.</summary>
        public void ApplySaved(bool screen = true)
        {
            Discard();
            if (screen) _display.SetScreen(Width, Height, Mode);
            _display.SetVSync(Saved.VSync);
        }

        public void StepResolution(int step)
        {
            if (WaitingConfirmation) return;
            var next = Supported[Wrap(IndexOf(Width, Height) + step, Supported.Count)];
            Width = next.width;
            Height = next.height;
        }

        int IndexOf(int width, int height)
        {
            for (int i = 0; i < Supported.Count; i++)
                if (Supported[i] == (width, height)) return i;
            return Supported.Count - 1;
        }

        public void StepMode(int step)
        {
            if (!WaitingConfirmation) Mode = (AppScreenMode)Wrap((int)Mode + step, 3);
        }

        /// <summary>고른 화면을 보여 주고 확인을 기다린다. 아직 저장하지 않는다.</summary>
        public bool ApplyScreen(double now)
        {
            if (WaitingConfirmation || !ScreenChanged) return false;
            _display.SetScreen(Width, Height, Mode);
            WaitingConfirmation = true;
            _deadline = now + ConfirmationSeconds;
            return true;
        }

        public int SecondsLeft(double now) => WaitingConfirmation ? Math.Max(0, (int)Math.Ceiling(_deadline - now)) : 0;

        /// <summary>바꾼 화면을 유지한다.</summary>
        public void Keep()
        {
            if (!WaitingConfirmation) return;
            WaitingConfirmation = false;
            _store.Update(s => { s.Width = Width; s.Height = Height; s.Mode = Mode; });
        }

        /// <summary>이전 화면으로 되돌린다.</summary>
        public void Revert()
        {
            if (!WaitingConfirmation) return;
            WaitingConfirmation = false;
            Discard();
            _display.SetScreen(Width, Height, Mode);
        }

        /// <summary>확인 시간이 지났으면 되돌리고 true.</summary>
        public bool Tick(double now)
        {
            if (!WaitingConfirmation || now < _deadline) return false;
            Revert();
            return true;
        }

        /// <summary>적용하지 않은 화면 값을 버린다.</summary>
        public void Discard()
        {
            if (WaitingConfirmation) return;
            (Width, Height, Mode) = SavedScreen();
        }

        public void SetVSync(bool on)
        {
            _store.Update(s => s.VSync = on);
            _display.SetVSync(on);
        }

        public void StepColorMode(int step) => _store.Update(s => s.ColorMode = (AppColorMode)Wrap((int)s.ColorMode + step, 3));

        public void SetGuide(bool on) => _store.Update(s => s.TutorialEnabled = on);

        /// <summary>즉시 항목은 바로 기본값으로 돌리고, 화면 값은 [적용]을 기다린다. 본 안내 기록은 지우지 않는다.</summary>
        public void ResetToDefaults()
        {
            if (WaitingConfirmation) return;
            var defaults = new AppSettings();
            _store.Update(s => { s.ColorMode = defaults.ColorMode; s.TutorialEnabled = defaults.TutorialEnabled; s.VSync = defaults.VSync; });
            _display.SetVSync(defaults.VSync);
            Width = Supported[Supported.Count - 1].width;
            Height = Supported[Supported.Count - 1].height;
            Mode = defaults.Mode;
        }

        static int Wrap(int value, int count) => (value % count + count) % count;
    }

    /// <summary>
    /// 색약 보정 (§7.7). 그 색각에서 사라지는 차이를 구분되는 채널로 옮긴다. 회색은 그대로다.
    /// 모의 행렬은 Machado 외(2009)의 적록(deutan)·청황(tritan) 완전 이상 값이다.
    /// </summary>
    public static class ColorVision
    {
        static readonly float[] Deutan = { 0.367322f, 0.860646f, -0.227968f, 0.280085f, 0.672501f, 0.047413f, -0.011820f, 0.042940f, 0.968881f };
        static readonly float[] Tritan = { 1.255528f, -0.076749f, -0.178779f, -0.078411f, 0.930809f, 0.147602f, 0.004733f, 0.691367f, 0.303900f };

        public static (float r, float g, float b) Simulate(AppColorMode mode, float r, float g, float b)
        {
            if (mode == AppColorMode.Off) return (r, g, b);
            var m = mode == AppColorMode.RedGreen ? Deutan : Tritan;
            return (Clamp(m[0] * r + m[1] * g + m[2] * b), Clamp(m[3] * r + m[4] * g + m[5] * b), Clamp(m[6] * r + m[7] * g + m[8] * b));
        }

        public static (float r, float g, float b) Correct(AppColorMode mode, float r, float g, float b)
        {
            if (mode == AppColorMode.Off) return (r, g, b);
            var seen = Simulate(mode, r, g, b);
            float lostR = r - seen.r, lostG = g - seen.g, lostB = b - seen.b;
            return mode == AppColorMode.RedGreen
                ? (r, Clamp(g + 0.7f * lostR), Clamp(b + 0.7f * lostR + lostB))
                : (Clamp(r + 0.7f * lostB + lostR), Clamp(g + 0.7f * lostB), b);
        }

        static float Clamp(float value) => Math.Min(1f, Math.Max(0f, value));
    }
}
