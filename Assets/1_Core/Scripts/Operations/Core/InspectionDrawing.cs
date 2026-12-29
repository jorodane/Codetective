using System;
using System.Collections.Generic;

namespace Codetective.Operations
{
    // Orthographic line art. The same primitives are drawn by the editor and the CRT.
    public static class InspectionDrawing
    {
        public const int Width = 720, Height = 450;
        public static bool Inside(double x, double y) => x >= 0 && x <= Width && y >= 0 && y <= Height;
        public static EvidenceShape Shape(EvidenceLayout layout, bool paper) =>
            layout.shape != EvidenceShape.Auto ? layout.shape : paper ? EvidenceShape.Sheet : EvidenceShape.Box;

        public static IReadOnlyList<FrameMark> Create(EvidenceLayout layout, bool paper, EvidenceSide side, string title,
            Func<string, string, string> translate, InspectionFace face = null)
        {
            var drawing = new Blueprint();
            face ??= layout.Face(side);
            if (face?.blank != true) drawing.Draw(Shape(layout, paper), side, title);
            foreach (var m in face?.marks ?? Array.Empty<FrameMark>())
            {
                if (m == null) continue;
                var mark = m.Copy();
                if (mark.kind == FrameStroke.Text) mark.text = translate(mark.textKey, mark.text);
                drawing.marks.Add(mark);
            }
            return drawing.marks;
        }

        public static void Trace(FrameMark mark, Action<float, float, float, float> line)
        {
            float x = mark.x, y = mark.y, w = mark.w, h = mark.h;
            switch (mark.kind)
            {
                case FrameStroke.Line: line(x, y, x + w, y + h); break;
                case FrameStroke.Box:
                    line(x, y, x + w, y); line(x + w, y, x + w, y + h);
                    line(x + w, y + h, x, y + h); line(x, y + h, x, y);
                    break;
                case FrameStroke.Oval:
                    int count = Math.Max(12, Math.Min(64, (int)Math.Max(w, h)));
                    float px = x + w, py = y + h / 2;
                    for (int i = 1; i <= count; i++)
                    {
                        double a = 2 * Math.PI * i / count;
                        float nx = x + w * (1 + (float)Math.Cos(a)) / 2, ny = y + h * (1 + (float)Math.Sin(a)) / 2;
                        line(px, py, nx, ny);
                        px = nx; py = ny;
                    }
                    break;
            }
        }

        private sealed class Blueprint
        {
            internal readonly List<FrameMark> marks = new List<FrameMark>();
            private void Mark(FrameStroke kind, int x, int y, int w, int h, bool dim, string text = "") =>
                marks.Add(new FrameMark { kind = kind, x = x, y = y, w = w, h = h, faint = dim, text = text });
            private void Line(int x, int y, int x2, int y2, bool dim = false) => Mark(FrameStroke.Line, x, y, x2 - x, y2 - y, dim);
            private void Box(int x, int y, int w, int h, bool dim = false) => Mark(FrameStroke.Box, x, y, w, h, dim);
            private void Oval(int x, int y, int rx, int ry, bool dim = false) => Mark(FrameStroke.Oval, x - rx, y - ry, rx * 2, ry * 2, dim);
            private void Caption(int x, int y, int w, string title) => Mark(FrameStroke.Text, x, y, w, 30, false, title);

