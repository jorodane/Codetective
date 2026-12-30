using Codetective.Presentation;
using System;
using System.Linq;
using Codetective.Operations;
using Codetective.Room;
using UnityEngine;
using UnityEngine.UI;

namespace Codetective.Terminal
{
    /// <summary>The right-hand person list. Profile content is printed on the authored desk sheet.</summary>
    public sealed class ProfileArchiveView : MonoBehaviour
    {
        private KernelRuntime runtime;
        private Font font;
        private Func<string, bool> select;
        private Func<string> current;
        private Func<bool> allowed;
        private ScrollRect scroll;
        private RectTransform rows;
        private Vector2 archivePosition, archiveSize;
        private float viewportHeight = 410f;
        private int rowCount;
        private int revision = -1;
        private string listKey, lastSelected;
        private bool lastAllowed;
        public string SelectedProfileId => current?.Invoke();
        public bool IsVisible => isActiveAndEnabled;
        public void Initialize(KernelRuntime world, Font typeface, Func<string, bool> choose, Func<string> selected, Func<bool> canChoose, Action close)
        {
            runtime = world; font = typeface != null ? typeface : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            select = choose; current = selected; allowed = canChoose;
            RectTransform archive = (RectTransform)transform;
            archivePosition = archive.anchoredPosition; archiveSize = archive.sizeDelta;
            RoomSurface.Folio(archive);
            Text heading = Label(transform, new Vector2(16, -18), new Vector2(126, 36), "인물 파일", 23);
            heading.alignment = TextAnchor.MiddleLeft;
            heading.color = RoomSurface.Rust;
            RectTransform closeRect = MonitorWidgets.Rect("Close", archive, new Vector2(148, -18), new Vector2(60, 36));
            Text closeLabel = Label(closeRect, Vector2.zero, closeRect.sizeDelta, "닫기", 17);
            closeLabel.alignment = TextAnchor.MiddleCenter;
            var closeButton = RoomButton.Attach(closeRect, closeLabel, RoomFinish.PaperKey, close);
            closeButton.navigation = new Navigation { mode = Navigation.Mode.None };
            RoomSurface.Rule(archive, new Vector2(15, -62), new Vector2(220, 1), RoomSurface.Bronze);
            Label(transform, new Vector2(16, -71), new Vector2(220, 25), "이름을 눌러 서류 열람", 16);
            RectTransform viewport = MonitorWidgets.Rect("People", transform, new Vector2(12, -108), new Vector2(226, 410));
            viewport.gameObject.AddComponent<Image>().color = Color.clear; viewport.gameObject.AddComponent<RectMask2D>();
            scroll = viewport.gameObject.AddComponent<ScrollRect>(); scroll.viewport = viewport; scroll.horizontal = false;
            scroll.scrollSensitivity = 30; scroll.movementType = ScrollRect.MovementType.Clamped;
            rows = MonitorWidgets.Rect("AcquiredProfiles", viewport, Vector2.zero, new Vector2(214, 410)); scroll.content = rows;
            RoomSurface.MarkScroll(scroll);
            gameObject.SetActive(false);
        }
        public void Show()
        {
            if (runtime == null) return;
            bool opening = !gameObject.activeSelf;
            gameObject.SetActive(true);
            revision = -1;
            Refresh();
            if (opening) MotionCue.Enter((RectTransform)transform, .15f, .99f);
        }
        public void Hide() => gameObject.SetActive(false);
        public void SetTopInset(float inset)
        {
            float shift = Mathf.Clamp(inset + archivePosition.y, 0f, 310f);
            float height = 410f - shift;
            if (Mathf.Approximately(viewportHeight, height)) return;
            viewportHeight = height;
            RectTransform archive = (RectTransform)transform;
            archive.anchoredPosition = archivePosition - Vector2.up * shift;
            archive.sizeDelta = archiveSize - Vector2.up * shift;
            scroll.viewport.sizeDelta = new Vector2(226, viewportHeight);
            rows.sizeDelta = new Vector2(214, Mathf.Max(viewportHeight, rowCount * 54));
        }
        public bool SelectProfile(string id)
        {
            if (!IsVisible || runtime == null || !(allowed?.Invoke() ?? false) || !runtime.VisibleProfileIds.Contains(id)) return false;
            bool accepted = select?.Invoke(id) ?? false; Refresh(); return accepted;
        }
        private void Update()
        {
            if (runtime != null && (revision != runtime.Revision || lastSelected != SelectedProfileId || lastAllowed != (allowed?.Invoke() ?? false))) Refresh();
        }
        public void Refresh()
        {
            if (runtime == null || !IsVisible) return;
            string[] ids = runtime.VisibleProfileIds.OrderBy(id => id == "kernel" ? 0 : 1).ThenBy(ProfileLabel, StringComparer.Ordinal).ToArray();
            string key = string.Join("\n", ids.Select(id => id + ":" + ProfileLabel(id)));
            if (listKey != key)
            {
                float position = scroll.verticalNormalizedPosition;
                for (int i = rows.childCount - 1; i >= 0; i--) { GameObject old = rows.GetChild(i).gameObject; old.SetActive(false); if (Application.isPlaying) Destroy(old); else DestroyImmediate(old); }
                for (int i = 0; i < ids.Length; i++)
                {
                    string id = ids[i]; RectTransform rect = MonitorWidgets.Rect("Profile_" + id, rows, new Vector2(0, -i * 54), new Vector2(214, 46));
                    Text label = Label(rect, new Vector2(12, -4), new Vector2(190, 38), ProfileLabel(id), 20);
                    label.alignment = TextAnchor.MiddleLeft;
                    ConsoleTypography.Fit(label, 14);
                    var button = RoomButton.Attach(rect, label, RoomFinish.PaperKey, () => SelectProfile(id));
                    button.navigation = new Navigation { mode = Navigation.Mode.None };
                }
                rowCount = ids.Length;
                rows.sizeDelta = new Vector2(214, Mathf.Max(viewportHeight, rowCount * 54)); scroll.verticalNormalizedPosition = position; listKey = key;
            }
            lastSelected = SelectedProfileId; lastAllowed = allowed?.Invoke() ?? false;
            foreach (RoomButton button in rows.GetComponentsInChildren<RoomButton>())
            {
                button.interactable = lastAllowed;
                button.SetFinish(button.name == "Profile_" + lastSelected ? RoomFinish.Seal : RoomFinish.PaperKey);
            }
            revision = runtime.Revision;
        }
        private string ProfileLabel(string id) => ProfileFormView.ListName(runtime.ProfileCard(id));
        private Text Label(Transform parent, Vector2 position, Vector2 size, string value, int fontSize)
        {
            Text label = MonitorWidgets.Rect("Label", parent, position, size).gameObject.AddComponent<Text>();
            label.font = font; label.fontSize = fontSize; label.text = value; label.color = RoomSurface.Ink;
            label.supportRichText = false; label.raycastTarget = false;
            return label;
        }
    }
}
