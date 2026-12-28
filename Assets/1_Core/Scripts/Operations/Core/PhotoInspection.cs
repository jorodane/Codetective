using System;
using System.Linq;

namespace Codetective.Operations
{
    public enum PhotoOrientation { Either, AsReceived, Flipped }

    // Coordinates always refer to the source image, with its origin at top left.
    [Serializable]
    public struct PhotoRegion
    {
        public float x, y, width, height;
        public PhotoOrientation orientation;
        public bool Valid => x >= 0 && y >= 0 && width > 0 && height > 0 &&
            x + width <= 1.00001f && y + height <= 1.00001f && Enum.IsDefined(typeof(PhotoOrientation), orientation);
        public bool Contains(float u, float v, bool flipped) => Valid && u >= x && u <= x + width && v >= y && v <= y + height &&
            (orientation == PhotoOrientation.Either || flipped == (orientation == PhotoOrientation.Flipped));
        public bool Covers(PhotoRegion other) => Valid && other.Valid &&
            (orientation == PhotoOrientation.Either || orientation == other.orientation) &&
            x <= other.x && y <= other.y && x + width >= other.x + other.width && y + height >= other.y + other.height;
    }

    // Both the terminal and editor preview use this transform. It maps the
    // visible crop to source pixels for drawing, zooming and inspection.
    public sealed class PhotoInspection
    {
        public string Id { get; }
        public string Image { get; }
        public string Title { get; }
        public string Feedback { get; internal set; }
        public bool Flipped { get; private set; }
        public bool Mirrored => receivedMirrored != Flipped;
        public float Zoom { get; private set; } = 1;
        private readonly bool receivedMirrored;
        private float centerX = 0.5f, centerY = 0.5f;

        public PhotoInspection(string id, string image, string title, bool mirrored, string description)
        {
            Id = id; Image = image; Title = title; receivedMirrored = mirrored; Feedback = description;
        }

        public void Flip() => Flipped = !Flipped;
        public void Reset() { Zoom = 1; centerX = centerY = 0.5f; Flipped = false; }
        public (float X, float Y) Source(float x, float y) =>
            (centerX + (Mirrored ? 0.5f - x : x - 0.5f) / Zoom, centerY + (y - 0.5f) / Zoom);

        public void ZoomAt(float factor, float x = 0.5f, float y = 0.5f)
        {
            var before = Source(x, y);
            Zoom = Math.Max(1, Math.Min(6, Zoom * factor));
            var after = Source(x, y);
            Center(centerX + before.X - after.X, centerY + before.Y - after.Y);
        }

        public void Pan(float dx, float dy) => Center(centerX + (Mirrored ? dx : -dx) / Zoom, centerY - dy / Zoom);
        private void Center(float x, float y)
        {
            float half = 0.5f / Zoom;
            centerX = Math.Max(half, Math.Min(1 - half, x));
            centerY = Math.Max(half, Math.Min(1 - half, y));
        }
    }

    public sealed partial class KernelRuntime
    {
        // A view is transient. Observations and the response flags are saved as usual.
        public PhotoInspection ActivePhoto { get; private set; }
        public void ClosePhoto() => ActivePhoto = null;

        internal Datum OpenPhoto(Entity photo)
        {
            CheckEntityAccess(photo);
            string image = PhotoFor(photo.Id);
            if (string.IsNullOrWhiteSpace(image)) throw new CommandException("사진 원본을 아직 입수하지 못했습니다.");
            string title = KnownName(photo.Id);
            CloseRecording();
            ActivePhoto = new PhotoInspection(photo.Id, image, title, photo.PhotoMirrored,
                Format(LastKnownValue(photo.Id, "description")));
            return Datum.Text((Language == CommandLocale.Korean ? "사진 열람 · " : "Photo · ") + title);
        }

        public ExecutionResult InspectPhoto(float x, float y)
        {
            PhotoInspection view = ActivePhoto;
            if (view == null || !(x >= 0 && x <= 1 && y >= 0 && y <= 1)) return ExecutionResult.Error("사진 안을 선택하세요.");
            try
            {
                Entity photo = Entity(view.Id);
                CheckEntityAccess(photo);
                if (PhotoFor(photo.Id) != view.Image) throw new CommandException("사진이 변경되었습니다. 다시 열어 주세요.");
                Operation action = ResolveOperation(photo, "inspectPhoto", Array.Empty<Datum>(), null);
                var point = view.Source(x, y);
                var call = new Invocation { Runtime = this, Target = photo, Arguments = Array.Empty<Datum>() };
                var area = action.CaseBindings?.FirstOrDefault(binding =>
                    binding.photoRegion.Contains(point.X, point.Y, view.Flipped) && binding.Matches(call));
                if (area == null)
                {
                    view.Feedback = Language == CommandLocale.Korean ? "이 부분에서 더 확인할 사항은 없습니다." : "Nothing else stands out here.";
                    return ExecutionResult.Ok(view.Feedback);
                }
                // Looking again can repeat the observation, never its side effects.
                bool seen = !string.IsNullOrEmpty(area.inspectedFlag) && GetTrigger(area.inspectedFlag);
                call.PhotoVariant = area.variantId;
                Datum result = seen ? area.result.Copy() : action.Invoke(call);
                ObjectReferenceText text = result.kind == DataKind.Text ? NarrativeText(result) : null;
                view.Feedback = text?.Text ?? Format(result);
                ExecutionResult answer = ExecutionResult.Ok(view.Feedback, result);
                answer.LinkedContent = text;
                if (!seen)
                {
                    RecordConsoleCommand(TerminalConversationActive ? Conversation : null, view.Title, answer);
                    Revision++;
                    CheckCaseOutcomes();
                    NarrativeUpdated();
                }
                return answer;
            }
            catch (CommandException error) { view.Feedback = error.Message; return ExecutionResult.Error(error.Message); }
        }
    }
}