            internal void Draw(EvidenceShape shape, EvidenceSide side, string title)
            {
                bool front = side == EvidenceSide.Front, back = side == EvidenceSide.Back;
                bool end = side == EvidenceSide.Top || side == EvidenceSide.Bottom;
                bool edge = side == EvidenceSide.Left || side == EvidenceSide.Right;
                switch (shape)
                {
                    case EvidenceShape.Sheet:
                        int PaperX(int x) => back ? Width - x : x;
                        Line(PaperX(218), 26, PaperX(472), 26); Line(PaperX(472), 26, PaperX(502), 56);
                        Line(PaperX(502), 56, PaperX(502), 424); Line(502, 424, 218, 424);
                        Line(PaperX(218), 424, PaperX(218), 26);
                        if (front) { Line(472, 26, 472, 56); Line(472, 56, 502, 56); }
                        if (!front) { Line(219, 227, 500, 227, true); return; }
                        Caption(236, 62, 248, title);
                        Line(236, 102, 484, 102); Line(236, 107, 484, 107, true);
                        for (int i = 0; i < 12; i++)
                            if (i != 5) Line(244, 136 + i * 18, 476 - (i * 37 % 78), 136 + i * 18, true);
                        Line(354, 382, 477, 382);
                        break;
                    case EvidenceShape.Ledger:
                        Box(124, 50, 472, 350); Box(130, 56, 460, 338, true);
                        int spine = back ? 568 : 152;
                        Line(spine, 50, spine, 400);
                        for (int i = 0; i < 5; i++) Oval(back ? 580 : 140, 85 + i * 70, 4, 4);
                        if (!front) break;
                        Caption(178, 75, 386, title);
                        Box(176, 124, 394, 240);
                        for (int y = 164; y < 364; y += 40) Line(176, y, 570, y, true);
                        Line(256, 124, 256, 364, true); Line(460, 124, 460, 364, true);
                        break;
                    case EvidenceShape.Envelope:
                        Box(110, 84, 500, 282);
                        if (front)
                        {
                            Caption(180, 178, 360, title);
                            Line(188, 221, 532, 221); Line(188, 249, 416, 249, true);
                            Box(528, 106, 56, 48); Box(533, 111, 46, 38, true);
                        }
                        else
                        {
                            Line(110, 84, 360, 246); Line(360, 246, 610, 84);
                            Line(110, 366, 315, 217, true); Line(610, 366, 405, 217, true);
                        }
                        break;
                    case EvidenceShape.Slip:
                        Box(214, 35, 292, 380);
                        for (int y = 50; y < 415; y += 25)
                        {
                            Oval(228, y, 4, 4, true); Oval(492, y, 4, 4, true);
                        }
                        Line(240, 35, 240, 415, true); Line(480, 35, 480, 415, true);
                        for (int x = 244; x < 478; x += 10) Line(x, 329, x + 5, 329, true);
                        if (front) { Caption(246, 59, 228, title); Line(250, 103, 470, 103); }
                        break;
                    case EvidenceShape.Key:
                        if (edge)
                        {
                            Box(344, 145, 32, 160); Box(350, 205, 20, 40);
                            Line(350, 217, 360, 217); Line(360, 217, 360, 232); Line(360, 232, 370, 232);
                        }
                        else if (end)
                        {
                            Box(100, 211, 180, 28); Box(280, 217, 340, 16); Line(290, 225, 607, 225, true);
                        }
                        else
                        {
                            int X(int x) => back ? Width - x : x;
                            Oval(X(190), 225, 90, 80); Oval(X(190), 225, 82, 72, true); Oval(X(144), 225, 18, 18);
                            int[] xy = { 275,199, 306,199, 306,190, 328,190, 328,199, 596,199, 620,222,
                                591,251, 553,251, 530,228, 513,246, 477,246, 466,235, 451,251, 409,251,
                                390,232, 373,250, 328,250, 328,260, 306,260, 306,251, 275,251 };
                            for (int i = 2; i < xy.Length; i += 2) Line(X(xy[i-2]), xy[i-1], X(xy[i]), xy[i+1]);
                            Line(X(335), 211, X(591), 211, true); Line(X(335), 216, X(596), 216, true);
                        }
                        break;
                    case EvidenceShape.Grip:
                    case EvidenceShape.FlatBit:
                    case EvidenceShape.CrossBit:
                    case EvidenceShape.FlatDriver:
                    case EvidenceShape.CrossDriver:
                        Driver(shape, side, edge, end);
                        break;
                    case EvidenceShape.Door:
                        if (end) { Box(244, 207, 232, 36); Box(417, 192, 25, 15); break; }
                        if (edge) { Box(342, 30, 36, 390); Box(327, 221, 66, 24); break; }
                        Box(244, 30, 232, 390); Box(254, 40, 212, 370, true);
                        int handle = back ? 281 : 439;
                        Box(handle - 14, 207, 28, 73); Oval(handle, 231, 19, 19); Oval(handle, 263, 5, 7);
                        if (front) Box(292, 100, 136, 64);
                        break;
                    case EvidenceShape.Recorder:
                        if (end)
                        {
                            Box(182, 132, 356, 186);
                            if (side == EvidenceSide.Top) Box(216, 181, 288, 22);
                            else for (int i = 0; i < 4; i++) Oval(207 + (i % 2) * 306, 157 + i / 2 * 136, 12, 12);
                            break;
                        }
                        if (edge) { Box(267, 50, 186, 350); Box(284, 70, 152, 310, true); break; }
                        Box(182, 50, 356, 350); Box(195, 64, 330, 322, true);
                        if (front)
                        {
                            Box(216, 99, 288, 36); Box(230, 110, 260, 14, true);
                            Box(209, 167, 302, 172); Oval(470, 204, 17, 17);
                            Line(456, 204, 484, 204); Line(456, 207, 484, 207);
                            for (int i = 0; i < 5; i++) Line(240, 259 + i * 12, 345, 259 + i * 12, true);
                        }
                        else for (int i = 0; i < 4; i++) Oval(220 + (i % 2) * 280, 92 + i / 2 * 260, 7, 7);
                        break;
                    case EvidenceShape.Box:
                        int w = edge ? 172 : 360, h = end ? 172 : 270;
                        Box(360 - w/2, 225 - h/2, w, h); Box(370 - w/2, 235 - h/2, w - 20, h - 20, true);
                        if (front) Caption(202, 210, 316, title);
                        break;
                }
            }

