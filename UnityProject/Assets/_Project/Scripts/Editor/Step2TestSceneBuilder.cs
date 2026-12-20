#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Unity.Netcode;
using Unity.Netcode.Components;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using ZaoLastCatch.Audio;
using ZaoLastCatch.Boat;
using ZaoLastCatch.CarryPhysics;
using ZaoLastCatch.Core;
using ZaoLastCatch.Core.Configs;
using ZaoLastCatch.Fishing;
using ZaoLastCatch.Networking;
using ZaoLastCatch.Player;
using ZaoLastCatch.UI;

namespace ZaoLastCatch.Editor
{
    /// <summary>
    /// Step 2 Editor pipeline for «ЗАО ПОСЛЕДНИЙ УЛОВ»:
    /// 1) Fix All Materials & Settings: ProjectSettings (productName, 1920x1080), TagManager layers
    ///    (LocalPlayerBody=8, ViewModel=9), manifest/texture URP material creation & FBX remapping,
    ///    saved line/preview/bobber/playground URP materials, SO configs, Humanoid animation controller,
    ///    and upgraded Player_ZAO & FishingBobber prefabs (real Prop_FishingRod.fbx + URP Overlay arms camera).
    /// 2) Build FPS Test Scene: creates Assets/_Project/Scenes/TestScene_FPS_Playground.unity with
    ///    solid pier colliders, steps/ramps/coyote-gaps/crouch-beam/anti-clip-wall obstacle course,
    ///    pier fishing zone, Kazanka boat, carry/throw test items, all 5 animated friend NPCs,
    ///    pure uGUI diagnostic HUD (0 OnGUI), and auto-starting local host.
    /// </summary>
    public static class Step2TestSceneBuilder
    {
        private const string ConfigRoot = "Assets/_Project/ScriptableObjects/Configs";
        private const string MatRoot = "Assets/_Project/Art/Materials";
        private const string TexRoot = "Assets/_Project/Art/Textures";
        private const string AnimRoot = "Assets/_Project/Art/Animations";
        private const string PrefabRoot = "Assets/_Project/Prefabs";
        private const string SoRoot = "Assets/_Project/ScriptableObjects";
        private const string TestScenePath = "Assets/_Project/Scenes/TestScene_FPS_Playground.unity";
        private const string ManifestPath = "Assets/_Project/Art/Textures/material_manifest.json";

        private const string PlayerConfigPath = ConfigRoot + "/PlayerMovementConfig.asset";
        private const string FishingConfigPath = ConfigRoot + "/FishingConfig.asset";
        private const string CharControllerPath = AnimRoot + "/ZAO_Character_Controller.controller";

        private const string MatFishingLinePath = MatRoot + "/Mat_FishingLine.mat";
        private const string MatCastPreviewPath = MatRoot + "/Mat_CastPreview.mat";
        private const string MatBobberRedPath = MatRoot + "/Mat_BobberRed.mat";
        private const string MatWaterPath = MatRoot + "/Mat_SwampWater.mat";
        private const string WaterMeshPath = PrefabRoot + "/Mesh_SwampWater400x400.asset";
        private const string NetPrefabsListPath = PrefabRoot + "/ZAO_NetworkPrefabsList.asset";

        private static readonly string[] CharacterFbxPaths =
        {
            "Assets/_Project/Art/Characters/01_Igor/Igor.fbx",
            "Assets/_Project/Art/Characters/02_Nekit/Nekit.fbx",
            "Assets/_Project/Art/Characters/03_Naruto/Naruto.fbx",
            "Assets/_Project/Art/Characters/04_UNTR/UNTR.fbx",
            "Assets/_Project/Art/Characters/05_Eldar/Eldar.fbx",
            "Assets/_Project/Art/Characters/06_Sparta/Sparta.fbx"
        };

        private static readonly string[] CharacterDisplayNames =
        {
            "Igor", "Nekit", "Naruto", "UNTR", "Eldar", "Sparta"
        };

        [MenuItem("Tools/ZAO Last Catch/Step 2/1. Fix All Materials & Settings", priority = 100)]
        public static void FixAllMaterialsAndSettings()
        {
            Debug.Log("[Step2Builder] === Step 2.1: Fixing Project Settings, Layers, URP Materials, Configs & Prefabs ===");
            EnsureDirectories();

            ConfigureProjectSettings();
            ConfigureTagManagerLayers();

            PlayerMovementConfigSO moveConfig = EnsurePlayerMovementConfig();
            FishingConfigSO fishConfig = EnsureFishingConfig();

            EnsureSavedUtilityMaterials();
            int remappedCount = BuildAndRemapManifestMaterials();
            AnimatorController charAnimController = EnsureCharacterAnimatorController();

            GameDatabaseSO database = AssetDatabase.LoadAssetAtPath<GameDatabaseSO>($"{SoRoot}/Database/GameDatabase.asset");
            GameObject bobberPrefab = RebuildBobberPrefab();
            GameObject playerPrefab = RebuildPlayerPrefab(moveConfig, fishConfig, database, bobberPrefab, charAnimController);

            EnsureNetworkPrefabsRegistered(playerPrefab, bobberPrefab);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[Step2Builder] Step 2.1 complete! Remapped FBX materials: {remappedCount}, Player_ZAO & FishingBobber upgraded with saved URP materials.");
        }

        [MenuItem("Tools/ZAO Last Catch/Step 2/2. Build FPS Test Scene", priority = 101)]
        public static void BuildFpsTestScene()
        {
            Debug.Log("[Step2Builder] === Step 2.2: Building TestScene_FPS_Playground.unity ===");
            EnsureDirectories();

            // Guarantee Step 2.1 assets exist before constructing the playground scene
            if (AssetDatabase.LoadAssetAtPath<PlayerMovementConfigSO>(PlayerConfigPath) == null ||
                AssetDatabase.LoadAssetAtPath<Material>(MatFishingLinePath) == null ||
                AssetDatabase.LoadAssetAtPath<AnimatorController>(CharControllerPath) == null)
            {
                FixAllMaterialsAndSettings();
            }

            GameDatabaseSO database = AssetDatabase.LoadAssetAtPath<GameDatabaseSO>($"{SoRoot}/Database/GameDatabase.asset");
            SfxLibrarySO sfxLibrary = AssetDatabase.LoadAssetAtPath<SfxLibrarySO>($"{SoRoot}/Database/SfxLibrary.asset");
            AnimatorController charController = AssetDatabase.LoadAssetAtPath<AnimatorController>(CharControllerPath);

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // 1. Lighting & Atmosphere
            ConfigureSceneLightingAndFog();

            // Fallback overview camera (disabled automatically once local host spawns Player_ZAO)
            GameObject lobbyCamObj = new GameObject("LobbyOverviewCamera");
            Camera lobbyCam = lobbyCamObj.AddComponent<Camera>();
            lobbyCam.fieldOfView = 70f;
            lobbyCamObj.tag = "MainCamera";
            lobbyCamObj.AddComponent<AudioListener>();
            lobbyCamObj.transform.position = new Vector3(-6f, 6.5f, -12f);
            lobbyCamObj.transform.LookAt(new Vector3(0f, 1.8f, 4f));

            // 2. Water + WaveHeightProvider + Swamp Floor
            WaveHeightProvider waveProvider = BuildWaterAndFloor();

            // 3. Pier Base with REAL Mesh + Box Colliders
            Bounds pierBounds = BuildPierWithRealColliders(out float pierDeckTopY, out Vector3 pierCenter);

            // Spawn point strictly at Y = 1.6m above the pier deck!
            GameObject spawnPointObj = new GameObject("PlayerSpawnPoint");
            Vector3 spawnPos = new Vector3(pierCenter.x, pierDeckTopY + 1.6f, pierBounds.min.z + Mathf.Min(3.5f, pierBounds.size.z * 0.35f));
            spawnPointObj.transform.position = spawnPos;
            spawnPointObj.transform.rotation = Quaternion.Euler(0f, 0f, 0f);

            // 4. FPS Movement & Anti-Clipping Training Playground right next to the Pier
            BuildMovementPlayground(pierBounds, pierDeckTopY);

            // 5. Pier Fishing Zone (right off the pier edge, fast bite in first minute!)
            BuildPierFishingZone(pierBounds, database);

            // 6. Boat_Kazanka moored beside the pier gangway
            PlaceMooredBoat(pierBounds);

            // 7. Carry / Highlight / Throw Test Items on the pier deck
            PlaceTestCarryables(pierCenter, pierDeckTopY, pierBounds);

            // 8. All 5 other friends standing on the pier in lively Idle animations
            PlaceFiveAnimatedFriends(pierCenter, pierDeckTopY, pierBounds, charController);

            // 9. Managers (NetworkManager, Session, Registry, Audio, Juice, Save, Auto-Host Bootstrapper)
            BuildTestSceneManagers(sfxLibrary, spawnPointObj.transform, waveProvider);

            // 10. Clean Pure-uGUI Diagnostic HUD (ZERO OnGUI!)
            BuildDiagnosticUguiHud();

            EditorSceneManager.SaveScene(scene, TestScenePath);
            RegisterSceneInBuildSettings(TestScenePath);
            AssetDatabase.SaveAssets();
            Debug.Log($"[Step2Builder] Step 2.2 complete! Test scene saved to '{TestScenePath}' (Spawn Y={spawnPos.y:F2}m, PierDeckY={pierDeckTopY:F2}m).");
        }

        /// <summary>
        /// Batchmode entry point: runs Step 2.1 and Step 2.2 back-to-back.
        /// </summary>
        public static void RunStep2FullSetup()
        {
            try
            {
                FixAllMaterialsAndSettings();
                // Rebuild Player_ZAO prefab (with updated hand-socket rod grip & CatchRevealAnimator) + TestScene!
                PlayerMovementConfigSO moveCfg = EnsurePlayerMovementConfig();
                FishingConfigSO fishCfg = EnsureFishingConfig();
                GameDatabaseSO db = AssetDatabase.LoadAssetAtPath<GameDatabaseSO>($"{SoRoot}/Database/GameDatabase.asset");
                GameObject bobberPref = AssetDatabase.LoadAssetAtPath<GameObject>($"{PrefabRoot}/FishingBobber.prefab");
                AnimatorController charCtrl = AssetDatabase.LoadAssetAtPath<AnimatorController>($"{AnimRoot}/ZAO_Character_Controller.controller");
                RebuildPlayerPrefab(moveCfg, fishCfg, db, bobberPref, charCtrl);
                AssetDatabase.SaveAssets();

                BuildFpsTestScene();
            }
            catch (Exception ex)
            {
                Debug.LogError($"[Step2Builder] RunStep2FullSetup failed: {ex}");
                if (Application.isBatchMode)
                {
                    EditorApplication.Exit(1);
                }
            }
        }

