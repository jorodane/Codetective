using System;

namespace Codetective.Gameplay
{
    public enum ConsultationResponseArrangement { Automatic, List, Grid }

    public readonly struct ConsultationResponseCell
    {
        // Top-left coordinates, with Y increasing down the scroll content.
        public readonly float X, Y, Width, Height;
        public ConsultationResponseCell(float x, float y, float width, float height)
        { X = x; Y = y; Width = width; Height = height; }
    }

    public sealed class ConsultationResponseLayout
    {
        public const float Gap = 8, MinimumButtonHeight = 34, MinimumColumnWidth = 168;
        public ConsultationResponseCell[] Cells { get; }
        public int Columns { get; }
        public float Height { get; }

        private ConsultationResponseLayout(ConsultationResponseCell[] cells, int columns, float height)
        { Cells = cells; Columns = columns; Height = height; }

        /// <summary>Adapt the number of columns and row heights to actual text
        /// measurements. The last partial row uses its available width.</summary>
        public static ConsultationResponseLayout Arrange(int count, float width, Func<int, float> textWidth,
            Func<int, float, float> textHeight, ConsultationResponseArrangement arrangement = ConsultationResponseArrangement.Automatic)
        {
            count = Math.Max(0, count);
            width = Math.Max(1, width);
            if (count == 0) return new ConsultationResponseLayout(Array.Empty<ConsultationResponseCell>(), 0, 0);
            int columns = arrangement == ConsultationResponseArrangement.List ? 1 :
                Math.Max(1, Math.Min(count, Math.Min(3, (int)Math.Floor((width + Gap) / (MinimumColumnWidth + Gap)))));
            if (arrangement == ConsultationResponseArrangement.Automatic)
                while (columns > 1)
                {
                    float cellWidth = (width - Gap * (columns - 1)) / columns;
                    bool fits = true;
                    for (int i = 0; i < count; i++)
                        if (textWidth(i) + 16 > cellWidth) { fits = false; break; }
                    if (fits) break;
                    columns--;
                }
            var cells = new ConsultationResponseCell[count];
            float y = 0;
            for (int start = 0; start < count; start += columns)
            {
                int inRow = Math.Min(columns, count - start);
                float cellWidth = (width - Gap * (inRow - 1)) / inRow;
                float height = MinimumButtonHeight;
                for (int column = 0; column < inRow; column++)
                {
                    float measured = textHeight(start + column, Math.Max(1, cellWidth - 12));
                    if (!float.IsNaN(measured) && !float.IsInfinity(measured))
                        height = Math.Max(height, (float)Math.Ceiling(measured) + 10);
                }
                for (int column = 0; column < inRow; column++)
                    cells[start + column] = new ConsultationResponseCell(column * (cellWidth + Gap), y, cellWidth, height);
                y += height;
                if (start + inRow < count) y += Gap;
            }
            return new ConsultationResponseLayout(cells, columns, y);
        }
    }
}
