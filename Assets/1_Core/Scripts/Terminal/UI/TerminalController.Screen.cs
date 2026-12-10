using System.Linq;
using Codetective.Operations;
using UnityEngine;
using UnityEngine.UI;

namespace Codetective.Terminal
{
    public sealed partial class TerminalController
    {
        private TerminalConsoleSettings appliedScreenSettings;
        private bool screenDefaultsCaptured;
        private Color defaultTranscriptColor, defaultInputColor, defaultPlaceholderColor, defaultLogBackground, defaultInputBackground, defaultCompletionBackground, defaultPromptColor, defaultHeadingColor;
        private Color[] defaultCandidateColors;
        private int defaultTranscriptSize, defaultInputSize, defaultPlaceholderSize, defaultPromptSize;
        private int[] defaultCandidateSizes;
        private Image consoleBackground;
        private Color? customForeground;

        private bool ApplyConsoleSettings()
        {
            TerminalConsoleSettings settings = Runtime.ConsoleSettings;
            if (appliedScreenSettings != null && appliedScreenSettings.fontSize == settings.fontSize &&
                appliedScreenSettings.textColor == settings.textColor && appliedScreenSettings.backgroundColor == settings.backgroundColor) return false;
            Image log = transcriptScroll.GetComponent<Image>(), field = input.GetComponent<Image>(), panel = completionPanel.GetComponent<Image>();
            Text placeholder = input.placeholder as Text;
            Text prompt = input.transform.Find("Prompt")?.GetComponent<Text>();
            if (!screenDefaultsCaptured)
            {
                screenDefaultsCaptured = true;
                defaultTranscriptColor = transcript.color; defaultInputColor = input.textComponent.color;
                defaultPlaceholderColor = placeholder != null ? placeholder.color : defaultInputColor;
                defaultTranscriptSize = transcript.fontSize; defaultInputSize = input.textComponent.fontSize;
                defaultPlaceholderSize = placeholder != null ? placeholder.fontSize : defaultInputSize;
                defaultPromptColor = prompt != null ? prompt.color : defaultInputColor;
                defaultPromptSize = prompt != null ? prompt.fontSize : defaultInputSize;
                defaultHeadingColor = completionHeading.color;
                defaultLogBackground = log != null ? log.color : Color.clear; defaultInputBackground = field != null ? field.color : Color.clear; defaultCompletionBackground = panel != null ? panel.color : Color.clear;
                defaultCandidateColors = completionLabels.Select(label => label.color).ToArray();
                defaultCandidateSizes = completionLabels.Select(label => label.fontSize).ToArray();
            }

            bool standardSize = settings.fontSize == TerminalConsoleSettings.DefaultFontSize;
            transcript.fontSize = standardSize ? defaultTranscriptSize : settings.fontSize;
            input.textComponent.fontSize = standardSize ? defaultInputSize : settings.fontSize;
            if (placeholder != null) placeholder.fontSize = standardSize ? defaultPlaceholderSize : settings.fontSize;
            if (prompt != null) prompt.fontSize = standardSize ? defaultPromptSize : settings.fontSize;

            customForeground = ColorUtility.TryParseHtmlString(settings.textColor, out Color foreground) ? foreground : (Color?)null;
            transcript.color = customForeground ?? defaultTranscriptColor;
            input.textComponent.color = customForeground ?? defaultInputColor;
            if (prompt != null) prompt.color = customForeground ?? defaultPromptColor;
            completionHeading.color = customForeground ?? defaultHeadingColor;
            if (placeholder != null) placeholder.color = customForeground.HasValue ? Color.Lerp(foreground, Color.gray, 0.45f) : defaultPlaceholderColor;
            for (int i = 0; i < completionLabels.Length; i++)
            {
                completionLabels[i].fontSize = standardSize ? defaultCandidateSizes[i] : Mathf.Min(settings.fontSize, 30);
                completionLabels[i].color = customForeground ?? defaultCandidateColors[i];
            }
            transcriptLinks?.SetConsoleTextColor(customForeground);

            bool hasBackground = ColorUtility.TryParseHtmlString(settings.backgroundColor, out Color background);
            if (hasBackground && consoleBackground == null) BuildConsoleBackground();
            if (consoleBackground != null)
            {
                consoleBackground.gameObject.SetActive(hasBackground);
                if (hasBackground) consoleBackground.color = background;
            }
            if (log != null) log.color = hasBackground ? Color.clear : defaultLogBackground;
            if (field != null) field.color = hasBackground ? Color.Lerp(background, Color.white, 0.08f) : defaultInputBackground;
            if (panel != null) panel.color = hasBackground ? Color.Lerp(background, Color.white, 0.12f) : defaultCompletionBackground;
            responseLayouts.Clear(); responseLayoutWidth = -1;
            renderedTranscriptWidth = -1;
            QueueTranscriptScroll();
            appliedScreenSettings = settings;
            return true;
        }

        private void BuildConsoleBackground()
        {
            RectTransform field = (RectTransform)input.transform;
            RectTransform page = (RectTransform)field.parent;
            RectTransform log = (RectTransform)transcriptScroll.transform;
            RectTransform rect = MonitorWidgets.Rect("ConsoleBackground", page, Vector2.zero, Vector2.zero);
            rect.SetAsFirstSibling();
            rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(22, Mathf.Max(0, page.rect.height + field.offsetMin.y - 6));
            rect.offsetMax = new Vector2(-22, log.offsetMax.y + 4);
            consoleBackground = rect.gameObject.AddComponent<Image>();
            consoleBackground.raycastTarget = false;
            rect.gameObject.AddComponent<CrtMeshEffect>();
        }
    }
}
