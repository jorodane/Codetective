using System;
using System.Collections.Generic;
using Codetective.Interaction;
using Codetective.Operations;
using UnityEngine;

namespace Codetective.Gameplay
{
    // Hit volumes follow the seated pose, including the common rig used by skinned
    // appearances. They never enable the character prefab's own physics.
    internal sealed class VisitorHandoff
    {
        private readonly List<ItemDropTarget> targets = new List<ItemDropTarget>();
        private readonly Transform cupTemplate;
        private readonly GameObject rig;
        private VisitorDrink drink;
        private bool usingGuestCup;
        private Vector3? cupOrigin;

        public VisitorHandoff(GameObject rig, Transform cupTemplate, Action<HoldableItem> receive, string name)
        {
            this.rig = rig;
            this.cupTemplate = cupTemplate;
            Transform Bone(HumanBodyBones type, string fallback) => ProfileModelUtility.Bone(rig, type, fallback);
            void Segment(Transform from, Transform to, float radius, float offset = 0)
            {
                if (from == null) return;
                Vector3 span = to != null ? to.position - from.position : Vector3.zero;
                var volume = new GameObject("VisitorDrop_" + from.name);
                volume.transform.SetPositionAndRotation(from.position + from.up * offset + span * 0.5f,
                    span.sqrMagnitude > 0.0001f ? Quaternion.FromToRotation(Vector3.up, span) : Quaternion.identity);
                volume.transform.SetParent(from, true);
                var hit = volume.AddComponent<CapsuleCollider>();
                hit.radius = radius;
                hit.height = span.magnitude + radius * 2;
                hit.isTrigger = true;
                var target = volume.AddComponent<ItemDropTarget>();
                target.Caption = name + " · 물건 건네기";
                target.Receive = receive;
                targets.Add(target);
            }

            Transform head = Bone(HumanBodyBones.Head, "Head");
            Transform hips = Bone(HumanBodyBones.Hips, "Hips");
            Segment(hips, Bone(HumanBodyBones.Neck, "Neck"), 0.18f);
            if (hips == null) Segment(rig.transform.Find("Torso"), head, 0.18f);
            Segment(head, null, 0.14f, hips != null ? 0.075f : 0);
            Transform left = Bone(HumanBodyBones.LeftLowerArm, "LeftForeArm");
            Transform right = Bone(HumanBodyBones.RightLowerArm, "RightForeArm");
            Segment(Bone(HumanBodyBones.LeftUpperArm, "LeftArm"), left, 0.075f);
            Segment(Bone(HumanBodyBones.RightUpperArm, "RightArm"), right, 0.075f);
            Segment(left, Bone(HumanBodyBones.LeftHand, "LeftHand"), 0.075f);
            Segment(right, Bone(HumanBodyBones.RightHand, "RightHand"), 0.075f);
            if (targets.Count == 0)
            {
                // A custom static appearance may have no named bones.
                foreach (var renderer in rig.GetComponentsInChildren<Renderer>())
                {
                    if (!renderer.enabled) continue;
                    Segment(renderer.transform, null, 0.18f);
                    var target = targets[targets.Count - 1];
                    target.transform.position = renderer.bounds.center;
                    target.GetComponent<CapsuleCollider>().height = renderer.bounds.size.y;
                }
            }
        }

        public void ReceiveCup(Vector3 origin) => cupOrigin = origin;

        public float Sip => drink?.Sip ?? 0;
        public HandoffGlint Glint => drink?.Glint ?? default;

        public void BeforeMotion() => drink?.RestorePose();

        public void AfterMotion(KernelRuntime runtime, float deltaTime)
        {
            bool active = runtime.CanOfferToGuest;
            foreach (var target in targets)
                if (target != null && target.gameObject.activeSelf != active) target.gameObject.SetActive(active);

            if (drink == null && cupTemplate != null && KernelRuntime.IsCoffeeCup(runtime.GuestCup))
            {
                usingGuestCup = runtime.GuestCup == KernelRuntime.GuestCoffeeId;
                drink = new VisitorDrink(rig, cupTemplate);
                if (cupOrigin.HasValue) drink.Receive(cupOrigin.Value);
                if (usingGuestCup) cupTemplate.gameObject.SetActive(false);
            }
            drink?.Sample(deltaTime, active);
        }

        public void Clear(bool restoreCup)
        {
            foreach (var target in targets)
                if (target != null)
                {
                    target.gameObject.SetActive(false);
                    ProfileModelUtility.Dispose(target.gameObject);
                }
            targets.Clear();
            drink?.Clear();
            if (restoreCup && usingGuestCup && cupTemplate != null) cupTemplate.gameObject.SetActive(true);
        }
    }
}
