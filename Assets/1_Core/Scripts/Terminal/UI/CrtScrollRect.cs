using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Codetective.Terminal
{
    public sealed class CrtScrollRect : ScrollRect
    {
        private CrtScreen screen;
        private RectTransform indicator;

        // Only for simple vertical records and lists. The strip is outside the
        // moving content so it never becomes a list row or steals clicks.
        internal void AddPositionIndicator()
        {
            indicator = MonitorWidgets.Rule(viewport, 0, 0, 4, 20, ConsoleSurface.Mint).rectTransform;
            indicator.name = "ScrollPosition";
            indicator.anchorMin = indicator.anchorMax = indicator.pivot = Vector2.one;
            indicator.gameObject.SetActive(false);
            onValueChanged.AddListener(RefreshIndicator);
        }

        private void RefreshIndicator(Vector2 position)
        {
            if (indicator == null || content == null || viewport == null) return;
            float height = viewport.rect.height, total = content.rect.height;
            bool overflow = height > 0 && total > height + 0.5f;
            if (indicator.gameObject.activeSelf != overflow) indicator.gameObject.SetActive(overflow);
            if (!overflow) return;
            float length = Mathf.Min(height, Mathf.Max(24, height * height / total));
            indicator.sizeDelta = new Vector2(4, length);
            indicator.anchoredPosition = new Vector2(-1, -(1 - Mathf.Clamp01(position.y)) * (height - length));
        }
        private CrtScreen Screen => screen != null ? screen : screen = GetComponentInParent<CrtScreen>();

        public override void OnBeginDrag(PointerEventData eventData)
        {
            using (new CrtPointerProjection(eventData, Screen))
                base.OnBeginDrag(eventData);
        }

        public override void OnDrag(PointerEventData eventData)
        {
            using (new CrtPointerProjection(eventData, Screen))
                base.OnDrag(eventData);
        }
    }
}
