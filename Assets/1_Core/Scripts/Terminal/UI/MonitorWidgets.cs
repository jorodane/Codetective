using System;
using UnityEngine;
using UnityEngine.UI;

namespace Codetective.Terminal
{
    /// <summary>Monitor controls share the CRT mesh and curved pointer projection with the console.</summary>
    internal static class MonitorWidgets
    {
        public static readonly Color Foreground = ConsoleSurface.Paper;
        public static readonly Color ButtonColor = ConsoleSurface.Key;
        public static readonly Color SelectedButtonColor = ConsoleSurface.Active;
        public static readonly Vector2 CheckmarkSize = new Vector2(16, 14);
        public static RectTransform Rect(string name, Transform parent, Vector2 position, Vector2 size)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.SetParent(parent, false); rect.gameObject.layer = 5;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = position; rect.sizeDelta = size;
            return rect;
        }
        public static Text Label(Transform parent, Font font, Vector2 position, Vector2 size, string value, int fontSize = 24)
        {
            RectTransform rect = Rect("Label", parent, position, size);
            Text text = rect.gameObject.AddComponent<Text>();
            text.font = font; text.fontSize = fontSize; text.text = value;
            text.color = Foreground; text.supportRichText = false; text.raycastTarget = false;
            rect.gameObject.AddComponent<CrtMeshEffect>();
            return text;
        }
        public static RectTransform Checkmark(string name, Transform parent, Vector2 position)
        {
            var check = Rect(name, parent, position, CheckmarkSize);
            // The terminal font has no check mark glyph.
            DrawCheckStroke(check, new Vector2(1, -7), 7, -45);
            DrawCheckStroke(check, new Vector2(5.8f, -11.8f), 13, 49);
            return check;
        }
        private static void DrawCheckStroke(Transform check, Vector2 start, float length, float angle)
        {
            var stroke = Rect("Stroke", check, start, new Vector2(length, 2.5f));
            stroke.pivot = new Vector2(0, 0.5f);
            stroke.anchoredPosition = start;
            stroke.localRotation = Quaternion.Euler(0, 0, angle);
            var image = stroke.gameObject.AddComponent<Image>();
            image.color = Foreground;
            image.raycastTarget = false;
            stroke.gameObject.AddComponent<CrtMeshEffect>();
        }
        public static Button Button(Transform parent, Font font, Vector2 position, Vector2 size, string value, Action action)
        {
            RectTransform rect = Rect(value, parent, position, size);
            Image image = rect.gameObject.AddComponent<ConsoleSurface>(); image.color = ButtonColor;
            rect.gameObject.AddComponent<CrtMeshEffect>();
            var button = rect.gameObject.AddComponent<ConsoleButton>(); button.targetGraphic = image;
            var navigation = button.navigation; navigation.mode = Navigation.Mode.None; button.navigation = navigation;
            button.onClick.AddListener(() => action());
            Text label = Label(rect, font, new Vector2(6, -4), size - new Vector2(12, 8), value, 22);
            label.alignment = TextAnchor.MiddleCenter;
            button.Caption = label;
            return button;
        }
        public static Text Caption(Transform parent, Font font, Vector2 position, Vector2 size, string value, int pixels,
            Color color, TextAnchor alignment = TextAnchor.MiddleLeft)
        {
            var label = Label(parent, font, position, size, value, pixels);
            label.color = color;
            label.alignment = alignment;
            ConsoleTypography.Fit(label, 17);
            return label;
        }

        public static Image Rule(Transform parent, float x, float y, float width, float height, Color? tint = null)
        {
            var rect = Rect("Rule", parent, new Vector2(x, -y), new Vector2(width, height));
            var line = rect.gameObject.AddComponent<Image>();
            line.raycastTarget = false;
            line.color = tint ?? ConsoleSurface.Border;
            rect.gameObject.AddComponent<CrtMeshEffect>();
            return line;
        }

