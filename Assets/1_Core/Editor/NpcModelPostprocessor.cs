using System;
using UnityEditor;
using UnityEngine;

namespace Codetective.EditorTools
{
    public sealed class NpcModelPostprocessor : AssetPostprocessor
    {
        private const string ModelFolder = "Assets/npc_casual_set_00/Mesh/";

        public override uint GetVersion() => 2;

        private void OnPostprocessModel(GameObject model)
        {
            if (!assetPath.StartsWith(ModelFolder, StringComparison.Ordinal) ||
                !assetPath.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase))
                return;

            foreach (var renderer in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                // These models are posed in the scene, outside their imported bind-pose bounds.
                // Recompute skinned bounds even when the old bounds leave a close-up camera's view.
                renderer.updateWhenOffscreen = true;
                renderer.allowOcclusionWhenDynamic = false;
                if (assetPath.StartsWith(ModelFolder + "npc_csl_00_character_", StringComparison.Ordinal) &&
                    renderer.name.EndsWith("_head2_lod0", StringComparison.Ordinal))
                    AddExpressions(renderer);
            }
        }

        // The four modular heads use the same landmarks relative to Head.
        // Append channels at import, preserving all existing customization indices.
        // Runtime builds can keep the source FBX meshes non-readable.
        private static void AddExpressions(SkinnedMeshRenderer skin)
        {
            Mesh mesh = skin.sharedMesh;
            int head = Array.FindIndex(skin.bones, bone => bone != null && bone.name == "Head");
            if (mesh == null || head < 0 || head >= mesh.bindposes.Length || mesh.GetBlendShapeIndex("ClinicSpeak") >= 0) return;
            Matrix4x4 local = mesh.bindposes[head], inverse = local.inverse;
            Vector3[] vertices = mesh.vertices;
            var blink = new Vector3[vertices.Length];
            var speech = new Vector3[vertices.Length];
            for (int i = 0; i < vertices.Length; i++)
            {
                Vector3 p = local.MultiplyPoint3x4(vertices[i]);
                float x = Mathf.Abs(p.x);
                float jaw = Mathf.InverseLerp(.004f, -.006f, p.y) * Mathf.InverseLerp(-.085f, -.046f, p.y)
                    * Mathf.InverseLerp(.055f, .106f, p.z) * Mathf.InverseLerp(.057f, .018f, x);
                speech[i] = inverse.MultiplyVector(new Vector3(0, -.011f, -.002f) * jaw);

                float lid = Mathf.InverseLerp(.070f, .09f, p.z) * Mathf.InverseLerp(.027f, .014f, Mathf.Abs(x - .032f))
                    * Mathf.InverseLerp(.016f, .007f, Mathf.Abs(p.y - .069f));
                blink[i] = inverse.MultiplyVector(Vector3.up * ((.067f - p.y) * lid));
            }
            mesh.AddBlendShapeFrame("ClinicSpeak", 100, speech, null, null);
            mesh.AddBlendShapeFrame("ClinicBlink", 100, blink, null, null);
        }
    }
}
