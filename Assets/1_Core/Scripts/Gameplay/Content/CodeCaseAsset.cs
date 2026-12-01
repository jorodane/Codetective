using System;
using Codetective.Operations;
using UnityEngine;

namespace Codetective.Gameplay
{
    public sealed class CodeCaseAsset : ScriptableObject
    {
        [SerializeField, HideInInspector] private string source;
        public string Source => source;

        public void SetSource(string json) => source = json;
        public CodeCaseDocument Read() => Read(source);

        public static CodeCaseDocument Read(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) throw new CommandException("케이스 파일이 비어 있습니다.");
            var document = new CodeCaseDocument { version = 0 };
            try { JsonUtility.FromJsonOverwrite(json, document); }
            catch (ArgumentException error) { throw new CommandException("케이스 JSON을 읽을 수 없습니다. " + error.Message); }
            if (document.version != CodeCaseDocument.CurrentVersion)
                throw new CommandException("지원하지 않는 .codecase 형식입니다. 버전 " + document.version);
            document.objects ??= new System.Collections.Generic.List<CaseObject>();
            document.nodes ??= new System.Collections.Generic.List<CaseNode>();
            document.links ??= new System.Collections.Generic.List<CaseLink>();
            return document;
        }
    }
}
