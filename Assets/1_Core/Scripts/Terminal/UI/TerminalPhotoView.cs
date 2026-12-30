using System;
using Codetective.Operations;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Codetective.Terminal
{
    /// <summary>Photo inspection stays inside the curved kernel page. Only the image itself accepts a pick.</summary>
    public sealed class TerminalPhotoView : MonoBehaviour, IPointerClickHandler, IScrollHandler, IBeginDragHandler, IDragHandler
    {
        private KernelRuntime runtime;
        private PhotoInspection view;
        private CrtScreen screen;
        private RawImage image;
        private Text title, scale, feedback, caption, instructions, missing;
        private Button flip, reset, close, larger, smaller;
        private Material material;
        private Vector2 lastPoint;
        private bool draggingPhoto;
        private const float MaxWidth = 756, MaxHeight = 504;

        internal static TerminalPhotoView Create(Transform parent, Font font, Action onClose)
        {
            RectTransform root = MonitorWidgets.Rect("PhotoInspection", parent, new Vector2(18, -78), new Vector2(1084, 610));
            var panel = root.gameObject.AddComponent<Image>();
            panel.color = ConsoleSurface.Panel;
            root.gameObject.AddComponent<CrtMeshEffect>();
            var component = root.gameObject.AddComponent<TerminalPhotoView>();
            component.Initialize(root, font, onClose);
            return component;
        }

        private void Initialize(RectTransform root, Font font, Action onClose)
        {
            screen = GetComponentInParent<CrtScreen>();
            Text Label(float x, float y, float w, float h, int size, TextAnchor align = TextAnchor.UpperLeft)
            {
                var label = MonitorWidgets.Label(root, font, new Vector2(x, -y), new Vector2(w, h), "", size);
                label.alignment = align;
                return label;
            }
            Button ButtonAt(int x, int width, string text, Action pressed) =>
                MonitorWidgets.Button(root, font, new Vector2(x, -12), new Vector2(width, 44), text, pressed);
            void Line(float x, float y, float width, float height)
            {
                RectTransform rect = MonitorWidgets.Rect("Rule", root, new Vector2(x, -y), new Vector2(width, height));
                Image rule = rect.gameObject.AddComponent<Image>();
                rule.color = MonitorWidgets.SelectedButtonColor;
                rule.raycastTarget = false;
                rect.gameObject.AddComponent<CrtMeshEffect>();
            }
            title = Label(16, 10, 444, 48, 25, TextAnchor.MiddleLeft);
            title.color = ConsoleSurface.Mint;
            title.resizeTextForBestFit = true; title.resizeTextMinSize = 16; title.resizeTextMaxSize = 25;
            smaller = ButtonAt(470, 46, "-", () => Zoom(0.8f));
            scale = Label(520, 12, 87, 44, 22, TextAnchor.MiddleCenter);
            scale.color = ConsoleSurface.Amber;
            larger = ButtonAt(608, 46, "+", () => Zoom(1.25f));
            flip = ButtonAt(670, 144, "좌우 반전", () => { view.Flip(); Refresh(); SignalSweep.Run(image.transform, .21f, true); });
            reset = ButtonAt(822, 134, "원래대로", () => { view.Reset(); Refresh(); });
            close = ButtonAt(964, 104, "닫기", onClose);
            Line(16, 66, 1052, 2);
            Line(788, 84, 2, MaxHeight);
            caption = Label(810, 86, 258, 40, 23);
            Line(810, 128, 258, 2);
            feedback = Label(810, 148, 258, 316, 23);
            feedback.resizeTextForBestFit = true; feedback.resizeTextMinSize = 16; feedback.resizeTextMaxSize = 23;
            instructions = Label(810, 484, 258, 104, 20, TextAnchor.LowerLeft);
            instructions.color = new Color(0.48f, 0.72f, 0.54f);
            Line(810, 478, 258, 2);
            missing = Label(16, 84, MaxWidth, MaxHeight, 24, TextAnchor.MiddleCenter);
            RectTransform rect = MonitorWidgets.Rect("Photograph", root, Vector2.zero, Vector2.one);
            image = rect.gameObject.AddComponent<RawImage>();
            rect.gameObject.AddComponent<CrtMeshEffect>();
            Shader shader = Resources.Load<Shader>("CrtDisplay");
            if (shader != null && shader.isSupported)
            {
                material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                image.material = material;
            }
        }

        internal void Show(KernelRuntime owner, MonitorPageHost host)
        {
            if (screen != null && material != null) screen.ApplyDisplayParameters(material);
            if (view == owner.ActivePhoto && gameObject.activeSelf) return;
            runtime = owner;
            view = owner.ActivePhoto;
            bool korean = owner.Language == CommandLocale.Korean;
            title.text = (korean ? "사진  /  " : "PHOTO  /  ") + view.Title;
            caption.text = korean ? "판독 기록" : "Observations";
            instructions.text = korean ? "클릭   부분 조사\n휠      확대·축소\n드래그  이동" :
                "Click    Inspect\nWheel   Zoom\nDrag     Pan";
            flip.GetComponentInChildren<Text>(true).text = korean ? "좌우 반전" : "Flip";
            reset.GetComponentInChildren<Text>(true).text = korean ? "원래대로" : "Reset";
            close.GetComponentInChildren<Text>(true).text = korean ? "닫기" : "Close";
            Sprite sprite = host != null ? host.DataPhotoFor(view.Image) : null;
            Texture2D texture = sprite != null ? sprite.texture : Resources.Load<Texture2D>(view.Image);
            image.texture = texture;
            image.enabled = texture != null && material != null;
            missing.text = image.enabled ? "" : (korean ? "사진 신호를 불러올 수 없습니다." : "Photo signal unavailable.");
            if (image.enabled)
            {
                source = sprite != null ? sprite.textureRect : new Rect(0, 0, texture.width, texture.height);
                var size = source.size * Mathf.Min(MaxWidth / source.width, MaxHeight / source.height);
                image.rectTransform.anchoredPosition = new Vector2(16 + (MaxWidth - size.x) / 2, -84 - (MaxHeight - size.y) / 2);
                image.rectTransform.sizeDelta = size;
            }
            transform.SetAsLastSibling();
            gameObject.SetActive(true);
            Refresh();
            if (image.enabled) SignalSweep.Run(image.transform, .38f, true);
        }

        private Rect source;
        private void Refresh()
        {
            feedback.text = view.Feedback;
            scale.text = Mathf.RoundToInt(view.Zoom * 100) + "%";
            flip.GetComponent<Image>().color = view.Flipped ? MonitorWidgets.SelectedButtonColor : MonitorWidgets.ButtonColor;
            flip.interactable = reset.interactable = image.enabled;
            smaller.interactable = image.enabled && view.Zoom > 1;
            larger.interactable = image.enabled && view.Zoom < 6;
            if (!image.enabled) return;
            var tl = view.Source(0, 0);
            var br = view.Source(1, 1);
            Vector2 ratio = new Vector2(source.width / image.texture.width, source.height / image.texture.height);
            image.uvRect = new Rect(source.x / image.texture.width + tl.X * ratio.x,
                source.y / image.texture.height + (1 - br.Y) * ratio.y, (br.X - tl.X) * ratio.x, (br.Y - tl.Y) * ratio.y);
            // Keep a fixed terminal sampling pitch. Zooming lets the operator resolve more source detail.
            Vector2 samples = image.rectTransform.rect.size * (0.55f * view.Zoom);
            material.SetVector("_PhotoGrid", new Vector4(Mathf.Min(samples.x, source.width) / ratio.x,
                Mathf.Min(samples.y, source.height) / ratio.y, 0, 0));
        }

        private bool Point(PointerEventData data, out Vector2 point, bool outside = false)
        {
            point = Vector2.zero;
            if (!image.enabled || runtime?.ActivePhoto != view) return false;
            using (new CrtPointerProjection(data, screen))
            {
                if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(image.rectTransform, data.position,
                    data.pressEventCamera ?? data.enterEventCamera, out Vector2 local)) return false;
                Rect r = image.rectTransform.rect;
                point = new Vector2((local.x - r.xMin) / r.width, (r.yMax - local.y) / r.height);
                return outside || r.Contains(local);
            }
        }

        public void OnPointerClick(PointerEventData data)
        {
            if (data.button != PointerEventData.InputButton.Left || data.dragging || !Point(data, out var p)) return;
            runtime.InspectPhoto(p.x, p.y);
            Refresh();
        }

        private void Zoom(float factor, float x = 0.5f, float y = 0.5f)
        {
            view.ZoomAt(factor, x, y);
            Refresh();
        }

        public void OnScroll(PointerEventData data)
        {
            if (data.scrollDelta.y != 0 && Point(data, out var p)) Zoom(data.scrollDelta.y > 0 ? 1.25f : 0.8f, p.x, p.y);
        }

        public void OnBeginDrag(PointerEventData data)
        {
            data.eligibleForClick = false;
            draggingPhoto = data.button == PointerEventData.InputButton.Left && Point(data, out lastPoint);
        }

        public void OnDrag(PointerEventData data)
        {
            if (!draggingPhoto || !Point(data, out var p, true)) return;
            view.Pan(p.x - lastPoint.x, p.y - lastPoint.y);
            lastPoint = p;
            Refresh();
        }

        private void OnDestroy()
        {
            if (material == null) return;
            if (Application.isPlaying) Destroy(material); else DestroyImmediate(material);
        }
    }
}
