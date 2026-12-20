#if UNITY_EDITOR
using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace ZaoLastCatch.Editor
{
    /// <summary>
    /// Automatic import pipeline for «ЗАО ПОСЛЕДНИЙ УЛОВ» (Docs/TECH_DESIGN.md Section 6.4).
    /// - Configures Humanoid Avatar & blendshapes on all character FBX files under Assets/_Project/Art/Characters/.
    /// - Enforces triangle budgets (logs warning if character > 15,000 tris, fish > 5,000, boat > 12,000, prop > 3,000).
    /// - Configures optimal Standalone PC texture compression (BC7 / BC5), sRGB flags, Mipmaps, and <= 2048 max size.
    /// </summary>
    public class ArtImportPostprocessor : AssetPostprocessor
    {
        private const string ProjectArtRoot = "Assets/_Project/Art/";
        private const string CharactersRoot = "Assets/_Project/Art/Characters/";
        private const string FishRoot = "Assets/_Project/Art/Fish/";
        private const string BoatRoot = "Assets/_Project/Art/Boat/";
        private const string PropsRoot = "Assets/_Project/Art/Props/";

        private const int MaxCharacterTriangles = 15000;
        private const int MaxFishTriangles = 5000;
        private const int MaxBoatTriangles = 12000;
        private const int MaxPropTriangles = 3000;
        private const int MaxAllowedTextureSize = 2048;

        private void OnPreprocessModel()
        {
            string normalizedPath = assetPath.Replace('\\', '/');
            if (!normalizedPath.StartsWith(ProjectArtRoot, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (!normalizedPath.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            ModelImporter importer = (ModelImporter)assetImporter;
            string fileName = Path.GetFileNameWithoutExtension(normalizedPath);
            bool allowReadWrite = fileName.EndsWith("_RW", StringComparison.OrdinalIgnoreCase);

            // Global mesh standards
            importer.importCameras = false;
            importer.importLights = false;
            importer.meshCompression = ModelImporterMeshCompression.Medium;
            importer.isReadable = allowReadWrite;
            importer.optimizeMeshPolygons = true;
            importer.optimizeMeshVertices = true;

            // Character-specific Humanoid Rig & BlendShapes setup (exclude first-person arms-only rig)
            if (normalizedPath.StartsWith(CharactersRoot, StringComparison.OrdinalIgnoreCase) &&
                !fileName.Equals("FP_Arms", StringComparison.OrdinalIgnoreCase) &&
                normalizedPath.IndexOf("/FP_Arms/", StringComparison.OrdinalIgnoreCase) < 0)
            {
                importer.animationType = ModelImporterAnimationType.Human;
                importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                importer.importBlendShapes = true;
                importer.isReadable = allowReadWrite;
            }
        }

        private void OnPostprocessModel(GameObject root)
        {
            string normalizedPath = assetPath.Replace('\\', '/');
            if (!normalizedPath.StartsWith(ProjectArtRoot, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            int totalTriangles = CountModelTriangles(root);
            int budgetLimit = ResolveTriangleBudget(normalizedPath, out string categoryName);

            if (budgetLimit > 0 && totalTriangles > budgetLimit)
            {
                Debug.LogWarning(
                    $"[ZAO Art Budget] {categoryName} model '{normalizedPath}' exceeds triangle budget: " +
                    $"{totalTriangles:N0} tris (limit: {budgetLimit:N0} tris). Please optimize LOD0 in Blender.",
                    root);
            }
        }

        private void OnPreprocessTexture()
        {
            string normalizedPath = assetPath.Replace('\\', '/');
            if (!normalizedPath.StartsWith(ProjectArtRoot, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            TextureImporter importer = (TextureImporter)assetImporter;
            string fileName = Path.GetFileNameWithoutExtension(normalizedPath);

            bool isNormalMap = EndsWithAny(fileName, "_Normal", "_NRM", "_Norm");
            bool isLinearMask = EndsWithAny(fileName, "_ORM", "_Mask", "_Roughness", "_Metallic", "_AO", "_Height");

            importer.mipmapEnabled = true;
            importer.streamingMipmaps = true;
            importer.anisoLevel = 4;

            if (isNormalMap)
            {
                importer.textureType = TextureImporterType.NormalMap;
                importer.sRGBTexture = false;
            }
            else if (isLinearMask)
            {
                importer.textureType = TextureImporterType.Default;
                importer.sRGBTexture = false;
            }
            else
            {
                importer.sRGBTexture = true;
            }

            int clampedMaxSize = Mathf.Min(importer.maxTextureSize > 0 ? importer.maxTextureSize : MaxAllowedTextureSize, MaxAllowedTextureSize);
            importer.maxTextureSize = clampedMaxSize;
            importer.crunchedCompression = false;
            importer.textureCompression = TextureImporterCompression.CompressedHQ;

            // Explicit Standalone PC platform settings: BC5 for normals, BC7 for Albedo & ORM
            TextureImporterPlatformSettings standalone = importer.GetPlatformTextureSettings("Standalone");
            standalone.overridden = true;
            standalone.maxTextureSize = clampedMaxSize;
            standalone.format = isNormalMap ? TextureImporterFormat.BC5 : TextureImporterFormat.BC7;
            standalone.textureCompression = TextureImporterCompression.CompressedHQ;
            standalone.crunchedCompression = false;
            importer.SetPlatformTextureSettings(standalone);
        }

        private static int CountModelTriangles(GameObject root)
        {
            int totalTriangles = 0;

            MeshFilter[] meshFilters = root.GetComponentsInChildren<MeshFilter>(includeInactive: true);
            for (int i = 0; i < meshFilters.Length; i++)
            {
                totalTriangles += CountMeshTriangles(meshFilters[i].sharedMesh);
            }

            SkinnedMeshRenderer[] skinnedRenderers = root.GetComponentsInChildren<SkinnedMeshRenderer>(includeInactive: true);
            for (int i = 0; i < skinnedRenderers.Length; i++)
            {
                totalTriangles += CountMeshTriangles(skinnedRenderers[i].sharedMesh);
            }

            return totalTriangles;
        }

        private static int CountMeshTriangles(Mesh mesh)
        {
            if (mesh == null)
            {
                return 0;
            }

            int tris = 0;
            int subMeshCount = mesh.subMeshCount;
            for (int s = 0; s < subMeshCount; s++)
            {
                tris += (int)(mesh.GetIndexCount(s) / 3u);
            }

            return tris;
        }

        private static int ResolveTriangleBudget(string normalizedPath, out string categoryName)
        {
            string fileName = Path.GetFileNameWithoutExtension(normalizedPath);

            if (normalizedPath.StartsWith(CharactersRoot, StringComparison.OrdinalIgnoreCase) ||
                fileName.StartsWith("SK_Char_", StringComparison.OrdinalIgnoreCase))
            {
                categoryName = "Character";
                return MaxCharacterTriangles;
            }

            if (normalizedPath.StartsWith(FishRoot, StringComparison.OrdinalIgnoreCase) ||
                fileName.StartsWith("SK_Fish_", StringComparison.OrdinalIgnoreCase))
            {
                categoryName = "Fish";
                return MaxFishTriangles;
            }

            if (normalizedPath.StartsWith(BoatRoot, StringComparison.OrdinalIgnoreCase) ||
                fileName.StartsWith("SM_Boat_", StringComparison.OrdinalIgnoreCase))
            {
                categoryName = "Boat";
                return MaxBoatTriangles;
            }

            if (normalizedPath.StartsWith(PropsRoot, StringComparison.OrdinalIgnoreCase))
            {
                categoryName = "Prop";
                return MaxPropTriangles;
            }

            categoryName = string.Empty;
            return 0;
        }

        private static bool EndsWithAny(string value, params string[] suffixes)
        {
            for (int i = 0; i < suffixes.Length; i++)
            {
                if (value.EndsWith(suffixes[i], StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
#endif
