using System;
using System.Collections.Generic;
using System.Linq;
using Codetective.Operations;

namespace Codetective.Gameplay
{
    [Serializable]
    public sealed class CaseCardLayout
    {
        public string nodeId = "";
        public string consultationKey = "";
        public float x, y, width, height, entryOffsetX, entryOffsetY;
    }

    /// <summary>Editor-only dimensions stored alongside a case's graph positions.
    /// They do not participate in its compiled investigation rules.</summary>
    public static class CodeCaseGraphLayout
    {
        public const int CurrentVersion = 1;
        public const float CompactWidth = 224, CompactHeight = 72;
        public const float MaximumWidth = 1200, MaximumHeight = 1800;
        public const float ConsultationChoiceRowHeight = 25, ConsultationSpeechMinHeight = 64;
        private const float ConsultationVerticalPadding = 73 + ConsultationChoiceRowHeight; // includes the motion selector

        private static bool IsEntry(CaseNode node, string ownerId) => node.kind == CaseNodeKind.Conversation &&
            !string.IsNullOrEmpty(ownerId) && node.id == ownerId;

        public static (float X, float Y) Position(CaseNode node, string ownerId = "") =>
            IsEntry(node, ownerId) ? (node.x + node.entryOffsetX, node.y + node.entryOffsetY) : (node.x, node.y);

        public static void Move(CaseNode node, float dx, float dy, string ownerId = "")
        {
            if (IsEntry(node, ownerId))
            { node.entryOffsetX += dx; node.entryOffsetY += dy; }
            else { node.x += dx; node.y += dy; }
        }

        public static bool ValidPosition(CaseNode node) => Finite(node.x) && Finite(node.y) &&
            (node.kind != CaseNodeKind.Conversation || Finite(node.x + node.entryOffsetX) && Finite(node.y + node.entryOffsetY));

        // Standalone conversation assets use the same editor but do not store
        // the case document itself. Keep their editor-only card layout by ID.
        public static CaseCardLayout[] Capture(CodeCaseDocument document) =>
            document.nodes.Where(node => node != null).Select(node => new CaseCardLayout
            {
                nodeId = node.id, x = node.x, y = node.y, width = node.editorWidth, height = node.editorHeight,
                entryOffsetX = node.entryOffsetX, entryOffsetY = node.entryOffsetY,
                consultationKey = node.consultationNode && node.kind == CaseNodeKind.Conversation ? node.consultationKey : ""
            }).ToArray();

        public static void Restore(CodeCaseDocument document, IEnumerable<CaseCardLayout> layout)
        {
            if (layout == null) return;
            var byId = layout.Where(card => card != null && !string.IsNullOrEmpty(card.nodeId))
                .ToLookup(card => card.nodeId, StringComparer.Ordinal);
            var byConsultation = layout.Where(card => card != null && !string.IsNullOrEmpty(card.consultationKey))
                .ToLookup(card => card.consultationKey, StringComparer.Ordinal);
            foreach (CaseNode node in document.nodes.Where(node => node != null))
            {
                CaseCardLayout card = node.consultationNode && node.kind == CaseNodeKind.Conversation ?
                    byConsultation[node.consultationKey].LastOrDefault() ?? byId[node.id].LastOrDefault() : byId[node.id].LastOrDefault();
                if (card == null || !Finite(card.x) || !Finite(card.y) ||
                    !Finite(card.x + card.entryOffsetX) || !Finite(card.y + card.entryOffsetY)) continue;
                node.x = card.x; node.y = card.y;
                node.editorWidth = card.width; node.editorHeight = card.height;
                node.entryOffsetX = card.entryOffsetX; node.entryOffsetY = card.entryOffsetY;
            }
        }

        /// <summary>Place a graph fragment as one group, preserving relative
        /// coordinates, and avoid the cards already in the destination view.</summary>
        public static void PlaceGroup(CaseNode[] nodes, CaseNode[] visible, IEnumerable<CaseNode> existing,
            float x, float y, string ownerId = "")
        {
            if (nodes.Length == 0) return;
            if (visible.Length == 0) visible = nodes;
            float dx = x - visible.Min(node => Position(node, ownerId).X);
            float dy = y - visible.Min(node => Position(node, ownerId).Y);
            if (!Finite(dx) || !Finite(dy) || nodes.Any(node => !ValidPosition(node)))
                throw new CommandException("그래프의 위치 범위가 너무 큽니다.");
            CaseNode[] occupied = existing.Where(node => node != null && ValidPosition(node) && !nodes.Contains(node)).ToArray();
            while (true)
            {
                float offset = 0;
                foreach (CaseNode moving in visible)
                {
                    var position = Position(moving, ownerId);
                    var size = Size(moving);
                    float left = position.X + dx, top = position.Y + dy;
                    foreach (CaseNode other in occupied)
                    {
                        var at = Position(other, ownerId);
                        var box = Size(other);
                        if (left < at.X + box.Width + 12 && left + size.Width + 12 > at.X &&
                            top < at.Y + box.Height + 14 && top + size.Height + 14 > at.Y)
                            offset = Math.Max(offset, at.Y + box.Height + 24 - top);
                    }
                }
                if (offset <= 0) break;
                float next = dy + offset;
                if (!Finite(next) || next <= dy) throw new CommandException("그래프의 위치 범위가 너무 큽니다.");
                dy = next;
            }
            // Validate the complete translation before modifying the document.
            foreach (CaseNode node in nodes)
            {
                var position = Position(node, ownerId);
                if (!Finite(position.X + dx) || !Finite(position.Y + dy) ||
                    (IsEntry(node, ownerId) ? !Finite(node.entryOffsetX + dx) || !Finite(node.entryOffsetY + dy) :
                        !Finite(node.x + dx) || !Finite(node.y + dy) ||
                        node.kind == CaseNodeKind.Conversation &&
                        (!Finite(node.x + dx + node.entryOffsetX) || !Finite(node.y + dy + node.entryOffsetY))))
                    throw new CommandException("그래프의 위치 범위가 너무 큽니다.");
            }
            foreach (CaseNode node in nodes) Move(node, dx, dy, ownerId);
        }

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
                case CaseNodeKind.Report: return (286, 78);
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
            return ClampSize(node, node.editorWidth > 0 && Finite(node.editorWidth) ? node.editorWidth : fallback.Width,
                node.editorHeight > 0 && Finite(node.editorHeight) ? node.editorHeight : fallback.Height);
        }

        public static (float Width, float Height) ClampSize(CaseNode node, float width, float height)
        {
            var clamped = ClampSize(node.kind, width, height);
            if (!node.consultationNode || node.kind != CaseNodeKind.Dialogue) return clamped;
            float required = ConsultationVerticalPadding + ConsultationSpeechMinHeight +
                ConsultationChoiceRowHeight * (node.consultationLine?.ResponseCount ?? 0);
            return (clamped.Width, Math.Max(clamped.Height, Math.Min(MaximumHeight, required)));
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
