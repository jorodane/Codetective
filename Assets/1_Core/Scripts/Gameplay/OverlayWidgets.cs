using System;
using Codetective.Terminal;
using Codetective.Room;
using UnityEngine;
using UnityEngine.UI;

namespace Codetective.Gameplay
{
    internal static class OverlayWidgets
    {
        public static RectTransform Rect(string name, Transform parent, Vector2 position, Vector2 size, Vector2? anchor = null)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.SetParent(parent, false); rect.gameObject.layer = 5;
            rect.anchorMin = rect.anchorMax = rect.pivot = anchor ?? new Vector2(0, 1);
            rect.anchoredPosition = position; rect.sizeDelta = size; return rect;
        }
        public static Text Label(Transform parent, Font font, Vector2 position, Vector2 size, string text, int fontSize)
        {
            Text label = Rect("Label", parent, position, size).gameObject.AddComponent<Text>();
            label.font = font; label.fontSize = fontSize; label.text = text; label.supportRichText = false;
            label.color = ConsoleSurface.Paper; label.raycastTarget = false; return label;
        }
        public static RoomButton RoomControl(Transform parent, Font font, Vector2 position, Vector2 size,
            string text, Action action, RoomFinish style = RoomFinish.BrassKey)
        {
            RectTransform rect = Rect(text, parent, position, size);
            Text label = Label(rect, font, new Vector2(6, -3), size - new Vector2(12, 6), text, 19);
            label.alignment = TextAnchor.MiddleCenter;
            ConsoleTypography.Fit(label, 15);
            return RoomButton.Attach(rect, label, style, action);
        }

        public static Button Button(Transform parent, Font font, Vector2 position, Vector2 size, string text, Action action)
        {
            RectTransform rect = Rect(text, parent, position, size);
            Image image = rect.gameObject.AddComponent<ConsoleSurface>(); image.color = ConsoleSurface.Key;
            var button = rect.gameObject.AddComponent<ConsoleButton>(); button.targetGraphic = image; button.onClick.AddListener(() => action());
            Text label = Label(rect, font, new Vector2(6, -3), size - new Vector2(12, 6), text, 20); label.alignment = TextAnchor.MiddleCenter;
            button.Caption = label;
            return button;
        }
    }
}
