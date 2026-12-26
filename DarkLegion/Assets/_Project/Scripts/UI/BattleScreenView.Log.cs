using System;
using DarkLegion.Core;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace DarkLegion.UI
{
    /// <summary>
    /// 전투 기록 패널 (PNL-02, #249). <see cref="BattleLog"/>을 읽기만 한다. 진행 입력을 막지 않는다.
    /// 평소에는 누르는 자리와 겹치지 않는 아래 가운데 띠에, 일시정지 중에는 메뉴 위에 크게 뜬다.
    /// </summary>
    public sealed partial class BattleScreenView
    {
        const float LogRow = 31f;
        const float LogSide = 150f;

        GameObject _logGo;
        Canvas _logCanvas;
        /// <summary>맨 아래 줄에서 위로 넘긴 줄 수. 0이면 가장 최근 줄을 따라간다.</summary>
        int _logBack;
        int _logSeen;
        bool _logPaused;

        bool LogOpen => _logGo != null;
        int LogRows => Mathf.FloorToInt(((_logPaused ? 800f : BattleLayout.Log.Height) - 4f) / LogRow);

        void ToggleLog()
        {
            if (CloseLog() || _session.Log == null) return;
            _logBack = 0;
            DrawLog();
        }

        /// <summary>열려 있던 전투 기록을 닫았으면 true.</summary>
        bool CloseLog()
        {
            if (!LogOpen) return false;
            _logGo.SetActive(false);
            Destroy(_logGo);
            _logGo = null;
            if (_linkRow != null) UiKit.Clear(_linkRow);
            return true;
        }

        /// <summary>매 프레임 부른다. 새 줄이 생겼거나 일시정지가 바뀐 때만 다시 그린다.</summary>
        void UpdateLog(Keyboard keys)
        {
            if (_session == null || _session.Log == null) return;
            if (keys != null && InspectOpen() && Can(UiInputRequest.Inspect))
            {
                if (keys.lKey.wasPressedThisFrame) ToggleLog();
                else if (LogOpen && keys.pageUpKey.wasPressedThisFrame) ScrollLog(LogRows - 1);
                else if (LogOpen && keys.pageDownKey.wasPressedThisFrame) ScrollLog(1 - LogRows);
            }
            if (LogOpen && (_logSeen != _session.Log.Total || _logPaused != _session.Paused)) DrawLog();
        }

        void ScrollLog(int lines)
        {
            int next = Mathf.Clamp(_logBack + lines, 0, Mathf.Max(0, _session.Log.Lines.Count - LogRows));
            if (next == _logBack) return;
            _logBack = next;
            DrawLog();
        }

        void DrawLog()
        {
            var log = _session.Log;
            // 지난 줄을 읽는 동안 새 줄이 생겨도 보던 자리를 지킨다.
            if (LogOpen && _logBack > 0) _logBack += log.Total - _logSeen;
            CloseLog();
            _logSeen = log.Total;
            _logPaused = _session.Paused;
            int rows = LogRows, count = log.Lines.Count;
            _logBack = Mathf.Clamp(_logBack, 0, Mathf.Max(0, count - rows));

            var area = BattleLayout.Log;
            float width = _logPaused ? 1100f : area.Width, height = _logPaused ? 800f : area.Height;
            var panel = UiKit.Box(_board, "BattleLog", _logPaused ? UiKit.Back : UiKit.Panel,
                _logPaused ? 0f : area.CenterX, _logPaused ? 0f : area.CenterY, width, height);
            _logGo = panel.gameObject;
            panel.SetSiblingIndex(_aimRow.GetSiblingIndex()); // 대상 표시와 확대한 손패는 기록 위에 그린다
            UiKit.Frame(panel, width, height, 2f, Quiet);
            _logCanvas = _logGo.AddComponent<Canvas>();
            _logGo.AddComponent<GraphicRaycaster>();
            _logCanvas.overrideSorting = _logPaused;
            if (_logPaused) _logCanvas.sortingOrder = 75; // 일시정지 메뉴(70) 위, 오류 창(100) 아래
            _logGo.AddComponent<LogWheel>().Scrolled = steps => { if (InspectOpen()) ScrollLog(steps * 3); };

            float side = width / 2f - LogSide / 2f;
            UiKit.Text(panel, "LogTitle", "전투 기록", 22, side, height / 2f - 22f, LogSide, 34f);
            int first = Mathf.Max(0, count - rows - _logBack);
            UiKit.Text(panel, "LogPosition", count == 0 ? "" : (first + 1) + "~" + Mathf.Min(count, first + rows) + " / " + count, 21, side, height / 2f - 54f, LogSide, 32f).color = Quiet;
            NoFocus(UiKit.Button(panel, "CloseLog", "닫기 (L)", side, -height / 2f + 30f, LogSide - 12f, 48f, () => CloseLog(), 22));

            float textWidth = width - LogSide - 24f, left = -width / 2f + 12f;
            if (count == 0) UiKit.Text(panel, "LogEmpty", "아직 기록이 없습니다.", 21, left + textWidth / 2f, 0f, textWidth, 32f).color = Quiet;
            for (int i = 0; i < rows && first + i < count; i++) DrawLogLine(panel, log.Lines[first + i], i, left, height / 2f - 2f - LogRow * (i + 0.5f), textWidth);
        }

        void DrawLogLine(RectTransform panel, BattleLogLine line, int index, float left, float y, float width)
        {
            var row = UiKit.Box(panel, "LogLine_" + (index + 1), Color.clear, left + width / 2f, y, width, LogRow);
            string body = Display.LogText(line);
            if (line.IsRound)
            {
                UiKit.Text(row, "Text", "— " + body + " —", 21, 0f, 0f, width, 32f).color = Warn;
                return;
            }
            float indent = 24f * Mathf.Min(line.Depth, 4);
            UiKit.Text(row, "Text", (line.Depth > 0 ? "└ " : "") + body, 21, indent / 2f, 0f, width - indent, 32f, TextAlignmentOptions.MidlineLeft)
                .color = line.Depth > 0 ? Quiet : Color.white;
            if (line.ActorUnitId == null && line.TargetUnitId == null) return;
            var hover = row.gameObject.AddComponent<HoverTip>();
            hover.Show = _ =>
            {
                UiKit.Clear(_linkRow);
                Mark(UnitBox(line.ActorUnitId), "LogTarget");
                if (line.TargetUnitId != line.ActorUnitId) Mark(UnitBox(line.TargetUnitId), "LogTarget");
            };
            hover.Hide = _ => { if (_linkRow != null) UiKit.Clear(_linkRow); };
        }

        /// <summary>지금 화면에 있는 그 유닛의 칸. 죽었거나 떠났으면 null.</summary>
        Transform UnitBox(string unitId)
        {
            if (unitId == null) return null;
            if (unitId == _session.Context.Player?.UnitId) return _playerRow.Find("Player");
            var snap = _session.Capture();
            int ally = Array.FindIndex(snap.Allies, a => a.Occupied && a.UnitId == unitId);
            if (ally >= 0) return _allyRow.Find("Ally_" + (ally + 1));
            int enemy = Array.FindIndex(snap.Enemies, e => e.Occupied && e.UnitId == unitId);
            if (enemy >= 0) return _enemyRow.Find("Enemy_" + (enemy + 1));
            return snap.Boss != null && snap.Boss.UnitId == unitId ? _bossRow.Find("Boss") : null;
        }
    }

    /// <summary>패널 위에서 굴린 휠. 위로 굴리면 지난 줄을 본다.</summary>
    sealed class LogWheel : MonoBehaviour, IScrollHandler
    {
        internal Action<int> Scrolled;
        public void OnScroll(PointerEventData eventData)
        {
            if (eventData.scrollDelta.y != 0f) Scrolled?.Invoke(eventData.scrollDelta.y > 0f ? 1 : -1);
        }
    }
}
