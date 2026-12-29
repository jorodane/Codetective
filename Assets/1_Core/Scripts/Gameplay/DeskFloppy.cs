using System.Collections.Generic;
using Codetective.Interaction;
using Codetective.Operations;
using UnityEngine;
using UnityEngine.UI;

namespace Codetective.Gameplay
{
    // Desk and terminal share one media ID. The drive owns a mounted disk, the desk owns a loose one.
    internal sealed class DeskFloppy : MonoBehaviour
    {
        public HoldableItem Item { get; private set; }
        public bool Program { get; private set; }
        private Text ink;
        private readonly Dictionary<Color, Material> materials = new Dictionary<Color, Material>();

        public void Initialize(FloppyDisk disk, ItemCarryController carry, Font font)
        {
            Program = disk.program;
            Vector3 size = Program ? new Vector3(0.090f, 0.0048f, 0.094f) : new Vector3(0.133f, 0.0032f, 0.133f);
            gameObject.AddComponent<BoxCollider>().size = size;
            Item = gameObject.AddComponent<HoldableItem>();
            Item.ConfigurePaper(size);
            Item.ConfigureInspectionView("뒷면 보기", new Vector3(0, 180, 0));
            float face = size.y * 0.5f - 0.00055f;
            Color dark = new Color(0.045f, 0.042f, 0.035f);
            Color steel = new Color(0.61f, 0.63f, 0.60f);
            Color sleeve = Program ? new Color(0.16f, 0.26f, 0.34f) : new Color(0.12f, 0.105f, 0.095f);
            void Part(string name, Color color, float x, float z, float width, float depth, float y, float height = 0.00024f, bool round = false)
            {
                var part = GameObject.CreatePrimitive(round ? PrimitiveType.Cylinder : PrimitiveType.Cube);
                part.name = name;
                part.transform.SetParent(transform, false);
                part.transform.localPosition = new Vector3(x, y, z);
                part.transform.localScale = new Vector3(width, round ? height / 2 : height, depth);
                var collider = part.GetComponent<Collider>();
                collider.enabled = false;
                ProfileModelUtility.Dispose(collider);
                if (!materials.TryGetValue(color, out var material))
                {
                    material = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
                    material.color = color;
                    materials.Add(color, material);
                }
                part.GetComponent<Renderer>().sharedMaterial = material;
            }
            Part("Jacket", sleeve, 0, 0, size.x, size.z, 0, 2 * face);
            if (Program)
            {
                Part("Shutter", steel, 0, 0.031f, 0.047f, 0.032f, 0, 2 * face + 0.0004f);
                Part("Window", dark, 0.012f, 0.033f, 0.012f, 0.025f, face + 0.00029f);
                Part("Hub", steel, 0, 0, 0.026f, 0.026f, -face, round: true);
                Part("Spindle", dark, 0, 0, 0.005f, 0.005f, -face - 0.00019f);
                Part("Lock", dark, -0.039f, -0.038f, 0.006f, 0.008f, face);
                Part("Density", dark, 0.039f, -0.038f, 0.006f, 0.008f, face);
            }
            else
            {
                Part("Index", dark, 0.024f, 0.009f, 0.005f, 0.005f, face, round: true);
                Part("Head slot", dark, 0, -0.042f, 0.012f, 0.035f, 0, 2 * face + 0.00024f);
                Part("Hub", steel, 0, 0, 0.038f, 0.038f, 0, 2 * face + 0.00024f, true);
                Part("Spindle", dark, 0, 0, 0.029f, 0.029f, 0, 2 * face + 0.00060f, true);
            }
            float width = Program ? 0.068f : 0.114f, z = Program ? -0.016f : 0.045f;
            Part("Label", new Color(0.89f, 0.85f, 0.71f), 0, z, width, 0.032f, face);
            Part("Stripe", Program ? new Color(0.14f, 0.37f, 0.53f) : new Color(0.68f, 0.26f, 0.12f),
                0, z + 0.014f, width, 0.004f, face + 0.0002f);
            var label = (RectTransform)new GameObject("Ink", typeof(RectTransform), typeof(Canvas), typeof(CanvasGroup)).transform;
            label.SetParent(transform, false);
            label.localScale = Vector3.one * 0.00016f;
            label.localRotation = Quaternion.Euler(90, 0, 0);
            label.localPosition = new Vector3(0, face + 0.00042f, z - 0.002f);
            label.sizeDelta = new Vector2(width / 0.00016f, 164);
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
            SetLabel(disk);
            carry.Register(Item);
        }

        public void SetLabel(FloppyDisk disk)
        {
            ink.text = disk.Code + "   /   " + (Program ? "1.44 MB" : "1.2 MB") + "\n" + disk.title;
            Item.Configure(disk.id, disk.Label, HeldItemUse.Floppy, description: Program ?
                "3.5인치 프로그램 디스켓\nB 드라이브에 넣으면 자료실에서 실행할 수 있다." :
                "5.25인치 사건 디스켓\nA 드라이브에 넣으면 이 사건에서 저장한 변수와 폴더를 볼 수 있다.");
        }

        private void OnDestroy()
        {
            foreach (var material in materials.Values) ProfileModelUtility.Dispose(material);
        }
    }
}
