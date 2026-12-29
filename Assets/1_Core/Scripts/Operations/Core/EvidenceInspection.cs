using System;
using System.Collections.Generic;
using System.Linq;

namespace Codetective.Operations
{
    public enum EvidenceSide { Front, Right, Back, Left, Top, Bottom }
    public enum EvidenceShape { Auto, Sheet, Ledger, Envelope, Slip, Box, Key, Door, Recorder, Grip, FlatBit, CrossBit, FlatDriver, CrossDriver, Custom }
    public enum FrameStroke { Line, Box, Oval, Text }

    // Editor, preview and curved monitor use the same 720 x 450 drawing surface, Y down.
    [Serializable]
    public sealed class FrameMark
    {
        public FrameStroke kind;
        public int x, y, w, h;
        public bool faint;
        public string text = "", textKey = "";
        internal FrameMark Copy() => (FrameMark)MemberwiseClone();
        internal bool Valid => Enum.IsDefined(typeof(FrameStroke), kind) && InspectionDrawing.Inside(x, y) &&
            InspectionDrawing.Inside((double)x + w, (double)y + h) && (kind == FrameStroke.Line ? w != 0 || h != 0 : w > 0 && h > 0);
    }

    [Serializable]
    public sealed class InspectionPart
    {
        public string id = "", label = "", labelKey = "", note = "", noteKey = "", referenceId = "";
        public int x, y, w, h;
        public bool requiresPresence;
        public bool Contains(float u, float v) => u >= x && u <= x + w && v >= y && v <= y + h;
        internal InspectionPart Copy() => (InspectionPart)MemberwiseClone();
    }

    [Serializable]
    public sealed class InspectionFace
    {
        public EvidenceSide side;
        public string after = "";
        public bool blank;
        public FrameMark[] marks = Array.Empty<FrameMark>();
        public InspectionPart[] parts = Array.Empty<InspectionPart>();
    }

    [Serializable]
    public sealed class EvidenceLayout
    {
        public EvidenceShape shape;
        public InspectionFace[] faces = Array.Empty<InspectionFace>();
        public InspectionFace Face(EvidenceSide side) =>
            faces?.FirstOrDefault(f => f != null && f.side == side && string.IsNullOrEmpty(f.after));

        // Later reports take precedence. A replacement owns both the drawing and all hit regions.
        internal InspectionFace Current(EvidenceSide side, KernelRuntime runtime) =>
            faces.LastOrDefault(f => f.side == side && !string.IsNullOrEmpty(f.after) && runtime.GetTrigger(f.after)) ?? Face(side);

        public static bool Supports(EntitySchema schema) => schema != null &&
            (schema.Kind == DataKind.Item || schema.Kind == DataKind.Document && !schema.Lineage().Any(s => s.Id == "Recording"));

        internal EvidenceLayout CopyAndValidate(string id, bool paper, Func<string, Entity> resolve)
        {
            var sides = new HashSet<(EvidenceSide, string)>();
            var keys = new HashSet<string>(StringComparer.Ordinal);
            if (!Enum.IsDefined(typeof(EvidenceShape), shape)) throw new CommandException("조사 도면 형식을 확인하세요. " + id);
            var copy = new EvidenceLayout { shape = shape, faces = new InspectionFace[faces?.Length ?? 0] };
            for (int i = 0; i < copy.faces.Length; i++)
            {
                var f = faces[i];
                if (f == null || !Enum.IsDefined(typeof(EvidenceSide), f.side) || !sides.Add((f.side, f.after ?? "")) ||
                    paper && f.side != EvidenceSide.Front && f.side != EvidenceSide.Back)
                    throw new CommandException("중복되거나 지원하지 않는 조사 방향입니다. " + id);
                var parts = f.parts ?? Array.Empty<InspectionPart>();
                var marks = f.marks ?? Array.Empty<FrameMark>();
                if (marks.Any(mark => mark == null || !mark.Valid))
                    throw new CommandException("조사 도면의 선과 영역을 확인하세요. " + id);
                foreach (var p in parts)
                {
                    if (p == null || string.IsNullOrWhiteSpace(p.id) || !keys.Add(p.id) ||
                        p.w <= 0 || p.h <= 0 || !InspectionDrawing.Inside(p.x, p.y) ||
                        !InspectionDrawing.Inside((double)p.x + p.w, (double)p.y + p.h))
                        throw new CommandException("조사 부위의 식별자와 영역을 확인하세요. " + id);
                    if (!string.IsNullOrEmpty(p.referenceId) && resolve(p.referenceId) == null)
                        throw new CommandException("조사 부위에 연결한 자료가 없습니다. " + id + " / " + p.referenceId);
                }
                copy.faces[i] = new InspectionFace { side = f.side, after = f.after, blank = f.blank,
                    parts = parts.Select(p => p.Copy()).ToArray(), marks = marks.Select(m => m.Copy()).ToArray() };
            }
            return copy;
        }
    }

