using System;
using System.Collections.Generic;
using System.Linq;

namespace Codetective.Gameplay
{
    /// <summary>Outer canvas projection. Layout cards and bundled edges never enter the saved graph.</summary>
    public sealed class CodeCasePhaseView
    {
        public sealed class Card
        {
            public CaseNode layout;
            public CaseNode[] members;
            public int incoming, outgoing, reports;
        }

        public readonly List<Card> cards = new List<Card>();
        public readonly Dictionary<(CaseNode From, CaseNode To), int> wires = new Dictionary<(CaseNode, CaseNode), int>();

        public CodeCasePhaseView(CodeCaseDocument document, ISet<string> folded, IReadOnlyDictionary<string, string> owners)
        {
            var outer = document.nodes.Where(n => n != null && !owners.ContainsKey(n.id)).ToArray();
            var endpoints = new Dictionary<string, CaseNode>(StringComparer.Ordinal);
            var occupied = new List<CaseNode>();
            foreach (var node in outer.Where(n => string.IsNullOrEmpty(n.phase) || !folded.Contains(n.phase)))
            {
                endpoints[node.id] = node;
                if (CodeCaseGraphLayout.ValidPosition(node)) occupied.Add(node);
            }
            bool overview = occupied.Count == 0;
            float left = overview ? 0 : occupied.Min(n => n.x);
            float right = overview ? 0 : occupied.Max(n => n.x + CodeCaseGraphLayout.Size(n).Width);
            float top = overview ? 0 : occupied.Min(n => n.y);
            var byLayout = new Dictionary<CaseNode, Card>();
            foreach (var group in outer.Where(n => !string.IsNullOrEmpty(n.phase) && folded.Contains(n.phase))
                .GroupBy(n => n.phase).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                var layout = new CaseNode { kind = CaseNodeKind.MailChoice, phase = group.Key,
                    editorWidth = 304, editorHeight = 100 };
                var card = new Card { layout = layout, members = group.ToArray(), reports = group.Count(n => n.kind == CaseNodeKind.Report) };
                foreach (var member in group) endpoints[member.id] = layout;
                if (overview)
                {
                    layout.x = cards.Count % 3 * 402;
                    layout.y = cards.Count / 3 * 212;
                }
                else
                {
                    float original = group.Where(CodeCaseGraphLayout.ValidPosition).Select(n => n.x).DefaultIfEmpty(left).Min();
                    float x = original < left ? left - 408 : original > right ? right + 104 : original;
                    var single = new[] { layout };
                    CodeCaseGraphLayout.PlaceGroup(single, single, occupied, x, top);
                }
                occupied.Add(layout);
                byLayout.Add(layout, card);
                cards.Add(card);
            }
            foreach (var member in owners)
                if (endpoints.TryGetValue(member.Value, out var block)) endpoints[member.Key] = block;
            foreach (var link in CodeCaseConversationGraph.Links(document))
            {
                if (link?.from == null || link.to == null || !endpoints.TryGetValue(link.from, out var from) ||
                    !endpoints.TryGetValue(link.to, out var to) || from == to) continue;
                byLayout.TryGetValue(from, out var source);
                byLayout.TryGetValue(to, out var target);
                if (source == null && target == null) continue;
                if (source != null) source.outgoing++;
                if (target != null) target.incoming++;
                wires.TryGetValue((from, to), out int count);
                wires[(from, to)] = count + 1;
            }
        }
    }
}
