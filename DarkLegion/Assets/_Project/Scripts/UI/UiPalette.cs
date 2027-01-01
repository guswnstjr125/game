using System;
using DarkLegion.Core;
using UnityEngine;
using UnityEngine.EventSystems;

namespace DarkLegion.UI
{
    /// <summary>모든 새 화면의 색이 지나는 곳. 색약 모드를 여기서 한 번만 적용한다 (§7.7).</summary>
    static class UiPalette
    {
        internal static AppColorMode Mode { get; set; }

        internal static Color Map(Color color)
        {
            if (Mode == AppColorMode.Off) return color;
            var c = ColorVision.Correct(Mode, color.r, color.g, color.b);
            return new Color(c.r, c.g, c.b, color.a);
        }
    }

    /// <summary>클릭과 키보드 제출이 다른 일을 하는 버튼. 제출 동작이 없으면 보통 버튼과 같다.</summary>
    sealed class SubmitButton : UnityEngine.UI.Button
    {
        internal Action Submitted;

        public override void OnSubmit(BaseEventData eventData)
        {
            if (Submitted == null) base.OnSubmit(eventData);
            else if (IsActive() && IsInteractable()) Submitted();
        }
    }

    /// <summary>실제 화면과 수직 동기화.</summary>
    sealed class UnityAppDisplay : IAppDisplay
    {
        public int MonitorWidth => UnityEngine.Display.main.systemWidth;
        public int MonitorHeight => UnityEngine.Display.main.systemHeight;

        public void SetScreen(int width, int height, AppScreenMode mode) => Screen.SetResolution(width, height,
            mode == AppScreenMode.FullScreen ? FullScreenMode.ExclusiveFullScreen
            : mode == AppScreenMode.Window ? FullScreenMode.Windowed : FullScreenMode.FullScreenWindow);

        public void SetVSync(bool on) => QualitySettings.vSyncCount = on ? 1 : 0;
    }

    /// <summary>올리거나 초점이 오면 상세를 보이고 벗어나면 닫는다.</summary>
    sealed class HoverTip : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, ISelectHandler, IDeselectHandler
    {
        internal Action<HoverTip> Show;
        internal Action<HoverTip> Hide;
        /// <summary>상세를 아래에 띄운다. 위에 읽어야 할 것(적의 예고)이 있는 자리에 쓴다.</summary>
        internal bool Below;

        public void OnPointerEnter(PointerEventData eventData) => Show?.Invoke(this);
        public void OnPointerExit(PointerEventData eventData) => Hide?.Invoke(this);
        public void OnSelect(BaseEventData eventData) => Show?.Invoke(this);
        public void OnDeselect(BaseEventData eventData) => Hide?.Invoke(this);
        void OnDisable() => Hide?.Invoke(this);
    }
}
