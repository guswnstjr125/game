using System;
using System.Collections.Generic;

namespace DarkLegion.Core
{
    /// <summary>기준 화면(1920×1080, 왼쪽 위가 원점) 안의 자리. 화면 배율은 CanvasScaler가 그림과 클릭에 똑같이 적용한다.</summary>
    public readonly struct UiArea
    {
        public float X { get; }
        public float Y { get; }
        public float Width { get; }
        public float Height { get; }
        public float Right => X + Width;
        public float Bottom => Y + Height;
        /// <summary>화면 가운데를 원점으로 본 중심 (uGUI 좌표, 위가 +).</summary>
        public float CenterX => X + Width / 2f - 960f;
        public float CenterY => 540f - Y - Height / 2f;

        public UiArea(float x, float y, float width, float height)
        {
            X = x; Y = y; Width = width; Height = height;
        }

        public bool Overlaps(UiArea other) => X < other.Right && other.X < Right && Y < other.Bottom && other.Y < Bottom;
        public override string ToString() => X + "," + Y + " " + Width + "x" + Height;
    }

    /// <summary>
    /// 전투 화면 A안 배치 (§7.4.1, DC-UI-04, DH-16). 자리만 정한다. 칸의 위치는 전투 규칙에 영향을 주지 않는다.
    /// </summary>
    public static class BattleLayout
    {
        public const int TrapSlots = 3;
        public const int HandLimit = 10;

        public static readonly UiArea TopBar = new UiArea(0, 0, 1920, 56);
        public static readonly UiArea Effects = new UiArea(0, 56, 1920, 48);
        public static readonly UiArea Player = new UiArea(24, 180, 200, 400);
        public static readonly UiArea Boss = new UiArea(1696, 180, 200, 400);
        /// <summary>일반·정예전의 남은 대기 적 수. 보스전에는 같은 자리를 본체가 쓴다.</summary>
        public static readonly UiArea Reserve = new UiArea(1696, 240, 200, 92);
        public static readonly UiArea Guide = new UiArea(984, 600, 912, 88);
        public static readonly UiArea Crystal = new UiArea(24, 700, 360, 64);
        public static readonly UiArea Presentation = new UiArea(960, 700, 440, 64);
        public static readonly UiArea AutoAttack = new UiArea(1440, 700, 216, 64);
        public static readonly UiArea EndTurn = new UiArea(1680, 700, 216, 64);

        /// <summary>전투 기록 띠 (PNL-02). 열려 있어도 누르는 자리를 가리지 않는다. 공식 전투에서 비는 연출 도구 자리만 겹친다.</summary>
        public static readonly UiArea Log = new UiArea(396, 690, 1032, 130);

        public static UiArea Ally(int index) => new UiArea(240 + 176 * Slot(index, BattleField.AllySlotCount), 240, 168, 300);
        public static UiArea Enemy(int index) => new UiArea(984 + 176 * Slot(index, BattleField.EnemySlotCount), 240, 168, 300);
        public static UiArea Intent(int index) => new UiArea(984 + 176 * Slot(index, BattleField.EnemySlotCount), 184, 168, 52);
        public static UiArea Trap(int index) => new UiArea(240 + 236 * Slot(index, TrapSlots), 600, 224, 88);

        /// <summary>손패. 10장이 겹치지 않고, 적으면 가운데로 모은다.</summary>
        public static UiArea Hand(int index, int count)
        {
            Slot(index, count);
            if (count > HandLimit) throw new ArgumentOutOfRangeException(nameof(count));
            return new UiArea(960f - (176f * count + 12f * (count - 1)) / 2f + 188f * index, 824, 176, 248);
        }

        /// <summary>확대한 손패 (1.35배). 카드 중심을 따르되 화면 밖으로 나가지 않는다.</summary>
        public static UiArea HandZoom(int index, int count)
        {
            var card = Hand(index, count);
            float x = card.X + card.Width / 2f - 119f;
            return new UiArea(Math.Max(0f, Math.Min(1920f - 238f, x)), 737, 238, 335);
        }

        /// <summary>같은 층에서 함께 보이는, 누르거나 읽는 자리 전부. 서로 겹치지 않아야 한다.</summary>
        public static IEnumerable<UiArea> All(bool boss)
        {
            yield return TopBar;
            yield return Effects;
            yield return Player;
            for (int i = 0; i < BattleField.AllySlotCount; i++) yield return Ally(i);
            for (int i = 0; i < BattleField.EnemySlotCount; i++)
            {
                yield return Enemy(i);
                yield return Intent(i);
            }
            yield return boss ? Boss : Reserve;
            for (int i = 0; i < TrapSlots; i++) yield return Trap(i);
            yield return Guide;
            yield return Crystal;
            yield return Presentation;
            yield return AutoAttack;
            yield return EndTurn;
            for (int i = 0; i < HandLimit; i++) yield return Hand(i, HandLimit);
        }

        static int Slot(int index, int count)
        {
            if (index < 0 || index >= count) throw new ArgumentOutOfRangeException(nameof(index));
            return index;
        }
    }
}
