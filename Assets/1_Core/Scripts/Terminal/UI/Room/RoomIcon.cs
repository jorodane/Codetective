using UnityEngine;
using UnityEngine.UI;

namespace Codetective.Room
{
    public enum RoomSymbol { Watch, Eye, Quote, Inspect, Grab, Place, Give, Invalid, Save, Drawer, Record }

    // 24-unit line art. One untextured mesh per symbol, sharing the canvas material.
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class RoomIcon : MaskableGraphic
    {
        private RoomSymbol symbol;
        private int minute;
        public RoomSymbol Symbol
        {
            get => symbol;
            set { if (symbol != value) { symbol = value; SetVerticesDirty(); } }
        }
        public int Minute
        {
            get => minute;
            set { if (minute != value) { minute = value; SetVerticesDirty(); } }
        }
        public static RoomIcon Add(Transform parent, RoomSymbol symbol, Vector2 position, float size, Color tint)
        {
            var icon = new GameObject(symbol.ToString(), typeof(RectTransform), typeof(RoomIcon)).GetComponent<RoomIcon>();
            icon.gameObject.layer = parent.gameObject.layer;
            RectTransform rect = icon.rectTransform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.up;
            rect.anchoredPosition = position; rect.sizeDelta = Vector2.one * size;
            icon.Symbol = symbol; icon.raycastTarget = false; icon.color = tint;
            return icon;
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            Rect rect = rectTransform.rect;
            float scale = Mathf.Min(rect.width, rect.height) / 24;
            if (scale <= 0) return;
            Vector2 P(float x, float y) => rect.center + new Vector2(x - 12, 12 - y) * scale;
            void Line(float x, float y, float u, float v, float weight = 1.65f)
            {
                Vector2 a = P(x, y), b = P(u, v);
                Vector2 n = Vector2.Perpendicular(b - a).normalized * (scale * weight * 0.5f);
                RoomSurface.Quad(mesh, a - n, a + n, b + n, b - n, color);
            }
            void Ring(float x, float y, float radius, float weight = 1.6f)
            {
                float u = radius, v = 0;
                for (int i = 1; i <= 32; i++)
                {
                    float angle = 2 * Mathf.PI * i / 32;
                    float a = radius * Mathf.Cos(angle), b = radius * Mathf.Sin(angle);
                    Line(x + u, y + v, x + a, y + b, weight);
                    u = a; v = b;
                }
            }
            void Hand(float turn, float length, float weight) =>
                Line(12,12,12 + Mathf.Sin(turn)*length,12 - Mathf.Cos(turn)*length,weight);
            switch (symbol)
            {
                case RoomSymbol.Watch:
                    Ring(12,12,10.3f); Ring(12,12,0.8f,1.4f);
                    for (int i = 0; i < 12; i++)
                    {
                        float angle = i * Mathf.PI / 6, x = Mathf.Cos(angle), y = Mathf.Sin(angle);
                        float start = i % 3 == 0 ? 7.2f : 8.3f;
                        Line(12 + start*x,12 + start*y,12 + 9.2f*x,12 + 9.2f*y,1.1f);
                    }
                    Hand(minute * Mathf.PI / 360, 5.3f, 2.1f);
                    Hand(minute * Mathf.PI / 30, 7.6f, 1.3f);
                    break;
                case RoomSymbol.Eye:
                    for (int i = 0; i < 12; i++)
                    {
                        float x = i * 1.75f + 1.5f;
                        float a = 6 * Mathf.Sin(i * Mathf.PI / 12), b = 6 * Mathf.Sin((i+1) * Mathf.PI / 12);
                        Line(x,12-a,x+1.75f,12-b); Line(x,12+a,x+1.75f,12+b);
                    }
                    Ring(12,12,3.3f,2); break;
                case RoomSymbol.Quote:
                    for (int i = 0; i <= 10; i += 10)
                    {
                        Line(3+i,15,10+i,15,6); Line(4+i,13,6+i,8,2.2f); Line(5+i,9,10+i,5,2);
                    }
                    break;
                case RoomSymbol.Inspect:
                    Ring(10,10,7.2f,2); Line(15,15,22,22,3); break;
                case RoomSymbol.Grab:
                    Line(8,21,4,14); Line(4,14,5,8); Line(5,8,8,12); Line(8,13,8,4);
                    Line(8,4,11,4); Line(11,3,11,12); Line(11,3,14,3); Line(14,3,14,12);
                    Line(14,5,17,5); Line(17,5,17,13); Line(17,8,20,8); Line(20,8,20,15);
                    Line(20,15,17,21); Line(7.5f,21,17.5f,21); break;
                case RoomSymbol.Place:
                    Line(12,2,12,16); Line(5,10,12,17); Line(19,10,12,17);
                    Line(3,16,3,21); Line(2,21,22,21); Line(21,21,21,16); break;
                case RoomSymbol.Give:
                    Line(3,14,8,12); Line(8,12,15,14); Line(15,14,15,16); Line(15,16,9,16);
                    Line(15,16,22,12); Line(22,12,22,15); Line(22,15,14,21);
                    Line(14,21,3,18); Line(2,13,2,19,2);
                    Line(6,6,18,6); Line(14,2,18,6); Line(14,10,18,6); break;
                case RoomSymbol.Invalid:
                    Ring(12,12,10); Line(5,5,19,19,2); break;
                case RoomSymbol.Save:
                    Line(3,3,17,3); Line(17,3,21,7); Line(21,7,21,21); Line(22,21,2,21); Line(3,21,3,3);
                    Line(7,3,7,9); Line(7,9,16,9); Line(16,9,16,3);
                    Line(7,21,7,14); Line(7,14,17,14); Line(17,14,17,21); break;
                case RoomSymbol.Drawer:
                    Line(2,9,22,9); Line(3,9,3,20); Line(2,20,22,20); Line(21,20,21,9);
                    Line(3,9,6,4); Line(6,4,18,4); Line(18,4,21,9); Line(9,14,15,14,2);
                    break;
                case RoomSymbol.Record:
                    Line(4,4,13,4); Line(4,3,4,21); Line(3,21,20,21); Line(19,21,19,12);
                    Line(8,15,17,6,3); Line(18,5,21,2,3); Line(7,17,9,15); break;
            }
        }
    }
}
