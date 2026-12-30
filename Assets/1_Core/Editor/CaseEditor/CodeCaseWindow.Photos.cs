using System;
using System.IO;
using System.Linq;
using Codetective.Gameplay;
using Codetective.Operations;
using UnityEditor;
using UnityEngine;

namespace Codetective.CaseEditor
{
    public sealed partial class CodeCaseWindow
    {
        private Vector2 photoDragStart;
        private static readonly string[] PhotoOrientations = { "양쪽 모두", "수신 상태", "반전 후" };

        private PhotoInspection photoView;
        private CaseNode[] photoHits = Array.Empty<CaseNode>();
        private string photoResponseId;
        private int photoOrigin;
        private PhotoOrientation newOrientation;

        private void DrawPhotoWorkspace(CaseObject item, Rect area)
        {
            var source = item.fields?.FirstOrDefault(f => f?.code == "image")?.value?.text;
            var texture = string.IsNullOrEmpty(source) ? null : Resources.Load<Texture2D>(source);
            if (texture == null)
            {
                EditorGUILayout.HelpBox("오른쪽 사진 원본에 Resources 폴더의 이미지를 연결하세요.", MessageType.Info);
                return;
            }
            var responses = BranchPlan.PhotoResponses(item);
            if (materialPreview)
            {
                DrawPhotoMonitor(item, area, source, texture, responses);
                return;
            }

            if (photoResponseId == null) photoResponseId = responses.FirstOrDefault()?.id ?? "";
            int index = Array.FindIndex(responses, n => n.id == photoResponseId);
            using (new EditorGUILayout.HorizontalScope())
            {
                string[] names = responses.Select((n, i) => (i + 1) + "  " + n.DisplayName).Prepend("새 판독 영역").ToArray();
                index = EditorGUILayout.Popup(index + 1, names, GUILayout.MinWidth(0)) - 1;
                if (GUILayout.Button(new GUIContent("+", "드래그로 새 판독 영역 추가"), EditorStyles.miniButton, GUILayout.Width(26))) index = -1;
                photoResponseId = index < 0 ? "" : responses[index].id;
                using (new EditorGUI.DisabledScope(index < 0))
                    if (GUILayout.Button("응답으로 이동", EditorStyles.miniButton, GUILayout.Width(96)))
                    {
                        JumpToNode(responses[index]);
                        GUIUtility.ExitGUI();
                    }
            }

            CaseNode selected = index < 0 ? null : responses[index];
            CaseNode origin = null;
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("판독 방향", GUILayout.Width(64));
                PhotoOrientation current = selected?.response.photoRegion.orientation ?? newOrientation;
                var orientation = (PhotoOrientation)EditorGUILayout.Popup((int)current, PhotoOrientations, GUILayout.MinWidth(0));
                if (selected == null)
                {
                    newOrientation = orientation;
                    var origins = BranchPlan.PhotoOrigins(item);
                    if (origins.Length == 0)
                    {
                        GUILayout.Label("사진 획득 경로 필요", EditorStyles.miniLabel);
                    }
                    else
                    {
                        photoOrigin = Mathf.Clamp(photoOrigin, 0, origins.Length - 1);
                        if (origins.Length > 1)
                            photoOrigin = EditorGUILayout.Popup(photoOrigin, origins.Select(n => n.phase + " · " + n.DisplayName).ToArray(), GUILayout.MinWidth(0));
                        origin = origins[photoOrigin];
                    }
                }
                else if (orientation != current)
                    Change("Set photo orientation", () => selected.response.photoRegion.orientation = orientation);
            }

            PhotoRegion region = selected?.response.photoRegion ?? new PhotoRegion { orientation = newOrientation };
            bool flipped = region.orientation == PhotoOrientation.Flipped;
            bool mirror = item.photoMirrored != flipped;
            Rect frame = PhotoPreview.Draw(texture, mirror, area.width - 14, area.height - 70);
            foreach (var n in responses.Where(n => n != selected))
            {
                var other = n.response.photoRegion;
                if (!other.Valid || other.orientation != PhotoOrientation.Either && (other.orientation == PhotoOrientation.Flipped) != flipped) continue;
                InspectionPreview.Highlight(PhotoBox(frame, mirror, new Rect(other.x, other.y, other.width, other.height)), false);
            }
            if (selected == null && origin == null) return;
            if (!PhotoGesture(frame, mirror, new Rect(region.x, region.y, region.width, region.height), out Rect box)) return;
            region.x = box.x; region.y = box.y; region.width = box.width; region.height = box.height;
            if (selected != null)
                Change("Resize photo region", () => selected.response.photoRegion = region);
            else
            {
                string scope = GraphScope(origin);
                var at = NextColumn(origin, scope);
                Guard(() => Change("Add photo region", () =>
                {
                    var response = BranchPlan.AddPhotoRegion(item, origin, region, scope, at.x, at.y,
                        NodesInScope(scope).Concat(ExitsInScope(scope).Select(exit => exit.Layout)));
                    photoResponseId = response.id;
                }));
            }
        }

