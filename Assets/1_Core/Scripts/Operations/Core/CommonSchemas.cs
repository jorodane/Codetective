using System;
using System.Linq;

namespace Codetective.Operations
{
    public static partial class BuiltinSchemas
    {
        private static void PopulateCommon(SchemaRegistry r)
        {
            void Field(string type, string code, string name, DataKind kind, string reference = "", Datum value = null)
                => r.Require(type).Variables.Add(new VariableDefinition { Code = code, Label = name, Kind = kind, SchemaId = reference,
                    DefaultValue = value ?? Datum.Empty, Names = Ko(name) });
            Operation Action(string type, string code, string name, params Parameter[] parameters)
            {
                var operation = new Operation { Code = code, Label = name, Names = Ko(name), Parameters = parameters,
                    Minutes = 1, DispatchToThread = true, ReturnKind = DataKind.Any, Invoke = c => c.Runtime.StandardAction(c, code) };
                if (code == "look") operation.RepeatContent = c => c.Runtime.SurveyContent(c.Target);
                operation.Access.TargetCondition = (world, target) => code == "look" || code == "enter" && parameters.Length == 0 ||
                    target.EffectiveOperations.Any(o => o.Key == operation.Key && !ReferenceEquals(o, operation));
                r.Require(type).Operations.Add(operation);
                return operation;
            }
            void Interview(string code, string name, params Parameter[] parameters) =>
                Action("Person", code, name, parameters).Contact = ContactAction.Reply;
            Parameter P(string name, string type) => DataTypes.Parameter(name, type);
            Field("Physical", "portrait", "대표사진", DataKind.Photo, "Photo");
            Field("Physical", "history", "기록", DataKind.Array, "Event[]", Datum.List());
            Field("Physical", "relations", "관계대상", DataKind.Dictionary, "Dict<Physical,Relationship[]>", Datum.Dict());
            Action("Physical", "look", "살펴보기");
            Field("Keyword", "topic", "소재", DataKind.Entity, "Concept");
            Field("Keyword", "relations", "관계대상", DataKind.Dictionary, "Dict<Physical,Relationship[]>", Datum.Dict());
            foreach (string part in new[] { "year", "month", "day", "hour", "minute" })
                Field("Time", part, part == "year" ? "년" : part == "month" ? "월" : part == "day" ? "일" : part == "hour" ? "시" : "분", DataKind.Number);
            Field("Photo", "image", "이미지", DataKind.Text); Field("Photo", "time", "시간", DataKind.Time, "Time");
            r.Require("Photo").Operations.Add(new Operation { Code = "inspectPhoto", Label = "사진 열람", Names = Ko("살펴보기"),
                Aliases = new[] { "보기", "읽기", "view", "read" }, ReturnKind = DataKind.Any,
                Invoke = call => call.Runtime.OpenPhoto(call.Target) });
            Field("Relationship", "category", "구분", DataKind.Text);
            Field("Place", "items", "물품목록", DataKind.Array, "Item[]", Datum.List());
            Field("Place", "people", "인물목록", DataKind.Array, "Person[]", Datum.List());
            Field("Place", "connection", "연결된장소", DataKind.Array, "Place[]", Datum.List());
            Action("Place", "enter", "진입하기"); Action("Place", "enter", "진입하기", P("password", "Text")); Action("Place", "enter", "진입하기", P("key", "Physical"));
            Action("Place", "open", "열기", P("key", "Item"));
            Action("Place", "evacuate", "이송하기");
            Action("Place", "halt", "중단하기");
            Action("Place", "secure", "확보하기");
            Action("Place", "requestFire", "사격요청", P("target", "Person"));
            void ProgramRun(string label, params Parameter[] inputs)
            {
                r.Require("Program").Operations.Add(new Operation { Code = "run", Label = label, Names = Ko("실행"),
                    Parameters = inputs, ReturnKind = DataKind.Any, Minutes = 3,
                    Access = new AccessRule { TargetCondition = (world, target) => target.EffectiveOperations.Any(o =>
                        o.IsProgramRun && o.Parameters.Length == inputs.Length && o.CaseBindings != null) } });
            }
            ProgramRun("자료실 파일 분석", P("file", "DigitalFile"));
            ProgramRun("자료실 파일 대조", P("file", "DigitalFile"), P("reference", "DigitalFile"));
            Action("Document", "compare", "대조하기", P("other", "Document"));
            Action("Document", "read", "읽기");
            Action("Document", "look", "살펴보기");
            Action("Document", "send", "전송하기");
            foreach (string type in new[] { "Item", "Document" })
                r.Require(type).Operations.Add(new Operation { Code = "examine", Label = "자료의 각 면과 부위 조사",
                    Names = Ko("조사하기"), Aliases = new[] { "조사" }, ReturnKind = DataKind.Any,
                    Invoke = call => call.Runtime.OpenInspection(call.Target) });
            r.Require("Recording").Operations.Add(new Operation { Code = "play", Label = "녹취 확인", Names = Ko("재생하기"),
                Aliases = new[] { "재생", "녹취확인", "확인하기", "듣기", "review", "view" }, ReturnKind = DataKind.Text,
                Invoke = call => call.Runtime.OpenRecording(call.Target) });
            Field("Event", "subjects", "관련대상", DataKind.Dictionary, "Dict<Physical,Relationship[]>", Datum.Dict());
            Field("Event", "photo", "현장사진", DataKind.Photo, "Photo"); Field("Event", "time", "발생시각", DataKind.Time, "Time");
            Field("Event", "place", "발생장소", DataKind.Place, "Place"); Field("Event", "content", "내용", DataKind.Text); Field("Event", "note", "비고", DataKind.Text);
            Field("Event", "subevents", "세부사건", DataKind.Array, "Event[]", Datum.List());
            Field("Statement", "speaker", "화자", DataKind.Person, "Person");
            Field("Statement", "topic", "소재", DataKind.Entity, "Concept");
            Field("Statement", "time", "진술시각", DataKind.Time, "Time");
            Field("Statement", "content", "내용", DataKind.Text);
            Field("Statement", "subjects", "관련대상", DataKind.Array, "Physical[]", Datum.List());
            Field("Item", "owner", "소유자", DataKind.Person, "Person");
            Action("Item", "open", "열기", P("key", "Item"));
            Action("Item", "disassemble", "분해"); Action("Item", "disassemble", "분해하기", P("tool", "Tool"));
            Action("Item", "combine", "조합하기", P("other", "Physical")); Action("Item", "combine", "조합하기", P("other", "Physical"), P("tool", "Tool"));
            Action("Tool", "use", "사용하기"); Action("Tool", "use", "사용하기", P("target", "Physical")); Action("Tool", "use", "사용하기", P("targets", "Physical[]"));
            Field("Person", "gender", "성별", DataKind.Text); Field("Person", "age", "연령", DataKind.Number);
            Field("Person", "occupation", "직업", DataKind.Text); Field("Person", "inventory", "소지품", DataKind.Array, "Item[]", Datum.List());
            r.Require("Person").Variables.Add(new VariableDefinition { Code = "voice", Label = "목소리 특징",
                Kind = DataKind.Text, Names = Ko("목소리특징") });
            Field("Person", "topics", "질문소재", DataKind.Array, "Keyword[]", Datum.List());
            Action("Person", "talk", "대화하기").Contact = ContactAction.Call;
            Interview("ask", "질문하기", P("topic", "Keyword"));
            Interview("ask", "질문하기", P("person", "Person"));
            Interview("ask", "질문하기", P("event", "Event"));
            Interview("present", "제시하기", P("document", "Document"));
            Interview("present", "제시하기", P("photo", "Photo"));
            Action("Person", "detain", "체포하기");
            Interview("present", "제시하기", P("evidence", "Physical"));
            Interview("askEvent", "사건질문", P("event", "Event"));
            Action("Person", "checkRelationship", "관계확인", P("other", "Physical")); Action("Person", "checkRelationship", "관계확인", P("first", "Physical"), P("second", "Physical"));
            Action("Person", "alibi", "알리바이", P("time", "Time")); Action("Person", "alibi", "알리바이", P("time", "Time"), P("witness", "Person"));
            Field("Organization", "representative", "대표자", DataKind.Person, "Person");
            Field("Organization", "members", "구성원", DataKind.Dictionary, "Dict<Person,Text>", Datum.Dict());
            Field("Organization", "places", "장소목록", DataKind.Dictionary, "Dict<Place,Text>", Datum.Dict());
            foreach (var pair in new[] { ("Entity", DataViewerKind.Generic), ("Concept", DataViewerKind.Concept), ("Physical", DataViewerKind.Item),
                ("Person", DataViewerKind.Person), ("Place", DataViewerKind.Place), ("Item", DataViewerKind.Item), ("Tool", DataViewerKind.Tool),
                ("Event", DataViewerKind.Event), ("Statement", DataViewerKind.Statement), ("Photo", DataViewerKind.Photo), ("Keyword", DataViewerKind.Keyword),
                ("Organization", DataViewerKind.Organization), ("Time", DataViewerKind.Time), ("Relationship", DataViewerKind.Relationship) })
                r.Require(pair.Item1).Viewer = new DataViewerDefinition { kind = pair.Item2 };
            r.Require("Thread").Operations.Add(new Operation { Code = "move", Names = Ko("이동"), Parameters = new[] { P("place", "Place") },
                ReturnKind = DataKind.Task, Aliases = new[] { "이동하기" }, Invoke = c => c.Runtime.MoveThread(c.Target.Id, c.Arguments[0].id),
                RepeatRedirect = c => c.Runtime.IsMapped(c.Arguments[0].id) ? default : c.Runtime.DescribeDispatch(c, "enter") });
            foreach (bool take in new[] { true, false })
                r.Require("Thread").Operations.Add(new Operation { Code = take ? "pickUp" : "drop",
                    Names = Ko(take ? "줍기" : "내려놓기"), Parameters = new[] { P("item", "Item") },
                    Access = new AccessRule { TargetCondition = (world, thread) => world.HasFieldItems(thread.Id, take) },
                    // This is a direct order to the named Thread. Physical dispatch binds that holder.
                    Minutes = 0.5, ReturnKind = DataKind.Text, Invoke = c => c.Runtime.HandleFieldItem(c, take) });
            r.Require("Thread").Operations.Add(new Operation { Code = "ask", Names = Ko("질문하기"), Parameters = new[] { P("person", "Person"), P("topic", "Keyword") },
                ReturnKind = DataKind.Task, Invoke = c => c.Runtime.DispatchAction(c.Target.Id, c.Runtime.Entity(c.Arguments[0].id), "ask", c.Arguments[1]),
                RepeatRedirect = c => c.Runtime.DescribeDispatch(c, "ask") });
        }
    }
    public sealed partial class KernelRuntime
    {
        internal string SurveyContent(Entity target)
        {
            var content = new CommandFingerprint();
            AddObjectState(content, target);
            return content.Finish();
        }

        internal Datum StandardAction(Invocation call, string action)
        {
            if (action == "look")
            {
                foreach (VariableDefinition field in call.Target.Variables.Where(f => VariableDenial(call.Target, f, null) == null))
                    Observe(new ObservationDefinition { subjectId = call.Target.Id, field = field.Code, useCurrentField = true, sourceId = call.AgentId ?? "", source = call.AgentId ?? "현장 조사" });
                foreach (Entity child in call.Target.Children.Values) Discover(child.Id, call.AgentId);
                ObserveChildren(call.Target, call.AgentId ?? "현장 조사");
                return Reference(call.Target);
            }
            if (action == "enter")
            {
                // Password/key variants require an authored implementation; never silently bypass a lock.
                if (call.Arguments.Length > 0) throw new CommandException("이 장소의 진입 조건/결과를 설정해야 합니다.");
                ThreadAgent agent = Agent(call.AgentId);
                if (agent != null) agent.Location = call.Target.Id;
                RecordIncident(call.Target.Id, "Thread 진입: " + (call.AgentId ?? "현장 조사"));
                return Datum.Empty;
            }
            throw new CommandException("대상의 행동 결과를 작성해야 합니다: " + action);
        }
    }
}
