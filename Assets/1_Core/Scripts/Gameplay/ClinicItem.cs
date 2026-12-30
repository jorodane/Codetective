using Codetective.Interaction;
using Codetective.Operations;
using UnityEngine;

namespace Codetective.Gameplay
{
    // One holdable per physical item. A field alias never creates another scene object.
    internal sealed partial class ClinicItem : LabeledDeskItem
    {
        private static readonly Color Steel = new Color(0.62f, 0.65f, 0.66f);
        private static readonly Color Dark = new Color(0.10f, 0.14f, 0.13f);
        private static readonly Color Ivory = new Color(0.93f, 0.88f, 0.72f);
        private static readonly Color Green = new Color(0.10f, 0.32f, 0.28f);
        public string ObjectId { get; private set; }

        public bool IsKeepsake { get; private set; }

        public void Initialize(string id, string title, ToolProfileAsset profile, ItemCarryController carry, Font font, ClinicKeepsake keepsake = null)
        {
            ObjectId = id;
            IsKeepsake = keepsake != null;
            if (IsKeepsake)
            {
                if (keepsake.modelPrefab == null || !BuildModel(keepsake.modelPrefab, Vector3.zero, Vector3.one))
                    BuildKeepsake(keepsake, carry, font);
            }
            else if (profile == null || profile.modelPrefab == null || !BuildModel(profile.modelPrefab, profile.modelEuler, profile.modelScale))
            {
                var shape = profile != null ? profile.deskShape : ClinicItemShape.Unassigned;
                string mark = profile != null && !string.IsNullOrEmpty(profile.marking) ? profile.marking : title;
                switch (shape)
                {
                    case ClinicItemShape.Pass: BuildPass(carry, font, mark); break;
                    case ClinicItemShape.BrassKey:
                    case ClinicItemShape.SteelKey: BuildKey(carry, font, mark, shape == ClinicItemShape.BrassKey); break;
                    case ClinicItemShape.Unassigned:
                        // Keep an unfinished authoring asset playable, even before it has a model.
                        Part("Sample", Green, 0, 0, 0.11f, 0.05f, 0, 0.018f);
                        AddLabel(carry, font, 0.1f, 0.009f, 0, Ivory);
                        ink.text = mark;
                        break;
                    default: BuildDriver(shape); break;
                }
            }

            Bounds bounds = ModelBounds();
            var collider = gameObject.AddComponent<BoxCollider>();
            collider.center = bounds.center - transform.position;
            collider.size = bounds.size;
            Item = gameObject.AddComponent<HoldableItem>();
            Item.ConfigurePaper(bounds.size);
            Item.Configure(KernelRuntime.ParcelStorageId(id), title, HeldItemUse.Custom,
                description: keepsake?.description ?? profile?.deskDescription ?? "");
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

        private void BuildPass(ItemCarryController carry, Font font, string title)
        {
            Part("Laminate", Ivory, 0, 0, 0.106f, 0.066f, 0, 0.003f);
            Part("Band", Green, 0, 0.023f, 0.106f, 0.014f, 0.0016f);
            Part("GoldRule", new Color(0.84f, 0.59f, 0.23f), 0, 0.014f, 0.106f, 0.001f, 0.0016f);
            Part("Slot", Dark, 0, 0.024f, 0.02f, 0.004f, 0.0018f);
            Part("Photo", Steel, -0.031f, -0.007f, 0.029f, 0.036f, 0.002f, 0.0007f);
            Part("Head", Dark, -0.031f, -0.003f, 0.013f, 0.018f, 0.0025f, 0.0003f, true);
            Part("Shoulders", Dark, -0.031f, -0.018f, 0.024f, 0.013f, 0.0025f, 0.0003f, true);
            Part("LiftedCorner", Ivory, -0.042f, -0.021f, 0.007f, 0.007f, 0.0033f).localRotation = Quaternion.Euler(14, 45, 0);
            AddLabel(carry, font, 0.055f, 0.0017f, 0.005f, Dark, 0.018f);
            ink.text = title;
            for (int n = 0; n < 3; n++)
                Part("Rule", Green, 0.018f, -0.009f - n * 0.007f, 0.054f, 0.0007f, 0.0016f);
            Part("Stripe", Dark, 0, 0.016f, 0.106f, 0.013f, -0.0016f);
            Part("Arrow", Green, 0.032f, -0.009f, 0.022f, 0.002f, -0.0016f);
            for (int sign = -1; sign <= 1; sign += 2)
                Part("Chevron", Green, 0.04f, -0.009f + sign * 0.003f, 0.01f, 0.002f, -0.0016f)
                    .localRotation = Quaternion.Euler(0, sign * 45, 0);
        }

        private void BuildKey(ItemCarryController carry, Font font, string mark, bool brass)
        {
            Color metal = brass ? new Color(0.79f, 0.59f, 0.28f) : Steel;
            Part("Bow", metal, 0.002f, 0, 0.031f, 0.034f, 0, 0.005f, brass);
            Part("Recess", Dark, -0.006f, 0, 0.006f, 0.006f, 0.0025f, 0.0004f, true);
            float length = brass ? 0.049f : 0.037f;
            Part("Blade", metal, 0.015f + length / 2, 0, length, 0.008f, 0, 0.0035f);
            Part("Ridge", metal, 0.015f + length / 2, 0.003f, length, 0.002f, 0, 0.005f);
            for (int i = 0; i < 4; i++)
                Part("Tooth", metal, length + 0.011f - i * 0.008f, -0.004f, 0.006f, i % 2 == 0 ? 0.008f : 0.004f, 0, 0.0035f);
            Part("SplitRing", Steel, -0.014f, 0, 0.02f, 0.002f, 0.003f, 0.002f);
            Part("Tag", brass ? Green : new Color(0.51f, 0.15f, 0.09f), -0.040f, 0, 0.043f, 0.021f, 0, 0.006f);
            AddLabel(carry, font, 0.037f, 0.003f, 0.002f, Ivory, -0.040f);
            ink.text = mark;
        }

        private void BuildDriver(ClinicItemShape shape)
        {
            bool grip = shape != ClinicItemShape.FlatBit && shape != ClinicItemShape.CrossBit;
            bool bit = shape != ClinicItemShape.DriverHandle;
            float joint = grip && bit ? 0.012f : grip ? 0.049f : -0.041f;
            void Shaft(string name, Color color, float x, float length, float diameter) =>
                Part(name, color, joint + x, 0, diameter, diameter, 0, length, true).localRotation = Quaternion.Euler(0, 0, 90);
            if (grip)
            {
                var wood = new Color(0.52f, 0.24f, 0.105f);
                Shaft("Grip", wood, -0.055f, 0.071f, 0.032f);
                Shaft("Heel", wood, -0.094f, 0.008f, 0.026f);
                Shaft("Neck", wood, -0.018f, 0.018f, 0.025f);
                for (int i = 0; i < 3; i++)
                    Shaft("Groove", Dark, -0.081f + i * 0.005f, 0.0014f, 0.0325f);
                Shaft("Ferrule", Steel, -0.006f, 0.013f, 0.019f);
                Shaft("Socket", Dark, 0, 0.002f, 0.010f);
            }
            if (!bit) return;
            Shaft("Shank", Steel, 0.034f, 0.069f, 0.008f);
            Part("Blade", Steel, joint + 0.074f, 0, 0.014f, 0.009f, 0, 0.002f);
            if (shape == ClinicItemShape.CrossBit || shape == ClinicItemShape.CrossDriver)
                Part("Cross", Steel, joint + 0.074f, 0, 0.014f, 0.002f, 0, 0.009f);
        }
    }
}
