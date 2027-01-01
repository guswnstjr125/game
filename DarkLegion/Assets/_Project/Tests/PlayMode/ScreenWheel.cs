using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DarkLegion.Tests.PlayMode
{
    /// <summary>가로로 넘기는 줄을 사람이 하듯 휠로만 넘긴다. 휠은 레이캐스트가 닿는 곳에서만 듣는다.</summary>
    static class ScreenWheel
    {
        internal static Rect WorldRect(RectTransform rect)
        {
            var c = new Vector3[4];
            rect.GetWorldCorners(c);
            return Rect.MinMaxRect(c[0].x, c[0].y, c[2].x, c[2].y);
        }

        internal static bool Inside(RectTransform chip, RectTransform view)
        {
            var a = WorldRect(chip);
            var b = WorldRect(view);
            return a.xMin >= b.xMin - 0.5f && a.xMax <= b.xMax + 0.5f;
        }

        /// <summary>칸이 다 보일 때까지 휠을 굴린다. 굴린 횟수를 준다. 넘기는 줄이 아니면 그대로 둔다.</summary>
        internal static int Reveal(RectTransform chip)
        {
            var scroll = chip.GetComponentInParent<ScrollRect>();
            if (scroll == null) return 0;
            int turns = 0;
            for (; !Inside(chip, scroll.viewport); turns++)
            {
                Assert.Less(turns, 80, chip.name + "까지 넘길 수 없다");
                Turn(scroll, WorldRect(chip).center.x > WorldRect(scroll.viewport).center.x ? -1f : 1f);
            }
            return turns;
        }

        internal static void Turn(ScrollRect scroll, float wheel)
        {
            var data = new PointerEventData(EventSystem.current) { position = WorldRect(scroll.viewport).center, scrollDelta = new Vector2(0f, wheel) };
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(data, hits);
            var handler = hits.Count == 0 ? null : ExecuteEvents.GetEventHandler<IScrollHandler>(hits[0].gameObject);
            Assert.AreEqual(scroll.gameObject, handler, scroll.name + "에 휠이 닿지 않는다");
            ExecuteEvents.Execute(handler, data, ExecuteEvents.scrollHandler);
            Canvas.ForceUpdateCanvases();
        }
    }
}
