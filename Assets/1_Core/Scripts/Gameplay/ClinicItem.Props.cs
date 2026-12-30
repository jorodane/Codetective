using System.Collections.Generic;
using Codetective.Interaction;
using UnityEngine;

namespace Codetective.Gameplay
{
    internal sealed partial class ClinicItem
    {
        private static readonly Color Rust = new Color(0.71f, 0.19f, 0.09f);
        private static readonly Color Gold = new Color(0.95f, 0.65f, 0.17f);
        private static readonly Color Blue = new Color(0.10f, 0.24f, 0.39f);
        private readonly List<Mesh> folds = new List<Mesh>();

        private void BuildRoomProp(ClinicProp gift, ItemCarryController carry, Font font)
        {
            void Print(string text, float width, float face, float z, Color color, bool back = false, float x = 0)
            {
                if (string.IsNullOrWhiteSpace(text)) return;
                AddLabel(carry, font, width, face, z, color, x, back);
                ink.text = text;
            }

            static Vector3 Loop(float angle) => new Vector3(0.02f * Mathf.Sin(angle), 0, 0.038f * Mathf.Cos(angle));

            switch (gift.shape)
            {
                case ClinicPropShape.Notebook:
                    Part("Cover", Blue, 0, 0, 0.121f, 0.083f, 0, 0.011f);
                    Part("Pages", Ivory, 0.003f, 0, 0.119f, 0.081f, 0, 0.009f);
                    Part("Title", Gold, 0, 0.014f, 0.067f, 0.022f, 0.0057f);
                    for (int i = -3; i <= 3; i++)
                        Part("Spiral", Steel, -0.057f, i * 0.011f, 0.013f, 0.003f, 0, 0.016f);
                    Print(gift.front, 0.054f, 0.006f, 0.016f, Blue);
                    Print(gift.back, 0.09f, 0.006f, 0, Ivory, true);
                    break;
                case ClinicPropShape.CardSleeve:
                    Part("Sleeve", Green, 0, 0, 0.103f, 0.069f, 0, 0.003f);
                    Part("Window", new Color(0.48f, 0.66f, 0.65f), 0, 0, 0.09f, 0.051f, 0.0016f);
                    Part("Thumb notch", Green, 0, 0.027f, 0.021f, 0.017f, 0.0019f, 0.0004f, true);
                    for (int i = 0; i < 2; i++)
                        Part("Glint", Ivory, 0.032f - i * 0.006f, 0.01f, 0.002f, 0.025f, 0.0019f)
                            .localRotation = Quaternion.Euler(0, 25, 0);
                    Print(gift.front, 0.064f, 0.002f, 0, Blue);
                    Print(gift.back, 0.085f, 0.002f, 0, Ivory, true);
                    break;
                case ClinicPropShape.StretchLaces:
                    foreach (float x in new[] { -0.028f, 0.028f })
                    {
                        for (int i = 0; i < 16; i++)
                        {
                            float angle = Mathf.PI * i / 8;
                            Vector3 p = Loop(angle), q = Loop(angle + Mathf.PI / 8);
                            Vector3 mid = (p + q) * 0.5f;
                            Part("Cord", Rust, x + mid.x, mid.z, 0.006f, Vector3.Distance(p, q) + 0.002f, 0, 0.006f)
                                .localRotation = Quaternion.LookRotation(q - p);
                        }
                        Part("Lock", Dark, x, -0.036f, 0.027f, 0.017f, 0, 0.014f);
                        Part("Release", Gold, x, -0.036f, 0.014f, 0.01f, 0.007f, 0.003f, true);
                    }
                    break;
                case ClinicPropShape.HandWarmer:
                    Part("Seam", Gold, 0, 0, 0.108f, 0.075f, 0, 0.003f, true);
                    Part("Gel", Rust, 0, 0, 0.098f, 0.065f, 0, 0.014f, true);
                    Part("Snap", Steel, 0.026f, 0, 0.024f, 0.024f, 0.007f, 0.002f, true);
                    Part("Slit", Dark, 0.026f, 0, 0.017f, 0.001f, 0.0082f);
                    Print(gift.front, 0.05f, 0.008f, 0, Ivory, false, -0.012f);
                    Print(gift.back, 0.07f, 0.007f, 0, Ivory, true);
                    break;
                case ClinicPropShape.LunchBox:
                    Part("Tin", Ivory, 0, 0, 0.136f, 0.092f, -0.003f, 0.032f);
                    Part("Gasket", Dark, 0, 0, 0.138f, 0.094f, 0.013f, 0.002f);
                    Part("Lid", Green, 0, 0, 0.14f, 0.096f, 0.016f, 0.005f);
                    Part("Inset", Ivory, 0, 0, 0.086f, 0.047f, 0.0185f);
                    foreach (int side in new[] { -1, 1 })
                    {
                        Part("Hinge", Steel, side * 0.068f, 0, 0.009f, 0.043f, 0.016f, 0.008f);
                        Part("Latch", Gold, side * 0.071f, 0, 0.005f, 0.041f, 0.005f, 0.021f);
                    }
                    Print(gift.front, 0.078f, 0.019f, 0, Green);
                    Print(gift.back, 0.1f, 0.019f, 0, Dark, true);
                    break;
                case ClinicPropShape.PaperBoat:
                    // The shipping tag is folded flat, with one corner tucked behind the bow.
                    Fold("Port", Ivory, 0.001f, new Vector2(-51, -5), new Vector2(0, 44), new Vector2(0, -5));
                    Fold("Starboard", Gold, 0.001f, new Vector2(0, -5), new Vector2(0, 44), new Vector2(51, -5));
                    Fold("Hull", new Color(0.95f, 0.81f, 0.47f), 0.002f, new Vector2(-78, 4),
                        new Vector2(78, 4), new Vector2(46, -30), new Vector2(-46, -30));
                    Part("Waterline", Blue, 0, -0.025f, 0.096f, 0.003f, 0.0021f);
                    Part("Eyelet", Rust, -0.061f, -0.003f, 0.009f, 0.009f, 0.0022f, 0.0006f, true);
                    Part("Punch", Dark, -0.061f, -0.003f, 0.005f, 0.005f, 0.0026f, 0.0003f, true);
                    Print(gift.front, 0.092f, 0.002f, -0.009f, Blue);
                    Print(gift.back, 0.085f, 0.002f, -0.009f, Rust, true);
                    break;
                case ClinicPropShape.Mitten:
                    var red = new Color(0.8f, 0.08f, 0.09f);
                    Part("Palm", red, 0, 0.011f, 0.069f, 0.096f, 0, 0.002f, true);
                    Part("Thumb", red, -0.036f, 0, 0.027f, 0.061f, 0, 0.0018f, true)
                        .localRotation = Quaternion.Euler(0, -38, 0);
                    Part("Wrist", red, 0, -0.025f, 0.051f, 0.042f, 0, 0.0019f);
                    Part("Cuff", Ivory, 0, -0.044f, 0.058f, 0.02f, 0, 0.0026f);
                    for (int i = -2; i <= 2; i++)
                        Part("Stitch", Rust, i * 0.011f, -0.044f, 0.006f, 0.002f, 0.0014f);
                    Part("Yarn", Gold, 0.019f, -0.064f, 0.002f, 0.033f, 0.0015f)
                        .localRotation = Quaternion.Euler(0, 14, 0);
                    Part("Knot", Gold, 0.015f, -0.08f, 0.008f, 0.008f, 0.0015f, 0.004f, true);
                    Print(gift.front, 0.058f, 0.001f, 0.014f, Ivory);
                    Print(gift.back, 0.06f, 0.001f, 0.014f, Ivory, true);
                    break;
                case ClinicPropShape.Tickets:
                    var mint = new Color(0.61f, 0.82f, 0.71f);
                    Part("Pair", mint, 0, 0, 0.168f, 0.072f, 0, 0.002f);
                    foreach (int side in new[] { -1, 1 })
                    {
                        float x = side * 0.041f;
                        Part("Admit", Green, x, 0.02f, 0.075f, 0.021f, 0.0011f);
                        Part("Rule", Green, x, -0.023f, 0.075f, 0.001f, 0.0011f);
                        Print(gift.front, 0.068f, 0.0013f, 0.022f, Ivory, x: x);
                        Print("초 대 권", 0.062f, 0.001f, -0.005f, Green, x: x);
                    }
                    for (int i = -4; i <= 4; i++)
                        Part("Perforation", Green, 0, i * 0.008f, 0.001f, 0.004f, 0.0011f);
                    Print(gift.back, 0.154f, 0.001f, 0, Blue, true);
                    break;
                case ClinicPropShape.Coaster:
                    Part("Knit", Blue, 0, 0, 0.101f, 0.102f, 0, 0.005f);
                    for (int i = -5; i <= 5; i++)
                    {
                        Color yarn = Mathf.Abs(i) == 4 ? Rust : Mathf.Abs(i) == 3 ? Ivory : Blue;
                        float z = i * 0.0095f;
                        Part("Rib", yarn, 0, z, 0.102f, 0.009f, 0, 0.007f);
                        for (int side = -1; side <= 1; side += 2)
                            Part("Selvedge", yarn, side * 0.051f, z, 0.01f, 0.009f, 0, 0.007f, true);
                    }
                    if (string.IsNullOrWhiteSpace(gift.front))
                    {
                        for (int row = -2; row <= 2; row++)
                            Part("Diamond", row == 0 ? Rust : Ivory, 0, row * 0.0095f,
                                (5 - 2 * Mathf.Abs(row)) * 0.009f, 0.008f, 0.0037f, 0.0006f);
                    }
                    else Print(gift.front, 0.094f, 0.0035f, 0, Ivory);
                    Print(gift.back, 0.094f, 0.0035f, 0, Ivory, true);
                    Part("Extra stitch", Ivory, 0.058f, 0.0285f, 0.01f, 0.009f, 0, 0.007f, true);
                    Part("Loose end", Ivory, 0.042f, 0.021f, 0.032f, 0.003f, -0.004f, 0.002f)
                        .localRotation = Quaternion.Euler(0, -27, 0);
                    break;
                case ClinicPropShape.Recipe:
                    Part("Napkin", Ivory, 0, 0, 0.153f, 0.104f, 0, 0.002f);
                    Part("Fold", new Color(0.82f, 0.73f, 0.57f), 0, 0, 0.001f, 0.104f, 0.0011f);
                    foreach (int side in new[] { -1, 1 })
                        Part("Edge", Rust, 0, side * 0.045f, 0.153f, 0.002f, 0.0011f);
                    Part("Potato", Rust, 0, -0.016f, 0.043f, 0.023f, 0.0014f, 0.0004f, true);
                    Part("Butter", Gold, -0.004f, -0.009f, 0.012f, 0.011f, 0.0018f)
                        .localRotation = Quaternion.Euler(0, 12, 0);
                    Print(gift.front, 0.145f, 0.0013f, 0.022f, Blue);
                    Print(gift.back, 0.145f, 0.001f, 0, Blue, true);
                    break;
            }
        }

