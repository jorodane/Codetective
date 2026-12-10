using System;
using System.Linq;
using Codetective.Operations;

namespace Codetective.Gameplay
{
    /// <summary>Report page ordering is authored explicitly, never inferred from card coordinates.</summary>
    public static class CodeCaseReportGraph
    {
        public static CaseNode[] OrderedNodes(CodeCaseDocument document) => document.nodes
            .Where(node => node?.kind == CaseNodeKind.Report).OrderBy(node => node.reportOrder > 0 ? node.reportOrder : int.MaxValue).ToArray();

        public static void NormalizeOrder(CodeCaseDocument document)
        {
            CaseNode[] nodes = OrderedNodes(document);
            for (int i = 0; i < nodes.Length; i++) nodes[i].reportOrder = i + 1;
        }

        public static bool Move(CodeCaseDocument document, string nodeId, int order)
        {
            var nodes = OrderedNodes(document).ToList();
            int previous = nodes.FindIndex(node => node.id == nodeId);
            if (previous < 0 || order < 1 || order > nodes.Count || previous == order - 1) return false;
            CaseNode moving = nodes[previous]; nodes.RemoveAt(previous); nodes.Insert(order - 1, moving);
            for (int i = 0; i < nodes.Count; i++) nodes[i].reportOrder = i + 1;
            return true;
        }

        /// <summary>Turn an old ordered form into graph cards in an editor draft.
        /// Keep page/question/slot IDs so existing accepted receipts still load.</summary>
        public static bool UpgradeLegacy(CodeCaseDocument document)
        {
            if (document == null || !document.UsesActionFlow || document.report?.Enabled != true || OrderedNodes(document).Length != 0)
                return false;
            CaseReportPage[] pages = document.report.pages;
            var occupied = document.nodes.Where(node => node != null && CodeCaseGraphLayout.ValidPosition(node)).ToArray();
            float x = occupied.Select(node => node.x + CodeCaseGraphLayout.Size(node).Width).DefaultIfEmpty(0).Max() + 96;
            float y = occupied.Select(node => node.y).DefaultIfEmpty(0).Min();
            for (int i = 0; i < pages.Length; i++)
            {
                CaseReportPage page = pages[i] ?? new CaseReportPage { id = "page_" + Guid.NewGuid().ToString("N") };
                if (string.IsNullOrEmpty(page.id)) page.id = "page_" + Guid.NewGuid().ToString("N");
                string basis = "report_" + page.id;
                if (!CommandParser.IsIdentifier(basis)) basis = "report_" + Guid.NewGuid().ToString("N");
                string id = basis;
                while (document.nodes.Any(node => node?.id == id)) id = basis + "_" + Guid.NewGuid().ToString("N");
                var node = new CaseNode { id = id, kind = CaseNodeKind.Report, reportOrder = i + 1, reportPage = page, x = x, y = y };
                document.nodes.Add(node);
                x += CodeCaseGraphLayout.Size(node).Width + 72;
            }
            // The previous start condition remains the common investigation
            // gate. Ordering doesn't create dependency wires that could later
            // contradict the author's chosen order.
            document.report.pages = Array.Empty<CaseReportPage>();
            return true;
        }
    }
}
