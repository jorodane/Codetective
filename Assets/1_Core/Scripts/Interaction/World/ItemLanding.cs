using System.Collections.Generic;
using Codetective.Presentation;
using UnityEngine;

namespace Codetective.Interaction
{
    // Placement, contacts, drawer slots and saves resolve immediately. Only
    // render branches move. A second pickup always measures the settled model.
    internal static class ItemLanding
    {
        private readonly struct Part
        {
            private readonly Transform node;
            private readonly Vector3 position, offset;
            private readonly Quaternion rotation, turn;
            public Part(Transform t, Transform item, Vector3 start, Quaternion facing)
            {
                node = t;
                position = t.localPosition;
                rotation = t.localRotation;
                Quaternion change = facing * Quaternion.Inverse(item.rotation);
                offset = t.parent.InverseTransformPoint(start + change * (t.position - item.position));
                turn = Quaternion.Inverse(t.parent.rotation) * change * t.rotation;
            }

            public void Apply(float t, float height)
            {
                if (node == null) return;
                node.localPosition = t >= 1 ? position : Vector3.Lerp(offset, position, t);
                if (height != 0) node.position += Vector3.up * height;
                node.localRotation = t >= 1 ? rotation : Quaternion.Slerp(turn, rotation, t);
            }
        }

        internal static void Play(HoldableItem item, Vector3 start, Quaternion facing, bool returning)
        {
            if (!PresentationMotion.Enabled || !item.isActiveAndEnabled) return;
            item.GetComponent<MotionCue>()?.Finish();
            var parts = new List<Part>();
            void Collect(Transform parent)
            {
                foreach (Transform child in parent)
                {
                    if (!child.gameObject.activeSelf) continue;
                    if (child.GetComponentInChildren<Collider>(true) != null) Collect(child);
                    else if (child.GetComponentInChildren<Renderer>() != null || child.GetComponent<Canvas>() != null)
                        parts.Add(new Part(child, item.transform, start, facing));
                }
            }
            Collect(item.transform);
            if (parts.Count == 0) return;
            float height = returning ? .036f : .009f;
            MotionCue.Play(item, returning ? .235f : .135f, t =>
            {
                float power = PresentationMotion.Strength;
                float approach = 1 - power * (1 - PresentationMotion.Ease(t / .84f));
                float arc = height * PresentationMotion.Pulse(t) * (1 - PresentationMotion.Ease(t / .86f)) * power;
                float settle = .0018f * PresentationMotion.Pulse(Mathf.Clamp01((t - .8f) / .2f)) * power;
                foreach (var part in parts) part.Apply(approach, t >= 1 ? 0 : arc + settle);
            });
        }
    }
}
