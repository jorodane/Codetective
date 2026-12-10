using UnityEngine;
using UnityEngine.UI;

namespace Codetective.Terminal
{
    /// <summary>Renders filled blocks behind a label inside the same mask and CRT surface.</summary>
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class TextBlockBackground : MaskableGraphic
    {
        private ObjectReferenceTextView view;
        private Text label;
        private ScrollRect scroll;
        private Matrix4x4 previousPlacement;
        private Rect? previousVisibleArea;
        private bool dirty, labelVisible;

        internal static TextBlockBackground Attach(Text label, ObjectReferenceTextView view)
        {
            RectTransform rect = MonitorWidgets.Rect("TextBlockBackground", label.transform.parent, Vector2.zero, Vector2.zero);
            rect.SetSiblingIndex(label.transform.GetSiblingIndex());
            rect.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            var background = rect.gameObject.AddComponent<TextBlockBackground>();
            background.label = label;
            background.view = view;
            background.raycastTarget = false;
            background.FollowLabelRect();
            background.BindScroll();
            rect.gameObject.AddComponent<CrtMeshEffect>();
            background.Invalidate();
            return background;
        }

        protected override void OnEnable()
        {
            base.OnEnable();
            dirty = true;
            Canvas.preWillRenderCanvases += RefreshPlacement;
            RectTransform.reapplyDrivenProperties += OnLabelLayoutChanged;
            BindScroll();
        }

        protected override void OnDisable()
        {
            Canvas.preWillRenderCanvases -= RefreshPlacement;
            RectTransform.reapplyDrivenProperties -= OnLabelLayoutChanged;
            if (scroll != null) scroll.onValueChanged.RemoveListener(OnScroll);
            scroll = null;
            base.OnDisable();
        }

        private void BindScroll()
        {
            if (!isActiveAndEnabled || label == null || scroll != null) return;
            scroll = label.GetComponentInParent<ScrollRect>();
            if (scroll != null) scroll.onValueChanged.AddListener(OnScroll);
        }

        private void OnScroll(Vector2 _) => RefreshPlacement();

        private void OnLabelLayoutChanged(RectTransform changed)
        {
            if (label != null && changed == label.rectTransform) RefreshPlacement();
        }

        internal void Invalidate()
        {
            dirty = true;
            if (isActiveAndEnabled && !CanvasUpdateRegistry.IsRebuildingGraphics()) SetVerticesDirty();
        }

        private Matrix4x4 LabelToBackground => rectTransform.worldToLocalMatrix * label.rectTransform.localToWorldMatrix;

        private bool FollowLabelRect()
        {
            RectTransform source = label.rectTransform;
            RectTransform target = rectTransform;
            if (source.parent != target.parent) return false;
            bool changed = source.anchorMin != target.anchorMin || source.anchorMax != target.anchorMax ||
                source.pivot != target.pivot || source.sizeDelta != target.sizeDelta ||
                source.anchoredPosition3D != target.anchoredPosition3D ||
                source.localRotation != target.localRotation || source.localScale != target.localScale;
            if (!changed) return false;
            // A viewport-sized sibling leaves its previous mesh behind when the
            // ScrollRect moves. Match the text's content coordinates instead.
            target.anchorMin = source.anchorMin;
            target.anchorMax = source.anchorMax;
            target.pivot = source.pivot;
            target.sizeDelta = source.sizeDelta;
            target.anchoredPosition3D = source.anchoredPosition3D;
            target.localRotation = source.localRotation;
            target.localScale = source.localScale;
            return true;
        }

        private void RefreshPlacement()
        {
            if (label == null || view == null || !isActiveAndEnabled) return;
            if (CanvasUpdateRegistry.IsRebuildingGraphics()) { dirty = true; return; }
            bool moved = FollowLabelRect();
            Matrix4x4 placement = LabelToBackground;
            Rect? visibleArea = VisibleAreaInLabel();
            bool visible = label.isActiveAndEnabled && view.isActiveAndEnabled;
            if (!dirty && !moved && placement == previousPlacement && visible == labelVisible &&
                System.Nullable.Equals(visibleArea, previousVisibleArea)) return;
            previousPlacement = placement;
            previousVisibleArea = visibleArea;
            labelVisible = visible;
            dirty = false;
            SetVerticesDirty();
        }

        internal Rect? VisibleAreaInLabel()
        {
            Rect? visible = null;
            // Clip before CRT tessellation. Off-screen highlights must not leave
            // geometry in the visible viewport as a long transcript scrolls.
            for (Transform owner = label.transform.parent; owner != null; owner = owner.parent)
            {
                RectMask2D mask = owner.GetComponent<RectMask2D>();
                if (mask == null || !mask.isActiveAndEnabled) continue;
                Matrix4x4 toLabel = label.rectTransform.worldToLocalMatrix * mask.rectTransform.localToWorldMatrix;
                Rect rect = mask.rectTransform.rect;
                Vector2 a = toLabel.MultiplyPoint3x4(rect.min);
                Vector2 b = toLabel.MultiplyPoint3x4(new Vector2(rect.xMin, rect.yMax));
                Vector2 c = toLabel.MultiplyPoint3x4(rect.max);
                Vector2 d = toLabel.MultiplyPoint3x4(new Vector2(rect.xMax, rect.yMin));
                Vector2 min = Vector2.Min(Vector2.Min(a, b), Vector2.Min(c, d));
                Vector2 max = Vector2.Max(Vector2.Max(a, b), Vector2.Max(c, d));
                Rect area = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
                visible = visible.HasValue ? Intersect(visible.Value, area) : area;
            }
            return visible;
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            if (label != null && label.isActiveAndEnabled && view != null && view.isActiveAndEnabled)
                view.DrawBlocks(mesh, LabelToBackground, VisibleAreaInLabel());
        }

        private static Rect Intersect(Rect a, Rect b)
        {
            Vector2 min = Vector2.Max(a.min, b.min);
            Vector2 max = Vector2.Min(a.max, b.max);
            return Rect.MinMaxRect(min.x, min.y, Mathf.Max(min.x, max.x), Mathf.Max(min.y, max.y));
        }

        internal static void AddBlock(VertexHelper mesh, Matrix4x4 placement, Rect bounds, Color color, Rect? visibleArea)
        {
            if (visibleArea.HasValue) bounds = Intersect(bounds, visibleArea.Value);
            if (bounds.width <= 0f || bounds.height <= 0f) return;
            int first = mesh.currentVertCount;
            mesh.AddVert(placement.MultiplyPoint3x4(bounds.min), color, Vector2.zero);
            mesh.AddVert(placement.MultiplyPoint3x4(new Vector2(bounds.xMin, bounds.yMax)), color, Vector2.zero);
            mesh.AddVert(placement.MultiplyPoint3x4(bounds.max), color, Vector2.zero);
            mesh.AddVert(placement.MultiplyPoint3x4(new Vector2(bounds.xMax, bounds.yMin)), color, Vector2.zero);
            mesh.AddTriangle(first, first + 1, first + 2);
            mesh.AddTriangle(first + 2, first + 3, first);
        }
    }
}
