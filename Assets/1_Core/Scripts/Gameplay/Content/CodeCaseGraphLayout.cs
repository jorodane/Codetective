using System;
using System.Linq;

namespace Codetective.Gameplay
{
    /// <summary>Editor-only dimensions stored alongside a case's graph positions.
    /// They do not participate in its compiled investigation rules.</summary>
    public static class CodeCaseGraphLayout
    {
        public const int CurrentVersion = 1;
        public const float CompactWidth = 224, CompactHeight = 72;
        public const float MaximumWidth = 1200, MaximumHeight = 1800;

        public static bool HasCard(CaseNodeKind kind) => kind == CaseNodeKind.Mail || kind == CaseNodeKind.Dialogue ||
            kind == CaseNodeKind.MailChoice || kind == CaseNodeKind.Conversation || kind == CaseNodeKind.Response;

        public static (float Width, float Height) DefaultSize(CaseNodeKind kind)
        {
            switch (kind)
            {
                case CaseNodeKind.Mail: return (360, 330);
                case CaseNodeKind.Dialogue: return (340, 190);
                case CaseNodeKind.MailChoice: return (248, 88);
                case CaseNodeKind.Conversation: return (310, 132);
                case CaseNodeKind.Response: return (320, 164);
                default: return (CompactWidth, CompactHeight);
            }
        }

        public static (float Width, float Height) MinimumSize(CaseNodeKind kind)
        {
            switch (kind)
            {
                case CaseNodeKind.Mail: return (300, 248);
                case CaseNodeKind.Dialogue: return (260, 132);
                case CaseNodeKind.MailChoice: return (190, 80);
                case CaseNodeKind.Conversation: return (240, 124);
                case CaseNodeKind.Response: return (260, 125);
                default: return (CompactWidth, CompactHeight);
            }
        }

        public static (float Width, float Height) Size(CaseNode node)
        {
            var fallback = DefaultSize(node.kind);
            if (!HasCard(node.kind)) return fallback;
            return ClampSize(node.kind, node.editorWidth > 0 && Finite(node.editorWidth) ? node.editorWidth : fallback.Width,
                node.editorHeight > 0 && Finite(node.editorHeight) ? node.editorHeight : fallback.Height);
        }

        public static (float Width, float Height) ClampSize(CaseNodeKind kind, float width, float height)
        {
            var minimum = MinimumSize(kind);
            return (Math.Max(minimum.Width, Math.Min(MaximumWidth, width)),
                Math.Max(minimum.Height, Math.Min(MaximumHeight, height)));
        }

        /// <summary>Reserve room for the new cards once, preserving the old ordering
        /// and gaps between previously separated nodes. Existing authored content,
        /// wires and IDs are unaffected. Movement happens in the editor draft only.</summary>
        public static bool Upgrade(CodeCaseDocument document)
        {
            if (document == null || document.graphLayoutVersion >= CurrentVersion) return false;
            CaseNode[] nodes = document.nodes.Where(node => node != null && Finite(node.x) && Finite(node.y)).ToArray();
            float[] oldX = nodes.Select(node => node.x).ToArray();
            float[] oldY = nodes.Select(node => node.y).ToArray();
            var sizes = nodes.Select(Size).ToArray();

            int[] columns = Enumerable.Range(0, nodes.Length).OrderBy(i => oldX[i]).ToArray();
            for (int j = 0; j < columns.Length; j++)
            {
                int index = columns[j];
                float shift = 0;
                for (int k = 0; k < j; k++)
                {
                    int previous = columns[k];
                    if (oldX[previous] + CompactWidth > oldX[index]) continue;
                    float extra = Math.Max(0, sizes[previous].Width - CompactWidth);
                    shift = Math.Max(shift, nodes[previous].x - oldX[previous] + extra);
                }
                nodes[index].x = oldX[index] + shift;
            }

            int[] rows = Enumerable.Range(0, nodes.Length).OrderBy(i => oldY[i]).ToArray();
            for (int j = 0; j < rows.Length; j++)
            {
                int index = rows[j];
                float shift = 0;
                for (int k = 0; k < j; k++)
                {
                    int previous = rows[k];
                    if (oldY[previous] + CompactHeight > oldY[index] ||
                        nodes[previous].x + sizes[previous].Width <= nodes[index].x ||
                        nodes[index].x + sizes[index].Width <= nodes[previous].x) continue;
                    float extra = Math.Max(0, sizes[previous].Height - CompactHeight);
                    shift = Math.Max(shift, nodes[previous].y - oldY[previous] + extra);
                }
                nodes[index].y = oldY[index] + shift;
            }

            document.graphLayoutVersion = CurrentVersion;
            return true;
        }

        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
