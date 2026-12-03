using System;
using Codetective.Operations;
using UnityEngine;

namespace Codetective.Gameplay
{
    /// <summary>Keep reference-bearing text portable too. Plain text still uses
    /// the normal clipboard, while a selected object block retains its authored ID.</summary>
    public static class CodeCaseInlineClipboard
    {
        public const string Format = "codetective.case-inline";
        public const int CurrentVersion = 1;

        [Serializable]
        private sealed class Payload
        {
            public string format = Format;
            public int version = CurrentVersion;
            public string source = "";
        }

        public static string Copy(ObjectReferenceText text) => text.Spans.Count == 0 ? text.Text :
            JsonUtility.ToJson(new Payload { source = text.ToSource() }, true);

        public static ObjectReferenceText Read(string clipboard)
        {
            if (CodeCaseGraphClipboard.IsGraphText(clipboard))
                throw new CommandException("그래프 JSON은 본문 입력창 밖의 그래프 영역에 붙여넣으세요.");
            if (string.IsNullOrWhiteSpace(clipboard) || !clipboard.TrimStart().StartsWith("{", StringComparison.Ordinal) ||
                clipboard.IndexOf("\"" + Format + "\"", StringComparison.Ordinal) < 0)
                return ObjectReferenceText.Parse(clipboard);
            var payload = new Payload { format = "", version = 0, source = null };
            try { JsonUtility.FromJsonOverwrite(clipboard, payload); }
            catch (Exception error) { throw new CommandException("본문 참조 JSON을 읽을 수 없습니다. " + error.Message); }
            if (payload.format != Format || payload.version != CurrentVersion || payload.source == null)
                throw new CommandException("지원하지 않는 본문 참조 클립보드 형식입니다.");
            return ObjectReferenceText.Parse(payload.source);
        }
    }
}
