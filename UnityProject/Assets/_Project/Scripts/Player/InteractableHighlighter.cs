using System.Collections.Generic;
using UnityEngine;

namespace ZaoLastCatch.Player
{
    /// <summary>
    /// Highlights the currently aimed IInteractable world object using MaterialPropertyBlock
    /// (zero runtime material allocations, zero memory leaks).
    /// Boosts both Fresnel Rim Light and subtle pulsing Emission on ZAO/StylizedToonPBR & URP Lit renderers.
    /// </summary>
    public class InteractableHighlighter : MonoBehaviour
    {
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private static readonly int RimColorId = Shader.PropertyToID("_RimColor");
        private static readonly int RimIntensityId = Shader.PropertyToID("_RimIntensity");
        private static readonly int RimPowerId = Shader.PropertyToID("_RimPower");

        [Header("Highlight Visuals")]
        [SerializeField] private Color highlightRimColor = new Color(1.0f, 0.85f, 0.28f, 1.0f);
        [SerializeField] private Color highlightEmissionColor = new Color(0.42f, 0.30f, 0.06f, 1.0f);
        [SerializeField] private float highlightRimIntensity = 1.35f;
        [SerializeField] private float highlightRimPower = 2.0f;
        [SerializeField] private float pulseSpeed = 4.2f;
        [SerializeField] private float pulseAmplitude = 0.25f;

        public GameObject CurrentTargetRoot { get; private set; }
        public IInteractable CurrentInteractable { get; private set; }
        public string CurrentPromptText { get; private set; } = string.Empty;
        public bool IsHighlighting => CurrentTargetRoot != null && _activeRenderers.Count > 0;

        private readonly List<Renderer> _activeRenderers = new List<Renderer>(16);
        private MaterialPropertyBlock _mpb;

        private void Awake()
        {
            _mpb = new MaterialPropertyBlock();
        }

        private void OnDisable()
        {
            ClearHighlight();
        }

        private void OnDestroy()
        {
            ClearHighlight();
        }

        private void LateUpdate()
        {
            if (CurrentTargetRoot == null || _activeRenderers.Count == 0)
            {
                return;
            }

            if (CurrentTargetRoot == null)
            {
                ClearHighlight();
                return;
            }

            ApplyPulseToActiveRenderers();
        }

        /// <summary>
        /// Updates the active highlight target and returns the formatted prompt string.
        /// Call every frame from the player's interaction raycaster.
        /// </summary>
        public string UpdateHighlight(GameObject targetRoot, IInteractable interactable, string promptText)
        {
            CurrentInteractable = interactable;
            CurrentPromptText = interactable != null ? (promptText ?? string.Empty) : string.Empty;

            if (targetRoot == null || interactable == null)
            {
                if (CurrentTargetRoot != null)
                {
                    ClearHighlight();
                }

                return string.Empty;
            }

            if (targetRoot != CurrentTargetRoot)
            {
                ClearHighlight();
                CurrentTargetRoot = targetRoot;
                CurrentInteractable = interactable;
                CurrentPromptText = promptText ?? string.Empty;
                CacheTargetRenderers(targetRoot);
                ApplyPulseToActiveRenderers();
            }

            return CurrentPromptText;
        }

        /// <summary>
        /// Clears all MaterialPropertyBlock overrides from previously highlighted renderers.
        /// </summary>
        public void ClearHighlight()
        {
            for (int i = 0; i < _activeRenderers.Count; i++)
            {
                Renderer r = _activeRenderers[i];
                if (r != null)
                {
                    r.SetPropertyBlock(null);
                }
            }

            _activeRenderers.Clear();
            CurrentTargetRoot = null;
            CurrentInteractable = null;
            CurrentPromptText = string.Empty;
        }

        private void CacheTargetRenderers(GameObject targetRoot)
        {
            _activeRenderers.Clear();
            if (targetRoot == null)
            {
                return;
            }

            Renderer[] renderers = targetRoot.GetComponentsInChildren<Renderer>(includeInactive: false);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null || r is ParticleSystemRenderer || r is LineRenderer || r is TrailRenderer)
                {
                    continue;
                }

                _activeRenderers.Add(r);
            }
        }

        private void ApplyPulseToActiveRenderers()
        {
            if (_mpb == null)
            {
                _mpb = new MaterialPropertyBlock();
            }

            float pulse = 1.0f + Mathf.Sin(Time.unscaledTime * pulseSpeed) * pulseAmplitude;
            Color emission = highlightEmissionColor * pulse;

            for (int i = _activeRenderers.Count - 1; i >= 0; i--)
            {
                Renderer r = _activeRenderers[i];
                if (r == null)
                {
                    _activeRenderers.RemoveAt(i);
                    continue;
                }

                r.GetPropertyBlock(_mpb);
                _mpb.SetColor(EmissionColorId, emission);
                _mpb.SetColor(RimColorId, highlightRimColor);
                _mpb.SetFloat(RimIntensityId, highlightRimIntensity * pulse);
                _mpb.SetFloat(RimPowerId, highlightRimPower);
                r.SetPropertyBlock(_mpb);
            }
        }
    }
}
