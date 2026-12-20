using UnityEngine;

namespace ZaoLastCatch.Player
{
    /// <summary>
    /// Centralized layer name and index resolution for First-Person visibility separation.
    /// Layer 8 = LocalPlayerBody (hidden from owner's main camera, still casts shadows).
    /// Layer 9 = ViewModel (rendered exclusively by the URP Overlay FirstPersonArmsCamera).
    /// </summary>
    public static class ZaoLayerNames
    {
        public const string LocalPlayerBody = "LocalPlayerBody";
        public const string ViewModel = "ViewModel";

        public const int DefaultLocalPlayerBodyIndex = 8;
        public const int DefaultViewModelIndex = 9;

        public static int LocalPlayerBodyLayer
        {
            get
            {
                int idx = LayerMask.NameToLayer(LocalPlayerBody);
                return idx >= 0 ? idx : DefaultLocalPlayerBodyIndex;
            }
        }

        public static int ViewModelLayer
        {
            get
            {
                int idx = LayerMask.NameToLayer(ViewModel);
                return idx >= 0 ? idx : DefaultViewModelIndex;
            }
        }

        public static int LocalPlayerBodyMask => 1 << LocalPlayerBodyLayer;
        public static int ViewModelMask => 1 << ViewModelLayer;

        public static void SetLayerRecursively(GameObject root, int layer)
        {
            if (root == null || layer < 0 || layer > 31)
            {
                return;
            }

            root.layer = layer;
            Transform t = root.transform;
            for (int i = 0; i < t.childCount; i++)
            {
                SetLayerRecursively(t.GetChild(i).gameObject, layer);
            }
        }
    }
}
