using System;
using System.Globalization;
using Codetective.Operations;
using UnityEngine;
using UnityEngine.UI;

namespace Codetective.Gameplay
{
    /// <summary>A tear-off date sheet on the paper facing the room. It never intercepts room clicks.</summary>
    internal sealed class WallCalendar
    {
        private static readonly Color Ink = new Color32(49, 44, 37, 255);
        private static readonly Color Red = new Color32(143, 48, 34, 255);
        private static readonly Color Paper = new Color32(232, 218, 184, 255);
        private readonly Text month, number, weekday;
        private int displayedDay;

        public WallCalendar(Renderer paper, Font font, Camera camera)
        {
            const float width = 360f, height = 510f;
            var sheet = (RectTransform)new GameObject("CalendarDay", typeof(RectTransform), typeof(Canvas)).transform;
            sheet.SetParent(paper.transform, false);
            sheet.sizeDelta = new Vector2(width, height);
            // The wall paper is a stack rotated upright. Its thin axis is world Z.
            Bounds bounds = paper.bounds;
            sheet.SetPositionAndRotation(new Vector3(bounds.center.x, bounds.center.y, bounds.min.z - .001f), Quaternion.identity);
            float units = Mathf.Min(bounds.size.x / width, bounds.size.y / height) * .95f;
            sheet.localScale = new Vector3(units / sheet.TransformVector(Vector3.right).magnitude,
                units / sheet.TransformVector(Vector3.up).magnitude, units);
            Canvas canvas = sheet.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = camera;

            Block("Paper", 0, 0, width, height, Paper);
            Block("Binding", 0, 0, width, 92, Red);
            Block("Rule", 24, 389, 312, 3, Ink);
            month = Line(0, 92, 46, Paper);
            number = Line(92, 296, 226, Ink);
            weekday = Line(392, 108, 49, Ink);

            void Block(string name, float x, float y, float w, float h, Color color)
            {
                var rect = OverlayWidgets.Rect(name, sheet, new Vector2(x, -y), new Vector2(w, h));
                Image image = rect.gameObject.AddComponent<Image>();
                image.raycastTarget = false;
                image.color = color;
            }

            Text Line(float top, float h, int size, Color color)
            {
                Text text = OverlayWidgets.Label(sheet, font, new Vector2(0, -top), new Vector2(width, h), "", size);
                text.alignment = TextAnchor.MiddleCenter;
                text.color = color;
                return text;
            }
        }

        public void Refresh(KernelRuntime runtime)
        {
            if (runtime.Day == displayedDay) return;
            DateTime date = runtime.DateAt(runtime.Day, 0).Value;
            month.text = date.ToString("yyyy. MM", CultureInfo.InvariantCulture);
            number.text = date.Day.ToString(CultureInfo.InvariantCulture);
            weekday.text = date.ToString("dddd", CultureInfo.GetCultureInfo("ko-KR"));
            number.color = weekday.color = date.DayOfWeek == DayOfWeek.Sunday ? Red :
                date.DayOfWeek == DayOfWeek.Saturday ? new Color32(42, 71, 94, 255) : Ink;
            displayedDay = runtime.Day;
        }
    }
}