            private void Driver(EvidenceShape shape, EvidenceSide side, bool edge, bool end)
            {
                bool bit = shape == EvidenceShape.FlatBit || shape == EvidenceShape.CrossBit;
                bool grip = shape == EvidenceShape.Grip;
                bool cross = shape == EvidenceShape.CrossDriver || shape == EvidenceShape.CrossBit;
                if (end)
                {
                    if (!bit) { Oval(360, 225, 135, 135); Oval(360, 225, 121, 121, true); }
                    if (side == EvidenceSide.Top && !bit) { Oval(360, 225, 93, 93); return; }
                    int r = bit ? 116 : 75;
                    Oval(360, 225, r, r); Oval(360, 225, r - 9, r - 9, true);
                    if (grip || side == EvidenceSide.Top) { Box(318, 183, 84, 84); return; }
                    int a = r - 20;
                    if (!cross) { Box(360 - a, 214, a * 2, 22); return; }
                    foreach (int k in new[] { -1, 1 })
                    {
                        int x = 360 + k * 11, y = 225 + k * 11;
                        Line(x, 225 - a, x, 214); Line(x, 236, x, 225 + a);
                        Line(360 - a, y, 349, y); Line(371, y, 360 + a, y);
                        Line(349, 225 + k * a, 371, 225 + k * a);
                        Line(360 + k * a, 214, 360 + k * a, 236);
                    }
                    return;
                }
                int top = grip ? 101 : 32, socket = top + 202;
                if (!bit)
                {
                    Box(302, top, 116, 24); Box(298, top + 24, 124, 118);
                    Box(310, top + 142, 100, 26); Box(319, top + 168, 82, 34);
                    for (int i = 0; i < 4; i++) Box(309 + i * 28, top + 37, 17, 90, true);
                    Line(320, socket - 9, 400, socket - 9, true);
                    if (side == EvidenceSide.Back)
                    {
                        Oval(360, socket - 21, 10, 10);
                        Oval(360, socket - 21, 6, 6, true);
                    }
                    else if (edge)
                    {
                        int pin = side == EvidenceSide.Left ? 323 : 392;
                        Box(pin, socket - 28, 5, 14);
                    }
                    if (grip) { Box(337, socket, 46, 22); return; }
                }
                int shaft = bit ? 70 : socket, shoulder = bit ? 310 : 357, tip = bit ? 380 : 418;
                int radius = bit ? 32 : 16;
                Box(360 - radius, shaft, radius * 2, shoulder - shaft);
                Line(360 - radius / 2, shaft + 8, 360 - radius / 2, shoulder - 4, true);
                if (bit) { Line(328, 112, 392, 112); Line(328, 124, 392, 124); }
                int tipRadius = cross || edge ? 6 : radius + 11;
                foreach (int k in new[] { -1, 1 })
                {
                    Line(360 + radius * k, shoulder, 360 + tipRadius * k, tip);
                    if (cross) Line(360 + 6 * k, shoulder, 360 + 3 * k, tip);
                }
                Line(360 - tipRadius, tip, 360 + tipRadius, tip);
            }
        }
    }
}