    // Six absolute elevations avoid accumulated rotation or ambiguous roof/floor orientation.
    public sealed class EvidenceInspection
    {
        private readonly EvidenceLayout layout;
        private readonly KernelRuntime runtime;
        private EvidenceSide horizontal;
        private InspectionFace face;
        internal string ReportingAgent;
        public string State => face?.after ?? "";
        private InspectionPart[] parts;
        public string Id { get; }
        public string Title { get; }
        public bool Paper { get; }
        public EvidenceSide Side { get; private set; }
        public IReadOnlyList<FrameMark> Drawing { get; private set; }
        public string Selected { get; internal set; }
        public string Feedback { get; internal set; }
        public string ReferenceId { get; internal set; }
        public string SelectionLabel => Label(Selected);
        public string Label(string id)
        {
            var p = parts.FirstOrDefault(part => part.id == id);
            return p == null ? "" : runtime.Text(p.labelKey, p.label);
        }

        internal EvidenceInspection(KernelRuntime runtime, Entity owner, EvidenceLayout layout)
        {
            this.runtime = runtime;
            this.layout = layout;
            Id = owner.Id;
            Paper = owner.Kind == DataKind.Document;
            Title = runtime.KnownName(Id);
            Show(EvidenceSide.Front);
        }

        public bool Show(EvidenceSide side)
        {
            if (!Enum.IsDefined(typeof(EvidenceSide), side) || Paper && side != EvidenceSide.Front && side != EvidenceSide.Back) return false;
            Side = side;
            if ((int)side < 4) horizontal = side;
            Selected = ReferenceId = Feedback = "";
            face = layout.Current(side, runtime);
            parts = face?.parts ?? Array.Empty<InspectionPart>();
            Drawing = InspectionDrawing.Create(layout, Paper, side, Title, runtime.Text, face);
            if (Paper && side == EvidenceSide.Back && face == null && layout.shape != EvidenceShape.Custom)
                Feedback = runtime.Language == CommandLocale.Korean ? "뒷면에는 별도 표기가 없습니다." : "No markings on the back.";
            var shape = InspectionDrawing.Shape(layout, Paper);
            if (side == EvidenceSide.Front && face?.blank != true && parts.Length == 0 && shape != EvidenceShape.Custom)
            {
                Datum description = runtime.LastKnownValue(Id, "description");
                if (description.kind == DataKind.Text) Feedback = runtime.Format(description);
                bool sheet = shape == EvidenceShape.Sheet;
                if (sheet || shape == EvidenceShape.Box)
                    parts = new[] { new InspectionPart { id = "body", label = Title, note = Feedback, referenceId = Id,
                        x = sheet ? 218 : 180, y = sheet ? 26 : 90, w = sheet ? 284 : 360, h = sheet ? 398 : 270 } };
            }
            return true;
        }

        internal void RefreshFace()
        {
            if (layout.Current(Side, runtime) != face) Show(Side);
        }

        public void Turn(int step)
        {
            if (step == 0) return;
            if (Paper) Show(Side == EvidenceSide.Front ? EvidenceSide.Back : EvidenceSide.Front);
            else Show((EvidenceSide)(((int)horizontal + Math.Sign(step) + 4) % 4));
        }

        public void Tilt(bool up)
        {
            if (Paper) return;
            var next = up ? EvidenceSide.Top : EvidenceSide.Bottom;
            Show(Side == next ? horizontal : next);
        }

        // The smallest region wins when a screw lies on a larger panel.
        internal InspectionPart Hit(float x, float y)
        {
            InspectionPart best = null;
            foreach (var p in parts)
                if (p.Contains(x, y) && (best == null || p.w * p.h < best.w * best.h)) best = p;
            return best;
        }

        public string PartAt(float x, float y) => Hit(x, y)?.id;
        public bool Bounds(string id, out int x, out int y, out int w, out int h)
        {
            var p = parts.FirstOrDefault(part => part.id == id);
            x = p?.x ?? 0; y = p?.y ?? 0; w = p?.w ?? 0; h = p?.h ?? 0;
            return p != null;
        }
    }

    public sealed partial class KernelRuntime
    {
        private readonly Dictionary<string, EvidenceLayout> inspections = new Dictionary<string, EvidenceLayout>(StringComparer.Ordinal);
        public EvidenceInspection ActiveInspection { get; private set; }
        public void CloseInspection() => ActiveInspection = null;

