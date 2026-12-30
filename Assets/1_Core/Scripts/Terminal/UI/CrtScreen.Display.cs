using Codetective.Presentation;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Codetective.Terminal
{
    public sealed partial class CrtScreen
    {
        private const float MaxScanlineOpacity = 0.2f, MaxGrainOpacity = 0.1f;

        [Header("CRT signal")]
        [SerializeField, Range(0, 1)] private float signalStrength = 0.55f;
        [SerializeField, Range(0, MaxScanlineOpacity)] private float scanlineOpacity = 0.07f;
        [SerializeField, Min(1)] private float scanlineCount = 320;
        [Tooltip("Subtle luminance noise on the stationary screen. Set to zero for static scanlines only.")]
        [SerializeField, Range(0, MaxGrainOpacity)] private float grainOpacity = 0.02f;
        [Tooltip("Maximum horizontal panel displacement during an authored conversation signal disturbance.")]
        [SerializeField, Range(0, 12)] private float conversationJitter = 6;
        [SerializeField, Range(0, 1)] private float conversationNoise = 0.35f;
        private float conversationDisturbance;

        // The two video sliders span the same safe ranges as the prefab controls.
        internal float ScanlineStrength
        {
            get => scanlineOpacity / MaxScanlineOpacity;
            set { scanlineOpacity = Mathf.Clamp01(value) * MaxScanlineOpacity; RefreshDisplayMaterials(); }
        }
        internal float NoiseStrength
        {
            get => grainOpacity / MaxGrainOpacity;
            set { grainOpacity = Mathf.Clamp01(value) * MaxGrainOpacity; RefreshDisplayMaterials(); }
        }

        public void SetConversationDisturbance(float strength)
        {
            strength = Mathf.Clamp01(strength);
            if (Mathf.Approximately(conversationDisturbance, strength)) return;
            conversationDisturbance = strength;
            RefreshDisplayMaterials();
        }

        private readonly Dictionary<Material, Material> displayMaterials = new Dictionary<Material, Material>();
        private Shader displayShader;
        private bool displayDirty = true;
        public bool DisplayEnabled => isActiveAndEnabled && signalStrength > 0 && Panel.rect.width > 0 && Panel.rect.height > 0;

        private void EnsureDisplayCanvas()
        {
            Canvas canvas = GetComponentInParent<Canvas>();
            if (canvas != null) canvas.additionalShaderChannels |= AdditionalCanvasShaderChannels.TexCoord1;
        }
        internal Material DisplayMaterialFor(Material original)
        {
            if (!DisplayEnabled || original == null) return original;
            string shaderName = original.shader != null ? original.shader.name : "";
            if (shaderName != "UI/Default" && shaderName != "UI/Default Font" && shaderName != "GUI/Text Shader") return original;
            if (displayShader == null) displayShader = Resources.Load<Shader>("CrtDisplay");
            if (displayShader == null) return original;
            if (!displayMaterials.TryGetValue(original, out Material effect) || effect == null)
            {
                effect = new Material(displayShader) { name = original.name + " / CRT", hideFlags = HideFlags.HideAndDontSave };
                // Preserve UI stencil, clipping, tint and font texture properties.
                effect.CopyPropertiesFromMaterial(original); displayMaterials[original] = effect; ApplyDisplayParameters(effect);
            }
            return effect;
        }
        private float powerOn, pageChange = -1;
        internal void SweepPage() => pageChange = Time.unscaledTime;
        internal void ApplyDisplayParameters(Material material)
        {
            material.SetVector("_CrtSignal", new Vector4(signalStrength, scanlineOpacity, scanlineCount, grainOpacity));
            material.SetFloat("_CrtTime", Application.isPlaying ? Time.unscaledTime : 0);
            material.SetVector("_CrtRight", Panel.TransformVector(Vector3.right));
            float level = PresentationMotion.Enabled ? PresentationMotion.Strength : 0;
            material.SetVector("_CrtStory", new Vector4(conversationDisturbance, conversationJitter * level, conversationNoise * level, 0));
            float now = Time.unscaledTime;
            material.SetVector("_CrtReveal", new Vector4(PresentationMotion.Ease((now - powerOn) / .32f),
                Mathf.Clamp01((now - pageChange) / .17f), level, 0));
        }
        private void UpdateDisplayMaterials()
        {
            if (displayDirty) { displayDirty = false; EnsureDisplayCanvas(); dirty = true; }
            RefreshDisplayMaterials();
        }
        private void RefreshDisplayMaterials()
        {
            foreach (Material material in displayMaterials.Values) if (material != null) ApplyDisplayParameters(material);
        }
        private void ReleaseDisplayMaterials()
        {
            conversationDisturbance = 0;
            foreach (Material material in displayMaterials.Values)
                if (material != null) { if (Application.isPlaying) Destroy(material); else DestroyImmediate(material); }
            displayMaterials.Clear();
        }
    }
}
