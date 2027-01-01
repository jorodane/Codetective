using Codetective.Presentation;
using UnityEngine;

namespace Codetective.Gameplay
{
    // Sample the grip's clock instead of starting a second timer on mouse-up.
    internal readonly struct HandoffGlint
    {
        public Vector3 Point { get; }
        public float Phase { get; }

        public HandoffGlint(Transform prop, Vector3 top, float secondsSinceContact)
        {
            const float seconds = .32f;
            this = default;
            if (secondsSinceContact <= 0 || secondsSinceContact >= seconds || prop == null) return;
            Point = prop.position + prop.rotation * top;
            Phase = secondsSinceContact / seconds;
        }
    }

    // The unparented handoff copy keeps the same dimensions as the desk item.
    // The hands take the load together. After contact, only the arms move it.
    internal sealed class VisitorGift
    {
        // Metres and seconds, calibrated against the common 18 cm hand.
        private const float TrayOffset = .086f;
        private readonly Vector3 start, underside;
        private readonly bool longAxisZ;
        private readonly Quaternion startRotation, alongHand;
        private readonly float length, width, thickness, palmDepth, duration;
        private float elapsed;
        private bool aimed, reverse;
        private Vector3 destination, clearance;
        private Quaternion approach, braceRotation;
        private Vector3 bracePoint;

        public Transform Model { get; }
        public HandoffGlint Glint => new HandoffGlint(Model, underside + Vector3.up * thickness, elapsed - duration);
        public bool Pinch { get; }
        public bool Wide { get; }
        public float Inspect { get; private set; }
        public float Wrap => !Pinch && !Wide && length < .138f ? 1 : 0;
        public float Reach { get; private set; }
        public float Brace { get; private set; }
        public float Close { get; private set; }
        public float Draw { get; private set; }
        public float Height { get; private set; }

        public VisitorGift(Transform model, Vector3 origin, float palmDepth)
        {
            Model = model;
            this.palmDepth = palmDepth;
            start = origin;
            startRotation = model.rotation;
            // Read the placement axes once, before rotating any off-centre pivots.
            model.rotation = Quaternion.identity;
            Bounds bounds = default;
            foreach (var part in model.GetComponentsInChildren<MeshRenderer>())
            {
                if (bounds.size == Vector3.zero) bounds = part.bounds;
                else bounds.Encapsulate(part.bounds);
            }
            model.rotation = startRotation;
            underside = bounds.size == Vector3.zero ? Vector3.zero :
                new Vector3(bounds.center.x, bounds.min.y, bounds.center.z) - model.position;
            // Classify the physical copy, including custom models, independently of its story ID.
            length = Mathf.Max(bounds.size.x, bounds.size.z);
            width = Mathf.Min(bounds.size.x, bounds.size.z);
            thickness = bounds.size.y;
            Pinch = thickness <= .006f && width >= .045f;
            Wide = width >= .105f && thickness >= .032f;
            longAxisZ = bounds.size.z > bounds.size.x;
            alongHand = Quaternion.Euler(0, bounds.size.x > bounds.size.z ? 90 : 180, 0);
            duration = Wide ? .86f : Pinch ? .62f : .72f;
        }

        public void Advance(float delta, float cup)
        {
            elapsed += Mathf.Max(0, delta);
            float since = elapsed - duration;
            float Ramp(float startTime, float seconds) => PresentationMotion.SmootherStep((since - startTime) / seconds);

            // Time zero is contact. Delay the grip and load response relative
            // to the reach, keeping the same timing at any frame rate.
            Inspect = Ramp(-.55f, .52f) * (1 - Ramp(.60f, .64f));
            Reach = PresentationMotion.SmootherStep(elapsed / (duration - .12f));
            Brace = Wide ? 1 - cup : 0;
            Close = Ramp(-.06f, .19f);
            float take = Ramp(-.04f, .20f) * (1 - Ramp(.16f, .33f));
            float lift = Ramp(.12f, .52f);
            Draw = Ramp(.18f, Wide ? .94f : .72f);
            float rest = Ramp(1.08f, .78f);
            Height = -(Wide ? .031f : Pinch ? .005f : .015f) * take +
                (Wide ? .026f : .048f) * lift - (Wide ? .077f : .106f) * rest;
        }

        public Vector3 Thumb
        {
            get
            {
                // Close the thumb over the edge of a card, or against the side
                // of a packet. Larger hands need a little more aperture.
                float pad = Mathf.Clamp((palmDepth - .025f) * 800, -1.5f, 3);
                if (Pinch) return new Vector3(25, -18, 10.8f + pad + thickness * 600 - 16 * Close);
                Vector3 side = Wide ? new Vector3(0, 0, -16) : new Vector3(21, -10, -6);
                float spread = (Wide ? 18 : 9) * (1 - Close) + 5 * PresentationMotion.Pulse(Brace);
                return Vector3.Lerp(side, new Vector3(14, -10, -2), Brace) + Vector3.up * spread;
            }
        }