        public static ConsoleSymbol PageIcon(string id) => id switch
        {
            "kernel" => ConsoleSymbol.Terminal,
            "clinic" => ConsoleSymbol.AddressBook,
            "mail" => ConsoleSymbol.Envelope,
            "map" => ConsoleSymbol.Map,
            "schedule" => ConsoleSymbol.Calendar,
            "library" => ConsoleSymbol.Folder,
            _ => ConsoleSymbol.NewFile
        };

        public static ConsoleGlyph Icon(Button button, ConsoleSymbol symbol, int side = 22, float inset = 14)
        {
            Rect bounds = button.image.rectTransform.rect;
            var mark = ConsoleGlyph.Add(button.transform, symbol, new Vector2(inset, (side - bounds.height) / 2), side,
                button.interactable ? ConsoleSurface.Mint : Color.Lerp(ConsoleSurface.Key, ConsoleSurface.Muted, 0.7f));
            var text = button.GetComponentInChildren<Text>(true);
            float start = mark.rectTransform.anchoredPosition.x + side + 10;
            text.rectTransform.anchoredPosition = new Vector2(start, -3);
            text.rectTransform.sizeDelta = new Vector2(bounds.width - start - 8, bounds.height - 6);
            text.alignment = TextAnchor.MiddleLeft;
            ConsoleTypography.Fit(text, 16);
            return mark;
        }

        public static MonitorNoteInput Input(Transform parent, Font font, Vector2 position, Vector2 size)
        {
            RectTransform rect = Rect("PersonalNote", parent, position, size);
            Image image = rect.gameObject.AddComponent<ConsoleSurface>(); image.color = ConsoleSurface.Panel;
            rect.gameObject.AddComponent<CrtMeshEffect>(); rect.gameObject.AddComponent<RectMask2D>();
            var input = rect.gameObject.AddComponent<MonitorNoteInput>(); input.targetGraphic = image;
            Text text = Label(rect, font, new Vector2(12, -8), size - new Vector2(24, 16), "", 24);
            input.textComponent = text; input.lineType = InputField.LineType.MultiLineNewline; input.characterLimit = 8000;
            return input;
        }
        private static CrtScrollRect ScrollViewport(string name, Transform parent, Vector2 position, Vector2 size)
        {
            RectTransform viewport = Rect(name, parent, position, size);
            Image background = viewport.gameObject.AddComponent<Image>(); background.color = new Color(0.02f, 0.04f, 0.03f);
            viewport.gameObject.AddComponent<CrtMeshEffect>(); viewport.gameObject.AddComponent<RectMask2D>();
            var scroll = viewport.gameObject.AddComponent<CrtScrollRect>();
            scroll.viewport = viewport; scroll.horizontal = false; scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped; scroll.scrollSensitivity = 30;
            return scroll;
        }
        public static RectTransform ScrollList(string name, string rowsName, Transform parent, Vector2 position, Vector2 size)
        {
            CrtScrollRect scroll = ScrollViewport(name, parent, position, size);
            scroll.content = Rect(rowsName, scroll.viewport, Vector2.zero, size);
            scroll.AddPositionIndicator();
            return scroll.content;
        }
        public static void ClearRows(RectTransform content)
        {
            for (int i = content.childCount - 1; i >= 0; i--)
            {
                GameObject row = content.GetChild(i).gameObject;
                row.SetActive(false);
                if (Application.isPlaying) UnityEngine.Object.Destroy(row); else UnityEngine.Object.DestroyImmediate(row);
            }
        }
        public static Text ScrollText(Transform parent, Font font, Vector2 position, Vector2 size)
        {
            CrtScrollRect scroll = ScrollViewport("Records", parent, position, size);
            Text text = Label(scroll.viewport, font, Vector2.zero, new Vector2(size.x - 14, 0), "", 26);
            text.rectTransform.anchorMax = new Vector2(1, 1); text.rectTransform.sizeDelta = new Vector2(-14, 0);
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.lineSpacing = 1.16f;
            text.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            scroll.content = text.rectTransform;
            scroll.AddPositionIndicator();
            return text;
        }
    }
}
