using System;
using UnityEngine;

namespace Codetective.Presentation
{
    // Optional visual feedback never owns gameplay state or advances a simulation clock.
    public static class PresentationMotion
    {
        private static float strength = 1;
        public static float Strength
        {
            get => strength;
            set => strength = float.IsNaN(value) ? 1 : Clamp(value);
        }
        public static bool Enabled => Application.isPlaying && strength > 0;
        // Keep the timing functions independent of Unity's frame clock.
        private static float Clamp(float t) => Math.Min(1, Math.Max(0, t));
        public static float Ease(float t)
        {
            t = Clamp(t);
            return t * t * (3 - 2 * t);
        }

        // Minimum-jerk segment with zero velocity and acceleration at each end.
        public static float SmootherStep(float t)
        {
            t = Clamp(t);
            return t * t * t * (10 + t * (-15 + 6 * t));
        }

        public static float Pulse(float t) => 4 * t * (1 - t);
        public static float Advance(float t, float seconds, float delta) =>
            seconds <= 0 || strength <= 0 ? 1 : Clamp(t + Math.Max(0, delta) / seconds);
    }

    // Only active while animating. Retargeting starts at the current sample. Hiding a
    // cached page settles it so re-opening it cannot reveal a half-drawn control.
    [DisallowMultipleComponent]
    public sealed class MotionCue : MonoBehaviour
    {
        private Action<float> sample;
        private float duration, elapsed;
        private bool unscaled;

        public static void Play(Component owner, float seconds, Action<float> draw, bool menu = false)
        {
            var cue = owner.GetComponent<MotionCue>();
            if (!PresentationMotion.Enabled || seconds <= 0 || !owner.gameObject.activeInHierarchy)
            {
                if (cue != null) cue.Finish();
                draw(1);
                return;
            }
            if (cue == null) cue = owner.gameObject.AddComponent<MotionCue>();
            cue.duration = seconds;
            cue.unscaled = menu;
            cue.elapsed = 0;
            cue.sample = draw;
            cue.enabled = true;
            draw(0);
        }

        private void Update()
        {
            if (sample == null) { enabled = false; return; }
            elapsed = PresentationMotion.Advance(elapsed, duration, unscaled ? Time.unscaledDeltaTime : Time.deltaTime);
            if (elapsed >= 1) Finish();
            else sample(elapsed);
        }

        public void Finish()
        {
            var draw = sample;
            sample = null;
            enabled = false;
            draw?.Invoke(1);
        }

        private void OnDisable()
        {
            if (sample != null) Finish();
        }

        // Scale around the element's own pivot. Geometry, anchors and hit rules stay authored.
        public static void Enter(RectTransform rect, float seconds = .16f, float scale = .985f, bool menu = false)
        {
            if (!PresentationMotion.Enabled) return;
            rect.GetComponent<MotionCue>()?.Finish();
            var group = rect.GetComponent<CanvasGroup>();
            if (group == null) group = rect.gameObject.AddComponent<CanvasGroup>();
            float opacity = group.alpha;
            Vector3 rest = rect.localScale;
            Play(rect, seconds, t =>
            {
                if (group == null || rect == null) return;
                float remaining = (1 - PresentationMotion.Ease(t)) * PresentationMotion.Strength;
                group.alpha = opacity * (1 - .68f * remaining);
                if (scale != 1) rect.localScale = rest * (1 + (scale - 1) * remaining);
            }, menu);
        }
    }
}
