using System.Collections.Generic;
using Codetective.Interaction;
using Codetective.Presentation;
using UnityEngine;
using UnityEngine.Rendering;

namespace Codetective.Gameplay
{
    // One depth-tested mesh for the small, unlit details in the consultation room.
    // It lives outside the props so it never counts towards pickup or outline bounds.
    [DefaultExecutionOrder(190)]
    internal sealed class RoomAtmosphere : MonoBehaviour
    {
        private readonly List<Vector3> vertices = new List<Vector3>(640);
        private readonly List<Color> colors = new List<Color>(640);
        private readonly List<Vector2> mask = new List<Vector2>(640);
        private readonly List<int> triangles = new List<int>(960);
        private readonly Transform[] travelling = new Transform[2];
        private readonly string[] mounted = new string[2];
        private readonly float[] access = new float[2];
        private readonly Renderer[] drinks = new Renderer[2];
        private Camera eye;
        private KernelGameController game;
        private Transform terminal, platter, desk;
        private Light sun;
        private Color sunlight;
        private float intensity, spin, speed, elapsed, level;
        private Mesh mesh;
        private Material material;

        public void Initialize(KernelGameController controller, Transform body, Transform record, Transform tabletop,
            Light[] lights, GameObject coffee, Transform guest)
        {
            game = controller;
            terminal = body;
            platter = record;
            desk = tabletop;
            eye = game.Carry.ViewCamera;
            var shader = Resources.Load<Shader>("RoomAtmosphere");
            if (shader == null || eye == null) { enabled = false; return; }
            material = new Material(shader) { name = "Room light and vapour" };
            mesh = new Mesh { name = "Room detail" };
            mesh.MarkDynamic();
            gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            var display = gameObject.AddComponent<MeshRenderer>();
            display.sharedMaterial = material;
            display.shadowCastingMode = ShadowCastingMode.Off;
            display.receiveShadows = false;
            display.lightProbeUsage = LightProbeUsage.Off;
            foreach (var light in lights)
            {
                if (light == null || light.type != LightType.Directional) continue;
                sun = light; sunlight = light.color; intensity = light.intensity;
                break;
            }
            drinks[0] = Liquid(coffee != null ? coffee.transform : null);
            drinks[1] = Liquid(guest);
            mounted[0] = game.Runtime.MountedId(false);
            mounted[1] = game.Runtime.MountedId(true);
        }

        private static Renderer Liquid(Transform cup)
        {
            if (cup != null)
                foreach (var surface in cup.GetComponentsInChildren<Renderer>(true))
                    if (surface.name.StartsWith("Tea_")) return surface;
            return null;
        }

        // The flat lip of Terminal.fbx spans local Y .110 to .118 at Z .0366.
        // Keep the slot, rim and indicator on that face above the sloped keyboard.
        private static Vector3 Slot(int i) => new Vector3(i == 0 ? .068f : -.084f, .114f, .037f);

        public void Insert(HoldableItem disk, bool program)
        {
            if (!isActiveAndEnabled || terminal == null || !PresentationMotion.Enabled) return;
            int i = program ? 1 : 0;
            ClearDisk(i);
            var visual = travelling[i] = game.Carry.CopyVisual(disk);
            if (visual == null) return;
            Vector3 start = visual.position;
            Quaternion from = visual.rotation;
            float depth = program ? .052f : .072f;
            MotionCue.Play(visual, .49f, t =>
            {
                if (visual == null) return;
                if (terminal == null || t >= 1) { ClearDisk(i); return; }
                float aim = PresentationMotion.Ease(t / .56f);
                float feed = PresentationMotion.Ease((t - .56f) / .44f);
                Vector3 end = terminal.TransformPoint(Slot(i) + Vector3.forward * (depth * (1 - 2 * feed)));
                visual.position = Vector3.Lerp(start, end, aim) + Vector3.up * (.06f * PresentationMotion.Pulse(aim));
                visual.rotation = Quaternion.Slerp(from, terminal.rotation, aim);
            });
        }

