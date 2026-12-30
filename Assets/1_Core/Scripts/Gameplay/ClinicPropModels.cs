using UnityEngine;

namespace Codetective.Gameplay
{
    // Mesh-only assets. The scene item owns the collider, label, save ID and inspection controls.
    internal static class ClinicPropModels
    {
        public static bool TryAttach(Transform item, string name)
        {
            var prefab = Resources.Load<GameObject>("ClinicProps/" + name);
            if (prefab == null) return false;

            Transform model = Object.Instantiate(prefab, item, false).transform;
            model.name = name;
            model.localPosition = Vector3.zero;
            Transform up = model.Find("PivotUp");
            Transform back = model.Find("PivotBack");
            if (up == null || back == null)
            {
                model.gameObject.SetActive(false);
                ProfileModelUtility.Dispose(model.gameObject);
                return false;
            }

            // The two 100 mm axes travel through the same FBX unit and axis conversion as the meshes.
            // Keep the printed face at +Y and the top of the label at +Z in the item's local space.
            Vector3 forward = item.InverseTransformPoint(back.position);
            Vector3 normal = item.InverseTransformPoint(up.position);
            model.localRotation = Quaternion.Inverse(Quaternion.LookRotation(forward, normal)) * model.localRotation;
            model.localScale *= 0.1f / forward.magnitude;
            return true;
        }

        public static Transform CoffeeAt(Transform original)
        {
            var cup = new GameObject("GuestCoffee").transform;
            if (!TryAttach(cup, "Coffee"))
            {
                ProfileModelUtility.Dispose(cup.gameObject);
                return original;
            }

            Vector3 position = original.position;
            if (original.TryGetComponent(out Renderer saucer)) position.y = saucer.bounds.min.y;
            cup.SetPositionAndRotation(position, original.rotation);
            cup.SetParent(original.parent, true);
            cup.gameObject.SetActive(original.gameObject.activeSelf);
            original.gameObject.SetActive(false);
            return cup;
        }
    }
}
