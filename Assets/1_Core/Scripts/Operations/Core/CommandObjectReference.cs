using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Codetective.Operations
{
    /// <summary>The command spelling of a linked object. The UI displays the link's label instead.</summary>
    public static class CommandObjectReference
    {
        public static string Write(string id) => "@" + Convert.ToBase64String(Encoding.UTF8.GetBytes(id))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');

        public static bool TryRead(string token, out string id)
        {
            id = null;
            if (string.IsNullOrEmpty(token) || token[0] != '@' || token.Length < 2 || token.Length > 1369) return false;
            string encoded = token.Substring(1).Replace('-', '+').Replace('_', '/');
            try
            {
                id = Encoding.UTF8.GetString(Convert.FromBase64String(encoded.PadRight((encoded.Length + 3) / 4 * 4, '=')));
                return id.Length > 0;
            }
            catch (FormatException) { return false; }
        }

        public static bool IsCodeCharacter(char value) => value >= 'a' && value <= 'z' || value >= 'A' && value <= 'Z' ||
            value >= '0' && value <= '9' || value == '-' || value == '_';
    }

    /// <summary>The actual caption of a clickable link delivered to the player,
    /// not an entity's internal ID or an undisclosed world name.</summary>
    public readonly struct DisplayedObjectReference
    {
        public string Id { get; }
        public string Label { get; }

        public DisplayedObjectReference(string id, string label)
        { Id = id; Label = (label ?? "").Normalize(NormalizationForm.FormC); }

        public static DisplayedObjectReference[] FromText(ObjectReferenceText content) => content == null ? Array.Empty<DisplayedObjectReference>() :
            content.Spans.Where(span => span.Start >= 0 && span.Length > 0 && span.End <= content.Text.Length)
                .Select(span => new DisplayedObjectReference(span.Id, content.Text.Substring(span.Start, span.Length))).Distinct().ToArray();
    }

    public sealed partial class KernelRuntime
    {
        private IEnumerable<DisplayedObjectReference> UsableDisplayedReferences(IReadOnlyList<DisplayedObjectReference> references) =>
            (references ?? Array.Empty<DisplayedObjectReference>()).Where(reference =>
                ObjectReferenceText.IsReferenceLabel(reference.Label) && CanLinkObject(reference.Id)).Distinct();

        private bool HasCommandName(string name, Dictionary<string, Datum> locals) =>
            locals != null && locals.ContainsKey(name) || data.ContainsKey(name) || protocols.ContainsKey(name) ||
            CommandVocabulary.Keyword(name) != null || CommandParser.IsAllocationKeyword(name) || IsScreenName(name);

        private bool ShadowsDisplayedCaption(string caption, Dictionary<string, Datum> locals)
        {
            if (HasCommandName(caption, locals)) return true;
            int dot = caption.IndexOf('.');
            if (dot < 0) return false;
            string head = caption.Substring(0, dot).TrimEnd();
            return CommandParser.IsIdentifier(head) && HasCommandName(head, locals);
        }

        // Rewrite only complete expression heads. This also supports captions
        // containing spaces (e.g. Victor Hale), without treating a name in a
        // quoted string, member name, or the left side of an assignment as a link.
        private string EncodeDisplayedReferences(string source, IReadOnlyList<DisplayedObjectReference> references,
            Dictionary<string, Datum> locals = null, bool statement = true)
        {
            if (string.IsNullOrEmpty(source) || references == null || references.Count == 0) return source;
            var names = UsableDisplayedReferences(references)
                .Where(reference => CommandParser.IsPartName(reference.Label) ||
                    reference.Label.IndexOfAny(new[] { '=', ';', '(', ')', '[', ']', '{', '}', ',', ':', '\"', '@' }) < 0 &&
                    !double.TryParse(reference.Label, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                .GroupBy(reference => reference.Label, StringComparer.Ordinal).OrderByDescending(group => group.Key.Length).ToArray();
            if (names.Length == 0) return source;
            var encoded = new StringBuilder(source.Length);
            bool head = true, statementHead = statement;
            for (int i = 0; i < source.Length;)
            {
                char c = source[i];
                if (char.IsWhiteSpace(c)) { encoded.Append(c); i++; continue; }
                if (c == '/' && i + 1 < source.Length && source[i + 1] == '/')
                { encoded.Append(source, i, source.Length - i); break; }
                if (c == '\"' || c == '\'')
                {
                    int start = i++;
                    while (i < source.Length)
                    {
                        if (source[i] == '\\' && i + 1 < source.Length) { i += 2; continue; }
                        if (source[i++] == c) break;
                    }
                    encoded.Append(source, start, i - start); head = statementHead = false; continue;
                }
                if (c == '@')
                {
                    int start = i++;
                    while (i < source.Length && CommandObjectReference.IsCodeCharacter(source[i])) i++;
                    encoded.Append(source, start, i - start); head = statementHead = false; continue;
                }
                if (head)
                {
                    var match = names.FirstOrDefault(group => i + group.Key.Length <= source.Length &&
                        string.CompareOrdinal(source, i, group.Key, 0, group.Key.Length) == 0 &&
                        ReferenceBoundary(source, i + group.Key.Length));
                    if (match != null)
                    {
                        int after = i + match.Key.Length;
                        while (after < source.Length && char.IsWhiteSpace(source[after])) after++;
                        bool destination = statementHead && after < source.Length && source[after] == '=';
                        // Even an empty, scalar, or currently inaccessible player
                        // substitution shadows a displayed object with that name.
                        if (!destination && !ShadowsDisplayedCaption(match.Key, locals))
                        {
                            string[] ids = match.Select(reference => reference.Id).Distinct(StringComparer.Ordinal).ToArray();
                            if (ids.Length != 1) throw new CommandException(Language == CommandLocale.Korean ?
                                "같은 이름의 화면 단서가 여러 개 있습니다. 권한 목록에서 대상을 선택하세요: " + match.Key :
                                "Several displayed objects share this name. Select a target from the permissions list: " + match.Key);
                            encoded.Append(CommandObjectReference.Write(ids[0]));
                            i += match.Key.Length; head = statementHead = false; continue;
                        }
                    }
                }
                encoded.Append(c); i++;
                head = "=([,{:".IndexOf(c) >= 0;
                statementHead = false;
            }
            return encoded.ToString();
        }

        private static bool ReferenceBoundary(string source, int end)
        {
            while (end < source.Length && char.IsWhiteSpace(source[end])) end++;
            return end == source.Length || ".=(),;]}:".IndexOf(source[end]) >= 0 ||
                source[end] == '/' && end + 1 < source.Length && source[end + 1] == '/';
        }
    }
}
