using Codetective.Presentation;
using System;
using System.Collections.Generic;
using Codetective.Room;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Codetective.Interaction
{
    internal sealed class InspectionHoverView : IDisposable
    {
        private readonly RectTransform root, tag, cursor;
        private readonly Text gesture;
        private readonly RoomIcon symbol;
        private readonly Text label;
        private readonly bool supportsOutline;
        private readonly List<(MeshFilter filter, Renderer renderer)> parts = new List<(MeshFilter, Renderer)>();
        private readonly List<(Mesh mesh, Renderer renderer)> visibleParts = new List<(Mesh, Renderer)>();
        private readonly List<(Mesh mesh, Renderer renderer)> visibleContents = new List<(Mesh, Renderer)>();
        private readonly List<MeshFilter> contentFilters = new List<MeshFilter>();
        private Transform visualRoot;

        internal InspectionHoverView(Font font)
        {
            root = (RectTransform)new GameObject("InspectionFeedback", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler)).transform;
            Canvas canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = 120;
            CanvasScaler scaler = root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280, 720); scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;

            tag = Badge("TargetName");
            label = Caption(tag, font, 12);
            label.alignment = TextAnchor.MiddleCenter;
            label.color = new Color32(242, 240, 234, 255);
            cursor = Badge("RoomCursor");
            symbol = RoomIcon.Add(cursor, RoomSymbol.Inspect, new Vector2(6, -6), 20, RoomSurface.Ivory);
            gesture = Caption(cursor, font, 34);
            gesture.alignment = TextAnchor.MiddleLeft;

            Shader shader = Resources.Load<Shader>("InspectionHighlight");
            supportsOutline = shader != null && shader.isSupported;
            Hide();
        }

        private RectTransform Badge(string name)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform), typeof(RoomSurface)).transform;
            rect.SetParent(root, false);
            rect.pivot = new Vector2(0.5f, 0);
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
            var face = rect.GetComponent<RoomSurface>();
            face.SetFinish(RoomFinish.Tag);
            face.raycastTarget = false;
            return rect;
        }

        private static Text Caption(RectTransform owner, Font typeface, float left)
        {
            Text caption = new GameObject("Label", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
            RectTransform text = caption.rectTransform; text.SetParent(owner, false);
            text.anchorMin = Vector2.zero; text.anchorMax = Vector2.one;
            text.offsetMin = new Vector2(left, 0); text.offsetMax = new Vector2(-12, 0);
            caption.font = typeface != null ? typeface : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            caption.fontSize = 17; caption.raycastTarget = caption.supportRichText = false;
            caption.resizeTextForBestFit = true; caption.resizeTextMinSize = 13; caption.resizeTextMaxSize = 17;
            caption.color = RoomSurface.Ivory;
            return caption;
        }

        // The system cursor stays at the exact hit point. A separate small
        // action mark can flip sides near the edges without moving the hotspot.
        internal void Cursor(Vector2 screenPoint, RoomSymbol action, string caption = "")
        {
            if (string.IsNullOrEmpty(caption) && !tag.gameObject.activeSelf) return;
            symbol.Symbol = action;
            symbol.color = action == RoomSymbol.Invalid ? RoomSurface.Warning :
                action == RoomSymbol.Give ? RoomSurface.Brass : RoomSurface.Ivory;
            bool text = !string.IsNullOrEmpty(caption);
            gesture.gameObject.SetActive(text);
            gesture.text = caption;
            cursor.gameObject.SetActive(true);
            Rect bounds = root.rect;
            float width = text ? Mathf.Min(gesture.preferredWidth + 48, bounds.width * 0.5f) : 32;
            cursor.sizeDelta = new Vector2(width, 32);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(root, screenPoint, null, out Vector2 p);
            float x = p.x + width + 26 > bounds.xMax ? p.x - width - 18 : p.x + 18;
            float y = p.y - 50 < bounds.yMin ? p.y + 18 : p.y - 46;
            cursor.anchoredPosition = new Vector2(Mathf.Clamp(x, bounds.xMin + 4, bounds.xMax - width - 4) + width * 0.5f,
                Mathf.Clamp(y, bounds.yMin + 4, bounds.yMax - 36));
        }

        internal void Draw(Camera camera, Transform visual, string name, BoxCollider frontFace = null, ItemPlacementSurface interior = null)
        {
            if (!supportsOutline) { Hide(); return; }
            if (visualRoot != visual)
            {
                visualRoot = visual;
                parts.Clear();
                foreach (MeshFilter filter in visual.GetComponentsInChildren<MeshFilter>(true))
                {
                    HoldableItem item = filter.GetComponentInParent<HoldableItem>();
                    if (item != null && item.transform != visual) continue;
                    if (filter.sharedMesh != null && filter.TryGetComponent(out Renderer renderer)) parts.Add((filter, renderer));
                }
            }

            visibleParts.Clear();
            Bounds bounds = default;
            foreach (var part in parts)
            {
                if (!TryVisibleMesh(camera, part.filter, part.renderer, out Mesh mesh)) continue;
                if (visibleParts.Count == 0) bounds = part.renderer.bounds;
                else bounds.Encapsulate(part.renderer.bounds);
                visibleParts.Add((mesh, part.renderer));
            }
            if (visibleParts.Count == 0) { Hide(); return; }

            Vector3 labelPoint = frontFace != null
                ? frontFace.transform.TransformPoint(frontFace.center + Vector3.up * (frontFace.size.y * 0.5f))
                : bounds.center;
            Vector3 screen = camera.WorldToScreenPoint(labelPoint);
            if (screen.z <= camera.nearClipPlane) { Hide(); return; }
            float top = screen.y;
            if (frontFace == null)
            {
                for (int x = -1; x <= 1; x += 2) for (int y = -1; y <= 1; y += 2) for (int z = -1; z <= 1; z += 2)
                {
                    Vector3 corner = camera.WorldToScreenPoint(bounds.center + Vector3.Scale(bounds.extents, new Vector3(x, y, z)));
                    if (corner.z > camera.nearClipPlane) top = Mathf.Max(top, corner.y);
                }
            }

            visibleContents.Clear();
            if (interior != null)
            {
                foreach (HoldableItem item in interior.Contents)
                {
                    item.GetComponentsInChildren(true, contentFilters);
                    foreach (MeshFilter filter in contentFilters)
                        if (filter.TryGetComponent(out Renderer renderer) && TryVisibleMesh(camera, filter, renderer, out Mesh mesh))
                            visibleContents.Add((mesh, renderer));
                }
            }
            InspectionOutlineFeature.Show(camera, visibleParts, visibleContents);
            bool entering = !tag.gameObject.activeSelf;
            tag.gameObject.SetActive(true);
            if (entering) MotionCue.Enter(tag, .11f, .96f);
            if (label.text != name) label.text = name;
            tag.sizeDelta = new Vector2(Mathf.Clamp(label.preferredWidth + 26, 62, root.rect.width * 0.65f), 32);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(root, new Vector2(screen.x, top), null, out Vector2 point);
            Rect rect = root.rect;
            float halfWidth = tag.sizeDelta.x * 0.5f + 6;
            tag.anchoredPosition = new Vector2(Mathf.Clamp(point.x, rect.xMin + halfWidth, rect.xMax - halfWidth),
                Mathf.Clamp(point.y + 7, rect.yMin + 6, rect.yMax - tag.sizeDelta.y - 6));
        }

        private static bool TryVisibleMesh(Camera camera, MeshFilter filter, Renderer renderer, out Mesh mesh)
        {
            mesh = filter != null ? filter.sharedMesh : null;
            // Static batch meshes may also include other objects, in batch space.
            return mesh != null && mesh.subMeshCount > 0 && renderer != null && renderer.enabled &&
                !renderer.forceRenderingOff && renderer.gameObject.activeInHierarchy && !renderer.isPartOfStaticBatch &&
                (camera.cullingMask & (1 << renderer.gameObject.layer)) != 0;
        }

        internal void HideTarget()
        {
            if (tag == null || !tag.gameObject.activeSelf) return;
            InspectionOutlineFeature.Hide(visibleParts);
            tag.gameObject.SetActive(false);
        }

        internal void Hide()
        {
            HideTarget();
            if (cursor != null && cursor.gameObject.activeSelf) cursor.gameObject.SetActive(false);
        }

        public void Dispose()
        {
            Hide();
            if (root != null) Object.Destroy(root.gameObject);
        }
    }
}