        [MenuItem("Tools/ZAO Last Catch/Step 2/3. Build Step 2 Test EXE", priority = 203)]
        public static void BuildStep2TestExe()
        {
            try
            {
                // Rebuild Player_ZAO prefab (with updated hand-socket rod grip & CatchRevealAnimator) + TestScene!
                PlayerMovementConfigSO moveCfg = EnsurePlayerMovementConfig();
                FishingConfigSO fishCfg = EnsureFishingConfig();
                GameDatabaseSO db = AssetDatabase.LoadAssetAtPath<GameDatabaseSO>($"{SoRoot}/Database/GameDatabase.asset");
                GameObject bobberPref = AssetDatabase.LoadAssetAtPath<GameObject>($"{PrefabRoot}/FishingBobber.prefab");
                AnimatorController charCtrl = AssetDatabase.LoadAssetAtPath<AnimatorController>($"{AnimRoot}/ZAO_Character_Controller.controller");
                RebuildPlayerPrefab(moveCfg, fishCfg, db, bobberPref, charCtrl);
                AssetDatabase.SaveAssets();

                BuildFpsTestScene();

                string outExe = "B:/f/freeclodecode/project/ZAO_Posledniy_Ulov/Builds/Step2_FPS_Test/Step2_FPS_Test.exe";
                string outDir = Path.GetDirectoryName(outExe);
                if (!string.IsNullOrEmpty(outDir) && !Directory.Exists(outDir))
                {
                    Directory.CreateDirectory(outDir);
                }

                BuildPlayerOptions opts = new BuildPlayerOptions
                {
                    scenes = new[] { TestScenePath },
                    locationPathName = outExe,
                    target = BuildTarget.StandaloneWindows64,
                    options = BuildOptions.None
                };

                var report = BuildPipeline.BuildPlayer(opts);
                if (report.summary.result == UnityEditor.Build.Reporting.BuildResult.Succeeded)
                {
                    Debug.Log($"[Step2Builder] STEP 2 TEST EXE SUCCEEDED: {outExe} ({report.summary.totalSize / (1024.0 * 1024.0):F1} MB, {report.summary.totalTime.TotalSeconds:F1}s)");
                }
                else
                {
                    Debug.LogError($"[Step2Builder] STEP 2 TEST EXE FAILED: {report.summary.result} (Errors: {report.summary.totalErrors})");
                    if (Application.isBatchMode) EditorApplication.Exit(1);
                }
            }
            catch (Exception ex)
            {
                Debug.LogError($"[Step2Builder] BuildStep2TestExe exception: {ex}");
                if (Application.isBatchMode) EditorApplication.Exit(1);
            }
        }

        #region 1. Project Settings & TagManager Layers

        private static void ConfigureProjectSettings()
        {
            PlayerSettings.productName = "ЗАО ПОСЛЕДНИЙ УЛОВ";
            PlayerSettings.companyName = "ZAO Last Catch Studio";
            PlayerSettings.defaultScreenWidth = 1920;
            PlayerSettings.defaultScreenHeight = 1080;
            PlayerSettings.defaultIsNativeResolution = false;
            PlayerSettings.runInBackground = true;
            Debug.Log("[Step2Builder] PlayerSettings updated: 'ЗАО ПОСЛЕДНИЙ УЛОВ' | ZAO Last Catch Studio | 1920x1080.");
        }

        private static void ConfigureTagManagerLayers()
        {
            UnityEngine.Object[] assets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset");
            if (assets == null || assets.Length == 0)
            {
                Debug.LogWarning("[Step2Builder] Could not load ProjectSettings/TagManager.asset.");
                return;
            }

            SerializedObject tagManager = new SerializedObject(assets[0]);
            SerializedProperty layersProp = tagManager.FindProperty("layers");
            if (layersProp == null || !layersProp.isArray)
            {
                return;
            }

            SetLayerAtIndex(layersProp, ZaoLayerNames.DefaultLocalPlayerBodyIndex, ZaoLayerNames.LocalPlayerBody);
            SetLayerAtIndex(layersProp, ZaoLayerNames.DefaultViewModelIndex, ZaoLayerNames.ViewModel);

            tagManager.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssets();
            Debug.Log($"[Step2Builder] TagManager layers configured: [{ZaoLayerNames.DefaultLocalPlayerBodyIndex}]={ZaoLayerNames.LocalPlayerBody}, [{ZaoLayerNames.DefaultViewModelIndex}]={ZaoLayerNames.ViewModel}.");
        }

        private static void SetLayerAtIndex(SerializedProperty layersProp, int index, string layerName)
        {
            if (index < layersProp.arraySize)
            {
                SerializedProperty elem = layersProp.GetArrayElementAtIndex(index);
                if (elem != null && elem.stringValue != layerName)
                {
                    elem.stringValue = layerName;
                }
            }
        }

        #endregion

        #region 2. Config ScriptableObjects & Saved URP Materials

        private static PlayerMovementConfigSO EnsurePlayerMovementConfig()
        {
            PlayerMovementConfigSO cfg = AssetDatabase.LoadAssetAtPath<PlayerMovementConfigSO>(PlayerConfigPath);
            if (cfg == null)
            {
                cfg = ScriptableObject.CreateInstance<PlayerMovementConfigSO>();
                AssetDatabase.CreateAsset(cfg, PlayerConfigPath);
                EditorUtility.SetDirty(cfg);
            }
            return cfg;
        }

        private static FishingConfigSO EnsureFishingConfig()
        {
            FishingConfigSO cfg = AssetDatabase.LoadAssetAtPath<FishingConfigSO>(FishingConfigPath);
            if (cfg == null)
            {
                cfg = ScriptableObject.CreateInstance<FishingConfigSO>();
                AssetDatabase.CreateAsset(cfg, FishingConfigPath);
                EditorUtility.SetDirty(cfg);
            }
            return cfg;
        }

        private static void EnsureSavedUtilityMaterials()
        {
            // Line & Cast Preview (URP Unlit - zero magenta!)
            CreateOrUpdateUnlitMaterial(MatFishingLinePath, new Color(0.95f, 0.98f, 1.0f, 0.92f), transparent: false);
            CreateOrUpdateUnlitMaterial(MatCastPreviewPath, new Color(0.28f, 0.92f, 1.0f, 0.78f), transparent: true);

            // Bobber & ViewModel fallback materials (ZAO/StylizedToonPBR)
            CreateOrUpdateToonMaterial(MatBobberRedPath, new Color(0.95f, 0.22f, 0.12f, 1f), smoothness: 0.55f);
            CreateOrUpdateToonMaterial($"{MatRoot}/Mat_FPArmsSleeve.mat", new Color(0.84f, 0.44f, 0.12f, 1f), smoothness: 0.28f);
            CreateOrUpdateToonMaterial($"{MatRoot}/Mat_FPArmsGlove.mat", new Color(0.22f, 0.24f, 0.28f, 1f), smoothness: 0.32f);
            CreateOrUpdateToonMaterial($"{MatRoot}/Mat_FlashlightBody.mat", new Color(0.18f, 0.20f, 0.22f, 1f), smoothness: 0.65f, metallic: 0.5f);

            // Playground obstacle course saved materials
            CreateOrUpdateToonMaterial($"{MatRoot}/Mat_PlaygroundDeck.mat", new Color(0.45f, 0.36f, 0.26f, 1f), smoothness: 0.22f);
            CreateOrUpdateToonMaterial($"{MatRoot}/Mat_PlaygroundStep.mat", new Color(0.32f, 0.56f, 0.72f, 1f), smoothness: 0.30f);
            CreateOrUpdateToonMaterial($"{MatRoot}/Mat_PlaygroundRamp.mat", new Color(0.42f, 0.68f, 0.38f, 1f), smoothness: 0.28f);
            CreateOrUpdateToonMaterial($"{MatRoot}/Mat_PlaygroundBeam.mat", new Color(0.86f, 0.52f, 0.18f, 1f), smoothness: 0.32f);
            CreateOrUpdateToonMaterial($"{MatRoot}/Mat_PlaygroundWall.mat", new Color(0.56f, 0.34f, 0.32f, 1f), smoothness: 0.22f);
            CreateOrUpdateToonMaterial($"{MatRoot}/Mat_SwampFloor.mat", new Color(0.11f, 0.14f, 0.10f, 1f), smoothness: 0.15f);
        }

        private static Material CreateOrUpdateUnlitMaterial(string assetPath, Color color, bool transparent)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null)
            {
                shader = Shader.Find("Sprites/Default");
            }

