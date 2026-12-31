using System.Linq;
using Codetective.CameraViews;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Codetective.Tests.CameraViews
{
    public sealed class RoomFramingTests
    {
        private const string Path = "Assets/1_Core/Scenes/MainScene/MainScene.unity";
        private Scene room;
        private bool openedRoom;
        private Camera camera;
        private Transform stage;
        private CameraAngleController views;

        [OneTimeSetUp]
        public void OpenRoom()
        {
            room = SceneManager.GetSceneByPath(Path);
            openedRoom = !room.isLoaded;
            if (openedRoom) room = EditorSceneManager.OpenScene(Path, OpenSceneMode.Additive);
            // Never move the user's camera when the scene is already open.
            var eye = new GameObject("Framing check") { hideFlags = HideFlags.HideAndDontSave };
            camera = eye.AddComponent<Camera>();
            camera.enabled = false;
            GameObject[] roots = room.GetRootGameObjects();
            stage = roots.Single(o => o.name == "ConsultationStage").transform;
            views = roots.SelectMany(o => o.GetComponentsInChildren<CameraAngleController>(true)).Single();
        }

        [OneTimeTearDown]
        public void CloseRoom()
        {
            if (camera != null) Object.DestroyImmediate(camera.gameObject);
            if (openedRoom && room.IsValid()) EditorSceneManager.CloseScene(room, true);
        }

        private Renderer Model(string path)
        {
            Transform model = stage.Find(path);
            Assert.That(model, Is.Not.Null, path);
            return model.GetComponent<Renderer>();
        }

        [Test]
        public void DeskObjectsRestOnTheSurfaceAndLeaveTheProfileClear()
        {
            float top = Model("Desk/Desk_big").bounds.max.y;
            foreach (string item in new[] { "Desk/Terminal", "Desk/Magnifier" })
                Assert.That(Model(item).bounds.min.y, Is.EqualTo(top).Within(.002f), item);
            Assert.That(Model("Desk/Pen").bounds.max.x, Is.LessThan(Model("Desk/Papper_Sheet_1").bounds.min.x));
        }

        [TestCase(4, 3)]
        [TestCase(16, 9)]
        [TestCase(21, 9)]
        public void SubjectsStayVisibleBesideTheRoomInterface(int width, int height)
        {
            camera.nearClipPlane = views.ControlledCamera.nearClipPlane;
            camera.aspect = (float)width / height;
            // The room canvas expands from 1280 x 720. Reserve the 570-wide panel and its right margin.
            float panelLeft = 1f - 588f / Mathf.Max(1280f, 720f * camera.aspect);
            Frame("clock", "Clock", panelLeft);
            Frame("clock", "DailyCalender", panelLeft);
            Frame("portrait", "Poster", panelLeft);
            Frame("profile", "Desk/Papper_Sheet_1", .78f);
            Frame("drawer", "Desk/Desk_big", 1f);
            Frame("gramophone", "Desk/Terminal", 1f);
            Frame("gramophone", "Gramophone/SM_Music_LOD0", 1f);

            var corners = new Vector3[4];
            var screen = (RectTransform)stage.Find("Desk/Terminal/ScreenCanvas/TerminalPanel");
            screen.GetWorldCorners(corners);
            foreach (string id in new[] { "overview", "monitor", "counsel", "gramophone" })
            {
                Move(id);
                foreach (Vector3 corner in corners) CheckPoint(corner, id + " terminal", .97f);
                float center = camera.WorldToViewportPoint(screen.position).x;
                if (id == "gramophone") Assert.That(center, Is.LessThan(.45f), id);
                else Assert.That(center, Is.GreaterThan(.55f), id);
            }

            // Looking away from the terminal is a deliberate action. Only the rim should
            // intrude at rest, even when there is room to show the whole gramophone.
            Move("overview");
            Vector3 gramophone = Model("Gramophone/SM_Music_LOD0").bounds.center;
            Assert.That(camera.WorldToViewportPoint(gramophone).x, Is.GreaterThan(1f));
            Move("monitor");
            Assert.That(camera.ViewportPointToRay(new Vector3(.5f, 1f, 0f)).direction.y, Is.LessThan(.04f),
                "A narrower window should not lift the top of the frame towards the guest's face.");

            void Move(string id)
            {
                CameraAnglePreset angle = views.AngleSet.Get(views.AngleSet.FindId(id));
                Assert.That(angle, Is.Not.Null, id);
                Pose pose = angle.PoseFor(camera.aspect);
                camera.transform.SetPositionAndRotation(pose.position, pose.rotation);
                camera.fieldOfView = angle.FieldOfViewFor(camera.aspect);
            }

            void Frame(string id, string path, float right)
            {
                Move(id);
                Renderer model = Model(path);
                Bounds bounds = model.localBounds;
                for (int i = 0; i < 8; i++)
                {
                    var sign = new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1);
                    Vector3 point = bounds.center + Vector3.Scale(sign, bounds.extents);
                    CheckPoint(model.transform.TransformPoint(point), path, right);
                }
            }

            void CheckPoint(Vector3 point, string path, float right)
            {
                Vector3 p = camera.WorldToViewportPoint(point);
                Assert.That(p.z, Is.GreaterThan(camera.nearClipPlane), path);
                Assert.That(p.x, Is.InRange(0f, right), path);
                Assert.That(p.y, Is.InRange(0f, 1f), path);
            }
        }
    }
}
