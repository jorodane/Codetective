using Codetective.Presentation;
using UnityEngine;
using UnityEngine.UI;

namespace Codetective.Room
{
    public enum RoomFinish { Plaque, Tag, Reply, Clue, PaperKey, Seal, BrassKey }

    // Screen space only. Keep the desk and conversation materials independent
    // of the terminal's phosphor palette and curved-screen mesh effects.
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class RoomSurface : Image
    {
        public static readonly Color Charcoal = new Color32(35, 32, 30, 255);
        public static readonly Color Ivory = new Color32(255, 244, 220, 255);
        public static readonly Color Quiet = new Color32(211, 197, 176, 255);
        public static readonly Color Brass = new Color32(234, 194, 126, 255);
        public static readonly Color Bronze = new Color32(157, 120, 72, 255);
        public static readonly Color Ink = new Color32(51, 38, 31, 255);
        public static readonly Color Rust = new Color32(121, 49, 37, 255);
        public static readonly Color Warning = new Color32(255, 151, 112, 255);
        public static readonly Color Paper = new Color32(246, 231, 199, 255);

        private RoomFinish finish;
        private bool focus, pressed;
        private float lightLevel, keyDepth;
        public void Highlight(bool active, bool down)
        {
            if (focus == active && pressed == down) return;
            focus = active; pressed = down;
            float from = lightLevel, start = keyDepth;
            MotionCue.Play(this, down ? .06f : .12f, t =>
            {
                if (this == null) return;
                float blend = (1 - PresentationMotion.Ease(t)) * PresentationMotion.Strength;
                lightLevel = Mathf.Lerp(active ? 1 : 0, from, blend);
                keyDepth = Mathf.Lerp(down ? 1 : 0, start, blend);
                SetVerticesDirty();
            }, true);
        }

        public static RoomSurface Panel(RectTransform rect, bool blocksPointer = false)
        {
            var surface = rect.gameObject.AddComponent<RoomSurface>();
            surface.raycastTarget = blocksPointer;
            surface.color = Charcoal;
            Lining(rect, "ClinicLeather", 5, false);
            return surface;
        }

        public static void Folio(RectTransform rect)
        {
            rect.gameObject.AddComponent<Image>().color = Paper;
            Lining(rect, "ClinicFolio", 0, true);
        }

        // Crop a short band of leather for a narrow nameplate. The paper needs
        // all four edges, including the clip in its top right corner.
        private static void Lining(RectTransform rect, string resource, float inset, bool wholeSheet)
        {
            Texture2D texture = Resources.Load<Texture2D>(resource);
            if (texture == null) return;
            var image = new GameObject(resource, typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
            image.gameObject.layer = rect.gameObject.layer;
            image.raycastTarget = false;
            image.texture = texture;
            if (!wholeSheet)
            {
                float h = Mathf.Clamp(rect.rect.height * 2 / Mathf.Max(1, rect.rect.width), 0.1f, 1f);
                image.uvRect = new Rect(0, 0, 1, h);
            }
            RectTransform liner = image.rectTransform;
            liner.SetParent(rect, false);
            liner.anchorMin = Vector2.zero; liner.anchorMax = Vector2.one;
            liner.offsetMin = Vector2.one * inset; liner.offsetMax = -liner.offsetMin;
        }

        public static void MarkScroll(ScrollRect scroll)
        {
            RectTransform mark = Rule(scroll.viewport, Vector2.zero, Vector2.zero, Rust).rectTransform;
            mark.anchorMin = mark.anchorMax = mark.pivot = Vector2.one;
            void Move(Vector2 position)
            {
                if (mark == null || scroll.content == null) return;
                float visible = scroll.viewport.rect.height, total = scroll.content.rect.height;
                bool show = visible > 0 && total > visible + 1;
                mark.gameObject.SetActive(show);
                if (!show) return;
                float length = Mathf.Clamp(visible * visible / total, Mathf.Min(18, visible), visible);
                mark.sizeDelta = new Vector2(3, length);
                mark.anchoredPosition = new Vector2(-1, -(1 - Mathf.Clamp01(position.y)) * (visible - length));
            }
            scroll.onValueChanged.AddListener(Move);
            Move(Vector2.up);
        }

        public static Image Rule(Transform parent, Vector2 pos, Vector2 size, Color color)
        {
            var image = new GameObject("Rule", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            image.gameObject.layer = parent.gameObject.layer;
            image.raycastTarget = false; image.color = color;
            RectTransform rect = image.rectTransform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.up;
            rect.anchoredPosition = pos; rect.sizeDelta = size;
            return image;
        }

        public void SetFinish(RoomFinish style)
        {
            finish = style;
            color = style switch
            {
                RoomFinish.PaperKey => new Color32(236, 216, 180, 255),
                RoomFinish.Seal => Rust,
                RoomFinish.Clue => new Color32(76, 56, 31, 255),
                RoomFinish.Reply => new Color32(55, 49, 43, 255),
                RoomFinish.BrassKey => Brass,
                _ => Charcoal
            };
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            Rect r = rectTransform.rect;
            if (r.width < 2 || r.height < 2) return;
            bool plate = finish == RoomFinish.Plaque;
            bool tag = finish == RoomFinish.Tag;
            bool reply = finish == RoomFinish.Reply;
            bool light = finish == RoomFinish.PaperKey || finish == RoomFinish.BrassKey;
            Color rim = tag ? Quiet : Color.Lerp(Bronze, light ? Rust : Brass, lightLevel);
            Color fill = Color.Lerp(color, light ? Ivory : Brass, .15f * lightLevel);
            fill = Color.Lerp(fill, Color.black, .22f * keyDepth);
            // Compress the key face inside the fixed pointer target.
            r.yMax -= keyDepth * 2 * PresentationMotion.Strength;
            r.xMin += keyDepth * PresentationMotion.Strength;
            r.xMax -= keyDepth * PresentationMotion.Strength;
            float cut = plate ? 7 : 4;
            if (plate)
            {
                Octagon(mesh, r, 0, cut, Ink);
                Octagon(mesh, r, 1, cut, rim);
                Octagon(mesh, r, 2, cut, Charcoal);
                // Inlaid brass corner highlights sit inside the dark outer lip.
                RectFill(mesh, r.xMin + 3, r.center.y - 3, 2, 6, Brass);
                RectFill(mesh, r.xMax - 5, r.center.y - 3, 2, 6, Brass);
                return;
            }
            if (reply && !focus)
            {
                Octagon(mesh, r, 0, cut, fill);
                RectFill(mesh, r.xMin + 4, r.yMin, r.width - 8, 1, Bronze);
            }
            else
            {
                Octagon(mesh, r, 0, cut, rim);
                Octagon(mesh, r, focus ? 2 : 1, cut, fill);
            }
            if (reply && r.width >= 36)
            {
                float x = r.xMin + 15, y = r.center.y, d = focus ? 6 : 4;
                Quad(mesh, new Vector2(x-d,y), new Vector2(x,y+d), new Vector2(x+d,y), new Vector2(x,y-d), focus ? Ivory : Brass);
            }
        }

        private static void Octagon(VertexHelper mesh, Rect r, float inset, float cut, Color tint)
        {
            float l = r.xMin + inset, b = r.yMin + inset, t = r.yMax - inset, h = r.xMax - inset;
            if (h <= l || t <= b) return;
            float d = Mathf.Min(cut - inset, Mathf.Min(h - l, t - b) * 0.5f);
            RectFill(mesh, l, b+d, h-l, t-b-2*d, tint);
            Quad(mesh, new Vector2(l,t-d), new Vector2(l+d,t), new Vector2(h-d,t), new Vector2(h,t-d), tint);
            Quad(mesh, new Vector2(l+d,b), new Vector2(l,b+d), new Vector2(h,b+d), new Vector2(h-d,b), tint);
        }

        private static void RectFill(VertexHelper mesh, float x, float y, float w, float h, Color tint)
        {
            if (w <= 0 || h <= 0) return;
            Quad(mesh, new Vector2(x,y), new Vector2(x,y+h), new Vector2(x+w,y+h), new Vector2(x+w,y), tint);
        }

        internal static void Quad(VertexHelper mesh, Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color32 color)
        {
            int n = mesh.currentVertCount;
            mesh.AddVert(a, color, Vector2.zero); mesh.AddVert(b, color, Vector2.zero);
            mesh.AddVert(c, color, Vector2.zero); mesh.AddVert(d, color, Vector2.zero);
            mesh.AddTriangle(n, n+1, n+2); mesh.AddTriangle(n+2, n+3, n);
        }
    }
}