            Material mat = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, assetPath);
            }
            else
            {
                mat.shader = shader;
            }

            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);

            if (transparent && mat.HasProperty("_Surface"))
            {
                mat.SetFloat("_Surface", 1f); // Transparent
                mat.SetFloat("_Blend", 0f);   // Alpha
                mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                mat.SetInt("_ZWrite", 0);
                mat.renderQueue = (int)RenderQueue.Transparent;
                mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            }

            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material CreateOrUpdateToonMaterial(
            string assetPath,
            Color baseColor,
            Texture2D albedoMap = null,
            Texture2D normalMap = null,
            Texture2D emissionMap = null,
            float smoothness = 0.35f,
            float metallic = 0f,
            Color? emissionColor = null)
        {
            Shader shader = Shader.Find("ZAO/StylizedToonPBR");
            if (shader == null)
            {
                shader = Shader.Find("Universal Render Pipeline/Lit");
            }

            Material mat = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, assetPath);
            }
            else
            {
                mat.shader = shader;
            }

            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", baseColor);
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", albedoMap);
            if (normalMap != null && mat.HasProperty("_BumpMap")) mat.SetTexture("_BumpMap", normalMap);
            if (mat.HasProperty("_EmissionMap")) mat.SetTexture("_EmissionMap", emissionMap);
            if (mat.HasProperty("_EmissionColor")) mat.SetColor("_EmissionColor", emissionColor ?? Color.black);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", Mathf.Clamp01(smoothness));
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", Mathf.Clamp01(metallic));

            EditorUtility.SetDirty(mat);
            return mat;
        }

        private class ManifestMaterialSpec
        {
            public string TextureFile;
            public string BaseColorHex;
            public float Roughness = 0.65f;
            public float Metallic;
            public string EmissionHex;
            public float EmissionStrength;
            public bool EmissionUsesTexture;
        }

        /// <summary>
        /// Reads Assets/_Project/Art/Textures/material_manifest.json (nested fbxPath -> matName -> spec)
        /// plus scans Assets/_Project/Art/Textures/*.png to create saved ZAO/StylizedToonPBR materials
        /// with Albedo, Smoothness (1-roughness), Metallic, and Emission, and remaps them onto all FBX models
        /// via ModelImporter.AddRemap.
        /// </summary>
        private static int BuildAndRemapManifestMaterials()
        {
            Dictionary<string, Texture2D> texturesByKey = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, Dictionary<string, ManifestMaterialSpec>> manifestByFbx =
                new Dictionary<string, Dictionary<string, ManifestMaterialSpec>>(StringComparer.OrdinalIgnoreCase);

            // 1. Index all PNG textures in Assets/_Project/Art/
            string[] texGuids = AssetDatabase.FindAssets("t:Texture2D", new[] { "Assets/_Project/Art" });
            for (int i = 0; i < texGuids.Length; i++)
            {
                string texPath = AssetDatabase.GUIDToAssetPath(texGuids[i]).Replace('\\', '/');
                Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
                if (tex == null) continue;

                texturesByKey[texPath] = tex;
                texturesByKey[Path.GetFileName(texPath)] = tex;
                texturesByKey[Path.GetFileNameWithoutExtension(texPath)] = tex;
            }

            // 2. Parse material_manifest.json (fbxPath -> matName -> ManifestMaterialSpec)
            if (File.Exists(ManifestPath))
            {
                try
                {
                    string json = File.ReadAllText(ManifestPath);
                    ParseNestedManifestJson(json, manifestByFbx);
                    Debug.Log($"[Step2Builder] Parsed material_manifest.json: {manifestByFbx.Count} FBX models indexed.");
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[Step2Builder] Failed parsing material_manifest.json: {ex.Message}");
                }
            }
            else
            {
                Debug.Log("[Step2Builder] material_manifest.json not found — using texture filename scan & stylized fallback palette.");
            }

            // 3. Process every FBX under Assets/_Project/Art/
            string[] fbxGuids = AssetDatabase.FindAssets("t:Model", new[] { "Assets/_Project/Art" });
            int totalRemapped = 0;

            for (int i = 0; i < fbxGuids.Length; i++)
            {
                string fbxPath = AssetDatabase.GUIDToAssetPath(fbxGuids[i]).Replace('\\', '/');
                if (!fbxPath.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                ModelImporter importer = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
                if (importer == null)
                {
                    continue;
                }

                string fbxName = Path.GetFileNameWithoutExtension(fbxPath);
                manifestByFbx.TryGetValue(fbxPath, out Dictionary<string, ManifestMaterialSpec> fbxManifest);
                if (fbxManifest == null)
                {
                    manifestByFbx.TryGetValue(fbxName, out fbxManifest);
                }

                // Collect embedded material names from the imported FBX sub-assets
                UnityEngine.Object[] subAssets = AssetDatabase.LoadAllAssetsAtPath(fbxPath);
                List<string> embeddedMatNames = new List<string>();
                for (int s = 0; s < subAssets.Length; s++)
                {
                    if (subAssets[s] is Material embeddedMat && !embeddedMatNames.Contains(embeddedMat.name))
                    {
                        embeddedMatNames.Add(embeddedMat.name);
                    }
                }

                // Also include any manifest material names in case FBX has unextracted slots
                if (fbxManifest != null)
                {
                    foreach (string manifestMatName in fbxManifest.Keys)
                    {
                        if (!embeddedMatNames.Contains(manifestMatName))
                        {
                            embeddedMatNames.Add(manifestMatName);
                        }
                    }
                }

                if (embeddedMatNames.Count == 0)
                {
                    continue;
                }

                bool importerChanged = false;
                for (int m = 0; m < embeddedMatNames.Count; m++)
                {
                    string matName = embeddedMatNames[m];
                    ManifestMaterialSpec spec = null;
                    if (fbxManifest != null)
                    {
                        fbxManifest.TryGetValue(matName, out spec);
                    }

                    Texture2D albedoTex = null;
                    Color baseColor = Color.white;
                    float smoothness = 0.35f;
                    float metallic = 0f;
                    Color emissionCol = Color.black;
                    Texture2D emissionMap = null;

                    if (spec != null)
                    {
                        if (!string.IsNullOrEmpty(spec.TextureFile))
                        {
                            string normTex = spec.TextureFile.Replace('\\', '/');
                            if (!texturesByKey.TryGetValue(normTex, out albedoTex))
                            {
                                texturesByKey.TryGetValue(Path.GetFileName(normTex), out albedoTex);
                            }
                            if (albedoTex == null)
                            {
                                albedoTex = AssetDatabase.LoadAssetAtPath<Texture2D>(normTex);
                            }
                        }

                        if (albedoTex != null)
                        {
                            baseColor = Color.white;
                        }
                        else if (!string.IsNullOrEmpty(spec.BaseColorHex) && ColorUtility.TryParseHtmlString(spec.BaseColorHex, out Color parsedBase))
                        {
                            baseColor = parsedBase;
                        }
                        else
                        {
                            baseColor = ResolveFallbackMaterialColor(fbxName, matName, subAssets);
                        }

                        smoothness = Mathf.Clamp01(1.0f - spec.Roughness);
                        metallic = Mathf.Clamp01(spec.Metallic);

                        if (spec.EmissionStrength > 0.001f)
                        {
                            Color emBase = Color.white;
                            if (!string.IsNullOrEmpty(spec.EmissionHex) && ColorUtility.TryParseHtmlString(spec.EmissionHex, out Color parsedEm))
                            {
                                emBase = parsedEm;
                            }

                            emissionCol = emBase * Mathf.Min(spec.EmissionStrength, 4.0f);
                            emissionMap = spec.EmissionUsesTexture ? albedoTex : null;
                        }
                    }
                    else
                    {
                        // Fallback filename matching: <FbxName>_<MatName>.png or <MatName>.png
                        texturesByKey.TryGetValue($"{fbxName}_{matName}", out albedoTex);
                        if (albedoTex == null) texturesByKey.TryGetValue(matName, out albedoTex);
                        if (albedoTex == null) texturesByKey.TryGetValue(fbxName, out albedoTex);

                        baseColor = albedoTex != null ? Color.white : ResolveFallbackMaterialColor(fbxName, matName, subAssets);
                    }

                    string safeMatFile = SanitizeFileName($"Mat_{fbxName}_{matName}");
                    string matAssetPath = $"{MatRoot}/{safeMatFile}.mat";
                    Material urpMat = CreateOrUpdateToonMaterial(
                        matAssetPath,
                        baseColor,
                        albedoTex,
                        normalMap: null,
                        emissionMap: emissionMap,
                        smoothness: smoothness,
                        metallic: metallic,
                        emissionColor: emissionCol);

                    AssetImporter.SourceAssetIdentifier id = new AssetImporter.SourceAssetIdentifier(typeof(Material), matName);
                    importer.AddRemap(id, urpMat);
                    importerChanged = true;
                    totalRemapped++;
                }

                if (importerChanged)
                {
                    importer.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
                    importer.SaveAndReimport();
                }
            }

            return totalRemapped;
        }

        private static void ParseNestedManifestJson(string json, Dictionary<string, Dictionary<string, ManifestMaterialSpec>> output)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return;
            }

            // Walk top-level JSON object: { "fbxPath": { "matName": { ...fields... }, ... }, ... }
            int pos = 0;
            int len = json.Length;
            SkipWhitespace(json, ref pos);
            if (pos >= len || json[pos] != '{') return;
            pos++; // skip outer '{'

            while (pos < len)
            {
                SkipWhitespace(json, ref pos);
                if (pos >= len || json[pos] == '}') break;
                if (json[pos] == ',') { pos++; continue; }

                string fbxKey = ReadJsonString(json, ref pos);
                SkipWhitespace(json, ref pos);
                if (pos < len && json[pos] == ':') pos++;
                SkipWhitespace(json, ref pos);

                if (pos < len && json[pos] == '{')
                {
                    int blockStart = pos;
                    int blockEnd = FindMatchingBrace(json, pos);
                    if (blockEnd > blockStart)
                    {
                        string matDictBody = json.Substring(blockStart + 1, blockEnd - blockStart - 1);
                        Dictionary<string, ManifestMaterialSpec> matDict = ParseMaterialDictionary(matDictBody);
                        if (!string.IsNullOrEmpty(fbxKey) && matDict.Count > 0)
                        {
                            string normPath = fbxKey.Replace('\\', '/');
                            output[normPath] = matDict;
                            output[Path.GetFileNameWithoutExtension(normPath)] = matDict;
                        }
                        pos = blockEnd + 1;
                    }
                    else
                    {
                        break;
                    }
                }
                else
                {
                    break;
                }
            }
        }

        private static Dictionary<string, ManifestMaterialSpec> ParseMaterialDictionary(string body)
        {
            Dictionary<string, ManifestMaterialSpec> dict = new Dictionary<string, ManifestMaterialSpec>(StringComparer.OrdinalIgnoreCase);
            int pos = 0;
            int len = body.Length;

            while (pos < len)
            {
                SkipWhitespace(body, ref pos);
                if (pos >= len) break;
                if (body[pos] == ',') { pos++; continue; }
                if (body[pos] != '"') { pos++; continue; }

                string matName = ReadJsonString(body, ref pos);
                SkipWhitespace(body, ref pos);
                if (pos < len && body[pos] == ':') pos++;
                SkipWhitespace(body, ref pos);

                if (pos < len && body[pos] == '{')
                {
                    int blockStart = pos;
                    int blockEnd = FindMatchingBrace(body, pos);
                    if (blockEnd > blockStart)
                    {
                        string specJson = body.Substring(blockStart, blockEnd - blockStart + 1);
                        ManifestMaterialSpec spec = new ManifestMaterialSpec
                        {
                            TextureFile = ExtractJsonStringField(specJson, "textureFile", "albedo", "texture", "baseMap"),
                            BaseColorHex = ExtractJsonStringField(specJson, "baseColorHex", "colorHex"),
                            Roughness = ExtractJsonFloatField(specJson, "roughness", 0.65f),
                            Metallic = ExtractJsonFloatField(specJson, "metallic", 0f),
                            EmissionHex = ExtractJsonStringField(specJson, "emissionHex"),
                            EmissionStrength = ExtractJsonFloatField(specJson, "emissionStrength", 0f),
                            EmissionUsesTexture = ExtractJsonBoolField(specJson, "emissionUsesTexture", false)
                        };
                        if (!string.IsNullOrEmpty(matName))
                        {
                            dict[matName] = spec;
                        }
                        pos = blockEnd + 1;
                    }
                    else
                    {
                        break;
                    }
                }
            }

            return dict;
        }

        private static void SkipWhitespace(string s, ref int pos)
        {
            while (pos < s.Length && char.IsWhiteSpace(s[pos])) pos++;
        }

        private static string ReadJsonString(string s, ref int pos)
        {
            SkipWhitespace(s, ref pos);
            if (pos >= s.Length || s[pos] != '"') return string.Empty;
            pos++; // skip opening quote
            int start = pos;
            while (pos < s.Length && s[pos] != '"')
            {
                if (s[pos] == '\\' && pos + 1 < s.Length) pos += 2;
                else pos++;
            }
            string result = s.Substring(start, pos - start);
            if (pos < s.Length && s[pos] == '"') pos++;
            return result;
        }

        private static int FindMatchingBrace(string s, int openBracePos)
        {
            int depth = 0;
            bool inString = false;
            for (int i = openBracePos; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '"' && (i == 0 || s[i - 1] != '\\'))
                {
                    inString = !inString;
                }
                else if (!inString)
                {
                    if (c == '{') depth++;
                    else if (c == '}')
                    {
                        depth--;
                        if (depth == 0) return i;
                    }
                }
            }
            return -1;
        }

        private static string ExtractJsonStringField(string jsonObject, params string[] fieldNames)
        {
            for (int i = 0; i < fieldNames.Length; i++)
            {
                Match m = Regex.Match(jsonObject, $@"""{fieldNames[i]}""\s*:\s*""([^""]*)""", RegexOptions.IgnoreCase);
                if (m.Success)
                {
                    return m.Groups[1].Value;
                }
            }
            return null;
        }

        private static float ExtractJsonFloatField(string jsonObject, string fieldName, float defaultValue)
        {
            Match m = Regex.Match(jsonObject, $@"""{fieldName}""\s*:\s*(-?\d+(?:\.\d+)?)", RegexOptions.IgnoreCase);
            if (m.Success && float.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float parsed))
            {
                return parsed;
            }
            return defaultValue;
        }

        private static bool ExtractJsonBoolField(string jsonObject, string fieldName, bool defaultValue)
        {
            Match m = Regex.Match(jsonObject, $@"""{fieldName}""\s*:\s*(true|false)", RegexOptions.IgnoreCase);
            if (m.Success)
            {
                return string.Equals(m.Groups[1].Value, "true", StringComparison.OrdinalIgnoreCase);
            }
            return defaultValue;
        }

        private static Color ResolveFallbackMaterialColor(string fbxName, string matName, UnityEngine.Object[] subAssets)
        {
            // First try to read the embedded FBX material's diffuse color (from Blender Principled BSDF Base Color)
            for (int i = 0; i < subAssets.Length; i++)
            {
                if (subAssets[i] is Material m && m.name == matName)
                {
                    if (m.HasProperty("_BaseColor"))
                    {
                        Color c = m.GetColor("_BaseColor");
                        if (!IsPlainDefaultGray(c)) return c;
                    }
                    if (m.HasProperty("_Color"))
                    {
                        Color c = m.GetColor("_Color");
                        if (!IsPlainDefaultGray(c)) return c;
                    }
                }
            }

            // Semantic stylized color fallback by name so nothing is ever flat white/gray
            string lower = $"{fbxName}_{matName}".ToLowerInvariant();
            if (lower.Contains("skin") || lower.Contains("face") || lower.Contains("head")) return new Color(0.92f, 0.74f, 0.60f);
            if (lower.Contains("hair") || lower.Contains("beard")) return new Color(0.24f, 0.17f, 0.12f);
            if (lower.Contains("wood") || lower.Contains("pier") || lower.Contains("plank") || lower.Contains("rooster") || lower.Contains("box")) return new Color(0.50f, 0.36f, 0.22f);
            if (lower.Contains("rod") || lower.Contains("fishing")) return new Color(0.28f, 0.36f, 0.20f);
            if (lower.Contains("boat") || lower.Contains("kazanka") || lower.Contains("hull")) return new Color(0.24f, 0.44f, 0.48f);
            if (lower.Contains("fridge")) return new Color(0.80f, 0.88f, 0.90f);
            if (lower.Contains("catfish")) return new Color(0.26f, 0.30f, 0.38f);
            if (lower.Contains("eel")) return new Color(0.94f, 0.78f, 0.16f);
            if (lower.Contains("squid")) return new Color(0.72f, 0.34f, 0.44f);
            if (lower.Contains("igor")) return new Color(0.88f, 0.46f, 0.14f);
            if (lower.Contains("nekit")) return new Color(0.22f, 0.56f, 0.32f);
            if (lower.Contains("naruto")) return new Color(0.95f, 0.54f, 0.12f);
            if (lower.Contains("untr")) return new Color(0.26f, 0.42f, 0.78f);
            if (lower.Contains("eldar")) return new Color(0.68f, 0.26f, 0.24f);
            if (lower.Contains("sparta")) return new Color(0.76f, 0.62f, 0.20f);
            if (lower.Contains("booth") || lower.Contains("metal") || lower.Contains("rust")) return new Color(0.42f, 0.44f, 0.40f);
            if (lower.Contains("tree") || lower.Contains("reed") || lower.Contains("leaf")) return new Color(0.24f, 0.42f, 0.20f);

            return new Color(0.62f, 0.65f, 0.60f);
        }

        private static bool IsPlainDefaultGray(Color c)
        {
            bool nearWhite = c.r > 0.78f && c.g > 0.78f && c.b > 0.78f && Mathf.Abs(c.r - c.g) < 0.02f && Mathf.Abs(c.g - c.b) < 0.02f;
            bool nearMidGray = Mathf.Abs(c.r - 0.5f) < 0.04f && Mathf.Abs(c.g - 0.5f) < 0.04f && Mathf.Abs(c.b - 0.5f) < 0.04f;
            return nearWhite || nearMidGray;
        }

        private static string SanitizeFileName(string raw)
        {
            char[] invalid = Path.GetInvalidFileNameChars();
            string clean = raw.Replace(' ', '_').Replace('.', '_');
            for (int i = 0; i < invalid.Length; i++)
            {
                clean = clean.Replace(invalid[i], '_');
            }
            return clean;
        }

        #endregion

        #region 3. Humanoid Animation Clips & AnimatorController Generator

        private static AnimatorController EnsureCharacterAnimatorController()
        {
            AnimationClip idleClip = CreateHumanoidMuscleClip(
                $"{AnimRoot}/Anim_Idle.anim", duration: 2.4f, loop: true,
                new MuscleCurveSpec("Left Arm Down-Up", -0.68f, -0.64f, -0.68f),
                new MuscleCurveSpec("Right Arm Down-Up", -0.68f, -0.64f, -0.68f),
                new MuscleCurveSpec("Left Arm Front-Back", 0.05f, 0.08f, 0.05f),
                new MuscleCurveSpec("Right Arm Front-Back", 0.05f, 0.08f, 0.05f),
                new MuscleCurveSpec("Left Forearm Stretch", 0.68f, 0.62f, 0.68f),
                new MuscleCurveSpec("Right Forearm Stretch", 0.68f, 0.62f, 0.68f),
                new MuscleCurveSpec("Chest Front-Back", -0.02f, 0.06f, -0.02f),
                new MuscleCurveSpec("Head Nod Down-Up", 0.0f, 0.04f, 0.0f));

            AnimationClip walkClip = CreateHumanoidMuscleClip(
                $"{AnimRoot}/Anim_Walk.anim", duration: 0.9f, loop: true,
                new MuscleCurveSpec("Left Arm Down-Up", -0.64f, -0.62f, -0.64f),
                new MuscleCurveSpec("Right Arm Down-Up", -0.64f, -0.62f, -0.64f),
                new MuscleCurveSpec("Left Arm Front-Back", 0.25f, -0.25f, 0.25f),
                new MuscleCurveSpec("Right Arm Front-Back", -0.25f, 0.25f, -0.25f),
                new MuscleCurveSpec("Left Forearm Stretch", 0.58f, 0.48f, 0.58f),
                new MuscleCurveSpec("Right Forearm Stretch", 0.48f, 0.58f, 0.48f),
                new MuscleCurveSpec("Left Upper Leg Front-Back", -0.32f, 0.36f, -0.32f),
                new MuscleCurveSpec("Right Upper Leg Front-Back", 0.36f, -0.32f, 0.36f),
                new MuscleCurveSpec("Left Lower Leg Stretch", 0.45f, 0.90f, 0.45f),
                new MuscleCurveSpec("Right Lower Leg Stretch", 0.90f, 0.45f, 0.90f),
                new MuscleCurveSpec("Spine Front-Back", -0.08f, -0.06f, -0.08f));

            AnimationClip runClip = CreateHumanoidMuscleClip(
                $"{AnimRoot}/Anim_Run.anim", duration: 0.62f, loop: true,
                new MuscleCurveSpec("Left Arm Down-Up", -0.58f, -0.56f, -0.58f),
                new MuscleCurveSpec("Right Arm Down-Up", -0.58f, -0.56f, -0.58f),
                new MuscleCurveSpec("Left Arm Front-Back", 0.52f, -0.48f, 0.52f),
                new MuscleCurveSpec("Right Arm Front-Back", -0.48f, 0.52f, -0.48f),
                new MuscleCurveSpec("Left Forearm Stretch", 0.20f, 0.32f, 0.20f),
                new MuscleCurveSpec("Right Forearm Stretch", 0.32f, 0.20f, 0.32f),
                new MuscleCurveSpec("Left Upper Leg Front-Back", -0.52f, 0.58f, -0.52f),
                new MuscleCurveSpec("Right Upper Leg Front-Back", 0.58f, -0.52f, 0.58f),
                new MuscleCurveSpec("Left Lower Leg Stretch", 0.15f, 0.85f, 0.15f),
                new MuscleCurveSpec("Right Lower Leg Stretch", 0.85f, 0.15f, 0.85f),
                new MuscleCurveSpec("Spine Front-Back", -0.18f, -0.14f, -0.18f));

            AnimationClip crouchClip = CreateHumanoidMuscleClip(
                $"{AnimRoot}/Anim_Crouch.anim", duration: 1.6f, loop: true,
                new MuscleCurveSpec("Left Arm Down-Up", -0.58f, -0.56f, -0.58f),
                new MuscleCurveSpec("Right Arm Down-Up", -0.58f, -0.56f, -0.58f),
                new MuscleCurveSpec("Spine Front-Back", -0.35f, -0.32f, -0.35f),
                new MuscleCurveSpec("Left Upper Leg Front-Back", 0.45f, 0.45f, 0.45f),
                new MuscleCurveSpec("Right Upper Leg Front-Back", 0.45f, 0.45f, 0.45f),
                new MuscleCurveSpec("Left Lower Leg Stretch", 0.12f, 0.12f, 0.12f),
                new MuscleCurveSpec("Right Lower Leg Stretch", 0.12f, 0.12f, 0.12f));

            AnimationClip jumpClip = CreateHumanoidMuscleClip(
                $"{AnimRoot}/Anim_Jump.anim", duration: 0.6f, loop: false,
                new MuscleCurveSpec("Left Arm Down-Up", -0.25f, -0.15f, -0.25f),
                new MuscleCurveSpec("Right Arm Down-Up", -0.25f, -0.15f, -0.25f),
                new MuscleCurveSpec("Left Upper Leg Front-Back", 0.40f, 0.30f, 0.40f),
                new MuscleCurveSpec("Right Upper Leg Front-Back", -0.20f, -0.10f, -0.20f),
                new MuscleCurveSpec("Left Lower Leg Stretch", 0.25f, 0.35f, 0.25f),
                new MuscleCurveSpec("Right Lower Leg Stretch", 0.55f, 0.60f, 0.55f));

            AnimationClip carryClip = CreateHumanoidMuscleClip(
                $"{AnimRoot}/Anim_Carry.anim", duration: 1.2f, loop: true,
                new MuscleCurveSpec("Left Arm Down-Up", -0.35f, -0.33f, -0.35f),
                new MuscleCurveSpec("Right Arm Down-Up", -0.35f, -0.33f, -0.35f),
                new MuscleCurveSpec("Left Arm Front-Back", 0.62f, 0.65f, 0.62f),
                new MuscleCurveSpec("Right Arm Front-Back", 0.62f, 0.65f, 0.62f),
                new MuscleCurveSpec("Left Forearm Stretch", 0.30f, 0.28f, 0.30f),
                new MuscleCurveSpec("Right Forearm Stretch", 0.30f, 0.28f, 0.30f));

            AnimationClip fishClip = CreateHumanoidMuscleClip(
                $"{AnimRoot}/Anim_Fishing.anim", duration: 1.0f, loop: true,
                new MuscleCurveSpec("Left Arm Down-Up", -0.45f, -0.42f, -0.45f),
                new MuscleCurveSpec("Right Arm Down-Up", -0.18f, -0.10f, -0.18f),
                new MuscleCurveSpec("Right Arm Front-Back", 0.65f, 0.72f, 0.65f),
                new MuscleCurveSpec("Left Arm Front-Back", 0.40f, 0.44f, 0.40f),
                new MuscleCurveSpec("Right Forearm Stretch", 0.42f, 0.36f, 0.42f),
                new MuscleCurveSpec("Left Forearm Stretch", 0.34f, 0.40f, 0.34f));

            AnimationClip waveClip = CreateHumanoidMuscleClip(
                $"{AnimRoot}/Anim_Wave.anim", duration: 0.7f, loop: true,
                new MuscleCurveSpec("Left Arm Down-Up", -0.66f, -0.64f, -0.66f),
                new MuscleCurveSpec("Right Arm Down-Up", 0.55f, 0.78f, 0.55f),
                new MuscleCurveSpec("Right Arm Front-Back", 0.22f, 0.15f, 0.22f),
                new MuscleCurveSpec("Right Forearm Stretch", 0.15f, 0.52f, 0.15f));

            AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(CharControllerPath);
            if (controller != null)
            {
                AssetDatabase.DeleteAsset(CharControllerPath);
            }

            controller = AnimatorController.CreateAnimatorControllerAtPath(CharControllerPath);
            controller.AddParameter("Speed", AnimatorControllerParameterType.Float);
            controller.AddParameter("IsGrounded", AnimatorControllerParameterType.Bool);
            controller.AddParameter("IsCrouching", AnimatorControllerParameterType.Bool);
            controller.AddParameter("IsCarrying", AnimatorControllerParameterType.Bool);
            controller.AddParameter("FishingPhase", AnimatorControllerParameterType.Int);
            controller.AddParameter("EmoteWave", AnimatorControllerParameterType.Bool);

            AnimatorStateMachine sm = controller.layers[0].stateMachine;
            AnimatorState stIdle = sm.AddState("Idle"); stIdle.motion = idleClip;
            AnimatorState stWalk = sm.AddState("Walk"); stWalk.motion = walkClip;
            AnimatorState stRun = sm.AddState("Run"); stRun.motion = runClip;
            AnimatorState stCrouch = sm.AddState("Crouch"); stCrouch.motion = crouchClip;
            AnimatorState stJump = sm.AddState("Jump"); stJump.motion = jumpClip;
            AnimatorState stCarry = sm.AddState("Carry"); stCarry.motion = carryClip;
            AnimatorState stFish = sm.AddState("Fishing"); stFish.motion = fishClip;
            AnimatorState stWave = sm.AddState("Wave"); stWave.motion = waveClip;

            sm.defaultState = stIdle;

            // Core transitions
            AddQuickTransition(stIdle, stWalk, ("Speed", AnimatorConditionMode.Greater, 0.25f));
            AddQuickTransition(stWalk, stIdle, ("Speed", AnimatorConditionMode.Less, 0.20f));
            AddQuickTransition(stWalk, stRun, ("Speed", AnimatorConditionMode.Greater, 5.2f));
            AddQuickTransition(stRun, stWalk, ("Speed", AnimatorConditionMode.Less, 4.9f));

            AddQuickTransition(stIdle, stCrouch, ("IsCrouching", AnimatorConditionMode.If, 0f));
            AddQuickTransition(stWalk, stCrouch, ("IsCrouching", AnimatorConditionMode.If, 0f));
            AddQuickTransition(stCrouch, stIdle, ("IsCrouching", AnimatorConditionMode.IfNot, 0f));

            AddQuickTransition(stIdle, stJump, ("IsGrounded", AnimatorConditionMode.IfNot, 0f));
            AddQuickTransition(stWalk, stJump, ("IsGrounded", AnimatorConditionMode.IfNot, 0f));
            AddQuickTransition(stRun, stJump, ("IsGrounded", AnimatorConditionMode.IfNot, 0f));
            AddQuickTransition(stJump, stIdle, ("IsGrounded", AnimatorConditionMode.If, 0f));

            AddQuickTransition(stIdle, stCarry, ("IsCarrying", AnimatorConditionMode.If, 0f));
            AddQuickTransition(stCarry, stIdle, ("IsCarrying", AnimatorConditionMode.IfNot, 0f));

            AddQuickTransition(stIdle, stFish, ("FishingPhase", AnimatorConditionMode.Greater, 0f));
            AddQuickTransition(stFish, stIdle, ("FishingPhase", AnimatorConditionMode.Equals, 0f));

            AddQuickTransition(stIdle, stWave, ("EmoteWave", AnimatorConditionMode.If, 0f));
            AddQuickTransition(stWave, stIdle, ("EmoteWave", AnimatorConditionMode.IfNot, 0f));

            EditorUtility.SetDirty(controller);
            return controller;
        }

        private readonly struct MuscleCurveSpec
        {
            public readonly string PropertyName;
            public readonly float StartVal;
            public readonly float MidVal;
            public readonly float EndVal;

            public MuscleCurveSpec(string prop, float startVal, float midVal, float endVal)
            {
                PropertyName = prop;
                StartVal = startVal;
                MidVal = midVal;
                EndVal = endVal;
            }
        }

        private static AnimationClip CreateHumanoidMuscleClip(string assetPath, float duration, bool loop, params MuscleCurveSpec[] curves)
        {
            AnimationClip clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(assetPath);
            if (clip == null)
            {
                clip = new AnimationClip();
                AssetDatabase.CreateAsset(clip, assetPath);
            }
            else
            {
                clip.ClearCurves();
            }

            clip.name = Path.GetFileNameWithoutExtension(assetPath);
            AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = loop;
            AnimationUtility.SetAnimationClipSettings(clip, settings);

            for (int i = 0; i < curves.Length; i++)
            {
                MuscleCurveSpec spec = curves[i];
                AnimationCurve curve = new AnimationCurve(
                    new Keyframe(0f, spec.StartVal),
                    new Keyframe(duration * 0.5f, spec.MidVal),
                    new Keyframe(duration, spec.EndVal));
                clip.SetCurve(string.Empty, typeof(Animator), spec.PropertyName, curve);
            }

            EditorUtility.SetDirty(clip);
            return clip;
        }

        private static void AddQuickTransition(
            AnimatorState from,
            AnimatorState to,
            params (string param, AnimatorConditionMode mode, float threshold)[] conditions)
        {
            AnimatorStateTransition tr = from.AddTransition(to);
            tr.hasExitTime = false;
            tr.duration = 0.14f;
            tr.canTransitionToSelf = false;
            for (int i = 0; i < conditions.Length; i++)
            {
                tr.AddCondition(conditions[i].mode, conditions[i].threshold, conditions[i].param);
            }
        }

        #endregion

        #region 4. Prefab Rebuilders (Player_ZAO + FishingBobber)

        private static GameObject RebuildBobberPrefab()
        {
            Material bobberMat = AssetDatabase.LoadAssetAtPath<Material>(MatBobberRedPath);
            GameObject root = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            root.name = "FishingBobber";
            root.transform.localScale = Vector3.one * 0.22f;
            Renderer r = root.GetComponent<Renderer>();
            if (r != null && bobberMat != null)
            {
                r.sharedMaterial = bobberMat;
            }

            root.AddComponent<NetworkObject>();
            root.AddComponent<NetworkTransform>();
            Rigidbody rb = root.AddComponent<Rigidbody>();
            rb.mass = 0.25f;
            root.AddComponent<FishingBobber>();

            return SaveAndDestroyPrefab(root, $"{PrefabRoot}/FishingBobber.prefab");
        }

        private static GameObject RebuildPlayerPrefab(
            PlayerMovementConfigSO moveConfig,
            FishingConfigSO fishConfig,
            GameDatabaseSO database,
            GameObject bobberPrefab,
            AnimatorController charAnimController)
        {
            Material lineMat = AssetDatabase.LoadAssetAtPath<Material>(MatFishingLinePath);
            Material previewMat = AssetDatabase.LoadAssetAtPath<Material>(MatCastPreviewPath);

            GameObject root = new GameObject("Player_ZAO");
            root.AddComponent<NetworkObject>();

            CharacterController cc = root.AddComponent<CharacterController>();
            cc.height = moveConfig.standingHeight;
            cc.radius = moveConfig.controllerRadius;
            cc.center = new Vector3(0f, moveConfig.standingHeight * 0.5f, 0f);
            cc.stepOffset = moveConfig.stepOffset;
            cc.slopeLimit = moveConfig.slopeLimit;
            cc.skinWidth = moveConfig.skinWidth;

            root.AddComponent<ClientNetworkTransform>();
            root.AddComponent<DeckRelativeSync>();
            PlayerVoiceNoiseEmitter voiceEmitter = root.AddComponent<PlayerVoiceNoiseEmitter>();
            FirstPersonPlayerController fp = root.AddComponent<FirstPersonPlayerController>();
            InteractableHighlighter highlighter = root.AddComponent<InteractableHighlighter>();
            root.AddComponent<PlayerHealthAndRagdoll>();
            PlayerCharacterAnimator charAnim = root.AddComponent<PlayerCharacterAnimator>();
            FishingRodController rod = root.AddComponent<FishingRodController>();
            root.AddComponent<CatchRevealAnimator>();
            root.AddComponent<RepkaChainHelper>();
            PlayerCarryController carry = root.AddComponent<PlayerCarryController>();

            // 1. CameraPivot + Base Main Camera + URP Overlay FirstPersonArmsCamera
            GameObject camPivot = new GameObject("CameraPivot");
            camPivot.transform.SetParent(root.transform, false);
            camPivot.transform.localPosition = new Vector3(0f, moveConfig.standingCameraY, 0f);

            Camera mainCam = camPivot.AddComponent<Camera>();
            camPivot.tag = "MainCamera";
            mainCam.fieldOfView = moveConfig.baseFov;
            mainCam.nearClipPlane = moveConfig.nearClipPlane;
            mainCam.farClipPlane = 450f;
            mainCam.cullingMask = ~(ZaoLayerNames.LocalPlayerBodyMask | ZaoLayerNames.ViewModelMask);
            camPivot.AddComponent<AudioListener>();

            UniversalAdditionalCameraData mainCamData = mainCam.GetUniversalAdditionalCameraData();
            mainCamData.renderType = CameraRenderType.Base;

            // Dedicated URP Overlay Camera rendering ONLY Layer 'ViewModel' (zero wall clipping!)
            GameObject armsCamObj = new GameObject("FirstPersonArmsCamera");
            armsCamObj.transform.SetParent(camPivot.transform, false);
            Camera armsCam = armsCamObj.AddComponent<Camera>();
            armsCam.cullingMask = ZaoLayerNames.ViewModelMask;
            armsCam.nearClipPlane = 0.01f;
            armsCam.farClipPlane = 10f;
            armsCam.fieldOfView = moveConfig.baseFov;

            UniversalAdditionalCameraData armsCamData = armsCam.GetUniversalAdditionalCameraData();
            armsCamData.renderType = CameraRenderType.Overlay;
            armsCamData.renderShadows = false;
            mainCamData.cameraStack.Add(armsCam);

            // Flashlight SpotLight
            GameObject flashObj = new GameObject("Flashlight");
            flashObj.transform.SetParent(camPivot.transform, false);
            Light flashLight = flashObj.AddComponent<Light>();
            flashLight.type = LightType.Spot;
            flashLight.range = 34f;
            flashLight.spotAngle = 48f;
            flashLight.intensity = 5.0f;
            flashLight.color = new Color(1.0f, 0.95f, 0.84f);
            flashLight.enabled = false;

            // 2. First-Person ViewModel Hierarchy (Layer = ViewModel)
            GameObject vmRoot = new GameObject("FirstPersonViewModel");
            vmRoot.transform.SetParent(camPivot.transform, false);
            FirstPersonViewModelController vmCtrl = vmRoot.AddComponent<FirstPersonViewModelController>();

            GameObject armsPivot = new GameObject("ArmsPivot");
            armsPivot.transform.SetParent(vmRoot.transform, false);

            // Load FP_Arms.fbx if available, else build stylized saved-material arms
            GameObject fpArmsFbx = FindFirstFbxByName("FP_Arms");
            Transform handSocket = null;
            if (fpArmsFbx != null)
            {
                GameObject armsInst = (GameObject)PrefabUtility.InstantiatePrefab(fpArmsFbx);
                armsInst.name = "FP_Arms_Model";
                armsInst.transform.SetParent(armsPivot.transform, false);
                // Keep FP_Arms near natural eye-relative offset so right palm sits comfortably in lower-right frame
                armsInst.transform.localPosition = new Vector3(0f, -0.02f, 0.06f);
                StripColliders(armsInst);

                // Find real right-hand bone socket inside FP_Arms so the rod grip sits DIRECTLY inside the closed palm!
                handSocket = FindChildRecursive(armsInst.transform, "WeaponSocket_R")
                          ?? FindChildRecursive(armsInst.transform, "Hand_R");
            }
            else
            {
                BuildFallbackFirstPersonArms(armsPivot.transform);
            }

            // Real Prop_FishingRod.fbx attached DIRECTLY to right hand socket (hands genuinely grip the cork handle!)
            // First orient in camera space so the rod ALWAYS points UP & FORWARD like real fishing, then parent to handSocket!
            GameObject rodPivot = new GameObject("FishingRodPivot");
            rodPivot.transform.SetParent(camPivot.transform, false);
            if (handSocket != null)
            {
                rodPivot.transform.position = handSocket.position + camPivot.transform.TransformDirection(new Vector3(0.0f, -0.02f, 0.01f));
                rodPivot.transform.rotation = camPivot.transform.rotation * Quaternion.Euler(-14f, -12f, 4f);
            }
            else
            {
                rodPivot.transform.localPosition = new Vector3(0.28f, -0.30f, 0.56f);
                rodPivot.transform.localRotation = Quaternion.Euler(-14f, -12f, 4f);
            }

            GameObject rodTip = new GameObject("RodTip");
            GameObject rodFbx = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Art/Props/Prop_FishingRod.fbx");
            if (rodFbx != null)
            {
                GameObject rodInst = (GameObject)PrefabUtility.InstantiatePrefab(rodFbx);
                rodInst.name = "Prop_FishingRod_Model";
                rodInst.transform.SetParent(rodPivot.transform, false);
                StripColliders(rodInst);

                // Orient rod cleanly UP & FORWARD from the cork handle inside the closed right palm (like real life!)
                rodInst.transform.localPosition = Vector3.zero;
                rodInst.transform.localRotation = Quaternion.Euler(46f, 0f, 0f);
                rodInst.transform.localScale = Vector3.one * 0.72f;

                Bounds rodLocalBounds = ComputeCombinedBounds(rodInst);
                Vector3 tipWorld = new Vector3(rodLocalBounds.center.x, rodLocalBounds.max.y, rodLocalBounds.max.z);
                rodTip.transform.SetParent(rodPivot.transform, false);
                rodTip.transform.position = tipWorld;
            }
            else
            {
                rodTip.transform.SetParent(rodPivot.transform, false);
                rodTip.transform.localPosition = new Vector3(0f, 0.55f, 1.35f);
            }

            if (handSocket != null)
            {
                rodPivot.transform.SetParent(handSocket, worldPositionStays: true);
            }
            else
            {
                rodPivot.transform.SetParent(armsPivot.transform, worldPositionStays: true);
            }

            // Flashlight hand prop & Carry hold point
            GameObject flashPivot = new GameObject("FlashlightPivot");
            flashPivot.transform.SetParent(armsPivot.transform, false);
            flashPivot.transform.localPosition = new Vector3(0.24f, -0.22f, 0.48f);
            GameObject flashMesh = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            flashMesh.name = "FlashlightBody";
            UnityEngine.Object.DestroyImmediate(flashMesh.GetComponent<Collider>());
            flashMesh.transform.SetParent(flashPivot.transform, false);
            flashMesh.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            flashMesh.transform.localScale = new Vector3(0.06f, 0.14f, 0.06f);
            Material flashMat = AssetDatabase.LoadAssetAtPath<Material>($"{MatRoot}/Mat_FlashlightBody.mat");
            if (flashMat != null) flashMesh.GetComponent<Renderer>().sharedMaterial = flashMat;
            flashPivot.SetActive(false);

            GameObject carryPoint = new GameObject("CarryHoldPoint");
            carryPoint.transform.SetParent(armsPivot.transform, false);
            carryPoint.transform.localPosition = moveConfig.carryLocalOffset;

            ZaoLayerNames.SetLayerRecursively(vmRoot, ZaoLayerNames.ViewModelLayer);

            // Wire FirstPersonViewModelController fields
            SetSerializedField(vmCtrl, "movementConfig", moveConfig);
            SetSerializedField(vmCtrl, "mainCamera", mainCam);
            SetSerializedField(vmCtrl, "armsOverlayCamera", armsCam);
            SetSerializedField(vmCtrl, "viewModelRoot", vmRoot.transform);
            SetSerializedField(vmCtrl, "armsPivot", armsPivot.transform);
            SetSerializedField(vmCtrl, "fishingRodPivot", rodPivot.transform);
            SetSerializedField(vmCtrl, "rodTipTransform", rodTip.transform);
            SetSerializedField(vmCtrl, "flashlightPivot", flashPivot.transform);
            SetSerializedField(vmCtrl, "carryHoldPoint", carryPoint.transform);

            // 3. Dedicated LineRenderers with SAVED URP materials (zero pink!)
            GameObject lineObj = new GameObject("FishingLineRenderer");
            lineObj.transform.SetParent(root.transform, false);
            LineRenderer lineRenderer = lineObj.AddComponent<LineRenderer>();
            lineRenderer.useWorldSpace = true;
            lineRenderer.positionCount = fishConfig.linePointCount;
            lineRenderer.startWidth = fishConfig.lineStartWidth;
            lineRenderer.endWidth = fishConfig.lineEndWidth;
            lineRenderer.sharedMaterial = lineMat;
            lineRenderer.shadowCastingMode = ShadowCastingMode.Off;
            lineRenderer.receiveShadows = false;
            lineRenderer.enabled = false;

            GameObject previewObj = new GameObject("CastPreviewRenderer");
            previewObj.transform.SetParent(root.transform, false);
            LineRenderer castPreview = previewObj.AddComponent<LineRenderer>();
            castPreview.useWorldSpace = true;
            castPreview.positionCount = fishConfig.castPreviewPointCount;
            castPreview.startWidth = 0.045f;
            castPreview.endWidth = 0.025f;
            castPreview.sharedMaterial = previewMat;
            castPreview.shadowCastingMode = ShadowCastingMode.Off;
            castPreview.receiveShadows = false;
            castPreview.enabled = false;

            // 4. 3rd-Person CharacterVisuals (all 6 friends with AnimatorController wired)
            GameObject visualsRoot = new GameObject("CharacterVisuals");
            visualsRoot.transform.SetParent(root.transform, false);
            for (int i = 0; i < CharacterFbxPaths.Length; i++)
            {
                GameObject fbx = AssetDatabase.LoadAssetAtPath<GameObject>(CharacterFbxPaths[i]);
                if (fbx != null)
                {
                    GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(fbx);
                    inst.name = $"CharModel_{i}_{CharacterDisplayNames[i]}";
                    inst.transform.SetParent(visualsRoot.transform, false);
                    StripColliders(inst);
                    Animator anim = inst.GetComponentInChildren<Animator>(includeInactive: true);
                    if (anim != null && charAnimController != null)
                    {
                        anim.runtimeAnimatorController = charAnimController;
                        anim.applyRootMotion = false;
                    }
                    inst.SetActive(i == 0);
                }
            }

            // 5. Wire all component serialized fields cleanly
            SetSerializedField(fp, "movementConfig", moveConfig);
            SetSerializedField(fp, "playerCamera", mainCam);
            SetSerializedField(fp, "cameraPivot", camPivot.transform);
            SetSerializedField(fp, "viewModelController", vmCtrl);
            SetSerializedField(fp, "interactableHighlighter", highlighter);
            SetSerializedField(fp, "characterVisualsRoot", visualsRoot.transform);
            SetSerializedField(fp, "flashlightLight", flashLight);

            SetSerializedField(carry, "movementConfig", moveConfig);
            SetSerializedField(carry, "cameraPivot", camPivot.transform);
            SetSerializedField(voiceEmitter, "headTransform", camPivot.transform);

            SetSerializedField(rod, "fishingConfig", fishConfig);
            SetSerializedField(rod, "gameDatabase", database);
            SetSerializedField(rod, "rodTipTransform", rodTip.transform);
            SetSerializedField(rod, "bobberPrefab", bobberPrefab != null ? bobberPrefab.GetComponent<NetworkObject>() : null);
            SetSerializedField(rod, "fishingLineRenderer", lineRenderer);
            SetSerializedField(rod, "castPreviewRenderer", castPreview);
            SetSerializedField(rod, "fishingLineMaterial", lineMat);
            SetSerializedField(rod, "castPreviewMaterial", previewMat);

            // Prevent unused warning on charAnim
            if (charAnim != null)
            {
                SetSerializedField(charAnim, "standaloneIdleMode", false);
            }

            return SaveAndDestroyPrefab(root, $"{PrefabRoot}/Player_ZAO.prefab");
        }

        private static void BuildFallbackFirstPersonArms(Transform parent)
        {
            Material sleeveMat = AssetDatabase.LoadAssetAtPath<Material>($"{MatRoot}/Mat_FPArmsSleeve.mat");
            Material gloveMat = AssetDatabase.LoadAssetAtPath<Material>($"{MatRoot}/Mat_FPArmsGlove.mat");

            // Right & Left stylized raincoat forearms + fishing gloves (saved URP materials, zero magenta)
            CreateArmLimb(parent, "LeftArm", new Vector3(-0.27f, -0.32f, 0.36f), new Vector3(72f, 14f, -8f), sleeveMat, gloveMat);
            CreateArmLimb(parent, "RightArm", new Vector3(0.27f, -0.31f, 0.38f), new Vector3(70f, -12f, 6f), sleeveMat, gloveMat);
        }

        private static void CreateArmLimb(Transform parent, string name, Vector3 pos, Vector3 euler, Material sleeveMat, Material gloveMat)
        {
            GameObject limb = new GameObject(name);
            limb.transform.SetParent(parent, false);
            limb.transform.localPosition = pos;
            limb.transform.localRotation = Quaternion.Euler(euler);

            GameObject sleeve = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            sleeve.name = "Sleeve";
            UnityEngine.Object.DestroyImmediate(sleeve.GetComponent<Collider>());
            sleeve.transform.SetParent(limb.transform, false);
            sleeve.transform.localScale = new Vector3(0.11f, 0.22f, 0.11f);
            if (sleeveMat != null) sleeve.GetComponent<Renderer>().sharedMaterial = sleeveMat;

            GameObject glove = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            glove.name = "Glove";
            UnityEngine.Object.DestroyImmediate(glove.GetComponent<Collider>());
            glove.transform.SetParent(limb.transform, false);
            glove.transform.localPosition = new Vector3(0f, 0.21f, 0f);
            glove.transform.localScale = new Vector3(0.105f, 0.11f, 0.12f);
            if (gloveMat != null) glove.GetComponent<Renderer>().sharedMaterial = gloveMat;
        }

        private static void EnsureNetworkPrefabsRegistered(GameObject playerPrefab, GameObject bobberPrefab)
        {
            NetworkPrefabsList list = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(NetPrefabsListPath);
            if (list == null)
            {
                return;
            }

            RegisterPrefabInList(list, playerPrefab);
            RegisterPrefabInList(list, bobberPrefab);
            EditorUtility.SetDirty(list);
        }

        private static void RegisterPrefabInList(NetworkPrefabsList list, GameObject prefab)
        {
            if (list == null || prefab == null) return;
            foreach (NetworkPrefab existing in list.PrefabList)
            {
                if (existing.Prefab == prefab) return;
            }
            list.Add(new NetworkPrefab { Prefab = prefab });
        }

        #endregion

        #region 5. TestScene_FPS_Playground Construction

        private static void ConfigureSceneLightingAndFog()
        {
            GameObject sunObj = new GameObject("DirectionalLight_Sun");
            Light sun = sunObj.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 1.4f;
            sun.color = new Color(1.0f, 0.94f, 0.82f);
            sun.shadows = LightShadows.Soft;
            sunObj.transform.rotation = Quaternion.Euler(46f, 32f, 0f);

            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.56f, 0.68f, 0.78f);
            RenderSettings.ambientEquatorColor = new Color(0.42f, 0.48f, 0.44f);
            RenderSettings.ambientGroundColor = new Color(0.18f, 0.22f, 0.17f);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = new Color(0.60f, 0.68f, 0.64f);
            RenderSettings.fogDensity = 0.0045f;
        }

        private static WaveHeightProvider BuildWaterAndFloor()
        {
            GameObject waterObj = new GameObject("SwampWater_400x400");
            MeshFilter waterMf = waterObj.AddComponent<MeshFilter>();
            MeshRenderer waterMr = waterObj.AddComponent<MeshRenderer>();
            waterMf.sharedMesh = AssetDatabase.LoadAssetAtPath<Mesh>(WaterMeshPath);
            waterMr.sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(MatWaterPath);
            waterMr.shadowCastingMode = ShadowCastingMode.Off;

            WaveHeightProvider waveProvider = waterObj.AddComponent<WaveHeightProvider>();
            waveProvider.BaseWaterLevel = 0f;
            waveProvider.StormIntensity = 0.16f;

            GameObject floorObj = GameObject.CreatePrimitive(PrimitiveType.Plane);
            floorObj.name = "SwampBottomFloor";
            floorObj.transform.position = new Vector3(0f, -8f, 0f);
            floorObj.transform.localScale = new Vector3(45f, 1f, 45f);
            Material swampFloorMat = AssetDatabase.LoadAssetAtPath<Material>($"{MatRoot}/Mat_SwampFloor.mat");
            if (swampFloorMat != null) floorObj.GetComponent<Renderer>().sharedMaterial = swampFloorMat;

            return waveProvider;
        }

        private static Bounds BuildPierWithRealColliders(out float deckTopY, out Vector3 pierCenter)
        {
            GameObject pierRoot = new GameObject("Pier_Base_Island");
            GameObject pierFbx = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Art/Environment/Base_PierAndBooth.fbx");

            Bounds combined;
            if (pierFbx != null)
            {
                GameObject pierInst = (GameObject)PrefabUtility.InstantiatePrefab(pierFbx);
                pierInst.name = "Base_PierAndBooth";
                pierInst.transform.SetParent(pierRoot.transform, false);
                pierInst.transform.position = new Vector3(0f, 0.75f, 0f);

                // Add real MeshColliders to every mesh inside the pier FBX so walls, booth, pillars & planks are solid!
                MeshFilter[] filters = pierInst.GetComponentsInChildren<MeshFilter>(includeInactive: true);
                for (int i = 0; i < filters.Length; i++)
                {
                    if (filters[i].sharedMesh != null && filters[i].GetComponent<Collider>() == null)
                    {
                        MeshCollider mc = filters[i].gameObject.AddComponent<MeshCollider>();
                        mc.sharedMesh = filters[i].sharedMesh;
                    }
                }

                combined = ComputeCombinedBounds(pierInst);
                // Estimate deck top safely (~1.2m above water or from lowest wide horizontal mesh)
                deckTopY = EstimatePierDeckTopY(pierInst, combined);
                pierCenter = new Vector3(combined.center.x, deckTopY, combined.center.z);
            }
            else
            {
                GameObject fallbackDeck = CreateBoxProp(
                    pierRoot.transform, "PierDeckFallback",
                    new Vector3(0f, 0.8f, 0f), new Vector3(14f, 0.4f, 14f),
                    Quaternion.identity, $"{MatRoot}/Mat_PlaygroundDeck.mat");
                combined = ComputeCombinedBounds(fallbackDeck);
                deckTopY = combined.max.y;
                pierCenter = new Vector3(0f, deckTopY, 0f);
            }

            // Guaranteed seamless BoxCollider deck slab + boarding gangway so feet NEVER slip between planks!
            GameObject deckSafety = new GameObject("PierDeck_SolidCollider");
            deckSafety.transform.SetParent(pierRoot.transform, false);
            BoxCollider deckCol = deckSafety.AddComponent<BoxCollider>();
            float slabThickness = 0.35f;
            float deckWidth = Mathf.Max(10f, combined.size.x);
            float deckLength = Mathf.Max(10f, combined.size.z);
            deckCol.center = new Vector3(combined.center.x, deckTopY - slabThickness * 0.5f, combined.center.z);
            deckCol.size = new Vector3(deckWidth, slabThickness, deckLength);

            return combined;
        }

        private static float EstimatePierDeckTopY(GameObject pierInst, Bounds overallBounds)
        {
            // Use real Physics.Raycast down onto the pier MeshColliders across open deck sample points!
            Physics.SyncTransforms();
            Vector2[] sampleOffsets =
            {
                new Vector2(0f, -1.5f),
                new Vector2(-2.0f, -1.5f),
                new Vector2(1.5f, -2.0f),
                new Vector2(0f, 0.5f),
                new Vector2(-1.5f, 0.5f)
            };

            float bestDeckY = -999f;
            int hits = 0;
            float sumY = 0f;
            for (int i = 0; i < sampleOffsets.Length; i++)
            {
                Vector3 origin = new Vector3(overallBounds.center.x + sampleOffsets[i].x, overallBounds.max.y + 4f, overallBounds.center.z + sampleOffsets[i].y);
                RaycastHit[] allHits = Physics.RaycastAll(origin, Vector3.down, 20f);
                for (int h = 0; h < allHits.Length; h++)
                {
                    float y = allHits[h].point.y;
                    // Open pier planks sit between Y = 0.5m and Y = 2.4m (below booth roof/archway sign)
                    if (y > 0.5f && y < 2.4f && Vector3.Dot(allHits[h].normal, Vector3.up) > 0.85f)
                    {
                        sumY += y;
                        hits++;
                        if (y > bestDeckY) bestDeckY = y;
                    }
                }
            }

            if (hits > 0)
            {
                float avgDeckY = sumY / hits;
                Debug.Log($"[Step2Builder] Raycast measured exact pier deck surface Y = {avgDeckY:F3}m (max={bestDeckY:F3}m from {hits} hits).");
                return avgDeckY;
            }

            return Mathf.Clamp(overallBounds.min.y + 1.55f, 1.1f, 2.2f);
        }

        private static Transform FindChildRecursive(Transform root, string targetName)
        {
            if (root == null) return null;
            if (root.name.Equals(targetName, StringComparison.OrdinalIgnoreCase)) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform found = FindChildRecursive(root.GetChild(i), targetName);
                if (found != null) return found;
            }
            return null;
        }

        private static float RaycastDeckSurfaceY(float x, float z, float fallbackY)
        {
            Physics.SyncTransforms();
            RaycastHit[] allHits = Physics.RaycastAll(new Vector3(x, fallbackY + 3.5f, z), Vector3.down, 8f);
            float bestY = fallbackY;
            float bestDist = float.MaxValue;
            for (int i = 0; i < allHits.Length; i++)
            {
                if (Vector3.Dot(allHits[i].normal, Vector3.up) > 0.85f && allHits[i].point.y < fallbackY + 1.2f)
                {
                    float d = Mathf.Abs(allHits[i].point.y - fallbackY);
                    if (d < bestDist)
                    {
                        bestDist = d;
                        bestY = allHits[i].point.y;
                    }
                }
            }
            return bestY;
        }

        private static void BuildMovementPlayground(Bounds pierBounds, float deckY)
        {
            GameObject pgRoot = new GameObject("FPS_Training_Playground");
            string deckMat = $"{MatRoot}/Mat_PlaygroundDeck.mat";
            string stepMat = $"{MatRoot}/Mat_PlaygroundStep.mat";
            string rampMat = $"{MatRoot}/Mat_PlaygroundRamp.mat";
            string beamMat = $"{MatRoot}/Mat_PlaygroundBeam.mat";
            string wallMat = $"{MatRoot}/Mat_PlaygroundWall.mat";

            // Position playground seamlessly adjacent to the right (+X) side of the pier
            float bridgeStartX = pierBounds.max.x;
            float platformWidth = 24f;
            float platformDepth = 20f;
            float platformCenterX = bridgeStartX + 3.0f + platformWidth * 0.5f;
            float platformCenterZ = pierBounds.center.z;

            // Level connecting walkway bridge from pier to playground
            CreateBoxProp(pgRoot.transform, "WalkwayBridge",
                new Vector3(bridgeStartX + 1.5f, deckY - 0.15f, platformCenterZ),
                new Vector3(4.5f, 0.3f, 4.0f), Quaternion.identity, deckMat);

            // Main solid training platform flush with pier deckY
            CreateBoxProp(pgRoot.transform, "PlaygroundMainFloor",
                new Vector3(platformCenterX, deckY - 0.2f, platformCenterZ),
                new Vector3(platformWidth, 0.4f, platformDepth), Quaternion.identity, deckMat);

            // A. Step Offset Tests: 0.25m stairs and 0.35m stairs (stepOffset = 0.4m)
            BuildStaircase(pgRoot.transform, "Steps_025m", new Vector3(platformCenterX - 8f, deckY, platformCenterZ - 7f), 4, 0.25f, 0.65f, 2.2f, stepMat);
            BuildStaircase(pgRoot.transform, "Steps_035m", new Vector3(platformCenterX - 4.5f, deckY, platformCenterZ - 7f), 4, 0.35f, 0.65f, 2.2f, stepMat);

            // B. 3 Ramps: 15°, 30°, and 45° (slopeLimit = 45°)
            BuildRamp(pgRoot.transform, "Ramp_15deg", new Vector3(platformCenterX + 1.0f, deckY, platformCenterZ - 6.5f), 15f, 4.5f, 2.2f, rampMat);
            BuildRamp(pgRoot.transform, "Ramp_30deg", new Vector3(platformCenterX + 4.5f, deckY, platformCenterZ - 6.5f), 30f, 4.0f, 2.2f, rampMat);
            BuildRamp(pgRoot.transform, "Ramp_45deg", new Vector3(platformCenterX + 8.0f, deckY, platformCenterZ - 6.5f), 45f, 3.6f, 2.2f, rampMat);

            // C. Coyote-Time Jump Gaps (elevated ledges with 2.2m, 3.0m, and 3.8m gaps)
            float jumpY = deckY + 1.1f;
            float jumpZ = platformCenterZ + 5.5f;
            CreateBoxProp(pgRoot.transform, "JumpPad_Start", new Vector3(platformCenterX - 8.5f, deckY + 0.55f, jumpZ), new Vector3(3.0f, 1.1f, 3.0f), Quaternion.identity, stepMat);
            BuildRamp(pgRoot.transform, "JumpPad_EntryRamp", new Vector3(platformCenterX - 8.5f, deckY, jumpZ - 3.0f), 22f, 3.0f, 2.6f, rampMat);
            CreateBoxProp(pgRoot.transform, "JumpPad_Gap22m", new Vector3(platformCenterX - 3.3f, jumpY - 0.15f, jumpZ), new Vector3(3.0f, 0.3f, 3.0f), Quaternion.identity, stepMat);
            CreateBoxProp(pgRoot.transform, "JumpPad_Gap30m", new Vector3(platformCenterX + 2.7f, jumpY - 0.15f, jumpZ), new Vector3(3.0f, 0.3f, 3.0f), Quaternion.identity, stepMat);
            CreateBoxProp(pgRoot.transform, "JumpPad_Gap38m", new Vector3(platformCenterX + 9.5f, jumpY - 0.15f, jumpZ), new Vector3(3.0f, 0.3f, 3.0f), Quaternion.identity, stepMat);

            // D. Low Beam Crouch + SphereCast Ceiling Check Tunnel (clearance = 1.35m)
            Vector3 beamCenter = new Vector3(platformCenterX - 6.5f, deckY, platformCenterZ + 0.5f);
            float clearance = 1.35f;
            CreateBoxProp(pgRoot.transform, "CrouchPillar_L", beamCenter + new Vector3(-1.4f, 1.1f, 0f), new Vector3(0.4f, 2.2f, 2.8f), Quaternion.identity, beamMat);
            CreateBoxProp(pgRoot.transform, "CrouchPillar_R", beamCenter + new Vector3(1.4f, 1.1f, 0f), new Vector3(0.4f, 2.2f, 2.8f), Quaternion.identity, beamMat);
            CreateBoxProp(pgRoot.transform, "CrouchLowBeam_135m", beamCenter + new Vector3(0f, clearance + 0.35f, 0f), new Vector3(3.2f, 0.7f, 2.8f), Quaternion.identity, beamMat);

            // E. Tall Solid Wall for Anti-Clipping Arms/Rod Overlay Camera Test
            CreateBoxProp(pgRoot.transform, "AntiClippingTestWall",
                new Vector3(platformCenterX + 4.0f, deckY + 1.6f, platformCenterZ + 0.5f),
                new Vector3(4.5f, 3.2f, 0.5f), Quaternion.identity, wallMat);
        }

        private static void BuildStaircase(Transform parent, string name, Vector3 origin, int stepCount, float stepHeight, float stepDepth, float width, string matPath)
        {
            GameObject group = new GameObject(name);
            group.transform.SetParent(parent, false);
            for (int i = 0; i < stepCount; i++)
            {
                float h = (i + 1) * stepHeight;
                Vector3 pos = origin + new Vector3(0f, h * 0.5f, i * stepDepth);
                CreateBoxProp(group.transform, $"{name}_{i + 1}", pos, new Vector3(width, h, stepDepth), Quaternion.identity, matPath);
            }
        }

        private static void BuildRamp(Transform parent, string name, Vector3 origin, float angleDeg, float length, float width, string matPath)
        {
            float rad = angleDeg * Mathf.Deg2Rad;
            float rise = Mathf.Sin(rad) * length;
            float run = Mathf.Cos(rad) * length;
            Vector3 center = origin + new Vector3(0f, rise * 0.5f - 0.10f, run * 0.5f);
            CreateBoxProp(parent, name, center, new Vector3(width, 0.25f, length), Quaternion.Euler(-angleDeg, 0f, 0f), matPath);
        }

        private static GameObject CreateBoxProp(Transform parent, string name, Vector3 pos, Vector3 scale, Quaternion rot, string matPath)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(pos, rot);
            go.transform.localScale = scale;

            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat != null)
            {
                go.GetComponent<Renderer>().sharedMaterial = mat;
            }
            return go;
        }

        private static void BuildPierFishingZone(Bounds pierBounds, GameDatabaseSO database)
        {
            GameObject zoneObj = new GameObject("FishingZone_PierEdge");
            zoneObj.transform.position = new Vector3(pierBounds.center.x, 0f, pierBounds.max.z + 14f);
            BoxCollider col = zoneObj.AddComponent<BoxCollider>();
            col.isTrigger = true;
            col.size = new Vector3(45f, 12f, 34f);

            FishingZoneVolume vol = zoneObj.AddComponent<FishingZoneVolume>();
            List<FishSpawnWeightEntry> entries = new List<FishSpawnWeightEntry>();
            if (database != null && database.fishes != null)
            {
                for (int i = 0; i < database.fishes.Count; i++)
                {
                    FishDataSO f = database.fishes[i];
                    if (f != null && f.worldPrefab != null)
                    {
                        entries.Add(new FishSpawnWeightEntry
                        {
                            fish = f,
                            baseWeight = f.weightCategory == FishWeightCategory.GiantBoss ? 2f : 15f,
                            duskWeightBonus = 5f,
                            nightWeightBonus = 5f
                        });
                    }
                }
            }
            vol.ConfigureZone(FishingZoneId.Pier, "Причал ЗАО (Тест)", 3.2f, entries);
        }

        private static void PlaceMooredBoat(Bounds pierBounds)
        {
            GameObject boatPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{PrefabRoot}/Boat_Kazanka.prefab");
            if (boatPrefab == null)
            {
                return;
            }

            GameObject boat = (GameObject)PrefabUtility.InstantiatePrefab(boatPrefab);
            boat.name = "Boat_Kazanka_Moored";
            boat.transform.position = new Vector3(pierBounds.min.x - 3.8f, 0.35f, pierBounds.max.z - 2.0f);
            boat.transform.rotation = Quaternion.Euler(0f, 12f, 0f);
        }

        private static void PlaceTestCarryables(Vector3 pierCenter, float deckY, Bounds pierBounds)
        {
            string[] prefabNames = { "Fish_Fridge", "Fish_CatfishLawyer", "Prop_RoosterBox" };
            Vector3[] offsets =
            {
                new Vector3(-2.4f, 0.85f, 2.2f),
                new Vector3(0.0f, 0.65f, 2.8f),
                new Vector3(2.4f, 0.65f, 2.2f)
            };

            GameObject group = new GameObject("CarryableTestItems");
            for (int i = 0; i < prefabNames.Length; i++)
            {
                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{PrefabRoot}/{prefabNames[i]}.prefab");
                if (prefab == null) continue;

                GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                inst.transform.SetParent(group.transform, true);
                inst.transform.position = new Vector3(
                    pierCenter.x + offsets[i].x,
                    deckY + offsets[i].y,
                    Mathf.Min(pierBounds.max.z - 1.5f, pierCenter.z + offsets[i].z));
            }
        }

        private static void PlaceFiveAnimatedFriends(Vector3 pierCenter, float deckY, Bounds pierBounds, AnimatorController charController)
        {
            GameObject group = new GameObject("PierFriends_AnimatedNPCs");

            // Place friends 1..5 (Nekit, Naruto, UNTR, Eldar, Sparta) cleanly on open pier deck (away from booth walls)
            Vector3[] offsets =
            {
                new Vector3(-3.6f, 0f, -0.8f),
                new Vector3(-2.3f, 0f, 0.4f),
                new Vector3(1.5f, 0f, -1.6f),
                new Vector3(3.4f, 0f, -1.2f),
                new Vector3(-1.2f, 0f, -1.8f)
            };

            // Target heights in meters matching CHARACTER_CARDS.md (full human eye-level scale!)
            float[] targetHeights = { 1.80f, 1.82f, 1.86f, 1.85f, 1.84f, 1.78f };

            for (int idx = 1; idx < CharacterFbxPaths.Length; idx++)
            {
                GameObject fbx = AssetDatabase.LoadAssetAtPath<GameObject>(CharacterFbxPaths[idx]);
                if (fbx == null) continue;

                GameObject friend = (GameObject)PrefabUtility.InstantiatePrefab(fbx);
                friend.name = $"FriendNPC_{CharacterDisplayNames[idx]}";
                friend.transform.SetParent(group.transform, false);

                // Normalize scale to exact full human height (1.78 - 1.86m) so friends stand eye-to-eye with player!
                Bounds rawB = ComputeCombinedBounds(friend);
                if (rawB.size.y > 0.1f)
                {
                    float scaleMult = targetHeights[idx] / rawB.size.y;
                    if (Mathf.Abs(scaleMult - 1f) > 0.03f)
                    {
                        friend.transform.localScale *= scaleMult;
                    }
                }

                Vector3 off = offsets[(idx - 1) % offsets.Length];
                float worldX = pierCenter.x + off.x;
                float worldZ = pierCenter.z + off.z;
                float exactGroundY = RaycastDeckSurfaceY(worldX, worldZ, deckY);

                // Place so the lowest boot sole (bounds.min.y) rests EXACTLY on exactGroundY (0% sinking into deck!)
                friend.transform.position = new Vector3(worldX, exactGroundY, worldZ);
                Bounds placedB = ComputeCombinedBounds(friend);
                float bootDeltaY = exactGroundY - placedB.min.y;
                friend.transform.position += new Vector3(0f, bootDeltaY + 0.01f, 0f);
                Vector3 pos = friend.transform.position;

                Vector3 lookTarget = new Vector3(pierCenter.x, deckY, pierBounds.min.z + 2.5f);
                Vector3 dir = lookTarget - pos;
                dir.y = 0f;
                if (dir.sqrMagnitude > 0.01f)
                {
                    friend.transform.rotation = Quaternion.LookRotation(dir.normalized, Vector3.up);
                }

                Animator anim = friend.GetComponentInChildren<Animator>(includeInactive: true);
                if (anim != null)
                {
                    // Disable Humanoid RootT.y=0 clip override so hips stay at true full human height (1.82m)
                    // while PlayerCharacterAnimator drives lively procedural breathing, head turns & friendly waves!
                    anim.runtimeAnimatorController = null;
                    anim.enabled = false;
                }

                PlayerCharacterAnimator pca = friend.AddComponent<PlayerCharacterAnimator>();
                SetSerializedField(pca, "standaloneIdleMode", true);
                SetSerializedField(pca, "idlePhaseOffset", idx * 1.15f);
                SetSerializedField(pca, "occasionalFriendlyWave", true);
            }
        }

        private static void BuildTestSceneManagers(SfxLibrarySO sfxLibrary, Transform spawnPoint, WaveHeightProvider waveProvider)
        {
            GameObject managers = new GameObject("ZAO_TestSceneManagers");

            // NetworkManager + UnityTransport + Player_ZAO prefab (MUST be root object in NGO)
            GameObject nmObj = new GameObject("NetworkManager");
            NetworkManager nm = nmObj.AddComponent<NetworkManager>();
            UnityTransport transport = nmObj.AddComponent<UnityTransport>();

            GameObject playerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{PrefabRoot}/Player_ZAO.prefab");
            NetworkPrefabsList prefabsList = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(NetPrefabsListPath);

            nm.NetworkConfig = new NetworkConfig
            {
                NetworkTransport = transport,
                PlayerPrefab = playerPrefab,
                TickRate = 30
            };
            if (prefabsList != null)
            {
                nm.NetworkConfig.Prefabs.NetworkPrefabsLists ??= new List<NetworkPrefabsList>();
                nm.NetworkConfig.Prefabs.NetworkPrefabsLists.Add(prefabsList);
            }

            // NetworkSessionManager + Auto-Host Bootstrapper
            GameObject sessionObj = new GameObject("NetworkSessionManager");
            sessionObj.transform.SetParent(managers.transform, false);
            sessionObj.AddComponent<NetworkSessionManager>();
            Step2TestSceneBootstrapper boot = sessionObj.AddComponent<Step2TestSceneBootstrapper>();
            SetSerializedField(boot, "playerSpawnPoint", spawnPoint);
            SetSerializedField(boot, "autoStartLocalHost", true);

            // PlayerNetworkRegistry
            GameObject regObj = new GameObject("PlayerNetworkRegistry");
            regObj.transform.SetParent(managers.transform, false);
            regObj.AddComponent<NetworkObject>();
            regObj.AddComponent<PlayerNetworkRegistry>();

            // AudioManager
            GameObject audioObj = new GameObject("AudioManager");
            audioObj.transform.SetParent(managers.transform, false);
            AudioManager audioMgr = audioObj.AddComponent<AudioManager>();
            SetSerializedField(audioMgr, "sfxLibrary", sfxLibrary);
            SetSerializedField(audioMgr, "dontDestroyOnLoad", false);

            // GameJuiceController + SaveProgressManager
            GameObject juiceObj = new GameObject("GameJuiceController");
            juiceObj.transform.SetParent(managers.transform, false);
            juiceObj.AddComponent<GameJuiceController>();

            GameObject saveObj = new GameObject("SaveProgressManager");
            saveObj.transform.SetParent(managers.transform, false);
            SaveProgressManager saveMgr = saveObj.AddComponent<SaveProgressManager>();
            SetSerializedField(saveMgr, "dontDestroyOnLoad", false);

            if (waveProvider != null)
            {
                waveProvider.StormIntensity = 0.16f;
            }
        }

        private static void BuildDiagnosticUguiHud()
        {
            GameObject hudObj = new GameObject("Step2_DiagnosticHUD_Canvas");
            Step2PlaygroundHudUI hud = hudObj.AddComponent<Step2PlaygroundHudUI>();
            hud.BuildRuntimeUguiHierarchy();
        }

        #endregion

        #region Helpers

        private static GameObject FindFirstFbxByName(string fbxNameNoExt)
        {
            string[] guids = AssetDatabase.FindAssets($"{fbxNameNoExt} t:Model", new[] { "Assets/_Project/Art" });
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (Path.GetFileNameWithoutExtension(path).Equals(fbxNameNoExt, StringComparison.OrdinalIgnoreCase))
                {
                    return AssetDatabase.LoadAssetAtPath<GameObject>(path);
                }
            }
            return null;
        }

        private static void StripColliders(GameObject root)
        {
            Collider[] cols = root.GetComponentsInChildren<Collider>(includeInactive: true);
            for (int i = 0; i < cols.Length; i++)
            {
                UnityEngine.Object.DestroyImmediate(cols[i]);
            }
        }

        private static Bounds ComputeCombinedBounds(GameObject root)
        {
            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(includeInactive: false);
            if (renderers.Length == 0)
            {
                return new Bounds(root.transform.position, Vector3.one);
            }

            Bounds b = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++)
            {
                b.Encapsulate(renderers[i].bounds);
            }
            return b;
        }

        private static void EnsureDirectories()
        {
            string[] dirs =
            {
                ConfigRoot,
                MatRoot,
                TexRoot,
                AnimRoot,
                PrefabRoot,
                "Assets/_Project/Scenes"
            };

            for (int i = 0; i < dirs.Length; i++)
            {
                if (!Directory.Exists(dirs[i]))
                {
                    Directory.CreateDirectory(dirs[i]);
                }
            }
        }

        private static GameObject SaveAndDestroyPrefab(GameObject root, string prefabPath)
        {
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            UnityEngine.Object.DestroyImmediate(root);
            return prefab;
        }

        private static void SetSerializedField(UnityEngine.Object target, string fieldName, object value)
        {
            if (target == null) return;
            SerializedObject so = new SerializedObject(target);
            SerializedProperty prop = so.FindProperty(fieldName);
            if (prop == null) return;

            switch (prop.propertyType)
            {
                case SerializedPropertyType.ObjectReference:
                    prop.objectReferenceValue = value as UnityEngine.Object;
                    break;
                case SerializedPropertyType.Boolean:
                    if (value is bool b) prop.boolValue = b;
                    break;
                case SerializedPropertyType.Float:
                    if (value is float f) prop.floatValue = f;
                    break;
                case SerializedPropertyType.Integer:
                    if (value is int iv) prop.intValue = iv;
                    break;
                case SerializedPropertyType.String:
                    if (value is string s) prop.stringValue = s;
                    break;
            }

            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void RegisterSceneInBuildSettings(string scenePath)
        {
            List<EditorBuildSettingsScene> list = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].path == scenePath)
                {
                    list[i].enabled = true;
                    EditorBuildSettings.scenes = list.ToArray();
                    return;
                }
            }

            list.Add(new EditorBuildSettingsScene(scenePath, true));
            EditorBuildSettings.scenes = list.ToArray();
        }

        #endregion
    }
}
#endif
