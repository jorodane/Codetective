using System;
using System.Collections.Generic;
using System.Linq;

namespace Codetective.Operations
{
    public enum CommandLocale { English, Korean }

    [Serializable]
    public sealed class LocalizedCommandName
    {
        public CommandLocale language;
        public string name;
        public string description;
        public LocalizedCommandName() { }
        public LocalizedCommandName(CommandLocale language, string name, string description = "")
        { this.language = language; this.name = name; this.description = description; }
    }

    /// <summary>Vocabulary is presentation. Every supported spelling remains executable in every locale.</summary>
    public static class CommandVocabulary
    {
        private static readonly Dictionary<string, string[]> Keywords = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            { "save", new[] { "저장" } }, { "free", new[] { "삭제", "해제" } }, { "help", new[] { "도움말" } },
            { "answer", new[] { "대답" } }, { "combine", new[] { "조합" } },
            { "protocol", new[] { "프로토콜" } }, { "return", new[] { "반환" } }, { "code", new[] { "암호", "var", "변수" } },
            { "true", new[] { "참" } }, { "false", new[] { "거짓" } }
        };
        private static readonly string[] KoreanKinds =
        { "비어있음", "데이터", "숫자", "문자열", "인물", "물건", "증언", "사진", "문서", "기록", "장소", "시간", "분석", "규칙", "관계", "단서", "프로토콜", "스레드", "작업", "개체", "논리", "배열", "사전", "키워드", "사건", "조직" };

        public static string Keyword(string input) => Keywords.FirstOrDefault(p => p.Key == input || p.Value.Contains(input)).Key;
        // The declaration and answer syntax distinguish these names from existing references.
        internal static bool IsReservedKeyword(string word)
        {
            string keyword = Keyword(word);
            return keyword != null && word != "code" && keyword != "answer" && keyword != "combine";
        }
        public static bool ValidObjectName(string name) =>
            (CommandParser.IsIdentifier(name) || CommandParser.IsPartName(name)) &&
            !IsReservedKeyword(name) && !CommandParser.IsAllocationKeyword(name);
        public static string KeywordName(string canonical, CommandLocale language) =>
            language == CommandLocale.Korean && Keywords.TryGetValue(canonical, out string[] names) ? names[0] : canonical;
        public static IEnumerable<string> KeywordNames(string canonical) => new[] { canonical }.Concat(Keywords[canonical]);
        public static string KindName(DataKind kind, CommandLocale language) => language == CommandLocale.Korean ? KoreanKinds[(int)kind] : kind.ToString();
        public static bool TryKind(string input, out DataKind kind)
        {
            for (int i = 1; i < KoreanKinds.Length; i++)
                if (KoreanKinds[i] == input) { kind = (DataKind)i; return true; }
            return Enum.TryParse(input, true, out kind) && Enum.IsDefined(typeof(DataKind), kind) && kind != DataKind.Empty;
        }

        public static string Name(string canonical, LocalizedCommandName[] names, CommandLocale language) =>
            names.FirstOrDefault(n => n.language == language && !string.IsNullOrWhiteSpace(n.name))?.name ?? canonical;
        public static string Description(string fallback, LocalizedCommandName[] names, CommandLocale language) =>
            names.FirstOrDefault(n => n.language == language && !string.IsNullOrWhiteSpace(n.description))?.description ?? fallback;
        public static IEnumerable<string> Names(string canonical, string[] aliases, LocalizedCommandName[] names) =>
            new[] { canonical }.Concat(aliases).Concat(names.Select(n => n.name)).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.Ordinal);
        public static string Match(string preferred, IEnumerable<string> names, string prefix, bool composing) =>
            new[] { preferred }.Concat(names).Distinct(StringComparer.Ordinal).FirstOrDefault(n => KernelRuntime.Prefix(n, prefix, composing));

        public static string ParameterName(string canonical, CommandLocale language)
        {
            if (language != CommandLocale.Korean) return canonical;
            switch (canonical)
            {
                case "document": return "문서";
                case "photo": return "사진";
                case "evidence": return "증거";
                case "key": return "열쇠";
                case "item": return "물건";
                case "thread": return "스레드";
                case "tool": return "도구";
                case "file": return "파일";
                case "reference": return "대조본";
                case "other": return "상대";
                case "protocol": return "프로토콜";
                default: return canonical;
            }
        }
    }

    public sealed partial class KernelRuntime
    {
        private CommandLocale language;
        public CommandLocale Language
        {
            get => language;
            set { if (language != value) { language = value; Revision++; } }
        }
        public string KindName(DataKind kind) => CommandVocabulary.KindName(kind, Language);
        public string ObjectName(string id) => Entity(id)?.NameFor(Language) ?? id;
        public string ExampleArguments => ObjectName("archive");
        public string ExampleProtocol => Language == CommandLocale.Korean ?
            "프로토콜 정찰(장소 대상)\n{\n    반환 대상.조사();\n}" :
            "protocol recon(Place target)\n{\n    return target.inspect();\n}";
        public string HelpForLanguage => (TutorialHelp() ?? (Language == CommandLocale.Korean ?
            "이름 = 대상 : 치환 참조 등록 또는 변경\n색으로 표시된 객체의 이름을 직접 입력하거나, 클릭 또는 권한 목록에서 선택합니다.\n삭제 이름 : 치환 규칙 폐기\n대답 선택지 : 질문에 응답 (선택지만 입력해도 됩니다.)\n도움말 : 명령어 목록\n\n" +
            "기존 개체를 참조해 사용합니다. new/malloc은 지원하지 않습니다.\n" +
            "대상. → 현재 권한 목록\n이름 = 대상\n이름.변수 = 값\n이름 = 대상.명령(입력)\n" +
            "예를 들어 지휘소 참조에 본부라는 이름을 붙인 뒤 본부.커피요청()을 보낼 수 있습니다.\n" +
            "지도에서 장소를 누르면 명령에 넣습니다. 스레드01.이동(장소)로 보낸 뒤 스레드01.상태로 확인하세요.\n" +
            "스레드01.줍기(물건), 스레드01.내려놓기(물건), 스레드01.소지품으로 현장 물건을 관리합니다.\n" +
            "물건에 맞는 도구를 지정합니다. 예) 문.열기(열쇠), 덮개.분해하기(도구)\n" +
            "이름 = 조합(부품1, 부품2)로 완성품을 저장합니다. 현장 보고 후 이름을 사용할 수 있습니다.\n" +
            "자료실에 프로그램과 디지털 파일을 저장하면 결과 = 프로그램.실행(파일)로 커널에서 분석합니다. 두 파일은 프로그램.실행(파일, 대조본)으로 대조합니다. 작업 중에는 임시 공간을 사용합니다.\n" +
            "도구.조사하기()와 서류.조사하기()로 면을 바꾸고 부위를 눌러 단서를 확인합니다.\n" +
            "도구를 쓸 수 있는 부위를 누르면 권한 목록에서 도구를 골라 명령을 보낼 수 있습니다.\n" +
            "사진.살펴보기()로 사진을 열어 확대하고 원하는 곳을 조사합니다.\n" +
            "녹취.재생하기()로 소리 없이 파형과 대사를 확인하고 목소리에 이름을 붙입니다.\n\n" + ExampleProtocol : Help)) + "\n\n" + ScreenHelp;
        public string StartupGuide => Language == CommandLocale.Korean ?
            "참조 뒤에 마침표를 입력하면 권한 목록을 볼 수 있습니다.\n도움말로 명령 형식을 확인할 수 있습니다." :
            "Add a dot after a reference to see its available commands.\nType help to see command syntax.";
    }
}
