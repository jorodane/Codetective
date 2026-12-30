using System.Collections.Generic;
using Codetective.Interaction;
using UnityEngine;
using UnityEngine.UI;

namespace Codetective.Gameplay
{
    internal abstract class LabeledDeskItem : MonoBehaviour
    {
        private readonly Dictionary<Color, Material> materials = new Dictionary<Color, Material>();
        public HoldableItem Item { get; protected set; }
        protected Text ink;

        protected Transform Part(string name, Color color, float x, float z, float width, float depth, float y, float height = 0.00024f, bool round = false)
        {
            var part = GameObject.CreatePrimitive(round ? PrimitiveType.Cylinder : PrimitiveType.Cube);
            part.name = name;
            part.transform.SetParent(transform, false);
            part.transform.localPosition = new Vector3(x, y, z);
            part.transform.localScale = new Vector3(width, round ? height / 2 : height, depth);
            var collider = part.GetComponent<Collider>();
            collider.enabled = false;
            ProfileModelUtility.Dispose(collider);
            part.GetComponent<Renderer>().sharedMaterial = Surface(color);
            return part.transform;
        }

        protected Material Surface(Color color)
        {
            if (!materials.TryGetValue(color, out var material))
            {
                material = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
                material.color = color;
                materials.Add(color, material);
            }
            return material;
        }

        protected void AddLabel(ItemCarryController carry, Font font, float width, float face, float z, Color dark, float x = 0, bool reverse = false, float height = 0.02624f)
        {
            var label = (RectTransform)new GameObject("Ink", typeof(RectTransform), typeof(Canvas), typeof(CanvasGroup)).transform;
            label.SetParent(transform, false);
            label.localScale = Vector3.one * 0.00016f;
            label.localRotation = Quaternion.Euler(90, 0, 0);
            // The alternate inspection view turns the object over around its long screen axis.
            if (reverse) label.localRotation = Quaternion.Euler(0, 0, 180) * label.localRotation;
            label.localPosition = new Vector3(x, (reverse ? -1 : 1) * (face + 0.00042f), z);
            label.sizeDelta = new Vector2(width / 0.00016f, height / 0.00016f);
            var canvas = label.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = carry.ViewCamera;
            ink = OverlayWidgets.Label(label, font != null ? font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"),
                Vector2.zero, label.sizeDelta, "", 46);
            ink.color = dark;
            ink.supportRichText = false;
            ink.resizeTextForBestFit = true;
            ink.resizeTextMinSize = 18;
            ink.resizeTextMaxSize = 46;
            ink.alignment = TextAnchor.MiddleCenter;
        }

        protected virtual void OnDestroy()
        {
            foreach (var material in materials.Values) ProfileModelUtility.Dispose(material);
        }
    }
}
