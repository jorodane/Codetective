using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Codetective.Operations
{
    public sealed class Expression
    {
        public Datum Literal;
        public string[] Path;
        public List<Expression> Arguments;
        public List<Expression> Elements;
        public bool Dictionary;
        public bool IsCall => Arguments != null;
    }

    public sealed class Statement
    {
        public string Assign;
        public string[] AssignPath;
        public bool ValidateOnly;
        public bool Return;
        public string DeclaredType;
        public Expression Value;
    }

    public sealed class Protocol
    {
        public string Name;
        public string Source;
        public Parameter[] Parameters;
        public List<Statement> Body;
        public string Signature => Name + "(" + string.Join(", ", Parameters.Select(p => p.TypeName(CommandLocale.English) + " " + p.Name)) + ")";
        public string SignatureFor(CommandLocale language) => Name + "(" + string.Join(", ",
            Parameters.Select(p => p.TypeName(language) + " " + p.Name)) + ")";
        public IEnumerable<string> CalledProtocols => Body.Select(s => s.Value).Where(e => e.IsCall && e.Path.Length == 1 &&
                CommandVocabulary.Keyword(e.Path[0]) != "combine")
            .Select(e => e.Path[0]).Distinct();
    }

    /// <summary>A small, bounded command language. It never evaluates C# or reflects into Unity.</summary>
    public sealed class CommandParser
    {
        private readonly List<string> tokens = new List<string>();
        private int index;

        public CommandParser(string source)
        {
            if (source == null || source.Length > 32000) throw new CommandException("명령/프로토콜의 길이가 너무 깁니다.");
            for (int i = 0; i < source.Length;)
            {
                char c = source[i];
                if (char.IsWhiteSpace(c)) { i++; continue; }
                if (c == '@')
                {
                    int start = i++;
                    while (i < source.Length && CommandObjectReference.IsCodeCharacter(source[i])) i++;
                    tokens.Add(source.Substring(start, i - start));
                    continue;
                }
                if (c == '/' && i + 1 < source.Length && source[i + 1] == '/')
                {
                    while (i < source.Length && source[i] != '\n') i++;
                    continue;
                }
                if (c == '"' || c == '\'')
                {
                    char quote = c;
                    var text = new StringBuilder("\"");
                    i++;
                    bool closed = false;
                    while (i < source.Length)
                    {
                        c = source[i++];
                        if (c == quote) { closed = true; break; }
                        if (c == '\\' && i < source.Length)
                        {
                            char escaped = source[i++];
                            text.Append(escaped == 'n' ? '\n' : escaped == 't' ? '\t' : escaped);
                        }
                        else text.Append(c);
                    }
                    if (!closed) throw new CommandException("문자열의 따옴표를 닫으세요.");
                    tokens.Add(text.ToString());
                    continue;
                }
                if (char.IsLetter(c) || c == '_')
                {
                    int start = i++;
                    while (i < source.Length && (char.IsLetterOrDigit(source[i]) || source[i] == '_')) i++;
                    if (PartMarkAt(source, i)) i += 3;
                    tokens.Add(source.Substring(start, i - start).Normalize(NormalizationForm.FormC));
                    continue;
                }
                if (char.IsDigit(c) || (c == '-' && i + 1 < source.Length && char.IsDigit(source[i + 1])))
                {
                    int start = i++;
                    while (i < source.Length && (char.IsDigit(source[i]) || source[i] == '.')) i++;
                    tokens.Add(source.Substring(start, i - start));
                    continue;
                }
                if (".,=();{}[]<>:".IndexOf(c) >= 0) { tokens.Add(c.ToString()); i++; continue; }
                throw new CommandException($"지원하지 않는 문자: {c}");
            }
            tokens.Add("");
        }

        private string Peek => tokens[index];
        private string Take() => tokens[index++];
        private bool Match(string token) { if (Peek != token) return false; index++; return true; }
        private bool MatchKeyword(string canonical) { if (CommandVocabulary.Keyword(Peek) != canonical) return false; index++; return true; }
        private void Require(string token) { if (!Match(token)) throw new CommandException($"'{token}'이 필요합니다."); }
        private string Name()
        {
            string name = Take();
            if (!IsIdentifier(name) || IsAllocationKeyword(name)) throw new CommandException("유효한 이름이 필요합니다. new/malloc은 사용할 수 없습니다.");
            return name;
        }

        public static bool IsIdentifier(string name) => !string.IsNullOrEmpty(name) &&
            (char.IsLetter(name[0]) || name[0] == '_') && name.All(c => char.IsLetterOrDigit(c) || c == '_');

        // A (+) or (-) suffix is part of a part's printed name, never a call or
        // an operator. Keep ordinary identifiers (including player aliases) strict.
        internal static bool PartMarkAt(string text, int i) => i > 0 && i + 2 < text.Length &&
            text[i] == '(' && (text[i + 1] == '+' || text[i + 1] == '-') && text[i + 2] == ')';
        internal static bool IsPartName(string name) => !string.IsNullOrEmpty(name) &&
            PartMarkAt(name, name.Length - 3) && IsIdentifier(name.Substring(0, name.Length - 3));

        public static DataKind ParseKind(string name)
        {
            if (CommandVocabulary.TryKind(name, out DataKind kind)) return kind;
            throw new CommandException($"알 수 없는 데이터 종류: {name}");
        }

        public Protocol ReadProtocol(string source, bool legacyDeclarations = false)
        {
            if (!MatchKeyword("protocol")) throw new CommandException("protocol / 프로토콜 이름(종류 입력) { ... } 형식으로 작성하세요.");
            string name = Name();
            Require("(");
            var parameters = new List<Parameter>();
            if (!Match(")"))
            {
                do
                {
                    string type = TypeName();
                    string parameter = Name();
                    if (parameters.Any(p => p.Name == parameter)) throw new CommandException("입력 이름이 중복됩니다.");
                    parameters.Add(DataTypes.Parameter(parameter, type));
                } while (Match(","));
                Require(")");
            }
            Require("{");
            var body = new List<Statement>();
            while (!Match("}"))
            {
                if (Peek == "") throw new CommandException("프로토콜의 '}'를 닫으세요.");
                body.Add(ReadStatement(legacyDeclarations));
                Require(";");
                if (body.Count > 512) throw new CommandException("프로토콜은 512개 명령 이하로 작성하세요.");
            }
            if (Peek != "") throw new CommandException("프로토콜 하나씩 저장하세요.");
            return new Protocol { Name = name, Parameters = parameters.ToArray(), Body = Lower(body), Source = source };
        }

        // Turn nested calls into individual steps so every action keeps its duration,
        // waiting point and return value when a Thread runs the same authored source.
        private static List<Statement> Lower(List<Statement> source)
        {
            var result = new List<Statement>();
            int temporary = 0;
            foreach (Statement statement in source)
            {
                if (statement.AssignPath != null && statement.Value.IsCall)
                    result.Add(new Statement { AssignPath = statement.AssignPath, ValidateOnly = true, Value = new Expression { Literal = Datum.Empty } });
                LowerArguments(statement.Value, result, ref temporary);
                if ((statement.Return || statement.AssignPath != null) && statement.Value.IsCall)
                {
                    string name = "\u0001" + temporary++;
                    result.Add(new Statement { Assign = name, Value = statement.Value });
                    statement.Value = new Expression { Path = new[] { name } };
                }
                result.Add(statement);
            }
            if (result.Count > 1024) throw new CommandException("중첩 호출을 포함해 1024단계 이하로 작성하세요.");
            return result;
        }

        private static void LowerArguments(Expression expression, List<Statement> steps, ref int temporary)
        {
            List<Expression> arguments = expression.Elements ?? expression.Arguments;
            if (arguments == null) return;
            for (int i = 0; i < arguments.Count; i++)
            {
                Expression argument = arguments[i];
                LowerArguments(argument, steps, ref temporary);
                if (!argument.IsCall) continue;
                // This name cannot be authored by a player and cannot collide with a local.
                string name = "\u0001" + temporary++;
                steps.Add(new Statement { Assign = name, Value = argument });
                arguments[i] = new Expression { Path = new[] { name } };
            }
        }

        public Statement ReadSingle()
        {
            Statement statement = ReadStatement(legacyDeclaration: false);
            Match(";");
            if (Peek != "") throw new CommandException("한 번에 한 명령만 실행하세요.");
            if (statement.Return) throw new CommandException("return은 프로토콜 안에서 사용하세요.");
            return statement;
        }

        private Statement ReadStatement(bool legacyDeclaration)
        {
            var statement = new Statement();
            if (MatchKeyword("return"))
            {
                statement.Return = true;
                statement.Value = Peek == ";" ? new Expression { Literal = Datum.Empty } : ReadExpression(0);
                return statement;
            }
            if (CommandVocabulary.Keyword(Peek) == "code" && index + 1 < tokens.Count && IsIdentifier(tokens[index + 1]))
            {
                if (!legacyDeclaration) throw new CommandException("치환문은 '이름 = 대상'으로 입력하세요.");
                Take();
            }
            if (IsIdentifier(Peek) && index + 1 < tokens.Count && (IsIdentifier(tokens[index + 1]) || tokens[index + 1] == "[" || tokens[index + 1] == "<"))
                statement.DeclaredType = TypeName();
            int start = index;
            if (IsIdentifier(Peek) || IsPartName(Peek) || CommandObjectReference.TryRead(Peek, out _))
            {
                var path = new List<string> { PathHead() };
                while (Match(".")) path.Add(Name());
                if (Match("="))
                {
                    if (path.Count == 1 && IsIdentifier(path[0])) statement.Assign = path[0];
                    else if (path.Count == 1) throw new CommandException("등호 왼쪽에 사용할 이름을 입력하세요.");
                    else statement.AssignPath = path.ToArray();
                }
                else index = start;
            }
            statement.Value = ReadExpression(0);
            return statement;
        }

        private string TypeName(int depth = 0)
        {
            if (depth > 32) throw new CommandException("자료형 중첩 깊이(32)를 초과했습니다.");
            string name = Name();
            if (Match("<")) { name += "<" + TypeName(depth + 1); Require(","); name += "," + TypeName(depth + 1); Require(">"); name += ">"; }
            while (Match("[")) { Require("]"); name += "[]"; if (++depth > 32) throw new CommandException("자료형 중첩 깊이(32)를 초과했습니다."); }
            return name;
        }

        private Expression ReadExpression(int depth)
        {
            if (depth > 32) throw new CommandException("호출 중첩이 너무 깊습니다.");
            if (Peek == "[" || Peek == "{")
            {
                bool dictionary = Take() == "{"; string close = dictionary ? "}" : "]";
                var values = new List<Expression>();
                if (!Match(close))
                {
                    do { values.Add(ReadExpression(depth + 1)); if (dictionary) { Require(":"); values.Add(ReadExpression(depth + 1)); } } while (Match(","));
                    Require(close);
                }
                return new Expression { Elements = values, Dictionary = dictionary };
            }
            if (IsAllocationKeyword(Peek)) throw new CommandException("유저 코드는 기존 개체의 참조만 사용할 수 있습니다. 생성/메모리 할당은 지원하지 않습니다.");
            if (CommandVocabulary.Keyword(Peek) == "true" || CommandVocabulary.Keyword(Peek) == "false")
                return new Expression { Literal = Datum.Boolean(CommandVocabulary.Keyword(Take()) == "true") };
            if (Peek.StartsWith("\"", StringComparison.Ordinal)) return new Expression { Literal = Datum.Text(Take().Substring(1)) };
            if (double.TryParse(Peek, NumberStyles.Float, CultureInfo.InvariantCulture, out double number))
            {
                if (double.IsNaN(number) || double.IsInfinity(number)) throw new CommandException("유한한 숫자만 사용할 수 있습니다.");
                Take(); return new Expression { Literal = Datum.Number(number) };
            }
            var path = new List<string> { PathHead() };
            while (Match(".")) path.Add(Name());
            var expression = new Expression { Path = path.ToArray() };
            if (Match("("))
            {
                expression.Arguments = new List<Expression>();
                if (!Match(")"))
                {
                    do { expression.Arguments.Add(ReadExpression(depth + 1)); } while (Match(","));
                    Require(")");
                }
            }
            return expression;
        }

        private string PathHead() => CommandObjectReference.TryRead(Peek, out _) || IsPartName(Peek) ? Take() : Name();

        public static bool IsAllocationKeyword(string name) => name == "new" || name == "malloc" || name == "생성" || name == "메모리할당";
    }
}
