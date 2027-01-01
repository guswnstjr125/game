using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using DarkLegion.Core;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DarkLegion.Tests.PlayMode
{
    /// <summary>
    /// 한 화면에 반드시 있어야 하는 것과 그 값 (상세 설계 §7.3·§7.4). 값은 화면이 아니라 게임 상태에서 온다.
    /// 이름은 물건 이름이거나 "부모/이름"이다.
    /// </summary>
    sealed class Imp099Expect
    {
        internal sealed class Item
        {
            internal string Name;
            internal bool Button;
            /// <summary>눌려야 하는 버튼이면 true, 막혀 있어야 하면 false, 상관없으면 null.</summary>
            internal bool? Open;
            internal string[] Parts;
            internal float Size;
        }

        internal readonly List<Item> Items = new List<Item>();
        internal readonly List<string> Gone = new List<string>();
        internal readonly List<string> Marked = new List<string>();
        internal readonly List<string> Overlays = new List<string>();

        /// <summary>있어야 하고, 실제로 눌리는지가 <paramref name="open"/>과 같아야 하는 버튼.</summary>
        internal Imp099Expect Button(string name, bool? open = true, params string[] parts)
        {
            Items.Add(new Item { Name = name, Button = true, Open = open, Parts = parts });
            return this;
        }

        /// <summary>눈에 보이는 글자에 <paramref name="parts"/>가 모두 있어야 한다.</summary>
        internal Imp099Expect Text(string name, params string[] parts)
        {
            Items.Add(new Item { Name = name, Parts = parts });
            return this;
        }

        /// <summary>본문. 줄이기 전 크기가 24 이상이어야 한다 (RD-20 §13).</summary>
        internal Imp099Expect Body(string name, params string[] parts)
        {
            Items.Add(new Item { Name = name, Parts = parts, Size = 24f });
            return this;
        }

        internal Imp099Expect Absent(string name) { Gone.Add(name); return this; }

        /// <summary>고른 상태를 색 말고 테두리로도 보여야 한다.</summary>
        internal Imp099Expect Framed(string name) { Marked.Add(name); return this; }

        internal readonly List<(string name, string[] parts)> Banned = new List<(string, string[])>();
        internal readonly List<string> Emphasised = new List<string>();
        internal readonly List<(string name, string[] all, int least)> Counted = new List<(string, string[], int)>();
        internal readonly List<(string name, string[] chips)> Rows = new List<(string, string[])>();
        internal readonly List<(string[] names, string pattern, int times)> Exact = new List<(string[], string, int)>();
        internal string[] Linked;
        internal string LinkedFrom;
        internal string[] Trapped;

        /// <summary>눈에 보이면 안 되는 글.</summary>
        internal Imp099Expect Never(string name, params string[] parts) { Banned.Add((name, parts)); return this; }

        /// <summary>↑·↓가 붙은 수치는 기호와 함께 색으로도 구분해야 한다 (RD-20 §6.2).</summary>
        internal Imp099Expect Emphasis(string name) { Emphasised.Add(name); return this; }

        /// <summary><paramref name="all"/> 가운데 정확히 <paramref name="limit"/>개(모자라면 전부)가 한 번씩 보이고, 못 보인 수가 정확히 +N으로 보여야 한다 (RD-20 §13).</summary>
        internal Imp099Expect Rest(string name, string[] all, int limit) { Counted.Add((name, all, limit)); return this; }

        /// <summary>띄어쓰기를 뺀 글에서 이 꼴이 정확히 몇 번 보이는지 센다. 하나가 여러 몫을 대신하거나 겹쳐 보이면 걸린다.</summary>
        internal Imp099Expect Times(string[] names, string pattern, int times) { Exact.Add((names, pattern, times)); return this; }

        /// <summary>적힌 글이 저마다 적힌 횟수만큼만 보여야 한다. 같은 글을 두 번 적으면 두 번 보여야 한다.</summary>
        internal Imp099Expect Once(string[] names, params string[] parts)
        {
            foreach (var part in parts.GroupBy(p => p)) Times(names, Literal(part.Key), part.Count());
            return this;
        }

        internal static string Literal(string part)
        {
            string text = Regex.Replace(part, @"\s+", "");
            return (char.IsDigit(text[0]) ? @"(?<!\d)" : "") + Regex.Escape(text) + (char.IsDigit(text[text.Length - 1]) ? @"(?!\d)" : "");
        }

        /// <summary>이 줄에는 이 칸들만 이 순서로 있고, 창 밖의 칸은 휠로 실제로 닿아야 한다 (RD-20 §10.1·§13).</summary>
        internal Imp099Expect Row(string name, params string[] chips) { Rows.Add((name, chips)); return this; }

        /// <summary><paramref name="from"/>에서 정확히 이 칸들까지 선이 이어지고, 그 칸들에 저마다 테두리가 있어야 한다. 비우면 둘 다 없어야 한다 (RD-20 §9.1).</summary>
        internal Imp099Expect Links(string from, params string[] targets) { LinkedFrom = from; Linked = targets; return this; }

        /// <summary>발동할 함정 칸에만 표시가 있어야 한다.</summary>
        internal Imp099Expect Traps(params string[] traps) { Trapped = traps; return this; }

        /// <summary>아래를 가리거나 막도록 설계된 물건 (짧은 상세, 확대한 손패, 안내 창).</summary>
        internal Imp099Expect Over(params string[] names) { Overlays.AddRange(names); return this; }
    }

    /// <summary>
    /// 지금 보이는 화면을 정해진 해상도로 배치해 RD-20 §13·§7.7의 기준을 잰다 (RC-UI30·31).
    /// 물건은 이름이 아니라 개체로 구분하고, 여러 Canvas를 실제로 그려지는 순서로 한 줄에 놓고 본다.
    /// 제품 Canvas를 그 크기의 그림에 그리게 했다가 되돌린다. 실제 창 확인을 대신하지 않는다.
    /// </summary>
    static class Imp099ScreenAudit
    {
        internal static readonly Vector2Int[] Resolutions = { new Vector2Int(1280, 720), new Vector2Int(1920, 1080), new Vector2Int(3840, 2160) };

        const string Amount = @"[+\-−]?\d+(?:/\d+)?(?: *→ *[+\-−]?\d+(?:/\d+)?)?";

        /// <summary>
        /// 능력치와 비용을 보이는 자리의 숫자. 1080p에서 28 이상이어야 한다 (RD-20 §13).
        /// 앞이 줄머리·구분 기호·다른 능력치이고, 뒤가 줄끝·구분 기호·다른 능력치·할인이면 보이는 자리다.
        /// "HP 8 이상 필요"처럼 문장 속에 나오는 수는 본문이다.
        /// </summary>
        static readonly Regex KeyNumber = new Regex(
            @"(?<=^ *|  |· |\] *|\(|\d |최대 |부활 )(?:HP|ATK|비용) (?<n>" + Amount + @")(?=[↑↓]?(?: *$|  | *·| *\)| (?:HP|ATK|DEF|비용) | *\((?:[+\-−]\d|최대|기본)| 할인))", RegexOptions.Multiline);

        /// <summary>능력치 이름과 값. 말줄임으로 잃으면 안 되고, 다른 줄로 갈라지면 읽을 수 없다.</summary>
        static readonly Regex StatPair = new Regex(@"(?:HP|ATK|DEF|비용) +" + Amount + "[↑↓]?");

        static readonly char[] Signs = { '+', '-', '−' };

        static readonly Regex OfficialScreen = new Regex(@"^(SCR|OVL|PNL|POP|TIP)-\d\d");
        static readonly Regex Tags = new Regex(@"<[^<>]*>");
        static readonly Regex Spaces = new Regex(@"\s+");

        /// <summary>환경 변수로 폴더를 주면 그림도 남긴다. 눈으로 볼 때만 쓴다.</summary>
        static readonly string Captures = Environment.GetEnvironmentVariable("DARKLEGION_QA_CAPTURE");

        internal static List<string> Run(string screen, Imp099Expect expect = null)
        {
            var problems = new List<string>();
            if (expect == null && OfficialScreen.IsMatch(screen)) problems.Add(screen + ": 필수 요소 목록이 없는 공식 화면");
            var canvases = UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None)
                .Where(c => c.isRootCanvas && c.isActiveAndEnabled && c.renderMode == RenderMode.ScreenSpaceOverlay).OrderBy(c => c.sortingOrder).ToArray();
            var camera = new GameObject("AuditCamera").AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            foreach (var size in Resolutions)
            {
                var target = new RenderTexture(size.x, size.y, 24);
                camera.targetTexture = target;
                foreach (var canvas in canvases)
                {
                    canvas.renderMode = RenderMode.ScreenSpaceCamera;
                    canvas.worldCamera = camera;
                    canvas.planeDistance = 10f;
                }
                Relayout(canvases);
                foreach (var canvas in canvases) Assert.AreEqual(size.x / 1920f, canvas.scaleFactor, 0.001f, screen + " 배율: " + canvas.name);
                foreach (string problem in new Sheet(canvases, camera, size, expect ?? new Imp099Expect()).Check()) problems.Add(screen + " " + size.x + "×" + size.y + ": " + problem);
                if (!string.IsNullOrEmpty(Captures)) Capture(camera, target, screen, size);
                camera.targetTexture = null;
                target.Release();
                UnityEngine.Object.DestroyImmediate(target);
            }
            foreach (var canvas in canvases) canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            UnityEngine.Object.DestroyImmediate(camera.gameObject);
            Relayout(canvases);
            return problems;
        }

        static void Relayout(Canvas[] canvases)
        {
            // CanvasScaler는 Update에서만 배율을 고친다. 껐다 켜면 바로 다시 잰다.
            foreach (var scaler in canvases.Select(c => c.GetComponent<CanvasScaler>()).Where(s => s != null)) { scaler.enabled = false; scaler.enabled = true; }
            Canvas.ForceUpdateCanvases();
        }

        /// <summary>그려지는 물건 하나. <see cref="Sheet"/>에 그려지는 순서대로 놓인다.</summary>
        sealed class Layer
        {
            internal int At;
            internal Graphic Graphic;
            internal Color Color;
            internal Rect Full;
            /// <summary>화면과 마스크 안의 자리. 목록에서 넘기면 보이는 부분은 여기 든다.</summary>
            internal Rect Reach;
            /// <summary>지금 목록 창 안에 있는 자리.</summary>
            internal Rect Shown;
            /// <summary>마스크만으로 잰, 지금 보이는 창.</summary>
            internal Rect Window;
            internal bool Overlay;
            internal bool Painted => Color.a > 0.01f;
            internal bool Opaque => Graphic is Image && Color.a > 0.95f;
            internal string Name => Path(Graphic);
        }

        struct Glyph
        {
            internal char Letter;
            internal int At;
            internal float Size;
            internal Rect Rect;
            internal Color Color;
            /// <summary>목록을 넘겨서도 볼 수 없다: 마스크나 화면 밖.</summary>
            internal bool Lost;
            /// <summary>위에 놓인 불투명한 판. 없으면 null.</summary>
            internal Layer Cover;
            internal bool Now;
            internal bool Readable => !Lost && Cover == null;
        }

        sealed class Label
        {
            internal Layer Layer;
            internal TMP_Text Text;
            internal Glyph[] Glyphs;
            internal Rect Rect;
            internal string Name;
            /// <summary>눈에 보이는 글자. 띄어쓰기는 뺀다.</summary>
            internal string Readable;
        }

        sealed class Target
        {
            internal GameObject Object;
            internal Layer Layer;
            internal Button Button;
            internal Rect Rect;
            internal Rect Shown;
            internal bool Open => Button == null || Button.IsInteractable();
        }

        sealed class Sheet
        {
            readonly Camera _camera;
            readonly Vector2Int _size;
            readonly float _unit;
            readonly Rect _screen;
            readonly Imp099Expect _expect;
            readonly List<Layer> _layers = new List<Layer>();
            readonly List<Label> _labels = new List<Label>();
            readonly List<Target> _targets = new List<Target>();
            readonly List<string> _problems = new List<string>();
            int _from;

            internal Sheet(Canvas[] canvases, Camera camera, Vector2Int size, Imp099Expect expect)
            {
                _camera = camera;
                _size = size;
                _unit = size.x / 1920f;
                _screen = new Rect(0f, 0f, size.x, size.y);
                _expect = expect;
                var found = new List<(int order, int root, int at, Graphic graphic)>();
                for (int r = 0; r < canvases.Length; r++)
                {
                    var graphics = canvases[r].GetComponentsInChildren<Graphic>();
                    for (int i = 0; i < graphics.Length; i++)
                        if (graphics[i].isActiveAndEnabled && graphics[i].canvas != null && !(graphics[i] is TMP_SubMeshUI)) found.Add((Sorting(graphics[i].canvas).sortingOrder, r, i, graphics[i]));
                }
                foreach (var item in found.OrderBy(f => f.order).ThenBy(f => f.root).ThenBy(f => f.at)) _layers.Add(Place(item.graphic));
                // 뒤 화면을 덮는 창이 있으면 그 창부터 위만 읽고 누르는 대상이다.
                for (int i = 0; i < _layers.Count; i++)
                    if (_layers[i].Graphic is Image && _layers[i].Color.a >= 0.4f && Overlap(_layers[i].Shown, _screen) >= size.y - 2f && _layers[i].Shown.width >= size.x - 2f) _from = i;
            }

            /// <summary>그리는 순서를 정하는 Canvas.</summary>
            static Canvas Sorting(Canvas canvas)
            {
                while (!canvas.isRootCanvas && !canvas.overrideSorting) canvas = canvas.transform.parent.GetComponentInParent<Canvas>();
                return canvas;
            }

            Layer Place(Graphic graphic)
            {
                var color = graphic.color * graphic.canvasRenderer.GetColor();
                color.a *= graphic.canvasRenderer.GetInheritedAlpha();
                var layer = new Layer { At = _layers.Count, Graphic = graphic, Color = color, Full = Bounds(graphic.rectTransform), Reach = _screen };
                bool scrolled = false;
                var top = Sorting(graphic.canvas).transform;
                for (var at = graphic.transform; at != null; at = at.parent)
                {
                    if (_expect.Overlays.Contains(at.name)) layer.Overlay = true;
                    if (at != graphic.transform && Clips(at) && !scrolled) scrolled = Clip(layer, at);
                    if (at == top) break;
                }
                layer.Window = Window(layer);
                layer.Shown = Common(layer.Window, layer.Full);
                return layer;
            }

            /// <summary>마스크 하나로 닿을 수 있는 자리를 줄인다. 넘기는 목록이면 true.</summary>
            bool Clip(Layer layer, Transform at)
            {
                var graphic = layer.Graphic;
                var window = Common(Bounds((RectTransform)at), _screen);
                var scroll = at.GetComponentsInParent<ScrollRect>().FirstOrDefault(s => s.isActiveAndEnabled && (s.transform == at || s.viewport == at));
                if (scroll == null || scroll.content == null || !graphic.transform.IsChildOf(scroll.content))
                {
                    layer.Reach = Common(layer.Reach, window);
                    return false;
                }
                // 넘기는 방향으로는 내용 칸 안이면 볼 수 있다. 넘기지 않는 방향은 창에 그대로 잘린다.
                var content = Bounds(scroll.content);
                if (scroll.vertical) { window.yMin = Mathf.Min(window.yMin, content.yMin); window.yMax = Mathf.Max(window.yMax, content.yMax); }
                if (scroll.horizontal) { window.xMin = Mathf.Min(window.xMin, content.xMin); window.xMax = Mathf.Max(window.xMax, content.xMax); }
                layer.Reach = layer.Reach == _screen ? window : Common(layer.Reach, window);
                return true;
            }

            static bool Clips(Transform at)
            {
                var rect = at.GetComponent<RectMask2D>();
                var mask = at.GetComponent<Mask>();
                return rect != null && rect.isActiveAndEnabled || mask != null && mask.isActiveAndEnabled;
            }

            internal List<string> Check()
            {
                if (!_layers.Any(l => l.Painted)) _problems.Add("보이는 것이 없음");
                foreach (var layer in _layers.Skip(_from)) if (layer.Graphic is TMP_Text && layer.Painted && !string.IsNullOrWhiteSpace(((TMP_Text)layer.Graphic).text)) _labels.Add(Read(layer));
                foreach (var label in _labels) CheckLabel(label);
                CheckTextOverlap();
                FindTargets();
                CheckTargets();
                CheckExpected();
                CheckContracts();
                CheckRows();
                return _problems;
            }

            // ===== 글자 =====

            Label Read(Layer layer)
            {
                var text = (TMP_Text)layer.Graphic;
                text.ForceMeshUpdate();
                var label = new Label { Layer = layer, Text = text, Name = layer.Name + " \"" + text.text.Replace("\n", "/") + "\"" };
                var info = text.textInfo;
                var glyphs = new List<Glyph>();
                float tintAlpha = layer.Graphic.canvasRenderer.GetInheritedAlpha() * layer.Graphic.canvasRenderer.GetColor().a;
                for (int i = 0; i < info.characterCount; i++)
                {
                    var c = info.characterInfo[i];
                    if (!c.isVisible) continue;
                    Vector2 a = Point(text.transform.TransformPoint(c.bottomLeft)), b = Point(text.transform.TransformPoint(c.topRight));
                    var glyph = new Glyph { Letter = c.character, At = i, Size = c.pointSize, Rect = Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y)), Color = c.color };
                    glyph.Color.a *= tintAlpha;
                    glyph.Lost = Share(glyph.Rect, layer.Reach) < 0.85f;
                    glyph.Now = Share(glyph.Rect, layer.Window) >= 0.85f;
                    glyphs.Add(glyph);
                }
                label.Glyphs = glyphs.ToArray();
                label.Rect = Union(label.Glyphs);
                var covers = _layers.Skip(layer.At + 1).Where(l => l.Opaque && Overlap(l.Shown, label.Rect) > 0f).ToArray();
                if (covers.Length > 0)
                    for (int i = 0; i < label.Glyphs.Length; i++)
                        label.Glyphs[i].Cover = label.Glyphs[i].Now ? covers.LastOrDefault(l => Share(label.Glyphs[i].Rect, l.Shown) > 0.15f) : null;
                label.Readable = new string(label.Glyphs.Where(g => g.Readable).Select(g => g.Letter).ToArray());
                return label;
            }

            Rect Window(Layer layer)
            {
                var window = _screen;
                var top = Sorting(layer.Graphic.canvas).transform;
                for (var at = layer.Graphic.transform.parent; at != null && at != top.parent; at = at.parent) if (Clips(at)) window = Common(window, Bounds((RectTransform)at));
                return window;
            }

            void CheckLabel(Label label)
            {
                var text = label.Text;
                if (text.text.Contains("[MISSING")) _problems.Add("문구 누락 " + label.Name);
                var room = Bounds(text.rectTransform);
                bool outside = label.Glyphs.Any(g => g.Rect.xMin < room.xMin - 4f * _unit || g.Rect.xMax > room.xMax + 4f * _unit || g.Rect.yMin < room.yMin - 4f * _unit || g.Rect.yMax > room.yMax + 4f * _unit);
                if (outside || text.isTextOverflowing && text.overflowMode != TextOverflowModes.Ellipsis) _problems.Add("글자 넘침 " + label.Name);
                if (label.Glyphs.Length > 0 && label.Glyphs.Min(g => g.Size) < 20.95f) _problems.Add("글자 크기 " + label.Glyphs.Min(g => g.Size) + " < 21 " + label.Name);
                CheckSource(label);
                CheckNumbers(label);
                if (label.Glyphs.Any(g => g.Lost)) _problems.Add("글자 잘림 [" + new string(label.Glyphs.Where(g => g.Lost).Select(g => g.Letter).ToArray()) + "] " + label.Name);
                foreach (var cover in label.Glyphs.Where(g => g.Cover != null && !g.Cover.Overlay).Select(g => g.Cover).Distinct())
                    _problems.Add("글자 가림 [" + new string(label.Glyphs.Where(g => g.Cover == cover).Select(g => g.Letter).ToArray()) + "] " + label.Name + " ← " + cover.Name);
                CheckContrast(label);
            }

            /// <summary>원래 글과 실제로 그려진 글자를 견준다. 말줄임은 능력치·비용을 잃지 않고 전체를 볼 곳이 있을 때만 허용한다 (§7.7).</summary>
            void CheckSource(Label label)
            {
                var text = label.Text;
                string source = text.textPreprocessor == null && text.richText ? Tags.Replace(text.text, "") : text.text;
                string all = Spaces.Replace(source, ""), drawn = new string(label.Glyphs.Select(g => g.Letter).ToArray());
                if (drawn == all) return;
                bool cut = drawn.EndsWith("…", StringComparison.Ordinal) && text.overflowMode == TextOverflowModes.Ellipsis;
                string kept = cut ? drawn.Substring(0, drawn.Length - 1) : drawn;
                if (!all.StartsWith(kept, StringComparison.Ordinal)) { _problems.Add("원문과 다른 글자 [" + drawn + "] " + label.Name); return; }
                if (!cut) { _problems.Add("그려지지 않은 글자 [" + all.Substring(kept.Length) + "] " + label.Name); return; }
                foreach (Match match in StatPair.Matches(source))
                    if (Spaces.Replace(source.Substring(0, match.Index + match.Length), "").Length > kept.Length) _problems.Add("말줄임으로 잃은 수치 [" + match.Value + "] " + label.Name);
                if (!text.GetComponentsInParent<IPointerEnterHandler>().Any(h => !(h is Selectable))) _problems.Add("말줄임한 글의 전체를 볼 곳이 없음 " + label.Name);
            }

            /// <summary>그려진 글자에서 핵심 수치를 찾아 글자마다의 크기와 줄 갈라짐을 본다.</summary>
            void CheckNumbers(Label label)
            {
                var info = label.Text.textInfo;
                string drawn = new string(info.characterInfo.Take(info.characterCount).Select(c => c.character).ToArray());
                foreach (Match match in KeyNumber.Matches(drawn))
                {
                    var number = match.Groups["n"];
                    float smallest = info.characterInfo.Skip(number.Index).Take(number.Length).Where(c => char.IsDigit(c.character)).Min(c => c.pointSize);
                    if (smallest < UiKeyNumbers.MinimumSize - 0.05f) _problems.Add("핵심 수치 크기 " + smallest.ToString("0.#") + " < 28 [" + match.Value + "] " + label.Name);
                    // 의도한 오버레이도 칸 안에 붙는 표시라면 같은 칸의 수치를 가리지 못한다.
                    foreach (var glyph in label.Glyphs.Where(g => g.At >= match.Index && g.At < match.Index + match.Length && g.Cover != null && g.Cover.Graphic.name == "ReasonStrip").Take(1))
                        _problems.Add("핵심 수치 가림 [" + match.Value + "] " + label.Name + " ← " + glyph.Cover.Name);
                }
                // 능력치 값만 본다. 긴 설명 문장 속의 "ATK +1" 같은 증감은 본문이라 낱말 사이에서 줄이 바뀔 수 있다.
                foreach (Match match in StatPair.Matches(drawn).Cast<Match>().Where(m => m.Value.IndexOfAny(Signs) < 0))
                    if (info.characterInfo[match.Index].lineNumber != info.characterInfo[match.Index + match.Length - 1].lineNumber) _problems.Add("능력치 줄 갈라짐 [" + match.Value + "] " + label.Name);
            }

            /// <summary>글자마다 아홉 점에서 실제 바탕과 견준다. 위를 덮는 반투명한 판도 글자와 바탕에 함께 섞는다.</summary>
            void CheckContrast(Label label)
            {
                if (label.Glyphs.Length == 0) return;
                var near = _layers.Where(l => l.Graphic is Image && l.Painted && Overlap(l.Shown, label.Rect) > 0f).ToArray();
                float worst = float.MaxValue;
                var bad = new List<char>();
                foreach (var glyph in label.Glyphs)
                {
                    if (!glyph.Readable || !glyph.Now) continue;
                    float least = float.MaxValue;
                    for (int x = 0; x < 3; x++)
                        for (int y = 0; y < 3; y++)
                        {
                            var at = new Vector2(Mathf.Lerp(glyph.Rect.xMin, glyph.Rect.xMax, 0.2f + 0.3f * x), Mathf.Lerp(glyph.Rect.yMin, glyph.Rect.yMax, 0.2f + 0.3f * y));
                            Color back = Color.black, ink = default;
                            bool drawn = false;
                            // 의도한 오버레이가 덮은 점은 그 글자의 바탕이 아니다.
                            if (near.Any(l => l.Overlay && l.Opaque && l.At > label.Layer.At && l.Shown.Contains(at))) continue;
                            foreach (var layer in near)
                            {
                                if (!drawn && layer.At > label.Layer.At) { ink = Color.Lerp(back, glyph.Color, glyph.Color.a); drawn = true; }
                                if (!layer.Shown.Contains(at)) continue;
                                back = Color.Lerp(back, layer.Color, layer.Color.a);
                                if (drawn) ink = Color.Lerp(ink, layer.Color, layer.Color.a);
                            }
                            if (!drawn) ink = Color.Lerp(back, glyph.Color, glyph.Color.a);
                            least = Mathf.Min(least, Ratio(ink, back));
                        }
                    if (least >= (glyph.Size >= 27.95f ? 3f : 4.5f)) continue;
                    worst = Mathf.Min(worst, least);
                    bad.Add(glyph.Letter);
                }
                if (bad.Count > 0) _problems.Add("대비 " + worst.ToString("0.0") + " [" + new string(bad.ToArray()) + "] " + label.Name);
            }

            void CheckTextOverlap()
            {
                for (int a = 0; a < _labels.Count; a++)
                    for (int b = a + 1; b < _labels.Count; b++)
                    {
                        if (Overlap(_labels[a].Rect, _labels[b].Rect) <= 2f * _unit) continue;
                        if (_labels[a].Glyphs.Any(x => x.Readable && x.Now && _labels[b].Glyphs.Any(y => y.Readable && y.Now && Overlap(x.Rect, y.Rect) > 2f * _unit)))
                            _problems.Add("글자 겹침 " + _labels[a].Name + " / " + _labels[b].Name);
                    }
                // 어둡게만 덮은 뒤 화면의 글자는 여전히 비친다. 그 위에 판 없이 글자를 놓으면 두 글이 겹쳐 보인다.
                foreach (var layer in _layers.Take(_from).Where(l => l.Graphic is TMP_Text && l.Painted && !string.IsNullOrWhiteSpace(((TMP_Text)l.Graphic).text)))
                {
                    var behind = Read(layer);
                    foreach (var label in _labels.Where(l => Overlap(l.Rect, behind.Rect) > 2f * _unit))
                        if (behind.Glyphs.Any(x => x.Readable && x.Now && label.Glyphs.Any(y => y.Readable && y.Now && Overlap(x.Rect, y.Rect) > 2f * _unit)))
                            _problems.Add("뒤 글자와 겹침 " + label.Name + " / " + behind.Name);
                }
            }

            // ===== 누르는 자리 =====

            void FindTargets()
            {
                var seen = new HashSet<GameObject>();
                foreach (var layer in _layers)
                {
                    var handler = ExecuteEvents.GetEventHandler<IPointerClickHandler>(layer.Graphic.gameObject);
                    if (handler == null || !seen.Add(handler)) continue;
                    // 화면 전체를 받는 바탕은 버튼이 아니라 빈 곳이다.
                    var own = _layers.FirstOrDefault(l => l.Graphic.gameObject == handler) ?? layer;
                    var rect = Bounds((RectTransform)handler.transform);
                    if (rect.width >= _size.x - 2f && rect.height >= _size.y - 2f) continue;
                    _targets.Add(new Target { Object = handler, Layer = own, Button = handler.GetComponent<Button>(), Rect = rect, Shown = Common(rect, own.Window) });
                }
            }

            void CheckTargets()
            {
                foreach (var target in _targets)
                {
                    string name = Path(target.Object.transform);
                    bool behind = target.Layer.At < _from;
                    if (behind)
                    {
                        if (target.Open && target.Shown.width > 0f && target.Shown.height > 0f && Hit(target.Shown.center) is Layer leak && Handler(leak) == target.Object) _problems.Add("창 뒤 버튼이 눌림 " + name);
                        continue;
                    }
                    if (target.Rect.width < 48f * _unit - 0.5f || target.Rect.height < 48f * _unit - 0.5f) _problems.Add("누르는 크기 " + target.Rect.width / _unit + "×" + target.Rect.height / _unit + " " + name);
                    if (Share(target.Rect, Common(target.Rect, target.Layer.Reach)) < 0.99f) { _problems.Add("버튼 잘림 " + name); continue; }
                    if (target.Shown.width < 2f || target.Shown.height < 2f || !target.Open) continue;
                    CheckPress(target, name);
                }
                for (int a = 0; a < _targets.Count; a++)
                    for (int b = a + 1; b < _targets.Count; b++)
                    {
                        var low = _targets[a].Layer.At < _targets[b].Layer.At ? _targets[a] : _targets[b];
                        var high = low == _targets[a] ? _targets[b] : _targets[a];
                        if (low.Layer.At < _from || high.Layer.Overlay || Overlap(low.Shown, high.Shown) <= 1f) continue;
                        if (low.Object.transform.IsChildOf(high.Object.transform) || high.Object.transform.IsChildOf(low.Object.transform)) continue;
                        _problems.Add("버튼 겹침 " + Path(low.Object.transform) + " / " + Path(high.Object.transform));
                    }
            }

            /// <summary>보이는 자리 아홉 곳을 눌러 본다. 켜져 있는 버튼은 어디를 눌러도 그 버튼이 받아야 한다.</summary>
            bool CheckPress(Target target, string name)
            {
                for (int x = 0; x < 3; x++)
                    for (int y = 0; y < 3; y++)
                    {
                        var hit = Hit(new Vector2(Mathf.Lerp(target.Shown.xMin, target.Shown.xMax, 0.1f + 0.4f * x), Mathf.Lerp(target.Shown.yMin, target.Shown.yMax, 0.1f + 0.4f * y)));
                        if (hit != null && (Handler(hit) == target.Object || hit.Overlay)) continue;
                        _problems.Add("켜져 있지만 눌리지 않음 " + name + (hit == null ? "" : " ← " + hit.Name));
                        return false;
                    }
                return true;
            }

            static GameObject Handler(Layer layer) => ExecuteEvents.GetEventHandler<IPointerClickHandler>(layer.Graphic.gameObject);

            /// <summary>그 점에서 실제로 클릭을 받는 맨 위 물건. CanvasGroup과 마스크는 uGUI의 판정을 그대로 쓴다.</summary>
            Layer Hit(Vector2 at)
            {
                for (int i = _layers.Count - 1; i >= 0; i--)
                {
                    // 카메라 판의 RectangleContainsScreenPoint는 사각형의 대각선 위 점을 놓친다. 제품은 Overlay라 그 계산을 쓰지 않으므로 자리를 직접 잰다.
                    var graphic = _layers[i].Graphic;
                    var pad = graphic.raycastPadding * _unit;
                    var full = _layers[i].Full;
                    if (graphic.raycastTarget && at.x >= full.xMin + pad.x && at.y >= full.yMin + pad.y && at.x <= full.xMax - pad.z && at.y <= full.yMax - pad.w && graphic.Raycast(at, _camera)) return _layers[i];
                }
                return null;
            }

            // ===== 필수 요소 =====

            void CheckExpected()
            {
                foreach (string name in _expect.Gone) if (_layers.Skip(_from).Any(l => Named(l.Graphic.transform, name))) _problems.Add("없어야 하는 요소 " + name);
                foreach (string name in _expect.Marked)
                    if (!_layers.Skip(_from).Any(l => l.Painted && l.Graphic.name == "Frame" && l.Graphic.transform.parent != null && Named(l.Graphic.transform.parent, name))) _problems.Add("고른 표시가 색뿐임 " + name);
                foreach (var item in _expect.Items)
                {
                    var under = _labels.Where(l => Under(l.Text.transform, item.Name)).ToArray();
                    if (item.Button)
                    {
                        var target = _targets.FirstOrDefault(t => t.Layer.At >= _from && Named(t.Object.transform, item.Name));
                        if (target == null) { _problems.Add("필수 버튼 없음 " + item.Name); continue; }
                        if (item.Open.HasValue && item.Open.Value != target.Open) _problems.Add("버튼 상태가 규칙과 다름 " + item.Name + (target.Open ? " 켜짐" : " 꺼짐"));
                        var receiver = target.Layer.Graphic.canvas.GetComponent<GraphicRaycaster>();
                        if (target.Open && (receiver == null || !receiver.isActiveAndEnabled)) _problems.Add("입력을 받지 않는 판 위의 버튼 " + item.Name);
                        if (!target.Layer.Painted && under.Length == 0) _problems.Add("보이지 않는 필수 버튼 " + item.Name);
                    }
                    else if (under.Length == 0) { _problems.Add("필수 글자 없음 " + item.Name); continue; }
                    string read = string.Concat(under.Select(l => l.Readable + "\n"));
                    foreach (string part in item.Parts)
                    {
                        string wanted = Spaces.Replace(part ?? "", "");
                        if (wanted == "") _problems.Add("기대값이 빈 요소 " + item.Name);
                        else if (!Contains(read, wanted)) _problems.Add("필수 표시 없음 " + item.Name + " [" + part.Replace("\n", "/") + "] 보이는 글 [" + read.Trim().Replace("\n", "/") + "]");
                    }
                    if (item.Size > 0f && under.Any(l => (l.Text.enableAutoSizing ? l.Text.fontSizeMax : l.Text.fontSize) < item.Size - 0.05f)) _problems.Add("본문 크기 < " + item.Size + " " + item.Name);
                }
            }

            Label[] Labels(string name) => _labels.Where(l => Under(l.Text.transform, name)).ToArray();
            static string Read(Label[] labels) => string.Concat(labels.Select(l => l.Readable + "\n"));

            void CheckContracts()
            {
                foreach (var (name, parts) in _expect.Banned)
                {
                    string read = Read(Labels(name));
                    foreach (string part in parts) if (Contains(read, Spaces.Replace(part, ""))) _problems.Add("없어야 하는 표시 " + name + " [" + part + "] 보이는 글 [" + read.Trim().Replace("\n", "/") + "]");
                }
                foreach (string name in _expect.Emphasised)
                    foreach (var label in Labels(name))
                        for (int i = 0; i < label.Glyphs.Length; i++)
                        {
                            if (label.Glyphs[i].Letter != '↑' && label.Glyphs[i].Letter != '↓') continue;
                            int digit = i - 1, letter = i - 1;
                            while (letter >= 0 && char.IsDigit(label.Glyphs[letter].Letter)) letter--;
                            if (letter < 0 || digit == letter || Same(label.Glyphs[letter].Color, label.Glyphs[i].Color) || Same(label.Glyphs[letter].Color, label.Glyphs[digit].Color)) _problems.Add("보정 강조 없음 " + label.Name);
                        }
                foreach (var (name, all, limit) in _expect.Counted)
                {
                    var labels = Labels(name);
                    string read = Read(labels);
                    var times = all.Select(part => Regex.Matches(read, Imp099Expect.Literal(part)).Count).ToArray();
                    int shown = times.Count(t => t > 0), more = Regex.Matches(read, @"\+(\d+)").Cast<Match>().Sum(m => int.Parse(m.Groups[1].Value));
                    if (times.Any(t => t > 1)) _problems.Add("겹쳐 보이는 상태 " + name + " [" + read.Trim().Replace("\n", "/") + "]");
                    if (shown != Mathf.Min(limit, all.Length)) _problems.Add("보이는 상태 " + shown + "/" + all.Length + " " + name + " [" + read.Trim().Replace("\n", "/") + "]");
                    if (more != all.Length - shown) _problems.Add("+N이 실제와 다름 " + name + " 나머지 " + (all.Length - shown) + " [" + read.Trim().Replace("\n", "/") + "]");
                    if (labels.Any(l => l.Readable.Contains('…'))) _problems.Add("상태 말줄임 " + name);
                }
                foreach (var (names, pattern, times) in _expect.Exact)
                {
                    string read = Read(names.SelectMany(Labels).Distinct().ToArray());
                    int seen = Regex.Matches(read, pattern).Count;
                    if (seen != times) _problems.Add("보이는 횟수 " + seen + "/" + times + " " + string.Join("+", names) + " [" + pattern + "] 보이는 글 [" + read.Trim().Replace("\n", "/") + "]");
                }
                CheckStatSums();
                CheckFrames("TrapTarget", _expect.Trapped, "함정 표시 없음 ", "발동하지 않는 함정의 표시");
                CheckFrames("LinkTarget", _expect.Linked, "대상 테두리 없음 ", "대상이 아닌 곳의 테두리");
                CheckLines();
            }

            static readonly Regex StatLine = new Regex(@"(ATK|DEF)(\d+)([↑↓]?)\(기본(\d+)((?:,[^()]*?[+−]\d+)+)\)");

            /// <summary>보정 내역이 보이는 모든 곳: 기본값과 보정의 합이 보이는 값이고, 화살표가 그 방향이다.</summary>
            void CheckStatSums()
            {
                foreach (var label in _labels)
                    foreach (Match m in StatLine.Matches(label.Readable))
                    {
                        int value = int.Parse(m.Groups[2].Value), from = int.Parse(m.Groups[4].Value);
                        int sum = from + Regex.Matches(m.Groups[5].Value, @"([+−])(\d+)(?=,|$)").Cast<Match>().Sum(p => (p.Groups[1].Value == "+" ? 1 : -1) * int.Parse(p.Groups[2].Value));
                        if (sum != value) _problems.Add("보정의 합이 값과 다름 " + label.Name + " [" + m.Value + "]");
                        if (m.Groups[3].Value != (value > from ? "↑" : value < from ? "↓" : "")) _problems.Add("보정 방향이 값과 다름 " + label.Name + " [" + m.Value + "]");
                    }
            }

            Layer Slot(string name) => _layers.FirstOrDefault(l => l.Graphic.name == name);

            void CheckFrames(string mark, string[] wanted, string missing, string extra)
            {
                if (wanted == null) return;
                var frames = _layers.Skip(_from).Where(l => l.Graphic.name == mark && _layers.Any(p => p.Painted && p.Graphic.transform.IsChildOf(l.Graphic.transform))).Select(l => l.Full.center).ToList();
                foreach (string name in wanted)
                {
                    var slot = Slot(name);
                    int at = slot == null ? -1 : frames.FindIndex(f => slot.Full.Contains(f));
                    if (at < 0) _problems.Add(missing + name); else frames.RemoveAt(at);
                }
                if (frames.Count > 0) _problems.Add(extra);
            }

            /// <summary>선은 테두리와 따로 센다. 한 끝은 예고한 칸에, 다른 끝은 대상 칸에 닿아야 한다.</summary>
            void CheckLines()
            {
                if (_expect.Linked == null) return;
                var lines = _layers.Skip(_from).Where(l => l.Graphic.name == "Link" && l.Painted).Select(l => Ends(l.Graphic.rectTransform)).ToList();
                var from = Slot(_expect.LinkedFrom);
                bool On(Layer slot, Vector2 end) => slot != null && end.x >= slot.Full.xMin - 4f && end.x <= slot.Full.xMax + 4f && end.y >= slot.Full.yMin - 4f && end.y <= slot.Full.yMax + 4f;
                foreach (string name in _expect.Linked)
                {
                    var slot = Slot(name);
                    int at = lines.FindIndex(l => On(from, l.a) && On(slot, l.b) || On(from, l.b) && On(slot, l.a));
                    if (at < 0) _problems.Add("연결선 없음 " + _expect.LinkedFrom + " → " + name); else lines.RemoveAt(at);
                }
                if (lines.Count > 0) _problems.Add("대상이 아닌 곳을 잇는 연결선");
            }

            (Vector2 a, Vector2 b) Ends(RectTransform line)
            {
                var c = new Vector3[4];
                line.GetWorldCorners(c);
                return (Point((c[0] + c[1]) / 2f), Point((c[2] + c[3]) / 2f));
            }

            static bool Same(Color a, Color b) => Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b) < 0.1f;

            /// <summary>칸이 적힌 순서대로 있고, 하나씩 휠로 넘겨 창 안에 다 들어오며, 그 자리에서 마우스가 그 칸에 닿는지 본다. 끝나면 제자리로 돌린다.</summary>
            void CheckRows()
            {
                foreach (var (name, chips) in _expect.Rows)
                {
                    var view = _layers.Skip(_from).Select(l => l.Graphic.transform).FirstOrDefault(t => Named(t, name)) as RectTransform;
                    if (view == null) { _problems.Add("줄 없음 " + name); continue; }
                    var scroll = view.GetComponent<ScrollRect>();
                    var found = (scroll == null || scroll.content == null ? view : scroll.content).Cast<Transform>().Where(t => t.gameObject.activeInHierarchy).OrderBy(t => Bounds((RectTransform)t).xMin).ToArray();
                    if (!found.Select(t => t.name).SequenceEqual(chips)) { _problems.Add("줄의 칸이나 순서가 다름 " + name + " [" + string.Join(",", found.Select(t => t.name)) + "]"); continue; }
                    foreach (var label in Labels(name)) if (label.Glyphs.Any(g => g.Letter == '…') || label.Text.isTextTruncated) _problems.Add("줄의 글 말줄임 " + label.Name);
                    var start = scroll == null || scroll.content == null ? Vector2.zero : scroll.content.anchoredPosition;
                    foreach (RectTransform chip in found)
                    {
                        bool Inside() { var c = Bounds(chip); var w = Bounds(view); return c.xMin >= w.xMin - 1f && c.xMax <= w.xMax + 1f; }
                        for (int turn = 0; turn < 80 && !Inside(); turn++)
                        {
                            var wheel = ExecuteEvents.GetEventHandler<IScrollHandler>(HitNow(Bounds(view).center));
                            if (scroll == null || wheel != scroll.gameObject) break;
                            scroll.OnScroll(new PointerEventData(EventSystem.current) { scrollDelta = new Vector2(0f, Bounds(chip).center.x > Bounds(view).center.x ? -1f : 1f) });
                            Canvas.ForceUpdateCanvases();
                        }
                        if (!Inside()) { _problems.Add("넘겨도 닿지 않는 칸 " + name + "/" + chip.name); continue; }
                        var over = HitNow(Bounds(chip).center);
                        if (over == null || !over.transform.IsChildOf(chip)) _problems.Add("마우스가 닿지 않는 칸 " + name + "/" + chip.name);
                    }
                    if (scroll != null && scroll.content != null) { scroll.content.anchoredPosition = start; Canvas.ForceUpdateCanvases(); }
                }
            }

            /// <summary>목록을 넘긴 뒤 지금 자리에서 맨 위에 있는, 포인터를 받는 물건.</summary>
            GameObject HitNow(Vector2 at)
            {
                for (int i = _layers.Count - 1; i >= 0; i--)
                    if (_layers[i].Graphic.raycastTarget && Bounds(_layers[i].Graphic.rectTransform).Contains(at) && _layers[i].Graphic.Raycast(at, _camera)) return _layers[i].Graphic.gameObject;
                return null;
            }

            /// <summary>숫자로 끝나는 기대값은 더 긴 수의 앞부분과 같다고 보지 않는다 (HP 8과 HP 80).</summary>
            static bool Contains(string read, string wanted)
            {
                for (int at = read.IndexOf(wanted, StringComparison.Ordinal); at >= 0; at = read.IndexOf(wanted, at + 1, StringComparison.Ordinal))
                {
                    int end = at + wanted.Length;
                    if (char.IsDigit(wanted[wanted.Length - 1]) && end < read.Length && char.IsDigit(read[end])) continue;
                    if (char.IsDigit(wanted[0]) && at > 0 && char.IsDigit(read[at - 1])) continue;
                    return true;
                }
                return false;
            }

            static bool Named(Transform at, string name)
            {
                int cut = name.IndexOf('/');
                if (cut < 0) return at.name == name;
                return at.name == name.Substring(cut + 1) && at.parent != null && at.parent.name == name.Substring(0, cut);
            }

            static bool Under(Transform at, string name)
            {
                for (; at != null; at = at.parent) if (Named(at, name)) return true;
                return false;
            }

            // ===== 자리 =====

            Vector2 Point(Vector3 world) => _camera.WorldToScreenPoint(world);

            Rect Bounds(RectTransform rect)
            {
                var corners = new Vector3[4];
                rect.GetWorldCorners(corners);
                Vector2 a = Point(corners[0]), b = Point(corners[2]);
                return Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
            }
        }

        static Rect Union(Glyph[] glyphs) => glyphs.Length == 0 ? new Rect(1f, 1f, 0f, 0f)
            : Rect.MinMaxRect(glyphs.Min(g => g.Rect.xMin), glyphs.Min(g => g.Rect.yMin), glyphs.Max(g => g.Rect.xMax), glyphs.Max(g => g.Rect.yMax));

        static Rect Common(Rect a, Rect b)
        {
            float x = Mathf.Max(a.xMin, b.xMin), y = Mathf.Max(a.yMin, b.yMin);
            return Rect.MinMaxRect(x, y, Mathf.Max(x, Mathf.Min(a.xMax, b.xMax)), Mathf.Max(y, Mathf.Min(a.yMax, b.yMax)));
        }

        /// <summary><paramref name="part"/>에서 <paramref name="window"/> 안에 든 넓이의 비율.</summary>
        static float Share(Rect part, Rect window)
        {
            var common = Common(part, window);
            return common.width * common.height / Mathf.Max(0.0001f, part.width * part.height);
        }

        static float Overlap(Rect a, Rect b) => Mathf.Min(Mathf.Min(a.xMax, b.xMax) - Mathf.Max(a.xMin, b.xMin), Mathf.Min(a.yMax, b.yMax) - Mathf.Max(a.yMin, b.yMin));

        static float Ratio(Color ink, Color back)
        {
            float a = Luminance(ink), b = Luminance(back);
            return (Mathf.Max(a, b) + 0.05f) / (Mathf.Min(a, b) + 0.05f);
        }

        static float Luminance(Color c)
        {
            float Linear(float v) => v <= 0.03928f ? v / 12.92f : Mathf.Pow((v + 0.055f) / 1.055f, 2.4f);
            return 0.2126f * Linear(c.r) + 0.7152f * Linear(c.g) + 0.0722f * Linear(c.b);
        }

        static string Path(Component c) => (c.transform.parent == null ? "" : c.transform.parent.name + "/") + c.name;

        static void Capture(Camera camera, RenderTexture target, string screen, Vector2Int size)
        {
            Directory.CreateDirectory(Captures);
            camera.Render();
            var before = RenderTexture.active;
            RenderTexture.active = target;
            var picture = new Texture2D(size.x, size.y, TextureFormat.RGB24, false);
            picture.ReadPixels(new Rect(0, 0, size.x, size.y), 0, 0);
            RenderTexture.active = before;
            File.WriteAllBytes(System.IO.Path.Combine(Captures, screen + "-" + size.y + ".png"), picture.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(picture);
        }
    }
}
