using UnityEngine;
using UnityEngine.UI;

namespace Codetective.Terminal
{
    public static class ConsoleTypography
    {
        public static void Fit(Text label, int minimum)
        {
            label.resizeTextForBestFit = true;
            label.resizeTextMaxSize = label.fontSize;
            label.resizeTextMinSize = Mathf.Min(minimum, label.fontSize);
        }
    }
}