        public void RegisterInspection(string id, EvidenceLayout layout)
        {
            Entity owner = Entity(id);
            if (!EvidenceLayout.Supports(owner?.Schema) || layout == null || inspections.ContainsKey(id))
                throw new CommandException("조사할 물건 또는 서류를 확인하세요. " + id);
            inspections.Add(id, layout.CopyAndValidate(id, owner.Kind == DataKind.Document, Entity));
        }

        public bool HasInspectionPart(string id, string key) => inspections.TryGetValue(id, out var layout) &&
            layout.faces.Any(face => face.parts.Any(p => p.id == key));

        private bool HasOriginal(Entity owner) => EvidenceLayout.Supports(owner?.Schema) && !IsIdentityOnly(owner.Id) && IsPlayerVisible(owner);

        public bool CanExamine(string id)
        {
            if (string.IsNullOrEmpty(id) || IsDayEnded) return false;
            var owner = Entity(id);
            return EvidenceLayout.Supports(owner?.Schema) && owner.EffectiveOperations.Any(o => o.IsExamination &&
                OperationDenial(owner, o, null) == null);
        }

        internal Datum OpenInspection(Entity owner)
        {
            if (!HasOriginal(owner)) throw new CommandException("조사할 원본을 먼저 확보하세요.");
            CloseRecording();
            ClosePhoto();
            inspections.TryGetValue(owner.Id, out var layout);
            ActiveInspection = new EvidenceInspection(this, owner, layout ?? new EvidenceLayout());
            return Datum.Text((Language == CommandLocale.Korean ? "자료 조사 · " : "Examine · ") + ActiveInspection.Title);
        }

        // Photo regions and drawn parts share the same one-shot graph effects and saved report flag.
        private ExecutionResult InspectResponse(Operation action, Invocation call, ActionResponseDefinition area, string caption)
        {
            bool seen = !string.IsNullOrEmpty(area.inspectedFlag) && GetTrigger(area.inspectedFlag);
            call.InspectionVariant = area.variantId;
            Datum result = seen ? area.result.Copy() : action.Invoke(call);
            ObjectReferenceText text = result.kind == DataKind.Text ? NarrativeText(result) : null;
            ExecutionResult answer = ExecutionResult.Ok(text?.Text ?? Format(result), result);
            answer.LinkedContent = text;
            if (!seen)
            {
                RecordConsoleCommand(TerminalConversationActive ? Conversation : null, caption, answer);
                Revision++;
                CheckCaseOutcomes();
                NarrativeUpdated();
            }
            return answer;
        }

        public ExecutionResult InspectPart(float x, float y)
        {
            var view = ActiveInspection;
            if (view == null || !InspectionDrawing.Inside(x, y)) return ExecutionResult.Error("도면 안을 선택하세요.");
            view.Selected = view.ReferenceId = "";
            try
            {
                var owner = Entity(view.Id);
                if (!CanExamine(view.Id)) throw new CommandException("현재 조사할 수 없는 자료입니다.");
                var part = view.Hit(x, y);
                bool ko = Language == CommandLocale.Korean;
                if (part == null)
                {
                    view.Feedback = ko ? "이 부분에는 더 확인할 사항이 없습니다." : "Nothing else stands out here.";
                    return ExecutionResult.Ok(view.Feedback);
                }
                view.Selected = part.id;
                if (part.requiresPresence && placements.TryGetValue(owner.Id, out var site) &&
                    !Threads.Any(t => t.State == AgentState.Ready && !t.Travelling &&
                        (site.carrier == t.Id || string.IsNullOrEmpty(site.carrier) && IsMapped(site.placeId) &&
                            site.placeId == t.PlaceId && Present(site))))
                    throw new CommandException(ko ? "이 부위를 조작하려면 대기 중인 Thread가 현장에 있어야 합니다." :
                        "A ready Thread must be on site to handle this part.");
                var action = ResolveOperation(owner, "examine", Array.Empty<Datum>(), null);
                var call = new Invocation { Runtime = this, Target = owner, Arguments = Array.Empty<Datum>() };
                var binding = action.CaseBindings?.FirstOrDefault(b => b.partId == part.id && b.Matches(call));
                ExecutionResult result;
                if (binding != null)
                    result = InspectResponse(action, call, binding, view.Title + " / " + view.SelectionLabel);
                else
                {
                    string note = Text(part.noteKey, part.note);
                    if (string.IsNullOrEmpty(note)) note = ko ? "추가로 판독할 내용이 없습니다." : "No further details.";
                    result = ExecutionResult.Ok(note);
                }
                view.Feedback = result.Message;
                // A reference is a shortcut, never an implicit grant of evidence.
                if (!string.IsNullOrEmpty(part.referenceId) && CanLinkObject(part.referenceId)) view.ReferenceId = part.referenceId;
                return result;
            }
            catch (CommandException error) { view.Feedback = error.Message; return ExecutionResult.Error(error.Message); }
        }
    }
}