        private void DrawPhotoMonitor(CaseObject item, Rect area, string source, Texture2D texture, CaseNode[] responses)
        {
            if (photoView == null || photoView.Image != source || (photoView.Mirrored != photoView.Flipped) != item.photoMirrored)
            {
                photoView = new PhotoInspection(item.id, source, BranchPlan.Label(item.id), item.photoMirrored, "");
                ClearPhotoHits();
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("−")) photoView.ZoomAt(0.8f);
                if (GUILayout.Button("+")) photoView.ZoomAt(1.25f);
                if (GUILayout.Button(photoView.Flipped ? "수신 상태로" : "좌우 반전")) { photoView.Flip(); ClearPhotoHits(); }
                if (GUILayout.Button("처음")) { photoView.Reset(); ClearPhotoHits(); }
            }
            Rect frame = PhotoPreview.Draw(texture, photoView.Mirrored, area.width - 14, area.height - 80, photoView);
            int control = GUIUtility.GetControlID(FocusType.Passive, frame);
            Event e = Event.current;
            var cursor = Rect.PointToNormalized(frame, e.mousePosition);
            if (frame.Contains(e.mousePosition) && e.type == EventType.ScrollWheel)
            {
                photoView.ZoomAt(e.delta.y < 0 ? 1.25f : 0.8f, cursor.x, cursor.y);
                e.Use(); Repaint();
            }
            if (frame.Contains(e.mousePosition) && e.type == EventType.MouseDown && e.button == 0)
            {
                GUIUtility.hotControl = control;
                photoDragStart = e.mousePosition;
                e.Use();
            }
            if (GUIUtility.hotControl == control)
            {
                if (e.type == EventType.MouseDrag)
                {
                    photoView.Pan(e.delta.x / frame.width, e.delta.y / frame.height);
                    e.Use(); Repaint();
                }
                if (e.type == EventType.MouseUp)
                {
                    GUIUtility.hotControl = 0;
                    if (frame.Contains(e.mousePosition) && (photoDragStart - e.mousePosition).sqrMagnitude < 9)
                    {
                        var point = photoView.Source(cursor.x, cursor.y);
                        photoHits = responses.Where(n => n.response.photoRegion.Contains(point.X, point.Y, photoView.Flipped)).ToArray();
                        materialFeedback = photoHits.Length == 0 ? "이 부분에서 더 확인할 사항은 없습니다." :
                            "판독 후보 " + photoHits.Length + "개  ·  오른쪽에서 출력 문구를 확인하세요.";
                        inspectorScroll = Vector2.zero;
                    }
                    e.Use(); Repaint();
                }
            }
            EditorGUILayout.LabelField(materialFeedback, EditorStyles.wordWrappedLabel);
        }

        private void ClearPhotoHits()
        {
            materialFeedback = "";
            photoHits = Array.Empty<CaseNode>();
        }

        private void DrawPhotoAsset(CaseObject item, Datum image, Action<Datum> assign)
        {
            string key = image?.text;
            Texture2D texture = string.IsNullOrWhiteSpace(key) ? null : Resources.Load<Texture2D>(key);
            var next = (Texture2D)EditorGUILayout.ObjectField("사진 원본", texture, typeof(Texture2D), false);
            if (next != texture)
            {
                if (next == null) assign(null);
                else
                {
                    string path = AssetDatabase.GetAssetPath(next);
                    const string folder = "/Resources/";
                    int start = path.LastIndexOf(folder, StringComparison.Ordinal);
                    if (start < 0) SetStatus("Resources 폴더 안의 사진을 선택하세요.", MessageType.Warning);
                    else assign(Datum.Text(Path.ChangeExtension(path.Substring(start + folder.Length), null)));
                }
            }
            if (texture == null)
            {
                EditorGUILayout.HelpBox(string.IsNullOrEmpty(key) ? "Resources 폴더의 이미지 파일을 연결하세요." :
                    "사진 파일을 찾을 수 없습니다. " + key, MessageType.Info);
                return;
            }
            bool mirror = EditorGUILayout.Toggle("좌우 반전 수신", item.photoMirrored);
            if (mirror != item.photoMirrored) Change("Set received photo orientation", () => item.photoMirrored = mirror);
            if (materialView == MaterialView.Photo) return;
            PhotoPreview.Draw(texture, item.photoMirrored, inspectorContentWidth, 204);
            EditorGUILayout.HelpBox("정보 획득에서 이미지를 공개하세요. 살펴보기 명령의 각 응답에 조사 영역을 지정할 수 있습니다.", MessageType.Info);
        }

        private void DrawPhotoRegion(SerializedProperty property, string id)
        {
            CaseObject item = document.objects.Find(o => o.id == id);
            string key = item?.fields?.FirstOrDefault(f => f.code == "image")?.value?.text;
            Texture2D image = string.IsNullOrWhiteSpace(key) ? null : Resources.Load<Texture2D>(key);
            if (image == null)
            {
                EditorGUILayout.HelpBox("사진 자료에 원본 이미지를 먼저 연결하세요.", MessageType.Warning);
                return;
            }
            if (!item.shared && GUILayout.Button("사진 판독 화면 열기"))
            {
                string response = selectedNode;
                OpenMaterial(MaterialView.Photo, item);
                photoResponseId = response;
                GUIUtility.ExitGUI();
            }
            var mode = property.FindPropertyRelative("orientation");
            int side = EditorGUILayout.Popup("판독 방향", mode.enumValueIndex, PhotoOrientations);
            if (mode.enumValueIndex != side) mode.enumValueIndex = side;
            bool mirror = item.photoMirrored != (side == (int)PhotoOrientation.Flipped);
            EditorGUILayout.LabelField("사진 위를 드래그해 조사할 범위를 지정하세요.", EditorStyles.wordWrappedMiniLabel);
            Rect frame = PhotoPreview.Draw(image, mirror, inspectorContentWidth, 360);
            var x = property.FindPropertyRelative("x");
            var y = property.FindPropertyRelative("y");
            var w = property.FindPropertyRelative("width");
            var h = property.FindPropertyRelative("height");
            if (!PhotoGesture(frame, mirror, new Rect(x.floatValue, y.floatValue, w.floatValue, h.floatValue), out Rect region)) return;
            x.floatValue = region.x; y.floatValue = region.y;
            w.floatValue = region.width; h.floatValue = region.height;
            GUI.changed = true;
        }

        private static Rect PhotoBox(Rect frame, bool mirror, Rect region)
        {
            if (mirror) region.x = 1 - region.xMax;
            return new Rect(Rect.NormalizedToPoint(frame, region.min), Vector2.Scale(frame.size, region.size));
        }

        private bool PhotoGesture(Rect frame, bool mirror, Rect current, out Rect region)
        {
            region = current;
            bool changed = false;
            int control = GUIUtility.GetControlID(FocusType.Passive, frame);
            Event e = Event.current;
            Vector2 cursor = Rect.PointToNormalized(frame, e.mousePosition);
            if (mirror) cursor.x = 1 - cursor.x;
            if (e.type == EventType.MouseDown && e.button == 0 && inspectorPointerVisible && frame.Contains(e.mousePosition))
            {
                GUIUtility.hotControl = control;
                photoDragStart = cursor;
                e.Use();
            }
            if (GUIUtility.hotControl == control)
            {
                Vector2 a = Vector2.Min(photoDragStart, cursor), b = Vector2.Max(photoDragStart, cursor);
                region = Rect.MinMaxRect(a.x, a.y, b.x, b.y);
                if (e.type == EventType.MouseUp)
                {
                    GUIUtility.hotControl = 0;
                    changed = region.width * frame.width >= 3 && region.height * frame.height >= 3;
                    e.Use();
                }
                else if (e.type == EventType.MouseDrag) { e.Use(); Repaint(); }
            }
            if (region.width > 0 && region.height > 0)
                InspectionPreview.Highlight(PhotoBox(frame, mirror, region), true);
            return changed;
        }
    }

    internal static class PhotoPreview
    {
        public static Rect Draw(Texture2D image, bool mirror, float width, float maxHeight, PhotoInspection view = null)
        {
            float ratio = (float)image.width / image.height;
            float height = Mathf.Clamp((width - 12) / ratio, 40, maxHeight);
            var row = EditorGUILayout.GetControlRect(false, height, GUILayout.MinWidth(0), GUILayout.ExpandWidth(true));
            var rect = new Rect(Vector2.zero, new Vector2(ratio, 1) * Mathf.Min(row.width / ratio, row.height));
            rect.center = row.center;
            var uv = new Rect(mirror ? 1 : 0, 0, mirror ? -1 : 1, 1);
            if (view != null)
            {
                var tl = view.Source(0, 0); var br = view.Source(1, 1);
                uv = new Rect(tl.X, 1 - br.Y, br.X - tl.X, br.Y - tl.Y);
            }
            Color saved = GUI.color;
            GUI.color = new Color(0.61f, 0.94f, 0.68f);
            GUI.DrawTextureWithTexCoords(rect, image, uv);
            GUI.color = saved;
            return rect;
        }
    }
}