        private void ClearDisk(int i)
        {
            Transform visual = travelling[i];
            travelling[i] = null;
            if (visual == null) return;
            visual.gameObject.SetActive(false);
            ProfileModelUtility.Dispose(visual.gameObject);
        }

        private void LateUpdate()
        {
            if (mesh == null || eye == null || game == null) return;
            float dt = Time.deltaTime;
            if (dt == 0 && mesh.vertexCount > 0 && level == (game.IsSessionActive ? PresentationMotion.Strength : 0)) return;
            elapsed += dt;
            level = game.IsSessionActive ? PresentationMotion.Strength : 0;
            vertices.Clear(); colors.Clear(); mask.Clear(); triangles.Clear();
            float evening = PresentationMotion.Ease(((float)game.Runtime.Minute - 15 * 60) / 225) * level;
            if (sun != null)
            {
                sun.color = Color.Lerp(sunlight, new Color(1, .67f, .48f), evening * .6f);
                sun.intensity = intensity * (1 - evening * .46f);
            }
            if (terminal != null) { Drive(0); Drive(1); }
            if (level > 0)
            {
                if (desk != null && sun != null && sun.enabled) Dust(desk.position, 1 - evening * .6f);
                foreach (var surface in drinks)
                    if (surface != null && surface.enabled && surface.gameObject.activeInHierarchy && surface.gameObject.layer == gameObject.layer)
                        Steam(surface.bounds.center);
                if (platter != null) Record(dt);
                if (game.Visits != null)
                {
                    Acknowledge(game.Visits.GiftGlint);
                    Acknowledge(game.Visits.CupGlint);
                }
            }
            mesh.Clear();
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetUVs(0, mask);
            mesh.SetTriangles(triangles, 0);
        }

        private void Drive(int i)
        {
            string id = game.Runtime.MountedId(i == 1);
            if (mounted[i] != id)
            {
                mounted[i] = id;
                access[i] = elapsed + .85f;
                if (string.IsNullOrEmpty(id)) ClearDisk(i);
            }
            Vector3 p = Slot(i);
            float width = i == 0 ? .145f : .103f;
            void Plate(float x, float y, float w, float h, Color color)
            {
                Vector3 center = terminal.TransformPoint(p + new Vector3(x, y, 0));
                Quad(center, terminal.right * (w * .5f), terminal.up * (h * .5f), color, Vector2.zero);
            }
            Plate(-.005f, 0, width + .017f, .008f, new Color32(76, 64, 48, 255));
            Plate(-.005f, 0, width + .015f, .007f, new Color32(40, 34, 28, 255));
            Plate(0, .0031f, width, .0008f, new Color32(150, 134, 98, 255));
            Plate(0, 0, width, .0056f, new Color32(10, 10, 8, 255));
            bool busy = elapsed < access[i] || (i == 1 && game.Runtime.ProgramRamKB > 0);
            float pulse = busy && Mathf.Repeat(elapsed * 6, 1) < .63f ? level : 0;
            Color led = string.IsNullOrEmpty(id) ? new Color32(54, 49, 33, 255) : new Color32(125, 177, 91, 255);
            Plate(-width * .5f - .007f, 0, .007f, .003f, Color.Lerp(led, new Color(1, .78f, .28f), pulse));
        }

        private void Dust(Vector3 center, float light)
        {
            for (int i = 1; i <= 36; i++)
            {
                float f = i * 2.39996f, t = elapsed * (.17f + i % 4 * .024f);
                float y = Mathf.Repeat(i * .618f + t * .052f, 1);
                Vector3 p = center + new Vector3(.55f * Mathf.Cos(f) + .035f * Mathf.Sin(t + f),
                    .10f + y * .75f, .33f * Mathf.Sin(f) + .05f * Mathf.Sin(t * .7f));
                float r = .0012f + .0005f * (i % 3);
                float opacity = light * level * PresentationMotion.Pulse(y) * (.19f + .11f * Mathf.Sin(f + 2 * t));
                Quad(p, eye.transform.right * r, eye.transform.up * r, new Color(1, .87f, .59f, opacity), Vector2.one);
            }
        }

