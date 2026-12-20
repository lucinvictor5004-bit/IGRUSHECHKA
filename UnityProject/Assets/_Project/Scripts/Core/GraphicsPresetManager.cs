using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace ZaoLastCatch.Core
{
    public enum GraphicsQualityPreset
    {
        Low = 0,
        Medium = 1,
        High = 2
    }

    /// <summary>
    /// Manages URP Low / Medium / High graphics presets with PlayerPrefs persistence.
    /// Tuned for stable 1080p 60 FPS on GTX 1650 / RTX 3050 Laptop / AMD RX 590 GME
    /// according to Docs/TECH_DESIGN.md Section 5.3.
    /// </summary>
    public class GraphicsPresetManager : MonoBehaviour
    {
        private const string PrefKeyPreset = "ZAO_GraphicsPreset";
        private const string PrefKeyVSync = "ZAO_VSync";
        private static readonly int WaterQualityShaderId = Shader.PropertyToID("_ZaoWaterQualityLevel");

        public static GraphicsPresetManager Instance { get; private set; }

        [Header("Optional Per-Preset URP Assets")]
        [Tooltip("Assign URP_Low, URP_Medium, URP_High assets if available; otherwise current active URP asset is adjusted at runtime.")]
        [SerializeField] private UniversalRenderPipelineAsset lowUrpAsset;
        [SerializeField] private UniversalRenderPipelineAsset mediumUrpAsset;
        [SerializeField] private UniversalRenderPipelineAsset highUrpAsset;

        [Header("Default Settings")]
        [SerializeField] private GraphicsQualityPreset defaultPreset = GraphicsQualityPreset.Medium;
        [SerializeField] private bool applyOnAwake = true;

        public event Action<GraphicsQualityPreset> OnPresetApplied;

        public GraphicsQualityPreset CurrentPreset { get; private set; }
        public bool VSyncEnabled { get; private set; } = true;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            if (transform.parent == null)
            {
                DontDestroyOnLoad(gameObject);
            }

            if (applyOnAwake)
            {
                LoadAndApplySavedSettings();
            }
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }
        }

        /// <summary>
        /// Loads saved graphics preset and VSync state from PlayerPrefs and applies them.
        /// </summary>
        public void LoadAndApplySavedSettings()
        {
            int savedPreset = PlayerPrefs.GetInt(PrefKeyPreset, (int)defaultPreset);
            GraphicsQualityPreset preset = Enum.IsDefined(typeof(GraphicsQualityPreset), savedPreset)
                ? (GraphicsQualityPreset)savedPreset
                : defaultPreset;

            VSyncEnabled = PlayerPrefs.GetInt(PrefKeyVSync, 1) == 1;
            ApplyVSync(VSyncEnabled, save: false);
            ApplyPreset(preset, save: false);
        }

        /// <summary>
        /// Applies Low, Medium, or High preset across URP asset, QualitySettings, and active Camera.
        /// </summary>
        public void ApplyPreset(GraphicsQualityPreset preset, bool save = true)
        {
            CurrentPreset = preset;

            // 1. Switch URP asset if dedicated preset assets are assigned
            UniversalRenderPipelineAsset targetAsset = GetAssignedAssetForPreset(preset);
            if (targetAsset != null)
            {
                QualitySettings.renderPipeline = targetAsset;
            }

            UniversalRenderPipelineAsset activeUrp = targetAsset != null
                ? targetAsset
                : GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;

            // 2. Apply preset parameters (matches TECH_DESIGN.md Section 5.3)
            switch (preset)
            {
                case GraphicsQualityPreset.Low:
                    ApplyUrpParameters(activeUrp, renderScale: 0.85f, shadowDistance: 35f, shadowCascades: 2, msaaSamples: 1);
                    QualitySettings.globalTextureMipmapLimit = 1; // Half-res textures to protect 4 GB VRAM
                    QualitySettings.lodBias = 0.7f;
                    QualitySettings.anisotropicFiltering = AnisotropicFiltering.Disable;
                    ApplyCameraParameters(AntialiasingMode.FastApproximateAntialiasing, AntialiasingQuality.Low, postProcessing: true, farClip: 250f);
                    Shader.SetGlobalFloat(WaterQualityShaderId, 0f);
                    break;

                case GraphicsQualityPreset.Medium:
                    ApplyUrpParameters(activeUrp, renderScale: 1.0f, shadowDistance: 65f, shadowCascades: 3, msaaSamples: 1);
                    QualitySettings.globalTextureMipmapLimit = 0; // Full-res textures
                    QualitySettings.lodBias = 1.0f;
                    QualitySettings.anisotropicFiltering = AnisotropicFiltering.Enable;
                    ApplyCameraParameters(AntialiasingMode.SubpixelMorphologicalAntiAliasing, AntialiasingQuality.Medium, postProcessing: true, farClip: 400f);
                    Shader.SetGlobalFloat(WaterQualityShaderId, 1f);
                    break;

                case GraphicsQualityPreset.High:
                    ApplyUrpParameters(activeUrp, renderScale: 1.0f, shadowDistance: 100f, shadowCascades: 4, msaaSamples: 2);
                    QualitySettings.globalTextureMipmapLimit = 0; // Full-res textures
                    QualitySettings.lodBias = 1.3f;
                    QualitySettings.anisotropicFiltering = AnisotropicFiltering.ForceEnable;
                    ApplyCameraParameters(AntialiasingMode.SubpixelMorphologicalAntiAliasing, AntialiasingQuality.High, postProcessing: true, farClip: 600f);
                    Shader.SetGlobalFloat(WaterQualityShaderId, 2f);
                    break;
            }

            if (save)
            {
                PlayerPrefs.SetInt(PrefKeyPreset, (int)preset);
                PlayerPrefs.Save();
            }

            OnPresetApplied?.Invoke(preset);
        }

        /// <summary>
        /// Toggles VSync and persists to PlayerPrefs.
        /// </summary>
        public void ApplyVSync(bool enabled, bool save = true)
        {
            VSyncEnabled = enabled;
            QualitySettings.vSyncCount = enabled ? 1 : 0;

            if (save)
            {
                PlayerPrefs.SetInt(PrefKeyVSync, enabled ? 1 : 0);
                PlayerPrefs.Save();
            }
        }

        /// <summary>
        /// Call when a new scene camera spawns to ensure it matches the active graphics preset.
        /// </summary>
        public void ApplyCurrentPresetToCamera(Camera targetCamera)
        {
            if (targetCamera == null)
            {
                return;
            }

            switch (CurrentPreset)
            {
                case GraphicsQualityPreset.Low:
                    ConfigureSingleCamera(targetCamera, AntialiasingMode.FastApproximateAntialiasing, AntialiasingQuality.Low, true, 250f);
                    break;
                case GraphicsQualityPreset.Medium:
                    ConfigureSingleCamera(targetCamera, AntialiasingMode.SubpixelMorphologicalAntiAliasing, AntialiasingQuality.Medium, true, 400f);
                    break;
                case GraphicsQualityPreset.High:
                    ConfigureSingleCamera(targetCamera, AntialiasingMode.SubpixelMorphologicalAntiAliasing, AntialiasingQuality.High, true, 600f);
                    break;
            }
        }

        private UniversalRenderPipelineAsset GetAssignedAssetForPreset(GraphicsQualityPreset preset)
        {
            return preset switch
            {
                GraphicsQualityPreset.Low => lowUrpAsset,
                GraphicsQualityPreset.Medium => mediumUrpAsset,
                GraphicsQualityPreset.High => highUrpAsset,
                _ => mediumUrpAsset
            };
        }

        private static void ApplyUrpParameters(
            UniversalRenderPipelineAsset urpAsset,
            float renderScale,
            float shadowDistance,
            int shadowCascades,
            int msaaSamples)
        {
            if (urpAsset == null)
            {
                return;
            }

            urpAsset.renderScale = renderScale;
            urpAsset.shadowDistance = shadowDistance;
            urpAsset.shadowCascadeCount = shadowCascades;
            urpAsset.msaaSampleCount = msaaSamples;
        }

        private static void ApplyCameraParameters(
            AntialiasingMode aaMode,
            AntialiasingQuality aaQuality,
            bool postProcessing,
            float farClip)
        {
            Camera mainCam = Camera.main;
            if (mainCam != null)
            {
                ConfigureSingleCamera(mainCam, aaMode, aaQuality, postProcessing, farClip);
            }
        }

        private static void ConfigureSingleCamera(
            Camera cam,
            AntialiasingMode aaMode,
            AntialiasingQuality aaQuality,
            bool postProcessing,
            float farClip)
        {
            cam.farClipPlane = farClip;

            UniversalAdditionalCameraData camData = cam.GetUniversalAdditionalCameraData();
            if (camData != null)
            {
                camData.antialiasing = aaMode;
                camData.antialiasingQuality = aaQuality;
                camData.renderPostProcessing = postProcessing;
            }
        }
    }
}
