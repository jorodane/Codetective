using System.Collections.Generic;

namespace Codetective.Terminal
{
    /// <summary>Review of an already submitted final. No story effects or clock ticks.</summary>
    public sealed class ReportReviewTiming
    {
        public enum Display { WaitingForReader, Start, Continue, Complete }
        public const float Step = .35f;
        public static float VerdictAt(bool returned) => returned ? 2.45f : 1.4f;
        public static int ChecksAt(float seconds) =>
            seconds < Step ? 0 : seconds < Step * 2 ? 1 : seconds < Step * 3 ? 2 : 3;

        private readonly HashSet<string> seen = new HashSet<string>();
        public string Playing { get; private set; }

        // The inbox also refreshes behind other screens. Merely receiving a
        // letter must neither spend its reveal nor display its answer.
        public Display Show(string id, bool watching, bool animate)
        {
            if (string.IsNullOrEmpty(id)) return Display.Complete;
            if (Playing == id && animate) return Display.Continue;
            Playing = null;
            if (seen.Contains(id)) return Display.Complete;
            if (!watching) return Display.WaitingForReader;
            seen.Add(id);
            if (!animate) return Display.Complete;
            Playing = id;
            return Display.Start;
        }

        public void Finish() => Playing = null;
    }
}