        // Convex outlines in millimetres, clockwise when viewed from the front.
        private void Fold(string name, Color color, float halfDepth, params Vector2[] outline)
        {
            var part = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            part.transform.SetParent(transform, false);
            int n = outline.Length;
            var vertices = new Vector3[2 * n];
            var indices = new List<int>();
            for (int i = 0; i < n; i++)
            {
                vertices[i] = new Vector3(outline[i].x * 0.001f, halfDepth, outline[i].y * 0.001f);
                vertices[i + n] = vertices[i] - Vector3.up * (2 * halfDepth);
                int j = (i + 1) % n;
                indices.AddRange(new[] { i, i + n, j, j, i + n, j + n });
                if (i >= 2) indices.AddRange(new[] { 0, i - 1, i, n, i + n, i - 1 + n });
            }
            var mesh = new Mesh { name = name, vertices = vertices, triangles = indices.ToArray() };
            mesh.RecalculateNormals();
            folds.Add(mesh);
            part.GetComponent<MeshFilter>().sharedMesh = mesh;
            part.GetComponent<MeshRenderer>().sharedMaterial = Surface(color);
        }

        protected override void OnDestroy()
        {
            foreach (var mesh in folds) ProfileModelUtility.Dispose(mesh);
            base.OnDestroy();
        }
    }
}
