using UnityEngine;

namespace ZaoLastCatch.Player
{
    /// <summary>
    /// Unified interaction contract for all world objects (fish, boat helm, Repka chain, downed teammates, terminals).
    /// </summary>
    public interface IInteractable
    {
        /// <summary>
        /// Localized UI prompt text shown when the player aims at this object (e.g. "[E] Поднять").
        /// </summary>
        string GetPromptText(GameObject interactor);

        /// <summary>
        /// Whether the given interactor can currently interact with this object.
        /// </summary>
        bool CanInteract(GameObject interactor);

        /// <summary>
        /// Executes the interaction. Called on the interacting client (which may dispatch an RPC to Server).
        /// </summary>
        void Interact(GameObject interactor);

        /// <summary>
        /// Optional hold duration in seconds (0 = instant press).
        /// </summary>
        float InteractionHoldDuration => 0f;
    }
}
