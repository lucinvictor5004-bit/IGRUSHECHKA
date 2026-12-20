using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace ZaoLastCatch.Networking
{
    /// <summary>
    /// Снимок голосового шума игрока для опроса ИИ угроз (Камышник-Шептун и др.) на Хосте.
    /// </summary>
    public readonly struct VoiceNoiseSample
    {
        public readonly PlayerVoiceNoiseEmitter Source;
        public readonly ulong OwnerClientId;
        public readonly Vector3 Position;
        public readonly float Loudness;
        public readonly float AcousticRadiusMeters;
        public readonly float AgeSeconds;

        public VoiceNoiseSample(
            PlayerVoiceNoiseEmitter source,
            ulong ownerClientId,
            Vector3 position,
            float loudness,
            float acousticRadiusMeters,
            float ageSeconds)
        {
            Source = source;
            OwnerClientId = ownerClientId;
            Position = position;
            Loudness = loudness;
            AcousticRadiusMeters = acousticRadiusMeters;
            AgeSeconds = ageSeconds;
        }
    }

    /// <summary>
    /// Сетевой эмиттер громкости голоса игрока.
    /// Принимает квантованную громкость от локального VivoxProximityVoiceManager (5 Hz),
    /// синхронизирует CurrentLoudness и предоставляет Хосту API для опроса ИИ существ.
    /// </summary>
    [DisallowMultipleComponent]
    public class PlayerVoiceNoiseEmitter : NetworkBehaviour
    {
        private static readonly List<PlayerVoiceNoiseEmitter> s_ActiveEmitters = new List<PlayerVoiceNoiseEmitter>(8);

        /// <summary>
        /// Список всех активных сетевых эмиттеров голоса в сцене.
        /// </summary>
        public static IReadOnlyList<PlayerVoiceNoiseEmitter> ActiveEmitters => s_ActiveEmitters;

        /// <summary>
        /// Событие на Хосте/Сервере при поступлении ненулевого голосового шума от игрока.
        /// Аргументы: (emitter, normalizedLoudness [0..1], worldPosition, acousticRadiusMeters).
        /// </summary>
        public static event Action<PlayerVoiceNoiseEmitter, float, Vector3, float> OnServerVoiceNoiseEmitted;

        [Header("Head Reference")]
        [Tooltip("Трансформ головы/камеры игрока (точка источника голоса). Если не задан, используется transform + offset.")]
        [SerializeField] private Transform headTransform;
        [SerializeField] private Vector3 fallbackHeadOffset = new Vector3(0f, 1.65f, 0f);
        [SerializeField] private bool autoRegisterWithVivox = true;

        [Header("Acoustic Radius Mapping (TECH_DESIGN 3.8)")]
        [Tooltip("Минимальный порог громкости (0..1), выше которого шум регистрируется для ИИ.")]
        [SerializeField] private float minAudibleLoudness = 0.05f;
        [Tooltip("Радиус слышимости при шёпоте (loudness ~0.08..0.28).")]
        [SerializeField] private float whisperRadiusMeters = 5f;
        [Tooltip("Радиус слышимости при обычной речи (loudness ~0.28..0.63).")]
        [SerializeField] private float speechRadiusMeters = 14f;
        [Tooltip("Радиус слышимости при крике/панике (loudness ~0.63..1.0).")]
        [SerializeField] private float shoutRadiusMeters = 30f;

        /// <summary>
        /// Текущая сглаженная громкость голоса игрока (0..1), реплицируемая всем клиентам.
        /// </summary>
        public NetworkVariable<float> CurrentLoudness { get; } = new NetworkVariable<float>(
            0f,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        /// <summary>
        /// Мировая позиция последнего зафиксированного голосового шума (актуально на Сервере/Хосте).
        /// </summary>
        public Vector3 LastNoisePosition { get; private set; }

        /// <summary>
        /// Серверное время (NetworkManager.ServerTime.Time) последнего голосового шума.
        /// </summary>
        public double LastNoiseServerTime { get; private set; } = -100.0;

        /// <summary>
        /// Текущий расчётный акустический радиус шума в метрах (актуально на Сервере/Хосте).
        /// </summary>
        public float CurrentAcousticRadiusMeters { get; private set; }

        /// <summary>
        /// Глобальный множитель акустического радиуса (например, 1.25f над открытой водой в тихую ночь).
        /// </summary>
        public float EnvironmentRadiusMultiplier { get; set; } = 1f;

        public Vector3 VoiceOriginWorldPosition =>
            headTransform != null ? headTransform.position : transform.position + fallbackHeadOffset;

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();

            if (!s_ActiveEmitters.Contains(this))
            {
                s_ActiveEmitters.Add(this);
            }

            LastNoisePosition = VoiceOriginWorldPosition;

            if (IsOwner && autoRegisterWithVivox && VivoxProximityVoiceManager.Instance != null)
            {
                Transform targetHead = headTransform != null ? headTransform : transform;
                VivoxProximityVoiceManager.Instance.RegisterLocalHead(targetHead, this);
            }
        }

        public override void OnNetworkDespawn()
        {
            s_ActiveEmitters.Remove(this);

            if (IsOwner && VivoxProximityVoiceManager.Instance != null)
            {
                Transform targetHead = headTransform != null ? headTransform : transform;
                VivoxProximityVoiceManager.Instance.UnregisterLocalHead(targetHead);
            }

            base.OnNetworkDespawn();
        }

        /// <summary>
        /// Привязывает трансформ головы в рантайме (например, после спавна камеры 1-го лица).
        /// </summary>
        public void SetHeadTransform(Transform newHeadTransform)
        {
            headTransform = newHeadTransform;

            if (IsSpawned && IsOwner && autoRegisterWithVivox && VivoxProximityVoiceManager.Instance != null)
            {
                VivoxProximityVoiceManager.Instance.RegisterLocalHead(headTransform != null ? headTransform : transform, this);
            }
        }

        /// <summary>
        /// Вызывается на локальном клиенте-владельце (из VivoxProximityVoiceManager на 5 Hz).
        /// Квантует громкость [0..1] в byte [0..255] и отправляет на сервер.
        /// </summary>
        public void ReportLocalLoudness(float normalizedLoudness)
        {
            if (!IsSpawned || !IsOwner)
            {
                return;
            }

            float clamped = Mathf.Clamp01(normalizedLoudness);
            byte quantized = (byte)Mathf.RoundToInt(clamped * 255f);
            ReportVoiceNoiseServerRpc(quantized);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner, Delivery = RpcDelivery.Unreliable)]
        private void ReportVoiceNoiseServerRpc(byte quantizedLoudness)
        {
            float normalized = quantizedLoudness / 255f;
            CurrentLoudness.Value = normalized;

            if (normalized >= minAudibleLoudness)
            {
                Vector3 origin = VoiceOriginWorldPosition;
                float radius = EvaluateAcousticRadius(normalized) * Mathf.Max(0.1f, EnvironmentRadiusMultiplier);

                LastNoisePosition = origin;
                LastNoiseServerTime = NetworkManager != null ? NetworkManager.ServerTime.Time : Time.timeAsDouble;
                CurrentAcousticRadiusMeters = radius;

                OnServerVoiceNoiseEmitted?.Invoke(this, normalized, origin, radius);
            }
            else
            {
                CurrentAcousticRadiusMeters = 0f;
            }
        }

        /// <summary>
        /// Переводит нормализованную громкость (0..1) в акустический радиус (метры) по ТДД 3.8:
        /// Шёпот (20–70/255): 4–6 м, Речь (71–160/255): 12–16 м, Крик (161–255/255): 24–32 м.
        /// </summary>
        public float EvaluateAcousticRadius(float normalizedLoudness)
        {
            if (normalizedLoudness < minAudibleLoudness)
            {
                return 0f;
            }

            if (normalizedLoudness <= 0.275f)
            {
                float t = Mathf.InverseLerp(minAudibleLoudness, 0.275f, normalizedLoudness);
                return Mathf.Lerp(whisperRadiusMeters * 0.8f, whisperRadiusMeters * 1.2f, t);
            }

            if (normalizedLoudness <= 0.63f)
            {
                float t = Mathf.InverseLerp(0.275f, 0.63f, normalizedLoudness);
                return Mathf.Lerp(speechRadiusMeters * 0.85f, speechRadiusMeters * 1.15f, t);
            }

            float shoutT = Mathf.InverseLerp(0.63f, 1f, normalizedLoudness);
            return Mathf.Lerp(shoutRadiusMeters * 0.8f, shoutRadiusMeters * 1.07f, shoutT);
        }

        /// <summary>
        /// Метод опроса для ИИ существ на Хосте: возвращает самый слышимый источник голосового шума в радиусе слуха.
        /// </summary>
        public static bool TryGetLoudestNoiseInRange(
            Vector3 listenerPosition,
            float hearingSensitivity,
            float maxAgeSeconds,
            out Vector3 noisePosition,
            out float loudness,
            out PlayerVoiceNoiseEmitter source)
        {
            noisePosition = Vector3.zero;
            loudness = 0f;
            source = null;

            NetworkManager nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsServer)
            {
                return false;
            }

            double now = nm.ServerTime.Time;
            float sensitivity = Mathf.Max(0.01f, hearingSensitivity);
            float bestScore = 0f;

            for (int i = 0; i < s_ActiveEmitters.Count; i++)
            {
                PlayerVoiceNoiseEmitter emitter = s_ActiveEmitters[i];
                if (emitter == null || !emitter.IsSpawned)
                {
                    continue;
                }

                float age = (float)(now - emitter.LastNoiseServerTime);
                if (age < 0f || age > maxAgeSeconds)
                {
                    continue;
                }

                float effectiveRadius = emitter.CurrentAcousticRadiusMeters * sensitivity;
                if (effectiveRadius <= 0.01f)
                {
                    continue;
                }

                float distSq = (emitter.LastNoisePosition - listenerPosition).sqrMagnitude;
                float radiusSq = effectiveRadius * effectiveRadius;
                if (distSq > radiusSq)
                {
                    continue;
                }

                float distFactor = 1f - Mathf.Clamp01(Mathf.Sqrt(distSq) / effectiveRadius);
                float score = emitter.CurrentLoudness.Value * (0.4f + 0.6f * distFactor);

                if (score > bestScore)
                {
                    bestScore = score;
                    noisePosition = emitter.LastNoisePosition;
                    loudness = emitter.CurrentLoudness.Value;
                    source = emitter;
                }
            }

            return source != null;
        }

        /// <summary>
        /// Заполняет буфер всеми активными источниками голосового шума, слышимыми ИИ на Хосте (без аллокаций).
        /// </summary>
        public static int GetNoisesInRange(
            Vector3 listenerPosition,
            float hearingSensitivity,
            float maxAgeSeconds,
            List<VoiceNoiseSample> results)
        {
            if (results == null)
            {
                return 0;
            }

            results.Clear();

            NetworkManager nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsServer)
            {
                return 0;
            }

            double now = nm.ServerTime.Time;
            float sensitivity = Mathf.Max(0.01f, hearingSensitivity);

            for (int i = 0; i < s_ActiveEmitters.Count; i++)
            {
                PlayerVoiceNoiseEmitter emitter = s_ActiveEmitters[i];
                if (emitter == null || !emitter.IsSpawned)
                {
                    continue;
                }

                float age = (float)(now - emitter.LastNoiseServerTime);
                if (age < 0f || age > maxAgeSeconds)
                {
                    continue;
                }

                float effectiveRadius = emitter.CurrentAcousticRadiusMeters * sensitivity;
                if (effectiveRadius <= 0.01f)
                {
                    continue;
                }

                float distSq = (emitter.LastNoisePosition - listenerPosition).sqrMagnitude;
                if (distSq > effectiveRadius * effectiveRadius)
                {
                    continue;
                }

                results.Add(new VoiceNoiseSample(
                    emitter,
                    emitter.OwnerClientId,
                    emitter.LastNoisePosition,
                    emitter.CurrentLoudness.Value,
                    effectiveRadius,
                    age));
            }

            return results.Count;
        }
    }
}
