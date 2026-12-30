using Codetective.Interaction;
using Codetective.Operations;
using UnityEngine;

namespace Codetective.Gameplay
{
    // One holdable per physical item. A field alias never creates another scene object.
    internal sealed partial class ClinicItem : LabeledDeskItem
    {
        private static readonly Color Dark = new Color(0.10f, 0.14f, 0.13f);
        private static readonly Color Ivory = new Color(0.93f, 0.88f, 0.72f);
        private static readonly Color Green = new Color(0.10f, 0.32f, 0.28f);
        public string ObjectId { get; private set; }

        public bool IsRoomProp { get; private set; }

        public void Initialize(string id, string title, ToolProfileAsset profile, ItemCarryController carry, Font font, ClinicProp roomProp = null)
        {
            ObjectId = id;
            IsRoomProp = roomProp != null;
            if (IsRoomProp)
            {
                if (roomProp.modelPrefab == null || !BuildModel(roomProp.modelPrefab, Vector3.zero, Vector3.one))
                    BuildRoomProp(roomProp, carry, font);
            }
            else if (profile == null || profile.modelPrefab == null || !BuildModel(profile.modelPrefab, profile.modelEuler, profile.modelScale))
            {
                var shape = profile != null ? profile.deskShape : ClinicItemShape.Unassigned;
                string mark = profile != null && !string.IsNullOrEmpty(profile.marking) ? profile.marking : title;
                if (shape == ClinicItemShape.Unassigned || !ClinicPropModels.TryAttach(transform, shape.ToString()))
                    BuildSample(carry, font, mark);
                else if (shape == ClinicItemShape.Pass)
                {
                    AddLabel(carry, font, 0.055f, 0.0017f, 0.003f, Dark, 0.018f, height: 0.015f);
                    ink.text = mark;
                }
                else if (shape == ClinicItemShape.BrassKey || shape == ClinicItemShape.SteelKey)
                {
                    AddLabel(carry, font, 0.030f, 0.003f, 0, Ivory, -0.043f, height: 0.014f);
                    ink.text = mark;
                }
            }

            Bounds bounds = ModelBounds();
            var collider = gameObject.AddComponent<BoxCollider>();
            collider.center = bounds.center - transform.position;
            collider.size = bounds.size;
            Item = gameObject.AddComponent<HoldableItem>();
            Item.ConfigurePaper(bounds.size);
            Item.Configure(KernelRuntime.ParcelStorageId(id), title, HeldItemUse.Custom,
                description: roomProp?.description ?? profile?.deskDescription ?? "");
            Item.ConfigureInspectionView("뒷면 보기", new Vector3(0, 180, 0));
            carry.Register(Item);
        }

        private Bounds ModelBounds()
        {
            Bounds bounds = default;
            foreach (Renderer renderer in GetComponentsInChildren<Renderer>())
            {
                if (!renderer.enabled) continue;
                if (bounds.size == Vector3.zero) bounds = renderer.bounds;
                else bounds.Encapsulate(renderer.bounds);
            }
            return bounds;
        }

        private bool BuildModel(GameObject prefab, Vector3 euler, Vector3 modelScale)
        {
            var model = Instantiate(prefab, transform, false);
            ProfileModelUtility.Prepare(model);
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.Euler(euler);
            model.transform.localScale = Vector3.Scale(model.transform.localScale, modelScale);
            model.SetActive(true);
            var bounds = ModelBounds();
            float longest = Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z));
            if (longest <= 0)
            {
                model.SetActive(false);
                ProfileModelUtility.Dispose(model);
                return false;
            }
            // Keep authored dimensions in metres, fitting unusually large imports on the desk.
            float scale = Mathf.Min(1, 0.22f / longest);
            model.transform.localScale *= scale;
            model.transform.position += (transform.position - bounds.center) * scale;
            return true;
        }

        // Keep an unfinished authoring asset playable before it has a model.
        private void BuildSample(ItemCarryController carry, Font font, string mark)
        {
            Part("Sample", Green, 0, 0, 0.11f, 0.05f, 0, 0.018f);
            AddLabel(carry, font, 0.1f, 0.009f, 0, Ivory);
            ink.text = mark;
        }
    }
}