        // Plan the incoming path in the visitor's frame. Using a palm while
        // it is still turning over would flip the item in mid-air.
        public void Aim(Transform hips, Transform shoulder, Vector3 center, Quaternion tray)
        {
            if (aimed) return;
            aimed = true;
            if (Brace > 0)
            {
                approach = longAxisZ ? tray * Quaternion.Euler(0, 90, 0) : tray;
                destination = center + tray * new Vector3(0, .030f, TrayOffset);
            }
            else
            {
                // Route a one-handed delivery around an occupied right hand.
                clearance = -hips.right * .105f;
                Vector3 forward = (hips.forward + hips.right * .24f + hips.up * .06f).normalized;
                Quaternion palm = Quaternion.LookRotation(forward, hips.up) * Quaternion.Euler(0, 0, Pinch ? -61 : -19);
                float front = Mathf.Max(.447f, Vector3.Dot(shoulder.position - hips.position, hips.forward) + .37f);
                destination = hips.position + hips.rotation * new Vector3(-.272f, .215f, front) +
                    palm * new Vector3(0, palmDepth, Pinch ? .1f + length * .5f : .06f);
                approach = palm * alongHand;
            }
            // A box can be received from either side. Avoid a needless half turn.
            reverse = Wide && Vector3.Dot(startRotation * Vector3.forward, approach * Vector3.forward) < 0;
            if (reverse) approach *= Quaternion.Euler(0, 180, 0);
            destination -= approach * underside;
        }

        public void Place(Transform hand, Transform helper)
        {
            if (Model == null) return;
            float depth = Mathf.Max(palmDepth, Wide ? .025f : .0245f);
            float along = Mathf.Clamp(length * .5f - .012f, .04f, .09f);
            float across = width * .5f - (Wide ? .038f : .022f);
            if (Pinch)
            {
                along = .100f + length * .5f;
                across = .010f - width * .5f;
                depth = Mathf.Clamp(palmDepth - .0005f, .0238f, .027f);
            }
            Vector3 basePoint = hand.position - hand.right * along - hand.up * depth - hand.forward * across;
            Quaternion facing = Quaternion.LookRotation(-hand.right, -hand.up) * alongHand;
            if (Brace >= 1 && helper != null)
            {
                Vector3 forward = (helper.right - hand.right).normalized;
                Vector3 up = (helper.up - hand.up).normalized;
                float support = .0297f + Mathf.Clamp(palmDepth - .025f, -.002f, .0025f);
                basePoint = (hand.position + helper.position) * .5f + forward * TrayOffset + up * support;
                Quaternion flat = Quaternion.LookRotation(forward, up);
                if (longAxisZ) flat *= Quaternion.Euler(0, 90, 0);
                facing = flat;
                // Preserve the last supported pose in the carrying hand. If
                // the other arm reaches for coffee it no longer steers the box.
                Quaternion inverse = Quaternion.Inverse(hand.rotation);
                braceRotation = inverse * facing;
                bracePoint = inverse * (basePoint - hand.position);
            }
            else if (Brace > 0 && bracePoint.sqrMagnitude > 0)
            {
                basePoint = Vector3.Lerp(basePoint, hand.position + hand.rotation * bracePoint, Brace);
                facing = Quaternion.Slerp(facing, hand.rotation * braceRotation, Brace);
                basePoint -= hand.up * (.010f * PresentationMotion.Pulse(Brace));
            }
            if (reverse) facing *= Quaternion.Euler(0, 180, 0);
            Vector3 held = basePoint - facing * underside;
            if (elapsed >= duration)
            {
                Model.SetPositionAndRotation(held, facing);
                return;
            }

            float t = PresentationMotion.SmootherStep(elapsed / duration);
            // Approach above the open palm. The prop should already be level
            // before its underside meets the fingers.
            float arc = PresentationMotion.Pulse(t);
            float align = aimed ? PresentationMotion.SmootherStep((elapsed / duration - .48f) / .36f) : 1;
            Vector3 landing = Vector3.Lerp(destination, held, align);
            float travel = Wide ? PresentationMotion.SmootherStep(elapsed / (duration * .87f)) : t;
            Vector3 offset = (Vector3.up * (Wide ? .108f : .074f) + clearance * (1 - t)) * arc;
            float rotate = PresentationMotion.SmootherStep(elapsed / (duration * .82f));
            Quaternion turn = aimed ? Quaternion.Slerp(startRotation, approach, rotate) : startRotation;
            Model.SetPositionAndRotation(Vector3.Lerp(start, landing, travel) + offset,
                Quaternion.Slerp(turn, facing, aimed ? align : t));
        }
    }
}
