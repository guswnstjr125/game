using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DarkLegion.Tests.PlayMode
{
    /// <summary>
    /// 지금 보이는 화면을 정해진 해상도로 배치해 RD-20 §13·§7.7의 가독성 기준을 잰다 (RC-UI30·31).
    /// 제품 Canvas를 그 크기의 그림에 그리게 했다가 되돌린다. 실제 창 확인을 대신하지 않는다.
    /// </summary>
    static class Imp099ScreenAudit
    {
        internal static readonly Vector2Int[] Resolutions = { new Vector2Int(1280, 720), new Vector2Int(1920, 1080), new Vector2Int(3840, 2160) };

        /// <summary>
        /// 능력치와 비용을 보이는 줄의 숫자. 1080p에서 28 이상이어야 한다 (RD-20 §13).
        /// "HP 8 이상 필요"처럼 문장 속에 나오는 수는 본문이다.
        /// </summary>
        static readonly Regex KeyNumber = new Regex(
            @"HP (?<n>\d+/\d+)|HP (?<n>\d+)(?= +(ATK|·)|$)|ATK (?<n>\d+)(?= *(DEF|· *DEF|$))|(?<=^(\[\d\] *|(몬스터|스킬|액션)( · 함정)? · )?|\()비용 (?<n>\d+)", RegexOptions.Multiline);

        /// <summary>능력치 이름과 그 값. 다른 줄로 갈라지면 읽을 수 없다.</summary>
        static readonly Regex StatPair = new Regex(@"(HP|ATK|DEF|비용)\s+\d+");

        /// <summary>환경 변수로 폴더를 주면 그림도 남긴다. 눈으로 볼 때만 쓴다.</summary>
        static readonly string Captures = Environment.GetEnvironmentVariable("DARKLEGION_QA_CAPTURE");

        internal static List<string> Run(string screen)
        {
            var problems = new List<string>();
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
                foreach (string problem in Check(canvases, camera, size)) problems.Add(screen + " " + size.x + "×" + size.y + ": " + problem);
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

        static IEnumerable<string> Check(Canvas[] canvases, Camera camera, Vector2Int size)
        {
            // 뒤 화면을 어둡게 덮는 창이 있으면 그 창부터 위만 읽는 대상이다.
            int from = 0;
            for (int i = 0; i < canvases.Length; i++)
                if (Visible(canvases[i]).Any(g => g is Image && g.color.a >= 0.4f && Bounds(g.rectTransform, camera).width >= size.x - 2f && Bounds(g.rectTransform, camera).height >= size.y - 2f)) from = i;
            float unit = size.x / 1920f;
            var texts = new List<(TMP_Text label, Rect rect, Canvas canvas)>();
            for (int i = from; i < canvases.Length; i++)
            {
                foreach (var label in Visible(canvases[i]).OfType<TMP_Text>())
                {
                    if (string.IsNullOrWhiteSpace(label.text)) continue;
                    label.ForceMeshUpdate();
                    string name = Path(label) + " \"" + label.text.Replace("\n", "/") + "\"";
                    if (label.text.Contains("[MISSING")) yield return "문구 누락 " + name;
                    if (label.isTextOverflowing && label.overflowMode != TextOverflowModes.Ellipsis) yield return "글자 넘침 " + name;
                    if (label.fontSize < 20.95f) yield return "글자 크기 " + label.fontSize + " < 21 " + name;
                    foreach (string problem in KeyNumbers(label)) yield return problem + " " + name;
                    var rect = Glyphs(label, camera);
                    var mask = label.GetComponentInParent<RectMask2D>();
                    if (mask != null && Overlap(rect, Bounds(mask.rectTransform, camera)) <= 0f) continue;
                    if (mask == null && (rect.xMin < -0.5f || rect.yMin < -0.5f || rect.xMax > size.x + 0.5f || rect.yMax > size.y + 0.5f)) yield return "화면 밖 " + name + " " + rect;
                    float contrast = Contrast(label, canvases, i, camera, rect.center);
                    if (contrast < (label.fontSize >= 27.95f ? 3f : 4.5f)) yield return "대비 " + contrast.ToString("0.0") + " " + name;
                    texts.Add((label, rect, canvases[i]));
                }
                var buttons = Visible(canvases[i]).Select(g => g.GetComponent<Button>()).Where(b => b != null && Shown(b, camera)).Distinct().ToArray();
                foreach (var button in buttons)
                {
                    var rect = Bounds((RectTransform)button.transform, camera);
                    if (rect.width < 48f * unit - 0.5f || rect.height < 48f * unit - 0.5f) yield return "누르는 크기 " + rect.width / unit + "×" + rect.height / unit + " " + button.name;
                    foreach (var other in buttons)
                        if (string.CompareOrdinal(button.name, other.name) < 0 && Overlap(Pressable(button, camera), Pressable(other, camera)) > 1f)
                            yield return "버튼 겹침 " + button.name + " / " + other.name;
                }
            }
            foreach (string problem in HiddenNumbers(texts.Select(t => t.label), camera)) yield return problem;
            for (int a = 0; a < texts.Count; a++)
                for (int b = a + 1; b < texts.Count; b++)
                    if (texts[a].canvas == texts[b].canvas && Overlap(texts[a].rect, texts[b].rect) > 2f * unit && !Covered(texts[a].label, texts[b].label, camera))
                        yield return "글자 겹침 " + Path(texts[a].label) + " \"" + texts[a].label.text + "\" / " + Path(texts[b].label) + " \"" + texts[b].label.text + "\"";
        }

        /// <summary>고를 수 없는 까닭을 적은 띠가 같은 칸의 핵심 수치를 가리는지 본다 (RD-20 §13).</summary>
        static IEnumerable<string> HiddenNumbers(IEnumerable<TMP_Text> labels, Camera camera)
        {
            var strips = UnityEngine.Object.FindObjectsByType<Image>(FindObjectsSortMode.None).Where(i => i.name == "ReasonStrip").Select(i => Bounds(i.rectTransform, camera)).ToArray();
            foreach (var label in strips.Length == 0 ? Enumerable.Empty<TMP_Text>() : labels)
            {
                var info = label.textInfo;
                string drawn = new string(info.characterInfo.Take(info.characterCount).Select(c => c.character).ToArray());
                foreach (Match match in KeyNumber.Matches(drawn))
                {
                    var letters = info.characterInfo.Skip(match.Index).Take(match.Length).Where(c => c.isVisible).ToArray();
                    Vector2 low = camera.WorldToScreenPoint(label.transform.TransformPoint(new Vector3(letters.Min(c => c.bottomLeft.x), letters.Min(c => c.bottomLeft.y))));
                    Vector2 high = camera.WorldToScreenPoint(label.transform.TransformPoint(new Vector3(letters.Max(c => c.topRight.x), letters.Max(c => c.topRight.y))));
                    if (strips.Any(s => Overlap(s, Rect.MinMaxRect(low.x, low.y, high.x, high.y)) > 1f)) yield return "핵심 수치 가림 [" + match.Value + "] " + Path(label);
                }
            }
        }

        /// <summary>목록에서 넘겨야 보이는 버튼은 지금 화면의 대상이 아니다.</summary>
        static bool Shown(Button button, Camera camera)
        {
            var mask = button.GetComponentInParent<RectMask2D>();
            return mask == null || Overlap(Bounds((RectTransform)button.transform, camera), Bounds(mask.rectTransform, camera)) > 0f;
        }

        /// <summary>목록 창 밖으로 나간 부분은 보이지도 눌리지도 않는다.</summary>
        static Rect Pressable(Button button, Camera camera)
        {
            var rect = Bounds((RectTransform)button.transform, camera);
            var mask = button.GetComponentInParent<RectMask2D>();
            if (mask == null) return rect;
            var window = Bounds(mask.rectTransform, camera);
            return Rect.MinMaxRect(Mathf.Max(rect.xMin, window.xMin), Mathf.Max(rect.yMin, window.yMin), Mathf.Min(rect.xMax, window.xMax), Mathf.Min(rect.yMax, window.yMax));
        }

        /// <summary>그려진 글자에서 핵심 수치를 찾아 글자마다의 크기와 말줄임을 본다.</summary>
        static IEnumerable<string> KeyNumbers(TMP_Text label)
        {
            var info = label.textInfo;
            string drawn = new string(info.characterInfo.Take(info.characterCount).Select(c => c.character).ToArray());
            foreach (Match match in KeyNumber.Matches(drawn))
            {
                var number = match.Groups["n"];
                var letters = info.characterInfo.Skip(number.Index).Take(number.Length).ToArray();
                float smallest = letters.Min(c => c.pointSize);
                if (smallest < 27.95f) yield return "핵심 수치 크기 " + smallest.ToString("0.#") + " < 28 [" + match.Value + "]";
                if (letters.Any(c => !c.isVisible)) yield return "핵심 수치 잘림 [" + match.Value + "]";
            }
            foreach (Match match in StatPair.Matches(drawn))
                if (info.characterInfo[match.Index].lineNumber != info.characterInfo[match.Index + match.Length - 1].lineNumber)
                    yield return "능력치 줄 갈라짐 [" + match.Value + "]";
        }

        static IEnumerable<Graphic> Visible(Canvas canvas) => canvas.GetComponentsInChildren<Graphic>().Where(g => g.isActiveAndEnabled && g.canvasRenderer.GetAlpha() > 0f);

        /// <summary>겹친 두 글자 사이에 불투명한 판이 있으면 아래 글자는 보이지 않는다 (확대 카드·짧은 상세).</summary>
        static bool Covered(TMP_Text under, TMP_Text over, Camera camera)
        {
            var rect = Glyphs(under, camera);
            var order = under.canvas.rootCanvas.GetComponentsInChildren<Graphic>().ToList();
            for (int i = order.IndexOf(under) + 1; i < order.IndexOf(over); i++)
                if (order[i] is Image && order[i].color.a > 0.95f && Overlap(Bounds(order[i].rectTransform, camera), Glyphs(over, camera)) > 2f && Bounds(order[i].rectTransform, camera).width > 40f) return true;
            return false;
        }

        static float Contrast(TMP_Text label, Canvas[] canvases, int canvas, Camera camera, Vector2 at)
        {
            var back = Color.black;
            for (int i = 0; i <= canvas; i++)
                foreach (var graphic in Visible(canvases[i]))
                {
                    if (graphic == label) goto done;
                    if (!(graphic is Image) || !Bounds(graphic.rectTransform, camera).Contains(at)) continue;
                    var color = graphic.color * graphic.canvasRenderer.GetColor();
                    back = Color.Lerp(back, color, color.a);
                }
            done:
            float a = Luminance(label.color), b = Luminance(back);
            return (Mathf.Max(a, b) + 0.05f) / (Mathf.Min(a, b) + 0.05f);
        }

        static float Luminance(Color c)
        {
            float Linear(float v) => v <= 0.03928f ? v / 12.92f : Mathf.Pow((v + 0.055f) / 1.055f, 2.4f);
            return 0.2126f * Linear(c.r) + 0.7152f * Linear(c.g) + 0.0722f * Linear(c.b);
        }

        /// <summary>실제로 그려진 글자의 화면 자리. 글자 칸의 위아래 여백은 빼고 잰다.</summary>
        static Rect Glyphs(TMP_Text label, Camera camera)
        {
            float xMin = float.MaxValue, yMin = float.MaxValue, xMax = float.MinValue, yMax = float.MinValue;
            var info = label.textInfo;
            for (int i = 0; i < info.characterCount; i++)
            {
                var c = info.characterInfo[i];
                if (!c.isVisible) continue;
                foreach (var corner in new[] { c.bottomLeft, c.topRight })
                {
                    Vector2 at = camera.WorldToScreenPoint(label.transform.TransformPoint(corner));
                    xMin = Mathf.Min(xMin, at.x); xMax = Mathf.Max(xMax, at.x);
                    yMin = Mathf.Min(yMin, at.y); yMax = Mathf.Max(yMax, at.y);
                }
            }
            return xMin > xMax ? new Rect(1f, 1f, 0f, 0f) : Rect.MinMaxRect(xMin, yMin, xMax, yMax);
        }

        static Rect Bounds(RectTransform rect, Camera camera)
        {
            var corners = new Vector3[4];
            rect.GetWorldCorners(corners);
            Vector2 a = camera.WorldToScreenPoint(corners[0]), b = camera.WorldToScreenPoint(corners[2]);
            return Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
        }

        static float Overlap(Rect a, Rect b) => Mathf.Min(Mathf.Min(a.xMax, b.xMax) - Mathf.Max(a.xMin, b.xMin), Mathf.Min(a.yMax, b.yMax) - Mathf.Max(a.yMin, b.yMin));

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
