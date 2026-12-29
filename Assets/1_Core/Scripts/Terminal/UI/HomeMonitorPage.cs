using System.Collections.Generic;
using Codetective.Operations;
using UnityEngine;
using UnityEngine.UI;

namespace Codetective.Terminal
{
    [DisallowMultipleComponent, RequireComponent(typeof(MonitorPage))]
    public sealed class HomeMonitorPage : MonoBehaviour, IMonitorPageContent
    {
        private MonitorPageHost host;
        private Font font;
        private RectTransform prompt, menu;
        private readonly List<string> destinations = new List<string>();

        public void Initialize(KernelRuntime runtime, Font typeface)
        {
            host = GetComponentInParent<MonitorPageHost>(); font = typeface;
            if (menu == null)
            {
                prompt = MonitorWidgets.Label(transform, font, Vector2.zero, new Vector2(1064, 58), "업무를 선택하세요.", 36).rectTransform;
                menu = MonitorWidgets.Rect("HomeMenu", transform, Vector2.zero, new Vector2(1064, 450));
            }
            RefreshMenu();
        }
        private void OnEnable() { if (menu != null) RefreshMenu(); }
        private void Update() { if (host != null && menu != null && destinations.Count != host.NavigationPages.Count) RefreshMenu(); }
        private void RefreshMenu()
        {
            IReadOnlyList<MonitorPage> pages = host.NavigationPages;
            if (destinations.Count == pages.Count) return;
            MonitorWidgets.ClearRows(menu);
            destinations.Clear();
            bool singleRow = pages.Count <= 3;
            int firstRow = singleRow ? pages.Count : (pages.Count + 1) / 2;
            prompt.anchoredPosition = new Vector2(28, singleRow ? -210 : -100);
            menu.anchoredPosition = prompt.anchoredPosition + new Vector2(0, -94);
            menu.sizeDelta = new Vector2(1064, singleRow ? 196 : 416);
            for (int i = 0; i < pages.Count; i++)
            {
                MonitorPage page = pages[i]; string id = page.Id; destinations.Add(id);
                bool top = i < firstRow;
                int columns = top ? firstRow : pages.Count - firstRow;
                float pitch = (menu.rect.width + 24) / columns;
                float width = pitch - 24;
                Button button = MonitorWidgets.Button(menu, font, new Vector2((top ? i : i - firstRow) * pitch, top ? 0 : -220),
                    new Vector2(width, 196), page.Title, () => host.ShowPage(id));
                Text title = button.GetComponentInChildren<Text>(true);
                title.rectTransform.anchoredPosition = new Vector2(24, -22); title.rectTransform.sizeDelta = new Vector2(width - 48, 52);
                title.fontSize = 36; title.alignment = TextAnchor.UpperLeft;
                MonitorWidgets.Label(button.transform, font, new Vector2(24, -100), new Vector2(width - 48, 76), Description(id), 23);
            }
        }
        private static string Description(string id)
        {
            switch (id)
            {
                case "kernel": return "명령창 · 권한 목록\n자료실 · 지도";
                case "clinic": return "인물 목록 · 상담 일지\n스케쥴";
                case "mail": return "커널 메일 · 상담소 메일\n예약 문의";
                default: return "열기";
            }
        }
    }
}
