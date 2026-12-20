using System;
using Unity.Netcode;
using UnityEngine;
using ZaoLastCatch.Audio;

namespace ZaoLastCatch.Economy
{
    public enum ZinaidaLineType : byte
    {
        Custom = 0,
        ShiftStart = 1,
        ShiftSuccess = 2,
        ShiftFail = 3,
        SirenWarning = 4,
        BoatCapsized = 5,
        TeammateSold = 6,
        TeammateRevived = 7,
        BossSpawned = 8,
        BossDefeated = 9,
        InspectorFine = 10
    }

    /// <summary>
    /// Broadcasts Zinaida Pavlovna's («БУДКА-1») situational radio lines and subtitles to all clients.
    /// </summary>
    public class DispatcherZinaidaController : NetworkBehaviour
    {
        public static DispatcherZinaidaController Instance { get; private set; }

        [Header("Subtitle Settings")]
        [SerializeField] private float defaultDisplayDuration = 6.0f;

        public string ActiveSubtitle { get; private set; } = string.Empty;
        public float SubtitleRemainingSeconds { get; private set; }

        public event Action<string, float> OnSubtitleBroadcast;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
        }

        public override void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }

            base.OnDestroy();
        }

        private void Update()
        {
            if (SubtitleRemainingSeconds > 0f)
            {
                SubtitleRemainingSeconds = Mathf.Max(0f, SubtitleRemainingSeconds - Time.deltaTime);
                if (SubtitleRemainingSeconds <= 0f)
                {
                    ActiveSubtitle = string.Empty;
                }
            }
        }

        /// <summary>
        /// Server-side broadcast of a situational preset line.
        /// </summary>
        public void SpeakPresetOnServer(ZinaidaLineType lineType, string customText = null)
        {
            if (!IsServer)
            {
                return;
            }

            string text = string.IsNullOrWhiteSpace(customText) ? GetDefaultLine(lineType) : customText;
            BroadcastSubtitleClientRpc(text, defaultDisplayDuration, lineType == ZinaidaLineType.SirenWarning);
        }

        /// <summary>
        /// Server-side broadcast of any custom radio line.
        /// </summary>
        public void SpeakCustomOnServer(string text, float durationSeconds = 6f)
        {
            if (!IsServer || string.IsNullOrWhiteSpace(text))
            {
                return;
            }

            BroadcastSubtitleClientRpc(text, Mathf.Clamp(durationSeconds, 2f, 12f), false);
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void BroadcastSubtitleClientRpc(string subtitleText, float duration, bool playSiren)
        {
            ActiveSubtitle = $"[ЗИНАИДА ПАВЛОВНА / БУДКА-1]: {subtitleText}";
            SubtitleRemainingSeconds = duration;
            OnSubtitleBroadcast?.Invoke(ActiveSubtitle, duration);

            if (AudioManager.Instance != null)
            {
                AudioManager.Instance.PlaySfx2D(playSiren ? SfxId.ShiftSiren : SfxId.UiClick, 0.85f);
            }
        }

        private static string GetDefaultLine(ZinaidaLineType type)
        {
            return type switch
            {
                ZinaidaLineType.ShiftStart => "Бригада, план на смену спущен сверху. Не закроете квоту — пойдёте в отчёт как естественная убыль!",
                ZinaidaLineType.ShiftSuccess => "Квота закрыта! Излишек и премия зачислены в кассу ЗАО-Снаб. Не пропейте всё на батарейках.",
                ZinaidaLineType.ShiftFail => "Недостача по балансу! Оформляю акт о списании личного состава. Люк под бытовкой открывается!",
                ZinaidaLineType.SirenWarning => "ВНИМАНИЕ! До закрытия створок бункера осталось 60 секунд! Тащите улов на весы, бегом!",
                ZinaidaLineType.BoatCapsized => "Вы опять перевернули казённую «Казанку-М»?! Переворачивайте вдвоём, иначе спишу с премии!",
                ZinaidaLineType.TeammateSold => "Весы зафиксировали 75 кг. Биомасса штатная (б/у) — 15 ₽. Коллеги продали вас за 15 рублей!",
                ZinaidaLineType.TeammateRevived => "Сотрудник возвращён в строй. Больничный не оплачивается, живо на мостки!",
                ZinaidaLineType.BossSpawned => "ТРЕВОГА! В Глубокой Яме всплыл Мега-Сом «Гендир-01»! Цепляйтесь Репкой все вместе, иначе он нас ликвидирует!",
                ZinaidaLineType.BossDefeated => "ЛИКВИДАЦИЯ ЮРЛИЦА ЗАВЕРШЕНА! Гендир-01 на весах! Бригада, вы официально уволены с золотым парашютом!",
                ZinaidaLineType.InspectorFine => "Рыбнадзор выписал штраф без талона на карася! Удержано из кассы бригады!",
                _ => "Приём, бригада, работаем активнее!"
            };
        }
    }
}
