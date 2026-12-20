using Unity.Netcode.Components;
using UnityEngine;

namespace ZaoLastCatch.Networking
{
    /// <summary>
    /// Owner-authoritative NetworkTransform для отзывчивого движения игрока от первого лица
    /// без инпут-лага в PvE-коопе (4–6 игроков).
    /// </summary>
    [DisallowMultipleComponent]
    public class ClientNetworkTransform : NetworkTransform
    {
        /// <summary>
        /// Возвращает false, передавая авторитетность трансформа владельцу объекта (клиенту).
        /// </summary>
        protected override bool OnIsServerAuthoritative()
        {
            return false;
        }

        /// <summary>
        /// Безопасная телепортация локального владельца без артефактов интерполяции.
        /// Вызывать на владельце (например, при посадке/высадке с лодки или возврате с Y &lt; -50).
        /// </summary>
        public void TeleportOwner(Vector3 newPosition, Quaternion newRotation, Vector3 newScale)
        {
            if (!IsSpawned || !IsOwner)
            {
                return;
            }

            Teleport(newPosition, newRotation, newScale);
        }

        /// <summary>
        /// Перегрузка телепортации с сохранением текущего масштаба объекта.
        /// </summary>
        public void TeleportOwner(Vector3 newPosition, Quaternion newRotation)
        {
            TeleportOwner(newPosition, newRotation, transform.localScale);
        }
    }
}
