using Codetective.Presentation;
using UnityEngine;
using UnityEngine.UI;

namespace Codetective.Terminal
{
    // All ink is drawn as BL-TL-TR-BR quads. CrtScreen can subdivide and bend
    // these just like a stock Image, without adding raycast targets or materials.
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class ConsoleSurface : Image
    {
        public static readonly Color Paper = new Color32(203, 245, 212, 255);
        public static readonly Color Muted = new Color32(146, 187, 160, 255);
        public static readonly Color Mint = new Color32(117, 243, 167, 255);
        public static readonly Color Amber = new Color32(255, 210, 130, 255);
        public static readonly Color Border = new Color32(55, 103, 79, 255);
        public static readonly Color Key = new Color32(16, 43, 33, 255);
        public static readonly Color Active = new Color32(32, 77, 54, 255);
        public static readonly Color Caution = new Color32(72, 37, 28, 255);
        public static readonly Color Panel = new Color32(11, 28, 23, 255);

        internal enum Response { Rest, Hover, Focus, Press, Disabled }
        private Response response;
        private float illumination;
        private bool marked;
        public bool Marked
        {
            get => marked;
            set { if (marked != value) { marked = value; SetVerticesDirty(); } }
        }

        internal void Show(Response state)
        {
            if (state == response) return;
            response = state;
            float from = illumination;
            float target = state == Response.Press ? .16f :
                state == Response.Rest || state == Response.Disabled ? 0 : .075f;
            MotionCue.Play(this, state == Response.Press ? .065f : .105f, t =>
            {
                if (this == null) return;
                illumination = Mathf.Lerp(target, from, (1 - PresentationMotion.Ease(t)) * PresentationMotion.Strength);
                SetVerticesDirty();
            }, true);
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            if (sprite != null) { base.OnPopulateMesh(mesh); return; }
            mesh.Clear();
            Rect rect = rectTransform.rect;
            if (rect.width < 1 || rect.height < 1 || color.a <= 0) return;
            bool disabled = response == Response.Disabled;
            bool lit = !disabled && response != Response.Rest;
            bool chosen = !disabled && (marked || color == Active);
            bool warning = color.r > color.g * 1.3f;
            Color accent = warning ? Amber : Mint;
            Color fill = color;
            if (!disabled) fill = Color.Lerp(fill, accent, illumination);
            Quad(mesh, rect.xMin, rect.yMin, rect.width, rect.height, fill);
            if (rect.width < 12 || rect.height < 12) return;
            Color line = lit ? accent : Color.Lerp(fill, warning ? Amber : Paper, chosen ? 0.33f : 0.13f);
            float w = lit ? 2 : 1;
            Quad(mesh, rect.xMin, rect.yMax - w, rect.width, w, line);
            Quad(mesh, rect.xMin, rect.yMin, rect.width, w, line);
            Quad(mesh, rect.xMin, rect.yMin, w, rect.height, line);
            Quad(mesh, rect.xMax - w, rect.yMin, w, rect.height, line);
            if (chosen || lit)
                Quad(mesh, rect.xMin, rect.yMin, 5, rect.height, response == Response.Focus ? Amber : accent);
        }

        internal static void Quad(VertexHelper mesh, float x, float y, float width, float height, Color32 tint)
        {
            int start = mesh.currentVertCount;
            mesh.AddVert(new Vector3(x, y), tint, Vector2.zero);
            mesh.AddVert(new Vector3(x, y + height), tint, Vector2.zero);
            mesh.AddVert(new Vector3(x + width, y + height), tint, Vector2.zero);
            mesh.AddVert(new Vector3(x + width, y), tint, Vector2.zero);
            mesh.AddTriangle(start, start + 1, start + 2);
            mesh.AddTriangle(start + 2, start + 3, start);
        }
    }
}
