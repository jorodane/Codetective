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
            Rect region = new Rect(x.floatValue, y.floatValue, w.floatValue, h.floatValue);
            int control = GUIUtility.GetControlID(FocusType.Passive, frame);
            Event e = Event.current;
            Vector2 cursor = Rect.PointToNormalized(frame, e.mousePosition);
            if (mirror) cursor.x = 1 - cursor.x;
            if (e.type == EventType.MouseDown && e.button == 0 && frame.Contains(e.mousePosition))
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
                    if (region.width * frame.width >= 3 && region.height * frame.height >= 3)
                    {
                        x.floatValue = region.x; y.floatValue = region.y;
                        w.floatValue = region.width; h.floatValue = region.height;
                        GUI.changed = true;
                    }
                    e.Use();
                }
                else if (e.type == EventType.MouseDrag) { e.Use(); Repaint(); }
            }
            if (region.width <= 0 || region.height <= 0) return;
            if (mirror) region.x = 1 - region.xMax;
            Rect box = new Rect(Rect.NormalizedToPoint(frame, region.min), Vector2.Scale(frame.size, region.size));
            Color edge = new Color(0.98f, 0.78f, 0.26f);
            EditorGUI.DrawRect(box, new Color(edge.r, edge.g, edge.b, 0.16f));
            EditorGUI.DrawRect(new Rect(box.x, box.y, box.width, 2), edge);
            EditorGUI.DrawRect(new Rect(box.x, box.yMax - 2, box.width, 2), edge);
            EditorGUI.DrawRect(new Rect(box.x, box.y, 2, box.height), edge);
            EditorGUI.DrawRect(new Rect(box.xMax - 2, box.y, 2, box.height), edge);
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