        private void Acknowledge(HandoffGlint glint)
        {
            float t = glint.Phase;
            if (t <= 0) return;
            Transform view = eye.transform;
            Vector3 origin = glint.Point + view.up * .018f - view.forward * .045f;
            float spread = 1 - (1 - t) * (1 - t);
            float pulse = PresentationMotion.Pulse(spread);
            Color brass = new Color(1, .84f, .52f, .88f * level * pulse);
            for (int i = -1; i <= 1; ++i)
            {
                Vector3 ray = (view.up + view.right * (.82f * i)).normalized;
                Vector3 center = origin + ray * (.018f + .023f * spread);
                Vector3 half = ray * ((i == 0 ? .013f : .009f) * pulse);
                Quad(center, Vector3.Cross(ray, view.forward) * .003f, half, brass, Vector2.one);
            }
        }

        private void Steam(Vector3 center)
        {
            Vector3 right = eye.transform.right;
            for (int w = 0; w < 2; ++w)
            {
                float phase = elapsed * 2 + w * 3.14f;
                for (int k = 0; k <= 14; ++k)
                {
                    float f = k / 14f;
                    Vector3 p = center + Vector3.up * (.003f + .127f * f)
                        + right * ((w - .5f) * .022f + (.003f + .009f * f) * Mathf.Sin(phase - f * 8));
                    float a = .095f * level * PresentationMotion.Pulse(f) * (.75f + .25f * Mathf.Sin(phase - f * 5));
                    Color tint = new Color(.98f, .94f, .86f, a);
                    Vector3 half = right * (.006f + f * .016f);
                    Vertex(p - half, tint, Vector2.left);
                    Vertex(p + half, tint, Vector2.right);
                    if (k > 0) Join();
                }
            }
        }

        // The imported cabinet and disc are a single LOD mesh. Rotate glints
        // along the grooves, leaving the needle and the horn stationary.
        private void Record(float delta)
        {
            speed = Mathf.MoveTowards(speed, game.CurrentView == "gramophone" ? 1 : 0, delta * 1.6f);
            if (speed <= 0) return;
            spin = Mathf.Repeat(spin + speed * delta * 3.49f, Mathf.PI * 2);
            for (int i = 0; i < 5; i++)
                for (int j = 0; j <= 12; j++)
                {
                    float angle = spin + i * 2.41f + j * .068f;
                    float r = .081f + .018f * i;
                    Vector3 radial = new Vector3(Mathf.Cos(angle), 0, -Mathf.Sin(angle));
                    Vector3 p = Vector3.up * .2908f + radial * r;
                    Color tint = new Color(.94f, .77f, .53f, .25f * level * speed * PresentationMotion.Pulse(j / 12f));
                    Vertex(platter.TransformPoint(p), tint, Vector2.zero);
                    Vertex(platter.TransformPoint(p + radial * .0025f), tint, Vector2.zero);
                    if (j > 0) Join();
                }
        }

        private void Quad(Vector3 p, Vector3 x, Vector3 y, Color color, Vector2 uv)
        {
            Vertex(p - x - y, color, -uv);
            Vertex(p + x - y, color, new Vector2(uv.x, -uv.y));
            Vertex(p - x + y, color, new Vector2(-uv.x, uv.y));
            Vertex(p + x + y, color, uv);
            Join();
        }

        private void Vertex(Vector3 point, Color tint, Vector2 uv)
        {
            vertices.Add(transform.InverseTransformPoint(point));
            colors.Add(tint);
            mask.Add(uv);
        }

        private void Join()
        {
            int a = vertices.Count - 4;
            triangles.Add(a); triangles.Add(a + 1); triangles.Add(a + 2);
            triangles.Add(a + 2); triangles.Add(a + 1); triangles.Add(a + 3);
        }

        private void OnDestroy()
        {
            ClearDisk(0); ClearDisk(1);
            if (sun != null) { sun.color = sunlight; sun.intensity = intensity; }
            ProfileModelUtility.Dispose(mesh);
            ProfileModelUtility.Dispose(material);
        }
    }
}
